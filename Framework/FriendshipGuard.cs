using System;
using System.Collections.Generic;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewModdingAPI.Events;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>
/// BR-114: friendship lost for being caught. Mods that stop friendship decay (Friends Forever and the like) put back any loss at the
/// end of the day, which also undoes these penalties. This notes what was taken today, sees how much other mods hand back while
/// the day ends, and takes that much again (never more than was taken). Other mods' own changes are left alone.
/// </summary>
public static class FriendshipGuard
{
    private static readonly PerScreen<Dictionary<string, int>> TakenTodayScreens = new(() => new());
    private static Dictionary<string, int> TakenToday => TakenTodayScreens.Value;
    private static readonly PerScreen<Dictionary<string, int>> BeforeOthersScreens = new(() => new());
    private static Dictionary<string, int> BeforeOthers => BeforeOthersScreens.Value;

    /// <summary>Take friendship for being caught, and remember it until the day ends.</summary>
    public static void Lose(Farmer who, NPC npc, int amount)
    {
        amount = -Math.Abs(amount);
        if (who == null || npc == null || amount == 0)
            return;
        who.changeFriendship(amount, npc);
        if (who.IsLocalPlayer)
            TakenToday[npc.Name] = (TakenToday.TryGetValue(npc.Name, out int sum) ? sum : 0) - amount;
    }

    public static void Register(IModHelper helper)
    {
        helper.Events.GameLoop.DayEnding += OnDayEndingFirst;
        helper.Events.GameLoop.DayEnding += OnDayEndingLast;
        helper.Events.GameLoop.DayStarted += (_, _) => TakenToday.Clear();
        helper.Events.GameLoop.ReturnedToTitle += (_, _) => TakenToday.Clear();
    }

    [EventPriority(EventPriority.High + 1000)]
    private static void OnDayEndingFirst(object sender, DayEndingEventArgs e)
    {
        BeforeOthers.Clear();
        foreach (string name in TakenToday.Keys)
            if (Game1.player.friendshipData.TryGetValue(name, out Friendship f))
                BeforeOthers[name] = f.Points;
    }

    [EventPriority(EventPriority.Low - 1000)]
    private static void OnDayEndingLast(object sender, DayEndingEventArgs e)
    {
        foreach ((string name, int taken) in TakenToday)
        {
            if (!BeforeOthers.TryGetValue(name, out int before) || !Game1.player.friendshipData.TryGetValue(name, out Friendship f))
                continue;
            int handedBack = Math.Min(taken, f.Points - before);
            if (handedBack > 0)
            {
                f.Points = Math.Max(0, f.Points - handedBack);
                ModEntry.Instance.Monitor.Log($"Another mod gave back {handedBack} friendship with {name} at the end of the day; taking it again (penalty for being caught).", LogLevel.Trace);
            }
        }
        TakenToday.Clear();
    }
}
