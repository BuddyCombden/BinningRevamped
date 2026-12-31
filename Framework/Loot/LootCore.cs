using System;
using System.Collections.Generic;
using System.Linq;

namespace BinningRevamped.Framework.Loot;

/*********
** The editor's loot.json and events.json (D-037, D-041), as read from disk
*********/

/// <summary>One loot or trash row. D-042 / D-043: no weights, no rules; every row of a rarity in a group is equally likely.</summary>
public sealed class LootRowData
{
    public string Item { get; set; }
    public int Rarity { get; set; }
    public int Min { get; set; } = 1;
    public int Max { get; set; } = 1;
    /// <summary>0 normal, 1 silver, 2 gold, 4 iridium. Never used on trash rows (D-044).</summary>
    public int Quality { get; set; }
}

public sealed class LootGroupFile
{
    public string Name { get; set; }
    /// <summary>Standard, Trash, Event or Ransack.</summary>
    public string Category { get; set; }
    public bool Trash { get; set; }
    public bool Event { get; set; }
    public List<LootRowData> Items { get; set; } = new();
}

public sealed class PoolFile
{
    public List<string> Global { get; set; }
    public Dictionary<string, List<string>> Regions { get; set; } = new();
    public Dictionary<string, List<string>> Maps { get; set; } = new();
}

public sealed class FishingLevelData
{
    public int Base { get; set; } = 2;
    public int PerTier { get; set; } = 2;
}

public sealed class NearbyFishData
{
    public int Samples { get; set; } = 2000;
    public Dictionary<string, double> Bands { get; set; } = new() { ["uncommon"] = 0.60, ["rare"] = 0.25, ["epic"] = 0.12, ["legendary"] = 0.03 };
    public List<string> ExcludeTags { get; set; } = new() { "fish_legendary" };
    public bool WeightByHookChance { get; set; }
    /// <summary>D-038: fishing level 2 + 2 per tier above Default.</summary>
    public FishingLevelData FishingLevel { get; set; } = new();
    /// <summary>D-038: neutral luck.</summary>
    public double Luck { get; set; }
    public int DefaultDepth { get; set; } = 3;
}

/// <summary>D-051: keyword rules for maps the editor hasn't seen.</summary>
public sealed class ThemeData
{
    public string Id { get; set; }
    public string Name { get; set; }
    public List<string> Keywords { get; set; } = new();
    public List<string> LootGroups { get; set; } = new();
    public List<string> TrashGroups { get; set; } = new();
}

public sealed class LootFileData
{
    public Dictionary<string, LootGroupFile> Groups { get; set; } = new();
    public PoolFile Pools { get; set; } = new();
    public PoolFile TrashPools { get; set; } = new();
    public Dictionary<string, string> RegionParents { get; set; } = new();
    public List<string> RegionsOff { get; set; } = new();
    public Dictionary<string, string> MapParents { get; set; } = new();
    public List<string> MapsIndependent { get; set; } = new();
    public Dictionary<string, string> LocationRegions { get; set; } = new();
    public NearbyFishData NearbyFish { get; set; } = new();
    public List<ThemeData> Themes { get; set; } = new();
}

public sealed class EventDateData
{
    public string Season { get; set; }
    public int Day { get; set; }
}

/// <summary>GI-064 A1: a moment in the year. Time is the game's clock, 600 to 2600.</summary>
public sealed class EventTimeData
{
    public string Season { get; set; }
    public int Day { get; set; } = 1;
    public int Time { get; set; } = 600;

    /// <summary>"spring 17 6:00"; 2600 shows as 2:00.</summary>
    public override string ToString() => $"{this.Season} {this.Day} {this.Time / 100 % 24}:{this.Time % 100:00}";
}

/// <summary>GI-064 A3: one can an event affects, by its place (Id is for reference).</summary>
public sealed class EventCanData
{
    public string Location { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public string Id { get; set; }
}

/// <summary>D-041: one event: a chance per Uncommon-or-better roll, between two moments in the year, for some regions / maps / cans.</summary>
public sealed class EventData
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Group { get; set; }
    public double Chance { get; set; } = 0.5;
    /// <summary>The event is in play in every time block that overlaps Start to End.</summary>
    public EventTimeData Start { get; set; }
    public EventTimeData End { get; set; }
    /// <summary>GI-064 A2: every one of these mods must be installed...</summary>
    public List<string> RequireMods { get; set; } = new();
    /// <summary>...and none of these.</summary>
    public List<string> ExcludeMods { get; set; } = new();
    public List<string> Regions { get; set; } = new();
    public List<string> Maps { get; set; } = new();
    public List<EventCanData> Cans { get; set; } = new();
    /// <summary>Older formats only; <see cref="LootTables.ConvertDates"/> turns them into Start and End.</summary>
    public List<EventDateData> Dates { get; set; } = new();
    public int Duration { get; set; }
}

