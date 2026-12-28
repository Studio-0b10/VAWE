using System.Collections.Generic;

namespace Buildport.Core
{
    /// <summary>Turns pre-1.13 numeric block ids (id + 4-bit data) into modern block state names.</summary>
    public static class McLegacy
    {
        static readonly string[] Colors = { "white", "orange", "magenta", "light_blue", "yellow", "lime", "pink", "gray", "light_gray", "cyan", "purple", "blue", "brown", "green", "red", "black" };
        static readonly string[] Woods = { "oak", "spruce", "birch", "jungle", "acacia", "dark_oak" };
        static readonly string[] StairFacing = { "east", "west", "south", "north" };
        static readonly string[] Facing4 = { "south", "west", "north", "east" };       // horizontal facing used by many blocks (0=south)
        static readonly string[] Facing6 = { "down", "up", "north", "south", "west", "east" };

        static string W(int i) => Woods[i % 6];
        static string Stairs(string mat, int m) => $"minecraft:{mat}_stairs[facing={StairFacing[m & 3]},half={((m & 4) != 0 ? "top" : "bottom")}]";
        static string Slab(string mat, int m) => $"minecraft:{mat}_slab[type={((m & 8) != 0 ? "top" : "bottom")}]";
        static readonly string[] DoorFacing = { "east", "south", "west", "north" };
        static readonly string[] TrapFacing = { "north", "south", "west", "east" };
        /// <summary>The lower half knows the direction and whether it is open, the upper half the hinge (Passes.CleanTwoBlockThings brings them together).</summary>
        static string Door(string mat, int m) => (m & 8) != 0
            ? $"minecraft:{mat}_door[half=upper,hinge={((m & 1) != 0 ? "right" : "left")}]"
            : $"minecraft:{mat}_door[facing={DoorFacing[m & 3]},half=lower,open={((m & 4) != 0 ? "true" : "false")}]";
        static string Axis(int m) => ((m >> 2) & 3) switch { 1 => "x", 2 => "z", _ => "y" };

        static readonly string[] StoneSlabs = { "smooth_stone", "sandstone", "oak", "cobblestone", "brick", "stone_brick", "nether_brick", "quartz" };
        static readonly string[] Stones = { "stone", "granite", "polished_granite", "diorite", "polished_diorite", "andesite", "polished_andesite" };

        public static string ToModern(int id, int m, Dictionary<int, string> names)
        {
            string s = Known(id, m);
            if (s != null) return s;
            // A mod block: its variants share one name and differ by the number (meta) alone, so keep it.
            if (names != null && names.TryGetValue(id, out var n) && !n.StartsWith("minecraft:") && LegacyModNames.Resolve(n.Contains(':') ? n : "minecraft:" + n, m) is string named) return named;
            if (names != null && names.TryGetValue(id, out n)) return (n.Contains(':') ? n : "minecraft:" + n) + (m != 0 && !n.StartsWith("minecraft:") ? $"[meta={m}]" : "");
            return $"legacy:{id}:{m}";
        }

