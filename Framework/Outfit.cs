using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Buffs;
using StardewValley.Extensions;
using StardewValley.GameData.Crafting;
using StardewValley.GameData.Pants;
using StardewValley.GameData.Shirts;
using StardewValley.GameData.Shops;

namespace BinningRevamped.Framework;

/// <summary>The trash outfit (F-UX-01, GI-024): hat, shirt, pants and boots in seven tiers each, with a bonus per piece and three set bonuses for wearing all four.</summary>
/// <remarks>
/// Hats are the vanilla Garbage Hat plus this mod's tier garbage hats. Shirts, pants and boots are drawn at load: the shirt is your art,
/// the pants and boots are the game's plain pants and Sneakers repainted in the shirt's greys, and each tier recolours the light greys
/// in that tier's colour until real art exists.
/// </remarks>
internal static class Outfit
{
    private enum Piece { Hat, Shirt, Pants, Boots }

    private static string Base(Piece piece) => piece switch
    {
        Piece.Shirt => $"{ModEntry.ModId}_TrashShirt",
        Piece.Pants => $"{ModEntry.ModId}_TrashPants",
        Piece.Boots => $"{ModEntry.ModId}_TrashBoots",
        _ => ItemManager.ItemId("TrashCanHat")
    };

    /// <summary>Unqualified item ID of a piece at a tier. Tier 0 keeps the 0.12.0 IDs so existing items carry on.</summary>
    private static string IdOf(Piece piece, Tier tier)
    {
        if (piece == Piece.Hat)
            return tier == Tier.Default ? ItemManager.ItemId("TrashCanHat") : ItemManager.ItemId($"{tier}GarbageHat"); // GI-024: its own base hat; the vanilla Garbage Hat is separate
        return tier == Tier.Default ? Base(piece) : $"{Base(piece)}_{tier}";
    }

    private static string Qualified(Piece piece, Tier tier) => piece switch
    {
        Piece.Hat => "(H)", Piece.Shirt => "(S)", Piece.Pants => "(P)", _ => "(B)"
    } + IdOf(piece, tier);

    public static string ShirtId => Base(Piece.Shirt);
    public static string PantsId => Base(Piece.Pants);
    public static string BootsId => Base(Piece.Boots);
    public static string BootsQualified(Tier tier) => Qualified(Piece.Boots, tier);
    /// <summary>C6: a trash clothing piece ("Hat", "Shirt", "Pants", "Boots") at a tier, qualified.</summary>
    public static string PieceQualified(string piece, Tier tier) => Qualified(Enum.TryParse(piece, true, out Piece p) ? p : Piece.Hat, tier);
    private static string Asset(string name) => $"Mods/{ModEntry.ModId}/{name}";
    private static IEnumerable<Tier> Tiers => Enum.GetValues<Tier>();

    /// <summary>The shirt's greys, darkest first.</summary>
    private static readonly Color[] Ramp = { new(0x30, 0x30, 0x35), new(0x3c, 0x3c, 0x43), new(0x64, 0x64, 0x64), new(0x7f, 0x7f, 0x7f), new(0xa7, 0xa8, 0xa0), new(0xd4, 0xc9, 0xbc) };

    private static IModHelper Helper;
    private static ModConfig Config => ModEntry.Config;

    public static void Register(IModHelper helper) => Helper = helper;

    /*********
    ** Numbers (GI-024); index = tier, Default to Prismatic
    *********/
    private static readonly int[] ShirtQuiet = { 1, 1, 2, 2, 3, 3, 4 };
    private static readonly int[] ShirtBinning = { 0, 1, 1, 2, 2, 3, 3 };
    private static readonly int[] HatRattle = { 1, 1, 1, 2, 2, 2, 3 };
    private static readonly int[] HatGuard = { 1, 2, 3, 3, 4, 5, 5 };
    private static readonly int[] BootDefense = { 2, 4, 4, 6, 6, 8, 10 };
    private static readonly int[] BootImmunity = { 4, 4, 6, 6, 8, 8, 10 };

    private static T At<T>(T[] values, Tier tier) => values == null || values.Length == 0 ? default : values[Math.Clamp((int)tier, 0, values.Length - 1)];

    /// <summary>Whether the SkillfulClothes-flavoured bonuses are on (GI-024 setting: WhenInstalled, Always or Never).</summary>
    public static bool SkillfulBonuses => Config.SkillfulClothesBonuses?.ToLowerInvariant() switch
    {
        "always" => true,
        "never" => false,
        _ => Helper?.ModRegistry.IsLoaded("Nature.1011108") == true
    };

