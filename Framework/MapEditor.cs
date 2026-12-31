using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using xTile;
using xTile.Dimensions;
using xTile.Layers;
using xTile.Tiles;

namespace BinningRevamped.Framework;

/// <summary>Puts this mod's cans on the maps and keeps every can's two tiles showing its current look: style, fullness, base-tier band, effective-tier handle, lid on or off.</summary>
internal sealed class MapEditor
{
    private const string SheetId = "z_BinningRevamped_cans";

    private readonly IModHelper Helper;
    private readonly IMonitor Monitor;

    public MapEditor(IModHelper helper, IMonitor monitor)
    {
        this.Helper = helper;
        this.Monitor = monitor;
    }

    /// <summary>bins.json rows by map asset, so each of the game's map loads is one lookup.</summary>
    private Dictionary<string, List<BinPlacement>> ByAsset;
    private static readonly List<BinPlacement> NoRows = new();

    /// <summary>BR-081: cans that couldn't be placed this session because something else stands on their tile.</summary>
    public static readonly HashSet<string> LeftOut = new();
    /// <summary>Cans that took the tile of another mod's decoration this session (2026-12-27), with what they replaced.</summary>
    public static readonly HashSet<string> Replaced = new();

    /// <summary>
    /// Whether the tile in a can's spot looks like a lone decoration (a pot, barrel, crate) rather than part of a structure:
    /// no properties (no action, door or warp), nothing above it on the Buildings layer (walls, buildings and cliffs stack
    /// upward; a decoration's top is on the Front layer), and not in the middle of a row (fences and walls have neighbours on both sides).
    /// </summary>
    private static bool IsDecoration(Layer buildings, Tile tile, int x, int y)
    {
        if (tile == null || tile.Properties.Count > 0 || tile.TileIndexProperties.Count > 0)
            return false;
        Tile At(int tx, int ty) => tx >= 0 && ty >= 0 && tx < buildings.LayerWidth && ty < buildings.LayerHeight ? buildings.Tiles[tx, ty] : null;
        if (At(x, y - 1) != null)
            return false;
        return At(x - 1, y) == null || At(x + 1, y) == null;
    }

