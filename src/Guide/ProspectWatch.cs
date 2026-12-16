using System;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy.Guide;

/* signals the guide when a prospecting pick gives a reading

   vanilla only tells the client through chat (the ore map gets it later, and only when the map is on), so this looks
   for the reading's own opening line in the player's language, the server writes it in that same language */
public class ProspectWatch : IDisposable
{
    public const string Prospected = "handy:prospected";
    // vanilla's lang keys for a density reading and the two node mode answers, "need more samples" doesn't count
    private static readonly string[] ReadingKeys = { "propick-reading-title", "Found the following ore nodes", "No ore node nearby" };
    // shorter bits of text than this could turn up in normal chat
    private const int MinMarkerLength = 8;

    private readonly ICoreClientAPI capi;
    private readonly Action<string> signal;
    private readonly string[] markers;

    public ProspectWatch(ICoreClientAPI capi, Action<string> signal)
    {
        this.capi = capi;
        this.signal = signal;
        markers = ReadingKeys.Select(Marker).Where(m => m.Length >= MinMarkerLength).ToArray();
        if (markers.Length > 0) capi.Event.ChatMessage += OnChat;
    }

    // the longest plain piece of the translated line, without its {0}s and links (unformatted, Lang.Get with no
    // arguments chokes on the {0} and logs an error)
    private static string Marker(string key)
    {
        string text = Lang.GetUnformatted(key);
        if (text == key && key.StartsWith("propick-")) return "";
        return Regex.Split(text, @"\{\d+\}|<[^>]*>").Select(p => p.Trim()).OrderByDescending(p => p.Length).FirstOrDefault() ?? "";
    }

    private void OnChat(int groupId, string message, EnumChatType chattype, string data)
    {
        if (message == null) return;
        foreach (var marker in markers)
        {
            if (message.Contains(marker))
            {
                signal(Prospected);
                return;
            }
        }
    }

    public void Dispose()
    {
        if (markers.Length > 0) capi.Event.ChatMessage -= OnChat;
    }
}
