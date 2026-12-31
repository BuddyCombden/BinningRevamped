using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewValley;
using StardewValley.Pathfinding;

namespace BinningRevamped.Framework;

/// <summary>D-027: people a little beyond earshot of a search come over to see what the noise was. If the searcher is still at the can when one of them gets within earshot, they are caught. Sneaky switches this off.</summary>
/// <remarks>Villagers are moved by the host, so the host runs this for every player; the reaction itself plays on the searcher's machine.</remarks>
internal sealed class Investigation
{
    public sealed class Request
    {
        public string Location { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Radius { get; set; }
        public int Extra { get; set; }
    }

    private sealed class Entry
    {
        public NPC Npc;
        public GameLocation Location;
        public Vector2 Can;
        public int Radius;
        public long FarmerId;
        public Point Origin;
        public int OriginFacing;
        public PathFindController Walk;
        public double Expires;
        public double ReturnAt;
        public bool Returning;
        // GI-053
        public Temperament.Mods Mods;
        public int Emote = 8;
        public double StartAt, LingerUntil, NextEmote, RestUntil;
        public bool Started;
        public int TilesMoved;
        public Point LastTile;
        public float OldAddedSpeed;
    }

    private readonly IMonitor Monitor;
    private readonly List<Entry> Active = new();
    private static ModConfig Config => ModEntry.Config;
    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    public Investigation(IMonitor monitor)
    {
        this.Monitor = monitor;
    }

    /// <summary>
    /// D-057: how far people can hear a search well enough to come and look: the final noise radius times 1.5, kept to 6-14 tiles.
    /// Subtle: x1.4, 6-13. Sneaky: x1.3, 5-12. Rarer ransacked finds add their tiles (GI-067) before the limits apply.
    /// </summary>
    public static int OuterRadius(int radius, Farmer who, int extra = 0)
    {
        (float mult, int min, int max) = ModEntry.Skill.Has(who, "Sneaky") ? (Config.SneakyInvestigateRangeMultiplier, Config.SneakyInvestigateRangeMin, Config.SneakyInvestigateRangeMax)
            : ModEntry.Skill.Has(who, "Subtle") ? (Config.SubtleInvestigateRangeMultiplier, Config.SubtleInvestigateRangeMin, Config.SubtleInvestigateRangeMax)
            : (Config.InvestigateRangeMultiplier, Config.InvestigateRangeMin, Config.InvestigateRangeMax);
        int outer = (int)MathF.Round(radius * mult) + Math.Max(0, extra);
        return Math.Max(radius, Math.Clamp(outer, min, max));
    }

    /// <summary>Forget everyone who was on their way, with their normal walking speed back (a new day, or back to the title).</summary>
    public void Clear()
    {
        for (int i = this.Active.Count - 1; i >= 0; i--)
            this.Drop(i);
    }

    /// <summary>Called on the searcher's machine after a search nobody caught.</summary>
    /// <param name="extraReach">GI-067: tiles added to the outer (investigation) ring, e.g. 1 per rarity step of a ransacked find.</param>
    public void Start(GameLocation location, Vector2 can, int radius, Farmer who, int extraReach = 0)
    {
        if (!Config.VillagersInvestigate)
            return;
        if (Context.IsMainPlayer)
            this.Begin(location, can, radius, who.UniqueMultiplayerID, extraReach);
        else
            ModEntry.Bins.Send("Investigate", new Request { Location = location.NameOrUniqueName, X = (int)can.X, Y = (int)can.Y, Radius = radius, Extra = extraReach }, Game1.MasterPlayer.UniqueMultiplayerID);
    }

    public void OnMessage(ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != ModEntry.ModId)
            return;
        if (e.Type == "Investigate" && Context.IsMainPlayer)
        {
            Request request = e.ReadAs<Request>();
            GameLocation location = Game1.getLocationFromName(request.Location);
            if (location != null)
                this.Begin(location, new Vector2(request.X, request.Y), request.Radius, e.FromPlayerID, request.Extra);
        }
        else if (e.Type == "Caught")
        {
            string name = e.ReadAs<string>();
            NPC npc = Game1.currentLocation?.characters.FirstOrDefault(p => p.Name == name);
            if (npc != null)
                this.CatchLocal(npc, Game1.player);
        }
    }

