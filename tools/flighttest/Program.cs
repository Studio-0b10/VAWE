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
        Block At(int x, int y, int z) => Solid(x, y, z) ? stone : air;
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

        var world = Fake.Of<IClientWorldAccessor>(new() { ["get_Player"] = _ => player, ["get_BlockAccessor"] = _ => ba, ["get_ElapsedMilliseconds"] = _ => Ms,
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
        Guis.Clear(); Grabbed = true; Solid = (x, yy, z) => yy < 100; Run(0.5);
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

        Console.WriteLine("-- gliding along a wall with the button held: blocks the game's own repeat gets to, out of 100");
        double delay = (float)AccessTools.Method(AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions"), "BuildRepeatDelay").Invoke(RuntimeHelpers.GetUninitializedObject(AccessTools.TypeByName("Vintagestory.Client.NoObf.SystemMouseInWorldInteractions")), new object[] { null });
        Console.WriteLine($"      the game places or breaks once every {N(delay)} s");
        foreach (var (what, s, fly) in new[] { ("flying, speed 1", 1f, true), ("flying, speed 2", 2f, true), ("on foot", 1f, false), ("flying, speed 0.4", .4f, true), ("flying, speed 0.3", .3f, true) }) foreach (int fps in new[] { 60, 45 })
        {
            Rig.Fresh(true, s, fly ? 150 : 100, fly); Rig.Press(GlKeys.D); Rig.Run(1.5); double from = Rig.Away, frame = 1.0 / fps, last = -9; var hit = new Dictionary<int, int>(); double t = 0;
            for (; Rig.Away - from < 100 && t < 400; t += frame) { if (t - last >= delay - 1e-6) { last = t; int at = (int)Math.Floor(Rig.Away - from); hit[at] = hit.GetValueOrDefault(at) + 1; } Rig.Run(frame); }
            Console.WriteLine($"      {what}, {fps} pictures a second: {hit.Count} of 100 reached, {hit.Values.Count(v => v > 1)} of them twice, {N(100 / t)} blocks a second");
        }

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
