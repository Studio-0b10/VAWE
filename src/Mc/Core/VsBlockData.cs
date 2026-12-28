using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Buildport.Core
{
    /// <summary>
    /// Vintage Story keeps part of some blocks in data beside them (block entity data) instead of in the block's name. Without it every
    /// door, trapdoor and chest looks the same way, nothing stands open, signs are blank and tapestries can't be seen.
    /// </summary>
    public static class VsBlockData
    {
        /// <summary>The four sides in the order Vintage Story turns: counter-clockwise seen from above.</summary>
        static readonly string[] Turning = { "north", "west", "south", "east" };

        static int TurnsFrom(string start, string side) => ((Array.IndexOf(Turning, side) - Array.IndexOf(Turning, start)) % 4 + 4) % 4;
        static float Angle(double quarterTurns) => (float)(quarterTurns * Math.PI / 2);

        /// <summary>The data for a Minecraft block that became this Vintage Story block, or null when the name says it all.</summary>
        public static Dictionary<string, object> For(string mcState, string vsCode)
        {
            if (vsCode == null || !vsCode.StartsWith("game:")) return null;
            string code = vsCode["game:".Length..];
            var p = Properties(mcState);
            string Get(string key, string otherwise) => p.TryGetValue(key, out var v) ? v : otherwise;
            string facing = Get("facing", "north");
            if (!Turning.Contains(facing)) facing = "north";
            bool open = Get("open", "false") == "true";

            if (IsDoor(code))
                // Not turned, both games hang the door on the south edge of its block, with the hinge on the left (west)
                return new Dictionary<string, object> { ["rotateYRad"] = Angle(TurnsFrom("north", facing)), ["opened"] = open, ["invertHandles"] = Get("hinge", "left") == "right" };
            if (IsTrapdoor(code))
                // The face it was put on: 4 = lies at the bottom of its block, 5 = at the top. Not turned, it opens against the north side
                return new Dictionary<string, object> { ["attachedFace"] = Get("half", "bottom") == "top" ? 5 : 4, ["rotDeg"] = 90 * TurnsFrom("south", facing), ["opened"] = open };
            if (code.StartsWith("chest-"))
                return new Dictionary<string, object> { ["type"] = "normal-generic", ["forBlockCode"] = code, ["meshAngle"] = Angle(TurnsFrom("south", facing)) };
            if (code.StartsWith("sign-"))
            {
                // Minecraft counts a standing sign's 16 turns clockwise from south. On a wall the name gives the side
                double turns = code.StartsWith("sign-ground-") && int.TryParse(Get("rotation", "0"), out int r) ? -r / 4.0 : 0;
                return new Dictionary<string, object> { ["text"] = "", ["color"] = Ink["black"], ["meshAngle"] = Angle(turns), ["fontSize"] = 20f };
            }
            if (code.StartsWith("tapestry-"))
                // Old cloth, so nobody gets a story tapestry (or its journal page) out of a pasted build
                return new Dictionary<string, object> { ["type"] = "forlorn1", ["rotten"] = true, ["preserveType"] = true, ["preserve"] = true };
            return null;
        }

        /// <summary>Is this still a block the data was made for? Later rules (roofs, ruins, swaps) may have put something else there.</summary>
        internal static bool Fits(string vsCode, Dictionary<string, object> data)
        {
            if (vsCode == null || !vsCode.StartsWith("game:")) return false;
            string code = vsCode["game:".Length..];
            return data.ContainsKey("rotateYRad") ? IsDoor(code)
                 : data.ContainsKey("attachedFace") ? IsTrapdoor(code)
                 : data.ContainsKey("fontSize") ? code.StartsWith("sign-")
                 : data.ContainsKey("rotten") ? code.StartsWith("tapestry-")
                 : code.StartsWith("chest-");
        }

        static bool IsDoor(string code) => code.StartsWith("door-solid-") || code.StartsWith("metaldoor-");
        /// <summary>trapdoor-window-oak-1. The game still has an older kind (trapdoor-closed-up-north) that has it all in its name.</summary>
        static bool IsTrapdoor(string code) => code.StartsWith("trapdoor-") && code.EndsWith("-1");

        static Dictionary<string, string> Properties(string state)
        {
            int k = state.IndexOf('[');
            if (k < 0) return new Dictionary<string, string>();
            return state[(k + 1)..].TrimEnd(']').Split(',', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.First()[1]);
        }

        // ------------------------------------------------------------------ signs

        static int Rgb(int rgb) => unchecked((int)0xff000000) | rgb;
        static readonly Dictionary<string, int> Ink = new Dictionary<string, int>
        {
            ["black"] = Rgb(0x000000), ["white"] = Rgb(0xf9fffe), ["orange"] = Rgb(0xf9801d), ["magenta"] = Rgb(0xc74ebd), ["light_blue"] = Rgb(0x3ab3da), ["yellow"] = Rgb(0xfed83d),
            ["lime"] = Rgb(0x80c71f), ["pink"] = Rgb(0xf38baa), ["gray"] = Rgb(0x474f52), ["light_gray"] = Rgb(0x9d9d97), ["cyan"] = Rgb(0x169c9c), ["purple"] = Rgb(0x8932b8),
            ["blue"] = Rgb(0x3c44aa), ["brown"] = Rgb(0x835432), ["green"] = Rgb(0x5e7c16), ["red"] = Rgb(0xb02e26),
        };

        internal static bool IsSign(NbtTag be) => be["front_text"] != null || be["Text1"] != null;

        /// <summary>Adds the text on the front of a Minecraft sign. Vintage Story signs have one side.</summary>
        internal static Dictionary<string, object> WithSignText(Dictionary<string, object> data, NbtTag be)
        {
            if (!IsSign(be)) return data;
            var front = be["front_text"];
            var lines = front != null
                ? (front["messages"]?.List ?? new List<NbtTag>()).Select(PlainText).ToList()
                : new[] { "Text1", "Text2", "Text3", "Text4" }.Select(k => PlainText(be[k])).ToList();
            string text = string.Join("\n", lines.Select(l => l.Trim())).TrimEnd();
            if (text.Trim().Length == 0) return data;
            if (text.Length > 1024) text = text[..1024];   // the most the game keeps
            string color = (front != null ? front["color"] : be["Color"])?.String ?? "black";
            return new Dictionary<string, object>(data) { ["text"] = text, ["color"] = Ink.TryGetValue(color, out int c) ? c : Ink["black"] };
        }

        /// <summary>The words of a Minecraft text: a plain string, the same as JSON, or (1.21.5 and newer) as data.</summary>
        static string PlainText(NbtTag t)
        {
            if (t == null) return "";
            if (t.Type == NbtType.Compound) return (t["text"]?.String ?? t[""]?.String ?? "") + string.Concat((t["extra"]?.List ?? new List<NbtTag>()).Select(PlainText));
            if (t.Type == NbtType.List) return string.Concat(t.List.Select(PlainText));
            string s = t.String ?? "";
            if (s == "null") return "";
            if (s.Length < 2 || (s[0] != '"' && s[0] != '{' && s[0] != '[')) return s;
            try { using var doc = JsonDocument.Parse(s); return PlainText(doc.RootElement); }
            catch (JsonException) { return s; }
        }

        static string PlainText(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Array => string.Concat(e.EnumerateArray().Select(PlainText)),
            JsonValueKind.Object => (e.TryGetProperty("text", out var t) ? PlainText(t) : "") + (e.TryGetProperty("extra", out var x) ? PlainText(x) : ""),
            _ => "",
        };
    }
}
