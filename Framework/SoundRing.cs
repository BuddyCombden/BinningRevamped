using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StardewValley;
using StardewValley.BellsAndWhistles;
using StardewValley.TerrainFeatures;
using SObject = StardewValley.Object;

namespace BinningRevamped.Framework;

/// <summary>
/// Shows how far a search carries (GI-006). GI-074: smoothed dust is the only style. One puff per direction to the edge of the radius
/// flies out, slows like air is stopping it, rises a little as it nears the end and fades while spinning (counter-clockwise when it
/// moves down or right, clockwise up or left). A puff only goes as far as sound does before a wall, and none is sent at a wall less
/// than a tile away. Trees, bushes and critters react out to a share of the wave that depends on the best find (D-058).
/// </summary>
internal sealed class SoundRing
{
    private static ModConfig Config => ModEntry.Config;

    /// <summary>GI-074: epic finds play 10% quicker, legendary 25%.</summary>
    private static float Quicken(int rarity) => rarity >= 4 ? 0.75f : rarity == 3 ? 0.9f : 1f;

    /// <summary>How long the puffs take to reach the full radius, in milliseconds.</summary>
    private static float TravelMs(int radius, int rarity) => radius * 1000f / Math.Max(1f, Config.NoiseWaveSpeed) * Quicken(rarity);

    /// <summary>How long a puff fades once it stops, in milliseconds.</summary>
    private static float FadeMs(int rarity) => Math.Max(50f, MathHelper.Clamp(Config.NoiseWaveDuration, 0.05f, 3f) * 1000f) * Quicken(rarity);

    /// <summary>How long a wave of this radius takes to play out, in milliseconds.</summary>
    public static int GetDurationMs(int radius, int rarity = 0) => (int)(TravelMs(radius, rarity) + FadeMs(rarity));

    /// <summary>D-058: the share of the wave each kind of thing reacts within: trees, bushes, critters that scatter; past that, critters come to look.</summary>
    private static (float Trees, float Bushes, float Scatter) Reach(int rarity) => rarity switch
    {
        >= 4 => (1f, 1f, 1f),
        3 => (0.75f, 1f, 1f),
        2 => (0.5f, 0.75f, 0.75f),
        _ => (0.25f, 0.5f, 0.5f)
    };

    private sealed class Puff
    {
        public GameLocation Location;
        public TemporaryAnimatedSprite Sprite;
        public Vector2 Start, Dir;
        public float Distance, TravelMs, FadeMs, ElapsedMs, StartScale, EndScale, Rotation, Spin, Alpha;
        public bool Blocked;
    }

    private sealed class Curious
    {
        public Critter Critter;
        public Vector2 Step;
        public int TicksLeft;
    }

    private readonly List<Puff> Puffs = new();
    private readonly List<Curious> Lookers = new();

    public void Start(GameLocation location, Vector2 tile, int radius, bool visualOnly = false, int rarity = 0)
    {
        if (location == null || location != Game1.currentLocation)
            return;
        radius = Math.Max(1, radius);
        float travelMs = TravelMs(radius, rarity);
        if (Config.NoiseWaveShakesPlants)
            this.ShakePlants(location, tile, radius, travelMs / radius, visualOnly, rarity);
        this.SpawnPuffs(location, tile, radius, travelMs, FadeMs(rarity), rarity);
    }

    /// <summary>Move the puffs and the curious critters along. Called every tick.</summary>
    public void Update()
    {
        if (this.Puffs.Count == 0 && this.Lookers.Count == 0)
            return;
        float step = (float)(Game1.currentGameTime?.ElapsedGameTime.TotalMilliseconds ?? 16.7);
        for (int i = this.Puffs.Count - 1; i >= 0; i--)
        {
            Puff puff = this.Puffs[i];
            puff.ElapsedMs += step;
            if (puff.Location != Game1.currentLocation || puff.ElapsedMs >= puff.TravelMs + puff.FadeMs)
            {
                puff.Location.temporarySprites.Remove(puff.Sprite);
                this.Puffs.RemoveAt(i);
                continue;
            }
            this.Place(puff);
        }
        for (int i = this.Lookers.Count - 1; i >= 0; i--)
        {
            Curious look = this.Lookers[i];
            look.Critter.position += look.Step;
            if (--look.TicksLeft <= 0)
                this.Lookers.RemoveAt(i);
        }
    }

