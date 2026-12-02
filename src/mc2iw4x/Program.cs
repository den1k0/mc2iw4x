using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Mc2Iw4x.Gui;
using Mc2Iw4x.Models;
using Mc2Iw4x.Nbt;
using Mc2Iw4x.Pipeline;

namespace Mc2Iw4x
{
    internal static class Program
    {
        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
                return 0;
            }

            if (!Console.IsOutputRedirected) AttachConsole(-1);
            return RunCli(args);
        }

        private static int RunCli(string[] args)
        {
            MapBuildConfig cfg = new MapBuildConfig
            {
                Iw4xDir = MapBuildConfig.DetectDefaultIw4xDir(),
                MinecraftJarPath = MapBuildConfig.DetectLatestMinecraftJar()
            };

            string mcFunctionPath = null;
            string nbtSearchDir = null;
            string worldDir = null;
            string worldDim = "Overworld";
            string chunksSpec = null;
            string yRangeSpec = null;

            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                Func<string> next = () => (i + 1 < args.Length) ? args[++i] : throw new ArgumentException("Missing value for " + a);

                switch (a.ToLowerInvariant())
                {
                    case "-h":
                    case "--help":
                        PrintUsage();
                        return 0;
                    case "--config":
                        cfg = MapBuildConfig.LoadJson(next());
                        break;
                    case "--map":
                        cfg.MapName = MapBuildConfig.SanitizeMapName(next());
                        break;
                    case "--name":
                        cfg.DisplayName = next();
                        break;
                    case "--iw4x":
                        cfg.Iw4xDir = next();
                        break;
                    case "--jar":
                        cfg.MinecraftJarPath = next();
                        break;
                    case "--template":
                        cfg.TemplateZone = next();
                        break;
                    case "--scale":
                        cfg.BlockScale = float.Parse(next());
                        break;
                    case "--biome":
                        cfg.BiomePreset = next();
                        break;
                    case "--weather":
                        cfg.ApplyWeatherPreset(next());
                        break;
                    case "--sky":
                        cfg.ApplySkyPreset(next());
                        break;
                    case "--allies":
                        cfg.AlliesChar = next();
                        break;
                    case "--axis":
                        cfg.AxisChar = next();
                        break;
                    case "--mcfunction":
                        mcFunctionPath = next();
                        break;
                    case "--nbt-dir":
                        nbtSearchDir = next();
                        break;
                    case "--world":
                        worldDir = next();
                        break;
                    case "--dim":
                        worldDim = next();
                        break;
                    case "--chunks":
                        chunksSpec = next();
                        break;
                    case "--yrange":
                        yRangeSpec = next();
                        break;
                    case "--nbt":
                        {
                            string spec = next();
                            int ox = 0, oy = 0, oz = 0;
                            string path = spec;
                            int at = spec.LastIndexOf('@');
                            if (at > 1)
                            {
                                path = spec.Substring(0, at);
                                string[] parts = spec.Substring(at + 1).Split(',');
                                if (parts.Length == 3) { ox = int.Parse(parts[0]); oy = int.Parse(parts[1]); oz = int.Parse(parts[2]); }
                            }
                            cfg.Placements.Add(new StructurePlacement { FilePath = path, OffsetX = ox, OffsetY = oy, OffsetZ = oz });
                            break;
                        }
                    case "--no-compile":
                        cfg.CompileWithZoneBuilder = false;
                        break;
                    case "--keep-temp":
                        cfg.CleanTempFiles = false;
                        break;
                    case "--mirror-x":
                        cfg.MirrorX = true;
                        break;
                    case "--no-redstone":
                        cfg.EnableRedstone = false;
                        break;
                    case "--no-cmdblocks":
                        cfg.EnableCommandBlocks = false;
                        break;
                    default:
                        if (a.EndsWith(".nbt", StringComparison.OrdinalIgnoreCase))
                            cfg.Placements.Add(new StructurePlacement { FilePath = a });
                        else
                        {
                            Console.Error.WriteLine("Unknown argument: " + a);
                            PrintUsage();
                            return 1;
                        }
                        break;
                }
            }

            if (!string.IsNullOrEmpty(mcFunctionPath))
            {
                var parsed = McFunctionParser.Parse(mcFunctionPath, nbtSearchDir ?? Path.GetDirectoryName(mcFunctionPath));
                cfg.Placements.AddRange(parsed);
            }

            if (!string.IsNullOrEmpty(worldDir))
            {
                if (!Directory.Exists(worldDir))
                {
                    Console.Error.WriteLine("[ERROR] Minecraft world directory not found: " + worldDir);
                    return 1;
                }
                if (string.IsNullOrEmpty(chunksSpec))
                {
                    Console.Error.WriteLine("[ERROR] --world requires --chunks <minX,minZ,maxX,maxZ>");
                    return 1;
                }
                string[] cp = chunksSpec.Split(',');
                if (cp.Length != 4)
                {
                    Console.Error.WriteLine("[ERROR] --chunks must be 4 comma-separated chunk coordinates: minX,minZ,maxX,maxZ");
                    return 1;
                }
                int cx0 = int.Parse(cp[0].Trim());
                int cz0 = int.Parse(cp[1].Trim());
                int cx1 = int.Parse(cp[2].Trim());
                int cz1 = int.Parse(cp[3].Trim());

                var dims = AnvilWorldReader.DiscoverDimensions(worldDir);
                if (dims.Count == 0)
                {
                    Console.Error.WriteLine("[ERROR] No Anvil region folders found inside world: " + worldDir);
                    return 1;
                }
                var dim = dims.Find(d => string.Equals(d.Label, worldDim, StringComparison.OrdinalIgnoreCase))
                       ?? dims.Find(d => d.Label.IndexOf(worldDim, StringComparison.OrdinalIgnoreCase) >= 0
                                      || (d.RegionDir != null && d.RegionDir.IndexOf(worldDim, StringComparison.OrdinalIgnoreCase) >= 0))
                       ?? dims[0];

                int minY = -64, maxY = 320;
                bool autoTrimY = true;
                if (!string.IsNullOrEmpty(yRangeSpec))
                {
                    string[] yp = yRangeSpec.Split(',');
                    if (yp.Length == 2)
                    {
                        minY = Math.Min(int.Parse(yp[0].Trim()), int.Parse(yp[1].Trim()));
                        maxY = Math.Max(int.Parse(yp[0].Trim()), int.Parse(yp[1].Trim()));
                        autoTrimY = false;
                    }
                }

                cfg.WorldSelection = new WorldRegionSelection
                {
                    WorldDir = worldDir,
                    WorldName = Path.GetFileName(worldDir.TrimEnd('\\', '/')),
                    RegionDir = dim.RegionDir,
                    EntitiesDir = dim.EntitiesDir,
                    DimensionLabel = dim.Label,
                    ChunkMinX = Math.Min(cx0, cx1),
                    ChunkMaxX = Math.Max(cx0, cx1),
                    ChunkMinZ = Math.Min(cz0, cz1),
                    ChunkMaxZ = Math.Max(cz0, cz1),
                    MinY = minY,
                    MaxY = maxY,
                    AutoTrimY = autoTrimY
                };
            }

            try
            {
                var pipeline = new MapPortPipeline();
                pipeline.Run(cfg, line => Console.WriteLine(line));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[ERROR] " + ex.Message);
                return 1;
            }
        }

        private static void PrintUsage()
        {
            Console.WriteLine(@"mc2iw4x - Minecraft NBT to IW4x Multiplayer Map Porter

Usage:
  mc2iw4x.exe                       Launch Windows Desktop GUI
  mc2iw4x.exe --config <file.json>  Build map from saved JSON preset
  mc2iw4x.exe [options]

Options:
  --map <mp_name>          Output IW4x map name (e.g. mp_vokzal)
  --name <display>         In-game display name
  --iw4x <dir>             Path to IW4x installation (auto-detected if omitted)
  --jar <client.jar>       Path to Minecraft client JAR (auto-detected if omitted)
  --template <zone>        Template IW4x map for world shaders (default: mp_penton)
  --nbt <file[@x,y,z]>     Add an .nbt structure piece with optional block offset (repeatable)
  --mcfunction <file>      Import multi-piece placements from a structure_block .mcfunction
  --nbt-dir <dir>          Directory containing .nbt files referenced by --mcfunction
  --world <save_dir>       Export chunks directly from a Minecraft Anvil world save folder
  --dim <name>             World dimension (default: Overworld; e.g. ""The Nether"", ""The End"")
  --chunks <x0,z0,x1,z1>   Inclusive chunk rectangle to export from --world
  --yrange <minY,maxY>     Optional explicit Y block range for --world (disables auto-trim)
  --scale <units>          IW4 units per Minecraft block (default: 36)
  --biome <preset>         Snowy Taiga | Plains | Forest | Desert | Jungle
  --weather <preset>       ""Snow (Derail)"" | ""Rain (Underpass)"" | ""Overcast Fog"" | ""Clear Day"" | ""Indoor / Dungeon"" | ""None (No FX/Fog)""
  --sky <preset|image>     ""Auto (From Weather)"" | ""Clear Blue Day (Bailout)"" | ""Stormy Dark (Gulag)"" | ""Sunset / Golden (Boneyard)"" | etc.
  --mirror-x               Mirror map horizontally along X axis
  --no-redstone            Disable interactive redstone (buttons, plates, doors, trapdoors, pistons)
  --no-cmdblocks           Disable command blocks (particles, playsound, /say, /setblock, levitation)
  --no-compile             Generate IW4x source files and .iwd without invoking ZoneBuilder
  --keep-temp              Keep temporary mods/<map>_src and userraw/dump folders after compile
");
        }
    }
}
