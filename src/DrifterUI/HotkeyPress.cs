using System.Collections.Generic;
using Vintagestory.API.Client;

namespace Handy.DrifterUI;

// a held key repeats its key-down, so hotkey handlers (and PausingDialog's toggle key) ask First to act once per press
public static class HotkeyPress
{
    private static readonly HashSet<string> held = new();
    private static ICoreClientAPI? capi;

    public static void Start(ICoreClientAPI api)
    {
        Stop();
        capi = api;
        api.Event.KeyUp += OnKeyUp;
    }

    public static void Stop()
    {
        if (capi != null) capi.Event.KeyUp -= OnKeyUp;
        capi = null;
        held.Clear();
    }

    public static bool First(string code) => held.Add(code);

    private static void OnKeyUp(KeyEvent args)
    {
        if (capi == null) return;
        held.RemoveWhere(code => capi.Input.GetHotKeyByCode(code)?.CurrentMapping?.KeyCode == args.KeyCode);
    }
}