    public void Clear()
    {
        foreach (Puff puff in this.Puffs)
            puff.Location.temporarySprites.Remove(puff.Sprite);
        this.Puffs.Clear();
        this.Lookers.Clear();
    }

    /// <summary>One puff for each tile on the edge of the radius (one per direction), each sent as far as sound gets that way.</summary>
    private void SpawnPuffs(GameLocation location, Vector2 canTile, int radius, float travelMs, float fadeMs, int rarity)
    {
        Random random = Game1.random;
        Vector2 start = canTile * 64f + new Vector2(32f, 32f);
        float loudness = MathHelper.Clamp((radius - 2f) / 10f, 0f, 1f);
        float alpha = MathHelper.Clamp(Config.DustPuffAlpha, 0f, 1f);
        float startScale = MathHelper.Lerp(1.6f, 2.4f, loudness), endScale = MathHelper.Lerp(3.2f, 5f, loudness);
        bool winter = location.IsOutdoors && location.IsWinterHere();
        HashSet<int> angles = new();
        for (int dx = -radius; dx <= radius; dx++)
        {
            for (int dy = -radius; dy <= radius; dy++)
            {
                if ((int)MathF.Round(MathF.Sqrt(dx * dx + dy * dy)) != radius)
                    continue;
                Vector2 dir = Vector2.Normalize(new Vector2(dx, dy));
                if (!angles.Add((int)MathF.Round(MathF.Atan2(dir.Y, dir.X) * 180f / MathF.PI)))
                    continue;

                // walk out along the line to the full radius; stop short of the first tile sound doesn't reach
                float reach = radius;
                Vector2 endTile = canTile;
                for (float d = 0.5f; d <= radius + 0.01f; d += 0.25f)
                {
                    Vector2 at = canTile + dir * d;
                    Vector2 t = new(MathF.Round(at.X), MathF.Round(at.Y));
                    if (t == canTile)
                        continue;
                    if (!location.isTileOnMap(t) || Detection.IsSolid(location, (int)t.X, (int)t.Y) || !ModEntry.Detection.CanHear(location, canTile, t, radius))
                    {
                        reach = Math.Max(0f, d - 0.55f);
                        break;
                    }
                    endTile = t;
                }
                if (reach < 1f)
                    continue; // GI-074: no puff flies straight into a wall beside the can

                Color color = winter && IsSnowyOrSand(location, endTile, out bool sand) && !sand ? new Color(245, 248, 255)
                    : IsSnowyOrSand(location, endTile, out sand) && sand ? new Color(238, 214, 160)
                    : Color.Lerp(new Color(226, 220, 204), new Color(204, 192, 166), loudness);
                // GI-074: counter-clockwise moving down or right, clockwise up or left; diagonals go by their sideways part
                bool clockwise = dx != 0 ? dx < 0 : dy < 0;
                Puff puff = new()
                {
                    Location = location,
                    Start = start,
                    Dir = dir,
                    Distance = reach * 64f,
                    TravelMs = travelMs * reach / radius, // same launch speed for every puff: a short path is a short trip
                    FadeMs = fadeMs,
                    StartScale = startScale,
                    EndScale = endScale,
                    Rotation = (float)(random.NextDouble() * Math.PI * 2),
                    Spin = (clockwise ? 1f : -1f) * (0.8f + (float)random.NextDouble() * 0.4f),
                    Alpha = alpha,
                    Blocked = reach < radius - 0.01f
                };
                puff.Sprite = new TemporaryAnimatedSprite("LooseSprites\\Cursors", new Rectangle(372, 1956, 10, 10), start, flipped: random.NextDouble() < 0.5, 0f, color)
                {
                    interval = 999999f,
                    animationLength = 1,
                    totalNumberOfLoops = 99,
                    alpha = alpha,
                    scale = startScale
                };
                this.Place(puff);
                location.temporarySprites.Add(puff.Sprite);
                this.Puffs.Add(puff);
            }
        }
    }

