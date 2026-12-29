# VAWE - Vintage Async WorldEdit

> **Made with AI:** VAWE's code, texts and pictures are made by Jason together with Claude, an AI by Anthropic. The mod itself uses no AI and needs none.

![VAWE](docs/banner.jpg)

> **The WorldEdit Genie.** Paste entire kingdoms in seconds.

VAWE pastes huge WorldEdit builds and clears, fills or replaces huge areas without freezing or crashing your server. It works a few chunk pieces per tick, bottom layer first, and slows down when the server is busy. Lighting is fixed once all the building is done, and unfinished pastes, fills and shapes carry on after a restart.

It is in the spirit of FastAsyncWorldEdit from the Minecraft world, and works alongside Vintage Story's built-in WorldEdit: VAWE reads your normal WorldEdit selection (or you type the corners).

**Rule one: big builds must never crash your server.**

- Game: Vintage Story 1.22.x (built on 1.22.7, tested on 1.22.7 and 1.22.8)
- One download. Put it on the server and players install nothing. Works in single player.
- Players who also put the same zip in their own `Mods` folder get on-screen menus, a manual and a wizard (optional).
- No other mods required.

## Features

**The // commands**
- **If you know WorldEdit, you already know this:** `//set`, `//replace`, `//copy`, `//paste`, `//stack`, `//undo`, `//brush` and the rest, 63 in all, with the same arguments and flags.
- **Cylinder and sphere selections** with their real outline.
- **Terrain tools:** smooth, naturalize, overlay, drain, fix water, snow, thaw and regen.
- **Undo that puts back everything:** both layers of every spot, chest contents, decor and roof pieces included. `//redo` too.
- **Change your mind about a stone:** `//restone blue red` turns one stone into another in every shape at once, stairs, slabs, pillars and windows included, and keeps each finish.
- **No monsters while you build:** `//butcher` clears them around you, `//butcher 50 2h` or `//butcher sel forever` keeps them out too. Animals, pets, traders and armor stands stay, and `//undo` brings back what is gone.
- **Block numbers:** `//distr` gives each block in your selection a short number, so `//replace 003 036` does the job of two long names. A granite pillar and a marble one get their own, also when the mod keeps the stone inside the block.
- **Vanishing walls:** mark blocks with the wand, sneak and right click a lever, and that lever makes them vanish and brings them back.

