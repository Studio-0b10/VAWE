using System;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Easter egg. Since 1.6 VAWE is server-only, so instead of a new item that every player must install,
    /// the server gives the game's own WorldEdit magic wand a new look. Only the shape and textures change,
    /// and those are vanilla game files, so players need nothing installed.
    /// WandStyle in vawe.json picks the look: "axe" (the old wooden builder's axe), "staff" (a gnarled wizard
    /// staff with a glowing blue gem and sparks) or "vanilla" (the game's own wand).
    /// //therealwand (or /therealwand) hands out the magic wand. The old item vawewand:therealwand is kept
    /// so axes handed out by 1.3 to 1.5 stay valid (it gets the same look).
    /// Turn off with EnableTheRealWand in vawe.json (the wand then looks like normal).
    /// </summary>
    public partial class VaweSystem
    {
        static readonly AssetLocation TheRealWandCode = new AssetLocation("vawewand:therealwand");
        static readonly AssetLocation WizardStaffCode = new AssetLocation("vawewand:wizardstaff");

        static string WandStyleOf(VaweConfig c)
        {
            if (c != null && !c.EnableTheRealWand) return "vanilla";
            var s = (c?.WandStyle ?? "axe").Trim().ToLowerInvariant();
            return s == "staff" || s == "wizard" || s == "wizardstaff" ? "staff" : s == "vanilla" || s == "wand" || s == "off" ? "vanilla" : "axe";
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            VaweConfig c = null;
            try { c = api.LoadModConfig<VaweConfig>(ConfigFile); } catch { }
            string style = WandStyleOf(c);
            if (style == "vanilla") return;

            var sourceCode = style == "staff" ? WizardStaffCode : TheRealWandCode;
            var look = api.World.GetItem(sourceCode);
            if (look == null || look.Shape == null) return;
            int n = 0;
            foreach (var item in api.World.Items.Where(i => i != null && i.Code != null && i.Class == "ItemMagicWand" && !i.Code.Equals(sourceCode)))
            {
                item.Shape = look.Shape.Clone();
                item.Textures = look.Textures.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
                item.GuiTransform = look.GuiTransform?.Clone();
                item.GroundTransform = look.GroundTransform?.Clone();
                item.TpHandTransform = look.TpHandTransform?.Clone();
                item.FpHandTransform = look.FpHandTransform?.Clone();
                item.HeldTpHitAnimation = look.HeldTpHitAnimation;
                item.LightHsv = look.LightHsv;
                n++;
            }
            api.Logger.Notification("[vawe] The Real Wand: gave {0} magic wand item(s) the {1} look", n, style == "staff" ? "wizard staff" : "builder's axe");
        }

        /// <summary>The game's own magic wand (whatever it looks like), which every player's game knows.</summary>
        Item WandItem() => sapi.World.Items.FirstOrDefault(i => i?.Code != null && i.Class == "ItemMagicWand" && !i.Code.Equals(TheRealWandCode) && !i.Code.Equals(WizardStaffCode)) ?? sapi.World.GetItem(TheRealWandCode);

        void RegisterTheRealWand()
        {
            foreach (var name in new[] { "therealwand", "/therealwand" })
            {
                try
                {
                    sapi.ChatCommands.Create(name)
                        .WithDescription("It chops nothing. It builds everything.")
                        .RequiresPrivilege("worldedit")
                        .RequiresPlayer()
                        .HandleWith(args =>
                        {
                            var item = WandItem();
                            if (item == null) return TextCommandResult.Error("No magic wand item found in this game.");
                            var stack = new ItemStack(item);
                            if (!args.Caller.Player.InventoryManager.TryGiveItemstack(stack, true))
                                sapi.World.SpawnItemEntity(stack, args.Caller.Player.Entity.Pos.XYZ);
                            string how = cfg.SlashCommands ? " Left click marks one corner, right click the other." : " To mark an area: type .we (or press your WorldEdit key), pick the Select tool, then left and right click two corners.";
                            return WandStyleOf(cfg) switch
                            {
                                "staff" => TextCommandResult.Success("A gnarled wizard staff drops, its blue gem humming. Don't worry about the wooden axe, laddie. Grab the wizard staff and make some magic." + how),
                                "vanilla" => TextCommandResult.Success("A magic wand drops." + how),
                                _ => TextCommandResult.Success("A Legendary Builder's Axe of Nostalgia drops. You feel nostalgic." + how),
                            };
                        });
                }
                catch (Exception e) { sapi.Logger.Warning("[vawe] could not register /" + name + ": " + e.Message); }
            }
            if (WandStyleOf(cfg) == "staff") sapi.Event.RegisterGameTickListener(_ => StaffSparks(), 150);
        }

        SimpleParticleProperties sparkProps;
        readonly Random sparkRand = new Random();

        /// <summary>Small blue sparks around the gem of a held wizard staff. Spawned by the server, so players need nothing installed.</summary>
        void StaffSparks()
        {
            foreach (IServerPlayer p in sapi.World.AllOnlinePlayers)
            {
                if (p.ConnectionState != EnumClientState.Playing || p.Entity == null) continue;
                var held = p.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible;
                if (held == null || held.Class != "ItemMagicWand") continue;
                if (sparkRand.NextDouble() < 0.35) continue;
                var pos = p.Entity.Pos;
                var view = pos.GetViewVector();
                double fx = view.X, fz = view.Z, len = Math.Sqrt(fx * fx + fz * fz);
                if (len < 1e-4) { fx = 0; fz = 1; len = 1; }
                fx /= len; fz /= len;
                // right hand: right of the view direction, a little forward, gem about head height
                double rx = -fz, rz = fx;
                var at = new Vec3d(pos.X + rx * 0.38 + fx * 0.3, pos.Y + (p.Entity.Controls.Sneak ? 1.55 : 1.85), pos.Z + rz * 0.38 + fz * 0.3);
                sparkProps ??= new SimpleParticleProperties
                {
                    MinQuantity = 1,
                    AddQuantity = 2,
                    LifeLength = 0.6f,
                    addLifeLength = 0.5f,
                    GravityEffect = -0.03f,
                    MinSize = 0.15f,
                    MaxSize = 0.35f,
                    ParticleModel = EnumParticleModel.Quad,
                    VertexFlags = 255,
                    WithTerrainCollision = false,
                    SelfPropelled = true,
                    MinVelocity = new Vec3f(-0.25f, -0.1f, -0.25f),
                    AddVelocity = new Vec3f(0.5f, 0.45f, 0.5f),
                    SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -0.3f),
                    OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -200f),
                };
                sparkProps.Color = ColorUtil.ToRgba(230, 90 + sparkRand.Next(80), 170 + sparkRand.Next(70), 255);
                sparkProps.MinPos = at.AddCopy(-0.12, -0.12, -0.12);
                sparkProps.AddPos = new Vec3d(0.24, 0.24, 0.24);
                sapi.World.SpawnParticles(sparkProps);
            }
        }
    }
}
