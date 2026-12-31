using System;
using HarmonyLib;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewValley;
using StardewValley.GameData.GarbageCans;
using StardewValley.GameData.Machines;
using SObject = StardewValley.Object;

namespace BinningRevamped.Framework;

/// <summary>Harmony patches. Each one is wrapped so a failure falls back to vanilla behaviour instead of breaking the game.</summary>
internal static class Patches
{
    private static IMonitor Monitor;

    /// <summary>BR-121: a player who is a can isn't drawn at all, nor is their shadow.</summary>
    private static bool HideTrashForm_Prefix(Farmer __instance) => !Outfit.IsHidden(__instance);

    /// <summary>A disguised player is drawn as their can (GI-074), on every machine.</summary>
    private static bool DrawTrashForm_Prefix(Farmer __instance, object[] __args)
    {
        if (!Outfit.IsHidden(__instance))
            return true;
        try { Outfit.DrawTrashForm(__instance, (Microsoft.Xna.Framework.Graphics.SpriteBatch)__args[0]); }
        catch (Exception ex) { Monitor.LogOnce($"Couldn't draw the trash can disguise: {ex.Message}", LogLevel.Trace); }
        return false;
    }

    /// <summary>GI-033: personal trash cans go outdoors only.</summary>
    private static bool PlacementAction_Prefix(StardewValley.Object __instance, GameLocation location, ref bool __result)
    {
        if (__instance.HasContextTag("binning_revamped_module") || __instance.HasContextTag("binning_revamped_tool"))
        {
            __result = false; // BR-215: modules and pickers go on cans, never on the ground
            return false;
        }
        return true; // GI-065: crafted cans are checked in PersonalCans.PlacementAction_Prefix
    }

    /// <summary>The Module Remover is a pickaxe: when its pick lands it works on trash cans instead of rocks, costs no energy and picks nothing up.</summary>
    private static bool PickaxeDoFunction_Prefix(StardewValley.Tools.Pickaxe __instance, GameLocation location, int x, int y, Farmer who)
    {
        if (!ItemManager.IsRemover(__instance))
            return true;
        try
        {
            if (who != null && who.IsLocalPlayer)
                ModEntry.Items.RemoverHit(location, new Vector2(x / 64, y / 64), who);
        }
        catch (Exception ex) { Monitor.Log($"Module Remover hit failed:\n{ex}", LogLevel.Error); }
        return false;
    }

    /// <summary>The Remover can't be enchanted or forged.</summary>
    private static void NoEnchanting_Postfix(Tool __instance, ref bool __result)
    {
        if (ItemManager.IsRemover(__instance))
            __result = false;
    }

    /// <summary>Chargeable Resource Tools: its patches stand aside for the Remover (bool prefixes let the original run).</summary>
    private static bool SkipForRemover_Bool(object[] __args, ref bool __result)
    {
        if (!HoldsRemover(__args))
            return true;
        __result = true;
        return false;
    }

    private static bool SkipForRemover_Void(object[] __args) => !HoldsRemover(__args);

    private static bool HoldsRemover(object[] args)
    {
        foreach (object arg in args)
        {
            if (arg is Tool tool && ItemManager.IsRemover(tool))
                return true;
            if (arg is Farmer farmer && ItemManager.IsRemover(farmer.CurrentTool))
                return true;
        }
        return false;
    }

    private static void PatchChargeable(Harmony harmony)
    {
        string[] patchers = { "PickaxeBeginUsingPatcher", "PickaxeDoFunctionPatcher", "ToolEndUsingPatcher", "ToolTilesAffectedPatcher" };
        int patched = 0;
        foreach (string name in patchers)
        {
            Type type = AccessTools.TypeByName("DaLion.Chargeable.Framework.Patchers." + name);
            if (type == null)
                continue;
            foreach (string method in new[] { "Prefix", "Postfix" })
            {
                var info = AccessTools.Method(type, method);
                if (info == null)
                    continue;
                harmony.Patch(info, prefix: new HarmonyMethod(typeof(Patches), info.ReturnType == typeof(bool) ? nameof(SkipForRemover_Bool) : nameof(SkipForRemover_Void)));
                patched++;
            }
        }
        Monitor.Log($"Chargeable Resource Tools: {patched} of its patches skip the Module Remover.", patched > 0 ? LogLevel.Trace : LogLevel.Warn);
    }

