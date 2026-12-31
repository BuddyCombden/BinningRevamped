using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using BinningRevamped.Framework.Loot;
using Microsoft.Xna.Framework;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Delegates;
using StardewValley.GameData.GarbageCans;
using StardewValley.Internal;

namespace BinningRevamped.Framework;

/// <summary>
/// Decides what lands in a can (C1–C8). The loot data is compiled once at launch (<see cref="LootTables"/>); each can's slots are
/// worked out once a day (<see cref="PlanFor"/>), so a roll is a few array lookups plus making one item.
/// </summary>
internal sealed class LootEngine
{
    private readonly IMonitor Monitor;
    private readonly IModHelper Helper;
    public LootTables Tables { get; private set; }
    public NearbyFishTables Fish { get; }
    private readonly Dictionary<string, CanPlan> Plans = new(StringComparer.OrdinalIgnoreCase);
    private ModConfig Config => ModEntry.Config;

    /// <summary>True while this mod is rolling loot, so the preview patch leaves <see cref="GameLocation.TryGetGarbageItem"/> alone.</summary>
    public static bool Busy { get; private set; }

    /// <summary>The effective tier of the can being rolled, read by the RANDOM game state query.</summary>
    private static Tier CurrentTier;

    public const string DefaultTrashGroup = LootTables.GlobalTrashGroup;
    public const string GeneralGroup = LootTables.GeneralGroup;
    public const string NearbyFishGroup = LootTables.FishGroup;

    public LootEngine(IModHelper helper, IMonitor monitor)
    {
        this.Helper = helper;
        this.Monitor = monitor;
        this.Tables = new LootTables(this.ReadFile(), FixItem);
        this.Fish = new NearbyFishTables(monitor, () => this.Tables.File.NearbyFish ?? new NearbyFishData());
        int rows = this.Tables.Groups.Values.Sum(p => p.All.Length);
        monitor.Log($"Loot: {this.Tables.Groups.Count} groups, {rows} rows.", LogLevel.Trace);
    }

    private static string FixItem(string item) => item.Replace("{{ModId}}", ModEntry.ModId);

    /// <summary>Read loot.json: the editor's format (D-037), or the older Baseline / TierUnique / Themes, read as the groups "general" and "theme_&lt;name&gt;".</summary>
    private LootFileData ReadFile()
    {
        JObject root = this.Helper.Data.ReadJsonFile<JObject>("assets/loot.json") ?? new JObject();
        LootFileData file = new();
        try
        {
            if (root["Groups"] is JObject groups)
                file.Groups = groups.ToObject<Dictionary<string, LootGroupFile>>() ?? new();
            file.Pools = root["Pools"]?.ToObject<PoolFile>() ?? new PoolFile();
            file.TrashPools = root["TrashPools"]?.ToObject<PoolFile>() ?? new PoolFile();
            file.RegionParents = root["RegionParents"]?.ToObject<Dictionary<string, string>>() ?? new();
            file.RegionsOff = root["RegionsOff"]?.ToObject<List<string>>() ?? new();
            file.MapParents = root["MapParents"]?.ToObject<Dictionary<string, string>>() ?? new();
            file.MapsIndependent = root["MapsIndependent"]?.ToObject<List<string>>() ?? new();
            file.LocationRegions = root["LocationRegions"]?.ToObject<Dictionary<string, string>>() ?? new();
            file.NearbyFish = root["NearbyFish"]?.ToObject<NearbyFishData>() ?? new NearbyFishData();
            if (root["Themes"] is JArray themes)
                file.Themes = themes.ToObject<List<ThemeData>>() ?? new();

            // the older shape, until the editor's "Save loot.json" replaces it
            if (root["Baseline"] is JArray || root["TierUnique"] is JArray)
            {
                List<LootRowData> general = new();
                foreach (string key in new[] { "Baseline", "TierUnique" })
                    general.AddRange(root[key]?.ToObject<List<LootRowData>>() ?? new());
                file.Groups.TryAdd(GeneralGroup, new LootGroupFile { Name = "General", Category = "Standard", Items = general });
            }
            if (root["Themes"] is JObject oldThemes)
            {
                foreach (JProperty theme in oldThemes.Properties())
                    file.Groups.TryAdd("theme_" + theme.Name, new LootGroupFile { Name = theme.Name, Category = "Standard", Items = theme.Value.ToObject<List<LootRowData>>() ?? new() });
            }
        }
        catch (Exception ex)
        {
            this.Monitor.Log($"Couldn't read assets/loot.json; cans will only find trash. {ex.Message}", LogLevel.Error);
        }
        return file;
    }

