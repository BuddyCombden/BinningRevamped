using StardewValley.ItemTypeDefinitions;
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Extensions;
using xTile.Layers;
using xTile.ObjectModel;
using xTile.Tiles;
using BinningRevamped.Framework.Loot;
using SObject = StardewValley.Object;

namespace BinningRevamped.Framework;

/// <summary>Owns every can's state: discovery, time blocks, weekly buildup, garbage day and rummaging.</summary>
internal sealed class BinManager
{
    private const string SaveKey = "bins";

    private readonly IModHelper Helper;
    private readonly IMonitor Monitor;
    private ModConfig Config => ModEntry.Config;

    public SaveState State { get; private set; } = new();
    /// <summary>Placements whose mod conditions hold in this game.</summary>
    public List<BinPlacement> Placements { get; }
    /// <summary>B1: maps allowed / blocked by hand.</summary>
    private readonly HashSet<string> AllowLocations, BlockLocations;
    /// <summary>GI-068: where Jimothys raid.</summary>
    public JimothyData Jimothy { get; }
    /// <summary>Every can found on a loaded map, by can ID.</summary>
    public Dictionary<string, BinInfo> Known { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The known cans of each location (so per-map work doesn't walk every can).</summary>
    private readonly Dictionary<string, List<BinInfo>> ByLocation = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>B5: the can at each tile (duplicate ids are renamed per location, so the tile decides which can a search is for).</summary>
    private readonly Dictionary<(string Location, int X, int Y), string> TileIndex = new();
    /// <summary>B1: whether cans are allowed on each map, worked out once.</summary>
    private readonly Dictionary<string, CanRule> Eligibility = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Cans found on each map, kept until that map is reloaded (the morning scan only reads maps that changed).</summary>
    private readonly Dictionary<string, (xTile.Map Map, List<Found> Cans)> ScanCache = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Host: cans whose items changed since the last time other players were told.</summary>
    private readonly HashSet<string> Dirty = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A can action found on a map tile.</summary>
    private readonly record struct Found(string Id, int X, int Y, bool OldArt, bool Replaceable, string External);

    /// <summary>B1: why cans are or aren't allowed on a map.</summary>
    public enum CanRule { Allowed, Indoors, Festival, Blocked }

    private readonly PerScreen<Dictionary<string, double>> WarnedUnderleveledScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private Dictionary<string, double> WarnedUnderleveled => this.WarnedUnderleveledScreens.Value;
    private int LastBlockTime = -1;
    private bool GarbageDayPending;
    /// <summary>Trash night hasn't been handled yet today (the clock can jump past 6pm, e.g. after a festival).</summary>
    private bool TrashNightPending;
    /// <summary>Cans whose lid is about to pop in an animation: shown closed until it does.</summary>
    private readonly PerScreen<HashSet<string>> HoldsScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private HashSet<string> Holds => this.HoldsScreens.Value;
    /// <summary>Searches this player asked for and is waiting to hear back about.</summary>
    private readonly PerScreen<Dictionary<string, (GameLocation Location, Vector2 Tile, bool Animate, bool React)>> PendingScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private Dictionary<string, (GameLocation Location, Vector2 Tile, bool Animate, bool React)> Pending => this.PendingScreens.Value;

    public BinManager(IModHelper helper, IMonitor monitor)
    {
        this.Helper = helper;
        this.Monitor = monitor;
        BinFile file = helper.Data.ReadJsonFile<BinFile>("assets/bins.json") ?? new BinFile();
        this.Placements = (file.Bins ?? new()).Where(this.IsPlacementActive).ToList();
        this.AllowLocations = new HashSet<string>(file.AllowLocations ?? new(), StringComparer.OrdinalIgnoreCase);
        this.BlockLocations = new HashSet<string>(file.BlockLocations ?? new(), StringComparer.OrdinalIgnoreCase);
        // rows by id and by tile, so finding each can's row doesn't walk every row
        foreach (BinPlacement p in this.Placements.Where(p => !p.Removed))
        {
            string key = p.Override ? p.Id : FullId(p);
            if (key != null)
                AddRow(this.RowsById, key, p);
            AddRow(this.RowsByTile, (p.X, p.Y), p);
        }
        this.Jimothy = file.Jimothy ?? new JimothyData { Targets = new() { ["Vanilla"] = "Town" } };
    }

    private readonly Dictionary<string, List<BinPlacement>> RowsById = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(int X, int Y), List<BinPlacement>> RowsByTile = new();
    private static readonly List<BinPlacement> NoRows = new();

    private static void AddRow<T>(Dictionary<T, List<BinPlacement>> index, T key, BinPlacement row)
    {
        if (!index.TryGetValue(key, out var list))
            index[key] = list = new List<BinPlacement>();
        list.Add(row);
    }

    /// <summary>D-062: the host's settings, received when joining; null on the host's computer.</summary>
    private static HostRules Received;
    public static HostRules Rules => Received ?? new HostRules { TimeBlockHours = ModEntry.Config.TimeBlockHours, MaxItemsPerBin = ModEntry.Config.MaxItemsPerBin, WeeklyTierBonus = ModEntry.Config.WeeklyTierBonus };
    /// <summary>Hours per time block, by the host's settings.</summary>
    public static int BlockHours => Math.Clamp(Received?.TimeBlockHours ?? ModEntry.Config.TimeBlockHours, 1, 20);
    /// <summary>Items a can holds, by the host's settings.</summary>
    /// <summary>The item limit of a plain can (the host's MaxItemsPerBin, default 3).</summary>
    public static int MaxItems => Received?.MaxItemsPerBin ?? ModEntry.Config.MaxItemsPerBin;

    /// <summary>
    /// GI-078 follow-up: a can's item limit by its tier: the plain limit (default 3), one more from Gold, one more again from
    /// Radioactive. Goes by the can's own tier with its modules (<see cref="BaseTier"/>), not the weekly bonus, so the limit
    /// doesn't change from week to week.
    /// </summary>
    public int Capacity(BinInfo info) => CapacityFor(info != null ? this.BaseTier(info) : Tier.Default);
    public static int CapacityFor(Tier tier) => Math.Max(1, MaxItems) + (tier >= Tier.Gold ? 1 : 0) + (tier >= Tier.Radioactive ? 1 : 0);

    /// <summary>Host: tell everyone the settings they follow (when they join, each morning, and after the config menu is saved).</summary>
    public void SendRules(long? to = null)
    {
        if (Context.IsMainPlayer)
            this.Send("Rules", Rules, to);
    }

    /// <summary>
    /// Whether this machine holds the real can data: the host, and split-screen players on the host's computer, who share this
    /// object with it. A split-screen player must never load, reset or ask for the data: that would wipe the host's.
    /// </summary>
    private static bool OwnsState => Context.IsMainPlayer || LocalGuest;
    private static bool LocalGuest => Context.IsOnHostComputer && !Context.IsMainPlayer;

    /*********
    ** B1: where cans are allowed
    *********/
    /// <summary>Cans are allowed on a map unless it is indoors, a festival or event map, or blocked by hand; a map allowed by hand always allows them.</summary>
    public CanRule RuleFor(GameLocation location)
    {
        if (location == null)
            return CanRule.Blocked;
        string name = location.NameOrUniqueName;
        if (this.Eligibility.TryGetValue(name, out CanRule rule))
            return rule;
        if (this.AllowLocations.Contains(name) || this.AllowLocations.Contains(location.Name))
            rule = CanRule.Allowed;
        else if (this.BlockLocations.Contains(name) || this.BlockLocations.Contains(location.Name))
            rule = CanRule.Blocked;
        else if (IsFestivalMap(location.Name))
            rule = CanRule.Festival;
        else if (!location.IsOutdoors)
            rule = CanRule.Indoors;
        this.Eligibility[name] = rule;
        return rule;
    }

    public bool CansAllowed(GameLocation location) => this.RuleFor(location) == CanRule.Allowed;

    /// <summary>Festival and event maps: the game's Temp map and names with "Festival" or "Event" in them.</summary>
    public static bool IsFestivalMap(string name)
        => name == null || name == "Temp" || name.Contains("Festival", StringComparison.OrdinalIgnoreCase) || name.Contains("Event", StringComparison.OrdinalIgnoreCase);

    /// <summary>B2: no searching while an event or festival is on, on the Temp map, or where cans aren't allowed.</summary>
    public bool CanSearchNow(GameLocation location) => !Game1.eventUp && !Game1.isFestival() && location?.Name != "Temp" && this.CansAllowed(location);

    private bool IsPlacementActive(BinPlacement p)
    {
        if (!this.Config.AddNewCans && !p.Override && !p.Removed) // GI-032: one set, whether a can came from Binning Skill or not
            return false;
        if (p.Mods != null && p.Mods.Any(id => !this.Helper.ModRegistry.IsLoaded(id)))
            return false;
        return p.NotMods == null || !p.NotMods.Any(id => this.Helper.ModRegistry.IsLoaded(id));
    }

    public static string FullId(BinPlacement placement) => $"{ModEntry.ModId}_{placement.Id}";

    /// <summary>Vanilla accepts the old numeric IDs for the eight town cans.</summary>
    public static string NormalizeId(string id) => id switch
    {
        "0" => "JodiAndKent", "1" => "EmilyAndHaley", "2" => "Mayor", "3" => "Museum",
        "4" => "Blacksmith", "5" => "Saloon", "6" => "Evelyn", "7" => "JojaMart",
        _ => id
    };

    /*********
    ** Save data
    *********/
    public void Load()
    {
        if (LocalGuest)
            return; // split-screen: the host's data is already here
        this.State = (Context.IsMainPlayer ? this.Helper.Data.ReadSaveData<SaveState>(SaveKey) : null) ?? new SaveState();
        this.State.Bins = new Dictionary<string, BinState>(this.State.Bins ?? new(), StringComparer.OrdinalIgnoreCase);
        this.WarnedUnderleveled.Clear();
        this.LastBlockTime = -1;
        this.Holds.Clear();
        this.Pending.Clear();
        if (!Context.IsMainPlayer)
            this.Send("Hello", "hi", Game1.MasterPlayer?.UniqueMultiplayerID); // the host answers with every can's state
    }

    /// <summary>
    /// Host, after loading: throw out waiting items this game no longer has (a mod was removed). They can't be handed out, and another
    /// mod's quest item would otherwise sit in its can for good, since the truck leaves those.
    /// </summary>
    public void DropMissingItems()
    {
        if (!Context.IsMainPlayer)
            return;
        int dropped = 0;
        foreach (BinState state in this.State.Bins.Values)
            dropped += state?.Items?.RemoveAll(p => p == null || !ItemRegistry.Exists(p.ItemId)) ?? 0;
        if (dropped > 0)
            this.Monitor.Log($"{dropped} items waiting in cans aren't in this game any more (a mod was removed?), so they were thrown out.", LogLevel.Info);
    }

    /// <summary>D-035: garbage day still happens when the day ends before its hour.</summary>
    public void OnDayEnding()
    {
        CatchLoose(null); // anything still in the air when the day ends
        if (!Context.IsMainPlayer)
            return;
        // D-035: the day ended on garbage day before its hour (sleep, passing out): the truck still comes, in the background, before the save
        if (this.GarbageDayPending && this.IsGarbageDay(Game1.dayOfMonth))
        {
            this.GarbageDayPending = false;
            foreach (string region in this.Known.Values.Select(p => p.Region).Distinct().ToList())
                this.RunGarbageDay(region, announce: false, broadcast: false);
            this.BroadcastAll();
            this.State.MissedGarbageNotice = true;
        }
    }

    /// <summary>GI-044: the host's garbage day, for everyone's calendar.</summary>
    public static void PublishGarbageDay()
    {
        if (!Context.IsMainPlayer || Game1.MasterPlayer == null)
            return;
        Game1.MasterPlayer.modData[GarbageDayKey] = $"{Math.Clamp(ModEntry.Config.GarbageDayOfWeek, 1, 7)},{Math.Clamp(ModEntry.Config.GarbageDayHour, 6, 24)}";
    }

    public static string GarbageDayKey => ItemManager.ItemId("GarbageDay");

    /// <summary>The garbage day (1 Monday to 7 Sunday) and hour the host uses.</summary>
    public static (int Day, int Hour) HostGarbageDay()
    {
        if (Game1.MasterPlayer?.modData.TryGetValue(GarbageDayKey, out string raw) == true)
        {
            string[] parts = raw.Split(',');
            if (parts.Length == 2 && int.TryParse(parts[0], out int d) && int.TryParse(parts[1], out int h))
                return (d, h);
        }
        return (Math.Clamp(ModEntry.Config.GarbageDayOfWeek, 1, 7), Math.Clamp(ModEntry.Config.GarbageDayHour, 6, 24));
    }

    public void Save()
    {
        if (Context.IsMainPlayer)
            this.Helper.Data.WriteSaveData(SaveKey, this.State);
    }

    public void Reset()
    {
        if (Context.ScreenId > 0)
            return; // a split-screen player left; the host is still playing
        this.State = new SaveState();
        Received = null;
        this.Known.Clear();
    }

    public BinState GetState(string id)
    {
        if (!this.State.Bins.TryGetValue(id, out BinState state))
            this.State.Bins[id] = state = new BinState();
        state.Items ??= new List<StoredItem>();
        return state;
    }

    public BinState PeekState(string id) => this.State.Bins.TryGetValue(id, out BinState state) ? state : null;

    public Tier BaseTier(BinInfo info)
    {
        if (info.CustomArt)
            return info.HasRow ? info.NativeTier : Tier.Default; // D-034: never upgraded; a bins.json row may still give it a tier (GI-070)
        BinState state = this.PeekState(info.Id);
        return state != null && state.UpgradedTier >= 0 ? (Tier)Math.Min(state.UpgradedTier, TierExtensions.Count - 1) : info.NativeTier;
    }

    public Tier EffectiveTier(BinInfo info)
    {
        Tier tier = this.BaseTier(info);
        if (info.CustomArt)
            return tier; // D-034: no weekly bonus tier either
        BinState state = this.PeekState(info.Id);
        if ((Received?.WeeklyTierBonus ?? this.Config.WeeklyTierBonus) && state != null && state.WeeklyBonus > 0)
            tier = (Tier)Math.Min((int)tier + state.WeeklyBonus, TierExtensions.Count - 1); // GI-076: on top of the base tier, so an upgrade keeps it
        return tier;
    }

    /*********
    ** Discovery
    *********/
    /// <summary>
    /// A map's region: its loot region from the editor (LocationRegions), a child region counting as its parent; "Misc" for maps
    /// the editor doesn't know. Used for weekly bonus tiers, trash night, the truck's visit and ransack limits (D-054).
    /// Garbage day itself is one day for the whole valley (GI-037).
    /// </summary>
    public string GetRegion(string locationName) => RegionOf(locationName, null);

    public static string RegionOf(string locationName, string canLootRegion)
        => ModEntry.Loot.Tables.RootRegion(ModEntry.Loot.Tables.RegionFor(locationName, canLootRegion)) ?? "Misc";

    private static bool Matches(string pattern, string value)
    {
        if (pattern == "*")
            return true;
        bool start = pattern.StartsWith('*'), end = pattern.EndsWith('*');
        string core = pattern.Trim('*');
        if (start && end) return value.Contains(core, StringComparison.OrdinalIgnoreCase);
        if (end) return value.StartsWith(core, StringComparison.OrdinalIgnoreCase);
        if (start) return value.EndsWith(core, StringComparison.OrdinalIgnoreCase);
        return value.Equals(core, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Find every garbage can on every map where cans are allowed. A map is only scanned again when it has been reloaded
    /// (its map object changed); otherwise last scan's result is reused, so the morning pass is a dictionary walk.
    /// B5 / D-048: base-map cans on different locations sharing an id are renamed `_1`, `_2`... in location-name order.
    /// </summary>
    public void Discover()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        this.Known.Clear();
        this.ByLocation.Clear();
        this.TileIndex.Clear();
        this.Eligibility.Clear();
        Dictionary<string, List<(GameLocation Location, List<Found> Tiles)>> byId = new(StringComparer.OrdinalIgnoreCase);
        List<(GameLocation Location, Vector2 Tile, SObject Can)> personal = new();
        int scanned = 0;
        Utility.ForEachLocation(location =>
        {
            try
            {
                if (!this.CansAllowed(location))
                    return true;
                List<Found> found = this.Scan(location, ref scanned);
                foreach (var group in found.GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase))
                {
                    if (!byId.TryGetValue(group.Key, out var list))
                        byId[group.Key] = list = new();
                    list.Add((location, group.OrderBy(p => p.Y).ThenBy(p => p.X).ToList()));
                }
                foreach (var pair in location.objects.Pairs)
                {
                    if (PersonalCans.IsPersonal(pair.Value))
                        personal.Add((location, pair.Key, pair.Value));
                }
            }
            catch (Exception ex) { this.Monitor.Log($"Couldn't scan {location?.NameOrUniqueName} for garbage cans: {ex.Message}", LogLevel.Trace); }
            return true;
        });

        foreach ((string rawId, var places) in byId)
        {
            int n = 0;
            foreach (var place in places.OrderBy(p => p.Location.NameOrUniqueName, StringComparer.OrdinalIgnoreCase))
            {
                string id = n == 0 ? rawId : $"{rawId}_{n}";
                n++;
                this.AddFound(place.Location, id, place.Tiles);
            }
        }
        foreach ((GameLocation location, Vector2 tile, SObject can) in personal)
            PersonalCans.Add(location, tile, can); // GI-033
        ModEntry.Loot.ResetPlans();
        this.Monitor.Log($"Found {this.Known.Count} garbage cans ({this.Known.Values.Count(p => p.Source != "Native")} placed or changed by this mod; {scanned} maps scanned, the rest reused) in {watch.Elapsed.TotalMilliseconds:0.0} ms.", LogLevel.Trace);
    }

    /// <summary>The can actions on a map's Buildings layer, from the cache unless the map was reloaded.</summary>
    private List<Found> Scan(GameLocation location, ref int scanned)
    {
        xTile.Map map = location.Map;
        string name = location.NameOrUniqueName;
        if (map == null)
            return new List<Found>();
        if (this.ScanCache.TryGetValue(name, out var cached) && ReferenceEquals(cached.Map, map))
            return cached.Cans;
        scanned++;
        List<Found> found = new();
        Layer layer = map.GetLayer("Buildings");
        if (layer != null)
        {
            for (int y = 0; y < layer.LayerHeight; y++)
            {
                for (int x = 0; x < layer.LayerWidth; x++)
                {
                    Tile tile = layer.Tiles[x, y];
                    if (tile == null)
                        continue;
                    string id = GetCanId(tile, out string external);
                    if (id != null)
                        found.Add(new Found(id, x, y, IsOldBinningArt(tile), external == null && MapEditor.HasReplaceableArt(location, x, y), external));
                }
            }
        }
        this.ScanCache[name] = (map, found);
        return found;
    }

    /// <summary>Register one can found on a map (all its tiles point at it).</summary>
    private void AddFound(GameLocation location, string id, List<Found> tiles)
    {
        Found first = tiles[0];
        BinInfo info = this.BuildInfo(id, location, first.X, first.Y);
        info.External = first.External;
        // GI-032: cans still drawn with the original Binning Skill's art (expansions ship some) are this mod's cans too
        if (info.Source == "Native" && first.OldArt)
            info.Source = "Revamped";
        // D-034: a can drawn another mod's own way keeps its art; without a bins.json row it is a base can that uses the pools (D-045)
        if (info.Source == "Native" && !first.Replaceable || first.External != null)
        {
            info.CustomArt = true;
            if (!info.HasRow)
                info.NativeTier = Tier.Default;
        }
        this.AddKnown(info);
        foreach (Found tile in tiles)
            this.TileIndex[(location.NameOrUniqueName, tile.X, tile.Y)] = id;
    }

    /// <summary>Add a can to the known cans and its location's list.</summary>
    public void AddKnown(BinInfo info)
    {
        if (this.Known.TryGetValue(info.Id, out BinInfo old) && this.ByLocation.TryGetValue(old.Location, out var oldList))
            oldList.Remove(old);
        this.Known[info.Id] = info;
        if (!this.ByLocation.TryGetValue(info.Location, out var list))
            this.ByLocation[info.Location] = list = new List<BinInfo>();
        list.Add(info);
        GameLocation location = Game1.getLocationFromName(info.Location);
        info.OnFarm = location?.IsFarm == true;
    }

    public void RemoveKnown(string id)
    {
        if (this.Known.Remove(id, out BinInfo info) && this.ByLocation.TryGetValue(info.Location, out var list))
            list.Remove(info);
    }

    private static readonly List<BinInfo> NoCans = new();

    /// <summary>The known cans on one map.</summary>
    public List<BinInfo> CansIn(string location) => location != null && this.ByLocation.TryGetValue(location, out var list) ? list : NoCans;

    /// <summary>The can whose action is on this tile, by its (possibly renamed) id.</summary>
    public string CanAt(GameLocation location, int x, int y)
    {
        if (location == null)
            return null;
        if (this.TileIndex.TryGetValue((location.NameOrUniqueName, x, y), out string id))
            return id;
        Layer layer = location.Map?.GetLayer("Buildings");
        return layer != null && x >= 0 && y >= 0 && x < layer.LayerWidth && y < layer.LayerHeight ? GetCanId(layer.Tiles[x, y]) : null;
    }

    /// <summary>
    /// GI-068: the map a farm's Jimothys raid: the farm's loot region (Farms, else DefaultRegion), then Targets[region].
    /// A region the editor has no target for (a mod added later) raids its map with the most cans. Null = no raids.
    /// </summary>
    public string JimothyTarget(GameLocation farm)
    {
        JimothyData data = this.Jimothy;
        string name = farm?.NameOrUniqueName ?? "Farm";
        string region = data.Farms != null && data.Farms.TryGetValue(name, out string r) && !string.IsNullOrWhiteSpace(r) ? r : data.DefaultRegion ?? "Vanilla";
        string target;
        if (data.Targets != null && data.Targets.TryGetValue(region, out target))
            return string.IsNullOrWhiteSpace(target) || !this.CansAllowed(Game1.getLocationFromName(target)) ? null : target;
        target = this.Known.Values
            .Where(p => p.Source != PersonalCans.Source && string.Equals(ModEntry.Loot.Tables.RegionFor(p.Location, p.LootRegion), region, StringComparison.OrdinalIgnoreCase))
            .GroupBy(p => p.Location).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
        return target;
    }

    /// <summary>Whether a tile uses the original Binning Skill mod's can tilesheet.</summary>
    public static bool IsOldBinningArt(Tile tile) => tile?.TileSheet?.ImageSource?.Contains("BinningSkillCans", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// B7: other mods' can actions, and the can id each gives. Central Station's action names the can; its code calls the game's
    /// CheckGarbage with "Pathoschild.CentralStation_&lt;name&gt;".
    /// </summary>
    private static readonly (string Prefix, string IdPrefix, string External)[] OtherCanActions =
    {
        ("Pathoschild.CentralStation GarbageCan ", "Pathoschild.CentralStation_", "CentralStation")
    };

    /// <summary>Get the garbage can ID from a Buildings tile's Action property, if it has one.</summary>
    public static string GetCanId(Tile tile) => GetCanId(tile, out _);

    public static string GetCanId(Tile tile, out string external)
    {
        external = null;
        if (tile == null)
            return null;
        if (!tile.Properties.TryGetValue("Action", out PropertyValue value) && !tile.TileIndexProperties.TryGetValue("Action", out value))
            return null;
        string action = value?.ToString();
        if (string.IsNullOrEmpty(action))
            return null;
        if (action.StartsWith("Garbage ", StringComparison.OrdinalIgnoreCase))
        {
            string[] parts = action.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 ? NormalizeId(parts[1]) : null;
        }
        foreach ((string prefix, string idPrefix, string kind) in OtherCanActions)
        {
            if (action.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && action.Length > prefix.Length)
            {
                external = kind;
                return idPrefix + action.Substring(prefix.Length).Trim();
            }
        }
        return null;
    }

    /// <summary>The bins.json row for a can: our own placed can (by id), an Override row (by id, then by tile), or a row on this tile.</summary>
    private BinPlacement FindPlacement(string id, string asset, int x, int y)
    {
        bool OnAsset(BinPlacement p) => asset != null && p.Asset != null && asset.EndsWith(p.Asset.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
        List<BinPlacement> byId = id != null && this.RowsById.TryGetValue(id, out var rows) ? rows : NoRows;
        List<BinPlacement> byTile = this.RowsByTile.TryGetValue((x, y), out rows) ? rows : NoRows;
        return byId.FirstOrDefault(p => !p.Override)
            ?? byId.FirstOrDefault(p => p.Override && (p.Asset == null || OnAsset(p)))
            ?? byTile.FirstOrDefault(OnAsset);
    }

    private BinInfo BuildInfo(string id, GameLocation location, int x, int y)
    {
        // GI-032: a can standing where this mod places one is this mod's can, whatever ID the map gave it
        string asset = location.mapPath.Value?.Replace('\\', '/');
        BinPlacement placement = this.FindPlacement(id, asset, x, y);
        string locationName = location.NameOrUniqueName;
        return new BinInfo
        {
            Id = id,
            Location = locationName,
            X = x,
            Y = y,
            NativeTier = placement != null ? TierExtensions.Parse(placement.Tier) : Tier.Default,
            Themes = placement?.Themes ?? new List<string>(),
            Region = RegionOf(locationName, placement?.LootRegion),
            Source = placement != null && !placement.Override ? "Revamped" : "Native",
            Style = placement?.Style != null ? StyleOf(placement.Style) : (this.Config.WoodStyleLocations?.Contains(locationName, StringComparer.OrdinalIgnoreCase) == true ? 1 : 0),
            // GI-064 / B3: read for override rows on the map's own cans as well as our cans
            LootGroups = placement?.LootGroups,
            HiddenGroups = placement?.HiddenGroups,
            TrashGroups = placement?.TrashGroups,
            HiddenTrashGroups = placement?.HiddenTrashGroups,
            Water = placement?.Water is { Length: >= 2 } water ? water : null,
            LootRegion = placement?.LootRegion,
            Pool = Enum.TryParse(placement?.Pool, true, out PoolMode mode) ? mode : PoolMode.Auto,
            HasRow = placement != null
        };
    }

    public BinInfo ResolveCan(string id, GameLocation location, Vector2 tile) => this.Resolve(NormalizeId(id), location, tile);

    private BinInfo Resolve(string id, GameLocation location, Vector2 tile)
    {
        // B5: the tile decides which can a search is for (renamed duplicates share the map's id)
        if (location != null && this.TileIndex.TryGetValue((location.NameOrUniqueName, (int)tile.X, (int)tile.Y), out string byTile))
            id = byTile;
        if (!this.Known.TryGetValue(id, out BinInfo info))
        {
            info = this.BuildInfo(id, location, (int)tile.X, (int)tile.Y);
            this.AddKnown(info);
        }
        return info;
    }

    /*********
    ** Time
    *********/
    public void OnDayStarted()
    {
        if (LocalGuest)
        {
            // split-screen: the host has found and filled the cans; a second scan from this screen's maps would lose the ones only the host has loaded
            this.Holds.Clear();
            this.Rattling.Clear();
            this.NextRattle.Clear();
            ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
            return;
        }
        this.WarnedUnderleveled.Clear();
        this.Holds.Clear();
        this.Rattling.Clear();
        this.NextRattle.Clear();
        this.LastBlockTime = 600;
        ModEntry.Loot.ResetDaily();
        this.Discover();
        if (!Context.IsMainPlayer)
        {
            ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
            return;
        }

        if (this.State.MissedGarbageNotice)
        {
            this.State.MissedGarbageNotice = false;
            DelayedAction.functionAfterDelay(this.Announce, 1500); // D-035: the usual message, the next time you're playing
        }
        this.State.StormYesterday = false; // GI-046 storm surge retired (2026-12-15): storms knock trash out of cans instead (StormKnock)
        PublishGarbageDay();

        int today = Game1.Date.TotalDays;
        if (this.State.LastProcessedDay == today)
        {
            ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
            return; // already handled (e.g. the day was reloaded)
        }
        bool firstRun = this.State.LastProcessedDay < 0;
        this.State.LastProcessedDay = today;

        if (!firstRun && (this.State.WeeklyBonusVersion < 1 || (!this.Config.GarbageDay && this.IsGarbageDay(Game1.dayOfMonth))))
            this.AssignWeeklyTiers(null); // a save from before GI-076, or no garbage truck to hand them out
        if (firstRun)
        {
            this.AssignWeeklyTiers(null);
            RollContext seed = RollContext.Now();
            for (int i = 0; i < 2; i++) // seed the world so day one isn't empty
            {
                foreach (BinInfo info in this.Known.Values)
                    this.TryFill(info, this.GetState(info.Id), 600, context: seed);
            }
            foreach (BinState state in this.State.Bins.Values)
                state.AddedToday = 0;
        }

        this.UpdateSnow();
        this.GarbageDayPending = this.Config.GarbageDay && !firstRun;
        this.TrashNightPending = true;
        if (this.GarbageDayPending && this.GarbageDayClock <= 600)
            this.RunTodaysGarbageDays();

        this.StartBlock(dayStart: true);
        if (this.State.JimothyNews != null || this.State.JimothyRaided)
        {
            string news = this.State.JimothyNews ?? "raided";
            JimothyIntegration.Announce(news);
            this.Send("Jimothy", news);
            this.State.JimothyNews = null;
            this.State.JimothyRaided = false;
        }
        this.BroadcastAll();
        ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
    }

    /// <summary>GI-037: one garbage day for the whole valley, set in the config (default Monday at 8am).</summary>
    private int GarbageDayClock => Math.Clamp(this.Config.GarbageDayHour, 6, 24) * 100;
    private bool IsGarbageDay(int dayOfMonth) => dayOfMonth % 7 == Math.Clamp(this.Config.GarbageDayOfWeek, 1, 7) % 7;

    private void RunTodaysGarbageDays()
    {
        this.GarbageDayPending = false;
        if (!this.IsGarbageDay(Game1.dayOfMonth))
            return;
        foreach (string region in this.Known.Values.Select(p => p.Region).Distinct().ToList())
            this.RunGarbageDay(region, announce: false, broadcast: false);
        ModEntry.Piles.RemoveOrphans();
        this.BroadcastAll(); // once for the whole valley, not once per region
        this.Announce();
    }

    /// <summary>The one message for garbage day, with a trash can icon (GI-037).</summary>
    private void Announce()
    {
        IconHudMessage.Show(ModEntry.I18n.Get("garbageday.message.all"), 2); // GI-062
        this.Send("Announce", "");
    }

    /// <summary>I-017: the evening before garbage day, households put the week's trash out. GI-071: everyone is told.</summary>
    private void RunTrashNight()
    {
        if (!this.IsGarbageDay(Game1.dayOfMonth + 1))
            return;
        RollContext context = RollContext.Now();
        foreach (string region in this.Known.Values.Select(p => p.Region).Distinct().ToList())
        {
            int added = 0;
            foreach (BinInfo info in this.Known.Values.Where(p => p.Region == region && p.Source != PersonalCans.Source))
            {
                if (Game1.random.NextDouble() < this.Config.TrashNightChance && this.TryFill(info, this.GetState(info.Id), Game1.timeOfDay, force: true, context: context))
                {
                    added++;
                    this.Dirty.Add(info.Id);
                }
            }
            ModEntry.Piles.OnTrashNight(region);
            this.Monitor.Log($"Trash night in {region}: {added} cans gained an item.", LogLevel.Trace);
        }
        this.BroadcastDirty();
        if (this.Config.TrashNightMessage)
        {
            ShowTrashNight();
            this.Send("TrashNight", "");
        }
    }

    /// <summary>GI-071: the trash night message, with a trash pile.</summary>
    private static void ShowTrashNight()
    {
        try
        {
            Microsoft.Xna.Framework.Graphics.Texture2D piles = Game1.content.Load<Microsoft.Xna.Framework.Graphics.Texture2D>($"Mods\\{ModEntry.ModId}\\Piles");
            Game1.addHUDMessage(new IconHudMessage(ModEntry.I18n.Get("trashnight.message"), piles, PileManager.IconSource));
        }
        catch
        {
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("trashnight.message")));
        }
    }

    public void OnTimeChanged(int time)
    {
        ModEntry.Maps.RefreshVisuals(Game1.currentLocation); // lids go back on when their time is up
        if (!Context.IsMainPlayer || time <= 600)
            return;
        if (this.GarbageDayPending && time >= this.GarbageDayClock)
            this.RunTodaysGarbageDays();
        if (this.TrashNightPending && time >= 1800)
        {
            this.TrashNightPending = false;
            if (this.Config.GarbageDay && this.Config.TrashNightChance > 0)
                this.RunTrashNight();
        }
        if (this.SnowOnClosedLids())
        {
            this.BroadcastDirty();
            ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
        }
        // a block starts when the clock reaches it or jumps past it (festivals end hours later than they began)
        int block = LootEngine.BlockStart(time);
        if (block <= this.LastBlockTime)
            return;
        this.LastBlockTime = block;
        this.StartBlock(dayStart: false);
        this.Send("Block", false); // farmhands apply the same per-block reset themselves
        this.BroadcastDirty();
        ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
    }

    /// <summary>Open a new time block: cans can be searched again and may gain an item.</summary>
    public void StartBlock(bool dayStart)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int blockStart = LootEngine.BlockStart(Game1.timeOfDay);
        ModEntry.Events.RefreshRunning(blockStart); // C5: once per block, not per roll
        RollContext context = RollContext.Now(); // GI-052: worked out once for the whole pass
        foreach (BinInfo info in this.Known.Values)
        {
            BinState state = this.GetState(info.Id);
            ResetBlockFlags(state, dayStart);
            if (dayStart)
            {
                state.AddedToday = 0;
                if (state.RaidedOvernight)
                {
                    // BR-028: a raided can looks searched (lid off) for the first block, but whatever is left can still be taken
                    state.RaidedOvernight = false;
                    SetOpen(state, 600 + BlockHours * 100);
                }
                if (state.Items.Count <= this.Capacity(info))
                {
                    StoredItem special = ModEntry.Loot.RollDailySpecial(info, this.EffectiveTier(info), Game1.player);
                    if (special != null)
                    {
                        state.Items.Add(special);
                        SortStack(state);
                    }
                }
            }
            this.SyncChecked(info.Id, state.LootedThisBlock);
            if (this.TryFill(info, state, blockStart, context: context))
                this.Dirty.Add(info.Id);
        }
        this.StormKnock();
        ModEntry.Events.PlaceQuestItems();
        // D-036 point 4: piles beside cans now come only from a can overflowing (GI-052); the random ones are retired
        // GI-064: measure the fish tables the next block will need in the background, a little each tick
        int next = this.NextBlockTime(blockStart);
        if (next < 2600)
            ModEntry.Loot.Fish.Prepare(this.Known.Values.Where(p => p.Water != null).Select(p => (p, this.TierForRoll(p))), next);
        this.Monitor.Log($"Time block {blockStart}: {this.Known.Count} cans, {this.Dirty.Count} changed, in {watch.Elapsed.TotalMilliseconds:0.0} ms.", LogLevel.Trace);
    }

    /// <summary>
    /// GI-046 (2026-12-15): during a storm, each time block every outdoor can has a 3% chance (StormKnockChance) that the wind
    /// knocks its top item out into its trash pile, making the pile if there is none. A full pile means the item blows away.
    /// </summary>
    private void StormKnock()
    {
        if (!Context.IsMainPlayer || !this.Config.TrashPiles || this.Config.StormKnockChance <= 0)
            return;
        int knocked = 0, lost = 0;
        foreach (BinInfo info in this.Known.Values)
        {
            if (info.Source == PersonalCans.Source || Game1.random.NextDouble() >= this.Config.StormKnockChance)
                continue; // the roll first: only a few cans need their weather looked up
            BinState state = this.GetState(info.Id);
            int top = state.Items.FindLastIndex(p => p.QuestEntry == null);
            if (top < 0)
                continue;
            GameLocation location = Game1.getLocationFromName(info.Location);
            if (location == null || !location.IsOutdoors || !location.IsLightningHere())
                continue;
            StoredItem item = state.Items[top];
            state.Items.RemoveAt(top);
            this.Dirty.Add(info.Id);
            SObject pile = ModEntry.Piles.LinkedPile(location, info.Id) ?? ModEntry.Piles.CreateLinkedPile(location, info, Game1.random, item.ItemId);
            if (pile == null || ModEntry.Piles.IsFull(pile))
            {
                lost++;
                continue;
            }
            ModEntry.Piles.AddToPile(pile, item);
            knocked++;
        }
        if (knocked + lost > 0)
            this.Monitor.Log($"Storm: {knocked} items knocked into piles, {lost} blown away.", LogLevel.Trace);
    }

    /// <summary>The per-block reset every player applies the same way (farmhands apply it on the host's "Block" message).</summary>
    private static void ResetBlockFlags(BinState state, bool dayStart)
    {
        state.LootedThisBlock = false;
        state.TouchedThisBlock = false;
        if (!dayStart)
            state.EmptiedDay = -1;
    }

    /// <summary>The tier a can rolls at: its effective tier, or the base tier for cans drawn by other mods (D-034).</summary>
    public Tier TierForRoll(BinInfo info) => info.CustomArt ? this.BaseTier(info) : this.EffectiveTier(info);

    /// <summary>Mirror our "searched this block" flag into the vanilla list so other mods (e.g. UI Info Suite) agree.</summary>
    private void SyncChecked(string id, bool looted)
    {
        var set = Game1.netWorldState.Value.CheckedGarbage;
        if (looted)
            set.Add(id);
        else
            set.Remove(id);
    }

    /// <summary>
    /// GI-052 / D-036: one can's roll for a new time block (or trash night, or the first fill).
    /// Step 1: does an item come at all (the shared base chance less 0.1 x how full the can is).
    /// Step 2: its rarity, from the can's effective tier. Step 3: into the can, or, when the can is full, the can overflows
    /// into its own pile (made if it has none; nothing if that pile is full); trash going into a pile is one of the items its sprite shows.
    /// Steps 4 and 5 (group, then item) are in <see cref="LootEngine.GenerateGrouped"/>.
    /// </summary>
    public bool TryFill(BinInfo info, BinState state, int time, bool force = false, int? forceRarity = null, RollContext context = null)
    {
        context ??= RollContext.Now();
        Random random = Game1.random;
        int max = this.Capacity(info);
        double chance = context.ItemChance(state.Items.Count(p => p.QuestEntry == null), max);
        if (Game1.player.stats.Get("Book_Trash") != 0)
            chance *= 2;
        if (info.OnFarm && info.Source == PersonalCans.Source)
            chance *= this.Config.PersonalCanFarmFillFactor; // GI-033: on the farm it fills more slowly
        if (!force && random.NextDouble() >= chance)
            return false;

        Tier tier = this.TierForRoll(info);
        int rarity = forceRarity.HasValue ? Math.Clamp(forceRarity.Value, 0, 4) : context.RollRarity(tier, random);
        if (state.Items.Count >= max)
        {
            this.OverflowToPile(info, state, tier, rarity, time, random);
            return true;
        }
        // C1: Common = trash roll; Uncommon and up = events, then own groups + one pool slot. D-049: a `_random` generic may fill several free slots.
        List<StoredItem> items = ModEntry.Loot.RollForCan(info, tier, rarity, random, max - state.Items.Count, LootEngine.BlockStart(time));
        bool added = false;
        foreach (StoredItem item in items)
        {
            if (item == null || state.Items.Count >= max)
                break; // extra picks that don't fit are dropped
            state.Items.Add(item);
            state.AddedToday++;
            added = true;
        }
        if (added)
            SortStack(state);
        if (added && !force && time == LootEngine.BlockStart(time))
            state.FilledAtBlock = BlockKey(time); // GI-074: "... Recently"
        return added;
    }

    /// <summary>GI-052 step 3 for a full can.</summary>
    private void OverflowToPile(BinInfo info, BinState state, Tier tier, int rarity, int time, Random random)
    {
        GameLocation location = Game1.getLocationFromName(info.Location);
        bool wasOverflowing = state.Overflow > 0;
        state.Overflow++;
        if (!wasOverflowing && location != null && !IsOpen(state))
            this.PlayAnimation(location, new Vector2(info.X, info.Y), info.Style, this.GetFullness(info, state), this.BaseTier(info), this.EffectiveTier(info), null, 0, info.Id, snow: state.Snow); // BR-208: the lid comes off
        this.Changed(info.Id);
        if (!this.Config.TrashPiles || location == null || info.Source == PersonalCans.Source)
            return;
        StardewValley.Object pile = ModEntry.Piles.LinkedPile(location, info.Id);
        if (pile != null && ModEntry.Piles.IsFull(pile))
            return; // its pile is full: nothing this time
        // GI-045: an uncommon-or-better item is rolled first, so a new pile can show it; trash takes the form of one of the pile's own items
        StoredItem item = rarity == 0 ? null : ModEntry.Loot.GenerateGrouped(info, tier, time, rarity, random);
        pile ??= ModEntry.Piles.CreateLinkedPile(location, info, random, item?.ItemId);
        if (pile == null)
            return;
        if (rarity == 0)
        {
            string[] shown = PileManager.ItemsShown(pile);
            item = new StoredItem { ItemId = shown[random.Next(shown.Length)], Stack = 1, Rarity = 0 };
        }
        if (item != null)
            ModEntry.Piles.AddToPile(pile, item);
    }

    /// <summary>A time block today, as one number (the day and the block's start time).</summary>
    public static int BlockKey(int time) => Game1.Date.TotalDays * 10000 + LootEngine.BlockStart(time);

    public int GetFullness(BinInfo info, BinState state)
    {
        int count = state?.Items?.Count ?? 0;
        if (count == 0) return 0;
        int max = this.Capacity(info);
        if (state.Overflow > 0 && count >= max) return 3;
        return count >= max ? 2 : 1; // GI-078: filling and full follow the can's limit
    }

    /// <summary>Three or more items, or overflowing: what trash night and the dirty-ground look count as a heavy can (the old "full", kept when GI-078 moved the art to the can's limit).</summary>
    public bool HeavyLoad(BinInfo info, BinState state)
    {
        int count = state?.Items?.Count ?? 0;
        return count > 0 && (count >= 3 || (state.Overflow > 0 && count >= this.Capacity(info)));
    }

    /// <summary>
    /// GI-078 (host, each morning): a winter day of snow covers every outdoor can on that map; the snow stays until someone searches
    /// the can (and while it still snows, only until the lid goes back on: <see cref="SnowOnClosedLids"/>), and goes when winter ends. Snow only shows on winter maps (indoors and the Desert never have it).
    /// </summary>
    private void UpdateSnow()
    {
        foreach (BinInfo info in this.Known.Values)
        {
            GameLocation location = Game1.getLocationFromName(info.Location);
            bool winter = location != null && CanArt.SnowShows(location);
            if (winter && location.IsSnowingHere())
                this.GetState(info.Id).Snow = true;
            else if (!winter && this.PeekState(info.Id) is { Snow: true } state)
                state.Snow = false;
        }
    }

    /// <summary>
    /// GI-078 follow-up (host, every 10 minutes in winter): while it snows, a searched can stays clear only until its lid goes
    /// back on; then the snow piles up on it again.
    /// </summary>
    private bool SnowOnClosedLids()
    {
        if (!Game1.IsWinter || this.Known.Count == 0)
            return false;
        Dictionary<string, bool> snowing = new(StringComparer.OrdinalIgnoreCase);
        bool changed = false;
        foreach (BinInfo info in this.Known.Values)
        {
            BinState state = this.PeekState(info.Id);
            if (state == null || state.Snow || IsOpen(state))
                continue;
            if (!snowing.TryGetValue(info.Location, out bool here))
            {
                GameLocation location = Game1.getLocationFromName(info.Location);
                snowing[info.Location] = here = location != null && CanArt.SnowShows(location) && location.IsSnowingHere();
            }
            if (!here)
                continue;
            state.Snow = true;
            this.Dirty.Add(info.Id);
            changed = true;
        }
        return changed;
    }

    /*********
    ** Garbage day
    *********/
    public void RunGarbageDay(string regionId, bool announce = true, bool broadcast = true)
    {
        int emptied = 0;
        foreach (BinInfo info in this.Known.Values.Where(p => p.Region == regionId && p.Source != PersonalCans.Source))
        {
            BinState state = this.GetState(info.Id);
            if (state.Items.Count > 0)
                emptied++;
            Statistics.RecordLost(state.Items.Count(p => p.QuestEntry == null)); // GI-039
            state.Items.RemoveAll(p => p.QuestEntry == null); // BR-102: the truck leaves quest items
            state.Pressure = 0;
            state.Overflow = 0;
            state.EmptiedDay = Game1.Date.TotalDays;
            state.LootedThisBlock = true; // GI-044: nothing left to search until the next time block
            this.SyncChecked(info.Id, true);
        }
        this.AssignWeeklyTiers(regionId);
        ModEntry.Piles.OnGarbageDay(regionId);

        if (!this.Known.Values.Any(p => p.Region == regionId))
            return;
        if (this.Config.GarbageDayEffects && Game1.timeOfDay > 600)
        {
            // BR-037: the truck leaves every can with its lid off until the next time block
            int restoreAt = this.NextBlockTime(Game1.timeOfDay);
            foreach (BinInfo info in this.Known.Values.Where(p => p.Region == regionId && p.Source != PersonalCans.Source))
                SetOpen(this.GetState(info.Id), restoreAt);
        }
        this.Send("Truck", regionId);
        this.PlayTruck(regionId);
        if (announce)
            this.Announce();
        if (broadcast)
            this.BroadcastAll();
        this.Monitor.Log($"Garbage day in {regionId}: emptied {emptied} cans.", LogLevel.Trace);
    }

    /// <summary>What every player sees and hears when the truck empties a region: the message, and for cans in view the lids popping one after another, each with a wave.</summary>
    private void PlayTruck(string regionId)
    {
        // GI-037: only the map you're on is emptied can by can (with sound and lids); everywhere else it is already done
        GameLocation location = Game1.currentLocation;
        if (location == null || this.GetRegion(location.NameOrUniqueName) != regionId)
            return;
        DelayedAction.playSoundAfterDelay("busDriveOff", 1300);
        if (!this.Config.GarbageDayEffects || Game1.timeOfDay <= 600)
            return;

        int delay = 200;
        foreach (BinInfo info in this.CansIn(location.NameOrUniqueName).Where(p => p.Region == regionId && p.Source != PersonalCans.Source).OrderBy(p => p.X + p.Y).ToList())
        {
            this.Holds.Add(info.Id);
            Vector2 tile = new(info.X, info.Y);
            DelayedAction.functionAfterDelay(() =>
            {
                this.Holds.Remove(info.Id);
                if (Game1.currentLocation == location)
                {
                    this.PlayAnimation(location, tile, info.Style, 0, this.BaseTier(info), this.EffectiveTier(info), null, 0, info.Id, tell: false, snow: this.PeekState(info.Id)?.Snow == true); // every player on the map plays the truck themselves
                    if (this.Config.ShowSoundRing)
                        ModEntry.Ring.Start(location, tile, Math.Max(1, this.Config.GarbageDayWaveRadius), visualOnly: true); // small, and nobody comes to look
                }
                ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
            }, delay);
            delay += Math.Max(0, this.Config.GarbageTruckCanDelayMs);
        }
        ModEntry.Maps.RefreshVisuals(location);
    }

    /// <summary>The clock time the next time block starts after the given time.</summary>
    private int NextBlockTime(int time)
    {
        int step = BlockHours * 100;
        return 600 + ((Math.Max(600, time) - 600) / step + 1) * step;
    }

    /// <summary>GI-076: hand out this week's tier bonuses, region by region (see <see cref="WeeklyBonus"/>). Crafted cans and cans with other mods' art don't count and take none.</summary>
    public void AssignWeeklyTiers(string regionId)
    {
        bool oldSave = this.State.WeeklyBonusVersion < 1; // only knows when a can was searched, not whether anything came out
        if (regionId == null)
            this.State.WeeklyBonusVersion = 1;
        int today = Game1.Date.TotalDays;
        foreach (var group in this.Known.Values.GroupBy(p => p.Region))
        {
            if (regionId != null && group.Key != regionId)
                continue;
            foreach (BinInfo info in group)
                this.GetState(info.Id).WeeklyBonus = 0;
            if (!this.Config.WeeklyTierBonus)
                continue;
            List<WeeklyBonus.Can> cans = new();
            foreach (BinInfo info in group.Where(p => !p.CustomArt && p.Source != PersonalCans.Source))
            {
                BinState state = this.GetState(info.Id);
                int last = oldSave ? Math.Max(state.LastLootedDay, state.LastSearchedDay) : state.LastLootedDay;
                cans.Add(new WeeklyBonus.Can(info.Id, last >= 0 && last >= today - 7, this.BaseTier(info) < Tier.Prismatic));
            }
            foreach ((string id, int bonus) in WeeklyBonus.Assign(cans, this.Config.WeeklyBonusOnePercent, this.Config.WeeklyBonusTwoPercent, this.Config.WeeklyBonusTopCan, Game1.random))
                this.GetState(id).WeeklyBonus = bonus;
        }
    }

    /*********
    ** Looks
    *********/
    public static int StyleOf(string style) => string.Equals(style, "Wood", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

    /// <summary>
    /// GI-078 follow-up: the rarest item sits on top (the end of the list, taken first), then the next rarest; items of the same
    /// rarity keep the order they came in. So the first search of a can always plays the lid effect for its best find.
    /// </summary>
    public static void SortStack(BinState state)
    {
        if (state?.Items == null || state.Items.Count < 2)
            return;
        List<StoredItem> sorted = state.Items.Select((item, index) => (item, index)).OrderBy(p => p.item?.Rarity ?? 0).ThenBy(p => p.index).Select(p => p.item).ToList();
        state.Items.Clear();
        state.Items.AddRange(sorted);
    }

    public static bool IsOpen(BinState state) => state != null && state.OpenDay == Game1.Date.TotalDays && Game1.timeOfDay < state.OpenUntil;

    private static void SetOpen(BinState state, int until)
    {
        if (ModEntry.Config.OpenLidMinutes <= 0)
            return;
        int today = Game1.Date.TotalDays;
        if (!IsOpen(state))
            state.LidGone = false; // a fresh opening: the lid is somewhere nearby again
        state.OpenUntil = state.OpenDay == today ? Math.Max(state.OpenUntil, until) : until; // every reach keeps it open a little longer
        state.OpenDay = today;
    }

    /// <summary>GI-034: put every lid back on (used by `br block`).</summary>
    public void CloseAllLids()
    {
        foreach (BinInfo info in this.Known.Values)
        {
            BinState state = this.PeekState(info.Id);
            if (state == null)
                continue;
            state.OpenUntil = 0;
            state.LidGone = false;
        }
        this.LeanSides.Clear();
        ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
    }

    /// <summary>The index of the art a can should show right now (see <see cref="CanArt"/>).</summary>
    public int GetLook(BinInfo info)
    {
        BinState state = this.PeekState(info.Id);
        // a rattling, flying or beside-the-can lid is drawn as its own sprite (GI-078)
        bool open = (IsOpen(state) && !this.Holds.Contains(info.Id)) || this.Rattling.Contains(info.Id) || this.LidInAir.Contains(info.Id) || this.LidBeside(info, state);
        return CanArt.Look(info.Style, this.GetFullness(info, state), this.BaseTier(info), this.EffectiveTier(info), open, state?.Snow == true);
    }

    public void OnWarped(GameLocation location)
    {
        CatchLoose(location);
        if (location == null)
            return;
        this.Rattling.Clear(); // sprites don't follow the player between maps
        if (this.CansIn(location.NameOrUniqueName).Count == 0 && this.CansAllowed(location))
        {
            // a map that wasn't there this morning (built today, or a mod's instanced map): add its cans
            try
            {
                int scanned = 0;
                foreach (var group in this.Scan(location, ref scanned).GroupBy(p => p.Id, StringComparer.OrdinalIgnoreCase))
                {
                    string id = group.Key;
                    for (int n = 1; this.Known.ContainsKey(id); n++)
                        id = $"{group.Key}_{n}";
                    this.AddFound(location, id, group.OrderBy(p => p.Y).ThenBy(p => p.X).ToList());
                }
            }
            catch { /* scanned again next morning */ }
        }
        ModEntry.Maps.RefreshVisuals(location);
    }

    /*********
    ** Multiplayer: the host owns every can's state; everyone else mirrors it and asks the host to change it
    *********/
    public void Send<T>(string type, T message, long? to = null)
    {
        if (!Context.IsMultiplayer)
            return;
        this.Helper.Multiplayer.SendMessage(message, type, new[] { ModEntry.ModId }, to.HasValue ? new[] { to.Value } : null);
    }

    /// <summary>Host: tell everyone a can changed, and redraw it here.</summary>
    public void Changed(string id)
    {
        if (OwnsState && this.State.Bins.TryGetValue(id, out BinState state))
            this.Send("Bin", new BinMessage { Id = id, State = state });
        ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
    }

    public void BroadcastAll(long? to = null)
    {
        if (!Context.IsMainPlayer)
            return;
        this.Dirty.Clear();
        this.SendRules(to);
        this.Send("State", this.State.Bins, to);
    }

    /// <summary>Host: note a can another part of the mod changed, so the next update sends it.</summary>
    public void MarkDirty(string id) => this.Dirty.Add(id);

    /// <summary>
    /// Host: a crafted can was picked up. What was in it and the modules fitted to it drop where it stood; its record goes too, so
    /// nothing is lost when the can is put down somewhere else.
    /// </summary>
    public void EmptyRemovedCan(GameLocation location, string id, Vector2 tile)
    {
        if (!Context.IsMainPlayer || location == null || !this.State.Bins.Remove(id, out BinState state))
            return;
        this.Dirty.Remove(id);
        this.Send("Bin", new BinMessage { Id = id, State = new BinState() }); // farmhands forget what was in it too
        List<Item> drops = (state.Items ?? new()).Select(LootEngine.CreateItem).Where(p => p != null).ToList();
        for (int tier = 1; tier <= Math.Min(state.UpgradedTier, TierExtensions.Count - 1); tier++)
            drops.Add(ItemRegistry.Create(ItemManager.ModuleId((Tier)tier)));
        foreach (Item drop in drops)
            Game1.createItemDebris(drop, tile * 64f + new Vector2(32f, 32f), -1, location);
    }

    /// <summary>Host: send only the cans whose contents changed since the last update.</summary>
    public void BroadcastDirty()
    {
        if (!Context.IsMainPlayer || this.Dirty.Count == 0)
            return;
        Dictionary<string, BinState> changed = new(StringComparer.OrdinalIgnoreCase);
        foreach (string id in this.Dirty)
        {
            if (this.State.Bins.TryGetValue(id, out BinState state))
                changed[id] = state;
        }
        this.Dirty.Clear();
        this.Send("States", changed);
    }

    /// <summary>Set a can's module tier (-1 = none). Goes through the host.</summary>
    public void RequestTier(string id, int upgradedTier)
    {
        if (OwnsState)
        {
            this.GetState(id).UpgradedTier = upgradedTier;
            this.Changed(id);
        }
        else
        {
            this.GetState(id).UpgradedTier = upgradedTier; // shown at once; the host's answer confirms it
            ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
            this.Send("SetTier", new BinMessage { Id = id, State = new BinState { UpgradedTier = upgradedTier } }, Game1.MasterPlayer.UniqueMultiplayerID);
        }
    }

    public void OnMessage(StardewModdingAPI.Events.ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != ModEntry.ModId)
            return;
        if (LocalGuest && e.Type is ("State" or "States" or "Bin" or "Block" or "Rules"))
        {
            // split-screen: this player already looks at the host's own data, so only redraw (a copy must not replace it)
            if (e.Type == "Bin")
            {
                BinMessage changed = e.ReadAs<BinMessage>();
                if (IsOpen(changed.State) && !this.Pending.ContainsKey(changed.Id) && !this.LidInAir.Contains(changed.Id) && !this.ShowsLean(changed.Id))
                    this.HoldLean(changed.Id);
            }
            ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
            return;
        }
        switch (e.Type)
        {
            case "Hello" when Context.IsMainPlayer:
                this.BroadcastAll(e.FromPlayerID);
                break;
            case "State" when !Context.IsMainPlayer:
                this.State.Bins = new Dictionary<string, BinState>(e.ReadAs<Dictionary<string, BinState>>() ?? new(), StringComparer.OrdinalIgnoreCase);
                ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
                break;
            case "States" when !Context.IsMainPlayer:
                foreach ((string id, BinState state) in e.ReadAs<Dictionary<string, BinState>>() ?? new())
                    this.State.Bins[id] = state;
                ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
                break;
            case "Block" when !Context.IsMainPlayer:
                {
                    bool dayStart = e.ReadAs<bool>();
                    foreach (BinState state in this.State.Bins.Values)
                        ResetBlockFlags(state, dayStart);
                    ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
                }
                break;
            case "TrashNight" when !Context.IsMainPlayer:
                ShowTrashNight();
                break;
            case "Bin" when !Context.IsMainPlayer:
                {
                    BinMessage message = e.ReadAs<BinMessage>();
                    bool wasOpen = IsOpen(this.PeekState(message.Id));
                    this.State.Bins[message.Id] = message.State;
                    if (!wasOpen && IsOpen(message.State) && !this.Pending.ContainsKey(message.Id) && !this.LidInAir.Contains(message.Id))
                        this.HoldLean(message.Id);
                    ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
                }
                break;
            case "SetTier" when Context.IsMainPlayer:
                {
                    BinMessage message = e.ReadAs<BinMessage>();
                    this.GetState(message.Id).UpgradedTier = Math.Clamp(message.State.UpgradedTier, -1, TierExtensions.Count - 1);
                    this.Changed(message.Id);
                }
                break;
            case "Search" when Context.IsMainPlayer:
                this.Send("Loot", this.HostSearch(e.ReadAs<SearchRequest>()), e.FromPlayerID);
                break;
            case "Loot":
                this.FinishSearch(e.ReadAs<SearchResult>(), Game1.player);
                break;
            case "Wave":
                {
                    WaveMessage wave = e.ReadAs<WaveMessage>();
                    if (this.Config.ShowSoundRing && Game1.currentLocation?.NameOrUniqueName == wave.Location)
                        ModEntry.Ring.Start(Game1.currentLocation, new Vector2(wave.X, wave.Y), wave.Radius, visualOnly: true, rarity: wave.Rarity);
                }
                break;
            case "Rules" when !Context.IsMainPlayer:
                Received = e.ReadAs<HostRules>();
                ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
                break;
            case "Lid":
            case "Dig":
            case "Toss":
                this.ReplayEffect(e.Type, e.ReadAs<EffectMessage>());
                break;
            case "Jimothy" when !Context.IsMainPlayer:
                JimothyIntegration.Announce(e.ReadAs<string>());
                break;
            case "Truck" when !Context.IsMainPlayer:
                this.PlayTruck(e.ReadAs<string>());
                break;
            case "Announce" when !Context.IsMainPlayer:
                IconHudMessage.Show(ModEntry.I18n.Get("garbageday.message.all"), 2); // GI-062
                break;
        }
    }

    /*********
    ** Rummaging
    *********/
    /// <summary>Handle a player searching a can. Replaces <see cref="GameLocation.CheckGarbage"/>. Runs for whoever clicked; the host hands out the items.</summary>
    public bool Rummage(GameLocation location, string id, Vector2 tile, Farmer who, bool playAnimations, bool reactNpcs)
    {
        // B2: copies of cans on festival / event maps, and any can while an event or festival is on, do nothing
        if (!this.CanSearchNow(location))
            return false;
        id = NormalizeId(id);
        BinInfo info = this.Resolve(id, location, tile);
        id = info.Id;
        BinState state = this.GetState(id);
        Tier baseTier = this.BaseTier(info);

        if (ModEntry.Items.TryApplyModule(location, info, state, baseTier, who))
            return true;
        // GI-074: a right click with the Module Remover in hand searches like an empty hand; the Remover only works when swung

        int required = ModEntry.Skill.GetRequiredLevel(baseTier);
        Tier? picker = ItemManager.GetActivePicker(who); // GI-055: only while switched on
        bool pickerOpens = picker.HasValue && picker.Value >= baseTier; // D-024: a picker opens every tier up to its own
        if (ModEntry.Skill.GetLevelForTiers(who) < required && !pickerOpens)
        {
            // BR-072: every click shows the message afresh
            Hud.Fresh(new HUDMessage(ModEntry.I18n.Get("skill.required_level", new { level = required, tier = ModEntry.I18n.Get($"tier.{baseTier}") }), HUDMessage.error_type), ModEntry.ModId + "_Level");
            location.localSound("cancel");
            Game1.haltAfterCheck = false;
            return true;
        }

        if (state.LootedThisBlock || this.Pending.ContainsKey(id))
        {
            Game1.haltAfterCheck = false;
            return true;
        }

        // GI-074: a short wait between pulls; a click in the second half of it is kept and pulls when it ends, if you're still in reach
        double nowMs = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        double cooldown = Math.Max(0, this.Config.PullCooldownSeconds) * 1000;
        if (nowMs < this.NextPullAt)
        {
            if (nowMs >= this.NextPullAt - cooldown / 2)
                this.QueuedPull = (location, id, tile, playAnimations, reactNpcs);
            Game1.haltAfterCheck = false;
            return true;
        }
        this.NextPullAt = nowMs + cooldown;
        this.QueuedPull = null;

        SearchRequest request = new() { Id = id, Location = location.NameOrUniqueName, X = (int)tile.X, Y = (int)tile.Y, TakeAll = this.Config.TakeAllOnSearch, Player = Game1.player.UniqueMultiplayerID };
        this.Pending[id] = (location, tile, playAnimations, reactNpcs);
        if (OwnsState)
            this.FinishSearch(this.HostSearch(request), who);
        else
        {
            this.Send("Search", request, Game1.MasterPlayer.UniqueMultiplayerID);
            DelayedAction.functionAfterDelay(() => this.Pending.Remove(id), 3000); // don't stay stuck if the host never answers
        }
        return true;
    }

    private readonly PerScreen<double> NextPullAtScreens = new();
    private double NextPullAt { get => this.NextPullAtScreens.Value; set => this.NextPullAtScreens.Value = value; }
    private readonly PerScreen<(GameLocation Location, string Id, Vector2 Tile, bool Animations, bool React)?> QueuedPullScreens = new();
    private (GameLocation Location, string Id, Vector2 Tile, bool Animations, bool React)? QueuedPull { get => this.QueuedPullScreens.Value; set => this.QueuedPullScreens.Value = value; }

    /// <summary>GI-074: pull the queued item once the cooldown is over, if you're still in the same place and in reach (hands, plus the picker's reach).</summary>
    public void UpdatePullQueue()
    {
        if (this.QueuedPull is not { } pull)
            return;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (now < this.NextPullAt)
            return;
        this.QueuedPull = null;
        Farmer who = Game1.player;
        int reach = 1 + (ItemManager.GetActivePicker(who) is Tier picker ? ItemManager.PickerReach(picker) : 0);
        if (who.currentLocation != pull.Location || !Context.IsPlayerFree || Math.Max(Math.Abs(pull.Tile.X - who.Tile.X), Math.Abs(pull.Tile.Y - who.Tile.Y)) > reach)
            return;
        this.Rummage(pull.Location, pull.Id, pull.Tile, who, pull.Animations, pull.React);
    }

    /// <summary>Host: take the top item (or everything) out of a can for whoever asked.</summary>
    private SearchResult HostSearch(SearchRequest request)
    {
        string id = request.Id;
        SearchResult result = new() { Id = id };
        if (!this.Known.TryGetValue(id, out BinInfo info))
        {
            GameLocation where = Game1.getLocationFromName(request.Location);
            if (where == null)
            {
                result.Refused = true;
                return result;
            }
            info = this.Resolve(id, where, new Vector2(request.X, request.Y));
        }
        BinState state = this.GetState(id);
        if (state.LootedThisBlock)
        {
            result.Refused = true;
            return result;
        }

        // GI-078: the lid starts from the frame it rested on, with the snow it had; searching knocks the snow off
        int fullnessBefore = this.GetFullness(info, state);
        bool lidWasBeside = this.LidBeside(info, state);
        result.Snow = state.Snow;
        state.Snow = false;

        // GI-012: each click takes the top item (or everything, by config). The can counts as searched for the block once it's empty.
        result.FirstTouch = !state.TouchedThisBlock;
        result.WasOpen = IsOpen(state);
        state.TouchedThisBlock = true;
        state.LastSearchedDay = Game1.Date.TotalDays;
        state.LastSearchedTime = Game1.timeOfDay;
        state.EmptiedDay = -1;
        // BR-102: a quest item stays in the can for anyone not (yet) on that step of its quest
        Farmer searcher = Game1.GetPlayer(request.Player) ?? Game1.player;
        bool CanTake(StoredItem p) => p.QuestEntry == null || ModEntry.Events.CanTakeQuestItem(searcher, p.QuestEntry);
        SortStack(state); // cans saved before 0.30.0 may hold an unsorted stack
        if (state.Items.Any(CanTake))
        {
            if (request.TakeAll)
            {
                result.Items.AddRange(Enumerable.Reverse(state.Items).Where(CanTake));
                state.Items.RemoveAll(CanTake);
            }
            else
            {
                int top = state.Items.FindLastIndex(p => CanTake(p));
                result.Items.Add(state.Items[top]);
                state.Items.RemoveAt(top);
            }
        }
        if (result.Items.Count > 0)
            state.LastLootedDay = Game1.Date.TotalDays;
        if (state.Items.Count == 0)
        {
            state.LootedThisBlock = true;
            state.Overflow = 0;
            this.SyncChecked(id, true);
        }
        SetOpen(state, Utility.ModifyTime(Game1.timeOfDay, Math.Max(10, this.Config.OpenLidMinutes)));
        result.LidWasBeside = lidWasBeside;
        if (!result.WasOpen && !lidWasBeside && result.Items.Any(p => p.Rarity >= 4))
            state.LidGone = true; // the explosive opening sends the lid flying for good (one lying beside the can stays there)
        result.Style = info.Style;
        result.Fullness = fullnessBefore;
        result.Band = (int)this.BaseTier(info);
        result.Handle = (int)this.EffectiveTier(info);
        if (!result.WasOpen && request.Player != Game1.player.UniqueMultiplayerID)
            this.HoldLean(id); // their lid has to land before the resting one shows here
        this.Changed(id);
        return result;
    }

    /// <summary>The searching player's side of a search: the animation, the noise, being caught, XP and the items.</summary>
    private void FinishSearch(SearchResult result, Farmer who)
    {
        if (result == null || !this.Pending.Remove(result.Id, out var context) || result.Refused)
            return;
        string id = result.Id;
        GameLocation location = context.Location;
        this.StopRattle(location, id);
        Vector2 tile = context.Tile;
        List<StoredItem> items = result.Items ?? new();
        Tier baseTier = (Tier)result.Band, tier = (Tier)result.Handle;
        Outfit.RememberCanStyle(who, result.Style); // GI-078: the Transformer disguise takes this can's material
        int topRarity = items.Count > 0 ? items.Max(p => p.Rarity) : 0;

        if (context.Animate)
        {
            Tier? tint = tier > baseTier ? tier : null;
            if (result.WasOpen || result.LidWasBeside)
                this.PlayDig(location, tile, tint, topRarity); // GI-078: an overflowing can's lid is already on the ground
            else
                this.PlayAnimation(location, tile, result.Style, result.Fullness, baseTier, tier, tint, topRarity, id, snow: result.Snow);
        }

        // noise: one wave (and one chance to be heard) at a time per can; your own can makes none (GI-033)
        if (this.Known.TryGetValue(id, out BinInfo own) && own.Source == PersonalCans.Source)
            context.React = false;
        int radius = ModEntry.Detection.GetNoiseRadius(tier, who);
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        bool waveActive = this.Config.OneNoiseWaveAtATime && this.WaveEndsAt.TryGetValue(id, out double endsAt) && now < endsAt;
        bool caught = false;
        if (waveActive)
            ModEntry.Instance.Monitor.Log($"GI-074: {id}'s noise wave is still playing, so this pull can't be heard (one wave at a time).", StardewModdingAPI.LogLevel.Debug);
        if (!waveActive)
        {
            this.WaveEndsAt[id] = now + SoundRing.GetDurationMs(radius, topRarity);
            this.DebugHiddenUntil = now + SoundRing.GetDurationMs(radius, topRarity) + 1500;
            if (this.Config.ShowSoundRing && context.Animate && context.React)
            {
                ModEntry.Ring.Start(location, tile, radius, rarity: topRarity);
                this.Send("Wave", new WaveMessage { Location = location.NameOrUniqueName, X = (int)tile.X, Y = (int)tile.Y, Radius = radius, Rarity = topRarity });
            }
            bool hidden = Outfit.IsTrashForm(who); // GI-024 Trash Goblin: nobody notices a trash can rummaging in itself
            caught = context.React && !hidden && ModEntry.Detection.React(location, tile, who, radius);
            if (context.React && !caught && !hidden)
                ModEntry.Investigate.Start(location, tile, radius, who); // D-027
        }
        // BR-053: a quiet search needs at least one item out of the can; the first item of the block is the one that counts
        ModEntry.Skill.RecordSearch(who, location, items.Count(p => p.Rarity >= 2), caught, countsAsSearch: result.FirstTouch && items.Count > 0 && context.React && !waveActive);

        Outfit.OnSearched(who, spotted: caught);
        if (result.Style == 0 && items.Any(p => p.Rarity == 3))
            Outfit.TryEpicDrop(location, tile, who);
        if (result.FirstTouch)
        {
            Game1.stats.Increment("trashCansChecked");
            ModEntry.Skill.AddStat(who, $"Cans{(int)tier}", 1);
        }
        // D-026: lifetime finds, for the picker challenges
        ModEntry.Skill.AddStat(who, "Items", items.Count);
        ModEntry.Skill.AddStat(who, "RareItems", items.Count(p => p.Rarity >= 2));
        Statistics.RecordFinds(who, items, "Can"); // GI-039
        if (caught)
            ModEntry.Skill.AddStat(who, "Caught", 1);

        // GI-057: empty 1 + ceil(tier/2) on the first look; each item 2 x 2^rarity x (tier + 1)
        int xp = items.Count == 0
            ? (result.FirstTouch ? Xp.Empty((int)tier) : 0)
            : items.Sum(p => Xp.Item(p.Rarity, (int)tier));
        ModEntry.Skill.AddExperience(who, xp);

        // GI-012: each item leaves the mouth of the can and arcs toward the player
        int delay = 0;
        Vector2 aim = who.getStandingPosition(); // GI-077: every item flies to where the player stood when they looted
        foreach (StoredItem stored in items)
        {
            Item item = LootEngine.CreateItem(stored);
            if (item == null)
                continue;
            if (stored.Direct)
                who.addItemByMenuIfNecessary(item);
            else if (delay == 0)
                TossToward(location, tile, who, item, aim);
            else
            {
                DelayedAction.functionAfterDelay(() =>
                {
                    location.playSound("trashcan");
                    TossToward(location, tile, who, item, aim);
                }, delay);
            }
            delay += 220;
        }
    }

    /// <summary>
    /// GI-077: an item flies out of the can in one arc toward where the player stood when it was looted; at 60% of the arc it becomes a
    /// real dropped item that keeps its speed, and the game's own pull brings it in (see <see cref="ItemArc"/>).
    /// </summary>
    /// <param name="aim">Where the player stood when the can was looted (their standing position); where they are now if left out.</param>
    public static void TossToward(GameLocation location, Vector2 source, Farmer who, Item item, Vector2? aim = null)
    {
        if (location != Game1.currentLocation)
        {
            HandOver(who, item); // left the map before it came out: sprites only move on the map you're on
            return;
        }
        // pixel positions of the item's top-left corner (it is drawn 64x64), from the mouth of the can to a rest at the player's feet
        Vector2 from = source * 64f + new Vector2(0f, -40f);
        Vector2 to = (aim ?? who.getStandingPosition()) - new Vector2(32f, 32f) + new Vector2(Game1.random.Next(-4, 5), Game1.random.Next(-3, 4));
        ModEntry.Bins.Send("Toss", new EffectMessage { Location = location.NameOrUniqueName, ItemId = item.QualifiedItemId, FromX = from.X, FromY = from.Y, ToX = to.X, ToY = to.Y });
        PlayToss(location, item.QualifiedItemId, from, to, item);
    }

    /// <summary>Items this player has in the air.</summary>
    private static readonly PerScreen<List<(GameLocation Location, Item Item)>> InAir = new(() => new());

    private static void HandOver(Farmer who, Item item)
    {
        if (!who.addItemToInventoryBool(item))
            Game1.createItemDebris(item, who.getStandingPosition(), -1, who.currentLocation);
    }

    /// <summary>The player changed maps: whatever was still in the air goes to them, since the flight ends with the map.</summary>
    private static void CatchLoose(GameLocation now)
    {
        foreach (var toss in InAir.Value.Where(p => p.Location != now).ToList())
        {
            InAir.Value.Remove(toss);
            HandOver(Game1.player, toss.Item);
        }
    }

    /// <summary>A tossed item's flight, up to where it is let go. Everyone on the map plays it; only the machine that found it (<paramref name="item"/> set) drops the real item, which the game then shows to everyone.</summary>
    private static void PlayToss(GameLocation location, string itemId, Vector2 from, Vector2 to, Item item)
    {
        var arc = ItemArc.Plan(to.X - from.X, to.Y - from.Y);
        ParsedItemData data = ItemRegistry.GetDataOrErrorItem(itemId);
        Rectangle sourceRect = data.GetSourceRect();
        if (itemId.StartsWith("(BC)"))
            sourceRect = new Rectangle(sourceRect.X, sourceRect.Y, 16, 32);
        TemporaryAnimatedSprite flight = new(data.GetTextureName(), sourceRect, from, flipped: false, 0f, Color.White)
        {
            interval = (arc.Release + (item == null ? 3 : 0)) * 16f, // another player's copy flies on a moment, until the real item arrives
            totalNumberOfLoops = 0,
            motion = new Vector2(arc.VelocityX, arc.VelocityY),
            acceleration = new Vector2(0f, ItemArc.Gravity),
            scale = 4f,
            layerDepth = 1f
        };
        if (item != null)
        {
            InAir.Value.Add((location, item));
            flight.endFunction = _ =>
            {
                if (!InAir.Value.Remove((location, item)))
                    return; // already handed over
                // the same place and speed as the sprite, so nothing jumps; the game pulls from this very tick
                Debris debris = new(item, flight.Position, flight.Position);
                debris.chunkFinalYLevel = (int)to.Y;
                foreach (Chunk chunk in debris.Chunks)
                {
                    chunk.position.Value = flight.Position;
                    chunk.xVelocity.Value = flight.motion.X;
                    chunk.yVelocity.Value = -flight.motion.Y; // dropped items count up as positive
                    chunk.hitWall = true; // already past the can: don't bounce back off its tile
                }
                debris.timeSinceDoneBouncing = 600f;
                location.debris.Add(debris);
            };
        }
        location.temporarySprites.Add(flight);
    }

    /// <summary>Per-can time (game clock, ms) until which its current noise wave is still playing.</summary>
    private readonly PerScreen<Dictionary<string, double>> WaveEndsAtScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private Dictionary<string, double> WaveEndsAt => this.WaveEndsAtScreens.Value;
    /// <summary>The noise debug overlay hides until this time after a search (GI-013).</summary>
    private readonly PerScreen<double> DebugHiddenUntilScreens = new();
    public double DebugHiddenUntil { get => this.DebugHiddenUntilScreens.Value; private set => this.DebugHiddenUntilScreens.Value = value; }

    /// <summary>A lighter effect for reaching into a can that's already open: a rustle and some debris, no lid.</summary>
    private void PlayDig(GameLocation location, Vector2 tile, Tier? weeklyTier, int rarity, bool tell = true)
    {
        if (tell)
            this.Send("Dig", new EffectMessage { Location = location.NameOrUniqueName, X = (int)tile.X, Y = (int)tile.Y, Tint = weeklyTier.HasValue ? (int)weeklyTier.Value : -1, Rarity = rarity });
        if (location != Game1.currentLocation)
            return;
        if (rarity >= 4)
            location.localSound("explosion");
        else if (rarity == 3)
            location.localSound("crit");
        location.localSound("trashcan");
        Random random = Game1.random;
        TemporaryAnimatedSpriteList sprites = new();
        AddBits(sprites, tile, weeklyTier.HasValue ? 7 : 4, weeklyTier, rarity, random);
        location.temporarySprites.AddRange(sprites);
    }

    private int NextAnimId;

    /*********
    ** Lid rattle (F-UX-03): a closed can holding something rare gives itself away when the player comes within its noise range
    *********/
    private readonly PerScreen<HashSet<string>> RattlingScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private HashSet<string> Rattling => this.RattlingScreens.Value;
    private readonly PerScreen<Dictionary<string, double>> NextRattleScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private Dictionary<string, double> NextRattle => this.NextRattleScreens.Value;

    private static int RattleSpriteId(BinInfo info) => 890000 + (info.X * 400 + info.Y) % 100000;

    /// <summary>Called a few times a second for the local player: start a burst of rattling on any can that is due one.</summary>
    public void UpdateRattle()
    {
        if (!this.Config.LidRattle || !Context.IsPlayerFree || this.Known.Count == 0)
            return;
        GameLocation location = Game1.currentLocation;
        Farmer who = Game1.player;
        if (location == null || who == null)
            return;
        string name = location.NameOrUniqueName;
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        foreach (BinInfo info in this.CansIn(name))
        {
            if (this.Rattling.Contains(info.Id))
                continue;
            BinState state = this.PeekState(info.Id);
            if (state?.Items == null || state.Items.Count == 0 || IsOpen(state) || this.Holds.Contains(info.Id) || this.LidInAir.Contains(info.Id))
                continue;
            int rarity = Math.Min(4, state.Items.Max(p => p.Rarity));
            if (rarity < 2)
                continue;
            Vector2 tile = new(info.X, info.Y);
            int radius = ModEntry.Detection.GetNoiseRadius(this.EffectiveTier(info), who) + Outfit.RattleRangeBonus(who);
            if (Vector2.Distance(who.Tile, tile) > radius || !ModEntry.Detection.CanHear(location, tile, who.Tile, radius) || !ModEntry.Maps.UsesOurArt(location, info))
                continue;
            if (this.NextRattle.TryGetValue(info.Id, out double due) && now < due && now >= due - 10000)
                continue;

            // rare: a faint shiver now and then. epic: a proper rattle. legendary: the lid can barely stay on.
            (int burstMs, int everyMs, int pitch) = rarity switch
            {
                2 => (350, 4500, 1400),
                3 => (550, 2800, 1200),
                _ => (800, 1600, 1000)
            };
            // GI-074 / GI-078: the lid shakes where it rests: on the can in its fullness frame, or on the ground beside an overflowing can.
            // Work this out before the can is marked rattling (the beside test looks at that).
            var rest = this.LidRest(location, info, state);
            this.NextRattle[info.Id] = now + everyMs + Game1.random.Next(-300, 600);
            this.Rattling.Add(info.Id);
            ModEntry.Maps.RefreshVisuals(location);

            int spriteId = RattleSpriteId(info);
            string id = info.Id;
            location.removeTemporarySpritesWithID(spriteId);
            // GI-078 follow-up: the lid rocks through its own frames (13 to 16) around where it rests instead of shaking side to side
            int ticks = Math.Max(1, (int)(burstMs / 16.7f));
            location.temporarySprites.Add(new LidSprite(CanArt.PartsAsset(location), info.Style, this.EffectiveTier(info), state.Snow, RattleFrames(rest.Frame, rarity), ticks, rest.Position)
            {
                Seat = rest.OnCan ? tile : null,
                interval = burstMs,
                layerDepth = rest.Depth,
                id = spriteId,
                endFunction = _ =>
                {
                    this.Rattling.Remove(id);
                    ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
                }
            });
            location.localSound("trashcanlid", tile, pitch);
            if (rarity >= 3)
                DelayedAction.functionAfterDelay(() => { if (Game1.currentLocation == location) location.localSound("trashcanlid", tile, pitch + 200); }, burstMs / 2);
            if (rarity >= 4)
            {
                DelayedAction.functionAfterDelay(() => { if (Game1.currentLocation == location) location.localSound("trashcanlid", tile, pitch - 150); }, burstMs - 150);
                for (int i = 0; i < 3; i++)
                {
                    location.temporarySprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors2", new Rectangle(22 + Game1.random.Next(4) * 4, 32, 4, 4), tile * 64f + new Vector2(Game1.random.Next(13), -3 + Game1.random.Next(3)) * 4f, flipped: false, 0f, Color.White)
                    {
                        interval = 400f,
                        motion = new Vector2(Game1.random.Next(-2, 3), -3.5f),
                        acceleration = new Vector2(0f, 0.4f),
                        layerDepth = ((info.Y + 1) * 64 + 3) / 10000f,
                        scale = 4f,
                        color = Utility.getRandomRainbowColor(Game1.random),
                        delayBeforeAnimationStart = Game1.random.Next(burstMs)
                    });
                }
            }
        }
    }

