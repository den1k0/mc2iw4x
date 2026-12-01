using System;
using System.Collections.Generic;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Geometry
{
    /// <summary>
    /// Fast 3D voxel skylight + colored block-light BFS solver.
    /// Computes wall-occluded Minecraft-style colored illumination from torches, lanterns,
    /// soul lanterns, lava, campfires, glowstone, light blocks, redstone torches, etc.
    /// </summary>
    public sealed class WorldLighter
    {
        private readonly int _wx, _wy, _wz;
        private readonly byte[,,] _sky;
        private readonly float[,,] _lr;
        private readonly float[,,] _lg;
        private readonly float[,,] _lb;
        private readonly bool[,,] _opaque;

        public int LightSourceCount { get; private set; }

        public WorldLighter(MinecraftWorldVolume vol, Action<string> log = null)
        {
            _wx = vol.WX; _wy = vol.WY; _wz = vol.WZ;
            _sky = new byte[_wx, _wy, _wz];
            _lr = new float[_wx, _wy, _wz];
            _lg = new float[_wx, _wy, _wz];
            _lb = new float[_wx, _wy, _wz];
            _opaque = new bool[_wx, _wy, _wz];

            var world = vol.Blocks;
            for (int x = 0; x < _wx; x++)
                for (int y = 0; y < _wy; y++)
                    for (int z = 0; z < _wz; z++)
                        _opaque[x, y, z] = MaterialCatalog.IsFullOpaqueCube(world[x, y, z]);

            ComputeSkylight(world);
            ComputeBlockLight(world);
            log?.Invoke($"Computed 3D voxel lighting ({LightSourceCount} light-emitting blocks).");
        }

        public static bool TryGetBlockEmission(BlockState bs, out int level, out float r, out float g, out float b)
        {
            level = 0; r = 0; g = 0; b = 0;
            string n = bs.Name;
            if (string.IsNullOrEmpty(n)) return false;

            if (n == "minecraft:light")
            {
                level = (bs.Level > 0) ? Math.Min(15, bs.Level) : 14;
                r = 1.00f; g = 0.94f; b = 0.84f;
                return true;
            }
            if (n == "minecraft:lava" || n == "minecraft:lava_cauldron")
            {
                level = 15; r = 1.35f; g = 0.68f; b = 0.22f;
                return true;
            }
            if (n == "minecraft:sea_pickle" && bs.Waterlogged)
            {
                level = Math.Min(15, 6 + Math.Max(1, bs.Amount) * 3);
                r = 0.65f; g = 0.96f; b = 0.78f;
                return true;
            }
            if (n == "minecraft:enchanting_table")
            {
                level = 7; r = 0.65f; g = 0.45f; b = 1.00f;
                return true;
            }
            if (n == "minecraft:lantern")
            {
                level = 15; r = 1.00f; g = 0.78f; b = 0.44f;
                return true;
            }
            if (n == "minecraft:torch" || n == "minecraft:wall_torch")
            {
                level = 14; r = 1.00f; g = 0.72f; b = 0.38f;
                return true;
            }
            if (n == "minecraft:soul_lantern" || n == "minecraft:soul_torch" || n == "minecraft:soul_wall_torch" ||
                n == "minecraft:soul_fire" || (n == "minecraft:soul_campfire" && bs.Lit))
            {
                level = (n == "minecraft:soul_campfire") ? 13 : 11;
                r = 0.30f; g = 0.86f; b = 1.00f;
                return true;
            }
            if (n == "minecraft:fire" || (n == "minecraft:campfire" && bs.Lit))
            {
                level = 15; r = 1.00f; g = 0.62f; b = 0.25f;
                return true;
            }
            if (n == "minecraft:glowstone" || n == "minecraft:shroomlight" || n == "minecraft:jack_o_lantern" || n == "minecraft:ochre_froglight")
            {
                level = 15; r = 1.00f; g = 0.82f; b = 0.48f;
                return true;
            }
            if (n == "minecraft:sea_lantern" || n == "minecraft:beacon" || n == "minecraft:end_rod")
            {
                level = 14; r = 0.78f; g = 0.94f; b = 1.00f;
                return true;
            }
            if ((n == "minecraft:redstone_lamp" || n == "minecraft:furnace" || n == "minecraft:blast_furnace" || n == "minecraft:smoker" || n.Contains("copper_bulb")) && bs.Lit)
            {
                level = 14; r = 1.00f; g = 0.76f; b = 0.42f;
                return true;
            }
            if (n == "minecraft:redstone_torch" || n == "minecraft:redstone_wall_torch")
            {
                level = 8; r = 1.00f; g = 0.24f; b = 0.18f;
                return true;
            }
            if (n == "minecraft:candle" && bs.Lit)
            {
                level = Math.Min(15, 6 + bs.Candles * 2);
                r = 1.00f; g = 0.74f; b = 0.36f;
                return true;
            }
            if (n == "minecraft:glow_lichen")
            {
                level = 7; r = 0.62f; g = 0.86f; b = 0.80f;
                return true;
            }
            if (n == "minecraft:magma_block")
            {
                level = 7; r = 1.00f; g = 0.38f; b = 0.12f;
                return true;
            }
            if (n == "minecraft:crying_obsidian" || n == "minecraft:amethyst_cluster" || n == "minecraft:respawn_anchor")
            {
                level = 9; r = 0.74f; g = 0.42f; b = 1.00f;
                return true;
            }
            if (n == "minecraft:verdant_froglight") { level = 15; r = 0.72f; g = 1.00f; b = 0.78f; return true; }
            if (n == "minecraft:pearlescent_froglight") { level = 15; r = 0.96f; g = 0.80f; b = 1.00f; return true; }
            return false;
        }

        private void ComputeSkylight(BlockState[,,] world)
        {
            var q = new Queue<int>();
            for (int x = 0; x < _wx; x++)
                for (int z = 0; z < _wz; z++)
                {
                    int cur = 15;
                    for (int y = _wy - 1; y >= 0; y--)
                    {
                        if (_opaque[x, y, z]) { cur = 0; continue; }
                        string n = world[x, y, z].Name;
                        if (n == "minecraft:water" || n.Contains("leaves")) cur = Math.Max(0, cur - 2);
                        if (cur > 0)
                        {
                            _sky[x, y, z] = (byte)cur;
                            q.Enqueue((x * _wy + y) * _wz + z);
                        }
                    }
                }

            int[] dx = { 1, -1, 0, 0, 0, 0 };
            int[] dy = { 0, 0, 1, -1, 0, 0 };
            int[] dz = { 0, 0, 0, 0, 1, -1 };

            while (q.Count > 0)
            {
                int k = q.Dequeue();
                int z = k % _wz; k /= _wz;
                int y = k % _wy; int x = k / _wy;
                int nxt = _sky[x, y, z] - 1;
                if (nxt <= 0) continue;

                for (int d = 0; d < 6; d++)
                {
                    int nx = x + dx[d], ny = y + dy[d], nz = z + dz[d];
                    if (nx < 0 || nx >= _wx || ny < 0 || ny >= _wy || nz < 0 || nz >= _wz) continue;
                    if (_opaque[nx, ny, nz]) continue;
                    if (nxt > _sky[nx, ny, nz])
                    {
                        _sky[nx, ny, nz] = (byte)nxt;
                        q.Enqueue((nx * _wy + ny) * _wz + nz);
                    }
                }
            }
        }

        private void ComputeBlockLight(BlockState[,,] world)
        {
            var q = new Queue<int>();
            var inQ = new bool[_wx, _wy, _wz];

            for (int x = 0; x < _wx; x++)
                for (int y = 0; y < _wy; y++)
                    for (int z = 0; z < _wz; z++)
                    {
                        if (!TryGetBlockEmission(world[x, y, z], out int lvl, out float er, out float eg, out float eb)) continue;
                        LightSourceCount++;
                        float inten = lvl / 15.0f;
                        float rr = er * inten, gg = eg * inten, bb = eb * inten;
                        if (rr > _lr[x, y, z] || gg > _lg[x, y, z] || bb > _lb[x, y, z])
                        {
                            if (rr > _lr[x, y, z]) _lr[x, y, z] = rr;
                            if (gg > _lg[x, y, z]) _lg[x, y, z] = gg;
                            if (bb > _lb[x, y, z]) _lb[x, y, z] = bb;
                            inQ[x, y, z] = true;
                            q.Enqueue((x * _wy + y) * _wz + z);
                        }
                    }

            int[] dx = { 1, -1, 0, 0, 0, 0 };
            int[] dy = { 0, 0, 1, -1, 0, 0 };
            int[] dz = { 0, 0, 0, 0, 1, -1 };
            const float stepDecay = 1.0f / 14.0f;

            while (q.Count > 0)
            {
                int k = q.Dequeue();
                int z = k % _wz; k /= _wz;
                int y = k % _wy; int x = k / _wy;
                inQ[x, y, z] = false;

                // Proportional decay preserves warm orange/cyan light color across the entire 14-block radius
                // instead of killing lower channels (like lava's green/blue) after 2-4 blocks!
                float maxC = Math.Max(_lr[x, y, z], Math.Max(_lg[x, y, z], _lb[x, y, z]));
                if (maxC <= stepDecay + 0.02f) continue;
                float scale = (maxC - stepDecay) / maxC;
                float nr = _lr[x, y, z] * scale;
                float ng = _lg[x, y, z] * scale;
                float nb = _lb[x, y, z] * scale;

                for (int d = 0; d < 6; d++)
                {
                    int nx = x + dx[d], ny = y + dy[d], nz = z + dz[d];
                    if (nx < 0 || nx >= _wx || ny < 0 || ny >= _wy || nz < 0 || nz >= _wz) continue;
                    if (_opaque[nx, ny, nz]) continue;

                    bool changed = false;
                    if (nr > _lr[nx, ny, nz] + 0.01f) { _lr[nx, ny, nz] = nr; changed = true; }
                    if (ng > _lg[nx, ny, nz] + 0.01f) { _lg[nx, ny, nz] = ng; changed = true; }
                    if (nb > _lb[nx, ny, nz] + 0.01f) { _lb[nx, ny, nz] = nb; changed = true; }

                    if (changed && !inQ[nx, ny, nz])
                    {
                        inQ[nx, ny, nz] = true;
                        q.Enqueue((nx * _wy + ny) * _wz + nz);
                    }
                }
            }
        }

        public void SampleVoxel(float fx, float fy, float fz, out float sky, out float r, out float g, out float b)
        {
            int x0 = Math.Max(0, Math.Min(_wx - 1, (int)Math.Floor(fx)));
            int y0 = Math.Max(0, Math.Min(_wy - 1, (int)Math.Floor(fy)));
            int z0 = Math.Max(0, Math.Min(_wz - 1, (int)Math.Floor(fz)));

            // Smooth 2x2x2 neighborhood sample ignoring opaque voxels (prevents dark wall-interior bleeding)
            float sumSky = 0, sumR = 0, sumG = 0, sumB = 0, wSum = 0;
            for (int ox = 0; ox <= 1; ox++)
                for (int oy = 0; oy <= 1; oy++)
                    for (int oz = 0; oz <= 1; oz++)
                    {
                        int ix = Math.Max(0, Math.Min(_wx - 1, x0 + ox));
                        int iy = Math.Max(0, Math.Min(_wy - 1, y0 + oy));
                        int iz = Math.Max(0, Math.Min(_wz - 1, z0 + oz));
                        if (_opaque[ix, iy, iz]) continue;
                        float tx = (ox == 0) ? (1.0f - Math.Abs(fx - ix)) : (1.0f - Math.Abs(fx - ix));
                        float ty = 1.0f - Math.Abs(fy - iy);
                        float tz = 1.0f - Math.Abs(fz - iz);
                        float wt = Math.Max(0.05f, tx) * Math.Max(0.05f, ty) * Math.Max(0.05f, tz);
                        sumSky += (_sky[ix, iy, iz] / 15.0f) * wt;
                        sumR += _lr[ix, iy, iz] * wt;
                        sumG += _lg[ix, iy, iz] * wt;
                        sumB += _lb[ix, iy, iz] * wt;
                        wSum += wt;
                    }

            if (wSum > 0.001f)
            {
                sky = sumSky / wSum;
                r = sumR / wSum;
                g = sumG / wSum;
                b = sumB / wSum;
            }
            else
            {
                sky = _sky[x0, y0, z0] / 15.0f;
                r = _lr[x0, y0, z0];
                g = _lg[x0, y0, z0];
                b = _lb[x0, y0, z0];
            }
        }
    }
}