    /// <summary>Add a group after loading (the older events.json format keeps its items inline).</summary>
    public void AddGroup(string id, List<LootRowData> rows, bool isEvent)
    {
        if (this.Tables.Get(id) != null)
            return;
        this.Tables.Groups[id] = Group.From(id, rows.Select(p => LootTables.Compile(p, FixItem)), trash: false, isEvent);
    }

    /// <summary>New day or rediscovered cans: every can's slots are worked out again on first use; seasonal lists and fish tables too.</summary>
    public void ResetDaily()
    {
        this.Plans.Clear();
        this.Fish.Clear();
        Generics.Clear();
    }

    public void ResetPlans() => this.Plans.Clear();

    /// <summary>Loot rows left out because their item isn't in this game (usually a mod that isn't installed), by group.</summary>
    public Dictionary<string, List<string>> MissingRows { get; } = new(StringComparer.OrdinalIgnoreCase);
    private bool Checked;

    /// <summary>
    /// Once per session, when the game's items are all known: take rows for items that don't exist out of their groups. A group then
    /// picks among what's left and steps down properly, and a group with nothing left stops counting as one of a can's choices.
    /// </summary>
    public void DropMissingRows()
    {
        if (this.Checked)
            return;
        this.Checked = true;
        foreach (Group group in this.Tables.Groups.Values)
        {
            List<Row> removed = group.RemoveWhere(row => row.Kind == RowKind.Item && !ItemRegistry.Exists(row.Item));
            if (removed.Count > 0)
                this.MissingRows[group.Id] = removed.Select(p => p.Item).ToList();
        }
        if (this.MissingRows.Count > 0)
            this.Monitor.Log($"Loot: {this.MissingRows.Values.Sum(p => p.Count)} rows in {this.MissingRows.Count} groups are for items not in this game, so they are left out (see 'br loot').", LogLevel.Trace);
    }

    /*********
    ** Game state queries
    *********/
    public void RegisterQueries()
    {
        GameStateQuery.Register($"{ModEntry.ModId}_RANDOM", this.QueryRandom);
        GameStateQuery.Register($"{ModEntry.ModId}_LEVEL", (query, context) =>
            GameStateQuery.Helpers.PlayerSkillLevelImpl(query, context.Player, player => ModEntry.Skill.GetLevel(player)));
        GameStateQuery.Register($"{ModEntry.ModId}_COMPOST_EDIBILITY", QueryCompostEdibility);
    }

    /// <summary>GI-056: &lt;Input|Target&gt; [min] [max] like ITEM_EDIBILITY, but an input that is already compostable (edibility 1+) gets faux edibility: artisan goods +6, cooking +12.</summary>
    private static bool QueryCompostEdibility(string[] query, GameStateQueryContext context)
    {
        if (!GameStateQuery.Helpers.TryGetItemArg(query, 1, context.TargetItem, context.InputItem, out Item item, out string error)
            || !ArgUtility.TryGetOptionalInt(query, 2, out int min, out error, int.MinValue)
            || !ArgUtility.TryGetOptionalInt(query, 3, out int max, out error, int.MaxValue))
            return GameStateQuery.Helpers.ErrorResult(query, error);
        return item is StardewValley.Object obj && CompostEdibility(obj) is int edibility && edibility >= min && edibility <= max;
    }

