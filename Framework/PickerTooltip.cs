using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-074: a trash picker's stats written under it, Skillful Clothes style (an icon and a line each): reach, extra noise (your noise icon,
/// stats sheet row 4 col 6) and the can tiers it opens (the stats page's can icons). Shown in Special Items &amp; Powers and at the cave bench.
/// </summary>
internal static class PickerTooltip
{
    private static Texture2D StatsIcons, Pickers;

    public static List<(Texture2D Texture, Rectangle Source, string Text)> Rows(Tier tier)
    {
        StatsIcons ??= Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\StatsIcons");
        Pickers ??= Game1.content.Load<Texture2D>(ItemManager.PickerTexture);
        int reach = ItemManager.PickerReach(tier), noise = ItemManager.PickerNoise(tier);
        return new List<(Texture2D, Rectangle, string)>
        {
            (Pickers, new Rectangle(16 * (int)tier, 0, 16, 16), ModEntry.I18n.Get("picker.row.reach", new { n = reach })),
            (StatsIcons, new Rectangle(5 * 16, 3 * 16, 16, 16), noise > 0 ? ModEntry.I18n.Get("picker.row.noise", new { n = noise }) : ModEntry.I18n.Get("picker.row.noise.none")),
            (StatsIcons, new Rectangle((int)tier * 16, 16, 16, 16), ModEntry.I18n.Get(tier == Tier.Default ? "picker.row.cans.base" : "picker.row.cans", new { tier = ModEntry.I18n.Get($"tier.{tier}") }))
        };
    }

    /// <summary>A hover box by the cursor: title, description, then the stat rows.</summary>
    public static void Draw(SpriteBatch b, Tier tier, string title, string description)
    {
        SpriteFont font = Game1.smallFont;
        var rows = Rows(tier);
        string body = string.IsNullOrWhiteSpace(description) ? "" : Game1.parseText(description, font, 420);
        Vector2 titleSize = Game1.dialogueFont.MeasureString(title ?? "");
        Vector2 bodySize = body.Length > 0 ? font.MeasureString(body) : Vector2.Zero;
        int rowWidth = rows.Max(r => (int)font.MeasureString(r.Text).X) + 56;
        int width = Math.Max((int)titleSize.X, Math.Max((int)bodySize.X, rowWidth)) + 48;
        int height = 32 + (int)titleSize.Y + (body.Length > 0 ? (int)bodySize.Y + 12 : 0) + rows.Count * 48 + 16;
        int x = Game1.getOldMouseX() + 32, y = Game1.getOldMouseY() + 32;
        Rectangle safe = Utility.getSafeArea();
        if (x + width > safe.Right)
            x = Math.Max(safe.Left, Game1.getOldMouseX() - width - 16);
        if (y + height > safe.Bottom)
            y = Math.Max(safe.Top, safe.Bottom - height);
        IClickableMenu.drawTextureBox(b, Game1.menuTexture, new Rectangle(0, 256, 60, 60), x, y, width, height, Color.White);
        int at = y + 20;
        Utility.drawTextWithShadow(b, title ?? "", Game1.dialogueFont, new Vector2(x + 24, at), Game1.textColor);
        at += (int)titleSize.Y;
        if (body.Length > 0)
        {
            Utility.drawTextWithShadow(b, body, font, new Vector2(x + 24, at), Game1.textColor);
            at += (int)bodySize.Y + 12;
        }
        foreach ((Texture2D texture, Rectangle source, string text) in rows)
        {
            Utility.drawWithShadow(b, texture, new Vector2(x + 24, at + 4), source, Color.White, 0f, Vector2.Zero, 40f / Math.Max(source.Width, source.Height), flipped: false, 1f);
            Utility.drawTextWithShadow(b, text, font, new Vector2(x + 24 + 52, at + 12), Game1.textColor * 0.9f);
            at += 48;
        }
    }

    /*********
    ** Special Items & Powers: the game draws its own box from hoverText/descriptionText; for a picker we draw ours instead
    *********/
    private static readonly AccessTools.FieldRef<PowersTab, string> HoverText = AccessTools.FieldRefAccess<PowersTab, string>("hoverText");
    private static readonly AccessTools.FieldRef<PowersTab, string> DescriptionText = AccessTools.FieldRefAccess<PowersTab, string>("descriptionText");
    private static (Tier Tier, string Title, string Description)? Hovered;

    public static void Patch(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(PowersTab), nameof(PowersTab.draw), new[] { typeof(SpriteBatch) }),
            prefix: new HarmonyMethod(typeof(PickerTooltip), nameof(PowersDraw_Prefix)), postfix: new HarmonyMethod(typeof(PickerTooltip), nameof(PowersDraw_Postfix)));
    }

    private static void PowersDraw_Prefix(PowersTab __instance)
    {
        Hovered = null;
        string title = HoverText(__instance);
        if (string.IsNullOrEmpty(title))
            return;
        foreach (Tier tier in Enum.GetValues<Tier>())
        {
            string name = tier == Tier.Default ? ModEntry.I18n.Get("item.Picker.name_basic") : ModEntry.I18n.Get("item.Picker.name", new { tier = ModEntry.I18n.Get($"tier.{tier}") });
            if (name == title)
            {
                Hovered = (tier, title, ItemManager.PickerDescription(tier));
                HoverText(__instance) = "";
                DescriptionText(__instance) = "";
                return;
            }
        }
    }

    private static void PowersDraw_Postfix(PowersTab __instance, SpriteBatch b)
    {
        if (Hovered is not { } hovered)
            return;
        HoverText(__instance) = hovered.Title; // so the next hover check still sees it
        Draw(b, hovered.Tier, hovered.Title, hovered.Description);
    }
}
