using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI.Events;
using StardewValley;
using SObject = StardewValley.Object;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-033: the Trash Bin and Wooden Trash Bin (Bin Addict recipes) are personal cans. Placed outdoors they work like a world can: filled
/// each time block from the generic pools (no place themes), up to the usual 5 items, upgradable with modules. Searching your own can
/// makes no noise and nobody minds. On the farm they fill more slowly.
/// </summary>
internal static class PersonalCans
{
    public const string Source = "Personal";

    public static bool IsPersonal(Item item) =>
        item is SObject { bigCraftable.Value: true } && (item.ItemId == ItemManager.ItemId("TrashBin") || item.ItemId == ItemManager.ItemId("WoodenTrashBin"));

    public static string IdFor(GameLocation location, Vector2 tile) => $"{ModEntry.ModId}_Personal_{location.NameOrUniqueName}_{(int)tile.X}_{(int)tile.Y}";

    public static void OnObjectListChanged(ObjectListChangedEventArgs e)
    {
        foreach (var pair in e.Removed.Where(p => IsPersonal(p.Value)))
        {
            ModEntry.Bins.RemoveKnown(IdFor(e.Location, pair.Key));
            ModEntry.Bins.EmptyRemovedCan(e.Location, IdFor(e.Location, pair.Key), pair.Key);
        }
        foreach (var pair in e.Added.Where(p => IsPersonal(p.Value)))
            Add(e.Location, pair.Key, pair.Value);
    }

    /// <summary>Add a placed personal can to the known cans (only on maps where cans are allowed, D-047).</summary>
    public static void Add(GameLocation location, Vector2 tile, SObject can)
    {
        if (!ModEntry.Bins.CansAllowed(location))
            return;
        string id = IdFor(location, tile);
        ModEntry.Bins.AddKnown(new BinInfo
        {
            Id = id,
            Location = location.NameOrUniqueName,
            X = (int)tile.X,
            Y = (int)tile.Y,
            NativeTier = Tier.Default,
            Themes = new List<string>(),
            Region = ModEntry.Bins.GetRegion(location.NameOrUniqueName),
            Source = Source,
            Style = can.ItemId == ItemManager.ItemId("WoodenTrashBin") ? 1 : 0
        });
    }

    /// <summary>The personal can at or just below a clicked tile (they stand two tiles tall).</summary>
    public static bool TryFind(GameLocation location, Vector2 clicked, out Vector2 tile)
    {
        foreach (Vector2 at in new[] { clicked, clicked + new Vector2(0, 1) })
        {
            if (location.objects.TryGetValue(at, out SObject obj) && IsPersonal(obj))
            {
                tile = at;
                return true;
            }
        }
        tile = default;
        return false;
    }

    /*********
    ** GI-063: drawn like every other can, and a limit per map
    *********/
    /// <summary>Draw a placed personal can with the shared can art (style, fullness, band, fitted modules, open lid) instead of its item sprite.</summary>
    public static bool Draw_Prefix(SObject __instance, SpriteBatch spriteBatch, int x, int y, float alpha)
    {
        try
        {
            if (!IsPersonal(__instance) || __instance.Location == null || !ModEntry.Bins.Known.TryGetValue(IdFor(__instance.Location, new Vector2(x, y)), out BinInfo info))
                return true;
            int look = ModEntry.Bins.GetLook(info);
            Texture2D texture = Game1.content.Load<Texture2D>(CanArt.TilesAsset(CanArt.Seasons[CanArt.SeasonFor(__instance.Location)]));
            int lid = CanArt.LidTile(look);
            Rectangle source = new(lid % CanArt.Columns * 16, lid / CanArt.Columns * 16, 16, 32);
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, new Vector2(x * 64, y * 64 - 64));
            float depth = Math.Max(0f, ((y + 1) * 64 - 24) / 10000f) + x * 1E-05f;
            spriteBatch.Draw(texture, at, source, Color.White * alpha, 0f, Vector2.Zero, 4f, SpriteEffects.None, depth);
            return false;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>GI-065 / D-047: crafted cans follow the same map rules as every can, and no more than MaxCraftedCansPerMap on one map.</summary>
    public static bool PlacementAction_Prefix(SObject __instance, GameLocation location, ref bool __result)
    {
        try
        {
            if (!IsPersonal(__instance) || location == null)
                return true;
            BinManager.CanRule rule = ModEntry.Bins.RuleFor(location);
            if (rule != BinManager.CanRule.Allowed)
            {
                Game1.showRedMessage(ModEntry.I18n.Get($"personal.refused.{rule.ToString().ToLowerInvariant()}"));
                __result = false;
                return false;
            }
            int limit = Math.Max(1, ModEntry.Config.MaxCraftedCansPerMap);
            if (location.objects.Values.Count(IsPersonal) < limit)
                return true;
            Game1.showRedMessage(ModEntry.I18n.Get("personal.limit", new { count = limit }));
            __result = false;
            return false;
        }
        catch
        {
            return true;
        }
    }
}
