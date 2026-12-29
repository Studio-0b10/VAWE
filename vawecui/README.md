# VAWE CUI

The on-screen side of [VAWE](../README.md) (Vintage Async WorldEdit): it shows what VAWE is doing, on your screen and in the world. Since VAWE 1.10 it is inside the VAWE zip (it used to be a separate download, `vawecui_x.y.z.zip`; remove that one).

- To get it on a server, put the VAWE zip in your own `Mods` folder too, in exactly the server's version. In single player it is always there.
- VAWE never needs it. Players without it see the server's own boxes and chat messages.
- It only does something for players with the VAWE privilege (default `worldedit`), and stays asleep on servers without VAWE.
- Every button and hotkey just sends a `/vawe` command, so the server checks it like any other.

## Features

| Feature | What you get |
|---|---|
| Windows | Find their own place, clear of the bars, the map and each other. Drag one by its title bar and it opens there from then on; "Fixed" in the little menu of the title bar gives the place back |
| HUD job bar | The running job, a progress bar, %, blocks per second and time left; shows paused or waiting for chunks |
| HUD queue | Jobs queued, your held preview, and sand, liquids or lighting still to come |
| HUD lighting stage | Lighting gets its own amber bar: %, tile n of N (3x3 chunk columns each), time left, what it waits for, and a "more commands not recommended" line |
| Ceiling warning | A held paste that reaches above the world height turns its box red and says how many layers get cut off |
| HUD selection | Your WorldEdit selection: width x height x length, block count and corners (on-screen coordinates) |
| HUD speed | VAWE's speed, how busy the server is, the top speed you may set, and whether preview is on |
| HUD wand hint | Holding the magic wand with no selection shows how to start one: type `.we` (or press the WorldEdit key), pick Select, click two corners |
| Panel | Pause or resume, cancel, build or drop a held preview, the speed slider, the queue, the undo history, preview on/off, status, settings |
| Queue list | Show a queued job's box in the world, or drop it (`/vawe cancel <id>`) |
| Undo history | The last steps, newest first, and a button for `/vawe undo` |
| Speed slider and hotkeys | Sets `/vawe speed` live, from 1 ms to the server's cap (`MaxSpeedMs`; 200 for admins) |
| Selection edges and grid | Lines on your selection's edges, and a grid every 1, 4 or 16 blocks on its faces |
| Chunk borders | Lines every 32 blocks on your selection's faces |
| Job box and printer trail | The running job's box (blue), the piece being printed (yellow), and a fading trail of the last pieces |
| True shape outlines | A held sphere, cylinder or pyramid shows its real shell and rings, not just a box |
| Preview keys | When a preview from the wizard shows, the menu folds away and the mouse is yours, so you can walk around it. Keys move it, turn it, build it or drop it (see Hotkeys), and the HUD lists them. Moving a preview shows its new spot in the wizard too. Turn the folding off with `FoldForPreview` |
| Paste ghost | A held paste shows see-through copies of its real blocks where it will sit, turned and mirrored like the job, before you build it. Chiseled blocks, support beams and other mods' shaped blocks (roofs, pillars, windows) show the way they will really look, with VAWE 1.22.2+ on the server; a few, such as banners and things lying on the ground, show plain or not at all. Any size: the server sends its whole surface in parts, nearest you first, and the part near you is drawn first (VAWE 1.9+; older servers send at most `CuiGhostMaxBlocks`) |
| Build-by-hand ghost | `/vawe ghost <file>` (or Place as ghost in the wizard) lays a build out to build yourself. The layer you are on shows bright, the rest of the build faintly; placed blocks disappear from the ghost, wrong ones turn red, ones turned the wrong way orange, and the next block to place is yellow. VAWE 1.9+ |
| Ghost panel (Ctrl+Shift+G) | Progress bar, wrong and unchecked counts, layer slider with Up, Down, Auto and All, the next block and how far it is, and the materials still to place with what is in your bags (counted live) and how many more to get |
| Ghost memory budget | Ghost models are made a few per frame, nearest first, up to `GhostMemoryMB`; walk on and far parts make room for near ones. No fixed block cap |
| Wizard (Ctrl+Shift+M) | Tabs for Paste (pick a saved build from the server's list, with its size and block count; where, turn, water and lava, speed, preview; pieces of a batch list stay on the Batch tab), Batch (piece lists, previewed as one box), Import (a Minecraft build from your own PC: pick it or drag it onto the game window, send it, see its ghost, build it), Shapes (live outline that follows your numbers), Fill (fill, replace, walls, hollow box or clear on your selection) and Undo. The x y z boxes are always on screen, filled with where you stand when you open it (Where I stand refills them). Each tab keeps its own pick, shows the exact `/vawe` command it sends (with a Copy button) and the server's answer under it (Server says), so a typo or "nothing to confirm" is never missed. The build list and batch preview need VAWE 1.8 on the server |
| Manual | Every command with a one-line explanation and an example, the guides (block mixes, masks, batch lists), search, and Copy (or Try it, for commands that change nothing). Made from VAWE's README when the mod is built, so they always match |
| Server settings | The server's `vawe.json` values with what each one does (VAWE 1.8+) |
| Classic mode | Hides the wizard and manual for players who want just the commands |
| My Creative Mode (`//mcmode` or Ctrl+Shift+F) | Flying in creative the way your fingers expect: WASD keeps your height wherever you look, also with the map open. Normal flight is 10.9 blocks a second, up and down with Space and Shift 7.5, and you glide on a little when you let go; a switch in the settings window stops you at once. Tab (or the sprint key, or a double tap on forward) doubles the speed until you let go of forward. `//mcmode 1.3` sets another normal speed for good, by the numbers F1 and F2 show, and `//mcmode 1.3 4` the fast one too. Space and Shift together hang you still in the air, crouched, for a crouch click that changes a window or a pillar; one crouch click does one thing, however long you hold it. Shift down onto the ground puts you on your feet, at walking speed; double tap Space to fly again. In creative you also reach 6 blocks, instead of the 100 the game gives; the magic wand and the built-in WorldEdit tools keep their long reach. Hold the button and glide, and every block you pass gets exactly one stone, or is broken, at any speed; a click is one stone as ever, standing still the button repeats as in the game, and with tools, food and wands the button works as in the game. Only for you, and only in creative (flying also in spectator). It stays as you left it, also after a restart. The game's own `.lockfly` and gliding are left alone |
| Let there be `//light` | A strong light around you that comes along, in creative and spectator, for building at night and in dark halls. It reaches 100 blocks; `//light 200` sets another distance (5 to 500). `//light area` puts full daylight on the marked area and everything that stands on it, roofs and towers included, and stays there; marking the ground is enough. `//light` again, or `//light off`, puts it out; leaving creative or the world does too. Only drawn on your own screen: no block is placed, no block's light is worked out again, the sky stays night. The first time in a session the game loads its shaders again, which takes a moment |
| Wand look | A sharper wizard staff (its own model: a gnarled staff with a glowing blue gem held in four claws, blue sparks, its own name and tooltip), or pick your own look for the magic wand: what the server chose, staff, axe or vanilla. Only you see your choice |

Hold a job with `/vawe preview on`: your next paste, fill or shape waits with its box, outline or ghost until you build or drop it.

## Hotkeys

All are Ctrl+Shift plus a key, and can be changed in the game's Controls settings (look for "VAWE").

| Keys | Does |
|---|---|
| Ctrl+Shift+V | Open or close the VAWE panel |
| Ctrl+Shift+Enter | Build the held preview (`/vawe confirm`) |
| Ctrl+Shift+Backspace | Cancel the running job, or drop the held preview (`/vawe cancel`) |
| Ctrl+Shift+P | Pause or resume (`/vawe pause`, `/vawe resume`) |
| Ctrl+Shift+arrows | While a preview from the wizard is up: move it away from you, towards you, left or right, one block a press |
| Ctrl+Shift+Page Up / Page Down | While a preview from the wizard is up: move it up or down. Otherwise faster or slower, by `SpeedStep` ms (`/vawe speed`) |
| Ctrl+Shift+R | Turn the preview a quarter |
| Ctrl+Shift+H | Show or hide the HUD |
| Ctrl+Shift+O | Open the settings |
| Ctrl+Shift+M | Open the wizard and manual |
| Ctrl+Shift+G | Open the ghost panel (build by hand) |
| Ctrl+Shift+F | My Creative Mode on or off (`//mcmode`) |
| Tab | Fly faster, only in My Creative Mode. Everywhere else Tab does what it always did |
| Ctrl+Shift+Up / Down | With no preview up, build-by-hand ghost: one layer up or down (`/vawe ghost next`, `prev`) |

## Settings

The settings window (Ctrl+Shift+O, or Settings in the panel) has the ones people change most, in five groups. All of them are in `ModConfig/vawecui.json` in your game data folder.

| Setting | Default | Meaning |
|---|---|---|
| `ShowHud` | true | Show the HUD at all |
| `ImportFolder` | empty | One more folder on your PC the Import tab looks in |
| `ClassicMode` | false | Hide the wizard and manual (commands only) |
| `HudJob` | true | HUD: job bar, blocks per second, time left |
| `HudQueue` | true | HUD: queue, held preview, blocks still to come |
| `HudSelection` | true | HUD: selection size and corners |
| `HudSpeed` | true | HUD: speed and server load |
| `HudWandHint` | true | HUD: how to select, when you hold the wand and have no selection |
| `HudLightingWarning` | true | HUD: "Lighting in progress: more VAWE commands now are not recommended" while the lighting stage runs or waits |
| `MyCreativeMode` | false | My Creative Mode: level flight, up and down at full speed, a reach of 6 blocks |
| `NormalSpeed` | 0 | Normal flying speed in My Creative Mode, by the numbers F1 and F2 show (`//mcmode 1.3` sets it). 0: VAWE's own, about 1.03 |
| `FastSpeed` | 0 | Where Tab takes you, in the same numbers. 0: twice the normal speed |
| `Reach` | 0 | How far you reach in My Creative Mode, in blocks from your eyes. 0: VAWE's own, 6 |
| `StopAtOnce` | false | In My Creative Mode, stop within a block when you let go of a key instead of gliding on |
| `SpeedSet` | 0 | Kept by My Creative Mode: the normal speed it has set |
| `SpeedBefore` | 0 | Kept by My Creative Mode: the flying speed you get back when it goes off |
| `BlockNumbers` | true | In Creative, show each block's number (to type in commands) on its tooltip and when you look at it |
| `FoldForPreview` | true | The menu folds away when a preview from the wizard shows |
| `HudPosition` | "topleft" | Screen corner for the HUD: `topleft`, `topright` (where the minimap is), `bottomleft`, `bottomright` |
| `HudOffsetX`, `HudOffsetY` | 0 | Move the HUD from its corner (pixels; + is right and down) |
| `SelectionBox` | true | Lines on the selection's edges |
| `SelectionGrid` | false | Grid on the selection's faces |
| `GridSpacing` | 4 | Grid every 1, 4 or 16 blocks |
| `ChunkBorders` | false | Chunk borders on the selection's faces |
| `JobBox` | true | Running job's box and the printed piece |
| `PrinterTrail` | true | Fading trail of the last pieces printed |
| `ShapeOutlines` | true | True outlines of held shapes |
| `PasteGhost` | true | See-through ghost of held pastes |
| `GhostAlpha` | 90 | Ghost opacity (10-200) |
| `GhostStyle` | "blocks" | How ghosts look: `blocks` (see-through copies of the real blocks) or `tint` (coloured boxes, if your graphics card shows nothing with blocks) |
| `GhostMemoryMB` | 256 | Memory for ghost models. A huge build shows the part near you and fills in as you walk |
| `GhostViewRange` | 192 | Ghosts further than this are not drawn |
| `GhostBuildMsPerFrame` | 3 | Time per frame spent making ghost models (more fills in faster) |
| `GhostHighlightMax` | 6000 | Tint style and wrong blocks: most boxes, nearest first |
| `PlanGhost` | true | Show your build-by-hand ghost |
| `PlanShowWhole` | true | Build by hand: show the whole build faintly as well as your layer |
| `HudPlan` | true | Build by hand: progress, layer and next block on the HUD |
| `ShapeMaxBlocks` | 40000 | Bigger shapes are drawn with rings of lines only |
| `BoxesInsteadOfLines` | false | Draw boxes as highlighted blocks, if lines don't show on your graphics card |
| `LineWidth` | 2 | Line width |
| `MaxLines` | 3000 | Most lines drawn per frame; grids on huge selections get wider spacing |
| `SpeedStep` | 4 | Speed change per hotkey press (ms per tick) |
| `WandLook` | "server" | How the magic wand looks to you: `server` (what the server chose; its staff gets the sharper model), `staff`, `axe` or `vanilla` |

## How it works

On joining, the add-on says hello on the `vawecui` network channel. A server with VAWE 1.7.0+ then sends it, only when something changed and at most twice a second: the running job, the queue, speed and load, undo steps, your selection, and your held shape or paste. It sends a held paste's ghost once: to CUI 1.3+ the whole outer surface in parts (`CuiGhostPartBlocks` each, nearest you first, with the real look of chiseled and other shaped blocks, up to `CuiGhostLooksKB`), to older add-ons at most `CuiGhostMaxBlocks`. A build-by-hand ghost (VAWE 1.9+) also sends its progress, the blocks of the layer you are on with their state, and the materials, when they change. Players who may only use ghosts (`GhostPrivilege`, not `worldedit`) get just their ghost. Vanilla clients and players who never said hello get nothing.

## Building

In this folder: `dotnet build -c Release`. It shares `CuiProtocol.cs` and `Shapes.cs` with VAWE, and writes `bin/vawecui_<version>.zip`.

## Credits and license

Made by Jason and Claude (Anthropic's AI) at Studio 0b10. Not affiliated with or endorsed by Anthropic or Anego Studios.
Apache License 2.0, see `../LICENSE` and `NOTICE`.
