using System;
using System.Collections.Generic;
using System.Linq;
using BinningRevamped.Framework.Loot;
using Newtonsoft.Json.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.GarbageCans;

namespace BinningRevamped.Framework;

/// <summary>
/// Festival and event garbage (F-LOOT-04, D-041): while an event runs, a can it affects that rolls Uncommon or better first has
/// the event's chance to take its item from the event's loot group. Also keeps other mods' quest items waiting in their cans (F-COMPAT-03).
/// </summary>
internal sealed class EventGarbage
{
    public sealed class QuestEntry
    {
        public string Mod { get; set; }
        public string EntryId { get; set; }
    }

    public sealed class QuestFile
    {
        public List<QuestEntry> Entries { get; set; } = new();
    }

    private readonly IMonitor Monitor;
    private readonly IModHelper Helper;
    /// <summary>Every event in events.json.</summary>
    public List<EventData> Events { get; } = new();
    /// <summary>GI-064 A2: events left out because of the mods installed, with why.</summary>
    public List<string> Skipped { get; } = new();
    private readonly List<QuestEntry> QuestEntries;
    /// <summary>Events switched on or off by the test command, regardless of the calendar.</summary>
    public Dictionary<string, bool> Forced { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The events running in the current time block, worked out once per block (none for most of the year).</summary>
    private readonly List<(EventData Event, Group Group)> Running = new();
    private static readonly (EventData, Group)[] None = Array.Empty<(EventData, Group)>();

    public EventGarbage(IModHelper helper, IMonitor monitor)
    {
        this.Helper = helper;
        this.Monitor = monitor;
        this.QuestEntries = (helper.Data.ReadJsonFile<QuestFile>("assets/quest_items.json") ?? new QuestFile()).Entries
            .Where(p => p.EntryId != null && (p.Mod == null || helper.ModRegistry.IsLoaded(p.Mod))).ToList();
    }

    /// <summary>Read events.json: the editor's formats (editor-3: Start and End; editor-2: Dates and Duration), or the oldest one, whose item tables become event groups.</summary>
    public void Load(LootEngine loot)
    {
        this.Events.Clear();
        this.Skipped.Clear();
        JObject root = this.Helper.Data.ReadJsonFile<JObject>("assets/events.json");
        if (root?["Events"] is not JArray list)
            return;
        foreach (JToken token in list)
        {
            if (token is not JObject obj)
                continue;
            if (obj["Dates"] != null || obj["Group"] != null)
            {
                EventData e = obj.ToObject<EventData>();
                if (e == null || !this.ModsAllow(e))
                    continue;
                LootTables.ConvertDates(e, LastBlockStart());
                if (e.Start == null || e.End == null)
                    this.Monitor.Log($"Event '{e.Id}' has no start or end in events.json, so it never runs.", LogLevel.Trace);
                this.Events.Add(e);
                continue;
            }
            // the older format: date = the festival day, Duration = StartOffset + Days - 1, its own items as a group
            string id = obj.Value<string>("Id") ?? $"event{this.Events.Count}";
            List<LootRowData> rows = (obj["Items"] as JArray)?.Select(p => p.ToObject<LootRowData>()).Where(p => p?.Item != null).ToList() ?? new();
            string group = "event_" + id;
            loot.AddGroup(group, rows, isEvent: true);
            EventData old = new()
            {
                Id = id,
                Name = id,
                Group = group,
                Chance = obj.Value<double?>("Chance") ?? 0.5,
                Dates = new List<EventDateData> { new() { Season = obj.Value<string>("Season"), Day = obj.Value<int?>("Day") ?? 1 } },
                Maps = (obj["Locations"] as JArray)?.Select(p => p.ToString()).ToList() ?? new(),
                Duration = Math.Max(0, (obj.Value<int?>("StartOffset") ?? 1) + (obj.Value<int?>("Days") ?? 2) - 1)
            };
            LootTables.ConvertDates(old, LastBlockStart());
            this.Events.Add(old);
        }
        int missing = this.Events.Count(e => loot.Tables.Get(e.Group) == null);
        this.Monitor.Log($"Event garbage: {this.Events.Count} events{(missing > 0 ? $", {missing} with no loot group in loot.json" : "")}.", missing > 0 ? LogLevel.Info : LogLevel.Trace);
    }

    /// <summary>GI-064 A2: whether the mods installed let an event run; checked once, when events.json is read.</summary>
    private bool ModsAllow(EventData e)
    {
        string missing = (e.RequireMods ?? new()).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && !this.Helper.ModRegistry.IsLoaded(p.Trim()));
        string blocking = (e.ExcludeMods ?? new()).FirstOrDefault(p => !string.IsNullOrWhiteSpace(p) && this.Helper.ModRegistry.IsLoaded(p.Trim()));
        if (missing == null && blocking == null)
            return true;
        string why = missing != null ? $"needs {missing}" : $"off with {blocking}";
        this.Skipped.Add($"{e.Id} ({why})");
        this.Monitor.Log($"Event '{e.Id}' skipped: {why}.", LogLevel.Trace);
        return false;
    }