    /// <summary>BR-077: recipes can only make objects, so a crafted Dirty Scraper is swapped for the tool.</summary>
    private static void CreateItem_Postfix(ref Item __result)
    {
        if (__result?.QualifiedItemId == "(O)" + ItemManager.ScraperId)
            __result = ItemRegistry.Create("(T)" + ItemManager.ScraperId);
    }

    public static void Apply(string id, IMonitor monitor)
    {
        Monitor = monitor;
        Harmony harmony = new(id);
        Try("CraftingRecipe.createItem", () => harmony.Patch(AccessTools.Method(typeof(CraftingRecipe), nameof(CraftingRecipe.createItem)), postfix: new HarmonyMethod(typeof(Patches), nameof(CreateItem_Postfix))));
        Try("Pickaxe.DoFunction", () => harmony.Patch(AccessTools.Method(typeof(StardewValley.Tools.Pickaxe), nameof(StardewValley.Tools.Pickaxe.DoFunction)), prefix: new HarmonyMethod(typeof(Patches), nameof(PickaxeDoFunction_Prefix)) { priority = Priority.First }));
        Try("Tool.CanAddEnchantment", () => harmony.Patch(AccessTools.Method(typeof(Tool), nameof(Tool.CanAddEnchantment)), postfix: new HarmonyMethod(typeof(Patches), nameof(NoEnchanting_Postfix))));
        Try("Sword & Sorcery dumpster warp", () => DruidTower.Patch(harmony));
        Try("Tool.CanForge", () => harmony.Patch(AccessTools.Method(typeof(Tool), nameof(Tool.CanForge)), postfix: new HarmonyMethod(typeof(Patches), nameof(NoEnchanting_Postfix))));
        if (ModEntry.Instance.Helper.ModRegistry.IsLoaded("DaLion.Chargeable"))
            Try("Chargeable Resource Tools", () => PatchChargeable(harmony));
        Try("garbage day calendar", () => GarbageCalendar.Apply(harmony));
        Try("doorstep scene at a cabin", () => Story.Patch(harmony)); // GI-080
        Try("cave Junimos", () => CaveJunimos.Patch(harmony));
        Try("picker stats in Special Items & Powers", () => PickerTooltip.Patch(harmony)); // GI-074
        Try("trash pile action", () => harmony.Patch(AccessTools.Method(typeof(SObject), nameof(SObject.checkForAction)), prefix: new HarmonyMethod(typeof(PileManager), nameof(PileManager.CheckForAction_Prefix))));
        Try("placementAction", () => harmony.Patch(AccessTools.Method(typeof(StardewValley.Object), nameof(StardewValley.Object.placementAction)), prefix: new HarmonyMethod(typeof(Patches), nameof(PlacementAction_Prefix))));
        Try("Farmer.draw", () => harmony.Patch(AccessTools.Method(typeof(Farmer), nameof(Farmer.draw), new[] { typeof(Microsoft.Xna.Framework.Graphics.SpriteBatch) }), prefix: new HarmonyMethod(typeof(Patches), nameof(DrawTrashForm_Prefix))));
        Try("Farmer.DrawShadow", () => harmony.Patch(AccessTools.Method(typeof(Farmer), nameof(Farmer.DrawShadow)), prefix: new HarmonyMethod(typeof(Patches), nameof(HideTrashForm_Prefix))));
        Try("SkillLevelUpMenu.update", () => harmony.Patch(AccessTools.Method(typeof(SpaceCore.Interface.SkillLevelUpMenu), "update", new[] { typeof(Microsoft.Xna.Framework.GameTime) }), postfix: new HarmonyMethod(typeof(LevelUpMenuSizer), nameof(LevelUpMenuSizer.AfterUpdate))));
        Try("SkillLevelUpMenu.draw", () => harmony.Patch(AccessTools.Method(typeof(SpaceCore.Interface.SkillLevelUpMenu), "draw", new[] { typeof(Microsoft.Xna.Framework.Graphics.SpriteBatch) }), prefix: new HarmonyMethod(typeof(LevelUnlocks), nameof(LevelUnlocks.Draw_Prefix))));
        Try("Item tooltip space", () => harmony.Patch(AccessTools.Method(typeof(Item), nameof(Item.getExtraSpaceNeededForTooltipSpecialIcons)), postfix: new HarmonyMethod(typeof(Outfit), nameof(Outfit.TooltipSpace_Postfix))));
        Try("Boots tooltip", () =>
        {
            var space = AccessTools.DeclaredMethod(typeof(StardewValley.Objects.Boots), nameof(Item.getExtraSpaceNeededForTooltipSpecialIcons));
            if (space != null)
                harmony.Patch(space, postfix: new HarmonyMethod(typeof(Outfit), nameof(Outfit.TooltipSpace_Postfix)));
            var draw = AccessTools.DeclaredMethod(typeof(StardewValley.Objects.Boots), nameof(Item.drawTooltip));
            if (draw != null)
                harmony.Patch(draw, postfix: new HarmonyMethod(typeof(Outfit), nameof(Outfit.Tooltip_Postfix)));
        });
        Try("Item tooltip", () => harmony.Patch(AccessTools.Method(typeof(Item), nameof(Item.drawTooltip)), postfix: new HarmonyMethod(typeof(Outfit), nameof(Outfit.Tooltip_Postfix))));
        Try("personal can art", () => harmony.Patch(AccessTools.Method(typeof(SObject), nameof(SObject.draw), new[] { typeof(Microsoft.Xna.Framework.Graphics.SpriteBatch), typeof(int), typeof(int), typeof(float) }), prefix: new HarmonyMethod(typeof(PersonalCans), nameof(PersonalCans.Draw_Prefix))));
        Try("personal can limit", () => harmony.Patch(AccessTools.Method(typeof(SObject), nameof(SObject.placementAction)), prefix: new HarmonyMethod(typeof(PersonalCans), nameof(PersonalCans.PlacementAction_Prefix))));
        Try("CheckGarbage", () => harmony.Patch(AccessTools.Method(typeof(GameLocation), nameof(GameLocation.CheckGarbage)), prefix: new HarmonyMethod(typeof(Patches), nameof(CheckGarbage_Prefix))));
        Try("TryGetGarbageItem", () => harmony.Patch(AccessTools.Method(typeof(GameLocation), nameof(GameLocation.TryGetGarbageItem)), postfix: new HarmonyMethod(typeof(Patches), nameof(TryGetGarbageItem_Postfix))));
        Try("getTrashReclamationPrice", () => harmony.Patch(AccessTools.Method(typeof(Utility), nameof(Utility.getTrashReclamationPrice)), postfix: new HarmonyMethod(typeof(Patches), nameof(TrashPrice_Postfix))));
        Try("trashItem", () => harmony.Patch(AccessTools.Method(typeof(Utility), nameof(Utility.trashItem)), postfix: new HarmonyMethod(typeof(Patches), nameof(TrashItem_Postfix))));
        Try("cola drinking", () => harmony.Patch(AccessTools.Method(typeof(Farmer), "performDrinkAnimation"), prefix: new HarmonyMethod(typeof(Patches), nameof(Drink_Prefix))));
        Try("getGiftTasteForThisItem", () => harmony.Patch(AccessTools.Method(typeof(NPC), nameof(NPC.getGiftTasteForThisItem)), postfix: new HarmonyMethod(typeof(Patches), nameof(GiftTaste_Postfix))));
        Try("PlaceInMachine", () => harmony.Patch(AccessTools.Method(typeof(SObject), nameof(SObject.PlaceInMachine)), postfix: new HarmonyMethod(typeof(Patches), nameof(PlaceInMachine_Postfix))));
        Try("FarmAnimal.dayUpdate", () => harmony.Patch(AccessTools.Method(typeof(FarmAnimal), nameof(FarmAnimal.dayUpdate)),
            prefix: new HarmonyMethod(typeof(JimothyIntegration), nameof(JimothyIntegration.DayUpdate_Prefix)),
            postfix: new HarmonyMethod(typeof(JimothyIntegration), nameof(JimothyIntegration.DayUpdate_Postfix))));
        Try("SpaceCore skills page", () =>
        {
            harmony.Patch(AccessTools.Method(typeof(SpaceCore.Interface.NewSkillsPage), "draw", new[] { typeof(Microsoft.Xna.Framework.Graphics.SpriteBatch) }),
                prefix: new HarmonyMethod(typeof(Patches), nameof(SkillsPage_Prefix)), finalizer: new HarmonyMethod(typeof(Patches), nameof(SkillsPage_Finalizer)));
            harmony.Patch(AccessTools.Method(typeof(SpaceCore.SkillExtensions), nameof(SpaceCore.SkillExtensions.GetCustomBuffedSkillLevel), new[] { typeof(Farmer), typeof(SpaceCore.Skills.Skill) }),
                postfix: new HarmonyMethod(typeof(Patches), nameof(BuffedLevel_Postfix)));
        });
        if (ModEntry.Instance.Helper.ModRegistry.IsLoaded("DazUki.UIInfoSuite2Alt"))
            Try("UI Info Suite 2 Alt garbage tooltip", () => PatchUiInfoSuite(harmony));
        Try("weed sway", () => harmony.Patch(AccessTools.Method(typeof(SObject), nameof(SObject.draw), new[] { typeof(Microsoft.Xna.Framework.Graphics.SpriteBatch), typeof(int), typeof(int), typeof(float) }), prefix: new HarmonyMethod(typeof(Patches), nameof(Weed_Draw_Prefix))));
        Try("FarmAnimal.GetProduceID", () => harmony.Patch(AccessTools.Method(typeof(FarmAnimal), nameof(FarmAnimal.GetProduceID)), postfix: new HarmonyMethod(typeof(JimothyIntegration), nameof(JimothyIntegration.GetProduceID_Postfix))));
    }

