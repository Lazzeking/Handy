using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy.DrifterUI;

// vanilla's item tooltip next to the mouse, built only from the public tooltip element so vanilla's internals can
// shuffle all they like
public sealed class ItemTooltip : IDisposable
{
    private const int OffsetX = 10, OffsetY = 40;

    private readonly ICoreClientAPI capi;
    private readonly DummySlot shown;
    private readonly GuiElementItemstackInfo info;
    private readonly ElementBounds infoBounds, parentBounds;
    private bool bottomOverlap, rightOverlap;
    private long lastShownMs;

    public ItemTooltip(ICoreClientAPI capi)
    {
        this.capi = capi;
        var inventory = new DummyInventory(capi, 1);
        // nothing rots while you're looking at its tooltip
        inventory.OnAcquireTransitionSpeed += (_, _, _) => 0f;
        shown = new DummySlot(null, inventory);
        float scale = RuntimeEnv.GUIScale;
        infoBounds = ElementBounds.FixedSize(EnumDialogArea.None, GuiElementItemstackInfo.BoxWidth, 0)
            .WithFixedPadding(6 + 4 * scale)
            .WithFixedPosition(12 + 8 / scale, 28 + 12 / scale);
        parentBounds = ElementBounds.Fixed(0, 0, 1, 1);
        parentBounds.WithParent(ElementBounds.Empty);
        infoBounds.WithParent(parentBounds);
        info = new GuiElementItemstackInfo(capi, infoBounds,
            slot => slot.GetStackDescription(capi.World, capi.Settings.Bool[Vanilla.ExtendedDebugInfoSetting]));
        info.SetSourceSlot(shown);
        info.ComposeElements(null!, null!);
        info.RecompCheckIgnoredStackAttributes = GlobalConstants.IgnoredStackAttributes;
    }

    public void Render(ItemSlot slot, double x, double y, float deltaTime)
    {
        parentBounds.fixedX = x / RuntimeEnv.GUIScale;
        parentBounds.fixedY = y / RuntimeEnv.GUIScale;
        parentBounds.CalcWorldBounds();
        shown.Itemstack = slot.Itemstack;
        shown.BackgroundIcon = slot.BackgroundIcon;
        // after a second away, reset the slot so the text gets rebuilt
        if (capi.ElapsedMilliseconds - lastShownMs > 1000) info.SetSourceSlot(null);
        info.SetSourceSlot(shown);
        lastShownMs = capi.ElapsedMilliseconds;

        bool right = capi.Input.MouseX + infoBounds.OuterWidth > capi.Render.FrameWidth - 5;
        bool bottom = capi.Input.MouseY + infoBounds.OuterHeight > capi.Render.FrameHeight - 5;
        if (bottom != bottomOverlap || right != rightOverlap)
        {
            infoBounds.WithFixedAlignmentOffset(
                right ? -infoBounds.OuterWidth / RuntimeEnv.GUIScale - OffsetX : 0,
                bottom ? -infoBounds.OuterHeight / RuntimeEnv.GUIScale - OffsetY : 0);
            infoBounds.CalcWorldBounds();
            infoBounds.fixedOffsetY += Math.Max(0, -infoBounds.renderY);
            infoBounds.CalcWorldBounds();
            bottomOverlap = bottom;
            rightOverlap = right;
        }

        // scissor off so the tooltip isn't clipped to the icon's box
        if (capi.Render.ScissorStack.Count > 0)
        {
            capi.Render.GlScissorFlag(false);
            info.RenderInteractiveElements(deltaTime);
            capi.Render.GlScissorFlag(true);
        }
        else
        {
            info.RenderInteractiveElements(deltaTime);
        }
    }

    public void Dispose() => info.Dispose();
}
