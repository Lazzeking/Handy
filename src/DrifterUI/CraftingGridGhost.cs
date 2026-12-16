using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy.DrifterUI;

/* fades a recipe into the empty slots of the player's crafting grid, made of their own items, picking the recipe their
   stuff fills best (a flint blade gets the flint knife, not the bone one) and laying it around whatever's already in
   the grid, low and centred when it's empty

   only recipes they can make right now show up, and once they've made one the ghosts stay away until the task
   changes, drawn through SlotGhost */
public class CraftingGridGhost
{
    private const int GridSize = 3;
    // grid or mouse changes replan right away, this only catches items moving elsewhere in the inventory, and only
    // while a grid is drawn
    private const long ReplanMs = 250;

    private static readonly string[] HeldInventories =
    {
        GlobalConstants.hotBarInvClassName,
        GlobalConstants.backpackInvClassName,
        GlobalConstants.mousecursorInvClassName,
        GlobalConstants.craftingInvClassName,
    };

    private readonly ICoreClientAPI capi;
    private readonly Func<bool> shown;
    private readonly Func<(object task, IEnumerable<GridRecipe> recipes)?> wanted;
    private readonly ItemStack?[] plan = new ItemStack?[GridSize * GridSize];
    private IInventory? grid;
    private long plannedAt = -ReplanMs;
    private int plannedFor;
    // holding more of the output than the lowest seen for this task means they just made one (already owning a spare
    // knife doesn't count)
    private object? countingFor;
    private int fewestMade;

    /* shown is asked every frame so keep it cheap, wanted only when replanning: the recipes to show and a task they
       belong to (anything that stays the same while it's the same job), null for none */
    public CraftingGridGhost(ICoreClientAPI capi, Func<bool> shown, Func<(object task, IEnumerable<GridRecipe> recipes)?> wanted)
    {
        this.capi = capi;
        this.shown = shown;
        this.wanted = wanted;
    }

    // hand this to SlotGhost.For
    public ItemStack? For(ItemSlot slot)
    {
        // every empty slot on screen asks this every frame, so bail fast on anything that isn't the crafting grid
        if (slot.Inventory?.ClassName != GlobalConstants.craftingInvClassName) return null;
        if (!shown()) return null;
        Replan();
        if (grid == null || slot.Inventory != grid) return null;
        int id = grid.GetSlotId(slot);
        return id >= 0 && id < plan.Length ? plan[id] : null;
    }

    private void Replan()
    {
        long now = capi.ElapsedMilliseconds;
        int contents = GridContents();
        if (now - plannedAt < ReplanMs && contents == plannedFor) return;
        plannedAt = now;
        plannedFor = contents;

        Array.Clear(plan);
        grid = capi.World.Player?.InventoryManager?.GetOwnInventory(GlobalConstants.craftingInvClassName);
        // 3x3 inputs, then the output slot
        if (grid == null || grid.Count < GridSize * GridSize) return;

        var want = wanted();
        if (want == null)
        {
            countingFor = null;
            return;
        }
        var (task, candidates) = want.Value;

        var held = HeldStacks();
        GridRecipe? best = null;
        ItemStack?[]? bestStacks = null;
        int bestFilled = -1;
        foreach (var recipe in candidates)
        {
            var ingredients = recipe.ResolvedIngredients;
            if (ingredients == null || recipe.Width > GridSize || recipe.Height > GridSize) continue;
            var stacks = new ItemStack?[ingredients.Length];
            int filled = 0, total = 0;
            for (int i = 0; i < ingredients.Length; i++)
            {
                var ingredient = ingredients[i];
                if (ingredient == null) continue;
                total++;
                stacks[i] = held.Find(stack => ingredient.SatisfiesAsIngredient(stack, false));
                if (stacks[i] != null) filled++;
            }
            // only recipes they can make right now, else right after crafting (blade used up, step not ticked yet) it'd
            // show items they don't have
            if (filled == total && filled > bestFilled && Enough(ingredients, stacks, held))
            {
                best = recipe;
                bestStacks = stacks;
                bestFilled = filled;
            }
        }
        if (best == null) return;
        // just made one and whoever asked may only notice a bit later, so don't flash the ghosts back up meanwhile
        var made = best.Output?.ResolvedItemStack?.Collectible;
        int madeCount = 0;
        foreach (var stack in held) if (stack.Collectible == made) madeCount += stack.StackSize;
        if (!Equals(countingFor, task))
        {
            countingFor = task;
            fewestMade = madeCount;
        }
        fewestMade = Math.Min(fewestMade, madeCount);
        if (madeCount > fewestMade) return;
        Place(best, bestStacks!);
    }

