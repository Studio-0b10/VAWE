using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.Server;

/// <summary>
/// Single player opens and closes worlds without the program ending. This does the same with the game's server: a world, then another one of another size,
/// both with VAWE's own self test. Is the closed world out of memory, and does VAWE work in the second one? run.sh starts it.
/// </summary>
static class Program
{
    static int failed;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "ok   " : "FAIL ") + what); if (!ok) failed++; }

    static void Main(string[] a)
    {
        string dir = AppContext.BaseDirectory;
        AppDomain.CurrentDomain.AssemblyResolve += (_, e) =>
        {
            string n = new AssemblyName(e.Name).Name + ".dll";
            return new[] { dir, Path.Combine(dir, "Lib"), Path.Combine(dir, "Mods") }.Select(d => Path.Combine(d, n)).Where(File.Exists).Select(Assembly.LoadFrom).FirstOrDefault();
        };
        for (int i = 0; i < a.Length; i++)
        {
            WeakReference world = null; int n = i;
            var t = new Thread(() => world = World.Run(a[n], Check), 16 * 1024 * 1024); t.Start(); t.Join();
            for (int k = 0; k < 20 && world.IsAlive; k++) { Thread.Sleep(1000); GC.Collect(2, GCCollectionMode.Forced, true, true); GC.WaitForPendingFinalizers(); }
            Check(!world.IsAlive, $"world {i + 1} is out of memory after it was closed ({GC.GetTotalMemory(true) / 1000000} MB in use)");
        }
        Console.WriteLine(failed == 0 ? "ALL PASSED" : failed + " FAILED");
        Environment.Exit(failed);
    }
}

static class World
{
    const BindingFlags Any = (BindingFlags)60;

    static bool Done(string said) => said.TrimEnd().EndsWith("ALL OK") || said.Contains("case(s) lost something");

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static WeakReference Run(string data, Action<bool, string> check)
    {
        GamePaths.DataPath = data; GamePaths.EnsurePathsExist();
        var args = new[] { "--dataPath", data }; var pa = new ServerProgramArgs { DataPath = data };
        typeof(ServerMain).GetField("xPlatInterface", Any).SetValue(null, Assembly.Load("xplatforminterface").GetType("VSPlatform.XPlatformInterfaces").GetMethod("GetInterface").Invoke(null, null));
        ServerMain.Logger = new ServerLogger(pa); TyronThreadPool.Inst.Logger = ServerMain.Logger;
        Lang.PreLoad(ServerMain.Logger, GamePaths.AssetsPath, "en");
        var server = new ServerMain(null, args, pa) { exitState = new GameExitState(), Standalone = true };
        server.PreLaunch(); server.Launch();
        var api = (ICoreServerAPI)typeof(ServerMain).GetFields(Any).Select(f => f.GetValue(f.IsStatic ? null : server)).First(v => v is ICoreServerAPI);
        var vawe = api.ModLoader.Systems.First(s => s.GetType().FullName == "Vawe.VaweSystem"); var lib = vawe.GetType().Assembly;
        for (int i = 0; i < 100; i++) server.Process();
        // everything that remembers this world: the block list of the Minecraft import, and the self test's beams, mirrors, masks
        lib.GetType("Vawe.Mc.McImport").GetMethod("LiveBlocks").Invoke(null, new object[] { api });
        vawe.GetType().GetMethod("StartSelfTest", Any).Invoke(vawe, null);
        var report = vawe.GetType().GetField("tReport", Any); var until = DateTime.UtcNow.AddMinutes(3); string said = "";
        while (DateTime.UtcNow < until && !Done(said = report.GetValue(vawe).ToString())) server.Process();
        // the self test also shows what the game's own paste loses: those lines don't count
        var bad = said.Split('\n').Where(l => l.Contains("BAD") && !l.StartsWith("vanilla /we") && !l.StartsWith("worldgen structure") || l.StartsWith("CRASH")).ToList();
        check(Done(said) && bad.Count == 0, $"VAWE's self test in world {Path.GetFileName(data)} ({said.Split('\n').Count(l => l.Contains(" ok"))} results){(bad.Count > 0 ? ": " + string.Join(" | ", bad) : "")}");
        int size = (int)lib.GetType("Vawe.Coords").GetField("MapSizeX").GetValue(null);
        check(size == api.WorldManager.MapSizeX, $"VAWE knows this world's size: {size}, it is {api.WorldManager.MapSizeX}");
        server.Stop("end of the test", EnumExitMode.SoftExit); server.Dispose();
        return new WeakReference(server);
    }
}
