using System;
using System.IO;
using System.Threading;
using Mc2Iw4x.Geometry;
using Mc2Iw4x.Iw4x;
using Mc2Iw4x.Models;
using Mc2Iw4x.Nbt;
using Mc2Iw4x.Textures;

namespace Mc2Iw4x.Pipeline
{
    public sealed class MapPortPipeline
    {
        public void Run(MapBuildConfig cfg, Action<string> log, Action<int> progress = null, CancellationToken ct = default)
        {
            if (cfg == null) throw new ArgumentNullException(nameof(cfg));
            string mapName = MapBuildConfig.SanitizeMapName(cfg.MapName);
            cfg.MapName = mapName;

            if (cfg.Placements == null || cfg.Placements.Count == 0)
                throw new InvalidOperationException("No .nbt structure placements configured.");
            if (string.IsNullOrWhiteSpace(cfg.MinecraftJarPath) || !File.Exists(cfg.MinecraftJarPath))
                throw new FileNotFoundException("Minecraft client JAR not found.", cfg.MinecraftJarPath);
            if (string.IsNullOrWhiteSpace(cfg.Iw4xDir) || !Directory.Exists(cfg.Iw4xDir))
                throw new DirectoryNotFoundException("IW4x directory not found: " + cfg.Iw4xDir);

            if (cfg.CompileWithZoneBuilder && ZoneBuilderRunner.IsIw4xRunning())
                throw new InvalidOperationException("IW4x (iw4x.exe) is currently running. Close IW4x before compiling and installing fastfiles.");

            log?.Invoke($"=== Starting mc2iw4x build for '{mapName}' ===");
            progress?.Invoke(5);
            ct.ThrowIfCancellationRequested();

            // Step 1: Ensure complete template dumps exist (re-dump if missing or interrupted)
            string tplDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", cfg.TemplateZone);
            string tplSentinel = Path.Combine(tplDump, "materials", "wc", "sky_school.iw4x.json");
            if (!File.Exists(tplSentinel))
            {
                if (Directory.Exists(tplDump)) Directory.Delete(tplDump, true);
                log?.Invoke($"[1/6] Dumping template zone '{cfg.TemplateZone}'...");
                int rc = ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, "dumpzone " + cfg.TemplateZone, log, ct);
                if (rc != 0 || !Directory.Exists(tplDump))
                    throw new InvalidOperationException($"Failed to dump template zone '{cfg.TemplateZone}' (exit {rc}).");
            }
            // Dump mp_terminal once for clean ambient block sounds (lamp hum, computer fan, air vent, machinery)
            {
                string termDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_terminal");
                string termSentinel = Path.Combine(termDump, "loaded_sound", "amb_emitters", "emt_elec_buzz1.wav");
                if (!File.Exists(termSentinel))
                {
                    if (Directory.Exists(termDump)) Directory.Delete(termDump, true);
                    log?.Invoke("[1/6] Dumping 'mp_terminal' for ambient block sound assets...");
                    ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, "dumpzone mp_terminal", log, ct);
                }
            }
            if (cfg.EnableSnowFx)
            {
                string subbaseDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_subbase");
                string subbaseSentinel = Path.Combine(subbaseDump, "fx", "snow", "snow_light_mp_subbase.iw4x.json");
                if (!File.Exists(subbaseSentinel))
                {
                    if (Directory.Exists(subbaseDump)) Directory.Delete(subbaseDump, true);
                    log?.Invoke("[1/6] Dumping 'mp_subbase' for falling snow FX...");
                    int rc = ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, "dumpzone mp_subbase", log, ct);
                    if (rc != 0 || !Directory.Exists(subbaseDump))
                        throw new InvalidOperationException($"Failed to dump 'mp_subbase' for snow FX (exit {rc}).");
                }
            }
            if (cfg.EnableRainFx)
            {
                string underpassDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_underpass");
                string underpassSentinel = Path.Combine(underpassDump, "fx", "weather", "rain_mp_underpass.iw4x.json");
                if (!File.Exists(underpassSentinel))
                {
                    if (Directory.Exists(underpassDump)) Directory.Delete(underpassDump, true);
                    log?.Invoke("[1/6] Dumping 'mp_underpass' for rain ambient FX...");
                    int rc = ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, "dumpzone mp_underpass", log, ct);
                    if (rc != 0 || !Directory.Exists(underpassDump))
                        throw new InvalidOperationException($"Failed to dump 'mp_underpass' for rain FX (exit {rc}).");
                }
            }
            progress?.Invoke(20);
            ct.ThrowIfCancellationRequested();

            // Step 2: Load Minecraft textures from JAR
            log?.Invoke("[2/6] Loading Minecraft textures from JAR...");
            var texLoader = new MinecraftTextureLoader();
            texLoader.LoadFromJar(cfg.MinecraftJarPath, log);
            progress?.Invoke(32);
            ct.ThrowIfCancellationRequested();

            // Step 3: Load & assemble NBT structure placements
            log?.Invoke("[3/6] Reading and assembling Minecraft NBT structure(s)...");
            var vol = NbtReader.LoadPlacements(cfg.Placements, log);
            Iw4xMapWriter.DetectRequiredParticleZones(vol, out bool needDerailFx, out bool needUnderpassFx);
            if (needDerailFx)
            {
                string derailDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_derail");
                if (!File.Exists(Path.Combine(derailDump, "fx", "smoke", "room_smoke_200.iw4x.json")))
                {
                    if (Directory.Exists(derailDump)) Directory.Delete(derailDump, true);
                    log?.Invoke("[3/6] Dumping 'mp_derail' for command-block particle FX...");
                    ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, "dumpzone mp_derail", log, ct);
                }
            }
            if (needUnderpassFx)
            {
                string underpassDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_underpass");
                if (!File.Exists(Path.Combine(underpassDump, "fx", "misc", "drips_fast.iw4x.json")))
                {
                    if (Directory.Exists(underpassDump)) Directory.Delete(underpassDump, true);
                    log?.Invoke("[3/6] Dumping 'mp_underpass' for command-block particle FX...");
                    ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, "dumpzone mp_underpass", log, ct);
                }
            }
            progress?.Invoke(45);
            ct.ThrowIfCancellationRequested();

            // Step 4: Mesh 1:1 Minecraft blocks + build BSP collision
            log?.Invoke("[4/6] Meshing blocks and building collision BSP...");
            var catalog = new MaterialCatalog(texLoader, cfg, log);
            var mesher = new WorldMesher(vol, catalog, cfg);
            var mesh = mesher.Build(log);
            progress?.Invoke(65);
            ct.ThrowIfCancellationRequested();

            // Step 5: Write IW4x source files, .iwd, and .arena
            log?.Invoke("[5/6] Writing IW4x GfxWorld, ClipMap, scripts, .iwd, and .arena...");
            Iw4xMapWriter.WriteAll(cfg, vol, catalog, mesher, mesh, log);
            progress?.Invoke(80);
            ct.ThrowIfCancellationRequested();

            // Step 6: Compile & install fastfiles via ZoneBuilder
            if (cfg.CompileWithZoneBuilder)
            {
                log?.Invoke("[6/6] Compiling fastfiles via IW4x ZoneBuilder...");
                int rcMain = ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, $"set fs_game mods/{mapName}_src +buildzone {mapName}", log, ct);
                if (rcMain != 0) throw new InvalidOperationException($"ZoneBuilder failed compiling {mapName}.ff (exit {rcMain}).");

                int rcLoad = ZoneBuilderRunner.RunCommand(cfg.Iw4xDir, $"set fs_game mods/{mapName}_src +buildzone {mapName}_load", log, ct);
                if (rcLoad != 0) throw new InvalidOperationException($"ZoneBuilder failed compiling {mapName}_load.ff (exit {rcLoad}).");

                string outDir = Path.Combine(cfg.Iw4xDir, "zonebuilder_out");
                string userMapDir = Path.Combine(cfg.Iw4xDir, "usermaps", mapName);
                File.Copy(Path.Combine(outDir, mapName + ".ff"), Path.Combine(userMapDir, mapName + ".ff"), true);
                File.Copy(Path.Combine(outDir, mapName + "_load.ff"), Path.Combine(userMapDir, mapName + "_load.ff"), true);
                log?.Invoke($"Installed {mapName}.ff and {mapName}_load.ff into {userMapDir}");
            }
            else
            {
                log?.Invoke("[6/6] Skipping ZoneBuilder compilation (source-only mode).");
            }

            if (cfg.CleanTempFiles && cfg.CompileWithZoneBuilder)
            {
                log?.Invoke("Cleaning up temporary ZoneBuilder folders...");
                ZoneBuilderRunner.CleanupTempFiles(cfg.Iw4xDir, mapName, log);
            }

            progress?.Invoke(100);
            log?.Invoke($"=== SUCCESS! Launch IW4x and run: /map {mapName} ===");
        }
    }
}
