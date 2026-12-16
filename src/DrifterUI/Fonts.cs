using Vintagestory.API.Client;

namespace Handy.DrifterUI;

/* the text styles the windows share, so a page and a HUD can't drift apart, every one is a fresh font since
   CairoFont's With... calls change the font itself */
public static class Fonts
{
    // a page or chapter name
    public static CairoFont Title() => CairoFont.WhiteSmallishText().WithWeight(Cairo.FontWeight.Bold);

    // a step name, body size but bold
    public static CairoFont Strong() => CairoFont.WhiteSmallText().WithWeight(Cairo.FontWeight.Bold);

    // section headings like "Chapters", bold and greyed out so they don't fight the content
    public static CairoFont Heading() => Grey(Strong());

    // vanilla's disabled grey, for notes and stuff that's done
    public static CairoFont Grey(CairoFont font) => font.Clone().WithColor(GuiStyle.DisabledTextColor);

    // the default text colour dimmed a bit, sits between body text and the grey
    public static CairoFont Secondary(CairoFont font)
    {
        var c = GuiStyle.DialogDefaultTextColor;
        return font.Clone().WithColor(new[] { c[0], c[1], c[2], c[3] * 0.7 });
    }
}
