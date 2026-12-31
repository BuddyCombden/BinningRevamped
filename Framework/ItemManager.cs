using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.BigCraftables;
using StardewValley.GameData.GarbageCans;
using StardewValley.GameData.Machines;
using StardewValley.GameData.Objects;
using StardewValley.Menus;
using StardewValley.Tools;

namespace BinningRevamped.Framework;

/// <summary>Custom items, recipes, hats, machine rules and the legacy can loot tables, all injected through the content pipeline.</summary>
internal sealed class ItemManager
{
    private readonly IModHelper Helper;
    private readonly IMonitor Monitor;
    private ModConfig Config => ModEntry.Config;
    private readonly Dictionary<string, LegacyCan> LegacyCans;
    private readonly MachineFile Machines;

    /// <summary>Machines carried over from Binning Skill (D-018): assets/machines.json.</summary>
    public sealed class MachineFile
    {
        public Dictionary<string, int> BigCraftables { get; set; } = new();
        public Dictionary<string, MachineRecipe> Recipes { get; set; } = new();
        public Dictionary<string, MachineData> Machines { get; set; } = new();
    }

    public sealed class MachineRecipe
    {
        public string Ingredients { get; set; }
        public string RecyclerIngredients { get; set; }
        public int Level { get; set; }
        /// <summary>If set, the recipe comes with this profession instead of a level (GI-015: Bin Addict for the trash cans).</summary>
        public string Profession { get; set; }
    }

    /// <summary>Machines the Recycling Master's double-output chance and recycling XP apply to.</summary>
    public static bool IsRecycler(string qualifiedId) => qualifiedId == "(BC)20" || qualifiedId == $"(BC){ItemId("AdvancedRecyclingMachine")}";

    /// <summary>This mod's trash items and their sprite index in assets/Items.png, row 1 (GI-014). Art is the vanilla decor art.</summary>
    private static readonly (string Name, int Sprite)[] TrashItems =
    {
        ("PlasticBag", 0), ("AluminumCan", 1), ("Tire", 2), ("BlueBottle", 3), ("GreenBottle", 4),
        ("MessyShirt", 5), ("MessyShorts", 6), ("Wrapper", 7), ("SixPackRings", 8)
    };
    private const string SveId = "FlashShifter.StardewValleyExpandedCP";

    /// <summary>One possible Recycling Machine result for a trash item (assets/recycling.json).</summary>
    public sealed class RecycleRow
    {
        public string Id { get; set; }
        public string Item { get; set; }
        public float Chance { get; set; }
        public int Min { get; set; } = 1;
        public int Max { get; set; } = 1;
        public string Mod { get; set; }
        public string ElseTo { get; set; }
    }
    private readonly Dictionary<string, List<RecycleRow>> Recycling;

    /// <summary>F-LOOT-02 basics ladder: artifact → (output item, stack).</summary>
    private static readonly (string Input, string Output, int Stack)[] ArtifactRecycling =
    {
        ("96", "382", 3),  // Dwarf Scroll I → Coal
        ("97", "334", 1),  // Dwarf Scroll II → Copper Bar
        ("98", "335", 1),  // Dwarf Scroll III → Iron Bar
        ("99", "336", 1),  // Dwarf Scroll IV → Gold Bar
        ("110", "335", 1), // Rusty Spoon → Iron Bar
        ("111", "335", 1), // Rusty Spur → Iron Bar
        ("112", "335", 1), // Rusty Cog → Iron Bar
        ("100", "330", 5), // Chipped Amphora → Clay
        ("118", "338", 1)  // Glass Shards → Refined Quartz
    };

    public ItemManager(IModHelper helper, IMonitor monitor)
    {
        this.Helper = helper;
        this.Monitor = monitor;
        this.LegacyCans = helper.Data.ReadJsonFile<Dictionary<string, LegacyCan>>("assets/legacy_cans.json") ?? new();
        this.Recycling = helper.Data.ReadJsonFile<Dictionary<string, List<RecycleRow>>>("assets/recycling.json") ?? new();
        try
        {
            string raw = System.IO.File.ReadAllText(System.IO.Path.Combine(helper.DirectoryPath, "assets", "machines.json")).Replace("{{ModId}}", ModEntry.ModId);
            this.Machines = Newtonsoft.Json.JsonConvert.DeserializeObject<MachineFile>(raw) ?? new MachineFile();
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't read assets/machines.json; the ported machines are disabled. {ex.Message}", LogLevel.Warn);
            this.Machines = new MachineFile();
        }
    }

    public static string ItemId(string name) => $"{ModEntry.ModId}_{name}";
    public static string ModuleId(Tier tier) => ItemId($"Module_{tier}");
    /// <summary>GI-036: the Garbage Gilder replaced the Dirty Scraper; the old ID is kept only to convert old copies.</summary>
    public static string ScraperId => ItemId("ModuleRemover");
    public static string LegacyScraperId => ItemId("DirtyScraper");
    /// <summary>GI-041: the Module Remover replaced the Garbage Gilder (0.16.0), which replaced the Dirty Scraper.</summary>
    public static string GilderId => ItemId("GarbageGilder");
    public static string PickerId(Tier tier) => ItemId($"Picker_{tier}");

    /// <summary>BR-080: the picker is a power, not an inventory item. Its tier lives on the player; -1 or missing means none.</summary>
    public static string PickerKey => ItemId("PickerTier");
    public static string PickerMail => ItemId("HasPicker");

    /// <summary>The player's trash picker tier, if they have one (D-024, BR-080).</summary>
    public static Tier? GetPickerTier(Farmer who)
    {
        if (who?.modData == null || !who.modData.TryGetValue(PickerKey, out string raw) || !int.TryParse(raw, out int tier) || tier < 0)
            return null;
        return (Tier)Math.Min(tier, TierExtensions.Count - 1);
    }

    /// <summary>GI-055: the picker whose effects are on (null when switched off). Defaults to the best one you have.</summary>
    public static string ActiveKey => ItemId("PickerActive");
    public static Tier? GetActivePicker(Farmer who)
    {
        if (GetPickerTier(who) is not Tier owned)
            return null;
        if (who.modData.TryGetValue(ActiveKey, out string raw) && int.TryParse(raw, out int active))
            return active < 0 ? null : (Tier)Math.Min(active, (int)owned);
        return owned;
    }

