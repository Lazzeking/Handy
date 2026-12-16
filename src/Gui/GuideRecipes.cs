using System.Collections.Generic;
using System.Linq;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace Handy.Gui;

// grid recipes for a step, the same ones the handbook lists under "Created by"
public class GuideRecipes
{
    private readonly ICoreClientAPI capi;
    private readonly Dictionary<string, GridRecipe[][]> cache = new();

    public GuideRecipes(ICoreClientAPI capi)
    {
        this.capi = capi;
    }

    // null means show every match for an ingredient
    public ItemStack[]? Preferred(ObjectiveDef objective)
    {
        if (objective.RecipeUse == null || objective.RecipeUse.Length == 0) return null;
        var stacks = objective.RecipeUse.Select(code => ItemIcon.StackFor(capi, code)).OfType<ItemStack>().ToArray();
        return stacks.Length == 0 ? null : stacks;
    }

    public GridRecipe[] For(ObjectiveDef objective) => Groups(objective).SelectMany(g => g).ToArray();

    // one group per recipe code in order, so each item gets its own grid (the hay block, then the bed made from it),
    // and no recipe shows twice
    public GridRecipe[][] Groups(ObjectiveDef objective)
    {
        if (cache.TryGetValue(objective.Id, out var cached)) return cached;

        string[] codes = objective.Recipe ?? (objective.Icon != null && !string.IsNullOrEmpty(objective.Icon.Code) ? new[] { objective.Icon.Code } : new string[0]);
        var candidates = capi.World.GridRecipes.Where(r => r.Enabled && r.ShowInCreatedBy).ToList();
        var seen = new HashSet<GridRecipe>();
        var groups = new List<GridRecipe[]>();
        foreach (var code in codes)
        {
            var pattern = new AssetLocation(code);
            var group = candidates
                .Where(r => r.Output?.ResolvedItemStack?.Collectible?.Code is { } output && WildcardUtil.Match(pattern, output))
                .Where(seen.Add)
                .ToArray();
            if (group.Length > 0) groups.Add(group);
        }

        var result = groups.ToArray();
        cache[objective.Id] = result;
        return result;
    }
}
