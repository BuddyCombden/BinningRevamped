using System.Linq;
using System.Collections.Generic;
namespace BinningRevamped;

/// <summary>Player-editable settings (config.json / Generic Mod Config Menu).</summary>
public sealed class ModConfig
{
    // ---- bins & time blocks (D-003, D-007) ----
    /// <summary>Length of a time block in in-game hours. Cans can be re-searched once per block and may gain an item at each block start.</summary>
    /// <remarks>Renamed from BlockHours in 0.2.0 so the new 6-hour default (GI-003) replaces the old saved value.</remarks>
    public int TimeBlockHours { get; set; } = 6;
    /// <summary>In-game minutes a searched can stays visibly open (lid off) before the lid goes back on (GI-003).</summary>
    public int OpenLidMinutes { get; set; } = 30;
    public int MaxItemsPerBin { get; set; } = 3; // GI-078 follow-up: a plain can holds 3; Gold +1, Radioactive +1 more
    /// <summary>Marks config files that have had the 0.30.0 item limit (5 to 3) moved over once.</summary>
    public int CapacityDefaultsVersion { get; set; } = 1;
    /// <summary>Can IDs (bins.json) that may replace a decoration another mod put on their tile, instead of being left out (GI-017). Robin's can sits where SVE has a pot.</summary>
    public List<string> CansThatReplaceTiles { get; set; } = new() { "Mountain_Robins" };
    /// <summary>A can whose tile holds another mod's lone decoration (a pot, barrel or crate: no action, nothing built above it, not mid-row) replaces it instead of being left out. Structures still win.</summary>
    public bool CansReplaceDecorations { get; set; } = true;
    /// <summary>False (default): each click takes one item out of the can. True: one click takes everything (GI-012).</summary>
    public bool TakeAllOnSearch { get; set; } = false;
    /// <summary>True (default): a can doesn't start a new noise wave (or a new chance to be heard) until its last wave has finished (GI-012).</summary>
    public bool OneNoiseWaveAtATime { get; set; } = true;
    /// <summary>Show translucent squares where the noise would reach from the can you are next to or pointing at (GI-013).</summary>
    public bool ShowNoiseDebug { get; set; } = false;
    /// <summary>Added to a can's item chance per average Binning level (0.30.0: 0.25%; D-061: the roll and the level text both read it).</summary>
    public float PerLevelFillBonus { get; set; } = 0.0025f; // 0.30.0 rebalance: +0.25% item chance per level (was 0.5%)
    public int LevelDefaultsVersion { get; set; } = 3;

    // ---- rarity (D-009) ----
    /// <summary>Each can tier multiplies the non-common chances by an extra 25% of base.</summary>
    public float TierRarityBonus { get; set; } = 0.25f;
    public float PerLevelRarityBonus { get; set; } = 0.015f; // GI-050: +1.5% per level
    public int MegaMinLevel { get; set; } = 6; // GI-035: epic finds
    /// <summary>GI-035: rare finds start at this level.</summary>
    public int RareMinLevel { get; set; } = 3;
    public int DoubleMegaMinLevel { get; set; } = 7;

    // ---- experience (D-003 notes) ----
    public int ExperienceFromRecycling { get; set; } = 2;

    // ---- detection (D-004, D-009, D-011) ----
    public int BaseNoiseRadius { get; set; } = 6;
    public int NoisePerTier { get; set; } = 1;
    /// <summary>Share of the noise radius Subtle / Sneaky remove; the result is rounded down to whole tiles (D-015).</summary>
    public float SubtleNoiseReductionPercent { get; set; } = 0.25f;
    public float SneakyNoiseReductionPercent { get; set; } = 0.50f;
    public int MinNoiseRadius { get; set; } = 3;

    /// <summary>GI-074: the smallest noise wave with Subtle or Sneaky.</summary>
    public int MinNoiseRadiusQuiet { get; set; } = 2;
    /// <summary>Config version marker, so the smallest wave's new default replaces the old one once.</summary>
    public int NoiseDefaultsVersion { get; set; } = 2;
    public bool LineOfSight { get; set; } = true;
    /// <summary>How many solid tiles in a row it takes to block sound (1 = fences and posts block too).</summary>
    public int WallThickness { get; set; } = 2;
    public bool ShowSoundRing { get; set; } = true;