    /// <summary>Where a puff is at its age: eased out to its stop, rising from just before it, then fading in place.</summary>
    private void Place(Puff puff)
    {
        float t = puff.ElapsedMs;
        float travel = Math.Max(1f, puff.TravelMs);
        float u = MathHelper.Clamp(t / travel, 0f, 1f);
        float eased = 1f - (1f - u) * (1f - u) * (1f - u); // fast out, slowing to a stop (cubic ease-out)
        float fade = MathHelper.Clamp((t - travel) / Math.Max(1f, puff.FadeMs), 0f, 1f);

        // the rise starts at 80% of the trip so the path curves upward rather than turning a corner
        float riseFrom = 0.8f;
        float rise = u > riseFrom ? (u - riseFrom) / (1f - riseFrom) * 6f : 0f;
        rise += fade * (puff.Blocked ? 22f : 14f);

        float scale = MathHelper.Lerp(puff.StartScale, puff.EndScale, eased) * (1f + fade * (puff.Blocked ? 0.35f : 0.25f));
        float distance = puff.Distance * eased;
        if (puff.Blocked)
            distance -= (scale - puff.EndScale) * 5f / 2f; // back off by half the growth so it doesn't spread over the wall
        Vector2 center = puff.Start + puff.Dir * distance - new Vector2(0f, rise);

        // spin fastest while flying, then a slow turn as it fades
        float speed = (1f - u) * (1f - u);
        puff.Rotation += puff.Spin * (0.02f + 0.1f * speed) * (puff.Blocked && u >= 1f ? 2f : 1f);

        TemporaryAnimatedSprite sprite = puff.Sprite;
        sprite.scale = scale;
        sprite.Position = center - new Vector2(5f, 5f) * scale; // the game draws a scaled sprite from its top-left corner
        sprite.rotation = puff.Rotation;
        sprite.alpha = puff.Alpha * (1f - fade);
        sprite.motion = Vector2.Zero;
        sprite.layerDepth = DepthFor(puff.Start.Y + puff.Dir.Y * distance + 32f);
    }

    /// <summary>Rustle plants as the wave reaches them, swaying away from the can. With NoiseWaveDropsItems on, trees and bushes get the same shake a player gives them, so seeds, fruit and berries fall (BR-054).</summary>
    private void ShakePlants(GameLocation location, Vector2 canTile, int radius, float stepMs, bool visualOnly, int rarity)
    {
        var reflection = ModEntry.Instance.Helper.Reflection;
        bool drops = Config.NoiseWaveDropsItems && !visualOnly; // only the searcher's own wave shakes things loose
        var share = Reach(rarity); // D-058
        float treeRange = radius * share.Trees;
        float bushRange = radius * share.Bushes;
        float limit = float.MaxValue;

        void Schedule(Vector2 at, float range, Action<bool> shake)
        {
            float distance = Vector2.Distance(at, canTile);
            if (distance > range || distance > limit || !ModEntry.Detection.CanHear(location, canTile, at, radius))
                return;
            bool left = canTile.X > at.X || (canTile.X == at.X && Game1.random.NextDouble() < 0.5); // sway away from the source
            int delay = ArrivalMs(distance, radius, stepMs * radius);
            DelayedAction.functionAfterDelay(() =>
            {
                try { shake(left); }
                catch (Exception ex) { ModEntry.Instance.Monitor.LogOnce($"Couldn't rustle a plant: {ex.Message}", StardewModdingAPI.LogLevel.Trace); }
            }, delay);
        }

        foreach (var pair in location.terrainFeatures.Pairs.ToList())
        {
            switch (pair.Value)
            {
                case Tree tree when !tree.stump.Value && tree.growthStage.Value >= 3:
                    bool grown = tree.growthStage.Value >= 5;
                    Schedule(pair.Key, grown ? treeRange : bushRange, left =>
                    {
                        if (tree.maxShake != 0f) return;
                        if (drops && !tree.tapped.Value)
                        {
                            if (tree.IsLeafy()) location.localSound("leafrustle");
                            tree.shake(pair.Key, doEvenIfStillShaking: false); // the same shake as a player's: seeds and all
                            tree.shakeLeft.Value = left;
                            return;
                        }
                        tree.shakeLeft.Value = left;
                        tree.maxShake = grown ? MathF.PI / 128f : MathF.PI / 64f;
                    });
                    break;
                case FruitTree fruitTree when !fruitTree.stump.Value && fruitTree.growthStage.Value >= 3:
                    bool mature = fruitTree.growthStage.Value >= 4;
                    Schedule(pair.Key, mature ? treeRange : bushRange, left =>
                    {
                        if (fruitTree.maxShake != 0f) return;
                        if (drops)
                        {
                            if (!fruitTree.IsWinterTreeHere()) location.localSound("leafrustle");
                            fruitTree.shake(pair.Key, doEvenIfStillShaking: false);
                            fruitTree.shakeLeft.Value = left;
                            return;
                        }
                        fruitTree.shakeLeft.Value = left;
                        fruitTree.maxShake = MathF.PI / 128f;
                    });
                    break;
                case Grass grass:
                    Schedule(pair.Key, radius, left =>
                    {
                        reflection.GetMethod(grass, "shake").Invoke(MathF.PI / 8f, MathF.PI / 80f, left);
                        Grass.PlayGrassSound();
                    });
                    break;
                case HoeDirt dirt when dirt.crop != null && dirt.crop.currentPhase.Value != 0:
                    Schedule(pair.Key, radius, left =>
                    {
                        dirt.shake(MathF.PI / 8f, MathF.PI / 80f, left);
                        Grass.PlayGrassSound();
                    });
                    break;
                case Bush teaBush:
                    Schedule(pair.Key, bushRange, left => ShakeBush(teaBush, pair.Key, left));
                    break;
            }
        }
        if (Config.NoiseWaveScattersCritters)
            this.ScatterCritters(location, canTile, radius, stepMs * radius, radius * share.Scatter);

        foreach (LargeTerrainFeature feature in location.largeTerrainFeatures.ToList())
        {
            if (feature is Bush bush)
                Schedule(bush.Tile, bushRange, left => ShakeBush(bush, bush.Tile, left));
        }
        foreach (var pair in location.objects.Pairs.ToList())
        {
            SObject obj = pair.Value;
            if (obj.IsWeeds())
                Schedule(pair.Key, radius, left =>
                {
                    // GI-006: weeds are solid objects with no sway of their own, so this mod draws one for them (see Patches.Weed_Draw_Prefix)
                    Swaying[obj] = (Game1.currentGameTime.TotalGameTime.TotalMilliseconds, left);
                    Grass.PlayGrassSound();
                });
        }

        void ShakeBush(Bush bush, Vector2 at, bool left)
        {
            var max = reflection.GetField<float>(bush, "maxShake");
            if (max.GetValue() != 0f)
                return;
            // the full shake drops berries like a player's would. Town bushes are left to sway only: a few of them hide story triggers.
            if (drops && !bush.townBush.Value && location is not StardewValley.Locations.Town)
            bush.shake(at, doEvenIfStillShaking: false);
            else
                max.SetValue(MathF.PI / 128f);
            location.localSound("leafrustle"); // GI-006: every bush rustles, big ones included
            reflection.GetField<bool>(bush, "shakeLeft").SetValue(left);
            bush.NeedsUpdate = true;
        }
    }

