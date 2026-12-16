using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Handy.DrifterUI;

// a thin divider drawn like the edge of a vanilla inset, dark line with a faint light one under it
public class DividerComponent : RichTextComponentBase
{
    private const double Margin = 4;

    public DividerComponent(ICoreClientAPI api) : base(api)
    {
        Float = EnumFloat.None;
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
    {
        var path = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        BoundsPerLine = new[] { new LineRectangled(0, lineY, path.X2 - path.X1, GuiElement.scaled(2 * Margin + 2)) };
        nextOffsetX = 0;
        return EnumCalcBoundsResult.Nextline;
    }

    public override void ComposeElements(Context ctx, ImageSurface surface)
    {
        var bounds = BoundsPerLine[0];
        double y = bounds.Y + GuiElement.scaled(Margin);
        ctx.SetSourceRGBA(0, 0, 0, 0.35);
        ctx.Rectangle(bounds.X, y, bounds.Width, GuiElement.scaled(1));
        ctx.Fill();
        ctx.SetSourceRGBA(1, 1, 1, 0.08);
        ctx.Rectangle(bounds.X, y + GuiElement.scaled(1), bounds.Width, GuiElement.scaled(1));
        ctx.Fill();
    }
}

// empty space on a line, used to centre whatever comes after it
public class SpacerComponent : RichTextComponentBase
{
    private readonly double width;

    public SpacerComponent(ICoreClientAPI api, double scaledWidth) : base(api)
    {
        width = scaledWidth;
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
    {
        BoundsPerLine = new[] { new LineRectangled(offsetX, lineY, width, 1) };
        nextOffsetX = offsetX + width;
        return EnumCalcBoundsResult.Continue;
    }
}

/* the game's inline icon (a mouse button) next to a floated item icon gets drawn too far left over the text, and wraps
   right on top of the floated icon, this one sits where the text expects it */
public class WrappingIconComponent : RichTextComponentBase
{
    private readonly IconComponent inner;

    public WrappingIconComponent(ICoreClientAPI api, IconComponent inner) : base(api)
    {
        this.inner = inner;
        BoundsPerLine = inner.BoundsPerLine;
        PaddingLeft = inner.PaddingLeft;
        PaddingRight = inner.PaddingRight;
    }

    // offsetX counts from where the line's text starts (after a floated icon), vanilla's icon counts it from the far
    // left
    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
    {
        var bounds = BoundsPerLine[0];
        var section = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        offsetX += GuiElement.scaled(PaddingLeft);
        if (offsetX + bounds.Width <= section.X2 - section.X1)
        {
            bounds.X = section.X1 + offsetX;
            bounds.Y = lineY;
            nextOffsetX = offsetX + bounds.Width;
            return EnumCalcBoundsResult.Continue;
        }

        double nextLineY = lineY + currentLineHeight;
        var nextSection = GetCurrentFlowPathSection(flowPath, nextLineY) ?? section;
        bounds.X = nextSection.X1;
        bounds.Y = nextLineY;
        nextOffsetX = bounds.Width;
        return EnumCalcBoundsResult.Nextline;
    }

    public override void ComposeElements(Context ctx, ImageSurface surface) => inner.ComposeElements(ctx, surface);

    public override void Dispose()
    {
        inner.Dispose();
        base.Dispose();
    }
}

/* measuring text costs about as much as drawing it, so for text that barely ever changes (a HUD footer) each width is
   worked out once per GUI scale, one font per cache */
public class TextWidths
{
    private readonly ICoreClientAPI api;
    private readonly CairoFont font;
    private readonly Dictionary<string, double> widths = new();

    public TextWidths(ICoreClientAPI api, CairoFont font)
    {
        this.api = api;
        this.font = font;
    }

