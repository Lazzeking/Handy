using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Handy.Guide;

/* a forgiving "am i sheltered" check for the first night, since the game's room check calls it outside over a crude
   door, a fence or a single open block

   needs a roof over the head and walls within a few blocks in 7 of the 8 directions from feet or head (one gap is
   fine), doors of any kind (open or closed), trapdoors, fences and gates all count as walls
*/
public static class ShelterCheck
{
    private const int Reach = 8;
    private const int GapsAllowed = 1;

    private static readonly (int dx, int dz)[] Directions =
    {
        (1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1),
    };

    public static bool IsSheltered(ICoreClientAPI capi)
    {
        var entity = capi.World.Player?.Entity;
        if (entity == null) return false;
        var accessor = capi.World.BlockAccessor;
        var feet = entity.Pos.AsBlockPos;
        var head = feet.UpCopy();

        if (!Blocked(accessor, head, 0, 1, 0)) return false;

        int gaps = 0;
        foreach (var (dx, dz) in Directions)
        {
            bool walled = Blocked(accessor, feet, dx, 0, dz) || Blocked(accessor, head, dx, 0, dz);
            if (!walled && ++gaps > GapsAllowed) return false;
        }
        return true;
    }

    private static bool Blocked(IBlockAccessor accessor, BlockPos start, int dx, int dy, int dz)
    {
        var pos = start.Copy();
        for (int i = 0; i < Reach; i++)
        {
            pos.Add(dx, dy, dz);
            var block = accessor.GetBlock(pos);
            if (block.Id == 0) continue;
            if (IsWallLike(block) || block.SideSolid.Any) return true;
        }
        return false;
    }

    private static bool IsWallLike(Block block)
    {
        if (block.HasBehavior<BlockBehaviorDoor>() || block.HasBehavior<BlockBehaviorTrapDoor>()) return true;
        string path = block.Code?.Path ?? "";
        return path.Contains("fence") || path.Contains("gate") || path.StartsWith("door");
    }
}
