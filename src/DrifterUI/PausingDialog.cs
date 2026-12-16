using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Handy.DrifterUI;

// a window that pauses like the handbook and shares its remembered setting, so one "Pause game" covers them all
public abstract class PausingDialog : GuiDialog
{
    private const string NoPauseSetting = Vanilla.NoHandbookPauseSetting;
    private const string PauseButtonKey = "pausegame";

    protected PausingDialog(ICoreClientAPI capi) : base(capi) { }

    // same rule as the handbook, singleplayer and not opened to LAN
    protected bool CanPause => capi.IsSinglePlayer && !capi.OpenedToLan;
    private bool WantsPause => CanPause && !capi.Settings.Bool[NoPauseSetting];

    // room for the title bar's own icons at the right end (window menu and close cross) so the button doesn't cover
    // them
    private const double TitleIconsWidth = 45;
    private const double PauseButtonWidth = 100;

    // anything else in the title bar should stop before this
    protected static double PauseButtonLeft(double innerWidth) => innerWidth - TitleIconsWidth - PauseButtonWidth;

    // sits where the handbook keeps its own, innerWidth is the full content width so the button lines up with the right
    // edge
    protected GuiComposer AddPauseButton(GuiComposer composer, ElementBounds parent, double innerWidth)
    {
        var bounds = ElementBounds.Fixed(PauseButtonLeft(innerWidth), -15, PauseButtonWidth, 22);
        parent.WithChild(bounds);
        return composer
            .AddIf(CanPause)
                .AddToggleButton(Vintagestory.API.Config.Lang.Get(Vanilla.PauseGameLangKey), CairoFont.WhiteDetailText(), OnTogglePause, bounds, PauseButtonKey)
            .EndIf();
    }

    // call after Compose()
    protected void ShowPauseSetting() => SingleComposer?.GetToggleButton(PauseButtonKey)?.SetValue(WantsPause);

    private void OnTogglePause(bool on)
    {
        capi.Settings.Bool[NoPauseSetting] = !on;
        capi.PauseGame(on);
    }

    public override void OnGuiOpened()
    {
        if (WantsPause) capi.PauseGame(true);
        base.OnGuiOpened();
    }

    public override void OnGuiClosed()
    {
        // another pauser may still be open
        if (WantsPause && !AnotherPauserOpen()) capi.PauseGame(false);
        base.OnGuiClosed();
    }

    /* the handbook unpauses on close even while this window is still open (thanks handbook), so pause again, and sync
       every open pause button to the shared setting. runs every frame, hence walking the lists by hand without
       allocating */
    public override void OnRenderGUI(float deltaTime)
    {
        if (WantsPause && !capi.IsGamePaused) capi.PauseGame(true);
        bool on = !capi.Settings.Bool[NoPauseSetting];
        var opened = capi.Gui.OpenedGuis;
        for (int i = 0; i < opened.Count; i++)
        {
            if (!IsPauser(opened[i])) continue;
            foreach (var composer in opened[i].Composers.Values)
            {
                var button = composer?.GetToggleButton(PauseButtonKey);
                if (button != null && button.On != on) button.SetValue(on);
            }
        }
        base.OnRenderGUI(deltaTime);
    }

    private bool AnotherPauserOpen()
    {
        foreach (var gui in capi.Gui.OpenedGuis)
        {
            if (gui != this && IsPauser(gui)) return true;
        }
        return false;
    }

    private static bool IsPauser(GuiDialog gui) => gui is PausingDialog or GuiDialogHandbook;

    // vanilla closes the window on its toggle key, but a held key's repeats shouldn't flip it open and shut over and
    // over
    public override void OnKeyDown(KeyEvent args)
    {
        var hotkey = capi.Input.GetHotKeyByCode(ToggleKeyCombinationCode);
        if (hotkey != null && hotkey.DidPress(args, capi.World, capi.World.Player, true) && !HotkeyPress.First(ToggleKeyCombinationCode))
        {
            args.Handled = true;
            return;
        }
        base.OnKeyDown(args);
    }
}
