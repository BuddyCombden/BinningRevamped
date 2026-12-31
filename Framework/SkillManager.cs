using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SpaceCore;
using StardewModdingAPI;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>The Binning skill: curve, professions, prestige ceremony and prestige grants (D-001, D-002, D-004, D-008).</summary>
internal sealed class SkillManager
{
    public static readonly int[] BaseCurve = { 100, 380, 770, 1300, 2150, 3300, 4800, 6900, 10000, 15000 };

    /// <summary>Base profession → its prestiged form.</summary>
    public static readonly Dictionary<string, string> PrestigeOf = new()
    {
        ["Subtle"] = "Sneaky", ["Recycler"] = "RecyclingMaster", ["LittleThief"] = "MasterThief",
        ["Scrapper"] = "DropShipper", ["Retrofitter"] = "Overhauler", ["Peddler"] = "Swindler"
    };

    /// <summary>The six professions Walk of Life expects, in the order it expects: the level-5 pair, then each one's level-10 pair.</summary>
    public static readonly string[] BaseKeys = { "Subtle", "Recycler", "LittleThief", "Scrapper", "Retrofitter", "Peddler" };
    public const int MaxBaseExperience = 15000;

    private readonly IModHelper Helper;
    private readonly IMonitor Monitor;
    private ModConfig Config => ModEntry.Config;
    private BinningSkill Skill;

    /// <summary>The skill's (non-prestige) Skills page icon, for the calendar (GI-044).</summary>
    public Texture2D PageIcon() => this.Skill?.NormalPageIcon;
    private readonly StardewModdingAPI.Utilities.PerScreen<string> LastProfessionSignatures = new();
    private string LastProfessionSignature { get => this.LastProfessionSignatures.Value; set => this.LastProfessionSignatures.Value = value; }

    public string SkillId => $"{ModEntry.ModId}.Binning";
    private string PrestigeKey => $"{ModEntry.ModId}/Prestiged";
    private string PrestigeXpKey => $"{ModEntry.ModId}/PrestigeXp";

    public SkillManager(IModHelper helper, IMonitor monitor)
    {
        this.Helper = helper;
        this.Monitor = monitor;
    }

    /// <summary>Whether the prestige half of the skill exists in this game (D-001: Walk of Life only, unless overridden).</summary>
    public bool PrestigeAvailable => this.Config.PrestigeMode?.ToLowerInvariant() switch
    {
        "always" => true,
        "never" => false,
        _ => this.Helper.ModRegistry.IsLoaded("DaLion.Professions")
    };

    public void Register()
    {
        Texture2D sheet = this.Helper.ModContent.Load<Texture2D>("assets/skill_and_profession_icons.png");
        this.Skill = new BinningSkill(this.SkillId, sheet);
        Skills.RegisterSkill(this.Skill);
        this.Helper.GameContent.InvalidateCache("Data/Machines");
    }

    /*********
    ** Queries
    *********/
    public bool IsRegistered => this.Skill != null;
    public bool HasPrestiged(Farmer who) => who?.modData.ContainsKey(this.PrestigeKey) == true;

    /// <summary>Levels 1-10 as SpaceCore (and Walk of Life) see them.</summary>
    public int GetBaseLevel(Farmer who) => who == null || this.Skill == null ? 0 : Math.Min(10, Skills.GetSkillLevel(who, this.SkillId));
    public int GetBaseExperience(Farmer who) => this.Skill == null || who == null ? 0 : Skills.GetExperienceFor(who, this.SkillId);

    /// <summary>XP earned past level 10 before the ceremony, held until the ceremony pays it into SpaceCore (GI-023). In the old bank mode (no Walk of Life hook) it also holds levels 11-20.</summary>
    public int GetPrestigeExperience(Farmer who)
        => who != null && who.modData.TryGetValue(this.PrestigeXpKey, out string raw) && int.TryParse(raw, out int xp) ? xp : 0;

    /// <summary>GI-023: whether levels 11-20 live in SpaceCore's own XP. True with Walk of Life (its curve, level-ups, 15/20 choices and skill bars take over after the ceremony) or with PrestigeMode "Always".</summary>
    public bool NativePrestige => this.PrestigeAvailable && (WolIntegration.Active || !this.Helper.ModRegistry.IsLoaded("DaLion.Professions"));

