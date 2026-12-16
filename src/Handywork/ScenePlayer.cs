using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Handy.Handywork;

/* plays a scene, keeping its time, the angle the player dragged to and the meshes for the moment shown,
   it lives as long as the guide is open so redrawing the page doesn't restart the replay */
public class ScenePlayer : IDisposable
{
    private readonly ICoreClientAPI capi;
    public readonly VoxelScene Scene;
    private readonly VoxelMesher mesher;

    public float Time;
    public bool Paused;
    public float Speed = 1f;
    public float Zoom = 1f;
    public void ZoomBy(float steps) => Zoom = Math.Clamp(Zoom * MathF.Pow(1.15f, steps), 0.5f, 3f);

    // the voxel under the mouse while paused, it gets a white box and a label
    public (int x, int y, int z)? Hovered;
    private (int x, int y, int z)? boxed;
    private MeshRef? hoverMesh;
    private readonly float[] inverse = new float[16];
    public float Yaw = 35f;
    public float Pitch;

    private readonly bool[,,] voxels = new bool[16, 16, 16];
    private int shownStep = -1, shownOps = -1;
    // the layer the outline marks right now
    private int workLayer = -1;

    // a step that fills several layers (a run of copied ones) moves its outline up with the work, to the next voxel's
    // layer or the last one's once it's done
    private static int WorkLayer(SceneStep step, int applied)
    {
        if (step.OutlineLayer < 0 || step.Ops.Count == 0) return step.OutlineLayer;
        return applied < step.Ops.Count ? step.Ops[applied].Y : step.Ops[^1].Y;
    }
    private MeshRef? pieceMesh, addMesh, removeMesh;
    private readonly Matrixf scene = new(), modelView = new();
    private readonly Vec4f white = new(1, 1, 1, 1);
    private readonly Vec4f green, orange;

    // chips that fly off a voxel as it's taken away like stone and clay do in game, positions in blocks in the piece's
    // own space
    private struct Chip { public float X, Y, Z, VX, VY, VZ, Age, Life, Size, Spin, SpinSpeed; public int Variant; }
    private readonly List<Chip> chips = new();
    private readonly Random random = new();
    private MeshRef? chipMesh;
    private readonly Matrixf chipMatrix = new();
    private const float ChipGravity = 1.6f;
    private const int MaxChips = 160;

    /* the odd joke, all rare or set off by the player, and none of them change what the replay teaches

       - mishap, now and then a voxel of the shape gets knocked off (or dented, in clay), the replay holds a beat,
         puts it back and carries on
       - bonk, now and then one chip flies at the viewer and hits the "glass" instead of falling
       - dizzy, spun round hard the piece wobbles for a moment
       - Flowers (the Konami code, typed while a replay shows) turns the chips into flowers, because why not
    */
    public static bool Jokes = true;
    public static bool Flowers;
    // for testing, the next replay that plays sets off this joke straight away ("mishap", "bonk" or "dizzy")
    public static string? Forced;
    // each rolled once per run, so about one run in 20 has a mishap and one in 25 a bonk
    private const double MishapChance = 0.05, BonkChance = 0.04;
    private const float MishapHold = 1.0f, MishapEnd = 2.2f;
    private const float BonkFly = 0.4f, BonkHit = 0.7f, BonkEnd = 2f;
    private const float DizzyAfter = 1080f, DizzyEnd = 1.6f;

    private float mishapAt = -1, mishapTime = -1, bonkAt = -1;
    private (int x, int y, int z)? hole, shownHole;
    private float spun, dizzy = -1;
    private struct Bonk { public float X, Y, Size, Age, Spin; }
    private Bonk? bonk;
    // where the view was last drawn and how big a block was in it, so a chip can be followed in screen space
    private double viewX, viewY, viewSize;
    private float lastPixelsPerBlock = 1;
    private (MeshRef mesh, int texture)[]? flowerMeshes;
    private static readonly string[] FlowerCodes = Vanilla.Flowers;

