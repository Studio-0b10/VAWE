using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Easter egg. Since 1.6 VAWE is server-only, so instead of a new item that every player must install,
    /// the server gives the game's own WorldEdit magic wand the look of the old wooden builder's axe.
    /// Only the shape and textures change, and those are vanilla game files, so players need nothing installed.
    /// //therealwand (or /therealwand) hands out the magic wand. The old item vawewand:therealwand is kept
    /// so axes handed out by 1.3 to 1.5 stay valid (it gets the same look).
    /// Turn off with EnableTheRealWand in vawe.json (the wand then looks like normal).
    /// </summary>
    public partial class VaweSystem
    {
        static readonly AssetLocation TheRealWandCode = new AssetLocation("vawewand:therealwand");

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            VaweConfig c = null;
            try { c = api.LoadModConfig<VaweConfig>(ConfigFile); } catch { }
            if (c != null && !c.EnableTheRealWand) return;

            var axe = api.World.GetItem(TheRealWandCode);
            if (axe == null || axe.Shape == null) return;
            int n = 0;
            foreach (var item in api.World.Items.Where(i => i != null && i.Code != null && i.Class == "ItemMagicWand" && !i.Code.Equals(TheRealWandCode)))
            {
                item.Shape = axe.Shape.Clone();
                item.Textures = axe.Textures.ToDictionary(kv => kv.Key, kv => kv.Value.Clone());
                item.GuiTransform = axe.GuiTransform?.Clone();
                item.GroundTransform = axe.GroundTransform?.Clone();
                item.TpHandTransform = axe.TpHandTransform?.Clone();
                item.FpHandTransform = axe.FpHandTransform?.Clone();
                item.HeldTpHitAnimation = axe.HeldTpHitAnimation;
                n++;
            }
            api.Logger.Notification("[vawe] The Real Wand: gave {0} magic wand item(s) the builder's axe look", n);
        }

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
                            var item = sapi.World.Items.FirstOrDefault(i => i?.Code != null && i.Class == "ItemMagicWand" && !i.Code.Equals(TheRealWandCode))
                                       ?? sapi.World.GetItem(TheRealWandCode);
                            if (item == null) return TextCommandResult.Error("No magic wand item found in this game.");
                            var stack = new ItemStack(item);
                            if (!args.Caller.Player.InventoryManager.TryGiveItemstack(stack, true))
                                sapi.World.SpawnItemEntity(stack, args.Caller.Player.Entity.Pos.XYZ);
                            return TextCommandResult.Success("A Legendary Builder's Axe of Nostalgia drops. You feel nostalgic. To mark an area: type .we (or press your WorldEdit key), pick the Select tool, then left and right click two corners.");
                        });
                }
                catch (System.Exception e) { sapi.Logger.Warning("[vawe] could not register /" + name + ": " + e.Message); }
            }
        }
    }
}
