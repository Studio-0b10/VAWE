// //light against the game's own shader loader and the game's own shaders, on a real (software) OpenGL 4.5: the first //light patches, the game
// compiles all its shaders with our lines, and a made-up church front is drawn with chunkopaque, the shader of all full blocks, and measured.
// xvfb-run -a dotnet run -c Release -p:VSDIR=<client folder>   pictures go to OUT
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using OpenTK.Graphics.OpenGL;
using OpenTK.Windowing.Common;
using OpenTK.Windowing.Desktop;
using SkiaSharp;
using Vawe;
using Vawe.Cui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.Common;

AppDomain.CurrentDomain.AssemblyResolve += (_, a) =>
{
    var n = new AssemblyName(a.Name).Name + ".dll";
    foreach (var d in new[] { "", "Lib", "Mods" }) { var p = Path.Combine(T.Dir, d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
    return null;
};
return T.Run();

class Fake : DispatchProxy
{
    public Dictionary<string, System.Func<object[], object>> Do = new();
    public static X Of<X>(Dictionary<string, System.Func<object[], object>> how) where X : class { var p = Create<X, Fake>(); ((Fake)(object)p).Do = how; return p; }
    protected override object Invoke(MethodInfo m, object[] a) => Do.TryGetValue(m.Name, out var f) ? f(a) : m.ReturnType == typeof(void) || !m.ReturnType.IsValueType ? null : Activator.CreateInstance(m.ReturnType);
}

class Log : LoggerBase { public List<string> Bad = new(); protected override void LogImpl(EnumLogType t, string f, params object[] a) { if (t is EnumLogType.Error or EnumLogType.Warning or EnumLogType.Fatal) { string s = t + ": " + (a?.Length > 0 ? string.Format(f, a) : f); Bad.Add(s); } } }

static class T
{
    public static readonly string Dir = Environment.GetEnvironmentVariable("VSDIR") ?? "/opt/vs/client";
    static readonly string Out = Environment.GetEnvironmentVariable("OUT") ?? "/tmp/light";
    static int good, bad; static readonly Log log = new(); static readonly List<string> chat = new();
    static void Is(string what, bool ok, string more = null) { if (ok) good++; else bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (more == null ? "" : "   " + more)); }
    static X Raw<X>() => (X)RuntimeHelpers.GetUninitializedObject(typeof(X));
    static void Set(object o, string f, object v) { for (var t = o.GetType(); t != null; t = t.BaseType) { var x = t.GetField(f, (BindingFlags)62) ?? t.GetField("<" + f + ">k__BackingField", (BindingFlags)62); if (x != null) { x.SetValue(o, v); return; } } throw new Exception("no field " + f); }

    static bool NoSaving() => false;
    static readonly float[] camera = new float[16]; static readonly DefaultShaderUniforms uni = new();
    static ClientChatLineDelegate say; static IRenderer beat; static BuilderLight light; static CuiSystem sys; static ClientWorldPlayerData data; static EntityPlayer me;

    public static int Run()
    {
        Directory.CreateDirectory(Out);
        GamePaths.DataPath = Path.Combine(Path.GetTempPath(), "lighttest-data"); GamePaths.EnsurePathsExist();
        using var win = new NativeWindow(new NativeWindowSettings { API = ContextAPI.OpenGL, APIVersion = new Version(4, 3), Profile = ContextProfile.Core, StartVisible = false, ClientSize = new OpenTK.Mathematics.Vector2i(64, 64) });
        win.MakeCurrent();
        Console.WriteLine(GL.GetString(StringName.Renderer) + ", OpenGL " + GL.GetString(StringName.Version));

        var plat = Raw<ClientPlatformWindows>();
        var assets = new AssetManager(Path.Combine(Dir, "assets"), EnumAppSide.Client);
        assets.InitAndLoadBaseAssets(log);
        var fields = typeof(ClientPlatformWindows).GetFields((BindingFlags)62);
        Set(plat, "assetManager", assets);
        var logger = fields.First(f => f.Name == "logger"); 
        var h = new Harmony("lighttest");
        h.Patch(AccessTools.PropertyGetter(typeof(ClientPlatformWindows), "Logger"), new HarmonyMethod(typeof(T), nameof(OurLog)));
        foreach (var m in AccessTools.GetDeclaredMethods(typeof(ClientPlatformWindows)).Where(m => m.Name is "CompileShader" or "CreateShaderProgram")) h.Patch(m, transpiler: new HarmonyMethod(typeof(T), nameof(LogThere)));
        ScreenManager.Platform = plat; plat.ShaderUniforms = uni; uni.ColorMapRects4 = new float[160];
        var fb = new List<FrameBufferRef>(); for (int i = 0; i < 24; i++) fb.Add(new FrameBufferRef { Width = 64, Height = 64, ColorTextureIds = new int[4] }); Set(plat, "frameBuffers", fb);

        data = ClientWorldPlayerData.CreateNew(); data.CurrentGameMode = EnumGameMode.Creative;
        me = new EntityPlayer(); me.CameraPos.Set(1000, 100, 1000); me.LocalEyePos = new Vec3d(0, 1.7, 0); data.EntityPlayer = me;
        var game = Raw<ClientMain>(); var player = new ClientPlayer(game); Set(player, "worlddata", data);
        var ints = Fake.Of<ISettingsClass<int>>(new() { ["get_Item"] = a => ClientSettings.ShadowMapQuality });
        var api = Fake.Of<ICoreClientAPI>(new()
        {
            ["get_Logger"] = _ => log, ["ShowChatMessage"] = a => { chat.Add((string)a[0]); return null; },
            ["get_Event"] = _ => events, ["get_Render"] = _ => render, ["get_World"] = _ => world, ["get_Settings"] = _ => settings, ["get_Shader"] = _ => shader, ["get_Ambient"] = _ => ambient
        });
        events = Fake.Of<IClientEventAPI>(new() { ["add_OnSendChatMessage"] = a => { say = (ClientChatLineDelegate)a[0]; return null; }, ["RegisterRenderer"] = a => { beat = (IRenderer)a[0]; return null; }, ["RegisterCallback"] = a => { later = (Action<float>)a[0]; return 0L; } });
        ambient = Fake.Of<IAmbientManager>(new() { ["get_BlendedFogColor"] = _ => air });
        render = Fake.Of<IRenderAPI>(new() { ["get_CameraMatrixOriginf"] = _ => camera, ["get_ShaderUniforms"] = _ => uni });
        blocks = Fake.Of<IBlockAccessor>(new() { ["get_MapSizeY"] = _ => 256 });
        world = Fake.Of<IClientWorldAccessor>(new() { ["get_Player"] = _ => player, ["get_BlockAccessor"] = _ => blocks });
        settings = Fake.Of<ISettings>(new() { ["get_Int"] = _ => ints });
        shader = Fake.Of<IShaderAPI>(new() { ["ReloadShaders"] = _ => { reloads++; return ShaderRegistry.ReloadShaders(); } });
        sys = new CuiSystem();

        plat.UseSSBOs = false; ClientSettings.ShadowMapQuality = 0; ShaderProgramBase.shadowmapQuality = 0; ClientSettings.SSAOQuality = 0; ClientSettings.MaxDynamicLights = 10;
        Is("the game's shaders compile here without us", ShaderRegistry.ReloadShaders(), Bad());
        Scene.Make(Dir);
        var night = Night(); var before = Scene.Draw(night, "1-night-before"); var hallBefore = Scene.Draw(Hall(), "2-hall-before"); var noon = Scene.Draw(Noon(), "3-noon");

        light = new BuilderLight(api, sys);
        Is("nothing is touched before the first //light", !ShaderPrograms.Chunkopaque.HasUniform("vaweLight") && reloads == 0);
        Say("//light"); Is("//light: the words", chat[^1] == "Let there be light.", chat[^1] + " " + Bad());
        Is("  the shaders were loaded again once, all of them compile", reloads == 1 && light.IsOn);
        int with = AccessTools.StaticFieldRefAccess<ShaderProgram[]>(typeof(ShaderRegistry), "shaderPrograms").Count(p => p != null && p.HasUniform("vaweLight")); Is("  shaders with our lines", with >= 11, with + "");
        Same("  before it comes up the picture is as it was, to the bit", before, Scene.Draw(night, null));
        for (int i = 0; i < 60; i++) beat.OnRenderFrame(1 / 60f, EnumRenderStage.Before);
        var lit = Scene.Draw(night, "4-night-light"); var hall = Scene.Draw(Hall(), "5-hall-light");
        foreach (var (name, x, y) in Scene.Spots)
        {
            var (b, l, n) = (Scene.At(before, x, y), Scene.At(lit, x, y), Scene.At(noon, x, y));
            Is($"  {name}: night {Rgb(b)}, with the light {Rgb(l)}, at noon {Rgb(n)}", Sum(l) > 3 * Sum(b) && Sum(l) > .8 * Sum(n) && Hue(l, n) < .03, $"color off by {Hue(l, n):0.000}");
        }
        Is("  a dark hall", Mean(hall) > 8 * Mean(hallBefore) && Mean(hall) > 60, $"mean brightness {Mean(hallBefore):0.0} before, {Mean(hall):0.0} with it");
        Is("  hardly anything is blown out to white", lit.Count(c => c.Red > 250 && c.Green > 250 && c.Blue > 250) < lit.Length / 500);
        Say("//light 30"); Say("//light 5"); Is("//light 5 is a small one", Mean(Scene.Draw(night, null)) < Mean(lit) / 2); Say("//light 200"); Is("//light 200 says the same words", chat[^1] == "Let there be light."); Scene.Draw(night, "6-night-light-200");
        foreach (var w in new[] { "4", "501", "-3", "bright", "1.5" }) { Say("//light " + w); Is("//light " + w + " explains", chat[^1].StartsWith("VAWE: //light puts") && light.IsOn); }
        Is("no second loading of the shaders", reloads == 1);
        Say("//light"); Is("//light again: off", !light.IsOn && chat[^1] == "VAWE: the light is off.");
        Run(60); Same("  and the picture is as before, to the bit", before, Scene.Draw(night, null));
        Say("//light off"); Is("off when it is off", chat[^1] == "VAWE: the light is off already.");

        Say("//light area"); Is("//light area without a marked area", !light.IsOn && chat[^1].Contains("mark an area"));
        sys.State = new CuiState { Selection = new CuiBox(980, 100, 956, 991, 125, 975) }; // the left tower
        Say("//light area"); Run(60); var part = Scene.Draw(night, "7-night-area");
        var (_, lx, ly) = Scene.Spots[0]; var (_, rx, ry) = Scene.Spots[3];
        Is("//light area: inside bright, outside dark", light.IsOn && Sum(Scene.At(part, lx, ly)) > 3 * Sum(Scene.At(before, lx, ly)) && Sum(Scene.At(part, rx, ry)) < 1.3 * Sum(Scene.At(before, rx, ry)), Rgb(Scene.At(part, lx, ly)) + " / " + Rgb(Scene.At(part, rx, ry)));
        Is("  it says what is lit", chat[^1].StartsWith("Let there be light. Full daylight on the marked area, 12 by 20 blocks") && chat[^1].Contains("all the way up"), chat[^1]);
        // Jay's way: the ground is marked, four blocks high, the building stands far above that
        sys.State = new CuiState { Selection = new CuiBox(960, 98, 940, 1040, 101, 1005) };
        Say("//light area"); Run(60); var ground = Scene.Draw(night, "8-night-ground-marked");
        foreach (var (name, x, y) in Scene.Spots)
        {
            var (l, g, n) = (Scene.At(lit, x, y), Scene.At(ground, x, y), Scene.At(noon, x, y));
            Is($"  {name}: //light {Rgb(l)}, with only the ground marked {Rgb(g)}, at noon {Rgb(n)}", Sum(g) >= Sum(l) && Sum(g) > .9 * Sum(n) && Sum(g) < 1.35 * Sum(n) && Hue(g, n) < .05, $"color off by {Hue(g, n):0.000}");
        }
        Is("  hardly anything is blown out to white", ground.Count(c => c.Red > 250 && c.Green > 250 && c.Blue > 250) < ground.Length / 200, ground.Count(c => c.Red > 250 && c.Green > 250 && c.Blue > 250) + "");
        var day = Scene.Draw(Noon(), "9-noon-ground-marked"); Is("  left on until noon it is hardly brighter than the day", Mean(day) < 1.15 * Mean(noon) && Mean(day) >= Mean(noon), $"{Mean(noon):0.0} / {Mean(day):0.0}");
        sys.State = new CuiState { Selection = new CuiBox(980, 100, 956, 991, 125, 975) }; Say("//light area");
        sys.State = null; me.CameraPos.Add(3, 2, -4); night.shift = new Vec3f(-3, -2, 4); var moved = Scene.Draw(night, null); Say("//light off"); Run(60); var movedDark = Scene.Draw(night, null); night.shift = new Vec3f(); me.CameraPos.Add(-3, -2, 4);
        Is("  it stays on the area when I walk and the mark is gone", Mean(moved) > 1.5 * Mean(movedDark), $"{Mean(movedDark):0.0} / {Mean(moved):0.0}");
        sys.State = new CuiState { Selection = new CuiBox(980, 100, 956, 991, 125, 975) }; Say("//light area"); Say("//light"); Is("//light after //light area: the one that comes along", light.IsOn && chat[^1] == "Let there be light.");
        data.CurrentGameMode = EnumGameMode.Survival; Run(60); Is("survival puts it out", !light.IsOn); Same("  the picture is as before", before, Scene.Draw(night, null));
        Say("//light"); Is("  and it stays out there", !light.IsOn && chat[^1].Contains("creative and spectator"));
        data.CurrentGameMode = EnumGameMode.Creative; Run(5); Is("  back in creative it waits to be asked", !light.IsOn);
        data.CurrentGameMode = EnumGameMode.Spectator; Say("//light"); Is("spectator has it", light.IsOn); Run(60);
        string other = "hello //light"; var no = EnumHandling.PassThrough; say(0, ref other, ref no); Is("other chat goes its way", no == EnumHandling.PassThrough);

        // every kind of graphics setting: the game puts them into the shaders as it loads them
        foreach (var (ssbo, shadows, ssao, dyn, glow) in new[] { (true, 0, 0, 10, true), (true, 2, 2, 10, true), (false, 1, 1, 0, false), (true, 4, 2, 100, true), (true, 0, 0, 0, false) })
        {
            plat.UseSSBOs = ssbo; ClientSettings.ShadowMapQuality = shadows; ClientSettings.SSAOQuality = ssao; ClientSettings.MaxDynamicLights = dyn; ClientSettings.LiquidFoamAndShinyEffect = glow; log.Bad.Clear();
            Is($"all shaders compile: SSBO {ssbo}, shadows {shadows}, SSAO {ssao}, moving lights {dyn}, shiny {glow}", ShaderRegistry.ReloadShaders() && ShaderPrograms.Chunkopaque.HasUniform("vaweLight"), Bad());
        }
        plat.UseSSBOs = false; ClientSettings.ShadowMapQuality = 0; ClientSettings.SSAOQuality = 0; ClientSettings.MaxDynamicLights = 10; ClientSettings.LiquidFoamAndShinyEffect = true; ShaderRegistry.ReloadShaders();
        Is("it still shines after the game loaded its shaders again", Mean(Scene.Draw(night, null)) > 3 * Mean(before));

        // what it costs the processor: each time a shader is taken up
        double Time() { var p = ShaderPrograms.Chunkopaque; var w = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 20000; i++) { p.Use(); p.Stop(); } GL.Finish(); return w.Elapsed.TotalMilliseconds / 20; }
        double Frame() { Scene.Draw(night, null); var w = System.Diagnostics.Stopwatch.StartNew(); for (int i = 0; i < 40; i++) Scene.Draw(night, null); return w.Elapsed.TotalMilliseconds / 40; }
        double picOn = Frame(); Time(); double on = Time(); Say("//light off"); Run(60); double off = Time(), picOff = Frame();
        light.Dispose(); ShaderRegistry.ReloadShaders(); Is("after the world is left the shaders are the game's own again", !ShaderPrograms.Chunkopaque.HasUniform("vaweLight")); Same("  the same picture", before, Scene.Draw(night, null));
        Time(); double plain = Time(), pic = Frame(); Console.WriteLine($"      one picture, drawn by the processor instead of a graphics card: {pic:0.0} ms without us, {picOff:0.0} with it off, {picOn:0.0} with it on");Console.WriteLine($"      taking up a shader 1000 times: {plain:0.00} ms without us, {off:0.00} with it off, {on:0.00} with it on");

        // a shader pack that does applyLight its own way under another name: say no and leave everything as it was
        broke = true; h.Patch(AccessTools.Method(typeof(ShaderRegistry), "LoadShader"), postfix: new HarmonyMethod(typeof(T), nameof(OtherPack)) { priority = Priority.First });
        light = new BuilderLight(api, sys); Say("//light"); Is("with shaders that have no applyLight it says so and nothing is on", !light.IsOn && chat[^1].Contains("not possible"), chat[^1]);
        Console.WriteLine($"{good} passed, {bad} failed"); if (bad == 0) Console.WriteLine("ALL PASSED");
        return bad == 0 ? 0 : 1;
    }
    static bool broke;
    static void OtherPack(ShaderProgram program) { if (broke && program.VertexShader?.Code != null) program.VertexShader.Code = program.VertexShader.Code.Replace("applyLight(", "otherLight("); }
    static IClientEventAPI events; static IRenderAPI render; static IClientWorldAccessor world; static ISettings settings; static IShaderAPI shader; static IAmbientManager ambient; static IBlockAccessor blocks; static readonly Vec4f air = new(1, 1, 1, 1); static int reloads;

    static string Bad() { var s = string.Join(" | ", log.Bad.Take(3)); log.Bad.Clear(); return s.Length > 600 ? s[..600] : s; }
    static bool OurLog(ref ILogger __result) { __result = log; return false; }
    static void Out2(object _, string f, object[] a) => log.Error(f, a);
    static IEnumerable<CodeInstruction> LogThere(IEnumerable<CodeInstruction> code)
    { // the platform's own log needs files: ours instead
        foreach (var c in code) { yield return c; if (c.opcode == System.Reflection.Emit.OpCodes.Ldfld && (c.operand as FieldInfo)?.Name == "logger") { yield return new(System.Reflection.Emit.OpCodes.Pop); yield return CodeInstruction.Call(typeof(T), nameof(L)); } }
    }
    static ILogger L() => log;
    static void Run(int n) { for (int i = 0; i < n; i++) beat.OnRenderFrame(1 / 60f, EnumRenderStage.Before); }
    static Action<float> later; // the first //light says that it takes a moment, then loads
    static void Say(string s) { var e = EnumHandling.PassThrough; say(0, ref s, ref e); if (e != EnumHandling.PreventDefault) Is(s + " stays here", false);
        if (later is { } go) { Is("the first " + s + " says first that it takes a moment", chat[^1].Contains("getting the light ready") && !light.IsOn, chat[^1]); say(0, ref s, ref e); Is("  typed again meanwhile: wait", chat[^1].Contains("one moment")); later = null; go(0); }
    }
    static void Same(string what, SKColor[] a, SKColor[] b) => Is(what, a.AsSpan().SequenceEqual(b), a.Zip(b).Count(p => p.First != p.Second) + " pixels differ");
    static string Rgb(double[] c) => string.Join(",", c.Select(v => v.ToString("0"))); static double Sum(double[] c) => c.Sum();
    static double Mean(SKColor[] p) => p.Average(c => (c.Red + c.Green + c.Blue) / 3.0);
    static double Hue(double[] a, double[] b) => Enumerable.Range(0, 3).Max(i => Math.Abs(a[i] / a.Sum() - b[i] / b.Sum()));

    // ambient light and fog as the game's AmbientManager gives them, about: a clear night with a moon low behind the church, and noon
    static Look Night() => new() { Ambient = new(.17f, .19f, .26f), Fog = new(.03f, .035f, .06f), Sun = new Vec3f(.3f, .5f, -.8f).Normalize() };
    static Look Noon() => new() { Ambient = new(.95f, .95f, .95f), Fog = new(.6f, .7f, .85f), Sun = new Vec3f(.3f, .75f, .6f).Normalize(), Shadow = 1 };
    static Look Hall() => new() { Ambient = new(.17f, .19f, .26f), Fog = new(.03f, .035f, .06f), Sun = new Vec3f(.3f, .5f, -.8f).Normalize(), Hall = true };

    public class Look { public Vec3f Ambient, Fog, Sun, shift = new(); public bool Hall; public float Shadow; }

    static class Scene
    {
        const int W = 1280, H = 720;
        static int fbo, tex, vaoOut, vaoHall, nOut, nHall;
        static readonly string[] stones = { "brick/granite1", "brick/chalk1", "brick/slate1", "brick/sandstone1", "polishedrock/peridotite", "rock/granite1" };
        // points on the front, in pixels: found by eye, kept away from edges
        public static readonly (string, int, int)[] Spots = { ("yellow tower, 38 blocks away", 440, 300), ("gray front, 41 blocks away", 545, 330), ("white gable, 41 blocks away", 630, 210), ("the other tower", 810, 300), ("the ground 8 blocks ahead", 640, 660) };
        static readonly List<float> v = new(); static readonly List<int> f = new();

        static void Face(float x, float y, float z, BlockFacing side, int stone, float sky)
        {
            int flags = side.NormalPackedFlags; var n = side.Normali; Vec3f a, b, o;
            if (n.X != 0) { o = new(n.X > 0 ? 1 : 0, 0, 0); a = new(0, 0, 1); b = new(0, 1, 0); } else if (n.Y != 0) { o = new(0, n.Y > 0 ? 1 : 0, 0); a = new(1, 0, 0); b = new(0, 0, 1); } else { o = new(0, 0, n.Z > 0 ? 1 : 0); a = new(1, 0, 0); b = new(0, 1, 0); }
            foreach (var (s, t) in new[] { (0, 0), (1, 0), (1, 1), (0, 0), (1, 1), (0, 1) })
            { v.AddRange(new[] { x + o.X + a.X * s + b.X * t, y + o.Y + a.Y * s + b.Y * t, z + o.Z + a.Z * s + b.Z * t, (stone + .02f + s * .96f) / stones.Length, 1 - t, sky }); f.Add(flags); }
        }
        static void Box(int x1, int y1, int z1, int x2, int y2, int z2, int stone, float sky = 1)
        {
            for (int x = x1; x < x2; x++) for (int y = y1; y < y2; y++) for (int z = z1; z < z2; z++)
            {
                if (x == x1) Face(x, y, z, BlockFacing.WEST, stone, sky); if (x == x2 - 1) Face(x, y, z, BlockFacing.EAST, stone, sky);
                if (y == y1) Face(x, y, z, BlockFacing.DOWN, stone, sky); if (y == y2 - 1) Face(x, y, z, BlockFacing.UP, stone, sky);
                if (z == z1) Face(x, y, z, BlockFacing.NORTH, stone, sky); if (z == z2 - 1) Face(x, y, z, BlockFacing.SOUTH, stone, sky);
            }
        }
        static (int, int) Load()
        {
            int vao = GL.GenVertexArray(), a = GL.GenBuffer(), b = GL.GenBuffer(); GL.BindVertexArray(vao);
            GL.BindBuffer(BufferTarget.ArrayBuffer, a); GL.BufferData(BufferTarget.ArrayBuffer, v.Count * 4, v.ToArray(), BufferUsageHint.StaticDraw);
            GL.VertexAttribPointer(0, 3, VertexAttribPointerType.Float, false, 24, 0); GL.VertexAttribPointer(1, 2, VertexAttribPointerType.Float, false, 24, 12); GL.EnableVertexAttribArray(0); GL.EnableVertexAttribArray(1);
            // light: no lamp, only the sky's share
            var l = new float[v.Count / 6 * 4]; for (int i = 0; i < v.Count / 6; i++) l[i * 4 + 3] = v[i * 6 + 5];
            int c = GL.GenBuffer(); GL.BindBuffer(BufferTarget.ArrayBuffer, c); GL.BufferData(BufferTarget.ArrayBuffer, l.Length * 4, l, BufferUsageHint.StaticDraw); GL.VertexAttribPointer(2, 4, VertexAttribPointerType.Float, false, 16, 0); GL.EnableVertexAttribArray(2);
            GL.BindBuffer(BufferTarget.ArrayBuffer, b); GL.BufferData(BufferTarget.ArrayBuffer, f.Count * 4, f.ToArray(), BufferUsageHint.StaticDraw); GL.VertexAttribIPointer(3, 1, VertexAttribIntegerType.Int, 4, IntPtr.Zero); GL.EnableVertexAttribArray(3);
            GL.DisableVertexAttribArray(4); GL.VertexAttribI1(4, 0);
            int n = f.Count; v.Clear(); f.Clear(); return (vao, n);
        }
        public static void Make(string dir)
        {
            // outdoors: ground, a front 26 wide with two towers, a gable, a door, steps. I stand at 0,0,0 and look north (-z)
            for (int x = -70; x < 70; x++) for (int z = -90; z < 8; z++) Face(x, -1, z, BlockFacing.UP, 5, 1);
            Box(-9, 0, -44, 9, 18, -41, 0); Box(-3, 18, -44, 3, 24, -41, 1); Box(-6, 18, -44, 6, 21, -41, 1);
            Box(-16, 0, -45, -9, 30, -38, 3); Box(9, 0, -45, 16, 30, -38, 3); Box(-15, 30, -44, -10, 36, -39, 2); Box(10, 30, -44, 15, 36, -39, 2);
            Box(-9, 13, -42, 9, 14, -40, 1); Box(-4, 0, -42, 4, 9, -40, 1); Box(-3, 0, -41, 3, 8, -39, 4); Box(-6, 0, -40, 6, 1, -36, 2);
            Box(24, 0, -66, 34, 12, -60, 0); Box(-40, 0, -80, -30, 14, -72, 1);
            (vaoOut, nOut) = Load();
            // a hall without any daylight: 16 wide, 14 high, 60 deep, pillars
            for (int z = -60; z < 4; z++) { for (int x = -8; x < 8; x++) { Face(x, -1, z, BlockFacing.UP, 2, 0); Face(x, 13, z, BlockFacing.DOWN, 1, 0); } for (int y = 0; y < 13; y++) { Face(-9, y, z, BlockFacing.EAST, 0, 0); Face(8, y, z, BlockFacing.WEST, 3, 0); } }
            for (int x = -8; x < 8; x++) for (int y = 0; y < 13; y++) Face(x, y, -61, BlockFacing.SOUTH, 1, 0);
            for (int z = -8; z > -60; z -= 8) { Box(-6, 0, z, -4, 13, z + 2, 1, 0); Box(4, 0, z, 6, 13, z + 2, 1, 0); }
            (vaoHall, nHall) = Load();

            tex = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, tex); GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, 32 * stones.Length, 32, 0, PixelFormat.Bgra, PixelType.UnsignedByte, IntPtr.Zero);
            for (int i = 0; i < stones.Length; i++)
            {
                using var raw = SKBitmap.Decode(Path.Combine(dir, "assets/survival/textures/block/stone", stones[i] + ".png")); using var bmp = new SKBitmap(new SKImageInfo(raw.Width, raw.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul)); raw.CopyTo(bmp, SKColorType.Bgra8888);
                using var cut = new SKBitmap(new SKImageInfo(32, 32, SKColorType.Bgra8888, SKAlphaType.Unpremul)); for (int y = 0; y < 32; y++) for (int x = 0; x < 32; x++) cut.SetPixel(x, y, bmp.GetPixel(x % bmp.Width, y % bmp.Height));
                GL.TexSubImage2D(TextureTarget.Texture2D, 0, 32 * i, 0, 32, 32, PixelFormat.Bgra, PixelType.UnsignedByte, cut.GetPixels());
            }
            GL.GenerateMipmap(GenerateMipmapTarget.Texture2D);
            fbo = GL.GenFramebuffer(); GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
            for (int i = 0; i < 2; i++) { int c = GL.GenTexture(); GL.BindTexture(TextureTarget.Texture2D, c); GL.TexImage2D(TextureTarget.Texture2D, 0, PixelInternalFormat.Rgba8, W, H, 0, PixelFormat.Bgra, PixelType.UnsignedByte, IntPtr.Zero); GL.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, 9729); GL.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0 + i, TextureTarget.Texture2D, c, 0); }
            int d = GL.GenRenderbuffer(); GL.BindRenderbuffer(RenderbufferTarget.Renderbuffer, d); GL.RenderbufferStorage(RenderbufferTarget.Renderbuffer, RenderbufferStorage.DepthComponent24, W, H); GL.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, d);
            GL.DrawBuffers(2, new[] { DrawBuffersEnum.ColorAttachment0, DrawBuffersEnum.ColorAttachment1 });
        }
        public static SKColor[] Draw(Look k, string name)
        {
            // the camera as the game makes it: the feet are the origin, the eye 1.7 higher, looking up a little and to the right
            var m = Mat4f.Create(); Mat4f.RotateX(m, m, -.16f); Mat4f.RotateY(m, m, k == null ? 0 : .02f); Mat4f.Translate(m, m, 0, -1.7f, 0); Array.Copy(m, camera, 16);
            var p = Mat4f.Create(); Mat4f.Perspective(p, 1.13f, W / (float)H, .1f, 3000);
            uni.LightPosition3D.Set(k.Sun.X, k.Sun.Y, k.Sun.Z); uni.ZNear = .1f; uni.ZFar = 3000; uni.DropShadowIntensity = k.Shadow; air.Set(k.Fog.X, k.Fog.Y, k.Fog.Z, 1); uni.FogSphereQuantity = 0; uni.PointLightsCount = 0; uni.FlagFogDensity = 0;
            GL.BindFramebuffer(FramebufferTarget.Framebuffer, fbo); GL.Viewport(0, 0, W, H); GL.Enable(EnableCap.DepthTest); GL.Disable(EnableCap.CullFace); GL.Disable(EnableCap.Blend);
            GL.ClearColor(k.Fog.X, k.Fog.Y, k.Fog.Z, 1); GL.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
            var s = ShaderPrograms.Chunkopaque; s.Use();
            s.Uniform("rgbaFogIn", new Vec4f(k.Fog.X, k.Fog.Y, k.Fog.Z, 1)); s.Uniform("rgbaAmbientIn", k.Ambient); s.Uniform("fogDensityIn", .00125f); s.Uniform("fogMinIn", 0f); s.Uniform("origin", k.shift); s.Uniform("viewDistance", 512f); s.Uniform("viewDistanceLod0", 400f);
            s.UniformMatrix("projectionMatrix", p); s.UniformMatrix("modelViewMatrix", m); s.Uniform("alphaTest", .05f); s.Uniform("haxyFade", 0); s.Uniform("cameraUnderwater", 1f);
            s.BindTexture2D("terrainTex", tex, 0); s.BindTexture2D("terrainTexLinear", tex, 1);
            GL.BindVertexArray(k.Hall ? vaoHall : vaoOut); GL.DrawArrays(PrimitiveType.Triangles, 0, k.Hall ? nHall : nOut); s.Stop();
            using var bmp = new SKBitmap(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Opaque)); GL.ReadBuffer(ReadBufferMode.ColorAttachment0); GL.ReadPixels(0, 0, W, H, PixelFormat.Bgra, PixelType.UnsignedByte, bmp.GetPixels());
            var err = GL.GetError(); if (err != ErrorCode.NoError) Is("no OpenGL errors", false, err.ToString());
            var up = new SKBitmap(bmp.Info); using (var c = new SKCanvas(up)) { c.Scale(1, -1, 0, H / 2f); c.DrawBitmap(bmp, 0, 0); }
            if (name != null) { using var o = File.Create(Path.Combine(Out, name + ".png")); up.Encode(o, SKEncodedImageFormat.Png, 90); }
            return up.Pixels;
        }
        public static double[] At(SKColor[] px, int x, int y)
        {
            double r = 0, g = 0, b = 0; int n = 0; for (int i = -12; i <= 12; i++) for (int j = -12; j <= 12; j++) { var c = px[(y + j) * W + x + i]; r += c.Red; g += c.Green; b += c.Blue; n++; }
            return new[] { r / n, g / n, b / n };
        }
    }
}
