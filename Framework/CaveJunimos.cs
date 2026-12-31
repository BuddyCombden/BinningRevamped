using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.Menus;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-073: the three trash Junimos who live in the dumpster cave (Tally, Bungee and Clang). Each day they follow one of three
/// routines from assets/cave_junimos.json; they wave when you come in, are solid like villagers (you can push past with effort),
/// and each has its own intros and tips. GI-072: the Linus cave scene moves its own Junimos with the same steps, through an event command.
/// </summary>
/// <remarks>
/// Steps (one string each): "walk U|D|L|R tiles", "face U|D|L|R", "anim name cycles[-max] [U|D|L|R]" (walk, bounce, idle, excited, rest,
/// cheer, search, wave, carry; any but carry puts down what it holds; 999 cycles = until told otherwise), "carry [item]", "drop",
/// "hold ms" (first carry frame with a new item), "pause ms", "again steps min-max" (repeat the steps before it), "sway" (half a tile,
/// right then left), and "greet" (wave until you are within GreetRange, then bounce and face you).
/// Positions are tiles and can be halves. Every player sees their own copy.
/// </remarks>
internal static class CaveJunimos
{
    /*********
    ** Data
    *********/
    public sealed class SetData
    {
        public float[] Start { get; set; } = { 10f, 8f };
        public List<string> Steps { get; set; } = new();
    }

