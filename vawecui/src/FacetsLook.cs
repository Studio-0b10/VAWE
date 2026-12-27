// The look our windows share: dark violet with cut corners, a thin edge in the colors of a cut gem, the gem beside the title.
//
// One file, the same in every mod. Only the namespace (the first line of code) differs. Because these methods carry the game's own names
// and stand in the mod's own namespace, the compiler takes them before the game's, so a window needs no change to get the look.
// A window that did not start with AddShadedDialogBG here (a chest, say, that a mod adds one button to) keeps the game's look.
using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cairo;
using SkiaSharp;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace Vawe.Cui
{
    internal static class FacetsLook
    {
        public static readonly double[] Text = C(0xEEE9FF), Dim = C(0xB3A7D6), Dark = C(0x0C0818), Line = C(0x4A3A7A), Violet = C(0x8B5CF6), Lilac = C(0xA98BFF), Teal = C(0x2AD4C0), Mint = C(0x5FE8D6), Blue = C(0x7CC8FF), Pink = C(0xFF5D8F), Orange = C(0xFFB347), Gold = C(0xFFD36B), Night = C(0x140F26);
        public static double[] C(int rgb, double a = 1) => new[] { (rgb >> 16 & 255) / 255.0, (rgb >> 8 & 255) / 255.0, (rgb & 255) / 255.0, a };
        static double S(double v) => GuiElement.scaled(v);

        static readonly ConditionalWeakTable<GuiComposer, object> ours = new();
        static bool Ours(GuiComposer c) => !c.Composed && ours.TryGetValue(c, out _);

        /// <summary>The game's sand color turns into our light one; colors a window chose itself stay.</summary>
        static CairoFont Font(CairoFont f) { var c = f.Color; var d = GuiStyle.DialogDefaultTextColor; if (c != null && Math.Abs(c[0] - d[0]) + Math.Abs(c[1] - d[1]) + Math.Abs(c[2] - d[2]) < .02) { f = f.Clone(); f.Color = new[] { Text[0], Text[1], Text[2], c.Length > 3 ? c[3] : 1 }; } return f; }

        // ---- The parts, under the game's names.

        public static GuiComposer AddShadedDialogBG(this GuiComposer c, ElementBounds b, bool withTitleBar = true, double strokeWidth = 5, float alpha = .75f) { if (!c.Composed) { ours.AddOrUpdate(c, c); c.AddStaticElement(new LookBack(c.Api, b, withTitleBar)); } return c; }
        public static GuiComposer AddDialogTitleBar(this GuiComposer c, string text, Action onClose = null, CairoFont font = null, ElementBounds bounds = null, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookTitle(c.Api, text, c, onClose), key) : GuiComposerHelpers.AddDialogTitleBar(c, text, onClose, font, bounds, key);
        public static GuiComposer AddSmallButton(this GuiComposer c, string text, ActionConsumable click, ElementBounds b, EnumButtonStyle style = EnumButtonStyle.Normal, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookButton(c.Api, text, click, b), key) : GuiComposerHelpers.AddSmallButton(c, text, click, b, style, key);
        public static GuiComposer AddToggleButton(this GuiComposer c, string text, CairoFont font, Action<bool> toggle, ElementBounds b, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookToggle(c.Api, text, Font(font), toggle, b), key) : GuiComposerHelpers.AddToggleButton(c, text, font, toggle, b, key);
        public static GuiComposer AddDropDown(this GuiComposer c, string[] values, string[] names, int at, SelectionChangedDelegate changed, ElementBounds b, string key = null) => AddDropDown(c, values, names, at, changed, b, CairoFont.WhiteSmallText(), key);
        public static GuiComposer AddDropDown(this GuiComposer c, string[] values, string[] names, int at, SelectionChangedDelegate changed, ElementBounds b, CairoFont font, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookList(c.Api, values, names, at, changed, b, Font(font)), key) : GuiComposerHelpers.AddDropDown(c, values, names, at, changed, b, font, key);
        public static GuiComposer AddSwitch(this GuiComposer c, Action<bool> toggle, ElementBounds b, string key = null, double size = 30, double padding = 4) => Ours(c) ? c.AddInteractiveElement(new LookSwitch(c.Api, toggle, b, size, padding), key) : GuiComposerHelpers.AddSwitch(c, toggle, b, key, size, padding);
        public static GuiComposer AddSlider(this GuiComposer c, ActionConsumable<int> changed, ElementBounds b, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookSlider(c.Api, changed, b), key) : GuiComposerHelpers.AddSlider(c, changed, b, key);
        public static GuiComposer AddTextInput(this GuiComposer c, ElementBounds b, Action<string> changed, CairoFont font = null, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookInput(c.Api, b, changed, Font(font ?? CairoFont.TextInput())), key) : GuiComposerHelpers.AddTextInput(c, b, changed, font, key);
        public static GuiComposer AddGameOverlay(this GuiComposer c, ElementBounds b, double[] color = null) { if (!c.Composed) { ours.AddOrUpdate(c, c); c.AddStaticElement(new LookBack(c.Api, b, false, true)); } return c; }
        public static GuiComposer AddStatbar(this GuiComposer c, ElementBounds b, double[] color, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookBar(c.Api, b, color), key) : GuiComposerHelpers.AddStatbar(c, b, color, key);
        public static GuiComposer AddHorizontalTabs(this GuiComposer c, GuiTab[] tabs, ElementBounds b, Action<int> click, CairoFont font, CairoFont selected, string key = null) => Ours(c) ? c.AddInteractiveElement(new LookTabs(c.Api, tabs, Font(font), click, b), key) : GuiComposerHelpers.AddHorizontalTabs(c, tabs, b, click, font, selected, key);
        public static GuiComposer AddInset(this GuiComposer c, ElementBounds b, int depth = 4, float brightness = .85f) => Ours(c) ? c.AddStaticElement(new LookField(c.Api, b)) : GuiElementInsetHelper.AddInset(c, b, depth, brightness);
        public static GuiComposer AddStaticText(this GuiComposer c, string text, CairoFont font, ElementBounds b, string key = null) => GuiComposerHelpers.AddStaticText(c, text, Ours(c) ? Font(font) : font, b, key);
        public static GuiComposer AddStaticText(this GuiComposer c, string text, CairoFont font, EnumTextOrientation way, ElementBounds b, string key = null) => GuiComposerHelpers.AddStaticText(c, text, Ours(c) ? Font(font) : font, way, b, key);
        public static GuiComposer AddDynamicText(this GuiComposer c, string text, CairoFont font, ElementBounds b, string key = null) => GuiElementDynamicTextHelper.AddDynamicText(c, text, Ours(c) ? Font(font) : font, b, key);
        public static GuiComposer AddRichtext(this GuiComposer c, string vtml, CairoFont font, ElementBounds b, string key = null) => GuiComposerHelpers.AddRichtext(c, vtml, Ours(c) ? Font(font) : font, b, key);

        /// <summary>The button just added is the one this window is for: gold.</summary>
        public static GuiComposer AsMain(this GuiComposer c) { if (!c.Composed && c.LastAddedElement is LookButton b) b.Main = true; return c; }

        // ---- Drawing.

        public static void Cut(Context x, double l, double t, double w, double h, double c) { x.NewPath(); x.MoveTo(l + c, t); x.LineTo(l + w - c, t); x.LineTo(l + w, t + c); x.LineTo(l + w, t + h - c); x.LineTo(l + w - c, t + h); x.LineTo(l + c, t + h); x.LineTo(l, t + h - c); x.LineTo(l, t + c); x.ClosePath(); }
        public static void Hex(Context x, double l, double t, double w, double h) { double c = Math.Min(S(9), Math.Min(h * .36, w * .3)); x.NewPath(); x.MoveTo(l + c, t); x.LineTo(l + w - c, t); x.LineTo(l + w, t + h / 2); x.LineTo(l + w - c, t + h); x.LineTo(l + c, t + h); x.LineTo(l, t + h / 2); x.ClosePath(); }
        public static void Gem(Context x, double l, double t, double w, double h) { x.NewPath(); x.MoveTo(l + w / 2, t); x.LineTo(l + w, t + h / 2); x.LineTo(l + w / 2, t + h); x.LineTo(l, t + h / 2); x.ClosePath(); }
        public static void Set(Context x, double[] c, double a = 1) => x.SetSourceRGBA(c[0], c[1], c[2], a);
        public static void Fade(Context x, double x0, double y0, double x1, double y1, double[] a, double[] b, bool stroke = false) { using var g = new LinearGradient(x0, y0, x1, y1); g.AddColorStop(0, new Color(a[0], a[1], a[2])); g.AddColorStop(1, new Color(b[0], b[1], b[2])); x.SetSource(g); if (stroke) x.Stroke(); else x.Fill(); }

        /// <summary>The Facets gem, ten faces, seen from the side.</summary>
        public static void Facets(Context x, double l, double t, double size)
        {
            double k = size / 352; void F(double[] c, params double[] p) { x.NewPath(); for (int i = 0; i < p.Length; i += 2) x.LineTo(l + (p[i] - 80) * k, t + (p[i + 1] - 128) * k); x.ClosePath(); Set(x, c); x.Fill(); }
            F(C(0x3A2A6E), 170, 128, 342, 128, 303, 168, 209, 168); F(Violet, 80, 214, 170, 128, 209, 168, 168, 214); F(Teal, 342, 128, 432, 214, 344, 214, 303, 168); F(Blue, 209, 168, 303, 168, 256, 214); F(Lilac, 209, 168, 256, 214, 168, 214); F(Mint, 303, 168, 344, 214, 256, 214); F(Pink, 80, 214, 168, 214, 256, 436); F(Orange, 168, 214, 256, 214, 256, 436); F(Gold, 256, 214, 344, 214, 256, 436); F(Blue, 344, 214, 432, 214, 256, 436);
        }

        /// <summary>One line of text in the middle of a place, made smaller if it would not fit.</summary>
        public static void Middle(Context x, string text, CairoFont font, double[] color, double l, double t, double w, double h, double room)
        {
            if (string.IsNullOrEmpty(text)) return; font = font.Clone(); var e = font.GetTextExtents(text); if (e.XAdvance > w - room) font.UnscaledFontsize *= Math.Max(.62, (w - room) / e.XAdvance); e = font.GetTextExtents(text); var f = font.GetFontExtents();
            font.SetupContext(x); Set(x, color); x.MoveTo(Math.Round(l + (w - e.XAdvance) / 2), Math.Round(t + (h + f.Ascent - f.Descent) / 2 - S(.5))); x.ShowText(text);
        }

        static SKTypeface syne; static bool looked;
        static SKTypeface Syne() { if (looked) return syne; looked = true; try { using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("facetslook.syne-bold.ttf"); if (s != null) syne = SKTypeface.FromStream(s); } catch (Exception) { } return syne; }

        /// <summary>A title in the Facets letters. A name with letters they lack (Russian, Chinese) comes in the game's own.</summary>
        public static void Title(Context x, string text, double l, double middle, double size, double wide)
        {
            try
            {
                var face = Syne(); if (face != null && face.ContainsGlyphs(text))
                {
                    using var font = new SKFont(face, (float)size) { Edging = SKFontEdging.Antialias, Subpixel = true }; float w = font.MeasureText(text); if (w > wide) { font.Size *= (float)(wide / w); w = font.MeasureText(text); }
                    int pw = (int)w + 6, ph = (int)(size * 1.8); using var map = new SKBitmap(new SKImageInfo(pw, ph, SKColorType.Bgra8888, SKAlphaType.Premul)); using (var can = new SKCanvas(map)) { can.Clear(SKColors.Transparent); using var paint = new SKPaint { Color = SKColors.White, IsAntialias = true }; can.DrawText(text, 2, ph / 2f + font.Size * .345f, SKTextAlign.Left, font, paint); }
                    using var img = new ImageSurface(Format.Argb32, pw, ph); img.Flush(); var row = new byte[pw * 4]; for (int y = 0; y < ph; y++) { Marshal.Copy(map.GetPixels() + y * map.RowBytes, row, 0, row.Length); Marshal.Copy(row, 0, img.DataPtr + y * img.Stride, row.Length); } img.MarkDirty();
                    x.SetSourceSurface(img, (int)Math.Round(l) - 2, (int)Math.Round(middle - ph / 2.0)); x.Paint(); return;
                }
            }
            catch (Exception) { }
            var f = CairoFont.WhiteSmallishText().WithWeight(FontWeight.Bold); f.UnscaledFontsize = size / RuntimeEnv.GUIScale; var ex = f.GetFontExtents(); f.SetupContext(x); Set(x, C(0xFFFFFF)); x.MoveTo(l, Math.Round(middle + (ex.Ascent - ex.Descent) / 2)); x.ShowText(text);
        }

        /// <summary>For the parts whose drawing stays the game's (an open list, the slider's number): its colors are ours while it draws.</summary>
        public static Swap Colors() => new(0);
        public readonly struct Swap : IDisposable
        {
            readonly double[] a, b, c, d, e, f;
            public Swap(int _) { a = GuiStyle.DialogStrongBgColor; b = GuiStyle.DialogDefaultBgColor; c = GuiStyle.DialogHighlightColor; d = GuiStyle.DialogDefaultTextColor; e = GuiStyle.DialogLightBgColor; f = GuiStyle.DialogBorderColor; GuiStyle.DialogStrongBgColor = C(0x191230); GuiStyle.DialogDefaultBgColor = C(0x5A488F); GuiStyle.DialogHighlightColor = C(0x8B5CF6, .5); GuiStyle.DialogDefaultTextColor = (double[])Text.Clone(); GuiStyle.DialogLightBgColor = C(0x2C2150); GuiStyle.DialogBorderColor = C(0x4A3A7A); }
            public void Dispose() { GuiStyle.DialogStrongBgColor = a; GuiStyle.DialogDefaultBgColor = b; GuiStyle.DialogHighlightColor = c; GuiStyle.DialogDefaultTextColor = d; GuiStyle.DialogLightBgColor = e; GuiStyle.DialogBorderColor = f; }
        }
        public static void Field(Context x, double l, double t, double w, double h, double[] line = null) { double p = Math.Max(1, Math.Round(S(1))); x.NewPath(); x.Rectangle(l, t, w, h); Set(x, Dark, .92); x.Fill(); x.Rectangle(l + p / 2, t + p / 2, w - p, h - p); x.LineWidth = p; Set(x, line ?? Line); x.Stroke(); }
        /// <summary>Somewhere for the game's own drawing to go when we only want what it works out on the way.</summary>
        public static void Unseen(ImageSurface like, Action<Context, ImageSurface> draw) { using var s = new ImageSurface(Format.Argb32, like.Width, like.Height); using var x = GuiElement.GenContext(s); draw(x, s); }
    }

    /// <summary>The window itself.</summary>
    internal class LookBack : GuiElement
    {
        readonly bool title, faint;
        /// <summary>faint: a panel that lies over the game while you play, so more of the world shows through.</summary>
        public LookBack(ICoreClientAPI capi, ElementBounds b, bool title, bool faint = false) : base(capi, b) { this.title = title; this.faint = faint; }
        public override void ComposeElements(Context x, ImageSurface surface)
        {
            Bounds.CalcWorldBounds(); double l = Bounds.bgDrawX + 1, t = Bounds.bgDrawY + 1, w = Bounds.OuterWidth - 2, h = Bounds.OuterHeight - 3, c = Math.Min(scaled(faint ? 9 : 18), Math.Min(w, h) / 4), p = Math.Max(1.4, scaled(1.7));
            FacetsLook.Cut(x, l, t, w, h, c); using (var g = new LinearGradient(0, t, 0, t + h)) { void Stop(double at, int rgb) { var k = FacetsLook.C(rgb); g.AddColorStop(at, new Color(k[0], k[1], k[2], faint ? .72 : .97)); } Stop(0, 0x241A40); Stop(.3, 0x140F26); Stop(1, 0x0F0B1D); x.SetSource(g); x.Fill(); }
            // The edge, a piece at a time, each running from one color of the gem into the next.
            l += p / 2; t += p / 2; w -= p; h -= p; double r = l + w, b = t + h; var at = new[] { (l + c, t), (r - c, t), (r, t + c), (r, b - c), (r - c, b), (l + c, b), (l, b - c), (l, t + c) }; var of = new[] { FacetsLook.Gold, FacetsLook.Mint, FacetsLook.Teal, FacetsLook.Blue, FacetsLook.Violet, FacetsLook.Pink, FacetsLook.Orange, FacetsLook.Orange };
            x.LineWidth = p; x.LineCap = LineCap.Round; for (int i = 0; i < 8; i++) { var (x0, y0) = at[i]; var (x1, y1) = at[(i + 1) % 8]; x.NewPath(); x.MoveTo(x0, y0); x.LineTo(x1, y1); FacetsLook.Fade(x, x0, y0, x1, y1, of[i], of[(i + 1) % 8], true); } x.LineCap = LineCap.Butt;
            if (title) { x.NewPath(); x.Rectangle(l + scaled(20), Math.Round(t + scaled(41)), w - scaled(40), Math.Max(1, scaled(1))); FacetsLook.Set(x, FacetsLook.Line, .8); x.Fill(); }
        }
    }

    /// <summary>The title with the gem, and the game's cross and menu for moving the window.</summary>
    internal class LookTitle : GuiElementDialogTitleBar
    {
        const double High = 40, Down = 7, In = 8; static readonly FieldInfo cross = F("closeIconRect"), menu = F("menuIconRect"); static FieldInfo F(string n) => typeof(GuiElementDialogTitleBar).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance);
        readonly string title;
        public LookTitle(ICoreClientAPI capi, string text, GuiComposer c, Action close) : base(capi, text, c, close) { title = text; Bounds.fixedHeight = High; }
        public override void ComposeTextElements(Context x, ImageSurface surface)
        {
            using (FacetsLook.Colors()) FacetsLook.Unseen(surface, base.ComposeTextElements);
            double d = scaled(Down); foreach (var f in new[] { cross, menu }) if (f?.GetValue(this) is Rectangled q) { q.Y += d; q.X -= scaled(In); }
            double l = Bounds.drawX + scaled(20), mid = Bounds.drawY + scaled(21.5), icon = scaled(unscaledCloseIconSize), right = Bounds.drawX + Bounds.OuterWidth; FacetsLook.Facets(x, l, mid - scaled(9.5), scaled(21)); FacetsLook.Title(x, title, l + scaled(30), mid, scaled(19), Bounds.OuterWidth - scaled(125));
            x.Operator = Operator.Over; FacetsLook.Set(x, FacetsLook.Dim); right -= scaled(In); double cx = right - icon - scaled(12), cy = Bounds.drawY + scaled(7) + d, cs = icon; x.LineWidth = scaled(2); x.LineCap = LineCap.Round; x.NewPath(); double i = scaled(2); x.MoveTo(cx + i, cy + i); x.LineTo(cx + cs - i, cy + cs - i); x.MoveTo(cx + cs - i, cy + i); x.LineTo(cx + i, cy + cs - i); x.Stroke();
            double mx = right - icon - scaled(unscaledCloseIconSize + 2) - scaled(20); x.NewPath(); for (int n = 0; n < 3; n++) { double y = cy + i + n * (cs - 2 * i) / 2; x.MoveTo(mx + i, y); x.LineTo(mx + cs - i, y); } x.Stroke(); x.LineCap = LineCap.Butt;
        }
        public override void OnMouseUpOnElement(ICoreClientAPI api, MouseEvent a) { using (FacetsLook.Colors()) base.OnMouseUpOnElement(api, a); }
    }

    internal class LookButton : GuiElementTextButton
    {
        public bool Main; bool down; readonly CairoFont font = CairoFont.SmallButtonText(EnumButtonStyle.Small); LoadedTexture still, over, press, off; string drawn; static readonly FieldInfo on = typeof(GuiElementTextButton).GetField("active", BindingFlags.NonPublic | BindingFlags.Instance);
        public LookButton(ICoreClientAPI capi, string text, ActionConsumable click, ElementBounds b) : base(capi, text, CairoFont.SmallButtonText(EnumButtonStyle.Small), CairoFont.SmallButtonText(EnumButtonStyle.Small), click, b) { still = new(capi); over = new(capi); press = new(capi); off = new(capi); }
        public override void BeforeCalcBounds() { }
        public override void ComposeElements(Context ctx, ImageSurface surface) { Bounds.CalcWorldBounds(); Draw(); }
        void Draw()
        {
            drawn = Text; font.WithWeight(Main ? FontWeight.Bold : FontWeight.Normal); var gold = FacetsLook.Night;
            if (Main) { One(ref still, FacetsLook.Gold, FacetsLook.Orange, gold); One(ref over, FacetsLook.C(0xFFE59A), FacetsLook.C(0xFFC56B), gold); One(ref press, FacetsLook.C(0xE0A94B), FacetsLook.C(0xE0A94B), gold); }
            else { One(ref still, FacetsLook.C(0x33265C), FacetsLook.C(0x2A1F4D), FacetsLook.Text); One(ref over, FacetsLook.C(0x4A3885), FacetsLook.C(0x3D2E70), FacetsLook.C(0xFFFFFF)); One(ref press, FacetsLook.C(0x6B46C8), FacetsLook.C(0x5A3BAA), FacetsLook.C(0xFFFFFF)); }
            One(ref off, FacetsLook.C(0x1D1636), FacetsLook.C(0x1D1636), FacetsLook.C(0x7D719F));
        }
        void One(ref LoadedTexture into, double[] a, double[] b, double[] text)
        {
            int w = Math.Max(4, Bounds.OuterWidthInt), h = Math.Max(4, Bounds.OuterHeightInt); using var s = new ImageSurface(Format.Argb32, w, h); using var x = genContext(s); FacetsLook.Hex(x, .5, .5, w - 1, h - 1); FacetsLook.Fade(x, 0, 0, Main ? w : 0, Main ? 0 : h, a, b); FacetsLook.Middle(x, Text, font, text, 0, 0, w, h, Math.Min(scaled(16), w * .24)); generateTexture(s, ref into);
        }
        public override void RenderInteractiveElements(float dt)
        {
            if (!Visible) return; if (drawn != Text) Draw(); var t = !enabled ? off : down || on?.GetValue(this) is true ? press : Bounds.PointInside(api.Input.MouseX, api.Input.MouseY) ? over : still; api.Render.Render2DTexturePremultipliedAlpha(t.TextureId, Bounds);
        }
        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent a) { down = Visible && enabled; base.OnMouseDownOnElement(api, a); }
        public override void OnMouseUp(ICoreClientAPI api, MouseEvent a) { base.OnMouseUp(api, a); down = false; }
        public override void Dispose() { base.Dispose(); still?.Dispose(); over?.Dispose(); press?.Dispose(); off?.Dispose(); }
    }

    internal class LookToggle : GuiElementToggleButton
    {
        LoadedTexture still, over, lit; readonly string text; readonly CairoFont font;
        public LookToggle(ICoreClientAPI capi, string text, CairoFont font, Action<bool> toggle, ElementBounds b) : base(capi, "", text, font, toggle, b, true) { this.text = text; this.font = font; still = new(capi); over = new(capi); lit = new(capi); }
        public override void ComposeElements(Context ctx, ImageSurface surface) { Bounds.CalcWorldBounds(); One(ref still, FacetsLook.C(0x1D1636), FacetsLook.C(0x1D1636), FacetsLook.Text, FacetsLook.Line); One(ref over, FacetsLook.C(0x33265C), FacetsLook.C(0x2A1F4D), FacetsLook.C(0xFFFFFF), FacetsLook.Lilac); One(ref lit, FacetsLook.C(0x7A4FE0), FacetsLook.C(0x2496A0), FacetsLook.C(0xFFFFFF), FacetsLook.Mint); }
        void One(ref LoadedTexture into, double[] a, double[] b, double[] ink, double[] line)
        {
            int w = Math.Max(4, Bounds.OuterWidthInt), h = Math.Max(4, Bounds.OuterHeightInt); double p = Math.Max(1, scaled(1)); using var s = new ImageSurface(Format.Argb32, w, h); using var x = genContext(s); FacetsLook.Cut(x, p / 2, p / 2, w - p, h - p, scaled(5)); FacetsLook.Fade(x, 0, 0, w, h, a, b); FacetsLook.Cut(x, p / 2, p / 2, w - p, h - p, scaled(5)); x.LineWidth = p; FacetsLook.Set(x, line); x.Stroke(); FacetsLook.Middle(x, text, font, ink, 0, 0, w, h, scaled(10)); generateTexture(s, ref into);
        }
        public override void RenderInteractiveElements(float dt) => api.Render.Render2DTexturePremultipliedAlpha((On ? lit : Bounds.PointInside(api.Input.MouseX, api.Input.MouseY) ? over : still).TextureId, Bounds);
        public override void Dispose() { base.Dispose(); still?.Dispose(); over?.Dispose(); lit?.Dispose(); }
    }

    /// <summary>A small cut stone, dark when off and lit when on.</summary>
    internal class LookSwitch : GuiElementSwitch
    {
        LoadedTexture dark, lit; public LookSwitch(ICoreClientAPI capi, Action<bool> toggle, ElementBounds b, double size, double padding) : base(capi, toggle, b, size, padding) { dark = new(capi); lit = new(capi); }
        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            Bounds.CalcWorldBounds(); int w = Math.Max(4, Bounds.OuterWidthInt), h = Math.Max(4, Bounds.OuterHeightInt); double p = scaled(1.6), i = scaled(2) + p;
            using (var s = new ImageSurface(Format.Argb32, w, h)) using (var x = genContext(s)) { FacetsLook.Gem(x, i, i, w - 2 * i, h - 2 * i); FacetsLook.Set(x, FacetsLook.Dark); x.FillPreserve(); x.LineWidth = p; FacetsLook.Set(x, FacetsLook.C(0x6A57A5)); x.Stroke(); generateTexture(s, ref dark); }
            using (var s = new ImageSurface(Format.Argb32, w, h)) using (var x = genContext(s)) { FacetsLook.Gem(x, i, i, w - 2 * i, h - 2 * i); FacetsLook.Fade(x, i, i, w - i, h - i, FacetsLook.Mint, FacetsLook.Violet); x.NewPath(); x.MoveTo(w / 2.0, i); x.LineTo(w - i, h / 2.0); x.LineTo(w / 2.0, h / 2.0); x.ClosePath(); x.SetSourceRGBA(1, 1, 1, .28); x.Fill(); FacetsLook.Gem(x, i, i, w - 2 * i, h - 2 * i); x.LineWidth = p; FacetsLook.Set(x, FacetsLook.C(0xBFF5EC)); x.Stroke(); generateTexture(s, ref lit); }
        }
        public override void RenderInteractiveElements(float dt) => api.Render.Render2DTexturePremultipliedAlpha((On ? lit : dark).TextureId, Bounds);
        public override void Dispose() { base.Dispose(); dark?.Dispose(); lit?.Dispose(); }
    }

    /// <summary>How far something is, from the window's own color into mint.</summary>
    internal class LookBar : GuiElementStatbar
    {
        static readonly FieldInfo at = F("value"), low = F("minValue"), high = F("maxValue"); static FieldInfo F(string n) => typeof(GuiElementStatbar).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance);
        readonly double[] tint; LoadedTexture full; public LookBar(ICoreClientAPI capi, ElementBounds b, double[] color) : base(capi, b, color, false, false) { tint = color; full = new(capi); ShowValueOnHover = false; }
        public override void ComposeElements(Context x, ImageSurface surface)
        {
            Bounds.CalcWorldBounds(); FacetsLook.Field(x, Bounds.drawX, Bounds.drawY, Bounds.OuterWidth, Bounds.OuterHeight);
            bool warm = tint[0] > tint[2]; using var s = new ImageSurface(Format.Argb32, Math.Max(2, Bounds.OuterWidthInt), Math.Max(2, Bounds.OuterHeightInt)); using var c = genContext(s); c.Rectangle(0, 0, s.Width, s.Height); FacetsLook.Fade(c, 0, 0, s.Width, 0, warm ? FacetsLook.Orange : FacetsLook.Violet, warm ? FacetsLook.Gold : FacetsLook.Mint); generateTexture(s, ref full);
        }
        public override void RenderInteractiveElements(float dt)
        {
            float a = (float)at.GetValue(this), l = (float)low.GetValue(this), h = (float)high.GetValue(this); double part = h > l ? Math.Clamp((a - l) / (h - l), 0, 1) : 0, p = Math.Round(scaled(1)); if (part * Bounds.InnerWidth < 1) return;
            api.Render.Render2DTexturePremultipliedAlpha(full.TextureId, (float)(Bounds.renderX + p), (float)(Bounds.renderY + p), (float)((Bounds.OuterWidth - 2 * p) * part), (float)(Bounds.OuterHeight - 2 * p), 50);
        }
        public override void Dispose() { base.Dispose(); full?.Dispose(); }
    }

    internal class LookList : GuiElementDropDown
    {
        public LookList(ICoreClientAPI capi, string[] values, string[] names, int at, SelectionChangedDelegate changed, ElementBounds b, CairoFont font) : base(capi, values, names, at, changed, b, font, false) { }
        public override void ComposeElements(Context x, ImageSurface surface)
        {
            using (FacetsLook.Colors()) FacetsLook.Unseen(surface, base.ComposeElements); FacetsLook.Field(x, Bounds.drawX, Bounds.drawY, Bounds.InnerWidth, Bounds.InnerHeight);
            Arrow(ref arrowDownButtonReleased, false); Arrow(ref arrowDownButtonPressed, true); using var s = new ImageSurface(Format.Argb32, 2, 2); using var c = genContext(s); FacetsLook.Set(c, FacetsLook.Violet, .16); c.Paint(); generateTexture(s, ref highlightTexture);
        }
        void Arrow(ref LoadedTexture into, bool open)
        {
            int w = (int)scaled(20), h = Math.Max(4, (int)Bounds.InnerHeight); using var s = new ImageSurface(Format.Argb32, w, h); using var x = genContext(s); double a = scaled(4.5), m = h / 2.0, c = w / 2.0 - scaled(1), up = open ? -1 : 1; x.NewPath(); x.MoveTo(c - a, m - up * a * .6); x.LineTo(c + a, m - up * a * .6); x.LineTo(c, m + up * a * .8); x.ClosePath(); FacetsLook.Set(x, open ? FacetsLook.Mint : FacetsLook.Lilac); x.Fill(); generateTexture(s, ref into);
        }
        public override void OnMouseDown(ICoreClientAPI api, MouseEvent a) { using (FacetsLook.Colors()) base.OnMouseDown(api, a); }
        public override void OnKeyDown(ICoreClientAPI api, KeyEvent a) { using (FacetsLook.Colors()) base.OnKeyDown(api, a); }
    }

    internal class LookInput : GuiElementTextInput
    {
        public LookInput(ICoreClientAPI capi, ElementBounds b, Action<string> changed, CairoFont font) : base(capi, b, changed, font) { }
        public override void ComposeTextElements(Context x, ImageSurface surface) { FacetsLook.Unseen(surface, base.ComposeTextElements); FacetsLook.Field(x, Bounds.drawX - Bounds.absPaddingX, Bounds.drawY - Bounds.absPaddingY, Bounds.OuterWidth, Bounds.OuterHeight); using var s = new ImageSurface(Format.Argb32, 2, 2); using var c = genContext(s); FacetsLook.Set(c, FacetsLook.Violet, .2); c.Paint(); generateTexture(s, ref highlightTexture); }
    }

    internal class LookField : GuiElement { public LookField(ICoreClientAPI capi, ElementBounds b) : base(capi, b) { } public override void ComposeElements(Context x, ImageSurface surface) { Bounds.CalcWorldBounds(); FacetsLook.Field(x, Bounds.drawX, Bounds.drawY, Bounds.OuterWidth, Bounds.OuterHeight); } }

    internal class LookSlider : GuiElementSlider
    {
        static FieldInfo F(string n) => typeof(GuiElementSlider).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance); static readonly FieldInfo min = F("minValue"), max = F("maxValue"), wide = F("handleWidth"), pad = F("padding"), tip = F("hoverTextTexture"), held = F("mouseDownOnSlider"), over = F("mouseOnSlider");
        LoadedTexture fill, gem; public LookSlider(ICoreClientAPI capi, ActionConsumable<int> changed, ElementBounds b) : base(capi, changed, b) { fill = new(capi); gem = new(capi); }
        public override void ComposeElements(Context x, ImageSurface surface)
        {
            using (FacetsLook.Colors()) FacetsLook.Unseen(surface, base.ComposeElements); double h = scaled(8), g = scaled(20); FacetsLook.Field(x, Bounds.drawX, Math.Round(Bounds.drawY + (Bounds.InnerHeight - h) / 2), Bounds.InnerWidth, Math.Round(h));
            using (var s = new ImageSurface(Format.Argb32, 2, 2)) using (var c = genContext(s)) { FacetsLook.Set(c, FacetsLook.Violet); c.Paint(); generateTexture(s, ref fill); }
            using (var s = new ImageSurface(Format.Argb32, (int)g, (int)g)) using (var c = genContext(s)) { FacetsLook.Gem(c, 1, 1, (int)g - 2, (int)g - 2); FacetsLook.Fade(c, 0, 0, g, g, FacetsLook.Mint, FacetsLook.Teal); FacetsLook.Gem(c, 1, 1, (int)g - 2, (int)g - 2); c.LineWidth = scaled(1); FacetsLook.Set(c, FacetsLook.C(0xD8FFF8)); c.Stroke(); generateTexture(s, ref gem); }
        }
        public override void RenderInteractiveElements(float dt)
        {
            int a = (int)min.GetValue(this), b = (int)max.GetValue(this); double p = (double)pad.GetValue(this), hw = (double)wide.GetValue(this), at = b > a ? (Bounds.InnerWidth - 2 * p - hw / 2) * Math.Clamp((GetValue() - a) / (double)(b - a), 0, 1) : 0, h = Math.Round(scaled(8)), y = Math.Round((Bounds.InnerHeight - h) / 2), mid = Bounds.renderX + at + hw / 2 + p / 2;
            api.Render.Render2DTexturePremultipliedAlpha(fill.TextureId, Bounds.renderX + 1, Bounds.renderY + y + 1, Math.Max(1, mid - Bounds.renderX - 1), h - 2); api.Render.Render2DTexturePremultipliedAlpha(gem.TextureId, (int)(mid - gem.Width / 2.0), (int)(Bounds.renderY + (Bounds.InnerHeight - gem.Height) / 2), gem.Width, gem.Height);
            if ((held.GetValue(this) is true || over.GetValue(this) is true) && tip.GetValue(this) is LoadedTexture { TextureId: > 0 } t) api.Render.Render2DTexturePremultipliedAlpha(t.TextureId, (int)(mid - t.Width / 2.0), (int)(Bounds.renderY - scaled(8) - t.Height), t.Width, t.Height, 300f);
        }
        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent a) { using (FacetsLook.Colors()) base.OnMouseDownOnElement(api, a); }
        public override void OnMouseMove(ICoreClientAPI api, MouseEvent a) { using (FacetsLook.Colors()) base.OnMouseMove(api, a); }
        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs a) { using (FacetsLook.Colors()) base.OnMouseWheel(api, a); }
        public override void Dispose() { base.Dispose(); fill?.Dispose(); gem?.Dispose(); }
    }

    /// <summary>Tabs that share the whole width.</summary>
    internal class LookTabs : GuiElementHorizontalTabs
    {
        readonly LoadedTexture[] still, over, lit; readonly CairoFont font;
        public LookTabs(ICoreClientAPI capi, GuiTab[] tabs, CairoFont font, Action<int> click, ElementBounds b) : base(capi, tabs, font, font, b, click) { this.font = font; LoadedTexture[] New() { var l = new LoadedTexture[tabs.Length]; for (int i = 0; i < l.Length; i++) l[i] = new(capi); return l; } still = New(); over = New(); lit = New(); }
        (int x, int w) Place(int i) { double each = Bounds.InnerWidth / tabs.Length, gap = scaled(4); int a = (int)(i * each), z = (int)((i + 1) * each - (i == tabs.Length - 1 ? 0 : gap)); return (a, Math.Max(4, z - a)); }
        int At(int mx, int my) { if (!Bounds.PointInside(mx, my)) return -1; for (int i = 0; i < tabs.Length; i++) { var (x, w) = Place(i); if (mx >= Bounds.absX + x && mx < Bounds.absX + x + w) return i; } return -1; }
        public override void ComposeTextElements(Context ctx, ImageSurface surface)
        {
            Bounds.CalcWorldBounds(); for (int i = 0; i < tabs.Length; i++) { One(ref still[i], i, FacetsLook.C(0x1D1636), FacetsLook.C(0x1D1636), FacetsLook.Dim, null); One(ref over[i], i, FacetsLook.C(0x3D2E70), FacetsLook.C(0x2A1F4D), FacetsLook.C(0xFFFFFF), null); One(ref lit[i], i, FacetsLook.C(0x4A3885), FacetsLook.C(0x33265C), FacetsLook.C(0xFFFFFF), FacetsLook.Gold); }
            FacetsLook.Set(ctx, FacetsLook.Line, .8); ctx.NewPath(); ctx.Rectangle(Bounds.drawX, Bounds.drawY + Bounds.InnerHeight, Bounds.InnerWidth, Math.Max(1, scaled(1))); ctx.Fill();
        }
        void One(ref LoadedTexture into, int i, double[] a, double[] b, double[] ink, double[] line)
        {
            int w = Place(i).w, h = Math.Max(4, (int)Bounds.InnerHeight); double c = scaled(6); using var s = new ImageSurface(Format.Argb32, w, h); using var x = genContext(s); x.NewPath(); x.MoveTo(0, h); x.LineTo(0, c); x.LineTo(c, 0); x.LineTo(w - c, 0); x.LineTo(w, c); x.LineTo(w, h); x.ClosePath(); FacetsLook.Fade(x, 0, 0, 0, h, a, b);
            if (line != null) { x.NewPath(); x.Rectangle(0, h - Math.Max(2, scaled(2)), w, scaled(3)); FacetsLook.Fade(x, 0, 0, w, 0, FacetsLook.Gold, FacetsLook.Mint); } FacetsLook.Middle(x, tabs[i].Name, font, ink, 0, 0, w, h, scaled(12)); generateTexture(s, ref into);
        }
        public override void RenderInteractiveElements(float dt) { int m = At(api.Input.MouseX, api.Input.MouseY); for (int i = 0; i < tabs.Length; i++) { var (x, w) = Place(i); var t = i == activeElement ? lit[i] : i == m ? over[i] : still[i]; api.Render.Render2DTexturePremultipliedAlpha(t.TextureId, (int)Bounds.renderX + x, (int)Bounds.renderY, w, t.Height); } }
        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs a) { }
        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent a) { int i = At(a.X, a.Y); if (i >= 0) { a.Handled = true; SetValue(i); } }
        public override void Dispose() { base.Dispose(); foreach (var l in new[] { still, over, lit }) foreach (var t in l) t?.Dispose(); }
    }
}