    /// <summary>
    /// The rattle's frames: from where the lid rests, up toward 16 and down toward 13 and back, staying within 13 to 16.
    /// Rare: one small rock (one frame each way); epic: two rocks two frames out; legendary: three rocks as far as they go.
    /// </summary>
    public static List<int> RattleFrames(int rest, int rarity)
    {
        (int reach, int rocks) = rarity switch { 2 => (1, 1), 3 => (2, 2), _ => (3, 3) };
        int high = Math.Min(16, rest + reach), low = Math.Max(13, rest - reach);
        List<List<int>> parts = new();
        for (int i = 0; i < rocks; i++)
        {
            parts.Add(LidSprite.Path(rest, high, down: false));
            parts.Add(LidSprite.Path(high, low, down: true));
            parts.Add(LidSprite.Path(low, rest, down: false));
        }
        return LidSprite.Join(parts.ToArray());
    }

    /// <summary>A search cuts any rattle short.</summary>
    private void StopRattle(GameLocation location, string id)
    {
        if (this.Rattling.Remove(id) && this.Known.TryGetValue(id, out BinInfo info))
            location?.removeTemporarySpritesWithID(RattleSpriteId(info));
    }

    /*********
    ** The lid beside the can (GI-078: frame 14 lying on the ground, unrotated)
    *********/
    private readonly PerScreen<HashSet<string>> LidInAirScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private HashSet<string> LidInAir => this.LidInAirScreens.Value;
    private readonly PerScreen<Dictionary<string, double>> LeanHoldUntilScreens = new(() => new(StringComparer.OrdinalIgnoreCase));
    private Dictionary<string, double> LeanHoldUntil => this.LeanHoldUntilScreens.Value;
    /// <summary>Which side each can's lid falls to: 1 right, -1 left, 2 in front, -2 behind (BR-145).</summary>
    private readonly Dictionary<string, int> LeanSides = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Where the lid sprite (a 16x16 frame at 4x) goes when it lies beside the can: tucked against its side 3px over the can's edge,
    /// its bottom on the ground just below the can's base; in front, just under the base; behind, peeking 4px over the rim.
    /// </summary>
    private static Vector2 BesidePosition(int x, int y, int side) => side switch
    {
        -1 => new Vector2(x * 64 - 48, y * 64 + 8),
        2 => new Vector2(x * 64, y * 64 + 28),
        -2 => new Vector2(x * 64, y * 64 - 64),
        _ => new Vector2(x * 64 + 48, y * 64 + 8)
    };
    private static float BesideDepth(int y, int side) => side == -2 ? (y * 64 - 8) / 10000f : ((y + 1) * 64 + 2) / 10000f;
    private static float OnCanDepth(int y) => ((y + 1) * 64 + 2) / 10000f;

