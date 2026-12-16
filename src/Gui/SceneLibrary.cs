using System;
using System.Collections.Generic;
using System.Linq;
using Handy.DrifterUI;
using Handy.Guide;
using Handy.Handywork;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Handy.Gui;

// replays built once per step and shared by the guide, the replay window and the panel, Handywork knows nothing about
// steps so this is where the two meet
public class SceneLibrary
{
    private readonly ICoreClientAPI capi;
    private readonly Dictionary<ObjectiveDef, VoxelScene?> scenes = new();

    public SceneLibrary(ICoreClientAPI capi) { this.capi = capi; }

    public VoxelScene? For(ObjectiveDef objective)
    {
        if (scenes.TryGetValue(objective, out var scene)) return scene;
        var targets = objective.Stages?.SelectMany(stage => stage.PickLocs).ToArray() ?? Array.Empty<AssetLocation>();
        try { scene = targets.Length == 0 ? null : VoxelScene.ForTargets(capi, targets); }
        catch (Exception e) { capi.Logger.Warning("Handy: could not build the replay for {0}: {1}", objective.Code, e.Message); scene = null; }
        return scenes[objective] = scene;
    }

    /* the replay only while it still helps, the saw's ingot mold has nothing to say once you're at the anvil, done steps
       keep theirs for looking back */
    public VoxelScene? Current(GuideTracker tracker, ObjectiveDef objective)
    {
        var stages = objective.Stages;
        if (stages != null && !tracker.IsDone(objective))
        {
            int lastPick = Array.FindLastIndex(stages, stage => stage.PickLocs.Length > 0);
            if (tracker.Stage(objective) > lastPick) return null;
        }
        return For(objective);
    }

    // "Ingot mold" for the heading, the scene keeps its name lowercase for its captions
    public static string Title(VoxelScene scene) =>
        scene.OutputName.Length == 0 ? "" : char.ToUpperInvariant(scene.OutputName[0]) + scene.OutputName.Substring(1);
}