public sealed class EventFileData
{
    public string Format { get; set; }
    public List<EventData> Events { get; set; } = new();
}

/*********
** Compiled form: built once, then every roll is a few array lookups
*********/
public enum RowKind { Item, Query, Generic }

public enum GenericKind { None, MapForage, Crop, Flower, Fruit, Vegetable, Seed, NearbyFish, TrashHat, TrashShirt, TrashPants, TrashBoots }

public sealed class Row
{
    public string Item;
    public int Min = 1, Max = 1, Quality, Rarity;
    public RowKind Kind;
    public GenericKind Generic;
    /// <summary>For generics: one pick given X times (true) or X separate picks (false).</summary>
    public bool Single;
    /// <summary>Only used by the weighted nearby-fish option.</summary>
    public double Weight = 1;
    /// <summary>0 not checked yet, 1 the item exists, -1 it doesn't (plain item rows only).</summary>
    public int Valid;
}

public sealed class Group
{
    public string Id;
    public bool Trash, Event;
    /// <summary>Rows by rarity, 0 Common to 4 Legendary.</summary>
    public readonly Row[][] Bands = new Row[5][];
    /// <summary>Every row (trash groups roll from all of them).</summary>
    public Row[] All = Array.Empty<Row>();
    public bool Weighted;

    public bool IsEmpty => this.All.Length == 0;

    /// <summary>The rolled rarity, or the next one down that the group has, no lower than <paramref name="floor"/>; -1 if none.</summary>
    public int Down(int rarity, int floor)
    {
        for (int r = Math.Min(4, rarity); r >= floor; r--)
        {
            if (this.Bands[r].Length > 0)
                return r;
        }
        return -1;
    }

    public bool HasAtOrAbove(int floor)
    {
        for (int r = floor; r <= 4; r++)
        {
            if (this.Bands[r].Length > 0)
                return true;
        }
        return false;
    }

    public static Group From(string id, IEnumerable<Row> rows, bool trash, bool isEvent, bool weighted = false)
    {
        Group group = new() { Id = id, Trash = trash, Event = isEvent, Weighted = weighted };
        group.All = rows.ToArray();
        for (int r = 0; r < 5; r++)
            group.Bands[r] = group.All.Where(p => p.Rarity == r).ToArray();
        return group;
    }

    /// <summary>Take rows out (items this game doesn't have), so the rest share the group's chances. Returns what was removed.</summary>
    public List<Row> RemoveWhere(Func<Row, bool> gone)
    {
        List<Row> removed = this.All.Where(gone).ToList();
        if (removed.Count > 0)
        {
            this.All = this.All.Except(removed).ToArray();
            for (int r = 0; r < 5; r++)
                this.Bands[r] = this.All.Where(p => p.Rarity == r).ToArray();
        }
        return removed;
    }

    public Row Pick(Row[] band, Random random) => !this.Weighted || band.Length == 1 ? band[random.Next(band.Length)] : PickByWeight(band, random);

    public static Row PickByWeight(Row[] band, Random random)
    {
        double total = 0;
        foreach (Row row in band)
            total += Math.Max(1e-9, row.Weight);
        double roll = random.NextDouble() * total;
        foreach (Row row in band)
        {
            roll -= Math.Max(1e-9, row.Weight);
            if (roll < 0)
                return row;
        }
        return band[^1];
    }
}

/// <summary>One equally likely choice for a can: a single group, a pool of groups (one picked, equally likely), or the nearby-fish group.</summary>
public sealed class Slot
{
    public Group Single;
    public Group[] Pool;
    public bool Fish;
    public override string ToString() => this.Fish ? "NearbyFish" : this.Single != null ? this.Single.Id : "pool[" + string.Join(", ", this.Pool.Select(p => p.Id)) + "]";
}

public enum PoolMode { Auto, Global, Region, Map, None }