    // ---- noise wave visuals (GI-006) ----
    /// <summary>How fast the dust puffs leave the can, in tiles per second (GI-074: epic finds play 10% quicker, legendary 25%).</summary>
    public float NoiseWaveSpeed { get; set; } = 14f;
    /// <summary>How long each puff lingers once it stops, in seconds (0-3).</summary>
    public float NoiseWaveDuration { get; set; } = 1.0f;
    public float DustPuffAlpha { get; set; } = 0.6f;
    /// <summary>The wave rustles plants as it passes: grass, crops and weeds over the whole radius; trees and bushes over a share that grows with the best find (D-058).</summary>
    public bool NoiseWaveShakesPlants { get; set; } = true;
    /// <summary>XP per prestige level (11-20), on top of the 15,000 for level 10. Walk of Life's default is 5,000.</summary>
    public int ExperiencePerPrestigeLevel { get; set; } = 5000;

    // ---- professions (D-004) ----
    public float ScrapperBonus { get; set; } = 0.25f;
    public float DropShipperBonus { get; set; } = 0.50f;
    public int ModuleBarCost { get; set; } = 8;

    // ---- prestige (D-001, D-002, D-008) ----
    /// <summary>Auto = only when Walk of Life (DaLion.Professions) is installed; Always; Never.</summary>
    public string PrestigeMode { get; set; } = "Auto";
    /// <summary>Lowest Binning level needed to search a can, by base tier: Basic, Copper, Iron, Gold, Iridium, Radioactive, Prismatic (GI-004).</summary>
    public int[] TierLevelRequirements { get; set; } = { 0, 1, 3, 6, 7, 8, 9 }; // GI-035

    // ---- ceremony requirements (D-022) ----
    public int CeremonyRareFinds { get; set; } = 5;
    public int CeremonyQuietSearches { get; set; } = 20;
    public int CeremonyTrashPiles { get; set; } = 10;
    /// <summary>Town maps where an uncaught search between 8am and 6pm counts toward the ceremony.</summary>
    public string[] CeremonyTownLocations { get; set; } = { "Town", "Custom_Ridgeside_RidgesideVillage", "EastScarp_Village", "Custom_SBV_SunberryVillage" };

    // ---- garbage day (D-003) ----
    public bool GarbageDay { get; set; } = true;
    /// <summary>GI-037: garbage day is the same everywhere: this day of the week (1 Monday ... 7 Sunday) at this hour (6-24).</summary>
    public int GarbageDayOfWeek { get; set; } = 1;
    public int GarbageDayHour { get; set; } = 8;
    /// <summary>GI-037: radius of the little wave each can makes as the truck empties it (no one investigates these).</summary>
    public int GarbageDayWaveRadius { get; set; } = 2;
    /// <summary>I-017: at 6pm the evening before its region's garbage day, each can holding 3+ items has this chance to put one trash item into its pile.</summary>
    public float TrashNightChance { get; set; } = 0.5f;
    /// <summary>GI-046 (2026-12-15): chance per time block during a storm that an outdoor can's top item is knocked into its trash pile.</summary>
    public double StormKnockChance { get; set; } = 0.03;
    /// <summary>GI-074: seconds between pulling items out of cans; a click in the second half of the wait pulls when it ends.</summary>
    public float PullCooldownSeconds { get; set; } = 0.4f;
    public bool WeeklyTierBonus { get; set; } = true;
    /// <summary>GI-076: percent of a region's cans that get +1 tier each week (rounded up, at least one).</summary>
    public float WeeklyBonusOnePercent { get; set; } = 8f;
    /// <summary>GI-076: percent of a region's cans that get +2 tiers each week (nearest whole, may be none).</summary>
    public float WeeklyBonusTwoPercent { get; set; } = 4f;
    /// <summary>GI-076: one can per region that was looted in the last week gets +3 tiers.</summary>
    public bool WeeklyBonusTopCan { get; set; } = true;

    // ---- integrations ----
    /// <summary>What can-preview mods (UI Info Suite 2 Alt and others) may see: All items, TopItem only, or Hidden (GI-007).</summary>
    /// <remarks>Status (default, D-021): a small tooltip that only says whether the can was searched. Renamed from CanPreview in 0.4.0 so the new default applies.</remarks>
    // GI-074: CanPreviewMode is gone; the mod's own tooltip replaces it
    public bool JimothyIntegration { get; set; } = true;
    public bool AddNewCans { get; set; } = true;

