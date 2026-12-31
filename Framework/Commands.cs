using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>Console commands for testing (type "help br" in the SMAPI console).</summary>
internal sealed class Commands
{
    private readonly IMonitor Monitor;

    public Commands(IModHelper helper, IMonitor monitor)
    {
        this.Monitor = monitor;
        const string doc =
            "Binning Revamped test commands.\n" +
            "  br status               - level, XP, prestige state, professions\n" +
            "  br rolls                 - the current item chance and rarity chances per tier (GI-052)\n" +
            "  br shoes [quest]         - put Questable Tractor's shoes in their can; quest = set its loader quest to the shoes step\n" +
            "  br cans [all|left|custom] - cans in this location (or everywhere): tier, items, pressure; left = cans not placed; custom = cans keeping another mod's art\n" +
            "  br fill [count] [rarity] - force-add items to every can here (rarity 0 common .. 4 legendary)\n" +
            "  br can [tier <tier>] [clear] [fill <count> [rarity]] [snow [off]] - change the nearest can (snow shows on winter maps)\n" +
            "  br reset [profs|level|stats|all] - wipe professions, level and XP, ceremony counters, or everything\n" +
            "  br block                - start a new time block now\n" +
            "  br garbageday [region]  - run garbage day (default: this location's region)\n" +
            "  br xp <amount>          - add Binning XP\n" +
            "  br level <n>            - set XP to the start of level n\n" +
            "  br prof <key|all> [remove] - add/remove a profession (removing one also removes what depends on it)\n" +
            "  br ceremony [force|undo] - run the ceremony (force skips its requirements) or undo it\n" +
            "  br progress <rare|quiet|piles> <n> - set a ceremony counter\n" +
            "  br modules              - give one of each upgrade module\n" +
            "  br scraper              - give a Dirty Scraper\n" +
            "  br piles [count|clear]  - spawn trash piles in this location (land, shore and water), or remove them\n" +
            "  br cave                 - go to the dumpster cave\n" +
            "  br junimos [reset|set n] - where the cave Junimos are (reset: hear today's tips again; set 1-3: today's routines)\n" +
            "  br outfit [tier]        - give the four trash clothing pieces at a tier (default: base)\n" +
            "  br ransack [reset]      - list ransack containers on this map and the region's tally; reset makes them all available again\n" +
            "  br plan                 - the nearest can's loot and trash slots (own groups, pool, fish) and loot region\n" +
            "  br bonus [reroll]       - this week's tier bonuses by region; reroll hands out new ones\n" +
            "  br loot                 - items in loot.json this game doesn't have (left out of their groups)\n" +
            "  br fish                 - the nearby-fish tables measured so far today\n" +
            "  br story reset|1|2|cave - reset: no story; 1: doorstep scene seen and quest given; 2: dumpster open and cave scene seen; cave: replay the cave scene\n" +
            "  br stat [items|rare|piles|cans <n> [tier]] - show or set the lifetime counters the picker bench checks\n" +
            "  br event list | <id> [on|off|auto] - show festival garbage events, or force one on or off\n" +
            "  br picker [tier|none]   - set your trash picker (a power) to basic, copper ... prismatic, or none\n" +
            "  br ring [radius]        - draw a sound ring at your position";
        helper.ConsoleCommands.Add("br", doc, this.Handle);
    }