    public double Of(string text)
    {
        string key = RuntimeEnv.GUIScale + "|" + text;
        if (!widths.TryGetValue(key, out double width)) widths[key] = width = Vtml.MeasureWidth(api, text, font);
        return width;
    }
}

public static class Vtml
{
    // laid out with no room limit so it never wraps
    public static double MeasureWidth(ICoreClientAPI api, string text, CairoFont font)
    {
        var measured = Parse(api, text, font);
        using (var measuring = new GuiElementRichtext(api, measured, ElementBounds.Fixed(0, 0, 10000, 1)))
        {
            measuring.BeforeCalcBounds();
        }
        double used = 0;
        foreach (var part in measured)
        {
            if (part.BoundsPerLine == null) continue;
            foreach (var line in part.BoundsPerLine) used = System.Math.Max(used, line.X + line.Width);
        }
        return used;
    }

    // vanilla's parser, with inline icons swapped for ones that wrap properly and <itemstack> for my ItemIcon (fades
    // with the panel, opens the handbook)
    public static RichTextComponentBase[] Parse(ICoreClientAPI api, string text, CairoFont font)
    {
        var parts = VtmlUtil.Richtextify(api, text, font);
        for (int i = 0; i < parts.Length; i++)
        {
            // swapped for mine so the last letter isn't cut off, with no click handler they just follow Href like
            // vanilla's
            if (parts[i].GetType() == typeof(LinkTextComponent) && parts[i] is LinkTextComponent link)
            {
                parts[i] = new LinkText(api, link.DisplayText, link.Font, null!) { Href = link.Href };
                link.Dispose();
            }
            else if (parts[i].GetType() == typeof(IconComponent))
            {
                parts[i] = new WrappingIconComponent(api, (IconComponent)parts[i]);
            }
            else if (parts[i].GetType() == typeof(SlideshowItemstackTextComponent) && parts[i] is SlideshowItemstackTextComponent item
                && item.Itemstacks?.Length > 0)
            {
                var bounds = item.BoundsPerLine[0];
                parts[i] = new ItemIcon(api, item.Itemstacks[0], bounds.Width / RuntimeEnv.GUIScale, EnumFloat.Inline)
                {
                    Background = item.Background,
                    RenderSize = item.renderSize,
                    VerticalAlign = item.VerticalAlign,
                    OffX = item.offX,
                    OffY = item.offY,
                };
                parts[i].BoundsPerLine[0].Ascent = bounds.Ascent;
                item.Dispose();
            }
        }
        return parts;
    }
}

/* vanilla sizes a link's texture to its line exactly, so descenders (g, p, y) and the underline got cut off
   when the link shared a line with bigger text, this one gets some room below */
public class LinkText : LinkTextComponent
{
    public LinkText(ICoreClientAPI api, string displayText, CairoFont font, System.Action<LinkTextComponent> onLinkClicked)
        : base(api, displayText, font, onLinkClicked)
    {
    }

    // vanilla also rounds the width down while text sits on fractional pixels, shaving the last letter (the l of
    // "bowl"), so 2px extra on the right
    public override void ComposeElements(Context ctxStatic, ImageSurface surfaceStatic)
    {
        double extra = GuiElement.scaled(6), extraWidth = 2;
        var heights = new double[Lines.Length];
        for (int i = 0; i < Lines.Length; i++)
        {
            heights[i] = Lines[i].Bounds.Height;
            Lines[i].Bounds.Height += extra;
        }
        // only the last line's right edge sets the texture width, so widen just that one
        var last = Lines.Length > 0 ? Lines[^1] : null;
        double lastWidth = last?.Bounds.Width ?? 0;
        try
        {
            if (last != null) last.Bounds.Width += extraWidth;
            base.ComposeElements(ctxStatic, surfaceStatic);
        }
        finally
        {
            for (int i = 0; i < Lines.Length; i++) Lines[i].Bounds.Height = heights[i];
            if (last != null) last.Bounds.Width = lastWidth;
        }
    }
}

// a small vanilla-looking button inside rich text, for things like "Mark as done" where a link reads too lightly,
// it can swap labels (Pause/Play) and keeps the longest one's width so nothing around it jumps
public class ButtonTextComponent : RichTextComponentBase
{
    private const double PadX = 10;
    private const double PadY = 3;

