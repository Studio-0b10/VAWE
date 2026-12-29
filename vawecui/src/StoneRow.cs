using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace Vawe.Cui
{
    /// <summary>
    /// My Creative Mode in Creative: hold the button and glide, and every block you pass gets exactly one stone (or is broken), at any speed. The game itself
    /// repeats a held button by the clock, four times a second, so a fast pan leaves gaps and a slow one sets a second stone on the first.
    /// The first click is always the game's own. Until the button has been down as long as the game's own pause nothing more happens, so a click is one stone.
    /// Then the row stays in the layer of the first stone: the blocks the aim has crossed since the last picture get their turn, each one once, each one
    /// through the game's own click. Moving straight away from the stone (climbing on a pillar, backing off along a bridge) sets the next one on top of it instead,
    /// one for each block moved. The second stone decides which of the two it is. Whoever stands still has the game's own repeat, digging on or building on
    /// four times a second as ever; at the end of a row it takes over after a short pause, so stopping sets nothing by surprise. Only for a block in the hand, and for breaking also the empty hand:
    /// tools, food, wands and everything else that uses a held button never get here.
    /// A crouch click is one click: it changes what you point at (or sets one stone), and the held button adds nothing to it while you fly. Otherwise the game would
    /// click again a quarter of a second later, find the material changed already, and set a stone beside the window while you sink.
    /// </summary>
    internal class StoneRow : IDisposable
    {
        const string HarmonyId = "vawecui-stonerow";
        const double Sample = 0.1;    // blocks between two looks along the way
        const int HoldMs = 250;       // the game's own pause before it repeats
        const int RestMs = 600;       // so long after the end of a row the game's own repeat takes over
        const double Still = 0.1;     // moving the eyes less than this is standing still
        const int Plants = 6000;      // from this "replaceable" number on, blocks give way: grass, flowers
        static StoneRow active;

        readonly ICoreClientAPI capi;
        readonly System.Func<IClientPlayer> builder; // the player, while My Creative Mode is on in Creative
        Harmony harmony;
        MethodInfo click;
        FieldInfo lastBuild;

        enum Doing { Nothing, Placing, Breaking }
        Doing doing;
        bool ours;                    // this click comes from here
        BlockFacing face;             // the side of the wall the row is on
        int axis;
        double plane, far;            // where the aim is measured, and how far away that may be
        BlockPos last;                // the newest stone
        readonly HashSet<BlockPos> done = new();
        Vec3d start, anchor;          // where the aim began; where the eyes were at the newest stone
        bool moved, row, column;
        bool down, crouched, clicked, taken; // the right button: held, went down with crouch, has clicked on a block, and that block answered
        long since, rest;             // the first click; the last time something moved
        Vec3d restEye, restView;
        readonly List<(Vec3d eye, Vec3d dir)> way = new();

        public StoneRow(ICoreClientAPI capi, System.Func<IClientPlayer> builder)
        {
            this.capi = capi; this.builder = builder;
            active = this;
            harmony = new Harmony(HarmonyId);
            try
            {
                const string mouse = "Vintagestory.Client.NoObf.SystemMouseInWorldInteractions:";
                MethodInfo Find(string name) => AccessTools.Method(name) ?? throw new MissingMethodException(name);
                HarmonyMethod Mine(string name) => new(typeof(StoneRow), name);
                click = Find(mouse + "HandleMouseInteractionsBlockSelected");
                lastBuild = AccessTools.Field(click.DeclaringType, "lastbuildMilliseconds") ?? throw new MissingFieldException("lastbuildMilliseconds");
                MethodInfo noBlock = Find(mouse + "HandleMouseInteractionsNoBlockSelected"), build = Find(mouse + "OnBlockBuild"), use = Find(mouse + "TryBeginUseBlock"), up = Find(mouse + "OnMouseUp"), destroy = Find("Vintagestory.Client.NoObf.ClientMain:OnPlayerTryDestroyBlock");
                harmony.Patch(build, prefix: Mine(nameof(BeforePlacing)), postfix: Mine(nameof(Placed)));
                harmony.Patch(use, postfix: Mine(nameof(Used)));
                harmony.Patch(destroy, prefix: Mine(nameof(Breaks)));
                harmony.Patch(up, postfix: Mine(nameof(LetGo)));
                harmony.Patch(noBlock, prefix: Mine(nameof(Held)));
                harmony.Patch(click, prefix: Mine(nameof(Held)));
            }
            catch (Exception e)
            {
                harmony.UnpatchAll(HarmonyId);
                capi.Logger.Warning("[vawecui] My Creative Mode can't set stones in a row with this game version: " + e.Message);
            }
        }

        static void BeforePlacing(BlockSelection blockSelection, out Vec3d __state) => __state = Point(blockSelection);

        static void Placed(BlockSelection blockSelection, bool __result, Vec3d __state)
        {
            if (__result && active?.crouched == false) active.Begin(Doing.Placing, blockSelection.Position, blockSelection.Face, __state, !blockSelection.DidOffset);
        }

        static void Breaks(BlockSelection blockSelection)
        {
            var a = active;
            if (a == null || a.ours) return;
            var block = blockSelection.Block ?? a.capi.World.BlockAccessor.GetBlock(blockSelection.Position);
            a.Begin(Doing.Breaking, blockSelection.Position, blockSelection.Face, Point(blockSelection), block.Replaceable >= Plants);
        }

        static void Used(bool __result) { if (__result && active != null) active.taken = true; }

        static void LetGo() { if (active is StoneRow a) { a.doing = Doing.Nothing; a.down = a.crouched = false; } }

        /// <summary>The game looks at the mouse buttons, once a picture. False: the row has seen to it.</summary>
        static bool Held(object __instance)
        {
            var a = active;
            if (a == null || a.ours) return true;
            try { return !a.CrouchClickIsOver() && (a.doing == Doing.Nothing || a.Go(__instance)); }
            catch (Exception e)
            {
                a.doing = Doing.Nothing;
                a.capi.Logger.Warning("[vawecui] My Creative Mode, stones in a row: " + e);
                return true;
            }
        }

        /// <summary>The button went down with crouch held and has had its one click.</summary>
        bool CrouchClickIsOver()
        {
            if (!capi.Input.InWorldMouseButton.Right) { down = crouched = false; return false; }
            var me = builder();
            if (!down)
            {
                down = true; clicked = taken = false;
                crouched = me != null && me.Entity.Controls.ShiftKey && RightHand(me, Doing.Placing);
            }
            if (!crouched) return false;
            if (me == null) return crouched = false;
            if (clicked && (taken || me.WorldData.FreeMove)) return true; // on foot, crouching along an edge, the game goes on setting stones
            clicked |= me.Entity.BlockSelection != null;
            return false;
        }

        static Vec3d Point(BlockSelection s) => new(s.Position.X + (s.HitPosition?.X ?? .5), s.Position.InternalY + (s.HitPosition?.Y ?? .5), s.Position.Z + (s.HitPosition?.Z ?? .5));
        static Vec3d Eye(IClientPlayer me) => me.Entity.Pos.XYZ.Add(me.Entity.LocalEyePos);
        static Vec3d View(IClientPlayer me)
        {
            var r = Ray.FromAngles(new Vec3d(), me.Entity.Pos.Pitch, me.Entity.Pos.Yaw, 1);
            return r.dir.Clone().Normalize();
        }

        bool RightHand(IClientPlayer me, Doing what)
        {
            var stack = me.InventoryManager?.ActiveHotbarSlot?.Itemstack;
            return stack == null ? what == Doing.Breaking : stack.Class == EnumItemClass.Block;
        }

        /// <summary>The game has set or is breaking the first one.</summary>
        void Begin(Doing what, BlockPos at, BlockFacing on, Vec3d hit, bool gaveWay)
        {
            if (ours) return;
            doing = Doing.Nothing;
            var me = builder();
            if (me == null || on == null || !RightHand(me, what)) return;
            // grass and flowers have sides that lead nowhere: the row runs along the ground they stand on
            if (gaveWay && Firm(at.DownCopy())) on = BlockFacing.UP;
            face = on; axis = on.Axis == EnumAxis.X ? 0 : on.Axis == EnumAxis.Y ? 1 : 2;
            last = at.Copy(); done.Clear(); done.Add(last);
            for (int i = 0; i < 3; i++) if (i != axis) hit[i] = GameMath.Clamp(hit[i], Cell(last, i) + .001, Cell(last, i) + .999);
            start = hit; plane = hit[axis];
            anchor = Eye(me); far = Math.Max(Math.Min(LevelFlight.Reach, me.WorldData.PickingRange), anchor.DistanceTo(hit)) + .5;
            moved = row = column = false;
            way.Clear(); way.Add((anchor, View(me)));
            since = rest = capi.ElapsedMilliseconds; restEye = anchor; restView = way[0].dir;
            doing = what;
        }

        static int Cell(BlockPos p, int i) => i == 0 ? p.X : i == 1 ? p.InternalY : p.Z;
        int Out => face.Normali[axis];
        Block At(BlockPos p) => capi.World.BlockAccessor.GetBlock(p);
        bool Firm(BlockPos p) => At(p) is Block b && b.Id != 0 && b.Replaceable < Plants && Touchable(b, p);
        bool Touchable(Block b, BlockPos p) => b.Id != 0 && !b.IsLiquid() && b.RenderPass != EnumChunkRenderPass.Meta && b.GetSelectionBoxes(capi.World.BlockAccessor, p) is { Length: > 0 };

        bool Go(object mouse)
        {
            var me = builder();
            var b = capi.Input.InWorldMouseButton;
            if (me == null || !(doing == Doing.Placing ? b.Right : b.Left) || !RightHand(me, doing)) { doing = Doing.Nothing; return true; }
            var eye = Eye(me);
            if (way[^1].eye.DistanceTo(eye) > 20) way.Clear(); // moved by something else than flying
            var view = View(me);
            way.Add((eye, view));
            long now = capi.ElapsedMilliseconds;
            bool stood = rest == since; // not moved since the first click
            if (restEye.DistanceTo(eye) > Still || !stood && restView.DistanceTo(view) > .05) { rest = Math.Max(now, since + 1); restEye = eye; restView = view; stood = false; }
            if (now - since < HoldMs) return false; // may still be a click

            var before = me.Entity.BlockSelection;
            bool did = false;
            for (int i = 1; i < way.Count && doing != Doing.Nothing; i++)
            {
                var (e0, d0) = way[i - 1]; var (e1, d1) = way[i];
                double turn = Math.Min(far, 8) * d0.DistanceTo(d1);
                int steps = GameMath.Clamp((int)Math.Ceiling((e0.DistanceTo(e1) + turn) / Sample), 1, 400);
                for (int s = 1; s <= steps && doing != Doing.Nothing; s++)
                {
                    double f = (double)s / steps;
                    did |= Look(mouse, me, Between(e0, e1, f), Between(d0, d1, f).Normalize());
                }
            }
            way.RemoveRange(0, way.Count - 1);
            if (did) { rest = Math.Max(now, since + 1); restEye = eye; restView = view; }
            else if (stood || now - rest >= RestMs) { doing = Doing.Nothing; return true; } // standing still: the game's own repeat
            else if (!row && !column && anchor.DistanceTo(eye) >= 1) { doing = Doing.Nothing; return true; } // no row from here, as after digging a hole: the game clicks on what is in view now
            if (did && doing == Doing.Placing) me.Entity.BlockSelection = before; // the game looks anew before the next picture
            return false;
        }

        static Vec3d Between(Vec3d a, Vec3d b, double f) => new(a.X + (b.X - a.X) * f, a.Y + (b.Y - a.Y) * f, a.Z + (b.Z - a.Z) * f);

        /// <summary>One moment on the way: is it the next block's turn?</summary>
        bool Look(object mouse, IClientPlayer me, Vec3d eye, Vec3d dir)
        {
            int ahead = doing == Doing.Placing ? Out : -Out;
            double along = (eye[axis] - anchor[axis]) * ahead, side = 0;
            for (int i = 0; i < 3; i++) if (i != axis) side += Math.Pow(eye[i] - anchor[i], 2);
            side = Math.Sqrt(side);
            if (!column && (row || Math.Abs(along) <= side + .02)) return InTheLayer(mouse, me, eye, dir);
            if (!row && along >= 1 && side < along / 2) return OnTop(mouse, me, eye, dir, along, ahead);
            return false;
        }

        bool InTheLayer(object mouse, IClientPlayer me, Vec3d eye, Vec3d dir)
        {
            if (dir[axis] * Out > -.05) return false; // along the wall or away from it
            double t = (plane - eye[axis]) / dir[axis];
            if (t < .05 || t > far) return false;
            var p = new Vec3d(eye.X + dir.X * t, eye.Y + dir.Y * t, eye.Z + dir.Z * t);
            if (!moved && p.DistanceTo(start) < .3) return false; // a hand that only shakes
            moved = true;
            var to = last.Copy();
            if (axis != 0) to.X = (int)Math.Floor(p.X);
            if (axis != 1) to.Y += (int)Math.Floor(p.Y) - to.InternalY;
            if (axis != 2) to.Z = (int)Math.Floor(p.Z);
            if (done.Contains(to)) return false;

            var block = At(to);
            var behind = to.AddCopy(face.Opposite);
            BlockPos on;
            if (doing == Doing.Breaking) { if (!Touchable(block, to)) return false; on = to; }
            else
            {
                if (!block.IsReplacableBy(me.InventoryManager.ActiveHotbarSlot.Itemstack.Block)) return false;
                if (Firm(behind)) on = behind; else if (Touchable(block, to)) on = to; else return false; // nothing there to set it on
            }
            // seen from here? What is in the row already and what gives way doesn't count
            BlockSelection hit = null; EntitySelection none = null;
            capi.World.RayTraceForSelection(eye, new Vec3d(eye.X + dir.X * (t - .02), eye.Y + dir.Y * (t - .02), eye.Z + dir.Z * (t - .02)), ref hit, ref none,
                (pos, b) => b != null && b.Replaceable < Plants && b.RenderPass != EnumChunkRenderPass.Meta && !done.Contains(pos), _ => false);
            if (hit != null && !hit.Position.Equals(to) && !hit.Position.Equals(behind)) return false;

            for (int i = 0; i < 3; i++) p[i] -= Cell(on, i);
            p[axis] = Out > 0 ? 1 : 0;
            row = true; anchor = eye;
            Click(mouse, me, to, on, p);
            return true;
        }

        bool OnTop(object mouse, IClientPlayer me, Vec3d eye, Vec3d dir, double along, int ahead)
        {
            BlockSelection hit = null; EntitySelection none = null;
            var next = last.AddCopy(ahead == Out ? face : face.Opposite);
            capi.World.RayTraceForSelection(eye, new Vec3d(eye.X + dir.X * far, eye.Y + dir.Y * far, eye.Z + dir.Z * far), ref hit, ref none, (pos, b) => b != null && b.RenderPass != EnumChunkRenderPass.Meta, _ => false);
            bool there = hit != null && hit.Face == face && hit.Position.Equals(doing == Doing.Placing ? last : next);
            if (there && doing == Doing.Placing) there = At(next).IsReplacableBy(me.InventoryManager.ActiveHotbarSlot.Itemstack.Block);
            anchor[axis] += (there ? 1 : along - 1) * ahead; // looking elsewhere saves up nothing
            if (!there) return false;
            for (int i = 0; i < 3; i++) if (i != axis) anchor[i] = eye[i];
            column = true;
            Click(mouse, me, next, hit.Position, hit.HitPosition);
            return true;
        }

        /// <summary>The game's own click on that block, with everything that listens to it.</summary>
        void Click(object mouse, IClientPlayer me, BlockPos stone, BlockPos on, Vec3d hit)
        {
            last = stone; done.Add(stone);
            me.Entity.BlockSelection = new BlockSelection { Position = on.Copy(), Face = face, HitPosition = hit.Clone(), Block = At(on) };
            lastBuild.SetValue(mouse, 0L);
            ours = true;
            // sinking on with Shift in the middle of a row: still stones, not crouch clicks that change the wall behind them
            var flags = me.Entity.Controls.Flags; const int shift = (int)EnumEntityAction.ShiftKey; bool was = flags[shift]; flags[shift] = false;
            try { click.Invoke(mouse, new object[] { 0f }); }
            finally { ours = false; flags[shift] = was; }
            if (me.Entity.Controls.HandUse != EnumHandInteract.None) doing = Doing.Nothing; // the click opened or started something
        }

        public void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            if (active == this) active = null;
        }
    }
}
