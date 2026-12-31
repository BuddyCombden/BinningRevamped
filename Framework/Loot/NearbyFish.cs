using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework.Loot;

/// <summary>
/// GI-064 / D-038: a can's nearby-fish group, measured with the game's own fishing code at the can's water tile, for a fisher
/// of the can tier's level (2 + 2 per tier) with neutral luck. Results are cached by tile, depth, season, weather, time block and
/// tier, and cleared each morning. Tables for the next time block are measured in the background a little per tick (within a
/// fixed time budget), so filling the cans never waits on 2,000 fishing calls.
/// </summary>
internal sealed class NearbyFishTables
{
    private sealed class Job
    {
        public string Key;
        public string Location;
        public int X, Y, Depth, Level, BlockTime, Target, Done;
        public Random Random;
        public Dictionary<string, int> Counts = new();
    }

    private readonly IMonitor Monitor;
    private readonly Func<NearbyFishData> Settings;
    private readonly Dictionary<string, Group> Cache = new();
    private readonly Queue<Job> Queue = new();
    private readonly HashSet<string> Queued = new();
    private Farmer Fisher;
    private readonly Stopwatch Clock = new();

    public NearbyFishTables(IMonitor monitor, Func<NearbyFishData> settings)
    {
        this.Monitor = monitor;
        this.Settings = settings;
    }

    public void Clear()
    {
        this.Cache.Clear();
        this.Queue.Clear();
        this.Queued.Clear();
        this.NearWater.Clear();
        this.BossFish = null;
    }

    /// <summary>Fish any location lists as a boss catch (legendaries that a mod may not have tagged).</summary>
    private HashSet<string> BossFish;
    private HashSet<string> GetBossFish() => this.BossFish ??= new HashSet<string>(
        DataLoader.Locations(Game1.content).Values.SelectMany(p => p?.Fish ?? new()).Where(p => p?.IsBossFish == true)
            .SelectMany(p => (p.RandomItemId ?? new()).Append(p.ItemId)).Where(p => !string.IsNullOrWhiteSpace(p) && !p.Contains(' ')).Select(p => ItemRegistry.QualifyItemId(p) ?? p));

    public int CachedCount => this.Cache.Count;

    private static (int Depth, int Level) Params(BinInfo info, Tier tier, NearbyFishData settings)
    {
        int depth = info.Water.Length > 2 ? info.Water[2] : settings.DefaultDepth;
        FishingLevelData level = settings.FishingLevel ?? new FishingLevelData();
        return (depth, Math.Max(0, level.Base + level.PerTier * (int)tier));
    }

    private static string KeyOf(GameLocation location, int x, int y, int depth, int level, int blockTime)
        => $"{location.NameOrUniqueName}|{x},{y},{depth}|{location.GetSeason()}|{location.GetWeather()?.Weather}|{blockTime}|{level}";

    /// <summary>The fish group for a can right now, measuring it on the spot if the background work hasn't reached it.</summary>
    public Group Get(BinInfo info, GameLocation location, Tier tier, int blockTime)
    {
        if (info?.Water == null || location == null)
            return null;
        NearbyFishData settings = this.Settings();
        (int depth, int level) = Params(info, tier, settings);
        int x = info.Water[0], y = info.Water[1];
        return this.GetAt(location, x, y, depth, level, blockTime, settings);
    }

    /// <summary>
    /// GI-064 B1: the fish for a nearby_fish loot row. The can's own water tile if it has one, else the nearest water you could fish
    /// in within 10 tiles of the source, else the location's fish at the source tile.
    /// </summary>
    public Group GetNear(BinInfo source, GameLocation location, Tier tier, int blockTime)
    {
        if (source == null || location == null)
            return null;
        if (source.Water != null)
            return this.Get(source, location, tier, blockTime);
        NearbyFishData settings = this.Settings();
        FishingLevelData fisher = settings.FishingLevel ?? new FishingLevelData();
        int level = Math.Max(0, fisher.Base + fisher.PerTier * (int)tier);
        (int x, int y, int depth) = this.WaterNear(location, source.X, source.Y) ?? (source.X, source.Y, settings.DefaultDepth);
        return this.GetAt(location, x, y, depth, level, blockTime, settings);
    }

