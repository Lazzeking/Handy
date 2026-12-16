#if TEST_COMMANDS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Handy.GiveByName;

/* .giveitem cattails 10 looks the name up in your language (whatever the tooltip says) and sends the real /giveitem or
   /giveblock with the code, codes work too. debug builds only for now, and it uses nothing else from Handy so it can
   become its own mod someday (sure) */
public class GiveByNameSystem : ModSystem
{
    private const int MaxListed = 8;

    private ICoreClientAPI? capi;
    // built on first use, costs nothing until then
    private List<Entry>? index;

    private sealed record Entry(CollectibleObject Obj, string Name, string Key, string Singular, bool InCreative);

    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

    public override void StartClientSide(ICoreClientAPI api)
    {
        capi = api;
        api.ChatCommands.Create("giveitem")
            .WithAlias("give")
            .WithDescription("Gives you an item or block by its name in your language, e.g. .giveitem cattails 10")
            .WithArgs(api.ChatCommands.Parsers.All("name [quantity]"))
            .HandleWith(args => Give(args[0] as string ?? ""));
    }

    public override void Dispose()
    {
        index = null;
        capi = null;
    }

    private TextCommandResult Give(string input)
    {
        if (capi == null) return TextCommandResult.Error("Not in a world");
        var words = input.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        int quantity = 1;
        if (words.Count > 1 && int.TryParse(words[^1], out int n) && n > 0)
        {
            quantity = n;
            words.RemoveAt(words.Count - 1);
        }
        string query = string.Join(' ', words);
        if (query.Length == 0) return TextCommandResult.Error("Which item? e.g. .giveitem cattails 10");

        if (query.All(c => !char.IsWhiteSpace(c)))
        {
            var loc = new AssetLocation(query.ToLowerInvariant());
            CollectibleObject? byCode = capi.World.GetItem(loc) ?? (CollectibleObject?)capi.World.GetBlock(loc);
            if (byCode != null) return Send(byCode, NameOf(byCode) ?? query, quantity);
        }

        string key = Normalize(query), singular = Singular(key);
        var entries = Index();
        // same name first (cattails = cattail = Cattails), then names or codes containing the words
        var exact = Ranked(entries.Where(e => e.Key == key || e.Singular == singular));
        if (exact.Count > 0) return Send(exact[0].Obj, exact[0].Name, quantity, Others(exact));

        var partial = Ranked(entries.Where(e => e.Key.Contains(key) || e.Singular.Contains(singular)
            || e.Obj.Code.Path.Replace('-', ' ').Contains(key)));
        if (partial.Count == 1) return Send(partial[0].Obj, partial[0].Name, quantity);
        if (partial.Count == 0) return TextCommandResult.Error($"Nothing called \"{query}\"");

        var list = new StringBuilder($"{partial.Count} things match \"{query}\", say which:");
        foreach (var e in DistinctNames(partial).Take(MaxListed)) list.Append("\n  ").Append(e.Name).Append(" (").Append(e.Obj.Code.ToShortString()).Append(')');
        if (partial.Count > MaxListed) list.Append("\n  ...");
        return TextCommandResult.Success(list.ToString());
    }

    private TextCommandResult Send(CollectibleObject obj, string name, int quantity, string others = "")
    {
        string command = obj is Block ? "/giveblock " : "/giveitem ";
        capi!.SendChatMessage(command + obj.Code.ToShortString() + " " + quantity);
        return TextCommandResult.Success($"Giving {quantity} {name} ({obj.Code.ToShortString()}){others}");
    }

    // items before blocks (cattails the item, not the plant), creative inventory stuff first, then shortest code
    // (usually the plain variant)
    private static List<Entry> Ranked(IEnumerable<Entry> found) => found
        .OrderBy(e => e.Obj is Block ? 1 : 0)
        .ThenBy(e => e.InCreative ? 0 : 1)
        .ThenBy(e => e.Obj.Code.Path.Length)
        .ToList();

    private static IEnumerable<Entry> DistinctNames(List<Entry> ranked) => ranked.GroupBy(e => e.Name).Select(g => g.First());

    private static string Others(List<Entry> ranked)
    {
        var codes = ranked.Skip(1).Select(e => e.Obj.Code.ToShortString()).Take(3).ToList();
        return codes.Count == 0 ? "" : ", also called that: " + string.Join(", ", codes) + (ranked.Count > 4 ? ", ..." : "");
    }

    private List<Entry> Index()
    {
        if (index != null) return index;
        index = new List<Entry>();
        foreach (var obj in capi!.World.Collectibles)
        {
            if (obj?.Code == null || obj.IsMissing) continue;
            string? name = NameOf(obj);
            if (string.IsNullOrWhiteSpace(name)) continue;
            string key = Normalize(name);
            bool inCreative = obj.CreativeInventoryTabs?.Length > 0 || obj.CreativeInventoryStacks?.Length > 0;
            index.Add(new Entry(obj, name, key, Singular(key), inCreative));
        }
        return index;
    }

    private static string? NameOf(CollectibleObject obj)
    {
        try { return obj.GetHeldItemName(new ItemStack(obj)); }
        catch { return null; }
    }

    // "Cattail tops!" becomes "cattail tops"
    private static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        bool space = false;
        foreach (char c in s.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(c)) { if (space && sb.Length > 0) sb.Append(' '); sb.Append(c); space = false; }
            else space = true;
        }
        return sb.ToString();
    }

    // drops a plural s from each word, rough on purpose since both sides get the same treatment so it only has to be
    // consistent
    private static string Singular(string key) => string.Join(' ', key.Split(' ').Select(w => w.Length > 3 && w.EndsWith('s') ? w[..^1] : w));
}
#endif
