using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.GameData.Crops;
using StardewValley.GameData.FruitTrees;
using StardewValley.GameData.Locations;
using StardewValley.Internal;

namespace BinningRevamped.Framework.Loot;

/// <summary>
/// C6 / D-049: the editor's generic loot items. Seasonal lists are built once per season (crops, flowers, fruit, vegetables,
/// seeds) or once per location and day (forage, whose entries have conditions), then each pick is one array lookup.
/// </summary>
internal static class Generics
{
    private sealed class SeasonLists
    {
        public string[] Crops, Flowers, Fruit, Vegetables, Seeds;
    }

    private static readonly Dictionary<Season, SeasonLists> BySeason = new();
    private static readonly Dictionary<string, List<SpawnForageData>> Forage = new(StringComparer.OrdinalIgnoreCase);
    private static int ForageDay = -1;

    /// <summary>Forget the cached lists (new day, or data changed).</summary>
    public static void Clear()
    {
        BySeason.Clear();
        Forage.Clear();
        ForageDay = -1;
    }

    /// <summary>
    /// Make a generic row's items: `_random` = X separate picks of one item each; `_single` = one pick given X times (a stack).
    /// The tiered trash clothes are the piece of the can's tier. Extra `_random` picks only matter where there's room for them.
    /// </summary>
    /// <remarks>GI-064 B1: nearby_fish rows need the source's tile and water, and the time block the item is for.</remarks>
    public static List<StoredItem> Make(Row row, int rarity, GameLocation location, Tier tier, Random random, int maxItems, BinInfo source, int blockTime)
    {
        List<StoredItem> made = new();
        int count = random.Next(row.Min, row.Max + 1);
        switch (row.Generic)
        {
            case GenericKind.TrashHat:
            case GenericKind.TrashShirt:
            case GenericKind.TrashPants:
            case GenericKind.TrashBoots:
                {
                    string piece = row.Generic switch { GenericKind.TrashHat => "Hat", GenericKind.TrashShirt => "Shirt", GenericKind.TrashPants => "Pants", _ => "Boots" };
                    made.Add(new StoredItem { ItemId = Outfit.PieceQualified(piece, tier), Stack = 1, Rarity = rarity });
                    return made;
                }
            case GenericKind.MapForage:
                {
                    int picks = row.Single ? 1 : Math.Max(1, Math.Min(count, maxItems));
                    for (int i = 0; i < picks; i++)
                    {
                        string id = PickForage(location, random);
                        if (id != null)
                            made.Add(new StoredItem { ItemId = id, Stack = row.Single ? count : 1, Quality = row.Quality, Rarity = rarity });
                    }
                    return made;
                }
            case GenericKind.NearbyFish:
                {
                    // every fish that bites there, whatever its rarity band, by how often it bites
                    Row[] fish = ModEntry.Loot.Fish.GetNear(source, location, tier, blockTime)?.All;
                    if (fish == null || fish.Length == 0)
                        return made;
                    int picks = row.Single ? 1 : Math.Max(1, Math.Min(count, maxItems));
                    for (int i = 0; i < picks; i++)
                        made.Add(new StoredItem { ItemId = Group.PickByWeight(fish, random).Item, Stack = row.Single ? count : 1, Quality = row.Quality, Rarity = rarity });
                    return made;
                }
            default:
                {
                    string[] list = ListFor(row.Generic, location);
                    if (list == null || list.Length == 0)
                        return made;
                    int picks = row.Single ? 1 : Math.Max(1, Math.Min(count, maxItems));
                    for (int i = 0; i < picks; i++)
                        made.Add(new StoredItem { ItemId = list[random.Next(list.Length)], Stack = row.Single ? count : 1, Quality = row.Quality, Rarity = rarity });
                    return made;
                }
        }
    }

