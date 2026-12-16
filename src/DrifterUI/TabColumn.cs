using System;
using Vintagestory.API.Client;

namespace Handy.DrifterUI;

/* vertical tabs only draw inside their bounds and they're all as wide as the column, so a long name gets its start cut
   off unless the column fits the widest one */
public static class TabColumn
{
    // vanilla draws tab names in the 17px detail font with 3px of padding each side, plus a bit of room
    private const float FontSize = 17f;
    private const double Padding = 2 * 3 + 12;

    // unscaled, never under minWidth so short names don't make a skinny column
    public static double Width(GuiTab[] tabs, double minWidth = 200)
    {
        var font = CairoFont.WhiteDetailText().WithFontSize(FontSize);
        double widest = 0;
        foreach (var tab in tabs) widest = Math.Max(widest, font.GetTextExtents(tab.Name).Width);
        return Math.Max(minWidth, widest / GuiElement.scaled(1) + Padding);
    }
}
