using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.GameData.Objects;
using SObject = StardewValley.Object;

namespace BinningRevamped.Framework;

/// <summary>Trash piles (F-ENT-01, GI-031): heaps that turn up beside cans that had no room. Using one cleans it away and gives what it holds.</summary>
/// <remarks>GI-045 follow-up (2026-12-15): every pile sits on the ground. Half-buried piles go on dirt and grass, loose piles on anything else, 70% of the time.</remarks>
/// <remarks>A pile is a map object (saved, seen by every player) that can't be picked up or broken; what it holds is in its modData.</remarks>
internal sealed class PileManager
{
    /// <summary>GI-045 follow-up: half buried in soil (for dirt and grass), or a loose heap (for anything else). Legacy is an old sprite kept only so piles already in saves still show.</summary>
    private enum Kind { Buried, Loose, Legacy }

    /// <summary>
    /// Pile variants: name, sprite in assets/trash_piles.png (3 to a row), kind, and the trash drawn into it (GI-045).
    /// The names stay those of the older piles with the same items, so piles already in a save keep working.
    /// </summary>
    private static readonly (string Name, int Sprite, Kind Kind, string[] Items)[] Variants =
    {
        ("Shore1", 0, Kind.Buried, new[] { Mod("Tire"), "(O)169", "(O)171" }),                                     // row 1, col 1
        ("Shore2", 1, Kind.Buried, new[] { "(O)169", Mod("BlueBottle"), Mod("AluminumCan") }),                     // row 1, col 2
        ("Land3", 2, Kind.Loose, new[] { "(O)168", "(O)171", Mod("BlueBottle"), "(O)170" }),                        // row 1, col 3
        ("Float1", 3, Kind.Buried, new[] { Mod("Tire"), "(O)169", Mod("GreenBottle"), "(O)170" }),                 // row 2, col 1
        ("Float2", 4, Kind.Buried, new[] { Mod("Tire"), "(O)169", Mod("BlueBottle"), Mod("SixPackRings") }),       // row 2, col 2
        ("Float3", 5, Kind.Buried, new[] { "(O)169", "(O)168", Mod("AluminumCan"), Mod("Wrapper") }),              // row 2, col 3
        ("Land1", 6, Kind.Loose, new[] { "(O)747", "(O)172", Mod("Wrapper"), Mod("SixPackRings") }),               // row 3, col 1
        ("Land2", 7, Kind.Loose, new[] { "(O)748", Mod("AluminumCan"), Mod("GreenBottle"), Mod("PlasticBag") }),   // row 3, col 2
        ("Land4", 8, Kind.Loose, new[] { "(O)170", Mod("MessyShirt"), Mod("MessyShorts"), "(O)172" }),             // row 3, col 3
        ("Land5", 4, Kind.Legacy, new[] { Mod("Tire"), Mod("SixPackRings"), "(O)169", Mod("AluminumCan") })        // retired sprite; never placed now
    };

    /// <summary>GI-045 follow-up: the kind a tile asks for (the Back layer's Type is Dirt or Grass: half buried; anything else: loose), 70% of the time.</summary>
    private static Kind KindFor(GameLocation location, Vector2 tile, Random random)
    {
        string type = location.doesTileHaveProperty((int)tile.X, (int)tile.Y, "Type", "Back");
        bool soil = type != null && (type.Equals("Dirt", StringComparison.OrdinalIgnoreCase) || type.Equals("Grass", StringComparison.OrdinalIgnoreCase));
        bool follow = random.NextDouble() < 0.7;
        return soil == follow ? Kind.Buried : Kind.Loose;
    }

    /// <summary>A variant for this tile: one whose sprite shows <paramref name="shows"/> when one of the tile's kind does (then any kind), else any of the tile's kind.</summary>
    private static (string Name, int Sprite, Kind Kind, string[] Items) ChooseVariant(GameLocation location, Vector2 tile, string shows, Random random)
    {
        Kind kind = KindFor(location, tile, random);
        var ofKind = Variants.Where(p => p.Kind == kind).ToList();
        if (shows != null)
        {
            var showing = ofKind.Where(p => p.Items.Contains(shows)).ToList();
            if (showing.Count == 0)
                showing = Variants.Where(p => p.Kind != Kind.Legacy && p.Items.Contains(shows)).ToList();
            if (showing.Count > 0)
                return showing[random.Next(showing.Count)];
        }
        return ofKind[random.Next(ofKind.Count)];
    }

