using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Textures
{
    public static class TextDisplayRenderer
    {
        private static Color ParseMcColor(string colName, byte alpha)
        {
            if (string.IsNullOrWhiteSpace(colName)) return Color.FromArgb(alpha, 255, 255, 255);
            string c = colName.Trim().ToLowerInvariant();
            if (c.StartsWith("#") && c.Length == 7 &&
                int.TryParse(c.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out int hex))
            {
                return Color.FromArgb(alpha, (hex >> 16) & 0xFF, (hex >> 8) & 0xFF, hex & 0xFF);
            }
            switch (c)
            {
                case "black": return Color.FromArgb(alpha, 0, 0, 0);
                case "dark_blue": return Color.FromArgb(alpha, 0, 0, 170);
                case "dark_green": return Color.FromArgb(alpha, 0, 170, 0);
                case "dark_aqua": return Color.FromArgb(alpha, 0, 170, 170);
                case "dark_red": return Color.FromArgb(alpha, 170, 0, 0);
                case "dark_purple": return Color.FromArgb(alpha, 170, 0, 170);
                case "gold": return Color.FromArgb(alpha, 255, 170, 0);
                case "gray": return Color.FromArgb(alpha, 170, 170, 170);
                case "dark_gray": return Color.FromArgb(alpha, 85, 85, 85);
                case "blue": return Color.FromArgb(alpha, 85, 85, 255);
                case "green": return Color.FromArgb(alpha, 85, 255, 85);
                case "aqua": return Color.FromArgb(alpha, 85, 255, 255);
                case "red": return Color.FromArgb(alpha, 255, 85, 85);
                case "light_purple": return Color.FromArgb(alpha, 255, 85, 255);
                case "yellow": return Color.FromArgb(alpha, 255, 255, 85);
                default: return Color.FromArgb(alpha, 255, 255, 255);
            }
        }

        private static bool[,] ExtractGlyphBitmap(byte[] fontRgba, int fontW, int fontH, char ch, out int advancePx)
        {
            if (ch == ' ')
            {
                advancePx = 4;
                return new bool[4, 8];
            }
            if (fontRgba != null && fontW >= 128 && fontH >= 128 && ch >= 32 && ch <= 126)
            {
                int cellW = fontW / 16;
                int cellH = fontH / 16;
                int gx = (ch % 16) * cellW;
                int gy = (ch / 16) * cellH;
                var bits = new bool[8, 8];
                int maxX = -1;
                for (int y = 0; y < 8; y++)
                {
                    int sy = gy + (y * cellH) / 8;
                    for (int x = 0; x < 8; x++)
                    {
                        int sx = gx + (x * cellW) / 8;
                        int idx = (sy * fontW + sx) * 4;
                        if (fontRgba[idx + 3] >= 128)
                        {
                            bits[x, y] = true;
                            if (x > maxX) maxX = x;
                        }
                    }
                }
                advancePx = (maxX >= 0) ? (maxX + 2) : 4;
                return bits;
            }

            // Crisp 1-bit pixel bitmap fallback for non-ASCII characters (e.g. Cyrillic)
            using (var bmp = new Bitmap(10, 10, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            using (var fnt = new Font("Consolas", 8f, FontStyle.Regular, GraphicsUnit.Pixel))
            {
                g.Clear(Color.Transparent);
                g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;
                g.DrawString(ch.ToString(), fnt, Brushes.White, -1f, 0f);
                var bits = new bool[8, 8];
                int maxX = -1;
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        if (bmp.GetPixel(x, y).A >= 128)
                        {
                            bits[x, y] = true;
                            if (x > maxX) maxX = x;
                        }
                    }
                advancePx = (maxX >= 0) ? (maxX + 2) : 5;
                return bits;
            }
        }

        public static byte[] RenderRGBA(MinecraftTextureLoader texLoader, TextDisplayEntity td, out int texW, out int texH, out float widthBlocks, out float heightBlocks, out bool hasSemiTransBg)
        {
            string rawText = string.IsNullOrEmpty(td.Text) ? " " : td.Text.Replace("\r\n", "\n");
            int bgA = (td.BackgroundArgb >> 24) & 0xFF;
            int bgR = (td.BackgroundArgb >> 16) & 0xFF;
            int bgG = (td.BackgroundArgb >> 8) & 0xFF;
            int bgB = td.BackgroundArgb & 0xFF;
            hasSemiTransBg = (bgA > 0 && bgA < 250);

            byte[] fontRgba = null;
            int fontW = 0, fontH = 0;
            if (texLoader != null && texLoader.ContainsKey("font_ascii"))
                fontRgba = texLoader.LoadPngRGBAFull("font_ascii", out fontW, out fontH);

            var glyphCache = new Dictionary<char, (bool[,] Bits, int Adv)>();
            Func<char, (bool[,] Bits, int Adv)> getGlyph = ch =>
            {
                if (!glyphCache.TryGetValue(ch, out var g))
                {
                    var bits = ExtractGlyphBitmap(fontRgba, fontW, fontH, ch, out int adv);
                    if (td.Bold && ch != ' ') adv += 1;
                    g = (bits, adv);
                    glyphCache[ch] = g;
                }
                return g;
            };
            Func<string, int> measureLine = ln =>
            {
                int w = 0;
                foreach (char c in ln) w += getGlyph(c).Adv;
                return w;
            };

            int maxLineMcPx = Math.Max(32, Math.Min(400, td.LineWidth));
            var wrappedLines = new List<string>();
            foreach (string para in rawText.Split('\n'))
            {
                if (string.IsNullOrEmpty(para)) { wrappedLines.Add(""); continue; }
                string[] words = para.Split(' ');
                string cur = "";
                foreach (string w in words)
                {
                    string cand = string.IsNullOrEmpty(cur) ? w : (cur + " " + w);
                    if (measureLine(cand) > maxLineMcPx && !string.IsNullOrEmpty(cur))
                    {
                        wrappedLines.Add(cur);
                        cur = w;
                    }
                    else cur = cand;
                }
                wrappedLines.Add(cur);
            }
            if (wrappedLines.Count == 0) wrappedLines.Add(" ");

            int maxW = 8;
            foreach (string ln in wrappedLines)
            {
                int lw = measureLine(ln);
                if (lw > maxW) maxW = lw;
            }

            const int lineStep = 10; // Exact Minecraft 8px glyph + 2px line spacing
            int padX = 3, padY = 2;
            int gridW = Math.Max(8, maxW + padX * 2 + (td.Shadow ? 1 : 0));
            int gridH = Math.Max(10, wrappedLines.Count * lineStep - 2 + padY * 2 + (td.Shadow ? 1 : 0));

            // Authentic Minecraft text_display scale: 1 MC pixel = 1/40 block (0.025 blocks)
            widthBlocks = gridW * 0.025f;
            heightBlocks = gridH * 0.025f;

            // Render crisp 1:1 Minecraft pixel canvas
            byte[] grid = new byte[gridW * gridH * 4];
            for (int i = 0; i < grid.Length; i += 4)
            {
                grid[i + 0] = (byte)bgR;
                grid[i + 1] = (byte)bgG;
                grid[i + 2] = (byte)bgB;
                grid[i + 3] = (byte)bgA;
            }

            Color fg = ParseMcColor(td.ColorName, td.TextOpacity);
            Color shCol = Color.FromArgb(td.TextOpacity, fg.R / 4, fg.G / 4, fg.B / 4);

            Action<int, int, Color> plotPx = (px, py, col) =>
            {
                if (px < 0 || px >= gridW || py < 0 || py >= gridH) return;
                int idx = (py * gridW + px) * 4;
                grid[idx + 0] = col.R;
                grid[idx + 1] = col.G;
                grid[idx + 2] = col.B;
                grid[idx + 3] = col.A;
            };

            Action<int, int, bool[,], Color> drawGlyph = (ox, oy, bits, col) =>
            {
                int gw = bits.GetLength(0), gh = bits.GetLength(1);
                for (int y = 0; y < gh; y++)
                {
                    int italicShift = td.Italic ? ((y < 4) ? 1 : 0) : 0;
                    for (int x = 0; x < gw; x++)
                    {
                        if (!bits[x, y]) continue;
                        plotPx(ox + x + italicShift, oy + y, col);
                        if (td.Bold) plotPx(ox + x + italicShift + 1, oy + y, col);
                    }
                }
            };

            for (int li = 0; li < wrappedLines.Count; li++)
            {
                string ln = wrappedLines[li];
                int lw = measureLine(ln);
                int cx = padX;
                if (td.Alignment == "center") cx = (gridW - lw) / 2;
                else if (td.Alignment == "right") cx = gridW - padX - lw;
                int cy = padY + li * lineStep;

                foreach (char ch in ln)
                {
                    var g = getGlyph(ch);
                    if (td.Shadow) drawGlyph(cx + 1, cy + 1, g.Bits, shCol);
                    drawGlyph(cx, cy, g.Bits, fg);
                    cx += g.Adv;
                }
            }

            // Nearest-neighbor upscale to power-of-2 texture (~8x per MC pixel for crisp blocky edges!)
            texW = 128;
            while (texW < 1024 && texW < gridW * 8) texW *= 2;
            texH = 64;
            while (texH < 512 && texH < gridH * 8) texH *= 2;
            return MinecraftTextureLoader.NearestUpscale(grid, gridW, gridH, texW, texH);
        }
    }
}