    /// <summary>Levels past 10 in the old bank mode only.</summary>
    public int GetPrestigeLevels(Farmer who)
    {
        if (this.NativePrestige || !this.PrestigeAvailable || !this.HasPrestiged(who) || this.GetBaseLevel(who) < 10)
            return 0;
        return Math.Clamp(this.GetPrestigeExperience(who) / Math.Max(1, this.Config.ExperiencePerPrestigeLevel), 0, 10);
    }

    /// <summary>The full Binning level, 0-20.</summary>
    public int GetLevel(Farmer who)
    {
        if (who == null || this.Skill == null)
            return 0;
        if (this.NativePrestige && this.HasPrestiged(who))
            return Math.Min(20, Skills.GetSkillLevel(who, this.SkillId));
        return this.GetBaseLevel(who) + this.GetPrestigeLevels(who);
    }

    public int GetExperience(Farmer who) => this.GetBaseExperience(who) + this.GetPrestigeExperience(who);

    /// <summary>The level used for can tier gates.</summary>
    public int GetLevelForTiers(Farmer who) => this.GetLevel(who);

    public int GetRequiredLevel(Tier tier)
    {
        int[] levels = this.Config.TierLevelRequirements;
        return levels != null && (int)tier < levels.Length ? levels[(int)tier] : 0;
    }

    /// <summary>The profession's ID in <see cref="Farmer.professions"/>. Prestige forms are the base ID + 100, the convention Walk of Life uses.</summary>
    public int GetProfessionId(string profession)
    {
        if (this.Skill == null)
            return int.MinValue;
        string baseKey = PrestigeOf.FirstOrDefault(p => p.Value == profession).Key;
        if (baseKey != null)
            return this.Skill.Professions.First(p => p.Id == baseKey).GetVanillaId() + 100;
        return this.Skill.Professions.First(p => p.Id == profession).GetVanillaId();
    }

    /// <summary>Whether a player has a profession that works right now. D-060: prestige professions are off (not lost) while levels 11-20 don't exist, such as when Walk of Life was removed.</summary>
    public bool Has(Farmer who, string profession) => this.Skill != null && who != null && (this.PrestigeAvailable || !PrestigeOf.ContainsValue(profession)) && who.professions.Contains(this.GetProfessionId(profession));
    public IEnumerable<string> ProfessionKeys => BaseKeys.Concat(PrestigeOf.Values);

