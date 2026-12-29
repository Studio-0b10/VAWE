// My Creative Mode against the game's own client code, without a screen: the real key handling (ClientMain.OnKeyDown, HotkeyManager,
// SystemPlayerControl), the real player physics and the real landing, in a small flat world. Nothing of the mod is copied here.
// dotnet run -c Release -p:VSDIR=<client folder> -p:VAWE=<Vawe.dll>
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vawe.Cui;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Client;
using Vintagestory.Client.NoObf;
using Vintagestory.GameContent;

AppDomain.CurrentDomain.AssemblyResolve += (_, a) =>
{
    var n = new AssemblyName(a.Name).Name + ".dll";
    foreach (var d in new[] { "", "Lib", "Mods" }) { var p = Path.Combine(Rig.Dir, d, n); if (File.Exists(p)) return Assembly.LoadFrom(p); }
    return null;
};
Rig.Dir = Environment.GetEnvironmentVariable("VSDIR") ?? "/opt/vs/client";
return Tests.Run();

/// <summary>Answers an interface from a table of names; everything else gives the default.</summary>
class Fake : DispatchProxy
{
    public Dictionary<string, System.Func<object[], object>> Do = new();
    public static T Of<T>(Dictionary<string, System.Func<object[], object>> how) where T : class { var p = Create<T, Fake>(); ((Fake)(object)p).Do = how; return p; }
    protected override object Invoke(MethodInfo m, object[] a)
    {
        if (Do.TryGetValue(m.Name, out var f)) return f(a);
        return m.ReturnType == typeof(void) || !m.ReturnType.IsValueType ? null : Activator.CreateInstance(m.ReturnType);
    }
}


static class Rig
{
    public static string Dir;
    public static long Ms = 100000; public static bool Grabbed = true; public static double Frac;
    public static ClientMain Game; public static EntityPlayer Me; public static ClientWorldPlayerData Data; public static EntityBehaviorPlayerPhysics Physics;
    public static SystemPlayerControl Keys; public static LevelFlight Mode; public static CuiSystem Sys; public static ICoreClientAPI Api;
    public static List<System.Action<float>> Ticks = new(); public static KeyEventDelegate Down, Up;
    public static List<GuiDialog> Guis = new(); public static int ChatToggles, ModeAnswers;
    public static readonly Dictionary<(int, int, int), Block> Changed = new();
    public static System.Func<int, int, int, bool> Solid = (x, y, z) => y < 100;
    static readonly Queue<(long at, Packet_PlayerMode mode)> answers = new();
    static readonly Dictionary<int, long> upAt = new(); static long lastUp = -9999; static int lastUpKey;

    static T Raw<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
    public static void Set(object o, string f, object v)
    {
        for (var t = o.GetType(); t != null; t = t.BaseType) { var x = t.GetField(f, (BindingFlags)62); if (x != null) { x.SetValue(o, v); return; } }
        throw new Exception("no field " + f);
    }

    static bool GrabbedNow(ref bool __result) { __result = Grabbed; return false; }
    static bool Send(object __0)
    {
        if (AccessTools.Field(typeof(Packet_Client), "RequestModeChange").GetValue(__0) is Packet_PlayerMode m) answers.Enqueue((Ms + 50, m)); // a server 50 ms away
        return false;
    }
    static bool Words(string key, ref string __result) { __result = key; return false; }
    static bool Skip() => false;