    public ScenePlayer(ICoreClientAPI capi, VoxelScene scene)
    {
        this.capi = capi;
        Scene = scene;
        mesher = new VoxelMesher(capi, scene.Kind, scene.Material);
        // flat knapping reads best from above, clay from the side
        Pitch = scene.Kind == SceneKind.Knapping ? 55f : 30f;
        green = ColorUtil.ToRGBAVec4f(capi.ColorPreset.GetColor(Vanilla.AddColour));
        orange = ColorUtil.ToRGBAVec4f(capi.ColorPreset.GetColor(Vanilla.RemoveColour));
        green.A = orange.A = 1f;
        PlanJokes();
    }

    private void PlanJokes()
    {
        mishapAt = Jokes && random.NextDouble() < MishapChance ? Scene.Duration * (0.3f + (float)random.NextDouble() * 0.4f) : -1;
        // the bonk grabs the first chip after this point
        bonkAt = Jokes && random.NextDouble() < BonkChance ? Scene.Duration * (0.2f + (float)random.NextDouble() * 0.6f) : -1;
        mishapTime = -1;
        hole = null;
        bonk = null;
    }

    // caption line while a joke plays out
    public string? Remark =>
        mishapTime >= 0 ? (hole != null ? "joke-oops" : "joke-nobodysaw")
        : dizzy >= 0 ? "joke-dizzy"
        : null;

    // spin it round fast enough and it gets dizzy
    public void Turn(float yaw, float pitch)
    {
        Yaw += yaw;
        Pitch = Math.Clamp(Pitch + pitch, 5f, 85f);
        if (!Jokes || dizzy >= 0) return;
        spun += Math.Abs(yaw);
        if (spun < DizzyAfter) return;
        spun = 0;
        dizzy = 0;
    }

    public int Step => Scene.StepAt(Math.Min(Time, Scene.Duration - 0.001f));

    public void Advance(float dt)
    {
        // chips keep flying after the last one is taken, but hold still while paused
        if (!Paused) MoveChips(dt * Speed);
        // jokes run on real time, not replay speed, so they land the same at any speed
        spun = Math.Max(0, spun - 540f * dt);
        if (dizzy >= 0 && (dizzy += dt) > DizzyEnd) dizzy = -1;
        if (bonk is { } b) AdvanceBonk(b, dt);
        if (Forced != null && !Paused) ApplyForced();
        if (mishapTime >= 0)
        {
            if (!Paused) AdvanceMishap(dt);
            return;
        }
        if (Paused || Finished) return;
        // stops on the finished piece rather than looping
        Time = Math.Min(Time + dt * Speed, Scene.Duration);
        if (mishapAt >= 0 && Time >= mishapAt) StartMishap();
    }

    private bool forceBonk;

    private void ApplyForced()
    {
        // a replay that's already played out starts over, so there's something to see
        if (Finished && Forced != "dizzy")
        {
            string forced = Forced!;
            Restart();
            Forced = forced;
        }
        switch (Forced)
        {
            case "mishap": mishapAt = Time; break;
            case "bonk": forceBonk = true; break;
            case "dizzy": dizzy = 0; break;
        }
        Forced = null;
    }

    // knocks a voxel off the shape (knapping) or dents the top of the clay, for the replay to put right
    private void StartMishap()
    {
        mishapAt = -1;
        var recipe = Scene.Recipe.Voxels;
        var candidates = new List<(int x, int y, int z)>();
        for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
                for (int z = 0; z < 16; z++)
                {
                    if (!voxels[x, y, z] || !recipe[x, y, z]) continue;
                    bool exposed = Scene.Kind == SceneKind.Knapping
                        ? !Has(x - 1, y, z) || !Has(x + 1, y, z) || !Has(x, y, z - 1) || !Has(x, y, z + 1)
                        : !Has(x, y + 1, z);
                    if (exposed) candidates.Add((x, y, z));
                }
        // nothing to knock off yet (knapping before its first chips), so try again a moment later
        if (candidates.Count == 0)
        {
            mishapAt = Time + 0.3f;
            return;
        }
        var v = candidates[random.Next(candidates.Count)];
        hole = v;
        mishapTime = 0;
        if (Scene.Kind == SceneKind.Knapping)
        {
            SpawnChips(new VoxelOp(0, v.x, v.y, v.z, false));
            capi.Gui.PlaySound(new AssetLocation(KnapSound()), randomizePitch: true, volume: 0.6f);
        }
        else
        {
            capi.Gui.PlaySound(new AssetLocation(Vanilla.SquishSound), randomizePitch: true, volume: 0.5f);
        }
    }