**Building**
- **Paste, pasteat, batch:** paste builds at your mark, at exact coordinates, or many pieces from one list. Turn them or mirror them.
- **Small fixes too:** a wall one block higher, half a building three steps to the side. See [Small fixes](#small-fixes).
- **The whole build comes along:** support beams, decor, chest and sign contents, armor stands, creatures, boats and VS Siding panels.
- **Fill, clear, replace, walls, outline,** with % block mixes like `70%rock-granite,30%cobblestone-granite`.
- **Shapes:** sphere, cylinder and pyramid, solid or hollow. Spheres can be cut to a dome or bowl.
- **Masks:** limit any edit to `surface`, `exposed`, "on top of X", "under X" and more. `/vawe gmask` sets one for all your edits.
- **Scripts:** `/vawe run` plays a text file of commands, so a whole build recipe is one file.
- **Minecraft builds:** `.schem`, `.schematic`, `.litematic` and `.nbt`. Pick a file on your own PC in the menu, see its ghost, print your city. Doors, chests and signs work, and a report says what each block became. See [Minecraft builds](#minecraft-builds).

**Speed and safety**
- **Background printing:** a few chunk pieces per tick, bottom layer first, in tiles with chunks loaded ahead. It slows down by itself when the server is busy.
- **Speed control:** `/vawe speed gentle|slow|normal|fast|turbo`. Admins set a top speed for everyone else. `gentle` is for busy servers: slow, lit as it goes.
- **Beams in, lights later:** big jobs (20,000+ blocks) go in unlit at full speed so you see them appear; the lighting follows in the background once building is done.
- **Queue:** stack up jobs and walk away. Status, pause, resume, cancel one job, a batch or everything.
- **Carries on after a restart:** the queue, waiting lighting and running undos are saved and pick up where they stopped.
- **Read-ahead:** the next files in a batch load while the current one builds.

**Water and lava**
- **Skip them:** `-nolava`, `-nowater` or `-noliquids` on any paste.
- **Pour them last:** `-flowlater` lets liquids flow only after all building and lighting is done, so lava falls can't wreck the build. `-flowmanual` waits for `/vawe flow`.
- **Clean undo:** undoing a paste also clears the water and lava that spread from it, up to 8 blocks out.

**Lighting**
- **One pass at the end:** everything built is lit once, on its own background thread, with no crash-prone clashes with the game's lighting.
- **Shown as its own stage** in chat, the console and the HUD, with a note not to pile on more commands meanwhile.

**Undo**
- **Disk undo for every job,** including whole batches and scripts as one step. Pick an older step with `/vawe undo #job`.

**See before you build**
- **Preview:** `/vawe preview on` shows a paste, fill, shape or whole batch as a box and waits for `/vawe confirm`. Everything else carries on meanwhile: other jobs, undo, lighting and other players.
- **Job highlight:** the running job's area and current piece are outlined in the world.
- **Size and counts:** `/vawe size`, `count`, `distr` and `list`.
- **Settings live:** `/vawe reload` applies `vawe.json` changes without a restart.
- **Help in chat:** `/vawe help` lists every command; `/vawe help <command>` shows its syntax, what it does and an example.
- **Typos caught:** a mistyped build, list or script name answers "Did you mean ...?" with the closest names in the WorldEdit folder.

**The wand**
- **The VAWE axe or the wizard staff:** VAWE turns the game's magic wand into its own wooden axe, or (`WandStyle` = `staff`) a gnarled wizard staff with a glowing blue gem and sparks, for everyone, with nothing to install. Server owners can switch back to the vanilla wand. VAWE CUI players get a sharper staff and can pick their own look.

**Build by hand (ghost)**
- **Ghost blueprint:** `/vawe ghost <file>` lays a build out where it goes without placing a block, so anyone (survival players too, by default) can build it themselves. VAWE keeps comparing it with the world: blocks placed, missing, wrong (red) or turned the wrong way (orange), layer by layer, with the next block to place in yellow. It stays across restarts.
- **Materials:** `/vawe materials <file>` counts what a build needs; `/vawe materials ghost` lists what is still to place, what you carry and what you still have to get.
- Works for everyone through the game's own block highlights. VAWE CUI draws it as see-through copies of the real blocks, with a panel (Ctrl+Shift+G): progress bar, layer slider, the next block, and a material list that counts your bags live.

**On-screen menus (VAWE CUI), built in and never required**
- **Wizard and manual (Ctrl+Shift+M):** pick a build from a list with its size and block count, set spot, turn, liquids and speed, preview, confirm. Also shapes with a live outline, fills, batches, undo, the full searchable manual and the server's settings. Each wizard shows the command it sends. Classic mode hides it all.
- **HUD:** job bar, blocks per second, time left, queue, selection size, speed, amber lighting bar. Top-left by default, movable.
- **My Creative Mode (`//mcmode` or Ctrl+Shift+F):** flying in creative the way your fingers expect. WASD keeps your height to the hair wherever you look, also with the map open. Normal flight is 10.9 blocks a second, up and down with Space and Shift 7.5, and you glide on a little when you let go (a switch in the settings window stops you at once). Tab doubles the speed until you let go of forward (the sprint key or a double tap on forward do too). `//mcmode 1.3` sets another normal speed for good, by the numbers F1 and F2 show; those two work as always. Space and Shift together hang you still in the air, crouched, for a crouch click that changes a window or a pillar; one crouch click does one thing, however long you hold it. Shift down onto the ground and you walk, at walking speed; double tap Space to fly again. You reach 6 blocks (the wand keeps its long reach). Hold the button and glide, and every block you pass gets exactly one stone, or is broken, at any speed; a click is one stone as ever, standing still the button repeats as in the game, and with tools, food and wands the button works as in the game. Tab can be changed in the game's controls: "VAWE: fly faster".
- **Let there be `//light`.** A strong light around you that comes along while you build, in creative and spectator, so you can work through the night and in dark halls without changing the time. It reaches 100 blocks, `//light 200` sets another distance (5 to 500), and stone shows its true colors. `//light area` puts full daylight on the marked area and everything that stands on it, up to the sky, and stays there. `//light` again, or `//light off`, puts it out. The sky stays night, only you see it, and it works on any server: no block is placed and nothing is saved.
- **Panel (Ctrl+Shift+V):** pause, cancel, confirm, speed slider, queue and undo history.
- **In the world:** grid lines, chunk borders, true shape outlines, and see-through ghosts made of the real blocks: a held paste shows exactly where it will sit before you confirm, however big (the part near you first, then the rest). Chiseled blocks and other mods' shaped blocks show the way they will really look. The menu folds away when the preview shows, so you can walk around it, and keys move it, turn it, build it or drop it.

Real numbers, measured with 1.15.1 on game 1.22.7. The server had 4 processor cores (2.1 GHz), no other content mods, and two test connections online. The build was a solid 200 x 50 x 201 box of mixed stone, 2,010,000 blocks:

| `/vawe speed` | Fill or paste | Undo | Lighting, afterwards |
|---|---|---|---|
| `turbo` | 12 s | 10 to 12 s | about 30 s |
| `normal` | 20 s | 14 to 16 s | about 30 s |
| `gentle` | 100 s (fill) | not measured | about 30 s |

The server kept answering all the while: its slowest answer was a third of a second, with no "server overloaded" warnings. The whole server used 1.2 to 1.7 GB of memory. Your numbers depend on your machine, your other mods and whether the land has to be generated first.

## Install

1. Download `vawe_x.y.z.zip` from [Releases](https://github.com/Studio-0b10/VAWE/releases) or the [mod database](https://mods.vintagestory.at/vawe). Don't unzip it.
2. Put it in the server's `Mods` folder (your own `Mods` folder for single player). Players don't need to install anything to join.
3. Optional, for builders: put the same zip in your own `Mods` folder to get the on-screen menus (VAWE CUI). It must be exactly the server's VAWE version; the game leaves any other version out without a message, so VAWE tells builders once in chat which version to get (`CuiHint`).
4. Start the game and type `/vawe help`.

## Commands

Two sets of commands, one engine and one undo: the [`//` commands](#-commands) you know from WorldEdit, and `/vawe <subcommand>` for files, batches and control. Both need the privilege in `RequiredPrivilege` (default `worldedit`). "The area" is your selection, marked with `//wand`, `//pos1` and `//pos2`, or with the built-in editor (type `.we` in chat or press the WorldEdit key, pick the Select tool, then left and right click two corners with the magic wand). The old `/we mark` style commands only exist on worlds with `/worldconfigcreate bool legacywecommands true`, or two corners `x y z x y z` typed at the end.

### Building

| Command | What it does |
|---|---|
| `/vawe paste <file> [rotation] [-nolava\|-nowater\|-noliquids]` | Paste a schematic from the `WorldEdit` folder at your WorldEdit start mark (or where you stand). Rotation 0, 90, 180 or 270. |
| `/vawe export <file> [x1 y1 z1 x2 y2 z2]` | Save your WorldEdit selection (or the box between two corners) to the WorldEdit folder, with support beams, decor, contents, armor stands and the VS Siding panels that share a block. If the area is not loaded yet, in the main world or a realm, it is loaded first; nothing is saved when part of it does not come. |
| `/vawe pasteat <file> <x> <y> <z> [rotation] [mirror:x\|z] [-a] [m:<mask>] [-nolava\|-nowater\|-noliquids]` | Paste with the schematic's lowest corner at x y z. `mirror:x` or `mirror:z` mirrors the build first (then it is turned). `-a` leaves the world alone where the file has air. `-nolava`, `-nowater` (water and other non-lava liquids) or `-noliquids` leave the file's liquids out; `-liquids` keeps them all. `-flowlater` holds the liquids back and places them flowing once all building and lighting is done; `-flowmanual` holds them until `/vawe flow`; `-flownow` (default) places them still, right after the building. The paste and preview messages count the water and lava in the file. |
| `/vawe batch <listfile> [x y z] [-nolava\|-nowater\|-noliquids]` | Paste several schematics from a list file. Each line: `<file> <dx> <dy> <dz> [rotation] [liquid option]`; a liquid option after the list file goes for every piece. |
| `/vawe flow [cancel]` | Place the liquids held back by `-flowlater`, `-flowmanual` or the `LiquidFlow` setting and let them flow (after the building and lighting now queued). `cancel` drops them. `/vawe status` shows how many wait. |
| `/vawe run <script> [x y z]` | Run a `.txt` of VAWE commands (one per line, `#` for comments). In the file, `~x ~y ~z` is relative to where you stand, or to the x y z you give. Everything is queued in order. A liquid option (`-nolava`, `-nowater`, `-noliquids`) after the script name goes for every paste, pasteat and batch line that has none; so does a flow option (`-flowlater`, `-flowmanual`, `-flownow`). |
| `/vawe fill <blocks> [area] [m:<mask>]` | Fill the area. `<blocks>` is a block code or a mix like `70%rock-granite,30%cobblestone-granite`. |
| `/vawe clear [area]` | Turn the area into air. |
| `/vawe replace <mask> <blocks> [area]` | Change only blocks that match the mask. |
| `/vawe walls <blocks> [area] [m:<mask>]` | The four walls around the area. |
| `/vawe outline <blocks> [area] [m:<mask>]` | All six sides of the area: a hollow box. Alias `faces`. |
| `/vawe sphere <blocks> <radius> [x y z] [top\|bottom] [m:<mask>]` | Solid sphere, centred on you or on x y z. `top`/`bottom` makes a half (a dome or a bowl). |
| `/vawe hsphere <blocks> <radius> [thickness] [x y z] [top\|bottom] [m:<mask>]` | Hollow sphere. The shell is watertight. |
| `/vawe cyl <blocks> <radius> <height> [x y z] [m:<mask>]` | Solid cylinder going up from x y z. |
| `/vawe hcyl <blocks> <radius> <height> [thickness] [x y z] [m:<mask>]` | Hollow cylinder, open at both ends. |
| `/vawe pyramid <blocks> <size> [x y z] [m:<mask>]` | Solid pyramid. |
| `/vawe hpyramid <blocks> <size> [thickness] [x y z] [m:<mask>]` | Hollow pyramid. |

### Looking

| Command | What it does |
|---|---|
| `/vawe count <mask> [area]` | Count blocks that match the mask. |
| `/vawe distr [area] [m:<mask>]` | List the blocks in the area, most common first, and give each one a short number to type. |
| `/vawe list [filter]` | List schematic files in the `WorldEdit` folder (anyone with `GhostPrivilege` may, to pick a ghost). |

### Control

| Command | What it does |
|---|---|
| `/vawe status` | Progress of the running job and the queue. |
| `/vawe pause`, `/vawe resume` | Pause and resume. |
| `/vawe next <id>` | Move a queued job to the front: it runs as soon as the job (or batch piece) running now is done. Handy for a small job stuck behind a big batch. |
| `/vawe cancel [all]` | Stop the running job (and with `all`, the whole queue). What is done stays, and can be undone. |
| `/vawe cancel <id>` | Stop job `<id>` if it is running, or take it out of the queue. `#12` works too. |
| `/vawe cancel batch` | Stop the running batch, drop the rest of it, and take back what it built. Inside a script it stops just that batch; the script's other jobs carry on. With no batch running it stops the script. |
| `/vawe undo [#job]` | Put back what the last finished (or cancelled) job on the server changed, whoever started it (`//undo` takes back only your own). A whole batch or script is undone in one go (a script with batches in it too). `#job` names an older step. An undo still running when the server stops carries on after the restart. |
| `/vawe speed gentle\|slow\|normal\|fast\|turbo\|<ms>` | How much of each tick VAWE may use (2, 3, 8, 20 or 60 ms). `gentle` also lights every block as it goes in and caps changes at 20,000 blocks/s (busy servers); the other presets put big jobs in unlit and light them after. A number changes only the ms. While players are online VAWE uses at most `MaxMsPerTickWithPlayers` (20 ms), so `turbo` only goes beyond `fast` on an empty server. |
| `/vawe reload` | Read `ModConfig/vawe.json` again; the settings apply right away, no restart. |
| `/vawe gmask <mask>\|off` | A mask for all your edits (fills, shapes, pastes) until you turn it off. |
| `/vawe relight [area]` | Recalculate light in an area. |
| `/vawe relight pending` | Start the lighting for everything built so far, now. |
| `/vawe preview [on\|off]` | Your next paste, fill or shape shows its box (green) and waits. `/vawe confirm` builds it, `/vawe cancel` drops it. It never holds anything up: other jobs, undo and lighting carry on. You have one preview at a time; a new one takes its place. A batch shows the box of all its pieces and waits as one. Scripts are not held. |
| `/vawe confirm` | Build the job shown by the preview. |
| `/vawe size [area]` | Width, height, length and block count of your selection. |
| `/vawe help [command]` | Short help in game; with a command, its syntax, what it does and an example (e.g. `/vawe help pasteat`). |

Jobs queue up, so you can type several in a row (or use `run`) and walk away. The whole server shares one queue: pause, cancel, speed and `/vawe undo` work on everybody's jobs. `//cancel` and `//undo` are only for your own.

Coordinates:
- `~n` is relative to you
- a plain number is the on-screen coordinate (like `/tp`)
- `=n` is absolute (small `=x`/`=z` values are read as on-screen)
- `==n` is always raw absolute
- in another world (a Manifold or DonJon's Realms realm) use the same on-screen numbers you see there; y is that world's own height (0 at its floor). VAWE works out the realm itself from where you stand.
- a plain x or z bigger than the world reaches (more than half the map width from spawn, e.g. `511100` on a 1,024,000 map) is refused: it is almost always an absolute coordinate typed without `=`.


### // commands

**If you know WorldEdit, you already know this.** Same names, same order of arguments, same flags. They use the same engine, queue and undo as `/vawe`, so nothing you do with them stalls the server. `//help` lists them, `//help <command>` explains one.

| Command | What it does |
|---|---|
| `//wand` | Get the wand: left click marks the first corner, right click the second. |
| `//pos1 [x,y,z]`, `//pos2 [x,y,z]` | Mark a corner where you stand (or at x,y,z). |
| `//hpos1`, `//hpos2` | Mark the block you look at. |
| `//sel [cuboid\|extend\|cyl\|sphere\|ellipsoid\|poly]` | Pick the selection's shape. For `cyl` and `sphere`, left click the middle and right click for the size; the outline shows the real cylinder or sphere. Alone it clears the selection. |
| `//chunk` | Select the chunk you stand in, floor to sky. |
| `//expand <amount> [reverse] [direction]`, `//expand vert` | Make the selection bigger the way you look, or `vert` from floor to sky. A cylinder grows wider or taller. |
| `//contract <amount> [reverse] [direction]` | Make it smaller. As in WorldEdit, the side away from the direction moves in. |
| `//shift <amount> [direction]` | Move the selection, not the blocks. |
| `//outset [-hv] <amount>`, `//inset [-hv] <amount>` | Bigger or smaller on every side. `-h` sideways only, `-v` up and down only. |
| `//size` | Size of the selection. |
| `//count <mask>` | Count blocks. |
| `//distr [page]` | List what the selection is made of, most common first. Each block gets a short number: 001, 002, ... |
| `//blocklist [words\|number]` | Save the numbers of all blocks to a file, or find one block's number. |
| `//copy [-e] [-m <mask>]` | Copy the selection, seen from where you stand. `-e` takes creatures and armor stands too. |
| `//cut [-e] [-m <mask>] [pattern]` | Copy, then clear (or leave the pattern behind). |
| `//paste [-aeons] [-m <mask>]` | Paste the same way round you as it was copied. Everything in the target box is replaced, air included. `-a` leaves out air, `-o` puts it back where it came from, `-s` selects it, `-n` only selects, `-e` with creatures. |
| `//rotate <degrees>` | Turn the clipboard 90, 180 or 270 clockwise. |
| `//flip [direction]` | Mirror the clipboard the way you look. `//flip up`, or `//flip` while you look straight up or down, turns it upside down. It then says how many blocks have no upside down piece and stay the right way up, such as roof slopes, beds, and the windows and pillars of mods. |
| `//clearclipboard` | Empty the clipboard. |
| `//schem save [-f] <name>`, `//schem load <name>`, `//schem list [filter]` | Clipboard to a file in the `WorldEdit` folder and back. Loads Minecraft files too. `-f` writes over an existing file. |
| `//set <pattern>` | Fill the selection. |
| `//replace [mask] <pattern> [share%]` | Swap blocks. Without a mask: everything that is not air. `//replace 003 036` works with block numbers, `//replace 003 036 20%` swaps a random fifth of them, and `003:2` means one variant. |
| `//restone [old stone] [new stone]` | One stone becomes another in every shape at once: blocks, stairs, slabs, and pieces that keep their stone inside, such as pillars, windows, roofs and chiseled blocks. `//restone blue red` changes all blue stone and keeps each finish, `//restone cracked blue red` only the cracked. With one stone, the old one is what you look at; with none, the new one is in your hand. |
| `//walls <pattern>` | The sides of the selection. Follows a cylinder's round wall. |
| `//outline <pattern>` | All sides, top and bottom too. Alias `//faces`. |
| `//overlay <pattern>` | One layer on top of the ground. |
| `//hollow [thickness] [pattern]` | Empty out what is solid, leaving a shell. |
| `//center <pattern>` | Mark the middle of the selection. Alias `//middle`. |
| `//move [-aes] [-m <mask>] [amount] [direction] [pattern]` | Move what is selected. `-s` moves the selection along. |
| `//stack [-aers] [-m <mask>] [count] [direction]` | Repeat the selection the way you look. |
| `//cyl [-h] <pattern> <radius> [height]`, `//hcyl <pattern> <radius> [height]` | Cylinder where you stand. `5,8` as the radius makes it oval. |
| `//sphere [-hr] <pattern> <radius>`, `//hsphere [-r] <pattern> <radius>` | Sphere around you. `-r` stands it on your feet. |
| `//pyramid [-h] <pattern> <size>`, `//hpyramid <pattern> <size>` | Pyramid. |
| `//line [-h] <pattern> [thickness]` | Straight line between the two corners. |
| `//curve [-h] <pattern> [thickness]` | Smooth curve through all points marked with `//sel poly`. |
| `//smooth [times] [mask]` | Smooth the ground in the selection. |
| `//naturalize` | Grass on top, three layers of soil, rock below. |
| `//drain <radius>` | Take away the water or lava you stand at. |
| `//fixwater <radius>`, `//fixlava <radius>` | Level out the water or lava you stand at. |
| `//fill <pattern> <radius> [depth]`, `//fillr <pattern> <radius> [depth]` | Fill the hole you stand in: straight down, or everywhere it reaches. |
| `//snow [-s] [radius] [height]`, `//thaw [radius] [height]` | Snow and ice around you, or melt them. `-s` piles snow up. |
| `//regen [-o]` | Bring the selection back to how the world made it (main world only). Mined ore and felled trees stay gone, so it is no free ore farm. `-o` brings those back too, as near as the generator gets. |
| `//tie [-q] [seconds]` | Tie the marked blocks to the lever, switch or other clickable block you look at: pull it and they vanish, pull it again and they are back. With seconds they come back by themselves. `-q` does it without sound or sparkle. |
| `//untie` | Take the tie off the lever you look at. The blocks come back first. |
| `//ties [show\|hide <number>]` | List your ties and where they are, or work one from here. |
| `//butcher [-t] [radius\|sel] [animals\|all\|kind]` | The monsters within 50 blocks of you, or as many as you say, are gone; `sel` takes the marked area and everything above it. Other creatures stay unless you name them: `animals`, `all`, or a kind such as `wolf` or `drifter`. What is tame, bred, named or owned stays even then; `-t` takes it too. Players never. `//killall` and `/butcher` do the same. |
| `//butcher <radius\|sel> <time\|forever>` | The same, and monsters are kept out of that place: `30m`, `2h`, `1d`, `1h30m` or `forever`, in real time. They don't appear there and can't stay when they walk in. |
| `//butcher list`, `//butcher off [number\|all]` | The places kept clear, and the end of one: the one you stand in, the one with that number, or all of yours. |
| `//undo [times]`, `//redo [times]` | Take back your last edits, or do them again. It keeps 25 small edits for each player and the 15 newest big ones (20,000 blocks and up) on the server; `UndoJobsKept` in `ModConfig/vawe.json` raises that. |
| `//cancel` | Stop your running and waiting edits. |
| `//limit [blocks]` | Refuse any edit of yours bigger than this. `-1` takes it off. |
| `//mask [mask]` | Every edit of yours only touches matching blocks. Alone it turns off. |
| `//brush sphere [-h] <pattern> [radius]` | Turn the item in your hand into a brush: right click where you look, up to 200 blocks away. |
| `//brush cylinder [-h] <pattern> [radius] [height]` | Same, with a cylinder. |
| `//brush smooth [radius] [times] [mask]` | Smooths the ground. |
| `//brush raise [radius]`, `//brush lower [radius]` | Lifts or sinks the ground by one block. |
| `//brush size <radius>`, `//brush mask [mask]`, `//brush material <pattern>`, `//brush none` | Change the brush in your hand, or take it off. |
| `//mcmode` | My Creative Mode, on or off. WASD keeps your height, Space and Shift go up and down, both together hang still and crouch, Tab flies twice as fast, Shift down to the ground to walk, double tap Space to fly. You reach 6 blocks. Only for you, and only with VAWE in your own Mods folder. |
| `//light [blocks\|area\|off]` | Let there be //light. A strong light around you that comes along, in creative and spectator. It reaches 100 blocks unless you give a number. `//light area` puts full daylight on the marked area and everything that stands on it, and stays there. Only you see it, no block changes, and only with VAWE in your own Mods folder. |

Directions: `north`, `east`, `south`, `west`, `up`, `down` (or the first letter), `me` (the way you look, the default), `back`, `left`, `right`.

Block names are short here: `stone`, `dirt`, `grass`, `water`, `planks`, Minecraft names like `oak_planks`, a block number, or any Vintage Story code. `hand` is the block you hold. `50%stone,50%cobble` mixes.

A lone marker block in a top corner of the selection that touches nothing is not copied.

**The built-in WorldEdit stays.** When somebody uses a `/we` command or tool that VAWE has its own command for, VAWE asks once: "We recommend this command instead. Would you like to continue?" Yes runs it, No doesn't. `AskBeforeBuiltIn` turns the question off.

### Small fixes

VAWE isn't only for castles. Both of these take a few seconds and `//undo` takes them back.

**A wall is too low**
1. Mark its top row with the wand: left click one end, right click the other.
2. `//stack 10 up` adds ten more rows. `//stack 1 up` adds one.

**A building is too narrow**
1. Mark half of it with the wand, from the middle to the outer wall, floor and roof included.
2. `//copy`
3. Walk three steps away from the middle, straight to the side.
4. `//paste`: the building is three blocks wider. The three rows beside the middle are now there twice, so cut where the building looks the same for a few blocks.

One step makes it one wider, six steps six. Pasting replaces everything in its box, air included, so look first at what stands next to the building.

### Upside down

`//copy`, `//flip up`, fly up, `//paste`. The build turns over around your feet, so it hangs below you; the chat says how many blocks to fly up. Turning a build upside down works for walls, stairs, slabs and doors. Furniture, roof slopes and many modded pieces have no upside-down version yet, so we don't recommend it for finished buildings for now. Those pieces stay upright: roof slopes, beds, chests, signs, and the windows and pillars of mods. `//flip up` tells you how many there are before you paste. A torch that stood on the floor drops off. `//flip up` again turns the clipboard back.

### Before you paste a big build

- **Fire and lava:** live fire, or lava beside wood, can burn a pasted build down. Lava lights things up to 3 blocks to the side and 3 above it. Mark the build and type `//count fire` and `//count lava`. `//replace fire air` puts the fires out, and `/vawe paste <file> -nolava` leaves the lava out.
- **Farms and barrels:** they keep working after the paste, and thousands of them can slow a server. `//count barrel` and `//count farmland` tell you how many there are.

### Vanishing blocks

Mark the blocks with the wand, then sneak and right click a lever with it. That is all. For anything that isn't a lever, switch, button or floor plate, look at it and type `//tie`.

- Everything comes back as it was: chest contents, water, decor, support beams and siding panels. While blocks are gone they are stored in the chunk they belong to, so a restart or a crash neither loses nor doubles them.
- The lever can be any block of the game or another mod that answers a right click. The plain game has the elevator lever and the Jonas machine lever; a chest works too. DonJon's Workshop signals work as well. A lever swaps gone and back. A Workshop floor plate, relay or weather eye holds them gone while it is on.
- Tie a second lever to the same marked blocks and both work them.
- The blocks wait to come back while a player or creature stands in the gap, or while somebody has built something there.
- Break the last lever and the blocks come back and the tie ends. A lever never vanishes itself.
- Whatever stood on the blocks falls when they vanish, creatures too.
- `//undo` does not take back a tie, `//untie` does.
- Players without the `worldedit` privilege need `TiePrivilege`, or another mod that lets them in. They only tie blocks and levers on their own claimed land, within the limits in the settings.

### Build by hand

Nothing here places a block. Who may use these is `GhostPrivilege` (default `chat`: everyone).

| Command | What it does |
|---|---|
| `/vawe ghost <file> [x y z] [rotation] [mirror:x\|z]` | Lay the build out as a ghost to build by hand. Its low north-west corner goes at x y z, or your WorldEdit start mark, or where you stand. One ghost per player; a new one replaces the old. |
| `/vawe ghost progress` | Placed, missing, wrong and turned blocks, the layer you are on and the next block. |
| `/vawe ghost layer <n>\|all\|auto` | Show one layer (1 = bottom), all of them, or auto: the lowest layer with work left (the default). |
| `/vawe ghost next` | One layer up (`prev` for one down). |
| `/vawe ghost off` | Remove your ghost. |
| `/vawe ghost list` | Every ghost on the server, whose it is and how far along. |
| `/vawe materials <file>` | The blocks a build needs, most first. |
| `/vawe materials ghost` | What your ghost still needs, what is in your hotbar and backpack, and how many more to get. |

Without VAWE CUI you see the layer's missing spots as blue boxes, wrong blocks red, turned ones orange and the next block yellow (nearest `GhostHighlightMax`). A block counts as placed when it is exactly the block in the file; the same block another way round (or joined to its neighbours differently, like fences and panes) counts as placed and shows orange. Liquids in the file are left out.

### Block numbers

Type a number instead of a long block name.

1. Mark an area and type `//distr`. It lists the blocks in there, most common first, and gives each a short number: 001, 002, 003 and on.
2. Use the numbers wherever a block name goes: `//replace 003 036`, `//set 70%001,30%002`, `//mask !004`, `/vawe fill 012`. The zeros in front don't matter. `000` is air.

- `//replace 003 036 20%` swaps a random 20% of the 003 blocks and leaves the rest. Each time picks other spots.
- In Creative you see a block's number on its tooltip and when you look at it. That needs VAWE in your own `Mods` folder, and can be turned off in the settings (Ctrl+Shift+O).
- Every block in the game has a number, scanned or not: from 10000 up, as many as there are blocks. A block that a list has shown has a short number too, and both work.
- `//blocklist` saves all of them (number, short number, variant, name, code) to `block-numbers-<world>.csv` in the `WorldEdit` folder: yours if you have the VAWE menus, else the server's. `//blocklist oak planks` finds blocks by words in their code, `//blocklist 036` says what 036 is.
- In one world a number always means the same block, also after a restart or when mods come and go. Another world has its own numbers.

**Stone, metal and wood kept inside a block.** Some blocks look alike in their code and keep what they are made of inside: lanterns, crates and chests in the game, pillars and fireplaces in other mods. Each of those gets its own number too, so `//distr` lists the granite pillar and the marble one apart and `//replace 003 004` swaps one stone for the other. The size and facing of the block stay, and its contents as far as they fit (a golden chest has fewer slots).

- Without a number, write it in square brackets behind the code: `//replace lantern-up[material=copper] lantern-up[material=silver]`. For `material` the word can be left out: `[copper]`.
- `[material=*granite]` on its own finds everything of that material, whatever the block. Works in every mask, `*` included. `//blocklist granite pillar` finds their numbers by words.
- `hand[material=rockpolished-basalt]` places the block you hold in that stone. `hand` alone uses the stone of the one in your hand.
- `003` finds only its own stone. The plain code (`lantern-up`) finds all of them.
- It works for any mod that saves one of these words with the block: `type`, `material`, `stone`, `wood`, `mat`, `of`, `colour`, `color`. If a mod uses another word, add it to `LookAttributes` in the settings.

**Variants.** One block has one number, whichever way it faces. The ways are its variants, after a colon: `003:1`, `003:2` and on (`003-2` works too).

- `003` finds the block in all its variants, `003:2` only that one: `//replace 003:2 036`.
- `//replace 003 036` keeps each piece the way it was: stairs keep their facing and half, logs their direction, as far as the new block has the same. `036:4` places exactly that variant.
- `//set 036` places variant 1, the one you get from the Creative menu.
- Variants are: which way a block faces, sits or joins (stairs, slabs, logs, fences), open or closed, lit or not, snow on top, and how high, how many or how grown. Another stone, wood, color, shape or wear is another block with its own number. So is soil with and without grass.
- `//blocklist 003` lists the variants of 003.

### Block mixes (patterns)

`rock-granite` places only granite. `70%rock-granite,30%cobblestone-granite` places a random 70/30 mix. Entries without a percentage share what is left: `rock-granite,rock-andesite,rock-basalt` is a third each. `air` works in a mix too, e.g. `5%paperlantern-on,95%air`.

### Masks

A mask picks which existing blocks an edit may touch. Use it with `replace`, `count`, `m:<mask>` on shapes, fills and pastes, or for everything with `/vawe gmask`.

| Mask | Matches |
|---|---|
| `rock-*` | any block whose code matches (`*` wildcards; several with commas = any of them) |
| `!air`, `!rock-*` | anything except these |
| `air` / `solid` / `existing` / `any` | empty space (no block and no liquid) / any block / any block or liquid / everything |
| `liquid` | water, lava and other liquids |
| `[material=copper]`, `lantern-*[material=copper]` | blocks that keep this material inside them, see [Block numbers](#block-numbers) |
| `%30` | a random 30% of the spots, the same ones every time (`%30:7` = another 30%, 7 can be any number) |
| `surface` | a block with air right above it |
| `exposed` | a block touching air on any side |
| `>soil-*` | blocks sitting on soil (the block below matches) |
| `<air` | blocks right under air (the block above matches) |
| `rock-*&surface` | both must match |

Examples: `/vawe fill glass-plain m:air` only fills the gaps. `/vawe replace surface&soil-* 80%soil-medium-normal,20%gravel-granite` changes only the top layer of soil.

### Batch list format

One piece per line: file, offset x y z, optional rotation.

```
citadel_a    0   0   0
citadel_b   64   0   0
citadel_c    0   0  64   90
```

## Try it: a castle from a script

![A castle built by one script](docs/castle.jpg)

[examples/sky-castle.txt](examples/sky-castle.txt) builds a castle on a floating island, 183,679 blocks, with nothing but `/vawe` commands. Put it in the `WorldEdit` folder, stand high above open ground (at least 45 blocks up, with 60 free above you) and type `/vawe run sky-castle.txt`. It took 28 seconds on our test server at `normal`. One `//undo` takes it all back.

## Files and folders

All in the game's data folder.

| Path | Use |
|---|---|
| `WorldEdit/` | Builds (`.json`, `.schem`, `.schematic`, `.litematic`, `.nbt`), batch lists and `run` scripts (`.txt`) |
| `ModConfig/vawe.json` | Settings |
| `WorldEdit/uploads/<player>/` | Minecraft builds players sent from their own PC |
| `ModConfig/vawe-minecraft.json` | Your own lines for what a Minecraft block becomes |
| `VaweUndo/<world>/` | Undo snapshots, pruned to `UndoJobsKept` and `UndoDiskMB` |
| `VaweQueue/<world>.json` | Unfinished jobs and waiting lighting (deleted when empty) |
| `VaweQueue/<world>-liquids.bin` | Sand, gravel and liquids still waiting to go in last (deleted when empty) |
| `VaweImport/<name>-report.txt` | What each Minecraft block became, and what to look out for |
| `VaweImport/built-in-list.json` | The built-in block list, to look things up |

## Settings (`ModConfig/vawe.json`)

| Setting | Default | Meaning |
|---|---|---|
| `RequiredPrivilege` | `worldedit` | Privilege needed for /vawe |
| `MillisecondsPerTick` | 8 | Time budget per tick (also set by `/vawe speed`) |
| `AdaptToServerLoad` | true | Slow down automatically when ticks run late |
| `NoFreeze` | true | A safety margin while players are online: the five settings below. With nobody online the speed applies as set |
| `MaxMsPerTickWithPlayers` | 20 | Most of each tick VAWE may use while players are online, whatever the speed says |
| `LagTickMs` | 80 | A gap between ticks longer than this counts as lag, and VAWE slows down |
| `HitchMs` | 400 | A gap longer than this is a hitch, and VAWE rests |
| `PauseAfterHitchSeconds` | 2 | How long it rests |
| `SecondsBetweenBackgroundLightingWithPlayers` | 1 | Rest between lighting tiles in the background while players are online |
| `BuildOrder` | `printer` | `printer` = thin layers bottom up (big builds in tiles). `columns` = one chunk column at a time |
| `LayerHeight` | 4 | Blocks per layer piece (1-32) |
| `MaxPiecesPerTick` | 8 | At most this many pieces per tick |
| `TickIntervalMs` | 50 | How often the work loop runs |
| `MaxBlocksPerSecond` | 200000 | Cap on blocks actually changed per second (0 = none) |
| `LightWhileBuilding` | false | Light every block as it goes in, even in big jobs (slower; `gentle` turns it on) |
| `LightWhileBuildingBelow` | 20000 | Jobs smaller than this are lit as they go in anyway |
| `MaxGameLightBacklog` | 500000 | No-freeze: building waits only while the game has more light updates than this queued |
| `LoadAheadColumns` | 48 | Chunk columns to load ahead of the build |
| `PrinterTileColumns` | 6 | Tile size (in chunk columns) for printing big builds |
| `ProgressMessageSeconds` | 5 | How often progress is shown in chat |
| `UndoEnabled` | true | Save undo data |
| `UndoJobsKept` | 15 | How many big edits (20,000 blocks and up) can be undone; a whole batch or script is one step. Want more? Raise this. Undo data is on disk, not in memory |
| `UndoDiskMB` | 2048 | The most disk space the undo data of big edits takes, in MB. Over that, the oldest steps go; the newest three always stay. 0 = no limit |
| `SmallUndoJobsKept` | 25 | Small edits (under `LightWhileBuildingBelow` blocks) have their own longer undo list: this many for each player |
| `RedoEnabled` | true | Keep what an undo takes back, for `//redo` |
| `SlashCommands` | true | The `//` commands. Takes a restart |
| `KeepUpright` | windows, pillars, roofs and battlements of DonJon's Masonry | Blocks with no upside down piece, by code (`*` for any text). When a build is turned upside down, such pieces standing on each other, a window or a pillar, stay whole and the right way up. A block of a mod can also say so itself: `"attributes": { "vaweUpright": true }` |
| `TieMaxBlocks` | 20000 | Most blocks one lever may make vanish (`//tie`) |
| `TiePrivilege` | `vawetie` | Players with this privilege may tie blocks to a lever without `worldedit`, on their own claimed land only |
| `TieLimitBlocks` | 64 | Most blocks in one tie for such players |
| `TieLimitCount` | 5 | Most ties for each such player |
| `TieLimitDistance` | 32 | How far the lever may be from the blocks for such players |
| `MaxClipboardBlocks` | 20000000 | Most blocks `//copy` and `//cut` hold in memory (about 30 bytes each) |
| `MaxBrushRadius` | 12 | Largest brush radius for players |
| `MaxBrushRadiusAdmin` | 32 | Largest brush radius for players with `LimitsBypassPrivilege` |
| `AskBeforeBuiltIn` | true | Ask yes or no when somebody uses a built-in WorldEdit command that VAWE has its own for |
| `AskAgainMinutes` | 10 | After a yes, the same command is not asked about again for this long |
| `SaveIntervalSeconds` | 300 | Save the world this often during long jobs (0 = off) |
| `SaveWhenDone` | true | Save the world when the queue is empty |
| `Relight` | true | Let the game update light as blocks change |
| `RelightAfterPaste` | true | Full lighting pass after all building is done |
| `LiquidsLast` | true | Hold back water, lava and other liquids and place them after all queued building, before the lighting |
| `GravityBlocksLast` | true | Hold back sand, gravel and other falling blocks and place them after all queued building, before the liquids |
| `GravityBlocksStayPut` | true | Falling blocks VAWE places stay put even with nothing under them (they can still fall if a player disturbs them later) |
| `LightingInBackground` | true | Do the lighting stage on VAWE's own background thread, so the server doesn't stall. Off: light on the main thread (laggy) |
| `SecondsBetweenBackgroundLighting` | 0.25 | Rest between lighting tiles in the background with nobody online |
| `SecondsBetweenRelights` | 1 | Rest between lighting tiles when lighting runs on the main thread |
| `MaxSecondsWaitingForGameLighting` | 120 | Before each tile, wait up to this long for the game's own light updates to finish |
| `ResumeAfterRestart` | true | Carry on unfinished jobs after a restart |
| `MissingBlockReplacements` | a few | Swaps for block codes your game does not have (`*` at the end carries the rest over) |
| `MaxSpeedMs` | 60 | Top speed (ms per tick) players without `controlserver` may set with `/vawe speed`. 0 = no cap |
| `MaxJobBlocks` | 2000000 | Most blocks per job for players without `LimitsBypassPrivilege` (a whole batch counts as one job). Shapes count the blocks they really cover. 0 = no limit |
| `MaxQueuedJobsPerPlayer` | 5 | Most jobs one such player may have waiting or running (a batch or script counts as one). 0 = no limit |
| `LimitsBypassPrivilege` | `controlserver` | Players with this privilege, and the console, have neither limit |
| `MaxImportSize` | 1024 | Largest Minecraft build imported, in blocks along each side |
| `UploadPrivilege` | `controlserver` | Who may send a Minecraft build from their own PC (they need `RequiredPrivilege` too). The default is admins only; `worldedit` = every builder, empty = nobody |
| `MaxUploadMB` | 20 | Largest file a player may send, in MB |
| `MaxUploadsPerPlayer` | 20 | Sent files kept for each player who is not an admin; a new one takes the place of the oldest. 0 = no limit |
| `PreviewEnabled` | true | Allow `/vawe preview` |
| `HighlightRunningJob` | true | Light up a running job's box (blue) and the piece being printed (yellow) for the player who started it. No client mod needed. Players with VAWE CUI get its own boxes instead |
| `DebugLog` | false | Extra log lines for bug reports |
| `PasteEntities` | true | Place the armor stands, creatures and boats saved in the file when its paste finishes; undo removes them |
| `PasteLiquids` | "all" | Liquids in pasted files: `all`, `nolava`, `nowater` or `none`. A paste's `-liquids`, `-nolava`, `-nowater` or `-noliquids` overrides it. |
| `ReadAheadPastes` | 2 | How many queued pastes have their file read into memory ahead of time. A long batch or script reads the rest as it goes, so it does not hold every file at once. |
| `ReadAheadMaxMB` | 40 | Reading ahead stops once the files in memory add up to this. The next paste is always read |
| `LookAttributes` | "type,material,stone,wood,mat,of,colour,color" | The words a block may use inside to say what it is made of or which kind it is. Each value gets its own number, and `block[word=value]` finds or places it. Capitals count here |
| `MaxPendingUndoWrites` | 48 | Undo pieces waiting for the disk before a job pauses to let it catch up |
| `LiquidFlow` | "now" | When pasted liquids go in: `now` (still, with sand and gravel, before the lighting), `afterlighting` (held, then placed flowing once everything is built and lit) or `manual` (held until `/vawe flow`). Kept across restarts; undo drops them. |
| `FlowUndoMargin` | 8 | After `/vawe flow`, undoing the paste also clears that liquid where it ran out of the build: this many blocks around it, down to the ground. Outside the build it removes any liquid of those kinds, inside only flowing liquid. 0 = off. |
| `KeepBeamSupportMap` | true | Keep the game's support beam map right after VAWE pastes and undos, and on every chunk load (that also fixes beams that came in with vanilla `/we paste` or worldgen structures) |
| `EnableTheRealWand` | true | A small easter egg for builders with the `worldedit` privilege (server-side, nothing for players to install): the WorldEdit magic wand gets a new look and `/therealwand` hands one out. Set false to keep the game's own wand. |
| `WandStyle` | "axe" | The wand's look: `axe` (the wooden builder's axe), `staff` (a gnarled wizard staff with a glowing blue gem and sparks) or `vanilla`. Made from game files, so players need nothing installed; with VAWE CUI a player gets a sharper staff and can pick their own look. Takes a restart. |
| `CuiEnabled` | true | Talk to VAWE CUI (the on-screen menus). Only players whose game has VAWE installed get anything |
| `CuiHint` | true | Tell a builder once per VAWE version how to get the on-screen menus when their game does not have this exact version installed |
| `CuiUpdateMs` | 500 | How often VAWE CUI players get an update (only when something changed) |
| `CuiQueueShown` | 12 | Queued jobs listed in the VAWE CUI panel |
| `CuiGhostMaxBlocks` | 30000 | Old VAWE CUI (before 1.3) only: most surface blocks sent for the ghost of a held paste. CUI 1.3+ gets the whole surface |
| `CuiGhostPartBlocks` | 40000 | VAWE CUI 1.3+: ghost blocks per packet. A ghost's whole surface goes in parts, nearest the player first |
| `CuiGhostLooksKB` | 4096 | Most data sent for the real look of chiseled and other shaped blocks in one ghost (KB). Blocks past it show their plain look |
| `CuiGhostPartsPerUpdate` | 1 | VAWE CUI 1.3+: ghost packets per player per update |
| `GhostPrivilege` | "chat" | Who may use `/vawe ghost`, `/vawe materials`, `/vawe list` and `/vawe help` (they place nothing). `chat` = everyone |
| `GhostMaxBlocks` | 4000000 | Largest build a ghost may hold. About 13 bytes a block on the server while its owner is online |
| `GhostTickMs` | 250 | How often ghosts are compared with the world |
| `GhostChecksPerTick` | 20000 | Blocks compared per ghost each time: the layer being built, and again for a slow pass over the whole build |
| `GhostHighlightMax` | 4000 | Players without VAWE CUI: most missing and wrong spots highlighted, nearest first |
| `MaterialsShown` | 15 | Kinds of block `/vawe materials` lists |

`PrefetchColumns` is an old setting that no longer does anything.

## Lighting

Lighting is the last stage of every build, and it matters: without it a build has dark patches and wrong sunlight. It is also the slowest part, so VAWE shows it as its own stage. Chat and the console announce it, progress lines count it, and VAWE CUI gives it an amber bar.

- **When:** once all queued building, sand, gravel and liquids are done, and after an undo. New building goes first and pushes lighting back.
- **How:** VAWE groups the changed chunk columns into 3x3 tiles and relights one tile at a time on a background thread of its own. While a tile is lit, the game's own lighting thread is paused and VAWE writes no blocks, so the two never write light at once. That clash crashed the server in 1.7.1.
- **What it works out:** daylight and lamps, from the blocks alone, by the game's own rules. Closed halls are dark, lamps and torches glow in their own colours, and so does the land next to the build. Daylight reaches about 22 blocks in under a wide roof.
- **Builds from an older version:** before 1.23.5, lanterns and torches in a big paste gave no light, and patches of daylight stayed inside closed halls. Mark the build and type `/vawe relight` to put it right.
- **Do:** let it finish before giving more VAWE commands. Commands given during lighting answer with a note saying so.
- **Ceiling:** a paste that reaches above the world height says so before it starts ("clips the ceiling by N block layers"). In VAWE CUI its preview box turns red. Paste lower to keep the top.

## Known limits

- **Lighting** takes longer than the building: about 30 seconds for the 2 million blocks above. If the background thread can't start, VAWE says so in the log and lights on the main thread instead, with short hitches.
- **`/vawe export`** saves in one go: 2 million blocks stop the server for about 2 seconds. `//copy` and `//schem save` do the same job without the stop.
- **Fresh land** is limited by the game generating chunks, not by VAWE. Big clears of empty sky are limited by the game loading chunk columns.
- **Lava fires:** lava sets things alight through the game's own ticks over time, not when it is placed, so VAWE cannot stop that. Placing it last keeps it off scaffolding while the build goes in. See [Before you paste a big build](#before-you-paste-a-big-build).
- **Sizes:** Minecraft builds over `MaxImportSize` (1024) blocks in any direction are refused; shapes can be at most 4 times the world height.
- **Player limits:** players (not admins) get `MaxJobBlocks` per job and `MaxQueuedJobsPerPlayer` jobs at a time; `/vawe help` shows the numbers. A too-big paste is refused once its file is read, with its size and the limit.
- **Minecraft worlds:** VAWE imports builds (`.schem`, `.schematic`, `.litematic`, `.nbt`), never whole worlds (`.mca` region files, `level.dat`). Save the part you want in Minecraft with WorldEdit or Litematica first.
- **After a restart:** `//copy`, `//cut`, `//move`, `//stack`, terrain tools and clipboards do not carry on (a half-done one can still be undone); a resumed job can only undo the part done after the restart; `count` and `distr` jobs, and the clearing of liquid that spread from an undone paste, aren't resumed; `~` jobs are saved with absolute coordinates.
- **`//flip`** picks the block that is the real mirror image. Where there is none, the block stays as it is: roof slopes and ridges, beds, chests, signs and chairs upside down, and an open fence gate. The same goes for windows, pillars and roof slopes of mods such as DonJon's Masonry: a window or pillar stays whole and the right way up in its place (`KeepUpright` in the settings). `//flip up` tells you how many blocks that are.
- **`//rotate`** turns around the upright axis only. **`//regen`** makes every chunk again on the side first, about 1.5 seconds each. Creatures copied with `-e` stay where they were, also with `//cut`.
- **Living things and moving water:** undo puts every block back. An armor stand or animal whose floor went away has fallen, and water or lava that was still flowing may settle in another way.
- **Schematics:** blocks above the world height are skipped and counted. Creatures and armor stands are placed once the whole paste is done, not when a paste is cancelled part way.
- **Vanilla WorldEdit:** `/we flip` changes nothing in game 1.22.7 (the game skips mirroring when there is no turn), and `/we paste` after `/we imr 90` drops support beams and chest contents. Use `/vawe pasteat <file> ... <rotation> mirror:x` for those. VS Siding panels sharing a block with another block only come along with `/vawe export` and a VAWE paste; `/we export`, `/we paste` and worldgen structures leave them out. Like VS Siding's own walls, a panel keeps its little offsets (step, gap) when turned; only the side it faces turns.
- **Material inside a block:** VAWE writes the word you give it. A stone the block has no picture for shows as the mod draws unknown ones, and one block code cannot take a word its mod does not save (VAWE then places the plain block).
- **Missing block types** are swapped for the closest name match, or skipped, and listed in chat.
- **Other mods' lighting patches** can crash the client relight thread during very fast mass edits. If that happens, lower `MaxBlocksPerSecond` and open an issue with your mod list.

## Shapes from other mods

Server mods can add shapes to VAWE without referencing it. They run like the built-in ones: in pieces, with preview, undo, masks and block mixes, and they carry on after a restart. **Masonry & Bits** adds `/vawe oct` and `/vawe hoct` (octagon towers with 45s on the diagonals). Add `-stepped` to any such shape for plain blocks only.

For mod makers: in `StartServerSide`, take `api.ObjectCache["vawe:registerShape"]` (an `Action<IDictionary<string, object>>`, there only with VAWE 1.8.1+) and call it with `name`, `help`, `args`, `bounds`, `classify` and optionally `finish`. The keys are described in [src/ShapeApi.cs](src/ShapeApi.cs).

## Hooks for agents and other mods

On the server's event bus, with a tree of plain values. No reference to VAWE is needed, and nothing changes when nobody listens.

- `donjons:describe` (or `vawe:describe`): VAWE writes everything it offers into the tree under `vawe`, as JSON.
- `vawe:ask`: set `what` to `status`, `player` (with `player` or `playeruid`), `undo`, `schematics` (with `find`) or `ties`. The answer is JSON in `answer`, a refusal is words in `error`.
- `vawe:started`, `vawe:finished`, `vawe:cancelled`: an edit begins, is done or was stopped, with `job`, `kind`, `label`, `blocks`, the box (`x1` to `z2`, `dim`) and who did it.

## Vanishing blocks for other mods

On the server, after mods have started: `api.ObjectCache["vawe:ties"]` is a `Dictionary<string, object>` of delegates, so no reference to VAWE is needed. Positions are real block positions (with their dimension).

| Key | Type | What it does |
|---|---|---|
| `make` | `Func<string, BlockPos, BlockPos, double, bool, bool>` | Name, two corners, seconds until they return (0 = stay gone), quiet. The same name again replaces it |
| `lever` | `Func<string, BlockPos, bool>` | Tie a lever to that name |
| `hide`, `show`, `hidden`, `remove` | `Func<string, bool>` | Work it, ask about it, or end it (blocks come back first) |
| `may` | `Action<Func<IServerPlayer, bool>>` | Let players tie blocks without the privilege, for example once they learned a skill |
| `land` | `Action<Func<IServerPlayer, BlockPos, bool>>` | Say which land beyond claims counts as a player's own |

Ties are saved by VAWE, so a name still works after a restart.

## VAWE CUI (the on-screen menus)

VAWE CUI is the client part of VAWE, in the same zip since 1.10 (before that it was a separate download, `vawecui_x.y.z.zip`; remove that one). It wakes up when you have the VAWE zip in your own `Mods` folder, in exactly the server's version, and you have the VAWE privilege. In single player it is always there. Nobody needs it to join or to use VAWE; without it you get the server's own boxes and chat messages. On servers without VAWE it stays asleep.

It adds a wizard and manual (Ctrl+Shift+M: paste a saved build picked from a list with its size and block count, batches, Minecraft builds from your own PC, shapes with a live outline, fills on your selection, undo, the full command manual with search, and the server's settings; each wizard shows the command it sends; Classic mode hides it), a HUD (job bar, blocks per second, time left, queue, selection size, speed), a panel (Ctrl+Shift+V) with pause, cancel, confirm, a speed slider, the queue and the undo history, grid lines and chunk borders on your selection, true outlines of held shapes, a see-through ghost of held pastes, a sharper wizard staff (and your own choice of wand look), and hotkeys. Every button and hotkey just sends a `/vawe` command (only the Import tab sends a file), so the server checks it like any other.

**Moving a ghost:** Ctrl+Shift+arrow keys move it block by block (Page Up and Page Down for height, R turns it). To bring it to where you stand, drop it with Ctrl+Shift+Backspace, walk there, open the wizard and show the preview again: the wizard takes your own spot by itself, unless you typed numbers. The button **Use my spot** does the same while the ghost is up; then press Preview this instead.

Full list of its features, hotkeys and settings: [vawecui/README.md](vawecui/README.md).

## Minecraft builds

VAWE reads `.schem`, `.schematic`, `.litematic` and `.nbt` files up to `MaxImportSize` blocks each way, from old Minecraft versions up to the newest. The converter is the one from MC2VS, our separate app for whole Minecraft worlds and big batches.

**From your own PC:** open the wizard (Ctrl+Shift+M), tab **Import**, and pick the file, or drag it onto the game window. VAWE lists the builds in Minecraft's own folders, Downloads and the desktop; nothing is sent until you press Send. The server reads it, tells you its size and what to look out for, and See its ghost shows the build where you stand before a block is placed. Move it with the preview keys, then build it. You need VAWE in your own `Mods` folder, and the server has to let you: by default only admins may send files (`UploadPrivilege`). Sent files are kept in `WorldEdit/uploads/<player>/`.

**On the server:** put the file in the `WorldEdit` folder and paste it by name, like any other build.

**What you get:** doors open and close and pair up, chests, trapdoors, ladders, beds and signs sit on the right side, and signs keep the text on their front. Buttons, levers, pressure plates and most redstone are left out. `VaweImport/<name>-report.txt` lists what each block became, and what was left out.

**Read the notes before you paste.** VAWE warns when lava lies close enough to wood to burn the build down, and counts gold and other metal (also hidden inside walls), torches that burn out, and big numbers of farms and chests. Nothing in the build is changed.

**To change what a block becomes,** put your own line under "Blocks" in `ModConfig/vawe-minecraft.json`, for example `"minecraft:red_wool": "plaster-red-plain"`, and paste again. Your lines win over the built-in list, which is in `VaweImport/built-in-list.json` to look things up.

VAWE does not read whole Minecraft worlds. In Minecraft, mark the part you want and save it (WorldEdit: `//pos1`, `//pos2`, `//copy`, `//schem save <name>`; or a Litematica area). Split anything bigger into parts and paste them with a batch list.

We didn't invent this tool for IP infringement. It's here to bring your builds into your world, or builds that you at least have a license for. **Do read the license terms.** Somebody spent months on that castle, so don't you dare paste it on your server without checking that you may, and give them credit. Not sure? It never hurts to send the creator a message. VAWE doesn't check any of this for you: what you import, share or put on a server is your responsibility. VAWE itself ships no Minecraft content.

## Roadmap

Coming next:

- When lava sits beside wood you already get a warning for Minecraft builds. Next: for every build, and for live fire, and you choose: leave it, take it out, or swap it for **Safe Fire** and **Safe Lava**, which glow like a lamp, give no heat and burn nothing.
- Counts farms and barrels before a paste, with a plain look-alike for barrels that are only decoration.
- Counts gold and other valuables in every build before a paste, not only Minecraft ones: "Warning, you're about to beam in more gold than humanity ever mined." And to the server owner: "A note to the server owner: you're about to skew the economy."
- Blend edges: a pasted piece of land slopes into the ground around it.

Ideas, not promises:

- For the build-by-hand ghost: a next-block path and sharing one between players.
- As separate optional mods, so VAWE stays lean: survival building tools that use real materials, and generators for villages and dungeons.

## Report anomalies

Minecraft builds, and builds with blocks from other mods: expect anomalies. Please report anomalies so we can test and fix. Write in [Issues](https://github.com/Studio-0b10/VAWE/issues) or as a comment on the mod's page, with:

- your VAWE version and game version, and your mod list,
- what you did: the command you typed or the button you pressed, and for a Minecraft build the file, if you may share it,
- a screenshot, if you can see it (F12 in the game),
- after a crash the crash report, else `client-main.log` and `server-main.log`.

Where to find them:

| | Windows | Linux |
|---|---|---|
| Crash report: `client-crash.log`, on a server `server-crash.log` | `%APPDATA%\VintagestoryData\Logs` | `~/.config/VintagestoryData/Logs` |
| Screenshots | `Pictures\Vintagestory` | `~/Pictures/Vintagestory` |

A server started with its own data folder keeps its logs there. Logs can hold private things, such as server addresses and player names: look through them and take those out before you post.

VAWE is a hobby project: we fix things as time allows. We can't test with paid or private mods. Some crashes only happen with your world or on your PC, so we may ask you to try a test build. When the crash turns out to be in another mod, we tell its author.

Back up your world before big edits. Use at your own risk, you castle-building nerds.

Got an idea? Found something odd? Write to us: hello@studio0b10.ca. We love suggestions.

## Building from source

Needs the .NET 10 SDK and a Vintage Story 1.22.x install.

```
dotnet build -c Release
```

The build reads the game's DLLs from `%APPDATA%\Vintagestory` (the default Windows install). If the game is somewhere else, pass `-p:VintageStoryPath="D:\Games\Vintagestory"`. The mod zip is written to `bin/vawe_<version>.zip`. The menus (`vawecui/src`) are compiled into the same dll.

## Credits

Made by **Jason and Claude** (Anthropic's AI) at **Studio 0b10**.
Thanks to Anego Studios for Vintage Story and its WorldEdit, and to the WorldEdit and FastAsyncWorldEdit projects for the inspiration.
Not affiliated with or endorsed by Anthropic or Anego Studios.

**NOT AN OFFICIAL MINECRAFT PRODUCT. NOT APPROVED BY OR ASSOCIATED WITH MOJANG OR MICROSOFT.**

## License

Apache License 2.0, see `LICENSE` and `NOTICE`.