    private static string Mod(string name) => "(O)" + ItemManager.ItemId(name);

    /// <summary>GI-071: a pile, for the trash night message (row 3, col 1).</summary>
    public static Microsoft.Xna.Framework.Rectangle IconSource => new(0, 32, 16, 16);

    /*********
    ** GI-052: one pile per can, made by overflow
    *********/
    public static string LinkKey => ItemManager.ItemId("PileFor");

    /// <summary>The pile this can overflows into, if it has one.</summary>
    public SObject LinkedPile(GameLocation location, string canId)
        => location?.objects.Values.FirstOrDefault(p => IsPile(p) && p.modData.TryGetValue(LinkKey, out string id) && id == canId);

    public bool IsFull(SObject pile) => ReadContents(pile).Count >= this.Capacity;

    /// <summary>The trash items this pile's sprite shows (where trash going into it comes from).</summary>
    public static string[] ItemsShown(SObject pile) => VariantOf(pile)?.Items ?? AllTrash.ToArray();

    public void AddToPile(SObject pile, StoredItem item)
    {
        List<StoredItem> items = ReadContents(pile);
        items.Add(item);
        WriteContents(pile, items);
    }

    /// <summary>
    /// Make the can's pile on a free ground tile next to the can, preferring one with 3 solid sides, then 2, then any (GI-045 follow-up: never in water).
    /// <paramref name="shows"/> is the item going in, so the sprite shows it when one can.
    /// </summary>
    public SObject CreateLinkedPile(GameLocation location, BinInfo info, Random random, string shows = null)
    {
        if (location?.Map == null || Game1.eventUp || Utility.isFestivalDay(Game1.dayOfMonth, Game1.season, location.Name))
            return null;
        (int, int)[] sides = { (1, 0), (-1, 0), (0, 1), (0, -1) };
        bool OnMap(int x, int y) => location.isTileOnMap(new Vector2(x, y));
        bool Walkable(int x, int y) => OnMap(x, y) && !location.isWaterTile(x, y) && location.isTilePassable(new xTile.Dimensions.Location(x, y), Game1.viewport);
        bool Solid(int x, int y) => !OnMap(x, y) || (!location.isWaterTile(x, y) && !location.isTilePassable(new xTile.Dimensions.Location(x, y), Game1.viewport));

        List<(Vector2 Tile, int Solid)> ground = new();
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            {
                int x = info.X + dx, y = info.Y + dy;
                if ((dx == 0 && dy == 0) || (dx == 0 && dy == -1))
                    continue; // the can and its lid
                Vector2 tile = new(x, y);
                if (!Walkable(x, y) || location.objects.ContainsKey(tile) || location.terrainFeatures.ContainsKey(tile) || !location.CanItemBePlacedHere(tile))
                    continue;
                ground.Add((tile, sides.Count(s => Solid(x + s.Item1, y + s.Item2))));
            }
        if (ground.Count == 0)
            return null;
        int best = ground.Any(p => p.Solid >= 3) ? 3 : ground.Any(p => p.Solid == 2) ? 2 : 0;
        var choices = ground.Where(p => best == 0 || p.Solid >= best).ToList();
        Vector2 where = choices[random.Next(choices.Count)].Tile;
        var variant = ChooseVariant(location, where, Qualified(shows), random);
        if (!this.PlaceVariant(location, where, variant.Name, new List<StoredItem>()))
            return null;
        SObject pile = location.objects[where];
        pile.modData[LinkKey] = info.Id;
        return pile;
    }