    private const int WaterSearchTiles = 10;
    /// <summary>The nearest water per source tile, kept for the day.</summary>
    private readonly Dictionary<(string, int, int), (int X, int Y, int Depth)?> NearWater = new();

    private (int X, int Y, int Depth)? WaterNear(GameLocation location, int x, int y)
    {
        var key = (location.NameOrUniqueName, x, y);
        if (this.NearWater.TryGetValue(key, out var known))
            return known;
        (int X, int Y, int Depth)? found = null;
        int best = WaterSearchTiles * WaterSearchTiles + 1;
        for (int dy = -WaterSearchTiles; dy <= WaterSearchTiles; dy++)
        {
            for (int dx = -WaterSearchTiles; dx <= WaterSearchTiles; dx++)
            {
                int distance = dx * dx + dy * dy;
                if (distance >= best || !location.isTileOnMap(x + dx, y + dy) || !location.isTileFishable(x + dx, y + dy))
                    continue;
                best = distance;
                found = (x + dx, y + dy, 0);
            }
        }
        if (found is { } at)
            found = (at.X, at.Y, StardewValley.Tools.FishingRod.distanceToLand(at.X, at.Y, location)); // 0 to 5, as for a bobber there
        return this.NearWater[key] = found;
    }

    private Group GetAt(GameLocation location, int x, int y, int depth, int level, int blockTime, NearbyFishData settings)
    {
        string key = KeyOf(location, x, y, depth, level, blockTime);
        if (this.Cache.TryGetValue(key, out Group group))
            return group;
        Job job = this.NewJob(key, location, x, y, depth, level, blockTime, settings);
        this.Run(job, int.MaxValue);
        return this.Finish(job, settings);
    }

    /// <summary>Queue the fish tables the next time block will need, to be measured over the coming ticks.</summary>
    public void Prepare(IEnumerable<(BinInfo Info, Tier Tier)> cans, int blockTime)
    {
        NearbyFishData settings = this.Settings();
        foreach ((BinInfo info, Tier tier) in cans)
        {
            GameLocation location = Game1.getLocationFromName(info.Location);
            if (info.Water == null || location == null)
                continue;
            (int depth, int level) = Params(info, tier, settings);
            string key = KeyOf(location, info.Water[0], info.Water[1], depth, level, blockTime);
            if (this.Cache.ContainsKey(key) || !this.Queued.Add(key))
                continue;
            this.Queue.Enqueue(this.NewJob(key, location, info.Water[0], info.Water[1], depth, level, blockTime, settings));
        }
    }

    /// <summary>Background work: up to about <paramref name="budgetMs"/> of fishing calls this tick.</summary>
    public void Update(double budgetMs)
    {
        if (this.Queue.Count == 0 || !Context.IsWorldReady || !Context.IsMainPlayer)
            return;
        this.Clock.Restart();
        NearbyFishData settings = this.Settings();
        while (this.Queue.Count > 0 && this.Clock.Elapsed.TotalMilliseconds < budgetMs)
        {
            Job job = this.Queue.Peek();
            if (this.Cache.ContainsKey(job.Key))
            {
                this.Queue.Dequeue();
                this.Queued.Remove(job.Key);
                continue;
            }
            this.Run(job, budgetMs);
            if (job.Done >= job.Target)
            {
                this.Queue.Dequeue();
                this.Queued.Remove(job.Key);
                this.Finish(job, settings);
            }
        }
    }

    private Job NewJob(string key, GameLocation location, int x, int y, int depth, int level, int blockTime, NearbyFishData settings)
    {
        return new Job
        {
            Key = key,
            Location = location.NameOrUniqueName,
            X = x,
            Y = y,
            Depth = depth,
            Level = level,
            BlockTime = blockTime,
            Target = Math.Clamp(settings.Samples, 1, 20000),
            Random = Utility.CreateRandom(Game1.uniqueIDForThisGame, Game1.Date.TotalDays, Game1.hash.GetDeterministicHashCode(location.NameOrUniqueName), x * 1000 + y, blockTime)
        };
    }