    /// <summary>The last time block of a day starts at this time.</summary>
    public static int LastBlockStart()
    {
        int step = BinManager.BlockHours * 100;
        return 600 + (2600 - 600 - 1) / step * step;
    }

    /// <summary>Whether an event is running in the time block that starts at <paramref name="blockStart"/>.</summary>
    public bool IsRunning(EventData e, int blockStart)
    {
        if (this.Forced.TryGetValue(e.Id ?? "", out bool forced))
            return forced;
        int step = BinManager.BlockHours * 100;
        return LootTables.IsRunning(e, Game1.seasonIndex * 28 + Game1.dayOfMonth, blockStart, Math.Min(2600, blockStart + step));
    }

    /// <summary>Host, at each time block: work out which events are running.</summary>
    public void RefreshRunning(int blockStart)
    {
        this.Running.Clear();
        foreach (EventData e in this.Events)
        {
            Group group = ModEntry.Loot.Tables.Get(e.Group);
            if (group == null || group.IsEmpty || e.Chance <= 0 || !this.IsRunning(e, blockStart))
                continue;
            this.Running.Add((e, group));
        }
    }

    /// <summary>The running events that affect a can, in file order. Empty (and free) when nothing runs.</summary>
    public IReadOnlyList<(EventData Event, Group Group)> RunningFor(BinInfo info)
    {
        if (this.Running.Count == 0 || info == null)
            return None;
        List<(EventData, Group)> result = null;
        foreach (var entry in this.Running)
        {
            if (LootTables.Affects(entry.Event, info.Location, ModEntry.Loot.Tables.RegionFor(info.Location, info.LootRegion), info.X, info.Y))
                (result ??= new()).Add(entry);
        }
        return (IReadOnlyList<(EventData, Group)>)result ?? None;
    }

