using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Nbt
{
    /// <summary>
    /// Parses Minecraft .mcfunction structure-block placement scripts (e.g. loadmap*.mcfunction)
    /// and resolves matching .nbt files in a given search directory.
    /// </summary>
    public static class McFunctionParser
    {
        private static readonly Regex SetblockStructRegex = new Regex(
            @"setblock\s+~?(-?\d+)\s+~?(-?\d+)\s+~?(-?\d+)\s+[^\s]*structure_block[^\n]*name\s*:\s*""([^""]+)""",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex PlaceTemplateRegex = new Regex(
            @"(?:positioned\s+~?(-?\d*)\s+~?(-?\d*)\s+~?(-?\d*)\s+run\s+)?place\s+template\s+([a-z0-9_:/.-]+)(?:\s+~?(-?\d*)\s+~?(-?\d*)\s+~?(-?\d*))?",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex PosOffsetRegex = new Regex(
            @"posX\s*:\s*(-?\d+).*?posY\s*:\s*(-?\d+).*?posZ\s*:\s*(-?\d+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<StructurePlacement> Parse(string mcfunctionPath, string nbtSearchDir)
        {
            var result = new List<StructurePlacement>();
            if (!File.Exists(mcfunctionPath)) return result;

            var nbtFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrEmpty(nbtSearchDir) && Directory.Exists(nbtSearchDir))
            {
                foreach (string f in Directory.GetFiles(nbtSearchDir, "*.nbt", SearchOption.AllDirectories))
                {
                    string stem = Path.GetFileNameWithoutExtension(f);
                    if (!nbtFiles.ContainsKey(stem)) nbtFiles[stem] = f;
                }
            }
            // Also check same directory and parent datapack structures folder
            string fnDir = Path.GetDirectoryName(mcfunctionPath);
            if (!string.IsNullOrEmpty(fnDir) && Directory.Exists(fnDir))
            {
                foreach (string f in Directory.GetFiles(fnDir, "*.nbt", SearchOption.TopDirectoryOnly))
                {
                    string stem = Path.GetFileNameWithoutExtension(f);
                    if (!nbtFiles.ContainsKey(stem)) nbtFiles[stem] = f;
                }
            }

            foreach (string line in File.ReadAllLines(mcfunctionPath))
            {
                string trimmed = line.Trim();
                if (trimmed.StartsWith("#") || trimmed.Length == 0) continue;

                var m = SetblockStructRegex.Match(trimmed);
                int x = 0, y = 0, z = 0;
                string rawName = null;
                if (m.Success)
                {
                    x = int.Parse(m.Groups[1].Value);
                    y = int.Parse(m.Groups[2].Value);
                    z = int.Parse(m.Groups[3].Value);
                    rawName = m.Groups[4].Value;
                    var pm = PosOffsetRegex.Match(trimmed);
                    if (pm.Success)
                    {
                        x += int.Parse(pm.Groups[1].Value);
                        y += int.Parse(pm.Groups[2].Value);
                        z += int.Parse(pm.Groups[3].Value);
                    }
                }
                else
                {
                    var tp = PlaceTemplateRegex.Match(trimmed);
                    if (!tp.Success) continue;
                    int.TryParse(tp.Groups[1].Value, out x);
                    int.TryParse(tp.Groups[2].Value, out y);
                    int.TryParse(tp.Groups[3].Value, out z);
                    rawName = tp.Groups[4].Value;
                    if (int.TryParse(tp.Groups[5].Value, out int tx)) x += tx;
                    if (int.TryParse(tp.Groups[6].Value, out int ty)) y += ty;
                    if (int.TryParse(tp.Groups[7].Value, out int tz)) z += tz;
                }
                // Strip namespace ("main:vokzal1" or "minecraft:foo/bar" -> "vokzal1" / "bar")
                string shortName = rawName.Contains(":") ? rawName.Substring(rawName.IndexOf(':') + 1) : rawName;
                if (shortName.Contains("/")) shortName = shortName.Substring(shortName.LastIndexOf('/') + 1);

                string resolvedPath;
                if (!nbtFiles.TryGetValue(shortName, out resolvedPath))
                    resolvedPath = Path.Combine(nbtSearchDir ?? "", shortName + ".nbt");

                result.Add(new StructurePlacement
                {
                    FilePath = resolvedPath,
                    OffsetX = x,
                    OffsetY = y,
                    OffsetZ = z
                });
            }

            // Normalize minimum offset to (0, 0, 0) for clean readability in UI
            if (result.Count > 0)
            {
                int minX = result.Min(p => p.OffsetX);
                int minY = result.Min(p => p.OffsetY);
                int minZ = result.Min(p => p.OffsetZ);
                foreach (var p in result)
                {
                    p.OffsetX -= minX;
                    p.OffsetY -= minY;
                    p.OffsetZ -= minZ;
                }
            }

            return result;
        }
    }
}
