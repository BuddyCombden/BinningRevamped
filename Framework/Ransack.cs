using System;
using System.Collections.Generic;
using System.Linq;
using BinningRevamped.Framework.Loot;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Extensions;
using xTile.Layers;
using xTile.ObjectModel;
using xTile.Tiles;

namespace BinningRevamped.Framework;

/// <summary>
/// Ransacking (F-PROF-01, GI-067): with Little Thief, containers already drawn on the maps (and the editor's custom spots) can be gone
/// through; each takes RansackRestoreDays to fill again. Each region allows only so much per time block. Being caught depends on
/// the container's severity (D-053).
/// </summary>
/// <remarks>
/// Speed: a map's containers are found in one pass over only the layers the tile rules use, with one dictionary lookup per tile,
/// and kept for the day (or until the map is reloaded). Walkability is only worked out around the containers found.
/// </remarks>
internal sealed class Ransack
{
    /*********
    ** ransack.json
    *********/
    public sealed class TileRule
    {
        public string Sheet { get; set; }
        public int Index { get; set; }
        public string Type { get; set; }
        public int AnchorDx { get; set; }
        public int AnchorDy { get; set; }
        public string Layer { get; set; }
        /// <summary>The editor's name for this container; GI-074: shown as "Ransack Label" on hover.</summary>
        public string Label { get; set; }
    }

    public sealed class Spot
    {
        public string Location { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string Type { get; set; }
        public string OwnerAbsent { get; set; }
        public string Severity { get; set; }
    }

    public sealed class SeasonLoot
    {
        public List<string> Groups { get; set; } = new();
        public List<LootRowData> Items { get; set; } = new();
    }

    public class ContainerType
    {
        public double Chance { get; set; } = 0.5;
        public List<string> Groups { get; set; } = new();
        public List<LootRowData> Items { get; set; } = new();
        /// <summary>Missing = every season.</summary>
        public List<string> Seasons { get; set; }
        /// <summary>{season: [from, to]}; from &gt; to wraps.</summary>
        public Dictionary<string, int[]> Days { get; set; }
        public Dictionary<string, SeasonLoot> SeasonalLoot { get; set; }
        public string Severity { get; set; }
        public List<string> RequireMods { get; set; }
        public List<string> ExcludeMods { get; set; }
    }

    public sealed class Position
    {
        public string Location { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        /// <summary>Extra tiles [dx, dy] that belong to the same spot.</summary>
        public List<int[]> Tiles { get; set; }
    }

    public sealed class CustomSpot : ContainerType
    {
        public string Name { get; set; }
        public List<Position> Positions { get; set; } = new();
    }

    public sealed class Place
    {
        public string Location { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string Level { get; set; }
    }

    public sealed class SeverityData
    {
        public Dictionary<string, string> Locations { get; set; } = new();
        public List<Place> Spots { get; set; } = new();
    }

    public sealed class ReachData
    {
        public int Default { get; set; } = 1;
        public Dictionary<string, int> Locations { get; set; } = new();
    }

    public sealed class RansackFile
    {
        public List<string> ExcludeLocations { get; set; } = new();
        public List<string> AllowLocations { get; set; } = new();
        public ReachData Reach { get; set; } = new();
        public List<string> IgnoreActions { get; set; } = new() { "Message", "TownMailbox" };
        public bool RansackIdleDropBoxes { get; set; } = true;
        public SeverityData Severity { get; set; } = new();
        public List<Place> BlockedSpots { get; set; } = new();
        public List<TileRule> Tiles { get; set; } = new();
        public List<Spot> Spots { get; set; } = new();
        public Dictionary<string, CustomSpot> CustomSpots { get; set; } = new();
        public Dictionary<string, ContainerType> Types { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /*********
    ** Compiled
    *********/
    public enum Level { Low = 0, Medium = 1, High = 2 }

    private sealed class Kind
    {
        public string Id;
        public double Chance;
        /// <summary>Loot groups by season (0 spring..3 winter); null = nothing that season (no target, no sparkle).</summary>
        public Group[][] BySeason = new Group[4][];
        public (int From, int To)?[] Days = new (int, int)?[4];
        public Level? Severity;
    }

    /// <summary>A container (or custom spot) on the current map. Anchor identifies it; Action is a kept action on its tile (Message, TownMailbox, DropBox).</summary>
    private sealed class Target
    {
        public Point Anchor;
        public Kind Kind;
        public string OwnerAbsent;
        public Level Severity;
        public string Action;
        public string Key;
        public string Label;
    }

    /// <summary>"LargeBarrel" or "large_barrel" as "Large Barrel".</summary>
    private static string Spaced(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return "";
        string spaced = System.Text.RegularExpressions.Regex.Replace(id.Replace('_', ' ').Trim(), "(?<=[a-z])(?=[A-Z])", " ");
        return string.Join(" ", spaced.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w.Substring(1)));
    }

    private readonly IMonitor Monitor;
    private readonly RansackFile Data;
    private static ModConfig Config => ModEntry.Config;
    private readonly Dictionary<string, Kind> Kinds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<(string Sheet, int Index), TileRule>> RulesByLayer = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(CustomSpot Spot, Kind Kind)> Customs = new();
    private readonly HashSet<(string, int, int)> Blocked = new();
    private readonly Dictionary<(string, int, int), Level> SpotSeverity = new();
    private readonly Dictionary<string, Level> MapSeverity = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<TileSheet, string> SheetNames = new();