    public static int CompostEdibility(StardewValley.Object obj)
    {
        int edibility = obj.Edibility;
        if (edibility < 1)
            return edibility;
        if (obj.Category == StardewValley.Object.artisanGoodsCategory)
            edibility += ModEntry.Config.ComposterArtisanEdibility;
        if (obj.Category == StardewValley.Object.CookingCategory)
            edibility += ModEntry.Config.ComposterCookingEdibility;
        return edibility;
    }

    /// <summary>RANDOM &lt;chance&gt; [@addDailyLuck|@addBuffLuck|@addBinningLuck|@addAllLuck|@mult...]: same contract as Binning Skill's query, plus the can tier bonus.</summary>
    private bool QueryRandom(string[] query, GameStateQueryContext context)
    {
        if (!ArgUtility.TryGetFloat(query, 1, out float chance, out string error))
            return GameStateQuery.Helpers.ErrorResult(query, error);
        Farmer player = context.Player ?? Game1.player;
        float daily = (float)player.DailyLuck;
        float buff = player.LuckLevel / 100f;
        float binning = this.Config.PerLevelRarityBonus / 20f * ModEntry.Skill.GetLevel(player);
        for (int i = 2; i < query.Length; i++)
        {
            chance = query[i].ToLower(CultureInfo.InvariantCulture) switch
            {
                "@adddailyluck" => chance + daily,
                "@addbuffluck" => chance + buff,
                "@addbinningluck" => chance + binning,
                "@addallluck" => chance + daily + buff + binning,
                "@multdailyluck" => chance * (1 + daily),
                "@multbuffluck" => chance * (1 + buff),
                "@multbinningluck" => chance * (1 + binning),
                "@multallluck" => chance * (1 + daily + buff + binning),
                _ => chance
            };
        }
        chance *= 1 + this.Config.TierRarityBonus * (int)CurrentTier;
        return (context.Random ?? Game1.random).NextDouble() < chance;
    }

    /*********
    ** Can plans
    *********/
    /// <summary>A can's slots: own groups and one pool slot for loot and for trash (C2, C3, D-039, D-045), worked out once a day.</summary>
    public CanPlan PlanFor(BinInfo info)
    {
        if (this.Plans.TryGetValue(info.Id, out CanPlan plan))
            return plan;
        bool crafted = info.Source == PersonalCans.Source;
        List<string> own = info.LootGroups?.ToList() ?? new List<string>();
        foreach (string theme in info.Themes ?? new List<string>())
        {
            string id = "theme_" + theme;
            if (!own.Contains(id, StringComparer.OrdinalIgnoreCase))
                own.Add(id); // bins.json rows saved before D-051 list their theme groups by name
        }
        plan = this.Tables.Plan(new CanKey
        {
            Location = info.Location,
            LootRegion = info.LootRegion,
            Pool = info.Pool,
            LootGroups = own,
            HiddenGroups = info.HiddenGroups,
            TrashGroups = info.TrashGroups,
            HiddenTrashGroups = info.HiddenTrashGroups,
            HasWater = info.Water != null,
            NoOwnGroups = (crafted || info.CustomArt) && !info.HasRow,
            GlobalTrashOnly = crafted && info.OnFarm
        });
        this.Plans[info.Id] = plan;
        return plan;
    }

