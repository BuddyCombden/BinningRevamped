using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-066: glints that say "something worth having is in here". Ransack targets (Little Thief), cans holding an Uncommon or
/// better item (fainter for lower rarities, tinted by rarity, rising from the can's opening), and the Railroad dumpster after
/// Linus's scene until it's opened. Only what's on screen is drawn; each glint is a couple of rectangles, no textures.
/// </summary>
internal static class Sparkles
{
    /// <summary>Uncommon white, rare iron's pale brown, epic gold, legendary iridium purple.</summary>
    private static readonly Color[] RarityColors = { Color.White, new(255, 252, 240), new(214, 178, 138), new(245, 206, 72), new(176, 118, 238) };
    private static readonly float[] RarityStrength = { 0f, 0.35f, 0.55f, 0.8f, 1f };
    private static readonly int[] RarityCount = { 0, 1, 2, 3, 4 };

    public static void Draw(SpriteBatch batch)
    {
        if (!Context.IsWorldReady || Game1.currentLocation == null || Game1.eventUp)
            return;
        double ms = Game1.currentGameTime.TotalGameTime.TotalMilliseconds;
        GameLocation location = Game1.currentLocation;
        if (ModEntry.Config.CanSparkles)
        {
            Rectangle view = new(Game1.viewport.X - 64, Game1.viewport.Y - 128, Game1.viewport.Width + 128, Game1.viewport.Height + 192);
            foreach (BinInfo info in ModEntry.Bins.CansIn(location.NameOrUniqueName))
            {
                if (!view.Contains(info.X * 64 + 32, info.Y * 64))
                    continue;
                BinState state = ModEntry.Bins.PeekState(info.Id);
                if (state?.Items == null || state.Items.Count == 0)
                    continue;
                int rarity = 0;
                foreach (StoredItem item in state.Items)
                    rarity = Math.Max(rarity, item.Rarity);
                if (rarity >= 1)
                    DrawCan(batch, info, Math.Min(4, rarity), ms);
            }
        }
        if (location.Name == "Railroad" && Game1.player.eventsSeen.Contains(Story.DoorstepEvent) && !Game1.player.mailReceived.Contains(DumpsterCave.OpenedFlag))
        {
            Point at = DumpsterCave.DumpsterTiles[0];
            Rectangle area = new(at.X * 64, (at.Y - 1) * 64 + 12, 128, 64); // the middle row of the dumpster, 3 pixels down
            DrawInArea(batch, area, ms, 9, Color.White, 1f, at.X * 7919 + at.Y, speed: 1.7f); // GI-074: faster and heavier
        }
    }

    /// <summary>
    /// Glints rising from a can's opening: the line between the lid tile and the body tile, a 16x8 ellipse for metal cans and
    /// a 16x8 rectangle for wooden ones.
    /// </summary>
    private static void DrawCan(SpriteBatch batch, BinInfo info, int rarity, double ms)
    {
        int seed = info.X * 73856093 ^ info.Y * 19349663;
        int count = RarityCount[rarity];
        float strength = RarityStrength[rarity];
        Color color = RarityColors[rarity];
        for (int i = 0; i < count; i++)
        {
            int h = (seed * (i + 11)) & 0x7fffffff;
            double period = 1500 + h % 900 - rarity * 120;
            double phase = (ms + h % 3000) % period / period;
            if (phase > 0.75)
                continue;
            float t = (float)(phase / 0.75);
            // a point in the opening, the same one for this glint's whole rise
            double cycle = Math.Floor((ms + h % 3000) / period);
            int r = (int)((h ^ (int)cycle * 2654435761u) & 0x7fffffff);
            float u = (r % 1000) / 1000f * 2f - 1f, v = (r / 1000 % 1000) / 1000f * 2f - 1f;
            if (info.Style == 0 && u * u + v * v > 1f)
            {
                float len = MathF.Sqrt(u * u + v * v);
                u /= len;
                v /= len;
            }
            float x = info.X * 64 + 32 + u * 28f;
            float y = info.Y * 64 + v * 14f - t * 36f;
            float alpha = MathF.Sin(t * MathF.PI) * strength;
            Glint(batch, new Vector2(x, y), color, alpha, big: i == 0 && rarity >= 3 && t > 0.3f && t < 0.6f);
        }
    }

