using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace Vawe.Cui
{
    /// <summary>
    /// //light: a strong light that comes along with you in creative and spectator, for building at night and in dark halls.
    /// //light area lights the marked area instead and stays there.
    /// Only drawn, and only on this screen: no block is placed, no block's light is worked out anew, nothing goes to the server or into the save.
    /// How: the game's shaders all ask one function, applyLight, how bright a corner of a block or creature is. The first //light adds our
    /// own few lines behind it (they are in memory only, no file changes) and has the game load its shaders again. Until then nothing in the game is touched. A point light of the
    /// game's own would end after 25 blocks. Sky, stars and fog don't go through applyLight, so the night stays night.
    /// </summary>
    public class BuilderLight : IRenderer
    {
        const string HarmonyId = "vawecui-light";
        public const int NormalReach = 100, MostReach = 500;
        const float AreaEdge = 8, FadeSeconds = .5f;

        readonly ICoreClientAPI capi;
        readonly CuiSystem sys;
        Harmony harmony;
        static BuilderLight active;
        bool on, broken;
        bool loading, gone;             // the first //light waits for the game to load its shaders
        float strength;                 // 0 to 1, comes up and goes down softly
        int reach = NormalReach;
        bool area;                      // the lit box, in blocks of the world
        readonly Vec3d middle = new Vec3d();
        readonly Vec3f half = new Vec3f();
        readonly float[] fromEye = new float[16];
        readonly Vec4f light = new Vec4f(), sun = new Vec4f();
        readonly Vec3f at = new Vec3f();

        public double RenderOrder => 0.05;
        public int RenderRange => 0;
        public bool IsOn => on;

        public BuilderLight(ICoreClientAPI capi, CuiSystem sys)
        {
            this.capi = capi; this.sys = sys;
            active = this;
            capi.Event.OnSendChatMessage += OnChat;
            capi.Event.RegisterRenderer(this, EnumRenderStage.Before, "vawecui-light");
        }

        // ------------------------------------------------------------------ the command

        void OnChat(int groupId, ref string message, ref EnumHandling handled)
        {
            var words = message.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0] != "//light") return;
            handled = EnumHandling.PreventDefault;
            capi.ShowChatMessage(Say(words.Length > 1 ? words[1] : ""));
        }

        string Say(string how)
        {
            if (loading) return "VAWE: one moment, the light is on its way.";
            if (how == "off" || how == "" && on && !area)
            {
                if (!on) return "VAWE: the light is off already.";
                on = false;
                return "VAWE: the light is off.";
            }
            bool wantsArea = how is "area" or "sel" or "selection";
            int blocks = NormalReach;
            if (!wantsArea && how is not ("" or "on") && !(int.TryParse(how, NumberStyles.None, CultureInfo.InvariantCulture, out blocks) && blocks is >= 5 and <= MostReach))
                return $"VAWE: //light puts a strong light around you, on and off. //light 200 sets how many blocks it reaches (5 to {MostReach}, {NormalReach} without a number), //light area lights the marked area and stays there, //light off ends both.";
            if (!Allowed()) return "VAWE: //light works in creative and spectator.";
            var box = sys.State?.Selection;
            if (wantsArea && box == null) return "VAWE: mark an area with the wand first, then type //light area.";
            if (harmony == null && !broken)
            {
                // the game stands still while it loads its shaders, with many mods for a good while: say so first, and let the chat show it
                loading = true;
                capi.Event.RegisterCallback(_ =>
                {
                    loading = false;
                    if (gone) return;
                    PutIntoShaders();
                    capi.ShowChatMessage(Say(how));
                }, 300);
                return "VAWE: getting the light ready. The first time, the picture stands still for a moment.";
            }
            if (harmony == null) return "VAWE: //light is not possible with this game version or with the shaders you use. Nothing was changed.";
            area = wantsArea;
            if (area)
            {
                middle.Set((box.X1 + box.X2 + 1) / 2.0, (box.Y1 + box.Y2 + 1) / 2.0, (box.Z1 + box.Z2 + 1) / 2.0);
                half.Set(box.Width / 2f + 1, box.Height / 2f + 1, box.Length / 2f + 1); // one more, so the ground and walls it touches are lit too
            }
            else reach = blocks;
            on = true;
            return "Let there be light.";
        }

        bool Allowed() => capi.World?.Player?.WorldData?.CurrentGameMode is EnumGameMode.Creative or EnumGameMode.Spectator;

        // ------------------------------------------------------------------ our lines in the game's shaders

        bool PutIntoShaders()
        {
            if (broken) return false;
            if (harmony != null) return true;
            harmony = new Harmony(HarmonyId);
            try
            {
                var file = AccessTools.Method("Vintagestory.Client.NoObf.ShaderRegistry:LoadShader") ?? throw new MissingMethodException("LoadShader");
                var use = AccessTools.Method("Vintagestory.Client.NoObf.ShaderProgramBase:Use") ?? throw new MissingMethodException("Use");
                harmony.Patch(file, postfix: new HarmonyMethod(typeof(BuilderLight), nameof(AddOurLines)));
                harmony.Patch(use, postfix: new HarmonyMethod(typeof(BuilderLight), nameof(TellShader)));
                linesIn = 0;
                if (!capi.Shader.ReloadShaders() || linesIn == 0) throw new InvalidOperationException(linesIn == 0 ? "applyLight was not found" : "a shader did not compile");
                return true;
            }
            catch (Exception e)
            {
                capi.Logger.Warning("[vawecui] //light is not possible: " + e.Message);
                broken = true; on = false; strength = 0;
                harmony.UnpatchAll(HarmonyId); harmony = null;
                try { capi.Shader.ReloadShaders(); } catch (Exception again) { capi.Logger.Warning("[vawecui] Loading the shaders again: " + again.Message); }
                return false;
            }
        }

        static int linesIn;
        static readonly Regex Head = new Regex(@"\bvec4\s+applyLight\s*\(");

        static void AddOurLines(IShaderProgram program, EnumShaderType shaderType)
        {
            if (shaderType != EnumShaderType.VertexShader || program?.VertexShader?.Code == null) return;
            string with = WithOurLines(program.VertexShader.Code, program.PassName);
            if (with == null) return;
            program.VertexShader.Code = with;
            linesIn++;
        }

        /// <summary>The whole shader with the game's applyLight renamed and ours, which calls it, at the end. null: there is no such function in it. Public for the tests.</summary>
        public static string WithOurLines(string code, string pass)
        {
            if (Head.Matches(code).Count != 1) return null;
            // The ground and walls are shaded by the side they face after this, for the sun or moon: what faces away gets a third. Known for those, so
            // it is taken out again. For things that turn we only know about how much it is on average.
            string shade = pass switch
            {
                "chunkopaque" or "chunktopsoil" => "1",
                "standard" or "entityanimated" or "instanced" or "helditem" or "particlescube" => "2",
                _ => "0"
            };
            return Head.Replace(code, "vec4 applyLight(vec3 ambientColor, vec4 lightColor, int renderFlags, vec4 worldPos);\nvec4 vaweGameLight(") + "\n#define VAWESHADE " + shade + "\n" + OurLines;
        }

        const string OurLines = @"
