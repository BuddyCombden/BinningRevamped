using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using SpaceCore.VanillaAssetExpansion;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.GameData.Buffs;
using StardewValley.GameData.Objects;
using SObject = StardewValley.Object;
using Ingredient = SpaceCore.VanillaAssetExpansion.VAECraftingRecipe.IngredientData;

namespace BinningRevamped.Framework;

/// <summary>The Peddler's gifts (D-028, GI-058) and the two colas (GI-020).</summary>
/// <remarks>Ingredients like "either bottle" and "any flower" use SpaceCore's crafting-recipe overrides, which match by context tag. The vanilla recipe format only knows exact items and whole categories.</remarks>
internal static class ExtraItems
{
    public static string Parcel => ItemManager.ItemId("DroppedParcel");
    public static string Bouquet => ItemManager.ItemId("BottledBouquet");
    public static string Plushie => ItemManager.ItemId("PatchworkPlushie");
    public static string DilutedCola => ItemManager.ItemId("DilutedCola");
    public static string ConcentratedCola => ItemManager.ItemId("ConcentratedCola");
    public static IEnumerable<string> Gifts => new[] { Parcel, Bouquet, Plushie };
    private const string JojaCola = "167";

    private static string Q(string id) => "(O)" + id;
    /// <summary>GI-058: any trash item but the plastic bag and wrapper (the Regifted Package already takes two of each).</summary>
    private static string OtherTrashTags => string.Join(", ", new[] { "168", "170", "171", "172", "167", "747", "748" }.Select(id => $"id_o_{id}")
        .Concat(new[] { "AluminumCan", "GreenBottle", "BlueBottle", "SixPackRings", "MessyShirt", "MessyShorts", "Tire" }.Select(n => $"id_o_{ItemManager.ItemId(n).ToLowerInvariant()}")));
    private static string BottleTags => $"id_o_{ItemManager.ItemId("BlueBottle").ToLowerInvariant()}, id_o_{ItemManager.ItemId("GreenBottle").ToLowerInvariant()}";

