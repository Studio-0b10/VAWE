using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace VaweWand
{
    /// <summary>Gives the wooden builder's axe. Typed as //therealwand (like //wand) or /therealwand.</summary>
    public class WandSystem : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI sapi)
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
                            var item = sapi.World.GetItem(new AssetLocation("vawewand:therealwand"));
                            if (item == null) return TextCommandResult.Error("The wand item is missing. Is the VAWE wand mod installed on the client too?");
                            var stack = new ItemStack(item);
                            if (!args.Caller.Player.InventoryManager.TryGiveItemstack(stack, true))
                                sapi.World.SpawnItemEntity(stack, args.Caller.Player.Entity.Pos.XYZ);
                            return TextCommandResult.Success("A Legendary Builder's Axe of Nostalgia drops. You feel nostalgic.");
                        });
                }
                catch (System.Exception e) { sapi.Logger.Warning("[vawewand] could not register /" + name + ": " + e.Message); }
            }
        }
    }
}
