using System;
using System.Globalization;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Handy.Handywork;

/* replay speed slider in the game's style, a sunken track filled with the water texture up to a wooden handle,
   snapping to notches from 0.5x to 2x a quarter apart */
public class SpeedSliderComponent : RichTextComponentBase
{
    private const double TrackWidth = 110;
    private const double Height = 22;
    private const double HandleWidth = 8;
    private const double ValueWidth = 44;
    private static readonly float[] Speeds = { 0.5f, 0.75f, 1f, 1.25f, 1.5f, 1.75f, 2f };

    private readonly ScenePlayer player;
    private LoadedTexture track, fill, handle, value;
    private float shownSpeed = -1;
    private bool dragging, isHover;
    private ElementBounds? clip;

    public SpeedSliderComponent(ICoreClientAPI api, ScenePlayer player) : base(api)
    {
        this.player = player;
        track = new LoadedTexture(api);
        fill = new LoadedTexture(api);
        handle = new LoadedTexture(api);
        value = new LoadedTexture(api);
        MouseOverCursor = "linkselect";
        BoundsPerLine = new[] { new LineRectangled(0, 0, GuiElement.scaled(TrackWidth + ValueWidth), GuiElement.scaled(Height)) };
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
    {
        var bounds = BoundsPerLine[0];
        var section = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        if (offsetX > 0 && offsetX + bounds.Width > section.X2 - section.X1)
        {
            bounds.X = section.X1;
            bounds.Y = lineY + currentLineHeight;
            nextOffsetX = bounds.Width;
            return EnumCalcBoundsResult.Nextline;
        }
        bounds.X = section.X1 + offsetX;
        bounds.Y = lineY;
        nextOffsetX = offsetX + bounds.Width;
        return EnumCalcBoundsResult.Continue;
    }

    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        int w = (int)GuiElement.scaled(TrackWidth), h = (int)GuiElement.scaled(Height);
        using (var s = new ImageSurface(Format.Argb32, w, h))
        using (var c = new Context(s))
        {
            GuiElement.RoundRectangle(c, 0, 0, w, h, 1);
            c.SetSourceRGBA(0, 0, 0, 0.2);
            c.Fill();
            c.SetSourceRGBA(0, 0, 0, 0.35);
            GuiElement.Rectangle(c, 0, 0, w, 1.5);
            c.Fill();
            GuiElement.Rectangle(c, 0, 0, 1.5, h);
            c.Fill();
            c.SetSourceRGBA(1, 1, 1, 0.12);
            for (int i = 0; i < Speeds.Length; i++)
            {
                double x = NotchX(i, w);
                GuiElement.Rectangle(c, x - 0.5, h - GuiElement.scaled(5), 1, GuiElement.scaled(3));
                c.Fill();
            }
            api.Gui.LoadOrUpdateCairoTexture(s, false, ref track);
        }
        // full-length fill, only the part up to the handle gets shown
        using (var s = new ImageSurface(Format.Argb32, w, h))
        using (var c = new Context(s))
        {
            double pad = GuiElement.scaled(4);
            GuiElement.RoundRectangle(c, pad, pad, w - 2 * pad, h - 2 * pad, 1);
            c.SetSourceRGBA(0, 0, 0, 1);
            c.FillPreserve();
            c.SetSource(GuiElement.getPattern(api, GuiElement.waterTextureName, true, 255, 0.5f));
            c.Fill();
            api.Gui.LoadOrUpdateCairoTexture(s, false, ref fill);
        }
        int hw = (int)GuiElement.scaled(HandleWidth);
        using (var s = new ImageSurface(Format.Argb32, hw + 4, h + 4))
        using (var c = new Context(s))
        {
            GuiElement.RoundRectangle(c, 2, 2, hw, h, 1);
            GuiElement.fillWithPattern(api, c, GuiElement.woodTextureName, false, true, 255, 0.5f);
            c.SetSourceRGB(43.0 / 255.0, 11.0 / 85.0, 8.0 / 85.0);
            c.LineWidth = 2;
            c.Stroke();
            api.Gui.LoadOrUpdateCairoTexture(s, false, ref handle);
        }
        shownSpeed = -1;
    }

