using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Vawe
{
    /// <summary>
    /// //brush: an item in hand becomes a brush, right click (or hold) paints where the player looks, up to BrushRange away.
    /// The server watches the right mouse button, so players need nothing installed. Every stroke is an ordinary small edit.
    /// </summary>
    public partial class VaweSystem
    {
        const double BrushRange = 200;

        class Brush
        {
            public string Kind;            // sphere, cylinder, smooth, raise, lower
            public string Pattern;
            public BlockMask Mask;         // //brush mask: only these blocks
            public BlockMask Ground;       // smooth: what counts as ground
            public double Radius;
            public int Height = 1, Times = 4;
            public bool Hollow, Round = true;
            public string Text => Kind + (Pattern != null ? " " + Short(Pattern) : "") + $" radius {Radius.ToString(CultureInfo.InvariantCulture)}" + (Kind == "cylinder" ? $" height {Height}" : Kind == "smooth" ? $", {Times} times" : "");
        }

        class BrushHand { public Dictionary<string, Brush> ByItem = new Dictionary<string, Brush>(); public bool Down; public double NextMs; }
        readonly Dictionary<string, BrushHand> brushHands = new Dictionary<string, BrushHand>();

        void StartBrushes()
        {
            sapi.Event.RegisterGameTickListener(_ => BrushTick(), 50);
            sapi.Event.PlayerDisconnect += p => { if (brushHands.TryGetValue(p.PlayerUID, out var h)) h.Down = false; };
        }

        void AddBrushCommands()
        {
            Add("brush br", "sphere|cylinder|smooth|raise|lower|size|mask|material|none ...", "Turn the item in your hand into a brush. //brush alone explains each one.", "h", OnBrush, true);
        }

        const string BrushHelp = "Hold an item (not a block, not the wand) and type:\n//brush sphere [-h] <pattern> [radius]\n//brush cylinder [-h] <pattern> [radius] [height]\n//brush smooth [radius] [times] [mask]\n//brush raise [radius]  and  //brush lower [radius]\n//brush size <radius>, //brush mask [mask], //brush material <pattern> change it, //brush none takes it off.\nThen right click where you look.";

        TextCommandResult OnBrush(TextCommandCallingArgs a, SlashArgs w)
        {
            if (w.Count == 0) return Ok(BrushHelp);
            var pl = a.Caller.Player as IServerPlayer;
            var held = pl.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible;
            string kind = w[0].ToLowerInvariant();
            if (held == null) return No("Hold an item first: it becomes the brush.");
            if (held is Block) return No("Hold an item, not a block (a stick will do).");
            if (held.Class == "ItemMagicWand") return No("The wand marks areas. Hold another item for the brush.");
            if (!brushHands.TryGetValue(pl.PlayerUID, out var hand)) brushHands[pl.PlayerUID] = hand = new BrushHand();
            string item = held.Code.ToString();
            var args = w.Words.Skip(1).ToList();
            if (kind is "none" or "off" or "unbind") return Ok(hand.ByItem.Remove(item) ? "This item is no brush any more." : "This item was no brush.");
            if (kind is "size" or "mask" or "material" or "mat" or "pattern") return ChangeBrush(a, kind, args);

            var b = new Brush { Radius = 2, Hollow = w.Has('h') };
            int most = Unlimited(a.Caller) ? cfg.MaxBrushRadiusAdmin : cfg.MaxBrushRadius;
            string e;
            switch (kind)
            {
                case "sphere": case "s": case "ball":
                case "cylinder": case "cyl": case "c":
                    b.Kind = kind[0] == 'c' ? "cylinder" : "sphere";
                    if (args.Count == 0 || args.Count > (b.Kind == "sphere" ? 2 : 3)) return No($"Usage: //brush {b.Kind} [-h] <pattern> [radius]" + (b.Kind == "cylinder" ? " [height]" : ""));
                    var p = Pattern(a, args[0], out var err);
                    if (p == null) return err;
                    b.Pattern = p;
                    args.RemoveAt(0);
                    break;
                case "smooth": b.Kind = "smooth"; break;
                case "raise": case "lower":
                    b.Kind = kind; b.Radius = 5; b.Times = 1;
                    if (args.Count > 0 && !char.IsDigit(args[0][0]))
                    {
                        if (args[0].ToLowerInvariant() is "square" or "cuboid" or "cube" or "box") b.Round = false;
                        else if (args[0].ToLowerInvariant() is not ("cylinder" or "cyl" or "c" or "sphere" or "s")) return No("The shape can be cyl or cuboid.");
                        args.RemoveAt(0);
                    }
                    break;
                default: return No($"No brush called '{w[0]}'.\n{BrushHelp}");
            }
            if (args.Count > 0)
            {
                if (!double.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double r) || !(r >= 0)) return No($"'{args[0]}' is not a radius.");
                b.Radius = r;
            }
            if (b.Radius > most) return No($"Brushes can have a radius of at most {most}.");
            if (args.Count > 1)
            {
                if (!Int(args[1], out int n) || n < 1 || n > (b.Kind == "smooth" ? 20 : 256)) return No($"'{args[1]}' is out of range.");
                if (b.Kind == "smooth") b.Times = n; else b.Height = n;
            }
            if (b.Kind == "smooth" && args.Count > 2 && (b.Ground = MaskOf(pl, string.Join(" ", args.Skip(2)), out e)) == null) return No(e);
            hand.ByItem[item] = b;
            return Ok($"{Capital(held.GetHeldItemName(new ItemStack(held)))} is now a brush: {b.Text}. Right click where you look. //brush none takes it off.");
        }

        TextCommandResult ChangeBrush(TextCommandCallingArgs a, string what, List<string> args)
        {
            var pl = a.Caller.Player as IServerPlayer;
            var b = BrushOf(pl);
            if (b == null) return No("The item in your hand is no brush. Type //brush for the list.");
            if (what == "mask")
            {
                if (args.Count == 0) { b.Mask = null; return Ok("Brush mask off."); }
                var m = MaskOf(pl, string.Join(" ", args), out string e);
                if (m == null) return No(e);
                b.Mask = m;
                return Ok("This brush only touches: " + m.Text);
            }
            if (args.Count != 1) return No($"Usage: //brush {what} <{(what == "size" ? "radius" : "pattern")}>");
            if (what == "size")
            {
                int most = Unlimited(a.Caller) ? cfg.MaxBrushRadiusAdmin : cfg.MaxBrushRadius;
                if (!double.TryParse(args[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double r) || !(r >= 0) || r > most) return No($"A radius from 0 to {most}.");
                b.Radius = r;
            }
            else
            {
                if (b.Pattern == null) return No("This brush has no blocks of its own.");
                var p = Pattern(a, args[0], out var err);
                if (p == null) return err;
                b.Pattern = p;
            }
            return Ok("Brush: " + b.Text);
        }

        Brush BrushOf(IServerPlayer pl)
        {
            if (pl == null || !brushHands.TryGetValue(pl.PlayerUID, out var h)) return null;
            var held = pl.InventoryManager?.ActiveHotbarSlot?.Itemstack?.Collectible;
            return held?.Code != null && h.ByItem.TryGetValue(held.Code.ToString(), out var b) ? b : null;
        }

        void BrushTick()
        {
            if (brushHands.Count == 0) return;
            double now = sapi.World.ElapsedMilliseconds;
            foreach (var kv in brushHands)
            {
                var hand = kv.Value;
                if (hand.ByItem.Count == 0 || sapi.World.PlayerByUid(kv.Key) is not IServerPlayer pl || pl.ConnectionState != EnumClientState.Playing || pl.Entity == null) continue;
                bool down = pl.Entity.Controls.RightMouseDown;
                bool stroke = down && (!hand.Down || now >= hand.NextMs);
                hand.Down = down;
                if (!stroke) continue;
                var b = BrushOf(pl);
                if (b == null || !pl.HasPrivilege(cfg.RequiredPrivilege)) continue;
                hand.NextMs = now + 250;
                try { Stroke(pl, b); } catch (Exception e) { sapi.Logger.Error("[vawe] brush: " + e); }
            }
        }

        /// <summary>One dab of the brush. Strokes that pile up faster than they go in are skipped.</summary>
        void Stroke(IServerPlayer pl, Brush b)
        {
            if (queue.Count(j => j.Brush && j.OwnerUid == pl.PlayerUID) >= 2) return;
            var at = LookedAt(pl, BrushRange);
            if (at == null) return;
            var args = new TextCommandCallingArgs { Caller = new Caller { Player = pl, Type = EnumCallerType.Player, Pos = pl.Entity.Pos.XYZ, Entity = pl.Entity } };
            int first = nextJobId, r = (int)Math.Ceiling(b.Radius);
            limitFree++;
            try
            {
                switch (b.Kind)
                {
                    case "sphere":
                    case "cylinder":
                        {
                            bool ball = b.Kind == "sphere";
                            var shape = new Shape { Kind = ball ? ShapeKind.Sphere : ShapeKind.Cylinder, CX = at.X, CY = at.Y, CZ = at.Z, Radius = r, Height = ball ? 0 : b.Height, Thickness = b.Hollow && r > 0 ? 1 : 0 };
                            if (b.Radius != r) shape.RX = shape.RY = shape.RZ = Math.Max(b.Radius, 0.01);
                            QueueShape(args, shape, BlockPattern.Parse(sapi.World, b.Pattern, out _), b.Mask, null, at);
                            break;
                        }
                    case "smooth":
                        QueuePlan(args, "smooth brush", j => PlanSmooth(j, Region.Box(new BlockPos(at.X - r, Math.Max(Dims.Base(at.Y), at.Y - r), at.Z - r, 0), new BlockPos(at.X + r, Math.Min(Dims.Base(at.Y) + sapi.WorldManager.MapSizeY - 1, at.Y + r), at.Z + r, 0)), b.Times, b.Ground));
                        break;
                    default:
                        QueuePlan(args, b.Kind + " brush", j => PlanRaise(j, at, b));
                        break;
                }
            }
            finally { limitFree--; }
            foreach (var j in queue.Where(j => j.Id >= first))
            {
                j.Slash = j.Silent = j.Brush = true;
                j.Replay = null;
                j.HoldChecked = true; // a brush never waits for /vawe confirm
                if (j.PlanCells != null) j.Mask = BlockMask.And(b.Mask, j.Mask);
            }
        }

        /// <summary>The ground under the brush goes up (or down) by one block, keeping its top layer and the plants on it.</summary>
        IEnumerable<bool> PlanRaise(Job job, BlockPos at, Brush b)
        {
            int r = (int)Math.Ceiling(b.Radius);
            while (!AreaReady(at.X - r, at.Z - r, at.X + r, at.Z + r, at.Y)) yield return false;
            int lo = Dims.Base(at.Y), hi = lo + sapi.WorldManager.MapSizeY - 2;
            var area = Region.Box(new BlockPos(at.X - r, Math.Max(lo, at.Y - r - 4), at.Z - r, 0), new BlockPos(at.X + r, Math.Min(hi, at.Y + r + 4), at.Z + r, 0));
            for (int x = at.X - r; x <= at.X + r; x++)
                for (int z = at.Z - r; z <= at.Z + r; z++)
                {
                    if (b.Round && (double)(x - at.X) * (x - at.X) + (double)(z - at.Z) * (z - at.Z) > (b.Radius + 0.5) * (b.Radius + 0.5)) continue;
                    int y = area.Max.Y;
                    while (y >= area.Min.Y && !IsGround(SolidAt(x, y, z))) y--;
                    if (y < area.Min.Y || y == area.Max.Y || y <= lo) continue;
                    if (b.Kind == "raise") Lift(job, x, y, z);
                    else MoveColumn(job, Region.Box(new BlockPos(x, y - 1, z, 0), new BlockPos(x, y, z, 0)), x, z, y, y - 1);
                }
            yield return true;
        }

        void Lift(Job job, int x, int y, int z)
        {
            var top = SolidAt(x, y, z);
            var below = SolidAt(x, y - 1, z);
            if (!string.IsNullOrEmpty(top.EntityClass)) return;
            var plants = new List<Block>();
            for (int i = 1; i <= 3; i++) { var p = SolidAt(x, y + i, z); if (p.BlockId == 0 || !IsPlantLike(p) || p.BlockMaterial == EnumBlockMaterial.Leaves) break; plants.Add(p); }
            if (IsGround(below) && string.IsNullOrEmpty(below.EntityClass)) Plan(job, x, y, z, below.BlockId, 0);
            Plan(job, x, y + 1, z, top.BlockId, 0);
            for (int i = 0; i < plants.Count; i++) if (SolidAt(x, y + 2 + i, z).BlockId == 0 || i + 1 < plants.Count) Plan(job, x, y + 2 + i, z, plants[i].BlockId, -1);
        }
    }
}
