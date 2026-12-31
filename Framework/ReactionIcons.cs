using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewModdingAPI;
using StardewModdingAPI.Utilities;
using StardewModdingAPI.Events;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>
/// GI-069: the mod's own "!" and "?" over a character's head instead of the game's emotes. "!" when someone discovers the player,
/// "?" while someone investigates without having seen them; low, medium or high intensity (the investigator's speed, or the
/// ransacked container's severity). Shown to every player on that map.
/// </summary>
internal static class ReactionIcons
{
    public enum Kind { Exclaim = 0, Question = 1 }

    public sealed class Message
    {
        public string Location { get; set; }
        public string Npc { get; set; }
        public int Kind { get; set; }
        public int Intensity { get; set; }
    }

    private sealed class Shown
    {
        public NPC Npc;
        public Kind Kind;
        public int Intensity;
        public double Start;
    }

    /// <summary>GI-074 / D-058: an icon over a critter (not an NPC), only on this player's screen.</summary>
    private sealed class ShownCritter
    {
        public StardewValley.BellsAndWhistles.Critter Critter;
        public GameLocation Location;
        public Kind Kind;
        public int Intensity;
        public double Start;
    }

    private const double Duration = 1600;
    private static readonly PerScreen<List<Shown>> ActiveScreens = new(() => new());
    private static List<Shown> Active => ActiveScreens.Value;
    private static readonly PerScreen<List<ShownCritter>> CrittersScreens = new(() => new());
    private static List<ShownCritter> Critters => CrittersScreens.Value;
    private static Texture2D Sheet;
    private static double Now => Game1.currentGameTime?.TotalGameTime.TotalMilliseconds ?? 0;

    /// <summary>Show an icon over a character here and on every other player's game.</summary>
    public static void Show(NPC npc, Kind kind, int intensity, bool broadcast = true)
    {
        if (npc == null)
            return;
        ShowLocal(npc, kind, intensity);
        if (broadcast && Context.IsMultiplayer && npc.currentLocation != null)
            ModEntry.Bins.Send("Icon", new Message { Location = npc.currentLocation.NameOrUniqueName, Npc = npc.Name, Kind = (int)kind, Intensity = intensity });
    }

    private static void ShowLocal(NPC npc, Kind kind, int intensity)
    {
        Active.RemoveAll(p => p.Npc == npc);
        Active.Add(new Shown { Npc = npc, Kind = kind, Intensity = Math.Clamp(intensity, 0, 2), Start = Now });
        if (npc.currentLocation == Game1.currentLocation && kind == Kind.Exclaim && intensity >= 2)
            Game1.playSound("dwop");
    }

    /// <summary>GI-074: a base-size "!" or "?" over a critter.</summary>
    public static void ShowCritter(StardewValley.BellsAndWhistles.Critter critter, Kind kind, int intensity)
    {
        if (critter == null)
            return;
        Critters.RemoveAll(p => p.Critter == critter);
        Critters.Add(new ShownCritter { Critter = critter, Location = Game1.currentLocation, Kind = kind, Intensity = Math.Clamp(intensity, 0, 2), Start = Now });
    }

    /// <summary>D-062: one of the game's own emotes, on every player's screen (the game only shows it on the machine that asks).</summary>
    public static void Emote(NPC npc, int emote)
    {
        npc.doEmote(emote);
        if (Context.IsMultiplayer && npc.currentLocation != null)
            ModEntry.Bins.Send("Emote", new Message { Location = npc.currentLocation.NameOrUniqueName, Npc = npc.Name, Kind = emote });
    }

    public static void OnMessage(ModMessageReceivedEventArgs e)
    {
        if (e.FromModID != ModEntry.ModId || e.Type is not ("Icon" or "Emote"))
            return;
        Message message = e.ReadAs<Message>();
        if (Game1.currentLocation?.NameOrUniqueName != message?.Location)
            return;
        NPC npc = Game1.currentLocation.characters.FirstOrDefault(p => p.Name == message.Npc);
        if (npc != null && e.Type == "Emote")
            npc.doEmote(message.Kind);
        else if (npc != null)
            ShowLocal(npc, (Kind)message.Kind, message.Intensity);
    }

    /// <summary>Investigator speed (GI-053 temperament) to an intensity: slow 0, normal 1, quick 2.</summary>
    public static int FromSpeed(int speed) => speed >= 2 ? 2 : speed <= -1 ? 0 : 1;

    public static void Clear()
    {
        Active.Clear();
        Critters.Clear();
    }

    public static void Draw(SpriteBatch b)
    {
        if (Active.Count == 0 && Critters.Count == 0)
            return;
        double now = Now;
        Active.RemoveAll(p => now - p.Start > Duration || p.Npc?.currentLocation != Game1.currentLocation);
        Critters.RemoveAll(p => now - p.Start > Duration || p.Location != Game1.currentLocation || p.Location?.critters?.Contains(p.Critter) != true);
        if (Active.Count == 0 && Critters.Count == 0)
            return;
        try { Sheet ??= Game1.content.Load<Texture2D>($"Mods\\{ModEntry.ModId}\\ReactionIcons"); }
        catch { return; }
        foreach (ShownCritter shown in Critters)
        {
            double t = (now - shown.Start) / Duration;
            float pop = t < 0.12 ? (float)(t / 0.12) : 1f;
            float bounce = (float)Math.Max(0, Math.Sin(Math.Min(1, t / 0.3) * Math.PI)) * 6f;
            float alpha = t > 0.85 ? (float)((1 - t) / 0.15) : 1f;
            // critters draw a 32x32 frame at 4x from 64px left and 128px up of their position; most of them fill the lower half
            Vector2 at = Game1.GlobalToLocal(Game1.viewport, shown.Critter.position + new Vector2(0f, -88f + shown.Critter.yJumpOffset + shown.Critter.yOffset - bounce));
            Rectangle source = new((int)shown.Kind * 16, shown.Intensity * 16, 16, 16);
            b.Draw(Sheet, at, source, Color.White * alpha, 0f, new Vector2(8f, 8f), 4f * (0.6f + 0.4f * pop), SpriteEffects.None, 1f); // base 16x16 size
        }
        foreach (Shown shown in Active)
        {
            NPC npc = shown.Npc;
            double t = (now - shown.Start) / Duration;
            // a quick pop in, a small bounce, a fade at the end
            float pop = t < 0.12 ? (float)(t / 0.12) : 1f;
            float bounce = (float)Math.Max(0, Math.Sin(Math.Min(1, t / 0.3) * Math.PI)) * 8f;
            float alpha = t > 0.85 ? (float)((1 - t) / 0.15) : 1f;
            Point offset = npc.GetData()?.EmoteOffset ?? Point.Zero;
            Vector2 local = npc.getLocalPosition(Game1.viewport);
            Vector2 at = new(local.X + offset.X + npc.Sprite.SourceRect.Width * 4 / 2f, local.Y + offset.Y - npc.Sprite.SpriteHeight * 4 - bounce);
            Rectangle source = new((int)shown.Kind * 16, shown.Intensity * 16, 16, 16);
            b.Draw(Sheet, at, source, Color.White * alpha, 0f, new Vector2(8f, 8f), 4f * (0.6f + 0.4f * pop), SpriteEffects.None, 1f);
        }
    }
}
