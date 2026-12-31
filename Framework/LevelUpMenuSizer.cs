using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;
using SpaceCore.Interface;

namespace BinningRevamped.Framework;

/// <summary>GI-025: SpaceCore's level-up screen starts at a fixed 512px and only grows for recipes, so Binning's longer screens (two perk lines, a tier unlock, a module, a machine and a food) clip the OK button. While a Binning level-up screen is open, size it to what it draws, using SpaceCore's own spacing, and keep it inside the window.</summary>
internal static class LevelUpMenuSizer
{
    private static IReflectionHelper Reflection;

    public static void Register(IModHelper helper) => Reflection = helper.Reflection;

    /// <summary>The height last measured for the open screen.</summary>
    private static readonly PerScreen<int> WantedScreens = new();
    private static int Wanted { get => WantedScreens.Value; set => WantedScreens.Value = value; }
    private static readonly PerScreen<SkillLevelUpMenu> WantedForScreens = new();
    private static SkillLevelUpMenu WantedFor { get => WantedForScreens.Value; set => WantedForScreens.Value = value; }

    /// <summary>GI-025 follow-up: SpaceCore puts a profession chooser back to 512px on every update, so the height is applied straight after each update too (no jitter).</summary>
    public static void AfterUpdate(SkillLevelUpMenu __instance)
    {
        if (__instance == WantedFor && Wanted > 0 && __instance.height != Wanted)
            __instance.height = Wanted;
    }

    /// <summary>Call every few ticks.</summary>
    public static void Update()
    {
        if (Game1.activeClickableMenu is not SkillLevelUpMenu menu || Reflection == null)
            return;
        try
        {
            if (Reflection.GetField<string>(menu, "currentSkill").GetValue() != ModEntry.Skill.SkillId)
                return;
            int wanted = Math.Min(Measure(menu), Game1.uiViewport.Height - 96);
            bool changed = WantedFor != menu || Wanted != wanted;
            WantedFor = menu;
            Wanted = wanted;
            if (!changed && menu.height == wanted)
                return;
            menu.height = wanted;
            menu.gameWindowSizeChanged(Microsoft.Xna.Framework.Rectangle.Empty, Microsoft.Xna.Framework.Rectangle.Empty); // recentres and moves the OK button
        }
        catch (Exception ex)
        {
            ModEntry.Instance.Monitor.LogOnce($"Couldn't size the level-up screen: {ex.Message}", LogLevel.Trace);
        }
    }

    private static int Measure(SkillLevelUpMenu menu)
    {
        int top = IClickableMenu.spaceToClearTopBorder;
        if (menu.isProfessionChooser)
        {
            // title, "choose a profession", then each side's name and description lines at 64px apart
            List<string> left = Reflection.GetField<List<string>>(menu, "leftProfessionDescription").GetValue() ?? new();
            List<string> right = Reflection.GetField<List<string>>(menu, "rightProfessionDescription").GetValue() ?? new();
            int lines = Math.Max(Wrapped(left, menu.width / 2 - 64), Wrapped(right, menu.width / 2 - 48));
            return Math.Max(SkillLevelUpMenu.baseheight, top + 128 + 8 + 64 * (lines + 1) + 96);
        }

        // GI-035: the screen is drawn by LevelUnlocks, so measure its rows
        return LevelUnlocks.Measure(LevelUnlocks.For(Reflection.GetField<int>(menu, "currentLevel").GetValue()));
    }

    /// <summary>Description lines after word wrapping (the first entry is the name, drawn on its own line).</summary>
    private static int Wrapped(List<string> description, int width)
    {
        int lines = 0;
        for (int i = 1; i < description.Count; i++)
            lines += Math.Max(1, Game1.parseText(description[i], Game1.smallFont, width).Split('\n').Length);
        return lines;
    }
}
