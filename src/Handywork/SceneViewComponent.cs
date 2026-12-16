using Handy.DrifterUI;
using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Handy.Handywork;

// the replay in the guide page, a sunken 3D view of the piece with the step's caption under it (drag to turn, click to
// pause)
public class SceneViewComponent : RichTextComponentBase
{
    /* how deep a window showing a replay has to be, windows with a replay return this as their ZSize

       the game stacks each window on the depth of the ones under it (150 by default, more for its own 3D windows),
       the piece sits 150 above the page, up to about 90 more when turned, with its hover label at 400, so a
       shallower window lets the piece poke through whatever opens over it, like the handbook
    */
    public const float DialogZSize = 450;

    private const double ViewHeight = 210;
    // room for the longest caption, measured once the width is known
    private double captionHeight = 60;
    private double measuredWidth = -1;
    private const double Pad = 8;

    private readonly ScenePlayer player;
    private GuiElementRichtext? caption;
    private ElementBounds? captionBounds;
    private ElementBounds? clip;
    public (double x, double y, double w, double h) LastView;
    public ScenePlayer Player => player;
    private string captionKey = "";

    // the scroll area the view sits in, if any, the replay only plays while at least half of it shows so it doesn't run
    // (or make sounds) out of sight
    public Func<ElementBounds?>? VisibleIn;

    private bool mouseDown, dragged;
    private int lastMouseX, lastMouseY;

    public SceneViewComponent(ICoreClientAPI api, ScenePlayer player) : base(api)
    {
        this.player = player;
        // a block of its own, so what follows starts under it, not beside it
        Float = EnumFloat.None;
        BoundsPerLine = new[] { new LineRectangled(0, 0, 1, GuiElement.scaled(ViewHeight + Pad) + captionHeight) };
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
    {
        var section = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        var bounds = BoundsPerLine[0];
        bounds.X = section.X1;
        bounds.Y = lineY;
        bounds.Width = section.X2 - section.X1;
        if (bounds.Width != measuredWidth)
        {
            measuredWidth = bounds.Width;
            captionHeight = 0;
            for (int step = 0; step < player.Scene.Steps.Count; step++)
            {
                using var measuring = new GuiElementRichtext(api, CaptionParts(step, paused: true), ElementBounds.Fixed(0, 0, bounds.Width / RuntimeEnv.GUIScale, 1));
                measuring.BeforeCalcBounds();
                captionHeight = Math.Max(captionHeight, GuiElement.scaled(measuring.Bounds.fixedHeight));
            }
        }
        bounds.Height = GuiElement.scaled(ViewHeight + Pad * 2) + captionHeight;
        nextOffsetX = 0;
        return EnumCalcBoundsResult.Continue;
    }

    // sunken panel like the game's insets
    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        var b = BoundsPerLine[0];
        double h = GuiElement.scaled(ViewHeight), edge = GuiElement.scaled(1.5);
        GuiElement.RoundRectangle(ctx, b.X, b.Y, b.Width, h, GuiElement.scaled(2));
        ctx.SetSourceRGBA(0, 0, 0, 0.25);
        ctx.Fill();
        ctx.SetSourceRGBA(0, 0, 0, 0.3);
        GuiElement.Rectangle(ctx, b.X, b.Y, b.Width, edge);
        ctx.Fill();
        GuiElement.Rectangle(ctx, b.X, b.Y, edge, h);
        ctx.Fill();
        ctx.SetSourceRGBA(1, 1, 1, 0.08);
        GuiElement.Rectangle(ctx, b.X, b.Y + h - edge, b.Width, edge);
        ctx.Fill();
        GuiElement.Rectangle(ctx, b.X + b.Width - edge, b.Y, edge, h);
        ctx.Fill();
    }

    public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
    {
        var b = BoundsPerLine[0];
        double x = renderX + b.X, y = renderY + b.Y, w = b.Width, h = GuiElement.scaled(ViewHeight);

        if (mouseDown)
        {
            if (api.Input.MouseButton.Left)
            {
                int dx = api.Input.MouseX - lastMouseX, dy = api.Input.MouseY - lastMouseY;
                if (Math.Abs(dx) + Math.Abs(dy) > 0) dragged |= Math.Abs(dx) + Math.Abs(dy) > 1;
                player.Turn(dx * 0.6f, dy * 0.6f);
                lastMouseX = api.Input.MouseX;
                lastMouseY = api.Input.MouseY;
            }
        }

        if (InView(y, h)) player.Advance(deltaTime);

        clip ??= MakeBounds();
        clip.fixedWidth = w / RuntimeEnv.GUIScale;
        clip.fixedHeight = h / RuntimeEnv.GUIScale;
        clip.CalcWorldBounds();
        clip.absFixedX = x;
        clip.absFixedY = y;
        api.Render.PushScissor(clip, stacking: true);
        // remembered for the guide's scroll wheel, which zooms the view while over it
        LastView = (x, y, w, h);
        bool inView = api.Input.MouseX >= x && api.Input.MouseX <= x + w && api.Input.MouseY >= y && api.Input.MouseY <= y + h;
        player.Render(x, y, w, h, (float)renderZ + 150f);
        player.Hovered = player.Stopped && inView && !mouseDown ? player.Pick(api.Input.MouseX, api.Input.MouseY) : null;
        api.Render.PopScissor();
        if (player.Hovered is { } voxel) RenderLabel(player.Describe(voxel), renderZ);

        RenderCaption(deltaTime, x, y + h + GuiElement.scaled(Pad), w);
    }

