# mc2iw4x

**Minecraft Structure (`.nbt` / `.mcfunction`) to IW4x (Call of Duty: Modern Warfare 2) Multiplayer Map Porter**

`mc2iw4x` is a Windows **.NET 8 Desktop GUI + CLI** tool that converts Minecraft `.nbt` structure files (single pieces or multi-piece datapack layouts via `.mcfunction`) directly into complete, playable **IW4x** multiplayer maps using authentic textures extracted straight from your local Minecraft client `.jar`.

---

## Features

- **Authentic Minecraft Textures**: Extracts `block/`, `entity/chest/`, `entity/signs/`, and `entity/signs/hanging/` PNGs directly from your Minecraft client `.jar` (tested with `1.21.10`), packs crisp nearest-neighbor `IWi v8` textures with alpha-weighted mipmaps into `<map>.iwd`.
- **1:1 Minecraft Block Geometry**:
  - Greedy-merged BSP collision with semantic IW4 surface sounds (snow, ice, wood, metal, stone, dirt, foliage, glass, water) and climbable `SURF_LADDER` ladders.
  - All 5 stair shapes (`straight`, `outer_left`, `outer_right`, `inner_left`, `inner_right`) across top/bottom halves & all 4 facings.
  - Exact `facing + hinge + open` 3D doors with solid collision, trapdoors, slabs, multi-layer snow, `15/16` dirt paths, horizontal logs/hay bales/barrels, flowing water levels, and translucent/cutout glass.
  - True 3D `2px`-thick extruded iron bars with 1:1 UVs, NBT-connected fences & stone walls, chests (`normal`, `trapped`, `ender`), lanterns, chains, standing/tilted wall torches, wall/floor/ceiling buttons, oriented levers, tripwire hooks, campfires, dripstone, amethyst clusters, end rods, rails, and furniture.
- **Readable Minecraft Signs**: Renders `front_text` / `back_text` (including glowing outline halo and color) onto authentic Minecraft `entity/signs/*.png` and `entity/signs/hanging/*.png` boards using a crisp 5×7 blocky pixel bitmap font.
- **Playable Multiplayer Modes**:
  - Auto-generates TDM, FFA, Domination, and Search & Destroy spawns plus native brush-based SnD Bomb Sites A & B and Care Package collision (`*1..*6`).
  - Reads optional NBT marker entities (`witherspawn`, `piglinspawn`, `spawn`, `bombplant`) or falls back automatically to walkable open ground.
  - Generates correctly oriented `512×512` `compass_map_<map>` minimap and `loadscreen_<map>`.
- **Atmosphere & ZoneBuilder Automation**:
  - Optional winter snow ambient FX (from `mp_derail`), winter wind audio, and distance fog presets.
  - Runs `iw4x.exe -zonebuilder` with automatic `localization.txt` overflow protection, installs `<map>.ff`, `<map>_load.ff`, `<map>.iwd`, and `<map>.arena` into `usermaps/<map>/`, and cleans up temporary build folders.

---

## Requirements

- Windows 10/11 + [.NET 8 SDK / Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)
- An **IW4x** installation (`iw4x.exe` with ZoneBuilder support)
- A local **Minecraft Java Edition** client `.jar` (auto-detected from `%APPDATA%\.minecraft\versions\`)
- A template map fastfile for world shaders (default: `mp_penton`; optional `mp_derail` for snow FX)

---

## Building from Source

```powershell
dotnet build -c Release
```

The compiled executable (`mc2iw4x.exe`) will be in `src\mc2iw4x\bin\Release\net8.0-windows\`.

---

## Usage

### Desktop GUI

Double-click `mc2iw4x.exe` (or run with no arguments):

1. Verify the auto-detected **IW4x Directory** and **Minecraft JAR**.
2. Drag & drop one or more `.nbt` structure files (or a `.mcfunction` placement script) into the window.
3. Choose **Map ID**, **Display Name**, **Biome Tint**, **Weather**, and **Factions**.
4. Click **Build & Install Map** (make sure `iw4x.exe` is closed first).
5. Launch IW4x and run `/map <your_map_name>`.

### CLI Mode

```powershell
# Single NBT structure
mc2iw4x.exe --map mp_castle --name "Castle" --nbt C:\maps\castle.nbt

# Multi-piece map from .mcfunction + NBT folder
mc2iw4x.exe --map mp_vokzal --name "Vokzal" `
  --mcfunction "C:\...\loadmapvokzal.mcfunction" `
  --nbt-dir "C:\Users\You\Downloads" `
  --biome "Snowy Taiga" --weather "Snow (Derail)"

# From a saved JSON preset
mc2iw4x.exe --config mp_vokzal.mc2iw4x.json
```

---

## Optional NBT Marker Tags

If your Minecraft map includes `minecraft:marker` entities with these tags, `mc2iw4x` places spawns and SnD objectives automatically:

| NBT Marker Tag | IW4x Role |
|---|---|
| `witherspawn` | Defenders / Allies start spawn anchor |
| `piglinspawn` | Attackers / Axis start spawn anchor & SnD bomb pickup |
| `spawn` | Dynamic TDM / DM / DOM spawn point |
| `bombplant` | Search & Destroy Bomb Site (`_a` / `_b`) |

If no markers exist in the `.nbt`, `mc2iw4x` automatically picks open walkable locations across the map.

---

## License

MIT — see [LICENSE](LICENSE).
