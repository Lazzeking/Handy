using System.Collections.Generic;
using Vintagestory.API.Common;

namespace Handy.Guide;

/* kinds of tool (axe, pickaxe, knife) the player has where every one is nearly worn out. a kind stays on the list
   when the last one breaks, so the step about carrying a spare only ticks once there's a good one again */
public class ToolWear
{
    // nearly worn out below this share left, a spare has to be over the other
    private const float Worn = 0.15f;
    private const float Fresh = 0.5f;

    private readonly HashSet<EnumTool> worn = new();

    public int Count => worn.Count;

    public void Update(List<ItemStack> stacks)
    {
        var best = new Dictionary<EnumTool, float>();
        foreach (var stack in stacks)
        {
            var collectible = stack.Collectible;
            if (collectible?.Tool is not EnumTool tool) continue;
            int max = collectible.GetMaxDurability(stack);
            if (max <= 1) continue;
            float left = collectible.GetRemainingDurability(stack) / (float)max;
            best[tool] = best.TryGetValue(tool, out float seen) ? System.Math.Max(seen, left) : left;
        }
        foreach (var (tool, left) in best)
        {
            if (left < Worn) worn.Add(tool);
            else if (left > Fresh) worn.Remove(tool);
        }
    }
}