    public void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (e.DataType != typeof(Map))
            return;
        this.ByAsset ??= ModEntry.Bins.Placements.Where(p => p.Asset != null)
            .GroupBy(p => StardewModdingAPI.Utilities.PathUtilities.NormalizeAssetName(p.Asset), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p.Key, p => p.ToList(), StringComparer.OrdinalIgnoreCase);
        List<BinPlacement> placements = this.ByAsset.TryGetValue(e.NameWithoutLocale.Name, out var rows) ? rows : NoRows;
        string assetName = e.NameWithoutLocale.Name;
        e.Edit(asset => this.Apply(asset.AsMap().Data, placements, assetName), AssetEditPriority.Late);
    }

    private void Apply(Map map, List<BinPlacement> placements, string assetName)
    {
        Layer buildings = map.GetLayer("Buildings");
        Layer front = map.GetLayer("Front");
        if (buildings == null || front == null)
            return;

        foreach (BinPlacement placement in placements)
        {
            if (placement.X < 0 || placement.Y < 1 || placement.X >= buildings.LayerWidth || placement.Y >= buildings.LayerHeight)
            {
                this.Monitor.LogOnce($"Left out can '{placement.Id}': ({placement.X}, {placement.Y}) is outside {assetName}.", LogLevel.Warn);
                continue;
            }
            Tile existing = buildings.Tiles[placement.X, placement.Y];
            string existingCan = BinManager.GetCanId(existing, out string external);

            // B3: a removed base-map can: its action goes, and so do its two tiles
            if (placement.Removed)
            {
                if (existingCan == null || external != null)
                {
                    this.Monitor.LogOnce($"Removed can '{placement.Id}': no can at ({placement.X}, {placement.Y}) in {assetName}.", LogLevel.Trace);
                    continue;
                }
                buildings.Tiles[placement.X, placement.Y] = null;
                Tile lid = front.Tiles[placement.X, placement.Y - 1];
                if (lid != null && (lid.TileSheet == existing.TileSheet || lid.TileSheet?.Id == SheetId))
                    front.Tiles[placement.X, placement.Y - 1] = null;
                continue;
            }

            // B3 / D-046: a changed base-map can keeps the game's id; its tiles are redrawn only when the row sets a style or a tier
            if (placement.Override)
            {
                if (existingCan == null)
                {
                    this.Monitor.LogOnce($"Changed can '{placement.Id}': no can at ({placement.X}, {placement.Y}) in {assetName}; its settings are skipped.", LogLevel.Trace);
                    continue;
                }
                Tier rowTier = TierExtensions.Parse(placement.Tier);
                if (external != null || (placement.Style == null && rowTier == Tier.Default))
                    continue; // B7: another mod's own art is never redrawn
                string action = existing.Properties.TryGetValue("Action", out var a1) ? a1?.ToString() : existing.TileIndexProperties.TryGetValue("Action", out var a2) ? a2?.ToString() : $"Garbage {existingCan}";
                this.DrawCan(map, buildings, front, placement.X, placement.Y, BinManager.StyleOf(placement.Style), rowTier, action);
                continue;
            }

            string id = BinManager.FullId(placement);
            if (existing != null && existingCan != null && existingCan != id)
            {
                if (external != null)
                    continue; // B7: never take over another mod's own cans
                // GI-032: a can is already there (an older copy of the same can, or another mod's): it becomes ours
                this.Monitor.Log($"Took over the can at ({placement.X}, {placement.Y}) in {assetName} as '{placement.Id}' (it was '{existingCan}').", LogLevel.Trace);
            }
            else if (existing != null && existingCan == null
                && (ModEntry.Config.CansThatReplaceTiles?.Contains(placement.Id, StringComparer.OrdinalIgnoreCase) == true
                    || (ModEntry.Config.CansReplaceDecorations && IsDecoration(buildings, existing, placement.X, placement.Y))))
            {
                // 2026-12-27: this can may take the spot of a decoration another mod put there (SVE's pot by Robin's garage);
                // the decoration's own top piece on the Front layer goes with it
                Tile above = front.Tiles[placement.X, placement.Y - 1], over = front.Tiles[placement.X, placement.Y];
                if (over != null && over.TileSheet == existing.TileSheet)
                    front.Tiles[placement.X, placement.Y] = null;
                string what = $"tile {existing.TileSheet?.Id}:{existing.TileIndex}" + (above != null ? $" and the Front tile {above.TileSheet?.Id}:{above.TileIndex} above it" : "");
                Replaced.Add($"{placement.Id} at ({placement.X}, {placement.Y}) in {assetName}: {what}");
                this.Monitor.LogOnce($"Can '{placement.Id}' replaced {what} at ({placement.X}, {placement.Y}) in {assetName} (another mod's decoration).", LogLevel.Info);
            }
            else if (existing != null && existingCan == null)
            {
                LeftOut.Add($"{placement.Id} at ({placement.X}, {placement.Y}) in {assetName}");
                // GI-017: harmless, so say it once per session and quietly
                this.Monitor.LogOnce($"Left out can '{placement.Id}': tile ({placement.X}, {placement.Y}) in {assetName} is used by something else (another mod changed this map). Nothing is broken; that one can just isn't placed.", LogLevel.Info);
                continue;
            }
            this.DrawCan(map, buildings, front, placement.X, placement.Y, BinManager.StyleOf(placement.Style), TierExtensions.Parse(placement.Tier), $"Garbage {id}");
        }

        // maps that already have cans get the sheet too, so their looks can change in play without reloading anything
        if (map.GetTileSheet(SheetId) == null && HasCan(buildings))
            EnsureSheet(map, null);
    }

    private void DrawCan(Map map, Layer buildings, Layer front, int x, int y, int style, Tier tier, string action)
    {
        int look = CanArt.Look(style, 0, tier, tier, open: false);
        TileSheet sheet = EnsureSheet(map, null);
        buildings.Tiles[x, y] = new StaticTile(buildings, sheet, BlendMode.Alpha, CanArt.BodyTile(look));
        buildings.Tiles[x, y].Properties["Action"] = action;
        front.Tiles[x, y - 1] = new StaticTile(front, sheet, BlendMode.Alpha, CanArt.LidTile(look));
    }

    private static bool HasCan(Layer buildings)
    {
        for (int y = 0; y < buildings.LayerHeight; y++)
        {
            for (int x = 0; x < buildings.LayerWidth; x++)
            {
                if (BinManager.GetCanId(buildings.Tiles[x, y]) != null)
                    return true;
            }
        }
        return false;
    }

    /// <summary>Get the can tilesheet on a map, adding it if needed. Pass the location when adding to a map that is already in play.</summary>
    internal static TileSheet EnsureSheet(Map map, GameLocation live)
    {
        TileSheet sheet = map.GetTileSheet(SheetId);
        if (sheet != null)
            return sheet;
        string season = CanArt.Seasons[CanArt.SeasonFor(live)];
        sheet = new TileSheet(SheetId, map, CanArt.TilesAsset(season), new Size(CanArt.Columns, CanArt.Rows * 2), new Size(16, 16));
        map.AddTileSheet(sheet);
        if (live != null)
            map.LoadTileSheets(Game1.mapDisplayDevice);
        return sheet;
    }

    /// <summary>Whether a can's art may be replaced: ours, or the standard town can (two stacked tiles from a town sheet). Other mods' custom-looking bins keep their art.</summary>
    private static bool CanReskin(Tile body, Tile lid)
    {
        if (body == null)
            return false;
        if (body.TileSheet.Id == SheetId)
            return true;
        if (ModEntry.Config.ReskinAllCans || BinManager.IsOldBinningArt(body))
            return true; // GI-032: the original Binning Skill's cans are ours
        return lid != null && lid.TileSheet == body.TileSheet && body.TileIndex == 78 && lid.TileIndex == 46
            && body.TileSheet.ImageSource.Contains("town", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>D-034: whether the can at this tile is drawn with art we can replace (else another mod's own art).</summary>
    public static bool HasReplaceableArt(GameLocation location, int x, int y)
    {
        Layer buildings = location?.Map?.GetLayer("Buildings");
        Layer front = location?.Map?.GetLayer("Front");
        if (buildings == null || x < 0 || y < 0 || x >= buildings.LayerWidth || y >= buildings.LayerHeight)
            return false;
        Tile lid = front != null && y > 0 ? front.Tiles[x, y - 1] : null;
        return CanReskin(buildings.Tiles[x, y], lid);
    }

    /// <summary>Whether a can is currently drawn with this mod's art (so effects built from that art fit it).</summary>
    public bool UsesOurArt(GameLocation location, BinInfo info)
    {
        Layer buildings = location?.Map?.GetLayer("Buildings");
        if (buildings == null || info.X < 0 || info.Y < 0 || info.X >= buildings.LayerWidth || info.Y >= buildings.LayerHeight)
            return false;
        return buildings.Tiles[info.X, info.Y]?.TileSheet?.Id == SheetId;
    }

    /// <summary>Make every can in a location show its current look.</summary>
    public void RefreshVisuals(GameLocation location)
    {
        Map map = location?.Map;
        Layer buildings = map?.GetLayer("Buildings");
        Layer front = map?.GetLayer("Front");
        if (buildings == null || front == null)
            return;
        string name = location.NameOrUniqueName;
        try
        {
            foreach (BinInfo info in ModEntry.Bins.CansIn(name))
            {
                if (info.Y < 1 || info.X >= buildings.LayerWidth || info.Y >= buildings.LayerHeight)
                    continue;
                if (info.External != null)
                {
                    this.RefreshExternal(map, front, info);
                    continue;
                }
                Tile body = buildings.Tiles[info.X, info.Y];
                Tile lid = front.Tiles[info.X, info.Y - 1];
                if (BinManager.GetCanId(body) == null || !CanReskin(body, lid))
                    continue;
                int look = ModEntry.Bins.GetLook(info);
                TileSheet sheet = EnsureSheet(map, location);
                if (body.TileSheet != sheet || body.TileIndex != CanArt.BodyTile(look))
                {
                    StaticTile replacement = new(buildings, sheet, BlendMode.Alpha, CanArt.BodyTile(look));
                    foreach (var pair in body.Properties)
                        replacement.Properties[pair.Key] = pair.Value;
                    if (!replacement.Properties.ContainsKey("Action") && body.TileIndexProperties.TryGetValue("Action", out var action))
                        replacement.Properties["Action"] = action; // the action may have lived on the tilesheet index
                    if (!replacement.Properties.ContainsKey("Action"))
                        replacement.Properties["Action"] = $"Garbage {info.Id}";
                    buildings.Tiles[info.X, info.Y] = replacement;
                }
                if (lid == null || lid.TileSheet != sheet || lid.TileIndex != CanArt.LidTile(look))
                    front.Tiles[info.X, info.Y - 1] = new StaticTile(front, sheet, BlendMode.Alpha, CanArt.LidTile(look));
                if (location == Game1.currentLocation)
                    ModEntry.Bins.UpdateLean(location, info);
            }
        }
        catch (Exception ex)
        {
            this.Monitor.LogOnce($"Couldn't update the can art in {name}: {ex.Message}", LogLevel.Warn);
        }
    }

    /// <summary>
    /// B7: Central Station's cans keep its art; only the tile index changes between clean (596 over 616) and dirty (597 over 617)
    /// while the can is full or overflowing. The sheet is left alone, so its recolours keep working.
    /// </summary>
    private void RefreshExternal(Map map, Layer front, BinInfo info)
    {
        if (info.External != "CentralStation")
            return;
        bool dirty = ModEntry.Bins.GetFullness(info, ModEntry.Bins.PeekState(info.Id)) >= 2;
        Swap(front.Tiles[info.X, info.Y - 1], 596, 597, dirty);
        foreach (string layerId in new[] { "Buildings", "Back2", "Front" })
        {
            Tile bottom = map.GetLayer(layerId)?.Tiles[info.X, info.Y];
            if (bottom is StaticTile && bottom.TileSheet?.ImageSource?.Contains("CentralStation", StringComparison.OrdinalIgnoreCase) == true && (bottom.TileIndex == 616 || bottom.TileIndex == 617))
            {
                Swap(bottom, 616, 617, dirty);
                break;
            }
        }

        static void Swap(Tile tile, int clean, int full, bool isDirty)
        {
            if (tile is StaticTile stat && (stat.TileIndex == clean || stat.TileIndex == full) && stat.TileSheet?.ImageSource?.Contains("CentralStation", StringComparison.OrdinalIgnoreCase) == true)
                stat.TileIndex = isDirty ? full : clean;
        }
    }
}
