using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Handy.DrifterUI;

/* an item icon for rich text, written because vanilla's renders from a slot its inventory doesn't own, and blocks
   that update themselves while drawn (bowls, pots, meal containers) then crash with "Supplied slot is not part of
   this inventory", fun times

   it also opens the handbook on click (and on H, since it reports itself as the hovered slot), fades and shrinks
   with its text (the spear's mesh ignores alpha) and cycles stacks like the handbook does, pausing on hover

   built on the plain RichTextComponentBase with all its own state, so vanilla reshuffling its item components can't
   break it
*/
public class ItemIcon : RichTextComponentBase
{
    // how far past its box the model may draw, roomy pages keep models whole, tight spots (the floating panel) lower it
    public double ClipScale = 1.35;
    public float DrawScale = 1f;
    // for a left-floated icon, an unscaled column height so the text keeps a hanging indent instead of wrapping under
    // it
    public double MinFloatHeight;
    // share of the box, same as vanilla's item components
    public float RenderSize = 0.58f;
    // screen pixels from the box centre
    public double OffX, OffY;
    public bool ShowTooltip = true;
    public bool ShowStackSize;
    // the faint square vanilla draws for <itemstack background=true>
    public bool Background;
    // asked every frame, beats the cycling items (used for the output of whatever recipe the grid shows)
    public Func<ItemStack?>? OverrideStack;

    public readonly ItemStack[] Itemstacks;

    private readonly ICoreClientAPI capi;
    private readonly ItemSlot slot;
    // unscaled, the box comes from this and never from the bounds (they can be taller and get laid out more than once)
    private readonly double iconSize;
    private float secondsVisible = 1f;
    private int index;
    private ElementBounds? clip;
    private ItemTooltip? tooltip;

    public ItemIcon(ICoreClientAPI capi, ItemStack stack, double unscaledSize, EnumFloat floatType)
        : this(capi, new[] { stack }, unscaledSize, floatType)
    {
    }

    public ItemIcon(ICoreClientAPI capi, ItemStack[] stacks, double unscaledSize, EnumFloat floatType) : base(capi)
    {
        this.capi = capi;
        Itemstacks = stacks;
        iconSize = unscaledSize;
        Float = floatType;
        BoundsPerLine = new[] { new LineRectangled(0, 0, IconBox, IconBox) };
        var inventory = new DummyInventory(capi, 1);
        // icons never rot or dry out
        inventory.OnAcquireTransitionSpeed += (_, _, _) => 0f;
        slot = inventory[0];
    }