    /// <summary>Weeds currently swaying: when each started and which way it leans first.</summary>
    public static readonly System.Collections.Generic.Dictionary<SObject, (double Start, bool Left)> Swaying = new();
    public const double SwayMs = 900;

    /// <summary>The lean of a swaying weed right now, in radians (0 once it has settled).</summary>
    public static float GetSway(SObject obj)
    {
        if (!Swaying.TryGetValue(obj, out var sway))
            return 0f;
        double t = (Game1.currentGameTime.TotalGameTime.TotalMilliseconds - sway.Start) / SwayMs;
        if (t < 0 || t >= 1)
        {
            Swaying.Remove(obj);
            return 0f;
        }
        // lean away, swing back past upright, settle: the same shape as grass
        float angle = (float)(Math.Sin(t * Math.PI * 3) * (1 - t)) * (MathF.PI / 8f);
        return sway.Left ? -angle : angle;
    }

    /// <summary>When the puffs (cubic ease-out over the travel time) pass this distance from the can.</summary>
    private static int ArrivalMs(float distance, int radius, float travelMs)
    {
        float share = MathHelper.Clamp(distance / Math.Max(1, radius), 0f, 1f);
        return (int)((1f - MathF.Pow(1f - share, 1f / 3f)) * travelMs);
    }

