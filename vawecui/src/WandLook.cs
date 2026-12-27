using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using VShape = Vintagestory.API.Common.Shape;

namespace Vawe.Cui
{
    /// <summary>
    /// The WorldEdit magic wand's look on this computer only. VAWE on the server can already make every wand look like
    /// a wooden axe or a wizard staff using game files; with CUI installed you get a sharper wizard staff (its own model,
    /// a glowing gem held in four claws) and can pick your own look: server (whatever the server chose), staff, axe or vanilla.
    /// It only changes how the wand is drawn and named for you; nothing is sent to the server.
    /// </summary>
    public class WandLook
    {
        public const string Flavor = "Don't worry about the wooden axe, laddie. Grab the wizard staff and make some magic.";
        internal static readonly string[] Looks = { "server", "staff", "axe", "vanilla" };

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        MultiTextureMeshRef staffRef, vanillaRef;
        bool staffFailed, vanillaFailed;
        readonly Random rand = new Random();
        SimpleParticleProperties sparks;

        public WandLook(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi;
            this.sys = sys;
            capi.Event.LevelFinalize += Attach;
            capi.Event.RegisterGameTickListener(_ => Sparks(), 150);
        }

        public static string Next(string look)
        {
            int i = Array.IndexOf(Looks, (look ?? "server").ToLowerInvariant());
            return Looks[(i + 1) % Looks.Length];
        }

        /// <summary>The look the server gave the wand, read from the item it sent: staff, axe or vanilla.</summary>
        public static string ServerLook(CollectibleObject item)
        {
            string b = (item as Item)?.Shape?.Base?.Path ?? "";
            return b.Contains("walkingstick") ? "staff" : b.Contains("axe") ? "axe" : "vanilla";
        }

        /// <summary>What this player sees: their own choice, or the server's.</summary>
        public string Effective(CollectibleObject item)
        {
            string mine = (sys.Cfg.WandLook ?? "server").ToLowerInvariant();
            return mine == "staff" || mine == "axe" || mine == "vanilla" ? mine : ServerLook(item);
        }

        void Attach()
        {
            int n = 0;
            foreach (var item in capi.World.Items)
            {
                if (item?.Code == null || item.Class != "ItemMagicWand") continue;
                if (item.CollectibleBehaviors.Any(b => b is WandLookBehavior)) continue;
                item.CollectibleBehaviors = item.CollectibleBehaviors.Append(new WandLookBehavior(item, this)).ToArray();
                n++;
            }
            Refresh();
            capi.Logger.Notification("[vawecui] Wand look: {0} (server: {1}), on {2} wand item(s)", sys.Cfg.WandLook, ServerLook(capi.World.Items.FirstOrDefault(i => i?.Class == "ItemMagicWand")), n);
        }

        /// <summary>Held light follows the look (the gem glows), for this player only.</summary>
        public void Refresh()
        {
            foreach (var item in capi.World.Items)
            {
                if (item?.Code == null || item.Class != "ItemMagicWand") continue;
                bool staff = Effective(item) == "staff";
                if (staff && ServerLook(item) != "staff") item.LightHsv = new byte[] { 34, 7, 10 };
                else if (!staff && ServerLook(item) != "staff") item.LightHsv = null;
            }
        }

        // ------------------------------------------------------------------ drawing

        static ModelTransform T(float tx, float ty, float tz, float rx, float ry, float rz, float ox, float oy, float oz, float s)
        {
            var t = new ModelTransform { Translation = new FastVec3f(tx, ty, tz), Rotation = new FastVec3f(rx, ry, rz), Origin = new FastVec3f(ox, oy, oz) };
            t.Scale = s;
            return t;
        }

        // The staff model is turned to lie along +x like the axe, so these match the server's transforms (tuned for the axe's grip)
        static readonly ModelTransform StaffGui = T(0, 0, 0, -89, 41, 33, 0.4f, 0, 0.45f, 1.45f);
        static readonly ModelTransform StaffGround = T(0, 0, 0, 0, 0, 0, 0.5f, 0, 0.5f, 2.0f);
        static readonly ModelTransform StaffTp = T(-0.45f, 0.03f, -0.66f, 90, 0, 0, 0.5f, 0, 0.5f, 0.8f);
        static readonly ModelTransform VanillaGui = T(0, 0, 0, -6, 30, -42, 0.7f, 0, 0.3f, 1.6f);
        static readonly ModelTransform VanillaTp = T(-1.5f, 0.2f, -1.1f, 0, -17, 18, 0.5f, 0, 0.5f, 0.49f);
        static readonly ModelTransform VanillaGround = T(0, 0, 0, 90, 0, 0, 0.5f, 0.5f, 0.5299f, 2);