    private bool Has(int x, int y, int z) => x >= 0 && x < 16 && y >= 0 && y < 16 && z >= 0 && z < 16 && voxels[x, y, z];

    private void AdvanceMishap(float dt)
    {
        float before = mishapTime;
        mishapTime += dt;
        if (before < MishapHold && mishapTime >= MishapHold)
        {
            hole = null;
            capi.Gui.PlaySound(new AssetLocation(Scene.Kind == SceneKind.Knapping ? Vanilla.LooseStoneSound : Vanilla.ClayFormSound), randomizePitch: true, volume: 0.6f);
        }
        if (mishapTime >= MishapEnd) mishapTime = -1;
    }

    private void AdvanceBonk(Bonk b, float dt)
    {
        float before = b.Age;
        b.Age += dt;
        if (b.Age < BonkFly) b.Spin += dt * 500f;
        if (before < BonkFly && b.Age >= BonkFly)
        {
            // a dull thud with a glassy knock on top (the game's own glass sound is too faint to hear here)
            capi.Gui.PlaySound(new AssetLocation(Vanilla.ThudSound), randomizePitch: true, volume: 1f);
            capi.Gui.PlaySound(new AssetLocation(Vanilla.GlassKnockSound), randomizePitch: true, volume: 0.6f);
        }
        bonk = b.Age < BonkEnd ? b : null;
    }

    public bool Finished => Time >= Scene.Duration;
    // paused or over, either way the piece holds still and can be looked over
    public bool Stopped => Paused || Finished;

    public void TogglePlay()
    {
        if (Finished) Restart();
        else Paused = !Paused;
    }

    public void Restart()
    {
        chips.Clear();
        Time = 0;
        Paused = false;
        PlanJokes();
    }

    public void JumpTo(int step)
    {
        step = Math.Clamp(step, 0, Scene.Steps.Count - 1);
        chips.Clear();
        Time = Scene.Steps[step].Start;
        // skipping around puts any mishap right straight away
        mishapAt = mishapTime = bonkAt = -1;
        hole = null;
    }

    private void Refresh()
    {
        int step = Step;
        var current = Scene.Steps[step];
        int ops = Scene.Apply(step, Time - current.Start, voxels);
        if (hole is var (hx, hy, hz)) voxels[hx, hy, hz] = false;
        if (step == shownStep && ops == shownOps && hole == shownHole) return;
        shownHole = hole;
        // only voxels taken while it plays throw chips, not ones skipped over by a jump
        if (step == shownStep && ops > shownOps && ops - shownOps < 40)
        {
            bool chipped = false;
            for (int i = shownOps; i < ops; i++)
            {
                var op = current.Ops[i];
                if (op.Add) continue;
                SpawnChips(op);
                chipped = true;
            }
            if (chipped) PlayChipSound();
        }
        shownStep = step;
        shownOps = ops;

        pieceMesh?.Dispose();
        pieceMesh = capi.Render.UploadMesh(mesher.Build(voxels));
        addMesh?.Dispose();
        removeMesh?.Dispose();
        addMesh = removeMesh = null;
        int layer = workLayer = WorkLayer(current, ops);
        if (layer < 0) return;
        var recipe = Scene.Recipe.Voxels;
        var add = VoxelMesher.Outline((x, z) => recipe[x, layer, z] && !voxels[x, layer, z], layer);
        var remove = VoxelMesher.Outline((x, z) => !recipe[x, layer, z] && voxels[x, layer, z], layer);
        // knapping only ever takes stone away, so like in game it gets no green outline
        if (add.VerticesCount > 0 && Scene.Kind == SceneKind.ClayForming) addMesh = capi.Render.UploadMesh(add);
        if (remove.VerticesCount > 0) removeMesh = capi.Render.UploadMesh(remove);
    }

