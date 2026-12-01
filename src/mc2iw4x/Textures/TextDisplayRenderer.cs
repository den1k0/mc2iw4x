using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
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

        public static byte[] RenderRGBA(TextDisplayEntity td, out int texW, out int texH, out float widthBlocks, out float heightBlocks, out bool hasSemiTransBg)
        {
            string rawText = string.IsNullOrEmpty(td.Text) ? " " : td.Text.Replace("\r\n", "\n");
            int bgA = (td.BackgroundArgb >> 24) & 0xFF;
            int bgR = (td.BackgroundArgb >> 16) & 0xFF;
            int bgG = (td.BackgroundArgb >> 8) & 0xFF;
            int bgB = td.BackgroundArgb & 0xFF;
            hasSemiTransBg = (bgA > 0 && bgA < 250);

            FontStyle style = FontStyle.Regular;
            if (td.Bold) style |= FontStyle.Bold;
            if (td.Italic) style |= FontStyle.Italic;

            // Measure & wrap lines using a clean monospace-like font scaled to Minecraft's 1/40 block-per-pixel standard
            const float pxPerMcPx = 3.0f; // 3 texels per Minecraft font pixel for crisp rendering
            float fontPx = 8.0f * pxPerMcPx;
            float maxLineTexPx = Math.Max(40, Math.Min(400, td.LineWidth)) * pxPerMcPx;

            var wrappedLines = new List<string>();
            using (var tmpBmp = new Bitmap(8, 8))
            using (var g = Graphics.FromImage(tmpBmp))
            using (var font = new Font("Consolas", fontPx, style, GraphicsUnit.Pixel))
            {
                foreach (string para in rawText.Split('\n'))
                {
                    if (string.IsNullOrEmpty(para)) { wrappedLines.Add(""); continue; }
                    string[] words = para.Split(' ');
                    string cur = "";
                    foreach (string w in words)
                    {
                        string cand = string.IsNullOrEmpty(cur) ? w : (cur + " " + w);
                        float cw = g.MeasureString(cand, font).Width;
                        if (cw > maxLineTexPx && !string.IsNullOrEmpty(cur))
                        {
                            wrappedLines.Add(cur);
                            cur = w;
                        }
                        else cur = cand;
                    }
                    wrappedLines.Add(cur);
                }

                float maxW = 24f;
                float lineH = Math.Max(fontPx * 1.25f, 28f);
                foreach (string ln in wrappedLines)
                {
                    float w = g.MeasureString(ln, font).Width;
                    if (w > maxW) maxW = w;
                }

                float padX = 12f, padY = 8f;
                float contentW = maxW + padX * 2f;
                float contentH = wrappedLines.Count * lineH + padY * 2f;

                // Minecraft text_display scale: 1 MC pixel = 1/40 block (0.025 blocks)
                widthBlocks = (contentW / pxPerMcPx) * 0.025f;
                heightBlocks = (contentH / pxPerMcPx) * 0.025f;

                texW = 512;
                texH = (wrappedLines.Count <= 2) ? 128 : (wrappedLines.Count <= 5 ? 256 : 512);

                using (var bmp = new Bitmap(texW, texH, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (var g2 = Graphics.FromImage(bmp))
                {
                    g2.Clear(Color.FromArgb(bgA, bgR, bgG, bgB));
                    g2.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g2.SmoothingMode = SmoothingMode.AntiAlias;

                    float scaleX = texW / contentW;
                    float scaleY = texH / contentH;
                    g2.ScaleTransform(scaleX, scaleY);

                    Color fg = ParseMcColor(td.ColorName, td.TextOpacity);
                    Color shCol = Color.FromArgb(td.TextOpacity, fg.R / 4, fg.G / 4, fg.B / 4);
                    using (var fgBrush = new SolidBrush(fg))
                    using (var shBrush = new SolidBrush(shCol))
                    {
                        for (int i = 0; i < wrappedLines.Count; i++)
                        {
                            string ln = wrappedLines[i];
                            float lw = g2.MeasureString(ln, font).Width;
                            float xPos = padX;
                            if (td.Alignment == "center") xPos = (contentW - lw) * 0.5f;
                            else if (td.Alignment == "right") xPos = contentW - padX - lw;
                            float yPos = padY + i * lineH;
                            if (td.Shadow)
                                g2.DrawString(ln, font, shBrush, xPos + 2.5f, yPos + 2.5f);
                            g2.DrawString(ln, font, fgBrush, xPos, yPos);
                        }
                    }

                    byte[] rgba = new byte[texW * texH * 4];
                    for (int y = 0; y < texH; y++)
                        for (int x = 0; x < texW; x++)
                        {
                            Color c = bmp.GetPixel(x, y);
                            int idx = (y * texW + x) * 4;
                            rgba[idx + 0] = c.R;
                            rgba[idx + 1] = c.G;
                            rgba[idx + 2] = c.B;
                            rgba[idx + 3] = c.A;
                        }
                    return rgba;
                }
            }
        }
    }
}