    /*********
    ** Content
    *********/
    public static void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo(Asset("Shirt")))
            e.LoadFrom(() => Helper.ModContent.Load<Texture2D>("assets/trash_shirts.png"), AssetLoadPriority.Medium); // GI-041: your shirts, one 8x32 strip per tier
        else if (e.NameWithoutLocale.IsEquivalentTo(Asset("Pants")))
            e.LoadFrom(() => Helper.ModContent.Load<Texture2D>("assets/trash_pants.png"), AssetLoadPriority.Medium); // your art: one 192x688 pants sheet per tier
        else if (e.NameWithoutLocale.IsEquivalentTo(Asset("Boots")))
            e.LoadFrom(() => Helper.ModContent.Load<Texture2D>("assets/trash_boots.png"), AssetLoadPriority.Medium); // your icons, one per tier
        else if (e.NameWithoutLocale.IsEquivalentTo(Asset("BootColors")))
            e.LoadFrom(() => Helper.ModContent.Load<Texture2D>("assets/trash_boots_color_palette.png"), AssetLoadPriority.Medium); // your palette, a row per tier
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Shirts"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, ShirtData>().Data;
                foreach (Tier tier in Tiers)
                {
                    data[IdOf(Piece.Shirt, tier)] = new ShirtData
                    {
                        Name = IdOf(Piece.Shirt, tier),
                        DisplayName = Name(Piece.Shirt, tier),
                        Description = Describe(Piece.Shirt, tier),
                        Price = 50 + 150 * (int)tier,
                        Texture = Asset("Shirt").Replace('/', '\\'),
                        SpriteIndex = (int)tier,
                        CanBeDyed = false,
                        HasSleeves = true
                    };
                }
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Pants"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, PantsData>().Data;
                foreach (Tier tier in Tiers)
                {
                    data[IdOf(Piece.Pants, tier)] = new PantsData
                    {
                        Name = IdOf(Piece.Pants, tier),
                        DisplayName = Name(Piece.Pants, tier),
                        Description = Describe(Piece.Pants, tier),
                        Price = 50 + 150 * (int)tier,
                        Texture = Asset("Pants").Replace('/', '\\'),
                        SpriteIndex = (int)tier,
                        DefaultColor = "255 255 255",
                        CanBeDyed = false
                    };
                }
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Boots"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, string>().Data;
                foreach (Tier tier in Tiers)
                {
                    // name / description / price / defense / immunity / colour row / display name / colour texture / icon index / icon texture
                    data[IdOf(Piece.Boots, tier)] = string.Join("/",
                        IdOf(Piece.Boots, tier), Describe(Piece.Boots, tier).Replace("/", " "), (50 + 150 * (int)tier).ToString(),
                        At(BootDefense, tier).ToString(), At(BootImmunity, tier).ToString(), ((int)tier).ToString(),
                        Name(Piece.Boots, tier).Replace("/", " "), Asset("BootColors").Replace('/', '\\'), ((int)tier).ToString(), Asset("Boots").Replace('/', '\\'));
                }
            });
        }
        // GI-074: hats keep their own short description; the bonuses show as rows in the tooltip (Skillful Clothes style)
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/TailoringRecipes"))
        {
            e.Edit(asset =>
            {
                var recipes = asset.GetData<List<TailorItemRecipe>>();
                string iron = "id_o_335";
                // GI-024: an Iron Bar where the cloth goes, and the matching piece of trash on the spool
                (Piece Piece, string Trash)[] bases =
                {
                    (Piece.Hat, "id_o_170"),
                    (Piece.Shirt, Tag("(O)" + ItemManager.ItemId("MessyShirt"))),
                    (Piece.Pants, Tag("(O)" + ItemManager.ItemId("MessyShorts"))),
                    (Piece.Boots, Tag("(O)" + ItemManager.ItemId("Tire")))
                };
                foreach ((Piece piece, string trash) in bases)
                    recipes.Insert(0, new TailorItemRecipe { Id = $"{ModEntry.ModId}_{piece}", FirstItemTags = new List<string> { iron }, SecondItemTags = new List<string> { trash }, SpendRightItem = true, CraftedItemId = Qualified(piece, Tier.Default) });

                // each tier: the piece below it where the cloth goes, that tier's upgrade module on the spool
                foreach (Piece piece in Enum.GetValues<Piece>())
                {
                    foreach (Tier tier in Tiers.Where(t => t != Tier.Default))
                    {
                        recipes.Insert(0, new TailorItemRecipe
                        {
                            Id = $"{ModEntry.ModId}_{piece}_{tier}",
                            FirstItemTags = new List<string> { Tag(Qualified(piece, tier - 1)) },
                            SecondItemTags = new List<string> { Tag("(O)" + ItemManager.ModuleId(tier)) },
                            SpendRightItem = true,
                            CraftedItemId = Qualified(piece, tier)
                        });
                    }
                }
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Shops"))
        {
            // GI-024: with SkillfulClothes Revamp, its shop by Emily's sewing machine always stocks the base pieces
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, ShopData>().Data;
                if (!data.TryGetValue("Nature.SKillfulRev_ClothesShop", out ShopData shop))
                    return;
                foreach (Piece piece in Enum.GetValues<Piece>())
                {
                    string id = $"{ModEntry.ModId}_Shop_{piece}";
                    if (shop.Items.All(p => p.Id != id))
                        shop.Items.Add(new ShopItemData { Id = id, ItemId = Qualified(piece, Tier.Default), Price = Config.TrashClothingShopPrice });
                }
            }, AssetEditPriority.Late);
        }

        static string Tag(string qualifiedId)
        {
            // context tags for an item: id_<type letter>_<id>, lower case, e.g. id_s_buddy.binningrevamped_trashshirt
            string type = qualifiedId.Substring(1, qualifiedId.IndexOf(')') - 1).ToLowerInvariant();
            return $"id_{type}_{qualifiedId.Substring(qualifiedId.IndexOf(')') + 1).ToLowerInvariant()}";
        }
    }

    private static string Name(Piece piece, Tier tier)
    {
        string name = ModEntry.I18n.Get($"outfit.{piece.ToString().ToLowerInvariant()}.name");
        return tier == Tier.Default ? name : ModEntry.I18n.Get("outfit.tiered", new { tier = ModEntry.I18n.Get($"tier.{tier}"), name });
    }

    /// <summary>BR-146: the description is just the flavour line; the bonuses are stat rows in the tooltip.</summary>
    private static string Describe(Piece piece, Tier tier) => ModEntry.I18n.Get($"outfit.{piece.ToString().ToLowerInvariant()}.desc");

    /// <summary>What a piece does, one line per bonus; the SkillfulClothes lines only when that setting is on.</summary>
    private static string Bonuses(Piece piece, Tier tier)
    {
        List<string> lines = new();
        string Get(string key, object tokens = null) => tokens == null ? ModEntry.I18n.Get(key) : ModEntry.I18n.Get(key, tokens);
        switch (piece)
        {
            case Piece.Hat:
                lines.Add(tier == Tier.Default ? Get("outfit.bonus.see.base") : Get("outfit.bonus.see", new { tier = Get($"tier.{tier}") }));
                break;
            case Piece.Shirt:
                lines.Add(Get("outfit.bonus.quiet", new { n = At(ShirtQuiet, tier) }));
                break;
            case Piece.Pants:
                lines.Add(Get("outfit.bonus.xp", new { n = At(Config.TrashPantsXpPercent, tier) }));
                break;
            case Piece.Boots:
                lines.Add(Get("outfit.bonus.rush", new { n = At(Config.TrashBootsRushSpeed, tier).ToString("0.##"), s = At(Config.TrashBootsRushSeconds, tier).ToString("0.##") }));
                break;
        }
        lines.Add(Get("outfit.bonus.set"));
        return string.Join("^", lines);
    }

    /// <summary>GI-024: the game's own trash-can shirt (found by name), if it has one.</summary>
    public static bool IsVanillaTrashShirt(string itemId)
    {
        if (itemId == null || !itemId.StartsWith("(S)"))
            return false;
        return VanillaTrashShirt() == itemId;
    }

    private static string CachedTrashShirt;
    public static string VanillaTrashShirt()
    {
        if (CachedTrashShirt != null)
            return CachedTrashShirt == "" ? null : CachedTrashShirt;
        CachedTrashShirt = "";
        try
        {
            foreach (var pair in DataLoader.Shirts(Game1.content))
            {
                if (pair.Key.StartsWith(ModEntry.ModId))
                    continue;
                if ((pair.Value.Name ?? "").Replace(" ", "").Contains("TrashCan", StringComparison.OrdinalIgnoreCase))
                {
                    CachedTrashShirt = "(S)" + pair.Key;
                    break;
                }
            }
        }
        catch { }
        return CachedTrashShirt == "" ? null : CachedTrashShirt;
    }

    /// <summary>GI-024: the SkillfulClothes bonuses as stat rows in the tooltip (an icon and a line each, like boots' Defense), not description text.</summary>
    public static List<(Texture2D Texture, Rectangle Source, string Text)> StatRows(Item item)
    {
        List<(Texture2D, Rectangle, string)> rows = new();
        if (item == null)
            return rows;
        Rectangle Cursor(int index) => new(10 + index * 10, 428, 10, 10);
        string Get(string key, object tokens) => ModEntry.I18n.Get(key, tokens);
        Texture2D skillIcon = SpaceCore.Skills.GetSkill(ModEntry.Skill.SkillId)?.Icon;
        (Texture2D, Rectangle) skill = (skillIcon ?? Game1.mouseCursors, skillIcon?.Bounds ?? Cursor(4));

        // BR-146: each piece's own bonus as a short row, in the style of SkillfulClothes
        Piece? piece = TierOf(item, Piece.Hat) != null ? Piece.Hat : TierOf(item, Piece.Shirt) != null ? Piece.Shirt : TierOf(item, Piece.Pants) != null ? Piece.Pants : TierOf(item, Piece.Boots) != null ? Piece.Boots : null;
        if (piece == null)
            return rows;
        Tier tier = TierOf(item, piece.Value).Value;
        switch (piece.Value)
        {
            case Piece.Hat:
                rows.Add((skill.Item1, skill.Item2, tier == Tier.Default ? Get("outfit.row.see.base", null) : Get("outfit.row.see", new { tier = Get($"tier.{tier}", null) })));
                break;
            case Piece.Shirt:
                rows.Add((skill.Item1, skill.Item2, Get("outfit.row.quiet", new { n = At(ShirtQuiet, tier) })));
                break;
            case Piece.Pants:
                rows.Add((skill.Item1, skill.Item2, Get("outfit.row.xp", new { n = At(Config.TrashPantsXpPercent, tier) })));
                break;
            case Piece.Boots:
                rows.Add((Game1.mouseCursors, Cursor(9), Get("outfit.row.rush", new { n = At(Config.TrashBootsRushSpeed, tier).ToString("0.##"), s = At(Config.TrashBootsRushSeconds, tier).ToString("0.##") })));
                break;
        }
        AddSkillful(rows, item, Cursor, Get, skillIcon);
        foreach (string set in new[] { "goblin", "therapy" }) // GI-074: Mistaken Identity is gone
            rows.Add((skill.Item1, skill.Item2, Get($"outfit.row.set.{set}", null)));
        return rows;
    }

    private static void AddSkillful(List<(Texture2D, Rectangle, string)> rows, Item item, Func<int, Rectangle> Cursor, Func<string, object, string> Get, Texture2D skillIcon)
    {
        if (!SkillfulBonuses)
            return;
        if (TierOf(item, Piece.Hat) is Tier hat)
        {
            rows.Add((skillIcon ?? Game1.mouseCursors, skillIcon?.Bounds ?? Cursor(4), Get("outfit.stat.rattle", new { n = At(HatRattle, hat) })));
            rows.Add((Game1.mouseCursors, Cursor(10), Get("outfit.stat.defense", new { n = At(HatGuard, hat) })));
            rows.Add((Game1.mouseCursors, Cursor(14), Get("outfit.stat.immunity", new { n = At(HatGuard, hat) })));
        }
        else if (TierOf(item, Piece.Shirt) is Tier shirt)
        {
            if (At(ShirtBinning, shirt) > 0)
                rows.Add((skillIcon ?? Game1.mouseCursors, skillIcon?.Bounds ?? Cursor(4), Get("outfit.stat.binning", new { n = At(ShirtBinning, shirt) })));
            rows.Add((Game1.mouseCursors, Cursor(10), Get("outfit.stat.defense", new { n = 2 + (int)shirt })));
        }
        else if (TierOf(item, Piece.Pants) is Tier pants)
        {
            rows.Add((Game1.mouseCursors, Cursor(4), Get("outfit.stat.luck", new { n = (1 + 0.25 * (int)pants).ToString("0.##") })));
            rows.Add((Game1.mouseCursors, Cursor(14), Get("outfit.stat.immunity", new { n = 2 + (int)pants })));
        }
    }

    public static void TooltipSpace_Postfix(Item __instance, SpriteFont font, int minWidth, int horizontalBuffer, int startingHeight, ref Point __result)
    {
        if (__instance is not (StardewValley.Objects.Hat or StardewValley.Objects.Clothing or StardewValley.Objects.Boots))
            return;
        var rows = StatRows(__instance);
        if (rows.Count == 0)
            return;
        int width = rows.Max(p => (int)font.MeasureString(p.Text).X + 52 + horizontalBuffer);
        __result = new Point(Math.Max(Math.Max(minWidth, __result.X), width), (__result.Y != 0 ? __result.Y : startingHeight) + rows.Count * 48 + 8);
    }

    public static void Tooltip_Postfix(Item __instance, SpriteBatch spriteBatch, ref int x, ref int y, SpriteFont font, float alpha)
    {
        if (__instance is not (StardewValley.Objects.Hat or StardewValley.Objects.Clothing or StardewValley.Objects.Boots))
            return;
        foreach ((Texture2D texture, Rectangle source, string text) in StatRows(__instance))
        {
            float scale = 40f / Math.Max(source.Width, source.Height);
            Utility.drawWithShadow(spriteBatch, texture, new Vector2(x + 16 + 4, y + 16 + 4), source, Color.White, 0f, Vector2.Zero, scale, flipped: false, 1f);
            Utility.drawTextWithShadow(spriteBatch, text, font, new Vector2(x + 16 + 52, y + 16 + 12), Game1.textColor * 0.9f * alpha);
            y += (int)Math.Max(font.MeasureString("TT").Y, 48f);
        }
    }

    /*********
    ** Art
    *********/
    /// <summary>The shirt's greys with the light shades swapped for a tier's colour.</summary>
    private static Dictionary<Color, Color> TierPalette(Tier tier)
    {
        Dictionary<Color, Color> map = new();
        if (tier == Tier.Default)
            return map;
        Color accent = tier.GetColor();
        map[Ramp[5]] = Color.Lerp(accent, Color.White, 0.45f);
        map[Ramp[4]] = accent;
        map[Ramp[3]] = Color.Lerp(accent, Ramp[3], 0.55f);
        return map;
    }

    private static Color[] Recolour(Color[] data, Tier tier)
    {
        Dictionary<Color, Color> map = TierPalette(tier);
        Color[] result = (Color[])data.Clone();
        if (map.Count == 0)
            return result;
        for (int i = 0; i < result.Length; i++)
        {
            Color c = result[i];
            if (c.A == 255 && map.TryGetValue(c, out Color swap))
                result[i] = swap;
        }
        return result;
    }

    /// <summary>A region of a game texture repainted in the shirt's greys (brightness picks the shade, every other column a shade darker for the ribs), then one copy per tier side by side.</summary>
    private static Texture2D BuildStrip(Texture2D source, Rectangle region)
    {
        region = Rectangle.Intersect(region, source.Bounds);
        Color[] data = new Color[region.Width * region.Height];
        source.GetData(0, region, data, 0, data.Length);
        for (int i = 0; i < data.Length; i++)
        {
            Color c = data[i];
            if (c.A == 0)
                continue;
            int x = i % region.Width;
            float light = (0.299f * c.R + 0.587f * c.G + 0.114f * c.B) * 255f / Math.Max(1, (int)c.A);
            int shade = light < 70 ? 0 : light < 110 ? 1 : light < 155 ? 2 : light < 195 ? 3 : light < 230 ? 4 : 5;
            if (shade >= 2 && x % 2 == 1)
                shade = Math.Max(2, shade - 1);
            data[i] = c.A == 255 ? Ramp[shade] : new Color(Ramp[shade].R * c.A / 255, Ramp[shade].G * c.A / 255, Ramp[shade].B * c.A / 255, c.A);
        }
        int count = Tiers.Count();
        Texture2D result = new(Game1.graphics.GraphicsDevice, region.Width * Math.Min(count, 10), region.Height * ((count + 9) / 10));
        foreach (Tier tier in Tiers)
        {
            int i = (int)tier;
            result.SetData(0, new Rectangle(i % 10 * region.Width, i / 10 * region.Height, region.Width, region.Height), Recolour(data, tier), 0, data.Length);
        }
        return result;
    }

    /// <summary>One 4-pixel shoe colour row per tier, darkest first.</summary>
    private static Texture2D BuildBootColors()
    {
        int count = Tiers.Count();
        Texture2D colors = new(Game1.graphics.GraphicsDevice, 4, count);
        Color[] data = new Color[4 * count];
        foreach (Tier tier in Tiers)
        {
            Color[] row = Recolour(new[] { Ramp[0], Ramp[2], Ramp[3], Ramp[4] }, tier);
            Array.Copy(row, 0, data, (int)tier * 4, 4);
        }
        colors.SetData(data);
        return colors;
    }

    /*********
    ** What the player is wearing
    *********/
    private static Tier? TierOf(Item item, Piece piece)
    {
        if (item == null)
            return null;
        foreach (Tier tier in Tiers)
        {
            if (item.QualifiedItemId == Qualified(piece, tier))
                return tier;
        }
        return null;
    }

    /// <summary>GI-039: which piece (0 hat, 1 shirt, 2 pants, 3 boots) and tier an item is, if it's trash clothing.</summary>
    public static (int Piece, Tier Tier)? Identify(Item item)
    {
        foreach (Piece piece in Enum.GetValues<Piece>())
        {
            if (TierOf(item, piece) is Tier tier)
                return ((int)piece, tier);
        }
        return null;
    }

    public static Tier? HatTier(Farmer who) => TierOf(who?.hat.Value, Piece.Hat);
    public static Tier? ShirtTier(Farmer who) => TierOf(who?.shirtItem.Value, Piece.Shirt);
    public static Tier? PantsTier(Farmer who) => TierOf(who?.pantsItem.Value, Piece.Pants);
    public static Tier? BootsTier(Farmer who) => TierOf(who?.boots.Value, Piece.Boots);

    /// <summary>The set tier (the lowest of the four), or null without the full set.</summary>
    public static Tier? SetTier(Farmer who)
    {
        Tier?[] tiers = { HatTier(who), ShirtTier(who), PantsTier(who), BootsTier(who) };
        return tiers.All(t => t.HasValue) ? tiers.Min() : null;
    }

    public static bool WearingFullSet(Farmer who) => SetTier(who).HasValue;

    /// <summary>Hat: cans whose (effective) tier the hat covers show what's in them.</summary>
    public static bool HatSeesInto(Farmer who, Tier canTier) => HatTier(who) is Tier hat && canTier <= hat;

    /// <summary>Shirt: tiles taken off the noise of a search.</summary>
    public static int NoiseReduction(Farmer who) => ShirtTier(who) is Tier t ? At(ShirtQuiet, t) : 0;

    /// <summary>Hat (SkillfulClothes bonus): extra tiles at which a rattling lid is noticed.</summary>
    public static int RattleRangeBonus(Farmer who) => SkillfulBonuses && HatTier(who) is Tier t ? At(HatRattle, t) : 0;

    /// <summary>Pants: extra Binning XP, rounded up so it is always at least 1.</summary>
    public static int ExtraExperience(Farmer who, int amount)
    {
        if (amount <= 0 || PantsTier(who) is not Tier t)
            return 0;
        return (int)Math.Ceiling(amount * At(Config.TrashPantsXpPercent, t) / 100.0);
    }

    /*********
    ** Bonuses that need applying
    *********/
    private static string GuardBuffId => $"{ModEntry.ModId}.TrashClothes";
    private static string RushBuffId => $"{ModEntry.ModId}.TrashRush";
    private static readonly PerScreen<string> LastGuardSignatureScreens = new();
    private static string LastGuardSignature { get => LastGuardSignatureScreens.Value; set => LastGuardSignatureScreens.Value = value; }
    private static readonly PerScreen<double> LastSearchMsScreens = new(() => -100000);
    private static double LastSearchMs { get => LastSearchMsScreens.Value; set => LastSearchMsScreens.Value = value; }

    /// <summary>After a search or a ransack: the boots' rush, and the Transformer timer (GI-074); <paramref name="spotted"/>: someone saw it.</summary>
    public static void OnSearched(Farmer who, bool spotted = false)
    {
        if (who != Game1.player)
            return;
        LastSearchMs = Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
        StartOrShortenTimer(who, spotted);
        if (BootsTier(who) is Tier t)
        {
            float speed = At(Config.TrashBootsRushSpeed, t);
            if (speed > 0)
            {
                who.applyBuff(new Buff(RushBuffId, "trash boots", ModEntry.I18n.Get("outfit.boots.name"), (int)(At(Config.TrashBootsRushSeconds, t) * 1000), Game1.buffsIcons, 9, new BuffEffects { Speed = { Value = speed } }, displayName: ModEntry.I18n.Get("outfit.rush")));
            }
        }
    }

    /// <summary>The SkillfulClothes-flavoured bonuses as one hidden buff, rebuilt only when what the player wears changes.</summary>
    private static void UpdateGuardBuff(Farmer who)
    {
        Tier? hat = HatTier(who), shirt = ShirtTier(who), pants = PantsTier(who);
        string signature = SkillfulBonuses ? $"{hat}|{shirt}|{pants}" : "";
        bool wanted = signature != "" && (hat != null || shirt != null || pants != null);
        if (signature == LastGuardSignature && (!wanted || who.buffs.IsApplied(GuardBuffId)))
            return; // the game clears every buff overnight, so check that ours is still there
        LastGuardSignature = signature;
        who.buffs.Remove(GuardBuffId);
        if (!SkillfulBonuses || (hat == null && shirt == null && pants == null))
            return;

        BuffEffects effects = new();
        if (hat is Tier h)
        {
            effects.Defense.Value += At(HatGuard, h);
            effects.Immunity.Value += At(HatGuard, h);
        }
        if (shirt is Tier s)
            effects.Defense.Value += 2 + (int)s;
        if (pants is Tier p)
        {
            effects.LuckLevel.Value += 1 + 0.25f * (int)p;
            effects.Immunity.Value += 2 + (int)p;
        }
        Buff buff = new(GuardBuffId, "trash clothes", ModEntry.I18n.Get("outfit.set.name"), Buff.ENDLESS, effects: effects) { visible = false };
        Dictionary<string, string> fields = new();
        if (shirt is Tier st && At(ShirtBinning, st) > 0)
            fields[$"spacechase0.SpaceCore.SkillBuff.{ModEntry.Skill.SkillId}"] = At(ShirtBinning, st).ToString();
        who.applyBuff(fields.Count > 0 ? new SpaceCore.Skills.SkillBuff(buff, GuardBuffId, fields) { visible = false } : buff);
    }

    /*********
    ** Set bonuses
    *********/
    // GI-074 / D-055: Transformer. After a search, stand still (within 1.5 tiles) and you become a can: 2 s after the first search,
    // 0.75 s less for each further one. Being spotted first cancels it. As a can nobody spots you; you can shuffle about
    // (the can waddles), but moving more than 1.5 tiles before standing still for a second, talking to someone, using a tool,
    // sitting down, leaving the map, or 30 s without searching anything turns you back.
    private static readonly PerScreen<double> TimerLeftMsScreens = new(() => -1);
    private static double TimerLeftMs { get => TimerLeftMsScreens.Value; set => TimerLeftMsScreens.Value = value; }
    private static readonly PerScreen<Vector2> TimerOriginScreens = new();
    private static Vector2 TimerOrigin { get => TimerOriginScreens.Value; set => TimerOriginScreens.Value = value; }
    private static readonly PerScreen<bool> IsCanScreens = new();
    private static bool IsCan { get => IsCanScreens.Value; set => IsCanScreens.Value = value; }
    private static readonly PerScreen<Vector2> LastCanPositionScreens = new();
    private static Vector2 LastCanPosition { get => LastCanPositionScreens.Value; set => LastCanPositionScreens.Value = value; }
    private static readonly PerScreen<double> CanMovedPxScreens = new();
    private static double CanMovedPx { get => CanMovedPxScreens.Value; set => CanMovedPxScreens.Value = value; }
    private static readonly PerScreen<double> StillSinceMsScreens = new();
    private static double StillSinceMs { get => StillSinceMsScreens.Value; set => StillSinceMsScreens.Value = value; }

    /// <summary>Transformer: whether the local player is currently a trash can. Nobody sees a can searching, and investigators don't find one.</summary>
    public static bool IsTrashForm(Farmer who) => who == Game1.player && IsCan;

    /// <summary>BR-121: set on the player while they are a can ("texture|sprite"), so every machine draws the can instead of them.</summary>
    public static string HiddenKey => ItemManager.ItemId("TrashForm");
    public static bool IsHidden(Farmer who) => who?.modData != null && who.modData.ContainsKey(HiddenKey);

    private static double NowMs => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;
    private static bool Busy(Farmer who) => who.UsingTool || who.IsSitting() || who.isRidingHorse() || who.swimming.Value || Game1.eventUp
        || (Game1.activeClickableMenu is StardewValley.Menus.DialogueBox && Game1.currentSpeaker != null);

    /// <summary>A search or ransack: starts (or shortens) the timer; <paramref name="spotted"/> cancels it.</summary>
    private static void StartOrShortenTimer(Farmer who, bool spotted)
    {
        if (IsCan || !Config.BecomeTrash || !WearingFullSet(who))
            return;
        if (spotted)
        {
            TimerLeftMs = -1;
            return;
        }
        if (TimerLeftMs < 0)
        {
            TimerLeftMs = Config.TransformerSeconds * 1000;
            TimerOrigin = who.Position;
        }
        else
            TimerLeftMs -= Config.TransformerSearchCutSeconds * 1000;
    }

    /// <summary>Someone spotted the player (a search, or an investigator arriving): no turning into a can this time.</summary>
    public static void OnSpotted(Farmer who)
    {
        if (who == Game1.player && !IsCan)
            TimerLeftMs = -1;
    }

    /// <summary>Every tick.</summary>
    public static void Update(UpdateTickedEventArgs e)
    {
        if (!Context.IsWorldReady)
            return;
        Farmer who = Game1.player;
        double dt = Game1.currentGameTime?.ElapsedGameTime.TotalMilliseconds ?? 16.7;
        if (IsCan)
        {
            // D-055: shuffling is fine; 1.5 tiles of moving without a full second's rest gives you away
            float moved = Vector2.Distance(who.Position, LastCanPosition);
            LastCanPosition = who.Position;
            if (moved > 0.01f)
            {
                CanMovedPx += moved;
                StillSinceMs = NowMs;
            }
            else if (NowMs - StillSinceMs >= 1000)
                CanMovedPx = 0;
            if (CanMovedPx > 1.5 * 64 || Busy(who) || !WearingFullSet(who) || NowMs - LastSearchMs > Config.TransformerMaxSeconds * 1000)
                Restore(who, poof: true);
            return;
        }
        if (TimerLeftMs >= 0)
        {
            if (!Config.BecomeTrash || !WearingFullSet(who) || Busy(who) || Vector2.Distance(who.Position, TimerOrigin) > 1.5f * 64)
                TimerLeftMs = -1;
            else
            {
                TimerLeftMs -= dt;
                if (TimerLeftMs <= 0)
                {
                    TimerLeftMs = -1;
                    Become(who);
                }
            }
        }
        if (e.IsMultipleOf(30))
        {
            UpdateGuardBuff(who);
            if (WearingFullSet(who))
            {
                // Exposure Therapy: no Slimed, no Nauseated
                who.buffs.Remove(Buff.slimed);
                who.buffs.Remove(Buff.nauseous);
            }
        }
    }

    private static string LastCanStyleKey => $"{ModEntry.ModId}/LastCanStyle";

    /// <summary>GI-078: remember the material of the last can this player searched (kept with the save).</summary>
    public static void RememberCanStyle(Farmer who, int style)
    {
        if (who != null)
            who.modData[LastCanStyleKey] = Math.Clamp(style, 0, 1).ToString();
    }

    private static void Become(Farmer who)
    {
        GameLocation location = who.currentLocation;
        if (location == null || SetTier(who) is not Tier tier || HatTier(who) is not Tier hat)
            return;
        IsCan = true;
        LastCanPosition = who.Position;
        CanMovedPx = 0;
        StillSinceMs = NowMs;
        Poof(location, who);

        // GI-078: the last can this player searched decides wood or metal (before any search, the nearest can within 12 tiles);
        // GI-074: the set's tier (lowest piece) decides the band, the hat's tier the handle
        int style;
        if (who.modData.TryGetValue(LastCanStyleKey, out string remembered) && int.TryParse(remembered, out int last))
            style = last;
        else
        {
            BinInfo nearest = ModEntry.Bins.Known.Values
                .Where(p => p.Location == location.NameOrUniqueName && Vector2.Distance(new Vector2(p.X, p.Y), who.Tile) <= 12f)
                .OrderBy(p => Vector2.Distance(new Vector2(p.X, p.Y), who.Tile))
                .FirstOrDefault();
            style = nearest?.Style ?? 0;
        }
        int look = CanArt.Look(style, 0, tier, hat, open: false);
        string texture = CanArt.TilesAsset(CanArt.Seasons[CanArt.SeasonFor(location)]).Replace('/', '\\');
        who.modData[HiddenKey] = $"{texture}|{look}";
    }

    /// <summary>
    /// Draw a disguised player as their can (patched into Farmer.draw, so every player sees it): bottom edge at their feet (GI-074),
    /// rocking a little while they shuffle about (D-055).
    /// </summary>
    public static void DrawTrashForm(Farmer who, SpriteBatch b)
    {
        if (!who.modData.TryGetValue(HiddenKey, out string raw))
            return;
        string[] parts = raw.Split('|');
        if (parts.Length < 2 || !int.TryParse(parts[1], out int look))
            return;
        Texture2D texture = Game1.content.Load<Texture2D>(parts[0]);
        Rectangle feet = who.GetBoundingBox();
        Rectangle source = new(look % CanArt.Columns * 16, look / CanArt.Columns * 32, 16, 32);
        float rock = who.isMoving() ? MathF.Sin((float)(NowMs / 110.0)) * 0.07f : 0f;
        b.Draw(texture, Game1.GlobalToLocal(Game1.viewport, new Vector2(feet.Center.X, feet.Bottom)), source, Color.White, rock, new Vector2(8f, 32f), 4f, SpriteEffects.None, Math.Max(0f, feet.Bottom / 10000f));
    }

    /// <summary>Back at the title screen: never carry a disguise into the next save.</summary>
    public static void ResetForTitle()
    {
        Game1.player?.modData.Remove(HiddenKey);
        IsCan = false;
        TimerLeftMs = -1;
        LastGuardSignature = null;
    }

    /// <summary>Turn the player back. Safe to call at any time.</summary>
    public static void Restore(Farmer who, bool poof)
    {
        TimerLeftMs = -1;
        if (!IsCan || who == null)
            return;
        IsCan = false;
        who.modData.Remove(HiddenKey);
        GameLocation location = who.currentLocation;
        if (poof && location != null)
            Poof(location, who);
    }

    private static void Poof(GameLocation location, Farmer who)
    {
        location.playSound("trashcanlid");
        location.playSound("dustMeep");
        for (int i = 0; i < 3; i++)
        {
            Game1.Multiplayer.broadcastSprites(location, new TemporaryAnimatedSprite(5, who.Position + new Vector2(Game1.random.Next(-24, 25), -32 + Game1.random.Next(-24, 25)), Color.LightGray, 8, flipped: i % 2 == 0, 70f)
            {
                layerDepth = (who.StandingPixel.Y + 8) / 10000f,
                delayBeforeAnimationStart = i * 60
            });
        }
    }

    private static string FoundKey => $"{ModEntry.ModId}/TrashClothesFound";

    /// <summary>GI-024: an epic find in a metal can may come with a base piece the player hasn't had from a can yet (each piece once per player).</summary>
    public static void TryEpicDrop(GameLocation location, Vector2 can, Farmer who)
    {
        if (Game1.random.NextDouble() >= Config.TrashClothingEpicChance)
            return;
        HashSet<string> found = new((who.modData.TryGetValue(FoundKey, out string raw) ? raw : "").Split(',', StringSplitOptions.RemoveEmptyEntries));
        List<Piece> missing = Enum.GetValues<Piece>().Where(p => !found.Contains(p.ToString())).ToList();
        if (missing.Count == 0)
            return;
        Piece piece = Game1.random.ChooseFrom(missing);
        found.Add(piece.ToString());
        who.modData[FoundKey] = string.Join(",", found);
        Vector2 aim = who.getStandingPosition();
        DelayedAction.functionAfterDelay(() => BinManager.TossToward(location, can, who, ItemRegistry.Create(Qualified(piece, Tier.Default)), aim), 200); // just behind the find itself
        Game1.addHUDMessage(HUDMessage.ForCornerTextbox(ModEntry.I18n.Get("outfit.found")));
    }

    public static void GiveAll(Farmer who, Tier tier = Tier.Default)
    {
        foreach (Piece piece in Enum.GetValues<Piece>())
            who.addItemByMenuIfNecessary(ItemRegistry.Create(Qualified(piece, tier)));
    }
}