    public static void Start()
    {
        var h = new Harmony("rig");
        var skip = new HarmonyMethod(typeof(Rig), nameof(Skip));
        h.Patch(AccessTools.PropertyGetter(typeof(ClientMain), "MouseGrabbed"), new HarmonyMethod(typeof(Rig), nameof(GrabbedNow)));
        foreach (var m in AccessTools.GetDeclaredMethods(typeof(ClientMain)).Where(m => m.Name == "SendPacketClient")) h.Patch(m, new HarmonyMethod(typeof(Rig), nameof(Send)));
        foreach (var m in AccessTools.GetDeclaredMethods(typeof(ClientMain)).Where(m => m.Name == "ShowChatMessage")) h.Patch(m, skip);
        h.Patch(AccessTools.Method(typeof(EntityPlayer), "OnFallToGround"), skip);
        h.Patch(AccessTools.Method(typeof(Entity), "OnFallToGround"), skip);
        h.Patch(AccessTools.Method(typeof(EntityPlayer), "UpdatePartitioning") ?? AccessTools.Method(typeof(Entity), "UpdatePartitioning"), skip);

        h.Patch(AccessTools.Method(typeof(CuiSystem), "SaveConfig"), skip);
        h.Patch(AccessTools.Method(typeof(Lang), "Get", new[] { typeof(string), typeof(object[]) }), new HarmonyMethod(typeof(Rig), nameof(Words)));

        Game = Raw<ClientMain>();
        foreach (var f in new[] { "KeyboardState", "PreviousKeyboardState", "KeyboardStateRaw" }) Set(Game, f, new bool[512]);
        Set(Game, "InWorldMouseState", new MouseButtonState()); Set(Game, "AllowFreemove", true); Set(Game, "AllowCharacterControl", true);
        Set(Game, "OpenedGuis", Guis); Set(Game, "clientSystems", Array.Empty<ClientSystem>());

        // a world: stone below 100, air above, or what a test says
        Block air = new Block { BlockId = 0, CollisionBoxes = null, SelectionBoxes = null }, stone = new Block { BlockId = 1, BlockMaterial = EnumBlockMaterial.Stone };
        stone.CollisionBoxes = stone.SelectionBoxes = Block.DefaultCollisionSelectionBoxes; stone.Replaceable = 100; air.Replaceable = 9999; air.SideSolid = default;
        Block At(int x, int y, int z) => Changed.TryGetValue((x, y, z), out var c) ? c : Solid(x, y, z) ? stone : air;
        object Get(object[] a) => a[0] is BlockPos p ? (a.Length > 1 && (int)a[1] == 2 ? air : At(p.X, p.Y, p.Z)) : a.Length > 3 && a[3] is int l && l == 2 ? air : a.Length >= 3 ? At((int)a[0], (int)a[1], (int)a[2]) : air;
        var ba = Fake.Of<IBlockAccessor>(new() { ["GetBlock"] = Get, ["GetBlockRaw"] = Get,
            ["WalkBlocks"] = a => { var (lo, hi, act) = ((BlockPos)a[0], (BlockPos)a[1], (System.Action<Block, int, int, int>)a[2]);
                for (int y = lo.Y; y <= hi.Y; y++) for (int x = lo.X; x <= hi.X; x++) for (int z = lo.Z; z <= hi.Z; z++) act(At(x, y, z), x, y, z); return null; } });
        air.CollisionBoxes = null;

        Data = ClientWorldPlayerData.CreateNew(); Data.CurrentGameMode = EnumGameMode.Creative; Data.MoveSpeedMultiplier = 1; Set(Data, "PlayerUID", "me");
        Me = new EntityPlayer(); Me.Code = new AssetLocation("game:player");
        var props = new EntityProperties { Habitat = EnumHabitat.Land, Attributes = new Vintagestory.API.Datastructures.JsonObject(new Newtonsoft.Json.Linq.JObject()) };
        for (var t = typeof(Entity); ; ) { t.GetProperty("Properties", (BindingFlags)62).SetValue(Me, props); break; }
        Me.CollisionBox = new Cuboidf(-0.3f, 0, -0.3f, 0.3f, 1.85f, 0.3f); Me.OriginCollisionBox = Me.CollisionBox.Clone(); Me.SelectionBox = Me.CollisionBox.Clone();
        Data.EntityPlayer = Me;
        var player = new ClientPlayer(Game); Set(player, "worlddata", Data); Set(Game, "player", player);

        var seen = Fake.Of<IWorldIntersectionSupplier>(new() { ["get_blockAccessor"] = _ => ba, ["GetBlock"] = Get, ["IsValidPos"] = _ => true,
            ["GetBlockIntersectionBoxes"] = a => { var p = (BlockPos)a[0]; return At(p.X, p.Y, p.Z).SelectionBoxes; } });
        BlockSelection Trace(Ray ray, BlockFilter f) { var test = new AABBIntersectionTest(seen); test.LoadRayAndPos(ray); return test.GetSelectedBlock((float)ray.Length, f); }
        Hands.Start(h, Game, stone, At, Trace);
        var world = Fake.Of<IClientWorldAccessor>(new() { ["RayTraceForSelection"] = a => { a[2] = Trace(Ray.FromPositions((Vec3d)a[0], (Vec3d)a[1]), (BlockFilter)a[4]); a[3] = null; return null; }, ["get_Player"] = _ => player, ["get_BlockAccessor"] = _ => ba, ["get_ElapsedMilliseconds"] = _ => Ms,
            ["get_Side"] = _ => EnumAppSide.Client, ["PlayerByUid"] = _ => player, ["get_Config"] = _ => new Vintagestory.API.Datastructures.TreeAttribute(), ["get_Rand"] = _ => new Random(1) });
        var input = new InputAPI(Game);
        var core = Raw<ClientCoreAPI>(); Set(core, "inputapi", input);
        Set(core, "eventapi", RuntimeHelpers.GetUninitializedObject(AccessTools.Field(typeof(ClientCoreAPI), "eventapi").FieldType)); Set(Game, "api", core);
        var evType = AccessTools.Field(typeof(ClientCoreAPI), "eventapi").FieldType;
        h.Patch(AccessTools.Method(evType, "TriggerKeyDown"), new HarmonyMethod(typeof(Rig), nameof(OnDown)));
        h.Patch(AccessTools.Method(evType, "TriggerKeyUp"), new HarmonyMethod(typeof(Rig), nameof(OnUp)));
        var ev = Fake.Of<IClientEventAPI>(new() { ["add_KeyDown"] = a => { Down += (KeyEventDelegate)a[0]; return null; }, ["add_KeyUp"] = a => { Up += (KeyEventDelegate)a[0]; return null; },
            ["RegisterGameTickListener"] = a => { Ticks.Add((System.Action<float>)a[0]); return 1L; } });
        var gui = Fake.Of<IGuiAPI>(new() { ["get_OpenedGuis"] = _ => Guis });
        var log = Fake.Of<ILogger>(new() { ["Warning"] = a => { Console.WriteLine("WARNING " + a[0]); Tests.Bad++; return null; } });
        Api = Fake.Of<ICoreClientAPI>(new() { ["get_World"] = _ => world, ["get_Input"] = _ => input, ["get_Event"] = _ => ev, ["get_Gui"] = _ => gui, ["get_Logger"] = _ => log,
            ["get_ElapsedMilliseconds"] = _ => Ms, ["get_Side"] = _ => EnumAppSide.Client });
        Me.World = world; Set(Me, "Api", Api);

        ScreenManager.hotkeyManager = new HotkeyManager();
        Set(ScreenManager.hotkeyManager, "HotKeys", new Vintagestory.API.Datastructures.OrderedDictionary<string, HotKey>());
        ScreenManager.hotkeyManager.RegisterDefaultHotKeys();
        var sh = Raw<SystemHotkeys>(); Set(sh, "game", Game);
        foreach (var (code, m) in new[] { ("fly", "KeyToggleFly"), ("cycleflymodes", "KeyCycleFlyModes"), ("incspeed", "KeyFastSpeed") })
            ScreenManager.hotkeyManager.SetHotKeyHandler(code, (ActionConsumable<KeyCombination>)AccessTools.Method(typeof(SystemHotkeys), m).CreateDelegate(typeof(ActionConsumable<KeyCombination>), sh));
        ScreenManager.hotkeyManager.SetHotKeyHandler("chatdialog", _ => { ChatToggles++; return true; });

        Keys = Raw<SystemPlayerControl>(); Set(Keys, "game", Game); Set(Keys, "prevControls", new EntityControls());
        AccessTools.Method(typeof(SystemPlayerControl), "LoadKeyCodes").Invoke(Keys, null);
        Set(Game, "clientSystems", new ClientSystem[] { Keys });

        Sys = Raw<CuiSystem>(); Sys.Cfg = new CuiConfig();
        input.RegisterHotKey(LevelFlight.FastKey, "fast", GlKeys.Tab, HotkeyType.MovementControls);
        Mode = new LevelFlight(Api, Sys);

        Physics = new EntityBehaviorPlayerPhysics(Me); Set(Physics, "entityPlayer", Me);
        AccessTools.Method(typeof(EntityBehaviorPlayerPhysics), "Init")?.Invoke(Physics, null);
        Set(Physics, "smoothStepping", true);
        AccessTools.Field(typeof(PhysicsBehaviorBase), "collisionTester").SetValue(null, new CachingCollisionTester());
        Me.State = EnumEntityState.Active; Set(Physics, "player", player);
        Physics.SetProperties(props, new Vintagestory.API.Datastructures.JsonObject(new Newtonsoft.Json.Linq.JObject()));
    }
    static bool OnDown(KeyEvent __0) { Down?.Invoke(__0); return false; }
    static bool OnUp(KeyEvent __0) { Up?.Invoke(__0); return false; }

    public static bool Held(GlKeys k) => ((bool[])AccessTools.Field(typeof(ClientMain), "KeyboardState").GetValue(Game))[(int)k];
    public static void Press(GlKeys k, bool shift = false)
    {
        var e = new KeyEvent { KeyCode = (int)k, ShiftPressed = shift };
        if (Ms - lastUp <= 200) e.KeyCode2 = lastUpKey; // as the game window does
        Game.OnKeyDown(e);
    }
    public static void Let(GlKeys k) { lastUp = Ms; lastUpKey = (int)k; Game.OnKeyUp(new KeyEvent { KeyCode = (int)k }); }

