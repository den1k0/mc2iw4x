using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Mc2Iw4x.Textures
{
    public sealed class PaintingVariantInfo
    {
        public string AssetId;
        public int Width;
        public int Height;
    }

    public sealed class MinecraftTextureLoader
    {
        private readonly Dictionary<string, byte[]> _jarTextures = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, PaintingVariantInfo> PaintingVariants { get; } = new Dictionary<string, PaintingVariantInfo>(StringComparer.OrdinalIgnoreCase);

        public int Count => _jarTextures.Count;

        public void LoadFromJar(string jarPath, Action<string> log = null)
        {
            if (string.IsNullOrWhiteSpace(jarPath) || !File.Exists(jarPath))
                throw new FileNotFoundException("Minecraft client JAR not found: " + jarPath, jarPath);

            _jarTextures.Clear();
            PaintingVariants.Clear();
            using (var zip = ZipFile.OpenRead(jarPath))
            {
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName.StartsWith("data/minecraft/painting_variant/", StringComparison.OrdinalIgnoreCase) &&
                        entry.FullName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            using (var sr = new StreamReader(entry.Open()))
                            {
                                string txt = sr.ReadToEnd();
                                string vName = Path.GetFileNameWithoutExtension(entry.Name);
                                var mAsset = Regex.Match(txt, "\"asset_id\"\\s*:\\s*\"([^\"]+)\"");
                                var mW = Regex.Match(txt, "\"width\"\\s*:\\s*(\\d+)");
                                var mH = Regex.Match(txt, "\"height\"\\s*:\\s*(\\d+)");
                                string asset = mAsset.Success ? mAsset.Groups[1].Value : vName;
                                if (asset.StartsWith("minecraft:")) asset = asset.Substring(10);
                                int pw = mW.Success ? int.Parse(mW.Groups[1].Value) : 1;
                                int ph = mH.Success ? int.Parse(mH.Groups[1].Value) : 1;
                                PaintingVariants[vName] = new PaintingVariantInfo { AssetId = asset, Width = pw, Height = ph };
                            }
                        }
                        catch { }
                        continue;
                    }

                    if (!entry.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;

                    string key = null;
                    if (entry.FullName.StartsWith("assets/minecraft/textures/block/", StringComparison.OrdinalIgnoreCase))
                        key = Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/item/", StringComparison.OrdinalIgnoreCase))
                        key = "item_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/particle/", StringComparison.OrdinalIgnoreCase))
                        key = "particle_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/decorated_pot/", StringComparison.OrdinalIgnoreCase))
                        key = "dpot_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/shulker/", StringComparison.OrdinalIgnoreCase))
                        key = "shulker_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/painting/", StringComparison.OrdinalIgnoreCase))
                        key = "painting_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/chest/", StringComparison.OrdinalIgnoreCase))
                        key = "chest_" + Path.GetFileNameWithoutExtension(entry.Name) + "_sheet";
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/signs/hanging/", StringComparison.OrdinalIgnoreCase))
                        key = "hsign_" + Path.GetFileNameWithoutExtension(entry.Name) + "_sheet";
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/signs/", StringComparison.OrdinalIgnoreCase))
                        key = "sign_" + Path.GetFileNameWithoutExtension(entry.Name) + "_sheet";
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/banner/", StringComparison.OrdinalIgnoreCase))
                        key = "banner_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/bed/", StringComparison.OrdinalIgnoreCase))
                        key = "bed_" + Path.GetFileNameWithoutExtension(entry.Name) + "_sheet";
                    else if (entry.FullName.Equals("assets/minecraft/textures/entity/skeleton/skeleton.png", StringComparison.OrdinalIgnoreCase))
                        key = "mob_skeleton_sheet";
                    else if (entry.FullName.Equals("assets/minecraft/textures/entity/skeleton/wither_skeleton.png", StringComparison.OrdinalIgnoreCase))
                        key = "mob_wither_skeleton_sheet";
                    else if (entry.FullName.Equals("assets/minecraft/textures/entity/zombie/zombie.png", StringComparison.OrdinalIgnoreCase))
                        key = "mob_zombie_sheet";
                    else if (entry.FullName.Equals("assets/minecraft/textures/entity/creeper/creeper.png", StringComparison.OrdinalIgnoreCase))
                        key = "mob_creeper_sheet";
                    else if (entry.FullName.Equals("assets/minecraft/textures/entity/piglin/piglin.png", StringComparison.OrdinalIgnoreCase))
                        key = "mob_piglin_sheet";
                    else if (entry.FullName.Equals("assets/minecraft/textures/font/ascii.png", StringComparison.OrdinalIgnoreCase))
                        key = "font_ascii";
                    else if (entry.FullName.Equals("assets/minecraft/textures/entity/armorstand/armorstand.png", StringComparison.OrdinalIgnoreCase) ||
                             entry.FullName.Equals("assets/minecraft/textures/entity/armorstand/wood.png", StringComparison.OrdinalIgnoreCase))
                        key = "armorstand_sheet";
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/equipment/humanoid/", StringComparison.OrdinalIgnoreCase))
                        key = "armor_h_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/entity/equipment/humanoid_leggings/", StringComparison.OrdinalIgnoreCase))
                        key = "armor_l_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.StartsWith("assets/minecraft/textures/models/armor/", StringComparison.OrdinalIgnoreCase))
                        key = "armor_old_" + Path.GetFileNameWithoutExtension(entry.Name);
                    else if (entry.FullName.Equals("assets/minecraft/textures/entity/player/wide/steve.png", StringComparison.OrdinalIgnoreCase))
                        key = "mob_steve_sheet";

                    if (key != null)
                    {
                        using (var s = entry.Open())
                        using (var ms = new MemoryStream())
                        {
                            s.CopyTo(ms);
                            _jarTextures[key] = ms.ToArray();
                        }
                    }
                }
            }
            log?.Invoke($"Loaded {_jarTextures.Count} Minecraft textures from {Path.GetFileName(jarPath)}");
        }

        public bool ContainsKey(string name) => _jarTextures.ContainsKey(name);

        public bool TryGetRawBytes(string name, out byte[] raw) => _jarTextures.TryGetValue(name, out raw);

        public byte[] LoadPngRGBA(string pngName, out int w, out int h, Action<string> warn = null)
        {
            byte[] raw;
            if (!_jarTextures.TryGetValue(pngName, out raw))
            {
                warn?.Invoke("  [WARN] Missing MC texture PNG: " + pngName);
                w = 16; h = 16;
                byte[] fallback = new byte[16 * 16 * 4];
                for (int i = 0; i < fallback.Length; i += 4)
                {
                    fallback[i] = 160; fallback[i + 1] = 160; fallback[i + 2] = 160; fallback[i + 3] = 255;
                }
                return fallback;
            }
            using (var ms = new MemoryStream(raw))
            using (var bmp = new Bitmap(ms))
            {
                int fw = bmp.Width;
                int fh = Math.Min(bmp.Height, bmp.Width);
                w = fw; h = fh;
                byte[] rgba = new byte[fw * fh * 4];
                for (int y = 0; y < fh; y++)
                    for (int x = 0; x < fw; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        int i = (y * fw + x) * 4;
                        rgba[i] = c.R; rgba[i + 1] = c.G; rgba[i + 2] = c.B; rgba[i + 3] = c.A;
                    }
                // Subtle snow contrast expansion so MW2 bloom doesn't wash snow out to flat white
                if (pngName == "snow")
                {
                    for (int i = 0; i < rgba.Length; i += 4)
                    {
                        float lum = (rgba[i] + rgba[i + 1] + rgba[i + 2]) / (3.0f * 255.0f);
                        float t = Math.Max(0f, Math.Min(1f, (lum - 0.935f) / 0.065f));
                        rgba[i] = (byte)(194 + (int)(44 * t));
                        rgba[i + 1] = (byte)(202 + (int)(40 * t));
                        rgba[i + 2] = (byte)(212 + (int)(34 * t));
                    }
                }
                return rgba;
            }
        }

        public byte[] LoadPngRGBAFull(string pngName, out int w, out int h)
        {
            if (!_jarTextures.TryGetValue(pngName, out byte[] raw))
            {
                w = 8; h = 8;
                return new byte[8 * 8 * 4];
            }
            using (var ms = new MemoryStream(raw))
            using (var bmp = new Bitmap(ms))
            {
                w = bmp.Width; h = bmp.Height;
                byte[] rgba = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        int i = (y * w + x) * 4;
                        rgba[i] = c.R; rgba[i + 1] = c.G; rgba[i + 2] = c.B; rgba[i + 3] = c.A;
                    }
                return rgba;
            }
        }

        public byte[] LoadPngRGBADynamic(string pngName, out int w, out int h)
        {
            if (!_jarTextures.TryGetValue(pngName, out byte[] raw))
            {
                w = 16; h = 16;
                byte[] fb = new byte[16 * 16 * 4];
                for (int i = 0; i < fb.Length; i += 4) { fb[i] = 140; fb[i + 1] = 110; fb[i + 2] = 75; fb[i + 3] = 255; }
                return fb;
            }
            using (var ms = new MemoryStream(raw))
            using (var bmp = new Bitmap(ms))
            {
                w = bmp.Width; h = bmp.Height;
                byte[] rgba = new byte[w * h * 4];
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        Color c = bmp.GetPixel(x, y);
                        int i = (y * w + x) * 4;
                        rgba[i] = c.R; rgba[i + 1] = c.G; rgba[i + 2] = c.B; rgba[i + 3] = 255;
                    }
                return rgba;
            }
        }

        public byte[] ExtractSubRect(string sheetKey, int rx, int ry, int rw, int rh)
        {
            byte[] dst = new byte[rw * rh * 4];
            if (!_jarTextures.TryGetValue(sheetKey, out byte[] raw))
            {
                for (int i = 0; i < dst.Length; i += 4) { dst[i] = 150; dst[i + 1] = 150; dst[i + 2] = 150; dst[i + 3] = 255; }
                return dst;
            }
            using (var ms = new MemoryStream(raw))
            using (var bmp = new Bitmap(ms))
            {
                for (int y = 0; y < rh; y++)
                    for (int x = 0; x < rw; x++)
                    {
                        Color c = bmp.GetPixel(Math.Max(0, Math.Min(bmp.Width - 1, rx + x)), Math.Max(0, Math.Min(bmp.Height - 1, ry + y)));
                        int di = (y * rw + x) * 4;
                        dst[di] = c.R; dst[di + 1] = c.G; dst[di + 2] = c.B; dst[di + 3] = 255;
                    }
            }
            return dst;
        }

        public static byte[] NearestUpscale(byte[] src, int sw, int sh, int dw, int dh)
        {
            byte[] dst = new byte[dw * dh * 4];
            for (int y = 0; y < dh; y++)
            {
                int sy = (y * sh) / dh;
                for (int x = 0; x < dw; x++)
                {
                    int sx = (x * sw) / dw;
                    int si = (sy * sw + sx) * 4, di = (y * dw + x) * 4;
                    dst[di] = src[si]; dst[di + 1] = src[si + 1]; dst[di + 2] = src[si + 2]; dst[di + 3] = src[si + 3];
                }
            }
            return dst;
        }

        public static byte[] Rotate90CW(byte[] src, int w, int h)
        {
            byte[] dst = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int nx = h - 1 - y, ny = x;
                    int si = (y * w + x) * 4, di = (ny * h + nx) * 4;
                    dst[di] = src[si]; dst[di + 1] = src[si + 1]; dst[di + 2] = src[si + 2]; dst[di + 3] = src[si + 3];
                }
            return dst;
        }

        public static void MultiplyTint(byte[] rgba, byte tr, byte tg, byte tb)
        {
            for (int i = 0; i < rgba.Length; i += 4)
            {
                rgba[i] = (byte)((rgba[i] * tr) / 255);
                rgba[i + 1] = (byte)((rgba[i + 1] * tg) / 255);
                rgba[i + 2] = (byte)((rgba[i + 2] * tb) / 255);
            }
        }

        public static void CompositeOverSolid(byte[] rgba, byte br, byte bg, byte bb)
        {
            for (int i = 0; i < rgba.Length; i += 4)
            {
                int a = rgba[i + 3];
                if (a < 255)
                {
                    rgba[i] = (byte)((rgba[i] * a + br * (255 - a)) / 255);
                    rgba[i + 1] = (byte)((rgba[i + 1] * a + bg * (255 - a)) / 255);
                    rgba[i + 2] = (byte)((rgba[i + 2] * a + bb * (255 - a)) / 255);
                    rgba[i + 3] = 255;
                }
            }
        }

        public byte[] ExtractChestPart14x14(string sheetName, bool isTop, bool isFront = false)
        {
            byte[] dst = new byte[14 * 14 * 4];
            if (_jarTextures.TryGetValue(sheetName, out byte[] raw))
            {
                int col = isFront ? 42 : 14;
                using (var ms = new MemoryStream(raw))
                using (var bmp = new Bitmap(ms))
                {
                    for (int y = 0; y < 14; y++)
                        for (int x = 0; x < 14; x++)
                        {
                            Color c = isTop
                                ? bmp.GetPixel(28 + x, 13 - y)
                                : (y < 5 ? bmp.GetPixel(col + x, 18 - y) : bmp.GetPixel(col + x, 41 - (y - 5)));
                            int di = (y * 14 + x) * 4;
                            dst[di] = c.R; dst[di + 1] = c.G; dst[di + 2] = c.B; dst[di + 3] = 255;
                        }
                }
            }
            else
            {
                for (int i = 0; i < dst.Length; i += 4)
                {
                    dst[i] = 160; dst[i + 1] = 110; dst[i + 2] = 52; dst[i + 3] = 255;
                }
            }
            return dst;
        }
    }
}
