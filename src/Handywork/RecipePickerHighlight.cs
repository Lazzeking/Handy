using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Handy.DrifterUI;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Handy.Handywork;

/* marks the step's recipe in the game's recipe picker, so nobody has to guess which blob is the knife blade. the picker
   keeps its items private so i reach them by reflection, if an update renames the field the highlight just doesn't show
   */
public class RecipePickerHighlight : IDisposable
{
    private static readonly FieldInfo? SkillItemsField = Vanilla.RecipeSelectorItems;

    private readonly ICoreClientAPI capi;
    // output codes to mark (wildcards allowed), asked each time the picker draws
    private readonly Func<AssetLocation[]> targets;
    private readonly long tickListener;
    private readonly HashSet<GuiDialog> hooked = new();

    public RecipePickerHighlight(ICoreClientAPI capi, Func<AssetLocation[]> targets)
    {
        this.capi = capi;
        this.targets = targets;
        tickListener = capi.Event.RegisterGameTickListener(_ => HookOpenPickers(), 100);
    }

    // runs ten times a second all session, so it bails at the first sign there's nothing to do and builds no lists
    // (usually the step picks nothing or no picker is open)
    private void HookOpenPickers()
    {
        if (SkillItemsField == null || targets().Length == 0) return;
        var opened = capi.Gui.OpenedGuis;
        if (hooked.Count > 0) hooked.RemoveWhere(d => !opened.Contains(d));
        for (int i = 0; i < opened.Count; i++)
        {
            if (opened[i] is not GuiDialogBlockEntityRecipeSelector dialog) continue;
            if (SkillItemsField.GetValue(dialog) is not List<SkillItem> items) continue;
            if (!hooked.Add(dialog)) continue;
            var grid = dialog.SingleComposer?.GetSkillItemGrid(Vanilla.RecipeSelectorGridKey);
            // show the target's name and description under the grid right away, as if it were already hovered
            int target = Target(items);
            if (grid != null && target >= 0) grid.OnSlotOver?.Invoke(target);
            foreach (var item in items)
            {
                var draw = item.RenderHandler;
                var self = item;
                item.RenderHandler = (code, dt, x, y) =>
                {
                    // only one match, since several recipes can make the same item (one pot or four at once)
                    int best = Target(items);
                    if (best >= 0 && items[best] == self) DrawGlow(x, y);
                    draw?.Invoke(code, dt, x, y);
                };
            }
        }
    }

    // the target recipe that makes the fewest (the plain pot, not four at once), entries don't say how many they make
    // but the picker lists recipes in the game's own order, so the k-th entry for an item is the k-th recipe for it
    private int Target(List<SkillItem> items)
    {
        int best = -1, bestCount = int.MaxValue;
        var seen = new Dictionary<AssetLocation, int>();
        for (int i = 0; i < items.Count; i++)
        {
            var code = items[i].Code;
            if (code == null) continue;
            seen.TryGetValue(code, out int occurrence);
            seen[code] = occurrence + 1;
            if (!IsTarget(code)) continue;
            int count = MakesHowMany(code, occurrence);
            if (count < bestCount) { best = i; bestCount = count; }
        }
        return best;
    }

    private readonly Dictionary<AssetLocation, int[]> stackSizes = new();

    private int MakesHowMany(AssetLocation code, int occurrence)
    {
        if (!stackSizes.TryGetValue(code, out var sizes))
        {
            IEnumerable<LayeredVoxelRecipe> recipes = capi.GetKnappingRecipes();
            recipes = recipes.Concat(capi.GetClayformingRecipes());
            stackSizes[code] = sizes = recipes.Where(r => r.Output?.Code != null && r.Output.Code.Equals(code)).Select(r => r.Output.StackSize).ToArray();
        }
        return occurrence < sizes.Length ? sizes[occurrence] : 1;
    }

    private bool IsTarget(AssetLocation? code)
    {
        if (code == null) return false;
        var wanted = targets();
        return wanted.Length > 0 && wanted.Any(t => WildcardUtil.Match(t, code));
    }

    private void DrawGlow(double x, double y) => SlotGlow.Draw(capi, x - 1, y - 1, GuiElement.scaled(GuiElementPassiveItemSlot.unscaledSlotSize));

    public void Dispose()
    {
        capi.Event.UnregisterGameTickListener(tickListener);
        hooked.Clear();
    }
}