    /*********
    ** Changes
    *********/
    /// <summary>Add Binning XP. After the ceremony it all goes to SpaceCore (GI-023), so mastery XP and per-level bonuses follow it. Before the ceremony, XP past level 10 is held in the bank for the ceremony to pay out.</summary>
    public void AddExperience(Farmer who, int amount)
    {
        if (amount == 0 || this.Skill == null || who == null)
            return;
        this.ClearBankAfterReset(who);
        if (amount > 0)
        {
            amount += Outfit.ExtraExperience(who, amount); // GI-024: trash pants
            Xp.NoteLevel(who);
            amount = (int)Math.Ceiling(amount * Xp.Multiplier(who)); // GI-057: level 10 modifier, rounded up
        }
        bool native = this.NativePrestige && this.HasPrestiged(who);
        if (amount < 0)
        {
            int fromBank = Math.Min(-amount, this.GetPrestigeExperience(who));
            if (fromBank > 0)
                who.modData[this.PrestigeXpKey] = (this.GetPrestigeExperience(who) - fromBank).ToString();
            int fromBase = Math.Min(-amount - fromBank, this.GetBaseExperience(who));
            if (fromBase > 0)
                Skills.AddExperience(who, this.SkillId, -fromBase);
            return;
        }
        if (native)
        {
            Skills.AddExperience(who, this.SkillId, amount);
            this.GrantPrestigeProfessions(who);
            return;
        }

        int room = Math.Max(0, MaxBaseExperience - this.GetBaseExperience(who));
        int toBase = Math.Min(amount, room);
        if (toBase > 0)
            Skills.AddExperience(who, this.SkillId, toBase);
        int rest = amount - toBase;
        if (rest <= 0 || !this.PrestigeAvailable || this.GetBaseLevel(who) < 10)
            return;

        int before = this.GetPrestigeLevels(who);
        int cap = 10 * Math.Max(this.Config.ExperiencePerPrestigeLevel, 10000);
        who.modData[this.PrestigeXpKey] = Math.Min(cap, this.GetPrestigeExperience(who) + rest).ToString();
        int after = this.GetPrestigeLevels(who);
        if (after > before && who == Game1.player)
        {
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("prestige.levelup", new { level = 10 + after }), HUDMessage.achievement_type));
            Game1.playSound("newArtifact");
        }
        this.GrantPrestigeProfessions(who);
    }

    /// <summary>GI-023: once levels 11-20 are SpaceCore's, any XP still in the bank (earned before the ceremony, or from a save made before this version) is paid into SpaceCore. Levels it crosses show their level-up screens tonight.</summary>
    private void PayOutBank(Farmer who)
    {
        if (who == null || !this.NativePrestige || !this.HasPrestiged(who))
            return;
        int bank = this.GetPrestigeExperience(who);
        if (bank <= 0)
            return;
        who.modData[this.PrestigeXpKey] = "0";
        int room = Math.Max(0, MaxBaseExperience - this.GetBaseExperience(who));
        if (room > 0)
            Skills.AddExperience(who, this.SkillId, Math.Min(room, bank)); // keep any shortfall below 10 honest first
        Skills.AddExperience(who, this.SkillId, Math.Max(0, bank - room));
        this.Monitor.Log($"Paid {bank} banked Binning XP into SpaceCore (now level {this.GetLevel(who)}).", LogLevel.Info);
    }

    private string TopXpKey => $"{ModEntry.ModId}/TopXp";

    /// <summary>
    /// Before each save: note XP past level 10. Walk of Life trims a custom skill to 15,000 XP when a save loads unless this mod's hook is
    /// in place, so an update that breaks the hook would otherwise cost the player their levels for good.
    /// </summary>
    public void NoteTopExperience(Farmer who)
    {
        if (who == null || this.Skill == null || !this.HasPrestiged(who))
            return;
        int xp = this.GetBaseExperience(who);
        if (xp > MaxBaseExperience)
            who.modData[this.TopXpKey] = xp.ToString();
        else if (xp < MaxBaseExperience)
            who.modData.Remove(this.TopXpKey); // a real reset
    }

    private void RestoreTopExperience(Farmer who)
    {
        if (who == null || !this.NativePrestige || !this.HasPrestiged(who) || !who.modData.TryGetValue(this.TopXpKey, out string raw) || !int.TryParse(raw, out int top))
            return;
        int xp = this.GetBaseExperience(who);
        if (xp < MaxBaseExperience || xp >= top)
            return;
        Skills.AddExperience(who, this.SkillId, top - xp);
        this.RemovePendingLevels(level => level > 10); // those level-ups were already seen
        this.Monitor.Log($"Gave back {top - xp} Binning XP that was trimmed from levels 11-20 (now level {this.GetLevel(who)}).", LogLevel.Info);
    }

    /// <summary>Call after loading and each morning.</summary>
    public void Refresh()
    {
        if (this.Skill == null || !Context.IsWorldReady)
            return;
        this.ClearBankAfterReset(Game1.player);
        this.RestoreTopExperience(Game1.player);
        this.PayOutBank(Game1.player);
        this.GrantPrestigeProfessions(Game1.player);
        (this.Skill as BinningSkill)?.ShowGold(this.PrestigeAvailable && this.HasPrestiged(Game1.player));
        this.CheckProfessionsChanged(force: true);
    }

    /// <summary>D-019: Walk of Life's own skill reset drops the skill to 0. When that happens the prestige bank goes with it; the ceremony stays done.</summary>
    private void ClearBankAfterReset(Farmer who)
    {
        if (who != null && this.GetBaseLevel(who) < 10 && this.GetPrestigeExperience(who) > 0)
        {
            who.modData[this.PrestigeXpKey] = "0";
            this.Monitor.Log("Binning was reset below level 10; prestige XP cleared.", LogLevel.Info);
        }
    }

    /// <summary>Levels 15 and 20 upgrade the level-5 and level-10 picks (D-002). With Walk of Life hooked, its level-up screens offer them as choices instead (GI-023), so this only runs without it.</summary>
    public void GrantPrestigeProfessions(Farmer who)
    {
        if (who == null || !this.PrestigeAvailable || !this.HasPrestiged(who) || WolIntegration.Active)
            return;
        int level = this.GetLevel(who);
        foreach ((string baseKey, string prestigeKey) in PrestigeOf)
        {
            bool tierOne = baseKey is "Subtle" or "Recycler";
            if (level < (tierOne ? 15 : 20) || !this.Has(who, baseKey) || this.Has(who, prestigeKey))
                continue;
            who.professions.Add(this.GetProfessionId(prestigeKey));
            if (who == Game1.player)
            {
                Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("prestige.granted", new { profession = ModEntry.I18n.Get($"profession.{prestigeKey}.name") }), HUDMessage.achievement_type));
                Game1.playSound("reward");
                this.CheckProfessionsChanged();
            }
        }
    }

    /// <summary>React when the player gains or loses a Binning profession (recipes, cached data).</summary>
    public void CheckProfessionsChanged(bool force = false)
    {
        if (!Context.IsWorldReady || this.Skill == null)
            return;
        string signature = string.Join(",", this.ProfessionKeys.Where(key => this.Has(Game1.player, key)));
        if (!force && signature == this.LastProfessionSignature)
            return;
        this.LastProfessionSignature = signature;
        this.Helper.GameContent.InvalidateCache("Data/CraftingRecipes");
        ModEntry.Items.SyncRecipes(Game1.player);
    }

    /*********
    ** Ceremony
    *********/
    public bool CanPrestige(Farmer who) => this.PrestigeAvailable && !this.HasPrestiged(who) && this.GetBaseLevel(who) >= 10;

    /// <summary>Trash piles (F-ENT-01) aren't in the game yet, so that requirement can't be met and is waived until they are.</summary>
    public static readonly bool TrashPilesExist = true;

    private string ProgressKey(string name) => $"{ModEntry.ModId}/Ceremony{name}";
    public int GetProgress(Farmer who, string name) => who != null && who.modData.TryGetValue(this.ProgressKey(name), out string raw) && int.TryParse(raw, out int value) ? value : 0;
    public void SetProgress(Farmer who, string name, int value) => who.modData[this.ProgressKey(name)] = value.ToString();

    /// <summary>D-022: 5 rare finds, 20 uncaught daytime searches in a town, 10 trash piles cleaned up.</summary>
    public bool MeetsCeremonyRequirements(Farmer who)
        => this.GetProgress(who, "Rare") >= this.Config.CeremonyRareFinds
        && this.GetProgress(who, "Quiet") >= this.Config.CeremonyQuietSearches
        && (!TrashPilesExist || this.GetProgress(who, "Piles") >= this.Config.CeremonyTrashPiles);

    public string DescribeProgress(Farmer who)
    {
        string text = ModEntry.I18n.Get("ceremony.progress", new
        {
            rare = Math.Min(this.GetProgress(who, "Rare"), this.Config.CeremonyRareFinds), rareGoal = this.Config.CeremonyRareFinds,
            quiet = Math.Min(this.GetProgress(who, "Quiet"), this.Config.CeremonyQuietSearches), quietGoal = this.Config.CeremonyQuietSearches
        });
        if (TrashPilesExist)
            text += " " + ModEntry.I18n.Get("ceremony.progress.piles", new { piles = Math.Min(this.GetProgress(who, "Piles"), this.Config.CeremonyTrashPiles), pilesGoal = this.Config.CeremonyTrashPiles });
        return text;
    }

    /// <summary>Count a can search toward the ceremony. Only runs between reaching level 10 and doing the ceremony.</summary>
    public void RecordSearch(Farmer who, GameLocation location, int rareItems, bool caught, bool countsAsSearch)
    {
        if (who == null || !this.CanPrestige(who))
            return;
        bool wasReady = this.MeetsCeremonyRequirements(who);
        if (rareItems > 0)
            this.Bump(who, "Rare", rareItems, this.Config.CeremonyRareFinds, "ceremony.goal.rare");
        bool daytime = Game1.timeOfDay >= 800 && Game1.timeOfDay < 1800;
        bool inTown = this.Config.CeremonyTownLocations?.Contains(location.NameOrUniqueName, StringComparer.OrdinalIgnoreCase) == true;
        if (caught && this.Config.QuietSearchesAreAStreak)
        {
            // BR-053: the quiet searches are a streak until the goal is met; a person catching you starts it over
            int quiet = this.GetProgress(who, "Quiet");
            if (quiet > 0 && quiet < this.Config.CeremonyQuietSearches)
            {
                this.SetProgress(who, "Quiet", 0);
                if (who == Game1.player)
                    Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("ceremony.quiet_reset", new { lost = quiet, goal = this.Config.CeremonyQuietSearches }), HUDMessage.error_type));
            }
        }
        else if (countsAsSearch && !caught && daytime && inTown)
            this.Bump(who, "Quiet", 1, this.Config.CeremonyQuietSearches, "ceremony.goal.quiet");
        if (!wasReady && this.MeetsCeremonyRequirements(who) && who == Game1.player)
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("ceremony.ready"), HUDMessage.newQuest_type));
    }

    /*********
    ** Lifetime counters (D-026: picker challenges)
    *********/
    private static string StatKey(string name) => $"{ModEntry.ModId}/Stat/{name}";
    public int GetStat(Farmer who, string name) => who != null && who.modData.TryGetValue(StatKey(name), out string raw) && int.TryParse(raw, out int value) ? value : 0;
    public void SetStat(Farmer who, string name, int value) => who.modData[StatKey(name)] = Math.Max(0, value).ToString();
    public void AddStat(Farmer who, string name, int amount)
    {
        if (who == null || amount <= 0)
            return;
        this.SetStat(who, name, this.GetStat(who, name) + amount);
        // GI-055: the picker challenges only count what you do with the previous picker switched on
        if ((name == "Items" || name == "RareItems" || name.StartsWith("Cans")) && ItemManager.GetActivePicker(who) is Tier picker)
            this.SetStat(who, WithPicker(picker, name), this.GetStat(who, WithPicker(picker, name)) + amount);
    }

    public static string WithPicker(Tier picker, string name) => $"Picker{(int)picker}{name}";

    /// <summary>Cans of a tier or better searched while a given picker was switched on.</summary>
    public int GetCansSearchedWith(Farmer who, Tier picker, Tier atLeast)
    {
        int total = 0;
        for (int t = (int)atLeast; t < TierExtensions.Count; t++)
            total += this.GetStat(who, WithPicker(picker, $"Cans{t}"));
        return total;
    }

    /// <summary>Cans searched whose tier was at least the given one.</summary>
    public int GetCansSearched(Farmer who, Tier atLeast)
    {
        int total = 0;
        for (int t = (int)atLeast; t < TierExtensions.Count; t++)
            total += this.GetStat(who, $"Cans{t}");
        return total;
    }

    /// <summary>GI-047: the ceremony's requirements, for the requirements screen.</summary>
    public List<RequirementsMenu.Requirement> CeremonyRequirements(Farmer who)
    {
        var list = new List<RequirementsMenu.Requirement>
        {
            new(ModEntry.I18n.Get("requirements.level"), Math.Min(this.GetBaseLevel(who), 10), 10),
            new(ModEntry.I18n.Get("requirements.profession"), this.HasLevelTenProfession(who) ? 1 : 0, 1),
            new(ModEntry.I18n.Get("requirements.rare"), this.GetProgress(who, "Rare"), this.Config.CeremonyRareFinds),
            new(ModEntry.I18n.Get("requirements.quiet"), this.GetProgress(who, "Quiet"), this.Config.CeremonyQuietSearches)
        };
        if (TrashPilesExist)
            list.Add(new(ModEntry.I18n.Get("requirements.piles"), this.GetProgress(who, "Piles"), this.Config.CeremonyTrashPiles));
        return list;
    }

    /// <summary>GI-047: what the next picker needs: the bench's challenges (D-026), then the bars.</summary>
    public List<RequirementsMenu.Requirement> PickerRequirements(Farmer who, Tier next)
    {
        var list = new List<RequirementsMenu.Requirement>();
        int index = (int)next - 1;
        if (this.Config.PickerChallenges && next > Tier.Default)
        {
            Tier previous = next - 1;
            // GI-055: counted only while the previous picker is switched on
            list.Add(new(ModEntry.I18n.Get("requirements.cans", new { tier = ModEntry.I18n.Get($"tier.{previous}") }), this.GetCansSearchedWith(who, previous, previous), this.Config.PickerCansOfPreviousTier));
            int itemsGoal = At(this.Config.PickerItemsFound, index), rareGoal = At(this.Config.PickerRareFound, index);
            if (itemsGoal > 0)
                list.Add(new(ModEntry.I18n.Get("requirements.items"), this.GetStat(who, WithPicker(previous, "Items")), itemsGoal));
            if (rareGoal > 0)
                list.Add(new(ModEntry.I18n.Get("requirements.rare_any"), this.GetStat(who, WithPicker(previous, "RareItems")), rareGoal));
            if (next == Tier.Prismatic && this.PrestigeAvailable)
                list.Add(new(ModEntry.I18n.Get("requirements.ceremony"), this.HasPrestiged(who) ? 1 : 0, 1));
        }
        string barId = "(O)" + next.GetBarId();
        int[] bars = this.Config.PickerBars;
        int count = Math.Max(1, bars != null && index >= 0 && index < bars.Length ? bars[index] : 5);
        list.Add(new(ModEntry.I18n.Get("requirements.bars", new { item = ItemRegistry.GetDataOrErrorItem(barId).DisplayName }), who.Items.CountId(barId), count));
        return list;

        static int At(int[] values, int i) => values != null && i >= 0 && i < values.Length ? values[i] : 0;
    }

    /// <summary>Count a cleaned-up trash pile toward the ceremony (D-022).</summary>
    public void RecordPile(Farmer who, int rareItems)
    {
        if (who == null || !this.CanPrestige(who))
            return;
        bool wasReady = this.MeetsCeremonyRequirements(who);
        this.Bump(who, "Piles", 1, this.Config.CeremonyTrashPiles, "ceremony.goal.piles");
        if (rareItems > 0)
            this.Bump(who, "Rare", rareItems, this.Config.CeremonyRareFinds, "ceremony.goal.rare");
        if (!wasReady && this.MeetsCeremonyRequirements(who) && who == Game1.player)
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get("ceremony.ready"), HUDMessage.newQuest_type));
    }

    private void Bump(Farmer who, string name, int amount, int goal, string doneKey)
    {
        int before = this.GetProgress(who, name);
        this.SetProgress(who, name, before + amount);
        if (before < goal && before + amount >= goal && who == Game1.player)
            Game1.addHUDMessage(new HUDMessage(ModEntry.I18n.Get(doneKey), HUDMessage.achievement_type));
    }

    /// <summary>The level-10 pick happens overnight; the ceremony has to wait for it or the choice would be lost.</summary>
    public bool HasLevelTenProfession(Farmer who) => new[] { "LittleThief", "Scrapper", "Retrofitter", "Peddler" }.Any(key => this.Has(who, key));

    /// <summary>The statue in the dumpster cave: says where the player stands, or offers the ceremony.</summary>
    public void UseStatue(GameLocation location, Farmer who)
    {
        if (this.HasPrestiged(who))
            Game1.drawObjectDialogue(ModEntry.I18n.Get("ceremony.statue_done"));
        else if (!this.PrestigeAvailable)
            Game1.drawObjectDialogue(ModEntry.I18n.Get("ceremony.statue_quiet"));
        else
        {
            // GI-047: the requirements screen; its big button performs the ceremony once everything is met
            // (GI-023: after it, Walk of Life treats Binning as mastered, so the dog statue can no longer reset it)
            string note = ModEntry.I18n.Get("ceremony.question") + (WolIntegration.Active ? " " + ModEntry.I18n.Get("ceremony.warning.reset") : "");
            Game1.activeClickableMenu = new RequirementsMenu(ModEntry.I18n.Get("requirements.ceremony.title"), note, ModEntry.I18n.Get("requirements.ceremony.button"),
                () => this.CeremonyRequirements(who), () => this.PerformCeremony(who));
        }
    }

    /// <summary>The ceremony unlocks levels 11-20. It no longer resets anything (D-016).</summary>
    public bool PerformCeremony(Farmer who, bool force = false)
    {
        if (!this.CanPrestige(who) || !this.HasLevelTenProfession(who) || (!force && !this.MeetsCeremonyRequirements(who)))
            return false;
        who.modData[this.PrestigeKey] = Game1.Date.TotalDays.ToString();
        if (!this.NativePrestige)
            who.modData[this.PrestigeXpKey] = "0";
        this.Refresh(); // pays the bank into SpaceCore when levels 11-20 are native
        Game1.playSound("yoba");
        Game1.flashAlpha = 1f;
        Game1.drawObjectDialogue(ModEntry.I18n.Get("ceremony.done"));
        this.Monitor.Log($"{who.Name} completed the Binning ceremony; levels 11-20 are open.", LogLevel.Info);
        return true;
    }

    private void RemovePendingLevels(Func<int, bool> match)
    {
        try
        {
            var pending = HarmonyLib.AccessTools.Property(typeof(Skills), "NewLevels")?.GetValue(null) as List<KeyValuePair<string, int>>;
            pending?.RemoveAll(p => p.Key == this.SkillId && match(p.Value));
        }
        catch (Exception ex) { this.Monitor.LogOnce($"Couldn't edit SpaceCore's pending level-ups: {ex.Message}", LogLevel.Trace); }
    }

    /// <summary>Remove a profession along with everything that depends on it (its level-10 branches and prestige forms).</summary>
    /// <remarks>Removing only a level-5 profession leaves its level-10 branches behind, and Walk of Life then refuses to offer that level-5 profession again (BR-032).</remarks>
    public void RemoveProfession(Farmer who, string key)
    {
        List<string> remove = new() { key };
        if (key == "Subtle") remove.AddRange(new[] { "LittleThief", "Scrapper" });
        if (key == "Recycler") remove.AddRange(new[] { "Retrofitter", "Peddler" });
        foreach (string baseKey in remove.ToList())
        {
            if (PrestigeOf.TryGetValue(baseKey, out string prestige))
                remove.Add(prestige);
        }
        foreach (string name in remove)
            who.professions.Remove(this.GetProfessionId(name));
        this.CheckProfessionsChanged();
    }

    /// <summary>Testing: wipe parts of the player's Binning state. What: profs, level, stats or all.</summary>
    public void Reset(Farmer who, string what)
    {
        bool all = what == "all";
        if (all || what == "profs")
        {
            foreach (string key in this.ProfessionKeys.ToList())
                who.professions.Remove(this.GetProfessionId(key));
        }
        if (all || what == "level")
        {
            who.modData[this.PrestigeXpKey] = "0";
            int xp = this.GetBaseExperience(who);
            if (xp > 0)
                Skills.AddExperience(who, this.SkillId, -xp);
            this.RemovePendingLevels(_ => true);
        }
        if (all || what == "stats")
        {
            foreach (string name in new[] { "Rare", "Quiet", "Piles" })
                who.modData.Remove(this.ProgressKey(name));
        }
        if (all)
        {
            who.modData.Remove(this.PrestigeKey);
            who.modData.Remove(this.PrestigeXpKey);
            who.modData.Remove(this.TopXpKey);
        }
        this.Refresh();
    }

    public void UndoCeremony(Farmer who)
    {
        // levels 11-20 go back into the bank, so redoing the ceremony restores them
        int extra = Math.Max(0, this.GetBaseExperience(who) - MaxBaseExperience);
        who.modData.Remove(this.PrestigeKey);
        who.modData.Remove(this.PrestigeXpKey);
        who.modData.Remove(this.TopXpKey);
        if (extra > 0)
        {
            Skills.AddExperience(who, this.SkillId, -extra);
            who.modData[this.PrestigeXpKey] = extra.ToString();
            this.RemovePendingLevels(level => level > 10);
        }
        foreach (string name in new[] { "Rare", "Quiet", "Piles" })
            who.modData.Remove(this.ProgressKey(name));
        foreach (string key in PrestigeOf.Values)
            who.professions.Remove(this.GetProfessionId(key));
        this.Refresh();
    }

    /*********
    ** Skill definition
    *********/
    private sealed class BinningSkill : Skills.Skill
    {
        public readonly Texture2D NormalPageIcon, GoldPageIcon;
        /// <summary>The Skills tab shows the golden can once the ceremony is done, as Walk of Life does for its own skills.</summary>
        public void ShowGold(bool gold) => this.SkillsPageIcon = gold ? this.GoldPageIcon : this.NormalPageIcon;

        public BinningSkill(string id, Texture2D sheet) : base(id)
        {
            this.Icon = Crop(sheet, new Rectangle(0, 0, 16, 16));
            this.NormalPageIcon = this.SkillsPageIcon = Crop(sheet, new Rectangle(16, 0, 10, 10));
            this.GoldPageIcon = Crop(sheet, new Rectangle(32, 0, 10, 10)); // GI-041: row 1 is icon, page icon, prestige page icon
            this.ExperienceBarColor = new Color(122, 132, 150);
            // GI-023: Walk of Life replaces this with its own 20-level curve. Without it, PrestigeMode "Always" gets a flat step per level past 10.
            this.ExperienceCurve = ModEntry.Config.PrestigeMode?.Equals("Always", StringComparison.OrdinalIgnoreCase) == true && !ModEntry.Instance.Helper.ModRegistry.IsLoaded("DaLion.Professions")
                ? BaseCurve.Concat(Enumerable.Range(1, 10).Select(i => MaxBaseExperience + i * Math.Max(1, ModEntry.Config.ExperiencePerPrestigeLevel))).ToArray()
                : BaseCurve;

            // Exactly six professions, in this order: Walk of Life rejects a custom skill with any other count.
            // GI-041 sheet, row 2: Recycler, Subtle, Bin Addict, Peddler, Little Thief, Scrapper (row 3 the prestige forms)
            // BaseKeys order: Subtle, Recycler, LittleThief, Scrapper, Retrofitter (Bin Addict), Peddler
            int[] columns = { 1, 0, 4, 5, 2, 3 };
            for (int i = 0; i < BaseKeys.Length; i++)
                this.Professions.Add(new BinningProfession(this, BaseKeys[i]) { Icon = Crop(sheet, new Rectangle(columns[i] * 16, 16, 16, 16)) });

            Profession Get(string key) => this.Professions.First(p => p.Id == key);
            // Walk of Life reads these by position: [level 5], [level 10 after the first], [level 10 after the second].
            this.ProfessionsForLevels.Add(new ProfessionPair(5, Get("Subtle"), Get("Recycler")));
            this.ProfessionsForLevels.Add(new ProfessionPair(10, Get("LittleThief"), Get("Scrapper"), Get("Subtle")));
            this.ProfessionsForLevels.Add(new ProfessionPair(10, Get("Retrofitter"), Get("Peddler"), Get("Recycler")));
        }

        public override string GetName() => ModEntry.I18n.Get("skill.name");

        public override List<string> GetExtraLevelUpInfo(int level)
        {
            // GI-035: the text rows of LevelUnlocks (the level-up screen itself is drawn by LevelUnlocks with pictures and recipes)
            return LevelUnlocks.For(level).Where(p => p.Kind != LevelUnlocks.Kind.Recipe).Select(p => p.Text).ToList();
        }

        public override string GetSkillPageHoverText(int level)
        {
            int full = Context.IsWorldReady ? Math.Max(level, ModEntry.Skill.GetLevel(Game1.player)) : level;
            string text = ModEntry.I18n.Get("skill.hover", new { fill = (full * ModEntry.Config.PerLevelFillBonus * 100).ToString("0.##"), rare = (full * ModEntry.Config.PerLevelRarityBonus * 100).ToString("0.#") });
            if (Context.IsWorldReady && ModEntry.Skill.HasPrestiged(Game1.player) && !ModEntry.Skill.PrestigeAvailable)
                text += "\n" + ModEntry.I18n.Get("skill.hover.prestige_off"); // D-060
            else if (Context.IsWorldReady && ModEntry.Skill.HasPrestiged(Game1.player) && !ModEntry.Skill.NativePrestige)
                text += "\n" + ModEntry.I18n.Get("skill.hover.prestige", new { level = full, xp = ModEntry.Skill.GetPrestigeExperience(Game1.player), per = ModEntry.Config.ExperiencePerPrestigeLevel });
            return text;
        }

        private static Texture2D Crop(Texture2D source, Rectangle area)
        {
            Color[] data = new Color[area.Width * area.Height];
            source.GetData(0, area, data, 0, data.Length);
            Texture2D texture = new(Game1.graphics.GraphicsDevice, area.Width, area.Height);
            texture.SetData(data);
            return texture;
        }
    }

    private sealed class BinningProfession : Skills.Skill.Profession
    {
        public BinningProfession(Skills.Skill skill, string id) : base(skill, id) { }

        public override string GetName() => ModEntry.I18n.Get($"profession.{this.Id}.name");

        public override string GetDescription()
        {
            ModConfig config = ModEntry.Config;
            return ModEntry.I18n.Get($"profession.{this.Id}.desc", new
            {
                subtle = (config.SubtleNoiseReductionPercent * 100).ToString("0"),
                sneaky = (config.SneakyNoiseReductionPercent * 100).ToString("0"),
                scrapper = (config.ScrapperBonus * 100).ToString("0"),
                dropshipper = (config.DropShipperBonus * 100).ToString("0")
            });
        }

        public override void DoImmediateProfessionPerk() => ModEntry.Skill.CheckProfessionsChanged();
        public override void UndoImmediateProfessionPerk() => ModEntry.Skill.CheckProfessionsChanged();
    }
}
