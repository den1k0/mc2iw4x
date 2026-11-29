using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Textures
{
    public static class BannerRenderer
    {
        private static readonly Dictionary<string, (byte R, byte G, byte B)> DyeColors =
            new Dictionary<string, (byte, byte, byte)>(StringComparer.OrdinalIgnoreCase)
            {
                ["white"]      = (249, 255, 254),
                ["orange"]     = (249, 128, 29),
                ["magenta"]    = (199, 78, 189),
                ["light_blue"] = (58, 179, 218),
                ["yellow"]     = (254, 216, 61),
                ["lime"]       = (128, 199, 31),
                ["pink"]       = (243, 139, 170),
                ["gray"]       = (71, 79, 82),
                ["light_gray"] = (157, 157, 151),
                ["cyan"]       = (22, 156, 156),
                ["purple"]     = (137, 50, 184),
                ["blue"]       = (60, 68, 170),
                ["brown"]      = (131, 84, 50),
                ["green"]      = (94, 124, 22),
                ["red"]        = (176, 46, 38),
                ["black"]      = (29, 29, 33)
            };

        private static readonly string[] LegacyColorNames = {
            "white", "orange", "magenta", "light_blue", "yellow", "lime", "pink", "gray",
            "light_gray", "cyan", "purple", "blue", "brown", "green", "red", "black"
        };

        private static readonly Dictionary<string, string> LegacyPatternMap =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["b"]   = "base",
                ["bl"]  = "square_bottom_left",
                ["br"]  = "square_bottom_right",
                ["tl"]  = "square_top_left",
                ["tr"]  = "square_top_right",
                ["bs"]  = "stripe_bottom",
                ["ts"]  = "stripe_top",
                ["ls"]  = "stripe_left",
                ["rs"]  = "stripe_right",
                ["cs"]  = "stripe_center",
                ["ms"]  = "stripe_middle",
                ["drs"] = "stripe_downright",
                ["dls"] = "stripe_downleft",
                ["ss"]  = "small_stripes",
                ["cr"]  = "cross",
                ["sc"]  = "straight_cross",
                ["ld"]  = "diagonal_left",
                ["rud"] = "diagonal_right",
                ["lud"] = "diagonal_up_left",
                ["rd"]  = "diagonal_up_right",
                ["vh"]  = "half_vertical",
                ["vhr"] = "half_vertical_right",
                ["hh"]  = "half_horizontal",
                ["hhb"] = "half_horizontal_bottom",
                ["bt"]  = "triangle_bottom",
                ["tt"]  = "triangle_top",
                ["bts"] = "triangles_bottom",
                ["tts"] = "triangles_top",
                ["mc"]  = "circle",
                ["mr"]  = "rhombus",
                ["bo"]  = "border",
                ["cbo"] = "curly_border",
                ["bri"] = "bricks",
                ["gra"] = "gradient",
                ["gru"] = "gradient_up",
                ["cre"] = "creeper",
                ["sku"] = "skull",
                ["flo"] = "flower",
                ["moj"] = "mojang",
                ["glb"] = "globe",
                ["pig"] = "piglin",
                ["flw"] = "flow",
                ["gus"] = "guster"
            };

        public static string ColorFromLegacyId(int id)
        {
            if (id >= 0 && id < LegacyColorNames.Length) return LegacyColorNames[id];
            return "white";
        }

        public static (byte R, byte G, byte B) GetDyeRgb(string colorName)
        {
            if (!string.IsNullOrEmpty(colorName) && DyeColors.TryGetValue(colorName, out var c)) return c;
            return (249, 255, 254);
        }

        private static string NormalizePatternKey(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            string s = raw.StartsWith("minecraft:", StringComparison.OrdinalIgnoreCase) ? raw.Substring(10) : raw;
            if (LegacyPatternMap.TryGetValue(s, out string mapped)) s = mapped;
            return "banner_" + s;
        }

        private static byte[] ExtractBannerFace20x40(MinecraftTextureLoader loader, string key)
        {
            if (string.IsNullOrEmpty(key) || !loader.TryGetRawBytes(key, out byte[] raw)) return null;
            using (var ms = new MemoryStream(raw))
            using (var bmp = new Bitmap(ms))
            {
                if (bmp.Width < 22 || bmp.Height < 42) return null;
                byte[] dst = new byte[20 * 40 * 4];
                for (int y = 0; y < 40; y++)
                    for (int x = 0; x < 20; x++)
                    {
                        Color c = bmp.GetPixel(1 + x, 1 + y);
                        int i = (y * 20 + x) * 4;
                        dst[i] = c.R; dst[i + 1] = c.G; dst[i + 2] = c.B; dst[i + 3] = c.A;
                    }
                return dst;
            }
        }

        public static byte[] RenderBannerRGBA(MinecraftTextureLoader loader, string baseColorName, BannerData bd, out int W, out int H, out byte avgR, out byte avgG, out byte avgB)
        {
            W = 128; H = 256;
            byte[] clothBase = ExtractBannerFace20x40(loader, "banner_banner_base") ?? ExtractBannerFace20x40(loader, "banner_base");
            var bc = GetDyeRgb(baseColorName);

            byte[] canvas = new byte[20 * 40 * 4];
            for (int i = 0; i < 20 * 40; i++)
            {
                int p = i * 4;
                // Subtle cloth fabric weave/shading from banner_base.png (white cloth ~220-255)
                float shade = clothBase != null ? (clothBase[p] / 255.0f) : 0.94f;
                if (shade < 0.55f) shade = 0.88f;
                canvas[p + 0] = (byte)Math.Min(255, (int)(bc.R * shade));
                canvas[p + 1] = (byte)Math.Min(255, (int)(bc.G * shade));
                canvas[p + 2] = (byte)Math.Min(255, (int)(bc.B * shade));
                canvas[p + 3] = 255;
            }

            if (bd != null && bd.Patterns != null)
            {
                foreach (var layer in bd.Patterns)
                {
                    string key = NormalizePatternKey(layer.Pattern);
                    byte[] mask = ExtractBannerFace20x40(loader, key);
                    if (mask == null) continue;
                    var pc = GetDyeRgb(layer.Color);
                    for (int i = 0; i < 20 * 40; i++)
                    {
                        int p = i * 4;
                        int a = mask[p + 3];
                        if (a == 0) continue;
                        float shade = (mask[p] / 255.0f);
                        int pr = (int)(pc.R * shade);
                        int pg = (int)(pc.G * shade);
                        int pb = (int)(pc.B * shade);
                        canvas[p + 0] = (byte)((pr * a + canvas[p + 0] * (255 - a)) / 255);
                        canvas[p + 1] = (byte)((pg * a + canvas[p + 1] * (255 - a)) / 255);
                        canvas[p + 2] = (byte)((pb * a + canvas[p + 2] * (255 - a)) / 255);
                        canvas[p + 3] = 255;
                    }
                }
            }

            long sr = 0, sg = 0, sb = 0;
            for (int i = 0; i < canvas.Length; i += 4) { sr += canvas[i]; sg += canvas[i + 1]; sb += canvas[i + 2]; }
            avgR = (byte)(sr / (20 * 40)); avgG = (byte)(sg / (20 * 40)); avgB = (byte)(sb / (20 * 40));

            return MinecraftTextureLoader.NearestUpscale(canvas, 20, 40, W, H);
        }
    }
}