/// <summary>Everything about a can that decides what it can roll.</summary>
public sealed class CanKey
{
    public string Location;
    public string LootRegion;
    public PoolMode Pool;
    public IReadOnlyList<string> LootGroups, HiddenGroups, TrashGroups, HiddenTrashGroups;
    public bool HasWater;
    /// <summary>D-045: crafted and other-art cans with no bins.json row use the pools only.</summary>
    public bool NoOwnGroups;
    /// <summary>D-045 notes: a crafted can on a farm takes Common only from the Global trash pool.</summary>
    public bool GlobalTrashOnly;
}

/// <summary>What a can can roll, worked out once a day: its loot slots and trash slots.</summary>
public sealed class CanPlan
{
    public Slot[] Loot = Array.Empty<Slot>();
    public Slot[] Trash = Array.Empty<Slot>();
    /// <summary>D-063: a can that uses only its own groups. With no loot group, Uncommon and up give nothing; with no trash group, Common gives nothing.</summary>
    public bool Individual;
    public override string ToString() => $"loot: {string.Join(" | ", this.Loot.Select(p => p.ToString()))}; trash: {string.Join(" | ", this.Trash.Select(p => p.ToString()))}";
}

/// <summary>The compiled loot data: groups, pools and the rules for which pool a can uses (C2, C3).</summary>
public sealed class LootTables
{
    public const string GeneralGroup = "general";
    public const string GlobalTrashGroup = "trash_global";
    public const string FishGroup = "NearbyFish";

    public static readonly string[] GenericNames =
    {
        "seasonal_map_forage", "seasonal_crop", "seasonal_flower", "seasonal_fruit", "seasonal_vegetable", "seasonal_seed", "nearby_fish",
        "tiered_trash_hat", "tiered_trash_shirt", "tiered_trash_pants", "tiered_trash_boots"
    };

    public readonly Dictionary<string, Group> Groups = new(StringComparer.OrdinalIgnoreCase);
    public readonly LootFileData File;
    private readonly HashSet<string> RegionsOff, MapsIndependent;
    private readonly Dictionary<string, string> RegionParents, MapParents, LocationRegions;
    private readonly Dictionary<string, List<string>> LootRegionsPools, LootMapsPools, TrashRegionsPools, TrashMapsPools;
    private readonly List<string> LootGlobal, TrashGlobal;

