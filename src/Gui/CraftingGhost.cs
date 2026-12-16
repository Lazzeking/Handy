using System.Collections.Generic;
using Handy.DrifterUI;
using Handy.Guide;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace Handy.Gui;

// on a gridGhost stage the crafting grid shows the step's recipe faded in, the grid part lives in DrifterUI
public static class CraftingGhost
{
    public static CraftingGridGhost Create(ICoreClientAPI capi, GuideTracker tracker, HandyConfig config)
    {
        var recipes = new GuideRecipes(capi);
        return new CraftingGridGhost(capi,
            // panel hidden means they're not following the guide right now
            () => config.TrackerEnabled,
            () =>
            {
                using var timing = Perf.Time("crafting ghost plan");
                var objective = tracker.NowObjective();
                var stages = objective?.Stages;
                if (objective == null || stages == null || stages.Length == 0
                    || !stages[System.Math.Clamp(tracker.Stage(objective), 0, stages.Length - 1)].GridGhost) return null;
                return (objective, (IEnumerable<GridRecipe>)recipes.For(objective));
            });
    }
}