    /*********
    ** Rolling (C1)
    *********/
    /// <summary>
    /// One roll for a can, after the rarity: Common is the trash roll; Uncommon and up give running events their chance first,
    /// then one of the can's loot slots (own groups and its pool, equally likely), stepping down to Uncommon, then the trash roll.
    /// A `_random` generic can give several items, up to <paramref name="room"/>.
    /// </summary>
    public List<StoredItem> RollForCan(BinInfo info, Tier tier, int rarity, Random random, int room = 1, int? blockTime = null)
    {
        GameLocation location = Game1.getLocationFromName(info.Location) ?? Game1.currentLocation;
        Busy = true;
        CurrentTier = tier;
        try
        {
            CanPlan plan = this.PlanFor(info);
            int block = blockTime ?? BlockStart(Game1.timeOfDay);
            if (rarity >= 1)
            {
                foreach ((EventData e, Group group) in ModEntry.Events.RunningFor(info))
                {
                    if (random.NextDouble() >= e.Chance)
                        continue;
                    var fromEvent = LootTables.PickFrom(group, rarity, random, 1);
                    List<StoredItem> made = fromEvent.HasValue ? this.Make(fromEvent.Value.Row, fromEvent.Value.Rarity, info, tier, location, random, room, block) : null;
                    if (made?.Count > 0)
                        return made;
                }
                if (plan.Individual && plan.Loot.Length == 0)
                    return new List<StoredItem>(); // D-063
                var pick = LootTables.PickLoot(plan, rarity, random, () => this.Fish.Get(info, location, tier, block));
                if (pick.HasValue)
                {
                    List<StoredItem> made = this.Make(pick.Value.Row, pick.Value.Rarity, info, tier, location, random, room, block);
                    if (made.Count > 0)
                        return made;
                }
            }
            if (plan.Individual && plan.Trash.Length == 0)
                return new List<StoredItem>(); // D-063
            Row trash = LootTables.PickTrash(plan, random);
            if (trash != null)
            {
                List<StoredItem> made = this.Make(trash, 0, info, tier, location, random, room, block);
                if (made.Count > 0)
                    return made;
            }
            return new List<StoredItem> { TrashItem(random) };
        }
        catch (Exception ex)
        {
            this.Monitor.LogOnce($"Couldn't roll loot for can '{info.Id}': {ex}", LogLevel.Warn);
            return new List<StoredItem> { TrashItem(random) };
        }
        finally
        {
            Busy = false;
            CurrentTier = Tier.Default;
        }
    }

    /// <summary>One item for a can (older callers: piles, trash night, the outfit).</summary>
    public StoredItem GenerateForCan(BinInfo info, Tier tier, int time, int rarity, Random random) => this.RollForCan(info, tier, rarity, random, 1, BlockStart(time)).FirstOrDefault();

    public StoredItem GenerateGrouped(BinInfo info, Tier tier, int time, int rarity, Random random) => this.GenerateForCan(info, tier, time, rarity, random);

    /// <summary>One item with its own rarity roll (piles and the outfit's finds).</summary>
    public StoredItem Generate(BinInfo info, Tier tier, int time, Farmer player, Random random, int? forceRarity = null)
    {
        int rarity = forceRarity ?? RollContext.Now().RollRarity(tier, random);
        return this.GenerateForCan(info, tier, time, Math.Clamp(rarity, 0, 4), random);
    }

    /// <summary>The time block a clock time falls in.</summary>
    public static int BlockStart(int time)
    {
        int step = BinManager.BlockHours * 100;
        return 600 + (Math.Max(600, time) - 600) / step * step;
    }

