using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buildings;
using StardewValley.Locations;

namespace BinningRevamped.Framework;

/// <summary>The cave story (D-013, GI-072): Linus turns up on the doorstep and points the player to the Railroad dumpster (with a quest, and a letter if they dawdle); inside the cave he introduces the trash Junimos.</summary>
internal static class Story
{
    public static string DoorstepEvent => $"{ModEntry.ModId}_LinusDoorstep";
    public static string CaveEvent => $"{ModEntry.ModId}_LinusCave";
    public static string QuestId => $"{ModEntry.ModId}_Dumpster";
    public static string LetterId => $"{ModEntry.ModId}_LinusReminder";
    /// <summary>Set once the scene's requirements are met: the doorstep scene waits for it.</summary>
    public static string ReadyFlag => $"{ModEntry.ModId}_Level10";
    /// <summary>GI-080: the event precondition this mod adds: the player just stepped out of a farmhouse or cabin.</summary>
    public static string LeftHome => $"{ModEntry.ModId}_LeftFarmhouse";
    private static string DoorstepDayKey => $"{ModEntry.ModId}/DoorstepDay";

    private static string T(string key) => ModEntry.I18n.Get(key).ToString().Replace("/", " ").Replace("\"", "'");

    public static void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo($"Data/Events/{DumpsterCave.LocationName}"))
        {
            // GI-080: an empty event list for the cave, then our scene added on top, so other mods can add, change or replace events here too
            e.LoadFrom(() => new Dictionary<string, string>(), AssetLoadPriority.Low);
            e.Edit(asset =>
            {
                // GI-072: tiles are on your new cave map. The Junimos are the mod's own (event command CaveJunimos.CommandName), so they can stand on half tiles.
                string J = CaveJunimos.CommandName;
                string script = string.Join("/",
                    "continue", "11 9", "farmer 7 14 0 Linus -100 -100 0", "skippable",
                    "pause 600", "move farmer 0 -4 0", "move farmer 6 0 1",
                    // you look around; Linus comes in behind you and follows your path
                    "warp Linus 7 14", "move Linus 0 -4 0 true",
                    "emote farmer 8 true", "faceDirection farmer 3", "pause 500", "faceDirection farmer 1", "pause 500", "faceDirection farmer 2", "pause 600",
                    "move Linus 5 0 1", "faceDirection farmer 3",
                    $"speak Linus \"{T("story.cave.1")}\"",
                    $"speak Linus \"{T("story.cave.2")}\"",
                    $"speak Linus \"{T("story.cave.3")}\"",
                    // a step up and a quick look round
                    "move Linus 0 -1 0", "faceDirection Linus 3", "pause 150", "faceDirection Linus 1", "pause 150", "faceDirection Linus 2", "pause 300",
                    $"speak Linus \"{T("story.cave.4")}\"", "pause 300",
                    // three Junimos pop in, each with a chime a little higher
                    $"{J} spawn 1 13 6 #745425 Glasses 0", "faceDirection farmer 0 true", "faceDirection Linus 0", "emote farmer 16 true", "pause 800",
                    $"{J} spawn 2 16 9.5 #6b6b6b Hat 1", "faceDirection farmer 1 true", "faceDirection Linus 1", "pause 800",
                    $"{J} spawn 3 10 8.5 #7d65b3 Glasses 2", "faceDirection farmer 3 true", "faceDirection Linus 3", "pause 800",
                    "faceDirection farmer 3 true", "faceDirection Linus 1", "pause 300",
                    $"speak Linus \"{T("story.cave.5")}\"",
                    $"speak Linus \"{T("story.cave.6")}\"",
                    // up to the wall: Linus one step, then three more while you walk four; the Junimos gather
                    "move Linus 0 -1 0",
                    $"{J} do 1 \"walk U 1|walk R 1|face D|anim idle 999\"",
                    $"{J} do 2 \"walk L 1|walk U 1|face D|anim walk 999 D\"",
                    $"{J} do 3 \"walk L 3|walk U 1|pause 600|carry 6|anim carry 999\"",
                    "move Linus 0 -3 0 true", "move farmer 0 -4 0", "pause 400", "faceDirection Linus 2",
                    $"{J} do 3 sway", $"speak Linus \"{T("story.cave.7")}\"",
                    $"{J} do 3 sway", $"speak Linus \"{T("story.cave.8")}\"",
                    $"{J} do 3 sway", $"speak Linus \"{T("story.cave.9")}\"",
                    // Linus heads out; the screen fades after his first step
                    "move Linus 0 5 2 true",
                    $"{J} do 1 \"anim wave 999\"",
                    $"{J} do 2 \"walk D 1|walk L 1|anim wave 999\"",
                    $"{J} do 3 \"walk D 1|walk L 4|anim carry 999\"",
                    "pause 600", "globalFade 0.01", "viewport -1000 -1000",
                    $"{J} clear",
                    "end position 13 6");
                asset.AsDictionary<string, string>().Data[$"{CaveEvent}/"] = script;
            }, AssetEditPriority.Early);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Events/Farm"))
        {
            // GI-080: the doorstep scene as a normal farm event. Farm events are written for a front door that opens onto 64 15;
            // the game moves them to where the farmhouse really is. Nobody walks (BR-109): Linus is already one tile in front of you.
            e.Edit(asset =>
            {
                string script = string.Join("/",
                    "none", "follow", "farmer 64 15 2 Linus 64 16 0", "skippable", $"setSkipActions AddQuest {QuestId}",
                    "pause 600", "emote farmer 8", "pause 200",
                    $"speak Linus \"{T("story.door.1")}\"", "pause 200",
                    $"speak Linus \"{T("story.door.2")}\"", "pause 200",
                    $"speak Linus \"{T("story.door.3")}\"", "pause 200",
                    $"speak Linus \"{T("story.door.4")}\"", "pause 300",
                    $"addQuest {QuestId}", "end");
                // 6am to noon, the requirements met, the cave not found yet, and just out of the front door
                asset.AsDictionary<string, string>().Data[$"{DoorstepEvent}/t 600 1150/n {ReadyFlag}/k {CaveEvent}/{LeftHome}"] = script;
            }, AssetEditPriority.Early);
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Quests"))
        {
            e.Edit(asset => asset.AsDictionary<string, string>().Data[QuestId] =
                $"Basic/{T("story.quest.title")}/{T("story.quest.desc")}/{T("story.quest.goal")}/null/-1/0/-1/false");
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/mail"))
        {
            e.Edit(asset => asset.AsDictionary<string, string>().Data[LetterId] = ModEntry.I18n.Get("story.letter").ToString() + "[#]" + ModEntry.I18n.Get("story.letter.title"));
        }
    }

    /// <summary>GI-080: teach the game this mod's event precondition.</summary>
    public static void Register(IMonitor monitor)
    {
        try
        {
            Event.RegisterPrecondition(LeftHome, (_, _, _) => CameFromHome(Game1.player));
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't add the '{LeftHome}' event precondition, so Linus won't turn up on the doorstep: {ex.Message}", LogLevel.Warn);
        }
    }

    private static bool CameFromHome(Farmer who)
    {
        string from = who?.previousLocationName;
        return !string.IsNullOrEmpty(from) && (from == "FarmHouse" || from.StartsWith("Cabin", StringComparison.Ordinal) || from == who.homeLocation.Value);
    }

    public static void Patch(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(Farm), nameof(Farm.ResetForEvent)), postfix: new HarmonyMethod(typeof(Story), nameof(ResetForEvent_Postfix)));
    }

    /// <summary>The game lines every farm event up with the main farmhouse. For a farmhand who stepped out of their cabin, line ours up with the cabin door instead.</summary>
    private static void ResetForEvent_Postfix(Farm __instance, Event ev)
    {
        try
        {
            Farmer who = Game1.player;
            if (ev?.id != DoorstepEvent || who.previousLocationName == "FarmHouse")
                return;
            Building cabin = __instance.buildings.FirstOrDefault(b => b.GetIndoors() is Cabin home && home.NameOrUniqueName == who.homeLocation.Value);
            if (cabin == null)
                return;
            Point door = cabin.getPointForHumanDoor(); // you stand one tile below it
            ev.eventPositionTileOffset = new Vector2(door.X - 64, door.Y + 1 - 15);
        }
        catch (Exception ex)
        {
            ModEntry.Instance.Monitor.LogOnce($"Couldn't line the doorstep scene up with the cabin: {ex.Message}", LogLevel.Warn);
        }
    }

    /// <summary>Arm the doorstep scene as soon as the requirements are met, so walking into the house and out again is enough.</summary>
    public static void OnWarped()
    {
        Farmer who = Game1.player;
        if (who != null && !who.mailReceived.Contains(ReadyFlag) && !who.eventsSeen.Contains(DoorstepEvent) && CaveRequirementsMet(who))
            who.mailReceived.Add(ReadyFlag);
    }

    /// <summary>Give the dumpster quest unless the cave has already been found. Safe to call more than once.</summary>
    private static void GiveQuest(Farmer who)
    {
        who.eventsSeen.Add(DoorstepEvent);
        if (!who.eventsSeen.Contains(CaveEvent) && !who.hasQuest(QuestId))
            who.addQuest(QuestId);
    }

    /// <summary>Each morning, for this player: arm the doorstep scene once the GI-059 requirements are met, and send the reminder a week after it if the dumpster is still unvisited.</summary>
    public static void OnDayStarted()
    {
        Farmer who = Game1.player;
        if (who == null)
            return;
        if (CaveRequirementsMet(who))
            who.mailReceived.Add(ReadyFlag);
        if (who.eventsSeen.Contains(DoorstepEvent))
            GiveQuest(who); // BR-109: a save that saw the scene but never got the quest gets it now

        if (!who.eventsSeen.Contains(DoorstepEvent) || who.eventsSeen.Contains(CaveEvent))
            return;
        int today = Game1.Date.TotalDays;
        if (!who.modData.TryGetValue(DoorstepDayKey, out string raw) || !int.TryParse(raw, out int seenDay))
        {
            who.modData[DoorstepDayKey] = today.ToString();
            return;
        }
        if (today - seenDay >= ModEntry.Config.ReminderLetterDays && !who.hasOrWillReceiveMail(LetterId))
            who.mailbox.Add(LetterId);
    }

    /// <summary>
    /// GI-072: 2 hearts with Linus or his trash can scene seen; 20 trash cans searched and 10 things found in them;
    /// from Summer 3 of year 1 (when the Railroad opens); and the Binning level from CaveMinLevel (none by default).
    /// </summary>
    public static bool CaveRequirementsMet(Farmer who)
    {
        var c = ModEntry.Config;
        bool linus = who.getFriendshipHeartLevelForNPC("Linus") >= c.CaveMinLinusHearts
            || (!string.IsNullOrWhiteSpace(c.CaveRequiredEvent) && who.eventsSeen.Contains(c.CaveRequiredEvent.Trim()));
        return linus
            && ModEntry.Skill.GetCansSearched(who, Tier.Default) >= c.CaveMinSearches
            && ModEntry.Skill.GetStat(who, "Items") >= c.CaveMinFinds
            && Game1.Date.TotalDays >= 30 // Summer 3, year 1
            && ModEntry.Skill.GetLevel(who) >= c.CaveMinLevel;
    }

    private static string CaveRewardFlag => $"{ModEntry.ModId}_LinusCaveFriendship";

    /// <summary>GI-072: 100 friendship with Linus once the cave scene is over (watched or skipped).</summary>
    public static void CheckCaveReward(Farmer who)
    {
        if (who == null || Game1.CurrentEvent != null || !who.eventsSeen.Contains(CaveEvent) || who.mailReceived.Contains(CaveRewardFlag))
            return;
        NPC linus = Game1.getCharacterFromName("Linus");
        if (linus == null)
            return;
        who.mailReceived.Add(CaveRewardFlag);
        who.changeFriendship(100, linus);
    }

    /// <summary>Arriving in the cave finishes the quest (the scene itself is started by the game).</summary>
    public static void OnEnteredCave(Farmer who)
    {
        if (who.hasQuest(QuestId))
            who.completeQuest(QuestId);
    }

    /// <summary>GI-074 `br story 1`: as if the doorstep scene just happened: scene seen, quest given, the reminder count starting today, the cave not found.</summary>
    public static void SetStageDoor(Farmer who)
    {
        Reset(who);
        who.mailReceived.Add(ReadyFlag);
        who.eventsSeen.Add(DoorstepEvent);
        who.addQuest(QuestId);
        who.modData[DoorstepDayKey] = Game1.Date.TotalDays.ToString();
    }

    /// <summary>GI-074 `br story 2`: the dumpster open and the cave scene seen (the quest done, Linus's friendship already counted).</summary>
    public static void SetStageCave(Farmer who)
    {
        SetStageDoor(who);
        who.removeQuest(QuestId);
        who.eventsSeen.Add(CaveEvent);
        who.mailReceived.Add(CaveRewardFlag);
        who.mailReceived.Add(DumpsterCave.OpenedFlag);
        if (Game1.currentLocation?.Name == "Railroad")
            DumpsterCave.ApplyDumpster(Game1.currentLocation);
    }

    /// <summary>Test command: forget the story so it can be played again (both scenes unseen, no quest, letter or reward, the dumpster shut).</summary>
    public static void Reset(Farmer who)
    {
        who.mailReceived.Remove(ReadyFlag);
        who.eventsSeen.Remove(DoorstepEvent);
        who.eventsSeen.Remove(CaveEvent);
        who.mailReceived.Remove(LetterId);
        who.mailReceived.Remove(CaveRewardFlag);
        who.mailbox.Remove(LetterId);
        who.modData.Remove(DoorstepDayKey);
        who.removeQuest(QuestId);
        DumpsterCave.Close(who); // BR-217
    }
}