    /// <summary>
    /// Ask the game for a fish at the tile, as many times as the budget allows. The game's random, clock and shared luck are
    /// swapped for the job's own while it runs and put back afterwards, so nothing else is affected.
    /// </summary>
    private void Run(Job job, double budgetMs)
    {
        GameLocation location = Game1.getLocationFromName(job.Location);
        if (location == null)
        {
            job.Done = job.Target;
            return;
        }
        NearbyFishData settings = this.Settings();
        HashSet<string> exclude = new(settings.ExcludeTags ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
        this.Fisher ??= new Farmer();
        this.Fisher.fishingLevel.Value = job.Level;
        this.Fisher.Position = new Vector2(job.X, job.Y) * 64f;

        Random savedRandom = Game1.random;
        int savedTime = Game1.timeOfDay;
        var luck = Game1.player.team.sharedDailyLuck;
        double savedLuck = luck.Value;
        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            Game1.random = job.Random;
            Game1.timeOfDay = job.BlockTime;
            if (luck.Value != settings.Luck)
                luck.Value = settings.Luck;
            Vector2 bobber = new(job.X, job.Y);
            HashSet<string> bosses = this.GetBossFish();
            while (job.Done < job.Target)
            {
                job.Done++;
                Item fish = GameLocation.GetFishFromLocationData(location.Name, bobber, job.Depth, this.Fisher, isTutorialCatch: false, isInherited: false, location);
                if (fish is StardewValley.Object { Category: StardewValley.Object.FishCategory } && !bosses.Contains(fish.QualifiedItemId) && !fish.GetContextTags().Any(exclude.Contains))
                    job.Counts[fish.QualifiedItemId] = job.Counts.GetValueOrDefault(fish.QualifiedItemId) + 1;
                if ((job.Done & 31) == 0 && watch.Elapsed.TotalMilliseconds >= budgetMs)
                    break;
            }
        }
        catch (Exception ex)
        {
            job.Done = job.Target;
            this.Monitor.LogOnce($"Couldn't measure the fish at {job.Location} ({job.X}, {job.Y}): {ex.Message}", LogLevel.Trace);
        }
        finally
        {
            Game1.random = savedRandom;
            Game1.timeOfDay = savedTime;
            if (luck.Value != savedLuck)
                luck.Value = savedLuck;
        }
    }

    /// <summary>Split the measured fish into Uncommon to Legendary: sorted most to least likely to bite, each fish in the band holding the midpoint of its share.</summary>
    private Group Finish(Job job, NearbyFishData settings)
    {
        int total = job.Counts.Values.Sum();
        List<Row> rows = new();
        if (total > 0)
        {
            var fishData = DataLoader.Fish(Game1.content);
            int Difficulty(string qualified)
            {
                string id = qualified.StartsWith("(O)") ? qualified.Substring(3) : qualified;
                return fishData.TryGetValue(id, out string raw) && raw.Split('/') is { Length: > 1 } f && int.TryParse(f[1], out int d) ? d : 999;
            }
            double Share(string band, double fallback) => settings.Bands != null && settings.Bands.TryGetValue(band, out double v) ? v : fallback;
            double uncommon = Share("uncommon", 0.60), rare = Share("rare", 0.25), epic = Share("epic", 0.12), legendary = Share("legendary", 0.03);
            double sum = Math.Max(0.0001, uncommon + rare + epic + legendary);
            double toUncommon = uncommon / sum, toRare = (uncommon + rare) / sum, toEpic = (uncommon + rare + epic) / sum;
            double running = 0;
            foreach (var fish in job.Counts.Select(p => (Id: p.Key, P: p.Value / (double)total)).OrderByDescending(p => p.P).ThenBy(p => Difficulty(p.Id)).ThenBy(p => p.Id, StringComparer.Ordinal))
            {
                double mid = running + fish.P / 2;
                running += fish.P;
                int band = mid < toUncommon ? 1 : mid < toRare ? 2 : mid < toEpic ? 3 : 4;
                rows.Add(new Row { Item = fish.Id, Rarity = band, Kind = RowKind.Item, Valid = 1, Weight = fish.P });
            }
        }
        Group group = Group.From(LootTables.FishGroup, rows, trash: false, isEvent: false, weighted: settings.WeightByHookChance);
        this.Cache[job.Key] = group;
        return group;
    }

    /// <summary>For `br fish`: the cached tables.</summary>
    public IEnumerable<string> Describe() => this.Cache.Select(p => $"{p.Key}: " + string.Join(", ", p.Value.All.Select(r => $"{r.Item} r{r.Rarity}")));
}