    /// <summary>Game time: keys every 20 ms, physics 60 times a second, in the game's order.</summary>
    static double keyClock, physClock;
    public static void Run(double seconds)
    {
        for (double t = 0; t < seconds - 1e-9; t += 1 / 240.0)
        {
            Frac += 1000 / 240.0; long add = (long)Frac; Frac -= add; Ms += add; keyClock += 1 / 240.0; physClock += 1 / 240.0;
            while (answers.Count > 0 && answers.Peek().at <= Ms)
            {
                var m = answers.Dequeue().mode; ModeAnswers++;
                bool F(string n) => (int)AccessTools.Field(typeof(Packet_PlayerMode), n).GetValue(m) > 0;
                Data.FreeMove = F("FreeMove"); Data.NoClip = F("NoClip"); Data.MoveSpeedMultiplier = CollectibleNet((int)AccessTools.Field(typeof(Packet_PlayerMode), "MoveSpeed").GetValue(m));
            }
            if (keyClock >= 0.02) { keyClock -= 0.02; Keys.OnGameTick(0.02f); foreach (var l in Ticks) l(0.02f); }
            if (physClock >= 1 / 60.0) { physClock -= 1 / 60.0; Me.ServerControls.SetFrom(Me.Controls); Physics.OnPhysicsTick(1 / 60f); } // the game keeps these two alike for your own player
        }
    }
    static float CollectibleNet(int v) => (float)AccessTools.Method(AccessTools.TypeByName("Vintagestory.Common.CollectibleNet"), "DeserializeFloat").Invoke(null, new object[] { v });

    /// <summary>Everything let go, standing still.</summary>
    public static void Fresh(bool mc, float speed, double y, bool fly, float pitch = 3.1415927f)
    {
        foreach (var k in new[] { GlKeys.W, GlKeys.A, GlKeys.S, GlKeys.D, GlKeys.Space, GlKeys.LShift, GlKeys.LControl, GlKeys.Tab }) Let(k);
        Guis.Clear(); Changed.Clear(); Grabbed = true; Solid = (x, yy, z) => yy < 100; Run(0.5);
        Sys.Cfg.MyCreativeMode = mc; Data.CurrentGameMode = EnumGameMode.Creative; Run(.2); Data.MoveSpeedMultiplier = speed; Data.FreeMove = fly; Data.NoClip = false;
        Me.Pos.SetPos(1000.5, y, 1000.5); Me.Pos.Motion.Set(0, 0, 0); Me.Pos.Yaw = 0; Me.Pos.Pitch = pitch; Me.OnGround = false; Me.PrevFrameCanStandUp = true; ChatToggles = 0;
        Run(1.2); Me.Pos.SetPos(1000.5, Me.Pos.Y, 1000.5);
    }
    public static double Away => Math.Sqrt(Math.Pow(Me.Pos.X - 1000.5, 2) + Math.Pow(Me.Pos.Z - 1000.5, 2));
    public static double SpeedNow() { double x = Me.Pos.X, z = Me.Pos.Z; Run(0.25); return Math.Sqrt(Math.Pow(Me.Pos.X - x, 2) + Math.Pow(Me.Pos.Z - z, 2)) / 0.25; }
}

