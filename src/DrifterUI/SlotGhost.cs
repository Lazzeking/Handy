using System;
using System.Runtime.CompilerServices;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Handy.DrifterUI;

/* a faded pulsing item in an empty slot showing what goes there (a knife blade and a stick in the crafting grid),
   drawn through SlotGlow's patch */
public static class SlotGhost
{
    // asked for every empty slot on screen every frame, so turn most of them away cheaply
    public static System.Func<ItemSlot, ItemStack?>? For;

    // its own inventory, since vanilla crashes drawing blocks from a slot nobody owns
    private static DummyInventory? inventory;

    // Scale 1 so the ghost is exactly the size of the real thing
    private const double MinAlpha = 0.6, MaxAlpha = 0.85;
    private const double Scale = 1;

    // one clip per slot, kept as long as the slot's bounds live, so drawing allocates nothing
    private static readonly ConditionalWeakTable<ElementBounds, ElementBounds> clips = new();

    /* the same clip vanilla puts on every slot's item (a hair inside the slot), without it long stuff like an axe
       pokes out past the slot */
    private static ElementBounds ClipFor(ElementBounds slotBounds)
    {
        if (!clips.TryGetValue(slotBounds, out var clip))
        {
            double size = GuiElementPassiveItemSlot.unscaledSlotSize - 4;
            clip = ElementBounds.Fixed(1.75, 1.5, size, size).WithParent(slotBounds);
            clips.Add(slotBounds, clip);
        }
        // the window can move, so every time
        clip.CalcWorldBounds();
        return clip;
    }

    public static void Draw(ICoreClientAPI capi, ItemStack stack, ElementBounds bounds)
    {
        if (inventory == null)
        {
            inventory = new DummyInventory(capi, 1);
            // ghosts don't rot, obviously
            inventory.OnAcquireTransitionSpeed += (_, _, _) => 0f;
        }
        var slot = inventory[0];
        slot.Itemstack = stack;

        // mostly opaque and unshaded, a really faint item just looks dark against the slot so the pulsing does the
        // ghost part
        float alpha = (float)(MinAlpha + (MaxAlpha - MinAlpha) * (0.5 + 0.5 * Math.Sin(capi.ElapsedMilliseconds / 450.0)));
        int color = ColorUtil.ToRgba((int)(alpha * 255), 255, 255, 255);
        double half = GuiElement.scaled(GuiElementPassiveItemSlot.unscaledSlotSize) / 2;
        float size = (float)(GuiElement.scaled(GuiElementPassiveItemSlot.unscaledItemSize) * Scale);
        capi.Render.PushScissor(ClipFor(bounds), stacking: true);
        try
        {
            capi.Render.RenderItemstackToGui(slot, bounds.renderX + half, bounds.renderY + half, 90, size, color, shading: false, rotate: false, showStackSize: stack.StackSize > 1);
        }
        finally
        {
            capi.Render.PopScissor();
        }
        slot.Itemstack = null;
    }

    public static void Dispose()
    {
        For = null;
        inventory = null;
    }
}