    private void Begin(GameLocation location, Vector2 can, int radius, long farmerId, int extra = 0)
    {
        if (Game1.eventUp || location.currentEvent != null)
            return;
        Farmer searcherFor = Game1.GetPlayer(farmerId) ?? Game1.player;
        int outer = OuterRadius(radius, searcherFor, extra);
        foreach (NPC npc in location.characters.ToList())
        {
            float distance = Vector2.Distance(npc.Tile, can);
            if (distance <= radius || distance > outer || npc.IsInvisible || !ModEntry.Detection.IsPerson(npc) || this.Active.Any(p => p.Npc == npc))
                continue;
            if (!ModEntry.Detection.CanHear(location, can, npc.Tile, outer))
                continue;

            // GI-030: Sneaky makes people less likely to bother, rather than never
            // GI-053: each person's chance comes from their temperament and the time of day
            Farmer searcher = Game1.GetPlayer(farmerId) ?? Game1.player;
            bool moods = Config.InvestigatorTemperaments;
            Temperament.Mods mods = moods ? Temperament.For(npc) : default;
            double chance = (moods ? Temperament.Chance(mods) : Config.InvestigateChance) * (ModEntry.Skill.Has(searcher, "Sneaky") ? Config.SneakyInvestigateMultiplier : 1f);
            double roll = Game1.random.NextDouble();
            if (roll >= chance)
            {
                // nearly bothered: stop, look toward the noise for 2 seconds, then carry on
                if (moods && roll < chance + 0.1 && !npc.isSleeping.Value)
                {
                    npc.Halt();
                    npc.faceGeneralDirection(can * 64f + new Vector2(32f, 32f));
                    ReactionIcons.Show(npc, ReactionIcons.Kind.Question, 0); // GI-069
                    npc.movementPause = 2000;
                }
                continue;
            }
            int emote = moods ? ReactionIcons.FromSpeed(mods.Speed) : 1; // GI-069: "?" at the investigator's intensity
            ReactionIcons.Show(npc, ReactionIcons.Kind.Question, emote);
            npc.faceGeneralDirection(can * 64f + new Vector2(32f, 32f));
            if (npc.controller != null || npc.isMoving() || npc.isSleeping.Value)
                continue; // on their way somewhere: they look over but keep going

            // walk to a free spot beside the can
            Point target = Point.Zero;
            PathFindController walk = null;
            foreach (Point candidate in SpotsAround(can).OrderBy(p => Vector2.Distance(new Vector2(p.X, p.Y), npc.Tile)))
            {
                if (!location.isTilePassable(new xTile.Dimensions.Location(candidate.X, candidate.Y), Game1.viewport) || location.IsTileOccupiedBy(new Vector2(candidate.X, candidate.Y)))
                    continue;
                PathFindController attempt = new(npc, location, candidate, -1);
                if (attempt.pathToEndPoint == null || attempt.pathToEndPoint.Count == 0)
                    continue;
                target = candidate;
                walk = attempt;
                break;
            }
            if (walk == null)
                continue;

            double pause = moods ? Temperament.PauseMs(mods) : 0;
            Entry entry = new()
            {
                Npc = npc, Location = location, Can = can, Radius = radius, FarmerId = farmerId,
                Origin = npc.TilePoint, OriginFacing = npc.FacingDirection, Walk = walk, Expires = Now + 14000 + pause,
                Mods = mods, Emote = emote, StartAt = Now + pause, NextEmote = Now + 1500, LastTile = npc.TilePoint, OldAddedSpeed = npc.addedSpeed
            };
            this.Active.Add(entry);
            if (moods)
                npc.addedSpeed = entry.OldAddedSpeed + npc.speed * Temperament.SpeedFactor(mods);
            if (pause <= 0)
            {
                entry.Started = true;
                npc.controller = walk;
            }
            else
            {
                npc.Halt();
                npc.movementPause = (int)pause;
            }
        }
    }