    /// <summary>GI-052: every trash item the pile sprites show (the trash group).</summary>
    public static IReadOnlyList<string> AllTrash => allTrash ??= Variants.SelectMany(p => p.Items).Distinct().ToList();
    private static List<string> allTrash;
    private static string Qualified(string id) => id == null ? null : id.StartsWith("(") ? id : "(O)" + id;
    private static bool IsTrash(StoredItem item) => item != null && ItemRegistry.GetData(item.ItemId)?.Category == SObject.junkCategory;
    private static (string Name, int Sprite, Kind Kind, string[] Items)? VariantOf(Item pile)
    {
        string name = pile?.ItemId?.Length > Prefix.Length ? pile.ItemId.Substring(Prefix.Length) : null;
        foreach (var variant in Variants)
            if (variant.Name == name)
                return variant;
        return null;
    }

    /// <summary>Piles hold up to this many items (BR-184).</summary>
    private int Capacity => Math.Max(1, this.Config.PileCapacity);

    private readonly IModHelper Helper;
    private readonly IMonitor Monitor;
    private ModConfig Config => ModEntry.Config;
    private static string Prefix => ItemManager.ItemId("Pile_");

    public PileManager(IModHelper helper, IMonitor monitor)
    {
        this.Helper = helper;
        this.Monitor = monitor;
    }

    public static bool IsPile(Item item) => item?.ItemId != null && item.ItemId.StartsWith(Prefix);
    private static string ContentsKey => ItemManager.ItemId("PileItem");
    private static string ThanksKey => ItemManager.ItemId("PileThanks");
    /// <summary>GI-038: a pile can hold several items (a Jimothy's stash).</summary>
    private static string ListKey => ItemManager.ItemId("PileItems");
    private static string HomeKey => ItemManager.ItemId("JimothyPile");

    /// <summary>What a pile holds, without items this game no longer has (a mod was removed).</summary>
    private static List<StoredItem> ReadContents(SObject pile)
    {
        List<StoredItem> items = ReadStored(pile);
        items.RemoveAll(p => p == null || !ItemRegistry.Exists(p.ItemId));
        return items;
    }

    private static List<StoredItem> ReadStored(SObject pile)
    {
        if (pile?.modData == null)
            return new List<StoredItem>();
        try
        {
            if (pile.modData.TryGetValue(ListKey, out string list))
                return Newtonsoft.Json.JsonConvert.DeserializeObject<List<StoredItem>>(list) ?? new List<StoredItem>();
            if (pile.modData.TryGetValue(ContentsKey, out string one))
                return new List<StoredItem> { Newtonsoft.Json.JsonConvert.DeserializeObject<StoredItem>(one) };
        }
        catch { }
        return new List<StoredItem>();
    }

    /// <summary>GI-075: what a pile holds, for the hover box; the last read is kept so hovering doesn't parse it every frame.</summary>
    public static List<StoredItem> Peek(SObject pile)
    {
        string raw = pile.modData.TryGetValue(ListKey, out string list) ? list : pile.modData.TryGetValue(ContentsKey, out string one) ? one : "";
        if (raw != PeekedRaw)
        {
            PeekedRaw = raw;
            Peeked = ReadContents(pile).Where(p => p != null).ToList();
        }
        return Peeked;
    }
    private static string PeekedRaw;
    private static List<StoredItem> Peeked = new();

    private static void WriteContents(SObject pile, List<StoredItem> items)
    {
        pile.modData.Remove(ContentsKey);
        pile.modData[ListKey] = Newtonsoft.Json.JsonConvert.SerializeObject(items);
    }