    /// <summary>GI-006: draw a weed the noise wave is passing over leaning from its base, the way grass does. Every other object, and every weed at rest, is left to the game.</summary>
    private static bool Weed_Draw_Prefix(SObject __instance, Microsoft.Xna.Framework.Graphics.SpriteBatch spriteBatch, int x, int y, float alpha)
    {
        try
        {
            if (SoundRing.Swaying.Count == 0 || !SoundRing.Swaying.ContainsKey(__instance))
                return true;
            float angle = SoundRing.GetSway(__instance);
            if (angle == 0f)
                return true;
            var bounds = __instance.GetBoundingBoxAt(x, y);
            var data = ItemRegistry.GetDataOrErrorItem(__instance.QualifiedItemId);
            spriteBatch.Draw(Game1.shadowTexture, Game1.GlobalToLocal(Game1.viewport, new Vector2(x * 64 + 32, y * 64 + 55)), Game1.shadowTexture.Bounds, Color.White * alpha, 0f, new Vector2(Game1.shadowTexture.Bounds.Center.X, Game1.shadowTexture.Bounds.Center.Y), 4f, Microsoft.Xna.Framework.Graphics.SpriteEffects.None, bounds.Bottom / 15000f);
            // pivot at the bottom centre of the sprite so the top swings and the roots stay put
            spriteBatch.Draw(data.GetTexture(), Game1.GlobalToLocal(Game1.viewport, new Vector2(x * 64 + 32, y * 64 + 64)), data.GetSourceRect(), Color.White * alpha, angle, new Vector2(8f, 16f), 4f, __instance.flipped.Value ? Microsoft.Xna.Framework.Graphics.SpriteEffects.FlipHorizontally : Microsoft.Xna.Framework.Graphics.SpriteEffects.None, (__instance.isPassable() ? bounds.Top : bounds.Center.Y) / 10000f);
            return false;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>GI-016: while the Skills tab draws, report the full Binning level (11-20 after the ceremony) so the number at the end of the row is right. Everywhere else SpaceCore keeps seeing 1-10.</summary>
    private static bool DrawingSkillsPage;
    private static void SkillsPage_Prefix() => DrawingSkillsPage = true;
    private static void SkillsPage_Finalizer() => DrawingSkillsPage = false;

    private static void BuffedLevel_Postfix(Farmer farmer, SpaceCore.Skills.Skill skill, ref int __result)
    {
        if (DrawingSkillsPage && skill != null && skill.Id == ModEntry.Skill.SkillId)
            __result += ModEntry.Skill.GetPrestigeLevels(farmer);
    }

    /// <summary>GI-074: the mod draws its own can box, so UI Info Suite 2 Alt's prediction for cans is switched off. If a later version of it moves that code, both boxes show and nothing breaks.</summary>
    private static void PatchUiInfoSuite(Harmony harmony)
    {
        Type tooltip = AccessTools.TypeByName("UIInfoSuite2Alt.UIElements.ShowGarbageCanTooltip");
        var resolve = tooltip != null ? AccessTools.Method(tooltip, "TryResolveGarbageCanId") : null;
        if (resolve == null)
        {
            Monitor.Log("UI Info Suite 2 Alt's garbage can tooltip wasn't found in the expected place; it will show beside this mod's own.", LogLevel.Trace);
            return;
        }
        harmony.Patch(resolve, postfix: new HarmonyMethod(typeof(Patches), nameof(UiisResolve_Postfix)));
    }

    private static void UiisResolve_Postfix(ref bool __result) => __result = false;

    private static void Try(string name, Action patch)
    {
        try { patch(); }
        catch (Exception ex) { Monitor.Log($"Couldn't patch {name}; that feature is disabled. Technical details:\n{ex}", LogLevel.Error); }
    }

    /// <summary>Route every garbage can search through the bin manager (host only; farmhands keep vanilla behaviour in 0.1).</summary>
    private static bool CheckGarbage_Prefix(GameLocation __instance, string id, Vector2 tile, Farmer who, bool playAnimations, bool reactNpcs, ref bool __result)
    {
        try
        {
            if (!Context.IsWorldReady || who == null || who != Game1.player || string.IsNullOrWhiteSpace(id))
                return true;
            __result = ModEntry.Bins.Rummage(__instance, id, tile, who, playAnimations, reactNpcs);
            return false;
        }
        catch (Exception ex)
        {
            Monitor.Log($"Rummaging failed, falling back to the vanilla can:\n{ex}", LogLevel.Error);
            return true;
        }
    }

    /// <summary>GI-074: other mods that ask the game what a can holds are told nothing, so only a trash hat shows it (and never the game's own, wrong, prediction).</summary>
    private static void TryGetGarbageItem_Postfix(string id, ref Item item, ref GarbageCanItemData selected, ref bool __result)
    {
        try
        {
            if (LootEngine.Busy || !Context.IsWorldReady || ModEntry.Bins.PeekState(BinManager.NormalizeId(id)) == null)
                return;
            item = null;
            selected = null;
            __result = false;
        }
        catch (Exception ex) { Monitor.LogOnce($"Can preview failed:\n{ex}", LogLevel.Trace); }
    }

    /// <summary>Scrapper / Drop Shipper: extra value when trashing items.</summary>
    private static void TrashPrice_Postfix(Item i, Farmer f, ref int __result)
    {
        try
        {
            if (__result < 0 || i == null || f == null)
                return;
            float bonus = ModEntry.Skill.Has(f, "DropShipper") ? ModEntry.Config.DropShipperBonus : ModEntry.Skill.Has(f, "Scrapper") ? ModEntry.Config.ScrapperBonus : 0f;
            if (bonus > 0)
                __result += (int)(i.Stack * (i.sellToStorePrice(-1L) * bonus));
        }
        catch (Exception ex) { Monitor.LogOnce($"Trash price bonus failed:\n{ex}", LogLevel.Trace); }
    }

    /// <summary>Drop Shipper: scrapped items count as shipped.</summary>
    private static void TrashItem_Postfix(Item item)
    {
        try
        {
            if (item is SObject obj && !obj.bigCraftable.Value && ModEntry.Skill.Has(Game1.player, "DropShipper"))
                Game1.player.shippedBasic(obj.ItemId, obj.Stack);
        }
        catch (Exception ex) { Monitor.LogOnce($"Drop Shipper credit failed:\n{ex}", LogLevel.Trace); }
    }

    private static bool Drink_Prefix(Farmer __instance, SObject item)
    {
        try { return ExtraItems.TryDrink(__instance, item); }
        catch (Exception ex)
        {
            Monitor.LogOnce($"Cola drinking failed:\n{ex}", LogLevel.Trace);
            return true;
        }
    }

    /// <summary>D-028/GI-058 special gift tastes, then Swindler: disliked and hated gifts land as neutral.</summary>
    private static void GiftTaste_Postfix(NPC __instance, Item item, ref int __result)
    {
        try
        {
            int? special = ExtraItems.GetSpecialTaste(__instance, item);
            if (special.HasValue)
                __result = special.Value;
            if ((__result == NPC.gift_taste_dislike || __result == NPC.gift_taste_hate) && ModEntry.Skill.Has(Game1.player, "Swindler")) // GI-058: swapped with the Peddler
                __result = NPC.gift_taste_neutral;
        }
        catch (Exception ex) { Monitor.LogOnce($"Peddler gift taste failed:\n{ex}", LogLevel.Trace); }
    }

    /// <summary>Recycling gives Binning XP; Recycling Master sometimes doubles the output.</summary>
    private static void PlaceInMachine_Postfix(SObject __instance, bool probe, Farmer who, bool __result)
    {
        try
        {
            if (!__result || probe || who == null)
                return;
            if (__instance.QualifiedItemId == $"(BC){ItemManager.ItemId("Composter")}")
            {
                ModEntry.Skill.AddExperience(who, ModEntry.Config.ExperienceFromRecycling);
                return;
            }
            if (!ItemManager.IsRecycler(__instance.QualifiedItemId))
                return;
            ModEntry.Skill.AddExperience(who, ModEntry.Config.ExperienceFromRecycling);
        }
        catch (Exception ex) { Monitor.LogOnce($"Recycling hook failed:\n{ex}", LogLevel.Trace); }
    }
}