    /// <summary>BR-145: the lid goes to a clear side: left or right when either is open (random if both), else in front, else behind.</summary>
    private int LeanSide(GameLocation location, string id, int x, int y)
    {
        if (this.LeanSides.TryGetValue(id, out int side))
            return side;
        bool Clear(int tx, int ty)
        {
            Vector2 t = new(tx, ty);
            return location.isTilePassable(new xTile.Dimensions.Location(tx, ty), Game1.viewport) && !location.objects.ContainsKey(t)
                && location.getBuildingAt(t) == null && !location.terrainFeatures.ContainsKey(t) && location.getLargeTerrainFeatureAt(tx, ty) == null
                && location.GetFurnitureAt(t) == null;
        }
        bool right = Clear(x + 1, y), left = Clear(x - 1, y);
        side = right && left ? (Utility.CreateRandom(Game1.uniqueIDForThisGame, Game1.Date.TotalDays, x * 1000.0 + y).NextDouble() < 0.5 ? 1 : -1) : right ? 1 : left ? -1 : Clear(x, y + 1) ? 2 : -2;
        this.LeanSides[id] = side;
        return side;
    }

    /// <summary>GI-078: a closed overflowing can has its lid on the ground beside it (frame 14) instead of on top.</summary>
    public bool LidBeside(BinInfo info, BinState state) =>
        this.Config.LidLeansAgainstCan && state != null && !IsOpen(state) && this.GetFullness(info, state) == 3 && !this.Holds.Contains(info.Id) && !this.LidInAir.Contains(info.Id);

