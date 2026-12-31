using System;
using System.Collections.Generic;
using System.Linq;

namespace BinningRevamped.Framework.Loot;

/// <summary>
/// GI-076: which cans of one region get this week's tier bonus. One can someone took something from in the last week gets +3; then 4% of
/// the region's cans (nearest whole, may be none) get +2 and 8% (rounded up, at least one) get +1. No can gets two. Free of game types so tools/LootTest can run it.
/// </summary>
public static class WeeklyBonus
{
    /// <summary>One can that may take a bonus.</summary>
    /// <param name="Looted">Someone took an item from it in the last week.</param>
    /// <param name="CanRise">Its base tier is below Prismatic, so a bonus shows.</param>
    public readonly record struct Can(string Id, bool Looted, bool CanRise);

    public static (int One, int Two) Counts(int cans, double onePercent, double twoPercent)
    {
        if (cans <= 0)
            return (0, 0);
        int one = onePercent <= 0 ? 0 : Math.Max(1, (int)Math.Ceiling(Math.Round(cans * onePercent / 100.0, 6)));
        int two = twoPercent <= 0 ? 0 : (int)Math.Round(cans * twoPercent / 100.0, MidpointRounding.AwayFromZero);
        return (one, two);
    }

    public static Dictionary<string, int> Assign(IReadOnlyCollection<Can> cans, double onePercent, double twoPercent, bool topBonus, Random random)
    {
        Dictionary<string, int> given = new(StringComparer.OrdinalIgnoreCase);
        (int one, int two) = Counts(cans.Count, onePercent, twoPercent);
        List<Can> open = cans.Where(p => p.CanRise).ToList();

        void Give(int count, int bonus, Func<Can, bool> who)
        {
            for (int i = 0; i < count; i++)
            {
                List<Can> able = open.Where(who).ToList();
                if (able.Count == 0)
                    return;
                Can pick = able[random.Next(able.Count)];
                given[pick.Id] = bonus;
                open.RemoveAll(p => p.Id == pick.Id);
            }
        }
        if (topBonus)
            Give(1, 3, p => p.Looted);
        Give(two, 2, _ => true);
        Give(one, 1, _ => true);
        return given;
    }
}
