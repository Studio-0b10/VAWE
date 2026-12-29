# Changelog

## 1.25.0-dev.2

- `//restone blue red`: one stone becomes another in the whole selection, in every shape at once. Blocks, stairs, slabs and fences change, and so do the pieces of other mods that you gave that stone with a click: pillars, windows, buttresses, roofs, balustrades, both halves of a slab pair, and the stones in chiseled blocks. Glass, wood, metal, other stones and whatever lies in a chest stay.
  - The finish stays: ashlar becomes ashlar, cracked becomes cracked. `//restone cracked blue red` changes only the cracked stone.
  - `//restone red` changes the stone you look at, in that finish. `//restone` alone takes the new stone from your hand. `hand`, block codes and block numbers work too, and then one finish can become another.
  - Where the new stone lacks a finish or a shape, the old one stays, and VAWE says which and how many. If a word fits several stones, it asks which. `red` alone means jasper where the game has it, because red marble is the color of sand; say `redmarble` for that one.
  - One `//undo` takes it all back.
- An undo now also counts the blocks that only got their old stone back inside.

## 1.25.0-dev.1

- Let there be `//light`. A strong light around you that comes along while you build, in creative and spectator. It reaches 100 blocks, or as many as you say with `//light 200`, shines into dark halls too, and shows stone in its true colors. The sky stays night.
  - `//light area` lights the marked area and stays there, wherever you go.
  - `//light` again, or `//light off`, puts it out. So does leaving creative or the world.
  - Only you see it, and it works on any server. No block is placed, no block's light is worked out again, nothing is saved.

## 1.24.0-dev.8

- My Creative Mode: the double tap on Space has more time, 350 ms from the first press to the second (the game gives 200 ms from letting go), to take off and to stop flying, also in a jump or a fall. Other keys you let go of in between no longer spoil it, and a flurry of taps switches once instead of on and off again.

## 1.24.0-dev.7

- My Creative Mode: Space and Shift together hang you still in the air, crouched, so you can change a window or a pillar with a crouch click. Shift alone still sinks, and its clicks are crouch clicks too.
- A crouch click in the air does one thing, however long the button stays down. Before, the game clicked again after a quarter of a second, found the material changed already, and set stones beside the window on your way down.

## 1.24.0-dev.6

- My Creative Mode: hold the button and glide along, and every block you pass gets exactly one stone, at any speed. Breaking goes the same way. The game repeats a held button only four times a second, so a fast pan left gaps and a slow one put a second stone on the first.
  - The row stays in the layer of your first stone. Climb while you look down, or back off from the stone you look at, and you get a pillar or a bridge, one stone for each block you move.
  - A click is one stone, as ever. Stand still with the button held and the game goes on digging or building at its own pace; at the end of a row it waits a moment first.
  - Tools, food, wands and everything else that uses the held button itself work as in the game.
- My Creative Mode flies by the formula builders have in their fingers: 10.9 blocks a second, twice that with Tab, 7.5 up and down, a soft start, and a short glide when you let go. Tab no longer goes to speed 5.
  - `//mcmode 1.3` sets another normal speed, and it is remembered; `//mcmode 1.3 4` sets the fast one too. F1 and F2 work as always, with Shift by a tenth.
  - Rather stop at once when you let go? There is a switch for it in the settings window.

## 1.24.0-dev.2

- My Creative Mode (`//mcmode`, Ctrl+Shift+F) now covers all of moving about in creative:
  - Normal flying is speed 2 (F1 and F2 change it as always). Off, or out of creative, you get the speed from before back.
  - Tab takes you to flying speed 5, or to twice your own if that is faster (10 at most), until you let go of forward. Space and Shift climb and sink just as fast, so a mountain ahead does not slow you down. The sprint key and a double tap on forward do the same. Change the key under "VAWE: fly faster" in the game's controls. With the mode off, and outside creative, Tab does what it always did.
  - A short tap of any direction is a small step at any flying speed, and letting go stops you within a block or so.
  - Come down with Shift until you stand, and you walk. Skimming over the ground keeps you flying. Double tap Space to fly again; a single tap is a plain jump, and three quick taps no longer switch flying off again.
  - On foot in creative you walk at walking speed, whatever your flying speed is.
  - With the big map open, Space and Shift still take you up and down.
  - You reach 6 blocks instead of 5.
  - `//mcmode` alone switches it on or off, and the chat says which it is now.