    // 0.6.0
    /// <summary>Whether everyone who catches you loses friendship (vanilla), or only the one who speaks up.</summary>
    public bool AllWitnessesLoseFriendship { get; set; } = true;
    /// <summary>Show a small corner notice when only an animal notices you.</summary>
    public bool CritterNotices { get; set; } = true;
    /// <summary>NPC names to always treat as creatures (never catch you).</summary>
    public List<string> CritterNpcNames { get; set; } = new();
    /// <summary>NPC names to always treat as people, for characters with no friendship entry.</summary>
    public List<string> PersonNpcNames { get; set; } = new();
    /// <summary>Whether the noise wave shakes seeds, fruit and berries loose like a player's shake does.</summary>
    public bool NoiseWaveDropsItems { get; set; } = true;
    /// <summary>Being caught by a person resets the ceremony's quiet-search count.</summary>
    public bool QuietSearchesAreAStreak { get; set; } = true;
    /// <summary>BR-080: tiles past normal reach, by picker tier (basic to Prismatic). Replaces PickerExtraReach.</summary>
    public int[] PickerReach { get; set; } = { 1, 1, 1, 2, 2, 2, 3 }; // GI-054
    /// <summary>BR-080: how much louder (tiles) searching is with the picker, by tier. Replaces PickerNoiseReduction.</summary>
    public int[] PickerNoiseAdded { get; set; } = { 2, 2, 1, 1, 1, 0, 0 }; // GI-054
    /// <summary>GI-036: Clint's price for the Garbage Gilder.</summary>
    public int ScraperPrice { get; set; } = 1000;
    /// <summary>Show the lid-pop and noise wave on cans in view when the garbage truck empties them.</summary>
    public bool GarbageDayEffects { get; set; } = true;

    // 0.7.0
    /// <summary>Re-skin every garbage can with this mod's art, including other mods' cans that don't use the standard town can tiles.</summary>
    public bool ReskinAllCans { get; set; } = false;
    /// <summary>Locations whose cans (other than this mod's own placements) use the wooden style.</summary>
    public List<string> WoodStyleLocations { get; set; } = new() { "Woods", "Backwoods", "BugLand", "WitchSwamp", "IslandSouthEastCave" };
    public bool TrashPiles { get; set; } = true;
    public int MaxPilesPerLocation { get; set; } = 4;
    /// <summary>GI-031: people within this many tiles who can see you clean up a pile smile and gain PileFriendship (once a day each).</summary>
    public int PileWitnessRange { get; set; } = 8;
    public int PileFriendship { get; set; } = 25;
    /// <summary>GI-033: personal trash cans placed on the farm fill at this fraction of the normal chance.</summary>
    public double PersonalCanFarmFillFactor { get; set; } = 0.5;
    /// <summary>Binning level needed before the Railroad dumpster opens (GI-072: none by default).</summary>
    public int CaveMinLevel { get; set; } = 0;
    /// <summary>GI-072: hearts with Linus before he comes to the door... </summary>
    public int CaveMinLinusHearts { get; set; } = 2;
    /// <summary>...or this scene seen instead (Linus caught at George's trash can, his 0-heart event). Empty for hearts only.</summary>
    public string CaveRequiredEvent { get; set; } = "502969";
    /// <summary>GI-072: trash cans searched before Linus comes to the door.</summary>
    public int CaveMinSearches { get; set; } = 20;
    /// <summary>GI-072: things found in trash cans (trash counts) before Linus comes to the door.</summary>
    public int CaveMinFinds { get; set; } = 10;
    /// <summary>GI-072: config version marker, so the GI-072 defaults replace the GI-059 ones once.</summary>
    public int StoryDefaultsVersion { get; set; } = 3;
    /// <summary>A recycling result at or under this percentage counts as rare (Recycling Master doubles its chance).</summary>
    public float RareRecyclingPercent { get; set; } = 5f;