    public static void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (e.NameWithoutLocale.IsEquivalentTo("Data/Objects"))
            e.Edit(asset => EditObjects(asset.AsDictionary<string, ObjectData>().Data), AssetEditPriority.Late); // late, so the colas follow whatever Joja Cola ends up as
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/CraftingRecipes"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, string>().Data;
                string skill = ModEntry.Skill.SkillId;
                // the Swindler's gifts are taught by the profession, so they have no level of their own
                // GI-058: the Peddler's gifts (the "any" ingredients come from SpaceCore's recipe overrides below)
                data[Parcel] = $"{ItemManager.ItemId("PlasticBag")} 2 {ItemManager.ItemId("Wrapper")} 2 168 3/Home/{Parcel}/false/null/";
                data[Bouquet] = $"{ItemManager.ItemId("BlueBottle")} 1 {ItemManager.ItemId("GreenBottle")} 1 771 3 591 2/Home/{Bouquet}/false/null/";
                data[Plushie] = $"771 15 170 1 {ItemManager.ItemId("MessyShirt")} 1 {ItemManager.ItemId("MessyShorts")} 1/Home/{Plushie}/false/null/";
                // GI-020: crafted, not cooked, so no kitchen is needed
                data[DilutedCola] = $"{JojaCola} 2 {ItemManager.ItemId("AluminumCan")} 3/Home/{DilutedCola}/false/{skill} 4/";
                data[ConcentratedCola] = $"{JojaCola} 3 {ItemManager.ItemId("BlueBottle")} 1/Home/{ConcentratedCola}/false/{skill} 4/";
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/CookingRecipes"))
        {
            // GI-020 follow-up: the colas can be cooked in a kitchen as well as crafted
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, string>().Data;
                string skill = ModEntry.Skill.SkillId;
                data[DilutedCola] = $"{JojaCola} 2 {ItemManager.ItemId("AluminumCan")} 3/10 10/{DilutedCola}/{skill} 4/";
                data[ConcentratedCola] = $"{JojaCola} 3 {ItemManager.ItemId("BlueBottle")} 1/10 10/{ConcentratedCola}/{skill} 4/";
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("spacechase0.SpaceCore/CraftingRecipeOverrides"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, VAECraftingRecipe>().Data;
                data[Parcel] = new VAECraftingRecipe
                {
                    ProductQualifiedId = Q(Parcel),
                    ProductAmount = 1,
                    Ingredients = new List<Ingredient>
                    {
                        new() { Type = Ingredient.IngredientType.Item, Value = Q(ItemManager.ItemId("PlasticBag")), Amount = 2 },
                        new() { Type = Ingredient.IngredientType.Item, Value = Q(ItemManager.ItemId("Wrapper")), Amount = 2 },
                        new() { Type = Ingredient.IngredientType.ContextTag, Value = OtherTrashTags, Amount = 3, OverrideText = ModEntry.I18n.Get("ingredient.trash"), OverrideTexturePath = "Maps\\springobjects", OverrideTextureRect = Game1.getSourceRectForStandardTileSheet(Game1.objectSpriteSheet, 168, 16, 16) }
                    }
                };
                data[Bouquet] = new VAECraftingRecipe
                {
                    ProductQualifiedId = Q(Bouquet),
                    ProductAmount = 1,
                    Ingredients = new List<Ingredient>
                    {
                        new() { Type = Ingredient.IngredientType.Item, Value = Q(ItemManager.ItemId("BlueBottle")), Amount = 1 },
                        new() { Type = Ingredient.IngredientType.Item, Value = Q(ItemManager.ItemId("GreenBottle")), Amount = 1 },
                        new() { Type = Ingredient.IngredientType.Item, Value = "(O)771", Amount = 3 },
                        new() { Type = Ingredient.IngredientType.ContextTag, Value = "category_flowers", Amount = 2, OverrideText = ModEntry.I18n.Get("ingredient.flower"), OverrideTexturePath = "Maps\\springobjects", OverrideTextureRect = Game1.getSourceRectForStandardTileSheet(Game1.objectSpriteSheet, 591, 16, 16) }
                    }
                };
                data[ConcentratedCola] = new VAECraftingRecipe
                {
                    ProductQualifiedId = Q(ConcentratedCola),
                    ProductAmount = 1,
                    Ingredients = new List<Ingredient>
                    {
                        new() { Type = Ingredient.IngredientType.Item, Value = Q(JojaCola), Amount = 3 },
                        new() { Type = Ingredient.IngredientType.ContextTag, Value = BottleTags, Amount = 1, OverrideText = ModEntry.I18n.Get("ingredient.bottle"), OverrideTexturePath = ItemTexture, OverrideTextureRect = ItemRect(3) }
                    }
                };
            });
        }
        else if (e.NameWithoutLocale.IsEquivalentTo("Data/NPCGiftTastes"))
        {
            e.Edit(asset =>
            {
                var data = asset.AsDictionary<string, string>().Data;
                data.TryGetValue("Universal_Like", out string likes);
                List<string> ids = (likes ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
                ids.RemoveAll(id => id == Plushie);
                ids.AddRange(new[] { Parcel, Bouquet }.Where(id => !ids.Contains(id))); // GI-058: the Plush is neutral by default
                data["Universal_Like"] = string.Join(" ", ids);
            });
        }
    }

    private static string ItemTexture => $"Mods\\{ModEntry.ModId}\\Items";
    private static Rectangle ItemRect(int index) => new(index * 16, 0, 16, 16);

    private static void EditObjects(IDictionary<string, ObjectData> data)
    {
        ObjectData Gift(string id, string key, int sprite, int price) => new()
        {
            Name = id,
            DisplayName = ModEntry.I18n.Get($"item.{key}.name"),
            Description = ModEntry.I18n.Get($"item.{key}.desc"),
            Type = "Basic",
            Category = 0,
            Price = price,
            Texture = ItemTexture,
            SpriteIndex = sprite,
            ContextTags = new List<string> { "binning_revamped_gift" }
        };
        data[Parcel] = Gift(Parcel, "DroppedParcel", 9, 40);
        data[Bouquet] = Gift(Bouquet, "BottledBouquet", 10, 90);
        data[Plushie] = Gift(Plushie, "PatchworkPlushie", 11, 80);

        // GI-020: everything about the colas is worked out from Joja Cola as the game has it now
        data.TryGetValue(JojaCola, out ObjectData cola);
        int edibility = cola?.Edibility ?? 5;
        ObjectBuffData jojaBuff = cola?.Buffs?.FirstOrDefault(p => p?.CustomAttributes != null && p.CustomAttributes.Speed != 0);
        data[DilutedCola] = Cola(DilutedCola, "DilutedCola", 12, edibility * 2, jojaBuff, speed => MathF.Round(speed / 2f * 2f, MidpointRounding.AwayFromZero) / 2f, 5f, cola?.Price ?? 75, 1);
        data[ConcentratedCola] = Cola(ConcentratedCola, "ConcentratedCola", 13, edibility * 3, jojaBuff, speed => speed * 3f, 2.5f, cola?.Price ?? 75, 2);

        ObjectData Cola(string id, string key, int sprite, int newEdibility, ObjectBuffData from, Func<float, float> speed, float duration, int basePrice, int binning)
        {
            ObjectData result = new()
            {
                Name = id,
                DisplayName = ModEntry.I18n.Get($"item.{key}.name"),
                Description = ModEntry.I18n.Get($"item.{key}.desc"),
                Type = "Cooking",
                Category = SObject.CookingCategory,
                Price = basePrice * 3,
                Texture = ItemTexture,
                SpriteIndex = sprite,
                Edibility = newEdibility,
                IsDrink = true,
                ContextTags = new List<string> { "binning_revamped_cola", "drink_item" }
            };
            // GI-020 follow-up: +1 / +2 Binning while the buff lasts (SpaceCore skill buff)
            var skillBuff = new Dictionary<string, string> { [$"spacechase0.SpaceCore.SkillBuff.{ModEntry.Skill.SkillId}"] = binning.ToString() };
            result.Buffs = new List<ObjectBuffData>
            {
                new()
                {
                    Id = from?.Id ?? "Drink",
                    BuffId = from?.BuffId,
                    IconTexture = from?.IconTexture,
                    IconSpriteIndex = from?.IconSpriteIndex ?? 0,
                    Duration = (int)Math.Round((from?.Duration ?? 21) * duration),
                    IsDebuff = from?.IsDebuff ?? false,
                    GlowColor = from?.GlowColor,
                    CustomAttributes = new BuffAttributesData { Speed = speed(from?.CustomAttributes?.Speed ?? 1f) },
                    CustomFields = skillBuff
                }
            };
            return result;
        }
    }

    /// <summary>GI-058: the Bouquet is loved by anyone whose own loved gifts include a flower (universal loves don't count); the Plush is liked by teens and loved by children (and by anyone the game files with no gender, the "creatures").</summary>
    public static int? GetSpecialTaste(NPC npc, Item item)
    {
        if (item == null || npc == null)
            return null;
        if (item.ItemId == Bouquet)
            return LovesFlowers(npc.Name) ? NPC.gift_taste_love : null;
        if (item.ItemId == Plushie)
        {
            if (npc.Age == NPC.child || npc.Gender == Gender.Undefined)
                return NPC.gift_taste_love;
            if (npc.Age == NPC.teen)
                return NPC.gift_taste_like;
        }
        return null;
    }

    private static readonly Dictionary<string, bool> FlowerLovers = new();
    public static void ResetTastes() => FlowerLovers.Clear();

    private static bool LovesFlowers(string name)
    {
        if (FlowerLovers.TryGetValue(name, out bool cached))
            return cached;
        bool result = false;
        if (DataLoader.NpcGiftTastes(Game1.content).TryGetValue(name, out string raw))
        {
            string[] fields = raw.Split('/');
            if (fields.Length > 1)
            {
                foreach (string entry in fields[1].Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (entry == "-80" || (!entry.StartsWith('-') && ItemRegistry.GetData("(O)" + entry.Replace("(O)", "")) is { } data && data.Category == SObject.flowersCategory))
                    {
                        result = true;
                        break;
                    }
                }
            }
        }
        return FlowerLovers[name] = result;
    }

    /// <summary>GI-058: the Peddler (and so the Swindler after it) knows the gift recipes.</summary>
    public static void SyncRecipes(Farmer who)
    {
        bool swindler = ModEntry.Skill.Has(who, "Peddler") || ModEntry.Skill.Has(who, "Swindler");
        foreach (string id in Gifts)
        {
            if (swindler)
                who.craftingRecipes.TryAdd(id, 0);
            else
                who.craftingRecipes.Remove(id);
        }
        if (ModEntry.Skill.GetLevel(who) >= 4)
        {
            who.craftingRecipes.TryAdd(DilutedCola, 0);
            who.craftingRecipes.TryAdd(ConcentratedCola, 0);
            who.cookingRecipes.TryAdd(DilutedCola, 0);
            who.cookingRecipes.TryAdd(ConcentratedCola, 0);
        }
    }

    /*********
    ** GI-020: drinking the colas
    *********/
    private static readonly Color ColaBrown = new(46, 20, 0);

    /// <summary>Replace the drink animation for the colas. Returns false when it has handled it.</summary>
    public static bool TryDrink(Farmer who, SObject item)
    {
        if (item == null || (item.ItemId != DilutedCola && item.ItemId != ConcentratedCola))
            return true;
        if (who.isEmoteAnimating)
            who.EndEmoteAnimation();
        if (!who.IsLocalPlayer)
            who.itemToEat = item;

        List<FarmerSprite.AnimationFrame> frames = new() { new FarmerSprite.AnimationFrame(0, 1) };
        if (item.ItemId == DilutedCola)
        {
            // the whole Joja Cola drink, five times over at five times the speed
            for (int round = 0; round < 5; round++)
                frames.AddRange(DrinkOnce(5f, who2 => Glug(who2, 1200 + Game1.random.Next(-100, 200))));
        }
        else
        {
            frames.AddRange(DrinkOnce(1f, who2 => Glug(who2, 600)));
            frames.Add(new FarmerSprite.AnimationFrame(90, 450, secondaryArm: false, flip: false, Burp));
        }
        who.FarmerSprite.animateOnce(frames.ToArray());
        who.isEating = true; // the end of the animation finishes eating, as for any drink
        return false;
    }

    private static IEnumerable<FarmerSprite.AnimationFrame> DrinkOnce(float speed, FarmerSprite.endOfAnimationBehavior glug)
    {
        int Ms(int ms) => Math.Max(10, (int)(ms / speed));
        yield return new FarmerSprite.AnimationFrame(90, Ms(250));
        yield return new FarmerSprite.AnimationFrame(91, Ms(150));
        for (int i = 0; i < 3; i++)
        {
            yield return new FarmerSprite.AnimationFrame(92, Ms(250), secondaryArm: false, flip: false);
            yield return new FarmerSprite.AnimationFrame(93, Ms(200), secondaryArm: false, flip: false, glug);
        }
        yield return new FarmerSprite.AnimationFrame(91, Ms(250));
        yield return new FarmerSprite.AnimationFrame(90, Ms(50));
    }

    /// <summary>The game's own swallow, in cola brown, at a chosen pitch.</summary>
    private static void Glug(Farmer who, int pitch)
    {
        if (who.currentLocation == null)
            return;
        if (Game1.currentLocation == who.currentLocation)
            who.currentLocation.playSound("gulp", who.Tile, pitch);
        Game1.Multiplayer.broadcastSprites(who.currentLocation, new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(653, 858, 1, 1), 9999f, 1, 1, who.Position + new Vector2(32 + Game1.random.Next(-2, 3) * 4, -48f), flicker: false, flipped: false, who.StandingPixel.Y / 10000f + 0.001f, 0.04f, ColaBrown, 5f, 0f, 0f, 0f)
        {
            acceleration = new Vector2(0f, 0.5f)
        });
    }

    /// <summary>There's no burp in the game's sounds; a deep frog croak stands in.</summary>
    private static void Burp(Farmer who)
    {
        if (Game1.currentLocation == who.currentLocation)
            who.currentLocation.playSound("croak", who.Tile, 500);
        who.doEmote(16, playSound: false); // the little cloud
    }
}
