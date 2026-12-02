using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Mc2Iw4x.Geometry;
using Mc2Iw4x.Models;
using Mc2Iw4x.Textures;

namespace Mc2Iw4x.Iw4x
{
    public sealed class CmdParticleDef
    {
        public string FxKey;
        public string FxPath;
        public Vec3 Pos;
        public string ParticleType;
        public float Dx, Dy, Dz;
        public float Speed;
        public int Count;
        public int RawCount = 1;
        public bool IsOneShot;
        public int TriggerHeadKey = -1;
        public byte R1 = 255, G1 = 255, B1 = 255;
        public byte R2 = 255, G2 = 255, B2 = 255;
        public bool HasCustomColor;
        public bool HasEndColor;
        public float Scale = 1.0f;
        public string BlockName;
    }

    public static class MinecraftParticleFxBuilder
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private sealed class AtlasSpec
        {
            public string Key;
            public int Cols, Rows;
            public int CellSize;
            public string[] FrameKeys;
            public bool Built;
        }

        private sealed class ParticleProfile
        {
            public string AtlasKey;
            public int ColBits, RowBits, EntryCount;
            public int AtlasBehavior; // 0=fixed/play, 1=random start
            public int AtlasFps;
            public int LifeBase, LifeAmp;
            public float SizeStart, SizeEnd, SizeAmp;
            public float VxBase, VxAmp, VyBase, VyAmp, VzBase, VzAmp;
            public float VelEndScale;
            public float GravityBase, GravityAmp;
            public byte R1, G1, B1, A1;
            public byte R2, G2, B2, A2;
            public int ColorJitter;
            public int LightingFrac;
            public float RateMul;
            public int MinIntervalMs, MaxIntervalMs;
        }

        public static bool IsSupportedParticle(string rawId)
        {
            string p = CleanParticleId(rawId);
            if (string.IsNullOrEmpty(p)) return false;
            if (p == "light") return false;
            return true;
        }

        private static string CleanParticleId(string rawId)
        {
            if (string.IsNullOrWhiteSpace(rawId)) return "";
            int brace = rawId.IndexOf('{');
            string p = (brace >= 0 ? rawId.Substring(0, brace) : rawId).Trim().ToLowerInvariant();
            if (p.StartsWith("minecraft:")) p = p.Substring(10);
            return p;
        }

        private static float ParseRelCoord(string tok, float baseVal)
        {
            tok = tok.Trim();
            if (tok == "~") return baseVal;
            if (tok.StartsWith("~") && float.TryParse(tok.Substring(1), NumberStyles.Float, Inv, out float off))
                return baseVal + off;
            if (float.TryParse(tok, NumberStyles.Float, Inv, out float abs))
                return abs;
            return baseVal;
        }

