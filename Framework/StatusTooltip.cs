using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Menus;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-074: hovering a can within 4 tiles (plus your picker's reach). Without a trash hat that covers the can's tier it says how the can looks:
/// Emptied Recently, Undisturbed, Used, Filled or Overflowing ("Recently" when it gained something at the start of this time block).
/// With one, it lists everything inside in the order it comes out, top first, with icons, quality stars, names in their rarity's colour and
/// rarity stars (GI-075). Trash piles count as base tier, so any trash hat lists them; without one they show nothing. Works without UI Info Suite.
/// </summary>
internal static class StatusTooltip
{
    private static Texture2D Stars;

    public static void Draw(SpriteBatch batch)
    {
        if (!Context.IsPlayerFree || Game1.activeClickableMenu != null)
            return;
        GameLocation location = Game1.currentLocation;
        if (location?.Map?.GetLayer("Buildings") == null)
            return;

        Farmer who = Game1.player;
        Vector2 tile = Game1.options.gamepadControls && Game1.timerUntilMouseFade <= 0 ? who.GetGrabTile() : Game1.currentCursorTile;
        string id = ModEntry.Bins.CanAt(location, (int)tile.X, (int)tile.Y) ?? ModEntry.Bins.CanAt(location, (int)tile.X, (int)tile.Y + 1); // the lid sits one tile up; B5: the tile decides which can
        Vector2 canTile = tile;
        if (id != null && ModEntry.Bins.CanAt(location, (int)tile.X, (int)tile.Y) == null)
            canTile.Y += 1;
        if (id == null && PersonalCans.TryFind(location, tile, out Vector2 own))
        {
            id = PersonalCans.IdFor(location, own); // GI-063: crafted cans too
            canTile = own;
        }
        int reach = 4 + (ItemManager.GetActivePicker(who) is Tier picker ? ItemManager.PickerReach(picker) : 0);
        if (id == null)
        {
            if (Math.Max(Math.Abs(tile.X - who.Tile.X), Math.Abs(tile.Y - who.Tile.Y)) <= reach && Outfit.HatSeesInto(who, Tier.Default)
                && location.objects.TryGetValue(tile, out StardewValley.Object pile) && PileManager.IsPile(pile))
            {
                List<StoredItem> inside = PileManager.Peek(pile);
                if (inside.Count > 0)
                    DrawContents(batch, Enumerable.Reverse(inside).ToList()); // a pile gives everything at once: show it in the order it was filled
            }
            return;
        }
        if (Math.Max(Math.Abs(canTile.X - who.Tile.X), Math.Abs(canTile.Y - who.Tile.Y)) > reach)
            return;

        BinState state = ModEntry.Bins.PeekState(id);
        bool seesInside = ModEntry.Bins.Known.TryGetValue(id, out BinInfo info) && Outfit.HatSeesInto(who, ModEntry.Bins.EffectiveTier(info));
        if (seesInside && state?.Items?.Count > 0)
        {
            DrawContents(batch, state.Items);
            return;
        }
        IClickableMenu.drawHoverText(batch, Describe(state, info), Game1.smallFont);
    }

    /// <summary>How the can looks from outside (D-056: Overflowing once it has turned something away since it was last emptied).</summary>
    public static string Describe(BinState state, BinInfo info = null)
    {
        int count = state?.Items?.Count ?? 0;
        string key;
        if (count == 0)
            key = state != null && (BinManager.IsOpen(state) || state.LootedThisBlock || state.EmptiedDay == Game1.Date.TotalDays) ? "status.emptied" : "status.undisturbed";
        else if (count >= ModEntry.Bins.Capacity(info))
            key = state.Overflow > 0 ? "status.overflowing" : "status.filled";
        else
            key = "status.used";
        string text = ModEntry.I18n.Get(key);
        if ((key == "status.used" || key == "status.filled") && state.FilledAtBlock == BinManager.BlockKey(Game1.timeOfDay))
            text = ModEntry.I18n.Get("status.recently", new { status = text });
        return text;
    }

    /// <summary>The rows last drawn, so hovering doesn't make the items again every frame.</summary>
    private static readonly PerScreen<string> RowsKeyScreens = new();
    private static string RowsKey { get => RowsKeyScreens.Value; set => RowsKeyScreens.Value = value; }
    private static readonly PerScreen<List<(Item Item, string Name, int Rarity, int Quality)>> RowsScreens = new(() => new());
    private static List<(Item Item, string Name, int Rarity, int Quality)> Rows { get => RowsScreens.Value; set => RowsScreens.Value = value; }

    private static List<(Item Item, string Name, int Rarity, int Quality)> RowsFor(List<StoredItem> items)
    {
        string key = string.Join("|", items.Select(p => $"{p.ItemId},{p.Stack},{p.Quality},{p.Rarity},{p.Flavor}"));
        if (key == RowsKey)
            return Rows;
        List<(Item, string, int, int)> rows = new();
        foreach (StoredItem stored in Enumerable.Reverse(items))
        {
            Item item = LootEngine.CreateItem(stored);
            string name = (item?.DisplayName ?? ItemRegistry.GetDataOrErrorItem(stored.ItemId).DisplayName) + (stored.Stack > 1 ? $" x{stored.Stack}" : "");
            rows.Add((item, name, stored.Rarity, item?.Quality ?? stored.Quality));
        }
        RowsKey = key;
        return Rows = rows;
    }

    /// <summary>GI-075: the game's own quality star, at the icon's lower left like in the inventory.</summary>
    private static void DrawQuality(SpriteBatch batch, int quality, Vector2 center)
    {
        if (quality <= 0)
            return;
        Rectangle source = quality < 4 ? new Rectangle(338 + (quality - 1) * 8, 400, 8, 8) : new Rectangle(346, 392, 8, 8);
        batch.Draw(Game1.mouseCursors, center, source, Color.White, 0f, new Vector2(4f, 4f), 2f, SpriteEffects.None, 0.95f);
    }

    /// <summary>Everything inside, top (next out) first: icon with its quality star, name (with the stack) in its rarity's colour, and a rarity star for rare and better.</summary>
    private static void DrawContents(SpriteBatch batch, List<StoredItem> items)
    {
        Stars ??= Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\RarityStars");
        SpriteFont font = Game1.smallFont;
        var rows = RowsFor(items);
        const int rowHeight = 44, icon = 36, pad = 20;
        int width = pad * 2 + icon + 12 + (int)rows.Max(r => font.MeasureString(r.Name).X) + 36;
        int height = pad * 2 + rows.Count * rowHeight - 8;
        int x = Game1.getOldMouseX() + 32, y = Game1.getOldMouseY() + 32;
        Rectangle safe = Utility.getSafeArea();
        if (x + width > safe.Right)
            x = safe.Right - width;
        if (y + height > safe.Bottom)
            y = Math.Max(safe.Top, Game1.getOldMouseY() - height - 8);
        IClickableMenu.drawTextureBox(batch, Game1.menuTexture, new Rectangle(0, 256, 60, 60), x, y, width, height, Color.White);
        int rowY = y + pad;
        foreach ((Item item, string name, int rarity, int quality) in rows)
        {
            item?.drawInMenu(batch, new Vector2(x + pad - 14, rowY - 14), 0.6f, 1f, 0.9f, StackDrawType.Hide, Color.White, drawShadow: false);
            DrawQuality(batch, quality, new Vector2(x + pad + 5, rowY + 30));
            RarityText.Draw(batch, name, font, new Vector2(x + pad + icon + 12, rowY + 4), rarity);
            if (rarity >= 2)
                batch.Draw(Stars, new Vector2(x + pad + icon + 12 + font.MeasureString(name).X + 8, rowY + 8), new Rectangle((Math.Min(rarity, 4) - 2) * 8, 0, 8, 8), Color.White, 0f, Vector2.Zero, 3f, SpriteEffects.None, 1f);
            rowY += rowHeight;
        }
    }
}
