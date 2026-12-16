using System;
using System.Collections.Generic;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Handy.Guide;

/* how good a room is as a cellar, 1 means it's held at 5 degrees. copied from the room part of
   InWorldContainer.GetPerishRate() in VSEssentials (checked against 1.22.7) since that one only works through a
   container in the room, so recheck it after game updates (if it breaks blame Tyron, or me) */
public class CellarInfo
{
    public float Quality;
    // lang keys plus args for whatever's keeping it from being a good cellar
    public readonly List<(string key, object[] args)> Problems = new();

    public static CellarInfo From(Room room)
    {
        var info = new CellarInfo();

        if (room.IsSmallRoom)
        {
            float skylightRatio = (float)room.SkylightCount / Math.Max(1, room.SkylightCount + room.NonSkylightCount);
            info.Quality = 1f
                - 0.4f * skylightRatio
                - 0.5f * GameMath.Clamp((float)room.NonCoolingWallCount / Math.Max(1, room.CoolingWallCount), 0f, 1f);
        }

        if (room.ExitCount > 0) info.Problems.Add(("handy:cellar-problem-opening", Array.Empty<object>()));
        else if (!room.IsSmallRoom) info.Problems.Add(("handy:cellar-problem-toolarge", Array.Empty<object>()));

        if (room.SkylightCount > 0) info.Problems.Add(("handy:cellar-problem-skylight", Array.Empty<object>()));

        if (room.NonCoolingWallCount > 0)
        {
            int walls = room.CoolingWallCount + room.NonCoolingWallCount;
            info.Problems.Add(("handy:cellar-problem-walls", new object[] { room.NonCoolingWallCount, walls }));
        }

        return info;
    }
}