    /// <summary>Where a closed can's lid is right now: its frame, sprite position and depth.</summary>
    private (int Frame, Vector2 Position, float Depth, bool OnCan) LidRest(GameLocation location, BinInfo info, BinState state)
    {
        if (this.LidBeside(info, state))
        {
            int side = this.LeanSide(location, info.Id, info.X, info.Y);
            return (CanArt.FrameBeside, BesidePosition(info.X, info.Y, side), BesideDepth(info.Y, side), false);
        }
        int frame = CanArt.RestFrame(this.GetFullness(info, state));
        return (frame, CanArt.SeatPosition(new Vector2(info.X, info.Y), frame), OnCanDepth(info.Y), true);
    }

    /// <summary>Show or hide a can's lid lying beside it to match its state: while the can is open after a search, or while it overflows with the lid off.</summary>
    public void UpdateLean(GameLocation location, BinInfo info)
    {
        int spriteId = 880000 + (info.X * 400 + info.Y) % 100000;
        BinState state = this.PeekState(info.Id);
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        bool lean = this.Config.LidLeansAgainstCan && state != null && ((IsOpen(state) && !state.LidGone) || this.LidBeside(info, state))
            && !this.Holds.Contains(info.Id) && !this.LidInAir.Contains(info.Id) && !this.Rattling.Contains(info.Id)
            && !(this.LeanHoldUntil.TryGetValue(info.Id, out double until) && now < until);
        Tier handle = this.EffectiveTier(info);
        bool snow = state?.Snow == true;
        // the sprite is rebuilt when anything it shows changes
        int mode = lean ? 1 + (snow ? 2 : 0) + (int)handle * 4 + info.Style * 32 : 0;
        TemporaryAnimatedSprite current = location.getTemporarySpriteByID(spriteId);
        if (current != null && current.extraInfoForEndBehavior == mode)
            return;
        if (current != null)
            location.removeTemporarySpritesWithID(spriteId);
        if (mode == 0)
            return;
        int side = this.LeanSide(location, info.Id, info.X, info.Y);
        location.temporarySprites.Add(new TemporaryAnimatedSprite(CanArt.PartsAsset(location), CanArt.PartLid(info.Style, handle, CanArt.FrameBeside, snow), BesidePosition(info.X, info.Y, side), flipped: false, 0f, Color.White)
        {
            interval = 9999999f,
            layerDepth = BesideDepth(info.Y, side),
            scale = 4f,
            id = spriteId,
            extraInfoForEndBehavior = mode
        });
    }

