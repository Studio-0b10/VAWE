using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Optional link to Manifold (the library for extra worlds on one save, used by DonJon's Realms and others).
    /// VAWE never needs it and does not reference it: everything goes through reflection, and if Manifold is not
    /// installed (or its API changes) VAWE carries on with the game's own calls. With it, VAWE asks Manifold to make
    /// the chunk columns of its worlds (its own generator: flat ground, void, ...) and can name the worlds.
    /// </summary>
    public class ManifoldLink
    {
        readonly ICoreServerAPI sapi;
        object server;          // IManifoldServer
        object registry;        // IDimensionRegistry
        MethodInfo generate, byId;
        bool tried;
        public string Problem;

        public ManifoldLink(ICoreServerAPI sapi) { this.sapi = sapi; }

        public bool Present => Connect();

        bool Connect()
        {
            if (tried) return server != null;
            tried = true;
            try
            {
                if (!sapi.ModLoader.IsModEnabled("manifold")) return false;
                var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Manifold");
                var ext = asm?.GetType("Manifold.Api.Server.CoreServerApiExtensions");
                var get = ext?.GetMethods(BindingFlags.Public | BindingFlags.Static).FirstOrDefault(m => m.Name == "GetManifoldServer" && m.GetParameters().Length == 1);
                if (get == null) { Problem = "Manifold's API was not found"; return false; }
                server = get.Invoke(null, new object[] { sapi });
                // Manifold implements some of these explicitly (GetByInternalId), so look them up on its public interfaces
                var iServer = asm.GetType("Manifold.Api.Server.IManifoldServer");
                var iRegistry = asm.GetType("Manifold.Api.Server.IDimensionRegistry");
                registry = server == null ? null : iServer?.GetProperty("Registry")?.GetValue(server);
                generate = iServer?.GetMethod("GenerateRegion", new[] { typeof(AssetLocation), typeof(BlockPos) });
                byId = iRegistry?.GetMethod("GetByInternalId", new[] { typeof(int) });
                if (server == null || generate == null || byId == null) { Problem = "Manifold's API has changed"; server = null; return false; }
                sapi.Logger.Notification("[vawe] Manifold found: VAWE works in its worlds too.");
                return true;
            }
            catch (Exception e) { Problem = e.Message; server = null; return false; }
            finally { if (Problem != null) sapi.Logger.Notification("[vawe] Manifold link off (" + Problem + "); other worlds use the game's own chunk loading."); }
        }

        /// <summary>Manifold's code for one of its worlds, or null.</summary>
        AssetLocation Code(int dim)
        {
            if (!Connect()) return null;
            try
            {
                var d = byId.Invoke(registry, new object[] { dim });
                return d?.GetType().GetProperty("Code")?.GetValue(d) as AssetLocation;
            }
            catch { return null; }
        }

        /// <summary>The world's name for messages ("djrealms:build"), or null when Manifold does not know it.</summary>
        public string Name(int dim) => Code(dim)?.ToString();

        /// <summary>Asks Manifold to make (or load) one chunk column of its world. False when Manifold is not there or does not own that world.</summary>
        public bool TryGenerate(int dim, int cx, int cz)
        {
            var code = Code(dim);
            if (code == null) return false;
            try { generate.Invoke(server, new object[] { code, new BlockPos(cx * 32 + 16, 0, cz * 32 + 16, 0) }); return true; }
            catch (Exception e) { sapi.Logger.Warning($"[vawe] Manifold could not make chunk column {cx},{cz} of {code}: {(e.InnerException ?? e).Message}"); return false; }
        }
    }
}
