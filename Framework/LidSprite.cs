using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-078: a can lid in flight. It steps through a list of lid frames spread evenly over the ticks it is expected to fly
/// (or loops the full flip at a steady rate), and can follow a rotation curve. Played on each machine, never broadcast.
/// </summary>
internal sealed class LidSprite : TemporaryAnimatedSprite
{
    private readonly int Style;
    private readonly Tier Handle;
    private readonly bool Snow;
    private readonly int[] Frames;
    private readonly int Ticks;
    private int Tick;

    /// <summary>When above zero, ignore <see cref="Frames"/> and turn through all 16 frames backwards, one every this many ticks (the legendary flip).</summary>
    public int LoopEvery;
    /// <summary>Hold the current frame (a legendary lid stops flipping once it lands).</summary>
    public bool Frozen;
    /// <summary>Rotation (radians) for a tick, or null to leave the rotation alone.</summary>
    public Func<int, float> RotationAt;
    /// <summary>When set, the lid sits on the can at this tile: each frame goes at its own height on the rim (frame 13 rides 2px higher).</summary>
    public Vector2? Seat;

    public LidSprite(string texture, int style, Tier handle, bool snow, IReadOnlyList<int> frames, int ticks, Vector2 position)
        : base(texture, CanArt.PartLid(style, handle, frames[0], snow), position, false, 0f, Color.White)
    {
        this.Style = style;
        this.Handle = handle;
        this.Snow = snow;
        this.Frames = new int[frames.Count];
        for (int i = 0; i < frames.Count; i++)
            this.Frames[i] = frames[i];
        this.Ticks = Math.Max(1, ticks);
        this.scale = 4f;
        this.CurrentFrame = this.Frames[0];
    }

    public int CurrentFrame { get; private set; }

    public void SetFrame(int frame)
    {
        this.CurrentFrame = frame;
        this.sourceRect = CanArt.PartLid(this.Style, this.Handle, frame, this.Snow);
        if (this.Seat.HasValue)
            this.Position = CanArt.SeatPosition(this.Seat.Value, frame);
    }

    public override bool update(GameTime time)
    {
        bool done = base.update(time);
        if (!this.Frozen)
        {
            this.Tick++;
            if (this.LoopEvery > 0)
                this.SetFrame(Down(this.Frames[0], this.Tick / this.LoopEvery));
            else
                this.SetFrame(this.Frames[Math.Min(this.Frames.Length - 1, this.Tick * this.Frames.Length / this.Ticks)]);
        }
        if (this.RotationAt != null)
            this.rotation = this.RotationAt(this.Tick);
        return done;
    }

    /*********
    ** Frame paths (1-16 is a loop: counting down tips the lid backwards, 1 leads to 16, 16 back to 15)
    *********/
    /// <summary>The frame <paramref name="steps"/> steps backwards from <paramref name="frame"/>.</summary>
    public static int Down(int frame, int steps) => ((frame - 1 - steps) % CanArt.FrameCount + CanArt.FrameCount) % CanArt.FrameCount + 1;

    /// <summary>Frames from <paramref name="from"/> to <paramref name="to"/> going down (backwards) or up, both ends included.</summary>
    public static List<int> Path(int from, int to, bool down)
    {
        List<int> frames = new() { from };
        int frame = from;
        for (int guard = 0; frame != to && guard < CanArt.FrameCount; guard++)
        {
            frame = Down(frame, down ? 1 : -1);
            frames.Add(frame);
        }
        return frames;
    }

    /// <summary>The shortest way from one frame to another.</summary>
    public static List<int> Nearest(int from, int to)
    {
        int downSteps = ((from - to) % CanArt.FrameCount + CanArt.FrameCount) % CanArt.FrameCount;
        return Path(from, to, down: downSteps <= CanArt.FrameCount / 2);
    }

    /// <summary>Join paths, dropping the frame where one ends and the next starts.</summary>
    public static List<int> Join(params List<int>[] paths)
    {
        List<int> frames = new();
        foreach (List<int> path in paths)
        {
            foreach (int frame in path)
            {
                if (frames.Count == 0 || frames[^1] != frame)
                    frames.Add(frame);
            }
        }
        return frames;
    }

    public static List<int> Repeat(int frame, int count)
    {
        List<int> frames = new();
        for (int i = 0; i < count; i++)
            frames.Add(frame);
        return frames;
    }
}
