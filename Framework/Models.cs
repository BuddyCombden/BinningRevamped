using System.Collections.Generic;
using BinningRevamped.Framework.Loot;
using StardewValley.GameData.GarbageCans;

namespace BinningRevamped.Framework;

/// <summary>A can this mod places on a map (assets/bins.json).</summary>
public sealed class BinPlacement
{
    public string Id { get; set; }
    public string Asset { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public string Tier { get; set; } = "Default";
    public List<string> Themes { get; set; } = new();
    public string Region { get; set; }
    /// <summary>"Revamped" (new in this mod) or "Legacy" (carried over from Binning Skill).</summary>
    public string Source { get; set; } = "Revamped";
    /// <summary>"Metal" (default) or "Wood": looks only (D-020).</summary>
    public string Style { get; set; }
    /// <summary>All of these mods must be installed.</summary>
    public List<string> Mods { get; set; }
    /// <summary>None of these mods may be installed.</summary>
    public List<string> NotMods { get; set; }
    /// <summary>GI-064: loot groups added to this can only (theme groups stay in Themes).</summary>
    public List<string> LootGroups { get; set; }
    /// <summary>GI-064: inherited loot groups (global, region or map) blocked on this can; "NearbyFish" blocks the fish group.</summary>
    public List<string> HiddenGroups { get; set; }
    /// <summary>GI-064: trash groups added to this can only.</summary>
    public List<string> TrashGroups { get; set; }
    /// <summary>GI-064: inherited trash groups blocked on this can.</summary>
    public List<string> HiddenTrashGroups { get; set; }
    /// <summary>GI-064: [x, y] or [x, y, depth]: the water tile this can's nearby fish come from (worked out by the editor).</summary>
    public int[] Water { get; set; }
    /// <summary>C2: the loot region (the mod that loads the map) the can's pools are keyed by.</summary>
    public string LootRegion { get; set; }
    /// <summary>C2: Global, Region, Map or None forces that one pool level; missing = automatic.</summary>
    public string Pool { get; set; }
    /// <summary>B3 / D-046: changes the can the map already has at X,Y, keeping its id.</summary>
    public bool Override { get; set; }
    /// <summary>B3: clears the can the map has at X,Y.</summary>
    public bool Removed { get; set; }
}

/// <summary>GI-068: Jimothys raid by loot region.</summary>
public sealed class JimothyData
{
    /// <summary>Loot region to the location its Jimothys raid (null = no raids).</summary>
    public Dictionary<string, string> Targets { get; set; } = new();
    /// <summary>Farm location to its loot region.</summary>
    public Dictionary<string, string> Farms { get; set; } = new();
    public string DefaultRegion { get; set; } = "Vanilla";
}

public sealed class BinFile
{
    public List<BinPlacement> Bins { get; set; } = new();
    /// <summary>B1: maps allowed by hand (overrides the automatic rules).</summary>
    public List<string> AllowLocations { get; set; } = new();
    /// <summary>B1: maps blocked by hand.</summary>
    public List<string> BlockLocations { get; set; } = new();
    public JimothyData Jimothy { get; set; }
}

/// <summary>A loot row in the older files (events.json before D-041).</summary>
public sealed class LootEntry
{
    public string Item { get; set; }
    public int Weight { get; set; } = 1;
    public int Rarity { get; set; }
    public int Min { get; set; } = 1;
    public int Max { get; set; } = 1;
    public int Quality { get; set; }
}


public sealed class LegacyCan { public List<GarbageCanItemData> Items { get; set; } = new(); }

/// <summary>One item waiting in a can.</summary>
public sealed class StoredItem
{
    public string ItemId { get; set; }
    public int Stack { get; set; } = 1;
    public int Quality { get; set; }
    public int Rarity { get; set; }
    /// <summary>The FLAVORED_ITEM query that made it (Blueberry Wine, Pickled Beet...), so it comes out with its flavor; null for anything else.</summary>
    public string Flavor { get; set; }
    /// <summary>Goes straight to the inventory (hats and the like) instead of popping out as debris.</summary>
    public bool Direct { get; set; }
    /// <summary>BR-102: another mod's quest item (its garbage-can entry id); only players on that quest can take it, and garbage day leaves it.</summary>
    public string QuestEntry { get; set; }
}

/// <summary>Everything this mod remembers about one can.</summary>
public sealed class BinState
{
    public List<StoredItem> Items { get; set; } = new();
    public float Pressure { get; set; }
    public int AddedToday { get; set; }
    public bool LootedThisBlock { get; set; }
    /// <summary>The player has put a hand in this can this block (counts as one search for stats and the ceremony, however many clicks follow).</summary>
    public bool TouchedThisBlock { get; set; }
    /// <summary>When the can was last searched (total days and time of day), for the status tooltip (D-021). -1 = never.</summary>
    public int LastSearchedDay { get; set; } = -1;
    public int LastSearchedTime { get; set; }
    /// <summary>GI-076: tiers added to the base tier this week (0 to 3).</summary>
    public int WeeklyBonus { get; set; }
    /// <summary>The day someone last took an item out (total days), or -1.</summary>
    public int LastLootedDay { get; set; } = -1;
    /// <summary>The base tier after upgrade modules, or -1 to use the can's own tier.</summary>
    public int UpgradedTier { get; set; } = -1;
    /// <summary>The day the garbage truck last emptied this can, until someone searches it (BR-037).</summary>
    public int EmptiedDay { get; set; } = -1;
    /// <summary>The lid is off until this time on this day (searched, raided, or emptied by the truck).</summary>
    public int OpenDay { get; set; } = -1;
    public int OpenUntil { get; set; }
    /// <summary>The lid was blown clear off (a legendary find), so there is none leaning against the can.</summary>
    public bool LidGone { get; set; }
    /// <summary>Times trash wanted to land here but couldn't (full / daily cap). Feeds trash piles later (D-005).</summary>
    public int Overflow { get; set; }
    /// <summary>GI-074: the time block (BinManager.BlockKey) whose start last added something, for "Used Recently" / "Filled Recently".</summary>
    public int FilledAtBlock { get; set; } = -1;
    /// <summary>A Jimothy raided this can overnight, so it starts the day already searched (D-010).</summary>
    public bool RaidedOvernight { get; set; }
    /// <summary>GI-078: snow lies on this can (it snowed here this winter and nobody has searched it since).</summary>
    public bool Snow { get; set; }
}

public sealed class SaveState
{
    public Dictionary<string, BinState> Bins { get; set; } = new();
    public int LastProcessedDay { get; set; } = -1;
    /// <summary>1 once this save's weekly bonuses follow GI-076.</summary>
    public int WeeklyBonusVersion { get; set; }
    /// <summary>Set overnight when a Jimothy took something from a can, for the morning message.</summary>
    public bool JimothyRaided { get; set; }
    /// <summary>GI-038: this morning's Jimothy message: "treasure", "raided" or "full".</summary>
    public string JimothyNews { get; set; }
    /// <summary>GI-046: yesterday had a storm, so piles wash up this morning.</summary>
    public bool StormYesterday { get; set; }
    /// <summary>D-035: garbage day ran at the end of the day; say so in the morning.</summary>
    public bool MissedGarbageNotice { get; set; }
}

/// <summary>Where a can is in the world right now (rebuilt every day from the loaded maps).</summary>
public sealed class BinInfo
{
    public string Id;
    public string Location;
    public int X;
    public int Y;
    public Tier NativeTier;
    public List<string> Themes;
    public string Region;
    /// <summary>"Revamped", "Legacy" or "Native" (vanilla and other mods' cans).</summary>
    public string Source;
    /// <summary>0 = metal, 1 = wood.</summary>
    public int Style;
    /// <summary>GI-064: per-can group changes and the water tile (from bins.json).</summary>
    public List<string> LootGroups, HiddenGroups, TrashGroups, HiddenTrashGroups;
    public int[] Water;
    /// <summary>D-034: another mod draws this can its own way. Its art is left alone; it fills and searches like ours and stays at base tier (unless its bins.json row sets one).</summary>
    public bool CustomArt;
    /// <summary>C2: the can's own loot region (from its bins.json row), else its location's.</summary>
    public string LootRegion;
    public PoolMode Pool;
    /// <summary>The can has a bins.json row (its own groups, tier and so on).</summary>
    public bool HasRow;
    /// <summary>On a farm map (crafted cans there fill slower and take Common from the Global trash pool only).</summary>
    public bool OnFarm;
    /// <summary>B7: drawn by another mod with its own clean / dirty tiles (e.g. "CentralStation").</summary>
    public string External;
}

/// <summary>Multiplayer messages.</summary>
public sealed class BinMessage
{
    public string Id { get; set; }
    public BinState State { get; set; }
}

public sealed class SearchRequest
{
    public string Id { get; set; }
    public string Location { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public bool TakeAll { get; set; }
    public long Player { get; set; }
}

public sealed class SearchResult
{
    public string Id { get; set; }
    public bool Refused { get; set; }
    public bool FirstTouch { get; set; }
    public bool WasOpen { get; set; }
    public List<StoredItem> Items { get; set; } = new();
    public int Style { get; set; }
    /// <summary>How full the can was before this search (the lid starts from the frame it rested on).</summary>
    public int Fullness { get; set; }
    public int Band { get; set; }
    public int Handle { get; set; }
    /// <summary>GI-078: the lid was lying beside an overflowing can, so nothing pops off.</summary>
    public bool LidWasBeside { get; set; }
    /// <summary>GI-078: the lid had snow on it before this search.</summary>
    public bool Snow { get; set; }
}

/// <summary>D-062: a lid popping, a hand in an open can, or an item flying out, replayed in full by every other player on that map (the game's own sprite broadcast drops what happens when a sprite lands).</summary>
public sealed class EffectMessage
{
    public string Location { get; set; }
    public string Id { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Style { get; set; }
    public int Fullness { get; set; }
    public int Band { get; set; }
    public int Handle { get; set; }
    public int Tint { get; set; } = -1;
    public int Rarity { get; set; }
    /// <summary>GI-078: the lid carries snow until it bounces off the rim.</summary>
    public bool Snow { get; set; }
    // an item in flight
    public string ItemId { get; set; }
    public float FromX { get; set; }
    public float FromY { get; set; }
    public float ToX { get; set; }
    public float ToY { get; set; }
}

/// <summary>D-062: the host's settings that decide what a can looks like and when blocks start; everyone else follows them while connected.</summary>
public sealed class HostRules
{
    public int TimeBlockHours { get; set; }
    public int MaxItemsPerBin { get; set; }
    public bool WeeklyTierBonus { get; set; }
}

public sealed class WaveMessage
{
    public string Location { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int Radius { get; set; }
    public int Rarity { get; set; }
}
