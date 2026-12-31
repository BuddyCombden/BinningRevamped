using System;
using System.Collections.Generic;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BinningRevamped.Framework;

/// <summary>GI-044: garbage day on the calendar: the skill's page icon on the left of each garbage day, and "Garbage removal at 8:00am" in the day's hover text. The host's settings decide the day and hour.</summary>
internal static class GarbageCalendar
{
    private static Texture2D Icon;

    public static void Apply(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(Billboard), nameof(Billboard.performHoverAction)), postfix: new HarmonyMethod(typeof(GarbageCalendar), nameof(Hover_Postfix)));
        harmony.Patch(AccessTools.Method(typeof(Billboard), nameof(Billboard.draw), new[] { typeof(SpriteBatch) }), postfix: new HarmonyMethod(typeof(GarbageCalendar), nameof(Draw_Postfix)));
    }

    private static bool IsGarbageDay(int dayOfMonth) => dayOfMonth % 7 == BinManager.HostGarbageDay().Day % 7;

    private static string Line()
    {
        int hour = BinManager.HostGarbageDay().Hour;
        return ModEntry.I18n.Get("calendar.garbage", new { time = Game1.getTimeOfDayString(hour * 100) });
    }

    private static void Hover_Postfix(Billboard __instance, int x, int y, bool ___dailyQuestBoard, ref string ___hoverText)
    {
        try
        {
            if (___dailyQuestBoard || __instance.calendarDays == null)
                return;
            for (int i = 0; i < __instance.calendarDays.Count; i++)
            {
                if (!__instance.calendarDays[i].containsPoint(x, y) || !IsGarbageDay(i + 1))
                    continue;
                string line = Line();
                if (___hoverText == null || !___hoverText.Contains(line))
                    ___hoverText = string.IsNullOrEmpty(___hoverText) ? line : ___hoverText + Environment.NewLine + line;
                return;
            }
        }
        catch (Exception ex) { ModEntry.Log($"Calendar hover failed:\n{ex}", StardewModdingAPI.LogLevel.Trace); }
    }

    private static void Draw_Postfix(Billboard __instance, SpriteBatch b, bool ___dailyQuestBoard, string ___hoverText)
    {
        try
        {
            if (___dailyQuestBoard || __instance.calendarDays == null)
                return;
            Icon ??= ModEntry.Skill.PageIcon();
            if (Icon == null)
                return;
            for (int i = 0; i < __instance.calendarDays.Count; i++)
            {
                if (!IsGarbageDay(i + 1))
                    continue;
                Rectangle day = __instance.calendarDays[i].bounds;
                // centre left of the day, where the passive-festival star sits
                b.Draw(Icon, new Vector2(day.X + 6, day.Y + day.Height / 2 - 15), null, Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, 1f);
            }
            // the game drew its hover text and cursor before us: put them back on top
            if (!string.IsNullOrEmpty(___hoverText))
                IClickableMenu.drawHoverText(b, ___hoverText, Game1.dialogueFont);
            __instance.drawMouse(b);
        }
        catch (Exception ex) { ModEntry.Log($"Calendar icon failed:\n{ex}", StardewModdingAPI.LogLevel.Trace); }
    }
}