    private static IEnumerable<Point> SpotsAround(Vector2 can)
    {
        for (int ring = 1; ring <= 2; ring++)
        {
            for (int dx = -ring; dx <= ring; dx++)
            {
                for (int dy = -ring; dy <= ring; dy++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == ring)
                        yield return new Point((int)can.X + dx, (int)can.Y + dy);
                }
            }
        }
    }

    /// <summary>Host, a few times a second: see who has arrived, who gave up and who is home again.</summary>
    public void Update()
    {
        if (this.Active.Count == 0 || !Context.IsMainPlayer || !Context.IsWorldReady)
            return;
        for (int i = this.Active.Count - 1; i >= 0; i--)
        {
            Entry entry = this.Active[i];
            NPC npc = entry.Npc;
            try
            {
                if (npc.currentLocation != entry.Location || Game1.eventUp)
                {
                    this.Drop(i);
                    continue;
                }
                if (entry.Returning)
                {
                    if (npc.controller == null)
                    {
                        npc.faceDirection(entry.OriginFacing);
                        this.Drop(i);
                    }
                    else if (npc.controller != entry.Walk)
                        this.Drop(i); // their schedule took over
                    continue;
                }
                if (npc.controller != null && npc.controller != entry.Walk)
                {
                    this.Drop(i); // their schedule took over
                    continue;
                }

                // GI-053: the pause before setting off, the "?" or "!" kept up, and slow walkers resting every 3 tiles
                if (!entry.Started)
                {
                    if (Now < entry.StartAt)
                        continue;
                    entry.Started = true;
                    npc.controller = entry.Walk;
                }
                if (entry.ReturnAt <= 0 && entry.LingerUntil <= 0 && Now >= entry.NextEmote)
                {
                    ReactionIcons.Show(npc, ReactionIcons.Kind.Question, entry.Emote); // GI-069
                    entry.NextEmote = Now + 1700;
                }
                if (entry.RestUntil > 0)
                {
                    if (Now < entry.RestUntil)
                        continue;
                    entry.RestUntil = 0;
                    entry.TilesMoved = 0;
                    npc.controller = entry.Walk;
                }
                else if (Config.InvestigatorTemperaments && entry.Mods.Speed <= -2 && entry.LingerUntil <= 0 && npc.TilePoint != entry.LastTile)
                {
                    entry.LastTile = npc.TilePoint;
                    if (++entry.TilesMoved >= 3)
                    {
                        entry.RestUntil = Now + 500;
                        npc.controller = null;
                        npc.Halt();
                        continue;
                    }
                }

                if (entry.ReturnAt > 0)
                {
                    if (Now >= entry.ReturnAt)
                        this.SendHome(entry);
                    continue;
                }

                bool inEarshot = entry.LingerUntil > 0 || (Vector2.Distance(npc.Tile, entry.Can) <= entry.Radius && ModEntry.Detection.CanHear(entry.Location, entry.Can, npc.Tile, entry.Radius));
                if (inEarshot)
                {
                    npc.Halt();
                    npc.controller = null;
                    npc.faceGeneralDirection(entry.Can * 64f + new Vector2(32f, 32f));
                    // GI-053: they look around for a while (persistence); you're caught if you're at the can at any point in that time
                    if (entry.LingerUntil <= 0)
                        entry.LingerUntil = Now + (Config.InvestigatorTemperaments ? Temperament.LingerMs(entry.Mods) : 0);
                    Farmer farmer = Game1.GetPlayer(entry.FarmerId);
                    bool stillThere = farmer != null && farmer.currentLocation == entry.Location
                        && !Outfit.IsHidden(farmer) // a disguised player is just another can
                        && Math.Max(Math.Abs(farmer.Tile.X - entry.Can.X), Math.Abs(farmer.Tile.Y - entry.Can.Y)) <= Config.InvestigateCatchDistance;
                    if (!stillThere && Now < entry.LingerUntil)
                        continue;
                    if (stillThere)
                    {
                        if (farmer == Game1.player)
                            this.CatchLocal(npc, farmer);
                        else
                            ModEntry.Bins.Send("Caught", npc.Name, farmer.UniqueMultiplayerID);
                    }
                    else
                        ReactionIcons.Emote(npc, 40); // "..."
                    entry.ReturnAt = Now + (stillThere ? 4000 : 1500);
                }
                else if (Now >= entry.Expires || npc.controller == null)
                    this.SendHome(entry);
            }
            catch (Exception ex)
            {
                this.Monitor.LogOnce($"An investigating villager got confused: {ex.Message}", LogLevel.Trace);
                this.Drop(i);
            }
        }
    }

    private void Drop(int index)
    {
        Entry entry = this.Active[index];
        entry.Npc.addedSpeed = entry.OldAddedSpeed;
        this.Active.RemoveAt(index);
    }

    private void SendHome(Entry entry)
    {
        NPC npc = entry.Npc;
        entry.Returning = true;
        PathFindController back = new(npc, entry.Location, entry.Origin, entry.OriginFacing);
        if (back.pathToEndPoint == null || back.pathToEndPoint.Count == 0)
        {
            npc.controller = null;
            if (npc.TilePoint != entry.Origin)
                npc.setTilePosition(entry.Origin); // no way back on foot: put them where their schedule expects them
            entry.Walk = null;
            return;
        }
        entry.Walk = back;
        npc.controller = back;
    }

    /// <summary>The searcher's side of being found at the can.</summary>
    private void CatchLocal(NPC npc, Farmer who)
    {
        if (Game1.dialogueUp || Game1.activeClickableMenu != null || Outfit.IsTrashForm(who))
            return; // GI-074: an investigator doesn't find a disguised player
        Outfit.OnSpotted(who);
        ModEntry.Detection.ReactTo(new List<NPC> { npc }, who);
        ModEntry.Skill.RecordSearch(who, who.currentLocation, 0, caught: true, countsAsSearch: false);
    }
}