    public sealed class JunimoData
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Tint { get; set; } = "#ffffff";
        /// <summary>"Glasses" (Junimo_BrokenGlasses) or "Hat" (Junimo_TrashHat).</summary>
        public string Overlay { get; set; } = "Glasses";
        public List<SetData> Sets { get; set; } = new();
    }

    public sealed class FileData
    {
        /// <summary>Walking speed in tiles per second.</summary>
        public float Speed { get; set; } = 1.6f;
        public float GreetRange { get; set; } = 4f;
        public int EnterWaveMs { get; set; } = 1600;
        /// <summary>How long you walk into a Junimo before you slip past it.</summary>
        public int PushThroughMs { get; set; } = 700;
        public List<JunimoData> Junimos { get; set; } = new();
    }

    private sealed class Step
    {
        public string Op;
        public string Name;
        public float Amount;
        public int Min;
        public int Max;
        public int Dir = -1;
    }

    private sealed class Junimo
    {
        public string Id;
        public string Name;
        public Color Tint = Color.White;
        public string Overlay = "Glasses";
        public Vector2 Pos;
        public int Facing = 2;
        public List<Step> Steps = new();
        public bool Loop = true;
        public int Index;
        public bool Started;
        public string Anim = "idle";
        public int Dir = 2;
        public double AnimClock;
        public int WaveMs = 250;
        public double StepLeftMs;
        public float TilesLeft;
        public int MoveDir = 2;
        public int Carry = -1;
        public bool Blocked;
        public bool Greeter;
        public double FaceClock;
        public bool SwayRight = true;
        public readonly Dictionary<int, int> AgainLeft = new();
    }

    public const string CommandName = "BinningRevampedJunimo";
    private const int CarryItems = 7; // assets/junimo_carry.png
    private static FileData Data = new();
    private static readonly PerScreen<List<Junimo>> WanderersScreens = new(() => new());
    private static List<Junimo> Wanderers => WanderersScreens.Value;
    private static readonly PerScreen<List<Junimo>> SceneScreens = new(() => new());
    private static List<Junimo> Scene => SceneScreens.Value;
    private static readonly PerScreen<int> BuiltDayScreens = new(() => -1);
    private static int BuiltDay { get => BuiltDayScreens.Value; set => BuiltDayScreens.Value = value; }
    /// <summary>`br junimos set n`: today's set, chosen by hand (index from 0), and the day it was chosen for.</summary>
    private static int OverrideSet = -1, OverrideDay = -1;
    private static readonly PerScreen<double> NowScreens = new();
    private static double Now { get => NowScreens.Value; set => NowScreens.Value = value; }
    private static readonly PerScreen<double> WaveUntilScreens = new();
    private static double WaveUntil { get => WaveUntilScreens.Value; set => WaveUntilScreens.Value = value; }
    private static readonly PerScreen<double> PushMsScreens = new();
    private static double PushMs { get => PushMsScreens.Value; set => PushMsScreens.Value = value; }
    private static readonly PerScreen<Junimo> TouchingScreens = new();
    private static Junimo Touching { get => TouchingScreens.Value; set => TouchingScreens.Value = value; }
    private static readonly PerScreen<Junimo> PassingThroughScreens = new();
    private static Junimo PassingThrough { get => PassingThroughScreens.Value; set => PassingThroughScreens.Value = value; }
    private static IMonitor Monitor;

    private static string TalkKey(string id) => $"{ModEntry.ModId}/JunimoTalk/{id}";

    /*********
    ** Setup
    *********/
    public static void Register(IModHelper helper, IMonitor monitor)
    {
        Monitor = monitor;
        try
        {
            Data = helper.Data.ReadJsonFile<FileData>("assets/cave_junimos.json") ?? new FileData();
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't read assets/cave_junimos.json, so the cave Junimos stay away: {ex.Message}", LogLevel.Warn);
            Data = new FileData();
        }
        try
        {
            Event.RegisterCommand(CommandName, (@event, args, context) =>
            {
                try
                {
                    RunCommand(args);
                }
                catch (Exception ex)
                {
                    Monitor.Log($"Junimo event command failed: {ex}", LogLevel.Warn);
                }
                @event.CurrentCommand++;
            });
        }
        catch (Exception ex)
        {
            monitor.Log($"Couldn't add the Junimo event command (the Linus cave scene will run without its Junimos): {ex.Message}", LogLevel.Warn);
        }
    }

    public static void Patch(Harmony harmony)
    {
        harmony.Patch(AccessTools.Method(typeof(GameLocation), nameof(GameLocation.draw), new[] { typeof(SpriteBatch) }), postfix: new HarmonyMethod(typeof(CaveJunimos), nameof(Draw_Postfix)));
        MethodInfo colliding = typeof(GameLocation).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == nameof(GameLocation.isCollidingPosition) && m.DeclaringType == typeof(GameLocation))
            .OrderByDescending(m => m.GetParameters().Length)
            .First();
        harmony.Patch(colliding, postfix: new HarmonyMethod(typeof(CaveJunimos), nameof(IsCollidingPosition_Postfix)));
    }

    /// <summary>Lay out today's routines (the set cycles 1, 2, 3 by day).</summary>
    private static void Build()
    {
        Wanderers.Clear();
        BuiltDay = Game1.Date.TotalDays;
        foreach (JunimoData data in Data.Junimos ?? new())
        {
            if (data?.Sets == null || data.Sets.Count == 0)
                continue;
            SetData set = data.Sets[TodaysSet() % data.Sets.Count];
            Junimo j = New(data.Id, data.Name, data.Tint, data.Overlay, set.Start);
            j.Steps = (set.Steps ?? new()).Select(Parse).Where(p => p != null).ToList();
            j.Greeter = j.Steps.Count > 0 && j.Steps[0].Op == "greet";
            Wanderers.Add(j);
        }
    }

    private static Junimo New(string id, string name, string tint, string overlay, float[] start)
    {
        return new Junimo
        {
            Id = id,
            Name = name,
            Tint = ParseColor(tint),
            Overlay = overlay ?? "Glasses",
            Pos = start != null && start.Length >= 2 ? new Vector2(start[0], start[1]) : new Vector2(10, 8)
        };
    }

    /// <summary>Today's set, from 0: the one chosen with `br junimos set`, else the day's turn in the cycle.</summary>
    private static int TodaysSet() => OverrideDay == Game1.Date.TotalDays && OverrideSet >= 0 ? OverrideSet : Game1.Date.TotalDays % 3;

    /// <summary>Test command: use set <paramref name="set"/> (1 to 3) for the rest of today; the Junimos start it at once.</summary>
    public static void ChooseSet(int set)
    {
        OverrideSet = Math.Max(0, set - 1);
        OverrideDay = Game1.Date.TotalDays;
        if (Game1.currentLocation?.Name == DumpsterCave.LocationName)
            OnEntered();
        else
            BuiltDay = -1;
    }

    /// <summary>Coming into the cave: everyone starts today's routine fresh, and waves for a moment first.</summary>
    public static void OnEntered()
    {
        Build();
        WaveUntil = Now + Math.Max(0, Data.EnterWaveMs);
        PassingThrough = null;
        PushMs = 0;
    }

    /*********
    ** Parsing
    *********/
    private static int ParseDir(string s) => s?.ToUpperInvariant() switch { "U" => 0, "R" => 1, "D" => 2, "L" => 3, _ => -1 };

    private static float ParseFloat(string s, float fallback) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

    private static (int Min, int Max) ParseRange(string s, int fallback)
    {
        if (string.IsNullOrWhiteSpace(s))
            return (fallback, fallback);
        string[] parts = s.Split('-');
        int min = int.TryParse(parts[0], out int a) ? a : fallback;
        int max = parts.Length > 1 && int.TryParse(parts[1], out int b) ? b : min;
        return (Math.Min(min, max), Math.Max(min, max));
    }

    private static Color ParseColor(string hex)
    {
        hex = (hex ?? "").Trim().TrimStart('#');
        if (hex.Length == 6 && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb))
            return new Color((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);
        return Color.White;
    }

    private static Step Parse(string text)
    {
        string[] p = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length == 0)
            return null;
        Step step = new() { Op = p[0].ToLowerInvariant() };
        switch (step.Op)
        {
            case "walk":
                step.Dir = ParseDir(p.ElementAtOrDefault(1));
                step.Amount = ParseFloat(p.ElementAtOrDefault(2), 1f);
                break;
            case "face":
                step.Dir = ParseDir(p.ElementAtOrDefault(1));
                break;
            case "anim":
                step.Name = (p.ElementAtOrDefault(1) ?? "idle").ToLowerInvariant();
                (step.Min, step.Max) = ParseRange(p.ElementAtOrDefault(2), 1);
                step.Dir = ParseDir(p.ElementAtOrDefault(3));
                break;
            case "carry":
                step.Min = int.TryParse(p.ElementAtOrDefault(1), out int item) ? item : -1;
                break;
            case "hold":
            case "pause":
                step.Amount = ParseFloat(p.ElementAtOrDefault(1), 500f);
                break;
            case "again":
                step.Amount = ParseFloat(p.ElementAtOrDefault(1), 1f);
                (step.Min, step.Max) = ParseRange(p.ElementAtOrDefault(2), 1);
                break;
            case "drop":
            case "greet":
            case "sway":
                break;
            default:
                Monitor?.Log($"Cave Junimos: unknown step '{text}' skipped.", LogLevel.Trace);
                return null;
        }
        return step;
    }

    /*********
    ** Animation (Characters/Junimo, 8 frames to a row; your hat and glasses sheets use the same frames)
    *********/
    private static int[] Frames(int from, int to) => Enumerable.Range(from, to - from + 1).ToArray();

    private static (int[] Frames, bool Flip, int Ms) AnimInfo(Junimo j)
    {
        int d = j.Dir;
        switch (j.Anim)
        {
            case "walk":
            case "bounce":
                return (d switch { 0 => Frames(32, 39), 1 or 3 => Frames(16, 23), _ => Frames(0, 7) }, d == 3, j.Anim == "walk" ? 100 : 160);
            case "cheer":
                return (Frames(12, 15), false, 160);
            case "search":
                return (Frames(12, 15), false, 600);
            case "wave":
                return (Frames(28, 31), false, j.WaveMs);
            case "carry":
                return (Frames(44, 47), false, 240);
            case "hold":
                return (new[] { 44 }, false, 1000);
            default: // idle (240), excited (160), rest (300)
                int ms = j.Anim == "excited" ? 160 : j.Anim == "rest" ? 300 : 240;
                return (d switch { 0 => Frames(40, 43), 1 or 3 => Frames(24, 27), _ => Frames(8, 11) }, d == 3, ms);
        }
    }

    private static void SetAnim(Junimo j, string anim, int dir)
    {
        if (j.Anim == anim && j.Dir == dir)
            return;
        j.Anim = anim;
        j.Dir = dir;
        j.AnimClock = 0;
        if (anim == "wave")
            j.WaveMs = Game1.random.Next(200, 301);
    }

    private static Vector2 DirVector(int dir) => dir switch { 0 => new Vector2(0, -1), 1 => new Vector2(1, 0), 3 => new Vector2(-1, 0), _ => new Vector2(0, 1) };

    /*********
    ** Update
    *********/
    public static void Update(double elapsed)
    {
        GameLocation location = Game1.currentLocation;
        if (location?.Name != DumpsterCave.LocationName)
        {
            Scene.Clear();
            return;
        }
        if (Game1.CurrentEvent == null && Scene.Count > 0)
            Scene.Clear();
        if (Game1.activeClickableMenu != null || Game1.paused)
            return; // everyone holds still while you talk or a menu is open
        Now += elapsed;
        if (BuiltDay != Game1.Date.TotalDays)
            OnEntered();
        if (Game1.CurrentEvent != null)
        {
            foreach (Junimo j in Scene)
                Tick(j, elapsed, solid: false);
            return;
        }
        UpdatePush(elapsed);
        foreach (Junimo j in Wanderers)
            Tick(j, elapsed, solid: true);
    }

    private static void Tick(Junimo j, double dt, bool solid)
    {
        j.AnimClock += dt;
        if (solid && Now < WaveUntil)
        {
            SetAnim(j, "wave", 2);
            return;
        }
        if (j.Greeter)
        {
            Greet(j, dt);
            return;
        }
        for (int guard = 0; guard < 16 && j.Steps.Count > 0; guard++)
        {
            if (j.Index >= j.Steps.Count)
            {
                if (!j.Loop)
                    return; // a scene Junimo stays as its last step left it
                j.Index = 0;
            }
            Step step = j.Steps[j.Index];
            if (!j.Started)
            {
                j.Started = true;
                if (Begin(j, step))
                {
                    Next(j);
                    continue; // instant steps run on in the same tick
                }
            }
            if (Run(j, step, dt, solid))
                Next(j);
            return;
        }
    }

    private static void Next(Junimo j)
    {
        j.Index++;
        j.Started = false;
    }

    /// <summary>Start a step. Returns true if it is already done (instant steps).</summary>
    private static bool Begin(Junimo j, Step s)
    {
        switch (s.Op)
        {
            case "walk":
            case "sway":
                j.MoveDir = s.Op == "sway" ? (j.SwayRight ? 1 : 3) : (s.Dir < 0 ? j.Facing : s.Dir);
                if (s.Op == "sway")
                    j.SwayRight = !j.SwayRight;
                j.TilesLeft = s.Op == "sway" ? 0.5f : Math.Max(0f, s.Amount);
                if (j.Carry >= 0)
                    SetAnim(j, "carry", 2); // carrying strafes, facing you
                else
                {
                    j.Facing = j.MoveDir;
                    SetAnim(j, "walk", j.MoveDir);
                }
                return j.TilesLeft <= 0;
            case "face":
                if (s.Dir >= 0)
                    j.Facing = s.Dir;
                if (j.Carry < 0)
                    SetAnim(j, j.Anim is "walk" or "bounce" or "idle" or "excited" or "rest" ? j.Anim : "idle", j.Facing);
                return true;
            case "anim":
                if (s.Name != "carry")
                    j.Carry = -1;
                if (s.Dir >= 0)
                    j.Facing = s.Dir;
                SetAnim(j, s.Name, s.Name is "cheer" or "search" or "wave" or "carry" ? 2 : j.Facing);
                int cycles = Game1.random.Next(s.Min, s.Max + 1);
                (int[] frames, _, int ms) = AnimInfo(j);
                j.StepLeftMs = cycles >= 999 ? double.MaxValue : cycles * frames.Length * (double)ms;
                return j.StepLeftMs <= 0;
            case "carry":
                j.Carry = s.Min >= 0 ? s.Min % CarryItems : Game1.random.Next(CarryItems);
                SetAnim(j, "carry", 2);
                return true;
            case "drop":
                j.Carry = -1;
                SetAnim(j, "idle", j.Facing);
                return true;
            case "hold":
                j.Carry = Game1.random.Next(CarryItems);
                SetAnim(j, "hold", 2);
                j.StepLeftMs = s.Amount;
                return false;
            case "pause":
                j.StepLeftMs = s.Amount;
                return false;
            case "again":
                int back = Math.Max(1, (int)s.Amount);
                if (!j.AgainLeft.TryGetValue(j.Index, out int left))
                    left = Game1.random.Next(s.Min, s.Max + 1);
                if (left > 0)
                {
                    j.AgainLeft[j.Index] = left - 1;
                    j.Index = Math.Max(0, j.Index - back) - 1; // Next() moves on to the first repeated step
                }
                else
                    j.AgainLeft.Remove(j.Index);
                return true;
            default:
                return true;
        }
    }

    /// <summary>Carry on with a step. Returns true once it is done.</summary>
    private static bool Run(Junimo j, Step s, double dt, bool solid)
    {
        switch (s.Op)
        {
            case "walk":
            case "sway":
                float stride = Math.Min(j.TilesLeft, Data.Speed * (float)(dt / 1000.0));
                Vector2 next = j.Pos + DirVector(j.MoveDir) * stride;
                if (solid && BlockedByFarmer(next))
                {
                    j.Blocked = true; // waits for you to move
                    return false;
                }
                j.Blocked = false;
                j.Pos = next;
                j.TilesLeft -= stride;
                return j.TilesLeft <= 0.0001f;
            case "anim":
            case "hold":
            case "pause":
                j.StepLeftMs -= dt;
                return j.StepLeftMs <= 0;
            default:
                return true;
        }
    }

    /// <summary>Wave while you're far; once you're close, bounce and face you (along whichever axis you're further off), looking again every quarter second.</summary>
    private static void Greet(Junimo j, double dt)
    {
        Vector2 me = Game1.player.Position / 64f + new Vector2(0.5f, 0.5f);
        Vector2 d = me - (j.Pos + new Vector2(0.5f, 0.5f));
        if (d.Length() > Data.GreetRange)
        {
            SetAnim(j, "wave", 2);
            return;
        }
        j.FaceClock -= dt;
        if (j.FaceClock > 0 && j.Anim == "bounce")
            return;
        j.FaceClock = 250;
        int dir = Math.Abs(d.X) > Math.Abs(d.Y) ? (d.X > 0 ? 1 : 3) : (d.Y > 0 ? 2 : 0);
        j.Facing = dir;
        SetAnim(j, "bounce", dir);
    }

    /*********
    ** Being solid
    *********/
    private static Rectangle Box(Vector2 pos) => new((int)(pos.X * 64f) + 16, (int)(pos.Y * 64f) + 36, 32, 28);

    private static bool BlockedByFarmer(Vector2 next)
    {
        Rectangle box = Box(next);
        foreach (Farmer farmer in Game1.getOnlineFarmers())
        {
            if (farmer?.currentLocation?.Name == DumpsterCave.LocationName && farmer.GetBoundingBox().Intersects(box))
                return true;
        }
        return false;
    }

    /// <summary>Walk into a Junimo for a moment and you slip past, as with villagers.</summary>
    private static void UpdatePush(double dt)
    {
        Farmer me = Game1.player;
        if (Touching != null && me.isMoving())
            PushMs += dt;
        else
            PushMs = 0;
        if (Touching != null && PushMs >= Data.PushThroughMs)
            PassingThrough = Touching;
        Touching = null;
        if (PassingThrough != null)
        {
            Rectangle near = me.GetBoundingBox();
            near.Inflate(8, 8);
            if (!Box(PassingThrough.Pos).Intersects(near))
                PassingThrough = null;
        }
    }

    public static void IsCollidingPosition_Postfix(GameLocation __instance, Rectangle position, bool isFarmer, ref bool __result)
    {
        if (__result || !isFarmer || Wanderers.Count == 0 || Game1.CurrentEvent != null || __instance?.Name != DumpsterCave.LocationName)
            return;
        Rectangle current = Game1.player.GetBoundingBox();
        foreach (Junimo j in Wanderers)
        {
            if (j == PassingThrough)
                continue;
            Rectangle box = Box(j.Pos);
            if (box.Intersects(position) && !box.Intersects(current))
            {
                __result = true;
                Touching = j;
                return;
            }
        }
    }

    /*********
    ** Drawing
    *********/
    private static Texture2D JunimoSheet, HatSheet, GlassesSheet, CarrySheet;

    public static void Draw_Postfix(GameLocation __instance, SpriteBatch b)
    {
        if (__instance?.Name != DumpsterCave.LocationName)
            return;
        List<Junimo> list = Game1.CurrentEvent != null ? Scene : Wanderers;
        if (list.Count == 0)
            return;
        try
        {
            JunimoSheet ??= Game1.content.Load<Texture2D>("Characters\\Junimo");
            HatSheet ??= Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\JunimoHat");
            GlassesSheet ??= Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\JunimoGlasses");
            CarrySheet ??= Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\JunimoCarry");
            foreach (Junimo j in list)
                DrawOne(b, j);
        }
        catch (Exception ex)
        {
            Monitor?.Log($"Couldn't draw the cave Junimos: {ex.Message}", LogLevel.Trace);
        }
    }

    private static void DrawOne(SpriteBatch b, Junimo j)
    {
        bool blockedWalk = j.Blocked && j.Anim == "walk";
        Junimo shown = j;
        if (blockedWalk)
            shown = new Junimo { Anim = "idle", Dir = j.Dir, AnimClock = j.AnimClock };
        (int[] frames, bool flip, int ms) = AnimInfo(shown);
        int step = (int)(shown.AnimClock / Math.Max(1, ms)) % frames.Length;
        int frame = frames[step];
        Rectangle source = new((frame % 8) * 16, (frame / 8) * 16, 16, 16);
        Vector2 world = j.Pos * 64f;
        Vector2 local = Game1.GlobalToLocal(Game1.viewport, world);
        float depth = Math.Max(0f, (world.Y + 60f) / 10000f);
        SpriteEffects effects = flip ? SpriteEffects.FlipHorizontally : SpriteEffects.None;
        Rectangle shadow = Game1.shadowTexture.Bounds;
        b.Draw(Game1.shadowTexture, local + new Vector2(32f, 60f), shadow, Color.White * 0.6f, 0f, new Vector2(shadow.Center.X, shadow.Center.Y), 2.5f, SpriteEffects.None, Math.Max(0f, depth - 0.0001f));
        b.Draw(JunimoSheet, local, source, j.Tint, 0f, Vector2.Zero, 4f, effects, depth);
        Texture2D overlay = j.Overlay?.Equals("Hat", StringComparison.OrdinalIgnoreCase) == true ? HatSheet : GlassesSheet;
        if (overlay != null && frame < 48)
            b.Draw(overlay, local, source, Color.White, 0f, Vector2.Zero, 4f, effects, depth + 0.00001f);
        if (j.Carry >= 0 && CarrySheet != null)
        {
            int bob = j.Anim == "carry" && step % 2 == 1 ? 4 : 0;
            b.Draw(CarrySheet, local + new Vector2(4f, -40f + bob), new Rectangle(j.Carry * 16, 0, 16, 16), Color.White, 0f, Vector2.Zero, 3.5f, SpriteEffects.None, depth + 0.00002f);
        }
    }

    /*********
    ** Talking
    *********/
    private static int TipCount(string id)
    {
        int count = 0;
        while (ModEntry.I18n.Get($"{id}.tip{count + 1}").HasValue())
            count++;
        return count;
    }

    /// <summary>Talk to the Junimo at (or straddling) this tile. Returns true if there was one in reach.</summary>
    public static bool TryTalk(GameLocation location, Vector2 tile, Farmer who)
    {
        if (location?.Name != DumpsterCave.LocationName || Game1.CurrentEvent != null || Wanderers.Count == 0)
            return false;
        Vector2 at = tile + new Vector2(0.5f, 0.5f);
        Junimo j = Wanderers
            .Where(p => Math.Abs(p.Pos.X + 0.5f - at.X) <= 0.8f && Math.Abs(p.Pos.Y + 0.5f - at.Y) <= 0.8f)
            .OrderBy(p => Vector2.Distance(p.Pos + new Vector2(0.5f, 0.5f), at))
            .FirstOrDefault();
        if (j == null || Vector2.Distance(who.Position / 64f, j.Pos) > 2.5f)
            return false;

        // which tips this player has heard from this Junimo today
        string today = Game1.Date.TotalDays.ToString();
        bool first = true;
        HashSet<int> heard = new();
        if (who.modData.TryGetValue(TalkKey(j.Id), out string raw) && raw.StartsWith(today + "|"))
        {
            first = false;
            foreach (string part in raw.Substring(today.Length + 1).Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                if (int.TryParse(part, out int n))
                    heard.Add(n);
            }
        }
        List<string> lines = new();
        if (first)
            lines.Add(ModEntry.I18n.Get($"{j.Id}.intro{Game1.random.Next(1, 3)}"));
        List<int> left = Enumerable.Range(1, TipCount(j.Id)).Where(n => !heard.Contains(n)).ToList();
        if (left.Count == 0)
            lines.Add(ModEntry.I18n.Get($"{j.Id}.notipsleft"));
        else
        {
            int tip = Game1.random.ChooseFrom(left);
            heard.Add(tip);
            lines.Add(ModEntry.I18n.Get($"{j.Id}.tip{tip}"));
            if (left.Count == 1)
                lines.Add(ModEntry.I18n.Get($"{j.Id}.notipsleft"));
        }
        who.modData[TalkKey(j.Id)] = today + "|" + string.Join(",", heard);

        // it turns to you while it talks
        Vector2 d = who.Position / 64f - j.Pos;
        j.Facing = Math.Abs(d.X) > Math.Abs(d.Y) ? (d.X > 0 ? 1 : 3) : (d.Y > 0 ? 2 : 0);
        if (j.Carry < 0 && !j.Greeter)
            SetAnim(j, "excited", j.Facing);
        location.playSound("junimoMeep1");
        string name = j.Name ?? j.Id;
        Game1.activeClickableMenu = new DialogueBox(lines.Select(line => (string)ModEntry.I18n.Get("junimo.say", new { name, text = line })).ToList());
        Game1.dialogueUp = true;
        who.CanMove = false;
        return true;
    }

    /// <summary>Test command: forget which tips each Junimo told this player today.</summary>
    public static void ResetTalk(Farmer who)
    {
        foreach (JunimoData data in Data.Junimos ?? new())
            who.modData.Remove(TalkKey(data.Id));
    }

    public static string Describe()
    {
        int set = Data.Junimos?.Count > 0 && Data.Junimos[0].Sets?.Count > 0 ? TodaysSet() % Data.Junimos[0].Sets.Count + 1 : 0;
        return $"set {set} today; " + string.Join("; ", Wanderers.Select(j => $"{j.Name} at ({j.Pos.X:0.##},{j.Pos.Y:0.##}) step {j.Index + 1}/{j.Steps.Count} {j.Anim}{(j.Blocked ? " (blocked)" : "")}"));
    }

    /*********
    ** GI-072: the cave scene's Junimos (event command)
    *********/
    /// <summary>
    /// BinningRevampedJunimo spawn &lt;n&gt; &lt;x&gt; &lt;y&gt; &lt;#tint&gt; &lt;Hat|Glasses&gt; &lt;pitch step&gt; — pop in with a sparkle, a meep and a chime that rises with each step.
    /// BinningRevampedJunimo do &lt;n&gt; "step|step|..." — give it steps to follow (they don't loop).
    /// BinningRevampedJunimo clear — remove them.
    /// </summary>
    private static void RunCommand(string[] args)
    {
        List<string> a = args.ToList();
        if (a.Count > 0 && a[0].Equals(CommandName, StringComparison.OrdinalIgnoreCase))
            a.RemoveAt(0);
        string action = a.ElementAtOrDefault(0)?.ToLowerInvariant();
        string id = a.ElementAtOrDefault(1);
        switch (action)
        {
            case "spawn":
            {
                Scene.RemoveAll(p => p.Id == id);
                Vector2 pos = new(ParseFloat(a.ElementAtOrDefault(2), 10f), ParseFloat(a.ElementAtOrDefault(3), 8f));
                Junimo j = New(id, id, a.ElementAtOrDefault(4), a.ElementAtOrDefault(5), new[] { pos.X, pos.Y });
                j.Loop = false;
                SetAnim(j, "wave", 2);
                j.Steps = new List<Step> { Parse("anim wave 999") };
                Scene.Add(j);
                int pitch = int.TryParse(a.ElementAtOrDefault(6), out int n) ? n : 0;
                GameLocation location = Game1.currentLocation;
                Utility.addSmokePuff(location, pos * 64f + new Vector2(0f, -8f));
                Utility.addSprinklesToLocation(location, (int)pos.X, (int)pos.Y, 1, 1, 400, 40, Color.White);
                Game1.flashAlpha = 0.35f;
                location.playSound("junimoMeep1");
                Game1.playSound("discoverMineral", 1200 + pitch * 300);
                break;
            }
            case "do":
            {
                Junimo j = Scene.FirstOrDefault(p => p.Id == id);
                if (j == null)
                    break;
                string joined = string.Join(" ", a.Skip(2)).Trim('"');
                j.Steps = joined.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(p => Parse(p.Trim())).Where(p => p != null).ToList();
                j.Index = 0;
                j.Started = false;
                break;
            }
            case "clear":
                Scene.Clear();
                break;
        }
    }
}
