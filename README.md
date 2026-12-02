# mc2iw4x

**Minecraft World & Structure (`.mca` / `.nbt` / `.mcfunction`) to IW4x (Call of Duty: Modern Warfare 2) Multiplayer Map Porter**

`mc2iw4x` is a Windows **.NET 8 Desktop GUI + CLI** tool that converts Minecraft builds—either **directly from your Minecraft world saves using the built-in interactive World & Chunk Explorer**, or from `.nbt` structure files & multi-piece `.mcfunction` datapacks (supporting both `1.13–1.21.x` and newer `26.x` Anvil/NBT schemas)—straight into complete, playable **IW4x** multiplayer maps using authentic textures and audio extracted from your local Minecraft installation.

---

## Features

### Built-in Minecraft World & Chunk Explorer
- **Direct Anvil World Export (No `.nbt` Export Needed)**: Automatically scans `%APPDATA%\.minecraft\saves` (or any custom saves folder) with world icons, timestamps, and dimension detection (Overworld, The Nether, The End, and custom dimensions across both classic `region/` and Minecraft `26.x` `dimensions/<ns>/<dim>/region/` layouts).
- **Interactive Top-Down Chunk Map**: Live terrain preview with height shading, smooth cursor-anchored mouse-wheel zoom, right/middle-drag panning, spawn point marker, hover block/chunk coordinates, and click-and-drag rectangular chunk selection.
- **Y-Range & Auto-Trim**: Export full vertical slices or custom `Min Y..Max Y` ranges with automatic empty void & sky-air trimming, plus full block-entity (`signs`, `command_blocks`, `banners`, `chests`, `pots`, `jukeboxes`) and `entities/r.X.Z.mca` entity (`block_display`, `item_display`, `text_display`, `armor_stand`, `painting`, `marker`) extraction.

### Authentic Minecraft Visuals & Lighting
- **Direct JAR Texture Extraction**: Extracts `block/`, `item/`, `particle/`, `font/ascii.png`, `painting/`, `entity/chest/`, `entity/signs/`, `entity/banner/`, `entity/bed/`, `entity/shulker/`, `entity/decorated_pot/`, `entity/armorstand/`, and `entity/equipment/humanoid*` PNGs straight from your local Minecraft client `.jar`, packing crisp nearest-neighbor `IWi v8` textures into `<map>.iwd`.
- **3D Voxel Skylight & Colored Block Lighting**: Propagates skylight and colored block-light emission (torches, lanterns, lava, redstone lamps, glowstone, froglights, sea lanterns, campfires, etc.) into vertex lighting.
- **1:1 Minecraft Block Geometry**:
  - Greedy-merged BSP collision with semantic IW4 surface sounds (snow, ice, wood, metal, stone, dirt, foliage, glass, water) and climbable `SURF_LADDER` ladders.
  - All 5 stair shapes (`straight`, `outer_left`, `outer_right`, `inner_left`, `inner_right`), slabs, walls, fences, 3D extruded iron bars & glass panes, carpets, multi-layer snow, `15/16` dirt paths, horizontal logs/pillars/barrels, 6-way oriented shulker boxes, extended pistons, flowing & intrinsically waterlogged blocks (`waterlogged`, kelp, seagrass, bubble columns), and tinted/cutout glass.
  - Detailed props: chests (`normal`, `trapped`, `ender`), lanterns, chains, standing & tilted wall torches, lightning rods, decorated pots (with authentic pottery sherds), potted flowers, sunflowers, campfires, dripstone, amethyst clusters, end rods, rails, and beds.
- **Signs, Banners & Paintings**:
  - Readable signs (`front_text` / `back_text`, dye colors, glowing outline) on regular & hanging sign boards.
  - Layered Minecraft banners (`Patterns`) and 3D framed paintings (using `data/minecraft/painting_variant/*.json`).

### Entities & Display Models
- **Block Displays (`minecraft:block_display`)**: Full quaternion/matrix transform support, recursive `Passengers` (BDStudio multi-part models), and accurate local geometry for buttons, plates, slabs, trapdoors, carpets, rods, and pistons.
- **Item Displays (`minecraft:item_display`)**: True 3D pixel-extruded 2D item sprites and 3D block items with accurate `ItemDisplayRenderer` orientation.
- **Text Displays (`minecraft:text_display`)**: Rendered with Minecraft's authentic `font/ascii.png` blocky pixel bitmap font, supporting colors, backgrounds, alignment, bold, italic, and drop shadows.
- **Armor Stands (`minecraft:armor_stand`)**: Full 3D wooden stand + stone base plate, `ShowArms`, `Small`, `NoBasePlate`, `Invisible`, `Rotation`, limb `Pose` angles, and 64×32 UV-mapped humanoid armor (`equipment` & legacy `ArmorItems`, including dyed leather + overlay, turtle helmet, iron, gold, diamond, netherite, chainmail, and worn block heads).

