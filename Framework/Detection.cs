using System;
using StardewValley.Extensions;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.Characters;
using StardewValley.GameData.Characters;
using xTile.Layers;

namespace BinningRevamped.Framework;

/// <summary>Who hears you rummage: noise radius by tier and profession, blocked by buildings (D-004, D-009, D-011).</summary>
internal sealed class Detection
{
    private ModConfig Config => ModEntry.Config;

    public int GetNoiseRadius(Tier tier, Farmer who)
    {
        int radius = this.Config.BaseNoiseRadius + this.Config.NoisePerTier * (int)tier;
        float cut = ModEntry.Skill.Has(who, "Sneaky") ? this.Config.SneakyNoiseReductionPercent
            : ModEntry.Skill.Has(who, "Subtle") ? this.Config.SubtleNoiseReductionPercent : 0f;
        if (cut > 0)
            radius = (int)Math.Floor(radius * (1f - Math.Clamp(cut, 0f, 1f)));
        if (ItemManager.GetActivePicker(who) is Tier picker)
            radius += ItemManager.PickerNoise(picker); // BR-080: reaching in from afar is a bit louder
        radius -= Outfit.NoiseReduction(who); // GI-024: the trash shirt
        return Math.Max(this.MinNoiseRadius(who), radius); // GI-074: never under 3 tiles (2 with Subtle or Sneaky), after everything else
    }

    /// <summary>GI-074: the smallest a noise wave gets: 3 tiles, or 2 with Subtle or Sneaky.</summary>
    public int MinNoiseRadius(Farmer who) => ModEntry.Skill.Has(who, "Sneaky") || ModEntry.Skill.Has(who, "Subtle") ? this.Config.MinNoiseRadiusQuiet : this.Config.MinNoiseRadius;

    /// <summary>Whether a tile stops sound: anything on the Buildings layer that isn't marked passable.</summary>
    public static bool IsSolid(GameLocation location, int x, int y)
    {
        Layer layer = location.Map?.GetLayer("Buildings");
        if (layer == null || x < 0 || y < 0 || x >= layer.LayerWidth || y >= layer.LayerHeight)
            return false;
        var tile = layer.Tiles[x, y];
        return tile != null && !tile.Properties.ContainsKey("Passable") && !tile.TileIndexProperties.ContainsKey("Passable");
    }

    /// <summary>How far (in tiles) sound travels from a tile along an angle before a wall stops it.</summary>
    public float GetReach(GameLocation location, Vector2 from, float angle, float radius)
    {
        if (!this.Config.LineOfSight)
            return radius;
        Vector2 step = new(MathF.Cos(angle) * 0.5f, MathF.Sin(angle) * 0.5f);
        Vector2 position = from + new Vector2(0.5f, 0.5f);
        int solidRun = 0;
        Point last = new((int)from.X, (int)from.Y);
        for (float travelled = 0.5f; travelled <= radius; travelled += 0.5f)
        {
            position += step;
            Point tile = new((int)MathF.Floor(position.X), (int)MathF.Floor(position.Y));
            if (tile == last)
                continue;
            last = tile;
            if (IsSolid(location, tile.X, tile.Y))
            {
                if (++solidRun >= Math.Max(1, this.Config.WallThickness))
                    return Math.Max(0.5f, travelled - 0.5f * solidRun);
            }
            else
                solidRun = 0;
        }
        return radius;
    }

    public bool CanHear(GameLocation location, Vector2 canTile, Vector2 listenerTile, int radius)
    {
        float distance = Vector2.Distance(canTile, listenerTile);
        if (distance > radius)
            return false;
        if (!this.Config.LineOfSight || distance < 1.5f)
            return true;
        float angle = MathF.Atan2(listenerTile.Y - canTile.Y, listenerTile.X - canTile.X);
        return this.GetReach(location, canTile, angle, distance) >= distance - 0.6f;
    }

    /// <summary>Human characters that don't have a friendship entry but still mind you going through the trash.</summary>
    private static readonly HashSet<string> KnownPeople = new(StringComparer.OrdinalIgnoreCase) { "Marlon", "Gunther", "Morris", "Gil", "Bouncer", "Henchman", "Birdie", "Mister Qi", "Governor", "Professor Snail" };

    /// <summary>GI-018: whether a listener is a person (reacts, costs friendship, breaks a quiet search) or just a creature that happens to be nearby.</summary>
    public bool IsPerson(NPC npc)
    {
        if (this.Config.CritterNpcNames?.Contains(npc.Name, StringComparer.OrdinalIgnoreCase) == true)
            return false;
        if (this.Config.PersonNpcNames?.Contains(npc.Name, StringComparer.OrdinalIgnoreCase) == true || KnownPeople.Contains(npc.Name))
            return true;
        return npc.IsVillager && npc.CanSocialize;
    }

    /// <summary>Everyone and everything in the location that can hear a search at this tile, nearest first.</summary>
    public IEnumerable<NPC> GetListeners(GameLocation location, Vector2 tile, int radius)
    {
        return location.characters
            .Where(npc => npc is not Horse && npc is not StardewValley.Monsters.Monster && npc is not Junimo && npc is not JunimoHarvester && npc is not Child && npc is not TrashBear
                && !npc.IsInvisible && (npc.IsVillager || npc is Pet) && this.CanHear(location, tile, npc.Tile, radius))
            .OrderBy(npc => Vector2.Distance(npc.Tile, tile));
    }

