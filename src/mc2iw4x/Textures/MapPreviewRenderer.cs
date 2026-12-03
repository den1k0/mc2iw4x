using System;
using System.Threading.Tasks;
using Mc2Iw4x.Geometry;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Textures
{
    /// <summary>
    /// Fast multi-threaded 3D voxel DDA raytracer that renders an authentic Minecraft perspective
    /// preview image (with real block textures, directional sunlight, cast shadows, AO, translucent
    /// water/glass, sky gradient, and automatic indoor roof cutaway) for IW4x map previews &amp; loadscreens.
    /// </summary>
    public static class MapPreviewRenderer
    {
        private struct Cell
        {
            public short TopMat;
            public short SideMat;
            public byte Kind; // 0=Air, 1=Solid, 2=Water, 3=Glass, 4=Emissive
        }

        private static bool IsShellBlock(string n) =>
            n == "minecraft:black_concrete" || n == "minecraft:bedrock" || n == "minecraft:barrier" || n == "minecraft:obsidian";

        public static byte[] Render(int size, MinecraftWorldVolume vol, MaterialCatalog cat, MapBuildConfig cfg)
        {
            int WX = vol.WX, WY = vol.WY, WZ = vol.WZ;
            bool enclosedRoof = MinimapRenderer.DetectEnclosedRoof(vol);

            // For enclosed indoor maps (black_concrete / bedrock box ceiling), slice away the top shell cap
            // so the 3D render looks cleanly into the arena instead of staring at a black concrete lid!
            int yCut = WY;
            if (enclosedRoof)
            {
                // Find highest non-shell interior level
                for (int y = WY - 1; y >= 4; y--)
                {
                    int shellCnt = 0, solidCnt = 0;
                    for (int x = 0; x < WX; x += 2)
                        for (int z = 0; z < WZ; z += 2)
                        {
                            string bn = vol.Blocks[x, y, z].Name;
                            if (MaterialCatalog.IsAirLike(bn)) continue;
                            solidCnt++;
                            if (IsShellBlock(bn)) shellCnt++;
                        }
                    if (solidCnt > 0 && (shellCnt / (float)solidCnt) > 0.45f) yCut = y;
                    else if (yCut < WY) break;
                }
                if (yCut == WY) yCut = Math.Max(6, WY - 3);
            }

            // Build compact voxel grid with pre-resolved material indices (top + side), cached by block name
            var grid = new Cell[WX, WY, WZ];
            var matCache = new System.Collections.Generic.Dictionary<string, (short Top, short Side)>(256);
            int minX = WX, maxX = 0, minY = WY, maxY = 0, minZ = WZ, maxZ = 0;
            for (int x = 0; x < WX; x++)
                for (int y = 0; y < yCut; y++)
                    for (int z = 0; z < WZ; z++)
                    {
                        var bs = vol.Blocks[x, y, z];
                        string bn = bs.Name;
                        if (MaterialCatalog.IsAirLike(bn) || bn == "minecraft:barrier") continue;
                        if (enclosedRoof && IsShellBlock(bn) && (x <= 1 || x >= WX - 2 || z <= 1 || z >= WZ - 2 || y >= yCut - 1)) continue;

                        byte kind = 1;
                        if (bn == "minecraft:water") kind = 2;
                        else if (bn.Contains("glass") || bn == "minecraft:ice") kind = 3;
                        else if (WorldLighter.TryGetBlockEmission(bs, out int em, out _, out _, out _) && em >= 10) kind = 4;

                        bool snowy = (bn == "minecraft:grass_block" && y + 1 < WY &&
                            (vol.Blocks[x, y + 1, z].Name == "minecraft:snow" || vol.Blocks[x, y + 1, z].Name == "minecraft:snow_block"));
                        string ck = snowy ? (bn + "#s") : bn;
                        if (!matCache.TryGetValue(ck, out var ms))
                        {
                            ms = ((short)cat.GetFaceMat(bs, 0, snowy), (short)cat.GetFaceMat(bs, 2, snowy));
                            matCache[ck] = ms;
                        }
                        grid[x, y, z] = new Cell { TopMat = ms.Top, SideMat = ms.Side, Kind = kind };

                        if (kind == 1 || kind == 2 || kind == 4)
                        {
                            if (x < minX) minX = x; if (x > maxX) maxX = x;
                            if (y < minY) minY = y; if (y > maxY) maxY = y;
                            if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                        }
                    }

            if (minX > maxX) { minX = 0; maxX = WX - 1; minY = 0; maxY = Math.Max(1, yCut - 1); minZ = 0; maxZ = WZ - 1; }

            // Snapshot material 16x16 thumbnails + fallback avg colors for lock-free parallel rendering
            int matCount = cat.Materials.Count;
            var thumbs = new byte[matCount][];
            var avgs = new (byte R, byte G, byte B)[matCount];
            for (int i = 0; i < matCount; i++)
            {
                var md = cat.Materials[i];
                thumbs[i] = md.Thumb16;
                avgs[i] = (md.AvgR, md.AvgG, md.AvgB);
            }

            // Pick the best of 4 diagonal elevated hero camera angles (the one with clearest visibility of the map core!)
            float cx = (minX + maxX + 1) * 0.5f;
            float cz = (minZ + maxZ + 1) * 0.5f;
            float spanX = Math.Max(16f, maxX - minX + 1);
            float spanZ = Math.Max(16f, maxZ - minZ + 1);
            float spanY = Math.Max(8f, maxY - minY + 1);
            float targetY = minY + spanY * 0.38f;
            float radius = (float)Math.Sqrt(spanX * spanX + spanZ * spanZ) * 0.54f;
            float camH = Math.Min(maxY + 34f, targetY + Math.Max(18f, radius * 0.62f));

            float[] cornerDirs = { -1f, -1f,  1f, -1f,  1f, 1f,  -1f, 1f };
            int bestCorner = 0;
            float bestScore = -1f;
            for (int ci = 0; ci < 4; ci++)
            {
                float dx = cornerDirs[ci * 2], dz = cornerDirs[ci * 2 + 1];
                float sx = cx + dx * radius * 0.72f;
                float sy = camH;
                float sz = cz + dz * radius * 0.72f;
                // Sample a 5x3 grid of sightlines toward center to score unobstructed view
                float score = 0f;
                for (int u = -2; u <= 2; u++)
                    for (int v = -1; v <= 1; v++)
                    {
                        float tx = cx + u * spanX * 0.14f, ty = targetY + v * spanY * 0.15f, tz = cz + u * spanZ * 0.14f;
                        float rdx = tx - sx, rdy = ty - sy, rdz = tz - sz;
                        float rl = (float)Math.Sqrt(rdx * rdx + rdy * rdy + rdz * rdz);
                        if (rl < 1e-3f) continue;
                        rdx /= rl; rdy /= rl; rdz /= rl;
                        if (TraceDistance(grid, WX, WY, WZ, sx, sy, sz, rdx, rdy, rdz, rl, out float hitD))
                            score += hitD / rl; // prefer views that reach deeper into the center (not blocked by a close border wall!)
                    }
                if (score > bestScore) { bestScore = score; bestCorner = ci; }
            }

            float camX = cx + cornerDirs[bestCorner * 2] * radius * 0.72f;
            float camY = camH;
            float camZ = cz + cornerDirs[bestCorner * 2 + 1] * radius * 0.72f;

            // Camera basis (16:9 horizontal FOV inside 512x512 IWI so IW4x widescreen map preview is unstretched!)
            float fx = cx - camX, fy = targetY - camY, fz = cz - camZ;
            float fl = (float)Math.Sqrt(fx * fx + fy * fy + fz * fz);
            fx /= fl; fy /= fl; fz /= fl;
            // Right = normalize(cross(fwd, up(0,1,0)))
            float rx = -fz, ry = 0f, rz = fx;
            float rl2 = (float)Math.Sqrt(rx * rx + rz * rz);
            rx /= rl2; rz /= rl2;
            // True Up = cross(right, fwd)
            float ux = ry * fz - rz * fy;
            float uy = rz * fx - rx * fz;
            float uz = rx * fy - ry * fx;

            float fovTanV = 0.44f;
            float fovTanH = fovTanV * 1.55f; // matches IW4x widescreen loadscreen & preview card aspect

            // Sun direction & sky/fog palette matching weather preset
            float sunX = 0.56f, sunY = 0.74f, sunZ = 0.37f;
            float skyTopR = 92f, skyTopG = 148f, skyTopB = 224f;
            float skyBotR = 190f, skyBotG = 216f, skyBotB = 242f;
            float fogR = 188f, fogG = 208f, fogB = 230f;
            float fogStrength = 0.35f;
            if (cfg.EnableSnowFx)
            {
                skyTopR = 158f; skyTopG = 176f; skyTopB = 202f;
                skyBotR = 218f; skyBotG = 228f; skyBotB = 240f;
                fogR = 212f; fogG = 222f; fogB = 236f; fogStrength = 0.45f;
            }
            else if (cfg.EnableRainFx)
            {
                skyTopR = 78f; skyTopG = 92f; skyTopB = 112f;
                skyBotR = 138f; skyBotG = 150f; skyBotB = 166f;
                fogR = 132f; fogG = 144f; fogB = 158f; fogStrength = 0.52f;
            }
            else if (cfg.WeatherPreset == "Overcast Fog")
            {
                skyTopR = 128f; skyTopG = 140f; skyTopB = 156f;
                skyBotR = 186f; skyBotG = 194f; skyBotB = 206f;
                fogR = 182f; fogG = 190f; fogB = 202f; fogStrength = 0.48f;
            }
            else if (enclosedRoof || cfg.WeatherPreset == "Indoor / Dungeon")
            {
                skyTopR = 26f; skyTopG = 30f; skyTopB = 42f;
                skyBotR = 46f; skyBotG = 52f; skyBotB = 68f;
                fogR = 40f; fogG = 46f; fogB = 60f; fogStrength = 0.32f;
            }

            float maxDist = Math.Max(WX, Math.Max(WY, WZ)) * 2.5f;
            byte[] pixels = new byte[size * size * 4];

            Parallel.For(0, size, py =>
            {
                float ndcY = 1.0f - 2.0f * ((py + 0.5f) / size);
                for (int px = 0; px < size; px++)
                {
                    float ndcX = 2.0f * ((px + 0.5f) / size) - 1.0f;
                    float dx = fx + rx * (ndcX * fovTanH) + ux * (ndcY * fovTanV);
                    float dy = fy + ry * (ndcX * fovTanH) + uy * (ndcY * fovTanV);
                    float dz = fz + rz * (ndcX * fovTanH) + uz * (ndcY * fovTanV);
                    float invL = 1.0f / (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    dx *= invL; dy *= invL; dz *= invL;

                    // Sky gradient background
                    float skyT = Math.Max(0f, Math.Min(1f, (dy + 0.15f) * 1.45f));
                    float outR = skyBotR + (skyTopR - skyBotR) * skyT;
                    float outG = skyBotG + (skyTopG - skyBotG) * skyT;
                    float outB = skyBotB + (skyTopB - skyBotB) * skyT;

                    // Subtle sun disc glow in clear sky
                    if (!cfg.EnableRainFx && !enclosedRoof)
                    {
                        float sunDot = Math.Max(0f, dx * sunX + dy * sunY + dz * sunZ);
                        float glow = (float)Math.Pow(sunDot, 16.0) * 65f;
                        outR = Math.Min(255f, outR + glow);
                        outG = Math.Min(255f, outG + glow * 0.94f);
                        outB = Math.Min(255f, outB + glow * 0.78f);
                    }

                    // 3D DDA march (supports up to 2 transparent water/glass layers!)
                    float accR = 0f, accG = 0f, accB = 0f, remain = 1f;
                    float tStart = 0f, tEnd = maxDist;
                    if (IntersectBox(camX, camY, camZ, dx, dy, dz, 0, 0, 0, WX, WY, WZ, out float tb0, out float tb1))
                    {
                        tStart = Math.Max(0.01f, tb0);
                        tEnd = Math.Min(maxDist, tb1);
                        float ox = camX + dx * tStart, oy = camY + dy * tStart, oz = camZ + dz * tStart;
                        int ix = Math.Max(0, Math.Min(WX - 1, (int)Math.Floor(ox)));
                        int iy = Math.Max(0, Math.Min(WY - 1, (int)Math.Floor(oy)));
                        int iz = Math.Max(0, Math.Min(WZ - 1, (int)Math.Floor(oz)));

                        int stepX = dx >= 0 ? 1 : -1, stepY = dy >= 0 ? 1 : -1, stepZ = dz >= 0 ? 1 : -1;
                        float tDeltaX = Math.Abs(dx) > 1e-6f ? Math.Abs(1f / dx) : 1e9f;
                        float tDeltaY = Math.Abs(dy) > 1e-6f ? Math.Abs(1f / dy) : 1e9f;
                        float tDeltaZ = Math.Abs(dz) > 1e-6f ? Math.Abs(1f / dz) : 1e9f;

                        float tMaxX = Math.Abs(dx) > 1e-6f ? ((stepX > 0 ? (ix + 1 - ox) : (ox - ix)) * tDeltaX) : 1e9f;
                        float tMaxY = Math.Abs(dy) > 1e-6f ? ((stepY > 0 ? (iy + 1 - oy) : (oy - iy)) * tDeltaY) : 1e9f;
                        float tMaxZ = Math.Abs(dz) > 1e-6f ? ((stepZ > 0 ? (iz + 1 - oz) : (oz - iz)) * tDeltaZ) : 1e9f;

                        float curT = 0f;
                        int hitAxis = 1; // 0=X, 1=Y, 2=Z
                        int hitSign = 1;
                        int transHits = 0;

                        for (int step = 0; step < 340; step++)
                        {
                            if (ix < 0 || ix >= WX || iy < 0 || iy >= WY || iz < 0 || iz >= WZ) break;
                            var cell = grid[ix, iy, iz];
                            if (cell.Kind != 0)
                            {
                                float hitT = tStart + curT;
                                float hx = camX + dx * hitT, hy = camY + dy * hitT, hz = camZ + dz * hitT;
                                float u, v;
                                if (hitAxis == 1) { u = hx - (float)Math.Floor(hx); v = hz - (float)Math.Floor(hz); }
                                else if (hitAxis == 0) { u = hz - (float)Math.Floor(hz); v = 1f - (hy - (float)Math.Floor(hy)); }
                                else { u = hx - (float)Math.Floor(hx); v = 1f - (hy - (float)Math.Floor(hy)); }

                                int matIdx = (hitAxis == 1) ? cell.TopMat : cell.SideMat;
                                float tr = 160f, tg = 160f, tb = 160f;
                                if (matIdx >= 0 && matIdx < matCount)
                                {
                                    var th = thumbs[matIdx];
                                    if (th != null)
                                    {
                                        int tx = Math.Max(0, Math.Min(15, (int)(u * 16f)));
                                        int ty = Math.Max(0, Math.Min(15, (int)(v * 16f)));
                                        int ti = (ty * 16 + tx) * 4;
                                        tr = th[ti]; tg = th[ti + 1]; tb = th[ti + 2];
                                    }
                                    else
                                    {
                                        tr = avgs[matIdx].R; tg = avgs[matIdx].G; tb = avgs[matIdx].B;
                                    }
                                }

                                // Shading: face normal + soft cast sun shadow + simple voxel AO
                                float faceShade = (hitAxis == 1) ? (hitSign > 0 ? 1.00f : 0.56f) : (hitAxis == 0 ? 0.84f : 0.72f);
                                float light = faceShade;
                                if (cell.Kind == 4)
                                {
                                    light = 1.22f; // emissive glow!
                                }
                                else
                                {
                                    // Cast sun shadow ray from slightly outside the hit face
                                    float nx = hitAxis == 0 ? hitSign : 0f;
                                    float ny = hitAxis == 1 ? hitSign : 0f;
                                    float nz = hitAxis == 2 ? hitSign : 0f;
                                    bool inShadow = TraceShadow(grid, WX, WY, WZ, hx + nx * 0.05f, hy + ny * 0.05f, hz + nz * 0.05f, sunX, sunY, sunZ);
                                    float sunAmt = inShadow ? 0.56f : 1.08f;
                                    // Fast neighbor AO on top/side hits
                                    float ao = 1.0f;
                                    int ax = ix + (int)nx, ay = iy + (int)ny, az = iz + (int)nz;
                                    if (ax >= 1 && ax < WX - 1 && ay >= 1 && ay < WY - 1 && az >= 1 && az < WZ - 1)
                                    {
                                        int occ = 0;
                                        if (hitAxis == 1)
                                        {
                                            if (grid[ax + 1, ay, az].Kind == 1) occ++;
                                            if (grid[ax - 1, ay, az].Kind == 1) occ++;
                                            if (grid[ax, ay, az + 1].Kind == 1) occ++;
                                            if (grid[ax, ay, az - 1].Kind == 1) occ++;
                                        }
                                        else
                                        {
                                            if (grid[ax, ay + 1, az].Kind == 1) occ++;
                                            if (grid[ax, ay - 1, az].Kind == 1) occ++;
                                        }
                                        ao = 1.0f - occ * 0.075f;
                                    }
                                    light = faceShade * sunAmt * ao;
                                }

                                float sr = tr * light, sg = tg * light, sb = tb * light;
                                // Distance aerial perspective fog
                                float fogT = Math.Max(0f, Math.Min(1f, (hitT - radius * 0.45f) / (radius * 2.2f))) * fogStrength;
                                sr = sr + (fogR - sr) * fogT;
                                sg = sg + (fogG - sg) * fogT;
                                sb = sb + (fogB - sb) * fogT;

                                if (cell.Kind == 2 || cell.Kind == 3)
                                {
                                    // Translucent water / glass with subtle sky sheen
                                    float a = (cell.Kind == 2) ? 0.58f : 0.42f;
                                    if (cell.Kind == 2) { sr = sr * 0.80f + skyBotR * 0.20f; sg = sg * 0.80f + skyBotG * 0.20f; sb = sb * 0.80f + skyBotB * 0.20f; }
                                    accR += remain * a * sr;
                                    accG += remain * a * sg;
                                    accB += remain * a * sb;
                                    remain *= (1f - a);
                                    transHits++;
                                    if (remain < 0.08f || transHits >= 2) break;
                                }
                                else
                                {
                                    accR += remain * sr;
                                    accG += remain * sg;
                                    accB += remain * sb;
                                    remain = 0f;
                                    break;
                                }
                            }

                            // Step DDA to next voxel
                            if (tMaxX < tMaxY && tMaxX < tMaxZ)
                            {
                                curT = tMaxX; tMaxX += tDeltaX; ix += stepX; hitAxis = 0; hitSign = -stepX;
                            }
                            else if (tMaxY < tMaxZ)
                            {
                                curT = tMaxY; tMaxY += tDeltaY; iy += stepY; hitAxis = 1; hitSign = -stepY;
                            }
                            else
                            {
                                curT = tMaxZ; tMaxZ += tDeltaZ; iz += stepZ; hitAxis = 2; hitSign = -stepZ;
                            }
                            if (tStart + curT > tEnd) break;
                        }
                    }

                    float finR = accR + remain * outR;
                    float finG = accG + remain * outG;
                    float finB = accB + remain * outB;

                    // Gentle cinematic contrast & subtle vignette for crisp IW4x menu preview card
                    float vx = ndcX * 0.5f, vy = ndcY * 0.5f;
                    float vig = 1.0f - (vx * vx + vy * vy) * 0.18f;
                    int idx = (py * size + px) * 4;
                    pixels[idx + 0] = (byte)Math.Max(0, Math.Min(255, (int)(finR * vig)));
                    pixels[idx + 1] = (byte)Math.Max(0, Math.Min(255, (int)(finG * vig)));
                    pixels[idx + 2] = (byte)Math.Max(0, Math.Min(255, (int)(finB * vig)));
                    pixels[idx + 3] = 255;
                }
            });

            return pixels;
        }

        private static bool IntersectBox(float ox, float oy, float oz, float dx, float dy, float dz,
            float mnX, float mnY, float mnZ, float mxX, float mxY, float mxZ, out float t0, out float t1)
        {
            t0 = -1e9f; t1 = 1e9f;
            float[] o = { ox, oy, oz }, d = { dx, dy, dz }, mn = { mnX, mnY, mnZ }, mx = { mxX, mxY, mxZ };
            for (int i = 0; i < 3; i++)
            {
                if (Math.Abs(d[i]) < 1e-7f)
                {
                    if (o[i] < mn[i] || o[i] > mx[i]) return false;
                }
                else
                {
                    float inv = 1f / d[i];
                    float a = (mn[i] - o[i]) * inv, b = (mx[i] - o[i]) * inv;
                    if (a > b) { float tmp = a; a = b; b = tmp; }
                    if (a > t0) t0 = a;
                    if (b < t1) t1 = b;
                    if (t0 > t1) return false;
                }
            }
            return t1 > 0f;
        }

        private static bool TraceShadow(Cell[,,] grid, int WX, int WY, int WZ, float ox, float oy, float oz, float dx, float dy, float dz)
        {
            int ix = (int)Math.Floor(ox), iy = (int)Math.Floor(oy), iz = (int)Math.Floor(oz);
            int stepX = dx >= 0 ? 1 : -1, stepY = dy >= 0 ? 1 : -1, stepZ = dz >= 0 ? 1 : -1;
            float tDeltaX = Math.Abs(dx) > 1e-6f ? Math.Abs(1f / dx) : 1e9f;
            float tDeltaY = Math.Abs(dy) > 1e-6f ? Math.Abs(1f / dy) : 1e9f;
            float tDeltaZ = Math.Abs(dz) > 1e-6f ? Math.Abs(1f / dz) : 1e9f;
            float tMaxX = Math.Abs(dx) > 1e-6f ? ((stepX > 0 ? (ix + 1 - ox) : (ox - ix)) * tDeltaX) : 1e9f;
            float tMaxY = Math.Abs(dy) > 1e-6f ? ((stepY > 0 ? (iy + 1 - oy) : (oy - iy)) * tDeltaY) : 1e9f;
            float tMaxZ = Math.Abs(dz) > 1e-6f ? ((stepZ > 0 ? (iz + 1 - oz) : (oz - iz)) * tDeltaZ) : 1e9f;

            for (int s = 0; s < 56; s++)
            {
                if (tMaxX < tMaxY && tMaxX < tMaxZ) { tMaxX += tDeltaX; ix += stepX; }
                else if (tMaxY < tMaxZ) { tMaxY += tDeltaY; iy += stepY; }
                else { tMaxZ += tDeltaZ; iz += stepZ; }
                if (ix < 0 || ix >= WX || iy < 0 || iy >= WY || iz < 0 || iz >= WZ) return false;
                if (grid[ix, iy, iz].Kind == 1) return true;
            }
            return false;
        }

        private static bool TraceDistance(Cell[,,] grid, int WX, int WY, int WZ, float ox, float oy, float oz, float dx, float dy, float dz, float maxD, out float hitD)
        {
            hitD = maxD;
            if (!IntersectBox(ox, oy, oz, dx, dy, dz, 0, 0, 0, WX, WY, WZ, out float t0, out float t1)) return false;
            float ts = Math.Max(0.01f, t0);
            float x = ox + dx * ts, y = oy + dy * ts, z = oz + dz * ts;
            int ix = Math.Max(0, Math.Min(WX - 1, (int)Math.Floor(x)));
            int iy = Math.Max(0, Math.Min(WY - 1, (int)Math.Floor(y)));
            int iz = Math.Max(0, Math.Min(WZ - 1, (int)Math.Floor(z)));
            int stepX = dx >= 0 ? 1 : -1, stepY = dy >= 0 ? 1 : -1, stepZ = dz >= 0 ? 1 : -1;
            float tDeltaX = Math.Abs(dx) > 1e-6f ? Math.Abs(1f / dx) : 1e9f;
            float tDeltaY = Math.Abs(dy) > 1e-6f ? Math.Abs(1f / dy) : 1e9f;
            float tDeltaZ = Math.Abs(dz) > 1e-6f ? Math.Abs(1f / dz) : 1e9f;
            float tMaxX = Math.Abs(dx) > 1e-6f ? ((stepX > 0 ? (ix + 1 - x) : (x - ix)) * tDeltaX) : 1e9f;
            float tMaxY = Math.Abs(dy) > 1e-6f ? ((stepY > 0 ? (iy + 1 - y) : (y - iy)) * tDeltaY) : 1e9f;
            float tMaxZ = Math.Abs(dz) > 1e-6f ? ((stepZ > 0 ? (iz + 1 - z) : (z - iz)) * tDeltaZ) : 1e9f;
            float curT = 0f;
            for (int s = 0; s < 200; s++)
            {
                if (ix < 0 || ix >= WX || iy < 0 || iy >= WY || iz < 0 || iz >= WZ) return false;
                if (grid[ix, iy, iz].Kind == 1) { hitD = ts + curT; return true; }
                if (tMaxX < tMaxY && tMaxX < tMaxZ) { curT = tMaxX; tMaxX += tDeltaX; ix += stepX; }
                else if (tMaxY < tMaxZ) { curT = tMaxY; tMaxY += tDeltaY; iy += stepY; }
                else { curT = tMaxZ; tMaxZ += tDeltaZ; iz += stepZ; }
                if (ts + curT >= maxD) return false;
            }
            return false;
        }
    }
}