    private double NotchX(int index, double trackWidth)
    {
        double hw = GuiElement.scaled(HandleWidth);
        return hw / 2 + (trackWidth - hw) * index / (Speeds.Length - 1);
    }

    private int Index => Math.Max(0, Array.IndexOf(Speeds, player.Speed));

    public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
    {
        var b = BoundsPerLine[0];
        double x = renderX + b.X, y = renderY + b.Y;
        double w = GuiElement.scaled(TrackWidth), h = GuiElement.scaled(Height);
        isHover = api.Input.MouseX >= x && api.Input.MouseX <= x + w && api.Input.MouseY >= y && api.Input.MouseY <= y + h;

        if (dragging)
        {
            if (api.Input.MouseButton.Left) SnapTo(api.Input.MouseX - x, w);
            else dragging = false;
        }

        float z = (float)renderZ + 50;
        api.Render.Render2DTexturePremultipliedAlpha(track.TextureId, (int)x, (int)y, track.Width, track.Height, z);
        double handleX = NotchX(Index, w);
        // the fill is cut at the handle rather than squeezed
        clip ??= new ElementBounds { ParentBounds = api.Gui.WindowBounds };
        clip.fixedWidth = handleX / RuntimeEnv.GUIScale;
        clip.fixedHeight = h / RuntimeEnv.GUIScale;
        clip.CalcWorldBounds();
        clip.absFixedX = x;
        clip.absFixedY = y;
        api.Render.PushScissor(clip, stacking: true);
        api.Render.Render2DTexturePremultipliedAlpha(fill.TextureId, (int)x, (int)y, fill.Width, fill.Height, z + 1);
        api.Render.PopScissor();
        api.Render.Render2DTexturePremultipliedAlpha(handle.TextureId, (int)(x + handleX - GuiElement.scaled(HandleWidth) / 2 - 2), (int)y - 2,
            handle.Width, handle.Height, z + 2);

        if (player.Speed != shownSpeed)
        {
            shownSpeed = player.Speed;
            value.Dispose();
            value = api.Gui.TextTexture.GenTextTexture(
                Text.Get("speed-now", player.Speed.ToString(CultureInfo.InvariantCulture)), CairoFont.WhiteDetailText());
        }
        api.Render.Render2DTexturePremultipliedAlpha(value.TextureId, (int)(x + w + GuiElement.scaled(6)), (int)(y + (h - value.Height) / 2),
            value.Width, value.Height, z);
    }

    private void SnapTo(double mouseX, double trackWidth)
    {
        int best = 0;
        for (int i = 1; i < Speeds.Length; i++)
            if (Math.Abs(NotchX(i, trackWidth) - mouseX) < Math.Abs(NotchX(best, trackWidth) - mouseX)) best = i;
        if (Speeds[best] == player.Speed) return;
        player.Speed = Speeds[best];
    }

    public override bool UseMouseOverCursor(ElementBounds richtextBounds) => isHover || dragging;

    public override void OnMouseDown(MouseEvent args)
    {
        var b = BoundsPerLine[0];
        if (args.X < b.X || args.X > b.X + GuiElement.scaled(TrackWidth) || args.Y < b.Y || args.Y > b.Y + b.Height) return;
        dragging = true;
        SnapTo(args.X - b.X, GuiElement.scaled(TrackWidth));
        args.Handled = true;
    }

    public override void OnMouseUp(MouseEvent args)
    {
        if (!dragging) return;
        dragging = false;
        args.Handled = true;
    }

    public override void Dispose()
    {
        track.Dispose();
        fill.Dispose();
        handle.Dispose();
        value.Dispose();
        base.Dispose();
    }
}