    private readonly string[] texts;
    private readonly System.Func<int> which;
    private readonly CairoFont font;
    private readonly System.Action onClick;
    private LoadedTexture[] normal = System.Array.Empty<LoadedTexture>();
    private LoadedTexture[] hover = System.Array.Empty<LoadedTexture>();
    private bool isHover;
    private bool wasMouseDown;
    // hides the button while false, its space stays reserved either way
    public System.Func<bool>? Visible;
    private bool Shown => Visible == null || Visible();

    public ButtonTextComponent(ICoreClientAPI api, string text, System.Action onClick) : this(api, new[] { text }, () => 0, onClick)
    {
    }

    public ButtonTextComponent(ICoreClientAPI api, string[] texts, System.Func<int> which, System.Action onClick) : base(api)
    {
        this.texts = texts;
        this.which = which;
        this.onClick = onClick;
        font = CairoFont.WhiteDetailText();
        MouseOverCursor = "linkselect";
        double width = 0;
        foreach (var text in texts) width = System.Math.Max(width, font.GetTextExtents(text).XAdvance);
        BoundsPerLine = new[]
        {
            new LineRectangled(0, 0, width + GuiElement.scaled(2 * PadX), font.GetFontExtents().Height + GuiElement.scaled(2 * PadY)),
        };
    }

    public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
    {
        var bounds = BoundsPerLine[0];
        var section = GetCurrentFlowPathSection(flowPath, lineY) ?? flowPath[0];
        offsetX += GuiElement.scaled(PaddingLeft);
        if (offsetX > 0 && offsetX + bounds.Width > section.X2 - section.X1)
        {
            double nextLineY = lineY + currentLineHeight;
            var nextSection = GetCurrentFlowPathSection(flowPath, nextLineY) ?? section;
            bounds.X = nextSection.X1;
            bounds.Y = nextLineY;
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
        Dispose(normal);
        Dispose(hover);
        normal = new LoadedTexture[texts.Length];
        hover = new LoadedTexture[texts.Length];
        for (int i = 0; i < texts.Length; i++)
        {
            normal[i] = Draw(texts[i], false);
            hover[i] = Draw(texts[i], true);
        }
    }

    private LoadedTexture Draw(string text, bool hovered)
    {
        var texture = new LoadedTexture(api);
        var bounds = BoundsPerLine[0];
        int width = (int)System.Math.Ceiling(bounds.Width), height = (int)System.Math.Ceiling(bounds.Height);
        using var surface = new ImageSurface(Format.Argb32, width, height);
        using var ctx = new Context(surface);
        double edge = GuiElement.scaled(1.5);
        GuiElement.Rectangle(ctx, 0, 0, width, height);
        ctx.SetSourceRGBA(GuiStyle.ButtonBackColor);
        ctx.Fill();
        if (hovered)
        {
            GuiElement.Rectangle(ctx, 0, 0, width, height);
            ctx.SetSourceRGBA(1, 1, 1, 0.1);
            ctx.Fill();
        }
        ctx.SetSourceRGBA(1, 1, 1, 0.15);
        GuiElement.Rectangle(ctx, 0, 0, width - edge, edge);
        ctx.Fill();
        GuiElement.Rectangle(ctx, 0, edge, edge, height - edge);
        ctx.Fill();
        ctx.SetSourceRGBA(0, 0, 0, 0.2);
        GuiElement.Rectangle(ctx, edge, height - edge, width - 2 * edge, edge);
        ctx.Fill();
        GuiElement.Rectangle(ctx, width - edge, 0, edge, height);
        ctx.Fill();
        font.SetupContext(ctx);
        var extents = font.GetFontExtents();
        ctx.MoveTo((width - font.GetTextExtents(text).XAdvance) / 2, GuiElement.scaled(PadY) + extents.Ascent);
        ctx.ShowText(text);
        api.Gui.LoadOrUpdateCairoTexture(surface, false, ref texture);
        return texture;
    }

    public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
    {
        isHover = false;
        if (normal.Length == 0 || !Shown) return;
        var bounds = BoundsPerLine[0];
        isHover = bounds.PointInside(api.Input.MouseX - renderX, api.Input.MouseY - renderY);
        int index = System.Math.Clamp(which(), 0, texts.Length - 1);
        var texture = isHover ? hover[index] : normal[index];
        api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, (int)(renderX + bounds.X), (int)(renderY + bounds.Y),
            texture.Width, texture.Height, (float)renderZ + 50, RenderColor);
    }