static class Tests
{
    public static int Bad; static int good;
    static void Is(string what, bool ok, string saw = "") { if (ok) good++; else Bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + (saw == "" ? "" : "   [" + saw + "]")); }
    static string N(double d) => d.ToString("0.###");
    static void DoubleTap(GlKeys k) { Rig.Press(k); Rig.Run(0.06); Rig.Let(k); Rig.Run(0.08); Rig.Press(k); Rig.Run(0.06); Rig.Let(k); }
    static double Tap(GlKeys k, double s) { Rig.Press(k); Rig.Run(s); Rig.Let(k); Rig.Run(1.5); return Rig.Away; }

    public static int Run()
    {
        Rig.Start();
        var pos = Rig.Me.Pos; double y, v1, v2;
        const float down = 4.08f; // looking steeply down

        Console.WriteLine("-- the game without the switch, for comparison");
        Rig.Fresh(false, 8, 150, true); Console.WriteLine($"      a tap of W (80 ms) at speed 8 carries you {N(Tap(GlKeys.W, .08))} blocks");
        Rig.Fresh(false, 1, 150, true); Rig.Press(GlKeys.W); Rig.Run(2); v1 = Rig.SpeedNow(); Console.WriteLine($"      flying speed 1 = {N(v1)} blocks a second");
        Rig.Fresh(false, 8, 150, true, down); y = pos.Y; Rig.Press(GlKeys.W); Rig.Run(.5); Is("off: forward still dives where you look", pos.Y < y - 1, N(pos.Y - y));
        Rig.Fresh(false, 1, 150, true); Rig.Press(GlKeys.Tab); Rig.Let(GlKeys.Tab); Is("off: Tab still opens the chat window", Rig.ChatToggles == 1);
        Rig.Fresh(false, 8, 100, false); Rig.Press(GlKeys.W); Rig.Run(1); double wildWalk = Rig.SpeedNow(); Console.WriteLine($"      walking with flying speed 8 = {N(wildWalk)} blocks a second");
        Rig.Fresh(false, 1, 100, false); Rig.Press(GlKeys.W); Rig.Run(1); double walk = Rig.SpeedNow();

        Console.WriteLine("-- Tab");
        foreach (float s in new[] { .5f, 1f, 2f, 3f, 8f, 12f })
        {
            Rig.Fresh(true, s, 150, true); Rig.Press(GlKeys.W); Rig.Run(3); v1 = Rig.SpeedNow(); Rig.Press(GlKeys.Tab); Rig.Run(.1); Rig.Let(GlKeys.Tab); Rig.Run(2); v2 = Rig.SpeedNow();
            float to = s switch { < 2.5f => 5, 3 => 6, 8 => 10, _ => s }; Is($"speed {s}: one tap of Tab makes it {to}", Math.Abs(v2 / v1 - to / s) < .05 * to / s && Math.Abs(v1 - 10.6 * s) < 1 * s, $"{N(v1)} to {N(v2)}");
            Rig.Let(GlKeys.W); Rig.Run(1); Rig.Press(GlKeys.W); Rig.Run(3); Is($"speed {s}: back to normal after letting go of W", Math.Abs(Rig.SpeedNow() / v1 - 1) < .05);
            Is($"speed {s}: Tab did not touch the chat window", Rig.ChatToggles == 0);
        }
        Rig.Fresh(true, 1, 150, true); Rig.Press(GlKeys.Tab); Rig.Press(GlKeys.D); Rig.Run(3); Is("held Tab also speeds up sideways", Math.Abs(Rig.SpeedNow() / 10.6 / LevelFlight.FastSpeed - 1) < .05);
        Rig.Fresh(true, 1, 150, true); Rig.Press(GlKeys.LControl); Rig.Press(GlKeys.W); Rig.Run(3); Is("the sprint key does the same", Math.Abs(Rig.SpeedNow() / 10.6 / LevelFlight.FastSpeed - 1) < .05);
        Rig.Fresh(true, 1, 150, true); Rig.Press(GlKeys.W); Rig.Run(.06); Rig.Let(GlKeys.W); Rig.Run(.1); Rig.Press(GlKeys.W); Rig.Run(3); Is("so does a double tap on W", Math.Abs(Rig.SpeedNow() / 10.6 / LevelFlight.FastSpeed - 1) < .05);
        Rig.Fresh(true, 1, 100, false); Rig.Data.CurrentGameMode = EnumGameMode.Survival; Rig.Press(GlKeys.Tab); Rig.Let(GlKeys.Tab); Is("in survival Tab keeps its job", Rig.ChatToggles == 1);

        Console.WriteLine("-- height");
        foreach (float p in new[] { down, 3.1415927f, 2.2f })
        {
            Rig.Fresh(true, 8, 150.37, true, p); y = pos.Y; bool level = true;
            foreach (var k in new[] { GlKeys.W, GlKeys.A, GlKeys.S, GlKeys.D }) { Rig.Press(k); Rig.Press(GlKeys.Tab); for (int i = 0; i < 20; i++) { Rig.Run(.1); level &= pos.Y == y; } Rig.Let(k); Rig.Let(GlKeys.Tab); Rig.Run(.3); level &= pos.Y == y; }
            Is($"WASD at speed 8 with Tab, view tilted {N(p - Math.PI)}: height exactly the same", level, N(pos.Y - y));
        }
        Rig.Fresh(true, 8, 150, true, down); Rig.Guis.Add((GuiDialog)Rig2.Map(EnumDialogType.Dialog)); Rig.Grabbed = false; y = pos.Y; Rig.Press(GlKeys.W); Rig.Run(1);
        Is("map open, looking down: W keeps the height", pos.Y == y && Rig.Away > 20, N(Rig.Away) + " blocks on");
        Rig.Let(GlKeys.W); Rig.Press(GlKeys.Space); Rig.Run(.5); Rig.Let(GlKeys.Space); Rig.Run(.5); v1 = pos.Y; Is("map open: Space goes up", v1 > y + 1, N(v1 - y));
        Rig.Press(GlKeys.LShift); Rig.Run(.5); Rig.Let(GlKeys.LShift); Rig.Run(.5); v2 = pos.Y; Is("map open: Shift goes down", v2 < v1 - 1, N(v2 - v1)); Rig.Run(1); Is("and stays there", pos.Y == v2);
        Rig.Fresh(true, 8, 150, true); Rig.Guis.Add(Rig2.Other()); Rig.Grabbed = false; y = pos.Y; Rig.Press(GlKeys.LShift); Rig.Run(1); Is("inventory open: Shift-click doesn't lower you", pos.Y == y);
        Rig.Fresh(true, 1, 150, true); y = pos.Y; Rig.Press(GlKeys.Space); Rig.Run(2); v1 = pos.Y; Rig.Run(1); Is("Space climbs at full flying speed", Math.Abs(pos.Y - v1 - 10.6) < .7, N(pos.Y - v1));

        foreach (float s in new[] { 1f, 8f })
        {
            Rig.Fresh(true, s, 150, true); Rig.Press(GlKeys.W); Rig.Run(.1); Rig.Press(GlKeys.Tab); Rig.Run(.1); Rig.Let(GlKeys.Tab); Rig.Run(2); v1 = Rig.SpeedNow();
            Rig.Press(GlKeys.Space); Rig.Run(1.2); y = pos.Y; v2 = Rig.SpeedNow(); double up = (pos.Y - y) / .25; Is($"speed {s}, a tap of Tab, W and Space held: up as fast as forward, and forward doesn't slow down", Math.Abs(up / v1 - 1) < .08 && Math.Abs(v2 / v1 - 1) < .05, $"forward {N(v1)}, then {N(v2)}, up {N(up)}");
            Rig.Let(GlKeys.Space); Rig.Run(1); y = pos.Y; Rig.Run(1); Is("  letting go of Space: level again, exactly", pos.Y == y);
        }

        Console.WriteLine("-- normal flying is speed 2");
        Rig.Fresh(false, 1, 150, true); Rig.Sys.Cfg.MyCreativeMode = true; Rig.Run(.3); Is("switched on: speed 2", Rig.Data.MoveSpeedMultiplier == 2); y = Rig.Data.MoveSpeedMultiplier;
        Rig.Press(GlKeys.F2); Rig.Let(GlKeys.F2); Rig.Run(.3); Is("F2 still changes it, and it stays", Rig.Data.MoveSpeedMultiplier == 3, N(Rig.Data.MoveSpeedMultiplier));
        Rig.Data.CurrentGameMode = EnumGameMode.Survival; Rig.Run(.3); Is("into survival: back to 1", Rig.Data.MoveSpeedMultiplier == 1);
        Rig.Data.CurrentGameMode = EnumGameMode.Creative; Rig.Run(.3); Is("back in creative: 2", Rig.Data.MoveSpeedMultiplier == 2);
        Rig.Sys.Cfg.MyCreativeMode = false; Rig.Run(.3); Is("switched off: the speed from before", Rig.Data.MoveSpeedMultiplier == 1 && Rig.Sys.Cfg.SpeedBefore == 0);
        Rig.Sys.Cfg.MyCreativeMode = true; Rig.Run(.3); Rig.Data.MoveSpeedMultiplier = 4; Rig.Set(Rig.Mode, "speedOurs", false); Rig.Run(.3); Is("coming back to a world left at speed 4: still 4", Rig.Data.MoveSpeedMultiplier == 4);
        Rig.Set(Rig.Mode, "speedOurs", false); Rig.Data.CurrentGameMode = EnumGameMode.Survival; Rig.Run(.3); Is("coming back to it in survival: 1", Rig.Data.MoveSpeedMultiplier == 1); Rig.Data.CurrentGameMode = EnumGameMode.Creative; Rig.Sys.Cfg.MyCreativeMode = false; Rig.Run(.3);
        Rig.Data.MoveSpeedMultiplier = 6; Rig.Run(.3); Is("off: your own speed is left alone", Rig.Data.MoveSpeedMultiplier == 6); Rig.Sys.Cfg.MyCreativeMode = true; Rig.Run(.3); v1 = Rig.Data.MoveSpeedMultiplier; Rig.Sys.Cfg.MyCreativeMode = false; Rig.Run(.3); Is("on and off again gives back the 6", v1 == 2 && Rig.Data.MoveSpeedMultiplier == 6);

        Console.WriteLine("-- how far a press carries you (blocks), D held for 80 / 150 / 250 / 400 / 600 ms");
        foreach (float s in new[] { 1f, 2f, 5f, 8f }) foreach (bool mc in new[] { false, true })
        {
            var far = new List<string>(); foreach (double t in new[] { .08, .15, .25, .4, .6 }) { Rig.Fresh(mc, s, 150, true); far.Add(N(Tap(GlKeys.D, t))); }
            Console.WriteLine($"      speed {s}, {(mc ? "MC mode" : "the game")}: " + string.Join(" / ", far));
        }

        Console.WriteLine("-- gliding along a wall with the button held: blocks the game's own clock would get to, out of 100");
        double delay = (float)AccessTools.Method(AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions"), "BuildRepeatDelay").Invoke(RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions")), new object[] { null });
        Console.WriteLine($"      the game places or breaks once every {N(delay)} s");
        foreach (var (what, s, fly) in new[] { ("flying, speed 1", 1f, true), ("flying, speed 2", 2f, true), ("on foot", 1f, false), ("flying, speed 0.4", .4f, true), ("flying, speed 0.3", .3f, true) }) foreach (int fps in new[] { 60, 45 })
        {
            Rig.Fresh(true, s, fly ? 150 : 100, fly); Rig.Press(GlKeys.D); Rig.Run(1.5); double from = Rig.Away, frame = 1.0 / fps, last = -9; var hit = new Dictionary<int, int>(); double t = 0;
            for (; Rig.Away - from < 100 && t < 400; t += frame) { if (t - last >= delay - 1e-6) { last = t; int at = (int)Math.Floor(Rig.Away - from); hit[at] = hit.GetValueOrDefault(at) + 1; } Rig.Run(frame); }
            Console.WriteLine($"      {what}, {fps} pictures a second: {hit.Count} of 100 reached, {hit.Values.Count(v => v > 1)} of them twice, {N(100 / t)} blocks a second");
        }

        Hands.Tests((a, b, c) => Is(a, b, c));

        Console.WriteLine("-- small steps");
        foreach (float s in new[] { 1f, 3f, 8f, 20f })
        {
            Rig.Fresh(true, s, 150, true); v1 = Tap(GlKeys.D, .08); Rig.Fresh(true, s, 150, true); v2 = Tap(GlKeys.S, .15);
            Is($"speed {s}: a tap is a small step", v1 is > .2 and < .8 && v2 is > .4 and < 1.3, $"80 ms {N(v1)}, 150 ms {N(v2)}");
            Rig.Fresh(true, s, 150, true); y = pos.Y; Rig.Press(GlKeys.LShift); Rig.Run(.08); Rig.Let(GlKeys.LShift); Rig.Run(1); Is($"speed {s}: a tap of Shift is a small step down", y - pos.Y is > .2 and < .8, N(y - pos.Y));
        }
        foreach (bool mc in new[] { false, true })
        {
            Rig.Fresh(mc, 8, 150, true); Rig.Press(GlKeys.W); Rig.Run(2); Rig.Let(GlKeys.W); v1 = Rig.Away; Rig.Run(.02); Rig.Run(1.5); v2 = Rig.Away - v1;
            if (mc) Is("speed 8: letting go stops you", v2 < 2.5, N(v2) + " blocks"); else Console.WriteLine($"      without the switch you glide on for {N(v2)} blocks");
        }

        Console.WriteLine("-- landing and walking");
        Rig.Fresh(true, 8, 103, true); Rig.Press(GlKeys.LShift); Rig.Run(1.5); Rig.Let(GlKeys.LShift); Rig.Run(.5); Is("Shift down to the ground: walking", !Rig.Data.FreeMove && Rig.Me.OnGround, "y " + N(pos.Y));
        Rig.Press(GlKeys.W); Rig.Run(1); v1 = Rig.SpeedNow(); Is("walking speed is normal at flying speed 8", Math.Abs(v1 / walk - 1) < .05, $"{N(v1)}, plain walk {N(walk)}, before {N(wildWalk)}"); Rig.Let(GlKeys.W); Rig.Run(.5);
        y = pos.Y; Rig.Press(GlKeys.Space); Rig.Run(.1); Rig.Let(GlKeys.Space); double top = y; for (int i = 0; i < 60; i++) { Rig.Run(.02); top = Math.Max(top, pos.Y); }
        Is("one tap of Space is a plain jump", !Rig.Data.FreeMove && Rig.Me.OnGround && top - y is > .9 and < 1.6 && Math.Abs(pos.Y - y) < .01, "jumped " + N(top - y));
        for (int i = 0; i < 3; i++) { Rig.Press(GlKeys.Space); Rig.Run(.1); Rig.Let(GlKeys.Space); Rig.Run(.7); } Is("jump after jump: still walking", !Rig.Data.FreeMove);
        DoubleTap(GlKeys.Space); Rig.Run(.3); Is("double tap of Space: flying", Rig.Data.FreeMove); y = pos.Y; Rig.Run(1); Is("and you stay up", pos.Y == y && y > 100.2, N(y - 100));
        DoubleTap(GlKeys.Space); Rig.Run(2); Is("double tap again: down and walking", !Rig.Data.FreeMove && Rig.Me.OnGround);
        DoubleTap(GlKeys.Space); Rig.Run(.06); Rig.Press(GlKeys.Space); Rig.Run(.06); Rig.Let(GlKeys.Space); Rig.Run(.5); Is("three quick taps: flying, not off again", Rig.Data.FreeMove);
        // a pillar here, walk over, a pillar there: paste counts from the block your feet are in
        int off = 0, moved = 0; double lowest = 200; var where = new HashSet<(int, int)>();
        for (int i = 0; i < 60; i++)
        {
            Rig.Fresh(true, 8, 100.7 + i * .137, true); Rig.Press(GlKeys.LShift); Rig.Run(1.2); Rig.Let(GlKeys.LShift); Rig.Run(.3);
            for (int step = 0; step < 4; step++)
            {
                double x = pos.X, z = pos.Z; Rig.Press(GlKeys.D); Rig.Run(.3); Rig.Let(GlKeys.D); Rig.Run(.4);
                double went = Math.Sqrt(Math.Pow(pos.X - x, 2) + Math.Pow(pos.Z - z, 2)); if (went is > .6 and < 1.6) moved++;
                lowest = Math.Min(lowest, pos.Y); if (pos.AsBlockPos.Y != 100 || Rig.Data.FreeMove) off++;
            }
        }
        Is("60 landings and 240 steps to the next pillar: feet always in the same layer", off == 0, $"{off} off, lowest {lowest:R}"); Is("a short press on foot is about one block", moved == 240, moved + " of 240");
        Rig.Fresh(true, 1, 100, false); Rig.Press(GlKeys.Tab); Rig.Press(GlKeys.W); Rig.Run(1); v1 = Rig.SpeedNow(); Is("on foot in creative Tab sprints", v1 / walk is > 1.4 and < 2.3, $"{N(walk)} to {N(v1)}");
        Is("and the sprint holds between the game's own key checks", Rig.Me.Controls.Sprint);
        Rig.Let(GlKeys.W); Rig.Let(GlKeys.Tab); Rig.Run(.3); Is("sprint ends with W", !Rig.Me.Controls.Sprint);
        Rig.Fresh(true, 8, 100.02, true); y = pos.Y; Rig.Press(GlKeys.W); Rig.Run(2); Is("skimming over the ground keeps you flying at that height", Rig.Data.FreeMove && pos.Y == y, N(Rig.Away) + " blocks on");
        Rig.Fresh(true, 1, 100, true); y = pos.Y; Rig.Solid = (x, yy, z) => yy < 100 || yy == 100 && Math.Abs(z - 1000) is > 2 and < 10; Rig.Press(GlKeys.W); Rig.Run(2); v1 = pos.Y; Rig.Fresh(true, 1, 100, true); Is("a one-block step in the way doesn't lift you", v1 == y, N(v1 - y));
        Rig.Fresh(true, 8, 120, true); Rig.Data.NoClip = true; Rig.Press(GlKeys.LShift); Rig.Run(4); Is("fly mode through walls (F3) is left alone", Rig.Data.FreeMove && pos.Y < 99, "y " + N(pos.Y));
        Rig.Fresh(false, 1, 100, false); Rig.Fresh(true, 8, 100, false); Rig.Data.CurrentGameMode = EnumGameMode.Survival; Rig.Run(.3); Rig.Press(GlKeys.W); Rig.Run(1); Is("into survival: normal walking speed, not the flying speed", Math.Abs(Rig.SpeedNow() / walk - 1) < .03, N(Rig.SpeedNow()));
        Console.WriteLine("-- reach");
        float ReachNow(bool mc, EnumGameMode mode, float own)
        {
            Rig.Fresh(mc, 1, 150, true); Rig.Data.CurrentGameMode = mode; Rig.Run(.2); Rig.Data.PickingRange = own;
            object[] a = { null }; AccessTools.Method(typeof(LevelFlight), "ShortenReach").Invoke(null, a); float during = Rig.Data.PickingRange;
            AccessTools.Method(typeof(LevelFlight), "GiveReachBack").Invoke(null, a); Is("  and the player's own reach is back afterwards", Rig.Data.PickingRange == own); return during;
        }
        Is("MC mode reaches 6 blocks in creative", ReachNow(true, EnumGameMode.Creative, 100) == 6);
        Is("off: the game's long reach stays", ReachNow(false, EnumGameMode.Creative, 100) == 100);
        Is("survival's reach isn't touched", ReachNow(true, EnumGameMode.Survival, 4.5f) == 4.5f);
        Is("a shorter reach of your own stays", ReachNow(true, EnumGameMode.Creative, 4) == 4);
        Rig.Mode.Dispose(); Rig.Fresh(true, 8, 150, true, down); y = pos.Y; Rig.Press(GlKeys.W); Rig.Run(.5); Is("after leaving the world nothing is left behind", pos.Y < y - 1);

        Console.WriteLine($"{good} passed, {Bad} failed"); if (Bad == 0) Console.WriteLine("ALL PASSED");
        return Bad == 0 ? 0 : 1;
    }
}