    public void Render(double x, double y, double width, double height, float z)
    {
        Refresh();
        var prog = capi.Render.CurrentActiveShader;
        if (prog == null || pieceMesh == null) return;

        // fit the piece in the view centred on it, a turned box needs about 1.7 times its size
        float pixelsPerBlock = (float)(Math.Min(width, height) * 0.85 / (Scene.Extent / 16f * 1.7f)) * Zoom;
        viewX = x;
        viewY = y;
        viewSize = Math.Min(width, height);
        lastPixelsPerBlock = pixelsPerBlock;
        float wobbleZ = 0, wobbleX = 0;
        if (dizzy >= 0)
        {
            float fade = 1 - dizzy / DizzyEnd;
            wobbleZ = MathF.Sin(dizzy * 13f) * 12f * fade;
            wobbleX = MathF.Sin(dizzy * 9f + 1f) * 10f * fade;
        }
        scene.Identity()
            .Translate((float)(x + width / 2), (float)(y + height / 2), z)
            // depth is squeezed so the whole piece fits in the depth range the gui draws in
            .Scale(pixelsPerBlock, -pixelsPerBlock, 100f)
            .RotateZDeg(wobbleZ)
            .RotateXDeg(Pitch + wobbleX)
            .RotateYDeg(Yaw)
            .Translate(-Scene.CenterX / 16f, -Scene.CenterY / 16f, -Scene.CenterZ / 16f);
        modelView.Set(capi.Render.CurrentModelviewMatrix).Mul(scene.Values);

        prog.Uniform("extraGlow", 0);
        prog.Uniform("applyModelMat", 0);
        prog.Uniform("tempGlowMode", 0);
        prog.Uniform("damageEffect", 0f);
        prog.Uniform("overlayOpacity", 0f);
        prog.Uniform("applyColor", 0);
        prog.UniformMatrix("projectionMatrix", capi.Render.CurrentProjectionMatrix);
        prog.UniformMatrix("modelViewMatrix", modelView.Values);

        prog.BindTexture2D("tex2d", mesher.TextureId, 0);
        prog.Uniform("noTexture", 0f);
        prog.Uniform("normalShaded", 1);
        prog.Uniform("alphaTest", 0.01f);
        prog.Uniform("rgbaIn", white);
        capi.Render.RenderMesh(pieceMesh);
        RenderChips(prog);
        RenderBonk(prog, z);

        if (Hovered != boxed)
        {
            boxed = Hovered;
            hoverMesh?.Dispose();
            hoverMesh = null;
            if (Hovered is var (hx, hy, hz)) hoverMesh = capi.Render.UploadMesh(VoxelMesher.Outline((x, z) => x == hx && z == hz, hy));
        }

        if (addMesh != null || removeMesh != null || hoverMesh != null)
        {
            capi.Render.LineWidth = Math.Max(1f, capi.Settings.Float[Vanilla.WireframeSetting]) * 1.25f;
            prog.Uniform("noTexture", 1f);
            prog.Uniform("normalShaded", 0);
            prog.Uniform("alphaTest", 0f);
            if (addMesh != null) { prog.Uniform("rgbaIn", green); capi.Render.RenderMesh(addMesh); }
            if (removeMesh != null) { prog.Uniform("rgbaIn", orange); capi.Render.RenderMesh(removeMesh); }
            if (hoverMesh != null) { prog.Uniform("rgbaIn", white); capi.Render.RenderMesh(hoverMesh); }
            // the game's default width, its own renderers put it back to this too
            capi.Render.LineWidth = 1.6f;
        }

        // back to how the gui expects the shader
        prog.Uniform("rgbaIn", white);
        prog.Uniform("noTexture", 0f);
        prog.Uniform("normalShaded", 0);
        prog.Uniform("alphaTest", 0f);
        prog.UniformMatrix("modelViewMatrix", capi.Render.CurrentModelviewMatrix);
    }