    // 0.8.0
    /// <summary>Birds, squirrels, rabbits and the like bolt away from the noise wave.</summary>
    public bool NoiseWaveScattersCritters { get; set; } = true;
    /// <summary>D-027: people a little beyond earshot come over to see what the noise was.</summary>
    public bool VillagersInvestigate { get; set; } = true;
    /// <summary>GI-030: the chance each person in the ring comes over; Sneaky searchers use SneakyInvestigateChance instead.</summary>
    public float InvestigateChance { get; set; } = 1f;
    /// <summary>GI-030: Sneaky multiplies the chance by this (half as likely).</summary>
    public float SneakyInvestigateMultiplier { get; set; } = 0.5f;
    // 0.24.0 GI-026: who speaks when several people catch you (lowest score speaks; all zero = friendship only)
    public int SpeakerRudeModifier { get; set; } = -250;
    public int SpeakerPoliteModifier { get; set; } = 250;
    public int SpeakerOutgoingModifier { get; set; } = -250;
    public int SpeakerShyModifier { get; set; } = 250;
    public int SpeakerTeenBonus { get; set; } = 250;
    public int SpeakerChildBonus { get; set; } = 500;
    /// <summary>Written into Linus's Data/Characters CustomFields; other mods can set the same field on their people.</summary>
    public int LinusSpeakerBonus { get; set; } = 5000;
    // 0.24.0 GI-056: Composter faux edibility for tiers (the item must already be compostable) and extra artisan output
    public int ComposterArtisanEdibility { get; set; } = 6;
    public int ComposterCookingEdibility { get; set; } = 12;
    public int ComposterArtisanExtra { get; set; } = 1;
    // 0.24.0 GI-057: XP formulas (empty: base + ceil(tier/2); item: base x 2^rarity x (tier+1); ransack: nothing, base x 2^rarity)
    public int XpEmptyBase { get; set; } = 1;
    public float XpItemBase { get; set; } = 2.5f; // 0.30.0 rebalance: 2.5 (was 2) keeps level 10 at about 100 days of a 20-can route
    /// <summary>Marks config files that have had the 0.30.0 XP default (item base 2 to 2.5) moved over once.</summary>
    public int XpDefaultsVersion { get; set; } = 1;
    public int XpRansackNothing { get; set; } = 2;
    public int XpRansackBase { get; set; } = 4;
    /// <summary>None, WalkOfLife (x1.5 once level 10 was reached), MasteryExtended (x2 at 10+), Both (x2.5 at 10+), or Automatic.</summary>
    public string Level10XpModifier { get; set; } = "Automatic";
    /// <summary>GI-063: crafted trash cans allowed on one map (1-10).</summary>
    public int MaxCraftedCansPerMap { get; set; } = 1;
    /// <summary>GI-071: tell everyone when the trash goes out the night before garbage day.</summary>
    public bool TrashNightMessage { get; set; } = true;
    /// <summary>GI-064: milliseconds per tick spent measuring the next time block's nearby-fish tables in the background.</summary>
    public double FishBudgetMs { get; set; } = 1.0;
    /// <summary>GI-066: cans holding an Uncommon or better item sparkle.</summary>
    public bool CanSparkles { get; set; } = true;
    /// <summary>BR-076 (temporary): milliseconds between one can and the next as the garbage truck empties them.</summary>
    public int GarbageTruckCanDelayMs { get; set; } = 260;
    /// <summary>GI-028: opens this mod's Generic Mod Config Menu page.</summary>
    public StardewModdingAPI.Utilities.KeybindList OpenConfigKey { get; set; } = StardewModdingAPI.Utilities.KeybindList.Parse("LeftControl + B");
    /// <summary>Hold this while swinging the Module Remover to wind up and knock every module off at once.</summary>
    public StardewModdingAPI.Utilities.KeybindList RemoveAllModifier { get; set; } = StardewModdingAPI.Utilities.KeybindList.Parse("LeftShift");
    /// <summary>How long the remove-all wind-up shakes before the swing, in milliseconds.</summary>
    public int RemoveAllWindupMs { get; set; } = 700;
    /// <summary>BR-224: the statistics wall's text colour: Brown, Cream, White or Black.</summary>
    public string StatsTextColor { get; set; } = "Black";
    /// <summary>Set once the 0.24.0 move from Brown to Black has run, so choosing Brown again sticks.</summary>
    public bool StatsTextColorChosen { get; set; }
    /// <summary>GI-053: people's temperaments (from their traits and the time of day) decide whether they come, how fast and how long they look.</summary>
    public bool InvestigatorTemperaments { get; set; } = true;
    public float InvestigateBaseChance { get; set; } = 0.6f;
    public float InvestigateCuriosityStep { get; set; } = 0.06f;
    /// <summary>GI-055: switches your trash picker's effects off and back on.</summary>
    public StardewModdingAPI.Utilities.KeybindList PickerToggleKey { get; set; } = StardewModdingAPI.Utilities.KeybindList.Parse("LeftAlt + P");
    /// <summary>GI-039 (testing): opens the statistics wall from anywhere.</summary>
    public StardewModdingAPI.Utilities.KeybindList StatsMenuKey { get; set; } = StardewModdingAPI.Utilities.KeybindList.Parse("LeftAlt + B");
    /// <summary>BR-077: corner messages when a can is upgraded or downgraded.</summary>
    public bool UpgradeNotifications { get; set; } = true;
    /// <summary>BR-067: Iridium modules cost this many bars (Bin Master halves it).</summary>
    public int IridiumModuleBarCost { get; set; } = 6;
    /// <summary>D-057: the investigation range is the final noise radius times this, kept between the min and max. Subtle and Sneaky have their own.</summary>
    public float InvestigateRangeMultiplier { get; set; } = 1.5f;
    public int InvestigateRangeMin { get; set; } = 6;
    public int InvestigateRangeMax { get; set; } = 14;
    public float SubtleInvestigateRangeMultiplier { get; set; } = 1.4f;
    public int SubtleInvestigateRangeMin { get; set; } = 6;
    public int SubtleInvestigateRangeMax { get; set; } = 13;
    public float SneakyInvestigateRangeMultiplier { get; set; } = 1.3f;
    public int SneakyInvestigateRangeMin { get; set; } = 5;
    public int SneakyInvestigateRangeMax { get; set; } = 12;
    /// <summary>How close to the can (in tiles) you have to be to be caught when an investigating villager comes into earshot.</summary>
    public int InvestigateCatchDistance { get; set; } = 1;
    /// <summary>D-026 picker challenges, Copper to Prismatic.</summary>
    public bool PickerChallenges { get; set; } = true;
    public int PickerCansOfPreviousTier { get; set; } = 10;
    public int[] PickerItemsFound { get; set; } = { 30, 80, 150, 250, 400, 600 };
    public int[] PickerRareFound { get; set; } = { 0, 0, 5, 15, 25, 50 };
    /// <summary>Bars (or shards for Prismatic) per picker upgrade, Copper to Prismatic.</summary>
    public int[] PickerBars { get; set; } = { 5, 5, 5, 5, 3, 2 };
    /// <summary>After a normal search the lid ends up leaning against the can until it goes back on.</summary>
    public bool LidLeansAgainstCan { get; set; } = true;
    /// <summary>Days after the doorstep scene before Linus writes, if the dumpster is still unvisited.</summary>
    public int ReminderLetterDays { get; set; } = 7;

