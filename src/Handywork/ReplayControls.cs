using System.Collections.Generic;
using Handy.DrifterUI;
using Vintagestory.API.Client;

namespace Handy.Handywork;

// a replay laid out in rich text, the view and then its buttons and speed slider
public static class ReplayControls
{
    // Restart only shows once the replay is paused or over
    public static void AddControls(ICoreClientAPI capi, List<RichTextComponentBase> parts, ScenePlayer player, CairoFont detail, List<SceneViewComponent> views)
    {
        var view = new SceneViewComponent(capi, player);
        views.Add(view);
        parts.Add(view);
        parts.Add(new ButtonTextComponent(capi, new[] { Text.Get("pause"), Text.Get("play") },
            () => player.Stopped ? 1 : 0, player.TogglePlay));
        parts.Add(new RichTextComponent(capi, " ", detail));
        parts.Add(new ButtonTextComponent(capi, Text.Get("previous"), () => player.JumpTo(player.Step - 1)));
        parts.Add(new RichTextComponent(capi, " ", detail));
        parts.Add(new ButtonTextComponent(capi, Text.Get("next"), () => player.JumpTo(player.Step + 1)));
        parts.Add(new RichTextComponent(capi, "   " + Text.Get("speed") + " ", detail));
        parts.Add(new SpeedSliderComponent(capi, player));
        parts.Add(new RichTextComponent(capi, " ", detail));
        parts.Add(new ButtonTextComponent(capi, Text.Get("restart"), player.Restart) { Visible = () => player.Stopped });
        parts.Add(new RichTextComponent(capi, "\n", detail));
    }

    // true when a view was under the mouse
    public static bool Zoom(ICoreClientAPI capi, IEnumerable<SceneViewComponent> views, MouseWheelEventArgs args)
    {
        foreach (var view in views)
        {
            var (x, y, w, h) = view.LastView;
            if (capi.Input.MouseX < x || capi.Input.MouseX > x + w || capi.Input.MouseY < y || capi.Input.MouseY > y + h) continue;
            view.Player.ZoomBy(args.deltaPrecise);
            args.SetHandled(true);
            return true;
        }
        return false;
    }
}