        public void BeforeRender(CollectibleObject item, EnumItemRenderTarget target, ref ItemRenderInfo info)
        {
            string look = Effective(item);
            string server = ServerLook(item);
            if (look == "staff")
            {
                var mr = StaffMesh();
                if (mr == null) return; // could not build it: keep what the server sent
                info.ModelRef = mr;
                info.Transform = target switch { EnumItemRenderTarget.Gui => StaffGui, EnumItemRenderTarget.Ground => StaffGround, EnumItemRenderTarget.HandTp or EnumItemRenderTarget.HandTpOff => StaffTp, _ => info.Transform };
                return;
            }
            if (look == server) return;
            if (look == "axe")
            {
                var axe = capi.World.GetItem(new AssetLocation("vawewand:therealwand"));
                if (axe == null) return;
                info.ModelRef = capi.TesselatorManager.GetDefaultItemMeshRef(axe);
                info.Transform = target switch { EnumItemRenderTarget.Gui => axe.GuiTransform, EnumItemRenderTarget.Ground => axe.GroundTransform, EnumItemRenderTarget.HandTp or EnumItemRenderTarget.HandTpOff => axe.TpHandTransform, _ => info.Transform } ?? info.Transform;
            }
            else if (look == "vanilla")
            {
                var mr = VanillaMesh();
                if (mr == null) return;
                info.ModelRef = mr;
                info.Transform = target switch { EnumItemRenderTarget.Gui => VanillaGui, EnumItemRenderTarget.Ground => VanillaGround, EnumItemRenderTarget.HandTp or EnumItemRenderTarget.HandTpOff => VanillaTp, _ => info.Transform };
            }
        }

        MultiTextureMeshRef StaffMesh()
        {
            if (staffRef != null || staffFailed) return staffRef;
            try
            {
                var mesh = Tesselate(new AssetLocation("vawecui:shapes/item/wizardstaff.json"));
                // Lay it along +x with the gem at +x (like the axe), then put the leather grip where a hand holds the axe
                mesh.Rotate(new Vec3f(0.5f, 0.5f, 0.5f), 0, 0, -GameMath.PIHALF);
                mesh.Translate(4.5f / 16f, -7.2f / 16f, -1.3f / 16f);
                mesh.Scale(new Vec3f(1f / 16f, 0.75f / 16f, 6.8f / 16f), 0.85f, 0.85f, 0.85f); // about the grip: a staff about as tall as you
                // (same length as the server's staff, so the same transforms fit)
                staffRef = capi.Render.UploadMultiTextureMesh(mesh);
            }
            catch (Exception e) { staffFailed = true; capi.Logger.Warning("[vawecui] Could not build the wizard staff model: " + e.Message); }
            return staffRef;
        }

        MultiTextureMeshRef VanillaMesh()
        {
            if (vanillaRef != null || vanillaFailed) return vanillaRef;
            try { vanillaRef = capi.Render.UploadMultiTextureMesh(Tesselate(new AssetLocation("game:shapes/item/tool/wand.json"))); }
            catch (Exception e) { vanillaFailed = true; capi.Logger.Warning("[vawecui] Could not build the vanilla wand model: " + e.Message); }
            return vanillaRef;
        }

        MeshData Tesselate(AssetLocation shapeLoc)
        {
            var asset = capi.Assets.TryGet(shapeLoc) ?? throw new Exception(shapeLoc + " not found");
            var shape = asset.ToObject<VShape>();
            capi.Tesselator.TesselateShape("vawecui wand", shape, out MeshData mesh, new TexSource(capi, shape));
            return mesh;
        }

