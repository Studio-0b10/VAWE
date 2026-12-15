using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Easter egg (was the separate "VAWE The Real Wand" add-on, vawewand 1.0.0): a wooden builder's axe that
    /// works exactly like the WorldEdit magic wand. Typed as //therealwand (like //wand) or /therealwand.
    /// Not listed in /vawe help or the README command list. Turn off with EnableTheRealWand in vawe.json.
    /// The item keeps its old code, vawewand:therealwand, so axes already handed out stay valid.
    /// </summary>
    public partial class VaweSystem
    {
        static readonly AssetLocation TheRealWandCode = new AssetLocation("vawewand:therealwand");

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
                            var item = sapi.World.GetItem(TheRealWandCode);
                            if (item == null) return TextCommandResult.Error("The wand item is missing. Is VAWE 1.3 or newer installed on the client too?");
                            var stack = new ItemStack(item);
                            if (!args.Caller.Player.InventoryManager.TryGiveItemstack(stack, true))
                                sapi.World.SpawnItemEntity(stack, args.Caller.Player.Entity.Pos.XYZ);
                            return TextCommandResult.Success("A Legendary Builder's Axe of Nostalgia drops. You feel nostalgic.");
                        });
                }
                catch (System.Exception e) { sapi.Logger.Warning("[vawe] could not register /" + name + ": " + e.Message); }
            }
        }
    }
}