    /// <summary>
    /// GI-006 / D-058: small animals within the scatter range bolt away from the noise with a "!" (medium); past it, out to the edge
    /// of the wave, they come a little closer to look, with a "?" (low). Both icons are the base 16x16 size.
    /// </summary>
    private void ScatterCritters(GameLocation location, Vector2 canTile, int radius, float travelMs, float scatterRange)
    {
        if (location.critters == null)
            return;
        var reflection = ModEntry.Instance.Helper.Reflection;
        Vector2 source = canTile * 64f + new Vector2(32f, 32f);
        foreach (Critter critter in location.critters.ToList())
        {
            Vector2 at = critter.position / 64f;
            float distance = Vector2.Distance(at, canTile);
            if (distance > radius || !ModEntry.Detection.CanHear(location, canTile, new Vector2(MathF.Floor(at.X), MathF.Floor(at.Y)), radius))
                continue;
            bool scatter = distance <= scatterRange + 0.01f;
            bool sourceIsRight = source.X > critter.position.X;
            DelayedAction.functionAfterDelay(() =>
            {
                try
                {
                    if (!location.critters.Contains(critter))
                        return;
                    if (!scatter)
                    {
                        // curious: face the noise and edge toward it
                        critter.flip = critter is Rabbit or Squirrel or Opossum ? sourceIsRight : !sourceIsRight;
                        Vector2 toward = source - critter.position;
                        if (toward.LengthSquared() > 1f)
                            this.Lookers.Add(new Curious { Critter = critter, Step = Vector2.Normalize(toward) * 0.8f, TicksLeft = 40 });
                        ReactionIcons.ShowCritter(critter, ReactionIcons.Kind.Question, 0);
                        return;
                    }
                    ReactionIcons.ShowCritter(critter, ReactionIcons.Kind.Exclaim, 1);
                    switch (critter)
                    {
                        case Birdie or Crow:
                            // birds take off; "flip" false flies left
                            critter.flip = !sourceIsRight;
                            reflection.GetField<int>(critter, "state").SetValue(1);
                            if (critter is Crow) Game1.playSound("crow"); else location.localSound("batFlap");
                            break;
                        case Seagull:
                            reflection.GetField<bool>(critter, "moveLeft").SetValue(sourceIsRight);
                            reflection.GetField<int>(critter, "state").SetValue(1);
                            break;
                        case Woodpecker:
                            reflection.GetField<bool>(critter, "flyingAway").SetValue(true);
                            break;
                        case CrabCritter crab:
                            crab.skittering = true;
                            break;
                        case Rabbit or Squirrel or Opossum:
                            // runners: "flip" true runs left
                            critter.flip = sourceIsRight;
                            reflection.GetField<bool>(critter, "running").SetValue(true);
                            break;
                        default:
                            Vector2 away = critter.position - source;
                            if (away.LengthSquared() > 1f)
                                this.Lookers.Add(new Curious { Critter = critter, Step = Vector2.Normalize(away) * 1.6f, TicksLeft = 30 });
                            break;
                    }
                }
                catch (Exception ex) { ModEntry.Instance.Monitor.LogOnce($"Couldn't startle a {critter.GetType().Name}: {ex.Message}", StardewModdingAPI.LogLevel.Trace); }
            }, ArrivalMs(distance, radius, travelMs));
        }
    }

    /// <summary>Layer depth for an effect on a tile row: in front of the ground, behind anything standing on that row or lower (GI-006).</summary>
    private static float DepthFor(float pixelY) => Math.Max(0.0001f, (pixelY - 24f) / 10000f);

    /// <summary>In winter, grass and dirt paths outdoors are under snow.</summary>
    private static bool IsSnowy(GameLocation location, int x, int y)
    {
        string ground = location.doesTileHaveProperty(x, y, "Type", "Back");
        return ground == "Grass" || (ground == "Dirt" && !IsSand(location, x, y));
    }

    /// <summary>The game has no "Sand" tile type: sand is typed Dirt. It is told apart by the tilesheet the tile is painted from.</summary>
    private static bool IsSand(GameLocation location, int x, int y)
    {
        string sheet = location.Map?.GetLayer("Back")?.Tiles[x, y]?.TileSheet?.ImageSource;
        return sheet != null && (sheet.Contains("beach", StringComparison.OrdinalIgnoreCase) || sheet.Contains("desert", StringComparison.OrdinalIgnoreCase) || sheet.Contains("island", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsSnowyOrSand(GameLocation location, Vector2 tile, out bool sand)
    {
        sand = location.isTileOnMap(tile) && IsSand(location, (int)tile.X, (int)tile.Y);
        return sand || (location.isTileOnMap(tile) && IsSnowy(location, (int)tile.X, (int)tile.Y));
    }

}