    public LootTables(LootFileData file, Func<string, string> fixItem)
    {
        this.File = file ??= new LootFileData();
        static Dictionary<string, T> Ci<T>(Dictionary<string, T> d) => new(d ?? new Dictionary<string, T>(), StringComparer.OrdinalIgnoreCase);
        static HashSet<string> Cs(IEnumerable<string> l) => new(l ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        foreach ((string id, LootGroupFile data) in file.Groups ?? new())
        {
            if (string.IsNullOrWhiteSpace(id) || data == null)
                continue;
            bool trash = data.Trash || string.Equals(data.Category, "Trash", StringComparison.OrdinalIgnoreCase);
            bool isEvent = data.Event || string.Equals(data.Category, "Event", StringComparison.OrdinalIgnoreCase);
            List<Row> rows = new();
            foreach (LootRowData item in data.Items ?? new())
            {
                if (string.IsNullOrWhiteSpace(item?.Item))
                    continue;
                Row row = Compile(item, fixItem);
                if (trash)
                {
                    row.Rarity = 0; // trash rows are Common
                    row.Quality = 0; // D-044
                }
                rows.Add(row);
            }
            this.Groups[id] = Group.From(id, rows, trash, isEvent);
        }
        if (!this.Groups.ContainsKey(GlobalTrashGroup))
        {
            // the default 16 trash items, unless the data brings its own
            string[] ids = { "(O)168", "(O)171", "(O)170", "(O)172", "(O)167", "(O)747", "(O)748" };
            string[] ours = { "PlasticBag", "AluminumCan", "Wrapper", "GreenBottle", "BlueBottle", "SixPackRings", "MessyShirt", "MessyShorts", "Tire" };
            this.Groups[GlobalTrashGroup] = Group.From(GlobalTrashGroup, ids.Concat(ours.Select(n => "(O){{ModId}}_" + n)).Select(id => Compile(new LootRowData { Item = id }, fixItem)), trash: true, isEvent: false);
        }

        this.RegionsOff = Cs(file.RegionsOff);
        this.MapsIndependent = Cs(file.MapsIndependent);
        this.RegionParents = Ci(file.RegionParents);
        this.MapParents = Ci(file.MapParents);
        this.LocationRegions = Ci(file.LocationRegions);
        this.LootGlobal = file.Pools?.Global ?? new List<string> { GeneralGroup };
        this.TrashGlobal = file.TrashPools?.Global ?? new List<string> { GlobalTrashGroup };
        this.LootRegionsPools = Ci(file.Pools?.Regions);
        this.LootMapsPools = Ci(file.Pools?.Maps);
        this.TrashRegionsPools = Ci(file.TrashPools?.Regions);
        this.TrashMapsPools = Ci(file.TrashPools?.Maps);
    }

    public static Row Compile(LootRowData data, Func<string, string> fixItem)
    {
        string item = fixItem != null ? fixItem(data.Item.Trim()) : data.Item.Trim();
        Row row = new()
        {
            Item = item,
            Rarity = Math.Clamp(data.Rarity, 0, 4),
            Min = Math.Max(1, data.Min),
            Max = Math.Max(Math.Max(1, data.Min), data.Max),
            Quality = data.Quality is 1 or 2 or 4 ? data.Quality : 0
        };
        foreach (string name in GenericNames)
        {
            bool tiered = name.StartsWith("tiered_", StringComparison.Ordinal);
            bool single = item.Equals(name + "_single", StringComparison.OrdinalIgnoreCase);
            bool random = item.Equals(name + "_random", StringComparison.OrdinalIgnoreCase);
            if (!(tiered ? item.Equals(name, StringComparison.OrdinalIgnoreCase) : single || random))
                continue;
            row.Kind = RowKind.Generic;
            row.Single = tiered || single;
            row.Generic = name switch
            {
                "seasonal_map_forage" => GenericKind.MapForage,
                "seasonal_crop" => GenericKind.Crop,
                "seasonal_flower" => GenericKind.Flower,
                "seasonal_fruit" => GenericKind.Fruit,
                "seasonal_vegetable" => GenericKind.Vegetable,
                "seasonal_seed" => GenericKind.Seed,
                "nearby_fish" => GenericKind.NearbyFish,
                "tiered_trash_hat" => GenericKind.TrashHat,
                "tiered_trash_shirt" => GenericKind.TrashShirt,
                "tiered_trash_pants" => GenericKind.TrashPants,
                _ => GenericKind.TrashBoots
            };
            return row;
        }
        // "(O)388" is a plain item; anything with a space or no type prefix is an item query (RANDOM_ITEMS, FLAVORED_ITEM, LOCATION_FISH...)
        row.Kind = item.StartsWith("(", StringComparison.Ordinal) && !item.Contains(' ') ? RowKind.Item : RowKind.Query;
        return row;
    }

    public Group Get(string id) => id != null && this.Groups.TryGetValue(id, out Group group) ? group : null;

    /*********
    ** Pools (C2, C3)
    *********/
    /// <summary>A location's loot region: the can's own LootRegion, else LocationRegions, else none (D-040).</summary>
    public string RegionFor(string location, string canLootRegion)
    {
        if (!string.IsNullOrWhiteSpace(canLootRegion))
            return canLootRegion;
        return location != null && this.LocationRegions.TryGetValue(location, out string region) ? region : null;
    }

    /// <summary>A loot region's top parent (RegionParents chain), or null.</summary>
    public string RootRegion(string region) => string.IsNullOrWhiteSpace(region) ? null : Root(this.RegionParents, region);

    /// <summary>Whether the editor knows this location (D-040: unknown ones get theme pools, A1 pre-processing).</summary>
    public bool KnowsLocation(string location) => location != null && this.LocationRegions.ContainsKey(location);

    private static string Root(Dictionary<string, string> parents, string key)
    {
        if (key == null)
            return null;
        string at = key;
        for (int i = 0; i < 16 && parents.TryGetValue(at, out string parent) && !string.IsNullOrWhiteSpace(parent) && !parent.Equals(at, StringComparison.OrdinalIgnoreCase); i++)
            at = parent;
        return at;
    }

    /// <summary>The three pool levels for a location: its map pool, its region pool and Global (null where a level doesn't apply).</summary>
    public (List<string> Map, List<string> Region, List<string> Global) Levels(bool trash, string location, string lootRegion)
    {
        var maps = trash ? this.TrashMapsPools : this.LootMapsPools;
        var regions = trash ? this.TrashRegionsPools : this.LootRegionsPools;
        List<string> global = trash ? this.TrashGlobal : this.LootGlobal;

        string map = Root(this.MapParents, location);
        bool independent = location != null && (this.MapsIndependent.Contains(location) || (map != null && this.MapsIndependent.Contains(map)));
        if (independent)
            return (null, null, global);

        List<string> mapPool = map != null && maps.TryGetValue(map, out List<string> m) ? m : null;
        if (mapPool == null && location != null && !this.KnowsLocation(location) && !this.KnowsLocation(map))
            mapPool = this.ThemePool(trash, location); // A1 pre-processing: a map the editor hasn't seen

        string region = Root(this.RegionParents, lootRegion);
        bool off = lootRegion != null && (this.RegionsOff.Contains(lootRegion) || (region != null && this.RegionsOff.Contains(region)));
        List<string> regionPool = !off && region != null && regions.TryGetValue(region, out List<string> r) ? r : null;
        return (mapPool, regionPool, global);
    }

    /// <summary>D-051: the first theme whose keyword is in the location name.</summary>
    public ThemeData ThemeFor(string location)
    {
        if (string.IsNullOrWhiteSpace(location))
            return null;
        foreach (ThemeData theme in this.File.Themes ?? new())
        {
            if (theme?.Keywords?.Any(k => !string.IsNullOrWhiteSpace(k) && location.Contains(k.Trim(), StringComparison.OrdinalIgnoreCase)) == true)
                return theme;
        }
        return null;
    }

    private List<string> ThemePool(bool trash, string location)
    {
        ThemeData theme = this.ThemeFor(location);
        List<string> ids = trash ? theme?.TrashGroups : theme?.LootGroups;
        return ids?.Count > 0 ? ids : null;
    }

    /// <summary>The groups of a level that can roll here: known, of the right kind, not empty, not hidden on this can.</summary>
    private Group[] Usable(IEnumerable<string> ids, bool trash, ISet<string> hidden)
    {
        if (ids == null)
            return Array.Empty<Group>();
        List<Group> result = new();
        foreach (string id in ids)
        {
            Group group = this.Get(id);
            if (group == null || group.Trash != trash || group.Event || group.IsEmpty || (hidden != null && hidden.Contains(id)) || result.Contains(group))
                continue;
            if (!trash && !group.HasAtOrAbove(1))
                continue; // a loot group with only Common rows gives nothing to a can
            result.Add(group);
        }
        return result.ToArray();
    }

    /// <summary>Work out a can's slots: its own groups each count once, and the one pool level it uses counts once (C2, C3, D-039, D-045).</summary>
    public CanPlan Plan(CanKey key)
    {
        HashSet<string> hiddenLoot = new(key.HiddenGroups ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        HashSet<string> hiddenTrash = new(key.HiddenTrashGroups ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        string region = this.RegionFor(key.Location, key.LootRegion);

        // loot
        List<Slot> loot = new();
        if (!key.NoOwnGroups)
        {
            foreach (Group group in this.Usable(key.LootGroups, trash: false, hidden: null))
                loot.Add(new Slot { Single = group });
        }
        if (key.HasWater && !hiddenLoot.Contains(FishGroup))
            loot.Add(new Slot { Fish = true });
        Group[] lootPool = this.PoolSlot(trash: false, key.Pool, key.Location, region, hiddenLoot, forcedEmptyToGlobal: false);
        if (lootPool.Length > 0)
            loot.Add(new Slot { Pool = lootPool });

        // trash
        List<Slot> trash = new();
        if (key.GlobalTrashOnly)
        {
            Group[] global = this.Usable(this.TrashGlobal, trash: true, hiddenTrash);
            if (global.Length > 0)
                trash.Add(new Slot { Pool = global });
        }
        else
        {
            if (!key.NoOwnGroups)
            {
                foreach (Group group in this.Usable(key.TrashGroups, trash: true, hidden: null))
                    trash.Add(new Slot { Single = group });
            }
            Group[] trashPool = this.PoolSlot(trash: true, key.Pool, key.Location, region, hiddenTrash, forcedEmptyToGlobal: true);
            if (trashPool.Length > 0)
                trash.Add(new Slot { Pool = trashPool });
        }
        return new CanPlan { Loot = loot.ToArray(), Trash = trash.ToArray(), Individual = key.Pool == PoolMode.None && !key.GlobalTrashOnly };
    }

    /// <summary>
    /// The one pool level a can uses. Auto: the map pool if it has a group not hidden on the can, else the region's, else Global.
    /// Forced (Global, Region, Map): that level only; an empty forced level gives no loot slot, and for trash falls back to the
    /// Global trash pool (D-039 notes). None (an individual can) never uses a pool (D-063).
    /// </summary>
    private Group[] PoolSlot(bool trash, PoolMode mode, string location, string region, ISet<string> hidden, bool forcedEmptyToGlobal)
    {
        var (map, reg, global) = this.Levels(trash, location, region);
        Group[] Global() => this.Usable(global, trash, hidden);
        switch (mode)
        {
            case PoolMode.None:
                return Array.Empty<Group>(); // D-063: own groups only, for trash too
            case PoolMode.Global:
                return Global();
            case PoolMode.Region:
            case PoolMode.Map:
                {
                    // a forced level reads the level's own pool, even where the automatic rules would skip it
                    List<string> ids = mode == PoolMode.Map ? this.ForcedMap(trash, location) : this.ForcedRegion(trash, region);
                    Group[] groups = this.Usable(ids, trash, hidden);
                    return groups.Length > 0 || !forcedEmptyToGlobal ? groups : Global();
                }
            default:
                {
                    Group[] groups = this.Usable(map, trash, hidden);
                    if (groups.Length > 0)
                        return groups;
                    groups = this.Usable(reg, trash, hidden);
                    return groups.Length > 0 ? groups : Global();
                }
        }
    }

    private List<string> ForcedMap(bool trash, string location)
    {
        var maps = trash ? this.TrashMapsPools : this.LootMapsPools;
        string map = Root(this.MapParents, location);
        return map != null && maps.TryGetValue(map, out List<string> pool) ? pool : null;
    }

    private List<string> ForcedRegion(bool trash, string region)
    {
        var regions = trash ? this.TrashRegionsPools : this.LootRegionsPools;
        string root = Root(this.RegionParents, region);
        return root != null && regions.TryGetValue(root, out List<string> pool) ? pool : null;
    }

    /*********
    ** Picking (C1)
    *********/
    /// <summary>Uncommon and up: one slot (equal), then one group of a pool (equal), then the rolled rarity or the next one down to Uncommon. Null = the roll goes to trash.</summary>
    public static (Row Row, int Rarity)? PickLoot(CanPlan plan, int rarity, Random random, Func<Group> fish)
    {
        if (plan == null || plan.Loot.Length == 0 || rarity < 1)
            return null;
        Slot slot = plan.Loot[random.Next(plan.Loot.Length)];
        Group group = slot.Fish ? fish?.Invoke() : slot.Single ?? slot.Pool[random.Next(slot.Pool.Length)];
        if (group == null)
            return null;
        int r = group.Down(rarity, 1);
        if (r < 0)
            return null;
        return (group.Pick(group.Bands[r], random), r);
    }

    /// <summary>Common: one trash slot (equal), one group of a pool (equal), one row (equal). Null = no trash groups at all.</summary>
    public static Row PickTrash(CanPlan plan, Random random)
    {
        if (plan == null || plan.Trash.Length == 0)
            return null;
        Slot slot = plan.Trash[random.Next(plan.Trash.Length)];
        Group group = slot.Single ?? slot.Pool[random.Next(slot.Pool.Length)];
        return group.All.Length > 0 ? group.All[random.Next(group.All.Length)] : null;
    }

    /// <summary>An event's group at the rolled rarity, stepping down to Uncommon (C5).</summary>
    public static (Row Row, int Rarity)? PickFrom(Group group, int rarity, Random random, int floor)
    {
        if (group == null)
            return null;
        int r = group.Down(rarity, floor);
        return r < 0 ? null : (group.Pick(group.Bands[r], random), r);
    }

    /*********
    ** Events (C5)
    *********/
    public static readonly string[] Seasons = { "spring", "summer", "fall", "winter" };

    public static int DayOfYear(string season, int day)
    {
        int s = Array.FindIndex(Seasons, p => p.Equals(season, StringComparison.OrdinalIgnoreCase));
        return s < 0 || day < 1 ? -1 : s * 28 + Math.Min(28, day);
    }

    /// <summary>One day on the event scale: 6:00 to 2:00 (600 to 2600). The night after 2:00 isn't counted.</summary>
    private const int DaySpan = 2000;
    private const int YearSpan = 112 * DaySpan;

    /// <summary>A moment's place in the year, for comparing time blocks with event windows; -1 when the season or day isn't valid.</summary>
    public static int Moment(int dayOfYear, int time) => dayOfYear < 1 ? -1 : (dayOfYear - 1) * DaySpan + Math.Clamp(time, 600, 2600) - 600;

    /// <summary>GI-064 A1: whether an event's window overlaps the time block from <paramref name="blockStart"/> to <paramref name="blockEnd"/> today. An End before Start wraps over the new year; no Start or End = never.</summary>
    public static bool IsRunning(EventData e, int today, int blockStart, int blockEnd)
    {
        if (e?.Start == null || e.End == null || today < 1)
            return false;
        int start = Moment(DayOfYear(e.Start.Season, e.Start.Day), e.Start.Time), end = Moment(DayOfYear(e.End.Season, e.End.Day), e.End.Time);
        if (start < 0 || end < 0)
            return false;
        int from = Moment(today, blockStart), to = Moment(today, blockEnd);
        if (start == end)
        {
            if (e.Start.Time >= 2600)
                start--; // 2:00 belongs to the day it ends, not to the next morning
            return from <= start && start < to;
        }
        if (end < start)
            end += YearSpan;
        return (from < end && to > start) || (from + YearSpan < end && to + YearSpan > start);
    }

    /// <summary>Turn the older Dates + Duration into a window, the way the editor does: X days = the first date at 6:00 to X days after the last at 2:00; 0 = the first date's last block to the last date at 2:00.</summary>
    public static void ConvertDates(EventData e, int lastBlockStart)
    {
        if (e.Start != null || e.End != null)
            return;
        List<int> days = (e.Dates ?? new()).Select(d => DayOfYear(d.Season, d.Day)).Where(d => d > 0).Distinct().OrderBy(d => d).ToList();
        if (days.Count == 0)
            return;
        // the run starts at the date after the largest gap, so a run over the new year (winter 28, spring 1) still works
        int startAt = 0, gap = 0;
        for (int i = 0; i < days.Count; i++)
        {
            int next = i + 1 < days.Count ? days[i + 1] : days[0] + 112;
            if (next - days[i] > gap)
            {
                gap = next - days[i];
                startAt = (i + 1) % days.Count;
            }
        }
        int first = days[startAt], last = days[(startAt + days.Count - 1) % days.Count];
        int span = ((last - first) % 112 + 112) % 112;
        int extra = Math.Min(Math.Max(0, e.Duration), 111 - span); // never more than the whole year
        static EventTimeData At(int day, int time)
        {
            int d = (day - 1) % 112;
            return new EventTimeData { Season = Seasons[d / 28], Day = d % 28 + 1, Time = time };
        }
        e.Start = At(first, e.Duration > 0 ? 600 : lastBlockStart);
        e.End = At(last + extra, 2600);
    }

    /// <summary>A location name against a pattern with * wildcards anywhere.</summary>
    public static bool Glob(string pattern, string value)
    {
        if (pattern == null || value == null)
            return false;
        if (!pattern.Contains('*'))
            return pattern.Equals(value, StringComparison.OrdinalIgnoreCase);
        string[] parts = pattern.Split('*');
        int at = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            if (part.Length == 0)
                continue;
            int found = value.IndexOf(part, at, StringComparison.OrdinalIgnoreCase);
            if (found < 0 || (i == 0 && found != 0))
                return false;
            at = found + part.Length;
        }
        return pattern.EndsWith('*') || at == value.Length || value.EndsWith(parts[^1], StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Whether an event affects a can: one of its cans, or on one of its regions (loot regions) or maps; none of the three = every can.</summary>
    public static bool Affects(EventData e, string location, string lootRegion, int x, int y)
    {
        bool hasRegions = e.Regions?.Count > 0, hasMaps = e.Maps?.Count > 0, hasCans = e.Cans?.Count > 0;
        if (!hasRegions && !hasMaps && !hasCans)
            return true;
        if (hasCans && e.Cans.Any(p => p != null && p.X == x && p.Y == y && string.Equals(p.Location, location, StringComparison.OrdinalIgnoreCase)))
            return true;
        if (hasRegions && lootRegion != null && e.Regions.Contains(lootRegion, StringComparer.OrdinalIgnoreCase))
            return true;
        return hasMaps && e.Maps.Any(p => Glob(p, location));
    }
}
