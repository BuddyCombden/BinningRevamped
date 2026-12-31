using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>GI-075: an item's name in its rarity's colour, with a much darker shadow of the same colour (the stats wall's colours, GI-061 and GI-074).</summary>
internal static class RarityText
{
    /// <summary>Uncommon to legendary. Common stays the game's own text colour.</summary>
    private static readonly Color[] Colours = { default, new(0x5C, 0x6B, 0x7A), new(0x7F, 0x58, 0x38), new(0xBF, 0x97, 0x13), new(0x55, 0x21, 0x97) };

    public static Color ShadowFor(Color colour) => new Color((int)(colour.R * 0.3f), (int)(colour.G * 0.3f), (int)(colour.B * 0.3f)) * 0.8f;

    public static void Draw(SpriteBatch b, string text, SpriteFont font, Vector2 position, int rarity)
    {
        if (rarity <= 0)
        {
            Utility.drawTextWithShadow(b, text, font, position, Game1.textColor);
            return;
        }
        Color colour = Colours[System.Math.Min(rarity, 4)];
        Utility.drawTextWithColoredShadow(b, text, font, position, colour, ShadowFor(colour));
    }
}
