using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// Shapes other mods add to VAWE. They run as normal VAWE fill jobs: in pieces, with preview, undo,
    /// masks, block mixes and carrying on after a restart.
    ///
    /// No reference to VAWE is needed. In StartServerSide (or later), a mod takes the registration function from
    /// <c>api.ObjectCache["vawe:registerShape"]</c> (an <c>Action&lt;IDictionary&lt;string, object&gt;&gt;</c>, there only when VAWE is
    /// installed) and calls it with:
    /// <list type="bullet">
    /// <item><c>name</c> (string): the subcommand, e.g. "oct" gives /vawe oct</item>
    /// <item><c>help</c> (string): one line for /vawe help and the CUI wizard</item>
    /// <item><c>args</c> (string[]): the whole-number arguments after the blocks, e.g. {"radius", "height", "thickness?"}; a trailing ? marks an optional one (at most two)</item>
    /// <item><c>bounds</c> (Func&lt;int[], int[]&gt;): numbers -> box x1 y1 z1 x2 y2 z2 as offsets from the centre, inclusive; null for bad numbers</item>
    /// <item><c>classify</c> (Func&lt;int[], Func&lt;int, int, int, int&gt;&gt;): numbers -> a function of the offset dx dy dz giving
    ///   0 = not in the shape, 1 = a plain block, 2 or more = a spot the mod finishes itself</item>
    /// <item><c>finish</c> (optional, Func&lt;int, Block, object[]&gt;): spot code and the block the player's mix picked -> null to place that
    ///   block, or { Block toPlace, Action&lt;BlockEntity&gt; afterPlaced (may be null) }. Skipped when the player adds -stepped.</item>
    /// </list>
    /// The shape is centred on the player (or on the x y z given after the numbers); the centre is the bottom-middle block.
    /// </summary>
    public partial class VaweSystem
    {
        public const string RegisterShapeKey = "vawe:registerShape";

        public class ExternalShape
        {
            public string Name, Help, Mod;
            public string[] Args;
            public System.Func<int[], int[]> Bounds;
            public System.Func<int[], System.Func<int, int, int, int>> Classify;
            public System.Func<int, Block, object[]> Finish;
            public int Required => Args.Count(a => !a.EndsWith("?"));
            public int Optional => Args.Count(a => a.EndsWith("?"));
            public string Usage => $"/vawe {Name} <blocks> " + string.Join(" ", Args.Select(a => a.EndsWith("?") ? $"[{a.TrimEnd('?')}]" : $"<{a}>")) + " [x y z] [-stepped]";
        }

        internal readonly Dictionary<string, ExternalShape> externalShapes = new Dictionary<string, ExternalShape>(StringComparer.OrdinalIgnoreCase);
        readonly List<(BlockPos pos, System.Action<BlockEntity> act)> afterPlaced = new List<(BlockPos, System.Action<BlockEntity>)>();

        /// <summary>The shapes other mods added, for the CUI wizard: "name|usage|help".</summary>
        internal List<string> ExternalShapeLines() => externalShapes.Values.Select(s => $"{s.Name}|{s.Usage}|{s.Help}").ToList();

        readonly List<IDictionary<string, object>> pendingShapes = new List<IDictionary<string, object>>();
        bool shapesOpen;

        /// <summary>Offered in Start, so every mod finds it in its StartServerSide whatever the load order; added once VAWE's commands exist.</summary>
        public override void Start(ICoreAPI api)
        {
            base.Start(api);
            if (api.Side == EnumAppSide.Server)
                api.ObjectCache[RegisterShapeKey] = (System.Action<IDictionary<string, object>>)(d => { if (shapesOpen) RegisterExternalShape(d); else pendingShapes.Add(d); });
        }

        void OpenShapeApi()
        {
            shapesOpen = true;
            foreach (var d in pendingShapes) RegisterExternalShape(d);
            pendingShapes.Clear();
        }

        void RegisterExternalShape(IDictionary<string, object> d)
        {
            T Get<T>(string k) where T : class => d.TryGetValue(k, out var v) ? v as T : null;
            var s = new ExternalShape
            {
                Name = Get<string>("name"),
                Help = Get<string>("help") ?? "",
                Mod = Get<string>("mod") ?? "another mod",
                Args = Get<string[]>("args") ?? new string[0],
                Bounds = Get<System.Func<int[], int[]>>("bounds"),
                Classify = Get<System.Func<int[], System.Func<int, int, int, int>>>("classify"),
                Finish = Get<System.Func<int, Block, object[]>>("finish"),
            };
            if (string.IsNullOrWhiteSpace(s.Name) || s.Name.Contains(' ') || s.Bounds == null || s.Classify == null || s.Optional > 2)
            {
                sapi.Logger.Warning($"[vawe] A shape from {s.Mod} was not added: it needs a one-word name, bounds and classify (and at most two optional numbers).");
                return;
            }
            bool fresh = !externalShapes.ContainsKey(s.Name);
            externalShapes[s.Name] = s;
            if (fresh)
            {
                var p = sapi.ChatCommands.Parsers;
                sapi.ChatCommands.Get("vawe")
                    .BeginSubCommand(s.Name.ToLowerInvariant())
                        .WithDescription(Plain(s.Help + " " + s.Usage))
                        .WithArgs(p.Word("blocks"), p.OptionalAll("numbers [x y z]"))
                        .HandleWith(Said(a => OnExternalShape(a, s.Name)))
                    .EndSubCommand();
            }
            sapi.Logger.Notification($"[vawe] Shape '{s.Name}' added by {s.Mod}.");
        }

        TextCommandResult OnExternalShape(TextCommandCallingArgs args, string name)
        {
            if (!externalShapes.TryGetValue(name, out var def)) return TextCommandResult.Error($"The {name} shape is gone (the mod that added it is not loaded).");
            var pattern = BlockPattern.Parse(sapi.World, (string)args[0], out string perr);
            if (pattern == null) return TextCommandResult.Error(perr);
            var t = args.Parsers[1].IsMissing ? new string[0] : ((string)args[1]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            bool plain = t.Any(w => w.Equals("-stepped", StringComparison.OrdinalIgnoreCase));
            t = t.Where(w => !w.Equals("-stepped", StringComparison.OrdinalIgnoreCase)).ToArray();
            if (!TakeFlags(ref t, out BlockMask smask, out _, out string ferr)) return TextCommandResult.Error(ferr);

            int need = def.Required;
            if (t.Length < need) return TextCommandResult.Error("Usage: " + def.Usage);
            int rest = t.Length - need;
            bool coords = rest >= 3;
            int opts = coords ? rest - 3 : rest;
            if (opts > def.Optional) return TextCommandResult.Error("Usage: " + def.Usage);
            var nums = new int[need + opts];
            for (int i = 0; i < nums.Length; i++)
                if (!int.TryParse(t[i], out nums[i]) || nums[i] < 1) return TextCommandResult.Error($"'{t[i]}' should be a whole number of 1 or more. Usage: {def.Usage}");

            BlockPos c;
            if (coords)
            {
                if (!Coords.TryParse(t, nums.Length, args.Caller.Pos, SpawnOffset(), out c, out string cerr)) return TextCommandResult.Error(cerr);
            }
            else
            {
                c = Dims.Flat(args.Caller.Pos?.AsBlockPos);
                if (c == null) return TextCommandResult.Error("From the console, add the centre: x y z.");
            }

            int[] box;
            System.Func<int, int, int, int> classify;
            try { box = def.Bounds(nums); classify = def.Classify(nums); }
            catch (Exception e) { sapi.Logger.Warning($"[vawe] Shape {name} failed: {e}"); return TextCommandResult.Error($"The {name} shape from {def.Mod} failed: {e.Message}"); }
            if (box == null || box.Length != 6 || classify == null) return TextCommandResult.Error($"Those numbers don't make a {name}. Usage: {def.Usage}");
            int maxSize = sapi.WorldManager.MapSizeY * 4;
            if (box.Any(v => Math.Abs(v) > maxSize)) return TextCommandResult.Error($"That is too big (max {maxSize}).");

            var shape = new Shape { Kind = ShapeKind.Custom, CX = c.X, CY = c.Y, CZ = c.Z, CustomName = name, Nums = nums, CustomBox = box, Classify = SafeClassify(classify, name), Plain = plain };
            string replay = $"{name} {pattern.Text} {string.Join(" ", nums)} =={c.X} =={c.Y} =={c.Z}" + (smask != null ? " m:" + smask.Text : "") + (plain ? " -stepped" : "");
            return QueueShape(args, shape, pattern, smask, replay, c);
        }

        /// <summary>A mod's classify function that throws counts as "outside" (logged once) instead of stopping the job.</summary>
        System.Func<int, int, int, int> SafeClassify(System.Func<int, int, int, int> f, string name)
        {
            bool told = false;
            return (x, y, z) =>
            {
                try { return f(x, y, z); }
                catch (Exception e) { if (!told) { told = true; sapi.Logger.Warning($"[vawe] Shape {name}: {e.Message}"); } return 0; }
            };
        }

        /// <summary>The block for one spot of a mod's shape: the mod may swap it (and set up its block entity after placing).</summary>
        Block FinishSpot(Shape shape, int code, Block picked, BlockPos pos)
        {
            if (code < 2 || shape.Plain || picked == null || picked.BlockId == 0 || picked.ForFluidsLayer) return picked;
            if (!externalShapes.TryGetValue(shape.CustomName, out var def) || def.Finish == null) return picked;
            try
            {
                var r = def.Finish(code, picked);
                if (r == null || r.Length == 0 || r[0] is not Block b) return picked;
                if (r.Length > 1 && r[1] is System.Action<BlockEntity> act) afterPlaced.Add((pos.Copy(), act));
                return b;
            }
            catch (Exception e) { sapi.Logger.Warning($"[vawe] Shape {shape.CustomName} finish failed at {pos}: {e.Message}"); return picked; }
        }

        /// <summary>After a piece is written: let the mods set up the block entities of the spots they finished.</summary>
        void RunAfterPlaced()
        {
            if (afterPlaced.Count == 0) return;
            foreach (var (pos, act) in afterPlaced)
            {
                try
                {
                    var be = sapi.World.BlockAccessor.GetBlockEntity(pos);
                    if (be == null) continue;
                    act(be);
                    be.MarkDirty(true);
                }
                catch (Exception e) { sapi.Logger.Warning($"[vawe] Shape block at {pos} not set up: {e.Message}"); }
            }
            afterPlaced.Clear();
        }

        /// <summary>Skin of a held mod shape for the CUI outline (offsets as x y z triplets), at most cap blocks; null if bigger.</summary>
        internal static List<int> CustomSkin(Shape s, int cap)
        {
            s.Bounds(out int x1, out int y1, out int z1, out int x2, out int y2, out int z2);
            if ((long)(x2 - x1 + 1) * (y2 - y1 + 1) * (z2 - z1 + 1) > 20_000_000) return null;
            var list = new List<int>();
            for (int x = x1; x <= x2; x++)
                for (int y = y1; y <= y2; y++)
                    for (int z = z1; z <= z2; z++)
                    {
                        if (!s.Contains(x, y, z)) continue;
                        if (s.Contains(x + 1, y, z) && s.Contains(x - 1, y, z) && s.Contains(x, y + 1, z) && s.Contains(x, y - 1, z) && s.Contains(x, y, z + 1) && s.Contains(x, y, z - 1)) continue;
                        list.Add(x - s.CX); list.Add(y - s.CY); list.Add(z - s.CZ);
                        if (list.Count > cap * 3) return null;
                    }
            return list;
        }
    }
}