    /// <summary>The current map's containers, per tile (custom spots can overlap: first available wins).</summary>
    private readonly Dictionary<Point, List<Target>> Targets = new();
    private string CachedLocation;
    private xTile.Map CachedMap;
    private int CachedDay = -1;
    private double LastMessage;
    private string DoneKey => $"{ModEntry.ModId}/Ransacked";
    private string OldDoneKey => $"{ModEntry.ModId}/Pillaged";

    /// <summary>GI-067: this block's tallies per region (this player's ransacking).</summary>
    private readonly Dictionary<string, (double Chance, int Items, double CappedAt)> Tallies = new(StringComparer.OrdinalIgnoreCase);
    private int TallyBlock = -1;
    private double BlockOpenedAt;

    /// <summary>D-053: where the player came into the current map, for the High-severity throw-out.</summary>
    private string EntryLocation;
    private Vector2 EntryTile;

    public Ransack(IModHelper helper, IMonitor monitor)
    {
        this.Monitor = monitor;
        this.Data = helper.Data.ReadJsonFile<RansackFile>("assets/ransack.json")
            ?? new RansackFile();
        bool Active(ContainerType type) => (type.RequireMods == null || type.RequireMods.All(helper.ModRegistry.IsLoaded)) && (type.ExcludeMods == null || !type.ExcludeMods.Any(helper.ModRegistry.IsLoaded));

        foreach ((string id, ContainerType type) in this.Data.Types ?? new())
        {
            if (type != null && Active(type))
                this.Kinds[id] = this.Compile(id, type);
        }
        foreach (TileRule rule in this.Data.Tiles ?? new())
        {
            if (rule?.Sheet == null || rule.Type == null || !this.Kinds.ContainsKey(rule.Type))
                continue; // its type is off (mods) or unknown: its tiles go too
            string layer = string.IsNullOrWhiteSpace(rule.Layer) ? "Buildings" : rule.Layer;
            if (!this.RulesByLayer.TryGetValue(layer, out var rules))
                this.RulesByLayer[layer] = rules = new();
            rules.TryAdd((rule.Sheet.ToLowerInvariant(), rule.Index), rule);
        }
        foreach ((string id, CustomSpot spot) in this.Data.CustomSpots ?? new())
        {
            if (spot != null && Active(spot))
                this.Customs.Add((spot, this.Compile("cs:" + id, spot)));
        }
        foreach (Place place in this.Data.BlockedSpots ?? new())
            this.Blocked.Add((place.Location?.ToLowerInvariant(), place.X, place.Y));
        foreach ((string location, string level) in this.Data.Severity?.Locations ?? new())
        {
            if (ParseLevel(level) is Level l)
                this.MapSeverity[location] = l;
        }
        foreach (Place place in this.Data.Severity?.Spots ?? new())
        {
            if (ParseLevel(place.Level) is Level l)
                this.SpotSeverity[(place.Location?.ToLowerInvariant(), place.X, place.Y)] = l;
        }
        monitor.Log($"Ransacking: {this.Kinds.Count} container types, {this.RulesByLayer.Values.Sum(p => p.Count)} tile rules on {this.RulesByLayer.Count} layer(s), {this.Customs.Count} custom spots.", LogLevel.Trace);
    }

    private static Level? ParseLevel(string value) => value?.ToLowerInvariant() switch
    {
        "low" => Level.Low,
        "medium" or "med" => Level.Medium,
        "high" => Level.High,
        _ => null
    };

    /// <summary>A type's loot per season: its groups from loot.json, plus its own rows (if any) as one more group (D-050).</summary>
    private Kind Compile(string id, ContainerType type)
    {
        Kind kind = new() { Id = id, Chance = Math.Clamp(type.Chance, 0, 1), Severity = ParseLevel(type.Severity) };
        Group[] Groups(IEnumerable<string> ids, List<LootRowData> items, string key)
        {
            List<Group> groups = (ids ?? Enumerable.Empty<string>()).Select(ModEntry.Loot.Tables.Get).Where(p => p != null && !p.IsEmpty).Distinct().ToList();
            List<LootRowData> own = (items ?? new()).Where(p => !string.IsNullOrWhiteSpace(p?.Item)).ToList();
            if (own.Count > 0)
                groups.Add(Group.From(key, own.Select(p => LootTables.Compile(p, s => s.Replace("{{ModId}}", ModEntry.ModId))), trash: false, isEvent: false));
            return groups.ToArray();
        }
        for (int s = 0; s < 4; s++)
        {
            string season = LootTables.Seasons[s];
            bool on = type.Seasons == null || type.Seasons.Count == 0 || type.Seasons.Contains(season, StringComparer.OrdinalIgnoreCase);
            if (!on)
                continue;
            if (type.SeasonalLoot != null)
            {
                // D-050 B: a season with no entry finds nothing
                SeasonLoot loot = type.SeasonalLoot.FirstOrDefault(p => p.Key.Equals(season, StringComparison.OrdinalIgnoreCase)).Value;
                kind.BySeason[s] = loot != null ? Groups(loot.Groups, loot.Items, $"{id}_{season}") : null;
            }
            else
                kind.BySeason[s] = Groups(type.Groups, type.Items, id);
            if (kind.BySeason[s]?.Length == 0)
                kind.BySeason[s] = null;
            if (type.Days != null && type.Days.FirstOrDefault(p => p.Key.Equals(season, StringComparison.OrdinalIgnoreCase)).Value is { Length: 2 } days)
                kind.Days[s] = (days[0], days[1]);
        }
        return kind;
    }

