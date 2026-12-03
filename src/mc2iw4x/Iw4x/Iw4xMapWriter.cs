using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Mc2Iw4x.Geometry;
using Mc2Iw4x.Models;
using Mc2Iw4x.Textures;

namespace Mc2Iw4x.Iw4x
{
    public static class Iw4xMapWriter
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static void WriteAll(MapBuildConfig cfg, MinecraftWorldVolume vol, MaterialCatalog cat, WorldMesher mesher, MeshBuildResult mesh, Action<string> log = null)
        {
            if (mesh.ColBoxes.Count >= 65500)
                throw new InvalidOperationException($"Map has {mesh.ColBoxes.Count:N0} collision brushes, which exceeds IW4x's 65,535 ClipMap brush limit. Please select a smaller chunk region or tighter Y range.");
            if (mesh.AllVerts.Count > 2200000)
                throw new InvalidOperationException($"Map has {mesh.AllVerts.Count:N0} world vertices, which exceeds 32-bit IW4x ZoneBuilder memory limits (~2.2M verts). Please select a smaller chunk region or tighter Y range.");

            string mapName = MapBuildConfig.SanitizeMapName(cfg.MapName);
            string modSrc = Path.Combine(cfg.Iw4xDir, "mods", mapName + "_src");
            string zoneSource = Path.Combine(cfg.Iw4xDir, "zone_source");
            string userMapDir = Path.Combine(cfg.Iw4xDir, "usermaps", mapName);
            string dumpDir = Path.Combine(cfg.Iw4xDir, "userraw", "dump", cfg.TemplateZone);
            string subbaseDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_subbase");
            string underpassDump = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_underpass");
            bool isIndoor = cfg.WeatherPreset == "Indoor / Dungeon" || MinimapRenderer.DetectEnclosedRoof(vol);

            if (!Directory.Exists(dumpDir))
                throw new DirectoryNotFoundException($"Template zone dump not found: {dumpDir}");

            if (Directory.Exists(modSrc)) Directory.Delete(modSrc, true);
            foreach (var d in new[] { "clipmap","comworld","fx/mc","fx/snow","fx/weather","fx/misc","fxworld","gameworld","gfxworld","images","loaded_sound","mapents","materials/wc","maps/mp","maps/createfx","maps/createart","sounds","vision","techsets","techniques","vs","ps","decl" })
                Directory.CreateDirectory(Path.Combine(modSrc, d));
            Directory.CreateDirectory(zoneSource);
            Directory.CreateDirectory(userMapDir);

            // Helper to recursively copy stock FX + all referenced materials & sub-FX from a dumped stock zone
            Action<string, string[]> copyFxTree = (srcDump, rootFxList) =>
            {
                if (!Directory.Exists(srcDump)) return;
                foreach (var folder in new[] { "decl", "vs", "ps", "techniques", "techsets" })
                {
                    string src = Path.Combine(srcDump, folder), dst = Path.Combine(modSrc, folder);
                    if (Directory.Exists(src))
                        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                }
                string noEff = Path.Combine(srcDump, "fx", "misc", "no_effect.iw4x.json");
                if (File.Exists(noEff)) File.Copy(noEff, Path.Combine(modSrc, "fx", "misc", "no_effect.iw4x.json"), true);

                var fxQueue = new Queue<string>(rootFxList);
                var fxCopied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                while (fxQueue.Count > 0)
                {
                    string fxRel = fxQueue.Dequeue();
                    if (!fxCopied.Add(fxRel)) continue;
                    string srcFx = Path.Combine(srcDump, "fx", fxRel.Replace('/', Path.DirectorySeparatorChar) + ".iw4x.json");
                    if (!File.Exists(srcFx)) continue;
                    string dstFx = Path.Combine(modSrc, "fx", fxRel.Replace('/', Path.DirectorySeparatorChar) + ".iw4x.json");
                    Directory.CreateDirectory(Path.GetDirectoryName(dstFx));
                    File.Copy(srcFx, dstFx, true);

                    string txt = File.ReadAllText(srcFx);
                    foreach (Match m in Regex.Matches(txt, "\"([A-Za-z0-9_\\-/]+)\""))
                    {
                        string token = m.Groups[1].Value;
                        string matSrc = Path.Combine(srcDump, "materials", token.Replace('/', Path.DirectorySeparatorChar) + ".iw4x.json");
                        if (File.Exists(matSrc))
                        {
                            string matDst = Path.Combine(modSrc, "materials", token.Replace('/', Path.DirectorySeparatorChar) + ".iw4x.json");
                            Directory.CreateDirectory(Path.GetDirectoryName(matDst));
                            File.Copy(matSrc, matDst, true);
                        }
                        string subFx = Path.Combine(srcDump, "fx", token.Replace('/', Path.DirectorySeparatorChar) + ".iw4x.json");
                        if (File.Exists(subFx) && !fxCopied.Contains(token)) fxQueue.Enqueue(token);
                    }
                }
            };

            // Parse command blocks (/effect give ... levitation, /damage, /particle, /playsound, /say, /setblock)
            List<CmdLevZone> cmdLevZones; List<CmdDmgZone> cmdDmgZones;
            List<CmdParticleDef> cmdParticles; List<CmdPlaySoundDef> cmdSounds;
            List<CmdSayDef> cmdSays; List<CmdSetBlockDef> cmdSetBlocks;
            if (cfg.EnableCommandBlocks)
                ParseCommandBlocks(vol, mesher, mesh, out cmdLevZones, out cmdDmgZones, out cmdParticles, out cmdSounds, out cmdSays, out cmdSetBlocks);
            else
            {
                cmdLevZones = new List<CmdLevZone>(); cmdDmgZones = new List<CmdDmgZone>();
                cmdParticles = new List<CmdParticleDef>(); cmdSounds = new List<CmdPlaySoundDef>();
                cmdSays = new List<CmdSayDef>(); cmdSetBlocks = new List<CmdSetBlockDef>();
            }

            // 1. Copy GPU-outdoor-culled falling snow/rain FX shaders & effect_blend shaders for custom MC particles
            if (cfg.EnableSnowFx)
            {
                // Use ONLY outdoor-culled snow_light_mp_subbase (cloud_snowflake01_sort_outdoor) so snow NEVER clips indoors!
                copyFxTree(subbaseDump, new[] { "snow/snow_light_mp_subbase" });
            }
            if (cfg.EnableRainFx)
            {
                copyFxTree(underpassDump, new[] { "weather/rain_mp_underpass", "weather/rain_splash_lite_128x128" });
            }
            if (cmdParticles.Count > 0 && Directory.Exists(underpassDump))
            {
                // Copy effect_blend techset + shaders needed by custom Minecraft particle materials
                foreach (var folder in new[] { "decl", "vs", "ps", "techniques", "techsets" })
                {
                    string src = Path.Combine(underpassDump, folder), dst = Path.Combine(modSrc, folder);
                    if (Directory.Exists(src))
                        foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
                }
            }

            // Copy world shaders/techsets from template zone dump
            foreach (var folder in new[] { "decl", "vs", "ps", "techniques", "techsets" })
            {
                string src = Path.Combine(dumpDir, folder), dst = Path.Combine(modSrc, folder);
                if (Directory.Exists(src))
                    foreach (var f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            }

            // Generate custom authentic Minecraft particle FX + materials + .iwi sprite atlases BEFORE packing .iwd!
            if (cmdParticles.Count > 0)
            {
                MinecraftParticleFxBuilder.GenerateAll(cfg, cat, modSrc, cmdParticles, log);
            }

            // 2. Write speculars, minimap, loadscreen, and all packed .iwi files + .iwd
            {
                byte[] matte = new byte[16 * 16 * 4]; for (int i = 0; i < matte.Length; i += 4) { matte[i] = 20; matte[i + 1] = 20; matte[i + 2] = 20; matte[i + 3] = 20; }
                cat.IwiFiles[cat.SpecMatteName + ".iwi"] = IwiWriter.BuildIwiRGBA(16, 16, matte, false);
                byte[] glossy = new byte[16 * 16 * 4]; for (int i = 0; i < glossy.Length; i += 4) { glossy[i] = 140; glossy[i + 1] = 140; glossy[i + 2] = 145; glossy[i + 3] = 155; }
                cat.IwiFiles[cat.SpecGlossName + ".iwi"] = IwiWriter.BuildIwiRGBA(16, 16, glossy, false);
            }
            cat.IwiFiles["compass_map_" + mapName + ".iwi"] = IwiWriter.BuildIwiRGBA(512, 512, MinimapRenderer.Render(512, vol, cat, false), true);
            cat.IwiFiles["loadscreen_" + mapName + ".iwi"] = IwiWriter.BuildIwiRGBA(512, 512, MapPreviewRenderer.Render(512, vol, cat, cfg), true);

            foreach (var kv in cat.IwiFiles)
                File.WriteAllBytes(Path.Combine(modSrc, "images", kv.Key), kv.Value);

            string iwdPath = Path.Combine(userMapDir, mapName + ".iwd");
            if (File.Exists(iwdPath)) File.Delete(iwdPath);
            using (var zip = ZipFile.Open(iwdPath, ZipArchiveMode.Create))
                foreach (var kv in cat.IwiFiles)
                {
                    var e = zip.CreateEntry("images/" + kv.Key, CompressionLevel.Optimal);
                    using (var s = e.Open()) s.Write(kv.Value, 0, kv.Value.Length);
                }

            // Write lightmaps, reflection probes, and authentic 256x256 $outdoor roof heightmap
            // Disassembled particle_cloud_outdoor.hlsl: alpha = (particle_zNorm >= sample($outdoor, u, v)) ? a : 0.
            // Scans through multi-block-thick roofs, detects ANY indoor air cavity underneath, adds +1 block ceiling
            // margin + 1-block eave dilation so tall rain/snow streaks NEVER clip inside buildings!
            {
                int wxV = vol.WX, wyV = vol.WY, wzV = vol.WZ;
                var rawRoof = new int[wxV, wzV];
                Func<string, bool> isInteriorSpace = bn =>
                    MaterialCatalog.IsAirLike(bn) || MaterialCatalog.IsTorchOrSmall(bn) ||
                    MaterialCatalog.IsCarpet(bn) || MaterialCatalog.IsCrossPlant(bn) ||
                    MaterialCatalog.IsDoor(bn) || MaterialCatalog.IsSignOrBanner(bn) ||
                    MaterialCatalog.IsRail(bn) || bn == "minecraft:ladder";

                for (int mx = 0; mx < wxV; mx++)
                    for (int mz = 0; mz < wzV; mz++)
                    {
                        rawRoof[mx, mz] = -1;
                        int topRoof = -1;
                        for (int my = wyV - 1; my >= 2; my--)
                        {
                            string bn = vol.Blocks[mx, my, mz].Name;
                            if (isInteriorSpace(bn) || bn == "minecraft:barrier" || bn.EndsWith("_leaves") ||
                                (bn == "minecraft:snow" && vol.Blocks[mx, my, mz].Layers < 8)) continue;
                            topRoof = my;
                            break;
                        }
                        if (topRoof < 3) continue;
                        // Check if there is an interior playable cavity (>= 2 consecutive open blocks) anywhere beneath topRoof
                        int openRun = 0;
                        bool hasRoomBelow = false;
                        for (int my = topRoof - 1; my >= 1; my--)
                        {
                            if (isInteriorSpace(vol.Blocks[mx, my, mz].Name))
                            {
                                openRun++;
                                if (openRun >= 2) { hasRoomBelow = true; break; }
                            }
                            else openRun = 0;
                        }
                        if (hasRoomBelow) rawRoof[mx, mz] = topRoof + 1;
                    }

                // 1-block horizontal dilation so diagonal rain/snow streaks don't clip through walls/eaves
                var dilRoof = new int[wxV, wzV];
                for (int mx = 0; mx < wxV; mx++)
                    for (int mz = 0; mz < wzV; mz++)
                    {
                        int best = rawRoof[mx, mz];
                        for (int dx = -1; dx <= 1; dx++)
                            for (int dz = -1; dz <= 1; dz++)
                            {
                                int nx = mx + dx, nz = mz + dz;
                                if (nx >= 0 && nx < wxV && nz >= 0 && nz < wzV && rawRoof[nx, nz] > best)
                                    best = rawRoof[nx, nz];
                            }
                        dilRoof[mx, mz] = best;
                    }

                const int odSize = 256;
                byte[] outdoor = new byte[odSize * odSize];
                float zLo = mesh.BzMin - 64f, zHi = mesh.BzMax + 256f, zSpan = Math.Max(1f, zHi - zLo);
                for (int py = 0; py < odSize; py++)
                {
                    float v = (py + 0.5f) / odSize;
                    int mz = Math.Max(0, Math.Min(wzV - 1, wzV - 1 - (int)Math.Floor(v * wzV)));
                    for (int px = 0; px < odSize; px++)
                    {
                        float u = (px + 0.5f) / odSize;
                        int mx = (int)Math.Floor(u * wxV);
                        if (cfg.MirrorX) mx = wxV - 1 - mx;
                        mx = Math.Max(0, Math.Min(wxV - 1, mx));

                        int ry = dilRoof[mx, mz];
                        if (ry >= 0)
                        {
                            float zNorm = (mesher.MyToWz(ry) - zLo) / zSpan;
                            outdoor[py * odSize + px] = (byte)Math.Max(1, Math.Min(254, (int)Math.Round(zNorm * 255f)));
                        }
                        else
                        {
                            outdoor[py * odSize + px] = 0;
                        }
                    }
                }
                IwiWriter.WriteIw4xImage(Path.Combine(modSrc, "images", "$outdoor.iw4xImage"), 3, 1, 1, odSize, odSize, 1, 0x32, outdoor);
                byte[] lmPri = new byte[64 * 64]; for (int i = 0; i < lmPri.Length; i++) lmPri[i] = 188;
                IwiWriter.WriteIw4xImage(Path.Combine(modSrc, "images", "lightmap0_primary.iw4xImage"), 3, 1, 2, 64, 64, 1, 0x32, lmPri);
                byte[] lmSec = new byte[64 * 64 * 4]; for (int i = 0; i < lmSec.Length; i += 4) { lmSec[i] = 192; lmSec[i + 1] = 190; lmSec[i + 2] = 188; lmSec[i + 3] = 255; }
                IwiWriter.WriteIw4xImage(Path.Combine(modSrc, "images", "lightmap0_secondary.iw4xImage"), 3, 1, 2, 64, 64, 1, 0x15, lmSec);
                byte[] cube = IwiWriter.GenerateProceduralCubemap64(cfg.EnableSnowFx || cfg.BiomePreset == "Snowy Taiga", isIndoor);
                IwiWriter.WriteIw4xImage(Path.Combine(modSrc, "images", "reflection_probe0.iw4xImage"), 5, 1, 1, 64, 64, 1, 0x15, cube);
                IwiWriter.WriteIw4xImage(Path.Combine(modSrc, "images", "reflection_probe1.iw4xImage"), 5, 1, 1, 64, 64, 1, 0x15, cube);
            }

            // 3. Write Material JSONs from template zone
            string matSmpTpl = File.ReadAllText(Path.Combine(dumpDir, "materials", "wc", "ch_trim_stainlessteel_1_wet.iw4x.json"));
            string matTransTpl = File.ReadAllText(Path.Combine(dumpDir, "materials", "wc", "mtl_glass_clear_test.iw4x.json"));
            string skyTpl = File.ReadAllText(Path.Combine(dumpDir, "materials", "wc", "sky_school.iw4x.json"));
            string uiTplPath = Path.Combine(dumpDir, "materials", "compass_map_" + cfg.TemplateZone + ".iw4x.json");
            if (!File.Exists(uiTplPath))
                uiTplPath = Directory.GetFiles(Path.Combine(dumpDir, "materials"), "compass_map_*.iw4x.json").First();
            string uiTpl = File.ReadAllText(uiTplPath);
            string uiTplMatName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(uiTplPath));

            Func<int, string> surfBits = st =>
            {
                char[] c = new char[32]; for (int i = 0; i < 32; i++) c[i] = '0';
                if (st >= 1 && st <= 31) c[31 - (st - 1)] = '1';
                return new string(c);
            };

            var usedMatIds = new HashSet<int>();
            foreach (var fs in mesh.Surfaces) usedMatIds.Add(fs.MatIdx);

            foreach (int mid in usedMatIds)
            {
                var md = cat.Materials[mid];
                if (md.IsSky)
                {
                    string skyFile = Path.Combine(modSrc, "materials", "wc", md.MatName.Substring(3) + ".iw4x.json");
                    File.WriteAllText(skyFile, skyTpl.Replace("\"wc/sky_school\"", "\"" + md.MatName + "\"").Replace("\"sp_school_ft\"", "\"" + cfg.SkyImage + "\""), Encoding.ASCII);
                    continue;
                }
                string spec = md.IsGlossy ? cat.SpecGlossName : cat.SpecMatteName;
                string env = md.IsGlossy ? "0.06, 0.45, 3.5, 1.2" : "0.01, 0.06, 1.5, 1.0";
                string json;
                if (md.IsTransparent)
                {
                    json = matTransTpl
                        .Replace("\"wc/mtl_glass_clear_test\"", "\"" + md.MatName + "\"")
                        .Replace("\"transparent_dirty_test\"", "\"" + md.ImageName + "\"")
                        .Replace("\"~white_dirty-rgbl-11\"", "\"" + spec + "\"")
                        .Replace("0.3499999940395355, 0.800000011920929, 7.0, 1.375", env)
                        .Replace("\"00000000000000000000000100000000\"", "\"" + surfBits(md.SurfType) + "\"");
                    if (md.IsDoubleSided) json = json.Replace("\"cullFace\": \"back\"", "\"cullFace\": \"none\"");
                    if (md.IsCutout)
                    {
                        int splitIdx = json.IndexOf("\"blendOpAlpha\": 0");
                        if (splitIdx > 0)
                        {
                            string head = json.Substring(0, splitIdx)
                                .Replace("\"alphaTest\": \">0\"", "\"alphaTest\": \">=128\"")
                                .Replace("\"depthWrite\": false", "\"depthWrite\": true")
                                .Replace("\"blendOpRgb\": 1", "\"blendOpRgb\": 0")
                                .Replace("\"blendOpAlpha\": 1", "\"blendOpAlpha\": 0")
                                .Replace("\"srcBlendRgb\": 5", "\"srcBlendRgb\": 2")
                                .Replace("\"dstBlendRgb\": 6", "\"dstBlendRgb\": 1");
                            string tail = json.Substring(splitIdx).Replace("\"alphaTest\": \">0\"", "\"alphaTest\": \">=128\"");
                            json = head + tail;
                        }
                    }
                    else
                    {
                        // Match native MW2 com_glass_clear: b0c0s0 pixel shader premultiplies rgb*a so keep srcBlendRgb=2 (ONE)
                        // with dstBlendRgb=6 (INVSRCALPHA), gammaWrite=true for true sRGB blending, and clean alpha pass!
                        json = json.Replace("\"gammaWrite\": false", "\"gammaWrite\": true");
                        int sIdx1 = json.IndexOf("\"srcBlendRgb\": 2,");
                        if (sIdx1 > 0)
                        {
                            // In stateBitsTable[1], switch blendOpAlpha=1, srcBlendAlpha=8, dstBlendAlpha=2 -> 0, 2, 1 (native MW2 glass)
                            int bStart = json.LastIndexOf('{', sIdx1);
                            int bEnd = json.IndexOf('}', sIdx1);
                            if (bStart > 0 && bEnd > bStart)
                            {
                                string blk = json.Substring(bStart, bEnd - bStart)
                                    .Replace("\"blendOpAlpha\": 1", "\"blendOpAlpha\": 0")
                                    .Replace("\"dstBlendAlpha\": 2", "\"dstBlendAlpha\": 1")
                                    .Replace("\"srcBlendAlpha\": 8", "\"srcBlendAlpha\": 2");
                                json = json.Substring(0, bStart) + blk + json.Substring(bEnd);
                            }
                        }
                    }
                }
                else
                {
                    json = matSmpTpl
                        .Replace("\"wc/ch_trim_stainlessteel_1_wet\"", "\"" + md.MatName + "\"")
                        .Replace("\"ch_trim_stainlessteel_1_col\"", "\"" + md.ImageName + "\"")
                        .Replace("\"~$white-rgbl\"", "\"" + spec + "\"")
                        .Replace("0.07000000029802322, 0.4000000059604645, 7.0, 1.375", env)
                        .Replace("\"00000000000000000001000000000000\"", "\"" + surfBits(md.SurfType) + "\"");
                }
                File.WriteAllText(Path.Combine(modSrc, "materials", "wc", md.ImageName + ".iw4x.json"), json, Encoding.ASCII);
            }

            File.WriteAllText(Path.Combine(modSrc, "materials", "compass_map_" + mapName + ".iw4x.json"),
                uiTpl.Replace("\"" + uiTplMatName + "\"", "\"compass_map_" + mapName + "\"").Replace("\"default\"", "\"compass_map_" + mapName + "\""), Encoding.ASCII);
            File.WriteAllText(Path.Combine(modSrc, "materials", "$levelbriefing.iw4x.json"),
                uiTpl.Replace("\"" + uiTplMatName + "\"", "\"$levelbriefing\"").Replace("\"default\"", "\"loadscreen_" + mapName + "\""), Encoding.ASCII);

            // 4. Spawns, SnD Bomb Sites A & B, Care Package (*1..*6) & MapEnts
            WriteEntitiesAndSubmodels(cfg, vol, mesher, mesh, modSrc, mapName, isIndoor, log);

            // 5. fxworld, gameworld, comworld
            string bspPath = $"maps/mp/{mapName}.d3dbsp";
            File.WriteAllText(Path.Combine(modSrc, "fxworld", mapName + ".iw4x.json"),
                $"{{\"version\":1,\"name\":\"{bspPath}\",\"glassSys\":{{\"time\":0,\"prevTime\":0,\"defCount\":0,\"pieceLimit\":0,\"pieceWordCount\":0,\"initPieceCount\":0,\"cellCount\":0,\"activePieceCount\":0,\"firstFreePiece\":65535,\"geoDataLimit\":0,\"geoDataCount\":0,\"initGeoDataCount\":0,\"defs\":[],\"initPieceStates\":[],\"initGeoData\":[]}}}}", Encoding.ASCII);
            File.WriteAllText(Path.Combine(modSrc, "gameworld", mapName + ".iw4x.json"),
                $"{{\"version\":1,\"name\":\"{bspPath}\",\"glassData\":{{\"glassPieces\":[],\"damageToWeaken\":0,\"damageToDestroy\":0,\"glassNames\":[]}}}}", Encoding.ASCII);

            var sunDir = new Vec3(-0.62f, 0.48f, 0.62f).Normalized();
            using (var fs = File.Create(Path.Combine(modSrc, "comworld", mapName + ".iw4xComWorld")))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("IW4xComW")); bw.Write((uint)0);
                bw.Write((uint)1); bw.Write((int)1); bw.Write((uint)2); bw.Write((uint)1);
                bw.Write(Encoding.ASCII.GetBytes(bspPath + "\0")); bw.Write(new byte[68]);
                byte[] sun = new byte[68]; sun[0] = 1;
                float sunScale = isIndoor ? 0.42f : 0.90f;
                Buffer.BlockCopy(BitConverter.GetBytes(1.0f * sunScale), 0, sun, 4, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(0.98f * sunScale), 0, sun, 8, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(0.94f * sunScale), 0, sun, 12, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(sunDir.X), 0, sun, 16, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(sunDir.Y), 0, sun, 20, 4);
                Buffer.BlockCopy(BitConverter.GetBytes(sunDir.Z), 0, sun, 24, 4);
                bw.Write(sun);
            }

            // 6. Write ClipMap JSON & GfxWorld binary
            WriteClipMapAndGfxWorld(mapName, bspPath, cat, mesher, mesh, modSrc, isIndoor);

            // 7. Write 3D block sounds, 20Hz Minecraft command-block /playsound loops, redstone sounds, GSC scripts, Vision, Zone CSVs, and Arena
            var customSounds = WriteBlockSounds(cfg, mesh, modSrc);
            if (cmdSounds.Count > 0)
            {
                var cmdSndAliases = MinecraftSoundBuilder.GenerateAll(cfg, modSrc, cmdSounds, mesh.SoundEmitters, log);
                customSounds.AddRange(cmdSndAliases);
            }
            if (mesh.DynSubmodels.Count > 0)
            {
                var rsSndAliases = MinecraftSoundBuilder.GenerateRedstoneSounds(cfg, modSrc, log);
                customSounds.AddRange(rsSndAliases);
            }
            WriteScriptsAndMetadata(cfg, vol, mesher, mesh, mapName, modSrc, zoneSource, userMapDir, customSounds, cmdLevZones, cmdDmgZones, cmdParticles, cmdSounds, cmdSays, cmdSetBlocks);

            log?.Invoke($"Wrote IW4x source files: {usedMatIds.Count} active materials, {cat.IwiFiles.Count} .iwi textures packed in {mapName}.iwd | Lighting={(isIndoor ? "Indoor" : "Outdoor")}, LavaZones={mesh.LavaBoxes.Count}, WaterZones={mesh.WaterBoxes.Count}, SoundEmitters={mesh.SoundEmitters.Count}, LevZones={cmdLevZones.Count}, CmdParticles={cmdParticles.Count}, CmdSounds={cmdSounds.Count}, CmdSays={cmdSays.Count}, CmdSetBlocks={cmdSetBlocks.Count}, RedstoneSubs={mesh.DynSubmodels.Count}");
        }

        private static readonly Vec3[] SubHalfSizes = {
            new Vec3(56, 56, 40),
            new Vec3(92, 92, 56),
            new Vec3(92, 92, 56),
            new Vec3(92, 92, 56),
            new Vec3(92, 92, 56),
            new Vec3(24, 24, 24),
            new Vec3(144, 144, 64)
        };
        private static readonly int[] SubContents = { 134217729, 134217729, 134217729, 134217729, 134217729, 1, 134217729 };
        private static int _staticBrushCount;
        private static int[] _subLbnIndices;

        private static void WriteEntitiesAndSubmodels(MapBuildConfig cfg, MinecraftWorldVolume vol, WorldMesher mesher, MeshBuildResult mesh, string modSrc, string mapName, bool isIndoor, Action<string> log)
        {
            int WX = vol.WX, WY = vol.WY, WZ = vol.WZ;
            var world = vol.Blocks;

            Func<float, float, float, bool> isFreeSpawn = (mx, my, mz) =>
            {
                int iy = (int)Math.Floor(my);
                if (iy < 1 || iy >= WY - 3) return false;
                float[] ds = { -0.45f, 0.0f, 0.45f };
                foreach (float dx in ds) foreach (float dz in ds)
                {
                    int ix = (int)Math.Floor(mx + dx), iz = (int)Math.Floor(mz + dz);
                    if (ix < 1 || ix >= WX - 1 || iz < 1 || iz >= WZ - 1) return false;
                    for (int dy = 0; dy <= 2; dy++)
                    {
                        string bn = world[ix, iy + dy, iz].Name;
                        if (bn == "minecraft:barrier") return false;
                        if (!MaterialCatalog.IsAirLike(bn) && bn != "minecraft:snow" && !MaterialCatalog.IsCarpet(bn) && !MaterialCatalog.IsRail(bn) && !MaterialCatalog.IsDoor(bn) && !MaterialCatalog.IsCrossPlant(bn) && !MaterialCatalog.IsTorchOrSmall(bn))
                            return false;
                    }
                }
                // Check solid ground below
                int gx = Math.Max(0, Math.Min(WX - 1, (int)Math.Floor(mx)));
                int gz = Math.Max(0, Math.Min(WZ - 1, (int)Math.Floor(mz)));
                string below = world[gx, iy - 1, gz].Name;
                return !MaterialCatalog.IsAirLike(below) && below != "minecraft:water";
            };

            Func<float, float, NbtMarker> findWalkableNear = (tx, tz) =>
            {
                for (int rad = 0; rad < Math.Max(WX, WZ); rad += 2)
                    for (int dx = -rad; dx <= rad; dx += Math.Max(1, rad))
                        for (int dz = -rad; dz <= rad; dz += Math.Max(1, rad))
                        {
                            int ix = (int)Math.Round(tx) + dx, iz = (int)Math.Round(tz) + dz;
                            if (ix < 2 || ix >= WX - 2 || iz < 2 || iz >= WZ - 2) continue;
                            for (int iy = WY - 4; iy >= 1; iy--)
                                if (isFreeSpawn(ix + 0.5f, iy, iz + 0.5f))
                                    return new NbtMarker { Mx = ix + 0.5f, My = iy, Mz = iz + 0.5f };
                        }
                return new NbtMarker { Mx = WX * 0.5f, My = Math.Min(WY - 3, 6), Mz = WZ * 0.5f };
            };

            NbtMarker defAnchor = null, atkAnchor = null;
            var nbtSpawns = new List<NbtMarker>();
            var bombPlants = new List<NbtMarker>();
            var hardpoints = new List<NbtMarker>();
            foreach (var mk in vol.Markers)
            {
                if ((!string.IsNullOrEmpty(cfg.DefenderMarkerTag) && mk.Tag.Equals(cfg.DefenderMarkerTag, StringComparison.OrdinalIgnoreCase)) ||
                    mk.Tag.Equals("ctspawn", StringComparison.OrdinalIgnoreCase)) defAnchor = mk;
                else if ((!string.IsNullOrEmpty(cfg.AttackerMarkerTag) && mk.Tag.Equals(cfg.AttackerMarkerTag, StringComparison.OrdinalIgnoreCase)) ||
                    mk.Tag.Equals("tspawn", StringComparison.OrdinalIgnoreCase)) atkAnchor = mk;
                else if (!string.IsNullOrEmpty(cfg.DynamicSpawnMarkerTag) && mk.Tag.Equals(cfg.DynamicSpawnMarkerTag, StringComparison.OrdinalIgnoreCase)) nbtSpawns.Add(mk);
                else if (!string.IsNullOrEmpty(cfg.BombSiteMarkerTag) && mk.Tag.Equals(cfg.BombSiteMarkerTag, StringComparison.OrdinalIgnoreCase)) bombPlants.Add(mk);
                else if (!string.IsNullOrEmpty(cfg.HardpointMarkerTag) && mk.Tag.Equals(cfg.HardpointMarkerTag, StringComparison.OrdinalIgnoreCase)) hardpoints.Add(mk);
            }

            if (defAnchor == null) defAnchor = findWalkableNear(WX * 0.15f, WZ * 0.5f);
            if (atkAnchor == null) atkAnchor = findWalkableNear(WX * 0.85f, WZ * 0.5f);

            // Select 3 Domination flags (A near Allies, C near Axis, B near midpoint) from hardpoint markers
            Func<NbtMarker, NbtMarker, float> dist2D = (a, b) =>
            {
                float dx = a.Mx - b.Mx, dz = a.Mz - b.Mz;
                return dx * dx + dz * dz;
            };
            NbtMarker domA, domB, domC;
            if (hardpoints.Count >= 3)
            {
                domA = hardpoints.OrderBy(h => dist2D(h, defAnchor)).First();
                domC = hardpoints.Where(h => h != domA).OrderBy(h => dist2D(h, atkAnchor)).First();
                var midAC = new NbtMarker { Mx = (domA.Mx + domC.Mx) * 0.5f, My = (domA.My + domC.My) * 0.5f, Mz = (domA.Mz + domC.Mz) * 0.5f };
                domB = hardpoints.Where(h => h != domA && h != domC).OrderBy(h => dist2D(h, midAC)).First();
            }
            else
            {
                domA = hardpoints.Count > 0 ? hardpoints[0] : findWalkableNear(WX * 0.25f, WZ * 0.5f);
                domB = hardpoints.Count > 1 ? hardpoints[1] : findWalkableNear(WX * 0.50f, WZ * 0.5f);
                domC = findWalkableNear(WX * 0.75f, WZ * 0.5f);
            }

            var ents = new StringBuilder();
            string wsAmbient = isIndoor ? "0.10" : "0.14";
            string wsSunlight = isIndoor ? "0.52" : "0.80";
            string wsDiff = isIndoor ? "0.38" : "0.42";
            ents.AppendLine($"{{\n\"classname\" \"worldspawn\"\n\"ambient\" \"{wsAmbient}\"\n\"diffusefraction\" \"{wsDiff}\"\n\"suncolor\" \"0.95 0.94 0.92\"\n\"sundiffusecolor\" \"0.82 0.86 0.92\"\n\"sundirection\" \"-46 142 0\"\n\"sunlight\" \"{wsSunlight}\"\n\"_color\" \"0.90 0.92 0.96\"\n}}");
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"mp_global_intermission\"\n\"origin\" \"{0} {1} {2}\"\n\"angles\" \"26 -30 0\"\n}}", (int)mesher.MxToWx(WX * 0.25f), (int)mesher.MzToWy(WZ * 0.25f), (int)mesher.MyToWz(Math.Min(WY - 1, WY * 0.8f))));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_origin\"\n\"targetname\" \"minimap_corner\"\n\"origin\" \"{0} {1} 0\"\n}}", (int)mesh.BxMin, (int)mesh.ByMin));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_origin\"\n\"targetname\" \"minimap_corner\"\n\"origin\" \"{0} {1} 0\"\n}}", (int)mesh.BxMax, (int)mesh.ByMax));

            Action<string, float, float, float, int> emitSpawn = (cls, mx, my, mz, yaw) =>
                ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"{0}\"\n\"origin\" \"{1} {2} {3}\"\n\"angles\" \"0 {4} 0\"\n}}",
                    cls, (int)Math.Round(mesher.MxToWx(mx)), (int)Math.Round(mesher.MzToWy(mz)), (int)Math.Round(mesher.MyToWz(my)) + 16, yaw));

            int defYaw = (int)Math.Round(Math.Atan2(mesher.MzToWy(atkAnchor.Mz) - mesher.MzToWy(defAnchor.Mz), mesher.MxToWx(atkAnchor.Mx) - mesher.MxToWx(defAnchor.Mx)) * 180.0 / Math.PI);
            if (defYaw < 0) defYaw += 360;
            int atkYaw = (defYaw + 180) % 360;
            float[,] offsets = { {0,0}, {1.6f,0}, {-1.6f,0}, {0,1.6f}, {0,-1.6f}, {1.6f,1.6f}, {-1.6f,-1.6f}, {1.6f,-1.6f}, {-1.6f,1.6f}, {3.0f,0}, {0,3.0f}, {0,-3.0f}, {3.0f,1.6f}, {3.0f,-1.6f}, {4.5f,0}, {4.5f,1.6f}, {4.5f,-1.6f}, {2.5f,3.0f}, {2.5f,-3.0f} };

            int defCount = 0;
            for (int i = 0; i < offsets.GetLength(0) && defCount < 6; i++)
            {
                float sx = defAnchor.Mx + offsets[i, 0], sz = defAnchor.Mz + offsets[i, 1];
                if (isFreeSpawn(sx, defAnchor.My, sz) || (i == 0 && defCount == 0))
                {
                    emitSpawn("mp_tdm_spawn_allies_start", sx, defAnchor.My, sz, defYaw);
                    emitSpawn("mp_dom_spawn_allies_start", sx, defAnchor.My, sz, defYaw);
                    emitSpawn("mp_sd_spawn_defender", sx, defAnchor.My, sz, defYaw);
                    defCount++;
                }
            }
            int atkCount = 0;
            for (int i = 0; i < offsets.GetLength(0) && atkCount < 6; i++)
            {
                float sx = atkAnchor.Mx + offsets[i, 0], sz = atkAnchor.Mz + offsets[i, 1];
                if (isFreeSpawn(sx, atkAnchor.My, sz) || (i == 0 && atkCount == 0))
                {
                    emitSpawn("mp_tdm_spawn_axis_start", sx, atkAnchor.My, sz, atkYaw);
                    emitSpawn("mp_dom_spawn_axis_start", sx, atkAnchor.My, sz, atkYaw);
                    emitSpawn("mp_sd_spawn_attacker", sx, atkAnchor.My, sz, atkYaw);
                    atkCount++;
                }
            }

            // If no dynamic spawn markers exist, auto-sample a grid of walkable points
            if (nbtSpawns.Count < 4)
            {
                int stepX = Math.Max(6, WX / 5), stepZ = Math.Max(6, WZ / 5);
                for (int gx = stepX; gx < WX - 3; gx += stepX)
                    for (int gz = stepZ; gz < WZ - 3; gz += stepZ)
                        for (int gy = WY - 4; gy >= 1; gy--)
                            if (isFreeSpawn(gx + 0.5f, gy, gz + 0.5f))
                            {
                                nbtSpawns.Add(new NbtMarker { Mx = gx + 0.5f, My = gy, Mz = gz + 0.5f });
                                break;
                            }
            }

            var dynList = new List<NbtMarker> { defAnchor, atkAnchor };
            dynList.AddRange(nbtSpawns);
            float[,] nudges = { {0,0}, {0.6f,0}, {-0.6f,0}, {0,0.6f}, {0,-0.6f}, {1.2f,0}, {-1.2f,0}, {0,1.2f}, {0,-1.2f} };
            foreach (var mk in dynList)
            {
                float sx = mk.Mx, sz = mk.Mz; bool ok = false;
                for (int ni = 0; ni < nudges.GetLength(0); ni++)
                    if (isFreeSpawn(mk.Mx + nudges[ni, 0], mk.My, mk.Mz + nudges[ni, 1])) { sx = mk.Mx + nudges[ni, 0]; sz = mk.Mz + nudges[ni, 1]; ok = true; break; }
                if (!ok) continue;
                int yaw = (int)Math.Round(Math.Atan2(mesher.MzToWy(WZ * 0.5f) - mesher.MzToWy(sz), mesher.MxToWx(WX * 0.5f) - mesher.MxToWx(sx)) * 180.0 / Math.PI);
                if (yaw < 0) yaw += 360;
                emitSpawn("mp_tdm_spawn", sx, mk.My, sz, yaw);
                emitSpawn("mp_dm_spawn", sx, mk.My, sz, yaw);
                float dA = dist2D(mk, domA), dB = dist2D(mk, domB), dC = dist2D(mk, domC);
                string nearFlag = (dA <= dB && dA <= dC) ? "flag1" : (dB <= dC ? "flag2" : "flag3");
                ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"mp_dom_spawn\"\n\"script_linkto\" \"{4}\"\n\"origin\" \"{0} {1} {2}\"\n\"angles\" \"0 {3} 0\"\n}}",
                    (int)Math.Round(mesher.MxToWx(sx)), (int)Math.Round(mesher.MzToWy(sz)), (int)Math.Round(mesher.MyToWz(mk.My)) + 16, yaw, nearFlag));
            }

            // Domination flags (_a, _b, _c) & descriptors (flag1, flag2, flag3) from hardpoint markers
            var domFlags = new[] { (domA, "_a", "flag1", "flag2 flag3"), (domB, "_b", "flag2", "flag1 flag3"), (domC, "_c", "flag3", "flag1 flag2") };
            foreach (var df in domFlags)
            {
                int fx = (int)Math.Round(mesher.MxToWx(df.Item1.Mx)), fy = (int)Math.Round(mesher.MzToWy(df.Item1.Mz)), fz = (int)Math.Round(mesher.MyToWz(df.Item1.My));
                ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"trigger_radius\"\n\"targetname\" \"flag_primary\"\n\"script_gameobjectname\" \"dom onslaught\"\n\"script_label\" \"{3}\"\n\"radius\" \"160\"\n\"height\" \"128\"\n\"origin\" \"{0} {1} {2}\"\n}}", fx, fy, fz, df.Item2));
                ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_origin\"\n\"targetname\" \"flag_descriptor\"\n\"script_linkname\" \"{3}\"\n\"script_linkto\" \"{4}\"\n\"origin\" \"{0} {1} {2}\"\n}}", fx, fy, fz + 64, df.Item3, df.Item4));
            }

            // Headquarters (koth) hardpoints & radio capture triggers from hardpoint markers
            var hqList = hardpoints.Count > 0 ? hardpoints : new List<NbtMarker> { domA, domB, domC };
            int hqCount = Math.Min(8, hqList.Count);
            for (int hi = 0; hi < hqCount; hi++)
            {
                var hp = hqList[hi];
                int hx = (int)Math.Round(mesher.MxToWx(hp.Mx)), hy = (int)Math.Round(mesher.MzToWy(hp.Mz)), hz = (int)Math.Round(mesher.MyToWz(hp.My));
                ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_model\"\n\"targetname\" \"hq_hardpoint\"\n\"target\" \"hq_vis_{3}\"\n\"script_gameobjectname\" \"hq\"\n\"model\" \"prop_suitcase_bomb\"\n\"origin\" \"{0} {1} {2}\"\n\"angles\" \"0 0 0\"\n}}", hx, hy, hz + 4, hi));
                ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_origin\"\n\"targetname\" \"hq_vis_{3}\"\n\"script_gameobjectname\" \"hq\"\n\"origin\" \"{0} {1} {2}\"\n}}", hx, hy, hz + 4, hi));
                ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"trigger_multiple\"\n\"targetname\" \"radiotrigger\"\n\"origin\" \"{0} {1} {2}\"\n\"model\" \"*7\"\n}}", hx, hy, hz + 48));
            }

            NbtMarker bpA, bpB;
            if (bombPlants.Count >= 2)
            {
                Func<string[], (bool isA, bool isB)> classifyLines = (lines) =>
                {
                    if (lines == null) return (false, false);
                    bool foundA = false, foundB = false;
                    var joinedSb = new StringBuilder();
                    foreach (var raw in lines)
                    {
                        if (string.IsNullOrWhiteSpace(raw)) continue;
                        string s = raw.Trim().ToUpperInvariant();
                        if (joinedSb.Length > 0) joinedSb.Append(' ');
                        joinedSb.Append(s);
                        string stripped = Regex.Replace(s, @"[\[\]\(\)<>\-=|*#:\s]+", "");
                        if (stripped == "A") foundA = true;
                        else if (stripped == "B") foundB = true;
                    }
                    string joined = joinedSb.ToString();
                    if (!foundA && Regex.IsMatch(joined, @"\b(?:BOMBSITE|SITE|BOMB|PLANT)\s*A\b")) foundA = true;
                    if (!foundB && Regex.IsMatch(joined, @"\b(?:BOMBSITE|SITE|BOMB|PLANT)\s*B\b")) foundB = true;
                    if (foundA && foundB) return (false, false);
                    return (foundA, foundB);
                };

                Func<NbtMarker, (float scA, float scB)> scoreBombSigns = (bp) =>
                {
                    float scA = 0f, scB = 0f;
                    const float maxR2 = 100f; // 10 blocks radius
                    if (vol.SignDataMap != null)
                    {
                        foreach (var kv in vol.SignDataMap)
                        {
                            int sz = kv.Key % WZ;
                            int tmp = kv.Key / WZ;
                            int sy = tmp % WY;
                            int sx = tmp / WY;
                            float dx = (sx + 0.5f) - bp.Mx;
                            float dy = (sy + 0.5f) - bp.My;
                            float dz = (sz + 0.5f) - bp.Mz;
                            float d2 = dx * dx + dy * dy + dz * dz;
                            if (d2 > maxR2) continue;
                            float w = 1f / Math.Max(0.25f, d2);
                            var cf = classifyLines(kv.Value.FrontLines);
                            var cb = classifyLines(kv.Value.BackLines);
                            if (cf.isA || cb.isA) scA += w;
                            if (cf.isB || cb.isB) scB += w;
                        }
                    }
                    if (vol.TextDisplays != null)
                    {
                        foreach (var td in vol.TextDisplays)
                        {
                            if (string.IsNullOrWhiteSpace(td.Text)) continue;
                            float dx = td.X - bp.Mx;
                            float dy = td.Y - bp.My;
                            float dz = td.Z - bp.Mz;
                            float d2 = dx * dx + dy * dy + dz * dz;
                            if (d2 > maxR2) continue;
                            float w = 1f / Math.Max(0.25f, d2);
                            var ct = classifyLines(td.Text.Split('\n'));
                            if (ct.isA) scA += w;
                            if (ct.isB) scB += w;
                        }
                    }
                    return (scA, scB);
                };

                var s0 = scoreBombSigns(bombPlants[0]);
                var s1 = scoreBombSigns(bombPlants[1]);
                float net0 = s0.scA - s0.scB;
                float net1 = s1.scA - s1.scB;
                if (net0 > net1 + 1e-4f)
                {
                    bpA = bombPlants[0];
                    bpB = bombPlants[1];
                    log?.Invoke($"Matched bombsites from nearby signs: Site A=({bpA.Mx:F1},{bpA.My:F1},{bpA.Mz:F1}) [A={s0.scA:F2},B={s0.scB:F2}], Site B=({bpB.Mx:F1},{bpB.My:F1},{bpB.Mz:F1}) [A={s1.scA:F2},B={s1.scB:F2}]");
                }
                else if (net1 > net0 + 1e-4f)
                {
                    bpA = bombPlants[1];
                    bpB = bombPlants[0];
                    log?.Invoke($"Matched bombsites from nearby signs: Site A=({bpA.Mx:F1},{bpA.My:F1},{bpA.Mz:F1}) [A={s1.scA:F2},B={s1.scB:F2}], Site B=({bpB.Mx:F1},{bpB.My:F1},{bpB.Mz:F1}) [A={s0.scA:F2},B={s0.scB:F2}]");
                }
                else
                {
                    bpB = bombPlants[0];
                    bpA = bombPlants[1];
                }
            }
            else
            {
                bpB = bombPlants.Count > 0 ? bombPlants[0] : findWalkableNear(WX * 0.35f, WZ * 0.25f);
                bpA = findWalkableNear(WX * 0.35f, WZ * 0.75f);
            }
            int bPickX = (int)Math.Round(mesher.MxToWx(atkAnchor.Mx - 1.5f)), bPickY = (int)Math.Round(mesher.MzToWy(atkAnchor.Mz)), bPickZ = (int)Math.Round(mesher.MyToWz(atkAnchor.My));
            int sAX = (int)Math.Round(mesher.MxToWx(bpA.Mx + 0.5f)), sAY = (int)Math.Round(mesher.MzToWy(bpA.Mz + 0.5f)), sAZ = (int)Math.Round(mesher.MyToWz(bpA.My));
            int sBX = (int)Math.Round(mesher.MxToWx(bpB.Mx + 0.5f)), sBY = (int)Math.Round(mesher.MzToWy(bpB.Mz + 0.5f)), sBZ = (int)Math.Round(mesher.MyToWz(bpB.My));

            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"trigger_multiple\"\n\"targetname\" \"sd_bomb_pickup_trig\"\n\"script_gameobjectname\" \"sd\"\n\"origin\" \"{0} {1} {2}\"\n\"model\" \"*1\"\n}}", bPickX, bPickY, bPickZ + 36));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_model\"\n\"targetname\" \"sd_bomb\"\n\"script_gameobjectname\" \"sd\"\n\"model\" \"prop_suitcase_bomb\"\n\"origin\" \"{0} {1} {2}\"\n\"angles\" \"0 0 0\"\n}}", bPickX, bPickY, bPickZ + 4));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"trigger_use_touch\"\n\"targetname\" \"bombzone\"\n\"script_gameobjectname\" \"bombzone\"\n\"script_label\" \"_a\"\n\"script_bombmode_original\" \"1\"\n\"target\" \"bombzone_a_vis\"\n\"origin\" \"{0} {1} {2}\"\n\"model\" \"*2\"\n}}", sAX, sAY, sAZ + 48));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_origin\"\n\"targetname\" \"bombzone_a_vis\"\n\"target\" \"bombzone_a_defuse\"\n\"script_gameobjectname\" \"bombzone\"\n\"origin\" \"{0} {1} {2}\"\n}}", sAX, sAY, sAZ + 54));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"trigger_use_touch\"\n\"targetname\" \"bombzone_a_defuse\"\n\"script_gameobjectname\" \"bombzone\"\n\"origin\" \"{0} {1} {2}\"\n\"model\" \"*3\"\n}}", sAX, sAY, sAZ + 48));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"trigger_use_touch\"\n\"targetname\" \"bombzone\"\n\"script_gameobjectname\" \"bombzone\"\n\"script_label\" \"_b\"\n\"script_bombmode_original\" \"1\"\n\"target\" \"bombzone_b_vis\"\n\"origin\" \"{0} {1} {2}\"\n\"model\" \"*4\"\n}}", sBX, sBY, sBZ + 48));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"script_origin\"\n\"targetname\" \"bombzone_b_vis\"\n\"target\" \"bombzone_b_defuse\"\n\"script_gameobjectname\" \"bombzone\"\n\"origin\" \"{0} {1} {2}\"\n}}", sBX, sBY, sBZ + 54));
            ents.AppendLine(string.Format(Inv, "{{\n\"classname\" \"trigger_use_touch\"\n\"targetname\" \"bombzone_b_defuse\"\n\"script_gameobjectname\" \"bombzone\"\n\"origin\" \"{0} {1} {2}\"\n\"model\" \"*5\"\n}}", sBX, sBY, sBZ + 48));
            ents.AppendLine("{\n\"classname\" \"script_brushmodel\"\n\"targetname\" \"mc_carepackage_col\"\n\"origin\" \"0 0 -1000\"\n\"model\" \"*6\"\n}");
            ents.AppendLine("{\n\"classname\" \"script_model\"\n\"targetname\" \"care_package\"\n\"target\" \"mc_carepackage_col\"\n\"model\" \"prop_suitcase_bomb\"\n\"origin\" \"0 0 -1000\"\n}");

            // Interactive Minecraft redstone brushmodels (buttons, pressure plates, hinged doors & trapdoors)
            for (int d = 0; d < mesh.DynSubmodels.Count; d++)
            {
                var dm = mesh.DynSubmodels[d];
                dm.ModelIdx = 1 + SubHalfSizes.Length + d;
                ents.AppendLine(string.Format(Inv,
                    "{{\n\"classname\" \"script_brushmodel\"\n\"targetname\" \"{0}\"\n\"model\" \"*{1}\"\n\"origin\" \"{2:F2} {3:F2} {4:F2}\"\n\"angles\" \"0 0 0\"\n}}",
                    dm.TargetName, dm.ModelIdx, dm.Origin.X, dm.Origin.Y, dm.Origin.Z));
            }

            File.WriteAllText(Path.Combine(modSrc, "mapents", mapName + ".ents"), ents.ToString(), Encoding.ASCII);

            _staticBrushCount = mesh.ColBoxes.Count;
            _subLbnIndices = new int[SubHalfSizes.Length];
            for (int s = 0; s < SubHalfSizes.Length; s++)
            {
                Vec3 hs = SubHalfSizes[s];
                int bIdx = mesh.ColBoxes.Count;
                mesh.ColBoxes.Add(new ColBox { Min = new Vec3(-hs.X, -hs.Y, -hs.Z), Max = new Vec3(hs.X, hs.Y, hs.Z), MatIdx = MaterialCatalog.CMAT_METAL });
                int fbIdx = mesh.LeafBrushes.Count; mesh.LeafBrushes.Add(bIdx);
                _subLbnIndices[s] = mesh.Lbns.Count;
                mesh.Lbns.Add(new Lbn { BrushCount = 1, FirstBrushIdx = fbIdx, Contents = SubContents[s] });
            }

            for (int d = 0; d < mesh.DynSubmodels.Count; d++)
            {
                var dm = mesh.DynSubmodels[d];
                int fbIdx = mesh.LeafBrushes.Count;
                int bCount = 0;
                foreach (var cb in dm.ColBoxes)
                {
                    int bIdx = mesh.ColBoxes.Count;
                    mesh.ColBoxes.Add(cb);
                    mesh.LeafBrushes.Add(bIdx);
                    bCount++;
                }
                if (bCount == 0)
                {
                    int bIdx = mesh.ColBoxes.Count;
                    mesh.ColBoxes.Add(new ColBox { Min = new Vec3(-4, -4, -4), Max = new Vec3(4, 4, 4), MatIdx = MaterialCatalog.CMAT_METAL });
                    mesh.LeafBrushes.Add(bIdx);
                    bCount = 1;
                }
                dm.LbnIdx = mesh.Lbns.Count;
                mesh.Lbns.Add(new Lbn { BrushCount = bCount, FirstBrushIdx = fbIdx, Contents = 1 });
            }

            log?.Invoke($"Spawns: {defCount} defenders, {atkCount} attackers, {dynList.Count} dynamic | SnD Site A=({sAX},{sAY},{sAZ}), Site B=({sBX},{sBY},{sBZ})");
        }

        private static void WriteClipMapAndGfxWorld(string mapName, string bspPath, MaterialCatalog cat, WorldMesher mesher, MeshBuildResult mesh, string modSrc, bool isIndoor)
        {
            // ClipMap JSON
            using (var sw = new StreamWriter(Path.Combine(modSrc, "clipmap", mapName + ".iw4x.json"), false, Encoding.ASCII))
            {
                sw.WriteLine($"{{\n  \"version\": 3,\n  \"name\": \"{bspPath}\",\n  \"isInUse\": 1,\n  \"planes\": [");
                for (int i = 0; i < mesh.BspPlanes.Count; i++)
                    sw.WriteLine(string.Format(Inv, "    {{\"normal\":[{0},{1},{2}],\"dist\":{3},\"type\":{4}}}{5}",
                        mesh.BspPlanes[i].Normal.X, mesh.BspPlanes[i].Normal.Y, mesh.BspPlanes[i].Normal.Z, mesh.BspPlanes[i].Dist, mesh.BspPlanes[i].Type, (i + 1 < mesh.BspPlanes.Count) ? "," : ""));
                sw.WriteLine("  ],\n  \"staticModelList\": [],\n  \"materials\": [");
                for (int i = 0; i < MaterialCatalog.CMAT_COUNT; i++)
                    sw.WriteLine(string.Format(Inv, "    {{\"name\":\"{0}\",\"surfaceFlags\":{1},\"contents\":1}}{2}", MaterialCatalog.ClipMatNames[i], MaterialCatalog.ClipSurfaceFlags[i], (i + 1 < MaterialCatalog.CMAT_COUNT) ? "," : ""));
                sw.WriteLine("  ],\n  \"brushsides\": [],\n  \"brushEdges\": [2,4,3,5,5,3,4,2,5,1,4,0,0,4,1,5,0,2,1,3,3,1,2,0],\n  \"nodes\": [");
                for (int i = 0; i < mesh.BspNodes.Count; i++)
                    sw.WriteLine(string.Format(Inv, "    {{\"plane\":\"#{0}\",\"children\":[{1},{2}]}}{3}", mesh.BspNodes[i].PlaneIdx, mesh.BspNodes[i].Left, mesh.BspNodes[i].Right, (i + 1 < mesh.BspNodes.Count) ? "," : ""));
                sw.WriteLine("  ],\n  \"leafs\": [");
                for (int i = 0; i < mesh.BspLeafs.Count; i++)
                {
                    var lf = mesh.BspLeafs[i];
                    sw.WriteLine(string.Format(Inv, "    {{\"firstCollAabbIndex\":0,\"collAabbCount\":0,\"brushContents\":{0},\"terrainContents\":0,\"leafBrushNode\":{1},\"bounds\":{{\"midPoint\":[{2},{3},{4}],\"halfSize\":[{5},{6},{7}]}}}}{8}",
                        lf.Contents, lf.LbnIdx, lf.Bounds.Mid.X, lf.Bounds.Mid.Y, lf.Bounds.Mid.Z, lf.Bounds.Half.X, lf.Bounds.Half.Y, lf.Bounds.Half.Z, (i + 1 < mesh.BspLeafs.Count) ? "," : ""));
                }
                sw.WriteLine("  ],");
                sw.Write("  \"leafbrushes\": [");
                for (int i = 0; i < mesh.LeafBrushes.Count; i++) { if (i > 0) sw.Write(","); sw.Write(mesh.LeafBrushes[i]); }
                sw.WriteLine("],\n  \"leafbrushNodes\": [");
                for (int i = 0; i < mesh.Lbns.Count; i++)
                {
                    var lb = mesh.Lbns[i];
                    if (lb.BrushCount == 0) sw.WriteLine(string.Format(Inv, "    {{\"axis\":0,\"leafBrushCount\":0,\"contents\":0,\"data\":{{\"dist\":0.0,\"range\":0.0,\"childOffset\":[0,0]}}}}{0}", (i + 1 < mesh.Lbns.Count) ? "," : ""));
                    else sw.WriteLine(string.Format(Inv, "    {{\"axis\":0,\"leafBrushCount\":{0},\"contents\":{1},\"data\":\"#{2}\"}}{3}", lb.BrushCount, lb.Contents, lb.FirstBrushIdx, (i + 1 < mesh.Lbns.Count) ? "," : ""));
                }
                sw.WriteLine("  ],\n  \"leafsurfaces\": [],\"verts\": [],\"triIndices\": [],\"triEdgeIsWalkable\": [],\"borders\": [],\"partitions\": [],\"aabbTrees\": [],");
                float wr = mesh.WorldBounds.Half.Length();
                sw.WriteLine("  \"cmodels\": [");
                sw.WriteLine(string.Format(Inv, "    {{\"bounds\":{{\"midPoint\":[{0},{1},{2}],\"halfSize\":[{3},{4},{5}]}},\"radius\":{6},\"leaf\":{{\"firstCollAabbIndex\":0,\"collAabbCount\":0,\"brushContents\":0,\"terrainContents\":0,\"leafBrushNode\":0,\"bounds\":{{\"midPoint\":[0,0,0],\"halfSize\":[0,0,0]}}}}}},",
                    mesh.WorldBounds.Mid.X, mesh.WorldBounds.Mid.Y, mesh.WorldBounds.Mid.Z, mesh.WorldBounds.Half.X, mesh.WorldBounds.Half.Y, mesh.WorldBounds.Half.Z, wr));
                int totalSubModels = SubHalfSizes.Length + mesh.DynSubmodels.Count;
                for (int s = 0; s < SubHalfSizes.Length; s++)
                {
                    Vec3 hs = SubHalfSizes[s];
                    float sr = hs.Length();
                    sw.WriteLine(string.Format(Inv, "    {{\"bounds\":{{\"midPoint\":[0,0,0],\"halfSize\":[{0},{1},{2}]}},\"radius\":{3},\"leaf\":{{\"firstCollAabbIndex\":0,\"collAabbCount\":0,\"brushContents\":{4},\"terrainContents\":0,\"leafBrushNode\":{5},\"bounds\":{{\"midPoint\":[0,0,0],\"halfSize\":[{0},{1},{2}]}}}}}}{6}",
                        hs.X, hs.Y, hs.Z, sr, SubContents[s], _subLbnIndices[s], (s + 1 < totalSubModels) ? "," : ""));
                }
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                {
                    var dm = mesh.DynSubmodels[d];
                    var b = dm.LocalBounds;
                    float sr = b.Half.Length();
                    sw.WriteLine(string.Format(Inv, "    {{\"bounds\":{{\"midPoint\":[{0},{1},{2}],\"halfSize\":[{3},{4},{5}]}},\"radius\":{6},\"leaf\":{{\"firstCollAabbIndex\":0,\"collAabbCount\":0,\"brushContents\":1,\"terrainContents\":0,\"leafBrushNode\":{7},\"bounds\":{{\"midPoint\":[{0},{1},{2}],\"halfSize\":[{3},{4},{5}]}}}}}}{8}",
                        b.Mid.X, b.Mid.Y, b.Mid.Z, b.Half.X, b.Half.Y, b.Half.Z, sr, dm.LbnIdx, (SubHalfSizes.Length + d + 1 < totalSubModels) ? "," : ""));
                }
                sw.WriteLine("  ],\n  \"brushes\": [");
                for (int i = 0; i < mesh.ColBoxes.Count; i++)
                    sw.WriteLine(string.Format(Inv, "    {{\"glassPieceIndex\":0,\"numsides\":0,\"baseAdjacentSide\":\"#0\",\"axialMaterialNum\":[[{0},{0},{0}],[{0},{0},{0}]],\"firstAdjacentSideOffsets\":[[0,8,16],[4,12,20]],\"edgeCount\":[[4,4,4],[4,4,4]]}}{1}",
                        mesh.ColBoxes[i].MatIdx, (i + 1 < mesh.ColBoxes.Count) ? "," : ""));
                sw.WriteLine("  ],\n  \"brushBounds\": [");
                for (int i = 0; i < mesh.ColBoxes.Count; i++)
                {
                    var bb = Bounds.FromMinMax(mesh.ColBoxes[i].Min, mesh.ColBoxes[i].Max);
                    sw.WriteLine(string.Format(Inv, "    {{\"midPoint\":[{0},{1},{2}],\"halfSize\":[{3},{4},{5}]}}{6}",
                        bb.Mid.X, bb.Mid.Y, bb.Mid.Z, bb.Half.X, bb.Half.Y, bb.Half.Z, (i + 1 < mesh.ColBoxes.Count) ? "," : ""));
                }
                sw.WriteLine("  ],");
                sw.Write("  \"brushContents\": [");
                for (int i = 0; i < mesh.ColBoxes.Count; i++)
                {
                    if (i > 0) sw.Write(",");
                    int bc = (i >= _staticBrushCount && i < _staticBrushCount + SubHalfSizes.Length) ? SubContents[i - _staticBrushCount] : 1;
                    sw.Write(bc);
                }
                sw.WriteLine("],");
                sw.Write($"  \"mapEnts\": {{\"name\":\"{bspPath}\",\"trigger\":{{\"models\":[{{\"contents\":0,\"hullCount\":1,\"firstHull\":0}}");
                for (int s = 0; s < SubHalfSizes.Length; s++)
                    sw.Write(string.Format(Inv, ",{{\"contents\":{0},\"hullCount\":1,\"firstHull\":{1}}}", SubContents[s], s + 1));
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                    sw.Write(string.Format(Inv, ",{{\"contents\":1,\"hullCount\":1,\"firstHull\":{0}}}", 1 + SubHalfSizes.Length + d));
                sw.Write(string.Format(Inv, "],\"hulls\":[{{\"bounds\":{{\"midPoint\":[{0},{1},{2}],\"halfSize\":[{3},{4},{5}]}},\"contents\":0,\"slabCount\":0,\"firstSlab\":0}}",
                    mesh.WorldBounds.Mid.X, mesh.WorldBounds.Mid.Y, mesh.WorldBounds.Mid.Z, mesh.WorldBounds.Half.X, mesh.WorldBounds.Half.Y, mesh.WorldBounds.Half.Z));
                for (int s = 0; s < SubHalfSizes.Length; s++)
                    sw.Write(string.Format(Inv, ",{{\"bounds\":{{\"midPoint\":[0,0,0],\"halfSize\":[{0},{1},{2}]}},\"contents\":{3},\"slabCount\":0,\"firstSlab\":0}}",
                        SubHalfSizes[s].X, SubHalfSizes[s].Y, SubHalfSizes[s].Z, SubContents[s]));
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                {
                    var b = mesh.DynSubmodels[d].LocalBounds;
                    sw.Write(string.Format(Inv, ",{{\"bounds\":{{\"midPoint\":[{0},{1},{2}],\"halfSize\":[{3},{4},{5}]}},\"contents\":1,\"slabCount\":0,\"firstSlab\":0}}",
                        b.Mid.X, b.Mid.Y, b.Mid.Z, b.Half.X, b.Half.Y, b.Half.Z));
                }
                sw.WriteLine("],\"slabs\":[]},\"stages\":[{\"name\":\"stage 0\",\"origin\":[0,0,0],\"triggerIndex\":1024,\"sunPrimaryLightIndex\":1}]},");
                sw.WriteLine("  \"smodelNodes\": [{\"bounds\":{\"midPoint\":[0,0,0],\"halfSize\":[0,0,0]},\"firstChild\":0,\"childCount\":0}],");
                sw.WriteLine("  \"dynEntities\": [null, null],\n  \"checksum\": 0\n}");
            }

            // GfxWorld binary (all 15 runtime pointers non-null, modelCount = 7)
            using (var fs = File.Create(Path.Combine(modSrc, "gfxworld", mapName + ".iw4xGfxWorld")))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("IW4xGfxW")); bw.Write((uint)1);
                byte[] hdr = new byte[628];
                Action<int, uint> setU32 = (off, val) => Buffer.BlockCopy(BitConverter.GetBytes(val), 0, hdr, off, 4);
                Action<int, int> setI32 = (off, val) => Buffer.BlockCopy(BitConverter.GetBytes(val), 0, hdr, off, 4);
                Action<int, ushort> setU16 = (off, val) => Buffer.BlockCopy(BitConverter.GetBytes(val), 0, hdr, off, 2);
                Action<int, float> setF32 = (off, val) => Buffer.BlockCopy(BitConverter.GetBytes(val), 0, hdr, off, 4);

                uint surfCount = (uint)mesh.Surfaces.Count;
                uint surfVisWords = Math.Max(4u, ((surfCount + 127u) >> 7) * 4u);
                float worldRadius = mesh.WorldBounds.Half.Length();

                setU32(0x000, 1); setU32(0x004, 1); setI32(0x008, mesh.BspPlanes.Count); setI32(0x00C, 4);
                setU32(0x010, surfCount); setI32(0x014, 1); setU32(0x018, 1); setU32(0x01C, 1); setU32(0x020, 2);
                setU32(0x024, 6); setU32(0x028, 39); setU32(0x02C, 48); setU32(0x030, 43);
                setI32(0x034, 1); setU32(0x038, 1); setU32(0x03C, 1); setU32(0x040, 1);
                setU32(0x044, 1); setU32(0x048, 1); setU32(0x04C, 1);
                setU32(0x050, 2); setU32(0x054, 1); setU32(0x058, 1); setU32(0x05C, 1);
                setI32(0x060, 1); setU32(0x064, 1); setU32(0x068, 1); setU32(0x06C, 1);
                setU32(0x070, 0); setU32(0x074, 0); setU32(0x078, (uint)mesh.AllVerts.Count); setU32(0x07C, 1); setU32(0x080, 0);
                setU32(0x084, 4); setU32(0x088, 1); setU32(0x08C, 0); setU32(0x090, (uint)mesh.AllIndices.Count); setU32(0x094, 1);
                // Build real 3D spatial GfxLightGrid sampled from WorldLighter so viewmodel gun/hands & players
                // dynamically darken in unlit rooms, glow warm near torches/lava, and only take direct sun outdoors!
                ushort lgMinX = (ushort)Math.Max(0, Math.Min(8190, (int)Math.Floor(mesh.BxMin / 32.0f) + 4096 - 1));
                ushort lgMaxX = (ushort)Math.Max(lgMinX, Math.Min(8191, (int)Math.Ceiling(mesh.BxMax / 32.0f) + 4096 + 1));
                ushort lgMinY = (ushort)Math.Max(0, Math.Min(8190, (int)Math.Floor(mesh.ByMin / 32.0f) + 4096 - 1));
                ushort lgMaxY = (ushort)Math.Max(lgMinY, Math.Min(8191, (int)Math.Ceiling(mesh.ByMax / 32.0f) + 4096 + 1));
                ushort lgMinZ = (ushort)Math.Max(0, Math.Min(4094, (int)Math.Floor(mesh.BzMin / 64.0f) + 2048 - 1));
                ushort lgMaxZ = (ushort)Math.Max(lgMinZ, Math.Min(4095, (int)Math.Ceiling(mesh.BzMax / 64.0f) + 2048 + 1));
                if (lgMaxX - lgMinX + 1 > 510) lgMaxX = (ushort)(lgMinX + 509);
                if (lgMaxY - lgMinY + 1 > 510) lgMaxY = (ushort)(lgMinY + 509);
                if (lgMaxZ - lgMinZ + 1 > 48) lgMaxZ = (ushort)(lgMinZ + 47);

                // Keep total LightGrid entries <= 1,200,000 (~4.8 MB) so huge maps never exhaust 32-bit IW4x ZoneBuilder memory
                int lgColCount = lgMaxX - lgMinX + 1;
                int lgRowCount = lgMaxY - lgMinY + 1;
                int lgZCount = lgMaxZ - lgMinZ + 1;
                const int MaxLgEntries = 1200000;
                if ((long)lgColCount * lgRowCount * lgZCount > MaxLgEntries)
                {
                    int maxZ = Math.Max(4, MaxLgEntries / Math.Max(1, lgColCount * lgRowCount));
                    if (maxZ < lgZCount)
                    {
                        int midZ = (lgMinZ + lgMaxZ) / 2;
                        lgMinZ = (ushort)Math.Max(0, midZ - maxZ / 2);
                        lgMaxZ = (ushort)Math.Min(4095, lgMinZ + maxZ - 1);
                        lgZCount = lgMaxZ - lgMinZ + 1;
                    }
                    // If still too large even at min Z, shrink XY around center
                    while ((long)lgColCount * lgRowCount * lgZCount > MaxLgEntries && (lgColCount > 32 || lgRowCount > 32))
                    {
                        if (lgColCount >= lgRowCount && lgColCount > 32) { lgMinX++; lgMaxX--; lgColCount = lgMaxX - lgMinX + 1; }
                        else if (lgRowCount > 32) { lgMinY++; lgMaxY--; lgRowCount = lgMaxY - lgMinY + 1; }
                        else break;
                    }
                }
                int lgEntryCount = lgRowCount * lgColCount * lgZCount;

                var lgColors = new List<byte[]>();
                var lgColorMap = new Dictionary<int, ushort>();
                Func<byte, byte, byte, ushort> getOrAddColor = (ur, ug, ub) =>
                {
                    // Quantize to step 6 so palette stays compact (< 1000 colors) with smooth gradients
                    byte qr = (byte)Math.Min(240, (ur / 6) * 6);
                    byte qg = (byte)Math.Min(240, (ug / 6) * 6);
                    byte qb = (byte)Math.Min(240, (ub / 6) * 6);
                    int key = (qr << 16) | (qg << 8) | qb;
                    if (lgColorMap.TryGetValue(key, out ushort existing)) return existing;
                    ushort id = (ushort)lgColors.Count;
                    byte lr = (byte)(qr * 0.66f), lg = (byte)(qg * 0.66f), lb = (byte)(qb * 0.66f);
                    byte[] pal = new byte[56 * 3];
                    for (int k = 0; k < 56; k++)
                    {
                        pal[k * 3 + 0] = (k < 28) ? qr : lr;
                        pal[k * 3 + 1] = (k < 28) ? qg : lg;
                        pal[k * 3 + 2] = (k < 28) ? qb : lb;
                    }
                    lgColors.Add(pal);
                    lgColorMap[key] = id;
                    return id;
                };
                // Color[0] = dark indoor fallback
                getOrAddColor(14, 14, 17);

                var lgEntries = new byte[lgEntryCount * 4];
                int ePos = 0;
                for (int ry = 0; ry < lgRowCount; ry++)
                {
                    float wy = ((lgMinY + ry) - 4096) * 32.0f + 16.0f;
                    for (int cx = 0; cx < lgColCount; cx++)
                    {
                        float wx = ((lgMinX + cx) - 4096) * 32.0f + 16.0f;
                        for (int zk = 0; zk < lgZCount; zk++)
                        {
                            float wz = ((lgMinZ + zk) - 2048) * 64.0f + 24.0f;
                            float sky = isIndoor ? 0f : 1f, blR = 0f, blG = 0f, blB = 0f;
                            if (mesh.Lighter != null)
                            {
                                // Sample at lower & upper half of the 64-unit Z cell so standing on solid floors picks the room air light
                                mesh.Lighter.SampleVoxel(mesher.WxToMx(wx), mesher.WzToMy(wz), mesher.WyToMz(wy), out float s1, out float r1, out float g1, out float b1);
                                mesh.Lighter.SampleVoxel(mesher.WxToMx(wx), mesher.WzToMy(wz + 32.0f), mesher.WyToMz(wy), out float s2, out float r2, out float g2, out float b2);
                                sky = Math.Max(s1, s2);
                                blR = Math.Max(r1, r2);
                                blG = Math.Max(g1, g2);
                                blB = Math.Max(b1, b2);
                            }
                            byte cr = (byte)Math.Min(215, (int)(15 + sky * 78 + blR * 135));
                            byte cg = (byte)Math.Min(215, (int)(15 + sky * 80 + blG * 135));
                            byte cb = (byte)Math.Min(220, (int)(18 + sky * 86 + blB * 135));
                            ushort cIdx = getOrAddColor(cr, cg, cb);
                            // Only cells genuinely open to the sky receive direct sun primaryLight (with shadow trace);
                            // indoors/under roof uses primaryLightIndex = 0 so gun/hands match dark rooms & warm torches!
                            byte primaryLight = (sky >= 0.55f) ? (byte)1 : (byte)0;
                            byte needsTrace = (primaryLight == 1) ? (byte)1 : (byte)0;
                            lgEntries[ePos + 0] = (byte)(cIdx & 0xFF);
                            lgEntries[ePos + 1] = (byte)(cIdx >> 8);
                            lgEntries[ePos + 2] = primaryLight;
                            lgEntries[ePos + 3] = needsTrace;
                            ePos += 4;
                        }
                    }
                }

                // Pack per-row GfxLightGridRow blocks (12-byte header + (colRun, zRun, zOff) triples padded to 4-byte multiple)
                var lgRowOffsets = new ushort[lgRowCount];
                var lgRawRowData = new List<byte>(lgRowCount * 16);
                for (int ry = 0; ry < lgRowCount; ry++)
                {
                    lgRowOffsets[ry] = (ushort)(lgRawRowData.Count / 4);
                    uint firstEnt = (uint)(ry * lgColCount * lgZCount);
                    lgRawRowData.AddRange(BitConverter.GetBytes(lgMinX));
                    lgRawRowData.AddRange(BitConverter.GetBytes((ushort)lgColCount));
                    lgRawRowData.AddRange(BitConverter.GetBytes(lgMinZ));
                    lgRawRowData.AddRange(BitConverter.GetBytes((ushort)lgZCount));
                    lgRawRowData.AddRange(BitConverter.GetBytes(firstEnt));
                    int rem = lgColCount;
                    while (rem > 0)
                    {
                        int chunk = Math.Min(255, rem);
                        lgRawRowData.Add((byte)chunk);
                        lgRawRowData.Add((byte)lgZCount);
                        lgRawRowData.Add((byte)0);
                        rem -= chunk;
                    }
                    while ((lgRawRowData.Count & 3) != 0) lgRawRowData.Add(0);
                }

                hdr[0x098] = 0; setU32(0x09C, 1);
                setU16(0x0A0, lgMinX); setU16(0x0A2, lgMinY); setU16(0x0A4, lgMinZ);
                setU16(0x0A6, lgMaxX); setU16(0x0A8, lgMaxY); setU16(0x0AA, lgMaxZ);
                setU32(0x0AC, 1); setU32(0x0B0, 0); setU32(0x0B4, 1); setU32(0x0B8, (uint)lgRawRowData.Count); setU32(0x0BC, 1);
                setU32(0x0C0, (uint)lgEntryCount); setU32(0x0C4, 1); setU32(0x0C8, (uint)lgColors.Count); setU32(0x0CC, 1);
                setI32(0x0D0, 1 + SubHalfSizes.Length + mesh.DynSubmodels.Count); setU32(0x0D4, 1);
                setF32(0x0D8, mesh.WorldBounds.Mid.X); setF32(0x0DC, mesh.WorldBounds.Mid.Y); setF32(0x0E0, mesh.WorldBounds.Mid.Z);
                setF32(0x0E4, mesh.WorldBounds.Half.X); setF32(0x0E8, mesh.WorldBounds.Half.Y); setF32(0x0EC, mesh.WorldBounds.Half.Z);
                setU32(0x0F0, 0);
                var usedMats = new List<string>();
                foreach (var sf in mesh.Surfaces) { string mn = cat.Materials[sf.MatIdx].MatName; if (!usedMats.Contains(mn)) usedMats.Add(mn); }
                setI32(0x0F4, usedMats.Count); setU32(0x0F8, 1);
                float odW = Math.Max(1f, mesh.BxMax - mesh.BxMin);
                float odH = Math.Max(1f, mesh.ByMax - mesh.ByMin);
                float odZ0 = mesh.BzMin - 64f, odZSpan = Math.Max(1f, (mesh.BzMax + 256f) - odZ0);
                setF32(0x15C + 0 * 4, 1.0f / odW); setF32(0x15C + 5 * 4, 1.0f / odH); setF32(0x15C + 10 * 4, 1.0f / odZSpan);
                setF32(0x15C + 12 * 4, -mesh.BxMin / odW); setF32(0x15C + 13 * 4, -mesh.ByMin / odH); setF32(0x15C + 14 * 4, -odZ0 / odZSpan); setF32(0x15C + 15 * 4, 1.0f);
                setU32(0x19C, 1); setU32(0x1A0, 1); setU32(0x1A4, 1); setU32(0x1B0, 1); setU32(0x1C0, 1); setU32(0x1C4, 1);
                uint staticSurfCount = (uint)Math.Max(0, Math.Min((int)surfCount, mesh.StaticWorldSurfCount > 0 ? mesh.StaticWorldSurfCount : mesh.Surfaces.Count));
                uint opaqueCount = (uint)Math.Max(0, Math.Min((int)staticSurfCount, mesh.OpaqueSurfCount));
                setU32(0x1C8, 0); setU32(0x1CC, staticSurfCount); setU32(0x1D0, staticSurfCount);
                setU32(0x1D4, 0); setU32(0x1D8, opaqueCount); setU32(0x1DC, opaqueCount); setU32(0x1E0, staticSurfCount);
                setU32(0x1E4, staticSurfCount); setU32(0x1E8, staticSurfCount); setU32(0x1EC, staticSurfCount); setU32(0x1F0, staticSurfCount);
                setU32(0x1F4, 4); setU32(0x1F8, surfVisWords);
                setU32(0x1FC, 1); setU32(0x200, 1); setU32(0x204, 1); setU32(0x208, 1); setU32(0x20C, 1); setU32(0x210, 1);
                setU32(0x214, 1); setU32(0x218, 0); setU32(0x21C, 1); setU32(0x220, 1); setU32(0x224, 0); setU32(0x228, 1); setU32(0x22C, 1); setU32(0x270, 0);
                bw.Write(hdr);

                bw.Write(Encoding.ASCII.GetBytes(bspPath + "\0")); bw.Write(Encoding.ASCII.GetBytes(mapName + "\0"));
                bw.Write((int)1); bw.Write((uint)1); bw.Write((uint)1); bw.Write((uint)0xFFFFFFEBu); bw.Write((int)mesh.SkySurfIndex);
                bw.Write(Encoding.ASCII.GetBytes(cat.Materials[mesh.Surfaces[mesh.SkySurfIndex].MatIdx].ImageName + "\0"));
                foreach (var p in mesh.BspPlanes) { bw.Write(p.Normal.X); bw.Write(p.Normal.Y); bw.Write(p.Normal.Z); bw.Write(p.Dist); bw.Write((uint)p.Type); }
                bw.Write((ushort)2); bw.Write((ushort)3); bw.Write((ushort)1); bw.Write((ushort)1);
                bw.Write((int)1); bw.Write((uint)1);
                bw.Write(mesh.WorldBounds.Mid.X); bw.Write(mesh.WorldBounds.Mid.Y); bw.Write(mesh.WorldBounds.Mid.Z);
                bw.Write(mesh.WorldBounds.Half.X); bw.Write(mesh.WorldBounds.Half.Y); bw.Write(mesh.WorldBounds.Half.Z);
                bw.Write((ushort)0); bw.Write((ushort)staticSurfCount); bw.Write((ushort)0); bw.Write((ushort)staticSurfCount); bw.Write((ushort)0);
                bw.Write((ushort)0); bw.Write((uint)0); bw.Write((int)0);
                bw.Write(mesh.WorldBounds.Mid.X); bw.Write(mesh.WorldBounds.Mid.Y); bw.Write(mesh.WorldBounds.Mid.Z);
                bw.Write(mesh.WorldBounds.Half.X); bw.Write(mesh.WorldBounds.Half.Y); bw.Write(mesh.WorldBounds.Half.Z);
                bw.Write((int)0); bw.Write((uint)0); bw.Write((byte)1); bw.Write((byte)0); bw.Write((byte)0); bw.Write((byte)0); bw.Write((uint)1); bw.Write((byte)1);
                bw.Write((uint)1); bw.Write((uint)1);
                bw.Write(Encoding.ASCII.GetBytes("*reflection_probe0\0")); bw.Write(Encoding.ASCII.GetBytes("*reflection_probe1\0"));
                bw.Write(0f); bw.Write(0f); bw.Write(320f); bw.Write(0f); bw.Write(0f); bw.Write(320f);
                bw.Write((uint)1); bw.Write((uint)1);
                bw.Write(Encoding.ASCII.GetBytes("*lightmap0_primary\0")); bw.Write(Encoding.ASCII.GetBytes("*lightmap0_secondary\0"));
                foreach (var v in mesh.AllVerts) { bw.Write(v.Pos.X); bw.Write(v.Pos.Y); bw.Write(v.Pos.Z); bw.Write(v.BinormalSign); bw.Write(v.Color); bw.Write(v.U); bw.Write(v.V); bw.Write(v.LmU); bw.Write(v.LmV); bw.Write(v.Normal); bw.Write(v.Tangent); }
                bw.Write((uint)0);
                foreach (var idx in mesh.AllIndices) bw.Write(idx);
                for (int r = 0; r < lgRowCount; r++) bw.Write(lgRowOffsets[r]);
                bw.Write(lgRawRowData.ToArray());
                bw.Write(lgEntries);
                foreach (var pal in lgColors) bw.Write(pal);
                bw.Write(new byte[24]);
                bw.Write(mesh.WorldBounds.Mid.X); bw.Write(mesh.WorldBounds.Mid.Y); bw.Write(mesh.WorldBounds.Mid.Z);
                bw.Write(mesh.WorldBounds.Half.X); bw.Write(mesh.WorldBounds.Half.Y); bw.Write(mesh.WorldBounds.Half.Z);
                bw.Write(worldRadius); bw.Write((ushort)staticSurfCount); bw.Write((ushort)0); bw.Write((ushort)staticSurfCount); bw.Write((ushort)0);
                for (int s = 0; s < SubHalfSizes.Length; s++)
                {
                    Vec3 hs = SubHalfSizes[s];
                    float sr = hs.Length();
                    bw.Write(new byte[24]);
                    bw.Write(0f); bw.Write(0f); bw.Write(0f);
                    bw.Write(hs.X); bw.Write(hs.Y); bw.Write(hs.Z);
                    bw.Write(sr); bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((ushort)0); bw.Write((ushort)0);
                }
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                {
                    var dm = mesh.DynSubmodels[d];
                    var b = dm.LocalBounds;
                    float sr = b.Half.Length();
                    bw.Write(new byte[24]);
                    bw.Write(b.Mid.X); bw.Write(b.Mid.Y); bw.Write(b.Mid.Z);
                    bw.Write(b.Half.X); bw.Write(b.Half.Y); bw.Write(b.Half.Z);
                    bw.Write(sr); bw.Write((ushort)dm.SurfCount); bw.Write((ushort)dm.FirstSurfIdx); bw.Write((ushort)dm.SurfCount); bw.Write((ushort)0);
                }
                foreach (var mn in usedMats) { bw.Write((uint)1); bw.Write((int)65536); }
                foreach (var mn in usedMats) bw.Write(Encoding.ASCII.GetBytes(mn + "\0"));
                bw.Write(Encoding.ASCII.GetBytes("$outdoor\0")); bw.Write(new byte[2 * 12]); bw.Write(new byte[2 * 8]);
                for (ushort i = 0; i < staticSurfCount; i++) bw.Write(i);
                for (ushort i = 0; i < staticSurfCount; i++) bw.Write(i);
                for (int i = 0; i < mesh.Surfaces.Count; i++)
                {
                    bw.Write((uint)0); bw.Write((uint)mesh.SurfFirstVert[i]);
                    bw.Write((ushort)mesh.Surfaces[i].Verts.Count); bw.Write((ushort)(mesh.Surfaces[i].Indices.Count / 3));
                    bw.Write((uint)mesh.SurfBaseIdx[i]); bw.Write((uint)1);
                    bw.Write((byte)0); bw.Write((byte)1); bw.Write((byte)0); bw.Write((byte)1);
                }
                for (int i = 0; i < mesh.Surfaces.Count; i++) bw.Write(Encoding.ASCII.GetBytes(cat.Materials[mesh.Surfaces[i].MatIdx].MatName + "\0"));
                for (int i = 0; i < mesh.Surfaces.Count; i++)
                {
                    bw.Write(mesh.SurfBounds[i].Mid.X); bw.Write(mesh.SurfBounds[i].Mid.Y); bw.Write(mesh.SurfBounds[i].Mid.Z);
                    bw.Write(mesh.SurfBounds[i].Half.X); bw.Write(mesh.SurfBounds[i].Half.Y); bw.Write(mesh.SurfBounds[i].Half.Z);
                }
            }
        }

        private static List<string> WriteBlockSounds(MapBuildConfig cfg, MeshBuildResult mesh, string modSrc)
        {
            var packedAliases = new List<string>();
            if (mesh.SoundEmitters.Count == 0) return packedAliases;

            // (WavRel, Vol, Pitch, DistMin, DistMax, SoundType[1=loaded, 2=streamed], Flags)
            var soundDefs = new Dictionary<string, (string WavRel, float Vol, float Pitch, float DistMin, float DistMax, int Type, int Flags)>
            {
                ["mc_snd_jukebox"]   = ("music/emt_mx_airport_dining.wav",             0.55f, 1.00f, 48f, 520f, 2, 12581),
                ["mc_snd_jukebox_1"] = ("music/training_radio_music_01.mp3",           0.55f, 1.00f, 48f, 520f, 2, 12581),
                ["mc_snd_jukebox_2"] = ("music/training_radio_music_02.mp3",           0.55f, 1.00f, 48f, 520f, 2, 12581),
                ["mc_snd_jukebox_3"] = ("music/training_radio_music_03.mp3",           0.55f, 1.00f, 48f, 520f, 2, 12581),
                ["mc_snd_jukebox_4"] = ("music/training_radio_music_04.mp3",           0.55f, 1.00f, 48f, 520f, 2, 12581),
                ["mc_snd_sawmill"]   = ("explosions/dest_generator_dam_lp01.wav",      0.34f, 1.35f, 24f, 260f, 1, 1701),
                ["mc_snd_lamp"]      = ("amb_emitters/emt_elec_buzz1.wav",             0.18f, 0.95f, 16f, 190f, 1, 1701),
                ["mc_snd_fire"]      = ("fire/fire_woodtrash_medium1v2.wav",           0.40f, 1.00f, 24f, 280f, 1, 1701),
                ["mc_snd_lava"]      = ("fire/fire_metal_med1v2.wav",                  0.36f, 0.92f, 28f, 300f, 1, 1701),
                ["mc_snd_water"]     = ("amb_emitters/emt_water_river_dist_loop.wav",  0.30f, 1.00f, 28f, 320f, 1, 1701),
                ["mc_snd_drip"]      = ("amb_emitters/emt_water_drippy_verby.wav",     0.28f, 1.00f, 20f, 220f, 1, 1701),
                ["mc_snd_brew"]      = ("amb_emitters/emt_propane_gas_leak_loop.wav",  0.26f, 1.10f, 18f, 220f, 1, 1701),
                ["mc_snd_bees"]      = ("amb_emitters/emt_fly_loop3.wav",              0.24f, 0.85f, 16f, 210f, 1, 1701),
                ["mc_snd_arcane"]    = ("amb_emitters/emt_oilrig_hum_close.wav",       0.22f, 1.25f, 18f, 210f, 1, 1701),
                ["mc_snd_tech"]      = ("amb_emitters/emt_computer_fan1.wav",          0.26f, 1.00f, 18f, 220f, 1, 1701),
                ["mc_snd_machine"]   = ("amb_emitters/emt_baggage_belt_loop1.wav",     0.24f, 1.00f, 20f, 240f, 1, 1701),
                ["mc_snd_vent"]      = ("amb_emitters/emt_ac_vent_blow1.wav",          0.22f, 1.00f, 18f, 210f, 1, 1701)
            };

            var neededAliases = new HashSet<string>();
            foreach (var se in mesh.SoundEmitters)
                if (soundDefs.ContainsKey(se.Alias)) neededAliases.Add(se.Alias);
            if (neededAliases.Contains("mc_snd_jukebox"))
            {
                neededAliases.Add("mc_snd_jukebox_1");
                neededAliases.Add("mc_snd_jukebox_2");
                neededAliases.Add("mc_snd_jukebox_3");
                neededAliases.Add("mc_snd_jukebox_4");
            }
            if (neededAliases.Count == 0) return packedAliases;

            // Collect needed loaded_sound WAVs (type==1) from mp_terminal dump AND IW4x main/*.iwd
            var wantedWavs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var foundWavs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string termSoundDir = Path.Combine(cfg.Iw4xDir, "userraw", "dump", "mp_terminal", "loaded_sound");
            foreach (var al in neededAliases)
            {
                var def = soundDefs[al];
                if (def.Type == 2)
                {
                    // Streamed sound lives natively in IW4x main/*.iwd (e.g., iw_07.iwd Sound/music/emt_mx_airport_dining.wav)
                    foundWavs.Add(def.WavRel);
                    continue;
                }
                string wavRel = def.WavRel;
                string termFile = Path.Combine(termSoundDir, wavRel.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(termFile))
                {
                    string dst = Path.Combine(modSrc, "loaded_sound", wavRel.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(termFile, dst, true);
                    foundWavs.Add(wavRel);
                }
                else
                {
                    wantedWavs["sound/" + wavRel] = wavRel;
                }
            }

            string mainDir = Path.Combine(cfg.Iw4xDir, "main");
            if (wantedWavs.Count > 0 && Directory.Exists(mainDir))
            {
                foreach (var iwdFile in Directory.GetFiles(mainDir, "*.iwd"))
                {
                    if (foundWavs.Count >= neededAliases.Count) break;
                    try
                    {
                        using (var zip = ZipFile.OpenRead(iwdFile))
                        {
                            foreach (var entry in zip.Entries)
                            {
                                string ename = entry.FullName.Replace('\\', '/');
                                if (!wantedWavs.TryGetValue(ename, out string wavRel)) continue;
                                if (foundWavs.Contains(wavRel)) continue;
                                string dst = Path.Combine(modSrc, "loaded_sound", wavRel.Replace('/', Path.DirectorySeparatorChar));
                                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                                using (var srcS = entry.Open())
                                using (var dstS = File.Create(dst))
                                    srcS.CopyTo(dstS);
                                foundWavs.Add(wavRel);
                            }
                        }
                    }
                    catch { }
                }
            }

            foreach (var al in neededAliases)
            {
                var def = soundDefs[al];
                if (!foundWavs.Contains(def.WavRel)) continue;
                string volStr = def.Vol.ToString("0.####", Inv);
                string pitStr = def.Pitch.ToString("0.####", Inv);
                string dMinStr = def.DistMin.ToString("0.0", Inv);
                string dMaxStr = def.DistMax.ToString("0.0", Inv);
                string curve = (def.Type == 2) ? "weapon1" : "reaction";
                string sndJson = $@"{{
    ""aliasName"": ""{al}"",
    ""count"": 1,
    ""head"": [{{
            ""aliasName"": ""{al}"",
            ""centerPercentage"": 0.0,
            ""chainAliasName"": null,
            ""distMax"": {dMaxStr},
            ""distMin"": {dMinStr},
            ""envelopMax"": 0.0,
            ""envelopMin"": 0.0,
            ""envelopPercentage"": 0.0,
            ""flags"": {def.Flags},
            ""lfePercentage"": 0.0,
            ""mixerGroup"": null,
            ""pitchMax"": {pitStr},
            ""pitchMin"": {pitStr},
            ""probability"": 1.0,
            ""secondaryAliasName"": null,
            ""sequence"": 0,
            ""slavePercentage"": 0.85,
            ""speakerMap"": {{
                ""channelMaps"": [{{
                        ""entryCount"": 2,
                        ""speakers"": [{{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 0 }}, {{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 1 }}]
                    }}, {{
                        ""entryCount"": 6,
                        ""speakers"": [{{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 0 }}, {{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 1 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 2 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 3 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 4 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 5 }}]
                    }}, {{
                        ""entryCount"": 2,
                        ""speakers"": [{{ ""levels0"": 1.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 0 }}, {{ ""levels0"": 0.0, ""levels1"": 1.0, ""numLevels"": 2, ""speaker"": 1 }}]
                    }}, {{
                        ""entryCount"": 6,
                        ""speakers"": [{{ ""levels0"": 1.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 0 }}, {{ ""levels0"": 0.0, ""levels1"": 1.0, ""numLevels"": 2, ""speaker"": 1 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 2 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 3 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 4 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 5 }}]
                    }}],
                ""isDefault"": true,
                ""name"": """"
            }},
            ""soundFile"": ""{def.WavRel}"",
            ""startDelay"": 0,
            ""subtitle"": null,
            ""type"": {def.Type},
            ""volMax"": {volStr},
            ""volMin"": {volStr},
            ""volumeFalloffCurve"": ""{curve}""
        }}]
}}
";
                File.WriteAllText(Path.Combine(modSrc, "sounds", al + ".json"), sndJson, Encoding.ASCII);
                packedAliases.Add(al);
            }

            // Filter out any emitters whose custom WAV couldn't be found
            mesh.SoundEmitters.RemoveAll(se => soundDefs.ContainsKey(se.Alias) && !packedAliases.Contains(se.Alias));
            return packedAliases;
        }

        private sealed class CmdLevZone { public Vec3 Min, Max; public float LiftVel; public int DurationMs; }
        private sealed class CmdDmgZone { public Vec3 Min, Max; public int Damage; }
        private sealed class CmdSayDef { public string Text; public int TriggerHeadKey = -1; }
        private sealed class CmdSetBlockDef { public int GroupKey; public string BlockName; public int TriggerHeadKey = -1; }

        public static bool HasCommandParticles(MinecraftWorldVolume vol)
        {
            if (vol?.CommandBlocks == null) return false;
            foreach (var cb in vol.CommandBlocks)
            {
                var m = Regex.Match(cb.Command, @"(?:^|[\s/])particle\s+([^\s]+)", RegexOptions.IgnoreCase);
                if (m.Success && MinecraftParticleFxBuilder.IsSupportedParticle(m.Groups[1].Value))
                    return true;
            }
            return false;
        }

        private static float ParseRelCoord(string tok, float baseVal)
        {
            tok = tok.Trim();
            if (tok == "~") return baseVal;
            if (tok.StartsWith("~") && float.TryParse(tok.Substring(1), NumberStyles.Float, Inv, out float off))
                return baseVal + off;
            if (float.TryParse(tok, NumberStyles.Float, Inv, out float abs))
                return abs;
            return baseVal;
        }

        private static void ParseCommandBlocks(MinecraftWorldVolume vol, WorldMesher mesher, MeshBuildResult mesh,
            out List<CmdLevZone> levZones, out List<CmdDmgZone> dmgZones,
            out List<CmdParticleDef> particles, out List<CmdPlaySoundDef> playSounds,
            out List<CmdSayDef> cmdSays, out List<CmdSetBlockDef> cmdSetBlocks)
        {
            levZones = new List<CmdLevZone>();
            dmgZones = new List<CmdDmgZone>();
            particles = new List<CmdParticleDef>();
            playSounds = new List<CmdPlaySoundDef>();
            cmdSays = new List<CmdSayDef>();
            cmdSetBlocks = new List<CmdSetBlockDef>();
            if (vol?.CommandBlocks == null || vol.CommandBlocks.Count == 0) return;

            var linkedImpulseHeads = new HashSet<int>();
            if (mesh?.DynSubmodels != null)
                foreach (var dm in mesh.DynSubmodels)
                    if (dm.LinkedCmdHeadKeys != null)
                        foreach (int hk in dm.LinkedCmdHeadKeys)
                            linkedImpulseHeads.Add(hk);

            // Trace command block chains using Facing:
            // - repeating_command_block (+ trailing chain_command_blocks) => always running (20Hz loop)
            // - command_block (impulse, + trailing chain_command_blocks) => one-shot ONLY when linked to a button/pressure plate
            var repeatingChainKeys = new HashSet<int>();
            var impulseChainHead = new Dictionary<int, int>();
            int WX = vol.WX, WY = vol.WY, WZ = vol.WZ;
            var world = vol.Blocks;
            Func<int, int, int, bool> inB = (ix, iy, iz) => ix >= 0 && ix < WX && iy >= 0 && iy < WY && iz >= 0 && iz < WZ;
            Action<int, int, int, string, Action<int, int, int>> stepDir = (cx, cy, cz, fc, cbPos) =>
            {
                if (fc == "up") cbPos(cx, cy + 1, cz);
                else if (fc == "down") cbPos(cx, cy - 1, cz);
                else if (fc == "east") cbPos(cx + 1, cy, cz);
                else if (fc == "west") cbPos(cx - 1, cy, cz);
                else if (fc == "north") cbPos(cx, cy, cz - 1);
                else cbPos(cx, cy, cz + 1);
            };
            for (int x = 0; x < WX; x++)
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                    {
                        string bn = world[x, y, z].Name;
                        bool isRep = bn == "minecraft:repeating_command_block";
                        bool isImp = bn == "minecraft:command_block";
                        if (!isRep && !isImp) continue;
                        int headKey = vol.BlockKey(x, y, z);
                        int cx = x, cy = y, cz = z;
                        var seen = new HashSet<int>();
                        for (int step = 0; step < 32 && inB(cx, cy, cz); step++)
                        {
                            int ck = vol.BlockKey(cx, cy, cz);
                            if (!seen.Add(ck)) break;
                            string curName = world[cx, cy, cz].Name;
                            if (step > 0 && curName != "minecraft:chain_command_block") break;
                            if (isRep) repeatingChainKeys.Add(ck);
                            else if (!impulseChainHead.ContainsKey(ck)) impulseChainHead[ck] = headKey;
                            int nx = cx, ny = cy, nz = cz;
                            stepDir(cx, cy, cz, world[cx, cy, cz].Facing ?? "up", (a, b, c) => { nx = a; ny = b; nz = c; });
                            cx = nx; cy = ny; cz = nz;
                        }
                    }

            foreach (var cb in vol.CommandBlocks)
            {
                string cmd = cb.Command.Trim();
                if (cmd.StartsWith("/")) cmd = cmd.Substring(1).Trim();
                int cbKey = vol.BlockKey(cb.Mx, cb.My, cb.Mz);
                bool isRepeating = repeatingChainKeys.Contains(cbKey);
                int triggerHeadKey = -1;
                bool isLinkedImpulse = !isRepeating && impulseChainHead.TryGetValue(cbKey, out triggerHeadKey) && linkedImpulseHeads.Contains(triggerHeadKey);
                if (!isRepeating && !isLinkedImpulse) continue;

                float ax = cb.Mx, ay = cb.My, az = cb.Mz;

                // Apply any 'positioned ~ox ~oy ~oz' offsets in execute chains
                foreach (Match pm in Regex.Matches(cmd, @"\bpositioned\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)", RegexOptions.IgnoreCase))
                {
                    ax = ParseRelCoord(pm.Groups[1].Value, ax);
                    ay = ParseRelCoord(pm.Groups[2].Value, ay);
                    az = ParseRelCoord(pm.Groups[3].Value, az);
                }

                // 1. /effect give ... levitation [duration] [amplifier] (repeating only)
                var mLev = Regex.Match(cmd, @"\beffect\s+give\s+\S+\s+(?:minecraft:)?levitation(?:\s+(\d+))?(?:\s+(\d+))?", RegexOptions.IgnoreCase);
                if (isRepeating && mLev.Success)
                {
                    int durSec = mLev.Groups[1].Success ? Math.Max(1, int.Parse(mLev.Groups[1].Value)) : 1;
                    int amp = mLev.Groups[2].Success ? int.Parse(mLev.Groups[2].Value) : 4;
                    float dx = 0f, dy = 2f, dz = 0f;
                    var mSel = Regex.Match(cmd, @"\[([^\]]+)\]");
                    if (mSel.Success)
                    {
                        string sel = mSel.Groups[1].Value;
                        var mdx = Regex.Match(sel, @"\bdx\s*=\s*([-0-9.]+)"); if (mdx.Success) dx = float.Parse(mdx.Groups[1].Value, Inv);
                        var mdy = Regex.Match(sel, @"\bdy\s*=\s*([-0-9.]+)"); if (mdy.Success) dy = float.Parse(mdy.Groups[1].Value, Inv);
                        var mdz = Regex.Match(sel, @"\bdz\s*=\s*([-0-9.]+)"); if (mdz.Success) dz = float.Parse(mdz.Groups[1].Value, Inv);
                        var mDist = Regex.Match(sel, @"\bdistance\s*=\s*\.\.([0-9.]+)");
                        if (mDist.Success && !mdx.Success)
                        {
                            float r = Math.Min(6f, float.Parse(mDist.Groups[1].Value, Inv));
                            ax -= r; az -= r; dx = r * 2f; dy = Math.Max(2f, r); dz = r * 2f;
                        }
                    }
                    float wx0 = Math.Min(mesher.MxToWx(ax), mesher.MxToWx(ax + dx + 1f)) - 14f;
                    float wx1 = Math.Max(mesher.MxToWx(ax), mesher.MxToWx(ax + dx + 1f)) + 14f;
                    float wy0 = Math.Min(mesher.MzToWy(az), mesher.MzToWy(az + dz + 1f)) - 14f;
                    float wy1 = Math.Max(mesher.MzToWy(az), mesher.MzToWy(az + dz + 1f)) + 14f;
                    float wz0 = mesher.MyToWz(ay) - 18f;
                    float wz1 = mesher.MyToWz(ay + dy + 1f) + 12f;
                    float liftVel = Math.Min(420f, 165f + amp * 30f);
                    levZones.Add(new CmdLevZone { Min = new Vec3(wx0, wy0, wz0), Max = new Vec3(wx1, wy1, wz1), LiftVel = liftVel, DurationMs = Math.Min(4000, durSec * 750) });
                    continue;
                }

                // 2. /damage ... <amount> with [dx=,dy=,dz=] selector (repeating only)
                var mDmg = Regex.Match(cmd, @"\bdamage\s+\S+\s+([0-9.]+)", RegexOptions.IgnoreCase);
                if (isRepeating && mDmg.Success)
                {
                    var mSel = Regex.Match(cmd, @"\[([^\]]+)\]");
                    if (mSel.Success)
                    {
                        string sel = mSel.Groups[1].Value;
                        var mdx = Regex.Match(sel, @"\bdx\s*=\s*([-0-9.]+)");
                        var mdy = Regex.Match(sel, @"\bdy\s*=\s*([-0-9.]+)");
                        var mdz = Regex.Match(sel, @"\bdz\s*=\s*([-0-9.]+)");
                        if (mdx.Success && mdy.Success && mdz.Success)
                        {
                            float dx = float.Parse(mdx.Groups[1].Value, Inv);
                            float dy = float.Parse(mdy.Groups[1].Value, Inv);
                            float dz = float.Parse(mdz.Groups[1].Value, Inv);
                            float rawDmg = float.Parse(mDmg.Groups[1].Value, Inv);
                            int iwDmg = (rawDmg >= 15f) ? 100 : Math.Max(8, (int)Math.Round(rawDmg * 10f));
                            float wx0 = Math.Min(mesher.MxToWx(ax), mesher.MxToWx(ax + dx + 1f));
                            float wx1 = Math.Max(mesher.MxToWx(ax), mesher.MxToWx(ax + dx + 1f));
                            float wy0 = Math.Min(mesher.MzToWy(az), mesher.MzToWy(az + dz + 1f));
                            float wy1 = Math.Max(mesher.MzToWy(az), mesher.MzToWy(az + dz + 1f));
                            float wz0 = mesher.MyToWz(ay) - 18f;
                            float wz1 = mesher.MyToWz(ay + dy + 1f) + 10f;
                            dmgZones.Add(new CmdDmgZone { Min = new Vec3(wx0, wy0, wz0), Max = new Vec3(wx1, wy1, wz1), Damage = iwDmg });
                        }
                    }
                    continue;
                }

                // 3. /particle <id> ... (20Hz repeating loop OR button-triggered one-shot burst)
                if (particles.Count < 60 && MinecraftParticleFxBuilder.TryParseParticleCommand(cmd, ax, ay, az, vol, mesher, out var pDef))
                {
                    pDef.IsOneShot = isLinkedImpulse;
                    pDef.TriggerHeadKey = isLinkedImpulse ? triggerHeadKey : -1;
                    bool dup = false;
                    foreach (var ex in particles)
                    {
                        if (ex.IsOneShot == pDef.IsOneShot && ex.TriggerHeadKey == pDef.TriggerHeadKey &&
                            ex.ParticleType == pDef.ParticleType && ex.R1 == pDef.R1 && ex.G1 == pDef.G1 && ex.B1 == pDef.B1 &&
                            (ex.Pos - pDef.Pos).Length() < 48f)
                        { dup = true; break; }
                    }
                    if (!dup) particles.Add(pDef);
                    continue;
                }

                // 4. /playsound <sound> <source> <targets> [<x> <y> <z> [vol] [pitch]] (20Hz repeating loop OR button-triggered one-shot)
                if (playSounds.Count < 24 && MinecraftSoundBuilder.TryParsePlaySoundCommand(cmd, ax, ay, az, vol, mesher, out var sDef))
                {
                    sDef.IsOneShot = isLinkedImpulse;
                    sDef.TriggerHeadKey = isLinkedImpulse ? triggerHeadKey : -1;
                    bool dup = false;
                    foreach (var ex in playSounds)
                    {
                        if (ex.IsOneShot == sDef.IsOneShot && ex.TriggerHeadKey == sDef.TriggerHeadKey &&
                            ex.SoundId == sDef.SoundId && Math.Abs(ex.Pitch - sDef.Pitch) < 0.05f &&
                            (ex.Pos - sDef.Pos).Length() < 72f)
                        { dup = true; break; }
                    }
                    if (!dup) playSounds.Add(sDef);
                    continue;
                }

                // 5. /say <message> (button/plate-triggered HUD message!)
                if (isLinkedImpulse)
                {
                    var mSay = Regex.Match(cmd, @"(?:^|\brun\s+)say\s+(.+)$", RegexOptions.IgnoreCase);
                    if (mSay.Success)
                    {
                        string msg = mSay.Groups[1].Value.Trim();
                        if (!string.IsNullOrEmpty(msg))
                            cmdSays.Add(new CmdSayDef { Text = msg, TriggerHeadKey = triggerHeadKey });
                        continue;
                    }

                    // 6. /setblock <x> <y> <z> <block> (button/plate-triggered dynamic block toggle!)
                    if (WorldMesher.TryParseSetBlock(cmd, cb.Mx, cb.My, cb.Mz, WX, WY, WZ, out int stx, out int sty, out int stz, out string sbName))
                    {
                        cmdSetBlocks.Add(new CmdSetBlockDef
                        {
                            GroupKey = vol.BlockKey(stx, sty, stz),
                            BlockName = sbName,
                            TriggerHeadKey = triggerHeadKey
                        });
                    }
                }
            }
        }

        private static void WriteScriptsAndMetadata(MapBuildConfig cfg, MinecraftWorldVolume vol, WorldMesher mesher, MeshBuildResult mesh, string mapName, string modSrc, string zoneSource, string userMapDir, List<string> customSounds, List<CmdLevZone> cmdLevZones, List<CmdDmgZone> cmdDmgZones, List<CmdParticleDef> cmdParticles, List<CmdPlaySoundDef> cmdSounds, List<CmdSayDef> cmdSays, List<CmdSetBlockDef> cmdSetBlocks)
        {
            var weatherSpots = new StringBuilder();
            if (cfg.EnableSnowFx || cfg.EnableRainFx)
            {
                // Compute actual playable ground Z from terrain columns (instead of raw WY midpoint, which is way too high on maps with tall empty sky!)
                var groundYs = new List<int>((vol.WX / 2 + 1) * (vol.WZ / 2 + 1));
                for (int gx = 0; gx < vol.WX; gx += 2)
                    for (int gz = 0; gz < vol.WZ; gz += 2)
                    {
                        for (int gy = vol.WY - 1; gy >= 0; gy--)
                        {
                            string bn = vol.Blocks[gx, gy, gz].Name;
                            if (MaterialCatalog.IsAirLike(bn) || bn == "minecraft:barrier" || bn.EndsWith("_leaves")) continue;
                            groundYs.Add(gy);
                            break;
                        }
                    }
                float loGroundZ = mesh.BzMin + 72f;
                float hiGroundZ = (mesh.BzMin + mesh.BzMax) * 0.5f;
                if (groundYs.Count > 0)
                {
                    groundYs.Sort();
                    loGroundZ = mesher.MyToWz(groundYs[(int)(groundYs.Count * 0.20f)]);
                    hiGroundZ = mesher.MyToWz(groundYs[(int)(groundYs.Count * 0.85f)]);
                }
                int lowCanopyZ = (int)Math.Round(loGroundZ + 180f);
                int highCanopyZ = (int)Math.Round(hiGroundZ + 180f);
                bool needUpperTier = (highCanopyZ - lowCanopyZ) > 320;

                // Spawn wide-canopy falling weather emitters with exact (0,0,1) UP vector + triggerFX
                // just like stock mp_subbase (snow_light_mp_subbase) & mp_underpass (rain_mp_underpass)!
                // The real $outdoor heightmap automatically stops particles under roofs/ceilings!
                int nx = Math.Max(1, (int)Math.Ceiling((mesh.BxMax - mesh.BxMin) / 1400f));
                int ny = Math.Max(1, (int)Math.Ceiling((mesh.ByMax - mesh.ByMin) / 1400f));
                for (int ix = 0; ix < nx; ix++)
                    for (int iy = 0; iy < ny; iy++)
                    {
                        int cx = (int)Math.Round(mesh.BxMin + (mesh.BxMax - mesh.BxMin) * (ix + 0.5f) / nx);
                        int cy = (int)Math.Round(mesh.ByMin + (mesh.ByMax - mesh.ByMin) * (iy + 0.5f) / ny);
                        if (cfg.EnableSnowFx)
                        {
                            weatherSpots.AppendLine(string.Format(Inv, "    fx = spawnFX( level._effect[\"snow_light\"], ({0}, {1}, {2}), (0, 0, 1) ); triggerFX( fx );", cx, cy, lowCanopyZ));
                            if (needUpperTier)
                                weatherSpots.AppendLine(string.Format(Inv, "    fx = spawnFX( level._effect[\"snow_light\"], ({0}, {1}, {2}), (0, 0, 1) ); triggerFX( fx );", cx, cy, highCanopyZ));
                        }
                        if (cfg.EnableRainFx)
                        {
                            weatherSpots.AppendLine(string.Format(Inv, "    fx = spawnFX( level._effect[\"rain_fall\"], ({0}, {1}, {2}), (0, 0, 1) ); triggerFX( fx );", cx, cy, lowCanopyZ + 120));
                            if (needUpperTier)
                                weatherSpots.AppendLine(string.Format(Inv, "    fx = spawnFX( level._effect[\"rain_fall\"], ({0}, {1}, {2}), (0, 0, 1) ); triggerFX( fx );", cx, cy, highCanopyZ + 120));
                        }
                    }

                // Ground-level rain splashes ONLY on strictly open-sky outdoor terrain (skipping any multi-block roof!)
                if (cfg.EnableRainFx)
                {
                    int step = Math.Max(16, Math.Max(vol.WX, vol.WZ) / 5);
                    for (int gx = step / 2; gx < vol.WX - 4; gx += step)
                        for (int gz = step / 2; gz < vol.WZ - 4; gz += step)
                        {
                            int topY = -1;
                            for (int gy = vol.WY - 1; gy >= 2; gy--)
                            {
                                string bn = vol.Blocks[gx, gy, gz].Name;
                                if (MaterialCatalog.IsAirLike(bn) || bn == "minecraft:barrier") continue;
                                topY = gy;
                                break;
                            }
                            if (topY < 2) continue;
                            int openBelow = 0; bool hasRoof = false;
                            for (int gy = topY - 1; gy >= 1; gy--)
                            {
                                if (MaterialCatalog.IsAirLike(vol.Blocks[gx, gy, gz].Name)) { if (++openBelow >= 2) { hasRoof = true; break; } }
                                else openBelow = 0;
                            }
                            if (hasRoof) continue;
                            int wx2 = (int)Math.Round(mesher.MxToWx(gx + 0.5f));
                            int wy2 = (int)Math.Round(mesher.MzToWy(gz + 0.5f));
                            int wz2 = (int)Math.Round(mesher.MyToWz(topY + 1));
                            weatherSpots.AppendLine(string.Format(Inv, "    fx = spawnFX( level._effect[\"rain_splash\"], ({0}, {1}, {2}), (0, 0, 1) ); triggerFX( fx );", wx2, wy2, wz2 + 2));
                        }
                }
            }

            string ambientLine = !string.IsNullOrWhiteSpace(cfg.AmbientSound) ? $"    ambientPlay(\"{cfg.AmbientSound}\");\n" : "";
            string lavaThreadLine = (mesh.LavaBoxes.Count > 0) ? "    thread lavaDamageMonitor();\n" : "";
            string waterThreadLine = (mesh.WaterBoxes.Count > 0) ? "    thread waterSwimMonitor();\n" : "";
            string soundThreadLine = (mesh.SoundEmitters.Count > 0) ? "    thread startBlockSounds();\n" : "";
            var lavaFunc = new StringBuilder();
            if (mesh.LavaBoxes.Count > 0)
            {
                lavaFunc.AppendLine("\nlavaDamageMonitor()");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    boxes = [];");
                for (int i = 0; i < mesh.LavaBoxes.Count; i++)
                {
                    var b = mesh.LavaBoxes[i];
                    lavaFunc.AppendLine(string.Format(Inv,
                        "    boxes[{0}] = spawnStruct(); boxes[{0}].mn = ({1:F1}, {2:F1}, {3:F1}); boxes[{0}].mx = ({4:F1}, {5:F1}, {6:F1});",
                        i, b.Min.X - 1f, b.Min.Y - 1f, b.Min.Z - 34f, b.Max.X + 1f, b.Max.Y + 1f, b.Max.Z - 4f));
                }
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        wait 0.25;");
                lavaFunc.AppendLine("        if ( !isDefined( level.players ) ) continue;");
                lavaFunc.AppendLine("        foreach ( p in level.players )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( !isDefined( p ) || !isAlive( p ) ) continue;");
                lavaFunc.AppendLine("            if ( isDefined( p.sessionstate ) && p.sessionstate != \"playing\" ) continue;");
                lavaFunc.AppendLine("            o = p.origin;");
                lavaFunc.AppendLine("            for ( i = 0; i < boxes.size; i++ )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                b = boxes[i];");
                lavaFunc.AppendLine("                if ( o[0] >= b.mn[0] && o[0] <= b.mx[0] && o[1] >= b.mn[1] && o[1] <= b.mx[1] && o[2] >= b.mn[2] && o[2] <= b.mx[2] )");
                lavaFunc.AppendLine("                {");
                lavaFunc.AppendLine("                    if ( isDefined( level.callbackPlayerDamage ) )");
                lavaFunc.AppendLine("                        p thread [[ level.callbackPlayerDamage ]]( p, p, 18, 0, \"MOD_TRIGGER_HURT\", \"none\", o, (0, 0, 1), \"none\", 0 );");
                lavaFunc.AppendLine("                    else");
                lavaFunc.AppendLine("                        p finishPlayerDamage( p, p, 18, 0, \"MOD_TRIGGER_HURT\", \"none\", o, (0, 0, 1), \"none\", 0, 0 );");
                lavaFunc.AppendLine("                    break;");
                lavaFunc.AppendLine("                }");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
            }
            if (mesh.WaterBoxes.Count > 0)
            {
                lavaFunc.AppendLine("\nwaterSwimMonitor()");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    boxes = [];");
                for (int i = 0; i < mesh.WaterBoxes.Count; i++)
                {
                    var b = mesh.WaterBoxes[i];
                    lavaFunc.AppendLine(string.Format(Inv,
                        "    boxes[{0}] = spawnStruct(); boxes[{0}].mn = ({1:F1}, {2:F1}, {3:F1}); boxes[{0}].mx = ({4:F1}, {5:F1}, {6:F1});",
                        i, b.Min.X - 2f, b.Min.Y - 2f, b.Min.Z - 18f, b.Max.X + 2f, b.Max.Y + 2f, b.Max.Z - 5f));
                }
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        wait 0.05;");
                lavaFunc.AppendLine("        if ( !isDefined( level.players ) ) continue;");
                lavaFunc.AppendLine("        foreach ( p in level.players )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( !isDefined( p ) || !isAlive( p ) ) continue;");
                lavaFunc.AppendLine("            if ( isDefined( p.sessionstate ) && p.sessionstate != \"playing\" ) continue;");
                lavaFunc.AppendLine("            o = p.origin;");
                lavaFunc.AppendLine("            for ( i = 0; i < boxes.size; i++ )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                b = boxes[i];");
                lavaFunc.AppendLine("                if ( o[0] >= b.mn[0] && o[0] <= b.mx[0] && o[1] >= b.mn[1] && o[1] <= b.mx[1] && o[2] >= b.mn[2] && o[2] <= b.mx[2] )");
                lavaFunc.AppendLine("                {");
                lavaFunc.AppendLine("                    v = p getVelocity();");
                lavaFunc.AppendLine("                    uz = v[2];");
                lavaFunc.AppendLine("                    if ( o[2] < b.mx[2] - 8.0 )");
                lavaFunc.AppendLine("                    {");
                lavaFunc.AppendLine("                        if ( uz < 195.0 ) uz = 195.0;");
                lavaFunc.AppendLine("                    }");
                lavaFunc.AppendLine("                    else");
                lavaFunc.AppendLine("                    {");
                lavaFunc.AppendLine("                        if ( uz < 115.0 ) uz = 115.0;");
                lavaFunc.AppendLine("                    }");
                lavaFunc.AppendLine("                    p setVelocity( (v[0] * 0.92, v[1] * 0.92, uz) );");
                lavaFunc.AppendLine("                    break;");
                lavaFunc.AppendLine("                }");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
            }
            if (mesh.SoundEmitters.Count > 0)
            {
                bool hasJukebox = mesh.SoundEmitters.Any(se => se.Alias == "mc_snd_jukebox");
                lavaFunc.AppendLine("\nstartBlockSounds()");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    wait 0.5;");
                if (hasJukebox)
                {
                    lavaFunc.AppendLine("    jbTracks = [];");
                    lavaFunc.AppendLine("    jbTracks[0] = \"mc_snd_jukebox\";");
                    lavaFunc.AppendLine("    jbTracks[1] = \"mc_snd_jukebox_1\";");
                    lavaFunc.AppendLine("    jbTracks[2] = \"mc_snd_jukebox_2\";");
                    lavaFunc.AppendLine("    jbTracks[3] = \"mc_snd_jukebox_3\";");
                    lavaFunc.AppendLine("    jbTracks[4] = \"mc_snd_jukebox_4\";");
                }
                for (int i = 0; i < mesh.SoundEmitters.Count; i++)
                {
                    var se = mesh.SoundEmitters[i];
                    if (se.Alias == "mc_snd_jukebox")
                        lavaFunc.AppendLine(string.Format(Inv,
                            "    e = spawn( \"script_origin\", ({0:F1}, {1:F1}, {2:F1}) ); e playLoopSound( jbTracks[ randomInt( jbTracks.size ) ] );",
                            se.Pos.X, se.Pos.Y, se.Pos.Z));
                    else
                        lavaFunc.AppendLine(string.Format(Inv,
                            "    e = spawn( \"script_origin\", ({0:F1}, {1:F1}, {2:F1}) ); e playLoopSound( \"{3}\" );",
                            se.Pos.X, se.Pos.Y, se.Pos.Z, se.Alias));
                }
                lavaFunc.AppendLine("}");
            }
            string levThreadLine = (cmdLevZones != null && cmdLevZones.Count > 0) ? "    thread levitationMonitor();\n" : "";
            string dmgThreadLine = (cmdDmgZones != null && cmdDmgZones.Count > 0) ? "    thread cmdDamageMonitor();\n" : "";
            if (cmdLevZones != null && cmdLevZones.Count > 0)
            {
                lavaFunc.AppendLine("\nlevitationMonitor()");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    zones = [];");
                for (int i = 0; i < cmdLevZones.Count; i++)
                {
                    var z = cmdLevZones[i];
                    lavaFunc.AppendLine(string.Format(Inv,
                        "    zones[{0}] = spawnStruct(); zones[{0}].mn = ({1:F1}, {2:F1}, {3:F1}); zones[{0}].mx = ({4:F1}, {5:F1}, {6:F1}); zones[{0}].vel = {7:F1}; zones[{0}].dur = {8};",
                        i, z.Min.X, z.Min.Y, z.Min.Z, z.Max.X, z.Max.Y, z.Max.Z, z.LiftVel, z.DurationMs));
                }
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        wait 0.05;");
                lavaFunc.AppendLine("        if ( !isDefined( level.players ) ) continue;");
                lavaFunc.AppendLine("        now = getTime();");
                lavaFunc.AppendLine("        foreach ( p in level.players )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( !isDefined( p ) || !isAlive( p ) ) continue;");
                lavaFunc.AppendLine("            if ( isDefined( p.sessionstate ) && p.sessionstate != \"playing\" ) continue;");
                lavaFunc.AppendLine("            o = p.origin;");
                lavaFunc.AppendLine("            for ( i = 0; i < zones.size; i++ )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                z = zones[i];");
                lavaFunc.AppendLine("                if ( o[0] >= z.mn[0] && o[0] <= z.mx[0] && o[1] >= z.mn[1] && o[1] <= z.mx[1] && o[2] >= z.mn[2] && o[2] <= z.mx[2] )");
                lavaFunc.AppendLine("                {");
                lavaFunc.AppendLine("                    p.mcLevUntil = now + z.dur;");
                lavaFunc.AppendLine("                    p.mcLevVel = z.vel;");
                lavaFunc.AppendLine("                    break;");
                lavaFunc.AppendLine("                }");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("            if ( isDefined( p.mcLevUntil ) && now < p.mcLevUntil )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                v = p getVelocity();");
                lavaFunc.AppendLine("                uz = p.mcLevVel;");
                lavaFunc.AppendLine("                if ( v[2] > uz ) uz = v[2];");
                lavaFunc.AppendLine("                p setVelocity( (v[0] * 0.96, v[1] * 0.96, uz) );");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
            }
            if (cmdDmgZones != null && cmdDmgZones.Count > 0)
            {
                lavaFunc.AppendLine("\ncmdDamageMonitor()");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    zones = [];");
                for (int i = 0; i < cmdDmgZones.Count; i++)
                {
                    var z = cmdDmgZones[i];
                    lavaFunc.AppendLine(string.Format(Inv,
                        "    zones[{0}] = spawnStruct(); zones[{0}].mn = ({1:F1}, {2:F1}, {3:F1}); zones[{0}].mx = ({4:F1}, {5:F1}, {6:F1}); zones[{0}].dmg = {7};",
                        i, z.Min.X, z.Min.Y, z.Min.Z, z.Max.X, z.Max.Y, z.Max.Z, z.Damage));
                }
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        wait 0.25;");
                lavaFunc.AppendLine("        if ( !isDefined( level.players ) ) continue;");
                lavaFunc.AppendLine("        foreach ( p in level.players )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( !isDefined( p ) || !isAlive( p ) ) continue;");
                lavaFunc.AppendLine("            if ( isDefined( p.sessionstate ) && p.sessionstate != \"playing\" ) continue;");
                lavaFunc.AppendLine("            o = p.origin;");
                lavaFunc.AppendLine("            for ( i = 0; i < zones.size; i++ )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                z = zones[i];");
                lavaFunc.AppendLine("                if ( o[0] >= z.mn[0] && o[0] <= z.mx[0] && o[1] >= z.mn[1] && o[1] <= z.mx[1] && o[2] >= z.mn[2] && o[2] <= z.mx[2] )");
                lavaFunc.AppendLine("                {");
                lavaFunc.AppendLine("                    if ( isDefined( level.callbackPlayerDamage ) )");
                lavaFunc.AppendLine("                        p thread [[ level.callbackPlayerDamage ]]( p, p, z.dmg, 0, \"MOD_TRIGGER_HURT\", \"none\", o, (0, 0, 1), \"none\", 0 );");
                lavaFunc.AppendLine("                    else");
                lavaFunc.AppendLine("                        p finishPlayerDamage( p, p, z.dmg, 0, \"MOD_TRIGGER_HURT\", \"none\", o, (0, 0, 1), \"none\", 0, 0 );");
                lavaFunc.AppendLine("                    break;");
                lavaFunc.AppendLine("                }");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
            }

            string redstoneThreadLine = (mesh.DynSubmodels.Count > 0) ? "    thread startRedstoneSystem();\n" : "";
            if (mesh.DynSubmodels.Count > 0)
            {
                bool hasRsSnd = customSounds != null && customSounds.Contains("mc_rs_btn_on");
                bool hasPistonSnd = customSounds != null && customSounds.Contains("mc_rs_piston_out");
                string hasRsSndStr = hasRsSnd ? "true" : "false";
                string hasPistonSndStr = hasPistonSnd ? "true" : "false";
                lavaFunc.AppendLine();
                lavaFunc.AppendLine("startRedstoneSystem()");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    wait 0.15;");
                lavaFunc.AppendLine("    movers = [];");
                lavaFunc.AppendLine("    shafts = [];");
                lavaFunc.AppendLine("    sbEnts = [];");
                // Initialize piston_shaft helpers first (hidden until piston extends)
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                {
                    var dm = mesh.DynSubmodels[d];
                    if (dm.Kind != "piston_shaft") continue;
                    lavaFunc.AppendLine(string.Format(Inv, "    sh = getEnt( \"{0}\", \"targetname\" );", dm.TargetName));
                    lavaFunc.AppendLine("    if ( isDefined( sh ) ) { sh hide(); sh notSolid(); shafts[" + d + "] = sh; }");
                }
                // Initialize /setblock state brushmodels (hide any non-initial states!)
                var sbIndicesByGroup = new Dictionary<int, List<int>>();
                var sbIndexByGroupState = new Dictionary<(int, string), int>();
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                {
                    var dm = mesh.DynSubmodels[d];
                    if (dm.Kind != "setblock") continue;
                    if (!sbIndicesByGroup.TryGetValue(dm.SetBlockGroupKey, out var gl)) { gl = new List<int>(); sbIndicesByGroup[dm.SetBlockGroupKey] = gl; }
                    gl.Add(d);
                    sbIndexByGroupState[(dm.SetBlockGroupKey, dm.SetBlockStateName)] = d;
                    lavaFunc.AppendLine(string.Format(Inv, "    sb = getEnt( \"{0}\", \"targetname\" );", dm.TargetName));
                    lavaFunc.AppendLine("    if ( isDefined( sb ) )");
                    lavaFunc.AppendLine("    {");
                    lavaFunc.AppendLine(string.Format(Inv, "        sb.mcClosedMin = ({0:F1}, {1:F1}, {2:F1});", dm.ClosedMin.X, dm.ClosedMin.Y, dm.ClosedMin.Z));
                    lavaFunc.AppendLine(string.Format(Inv, "        sb.mcClosedMax = ({0:F1}, {1:F1}, {2:F1});", dm.ClosedMax.X, dm.ClosedMax.Y, dm.ClosedMax.Z));
                    if (!dm.InitiallyVisible)
                    {
                        lavaFunc.AppendLine("        sb hide();");
                        lavaFunc.AppendLine("        sb notSolid();");
                    }
                    lavaFunc.AppendLine($"        sbEnts[{d}] = sb;");
                    lavaFunc.AppendLine("    }");
                }
                // Initialize movable submodels (doors, trapdoors, piston_head, piston_block)
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                {
                    var dm = mesh.DynSubmodels[d];
                    if (dm.Kind != "door" && dm.Kind != "trapdoor" && dm.Kind != "piston_head" && dm.Kind != "piston_block") continue;
                    lavaFunc.AppendLine(string.Format(Inv, "    m = getEnt( \"{0}\", \"targetname\" );", dm.TargetName));
                    lavaFunc.AppendLine("    if ( isDefined( m ) )");
                    lavaFunc.AppendLine("    {");
                    lavaFunc.AppendLine($"        m.mcKind = \"{dm.Kind}\";");
                    lavaFunc.AppendLine(string.Format(Inv, "        m.mcOpenAngles = ({0:F1}, {1:F1}, {2:F1});", dm.OpenAngles.X, dm.OpenAngles.Y, dm.OpenAngles.Z));
                    lavaFunc.AppendLine("        m.mcClosedPos = m.origin;");
                    lavaFunc.AppendLine(string.Format(Inv, "        m.mcOpenPos = m.origin + ({0:F2}, {1:F2}, {2:F2});", dm.OpenMove.X, dm.OpenMove.Y, dm.OpenMove.Z));
                    lavaFunc.AppendLine($"        m.mcInitOpen = {(dm.InitiallyOpen ? "true" : "false")};");
                    lavaFunc.AppendLine($"        m.mcIsOpen = {(dm.InitiallyOpen ? "true" : "false")};");
                    lavaFunc.AppendLine($"        m.mcIsIron = {(dm.IsIron ? "true" : "false")};");
                    lavaFunc.AppendLine($"        m.mcIsSticky = {(dm.IsSticky ? "true" : "false")};");
                    lavaFunc.AppendLine($"        m.mcKeepSolidOpen = {(dm.KeepSolidWhenOpen ? "true" : "false")};");
                    lavaFunc.AppendLine(string.Format(Inv, "        m.mcClosedMin = ({0:F1}, {1:F1}, {2:F1});", dm.ClosedMin.X, dm.ClosedMin.Y, dm.ClosedMin.Z));
                    lavaFunc.AppendLine(string.Format(Inv, "        m.mcClosedMax = ({0:F1}, {1:F1}, {2:F1});", dm.ClosedMax.X, dm.ClosedMax.Y, dm.ClosedMax.Z));
                    lavaFunc.AppendLine(string.Format(Inv, "        m.mcOpenMin = ({0:F1}, {1:F1}, {2:F1});", dm.OpenMin.X, dm.OpenMin.Y, dm.OpenMin.Z));
                    lavaFunc.AppendLine(string.Format(Inv, "        m.mcOpenMax = ({0:F1}, {1:F1}, {2:F1});", dm.OpenMax.X, dm.OpenMax.Y, dm.OpenMax.Z));
                    lavaFunc.AppendLine($"        m.mcHasSnd = {hasRsSndStr};");
                    lavaFunc.AppendLine($"        m.mcHasPistonSnd = {hasPistonSndStr};");
                    if (dm.Kind == "piston_head" && dm.PairedShaftIdx >= 0)
                        lavaFunc.AppendLine($"        if ( isDefined( shafts[{dm.PairedShaftIdx}] ) ) m.mcShaft = shafts[{dm.PairedShaftIdx}];");
                    lavaFunc.AppendLine("        m.mcRefCount = 0;");
                    if (dm.InitiallyOpen && !dm.KeepSolidWhenOpen) lavaFunc.AppendLine("        m notSolid();");
                    lavaFunc.AppendLine($"        movers[{d}] = m;");
                    lavaFunc.AppendLine("    }");
                }
                for (int d = 0; d < mesh.DynSubmodels.Count; d++)
                {
                    var dm = mesh.DynSubmodels[d];
                    if (dm.Kind != "button" && dm.Kind != "plate") continue;
                    lavaFunc.AppendLine(string.Format(Inv, "    t = getEnt( \"{0}\", \"targetname\" );", dm.TargetName));
                    lavaFunc.AppendLine("    if ( isDefined( t ) )");
                    lavaFunc.AppendLine("    {");
                    lavaFunc.AppendLine("        tgts = [];");
                    foreach (int ti in dm.LinkedTargetIndices)
                        lavaFunc.AppendLine($"        if ( isDefined( movers[{ti}] ) ) tgts[tgts.size] = movers[{ti}];");
                    lavaFunc.AppendLine("        fxList = [];");
                    if (cmdParticles != null && dm.LinkedCmdHeadKeys != null && dm.LinkedCmdHeadKeys.Count > 0)
                    {
                        foreach (var cp in cmdParticles)
                        {
                            if (!cp.IsOneShot || string.IsNullOrEmpty(cp.FxKey)) continue;
                            if (!dm.LinkedCmdHeadKeys.Contains(cp.TriggerHeadKey)) continue;
                            lavaFunc.AppendLine(string.Format(Inv,
                                "        f = spawnStruct(); f.key = \"{0}\"; f.pos = ({1:F1}, {2:F1}, {3:F1}); fxList[fxList.size] = f;",
                                cp.FxKey, cp.Pos.X, cp.Pos.Y, cp.Pos.Z));
                        }
                    }
                    lavaFunc.AppendLine("        sndList = [];");
                    if (cmdSounds != null && dm.LinkedCmdHeadKeys != null && dm.LinkedCmdHeadKeys.Count > 0)
                    {
                        foreach (var cs in cmdSounds)
                        {
                            if (!cs.IsOneShot || string.IsNullOrEmpty(cs.Alias)) continue;
                            if (!dm.LinkedCmdHeadKeys.Contains(cs.TriggerHeadKey)) continue;
                            lavaFunc.AppendLine(string.Format(Inv,
                                "        s = spawnStruct(); s.alias = \"{0}\"; s.org = spawn( \"script_origin\", ({1:F1}, {2:F1}, {3:F1}) ); sndList[sndList.size] = s;",
                                cs.Alias, cs.Pos.X, cs.Pos.Y, cs.Pos.Z));
                        }
                    }
                    lavaFunc.AppendLine("        sayList = [];");
                    if (cmdSays != null && dm.LinkedCmdHeadKeys != null && dm.LinkedCmdHeadKeys.Count > 0)
                    {
                        foreach (var sy in cmdSays)
                        {
                            if (!dm.LinkedCmdHeadKeys.Contains(sy.TriggerHeadKey)) continue;
                            string safeMsg = sy.Text.Replace("\\", "\\\\").Replace("\"", "'").Replace("\r", "").Replace("\n", " ");
                            lavaFunc.AppendLine($"        sayList[sayList.size] = \"{safeMsg}\";");
                        }
                    }
                    lavaFunc.AppendLine("        sbList = [];");
                    if (cmdSetBlocks != null && dm.LinkedCmdHeadKeys != null && dm.LinkedCmdHeadKeys.Count > 0)
                    {
                        foreach (var csb in cmdSetBlocks)
                        {
                            if (!dm.LinkedCmdHeadKeys.Contains(csb.TriggerHeadKey)) continue;
                            if (!sbIndicesByGroup.TryGetValue(csb.GroupKey, out var grp)) continue;
                            lavaFunc.AppendLine("        sba = spawnStruct(); sba.group = [];");
                            foreach (int gidx in grp)
                                lavaFunc.AppendLine($"        if ( isDefined( sbEnts[{gidx}] ) ) sba.group[sba.group.size] = sbEnts[{gidx}];");
                            if (!MaterialCatalog.IsAirLike(csb.BlockName) && sbIndexByGroupState.TryGetValue((csb.GroupKey, csb.BlockName), out int tidx))
                                lavaFunc.AppendLine($"        if ( isDefined( sbEnts[{tidx}] ) ) sba.target = sbEnts[{tidx}];");
                            lavaFunc.AppendLine("        sbList[sbList.size] = sba;");
                        }
                    }
                    lavaFunc.AppendLine("        if ( tgts.size > 0 || fxList.size > 0 || sndList.size > 0 || sayList.size > 0 || sbList.size > 0 )");
                    if (dm.Kind == "button")
                        lavaFunc.AppendLine(string.Format(Inv, "            thread mcRedstoneButtonThink( t, tgts, fxList, sndList, sayList, sbList, ({0:F2}, {1:F2}, {2:F2}), {3:F2}, {4} );",
                            dm.OpenMove.X, dm.OpenMove.Y, dm.OpenMove.Z, dm.HoldSeconds, hasRsSndStr));
                    else
                        lavaFunc.AppendLine(string.Format(Inv, "            thread mcRedstonePlateThink( t, tgts, fxList, sndList, sayList, sbList, ({0:F2}, {1:F2}, {2:F2}), ({3:F1}, {4:F1}, {5:F1}), ({6:F1}, {7:F1}, {8:F1}), {9:F2}, {10} );",
                            dm.OpenMove.X, dm.OpenMove.Y, dm.OpenMove.Z,
                            dm.PlateMin.X, dm.PlateMin.Y, dm.PlateMin.Z,
                            dm.PlateMax.X, dm.PlateMax.Y, dm.PlateMax.Z,
                            dm.HoldSeconds, hasRsSndStr));
                    lavaFunc.AppendLine("    }");
                }
                lavaFunc.AppendLine("}");
                lavaFunc.AppendLine();
                lavaFunc.AppendLine("mcRedstoneApplySetBlock( sb )");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    for ( j = 0; j < sb.group.size; j++ )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        ent = sb.group[j];");
                lavaFunc.AppendLine("        ent notify( \"mc_rs_state\" );");
                lavaFunc.AppendLine("        if ( isDefined( sb.target ) && ent == sb.target )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            ent show();");
                lavaFunc.AppendLine("            ent thread mcRedstoneResolid( ent.mcClosedMin, ent.mcClosedMax );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        else");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            ent hide();");
                lavaFunc.AppendLine("            ent notSolid();");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
                lavaFunc.AppendLine();
                lavaFunc.AppendLine("mcRedstoneButtonDamageWatch( btn )");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    btn setCanDamage( true );");
                lavaFunc.AppendLine("    btn.health = 999999;");
                lavaFunc.AppendLine("    btn.mcLastHitTime = 0;");
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        btn waittill( \"damage\", amount, attacker, dir, point, meansOfDeath );");
                lavaFunc.AppendLine("        btn.health = 999999;");
                lavaFunc.AppendLine("        btn.mcLastHitTime = getTime();");
                lavaFunc.AppendLine("        btn notify( \"mc_btn_hit\" );");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
                lavaFunc.AppendLine();
                lavaFunc.AppendLine("mcRedstoneButtonThink( btn, targets, fxList, sndList, sayList, sbList, openMove, holdSec, hasSnd )");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    closedPos = btn.origin;");
                lavaFunc.AppendLine("    pressedPos = closedPos + openMove;");
                lavaFunc.AppendLine("    holdMs = int( holdSec * 1000 );");
                lavaFunc.AppendLine("    btn thread mcRedstoneButtonDamageWatch( btn );");
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        btn waittill( \"mc_btn_hit\" );");
                lavaFunc.AppendLine("        btn moveTo( pressedPos, 0.08 );");
                lavaFunc.AppendLine("        if ( hasSnd ) btn playSound( \"mc_rs_btn_on\" );");
                lavaFunc.AppendLine("        for ( i = 0; i < fxList.size; i++ )");
                lavaFunc.AppendLine("            playFX( level._effect[ fxList[i].key ], fxList[i].pos, (1, 0, 0), (0, 0, 1) );");
                lavaFunc.AppendLine("        for ( i = 0; i < sndList.size; i++ )");
                lavaFunc.AppendLine("            sndList[i].org playSound( sndList[i].alias );");
                lavaFunc.AppendLine("        for ( i = 0; i < sayList.size; i++ )");
                lavaFunc.AppendLine("            iPrintLn( sayList[i] );");
                lavaFunc.AppendLine("        for ( i = 0; i < sbList.size; i++ )");
                lavaFunc.AppendLine("            mcRedstoneApplySetBlock( sbList[i] );");
                lavaFunc.AppendLine("        for ( i = 0; i < targets.size; i++ )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            targets[i].mcRefCount++;");
                lavaFunc.AppendLine("            mcRedstoneUpdateMover( targets[i] );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        while ( getTime() - btn.mcLastHitTime < holdMs )");
                lavaFunc.AppendLine("            wait 0.1;");
                lavaFunc.AppendLine("        btn moveTo( closedPos, 0.08 );");
                lavaFunc.AppendLine("        if ( hasSnd ) btn playSound( \"mc_rs_btn_off\" );");
                lavaFunc.AppendLine("        for ( i = 0; i < targets.size; i++ )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            targets[i].mcRefCount--;");
                lavaFunc.AppendLine("            if ( targets[i].mcRefCount < 0 ) targets[i].mcRefCount = 0;");
                lavaFunc.AppendLine("            mcRedstoneUpdateMover( targets[i] );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
                lavaFunc.AppendLine();
                lavaFunc.AppendLine("mcRedstonePlateThink( plt, targets, fxList, sndList, sayList, sbList, openMove, mn, mx, holdSec, hasSnd )");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    plt notSolid();");
                lavaFunc.AppendLine("    upPos = plt.origin;");
                lavaFunc.AppendLine("    downPos = upPos + openMove;");
                lavaFunc.AppendLine("    pressed = false;");
                lavaFunc.AppendLine("    lastStepTime = 0;");
                lavaFunc.AppendLine("    holdMs = int( holdSec * 1000 );");
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        wait 0.05;");
                lavaFunc.AppendLine("        occupied = false;");
                lavaFunc.AppendLine("        if ( isDefined( level.players ) )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            foreach ( p in level.players )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                if ( !isDefined( p ) || !isAlive( p ) ) continue;");
                lavaFunc.AppendLine("                if ( isDefined( p.sessionstate ) && p.sessionstate != \"playing\" ) continue;");
                lavaFunc.AppendLine("                o = p.origin;");
                lavaFunc.AppendLine("                if ( o[0] >= mn[0] && o[0] <= mx[0] && o[1] >= mn[1] && o[1] <= mx[1] && o[2] >= mn[2] && o[2] <= mx[2] )");
                lavaFunc.AppendLine("                {");
                lavaFunc.AppendLine("                    occupied = true;");
                lavaFunc.AppendLine("                    break;");
                lavaFunc.AppendLine("                }");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        if ( occupied )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            lastStepTime = getTime();");
                lavaFunc.AppendLine("            if ( !pressed )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                pressed = true;");
                lavaFunc.AppendLine("                plt moveTo( downPos, 0.06 );");
                lavaFunc.AppendLine("                if ( hasSnd ) plt playSound( \"mc_rs_btn_on\" );");
                lavaFunc.AppendLine("                for ( i = 0; i < fxList.size; i++ )");
                lavaFunc.AppendLine("                    playFX( level._effect[ fxList[i].key ], fxList[i].pos, (1, 0, 0), (0, 0, 1) );");
                lavaFunc.AppendLine("                for ( i = 0; i < sndList.size; i++ )");
                lavaFunc.AppendLine("                    sndList[i].org playSound( sndList[i].alias );");
                lavaFunc.AppendLine("                for ( i = 0; i < sayList.size; i++ )");
                lavaFunc.AppendLine("                    iPrintLn( sayList[i] );");
                lavaFunc.AppendLine("                for ( i = 0; i < sbList.size; i++ )");
                lavaFunc.AppendLine("                    mcRedstoneApplySetBlock( sbList[i] );");
                lavaFunc.AppendLine("                for ( i = 0; i < targets.size; i++ )");
                lavaFunc.AppendLine("                {");
                lavaFunc.AppendLine("                    targets[i].mcRefCount++;");
                lavaFunc.AppendLine("                    mcRedstoneUpdateMover( targets[i] );");
                lavaFunc.AppendLine("                }");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        else if ( pressed && ( getTime() - lastStepTime >= holdMs ) )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            pressed = false;");
                lavaFunc.AppendLine("            plt moveTo( upPos, 0.06 );");
                lavaFunc.AppendLine("            if ( hasSnd ) plt playSound( \"mc_rs_btn_off\" );");
                lavaFunc.AppendLine("            for ( i = 0; i < targets.size; i++ )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                targets[i].mcRefCount--;");
                lavaFunc.AppendLine("                if ( targets[i].mcRefCount < 0 ) targets[i].mcRefCount = 0;");
                lavaFunc.AppendLine("                mcRedstoneUpdateMover( targets[i] );");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
                lavaFunc.AppendLine();
                lavaFunc.AppendLine("mcRedstoneUpdateMover( m )");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    wantOpen = m.mcInitOpen;");
                lavaFunc.AppendLine("    if ( m.mcRefCount > 0 ) wantOpen = !m.mcInitOpen;");
                lavaFunc.AppendLine("    if ( wantOpen == m.mcIsOpen ) return;");
                lavaFunc.AppendLine("    m.mcIsOpen = wantOpen;");
                lavaFunc.AppendLine("    m notify( \"mc_rs_state\" );");
                lavaFunc.AppendLine("    if ( m.mcKind == \"piston_head\" )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        m notSolid();");
                lavaFunc.AppendLine("        if ( wantOpen )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( m.mcHasPistonSnd ) m playSound( \"mc_rs_piston_out\" );");
                lavaFunc.AppendLine("            if ( isDefined( m.mcShaft ) ) m.mcShaft show();");
                lavaFunc.AppendLine("            m moveTo( m.mcOpenPos, 0.12 );");
                lavaFunc.AppendLine("            m thread mcRedstoneResolid( m.mcOpenMin, m.mcOpenMax );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        else");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( m.mcHasPistonSnd ) m playSound( \"mc_rs_piston_in\" );");
                lavaFunc.AppendLine("            if ( isDefined( m.mcShaft ) ) m.mcShaft hide();");
                lavaFunc.AppendLine("            m moveTo( m.mcClosedPos, 0.12 );");
                lavaFunc.AppendLine("            m thread mcRedstoneResolid( m.mcClosedMin, m.mcClosedMax );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        return;");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("    if ( m.mcKind == \"piston_block\" )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        if ( wantOpen )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            m notSolid();");
                lavaFunc.AppendLine("            m moveTo( m.mcOpenPos, 0.12 );");
                lavaFunc.AppendLine("            m thread mcRedstoneResolid( m.mcOpenMin, m.mcOpenMax );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        else if ( m.mcIsSticky )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            m notSolid();");
                lavaFunc.AppendLine("            m moveTo( m.mcClosedPos, 0.12 );");
                lavaFunc.AppendLine("            m thread mcRedstoneResolid( m.mcClosedMin, m.mcClosedMax );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        return;");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("    m notSolid();");
                lavaFunc.AppendLine("    if ( wantOpen )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        if ( m.mcHasSnd )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( m.mcIsIron ) m playSound( \"mc_rs_iron_open\" );");
                lavaFunc.AppendLine("            else m playSound( \"mc_rs_wood_open\" );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        if ( m.mcInitOpen ) m rotateTo( (0, 0, 0), 0.22 );");
                lavaFunc.AppendLine("        else m rotateTo( m.mcOpenAngles, 0.22 );");
                lavaFunc.AppendLine("        if ( m.mcKeepSolidOpen )");
                lavaFunc.AppendLine("            m thread mcRedstoneResolid( m.mcOpenMin, m.mcOpenMax );");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("    else");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        if ( m.mcHasSnd )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            if ( m.mcIsIron ) m playSound( \"mc_rs_iron_close\" );");
                lavaFunc.AppendLine("            else m playSound( \"mc_rs_wood_close\" );");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        if ( m.mcInitOpen ) m rotateTo( m.mcOpenAngles, 0.22 );");
                lavaFunc.AppendLine("        else m rotateTo( (0, 0, 0), 0.22 );");
                lavaFunc.AppendLine("        m thread mcRedstoneResolid( m.mcClosedMin, m.mcClosedMax );");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
                lavaFunc.AppendLine();
                lavaFunc.AppendLine("mcRedstoneResolid( mn, mx )");
                lavaFunc.AppendLine("{");
                lavaFunc.AppendLine("    self endon( \"mc_rs_state\" );");
                lavaFunc.AppendLine("    wait 0.22;");
                lavaFunc.AppendLine("    for ( ;; )");
                lavaFunc.AppendLine("    {");
                lavaFunc.AppendLine("        blocked = false;");
                lavaFunc.AppendLine("        if ( isDefined( level.players ) )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            foreach ( p in level.players )");
                lavaFunc.AppendLine("            {");
                lavaFunc.AppendLine("                if ( !isDefined( p ) || !isAlive( p ) ) continue;");
                lavaFunc.AppendLine("                if ( isDefined( p.sessionstate ) && p.sessionstate != \"playing\" ) continue;");
                lavaFunc.AppendLine("                o = p.origin;");
                lavaFunc.AppendLine("                ph = 72;");
                lavaFunc.AppendLine("                st = p getStance();");
                lavaFunc.AppendLine("                if ( st == \"crouch\" ) ph = 52;");
                lavaFunc.AppendLine("                else if ( st == \"prone\" ) ph = 31;");
                lavaFunc.AppendLine("                if ( o[0] >= mn[0] - 17 && o[0] <= mx[0] + 17 && o[1] >= mn[1] - 17 && o[1] <= mx[1] + 17 && ( o[2] + ph ) > mn[2] && o[2] < mx[2] + 2 )");
                lavaFunc.AppendLine("                {");
                lavaFunc.AppendLine("                    blocked = true;");
                lavaFunc.AppendLine("                    break;");
                lavaFunc.AppendLine("                }");
                lavaFunc.AppendLine("            }");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        if ( !blocked )");
                lavaFunc.AppendLine("        {");
                lavaFunc.AppendLine("            self solid();");
                lavaFunc.AppendLine("            return;");
                lavaFunc.AppendLine("        }");
                lavaFunc.AppendLine("        wait 0.1;");
                lavaFunc.AppendLine("    }");
                lavaFunc.AppendLine("}");
            }

            int compassRange = (int)Math.Max(1800, Math.Max(vol.WX, vol.WZ) * cfg.BlockScale * 1.05f);
            string mapGsc = $@"main()
{{
    precacheModel(""prop_suitcase_bomb"");

    maps\mp\{mapName}_fx::main();
    maps\createart\{mapName}_art::main();
    maps\mp\_load::main();

    maps\mp\_compass::setupMiniMap(""compass_map_{mapName}"");
{ambientLine}{lavaThreadLine}{waterThreadLine}{soundThreadLine}{levThreadLine}{dmgThreadLine}{redstoneThreadLine}
    game[""attackers""] = ""axis"";
    game[""defenders""] = ""allies"";

    setdvar(""r_specularcolorscale"", ""1"");
    setdvar(""r_glowbloomintensity0"", "".08"");
    setdvar(""r_glowbloomintensity1"", "".08"");
    setdvar(""r_glowskybleedintensity0"", "".15"");
    setdvar(""compassmaxrange"", ""{compassRange}"");
}}
{lavaFunc}";
            var fxLoad = new StringBuilder();
            var fxBody = new StringBuilder();
            var csvFxSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (cfg.EnableSnowFx)
            {
                fxLoad.AppendLine("    level._effect[\"snow_light\"] = loadfx(\"snow/snow_light_mp_subbase\");");
                csvFxSet.Add("snow/snow_light_mp_subbase");
            }
            if (cfg.EnableRainFx)
            {
                fxLoad.AppendLine("    level._effect[\"rain_fall\"]   = loadfx(\"weather/rain_mp_underpass\");");
                fxLoad.AppendLine("    level._effect[\"rain_splash\"] = loadfx(\"weather/rain_splash_lite_128x128\");");
                csvFxSet.Add("weather/rain_mp_underpass");
                csvFxSet.Add("weather/rain_splash_lite_128x128");
            }
            if (weatherSpots.Length > 0) fxBody.Append(weatherSpots);
            if (cmdParticles != null && cmdParticles.Count > 0)
            {
                var loadedKeys = new HashSet<string>();
                foreach (var cp in cmdParticles)
                {
                    if (string.IsNullOrEmpty(cp.FxKey) || string.IsNullOrEmpty(cp.FxPath)) continue;
                    if (loadedKeys.Add(cp.FxKey))
                    {
                        fxLoad.AppendLine($"    level._effect[\"{cp.FxKey}\"] = loadfx(\"{cp.FxPath}\");");
                        csvFxSet.Add(cp.FxPath);
                    }
                    if (!cp.IsOneShot)
                        fxBody.AppendLine(string.Format(Inv, "    fx = spawnFX( level._effect[\"{0}\"], ({1:F1}, {2:F1}, {3:F1}), (1, 0, 0), (0, 0, 1) ); triggerFX( fx );", cp.FxKey, cp.Pos.X, cp.Pos.Y, cp.Pos.Z));
                }
            }
            string fxGsc;
            if (fxBody.Length > 0)
                fxGsc = "main()\n{\n" + fxLoad + "    thread startWeatherAmbient();\n}\n\nstartWeatherAmbient()\n{\n    wait 0.5;\n" + fxBody + "}\n";
            else if (fxLoad.Length > 0)
                fxGsc = "main()\n{\n" + fxLoad + "}\n";
            else
                fxGsc = "main()\n{\n}\n";

            string artGsc = cfg.EnableFog
                ? string.Format(Inv, "main()\n{{\n    level.tweakfile = true;\n    setExpFog({0}, {1}, {2:F2}, {3:F2}, {4:F2}, {5:F2}, 0);\n}}\n", cfg.FogStart, cfg.FogHalfDist, cfg.FogR, cfg.FogG, cfg.FogB, cfg.FogMaxOpacity)
                : "main()\n{\n}\n";

            File.WriteAllText(Path.Combine(modSrc, "maps", "mp", mapName + ".gsc"), mapGsc, Encoding.ASCII);
            File.WriteAllText(Path.Combine(modSrc, "maps", "mp", mapName + "_fx.gsc"), fxGsc, Encoding.ASCII);
            File.WriteAllText(Path.Combine(modSrc, "maps", "createart", mapName + "_art.gsc"), artGsc, Encoding.ASCII);
            File.WriteAllText(Path.Combine(modSrc, "maps", "createfx", mapName + "_fx.gsc"), "//_createfx generated. Do not touch!!\n#include common_scripts\\utility;\n#include common_scripts\\_createfx;\n\nmain()\n{\n}\n", Encoding.ASCII);

            string visionTxt = "r_glow \"1\"\nr_glowRadius0 \"5\"\nr_glowBloomCutoff \"0.95\"\nr_glowBloomDesaturation \"0.75\"\nr_glowBloomIntensity0 \"0.08\"\nr_glowBloomIntensity1 \"0.08\"\nr_glowSkyBleedIntensity0 \"0.15\"\nr_filmEnable \"1\"\nr_filmContrast \"1.04\"\nr_filmBrightness \"0.0\"\nr_filmDesaturation \"0.05\"\nr_filmDesaturationDark \"0.05\"\nr_filmInvert \"0\"\nr_filmLightTint \"1.0 1.0 1.02\"\nr_filmMediumTint \"0.98 0.99 1.01\"\nr_filmDarkTint \"0.95 0.97 1.0\"\n";
            File.WriteAllText(Path.Combine(modSrc, "vision", mapName + ".vision"), visionTxt, Encoding.ASCII);

            var csv = new StringBuilder();
            csv.AppendLine($"col_map_mp,maps/mp/{mapName}.d3dbsp");
            csv.AppendLine($"com_map,maps/mp/{mapName}.d3dbsp");
            csv.AppendLine($"fx_map,maps/mp/{mapName}.d3dbsp");
            csv.AppendLine($"game_map_mp,maps/mp/{mapName}.d3dbsp");
            csv.AppendLine($"gfx_map,maps/mp/{mapName}.d3dbsp");
            csv.AppendLine($"rawfile,maps/mp/{mapName}.gsc");
            csv.AppendLine($"rawfile,maps/mp/{mapName}_fx.gsc");
            csv.AppendLine($"rawfile,maps/createfx/{mapName}_fx.gsc");
            csv.AppendLine($"rawfile,maps/createart/{mapName}_art.gsc");
            csv.AppendLine($"rawfile,vision/{mapName}.vision");
            csv.AppendLine($"material,compass_map_{mapName}");
            foreach (var fxPath in csvFxSet)
                csv.AppendLine("fx," + fxPath);
            if (customSounds != null)
                foreach (var sa in customSounds) csv.AppendLine("sound," + sa);
            csv.AppendLine("techset,wc_l_hsm_r0c0s0.3x");
            csv.AppendLine("techset,wc_l_sm_r0c0s0.3x");
            csv.AppendLine("techset,wc_l_hsm_b0c0s0.3x");
            csv.AppendLine("techset,wc_l_sm_b0c0s0.3x");
            csv.AppendLine("techset,wc_sky.3x");
            File.WriteAllText(Path.Combine(zoneSource, mapName + ".csv"), csv.ToString(), Encoding.ASCII);
            File.WriteAllText(Path.Combine(zoneSource, mapName + "_load.csv"), "material,$levelbriefing\n", Encoding.ASCII);

            string useTz = cfg.UseTeamZones ? "\tuseteamzones\t\"true\"\n" : "";
            string arena = $@"{{
	map	""{mapName}""
	longname	""{cfg.DisplayName.Replace("\"", "'")}""
	gametype	""{cfg.Gametypes}""
	description	""{cfg.Description.Replace("\"", "'")}""
	mapimage	""loadscreen_{mapName}""
	allieschar	""{cfg.AlliesChar}""
	axischar	""{cfg.AxisChar}""
	environment	""{cfg.Environment}""
{useTz}	mapoverlay	""compass_map_{mapName}""
}}
";
            File.WriteAllText(Path.Combine(userMapDir, mapName + ".arena"), arena, Encoding.ASCII);
        }
    }
}
