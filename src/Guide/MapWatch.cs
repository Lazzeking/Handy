using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Handy.Guide;

// signals the guide when the world map opens or a waypoint gets added, it just peeks at a bool and a count twice a
// second
public class MapWatch : IDisposable
{
    public const string MapOpened = "handy:map-opened";
    public const string WaypointAdded = "handy:waypoint-added";
    private const int TickMs = 500;

    private readonly ICoreClientAPI capi;
    private readonly Action<string> signal;
    private readonly WorldMapManager? map;
    private readonly long listener;
    private bool wasOpen;
    private int waypointsWhenOpened;

    // the allowMap world setting or privilege, steps with needsMap get left out when this is false
    public static bool Allowed(ICoreClientAPI capi)
    {
        try { return capi.ModLoader.GetModSystem<WorldMapManager>()?.mapAllowedClient() ?? false; }
        catch { return false; }
    }

    public MapWatch(ICoreClientAPI capi, Action<string> signal)
    {
        this.capi = capi;
        this.signal = signal;
        map = Allowed(capi) ? capi.ModLoader.GetModSystem<WorldMapManager>() : null;
        if (map != null) listener = capi.Event.RegisterGameTickListener(_ => Tick(), TickMs);
    }

    private void Tick()
    {
        // big map only, the minimap is the same dialog just shown as a HUD
        var dialog = map!.worldMapDlg;
        bool open = dialog != null && dialog.IsOpened() && dialog.DialogType == EnumDialogType.Dialog;
        int waypoints = Waypoints();
        if (open && !wasOpen)
        {
            signal(MapOpened);
            waypointsWhenOpened = waypoints;
        }
        // vanilla sends waypoints a bit after joining, so only count new ones while the map is open
        else if (open && waypoints > waypointsWhenOpened)
        {
            signal(WaypointAdded);
            waypointsWhenOpened = waypoints;
        }
        wasOpen = open;
    }

    private int Waypoints() =>
        map!.MapLayers.OfType<WaypointMapLayer>().FirstOrDefault()?.ownWaypoints?.Count ?? 0;

    public void Dispose()
    {
        if (map != null) capi.Event.UnregisterGameTickListener(listener);
    }
}
