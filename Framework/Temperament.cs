using System;
using System.Collections.Generic;
using StardewValley;
using System.Linq;
using StardewModdingAPI.Events;
using StardewValley.Extensions;
using StardewValley.GameData.Characters;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-053: how curious, persistent and quick a villager is about a noise, from the traits every character already has in the
/// game's data (Manner, SocialAnxiety, Optimism, Age; mods fill these in for their own people), plus the time of day.
/// </summary>
internal static class Temperament
{
    public readonly record struct Mods(int Curiosity, int Persistence, int Speed);

    /// <summary>Trait part, worked out once per character.</summary>
    private static readonly Dictionary<string, Mods> Cache = new();

    public static void Reset() => Cache.Clear();

    public static Mods For(NPC npc)
    {
        if (!Cache.TryGetValue(npc.Name, out Mods traits))
            Cache[npc.Name] = traits = FromTraits(npc.GetData());
        Mods time = FromTime(Game1.timeOfDay);
        return new Mods(traits.Curiosity + time.Curiosity, traits.Persistence + time.Persistence, traits.Speed + time.Speed);
    }

    private static Mods FromTraits(CharacterData data)
    {
        if (data == null)
            return new Mods(0, 0, 0);
        int c = 0, p = 0, s = 0;
        void Add(int dc, int dp, int ds) { c += dc; p += dp; s += ds; }
        switch (data.Manner)
        {
            case NpcManner.Polite: Add(-1, -1, 0); break;
            case NpcManner.Rude: Add(+1, 0, +2); break;
        }
        switch (data.SocialAnxiety)
        {
            case NpcSocialAnxiety.Outgoing: Add(+2, +1, +1); break;
            case NpcSocialAnxiety.Shy: Add(-1, 0, -2); break;
        }
        switch (data.Optimism)
        {
            case NpcOptimism.Positive: Add(-1, -1, -1); break;
            case NpcOptimism.Negative: Add(+1, +2, +1); break;
        }
        switch (data.Age)
        {
            case NpcAge.Adult: Add(0, +1, 0); break;
            case NpcAge.Teen: Add(-2, -1, +1); break;
            case NpcAge.Child: Add(+1, +1, +1); break;
        }
        return new Mods(c, p, s);
    }

    /// <summary>Morning 6am-10am, midday 10am-4pm, evening 4pm-8pm, night 8pm-6am.</summary>
    private static Mods FromTime(int time)
    {
        if (time >= 600 && time < 1000)
            return new Mods(+1, -1, 0);
        if (time >= 1000 && time < 1600)
            return new Mods(0, +1, +1);
        if (time >= 1600 && time < 2000)
            return new Mods(+1, 0, 0);
        return new Mods(-1, -1, -2);
    }

    /// <summary>Chance to come and look: 60% at 0, 6% more or less per point of curiosity.</summary>
    public static double Chance(Mods mods) => Math.Clamp(ModEntry.Config.InvestigateBaseChance + ModEntry.Config.InvestigateCuriosityStep * mods.Curiosity, 0, 1);

    /// <summary>How long they look around once in earshot: 1.5s at 0, 0.15s per point.</summary>
    public static double LingerMs(Mods mods) => Math.Max(300, 1500 + 150 * mods.Persistence);

    /// <summary>How long they pause before setting off: 0.7s at 0, 0.1s less per point of speed.</summary>
    public static double PauseMs(Mods mods) => Math.Max(0, 700 - 100 * mods.Speed);

    /// <summary>Walking speed change: 5% faster per point above 0, 3% slower per point below.</summary>
    public static float SpeedFactor(Mods mods) => mods.Speed > 0 ? 0.05f * mods.Speed : 0.03f * mods.Speed;

    /*********
    ** GI-026: who speaks up when several people catch you
    *********/
    /// <summary>Per-character speaker bonus in Data/Characters CustomFields; Linus ships with LinusSpeakerBonus. Any mod can set it for its own people.</summary>
    public static string SpeakerBonusField => $"{ModEntry.ModId}/SpeakerBonus";

    public static void OnAssetRequested(AssetRequestedEventArgs e)
    {
        if (!e.NameWithoutLocale.IsEquivalentTo("Data/Characters"))
            return;
        e.Edit(asset =>
        {
            var data = asset.AsDictionary<string, CharacterData>().Data;
            if (data.TryGetValue("Linus", out CharacterData linus))
            {
                linus.CustomFields ??= new Dictionary<string, string>();
                linus.CustomFields.TryAdd(SpeakerBonusField, ModEntry.Config.LinusSpeakerBonus.ToString());
            }
        }, AssetEditPriority.Early);
    }

    /// <summary>Friendship points plus manner, anxiety, age and the character's own bonus. The lowest score speaks.</summary>
    public static int SpeakerScore(NPC npc, Farmer who)
    {
        var c = ModEntry.Config;
        int score = who.friendshipData.TryGetValue(npc.Name, out Friendship f) ? f.Points : 0;
        CharacterData data = npc.GetData();
        if (data == null)
            return score;
        score += data.Manner switch { NpcManner.Rude => c.SpeakerRudeModifier, NpcManner.Polite => c.SpeakerPoliteModifier, _ => 0 };
        score += data.SocialAnxiety switch { NpcSocialAnxiety.Outgoing => c.SpeakerOutgoingModifier, NpcSocialAnxiety.Shy => c.SpeakerShyModifier, _ => 0 };
        score += data.Age switch { NpcAge.Teen => c.SpeakerTeenBonus, NpcAge.Child => c.SpeakerChildBonus, _ => 0 };
        if (data.CustomFields != null && data.CustomFields.TryGetValue(SpeakerBonusField, out string raw) && int.TryParse(raw, out int bonus))
            score += bonus;
        return score;
    }

    /// <summary>The witness with the lowest score; ties are broken at random.</summary>
    public static NPC ChooseSpeaker(List<NPC> people, Farmer who)
    {
        var scored = people.Select(p => (Npc: p, Score: SpeakerScore(p, who))).ToList();
        int lowest = scored.Min(p => p.Score);
        return Game1.random.ChooseFrom(scored.Where(p => p.Score == lowest).Select(p => p.Npc).ToList());
    }
}