    /*********
    ** Quest items from other mods
    *********/
    public bool IsQuestEntry(string entryId) => entryId != null && this.QuestEntries.Any(p => p.EntryId.Equals(entryId, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// BR-102: who may take a quest item. Questable Tractor's shoes: whoever is on its loader quest at "SnagAlexsOldShoes" or later
    /// (including finished). The quest belongs to the main player; its step is in their modData. Other quest items: anyone.
    /// </summary>
    public bool CanTakeQuestItem(Farmer who, string entryId)
    {
        if (!entryId.Equals(ShoeEntry, StringComparison.OrdinalIgnoreCase))
            return true;
        if (who == null || !who.IsMainPlayer || !who.modData.TryGetValue(LoaderStatusKey, out string raw) || string.IsNullOrEmpty(raw))
            return false;
        int step = Array.IndexOf(LoaderSteps, raw.Split(',')[0].Trim());
        return step < 0 ? raw.Contains("omplete", StringComparison.OrdinalIgnoreCase) : step >= Array.IndexOf(LoaderSteps, "SnagAlexsOldShoes");
    }

    /// <summary>BR-102: the quest mod's chance for its entry: a RANDOM in its condition, else the can's base chance unless the entry ignores it.</summary>
    private static double QuestChance(GarbageCanItemData entry, GarbageCanEntryData can, GarbageCanData all)
    {
        double chance = 1;
        var match = System.Text.RegularExpressions.Regex.Match(entry.Condition ?? "", @"\bRANDOM\s+([0-9.]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (match.Success && double.TryParse(match.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double random))
            chance = random;
        if (!entry.IgnoreBaseChance)
            chance *= can.BaseChance > 0 ? can.BaseChance : all.DefaultBaseChance;
        return Math.Clamp(chance, 0, 1);
    }

    public const string ShoeEntry = "QuestableTractor.AlexesOldShoe";
    public const string ShoeItem = "(O)NermNermNerm.QuestableTractor.AlexesShoe";
    public const string LoaderStatusKey = "QuestableTractor.LoaderStatus";
    private static readonly string[] LoaderSteps = { "TalkToClint", "FindSomeShoes", "SnagAlexsOldShoes", "LinusSniffing1", "LinusSniffing2", "LinusSniffing3", "LinusSniffing4", "LinusSniffing5", "DisguiseTheShoes", "GiveShoesToClint", "WaitForClint1", "WaitForClint2", "PickUpLoader", "InstallTheLoader" };

    /// <summary>The can Questable Tractor puts the shoes in (Evelyn's unless its entry says otherwise).</summary>
    public string ShoeCan()
    {
        try
        {
            foreach ((string canId, GarbageCanEntryData can) in DataLoader.GarbageCans(Game1.content).GarbageCans)
                if (can?.Items?.Any(p => ShoeEntry.Equals(p.Id, StringComparison.OrdinalIgnoreCase)) == true)
                    return BinManager.NormalizeId(canId);
        }
        catch { }
        return BinManager.NormalizeId("Evelyn");
    }

    /// <summary>Host, each time block: any can whose loot table currently lists a known quest entry gets that item on top, once.</summary>
    public void PlaceQuestItems()
    {
        if (!Context.IsMainPlayer || this.QuestEntries.Count == 0)
            return;
        try
        {
            GarbageCanData all = DataLoader.GarbageCans(Game1.content);
            foreach ((string canId, GarbageCanEntryData can) in all.GarbageCans)
            {
                foreach (GarbageCanItemData entry in can?.Items ?? new())
                {
                    if (!this.IsQuestEntry(entry.Id) || string.IsNullOrWhiteSpace(entry.ItemId))
                        continue;
                    string id = BinManager.NormalizeId(canId);
                    string qualified = ItemRegistry.QualifyItemId(entry.ItemId) ?? entry.ItemId;
                    BinState state = ModEntry.Bins.GetState(id);
                    if (state.Items.Any(p => p.ItemId == qualified))
                        continue;
                    // BR-102: the quest mod's own chance X, applied to the rarity roll: in the can when roll * (1 + X) > 1
                    double chance = QuestChance(entry, can, all);
                    double roll = Game1.random.NextDouble();
                    if (roll * (1 + chance) <= 1)
                        continue;
                    state.Items.Add(new StoredItem { ItemId = qualified, Stack = 1, Rarity = 1, QuestEntry = entry.Id });
                    BinManager.SortStack(state); // GI-078 follow-up: sorted by rarity like every other item
                    state.LootedThisBlock = false;
                    ModEntry.Bins.MarkDirty(id);
                    this.Monitor.Log($"Quest item '{entry.Id}' is waiting in can '{id}' (chance {chance:P0}, roll {roll:0.00}).", LogLevel.Trace);
                }
            }
        }
        catch (Exception ex)
        {
            this.Monitor.LogOnce($"Couldn't check for quest items in garbage cans: {ex.Message}", LogLevel.Trace);
        }
    }
}
