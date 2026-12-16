using System;
using Func2 = System.Func<int, int, bool>;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Handy.Handywork;

public enum SceneKind { Knapping, ClayForming }

// one voxel added or removed, Time counts from the start of its step
public readonly record struct VoxelOp(float Time, int X, int Y, int Z, bool Add);

public class SceneStep
{
    public string Caption = "";
    public float Start;
    public float Duration;
    // the piece when the step begins, its ops get replayed on top
    public bool[,,] Snapshot = new bool[16, 16, 16];
    public readonly List<VoxelOp> Ops = new();
    // -1 for no outline (the opening and the finished piece)
    public int OutlineLayer = -1;
    // keeps its own short duration instead of waiting for the caption to be read
    public bool SkipReadingTime;
    public float End => Start + Duration;
}

/* a short replay of shaping one recipe, built from the recipe's own voxels so it matches the game: knapping starts from
   the game's 10x10 stone and chips the voxels touching the shape until the rest breaks off, clay forming starts from
   the 8x8 square and works up layer by layer, adding, copying and removing clay */
public class VoxelScene
{
    public SceneKind Kind;
    public LayeredVoxelRecipe Recipe = null!;
    public string OutputName = "";
    public string Material = "";
    public readonly List<SceneStep> Steps = new();
    public float Duration => Steps.Count == 0 ? 0 : Steps[^1].End;

    // pause at the end of each step so the caption can be read
    private const float StepPause = 2f;
    // one voxel taken away, knapped or cut out of clay, same pace for both so the replays feel alike
    private const float RemoveVoxel = 0.3f;
    // one voxel of clay added, quicker since a layer can take a lot of them
    private const float ClayVoxel = 0.12f;
    private const float ClayCopyClick = 0.45f;
    // reading time per caption word, so a short step doesn't move on before its text is read
    private const float SecondsPerWord = 0.32f;

    // the box the piece fills in voxels, so the view frames it rather than the whole block
    public float CenterX, CenterY, CenterZ, Extent;

    public int StepAt(float time)
    {
        for (int i = 0; i < Steps.Count; i++) if (time < Steps[i].End) return i;
        return Steps.Count - 1;
    }

    public static VoxelScene? ForTargets(ICoreAPI api, AssetLocation[] targets)
    {
        if (targets.Length == 0) return null;
        bool Matches(LayeredVoxelRecipe r) => r.Output?.Code != null && r.Voxels != null && targets.Any(t => WildcardUtil.Match(t, r.Output.Code));
        // several recipes can make the same item (one bowl or four) so show the one that makes the fewest,
        // and for clay prefer red when there's a red version since it's the most common
        var knap = api.GetKnappingRecipes().Where(Matches).OrderBy(r => r.Output.StackSize).FirstOrDefault();
        if (knap != null) return Knapping(api, knap);
        var clay = api.GetClayformingRecipes().Where(Matches).OrderBy(r => r.Output.StackSize)
            .ThenBy(r => r.Output.Code.Path.Contains("-red-") ? 0 : 1).FirstOrDefault();
        return clay != null ? Clay(api, clay) : null;
    }

    private static string NameOf(ICoreAPI api, LayeredVoxelRecipe recipe)
    {
        var output = recipe.Output;
        CollectibleObject? item = output.Type == EnumItemClass.Block ? api.World.GetBlock(output.Code) : api.World.GetItem(output.Code);
        return item == null ? output.Code.Path : new ItemStack(item).GetName().ToLowerInvariant();
    }

    private static VoxelScene Knapping(ICoreAPI api, KnappingRecipe recipe)
    {
        var scene = new VoxelScene
        {
            Kind = SceneKind.Knapping,
            Recipe = recipe,
            OutputName = NameOf(api, recipe),
            // flint for flint recipes, otherwise a common rock
            Material = recipe.Output.Code.Path.Contains("flint") ? Vanilla.FlintTexture : Vanilla.RockTexture,
        };
        var voxels = new bool[16, 16, 16];
        for (int x = 3; x <= 12; x++) for (int z = 3; z <= 12; z++) voxels[x, 0, z] = true;

        scene.Add(Opening(Text.Get("knap-start", scene.OutputName)), voxels);

        var chip = new SceneStep { Caption = Text.Get("knap-chip"), OutlineLayer = 0 };
        var work = (bool[,,])voxels.Clone();
        float time = 0.4f;
        bool Shape(int x, int z) => recipe.Voxels[x, 0, z];
        (int x, int z)? last = null;
        while (true)
        {
            // trace the outline like a person would, each chip is the next spare voxel along the edge and whatever gets
            // cut off breaks away by itself
            var next = NextAlongOutline(work, Shape, last);
            if (next.Item1 < 0) break;
            last = next;
            work[next.Item1, 0, next.Item2] = false;
            chip.Ops.Add(new VoxelOp(time, next.Item1, 0, next.Item2, false));
            foreach (var (x, z) in BreakOff(work, next.Item1, next.Item2, Shape))
            {
                work[x, 0, z] = false;
                chip.Ops.Add(new VoxelOp(time, x, 0, z, false));
            }
            time += RemoveVoxel;
        }
        chip.Duration = time + StepPause;
        scene.Add(chip, voxels);
        scene.Add(new SceneStep { Caption = Text.Get("knap-done", scene.OutputName), Duration = 4f }, work);
        return scene;
    }

