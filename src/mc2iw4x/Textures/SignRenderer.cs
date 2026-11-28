using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace Mc2Iw4x.Textures
{
    public static class SignRenderer
    {
        public static readonly Dictionary<char, string[]> BlockyFont = new Dictionary<char, string[]> {
            {'A', new[]{"01110","10001","10001","11111","10001","10001","10001"}},
            {'B', new[]{"11110","10001","10001","11110","10001","10001","11110"}},
            {'C', new[]{"01110","10001","10000","10000","10000","10001","01110"}},
            {'D', new[]{"11110","10001","10001","10001","10001","10001","11110"}},
            {'E', new[]{"11111","10000","10000","11110","10000","10000","11111"}},
            {'F', new[]{"11111","10000","10000","11110","10000","10000","10000"}},
            {'G', new[]{"01110","10001","10000","10111","10001","10001","01110"}},
            {'H', new[]{"10001","10001","10001","11111","10001","10001","10001"}},
            {'I', new[]{"01110","00100","00100","00100","00100","00100","01110"}},
            {'J', new[]{"00111","00010","00010","00010","10010","10010","01100"}},
            {'K', new[]{"10001","10010","10100","11000","10100","10010","10001"}},
            {'L', new[]{"10000","10000","10000","10000","10000","10000","11111"}},
            {'M', new[]{"10001","11011","10101","10101","10001","10001","10001"}},
            {'N', new[]{"10001","11001","10101","10011","10001","10001","10001"}},
            {'O', new[]{"01110","10001","10001","10001","10001","10001","01110"}},
            {'P', new[]{"11110","10001","10001","11110","10000","10000","10000"}},
            {'Q', new[]{"01110","10001","10001","10001","10101","10010","01101"}},
            {'R', new[]{"11110","10001","10001","11110","10100","10010","10001"}},
            {'S', new[]{"01111","10000","10000","01110","00001","00001","11110"}},
            {'T', new[]{"11111","00100","00100","00100","00100","00100","00100"}},
            {'U', new[]{"10001","10001","10001","10001","10001","10001","01110"}},
            {'V', new[]{"10001","10001","10001","10001","10001","01010","00100"}},
            {'W', new[]{"10001","10001","10001","10101","10101","11011","10001"}},
            {'X', new[]{"10001","10001","01010","00100","01010","10001","10001"}},
            {'Y', new[]{"10001","10001","01010","00100","00100","00100","00100"}},
            {'Z', new[]{"11111","00001","00010","00100","01000","10000","11111"}},
            {'0', new[]{"01110","10011","10101","10101","11001","10001","01110"}},
            {'1', new[]{"00100","01100","00100","00100","00100","00100","01110"}},
            {'2', new[]{"01110","10001","00001","00110","01000","10000","11111"}},
            {'3', new[]{"01110","10001","00001","00110","00001","10001","01110"}},
            {'4', new[]{"00010","00110","01010","10010","11111","00010","00010"}},
            {'5', new[]{"11111","10000","11110","00001","00001","10001","01110"}},
            {'6', new[]{"01110","10000","11110","10001","10001","10001","01110"}},
            {'7', new[]{"11111","00001","00010","00100","01000","01000","01000"}},
            {'8', new[]{"01110","10001","10001","01110","10001","10001","01110"}},
            {'9', new[]{"01110","10001","10001","01111","00001","00001","01110"}},
            {'!', new[]{"00100","00100","00100","00100","00100","00000","00100"}},
            {'?', new[]{"01110","10001","00010","00100","00100","00000","00100"}},
            {'+', new[]{"00000","00100","00100","11111","00100","00100","00000"}},
            {'-', new[]{"00000","00000","00000","11111","00000","00000","00000"}},
            {'<', new[]{"00010","00100","01000","10000","01000","00100","00010"}},
            {'>', new[]{"01000","00100","00010","00001","00010","00100","01000"}},
            {'/', new[]{"00001","00010","00010","00100","01000","01000","10000"}},
            {'\\',new[]{"10000","01000","01000","00100","00010","00010","00001"}},
            {'|', new[]{"00100","00100","00100","00100","00100","00100","00100"}},
            {'\'',new[]{"00100","00100","01000","00000","00000","00000","00000"}},
            {'.', new[]{"00000","00000","00000","00000","00000","01100","01100"}},
            {':', new[]{"00000","00100","00100","00000","00100","00100","00000"}},
            {' ', new[]{"00000","00000","00000","00000","00000","00000","00000"}}
        };

        public static Color ParseMcColor(string c)
        {
            if (string.IsNullOrEmpty(c)) return Color.FromArgb(255, 22, 22, 22);
            switch (c.ToLowerInvariant())
            {
                case "yellow": return Color.FromArgb(255, 255, 245, 72);
                case "red": return Color.FromArgb(255, 255, 58, 52);
                case "green": return Color.FromArgb(255, 85, 255, 85);
                case "lime": return Color.FromArgb(255, 130, 255, 85);
                case "white": return Color.FromArgb(255, 255, 255, 255);
                case "aqua":
                case "cyan": return Color.FromArgb(255, 85, 255, 255);
                case "orange":
                case "gold": return Color.FromArgb(255, 255, 170, 0);
                case "blue": return Color.FromArgb(255, 85, 135, 255);
                case "black": return Color.FromArgb(255, 18, 18, 18);
                default: return Color.FromArgb(255, 240, 240, 240);
            }
        }

        public static byte[] RenderSignRGBA(MinecraftTextureLoader texLoader, string woodType, bool isHanging,
                                            string colorName, bool glowing, string[] lines, out int outW, out int outH)
        {
            int W = 256, H = isHanging ? 256 : 128;
            int activeH = isHanging ? 182 : 128;
            outW = W; outH = H;
            byte[] rgba = new byte[W * H * 4];

            string sheetKey = (isHanging ? "hsign_" : "sign_") + woodType + "_sheet";
            if (texLoader.TryGetRawBytes(sheetKey, out byte[] rawSheet))
            {
                using (var ms = new MemoryStream(rawSheet))
                using (var bmp = new Bitmap(ms))
                {
                    int cx0 = 2, cy0 = isHanging ? 14 : 2;
                    int cw = isHanging ? 14 : 24, ch = isHanging ? 10 : 12;
                    for (int y = 0; y < H; y++)
                    {
                        int cy = Math.Min(ch - 1, (y * ch) / activeH);
                        for (int x = 0; x < W; x++)
                        {
                            int cx = Math.Min(cw - 1, (x * cw) / W);
                            Color c = bmp.GetPixel(cx0 + cx, cy0 + cy);
                            int di = (y * W + x) * 4;
                            rgba[di] = c.R; rgba[di + 1] = c.G; rgba[di + 2] = c.B; rgba[di + 3] = 255;
                        }
                    }
                }
            }
            else
            {
                byte[] plank = texLoader.LoadPngRGBA(woodType + "_planks", out int sw, out int sh);
                for (int y = 0; y < H; y++)
                {
                    int sy = ((y * sh) / activeH) % sh;
                    for (int x = 0; x < W; x++)
                    {
                        int sx = ((x * sw) / W) % sw;
                        int si = (sy * sw + sx) * 4, di = (y * W + x) * 4;
                        rgba[di] = plank[si]; rgba[di + 1] = plank[si + 1]; rgba[di + 2] = plank[si + 2]; rgba[di + 3] = 255;
                    }
                }
            }

            Color fg = ParseMcColor(colorName);
            bool isBlack = (colorName != null && colorName.ToLowerInvariant() == "black");
            Color outline = isBlack ? Color.FromArgb(255, 215, 200, 175) : Color.FromArgb(255, 16, 12, 10);

            Action<int, int, int, Color> drawBlock = (bx, by, sc, c) =>
            {
                for (int dy = 0; dy < sc; dy++)
                    for (int dx = 0; dx < sc; dx++)
                    {
                        int px2 = bx + dx, py2 = by + dy;
                        if (px2 < 0 || px2 >= W || py2 < 0 || py2 >= activeH) continue;
                        int di = (py2 * W + px2) * 4;
                        rgba[di] = c.R; rgba[di + 1] = c.G; rgba[di + 2] = c.B; rgba[di + 3] = 255;
                    }
            };

            int firstRow = -1, lastRow = -1, maxLen = 1;
            if (lines != null)
            {
                for (int r = 0; r < Math.Min(4, lines.Length); r++)
                {
                    string t = (lines[r] ?? "").Trim();
                    if (t.Length > 0)
                    {
                        if (firstRow < 0) firstRow = r;
                        lastRow = r;
                        if (t.Length > maxLen) maxLen = t.Length;
                    }
                }
            }

            if (firstRow >= 0)
            {
                int rowSpan = lastRow - firstRow + 1;
                int padX = isHanging ? 18 : 14;
                int padY = isHanging ? 18 : 10;
                int scale = 4;
                while (scale > 2)
                {
                    int testW = maxLen * (6 * scale) - scale;
                    int testH = rowSpan * (9 * scale) - (2 * scale);
                    if (testW <= (W - 2 * padX) && testH <= (activeH - 2 * padY)) break;
                    scale--;
                }
                int charAdv = 6 * scale;
                int rowPitch = 9 * scale;
                int totalH = (rowSpan - 1) * rowPitch + 7 * scale;
                int blockTopY = (activeH - totalH) / 2;

                for (int r = firstRow; r <= lastRow; r++)
                {
                    string text = (r < lines.Length && lines[r] != null) ? lines[r].Trim().ToUpperInvariant() : "";
                    if (text.Length == 0) continue;
                    int lineW = text.Length * charAdv - scale;
                    int startX = (W - lineW) / 2;
                    int startY = blockTopY + (r - firstRow) * rowPitch;

                    if (glowing)
                    {
                        for (int ci = 0; ci < text.Length; ci++)
                        {
                            if (!BlockyFont.TryGetValue(text[ci], out string[] glyph)) glyph = BlockyFont[' '];
                            int gx0 = startX + ci * charAdv;
                            for (int gy = 0; gy < 7; gy++)
                                for (int gx = 0; gx < 5; gx++)
                                    if (glyph[gy][gx] == '1')
                                        for (int oy = -1; oy <= 1; oy++)
                                            for (int ox = -1; ox <= 1; ox++)
                                                if (ox != 0 || oy != 0)
                                                    drawBlock(gx0 + (gx + ox) * scale, startY + (gy + oy) * scale, scale, outline);
                        }
                    }
                    for (int ci = 0; ci < text.Length; ci++)
                    {
                        if (!BlockyFont.TryGetValue(text[ci], out string[] glyph)) glyph = BlockyFont[' '];
                        int gx0 = startX + ci * charAdv;
                        for (int gy = 0; gy < 7; gy++)
                            for (int gx = 0; gx < 5; gx++)
                                if (glyph[gy][gx] == '1')
                                    drawBlock(gx0 + gx * scale, startY + gy * scale, scale, fg);
                    }
                }
            }

            return rgba;
        }
    }
}
