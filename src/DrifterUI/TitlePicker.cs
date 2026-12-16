using System;
using System.Collections.Generic;
using Vintagestory.API.Client;

namespace Handy.DrifterUI;

/* a dropdown in the title bar standing in for the title, so the thing you're picking is the main focus

   give the title bar "" as its text and add this first among the child elements, mouse clicks go to elements in the
   order they were added, so anything added before it eats the clicks meant for its open list (it's drawn on top
   anyway, which makes that extra confusing) */
public static class TitlePicker
{
    public const double Height = 24;
    private const double MinWidth = 200;
    // room for the dropdown arrow
    private const double ArrowRoom = 40;
    // space kept before whatever comes next in the title bar
    private const double Gap = 10;

    // as wide as the widest name, stopping a gap before rightEdge (unscaled, PausingDialog.PauseButtonLeft if the
    // window has the pause button)
    public static double Width(IEnumerable<string> names, double rightEdge)
    {
        var font = CairoFont.WhiteSmallText();
        double widest = 0;
        foreach (var name in names) widest = Math.Max(widest, font.GetTextExtents(name).Width);
        return Math.Min(Math.Max(widest / GuiElement.scaled(1) + ArrowRoom, MinWidth), rightEdge - Gap);
    }

    /* onPick gets the picked value on the next frame, rebuilding the window while the dropdown is still handling the
       click goes badly */
    public static GuiComposer Add(ICoreClientAPI capi, GuiComposer composer, ElementBounds parent, string[] values, string[] names,
        int index, Action<string> onPick, double rightEdge, string key = "titlepicker")
    {
        var bounds = ElementBounds.Fixed(0, -16, Width(names, rightEdge), Height);
        parent.WithChild(bounds);
        return composer.AddDropDown(values, names, Math.Clamp(index, 0, Math.Max(0, values.Length - 1)),
            (code, _) => capi.Event.EnqueueMainThreadTask(() => onPick(code), "drifterui-titlepicker"),
            bounds, CairoFont.WhiteSmallText(), key);
    }
}