    /// <summary>Switch to a picker you own, or off with null.</summary>
    public static void SetActivePicker(Farmer who, Tier? tier)
    {
        who.modData[ActiveKey] = tier.HasValue ? ((int)tier.Value).ToString() : "-1";
        if (who.IsLocalPlayer)
            Game1.addHUDMessage(new HUDMessage(tier.HasValue
                ? ModEntry.I18n.Get("picker.active", new { tier = tier.Value == Tier.Default ? ModEntry.I18n.Get("item.Picker.name_basic") : ModEntry.I18n.Get("item.Picker.name", new { tier = ModEntry.I18n.Get($"tier.{tier.Value}") }) })
                : ModEntry.I18n.Get("picker.off")) { noIcon = true });
    }

    /// <summary>The hotkey: off, or back on to the last picker used.</summary>
    public static void TogglePicker(Farmer who)
    {
        if (GetPickerTier(who) is not Tier owned)
            return;
        string lastKey = ItemId("PickerLast");
        if (GetActivePicker(who) is Tier on)
        {
            who.modData[lastKey] = ((int)on).ToString();
            SetActivePicker(who, null);
        }
        else
        {
            Tier back = who.modData.TryGetValue(lastKey, out string raw) && int.TryParse(raw, out int last) && last >= 0 ? (Tier)Math.Min(last, (int)owned) : owned;
            SetActivePicker(who, back);
        }
        Game1.playSound("smallSelect");
    }

    /// <summary>Give the player a picker of this tier, or take it away with null. Updates the Special Items & Powers tab.</summary>
    public static void SetPickerTier(Farmer who, Tier? tier)
    {
        if (tier == null)
        {
            who.modData.Remove(PickerKey);
            who.mailReceived.Remove(PickerMail);
        }
        else
        {
            who.modData[PickerKey] = ((int)tier.Value).ToString();
            who.modData[ActiveKey] = ((int)tier.Value).ToString(); // GI-055: a new picker is switched on
            who.mailReceived.Add(PickerMail);
        }
        SyncPickerFlags(who);
        if (who.IsLocalPlayer)
            ModEntry.Instance.Helper.GameContent.InvalidateCache("Data/Powers");
    }

    /// <summary>Picker numbers by tier (BR-080): how many tiles past normal reach, and how much louder.</summary>
    public static int PickerReach(Tier tier) => At(ModEntry.Config.PickerReach, (int)tier);
    public static int PickerNoise(Tier tier) => At(ModEntry.Config.PickerNoiseAdded, (int)tier);
    private static int At(int[] values, int index) => values == null || values.Length == 0 ? 0 : values[Math.Clamp(index, 0, values.Length - 1)];

    /// <summary>GI-041: the Composter has three looks: empty, working, done (sheet cells 0, 1, 2).</summary>
    public static void UpdateComposters(GameLocation location)
    {
        if (location == null)
            return;
        string id = ItemId("Composter"), bin = ItemId("RecyclingBin");
        foreach (StardewValley.Object obj in location.objects.Values)
        {
            if (!obj.bigCraftable.Value || (obj.ItemId != id && obj.ItemId != bin))
                continue;
            // section G: the Recycling Bin shows its full look (cell 5) when something is ready
            int want = obj.ItemId == bin ? (obj.readyForHarvest.Value ? 5 : 4) : obj.readyForHarvest.Value ? 2 : obj.heldObject.Value != null || obj.MinutesUntilReady > 0 ? 1 : 0;
            if (obj.ParentSheetIndex != want)
                obj.ParentSheetIndex = want;
            if (obj.showNextIndex.Value)
                obj.showNextIndex.Value = false;
        }
    }

    /// <summary>Old pickers (items) become the power, and Dirty Scrapers made as objects become the tool. Run whenever the inventory changes.</summary>
    public static void ConvertCarried(Farmer who)
    {
        if (who?.Items == null)
            return;
        string pickerPrefix = ItemId("Picker_");
        for (int i = 0; i < who.Items.Count; i++)
        {
            Item item = who.Items[i];
            if (item == null)
                continue;
            if (item.QualifiedItemId.StartsWith("(O)" + pickerPrefix))
            {
                Tier tier = TierExtensions.Parse(item.ItemId.Substring(pickerPrefix.Length), Tier.Default);
                Tier? current = GetPickerTier(who);
                if (current == null || tier > current.Value)
                    SetPickerTier(who, tier);
                who.Items[i] = null;
            }
            else if (item.QualifiedItemId == "(BC)" + ItemId("Composter") && item is StardewValley.Object composter && composter.ParentSheetIndex != 0)
                composter.ParentSheetIndex = 0; // a carried composter shows its empty look
            else if (NeedsConversion(item))
                who.Items[i] = ItemRegistry.Create("(T)" + ScraperId); // GI-036: old scrapers become the Gilder
        }
    }

    /// <summary>Old scrapers, Gilders and Removers made before the Remover became a pickaxe.</summary>
    public static bool NeedsConversion(Item item)
        => item != null && (item.QualifiedItemId == "(O)" + ScraperId || item.QualifiedItemId == "(O)" + LegacyScraperId || item.QualifiedItemId == "(T)" + LegacyScraperId
            || item.QualifiedItemId == "(T)" + GilderId || item.QualifiedItemId == "(O)" + GilderId || (item.QualifiedItemId == "(T)" + ScraperId && item is not StardewValley.Tools.Pickaxe));

    public static bool IsRemover(Item item) => item is StardewValley.Tools.Pickaxe && item.ItemId == ScraperId;

    /// <summary>Swap old removers anywhere in the world (chests, fridges, other players' saves) for the pickaxe kind.</summary>
    public static void ConvertEverywhere()
    {
        if (!Context.IsMainPlayer)
            return;
        Utility.ForEachItemContext((in StardewValley.Internal.ForEachItemContext context) =>
        {
            if (NeedsConversion(context.Item))
                context.ReplaceItemWith(ItemRegistry.Create("(T)" + ScraperId));
            return true;
        });
    }

