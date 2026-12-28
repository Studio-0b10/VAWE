using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Vawe.Cui
{
    /// <summary>What a block looks like in a ghost. A block that draws itself from what is stored with it is asked to, by its own code.</summary>
    public static class GhostMeshes
    {
        /// <summary>Collects what a block entity would add to the world's mesh.</summary>
        class Pool : ITerrainMeshPool
        {
            public readonly List<MeshData> Meshes = new List<MeshData>();
            const int FarOnly = 3; // detail levels 0, 1 and 2 are what you see up close

            public void AddMeshData(MeshData data, int lodLevel = 1) { if (data != null && lodLevel < FarOnly) Meshes.Add(data); }
            public void AddMeshData(MeshData data, ColorMapData colorMapData, int lodLevel = 1) => AddMeshData(data, lodLevel);
            public void AddMeshData(MeshData data, float[] tfMatrix, int lodLevel = 1)
            {
                if (data == null || lodLevel >= FarOnly) return;
                Meshes.Add(tfMatrix == null ? data : data.Clone().MatrixTransform(tfMatrix));
            }
        }

        static readonly HashSet<string> told = new HashSet<string>();

        public static IEnumerable<MeshData> Of(ICoreClientAPI capi, Block block, BlockPos pos, byte[] look)
        {
            var pool = new Pool();
            float turn = 0; bool flip = false;
            if (look != null && block.EntityClass != null && Drawn(capi, block, pos, look, pool, ref turn, ref flip) && pool.Meshes.Count > 0) return pool.Meshes.Where(m => m.VerticesCount > 0);
            MeshData plain = null;
            try { plain = capi.TesselatorManager.GetDefaultBlockMesh(block); } catch { }
            if (plain != null && plain.VerticesCount > 0 && turn != 0)
            {
                plain = plain.Clone().Rotate(0, flip ? -turn : turn, 0);
                if (flip) plain.MatrixTransform(new Matrixf().Translate(0.5f, 0.5f, 0.5f).Scale(-1f, 1f, 1f).Translate(-0.5f, -0.5f, -0.5f).Values);
            }
            if (plain != null) pool.Meshes.Add(plain);
            return pool.Meshes.Where(m => m.VerticesCount > 0);
        }

        /// <summary>True when the block entity drew the whole block. It is made for the drawing only: never started, never put in the world.</summary>
        static bool Drawn(ICoreClientAPI capi, Block block, BlockPos pos, byte[] look, Pool pool, ref float turn, ref bool flip)
        {
            try
            {
                var tree = new TreeAttribute();
                using (var r = new BinaryReader(new MemoryStream(look))) tree.FromBytes(r);
                turn = tree.GetFloat("rotateYRad"); flip = tree.GetBool("invertHandles"); // doors draw themselves only once started: theirs is the plain one, turned
                tree.SetInt("posx", pos.X); tree.SetInt("posy", pos.InternalY); tree.SetInt("posz", pos.Z);
                var be = capi.World.ClassRegistry.CreateBlockEntity(block.EntityClass);
                be.Pos = pos.Copy();
                be.CreateBehaviors(block, capi.World);
                be.FromTreeAttributes(tree, capi.World);
                be.Pos = pos.Copy();
                be.Api = capi;
                GiveApi(be, capi);
                foreach (var b in be.Behaviors)
                {
                    b.Api = capi;
                    GiveApi(b, capi);
                    if (b is BEBehaviorAnimatable moves) moves.animUtil = new BlockEntityAnimationUtil(capi, be); // standing still
                    if (b is BEBehaviorSupportBeam) b.Initialize(capi, b.properties); // only looks up the beams' wood
                }
                try { return be.OnTesselation(pool, capi.Tesselator); }
                catch when (be.Behaviors.Count > 0)
                {
                    // one of the extras can't draw without being started: the block itself often can
                    pool.Meshes.Clear();
                    be.Behaviors.Clear();
                    return be.OnTesselation(pool, capi.Tesselator);
                }
            }
            catch (Exception e)
            {
                pool.Meshes.Clear();
                if (told.Add(block.EntityClass)) capi.Logger.VerboseDebug($"[vawecui] ghost: {block.Code} ({block.EntityClass}) shows plain: {e.Message}");
                return false;
            }
        }

        static readonly Dictionary<Type, List<FieldInfo>> apiFields = new Dictionary<Type, List<FieldInfo>>();

        /// <summary>Many keep the game's interface in a field of their own, filled when they are started.</summary>
        static void GiveApi(object of, ICoreClientAPI capi)
        {
            if (!apiFields.TryGetValue(of.GetType(), out var fields))
            {
                apiFields[of.GetType()] = fields = new List<FieldInfo>();
                for (var t = of.GetType(); t != null && t != typeof(object); t = t.BaseType)
                    fields.AddRange(t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).Where(f => f.FieldType == typeof(ICoreClientAPI)));
            }
            foreach (var f in fields) if (f.GetValue(of) == null) f.SetValue(of, capi);
        }

        /// <summary>Add a copy of a block's mesh, a hair smaller, so it never flickers against a block in the same spot.</summary>
        public static void Append(MeshData all, MeshData m, float x, float y, float z)
        {
            const float size = 0.996f, rim = (1 - size) / 2;
            int verts = all.VerticesCount, inds = all.IndicesCount, faces = m.VerticesCount / m.VerticesPerFace;
            if (m.Flags == null || m.Rgba == null || m.Uv == null || m.TextureIds == null || m.TextureIds.Length == 0 || m.TextureIndicesCount < faces) return; // nothing a chunk could draw either
            all.AddMeshData(m);
            for (int i = verts; i < all.VerticesCount; i++)
            {
                all.xyz[i * 3] = all.xyz[i * 3] * size + rim + x;
                all.xyz[i * 3 + 1] = all.xyz[i * 3 + 1] * size + rim + y;
                all.xyz[i * 3 + 2] = all.xyz[i * 3 + 2] * size + rim + z;
            }
            // the game counts on from the last index, which is only right when that is the mesh's last corner
            for (int i = 0; i < m.IndicesCount; i++) all.Indices[inds + i] = verts + m.Indices[i];
        }
    }
}
