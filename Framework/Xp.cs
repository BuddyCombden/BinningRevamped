using System;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>GI-057: one set of XP formulas for searching, piles and ransacking, plus the level 10 XP modifier.</summary>
internal static class Xp
{
    private static ModConfig Config => ModEntry.Config;

    /// <summary>An empty search: 1 + ceil(tier / 2).</summary>
    public static int Empty(int tier) => Config.XpEmptyBase + (Math.Max(0, tier) + 1) / 2;

    /// <summary>
    /// An item from a can: base x 2^rarity x (tier + 1), rounded up. With the 0.30.0 base of 2.5: 3/5/10/20/40 at the base tier
    /// (2.5 x 1, 2, 4, 8, 16). Piles count as the base tier.
    /// </summary>
    public static int Item(int rarity, int tier) => (int)Math.Ceiling(Config.XpItemBase * (1 << Math.Clamp(rarity, 0, 4)) * (Math.Max(0, tier) + 1) - 1e-6);

    /// <summary>Ransacking: 2 for nothing, 4 x 2^rarity per item.</summary>
    public static int RansackNothing => Config.XpRansackNothing;
    public static int RansackItem(int rarity) => Config.XpRansackBase * (1 << Math.Clamp(rarity, 0, 4));

    /*********
    ** Level 10 modifier
    *********/
    private const string WolId = "DaLion.Professions";
    private const string MeId = "AlanBF.MasteryExtended";
    public static string ReachedTenKey => $"{ModEntry.ModId}_ReachedTen";

    /// <summary>Remember that the player reached level 10, so Walk of Life's modifier survives a level 10 reset.</summary>
    public static void NoteLevel(Farmer who)
    {
        if (who != null && ModEntry.Skill.GetBaseLevel(who) >= 10)
            who.modData[ReachedTenKey] = "1";
    }

    /// <summary>The multiplier for this player right now (1 when it doesn't apply).</summary>
    public static double Multiplier(Farmer who)
    {
        if (who == null)
            return 1;
        var registry = ModEntry.Instance.Helper.ModRegistry;
        string mode = Config.Level10XpModifier ?? "Automatic";
        if (mode.Equals("Automatic", StringComparison.OrdinalIgnoreCase))
        {
            bool wol = registry.IsLoaded(WolId), me = registry.IsLoaded(MeId);
            mode = wol && me ? "Both" : wol ? "WalkOfLife" : me ? "MasteryExtended" : "None";
        }
        bool atTen = ModEntry.Skill.GetBaseLevel(who) >= 10;
        bool reachedTen = atTen || who.modData.ContainsKey(ReachedTenKey);
        return mode switch
        {
            "WalkOfLife" => reachedTen ? 1.5 : 1,
            "MasteryExtended" => atTen ? 2 : 1,
            "Both" => atTen ? 2.5 : 1,
            _ => 1
        };
    }
}