        private static bool IsCoordToken(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s == "~") return true;
            if (s.StartsWith("~")) return float.TryParse(s.Substring(1), NumberStyles.Float, Inv, out _);
            return float.TryParse(s, NumberStyles.Float, Inv, out _);
        }

        private static byte FloatToByte(float v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round(v * 255f)));

        private static List<string> TokenizeCommandTail(string tail)
        {
            var tokens = new List<string>();
            int i = 0;
            while (i < tail.Length)
            {
                while (i < tail.Length && char.IsWhiteSpace(tail[i])) i++;
                if (i >= tail.Length) break;
                int start = i;
                int depth = 0;
                while (i < tail.Length)
                {
                    char ch = tail[i];
                    if (ch == '{' || ch == '[') depth++;
                    else if (ch == '}' || ch == ']') depth = Math.Max(0, depth - 1);
                    else if (char.IsWhiteSpace(ch) && depth == 0) break;
                    i++;
                }
                tokens.Add(tail.Substring(start, i - start));
            }
            return tokens;
        }

        public static bool TryParseParticleCommand(
            string cmd, float ax, float ay, float az,
            MinecraftWorldVolume vol, WorldMesher mesher,
            out CmdParticleDef def)
        {
            def = null;
            var mHead = Regex.Match(cmd, @"\bparticle\s+(.+)$", RegexOptions.IgnoreCase);
            if (!mHead.Success) return false;

            var toks = TokenizeCommandTail(mHead.Groups[1].Value.Trim());
            if (toks.Count < 4) return false;

            string rawId = toks[0];
            string pType = CleanParticleId(rawId);
            if (!IsSupportedParticle(pType)) return false;

            var res = new CmdParticleDef { ParticleType = pType, Scale = 1.0f };
            int idx = 1;

            // Parse modern 1.20.5+ NBT options inside rawId {...}
            int brace = rawId.IndexOf('{');
            if (brace >= 0)
            {
                string opts = rawId.Substring(brace);
                var mCol = Regex.Match(opts, @"color\s*:\s*\[\s*([0-9.eE+-]+)f?\s*,\s*([0-9.eE+-]+)f?\s*,\s*([0-9.eE+-]+)f?\s*\]", RegexOptions.IgnoreCase);
                if (mCol.Success)
                {
                    res.R1 = FloatToByte(float.Parse(mCol.Groups[1].Value, Inv));
                    res.G1 = FloatToByte(float.Parse(mCol.Groups[2].Value, Inv));
                    res.B1 = FloatToByte(float.Parse(mCol.Groups[3].Value, Inv));
                    res.R2 = res.R1; res.G2 = res.G1; res.B2 = res.B1;
                    res.HasCustomColor = true;
                }
                var mFrom = Regex.Match(opts, @"from_color\s*:\s*\[\s*([0-9.eE+-]+)f?\s*,\s*([0-9.eE+-]+)f?\s*,\s*([0-9.eE+-]+)f?\s*\]", RegexOptions.IgnoreCase);
                var mTo = Regex.Match(opts, @"to_color\s*:\s*\[\s*([0-9.eE+-]+)f?\s*,\s*([0-9.eE+-]+)f?\s*,\s*([0-9.eE+-]+)f?\s*\]", RegexOptions.IgnoreCase);
                if (mFrom.Success)
                {
                    res.R1 = FloatToByte(float.Parse(mFrom.Groups[1].Value, Inv));
                    res.G1 = FloatToByte(float.Parse(mFrom.Groups[2].Value, Inv));
                    res.B1 = FloatToByte(float.Parse(mFrom.Groups[3].Value, Inv));
                    res.HasCustomColor = true;
                }
                if (mTo.Success)
                {
                    res.R2 = FloatToByte(float.Parse(mTo.Groups[1].Value, Inv));
                    res.G2 = FloatToByte(float.Parse(mTo.Groups[2].Value, Inv));
                    res.B2 = FloatToByte(float.Parse(mTo.Groups[3].Value, Inv));
                    res.HasEndColor = true;
                }
                var mSc = Regex.Match(opts, @"scale\s*:\s*([0-9.eE+-]+)", RegexOptions.IgnoreCase);
                if (mSc.Success && float.TryParse(mSc.Groups[1].Value, NumberStyles.Float, Inv, out float sc))
                    res.Scale = Math.Max(0.35f, Math.Min(2.5f, sc));
                var mBlk = Regex.Match(opts, @"Name\s*:\s*""?(?:minecraft:)?([a-z0-9_]+)""?", RegexOptions.IgnoreCase);
                if (mBlk.Success)
                    res.BlockName = mBlk.Groups[1].Value.ToLowerInvariant();
            }
            else
            {
                // Legacy 1.13-1.20.4 inline params before <x y z>
                if (pType == "dust" && toks.Count >= 8 &&
                    !toks[1].StartsWith("~") && !toks[2].StartsWith("~") && !toks[3].StartsWith("~") && !toks[4].StartsWith("~") &&
                    float.TryParse(toks[1], NumberStyles.Float, Inv, out float dr) &&
                    float.TryParse(toks[2], NumberStyles.Float, Inv, out float dg) &&
                    float.TryParse(toks[3], NumberStyles.Float, Inv, out float db) &&
                    float.TryParse(toks[4], NumberStyles.Float, Inv, out float ds))
                {
                    res.R1 = FloatToByte(dr); res.G1 = FloatToByte(dg); res.B1 = FloatToByte(db);
                    res.R2 = res.R1; res.G2 = res.G1; res.B2 = res.B1;
                    res.HasCustomColor = true;
                    res.Scale = Math.Max(0.35f, Math.Min(2.5f, ds));
                    idx = 5;
                }
                else if (pType == "dust_color_transition" && toks.Count >= 11 &&
                    float.TryParse(toks[1], NumberStyles.Float, Inv, out float r1) &&
                    float.TryParse(toks[2], NumberStyles.Float, Inv, out float g1) &&
                    float.TryParse(toks[3], NumberStyles.Float, Inv, out float b1) &&
                    float.TryParse(toks[4], NumberStyles.Float, Inv, out float sc1) &&
                    float.TryParse(toks[5], NumberStyles.Float, Inv, out float r2) &&
                    float.TryParse(toks[6], NumberStyles.Float, Inv, out float g2) &&
                    float.TryParse(toks[7], NumberStyles.Float, Inv, out float b2))
                {
                    res.R1 = FloatToByte(r1); res.G1 = FloatToByte(g1); res.B1 = FloatToByte(b1);
                    res.R2 = FloatToByte(r2); res.G2 = FloatToByte(g2); res.B2 = FloatToByte(b2);
                    res.HasCustomColor = true; res.HasEndColor = true;
                    res.Scale = Math.Max(0.35f, Math.Min(2.5f, sc1));
                    idx = 8;
                }
                else if ((pType == "block" || pType == "block_marker" || pType == "falling_dust" || pType == "dust_pillar") && toks.Count >= 5 && !IsCoordToken(toks[1]))
                {
                    string bn = toks[1].Trim().ToLowerInvariant();
                    if (bn.StartsWith("minecraft:")) bn = bn.Substring(10);
                    int br2 = bn.IndexOf('[');
                    if (br2 >= 0) bn = bn.Substring(0, br2);
                    res.BlockName = bn;
                    idx = 2;
                }
            }

            if (idx + 2 >= toks.Count) return false;
            if (!IsCoordToken(toks[idx]) || !IsCoordToken(toks[idx + 1]) || !IsCoordToken(toks[idx + 2])) return false;

            float px = ParseRelCoord(toks[idx], ax);
            float py = ParseRelCoord(toks[idx + 1], ay);
            float pz = ParseRelCoord(toks[idx + 2], az);

            // Ignore absolute coords from outside this map volume
            if (px < -8 || px > vol.WX + 8 || py < -8 || py > vol.WY + 18 || pz < -8 || pz > vol.WZ + 8) return false;

            res.Pos = new Vec3(mesher.MxToWx(px + 0.5f), mesher.MzToWy(pz + 0.5f), mesher.MyToWz(py + 0.5f));

            if (idx + 5 < toks.Count &&
                float.TryParse(toks[idx + 3], NumberStyles.Float, Inv, out float dx) &&
                float.TryParse(toks[idx + 4], NumberStyles.Float, Inv, out float dy) &&
                float.TryParse(toks[idx + 5], NumberStyles.Float, Inv, out float dz))
            {
                res.Dx = Math.Max(0f, Math.Min(24f, Math.Abs(dx)));
                res.Dy = Math.Max(0f, Math.Min(16f, Math.Abs(dy)));
                res.Dz = Math.Max(0f, Math.Min(24f, Math.Abs(dz)));
            }
            if (idx + 6 < toks.Count && float.TryParse(toks[idx + 6], NumberStyles.Float, Inv, out float spd))
                res.Speed = Math.Max(0f, Math.Min(4f, Math.Abs(spd)));
            if (idx + 7 < toks.Count && int.TryParse(toks[idx + 7], NumberStyles.Integer, Inv, out int cnt))
            {
                res.RawCount = Math.Max(0, cnt);
                res.Count = Math.Max(1, Math.Min(150, cnt));
            }
            else
            {
                res.RawCount = 1;
                res.Count = 1;
            }

            def = res;
            return true;
        }

        private static ParticleProfile BuildProfile(CmdParticleDef cp, MinecraftTextureLoader texLoader)
        {
            string p = cp.ParticleType;

            if (p == "poof" || p == "explosion")
            {
                return new ParticleProfile
                {
                    AtlasKey = "generic", ColBits = 2, RowBits = 1, EntryCount = 8,
                    AtlasBehavior = 0, AtlasFps = 9,
                    LifeBase = 750, LifeAmp = 300,
                    SizeStart = 5.0f, SizeEnd = 6.8f, SizeAmp = 1.4f,
                    VxBase = -0.008f, VxAmp = 0.016f, VyBase = -0.008f, VyAmp = 0.016f, VzBase = 0.024f, VzAmp = 0.024f,
                    VelEndScale = 0.40f, GravityBase = -0.014f, GravityAmp = 0.006f,
                    R1 = 236, G1 = 240, B1 = 246, A1 = 235,
                    R2 = 225, G2 = 230, B2 = 238, A2 = 20,
                    ColorJitter = 14, LightingFrac = 110,
                    RateMul = 6.0f, MinIntervalMs = 45, MaxIntervalMs = 150
                };
            }
            if (p == "cloud" || p.Contains("smoke"))
            {
                bool dark = p.Contains("smoke") && !p.Contains("white");
                byte br = dark ? (byte)96 : (byte)238;
                byte bg = dark ? (byte)96 : (byte)242;
                byte bb = dark ? (byte)100 : (byte)248;
                return new ParticleProfile
                {
                    AtlasKey = "generic", ColBits = 2, RowBits = 1, EntryCount = 8,
                    AtlasBehavior = 0, AtlasFps = 6,
                    LifeBase = 1100, LifeAmp = 500,
                    SizeStart = 6.8f, SizeEnd = 8.6f, SizeAmp = 1.8f,
                    VxBase = -0.010f, VxAmp = 0.020f, VyBase = -0.010f, VyAmp = 0.020f, VzBase = 0.012f, VzAmp = 0.018f,
                    VelEndScale = 0.40f, GravityBase = -0.008f, GravityAmp = 0.004f,
                    R1 = br, G1 = bg, B1 = bb, A1 = 205,
                    R2 = br, G2 = bg, B2 = bb, A2 = 0,
                    ColorJitter = 16, LightingFrac = 120,
                    RateMul = 5.0f, MinIntervalMs = 60, MaxIntervalMs = 180
                };
            }
            if (p == "dust" || p == "dust_color_transition")
            {
                byte r1 = cp.HasCustomColor ? cp.R1 : (byte)245;
                byte g1 = cp.HasCustomColor ? cp.G1 : (byte)32;
                byte b1 = cp.HasCustomColor ? cp.B1 : (byte)32;
                byte r2 = cp.HasEndColor ? cp.R2 : r1;
                byte g2 = cp.HasEndColor ? cp.G2 : g1;
                byte b2 = cp.HasEndColor ? cp.B2 : b1;
                float sc = Math.Max(0.45f, Math.Min(2.2f, cp.Scale));
                return new ParticleProfile
                {
                    AtlasKey = "generic", ColBits = 2, RowBits = 1, EntryCount = 8,
                    AtlasBehavior = 0, AtlasFps = 9,
                    LifeBase = 750, LifeAmp = 350,
                    SizeStart = 4.6f * sc, SizeEnd = 3.2f * sc, SizeAmp = 1.1f * sc,
                    VxBase = -0.009f, VxAmp = 0.018f, VyBase = -0.009f, VyAmp = 0.018f, VzBase = 0.004f, VzAmp = 0.016f,
                    VelEndScale = 0.35f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = r1, G1 = g1, B1 = b1, A1 = 240,
                    R2 = r2, G2 = g2, B2 = b2, A2 = 25,
                    ColorJitter = 22, LightingFrac = 0,
                    RateMul = 6.5f, MinIntervalMs = 40, MaxIntervalMs = 140
                };
            }
            if (p == "heart")
            {
                return new ParticleProfile
                {
                    AtlasKey = "heart", ColBits = 0, RowBits = 0, EntryCount = 1,
                    AtlasBehavior = 0, AtlasFps = 0,
                    LifeBase = 900, LifeAmp = 250,
                    SizeStart = 4.6f, SizeEnd = 4.2f, SizeAmp = 0.6f,
                    VxBase = -0.006f, VxAmp = 0.012f, VyBase = -0.006f, VyAmp = 0.012f, VzBase = 0.024f, VzAmp = 0.016f,
                    VelEndScale = 0.70f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 255, G1 = 255, B1 = 255, A1 = 250,
                    R2 = 255, G2 = 230, B2 = 235, A2 = 20,
                    ColorJitter = 8, LightingFrac = 0,
                    RateMul = 1.0f, MinIntervalMs = 50, MaxIntervalMs = 200
                };
            }
            if (p == "firework" || p == "fireworks_spark")
            {
                return new ParticleProfile
                {
                    AtlasKey = "spark", ColBits = 2, RowBits = 1, EntryCount = 8,
                    AtlasBehavior = 0, AtlasFps = 9,
                    LifeBase = 950, LifeAmp = 400,
                    SizeStart = 4.2f, SizeEnd = 1.6f, SizeAmp = 1.0f,
                    VxBase = -0.032f, VxAmp = 0.064f, VyBase = -0.032f, VyAmp = 0.064f, VzBase = -0.015f, VzAmp = 0.068f,
                    VelEndScale = 0.45f, GravityBase = 0.085f, GravityAmp = 0.025f,
                    R1 = 255, G1 = 255, B1 = 255, A1 = 255,
                    R2 = 240, G2 = 245, B2 = 255, A2 = 0,
                    ColorJitter = 16, LightingFrac = 0,
                    RateMul = 1.0f, MinIntervalMs = 25, MaxIntervalMs = 150
                };
            }
            if (p == "note" || p == "angry_villager" || p == "happy_villager")
            {
                string ak = (p == "note") ? "note" : (p == "angry_villager" ? "angry" : "glint");
                return new ParticleProfile
                {
                    AtlasKey = ak, ColBits = 0, RowBits = 0, EntryCount = 1,
                    AtlasBehavior = 0, AtlasFps = 0,
                    LifeBase = 900, LifeAmp = 300,
                    SizeStart = 4.2f, SizeEnd = 3.2f, SizeAmp = 0.6f,
                    VxBase = -0.006f, VxAmp = 0.012f, VyBase = -0.006f, VyAmp = 0.012f, VzBase = 0.020f, VzAmp = 0.014f,
                    VelEndScale = 0.65f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 255, G1 = 255, B1 = 255, A1 = 250,
                    R2 = 255, G2 = 255, B2 = 255, A2 = 10,
                    ColorJitter = (p == "note") ? 90 : 10, LightingFrac = 0,
                    RateMul = 1.0f, MinIntervalMs = 50, MaxIntervalMs = 200
                };
            }
            if (p == "barrier" || ((p == "block_marker" || p == "block") && cp.BlockName == "barrier"))
            {
                // Stationary single-spot Minecraft barrier border marker (item/barrier.png, exact 1-block sprite, zero random drift)
                return new ParticleProfile
                {
                    AtlasKey = "barrier", ColBits = 0, RowBits = 0, EntryCount = 1,
                    AtlasBehavior = 0, AtlasFps = 0,
                    LifeBase = 1000, LifeAmp = 0,
                    SizeStart = 18.0f, SizeEnd = 18.0f, SizeAmp = 0.0f,
                    VxBase = 0f, VxAmp = 0f, VyBase = 0f, VyAmp = 0f, VzBase = 0f, VzAmp = 0f,
                    VelEndScale = 1.0f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 255, G1 = 255, B1 = 255, A1 = 255,
                    R2 = 255, G2 = 255, B2 = 255, A2 = 255,
                    ColorJitter = 0, LightingFrac = 0,
                    RateMul = 1.0f, MinIntervalMs = 1000, MaxIntervalMs = 1000
                };
            }
            if (p == "block_marker" && !string.IsNullOrEmpty(cp.BlockName) && texLoader != null && texLoader.ContainsKey(cp.BlockName))
            {
                return new ParticleProfile
                {
                    AtlasKey = "blk_" + cp.BlockName, ColBits = 0, RowBits = 0, EntryCount = 1,
                    AtlasBehavior = 0, AtlasFps = 0,
                    LifeBase = 1100, LifeAmp = 200,
                    SizeStart = 12.0f, SizeEnd = 12.0f, SizeAmp = 1.0f,
                    VxBase = 0f, VxAmp = 0f, VyBase = 0f, VyAmp = 0f, VzBase = 0f, VzAmp = 0f,
                    VelEndScale = 1.0f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 255, G1 = 255, B1 = 255, A1 = 225,
                    R2 = 255, G2 = 255, B2 = 255, A2 = 20,
                    ColorJitter = 8, LightingFrac = 60,
                    RateMul = 1.0f, MinIntervalMs = 120, MaxIntervalMs = 260
                };
            }
            if (p == "dust_pillar" || p == "falling_dust" || p == "block" || p == "block_marker")
            {
                byte br = 225, bg = 224, bb = 218;
                SampleBlockAvgColor(texLoader, cp.BlockName, ref br, ref bg, ref bb);
                bool pillar = p == "dust_pillar";
                return new ParticleProfile
                {
                    AtlasKey = "crumb", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = pillar ? 520 : 850, LifeAmp = 240,
                    SizeStart = pillar ? 2.1f : 2.6f, SizeEnd = 1.4f, SizeAmp = 0.6f,
                    VxBase = -0.012f, VxAmp = 0.024f, VyBase = -0.012f, VyAmp = 0.024f,
                    VzBase = pillar ? 0.036f : -0.012f, VzAmp = pillar ? 0.030f : 0.010f,
                    VelEndScale = 0.50f, GravityBase = pillar ? 0.42f : 0.14f, GravityAmp = 0.05f,
                    R1 = br, G1 = bg, B1 = bb, A1 = 235,
                    R2 = br, G2 = bg, B2 = bb, A2 = 20,
                    ColorJitter = 18, LightingFrac = 120,
                    RateMul = 5.5f, MinIntervalMs = 65, MaxIntervalMs = 160
                };
            }
            if (p.Contains("dripping_water") || p.Contains("falling_water") || p.Contains("dripstone_water"))
            {
                return new ParticleProfile
                {
                    AtlasKey = "drip", ColBits = 0, RowBits = 0, EntryCount = 1,
                    AtlasBehavior = 0, AtlasFps = 0,
                    LifeBase = 950, LifeAmp = 350,
                    SizeStart = 2.5f, SizeEnd = 2.3f, SizeAmp = 0.3f,
                    VxBase = -0.002f, VxAmp = 0.004f, VyBase = -0.002f, VyAmp = 0.004f, VzBase = -0.010f, VzAmp = 0.004f,
                    VelEndScale = 1.0f, GravityBase = 0.55f, GravityAmp = 0.05f,
                    R1 = 56, G1 = 126, B1 = 255, A1 = 242,
                    R2 = 68, G2 = 148, B2 = 255, A2 = 160,
                    ColorJitter = 10, LightingFrac = 90,
                    RateMul = 2.5f, MinIntervalMs = 220, MaxIntervalMs = 420
                };
            }
            if (p == "snowflake")
            {
                return new ParticleProfile
                {
                    AtlasKey = "snowflake", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 1500, LifeAmp = 700,
                    SizeStart = 3.0f, SizeEnd = 2.4f, SizeAmp = 0.8f,
                    VxBase = -0.018f, VxAmp = 0.036f, VyBase = -0.018f, VyAmp = 0.036f, VzBase = -0.032f, VzAmp = 0.016f,
                    VelEndScale = 0.80f, GravityBase = 0.008f, GravityAmp = 0.004f,
                    R1 = 242, G1 = 248, B1 = 255, A1 = 238,
                    R2 = 230, G2 = 240, B2 = 255, A2 = 0,
                    ColorJitter = 12, LightingFrac = 80,
                    RateMul = 7.0f, MinIntervalMs = 60, MaxIntervalMs = 190
                };
            }
            if (p == "white_ash")
            {
                return new ParticleProfile
                {
                    AtlasKey = "mote", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 2100, LifeAmp = 900,
                    SizeStart = 2.1f, SizeEnd = 1.4f, SizeAmp = 0.5f,
                    VxBase = -0.022f, VxAmp = 0.018f, VyBase = -0.012f, VyAmp = 0.024f, VzBase = -0.022f, VzAmp = 0.012f,
                    VelEndScale = 0.85f, GravityBase = 0.004f, GravityAmp = 0.002f,
                    R1 = 205, G1 = 206, B1 = 214, A1 = 225,
                    R2 = 188, G2 = 190, B2 = 200, A2 = 0,
                    ColorJitter = 18, LightingFrac = 90,
                    RateMul = 4.0f, MinIntervalMs = 40, MaxIntervalMs = 170
                };
            }
            if (p == "ash")
            {
                return new ParticleProfile
                {
                    AtlasKey = "mote", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 2100, LifeAmp = 900,
                    SizeStart = 2.2f, SizeEnd = 1.5f, SizeAmp = 0.6f,
                    VxBase = -0.014f, VxAmp = 0.028f, VyBase = -0.014f, VyAmp = 0.028f, VzBase = -0.020f, VzAmp = 0.012f,
                    VelEndScale = 0.85f, GravityBase = 0.004f, GravityAmp = 0.002f,
                    R1 = 92, G1 = 86, B1 = 84, A1 = 220,
                    R2 = 72, G2 = 68, B2 = 66, A2 = 0,
                    ColorJitter = 20, LightingFrac = 110,
                    RateMul = 3.8f, MinIntervalMs = 42, MaxIntervalMs = 170
                };
            }
            if (p.Contains("spore_blossom"))
            {
                bool falling = p.Contains("falling");
                // Authentic Minecraft SporeBlossomAirProvider: tiny soft olive/moss-green pollen specks (0.32, 0.50, 0.22)
                return new ParticleProfile
                {
                    AtlasKey = "spore", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 2400, LifeAmp = 1000,
                    SizeStart = 1.55f, SizeEnd = 1.25f, SizeAmp = 0.35f,
                    VxBase = -0.010f, VxAmp = 0.020f, VyBase = -0.010f, VyAmp = 0.020f,
                    VzBase = falling ? -0.026f : -0.005f, VzAmp = falling ? 0.010f : 0.010f,
                    VelEndScale = 0.85f, GravityBase = falling ? 0.008f : 0f, GravityAmp = 0.002f,
                    R1 = 84, G1 = 132, B1 = 58, A1 = 215,
                    R2 = 72, G2 = 116, B2 = 48, A2 = 0,
                    ColorJitter = 14, LightingFrac = 130,
                    RateMul = 5.0f, MinIntervalMs = 55, MaxIntervalMs = 190
                };
            }
            if (p == "crimson_spore" || p == "warped_spore" || p == "mycelium")
            {
                byte cr = p == "crimson_spore" ? (byte)218 : (p == "warped_spore" ? (byte)48 : (byte)150);
                byte cg = p == "crimson_spore" ? (byte)56 : (p == "warped_spore" ? (byte)182 : (byte)138);
                byte cb = p == "crimson_spore" ? (byte)64 : (p == "warped_spore" ? (byte)230 : (byte)162);
                return new ParticleProfile
                {
                    AtlasKey = "mote", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 2200, LifeAmp = 900,
                    SizeStart = 2.1f, SizeEnd = 1.6f, SizeAmp = 0.5f,
                    VxBase = -0.014f, VxAmp = 0.028f, VyBase = -0.014f, VyAmp = 0.028f, VzBase = -0.008f, VzAmp = 0.016f,
                    VelEndScale = 0.80f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = cr, G1 = cg, B1 = cb, A1 = 225,
                    R2 = cr, G2 = cg, B2 = cb, A2 = 0,
                    ColorJitter = 24, LightingFrac = 40,
                    RateMul = 3.5f, MinIntervalMs = 45, MaxIntervalMs = 180
                };
            }
            if (p.Contains("cherry_leaves") || p.Contains("leaves"))
            {
                bool cherry = p.Contains("cherry");
                return new ParticleProfile
                {
                    AtlasKey = "cherry", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 2800, LifeAmp = 1000,
                    SizeStart = 3.6f, SizeEnd = 3.2f, SizeAmp = 0.8f,
                    VxBase = -0.026f, VxAmp = 0.052f, VyBase = -0.026f, VyAmp = 0.052f, VzBase = -0.026f, VzAmp = 0.012f,
                    VelEndScale = 0.90f, GravityBase = 0.005f, GravityAmp = 0.002f,
                    R1 = cherry ? (byte)255 : (byte)155, G1 = cherry ? (byte)255 : (byte)215, B1 = cherry ? (byte)255 : (byte)115, A1 = 245,
                    R2 = cherry ? (byte)255 : (byte)145, G2 = cherry ? (byte)255 : (byte)200, B2 = cherry ? (byte)255 : (byte)105, A2 = 30,
                    ColorJitter = 12, LightingFrac = 95,
                    RateMul = 6.0f, MinIntervalMs = 70, MaxIntervalMs = 210
                };
            }
            if (p == "end_rod" || p.Contains("spark") || p == "crit" || p == "scrape")
            {
                return new ParticleProfile
                {
                    AtlasKey = "glitter", ColBits = 2, RowBits = 1, EntryCount = 8,
                    AtlasBehavior = 0, AtlasFps = 7,
                    LifeBase = 1100, LifeAmp = 400,
                    SizeStart = 3.8f, SizeEnd = 1.6f, SizeAmp = 0.8f,
                    VxBase = -0.014f, VxAmp = 0.028f, VyBase = -0.014f, VyAmp = 0.028f, VzBase = -0.010f, VzAmp = 0.018f,
                    VelEndScale = 0.55f, GravityBase = 0.004f, GravityAmp = 0.002f,
                    R1 = 255, G1 = 254, B1 = 236, A1 = 250,
                    R2 = 255, G2 = 244, B2 = 200, A2 = 0,
                    ColorJitter = 10, LightingFrac = 0,
                    RateMul = 6.0f, MinIntervalMs = 55, MaxIntervalMs = 170
                };
            }
            if (p == "glow")
            {
                return new ParticleProfile
                {
                    AtlasKey = "glow", ColBits = 0, RowBits = 0, EntryCount = 1,
                    AtlasBehavior = 0, AtlasFps = 0,
                    LifeBase = 1000, LifeAmp = 450,
                    SizeStart = 3.2f, SizeEnd = 1.8f, SizeAmp = 0.7f,
                    VxBase = -0.008f, VxAmp = 0.016f, VyBase = -0.008f, VyAmp = 0.016f, VzBase = -0.008f, VzAmp = 0.016f,
                    VelEndScale = 0.65f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 105, G1 = 245, B1 = 218, A1 = 245,
                    R2 = 75, G2 = 225, B2 = 198, A2 = 0,
                    ColorJitter = 18, LightingFrac = 0,
                    RateMul = 6.0f, MinIntervalMs = 65, MaxIntervalMs = 190
                };
            }
            if (p == "sculk_soul" || p == "soul")
            {
                return new ParticleProfile
                {
                    AtlasKey = "sculk", ColBits = 2, RowBits = 1, EntryCount = 8,
                    AtlasBehavior = 0, AtlasFps = 8,
                    LifeBase = 950, LifeAmp = 300,
                    SizeStart = 4.6f, SizeEnd = 5.2f, SizeAmp = 0.8f,
                    VxBase = -0.008f, VxAmp = 0.016f, VyBase = -0.008f, VyAmp = 0.016f, VzBase = 0.022f, VzAmp = 0.016f,
                    VelEndScale = 0.80f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 255, G1 = 255, B1 = 255, A1 = 240,
                    R2 = 210, G2 = 250, B2 = 255, A2 = 0,
                    ColorJitter = 10, LightingFrac = 0,
                    RateMul = 5.5f, MinIntervalMs = 65, MaxIntervalMs = 180
                };
            }
            if (p.Contains("soul_fire_flame") || p.Contains("flame") || p.Contains("lava") || p == "campfire")
            {
                string ak = p.Contains("soul") ? "soul_flame" : (p.Contains("lava") ? "lava" : "flame");
                return new ParticleProfile
                {
                    AtlasKey = ak, ColBits = 0, RowBits = 0, EntryCount = 1,
                    AtlasBehavior = 0, AtlasFps = 0,
                    LifeBase = 750, LifeAmp = 350,
                    SizeStart = 3.6f, SizeEnd = 1.4f, SizeAmp = 0.8f,
                    VxBase = -0.008f, VxAmp = 0.016f, VyBase = -0.008f, VyAmp = 0.016f, VzBase = 0.016f, VzAmp = 0.018f,
                    VelEndScale = 0.65f, GravityBase = p.Contains("lava") ? 0.35f : -0.01f, GravityAmp = 0.005f,
                    R1 = 255, G1 = 255, B1 = 255, A1 = 250,
                    R2 = 255, G2 = 240, B2 = 220, A2 = 0,
                    ColorJitter = 8, LightingFrac = 0,
                    RateMul = 6.0f, MinIntervalMs = 60, MaxIntervalMs = 180
                };
            }
            if (p == "enchant")
            {
                return new ParticleProfile
                {
                    AtlasKey = "enchant", ColBits = 2, RowBits = 2, EntryCount = 16,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 1500, LifeAmp = 700,
                    SizeStart = 3.2f, SizeEnd = 2.8f, SizeAmp = 0.6f,
                    VxBase = -0.018f, VxAmp = 0.036f, VyBase = -0.018f, VyAmp = 0.036f, VzBase = -0.014f, VzAmp = 0.028f,
                    VelEndScale = 0.60f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 235, G1 = 245, B1 = 255, A1 = 240,
                    R2 = 195, G2 = 220, B2 = 255, A2 = 0,
                    ColorJitter = 12, LightingFrac = 0,
                    RateMul = 5.5f, MinIntervalMs = 65, MaxIntervalMs = 180
                };
            }
            if (p.Contains("splash") || p.Contains("bubble") || p == "rain")
            {
                return new ParticleProfile
                {
                    AtlasKey = "splash", ColBits = 1, RowBits = 1, EntryCount = 4,
                    AtlasBehavior = 1, AtlasFps = 0,
                    LifeBase = 500, LifeAmp = 220,
                    SizeStart = 3.2f, SizeEnd = 2.2f, SizeAmp = 0.6f,
                    VxBase = -0.028f, VxAmp = 0.056f, VyBase = -0.028f, VyAmp = 0.056f, VzBase = 0.045f, VzAmp = 0.040f,
                    VelEndScale = 0.85f, GravityBase = 0.42f, GravityAmp = 0.05f,
                    R1 = 105, G1 = 175, B1 = 255, A1 = 225,
                    R2 = 125, G2 = 195, B2 = 255, A2 = 20,
                    ColorJitter = 16, LightingFrac = 95,
                    RateMul = 6.0f, MinIntervalMs = 55, MaxIntervalMs = 160
                };
            }
            if (p == "portal" || p == "witch" || p == "dragon_breath")
            {
                return new ParticleProfile
                {
                    AtlasKey = "generic", ColBits = 2, RowBits = 1, EntryCount = 8,
                    AtlasBehavior = 0, AtlasFps = 8,
                    LifeBase = 950, LifeAmp = 400,
                    SizeStart = 3.8f, SizeEnd = 1.6f, SizeAmp = 0.9f,
                    VxBase = -0.018f, VxAmp = 0.036f, VyBase = -0.018f, VyAmp = 0.036f, VzBase = -0.012f, VzAmp = 0.028f,
                    VelEndScale = 0.50f, GravityBase = 0f, GravityAmp = 0f,
                    R1 = 195, G1 = 78, B1 = 248, A1 = 235,
                    R2 = 135, G2 = 38, B2 = 205, A2 = 0,
                    ColorJitter = 28, LightingFrac = 0,
                    RateMul = 6.0f, MinIntervalMs = 55, MaxIntervalMs = 170
                };
            }

            // Generic fallback Minecraft puff
            return new ParticleProfile
            {
                AtlasKey = "generic", ColBits = 2, RowBits = 1, EntryCount = 8,
                AtlasBehavior = 0, AtlasFps = 8,
                LifeBase = 1000, LifeAmp = 400,
                SizeStart = 3.8f, SizeEnd = 2.4f, SizeAmp = 0.8f,
                VxBase = -0.012f, VxAmp = 0.024f, VyBase = -0.012f, VyAmp = 0.024f, VzBase = 0.008f, VzAmp = 0.016f,
                VelEndScale = 0.50f, GravityBase = 0f, GravityAmp = 0f,
                R1 = 235, G1 = 238, B1 = 245, A1 = 225,
                R2 = 220, G2 = 225, B2 = 235, A2 = 0,
                ColorJitter = 16, LightingFrac = 90,
                RateMul = 5.0f, MinIntervalMs = 65, MaxIntervalMs = 180
            };
        }

        private static void SampleBlockAvgColor(MinecraftTextureLoader texLoader, string blockName, ref byte r, ref byte g, ref byte b)
        {
            if (texLoader == null || string.IsNullOrEmpty(blockName)) return;
            string key = texLoader.ContainsKey(blockName) ? blockName
                : (texLoader.ContainsKey(blockName + "_top") ? blockName + "_top"
                : (texLoader.ContainsKey(blockName + "_side") ? blockName + "_side" : null));
            if (key == null) return;
            byte[] rgba = texLoader.LoadPngRGBA(key, out int w, out int h);
            long sr = 0, sg = 0, sb = 0, cnt = 0;
            for (int i = 0; i < rgba.Length; i += 4)
            {
                if (rgba[i + 3] < 64) continue;
                sr += rgba[i]; sg += rgba[i + 1]; sb += rgba[i + 2]; cnt++;
            }
            if (cnt > 0)
            {
                r = (byte)(sr / cnt); g = (byte)(sg / cnt); b = (byte)(sb / cnt);
            }
        }

        private static Dictionary<string, AtlasSpec> CreateAtlasSpecs()
        {
            return new Dictionary<string, AtlasSpec>(StringComparer.OrdinalIgnoreCase)
            {
                ["generic"] = new AtlasSpec
                {
                    Key = "generic", Cols = 4, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "particle_generic_7", "particle_generic_6", "particle_generic_5", "particle_generic_4", "particle_generic_3", "particle_generic_2", "particle_generic_1", "particle_generic_0" }
                },
                ["mote"] = new AtlasSpec
                {
                    Key = "mote", Cols = 2, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "particle_generic_3", "particle_generic_2", "particle_generic_1", "particle_generic_0" }
                },
                ["drip"] = new AtlasSpec
                {
                    Key = "drip", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_drip_fall" }
                },
                ["snowflake"] = new AtlasSpec
                {
                    Key = "snowflake", Cols = 2, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "__synth_snow_0", "__synth_snow_1", "__synth_snow_2", "__synth_snow_3" }
                },
                ["cherry"] = new AtlasSpec
                {
                    Key = "cherry", Cols = 2, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "particle_cherry_0", "particle_cherry_1", "particle_cherry_2", "particle_cherry_3" }
                },
                ["glitter"] = new AtlasSpec
                {
                    Key = "glitter", Cols = 4, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "particle_glitter_7", "particle_glitter_6", "particle_glitter_5", "particle_glitter_4", "particle_glitter_3", "particle_glitter_2", "particle_glitter_1", "particle_glitter_0" }
                },
                ["glow"] = new AtlasSpec
                {
                    Key = "glow", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_glow" }
                },
                ["sculk"] = new AtlasSpec
                {
                    Key = "sculk", Cols = 4, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "particle_sculk_soul_0", "particle_sculk_soul_1", "particle_sculk_soul_2", "particle_sculk_soul_3", "particle_sculk_soul_4", "particle_sculk_soul_5", "particle_sculk_soul_6", "particle_sculk_soul_7" }
                },
                ["flame"] = new AtlasSpec
                {
                    Key = "flame", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_flame" }
                },
                ["soul_flame"] = new AtlasSpec
                {
                    Key = "soul_flame", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_soul_fire_flame" }
                },
                ["lava"] = new AtlasSpec
                {
                    Key = "lava", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_lava" }
                },
                ["enchant"] = new AtlasSpec
                {
                    Key = "enchant", Cols = 4, Rows = 4, CellSize = 64,
                    FrameKeys = new[] { "particle_sga_a", "particle_sga_b", "particle_sga_c", "particle_sga_d", "particle_sga_e", "particle_sga_f", "particle_sga_g", "particle_sga_h", "particle_sga_i", "particle_sga_j", "particle_sga_k", "particle_sga_l", "particle_sga_m", "particle_sga_n", "particle_sga_o", "particle_sga_p" }
                },
                ["splash"] = new AtlasSpec
                {
                    Key = "splash", Cols = 2, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "particle_splash_0", "particle_splash_1", "particle_splash_2", "particle_splash_3" }
                },
                ["barrier"] = new AtlasSpec
                {
                    Key = "barrier", Cols = 1, Rows = 1, CellSize = 128,
                    FrameKeys = new[] { "item_barrier" }
                },
                ["heart"] = new AtlasSpec
                {
                    Key = "heart", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_heart" }
                },
                ["spark"] = new AtlasSpec
                {
                    Key = "spark", Cols = 4, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "particle_spark_7", "particle_spark_6", "particle_spark_5", "particle_spark_4", "particle_spark_3", "particle_spark_2", "particle_spark_1", "particle_spark_0" }
                },
                ["note"] = new AtlasSpec
                {
                    Key = "note", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_note" }
                },
                ["angry"] = new AtlasSpec
                {
                    Key = "angry", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_angry" }
                },
                ["glint"] = new AtlasSpec
                {
                    Key = "glint", Cols = 1, Rows = 1, CellSize = 64,
                    FrameKeys = new[] { "particle_glint" }
                },
                ["spore"] = new AtlasSpec
                {
                    Key = "spore", Cols = 2, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "__synth_spore_0", "__synth_spore_1", "__synth_spore_2", "__synth_spore_3" }
                },
                ["crumb"] = new AtlasSpec
                {
                    Key = "crumb", Cols = 2, Rows = 2, CellSize = 64,
                    FrameKeys = new[] { "__synth_crumb_0", "__synth_crumb_1", "__synth_crumb_2", "__synth_crumb_3" }
                }
            };
        }

        private static byte[] LoadParticleCell(MinecraftTextureLoader texLoader, string frameKey, int cellSize)
        {
            if (frameKey.StartsWith("__synth_spore_"))
            {
                // Crisp Minecraft 8x8 tiny floating pollen/spore dots (2x2 / 3x3 pixel specks)
                string[][] patterns =
                {
                    new[] { "........", "........", "...++...", "..+##+..", "..+##+..", "...++...", "........", "........" },
                    new[] { "........", "........", "........", "...##...", "...##...", "........", "........", "........" },
                    new[] { "........", "........", "..+##...", "..###...", "...#+...", "........", "........", "........" },
                    new[] { "........", "........", "....+...", "...##...", "...##...", "...+....", "........", "........" }
                };
                int pi = int.Parse(frameKey.Substring(frameKey.Length - 1)) % patterns.Length;
                byte[] p8 = new byte[8 * 8 * 4];
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        char ch = patterns[pi][y][x];
                        if (ch == '.') continue;
                        int idx = (y * 8 + x) * 4;
                        byte a = (ch == '#') ? (byte)255 : (byte)155;
                        p8[idx] = 255; p8[idx + 1] = 255; p8[idx + 2] = 255; p8[idx + 3] = a;
                    }
                return MinecraftTextureLoader.NearestUpscale(p8, 8, 8, cellSize, cellSize);
            }
            if (frameKey.StartsWith("__synth_crumb_"))
            {
                // Crisp Minecraft 8x8 block crumb chips (for dust_pillar / falling_dust / block particles)
                string[][] patterns =
                {
                    new[] { "........", "........", "..####..", "..####..", "..####..", "..####..", "........", "........" },
                    new[] { "........", "........", "..###...", "..####..", "...###..", "........", "........", "........" },
                    new[] { "........", "........", "...###..", "..###...", "..###...", "........", "........", "........" },
                    new[] { "........", "........", "........", "..###...", "..###...", "..###...", "........", "........" }
                };
                int pi = int.Parse(frameKey.Substring(frameKey.Length - 1)) % patterns.Length;
                byte[] p8 = new byte[8 * 8 * 4];
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        char ch = patterns[pi][y][x];
                        if (ch == '.') continue;
                        int idx = (y * 8 + x) * 4;
                        byte shade = (byte)(215 + ((x * 17 + y * 29 + pi * 13) % 40));
                        p8[idx] = shade; p8[idx + 1] = shade; p8[idx + 2] = shade; p8[idx + 3] = 255;
                    }
                return MinecraftTextureLoader.NearestUpscale(p8, 8, 8, cellSize, cellSize);
            }
            if (frameKey.StartsWith("__synth_snow_"))
            {
                // Crisp 8x8 pixel-art Minecraft snowflake patterns
                string[][] patterns =
                {
                    new[] { "........", "...##...", "..####..", ".######.", ".######.", "..####..", "...##...", "........" },
                    new[] { "........", "...##...", ".#.++.#.", "..####..", "..####..", ".#.++.#.", "...##...", "........" },
                    new[] { "........", "........", "..####..", "..####..", "..####..", "..####..", "........", "........" },
                    new[] { "........", "...##...", "..####..", ".##..##.", ".##..##.", "..####..", "...##...", "........" }
                };
                int pi = int.Parse(frameKey.Substring(frameKey.Length - 1)) % patterns.Length;
                byte[] p8 = new byte[8 * 8 * 4];
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 8; x++)
                    {
                        char ch = patterns[pi][y][x];
                        if (ch == '.') continue;
                        int idx = (y * 8 + x) * 4;
                        byte a = (ch == '#') ? (byte)255 : (byte)200;
                        p8[idx] = 255; p8[idx + 1] = 255; p8[idx + 2] = 255; p8[idx + 3] = a;
                    }
                return MinecraftTextureLoader.NearestUpscale(p8, 8, 8, cellSize, cellSize);
            }

            if (texLoader != null && texLoader.ContainsKey(frameKey))
            {
                byte[] src = texLoader.LoadPngRGBAFull(frameKey, out int sw, out int sh);
                if (sw > 0 && sh > 0)
                    return MinecraftTextureLoader.NearestUpscale(src, sw, sh, cellSize, cellSize);
            }

            // Clean pixel square fallback if a particle PNG isn't in this MC JAR version
            byte[] fb = new byte[8 * 8 * 4];
            for (int y = 2; y < 6; y++)
                for (int x = 2; x < 6; x++)
                {
                    int idx = (y * 8 + x) * 4;
                    fb[idx] = 255; fb[idx + 1] = 255; fb[idx + 2] = 255; fb[idx + 3] = 255;
                }
            return MinecraftTextureLoader.NearestUpscale(fb, 8, 8, cellSize, cellSize);
        }

        private static void EnsureAtlasBuilt(
            AtlasSpec spec, string prefix, MinecraftTextureLoader texLoader,
            MaterialCatalog cat, string modSrc)
        {
            if (spec.Built) return;
            spec.Built = true;

            int atlasW = spec.Cols * spec.CellSize;
            int atlasH = spec.Rows * spec.CellSize;
            byte[] atlasRgba = new byte[atlasW * atlasH * 4];

            for (int f = 0; f < spec.FrameKeys.Length && f < spec.Cols * spec.Rows; f++)
            {
                int col = f % spec.Cols;
                int row = f / spec.Cols;
                byte[] cell = LoadParticleCell(texLoader, spec.FrameKeys[f], spec.CellSize);
                for (int y = 0; y < spec.CellSize; y++)
                {
                    int srcOff = y * spec.CellSize * 4;
                    int dstOff = ((row * spec.CellSize + y) * atlasW + col * spec.CellSize) * 4;
                    Buffer.BlockCopy(cell, srcOff, atlasRgba, dstOff, spec.CellSize * 4);
                }
            }

            string imgName = $"{prefix}_pt_{spec.Key}";
            string matName = $"mc_pt_{prefix}_{spec.Key}";
            cat.IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(atlasW, atlasH, atlasRgba, false);

            string matJson = BuildEffectBlendMaterialJson(matName, imgName, spec.Rows, spec.Cols);
            string matPath = Path.Combine(modSrc, "materials", matName + ".iw4x.json");
            Directory.CreateDirectory(Path.GetDirectoryName(matPath));
            File.WriteAllText(matPath, matJson, Encoding.ASCII);
        }

        private static string BuildEffectBlendMaterialJson(string matName, string imageName, int rows, int cols)
        {
            return $@"{{
    ""version"": 1,
    ""name"": ""{matName}"",
    ""gameFlags"": ""00000000"",
    ""stateFlags"": ""00010011"",
    ""sortKey"": 48,
    ""techniqueSet"": ""effect_blend"",
    ""textureAtlasRowCount"": {rows},
    ""textureAtlasColumnCount"": {cols},
    ""surfaceTypeBits"": ""00000000000000000000000000000000"",
    ""textureTable"": [{{
            ""nameStart"": 99,
            ""nameEnd"": 112,
            ""nameHash"": 2695565377,
            ""samplerState"": 244,
            ""semantic"": 2,
            ""image"": ""{imageName}""
        }}],
    ""gfxDrawSurface"": {{
        ""objectId"": 0,
        ""reflectionProbeIndex"": 0,
        ""hasGfxEntIndex"": 0,
        ""customIndex"": 0,
        ""materialSortedIndex"": 0,
        ""prepass"": 0,
        ""useHeroLighting"": 0,
        ""sceneLightIndex"": 0,
        ""surfType"": 0,
        ""primarySortKey"": 0,
        ""unused"": 0
    }},
    ""hashIndex"": 0,
    ""stateBitsEntry"": [255, 255, 255, 255, 0, 0, 0, 0, 0, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 1, 255, 255, 255],
    ""cameraRegion"": 2,
    ""constantTable"": [{{
            ""nameHash"": 3054254906,
            ""literal"": [1.0, 1.0, 1.0, 1.0],
            ""name"": ""colorTint""
        }}],
    ""stateBitsTable"": [{{
            ""alphaTest"": "">0"",
            ""blendOpAlpha"": 1,
            ""blendOpRgb"": 1,
            ""colorWriteAlpha"": true,
            ""colorWriteRgb"": true,
            ""cullFace"": ""back"",
            ""depthTest"": 3,
            ""depthWrite"": false,
            ""dstBlendAlpha"": 2,
            ""dstBlendRgb"": 6,
            ""gammaWrite"": false,
            ""polygonOffset"": 0,
            ""polymodeLine"": false,
            ""srcBlendRgb"": 5,
            ""srcBlendAlpha"": 8,
            ""stencilBackEnabled"": false,
            ""stencilBackFail"": 0,
            ""stencilBackFunc"": 0,
            ""stencilBackPass"": 0,
            ""stencilBackZFail"": 0,
            ""stencilFrontEnabled"": false,
            ""stencilFrontFail"": 0,
            ""stencilFrontFunc"": 0,
            ""stencilFrontPass"": 0,
            ""stencilFrontZFail"": 0
        }}, {{
            ""alphaTest"": ""disable"",
            ""blendOpAlpha"": 0,
            ""blendOpRgb"": 0,
            ""colorWriteAlpha"": false,
            ""colorWriteRgb"": true,
            ""cullFace"": ""back"",
            ""depthTest"": 3,
            ""depthWrite"": false,
            ""dstBlendAlpha"": 1,
            ""dstBlendRgb"": 1,
            ""gammaWrite"": false,
            ""polygonOffset"": 2,
            ""polymodeLine"": true,
            ""srcBlendRgb"": 2,
            ""srcBlendAlpha"": 2,
            ""stencilBackEnabled"": false,
            ""stencilBackFail"": 1,
            ""stencilBackFunc"": 7,
            ""stencilBackPass"": 1,
            ""stencilBackZFail"": 1,
            ""stencilFrontEnabled"": false,
            ""stencilFrontFail"": 1,
            ""stencilFrontFunc"": 7,
            ""stencilFrontPass"": 1,
            ""stencilFrontZFail"": 1
        }}]
}}";
        }

        private static string F(float v) => v.ToString("0.######", Inv);

        private static byte ClampByte(int v) => (byte)Math.Max(0, Math.Min(255, v));

        private static string BuildVisSample(float r, float g, float b, float a, int jitter, float size, float sizeAmp)
        {
            byte rLo = ClampByte((int)Math.Round(r) - jitter);
            byte gLo = ClampByte((int)Math.Round(g) - jitter);
            byte bLo = ClampByte((int)Math.Round(b) - jitter);
            byte aLo = ClampByte((int)Math.Round(a));
            byte rHi = ClampByte((int)Math.Round(r) + jitter);
            byte gHi = ClampByte((int)Math.Round(g) + jitter);
            byte bHi = ClampByte((int)Math.Round(b) + jitter);
            byte aHi = aLo;
            // IW4x FxElemVisualState.color is D3DCOLOR little-endian byte order: [B, G, R, A]!
            return $@"                {{
                    ""base"": {{
                        ""color"": [{bLo}, {gLo}, {rLo}, {aLo}],
                        ""rotationDelta"": 0.0,
                        ""rotationTotal"": 0.0,
                        ""size"": [{F(size)}, {F(size)}],
                        ""scale"": 0.0
                    }},
                    ""amplitude"": {{
                        ""color"": [{bHi}, {gHi}, {rHi}, {aHi}],
                        ""rotationDelta"": 0.0,
                        ""rotationTotal"": 0.0,
                        ""size"": [{F(sizeAmp)}, {F(sizeAmp)}],
                        ""scale"": 0.0
                    }}
                }}";
        }

        public static void GenerateAll(
            MapBuildConfig cfg, MaterialCatalog cat, string modSrc,
            List<CmdParticleDef> emitters, Action<string> log = null)
        {
            if (emitters == null || emitters.Count == 0) return;

            string shortTag = cfg.MapName.StartsWith("mp_") ? cfg.MapName.Substring(3) : cfg.MapName;
            if (shortTag.Length > 6) shortTag = shortTag.Substring(0, 6);
            if (shortTag.Length == 0) shortTag = "mc";

            Directory.CreateDirectory(Path.Combine(modSrc, "fx", "mc"));
            var atlases = CreateAtlasSpecs();
            var fxBySignature = new Dictionary<string, (string Key, string Path)>();
            int fxCounter = 0;

            foreach (var cp in emitters)
            {
                var prof = BuildProfile(cp, cat.TexLoader);
                if (!atlases.TryGetValue(prof.AtlasKey, out var spec))
                {
                    if (prof.AtlasKey.StartsWith("blk_") && cat.TexLoader != null && cat.TexLoader.ContainsKey(prof.AtlasKey.Substring(4)))
                    {
                        string bn = prof.AtlasKey.Substring(4);
                        spec = new AtlasSpec { Key = prof.AtlasKey, Cols = 1, Rows = 1, CellSize = 64, FrameKeys = new[] { bn } };
                        atlases[prof.AtlasKey] = spec;
                    }
                    else
                    {
                        spec = atlases["generic"];
                    }
                }

                EnsureAtlasBuilt(spec, shortTag, cat.TexLoader, cat, modSrc);
                string matName = $"mc_pt_{shortTag}_{spec.Key}";

                // Authentic Minecraft /particle physics:
                // - count == 0 spawns 1 particle at exact (x,y,z) with directional velocity (dx, dy, dz) * speed
                // - count > 0 spawns Gaussian spread N(0, d) (~1.5*d half-extent) with radial speed dispersion
                // - repeating command blocks fire at 20Hz (50ms per tick -> interval = 50ms / count, safely capped per emitter)
                // - impulse (button-triggered) command blocks fire a one-shot burst of `count` particles!
                bool isFixedMarker = (prof.AtlasKey == "barrier");
                bool zeroCountPoint = (cp.RawCount == 0);
                float halfX = (isFixedMarker || zeroCountPoint) ? 0f : Math.Min(560f, cp.Dx * 1.5f * cfg.BlockScale);
                float halfY = (isFixedMarker || zeroCountPoint) ? 0f : Math.Min(560f, cp.Dz * 1.5f * cfg.BlockScale);
                float halfZ = (isFixedMarker || zeroCountPoint) ? 0f : Math.Min(360f, cp.Dy * 1.5f * cfg.BlockScale);

                int intervalMs;
                if (isFixedMarker)
                {
                    intervalMs = 1000;
                }
                else if (cp.IsOneShot)
                {
                    intervalMs = 0;
                }
                else
                {
                    // True 20Hz Minecraft repeating command block rate: 50ms / count, bounded to <= ~48 live particles/emitter
                    int raw20Hz = Math.Max(15, (int)Math.Round(50.0 / Math.Max(1, cp.Count)));
                    int safeFloor = Math.Max(18, (prof.LifeBase + prof.LifeAmp / 2) / 48);
                    if (prof.AtlasKey == "drip") safeFloor = Math.Max(safeFloor, 140);
                    intervalMs = Math.Max(safeFloor, Math.Min(prof.MaxIntervalMs, raw20Hz));
                }

                float spdVel = (!isFixedMarker && cp.Speed > 0.001f) ? Math.Min(0.11f, cp.Speed * 0.075f) : 0f;
                float vxBase, vxAmp, vyBase, vyAmp, vzBase, vzAmp;
                if (isFixedMarker)
                {
                    vxBase = vxAmp = vyBase = vyAmp = vzBase = vzAmp = 0f;
                }
                else if (zeroCountPoint && spdVel > 0f)
                {
                    // Minecraft count=0 directional velocity mode
                    vxBase = cp.Dx * spdVel; vxAmp = 0.004f;
                    vyBase = -cp.Dz * spdVel; vyAmp = 0.004f;
                    vzBase = cp.Dy * spdVel; vzAmp = 0.004f;
                }
                else
                {
                    vxBase = prof.VxBase - spdVel; vxAmp = prof.VxAmp + spdVel * 2f;
                    vyBase = prof.VyBase - spdVel; vyAmp = prof.VyAmp + spdVel * 2f;
                    vzBase = prof.VzBase - spdVel * 0.6f; vzAmp = prof.VzAmp + spdVel * 1.6f;
                }

                int burstCount = cp.IsOneShot ? Math.Max(1, Math.Min(120, cp.Count)) : 0;
                string sig = string.Format(Inv, "{0}|{1}|{2}|{3}|{4:F0}|{5:F0}|{6:F0}|{7}|{8},{9},{10}|{11},{12},{13}|{14:F2}|{15:F3}|{16:F3}|{17:F3}|{18:F3}",
                    cp.IsOneShot ? "os" : "lp", cp.ParticleType, spec.Key, burstCount, halfX, halfY, halfZ, intervalMs,
                    prof.R1, prof.G1, prof.B1, prof.R2, prof.G2, prof.B2, cp.Scale, spdVel, vxBase, vyBase, vzBase);

                if (fxBySignature.TryGetValue(sig, out var cached))
                {
                    cp.FxKey = cached.Key;
                    cp.FxPath = cached.Path;
                    continue;
                }

                string fxKey = $"mc_pt_{fxCounter++}";
                string fxPath = $"mc/{fxKey}";
                fxBySignature[sig] = (fxKey, fxPath);
                cp.FxKey = fxKey;
                cp.FxPath = fxPath;

                bool hasGravity = Math.Abs(prof.GravityBase) > 1e-4f || Math.Abs(prof.GravityAmp) > 1e-4f;
                // 0x02000082 (world vel) | 0x04000000 (gravity)
                int elemFlags = hasGravity ? 100663426 : 33554562;
                float cullRad = Math.Max(220f, Math.Max(halfX, Math.Max(halfY, halfZ)) + 96f);

                float v1Scale = prof.VelEndScale;
                float tdScale = 0.5f * (1.0f + v1Scale);

                float s0 = prof.SizeStart;
                float s1 = prof.SizeStart + (prof.SizeEnd - prof.SizeStart) * 0.33f;
                float s2 = prof.SizeStart + (prof.SizeEnd - prof.SizeStart) * 0.67f;
                float s3 = prof.SizeEnd;

                string vis0 = BuildVisSample(prof.R1, prof.G1, prof.B1, isFixedMarker ? prof.A1 : (prof.A1 * 0.85f), prof.ColorJitter, s0, prof.SizeAmp);
                string vis1 = BuildVisSample(
                    prof.R1 + (prof.R2 - prof.R1) * 0.33f,
                    prof.G1 + (prof.G2 - prof.G1) * 0.33f,
                    prof.B1 + (prof.B2 - prof.B1) * 0.33f,
                    prof.A1, prof.ColorJitter, s1, prof.SizeAmp);
                string vis2 = BuildVisSample(
                    prof.R1 + (prof.R2 - prof.R1) * 0.67f,
                    prof.G1 + (prof.G2 - prof.G1) * 0.67f,
                    prof.B1 + (prof.B2 - prof.B1) * 0.67f,
                    prof.A1 * 0.82f + prof.A2 * 0.18f, prof.ColorJitter, s2, prof.SizeAmp);
                string vis3 = BuildVisSample(prof.R2, prof.G2, prof.B2, prof.A2, prof.ColorJitter, s3, prof.SizeAmp);
                int spawnDelayAmp = (isFixedMarker || cp.IsOneShot) ? 0 : Math.Min(250, intervalMs * 2);
                int fxFlags = cp.IsOneShot ? 0 : 1;
                int loopLife = cp.IsOneShot ? 0 : 2147483647;
                int loopCnt = cp.IsOneShot ? 0 : 1;
                int oneShotCnt = cp.IsOneShot ? 1 : 0;
                int spawnA = cp.IsOneShot ? burstCount : 2147483647;
                int spawnB = cp.IsOneShot ? 0 : intervalMs;

                string fxJson = $@"{{
    ""version"": 3,
    ""name"": ""{fxPath}"",
    ""flags"": {fxFlags},
    ""totalSize"": 1496,
    ""msecLoopingLife"": {loopLife},
    ""elemDefCountLooping"": {loopCnt},
    ""elemDefCountOneShot"": {oneShotCnt},
    ""elemDefCountEmission"": 0,
    ""elemDefs"": [
        {{
            ""flags"": {elemFlags},
            ""spawn"": {{
                ""A"": {spawnA},
                ""B"": {spawnB}
            }},
            ""spawnRange"": {{
                ""base"": 0.0,
                ""amplitude"": 2800.0
            }},
            ""fadeInRange"": {{
                ""base"": 0.0,
                ""amplitude"": 0.0
            }},
            ""fadeOutRange"": {{
                ""base"": 0.0,
                ""amplitude"": 0.0
            }},
            ""spawnFrustumCullRadius"": {F(cullRad)},
            ""spawnDelayMsec"": {{
                ""base"": 0,
                ""amplitude"": {spawnDelayAmp}
            }},
            ""lifeSpanMsec"": {{
                ""base"": {prof.LifeBase},
                ""amplitude"": {prof.LifeAmp}
            }},
            ""spawnOrigin"": [
                {{ ""base"": {F(-halfX)}, ""amplitude"": {F(halfX * 2f)} }},
                {{ ""base"": {F(-halfY)}, ""amplitude"": {F(halfY * 2f)} }},
                {{ ""base"": {F(-halfZ)}, ""amplitude"": {F(halfZ * 2f)} }}
            ],
            ""spawnOffsetRadius"": {{ ""base"": 0.0, ""amplitude"": 0.0 }},
            ""spawnOffsetHeight"": {{ ""base"": 0.0, ""amplitude"": 0.0 }},
            ""spawnAngles"": [
                {{ ""base"": 0.0, ""amplitude"": 0.0 }},
                {{ ""base"": 0.0, ""amplitude"": 0.0 }},
                {{ ""base"": 0.0, ""amplitude"": 0.0 }}
            ],
            ""angularVelocity"": [
                {{ ""base"": 0.0, ""amplitude"": 0.0 }},
                {{ ""base"": 0.0, ""amplitude"": 0.0 }},
                {{ ""base"": 0.0, ""amplitude"": 0.0 }}
            ],
            ""initialRotation"": {{ ""base"": 0.0, ""amplitude"": 0.0 }},
            ""gravity"": {{ ""base"": {F(prof.GravityBase)}, ""amplitude"": {F(prof.GravityAmp)} }},
            ""reflectionFactor"": {{ ""base"": 0.0, ""amplitude"": 0.0 }},
            ""atlas"": {{
                ""behavior"": {prof.AtlasBehavior},
                ""index"": 0,
                ""fps"": {prof.AtlasFps},
                ""loopCount"": 1,
                ""colIndexBits"": {prof.ColBits},
                ""rowIndexBits"": {prof.RowBits},
                ""entryCount"": {prof.EntryCount}
            }},
            ""elemType"": 0,
            ""visualCount"": 1,
            ""velIntervalCount"": 1,
            ""visStateIntervalCount"": 3,
            ""velSamples"": [
                {{
                    ""local"": {{
                        ""velocity"": {{ ""base"": [0.0, 0.0, 0.0], ""amplitude"": [0.0, 0.0, 0.0] }},
                        ""totalDelta"": {{ ""base"": [0.0, 0.0, 0.0], ""amplitude"": [0.0, 0.0, 0.0] }}
                    }},
                    ""world"": {{
                        ""velocity"": {{ ""base"": [{F(vxBase)}, {F(vyBase)}, {F(vzBase)}], ""amplitude"": [{F(vxAmp)}, {F(vyAmp)}, {F(vzAmp)}] }},
                        ""totalDelta"": {{ ""base"": [0.0, 0.0, 0.0], ""amplitude"": [0.0, 0.0, 0.0] }}
                    }}
                }},
                {{
                    ""local"": {{
                        ""velocity"": {{ ""base"": [0.0, 0.0, 0.0], ""amplitude"": [0.0, 0.0, 0.0] }},
                        ""totalDelta"": {{ ""base"": [0.0, 0.0, 0.0], ""amplitude"": [0.0, 0.0, 0.0] }}
                    }},
                    ""world"": {{
                        ""velocity"": {{ ""base"": [{F(vxBase * v1Scale)}, {F(vyBase * v1Scale)}, {F(vzBase * v1Scale)}], ""amplitude"": [{F(vxAmp * v1Scale)}, {F(vyAmp * v1Scale)}, {F(vzAmp * v1Scale)}] }},
                        ""totalDelta"": {{ ""base"": [{F(vxBase * tdScale)}, {F(vyBase * tdScale)}, {F(vzBase * tdScale)}], ""amplitude"": [{F(vxAmp * tdScale)}, {F(vyAmp * tdScale)}, {F(vzAmp * tdScale)}] }}
                    }}
                }}
            ],
            ""visSamples"": [
{vis0},
{vis1},
{vis2},
{vis3}
            ],
            ""instance"": {{
                ""material"": ""{matName}""
            }},
            ""collBounds"": {{
                ""midPoint"": [0.0, 0.0, 0.0],
                ""halfSize"": [0.0, 0.0, 0.0]
            }},
            ""emitDist"": {{ ""base"": 0.0, ""amplitude"": 0.0 }},
            ""emitDistVariance"": {{ ""base"": 0.0, ""amplitude"": 0.0 }},
            ""sortOrder"": 6,
            ""lightingFrac"": {prof.LightingFrac},
            ""useItemClip"": 0,
            ""fadeInfo"": 0
        }}
    ]
}}";
                File.WriteAllText(Path.Combine(modSrc, "fx", "mc", fxKey + ".iw4x.json"), fxJson, Encoding.ASCII);
            }

            log?.Invoke($"Generated {fxCounter} custom Minecraft particle FX definitions for {emitters.Count} emitters");
        }
    }
}