## 1.23.5
- A Minecraft build, and the first build with blocks from other mods, now says in the chat: expect anomalies, please report anomalies. What to send and where to find it is in the README.
- `//undo` remembers more: the 15 newest big edits instead of 3. `UndoJobsKept` in `ModConfig/vawe.json` sets how many, and the new `UndoDiskMB` how much disk space they may take (2 GB).
- The wizard takes the spot you stand on each time you open it or pick another build, so a build no longer goes to where you stood before. Numbers you typed stay. The button is now called **Use my spot**, and a line says which spot is used.
- **VAWE works out the light itself now.** Closed halls are dark and lamps glow. Before, lanterns and torches gave no light after an edit of more than 20,000 blocks, patches of old daylight stayed inside big buildings, and the ground below a high roof stayed bright. A build from an older version comes right with `/vawe relight`: mark it, then type it.
- Fixed: after undoing a big build, single blocks could hang in the sky. That was sand or gravel caught in mid-fall. `//undo` takes it along now, nothing starts to fall while an undo waits, and water that ran out of the build drains.
- Fixed: where lava and water ran over the edge of a build and met, they turned to rock, and `//undo` left that rock and some lava in the air. It takes both along now. Streams of the land beside the build run on.
- Fixed: candles, torches and loose rocks with nothing under them break right after a paste, and each dropped an item. A big import left hundreds, and after `//undo` they hung in the air. What breaks by itself in a fresh edit drops nothing now; what players break drops as always.
- Fixed: in a hall so big that 32 x 32 x 32 blocks of plain air fit inside, a piece of wall or floor could stand in full daylight. `/vawe relight` mends it in builds you already have.
- Fixed: querns, barrels, anvils and flowerpots in a big paste were not on your screen until the lighting was done, and a quern gave an error in the log.
- `//flip up` turns a build over around your feet, so it hangs below you. It now says how far to fly up before you `//paste`, and `//paste` says when part of the build fell outside the world.
- Fixed: after undoing a big edit, some grass, torches, fences and benches were gone or had another shape, where two pieces of the work met. An undo puts back exactly what stood there.
- Fixed: undoing a `//cut` could leave out parts of big furniture from other mods, such as an organ, where it crossed a chunk border.

## 1.23.2
- **Minecraft builds from your own PC.** The wizard has a new tab, Import: pick a file or drag it onto the game window, and it goes to the server, ready to paste with its ghost first. By default only admins may send files; `UploadPrivilege`, `MaxUploadMB` and `MaxUploadsPerPlayer` in `ModConfig/vawe.json` decide.
- **A new converter,** the one from our app MC2VS. Doors, trapdoors, chests, beds, ladders and signs come in, turned the right way, signs with their text. It knows the blocks of the newest Minecraft versions and of many Minecraft mods, reads structure files (`.nbt`), and carves Chisels & Bits blocks.
- **Warnings before you paste** a Minecraft build: lava close to wood, gold and other metal, torches that burn out, lots of farms and chests.
- `ModConfig/vawe-minecraft.json` now holds only your own lines. An older file is tidied once, your changes stay, and a copy is kept as `vawe-minecraft-before-1.23.json`.
- Minecraft files are in the wizard's build list too, and a build in a subfolder can be pasted by its bare name.
- The report is now `VaweImport/<name>-report.txt`.
- Fixed: a paste that was turned or mirrored left trees and ground standing inside the build when the file says there is air. It clears them now, like a straight paste.

## 1.22.2
- The menu folds away when a preview shows, so the mouse is yours and you can walk around it. Keys do the rest: Ctrl+Shift+arrows move the preview, Page Up and Page Down lift and lower it, R turns it, Enter builds it, Backspace drops it. The panel on the screen lists them. A switch in the settings window keeps the menu open instead.
- The ghost shows what you will really get: chiseled blocks, support beams and other mods' shaped blocks, such as roofs, pillars and windows, have their real shape and colours. The dark band at the bottom of a ghost is gone.
- A preview never holds anything up any more. Other jobs, undo, lighting and other players carry on, and you have one preview at a time: a new one takes the old one's place.
- Undo with a preview up drops the preview and runs at once. Pressing undo again while one is still waiting does not line up a second one; it tells you what it waits for.
- With a preview up, the main button of the wizard builds it. "Preview this instead" shows what you have set now.
- `//flip up` says how many blocks have no upside down piece and which kinds they are. A window or pillar made of such pieces stays whole and the right way up in its place, instead of being cut into slices in the wrong order.
- Fixed: the server's answer under the wizard was cut off after two lines.

