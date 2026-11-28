using System;
using Mc2Iw4x.Geometry;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Textures
{
    public static class MinimapRenderer
    {
        public static bool DetectEnclosedRoof(MinecraftWorldVolume vol)
        {
            int capped = 0, total = 0;
            int topStart = Math.Max(0, vol.WY - 4);
            for (int x = 0; x < vol.WX; x++)
                for (int z = 0; z < vol.WZ; z++)
                {
                    total++;
                    for (int y = vol.WY - 1; y >= topStart; y--)
                    {
                        var bn = vol.Blocks[x, y, z].Name;
                        if (!MaterialCatalog.IsAirLike(bn) && bn != "minecraft:barrier")
                        {
                            capped++;
                            break;
                        }
                    }
                }
            return total > 0 && (capped / (float)total) > 0.55f;
        }

        private static bool IsCeilingShell(string n) =>
            n == "minecraft:black_concrete" || n == "minecraft:bedrock" || n == "minecraft:barrier" || n == "minecraft:obsidian";

        private static bool IsWalkableAir(string n) =>
            MaterialCatalog.IsAirLike(n) || n == "minecraft:snow" || MaterialCatalog.IsCarpet(n) ||
            MaterialCatalog.IsRail(n) || MaterialCatalog.IsCrossPlant(n) || MaterialCatalog.IsTorchOrSmall(n) ||
            n == "minecraft:vine" || n == "minecraft:glow_lichen" || n == "minecraft:sculk_vein" ||
            MaterialCatalog.IsSignOrBanner(n) || n == "minecraft:ladder" || n == "minecraft:chain" || n == "minecraft:iron_chain" ||
            n == "minecraft:lantern" || n == "minecraft:soul_lantern" || n == "minecraft:end_rod";

        public static byte[] Render(int size, MinecraftWorldVolume vol, MaterialCatalog catalog, bool isLoadScreen)
        {
            bool enclosedRoof = DetectEnclosedRoof(vol);

            // For enclosed-roof indoor maps, precompute a per-column walkable floor map (ignoring roof shell & hollow attics!)
            bool[,] walkable = null;
            int[,] floorY = null;
            BlockState[,] floorBlock = null;
            if (enclosedRoof)
            {
                walkable = new bool[vol.WX, vol.WZ];
                floorY = new int[vol.WX, vol.WZ];
                floorBlock = new BlockState[vol.WX, vol.WZ];

                // Find the dominant interior ground-floor elevation (mode Y with solid block + 2 air blocks above)
                // so partition walls that stop below the outer black_concrete roof still show up as crisp dark walls!
                int[] floorHist = new int[vol.WY];
                int scanTop = Math.Max(4, vol.WY - 4);
                for (int mx = 0; mx < vol.WX; mx++)
                    for (int mz = 0; mz < vol.WZ; mz++)
                        for (int cy = 0; cy < scanTop - 2; cy++)
                        {
                            var bn = vol.Blocks[mx, cy, mz].Name;
                            if (IsWalkableAir(bn) || bn == "minecraft:barrier" || IsCeilingShell(bn)) continue;
                            if (IsWalkableAir(vol.Blocks[mx, cy + 1, mz].Name) && IsWalkableAir(vol.Blocks[mx, cy + 2, mz].Name))
                            {
                                floorHist[cy]++;
                                break; // lowest walkable floor in this column (actual ground level, not wall tops!)
                            }
                        }

                int baseFloorY = 2, bestCnt = -1;
                for (int cy = 0; cy < Math.Min(vol.WY - 3, Math.Max(10, vol.WY / 2)); cy++)
                    if (floorHist[cy] > bestCnt) { bestCnt = floorHist[cy]; baseFloorY = cy; }

                int maxPlayableY = Math.Min(vol.WY - 4, baseFloorY + 5);
                if (vol.Markers != null && vol.Markers.Count > 0)
                {
                    float maxMkY = 0;
                    foreach (var mk in vol.Markers) if (mk.My > maxMkY) maxMkY = mk.My;
                    maxPlayableY = Math.Min(vol.WY - 4, Math.Max(baseFloorY + 4, (int)Math.Ceiling(maxMkY) + 1));
                }

                for (int mx = 0; mx < vol.WX; mx++)
                    for (int mz = 0; mz < vol.WZ; mz++)
                    {
                        // Walk downward from maxPlayableY looking for a walkable floor (or lava/water) with >= 2 blocks headroom
                        for (int cy = maxPlayableY; cy >= 0; cy--)
                        {
                            var bs = vol.Blocks[mx, cy, mz];
                            if (IsWalkableAir(bs.Name) || bs.Name == "minecraft:barrier" || IsCeilingShell(bs.Name)) continue;
                            bool hasHeadroom = (cy + 2 < vol.WY) && IsWalkableAir(vol.Blocks[mx, cy + 1, mz].Name) && IsWalkableAir(vol.Blocks[mx, cy + 2, mz].Name);
                            if (hasHeadroom)
                            {
                                walkable[mx, mz] = true;
                                floorY[mx, mz] = cy;
                                floorBlock[mx, mz] = bs;
                                break;
                            }
                        }
                    }
            }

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
                    bool isSolidWallColumn = false;

                    if (enclosedRoof)
                    {
                        if (walkable[mx, mz])
                        {
                            topY = floorY[mx, mz];
                            topB = floorBlock[mx, mz];
                        }
                        else
                        {
                            isSolidWallColumn = true;
                        }
                    }
                    else
                    {
                        for (int my = vol.WY - 1; my >= 0; my--)
                        {
                            var bs = vol.Blocks[mx, my, mz];
                            if (MaterialCatalog.IsAirLike(bs.Name) || bs.Name == "minecraft:barrier") continue;
                            // Even on outdoor maps, skip isolated top-layer black_concrete ceiling cap if air exists below
                            if (my >= vol.WY - 2 && IsCeilingShell(bs.Name) && my > 2 && MaterialCatalog.IsAirLike(vol.Blocks[mx, my - 2, mz].Name))
                                continue;
                            topY = my; topB = bs; break;
                        }
                    }

                    int r = 38, g = 42, b = 50;
                    if (isSolidWallColumn)
                    {
                        // Dark silhouette for solid walls, with crisp bright edge next to walkable corridors!
                        bool nearWalkable =
                            (mx > 0 && walkable[mx - 1, mz]) || (mx + 1 < vol.WX && walkable[mx + 1, mz]) ||
                            (mz > 0 && walkable[mx, mz - 1]) || (mz + 1 < vol.WZ && walkable[mx, mz + 1]);
                        if (nearWalkable) { r = 46; g = 50; b = 58; }
                        else { r = 20; g = 22; b = 28; }
                    }
                    else if (topB.Name != "minecraft:air")
                    {
                        int mid = catalog.GetFaceMat(topB, 0, false);
                        var md = catalog.Materials[mid];
                        if (enclosedRoof)
                        {
                            float hLift = 0.90f + 0.35f * (topY / (float)Math.Max(1, vol.WY - 1));
                            r = 56 + (int)(md.AvgR * 0.95f * hLift);
                            g = 58 + (int)(md.AvgG * 0.95f * hLift);
                            b = 64 + (int)(md.AvgB * 0.95f * hLift);
                            if (topB.Name == "minecraft:lava") { r = 255; g = 112; b = 28; }
                            else if (topB.Name == "minecraft:water") { r = 64; g = 148; b = 240; }
                        }
                        else
                        {
                            float shade = 0.72f + 0.28f * (topY / (float)Math.Max(1, vol.WY - 1));
                            r = (int)(md.AvgR * shade); g = (int)(md.AvgG * shade); b = (int)(md.AvgB * shade);
                        }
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