    private static void DrawInArea(SpriteBatch batch, Rectangle area, double ms, int count, Color color, float strength, int seed, float speed = 1f)
    {
        for (int i = 0; i < count; i++)
        {
            int h = (seed * (i + 5) * 40503) & 0x7fffffff;
            double period = (1800 + h % 1100) / Math.Max(0.1f, speed);
            double phase = (ms + h % 4000) % period / period;
            if (phase > 0.7)
                continue;
            float t = (float)(phase / 0.7);
            double cycle = Math.Floor((ms + h % 4000) / period);
            int r = (int)((h ^ (int)cycle * 2654435761u) & 0x7fffffff);
            float x = area.X + r % Math.Max(1, area.Width);
            float y = area.Y + (r / 997) % Math.Max(1, area.Height) - t * 20f;
            Glint(batch, new Vector2(x, y), color, MathF.Sin(t * MathF.PI) * strength, big: i % 3 == 0 && t > 0.3f && t < 0.6f);
        }
    }

    private static void Glint(SpriteBatch batch, Vector2 world, Color color, float alpha, bool big)
    {
        Vector2 screen = Game1.GlobalToLocal(Game1.viewport, world);
        if (big)
        {
            batch.Draw(Game1.staminaRect, new Rectangle((int)screen.X - 1, (int)screen.Y - 4, 2, 10), color * alpha);
            batch.Draw(Game1.staminaRect, new Rectangle((int)screen.X - 4, (int)screen.Y - 1, 10, 2), color * alpha);
        }
        else
            batch.Draw(Game1.staminaRect, new Rectangle((int)screen.X - 2, (int)screen.Y - 2, 4, 4), color * alpha);
    }

    /// <summary>GI-027: a few specks of dust drifting up from a ransack container now and then, with the odd glint; fades with <paramref name="fade"/>.</summary>
    public static void DrawMotes(SpriteBatch batch, Point tile, double ms, float fade) => DrawMotes(batch, new Vector2(tile.X, tile.Y), ms, fade);

    /// <summary>The same motes from a spot that can sit between tiles.</summary>
    public static void DrawMotes(SpriteBatch batch, Vector2 tile, double ms, float fade)
    {
        int seed = (int)MathF.Round(tile.X) * 73856093 ^ (int)MathF.Round(tile.Y) * 19349663;
        for (int i = 0; i < 3; i++)
        {
            int h = seed * (i + 7) & 0x7fffffff;
            double period = 2600 + h % 1400;
            double phase = (ms + h % 5000) % period / period; // 0..1 over one rise
            if (phase > 0.7)
                continue; // a rest between specks keeps it quiet
            float t = (float)(phase / 0.7);
            float alpha = MathF.Sin(t * MathF.PI) * 0.55f * fade;
            float x = tile.X * 64f + 12 + h % 40 + MathF.Sin(t * 6f + i) * 4f;
            float y = tile.Y * 64 + 40 - t * 44f;
            Vector2 screen = Game1.GlobalToLocal(Game1.viewport, new Vector2(x, y));
            bool glint = i == 0 && t > 0.35f && t < 0.6f && h % 3 == 0;
            Color color = glint ? new Color(255, 250, 215) : new Color(232, 214, 170);
            int size = glint ? 8 : 4;
            batch.Draw(Game1.staminaRect, new Rectangle((int)screen.X, (int)screen.Y, size / (glint ? 4 : 1), size), color * alpha);
            if (glint)
                batch.Draw(Game1.staminaRect, new Rectangle((int)screen.X - 3, (int)screen.Y + 3, 8, 2), color * alpha);
        }
    }
}
