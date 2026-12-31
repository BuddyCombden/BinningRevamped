using System;
using Microsoft.Xna.Framework;

namespace BinningRevamped.Framework;

/// <summary>Can tiers in ascending order (D-009).</summary>
public enum Tier { Default = 0, Copper = 1, Iron = 2, Gold = 3, Iridium = 4, Radioactive = 5, Prismatic = 6 }

public static class TierExtensions
{
    public const int Count = 7;

    public static Tier Parse(string value, Tier fallback = Tier.Default)
        => Enum.TryParse(value, ignoreCase: true, out Tier tier) && Enum.IsDefined(tier) ? tier : fallback;

    public static Color GetColor(this Tier tier) => tier switch
    {
        Tier.Copper => new Color(214, 122, 56),
        Tier.Iron => new Color(176, 184, 196),
        Tier.Gold => new Color(240, 200, 60),
        Tier.Iridium => new Color(150, 92, 220),
        Tier.Radioactive => new Color(110, 220, 90),
        Tier.Prismatic => new Color(255, 120, 220),
        _ => new Color(150, 150, 150)
    };

    /// <summary>The qualified ID of the bar used to craft this tier's upgrade module.</summary>
    public static string GetBarId(this Tier tier) => tier switch
    {
        Tier.Copper => "334",
        Tier.Iron => "335",
        Tier.Gold => "336",
        Tier.Iridium => "337",
        Tier.Radioactive => "910",
        Tier.Prismatic => "74",
        _ => null
    };
}
