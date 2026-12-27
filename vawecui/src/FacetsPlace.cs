// Where our windows and on-screen panels stand. Every one of them finds a free place by itself: never on the hot bars, the skill bars,
// the map or another window, at every size of screen and interface. A window can be dragged by its title at once, and the place somebody
// gave it is kept (in the game's own settings, like that of the game's windows). "Fixed" in the window's little menu gives it back to us.
//
// One file, the same in every mod; only the namespace differs. The mod needs no other change: the game finds this part by itself.
// With several of our mods in the game, one of them does the work for all.
//   FacetsPlace.Bars(capi, "name", ...)  something a mod draws itself that nothing may cover (in screen pixels: left, top, right, bottom, ...).
//                                        A name that starts with ~ is only for the panels: a window may lie over it
//   FacetsPlace.Leave(capi, "composer")  a panel that belongs where it is, such as a bar on the game's own bars
//   FacetsPlace.Room(capi)               how tall a window may be here to stand clear of the bars, for one that can show fewer lines
//   FacetsPlace.Also(capi, "composer")   one of the game's own windows that a mod has made its own
using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Vawe.Cui
{
    internal class FacetsPlace : ModSystem, IRenderer
    {
        const int Version = 1;
        const double Gap = 6, BarsWeigh = 1000, WindowsWeigh = 100, InfoWeighs = 8, ChatWeighs = 2;

        ICoreClientAPI capi; Dictionary<Assembly, int> mods; Dictionary<string, Func<double[]>> bars; HashSet<string> leave, also; bool failed;
        readonly Dictionary<GuiDialog, Spot> spots = new(); readonly List<GuiDialog> gone = new(); readonly List<Area> taken = new(); double infoTall; int frame, last;

        /// <summary>Where one of ours stands, and where it was meant to.</summary>
        class Spot { public ElementBounds Bounds; public double WishX, WishY, X, Y; public bool Placed, Kept; public int Seen, W, H; public double Scale, Left, Over; public GuiElementDialogTitleBar Title; }
        readonly record struct Area(double L, double T, double R, double B, double Weight, GuiDialog Of);

        // ---- What a mod can say.

        public static void Bars(ICoreClientAPI capi, string name, Func<double[]> where) => Shared<Dictionary<string, Func<double[]>>>(capi, "bars")[name] = where;
        public static void Leave(ICoreClientAPI capi, string composer) => Shared<HashSet<string>>(capi, "leave").Add(composer);
        public static void Also(ICoreClientAPI capi, string composer) => Shared<HashSet<string>>(capi, "also").Add(composer);
        /// <summary>From the top edge down to the bars, in the interface's own units.</summary>
        public static double Room(ICoreClientAPI capi)
        {
            double sc = RuntimeEnv.GUIScale, h = capi.Render.FrameHeight, mid = capi.Render.FrameWidth / 2.0, top = h - 115 * sc; // the game's own bars reach 115 units up
            foreach (var one in Shared<Dictionary<string, Func<double[]>>>(capi, "bars")) if (one.Key[0] != '~' && one.Value() is { } a) for (int i = 0; i + 3 < a.Length; i += 4) if (a[i] < mid && a[i + 2] > mid) top = Math.Min(top, a[i + 1]); return top / sc - 2 * Gap;
        }
        static T Shared<T>(ICoreClientAPI capi, string what) where T : class, new() { if (capi.ObjectCache.TryGetValue("facetsplace-" + what, out var o) && o is T t) return t; t = new T(); capi.ObjectCache["facetsplace-" + what] = t; return t; }

        // ---- The part that runs.

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;
        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api; mods = Shared<Dictionary<Assembly, int>>(api, "mods"); bars = Shared<Dictionary<string, Func<double[]>>>(api, "bars"); leave = Shared<HashSet<string>>(api, "leave"); also = Shared<HashSet<string>>(api, "also");
            mods[GetType().Assembly] = Version; api.Event.RegisterRenderer(this, EnumRenderStage.Ortho, "facetsplace");
        }
        public override void Dispose() { mods?.Remove(GetType().Assembly); spots.Clear(); }

        public double RenderOrder => .99; // the windows themselves are drawn at 1
        public int RenderRange => 0;
        public void OnRenderFrame(float dt, EnumRenderStage stage) { if (failed || !Leads()) return; try { Look(); } catch (Exception e) { failed = true; capi.Logger.Error("[facetsplace] windows stay where the game puts them: " + e); } }

        bool Leads() { Assembly best = null; int v = -1; foreach (var m in mods) if (m.Value > v || m.Value == v && string.CompareOrdinal(m.Key.FullName, best.FullName) < 0) { best = m.Key; v = m.Value; } return best == GetType().Assembly; }

        static GuiComposer Only(GuiDialog d) { GuiComposer one = null; foreach (var c in d.Composers) { if (one != null) return null; one = c.Value; } return one is { Composed: true } && one.Bounds is { Initialized: true } ? one : null; }
        bool Ours(GuiDialog d, GuiComposer c) => c != null && (mods.ContainsKey(d.GetType().Assembly) || also.Contains(c.DialogName ?? "")) && !leave.Contains(c.DialogName ?? "") && !(d is GuiDialogBlockEntity && capi.Settings.Bool["immersiveMouseMode"]); // those float beside their block then
        static bool Panel(GuiDialog d) => d.DialogType == EnumDialogType.HUD;

        void Look()
        {
            var open = capi.Gui.OpenedGuis; frame++; bool any = false;
            for (int i = open.Count - 1; i >= 0; i--)
            {
                var d = open[i]; var c = Only(d); if (!Ours(d, c)) continue; any = true;
                if (!spots.TryGetValue(d, out var s)) spots[d] = s = new Spot(); s.Seen = frame; int w = capi.Render.FrameWidth, h = capi.Render.FrameHeight; double scale = RuntimeEnv.GUIScale;
                if (s.Bounds != c.Bounds || c.Bounds.Alignment != EnumDialogArea.None || s.W != w || s.H != h || s.Scale != scale) Meet(d, c, s, w, h, scale); else Dragged(c, s);
            }
            gone.Clear(); foreach (var s in spots) if (s.Value.Seen != frame) gone.Add(s.Key); foreach (var d in gone) spots.Remove(d); if (!any) return;

            double sc = RuntimeEnv.GUIScale; Survey(open); var hash = new HashCode(); foreach (var a in taken) { hash.Add((int)a.L); hash.Add((int)a.T); hash.Add((int)a.R); hash.Add((int)a.B); } int now = hash.ToHashCode(); bool changed = now != last; last = now;
            for (int pass = 0; pass < (changed ? 2 : 1); pass++) for (int i = open.Count - 1; i >= 0; i--) // first those that have no place yet, then those something has come to stand on
            {
                var d = open[i]; if (!spots.TryGetValue(d, out var s) || s.Kept || s.Placed != (pass == 1) || s.Title != null && moving?.GetValue(s.Title) is true) continue;
                var b = s.Bounds; double w = b.OuterWidth + s.Left, h = b.OuterHeight + s.Over, bx = b.absX - s.Left, by = b.absY - s.Over; if (w < 2 || h < 2) continue; bool panel = Panel(d);
                if (pass == 1 && Covers(d, bx, by, w, h, panel, sc) == 0 && (!panel || Math.Abs(bx - s.WishX) + Math.Abs(by - s.WishY) < 2)) continue;
                Best(d, s, w, h, panel, sc, out double x, out double y); if (!s.Placed || Math.Abs(x - bx) + Math.Abs(y - by) >= 2) Put(b, x + s.Left, y + s.Over, sc); s.X = b.fixedX; s.Y = b.fixedY; s.Placed = true; Take(d, x, y, w, h);
            }
        }

        static readonly BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
        static readonly FieldInfo parts = typeof(GuiComposer).GetField("interactiveElements", Hidden), movable = typeof(GuiElementDialogTitleBar).GetField("movable", Hidden), moving = typeof(GuiElementDialogTitleBar).GetField("moving", Hidden), drawn = typeof(GuiElementDialogTitleBar).GetField("firstFrameRendered", Hidden);

        /// <summary>A window that is new, was built again, or stands on a screen of another size.</summary>
        void Meet(GuiDialog d, GuiComposer c, Spot s, int w, int h, double scale)
        {
            var b = c.Bounds; bool built = s.Bounds != null && s.Bounds != b && s.W == w && s.H == h && s.Scale == scale; double wide = s.Bounds?.OuterWidth ?? 0, l = s.Bounds?.absX ?? 0, t = (s.Bounds?.absY ?? 0) - s.Over; bool resized = s.Bounds == b && b.Alignment == EnumDialogArea.None;
            if (resized) { s.WishX = s.WishX / Math.Max(1, s.W) * w; s.WishY = s.WishY / Math.Max(1, s.H) * h; } else { b.CalcWorldBounds(); s.WishX = b.absX; s.WishY = b.absY; }
            s.Bounds = b; s.W = w; s.H = h; s.Scale = scale; s.Placed = false; s.Kept = false; s.Title = null; if (Panel(d)) return; double left = 0, over = 0;
            // The tabs of some windows stand out over the edge; they count as part of it.
            if (parts?.GetValue(c) is Dictionary<string, GuiElement> all) foreach (var e in all.Values) { if (e is GuiElementDialogTitleBar bar) s.Title ??= bar; else if (e is GuiElementHorizontalTabs or GuiElementVerticalTabs) { left = Math.Max(left, b.absX - e.Bounds.absX); over = Math.Max(over, b.absY - e.Bounds.absY); } }
            s.Left = left; s.Over = over; if (!resized) { s.WishX -= left; s.WishY -= over; }
            if (s.Title != null && capi.Gui.GetDialogPosition(c.DialogName) is { } at)
            {
                // Kept where somebody put it; on a smaller screen it comes in far enough to be seen whole.
                s.Kept = true; double x = Within(at.X * scale - left, b.OuterWidth + left, w) + left, y = Math.Max(0, Within(at.Y * scale - over, b.OuterHeight + over, h)) + over; b.fixedOffsetX = b.fixedOffsetY = 0; Put(b, x, y, scale); drawn?.SetValue(s.Title, true); return; // (drawn: else the game writes the smaller screen's place down for good)
            }
            if (built) { s.WishX = l + (wide - b.OuterWidth) / 2 - left; s.WishY = t; } // the same window with other contents: it does not jump
            if (s.Title != null && movable != null && drawn != null) { movable.SetValue(s.Title, true); drawn.SetValue(s.Title, true); }
        }
        static double Within(double at, double size, double room) => size >= room ? room - size : Math.Clamp(at, 0, room - size);

        /// <summary>The game writes a window's place down when its title is let go. A mere click on the title is no dragging.</summary>
        void Dragged(GuiComposer c, Spot s)
        {
            if (s.Title == null || moving?.GetValue(s.Title) is true) return; var at = capi.Gui.GetDialogPosition(c.DialogName);
            if (s.Kept) { if (at == null) { s.Kept = false; s.Placed = false; movable?.SetValue(s.Title, true); } return; }
            if (movable?.GetValue(s.Title) is false) movable.SetValue(s.Title, true); if (at == null || !s.Placed) return; if (at.X == (int)s.X && at.Y == (int)s.Y) capi.Gui.SetDialogPosition(c.DialogName, null); else s.Kept = true;
        }

        static void Put(ElementBounds b, double x, double y, double scale) { b.Alignment = EnumDialogArea.None; b.fixedOffsetX = b.fixedOffsetY = 0; b.absMarginX = b.absMarginY = 0; b.fixedX = Math.Round(x) / scale; b.fixedY = Math.Round(y) / scale; b.CalcWorldBounds(); }

        // ---- What is where.

        /// <summary>Panels that come and go under the eyes or follow the mouse. Nobody makes room for those.</summary>
        static bool Passing(string n) => n is null or "mouseSlot" or "itemstackinfo" or "ingameerror" or "notminecraftdialog" or "disconnecteddialog" or "debugScreenText" or "sysInfoText" or "toolmodeselect";

        void Survey(List<GuiDialog> open)
        {
            taken.Clear(); double w = capi.Render.FrameWidth, h = capi.Render.FrameHeight, sc = RuntimeEnv.GUIScale; 
            foreach (var d in open)
            {
                if (spots.TryGetValue(d, out var own) && !own.Placed && !own.Kept) continue; // it has no place yet
                foreach (var one in d.Composers)
                {
                    var c = one.Value; if (c is not { Composed: true } || c.Bounds is not { Initialized: true } b || Passing(c.DialogName) || c.DialogName.StartsWith("chat-group")) continue; double bw = b.OuterWidth, bh = b.OuterHeight; if (bw < 2 || bh < 2 || leave.Contains(c.DialogName)) continue;
                    if (c.DialogName == "blockinfohud") { infoTall = Math.Max(infoTall, Math.Min(bh / sc, 160)); continue; } if (bw * bh > w * h * .7) continue;
                    double left = own?.Left ?? 0, over = own?.Over ?? 0; taken.Add(new(b.absX - left, b.absY - over, b.absX + bw, b.absY + bh, c.DialogName is "inventory-hotbar" or "inventory-statbar" ? BarsWeigh : c.DialogName == "chatdialog" && d.DialogType == EnumDialogType.HUD ? ChatWeighs : WindowsWeigh, d));
                }
            }
            // What you look at is named at the top in the middle. It comes and goes with every step, so its place is always kept.
            taken.Add(new(w / 2 - 258 * sc, 0, w / 2 + 258 * sc, (Math.Max(infoTall, 60) + 14) * sc, InfoWeighs, null));
            foreach (var one in bars) if (one.Value() is { } a) for (int i = 0; i + 3 < a.Length; i += 4) taken.Add(new(a[i], a[i + 1], a[i + 2], a[i + 3], one.Key[0] == '~' ? InfoWeighs : BarsWeigh, null));
        }
        void Take(GuiDialog d, double x, double y, double w, double h) { taken.RemoveAll(a => a.Of == d); taken.Add(new(x, y, x + w, y + h, WindowsWeigh, d)); }

        /// <summary>How much lies under a window there, by weight, in the interface's own units. A window may lie over the chat or the name of a block; a panel may not.</summary>
        double Covers(GuiDialog d, double x, double y, double w, double h, bool panel, double sc)
        {
            double sum = 0; foreach (var a in taken) { if (a.Of == d) continue; double ow = Math.Min(x + w, a.R) - Math.Max(x, a.L), oh = Math.Min(y + h, a.B) - Math.Max(y, a.T); if (ow > 1 && oh > 1) sum += ow * oh / (sc * sc) * (a.Weight >= WindowsWeigh ? a.Weight : panel ? WindowsWeigh : 0); } return sum;
        }

        void Best(GuiDialog d, Spot s, double w, double h, bool panel, double sc, out double bx, out double by)
        {
            double fw = capi.Render.FrameWidth, fh = capi.Render.FrameHeight, gap = Gap * sc; var xs = new List<double> { s.WishX, gap, fw - w - gap, (fw - w) / 2 }; var ys = new List<double> { s.WishY, gap, 0, fh - h - gap, (fh - h) / 2 };
            foreach (var a in taken) if (a.Of != d) { xs.Add(a.R + gap); xs.Add(a.L - w - gap); ys.Add(a.B + gap); ys.Add(a.T - h - gap); }
            double best = double.MaxValue; bx = Within(s.WishX, w, fw); by = Math.Max(0, Within(s.WishY, h, fh));
            foreach (var x0 in xs) foreach (var y0 in ys)
            {
                double x = Within(x0, w, fw), y = Math.Max(0, Within(y0, h, fh)), cost = Covers(d, x, y, w, h, panel, sc) + Soft(x, y, w, h, panel, sc) + (Math.Abs(x - s.WishX) + Math.Abs(y - s.WishY)) / sc; if (cost < best - .01) { best = cost; bx = x; by = y; }
            }
        }
        /// <summary>Of two places as good as each other, the one that leaves the chat and the block's name to be read.</summary>
        double Soft(double x, double y, double w, double h, bool panel, double sc) { if (panel) return 0; double sum = 0; foreach (var a in taken) if (a.Weight < WindowsWeigh) { double ow = Math.Min(x + w, a.R) - Math.Max(x, a.L), oh = Math.Min(y + h, a.B) - Math.Max(y, a.T); if (ow > 1 && oh > 1) sum += ow * oh / (sc * sc) * a.Weight * .002; } return sum; }
    }
}