    private void EditTools(IDictionary<string, StardewValley.GameData.Tools.ToolData> data)
    {
        // BR-077: the Dirty Scraper is a tool: one per slot, can't be shipped, trashed or placed
        foreach (string id in new[] { LegacyScraperId, GilderId, ScraperId })
        data[id] = id == ScraperId ? new StardewValley.GameData.Tools.ToolData
        {
            // the game's own pickaxe swing and in-hand drawing, from your sheet (five 16x32 swing frames, then the icon)
            ClassName = "Pickaxe",
            Name = id,
            DisplayName = ModEntry.I18n.Get("item.ModuleRemover.name"),
            Description = ModEntry.I18n.Get("item.ModuleRemover.desc"),
            Texture = $"Mods\\{ModEntry.ModId}\\ModuleRemover",
            SpriteIndex = 0,
            MenuSpriteIndex = RemoverIcon,
            UpgradeLevel = 0,
            SalePrice = -1,
            CanBeLostOnDeath = false
        } : new StardewValley.GameData.Tools.ToolData
        {
            ClassName = "GenericTool",
            Name = id,
            DisplayName = ModEntry.I18n.Get("item.ModuleRemover.name"),
            Description = ModEntry.I18n.Get("item.ModuleRemover.desc"),
            Texture = $"Mods\\{ModEntry.ModId}\\ModuleRemover",
            SpriteIndex = RemoverIcon,
            MenuSpriteIndex = RemoverIcon,
            UpgradeLevel = 0,
            SalePrice = -1,
            CanBeLostOnDeath = false
        };
    }

    /// <summary>BR-215: a mail flag per picker tier reached, for the per-tier powers.</summary>
    public static string PickerTierMail(Tier tier) => ItemId($"HasPicker{(int)tier}");

    public static void SyncPickerFlags(Farmer who)
    {
        if (who == null)
            return;
        int reached = GetPickerTier(who) is Tier t ? (int)t : -1;
        foreach (Tier tier in Enum.GetValues<Tier>())
        {
            if ((int)tier <= reached)
                who.mailReceived.Add(PickerTierMail(tier));
            else
                who.mailReceived.Remove(PickerTierMail(tier));
        }
    }

    private static void EditPowers(IDictionary<string, StardewValley.GameData.Powers.PowersData> data)
    {
        // BR-215: each picker is its own power, in tier order, shown once you have reached it
        data.Remove(ItemId("TrashPicker"));
        foreach (Tier tier in Enum.GetValues<Tier>())
        {
            string tierName = ModEntry.I18n.Get($"tier.{tier}");
            data[ItemId($"TrashPicker{(int)tier}")] = new StardewValley.GameData.Powers.PowersData
            {
                DisplayName = tier == Tier.Default ? ModEntry.I18n.Get("item.Picker.name_basic") : ModEntry.I18n.Get("item.Picker.name", new { tier = tierName }),
                Description = PickerDescription(tier),
                TexturePath = PickerTexture,
                TexturePosition = new Microsoft.Xna.Framework.Point(16 * (int)tier, 0),
                UnlockedCondition = $"PLAYER_HAS_MAIL Current {PickerTierMail(tier)} Received"
            };
        }
    }

    public static string PickerDescription(Tier tier)
    {
        int reach = PickerReach(tier), noise = PickerNoise(tier);
        string distance = ModEntry.I18n.Get(reach >= 3 ? "picker.reach.3" : reach == 2 ? "picker.reach.2" : "picker.reach.1");
        string louder = ModEntry.I18n.Get(noise >= 2 ? "picker.noise.2" : "picker.noise.1");
        string text = ModEntry.I18n.Get("picker.desc", new { distance, louder });
        if (tier > Tier.Default)
            text += " " + ModEntry.I18n.Get("picker.desc.tier", new { tier = ModEntry.I18n.Get($"tier.{tier}") });
        return text;
    }

    private static IEnumerable<Tier> ModuleTiers => Enum.GetValues<Tier>().Where(t => t != Tier.Default);

    /*********
    ** Content
    *********/
    public void OnAssetRequested(AssetRequestedEventArgs e)
    {
        string prefix = $"Mods/{ModEntry.ModId}/";
        if (e.NameWithoutLocale.StartsWith(prefix))
        {
            string name = e.NameWithoutLocale.Name.Substring(prefix.Length).Replace('\\', '/');
            string lower = name.ToLowerInvariant();
            int season = Array.FindIndex(CanArt.Seasons, p => lower.StartsWith(p + "_can"));
            if (season >= 0 && (lower.EndsWith("_cans") || lower.EndsWith("_canparts")))
            {
                bool parts = lower.EndsWith("_canparts");
                e.LoadFrom(() => CanArt.Build(this.Helper, season, parts), AssetLoadPriority.Medium);
                return;
            }
            string file = lower switch
            {
                "items" => "assets/Items.png",
                "pickersandmodules" => "assets/Pickers_and_upgrade_modules.png",
                "moduleremover" => "assets/upgrade_module_remover.png",
                "hats" => "assets/trash_hats.png",
                "machines" => "assets/machines.png",
                "piles" => "assets/trash_piles.png",
                "minemastery" => "assets/binning_mastery_cave.png",
                "junimohat" => "assets/junimo_trash_can_lid_hat.png",
                "junimoglasses" => "assets/junimo_broken_glasses.png",
                "junimocarry" => "assets/junimo_carry.png",
                "dumpster" => "assets/dumpster.png",
                "statsicons" => "assets/misc_binning_icons.png",
                "wallicons" => "assets/mastery_cave_wall_icons.png",
                "raritystars" => "assets/rarity_stars.png",
                "notifications" => "assets/notifications.png",
                "reactionicons" => "assets/reaction_indicators.png",
                _ => null
            };
            if (file != null)
                e.LoadFromModFile<Microsoft.Xna.Framework.Graphics.Texture2D>(file, AssetLoadPriority.Medium);
            if (lower == "machines")
            {
                // GI-078: the crafted Trash Bin and Wooden Trash Bin show the new can art in the inventory and the crafting menu too
                e.Edit(asset =>
                {
                    var image = asset.AsImage();
                    var cans = Game1.content.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(CanArt.TilesAsset(CanArt.Seasons[0]));
                    foreach ((string name, int style) in new[] { ("TrashBin", 0), ("WoodenTrashBin", 1) })
                    {
                        int cell = MachineSprites[name], columns = Math.Max(1, image.Data.Width / 16);
                        Microsoft.Xna.Framework.Rectangle target = new(cell % columns * 16, cell / columns * 32, 16, 32);
                        if (target.Bottom <= image.Data.Height)
                            image.PatchImage(cans, CanArt.LookSource(CanArt.Look(style, 0, Tier.Default, Tier.Default, open: false)), target, PatchMode.Replace);
                    }
                });
            }
            return;
        }

        if (e.NameWithoutLocale.IsEquivalentTo("Data/Objects"))
            e.Edit(asset => this.EditObjects(asset.AsDictionary<string, ObjectData>().Data));
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/CraftingRecipes"))
            e.Edit(asset => this.EditRecipes(asset.AsDictionary<string, string>().Data), AssetEditPriority.Late);
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/CookingRecipes"))
            e.Edit(asset =>
            {
                var recipes = asset.AsDictionary<string, string>().Data;
                // GI-035: Grilled Cheese is gone (the item stays so old ones still work); Fish Casserole at Binning 9
                recipes[ItemId("FishCasserole")] = $"-4 1 -6 1 Carrot 1//{ItemId("FishCasserole")}/{ModEntry.Skill.SkillId} 9/";
            });
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Tools"))
            e.Edit(asset => this.EditTools(asset.AsDictionary<string, StardewValley.GameData.Tools.ToolData>().Data));
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Powers"))
            e.Edit(asset => EditPowers(asset.AsDictionary<string, StardewValley.GameData.Powers.PowersData>().Data));
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Shops"))
            e.Edit(asset => this.EditShops(asset.AsDictionary<string, StardewValley.GameData.Shops.ShopData>().Data));
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/hats"))
            e.Edit(asset => this.EditHats(asset.AsDictionary<string, string>().Data));
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/Machines"))
            e.Edit(asset => this.EditMachines(asset.AsDictionary<string, MachineData>().Data), AssetEditPriority.Late);
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/BigCraftables"))
            e.Edit(asset => this.EditBigCraftables(asset.AsDictionary<string, BigCraftableData>().Data));
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/GarbageCans"))
            e.Edit(asset => this.EditGarbageCans(asset.GetData<GarbageCanData>()));
    }