    /// <summary>GI-038: put an item into a Jimothy's pile in its home: the first pile with room, else a new pile if the map has room for one. False if every pile is full and the limit is reached.</summary>
    /// <param name="from">The can item it was, when it came out of a can: its rarity and flavor stay with it.</param>
    public bool AddToHomePile(GameLocation home, Vector2 near, Item item, bool groundIfFull, StoredItem from = null)
    {
        StoredItem stored = from != null
            ? new() { ItemId = from.ItemId, Stack = from.Stack, Quality = from.Quality, Rarity = from.Rarity, Flavor = from.Flavor }
            : new() { ItemId = item.QualifiedItemId, Stack = item.Stack, Quality = item.Quality };
        int max = this.Capacity;
        foreach (SObject pile in home.objects.Values.Where(p => IsPile(p) && p.modData.ContainsKey(HomeKey)))
        {
            List<StoredItem> items = ReadContents(pile);
            if (items.Count >= max)
                continue;
            items.Add(stored);
            WriteContents(pile, items);
            return true;
        }
        if (this.Count(home) < this.Config.MaxPilesPerLocation)
        {
            Vector2? spot = null;
            for (int r = 1; r <= 6 && spot == null; r++)
            {
                foreach (Vector2 tile in Utility.getSurroundingTileLocationsArray(near).Concat(new[] { near + new Vector2(r, 0), near + new Vector2(-r, 0), near + new Vector2(0, r), near + new Vector2(0, -r) }))
                {
                    if (!home.objects.ContainsKey(tile) && home.CanItemBePlacedHere(tile))
                    {
                        spot = tile;
                        break;
                    }
                }
            }
            if (spot is Vector2 where && this.Place(home, where, stored))
            {
                SObject pile = home.objects[where];
                pile.modData[HomeKey] = "1";
                WriteContents(pile, new List<StoredItem> { stored });
                return true;
            }
        }
        if (groundIfFull)
            Game1.createItemDebris(item, near * 64f, 2, home);
        return false;
    }