    public override bool UseMouseOverCursor(ElementBounds richtextBounds) => isHover;

    public override void OnMouseDown(MouseEvent args)
    {
        wasMouseDown = Shown && BoundsPerLine[0].PointInside(args.X, args.Y);
    }

    public override void OnMouseUp(MouseEvent args)
    {
        if (!wasMouseDown || !BoundsPerLine[0].PointInside(args.X, args.Y)) return;
        wasMouseDown = false;
        args.Handled = true;
        api.Gui.PlaySound("menubutton_press");
        onClick();
    }

    private static void Dispose(LoadedTexture[] textures)
    {
        foreach (var texture in textures) texture.Dispose();
    }

    public override void Dispose()
    {
        Dispose(normal);
        Dispose(hover);
        base.Dispose();
    }
}

// struck-through text for a need the player already has, ticked off like a shopping list
public class StrikeTextComponent : RichTextComponent
{
    public StrikeTextComponent(ICoreClientAPI capi, string text, CairoFont font) : base(capi, text, font) { }

    public override void ComposeElements(Cairo.Context ctx, Cairo.ImageSurface surface)
    {
        base.ComposeElements(ctx, surface);
        var color = Font.Color;
        ctx.SetSourceRGBA(color[0], color[1], color[2], color.Length > 3 ? color[3] : 1);
        ctx.LineWidth = System.Math.Max(1, GuiElement.scaled(1.2));
        foreach (var line in Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Text)) continue;
            // 0.62 of the ascent lands through the middle of the lower-case letters
            double y = System.Math.Round(line.Bounds.Y + line.Bounds.AscentOrHeight * 0.62) + 0.5;
            ctx.MoveTo(line.Bounds.X, y);
            ctx.LineTo(line.Bounds.X + line.Bounds.Width, y);
            ctx.Stroke();
        }
    }
}

// a crafting recipe drawn like the handbook does it (cycling grid, "=", output following the grid), clicking any item
// opens its page
public static class RecipeRow
{
    // preferred is what the grid should show where it fits an ingredient, null cycles through every match
    public static void Add(ICoreClientAPI capi, List<RichTextComponentBase> parts, GridRecipe[] recipes, ItemStack[]? preferred = null)
    {
        if (recipes.Length == 0) return;
        parts.Add(new ClearFloatTextComponent(capi, 4));
        var grid = new SlideshowGridRecipeTextComponent(capi, recipes, 40, EnumFloat.Inline, stack => ItemIcon.OpenHandbook(capi, stack), preferred)
        {
            VerticalAlign = EnumVerticalAlign.Top,
            PaddingRight = 8,
            PaddingLeft = 4,
        };
        parts.Add(grid);
        parts.Add(new RichTextComponent(capi, "=", CairoFont.WhiteMediumText())
        {
            VerticalAlign = EnumVerticalAlign.Middle,
            PaddingRight = 5,
        });
        var output = recipes[0].Output?.ResolvedItemStack;
        if (output != null)
        {
            parts.Add(new ItemIcon(capi, output, 40, EnumFloat.Inline)
            {
                VerticalAlign = EnumVerticalAlign.Middle,
                ShowStackSize = true,
                OverrideStack = grid.GenerateCurrentVisibleOutputStack,
            });
        }
        parts.Add(new RichTextComponent(capi, "\n", CairoFont.WhiteDetailText()));
    }
}