    /// <summary>Whether this can's lid is already drawn lying beside it on this screen.</summary>
    private bool ShowsLean(string id) => this.Known.TryGetValue(id, out BinInfo info) && Game1.currentLocation?.NameOrUniqueName == info.Location
        && Game1.currentLocation.getTemporarySpriteByID(880000 + (info.X * 400 + info.Y) % 100000) != null;

    /// <summary>D-062: play another player's lid, dig or flying item here, if this player is on that map.</summary>
    private void ReplayEffect(string type, EffectMessage m)
    {
        GameLocation location = Game1.currentLocation;
        if (m == null || location?.NameOrUniqueName != m.Location)
            return;
        Tier? tint = m.Tint >= 0 ? (Tier)m.Tint : null;
        Vector2 tile = new(m.X, m.Y);
        switch (type)
        {
            case "Lid":
                if (m.Id != null)
                    this.StopRattle(location, m.Id);
                this.PlayAnimation(location, tile, m.Style, m.Fullness, (Tier)m.Band, (Tier)m.Handle, tint, m.Rarity, m.Id, tell: false, snow: m.Snow);
                break;
            case "Dig":
                this.PlayDig(location, tile, tint, m.Rarity, tell: false);
                break;
            case "Toss":
                PlayToss(location, m.ItemId, new Vector2(m.FromX, m.FromY), new Vector2(m.ToX, m.ToY), null);
                break;
        }
    }