### Interactive Redstone & Command Blocks
*(Both can be toggled independently in the GUI or via `--no-redstone` / `--no-cmdblocks`)*
- **Interactive Redstone**:
  - Shoot or knife buttons and step on pressure plates to operate hinged doors, crawl-friendly trapdoors, and moving pistons / sticky pistons (pushing up to 12 solid blocks, with sticky retraction).
  - Authentic Minecraft button, door, and piston sound effects extracted from `.minecraft/assets`.
  - Stance-aware player-unstuck collision (`mcRedstoneResolid`) so closing doors or moving blocks never trap players.
- **Command Blocks & Chain Execution**:
  - **Repeating + Chain Command Blocks** run continuously at 20Hz:
    - `/particle` with `delta`, `speed`, `count`, `count=0` directional velocity, relative `~` coordinates, custom Minecraft particle sprites (`poof`, `dust_pillar`, `dust`, `spore_blossom_air`, `dripping_water`, `white_ash`, `sculk_soul`, `glow`, `snowflake`, `heart`, `firework`, `block_marker`, stationary `barrier` border markers, etc.).
    - `/playsound` 20Hz looping audio synthesized from `.minecraft/assets` `.ogg` files.
    - `/effect give ... levitation` jump-pad / wind-tunnel lift zones and `/damage` hazard zones.
  - **Regular (Impulse) + Chain Command Blocks** fire on button or pressure-plate activation:
    - One-shot `/particle` bursts, one-shot `/playsound` effects, `/say` HUD chat messages, and dynamic `/setblock` block placement/removal.

### Atmosphere, Audio & Multiplayer Modes
- **Weather, Skyboxes & Biomes**: Outdoor-culled falling snow (`mp_subbase`) and rain (`mp_underpass`) using a generated `$outdoor` roof heightmap so precipitation never clips indoors; 5 biome tints, 6 weather presets, 14 IW4x skybox presets, and 15 faction presets.
- **3D Block Soundscape**: Spatially clustered ambient audio for jukeboxes (randomized multi-track radio pool with proximity deduplication), campfires, lava, water, stonecutters, lanterns, beehives, brewing stands, and arcane/tech blocks.
- **Full IW4x Multiplayer Support**:
  - Auto-generates TDM, FFA, Domination, Headquarters/KOTH, Sabotage, CTF, and Search & Destroy entities plus care package collision.
  - Automatically matches SnD Bomb Sites `A` and `B` to nearby `"A"` / `"B"` signs and text displays.
  - Generates correctly oriented `512×512` `compass_map_<map>` minimap and `loadscreen_<map>`.
  - Runs `iw4x.exe -zonebuilder` automatically, installs `<map>.ff`, `<map>_load.ff`, `<map>.iwd`, and `<map>.arena` into `usermaps/<map>/`, and cleans up temporary build folders.

---

## Requirements