    private void EditObjects(IDictionary<string, ObjectData> data)
    {
        string texture = $"Mods\\{ModEntry.ModId}\\Items";
        foreach ((string name, int sprite) in TrashItems)
        {
            data[ItemId(name)] = new ObjectData
            {
                Name = ItemId(name),
                DisplayName = ModEntry.I18n.Get($"item.{name}.name"),
                Description = ModEntry.I18n.Get($"item.{name}.desc"),
                Type = "Basic",
                Category = StardewValley.Object.junkCategory,
                Price = 0,
                Texture = texture,
                SpriteIndex = sprite,
                ContextTags = new List<string> { "trash_item", "binning_revamped_trash" }
            };
        }
        foreach (Tier tier in ModuleTiers)
        {
            string tierName = ModEntry.I18n.Get($"tier.{tier}");
            data[ModuleId(tier)] = new ObjectData
            {
                Name = ModuleId(tier),
                DisplayName = ModEntry.I18n.Get("item.Module.name", new { tier = tierName }),
                Description = ModEntry.I18n.Get("item.Module.desc", new { tier = tierName, below = ModEntry.I18n.Get($"tier.{tier - 1}") }),
                Type = "Crafting",
                Category = StardewValley.Object.CraftingCategory,
                Price = 50 * (int)tier,
                Texture = PickerTexture,
                SpriteIndex = 6 + (int)tier, // row 2, from copper (there is no base module)
                ContextTags = new List<string> { "binning_revamped_module", "not_placeable" }
            };
        }

        // Fish Casserole from Binning Skill: it raises the Binning level for a while (Grilled Cheese was removed in 0.25.0)
        foreach ((string name, int sprite, int price, string level) in new[] { ("FishCasserole", 11, 150, "3") })
        {
            Dictionary<string, string> buff = new() { [$"spacechase.SpaceCore.SkillBuff.{ModEntry.Skill.SkillId}"] = level };
            if (name == "FishCasserole" && this.Helper.ModRegistry.IsLoaded("drbirbdev.SocializingSkill"))
                buff["spacechase.SpaceCore.SkillBuff.drbirbdev.Socializing"] = "2";
            data[ItemId(name)] = new ObjectData
            {
                Name = ItemId(name),
                DisplayName = ModEntry.I18n.Get($"item.{name}.name"),
                Description = ModEntry.I18n.Get($"item.{name}.desc"),
                Type = "Cooking",
                Category = StardewValley.Object.CookingCategory,
                Price = price,
                Texture = $"Mods\\{ModEntry.ModId}\\Items",
                SpriteIndex = 14, // the end of row 2
                Edibility = 50,
                IsDrink = false,
                Buffs = new List<ObjectBuffData> { new() { Id = "Food", Duration = 500, CustomFields = buff } }
            };
        }

        // D-023: the Dirty Scraper takes fitted modules back off
        foreach (string id in new[] { LegacyScraperId, GilderId, ScraperId })
        data[id] = new ObjectData
        {
            Name = id,
            DisplayName = ModEntry.I18n.Get("item.ModuleRemover.name"),
            Description = ModEntry.I18n.Get("item.ModuleRemover.desc"),
            Type = "Crafting",
            Category = StardewValley.Object.CraftingCategory,
            Price = 60,
            Texture = $"Mods\\{ModEntry.ModId}\\ModuleRemover",
            SpriteIndex = RemoverIcon,
            CanBeGivenAsGift = false,
            ExcludeFromShippingCollection = true,
            ContextTags = new List<string> { "binning_revamped_tool", "not_giftable", "not_placeable" }
        };

        // D-024: trash pickers, one per tier
        foreach (Tier tier in Enum.GetValues<Tier>())
        {
            string tierName = ModEntry.I18n.Get($"tier.{tier}");
            data[PickerId(tier)] = new ObjectData
            {
                Name = PickerId(tier),
                DisplayName = tier == Tier.Default ? ModEntry.I18n.Get("item.Picker.name_basic") : ModEntry.I18n.Get("item.Picker.name", new { tier = tierName }),
                Description = tier == Tier.Default ? ModEntry.I18n.Get("item.Picker.desc_basic") : ModEntry.I18n.Get("item.Picker.desc", new { tier = tierName }),
                Type = "Crafting",
                Category = StardewValley.Object.CraftingCategory,
                Price = 0,
                Texture = PickerTexture,
                SpriteIndex = (int)tier,
                CanBeGivenAsGift = false,
                CanBeTrashed = false,
                ExcludeFromShippingCollection = true,
                ContextTags = new List<string> { "binning_revamped_tool", "binning_revamped_picker", "not_giftable", "prevent_loss_on_death", "not_placeable" }
            };
        }
    }