    /// <summary>Another player opened this can: give their lid time to land (an epic flip takes about 1.3 s) before the resting one appears here.</summary>
    private void HoldLean(string id)
    {
        this.LeanHoldUntil[id] = (Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0) + 1600;
        DelayedAction.functionAfterDelay(() => ModEntry.Maps.RefreshVisuals(Game1.currentLocation), 1650);
    }

    /*********
    ** The lid flight (GI-078 section 6)
    *********/
    private const float LidGravity = 0.7f;
    /// <summary>Ticks for the hop from the rim to where the lid lies.</summary>
    private const int FallTicks = 22;
    private const float FallGravity = 0.6f;

    /// <summary>How high the lid goes before it comes back down on the rim, in tiles: common 0.75, uncommon 1.5, rare 2.5, epic 3.5.</summary>
    public static float LidHeightTiles(int rarity) => rarity switch { <= 0 => 0.75f, 1 => 1.5f, 2 => 2.5f, _ => 3.5f };

    /// <summary>
    /// The frames for both halves of a lid's flight. <paramref name="start"/> is the frame it rested on (15 empty, 14 filling, 13 full).
    /// Up: rising and falling back to the rim. Down: from the bounce on the rim to where it lies (frame 14).
    /// </summary>
    public static (List<int> Up, List<int> Down) LidFrames(int rarity, int start, int side)
    {
        const int top = CanArt.FrameTipped, front = 16, rest = CanArt.FrameBeside;
        switch (rarity)
        {
            case <= 0:
            {
                // common: rises as it sat, tips while it falls back; the bounce rocks it the other way as it falls off
                List<int> tip = side switch
                {
                    2 => LidSprite.Nearest(start, top),      // falling forward: tip back to 13...
                    -2 => LidSprite.Nearest(start, front),   // falling behind: tip forward to 16...
                    _ => new List<int> { start }              // left or right: the tilt is a rotation; the frame waits for the bounce
                };
                List<int> up = LidSprite.Repeat(start, tip.Count);
                up.AddRange(tip.GetRange(1, tip.Count - 1));
                List<int> down = side switch
                {
                    2 => LidSprite.Join(LidSprite.Nearest(top, front), LidSprite.Nearest(front, rest)),          // ...then rock forward to 16 and settle
                    -2 => LidSprite.Join(LidSprite.Path(front, 11, down: true), LidSprite.Nearest(11, rest)),  // ...then rock back to 11 and settle
                    _ => LidSprite.Nearest(tip[^1], rest)
                };
                return (up, down);
            }
            case 1: // uncommon: tip back to 13, then forward to 16 for the bounce
                return (LidSprite.Join(LidSprite.Nearest(start, top), LidSprite.Path(top, front, down: false)), LidSprite.Path(front, rest, down: true));
            case 2: // rare: rocks back and forth twice
                return (LidSprite.Join(LidSprite.Nearest(start, top), LidSprite.Path(top, front, down: false), LidSprite.Path(front, top, down: true), LidSprite.Path(top, front, down: false)), LidSprite.Path(front, rest, down: true));
            default: // epic: one full flip backwards, 13 at the bounce, then 14 and 15 as it falls off
            {
                List<int> flip = LidSprite.Path(start, LidSprite.Down(start, -1), down: true); // every frame once...
                flip.Add(start);                                                                // ...back where it began
                return (LidSprite.Join(flip, LidSprite.Path(start, top, down: true)), LidSprite.Path(top, 15, down: false));
            }
        }
    }

