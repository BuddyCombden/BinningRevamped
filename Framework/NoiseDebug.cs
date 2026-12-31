using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using xTile.Layers;

namespace BinningRevamped.Framework;

/// <summary>GI-013: translucent squares over every tile the noise would reach from the can you are next to or pointing at. Hidden while a wave is playing.</summary>
internal static class NoiseDebug
{
    private static readonly PerScreen<string> CachedKeyScreens = new();
    private static string CachedKey { get => CachedKeyScreens.Value; set => CachedKeyScreens.Value = value; }
    private static readonly PerScreen<List<Vector2>> CachedTilesScreens = new(() => new());
    private static List<Vector2> CachedTiles => CachedTilesScreens.Value;

    public static void Draw(SpriteBatch batch)
    {
        if (!ModEntry.Config.ShowNoiseDebug || !Context.IsPlayerFree)
            return;
        if ((Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0) < ModEntry.Bins.DebugHiddenUntil)
            return;
        GameLocation location = Game1.currentLocation;
        Layer buildings = location?.Map?.GetLayer("Buildings");
        if (buildings == null)
            return;

        // the can under the cursor (or its lid), else the one the player is facing
        Vector2? can = null;
        foreach (Vector2 probe in new[] { Game1.currentCursorTile, Game1.currentCursorTile + new Vector2(0, 1), Game1.player.GetGrabTile() })
        {
            int x = (int)probe.X, y = (int)probe.Y;
            if (x >= 0 && y >= 0 && x < buildings.LayerWidth && y < buildings.LayerHeight && BinManager.GetCanId(buildings.Tiles[x, y]) != null)
            {
                can = new Vector2(x, y);
                break;
            }
        }
        if (can == null)
            return;

        string id = BinManager.GetCanId(buildings.Tiles[(int)can.Value.X, (int)can.Value.Y]);
        Tier tier = ModEntry.Bins.Known.TryGetValue(id, out BinInfo info) ? ModEntry.Bins.EffectiveTier(info) : Tier.Default;
        int radius = ModEntry.Detection.GetNoiseRadius(tier, Game1.player);
        string key = $"{location.NameOrUniqueName}|{id}|{radius}|{ModEntry.Config.LineOfSight}|{ModEntry.Config.WallThickness}";
        if (key != CachedKey)
        {
            CachedKey = key;
            CachedTiles.Clear();
            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dy = -radius; dy <= radius; dy++)
                {
                    Vector2 tile = can.Value + new Vector2(dx, dy);
                    if ((dx != 0 || dy != 0) && location.isTileOnMap(tile) && ModEntry.Detection.CanHear(location, can.Value, tile, radius))
                        CachedTiles.Add(tile);
                }
            }
        }

        Color fill = new Color(255, 214, 90) * 0.22f;
        foreach (Vector2 tile in CachedTiles)
        {
            Vector2 screen = Game1.GlobalToLocal(Game1.viewport, tile * 64f);
            batch.Draw(Game1.staminaRect, new Rectangle((int)screen.X + 2, (int)screen.Y + 2, 60, 60), fill);
        }
        // villagers who would hear it get a red square
        foreach (NPC npc in ModEntry.Detection.GetListeners(location, can.Value, radius))
        {
            Vector2 screen = Game1.GlobalToLocal(Game1.viewport, npc.Tile * 64f);
            batch.Draw(Game1.staminaRect, new Rectangle((int)screen.X + 2, (int)screen.Y + 2, 60, 60), new Color(240, 70, 60) * 0.45f);
        }
    }
}