    /// <summary>Today's groups for a kind at a location, or null when it's off-season (no target, no sparkle).</summary>
    private static Group[] Today(Kind kind, GameLocation location)
    {
        int season = (int)(location?.GetSeason() ?? Game1.season);
        Group[] groups = kind.BySeason[season];
        if (groups == null || groups.All(p => p.IsEmpty))
            return null; // nothing to find here in this game (every item belongs to a mod that isn't installed)
        if (kind.Days[season] is (int from, int to))
        {
            int day = Game1.dayOfMonth;
            bool inside = from <= to ? day >= from && day <= to : day >= from || day <= to;
            if (!inside)
                return null;
        }
        return groups;
    }

    public void Invalidate() => this.CachedLocation = null;

    /*********
    ** Where ransacking is allowed (D5)
    *********/
    private bool IsAllowed(GameLocation location)
    {
        string name = location.Name;
        if (this.Data.AllowLocations?.Contains(name, StringComparer.OrdinalIgnoreCase) == true)
            return true; // allowed by hand: overrides every automatic rule
        if (this.Data.ExcludeLocations?.Any(p => LootTables.Glob(p, name) || LootTables.Glob(p, location.NameOrUniqueName)) == true)
            return false;
        return !(location.IsFarm || location.IsGreenhouse || location is StardewValley.Locations.FarmHouse or StardewValley.Locations.MineShaft
            || location.ParentBuilding != null // barns, coops, sheds and cabins on the player's farm
            || name == DumpsterCave.LocationName
            || !location.IsOutdoors // D5: no ransacking indoors
            || BinManager.IsFestivalMap(name));
    }

