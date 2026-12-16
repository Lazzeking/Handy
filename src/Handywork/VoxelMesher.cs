using System;
using Func2 = System.Func<int, int, bool>;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Handy.Handywork;

// builds the piece as one mesh textured like the game's clay and knapped stone, faces between voxels are skipped so a
// full layer costs little more than its outline
public class VoxelMesher
{
    private readonly ICoreClientAPI capi;
    private readonly SceneKind kind;
    private readonly MeshData cube;
    public readonly int TextureId;

    public VoxelMesher(ICoreClientAPI capi, SceneKind kind, string material)
    {
        this.capi = capi;
        this.kind = kind;
        var atlas = capi.BlockTextureAtlas;
        var block = capi.World.GetBlock(new AssetLocation(kind == SceneKind.Knapping ? Vanilla.KnappingSurface : Vanilla.ClayForm));
        TextureAtlasPosition? pos = block == null ? null : atlas.GetPosition(block, material, true);
        pos ??= atlas.UnknownTexturePosition;
        TextureId = pos.atlasTextureId;

        // one voxel (1/16 of a block), with the texture mapped the way the game's own renderers do it
        cube = CubeMeshUtil.GetCubeOnlyScaleXyz(1f / 32f, 1f / 32f, new Vec3f(1f / 32f, 1f / 32f, 1f / 32f));
        cube.Rgba = new byte[cube.VerticesCount * 4];
        Array.Fill(cube.Rgba, byte.MaxValue);
        CubeMeshUtil.SetXyzFacesAndPacketNormals(cube);
        for (int i = 0; i < cube.Uv.Length; i += 2)
        {
            cube.Uv[i] = pos.x1 + cube.Uv[i] * 2f / atlas.Size.Width - atlas.SubPixelPaddingX;
            cube.Uv[i + 1] = pos.y1 + cube.Uv[i + 1] * 2f / atlas.Size.Height - atlas.SubPixelPaddingY;
        }
    }

    public MeshData Build(bool[,,] voxels)
    {
        var mesh = new MeshData(256, 384, false, true, true, true);
        float atlasW = capi.BlockTextureAtlas.Size.Width, atlasH = capi.BlockTextureAtlas.Size.Height;
        for (int x = 0; x < 16; x++)
        for (int y = 0; y < 16; y++)
        for (int z = 0; z < 16; z++)
        {
            if (!voxels[x, y, z]) continue;
            // clay staggers the texture per layer, knapped stone doesn't
            float du = (kind == SceneKind.ClayForming ? (x + 4 * y) % 16 : x) / 16f * 32f / atlasW;
            float dv = z / 16f * 32f / atlasH;
            for (int face = 0; face < 6; face++)
            {
                var normal = BlockFacing.ALLFACES[face].Normali;
                int nx = x + normal.X, ny = y + normal.Y, nz = z + normal.Z;
                if (nx >= 0 && nx < 16 && ny >= 0 && ny < 16 && nz >= 0 && nz < 16 && voxels[nx, ny, nz]) continue;
                int first = mesh.VerticesCount;
                for (int v = face * 4; v < face * 4 + 4; v++)
                {
                    mesh.AddWithFlagsVertex(
                        x / 16f + cube.xyz[v * 3], y / 16f + cube.xyz[v * 3 + 1], z / 16f + cube.xyz[v * 3 + 2],
                        cube.Uv[v * 2] + du, cube.Uv[v * 2 + 1] + dv, -1, cube.Flags[v]);
                }
                for (int i = face * 6; i < face * 6 + 6; i++) mesh.AddIndex(first + CubeMeshUtil.CubeVertexIndices[i] - face * 4);
            }
        }
        return mesh;
    }

    // wire boxes like the game's outlines for voxels still to add or remove
    public static MeshData Outline(Func2 marked, int layer)
    {
        var mesh = new MeshData(64, 128, false, true, true, true);
        mesh.SetMode(EnumDrawMode.Lines);
        const float grow = 0.002f, size = 1f / 16f;
        for (int x = 0; x < 16; x++)
        for (int z = 0; z < 16; z++)
        {
            if (!marked(x, z)) continue;
            float x0 = x * size - grow, y0 = layer * size - grow, z0 = z * size - grow;
            float x1 = x0 + size + 2 * grow, y1 = y0 + size + 2 * grow, z1 = z0 + size + 2 * grow;
            int first = mesh.VerticesCount;
            for (int corner = 0; corner < 8; corner++)
                mesh.AddWithFlagsVertex((corner & 1) == 0 ? x0 : x1, (corner & 2) == 0 ? y0 : y1, (corner & 4) == 0 ? z0 : z1, 0, 0, -1, 0);
            foreach (int i in Edges) mesh.AddIndex(first + i);
        }
        return mesh;
    }

    /* the 12 edges of a box as corner pairs, corners numbered by their x (1), y (2) and z (4) bits */
    private static readonly int[] Edges = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 2, 1, 3, 4, 6, 5, 7, 0, 4, 1, 5, 2, 6, 3, 7 };
}