    /// <summary>D-050: a ransack find: one of the groups (equal chance) at the rolled rarity, stepping down all the way to Common. Only one item. <paramref name="tile"/> is the container's own tile (GI-064 B1: nearby fish).</summary>
    public StoredItem RollForRansack(IReadOnlyList<Group> groups, int rarity, GameLocation location, Point tile, Random random)
    {
        if (groups == null || groups.Count == 0)
            return null;
        Busy = true;
        CurrentTier = Tier.Default;
        try
        {
            BinInfo source = new() { Id = $"{ModEntry.ModId}_Ransack", Location = location?.NameOrUniqueName, X = tile.X, Y = tile.Y, Source = "Ransack" };
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Group group = groups[random.Next(groups.Count)];
                var pick = LootTables.PickFrom(group, rarity, random, 0);
                if (!pick.HasValue)
                    continue;
                StoredItem made = this.Make(pick.Value.Row, pick.Value.Rarity, source, Tier.Default, location, random, 1, BlockStart(Game1.timeOfDay)).FirstOrDefault();
                if (made != null)
                    return made;
            }
            return null;
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Make a row's item(s). Plain items are checked once and stored without creating anything; queries go through the game's resolver.</summary>
    private List<StoredItem> Make(Row row, int rarity, BinInfo info, Tier tier, GameLocation location, Random random, int room, int blockTime)
    {
        List<StoredItem> made = new(1);
        switch (row.Kind)
        {
            case RowKind.Item:
                if (row.Valid == 0)
                {
                    row.Valid = ItemRegistry.Exists(row.Item) ? 1 : -1;
                    if (row.Valid < 0)
                        this.Monitor.LogOnce($"Loot row '{row.Item}' isn't an item in this game (a mod not installed?); it's skipped.", LogLevel.Trace);
                }
                if (row.Valid > 0)
                    made.Add(new StoredItem { ItemId = row.Item, Stack = random.Next(row.Min, row.Max + 1), Quality = row.Quality, Rarity = rarity });
                break;
            case RowKind.Generic:
                made.AddRange(Generics.Make(row, rarity, location, tier, random, Math.Max(1, room), info, blockTime));
                break;
            default:
                {
                    GarbageCanItemData spawn = new()
                    {
                        Id = "BinningRevamped",
                        ItemId = row.Item.Replace("{Location}", info.Location ?? location?.Name ?? "Town"),
                        MinStack = row.Min,
                        MaxStack = row.Max,
                        Quality = row.Quality > 0 ? row.Quality : -1
                    };
                    bool failed = false;
                    ItemQueryContext context = new(location, null, random, "Binning Revamped loot");
                    Item item = ItemQueryResolver.TryResolveRandomItem(spawn, context, avoidRepeat: false, null, null, null, (query, message) =>
                    {
                        failed = true;
                        this.Monitor.LogOnce($"Loot row '{row.Item}' couldn't be resolved: {message}", LogLevel.Trace);
                    });
                    if (!failed && item != null)
                    {
                        // "Blueberry Wine" and the like: keep the query, or only a plain "Wine" would come out
                        bool flavored = row.Item.StartsWith("FLAVORED_ITEM ", StringComparison.OrdinalIgnoreCase);
                        made.Add(new StoredItem { ItemId = item.QualifiedItemId, Stack = item.Stack, Quality = item.Quality, Rarity = rarity, Flavor = flavored ? row.Item : null });
                    }
                }
                break;
        }
        return made;
    }

    /// <summary>The last-resort trash: every trash item the pile sprites show (GI-045), equally likely.</summary>
    public static StoredItem TrashItem(Random random)
    {
        IReadOnlyList<string> all = PileManager.AllTrash;
        return new StoredItem { ItemId = all.Count > 0 ? all[random.Next(all.Count)] : "(O)168", Stack = 1, Rarity = 0 };
    }

    /*********
    ** Other mods' daily entries
    *********/
    private HashSet<string> SpecialCans;
    private int SpecialDay = -1;

    /// <summary>Once a day: the Data/GarbageCans entries that ignore the base chance (garbage hat, other mods' extras). Cans without any are skipped without a lookup.</summary>
    public StoredItem RollDailySpecial(BinInfo info, Tier tier, Farmer player)
    {
        try
        {
            GarbageCanData all = DataLoader.GarbageCans(Game1.content);
            if (this.SpecialDay != Game1.Date.TotalDays)
            {
                this.SpecialDay = Game1.Date.TotalDays;
                bool shared = (all.BeforeAll ?? new()).Concat(all.AfterAll ?? new()).Any(p => p.IgnoreBaseChance);
                this.SpecialCans = shared ? null : new HashSet<string>(all.GarbageCans.Where(p => p.Value?.Items?.Any(i => i.IgnoreBaseChance) == true).Select(p => BinManager.NormalizeId(p.Key)), StringComparer.OrdinalIgnoreCase);
            }
            if (this.SpecialCans != null && !this.SpecialCans.Contains(info.Id))
                return null;
            GameLocation location = Game1.getLocationFromName(info.Location) ?? Game1.currentLocation;
            Busy = true;
            CurrentTier = tier;
            all.GarbageCans.TryGetValue(info.Id, out GarbageCanEntryData own);
            IEnumerable<GarbageCanItemData> entries = (all.BeforeAll ?? new()).Concat(own?.Items ?? new()).Concat(all.AfterAll ?? new()).Where(p => p.IgnoreBaseChance && !ModEntry.Events.IsQuestEntry(p.Id));
            return this.RollTable(entries, location, player, Game1.random, ModEntry.Skill.GetLevel(player));
        }
        catch (Exception ex)
        {
            this.Monitor.LogOnce($"Couldn't roll the daily special for can '{info.Id}': {ex}", LogLevel.Warn);
            return null;
        }
        finally
        {
            Busy = false;
            CurrentTier = Tier.Default;
        }
    }

    private StoredItem RollTable(IEnumerable<GarbageCanItemData> entries, GameLocation location, Farmer player, Random random, int level)
    {
        ItemQueryContext context = new(location, player, random, "Binning Revamped garbage can");
        foreach (GarbageCanItemData entry in entries)
        {
            if (string.IsNullOrWhiteSpace(entry.Id))
                continue;
            // GI-024: the Garbage Hat and the trash shirt are bought from the raccoons now, not found in cans
            if (entry.Id == "Base_GarbageHat" || entry.ItemId == "(H)66" || Outfit.IsVanillaTrashShirt(entry.ItemId))
                continue;
            if ((entry.IsMegaSuccess && level < this.Config.MegaMinLevel) || (entry.IsDoubleMegaSuccess && level < this.Config.DoubleMegaMinLevel))
                continue;
            if (!GameStateQuery.CheckConditions(entry.Condition, location, player, null, null, random))
                continue;
            bool failed = false;
            Item item = ItemQueryResolver.TryResolveRandomItem(entry, context, avoidRepeat: false, null, null, null, (query, message) =>
            {
                failed = true;
                this.Monitor.LogOnce($"Garbage can entry '{entry.Id}' has an invalid item query '{query}': {message}", LogLevel.Trace);
            });
            if (failed || item == null)
                continue;
            return new StoredItem
            {
                ItemId = item.QualifiedItemId,
                Stack = item.Stack,
                Quality = item.Quality,
                Rarity = entry.IsDoubleMegaSuccess ? 4 : entry.IsMegaSuccess ? 3 : 1,
                Direct = entry.AddToInventoryDirectly
            };
        }
        return null;
    }

    public static Item CreateItem(StoredItem stored)
    {
        if (stored?.ItemId == null)
            return null;
        if (!string.IsNullOrEmpty(stored.Flavor))
        {
            Item flavored = ItemQueryResolver.TryResolveRandomItem(stored.Flavor, new ItemQueryContext(null, null, null, "Binning Revamped flavored item"));
            if (flavored != null)
            {
                flavored.Stack = Math.Max(1, stored.Stack);
                flavored.Quality = stored.Quality;
                return flavored;
            }
        }
        return ItemRegistry.Create(stored.ItemId, Math.Max(1, stored.Stack), stored.Quality, allowNull: true);
    }

    /*********
    ** Testing aids
    *********/
    public string Describe(BinInfo info) => $"{this.PlanFor(info)}; loot region {this.Tables.RegionFor(info.Location, info.LootRegion) ?? "(none)"}";
}
