using System.Linq;
using StardewValley;

namespace BinningRevamped.Framework;

/// <summary>Corner messages that replace their older copy instead of queueing behind it (BR-072, BR-077).</summary>
public static class Hud
{
    /// <summary>Show a message now. Any message with the same group (or the same text) still showing is removed first, so the newest one starts fresh.</summary>
    public static void Fresh(HUDMessage message, string group = null)
    {
        Game1.hudMessages.RemoveAll(p => p.message == message.message || (group != null && p.type == group));
        if (group != null)
            message.type = group;
        Game1.addHUDMessage(message);
    }
}
