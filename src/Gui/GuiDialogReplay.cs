using System.Collections.Generic;
using System.Linq;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Handy.Gui;

// a small window with just the current step's replay, on its own key so you don't have to go through the guide
public class GuiDialogReplay : PausingDialog
{
    private const double Width = 440;

    private readonly GuideTracker tracker;
    private readonly SceneLibrary library;
    private ScenePlayer? player;
    private readonly List<SceneViewComponent> views = new();

    public override string ToggleKeyCombinationCode => Core.WatchHotkeyCode;
    // deep enough that a window opened on top (the handbook) covers the 3d piece too
    public override float ZSize => SceneViewComponent.DialogZSize;

    public GuiDialogReplay(ICoreClientAPI capi, GuideTracker tracker, SceneLibrary library) : base(capi)
    {
        this.tracker = tracker;
        this.library = library;
    }

    public bool OpenOrClose()
    {
        if (IsOpened()) return TryClose();
        var objective = tracker.NowObjective();
        var scene = objective == null ? null : library.For(objective);
        if (objective == null || scene == null)
        {
            capi.TriggerIngameError(this, "handy-noreplay", Lang.Get("handy:scene-none"));
            return true;
        }
        player = new ScenePlayer(capi, scene);
        Compose(objective, player);
        return TryOpen();
    }

    private List<RichTextComponentBase> Parts(ScenePlayer player)
    {
        views.Clear();
        var parts = new List<RichTextComponentBase>();
        ReplayControls.AddControls(capi, parts, player, CairoFont.WhiteDetailText(), views);
        return parts;
    }

    private void Compose(ObjectiveDef objective, ScenePlayer player)
    {
        // throwaway layout pass just to learn how tall the window needs to be
        double height;
        using (var measuring = new GuiElementRichtext(capi, Parts(player).ToArray(), ElementBounds.Fixed(0, 0, Width, 1)))
        {
            measuring.BeforeCalcBounds();
            height = measuring.Bounds.fixedHeight;
        }

        ElementBounds textBounds = ElementBounds.Fixed(0, GuiStyle.TitleBarHeight + 4, Width, height);
        ElementBounds bgBounds = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
        bgBounds.BothSizing = ElementSizing.FitToChildren;
        bgBounds.WithChildren(textBounds);
        ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

        SingleComposer?.Dispose();
        var composer = capi.Gui.CreateCompo("handy-replay", dialogBounds)
            .AddShadedDialogBG(bgBounds)
            .AddDialogTitleBar(Lang.Get(objective.LangPrefix + "-title"), () => TryClose())
            .BeginChildElements(bgBounds)
                .AddRichtext(Parts(player).ToArray(), textBounds, "richtext");
        SingleComposer = AddPauseButton(composer, bgBounds, Width)
            .EndChildElements()
            .Compose();
        ShowPauseSetting();
    }

    public override void OnMouseWheel(MouseWheelEventArgs args)
    {
        if (!ReplayControls.Zoom(capi, views, args)) base.OnMouseWheel(args);
    }

    public override void OnGuiClosed()
    {
        player?.Dispose();
        player = null;
        base.OnGuiClosed();
    }

    public override void Dispose()
    {
        player?.Dispose();
        player = null;
        base.Dispose();
    }
}
