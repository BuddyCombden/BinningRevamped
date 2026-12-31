using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.FarmAnimals;
using StardewValley.Objects;
using SObject = StardewValley.Object;

namespace BinningRevamped.Framework;

/// <summary>D-010: when a Jimothy makes produce, it raids one town can. The loot either improves its deluxe chance or comes home as a second piece of produce.</summary>
internal static class JimothyIntegration
{
    private sealed class Raid
    {
        public FarmAnimal Animal;
        public BinInfo Can;
    }

    private static Raid Current;
    private static bool Resolving;

    private static bool IsJimothy(FarmAnimal animal) => animal?.type.Value?.Contains("Jimothy", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>What lay on the floor before the animal's night, to tell what it made.</summary>
    private static HashSet<Vector2> ObjectsBefore;

    public static void DayUpdate_Prefix(FarmAnimal __instance, GameLocation environment)
    {
        Current = null;
        ObjectsBefore = null;
        try
        {
            if (IsJimothy(__instance) && environment != null)
                ObjectsBefore = new HashSet<Vector2>(environment.objects.Keys);
            if (ModEntry.Config.JimothyIntegration && Context.IsMainPlayer && IsJimothy(__instance) && __instance.isAdult() && __instance.home != null)
                Current = new Raid { Animal = __instance };
        }
        catch (Exception ex) { ModEntry.Log($"Jimothy prefix failed:\n{ex}", LogLevel.Trace); }
    }

    /// <summary>Runs only when the animal is actually producing today: it picks the town can it will raid tonight.</summary>
    public static void GetProduceID_Postfix(FarmAnimal __instance, Random r, bool deluxe, ref string __result)
    {
        if (Resolving || Current == null || Current.Animal != __instance || Current.Can != null || __result == null)
            return;
        try
        {
            // GI-068: the farm's loot region, then that region's target map; a random can there (no crafted cans)
            string town = ModEntry.Bins.JimothyTarget(__instance.home.GetParentLocation());
            if (town == null)
                return;
            List<BinInfo> cans = ModEntry.Bins.CansIn(town).Where(p => p.Source != PersonalCans.Source).ToList();
            if (cans.Count > 0)
                Current.Can = cans[r.Next(cans.Count)];
        }
        catch (Exception ex) { ModEntry.Log($"Jimothy raid failed:\n{ex}", LogLevel.Trace); }
    }

    public static void DayUpdate_Postfix(FarmAnimal __instance, GameLocation environment)
    {
        List<Vector2> fresh = null;
        if (IsJimothy(__instance) && ObjectsBefore != null && environment != null)
            fresh = environment.objects.Keys.Where(p => !ObjectsBefore.Contains(p)).ToList();
        ObjectsBefore = null;
        Raid raid = Current;
        Current = null;
        bool piles = ModEntry.Config.JimothyMakesPiles;
        GameLocation home = __instance.home?.GetIndoors() ?? environment;
        try
        {
            // BR-184: everything he made overnight goes into his trash pile (a deluxe find is the day's only item, GI-038)
            if (piles && Context.IsMainPlayer && IsJimothy(__instance) && home != null && fresh != null && fresh.Count > 0)
            {
                HashSet<string> deluxeIds = DeluxeIds(__instance);
                bool deluxe = false;
                foreach (Vector2 at in fresh)
                {
                    if (!environment.objects.TryGetValue(at, out SObject made) || !made.IsSpawnedObject)
                        continue;
                    environment.objects.Remove(at);
                    made.IsSpawnedObject = false;
                    ModEntry.Piles.AddToHomePile(home, __instance.Tile, made, groundIfFull: true);
                    deluxe |= deluxeIds.Contains(made.QualifiedItemId);
                }
                if (deluxe)
                {
                    News("treasure");
                    return;
                }
            }
        }
        catch (Exception ex) { ModEntry.Log($"Jimothy couldn't pile his produce:\n{ex}", LogLevel.Trace); }
        if (raid == null || raid.Animal != __instance)
            return;
        try
        {
            if (home == null)
                return;

            // otherwise the top item of the can he raided joins his pile
            if (raid.Can == null)
                return;
            BinState state = ModEntry.Bins.GetState(raid.Can.Id);
            if (state.Items.Count == 0)
                return;
            StoredItem pick = state.Items[^1];
            Item loot = LootEngine.CreateItem(pick);
            if (loot == null)
                return;
            if (!piles)
            {
                // BR-185: with piles off, what he brings back is left on the floor like his produce
                state.Items.RemoveAt(state.Items.Count - 1);
                state.RaidedOvernight = true;
                Vector2 spot = Utility.getSurroundingTileLocationsArray(__instance.Tile).Where(t => !home.objects.ContainsKey(t) && home.CanItemBePlacedHere(t)).DefaultIfEmpty(__instance.Tile).First();
                if (loot is SObject obj && !home.objects.ContainsKey(spot))
                {
                    obj.IsSpawnedObject = true;
                    home.objects.Add(spot, obj);
                }
                else
                    Game1.createItemDebris(loot, spot * 64f, 2, home);
                News("raided_floor");
            }
            else if (ModEntry.Piles.AddToHomePile(home, __instance.Tile, loot, groundIfFull: false, from: pick))
            {
                state.Items.RemoveAt(state.Items.Count - 1);
                state.RaidedOvernight = true;
                News("raided");
            }
            else
                News("full");
            ModEntry.Log($"Jimothy '{__instance.Name}' raided {raid.Can.Id} for {loot.Name}.", LogLevel.Trace);
        }
        catch (Exception ex) { ModEntry.Log($"Jimothy couldn't bring its loot home:\n{ex}", LogLevel.Trace); }
    }

    /// <summary>Keep the most important morning message: treasure, then trash, then a full pile.</summary>
    private static void News(string kind)
    {
        string now = ModEntry.Bins.State.JimothyNews;
        int Rank(string k) => k == "treasure" ? 3 : k == "raided" || k == "raided_floor" ? 2 : k == "full" ? 1 : 0;
        if (Rank(kind) > Rank(now))
            ModEntry.Bins.State.JimothyNews = kind;
    }

    /// <summary>BR-184: searching his pile with a Jimothy within 6 tiles of you shows one message (never stacked).</summary>
    public static void SeesYou(GameLocation location, Vector2 tile)
    {
        if (location == null || !location.animals.Values.Any(a => IsJimothy(a) && Vector2.Distance(a.Tile, tile) <= 6f))
            return;
        string text = ModEntry.I18n.Get("jimothy.sees");
        if (Game1.hudMessages.Any(m => m.message == text))
            return;
        Announce("sees");
    }

    /// <summary>The morning message, with Jimothy's picture from Marnie's shop.</summary>
    public static void Announce(string kind)
    {
        string text = ModEntry.I18n.Get($"jimothy.{kind}");
        try
        {
            if (kind != "sees")
            {
                IconHudMessage.Show(text, kind == "treasure" ? 1 : 0); // GI-062
                return;
            }
            var data = DataLoader.FarmAnimals(Game1.content).FirstOrDefault(p => p.Key.Contains("Jimothy", StringComparison.OrdinalIgnoreCase)).Value;
            if (data?.ShopTexture != null)
            {
                Game1.addHUDMessage(new IconHudMessage(text, Game1.content.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(data.ShopTexture), data.ShopSourceRect));
                return;
            }
        }
        catch { }
        Game1.addHUDMessage(new HUDMessage(text, HUDMessage.newQuest_type));
    }

    private static HashSet<string> DeluxeIds(FarmAnimal animal)
    {
        FarmAnimalData data = animal.GetAnimalData();
        return data?.DeluxeProduceItemIds == null ? new HashSet<string>() : data.DeluxeProduceItemIds.Select(p => ItemRegistry.QualifyItemId(p.ItemId) ?? p.ItemId).ToHashSet();
    }
}