    // 0.10.0 / 0.25.0 (GI-067): ransacking (Little Thief); called pillaging before 0.25.0, your settings carry over
    public bool Ransacking { get; set; } = true;
    /// <summary>Little Thief sees sparkles on containers that can be gone through.</summary>
    public bool ShowRansackTargets { get; set; } = true;
    /// <summary>GI-067: Master Thief's find chance multiplier.</summary>
    public double MasterThiefFindMultiplier { get; set; } = 1.15;
    /// <summary>GI-067: Master Thief's multiplier on the Uncommon-and-up chances.</summary>
    public double MasterThiefRarityMultiplier { get; set; } = 1.2;
    /// <summary>Friendship points lost with a witness when caught ransacking at Medium or High severity (a heart is 250).</summary>
    public int RansackFriendshipPenalty { get; set; } = 100;
    /// <summary>D-053: gold taken when caught at Medium / High severity (never more than you have).</summary>
    public int RansackFineMedium { get; set; } = 100;
    public int RansackFineHigh { get; set; } = 250;
    /// <summary>D-053: health lost when caught at High severity.</summary>
    public int RansackDamageHigh { get; set; } = 50;
    /// <summary>Tiles added to the noise radius when ransacking.</summary>
    public int RansackExtraNoise { get; set; } = 0;
    /// <summary>GI-067: days before a ransacked container can be gone through again.</summary>
    public int RansackRestoreDays { get; set; } = 2;
    /// <summary>GI-067: per region and time block, ransacking stops once the find chances tried add up to this (Medium severity counts twice, High three times)...</summary>
    public double RansackRegionChanceCap { get; set; } = 10;
    /// <summary>GI-067 follow-ups: config version marker, so new limit defaults replace the old ones once.</summary>
    public int RansackDefaultsVersion { get; set; } = 3;
    /// <summary>...or once this many things have been found (counted the same way).</summary>
    public int RansackRegionItemCap { get; set; } = 10;
    /// <summary>GI-067 follow-up: what Master Thief adds to both limits.</summary>
    public int MasterThiefCapBonus { get; set; } = 3;
    /// <summary>A closed can holding a rare or better item rattles its lid when you come within its noise range; harder the rarer the item.</summary>
    public bool LidRattle { get; set; } = true;