- Windows 10/11 + [.NET 8 SDK / Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
- An **IW4x** installation (`iw4x.exe` with ZoneBuilder support)
- A local **Minecraft Java Edition** client `.jar` and `assets/` directory (auto-detected from `%APPDATA%\.minecraft\`)
- A template map fastfile for world shaders (default: `mp_penton`; optional `mp_subbase` / `mp_underpass` / `mp_terminal` for weather FX and ambient sounds)

---

## Building from Source

```powershell
dotnet build src\mc2iw4x\mc2iw4x.csproj -c Release
```

The compiled executable (`mc2iw4x.exe`) will be in `src\mc2iw4x\bin\Release\net8.0-windows\`.

---

## Usage

### Desktop GUI

Double-click `mc2iw4x.exe` (or run with no arguments):

1. Verify the auto-detected **IW4x Directory** and **Minecraft JAR**.
2. Click **Browse MC World...** to open the **World & Chunk Explorer**, pick a Minecraft save & dimension, drag a chunk rectangle on the live top-down map, and click **Use Selected Chunks** — *or* drag & drop `.nbt` structure files, a `.mcfunction` placement script, or a saved `.json` preset into the window.
3. Configure **Map Metadata**, **Atmosphere & Factions** (Biome, Weather, Skybox, Factions), and **Build & Feature Options** (including interactive redstone & command block toggles).
4. Click **Build & Install Map** (make sure `iw4x.exe` is closed first).
5. Launch IW4x and run `/map <your_map_name>`.

### CLI Mode

> Note: `mc2iw4x.exe` is a WinExe GUI app; to see live CLI console output in PowerShell, invoke `dotnet ...\mc2iw4x.dll`.

```powershell
# Export chunks directly from a Minecraft world save (no .nbt export required!)
dotnet src\mc2iw4x\bin\Release\net8.0-windows\mc2iw4x.dll `
  --map mp_myworld --name "My World" `
  --world "$env:APPDATA\.minecraft\saves\MyWorld" --dim "Overworld" --chunks -4,-4,4,4 `
  --biome "Plains" --weather "Clear Day"

# Single NBT structure
dotnet src\mc2iw4x\bin\Release\net8.0-windows\mc2iw4x.dll `
  --map mp_castle --name "Castle" --nbt C:\maps\castle.nbt `
  --biome "Plains" --weather "Clear Day" --sky "sky_mp_bailout_ft"

# Multi-piece map from .mcfunction + NBT folder (with interactive redstone disabled)
dotnet src\mc2iw4x\bin\Release\net8.0-windows\mc2iw4x.dll `
  --map mp_cache_pvw --name "Cache PvW" `
  --mcfunction "C:\...\loadmapcache.mcfunction" `
  --nbt-dir "C:\...\structure" `
  --biome "Jungle" --weather "Clear Day" --sky "sky_bigcity_ft" `
  --allies "us_army" --axis "opforce_urban" --no-redstone

# From a saved JSON preset
dotnet src\mc2iw4x\bin\Release\net8.0-windows\mc2iw4x.dll --config mp_vokzal.mc2iw4x.json
```

#### CLI Options

| Flag | Description |
|---|---|
| `--map <mp_name>` | Output IW4x map name (e.g. `mp_vokzal`) |
| `--name <display>` | In-game display name |
| `--iw4x <dir>` | Path to IW4x installation (auto-detected if omitted) |
| `--jar <client.jar>` | Path to Minecraft client JAR (auto-detected if omitted) |
| `--template <zone>` | Template IW4x map for world shaders (default: `mp_penton`) |
| `--world <save_dir>` | Export chunks directly from a Minecraft Anvil world save folder |
| `--dim <name>` | World dimension for `--world` (default: `Overworld`; e.g. `The Nether`, `The End`) |
| `--chunks <x0,z0,x1,z1>` | Inclusive chunk rectangle to export from `--world` |
| `--yrange <minY,maxY>` | Optional explicit Y block range for `--world` (disables auto-trim) |
| `--nbt <file[@x,y,z]>` | Add an `.nbt` structure with optional block offset (repeatable) |
| `--mcfunction <file>` | Import multi-piece placements from a `.mcfunction` script |
| `--nbt-dir <dir>` | Directory containing `.nbt` files referenced by `--mcfunction` |
| `--scale <units>` | IW4 units per Minecraft block (default: `36`) |
| `--biome <preset>` | `Snowy Taiga` \| `Plains` \| `Forest` \| `Desert` \| `Jungle` |
| `--weather <preset>` | `Snow (Derail)` \| `Rain (Underpass)` \| `Overcast Fog` \| `Clear Day` \| `Indoor / Dungeon` \| `None (No FX/Fog)` |
| `--sky <preset\|image>` | Skybox preset label or IW4x sky image name (e.g. `sky_bigcity_ft`) |
| `--allies <char>` / `--axis <char>` | IW4x faction character sets (e.g. `us_army`, `opforce_urban`) |
| `--mirror-x` | Mirror map horizontally along X axis |
| `--no-redstone` | Disable interactive redstone (buttons, plates, doors, trapdoors, pistons) |
| `--no-cmdblocks` | Disable command blocks (particles, playsound, `/say`, `/setblock`, levitation) |
| `--no-compile` | Generate IW4x source files and `.iwd` without running ZoneBuilder |
| `--keep-temp` | Keep temporary build folders after compiling |

---

## Optional NBT Marker Tags

If your Minecraft map includes `minecraft:marker` entities with these tags, `mc2iw4x` places spawns and objectives automatically:

| NBT Marker Tag | IW4x Role |
|---|---|
| `witherspawn` / `ctspawn` | Defenders / Allies start spawn anchor |
| `piglinspawn` / `tspawn` | Attackers / Axis start spawn anchor & SnD bomb pickup |
| `spawn` | Dynamic TDM / DM / DOM spawn point |
| `bombplant` | Search & Destroy Bomb Site (`_a` / `_b`, matched to nearby `"A"` / `"B"` signs) |
| `hardpoint` | Domination flags (`_a`, `_b`, `_c`) & Headquarters/KOTH radio points |

If no markers exist in the `.nbt`, `mc2iw4x` automatically selects open walkable locations across the map.

---

## License

MIT — see [LICENSE](LICENSE).
