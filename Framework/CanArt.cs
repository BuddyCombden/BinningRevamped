using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>Stacks the can art (trash_cans_and_lids.png and trash_can_tier_bands.png) into the textures the game draws from (GI-003, GI-078).</summary>
/// <remarks>
/// <para>trash_cans_and_lids.png (240x384): 15 columns of 16px = metal, vanilla wood, earthy wood, each spring, summer, fall, winter,
/// snow-covered winter. Rows 1-16 (16x16) are the lid frames: 15 flat on the can, counting down tips it backwards through a full flip,
/// 16 leads back to 15. Below them four 16x32 cans: empty, filling, full, overflowing.</para>
/// <para>trash_can_tier_bands.png (240x288), same columns: rows 1-6 (16x16) the handle for copper to prismatic, drawn for frames 13 and 15
/// (1px lower on 14 and 16, flipped upside down on 1, 3 and 4, flipped and 1px lower on 2); then six 16x32 bands, copper to prismatic.</para>
/// <para>Wood uses the earthy columns when Earthy Recolour is installed (like the dumpster). Two textures are built per season:
/// tiles ("{season}_cans"): every look as a 16x32 cell, 32 cells per row, used as a map tilesheet; and
/// parts ("{season}_canparts"): every lid frame with every handle, snowy or not, for the lid sprites.</para>
/// </remarks>
internal static class CanArt
{
    public static readonly string[] Seasons = { "spring", "summer", "fall", "winter" };
    public const int Columns = 32;
    /// <summary>Looks: snow x style x fullness x band x handle (closed), then snow x style x fullness x band (open).</summary>
    public const int ClosedCount = 2 * 2 * 4 * 7 * 7;
    public const int OpenCount = 2 * 2 * 4 * 7;
    public const int Rows = (ClosedCount + OpenCount + Columns - 1) / Columns;

    /// <summary>Lid frames (1-based, as on the sheet).</summary>
    public const int FrameFlat = 15, FrameSlight = 14, FrameTipped = 13, FrameBeside = 14, FrameCount = 16;
    /// <summary>The lid frame a closed can shows for its fullness (GI-078 section 5): empty 15, filling 14, full and overflowing 13.</summary>
    public static int RestFrame(int fullness) => fullness <= 0 ? FrameFlat : fullness == 1 ? FrameSlight : FrameTipped;
    /// <summary>How far down the 16x32 can cell the lid cell sits for a frame resting on the can (frame 15: 4px, the user's fit).</summary>
    public static int SeatOffset(int frame) => frame == FrameTipped ? 2 : 4;

    public static int Look(int style, int fullness, Tier band, Tier handle, bool open, bool snow = false)
    {
        int head = (snow ? 2 : 0) + Math.Clamp(style, 0, 1);
        return open ? ClosedCount + (head * 4 + fullness) * 7 + (int)band : ((head * 4 + fullness) * 7 + (int)band) * 7 + (int)handle;
    }
    public static int LidTile(int look) => look / Columns * (Columns * 2) + look % Columns;
    public static int BodyTile(int look) => LidTile(look) + Columns;
    public static Rectangle LookSource(int look) => new(look % Columns * 16, look / Columns * 32, 16, 32);

    /// <summary>A lid frame (1-16) with its handle in the parts texture.</summary>
    public static Rectangle PartLid(int style, Tier handle, int frame, bool snow = false)
        => new((((snow ? 2 : 0) + Math.Clamp(style, 0, 1)) * 7 + (int)handle) * 16, (Math.Clamp(frame, 1, FrameCount) - 1) * 16, 16, 16);

    /// <summary>Where a lid sprite's top-left goes when it sits on the can at this tile.</summary>
    public static Vector2 SeatPosition(Vector2 tile, int frame) => tile * 64f + new Vector2(0f, (SeatOffset(frame) - 16) * 4f);

    public static string TilesAsset(string season) => $"Mods/{ModEntry.ModId}/{season}_cans";
    /// <summary>The season a location's tilesheets follow: indoors and the Desert never change.</summary>
    public static int SeasonFor(GameLocation location) => location != null && location.IsOutdoors && location.Name != "Desert" ? location.GetSeasonIndex() : 0;
    public static string PartsAsset(GameLocation location) => $"Mods\\{ModEntry.ModId}\\{Seasons[SeasonFor(location)]}_canparts";
    /// <summary>Snow only shows on a winter map (GI-078 section 4).</summary>
    public static bool SnowShows(GameLocation location) => SeasonFor(location) == 3;

    public static bool Earthy(IModHelper helper) => helper.ModRegistry.IsLoaded("DaisyNiko.EarthyRecolour");

    private sealed class Sheet
    {
        public Color[] Data;
        public int Width, Height;
    }

    private static Sheet Load(IModHelper helper, string name)
    {
        Texture2D texture = helper.ModContent.Load<Texture2D>($"assets/{name}.png");
        Sheet sheet = new() { Width = texture.Width, Height = texture.Height, Data = new Color[texture.Width * texture.Height] };
        texture.GetData(sheet.Data);
        return sheet;
    }