    // 0.12.0: the trash outfit
    /// <summary>Standing still in a garbage hat, Trash Can Shirt, Pants and Boots turns you into a trash can until you move.</summary>
    public bool BecomeTrash { get; set; } = true;

    // 0.13.0
    /// <summary>Bin Master (was Overhauler) used to halve Clint's trash can upgrades too. Its new description doesn't mention them, so this is off.</summary>
    public bool BinMasterHalvesClintUpgrades { get; set; } = false;

    // GI-024: trash clothing
    /// <summary>"WhenInstalled" (default), "Always" or "Never": the extra bonuses that mirror SkillfulClothes (defense, immunity, luck, Binning level, rattle range).</summary>
    public string SkillfulClothesBonuses { get; set; } = "WhenInstalled";
    /// <summary>GI-074 Transformer: seconds after the first search before you become a can, less per further search, and how long a can lasts without a search.</summary>
    public double TransformerSeconds { get; set; } = 2;
    public double TransformerSearchCutSeconds { get; set; } = 0.75;
    public double TransformerMaxSeconds { get; set; } = 30;
    /// <summary>Binning XP bonus from the pants, in percent, Default to Prismatic (D-029).</summary>
    public int[] TrashPantsXpPercent { get; set; } = { 6, 10, 14, 18, 22, 26, 30 };
    /// <summary>Speed after a search from the boots, Default to Prismatic (D-029: even tiers raise the speed).</summary>
    public float[] TrashBootsRushSpeed { get; set; } = { 1f, 1f, 1.5f, 1.5f, 2f, 2f, 2.5f };
    /// <summary>How long the boots' speed lasts, in seconds, Default to Prismatic (D-029: odd tiers raise the time).</summary>
    public float[] TrashBootsRushSeconds { get; set; } = { 1f, 1.5f, 1.5f, 2f, 2f, 2.5f, 2.5f };

    /// <summary>Replace lists still holding an older build's defaults. Returns true if anything changed.</summary>
    public bool MigrateDefaults()
    {
        bool changed = false;
        if (this.TrashPantsXpPercent != null && string.Join(",", this.TrashPantsXpPercent) == "4,8,12,16,20,24,24")
        {
            this.TrashPantsXpPercent = new ModConfig().TrashPantsXpPercent;
            changed = true;
        }
        if (this.TrashBootsRushSpeed != null && string.Join(",", this.TrashBootsRushSpeed.Select(p => p.ToString(System.Globalization.CultureInfo.InvariantCulture))) == "1,1.5,2,2.5,3,3,3")
        {
            this.TrashBootsRushSpeed = new ModConfig().TrashBootsRushSpeed;
            changed = true;
        }
        if (this.ScraperPrice == 250)
        {
            this.ScraperPrice = 1000; // GI-036
            changed = true;
        }
        if (this.TierLevelRequirements != null && string.Join(",", this.TierLevelRequirements) == "0,2,4,6,7,8,9")
        {
            this.TierLevelRequirements = new ModConfig().TierLevelRequirements; // GI-035
            changed = true;
        }
        if (this.MegaMinLevel == 4)
        {
            this.MegaMinLevel = 6; // GI-035: epic finds at 6
            changed = true;
        }
        return changed;
    }
    /// <summary>Chance an epic find in a metal can comes with a base clothing piece you haven't had from a can yet.</summary>
    public double TrashClothingEpicChance { get; set; } = 0.25;
    public int TrashClothingShopPrice { get; set; } = 3000;

    /// <summary>BR-185: what a Jimothy makes and brings home goes into trash piles; off, it is left on the floor.</summary>
    public bool JimothyMakesPiles { get; set; } = true;
    /// <summary>BR-184: how many items a trash pile holds.</summary>
    public int PileCapacity { get; set; } = 3; // D-036 point 3
    /// <summary>GI-052: how much trash people throw out: Low, Normal or High. The host's setting counts in multiplayer.</summary>
    public string TrashCreationRate { get; set; } = "Normal";
}