    private void Handle(string command, string[] args)
    {
        if (!Context.IsWorldReady)
        {
            this.Monitor.Log("Load a save first.", LogLevel.Info);
            return;
        }
        Farmer player = Game1.player;
        BinManager bins = ModEntry.Bins;
        SkillManager skill = ModEntry.Skill;
        GameLocation here = Game1.currentLocation;
        string sub = args.Length > 0 ? args[0].ToLowerInvariant() : "status";
        switch (sub)
        {
            case "status":
                this.Monitor.Log($"Level {skill.GetLevel(player)} (base {skill.GetBaseLevel(player)} with {skill.GetBaseExperience(player)} XP, prestige bank {skill.GetPrestigeExperience(player)} XP), tier-gate level {skill.GetLevelForTiers(player)}. Prestige available: {skill.PrestigeAvailable}, prestiged: {skill.HasPrestiged(player)}.\n" +
                    $"Professions: {string.Join(", ", skill.ProfessionKeys.Select(k => (skill.Has(player, k) ? "[x] " : "[ ] ") + k))}\n" +
                    $"Ceremony: {skill.DescribeProgress(player)} Met: {skill.MeetsCeremonyRequirements(player)}.\n" +
                    $"Known cans: {bins.Known.Count}. Time {Game1.timeOfDay}, block length {ModEntry.Config.TimeBlockHours}h, day-of-week index {Game1.dayOfMonth % 7}.", LogLevel.Info);
                break;

            case "cans" when args.Length > 1 && args[1] == "left":
                this.Monitor.Log(MapEditor.LeftOut.Count == 0 ? "No cans were left out this session." : $"Left out ({MapEditor.LeftOut.Count}): {string.Join("; ", MapEditor.LeftOut.OrderBy(p => p))}", LogLevel.Info);
                this.Monitor.Log(MapEditor.Replaced.Count == 0 ? "No can replaced another mod's decoration this session." : $"Replaced a decoration ({MapEditor.Replaced.Count}): {string.Join("; ", MapEditor.Replaced.OrderBy(p => p))}", LogLevel.Info);
                break;

            case "rolls":
            {
                // GI-052: what the rolls look like right now
                RollContext context = RollContext.Now();
                this.Monitor.Log($"Trash creation rate {ModEntry.Config.TrashCreationRate}: base item chance {context.BaseItemChance:P1} ({context.DaysSinceGarbageDay} days since garbage day, average Binning level {context.AverageLevel:0.#}); empty can {context.ItemChance(0, ModEntry.Config.MaxItemsPerBin):P1}, full can {context.ItemChance(ModEntry.Config.MaxItemsPerBin, ModEntry.Config.MaxItemsPerBin):P1}.", LogLevel.Info);
                this.Monitor.Log($"Better-item boost x{context.Boost:0.###}, luck x{context.Luck:0.###}, access rare/epic/legendary {context.Access[0]:P0}/{context.Access[1]:P0}/{context.Access[2]:P0}.", LogLevel.Info);
                foreach (Tier tier in Enum.GetValues<Tier>())
                    this.Monitor.Log("  " + context.Describe(tier), LogLevel.Info);
                break;
            }

            case "shoes":
            {
                // BR-102: Questable Tractor's shoes, for testing
                if (args.Length > 1 && args[1] == "quest")
                {
                    if (!Context.IsMainPlayer)
                    {
                        this.Monitor.Log("Only the main player has Questable Tractor's quests.", LogLevel.Warn);
                        break;
                    }
                    Game1.player.modData[EventGarbage.LoaderStatusKey] = "SnagAlexsOldShoes";
                    this.Monitor.Log("Questable Tractor's loader quest is set to 'SnagAlexsOldShoes' (the shoes are in the trash). Sleep once so it rebuilds the quest and adds the shoes to the can's table.", LogLevel.Info);
                    break;
                }
                string canId = ModEntry.Events.ShoeCan();
                BinState shoeState = bins.GetState(canId);
                if (!shoeState.Items.Any(p => p.QuestEntry == EventGarbage.ShoeEntry))
                    shoeState.Items.Add(new StoredItem { ItemId = EventGarbage.ShoeItem, Stack = 1, Rarity = 1, QuestEntry = EventGarbage.ShoeEntry });
                BinManager.SortStack(shoeState);
                shoeState.LootedThisBlock = false;
                bins.Changed(canId);
                this.Monitor.Log($"Alex's old shoes are on top in can '{canId}'. Only someone on the loader quest at 'SnagAlexsOldShoes' or later can take them.", LogLevel.Info);
                break;
            }

            case "cans" when args.Length > 1 && args[1] == "custom":
            {
                // BR-207: the cans drawn another mod's way, which keep their art (D-034)
                var custom = bins.Known.Values.Where(p => p.CustomArt).OrderBy(p => p.Location).ToList();
                this.Monitor.Log(custom.Count == 0 ? "No cans with another mod's art are on the loaded maps." : $"Cans with their own art ({custom.Count}): " + string.Join("; ", custom.Select(p => $"{p.Location} ({p.X},{p.Y}) {p.Id}")), LogLevel.Info);
                break;
            }

            case "cans":
                bool all = args.Length > 1 && args[1] == "all";
                foreach (BinInfo info in bins.Known.Values.Where(p => all || p.Location == here.NameOrUniqueName).OrderBy(p => p.Location).ThenBy(p => p.Id))
                {
                    BinState state = bins.GetState(info.Id);
                    this.Monitor.Log($"{info.Location} ({info.X},{info.Y}) {info.Id} [{info.Source}] base {bins.BaseTier(info)}, effective {bins.EffectiveTier(info)}, region {info.Region}, themes {string.Join("/", info.Themes)}, " +
                        $"pressure {state.Pressure:0.00}, added today {state.AddedToday}, searched {state.LootedThisBlock}, overflow {state.Overflow}, items: {(state.Items.Count == 0 ? "-" : string.Join(", ", state.Items.Select(p => $"{p.ItemId}x{p.Stack}(r{p.Rarity})")))}", LogLevel.Info);
                }
                break;

            case "fill":
            {
                int count = args.Length > 1 && int.TryParse(args[1], out int n) ? n : 1;
                int? rarity = args.Length > 2 && int.TryParse(args[2], out int r0) ? r0 : null;
                int added = 0;
                foreach (BinInfo info in bins.Known.Values.Where(p => p.Location == here.NameOrUniqueName))
                {
                    for (int i = 0; i < count; i++)
                        added += bins.TryFill(info, bins.GetState(info.Id), Game1.timeOfDay, force: true, forceRarity: rarity) ? 1 : 0;
                }
                this.Monitor.Log($"Added {added} items{(rarity.HasValue ? $" at rarity {rarity} (0 common - 4 legendary; falls back to a lower one if a can has nothing that rare)" : "")}.", LogLevel.Info);
                break;
            }

            case "can":
            case "tier":
            {
                // br can [tier <tier>] [fill <count> [rarity]] [clear]   (br tier <tier> still works)
                BinInfo nearest = bins.Known.Values.Where(p => p.Location == here.NameOrUniqueName)
                    .OrderBy(p => Math.Abs(p.X - player.TilePoint.X) + Math.Abs(p.Y - player.TilePoint.Y)).FirstOrDefault();
                if (nearest == null)
                {
                    this.Monitor.Log("No cans here.", LogLevel.Info);
                    break;
                }
                BinState nearestState = bins.GetState(nearest.Id);
                List<string> rest = args.Skip(1).ToList();
                if (sub == "tier")
                    rest.Insert(0, "tier");
                for (int i = 0; i < rest.Count; i++)
                {
                    switch (rest[i].ToLowerInvariant())
                    {
                        case "tier" when i + 1 < rest.Count:
                            nearestState.UpgradedTier = (int)TierExtensions.Parse(rest[++i]);
                            break;
                        case "clear":
                            nearestState.Items.Clear();
                            break;
                        case "snow": // GI-078: put snow on the can (or take it off with "snow off")
                            bool off = i + 1 < rest.Count && rest[i + 1].Equals("off", StringComparison.OrdinalIgnoreCase);
                            if (off) i++;
                            nearestState.Snow = !off;
                            break;
                        case "fill":
                            int amount = i + 1 < rest.Count && int.TryParse(rest[i + 1], out int a0) ? a0 : 1;
                            if (i + 1 < rest.Count && int.TryParse(rest[i + 1], out _)) i++;
                            int? rarity = i + 1 < rest.Count && int.TryParse(rest[i + 1], out int r1) ? r1 : null;
                            if (rarity.HasValue) i++;
                            for (int k = 0; k < amount; k++)
                                bins.TryFill(nearest, nearestState, Game1.timeOfDay, force: true, forceRarity: rarity);
                            break;
                    }
                }
                nearestState.LootedThisBlock = false;
                bins.Changed(nearest.Id);
                ModEntry.Maps.RefreshVisuals(here);
                this.Monitor.Log($"{nearest.Id}: base {bins.BaseTier(nearest)}, effective {bins.EffectiveTier(nearest)}, snow {nearestState.Snow}, items: {(nearestState.Items.Count == 0 ? "-" : string.Join(", ", nearestState.Items.Select(p => $"{p.ItemId}x{p.Stack}(r{p.Rarity})")))}", LogLevel.Info);
                break;
            }

            case "reset":
            {
                string what = args.Length > 1 ? args[1].ToLowerInvariant() : "all";
                if (what is not ("profs" or "level" or "stats" or "all"))
                {
                    this.Monitor.Log("Usage: br reset [profs|level|stats|all]", LogLevel.Info);
                    break;
                }
                skill.Reset(player, what);
                this.Monitor.Log($"Reset {what}. Level {skill.GetLevel(player)}, professions: {string.Join(", ", skill.ProfessionKeys.Where(k => skill.Has(player, k)).DefaultIfEmpty("none"))}.", LogLevel.Info);
                break;
            }

            case "block":
                bins.StartBlock(dayStart: false);
                bins.CloseAllLids(); // GI-034: lids back on, so it's clear the cans can be searched again
                this.Monitor.Log("Started a new time block.", LogLevel.Info);
                break;

            case "garbageday":
                string region = args.Length > 1 ? args[1] : bins.GetRegion(here.NameOrUniqueName);
                bins.RunGarbageDay(region);
                this.Monitor.Log($"Ran garbage day for {region}.", LogLevel.Info);
                break;

            case "xp" when args.Length > 1 && int.TryParse(args[1], out int xp):
                skill.AddExperience(player, xp);
                this.Monitor.Log($"Now level {skill.GetLevel(player)} ({skill.GetExperience(player)} XP).", LogLevel.Info);
                break;

            case "level" when args.Length > 1 && int.TryParse(args[1], out int level):
                level = Math.Clamp(level, 0, 20);
                int per = Math.Max(1, ModEntry.Config.ExperiencePerPrestigeLevel);
                int target = level <= 0 ? 0 : level <= 10 ? SkillManager.BaseCurve[level - 1] : SkillManager.MaxBaseExperience + (level - 10) * per;
                skill.AddExperience(player, target - skill.GetExperience(player));
                this.Monitor.Log($"Now level {skill.GetLevel(player)} ({skill.GetExperience(player)} XP). Level-up screens for 1-10 appear when you sleep; 11-20 need the ceremony first.", LogLevel.Info);
                break;

            case "prof" when args.Length > 1:
            {
                bool remove = args.Length > 2 && args[2] == "remove";
                if (args[1].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    if (remove)
                        skill.Reset(player, "profs");
                    else
                    {
                        foreach (string each in skill.ProfessionKeys)
                            player.professions.Add(skill.GetProfessionId(each));
                        skill.CheckProfessionsChanged();
                    }
                    this.Monitor.Log(remove ? "All Binning professions removed." : "All 12 Binning professions added.", LogLevel.Info);
                    break;
                }
                string key = skill.ProfessionKeys.FirstOrDefault(k => k.Equals(args[1], StringComparison.OrdinalIgnoreCase));
                if (key == null)
                {
                    this.Monitor.Log($"Unknown profession. Keys: all, {string.Join(", ", skill.ProfessionKeys)}", LogLevel.Info);
                    break;
                }
                if (remove)
                    skill.RemoveProfession(player, key); // also removes what depends on it
                else
                {
                    player.professions.Add(skill.GetProfessionId(key));
                    skill.CheckProfessionsChanged();
                }
                this.Monitor.Log($"{key}: {(skill.Has(player, key) ? "added" : "removed")}. Now: {string.Join(", ", skill.ProfessionKeys.Where(k => skill.Has(player, k)).DefaultIfEmpty("none"))}.", LogLevel.Info);
                break;
            }

            case "ceremony":
                if (args.Length > 1 && args[1] == "undo")
                {
                    skill.UndoCeremony(player);
                    this.Monitor.Log("Prestige flag and prestige professions removed (XP not restored).", LogLevel.Info);
                }
                else
                    this.Monitor.Log(skill.PerformCeremony(player, force: args.Length > 1 && args[1] == "force") ? "Ceremony performed." : $"Not eligible: needs prestige available ({skill.PrestigeAvailable}), level 10+ ({skill.GetLevel(player)}), a level-10 profession ({skill.HasLevelTenProfession(player)}), not already prestiged ({skill.HasPrestiged(player)}) and the requirements met ({skill.MeetsCeremonyRequirements(player)}: {skill.DescribeProgress(player)}). 'br ceremony force' skips the requirements.", LogLevel.Info);
                break;

            case "progress" when args.Length > 2 && int.TryParse(args[2], out int progress):
                string counter = args[1].ToLowerInvariant() switch { "rare" => "Rare", "quiet" => "Quiet", "piles" => "Piles", _ => null };
                if (counter == null)
                {
                    this.Monitor.Log("Counters: rare, quiet, piles.", LogLevel.Info);
                    break;
                }
                skill.SetProgress(player, counter, progress);
                this.Monitor.Log($"Ceremony progress: {skill.DescribeProgress(player)} Requirements met: {skill.MeetsCeremonyRequirements(player)}.", LogLevel.Info);
                break;

            case "modules":
                foreach (Tier tier in Enum.GetValues<Tier>().Where(t => t != Tier.Default))
                    player.addItemByMenuIfNecessary(ItemRegistry.Create(ItemManager.ModuleId(tier)));
                break;

            case "scraper":
                player.addItemByMenuIfNecessary(ItemRegistry.Create("(T)" + ItemManager.ScraperId));
                break;

            case "picker":
                {
                    // br picker [basic|copper|...|prismatic|none]: set the picker power's tier (BR-080)
                    string wanted = args.Length > 1 ? args[1] : "basic";
                    if (!wanted.Equals("none", StringComparison.OrdinalIgnoreCase))
                    {
                        Tier pickerTier = wanted.Equals("basic", StringComparison.OrdinalIgnoreCase) ? Tier.Default : TierExtensions.Parse(wanted, Tier.Default);
                        ItemManager.SetPickerTier(player, pickerTier);
                        this.Monitor.Log($"Your trash picker is now {pickerTier}: +{ItemManager.PickerReach(pickerTier)} reach, +{ItemManager.PickerNoise(pickerTier)} noise.", LogLevel.Info);
                    }
                    else
                    {
                        ItemManager.SetPickerTier(player, null);
                        this.Monitor.Log("Removed your trash picker.", LogLevel.Info);
                    }
                }
                break;

            case "ring":
                ModEntry.Ring.Start(here, player.Tile, args.Length > 1 && int.TryParse(args[1], out int r) ? r : 6);
                break;

            case "junimos":
                // br junimos [reset | set 1-3]: where the cave Junimos are and what they're doing; reset forgets today's tips; set picks today's routines
                if (args.Length > 2 && args[1].Equals("set", StringComparison.OrdinalIgnoreCase) && int.TryParse(args[2], out int set) && set >= 1 && set <= 3)
                {
                    CaveJunimos.ChooseSet(set);
                    this.Monitor.Log($"The cave Junimos follow set {set} for the rest of today. {CaveJunimos.Describe()}", LogLevel.Info);
                }
                else if (args.Length > 1 && args[1].Equals("set", StringComparison.OrdinalIgnoreCase))
                    this.Monitor.Log("Usage: br junimos set 1|2|3", LogLevel.Info);
                else if (args.Length > 1 && args[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
                {
                    CaveJunimos.ResetTalk(player);
                    this.Monitor.Log("The cave Junimos will greet you and tell their tips again today.", LogLevel.Info);
                }
                else
                    this.Monitor.Log(CaveJunimos.Describe(), LogLevel.Info);
                break;

            case "story":
                // GI-074: br story reset | 1 | 2 sets the story to a stage; br story cave also replays the cave scene
                {
                    string stage = args.Length > 1 ? args[1].ToLowerInvariant() : "";
                    switch (stage)
                    {
                        case "reset":
                            Story.Reset(player);
                            this.Monitor.Log("Story reset: both Linus scenes unseen, no quest or letter, the dumpster shut. Walk out of the farmhouse between 6am and noon once the requirements are met.", LogLevel.Info);
                            break;
                        case "1":
                            Story.SetStageDoor(player);
                            this.Monitor.Log("Story stage 1: doorstep scene seen, quest given, reminder count from today; cave scene unseen, dumpster shut.", LogLevel.Info);
                            break;
                        case "2":
                            Story.SetStageCave(player);
                            this.Monitor.Log("Story stage 2: dumpster open and the cave scene seen.", LogLevel.Info);
                            break;
                        case "cave":
                            Story.SetStageDoor(player);
                            player.mailReceived.Add(DumpsterCave.OpenedFlag);
                            DumpsterCave.WarpIn(player);
                            break;
                        default:
                            this.Monitor.Log("Usage: br story reset | 1 | 2 | cave", LogLevel.Info);
                            break;
                    }
                }
                break;

            case "plan":
                {
                    // br plan: what the nearest can can roll (C2, C3)
                    BinInfo near = bins.CansIn(here.NameOrUniqueName).OrderBy(p => Microsoft.Xna.Framework.Vector2.Distance(player.Tile, new Microsoft.Xna.Framework.Vector2(p.X, p.Y))).FirstOrDefault();
                    if (near == null)
                    {
                        this.Monitor.Log("No cans on this map.", LogLevel.Info);
                        break;
                    }
                    this.Monitor.Log($"{near.Id} ({near.X},{near.Y}) tier {bins.TierForRoll(near)}, pool {near.Pool}{(near.HasRow ? ", has a bins.json row" : "")}{(near.CustomArt ? ", other art" : "")}{(near.Water != null ? $", water {string.Join(",", near.Water)}" : "")}: {ModEntry.Loot.Describe(near)}", LogLevel.Info);
                    var running = ModEntry.Events.RunningFor(near);
                    if (running.Count > 0)
                        this.Monitor.Log("Events running for it: " + string.Join(", ", running.Select(p => p.Event.Id)), LogLevel.Info);
                }
                break;

            case "bonus":
            {
                // br bonus [reroll]: this week's tier bonuses by region (GI-076)
                if (args.Length > 1 && args[1].Equals("reroll", StringComparison.OrdinalIgnoreCase))
                {
                    if (!Context.IsMainPlayer) { this.Monitor.Log("Only the host hands out bonuses.", LogLevel.Info); break; }
                    bins.AssignWeeklyTiers(null);
                    bins.BroadcastAll();
                    ModEntry.Maps.RefreshVisuals(here);
                }
                foreach (var area in bins.Known.Values.GroupBy(p => p.Region).OrderBy(p => p.Key))
                {
                    int counted = area.Count(p => !p.CustomArt && p.Source != PersonalCans.Source);
                    var with = area.Where(p => bins.PeekState(p.Id)?.WeeklyBonus > 0).OrderByDescending(p => bins.PeekState(p.Id).WeeklyBonus).ToList();
                    this.Monitor.Log($"{area.Key} ({counted} cans): " + (with.Count == 0 ? "none" : string.Join("; ", with.Select(p => $"+{bins.PeekState(p.Id).WeeklyBonus} {p.Location} ({p.X},{p.Y}) {bins.BaseTier(p)} -> {bins.EffectiveTier(p)}"))), LogLevel.Info);
                }
                break;
            }

            case "loot":
                // rows left out because their item isn't in this game
                if (ModEntry.Loot.MissingRows.Count == 0)
                    this.Monitor.Log("Every item in loot.json exists in this game.", LogLevel.Info);
                foreach ((string group, List<string> items) in ModEntry.Loot.MissingRows.OrderBy(p => p.Key))
                    this.Monitor.Log($"{group}: {string.Join(", ", items)}", LogLevel.Info);
                break;

            case "fish":
                foreach (string line in ModEntry.Loot.Fish.Describe())
                    this.Monitor.Log(line, LogLevel.Info);
                this.Monitor.Log($"{ModEntry.Loot.Fish.CachedCount} fish tables measured today.", LogLevel.Info);
                break;

            case "ransack":
            case "pillage":
                // br ransack [reset]: list the containers on this map, or make them all available again
                if (args.Length > 1 && args[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
                    ModEntry.Ransacking.Reset(player);
                ModEntry.Ransacking.Invalidate();
                this.Monitor.Log(ModEntry.Ransacking.Describe(here), LogLevel.Info);
                break;

            case "outfit":
                // br outfit [tier]: the four pieces at a tier (default the base set)
                Outfit.GiveAll(player, args.Length > 1 ? TierExtensions.Parse(args[1], Tier.Default) : Tier.Default);
                break;

            case "stat":
                {
                    // br stat | br stat <items|rare|piles|cans> <n> [tier]
                    if (args.Length > 2 && int.TryParse(args[2], out int statValue))
                    {
                        string statName = args[1].ToLowerInvariant() switch
                        {
                            "items" => "Items", "rare" => "RareItems", "piles" => "Piles",
                            "cans" => $"Cans{(int)(args.Length > 3 ? TierExtensions.Parse(args[3]) : Tier.Default)}",
                            _ => null
                        };
                        if (statName != null)
                            skill.SetStat(player, statName, statValue);
                    }
                    this.Monitor.Log($"Lifetime: {skill.GetStat(player, "Items")} items, {skill.GetStat(player, "RareItems")} rare, {skill.GetStat(player, "Piles")} piles. Cans searched by tier: " + string.Join(", ", Enum.GetValues<Tier>().Select(t => $"{t} {skill.GetStat(player, $"Cans{(int)t}")}")), LogLevel.Info);
                }
                break;

            case "event":
            case "events":
                {
                    // br event list | br event <id> [on|off|auto]
                    EventGarbage events = ModEntry.Events;
                    if (args.Length < 2 || args[1].Equals("list", StringComparison.OrdinalIgnoreCase))
                    {
                        int block = LootEngine.BlockStart(Game1.timeOfDay);
                        foreach (var entry in events.Events)
                        {
                            var group = ModEntry.Loot.Tables.Get(entry.Group);
                            string window = entry.Start != null && entry.End != null ? $"{entry.Start} to {entry.End}" : "no start or end (never runs)";
                            List<string> targets = (entry.Regions ?? new()).Concat(entry.Maps ?? new()).Concat((entry.Cans ?? new()).Select(c => $"can {c.Id ?? "?"} ({c.Location} {c.X},{c.Y})")).ToList();
                            string where = targets.Count > 0 ? string.Join(", ", targets) : "every can";
                            this.Monitor.Log($"  {entry.Id}: {(events.IsRunning(entry, block) ? "RUNNING" : "off")}{(events.Forced.ContainsKey(entry.Id ?? "") ? " (forced)" : "")}, {window}, chance {entry.Chance:P0}, {where}, group {entry.Group} ({group?.All.Length ?? 0} rows)", LogLevel.Info);
                        }
                        if (events.Skipped.Count > 0)
                            this.Monitor.Log($"  Skipped for the mods installed: {string.Join(", ", events.Skipped)}", LogLevel.Info);
                        break;
                    }
                    var chosen = events.Events.FirstOrDefault(p => string.Equals(p.Id, args[1], StringComparison.OrdinalIgnoreCase));
                    if (chosen == null)
                    {
                        this.Monitor.Log("No event with that id. Try 'br event list'.", LogLevel.Info);
                        break;
                    }
                    string mode = args.Length > 2 ? args[2].ToLowerInvariant() : "on";
                    if (mode == "auto")
                        events.Forced.Remove(chosen.Id);
                    else
                        events.Forced[chosen.Id] = mode != "off";
                    events.RefreshRunning(LootEngine.BlockStart(Game1.timeOfDay));
                    this.Monitor.Log($"Event '{chosen.Id}' is {mode}. Uncommon-or-better rolls in its cans take its group {chosen.Chance:P0} of the time.", LogLevel.Info);
                }
                break;

            case "cave":
                DumpsterCave.WarpIn(player);
                break;

            case "piles":
                {
                    // br piles [count|clear]: spawn trash piles in this location, or remove them
                    if (args.Length > 1 && args[1].Equals("clear", StringComparison.OrdinalIgnoreCase))
                        this.Monitor.Log($"Removed {ModEntry.Piles.Clear(here)} piles.", LogLevel.Info);
                    else
                        this.Monitor.Log($"Spawned {ModEntry.Piles.Spawn(here, args.Length > 1 && int.TryParse(args[1], out int pileCount) ? pileCount : 3, force: true)} piles here.", LogLevel.Info);
                }
                break;

            default:
                this.Monitor.Log("Unknown or incomplete command. Type 'help br'.", LogLevel.Info);
                break;
        }
        if (Context.IsMainPlayer)
            bins.BroadcastAll();
        ModEntry.Maps.RefreshVisuals(Game1.currentLocation);
    }
}