uniform vec4 vaweLight;
uniform vec3 vaweLightAt;
uniform vec3 vaweLightHalf;
uniform vec4 vaweLightSun;
uniform mat4 vaweLightFromEye;

vec4 applyLight(vec3 ambientColor, vec4 lightColor, int renderFlags, vec4 worldPos) {
	vec4 rgba = vaweGameLight(ambientColor, lightColor, renderFlags, worldPos);
	if (vaweLight.x <= 0) return rgba;
	vec3 off = abs((vaweLightFromEye * vec4(worldPos.xyz, 1)).xyz - vaweLightAt);
	float lit = vaweLight.x * (1 - smoothstep(vaweLight.y, vaweLight.z, length(max(off - vaweLightHalf, 0))));
	if (lit <= 0) return rgba;
	vec3 look = vec3(1.0);
#if VAWESHADE == 1
	vec3 n = unpackNormal(renderFlags);
	vec3 nn = n * n;
	float want = (nn.x * 0.95 + nn.y * (n.y > 0 ? 1.0 : 0.82) + nn.z * 0.88) / max(0.01, nn.x + nn.y + nn.z);
	if (nn.x + nn.y + nn.z > 0.5) look *= want / max(max(vaweLightSun.w, 0.5 + 0.5 * dot(n, vaweLightSun.xyz)), n.y * 0.95);
#elif VAWESHADE == 2
	look *= 1.25;
#endif
	rgba.rgb = max(rgba.rgb, look * lit);
	blockLight = max(blockLight, vec3(lit));
#if SHADOWQUALITY > 0
	blockBrightness = max(blockBrightness, lit);
#endif
	return rgba;
}
";

        /// <summary>Each time the game takes up a shader that knows our light: how strong it is and where.</summary>
        static void TellShader(IShaderProgram __instance)
        {
            var me = active;
            if (me == null || !__instance.HasUniform("vaweLight")) return;
            float s = me.strength;
            me.light.Set(s, me.area ? 0 : me.reach * .65f, me.area ? AreaEdge : me.reach, 0);
            __instance.Uniform("vaweLight", me.light);
            if (s <= 0) return;
            var r = me.capi.Render;
            var player = me.capi.World?.Player?.Entity;
            if (player == null) return;
            Unturn(r.CameraMatrixOriginf, me.fromEye);
            if (me.area) me.at.Set((float)(me.middle.X - player.CameraPos.X), (float)(me.middle.Y - player.CameraPos.Y), (float)(me.middle.Z - player.CameraPos.Z));
            else me.at.Set((float)player.LocalEyePos.X, (float)player.LocalEyePos.Y, (float)player.LocalEyePos.Z);
            var u = r.ShaderUniforms;
            me.sun.Set(u.LightPosition3D.X, u.LightPosition3D.Y, u.LightPosition3D.Z, me.capi.Settings.Int["shadowMapQuality"] > 0 ? .34f + (1 - u.DropShadowIntensity) / 8 : .45f);
            __instance.UniformMatrix("vaweLightFromEye", me.fromEye);
            __instance.Uniform("vaweLightAt", me.at);
            __instance.Uniform("vaweLightHalf", me.area ? me.half : Nothing);
            __instance.Uniform("vaweLightSun", me.sun);
        }
        static readonly Vec3f Nothing = new Vec3f();

        /// <summary>The way back from the camera's view to the world's directions (a turn and a shift, no scaling).</summary>
        public static void Unturn(float[] m, float[] back)
        {
            for (int row = 0; row < 3; row++)
            {
                for (int col = 0; col < 3; col++) back[col * 4 + row] = m[row * 4 + col];
                back[row * 4 + 3] = 0;
                back[12 + row] = -(m[row * 4] * m[12] + m[row * 4 + 1] * m[13] + m[row * 4 + 2] * m[14]);
            }
            back[15] = 1;
        }

        public void OnRenderFrame(float dt, EnumRenderStage stage)
        {
            if (on && !Allowed()) on = false;
            float to = on ? 1 : 0;
            if (strength != to) strength = GameMath.Clamp(strength + (on ? dt : -dt) / FadeSeconds, 0, 1);
        }

        public void Dispose()
        {
            capi.Event.OnSendChatMessage -= OnChat;
            capi.Event.UnregisterRenderer(this, EnumRenderStage.Before);
            gone = true; on = false; strength = 0;
            harmony?.UnpatchAll(HarmonyId); // the game loads its shaders anew for the next world, without our lines
            harmony = null;
            if (active == this) active = null;
        }
    }
}