    /// <summary>GI-018: a readable name for a creature. Some mods give their animals an internal name and no display name (for example "StrayCat1_Friendly_DA"); turn those into "A stray cat".</summary>
    public static string FriendlyName(NPC npc)
    {
        string shown = npc.displayName;
        bool looksInternal = string.IsNullOrWhiteSpace(shown) || shown == npc.Name && (shown.Contains('_') || shown.Any(char.IsDigit) || !shown.Contains(' ') && shown.Skip(1).Any(char.IsUpper));
        if (!looksInternal)
            return shown;
        string first = (shown ?? npc.Name ?? "").Split('_', '.', ' ')[0];
        first = new string(first.Where(c => !char.IsDigit(c)).ToArray());
        string words = System.Text.RegularExpressions.Regex.Replace(first, "(?<=[a-z])(?=[A-Z])", " ").Trim().ToLowerInvariant();
        if (words.Length == 0)
            words = "animal";
        string article = "aeiou".Contains(words[0]) ? "An" : "A";
        return $"{article} {words}";
    }

    /// <summary>React to a search. People come first: everyone in range shows their emote and the one who likes you least speaks up. Creatures only get a passing notice.</summary>
    /// <returns>True if a person caught you.</returns>
    public bool React(GameLocation location, Vector2 tile, Farmer who, int radius)
    {
        List<NPC> listeners = this.GetListeners(location, tile, radius).ToList();
        List<NPC> people = listeners.Where(this.IsPerson).ToList();
        // GI-074 (people sometimes not reacting while time is paused): say who was near and why they didn't count
        {
            var near = location.characters.Where(n => Vector2.Distance(n.Tile, tile) <= radius + 2).Select(n =>
                $"{n.Name}@{n.Tile.X},{n.Tile.Y} d={Vector2.Distance(n.Tile, tile):0.0} hears={this.CanHear(location, tile, n.Tile, radius)} person={this.IsPerson(n)} invisible={n.IsInvisible} villager={n.IsVillager}");
            ModEntry.Instance.Monitor.Log($"Search noise r={radius} at {tile.X},{tile.Y} (time {Game1.timeOfDay}, paused={Game1.isTimePaused}/{Game1.HostPaused}): {listeners.Count} listener(s), {people.Count} person(s). Near: {string.Join("; ", near)}", StardewModdingAPI.LogLevel.Debug);
        }
        if (people.Count == 0)
        {
            NPC critter = listeners.FirstOrDefault();
            if (critter != null && this.Config.CritterNotices)
            {
                ReactionIcons.Show(critter, ReactionIcons.Kind.Question, 0); // GI-069
                Game1.addHUDMessage(HUDMessage.ForCornerTextbox(ModEntry.I18n.Get("detect.critter", new { name = FriendlyName(critter) })));
            }
            return false;
        }

        this.ReactTo(people, who);
        return true;
    }

    /// <summary>These people have caught the player: everyone emotes, one speaks.</summary>
    public void ReactTo(List<NPC> people, Farmer who)
    {
        // GI-026: friendship plus manner, anxiety, age and per-character bonus; lowest speaks, ties at random
        NPC speaker = Temperament.ChooseSpeaker(people, who);

        foreach (NPC npc in people)
        {
            CharacterData data = npc.GetData();
            Dialogue dialogue = npc == speaker ? npc.TryGetDialogue("DumpsterDiveComment") : null;
            string fallback = npc.Age switch
            {
                2 => "Data\\ExtraDialogue:Town_DumpsterDiveComment_Child",
                1 => "Data\\ExtraDialogue:Town_DumpsterDiveComment_Teen",
                _ => "Data\\ExtraDialogue:Town_DumpsterDiveComment_Adult"
            };
            ReactionIcons.Show(npc, ReactionIcons.Kind.Exclaim, Intensity(npc)); // GI-069: our "!" instead of the game's emote
            if (npc == speaker || this.Config.AllWitnessesLoseFriendship)
                FriendshipGuard.Lose(who, npc, data?.DumpsterDiveFriendshipEffect ?? -25);
            if (npc != speaker)
                continue;

            Game1.Multiplayer.globalChatInfoMessage("TrashCan", who.Name, npc.GetTokenizedDisplayName());
            if (npc.Name == "Linus")
                Game1.Multiplayer.globalChatInfoMessage("LinusTrashCan");
            npc.setNewDialogue(dialogue ?? new Dialogue(npc, fallback), add: true, clearOnMovement: true);
            Game1.drawDialogue(npc);
        }

        // GI-018: everyone who saw shows it again once the dialogue box closes (it can hide them)
        List<NPC> replay = people.Where(p => p != speaker).ToList();
        if (replay.Count > 0)
        {
            Game1.afterFadeFunction previous = Game1.afterDialogues;
            Game1.afterDialogues = () =>
            {
                previous?.Invoke();
                foreach (NPC npc in replay)
                    ReactionIcons.Show(npc, ReactionIcons.Kind.Exclaim, Intensity(npc));
            };
        }
    }

    /// <summary>GI-069: how strongly someone reacts: their temperament's speed (GI-053), medium without temperaments.</summary>
    private int Intensity(NPC npc) => this.Config.InvestigatorTemperaments ? ReactionIcons.FromSpeed(Temperament.For(npc).Speed) : 1;
}