    /// <summary>Alpha-blend a rectangle of a source sheet onto the target (both premultiplied), optionally flipped upside down.</summary>
    private static void Blit(Sheet source, Rectangle from, Color[] target, int targetWidth, int targetHeight, int toX, int toY, bool flipV = false)
    {
        for (int y = 0; y < from.Height; y++)
        {
            for (int x = 0; x < from.Width; x++)
            {
                int sx = from.X + x, sy = from.Y + (flipV ? from.Height - 1 - y : y);
                if (sx < 0 || sy < 0 || sx >= source.Width || sy >= source.Height)
                    continue;
                int tx = toX + x, ty = toY + y;
                if (tx < 0 || ty < 0 || tx >= targetWidth || ty >= targetHeight)
                    continue;
                Color src = source.Data[sy * source.Width + sx];
                if (src.A == 0)
                    continue;
                int index = ty * targetWidth + tx;
                Color dst = target[index];
                float keep = 1f - src.A / 255f;
                target[index] = new Color((byte)Math.Min(255, src.R + dst.R * keep), (byte)Math.Min(255, src.G + dst.G * keep), (byte)Math.Min(255, src.B + dst.B * keep), (byte)Math.Min(255, src.A + dst.A * keep));
            }
        }
    }

    /// <summary>The sheet column for a style in a season: metal 0-4, wood 5-9 (vanilla) or 10-14 (earthy); the fifth column of each is snow.</summary>
    private static int Column(int style, int season, bool snow, bool earthy) => (style == 0 ? 0 : earthy ? 10 : 5) + (snow && season == 3 ? 4 : season);

    /// <summary>Draw one lid frame with its handle into the target.</summary>
    private static void DrawLid(Sheet cans, Sheet tiers, int column, int frame, Tier handle, Color[] target, int width, int height, int toX, int toY)
    {
        Blit(cans, new Rectangle(column * 16, (frame - 1) * 16, 16, 16), target, width, height, toX, toY);
        if (handle == Tier.Default)
            return;
        (bool show, bool flip, int shift) = frame switch
        {
            13 or 15 => (true, false, 0),
            14 or 16 => (true, false, 1),
            1 or 3 or 4 => (true, true, 0),
            2 => (true, true, 1),
            _ => (false, false, 0) // the underside faces us: no handle
        };
        if (show)
            Blit(tiers, new Rectangle(column * 16, ((int)handle - 1) * 16, 16, 16), target, width, height, toX, toY + shift, flip);
    }

    public static Texture2D Build(IModHelper helper, int season, bool parts)
    {
        Sheet cans = Load(helper, "trash_cans_and_lids");
        Sheet tiers = Load(helper, "trash_can_tier_bands");
        Color[] data = Compose(cans, tiers, season, parts, Earthy(helper), out int width, out int height);
        Texture2D result = new(Game1.graphics.GraphicsDevice, width, height);
        result.SetData(data);
        return result;
    }

    /// <summary>Build the pixels from raw sheet data (no game needed: tools/ArtCheck renders these to check the art outside the game).</summary>
    internal static Color[] Compose(Color[] cansData, int cansWidth, int cansHeight, Color[] tiersData, int tiersWidth, int tiersHeight, int season, bool parts, bool earthy, out int width, out int height)
        => Compose(new Sheet { Data = cansData, Width = cansWidth, Height = cansHeight }, new Sheet { Data = tiersData, Width = tiersWidth, Height = tiersHeight }, season, parts, earthy, out width, out height);

    private static Color[] Compose(Sheet cans, Sheet tiers, int season, bool parts, bool earthy, out int width, out int height)
    {
        width = parts ? 4 * 7 * 16 : Columns * 16;
        height = parts ? FrameCount * 16 : Rows * 32;
        Color[] data = new Color[width * height];
        for (int snow = 0; snow < 2; snow++)
        {
            for (int s = 0; s < 2; s++)
            {
                int column = Column(s, season, snow == 1, earthy);
                if (parts)
                {
                    for (int h = 0; h < 7; h++)
                    {
                        for (int frame = 1; frame <= FrameCount; frame++)
                        {
                            Rectangle to = PartLid(s, (Tier)h, frame, snow == 1);
                            DrawLid(cans, tiers, column, frame, (Tier)h, data, width, height, to.X, to.Y);
                        }
                    }
                    continue;
                }
                for (int f = 0; f < 4; f++)
                {
                    for (int b = 0; b < 7; b++)
                    {
                        for (int h = -1; h < 7; h++) // -1 = open
                        {
                            int look = Look(s, f, (Tier)b, (Tier)Math.Max(0, h), open: h < 0, snow: snow == 1);
                            int cx = look % Columns * 16, cy = look / Columns * 32;
                            Blit(cans, new Rectangle(column * 16, 256 + f * 32, 16, 32), data, width, height, cx, cy);
                            if (b > 0)
                                Blit(tiers, new Rectangle(column * 16, 96 + (b - 1) * 32, 16, 32), data, width, height, cx, cy);
                            if (h < 0)
                                continue;
                            int frame = RestFrame(f);
                            DrawLid(cans, tiers, column, frame, (Tier)h, data, width, height, cx, cy + SeatOffset(frame));
                        }
                    }
                }
            }
        }
        return data;
    }
}