static class Rig2
{
    public static GuiDialog Map(EnumDialogType t) { var m = (GuiDialogWorldMap)RuntimeHelpers.GetUninitializedObject(typeof(GuiDialogWorldMap)); Rig.Set(m, "dialogType", t); return m; }
    class Plain : GuiDialog { public Plain() : base(null) { } public override string ToggleKeyCombinationCode => null; }
    public static GuiDialog Other() => (GuiDialog)RuntimeHelpers.GetUninitializedObject(typeof(Plain));
}

/// <summary>The game's own mouse code (SystemMouseInWorldInteractions), picture by picture. Only the world behind it is made up: what is placed or broken is written down.</summary>
static class Hands
{
    static ClientMain game; static SystemMouseInWorldInteractions mouse; static System.Func<int, int, int, Block> at; static System.Func<Ray, BlockFilter, BlockSelection> trace;
    static readonly DummySlot hand = new(); static Block stone; static Block grass, chest;
    public static readonly List<(int x, int y, int z)> Placed = new(), Broken = new();
    static int uses, opened; static bool food;

    public static void Start(Harmony h, ClientMain g, Block s, System.Func<int, int, int, Block> look, System.Func<Ray, BlockFilter, BlockSelection> ray)
    {
        game = g; stone = s; at = look; trace = ray;
        grass = new Block { BlockId = 2, Replaceable = 6500, SelectionBoxes = new[] { new Cuboidf(.1f, 0, .1f, .9f, .8f, .9f) }, CollisionBoxes = null };
        chest = new Block { BlockId = 3, Replaceable = 100, SelectionBoxes = Block.DefaultCollisionSelectionBoxes, CollisionBoxes = Block.DefaultCollisionSelectionBoxes };
        mouse = (SystemMouseInWorldInteractions)RuntimeHelpers.GetUninitializedObject(typeof(SystemMouseInWorldInteractions)); Rig.Set(mouse, "game", game);
        Rig.Set(game, "Blocks", new List<Block> { null, stone, grass, chest });
        Rig.Set(game, "damagedBlocks", new Dictionary<BlockPos, BlockDamage>());
        if (ScreenManager.FrameProfiler == null) ScreenManager.FrameProfiler = new FrameProfilerUtil(_ => { });
        HarmonyMethod M(string n) => new(typeof(Hands), n);
        foreach (var m in AccessTools.GetDeclaredMethods(typeof(Block)).Where(m => m.Name == "GetSounds")) h.Patch(m, M(nameof(Quiet)));
        h.Patch(AccessTools.PropertyGetter(typeof(ClientMain), "BlockAccessor"), M(nameof(World)));
        var t = typeof(SystemMouseInWorldInteractions);
        h.Patch(AccessTools.PropertyGetter(typeof(ClientMain), "InWorldEllapsedMs"), M(nameof(Now)));
        h.Patch(AccessTools.PropertyGetter(typeof(ClientMain), "ElapsedMilliseconds"), M(nameof(Now)));
        h.Patch(AccessTools.Method(typeof(ClientMain), "OnPlayerTryPlace"), M(nameof(Place)));
        h.Patch(AccessTools.Method(typeof(ClientMain), "OnPlayerTryDestroyBlock"), new HarmonyMethod(typeof(Hands), nameof(Break)) { priority = Priority.Last });
        h.Patch(AccessTools.Method(t, "UpdateCurrentSelection"), M(nameof(Select)));
        h.Patch(AccessTools.Method(t, "TryBeginUseBlock"), M(nameof(Open)));
        foreach (var m in AccessTools.GetDeclaredMethods(t).Where(m => m.Name == "TryBeginUseActiveSlotItem")) h.Patch(m, M(m.GetParameters().Length == 2 ? nameof(Use) : nameof(Attack)));
        foreach (var m in AccessTools.GetDeclaredMethods(typeof(ClientPlayerInventoryManager)).Concat(AccessTools.GetDeclaredMethods(AccessTools.TypeByName("Vintagestory.Common.PlayerInventoryManager") ?? typeof(ClientPlayerInventoryManager))).Where(m => m.Name == "get_ActiveHotbarSlot" && !m.IsAbstract)) h.Patch(m, M(nameof(Hand)));
        var player = AccessTools.Field(typeof(ClientMain), "player").GetValue(game);
        Rig.Set(player, "inventoryMgr", RuntimeHelpers.GetUninitializedObject(typeof(ClientPlayerInventoryManager)));
    }
    static bool Quiet(ref BlockSounds __result) { __result = null; return false; }
    static bool World(ref IBlockAccessor __result) { __result = null; return false; }
    static bool Now(ref long __result) { __result = Rig.Ms; return false; }
    static bool Hand(ref ItemSlot __result) { __result = hand; return false; }
    static bool Place(BlockSelection blockSelection, ref bool __result)
    {
        var p = blockSelection.Position; __result = at(p.X, p.Y, p.Z).Replaceable >= 6000; if (!__result) return false;
        Placed.Add((p.X, p.Y, p.Z)); Rig.Changed[(p.X, p.Y, p.Z)] = stone; return false;
    }
    static bool Break(BlockSelection blockSelection) { var p = blockSelection.Position; Broken.Add((p.X, p.Y, p.Z)); Rig.Changed[(p.X, p.Y, p.Z)] = at(0, 5000, 0); return false; }
    static bool Select()
    {
        var me = Rig.Me; var ray = Ray.FromAngles(me.Pos.XYZ.Add(me.LocalEyePos), me.Pos.Pitch, me.Pos.Yaw, Rig.Data.PickingRange);
        me.BlockSelection = trace(ray, null); return false;
    }
    static bool Open(Block selectedBlock, ref bool __result) { if (__result = selectedBlock == chest) opened++; return false; }
    static bool Use(ref bool __result) { uses++; __result = food; return false; }
    static bool Attack(ref bool __result) { __result = false; return false; }

