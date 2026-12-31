using System;
using System.Reflection;
using HarmonyLib;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>GI-023 / GI-016: Walk of Life already runs levels 11-20 for vanilla skills: a 20-level curve from its own config, level-up screens offering the prestige form of each profession at 15 and 20, the coloured bars on the Skills tab, and no dog-statue reset once a skill is mastered. It does all of that for SpaceCore skills too, except that <c>CustomSkill.CanGainPrestigeLevels()</c> always answers no. After the Binning ceremony this answers yes for Binning, so Walk of Life's own system takes over.</summary>
internal static class WolIntegration
{
    /// <summary>Whether the hook is in place.</summary>
    public static bool Active { get; private set; }

    private static IMonitor Monitor;
    private static PropertyInfo StringIdProperty;

    public static void Apply(Harmony harmony, IModHelper helper, IMonitor monitor)
    {
        Monitor = monitor;
        if (!helper.ModRegistry.IsLoaded("DaLion.Professions") || string.Equals(ModEntry.Config.PrestigeMode, "Never", StringComparison.OrdinalIgnoreCase))
            return;
        try
        {
            Type customSkill = AccessTools.TypeByName("DaLion.Professions.Framework.CustomSkill") ?? throw new InvalidOperationException("CustomSkill type not found");
            StringIdProperty = AccessTools.Property(customSkill, "StringId") ?? throw new InvalidOperationException("StringId not found");
            MethodInfo canGain = AccessTools.Method(customSkill, "CanGainPrestigeLevels") ?? throw new InvalidOperationException("CanGainPrestigeLevels not found");
            MethodInfo revalidate = AccessTools.Method(customSkill, "Revalidate") ?? throw new InvalidOperationException("Revalidate not found");
            harmony.Patch(canGain, postfix: new HarmonyMethod(typeof(WolIntegration), nameof(CanGainPrestigeLevels_Postfix)));
            harmony.Patch(revalidate, prefix: new HarmonyMethod(typeof(WolIntegration), nameof(Revalidate_Prefix)));
            Active = true;
            monitor.Log("Hooked into Walk of Life: after the ceremony, Binning levels 11-20 use its prestige system.", LogLevel.Trace);
        }
        catch (Exception ex)
        {
            Active = false;
            monitor.Log($"Couldn't hook into Walk of Life ({ex.Message}). Binning levels 11-20 fall back to this mod's own XP bank.", LogLevel.Warn);
        }
    }

    private static bool IsBinning(object skill)
    {
        try { return StringIdProperty?.GetValue(skill) as string == ModEntry.Skill.SkillId; }
        catch { return false; }
    }

    /// <summary>Binning counts as mastered once the ceremony is done.</summary>
    private static void CanGainPrestigeLevels_Postfix(object __instance, ref bool __result)
    {
        if (!__result && Context.IsWorldReady && IsBinning(__instance) && ModEntry.Skill.HasPrestiged(Game1.player))
            __result = true;
    }

    /// <summary>Walk of Life trims every custom skill back to 15,000 XP on load, whatever its level cap. For Binning after the ceremony, trim to the top of the 20-level curve instead.</summary>
    private static bool Revalidate_Prefix(object __instance)
    {
        try
        {
            if (!Context.IsWorldReady || !IsBinning(__instance) || !ModEntry.Skill.HasPrestiged(Game1.player))
                return true;
            int[] curve = SpaceCore.Skills.GetSkill(ModEntry.Skill.SkillId)?.ExperienceCurve;
            int max = curve != null && curve.Length > 0 ? curve[^1] : int.MaxValue;
            int xp = SpaceCore.Skills.GetExperienceFor(Game1.player, ModEntry.Skill.SkillId);
            if (xp > max)
                SpaceCore.Skills.AddExperience(Game1.player, ModEntry.Skill.SkillId, max - xp);
            return false;
        }
        catch (Exception ex)
        {
            Monitor.LogOnce($"Binning revalidate hook failed: {ex.Message}", LogLevel.Trace);
            return true;
        }
    }
}
