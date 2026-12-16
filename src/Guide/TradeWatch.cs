using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.GameContent;

namespace Handy.Guide;

// signals the guide when a trader's window opens, peeks at the open dialogs twice a second
public class TradeWatch : IDisposable
{
    public const string Traded = "handy:traded";
    private const int TickMs = 500;

    private readonly ICoreClientAPI capi;
    private readonly Action<string> signal;
    private readonly long listener;
    private bool wasOpen;

    public TradeWatch(ICoreClientAPI capi, Action<string> signal)
    {
        this.capi = capi;
        this.signal = signal;
        listener = capi.Event.RegisterGameTickListener(_ => Tick(), TickMs);
    }

    private void Tick()
    {
        bool open = capi.Gui.OpenedGuis.Any(g => g is GuiDialogTrader);
        if (open && !wasOpen) signal(Traded);
        wasOpen = open;
    }

    public void Dispose() => capi.Event.UnregisterGameTickListener(listener);
}