    private static string[] ListFor(GenericKind kind, GameLocation location)
    {
        Season season = location?.GetSeason() ?? Game1.season;
        if (!BySeason.TryGetValue(season, out SeasonLists lists))
            BySeason[season] = lists = Build(season);
        return kind switch
        {
            GenericKind.Crop => lists.Crops,
            GenericKind.Flower => lists.Flowers,
            GenericKind.Fruit => lists.Fruit,
            GenericKind.Vegetable => lists.Vegetables,
            GenericKind.Seed => lists.Seeds,
            _ => null
        };
    }

    private static SeasonLists Build(Season season)
    {
        HashSet<string> crops = new(), seeds = new(), fruit = new();
        foreach ((string seed, CropData crop) in DataLoader.Crops(Game1.content))
        {
            if (crop?.Seasons == null || !crop.Seasons.Contains(season))
                continue;
            string harvest = Qualify(crop.HarvestItemId);
            if (harvest != null)
                crops.Add(harvest);
            string seedId = Qualify(seed);
            if (seedId != null)
                seeds.Add(seedId);
        }
        foreach (FruitTreeData tree in DataLoader.FruitTrees(Game1.content).Values)
        {
            if (tree?.Fruit == null)
                continue;
            foreach (FruitTreeFruitData drop in tree.Fruit)
            {
                Season? when = drop.Season;
                bool inSeason = when.HasValue ? when.Value == season : tree.Seasons?.Contains(season) == true;
                string id = inSeason ? Qualify(drop.ItemId) : null;
                if (id != null)
                    fruit.Add(id);
            }
        }
        int Category(string id) => ItemRegistry.GetData(id)?.Category ?? 0;
        fruit.UnionWith(crops.Where(p => Category(p) == StardewValley.Object.FruitsCategory));
        return new SeasonLists
        {
            Crops = crops.ToArray(),
            Flowers = crops.Where(p => Category(p) == StardewValley.Object.flowersCategory).ToArray(),
            Vegetables = crops.Where(p => Category(p) == StardewValley.Object.VegetableCategory).ToArray(),
            Fruit = fruit.ToArray(),
            Seeds = seeds.ToArray()
        };
    }

    /// <summary>A plain item id with its type prefix, or null for queries and unknown items.</summary>
    private static string Qualify(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Contains(' '))
            return null;
        string qualified = ItemRegistry.QualifyItemId(id);
        return qualified != null && ItemRegistry.Exists(qualified) ? qualified : null;
    }

    /// <summary>This season's forage from the location's own Data/Locations entry (season and condition), else the season's base forage.</summary>
    private static string PickForage(GameLocation location, Random random)
    {
        int today = Game1.Date.TotalDays;
        if (ForageDay != today)
        {
            Forage.Clear();
            ForageDay = today;
        }
        string name = location?.Name ?? "";
        if (!Forage.TryGetValue(name, out List<SpawnForageData> entries))
        {
            entries = new List<SpawnForageData>();
            LocationData data = location?.GetData();
            Season season = location?.GetSeason() ?? Game1.season;
            foreach (SpawnForageData entry in data?.Forage ?? new List<SpawnForageData>())
            {
                if (entry == null || (entry.Season.HasValue && entry.Season.Value != season))
                    continue;
                if (!string.IsNullOrWhiteSpace(entry.Condition) && !GameStateQuery.CheckConditions(entry.Condition, location))
                    continue;
                entries.Add(entry);
            }
            Forage[name] = entries;
        }
        ItemQueryContext context = new(location, null, random, "Binning Revamped seasonal forage");
        if (entries.Count > 0)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Item item = ItemQueryResolver.TryResolveRandomItem(entries[random.Next(entries.Count)], context, avoidRepeat: false);
                if (item != null)
                    return item.QualifiedItemId;
            }
        }
        Item fallback = ItemQueryResolver.TryResolveRandomItem("RANDOM_BASE_SEASON_ITEM", context);
        return fallback?.QualifiedItemId;
    }
}