        static string Known(int id, int m)
        {
            switch (id)
            {
                case 1: return "minecraft:" + (m < Stones.Length ? Stones[m] : "stone");
                case 2: return "minecraft:grass_block";
                case 3: return m == 1 ? "minecraft:coarse_dirt" : m == 2 ? "minecraft:podzol" : "minecraft:dirt";
                case 4: return "minecraft:cobblestone";
                case 5: return $"minecraft:{W(m)}_planks";
                case 6: return $"minecraft:{W(m & 7)}_sapling";
                case 7: return "minecraft:bedrock";
                case 8: case 9: return "minecraft:water";
                case 10: case 11: return "minecraft:lava";
                case 12: return m == 1 ? "minecraft:red_sand" : "minecraft:sand";
                case 13: return "minecraft:gravel";
                case 14: return "minecraft:gold_ore";
                case 15: return "minecraft:iron_ore";
                case 16: return "minecraft:coal_ore";
                case 17: return $"minecraft:{W(m & 3)}_log[axis={Axis(m)}]";
                case 18: return $"minecraft:{W(m & 3)}_leaves";
                case 19: return "minecraft:sponge";
                case 20: return "minecraft:glass";
                case 21: return "minecraft:lapis_ore";
                case 22: return "minecraft:lapis_block";
                case 23: return "minecraft:dispenser";
                case 24: return m == 1 ? "minecraft:chiseled_sandstone" : m == 2 ? "minecraft:cut_sandstone" : "minecraft:sandstone";
                case 25: return "minecraft:note_block";
                case 26: return $"minecraft:red_bed[facing={Facing4[m & 3]},part={((m & 8) != 0 ? "head" : "foot")}]";
                case 27: return "minecraft:powered_rail";
                case 28: return "minecraft:detector_rail";
                case 30: return "minecraft:cobweb";
                case 31: return m == 2 ? "minecraft:fern" : "minecraft:short_grass";
                case 32: return "minecraft:dead_bush";
                case 35: return $"minecraft:{Colors[m]}_wool";
                case 37: return "minecraft:dandelion";
                case 38: return m switch { 1 => "minecraft:blue_orchid", 2 => "minecraft:allium", 3 => "minecraft:azure_bluet", 4 => "minecraft:red_tulip", 5 => "minecraft:orange_tulip", 6 => "minecraft:white_tulip", 7 => "minecraft:pink_tulip", 8 => "minecraft:oxeye_daisy", _ => "minecraft:poppy" };
                case 39: return "minecraft:brown_mushroom";
                case 40: return "minecraft:red_mushroom";
                case 41: return "minecraft:gold_block";
                case 42: return "minecraft:iron_block";
                case 43: return m switch { 0 => "minecraft:smooth_stone", 1 => "minecraft:sandstone", 2 => "minecraft:oak_planks", 3 => "minecraft:cobblestone", 4 => "minecraft:bricks", 5 => "minecraft:stone_bricks", 6 => "minecraft:nether_bricks", 7 => "minecraft:quartz_block", 8 => "minecraft:smooth_stone", 9 => "minecraft:smooth_sandstone", _ => "minecraft:smooth_quartz" };
                case 44: return Slab(StoneSlabs[m & 7], m);
                case 45: return "minecraft:bricks";
                case 46: return "minecraft:tnt";
                case 47: return "minecraft:bookshelf";
                case 48: return "minecraft:mossy_cobblestone";
                case 49: return "minecraft:obsidian";
                case 50: return m >= 1 && m <= 4 ? $"minecraft:wall_torch[facing={new[] { "", "east", "west", "south", "north" }[m]}]" : "minecraft:torch";
                case 51: return "minecraft:fire";
                case 52: return "minecraft:spawner";
                case 53: return Stairs("oak", m);
                case 54: return $"minecraft:chest[facing={Facing6[GameMathClamp(m, 2, 5)]}]";
                case 55: return "minecraft:redstone_wire";
                case 56: return "minecraft:diamond_ore";
                case 57: return "minecraft:diamond_block";
                case 58: return "minecraft:crafting_table";
                case 59: return "minecraft:wheat";
                case 60: return "minecraft:farmland";
                case 61: case 62: return $"minecraft:furnace[facing={Facing6[GameMathClamp(m, 2, 5)]}]";
                case 63: return $"minecraft:oak_sign[rotation={m & 15}]";
                case 64: return Door("oak", m);
                case 65: return $"minecraft:ladder[facing={Facing6[GameMathClamp(m, 2, 5)]}]";
                case 66: return "minecraft:rail";
                case 67: return Stairs("cobblestone", m);
                case 68: return $"minecraft:oak_wall_sign[facing={Facing6[GameMathClamp(m, 2, 5)]}]";
                case 69: return "minecraft:lever";
                case 70: return "minecraft:stone_pressure_plate";
                case 71: return Door("iron", m);
                case 72: return "minecraft:oak_pressure_plate";
                case 73: case 74: return "minecraft:redstone_ore";
                case 75: case 76: return "minecraft:redstone_torch";
                case 77: return "minecraft:stone_button";
                case 78: return "minecraft:snow";
                case 79: return "minecraft:ice";
                case 80: return "minecraft:snow_block";
                case 81: return "minecraft:cactus";
                case 82: return "minecraft:clay";
                case 83: return "minecraft:sugar_cane";
                case 84: return "minecraft:jukebox";
                case 85: return "minecraft:oak_fence";
                case 86: return "minecraft:carved_pumpkin";
                case 87: return "minecraft:netherrack";
                case 88: return "minecraft:soul_sand";
                case 89: return "minecraft:glowstone";
                case 90: return "minecraft:nether_portal";
                case 91: return "minecraft:jack_o_lantern";
                case 92: return "minecraft:cake";
                case 93: case 94: return "minecraft:repeater";
                case 95: return $"minecraft:{Colors[m]}_stained_glass";
                case 96: return $"minecraft:oak_trapdoor[facing={TrapFacing[m & 3]},half={((m & 8) != 0 ? "top" : "bottom")},open={((m & 4) != 0 ? "true" : "false")}]";
                case 97: return "minecraft:infested_stone";
                case 98: return m switch { 1 => "minecraft:mossy_stone_bricks", 2 => "minecraft:cracked_stone_bricks", 3 => "minecraft:chiseled_stone_bricks", _ => "minecraft:stone_bricks" };
                case 99: return m == 10 || m == 15 ? "minecraft:mushroom_stem" : "minecraft:brown_mushroom_block";
                case 100: return m == 10 || m == 15 ? "minecraft:mushroom_stem" : "minecraft:red_mushroom_block";
                case 101: return "minecraft:iron_bars";
                case 102: return "minecraft:glass_pane";
                case 103: return "minecraft:melon";
                case 104: case 105: return "minecraft:pumpkin_stem";
                case 106: return "minecraft:vine";
                case 107: return "minecraft:oak_fence_gate";
                case 108: return Stairs("brick", m);
                case 109: return Stairs("stone_brick", m);
                case 110: return "minecraft:mycelium";
                case 111: return "minecraft:lily_pad";
                case 112: return "minecraft:nether_bricks";
                case 113: return "minecraft:nether_brick_fence";
                case 114: return Stairs("nether_brick", m);
                case 115: return "minecraft:nether_wart";
                case 116: return "minecraft:enchanting_table";
                case 117: return "minecraft:brewing_stand";
                case 118: return "minecraft:cauldron";
                case 120: return "minecraft:end_portal_frame";
                case 121: return "minecraft:end_stone";
                case 122: return "minecraft:dragon_egg";
                case 123: case 124: return "minecraft:redstone_lamp";
                case 125: return $"minecraft:{W(m & 7)}_planks";
                case 126: return Slab(W(m & 7), m);
                case 127: return "minecraft:cocoa";
                case 128: return Stairs("sandstone", m);
                case 129: return "minecraft:emerald_ore";
                case 130: return "minecraft:ender_chest";
                case 131: return "minecraft:tripwire_hook";
                case 132: return "minecraft:tripwire";
                case 133: return "minecraft:emerald_block";
                case 134: return Stairs("spruce", m);
                case 135: return Stairs("birch", m);
                case 136: return Stairs("jungle", m);
                case 137: return "minecraft:command_block";
                case 138: return "minecraft:beacon";
                case 139: return m == 1 ? "minecraft:mossy_cobblestone_wall" : "minecraft:cobblestone_wall";
                case 140: return "minecraft:flower_pot";
                case 141: return "minecraft:carrots";
                case 142: return "minecraft:potatoes";
                case 143: return "minecraft:oak_button";
                case 144: return "minecraft:skeleton_skull";
                case 145: return "minecraft:anvil";
                case 146: return "minecraft:trapped_chest";
                case 147: return "minecraft:light_weighted_pressure_plate";
                case 148: return "minecraft:heavy_weighted_pressure_plate";
                case 149: case 150: return "minecraft:comparator";
                case 151: return "minecraft:daylight_detector";
                case 152: return "minecraft:redstone_block";
                case 153: return "minecraft:nether_quartz_ore";
                case 154: return "minecraft:hopper";
                case 155: return m == 1 ? "minecraft:chiseled_quartz_block" : m >= 2 ? $"minecraft:quartz_pillar[axis={(m == 3 ? "x" : m == 4 ? "z" : "y")}]" : "minecraft:quartz_block";
                case 156: return Stairs("quartz", m);
                case 157: return "minecraft:activator_rail";
                case 158: return "minecraft:dropper";
                case 159: return $"minecraft:{Colors[m]}_terracotta";
                case 160: return $"minecraft:{Colors[m]}_stained_glass_pane";
                case 161: return $"minecraft:{((m & 1) == 0 ? "acacia" : "dark_oak")}_leaves";
                case 162: return $"minecraft:{((m & 1) == 0 ? "acacia" : "dark_oak")}_log[axis={Axis(m)}]";
                case 163: return Stairs("acacia", m);
                case 164: return Stairs("dark_oak", m);
                case 165: return "minecraft:slime_block";
                case 166: return "minecraft:barrier";
                case 167: return $"minecraft:iron_trapdoor[facing={TrapFacing[m & 3]},half={((m & 8) != 0 ? "top" : "bottom")},open={((m & 4) != 0 ? "true" : "false")}]";
                case 168: return m == 1 ? "minecraft:prismarine_bricks" : m == 2 ? "minecraft:dark_prismarine" : "minecraft:prismarine";
                case 169: return "minecraft:sea_lantern";
                case 170: return $"minecraft:hay_block[axis={Axis(m)}]";
                case 171: return $"minecraft:{Colors[m]}_carpet";
                case 172: return "minecraft:terracotta";
                case 173: return "minecraft:coal_block";
                case 174: return "minecraft:packed_ice";
                case 175: return (m & 8) != 0 ? "minecraft:tall_grass[half=upper]" : (m switch { 0 => "minecraft:sunflower", 1 => "minecraft:lilac", 2 => "minecraft:tall_grass", 3 => "minecraft:large_fern", 4 => "minecraft:rose_bush", 5 => "minecraft:peony", _ => "minecraft:tall_grass" }) + "[half=lower]";
                case 176: return "minecraft:white_banner";
                case 177: return "minecraft:white_wall_banner";
                case 179: return m == 1 ? "minecraft:chiseled_red_sandstone" : m == 2 ? "minecraft:cut_red_sandstone" : "minecraft:red_sandstone";
                case 180: return Stairs("red_sandstone", m);
                case 181: return "minecraft:smooth_red_sandstone";
                case 182: return Slab("red_sandstone", m);
                case 183: return "minecraft:spruce_fence_gate";
                case 184: return "minecraft:birch_fence_gate";
                case 185: return "minecraft:jungle_fence_gate";
                case 186: return "minecraft:dark_oak_fence_gate";
                case 187: return "minecraft:acacia_fence_gate";
                case 188: return "minecraft:spruce_fence";
                case 189: return "minecraft:birch_fence";
                case 190: return "minecraft:jungle_fence";
                case 191: return "minecraft:dark_oak_fence";
                case 192: return "minecraft:acacia_fence";
                case 193: return Door("spruce", m);
                case 194: return Door("birch", m);
                case 195: return Door("jungle", m);
                case 196: return Door("acacia", m);
                case 197: return Door("dark_oak", m);
                case 198: return "minecraft:end_rod";
                case 199: return "minecraft:chorus_plant";
                case 200: return "minecraft:chorus_flower";
                case 201: return "minecraft:purpur_block";
                case 202: return $"minecraft:purpur_pillar[axis={Axis(m)}]";
                case 203: return Stairs("purpur", m);
                case 204: return "minecraft:purpur_block";
                case 205: return Slab("purpur", m);
                case 206: return "minecraft:end_stone_bricks";
                case 207: return "minecraft:beetroots";
                case 208: return "minecraft:dirt_path";
                case 210: case 211: return "minecraft:command_block";
                case 213: return "minecraft:magma_block";
                case 214: return "minecraft:nether_wart_block";
                case 215: return "minecraft:red_nether_bricks";
                case 216: return $"minecraft:bone_block[axis={Axis(m)}]";
                case 219: case 220: case 221: case 222: case 223: case 224: case 225: case 226: case 227: case 228: case 229: case 230: case 231: case 232: case 233: case 234:
                    return $"minecraft:{Colors[id - 219]}_shulker_box";
                case 235: case 236: case 237: case 238: case 239: case 240: case 241: case 242: case 243: case 244: case 245: case 246: case 247: case 248: case 249: case 250:
                    return $"minecraft:{Colors[id - 235]}_glazed_terracotta";
                case 251: return $"minecraft:{Colors[m]}_concrete";
                case 252: return $"minecraft:{Colors[m]}_concrete_powder";
            }
            return null;
        }

        static int GameMathClamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
    }
}

