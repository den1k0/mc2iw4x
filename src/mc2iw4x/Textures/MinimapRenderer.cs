using System;
using Mc2Iw4x.Geometry;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Textures
{
    public static class MinimapRenderer
    {
        public static byte[] Render(int size, MinecraftWorldVolume vol, MaterialCatalog catalog, bool isLoadScreen)
        {
            byte[] p = new byte[size * size * 4];
            for (int py = 0; py < size; py++)
                for (int px = 0; px < size; px++)
                {
                    int mx, mz;
                    if (isLoadScreen)
                    {
                        mx = (px * vol.WX) / size;
                        mz = (py * vol.WZ) / size;
                    }
                    else
                    {
                        // Rotate 90° CCW so compass_map matches IW4 default northyaw=0
                        mx = ((size - 1 - py) * vol.WX) / size;
                        mz = (px * vol.WZ) / size;
                    }
                    mx = Math.Max(0, Math.Min(vol.WX - 1, mx));
                    mz = Math.Max(0, Math.Min(vol.WZ - 1, mz));

                    int topY = 0;
                    BlockState topB = new BlockState { Name = "minecraft:air", Layers = 1 };
                    for (int my = vol.WY - 1; my >= 0; my--)
                    {
                        var bs = vol.Blocks[mx, my, mz];
                        if (MaterialCatalog.IsAirLike(bs.Name) || bs.Name == "minecraft:barrier") continue;
                        topY = my; topB = bs; break;
                    }
                    int r = 55, g = 65, b = 78;
                    if (topB.Name != "minecraft:air")
                    {
                        int mid = catalog.GetFaceMat(topB, 0, false);
                        var md = catalog.Materials[mid];
                        float shade = 0.72f + 0.28f * (topY / (float)Math.Max(1, vol.WY - 1));
                        r = (int)(md.AvgR * shade); g = (int)(md.AvgG * shade); b = (int)(md.AvgB * shade);
                    }
                    if (isLoadScreen)
                    {
                        float ddx = (px - size * 0.5f) / (size * 0.5f), ddy = (py - size * 0.5f) / (size * 0.5f);
                        float vig = Math.Max(0.45f, 1.0f - (ddx * ddx + ddy * ddy) * 0.38f);
                        r = (int)(r * vig); g = (int)(g * vig); b = (int)(b * vig);
                    }
                    int idx = (py * size + px) * 4;
                    p[idx] = (byte)Math.Min(255, Math.Max(0, r));
                    p[idx + 1] = (byte)Math.Min(255, Math.Max(0, g));
                    p[idx + 2] = (byte)Math.Min(255, Math.Max(0, b));
                    p[idx + 3] = 255;
                }
            return p;
        }
    }
}
