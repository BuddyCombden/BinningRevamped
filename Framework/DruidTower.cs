using System;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>
/// Sword &amp; Sorcery's optional shortcut (its DumpsterWarp setting, after Hector's first scene) makes stepping onto the Railroad
/// dumpster warp you to the Druid Tower. The cave uses the same two tiles, so while that shortcut is active the step no longer
/// warps by itself: using the dumpster asks which way to go. Read from the map, so nothing changes when their shortcut is off or the mod is gone.
/// </summary>
internal static class DruidTower
{
    private const string Destination = "EastScarp_DruidTower";
    /// <summary>Set while this mod itself runs their warp, so the block below lets it through.</summary>
    private static bool Going;

    public static void Patch(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(GameLocation), nameof(GameLocation.performTouchAction), new[] { typeof(string[]), typeof(Vector2) }),
            prefix: new HarmonyMethod(typeof(DruidTower), nameof(PerformTouchAction_Prefix)));
    }

    private static bool PerformTouchAction_Prefix(GameLocation __instance, string[] action)
    {
        return Going || __instance?.Name != "Railroad" || !IsWarp(action) || !DumpsterCave.DumpsterTiles.Contains(Game1.player.TilePoint);
    }

    private static bool IsWarp(string[] action) => action is { Length: > 1 } && action[0] == "MagicWarp" && action[1] == Destination;

    /// <summary>Their warp on the dumpster's tiles right now, or null when the shortcut isn't active.</summary>
    public static string ActiveWarp(GameLocation location)
    {
        if (location?.Name != "Railroad")
            return null;
        return DumpsterCave.DumpsterTiles
            .Select(p => location.doesTileHaveProperty(p.X, p.Y, "TouchAction", "Back"))
            .FirstOrDefault(p => p != null && IsWarp(ArgUtility.SplitBySpace(p)));
    }

    /// <summary>Go to the tower through their own warp, with its sound and flash.</summary>
    public static void Go(GameLocation location, Farmer who, string warp)
    {
        try
        {
            Going = true;
            location.performTouchAction(warp, who.getStandingPosition());
        }
        finally
        {
            Going = false;
        }
    }
}