    private double IconBox => GuiElement.scaled(iconSize);

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
    {
        var section = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        var bounds = BoundsPerLine[0];
        offsetX += GuiElement.scaled(PaddingLeft);
        bool wraps = offsetX + bounds.Width > section.X2;
        bounds.X = wraps ? 0 : offsetX;
        bounds.Y = lineY + (wraps ? currentLineHeight : 0);
        bounds.Width = IconBox + GuiElement.scaled(PaddingRight);
        if (MinFloatHeight > 0) bounds.Height = Math.Max(IconBox, GuiElement.scaled(MinFloatHeight));
        nextOffsetX = (wraps ? 0 : offsetX) + bounds.Width;
        return wraps ? EnumCalcBoundsResult.Nextline : EnumCalcBoundsResult.Continue;
    }

    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        if (!Background) return;
        var bounds = BoundsPerLine[0];
        ctx.SetSourceRGBA(1, 1, 1, 0.2);
        ctx.Rectangle(bounds.X, bounds.Y, bounds.Width, bounds.Height);
        ctx.Fill();
    }

    public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
    {
        var bounds = BoundsPerLine[0];
        double mouseX = capi.Input.MouseX - renderX;
        double mouseY = capi.Input.MouseY - renderY;
        bool hovered = bounds.PointInside(mouseX, mouseY);

        var inventories = capi.World.Player?.InventoryManager;
        if (inventories != null)
        {
            if (hovered) inventories.CurrentHoveredSlot = slot;
            else if (inventories.CurrentHoveredSlot == slot) inventories.CurrentHoveredSlot = null;
        }

        if (!hovered && (secondsVisible -= deltaTime) <= 0f)
        {
            secondsVisible = 1f;
            index = (index + 1) % Itemstacks.Length;
        }
        slot.Itemstack = OverrideStack != null ? OverrideStack() : Itemstacks[index];

        float alpha = RenderColor?.A ?? 1f;
        if (alpha <= 0.05f || slot.Itemstack == null) return;

        /* vanilla clips to a box hung from the top left corner, cutting off beds and torches, this one is centred and a
           bit bigger so nothing gets cut while the spear still can't spill far out */
        double centerX = renderX + bounds.X + bounds.Width * 0.5 + OffX;
        double centerY = renderY + bounds.Y + (MinFloatHeight > 0 ? IconBox : bounds.Height) * 0.5 + OffY;
        double clipSize = Math.Max(bounds.Width, MinFloatHeight > 0 ? IconBox : bounds.Height) * ClipScale;
        // one box reused and moved every frame, no allocations per draw
        if (clip == null)
        {
            clip = ElementBounds.Fixed(0, 0, 1, 1);
            clip.ParentBounds = capi.Gui.WindowBounds;
        }
        clip.fixedWidth = clip.fixedHeight = clipSize / RuntimeEnv.GUIScale;
        clip.CalcWorldBounds();
        clip.absFixedX = centerX - clipSize / 2;
        clip.absFixedY = centerY - clipSize / 2;

        // shrinks while fading too, since some models ignore alpha
        int color = alpha >= 0.999f ? -1 : ColorUtil.ToRgba((int)(alpha * 255), 255, 255, 255);
        float size = (float)(bounds.Width * RenderSize * DrawScale * (alpha >= 0.999f ? 1 : 0.4 + 0.6 * alpha));
        capi.Render.PushScissor(clip, stacking: true);
        capi.Render.RenderItemstackToGui(slot, centerX, centerY, 100f, size, color, shading: true, rotate: false, showStackSize: ShowStackSize);
        capi.Render.PopScissor();

        if (hovered && ShowTooltip && alpha >= 0.999f)
        {
            tooltip ??= new ItemTooltip(capi);
            tooltip.Render(slot, renderX + mouseX, renderY + mouseY, deltaTime);
        }
    }

    public override void OnMouseDown(MouseEvent args)
    {
        if (slot.Itemstack == null || !BoundsPerLine[0].PointInside(args.X, args.Y)) return;
        OpenHandbook(capi, slot.Itemstack);
    }

    public override void Dispose()
    {
        var inventories = capi.World.Player?.InventoryManager;
        if (inventories != null && inventories.CurrentHoveredSlot == slot) inventories.CurrentHoveredSlot = null;
        tooltip?.Dispose();
        tooltip = null;
        base.Dispose();
    }

    // item first, then block ("flint", "game:knife-generic-flint"), null if neither exists
    public static ItemStack? StackFor(ICoreClientAPI capi, string code)
    {
        if (string.IsNullOrEmpty(code)) return null;
        var location = new AssetLocation(code);
        CollectibleObject? collectible = capi.World.GetItem(location) ?? (CollectibleObject?)capi.World.GetBlock(location);
        return collectible == null ? null : new ItemStack(collectible);
    }

    public static event Action<ItemStack>? HandbookOpened;

    public static void OpenHandbook(ICoreClientAPI capi, ItemStack? stack)
    {
        if (stack?.Collectible == null) return;
        HandbookOpened?.Invoke(stack);
        string pageCode = stack.Collectible.GetCollectibleInterface<IHandBookPageCodeProvider>()?.HandbookPageCodeForStack(capi.World, stack)
            ?? GuiHandbookItemStackPage.PageCodeForStack(stack);
        new LinkTextComponent(capi, "", CairoFont.WhiteSmallText(), null!) { Href = "handbook://" + pageCode }.HandleLink();
    }
}
