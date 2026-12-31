using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Extensions;

namespace BinningRevamped.Framework;

/// <summary>A corner message with any picture as its icon, such as an animal's shop portrait (GI-038).</summary>
internal sealed class IconHudMessage : HUDMessage
{
    private readonly Texture2D Texture;
    private readonly Rectangle Source;

    public IconHudMessage(string message, Texture2D texture, Rectangle source) : base(message)
    {
        this.Texture = texture;
        this.Source = source;
        this.whatType = 0;
        this.noIcon = false;
    }

    public override void draw(SpriteBatch b, int i, ref int heightUsed)
    {
        int before = heightUsed;
        base.draw(b, i, ref heightUsed); // the box and text; type 0 with no subject draws no icon of its own
        if (this.Texture == null)
            return;
        Rectangle safe = Game1.graphics.GraphicsDevice.Viewport.GetTitleSafeArea();
        Vector2 box = new(safe.Left + 16, safe.Bottom - 112 - before - 64);
        if (Game1.isOutdoorMapSmallerThanViewport())
            box.X = System.Math.Max(safe.Left + 16, -Game1.uiViewport.X + 16);
        if (Game1.uiViewport.Width < 1400)
            box.Y -= 48f;
        float scale = System.Math.Min(64f / this.Source.Width, 64f / this.Source.Height);
        Vector2 size = new(this.Source.Width * scale, this.Source.Height * scale);
        b.Draw(this.Texture, box + new Vector2(16f, 16f) + (new Vector2(64f, 64f) - size) / 2f, this.Source, Color.White * this.transparency, 0f, Vector2.Zero, scale, SpriteEffects.None, 1f);
    }

    /// <summary>GI-062: one of the mod's own notification pictures (assets/notifications.png, 32x32 each): 0 Jimothy's pile, 1 Jimothy's treasure, 2 garbage day.</summary>
    public static void Show(string message, int sprite)
    {
        Texture2D texture = Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\Notifications");
        Game1.addHUDMessage(new IconHudMessage(message, texture, new Rectangle(sprite * 32, 0, 32, 32)));
    }
}