    // full quantities counted across all their stacks (10 reed tops for a basket, not just some)
    private static bool Enough(CraftingRecipeIngredient?[] ingredients, ItemStack?[] stacks, List<ItemStack> held)
    {
        for (int i = 0; i < ingredients.Length; i++)
        {
            var kind = stacks[i]?.Collectible;
            if (kind == null) continue;
            int need = 0, have = 0;
            for (int j = 0; j < ingredients.Length; j++)
            {
                // tools stay in the grid, so they count once however many slots name them
                if (stacks[j]?.Collectible == kind) need += ingredients[j]!.IsTool ? 1 : Math.Max(1, ingredients[j]!.Quantity);
            }
            foreach (var stack in held) if (stack.Collectible == kind) have += stack.StackSize;
            if (have < need) return false;
        }
        return true;
    }

    // cheap fingerprint of the grid inputs and the mouse slot, to spot changes without replanning
    private int GridContents()
    {
        var hash = new HashCode();
        var inventories = capi.World.Player?.InventoryManager;
        var craftingGrid = inventories?.GetOwnInventory(GlobalConstants.craftingInvClassName);
        if (craftingGrid != null)
        {
            for (int i = 0; i < Math.Min(craftingGrid.Count, GridSize * GridSize); i++) Add(craftingGrid[i]?.Itemstack);
        }
        var mouse = inventories?.GetOwnInventory(GlobalConstants.mousecursorInvClassName);
        if (mouse != null && mouse.Count > 0) Add(mouse[0]?.Itemstack);
        return hash.ToHashCode();

        void Add(ItemStack? stack)
        {
            hash.Add(stack?.Collectible?.Id ?? 0);
            hash.Add(stack?.Class);
            hash.Add(stack?.StackSize ?? 0);
        }
    }

    /* shaped recipes can sit anywhere in the grid, so pick the spot that fits what's already there,
       ties go low and centred */
    private void Place(GridRecipe recipe, ItemStack?[] stacks)
    {
        var ingredients = recipe.ResolvedIngredients!;
        int width = recipe.Width, height = recipe.Height;
        int bestScore = int.MinValue, bestCol = 0, bestRow = 0;
        for (int row = 0; row <= GridSize - height; row++)
        for (int col = 0; col <= GridSize - width; col++)
        {
            int score = -(Math.Abs(col - (GridSize - width) / 2) + (GridSize - height - row));
            for (int y = 0; y < GridSize; y++)
            for (int x = 0; x < GridSize; x++)
            {
                var stack = grid![y * GridSize + x]?.Itemstack;
                if (stack == null) continue;
                var ingredient = Ingredient(ingredients, width, height, x - col, y - row);
                score += ingredient != null && ingredient.SatisfiesAsIngredient(stack, false) ? 10 : -100;
            }
            if (score > bestScore)
            {
                bestScore = score;
                bestCol = col;
                bestRow = row;
            }
        }

        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int index = y * width + x;
            var stack = stacks[index];
            if (ingredients[index] == null || stack == null) continue;
            int slot = (bestRow + y) * GridSize + bestCol + x;
            if (grid![slot]?.Empty != true) continue;
            var ghost = stack.Clone();
            // show the count the slot takes (2 reed tops each for a basket)
            ghost.StackSize = Math.Max(1, ingredients[index]!.Quantity);
            plan[slot] = ghost;
        }
    }

    private static CraftingRecipeIngredient? Ingredient(CraftingRecipeIngredient?[] ingredients, int width, int height, int x, int y) =>
        x < 0 || y < 0 || x >= width || y >= height ? null : ingredients[y * width + x];

    // grid inputs included but not the output, which isn't made yet
    private List<ItemStack> HeldStacks()
    {
        var stacks = new List<ItemStack>();
        var inventories = capi.World.Player?.InventoryManager;
        if (inventories == null) return stacks;
        foreach (string name in HeldInventories)
        {
            var inventory = inventories.GetOwnInventory(name);
            if (inventory == null) continue;
            int count = name == GlobalConstants.craftingInvClassName ? Math.Min(inventory.Count, GridSize * GridSize) : inventory.Count;
            for (int i = 0; i < count; i++)
            {
                var stack = inventory[i]?.Itemstack;
                if (stack?.Collectible != null) stacks.Add(stack);
            }
        }
        return stacks;
    }
}
