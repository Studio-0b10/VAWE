using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Vawe
{
    /// <summary>
    /// Turns blocks over for //flip and mirror:x|y|z. The game's own answer comes first, but it has gaps: fences, gates and
    /// corner pieces keep their old side, stairs and slabs under snow don't turn over, a coating on a wall ends up on the
    /// ground, and doors, trapdoors and everything placed at an angle ignore a mirror. The right piece is then the
    /// one of the same block (see BlockNumbers) whose boxes are the mirror image. What has no such piece stays as it is.
    /// </summary>
    public static class Mirrors
    {
        static readonly ConcurrentDictionary<(IWorldAccessor, int, EnumAxis), Block> known = new ConcurrentDictionary<(IWorldAccessor, int, EnumAxis), Block>();

        /// <summary>Codes of blocks that have no upside down piece (KeepUpright in vawe.json).</summary>
        public static string[] KeepUpright = Array.Empty<string>();

        public static void Forget() => known.Clear();

        /// <summary>The block that is this one's mirror image, or the block itself. Safe off the main thread.</summary>
        public static Block Of(IWorldAccessor world, Block b, EnumAxis axis) =>
            b?.Code == null || b.BlockId == 0 ? b : known.GetOrAdd((world, b.BlockId, axis), _ => Find(world, b, axis));

        /// <summary>The block turned clockwise, or the block itself.</summary>
        public static Block Turned(IWorldAccessor world, Block b, int degrees) => Ask(world, b, () => b.GetRotatedBlockCode(degrees)) is AssetLocation code && world.GetBlock(code) is Block t ? t : b;

        /// <summary>What the block says about itself. Some can't answer (the game's angled gears in some positions): one such block must not stop a whole paste.</summary>
        static AssetLocation Ask(IWorldAccessor world, Block b, System.Func<AssetLocation> ask)
        {
            try { return ask(); }
            catch (Exception e) { world.Logger.Debug($"[vawe] {b.Code} can't be turned: {e.Message}"); return b.Code; }
        }

        static Block Find(IWorldAccessor world, Block b, EnumAxis axis)
        {
            var code = Ask(world, b, () => axis == EnumAxis.Y ? b.GetVerticallyFlippedBlockCode() : b.GetHorizontallyFlippedBlockCode(axis));
            Block Get(AssetLocation c) => world.GetBlock(c) is Block x && !x.IsMissing ? x : null;
            var game = code == null ? null : Get(code) ?? Get(new AssetLocation(b.Code.Domain, code.Path)); // half roofs forget their mod
            if (axis == EnumAxis.Y && game != null && Faces(b, false) && !Faces(game, false) && Faces(game, true)) game = b; // on a wall it stays there
            bool changed = game != null && game != b;
            var worded = Get(new AssetLocation(b.Code.Domain, Reworded(b.Code.Path, axis)));
            if (worded == b) worded = null;
            string want = Boxes(b, axis);
            if (want == null || b.GetBehavior<BlockBehaviorMultiblock>() != null) return changed ? game : worded ?? b;
            bool Right(Block x) => x != null && Boxes(x, null) == want;

            Block found =
                changed && Right(game) ? game
                : worded == null && Right(b) ? b
                : Right(worded) ? worded
                : Right(b) ? (changed ? game : b)
                : Sibling(b, axis, Right) ?? (changed ? game : Joined(world, b, axis) ?? b);
            if (axis != EnumAxis.Y)
            {
                // left and right pieces with the same boxes: the shape is the other hand's
                var other = Get(new AssetLocation(found.Code.Domain, Regex.Replace(found.Code.Path, "(left|right)(?=-|$)", m => m.Value == "left" ? "right" : "left")));
                if (other != null && other != found && Hand(found) == Hand(b) && Right(found) && Right(other)) found = other;
            }
            return found;
        }

        static string Hand(Block b) => string.Join(",", Regex.Matches(b.Code.Path, "(left|right)(?=-|$)").Select(m => m.Value));

        static bool Faces(Block b, bool lying) => b.Variant != null && b.Variant.Any(v => lying ? v.Value == "up" || v.Value == "down" : BlockFacing.FromCode(v.Value)?.IsHorizontal == true);

        /// <summary>The code with its directions swapped: east and west, north and south, or up and down.</summary>
        static string Reworded(string path, EnumAxis axis)
        {
            var (a, b) = axis == EnumAxis.X ? ("east", "west") : axis == EnumAxis.Z ? ("north", "south") : ("up", "down");
            return Regex.Replace(path, $"(?<=[-_])({a}|{b}|{a[0]}|{b[0]})(?=[-_]|$)", m => m.Value == a ? b : m.Value == b ? a : m.Value[0] == a[0] ? b[..1] : a[..1]);
        }

        /// <summary>The sides a fence or a gear joins, "ne" for north and east: the one that joins the mirrored sides, in whatever order the block names them.</summary>
        static Block Joined(IWorldAccessor world, Block b, EnumAxis axis)
        {
            if (b.Variant == null) return null;
            var (one, two) = axis == EnumAxis.X ? ('e', 'w') : axis == EnumAxis.Z ? ('n', 's') : ('u', 'd');
            foreach (var v in b.Variant)
            {
                if (!Regex.IsMatch(v.Value, "^[neswud]{2,6}$") || v.Value.Distinct().Count() != v.Value.Length || v.Value.Contains(one) == v.Value.Contains(two)) continue;
                var sides = v.Value.Select(c => c == one ? two : c == two ? one : c).OrderBy(c => c).ToList();
                foreach (var x in world.SearchBlocks(new AssetLocation(b.Code.Domain, b.CodeWithVariant(v.Key, "*").Path)))
                    if (x.Variant?[v.Key] is string s && s.Length == sides.Count && s.OrderBy(c => c).SequenceEqual(sides)) return x;
            }
            return null;
        }

        /// <summary>The same block another way round whose boxes fit, the one with the most of the code in common.</summary>
        static Block Sibling(Block b, EnumAxis axis, System.Func<Block, bool> right)
        {
            var numbers = BlockPattern.Numbers;
            if (numbers?.FamilyOf(b) is not BlockNumbers.Family f) return null;
            var parts = b.Code.Path.Split('-');
            var (one, two) = axis == EnumAxis.X ? ("north", "south") : ("east", "west");
            bool Reversed(string[] p) => axis != EnumAxis.Y && p.Length == parts.Length && Enumerable.Range(0, p.Length).Any(i => p[i] == one && parts[i] == two || p[i] == two && parts[i] == one);
            return numbers.BlocksOf(f).Where(x => right(x) && !Reversed(x.Code.Path.Split('-')))
                .OrderByDescending(x => x.Code.Path.Split('-').Zip(parts, (p, q) => p == q ? 1 : 0).Sum()).FirstOrDefault();
        }

        /// <summary>A block's boxes as text, mirrored along an axis if one is given. Null: none, or they reach outside the block's own space.</summary>
        static string Boxes(Block b, EnumAxis? mirror)
        {
            var boxes = b.CollisionBoxes?.Length > 0 ? b.CollisionBoxes : b.SelectionBoxes;
            if (boxes == null || boxes.Length == 0 || boxes.Any(c => c == null || c.X1 < -0.3f || c.Y1 < -0.3f || c.Z1 < -0.3f || c.X2 > 1.3f || c.Y2 > 1.8f || c.Z2 > 1.3f)) return null;
            string Side(float lo, float hi, bool turned) => turned ? $"{1 - hi:0.00} {1 - lo:0.00}" : $"{lo:0.00} {hi:0.00}";
            return string.Join("|", boxes.Select(c => $"{Side(c.X1, c.X2, mirror == EnumAxis.X)} {Side(c.Y1, c.Y2, mirror == EnumAxis.Y)} {Side(c.Z1, c.Z2, mirror == EnumAxis.Z)}").OrderBy(s => s, StringComparer.Ordinal));
        }

        // ------------------------------------------------------------------ what a block keeps inside

        /// <summary>Mirrors a block's contents: the block's own way, then what the game leaves as it was (doors, trapdoors, angles).</summary>
        public static void Contents(IWorldAccessor world, Block block, IRotatable be, ITreeAttribute tree, Dictionary<int, AssetLocation> blockCodes, Dictionary<int, AssetLocation> itemCodes, EnumAxis axis)
        {
            float Angle(string key) => tree.GetFloat(key);
            float mesh = Angle("meshAngle"), offX = Angle("offsetX"), offZ = Angle("offsetZ");
            be.OnTransformed(world, tree, 0, blockCodes, itemCodes, axis);
            if (block.GetBehavior<BlockBehaviorDoor>() != null)
            {
                Vec3i left = tree.GetVec3i("leftDoorPos"), right = tree.GetVec3i("rightDoorPos");
                if (axis != EnumAxis.Y)
                {
                    tree.SetFloat("rotateYRad", Turned(Angle("rotateYRad"), axis));
                    tree.SetBool("invertHandles", !tree.GetBool("invertHandles"));
                    (left, right) = (right, left);
                }
                Partners(tree, left, right, v => axis == EnumAxis.X ? new Vec3i(-v.X, v.Y, v.Z) : axis == EnumAxis.Z ? new Vec3i(v.X, v.Y, -v.Z) : new Vec3i(v.X, -v.Y, v.Z));
            }
            else if (block.GetBehavior<BlockBehaviorTrapDoor>() != null)
            {
                var face = BlockFacing.ALLFACES[GameMath.Mod(tree.GetInt("attachedFace"), 6)];
                int deg = tree.GetInt("rotDeg");
                if (face.Axis == axis) tree.SetInt("attachedFace", face.Opposite.Index);
                // on the floor or ceiling it swings on an edge of the opening, on a wall it lies up, down or sideways
                if (axis != EnumAxis.Y || !face.IsVertical) tree.SetInt("rotDeg", GameMath.Mod((face.IsVertical ? axis == EnumAxis.Z : axis == EnumAxis.Y) ? 180 - deg : -deg, 360));
            }
            else if (axis != EnumAxis.Y)
            {
                if (tree.HasAttribute("meshAngle") && Angle("meshAngle") == mesh) tree.SetFloat("meshAngle", Turned(mesh, axis));
                if (axis == EnumAxis.X && tree.HasAttribute("offsetX") && Angle("offsetX") == offX) tree.SetFloat("offsetX", -offX);
                if (axis == EnumAxis.Z && tree.HasAttribute("offsetZ") && Angle("offsetZ") == offZ) tree.SetFloat("offsetZ", -offZ);
            }
        }

        /// <summary>A turn: the block's own way, plus where the other wing of a double door now is.</summary>
        public static void Turn(IWorldAccessor world, Block block, IRotatable be, ITreeAttribute tree, Dictionary<int, AssetLocation> blockCodes, Dictionary<int, AssetLocation> itemCodes, int degrees)
        {
            be.OnTransformed(world, tree, degrees, blockCodes, itemCodes, null);
            if (block.GetBehavior<BlockBehaviorDoor>() == null) return;
            Partners(tree, tree.GetVec3i("leftDoorPos"), tree.GetVec3i("rightDoorPos"), v => { var p = Region.TurnPoint(v.X, v.Y, v.Z, false, false, degrees); return new Vec3i(p.x, p.y, p.z); });
        }

        static float Turned(float angle, EnumAxis axis) => axis == EnumAxis.X ? -angle : GameMath.PI - angle;

        static void Partners(ITreeAttribute tree, Vec3i left, Vec3i right, System.Func<Vec3i, Vec3i> move)
        {
            foreach (var (key, v) in new[] { ("leftDoorPos", left), ("rightDoorPos", right) })
            {
                foreach (var c in new[] { "X", "Y", "Z" }) tree.RemoveAttribute(key + c);
                if (v != null) tree.SetVec3i(key, move(v));
            }
        }

        // ------------------------------------------------------------------ upside down

        /// <summary>A piece of a window, pillar or other thing that only exists the right way up.</summary>
        static bool StaysUpright(Block b) => b?.Code != null && b.BlockId != 0 && (b.Attributes?["vaweUpright"].AsBool() == true || KeepUpright?.Any(k => WildcardUtil.Match(new AssetLocation(k), b.Code)) == true);

        /// <summary>
        /// For an upside down turn: pieces of one window or pillar change places with each other first, so the turn puts them back
        /// in the order they stood in. Gives the spot to turn instead, for the spots where it is another one.
        /// </summary>
        public static Dictionary<uint, uint> Uprights(IWorldAccessor world, BlockSchematic s)
        {
            var kinds = new Dictionary<int, string>();
            foreach (var kv in s.BlockCodes) if (world.GetBlock(kv.Value) is Block b && !b.ForFluidsLayer && StaysUpright(b)) kinds[kv.Key] = b.Code.Domain + ":" + b.FirstCodePart();
            var swap = new Dictionary<uint, uint>();
            if (kinds.Count == 0) return swap;
            var at = new Dictionary<uint, string>();
            for (int i = 0; i < s.Indices.Count; i++) if (kinds.TryGetValue(s.BlockIds[i], out var kind)) at[s.Indices[i]] = kind;
            const uint up = 1 << 20;
            foreach (var kv in at)
            {
                if ((kv.Key >> 20 & 0x3ff) != 0 && at.TryGetValue(kv.Key - up, out var under) && under == kv.Value) continue; // not the lowest one
                uint top = kv.Key;
                while ((top >> 20 & 0x3ff) != 0x3ff && at.TryGetValue(top + up, out var over) && over == kv.Value) top += up;
                for (uint low = kv.Key, high = top; low < high; low += up, high -= up) { swap[low] = high; swap[high] = low; }
            }
            return swap;
        }

        /// <summary>What stays the right way up when a build is turned upside down: how many blocks, by name, most first.</summary>
        public static List<(string name, int count)> NotTurnedOver(IWorldAccessor world, BlockSchematic s)
        {
            var names = new Dictionary<int, string>();
            foreach (var kv in s.BlockCodes)
            {
                var b = world.GetBlock(kv.Value);
                if (b == null || b.BlockId == 0 || b.ForFluidsLayer || b is BlockMultiblock || b.BlockMaterial is EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves or EnumBlockMaterial.Snow) continue;
                if (!StaysUpright(b))
                {
                    string boxes = b.CollisionBoxes?.Length > 0 ? Boxes(b, null) : null;
                    if (boxes == null || boxes == Boxes(b, EnumAxis.Y) || Of(world, b, EnumAxis.Y) != b) continue;
                }
                string name;
                try { name = new ItemStack(b).GetName(); } catch { name = b.Code.Path; } // some names need a block in the world
                names[kv.Key] = Regex.Replace(name, @"\s*[(\[].*$", "");
            }
            return s.BlockIds.Where(names.ContainsKey).GroupBy(id => names[id]).Select(g => (g.Key, g.Count())).OrderByDescending(g => g.Item2).ToList();
        }

        // ------------------------------------------------------------------ blocks bigger than one space

        public static bool IsBig(Block b) => b.GetBehavior<BlockBehaviorDoor>() != null || b.GetBehavior<BlockBehaviorMultiblock>() != null;

        /// <summary>The spaces a door, trunk or other big block fills, seen from the block that holds its contents, that one first. Null: just the one.</summary>
        public static List<Vec3i> Spaces(Block block, ITreeAttribute tree)
        {
            var spaces = new List<Vec3i>();
            var zero = new BlockPos(0);
            bool Add(BlockPos p) { spaces.Add(new Vec3i(p.X, p.Y, p.Z)); return true; }
            if (block?.GetBehavior<BlockBehaviorDoor>() is BlockBehaviorDoor door) door.IterateOverEach(zero, tree?.GetFloat("rotateYRad") ?? 0, tree?.GetBool("invertHandles") ?? false, Add);
            else if (block?.GetBehavior<BlockBehaviorMultiblock>() is BlockBehaviorMultiblock mb) mb.IterateOverEach(zero, Add);
            spaces.RemoveAll(p => p.X == 0 && p.Y == 0 && p.Z == 0);
            spaces.Insert(0, new Vec3i(0, 0, 0));
            return spaces.Count > 1 ? spaces : null;
        }

        /// <summary>The filler of this kind (multiblock-monolithic-0-p1-0) for a space this far from the saved block.</summary>
        public static Block Filler(IWorldAccessor world, AssetLocation kind, Vec3i at)
        {
            string Part(int n) => (n < 0 ? "n" : n > 0 ? "p" : "") + Math.Abs(n);
            return world.GetBlock(new AssetLocation(kind.Domain, string.Join("-", kind.Path.Split('-').SkipLast(3)) + $"-{Part(at.X)}-{Part(at.Y)}-{Part(at.Z)}"));
        }

        /// <summary>
        /// How far a big block has to move after a mirror so that it fills the mirror image of the spaces it filled: a door is saved
        /// at its foot, and mirrored over that foot would be at the top.
        /// </summary>
        public static Vec3i Shift(List<Vec3i> before, List<Vec3i> after, System.Func<Vec3i, Vec3i> mirror)
        {
            if (before == null || after == null) return new Vec3i(0, 0, 0);
            var want = before.Select(mirror).ToList();
            return new Vec3i(want.Min(p => p.X) - after.Min(p => p.X), want.Min(p => p.Y) - after.Min(p => p.Y), want.Min(p => p.Z) - after.Min(p => p.Z));
        }
    }
}