    /* the game's own sound per strike, one per chip taken however many voxels break off with it, and no more often
       than real strikes could come so fast replay speeds don't turn it into a rattle */
    private long lastSoundMs = -1000;
    private void PlayChipSound()
    {
        long now = capi.ElapsedMilliseconds;
        if (now - lastSoundMs < 120) return;
        lastSoundMs = now;
        string sound = Scene.Kind == SceneKind.Knapping ? KnapSound() : Vanilla.ClayFormSound;
        capi.Gui.PlaySound(new AssetLocation(sound), randomizePitch: true, volume: 0.6f);
    }

    private string KnapSound() => Vanilla.KnapSounds[random.Next(Vanilla.KnapSounds.Length)];

    private void SpawnChips(VoxelOp op)
    {
        const float voxel = 1f / 16f;
        int count = Scene.Kind == SceneKind.Knapping ? 3 : 2;
        for (int i = 0; i < count && chips.Count < MaxChips; i++)
        {
            if (bonk == null && (forceBonk || bonkAt >= 0 && Time >= bonkAt))
            {
                forceBonk = false;
                bonkAt = -1;
                // followed in screen space from where it starts, so it can come straight at the viewer
                var at = Mat4f.MulWithVec4(scene.Values, (op.X + 0.5f) * voxel, (op.Y + 0.8f) * voxel, (op.Z + 0.5f) * voxel, 1f);
                bonk = new Bonk { X = (float)(at[0] - viewX), Y = (float)(at[1] - viewY), Size = lastPixelsPerBlock * voxel * 0.3f };
                continue;
            }
            float angle = (float)(random.NextDouble() * Math.PI * 2);
            float outward = 0.08f + (float)random.NextDouble() * 0.22f;
            chips.Add(new Chip
            {
                X = (op.X + 0.2f + (float)random.NextDouble() * 0.6f) * voxel,
                Y = (op.Y + 0.8f) * voxel,
                Z = (op.Z + 0.2f + (float)random.NextDouble() * 0.6f) * voxel,
                VX = MathF.Cos(angle) * outward,
                VY = 0.25f + (float)random.NextDouble() * 0.3f,
                VZ = MathF.Sin(angle) * outward,
                Life = 0.6f + (float)random.NextDouble() * 0.5f,
                Size = 0.18f + (float)random.NextDouble() * 0.17f,
                Spin = (float)random.NextDouble() * 360f,
                SpinSpeed = ((float)random.NextDouble() - 0.5f) * 720f,
                Variant = random.Next(FlowerCodes.Length),
            });
        }
    }

    private void MoveChips(float dt)
    {
        for (int i = chips.Count - 1; i >= 0; i--)
        {
            var c = chips[i];
            c.Age += dt;
            if (c.Age >= c.Life) { chips.RemoveAt(i); continue; }
            c.VY -= ChipGravity * dt;
            c.X += c.VX * dt;
            c.Y += c.VY * dt;
            c.Z += c.VZ * dt;
            c.Spin += c.SpinSpeed * dt;
            chips[i] = c;
        }
    }