        /// <summary>Textures for our own shapes, put into the item texture atlas on first use.</summary>
        class TexSource : ITexPositionSource
        {
            readonly ICoreClientAPI capi;
            readonly VShape shape;
            public TexSource(ICoreClientAPI capi, VShape shape) { this.capi = capi; this.shape = shape; }
            public Size2i AtlasSize => capi.ItemTextureAtlas.Size;
            public TextureAtlasPosition this[string code]
            {
                get
                {
                    if (shape.Textures == null || !shape.Textures.TryGetValue(code, out AssetLocation loc)) return capi.ItemTextureAtlas.UnknownTexturePosition;
                    capi.ItemTextureAtlas.GetOrInsertTexture(loc, out _, out TextureAtlasPosition pos, () =>
                    {
                        var tex = capi.Assets.TryGet(loc.Clone().WithPathPrefixOnce("textures/").WithPathAppendixOnce(".png"));
                        return tex?.ToBitmap(capi);
                    });
                    return pos ?? capi.ItemTextureAtlas.UnknownTexturePosition;
                }
            }
        }

        // ------------------------------------------------------------------ sparks (only when the server does not already send them)

        void Sparks()
        {
            if (capi.World?.AllOnlinePlayers == null) return;
            foreach (var p in capi.World.AllOnlinePlayers)
            {
                var e = p?.Entity;
                var item = p?.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible;
                if (e == null || item == null || item.Class != "ItemMagicWand") continue;
                if (Effective(item) != "staff" || ServerLook(item) == "staff") continue; // the server sends its own sparks
                if (rand.NextDouble() < 0.35) continue;
                var pos = e.Pos;
                var view = pos.GetViewVector();
                double fx = view.X, fz = view.Z, len = Math.Sqrt(fx * fx + fz * fz);
                if (len < 1e-4) { fx = 0; fz = 1; len = 1; }
                fx /= len; fz /= len;
                var at = new Vec3d(pos.X - fz * 0.38 + fx * 0.3, pos.Y + (e.Controls.Sneak ? 1.55 : 1.85), pos.Z + fx * 0.38 + fz * 0.3);
                sparks ??= new SimpleParticleProperties
                {
                    MinQuantity = 1, AddQuantity = 2, LifeLength = 0.6f, addLifeLength = 0.5f, GravityEffect = -0.03f,
                    MinSize = 0.15f, MaxSize = 0.35f, ParticleModel = EnumParticleModel.Quad, VertexFlags = 255,
                    WithTerrainCollision = false, SelfPropelled = true,
                    MinVelocity = new Vec3f(-0.25f, -0.1f, -0.25f), AddVelocity = new Vec3f(0.5f, 0.45f, 0.5f),
                    SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -0.3f),
                    OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -200f),
                };
                sparks.Color = ColorUtil.ToRgba(230, 90 + rand.Next(80), 170 + rand.Next(70), 255);
                sparks.MinPos = at.AddCopy(-0.12, -0.12, -0.12);
                sparks.AddPos = new Vec3d(0.24, 0.24, 0.24);
                capi.World.SpawnParticles(sparks);
            }
        }

        public void Dispose()
        {
            staffRef?.Dispose(); staffRef = null;
            vanillaRef?.Dispose(); vanillaRef = null;
        }
    }

    /// <summary>Added on this computer to the magic wand items, to draw and name them in the chosen look.</summary>
    public class WandLookBehavior : CollectibleBehavior
    {
        readonly WandLook look;
        public WandLookBehavior(CollectibleObject item, WandLook look) : base(item) { this.look = look; }

        public override void OnBeforeRender(ICoreClientAPI capi, ItemStack itemstack, EnumItemRenderTarget target, ref ItemRenderInfo renderinfo)
            => look.BeforeRender(collObj, target, ref renderinfo);

        public override void GetHeldItemName(StringBuilder sb, ItemStack itemStack)
        {
            switch (look.Effective(collObj))
            {
                case "staff": sb.Clear().Append("Wizard Staff"); break;
                case "axe": sb.Clear().Append("Legendary Builder's Axe of Nostalgia"); break;
            }
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            switch (look.Effective(collObj))
            {
                case "staff": dsc.AppendLine().AppendLine("<font color=\"#7fb2ff\">A gnarled staff of old oak. A blue gem hums in its claws.</font>").AppendLine("<i>" + WandLook.Flavor + "</i>"); break;
                case "axe": dsc.AppendLine().AppendLine("<font color=\"#ff8000\">Legendary Wooden Axe</font>").AppendLine("<i>It chops nothing. It builds everything.</i>"); break;
            }
            dsc.AppendLine("Works like the WorldEdit magic wand.");
        }
    }
}