    static void Fresh(bool mc, float speed, double y, float pitch = 3.1415927f) { food = false; hand.Itemstack = new ItemStack(stone); Rig.Fresh(mc, speed, y, true, pitch); Rig.Data.PickingRange = 100; Buttons(false, false); Rig.Me.LocalEyePos.Set(0, 1.7, 0); Placed.Clear(); Broken.Clear(); uses = opened = 0; }
    static void Buttons(bool left, bool right)
    {
        var b = game.InWorldMouseState; bool up = b.Left && !left || b.Right && !right; b.Left = left; b.Right = right; if (up) mouse.OnMouseUp(new MouseEvent(0, 0));
    }
    static void Pictures(double seconds, int fps, System.Action<double> each = null) { for (double t = 0; t < seconds - 1e-9; t += 1.0 / fps) { Rig.Run(1.0 / fps); each?.Invoke(t); mouse.OnFinalizeFrame(1f / fps); } }
    static bool Wall(int x, int y, int z) => y < 100 || Math.Abs(z - 1000) >= 5;
    static string Row(List<(int x, int y, int z)> l)
    {
        if (l.Count == 0) return "nothing"; var xs = l.Select(p => p.x).ToList();
        return $"{l.Count} in {xs.Max() - xs.Min() + 1} blocks, {l.Count - l.Distinct().Count()} twice, {l.Select(p => (p.y, p.z)).Distinct().Count()} line(s)";
    }
    static bool Perfect(List<(int x, int y, int z)> l, int least) => l.Count >= least && l.Distinct().Count() == l.Count && l.Max(p => p.x) - l.Min(p => p.x) + 1 == l.Count && l.Select(p => (p.y, p.z)).Distinct().Count() == 1;