    private bool InView(double y, double h)
    {
        var area = VisibleIn?.Invoke();
        if (area == null) return true;
        double top = Math.Max(y, area.renderY), bottom = Math.Min(y + h, area.renderY + area.OuterHeight);
        return bottom - top >= h / 2;
    }

    private LoadedTexture? label;
    private string labelText = "";

    private void RenderLabel(string text, double renderZ)
    {
        if (label == null || text != labelText)
        {
            labelText = text;
            label?.Dispose();
            var background = new TextBackground
            {
                FillColor = GuiStyle.DialogStrongBgColor,
                BorderColor = GuiStyle.DialogBorderColor,
                BorderWidth = 1,
                Padding = (int)GuiElement.scaled(5),
                Radius = GuiElement.scaled(2),
            };
            label = api.Gui.TextTexture.GenTextTexture(text, CairoFont.WhiteDetailText(), background);
        }
        double offset = GuiElement.scaled(14);
        api.Render.Render2DLoadedTexture(label, (float)(api.Input.MouseX + offset), (float)(api.Input.MouseY + offset), (float)renderZ + 400f);
    }

    private ElementBounds MakeBounds()
    {
        var bounds = ElementBounds.Fixed(0, 0, 1, 1);
        bounds.ParentBounds = api.Gui.WindowBounds;
        return bounds;
    }

    private void RenderCaption(float deltaTime, double x, double y, double width)
    {
        int step = player.Step;
        string? remark = player.Remark;
        string key = step + (player.Stopped ? "p" : "") + remark;
        if (caption == null || key != captionKey)
        {
            captionKey = key;
            caption?.Dispose();
            captionBounds = ElementBounds.Fixed(0, 0, width / RuntimeEnv.GUIScale, 1);
            captionBounds.ParentBounds = api.Gui.WindowBounds;
            caption = new GuiElementRichtext(api, CaptionParts(step, player.Stopped, remark), captionBounds);
            caption.BeforeCalcBounds();
            captionBounds.CalcWorldBounds();
            caption.Compose();
        }
        captionBounds!.absFixedX = x;
        captionBounds.absFixedY = y;
        caption.RenderInteractiveElements(deltaTime);
    }

    // a joke's remark takes the place of the paused note, which is longer, so the room measured for captions still fits
    // it
    private RichTextComponentBase[] CaptionParts(int step, bool paused, string? remark = null)
    {
        var detail = CairoFont.WhiteDetailText();
        var grey = Fonts.Grey(detail);
        string counter = Text.Get("step", step + 1, player.Scene.Steps.Count) + (remark != null ? "  " + Text.Get(remark) : paused ? "  " + Text.Get("paused") : "");
        var parts = new System.Collections.Generic.List<RichTextComponentBase> { new RichTextComponent(api, counter + "\n", grey) };
        parts.AddRange(Vtml.Parse(api, player.Scene.Steps[step].Caption, detail));
        return parts.ToArray();
    }

    public override void OnMouseDown(MouseEvent args)
    {
        var b = BoundsPerLine[0];
        if (args.X < b.X || args.X > b.X + b.Width || args.Y < b.Y || args.Y > b.Y + GuiElement.scaled(ViewHeight)) return;
        mouseDown = true;
        dragged = false;
        lastMouseX = api.Input.MouseX;
        lastMouseY = api.Input.MouseY;
        args.Handled = true;
    }

    public override void OnMouseUp(MouseEvent args)
    {
        if (!mouseDown) return;
        mouseDown = false;
        // a click without a drag pauses or resumes
        if (!dragged) player.TogglePlay();
        args.Handled = true;
    }

    public override void Dispose()
    {
        caption?.Dispose();
        caption = null;
        label?.Dispose();
        label = null;
        player.Hovered = null;
        base.Dispose();
    }
}
