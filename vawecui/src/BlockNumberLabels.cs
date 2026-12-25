using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace Vawe.Cui
{
    /// <summary>
    /// In Creative, a block's VAWE number on its tooltip and on the box at the top of the screen when you look at it.
    /// Hooked where the game puts those texts together, so blocks that write their own texts have it too.
    /// </summary>
    public class BlockNumberLabels
    {
        const string HarmonyId = "vawecui-numbers";
        static BlockNumberLabels active;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        Harmony harmony;
        int[] numbers = new int[0]; // two per block id: number (0 = air, -1 = none) and variant (0 = no variants)
        readonly Dictionary<(int id, string look), int> lookNumbers = new Dictionary<(int, string), int>();       // as they came: one block of the family
        readonly Dictionary<(int family, string look), int> lookByFamily = new Dictionary<(int, string), int>(); // by the family's own number, which can still change

        public BlockNumberLabels(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi; this.sys = sys;
            active = this;
            harmony = new Harmony(HarmonyId);
            Hook("tooltips", () => harmony.Patch(AccessTools.Method(typeof(ItemSlot), nameof(ItemSlot.GetStackDescription)), postfix: new HarmonyMethod(typeof(BlockNumberLabels), nameof(TooltipPostfix))));
            Hook("the look-at box", () => harmony.Patch(AccessTools.Method(AccessTools.TypeByName("Vintagestory.Client.NoObf.HudElementBlockAndEntityInfo"), "ComposeBlockInfoHud"), transpiler: new HarmonyMethod(typeof(BlockNumberLabels), nameof(LookAtTranspiler))));
        }

        void Hook(string what, Action patch)
        {
            try { patch(); } catch (Exception e) { capi.Logger.Warning($"[vawecui] No block numbers on {what}: {e.Message}"); }
        }

        public void Take(CuiNumbers p)
        {
            if (p.All != null)
            {
                using var z = new GZipStream(new MemoryStream(p.All), CompressionMode.Decompress);
                using var ms = new MemoryStream();
                z.CopyTo(ms);
                var all = new int[ms.Length / 4];
                Buffer.BlockCopy(ms.ToArray(), 0, all, 0, all.Length * 4);
                numbers = all;
            }
            for (int i = 0; i < Math.Min(p.Ids?.Count ?? 0, p.Numbers?.Count ?? 0); i++)
                if (p.Ids[i] >= 0 && p.Ids[i] * 2 < numbers.Length) numbers[p.Ids[i] * 2] = p.Numbers[i];
            if (p.All != null) lookNumbers.Clear();
            if (p.LookKeys?.Count > 0) Look.Keys = p.LookKeys.ToArray();
            for (int i = 0; i < Math.Min(p.LookIds?.Count ?? 0, Math.Min(p.Looks?.Count ?? 0, p.LookNumbers?.Count ?? 0)); i++) lookNumbers[(p.LookIds[i], p.Looks[i])] = p.LookNumbers[i];
            lookByFamily.Clear();
            foreach (var kv in lookNumbers)
                if (kv.Key.id > 0 && kv.Key.id * 2 < numbers.Length) lookByFamily[(numbers[kv.Key.id * 2], kv.Key.look)] = kv.Value;
        }

        /// <summary>The line for this block, or "" when there is nothing to show. saved: what the block or item keeps inside it.</summary>
        string Line(Block b, Func<ITreeAttribute> saved)
        {
            if (b == null || !sys.Cfg.BlockNumbers || b.BlockId <= 0 || b.BlockId * 2 + 1 >= numbers.Length || numbers[b.BlockId * 2] <= 0) return "";
            if (capi.World?.Player?.WorldData?.CurrentGameMode != EnumGameMode.Creative) return "";
            int variant = numbers[b.BlockId * 2 + 1];
            int number = numbers[b.BlockId * 2];
            if (lookByFamily.Count > 0 && Look.MayHave(b) && Look.Of(saved()) is string look && lookByFamily.TryGetValue((number, look), out int own)) number = own;
            return $"Block number <strong>{number:000}{(variant > 0 ? ":" + variant : "")}</strong>\n";
        }

        static void TooltipPostfix(ItemSlot __instance, ref string __result)
        {
            // in single player the server side of the game runs in here too, but it makes no tooltips
            if (active != null && __result != null) __result = active.Line(__instance.Itemstack?.Block, () => __instance.Itemstack.Attributes) + __result;
        }

        static string LookAtInfo(Block block, IWorldAccessor world, BlockPos pos, IPlayer player)
        {
            string text = block.GetPlacedBlockInfo(world, pos, player);
            string line = active?.Line(block, () => Look.TreeAt(world.BlockAccessor, pos, block)) ?? "";
            return line.Length == 0 ? text : string.IsNullOrEmpty(text) ? line.TrimEnd() : line + text;
        }

        static IEnumerable<CodeInstruction> LookAtTranspiler(IEnumerable<CodeInstruction> code)
        {
            var from = AccessTools.Method(typeof(Block), nameof(Block.GetPlacedBlockInfo));
            var to = AccessTools.Method(typeof(BlockNumberLabels), nameof(LookAtInfo));
            int n = 0;
            foreach (var c in code)
            {
                if (c.Calls(from)) { c.opcode = OpCodes.Call; c.operand = to; n++; }
                yield return c;
            }
            if (n == 0) throw new Exception("this game version builds it differently");
        }

        /// <summary>//blocklist: the file goes in this player's own WorldEdit folder, which the game can open from a chat link.</summary>
        public void SaveList(CuiBlockList p)
        {
            try
            {
                string name = "block-numbers-" + string.Concat((p.World ?? "world").Split(Path.GetInvalidFileNameChars())) + ".csv";
                string dir = capi.GetOrCreateDataPath("WorldEdit");
                using (var z = new GZipStream(new MemoryStream(p.Data), CompressionMode.Decompress))
                using (var f = File.Create(Path.Combine(dir, name))) z.CopyTo(f);
                capi.ShowChatMessage($"[VAWE] The numbers of all blocks are in {name}, in your WorldEdit folder. <a href=\"datafolder://worldedit\">Open the folder</a>");
            }
            catch (Exception e) { capi.ShowChatMessage("[VAWE] The block list could not be saved: " + e.Message); }
        }

        public void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (active == this) active = null;
        }
    }
}
