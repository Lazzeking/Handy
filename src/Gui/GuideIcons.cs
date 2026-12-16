using System.Collections.Generic;
using System.Linq;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy.Gui;

public static class GuideIcons
{
    // null when the code doesn't exist, like an item from a mod that isn't installed
    public static ItemStack? Stack(ICoreClientAPI capi, IconDef? icon)
    {
        if (icon == null || string.IsNullOrEmpty(icon.Code)) return null;
        var location = new AssetLocation(icon.Code);
        CollectibleObject? collectible = icon.Type == "block" ? capi.World.GetBlock(location) : capi.World.GetItem(location);
        return collectible == null ? null : new ItemStack(collectible);
    }

    // the step's icon first, then its examples, for icons that cycle
    public static ItemStack[] Stacks(ICoreClientAPI capi, ObjectiveDef objective)
    {
        var stacks = new List<ItemStack>();
        var icon = Stack(capi, objective.Icon);
        if (icon != null) stacks.Add(icon);
        foreach (var example in Examples(capi, objective))
        {
            if (!stacks.Any(s => s.Collectible.Code.Equals(example.Collectible.Code))) stacks.Add(example);
        }
        return stacks.ToArray();
    }

    public static List<ItemStack> Examples(ICoreClientAPI capi, ObjectiveDef objective)
    {
        return (objective.Examples ?? System.Array.Empty<string>()).Select(code => ItemIcon.StackFor(capi, code)).OfType<ItemStack>().ToList();
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<ConditionDef, ItemStack[]> needStacks = new();

    // wildcards and attributes scan every collectible, so the result is found once and remembered per need
    public static ItemStack[] NeedStacks(ICoreClientAPI capi, ConditionDef need)
    {
        return needStacks.GetValue(need, n =>
        {
            bool exact = n.Attribute == null && n.MatchLocs.Length > 0 && n.MatchLocs.All(l => !l.Path.Contains('*'));
            if (exact) return n.MatchLocs.Select(l => ItemIcon.StackFor(capi, l.ToString())).OfType<ItemStack>().ToArray();
            return capi.World.Collectibles
                .Where(c => c?.Code != null && (n.MatchLocs.Length == 0 || Matching.CodeMatches(n.MatchLocs, c.Code)))
                .Where(c => n.Attribute == null || c.Attributes?[n.Attribute].AsBool() == true)
                .Select(c => new ItemStack(c))
                .ToArray();
        });
    }

    public static string NeedName(ICoreClientAPI capi, ConditionDef need)
    {
        if (need.Name != null) return Lang.Get(need.Name);
        var first = NeedStacks(capi, need).FirstOrDefault();
        return first?.GetName() ?? string.Join(", ", need.Match ?? System.Array.Empty<string>());
    }

    /* keyed by the need's name, else its first item ("handy:need-stick"), so one line serves every step needing the
       same thing, the panel gets the short -hint and the guide page the full -about (falling back to -hint) */
    public static string? NeedHint(ConditionDef need, string domain, bool full = false)
    {
        string key = need.Name ?? domain + ":need-" + (need.MatchLocs.FirstOrDefault()?.Path ?? "");
        if (full && Lang.HasTranslation(key + "-about")) return Lang.Get(key + "-about");
        return Lang.HasTranslation(key + "-hint") ? Lang.Get(key + "-hint") : null;
    }

    // "Stick", or "Knappable stone 1/2", and a same-kind need counts each kind on its own ("Cattails 3/10 or Papyrus
    // 2/10")
    public static string NeedLabel(ICoreClientAPI capi, ConditionDef need, int have, System.Func<CollectibleObject, int>? countKind = null)
    {
        var kinds = NeedStacks(capi, need);
        if (need.SameKind && countKind != null && kinds.Length > 1)
        {
            // with loads of kinds (every rock's cobblestone) only list the ones the player has started on
            var shown = kinds.Select(k => (name: k.GetName(), count: countKind(k.Collectible))).ToList();
            if (shown.Count > 3) shown = shown.Where(k => k.count > 0).OrderByDescending(k => k.count).Take(2).ToList();
            if (shown.Count > 0)
                return string.Join(" " + Lang.Get("handy:need-or") + " ", shown.Select(k => Counted(k.name, k.count, need.Quantity)));
        }
        return Counted(NeedName(capi, need), have, need.Quantity);
    }

    private static string Counted(string name, int have, int need) =>
        need > 1 ? name + " " + Lang.Get("handy:need-count", System.Math.Min(have, need), need) : name;
}
