using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewValley;
using StardewValley.Menus;
using SpaceCore.Interface;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-035: what each Binning level unlocks, in the order you set, and the level-up screen that shows it: the per-level perks, then
/// the finds that open up, the can tier you can now search (with a picture of that can), then the recipes in a fixed order.
/// </summary>
internal static class LevelUnlocks
{
    public enum Kind { Text, Can, Recipe }

    public sealed class Row
    {
        public Kind Kind;
        public string Text;
        public Tier Tier;
        public CraftingRecipe Recipe;
        public int Height => this.Kind switch { Kind.Can => 136, Kind.Recipe => (this.Recipe.bigCraftable ? 128 : 64) + 8, _ => 48 };
    }

    /// <summary>GI-035: Binning 2 also teaches the game's Recycling Machine.</summary>
    public const int RecyclingMachineLevel = 2;

    /// <summary>The order recipes appear in on a level-up screen.</summary>
    private static int Order(CraftingRecipe recipe)
    {
        string name = recipe.name;
        if (name.StartsWith(ItemManager.ItemId("Module_"))) return 0;
        if (name == ItemManager.ScraperId) return 1;
        if (name == "Recycling Machine") return 2;
        if (name == ItemManager.ItemId("RecyclingBin")) return 3;
        if (name == ItemManager.ItemId("Composter")) return 4;
        if (name == ExtraItems.ConcentratedCola) return 5;
        if (name == ExtraItems.DilutedCola) return 6;
        if (name == ItemManager.ItemId("AdvancedRecyclingMachine")) return 7;
        if (name == ItemManager.ItemId("FishCasserole")) return 8;
        return 9;
    }

    /// <summary>Every row for a level.</summary>
    public static List<Row> For(int level)
    {
        ModConfig config = ModEntry.Config;
        List<Row> rows = new()
        {
            new Row { Kind = Kind.Text, Text = ModEntry.I18n.Get("skill.perk.fill", new { percent = (config.PerLevelFillBonus * 100).ToString("0.##") }) },
            new Row { Kind = Kind.Text, Text = ModEntry.I18n.Get("skill.perk.rare", new { percent = (config.PerLevelRarityBonus * 100).ToString("0.#") }) }
        };
        if (level == config.RareMinLevel)
            rows.Add(new Row { Kind = Kind.Text, Text = ModEntry.I18n.Get("skill.perk.rare_finds") });
        if (level == config.MegaMinLevel)
            rows.Add(new Row { Kind = Kind.Text, Text = ModEntry.I18n.Get("skill.perk.mega") });
        if (level == config.DoubleMegaMinLevel)
            rows.Add(new Row { Kind = Kind.Text, Text = ModEntry.I18n.Get("skill.perk.double_mega") });
        for (int i = 1; i < TierExtensions.Count; i++)
        {
            if (ModEntry.Skill.GetRequiredLevel((Tier)i) == level)
                rows.Add(new Row { Kind = Kind.Can, Tier = (Tier)i, Text = ModEntry.I18n.Get("skill.perk.tier", new { tier = ModEntry.I18n.Get($"tier.{(Tier)i}") }) });
        }

        string unlock = $"{ModEntry.Skill.SkillId} {level}";
        List<CraftingRecipe> recipes = new();
        foreach ((string key, string raw) in CraftingRecipe.craftingRecipes)
        {
            string[] fields = raw.Split('/');
            if (fields.Length > 4 && fields[4].Trim() == unlock)
                recipes.Add(new CraftingRecipe(key, false));
        }
        foreach ((string key, string raw) in CraftingRecipe.cookingRecipes)
        {
            string[] fields = raw.Split('/');
            if (fields.Length > 3 && fields[3].Trim() == unlock && recipes.All(p => p.name != key))
                recipes.Add(new CraftingRecipe(key, true));
        }
        if (level == RecyclingMachineLevel && CraftingRecipe.craftingRecipes.ContainsKey("Recycling Machine"))
            recipes.Add(new CraftingRecipe("Recycling Machine", false));
        rows.AddRange(recipes.OrderBy(Order).ThenBy(p => p.name).Select(p => new Row { Kind = Kind.Recipe, Recipe = p }));
        if (level == 10 && Context.IsWorldReady && ModEntry.Skill.CanPrestige(Game1.player))
            rows.Add(new Row { Kind = Kind.Text, Text = ModEntry.I18n.Get("skill.perk.ceremony") });
        return rows;
    }

    /// <summary>The height a level-up screen needs for these rows.</summary>
    public static int Measure(List<Row> rows) =>
        Math.Max(SkillLevelUpMenu.baseheight, IClickableMenu.spaceToClearTopBorder + 80 + rows.Sum(p => p.Height) + IClickableMenu.borderWidth + 64);

    private static readonly Dictionary<SkillLevelUpMenu, List<Row>> Cache = new();