    // each chip is a tiny voxel of the same stone or clay, spinning as it flies and shrinking away at the end
    private void RenderChips(IShaderProgram prog)
    {
        if (chips.Count == 0) return;
        chipMesh ??= ChipMesh();
        const float half = 1f / 32f;
        bool flowers = Flowers && LoadFlowers();
        foreach (var c in chips)
        {
            float left = c.Life - c.Age;
            float size = c.Size * Math.Min(1f, left / 0.25f);
            chipMatrix.Set(scene.Values)
                .Translate(c.X, c.Y, c.Z)
                .RotateYDeg(c.Spin)
                .RotateXDeg(c.Spin * 0.7f);
            if (flowers)
            {
                // a whole flower block, shrunk to a bit more than a chip
                var (mesh, texture) = flowerMeshes![c.Variant % flowerMeshes.Length];
                chipMatrix.Scale(size / 6f, size / 6f, size / 6f).Translate(-0.5f, -0.5f, -0.5f);
                modelView.Set(capi.Render.CurrentModelviewMatrix).Mul(chipMatrix.Values);
                prog.UniformMatrix("modelViewMatrix", modelView.Values);
                prog.BindTexture2D("tex2d", texture, 0);
                capi.Render.RenderMesh(mesh);
                continue;
            }
            chipMatrix.Scale(size, size, size).Translate(-half, -half, -half);
            modelView.Set(capi.Render.CurrentModelviewMatrix).Mul(chipMatrix.Values);
            prog.UniformMatrix("modelViewMatrix", modelView.Values);
            capi.Render.RenderMesh(chipMesh);
        }
        if (flowers) prog.BindTexture2D("tex2d", mesher.TextureId, 0);
        // back to the piece's own matrix for the outlines drawn after
        modelView.Set(capi.Render.CurrentModelviewMatrix).Mul(scene.Values);
        prog.UniformMatrix("modelViewMatrix", modelView.Values);
    }

    private MeshRef ChipMesh()
    {
        var one = new bool[16, 16, 16];
        one[0, 0, 0] = true;
        return capi.Render.UploadMesh(mesher.Build(one));
    }

    // the chip that comes at the viewer, grows as it flies closer, hits the glass, squashes a bit, then slides down out
    // of view
    private void RenderBonk(IShaderProgram prog, float z)
    {
        if (bonk is not { } b) return;
        chipMesh ??= ChipMesh();
        float big = (float)viewSize * 0.3f;
        float sx, sy, dropY = 0;
        if (b.Age < BonkFly)
        {
            float f = b.Age / BonkFly;
            sx = sy = b.Size + (big - b.Size) * f * f;
        }
        else
        {
            sx = sy = big;
            // squashed flat against the glass for a moment
            if (b.Age < BonkFly + 0.1f) { sx *= 1.2f; sy *= 0.8f; }
            if (b.Age > BonkHit) dropY = 0.5f * 700f * (b.Age - BonkHit) * (b.Age - BonkHit);
        }
        const float half = 1f / 32f;
        chipMatrix.Identity()
            .Translate((float)(viewX + b.X), (float)(viewY + b.Y + dropY), z + 250f)
            .RotateXDeg(25f)
            .RotateYDeg(b.Spin)
            .Scale(sx * 16f, -sy * 16f, sx * 16f)
            .Translate(-half, -half, -half);
        modelView.Set(capi.Render.CurrentModelviewMatrix).Mul(chipMatrix.Values);
        prog.UniformMatrix("modelViewMatrix", modelView.Values);
        capi.Render.RenderMesh(chipMesh);
        modelView.Set(capi.Render.CurrentModelviewMatrix).Mul(scene.Values);
        prog.UniformMatrix("modelViewMatrix", modelView.Values);
    }