    public void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (!e.NameWithoutLocale.IsEquivalentTo("Data/Objects"))
            return;
        e.Edit(asset =>
        {
            var data = asset.AsDictionary<string, ObjectData>().Data;
            foreach (var variant in Variants)
            {
                data[Prefix + variant.Name] = new ObjectData
                {
                    Name = Prefix + variant.Name,
                    DisplayName = ModEntry.I18n.Get("item.Pile.name"),
                    Description = ModEntry.I18n.Get("item.Pile.desc"),
                    Type = "Basic",
                    Category = SObject.junkCategory,
                    Price = 0,
                    Texture = $"Mods\\{ModEntry.ModId}\\Piles",
                    SpriteIndex = variant.Sprite,
                    CanBeGivenAsGift = false,
                    ExcludeFromShippingCollection = true,
                    ExcludeFromRandomSale = true,
                    ContextTags = new List<string> { "binning_revamped_pile", "not_giftable" }
                };
            }
        });
    }

    /*********
    ** Spawning (host)
    *********/
    /// <summary>A stand-in can for a pile far from any can (what it holds is rolled as a base tier can on this map).</summary>
    private BinInfo PileSource(GameLocation location, Vector2 tile) => new()
    {
        Id = Prefix + "Loose",
        Location = location.NameOrUniqueName,
        X = (int)tile.X,
        Y = (int)tile.Y,
        NativeTier = Tier.Default,
        Region = ModEntry.Bins.GetRegion(location.NameOrUniqueName),
        Source = "Pile",
        Themes = new List<string>()
    };

    /// <summary>I-017: on trash night, full cans put some trash out into their own pile (every pile beside a can is linked to it).</summary>
    public void OnTrashNight(string regionId)
    {
        if (!Context.IsMainPlayer || !this.Config.TrashPiles)
            return;
        foreach (BinInfo info in ModEntry.Bins.Known.Values.Where(p => p.Region == regionId && p.Source != PersonalCans.Source).ToList())
        {
            GameLocation location = Game1.getLocationFromName(info.Location);
            BinState state = ModEntry.Bins.PeekState(info.Id);
            if (location == null || state == null || !ModEntry.Bins.HeavyLoad(info, state) || Game1.random.NextDouble() >= this.Config.TrashNightChance)
                continue;
            SObject pile = this.LinkedPile(location, info.Id) ?? this.CreateLinkedPile(location, info, Game1.random);
            if (pile == null || this.IsFull(pile))
                continue;
            string[] shown = ItemsShown(pile);
            this.AddToPile(pile, new StoredItem { ItemId = shown[Game1.random.Next(shown.Length)], Stack = 1, Rarity = 0 });
        }
    }

    /// <summary>The truck takes every pile linked to a can it empties.</summary>
    public void OnGarbageDay(string regionId)
    {
        if (!Context.IsMainPlayer)
            return;
        foreach (var group in ModEntry.Bins.Known.Values.Where(p => p.Region == regionId && p.Source != PersonalCans.Source).GroupBy(p => p.Location))
        {
            GameLocation location = Game1.getLocationFromName(group.Key);
            if (location == null)
                continue;
            HashSet<string> cans = new(group.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
            foreach (var pair in location.objects.Pairs.ToList())
            {
                if (IsPile(pair.Value) && pair.Value.modData.TryGetValue(LinkKey, out string can) && cans.Contains(can))
                {
                    location.objects.Remove(pair.Key);
                    Statistics.RecordLost(1); // GI-039: a pile the truck took
                }
            }
        }
    }

    /// <summary>Host, on garbage day: piles whose can is gone (its mod was removed, or the can was) go with the truck too, or nothing would ever clear them.</summary>
    public void RemoveOrphans()
    {
        if (!Context.IsMainPlayer)
            return;
        Utility.ForEachLocation(location =>
        {
            if (!location.IsOutdoors)
                return true;
            foreach (var pair in location.objects.Pairs.Where(p => IsPile(p.Value)).ToList())
            {
                if (pair.Value.modData.TryGetValue(LinkKey, out string can) && !ModEntry.Bins.Known.ContainsKey(can))
                    location.objects.Remove(pair.Key);
            }
            return true;
        }, includeInteriors: false);
    }

    public int Count(GameLocation location) => location.objects.Values.Count(IsPile);

    public int Clear(GameLocation location)
    {
        int removed = 0;
        foreach (var pair in location.objects.Pairs.ToList())
        {
            if (IsPile(pair.Value) && location.objects.Remove(pair.Key))
                removed++;
        }
        return removed;
    }

    /// <summary>Test command: spawn piles around the player.</summary>
    public int Spawn(GameLocation location, int count, bool force)
    {
        int spawned = 0;
        for (int i = 0; i < count; i++)
        {
            if (this.SpawnNear(location, Game1.player.Tile, 7, null))
                spawned++;
        }
        return spawned;
    }

    /// <summary>Put one pile on a free ground tile near a point (test command), holding a roll from the nearest can.</summary>
    private bool SpawnNear(GameLocation location, Vector2 center, int radius, StoredItem contents)
    {
        List<Vector2> spots = new();
        for (int dx = -radius; dx <= radius; dx++)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                Vector2 tile = center + new Vector2(dx, dy);
                if ((dx == 0 && dy == 0) || Vector2.Distance(tile, center) > radius || !location.isTileOnMap(tile) || location.objects.ContainsKey(tile))
                    continue;
                if (this.CanHoldPile(location, (int)tile.X, (int)tile.Y))
                    spots.Add(tile);
            }
        }
        if (spots.Count == 0)
            return false;
        Vector2 where = Game1.random.ChooseFrom(spots);
        if (contents == null)
        {
            BinInfo nearest = ModEntry.Bins.Known.Values.Where(p => p.Location == location.NameOrUniqueName).OrderBy(p => Vector2.Distance(where, new Vector2(p.X, p.Y))).FirstOrDefault();
            contents = nearest != null
                ? ModEntry.Loot.Generate(nearest, ModEntry.Bins.EffectiveTier(nearest), Game1.timeOfDay, Game1.player, Game1.random)
                : ModEntry.Loot.Generate(this.PileSource(location, where), Tier.Default, Game1.timeOfDay, Game1.player, Game1.random);
        }
        return this.Place(location, where, contents);
    }

    /// <summary>Put down a pile that holds one item, its sprite chosen for the tile and the item. It can't be picked up, broken or pushed; using it cleans it up (GI-031).</summary>
    private bool Place(GameLocation location, Vector2 where, StoredItem contents)
    {
        if (Game1.eventUp || Utility.isFestivalDay(Game1.dayOfMonth, Game1.season, location.Name))
            return false; // GI-030 (bug): no piles on festival grounds
        var variant = ChooseVariant(location, where, Qualified(contents?.ItemId), Game1.random);
        SObject pile = ItemRegistry.Create<SObject>("(O)" + Prefix + variant.Name);
        pile.IsSpawnedObject = false;
        pile.CanBeGrabbed = false;
        pile.Fragility = SObject.fragility_Indestructable;
        pile.TileLocation = where;
        if (contents != null)
            pile.modData[ContentsKey] = Newtonsoft.Json.JsonConvert.SerializeObject(contents);
        return location.objects.TryAdd(where, pile);
    }

    private bool PlaceVariant(GameLocation location, Vector2 where, string variant, List<StoredItem> items)
    {
        if (Game1.eventUp || Utility.isFestivalDay(Game1.dayOfMonth, Game1.season, location.Name))
            return false;
        SObject pile = ItemRegistry.Create<SObject>("(O)" + Prefix + variant);
        pile.IsSpawnedObject = false;
        pile.CanBeGrabbed = false;
        pile.Fragility = SObject.fragility_Indestructable;
        pile.TileLocation = where;
        WriteContents(pile, items);
        return location.objects.TryAdd(where, pile);
    }

    /// <summary>GI-048: the game asks a pile whether it does anything (hand cursor, walking into it with the button held, facing it): cleaning it up.</summary>
    public static bool CheckForAction_Prefix(SObject __instance, Farmer who, bool justCheckingForActivity, ref bool __result)
    {
        if (!IsPile(__instance))
            return true;
        try
        {
            __result = justCheckingForActivity || ModEntry.Piles.TryUse(who.currentLocation, __instance.TileLocation, who);
        }
        catch (Exception ex)
        {
            ModEntry.Log($"Trash pile action failed:\n{ex}", LogLevel.Trace);
            __result = false;
        }
        return false;
    }

    /// <summary>Whether a ground tile can hold a pile (GI-045 follow-up: piles are never put in water).</summary>
    private bool CanHoldPile(GameLocation location, int x, int y)
    {
        var buildings = location.Map?.GetLayer("Buildings");
        var back = location.Map?.GetLayer("Back");
        if (back == null || back.Tiles[x, y] == null || buildings?.Tiles[x, y] != null)
            return false;
        Vector2 tile = new(x, y);
        if (location.terrainFeatures.ContainsKey(tile) || location.IsNoSpawnTile(tile) || location.isBehindBush(tile) || location.isWaterTile(x, y))
            return false;
        if (!location.isTilePassable(new xTile.Dimensions.Location(x, y), Game1.viewport) || !location.CanItemBePlacedHere(tile))
            return false;
        return location.doesTileHaveProperty(x, y, "Water", "Back") == null && location.getTileIndexAt(x, y, "Front") == -1 && location.getTileIndexAt(x, y, "AlwaysFront") == -1;
    }

    /*********
    ** Cleaning up (each player)
    *********/
    /// <summary>Piles from before 0.15.0 were picked up like forage; any that still end up in an inventory are cleaned up the same way.</summary>
    public void OnInventoryChanged(InventoryChangedEventArgs e)
    {
        foreach (Item pile in e.Added.Where(IsPile).ToList())
        {
            e.Player.removeItemFromInventory(pile);
            this.CleanUp(e.Player, e.Player.currentLocation, e.Player.Tile, pile as SObject);
        }
    }

    /// <summary>Use a pile at this tile, if there is one. Returns true if it was handled.</summary>
    public bool TryUse(GameLocation location, Vector2 tile, Farmer who)
    {
        if (location == null || !location.objects.TryGetValue(tile, out SObject pile) || !IsPile(pile))
            return false;
        if (Game1.eventUp)
            return true; // GI-030 (bug): leave piles alone during an event
        int reach = 1 + (ItemManager.GetActivePicker(who) is Tier picker ? ItemManager.PickerReach(picker) : 0); // GI-051
        if (Math.Max(Math.Abs(tile.X - who.Tile.X), Math.Abs(tile.Y - who.Tile.Y)) > reach)
            return false;
        location.objects.Remove(tile);
        who.faceGeneralDirection(tile * 64f + new Vector2(32f, 32f));
        this.CleanUp(who, location, tile, pile);
        return true;
    }

    private void CleanUp(Farmer who, GameLocation location, Vector2 tile, SObject pile)
    {
        // BR-184: a Jimothy within 6 tiles sees you going through his pile (one message at a time)
        if (pile != null && pile.modData.ContainsKey(HomeKey))
            JimothyIntegration.SeesYou(location, tile);

        // what it holds: the item(s) stored when it was put down; older piles roll one now
        List<StoredItem> contents = ReadContents(pile).Where(p => p != null).ToList();
        StoredItem stored = contents.FirstOrDefault();
        if (stored == null)
        {
            BinInfo nearest = ModEntry.Bins.Known.Values.Where(p => p.Location == location.NameOrUniqueName).OrderBy(p => Vector2.Distance(tile, new Vector2(p.X, p.Y))).FirstOrDefault();
            stored = nearest == null
                ? ModEntry.Loot.Generate(this.PileSource(location, tile), Tier.Default, Game1.timeOfDay, who, Game1.random)
                : ModEntry.Loot.Generate(nearest, ModEntry.Bins.EffectiveTier(nearest), Game1.timeOfDay, who, Game1.random);
        }
        if (contents.Count == 0 && stored != null)
            contents.Add(stored);
        List<Item> found = contents.Select(LootEngine.CreateItem).Where(p => p != null).ToList();
        Item item = found.FirstOrDefault();

        // the burst of coloured scraps cans give, then the item comes to you
        location.playSound("trashcan");
        Random random = Game1.random;
        TemporaryAnimatedSpriteList sprites = new();
        for (int i = 0; i < 10; i++)
        {
            sprites.Add(new TemporaryAnimatedSprite("LooseSprites\\Cursors2", new Rectangle(22 + random.Next(4) * 4, 32, 4, 4), tile * 64f + new Vector2(random.Next(4, 12), random.Next(4, 10)) * 4f, flipped: false, 0f, Color.White)
            {
                interval = 500f,
                motion = new Vector2(random.Next(-3, 4), -4f - random.Next(3)),
                acceleration = new Vector2(0f, 0.4f),
                layerDepth = ((tile.Y + 1) * 64f + 3) / 10000f,
                scale = 4f,
                color = Utility.getRandomRainbowColor(random),
                delayBeforeAnimationStart = random.Next(100)
            });
        }
        Game1.Multiplayer.broadcastSprites(location, sprites);
        Vector2 aim = who.getStandingPosition();
        for (int i = 0; i < found.Count; i++)
        {
            Item next = found[i];
            DelayedAction.functionAfterDelay(() => BinManager.TossToward(location, tile, who, next, aim), i * 180);
        }

        int count = found.Count, rare = contents.Any(p => p.Rarity >= 2) ? 1 : 0;
        ModEntry.Skill.AddExperience(who, contents.Count == 0 ? Xp.Empty(0) : contents.Sum(p => Xp.Item(p.Rarity, 0))); // GI-057: a pile is a base tier can
        ModEntry.Skill.RecordPile(who, rare);
        ModEntry.Skill.AddStat(who, "Items", count);
        ModEntry.Skill.AddStat(who, "RareItems", rare);
        ModEntry.Skill.AddStat(who, "Piles", 1);
        Statistics.RecordFinds(who, contents, "Pile"); // GI-039

        // GI-031: people who see you tidy up are pleased: a smile and some friendship, once a day each
        foreach (NPC npc in location.characters.Where(p => ModEntry.Detection.IsPerson(p) && Vector2.Distance(p.Tile, tile) <= this.Config.PileWitnessRange).ToList())
        {
            if (!ModEntry.Detection.CanHear(location, tile, npc.Tile, this.Config.PileWitnessRange))
                continue;
            ReactionIcons.Emote(npc, 32);
            string key = ThanksKey + "_" + npc.Name;
            if (who.modData.TryGetValue(key, out string day) && day == Game1.Date.TotalDays.ToString())
                continue;
            who.modData[key] = Game1.Date.TotalDays.ToString();
            who.changeFriendship(this.Config.PileFriendship, npc);
        }
    }
}