    private void EditShops(IDictionary<string, StardewValley.GameData.Shops.ShopData> data)
    {
        // GI-024: the raccoons trade the Garbage Hat for 20 Broken Glasses and the trash shirt for 20 Trash
        if (data.TryGetValue("Raccoon", out var raccoon) && !raccoon.Items.Any(p => p.Id == ItemId("RaccoonGarbageHat")))
        {
            raccoon.Items.Add(new StardewValley.GameData.Shops.ShopItemData { Id = ItemId("RaccoonGarbageHat"), ItemId = "(H)66", Price = 0, TradeItemId = "(O)170", TradeItemAmount = 20 });
            string shirt = Outfit.VanillaTrashShirt() ?? "(S)" + Outfit.ShirtId;
            raccoon.Items.Add(new StardewValley.GameData.Shops.ShopItemData { Id = ItemId("RaccoonTrashShirt"), ItemId = shirt, Price = 0, TradeItemId = "(O)168", TradeItemAmount = 20 });
        }
        if (this.Config.ScraperPrice <= 0 || !data.TryGetValue("Blacksmith", out var shop) || shop.Items.Any(p => p.Id == ScraperId))
            return;
        shop.Items.Add(new StardewValley.GameData.Shops.ShopItemData { Id = ScraperId, ItemId = $"(T){ScraperId}", Price = this.Config.ScraperPrice });
    }

    /// <summary>Section G: the cells on machines.png (the sheet is the mod's art, so its numbers win over older data files).</summary>
    private static readonly Dictionary<string, int> MachineSprites = new() { ["Composter"] = 0, ["AdvancedRecyclingMachine"] = 3, ["RecyclingBin"] = 4, ["TrashBin"] = 6, ["WoodenTrashBin"] = 7 };

    private void EditBigCraftables(IDictionary<string, BigCraftableData> data)
    {
        foreach ((string name, int fileSprite) in this.Machines.BigCraftables)
        {
            int sprite = MachineSprites.TryGetValue(name, out int known) ? known : fileSprite;
            data[ItemId(name)] = new BigCraftableData
            {
                Name = ItemId(name),
                DisplayName = ModEntry.I18n.Get($"item.{name}.name"),
                Description = ModEntry.I18n.Get($"item.{name}.desc"),
                Price = 50,
                Texture = $"Mods\\{ModEntry.ModId}\\Machines",
                SpriteIndex = sprite
            };
        }
    }

    private void EditRecipes(IDictionary<string, string> data)
    {
        Farmer player = Context.IsWorldReady ? Game1.player : null;
        bool recycler = ModEntry.Skill.Has(player, "Recycler");
        bool overhauler = ModEntry.Skill.Has(player, "Overhauler");
        foreach ((string name, MachineRecipe machine) in this.Machines.Recipes)
        {
            string ingredients = recycler ? machine.RecyclerIngredients : machine.Ingredients;
            if (machine.Profession != null && overhauler)
                ingredients = Scale(ingredients, 0.75); // GI-015: Bin Master crafts trash cans for a quarter less
            string unlock = machine.Profession != null ? "null" : $"{ModEntry.Skill.SkillId} {machine.Level}";
            data[ItemId(name)] = $"{ingredients}/Field/{ItemId(name)}/true/{unlock}/";
        }

        static string Scale(string ingredients, double factor)
        {
            string[] parts = ingredients.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < parts.Length; i += 2)
            {
                if (int.TryParse(parts[i], out int count))
                    parts[i] = Math.Max(1, (int)Math.Ceiling(count * factor)).ToString();
            }
            return string.Join(" ", parts);
        }

        int bars = Math.Max(1, overhauler ? (this.Config.ModuleBarCost + 1) / 2 : this.Config.ModuleBarCost);
        foreach (Tier tier in ModuleTiers)
        {
            // Radioactive and Prismatic cost half (BR-021 note); prismatic shards stand in for a bar at half again
            int count = tier == Tier.Prismatic ? Math.Max(1, bars / 4) : tier == Tier.Radioactive ? Math.Max(1, bars / 2) : bars;
            if (tier == Tier.Iridium)
                count = Math.Max(1, overhauler ? (this.Config.IridiumModuleBarCost + 1) / 2 : this.Config.IridiumModuleBarCost); // BR-067
            // GI-015: each module is learned at the level that opens cans of its tier, and shows on that level-up screen
            data[ModuleId(tier)] = $"{tier.GetBarId()} {count}/Field/{ModuleId(tier)}/false/{ModEntry.Skill.SkillId} {Math.Max(1, ModEntry.Skill.GetRequiredLevel(tier))}/";
        }

        data[ScraperId] = $"335 3 388 5/Field/{ScraperId}/false/{ModEntry.Skill.SkillId} 1/"; // 3 Iron Bars, 5 Wood; BR-078: learned at level 1