    // the game's own flower blocks for the Konami chips, none if they can't be found
    private bool LoadFlowers()
    {
        if (flowerMeshes != null) return flowerMeshes.Length > 0;
        var loaded = new List<(MeshRef, int)>();
        foreach (var code in FlowerCodes)
        {
            var block = capi.World.GetBlock(new AssetLocation(code));
            if (block == null || block.Textures == null || block.Textures.Count == 0) continue;
            try
            {
                capi.Tesselator.TesselateBlock(block, out var mesh);
                if (mesh == null) continue;
                var baked = block.Textures.Values.First().Baked;
                int texture = baked == null ? capi.BlockTextureAtlas.AtlasTextures[0].TextureId : capi.BlockTextureAtlas.Positions[baked.TextureSubId].atlasTextureId;
                loaded.Add((capi.Render.UploadMesh(mesh), texture));
            }
            catch (Exception)
            {
                // a flower that won't draw just gets left out
            }
        }
        flowerMeshes = loaded.ToArray();
        return flowerMeshes.Length > 0;
    }

    /* the voxel under a screen point, the ray through it is tested against every voxel shown and the one nearest the
       viewer wins (voxels the outline still asks for count too, so they can be named before they're there) */
    public (int x, int y, int z)? Pick(double mouseX, double mouseY)
    {
        Mat4f.Invert(inverse, scene.Values);
        var near = Mat4f.MulWithVec4(inverse, (float)mouseX, (float)mouseY, 0f, 1f);
        var far = Mat4f.MulWithVec4(inverse, (float)mouseX, (float)mouseY, 1f, 1f);
        float ox = near[0], oy = near[1], oz = near[2];
        float dx = far[0] - ox, dy = far[1] - oy, dz = far[2] - oz;
        int layer = workLayer;
        var recipe = Scene.Recipe.Voxels;
        (int, int, int)? best = null;
        float bestT = float.MinValue;
        const float size = 1f / 16f;
        for (int x = 0; x < 16; x++)
            for (int y = 0; y < 16; y++)
                for (int z = 0; z < 16; z++)
                {
                    bool wanted = y == layer && recipe[x, y, z];
                    if (!voxels[x, y, z] && !wanted) continue;
                    if (!Slab(ox, dx, x * size, size, out float a0, out float a1)) continue;
                    if (!Slab(oy, dy, y * size, size, out float b0, out float b1)) continue;
                    if (!Slab(oz, dz, z * size, size, out float c0, out float c1)) continue;
                    float enter = Math.Max(a0, Math.Max(b0, c0)), exit = Math.Min(a1, Math.Min(b1, c1));
                    // larger depth is nearer the viewer in the gui, so the hit furthest along the ray is in front
                    if (enter <= exit && exit > bestT) { bestT = exit; best = (x, y, z); }
                }
        return best;
    }

    private static bool Slab(float origin, float dir, float min, float size, out float t0, out float t1)
    {
        if (Math.Abs(dir) < 1e-6f)
        {
            t0 = float.MinValue;
            t1 = float.MaxValue;
            return origin >= min && origin <= min + size;
        }
        float a = (min - origin) / dir, b = (min + size - origin) / dir;
        t0 = Math.Min(a, b);
        t1 = Math.Max(a, b);
        return true;
    }

    // what the hovered voxel is, in the guide's own words
    public string Describe((int x, int y, int z) v)
    {
        int layer = workLayer;
        bool there = voxels[v.x, v.y, v.z], wanted = Scene.Recipe.Voxels[v.x, v.y, v.z];
        if (Scene.Kind == SceneKind.Knapping)
            return Text.Get(wanted ? "hover-shape" : "hover-chip", Scene.OutputName);
        string key = v.y != layer ? "hover-clay"
            : !there ? "hover-add"
            : wanted ? "hover-part"
            : "hover-remove";
        return Text.Get(key, v.y + 1, Scene.OutputName);
    }

    public void Dispose()
    {
        hoverMesh?.Dispose();
        hoverMesh = null;
        chipMesh?.Dispose();
        chipMesh = null;
        foreach (var (mesh, _) in flowerMeshes ?? Array.Empty<(MeshRef, int)>()) mesh.Dispose();
        flowerMeshes = null;
        chips.Clear();
        pieceMesh?.Dispose();
        addMesh?.Dispose();
        removeMesh?.Dispose();
        pieceMesh = addMesh = removeMesh = null;
    }
}