## 1.22.1
- My Creative Mode, MC mode for short: creative the way your fingers expect. Forward stays level wherever you look, and Space and Shift go up and down at full speed. You reach 5 blocks, so you never break something far away by accident; the wand and the game's own WorldEdit tools still reach far. Type `//mcmode`, press Ctrl+Shift+F, or use the switch in the settings window. It is off until you turn it on, and turning it off gives you your old reach back.
- Fixed: things lying on the ground were saved with a build, and every paste made copies of them. They stay out now, also when you paste an older file.
- Tested on game 1.22.8 too.

## 1.21.0
- First public release.
- `//flip up` turns a build upside down properly, and `//flip` to the side mirrors more kinds of blocks: doors, trapdoors, trunks, fences and gates, corner pieces, chests and signs at an angle, snowy stairs and slabs, and sheets on walls. A paste with `mirror:x` or `mirror:z` gets the same.
- Double doors stay a pair when a build is turned or mirrored.
- Fixed: in a paste of more than 20,000 blocks, or one with `/vawe paste`, some torches, ladders, shelves and hanging lanterns dropped off where two pieces of the build meet.
- Fixed: a build with one of the game's angled gears in it could not be pasted turned.
- README and in-game manual: small fixes, upside down, and what to check before you paste a big build.

## 1.20.0
- Windows find their own place: never on the bars at the bottom, the map or another open window, at every size of screen and interface. On a screen too low for both, a window starts at the top edge.
- Drag a window by its title, no unlocking first. It opens there from then on; "Fixed" in the little menu of its title bar gives the place back.
- The panel on the screen makes room too: it never lies on the map, the name of the block you look at, or the panels of our other mods.
- On a low screen the lists of the wizard and the manual show fewer lines, so the window stays off the bars.

## 1.19.0
- New look for every window and for the panel on the screen: the same dark violet windows as our other mods. Nothing works differently.
- The settings window is in four groups, with lists and a slider instead of buttons you click through.
- The build you picked in the wizard is lit up in the list.
- The panel on the screen is as wide as its longest line, so lines are no longer cut off.

## 1.18.0
- The two fixes of 1.15.2: `/help` and the handbook show VAWE's commands without errors.

## 1.17.0
- Hooks for agents and other mods, the same as in our other mods: ask what runs, what can be undone, which builds there are and what a player has marked, and hear when an edit starts, finishes or is cancelled. Nothing changes when nobody listens.

## 1.16.0
- Blocks that keep their stone, metal, wood or kind inside them (lanterns, crates, chests, other mods' pillars and fireplaces) get a number for each one. `//distr`, `//blocklist`, `//replace`, `//set`, masks and the Creative label tell them apart.
- New way to write it: `lantern-up[material=copper]`, `[material=*granite]`. Size and facing stay when only the stone changes, and contents as far as they fit.
- New setting `LookAttributes`: the words VAWE looks for inside a block.

## 1.15.2
- Fixed: the game's own `/help` and the command list in the handbook showed "closing tag" errors for VAWE's commands, because of the `<angle brackets>` in their descriptions.
- Fixed: usage answers of shapes from other mods lost those words in the player's chat.

## 1.15.1
- Fixed: `/vawe help` and usage answers lost words in `<angle brackets>` in the player's chat.
- Fixed: `/vawe cancel batch` refused a script or batch with a single job.
- Fixed: after `//undo` the message now says that `//redo` does it again.
- New README, example script and in-game manual, checked command by command on a server with only VAWE on it.

## Before the release

| Version | What came in |
|---|---|
| 1.15.0 | Variants behind a block number: `003:2` |
| 1.14.0 | Block numbers to type instead of block codes |
| 1.13.0 | Vanishing blocks: `//tie`, `//untie`, `//ties` |
| 1.12.1 | Saving an area in another world loads that world, not the main one |
| 1.12.0 | The full set of `//` commands: selections, clipboard, move, stack, curves, terrain, brushes, `//regen` |
| 1.11.x | Works in other worlds (Manifold), no-freeze mode, `gentle` speed, big jobs go in first and get their light after |
| 1.10.x | One zip: the on-screen menus are inside VAWE |
| 1.9.0 | Build-by-hand ghost and material lists |
| 1.8.x | Wizard and in-game manual, shapes from other mods, player limits, wizard staff |
| 1.7.x | On-screen menus, liquids that flow later, background lighting |
| 1.6.0 | Preview boxes and job highlight |
| 1.4.0 to 1.5.0 | Support beams, decor, chest contents, armor stands and VS Siding panels come along |
| 1.2.0 | Masks everywhere, walls, outline, carrying on after a restart |
| 1.1.0 | Shapes, scripts, Minecraft import |
| 1.0.0 | Paste, batch, fill, replace, undo |