        // Recycler: cheaper Recycling Machine (same numbers as Binning Skill)
        if (ModEntry.Skill.Has(player, "Recycler") && data.TryGetValue("Recycling Machine", out string recipe))
        {
            string[] fields = recipe.Split('/');
            fields[0] = "388 15 390 15 334 1";
            data["Recycling Machine"] = string.Join("/", fields);
        }
    }

    private void EditHats(IDictionary<string, string> data)
    {
        // GI-024: this mod's own Trash Can Hat (sheet column 0) and its six tiers (columns 1-6), your art
        string description = ModEntry.I18n.Get("item.GarbageHat.desc");
        data[ItemId("TrashCanHat")] = $"TrashCanHat/{description}/false/true//{ModEntry.I18n.Get("item.TrashCanHat.name")}/0/Mods\\{ModEntry.ModId}\\Hats";
        int index = 1;
        foreach (Tier tier in ModuleTiers)
        {
            string name = ModEntry.I18n.Get("item.GarbageHat.name", new { tier = ModEntry.I18n.Get($"tier.{tier}") });
            data[ItemId($"{tier}GarbageHat")] = $"{tier}GarbageHat/{description}/false/true//{name}/{index++}/Mods\\{ModEntry.ModId}\\Hats";
        }
    }

    /// <summary>GI-056: tiers use faux edibility (artisan +6, cooking +12) and artisan goods make one more item. The trigger still needs real edibility 1+.</summary>
    private static void AdjustComposter(MachineData composter)
    {
        string query = $"{ModEntry.ModId}_COMPOST_EDIBILITY Input";
        foreach (MachineOutputRule rule in composter.OutputRules ?? new())
        {
            foreach (MachineItemOutput output in rule.OutputItem ?? new())
            {
                if (output.Condition != null)
                    output.Condition = output.Condition.Replace("ITEM_EDIBILITY Input", query);
                output.StackModifiers ??= new();
                if (ModEntry.Config.ComposterArtisanExtra != 0 && !output.StackModifiers.Exists(m => m.Id == "ArtisanGood"))
                    output.StackModifiers.Add(new StardewValley.GameData.QuantityModifier
                    {
                        Id = "ArtisanGood", Modification = StardewValley.GameData.QuantityModifier.ModificationType.Add,
                        Amount = ModEntry.Config.ComposterArtisanExtra, Condition = "ITEM_CATEGORY Input -26"
                    });
            }
        }
    }

    private void EditMachines(IDictionary<string, MachineData> data)
    {
        foreach ((string id, MachineData machine) in this.Machines.Machines)
            data[id] = machine;
        if (data.TryGetValue($"(BC){ItemId("Composter")}", out MachineData composter))
            AdjustComposter(composter);
        if (!ModEntry.Skill.IsRegistered || !data.TryGetValue("(BC)20", out MachineData recycler) || recycler?.OutputRules == null)
            return; // re-run once the skill exists (SkillManager.Register invalidates this asset)
        string condition = $"PLAYER_HAS_PROFESSION Current {ModEntry.Skill.GetProfessionId("Recycler")}";
        int index = 0;
        foreach ((string input, string output, int stack) in ArtifactRecycling)
        {
            recycler.OutputRules.Insert(index++, new MachineOutputRule
            {
                Id = ItemId($"Artifact_{input}"),
                Triggers = new List<MachineOutputTriggerRule>
                {
                    new() { Id = "ItemPlacedInMachine", Trigger = MachineOutputTrigger.ItemPlacedInMachine, RequiredItemId = $"(O){input}", RequiredCount = 1, Condition = condition }
                },
                OutputItem = new List<MachineItemOutput>
                {
                    new() { Id = "Default", ItemId = $"(O){output}", MinStack = stack, MaxStack = stack }
                },
                MinutesUntilReady = 60
            });
        }

        // this mod's trash items: weighted results from assets/recycling.json, open to every player
        // BR-063: a key may be a full item ID such as "(O)747" for vanilla items, and "Advanced:" in front targets the Advanced Recycling Machine
        data.TryGetValue($"(BC){ItemId("AdvancedRecyclingMachine")}", out MachineData advanced);
        int advancedIndex = 0;
        foreach ((string key, List<RecycleRow> rows) in this.Recycling)
        {
            bool forAdvanced = key.StartsWith("Advanced:", StringComparison.OrdinalIgnoreCase);
            string name = forAdvanced ? key.Substring("Advanced:".Length).Trim() : key;
            MachineData target = forAdvanced ? advanced : recycler;
            if (target?.OutputRules == null)
                continue;
            List<MachineItemOutput> outputs = this.BuildOutputs(rows);
            if (outputs.Count == 0)
                continue;
            string input = name.StartsWith("(") ? name : $"(O){ItemId(name)}";
            target.OutputRules.Insert(forAdvanced ? advancedIndex++ : index++, new MachineOutputRule
            {
                Id = ItemId($"{(forAdvanced ? "Advanced_" : "")}Trash_{name}"),
                Triggers = new List<MachineOutputTriggerRule>
                {
                    new() { Id = "ItemPlacedInMachine", Trigger = MachineOutputTrigger.ItemPlacedInMachine, RequiredItemId = input, RequiredCount = 1 }
                },
                UseFirstValidOutput = true,
                OutputItem = outputs,
                MinutesUntilReady = 60
            });
        }

        // Ancient Doll: 60% one Cloth, otherwise two Buttons (BR-016 note)
        recycler.OutputRules.Insert(index, new MachineOutputRule
        {
            Id = ItemId("Artifact_103"),
            Triggers = new List<MachineOutputTriggerRule>
            {
                new() { Id = "ItemPlacedInMachine", Trigger = MachineOutputTrigger.ItemPlacedInMachine, RequiredItemId = "(O)103", RequiredCount = 1, Condition = condition }
            },
            OutputItem = new List<MachineItemOutput>
            {
                // 60% Cloth; the other 40% is two Faded Buttons with SVE, Cloth without it (GI-014)
                new() { Id = "Cloth", ItemId = "(O)428", Condition = this.Helper.ModRegistry.IsLoaded(SveId) ? "RANDOM 0.6" : null },
                new() { Id = "Buttons", ItemId = $"(O){SveId}_Faded_Button", MinStack = 2, MaxStack = 2 }
            },
            MinutesUntilReady = 60
        });
    }

    /// <summary>Turn absolute percentages into the machine's "first row whose roll passes" list: each row's roll is its share of what the rows before it left over.</summary>
    private List<MachineItemOutput> BuildOutputs(List<RecycleRow> rows)
    {
        // rows for mods that aren't installed hand their chance to another row
        List<RecycleRow> active = rows.Where(p => p.Mod == null || this.Helper.ModRegistry.IsLoaded(p.Mod)).Select(p => new RecycleRow { Id = p.Id, Item = p.Item, Chance = p.Chance, Min = p.Min, Max = p.Max }).ToList();
        foreach (RecycleRow missing in rows.Where(p => p.Mod != null && !this.Helper.ModRegistry.IsLoaded(p.Mod)))
        {
            RecycleRow target = active.FirstOrDefault(p => p.Id == missing.ElseTo) ?? active.FirstOrDefault();
            if (target != null)
                target.Chance += missing.Chance;
        }
        active = active.Where(p => p.Chance > 0).OrderBy(p => p.Chance).ToList(); // rarest first keeps the small percentages exact

        List<MachineItemOutput> outputs = new();
        float left = active.Sum(p => p.Chance);

        // GI-015: Recycling Master doubles the chance of every rare result (5% or less). These rows come first and only exist for a
        // player with the profession, so each rare result gets a second roll at its normal odds.
        string master = $"PLAYER_HAS_PROFESSION Current {ModEntry.Skill.GetProfessionId("RecyclingMaster")}";
        float bonusLeft = left;
        foreach (RecycleRow rare in active.Where(p => p.Chance <= this.Config.RareRecyclingPercent))
        {
            outputs.Add(new MachineItemOutput
            {
                Id = rare.Id + "_Master",
                ItemId = rare.Item,
                MinStack = Math.Max(1, rare.Min),
                MaxStack = Math.Max(rare.Min, rare.Max),
                Condition = FormattableString.Invariant($"{master}, RANDOM {Math.Clamp(rare.Chance / bonusLeft, 0f, 1f):0.#####}")
            });
            bonusLeft -= rare.Chance;
        }
        for (int i = 0; i < active.Count; i++)
        {
            RecycleRow row = active[i];
            bool last = i == active.Count - 1;
            outputs.Add(new MachineItemOutput
            {
                Id = row.Id,
                ItemId = row.Item,
                MinStack = Math.Max(1, row.Min),
                MaxStack = Math.Max(row.Min, row.Max),
                Condition = last ? null : FormattableString.Invariant($"RANDOM {Math.Clamp(row.Chance / left, 0f, 1f):0.#####}")
            });
            left -= row.Chance;
        }
        return outputs;
    }

    private void EditGarbageCans(GarbageCanData data)
    {
        foreach ((string name, LegacyCan can) in this.LegacyCans)
        {
            string id = ItemId(name);
            if (data.GarbageCans.ContainsKey(id))
                continue;
            foreach (GarbageCanItemData item in can.Items)
            {
                item.Condition = item.Condition?.Replace("{{ModId}}", ModEntry.ModId);
                item.ItemId = item.ItemId?.Replace("{{ModId}}", ModEntry.ModId);
            }
            data.GarbageCans[id] = new GarbageCanEntryData { Items = can.Items };
        }
    }

    /*********
    ** Recipes
    *********/
    /// <summary>Teach the recipes this player's level and professions allow.</summary>
    public void SyncRecipes(Farmer who)
    {
        // machine recipes are normally learned on the level-up screen; this catches players already past the level
        int level = ModEntry.Skill.GetBaseLevel(who);
        foreach ((string name, MachineRecipe recipe) in this.Machines.Recipes)
        {
            if (recipe.Profession != null)
            {
                // GI-015: the trash cans belong to Bin Addict
                if (ModEntry.Skill.Has(who, recipe.Profession))
                    who.craftingRecipes.TryAdd(ItemId(name), 0);
                else
                    who.craftingRecipes.Remove(ItemId(name));
            }
            else if (level >= recipe.Level)
                who.craftingRecipes.TryAdd(ItemId(name), 0);
        }
        who.cookingRecipes.Remove(ItemId("GrilledCheese")); // GI-035; the item itself was removed on 2026-12-10
        if (level >= 9)
            who.cookingRecipes.TryAdd(ItemId("FishCasserole"), 0);
        if (level >= LevelUnlocks.RecyclingMachineLevel)
            who.craftingRecipes.TryAdd("Recycling Machine", 0); // GI-035: Binning 2 teaches the game's Recycling Machine
        // GI-015: modules come with the level that opens their tier; the scraper with the first of them
        int fullLevel = ModEntry.Skill.GetLevel(who);
        foreach (Tier tier in ModuleTiers)
        {
            if (fullLevel >= ModEntry.Skill.GetRequiredLevel(tier))
                who.craftingRecipes.TryAdd(ModuleId(tier), 0);
        }
        who.craftingRecipes.Remove(LegacyScraperId); // the tool was renamed twice (scraper, Gilder, Remover)
        who.craftingRecipes.Remove(GilderId);
        if (fullLevel >= 1)
            who.craftingRecipes.TryAdd(ScraperId, 0); // BR-078
        ExtraItems.SyncRecipes(who);
    }

    /*********
    ** Modules (D-009)
    *********/
    /// <summary>If the player is holding an upgrade module, try to fit it to this can. Returns true if the interaction was consumed.</summary>
    public bool TryApplyModule(GameLocation location, BinInfo info, BinState state, Tier baseTier, Farmer who)
    {
        Item held = who.ActiveObject;
        if (held == null || !held.ItemId.StartsWith(ItemId("Module_")))
            return false;
        if (info.CustomArt)
        {
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("module.not_upgradable"), HUDMessage.error_type)); // D-034
            return true;
        }
        Tier moduleTier = TierExtensions.Parse(held.ItemId.Substring(ItemId("Module_").Length), Tier.Default);
        if (moduleTier == Tier.Default)
            return false;

        // GI-074: a module several tiers up fits only if you carry a module of every tier in between; all of them go in
        List<Tier> between = Enumerable.Range((int)baseTier + 1, Math.Max(0, (int)moduleTier - (int)baseTier - 1)).Select(t => (Tier)t).ToList();
        if ((int)moduleTier <= (int)baseTier || between.Any(t => who.Items.CountId("(O)" + ModuleId(t)) < 1))
        {
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("module.wrong_tier", new { needs = ModEntry.I18n.Get($"tier.{moduleTier - 1}"), has = ModEntry.I18n.Get($"tier.{baseTier}") }), HUDMessage.error_type));
            return true;
        }

        ModEntry.Bins.RequestTier(info.Id, (int)moduleTier);
        foreach (Tier t in between)
            who.Items.ReduceId("(O)" + ModuleId(t), 1);
        who.reduceActiveItemByOne();
        location.playSound("axe");
        DelayedAction.playSoundAfterDelay("discoverMineral", 250, location);
        ShowTierChange("module.upgraded", moduleTier);
        return true;
    }

    /// <summary>Pickers_and_upgrade_modules.png, 7 tiles wide: the pickers from base to prismatic, and under them the modules from copper to prismatic.</summary>
    public static string PickerTexture => $"Mods\\{ModEntry.ModId}\\PickersAndModules";

    /// <summary>The Module Remover's icon: the top right tile of upgrade_module_remover.png.</summary>
    private const int RemoverIcon = 5;

    /// <summary>
    /// GI-041: the Trash Can Module Remover, swung like a pickaxe at the tile in front of you. If a trash can is there, its top module
    /// is knocked off and arcs to you. Your swing sprites are drawn with the farmer's tool frames: down uses sprites 1 then 2,
    /// up uses 5 then 4, and sideways sprite 3 turned through the swing.
    /// </summary>
    /// <summary>Players winding up a remove-all swing (shift held), and those whose next hit takes every module.</summary>
    private static readonly HashSet<long> WindingUp = new(), RemoveAllNext = new();

    public static bool IsWindingUp(Farmer who) => who != null && WindingUp.Contains(who.UniqueMultiplayerID);

    /// <summary>GI-036 follow-up: hold the Remover up and shake for a moment, then swing it down like normal; that hit knocks every module off.</summary>
    public void StartRemoveAll(Farmer who)
    {
        if (!IsRemover(who.CurrentTool) || WindingUp.Contains(who.UniqueMultiplayerID))
            return;
        GameLocation location = who.currentLocation;
        int facing = who.FacingDirection;
        who.Halt();
        who.CanMove = false;
        who.UsingTool = true;
        who.canReleaseTool = false;
        who.FarmerSprite.setCurrentFrame(facing switch { 0 => 176, 1 => 168, 2 => 160, _ => 184 }); // the raised pose the game holds a charging tool in
        who.CurrentTool.Update(facing, 0, who);
        who.jitterStrength = 1f;
        who.playNearbySoundLocal("toolCharge");
        WindingUp.Add(who.UniqueMultiplayerID);
        DelayedAction.functionAfterDelay(() =>
        {
            WindingUp.Remove(who.UniqueMultiplayerID);
            who.jitterStrength = 0f;
            who.jitter = Vector2.Zero;
            who.UsingTool = false;
            who.CanMove = true;
            if (who.currentLocation != location || !IsRemover(who.CurrentTool) || Game1.activeClickableMenu != null || Game1.eventUp)
            {
                who.FarmerSprite.StopAnimation();
                return;
            }
            who.faceDirection(facing);
            RemoveAllNext.Add(who.UniqueMultiplayerID);
            who.BeginUsingTool(); // the game's own swing; its hit lands in RemoverHit
        }, Math.Max(150, this.Config.RemoveAllWindupMs));
    }

    /// <summary>Keep the wind-up shaking every tick (the game only shakes tools it charges itself).</summary>
    public static void UpdateWindup(Farmer who)
    {
        if (IsWindingUp(who))
            who.jitter = new Vector2(Game1.random.Next(-10, 11) / 10f, Game1.random.Next(-10, 11) / 10f) * 2f;
    }

    /// <summary>The Remover's pick lands (patched Pickaxe.DoFunction): the can in front, or the can whose lid that is, loses its top module, or all of them after a wind-up.</summary>
    public void RemoverHit(GameLocation location, Vector2 target, Farmer who)
    {
        bool all = RemoveAllNext.Remove(who.UniqueMultiplayerID);
        target = new Vector2((int)target.X, (int)target.Y);
        var layer = location?.Map?.GetLayer("Buildings");
        string Can(Vector2 t) => layer != null && t.X >= 0 && t.Y >= 0 && t.X < layer.LayerWidth && t.Y < layer.LayerHeight ? BinManager.GetCanId(layer.Tiles[(int)t.X, (int)t.Y]) : null;
        Vector2 at = target;
        string can = Can(at);
        if (can == null && Can(at + new Vector2(0, 1)) != null)
        {
            at += new Vector2(0, 1); // hit the lid
            can = Can(at);
        }
        if (can == null && PersonalCans.TryFind(location, at, out Vector2 own))
        {
            at = own;
            can = PersonalCans.IdFor(location, own);
        }
        BinInfo info = can != null ? ModEntry.Bins.ResolveCan(can, location, at) : null;
        if (info == null)
        {
            location.playSound("woodyHit");
            return;
        }
        BinState state = ModEntry.Bins.GetState(info.Id);
        if (all)
            this.DowngradeAll(location, info, state, who);
        else
            this.Downgrade(location, info, state, who);
    }

    /// <summary>Every fitted module comes off at once, the top one first.</summary>
    private void DowngradeAll(GameLocation location, BinInfo info, BinState state, Farmer who)
    {
        if (state.UpgradedTier <= (int)info.NativeTier)
        {
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("scraper.nothing"), HUDMessage.error_type));
            return;
        }
        int top = Math.Min(state.UpgradedTier, TierExtensions.Count - 1);
        ModEntry.Bins.RequestTier(info.Id, -1);
        location.playSound("hammer");
        DelayedAction.playSoundAfterDelay("clank", 200, location);
        int n = 0;
        for (int t = top; t > (int)info.NativeTier; t--, n++)
        {
            Item module = ItemRegistry.Create(ModuleId((Tier)t));
            DelayedAction.functionAfterDelay(() => BinManager.TossToward(location, new Vector2(info.X, info.Y + 0.6f), who, module), 250 + n * 120);
            if (n > 0)
                DelayedAction.playSoundAfterDelay("clank", 200 + n * 120, location);
        }
        ShowTierChange("module.downgraded_all", info.NativeTier);
    }

    private bool Downgrade(GameLocation location, BinInfo info, BinState state, Farmer who)
    {
        Game1.haltAfterCheck = false;
        if (state.UpgradedTier <= (int)info.NativeTier)
        {
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("scraper.nothing"), HUDMessage.error_type));
            return true;
        }

        Tier removed = (Tier)Math.Min(state.UpgradedTier, TierExtensions.Count - 1);
        int below = (int)removed - 1;
        int newTier = below <= (int)info.NativeTier ? -1 : below;
        ModEntry.Bins.RequestTier(info.Id, newTier);
        location.playSound("hammer");
        DelayedAction.playSoundAfterDelay("clank", 200, location);
        Item module = ItemRegistry.Create(ModuleId(removed));
        // BR-077: the module pops off the bottom of the can and comes to you
        DelayedAction.functionAfterDelay(() => BinManager.TossToward(location, new Microsoft.Xna.Framework.Vector2(info.X, info.Y + 0.6f), who, module), 250);
        Tier now = newTier < 0 ? info.NativeTier : (Tier)newTier;
        ShowTierChange("module.downgraded", now);
        return true;
    }

    /// <summary>BR-077: "You have upgraded/downgraded this can to X tier.", with the module of the tier it is now. Replaces the previous one.</summary>
    private static void ShowTierChange(string key, Tier now)
    {
        if (!ModEntry.Config.UpgradeNotifications)
            return;
        // GI-074: the stats page's can icon for that tier
        var icons = Game1.content.Load<Microsoft.Xna.Framework.Graphics.Texture2D>($"Mods\\{ModEntry.ModId}\\StatsIcons");
        Hud.Fresh(new IconHudMessage(ModEntry.I18n.Get(key, new { tier = ModEntry.I18n.Get($"tier.{now}") }), icons, new Rectangle((int)now * 16, 16, 16, 16)), ModEntry.ModId + "_TierChange");
    }


    /*********
    ** Overhauler: half-price personal trash can upgrades at Clint's
    *********/
    public void OnMenuChanged(MenuChangedEventArgs e)
    {
        if (e.NewMenu is not ShopMenu shop || !ModEntry.Skill.Has(Game1.player, "Overhauler") || !this.Config.BinMasterHalvesClintUpgrades)
            return;
        foreach ((ISalable item, ItemStockInformation stock) in shop.itemPriceAndStock.ToList())
        {
            if (item is not GenericTool tool || !tool.ItemId.Contains("TrashCan", StringComparison.OrdinalIgnoreCase))
                continue;
            ItemStockInformation halved = stock;
            halved.Price = stock.Price / 2;
            if (stock.TradeItemCount.HasValue)
                halved.TradeItemCount = Math.Max(1, (stock.TradeItemCount.Value + 1) / 2);
            shop.itemPriceAndStock[item] = halved;
        }
    }
}
