using System;

namespace BinningRevamped.Framework.Loot;

/// <summary>
/// GI-077: how an item flies out of a can. One arc from the can's opening to where the player stood, let go at 60% so the game's own
/// pull takes it from there. The ground path is a straight line and the height a fall at the gravity dropped items have (0.4 px a tick
/// squared), so beside the can it reads as a sideways arc, below it a small hop and a drop, above it a quick rise. Because the gravity
/// is the same, an item nobody can take finishes the same arc and lands at the player's feet. Free of game types so tools/LootTest can run it.
/// </summary>
public static class ItemArc
{
    public const float Gravity = 0.4f;
    public const float ReleaseShare = 0.6f;

    /// <param name="dx">Pixels from the can's opening to the landing spot, across.</param>
    /// <param name="dy">The same, down the screen.</param>
    /// <returns>Ticks for the whole arc, the tick it is let go, and the starting velocity.</returns>
    public static (int Frames, int Release, float VelocityX, float VelocityY) Plan(float dx, float dy)
    {
        float distance = MathF.Sqrt(dx * dx + dy * dy);
        int frames = 34 + (int)Math.Clamp((distance - 96f) / 32f, 0f, 6f); // a little longer when a picker reaches far
        return (frames, (int)MathF.Round(frames * ReleaseShare), dx / frames, (dy - Gravity * frames * (frames - 1) / 2f) / frames);
    }
}