    private static IEnumerable<(int x, int z)> Extras(bool[,,] work, Func2 shape)
    {
        for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) if (work[x, 0, z] && !shape(x, z)) yield return (x, z);
    }

    private static bool TouchesShape(int x, int z, Func2 shape) =>
        Neighbours(x, z).Any(n => shape(n.x, n.z));

    /* the next voxel to chip, the outline being the spare voxels touching the shape

       start at its first corner (top row, leftmost, as the recipe picker shows it), then always step to an outline
       voxel right beside the last chip, diagonals included, so the chips walk the edge without jumping, when the
       walk runs out (a gap, or that side is done) it carries on from the nearest outline voxel

       spare voxels off the outline only come up once the outline is gone, which in practice never happens since they
       break off with it
    */
    private static (int x, int z) NextAlongOutline(bool[,,] work, Func2 shape, (int x, int z)? last)
    {
        var spare = Extras(work, shape).ToList();
        if (spare.Count == 0) return (-1, -1);
        var outline = spare.Where(v => TouchesShape(v.x, v.z, shape)).ToList();
        var pool = outline.Count > 0 ? outline : spare;
        if (last == null) return pool.OrderBy(v => v.z).ThenBy(v => v.x).First();

        var (lx, lz) = last.Value;
        int Dist2((int x, int z) v) => (v.x - lx) * (v.x - lx) + (v.z - lz) * (v.z - lz);
        // straight neighbours before diagonal ones, then the nearest anywhere
        return pool.OrderBy(Dist2).ThenBy(v => v.z).ThenBy(v => v.x).First();
    }

    private static IEnumerable<(int x, int z)> Neighbours(int x, int z)
    {
        if (x > 0) yield return (x - 1, z);
        if (x < 15) yield return (x + 1, z);
        if (z > 0) yield return (x, z - 1);
        if (z < 15) yield return (x, z + 1);
    }

    // like in game, once a chip is taken any piece no longer joined to the shape falls away
    private static List<(int x, int z)> BreakOff(bool[,,] work, int cx, int cz, Func2 shape)
    {
        var dropped = new List<(int, int)>();
        foreach (var start in Neighbours(cx, cz))
        {
            if (!work[start.x, 0, start.z] || shape(start.x, start.z)) continue;
            var seen = new HashSet<(int, int)> { start };
            var queue = new Queue<(int x, int z)>();
            queue.Enqueue(start);
            bool joined = false;
            while (queue.Count > 0 && !joined)
            {
                var v = queue.Dequeue();
                foreach (var n in Neighbours(v.x, v.z))
                {
                    if (!work[n.x, 0, n.z] || !seen.Add(n)) continue;
                    if (shape(n.x, n.z)) { joined = true; break; }
                    queue.Enqueue(n);
                }
            }
            if (joined) continue;
            foreach (var v in seen) { work[v.Item1, 0, v.Item2] = false; dropped.Add(v); }
        }
        return dropped;
    }

    private static VoxelScene Clay(ICoreAPI api, ClayFormingRecipe recipe)
    {
        var scene = new VoxelScene
        {
            Kind = SceneKind.ClayForming,
            Recipe = recipe,
            OutputName = NameOf(api, recipe),
            // clay colour from the output code, so the replay and its caption agree
            Material = Vanilla.ClayTexturePrefix + ClayColour(recipe.Output.Code.Path),
        };
        var work = new bool[16, 16, 16];
        for (int x = 4; x < 12; x++) for (int z = 4; z < 12; z++) work[x, 0, z] = true;
        scene.Add(Opening(Text.Get("clay-start", scene.OutputName)), work);

        int top = -1;
        for (int y = 0; y < 16; y++) for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) if (recipe.Voxels[x, y, z]) top = Math.Max(top, y);
        var shown = new HashSet<string>();
        // first layer of the current run of copied layers, or -1
        int groupFrom = -1;
        // where the run's ops end so far, and how its copying was explained
        float groupEnd = 0;
        string groupCopyText = "";

        for (int y = 0; y <= top; y++)
        {
            var before = (bool[,,])work.Clone();
            var step = new SceneStep { OutlineLayer = y };
            float time = 0.3f;
            var actions = new List<string>();

            // copy layer mode is worth it when most of this layer sits right on the one below
            int wanted = 0, onBelow = 0;
            for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++)
            {
                if (!recipe.Voxels[x, y, z]) continue;
                wanted++;
                if (y > 0 && work[x, y - 1, z]) onBelow++;
            }
            if (y > 0 && wanted > 0 && onBelow * 2 >= wanted)
            {
                int inClick = 0;
                for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++)
                {
                    if (!work[x, y - 1, z] || work[x, y, z]) continue;
                    work[x, y, z] = true;
                    step.Ops.Add(new VoxelOp(time, x, y, z, true));
                    if (++inClick == 4) { inClick = 0; time += ClayCopyClick; }
                }
                time += ClayCopyClick;
                actions.Add("copy");
            }

            bool added = false, removed = false;
            foreach (var (x, z) in Order(y, (x, z) => recipe.Voxels[x, y, z] && !work[x, y, z]))
            {
                work[x, y, z] = true;
                step.Ops.Add(new VoxelOp(time, x, y, z, true));
                time += ClayVoxel;
                added = true;
            }
            foreach (var (x, z) in Order(y, (x, z) => !recipe.Voxels[x, y, z] && work[x, y, z]))
            {
                work[x, y, z] = false;
                step.Ops.Add(new VoxelOp(time, x, y, z, false));
                time += RemoveVoxel;
                removed = true;
            }
            if (added) actions.Add("add");
            if (removed) actions.Add("remove");

            // layers that only copy the one below (a pot's walls) join the step before if it's the same, so a run of
            // them is one step, not one each
            bool copyOnly = actions.Count == 1 && actions[0] == "copy";
            if (copyOnly && groupFrom >= 0)
            {
                var group = scene.Steps[^1];
                foreach (var op in step.Ops) group.Ops.Add(op with { Time = op.Time + groupEnd });
                groupEnd += time;
                group.OutlineLayer = y;
                group.Caption = Text.Get("clay-layers", groupFrom + 1, y + 1, top + 1) + " " + groupCopyText;
                group.Duration = groupEnd + StepPause;
                scene.Refit(group);
                continue;
            }
            groupFrom = copyOnly ? y : -1;
            groupEnd = time;

            // each action is explained in full the first time, then just named
            var parts = new List<string> { Text.Get("clay-layer", y + 1, top + 1) };
            foreach (var action in actions)
            {
                string text = Text.Get(shown.Add(action) ? $"clay-{action}" : $"clay-{action}-short");
                if (action == "copy") groupCopyText = text;
                parts.Add(text);
            }
            step.Caption = string.Join(" ", parts);
            step.Duration = time + StepPause;
            scene.Add(step, before);
        }
        scene.Add(new SceneStep { Caption = Text.Get("clay-done", scene.OutputName), Duration = 4f }, work);
        return scene;
    }

    private static string ClayColour(string path)
    {
        foreach (var colour in Vanilla.ClayColours) if (path.Contains("-" + colour + "-") || path.EndsWith("-" + colour)) return colour;
        return "red";
    }

    // the stone or clay as the game hands it over once a recipe is picked, it moves on after a short look (pause or go
    // back to read it)
    private const float OpeningTime = 2.5f;

    private static SceneStep Opening(string caption) =>
        new() { Caption = caption, OutlineLayer = 0, Duration = OpeningTime, SkipReadingTime = true };

    // row by row, like a player sweeping across a layer
    private static IEnumerable<(int x, int z)> Order(int y, Func2 pick)
    {
        for (int z = 0; z < 16; z++) for (int x = 0; x < 16; x++) if (pick(x, z)) yield return (x, z);
    }

    private void Add(SceneStep step, bool[,,] snapshot)
    {
        if (!step.SkipReadingTime) step.Duration = Math.Max(step.Duration, ReadingTime(step.Caption));
        step.Start = Duration;
        Frame(snapshot);
        step.Snapshot = (bool[,,])snapshot.Clone();
        Steps.Add(step);
    }

    private static float ReadingTime(string caption)
    {
        int words = System.Text.RegularExpressions.Regex.Replace(caption, "<[^>]+>", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        return words * SecondsPerWord + 1f;
    }

    // the last step grew, so it needs time to read its new caption too
    private void Refit(SceneStep step) => step.Duration = Math.Max(step.Duration, ReadingTime(step.Caption));

    private int minX = 16, minY = 16, minZ = 16, maxX = -1, maxY = -1, maxZ = -1;

    private void Frame(bool[,,] voxels)
    {
        for (int x = 0; x < 16; x++) for (int y = 0; y < 16; y++) for (int z = 0; z < 16; z++)
        {
            bool inRecipe = y < Recipe.Voxels.GetLength(1) && Recipe.Voxels[x, y, z];
            if (!voxels[x, y, z] && !inRecipe) continue;
            minX = Math.Min(minX, x); maxX = Math.Max(maxX, x);
            minY = Math.Min(minY, y); maxY = Math.Max(maxY, y);
            minZ = Math.Min(minZ, z); maxZ = Math.Max(maxZ, z);
        }
        CenterX = (minX + maxX + 1) / 2f;
        CenterY = (minY + maxY + 1) / 2f;
        CenterZ = (minZ + maxZ + 1) / 2f;
        Extent = Math.Max(Math.Max(maxX - minX, maxZ - minZ), maxY - minY) + 1;
    }

    // fills in the piece at a moment in the replay, returns how many of the step's ops it includes
    public int Apply(int stepIndex, float timeInStep, bool[,,] into)
    {
        var step = Steps[stepIndex];
        Array.Copy(step.Snapshot, into, into.Length);
        int applied = 0;
        foreach (var op in step.Ops)
        {
            if (op.Time > timeInStep) break;
            into[op.X, op.Y, op.Z] = op.Add;
            applied++;
        }
        return applied;
    }
}