    /// <summary>
    /// The lid coming off, built from the can's own art (GI-078). Common to epic: it rises 0.75 to 3.5 tiles turning through its frames,
    /// comes back down on the rim, bounces, and falls beside the can (frame 14). Legendary: it blasts off flipping over and over, stops
    /// flipping once it lands, bounces away, and is gone until the can closes. Snow stays on the lid until the bounce.
    /// </summary>
    private void PlayAnimation(GameLocation location, Vector2 tile, int style, int fullness, Tier band, Tier handle, Tier? weeklyTier, int rarity, string canId = null, bool tell = true, bool snow = false)
    {
        if (tell)
            this.Send("Lid", new EffectMessage { Location = location.NameOrUniqueName, Id = canId, X = (int)tile.X, Y = (int)tile.Y, Style = style, Fullness = fullness, Band = (int)band, Handle = (int)handle, Tint = weeklyTier.HasValue ? (int)weeklyTier.Value : -1, Rarity = rarity, Snow = snow });
        if (location != Game1.currentLocation)
            return;
        rarity = Math.Clamp(rarity, 0, 4);
        bool legendary = rarity >= 4;
        int tileX = (int)tile.X, tileY = (int)tile.Y;
        int side = canId != null ? this.LeanSide(location, canId, tileX, tileY) : 1;
        int start = CanArt.RestFrame(fullness);
        Vector2 seat = CanArt.SeatPosition(tile, start);

        float v0 = MathF.Sqrt(2f * LidGravity * LidHeightTiles(rarity) * 64f);
        int upTicks = (int)MathF.Round(2f * v0 / LidGravity);
        if (canId != null && !legendary)
        {
            // the lid is in the air: its resting sprite waits until it has landed
            this.LidInAir.Add(canId);
            DelayedAction.functionAfterDelay(() => { if (this.LidInAir.Remove(canId)) ModEntry.Maps.RefreshVisuals(Game1.currentLocation); }, (int)((upTicks + FallTicks) * 16.7f) + 900);
            ModEntry.Maps.RefreshVisuals(location);
        }
        if (legendary)
            location.localSound("explosion");
        else if (rarity == 3)
            location.localSound("crit");
        location.localSound("trashcan");

        Random random = Game1.random;
        int animId = 97654 + (this.NextAnimId++ % 200); // per can, so one lid landing doesn't clear another can's animation
        string texture = CanArt.PartsAsset(location);
        TemporaryAnimatedSpriteList sprites = new();

        if (legendary)
        {
            // GI-078: a steadier blast-off than the old spin: the same arc, flipping end over end (a full turn about every half second)
            LidSprite lid = new(texture, style, handle, snow, new[] { start }, 1, seat)
            {
                LoopEvery = 2,
                interval = 4000f,
                motion = new Vector2(4f * (side == -1 ? -1 : 1), -20f), // GI-042: a flying lid heads for the open side
                acceleration = new Vector2(0f, LidGravity),
                yStopCoordinate = (int)seat.Y,
                layerDepth = 1f,
                Parent = location,
                id = animId
            };
            lid.reachedStopCoordinate = extra =>
            {
                if (!lid.Frozen)
                {
                    lid.Frozen = true; // it stops flipping when it lands
                    lid.SetFrame(CanArt.FrameFlat);
                    location.localSound("thudStep");
                }
                lid.bounce(extra);
            };
            sprites.Add(lid);
        }
        else
        {
            (List<int> upFrames, List<int> downFrames) = LidFrames(rarity, start, side);
            bool sideways = side is 1 or -1;
            float tilt = MathHelper.ToRadians(30f);
            LidSprite lid = new(texture, style, handle, snow, upFrames, upTicks, seat)
            {
                interval = upTicks * 16.7f + 600f, // a safety net: it normally ends on the rim
                motion = new Vector2(0f, -v0),
                acceleration = new Vector2(0f, LidGravity),
                yStopCoordinate = (int)seat.Y,
                layerDepth = OnCanDepth(tileY),
                Parent = location,
                id = animId
            };
            if (rarity == 0 && sideways)
                lid.RotationAt = t => t < upTicks / 2 ? 0f : -side * tilt * Math.Min(1f, (t - upTicks / 2f) / Math.Max(1f, upTicks / 2f)); // tilts away from the side it will fall to
            lid.reachedStopCoordinate = _ =>
            {
                location.removeTemporarySpritesWithID(animId);
                location.localSound("thudStep");
                if (canId != null && this.Config.LidLeansAgainstCan)
                {
                    // the bounce off the rim: a small hop toward a clear side, ending on the ground beside the can. The snow has come off by now, unless the can still has it.
                    bool snowAfter = this.PeekState(canId)?.Snow == true;
                    Vector2 to = BesidePosition(tileX, tileY, side);
                    LidSprite fall = new(texture, style, handle, snowAfter, downFrames, FallTicks, seat)
                    {
                        interval = FallTicks * 16.7f,
                        motion = new Vector2((to.X - seat.X) / FallTicks, (to.Y - seat.Y - FallGravity * FallTicks * (FallTicks - 1) / 2f) / FallTicks),
                        acceleration = new Vector2(0f, FallGravity),
                        layerDepth = BesideDepth(tileY, side),
                        endFunction = _ =>
                        {
                            location.localSound("clank");
                            this.LidInAir.Remove(canId);
                            ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
                        }
                    };
                    if (rarity == 0 && sideways)
                    {
                        const int swing = FallTicks * 6 / 10;
                        fall.rotation = -side * tilt;
                        fall.RotationAt = t => t < swing ? MathHelper.Lerp(-side * tilt, side * tilt, t / (float)swing) : MathHelper.Lerp(side * tilt, 0f, Math.Min(1f, (t - swing) / (float)(FallTicks - swing)));
                    }
                    location.temporarySprites.Add(fall);
                }
                else if (canId != null)
                    this.LidInAir.Remove(canId);
                for (int j = 0; j < 3; j++)
                {
                    location.temporarySprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(372, 1956, 10, 10), tile * 64f + new Vector2(j * 6, -3 + random.Next(3)) * 4f, flipped: false, 0.02f, Color.DimGray)
                    {
                        alpha = 0.85f,
                        motion = new Vector2(-0.6f + j * 0.3f, -1f),
                        acceleration = new Vector2(0.002f, 0f),
                        interval = 99999f,
                        layerDepth = ((tileY + 1) * 64 + 3) / 10000f,
                        scale = 3f,
                        scaleChange = 0.02f,
                        rotationChange = random.Next(-5, 6) * MathF.PI / 256f,
                        delayBeforeAnimationStart = 50
                    });
                }
            };
            sprites.Add(lid);
        }

        AddBits(sprites, tile, weeklyTier.HasValue ? 9 : 5, weeklyTier, rarity, random);
        location.temporarySprites.AddRange(sprites);
    }

    /// <summary>The bits of trash that fly out of a can. GI-060: for a rare or better find, some of them are stars in the rarity's colour.</summary>
    private static void AddBits(TemporaryAnimatedSpriteList sprites, Vector2 tile, int count, Tier? weeklyTier, int rarity, Random random)
    {
        int tileY = (int)tile.Y;
        int stars = rarity >= 2 ? Math.Min(count - 1, rarity) : 0;
        for (int i = 0; i < count; i++)
        {
            bool star = i < stars;
            sprites.Add(new TemporaryAnimatedSprite(star ? $"Mods\\{ModEntry.ModId}\\RarityStars" : "LooseSprites\\Cursors2",
                star ? new Rectangle((Math.Min(rarity, 4) - 2) * 8, 0, 8, 8) : new Rectangle(22 + random.Next(4) * 4, 32, 4, 4),
                tile * 64f + new Vector2(random.Next(13), -3 + random.Next(3)) * 4f, flipped: false, 0f, Color.White)
            {
                interval = star ? 700f : 500f,
                motion = new Vector2(random.Next(-2, 3), star ? -6f : -5f),
                acceleration = new Vector2(0f, 0.4f),
                layerDepth = ((tileY + 1) * 64 + 3) / 10000f,
                scale = star ? 3f : 4f,
                rotationChange = star ? (random.NextDouble() < 0.5 ? -1 : 1) * MathF.PI / 48f : 0f,
                color = star ? Color.White : weeklyTier?.GetColor() ?? Utility.getRandomRainbowColor(random),
                delayBeforeAnimationStart = random.Next(100)
            });
        }
    }
}
