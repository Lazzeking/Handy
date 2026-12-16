using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Handy.Guide;

/* scans around the player for "block" conditions

   a block only "appears" if it matches now, didn't last scan and the last scan actually covered that spot, so
   ruins, other people's builds and stuff you just walk up to never count

   things set down with shift + right click live inside a ground storage block (so a crock on the floor isn't a
   crock block), which is why conditions also match items in ground storage, using the item's own attributes for
   "sealed"

   radius 16 is 33x33x33 (about 36k) blocks, so the scan runs in small bites (StepsPerPass) and most blocks get dismissed
   with one array lookup by block id, BlockChanged can't replace it since sealing a crock or filling ground storage
   only touches the block entity, and vanilla doesn't report that
*/
public class BlockScanner
{
    public const int MaxRadius = 16;
    // at one step per 100 ms a full pass takes about a second
    public const int StepsPerPass = 10;

    private readonly IWorldAccessor world;
    private readonly ConditionDef[] allConditions;
    // by block id, 0 unknown, 1 something could match, 2 nothing can
    private sbyte[] interest = Array.Empty<sbyte>();
    // a code match never changes, so it's cached per block id
    private readonly Dictionary<(ConditionDef, int), bool> codeMatches = new();

    // only read when a pass starts
    private ConditionDef[] wanted = Array.Empty<ConditionDef>();

    // the pass in progress
    private ConditionDef[]? passConditions;
    private BlockPos passCenter = new(0);
    private int passRadius;
    private int nextDy;
    private readonly Dictionary<ConditionDef, HashSet<BlockPos>> scanning = new();

    // last finished pass
    private readonly Dictionary<ConditionDef, HashSet<BlockPos>> found = new();
    private BlockPos? foundCenter;
    private int foundRadius;
    // kept until the tracker gets round to looking
    private readonly HashSet<ConditionDef> appeared = new();

    public BlockScanner(IWorldAccessor world, IEnumerable<ConditionDef> allBlockConditions)
    {
        this.world = world;
        allConditions = allBlockConditions.ToArray();
    }

    public bool Appeared(ConditionDef cond) => appeared.Contains(cond);

    public bool Present(ConditionDef cond) => found.TryGetValue(cond, out var blocks) && blocks.Count > 0;

    public void ClearAppeared() => appeared.Clear();

    public void SetWanted(ICollection<ConditionDef> conditions) => wanted = conditions.ToArray();

    // one bite of a pass, starts a new one around center once the last is done
    public void Step(BlockPos center)
    {
        if (passConditions == null && !StartPass(center)) return;
        int size = 2 * passRadius + 1;
        int layers = (size + StepsPerPass - 1) / StepsPerPass;
        int until = Math.Min(passRadius, nextDy + layers - 1);
        for (int dy = nextDy; dy <= until; dy++) ScanLayer(dy);
        nextDy = until + 1;
        if (nextDy > passRadius) FinishPass();
    }

    private bool StartPass(BlockPos center)
    {
        if (wanted.Length == 0)
        {
            // forget the last pass, so nothing counts as already there before it's looked at again
            found.Clear();
            foundCenter = null;
            return false;
        }
        passConditions = wanted;
        passCenter = center.Copy();
        passRadius = 0;
        scanning.Clear();
        foreach (var cond in passConditions)
        {
            passRadius = Math.Max(passRadius, Math.Clamp(cond.Radius, 1, MaxRadius));
            scanning[cond] = new HashSet<BlockPos>();
        }
        nextDy = -passRadius;
        return true;
    }

    private void ScanLayer(int dy)
    {
        var accessor = world.BlockAccessor;
        var pos = new BlockPos(passCenter.dimension);
        int radius = passRadius;
        for (int dx = -radius; dx <= radius; dx++)
        for (int dz = -radius; dz <= radius; dz++)
        {
            pos.Set(passCenter.X + dx, passCenter.Y + dy, passCenter.Z + dz);
            Block block = accessor.GetBlock(pos);
            if (block.Id == 0 || !Interesting(block)) continue;

            int distance = Math.Max(Math.Abs(dx), Math.Max(Math.Abs(dy), Math.Abs(dz)));
            foreach (var cond in passConditions!)
            {
                if (distance > cond.Radius) continue;
                // the block itself (the ground storage step looks for that), or an item sitting in ground storage
                bool matches = (CodeMatches(cond, block) && (cond.Attributes == null || BlockEntityMatches(cond, pos)))
                    || (block is BlockGroundStorage && GroundStorageMatches(cond, pos));
                if (matches) scanning[cond].Add(pos.Copy());
            }
        }
    }

    private void FinishPass()
    {
        foreach (var cond in passConditions!)
        {
            // the last pass didn't look for this one, nothing to compare with yet
            if (foundCenter == null || !found.TryGetValue(cond, out var before)) continue;
            foreach (var p in scanning[cond])
            {
                bool wasLookedAt = Chebyshev(p, foundCenter) <= Math.Min(foundRadius, cond.Radius);
                if (wasLookedAt && !before.Contains(p))
                {
                    appeared.Add(cond);
                    break;
                }
            }
        }

        found.Clear();
        foreach (var (cond, blocks) in scanning) found[cond] = blocks;
        scanning.Clear();
        foundCenter = passCenter;
        foundRadius = passRadius;
        passConditions = null;
    }

    private bool Interesting(Block block)
    {
        int id = block.Id;
        if (id >= interest.Length) Array.Resize(ref interest, Math.Max(id + 1, world.Blocks.Count));
        if (interest[id] == 0)
        {
            bool any = block is BlockGroundStorage;
            foreach (var cond in allConditions)
            {
                if (any) break;
                any = Matching.CodeMatches(cond.MatchLocs, block.Code);
            }
            interest[id] = any ? (sbyte)1 : (sbyte)2;
        }
        return interest[id] == 1;
    }

    private bool CodeMatches(ConditionDef cond, Block block)
    {
        if (codeMatches.TryGetValue((cond, block.Id), out bool result)) return result;
        result = Matching.CodeMatches(cond.MatchLocs, block.Code);
        codeMatches[(cond, block.Id)] = result;
        return result;
    }

    // not cached, the block entity can change without the block changing (a crock gets sealed)
    private bool BlockEntityMatches(ConditionDef cond, BlockPos pos)
    {
        var be = world.BlockAccessor.GetBlockEntity(pos);
        if (be == null) return false;
        var tree = new TreeAttribute();
        be.ToTreeAttributes(tree);
        return Matching.AttributesMatch(cond.Attributes!, tree);
    }

    private bool GroundStorageMatches(ConditionDef cond, BlockPos pos)
    {
        if (world.BlockAccessor.GetBlockEntity(pos) is not IBlockEntityContainer container) return false;
        foreach (var slot in container.Inventory)
        {
            var stack = slot?.Itemstack;
            if (stack?.Collectible == null) continue;
            if (!Matching.CodeMatches(cond.MatchLocs, stack.Collectible.Code)) continue;
            if (cond.Attributes != null && !Matching.AttributesMatch(cond.Attributes, stack.Attributes)) continue;
            return true;
        }
        return false;
    }

    private static int Chebyshev(BlockPos a, BlockPos b)
    {
        return Math.Max(Math.Abs(a.X - b.X), Math.Max(Math.Abs(a.Y - b.Y), Math.Abs(a.Z - b.Z)));
    }
}