    /// <summary>Draws a Binning level-up screen (not the profession choice) in place of SpaceCore's own, so the rows keep their order and the can tiers show a can.</summary>
    public static bool Draw_Prefix(SkillLevelUpMenu __instance, SpriteBatch b)
    {
        try
        {
            IReflectionHelper reflection = ModEntry.Instance.Helper.Reflection;
            if (!__instance.informationUp || __instance.isProfessionChooser || reflection.GetField<string>(__instance, "currentSkill").GetValue() != ModEntry.Skill.SkillId
                || reflection.GetField<int>(__instance, "timerBeforeStart").GetValue() > 0)
                return true;
            int level = reflection.GetField<int>(__instance, "currentLevel").GetValue();
            if (!Cache.TryGetValue(__instance, out List<Row> rows))
            {
                Cache.Clear();
                Cache[__instance] = rows = For(level);
            }
            string title = reflection.GetField<string>(__instance, "title").GetValue();
            var skill = SpaceCore.Skills.GetSkill(ModEntry.Skill.SkillId);

            b.Draw(Game1.fadeToBlackRect, new Rectangle(0, 0, Game1.viewport.Width, Game1.viewport.Height), Color.Black * 0.5f);
            b.Draw(Game1.mouseCursors, new Vector2(__instance.xPositionOnScreen + __instance.width / 2 - 116, __instance.yPositionOnScreen - 32 + 12), new Rectangle(363, 87, 58, 22), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 1f);
            Game1.drawDialogueBox(__instance.xPositionOnScreen, __instance.yPositionOnScreen, __instance.width, __instance.height, false, true);
            if (skill?.Icon != null)
            {
                Utility.drawWithShadow(b, skill.Icon, new Vector2(__instance.xPositionOnScreen + IClickableMenu.spaceToClearSideBorder + IClickableMenu.borderWidth, __instance.yPositionOnScreen + IClickableMenu.spaceToClearTopBorder + 16), skill.Icon.Bounds, Color.White, 0f, Vector2.Zero, 4f, false, 0.88f);
                Utility.drawWithShadow(b, skill.Icon, new Vector2(__instance.xPositionOnScreen + __instance.width - IClickableMenu.spaceToClearSideBorder - IClickableMenu.borderWidth - 64, __instance.yPositionOnScreen + IClickableMenu.spaceToClearTopBorder + 16), skill.Icon.Bounds, Color.White, 0f, Vector2.Zero, 4f, false, 0.88f);
            }
            b.DrawString(Game1.dialogueFont, title, new Vector2(__instance.xPositionOnScreen + __instance.width / 2 - Game1.dialogueFont.MeasureString(title).X / 2f, __instance.yPositionOnScreen + IClickableMenu.spaceToClearTopBorder + 16), Game1.textColor);

            int y = __instance.yPositionOnScreen + IClickableMenu.spaceToClearTopBorder + 80;
            int center = __instance.xPositionOnScreen + __instance.width / 2;
            Texture2D cans = Game1.content.Load<Texture2D>(CanArt.TilesAsset(CanArt.Seasons[0]));
            foreach (Row row in rows)
            {
                switch (row.Kind)
                {
                    case Kind.Text:
                        b.DrawString(Game1.smallFont, row.Text, new Vector2(center - Game1.smallFont.MeasureString(row.Text).X / 2f, y), Game1.textColor);
                        break;
                    case Kind.Can:
                    {
                        float width = Game1.smallFont.MeasureString(row.Text).X;
                        b.DrawString(Game1.smallFont, row.Text, new Vector2(center - width / 2f - 40f, y + 48), Game1.textColor);
                        int look = CanArt.Look(0, 0, row.Tier, row.Tier, open: false);
                        b.Draw(cans, new Vector2(center + width / 2f - 24f, y), new Rectangle(look % CanArt.Columns * 16, look / CanArt.Columns * 32, 16, 32), Color.White, 0f, Vector2.Zero, 4f, SpriteEffects.None, 0.9f);
                        break;
                    }
                    case Kind.Recipe:
                    {
                        string kind = Game1.content.LoadString("Strings\\UI:LearnedRecipe_" + (row.Recipe.isCookingRecipe ? "cooking" : "crafting"));
                        string text = Game1.content.LoadString("Strings\\UI:LevelUp_NewRecipe", kind, row.Recipe.DisplayName);
                        float width = Game1.smallFont.MeasureString(text).X;
                        b.DrawString(Game1.smallFont, text, new Vector2(center - width / 2f - 64f, y + (row.Recipe.bigCraftable ? 38 : 12)), Game1.textColor);
                        row.Recipe.drawMenuView(b, (int)(center + width / 2f - 48f), y - 16);
                        break;
                    }
                }
                y += row.Height;
            }
            __instance.okButton.draw(b);
            __instance.drawMouse(b);
            return false;
        }
        catch (Exception ex)
        {
            ModEntry.Instance.Monitor.LogOnce($"Couldn't draw the Binning level-up screen; using SpaceCore's. {ex.Message}", LogLevel.Trace);
            return true;
        }
    }
}
