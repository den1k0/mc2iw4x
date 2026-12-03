using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Nbt
{
    public sealed class WorldDimensionInfo
    {
        public string Label { get; set; }
        public string RegionDir { get; set; }
        public string EntitiesDir { get; set; }
        public int RegionFileCount { get; set; }
        public override string ToString() => $"{Label} ({RegionFileCount} regions)";
    }

    public sealed class MinecraftSaveInfo
    {
        public string WorldDir { get; set; }
        public string FolderName { get; set; }
        public string WorldName { get; set; }
        public string IconPath { get; set; }
        public int SpawnX { get; set; }
        public int SpawnZ { get; set; }
        public DateTime LastModified { get; set; }
        public List<WorldDimensionInfo> Dimensions { get; set; } = new List<WorldDimensionInfo>();
    }

    public static class AnvilWorldReader
    {
        public static string DetectDefaultSavesDir()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string cand = Path.Combine(appData, ".minecraft", "saves");
            return Directory.Exists(cand) ? cand : appData;
        }

        public static List<MinecraftSaveInfo> DiscoverSaves(string savesRoot)
        {
            var list = new List<MinecraftSaveInfo>();
            if (string.IsNullOrWhiteSpace(savesRoot) || !Directory.Exists(savesRoot)) return list;

            foreach (string dir in Directory.GetDirectories(savesRoot))
            {
                try
                {
                    var dims = DiscoverDimensions(dir);
                    if (dims.Count == 0) continue;

                    string folderName = Path.GetFileName(dir);
                    string worldName = StripFormattingCodes(folderName);
                    int spawnX = 0, spawnZ = 0;
                    DateTime lastMod = Directory.GetLastWriteTime(dir);

                    string levelDat = Path.Combine(dir, "level.dat");
                    if (File.Exists(levelDat))
                    {
                        lastMod = File.GetLastWriteTime(levelDat);
                        try
                        {
                            var root = NbtReader.ReadFile(levelDat);
                            var data = root.ContainsKey("Data") && root["Data"] is Dictionary<string, object> d ? d : root;
                            if (data.TryGetValue("LevelName", out var ln) && ln != null && !string.IsNullOrWhiteSpace(ln.ToString()))
                                worldName = StripFormattingCodes(ln.ToString());
                            if (data.TryGetValue("SpawnX", out var sx)) spawnX = Convert.ToInt32(sx);
                            if (data.TryGetValue("SpawnZ", out var sz)) spawnZ = Convert.ToInt32(sz);
                            else if (data.TryGetValue("spawn", out var spObj) && spObj is Dictionary<string, object> spDict &&
                                     spDict.TryGetValue("pos", out var spPos) && spPos is int[] arr && arr.Length >= 3)
                            {
                                spawnX = arr[0]; spawnZ = arr[2];
                            }
                        }
                        catch { }
                    }

                    string iconPath = Path.Combine(dir, "icon.png");
                    list.Add(new MinecraftSaveInfo
                    {
                        WorldDir = dir,
                        FolderName = folderName,
                        WorldName = string.IsNullOrWhiteSpace(worldName) ? folderName : worldName,
                        IconPath = File.Exists(iconPath) ? iconPath : null,
                        SpawnX = spawnX,
                        SpawnZ = spawnZ,
                        LastModified = lastMod,
                        Dimensions = dims
                    });
                }
                catch { }
            }

            return list.OrderByDescending(s => s.LastModified).ToList();
        }

        public static List<WorldDimensionInfo> DiscoverDimensions(string worldDir)
        {
            var dims = new List<WorldDimensionInfo>();
            var addedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string, string> tryAdd = (label, regDir) =>
            {
                if (!Directory.Exists(regDir)) return;
                string full = Path.GetFullPath(regDir);
                if (!addedPaths.Add(full)) return;
                var mcas = Directory.GetFiles(regDir, "r.*.*.mca").Where(f => new FileInfo(f).Length >= 4096).ToArray();
                if (mcas.Length == 0) return;
                string parent = Path.GetDirectoryName(regDir);
                string entDir = Path.Combine(parent, "entities");
                dims.Add(new WorldDimensionInfo
                {
                    Label = label,
                    RegionDir = regDir,
                    EntitiesDir = Directory.Exists(entDir) ? entDir : "",
                    RegionFileCount = mcas.Length
                });
            };

            // Both Minecraft 26.x (dimensions/minecraft/overworld/region) and classic 1.13-1.21.x (region, DIM-1, DIM1)
            tryAdd("Overworld", Path.Combine(worldDir, "dimensions", "minecraft", "overworld", "region"));
            tryAdd("Overworld", Path.Combine(worldDir, "region"));
            tryAdd("The Nether", Path.Combine(worldDir, "dimensions", "minecraft", "the_nether", "region"));
            tryAdd("The Nether", Path.Combine(worldDir, "DIM-1", "region"));
            tryAdd("The End", Path.Combine(worldDir, "dimensions", "minecraft", "the_end", "region"));
            tryAdd("The End", Path.Combine(worldDir, "DIM1", "region"));

            // Custom datapack dimensions under dimensions/<namespace>/<name>/region
            string dimsRoot = Path.Combine(worldDir, "dimensions");
            if (Directory.Exists(dimsRoot))
            {
                foreach (string nsDir in Directory.GetDirectories(dimsRoot))
                {
                    string ns = Path.GetFileName(nsDir);
                    foreach (string dimDir in Directory.GetDirectories(nsDir))
                    {
                        string dn = Path.GetFileName(dimDir);
                        tryAdd($"{ns}:{dn}", Path.Combine(dimDir, "region"));
                    }
                }
            }

            return dims;
        }

        private static string StripFormattingCodes(string s) =>
            string.IsNullOrEmpty(s) ? "" : Regex.Replace(s, "§.", "").Trim();

        public static HashSet<(int cx, int cz)> ScanExistingChunks(string regionDir)
        {
            var chunks = new HashSet<(int cx, int cz)>();
            if (string.IsNullOrWhiteSpace(regionDir) || !Directory.Exists(regionDir)) return chunks;

            byte[] header = new byte[4096];
            foreach (string file in Directory.GetFiles(regionDir, "r.*.*.mca"))
            {
                var m = Regex.Match(Path.GetFileName(file), @"^r\.(-?\d+)\.(-?\d+)\.mca$");
                if (!m.Success) continue;
                int rx = int.Parse(m.Groups[1].Value);
                int rz = int.Parse(m.Groups[2].Value);
                try
                {
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    {
                        if (fs.Length < 4096) continue;
                        int read = fs.Read(header, 0, 4096);
                        if (read < 4096) continue;
                    }
                    for (int i = 0; i < 1024; i++)
                    {
                        int off = (header[i * 4] << 16) | (header[i * 4 + 1] << 8) | header[i * 4 + 2];
                        int secs = header[i * 4 + 3];
                        if (off >= 2 && secs > 0)
                        {
                            int lx = i & 31;
                            int lz = i >> 5;
                            chunks.Add((rx * 32 + lx, rz * 32 + lz));
                        }
                    }
                }
                catch { }
            }
            return chunks;
        }

        private static int FloorDiv(int a, int b)
        {
            int q = a / b;
            int r = a % b;
            if (r != 0 && ((a < 0) != (b < 0))) q--;
            return q;
        }

        private static int FloorMod(int a, int b) => ((a % b) + b) % b;

        private static Dictionary<string, object> ReadChunkNbt(string regionDir, int cx, int cz)
        {
            int rx = FloorDiv(cx, 32);
            int rz = FloorDiv(cz, 32);
            string mcaPath = Path.Combine(regionDir, $"r.{rx}.{rz}.mca");
            if (!File.Exists(mcaPath)) return null;

            int lx = FloorMod(cx, 32);
            int lz = FloorMod(cz, 32);
            int idx = (lx + lz * 32) * 4;

            try
            {
                using (var fs = new FileStream(mcaPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < 4096) return null;
                    fs.Seek(idx, SeekOrigin.Begin);
                    byte[] loc = new byte[4];
                    if (fs.Read(loc, 0, 4) < 4) return null;
                    int sectorOff = (loc[0] << 16) | (loc[1] << 8) | loc[2];
                    int sectorCnt = loc[3];
                    if (sectorOff < 2 || sectorCnt == 0) return null;

                    long byteOff = (long)sectorOff * 4096L;
                    if (byteOff + 5 > fs.Length) return null;
                    fs.Seek(byteOff, SeekOrigin.Begin);
                    byte[] hdr = new byte[5];
                    if (fs.Read(hdr, 0, 5) < 5) return null;
                    int len = (hdr[0] << 24) | (hdr[1] << 16) | (hdr[2] << 8) | hdr[3];
                    byte ctype = hdr[4];
                    if (len <= 1 || byteOff + 4 + len > fs.Length) return null;

                    byte[] payload = new byte[len - 1];
                    int got = 0;
                    while (got < payload.Length)
                    {
                        int r = fs.Read(payload, got, payload.Length - got);
                        if (r <= 0) break;
                        got += r;
                    }

                    byte[] rawNbt;
                    if (ctype == 2) // Zlib (RFC 1950)
                    {
                        using (var msIn = new MemoryStream(payload))
                        using (var zs = new ZLibStream(msIn, CompressionMode.Decompress))
                        using (var msOut = new MemoryStream())
                        {
                            zs.CopyTo(msOut);
                            rawNbt = msOut.ToArray();
                        }
                    }
                    else if (ctype == 1) // GZip
                    {
                        using (var msIn = new MemoryStream(payload))
                        using (var gs = new GZipStream(msIn, CompressionMode.Decompress))
                        using (var msOut = new MemoryStream())
                        {
                            gs.CopyTo(msOut);
                            rawNbt = msOut.ToArray();
                        }
                    }
                    else if (ctype == 3) // Uncompressed
                    {
                        rawNbt = payload;
                    }
                    else return null;

                    return NbtReader.ReadFromBytes(rawNbt, $"{mcaPath}[{cx},{cz}]");
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool TryGetChunkSections(Dictionary<string, object> ch, out List<object> sections, out int dataVersion)
        {
            sections = null;
            dataVersion = ch.TryGetValue("DataVersion", out var dv) ? Convert.ToInt32(dv) : 3465;
            if (ch.TryGetValue("sections", out var s1) && s1 is List<object> l1) { sections = l1; return true; }
            if (ch.TryGetValue("Level", out var lvObj) && lvObj is Dictionary<string, object> lv &&
                lv.TryGetValue("Sections", out var s2) && s2 is List<object> l2) { sections = l2; return true; }
            return false;
        }

        private static bool TryExtractSectionPalette(Dictionary<string, object> sec, out int secY, out List<object> palette, out long[] data)
        {
            secY = 0; palette = null; data = null;
            if (!sec.TryGetValue("Y", out var yObj)) return false;
            secY = Convert.ToInt32(yObj);
            if (sec.TryGetValue("block_states", out var bsObj) && bsObj is Dictionary<string, object> bsDict)
            {
                if (bsDict.TryGetValue("palette", out var pObj) && pObj is List<object> pList && pList.Count > 0)
                {
                    palette = pList;
                    if (bsDict.TryGetValue("data", out var dObj) && dObj is long[] lArr) data = lArr;
                    return true;
                }
            }
            else if (sec.TryGetValue("Palette", out var pObj2) && pObj2 is List<object> pList2 && pList2.Count > 0)
            {
                palette = pList2;
                if (sec.TryGetValue("BlockStates", out var dObj2) && dObj2 is long[] lArr2) data = lArr2;
                return true;
            }
            return false;
        }

        private static string GetPaletteEntryName(object entry)
        {
            if (entry is string s) return s;
            if (entry is Dictionary<string, object> d)
            {
                if (d.TryGetValue("Name", out var n1) && n1 != null) return n1.ToString();
                if (d.TryGetValue("id", out var n2) && n2 != null) return n2.ToString();
                if (d.TryGetValue("", out var n3) && n3 != null) return n3.ToString();
            }
            return "minecraft:air";
        }

        private static BlockState ParsePaletteEntryState(object entry)
        {
            if (entry is Dictionary<string, object> d) return NbtReader.ParseBlockState(d);
            if (entry is string s) return NbtReader.ParseBlockState(new Dictionary<string, object> { ["id"] = s });
            return new BlockState { Name = "minecraft:air" };
        }

        private static int ReadPackedBlockIndex(long[] data, int index, int palCount, int dataVersion)
        {
            if (palCount <= 1 || data == null || data.Length == 0) return 0;
            int bits = 4;
            while ((1 << bits) < palCount) bits++;
            ulong mask = (1UL << bits) - 1UL;

            if (dataVersion >= 2529) // 1.16+ non-spanning packed longs
            {
                int perLong = 64 / bits;
                int li = index / perLong;
                if (li >= data.Length) return 0;
                int bitOff = (index - li * perLong) * bits;
                int val = (int)(((ulong)data[li] >> bitOff) & mask);
                return (val >= 0 && val < palCount) ? val : 0;
            }
            else // Pre-1.16 bit-spanning packed longs
            {
                int bitPos = index * bits;
                int li0 = bitPos >> 6;
                int bitOff = bitPos & 63;
                if (li0 >= data.Length) return 0;
                ulong v = (ulong)data[li0] >> bitOff;
                if (bitOff + bits > 64 && li0 + 1 < data.Length)
                    v |= (ulong)data[li0 + 1] << (64 - bitOff);
                int val = (int)(v & mask);
                return (val >= 0 && val < palCount) ? val : 0;
            }
        }

        /// <summary>Renders a fast 16x16 top-down BGRA preview tile (1 pixel = 1 block) for the interactive Chunk Explorer.</summary>
        public static byte[] RenderChunkPreviewTile(string regionDir, int cx, int cz) =>
            RenderChunkPreviewTile(regionDir, cx, cz, out _);

        /// <summary>Renders a 16x16 top-down BGRA preview tile and outputs per-column surface Y heights (short.MinValue if empty).</summary>
        public static byte[] RenderChunkPreviewTile(string regionDir, int cx, int cz, out short[] surfaceHeights)
        {
            surfaceHeights = null;
            var ch = ReadChunkNbt(regionDir, cx, cz);
            if (ch == null || !TryGetChunkSections(ch, out var sections, out int dv)) return null;

            var parsedSecs = new List<(int Y, string[] Names, long[] Data)>();
            foreach (var so in sections)
            {
                if (!(so is Dictionary<string, object> sec)) continue;
                if (!TryExtractSectionPalette(sec, out int sy, out var pal, out var data)) continue;
                string[] names = new string[pal.Count];
                bool anySolid = false;
                for (int i = 0; i < pal.Count; i++)
                {
                    names[i] = GetPaletteEntryName(pal[i]);
                    if (!IsPreviewSkipBlock(names[i])) anySolid = true;
                }
                if (anySolid) parsedSecs.Add((sy, names, data));
            }
            if (parsedSecs.Count == 0) return null;
            parsedSecs.Sort((a, b) => b.Y.CompareTo(a.Y)); // Top-down!

            byte[] bgra = new byte[16 * 16 * 4];
            int[] heights = new int[256];
            bool[] filled = new bool[256];
            int remaining = 256;

            foreach (var sec in parsedSecs)
            {
                if (remaining <= 0) break;
                int baseY = sec.Y * 16;
                for (int ly = 15; ly >= 0 && remaining > 0; ly--)
                {
                    int rowOff = ly * 256;
                    for (int lz = 0; lz < 16; lz++)
                    {
                        int zOff = rowOff + lz * 16;
                        int colBase = lz * 16;
                        for (int lx = 0; lx < 16; lx++)
                        {
                            int cIdx = colBase + lx;
                            if (filled[cIdx]) continue;
                            int pIdx = ReadPackedBlockIndex(sec.Data, zOff + lx, sec.Names.Length, dv);
                            string bn = sec.Names[pIdx];
                            if (IsPreviewSkipBlock(bn)) continue;

                            filled[cIdx] = true;
                            heights[cIdx] = baseY + ly;
                            remaining--;
                            GetPreviewBlockColor(bn, out byte r, out byte g, out byte b);
                            int pi = cIdx * 4;
                            bgra[pi + 0] = b;
                            bgra[pi + 1] = g;
                            bgra[pi + 2] = r;
                            bgra[pi + 3] = 255;
                        }
                    }
                }
            }

            surfaceHeights = new short[256];
            // Subtle north-slope height shading (classic Minecraft map relief!)
            for (int lz = 0; lz < 16; lz++)
                for (int lx = 0; lx < 16; lx++)
                {
                    int cIdx = lz * 16 + lx;
                    int pi = cIdx * 4;
                    if (!filled[cIdx])
                    {
                        surfaceHeights[cIdx] = short.MinValue;
                        bgra[pi + 0] = 34; bgra[pi + 1] = 26; bgra[pi + 2] = 22; bgra[pi + 3] = 255;
                        continue;
                    }
                    int h = heights[cIdx];
                    surfaceHeights[cIdx] = (short)Math.Max(short.MinValue + 1, Math.Min(short.MaxValue, h));
                    int hN = (lz > 0 && filled[cIdx - 16]) ? heights[cIdx - 16] : h;
                    float shade = (h > hN) ? 1.14f : ((h < hN) ? 0.84f : 1.0f);
                    // Gentle altitude lift so tall roofs stand out from deep terrain
                    float elev = 0.88f + Math.Max(0f, Math.Min(0.24f, (h + 64) / 600f));
                    float mul = shade * elev;
                    bgra[pi + 0] = (byte)Math.Min(255, (int)(bgra[pi + 0] * mul));
                    bgra[pi + 1] = (byte)Math.Min(255, (int)(bgra[pi + 1] * mul));
                    bgra[pi + 2] = (byte)Math.Min(255, (int)(bgra[pi + 2] * mul));
                }

            return bgra;
        }

        private static bool IsPreviewSkipBlock(string n) =>
            n == "minecraft:air" || n == "minecraft:cave_air" || n == "minecraft:void_air" ||
            n == "minecraft:barrier" || n == "minecraft:structure_void" || n == "minecraft:light";

        private static void GetPreviewBlockColor(string n, out byte r, out byte g, out byte b)
        {
            string s = n.StartsWith("minecraft:") ? n.Substring(10) : n;
            if (s.Contains("water") || s == "kelp" || s == "kelp_plant" || s == "seagrass" || s == "tall_seagrass") { r = 46; g = 104; b = 208; return; }
            if (s.Contains("lava") || s == "magma_block") { r = 232; g = 96; b = 26; return; }
            if (s.Contains("snow") || s == "powder_snow") { r = 236; g = 244; b = 252; return; }
            if (s.Contains("ice")) { r = 148; g = 202; b = 248; return; }
            if (s == "grass_block" || s == "short_grass" || s == "tall_grass" || s == "moss_block" || s == "moss_carpet") { r = 98; g = 166; b = 68; return; }
            if (s.Contains("cherry_leaves")) { r = 236; g = 152; b = 188; return; }
            if (s.Contains("spruce_leaves")) { r = 56; g = 98; b = 66; return; }
            if (s.Contains("birch_leaves")) { r = 104; g = 156; b = 78; return; }
            if (s.Contains("leaves") || s.Contains("azalea") || s.Contains("vine")) { r = 64; g = 132; b = 52; return; }
            if (s.Contains("red_sand")) { r = 194; g = 104; b = 52; return; }
            if (s.Contains("sand")) { r = 222; g = 208; b = 148; return; }
            if (s == "dirt" || s == "coarse_dirt" || s == "rooted_dirt" || s == "podzol" || s == "mud" || s == "farmland") { r = 134; g = 96; b = 66; return; }
            if (s == "dirt_path") { r = 166; g = 138; b = 84; return; }
            if (s.Contains("deepslate") || s.Contains("blackstone") || s.Contains("basalt") || s.Contains("obsidian") || s == "coal_block") { r = 64; g = 68; b = 78; return; }
            if (s.Contains("quartz") || s.Contains("calcite") || s.Contains("diorite") || s.Contains("bone_block")) { r = 224; g = 220; b = 212; return; }
            if (s.Contains("copper")) { r = s.Contains("oxidized") ? (byte)84 : (s.Contains("weathered") ? (byte)112 : (byte)188); g = s.Contains("oxidized") ? (byte)166 : (s.Contains("weathered") ? (byte)154 : (byte)110); b = s.Contains("oxidized") ? (byte)146 : (s.Contains("weathered") ? (byte)120 : (byte)82); return; }
            if (s.Contains("gold")) { r = 242; g = 204; b = 68; return; }
            if (s.Contains("diamond") || s.Contains("prismarine") || s.Contains("warped")) { r = 72; g = 190; b = 184; return; }
            if (s.Contains("emerald")) { r = 56; g = 196; b = 98; return; }
            if (s.Contains("iron") || s.Contains("anvil")) { r = 196; g = 200; b = 206; return; }
            if (s.Contains("brick") && !s.Contains("stone") && !s.Contains("mud") && !s.Contains("deepslate") && !s.Contains("prismarine")) { r = 164; g = 88; b = 72; return; }
            if (s.Contains("nether") || s.Contains("crimson")) { r = 128; g = 52; b = 56; return; }
            if (s.Contains("spruce") || s.Contains("dark_oak")) { r = 104; g = 74; b = 46; return; }
            if (s.Contains("birch") || s.Contains("bamboo")) { r = 198; g = 180; b = 120; return; }
            if (s.Contains("oak") || s.Contains("planks") || s.Contains("log") || s.Contains("wood") || s.Contains("barrel") || s.Contains("chest")) { r = 158; g = 122; b = 76; return; }
            if (s.Contains("stone") || s.Contains("cobble") || s.Contains("andesite") || s.Contains("tuff") || s.Contains("gravel") || s.Contains("bedrock")) { r = 128; g = 132; b = 138; return; }
            if (s.Contains("granite") || s.Contains("terracotta")) { r = 166; g = 110; b = 88; return; }
            if (s.Contains("white")) { r = 228; g = 230; b = 234; return; }
            if (s.Contains("light_gray")) { r = 162; g = 166; b = 168; return; }
            if (s.Contains("gray")) { r = 82; g = 88; b = 94; return; }
            if (s.Contains("black")) { r = 36; g = 38; b = 46; return; }
            if (s.Contains("red")) { r = 186; g = 56; b = 52; return; }
            if (s.Contains("orange")) { r = 224; g = 126; b = 42; return; }
            if (s.Contains("yellow")) { r = 236; g = 208; b = 64; return; }
            if (s.Contains("lime")) { r = 122; g = 204; b = 52; return; }
            if (s.Contains("green")) { r = 84; g = 128; b = 52; return; }
            if (s.Contains("cyan")) { r = 42; g = 148; b = 158; return; }
            if (s.Contains("light_blue")) { r = 98; g = 176; b = 224; return; }
            if (s.Contains("blue")) { r = 64; g = 88; b = 182; return; }
            if (s.Contains("purple") || s.Contains("amethyst") || s.Contains("purpur")) { r = 148; g = 74; b = 188; return; }
            if (s.Contains("magenta") || s.Contains("pink")) { r = 206; g = 104; b = 166; return; }
            if (s.Contains("brown")) { r = 114; g = 78; b = 50; return; }
            if (s.Contains("glass")) { r = 178; g = 212; b = 224; return; }
            if (s.Contains("sculk")) { r = 22; g = 54; b = 66; return; }
            r = 142; g = 146; b = 154;
        }

        public static MinecraftWorldVolume LoadRegion(WorldRegionSelection sel, Action<string> log = null)
        {
            if (sel == null || string.IsNullOrWhiteSpace(sel.RegionDir) || !Directory.Exists(sel.RegionDir))
                throw new DirectoryNotFoundException("Minecraft world region folder not found: " + (sel?.RegionDir ?? ""));

            int cMinX = Math.Min(sel.ChunkMinX, sel.ChunkMaxX);
            int cMaxX = Math.Max(sel.ChunkMinX, sel.ChunkMaxX);
            int cMinZ = Math.Min(sel.ChunkMinZ, sel.ChunkMaxZ);
            int cMaxZ = Math.Max(sel.ChunkMinZ, sel.ChunkMaxZ);
            int reqMinY = Math.Min(sel.MinY, sel.MaxY);
            int reqMaxY = Math.Max(sel.MinY, sel.MaxY);

            int wx = (cMaxX - cMinX + 1) * 16;
            int wz = (cMaxZ - cMinZ + 1) * 16;
            if (wx <= 0 || wz <= 0 || wx > 512 || wz > 512)
                throw new InvalidOperationException($"Selected chunk area ({wx}x{wz} blocks) is out of safe range (max 512x512 blocks / 32x32 chunks).");

            // Pass 1: Read all selected chunk NBTs once into memory & compute tight Y bounds if AutoTrimY is enabled
            var loadedChunks = new List<(int cx, int cz, Dictionary<string, object> nbt, List<object> sections, int dv)>();
            int actualMinY = reqMaxY, actualMaxY = reqMinY;

            for (int cz = cMinZ; cz <= cMaxZ; cz++)
                for (int cx = cMinX; cx <= cMaxX; cx++)
                {
                    var ch = ReadChunkNbt(sel.RegionDir, cx, cz);
                    if (ch == null || !TryGetChunkSections(ch, out var sections, out int dv)) continue;
                    loadedChunks.Add((cx, cz, ch, sections, dv));

                    if (sel.AutoTrimY)
                    {
                        foreach (var so in sections)
                        {
                            if (!(so is Dictionary<string, object> sec)) continue;
                            if (!TryExtractSectionPalette(sec, out int sy, out var pal, out var data)) continue;
                            int baseY = sy * 16;
                            if (baseY + 15 < reqMinY || baseY > reqMaxY) continue;

                            bool[] isAir = new bool[pal.Count];
                            bool anyNonAir = false;
                            for (int i = 0; i < pal.Count; i++)
                            {
                                string bn = GetPaletteEntryName(pal[i]);
                                isAir[i] = (bn == "minecraft:air" || bn == "minecraft:cave_air" || bn == "minecraft:void_air");
                                if (!isAir[i]) anyNonAir = true;
                            }
                            if (!anyNonAir) continue;
                            if (pal.Count == 1)
                            {
                                actualMinY = Math.Min(actualMinY, Math.Max(reqMinY, baseY));
                                actualMaxY = Math.Max(actualMaxY, Math.Min(reqMaxY, baseY + 15));
                                continue;
                            }
                            for (int ly = 0; ly < 16; ly++)
                            {
                                int wyVal = baseY + ly;
                                if (wyVal < reqMinY || wyVal > reqMaxY) continue;
                                if (wyVal >= actualMinY && wyVal <= actualMaxY) continue;
                                int rowOff = ly * 256;
                                for (int xz = 0; xz < 256; xz++)
                                {
                                    int pIdx = ReadPackedBlockIndex(data, rowOff + xz, pal.Count, dv);
                                    if (!isAir[pIdx])
                                    {
                                        if (wyVal < actualMinY) actualMinY = wyVal;
                                        if (wyVal > actualMaxY) actualMaxY = wyVal;
                                        break;
                                    }
                                }
                            }
                        }
                    }
                }

            if (loadedChunks.Count == 0)
                throw new InvalidOperationException("No generated chunks were found inside the selected region.");

            int originY = sel.AutoTrimY && actualMinY <= actualMaxY ? actualMinY : reqMinY;
            int maxY = sel.AutoTrimY && actualMinY <= actualMaxY ? actualMaxY : reqMaxY;
            int wy = Math.Max(1, maxY - originY + 1);
            int originX = cMinX * 16;
            int originZ = cMinZ * 16;

            var vol = new MinecraftWorldVolume { WX = wx, WY = wy, WZ = wz, Blocks = new BlockState[wx, wy, wz] };
            var air = new BlockState { Name = "minecraft:air" };
            for (int x = 0; x < wx; x++)
                for (int y = 0; y < wy; y++)
                    for (int z = 0; z < wz; z++)
                        vol.Blocks[x, y, z] = air;

            // Pass 2: Populate blocks & block entities
            foreach (var item in loadedChunks)
            {
                int baseX = item.cx * 16 - originX;
                int baseZ = item.cz * 16 - originZ;

                foreach (var so in item.sections)
                {
                    if (!(so is Dictionary<string, object> sec)) continue;
                    if (!TryExtractSectionPalette(sec, out int sy, out var pal, out var data)) continue;
                    int secBaseY = sy * 16;
                    if (secBaseY + 15 < originY || secBaseY > maxY) continue;

                    var states = new BlockState[pal.Count];
                    bool anyNonAir = false;
                    for (int i = 0; i < pal.Count; i++)
                    {
                        states[i] = ParsePaletteEntryState(pal[i]);
                        if (states[i].Name != "minecraft:air" && states[i].Name != "minecraft:cave_air" && states[i].Name != "minecraft:void_air")
                            anyNonAir = true;
                    }
                    if (!anyNonAir) continue;

                    for (int ly = 0; ly < 16; ly++)
                    {
                        int gy = secBaseY + ly - originY;
                        if (gy < 0 || gy >= wy) continue;
                        int rowOff = ly * 256;
                        for (int lz = 0; lz < 16; lz++)
                        {
                            int gz = baseZ + lz;
                            int zOff = rowOff + lz * 16;
                            for (int lx = 0; lx < 16; lx++)
                            {
                                int pIdx = ReadPackedBlockIndex(data, zOff + lx, states.Length, item.dv);
                                var st = states[pIdx];
                                if (st.Name != "minecraft:air" && st.Name != "minecraft:cave_air" && st.Name != "minecraft:void_air")
                                    vol.Blocks[baseX + lx, gy, gz] = st;
                            }
                        }
                    }
                }

                // Block entities (signs, banners, command blocks, decorated pots)
                List<object> bes = null;
                if (item.nbt.TryGetValue("block_entities", out var be1) && be1 is List<object> bl1) bes = bl1;
                else if (item.nbt.TryGetValue("Level", out var lvObj) && lvObj is Dictionary<string, object> lv &&
                         lv.TryGetValue("TileEntities", out var be2) && be2 is List<object> bl2) bes = bl2;
                if (bes != null)
                {
                    foreach (var beo in bes)
                    {
                        if (!(beo is Dictionary<string, object> bnbt)) continue;
                        if (!bnbt.ContainsKey("x") || !bnbt.ContainsKey("y") || !bnbt.ContainsKey("z")) continue;
                        int gx = Convert.ToInt32(bnbt["x"]) - originX;
                        int gy = Convert.ToInt32(bnbt["y"]) - originY;
                        int gz = Convert.ToInt32(bnbt["z"]) - originZ;
                        if (gx < 0 || gx >= wx || gy < 0 || gy >= wy || gz < 0 || gz >= wz) continue;
                        NbtReader.ParseBlockEntityNbt(bnbt, gx, gy, gz, vol.Blocks[gx, gy, gz], vol);
                    }
                }

                // Legacy pre-1.17 entities stored directly in chunk Level.Entities
                if (item.nbt.TryGetValue("Level", out var lvObj2) && lvObj2 is Dictionary<string, object> lv2 &&
                    lv2.TryGetValue("Entities", out var entObj) && entObj is List<object> legacyEnts)
                {
                    ParseAnvilEntityList(legacyEnts, originX, originY, originZ, wx, wy, wz, vol);
                }
            }

            // Pass 3: Read modern 1.17+ entities from sibling entities/r.X.Z.mca
            if (!string.IsNullOrWhiteSpace(sel.EntitiesDir) && Directory.Exists(sel.EntitiesDir))
            {
                for (int cz = cMinZ; cz <= cMaxZ; cz++)
                    for (int cx = cMinX; cx <= cMaxX; cx++)
                    {
                        var ech = ReadChunkNbt(sel.EntitiesDir, cx, cz);
                        if (ech != null && ech.TryGetValue("Entities", out var eo) && eo is List<object> ents)
                            ParseAnvilEntityList(ents, originX, originY, originZ, wx, wy, wz, vol);
                    }
            }

            log?.Invoke($"Loaded Minecraft world '{sel.WorldName}' ({sel.DimensionLabel}) chunks [{cMinX}..{cMaxX}, {cMinZ}..{cMaxZ}] Y=[{originY}..{maxY}]: {wx} x {wy} x {wz} ({vol.SignDataMap.Count} signs, {vol.BannerDataMap.Count} banners, {vol.BlockDisplays.Count} block_displays, {vol.ItemDisplays.Count} item_displays, {vol.TextDisplays.Count} text_displays, {vol.ArmorStands.Count} armor_stands, {vol.Paintings.Count} paintings, {vol.CommandBlocks.Count} cmd_blocks, {vol.Markers.Count} markers)");
            return vol;
        }

        private static void ParseAnvilEntityList(List<object> ents, int originX, int originY, int originZ, int wx, int wy, int wz, MinecraftWorldVolume vol)
        {
            foreach (var eo in ents)
            {
                if (!(eo is Dictionary<string, object> enbt)) continue;
                if (!enbt.TryGetValue("Pos", out var posObj) || !(posObj is List<object> pos) || pos.Count < 3) continue;
                float ex = (float)(Convert.ToDouble(pos[0]) - originX);
                float ey = (float)(Convert.ToDouble(pos[1]) - originY);
                float ez = (float)(Convert.ToDouble(pos[2]) - originZ);
                if (ex < -1f || ex > wx + 1f || ey < -2f || ey > wy + 2f || ez < -1f || ez > wz + 1f) continue;
                NbtReader.ParseEntityCompound(enbt, ex, ey, ez, vol, 0);
            }
        }
    }
}
