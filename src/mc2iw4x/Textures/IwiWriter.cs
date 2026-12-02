using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Mc2Iw4x.Textures
{
    public static class IwiWriter
    {
        public static byte[] BuildIwiRGBA(int w, int h, byte[] rgba, bool isUi, bool noPicmip = false)
        {
            var mips = new List<byte[]>();
            byte[] cur = rgba;
            int cw = w, ch = h;
            while (true)
            {
                byte[] bgra = new byte[cw * ch * 4];
                for (int i = 0; i < cw * ch; i++)
                {
                    bgra[i * 4 + 0] = cur[i * 4 + 2];
                    bgra[i * 4 + 1] = cur[i * 4 + 1];
                    bgra[i * 4 + 2] = cur[i * 4 + 0];
                    bgra[i * 4 + 3] = cur[i * 4 + 3];
                }
                mips.Add(bgra);
                if (isUi || (cw == 1 && ch == 1)) break;
                int nw = Math.Max(1, cw / 2), nh = Math.Max(1, ch / 2);
                byte[] nxt = new byte[nw * nh * 4];
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                    {
                        int r = 0, g = 0, b = 0, a = 0, aWeight = 0;
                        for (int dy = 0; dy < 2; dy++)
                            for (int dx = 0; dx < 2; dx++)
                            {
                                int sx = Math.Min(cw - 1, x * 2 + dx), sy = Math.Min(ch - 1, y * 2 + dy);
                                int si = (sy * cw + sx) * 4;
                                int sa = cur[si + 3];
                                a += sa;
                                if (sa > 0) { r += cur[si] * sa; g += cur[si + 1] * sa; b += cur[si + 2] * sa; aWeight += sa; }
                            }
                        int di = (y * nw + x) * 4;
                        if (aWeight > 0)
                        {
                            nxt[di + 0] = (byte)(r / aWeight);
                            nxt[di + 1] = (byte)(g / aWeight);
                            nxt[di + 2] = (byte)(b / aWeight);
                        }
                        nxt[di + 3] = (byte)(a >> 2);
                    }
                cur = nxt; cw = nw; ch = nh;
            }
            mips.Reverse();

            int totalData = 0;
            foreach (var m in mips) totalData += m.Length;
            uint[] pm = new uint[4];
            if (isUi)
            {
                uint endOff = (uint)(32 + totalData);
                pm[0] = endOff; pm[1] = endOff; pm[2] = endOff; pm[3] = endOff;
            }
            else
            {
                int cum = totalData;
                for (int i = 0; i < 4; i++)
                {
                    pm[i] = (uint)(32 + cum);
                    int idx = mips.Count - 1 - i;
                    if (idx >= 0) cum -= mips[idx].Length;
                }
            }

            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(Encoding.ASCII.GetBytes("IWi"));
                bw.Write((byte)8);
                bw.Write((uint)(isUi ? 0x00000003u : (noPicmip ? 0x00000001u : 0x00000000u)));
                bw.Write((byte)1); // IMG_FORMAT_BITMAP_RGBA
                bw.Write((byte)0);
                bw.Write((ushort)w);
                bw.Write((ushort)h);
                bw.Write((ushort)1);
                for (int i = 0; i < 4; i++) bw.Write(pm[i]);
                foreach (var m in mips) bw.Write(m);
                return ms.ToArray();
            }
        }

        public static void WriteIw4xImage(string path, byte mapType, byte semantic, byte category,
                                          ushort w, ushort h, ushort depth, uint d3dFormat, byte[] data)
        {
            using (var fs = File.Create(path))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("IW4xImg"));
                bw.Write((byte)1);
                bw.Write(mapType);
                bw.Write(semantic);
                bw.Write(category);
                bw.Write((uint)data.Length);
                bw.Write((byte)1); bw.Write((byte)2); bw.Write((byte)0); bw.Write((byte)0); bw.Write((byte)0);
                bw.Write(w); bw.Write(h); bw.Write(depth);
                bw.Write(d3dFormat);
                bw.Write(data);
            }
        }

        public static byte[] GenerateProceduralCubemap64(bool snowy, bool isIndoor = false)
        {
            using (var ms = new MemoryStream())
            {
                for (int face = 0; face < 6; face++)
                    for (int y = 0; y < 64; y++)
                        for (int x = 0; x < 64; x++)
                        {
                            byte r, g, b;
                            if (isIndoor)
                            {
                                r = (face == 2) ? (byte)24 : (face == 3 ? (byte)14 : (byte)20);
                                g = (face == 2) ? (byte)24 : (face == 3 ? (byte)14 : (byte)20);
                                b = (face == 2) ? (byte)28 : (face == 3 ? (byte)16 : (byte)24);
                            }
                            else if (snowy)
                            {
                                r = (face == 2) ? (byte)155 : (face == 3 ? (byte)165 : (byte)162);
                                g = (face == 2) ? (byte)176 : (face == 3 ? (byte)172 : (byte)176);
                                b = (face == 2) ? (byte)204 : (face == 3 ? (byte)184 : (byte)196);
                            }
                            else
                            {
                                r = (face == 2) ? (byte)135 : (face == 3 ? (byte)110 : (byte)155);
                                g = (face == 2) ? (byte)178 : (face == 3 ? (byte)112 : (byte)178);
                                b = (face == 2) ? (byte)222 : (face == 3 ? (byte)108 : (byte)205);
                            }
                            ms.WriteByte(b); ms.WriteByte(g); ms.WriteByte(r); ms.WriteByte(255);
                        }
                return ms.ToArray();
            }
        }
    }
}