    /*********
    ** Finding containers (D3, D4)
    *********/
    private Dictionary<Point, List<Target>> GetTargets(GameLocation location)
    {
        string name = location.NameOrUniqueName + (Game1.eventUp ? "#event" : ""); // GI-030 (bug): the event map is a different map
        if (this.CachedLocation == name && ReferenceEquals(this.CachedMap, location.Map) && this.CachedDay == Game1.Date.TotalDays)
            return this.Targets;
        this.CachedLocation = name;
        this.CachedMap = location.Map;
        this.CachedDay = Game1.Date.TotalDays;
        this.Targets.Clear();
        if (Game1.eventUp || location.Map == null || !this.IsAllowed(location))
            return this.Targets;

        string lower = location.Name.ToLowerInvariant();
        int reach = this.Data.Reach?.Locations != null && this.Data.Reach.Locations.FirstOrDefault(p => p.Key.Equals(location.Name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } r ? r.Value : this.Data.Reach?.Default ?? 1;
        Layer buildings = location.Map.GetLayer("Buildings");
        Dictionary<Point, bool> walkable = new();
        string[] ignore = (this.Data.IgnoreActions ?? new()).ToArray();

        foreach ((string layerId, var rules) in this.RulesByLayer)
        {
            Layer layer = location.Map.GetLayer(layerId);
            if (layer == null)
                continue;
            for (int y = 0; y < layer.LayerHeight; y++)
            {
                for (int x = 0; x < layer.LayerWidth; x++)
                {
                    Tile tile = layer.Tiles[x, y];
                    if (tile?.TileSheet == null || !rules.TryGetValue((this.SheetName(tile.TileSheet), tile.TileIndex), out TileRule rule))
                        continue;
                    // a tile with an action only counts when that action is one we keep (Message, TownMailbox) or an idle drop box
                    string action = ActionAt(tile) ?? (layer != buildings ? ActionAt(buildings?.Tiles[x, y]) : null);
                    if (action != null && !ignore.Any(p => action.StartsWith(p, StringComparison.OrdinalIgnoreCase)) && !(this.Data.RansackIdleDropBoxes && action.StartsWith("DropBox", StringComparison.OrdinalIgnoreCase)))
                        continue;
                    Point anchor = new(x + rule.AnchorDx, y + rule.AnchorDy);
                    if (this.Blocked.Contains((lower, anchor.X, anchor.Y)) || !this.Reachable(location, new Point(x, y), reach, walkable))
                        continue;
                    Kind kind = this.Kinds[rule.Type];
                    this.AddTarget(new Point(x, y), new Target { Anchor = anchor, Kind = kind, Severity = this.SeverityFor(lower, anchor, kind.Severity), Action = action, Key = $"{location.NameOrUniqueName}:{anchor.X}:{anchor.Y}", Label = string.IsNullOrWhiteSpace(rule.Label) ? Spaced(kind.Id) : rule.Label.Trim() });
                }
            }
        }
        foreach (Spot spot in this.Data.Spots ?? new())
        {
            if (string.Equals(spot.Location, location.Name, StringComparison.OrdinalIgnoreCase) && spot.Type != null && this.Kinds.TryGetValue(spot.Type, out Kind kind))
            {
                Point at = new(spot.X, spot.Y);
                this.AddTarget(at, new Target { Anchor = at, Kind = kind, OwnerAbsent = spot.OwnerAbsent, Severity = ParseLevel(spot.Severity) ?? this.SeverityFor(lower, at, kind.Severity), Key = $"{location.NameOrUniqueName}:{at.X}:{at.Y}", Label = Spaced(kind.Id) });
            }
        }
        // D3: custom spots are tiles, whatever the map shows there; they still follow map rules, Reach and BlockedSpots
        foreach ((CustomSpot spot, Kind kind) in this.Customs)
        {
            foreach (Position position in spot.Positions ?? new())
            {
                if (!string.Equals(position.Location, location.Name, StringComparison.OrdinalIgnoreCase))
                    continue;
                Point anchor = new(position.X, position.Y);
                if (this.Blocked.Contains((lower, anchor.X, anchor.Y)))
                    continue;
                List<Point> tiles = new() { anchor };
                tiles.AddRange((position.Tiles ?? new()).Where(p => p?.Length == 2 && !(p[0] == 0 && p[1] == 0)).Select(p => new Point(anchor.X + p[0], anchor.Y + p[1])));
                if (!tiles.Any(p => this.Reachable(location, p, reach, walkable)))
                    continue;
                Level severity = this.SpotSeverity.TryGetValue((lower, anchor.X, anchor.Y), out Level own) ? own : kind.Severity ?? this.SeverityFor(lower, anchor, null);
                Target target = new() { Anchor = anchor, Kind = kind, Severity = severity, Key = $"{location.NameOrUniqueName}:{anchor.X}:{anchor.Y}", Label = string.IsNullOrWhiteSpace(spot.Name) ? Spaced(kind.Id) : Spaced(spot.Name) };
                foreach (Point tile in tiles)
                    this.AddTarget(tile, target);
            }
        }
        return this.Targets;
    }

    private void AddTarget(Point tile, Target target)
    {
        if (!this.Targets.TryGetValue(tile, out var list))
            this.Targets[tile] = list = new List<Target>(1);
        list.Add(target);
    }

    /// <summary>D-053: spot, then map, then type; Medium if none.</summary>
    private Level SeverityFor(string location, Point anchor, Level? type)
    {
        if (this.SpotSeverity.TryGetValue((location, anchor.X, anchor.Y), out Level spot))
            return spot;
        if (this.MapSeverity.TryGetValue(location, out Level map))
            return map;
        return type ?? Level.Medium;
    }

    /// <summary>The sheet's own name without folder, extension or season ("spring_outdoorsTileSheet" -> "outdoorstilesheet").</summary>
    private string SheetName(TileSheet sheet)
    {
        if (this.SheetNames.TryGetValue(sheet, out string name))
            return name;
        name = System.IO.Path.GetFileNameWithoutExtension((sheet.ImageSource ?? "").Replace('\\', '/'));
        foreach (string season in CanArt.Seasons)
        {
            if (name.StartsWith(season + "_", StringComparison.OrdinalIgnoreCase))
                name = name.Substring(season.Length + 1);
        }
        return this.SheetNames[sheet] = name.ToLowerInvariant();
    }

    private static string ActionAt(Tile tile)
    {
        if (tile == null)
            return null;
        if (tile.Properties.TryGetValue("Action", out PropertyValue value) || tile.TileIndexProperties.TryGetValue("Action", out value))
        {
            string action = value?.ToString();
            return string.IsNullOrWhiteSpace(action) ? null : action;
        }
        return null;
    }

    /// <summary>D4 Reach: a container counts only when one of its tiles is within N tiles of a tile the player can stand on.</summary>
    private bool Reachable(GameLocation location, Point tile, int reach, Dictionary<Point, bool> memo)
    {
        reach = Math.Max(0, reach);
        for (int dy = -reach; dy <= reach; dy++)
        {
            for (int dx = -reach; dx <= reach; dx++)
            {
                if ((dx != 0 || dy != 0) && this.Walkable(location, new Point(tile.X + dx, tile.Y + dy), memo))
                    return true;
            }
        }
        return false;
    }

    private bool Walkable(GameLocation location, Point p, Dictionary<Point, bool> memo)
    {
        if (memo.TryGetValue(p, out bool known))
            return known;
        bool ok = false;
        Layer back = location.Map.GetLayer("Back");
        if (back != null && p.X >= 0 && p.Y >= 0 && p.X < back.LayerWidth && p.Y < back.LayerHeight && back.Tiles[p.X, p.Y] is Tile ground)
        {
            ok = !location.isWaterTile(p.X, p.Y)
                && !(ground.Properties.TryGetValue("Passable", out PropertyValue pass) && pass?.ToString() == "F") && !(ground.TileIndexProperties.TryGetValue("Passable", out pass) && pass?.ToString() == "F");
            Tile wall = location.Map.GetLayer("Buildings")?.Tiles[p.X, p.Y];
            if (ok && wall != null)
                ok = wall.Properties.ContainsKey("Passable") || wall.TileIndexProperties.ContainsKey("Passable");
        }
        return memo[p] = ok;
    }

    /*********
    ** GI-067: a container takes RansackRestoreDays to fill again, per player
    *********/
    private Dictionary<string, int> DoneCache;
    private long DoneCacheFor = -1;
    private int DoneCacheDay = -1;

    private Dictionary<string, int> GetDone(Farmer who)
    {
        if (this.DoneCache != null && this.DoneCacheFor == who.UniqueMultiplayerID && this.DoneCacheDay == Game1.Date.TotalDays)
            return this.DoneCache;
        Dictionary<string, int> done = new();
        int today = Game1.Date.TotalDays, keep = Math.Max(1, Config.RansackRestoreDays);
        if (who.modData.TryGetValue(this.DoneKey, out string raw))
        {
            foreach (string entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                int at = entry.LastIndexOf('=');
                if (at > 0 && int.TryParse(entry.Substring(at + 1), out int day) && today - day < keep)
                    done[entry.Substring(0, at)] = day;
            }
        }
        else if (who.modData.TryGetValue(this.OldDoneKey, out string old))
        {
            // before 0.25.0: "day|key;key"
            string[] parts = old.Split('|');
            if (parts.Length == 2 && int.TryParse(parts[0], out int day) && today - day < keep)
                foreach (string key in parts[1].Split(';', StringSplitOptions.RemoveEmptyEntries))
                    done[key] = day;
            who.modData.Remove(this.OldDoneKey);
        }
        this.DoneCache = done;
        this.DoneCacheFor = who.UniqueMultiplayerID;
        this.DoneCacheDay = today;
        return done;
    }

    private bool IsDone(Farmer who, string key) => this.GetDone(who).ContainsKey(key);

    private void MarkDone(Farmer who, string key)
    {
        Dictionary<string, int> done = this.GetDone(who);
        done[key] = Game1.Date.TotalDays;
        who.modData[this.DoneKey] = string.Join(";", done.Select(p => $"{p.Key}={p.Value}"));
    }

    public void Reset(Farmer who)
    {
        who.modData.Remove(this.DoneKey);
        who.modData.Remove(this.OldDoneKey);
        this.DoneCache = null;
        this.Tallies.Clear();
        this.CapReason.Clear();
        this.MapLowUntil.Clear();
        this.RegionLowUntil.Clear();
    }

    /*********
    ** GI-067: per region, per time block
    *********/
    /// <summary>D-054: ransack limits count per loot region (a child region shares its parent's); maps the editor doesn't know share "Misc".</summary>
    public static string RegionOf(GameLocation location) => BinManager.RegionOf(location?.Name, null);

    private void SyncBlock()
    {
        int block = Game1.Date.TotalDays * 10000 + LootEngine.BlockStart(Game1.timeOfDay);
        if (block == this.TallyBlock)
            return;
        this.TallyBlock = block;
        this.Tallies.Clear();
        this.CapReason.Clear();
        this.BlockOpenedAt = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
    }

    private bool IsCapped(string region) => this.Tallies.TryGetValue(region, out var t) && t.CappedAt > 0;

    /// <summary>GI-067 follow-ups: Master Thief can go further before lying low (+3 on both limits by default).</summary>
    private static double ChanceCap(Farmer who) => Config.RansackRegionChanceCap + (ModEntry.Skill.Has(who, "MasterThief") ? Config.MasterThiefCapBonus : 0);
    private static int ItemCap(Farmer who) => Config.RansackRegionItemCap + (ModEntry.Skill.Has(who, "MasterThief") ? Config.MasterThiefCapBonus : 0);

    /// <summary>GI-067 follow-up: how much a ransack counts toward both limits: Low x1, Medium x2, High x3.</summary>
    private static int CapWeight(Level severity) => severity switch { Level.Low => 1, Level.High => 3, _ => 2 };

    /// <summary>Why each region is done for this block ("chance" or "items"), for the message.</summary>
    private readonly Dictionary<string, string> CapReason = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Count a ransack against the region. Returns "chance" or "items" when this one reached a limit, else null.</summary>
    private string Tally(string region, double chance, bool found, Level severity, Farmer who)
    {
        (double Chance, int Items, double CappedAt) t = this.Tallies.TryGetValue(region, out var old) ? old : (0d, 0, 0d);
        int weight = CapWeight(severity);
        t.Chance += chance * weight;
        if (found)
            t.Items += weight;
        string reason = null;
        if (t.CappedAt <= 0 && (t.Chance >= ChanceCap(who) - 1e-9 || t.Items >= ItemCap(who)))
        {
            t.CappedAt = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 1;
            reason = t.Items >= ItemCap(who) ? "items" : "chance";
            this.CapReason[region] = reason;
        }
        this.Tallies[region] = t;
        return reason;
    }

    /*********
    ** GI-067 follow-up: lying low after being caught (Medium: this map, High: this region, until two time blocks later)
    *********/
    private readonly Dictionary<string, int> MapLowUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> RegionLowUntil = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> LowSince = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The time block now, counted from the first day (blocks after the last of a day roll into the next morning).</summary>
    private static int BlockIndex()
    {
        int step = BinManager.BlockHours * 100;
        int perDay = (2600 - 600) / step + 1;
        return Game1.Date.TotalDays * perDay + (LootEngine.BlockStart(Game1.timeOfDay) - 600) / step;
    }

    private static string MapKey(GameLocation location) => location?.NameOrUniqueName ?? "";

    /// <summary>"map" or "region" when this player is lying low here, else null.</summary>
    private string LyingLow(GameLocation location, string region)
    {
        int now = BlockIndex();
        if (this.MapLowUntil.TryGetValue(MapKey(location), out int map) && now < map)
            return "map";
        if (this.RegionLowUntil.TryGetValue(region, out int area) && now < area)
            return "region";
        return null;
    }

    private void LieLow(GameLocation location, string region, Level severity)
    {
        double ms = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 1;
        if (severity == Level.High)
        {
            this.RegionLowUntil[region] = BlockIndex() + 2;
            this.LowSince["r:" + region] = ms;
        }
        else if (severity == Level.Medium)
        {
            this.MapLowUntil[MapKey(location)] = BlockIndex() + 2;
            this.LowSince["m:" + MapKey(location)] = ms;
        }
    }

    private static Texture2D SkillSheet;

    /// <summary>GI-067 follow-up: a corner message with the Little Thief icon (Master Thief's gold one once you have it).</summary>
    private static void Notify(Farmer who, string key)
    {
        try
        {
            SkillSheet ??= ModEntry.Instance.Helper.ModContent.Load<Texture2D>("assets/skill_and_profession_icons.png");
            bool master = ModEntry.Skill.Has(who, "MasterThief");
            Hud.Fresh(new IconHudMessage(ModEntry.I18n.Get(key), SkillSheet, new Rectangle(64, master ? 32 : 16, 16, 16)) { timeLeft = 4500f }, ModEntry.ModId + "_RansackLimit");
        }
        catch (Exception ex)
        {
            ModEntry.Log($"Ransack message failed: {ex.Message}");
            Game1.addHUDMessage(HUDMessage.ForCornerTextbox(ModEntry.I18n.Get(key)));
        }
    }

    private static string CapKey(string reason) => reason == "items" ? "ransack.limit.items" : "ransack.limit.chance";

    /*********
    ** Using a container
    *********/
    /// <summary>Handle the action button on a tile. Returns true if it was a container and the click was used up (false lets the tile's own action run).</summary>
    /// <summary>GI-074: how far you can ransack from: one tile (the map's reach in ransack.json), plus your trash picker's reach.</summary>
    public int ReachFor(GameLocation location, Farmer who)
    {
        int reach = Math.Max(1, this.Data.Reach?.Locations != null && this.Data.Reach.Locations.FirstOrDefault(p => p.Key.Equals(location.Name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } r ? r.Value : this.Data.Reach?.Default ?? 1);
        return reach + (ItemManager.GetActivePicker(who) is Tier picker ? ItemManager.PickerReach(picker) : 0);
    }

    private static bool InReach(Vector2 tile, Farmer who, int reach) => Math.Max(Math.Abs(tile.X - who.Tile.X), Math.Abs(tile.Y - who.Tile.Y)) <= reach;

    /// <summary>
    /// GI-074: like a tool. A click within reach (<see cref="ReachFor"/>) ransacks the clicked spot; a click further away ransacks the tile in front of you.
    /// <paramref name="pointed"/> is the tile under the cursor (or the tile in front, for a controller).
    /// </summary>
    public bool TryUse(GameLocation location, Vector2 pointed, Vector2 inFront, Farmer who)
    {
        if (!Config.Ransacking || location == null || Game1.eventUp || !ModEntry.Skill.Has(who, "LittleThief"))
            return false;
        int reach = this.ReachFor(location, who);
        Vector2 tile = InReach(pointed, who, reach) ? pointed : inFront;
        if (!this.GetTargets(location).TryGetValue(new Point((int)tile.X, (int)tile.Y), out var list) || !InReach(tile, who, reach))
            return false;

        // overlapping spots: the first one available today
        Target target = null;
        bool anyDone = false;
        foreach (Target candidate in list)
        {
            if (Today(candidate.Kind, location) == null || this.CoveredByObject(location, candidate))
                continue;
            if (this.IsDone(who, candidate.Key))
            {
                anyDone = true;
                continue;
            }
            target = candidate;
            break;
        }
        if (target == null)
        {
            // GI-067: once it's been gone through, its message (or mailbox) works as usual
            if (list.Any(p => p.Action != null))
                return false;
            return anyDone; // GI-074: no "already searched" message, the screen gets busy
        }
        if (target.Action != null && target.Action.StartsWith("DropBox", StringComparison.OrdinalIgnoreCase) && DropBoxInUse(target.Action))
            return false; // RansackIdleDropBoxes: a drop box a special order is using works as usual
        if (target.OwnerAbsent != null && location.characters.Any(p => p.Name == target.OwnerAbsent))
        {
            this.Say("ransack.watched", new { name = location.characters.First(p => p.Name == target.OwnerAbsent).displayName });
            return true;
        }
        this.SyncBlock();
        string region = RegionOf(location);
        string low = this.LyingLow(location, region);
        if (low != null)
        {
            Notify(who, low == "region" ? "ransack.low.region" : "ransack.low.map");
            return true;
        }
        if (this.IsCapped(region))
        {
            Notify(who, CapKey(this.CapReason.TryGetValue(region, out string why) ? why : "chance"));
            return true;
        }
        this.MarkDone(who, target.Key);
        this.Rummage(location, new Vector2(target.Anchor.X, target.Anchor.Y), target, who, region);
        return true;
    }

    /// <summary>GI-067: something the player placed on a container's tile (a keg, a machine) is never ransacked.</summary>
    private bool CoveredByObject(GameLocation location, Target target)
        => location.objects.TryGetValue(new Vector2(target.Anchor.X, target.Anchor.Y), out StardewValley.Object placed) && placed != null && !placed.IsSpawnedObject;

    private static bool DropBoxInUse(string action)
    {
        string[] parts = action.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string box = parts.Length > 1 ? parts[1] : null;
        return box != null && Game1.player.team.specialOrders.Any(order => order.UsesDropBox(box));
    }

    private void Say(string key, object tokens)
    {
        double now = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        if (now - this.LastMessage < 1500 && now >= this.LastMessage)
            return;
        this.LastMessage = now;
        Game1.addHUDMessage(HUDMessage.ForCornerTextbox(tokens != null ? ModEntry.I18n.Get(key, tokens) : ModEntry.I18n.Get(key)));
    }

    private void Rummage(GameLocation location, Vector2 tile, Target target, Farmer who, string region)
    {
        who.faceGeneralDirection(tile * 64f + new Vector2(32f, 32f));
        location.playSound("woodyStep");
        DelayedAction.playSoundAfterDelay("openBox", 150, location);

        // D2: find chance, then a rarity as a Default can, then one of the type's groups, then one item. GI-067: Master Thief x1.15 and +20% rarity.
        bool master = ModEntry.Skill.Has(who, "MasterThief");
        double chance = target.Kind.Chance * (1 + who.DailyLuck) * (master ? Config.MasterThiefFindMultiplier : 1);
        StoredItem stored = null;
        if (Game1.random.NextDouble() < chance)
        {
            int rarity = RollContext.Now().RollRarity(Tier.Default, Game1.random, master ? Config.MasterThiefRarityMultiplier : 1);
            stored = ModEntry.Loot.RollForRansack(Today(target.Kind, location), rarity, location, target.Anchor, Game1.random);
        }
        Item item = stored != null ? LootEngine.CreateItem(stored) : null;
        string capped = this.Tally(region, target.Kind.Chance, item != null, target.Severity, who);
        if (capped != null)
            DelayedAction.functionAfterDelay(() => Notify(who, CapKey(capped)), 900);
        if (item == null)
        {
            stored = null;
            this.Say("ransack.nothing", null);
        }
        else
        {
            DelayedAction.functionAfterDelay(() => Game1.createItemDebris(item, tile * 64f + new Vector2(0f, -32f), -1, location), 250);
            Statistics.RecordFinds(who, new[] { stored }, "Ransack"); // GI-039
        }
        ModEntry.Skill.AddExperience(who, stored == null ? Xp.RansackNothing : Xp.RansackItem(stored.Rarity)); // GI-057
        ModEntry.Skill.AddStat(who, "Ransacked", 1);

        // being heard: the same noise rules as a can, and the severity's range (D-053)
        int severityNoise = target.Severity switch { Level.Low => -1, Level.High => 1, _ => 0 };
        int radius = Math.Max(ModEntry.Detection.MinNoiseRadius(who), ModEntry.Detection.GetNoiseRadius(Tier.Default, who) + Config.RansackExtraNoise + severityNoise);
        int found = Math.Max(0, stored?.Rarity ?? 0);
        if (Config.ShowSoundRing)
        {
            ModEntry.Ring.Start(location, tile, radius, rarity: found);
            ModEntry.Bins.Send("Wave", new WaveMessage { Location = location.NameOrUniqueName, X = (int)tile.X, Y = (int)tile.Y, Radius = radius, Rarity = found });
        }
        if (Outfit.IsTrashForm(who))
        {
            Outfit.OnSearched(who);
            return; // GI-074 Transformer: nobody spots a can
        }
        List<NPC> people = ModEntry.Detection.GetListeners(location, tile, radius).Where(ModEntry.Detection.IsPerson).ToList();
        Outfit.OnSearched(who, spotted: people.Count > 0);
        if (people.Count > 0)
            this.Caught(location, people, who, target.Severity, region);
        else
            ModEntry.Investigate.Start(location, tile, radius, who, extraReach: Math.Max(0, stored?.Rarity ?? 0)); // GI-067: rarer finds carry further
    }

    /*********
    ** Being caught (D-053)
    *********/
    private void Caught(GameLocation location, List<NPC> people, Farmer who, Level severity, string region)
    {
        this.LieLow(location, region, severity); // GI-067 follow-up
        // GI-026: friendship plus manner, anxiety, age and per-character bonus; lowest speaks, ties at random
        NPC speaker = Temperament.ChooseSpeaker(people, who);
        int loss = severity == Level.Low ? 25 : Config.RansackFriendshipPenalty;
        foreach (NPC npc in people)
        {
            ReactionIcons.Show(npc, ReactionIcons.Kind.Exclaim, (int)severity); // GI-069
            if (npc == speaker || Config.AllWitnessesLoseFriendship)
                FriendshipGuard.Lose(who, npc, loss);
        }
        ModEntry.Skill.RecordSearch(who, location, 0, caught: true, countsAsSearch: false);

        int fine = severity switch { Level.High => Config.RansackFineHigh, Level.Medium => Config.RansackFineMedium, _ => 0 };
        fine = Math.Min(who.Money, Math.Max(0, fine));
        string tone = severity switch { Level.Low => "low", Level.High => "high", _ => "medium" };
        string line = ModEntry.I18n.Get($"ransack.caught.{tone}.{Game1.random.Next(1, 4)}");
        speaker.faceGeneralDirection(who.getStandingPosition());

        void Consequences()
        {
            if (fine > 0)
                who.Money -= fine;
            string text = fine > 0
                ? ModEntry.I18n.Get("ransack.caught.hud.fined", new { name = speaker.displayName, amount = fine })
                : ModEntry.I18n.Get("ransack.caught.hud", new { name = speaker.displayName });
            Hud.Fresh(new HUDMessage(text, HUDMessage.error_type) { timeLeft = 5250f }, ModEntry.ModId + "_Caught");
            if (severity != Level.Low)
                DelayedAction.functionAfterDelay(() => Notify(who, severity == Level.High ? "ransack.low.region" : "ransack.low.map"), 1200);
        }

        if (severity != Level.High)
        {
            speaker.setNewDialogue(new Dialogue(speaker, null, line), add: true, clearOnMovement: true);
            Game1.drawDialogue(speaker);
            Game1.afterDialogues = Consequences;
            return;
        }

        // High: the screen goes black, the call-out plays, then you're back where you came into this map, hurt and fined
        Game1.playSound("thudStep");
        who.jitterStrength = 1f;
        GameLocation entryLocation = this.EntryLocation == location.NameOrUniqueName ? location : null;
        Vector2 entry = this.EntryTile;
        Game1.globalFadeToBlack(() =>
        {
            who.jitterStrength = 0f;
            speaker.setNewDialogue(new Dialogue(speaker, null, line), add: true, clearOnMovement: true);
            Game1.drawDialogue(speaker);
            Game1.afterDialogues = () =>
            {
                who.health = Math.Max(1, who.health - Math.Max(0, Config.RansackDamageHigh));
                Consequences();
                if (entryLocation != null)
                    who.Position = entry * 64f;
                who.Halt();
                Game1.globalFadeToClear();
            };
        }, 0.02f);
    }

    /// <summary>Remember where the player came into a map (D-053's High severity sends them back there).</summary>
    public void OnWarped(GameLocation location, Farmer who)
    {
        this.EntryLocation = location?.NameOrUniqueName;
        this.EntryTile = who.Tile;
        this.Invalidate();
    }

    /*********
    ** Little Thief's eye for containers (GI-066's sparkles, fading when the region is done for the block)
    *********/
    public void Draw(SpriteBatch batch)
    {
        if (!Config.Ransacking || !Config.ShowRansackTargets || !Context.IsPlayerFree || Game1.currentLocation == null || !ModEntry.Skill.Has(Game1.player, "LittleThief"))
            return;
        GameLocation location = Game1.currentLocation;
        var targets = this.GetTargets(location);
        if (targets.Count == 0)
            return;
        this.SyncBlock();
        double ms = Game1.currentGameTime.TotalGameTime.TotalMilliseconds;
        string region = RegionOf(location);
        float fade = 1f;
        string low = this.LyingLow(location, region);
        if (low != null)
            fade = (float)Math.Max(0, 1 - (ms - (this.LowSince.TryGetValue(low == "region" ? "r:" + region : "m:" + MapKey(location), out double since) ? since : 0)) / 1200);
        else if (this.Tallies.TryGetValue(region, out var tally) && tally.CappedAt > 0)
            fade = (float)Math.Max(0, 1 - (ms - tally.CappedAt) / 1200);
        else
            fade = (float)Math.Min(1, (ms - this.BlockOpenedAt) / 1200);
        if (fade <= 0)
            return;
        Farmer who = Game1.player;
        Vector2 player = who.Tile;
        // GI-074 follow-up: every tile of a container sparkles, not just the one that counts
        foreach ((Point tile, var list) in targets)
        {
            if (Math.Abs(tile.X - player.X) > 14 || Math.Abs(tile.Y - player.Y) > 10)
                continue;
            if (this.Available(location, who, list) != null)
                Sparkles.DrawMotes(batch, tile, ms, fade);
        }
    }

    /// <summary>The first container on a tile that can be ransacked now (overlapping custom spots: the first available wins).</summary>
    private Target Available(GameLocation location, Farmer who, List<Target> list)
    {
        foreach (Target target in list)
        {
            if (this.IsDone(who, target.Key) || Today(target.Kind, location) == null || this.CoveredByObject(location, target))
                continue;
            if (target.Action != null && target.Action.StartsWith("DropBox", StringComparison.OrdinalIgnoreCase) && DropBoxInUse(target.Action))
                continue;
            return target;
        }
        return null;
    }

    /// <summary>GI-074: hovering a container you can ransack, within reach, shows "Ransack Label" by the cursor.</summary>
    public void DrawHover(SpriteBatch batch)
    {
        if (!Config.Ransacking || !Context.IsPlayerFree || Game1.currentLocation == null || Game1.activeClickableMenu != null || !ModEntry.Skill.Has(Game1.player, "LittleThief"))
            return;
        GameLocation location = Game1.currentLocation;
        Farmer who = Game1.player;
        Vector2 cursor = new((int)((Game1.getMouseX() + Game1.viewport.X) / 64f), (int)((Game1.getMouseY() + Game1.viewport.Y) / 64f));
        if (!InReach(cursor, who, this.ReachFor(location, who)) || !this.GetTargets(location).TryGetValue(new Point((int)cursor.X, (int)cursor.Y), out var list))
            return;
        Target target = this.Available(location, who, list);
        if (target == null || string.IsNullOrWhiteSpace(target.Label))
            return;
        StardewValley.Menus.IClickableMenu.drawHoverText(batch, ModEntry.I18n.Get("ransack.hover", new { label = target.Label }), Game1.smallFont);
    }

    public string Describe(GameLocation location)
    {
        var targets = this.GetTargets(location).Values.SelectMany(p => p).Distinct().ToList();
        string region = RegionOf(location);
        string tally = this.Tallies.TryGetValue(region, out var t) ? $" | region {region}: chance {t.Chance:0.00}/{ChanceCap(Game1.player)}, items {t.Items}/{ItemCap(Game1.player)}{(t.CappedAt > 0 ? " (done for this block)" : "")}" : $" | region {region}: nothing yet this block";
        string low = this.LyingLow(location, region);
        if (low != null)
            tally += $" | lying low ({low}) until block {(low == "region" ? this.RegionLowUntil[region] : this.MapLowUntil[MapKey(location)])}, now {BlockIndex()}";
        if (targets.Count == 0)
            return (this.IsAllowed(location) ? "No containers here." : "Ransacking isn't allowed on this map.") + tally;
        return string.Join(", ", targets.GroupBy(p => p.Kind.Id).Select(g => $"{g.Count()} {g.Key}")) + tally + " | " + string.Join(" ", targets.Take(12).Select(p => $"({p.Anchor.X},{p.Anchor.Y} {p.Severity})"));
    }
}