    public static void Tests(System.Action<string, bool, string> Is)
    {
        Console.WriteLine("-- the game's own mouse code: one stone per block");
        foreach (bool right in new[] { true, false })
        {
            var l = right ? Placed : Broken; string what = right ? "placing" : "breaking";
            Fresh(false, 2, 150); Rig.Solid = Wall; Rig.Data.PickingRange = 6; Rig.Press(GlKeys.D); Rig.Run(1); Buttons(!right, right); Pictures(3, 60); Console.WriteLine($"      without the switch, {what} at speed 2: {Row(l)}");
            foreach (float yaw in new[] { 0f, .6f, -.6f }) foreach (float s in new[] { .3f, 1f, 2f, 5f, 10f }) foreach (int fps in s == 2 ? new[] { 20, 45, 144 } : new[] { 60 })
            {
                Fresh(true, s, 150); Rig.Solid = Wall; Rig.Me.Pos.Yaw = yaw; double go = Rig.Me.Pos.X;
                if (yaw == 0) { Rig.Press(GlKeys.D); Rig.Run(1); }
                double vx = 10.6 * s / 60; Buttons(!right, right);
                // looking askew the keys lead askew too: then the player is moved along the wall by hand
                Pictures(yaw == 0 ? 110 / (10.6 * s) : 60 / (10.6 * s), fps, _ => { if (yaw != 0) Rig.Me.Pos.X += 10.6 * s / fps; });
                Is($"{what} at speed {s}, {fps} pictures a second{(yaw == 0 ? "" : ", looking askew")}: no gap, none twice, one line", Perfect(l, yaw == 0 ? 100 : 50), Row(l));
            }
            Fresh(true, 2, 150); Rig.Solid = Wall; Rig.Press(GlKeys.D); Rig.Run(1);
            foreach (double t in new[] { .02, .05, .1, .15, .2, .23 }) { l.Clear(); Buttons(!right, right); Pictures(t, 60); Buttons(false, false); Pictures(.3, 60); Is($"{what}: a click of {t * 1000:0} ms while gliding is one", l.Count == 1, Row(l)); }
            Fresh(true, 2, 150); Rig.Solid = Wall; Buttons(!right, right); Pictures(3, 60); Is($"{what}: standing still with the button held is one", l.Count == 1, Row(l));
            Pictures(1, 60, t => Rig.Me.Pos.Yaw = (float)(.02 * Math.Sin(t * 40))); Is($"{what}: a shaking hand is still one", l.Count == 1, Row(l));
            Rig.Me.Pos.Yaw = 0; Rig.Press(GlKeys.D); Pictures(1, 60); Rig.Let(GlKeys.D); Pictures(2, 60); int n = l.Count; Is($"{what}: held first, gliding later, stopping: one line, none twice", Perfect(l, 5), Row(l));
            Buttons(false, false); Pictures(.1, 60); Rig.Press(GlKeys.D); Rig.Run(.3); Rig.Let(GlKeys.D); Rig.Run(.6); Buttons(!right, right); Pictures(.05, 60); Is($"{what}: the next click works right away", l.Count == n + 1, Row(l));
            for (int i = 0; i < 4; i++) { Buttons(false, false); Pictures(.05, 60); Buttons(!right, right); Pictures(.05, 60); } Is($"{what}: quick clicks on one spot each count", l.Count == n + 5, Row(l)); Buttons(false, false);
        }
        // a wall with holes and a pillar in front
        Fresh(true, 2, 150); Rig.Solid = (x, y, z) => Wall(x, y, z) && x % 7 != 0; Rig.Press(GlKeys.D); Rig.Run(1); Buttons(false, true); Pictures(3, 60);
        Is("a wall with holes: nothing in the holes, nothing deeper, no hole elsewhere", Placed.All(p => p.x % 7 != 0) && Placed.Select(p => (p.y, p.z)).Distinct().Count() == 1 && Enumerable.Range(Placed.Min(p => p.x), Placed.Max(p => p.x) - Placed.Min(p => p.x) + 1).All(x => x % 7 == 0 || Placed.Count(p => p.x == x) == 1), Row(Placed));
        Fresh(true, 2, 150); Rig.Solid = (x, y, z) => Wall(x, y, z) && Math.Abs(x - 1000) < 40; Rig.Press(GlKeys.D); Buttons(false, true); Pictures(4, 60); Is("past the end of the wall: nothing in the open air", Placed.All(p => Math.Abs(p.x - 1000) < 40) && Placed.Count is > 35 and < 45, Row(Placed));
        // over the ground, with grass
        foreach (bool green in new[] { false, true }) foreach (float s in new[] { 1f, 5f })
        {
            Fresh(true, s, 102, 4.3f); Rig.Solid = (x, y, z) => y < 100; if (green) for (int z = 700; z < 1300; z++) for (int x = 995; x < 1006; x++) if ((x * 7 + z * 13) % 3 != 0) Rig.Changed[(x, 100, z)] = grass;
            Rig.Press(GlKeys.W); Rig.Run(1); Buttons(false, true); Pictures(60 / (10.6 * s), 60); var zs = Placed.Select(p => p.z).ToList();
            Is($"a row on the ground{(green ? " through tall grass" : "")}, speed {s}: whole, straight, one high", zs.Count > 50 && zs.Distinct().Count() == zs.Count && zs.Max() - zs.Min() + 1 == zs.Count && Placed.All(p => p.y == 100 && p.x == Placed[0].x), $"{zs.Count} stones, {zs.Max() - zs.Min() + 1} long, layers {string.Join(",", Placed.Select(p => p.y).Distinct())}");
        }
        // up on a pillar, and backing off along a bridge
        foreach (float s in new[] { 1f, 5f }) { Fresh(true, s, 103, 4.7f); Buttons(false, true); Pictures(.05, 60); Rig.Press(GlKeys.Space); Pictures(40 / (10.6 * s), 60); Is($"looking down and climbing at speed {s}: a pillar, one stone for each block up", Placed.Count > 15 && Placed.Select(p => p.y).Distinct().Count() == Placed.Count && Placed.All(p => p.x == Placed[0].x && p.z == Placed[0].z) && Math.Abs(Placed.Max(p => p.y) - 100 - (Rig.Me.Pos.Y - 103)) < 2, $"{Placed.Count} stones, climbed {Rig.Me.Pos.Y - 103:0.#}"); Rig.Let(GlKeys.Space); }
        foreach (float s in new[] { 1f, 5f }) { Fresh(true, s, 150, 3.1415927f + .15f); Rig.Solid = (x, y, z) => y <= 151 && z >= 1004 || y < 100; Buttons(false, true); Pictures(.05, 60); Rig.Press(GlKeys.S); Pictures(40 / (10.6 * s), 60); Is($"backing off from the edge of a cliff at speed {s}: a bridge, one stone for each block", Placed.Count > 15 && Placed.Select(p => p.z).Distinct().Count() == Placed.Count && Placed.All(p => p.x == Placed[0].x && p.y == Placed[0].y) && Math.Abs(Placed.Count - Rig.Away) < 3, $"{Placed.Count} stones, {Placed.Select(p => p.y).Distinct().Count()} layer(s), flown {Rig.Away:0.#}"); Rig.Let(GlKeys.S); }
        Fresh(true, 1, 150); Rig.Solid = Wall; Rig.Me.Pos.Yaw = -.5f; Buttons(false, true); Pictures(1, 60, t => Rig.Me.Pos.Yaw = -.5f + (float)t); Is("standing still and turning: the row follows the look", Perfect(Placed, 4), Row(Placed));
        Rig.Me.Pos.Yaw = 0; Fresh(true, 1, 100, 3.1415927f + .8f); Rig.Data.FreeMove = false; Rig.Run(.3); Rig.Press(GlKeys.D); Buttons(false, true); Pictures(4, 60); Is("on foot, sideways: a whole row", !Rig.Data.FreeMove && Perfect(Placed, 10), Row(Placed));
        // what isn't a plain stone stays the game's
        Fresh(true, 2, 150); Rig.Solid = Wall; food = true; Rig.Press(GlKeys.D); Buttons(false, true); Pictures(2, 60); int with = uses; Fresh(false, 2, 150); Rig.Solid = Wall; Rig.Data.PickingRange = 6; food = true; Rig.Press(GlKeys.D); Buttons(false, true); Pictures(2, 60); Is("something that uses the held button itself: as often as without the switch", with == uses && with > 5 && Placed.Count == 0, $"{with} and {uses}");
        Fresh(true, 2, 150); Rig.Solid = Wall; hand.Itemstack = new ItemStack(new Item { ItemId = 5, Tool = EnumTool.Pickaxe }); Rig.Press(GlKeys.D); Buttons(true, false); Pictures(3, 60); with = Broken.Count; Is("a tool in the hand breaks by the game's clock", with is > 9 and < 14, with + " in 3 s");
        Fresh(true, 2, 150); Rig.Solid = Wall; hand.Itemstack = null; Rig.Press(GlKeys.D); Buttons(true, false); Pictures(3, 60); Is("the empty hand breaks a row", Perfect(Broken, 40), Row(Broken));
        Fresh(true, 2, 150); Rig.Solid = Wall; for (int z = 990; z < 1010; z++) if (Math.Abs(z - 1000) >= 5) for (int y = 148; y < 155; y++) Rig.Changed[(1000, y, z)] = chest; Buttons(false, true); Pictures(.1, 60); Is("a click on a chest opens it", opened == 1 && Placed.Count == 0, "");
        Fresh(true, 2, 150); Rig.Solid = Wall; Rig.Data.CurrentGameMode = EnumGameMode.Survival; Rig.Run(.3); Rig.Data.PickingRange = 6; Buttons(false, true); Pictures(1.1, 60); Is("survival is left to the game's clock", Placed.Count is > 1 and < 6, Row(Placed));
        Fresh(true, 2, 150); Rig.Solid = Wall; Rig.Press(GlKeys.D); Buttons(false, true); Pictures(1, 60); Rig.Sys.Cfg.MyCreativeMode = false; Rig.Data.PickingRange = 6; int had = Placed.Count; Pictures(1, 60); Is("switched off in the middle: back to the game's clock", Placed.Count - had is > 1 and < 6, (Placed.Count - had).ToString()); Buttons(false, false); Rig.Fresh(false, 1, 150, true);
    }
}
