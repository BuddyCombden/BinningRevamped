using System;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-052 / D-036: the numbers every can's roll shares, worked out once before a pass over the cans (a new time block,
/// trash night or the first fill): the players' average Binning level, how many of them can find rare, epic and
/// legendary items, the level boost to better items, the day's luck, and the base chance an item is thrown out.
/// </summary>
public sealed class RollContext
{
    public double AverageLevel { get; private init; }
    /// <summary>Share of players who can find rare, epic and legendary items (Binning 3, 6 and 7 by default).</summary>
    public double[] Access { get; private init; } = { 1, 1, 1 };
    /// <summary>1 + 1.5% per average level (D-036 point 1).</summary>
    public double Boost { get; private init; }
    /// <summary>1 + the players' average daily luck (D-036 point 8).</summary>
    public double Luck { get; private init; }
    /// <summary>The "Trash Creation Rate" chance, with the days since garbage day and the average level in it (D-036 point 6).</summary>
    public double BaseItemChance { get; private init; }
    public int DaysSinceGarbageDay { get; private init; }

    /// <summary>Rarity chances by effective tier (0 Normal to 6 Prismatic): legendary, epic, rare, uncommon; trash is the rest.</summary>
    private readonly double[,] Matrix = new double[TierExtensions.Count, 4];

    public static RollContext Now()
    {
        ModConfig config = ModEntry.Config;
        List<Farmer> players = Game1.getOnlineFarmers()?.Where(p => p != null).ToList() ?? new List<Farmer>();
        if (players.Count == 0)
            players.Add(Game1.player);
        double avg = players.Average(p => (double)ModEntry.Skill.GetLevel(p));
        double Share(int level) => players.Count(p => ModEntry.Skill.GetLevel(p) >= level) / (double)players.Count;
        double luck = 1 + players.Average(p => p.DailyLuck);

        (int garbageDay, _) = BinManager.HostGarbageDay();
        int days = (((int)Game1.Date.DayOfWeek - garbageDay % 7) % 7 + 7) % 7;
        double perLevel = config.PerLevelFillBonus; // D-061: the number the level-up and skill page text shows
        double baseChance = (config.TrashCreationRate ?? "Normal") switch
        {
            // 0.30.0 rebalance (2026-12-27): Normal 8% + 1.5% a day since garbage day; Low and High keep their old ratios to Normal
            "Low" => 0.04 + 0.0075 * days + perLevel * avg,
            "High" => 0.10 + 0.018 * days + perLevel * avg,
            _ => 0.08 + 0.015 * days + perLevel * avg
        };

        RollContext context = new()
        {
            AverageLevel = avg,
            Access = new[] { Share(config.RareMinLevel), Share(config.MegaMinLevel), Share(config.DoubleMegaMinLevel) },
            Boost = 1 + config.PerLevelRarityBonus * avg,
            Luck = luck,
            BaseItemChance = baseChance,
            DaysSinceGarbageDay = days
        };
        context.Fill();
        return context;
    }

    private void Fill()
    {
        double scale = this.Boost * this.Luck;
        for (int tier = 0; tier < TierExtensions.Count; tier++)
        {
            // D-036 point 2: max(0, ...), so legendary grows above Iron and epic above Copper
            double legendary = (0.005 + Math.Max(0, 0.00125 * (tier - 2))) * this.Access[2] * scale;
            double epic = (0.02 + Math.Max(0, 0.004 * (tier - 1))) * this.Access[1] * scale;
            double rare = (0.05 + 0.005 * tier) * this.Access[0] * scale;
            double uncommon = (0.16 + 0.01 * (tier + 1)) * scale;
            double total = legendary + epic + rare + uncommon;
            if (total > 1)
            {
                // never more than certain: scale the bands down together
                legendary /= total; epic /= total; rare /= total; uncommon /= total;
            }
            this.Matrix[tier, 0] = Math.Max(0, legendary);
            this.Matrix[tier, 1] = Math.Max(0, epic);
            this.Matrix[tier, 2] = Math.Max(0, rare);
            this.Matrix[tier, 3] = Math.Max(0, uncommon);
        }
    }

    /// <summary>Step 1: the chance this can gets an item this time: the base chance less 0.1 x how full it is.</summary>
    public double ItemChance(int items, int capacity) => this.BaseItemChance - 0.1 * (capacity > 0 ? Math.Min(1.0, items / (double)capacity) : 1.0);

    /// <summary>Step 2: 4 legendary, 3 epic, 2 rare, 1 uncommon, 0 trash.</summary>
    public int RollRarity(Tier tier, Random random) => this.RollRarity(tier, random, 1);

    /// <summary>The same, with every Uncommon-and-up chance multiplied (GI-067: Master Thief x1.2 when ransacking).</summary>
    public int RollRarity(Tier tier, Random random, double boost)
    {
        int t = Math.Clamp((int)tier, 0, TierExtensions.Count - 1);
        double total = 0;
        for (int band = 0; band < 4; band++)
            total += this.Matrix[t, band] * boost;
        double scale = total > 1 ? boost / total : boost;
        double roll = random.NextDouble(), edge = 0;
        for (int band = 0; band < 4; band++)
        {
            edge += this.Matrix[t, band] * scale;
            if (roll < edge)
                return 4 - band;
        }
        return 0;
    }

    /// <summary>The chances for one tier, for `br rolls`.</summary>
    public string Describe(Tier tier)
    {
        int t = (int)tier;
        double l = this.Matrix[t, 0], e = this.Matrix[t, 1], r = this.Matrix[t, 2], u = this.Matrix[t, 3];
        return $"{tier}: legendary {l:P2}, epic {e:P2}, rare {r:P2}, uncommon {u:P2}, trash {Math.Max(0, 1 - l - e - r - u):P2}";
    }
}
