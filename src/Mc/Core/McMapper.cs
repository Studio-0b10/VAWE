using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Buildport.Core
{
    /// <summary>User-editable block list for turning Minecraft blocks into Vintage Story blocks.</summary>
    public class McMapConfig
    {
        public string _readme = "MC2VS block list. 'Blocks' wins over everything: key = Minecraft block (minecraft:red_wool, or with * like minecraft:*_carpet, or a full state like minecraft:oak_log[axis=x]); value = Vintage Story block code or 'air'. Values may use {facing} {half} {slab} {axis} {conn} {open} {wood} {rock}. 'Woods' and 'Rocks' say which VS wood/rock a Minecraft material becomes. {away} is the side opposite {facing}: Vintage Story names things on a wall after the wall. Every conversion writes a report showing what each block became and why, so you can copy lines here to fix them.";

        public Dictionary<string, string> Woods = new Dictionary<string, string>
        {
            ["oak"] = "oak", ["spruce"] = "pine", ["birch"] = "birch", ["jungle"] = "kapok", ["acacia"] = "acacia",
            ["dark_oak"] = "walnut", ["mangrove"] = "redwood", ["cherry"] = "purpleheart", ["pale_oak"] = "birch",
            ["bamboo"] = "maple", ["poplar"] = "birch", ["crimson"] = "purpleheart", ["warped"] = "ebony",
        };

        public Dictionary<string, string> Rocks = new Dictionary<string, string>
        {
            ["stone"] = "andesite", ["cobblestone"] = "andesite", ["smooth_stone"] = "andesite", ["stone_brick"] = "andesite",
            ["granite"] = "granite", ["diorite"] = "chalk", ["andesite"] = "andesite", ["calcite"] = "chalk",
            ["deepslate"] = "slate", ["cobbled_deepslate"] = "slate", ["deepslate_brick"] = "slate", ["deepslate_tile"] = "slate",
            ["blackstone"] = "basalt", ["basalt"] = "basalt", ["tuff"] = "conglomerate", ["tuff_brick"] = "conglomerate",
            ["dripstone"] = "claystone", ["sandstone"] = "sandstone", ["red_sandstone"] = "sandstone", ["end_stone"] = "limestone",
            ["end_stone_brick"] = "limestone", ["quartz"] = "chalk", ["prismarine"] = "peridotite", ["dark_prismarine"] = "peridotite",
            ["prismarine_brick"] = "peridotite", ["purpur"] = "suevite", ["mud_brick"] = "claystone", ["nether_brick"] = "basalt",
            ["red_nether_brick"] = "basalt", ["obsidian"] = "obsidian", ["bedrock"] = "basalt", ["netherrack"] = "chert",
            ["cinnabar"] = "bauxite", ["sulfur"] = "sandstone", ["soulshale"] = "shale",
        };

        public Dictionary<string, string> Blocks = new Dictionary<string, string>
        {
            ["minecraft:air"] = "air", ["minecraft:cave_air"] = "air", ["minecraft:void_air"] = "air", ["minecraft:structure_void"] = "air",
            ["minecraft:barrier"] = "air", ["minecraft:light"] = "air",
            ["minecraft:water"] = "water-still-7", ["minecraft:bubble_column"] = "water-still-7", ["minecraft:lava"] = "lava-still-7",
            ["minecraft:grass_block"] = "soil-medium-normal", ["minecraft:dirt"] = "soil-medium-none", ["minecraft:coarse_dirt"] = "soil-verylow-none",
            ["minecraft:rooted_dirt"] = "soil-low-none", ["minecraft:podzol"] = "soil-medium-normal", ["minecraft:mycelium"] = "soil-medium-normal",
            ["minecraft:dirt_path"] = "packeddirt", ["minecraft:farmland"] = "farmland-dry-medium",
            ["minecraft:sand"] = "sand-sandstone", ["minecraft:red_sand"] = "sand-bauxite", ["minecraft:gravel"] = "gravel-andesite",
            ["minecraft:clay"] = "rawclay-blue-none", ["minecraft:snow_block"] = "snowblock", ["minecraft:ice"] = "lakeice", ["minecraft:packed_ice"] = "glacierice",
            ["minecraft:blue_ice"] = "glacierice", ["minecraft:snow"] = "snowlayer-1", ["minecraft:snow[layers=2]"] = "snowlayer-2", ["minecraft:snow[layers=3]"] = "snowlayer-3", ["minecraft:snow[layers=4]"] = "snowlayer-4",
            ["minecraft:snow[layers=5]"] = "snowlayer-5", ["minecraft:snow[layers=6]"] = "snowlayer-6", ["minecraft:snow[layers=7]"] = "snowlayer-7", ["minecraft:snow[layers=8]"] = "snowblock",
            ["minecraft:glass"] = "glass-plain", ["minecraft:tinted_glass"] = "glass-smoky",
            ["minecraft:iron_block"] = "metalblock-new-plain-iron", ["minecraft:gold_block"] = "metalblock-new-plain-gold",
            ["minecraft:copper_block"] = "metalblock-new-plain-copper", ["minecraft:iron_bars"] = "ironfence-base-{conn}",
            ["minecraft:bookshelf"] = "bookshelves-ns|planks-oak-ud", ["minecraft:chiseled_bookshelf"] = "bookshelves-{shelfside}|planks-oak-ud",
            ["minecraft:barrel"] = "barrel", ["minecraft:chest"] = "chest-{away}", ["minecraft:trapped_chest"] = "chest-{away}",
            ["minecraft:anvil"] = "anvil-iron", ["minecraft:chipped_anvil"] = "anvil-iron", ["minecraft:damaged_anvil"] = "anvil-iron",
            ["minecraft:torch"] = "torch-basic-lit-up", ["minecraft:wall_torch"] = "torchholder-aged-filled-{away}|torch-basic-lit-{facing}|torch-basic-lit-up", ["minecraft:soul_torch"] = "torch-basic-lit-up",
            ["minecraft:redstone_torch"] = "torch-basic-extinct-up", ["minecraft:redstone_wall_torch"] = "torch-basic-extinct-{facing}|torch-basic-extinct-up", ["minecraft:copper_torch"] = "torch-basic-lit-up", ["minecraft:copper_wall_torch"] = "torchholder-aged-filled-{away}|torch-basic-lit-{facing}|torch-basic-lit-up", ["minecraft:ladder"] = "ladder-wood-oak-{away}",
            ["minecraft:hay_block"] = "hay-normal-{axis}", ["minecraft:cobweb"] = "spiderweb",
            ["minecraft:campfire"] = "firepit-extinct", ["minecraft:soul_campfire"] = "firepit-extinct",
            ["minecraft:flower_pot"] = "flowerpot-red-fired", ["minecraft:bricks"] = "brickcourse-four-running-red|claybricks-good-fire", ["minecraft:mossy_cobblestone"] = "mossycobblestone-andesite",
            ["minecraft:moss_block"] = "soil-medium-normal", ["minecraft:crafting_table"] = "planks-oak-ud",
            ["minecraft:short_grass"] = "tallgrass-medium-free", ["minecraft:grass"] = "tallgrass-medium-free", ["minecraft:tall_grass"] = "tallgrass-verytall-free",
            ["minecraft:fern"] = "tallgrass-medium-free", ["minecraft:large_fern"] = "tallgrass-tall-free",
            ["minecraft:poppy"] = "flower-goldenpoppy-free", ["minecraft:dandelion"] = "flower-daffodil-free", ["minecraft:blue_orchid"] = "flower-bluebell-free",
            ["minecraft:allium"] = "flower-heather-free", ["minecraft:azure_bluet"] = "flower-forgetmenot-free", ["minecraft:oxeye_daisy"] = "flower-wilddaisy-free",
            ["minecraft:cornflower"] = "flower-cornflower-free", ["minecraft:lily_of_the_valley"] = "flower-lilyofthevalley-free",
            ["minecraft:red_tulip"] = "flower-lupine-red-free", ["minecraft:orange_tulip"] = "flower-lupine-orange-free", ["minecraft:white_tulip"] = "flower-lupine-white-free", ["minecraft:pink_tulip"] = "flower-lupine-purple-free",
            ["minecraft:sunflower"] = "flower-westerngorse-free", ["minecraft:lilac"] = "flower-lupine-purple-free", ["minecraft:rose_bush"] = "flower-lupine-red-free", ["minecraft:peony"] = "flower-lupine-white-free",
            ["minecraft:dead_bush"] = "tallgrass-eaten-free", ["minecraft:red_mushroom_block"] = "clayshingleblock-red", ["minecraft:brown_mushroom_block"] = "daub-brown-normal", ["minecraft:mushroom_stem"] = "plaster-plain",
            ["mc2vs:rock_andesite"] = "rock-andesite", ["mc2vs:rock_granite"] = "rock-granite", ["mc2vs:rock_bauxite"] = "rock-bauxite", ["mc2vs:rock_claystone"] = "rock-claystone",
            ["mc2vs:rock_basalt"] = "rock-basalt", ["mc2vs:rock_chalk"] = "rock-chalk", ["mc2vs:rock_slate"] = "rock-slate", ["mc2vs:rock_slab"] = "cobblestoneslab-andesite-down-free", ["mc2vs:moss"] = "mossycobblestone-andesite",
            ["mc2vs:leaves_maple"] = "leaves-placed-maple", ["mc2vs:leaves_crimsonkingmaple"] = "leaves-placed-crimsonkingmaple",
            // DJMB blossom leaves keep their colour all year; plain game leaves when the block list has no DJMB
            ["mc2vs:leaves_blossom_pink"] = "djmb:blossomleaves-pink|leaves-placed-crimsonkingmaple", ["mc2vs:leaves_blossom_white"] = "djmb:blossomleaves-white|leaves-placed-crimsonkingmaple", ["mc2vs:leaves_autumn"] = "djmb:blossomleaves-autumn|leaves-placed-maple",
            ["minecraft:cherry_leaves"] = "djmb:blossomleaves-pink|leaves-placed-purpleheart", ["minecraft:flowering_azalea_leaves"] = "djmb:blossomleaves-pink|leaves-placed-oak", ["minecraft:azalea_leaves"] = "leaves-placed-oak", ["mc2vs:log_purpleheart"] = "log-placed-purpleheart-ud",
            ["minecraft:red_mushroom"] = "mushroom-flyagaric-normal", ["minecraft:brown_mushroom"] = "mushroom-fieldmushroom-normal",
            ["minecraft:quartz_block"] = "quartz-plain", ["minecraft:smooth_quartz"] = "quartz-plain", ["minecraft:quartz_bricks"] = "quartz-plain",
            ["minecraft:chiseled_quartz_block"] = "quartz-ornate", ["minecraft:quartz_pillar"] = "quartzpillar-{axis}",
            ["minecraft:quartz_stairs"] = "quartzstairs-{half}-{facing}-free", ["minecraft:smooth_quartz_stairs"] = "quartzstairs-{half}-{facing}-free",
            ["minecraft:quartz_slab"] = "quartzslab-{slab}-free", ["minecraft:smooth_quartz_slab"] = "quartzslab-{slab}-free",
            ["minecraft:purpur_block"] = "rock-suevite", ["minecraft:purpur_pillar"] = "rock-suevite",
            ["minecraft:brick_slab"] = "brickslabs-four-red-{slab}-free|brickslabs-fire-{slab}-free", ["minecraft:brick_stairs"] = "brickstairs-four-red-{half}-{facing}-free|brickstairs-fire-{half}-{facing}-free",
            ["minecraft:lantern"] = "lantern-small-{hang}", ["minecraft:soul_lantern"] = "lantern-small-{hang}",
            ["minecraft:coal_block"] = "claybricks-uneven-four-running-black|rock-basalt", ["minecraft:soul_sand"] = "muddygravel", ["minecraft:soul_soil"] = "muddygravel",
            ["minecraft:bone_block"] = "rock-chalk", ["minecraft:netherite_block"] = "metalblock-new-plain-blackbronze",
            ["minecraft:crying_obsidian"] = "rock-obsidian", ["minecraft:infested_stone"] = "rock-andesite", ["minecraft:infested_stone_bricks"] = "stonebricks-andesite",
            ["minecraft:infested_cobblestone"] = "cobblestone-andesite", ["minecraft:infested_mossy_stone_bricks"] = "mossystonebricks-andesite",
            // Newer Minecraft blocks (1.17-1.21) and village decor: the closest real game block
            ["minecraft:moss_carpet"] = "mosslayertinted-full", ["minecraft:pale_moss_block"] = "soil-medium-sparse", ["minecraft:pale_moss_carpet"] = "mosslayertinted-patchy",
            ["minecraft:dripstone_block"] = "rock-limestone", ["minecraft:pointed_dripstone"] = "stalagsection-limestone-{drip}",
            ["minecraft:amethyst_block"] = "rock-suevite", ["minecraft:budding_amethyst"] = "rock-suevite",
            ["minecraft:amethyst_cluster"] = "crystal-amethyst-large2-{facing6}", ["minecraft:large_amethyst_bud"] = "crystal-amethyst-large1-{facing6}",
            ["minecraft:medium_amethyst_bud"] = "crystal-amethyst-cluster2-{facing6}", ["minecraft:small_amethyst_bud"] = "crystal-amethyst-cluster1-{facing6}",
            ["minecraft:powder_snow"] = "snowblock", ["minecraft:calcite"] = "rock-chalk",
            ["minecraft:pumpkin"] = "pumpkin-fruit-4", ["minecraft:carved_pumpkin"] = "pumpkin-fruit-4", ["minecraft:jack_o_lantern"] = "pumpkin-fruit-4",
            ["minecraft:pink_petals"] = "flower-heather-free", ["minecraft:wildflowers"] = "flower-wilddaisy-free",
            ["minecraft:bush"] = "tallgrass-tall-free", ["minecraft:firefly_bush"] = "tallgrass-tall-free", ["minecraft:short_dry_grass"] = "tallgrass-eaten-free", ["minecraft:tall_dry_grass"] = "tallgrass-eaten-free",
            ["minecraft:vine"] = "wildvinestatic-section-{vineside}",
            ["minecraft:cave_vines"] = "hanginglichen-oldmans-bottom", ["minecraft:cave_vines_plant"] = "hanginglichen-oldmans-segment",
            ["minecraft:hanging_roots"] = "hanginglichen-lace-bottom", ["minecraft:pale_hanging_moss"] = "hanginglichen-lace-segment",
            // Underwater plants stand in water in Minecraft; the game keeps water in its own layer, so they become the water they stood in
            ["minecraft:seagrass"] = "water-still-7", ["minecraft:tall_seagrass"] = "water-still-7", ["minecraft:kelp"] = "water-still-7", ["minecraft:kelp_plant"] = "water-still-7",
            ["minecraft:wheat"] = "crop-spelt-{age7of9}", ["minecraft:carrots"] = "crop-carrot-{age7of7}", ["minecraft:potatoes"] = "crop-parsnip-{age7of8}", ["minecraft:beetroots"] = "crop-turnip-{age3of5}",
            ["minecraft:rail"] = "woodenrails-{rail}", ["minecraft:powered_rail"] = "woodenrails-{rail}", ["minecraft:detector_rail"] = "woodenrails-{rail}", ["minecraft:activator_rail"] = "woodenrails-{rail}",
            ["minecraft:*_bed"] = "bed-woodaged-{part}-{away}",
            ["minecraft:*_wall_hanging_sign"] = "sign-wall-{away}", ["minecraft:*_wall_sign"] = "sign-wall-{away}", ["minecraft:*_hanging_sign"] = "sign-ground-{rot4}", ["minecraft:*_sign"] = "sign-ground-{rot4}",
            ["minecraft:*_shelf"] = "toolrack-{away}", ["minecraft:loom"] = "table-aged", ["minecraft:cartography_table"] = "table-aged", ["minecraft:fletching_table"] = "table-aged", ["minecraft:smithing_table"] = "table-aged",
            ["minecraft:cauldron"] = "storagevessel-black-fired", ["minecraft:water_cauldron"] = "storagevessel-black-fired", ["minecraft:lava_cauldron"] = "storagevessel-black-fired", ["minecraft:powder_snow_cauldron"] = "storagevessel-black-fired",
            ["minecraft:furnace"] = "clayoven-{away}", ["minecraft:blast_furnace"] = "clayoven-{away}", ["minecraft:smoker"] = "clayoven-{away}",
            ["minecraft:lily_pad"] = "waterlily", ["minecraft:sweet_berry_bush"] = "smallberrybush-blueberry-ripe", ["minecraft:glow_lichen"] = "attachingplant-lichen",
            ["minecraft:*_wall_banner"] = "tapestry-{away}",
            // Jay 2026-12-18: wool -> our Masonry & Bits colour blocks, terracotta -> its dyed fired clay (nearest colour; the colour pass when DJMB is not in the block list)
            ["minecraft:*_wool"] = "djmb:colorblock-{color}", ["minecraft:*_terracotta"] = "djmb:terracotta-{color}", ["minecraft:terracotta"] = "djmb:terracotta-orange",
            // Carpets: one rug colour per connected patch (Passes.CarpetsAsRugs); the game has seven small-carpet colours, wood flooring for the rest
            ["minecraft:black_carpet"] = "smallcarpet-black", ["minecraft:gray_carpet"] = "smallcarpet-black", ["minecraft:brown_carpet"] = "smallcarpet-brown", ["minecraft:orange_carpet"] = "smallcarpet-brown",
            ["minecraft:red_carpet"] = "smallcarpet-red", ["minecraft:pink_carpet"] = "smallcarpet-red", ["minecraft:purple_carpet"] = "smallcarpet-purple", ["minecraft:magenta_carpet"] = "smallcarpet-purple",
            ["minecraft:blue_carpet"] = "smallcarpet-blue", ["minecraft:cyan_carpet"] = "smallcarpet-turqoise", ["minecraft:light_blue_carpet"] = "smallcarpet-turqoise2",
            ["minecraft:*_carpet"] = "plankslab-oak-down-free",
            ["minecraft:chain"] = "{chain}", ["minecraft:iron_chain"] = "{chain}", ["minecraft:*copper_chain"] = "{chain}",
            ["minecraft:decorated_pot"] = "storagevessel-orange-fired",
            ["minecraft:suspicious_sand"] = "sand-sandstone-1", ["minecraft:suspicious_gravel"] = "gravel-andesite-land-1", ["minecraft:soul_wall_torch"] = "torchholder-aged-filled-{away}|torch-basic-lit-{facing}|torch-basic-lit-up",
            ["minecraft:ender_chest"] = "chest-{away}", ["minecraft:dispenser"] = "cobblestone-andesite", ["minecraft:dropper"] = "cobblestone-andesite", ["minecraft:note_block"] = "planks-oak-ud",
            // Candles: the game's bunch of candles holds 1-9; Minecraft's 1-4 keep their count (one candle colour in VS)
            ["minecraft:candle"] = "bunchocandles-{candles}", ["minecraft:*_candle"] = "bunchocandles-{candles}",
            ["minecraft:candle_cake"] = "bunchocandles-1", ["minecraft:*_candle_cake"] = "bunchocandles-1",
            // Pots: the game keeps the plant inside a pot as block data, so a potted plant becomes an empty fired pot
            ["minecraft:flower_pot"] = "flowerpot-red-fired", ["minecraft:potted_*"] = "flowerpot-red-fired",
            // Copper family (1.21+): lanterns, rods, bars, chests, grates and bulbs; plain copper keeps its shine, aged copper turns corroded
            ["minecraft:*copper_lantern"] = "lantern-small-{hang}", ["minecraft:*lightning_rod"] = "lightningrod",
            ["minecraft:*copper_bars"] = "ironfence-base-{conn}", ["minecraft:*copper_chest"] = "chest-{away}",
            ["minecraft:*copper_grate"] = "metalblock-{aged}-riveted-copper", ["minecraft:*copper_bulb"] = "metalblock-{aged}-riveted-copper",
            ["minecraft:*copper_stairs"] = "metalblock-{aged}-plain-copper", ["minecraft:*copper_slab"] = "metalblock-{aged}-plain-copper",
            ["minecraft:*copper"] = "metalblock-{aged}-plain-copper", ["minecraft:*copper_block"] = "metalblock-{aged}-plain-copper",
            ["minecraft:azalea"] = "leaves-placed-oak", ["minecraft:flowering_azalea"] = "djmb:blossomleaves-pink|leaves-placed-oak",
            ["minecraft:big_dripleaf"] = "fern-eaglefern", ["minecraft:big_dripleaf_stem"] = "fern-eaglefern", ["minecraft:small_dripleaf"] = "fern-deerfern",
            ["minecraft:mangrove_roots"] = "log-placed-oak-ud", ["minecraft:muddy_mangrove_roots"] = "soil-low-none",
            // Claude picks 2026-12-18 (Jay can change): vanilla first, detail may be lost
            ["minecraft:*_concrete"] = "djmb:colorblock-{color}", ["minecraft:*_concrete_powder"] = "djmb:colorblock-{color}", ["minecraft:*_shulker_box"] = "chest-{away}", ["minecraft:shulker_box"] = "chest-{away}",
            ["minecraft:enchanting_table"] = "table-normal", ["minecraft:lectern"] = "table-normal", ["minecraft:brewing_stand"] = "crucible-red-fired", ["minecraft:jukebox"] = "planks-oak-ud",
            ["minecraft:melon"] = "pumpkin-fruit-4", ["minecraft:raw_copper_block"] = "metalblock-new-plain-copper", ["minecraft:raw_gold_block"] = "metalblock-new-plain-gold", ["minecraft:raw_iron_block"] = "metalblock-new-plain-iron",
            ["minecraft:nether_wart_block"] = "clayshingleblock-red", ["minecraft:stonecutter"] = "quern-granite", ["minecraft:grindstone"] = "quern-granite", ["minecraft:bee_nest"] = "skep-reed-empty-north", ["minecraft:beehive"] = "skep-reed-empty-north",
            ["minecraft:cake"] = "air", ["minecraft:hopper"] = "air", ["minecraft:sea_pickle"] = "air", ["minecraft:daylight_detector"] = "air", ["minecraft:daylight_detector_inverted"] = "air",
            // Minecraft 26 and other blocks without a likeness of their own: the closest plain game block
            ["minecraft:*_poplar_leaves"] = "leaves-placed-maple", ["minecraft:red_poplar_leaves"] = "leaves-placed-crimsonkingmaple",
            ["minecraft:packed_ice_bricks"] = "packedglacierice|glacierice", ["minecraft:chiseled_packed_ice"] = "packedglacierice|glacierice", ["minecraft:packed_ice_brick_*"] = "packedglacierice|glacierice", ["minecraft:brittle_ice"] = "lakeice", ["minecraft:frosted_ice"] = "lakeice",
            ["minecraft:snow_bricks"] = "snowblock", ["minecraft:snow_brick_stairs"] = "snowblock", ["minecraft:snow_brick_wall"] = "snowblock", ["minecraft:snow_brick_slab"] = "{snowslab}",
            ["minecraft:resin_block"] = "daub-orange-normal", ["minecraft:resin_bricks"] = "claybricks-uneven-four-running-orange", ["minecraft:chiseled_resin_bricks"] = "claybricks-uneven-four-running-orange",
            ["minecraft:resin_brick_slab"] = "brickslabs-four-orange-{slab}-free", ["minecraft:resin_brick_stairs"] = "brickstairs-four-orange-{half}-{facing}-free", ["minecraft:resin_clump"] = "air",
            ["minecraft:packed_mud"] = "rammed-light-plain", ["minecraft:open_eyeblossom"] = "flower-orangemallow-free", ["minecraft:closed_eyeblossom"] = "flower-woad-free",
            ["minecraft:bamboo"] = "bamboo-placed-green-segment2", ["minecraft:bamboo_block"] = "stackedbamboo-{axis}", ["minecraft:stripped_bamboo_block"] = "stackedbamboo-{axis}",
            ["minecraft:sugar_cane"] = "tallplant-coopersreed-land-normal-free", ["minecraft:cactus"] = "saguarocactus-segment", ["minecraft:nether_sprouts"] = "tallgrass-short-free", ["minecraft:nether_wart"] = "air", ["minecraft:mangrove_propagule"] = "air",
            ["minecraft:crimson_nylium"] = "rock-chert", ["minecraft:warped_nylium"] = "rock-chert", ["minecraft:warped_wart_block"] = "daub-blue-normal", ["minecraft:ancient_debris"] = "rock-scoria", ["minecraft:chorus_plant"] = "log-placed-purpleheart-ud",
            ["minecraft:lapis_block"] = "daub-blue-normal", ["minecraft:diamond_block"] = "daub-blue-normal", ["minecraft:emerald_block"] = "daub-green-normal", ["minecraft:slime_block"] = "daub-green-normal", ["minecraft:dried_kelp_block"] = "daub-green-normal",
            ["minecraft:honey_block"] = "daub-yellow-normal", ["minecraft:honeycomb_block"] = "daub-yellow-normal", ["minecraft:sponge"] = "daub-yellow-normal", ["minecraft:wet_sponge"] = "daub-yellow-normal",
            ["minecraft:dead_*_coral_block"] = "claybricks-uneven-four-running-gray", ["minecraft:tube_coral_block"] = "daub-blue-normal", ["minecraft:brain_coral_block"] = "daub-pink-normal", ["minecraft:bubble_coral_block"] = "daub-pink-normal", ["minecraft:fire_coral_block"] = "claybricks-uneven-four-running-red", ["minecraft:horn_coral_block"] = "daub-yellow-normal",
            ["minecraft:composter"] = "barrel", ["minecraft:tnt"] = "planks-oak-ud", ["minecraft:crafter"] = "planks-oak-ud", ["minecraft:creaking_heart"] = "log-placed-birch-{axis}", ["minecraft:lodestone"] = "rockpolished-andesite", ["minecraft:respawn_anchor"] = "rock-obsidian",
            ["minecraft:piston"] = "cobblestone-andesite", ["minecraft:sticky_piston"] = "cobblestone-andesite", ["minecraft:end_portal_frame"] = "stonebricks-limestone", ["minecraft:sculk"] = "rock-basalt", ["minecraft:sculk_catalyst"] = "rock-basalt",
            ["minecraft:conduit"] = "air", ["minecraft:end_gateway"] = "air", ["minecraft:heavy_core"] = "air", ["minecraft:dried_ghast"] = "air", ["minecraft:test_block"] = "air", ["minecraft:test_instance_block"] = "air", ["minecraft:icicle"] = "air", ["minecraft:sulfur_spike"] = "air", ["minecraft:*copper_golem_statue"] = "air",
        };
    }

    public class MapResult
    {
        public string Code;      // null = air
        public string Source;    // list, rule, guess, color, fallback, dropped
        public string Note;
    }

    /// <summary>
    /// Turns a Minecraft block state into a Vintage Story block code: first the editable list, then
    /// shape + material rules, then a best-match search over every block in the game (so modded blocks
    /// count too), then the closest color, then a safe stand-in. Every answer says how it was found.
    /// </summary>
    public partial class McMapper
    {
        readonly Func<string, bool> exists;
        readonly Func<string, bool> isCube;
        readonly McMapConfig cfg;
        readonly List<(string code, string[] tokens)> registry;
        readonly Dictionary<string, MapResult> cache = new Dictionary<string, MapResult>();
        readonly List<(Regex re, string value)> wildcardBlocks;

        static readonly string[] ColorNames = { "light_blue", "light_gray", "white", "orange", "magenta", "yellow", "lime", "pink", "gray", "cyan", "purple", "blue", "brown", "green", "red", "black" };
        static readonly Dictionary<string, string[]> ColorWords = new Dictionary<string, string[]>
        {
            ["white"] = new[] { "white", "plain", "chalk" }, ["orange"] = new[] { "orange" }, ["magenta"] = new[] { "magenta", "pink", "violet", "purple" },
            ["light_blue"] = new[] { "lightblue", "skyblue", "blue", "turquoise" }, ["yellow"] = new[] { "yellow", "ochre" }, ["lime"] = new[] { "lime", "lightgreen", "green" },
            ["pink"] = new[] { "pink", "salmon", "rose" }, ["gray"] = new[] { "gray", "grey", "ashen", "ash", "charcoal" }, ["light_gray"] = new[] { "lightgray", "ashen", "ash", "gray", "grey" },
            ["cyan"] = new[] { "cyan", "turquoise", "turqoise", "teal", "blue" }, ["purple"] = new[] { "purple", "violet", "magenta", "pink" }, ["blue"] = new[] { "blue", "darkblue" },
            ["brown"] = new[] { "brown", "umber" }, ["green"] = new[] { "green", "darkgreen", "olive" }, ["red"] = new[] { "red", "crimson" }, ["black"] = new[] { "black", "charcoal" },
        };
        static readonly string[] DropWords = { "redstone", "rail", "button", "lever", "pressure_plate", "tripwire", "piston", "observer", "comparator", "repeater", "sapling", "flower", "tulip", "poppy", "dandelion", "orchid", "allium", "bluet", "daisy", "cornflower", "lily", "rose", "peony", "lilac", "sunflower", "mushroom", "fungus", "roots", "vine", "kelp", "seagrass", "coral", "crop", "wheat", "carrots", "potatoes", "beetroots", "stem", "cocoa", "sugar_cane", "bamboo_sapling", "sweet_berry", "cactus", "head", "skull", "banner", "sign", "item_frame", "fire", "portal", "spawner", "command", "structure", "jigsaw", "frogspawn", "egg", "candle", "torchflower", "pitcher", "glow_lichen", "sculk", "spore", "dripleaf", "azalea", "moss_carpet", "leaf_litter", "hanging", "pointed_dripstone", "amethyst_cluster", "bud", "lantern", "chain", "bell", "end_rod", "scaffolding", "cobweb_", "door" };

        /// <summary>false = treat mod blocks like any unknown block (the 1.0 behaviour), for comparisons.</summary>
        public bool UseMods = true;
        readonly ModCatalog mods;
        readonly ModProfile profile;
        readonly List<(Regex re, string value)> modBlocks, profileBlocks;
        readonly List<(string[] words, string shape)> modShapes;
        readonly HashSet<string> vsWoods, vsRocks;

        public McMapper(Func<string, bool> exists, Func<string, bool> isCube, IEnumerable<string> allCodes, McMapConfig cfg,
                        ModCatalog mods = null, string profile = null)
        {
            this.exists = c => c != null && exists(c);
            this.isCube = isCube;
            this.cfg = cfg ?? new McMapConfig();
            registry = allCodes.Select(c => (c, Tokens(c))).ToList();
            wildcardBlocks = Patterns(this.cfg.Blocks.Where(kv => kv.Key.Contains('*')));
            this.mods = mods ?? ModCatalog.BuiltIn();
            this.profile = profile != null && this.mods.Profiles.TryGetValue(profile, out var pr) ? pr : null;
            modBlocks = Patterns(this.mods.Blocks);
            profileBlocks = Patterns(this.profile?.Blocks ?? new Dictionary<string, string>());
            modShapes = this.mods.Shapes.Where(s => s.Count == 2).Select(s => (s[0].Split('_'), s[1])).ToList();
            vsWoods = registry.Where(r => r.tokens.Length == 3 && r.tokens[0] == "planks").Select(r => r.tokens[1]).ToHashSet();
            vsRocks = registry.Where(r => r.tokens.Length == 2 && r.tokens[0] == "rock").Select(r => r.tokens[1]).ToHashSet();
        }

        static List<(Regex, string)> Patterns(IEnumerable<KeyValuePair<string, string>> kvs) =>
            kvs.Select(kv => (new Regex("^" + Regex.Escape(kv.Key).Replace("\\*", ".*") + "$"), kv.Value)).ToList();

        static string[] Tokens(string code)
        {
            int c = code.IndexOf(':');
            return (c >= 0 ? code[(c + 1)..] : code).Split('-', StringSplitOptions.RemoveEmptyEntries);
        }

        public MapResult Map(string state)
        {
            if (cache.TryGetValue(state, out var r)) return r;
            r = MapUncached(state);
            cache[state] = r;
            return r;
        }

        // -------------------------------------------------------------------------------------------- parsing

        class Parsed
        {
            public string Full, Id, Name; // Id = minecraft:oak_stairs, Name = oak_stairs
            public Dictionary<string, string> P = new Dictionary<string, string>();
            public string Get(string k, string d = null) => P.TryGetValue(k, out var v) ? v : d;
        }

        static Parsed Parse(string state)
        {
            var p = new Parsed { Full = state };
            int b = state.IndexOf('[');
            p.Id = b >= 0 ? state[..b] : state;
            if (!p.Id.Contains(':')) p.Id = "minecraft:" + p.Id;
            p.Name = p.Id[(p.Id.IndexOf(':') + 1)..];
            if (b >= 0)
                foreach (var kv in state[(b + 1)..].TrimEnd(']').Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    int e = kv.IndexOf('=');
                    if (e > 0) p.P[kv[..e].Trim()] = kv[(e + 1)..].Trim();
                }
            return p;
        }

        // Placeholder values
        /// <summary>Vintage Story names ladders and beds after the side they're on (wall, foot end), Minecraft after where they look.</summary>
        static string Away(Parsed p) => Facing(p) switch { "north" => "south", "south" => "north", "east" => "west", _ => "east" };
        static string Facing(Parsed p) => p.Get("facing") is string f && f is "north" or "east" or "south" or "west" ? f : "north";
        static string StairHalf(Parsed p) => p.Get("half") == "top" ? "down" : "up";
        static string SlabHalf(Parsed p) => p.Get("type") == "top" ? "up" : "down";
        static string Axis(Parsed p) => p.Get("axis") switch { "x" => "we", "z" => "ns", _ => "ud" };
        static string Conn(Parsed p)
        {
            string s = "";
            foreach (var (k, c) in new[] { ("north", 'n'), ("east", 'e'), ("south", 's'), ("west", 'w') })
            {
                var v = p.Get(k);
                if (v != null && v != "false" && v != "none") s += c;
            }
            return s.Length == 0 ? "empty" : s;
        }

        string Fill(string template, Parsed p, string wood, string rock) => AgeRe.Replace(FillColor(template, p)
            .Replace("{facing6}", p.Get("facing") ?? "up").Replace("{pane}", PaneDir(p))
            .Replace("{facing}", Facing(p)).Replace("{away}", Away(p)).Replace("{half}", StairHalf(p)).Replace("{slab}", SlabHalf(p))
            .Replace("{axis}", Axis(p)).Replace("{conn}", Conn(p)).Replace("{open}", p.Get("open") == "true" ? "opened" : "closed")
            .Replace("{wood}", wood ?? "oak").Replace("{rock}", rock ?? "andesite")
            .Replace("{part}", p.Get("part") == "head" ? "head" : "feet").Replace("{rail}", Rail(p)).Replace("{rot4}", Rot4(p))
            .Replace("{drip}", Drip(p)).Replace("{vineside}", VineSide(p)).Replace("{snowslab}", p.Get("type") is "top" or "double" ? "snowblock" : "snowlayer-4").Replace("{shelfside}", Facing(p) is "north" or "south" ? "ns" : "we").Replace("{chain}", p.Get("axis", "y") == "y" ? "supportchain-two" : "air")
            .Replace("{hang}", p.Get("hanging") == "true" ? "down" : "up")
            .Replace("{aged}", p.Name.Contains("exposed") || p.Name.Contains("weathered") || p.Name.Contains("oxidized") ? "corroded" : "new")
            .Replace("{candles}", int.TryParse(p.Get("candles"), out var nc) ? Math.Clamp(nc, 1, 9).ToString() : "1"),
            m => Age(p, int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value)));

        static readonly Regex AgeRe = new Regex(@"\{age(\d+)of(\d+)\}");
        /// <summary>Minecraft crop age 0..mcMax scaled to Vintage Story stages 1..vsStages.</summary>
        static string Age(Parsed p, int mcMax, int vsStages)
        {
            int a = int.TryParse(p.Get("age"), out var v) ? Math.Clamp(v, 0, mcMax) : mcMax;
            return (1 + (int)Math.Round(a * (vsStages - 1) / (double)mcMax)).ToString();
        }
        /// <summary>Rail shape: straight and sloped rails lie flat along their line; curves keep their turn.</summary>
        static string Rail(Parsed p) => (p.Get("shape") ?? "north_south") switch
        {
            "east_west" or "ascending_east" or "ascending_west" => "flat_we",
            "south_east" => "curved_es", "south_west" => "curved_sw", "north_west" => "curved_wn", "north_east" => "curved_ne",
            _ => "flat_ns",
        };
        /// <summary>A standing sign's 16 turns rounded to the four sides. Rotation 0 looks south, and that is Vintage Story's "north" sign.</summary>
        static string Rot4(Parsed p) => (((int.TryParse(p.Get("rotation"), out var r) ? r : 0) + 2) / 4 % 4) switch { 0 => "north", 1 => "east", 2 => "south", _ => "west" };
        /// <summary>Pointed dripstone thickness to the game's stalactite section sizes (thin tip to thick base).</summary>
        static string Drip(Parsed p) => p.Get("thickness") switch { "tip" or "tip_merge" => "04", "frustum" => "08", "middle" => "10", _ => "14" };
        /// <summary>The first wall a vine hangs on. Vintage Story names a vine after the side it faces, so a vine on the north wall is "south".</summary>
        static string VineSide(Parsed p) => new[] { "north", "east", "south", "west" }.FirstOrDefault(d => p.Get(d) == "true") switch { "south" => "north", "east" => "west", "west" => "east", _ => "south" };

        /// <summary>The code if the game has it. "a|b" tries each in turn; a profile's Domains are tried for codes without one.</summary>
        string Valid(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            if (code.Contains('|')) { foreach (var c in code.Split('|')) { var v = Valid(c); if (v != null) return v; } return null; }
            if (code == "air") return "air";
            string full = code.Contains(':') ? code : "game:" + code;
            if (exists(full)) return full;
            if (!code.Contains(':') && profile?.Domains != null)
                foreach (var d in profile.Domains) if (exists(d + ":" + code)) return d + ":" + code;
            return null;
        }

        /// <summary>{color} = the Minecraft color word without underscores (light_blue -> lightblue), {glass} = the first glass color the game has for it.</summary>
        string FillColor(string template, Parsed p)
        {
            if (!template.Contains("{color}") && !template.Contains("{glass}")) return template;
            string color = ColorNames.FirstOrDefault(c => p.Name == c || p.Name.StartsWith(c + "_") || p.Name.Contains("_" + c + "_")) ?? "white";
            string glass = ColorWords[color].Select(w => "glass-" + w).Select(Valid).FirstOrDefault(v => v != null)?.Split('-')[1] ?? "plain";
            return template.Replace("{color}", color.Replace("_", "")).Replace("{glass}", glass);
        }

        string FirstValid(params string[] codes)
        {
            foreach (var c in codes) { var v = Valid(c); if (v != null) return v; }
            return null;
        }

        static MapResult R(string code, string source, string note = null) => new MapResult { Code = code == "air" ? null : code, Source = source, Note = note };

        // -------------------------------------------------------------------------------------------- the steps

        MapResult MapUncached(string state)
        {
            var p = Parse(state);
            if (p.Id.StartsWith("legacy:")) return Fallback(p, "old block id not known");

            // 0. The chosen profile's own list (our pack's barrier, colored blocks...): a profile is picked on purpose, so it goes first
            foreach (var (re, t) in profileBlocks)
                if (re.IsMatch(p.Id)) { var v = Valid(Fill(t, p, null, null)); if (v != null) return R(v, "list", "profile"); }

            // 1. The editable list: full state, then id, then wildcards
            foreach (var key in new[] { p.Full, p.Id })
                if (cfg.Blocks.TryGetValue(key, out var t))
                {
                    var v = Valid(Fill(t, p, null, null));
                    if (v != null) return R(v, "list");
                }
            foreach (var (re, t) in wildcardBlocks)
                if (re.IsMatch(p.Id)) { var v = Valid(Fill(t, p, null, null)); if (v != null) return R(v, "list"); }

            // 1c. Blocks from Minecraft mods: read shape + material from the name
            if (UseMods && !p.Id.StartsWith("minecraft:"))
            {
                var m = MapModded(p);
                if (m != null) return m;
            }

            // 2. Shape + material rules
            var rule = Rules(p);
            if (rule != null) return rule;

            // 3. Things that are decoration/mechanics with no good VS block: leave empty, say so
            if (DropWords.Any(w => p.Name.Contains(w)))
            {
                var guessed = Guess(p, minScore: 6);
                if (guessed != null) return guessed;
                return R("air", "dropped", "small decoration or mechanism, left empty");
            }

            // 4. Best match over every block in the game
            var g = Guess(p, minScore: 4);
            if (g != null) return g;

            // 5. Closest color
            var col = ColorMatch(p);
            if (col != null) return col;

            return Fallback(p, "no close match");
        }

        // Material helpers ---------------------------------------------------------------------------

        string WoodOf(string material)
        {
            if (material == null) return null;
            foreach (var kv in cfg.Woods.OrderByDescending(k => k.Key.Length))
                if (material == kv.Key || material.StartsWith(kv.Key + "_") || material.EndsWith("_" + kv.Key))
                    return Valid($"planks-{kv.Value}-ud") != null ? kv.Value : "oak";
            return null;
        }

        static readonly (string prefix, string look)[] StonePrefixes =
        {
            ("infested_", null), ("reinforced_", null), ("potent_", null), ("gilded_", null), ("mossy_", "mossy"), ("cracked_", "cracked"),
            ("polished_", "polished"), ("smooth_", "polished"), ("cut_", "bricks"), ("chiseled_", "bricks"),
        };
        static readonly string[] BrickSuffixes = { "_bricks", "_brick", "_tiles", "_tile" };

        string RockOf(string material, out string style)
        {
            style = null;
            if (material == null) return null;
            string m = material;
            // Prefixes can stack in any order: chiseled_polished_blackstone, cracked_polished_blackstone_bricks
            for (bool again = true; again;)
            {
                again = false;
                foreach (var (prefix, look) in StonePrefixes)
                    if (m.StartsWith(prefix)) { m = m[prefix.Length..]; if (style == null || look == "mossy" || look == "cracked") style = look ?? style; again = true; }
            }
            foreach (var suffix in BrickSuffixes)
                if (m.EndsWith(suffix)) { m = m[..^suffix.Length]; style = style switch { "mossy" => "mossybricks", "cracked" => "cracked", _ => "bricks" }; break; }
            if (m.EndsWith("_pillar")) m = m[..^7];
            if (m == "cobblestone" || m == "cobbled_deepslate") style ??= "cobble";
            if (m == "stone" && style is "bricks" or "mossybricks" or "cracked") m = "stone_brick";

            string rock = null;
            if (cfg.Rocks.TryGetValue(m, out var r1)) rock = r1;
            else if (cfg.Rocks.TryGetValue(m + "_brick", out var r2)) rock = r2;
            else if (cfg.Rocks.TryGetValue(material, out var r3)) rock = r3;
            if (rock == null) return null;
            style ??= "raw";
            return rock;
        }

        static readonly (string suffix, string shape)[] Shapes =
        {
            ("_wall_hanging_sign", "drop"), ("_hanging_sign", "drop"), ("_wall_sign", "drop"), ("_sign", "drop"),
            ("_stairs", "stairs"), ("_slab", "slab"), ("_wall", "wall"), ("_fence_gate", "gate"), ("_fence", "fence"),
            ("_trapdoor", "trapdoor"), ("_door", "door"), ("_pressure_plate", "drop"), ("_button", "drop"),
            ("_stained_glass_pane", "pane"), ("_glass_pane", "pane"), ("_pane", "pane"), ("_stained_glass", "glass"),
            ("_carpet", "carpet"), ("_wool", "color"), ("_concrete_powder", "color"), ("_concrete", "color"), ("_glazed_terracotta", "color"),
            ("_terracotta", "color"), ("_leaves", "leaves"), ("_log", "log"), ("_wood", "log"), ("_stem", "log"), ("_hyphae", "log"),
            ("_planks", "planks"), ("_bed", "drop"), ("_banner", "drop"), ("_candle", "drop"), ("_sapling", "drop"), ("_shulker_box", "color"),
        };

        MapResult Rules(Parsed p)
        {
            string name = p.Name, shape = "block", material = name;

            // Light blocks: DJK Compat glow blocks when that mod is there, else paper lanterns
            string glow = name switch
            {
                "glowstone" => "djmb:glowblock-crystal-amber",
                "shroomlight" => "djmb:glowblock-glowshroom",
                "sea_lantern" => "djmb:glowblock-crystal-blue",
                "ochre_froglight" or "pearlescent_froglight" or "verdant_froglight" => "djmb:glowblock-lanternglass",
                "jack_o_lantern" or "magma_block" => "djmb:glowblock-emberrock",
                "end_rod" or "beacon" => "djmb:glowblock-crystal-white",
                _ => null,
            };
            if (glow != null) return Pick(p, "rule", glow, "paperlantern-on");

            // Redstone does nothing in Vintage Story: keep only its red look
            if (name.Contains("redstone") || name is "repeater" or "comparator" or "observer" or "target")
            {
                if (name == "redstone_wire") return Pick(p, "rule", "smallcarpet-red") ?? R("air", "dropped", "redstone dust");
                if (name is "repeater" or "comparator")
                {
                    var slab = GuessTokens(new[] { "slab", "red", "down" }, new[] { "slab", "red" }, 6);
                    return slab != null ? R(slab, "rule", "redstone part, now a red slab") : R("air", "dropped", "redstone part");
                }
                if (name is "redstone_torch" or "redstone_wall_torch") return Pick(p, "rule", "torch-basic-extinct-up") ?? R("air", "dropped", "redstone torch");
                if (name is "redstone_block" or "redstone_lamp" or "redstone_ore" or "deepslate_redstone_ore" or "target" or "observer")
                    return Pick(p, "rule", "claybricks-red", "claybricks-fire") ?? ColorMatch(p, "red");
            }
            bool stripped = false;
            if (name.StartsWith("stripped_")) { stripped = true; name = name[9..]; material = name; }
            foreach (var (suffix, sh) in Shapes)
                if (name.EndsWith(suffix)) { shape = sh; material = name[..^suffix.Length]; break; }
            if (name == "glass_pane") { shape = "pane"; material = ""; }
            if (name == "terracotta") { shape = "color"; material = "orange"; }

            string wood = WoodOf(material);
            string style;
            string rock = RockOf(material ?? "", out style);
            if (wood != null) rock = null;
            string color = ColorNames.FirstOrDefault(c => material == c || (material ?? "").StartsWith(c + "_"));
            var shaped = Shaped(p, shape, material, wood, rock, style, color, stripped, SlabHalf(p));
            // Stairs and slabs keep their shape and direction even when their material has no likeness
            if (shaped == null && shape is "stairs" or "slab" && UseMods)
            {
                string brick = color switch { "white" => "cream", "light_gray" or "gray" => "gray", "yellow" => "tan", "black" or "brown" or "orange" or "red" => color, _ => null };
                bool full = shape == "slab" && p.Get("type") == "double";
                if (brick != null && !full) return Pick(p, "color", shape == "stairs" ? $"brickstairs-four-{brick}-{StairHalf(p)}-{Facing(p)}-free" : $"brickslabs-four-{brick}-{SlabHalf(p)}-free");
                if (color == null) return Pick(p, "fallback", full ? "stonebricks-andesite" : shape == "stairs" ? $"stonebrickstairs-andesite-{StairHalf(p)}-{Facing(p)}-free" : $"stonebrickslab-andesite-{SlabHalf(p)}-free");
            }
            return shaped;
        }

        /// <summary>The Vintage Story block for a shape made of a material (wood and rock are Vintage Story names).</summary>
        MapResult Shaped(Parsed p, string shape, string material, string wood, string rock, string style, string color, bool stripped, string slabDir)
        {
            material ??= "";
            switch (shape)
            {
                case "drop": return R("air", "dropped", "signs, beds, banners, buttons and the like are left empty");
                case "door":
                    {
                        if (p.Get("half") == "upper") return R("air", "rule", "top half of a door");
                        // Which way it looks, its hinge and whether it is open go into the door's own data (VsBlockData)
                        return Pick(p, "rule", material == "iron" ? "metaldoor-solid-iron" : null, $"door-solid-{wood ?? "oak"}", "door-solid-oak") ?? R("air", "dropped", "no matching door in the game");
                    }

                case "planks":
                    if (wood != null) return Pick(p, "rule", $"planks-{wood}-ud");
                    break;
                case "log":
                    if (wood != null) return Pick(p, "rule", stripped ? $"debarkedlog-{wood}-{Axis(p)}" : $"log-placed-{wood}-{Axis(p)}", $"log-placed-{wood}-ud");
                    break;
                case "leaves":
                    if (wood != null) return Pick(p, "rule", $"leaves-placed-{wood}", "leaves-placed-oak");
                    break;
                case "stairs":
                    if (wood != null) return Pick(p, "rule", $"plankstairs-{wood}-{StairHalf(p)}-{Facing(p)}-free");
                    if (rock != null)
                        return Pick(p, "rule",
                            style == "cobble" || style == "mossy" ? $"cobblestonestairs-{rock}-{StairHalf(p)}-{Facing(p)}-free" : null,
                            style == "polished" ? $"polishedrockstairs-{rock}-{StairHalf(p)}-{Facing(p)}-free" : null,
                            $"stonebrickstairs-{rock}-{StairHalf(p)}-{Facing(p)}-free",
                            $"cobblestonestairs-{rock}-{StairHalf(p)}-{Facing(p)}-free",
                            $"stonebrickstairs-andesite-{StairHalf(p)}-{Facing(p)}-free");
                    break;
                case "slab":
                    bool dbl = p.Get("type") == "double";
                    if (wood != null) return Pick(p, "rule", dbl ? $"planks-{wood}-ud" : $"plankslab-{wood}-{slabDir}-free");
                    if (rock != null)
                    {
                        if (dbl) return Pick(p, "rule", FullStone(rock, style));
                        return Pick(p, "rule",
                            style == "cobble" || style == "mossy" ? $"cobblestoneslab-{rock}-{slabDir}-free" : null,
                            style == "polished" ? $"polishedrockslab-{rock}-{slabDir}-free" : null,
                            $"stonebrickslab-{rock}-{slabDir}-free",
                            $"cobblestoneslab-{rock}-{slabDir}-free",
                            $"stonebrickslab-andesite-{slabDir}-free");
                    }
                    break;
                case "wall":
                    if (rock != null || wood == null) return Pick(p, "rule", $"drystonefence-{rock ?? "andesite"}-{Conn(p)}-free", $"drystonefence-andesite-{Conn(p)}-free");
                    break;
                case "fence":
                    if (wood != null) return Pick(p, "rule", $"woodenfence-{wood}-{Conn(p)}-free", $"woodenfence-oak-{Conn(p)}-free");
                    if (rock != null) return Pick(p, "rule", $"drystonefence-{rock}-{Conn(p)}-free");
                    break;
                case "gate":
                    {
                        string dir = Facing(p) is "east" or "west" ? "w" : "n";
                        string open = p.Get("open") == "true" ? "opened" : "closed";
                        return Pick(p, "rule", $"woodenfencegate-{wood ?? "oak"}-{dir}-{open}-left-free", $"woodenfencegate-oak-{dir}-closed-left-free");
                    }
                case "trapdoor":
                    if (material == "iron") return Pick(p, "rule", "trapdoor-bars-iron-1");
                    return Pick(p, "rule", wood is "oak" or "acacia" or "kapok" || wood == null ? $"trapdoor-window-{wood ?? "oak"}-1" : $"trapdoor-solid-{wood}-1", $"trapdoor-window-{wood ?? "oak"}-1", "trapdoor-window-oak-1");
                case "pane":
                    {
                        bool ns = Conn(p).Contains('n') || Conn(p).Contains('s');
                        string o = ns ? "ns" : "ew";
                        var g = GuessTokens(new[] { "glasspane", o }, new[] { "glasspane" }, 4);
                        if (g != null) return R(g, "rule");
                        break;
                    }
                case "glass":
                    if (color != null) return Pick(p, "rule", ColorWords[color].Select(w => $"glass-{w}").Append("glass-plain").ToArray());
                    break;
                case "carpet":
                    if (color != null) return Pick(p, "rule", ColorWords[color].Select(w => $"smallcarpet-{w}").ToArray()) ?? R("air", "dropped", "no carpet in that color");
                    return R("air", "dropped", "carpet");
                case "color":
                    if (color != null) return ColorMatch(p, color);
                    break;
                case "block":
                    if (wood != null && (material.EndsWith("_planks") || material == wood)) break;
                    if (rock != null) return Pick(p, "rule", FullStone(rock, style).Append($"rock-{rock}").Append("stonebricks-andesite").ToArray());
                    if (material.EndsWith("_ore"))
                    {
                        string host = material.StartsWith("deepslate_") ? "slate" : "andesite";
                        return Pick(p, "rule", $"rock-{host}");
                    }
                    break;
            }
            return null;
        }

        string[] FullStone(string rock, string style) => style switch
        {
            "cobble" => new[] { $"cobblestone-{rock}", $"stonebricks-{rock}" },
            "mossy" => new[] { $"mossycobblestone-{rock}", $"cobblestone-{rock}" },
            "mossybricks" => new[] { $"mossystonebricks-{rock}", $"stonebricks-{rock}" },
            "cracked" => new[] { $"crackedstonebricks-{rock}", $"stonebricks-{rock}" },
            "bricks" => new[] { $"stonebricks-{rock}", $"cobblestone-{rock}" },
            "polished" => new[] { $"polishedrock-{rock}", $"rockpolished-{rock}", $"stonebricks-{rock}" },
            _ => new[] { $"rock-{rock}", $"stonebricks-{rock}" },
        };

        MapResult Pick(Parsed p, string source, params string[] codes)
        {
            var v = FirstValid(codes.Where(c => c != null).ToArray());
            return v == null ? null : R(v, source);
        }


        // The search ---------------------------------------------------------------------------------

        static readonly Dictionary<string, string> TokenSynonyms = new Dictionary<string, string>
        {
            ["stairs"] = "stairs", ["slab"] = "slab", ["fence"] = "fence", ["wall"] = "fence", ["planks"] = "planks", ["log"] = "log", ["wood"] = "log",
            ["leaves"] = "leaves", ["glass"] = "glass", ["pane"] = "glasspane", ["bricks"] = "bricks", ["brick"] = "bricks", ["trapdoor"] = "trapdoor",
            ["lantern"] = "lantern", ["torch"] = "torch", ["table"] = "table", ["barrel"] = "barrel", ["chest"] = "chest", ["bookshelf"] = "bookshelf",
            ["pot"] = "flowerpot", ["carpet"] = "carpet", ["ladder"] = "ladder", ["anvil"] = "anvil", ["hay"] = "hay", ["ore"] = "ore", ["block"] = null,
        };

        MapResult Guess(Parsed p, int minScore)
        {
            var words = p.Name.Split('_', StringSplitOptions.RemoveEmptyEntries).ToList();
            var tokens = new List<string>();
            var must = new List<string>();
            foreach (var w in words)
            {
                if (TokenSynonyms.TryGetValue(w, out var syn)) { if (syn != null) { tokens.Add(syn); must.Add(syn); } continue; }
                tokens.Add(w);
            }
            string wood = WoodOf(p.Name);
            if (wood != null) tokens.Add(wood);
            if (RockOf(p.Name, out _) is string rock) tokens.Add(rock);
            if (p.Get("facing") is string f) tokens.Add(f);
            var g = GuessTokens(tokens.ToArray(), must.ToArray(), minScore);
            return g == null ? null : R(g, "guess", "closest name match");
        }

        string GuessTokens(string[] wanted, string[] must, int minScore)
        {
            string best = null; double bestScore = 0;
            foreach (var (code, toks) in registry)
            {
                bool ok = true;
                foreach (var m in must) if (!toks.Any(t => t.Contains(m))) { ok = false; break; }
                if (!ok) continue;
                double s = 0;
                foreach (var w in wanted)
                {
                    if (toks.Contains(w)) s += 3;
                    else if (w.Length >= 4 && toks.Any(t => t.Contains(w))) s += 1.5;
                }
                if (s <= 0) continue;
                s -= 0.25 * toks.Length;                         // prefer plain variants
                if (code.StartsWith("game:")) s += 0.2;          // prefer vanilla on ties
                if (s > bestScore) { bestScore = s; best = code; }
            }
            return bestScore >= minScore ? best : null;
        }

        MapResult ColorMatch(Parsed p, string color = null)
        {
            color ??= ColorNames.FirstOrDefault(c => p.Name.StartsWith(c + "_") || p.Name.Contains("_" + c + "_") || p.Name.EndsWith("_" + c));
            if (color == null) return null;
            string[] words = ColorWords[color];
            // Prefer solid full blocks whose code names the color; plaster/shingle/brick style blocks first
            // Smooth wall blocks first (plaster, plain daub), then bricks; roof shingles only as a last resort since they look wrong on walls
            string[] families = { "plaster", "daub", "claybricks", "brickcourse", "planks", "clayshingleblock", "shingleblock" };
            foreach (var w in words)
                foreach (var fam in families)
                {
                    var hit = registry.Where(r => r.tokens.Length > 1 && r.tokens[0] == fam && r.tokens.Contains(w) && isCube(r.code))
                                      .OrderBy(r => r.tokens.Contains("normal") || r.tokens.Contains("plain") ? 0 : r.tokens.Contains("cracked") || r.tokens.Contains("wattle") ? 2 : 1).FirstOrDefault();
                    if (hit.code != null) return R(hit.code, "color", $"closest {color} block");
                }
            foreach (var w in words)
            {
                var hit = registry.Where(r => r.tokens.Contains(w) && isCube(r.code)).OrderBy(r => r.tokens.Length).FirstOrDefault();
                if (hit.code != null) return R(hit.code, "color", $"closest {color} block");
            }
            return null;
        }

        /// <summary>
        /// For a Vintage Story code the game does not have: the closest one it does have. Keeps the start of the
        /// name (the block type) and as many of its parts as possible; null if nothing is close.
        /// </summary>
        public string ClosestExisting(string code)
        {
            string full = code.Contains(':') ? code : "game:" + code;
            if (exists(full)) return full;
            var parts = full[(full.IndexOf(':') + 1)..].Split('-');
            string best = null; double bestScore = 0;
            foreach (var (c, toks) in registry)
            {
                if (toks.Length == 0 || toks[0] != parts[0]) continue;
                double s = 1;
                for (int i = 1; i < parts.Length; i++)
                {
                    if (i < toks.Length && toks[i] == parts[i]) s += 2;
                    else if (toks.Contains(parts[i])) s += 1;
                }
                s -= 0.1 * Math.Abs(toks.Length - parts.Length);
                if (c.StartsWith("game:")) s += 0.05;
                if (s > bestScore) { bestScore = s; best = c; }
            }
            if (best != null) return best;
            return GuessTokens(parts, new string[0], 4);
        }

        MapResult Fallback(Parsed p, string why)
        {
            string n = p.Name;
            if (n.Contains("glass")) return R(FirstValid("glass-plain") ?? "air", "fallback", why);
            if (WoodOf(n) != null || n.Contains("wood") || n.Contains("plank") || n.Contains("log")) return R(FirstValid($"planks-{WoodOf(n) ?? "oak"}-ud", "planks-oak-ud"), "fallback", why);
            return R(FirstValid("stonebricks-andesite", "cobblestone-andesite", "rock-andesite", "rock-granite"), "fallback", why);
        }
    }
}

