using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Handy.Guide;

/* what's going on around the player that a step can react to, night, the season and temporal storms. the storm
   data is what vanilla already sends the client for its own storm effects */
public static class WorldState
{
    public const string Night = "night";
    public const string Storm = "storm";
    public const string StormSoon = "stormsoon";
    // the server keeps your stuff on death instead of dropping it
    public const string KeepInventory = "keepinventory";
    // vanilla's own "a storm is approaching" message goes out this many days before
    private const double StormWarningDays = 0.35;
    // below this the sun's basically gone, vanilla uses 0.5 for "it's getting dark"
    private const float NightLight = 0.4f;

    public static bool Known(string? what) =>
        what is Night or Storm or StormSoon or KeepInventory || Enum.TryParse<EnumSeason>(what, true, out _);

    public static bool Is(ICoreClientAPI capi, string? what)
    {
        var entity = capi.World.Player?.Entity;
        if (entity == null || what == null) return false;
        var pos = entity.Pos.AsBlockPos;
        switch (what)
        {
            case KeepInventory:
                return capi.World.Config.GetString("deathPunishment") == "keep";
            case Night:
                return capi.World.Calendar.GetDayLightStrength(pos) < NightLight;
            case Storm:
            case StormSoon:
            {
                if (capi.World.Config.GetString("temporalStorms") == "off") return false;
                var data = capi.ModLoader.GetModSystem<SystemTemporalStability>()?.StormData;
                if (data == null) return false;
                if (what == Storm) return data.nowStormActive;
                double left = data.nextStormTotalDays - capi.World.Calendar.TotalDays;
                return !data.nowStormActive && left > 0 && left < StormWarningDays;
            }
            default:
                return Enum.TryParse<EnumSeason>(what, true, out var season) && capi.World.Calendar.GetSeason(pos) == season;
        }
    }
}
