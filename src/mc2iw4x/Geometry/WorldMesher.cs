using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Geometry
{
    public struct SoundEmitter
    {
        public Vec3 Pos;
        public string Alias;
    }

    public sealed class MeshBuildResult
    {
        public List<SurfAcc> Surfaces { get; } = new List<SurfAcc>();
        public List<WorldVert> AllVerts { get; } = new List<WorldVert>();
        public List<ushort> AllIndices { get; } = new List<ushort>();
        public int[] SurfFirstVert { get; set; }
        public int[] SurfBaseIdx { get; set; }
        public Bounds[] SurfBounds { get; set; }
        public int OpaqueSurfCount { get; set; }
        public int StaticWorldSurfCount { get; set; }
        public int SkySurfIndex { get; set; }
        public Bounds WorldBounds { get; set; }
        public float BxMin, BxMax, ByMin, ByMax, BzMin, BzMax;

        public List<ColBox> ColBoxes { get; } = new List<ColBox>();
        public List<ColBox> LavaBoxes { get; } = new List<ColBox>();
        public List<ColBox> WaterBoxes { get; } = new List<ColBox>();
        public List<SoundEmitter> SoundEmitters { get; } = new List<SoundEmitter>();
        public List<DynamicSubmodel> DynSubmodels { get; } = new List<DynamicSubmodel>();
        public WorldLighter Lighter { get; set; }
        public List<BspPlane> BspPlanes { get; } = new List<BspPlane>();
        public List<BspNode> BspNodes { get; } = new List<BspNode>();
        public List<BspLeaf> BspLeafs { get; } = new List<BspLeaf>();
        public List<int> LeafBrushes { get; } = new List<int>();
        public List<Lbn> Lbns { get; } = new List<Lbn>();
    }

    public sealed class WorldMesher
    {
        private readonly MinecraftWorldVolume _vol;
        private readonly MaterialCatalog _cat;
        private readonly MapBuildConfig _cfg;
        private readonly float _s;
        private readonly float _cx, _cz;
        private readonly Vec3 _sunDir = new Vec3(-0.62f, 0.48f, 0.62f).Normalized();

        private readonly Dictionary<int, SurfAcc> _surfByMat = new Dictionary<int, SurfAcc>();
        private Dictionary<int, SurfAcc> _dynSurfOverride;
        private Vec3 _dynPivot;
        private readonly List<ColBox> _extraColBoxes = new List<ColBox>();
        private WorldLighter _lighter;
        private bool _curEmissive;
        private float _curEmR, _curEmG, _curEmB;

        public WorldMesher(MinecraftWorldVolume vol, MaterialCatalog cat, MapBuildConfig cfg)
        {
            _vol = vol;
            _cat = cat;
            _cfg = cfg;
            _s = cfg.BlockScale;
            _cx = vol.WX * 0.5f;
            _cz = vol.WZ * 0.5f;
        }

        public float MxToWx(float mx) => (_cfg.MirrorX ? (_cx - mx) : (mx - _cx)) * _s;
        public float MzToWy(float mz) => (_cz - mz) * _s;
        public float MyToWz(float my) => (my - 3.0f) * _s;

        public float WxToMx(float wx) => _cfg.MirrorX ? (_cx - wx / _s) : (_cx + wx / _s);
        public float WyToMz(float wy) => _cz - wy / _s;
        public float WzToMy(float wz) => 3.0f + wz / _s;

        private static uint PackUnitVec(Vec3 v)
        {
            v = v.Normalized();
            uint x = (uint)Math.Max(0, Math.Min(255, (int)Math.Round(v.X * 127.0f + 127.0f)));
            uint y = (uint)Math.Max(0, Math.Min(255, (int)Math.Round(v.Y * 127.0f + 127.0f)));
            uint z = (uint)Math.Max(0, Math.Min(255, (int)Math.Round(v.Z * 127.0f + 127.0f)));
            return x | (y << 8) | (z << 16) | (127u << 24);
        }

        private uint ComputeVertexColor(Vec3 pos, Vec3 n)
        {
            if (_curEmissive)
            {
                // Self-illuminated light sources (torches, lanterns, soul lanterns, lava, glowstone, fire, end rods)
                byte er = (byte)Math.Min(255, (int)(205 + 50 * _curEmR));
                byte eg = (byte)Math.Min(255, (int)(205 + 50 * _curEmG));
                byte eb = (byte)Math.Min(255, (int)(205 + 50 * _curEmB));
                return (uint)(er | (eg << 8) | (eb << 16) | (255u << 24));
            }

            Vec3 nn = n.Normalized();
            float ndl = Math.Max(0.0f, Vec3.Dot(nn, _sunDir));
            float hemi = 0.5f + 0.5f * nn.Z;
            float dirShade = 0.44f + 0.24f * hemi + 0.32f * ndl;

            float sky = 1.0f, blR = 0f, blG = 0f, blB = 0f;
            if (_lighter != null)
            {
                // Sample slightly off the surface along normal so walls sample the lit air beside them
                Vec3 sp = pos + nn * (0.35f * _s);
                _lighter.SampleVoxel(WxToMx(sp.X), WzToMy(sp.Z), WyToMz(sp.Y), out sky, out blR, out blG, out blB);
            }

            // Outdoor sunlight/skylight + playable moody interior floor + rich colored point-light glow!
            float outFactor = sky * dirShade;
            float baseAmb = 0.16f + 0.06f * hemi;
            float lr = baseAmb * 0.94f + outFactor * 0.80f + blR * 0.96f;
            float lg = baseAmb * 0.97f + outFactor * 0.82f + blG * 0.96f;
            float lb = baseAmb * 1.04f + outFactor * 0.86f + blB * 0.96f;

            // Soft highlight rolloff so overlapping torches/lava glow warmly without harsh clipping
            lr = lr / (1.0f + 0.14f * lr);
            lg = lg / (1.0f + 0.14f * lg);
            lb = lb / (1.0f + 0.14f * lb);

            byte r = (byte)Math.Max(28, Math.Min(245, (int)(235 * lr)));
            byte g = (byte)Math.Max(30, Math.Min(245, (int)(235 * lg)));
            byte b = (byte)Math.Max(34, Math.Min(248, (int)(238 * lb)));
            return (uint)(r | (g << 8) | (b << 16) | (255u << 24));
        }

        private SurfAcc GetSurf(int matIdx)
        {
            var dict = _dynSurfOverride ?? _surfByMat;
            if (!dict.TryGetValue(matIdx, out SurfAcc s))
            {
                s = new SurfAcc { MatIdx = matIdx };
                dict[matIdx] = s;
            }
            return s;
        }

        private void EmitQuadExactUV(int matIdx, Vec3 a, Vec3 b, Vec3 c, Vec3 d,
            float ua, float va, float ub, float vb, float uc, float vc, float ud, float vd, Vec3 normal)
        {
            var sa = GetSurf(matIdx);
            int baseV = sa.Verts.Count;
            Vec3 n = normal.Normalized();
            Vec3 tang = (b - a).Normalized();
            if (tang.Length() < 1e-4f) tang = new Vec3(1, 0, 0);
            uint pn = PackUnitVec(n), pt = PackUnitVec(tang);
            Vec3[] pts = { a, b, c, d };
            float[] us = { ua, ub, uc, ud };
            float[] vs = { va, vb, vc, vd };
            bool isDyn = _dynSurfOverride != null;
            for (int i = 0; i < 4; i++)
            {
                Vec3 wp = pts[i];
                Vec3 p = isDyn ? (wp - _dynPivot) : wp;
                sa.Verts.Add(new WorldVert
                {
                    Pos = p, BinormalSign = 1.0f, Color = ComputeVertexColor(wp, n),
                    U = us[i], V = vs[i], LmU = 0.5f, LmV = 0.5f, Normal = pn, Tangent = pt
                });
                if (p.X < sa.Min.X) sa.Min.X = p.X; if (p.Y < sa.Min.Y) sa.Min.Y = p.Y; if (p.Z < sa.Min.Z) sa.Min.Z = p.Z;
                if (p.X > sa.Max.X) sa.Max.X = p.X; if (p.Y > sa.Max.Y) sa.Max.Y = p.Y; if (p.Z > sa.Max.Z) sa.Max.Z = p.Z;
            }
            sa.Indices.Add(baseV + 0); sa.Indices.Add(baseV + 2); sa.Indices.Add(baseV + 1);
            sa.Indices.Add(baseV + 0); sa.Indices.Add(baseV + 3); sa.Indices.Add(baseV + 2);
        }

        private void EmitQuad(int matIdx, Vec3 a, Vec3 b, Vec3 c, Vec3 d, Vec3 normal)
        {
            float du = (b - a).Length() / _s;
            float dv = (d - a).Length() / _s;
            EmitQuadExactUV(matIdx, a, b, c, d, 0, dv, du, dv, du, 0, 0, 0, normal);
        }

        private void EmitQuadFlatColor(int matIdx, Vec3 a, Vec3 b, Vec3 c, Vec3 d, Vec3 normal, uint color)
        {
            float du = (b - a).Length() / _s;
            float dv = (d - a).Length() / _s;
            var sa = GetSurf(matIdx);
            int baseV = sa.Verts.Count;
            Vec3 n = normal.Normalized();
            Vec3 tang = (b - a).Normalized();
            if (tang.Length() < 1e-4f) tang = new Vec3(1, 0, 0);
            uint pn = PackUnitVec(n), pt = PackUnitVec(tang);
            Vec3[] pts = { a, b, c, d };
            float[] us = { 0, du, du, 0 };
            float[] vs = { dv, dv, 0, 0 };
            bool isDyn = _dynSurfOverride != null;
            for (int i = 0; i < 4; i++)
            {
                Vec3 wp = pts[i];
                Vec3 p = isDyn ? (wp - _dynPivot) : wp;
                sa.Verts.Add(new WorldVert
                {
                    Pos = p, BinormalSign = 1.0f, Color = color,
                    U = us[i], V = vs[i], LmU = 0.5f, LmV = 0.5f, Normal = pn, Tangent = pt
                });
                if (p.X < sa.Min.X) sa.Min.X = p.X; if (p.Y < sa.Min.Y) sa.Min.Y = p.Y; if (p.Z < sa.Min.Z) sa.Min.Z = p.Z;
                if (p.X > sa.Max.X) sa.Max.X = p.X; if (p.Y > sa.Max.Y) sa.Max.Y = p.Y; if (p.Z > sa.Max.Z) sa.Max.Z = p.Z;
            }
            sa.Indices.Add(baseV + 0); sa.Indices.Add(baseV + 2); sa.Indices.Add(baseV + 1);
            sa.Indices.Add(baseV + 0); sa.Indices.Add(baseV + 3); sa.Indices.Add(baseV + 2);
        }

        private void EmitQuadOriented(int matIdx, Vec3 a, Vec3 b, Vec3 c, Vec3 d, Vec3 normal, Vec3 topDir)
        {
            Vec3 eU = (b - a).Normalized();
            Vec3 eV = (d - a).Normalized();
            float dV = Vec3.Dot(eV, topDir);
            float dU = Vec3.Dot(eU, topDir);
            if (Math.Abs(dV) >= Math.Abs(dU))
            {
                if (dV >= 0) EmitQuadExactUV(matIdx, a, b, c, d, 0, 1, 1, 1, 1, 0, 0, 0, normal);
                else         EmitQuadExactUV(matIdx, a, b, c, d, 1, 0, 0, 0, 0, 1, 1, 1, normal);
            }
            else
            {
                if (dU >= 0) EmitQuadExactUV(matIdx, a, b, c, d, 0, 1, 0, 0, 1, 0, 1, 1, normal);
                else         EmitQuadExactUV(matIdx, a, b, c, d, 1, 0, 1, 1, 0, 1, 0, 0, normal);
            }
        }

        private void EmitBox6(int mTop, int mBot, int mPX, int mNX, int mNY, int mPY, Vec3 mn, Vec3 mx)
        {
            float x0 = mn.X, y0 = mn.Y, z0 = mn.Z, x1 = mx.X, y1 = mx.Y, z1 = mx.Z;
            if (mTop >= 0) EmitQuad(mTop, new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1), new Vec3(0, 0, 1));
            if (mBot >= 0) EmitQuad(mBot, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), new Vec3(0, 0, -1));
            if (mPX >= 0) EmitQuad(mPX, new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), new Vec3(1, 0, 0));
            if (mNX >= 0) EmitQuad(mNX, new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, z1), new Vec3(x0, y1, z1), new Vec3(-1, 0, 0));
            if (mNY >= 0) EmitQuad(mNY, new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1), new Vec3(0, -1, 0));
            if (mPY >= 0) EmitQuad(mPY, new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), new Vec3(0, 1, 0));
        }

        private void EmitBox(int matIdx, Vec3 mn, Vec3 mx) => EmitBox6(matIdx, matIdx, matIdx, matIdx, matIdx, matIdx, mn, mx);

        private void EmitBoxExactUV(int matIdx, Vec3 mn, Vec3 mx,
            float su0, float sv0, float su1, float sv1,
            float tu0, float tv0, float tu1, float tv1,
            float bu0, float bv0, float bu1, float bv1)
        {
            float x0 = mn.X, y0 = mn.Y, z0 = mn.Z, x1 = mx.X, y1 = mx.Y, z1 = mx.Z;
            EmitQuadExactUV(matIdx, new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1), tu0, tv1, tu1, tv1, tu1, tv0, tu0, tv0, new Vec3(0, 0, 1));
            EmitQuadExactUV(matIdx, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), bu0, bv1, bu1, bv1, bu1, bv0, bu0, bv0, new Vec3(0, 0, -1));
            EmitQuadExactUV(matIdx, new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), su0, sv1, su1, sv1, su1, sv0, su0, sv0, new Vec3(1, 0, 0));
            EmitQuadExactUV(matIdx, new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, z1), new Vec3(x0, y1, z1), su0, sv1, su1, sv1, su1, sv0, su0, sv0, new Vec3(-1, 0, 0));
            EmitQuadExactUV(matIdx, new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1), su0, sv1, su1, sv1, su1, sv0, su0, sv0, new Vec3(0, -1, 0));
            EmitQuadExactUV(matIdx, new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), su0, sv1, su1, sv1, su1, sv0, su0, sv0, new Vec3(0, 1, 0));
        }

        private void EmitBox6FullUV(int mTop, int mBot, int mPX, int mNX, int mNY, int mPY, Vec3 mn, Vec3 mx)
        {
            float x0 = mn.X, y0 = mn.Y, z0 = mn.Z, x1 = mx.X, y1 = mx.Y, z1 = mx.Z;
            if (mTop >= 0) EmitQuadExactUV(mTop, new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
            if (mBot >= 0) EmitQuadExactUV(mBot, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
            if (mPX >= 0)  EmitQuadExactUV(mPX,  new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
            if (mNX >= 0)  EmitQuadExactUV(mNX,  new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, z1), new Vec3(x0, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
            if (mNY >= 0)  EmitQuadExactUV(mNY,  new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
            if (mPY >= 0)  EmitQuadExactUV(mPY,  new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
        }

        private void EmitBox6Oriented(int mTop, int mBot, int mPX, int mNX, int mNY, int mPY, Vec3 mn, Vec3 mx, Vec3 topDir)
        {
            float x0 = mn.X, y0 = mn.Y, z0 = mn.Z, x1 = mx.X, y1 = mx.Y, z1 = mx.Z;
            Action<int, Vec3, Vec3, Vec3, Vec3, Vec3> emitF = (mat, qa, qb, qc, qd, qn) =>
            {
                if (mat < 0) return;
                if (topDir.Length() > 0.1f && Math.Abs(Vec3.Dot(qn, topDir)) < 0.5f)
                    EmitQuadOriented(mat, qa, qb, qc, qd, qn, topDir);
                else
                    EmitQuadExactUV(mat, qa, qb, qc, qd, 0, 1, 1, 1, 1, 0, 0, 0, qn);
            };
            emitF(mTop, new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1), new Vec3(0, 0, 1));
            emitF(mBot, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), new Vec3(0, 0, -1));
            emitF(mPX,  new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), new Vec3(1, 0, 0));
            emitF(mNX,  new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, z1), new Vec3(x0, y1, z1), new Vec3(-1, 0, 0));
            emitF(mNY,  new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1), new Vec3(0, -1, 0));
            emitF(mPY,  new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), new Vec3(0, 1, 0));
        }

        private void EmitOrientedStickUV(int matIdx, Vec3 baseCenter, Vec3 dir, float length, float halfW, float halfD,
            float su0, float sv0, float su1, float sv1, float tu0, float tv0, float tu1, float tv1, float bu0, float bv0, float bu1, float bv1)
        {
            EmitOrientedStickUV6(matIdx, matIdx, matIdx, baseCenter, dir, length, halfW, halfD, su0, sv0, su1, sv1, tu0, tv0, tu1, tv1, bu0, bv0, bu1, bv1);
        }

        private void EmitOrientedStickUV6(int mSide, int mTop, int mBot, Vec3 baseCenter, Vec3 dir, float length, float halfW, float halfD,
            float su0, float sv0, float su1, float sv1, float tu0, float tv0, float tu1, float tv1, float bu0, float bv0, float bu1, float bv1)
        {
            Vec3 up = dir.Normalized();
            Vec3 refV = (Math.Abs(up.Z) > 0.9f) ? new Vec3(1, 0, 0) : new Vec3(0, 0, 1);
            Vec3 right = Vec3.Cross(up, refV).Normalized();
            Vec3 fwd = Vec3.Cross(up, right).Normalized();
            Vec3 b0 = baseCenter - right * halfW - fwd * halfD;
            Vec3 b1 = baseCenter + right * halfW - fwd * halfD;
            Vec3 b2 = baseCenter + right * halfW + fwd * halfD;
            Vec3 b3 = baseCenter - right * halfW + fwd * halfD;
            Vec3 top = up * length;
            Vec3 t0 = b0 + top, t1 = b1 + top, t2 = b2 + top, t3 = b3 + top;
            EmitQuadExactUV(mSide, b0, b1, t1, t0, su0, sv1, su1, sv1, su1, sv0, su0, sv0, fwd * -1f);
            EmitQuadExactUV(mSide, b1, b2, t2, t1, su0, sv1, su1, sv1, su1, sv0, su0, sv0, right);
            EmitQuadExactUV(mSide, b2, b3, t3, t2, su0, sv1, su1, sv1, su1, sv0, su0, sv0, fwd);
            EmitQuadExactUV(mSide, b3, b0, t0, t3, su0, sv1, su1, sv1, su1, sv0, su0, sv0, right * -1f);
            // (right, fwd, up) is right-handed (Cross(right, fwd) == +up), so +up cap is t0->t1->t2->t3 and -up cap is b0->b3->b2->b1!
            EmitQuadExactUV(mTop, t0, t1, t2, t3, tu0, tv1, tu1, tv1, tu1, tv0, tu0, tv0, up);
            EmitQuadExactUV(mBot, b0, b3, b2, b1, bu0, bv1, bu1, bv1, bu1, bv0, bu0, bv0, up * -1f);
        }

        private void EmitCross(int matIdx, float x0, float y0, float z0, float x1, float y1, float z1)
        {
            EmitQuadExactUV(matIdx, new Vec3(x0, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x0, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 1, 0).Normalized());
            EmitQuadExactUV(matIdx, new Vec3(x0, y1, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1), new Vec3(x0, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 1, 0).Normalized());
        }

        private HashSet<int> _dynBlockKeys;

        private bool IsBlockOpaqueAt(BlockState[,,] w, int wx, int wy, int wz, int x, int y, int z)
        {
            if (x < 0 || x >= wx || y < 0 || y >= wy || z < 0 || z >= wz) return false;
            if (_dynBlockKeys != null && _dynBlockKeys.Contains(_vol.BlockKey(x, y, z))) return false;
            return MaterialCatalog.IsFullOpaqueCube(w[x, y, z]);
        }

        public MeshBuildResult Build(Action<string> log = null)
        {
            var res = new MeshBuildResult();
            int WX = _vol.WX, WY = _vol.WY, WZ = _vol.WZ;
            var world = _vol.Blocks;

            // 0. Compute 3D voxel skylight + colored block-light propagation (torches, lanterns, lava, light blocks, etc.)
            _lighter = new WorldLighter(_vol, log);
            res.Lighter = _lighter;

            // 0b. Discover interactive redstone mechanisms (buttons & plates -> doors, trapdoors, pistons, /setblock, impulse cmd blocks)
            // Must run BEFORE Pass 1 so dynamic pistons/pushed blocks/setblock voxels don't occlude neighbor faces or bake into static geometry!
            var dynBlockKeys = _cfg.EnableRedstone
                ? BuildRedstoneMechanisms(res, world, WX, WY, WZ, log)
                : new HashSet<int>();
            _dynBlockKeys = dynBlockKeys;

            // Precompute fast O(1) opaque grid & iron_bars count once (avoids millions of string checks across all 6 face sweeps!)
            var opaqueGrid = new bool[WX, WY, WZ];
            var opaqueNameCache = new Dictionary<string, bool>(256);
            int ironBarTotalCount = 0;
            for (int x = 0; x < WX; x++)
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                    {
                        var bs = world[x, y, z];
                        string bn = bs.Name;
                        if (string.IsNullOrEmpty(bn) || bn == "minecraft:air" || bn == "minecraft:cave_air" || bn == "minecraft:void_air") continue;
                        if (bn == "minecraft:iron_bars") { ironBarTotalCount++; continue; }
                        if (dynBlockKeys.Count > 0 && dynBlockKeys.Contains(_vol.BlockKey(x, y, z))) continue;
                        bool op;
                        if (bn.EndsWith("_slab") || bn == "minecraft:snow" || bn == "minecraft:piston" || bn == "minecraft:sticky_piston" || bn == "minecraft:barrel")
                        {
                            op = MaterialCatalog.IsFullOpaqueCube(bs);
                        }
                        else if (!opaqueNameCache.TryGetValue(bn, out op))
                        {
                            op = MaterialCatalog.IsFullOpaqueCube(bs);
                            opaqueNameCache[bn] = op;
                        }
                        opaqueGrid[x, y, z] = op;
                    }
            bool compactIronBars = ironBarTotalCount > 350;

            // 1. Face-culled & 2D greedy-merged full opaque cubes (preserves smooth lighting gradients and directional UVs,
            //    while merging uniform coplanar faces into maximal <=32x32 quads and culling invisible outer void faces!)
            {
                int dxE = _cfg.MirrorX ? -1 : 1;
                Func<BlockState, (bool useDirUV, Vec3 topDir)> getDirInfo = bs =>
                {
                    bool isPillar = MaterialCatalog.IsAxisPillar(bs.Name);
                    bool isDir6 = bs.Name == "minecraft:piston" || bs.Name == "minecraft:sticky_piston" ||
                                  bs.Name == "minecraft:command_block" || bs.Name == "minecraft:repeating_command_block" || bs.Name == "minecraft:chain_command_block" ||
                                  bs.Name.EndsWith("shulker_box");
                    bool useDirUV = (isPillar && (bs.Axis == "x" || bs.Axis == "z")) || isDir6;
                    Vec3 topDir = new Vec3(0, 0, 1);
                    if (isPillar)
                    {
                        if (bs.Axis == "x") topDir = new Vec3(1, 0, 0);
                        else if (bs.Axis == "z") topDir = new Vec3(0, 1, 0);
                    }
                    else if (isDir6)
                    {
                        string fc = string.IsNullOrEmpty(bs.Facing) ? "up" : bs.Facing;
                        if (fc == "down") topDir = new Vec3(0, 0, -1);
                        else if (fc == "east") topDir = new Vec3(1, 0, 0);
                        else if (fc == "west") topDir = new Vec3(-1, 0, 0);
                        else if (fc == "north") topDir = new Vec3(0, 1, 0);
                        else if (fc == "south") topDir = new Vec3(0, -1, 0);
                    }
                    return (useDirUV, topDir);
                };

                Action<int, int, int, int, int, int, Vec3, int[,], uint[,]> evalFace = (x, y, z, u, v, faceId, qn, matGrid, colGrid) =>
                {
                    var bs = world[x, y, z];
                    _curEmissive = WorldLighter.TryGetBlockEmission(bs, out _, out _curEmR, out _curEmG, out _curEmB);
                    bool snowyAbove = (y + 1 < WY) && (world[x, y + 1, z].Name == "minecraft:snow" || world[x, y + 1, z].Name == "minecraft:snow_block");
                    int mat = _cat.GetFaceMat(bs, faceId, snowyAbove);

                    float x0 = Math.Min(MxToWx(x), MxToWx(x + 1)), x1 = Math.Max(MxToWx(x), MxToWx(x + 1));
                    float y0 = MzToWy(z + 1), y1 = MzToWy(z);
                    float z0 = MyToWz(y), z1 = MyToWz(y + 1);
                    Vec3 qa, qb, qc, qd;
                    switch (faceId)
                    {
                        case 0: qa = new Vec3(x0, y0, z1); qb = new Vec3(x1, y0, z1); qc = new Vec3(x1, y1, z1); qd = new Vec3(x0, y1, z1); break;
                        case 1: qa = new Vec3(x0, y1, z0); qb = new Vec3(x1, y1, z0); qc = new Vec3(x1, y0, z0); qd = new Vec3(x0, y0, z0); break;
                        case 2: qa = new Vec3(x1, y0, z0); qb = new Vec3(x1, y1, z0); qc = new Vec3(x1, y1, z1); qd = new Vec3(x1, y0, z1); break;
                        case 3: qa = new Vec3(x0, y1, z0); qb = new Vec3(x0, y0, z0); qc = new Vec3(x0, y0, z1); qd = new Vec3(x0, y1, z1); break;
                        case 4: qa = new Vec3(x1, y1, z0); qb = new Vec3(x0, y1, z0); qc = new Vec3(x0, y1, z1); qd = new Vec3(x1, y1, z1); break;
                        default: qa = new Vec3(x0, y0, z0); qb = new Vec3(x1, y0, z0); qc = new Vec3(x1, y0, z1); qd = new Vec3(x0, y0, z1); break;
                    }

                    var di = getDirInfo(bs);
                    if (di.useDirUV && Math.Abs(Vec3.Dot(qn, di.topDir)) < 0.5f)
                    {
                        EmitQuadOriented(mat, qa, qb, qc, qd, qn, di.topDir);
                        return;
                    }

                    uint c0 = ComputeVertexColor(qa, qn);
                    uint c1 = ComputeVertexColor(qb, qn);
                    uint c2 = ComputeVertexColor(qc, qn);
                    uint c3 = ComputeVertexColor(qd, qn);
                    if (c0 == c1 && c1 == c2 && c2 == c3)
                    {
                        matGrid[u, v] = mat + 1;
                        colGrid[u, v] = c0;
                    }
                    else
                    {
                        EmitQuad(mat, qa, qb, qc, qd, qn);
                    }
                };

                Action<int, int, int[,], uint[,], Action<int, int, int, int, int, uint>> greedyFlush = (nu, nv, matGrid, colGrid, emitRect) =>
                {
                    for (int v = 0; v < nv; v++)
                    {
                        for (int u = 0; u < nu; u++)
                        {
                            int m1 = matGrid[u, v];
                            if (m1 == 0) continue;
                            uint col = colGrid[u, v];
                            int w = 1;
                            while (u + w < nu && w < 32 && matGrid[u + w, v] == m1 && colGrid[u + w, v] == col) w++;
                            int h = 1;
                            while (v + h < nv && h < 32)
                            {
                                bool ok = true;
                                for (int iu = 0; iu < w; iu++)
                                    if (matGrid[u + iu, v + h] != m1 || colGrid[u + iu, v + h] != col) { ok = false; break; }
                                if (!ok) break;
                                h++;
                            }
                            for (int iv = 0; iv < h; iv++)
                                for (int iu = 0; iu < w; iu++)
                                    matGrid[u + iu, v + iv] = 0;
                            emitRect(m1 - 1, u, v, w, h, col);
                        }
                    }
                };

                // Face 0 (+Z Top) & Face 1 (-Z Bottom, skip y==0 void underside)
                {
                    var mg0 = new int[WX, WZ]; var cg0 = new uint[WX, WZ];
                    var mg1 = new int[WX, WZ]; var cg1 = new uint[WX, WZ];
                    Vec3 nTop = new Vec3(0, 0, 1), nBot = new Vec3(0, 0, -1);
                    for (int y = 0; y < WY; y++)
                    {
                        for (int x = 0; x < WX; x++)
                            for (int z = 0; z < WZ; z++)
                            {
                                if (!opaqueGrid[x, y, z]) continue;
                                if (y + 1 >= WY || !opaqueGrid[x, y + 1, z])
                                    evalFace(x, y, z, x, z, 0, nTop, mg0, cg0);
                                if (y > 0 && !opaqueGrid[x, y - 1, z])
                                    evalFace(x, y, z, x, z, 1, nBot, mg1, cg1);
                            }
                        float z1 = MyToWz(y + 1), z0 = MyToWz(y);
                        greedyFlush(WX, WZ, mg0, cg0, (mat, u, v, w, h, col) =>
                        {
                            float xa = Math.Min(MxToWx(u), MxToWx(u + w)), xb = Math.Max(MxToWx(u), MxToWx(u + w));
                            float ya = MzToWy(v + h), yb = MzToWy(v);
                            EmitQuadFlatColor(mat, new Vec3(xa, ya, z1), new Vec3(xb, ya, z1), new Vec3(xb, yb, z1), new Vec3(xa, yb, z1), nTop, col);
                        });
                        if (y > 0)
                        {
                            greedyFlush(WX, WZ, mg1, cg1, (mat, u, v, w, h, col) =>
                            {
                                float xa = Math.Min(MxToWx(u), MxToWx(u + w)), xb = Math.Max(MxToWx(u), MxToWx(u + w));
                                float ya = MzToWy(v + h), yb = MzToWy(v);
                                EmitQuadFlatColor(mat, new Vec3(xa, yb, z0), new Vec3(xb, yb, z0), new Vec3(xb, ya, z0), new Vec3(xa, ya, z0), nBot, col);
                            });
                        }
                    }
                }

                // Face 2 (+X) & Face 3 (-X), skipping outer world perimeter faces flush with sky containment walls
                {
                    var mg2 = new int[WZ, WY]; var cg2 = new uint[WZ, WY];
                    var mg3 = new int[WZ, WY]; var cg3 = new uint[WZ, WY];
                    Vec3 nPX = new Vec3(1, 0, 0), nNX = new Vec3(-1, 0, 0);
                    for (int x = 0; x < WX; x++)
                    {
                        bool inE = (x + dxE >= 0 && x + dxE < WX);
                        bool inW = (x - dxE >= 0 && x - dxE < WX);
                        for (int y = 0; y < WY; y++)
                            for (int z = 0; z < WZ; z++)
                            {
                                if (!opaqueGrid[x, y, z]) continue;
                                if (inE && !opaqueGrid[x + dxE, y, z])
                                    evalFace(x, y, z, z, y, 2, nPX, mg2, cg2);
                                if (inW && !opaqueGrid[x - dxE, y, z])
                                    evalFace(x, y, z, z, y, 3, nNX, mg3, cg3);
                            }
                        float x0 = Math.Min(MxToWx(x), MxToWx(x + 1)), x1 = Math.Max(MxToWx(x), MxToWx(x + 1));
                        if (inE)
                        {
                            greedyFlush(WZ, WY, mg2, cg2, (mat, u, v, w, h, col) =>
                            {
                                float ya = MzToWy(u + w), yb = MzToWy(u);
                                float za = MyToWz(v), zb = MyToWz(v + h);
                                EmitQuadFlatColor(mat, new Vec3(x1, ya, za), new Vec3(x1, yb, za), new Vec3(x1, yb, zb), new Vec3(x1, ya, zb), nPX, col);
                            });
                        }
                        if (inW)
                        {
                            greedyFlush(WZ, WY, mg3, cg3, (mat, u, v, w, h, col) =>
                            {
                                float ya = MzToWy(u + w), yb = MzToWy(u);
                                float za = MyToWz(v), zb = MyToWz(v + h);
                                EmitQuadFlatColor(mat, new Vec3(x0, yb, za), new Vec3(x0, ya, za), new Vec3(x0, ya, zb), new Vec3(x0, yb, zb), nNX, col);
                            });
                        }
                    }
                }

                // Face 4 (+Y North) & Face 5 (-Y South), skipping outer world perimeter faces
                {
                    var mg4 = new int[WX, WY]; var cg4 = new uint[WX, WY];
                    var mg5 = new int[WX, WY]; var cg5 = new uint[WX, WY];
                    Vec3 nPY = new Vec3(0, 1, 0), nNY = new Vec3(0, -1, 0);
                    for (int z = 0; z < WZ; z++)
                    {
                        bool inN = (z > 0);
                        bool inS = (z + 1 < WZ);
                        for (int x = 0; x < WX; x++)
                            for (int y = 0; y < WY; y++)
                            {
                                if (!opaqueGrid[x, y, z]) continue;
                                if (inN && !opaqueGrid[x, y, z - 1])
                                    evalFace(x, y, z, x, y, 4, nPY, mg4, cg4);
                                if (inS && !opaqueGrid[x, y, z + 1])
                                    evalFace(x, y, z, x, y, 5, nNY, mg5, cg5);
                            }
                        float y0 = MzToWy(z + 1), y1 = MzToWy(z);
                        if (inN)
                        {
                            greedyFlush(WX, WY, mg4, cg4, (mat, u, v, w, h, col) =>
                            {
                                float xa = Math.Min(MxToWx(u), MxToWx(u + w)), xb = Math.Max(MxToWx(u), MxToWx(u + w));
                                float za = MyToWz(v), zb = MyToWz(v + h);
                                EmitQuadFlatColor(mat, new Vec3(xb, y1, za), new Vec3(xa, y1, za), new Vec3(xa, y1, zb), new Vec3(xb, y1, zb), nPY, col);
                            });
                        }
                        if (inS)
                        {
                            greedyFlush(WX, WY, mg5, cg5, (mat, u, v, w, h, col) =>
                            {
                                float xa = Math.Min(MxToWx(u), MxToWx(u + w)), xb = Math.Max(MxToWx(u), MxToWx(u + w));
                                float za = MyToWz(v), zb = MyToWz(v + h);
                                EmitQuadFlatColor(mat, new Vec3(xa, y0, za), new Vec3(xb, y0, za), new Vec3(xb, y0, zb), new Vec3(xa, y0, zb), nNY, col);
                            });
                        }
                    }
                }
            }

            // 2. Non-cube, transparent, directional, and detailed 3D Minecraft blocks
            for (int x = 0; x < WX; x++)
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                    {
                        if (opaqueGrid[x, y, z]) continue;
                        var bs = world[x, y, z];
                        string n = bs.Name;
                        if (string.IsNullOrEmpty(n) || n == "minecraft:air" || n == "minecraft:cave_air" || n == "minecraft:void_air" || n == "minecraft:barrier") continue;
                        if (dynBlockKeys.Count > 0 && dynBlockKeys.Contains(_vol.BlockKey(x, y, z))) continue;
                        if (MaterialCatalog.IsAirLike(n)) continue;
                        _curEmissive = WorldLighter.TryGetBlockEmission(bs, out _, out _curEmR, out _curEmG, out _curEmB);

                        float x0 = Math.Min(MxToWx(x), MxToWx(x + 1)), x1 = Math.Max(MxToWx(x), MxToWx(x + 1));
                        float y0 = MzToWy(z + 1), y1 = MzToWy(z);
                        float z0 = MyToWz(y), z1 = MyToWz(y + 1);
                        float xm = (x0 + x1) * 0.5f, ym = (y0 + y1) * 0.5f, zm = (z0 + z1) * 0.5f;
                        int cm = MaterialCatalog.BlockColMat(n);
                        float px = _s / 16.0f;

                        // Dirt Path (15/16 height, skips transparent y=0 row on side texture)
                        if (n == "minecraft:dirt_path")
                        {
                            float zTop = z0 + 15f * px;
                            int mTop = _cat.RegisterMinecraftMat("dirt_path_top_ok", "dirt_path_top", false, false, false, 6, 255, 255, 255, false, 0, null, false);
                            int mSide = _cat.RegisterMinecraftMat("dirt_path_side_ok", "dirt_path_side", false, false, false, 6, 255, 255, 255, false, 0, null, false);
                            int mBot = _cat.RegisterMinecraftMat("dirt_path_bot_ok", "dirt", false, false, false, 6, 255, 255, 255, false, 0, null, false);
                            EmitQuadExactUV(mTop, new Vec3(x0, y0, zTop), new Vec3(x1, y0, zTop), new Vec3(x1, y1, zTop), new Vec3(x0, y1, zTop), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            if (!IsBlockOpaqueAt(world, WX, WY, WZ, x, y - 1, z))
                                EmitQuadExactUV(mBot, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            float sv0 = 1f / 16f;
                            if (!IsBlockOpaqueAt(world, WX, WY, WZ, x + 1, y, z))
                                EmitQuadExactUV(mSide, new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, zTop), new Vec3(x1, y0, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(1, 0, 0));
                            if (!IsBlockOpaqueAt(world, WX, WY, WZ, x - 1, y, z))
                                EmitQuadExactUV(mSide, new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, zTop), new Vec3(x0, y1, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(-1, 0, 0));
                            if (!IsBlockOpaqueAt(world, WX, WY, WZ, x, y, z - 1))
                                EmitQuadExactUV(mSide, new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, zTop), new Vec3(x1, y1, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(0, 1, 0));
                            if (!IsBlockOpaqueAt(world, WX, WY, WZ, x, y, z + 1))
                                EmitQuadExactUV(mSide, new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, zTop), new Vec3(x0, y0, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(0, -1, 0));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, zTop), MatIdx = MaterialCatalog.CMAT_DIRT });
                            continue;
                        }

                        // Extended Piston Base (12px recessed stone base using piston_side rows 4..16, piston_inner front, piston_bottom back)
                        if ((n == "minecraft:piston" || n == "minecraft:sticky_piston") && bs.Extended)
                        {
                            int mInner = _cat.RegisterMinecraftMat("piston_inner", "piston_inner", false, false, false, 17, 255, 255, 255, false, 0, null, false);
                            int mBot   = _cat.RegisterMinecraftMat("piston_bottom", "piston_bottom", false, false, false, 17, 255, 255, 255, false, 0, null, false);
                            int mSide  = _cat.RegisterSubRectMat("piston_ext_side", "piston_side", 0, 4, 16, 12, 17);
                            float pth = 4f * px;
                            string fc = string.IsNullOrEmpty(bs.Facing) ? "up" : bs.Facing;
                            Vec3 bMin, bMax, pDir;
                            int mT = mSide, mB = mSide, mPX = mSide, mNX = mSide, mNY = mSide, mPY = mSide;
                            if (fc == "up")         { bMin = new Vec3(x0, y0, z0);       bMax = new Vec3(x1, y1, z1 - pth); mT = mInner; mB = mBot; pDir = new Vec3(0, 0, 1); }
                            else if (fc == "down")  { bMin = new Vec3(x0, y0, z0 + pth); bMax = new Vec3(x1, y1, z1);       mB = mInner; mT = mBot; pDir = new Vec3(0, 0, -1); }
                            else if (fc == "east")  { bMin = new Vec3(x0, y0, z0);       bMax = new Vec3(x1 - pth, y1, z1); mPX = mInner; mNX = mBot; pDir = new Vec3(1, 0, 0); }
                            else if (fc == "west")  { bMin = new Vec3(x0 + pth, y0, z0); bMax = new Vec3(x1, y1, z1);       mNX = mInner; mPX = mBot; pDir = new Vec3(-1, 0, 0); }
                            else if (fc == "north") { bMin = new Vec3(x0, y0, z0);       bMax = new Vec3(x1, y1 - pth, z1); mPY = mInner; mNY = mBot; pDir = new Vec3(0, 1, 0); }
                            else                    { bMin = new Vec3(x0, y0 + pth, z0); bMax = new Vec3(x1, y1, z1);       mNY = mInner; mPY = mBot; pDir = new Vec3(0, -1, 0); }
                            EmitBox6Oriented(mT, mB, mPX, mNX, mNY, mPY, bMin, bMax, pDir);
                            _extraColBoxes.Add(new ColBox { Min = bMin, Max = bMax, MatIdx = MaterialCatalog.CMAT_ROCK });
                            continue;
                        }

                        // Horizontal Hay Bales (axis=x / axis=z)
                        if (n == "minecraft:hay_block")
                        {
                            int mTop = _cat.RegisterMinecraftMat("hay_top_h", "hay_block_top", false, false, false, 8, 255, 255, 255, false, 0, null, false);
                            int mSideV = _cat.RegisterMinecraftMat("hay_block_side", "hay_block_side", false, false, false, 8, 255, 255, 255, false, 0, null, false);
                            int mSideH = _cat.RegisterRotatedMat("hay_side_h", "hay_block_side", 8, false);
                            if (bs.Axis == "x")
                                EmitBox6(mSideH, mSideH, mTop, mTop, mSideH, mSideH, new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                            else
                                EmitBox6(mSideV, mSideV, mSideH, mSideH, mTop, mTop, new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_FOLIAGE });
                            continue;
                        }

                        // Horizontal Barrels
                        if (n == "minecraft:barrel")
                        {
                            string lidTex = bs.Open ? "barrel_top_open" : "barrel_top";
                            int mLid = _cat.RegisterMinecraftMat(lidTex, lidTex, false, false, false, 21, 255, 255, 255, false, 0, null, false);
                            int mBot = _cat.RegisterMinecraftMat("barrel_bottom", "barrel_bottom", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                            int mSideV = _cat.RegisterMinecraftMat("barrel_side", "barrel_side", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                            int mSideH = _cat.RegisterRotatedMat("barrel_side_h", "barrel_side", 21, false);
                            if (bs.Facing == "east")       EmitBox6(mSideH, mSideH, mLid, mBot, mSideH, mSideH, new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                            else if (bs.Facing == "west")  EmitBox6(mSideH, mSideH, mBot, mLid, mSideH, mSideH, new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                            else if (bs.Facing == "north") EmitBox6(mSideV, mSideV, mSideH, mSideH, mBot, mLid, new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                            else                           EmitBox6(mSideV, mSideV, mSideH, mSideH, mLid, mBot, new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_WOOD });
                            continue;
                        }

                        // Multi-layer Snow
                        if (n == "minecraft:snow")
                        {
                            int curL = Math.Max(1, Math.Min(8, bs.Layers));
                            float h = _s * (curL / 8.0f);
                            int mSnow = _cat.GetFaceMat(bs, 0, false);
                            EmitQuad(mSnow, new Vec3(x0, y0, z0 + h), new Vec3(x1, y0, z0 + h), new Vec3(x1, y1, z0 + h), new Vec3(x0, y1, z0 + h), new Vec3(0, 0, 1));
                            Func<int, int, int, bool> needSide = (nx, ny, nz) => {
                                if (nx < 0 || nx >= WX || ny < 0 || ny >= WY || nz < 0 || nz >= WZ) return true;
                                var nb = world[nx, ny, nz];
                                if (MaterialCatalog.IsFullOpaqueCube(nb)) return false;
                                if (nb.Name == "minecraft:snow" && nb.Layers >= curL) return false;
                                return true;
                            };
                            if (needSide(x + 1, y, z)) EmitQuad(mSnow, new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z0 + h), new Vec3(x1, y0, z0 + h), new Vec3(1, 0, 0));
                            if (needSide(x - 1, y, z)) EmitQuad(mSnow, new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, z0 + h), new Vec3(x0, y1, z0 + h), new Vec3(-1, 0, 0));
                            if (needSide(x, y, z - 1)) EmitQuad(mSnow, new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, z0 + h), new Vec3(x1, y1, z0 + h), new Vec3(0, 1, 0));
                            if (needSide(x, y, z + 1)) EmitQuad(mSnow, new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z0 + h), new Vec3(x0, y0, z0 + h), new Vec3(0, -1, 0));
                            if (curL >= 3) _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z0 + h), MatIdx = MaterialCatalog.CMAT_SNOW });
                            continue;
                        }

                        // Water & Lava fluids (proper falling level>=8 full height, seamless step-walls, waterlogged-aware!)
                        if (n == "minecraft:water" || n == "minecraft:lava")
                        {
                            int mW = _cat.GetFaceMat(bs, 0, false);
                            bool isWater = (n == "minecraft:water");
                            Func<BlockState, bool> isSameFluid = fb => fb.Name == n || (isWater && fb.Waterlogged);
                            Func<int, int, int, float> fluidHeightAt = (fx, fy, fz) =>
                            {
                                if (fx < 0 || fx >= WX || fy < 0 || fy >= WY || fz < 0 || fz >= WZ) return 0f;
                                var fb = world[fx, fy, fz];
                                if (!isSameFluid(fb)) return -1f;
                                if ((fy + 1 < WY && isSameFluid(world[fx, fy + 1, fz])) || (fb.Name == n && (fb.Level & 8) != 0)) return _s;
                                if (fb.Name != n) return _s * (8.0f / 9.0f); // waterlogged block
                                return _s * Math.Max(0.14f, (8.0f - (fb.Level & 7)) / 9.0f);
                            };
                            bool fluidAbove = (y + 1 < WY && isSameFluid(world[x, y + 1, z]));
                            float wh = fluidHeightAt(x, y, z);
                            if (!fluidAbove)
                                EmitQuad(mW, new Vec3(x0, y0, z0 + wh), new Vec3(x1, y0, z0 + wh), new Vec3(x1, y1, z0 + wh), new Vec3(x0, y1, z0 + wh), new Vec3(0, 0, 1));
                            if (y > 0 && !isSameFluid(world[x, y - 1, z]) && !MaterialCatalog.IsFullOpaqueCube(world[x, y - 1, z]))
                                EmitQuad(mW, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), new Vec3(0, 0, -1));
                            Action<int, int, int, Vec3, Vec3, Vec3> emitFluidSide = (nx, ny, nz, p0, p1, norm) =>
                            {
                                if (nx < 0 || nx >= WX || ny < 0 || ny >= WY || nz < 0 || nz >= WZ) return;
                                var nb = world[nx, ny, nz];
                                if (MaterialCatalog.IsFullOpaqueCube(nb)) return;
                                float nbH = isSameFluid(nb) ? fluidHeightAt(nx, ny, nz) : 0f;
                                if (nbH >= wh - 0.05f) return;
                                float zb = z0 + nbH, zt = z0 + wh;
                                EmitQuad(mW, new Vec3(p0.X, p0.Y, zb), new Vec3(p1.X, p1.Y, zb), new Vec3(p1.X, p1.Y, zt), new Vec3(p0.X, p0.Y, zt), norm);
                            };
                            int dxE = _cfg.MirrorX ? -1 : 1;
                            emitFluidSide(x + dxE, y, z, new Vec3(x1, y0, 0), new Vec3(x1, y1, 0), new Vec3(1, 0, 0));
                            emitFluidSide(x - dxE, y, z, new Vec3(x0, y1, 0), new Vec3(x0, y0, 0), new Vec3(-1, 0, 0));
                            emitFluidSide(x, y, z - 1,   new Vec3(x1, y1, 0), new Vec3(x0, y1, 0), new Vec3(0, 1, 0));
                            emitFluidSide(x, y, z + 1,   new Vec3(x0, y0, 0), new Vec3(x1, y0, 0), new Vec3(0, -1, 0));
                            continue;
                        }

                        // Glass / Ice / Slime / Honey / Beacon
                        if (MaterialCatalog.IsGlassOrIce(n) && !MaterialCatalog.IsPaneOrBars(n))
                        {
                            Func<int, int, int, bool> sameOrOpaque = (nx, ny, nz) => {
                                if (nx < 0 || nx >= WX || ny < 0 || ny >= WY || nz < 0 || nz >= WZ) return false;
                                return world[nx, ny, nz].Name == n || MaterialCatalog.IsFullOpaqueCube(world[nx, ny, nz]);
                            };
                            int m0 = _cat.GetFaceMat(bs, 0, false), m1 = _cat.GetFaceMat(bs, 1, false), m2 = _cat.GetFaceMat(bs, 2, false);
                            if (!sameOrOpaque(x, y + 1, z)) EmitQuad(m0, new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1), new Vec3(0, 0, 1));
                            if (!sameOrOpaque(x, y - 1, z)) EmitQuad(m1, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), new Vec3(0, 0, -1));
                            if (!sameOrOpaque(x + 1, y, z)) EmitQuad(m2, new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), new Vec3(1, 0, 0));
                            if (!sameOrOpaque(x - 1, y, z)) EmitQuad(m2, new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, z1), new Vec3(x0, y1, z1), new Vec3(-1, 0, 0));
                            if (!sameOrOpaque(x, y, z - 1)) EmitQuad(m2, new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), new Vec3(0, 1, 0));
                            if (!sameOrOpaque(x, y, z + 1)) EmitQuad(m2, new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1), new Vec3(0, -1, 0));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = cm });
                            continue;
                        }

                        // Slabs
                        if (MaterialCatalog.IsSlab(n))
                        {
                            float sz0 = (bs.Type == "top") ? zm : z0;
                            float sz1 = (bs.Type == "top") ? z1 : zm;
                            int mt = _cat.GetFaceMat(bs, 0, false), mb = _cat.GetFaceMat(bs, 1, false), ms = _cat.GetFaceMat(bs, 2, false);
                            EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, y0, sz0), new Vec3(x1, y1, sz1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, sz0), Max = new Vec3(x1, y1, sz1), MatIdx = cm });
                            continue;
                        }

                        // Stairs (ALL 5 shapes: straight, outer_left, outer_right, inner_left, inner_right, top & bottom, with per-face top/bottom/side textures!)
                        if (MaterialCatalog.IsStairs(n))
                        {
                            int mt = _cat.GetFaceMat(bs, 0, false);
                            int mb = _cat.GetFaceMat(bs, 1, false);
                            int ms = _cat.GetFaceMat(bs, 2, false);
                            bool top = (bs.Half == "top");
                            float bz0 = top ? zm : z0, bz1 = top ? z1 : zm;
                            float sz0 = top ? z0 : zm, sz1 = top ? zm : z1;
                            EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, y0, bz0), new Vec3(x1, y1, bz1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, bz0), Max = new Vec3(x1, y1, bz1), MatIdx = cm });

                            bool qNE = false, qNW = false, qSE = false, qSW = false;
                            string sh = bs.Shape ?? "straight";
                            string fc = bs.Facing ?? "north";
                            if (fc == "north") { qNE = true; qNW = true; if (sh == "outer_left") qNE = false; else if (sh == "outer_right") qNW = false; else if (sh == "inner_left") qSW = true; else if (sh == "inner_right") qSE = true; }
                            else if (fc == "south") { qSE = true; qSW = true; if (sh == "outer_left") qSW = false; else if (sh == "outer_right") qSE = false; else if (sh == "inner_left") qNE = true; else if (sh == "inner_right") qNW = true; }
                            else if (fc == "east") { qNE = true; qSE = true; if (sh == "outer_left") qSE = false; else if (sh == "outer_right") qNE = false; else if (sh == "inner_left") qNW = true; else if (sh == "inner_right") qSW = true; }
                            else { qNW = true; qSW = true; if (sh == "outer_left") qNW = false; else if (sh == "outer_right") qSW = false; else if (sh == "inner_left") qSE = true; else if (sh == "inner_right") qNE = true; }

                            if (qNE && qNW && !qSE && !qSW) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, ym, sz0), new Vec3(x1, y1, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym, sz0), Max = new Vec3(x1, y1, sz1), MatIdx = cm }); }
                            else if (qSE && qSW && !qNE && !qNW) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, y0, sz0), new Vec3(x1, ym, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, sz0), Max = new Vec3(x1, ym, sz1), MatIdx = cm }); }
                            else if (qNE && qSE && !qNW && !qSW) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(xm, y0, sz0), new Vec3(x1, y1, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, y0, sz0), Max = new Vec3(x1, y1, sz1), MatIdx = cm }); }
                            else if (qNW && qSW && !qNE && !qSE) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, y0, sz0), new Vec3(xm, y1, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, sz0), Max = new Vec3(xm, y1, sz1), MatIdx = cm }); }
                            else
                            {
                                if (qNE) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(xm, ym, sz0), new Vec3(x1, y1, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, ym, sz0), Max = new Vec3(x1, y1, sz1), MatIdx = cm }); }
                                if (qNW) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, ym, sz0), new Vec3(xm, y1, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym, sz0), Max = new Vec3(xm, y1, sz1), MatIdx = cm }); }
                                if (qSE) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(xm, y0, sz0), new Vec3(x1, ym, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, y0, sz0), Max = new Vec3(x1, ym, sz1), MatIdx = cm }); }
                                if (qSW) { EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, y0, sz0), new Vec3(xm, ym, sz1)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, sz0), Max = new Vec3(xm, ym, sz1), MatIdx = cm }); }
                            }
                            continue;
                        }

                        // Walls
                        if (MaterialCatalog.IsWall(n))
                        {
                            int m = _cat.GetFaceMat(bs, 2, false);
                            bool hasE = (bs.WallE == "low" || bs.WallE == "tall"), hasW = (bs.WallW == "low" || bs.WallW == "tall");
                            bool hasN = (bs.WallN == "low" || bs.WallN == "tall"), hasS = (bs.WallS == "low" || bs.WallS == "tall");
                            bool straightEW = hasE && hasW && !hasN && !hasS, straightNS = hasN && hasS && !hasE && !hasW;
                            if (bs.FaceUp || (!straightEW && !straightNS))
                            {
                                EmitBox(m, new Vec3(xm - 4*px, ym - 4*px, z0), new Vec3(xm + 4*px, ym + 4*px, z1));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 4*px, ym - 4*px, z0), Max = new Vec3(xm + 4*px, ym + 4*px, z1), MatIdx = cm });
                            }
                            if (hasE) { float hz = (bs.WallE == "tall") ? z1 : (z0 + 14*px); EmitBox(m, new Vec3(xm, ym - 3*px, z0), new Vec3(x1, ym + 3*px, hz)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, ym - 3*px, z0), Max = new Vec3(x1, ym + 3*px, hz), MatIdx = cm }); }
                            if (hasW) { float hz = (bs.WallW == "tall") ? z1 : (z0 + 14*px); EmitBox(m, new Vec3(x0, ym - 3*px, z0), new Vec3(xm, ym + 3*px, hz)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - 3*px, z0), Max = new Vec3(xm, ym + 3*px, hz), MatIdx = cm }); }
                            if (hasN) { float hz = (bs.WallN == "tall") ? z1 : (z0 + 14*px); EmitBox(m, new Vec3(xm - 3*px, ym, z0), new Vec3(xm + 3*px, y1, hz)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 3*px, ym, z0), Max = new Vec3(xm + 3*px, y1, hz), MatIdx = cm }); }
                            if (hasS) { float hz = (bs.WallS == "tall") ? z1 : (z0 + 14*px); EmitBox(m, new Vec3(xm - 3*px, y0, z0), new Vec3(xm + 3*px, ym, hz)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 3*px, y0, z0), Max = new Vec3(xm + 3*px, ym, hz), MatIdx = cm }); }
                            continue;
                        }

                        // Fences
                        if (MaterialCatalog.IsFence(n))
                        {
                            int m = _cat.GetFaceMat(bs, 2, false);
                            EmitBox(m, new Vec3(xm - 2*px, ym - 2*px, z0), new Vec3(xm + 2*px, ym + 2*px, z1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2*px, ym - 2*px, z0), Max = new Vec3(xm + 2*px, ym + 2*px, z1), MatIdx = cm });
                            if (bs.FaceE) { EmitBox(m, new Vec3(xm, ym - px, z0 + 6*px), new Vec3(x1, ym + px, z0 + 9*px)); EmitBox(m, new Vec3(xm, ym - px, z0 + 12*px), new Vec3(x1, ym + px, z0 + 15*px)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, ym - 1.5f*px, z0), Max = new Vec3(x1, ym + 1.5f*px, z1), MatIdx = cm }); }
                            if (bs.FaceW) { EmitBox(m, new Vec3(x0, ym - px, z0 + 6*px), new Vec3(xm, ym + px, z0 + 9*px)); EmitBox(m, new Vec3(x0, ym - px, z0 + 12*px), new Vec3(xm, ym + px, z0 + 15*px)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - 1.5f*px, z0), Max = new Vec3(xm, ym + 1.5f*px, z1), MatIdx = cm }); }
                            if (bs.FaceN) { EmitBox(m, new Vec3(xm - px, ym, z0 + 6*px), new Vec3(xm + px, y1, z0 + 9*px)); EmitBox(m, new Vec3(xm - px, ym, z0 + 12*px), new Vec3(xm + px, y1, z0 + 15*px)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 1.5f*px, ym, z0), Max = new Vec3(xm + 1.5f*px, y1, z1), MatIdx = cm }); }
                            if (bs.FaceS) { EmitBox(m, new Vec3(xm - px, y0, z0 + 6*px), new Vec3(xm + px, ym, z0 + 9*px)); EmitBox(m, new Vec3(xm - px, y0, z0 + 12*px), new Vec3(xm + px, ym, z0 + 15*px)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 1.5f*px, y0, z0), Max = new Vec3(xm + 1.5f*px, ym, z1), MatIdx = cm }); }
                            continue;
                        }

                        // Iron Bars (TRUE 3D 2px-thick extruded voxel bars on small maps, or crisp 2px alpha-cutout panels on large maps!)
                        if (n == "minecraft:iron_bars")
                        {
                            bool ce = bs.FaceE, cw = bs.FaceW, cn = bs.FaceN, cs2 = bs.FaceS;
                            if (compactIronBars)
                            {
                                int mBarCut = _cat.RegisterMinecraftMat("iron_bars_cut", "iron_bars", false, true, true, 13, 255, 255, 255, false, 0, null, false);
                                float py0 = ym - px, py1 = ym + px, px0 = xm - px, px1 = xm + px;
                                if (!ce && !cw && !cn && !cs2)
                                {
                                    EmitBoxExactUV(mBarCut, new Vec3(px0, py0, z0), new Vec3(px1, py1, z1), 7f/16f, 0, 9f/16f, 1, 7f/16f, 7f/16f, 9f/16f, 9f/16f, 7f/16f, 7f/16f, 9f/16f, 9f/16f);
                                    _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 1.5f*px, ym - 1.5f*px, z0), Max = new Vec3(xm + 1.5f*px, ym + 1.5f*px, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                                    continue;
                                }
                                if (ce && cw && !cn && !cs2)
                                {
                                    EmitQuadExactUV(mBarCut, new Vec3(x0, py0, z0), new Vec3(x1, py0, z0), new Vec3(x1, py0, z1), new Vec3(x0, py0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mBarCut, new Vec3(x1, py1, z0), new Vec3(x0, py1, z0), new Vec3(x0, py1, z1), new Vec3(x1, py1, z1), 1, 1, 0, 1, 0, 0, 1, 0, new Vec3(0, 1, 0));
                                    _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - 2f, z0), Max = new Vec3(x1, ym + 2f, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                                    continue;
                                }
                                if (cn && cs2 && !ce && !cw)
                                {
                                    EmitQuadExactUV(mBarCut, new Vec3(px1, y0, z0), new Vec3(px1, y1, z0), new Vec3(px1, y1, z1), new Vec3(px1, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mBarCut, new Vec3(px0, y1, z0), new Vec3(px0, y0, z0), new Vec3(px0, y0, z1), new Vec3(px0, y1, z1), 1, 1, 0, 1, 0, 0, 1, 0, new Vec3(-1, 0, 0));
                                    _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, y0, z0), Max = new Vec3(xm + 2f, y1, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                                    continue;
                                }
                                if (ce) { EmitQuadExactUV(mBarCut, new Vec3(xm, py0, z0), new Vec3(x1, py0, z0), new Vec3(x1, py0, z1), new Vec3(xm, py0, z1), 0.5f, 1, 1, 1, 1, 0, 0.5f, 0, new Vec3(0, -1, 0)); EmitQuadExactUV(mBarCut, new Vec3(x1, py1, z0), new Vec3(xm, py1, z0), new Vec3(xm, py1, z1), new Vec3(x1, py1, z1), 1, 1, 0.5f, 1, 0.5f, 0, 1, 0, new Vec3(0, 1, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, ym - 2f, z0), Max = new Vec3(x1, ym + 2f, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                                if (cw) { EmitQuadExactUV(mBarCut, new Vec3(x0, py0, z0), new Vec3(xm, py0, z0), new Vec3(xm, py0, z1), new Vec3(x0, py0, z1), 0, 1, 0.5f, 1, 0.5f, 0, 0, 0, new Vec3(0, -1, 0)); EmitQuadExactUV(mBarCut, new Vec3(xm, py1, z0), new Vec3(x0, py1, z0), new Vec3(x0, py1, z1), new Vec3(xm, py1, z1), 0.5f, 1, 0, 1, 0, 0, 0.5f, 0, new Vec3(0, 1, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - 2f, z0), Max = new Vec3(xm, ym + 2f, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                                if (cn) { EmitQuadExactUV(mBarCut, new Vec3(px1, ym, z0), new Vec3(px1, y1, z0), new Vec3(px1, y1, z1), new Vec3(px1, ym, z1), 0.5f, 1, 1, 1, 1, 0, 0.5f, 0, new Vec3(1, 0, 0)); EmitQuadExactUV(mBarCut, new Vec3(px0, y1, z0), new Vec3(px0, ym, z0), new Vec3(px0, ym, z1), new Vec3(px0, y1, z1), 1, 1, 0.5f, 1, 0.5f, 0, 1, 0, new Vec3(-1, 0, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, ym, z0), Max = new Vec3(xm + 2f, y1, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                                if (cs2) { EmitQuadExactUV(mBarCut, new Vec3(px1, y0, z0), new Vec3(px1, ym, z0), new Vec3(px1, ym, z1), new Vec3(px1, y0, z1), 0, 1, 0.5f, 1, 0.5f, 0, 0, 0, new Vec3(1, 0, 0)); EmitQuadExactUV(mBarCut, new Vec3(px0, ym, z0), new Vec3(px0, y0, z0), new Vec3(px0, y0, z1), new Vec3(px0, ym, z1), 0.5f, 1, 0, 1, 0, 0, 0.5f, 0, new Vec3(-1, 0, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, y0, z0), Max = new Vec3(xm + 2f, ym, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                                continue;
                            }
                            int mBar = _cat.RegisterMinecraftMat("iron_bars_3d", "iron_bars", false, false, true, 13, 255, 255, 255, false, 0, null, false);
                            Action<float, float, float, float, float, float, float, float> emitStrutX = (ax0, ax1, az0, az1, u0, v0, u1, v1) =>
                                EmitBoxExactUV(mBar, new Vec3(ax0, ym - px, az0), new Vec3(ax1, ym + px, az1), u0, v0, u1, v1, u0, v0, u1, v1, u0, v0, u1, v1);
                            Action<float, float, float, float, float, float, float, float> emitStrutY = (ay0, ay1, az0, az1, u0, v0, u1, v1) =>
                            {
                                float bx0 = xm - px, bx1 = xm + px;
                                EmitQuadExactUV(mBar, new Vec3(bx0, ay0, az1), new Vec3(bx1, ay0, az1), new Vec3(bx1, ay1, az1), new Vec3(bx0, ay1, az1), u0, v0, u0, v1, u1, v1, u1, v0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(mBar, new Vec3(bx0, ay1, az0), new Vec3(bx1, ay1, az0), new Vec3(bx1, ay0, az0), new Vec3(bx0, ay0, az0), u1, v0, u1, v1, u0, v1, u0, v0, new Vec3(0, 0, -1));
                                EmitQuadExactUV(mBar, new Vec3(bx1, ay0, az0), new Vec3(bx1, ay1, az0), new Vec3(bx1, ay1, az1), new Vec3(bx1, ay0, az1), u0, v1, u1, v1, u1, v0, u0, v0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(mBar, new Vec3(bx0, ay1, az0), new Vec3(bx0, ay0, az0), new Vec3(bx0, ay0, az1), new Vec3(bx0, ay1, az1), u0, v1, u1, v1, u1, v0, u0, v0, new Vec3(-1, 0, 0));
                                float eu1 = u0 + 2f / 16f;
                                EmitQuadExactUV(mBar, new Vec3(bx0, ay0, az0), new Vec3(bx1, ay0, az0), new Vec3(bx1, ay0, az1), new Vec3(bx0, ay0, az1), u0, v1, eu1, v1, eu1, v0, u0, v0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mBar, new Vec3(bx1, ay1, az0), new Vec3(bx0, ay1, az0), new Vec3(bx0, ay1, az1), new Vec3(bx1, ay1, az1), u0, v1, eu1, v1, eu1, v0, u0, v0, new Vec3(0, 1, 0));
                            };
                            EmitBoxExactUV(mBar, new Vec3(xm - px, ym - px, z0), new Vec3(xm + px, ym + px, z1), 7f/16f, 0, 9f/16f, 1, 7f/16f, 7f/16f, 9f/16f, 9f/16f, 7f/16f, 7f/16f, 9f/16f, 9f/16f);
                            if (!ce && !cw && !cn && !cs2)
                            {
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 1.5f*px, ym - 1.5f*px, z0), Max = new Vec3(xm + 1.5f*px, ym + 1.5f*px, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                                continue;
                            }
                            if (ce) { EmitBoxExactUV(mBar, new Vec3(x0 + 12*px, ym - px, z0), new Vec3(x0 + 14*px, ym + px, z1), 12f/16f, 0, 14f/16f, 1, 12f/16f, 7f/16f, 14f/16f, 9f/16f, 12f/16f, 7f/16f, 14f/16f, 9f/16f); emitStrutX(x0 + 9*px, x0 + 12*px, z0 + 2*px, z0 + 4*px, 9f/16f, 12f/16f, 12f/16f, 14f/16f); emitStrutX(x0 + 14*px, x1, z0 + 7*px, z0 + 9*px, 14f/16f, 7f/16f, 16f/16f, 9f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, ym - 2f, z0), Max = new Vec3(x1, ym + 2f, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                            if (cw) { EmitBoxExactUV(mBar, new Vec3(x0 + 2*px, ym - px, z0), new Vec3(x0 + 4*px, ym + px, z1), 2f/16f, 0, 4f/16f, 1, 2f/16f, 7f/16f, 4f/16f, 9f/16f, 2f/16f, 7f/16f, 4f/16f, 9f/16f); emitStrutX(x0 + 4*px, x0 + 7*px, z0 + 12*px, z0 + 14*px, 4f/16f, 2f/16f, 7f/16f, 4f/16f); emitStrutX(x0, x0 + 2*px, z0 + 7*px, z0 + 9*px, 0f, 7f/16f, 2f/16f, 9f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - 2f, z0), Max = new Vec3(xm, ym + 2f, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                            if (cn) { EmitBoxExactUV(mBar, new Vec3(xm - px, y0 + 12*px, z0), new Vec3(xm + px, y0 + 14*px, z1), 12f/16f, 0, 14f/16f, 1, 12f/16f, 7f/16f, 14f/16f, 9f/16f, 12f/16f, 7f/16f, 14f/16f, 9f/16f); emitStrutY(y0 + 9*px, y0 + 12*px, z0 + 2*px, z0 + 4*px, 9f/16f, 12f/16f, 12f/16f, 14f/16f); emitStrutY(y0 + 14*px, y1, z0 + 7*px, z0 + 9*px, 14f/16f, 7f/16f, 16f/16f, 9f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, ym, z0), Max = new Vec3(xm + 2f, y1, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                            if (cs2) { EmitBoxExactUV(mBar, new Vec3(xm - px, y0 + 2*px, z0), new Vec3(xm + px, y0 + 4*px, z1), 2f/16f, 0, 4f/16f, 1, 2f/16f, 7f/16f, 4f/16f, 9f/16f, 2f/16f, 7f/16f, 4f/16f, 9f/16f); emitStrutY(y0 + 4*px, y0 + 7*px, z0 + 12*px, z0 + 14*px, 4f/16f, 2f/16f, 7f/16f, 4f/16f); emitStrutY(y0, y0 + 2*px, z0 + 7*px, z0 + 9*px, 0f, 7f/16f, 2f/16f, 9f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, y0, z0), Max = new Vec3(xm + 2f, ym, z1), MatIdx = MaterialCatalog.CMAT_METAL }); }
                            continue;
                        }

                        // Glass Panes (TRUE 3D 2px-thick glass panes with non-reversed UVs, merged straight spans, and outer end-caps next to iron bars/non-opaque blocks!)
                        if (MaterialCatalog.IsPaneOrBars(n))
                        {
                            int mFace = _cat.GetFaceMat(bs, 2, false);
                            int mRim = _cat.GetFaceMat(bs, 5, false);
                            bool ce = bs.FaceE, cw = bs.FaceW, cn = bs.FaceN, cs2 = bs.FaceS;
                            bool paneAbove = (y + 1 < WY) && world[x, y + 1, z].Name == n;
                            bool paneBelow = (y - 1 >= 0) && world[x, y - 1, z].Name == n;
                            Func<int, int, int, bool> needsEndCap = (nx, ny, nz) =>
                            {
                                if (nx < 0 || nx >= WX || nz < 0 || nz >= WZ) return true;
                                BlockState nb = world[nx, ny, nz];
                                if (nb.Name == n) return false;
                                if (MaterialCatalog.IsFullOpaqueCube(nb)) return false;
                                return true;
                            };
                            int dxE = _cfg.MirrorX ? -1 : 1;
                            bool capE = ce && needsEndCap(x + dxE, y, z);
                            bool capW = cw && needsEndCap(x - dxE, y, z);
                            bool capN = cn && needsEndCap(x, y, z - 1);
                            bool capS = cs2 && needsEndCap(x, y, z + 1);
                            float py0 = ym - px, py1 = ym + px, px0 = xm - px, px1 = xm + px;
                            if (!ce && !cw && !cn && !cs2)
                            {
                                EmitQuadExactUV(mRim, new Vec3(px1, py0, z0), new Vec3(px1, py1, z0), new Vec3(px1, py1, z1), new Vec3(px1, py0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(mRim, new Vec3(px0, py1, z0), new Vec3(px0, py0, z0), new Vec3(px0, py0, z1), new Vec3(px0, py1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(mRim, new Vec3(px0, py0, z0), new Vec3(px1, py0, z0), new Vec3(px1, py0, z1), new Vec3(px0, py0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mRim, new Vec3(px1, py1, z0), new Vec3(px0, py1, z0), new Vec3(px0, py1, z1), new Vec3(px1, py1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 1, 0));
                                if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(px0, py0, z1), new Vec3(px1, py0, z1), new Vec3(px1, py1, z1), new Vec3(px0, py1, z1), 7f/16f, 9f/16f, 9f/16f, 9f/16f, 9f/16f, 7f/16f, 7f/16f, 7f/16f, new Vec3(0, 0, 1));
                                if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(px0, py1, z0), new Vec3(px1, py1, z0), new Vec3(px1, py0, z0), new Vec3(px0, py0, z0), 7f/16f, 9f/16f, 9f/16f, 9f/16f, 9f/16f, 7f/16f, 7f/16f, 7f/16f, new Vec3(0, 0, -1));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 1.5f*px, ym - 1.5f*px, z0), Max = new Vec3(xm + 1.5f*px, ym + 1.5f*px, z1), MatIdx = cm });
                                continue;
                            }
                            bool hasNS = cn || cs2;
                            bool hasEW = ce || cw;
                            // Straight EW span with no NS intersection: emit ONE seamless full-width quad per side!
                            if (ce && cw && !hasNS)
                            {
                                EmitQuadExactUV(mFace, new Vec3(x0, py0, z0), new Vec3(x1, py0, z0), new Vec3(x1, py0, z1), new Vec3(x0, py0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mFace, new Vec3(x1, py1, z0), new Vec3(x0, py1, z0), new Vec3(x0, py1, z1), new Vec3(x1, py1, z1), 1, 1, 0, 1, 0, 0, 1, 0, new Vec3(0, 1, 0));
                                if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(x0, py0, z1), new Vec3(x1, py0, z1), new Vec3(x1, py1, z1), new Vec3(x0, py1, z1), 7f/16f, 1, 7f/16f, 0, 9f/16f, 0, 9f/16f, 1, new Vec3(0, 0, 1));
                                if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(x0, py1, z0), new Vec3(x1, py1, z0), new Vec3(x1, py0, z0), new Vec3(x0, py0, z0), 7f/16f, 1, 7f/16f, 0, 9f/16f, 0, 9f/16f, 1, new Vec3(0, 0, -1));
                                if (capE) EmitQuadExactUV(mRim, new Vec3(x1, py0, z0), new Vec3(x1, py1, z0), new Vec3(x1, py1, z1), new Vec3(x1, py0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(1, 0, 0));
                                if (capW) EmitQuadExactUV(mRim, new Vec3(x0, py1, z0), new Vec3(x0, py0, z0), new Vec3(x0, py0, z1), new Vec3(x0, py1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(-1, 0, 0));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - 2f, z0), Max = new Vec3(x1, ym + 2f, z1), MatIdx = cm });
                                continue;
                            }
                            // Straight NS span with no EW intersection: emit ONE seamless full-width quad per side!
                            if (cn && cs2 && !hasEW)
                            {
                                EmitQuadExactUV(mFace, new Vec3(px1, y0, z0), new Vec3(px1, y1, z0), new Vec3(px1, y1, z1), new Vec3(px1, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(mFace, new Vec3(px0, y1, z0), new Vec3(px0, y0, z0), new Vec3(px0, y0, z1), new Vec3(px0, y1, z1), 1, 1, 0, 1, 0, 0, 1, 0, new Vec3(-1, 0, 0));
                                if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(px0, y0, z1), new Vec3(px1, y0, z1), new Vec3(px1, y1, z1), new Vec3(px0, y1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 0, 1));
                                if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(px0, y1, z0), new Vec3(px1, y1, z0), new Vec3(px1, y0, z0), new Vec3(px0, y0, z0), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 0, -1));
                                if (capN) EmitQuadExactUV(mRim, new Vec3(px1, y1, z0), new Vec3(px0, y1, z0), new Vec3(px0, y1, z1), new Vec3(px1, y1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 1, 0));
                                if (capS) EmitQuadExactUV(mRim, new Vec3(px0, y0, z0), new Vec3(px1, y0, z0), new Vec3(px1, y0, z1), new Vec3(px0, y0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, -1, 0));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, y0, z0), Max = new Vec3(xm + 2f, y1, z1), MatIdx = cm });
                                continue;
                            }
                            // Corner / T-junction / single-arm pane: stop arms cleanly at center 2x2 post so panes never cross each other!
                            if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(px0, py0, z1), new Vec3(px1, py0, z1), new Vec3(px1, py1, z1), new Vec3(px0, py1, z1), 7f/16f, 9f/16f, 9f/16f, 9f/16f, 9f/16f, 7f/16f, 7f/16f, 7f/16f, new Vec3(0, 0, 1));
                            if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(px0, py1, z0), new Vec3(px1, py1, z0), new Vec3(px1, py0, z0), new Vec3(px0, py0, z0), 7f/16f, 9f/16f, 9f/16f, 9f/16f, 9f/16f, 7f/16f, 7f/16f, 7f/16f, new Vec3(0, 0, -1));
                            if (!ce) EmitQuadExactUV(mRim, new Vec3(px1, py0, z0), new Vec3(px1, py1, z0), new Vec3(px1, py1, z1), new Vec3(px1, py0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(1, 0, 0));
                            if (!cw) EmitQuadExactUV(mRim, new Vec3(px0, py1, z0), new Vec3(px0, py0, z0), new Vec3(px0, py0, z1), new Vec3(px0, py1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(-1, 0, 0));
                            if (!cs2) EmitQuadExactUV(mRim, new Vec3(px0, py0, z0), new Vec3(px1, py0, z0), new Vec3(px1, py0, z1), new Vec3(px0, py0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, -1, 0));
                            if (!cn) EmitQuadExactUV(mRim, new Vec3(px1, py1, z0), new Vec3(px0, py1, z0), new Vec3(px0, py1, z1), new Vec3(px1, py1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 1, 0));
                            if (ce)
                            {
                                EmitQuadExactUV(mFace, new Vec3(px1, py0, z0), new Vec3(x1, py0, z0), new Vec3(x1, py0, z1), new Vec3(px1, py0, z1), 9f/16f, 1, 1, 1, 1, 0, 9f/16f, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mFace, new Vec3(x1, py1, z0), new Vec3(px1, py1, z0), new Vec3(px1, py1, z1), new Vec3(x1, py1, z1), 1, 1, 9f/16f, 1, 9f/16f, 0, 1, 0, new Vec3(0, 1, 0));
                                if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(px1, py0, z1), new Vec3(x1, py0, z1), new Vec3(x1, py1, z1), new Vec3(px1, py1, z1), 7f/16f, 1, 7f/16f, 9f/16f, 9f/16f, 9f/16f, 9f/16f, 1, new Vec3(0, 0, 1));
                                if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(px1, py1, z0), new Vec3(x1, py1, z0), new Vec3(x1, py0, z0), new Vec3(px1, py0, z0), 7f/16f, 1, 7f/16f, 9f/16f, 9f/16f, 9f/16f, 9f/16f, 1, new Vec3(0, 0, -1));
                                if (capE) EmitQuadExactUV(mRim, new Vec3(x1, py0, z0), new Vec3(x1, py1, z0), new Vec3(x1, py1, z1), new Vec3(x1, py0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(1, 0, 0));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm, ym - 2f, z0), Max = new Vec3(x1, ym + 2f, z1), MatIdx = cm });
                            }
                            if (cw)
                            {
                                EmitQuadExactUV(mFace, new Vec3(x0, py0, z0), new Vec3(px0, py0, z0), new Vec3(px0, py0, z1), new Vec3(x0, py0, z1), 0, 1, 7f/16f, 1, 7f/16f, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mFace, new Vec3(px0, py1, z0), new Vec3(x0, py1, z0), new Vec3(x0, py1, z1), new Vec3(px0, py1, z1), 7f/16f, 1, 0, 1, 0, 0, 7f/16f, 0, new Vec3(0, 1, 0));
                                if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(x0, py0, z1), new Vec3(px0, py0, z1), new Vec3(px0, py1, z1), new Vec3(x0, py1, z1), 7f/16f, 7f/16f, 7f/16f, 0, 9f/16f, 0, 9f/16f, 7f/16f, new Vec3(0, 0, 1));
                                if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(x0, py1, z0), new Vec3(px0, py1, z0), new Vec3(px0, py0, z0), new Vec3(x0, py0, z0), 7f/16f, 7f/16f, 7f/16f, 0, 9f/16f, 0, 9f/16f, 7f/16f, new Vec3(0, 0, -1));
                                if (capW) EmitQuadExactUV(mRim, new Vec3(x0, py1, z0), new Vec3(x0, py0, z0), new Vec3(x0, py0, z1), new Vec3(x0, py1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(-1, 0, 0));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - 2f, z0), Max = new Vec3(xm, ym + 2f, z1), MatIdx = cm });
                            }
                            if (cn)
                            {
                                EmitQuadExactUV(mFace, new Vec3(px1, py1, z0), new Vec3(px1, y1, z0), new Vec3(px1, y1, z1), new Vec3(px1, py1, z1), 9f/16f, 1, 1, 1, 1, 0, 9f/16f, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(mFace, new Vec3(px0, y1, z0), new Vec3(px0, py1, z0), new Vec3(px0, py1, z1), new Vec3(px0, y1, z1), 1, 1, 9f/16f, 1, 9f/16f, 0, 1, 0, new Vec3(-1, 0, 0));
                                if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(px0, py1, z1), new Vec3(px1, py1, z1), new Vec3(px1, y1, z1), new Vec3(px0, y1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 9f/16f, 7f/16f, 9f/16f, new Vec3(0, 0, 1));
                                if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(px0, y1, z0), new Vec3(px1, y1, z0), new Vec3(px1, py1, z0), new Vec3(px0, py1, z0), 7f/16f, 1, 9f/16f, 1, 9f/16f, 9f/16f, 7f/16f, 9f/16f, new Vec3(0, 0, -1));
                                if (capN) EmitQuadExactUV(mRim, new Vec3(px1, y1, z0), new Vec3(px0, y1, z0), new Vec3(px0, y1, z1), new Vec3(px1, y1, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 1, 0));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, ym, z0), Max = new Vec3(xm + 2f, y1, z1), MatIdx = cm });
                            }
                            if (cs2)
                            {
                                EmitQuadExactUV(mFace, new Vec3(px1, y0, z0), new Vec3(px1, py0, z0), new Vec3(px1, py0, z1), new Vec3(px1, y0, z1), 0, 1, 7f/16f, 1, 7f/16f, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(mFace, new Vec3(px0, py0, z0), new Vec3(px0, y0, z0), new Vec3(px0, y0, z1), new Vec3(px0, py0, z1), 7f/16f, 1, 0, 1, 0, 0, 7f/16f, 0, new Vec3(-1, 0, 0));
                                if (!paneAbove) EmitQuadExactUV(mRim, new Vec3(px0, y0, z1), new Vec3(px1, y0, z1), new Vec3(px1, py0, z1), new Vec3(px0, py0, z1), 7f/16f, 7f/16f, 9f/16f, 7f/16f, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 0, 1));
                                if (!paneBelow) EmitQuadExactUV(mRim, new Vec3(px0, py0, z0), new Vec3(px1, py0, z0), new Vec3(px1, y0, z0), new Vec3(px0, y0, z0), 7f/16f, 7f/16f, 9f/16f, 7f/16f, 9f/16f, 0, 7f/16f, 0, new Vec3(0, 0, -1));
                                if (capS) EmitQuadExactUV(mRim, new Vec3(px0, y0, z0), new Vec3(px1, y0, z0), new Vec3(px1, y0, z1), new Vec3(px0, y0, z1), 7f/16f, 1, 9f/16f, 1, 9f/16f, 0, 7f/16f, 0, new Vec3(0, -1, 0));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2f, y0, z0), Max = new Vec3(xm + 2f, ym, z1), MatIdx = cm });
                            }
                            continue;
                        }

                        // Rails
                        if (MaterialCatalog.IsRail(n))
                        {
                            int m = _cat.GetFaceMat(bs, 0, false);
                            float rz = z0 + 1.2f;
                            string sh = bs.Shape ?? "north_south";
                            if (sh == "east_west") EmitQuadExactUV(m, new Vec3(x0, y0, rz), new Vec3(x1, y0, rz), new Vec3(x1, y1, rz), new Vec3(x0, y1, rz), 0, 1, 0, 0, 1, 0, 1, 1, new Vec3(0, 0, 1));
                            else if (sh == "ascending_east") EmitQuadExactUV(m, new Vec3(x0, y0, rz), new Vec3(x1, y0, z1 + 1.2f), new Vec3(x1, y1, z1 + 1.2f), new Vec3(x0, y1, rz), 0, 1, 0, 0, 1, 0, 1, 1, new Vec3(-1, 0, 1).Normalized());
                            else if (sh == "ascending_west") EmitQuadExactUV(m, new Vec3(x0, y0, z1 + 1.2f), new Vec3(x1, y0, rz), new Vec3(x1, y1, rz), new Vec3(x0, y1, z1 + 1.2f), 0, 1, 0, 0, 1, 0, 1, 1, new Vec3(1, 0, 1).Normalized());
                            else if (sh == "ascending_north") EmitQuadExactUV(m, new Vec3(x0, y0, rz), new Vec3(x1, y0, rz), new Vec3(x1, y1, z1 + 1.2f), new Vec3(x0, y1, z1 + 1.2f), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 1).Normalized());
                            else if (sh == "ascending_south") EmitQuadExactUV(m, new Vec3(x0, y0, z1 + 1.2f), new Vec3(x1, y0, z1 + 1.2f), new Vec3(x1, y1, rz), new Vec3(x0, y1, rz), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 1).Normalized());
                            else if (sh == "south_west") EmitQuadExactUV(m, new Vec3(x0, y0, rz), new Vec3(x1, y0, rz), new Vec3(x1, y1, rz), new Vec3(x0, y1, rz), 1, 0, 1, 1, 0, 1, 0, 0, new Vec3(0, 0, 1));
                            else if (sh == "north_west") EmitQuadExactUV(m, new Vec3(x0, y0, rz), new Vec3(x1, y0, rz), new Vec3(x1, y1, rz), new Vec3(x0, y1, rz), 1, 1, 0, 1, 0, 0, 1, 0, new Vec3(0, 0, 1));
                            else if (sh == "north_east") EmitQuadExactUV(m, new Vec3(x0, y0, rz), new Vec3(x1, y0, rz), new Vec3(x1, y1, rz), new Vec3(x0, y1, rz), 0, 1, 0, 0, 1, 0, 1, 1, new Vec3(0, 0, 1));
                            else EmitQuadExactUV(m, new Vec3(x0, y0, rz), new Vec3(x1, y0, rz), new Vec3(x1, y1, rz), new Vec3(x0, y1, rz), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            continue;
                        }

                        // Doors (exact facing + hinge + open, 1:1 edge UVs, and walkable clearance when open!)
                        if (MaterialCatalog.IsDoor(n))
                        {
                            int m = _cat.GetFaceMat(bs, 2, false);
                            float th = 3.0f * px;
                            // 1.0-unit collision thickness blocks closed doorways solidly AND leaves 35.0 > 30 units clear
                            // for Minecraft's sideways-placed iron doors (open=false); truly open doors skip collision!
                            float colTh = 1.0f;
                            string panelEdge = bs.Facing;
                            if (bs.Open)
                            {
                                bool rHinge = (bs.Hinge == "right");
                                if (bs.Facing == "north") panelEdge = rHinge ? "west" : "east";
                                else if (bs.Facing == "south") panelEdge = rHinge ? "east" : "west";
                                else if (bs.Facing == "east") panelEdge = rHinge ? "north" : "south";
                                else panelEdge = rHinge ? "south" : "north";
                            }
                            Vec3 dMin, dMax, cMin, cMax;
                            bool alongY = (panelEdge == "east" || panelEdge == "west");
                            // Slight 0.08-unit inset off coplanar walls/floor/ceiling eliminates door Z-fighting while keeping upper/lower halves flush!
                            float eps = 0.08f;
                            float dzB = (bs.Half == "upper") ? z0 : (z0 + eps);
                            float dzT = (bs.Half == "upper") ? (z1 - eps) : z1;
                            if (panelEdge == "east")
                            {
                                dMin = new Vec3(x0 + eps, y0 + eps, dzB); dMax = new Vec3(x0 + th, y1 - eps, dzT);
                                cMin = new Vec3(x0, y0, z0); cMax = new Vec3(x0 + colTh, y1, z1);
                            }
                            else if (panelEdge == "west")
                            {
                                dMin = new Vec3(x1 - th, y0 + eps, dzB); dMax = new Vec3(x1 - eps, y1 - eps, dzT);
                                cMin = new Vec3(x1 - colTh, y0, z0); cMax = new Vec3(x1, y1, z1);
                            }
                            else if (panelEdge == "south")
                            {
                                dMin = new Vec3(x0 + eps, y1 - th, dzB); dMax = new Vec3(x1 - eps, y1 - eps, dzT);
                                cMin = new Vec3(x0, y1 - colTh, z0); cMax = new Vec3(x1, y1, z1);
                            }
                            else
                            {
                                dMin = new Vec3(x0 + eps, y0 + eps, dzB); dMax = new Vec3(x1 - eps, y0 + th, dzT);
                                cMin = new Vec3(x0, y0, z0); cMax = new Vec3(x1, y0 + colTh, z1);
                            }
                            float dx0 = dMin.X, dy0 = dMin.Y, dz0 = dMin.Z, dx1 = dMax.X, dy1 = dMax.Y, dz1 = dMax.Z;
                            float eU = 3f / 16f;
                            // Exact Minecraft door UV mirroring: u=0 is ALWAYS the hinge edge and u=1 is ALWAYS the handle edge on BOTH sides!
                            bool rHingeD = (bs.Hinge == "right");
                            bool hingeXHi = (bs.Facing == "west") || (bs.Facing == "south" && !rHingeD) || (bs.Facing == "north" && rHingeD);
                            bool hingeYHi = (bs.Facing == "south") || (bs.Facing == "east" && !rHingeD) || (bs.Facing == "west" && rHingeD);
                            bool hingeLow = alongY ? !hingeYHi : !hingeXHi;
                            float uLow = hingeLow ? 0f : 1f;
                            float uHigh = 1f - uLow;
                            if (alongY)
                            {
                                // Broad faces (+X, -X) mirror horizontally so hinge/handle stay aligned on both sides!
                                EmitQuadExactUV(m, new Vec3(dx1, dy0, dz0), new Vec3(dx1, dy1, dz0), new Vec3(dx1, dy1, dz1), new Vec3(dx1, dy0, dz1), uLow, 1, uHigh, 1, uHigh, 0, uLow, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dz0), new Vec3(dx0, dy0, dz0), new Vec3(dx0, dy0, dz1), new Vec3(dx0, dy1, dz1), uHigh, 1, uLow, 1, uLow, 0, uHigh, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dz0), new Vec3(dx1, dy0, dz0), new Vec3(dx1, dy0, dz1), new Vec3(dx0, dy0, dz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(dx1, dy1, dz0), new Vec3(dx0, dy1, dz0), new Vec3(dx0, dy1, dz1), new Vec3(dx1, dy1, dz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dz1), new Vec3(dx1, dy0, dz1), new Vec3(dx1, dy1, dz1), new Vec3(dx0, dy1, dz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dz0), new Vec3(dx1, dy1, dz0), new Vec3(dx1, dy0, dz0), new Vec3(dx0, dy0, dz0), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, -1));
                            }
                            else
                            {
                                // Broad faces (-Y, +Y) mirror horizontally so hinge/handle stay aligned on both sides!
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dz0), new Vec3(dx1, dy0, dz0), new Vec3(dx1, dy0, dz1), new Vec3(dx0, dy0, dz1), uLow, 1, uHigh, 1, uHigh, 0, uLow, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(dx1, dy1, dz0), new Vec3(dx0, dy1, dz0), new Vec3(dx0, dy1, dz1), new Vec3(dx1, dy1, dz1), uHigh, 1, uLow, 1, uLow, 0, uHigh, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(m, new Vec3(dx1, dy0, dz0), new Vec3(dx1, dy1, dz0), new Vec3(dx1, dy1, dz1), new Vec3(dx1, dy0, dz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dz0), new Vec3(dx0, dy0, dz0), new Vec3(dx0, dy0, dz1), new Vec3(dx0, dy1, dz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dz1), new Vec3(dx1, dy0, dz1), new Vec3(dx1, dy1, dz1), new Vec3(dx0, dy1, dz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dz0), new Vec3(dx1, dy1, dz0), new Vec3(dx1, dy0, dz0), new Vec3(dx0, dy0, dz0), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            }
                            if (!bs.Open) _extraColBoxes.Add(new ColBox { Min = cMin, Max = cMax, MatIdx = cm });
                            continue;
                        }

                        // Trapdoors (exact 1:1 edge UVs on thin 3px sides, 0.08u inset to prevent Z-fighting, 1.0u open collision!)
                        if (MaterialCatalog.IsTrapdoor(n))
                        {
                            int m = _cat.GetFaceMat(bs, 0, false);
                            float th = 3.0f * px;
                            float openColTh = 1.0f;
                            float eU = 3f / 16f;
                            float eps = 0.08f;
                            if (!bs.Open)
                            {
                                float tz0 = (bs.Half == "top") ? (z1 - th) : (z0 + eps);
                                float tz1 = (bs.Half == "top") ? (z1 - eps) : (z0 + th);
                                float tx0 = x0 + eps, tx1 = x1 - eps, ty0 = y0 + eps, ty1 = y1 - eps;
                                EmitQuadExactUV(m, new Vec3(tx0, ty0, tz1), new Vec3(tx1, ty0, tz1), new Vec3(tx1, ty1, tz1), new Vec3(tx0, ty1, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx0, ty0, tz0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                                EmitQuadExactUV(m, new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty1, tz1), new Vec3(tx1, ty0, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty0, tz0), new Vec3(tx0, ty0, tz1), new Vec3(tx0, ty1, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(tx0, ty0, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty0, tz1), new Vec3(tx0, ty0, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(tx1, ty1, tz0), new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty1, tz1), new Vec3(tx1, ty1, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                // Keep horizontal trapdoor collision 2.5u thick (leaving 33.5u clearance > 30.0u MW2 prone hitbox so 1-block crawl vents work!)
                                float colTh = 2.5f;
                                float colZ0 = (bs.Half == "top") ? (z1 - colTh) : z0;
                                float colZ1 = (bs.Half == "top") ? z1 : (z0 + colTh);
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, colZ0), Max = new Vec3(x1, y1, colZ1), MatIdx = cm });
                            }
                            else
                            {
                                Vec3 tMin, tMax, cMin, cMax;
                                bool alongY = (bs.Facing == "east" || bs.Facing == "west");
                                if (bs.Facing == "east") { tMin = new Vec3(x0 + eps, y0 + eps, z0 + eps); tMax = new Vec3(x0 + th, y1 - eps, z1 - eps); cMin = new Vec3(x0, y0, z0); cMax = new Vec3(x0 + openColTh, y1, z1); }
                                else if (bs.Facing == "west") { tMin = new Vec3(x1 - th, y0 + eps, z0 + eps); tMax = new Vec3(x1 - eps, y1 - eps, z1 - eps); cMin = new Vec3(x1 - openColTh, y0, z0); cMax = new Vec3(x1, y1, z1); }
                                else if (bs.Facing == "north") { tMin = new Vec3(x0 + eps, y0 + eps, z0 + eps); tMax = new Vec3(x1 - eps, y0 + th, z1 - eps); cMin = new Vec3(x0, y0, z0); cMax = new Vec3(x1, y0 + openColTh, z1); }
                                else { tMin = new Vec3(x0 + eps, y1 - th, z0 + eps); tMax = new Vec3(x1 - eps, y1 - eps, z1 - eps); cMin = new Vec3(x0, y1 - openColTh, z0); cMax = new Vec3(x1, y1, z1); }
                                float tx0 = tMin.X, ty0 = tMin.Y, tz0 = tMin.Z, tx1 = tMax.X, ty1 = tMax.Y, tz1 = tMax.Z;
                                if (alongY)
                                {
                                    EmitQuadExactUV(m, new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty1, tz1), new Vec3(tx1, ty0, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty0, tz0), new Vec3(tx0, ty0, tz1), new Vec3(tx0, ty1, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                    EmitQuadExactUV(m, new Vec3(tx0, ty0, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty0, tz1), new Vec3(tx0, ty0, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(m, new Vec3(tx1, ty1, tz0), new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty1, tz1), new Vec3(tx1, ty1, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 1, 0));
                                    EmitQuadExactUV(m, new Vec3(tx0, ty0, tz1), new Vec3(tx1, ty0, tz1), new Vec3(tx1, ty1, tz1), new Vec3(tx0, ty1, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx0, ty0, tz0), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, -1));
                                }
                                else
                                {
                                    EmitQuadExactUV(m, new Vec3(tx0, ty0, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty0, tz1), new Vec3(tx0, ty0, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(m, new Vec3(tx1, ty1, tz0), new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty1, tz1), new Vec3(tx1, ty1, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                    EmitQuadExactUV(m, new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty1, tz1), new Vec3(tx1, ty0, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty0, tz0), new Vec3(tx0, ty0, tz1), new Vec3(tx0, ty1, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(-1, 0, 0));
                                    EmitQuadExactUV(m, new Vec3(tx0, ty0, tz1), new Vec3(tx1, ty0, tz1), new Vec3(tx1, ty1, tz1), new Vec3(tx0, ty1, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx0, ty0, tz0), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, -1));
                                }
                                _extraColBoxes.Add(new ColBox { Min = cMin, Max = cMax, MatIdx = cm });
                            }
                            continue;
                        }

                        // Climbable Ladders (SURF_LADDER, 1.5-unit thin collision so 1x1 vertical shafts have 34.5 > 30 units clearance!)
                        if (n == "minecraft:ladder")
                        {
                            int m = _cat.GetFaceMat(bs, 2, false);
                            float off = 1.2f, lCol = 1.5f;
                            if (bs.Facing == "east") { EmitQuadExactUV(m, new Vec3(x0 + off, y0, z0), new Vec3(x0 + off, y1, z0), new Vec3(x0 + off, y1, z1), new Vec3(x0 + off, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0 + 2, z0), Max = new Vec3(x0 + lCol, y1 - 2, z1), MatIdx = MaterialCatalog.CMAT_LADDER }); }
                            else if (bs.Facing == "west") { EmitQuadExactUV(m, new Vec3(x1 - off, y1, z0), new Vec3(x1 - off, y0, z0), new Vec3(x1 - off, y0, z1), new Vec3(x1 - off, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x1 - lCol, y0 + 2, z0), Max = new Vec3(x1, y1 - 2, z1), MatIdx = MaterialCatalog.CMAT_LADDER }); }
                            else if (bs.Facing == "north") { EmitQuadExactUV(m, new Vec3(x1, y0 + off, z0), new Vec3(x0, y0 + off, z0), new Vec3(x0, y0 + off, z1), new Vec3(x1, y0 + off, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + 2, y0, z0), Max = new Vec3(x1 - 2, y0 + lCol, z1), MatIdx = MaterialCatalog.CMAT_LADDER }); }
                            else { EmitQuadExactUV(m, new Vec3(x0, y1 - off, z0), new Vec3(x1, y1 - off, z0), new Vec3(x1, y1 - off, z1), new Vec3(x0, y1 - off, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0)); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + 2, y1 - lCol, z0), Max = new Vec3(x1 - 2, y1, z1), MatIdx = MaterialCatalog.CMAT_LADDER }); }
                            continue;
                        }

                        // Carpets & Moss Carpets (solid 1px-thick 3D blocks sitting flush on the floor)
                        if (MaterialCatalog.IsCarpet(n))
                        {
                            int m = _cat.GetFaceMat(bs, 0, false);
                            EmitBoxExactUV(m, new Vec3(x0, y0, z0), new Vec3(x1, y1, z0 + px),
                                0, 15f/16f, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1);
                            continue;
                        }
                        if (n == "minecraft:lily_pad")
                        {
                            int m = _cat.GetFaceMat(bs, 0, false);
                            float hz = z0 + 0.9f;
                            EmitQuadExactUV(m, new Vec3(x0, y0, hz), new Vec3(x1, y0, hz), new Vec3(x1, y1, hz), new Vec3(x0, y1, hz), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + px, y0 + px, z0), Max = new Vec3(x1 - px, y1 - px, z0 + 1.5f), MatIdx = MaterialCatalog.CMAT_FOLIAGE });
                            continue;
                        }
                        if (n == "minecraft:tripwire")
                        {
                            int m = _cat.GetFaceMat(bs, 0, false);
                            float tz = z0 + 1.5f * px, tw = 0.8f * px;
                            bool cN = bs.FaceN, cS = bs.FaceS, cE = bs.FaceE, cW = bs.FaceW;
                            if (!cN && !cS && !cE && !cW) { cN = true; cS = true; }
                            if (cN || cS)
                                EmitQuadExactUV(m, new Vec3(xm - tw, cS ? y0 : ym, tz), new Vec3(xm + tw, cS ? y0 : ym, tz), new Vec3(xm + tw, cN ? y1 : ym, tz), new Vec3(xm - tw, cN ? y1 : ym, tz), 0, 2f/16f, 0, 0, 1, 0, 1, 2f/16f, new Vec3(0, 0, 1));
                            if (cE || cW)
                                EmitQuadExactUV(m, new Vec3(cW ? x0 : xm, ym - tw, tz), new Vec3(cE ? x1 : xm, ym - tw, tz), new Vec3(cE ? x1 : xm, ym + tw, tz), new Vec3(cW ? x0 : xm, ym + tw, tz), 0, 2f/16f, 1, 2f/16f, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            continue;
                        }
                        if (n == "minecraft:redstone_wire")
                        {
                            bool cN = (bs.WallN == "side" || bs.WallN == "up");
                            bool cS = (bs.WallS == "side" || bs.WallS == "up");
                            bool cE = (bs.WallE == "side" || bs.WallE == "up");
                            bool cW = (bs.WallW == "side" || bs.WallW == "up");
                            bool mir = _cfg.MirrorX;
                            int mWire = _cat.RegisterRedstoneMat(cN, cS, mir ? cW : cE, mir ? cE : cW, bs.Power);
                            float hz = z0 + 0.8f;
                            EmitQuadExactUV(mWire, new Vec3(x0, y0, hz), new Vec3(x1, y0, hz), new Vec3(x1, y1, hz), new Vec3(x0, y1, hz), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            // Vertical wall-climbing redstone wire when side connection is "up"
                            if (bs.WallN == "up" || bs.WallS == "up" || bs.WallE == "up" || bs.WallW == "up")
                            {
                                int mUp = _cat.RegisterRedstoneMat(true, true, false, false, bs.Power);
                                float wo = 0.6f;
                                if (bs.WallN == "up") EmitQuadExactUV(mUp, new Vec3(x0, y1 - wo, z0), new Vec3(x1, y1 - wo, z0), new Vec3(x1, y1 - wo, z1), new Vec3(x0, y1 - wo, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                if (bs.WallS == "up") EmitQuadExactUV(mUp, new Vec3(x1, y0 + wo, z0), new Vec3(x0, y0 + wo, z0), new Vec3(x0, y0 + wo, z1), new Vec3(x1, y0 + wo, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                bool upPX = mir ? (bs.WallW == "up") : (bs.WallE == "up");
                                bool upNX = mir ? (bs.WallE == "up") : (bs.WallW == "up");
                                if (upPX) EmitQuadExactUV(mUp, new Vec3(x1 - wo, y1, z0), new Vec3(x1 - wo, y0, z0), new Vec3(x1 - wo, y0, z1), new Vec3(x1 - wo, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                if (upNX) EmitQuadExactUV(mUp, new Vec3(x0 + wo, y0, z0), new Vec3(x0 + wo, y1, z0), new Vec3(x0 + wo, y1, z1), new Vec3(x0 + wo, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                            }
                            continue;
                        }
                        if (MaterialCatalog.IsBed(n))
                        {
                            string bn = n.StartsWith("minecraft:") ? n.Substring(10) : n;
                            string bCol = bn.Substring(0, bn.Length - 4);
                            string sheet = "bed_" + bCol + "_sheet";
                            bool isHead = (bs.Part == "head");
                            int mTop = _cat.RegisterSubRectMat($"bed_{bCol}_{(isHead ? "head" : "foot")}_top", sheet, 6, isHead ? 6 : 28, 16, 16, 4);
                            int mSide = _cat.RegisterSubRectMat($"bed_{bCol}_{(isHead ? "head" : "foot")}_side", sheet, 0, isHead ? 6 : 28, 6, 16, 4);
                            int mEnd = _cat.RegisterSubRectMat($"bed_{bCol}_{(isHead ? "head" : "foot")}_end", sheet, 6, isHead ? 0 : 22, 16, 6, 4);
                            int mWood = _cat.RegisterMinecraftMat("oak_planks", "oak_planks", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                            // Mattress oriented by bs.Facing (head points in bs.Facing direction!)
                            Vec3 bedDir = (bs.Facing == "east") ? new Vec3(1, 0, 0) : (bs.Facing == "west" ? new Vec3(-1, 0, 0) : (bs.Facing == "south" ? new Vec3(0, -1, 0) : new Vec3(0, 1, 0)));
                            float mz0 = z0 + 3*px, mz1 = z0 + 9*px;
                            EmitQuadOriented(mTop, new Vec3(x0, y0, mz1), new Vec3(x1, y0, mz1), new Vec3(x1, y1, mz1), new Vec3(x0, y1, mz1), new Vec3(0, 0, 1), bedDir);
                            EmitQuad(mWood, new Vec3(x0, y1, mz0), new Vec3(x1, y1, mz0), new Vec3(x1, y0, mz0), new Vec3(x0, y0, mz0), new Vec3(0, 0, -1));
                            bool alongX = (bs.Facing == "east" || bs.Facing == "west");
                            EmitQuadExactUV(alongX ? mEnd : mSide, new Vec3(x1, y0, mz0), new Vec3(x1, y1, mz0), new Vec3(x1, y1, mz1), new Vec3(x1, y0, mz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                            EmitQuadExactUV(alongX ? mEnd : mSide, new Vec3(x0, y1, mz0), new Vec3(x0, y0, mz0), new Vec3(x0, y0, mz1), new Vec3(x0, y1, mz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                            EmitQuadExactUV(alongX ? mSide : mEnd, new Vec3(x1, y1, mz0), new Vec3(x0, y1, mz0), new Vec3(x0, y1, mz1), new Vec3(x1, y1, mz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                            EmitQuadExactUV(alongX ? mSide : mEnd, new Vec3(x0, y0, mz0), new Vec3(x1, y0, mz0), new Vec3(x1, y0, mz1), new Vec3(x0, y0, mz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                            // Two wooden corner legs at the outer end of this bed half
                            float lw = 3*px;
                            if ((bs.Facing == "north" && isHead) || (bs.Facing == "south" && !isHead)) { EmitBox(mWood, new Vec3(x0, y1 - lw, z0), new Vec3(x0 + lw, y1, mz0)); EmitBox(mWood, new Vec3(x1 - lw, y1 - lw, z0), new Vec3(x1, y1, mz0)); }
                            else if ((bs.Facing == "south" && isHead) || (bs.Facing == "north" && !isHead)) { EmitBox(mWood, new Vec3(x0, y0, z0), new Vec3(x0 + lw, y0 + lw, mz0)); EmitBox(mWood, new Vec3(x1 - lw, y0, z0), new Vec3(x1, y0 + lw, mz0)); }
                            else if ((bs.Facing == "east" && isHead) || (bs.Facing == "west" && !isHead)) { EmitBox(mWood, new Vec3(x1 - lw, y0, z0), new Vec3(x1, y0 + lw, mz0)); EmitBox(mWood, new Vec3(x1 - lw, y1 - lw, z0), new Vec3(x1, y1, mz0)); }
                            else { EmitBox(mWood, new Vec3(x0, y0, z0), new Vec3(x0 + lw, y0 + lw, mz0)); EmitBox(mWood, new Vec3(x0, y1 - lw, z0), new Vec3(x0 + lw, y1, mz0)); }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, mz1), MatIdx = MaterialCatalog.CMAT_CLOTH });
                            continue;
                        }
                        if (n == "minecraft:repeater" || n == "minecraft:comparator" || n == "minecraft:daylight_detector")
                        {
                            int mt = _cat.GetFaceMat(bs, 0, false), ms = _cat.GetFaceMat(bs, 2, false);
                            float hz = (n == "minecraft:daylight_detector") ? (z0 + 6*px) : (z0 + 2*px);
                            EmitBox6(mt, ms, ms, ms, ms, ms, new Vec3(x0, y0, z0), new Vec3(x1, y1, hz));
                            if (n == "minecraft:daylight_detector") _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, hz), MatIdx = MaterialCatalog.CMAT_WOOD });
                            continue;
                        }

                        // Lanterns & Chains
                        if (n == "minecraft:lantern" || n == "minecraft:soul_lantern" || n.EndsWith("copper_lantern"))
                        {
                            int mBody = _cat.GetFaceMat(bs, 0, false), mRing = _cat.GetFaceMat(bs, 5, false);
                            float bz = bs.Hanging ? (z0 + 1*px) : z0;
                            EmitBoxExactUV(mBody, new Vec3(xm - 3*px, ym - 3*px, bz), new Vec3(xm + 3*px, ym + 3*px, bz + 7*px), 0, 2f/16f, 6f/16f, 9f/16f, 0, 9f/16f, 6f/16f, 15f/16f, 0, 9f/16f, 6f/16f, 15f/16f);
                            EmitBoxExactUV(mBody, new Vec3(xm - 2*px, ym - 2*px, bz + 7*px), new Vec3(xm + 2*px, ym + 2*px, bz + 9*px), 1f/16f, 0, 5f/16f, 2f/16f, 1f/16f, 10f/16f, 5f/16f, 14f/16f, 1f/16f, 10f/16f, 5f/16f, 14f/16f);
                            float rz0 = bz + 9*px, rz1 = bz + 11*px;
                            EmitQuadExactUV(mRing, new Vec3(xm - 1.5f*px, ym, rz0), new Vec3(xm + 1.5f*px, ym, rz0), new Vec3(xm + 1.5f*px, ym, rz1), new Vec3(xm - 1.5f*px, ym, rz1), 11f/16f, 12f/16f, 14f/16f, 12f/16f, 14f/16f, 10f/16f, 11f/16f, 10f/16f, new Vec3(0, -1, 0));
                            EmitQuadExactUV(mRing, new Vec3(xm, ym - 1.5f*px, rz0), new Vec3(xm, ym + 1.5f*px, rz0), new Vec3(xm, ym + 1.5f*px, rz1), new Vec3(xm, ym - 1.5f*px, rz1), 11f/16f, 12f/16f, 14f/16f, 12f/16f, 14f/16f, 10f/16f, 11f/16f, 10f/16f, new Vec3(1, 0, 0));
                            if (bs.Hanging)
                            {
                                float hz0 = bz + 11*px;
                                EmitQuadExactUV(mRing, new Vec3(xm - 1.5f*px, ym, hz0), new Vec3(xm + 1.5f*px, ym, hz0), new Vec3(xm + 1.5f*px, ym, z1), new Vec3(xm - 1.5f*px, ym, z1), 11f/16f, 10f/16f, 14f/16f, 10f/16f, 14f/16f, 6f/16f, 11f/16f, 6f/16f, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mRing, new Vec3(xm, ym - 1.5f*px, hz0), new Vec3(xm, ym + 1.5f*px, hz0), new Vec3(xm, ym + 1.5f*px, z1), new Vec3(xm, ym - 1.5f*px, z1), 11f/16f, 5f/16f, 14f/16f, 5f/16f, 14f/16f, 1f/16f, 11f/16f, 1f/16f, new Vec3(1, 0, 0));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 1.5f*px, ym - 1.5f*px, bz + 9*px), Max = new Vec3(xm + 1.5f*px, ym + 1.5f*px, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 3*px, ym - 3*px, bz), Max = new Vec3(xm + 3*px, ym + 3*px, bz + 9*px), MatIdx = MaterialCatalog.CMAT_METAL });
                            continue;
                        }
                        if (n == "minecraft:chain" || n.EndsWith("_chain"))
                        {
                            int m = _cat.GetFaceMat(bs, 2, false);
                            float r = 1.5f * px;
                            if (bs.Axis == "x")
                            {
                                EmitQuadExactUV(m, new Vec3(x0, ym, zm - r), new Vec3(x1, ym, zm - r), new Vec3(x1, ym, zm + r), new Vec3(x0, ym, zm + r), 0, 1, 0, 0, 3f/16f, 0, 3f/16f, 1, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(x0, ym - r, zm), new Vec3(x1, ym - r, zm), new Vec3(x1, ym + r, zm), new Vec3(x0, ym + r, zm), 3f/16f, 1, 3f/16f, 0, 6f/16f, 0, 6f/16f, 1, new Vec3(0, 0, 1));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - r, zm - r), Max = new Vec3(x1, ym + r, zm + r), MatIdx = MaterialCatalog.CMAT_METAL });
                            }
                            else if (bs.Axis == "z")
                            {
                                EmitQuadExactUV(m, new Vec3(xm, y0, zm - r), new Vec3(xm, y1, zm - r), new Vec3(xm, y1, zm + r), new Vec3(xm, y0, zm + r), 0, 1, 0, 0, 3f/16f, 0, 3f/16f, 1, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(xm - r, y0, zm), new Vec3(xm - r, y1, zm), new Vec3(xm + r, y1, zm), new Vec3(xm + r, y0, zm), 3f/16f, 1, 3f/16f, 0, 6f/16f, 0, 6f/16f, 1, new Vec3(0, 0, 1));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - r, y0, zm - r), Max = new Vec3(xm + r, y1, zm + r), MatIdx = MaterialCatalog.CMAT_METAL });
                            }
                            else
                            {
                                EmitQuadExactUV(m, new Vec3(xm - r, ym - r, z0), new Vec3(xm + r, ym + r, z0), new Vec3(xm + r, ym + r, z1), new Vec3(xm - r, ym - r, z1), 0, 1, 3f/16f, 1, 3f/16f, 0, 0, 0, new Vec3(-1, 1, 0).Normalized());
                                EmitQuadExactUV(m, new Vec3(xm - r, ym + r, z0), new Vec3(xm + r, ym - r, z0), new Vec3(xm + r, ym - r, z1), new Vec3(xm - r, ym + r, z1), 3f/16f, 1, 6f/16f, 1, 6f/16f, 0, 3f/16f, 0, new Vec3(1, 1, 0).Normalized());
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - r, ym - r, z0), Max = new Vec3(xm + r, ym + r, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                            }
                            continue;
                        }

                        // End Rod (2px base at 0..2 + 14px shaft at 2..16)
                        if (n == "minecraft:end_rod")
                        {
                            int m = _cat.GetFaceMat(bs, 2, false);
                            float br = 2*px, rr = px;
                            float bu0 = 2f/16f, bv0 = 2f/16f, bu1 = 6f/16f, bv1 = 6f/16f;
                            float ru0 = 0, rv0 = 0, ru1 = 2f/16f, rv1 = 15f/16f;
                            if (bs.Facing == "east") { EmitBoxExactUV(m, new Vec3(x0, ym - br, zm - br), new Vec3(x0 + 2*px, ym + br, zm + br), bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1); EmitOrientedStickUV(m, new Vec3(x0 + 2*px, ym, zm), new Vec3(1, 0, 0), 14*px, rr, rr, ru0, rv0, ru1, rv1, ru0, rv0, ru1, rv0 + 2f/16f, ru0, rv0, ru1, rv0 + 2f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - br, zm - br), Max = new Vec3(x1, ym + br, zm + br), MatIdx = cm }); }
                            else if (bs.Facing == "west") { EmitBoxExactUV(m, new Vec3(x1 - 2*px, ym - br, zm - br), new Vec3(x1, ym + br, zm + br), bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1); EmitOrientedStickUV(m, new Vec3(x1 - 2*px, ym, zm), new Vec3(-1, 0, 0), 14*px, rr, rr, ru0, rv0, ru1, rv1, ru0, rv0, ru1, rv0 + 2f/16f, ru0, rv0, ru1, rv0 + 2f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - br, zm - br), Max = new Vec3(x1, ym + br, zm + br), MatIdx = cm }); }
                            else if (bs.Facing == "north") { EmitBoxExactUV(m, new Vec3(xm - br, y0, zm - br), new Vec3(xm + br, y0 + 2*px, zm + br), bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1); EmitOrientedStickUV(m, new Vec3(xm, y0 + 2*px, zm), new Vec3(0, 1, 0), 14*px, rr, rr, ru0, rv0, ru1, rv1, ru0, rv0, ru1, rv0 + 2f/16f, ru0, rv0, ru1, rv0 + 2f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - br, y0, zm - br), Max = new Vec3(xm + br, y1, zm + br), MatIdx = cm }); }
                            else if (bs.Facing == "south") { EmitBoxExactUV(m, new Vec3(xm - br, y1 - 2*px, zm - br), new Vec3(xm + br, y1, zm + br), bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1); EmitOrientedStickUV(m, new Vec3(xm, y1 - 2*px, zm), new Vec3(0, -1, 0), 14*px, rr, rr, ru0, rv0, ru1, rv1, ru0, rv0, ru1, rv0 + 2f/16f, ru0, rv0, ru1, rv0 + 2f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - br, y0, zm - br), Max = new Vec3(xm + br, y1, zm + br), MatIdx = cm }); }
                            else if (bs.Facing == "down") { EmitBoxExactUV(m, new Vec3(xm - br, ym - br, z1 - 2*px), new Vec3(xm + br, ym + br, z1), bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1); EmitBoxExactUV(m, new Vec3(xm - rr, ym - rr, z0), new Vec3(xm + rr, ym + rr, z1 - 2*px), ru0, rv0, ru1, rv1, ru0, rv0, ru1, rv0 + 2f/16f, ru0, rv0, ru1, rv0 + 2f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - br, ym - br, z0), Max = new Vec3(xm + br, ym + br, z1), MatIdx = cm }); }
                            else { EmitBoxExactUV(m, new Vec3(xm - br, ym - br, z0), new Vec3(xm + br, ym + br, z0 + 2*px), bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1, bu0, bv0, bu1, bv1); EmitBoxExactUV(m, new Vec3(xm - rr, ym - rr, z0 + 2*px), new Vec3(xm + rr, ym + rr, z1), ru0, rv0, ru1, rv1, ru0, rv0, ru1, rv0 + 2f/16f, ru0, rv0, ru1, rv0 + 2f/16f); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - br, ym - br, z0), Max = new Vec3(xm + br, ym + br, z1), MatIdx = cm }); }
                            continue;
                        }
                        // Lightning Rod (all copper oxidation & waxed variants: 2x12x2 shaft + 4x4x4 tip head!)
                        if (n.EndsWith("lightning_rod"))
                        {
                            int m = _cat.GetFaceMat(bs, 2, false);
                            float hr = 2*px, rr = px;
                            float hu0 = 0, hv0 = 0, hu1 = 4f/16f, hv1 = 4f/16f;
                            float su0 = 0, sv0 = 4f/16f, su1 = 2f/16f, sv1 = 1f;
                            if (bs.Facing == "east") { EmitOrientedStickUV(m, new Vec3(x0, ym, zm), new Vec3(1, 0, 0), 12*px, rr, rr, su0, sv0, su1, sv1, su0, sv0, su1, 6f/16f, su0, sv0, su1, 6f/16f); EmitBoxExactUV(m, new Vec3(x1 - 4*px, ym - hr, zm - hr), new Vec3(x1, ym + hr, zm + hr), hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - hr, zm - hr), Max = new Vec3(x1, ym + hr, zm + hr), MatIdx = cm }); }
                            else if (bs.Facing == "west") { EmitOrientedStickUV(m, new Vec3(x1, ym, zm), new Vec3(-1, 0, 0), 12*px, rr, rr, su0, sv0, su1, sv1, su0, sv0, su1, 6f/16f, su0, sv0, su1, 6f/16f); EmitBoxExactUV(m, new Vec3(x0, ym - hr, zm - hr), new Vec3(x0 + 4*px, ym + hr, zm + hr), hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - hr, zm - hr), Max = new Vec3(x1, ym + hr, zm + hr), MatIdx = cm }); }
                            else if (bs.Facing == "north") { EmitOrientedStickUV(m, new Vec3(xm, y0, zm), new Vec3(0, 1, 0), 12*px, rr, rr, su0, sv0, su1, sv1, su0, sv0, su1, 6f/16f, su0, sv0, su1, 6f/16f); EmitBoxExactUV(m, new Vec3(xm - hr, y1 - 4*px, zm - hr), new Vec3(xm + hr, y1, zm + hr), hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - hr, y0, zm - hr), Max = new Vec3(xm + hr, y1, zm + hr), MatIdx = cm }); }
                            else if (bs.Facing == "south") { EmitOrientedStickUV(m, new Vec3(xm, y1, zm), new Vec3(0, -1, 0), 12*px, rr, rr, su0, sv0, su1, sv1, su0, sv0, su1, 6f/16f, su0, sv0, su1, 6f/16f); EmitBoxExactUV(m, new Vec3(xm - hr, y0, zm - hr), new Vec3(xm + hr, y0 + 4*px, zm + hr), hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - hr, y0, zm - hr), Max = new Vec3(xm + hr, y1, zm + hr), MatIdx = cm }); }
                            else if (bs.Facing == "down") { EmitBoxExactUV(m, new Vec3(xm - rr, ym - rr, z0 + 4*px), new Vec3(xm + rr, ym + rr, z1), su0, sv1, su1, sv0, su0, sv0, su1, 6f/16f, su0, sv0, su1, 6f/16f); EmitBoxExactUV(m, new Vec3(xm - hr, ym - hr, z0), new Vec3(xm + hr, ym + hr, z0 + 4*px), hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - hr, ym - hr, z0), Max = new Vec3(xm + hr, ym + hr, z1), MatIdx = cm }); }
                            else { EmitBoxExactUV(m, new Vec3(xm - rr, ym - rr, z0), new Vec3(xm + rr, ym + rr, z1 - 4*px), su0, sv0, su1, sv1, su0, sv0, su1, 6f/16f, su0, sv0, su1, 6f/16f); EmitBoxExactUV(m, new Vec3(xm - hr, ym - hr, z1 - 4*px), new Vec3(xm + hr, ym + hr, z1), hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1, hu0, hv0, hu1, hv1); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - hr, ym - hr, z0), Max = new Vec3(xm + hr, ym + hr, z1), MatIdx = cm }); }
                            continue;
                        }

                        // Glow Lichen, Sculk Vein & Vines (face-attached cutout panels)
                        if (n == "minecraft:glow_lichen" || n == "minecraft:sculk_vein" || n == "minecraft:vine")
                        {
                            int m = _cat.GetFaceMat(bs, 0, false);
                            float off = 0.6f;
                            bool anyFace = bs.FaceDown || bs.FaceUp || bs.FaceE || bs.FaceW || bs.FaceN || bs.FaceS;
                            if (bs.FaceDown || !anyFace) EmitQuadExactUV(m, new Vec3(x0, y0, z0 + off), new Vec3(x1, y0, z0 + off), new Vec3(x1, y1, z0 + off), new Vec3(x0, y1, z0 + off), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            if (bs.FaceUp) EmitQuadExactUV(m, new Vec3(x0, y1, z1 - off), new Vec3(x1, y1, z1 - off), new Vec3(x1, y0, z1 - off), new Vec3(x0, y0, z1 - off), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            if (bs.FaceE) EmitQuadExactUV(m, new Vec3(x1 - off, y1, z0), new Vec3(x1 - off, y0, z0), new Vec3(x1 - off, y0, z1), new Vec3(x1 - off, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                            if (bs.FaceW) EmitQuadExactUV(m, new Vec3(x0 + off, y0, z0), new Vec3(x0 + off, y1, z0), new Vec3(x0 + off, y1, z1), new Vec3(x0 + off, y0, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                            if (bs.FaceN) EmitQuadExactUV(m, new Vec3(x0, y1 - off, z0), new Vec3(x1, y1 - off, z0), new Vec3(x1, y1 - off, z1), new Vec3(x0, y1 - off, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                            if (bs.FaceS) EmitQuadExactUV(m, new Vec3(x1, y0 + off, z0), new Vec3(x0, y0 + off, z0), new Vec3(x0, y0 + off, z1), new Vec3(x1, y0 + off, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                            continue;
                        }

                        // Cross Plants, Fungi, Roots, Corals, Coral Fans, Dripstone, Amethyst, Flower Pots
                        if (MaterialCatalog.IsCrossPlant(n))
                        {
                            if (n == "minecraft:flower_pot" || n.StartsWith("minecraft:potted_"))
                            {
                                // Exact flower_pot.json: 4 hollow terracotta walls (5..11 x 0..6 x 5..11) + recessed dirt (6..10 x 0..4 x 6..10)
                                int mPot  = _cat.GetFaceMat(bs, 0, false);
                                int mDirt = _cat.RegisterMinecraftMat("dirt", "dirt", false, false, false, 6, 255, 255, 255, false, 0, null, false);
                                // West wall [5..6, 0..6, 5..11]
                                EmitBoxExactUV(mPot, new Vec3(x0 + 5*px, y0 + 5*px, z0), new Vec3(x0 + 6*px, y0 + 11*px, z0 + 6*px),
                                    5f/16f, 10f/16f, 11f/16f, 1, 5f/16f, 5f/16f, 6f/16f, 11f/16f, 5f/16f, 5f/16f, 6f/16f, 11f/16f);
                                // East wall [10..11, 0..6, 5..11]
                                EmitBoxExactUV(mPot, new Vec3(x0 + 10*px, y0 + 5*px, z0), new Vec3(x0 + 11*px, y0 + 11*px, z0 + 6*px),
                                    5f/16f, 10f/16f, 11f/16f, 1, 10f/16f, 5f/16f, 11f/16f, 11f/16f, 10f/16f, 5f/16f, 11f/16f, 11f/16f);
                                // South wall [6..10, 0..6, 10..11] (MC +Z = IW4x y0..y0+6px -> y0+5..y0+6)
                                EmitBoxExactUV(mPot, new Vec3(x0 + 6*px, y0 + 5*px, z0), new Vec3(x0 + 10*px, y0 + 6*px, z0 + 6*px),
                                    6f/16f, 10f/16f, 10f/16f, 1, 6f/16f, 10f/16f, 10f/16f, 11f/16f, 6f/16f, 5f/16f, 10f/16f, 6f/16f);
                                // North wall [6..10, 0..6, 5..6] (MC -Z = IW4x y0+10..y0+11)
                                EmitBoxExactUV(mPot, new Vec3(x0 + 6*px, y0 + 10*px, z0), new Vec3(x0 + 10*px, y0 + 11*px, z0 + 6*px),
                                    6f/16f, 10f/16f, 10f/16f, 1, 6f/16f, 5f/16f, 10f/16f, 6f/16f, 6f/16f, 10f/16f, 10f/16f, 11f/16f);
                                // Recessed dirt top at y=4px + pot bottom at y=0
                                EmitQuadExactUV(mDirt, new Vec3(x0 + 6*px, y0 + 6*px, z0 + 4*px), new Vec3(x0 + 10*px, y0 + 6*px, z0 + 4*px),
                                    new Vec3(x0 + 10*px, y0 + 10*px, z0 + 4*px), new Vec3(x0 + 6*px, y0 + 10*px, z0 + 4*px),
                                    6f/16f, 10f/16f, 10f/16f, 10f/16f, 10f/16f, 6f/16f, 6f/16f, 6f/16f, new Vec3(0, 0, 1));
                                EmitQuadExactUV(mPot, new Vec3(x0 + 6*px, y0 + 10*px, z0), new Vec3(x0 + 10*px, y0 + 10*px, z0),
                                    new Vec3(x0 + 10*px, y0 + 6*px, z0), new Vec3(x0 + 6*px, y0 + 6*px, z0),
                                    6f/16f, 1, 10f/16f, 1, 10f/16f, 12f/16f, 6f/16f, 12f/16f, new Vec3(0, 0, -1));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 3*px, ym - 3*px, z0), Max = new Vec3(xm + 3*px, ym + 3*px, z0 + 6*px), MatIdx = MaterialCatalog.CMAT_ROCK });

                                if (n == "minecraft:potted_cactus")
                                {
                                    // Exact potted_cactus.json: [6..10, 5..16, 6..10]
                                    int mCS = _cat.RegisterMinecraftMat("cactus_side", "cactus_side", false, false, false, 8, 255, 255, 255, false, 0, null, false);
                                    int mCT = _cat.RegisterMinecraftMat("cactus_top", "cactus_top", false, false, false, 8, 255, 255, 255, false, 0, null, false);
                                    EmitBoxExactUV(mCS, new Vec3(x0 + 6*px, y0 + 6*px, z0 + 5*px), new Vec3(x0 + 10*px, y0 + 10*px, z1),
                                        6f/16f, 0, 10f/16f, 11f/16f, 6f/16f, 6f/16f, 10f/16f, 10f/16f, 6f/16f, 6f/16f, 10f/16f, 10f/16f);
                                    EmitQuadExactUV(mCT, new Vec3(x0 + 6*px, y0 + 6*px, z1 + 0.05f), new Vec3(x0 + 10*px, y0 + 6*px, z1 + 0.05f),
                                        new Vec3(x0 + 10*px, y0 + 10*px, z1 + 0.05f), new Vec3(x0 + 6*px, y0 + 10*px, z1 + 0.05f),
                                        6f/16f, 10f/16f, 10f/16f, 10f/16f, 10f/16f, 6f/16f, 6f/16f, 6f/16f, new Vec3(0, 0, 1));
                                }
                                else if (n == "minecraft:potted_azalea_bush" || n == "minecraft:potted_flowering_azalea_bush")
                                {
                                    // Exact template_potted_azalea_bush.json: canopy [4..12, 8..16, 4..12] + stem cross [2.6..13.4, 4..16]
                                    string pre = (n == "minecraft:potted_flowering_azalea_bush") ? "potted_flowering_azalea_bush" : "potted_azalea_bush";
                                    int mTop = _cat.RegisterMinecraftMat(pre + "_top", pre + "_top", true, true, false, 8, 255, 255, 255, false, 0, null, false);
                                    int mSide = _cat.RegisterMinecraftMat(pre + "_side", pre + "_side", true, true, false, 8, 255, 255, 255, false, 0, null, false);
                                    int mPlant = _cat.RegisterMinecraftMat(pre + "_plant", pre + "_plant", true, true, false, 8, 255, 255, 255, false, 0, null, false);
                                    EmitQuadExactUV(mTop, new Vec3(x0 + 4*px, y0 + 4*px, z1), new Vec3(x0 + 12*px, y0 + 4*px, z1),
                                        new Vec3(x0 + 12*px, y0 + 12*px, z1), new Vec3(x0 + 4*px, y0 + 12*px, z1),
                                        4f/16f, 12f/16f, 12f/16f, 12f/16f, 12f/16f, 4f/16f, 4f/16f, 4f/16f, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mSide, new Vec3(x0 + 4*px, y0 + 4*px, z0 + 8*px), new Vec3(x0 + 12*px, y0 + 4*px, z0 + 8*px), new Vec3(x0 + 12*px, y0 + 4*px, z1), new Vec3(x0 + 4*px, y0 + 4*px, z1), 4f/16f, 13f/16f, 12f/16f, 13f/16f, 12f/16f, 5f/16f, 4f/16f, 5f/16f, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mSide, new Vec3(x0 + 12*px, y0 + 12*px, z0 + 8*px), new Vec3(x0 + 4*px, y0 + 12*px, z0 + 8*px), new Vec3(x0 + 4*px, y0 + 12*px, z1), new Vec3(x0 + 12*px, y0 + 12*px, z1), 4f/16f, 13f/16f, 12f/16f, 13f/16f, 12f/16f, 5f/16f, 4f/16f, 5f/16f, new Vec3(0, 1, 0));
                                    EmitQuadExactUV(mSide, new Vec3(x0 + 12*px, y0 + 4*px, z0 + 8*px), new Vec3(x0 + 12*px, y0 + 12*px, z0 + 8*px), new Vec3(x0 + 12*px, y0 + 12*px, z1), new Vec3(x0 + 12*px, y0 + 4*px, z1), 4f/16f, 13f/16f, 12f/16f, 13f/16f, 12f/16f, 5f/16f, 4f/16f, 5f/16f, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mSide, new Vec3(x0 + 4*px, y0 + 12*px, z0 + 8*px), new Vec3(x0 + 4*px, y0 + 4*px, z0 + 8*px), new Vec3(x0 + 4*px, y0 + 4*px, z1), new Vec3(x0 + 4*px, y0 + 12*px, z1), 4f/16f, 13f/16f, 12f/16f, 13f/16f, 12f/16f, 5f/16f, 4f/16f, 5f/16f, new Vec3(-1, 0, 0));
                                    EmitQuadExactUV(mPlant, new Vec3(xm - 5.4f*px, ym - 5.4f*px, z0 + 4*px), new Vec3(xm + 5.4f*px, ym + 5.4f*px, z0 + 4*px), new Vec3(xm + 5.4f*px, ym + 5.4f*px, z1), new Vec3(xm - 5.4f*px, ym - 5.4f*px, z1), 0, 1, 1, 1, 1, 4f/16f, 0, 4f/16f, new Vec3(-1, 1, 0).Normalized());
                                    EmitQuadExactUV(mPlant, new Vec3(xm - 5.4f*px, ym + 5.4f*px, z0 + 4*px), new Vec3(xm + 5.4f*px, ym - 5.4f*px, z0 + 4*px), new Vec3(xm + 5.4f*px, ym - 5.4f*px, z1), new Vec3(xm - 5.4f*px, ym + 5.4f*px, z1), 0, 1, 1, 1, 1, 4f/16f, 0, 4f/16f, new Vec3(1, 1, 0).Normalized());
                                }
                                else if (n == "minecraft:potted_bamboo")
                                {
                                    int mBam = _cat.RegisterMinecraftMat("bamboo_stalk", "bamboo_stalk", false, false, false, 8, 255, 255, 255, false, 0, null, false);
                                    EmitBoxExactUV(mBam, new Vec3(xm - px, ym - px, z0 + 4*px), new Vec3(xm + px, ym + px, z1),
                                        0, 0, 2f/16f, 12f/16f, 13f/16f, 0, 15f/16f, 2f/16f, 13f/16f, 0, 15f/16f, 2f/16f);
                                }
                                else if (n.StartsWith("minecraft:potted_"))
                                {
                                    int mPlant = _cat.GetFaceMat(bs, 5, false);
                                    EmitCross(mPlant, xm - 5.4f*px, ym - 5.4f*px, z0 + 4*px, xm + 5.4f*px, ym + 5.4f*px, z1);
                                }
                                continue;
                            }
                            if (n == "minecraft:sunflower")
                            {
                                if (bs.Half == "upper")
                                {
                                    // Exact sunflower_top.json: 8px upper stem cross + single 22.5-deg tilted head (East=front, West=back)
                                    int mStem  = _cat.RegisterMinecraftMat("sunflower_top", "sunflower_top", true, true, false, 8, 255, 255, 255, false, 0, null, false);
                                    int mFront = _cat.RegisterMinecraftMat("sunflower_front_1s", "sunflower_front", true, false, false, 8, 255, 255, 255, false, 0, null, false);
                                    int mBack  = _cat.RegisterMinecraftMat("sunflower_back_1s", "sunflower_back", true, false, false, 8, 255, 255, 255, false, 0, null, false);
                                    float r = 7.2f * px;
                                    EmitQuadExactUV(mStem, new Vec3(xm - r, ym - r, z0), new Vec3(xm + r, ym + r, z0), new Vec3(xm + r, ym + r, z0 + 8*px), new Vec3(xm - r, ym - r, z0 + 8*px), 0, 1, 1, 1, 1, 0.5f, 0, 0.5f, new Vec3(-1, 1, 0).Normalized());
                                    EmitQuadExactUV(mStem, new Vec3(xm - r, ym + r, z0), new Vec3(xm + r, ym - r, z0), new Vec3(xm + r, ym - r, z0 + 8*px), new Vec3(xm - r, ym + r, z0 + 8*px), 0, 1, 1, 1, 1, 0.5f, 0, 0.5f, new Vec3(1, 1, 0).Normalized());
                                    // Sunflower head: local x=9.6, y=-1..15, z=1..15 rotated +22.5 deg around Z at (8,8,8) -> bottom=(12.92, 0.30), top=(6.80, 15.08)
                                    float xb = x0 + 12.92f * px, zb = z0 + 0.30f * px;
                                    float xt = x0 + 6.80f * px,  zt = z0 + 15.08f * px;
                                    float hy0 = y0 + 1f * px,    hy1 = y0 + 15f * px;
                                    Vec3 nf = new Vec3(0.924f, 0, 0.383f);
                                    Vec3 nb = nf * -1f;
                                    Vec3 eps = nf * (0.06f * px);
                                    EmitQuadExactUV(mFront, new Vec3(xb, hy0, zb) + eps, new Vec3(xb, hy1, zb) + eps, new Vec3(xt, hy1, zt) + eps, new Vec3(xt, hy0, zt) + eps, 0, 1, 1, 1, 1, 0, 0, 0, nf);
                                    EmitQuadExactUV(mBack,  new Vec3(xb, hy1, zb) - eps, new Vec3(xb, hy0, zb) - eps, new Vec3(xt, hy0, zt) - eps, new Vec3(xt, hy1, zt) - eps, 0, 1, 1, 1, 1, 0, 0, 0, nb);
                                }
                                else
                                {
                                    int mBot = _cat.RegisterMinecraftMat("sunflower_bottom", "sunflower_bottom", true, true, false, 8, 255, 255, 255, false, 0, null, false);
                                    EmitCross(mBot, x0, y0, z0, x1, y1, z1);
                                }
                                continue;
                            }
                            if (n.EndsWith("_coral_wall_fan"))
                            {
                                int mFan = _cat.GetFaceMat(bs, 0, false);
                                float fz0 = zm - 2*px, fz1 = zm + 2*px;
                                if (bs.Facing == "east") EmitQuadExactUV(mFan, new Vec3(x0, y0, fz0), new Vec3(x0, y1, fz0), new Vec3(x1 - 2*px, y1, fz1), new Vec3(x1 - 2*px, y0, fz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                else if (bs.Facing == "west") EmitQuadExactUV(mFan, new Vec3(x1, y1, fz0), new Vec3(x1, y0, fz0), new Vec3(x0 + 2*px, y0, fz1), new Vec3(x0 + 2*px, y1, fz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                else if (bs.Facing == "north") EmitQuadExactUV(mFan, new Vec3(x1, y0, fz0), new Vec3(x0, y0, fz0), new Vec3(x0, y1 - 2*px, fz1), new Vec3(x1, y1 - 2*px, fz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                else EmitQuadExactUV(mFan, new Vec3(x0, y1, fz0), new Vec3(x1, y1, fz0), new Vec3(x1, y0 + 2*px, fz1), new Vec3(x0, y0 + 2*px, fz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                continue;
                            }
                            if (n.EndsWith("_coral_fan"))
                            {
                                int mFan = _cat.GetFaceMat(bs, 0, false);
                                EmitQuadExactUV(mFan, new Vec3(x0, y0, z0 + 1*px), new Vec3(x1, y0, z0 + 1*px), new Vec3(x1, y1, z0 + 6*px), new Vec3(x0, y1, z0 + 6*px), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(mFan, new Vec3(x0, y0, z0 + 6*px), new Vec3(x1, y0, z0 + 6*px), new Vec3(x1, y1, z0 + 1*px), new Vec3(x0, y1, z0 + 1*px), 0, 0, 1, 0, 1, 1, 0, 1, new Vec3(0, 0, 1));
                                continue;
                            }
                            if (n == "minecraft:amethyst_cluster" || n.EndsWith("_amethyst_bud"))
                            {
                                int mC = _cat.GetFaceMat(bs, 0, false);
                                float ch = (n == "minecraft:amethyst_cluster") ? 14*px : (n.Contains("large") ? 11*px : (n.Contains("medium") ? 8*px : 6*px));
                                float cr = (n == "minecraft:amethyst_cluster") ? 5*px : (n.Contains("large") ? 4.5f*px : (n.Contains("medium") ? 4*px : 3.5f*px));
                                string fc = string.IsNullOrEmpty(bs.Facing) ? "up" : bs.Facing;
                                Vec3 baseC, growDir, uA, vA;
                                if (fc == "down")       { baseC = new Vec3(xm, ym, z1); growDir = new Vec3(0, 0, -1); uA = new Vec3(1, 0, 0); vA = new Vec3(0, 1, 0); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - cr, ym - cr, z1 - ch), Max = new Vec3(xm + cr, ym + cr, z1), MatIdx = MaterialCatalog.CMAT_GLASS }); }
                                else if (fc == "east")  { baseC = new Vec3(x0, ym, zm); growDir = new Vec3(1, 0, 0);  uA = new Vec3(0, 1, 0); vA = new Vec3(0, 0, 1); _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, ym - cr, zm - cr), Max = new Vec3(x0 + ch, ym + cr, zm + cr), MatIdx = MaterialCatalog.CMAT_GLASS }); }
                                else if (fc == "west")  { baseC = new Vec3(x1, ym, zm); growDir = new Vec3(-1, 0, 0); uA = new Vec3(0, 1, 0); vA = new Vec3(0, 0, 1); _extraColBoxes.Add(new ColBox { Min = new Vec3(x1 - ch, ym - cr, zm - cr), Max = new Vec3(x1, ym + cr, zm + cr), MatIdx = MaterialCatalog.CMAT_GLASS }); }
                                else if (fc == "north") { baseC = new Vec3(xm, y0, zm); growDir = new Vec3(0, 1, 0);  uA = new Vec3(1, 0, 0); vA = new Vec3(0, 0, 1); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - cr, y0, zm - cr), Max = new Vec3(xm + cr, y0 + ch, zm + cr), MatIdx = MaterialCatalog.CMAT_GLASS }); }
                                else if (fc == "south") { baseC = new Vec3(xm, y1, zm); growDir = new Vec3(0, -1, 0); uA = new Vec3(1, 0, 0); vA = new Vec3(0, 0, 1); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - cr, y1 - ch, zm - cr), Max = new Vec3(xm + cr, y1, zm + cr), MatIdx = MaterialCatalog.CMAT_GLASS }); }
                                else                    { baseC = new Vec3(xm, ym, z0); growDir = new Vec3(0, 0, 1);  uA = new Vec3(1, 0, 0); vA = new Vec3(0, 1, 0); _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - cr, ym - cr, z0), Max = new Vec3(xm + cr, ym + cr, z0 + ch), MatIdx = MaterialCatalog.CMAT_GLASS }); }
                                Vec3 tip = growDir * _s;
                                Vec3 d1 = (uA + vA) * (6.5f * px), d2 = (uA - vA) * (6.5f * px);
                                EmitQuadExactUV(mC, baseC - d1, baseC + d1, baseC + d1 + tip, baseC - d1 + tip, 0, 1, 1, 1, 1, 0, 0, 0, (uA - vA).Normalized());
                                EmitQuadExactUV(mC, baseC - d2, baseC + d2, baseC + d2 + tip, baseC - d2 + tip, 0, 1, 1, 1, 1, 0, 0, 0, (uA + vA).Normalized());
                                continue;
                            }
                            if (n == "minecraft:mangrove_propagule")
                            {
                                int mP = _cat.GetFaceMat(bs, 0, false);
                                if (bs.Hanging)
                                {
                                    // Exact mangrove_propagule_hanging_4.json: top stem + calyx + 4 petals + pod + hanging root
                                    EmitQuadExactUV(mP, new Vec3(xm - px, ym - px, z1 - 2*px), new Vec3(xm + px, ym + px, z1 - 2*px), new Vec3(xm + px, ym + px, z1), new Vec3(xm - px, ym - px, z1), 0, 2f/16f, 2f/16f, 2f/16f, 2f/16f, 0, 0, 0, new Vec3(-1, 1, 0).Normalized());
                                    EmitQuadExactUV(mP, new Vec3(xm - px, ym + px, z1 - 2*px), new Vec3(xm + px, ym - px, z1 - 2*px), new Vec3(xm + px, ym - px, z1), new Vec3(xm - px, ym + px, z1), 0, 2f/16f, 2f/16f, 2f/16f, 2f/16f, 0, 0, 0, new Vec3(1, 1, 0).Normalized());
                                    EmitBoxExactUV(mP, new Vec3(xm - px, ym - px, z1 - 3*px), new Vec3(xm + px, ym + px, z1 - 2*px), 0, 2f/16f, 2f/16f, 3f/16f, 0, 0, 2f/16f, 2f/16f, 0, 3f/16f, 2f/16f, 5f/16f);
                                    EmitBoxExactUV(mP, new Vec3(xm - px, ym - px, z0 + 10*px), new Vec3(xm + px, ym + px, z0 + 13*px), 0, 7f/16f, 2f/16f, 10f/16f, 0, 5f/16f, 2f/16f, 7f/16f, 0, 10f/16f, 2f/16f, 12f/16f);
                                    float pzH = z1 - 2.4f*px, pzL = z1 - 3.2f*px;
                                    EmitQuadExactUV(mP, new Vec3(xm - px, ym + px, pzH), new Vec3(xm + px, ym + px, pzH), new Vec3(xm + px, ym + 3*px, pzL), new Vec3(xm - px, ym + 3*px, pzL), 8f/16f, 5f/16f, 10f/16f, 5f/16f, 10f/16f, 3f/16f, 8f/16f, 3f/16f, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mP, new Vec3(xm - px, ym - 3*px, pzL), new Vec3(xm + px, ym - 3*px, pzL), new Vec3(xm + px, ym - px, pzH), new Vec3(xm - px, ym - px, pzH), 8f/16f, 5f/16f, 10f/16f, 5f/16f, 10f/16f, 3f/16f, 8f/16f, 3f/16f, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mP, new Vec3(xm + px, ym - px, pzH), new Vec3(xm + 3*px, ym - px, pzL), new Vec3(xm + 3*px, ym + px, pzL), new Vec3(xm + px, ym + px, pzH), 8f/16f, 5f/16f, 10f/16f, 5f/16f, 10f/16f, 3f/16f, 8f/16f, 3f/16f, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mP, new Vec3(xm - 3*px, ym - px, pzL), new Vec3(xm - px, ym - px, pzH), new Vec3(xm - px, ym + px, pzH), new Vec3(xm - 3*px, ym + px, pzL), 8f/16f, 5f/16f, 10f/16f, 5f/16f, 10f/16f, 3f/16f, 8f/16f, 3f/16f, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mP, new Vec3(xm - px, ym - px, z0), new Vec3(xm + px, ym + px, z0), new Vec3(xm + px, ym + px, z0 + 10*px), new Vec3(xm - px, ym - px, z0 + 10*px), 3f/16f, 10f/16f, 5f/16f, 10f/16f, 5f/16f, 0, 3f/16f, 0, new Vec3(-1, 1, 0).Normalized());
                                    EmitQuadExactUV(mP, new Vec3(xm - px, ym + px, z0), new Vec3(xm + px, ym - px, z0), new Vec3(xm + px, ym - px, z0 + 10*px), new Vec3(xm - px, ym + px, z0 + 10*px), 3f/16f, 10f/16f, 5f/16f, 10f/16f, 5f/16f, 0, 3f/16f, 0, new Vec3(1, 1, 0).Normalized());
                                }
                                else
                                {
                                    // Exact mangrove_propagule.json: 7px leaves cross (9..15px) + 2px stem cross (0..9px)
                                    float lr = 3.5f * px, sr = px;
                                    EmitQuadExactUV(mP, new Vec3(xm - lr, ym - lr, z0 + 9*px), new Vec3(xm + lr, ym + lr, z0 + 9*px), new Vec3(xm + lr, ym + lr, z0 + 15*px), new Vec3(xm - lr, ym - lr, z0 + 15*px), 4f/16f, 7f/16f, 11f/16f, 7f/16f, 11f/16f, 1f/16f, 4f/16f, 1f/16f, new Vec3(-1, 1, 0).Normalized());
                                    EmitQuadExactUV(mP, new Vec3(xm - lr, ym + lr, z0 + 9*px), new Vec3(xm + lr, ym - lr, z0 + 9*px), new Vec3(xm + lr, ym - lr, z0 + 15*px), new Vec3(xm - lr, ym + lr, z0 + 15*px), 4f/16f, 7f/16f, 11f/16f, 7f/16f, 11f/16f, 1f/16f, 4f/16f, 1f/16f, new Vec3(1, 1, 0).Normalized());
                                    EmitQuadExactUV(mP, new Vec3(xm - sr, ym - sr, z0), new Vec3(xm + sr, ym + sr, z0), new Vec3(xm + sr, ym + sr, z0 + 9*px), new Vec3(xm - sr, ym - sr, z0 + 9*px), 7f/16f, 1, 9f/16f, 1, 9f/16f, 7f/16f, 7f/16f, 7f/16f, new Vec3(-1, 1, 0).Normalized());
                                    EmitQuadExactUV(mP, new Vec3(xm - sr, ym + sr, z0), new Vec3(xm + sr, ym - sr, z0), new Vec3(xm + sr, ym - sr, z0 + 9*px), new Vec3(xm - sr, ym + sr, z0 + 9*px), 7f/16f, 1, 9f/16f, 1, 9f/16f, 7f/16f, 7f/16f, 7f/16f, new Vec3(1, 1, 0).Normalized());
                                }
                                continue;
                            }
                            int m = _cat.GetFaceMat(bs, 0, false);
                            float pad = (n == "minecraft:pointed_dripstone") ? 1.5f*px : 0;
                            EmitCross(m, x0 + pad, y0 + pad, z0, x1 - pad, y1 - pad, z1);
                            if (n == "minecraft:pointed_dripstone")
                            {
                                float dr = (bs.Thick == "base") ? 5.5f*px : (bs.Thick == "middle" ? 4.5f*px : (bs.Thick == "frustum" ? 3.5f*px : 2.5f*px));
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - dr, ym - dr, z0), Max = new Vec3(xm + dr, ym + dr, z1), MatIdx = MaterialCatalog.CMAT_ROCK });
                            }
                            continue;
                        }

                        // Torches, Candles, Buttons, Levers, Tripwire Hooks, Skulls
                        if (MaterialCatalog.IsTorchOrSmall(n))
                        {
                            if (n.Contains("torch"))
                            {
                                string tTex = n.Contains("soul_") ? "soul_torch"
                                    : (n.Contains("copper_") && _cat.HasTexture("copper_torch") ? "copper_torch"
                                    : (n.Contains("redstone_") ? ((!bs.Lit && _cat.HasTexture("redstone_torch_off")) ? "redstone_torch_off" : "redstone_torch") : "torch"));
                                int mSide = _cat.RegisterSubRectMat("torch_" + tTex + "_s", tTex, 7, 6, 2, 10, 21);
                                int mTop  = _cat.RegisterSubRectMat("torch_" + tTex + "_t", tTex, 7, 6, 2, 2, 21);
                                int mBot  = _cat.RegisterSubRectMat("torch_" + tTex + "_b", tTex, 7, 13, 2, 2, 21);
                                if (n.Contains("wall_torch"))
                                {
                                    // Exact template_torch_wall.json: origin at wall face (x=0), y=3.5px, tilted 22.5 deg outward!
                                    Vec3 bPos, dir;
                                    if (bs.Facing == "east")       { bPos = new Vec3(x0, ym, z0 + 3.5f*px); dir = new Vec3(0.3827f, 0, 0.9239f); }
                                    else if (bs.Facing == "west")  { bPos = new Vec3(x1, ym, z0 + 3.5f*px); dir = new Vec3(-0.3827f, 0, 0.9239f); }
                                    else if (bs.Facing == "north") { bPos = new Vec3(xm, y0, z0 + 3.5f*px); dir = new Vec3(0, 0.3827f, 0.9239f); }
                                    else                           { bPos = new Vec3(xm, y1, z0 + 3.5f*px); dir = new Vec3(0, -0.3827f, 0.9239f); }
                                    EmitOrientedStickUV6(mSide, mTop, mBot, bPos, dir, 10*px, px, px, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1);
                                }
                                else
                                {
                                    EmitBox6FullUV(mTop, mBot, mSide, mSide, mSide, mSide, new Vec3(xm - px, ym - px, z0), new Vec3(xm + px, ym + px, z0 + 10*px));
                                }
                            }
                            else if (n == "minecraft:candle" || n.EndsWith("_candle"))
                            {
                                string shortN = n.Substring(10);
                                string cTex = _cat.HasTexture(shortN) ? shortN : "candle";
                                if (bs.Lit && _cat.HasTexture(cTex + "_lit")) cTex += "_lit";
                                int mSide = _cat.RegisterSubRectMat("cnd_" + cTex + "_s", cTex, 0, 8, 2, 6, 21);
                                int mTop  = _cat.RegisterSubRectMat("cnd_" + cTex + "_t", cTex, 0, 6, 2, 2, 21);
                                int mBot  = _cat.RegisterSubRectMat("cnd_" + cTex + "_b", cTex, 0, 14, 2, 2, 21);
                                int mWick = _cat.RegisterSubRectMat("cnd_" + cTex + "_w", cTex, 0, 5, 1, 1, 21);
                                int cnt = Math.Max(1, Math.Min(4, bs.Candles));
                                // Exact MC coordinates (x0..x1, z0..z1, height) in 16px units from template_*_candles.json
                                float[,] cd;
                                if (cnt == 1)      cd = new float[,] { { 7, 7, 6 } };
                                else if (cnt == 2) cd = new float[,] { { 5, 7, 5 }, { 9, 6, 6 } };
                                else if (cnt == 3) cd = new float[,] { { 7, 9, 3 }, { 5, 7, 5 }, { 8, 6, 6 } };
                                else               cd = new float[,] { { 6, 8, 3 }, { 9, 8, 5 }, { 5, 5, 5 }, { 8, 5, 6 } };
                                for (int ci = 0; ci < cnt; ci++)
                                {
                                    float cx0 = x0 + cd[ci, 0] * px, cx1 = cx0 + 2 * px;
                                    // Note: MC +Z is South (-Y_iw4), so mcZ in [0..16] maps to y1 - mcZ*px
                                    float cy1 = y1 - cd[ci, 1] * px, cy0 = cy1 - 2 * px;
                                    float ch = cd[ci, 2] * px;
                                    EmitBox6FullUV(mTop, mBot, mSide, mSide, mSide, mSide, new Vec3(cx0, cy0, z0), new Vec3(cx1, cy1, z0 + ch));
                                    float wcx = (cx0 + cx1) * 0.5f, wcy = (cy0 + cy1) * 0.5f;
                                    EmitBox6FullUV(mWick, mWick, mWick, mWick, mWick, mWick, new Vec3(wcx - 0.35f * px, wcy - 0.35f * px, z0 + ch), new Vec3(wcx + 0.35f * px, wcy + 0.35f * px, z0 + ch + 1.2f * px));
                                }
                            }
                            else if (n == "minecraft:sea_pickle")
                            {
                                int m = _cat.GetFaceMat(bs, 0, false);
                                int cnt = Math.Max(1, Math.Min(4, bs.Amount));
                                float[,] sp = { {0, 0, 6}, {-3*px, 2*px, 5}, {3*px, -2*px, 7}, {2*px, 3*px, 4} };
                                bool alive = bs.Waterlogged;
                                float su0 = alive ? 0f : 0f, sv0 = alive ? 5f/16f : 1f/16f, su1 = 4f/16f, sv1 = alive ? 11f/16f : 7f/16f;
                                float tu0 = alive ? 4f/16f : 4f/16f, tv0 = alive ? 5f/16f : 1f/16f, tu1 = 8f/16f, tv1 = alive ? 9f/16f : 5f/16f;
                                for (int pi = 0; pi < cnt; pi++)
                                    EmitBoxExactUV(m, new Vec3(xm + sp[pi,0] - 2*px, ym + sp[pi,1] - 2*px, z0), new Vec3(xm + sp[pi,0] + 2*px, ym + sp[pi,1] + 2*px, z0 + sp[pi,2]*px),
                                        su0, sv0, su1, sv1, tu0, tv0, tu1, tv1, 8f/16f, 1f/16f, 12f/16f, 5f/16f);
                            }
                            else if (n.EndsWith("_button"))
                            {
                                int m = _cat.GetFaceMat(bs, 0, false);
                                if (bs.Face == "floor") EmitBox(m, new Vec3(xm - 3*px, ym - 2*px, z0), new Vec3(xm + 3*px, ym + 2*px, z0 + 2*px));
                                else if (bs.Face == "ceiling") EmitBox(m, new Vec3(xm - 3*px, ym - 2*px, z1 - 2*px), new Vec3(xm + 3*px, ym + 2*px, z1));
                                else if (bs.Facing == "east") EmitBox(m, new Vec3(x0, ym - 3*px, zm - 2*px), new Vec3(x0 + 2*px, ym + 3*px, zm + 2*px));
                                else if (bs.Facing == "west") EmitBox(m, new Vec3(x1 - 2*px, ym - 3*px, zm - 2*px), new Vec3(x1, ym + 3*px, zm + 2*px));
                                else if (bs.Facing == "north") EmitBox(m, new Vec3(xm - 3*px, y0, zm - 2*px), new Vec3(xm + 3*px, y0 + 2*px, zm + 2*px));
                                else EmitBox(m, new Vec3(xm - 3*px, y1 - 2*px, zm - 2*px), new Vec3(xm + 3*px, y1, zm + 2*px));
                            }
                            else if (n == "minecraft:lever")
                            {
                                int mBase = _cat.GetFaceMat(bs, 0, false), mHandle = _cat.GetFaceMat(bs, 2, false);
                                float tilt = bs.Powered ? -0.65f : 0.65f;
                                if (bs.Face == "floor") { EmitBox(mBase, new Vec3(xm - 3*px, ym - 4*px, z0), new Vec3(xm + 3*px, ym + 4*px, z0 + 3*px)); EmitOrientedStickUV(mHandle, new Vec3(xm, ym, z0 + 2*px), new Vec3(0, tilt, 1), 9*px, px, px, 7f/16f, 6f/16f, 9f/16f, 1, 7f/16f, 6f/16f, 9f/16f, 8f/16f, 7f/16f, 14f/16f, 9f/16f, 1); }
                                else if (bs.Face == "ceiling") { EmitBox(mBase, new Vec3(xm - 3*px, ym - 4*px, z1 - 3*px), new Vec3(xm + 3*px, ym + 4*px, z1)); EmitOrientedStickUV(mHandle, new Vec3(xm, ym, z1 - 2*px), new Vec3(0, tilt, -1), 9*px, px, px, 7f/16f, 6f/16f, 9f/16f, 1, 7f/16f, 6f/16f, 9f/16f, 8f/16f, 7f/16f, 14f/16f, 9f/16f, 1); }
                                else if (bs.Facing == "east") { EmitBox(mBase, new Vec3(x0, ym - 3*px, zm - 4*px), new Vec3(x0 + 3*px, ym + 3*px, zm + 4*px)); EmitOrientedStickUV(mHandle, new Vec3(x0 + 2*px, ym, zm), new Vec3(1, 0, tilt), 9*px, px, px, 7f/16f, 6f/16f, 9f/16f, 1, 7f/16f, 6f/16f, 9f/16f, 8f/16f, 7f/16f, 14f/16f, 9f/16f, 1); }
                                else if (bs.Facing == "west") { EmitBox(mBase, new Vec3(x1 - 3*px, ym - 3*px, zm - 4*px), new Vec3(x1, ym + 3*px, zm + 4*px)); EmitOrientedStickUV(mHandle, new Vec3(x1 - 2*px, ym, zm), new Vec3(-1, 0, tilt), 9*px, px, px, 7f/16f, 6f/16f, 9f/16f, 1, 7f/16f, 6f/16f, 9f/16f, 8f/16f, 7f/16f, 14f/16f, 9f/16f, 1); }
                                else if (bs.Facing == "north") { EmitBox(mBase, new Vec3(xm - 3*px, y0, zm - 4*px), new Vec3(xm + 3*px, y0 + 3*px, zm + 4*px)); EmitOrientedStickUV(mHandle, new Vec3(xm, y0 + 2*px, zm), new Vec3(0, 1, tilt), 9*px, px, px, 7f/16f, 6f/16f, 9f/16f, 1, 7f/16f, 6f/16f, 9f/16f, 8f/16f, 7f/16f, 14f/16f, 9f/16f, 1); }
                                else { EmitBox(mBase, new Vec3(xm - 3*px, y1 - 3*px, zm - 4*px), new Vec3(xm + 3*px, y1, zm + 4*px)); EmitOrientedStickUV(mHandle, new Vec3(xm, y1 - 2*px, zm), new Vec3(0, -1, tilt), 9*px, px, px, 7f/16f, 6f/16f, 9f/16f, 1, 7f/16f, 6f/16f, 9f/16f, 8f/16f, 7f/16f, 14f/16f, 9f/16f, 1); }
                            }
                            else if (n == "minecraft:tripwire_hook")
                            {
                                // Exact tripwire_hook.json geometry & rotations transformed cleanly from MC [0..16] local space!
                                int mWood = _cat.RegisterSubRectMat("tw_wood_base", "oak_planks", 6, 7, 4, 8, 21);
                                int mArm  = _cat.RegisterSubRectMat("tw_wood_arm",  "oak_planks", 7, 9, 2, 5, 21);
                                int mIron = _cat.RegisterSubRectMat("tw_hook_iron", "tripwire_hook", 5, 3, 6, 2, 13);
                                // Local MC model is facing=north: wall at z=16, pointing toward -z (0), +x=east, +y=up.
                                // Map local (lx, ly, lz) in [0..16] to IW4x world coords for each facing!
                                Func<float, float, float, Vec3> toWorld = (lx, ly, lz) =>
                                {
                                    float ax = lx, az = lz;
                                    if (bs.Facing == "east")       { ax = 16f - lz; az = lx; }        // y=90 CW
                                    else if (bs.Facing == "south") { ax = 16f - lx; az = 16f - lz; }  // y=180
                                    else if (bs.Facing == "west")  { ax = lz;       az = 16f - lx; }  // y=270 CW
                                    return new Vec3(x0 + ax * px, y1 - az * px, z0 + ly * px);
                                };
                                Action<float, float, float, float, float, float, float, float, float, float, int> emitRotBox =
                                    (bx0, by0, bz0, bx1, by1, bz1, ox, oy, oz, degX, mat) =>
                                {
                                    float rad = degX * (float)Math.PI / 180f;
                                    float cs = (float)Math.Cos(rad), sn = (float)Math.Sin(rad);
                                    Func<float, float, float, Vec3> pt = (px2, py2, pz2) =>
                                    {
                                        float dy = py2 - oy, dz = pz2 - oz;
                                        float ry = oy + dy * cs - dz * sn;
                                        float rz = oz + dy * sn + dz * cs;
                                        return toWorld(px2, ry, rz);
                                    };
                                    var c = new Vec3[2, 2, 2];
                                    Vec3 ctr = new Vec3(0, 0, 0);
                                    float[] xs = { bx0, bx1 }, ys = { by0, by1 }, zs = { bz0, bz1 };
                                    for (int ix = 0; ix < 2; ix++)
                                        for (int iy = 0; iy < 2; iy++)
                                            for (int iz = 0; iz < 2; iz++)
                                            {
                                                c[ix, iy, iz] = pt(xs[ix], ys[iy], zs[iz]);
                                                ctr = ctr + c[ix, iy, iz] * 0.125f;
                                            }
                                    Action<Vec3, Vec3, Vec3, Vec3> fQ = (a, b, cc, d) =>
                                    {
                                        Vec3 fc = (a + b + cc + d) * 0.25f;
                                        Vec3 nr = Vec3.Cross(b - a, d - a);
                                        bool fl = Vec3.Dot(nr, fc - ctr) < 0f;
                                        Vec3 qa = fl ? b : a, qb = fl ? a : b, qc = fl ? d : cc, qd = fl ? cc : d;
                                        Vec3 qn = (fl ? (nr * -1f) : nr).Normalized();
                                        EmitQuadExactUV(mat, qa, qb, qc, qd, 0, 1, 1, 1, 1, 0, 0, 0, qn);
                                    };
                                    fQ(c[0, 1, 1], c[1, 1, 1], c[1, 1, 0], c[0, 1, 0]);
                                    fQ(c[0, 0, 0], c[1, 0, 0], c[1, 0, 1], c[0, 0, 1]);
                                    fQ(c[1, 0, 1], c[1, 0, 0], c[1, 1, 0], c[1, 1, 1]);
                                    fQ(c[0, 0, 0], c[0, 0, 1], c[0, 1, 1], c[0, 1, 0]);
                                    fQ(c[1, 0, 0], c[0, 0, 0], c[0, 1, 0], c[1, 1, 0]);
                                    fQ(c[0, 0, 1], c[1, 0, 1], c[1, 1, 1], c[0, 1, 1]);
                                };
                                // 1. Base wood mount [6..10, 1..9, 14..16]
                                emitRotBox(6f, 1f, 14f, 10f, 9f, 16f, 8f, 6f, 14f, 0f, mWood);
                                // 2. Angled wood lever handle [7.4..8.8, 5.2..6.8, 10..14] rotated +45 around (8,6,14)
                                emitRotBox(7.4f, 5.2f, 10f, 8.8f, 6.8f, 14f, 8f, 6f, 14f, 45f, mArm);
                                // 3. Hollow 3D iron ring [6.2..9.8, 3.8..4.6, 7.9..11.5] with hole [7.4..8.6, 9.1..10.3], rotated -45 around (8,6,5.2)
                                emitRotBox(6.2f, 3.8f, 7.9f,  9.8f, 4.6f, 9.1f,  8f, 6f, 5.2f, -45f, mIron); // front bar
                                emitRotBox(6.2f, 3.8f, 10.3f, 9.8f, 4.6f, 11.5f, 8f, 6f, 5.2f, -45f, mIron); // back bar
                                emitRotBox(6.2f, 3.8f, 9.1f,  7.4f, 4.6f, 10.3f, 8f, 6f, 5.2f, -45f, mIron); // left bar
                                emitRotBox(8.6f, 3.8f, 9.1f,  9.8f, 4.6f, 10.3f, 8f, 6f, 5.2f, -45f, mIron); // right bar
                            }
                            else if (n.EndsWith("_pressure_plate"))
                            {
                                int m = _cat.GetFaceMat(bs, 0, false);
                                EmitBox(m, new Vec3(x0 + px, y0 + px, z0), new Vec3(x1 - px, y1 - px, z0 + px));
                            }
                            else if (n.Contains("_skull") || n.Contains("_head"))
                            {
                                string mobKey = n.Contains("wither_skeleton") ? "mob_wither_skeleton_sheet"
                                    : (n.Contains("skeleton") ? "mob_skeleton_sheet"
                                    : (n.Contains("zombie") ? "mob_zombie_sheet"
                                    : (n.Contains("creeper") ? "mob_creeper_sheet"
                                    : (n.Contains("piglin") ? "mob_piglin_sheet" : "mob_steve_sheet"))));
                                string tag = mobKey.Replace("mob_", "").Replace("_sheet", "");
                                bool isPig = (tag == "piglin");
                                // Piglin head is 10x8x8 starting at (0,0) in piglin.png: R=(0,8,8,8), F=(8,8,10,8), L=(18,8,8,8), B=(26,8,10,8), T=(8,0,10,8), D=(18,0,10,8)!
                                int mFront = _cat.RegisterSubRectMat("hd_" + tag + "_f", mobKey, 8, 8, isPig ? 10 : 8, 8, 17);
                                int mBack  = _cat.RegisterSubRectMat("hd_" + tag + "_b", mobKey, isPig ? 26 : 24, 8, isPig ? 10 : 8, 8, 17);
                                int mRight = _cat.RegisterSubRectMat("hd_" + tag + "_r", mobKey, 0, 8, 8, 8, 17);
                                int mLeft  = _cat.RegisterSubRectMat("hd_" + tag + "_l", mobKey, isPig ? 18 : 16, 8, 8, 8, 17);
                                int mTop   = _cat.RegisterSubRectMat("hd_" + tag + "_t", mobKey, 8, 0, isPig ? 10 : 8, 8, 17);
                                int mBot   = _cat.RegisterSubRectMat("hd_" + tag + "_d", mobKey, isPig ? 18 : 16, 0, isPig ? 10 : 8, 8, 17);

                                bool isWall = n.Contains("_wall_");
                                float hw = isPig ? 5*px : 4*px, hd = 4*px;
                                float hz0 = isWall ? (z0 + 4*px) : z0, hz1 = hz0 + 8*px;
                                Vec3 hc = new Vec3(xm, ym, 0);
                                Vec3 fwd, rgt;
                                if (isWall)
                                {
                                    if (bs.Facing == "east")       { hc = new Vec3(x0 + hd, ym, 0); fwd = new Vec3(1, 0, 0); }
                                    else if (bs.Facing == "west")  { hc = new Vec3(x1 - hd, ym, 0); fwd = new Vec3(-1, 0, 0); }
                                    else if (bs.Facing == "north") { hc = new Vec3(xm, y0 + hd, 0); fwd = new Vec3(0, 1, 0); }
                                    else                           { hc = new Vec3(xm, y1 - hd, 0); fwd = new Vec3(0, -1, 0); }
                                }
                                else
                                {
                                    // Verified against real map room walls: rot=0->North(+Y), 4->East(+X), 8->South(-Y), 12->West(-X)!
                                    float ang = (bs.Rotation * (float)Math.PI) / 8.0f;
                                    fwd = new Vec3((float)Math.Sin(ang), (float)Math.Cos(ang), 0).Normalized();
                                }
                                rgt = new Vec3(-fwd.Y, fwd.X, 0); // Cross(+Z, fwd) = viewer's right when facing skull
                                Vec3 c00 = hc - rgt*hw + fwd*hd, c10 = hc + rgt*hw + fwd*hd, c11 = hc + rgt*hw - fwd*hd, c01 = hc - rgt*hw - fwd*hd;
                                Vec3 zB = new Vec3(0, 0, hz0), zT = new Vec3(0, 0, hz1);
                                EmitQuadExactUV(mFront, c00 + zB, c10 + zB, c10 + zT, c00 + zT, 0, 1, 1, 1, 1, 0, 0, 0, fwd);
                                EmitQuadExactUV(mBack,  c11 + zB, c01 + zB, c01 + zT, c11 + zT, 0, 1, 1, 1, 1, 0, 0, 0, fwd * -1f);
                                EmitQuadExactUV(mLeft,  c10 + zB, c11 + zB, c11 + zT, c10 + zT, 0, 1, 1, 1, 1, 0, 0, 0, rgt);
                                EmitQuadExactUV(mRight, c01 + zB, c00 + zB, c00 + zT, c01 + zT, 0, 1, 1, 1, 1, 0, 0, 0, rgt * -1f);
                                EmitQuadExactUV(mTop,   c00 + zT, c10 + zT, c11 + zT, c01 + zT, 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(mBot,   c01 + zB, c11 + zB, c10 + zB, c00 + zB, 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                                if (isPig)
                                {
                                    // Exact piglin.png snout (front 32,2,4x4; top 32,1,4x1; side 31,2,1x4) & floppy ears (L=40,10,4x5; R=52,10,4x5)!
                                    int mSnoutF = _cat.RegisterSubRectMat("hd_piglin_snf", mobKey, 32, 2, 4, 4, 17);
                                    int mSnoutT = _cat.RegisterSubRectMat("hd_piglin_snt", mobKey, 32, 1, 4, 1, 17);
                                    int mSnoutS = _cat.RegisterSubRectMat("hd_piglin_sns", mobKey, 31, 2, 1, 4, 17);
                                    int mEarL   = _cat.RegisterSubRectMat("hd_piglin_earl", mobKey, 40, 10, 4, 5, 17);
                                    int mEarR   = _cat.RegisterSubRectMat("hd_piglin_earr", mobKey, 52, 10, 4, 5, 17);
                                    float sw = 2*px, sd = 1*px;
                                    Vec3 s00 = hc - rgt*sw + fwd*(hd + sd), s10 = hc + rgt*sw + fwd*(hd + sd), s11 = hc + rgt*sw + fwd*hd, s01 = hc - rgt*sw + fwd*hd;
                                    Vec3 szB = new Vec3(0, 0, hz0), szT = new Vec3(0, 0, hz0 + 4*px);
                                    EmitQuadExactUV(mSnoutF, s00 + szB, s10 + szB, s10 + szT, s00 + szT, 0, 1, 1, 1, 1, 0, 0, 0, fwd);
                                    EmitQuadExactUV(mSnoutS, s10 + szB, s11 + szB, s11 + szT, s10 + szT, 0, 1, 1, 1, 1, 0, 0, 0, rgt);
                                    EmitQuadExactUV(mSnoutS, s01 + szB, s00 + szB, s00 + szT, s01 + szT, 0, 1, 1, 1, 1, 0, 0, 0, rgt * -1f);
                                    EmitQuadExactUV(mSnoutT, s00 + szT, s10 + szT, s11 + szT, s01 + szT, 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mSnoutT, s01 + szB, s11 + szB, s10 + szB, s00 + szB, 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                                    // Floppy ears hanging on +rgt (left ear) and -rgt (right ear) sides
                                    Vec3 ezT = new Vec3(0, 0, hz0 + 6*px), ezB = new Vec3(0, 0, hz0 + 1*px);
                                    Vec3 eOutL = rgt * (hw + 1.4f*px), eTopL = rgt * (hw + 0.1f*px);
                                    EmitQuadExactUV(mEarL, hc + eOutL + fwd*(2*px) + ezB, hc + eOutL - fwd*(2*px) + ezB, hc + eTopL - fwd*(2*px) + ezT, hc + eTopL + fwd*(2*px) + ezT, 0, 1, 1, 1, 1, 0, 0, 0, rgt);
                                    EmitQuadExactUV(mEarL, hc + eOutL - fwd*(2*px) + ezB, hc + eOutL + fwd*(2*px) + ezB, hc + eTopL + fwd*(2*px) + ezT, hc + eTopL - fwd*(2*px) + ezT, 0, 1, 1, 1, 1, 0, 0, 0, rgt * -1f);
                                    Vec3 eOutR = rgt * -(hw + 1.4f*px), eTopR = rgt * -(hw + 0.1f*px);
                                    EmitQuadExactUV(mEarR, hc + eOutR - fwd*(2*px) + ezB, hc + eOutR + fwd*(2*px) + ezB, hc + eTopR + fwd*(2*px) + ezT, hc + eTopR - fwd*(2*px) + ezT, 0, 1, 1, 1, 1, 0, 0, 0, rgt * -1f);
                                    EmitQuadExactUV(mEarR, hc + eOutR + fwd*(2*px) + ezB, hc + eOutR - fwd*(2*px) + ezB, hc + eTopR - fwd*(2*px) + ezT, hc + eTopR + fwd*(2*px) + ezT, 0, 1, 1, 1, 1, 0, 0, 0, rgt);
                                }
                                float colR = Math.Max(hw, hd);
                                _extraColBoxes.Add(new ColBox { Min = new Vec3(hc.X - colR, hc.Y - colR, hz0), Max = new Vec3(hc.X + colR, hc.Y + colR, hz1), MatIdx = MaterialCatalog.CMAT_ROCK });
                            }
                            else
                            {
                                int m = _cat.GetFaceMat(bs, 0, false);
                                EmitBox(m, new Vec3(xm - 4*px, ym - 4*px, z0), new Vec3(xm + 4*px, ym + 4*px, z0 + 8*px));
                            }
                            continue;
                        }

                        // Campfires
                        if (n == "minecraft:campfire" || n == "minecraft:soul_campfire")
                        {
                            int mLog = _cat.GetFaceMat(bs, 0, false), mLit = _cat.GetFaceMat(bs, 4, false), mFire = _cat.GetFaceMat(bs, 5, false);
                            EmitBoxExactUV(mLog, new Vec3(x0, y0 + 1*px, z0), new Vec3(x1, y0 + 5*px, z0 + 4*px), 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f);
                            EmitBoxExactUV(mLog, new Vec3(x0, y1 - 5*px, z0), new Vec3(x1, y1 - 1*px, z0 + 4*px), 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f);
                            EmitBoxExactUV(mLog, new Vec3(x0 + 1*px, y0, z0 + 3*px), new Vec3(x0 + 5*px, y1, z0 + 7*px), 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f);
                            EmitBoxExactUV(mLog, new Vec3(x1 - 5*px, y0, z0 + 3*px), new Vec3(x1 - 1*px, y1, z0 + 7*px), 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f, 0, 0, 1, 4f/16f);
                            EmitBoxExactUV(bs.Lit ? mLit : mLog, new Vec3(x0 + 5*px, y0 + 5*px, z0), new Vec3(x1 - 5*px, y1 - 5*px, z0 + 2*px), 0, 0, 6f/16f, 6f/16f, 0, 0, 1, 1, 0, 0, 1, 1);
                            if (bs.Lit) EmitCross(mFire, x0 + 2*px, y0 + 2*px, z0 + 2*px, x1 - 2*px, y1 - 2*px, z1 + 2*px);
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z0 + 7*px), MatIdx = MaterialCatalog.CMAT_WOOD });
                            continue;
                        }

                        // Signs & Banners (authentic entity/signs/*.png aligned on all 6 faces!)
                        if (MaterialCatalog.IsSignOrBanner(n))
                        {
                            _vol.SignDataMap.TryGetValue(_vol.BlockKey(x, y, z), out SignData sd);
                            string woodType = n.Contains("warped") ? "warped"
                                : (n.Contains("crimson") ? "crimson"
                                : (n.Contains("mangrove") ? "mangrove"
                                : (n.Contains("cherry") ? "cherry"
                                : (n.Contains("bamboo") ? "bamboo"
                                : (n.Contains("pale_oak") ? "pale_oak"
                                : (n.Contains("dark_oak") ? "dark_oak"
                                : (n.Contains("jungle") ? "jungle"
                                : (n.Contains("birch") ? "birch"
                                : (n.Contains("acacia") ? "acacia"
                                : (n.Contains("oak") ? "oak" : "spruce"))))))))));
                            bool isHang = n.Contains("hanging_sign");
                            Func<string[], bool> hasText = lns => { if (lns == null) return false; foreach (var l in lns) if (!string.IsNullOrEmpty(l)) return true; return false; };
                            int mBlank = _cat.RegisterSignTextMat(woodType, isHang, "black", false, new string[0]);
                            int mFront = (sd != null && hasText(sd.FrontLines)) ? _cat.RegisterSignTextMat(woodType, isHang, sd.FrontColor, sd.FrontGlow, sd.FrontLines) : mBlank;
                            int mBack = (sd != null && hasText(sd.BackLines)) ? _cat.RegisterSignTextMat(woodType, isHang, sd.BackColor, sd.BackGlow, sd.BackLines) : mFront;

                            if (isHang)
                            {
                                bool alongY = (bs.Facing == "east" || bs.Facing == "west" || bs.Rotation == 4 || bs.Rotation == 12);
                                int mChain = _cat.RegisterMinecraftMat("iron_chain_td", _cat.ResolveBlockTexture(new BlockState { Name = "minecraft:chain" }, 2, false, out _, out _, out _, out _, out _, out _, out _, out _, out _, out _), true, true, true, 13, 255, 255, 255, false, 0, null, false);
                                float zb0 = z0, zb1 = z0 + 10 * px, hv1 = 182f / 256f;
                                if (alongY)
                                {
                                    float sx0 = xm - px, sx1 = xm + px, sy0 = y0 + px, sy1 = y1 - px;
                                    EmitQuadExactUV(mBlank, new Vec3(sx0, sy0, zb1), new Vec3(sx1, sy0, zb1), new Vec3(sx1, sy1, zb1), new Vec3(sx0, sy1, zb1), 0, 0.08f, 0.08f, 0.08f, 0.08f, 0, 0, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mBlank, new Vec3(sx0, sy1, zb0), new Vec3(sx1, sy1, zb0), new Vec3(sx1, sy0, zb0), new Vec3(sx0, sy0, zb0), 0, 0.08f, 0.08f, 0.08f, 0.08f, 0, 0, 0, new Vec3(0, 0, -1));
                                    EmitQuadExactUV(mBlank, new Vec3(sx0, sy0, zb0), new Vec3(sx1, sy0, zb0), new Vec3(sx1, sy0, zb1), new Vec3(sx0, sy0, zb1), 0, hv1, 0.1f, hv1, 0.1f, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(sx1, sy1, zb0), new Vec3(sx0, sy1, zb0), new Vec3(sx0, sy1, zb1), new Vec3(sx1, sy1, zb1), 0, hv1, 0.1f, hv1, 0.1f, 0, 0, 0, new Vec3(0, 1, 0));
                                    EmitQuadExactUV(mFront, new Vec3(sx1, sy0, zb0), new Vec3(sx1, sy1, zb0), new Vec3(sx1, sy1, zb1), new Vec3(sx1, sy0, zb1), 0, hv1, 1, hv1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mBack, new Vec3(sx0, sy1, zb0), new Vec3(sx0, sy0, zb0), new Vec3(sx0, sy0, zb1), new Vec3(sx0, sy1, zb1), 0, hv1, 1, hv1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                    foreach (float cy in new float[] { y0 + 3.5f*px, y1 - 3.5f*px })
                                    {
                                        EmitQuadExactUV(mChain, new Vec3(xm - 1.5f*px, cy, zb1), new Vec3(xm + 1.5f*px, cy, zb1), new Vec3(xm + 1.5f*px, cy, z1), new Vec3(xm - 1.5f*px, cy, z1), 0, 6f/16f, 3f/16f, 6f/16f, 3f/16f, 0, 0, 0, new Vec3(0, -1, 0));
                                        EmitQuadExactUV(mChain, new Vec3(xm, cy - 1.5f*px, zb1), new Vec3(xm, cy + 1.5f*px, zb1), new Vec3(xm, cy + 1.5f*px, z1), new Vec3(xm, cy - 1.5f*px, z1), 3f/16f, 6f/16f, 6f/16f, 6f/16f, 6f/16f, 0, 3f/16f, 0, new Vec3(1, 0, 0));
                                    }
                                    if (n.Contains("wall_hanging")) EmitBoxExactUV(mBlank, new Vec3(xm - 2*px, y0, z1 - 2*px), new Vec3(xm + 2*px, y1, z1), 0, 0, 1, 0.14f, 0, 0, 1, 0.14f, 0, 0, 1, 0.14f);
                                }
                                else
                                {
                                    float sx0 = x0 + px, sx1 = x1 - px, sy0 = ym - px, sy1 = ym + px;
                                    EmitQuadExactUV(mBlank, new Vec3(sx0, sy0, zb1), new Vec3(sx1, sy0, zb1), new Vec3(sx1, sy1, zb1), new Vec3(sx0, sy1, zb1), 0, 0.08f, 1, 0.08f, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mBlank, new Vec3(sx0, sy1, zb0), new Vec3(sx1, sy1, zb0), new Vec3(sx1, sy0, zb0), new Vec3(sx0, sy0, zb0), 0, 0.08f, 1, 0.08f, 1, 0, 0, 0, new Vec3(0, 0, -1));
                                    EmitQuadExactUV(mBlank, new Vec3(sx1, sy0, zb0), new Vec3(sx1, sy1, zb0), new Vec3(sx1, sy1, zb1), new Vec3(sx1, sy0, zb1), 0, hv1, 0.1f, hv1, 0.1f, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(sx0, sy1, zb0), new Vec3(sx0, sy0, zb0), new Vec3(sx0, sy0, zb1), new Vec3(sx0, sy1, zb1), 0, hv1, 0.1f, hv1, 0.1f, 0, 0, 0, new Vec3(-1, 0, 0));
                                    EmitQuadExactUV(mFront, new Vec3(sx0, sy0, zb0), new Vec3(sx1, sy0, zb0), new Vec3(sx1, sy0, zb1), new Vec3(sx0, sy0, zb1), 0, hv1, 1, hv1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mBack, new Vec3(sx1, sy1, zb0), new Vec3(sx0, sy1, zb0), new Vec3(sx0, sy1, zb1), new Vec3(sx1, sy1, zb1), 0, hv1, 1, hv1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                    foreach (float cx in new float[] { x0 + 3.5f*px, x1 - 3.5f*px })
                                    {
                                        EmitQuadExactUV(mChain, new Vec3(cx - 1.5f*px, ym, zb1), new Vec3(cx + 1.5f*px, ym, zb1), new Vec3(cx + 1.5f*px, ym, z1), new Vec3(cx - 1.5f*px, ym, z1), 0, 6f/16f, 3f/16f, 6f/16f, 3f/16f, 0, 0, 0, new Vec3(0, -1, 0));
                                        EmitQuadExactUV(mChain, new Vec3(cx, ym - 1.5f*px, zb1), new Vec3(cx, ym + 1.5f*px, zb1), new Vec3(cx, ym + 1.5f*px, z1), new Vec3(cx, ym - 1.5f*px, z1), 3f/16f, 6f/16f, 6f/16f, 6f/16f, 6f/16f, 0, 3f/16f, 0, new Vec3(1, 0, 0));
                                    }
                                    if (n.Contains("wall_hanging")) EmitBoxExactUV(mBlank, new Vec3(x0, ym - 2*px, z1 - 2*px), new Vec3(x1, ym + 2*px, z1), 0, 0, 1, 0.14f, 0, 0, 1, 0.14f, 0, 0, 1, 0.14f);
                                }
                            }
                            else if (n.Contains("banner"))
                            {
                                _vol.BannerDataMap.TryGetValue(_vol.BlockKey(x, y, z), out BannerData bdata);
                                string bn = n.StartsWith("minecraft:") ? n.Substring(10) : n;
                                string bCol = bn.Replace("_wall_banner", "").Replace("_banner", "");
                                int mCloth = _cat.RegisterBannerMat(bCol, bdata);
                                int mPole = _cat.RegisterMinecraftMat("oak_planks", "oak_planks", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                                bool isWallBanner = n.Contains("wall_banner");
                                if (isWallBanner)
                                {
                                    float zb0 = z0 - 15*px, zb1 = z0 + 12*px, pad = 1.5f*px, th = 1.0f*px;
                                    float barZ0 = zb1, barZ1 = zb1 + 1.8f*px, barT = 1.6f*px;
                                    if (bs.Facing == "east")
                                    {
                                        EmitBox(mPole, new Vec3(x0, y0 + pad, barZ0), new Vec3(x0 + barT, y1 - pad, barZ1));
                                        EmitQuadExactUV(mCloth, new Vec3(x0 + th, y0 + pad, zb0), new Vec3(x0 + th, y1 - pad, zb0), new Vec3(x0 + th, y1 - pad, zb1), new Vec3(x0 + th, y0 + pad, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                        EmitQuadExactUV(mCloth, new Vec3(x0 + 0.3f, y1 - pad, zb0), new Vec3(x0 + 0.3f, y0 + pad, zb0), new Vec3(x0 + 0.3f, y0 + pad, zb1), new Vec3(x0 + 0.3f, y1 - pad, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                    }
                                    else if (bs.Facing == "west")
                                    {
                                        EmitBox(mPole, new Vec3(x1 - barT, y0 + pad, barZ0), new Vec3(x1, y1 - pad, barZ1));
                                        EmitQuadExactUV(mCloth, new Vec3(x1 - th, y1 - pad, zb0), new Vec3(x1 - th, y0 + pad, zb0), new Vec3(x1 - th, y0 + pad, zb1), new Vec3(x1 - th, y1 - pad, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                        EmitQuadExactUV(mCloth, new Vec3(x1 - 0.3f, y0 + pad, zb0), new Vec3(x1 - 0.3f, y1 - pad, zb0), new Vec3(x1 - 0.3f, y1 - pad, zb1), new Vec3(x1 - 0.3f, y0 + pad, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                    }
                                    else if (bs.Facing == "north")
                                    {
                                        EmitBox(mPole, new Vec3(x0 + pad, y0, barZ0), new Vec3(x1 - pad, y0 + barT, barZ1));
                                        EmitQuadExactUV(mCloth, new Vec3(x1 - pad, y0 + th, zb0), new Vec3(x0 + pad, y0 + th, zb0), new Vec3(x0 + pad, y0 + th, zb1), new Vec3(x1 - pad, y0 + th, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                        EmitQuadExactUV(mCloth, new Vec3(x0 + pad, y0 + 0.3f, zb0), new Vec3(x1 - pad, y0 + 0.3f, zb0), new Vec3(x1 - pad, y0 + 0.3f, zb1), new Vec3(x0 + pad, y0 + 0.3f, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                    }
                                    else
                                    {
                                        EmitBox(mPole, new Vec3(x0 + pad, y1 - barT, barZ0), new Vec3(x1 - pad, y1, barZ1));
                                        EmitQuadExactUV(mCloth, new Vec3(x0 + pad, y1 - th, zb0), new Vec3(x1 - pad, y1 - th, zb0), new Vec3(x1 - pad, y1 - th, zb1), new Vec3(x0 + pad, y1 - th, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                        EmitQuadExactUV(mCloth, new Vec3(x1 - pad, y1 - 0.3f, zb0), new Vec3(x0 + pad, y1 - 0.3f, zb0), new Vec3(x0 + pad, y1 - 0.3f, zb1), new Vec3(x1 - pad, y1 - 0.3f, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                    }
                                }
                                else
                                {
                                    // Standing 3D banner: wooden pole + top crossbar + rotated hanging cloth (16 rotations)
                                    float ang = (bs.Rotation * (float)Math.PI) / 8.0f;
                                    Vec3 fwd = new Vec3((float)Math.Sin(ang), -(float)Math.Cos(ang), 0).Normalized();
                                    Vec3 rgt = new Vec3((float)Math.Cos(ang), (float)Math.Sin(ang), 0).Normalized();
                                    EmitBox(mPole, new Vec3(xm - px, ym - px, z0), new Vec3(xm + px, ym + px, z0 + 29*px));
                                    EmitOrientedStickUV(mPole, new Vec3(xm, ym, z0 + 29.5f*px) - rgt * (7*px), rgt, 14*px, 0.9f*px, 0.9f*px, 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1);
                                    float zb0 = z0 + 3*px, zb1 = z0 + 29*px;
                                    Vec3 fOff = fwd * (1.2f * px), bOff = fwd * (0.5f * px), hw = rgt * (6.5f * px);
                                    Vec3 cCenter = new Vec3(xm, ym, 0);
                                    EmitQuadExactUV(mCloth, cCenter - hw + fOff + new Vec3(0, 0, zb0), cCenter + hw + fOff + new Vec3(0, 0, zb0), cCenter + hw + fOff + new Vec3(0, 0, zb1), cCenter - hw + fOff + new Vec3(0, 0, zb1), 0, 1, 1, 1, 1, 0, 0, 0, fwd);
                                    EmitQuadExactUV(mCloth, cCenter + hw + bOff + new Vec3(0, 0, zb0), cCenter - hw + bOff + new Vec3(0, 0, zb0), cCenter - hw + bOff + new Vec3(0, 0, zb1), cCenter + hw + bOff + new Vec3(0, 0, zb1), 0, 1, 1, 1, 1, 0, 0, 0, fwd * -1f);
                                }
                            }
                            else if (!n.Contains("wall_sign"))
                            {
                                // Standing 3D ground sign: vertical wooden post + 16-angle rotated 3D signboard (front + back readable text!)
                                float ang = (bs.Rotation * (float)Math.PI) / 8.0f;
                                Vec3 fwd = new Vec3(-(float)Math.Sin(ang), -(float)Math.Cos(ang), 0f);
                                if (_cfg.MirrorX) fwd = new Vec3(-fwd.X, fwd.Y, 0f);
                                fwd = fwd.Normalized();
                                Vec3 rgt = new Vec3(-fwd.Y, fwd.X, 0f).Normalized(); // viewer's right when looking at front face
                                Vec3 up = new Vec3(0f, 0f, 1f);

                                float postH = 9.33f * px;
                                float zb0 = z0 + postH, zb1 = z0 + 17.33f * px;
                                Vec3 ctr = new Vec3(xm, ym, 0f);

                                // 1. Vertical wooden post (2px x 2px rotated with sign)
                                Vec3 pR = rgt * (1.0f * px), pF = fwd * (1.0f * px);
                                Vec3 pFL = ctr - pR + pF, pFR = ctr + pR + pF, pBL = ctr - pR - pF, pBR = ctr + pR - pF;
                                EmitQuadExactUV(mBlank, pFL + up * z0, pFR + up * z0, pFR + up * zb0, pFL + up * zb0, 0f, 1f, 0.14f, 1f, 0.14f, 0f, 0f, 0f, fwd);
                                EmitQuadExactUV(mBlank, pBR + up * z0, pBL + up * z0, pBL + up * zb0, pBR + up * zb0, 0f, 1f, 0.14f, 1f, 0.14f, 0f, 0f, 0f, fwd * -1f);
                                EmitQuadExactUV(mBlank, pFR + up * z0, pBR + up * z0, pBR + up * zb0, pFR + up * zb0, 0f, 1f, 0.14f, 1f, 0.14f, 0f, 0f, 0f, rgt);
                                EmitQuadExactUV(mBlank, pBL + up * z0, pFL + up * z0, pFL + up * zb0, pBL + up * zb0, 0f, 1f, 0.14f, 1f, 0.14f, 0f, 0f, 0f, rgt * -1f);

                                // 2. 3D Signboard (16px wide x 8px tall x 1.33px thick, centered on post)
                                Vec3 hw = rgt * (8.0f * px), hf = fwd * (0.67f * px);
                                Vec3 fL = ctr - hw + hf, fR = ctr + hw + hf;
                                Vec3 bL = ctr - hw - hf, bR = ctr + hw - hf;
                                // Front & Back faces (both readable left-to-right; back shows back text if written, else clean wood!)
                                int mStandBack = (sd != null && hasText(sd.BackLines)) ? mBack : mBlank;
                                EmitQuadExactUV(mFront, fL + up * zb0, fR + up * zb0, fR + up * zb1, fL + up * zb1, 0, 1, 1, 1, 1, 0, 0, 0, fwd);
                                EmitQuadExactUV(mStandBack, bR + up * zb0, bL + up * zb0, bL + up * zb1, bR + up * zb1, 0, 1, 1, 1, 1, 0, 0, 0, fwd * -1f);
                                // Top, Bottom, Right, Left wooden rim edges
                                EmitQuadExactUV(mBlank, fL + up * zb1, fR + up * zb1, bR + up * zb1, bL + up * zb1, 0, 0.12f, 1, 0.12f, 1, 0, 0, 0, up);
                                EmitQuadExactUV(mBlank, bL + up * zb0, bR + up * zb0, fR + up * zb0, fL + up * zb0, 0, 0.12f, 1, 0.12f, 1, 0, 0, 0, up * -1f);
                                EmitQuadExactUV(mBlank, fR + up * zb0, bR + up * zb0, bR + up * zb1, fR + up * zb1, 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, rgt);
                                EmitQuadExactUV(mBlank, bL + up * zb0, fL + up * zb0, fL + up * zb1, bL + up * zb1, 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, rgt * -1f);
                            }
                            else
                            {
                                float zb0 = z0 + 4.0f*px, zb1 = z0 + 12.0f*px, th = 1.33f*px;
                                if (bs.Facing == "east")
                                {
                                    float bx0 = x0, bx1 = x0 + th;
                                    EmitQuadExactUV(mFront, new Vec3(bx1, y0, zb0), new Vec3(bx1, y1, zb0), new Vec3(bx1, y1, zb1), new Vec3(bx1, y0, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(bx0, y1, zb0), new Vec3(bx0, y0, zb0), new Vec3(bx0, y0, zb1), new Vec3(bx0, y1, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(bx0, y0, zb1), new Vec3(bx1, y0, zb1), new Vec3(bx1, y1, zb1), new Vec3(bx0, y1, zb1), 0, 0, 0, 0.12f, 1, 0.12f, 1, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mBlank, new Vec3(bx0, y1, zb0), new Vec3(bx1, y1, zb0), new Vec3(bx1, y0, zb0), new Vec3(bx0, y0, zb0), 1, 0, 1, 0.12f, 0, 0.12f, 0, 0, new Vec3(0, 0, -1));
                                    EmitQuadExactUV(mBlank, new Vec3(bx0, y0, zb0), new Vec3(bx1, y0, zb0), new Vec3(bx1, y0, zb1), new Vec3(bx0, y0, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(bx1, y1, zb0), new Vec3(bx0, y1, zb0), new Vec3(bx0, y1, zb1), new Vec3(bx1, y1, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(0, 1, 0));
                                }
                                else if (bs.Facing == "west")
                                {
                                    float bx0 = x1 - th, bx1 = x1;
                                    EmitQuadExactUV(mFront, new Vec3(bx0, y1, zb0), new Vec3(bx0, y0, zb0), new Vec3(bx0, y0, zb1), new Vec3(bx0, y1, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(bx1, y0, zb0), new Vec3(bx1, y1, zb0), new Vec3(bx1, y1, zb1), new Vec3(bx1, y0, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(bx0, y0, zb1), new Vec3(bx1, y0, zb1), new Vec3(bx1, y1, zb1), new Vec3(bx0, y1, zb1), 0, 0, 0, 0.12f, 1, 0.12f, 1, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mBlank, new Vec3(bx0, y1, zb0), new Vec3(bx1, y1, zb0), new Vec3(bx1, y0, zb0), new Vec3(bx0, y0, zb0), 1, 0, 1, 0.12f, 0, 0.12f, 0, 0, new Vec3(0, 0, -1));
                                    EmitQuadExactUV(mBlank, new Vec3(bx0, y0, zb0), new Vec3(bx1, y0, zb0), new Vec3(bx1, y0, zb1), new Vec3(bx0, y0, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(bx1, y1, zb0), new Vec3(bx0, y1, zb0), new Vec3(bx0, y1, zb1), new Vec3(bx1, y1, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(0, 1, 0));
                                }
                                else if (bs.Facing == "north")
                                {
                                    float by0 = y0, by1 = y0 + th;
                                    EmitQuadExactUV(mFront, new Vec3(x1, by1, zb0), new Vec3(x0, by1, zb0), new Vec3(x0, by1, zb1), new Vec3(x1, by1, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(x0, by0, zb0), new Vec3(x1, by0, zb0), new Vec3(x1, by0, zb1), new Vec3(x0, by0, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(x0, by0, zb1), new Vec3(x1, by0, zb1), new Vec3(x1, by1, zb1), new Vec3(x0, by1, zb1), 0, 0.12f, 1, 0.12f, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mBlank, new Vec3(x0, by1, zb0), new Vec3(x1, by1, zb0), new Vec3(x1, by0, zb0), new Vec3(x0, by0, zb0), 0, 0.12f, 1, 0.12f, 1, 0, 0, 0, new Vec3(0, 0, -1));
                                    EmitQuadExactUV(mBlank, new Vec3(x1, by0, zb0), new Vec3(x1, by1, zb0), new Vec3(x1, by1, zb1), new Vec3(x1, by0, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(x0, by1, zb0), new Vec3(x0, by0, zb0), new Vec3(x0, by0, zb1), new Vec3(x0, by1, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(-1, 0, 0));
                                }
                                else
                                {
                                    float by0 = y1 - th, by1 = y1;
                                    EmitQuadExactUV(mFront, new Vec3(x0, by0, zb0), new Vec3(x1, by0, zb0), new Vec3(x1, by0, zb1), new Vec3(x0, by0, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(x1, by1, zb0), new Vec3(x0, by1, zb0), new Vec3(x0, by1, zb1), new Vec3(x1, by1, zb1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(x0, by0, zb1), new Vec3(x1, by0, zb1), new Vec3(x1, by1, zb1), new Vec3(x0, by1, zb1), 0, 0.12f, 1, 0.12f, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                    EmitQuadExactUV(mBlank, new Vec3(x0, by1, zb0), new Vec3(x1, by1, zb0), new Vec3(x1, by0, zb0), new Vec3(x0, by0, zb0), 0, 0.12f, 1, 0.12f, 1, 0, 0, 0, new Vec3(0, 0, -1));
                                    EmitQuadExactUV(mBlank, new Vec3(x1, by0, zb0), new Vec3(x1, by1, zb0), new Vec3(x1, by1, zb1), new Vec3(x1, by0, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(1, 0, 0));
                                    EmitQuadExactUV(mBlank, new Vec3(x0, by1, zb0), new Vec3(x0, by0, zb0), new Vec3(x0, by0, zb1), new Vec3(x0, by1, zb1), 0, 1, 0.08f, 1, 0.08f, 0, 0, 0, new Vec3(-1, 0, 0));
                                }
                            }
                            continue;
                        }

                        // Chests, Furniture & Functional Micro-Blocks
                        if (n == "minecraft:chest" || n == "minecraft:trapped_chest" || n == "minecraft:ender_chest")
                        {
                            string sheet = (n == "minecraft:ender_chest") ? "chest_ender_sheet" : (n == "minecraft:trapped_chest" ? "chest_trapped_sheet" : "chest_normal_sheet");
                            string tag = (n == "minecraft:ender_chest") ? "echest" : (n == "minecraft:trapped_chest" ? "tchest" : "nchest");
                            int st = (n == "minecraft:ender_chest") ? 17 : 21;
                            int mTop = _cat.RegisterChestPartMat(tag + "_top", sheet, true, st, false);
                            int mFront = _cat.RegisterChestPartMat(tag + "_front", sheet, false, st, true);
                            int mSide = _cat.RegisterChestPartMat(tag + "_side", sheet, false, st, false);
                            int mLock = _cat.RegisterSubRectMat(tag + "_lock", sheet, 1, 1, 2, 4, 13);
                            float cx0 = x0 + px, cy0 = y0 + px, cx1 = x1 - px, cy1 = y1 - px, cz1 = z0 + 14*px;
                            int mPX = (bs.Facing == "east") ? mFront : mSide;
                            int mNX = (bs.Facing == "west") ? mFront : mSide;
                            int mPY = (bs.Facing == "north") ? mFront : mSide;
                            int mNY = (bs.Facing != "east" && bs.Facing != "west" && bs.Facing != "north") ? mFront : mSide;
                            EmitQuadExactUV(mTop, new Vec3(cx0, cy0, cz1), new Vec3(cx1, cy0, cz1), new Vec3(cx1, cy1, cz1), new Vec3(cx0, cy1, cz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            EmitQuadExactUV(mTop, new Vec3(cx0, cy1, z0), new Vec3(cx1, cy1, z0), new Vec3(cx1, cy0, z0), new Vec3(cx0, cy0, z0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            EmitQuadExactUV(mPX, new Vec3(cx1, cy0, z0), new Vec3(cx1, cy1, z0), new Vec3(cx1, cy1, cz1), new Vec3(cx1, cy0, cz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                            EmitQuadExactUV(mNX, new Vec3(cx0, cy1, z0), new Vec3(cx0, cy0, z0), new Vec3(cx0, cy0, cz1), new Vec3(cx0, cy1, cz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                            EmitQuadExactUV(mNY, new Vec3(cx0, cy0, z0), new Vec3(cx1, cy0, z0), new Vec3(cx1, cy0, cz1), new Vec3(cx0, cy0, cz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                            EmitQuadExactUV(mPY, new Vec3(cx1, cy1, z0), new Vec3(cx0, cy1, z0), new Vec3(cx0, cy1, cz1), new Vec3(cx1, cy1, cz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                            if (bs.Facing == "east") EmitBoxExactUV(mLock, new Vec3(cx1, ym - px, z0 + 7*px), new Vec3(x1, ym + px, z0 + 11*px), 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1);
                            else if (bs.Facing == "west") EmitBoxExactUV(mLock, new Vec3(x0, ym - px, z0 + 7*px), new Vec3(cx0, ym + px, z0 + 11*px), 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1);
                            else if (bs.Facing == "north") EmitBoxExactUV(mLock, new Vec3(xm - px, cy1, z0 + 7*px), new Vec3(xm + px, y1, z0 + 11*px), 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1);
                            else EmitBoxExactUV(mLock, new Vec3(xm - px, y0, z0 + 7*px), new Vec3(xm + px, cy0, z0 + 11*px), 0, 0, 1, 1, 0, 0, 1, 1, 0, 0, 1, 1);
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(cx0, cy0, z0), Max = new Vec3(cx1, cy1, cz1), MatIdx = (n == "minecraft:ender_chest") ? MaterialCatalog.CMAT_ROCK : MaterialCatalog.CMAT_WOOD });
                        }
                        else if (n == "minecraft:anvil" || n == "minecraft:chipped_anvil" || n == "minecraft:damaged_anvil")
                        {
                            int mTop = _cat.GetFaceMat(bs, 0, false), mSide = _cat.GetFaceMat(bs, 2, false);
                            bool alongX = (bs.Facing == "north" || bs.Facing == "south");
                            EmitBox(mSide, new Vec3(x0 + 2*px, y0 + 2*px, z0), new Vec3(x1 - 2*px, y1 - 2*px, z0 + 4*px));
                            EmitBox(mSide, new Vec3(x0 + 3*px, y0 + 4*px, z0 + 4*px), new Vec3(x1 - 3*px, y1 - 4*px, z0 + 5*px));
                            EmitBox(mSide, new Vec3(x0 + 4*px, y0 + 4*px, z0 + 5*px), new Vec3(x1 - 4*px, y1 - 4*px, z0 + 10*px));
                            if (alongX)
                            {
                                EmitBox6(-1, mSide, mSide, mSide, mSide, mSide, new Vec3(x0, y0 + 3*px, z0 + 10*px), new Vec3(x1, y1 - 3*px, z1));
                                EmitQuadExactUV(mTop, new Vec3(x0, y0 + 3*px, z1), new Vec3(x1, y0 + 3*px, z1), new Vec3(x1, y1 - 3*px, z1), new Vec3(x0, y1 - 3*px, z1), 3f/16f, 0, 3f/16f, 1, 13f/16f, 1, 13f/16f, 0, new Vec3(0, 0, 1));
                            }
                            else
                            {
                                EmitBox6(-1, mSide, mSide, mSide, mSide, mSide, new Vec3(x0 + 3*px, y0, z0 + 10*px), new Vec3(x1 - 3*px, y1, z1));
                                EmitQuadExactUV(mTop, new Vec3(x0 + 3*px, y0, z1), new Vec3(x1 - 3*px, y0, z1), new Vec3(x1 - 3*px, y1, z1), new Vec3(x0 + 3*px, y1, z1), 3f/16f, 1, 13f/16f, 1, 13f/16f, 0, 3f/16f, 0, new Vec3(0, 0, 1));
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + 2*px, y0 + 2*px, z0), Max = new Vec3(x1 - 2*px, y1 - 2*px, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                        }
                        else if (n == "minecraft:hopper")
                        {
                            int mTop = _cat.GetFaceMat(bs, 0, false), mSide = _cat.GetFaceMat(bs, 2, false);
                            EmitBox6(mTop, mSide, mSide, mSide, mSide, mSide, new Vec3(x0, y0, z0 + 10*px), new Vec3(x1, y1, z1));
                            EmitBox(mSide, new Vec3(x0 + 4*px, y0 + 4*px, z0 + 4*px), new Vec3(x1 - 4*px, y1 - 4*px, z0 + 10*px));
                            EmitBox(mSide, new Vec3(x0 + 6*px, y0 + 6*px, z0), new Vec3(x1 - 6*px, y1 - 6*px, z0 + 4*px));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                        }
                        else if (n == "minecraft:stonecutter")
                        {
                            int mT = _cat.GetFaceMat(bs, 0, false), mB = _cat.GetFaceMat(bs, 1, false), mS = _cat.GetFaceMat(bs, 2, false), mSaw = _cat.GetFaceMat(bs, 5, false);
                            float zBase = z0 + 9*px;
                            // stonecutter_side.png has opaque base in rows 7..15 (v=7/16..1); top/bottom use full 0..1!
                            EmitQuadExactUV(mT, new Vec3(x0, y0, zBase), new Vec3(x1, y0, zBase), new Vec3(x1, y1, zBase), new Vec3(x0, y1, zBase), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            EmitQuadExactUV(mB, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            float sv0 = 7f / 16f;
                            EmitQuadExactUV(mS, new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, zBase), new Vec3(x1, y0, zBase), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(1, 0, 0));
                            EmitQuadExactUV(mS, new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, zBase), new Vec3(x0, y1, zBase), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(-1, 0, 0));
                            EmitQuadExactUV(mS, new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, zBase), new Vec3(x0, y0, zBase), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(0, -1, 0));
                            EmitQuadExactUV(mS, new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, zBase), new Vec3(x1, y1, zBase), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(0, 1, 0));
                            // stonecutter_saw.png frame 0 has the 7px saw blade in rows 9..15 (v=9/16..1)!
                            float sawV0 = 9f / 16f;
                            if (bs.Facing == "east" || bs.Facing == "west")
                                EmitQuadExactUV(mSaw, new Vec3(xm, y0 + px, zBase), new Vec3(xm, y1 - px, zBase), new Vec3(xm, y1 - px, z1), new Vec3(xm, y0 + px, z1), 0, 1, 1, 1, 1, sawV0, 0, sawV0, new Vec3(1, 0, 0));
                            else
                                EmitQuadExactUV(mSaw, new Vec3(x0 + px, ym, zBase), new Vec3(x1 - px, ym, zBase), new Vec3(x1 - px, ym, z1), new Vec3(x0 + px, ym, z1), 0, 1, 1, 1, 1, sawV0, 0, sawV0, new Vec3(0, -1, 0));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, zBase), MatIdx = MaterialCatalog.CMAT_ROCK });
                        }
                        else if (n == "minecraft:lectern")
                        {
                            // Exact lectern.json: base (lectern_base + oak_planks), post (lectern_front + lectern_sides), tilted desk (lectern_top + lectern_sides)!
                            int mTop = _cat.GetFaceMat(bs, 0, false), mBot = _cat.GetFaceMat(bs, 1, false), mSide = _cat.GetFaceMat(bs, 2, false);
                            int mFront = _cat.GetFaceMat(bs, 4, false), mBase = _cat.GetFaceMat(bs, 5, false);
                            Vec3 fwd = (bs.Facing == "east") ? new Vec3(1, 0, 0) : (bs.Facing == "west" ? new Vec3(-1, 0, 0) : (bs.Facing == "south" ? new Vec3(0, -1, 0) : new Vec3(0, 1, 0)));
                            Vec3 rgt = new Vec3(-fwd.Y, fwd.X, 0); // Cross(+Z, fwd) = viewer's right when looking at front
                            Vec3 upV = new Vec3(0, 0, 1);
                            Vec3 ctr = new Vec3(xm, ym, z0);
                            // 1. Base plate (0..16 x 0..16 x 0..2)
                            EmitQuadOriented(mBase, new Vec3(x0, y0, z0 + 2*px), new Vec3(x1, y0, z0 + 2*px), new Vec3(x1, y1, z0 + 2*px), new Vec3(x0, y1, z0 + 2*px), upV, fwd * -1f);
                            EmitQuadExactUV(mBot, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            Vec3 b00 = ctr - rgt*(8*px) + fwd*(8*px), b10 = ctr + rgt*(8*px) + fwd*(8*px), b11 = ctr + rgt*(8*px) - fwd*(8*px), b01 = ctr - rgt*(8*px) - fwd*(8*px);
                            Vec3 bH = upV * (2*px);
                            EmitQuadExactUV(mBase, b00, b10, b10 + bH, b00 + bH, 0, 1, 1, 1, 1, 14f/16f, 0, 14f/16f, fwd);
                            EmitQuadExactUV(mBase, b11, b01, b01 + bH, b11 + bH, 0, 8f/16f, 1, 8f/16f, 1, 6f/16f, 0, 6f/16f, fwd * -1f);
                            EmitQuadExactUV(mBase, b10, b11, b11 + bH, b10 + bH, 0, 8f/16f, 1, 8f/16f, 1, 6f/16f, 0, 6f/16f, rgt);
                            EmitQuadExactUV(mBase, b01, b00, b00 + bH, b01 + bH, 0, 8f/16f, 1, 8f/16f, 1, 6f/16f, 0, 6f/16f, rgt * -1f);
                            // 2. Central post (4..12 x 4..12 x 2..15)
                            Vec3 p00 = ctr - rgt*(4*px) + fwd*(4*px) + bH, p10 = ctr + rgt*(4*px) + fwd*(4*px) + bH;
                            Vec3 p11 = ctr + rgt*(4*px) - fwd*(4*px) + bH, p01 = ctr - rgt*(4*px) - fwd*(4*px) + bH;
                            Vec3 pH = upV * (13*px);
                            EmitQuadExactUV(mFront, p00, p10, p10 + pH, p00 + pH, 0, 13f/16f, 8f/16f, 13f/16f, 8f/16f, 0, 0, 0, fwd);
                            EmitQuadExactUV(mFront, p11, p01, p01 + pH, p11 + pH, 8f/16f, 1, 1, 1, 1, 3f/16f, 8f/16f, 3f/16f, fwd * -1f);
                            EmitQuadExactUV(mSide, p10, p11, p11 + pH, p10 + pH, 15f/16f, 8f/16f, 15f/16f, 1, 2f/16f, 1, 2f/16f, 8f/16f, rgt);
                            EmitQuadExactUV(mSide, p01, p00, p00 + pH, p01 + pH, 15f/16f, 1, 15f/16f, 8f/16f, 2f/16f, 8f/16f, 2f/16f, 1, rgt * -1f);
                            // 3. Tilted reading desk (-22.5 deg facing fwd: lower at front +fwd, higher at back -fwd!)
                            float cosT = 0.9239f, sinT = 0.3827f;
                            Vec3 dFwd = fwd * cosT - upV * sinT; // slope down toward front
                            Vec3 dUp  = fwd * sinT + upV * cosT; // desk normal tilted toward reader
                            Vec3 dOrig = ctr + upV * (12.5f*px) - fwd * (1.2f*px);
                            Vec3 d00 = dOrig - rgt*(8*px) + dFwd*(6.5f*px), d10 = dOrig + rgt*(8*px) + dFwd*(6.5f*px);
                            Vec3 d11 = dOrig + rgt*(8*px) - dFwd*(6.5f*px), d01 = dOrig - rgt*(8*px) - dFwd*(6.5f*px);
                            Vec3 dTh = dUp * (3.5f*px);
                            EmitQuadExactUV(mTop, d00 + dTh, d10 + dTh, d11 + dTh, d01 + dTh, 0, 14f/16f, 1, 14f/16f, 1, 1f/16f, 0, 1f/16f, dUp);
                            EmitQuadExactUV(mBot, d01, d11, d10, d00, 0, 13f/16f, 1, 13f/16f, 1, 0, 0, 0, dUp * -1f);
                            EmitQuadExactUV(mSide, d00, d10, d10 + dTh, d00 + dTh, 0, 4f/16f, 1, 4f/16f, 1, 0, 0, 0, dFwd);
                            EmitQuadExactUV(mSide, d11, d01, d01 + dTh, d11 + dTh, 0, 8f/16f, 1, 8f/16f, 1, 4f/16f, 0, 4f/16f, dFwd * -1f);
                            EmitQuadExactUV(mSide, d10, d11, d11 + dTh, d10 + dTh, 0, 8f/16f, 13f/16f, 8f/16f, 13f/16f, 4f/16f, 0, 4f/16f, rgt);
                            EmitQuadExactUV(mSide, d01, d00, d00 + dTh, d01 + dTh, 0, 8f/16f, 13f/16f, 8f/16f, 13f/16f, 4f/16f, 0, 4f/16f, rgt * -1f);
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z0 + 15*px), MatIdx = MaterialCatalog.CMAT_WOOD });
                        }
                        else if (n == "minecraft:scaffolding")
                        {
                            // True 3D inset scaffolding (eliminates all Z-fighting between adjacent scaffolding blocks and walls!)
                            int mTop = _cat.GetFaceMat(bs, 0, false);
                            int mRim = _cat.RegisterSubRectMat("scaf_rim", "scaffolding_side", 0, 0, 16, 2, 21);
                            int mLeg = _cat.RegisterSubRectMat("scaf_leg", "scaffolding_side", 0, 2, 2, 14, 21);
                            float eps = 0.08f;
                            float sx0 = x0 + eps, sx1 = x1 - eps, sy0 = y0 + eps, sy1 = y1 - eps, sz0 = z0 + eps, sz1 = z1 - eps;
                            // Top 2px platform deck
                            EmitBox6(mTop, mTop, mRim, mRim, mRim, mRim, new Vec3(sx0, sy0, sz1 - 2*px), new Vec3(sx1, sy1, sz1));
                            // 4 solid 2x14x2 bamboo corner posts
                            EmitBox(mLeg, new Vec3(sx0, sy0, sz0), new Vec3(sx0 + 2*px, sy0 + 2*px, sz1 - 2*px));
                            EmitBox(mLeg, new Vec3(sx1 - 2*px, sy0, sz0), new Vec3(sx1, sy0 + 2*px, sz1 - 2*px));
                            EmitBox(mLeg, new Vec3(sx0, sy1 - 2*px, sz0), new Vec3(sx0 + 2*px, sy1, sz1 - 2*px));
                            EmitBox(mLeg, new Vec3(sx1 - 2*px, sy1 - 2*px, sz0), new Vec3(sx1, sy1, sz1 - 2*px));
                            // Bottom horizontal beam rim when floating (no scaffolding below)
                            bool scafBelow = (y > 0 && world[x, y - 1, z].Name == "minecraft:scaffolding");
                            if (!scafBelow)
                                EmitBox6(mTop, mTop, mRim, mRim, mRim, mRim, new Vec3(sx0, sy0, sz0), new Vec3(sx1, sy1, sz0 + 2*px));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z1 - 2*px), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_WOOD });
                        }
                        else if (n == "minecraft:grindstone")
                        {
                            int mRound = _cat.GetFaceMat(bs, 0, false), mPivot = _cat.GetFaceMat(bs, 1, false), mSide = _cat.GetFaceMat(bs, 2, false);
                            // Exact grindstone.json: legs are dark_oak_log (WOOD, not stone!), pivot arms are grindstone_pivot!
                            int mLeg = _cat.RegisterMinecraftMat("dark_oak_log", "dark_oak_log", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                            bool alongX = (bs.Facing == "east" || bs.Facing == "west");
                            float wz0 = (bs.Face == "ceiling") ? z0 : (bs.Face == "wall" ? z0 + 2*px : z0 + 4*px);
                            float wz1 = wz0 + 12*px;
                            if (alongX)
                            {
                                float wx0 = (bs.Face == "wall" && bs.Facing == "east") ? (x0 + 4*px) : (bs.Face == "wall" && bs.Facing == "west" ? x0 : x0 + 2*px);
                                float wx1 = wx0 + 12*px;
                                EmitQuadExactUV(mSide, new Vec3(wx0, y0 + 4*px, wz0), new Vec3(wx1, y0 + 4*px, wz0), new Vec3(wx1, y0 + 4*px, wz1), new Vec3(wx0, y0 + 4*px, wz1), 0, 12f/16f, 12f/16f, 12f/16f, 12f/16f, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mSide, new Vec3(wx1, y1 - 4*px, wz0), new Vec3(wx0, y1 - 4*px, wz0), new Vec3(wx0, y1 - 4*px, wz1), new Vec3(wx1, y1 - 4*px, wz1), 0, 12f/16f, 12f/16f, 12f/16f, 12f/16f, 0, 0, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(mRound, new Vec3(wx1, y0 + 4*px, wz0), new Vec3(wx1, y1 - 4*px, wz0), new Vec3(wx1, y1 - 4*px, wz1), new Vec3(wx1, y0 + 4*px, wz1), 0, 12f/16f, 8f/16f, 12f/16f, 8f/16f, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(mRound, new Vec3(wx0, y1 - 4*px, wz0), new Vec3(wx0, y0 + 4*px, wz0), new Vec3(wx0, y0 + 4*px, wz1), new Vec3(wx0, y1 - 4*px, wz1), 0, 12f/16f, 8f/16f, 12f/16f, 8f/16f, 0, 0, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(mRound, new Vec3(wx0, y0 + 4*px, wz1), new Vec3(wx1, y0 + 4*px, wz1), new Vec3(wx1, y1 - 4*px, wz1), new Vec3(wx0, y1 - 4*px, wz1), 0, 12f/16f, 0, 0, 8f/16f, 0, 8f/16f, 12f/16f, new Vec3(0, 0, 1));
                                EmitQuadExactUV(mRound, new Vec3(wx0, y1 - 4*px, wz0), new Vec3(wx1, y1 - 4*px, wz0), new Vec3(wx1, y0 + 4*px, wz0), new Vec3(wx0, y0 + 4*px, wz0), 0, 12f/16f, 0, 0, 8f/16f, 0, 8f/16f, 12f/16f, new Vec3(0, 0, -1));
                                // Wooden pivot blocks + dark oak legs
                                EmitBoxExactUV(mPivot, new Vec3(xm - 3*px, y0 + 2*px, wz0 + 3*px), new Vec3(xm + 3*px, y0 + 4*px, wz0 + 9*px), 0, 0, 6f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f);
                                EmitBoxExactUV(mPivot, new Vec3(xm - 3*px, y1 - 4*px, wz0 + 3*px), new Vec3(xm + 3*px, y1 - 2*px, wz0 + 9*px), 0, 0, 6f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f);
                                if (bs.Face == "ceiling") { EmitBox(mLeg, new Vec3(xm - 2*px, y0 + 2*px, z1 - 7*px), new Vec3(xm + 2*px, y0 + 4*px, z1)); EmitBox(mLeg, new Vec3(xm - 2*px, y1 - 4*px, z1 - 7*px), new Vec3(xm + 2*px, y1 - 2*px, z1)); }
                                else if (bs.Face == "wall") { float lx0 = (bs.Facing == "east") ? x0 : (x1 - 7*px); EmitBox(mLeg, new Vec3(lx0, y0 + 2*px, zm - 2*px), new Vec3(lx0 + 7*px, y0 + 4*px, zm + 2*px)); EmitBox(mLeg, new Vec3(lx0, y1 - 4*px, zm - 2*px), new Vec3(lx0 + 7*px, y1 - 2*px, zm + 2*px)); }
                                else { EmitBox(mLeg, new Vec3(xm - 2*px, y0 + 2*px, z0), new Vec3(xm + 2*px, y0 + 4*px, z0 + 7*px)); EmitBox(mLeg, new Vec3(xm - 2*px, y1 - 4*px, z0), new Vec3(xm + 2*px, y1 - 2*px, z0 + 7*px)); }
                            }
                            else
                            {
                                float wy0 = (bs.Face == "wall" && bs.Facing == "north") ? (y0 + 4*px) : (bs.Face == "wall" && bs.Facing == "south" ? y0 : y0 + 2*px);
                                float wy1 = wy0 + 12*px;
                                EmitQuadExactUV(mSide, new Vec3(x1 - 4*px, wy0, wz0), new Vec3(x1 - 4*px, wy1, wz0), new Vec3(x1 - 4*px, wy1, wz1), new Vec3(x1 - 4*px, wy0, wz1), 0, 12f/16f, 12f/16f, 12f/16f, 12f/16f, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(mSide, new Vec3(x0 + 4*px, wy1, wz0), new Vec3(x0 + 4*px, wy0, wz0), new Vec3(x0 + 4*px, wy0, wz1), new Vec3(x0 + 4*px, wy1, wz1), 0, 12f/16f, 12f/16f, 12f/16f, 12f/16f, 0, 0, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(mRound, new Vec3(x0 + 4*px, wy0, wz0), new Vec3(x1 - 4*px, wy0, wz0), new Vec3(x1 - 4*px, wy0, wz1), new Vec3(x0 + 4*px, wy0, wz1), 0, 12f/16f, 8f/16f, 12f/16f, 8f/16f, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(mRound, new Vec3(x1 - 4*px, wy1, wz0), new Vec3(x0 + 4*px, wy1, wz0), new Vec3(x0 + 4*px, wy1, wz1), new Vec3(x1 - 4*px, wy1, wz1), 0, 12f/16f, 8f/16f, 12f/16f, 8f/16f, 0, 0, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(mRound, new Vec3(x0 + 4*px, wy0, wz1), new Vec3(x1 - 4*px, wy0, wz1), new Vec3(x1 - 4*px, wy1, wz1), new Vec3(x0 + 4*px, wy1, wz1), 0, 12f/16f, 8f/16f, 12f/16f, 8f/16f, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(mRound, new Vec3(x0 + 4*px, wy1, wz0), new Vec3(x1 - 4*px, wy1, wz0), new Vec3(x1 - 4*px, wy0, wz0), new Vec3(x0 + 4*px, wy0, wz0), 0, 12f/16f, 8f/16f, 12f/16f, 8f/16f, 0, 0, 0, new Vec3(0, 0, -1));
                                EmitBoxExactUV(mPivot, new Vec3(x0 + 2*px, ym - 3*px, wz0 + 3*px), new Vec3(x0 + 4*px, ym + 3*px, wz0 + 9*px), 0, 0, 6f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f);
                                EmitBoxExactUV(mPivot, new Vec3(x1 - 4*px, ym - 3*px, wz0 + 3*px), new Vec3(x1 - 2*px, ym + 3*px, wz0 + 9*px), 0, 0, 6f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f, 8f/16f, 0, 10f/16f, 6f/16f);
                                if (bs.Face == "ceiling") { EmitBox(mLeg, new Vec3(x0 + 2*px, ym - 2*px, z1 - 7*px), new Vec3(x0 + 4*px, ym + 2*px, z1)); EmitBox(mLeg, new Vec3(x1 - 4*px, ym - 2*px, z1 - 7*px), new Vec3(x1 - 2*px, ym + 2*px, z1)); }
                                else if (bs.Face == "wall") { float ly0 = (bs.Facing == "north") ? y0 : (y1 - 7*px); EmitBox(mLeg, new Vec3(x0 + 2*px, ly0, zm - 2*px), new Vec3(x0 + 4*px, ly0 + 7*px, zm + 2*px)); EmitBox(mLeg, new Vec3(x1 - 4*px, ly0, zm - 2*px), new Vec3(x1 - 2*px, ly0 + 7*px, zm + 2*px)); }
                                else { EmitBox(mLeg, new Vec3(x0 + 2*px, ym - 2*px, z0), new Vec3(x0 + 4*px, ym + 2*px, z0 + 7*px)); EmitBox(mLeg, new Vec3(x1 - 4*px, ym - 2*px, z0), new Vec3(x1 - 2*px, ym + 2*px, z0 + 7*px)); }
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + 2*px, y0 + 2*px, z0), Max = new Vec3(x1 - 2*px, y1 - 2*px, z1), MatIdx = MaterialCatalog.CMAT_ROCK });
                        }
                        else if (n == "minecraft:enchanting_table")
                        {
                            float zTop = z0 + 12*px, sv0 = 4f / 16f;
                            int mt = _cat.GetFaceMat(bs, 0, false), mb = _cat.GetFaceMat(bs, 1, false), ms = _cat.GetFaceMat(bs, 2, false);
                            EmitQuadExactUV(mt, new Vec3(x0, y0, zTop), new Vec3(x1, y0, zTop), new Vec3(x1, y1, zTop), new Vec3(x0, y1, zTop), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            EmitQuadExactUV(mb, new Vec3(x0, y1, z0), new Vec3(x1, y1, z0), new Vec3(x1, y0, z0), new Vec3(x0, y0, z0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            EmitQuadExactUV(ms, new Vec3(x1, y0, z0), new Vec3(x1, y1, z0), new Vec3(x1, y1, zTop), new Vec3(x1, y0, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(1, 0, 0));
                            EmitQuadExactUV(ms, new Vec3(x0, y1, z0), new Vec3(x0, y0, z0), new Vec3(x0, y0, zTop), new Vec3(x0, y1, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(-1, 0, 0));
                            EmitQuadExactUV(ms, new Vec3(x0, y0, z0), new Vec3(x1, y0, z0), new Vec3(x1, y0, zTop), new Vec3(x0, y0, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(0, -1, 0));
                            EmitQuadExactUV(ms, new Vec3(x1, y1, z0), new Vec3(x0, y1, z0), new Vec3(x0, y1, zTop), new Vec3(x1, y1, zTop), 0, 1, 1, 1, 1, sv0, 0, sv0, new Vec3(0, 1, 0));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, zTop), MatIdx = MaterialCatalog.CMAT_ROCK });
                        }
                        else if (n == "minecraft:end_portal_frame" ||
                                 n == "minecraft:sculk_sensor" || n == "minecraft:calibrated_sculk_sensor" || n == "minecraft:sculk_shrieker")
                        {
                            float h = (n == "minecraft:end_portal_frame" ? 13*px : 8*px);
                            int mt = _cat.GetFaceMat(bs, 0, false), mb = _cat.GetFaceMat(bs, 1, false), ms = _cat.GetFaceMat(bs, 2, false);
                            EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, y0, z0), new Vec3(x1, y1, z0 + h));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z0 + h), MatIdx = cm });
                        }
                        else if (n == "minecraft:cake")
                        {
                            int mt = _cat.GetFaceMat(bs, 0, false), mb = _cat.GetFaceMat(bs, 1, false), ms = _cat.GetFaceMat(bs, 2, false);
                            EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0 + px, y0 + px, z0), new Vec3(x1 - px, y1 - px, z0 + 8*px));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + px, y0 + px, z0), Max = new Vec3(x1 - px, y1 - px, z0 + 8*px), MatIdx = MaterialCatalog.CMAT_CLOTH });
                        }
                        else if (n == "minecraft:farmland")
                        {
                            int mt = _cat.GetFaceMat(bs, 0, false), ms = _cat.GetFaceMat(bs, 2, false);
                            EmitBox6(mt, ms, ms, ms, ms, ms, new Vec3(x0, y0, z0), new Vec3(x1, y1, z0 + 15*px));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z0 + 15*px), MatIdx = MaterialCatalog.CMAT_DIRT });
                        }
                        else if (n == "minecraft:cactus")
                        {
                            int mt = _cat.GetFaceMat(bs, 0, false), mb = _cat.GetFaceMat(bs, 1, false), ms = _cat.GetFaceMat(bs, 2, false);
                            EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0 + px, y0 + px, z0), new Vec3(x1 - px, y1 - px, z1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + px, y0 + px, z0), Max = new Vec3(x1 - px, y1 - px, z1), MatIdx = MaterialCatalog.CMAT_FOLIAGE });
                        }
                        else if (n == "minecraft:bamboo")
                        {
                            int ms = _cat.GetFaceMat(bs, 2, false);
                            EmitBox(ms, new Vec3(xm - 1.5f*px, ym - 1.5f*px, z0), new Vec3(xm + 1.5f*px, ym + 1.5f*px, z1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 2*px, ym - 2*px, z0), Max = new Vec3(xm + 2*px, ym + 2*px, z1), MatIdx = MaterialCatalog.CMAT_WOOD });
                        }
                        else if (n == "minecraft:brewing_stand")
                        {
                            // Exact brewing_stand.json: 3 cobblestone base plates + central 2x14x2 blaze rod + 3 radial arm/bottle fins!
                            int mBase = _cat.GetFaceMat(bs, 0, false);
                            int mStand = _cat.GetFaceMat(bs, 5, false);
                            int mRodS = _cat.RegisterSubRectMat("brew_rod_s", "brewing_stand", 7, 2, 2, 14, 13);
                            int mRodT = _cat.RegisterSubRectMat("brew_rod_t", "brewing_stand", 7, 7, 2, 2, 13);
                            // 3 cobblestone feet ([9..15, 5..11], [1..7, 1..7], [1..7, 9..15] in MC coords)
                            EmitBoxExactUV(mBase, new Vec3(x0 + 9*px, y1 - 11*px, z0), new Vec3(x0 + 15*px, y1 - 5*px, z0 + 2*px), 9f/16f, 14f/16f, 15f/16f, 1, 9f/16f, 5f/16f, 15f/16f, 11f/16f, 9f/16f, 5f/16f, 15f/16f, 11f/16f);
                            EmitBoxExactUV(mBase, new Vec3(x0 + 1*px, y1 - 7*px, z0),  new Vec3(x0 + 7*px,  y1 - 1*px, z0 + 2*px), 1f/16f, 14f/16f, 7f/16f,  1, 1f/16f, 1f/16f, 7f/16f,  7f/16f,  1f/16f, 1f/16f, 7f/16f,  7f/16f);
                            EmitBoxExactUV(mBase, new Vec3(x0 + 1*px, y1 - 15*px, z0), new Vec3(x0 + 7*px,  y1 - 9*px, z0 + 2*px), 1f/16f, 14f/16f, 7f/16f,  1, 1f/16f, 9f/16f, 7f/16f,  15f/16f, 1f/16f, 9f/16f, 7f/16f,  15f/16f);
                            // Central blaze rod (7..9, 0..14, 7..9)
                            EmitBox6(mRodT, mRodT, mRodS, mRodS, mRodS, mRodS, new Vec3(xm - px, ym - px, z0), new Vec3(xm + px, ym + px, z0 + 14*px));
                            // 3 radial arms + bottles extending 8px from center toward each base plate (UV 0..8/16 x 0..1)
                            float[] armAngles = { 0f, 135f * (float)Math.PI / 180f, 225f * (float)Math.PI / 180f };
                            foreach (float ang in armAngles)
                            {
                                Vec3 outD = new Vec3((float)Math.Cos(ang), (float)Math.Sin(ang), 0);
                                Vec3 armN = new Vec3(-outD.Y, outD.X, 0);
                                Vec3 pIn0 = new Vec3(xm, ym, z0), pOut0 = new Vec3(xm + outD.X * 8*px, ym + outD.Y * 8*px, z0);
                                Vec3 pIn1 = new Vec3(xm, ym, z1), pOut1 = new Vec3(xm + outD.X * 8*px, ym + outD.Y * 8*px, z1);
                                // Outer edge of bottle is at u=0, inner rod attachment at u=8/16
                                EmitQuadExactUV(mStand, pOut0, pIn0, pIn1, pOut1, 0, 1, 8f/16f, 1, 8f/16f, 0, 0, 0, armN);
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + px, y0 + px, z0), Max = new Vec3(x1 - px, y1 - px, z0 + 14*px), MatIdx = MaterialCatalog.CMAT_METAL });
                        }
                        else if (n == "minecraft:bell")
                        {
                            int mTop = _cat.GetFaceMat(bs, 0, false), mBot = _cat.GetFaceMat(bs, 1, false), mSide = _cat.GetFaceMat(bs, 2, false);
                            int mBar = _cat.RegisterMinecraftMat("dark_oak_planks", "dark_oak_planks", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                            int mPost = _cat.RegisterMinecraftMat("stone", "stone", false, false, false, 17, 255, 255, 255, false, 0, null, false);
                            bool alongY = (bs.Facing == "east" || bs.Facing == "west");
                            string att = string.IsNullOrEmpty(bs.Attachment) ? "floor" : bs.Attachment;
                            // Gold bell body using exact UV sub-rects: bell_side (0..8/16 x 0..9/16), bell_top/bottom (0..8/16 x 0..8/16)!
                            float bz0 = z0 + 4*px, bz1 = z0 + 13*px;
                            EmitBoxExactUV(mSide, new Vec3(xm - 3*px, ym - 3*px, bz0 + 2*px), new Vec3(xm + 3*px, ym + 3*px, bz1), 1f/16f, 0, 7f/16f, 7f/16f, 1f/16f, 1f/16f, 7f/16f, 7f/16f, 1f/16f, 1f/16f, 7f/16f, 7f/16f);
                            EmitQuadExactUV(mTop, new Vec3(xm - 3*px, ym - 3*px, bz1 + 0.05f), new Vec3(xm + 3*px, ym - 3*px, bz1 + 0.05f), new Vec3(xm + 3*px, ym + 3*px, bz1 + 0.05f), new Vec3(xm - 3*px, ym + 3*px, bz1 + 0.05f), 0, 8f/16f, 8f/16f, 8f/16f, 8f/16f, 0, 0, 0, new Vec3(0, 0, 1));
                            EmitBoxExactUV(mSide, new Vec3(xm - 4*px, ym - 4*px, bz0), new Vec3(xm + 4*px, ym + 4*px, bz0 + 2*px), 0, 7f/16f, 8f/16f, 9f/16f, 0, 0, 8f/16f, 8f/16f, 0, 0, 8f/16f, 8f/16f);
                            EmitQuadExactUV(mBot, new Vec3(xm - 4*px, ym + 4*px, bz0 - 0.05f), new Vec3(xm + 4*px, ym + 4*px, bz0 - 0.05f), new Vec3(xm + 4*px, ym - 4*px, bz0 - 0.05f), new Vec3(xm - 4*px, ym - 4*px, bz0 - 0.05f), 0, 8f/16f, 8f/16f, 8f/16f, 8f/16f, 0, 0, 0, new Vec3(0, 0, -1));
                            // Support bar & posts matching attachment
                            if (att == "ceiling")
                                EmitBox(mPost, new Vec3(xm - px, ym - px, bz1), new Vec3(xm + px, ym + px, z1));
                            else if (alongY)
                            {
                                EmitBox(mBar, new Vec3(xm - px, y0, z0 + 13*px), new Vec3(xm + px, y1, z0 + 15*px));
                                if (att == "floor") { EmitBox(mPost, new Vec3(xm - 2*px, y0, z0), new Vec3(xm + 2*px, y0 + 2*px, z1)); EmitBox(mPost, new Vec3(xm - 2*px, y1 - 2*px, z0), new Vec3(xm + 2*px, y1, z1)); }
                            }
                            else
                            {
                                EmitBox(mBar, new Vec3(x0, ym - px, z0 + 13*px), new Vec3(x1, ym + px, z0 + 15*px));
                                if (att == "floor") { EmitBox(mPost, new Vec3(x0, ym - 2*px, z0), new Vec3(x0 + 2*px, ym + 2*px, z1)); EmitBox(mPost, new Vec3(x1 - 2*px, ym - 2*px, z0), new Vec3(x1, ym + 2*px, z1)); }
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(xm - 4*px, ym - 4*px, z0 + 4*px), Max = new Vec3(xm + 4*px, ym + 4*px, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                        }
                        else if (n == "minecraft:composter")
                        {
                            int mTop = _cat.GetFaceMat(bs, 0, false), mBot = _cat.GetFaceMat(bs, 1, false), mSide = _cat.GetFaceMat(bs, 2, false);
                            float w = 2*px;
                            // 3D hollow wooden composter: bottom + 4 walls + inner compost fill when level > 0
                            EmitBox6(mBot, mBot, mSide, mSide, mSide, mSide, new Vec3(x0, y0, z0), new Vec3(x1, y1, z0 + w));
                            EmitBox6(mTop, mBot, mSide, mSide, mSide, mSide, new Vec3(x0, y0, z0 + w), new Vec3(x0 + w, y1, z1));
                            EmitBox6(mTop, mBot, mSide, mSide, mSide, mSide, new Vec3(x1 - w, y0, z0 + w), new Vec3(x1, y1, z1));
                            EmitBox6(mTop, mBot, mSide, mSide, mSide, mSide, new Vec3(x0 + w, y0, z0 + w), new Vec3(x1 - w, y0 + w, z1));
                            EmitBox6(mTop, mBot, mSide, mSide, mSide, mSide, new Vec3(x0 + w, y1 - w, z0 + w), new Vec3(x1 - w, y1, z1));
                            if (bs.Level > 0)
                            {
                                int mFill = _cat.GetFaceMat(bs, 5, false);
                                float fz = z0 + (2 + Math.Min(8, bs.Level) * 1.6f) * px;
                                EmitQuadExactUV(mFill, new Vec3(x0 + w, y0 + w, fz), new Vec3(x1 - w, y0 + w, fz), new Vec3(x1 - w, y1 - w, fz), new Vec3(x0 + w, y1 - w, fz), 2f/16f, 14f/16f, 14f/16f, 14f/16f, 14f/16f, 2f/16f, 2f/16f, 2f/16f, new Vec3(0, 0, 1));
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_WOOD });
                        }
                        else if (n.EndsWith("cauldron"))
                        {
                            // Exact cauldron.json: 4 walls (3..16px) + floating inner floor (3..4px) + 4 open L-shaped corner legs (0..3px)!
                            int mTop = _cat.GetFaceMat(bs, 0, false), mBot = _cat.GetFaceMat(bs, 1, false), mSide = _cat.GetFaceMat(bs, 2, false), mIn = _cat.GetFaceMat(bs, 4, false);
                            float w = 2*px, legZ = z0 + 3*px;
                            // Raised inner basin floor (2..14 x 2..14 x 3..4) leaving hollow gap underneath!
                            EmitQuadExactUV(mIn, new Vec3(x0 + w, y0 + w, z0 + 4*px), new Vec3(x1 - w, y0 + w, z0 + 4*px), new Vec3(x1 - w, y1 - w, z0 + 4*px), new Vec3(x0 + w, y1 - w, z0 + 4*px), 2f/16f, 14f/16f, 14f/16f, 14f/16f, 14f/16f, 2f/16f, 2f/16f, 2f/16f, new Vec3(0, 0, 1));
                            EmitQuadExactUV(mIn, new Vec3(x0 + w, y1 - w, legZ), new Vec3(x1 - w, y1 - w, legZ), new Vec3(x1 - w, y0 + w, legZ), new Vec3(x0 + w, y0 + w, legZ), 2f/16f, 14f/16f, 14f/16f, 14f/16f, 14f/16f, 2f/16f, 2f/16f, 2f/16f, new Vec3(0, 0, -1));
                            // 4 walls from z0+3*px to z1
                            EmitBox6(mTop, mIn, mSide, mSide, mSide, mSide, new Vec3(x0, y0, legZ), new Vec3(x0 + w, y1, z1));
                            EmitBox6(mTop, mIn, mSide, mSide, mSide, mSide, new Vec3(x1 - w, y0, legZ), new Vec3(x1, y1, z1));
                            EmitBox6(mTop, mIn, mSide, mSide, mSide, mSide, new Vec3(x0 + w, y0, legZ), new Vec3(x1 - w, y0 + w, z1));
                            EmitBox6(mTop, mIn, mSide, mSide, mSide, mSide, new Vec3(x0 + w, y1 - w, legZ), new Vec3(x1 - w, y1, z1));
                            // 4 L-shaped corner legs from z0 to z0+3*px (leaving authentic 8x3px arches underneath all 4 sides!)
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x0, y0, z0), new Vec3(x0 + 4*px, y0 + w, legZ));
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x0, y0 + w, z0), new Vec3(x0 + w, y0 + 4*px, legZ));
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x1 - 4*px, y0, z0), new Vec3(x1, y0 + w, legZ));
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x1 - w, y0 + w, z0), new Vec3(x1, y0 + 4*px, legZ));
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x0, y1 - w, z0), new Vec3(x0 + 4*px, y1, legZ));
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x0, y1 - 4*px, z0), new Vec3(x0 + w, y1 - w, legZ));
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x1 - 4*px, y1 - w, z0), new Vec3(x1, y1, legZ));
                            EmitBox6(-1, mBot, mSide, mSide, mSide, mSide, new Vec3(x1 - w, y1 - 4*px, z0), new Vec3(x1, y1 - w, legZ));
                            if (n != "minecraft:cauldron")
                            {
                                int mFluid = _cat.GetFaceMat(bs, 5, false);
                                float flZ = (n == "minecraft:lava_cauldron") ? (z0 + 15*px) : (z0 + (6 + Math.Max(1, Math.Min(3, bs.Level)) * 3) * px);
                                EmitQuadExactUV(mFluid, new Vec3(x0 + w, y0 + w, flZ), new Vec3(x1 - w, y0 + w, flZ), new Vec3(x1 - w, y1 - w, flZ), new Vec3(x0 + w, y1 - w, flZ), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_METAL });
                        }
                        else if (n == "minecraft:piston_head")
                        {
                            int mFace = _cat.GetFaceMat(bs, 0, false);
                            int mBack = _cat.RegisterMinecraftMat("piston_top", "piston_top", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                            int mRim  = _cat.RegisterSubRectMat("piston_head_rim", "piston_side", 0, 0, 16, 4, 21);
                            int mArm  = _cat.RegisterSubRectRotated90Mat("piston_arm_wood", "piston_side", 0, 0, 16, 4, 21);
                            float pth = 4*px, r = 2*px;
                            string fc = string.IsNullOrEmpty(bs.Facing) ? "up" : bs.Facing;
                            if (fc == "up")
                            {
                                Vec3 pd = new Vec3(0, 0, 1);
                                EmitBox6Oriented(mFace, mBack, mRim, mRim, mRim, mRim, new Vec3(x0, y0, z1 - pth), new Vec3(x1, y1, z1), pd);
                                EmitBox6Oriented(-1, -1, mArm, mArm, mArm, mArm, new Vec3(xm - r, ym - r, z0 - pth), new Vec3(xm + r, ym + r, z1 - pth), pd);
                            }
                            else if (fc == "down")
                            {
                                Vec3 pd = new Vec3(0, 0, -1);
                                EmitBox6Oriented(mBack, mFace, mRim, mRim, mRim, mRim, new Vec3(x0, y0, z0), new Vec3(x1, y1, z0 + pth), pd);
                                EmitBox6Oriented(-1, -1, mArm, mArm, mArm, mArm, new Vec3(xm - r, ym - r, z0 + pth), new Vec3(xm + r, ym + r, z1 + pth), pd);
                            }
                            else if (fc == "east")
                            {
                                Vec3 pd = new Vec3(1, 0, 0);
                                EmitBox6Oriented(mRim, mRim, mFace, mBack, mRim, mRim, new Vec3(x1 - pth, y0, z0), new Vec3(x1, y1, z1), pd);
                                EmitBox6Oriented(mArm, mArm, -1, -1, mArm, mArm, new Vec3(x0 - pth, ym - r, zm - r), new Vec3(x1 - pth, ym + r, zm + r), pd);
                            }
                            else if (fc == "west")
                            {
                                Vec3 pd = new Vec3(-1, 0, 0);
                                EmitBox6Oriented(mRim, mRim, mBack, mFace, mRim, mRim, new Vec3(x0, y0, z0), new Vec3(x0 + pth, y1, z1), pd);
                                EmitBox6Oriented(mArm, mArm, -1, -1, mArm, mArm, new Vec3(x0 + pth, ym - r, zm - r), new Vec3(x1 + pth, ym + r, zm + r), pd);
                            }
                            else if (fc == "north")
                            {
                                Vec3 pd = new Vec3(0, 1, 0);
                                EmitBox6Oriented(mRim, mRim, mRim, mRim, mBack, mFace, new Vec3(x0, y1 - pth, z0), new Vec3(x1, y1, z1), pd);
                                EmitBox6Oriented(mArm, mArm, mArm, mArm, -1, -1, new Vec3(xm - r, y0 - pth, zm - r), new Vec3(xm + r, y1 - pth, zm + r), pd);
                            }
                            else
                            {
                                Vec3 pd = new Vec3(0, -1, 0);
                                EmitBox6Oriented(mRim, mRim, mRim, mRim, mFace, mBack, new Vec3(x0, y0, z0), new Vec3(x1, y0 + pth, z1), pd);
                                EmitBox6Oriented(mArm, mArm, mArm, mArm, -1, -1, new Vec3(xm - r, y0 + pth, zm - r), new Vec3(xm + r, y1 + pth, zm + r), pd);
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_WOOD });
                        }
                        else if (n == "minecraft:decorated_pot")
                        {
                            // Exact DecoratedPotRenderer geometry & textures (dpot_decorated_pot_base.png 32x32 + dpot_decorated_pot_side.png 16x16 / sherds!)
                            bool hasDpot = _cat.HasTexture("dpot_decorated_pot_base") && _cat.HasTexture("dpot_decorated_pot_side");
                            if (hasDpot)
                            {
                                int mSideDef = _cat.RegisterSubRectMat("dpot_side_plain", "dpot_decorated_pot_side", 1, 0, 14, 16, 17);
                                int mBodyTop = _cat.RegisterSubRectMat("dpot_body_top",   "dpot_decorated_pot_base", 0, 13, 14, 14, 17);
                                int mBodyBot = _cat.RegisterSubRectMat("dpot_body_bot",   "dpot_decorated_pot_base", 14, 13, 14, 14, 17);
                                int mNeck    = _cat.RegisterSubRectMat("dpot_neck",       "dpot_decorated_pot_base", 0, 11, 6, 1, 17);
                                int mRimSide = _cat.RegisterSubRectMat("dpot_rim_side",   "dpot_decorated_pot_base", 0, 8, 8, 3, 17);
                                int mRimTop  = _cat.RegisterSubRectMat("dpot_rim_top",    "dpot_decorated_pot_base", 8, 0, 8, 8, 17);
                                int mRimBot  = _cat.RegisterSubRectMat("dpot_rim_bot",    "dpot_decorated_pot_base", 16, 0, 8, 8, 17);

                                Func<string, int> getSherdMat = sherdId =>
                                {
                                    if (string.IsNullOrEmpty(sherdId)) return mSideDef;
                                    string sn = sherdId.StartsWith("minecraft:") ? sherdId.Substring(10) : sherdId;
                                    if (sn.EndsWith("_pottery_sherd")) sn = sn.Substring(0, sn.Length - 14);
                                    string texKey = "dpot_" + sn + "_pottery_pattern";
                                    if (_cat.HasTexture(texKey))
                                        return _cat.RegisterSubRectMat("dpot_s_" + sn, texKey, 1, 0, 14, 16, 17);
                                    return mSideDef;
                                };

                                int mBack = mSideDef, mLeft = mSideDef, mRight = mSideDef, mFront = mSideDef;
                                if (_vol.DecoratedPotMap.TryGetValue(_vol.BlockKey(x, y, z), out var dpd) && dpd.Sherds != null)
                                {
                                    mBack  = getSherdMat(dpd.Sherds[0]);
                                    mLeft  = getSherdMat(dpd.Sherds[1]);
                                    mRight = getSherdMat(dpd.Sherds[2]);
                                    mFront = getSherdMat(dpd.Sherds[3]);
                                }
                                // Map back/left/right/front to +X (East), -X (West), -Y (South), +Y (North) according to bs.Facing
                                int mPX = mRight, mNX = mLeft, mNY = mBack, mPY = mFront;
                                if (bs.Facing == "south")      { mNY = mFront; mPY = mBack; mPX = mLeft; mNX = mRight; }
                                else if (bs.Facing == "east")  { mPX = mFront; mNX = mBack; mPY = mLeft; mNY = mRight; }
                                else if (bs.Facing == "west")  { mNX = mFront; mPX = mBack; mNY = mLeft; mPY = mRight; }

                                // 14x16x14 pot body [1..15, 0..16, 1..15]
                                EmitBox6FullUV(mBodyTop, mBodyBot, mPX, mNX, mNY, mPY, new Vec3(x0 + px, y0 + px, z0), new Vec3(x1 - px, y1 - px, z1));
                                // 6x1x6 neck [5..11, 16..17, 5..11]
                                EmitBox6FullUV(mNeck, mNeck, mNeck, mNeck, mNeck, mNeck, new Vec3(xm - 3*px, ym - 3*px, z1), new Vec3(xm + 3*px, ym + 3*px, z1 + px));
                                // 8x3x8 top rim [4..12, 17..20, 4..12]
                                EmitBox6FullUV(mRimTop, mRimBot, mRimSide, mRimSide, mRimSide, mRimSide, new Vec3(xm - 4*px, ym - 4*px, z1 + px), new Vec3(xm + 4*px, ym + 4*px, z1 + 4*px));
                            }
                            else
                            {
                                int mPot = _cat.GetFaceMat(bs, 2, false);
                                EmitBox(mPot, new Vec3(x0 + px, y0 + px, z0), new Vec3(x1 - px, y1 - px, z1));
                                EmitBox(mPot, new Vec3(xm - 4*px, ym - 4*px, z1 + px), new Vec3(xm + 4*px, ym + 4*px, z1 + 4*px));
                            }
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0 + px, y0 + px, z0), Max = new Vec3(x1 - px, y1 - px, z1), MatIdx = MaterialCatalog.CMAT_ROCK });
                        }
                        else if (n == "minecraft:pink_petals" || n == "minecraft:leaf_litter" || n == "minecraft:wildflowers")
                        {
                            int mPetals = _cat.GetFaceMat(bs, 0, false);
                            int mStem = (n != "minecraft:leaf_litter") ? _cat.GetFaceMat(bs, 5, false) : -1;
                            int amt = Math.Max(1, Math.Min(4, bs.Amount));
                            float pz = (n == "minecraft:leaf_litter") ? (z0 + 0.9f) : (z0 + 3.0f * px);
                            // 4 quadrants (NW=0, NE=1, SE=2, SW=3) rotated by facing!
                            int rot = (bs.Facing == "east") ? 1 : (bs.Facing == "south" ? 2 : (bs.Facing == "west" ? 3 : 0));
                            // Quadrant bounds in (x0..x1, y0..y1): NW=(x0..xm, ym..y1), NE=(xm..x1, ym..y1), SE=(xm..x1, y0..ym), SW=(x0..xm, y0..ym)
                            float[,] qBounds = {
                                { x0, ym, xm, y1, 0.0f, 0.0f, 0.5f, 0.5f },
                                { xm, ym, x1, y1, 0.5f, 0.0f, 1.0f, 0.5f },
                                { xm, y0, x1, ym, 0.5f, 0.5f, 1.0f, 1.0f },
                                { x0, y0, xm, ym, 0.0f, 0.5f, 0.5f, 1.0f }
                            };
                            for (int qi = 0; qi < amt; qi++)
                            {
                                int q = (qi + rot) & 3;
                                float qx0 = qBounds[q, 0], qy0 = qBounds[q, 1], qx1 = qBounds[q, 2], qy1 = qBounds[q, 3];
                                float u0 = qBounds[q, 4], v0 = qBounds[q, 5], u1 = qBounds[q, 6], v1 = qBounds[q, 7];
                                EmitQuadExactUV(mPetals, new Vec3(qx0, qy0, pz), new Vec3(qx1, qy0, pz), new Vec3(qx1, qy1, pz), new Vec3(qx0, qy1, pz), u0, v1, u1, v1, u1, v0, u0, v0, new Vec3(0, 0, 1));
                                if (mStem >= 0)
                                {
                                    float qxm = (qx0 + qx1) * 0.5f, qym = (qy0 + qy1) * 0.5f, sr = 1.6f * px;
                                    EmitQuadExactUV(mStem, new Vec3(qxm - sr, qym, z0), new Vec3(qxm + sr, qym, z0), new Vec3(qxm + sr, qym, pz), new Vec3(qxm - sr, qym, pz), 0, 7f/16f, 2f/16f, 7f/16f, 2f/16f, 4f/16f, 0, 4f/16f, new Vec3(0, -1, 0));
                                    EmitQuadExactUV(mStem, new Vec3(qxm, qym - sr, z0), new Vec3(qxm, qym + sr, z0), new Vec3(qxm, qym + sr, pz), new Vec3(qxm, qym - sr, pz), 0, 7f/16f, 2f/16f, 7f/16f, 2f/16f, 4f/16f, 0, 4f/16f, new Vec3(1, 0, 0));
                                }
                            }
                        }
                        else if (n == "minecraft:azalea" || n == "minecraft:flowering_azalea")
                        {
                            // Exact template_azalea.json: top+underside canopy (azalea_top), 4 cutout skirts z0+5..16 (azalea_side v=0..11/16), and cutout stem cross (azalea_plant)!
                            int mt = _cat.GetFaceMat(bs, 0, false), ms = _cat.GetFaceMat(bs, 2, false), mPlant = _cat.GetFaceMat(bs, 5, false);
                            float az0 = z0 + 5*px, sv1 = 11f / 16f;
                            EmitQuadExactUV(mt, new Vec3(x0, y0, z1), new Vec3(x1, y0, z1), new Vec3(x1, y1, z1), new Vec3(x0, y1, z1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            EmitQuadExactUV(mt, new Vec3(x0, y1, z1 - 0.1f), new Vec3(x1, y1, z1 - 0.1f), new Vec3(x1, y0, z1 - 0.1f), new Vec3(x0, y0, z1 - 0.1f), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            EmitQuadExactUV(ms, new Vec3(x1, y0, az0), new Vec3(x1, y1, az0), new Vec3(x1, y1, z1), new Vec3(x1, y0, z1), 0, sv1, 1, sv1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                            EmitQuadExactUV(ms, new Vec3(x0, y1, az0), new Vec3(x0, y0, az0), new Vec3(x0, y0, z1), new Vec3(x0, y1, z1), 0, sv1, 1, sv1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                            EmitQuadExactUV(ms, new Vec3(x0, y0, az0), new Vec3(x1, y0, az0), new Vec3(x1, y0, z1), new Vec3(x0, y0, z1), 0, sv1, 1, sv1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                            EmitQuadExactUV(ms, new Vec3(x1, y1, az0), new Vec3(x0, y1, az0), new Vec3(x0, y1, z1), new Vec3(x1, y1, z1), 0, sv1, 1, sv1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                            EmitCross(mPlant, x0 + 0.1f, y0 + 0.1f, z0, x1 - 0.1f, y1 - 0.1f, z1 - 0.1f);
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = MaterialCatalog.CMAT_FOLIAGE });
                        }
                        else
                        {
                            int mt = _cat.GetFaceMat(bs, 0, false), mb = _cat.GetFaceMat(bs, 1, false), ms = _cat.GetFaceMat(bs, 2, false);
                            EmitBox6(mt, mb, ms, ms, ms, ms, new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                            _extraColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0), Max = new Vec3(x1, y1, z1), MatIdx = cm });
                        }
                    }

            // 2b. Scaled / translated / rotated minecraft:block_display entities
            if (_vol.BlockDisplays != null && _vol.BlockDisplays.Count > 0)
            {
                Func<float[], Vec3, Vec3> quatRot = (q, v) =>
                {
                    if (q == null || q.Length < 4) return v;
                    float qx = q[0], qy = q[1], qz = q[2], qw = q[3];
                    float tx = 2f * (qy * v.Z - qz * v.Y);
                    float ty = 2f * (qz * v.X - qx * v.Z);
                    float tz = 2f * (qx * v.Y - qy * v.X);
                    return new Vec3(
                        v.X + qw * tx + (qy * tz - qz * ty),
                        v.Y + qw * ty + (qz * tx - qx * tz),
                        v.Z + qw * tz + (qx * ty - qy * tx));
                };

                foreach (var bd in _vol.BlockDisplays)
                {
                    if (MaterialCatalog.IsAirLike(bd.State.Name)) continue;
                    _curEmissive = WorldLighter.TryGetBlockEmission(bd.State, out _, out _curEmR, out _curEmG, out _curEmB);
                    float yawRad = -bd.Yaw * (float)Math.PI / 180.0f;
                    float cosY = (float)Math.Cos(yawRad), sinY = (float)Math.Sin(yawRad);
                    float pitRad = bd.Pitch * (float)Math.PI / 180.0f;
                    float cosP = (float)Math.Cos(pitRad), sinP = (float)Math.Sin(pitRad);

                    Func<Vec3, Vec3> xform = lp =>
                    {
                        Vec3 mp;
                        if (bd.Matrix16 != null && bd.Matrix16.Length >= 16)
                        {
                            var m = bd.Matrix16;
                            mp = new Vec3(
                                m[0]*lp.X + m[1]*lp.Y + m[2]*lp.Z + m[3],
                                m[4]*lp.X + m[5]*lp.Y + m[6]*lp.Z + m[7],
                                m[8]*lp.X + m[9]*lp.Y + m[10]*lp.Z + m[11]);
                        }
                        else
                        {
                            Vec3 p1 = quatRot(bd.RightRot, lp);
                            Vec3 p2 = new Vec3(p1.X * bd.Sx, p1.Y * bd.Sy, p1.Z * bd.Sz);
                            Vec3 p3 = quatRot(bd.LeftRot, p2);
                            mp = new Vec3(p3.X + bd.Tx, p3.Y + bd.Ty, p3.Z + bd.Tz);
                        }
                        if (Math.Abs(bd.Pitch) > 1e-3f)
                            mp = new Vec3(mp.X, mp.Y * cosP - mp.Z * sinP, mp.Y * sinP + mp.Z * cosP);
                        if (Math.Abs(bd.Yaw) > 1e-3f)
                            mp = new Vec3(mp.X * cosY + mp.Z * sinY, mp.Y, -mp.X * sinY + mp.Z * cosY);
                        return new Vec3(MxToWx(bd.X + mp.X), MzToWy(bd.Z + mp.Z), MyToWz(bd.Y + mp.Y));
                    };

                    // Helper: emit any local [lx0..lx1, ly0..ly1, lz0..lz1] box transformed into world space with proper side orientation!
                    Action<float, float, float, float, float, float, int[], Vec3> emitLocalBox = (lx0, ly0, lz0, lx1, ly1, lz1, faceMats, topDirWorld) =>
                    {
                        var c = new Vec3[2, 2, 2];
                        Vec3 ctr = new Vec3(0, 0, 0);
                        float[] xs = { lx0, lx1 }, ys = { ly0, ly1 }, zs = { lz0, lz1 };
                        for (int ix = 0; ix < 2; ix++)
                            for (int iy = 0; iy < 2; iy++)
                                for (int iz = 0; iz < 2; iz++)
                                {
                                    c[ix, iy, iz] = xform(new Vec3(xs[ix], ys[iy], zs[iz]));
                                    ctr = ctr + c[ix, iy, iz] * 0.125f;
                                }
                        Action<int, Vec3, Vec3, Vec3, Vec3, bool> emitF = (fi, a, b, cc, d, orient) =>
                        {
                            int mat = faceMats[fi];
                            if (mat < 0) return;
                            Vec3 fc = (a + b + cc + d) * 0.25f;
                            Vec3 nrm = Vec3.Cross(b - a, d - a);
                            bool flip = Vec3.Dot(nrm, fc - ctr) < 0f;
                            Vec3 qa = flip ? b : a, qb = flip ? a : b, qc = flip ? d : cc, qd = flip ? cc : d;
                            Vec3 qn = (flip ? (nrm * -1f) : nrm).Normalized();
                            if (orient && topDirWorld.Length() > 0.1f && Math.Abs(Vec3.Dot(qn, topDirWorld)) < 0.5f)
                                EmitQuadOriented(mat, qa, qb, qc, qd, qn, topDirWorld);
                            else
                                EmitQuadExactUV(mat, qa, qb, qc, qd, 0, 1, 1, 1, 1, 0, 0, 0, qn);
                        };
                        emitF(0, c[0, 1, 1], c[1, 1, 1], c[1, 1, 0], c[0, 1, 0], true);  // Top (+Y_mc)
                        emitF(1, c[0, 0, 0], c[1, 0, 0], c[1, 0, 1], c[0, 0, 1], true);  // Bot (-Y_mc)
                        emitF(2, c[1, 0, 1], c[1, 0, 0], c[1, 1, 0], c[1, 1, 1], true);  // East (+X_mc)
                        emitF(3, c[0, 0, 0], c[0, 0, 1], c[0, 1, 1], c[0, 1, 0], true);  // West (-X_mc)
                        emitF(4, c[1, 0, 0], c[0, 0, 0], c[0, 1, 0], c[1, 1, 0], true);  // North (-Z_mc)
                        emitF(5, c[0, 0, 1], c[1, 0, 1], c[1, 1, 1], c[0, 1, 1], true);  // South (+Z_mc)
                    };

                    // Compute world-space orientation vector for directional blocks (pistons, barrels, command blocks, logs/pillars)
                    Vec3 bOrig = xform(new Vec3(0, 0, 0));
                    Vec3 dirX = (xform(new Vec3(1, 0, 0)) - bOrig).Normalized();
                    Vec3 dirY = (xform(new Vec3(0, 1, 0)) - bOrig).Normalized();
                    Vec3 dirZ = (xform(new Vec3(0, 0, 1)) - bOrig).Normalized();
                    string bdn = bd.State.Name;
                    Vec3 orientTop = new Vec3(0, 0, 0);
                    if (bdn == "minecraft:piston" || bdn == "minecraft:sticky_piston" || bdn == "minecraft:barrel" ||
                        bdn == "minecraft:dispenser" || bdn == "minecraft:dropper" || bdn == "minecraft:observer" ||
                        bdn == "minecraft:crafter" || bdn.EndsWith("command_block") || bdn.EndsWith("shulker_box"))
                    {
                        string fc = string.IsNullOrEmpty(bd.State.Facing) ? "up" : bd.State.Facing;
                        orientTop = (fc == "up") ? dirY : (fc == "down" ? dirY * -1f : (fc == "east" ? dirX : (fc == "west" ? dirX * -1f : (fc == "north" ? dirZ * -1f : dirZ))));
                    }
                    else if (MaterialCatalog.IsAxisPillar(bdn))
                    {
                        string ax = string.IsNullOrEmpty(bd.State.Axis) ? "y" : bd.State.Axis;
                        orientTop = (ax == "x") ? dirX : (ax == "z" ? dirZ : dirY);
                    }

                    if (bdn == "minecraft:piston_head")
                    {
                        int mFace = _cat.GetFaceMat(bd.State, 0, false);
                        int mBack = _cat.RegisterMinecraftMat("piston_top", "piston_top", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                        int mRim  = _cat.RegisterSubRectMat("piston_head_rim", "piston_side", 0, 0, 16, 4, 21);
                        // Rotate the 16x4 piston_side wood strip 90 deg so the 16px wood grain runs ALONG the shaft!
                        int mArm  = _cat.RegisterSubRectRotated90Mat("piston_arm_wood", "piston_side", 0, 0, 16, 4, 21);
                        int[] fAllArm = { mArm, mArm, mArm, mArm, mArm, mArm };
                        string fc = string.IsNullOrEmpty(bd.State.Facing) ? "up" : bd.State.Facing;
                        Vec3 hOrient = (fc == "up") ? dirY : (fc == "down" ? dirY * -1f : (fc == "east" ? dirX : (fc == "west" ? dirX * -1f : (fc == "north" ? dirZ * -1f : dirZ))));
                        float pth = 0.25f, r0 = 0.375f, r1 = 0.625f;
                        int[] fPlate = { mRim, mRim, mRim, mRim, mRim, mRim };
                        // Exact template_piston_head.json: 4px wooden head plate + 16px wooden shaft extending 4px (-0.25) into piston_inner!
                        if (fc == "up")         { fPlate[0] = mFace; fPlate[1] = mBack; emitLocalBox(0, 1 - pth, 0, 1, 1, 1, fPlate, hOrient); emitLocalBox(r0, -0.25f, r0, r1, 1 - pth, r1, fAllArm, hOrient); }
                        else if (fc == "down")  { fPlate[1] = mFace; fPlate[0] = mBack; emitLocalBox(0, 0, 0, 1, pth, 1, fPlate, hOrient);     emitLocalBox(r0, pth, r0, r1, 1.25f, r1, fAllArm, hOrient); }
                        else if (fc == "east")  { fPlate[2] = mFace; fPlate[3] = mBack; emitLocalBox(1 - pth, 0, 0, 1, 1, 1, fPlate, hOrient); emitLocalBox(-0.25f, r0, r0, 1 - pth, r1, r1, fAllArm, hOrient); }
                        else if (fc == "west")  { fPlate[3] = mFace; fPlate[2] = mBack; emitLocalBox(0, 0, 0, pth, 1, 1, fPlate, hOrient);     emitLocalBox(pth, r0, r0, 1.25f, r1, r1, fAllArm, hOrient); }
                        else if (fc == "north") { fPlate[4] = mFace; fPlate[5] = mBack; emitLocalBox(0, 0, 0, 1, 1, pth, fPlate, hOrient);     emitLocalBox(r0, r0, pth, r1, r1, 1.25f, fAllArm, hOrient); }
                        else                    { fPlate[5] = mFace; fPlate[4] = mBack; emitLocalBox(0, 0, 1 - pth, 1, 1, 1, fPlate, hOrient); emitLocalBox(r0, r0, -0.25f, r1, r1, 1 - pth, fAllArm, hOrient); }
                    }
                    else if ((bdn == "minecraft:piston" || bdn == "minecraft:sticky_piston") && bd.State.Extended)
                    {
                        // Extended piston body uses ONLY the 12px stone base of piston_side (rows 4..16, no wooden collar!)
                        int mExtSide = _cat.RegisterSubRectMat("piston_ext_side", "piston_side", 0, 4, 16, 12, 17);
                        int[] fm = new int[6];
                        string fc = string.IsNullOrEmpty(bd.State.Facing) ? "up" : bd.State.Facing;
                        for (int fi = 0; fi < 6; fi++)
                        {
                            bool isF = (fc == "up" && fi == 0) || (fc == "down" && fi == 1) || (fc == "east" && fi == 2) || (fc == "west" && fi == 3) || (fc == "north" && fi == 4) || (fc == "south" && fi == 5);
                            bool isB = (fc == "up" && fi == 1) || (fc == "down" && fi == 0) || (fc == "east" && fi == 3) || (fc == "west" && fi == 2) || (fc == "north" && fi == 5) || (fc == "south" && fi == 4);
                            fm[fi] = (isF || isB) ? _cat.GetFaceMat(bd.State, fi, false) : mExtSide;
                        }
                        if (fc == "up")         emitLocalBox(0, 0, 0, 1, 0.75f, 1, fm, orientTop);
                        else if (fc == "down")  emitLocalBox(0, 0.25f, 0, 1, 1, 1, fm, orientTop);
                        else if (fc == "east")  emitLocalBox(0, 0, 0, 0.75f, 1, 1, fm, orientTop);
                        else if (fc == "west")  emitLocalBox(0.25f, 0, 0, 1, 1, 1, fm, orientTop);
                        else if (fc == "north") emitLocalBox(0, 0, 0.25f, 1, 1, 1, fm, orientTop);
                        else                    emitLocalBox(0, 0, 0, 1, 1, 0.75f, fm, orientTop);
                    }
                    else if (bdn.EndsWith("_button"))
                    {
                        int m = _cat.GetFaceMat(bd.State, 0, false);
                        int[] fm = { m, m, m, m, m, m };
                        float lx0, ly0, lz0, lx1, ly1, lz1;
                        float p2 = 2f / 16f, p5 = 5f / 16f, p6 = 6f / 16f, p10 = 10f / 16f, p11 = 11f / 16f, p14 = 14f / 16f;
                        string face = string.IsNullOrEmpty(bd.State.Face) ? "wall" : bd.State.Face;
                        string fc = string.IsNullOrEmpty(bd.State.Facing) ? "north" : bd.State.Facing;
                        if (face == "floor" || face == "ceiling")
                        {
                            ly0 = (face == "floor") ? 0f : p14;
                            ly1 = (face == "floor") ? p2 : 1f;
                            if (fc == "east" || fc == "west") { lx0 = p6; lx1 = p10; lz0 = p5; lz1 = p11; }
                            else                              { lx0 = p5; lx1 = p11; lz0 = p6; lz1 = p10; }
                        }
                        else
                        {
                            ly0 = p6; ly1 = p10;
                            if (fc == "east")       { lx0 = 0f;  lx1 = p2;  lz0 = p5;  lz1 = p11; }
                            else if (fc == "west")  { lx0 = p14; lx1 = 1f;  lz0 = p5;  lz1 = p11; }
                            else if (fc == "south") { lx0 = p5;  lx1 = p11; lz0 = 0f;  lz1 = p2;  }
                            else                    { lx0 = p5;  lx1 = p11; lz0 = p14; lz1 = 1f;  }
                        }
                        emitLocalBox(lx0, ly0, lz0, lx1, ly1, lz1, fm, orientTop);
                    }
                    else if (bdn.EndsWith("_pressure_plate"))
                    {
                        int m = _cat.GetFaceMat(bd.State, 0, false);
                        int[] fm = { m, m, m, m, m, m };
                        emitLocalBox(1f / 16f, 0f, 1f / 16f, 15f / 16f, 1f / 16f, 15f / 16f, fm, orientTop);
                    }
                    else if (MaterialCatalog.IsCarpet(bdn))
                    {
                        int[] fm = new int[6];
                        for (int fi = 0; fi < 6; fi++) fm[fi] = _cat.GetFaceMat(bd.State, fi, false);
                        emitLocalBox(0f, 0f, 0f, 1f, 1f / 16f, 1f, fm, orientTop);
                    }
                    else if (MaterialCatalog.IsSlab(bdn) && bd.State.Type != "double")
                    {
                        int[] fm = new int[6];
                        for (int fi = 0; fi < 6; fi++) fm[fi] = _cat.GetFaceMat(bd.State, fi, false);
                        float sy0 = (bd.State.Type == "top") ? 0.5f : 0f;
                        emitLocalBox(0f, sy0, 0f, 1f, sy0 + 0.5f, 1f, fm, orientTop);
                    }
                    else if (MaterialCatalog.IsTrapdoor(bdn))
                    {
                        int m = _cat.GetFaceMat(bd.State, 0, false);
                        int[] fm = { m, m, m, m, m, m };
                        float tth = 3f / 16f;
                        if (!bd.State.Open)
                        {
                            float ty0 = (bd.State.Half == "top") ? (1f - tth) : 0f;
                            emitLocalBox(0f, ty0, 0f, 1f, ty0 + tth, 1f, fm, orientTop);
                        }
                        else
                        {
                            string fc = string.IsNullOrEmpty(bd.State.Facing) ? "north" : bd.State.Facing;
                            if (fc == "east")       emitLocalBox(0f, 0f, 0f, tth, 1f, 1f, fm, orientTop);
                            else if (fc == "west")  emitLocalBox(1f - tth, 0f, 0f, 1f, 1f, 1f, fm, orientTop);
                            else if (fc == "south") emitLocalBox(0f, 0f, 0f, 1f, 1f, tth, fm, orientTop);
                            else                    emitLocalBox(0f, 0f, 1f - tth, 1f, 1f, 1f, fm, orientTop);
                        }
                    }
                    else if (bdn == "minecraft:end_rod" || bdn.Contains("lightning_rod"))
                    {
                        int m = _cat.GetFaceMat(bd.State, 2, false);
                        int[] fm = { m, m, m, m, m, m };
                        emitLocalBox(6f / 16f, 0f, 6f / 16f, 10f / 16f, 1f, 10f / 16f, fm, orientTop);
                    }
                    else
                    {
                        int[] fm = new int[6];
                        for (int fi = 0; fi < 6; fi++) fm[fi] = _cat.GetFaceMat(bd.State, fi, false);
                        emitLocalBox(0, 0, 0, 1, 1, 1, fm, orientTop);
                    }
                }

                // 2b2. Item Displays (minecraft:item_display - 3D voxel-extruded 2D items + 3D block items!)
                foreach (var ide in _vol.ItemDisplays)
                {
                    if (string.IsNullOrEmpty(ide.ItemId) || ide.ItemId == "minecraft:air") continue;
                    _curEmissive = false;
                    float yawRad = -ide.Yaw * (float)Math.PI / 180.0f;
                    float cosY = (float)Math.Cos(yawRad), sinY = (float)Math.Sin(yawRad);
                    float pitRad = ide.Pitch * (float)Math.PI / 180.0f;
                    float cosP = (float)Math.Cos(pitRad), sinP = (float)Math.Sin(pitRad);

                    bool flipItemY180 = !string.Equals(ide.DisplayMode, "fixed", StringComparison.OrdinalIgnoreCase) &&
                                        !string.Equals(ide.DisplayMode, "head", StringComparison.OrdinalIgnoreCase);

                    Func<Vec3, Vec3> xformItem = lp =>
                    {
                        // Minecraft ItemDisplayRenderer rotates items 180 deg around Y (cancelled by 'fixed'/'head' display transforms)
                        if (flipItemY180) lp = new Vec3(-lp.X, lp.Y, -lp.Z);
                        Vec3 mp;
                        if (ide.Matrix16 != null && ide.Matrix16.Length >= 16)
                        {
                            var m = ide.Matrix16;
                            mp = new Vec3(
                                m[0]*lp.X + m[1]*lp.Y + m[2]*lp.Z + m[3],
                                m[4]*lp.X + m[5]*lp.Y + m[6]*lp.Z + m[7],
                                m[8]*lp.X + m[9]*lp.Y + m[10]*lp.Z + m[11]);
                        }
                        else
                        {
                            Vec3 p1 = quatRot(ide.RightRot, lp);
                            Vec3 p2 = new Vec3(p1.X * ide.Sx, p1.Y * ide.Sy, p1.Z * ide.Sz);
                            Vec3 p3 = quatRot(ide.LeftRot, p2);
                            mp = new Vec3(p3.X + ide.Tx, p3.Y + ide.Ty, p3.Z + ide.Tz);
                        }
                        if (Math.Abs(ide.Pitch) > 1e-3f)
                            mp = new Vec3(mp.X, mp.Y * cosP - mp.Z * sinP, mp.Y * sinP + mp.Z * cosP);
                        if (Math.Abs(ide.Yaw) > 1e-3f)
                            mp = new Vec3(mp.X * cosY + mp.Z * sinY, mp.Y, -mp.X * sinY + mp.Z * cosY);
                        return new Vec3(MxToWx(ide.X + mp.X), MzToWy(ide.Z + mp.Z), MyToWz(ide.Y + mp.Y));
                    };

                    string shortItem = ide.ItemId.StartsWith("minecraft:") ? ide.ItemId.Substring(10) : ide.ItemId;
                    string itemTexKey = "item_" + shortItem;
                    if (_cat.HasTexture(itemTexKey))
                    {
                        int mItem = _cat.RegisterItemDisplayMat(itemTexKey);
                        byte[] rawRgba = _cat.TexLoader.LoadPngRGBAFull(itemTexKey, out int iw, out int ih);
                        if (ih > iw && iw > 0) ih = iw;
                        float hz = 1f / 32f; // 1px thick centered at z=0 ([-1/32..+1/32])

                        // Front (+Z_local) and Back (-Z_local) item faces spanning [-0.5..+0.5]
                        Action<Vec3, Vec3, Vec3, Vec3, float, float, float, float, float, float, float, float, Vec3> emitOriented =
                            (pa, pb, pc, pd, ua, va, ub, vb, uc, vc, ud, vd, refOut) =>
                            {
                                Vec3 nrm = Vec3.Cross(pb - pa, pd - pa);
                                if (Vec3.Dot(nrm, refOut) < 0f)
                                    EmitQuadExactUV(mItem, pb, pa, pd, pc, ub, vb, ua, va, ud, vd, uc, vc, (nrm * -1f).Normalized());
                                else
                                    EmitQuadExactUV(mItem, pa, pb, pc, pd, ua, va, ub, vb, uc, vc, ud, vd, nrm.Normalized());
                            };

                        Vec3 ctrW = xformItem(new Vec3(0, 0, 0));
                        Vec3 outFront = (xformItem(new Vec3(0, 0, hz)) - ctrW).Normalized();
                        Vec3 outBack = outFront * -1f;

                        // Front face (z = +hz)
                        emitOriented(
                            xformItem(new Vec3(-0.5f, -0.5f, hz)), xformItem(new Vec3(0.5f, -0.5f, hz)),
                            xformItem(new Vec3(0.5f, 0.5f, hz)),   xformItem(new Vec3(-0.5f, 0.5f, hz)),
                            0, 1, 1, 1, 1, 0, 0, 0, outFront);
                        // Back face (z = -hz)
                        emitOriented(
                            xformItem(new Vec3(0.5f, -0.5f, -hz)),  xformItem(new Vec3(-0.5f, -0.5f, -hz)),
                            xformItem(new Vec3(-0.5f, 0.5f, -hz)),  xformItem(new Vec3(0.5f, 0.5f, -hz)),
                            1, 1, 0, 1, 0, 0, 1, 0, outBack);

                        // True 3D pixel silhouette extrusion (only boundary edges of opaque pixels -> chunky 3D books/tools!)
                        if (iw > 0 && iw <= 32 && ih > 0 && ih <= 32)
                        {
                            Func<int, int, bool> isOpaque = (px2, py2) =>
                                px2 >= 0 && px2 < iw && py2 >= 0 && py2 < ih && rawRgba[(py2 * iw + px2) * 4 + 3] >= 128;
                            Vec3 outRight = (xformItem(new Vec3(0.5f, 0, 0)) - ctrW).Normalized();
                            Vec3 outUp = (xformItem(new Vec3(0, 0.5f, 0)) - ctrW).Normalized();

                            for (int py2 = 0; py2 < ih; py2++)
                            {
                                float lyTop = 0.5f - (float)py2 / ih;
                                float lyBot = 0.5f - (float)(py2 + 1) / ih;
                                float vMid = (py2 + 0.5f) / ih;
                                for (int px2 = 0; px2 < iw; px2++)
                                {
                                    if (!isOpaque(px2, py2)) continue;
                                    float lx0 = -0.5f + (float)px2 / iw;
                                    float lx1 = -0.5f + (float)(px2 + 1) / iw;
                                    float uMid = (px2 + 0.5f) / iw;

                                    if (!isOpaque(px2 - 1, py2)) // Left edge (-X)
                                        emitOriented(xformItem(new Vec3(lx0, lyBot, -hz)), xformItem(new Vec3(lx0, lyBot, hz)), xformItem(new Vec3(lx0, lyTop, hz)), xformItem(new Vec3(lx0, lyTop, -hz)), uMid, vMid, uMid, vMid, uMid, vMid, uMid, vMid, outRight * -1f);
                                    if (!isOpaque(px2 + 1, py2)) // Right edge (+X)
                                        emitOriented(xformItem(new Vec3(lx1, lyBot, hz)), xformItem(new Vec3(lx1, lyBot, -hz)), xformItem(new Vec3(lx1, lyTop, -hz)), xformItem(new Vec3(lx1, lyTop, hz)), uMid, vMid, uMid, vMid, uMid, vMid, uMid, vMid, outRight);
                                    if (!isOpaque(px2, py2 - 1)) // Top edge (+Y)
                                        emitOriented(xformItem(new Vec3(lx0, lyTop, hz)), xformItem(new Vec3(lx1, lyTop, hz)), xformItem(new Vec3(lx1, lyTop, -hz)), xformItem(new Vec3(lx0, lyTop, -hz)), uMid, vMid, uMid, vMid, uMid, vMid, uMid, vMid, outUp);
                                    if (!isOpaque(px2, py2 + 1)) // Bottom edge (-Y)
                                        emitOriented(xformItem(new Vec3(lx0, lyBot, -hz)), xformItem(new Vec3(lx1, lyBot, -hz)), xformItem(new Vec3(lx1, lyBot, hz)), xformItem(new Vec3(lx0, lyBot, hz)), uMid, vMid, uMid, vMid, uMid, vMid, uMid, vMid, outUp * -1f);
                                }
                            }
                        }
                    }
                    else
                    {
                        // 3D Block item (centered [-0.5..+0.5]^3)
                        var bState = new BlockState { Name = ide.ItemId.Contains(":") ? ide.ItemId : ("minecraft:" + ide.ItemId), Facing = "north", Axis = "y", Layers = 1 };
                        var c = new Vec3[2, 2, 2];
                        Vec3 ctr = new Vec3(0, 0, 0);
                        float[] hs = { -0.5f, 0.5f };
                        for (int ix = 0; ix < 2; ix++)
                            for (int iy = 0; iy < 2; iy++)
                                for (int iz = 0; iz < 2; iz++)
                                {
                                    c[ix, iy, iz] = xformItem(new Vec3(hs[ix], hs[iy], hs[iz]));
                                    ctr = ctr + c[ix, iy, iz] * 0.125f;
                                }
                        Action<int, Vec3, Vec3, Vec3, Vec3> emitF = (fi, a, b, cc, d) =>
                        {
                            int mat = _cat.GetFaceMat(bState, fi, false);
                            if (mat < 0) return;
                            Vec3 fc = (a + b + cc + d) * 0.25f;
                            Vec3 nrm = Vec3.Cross(b - a, d - a);
                            bool flip = Vec3.Dot(nrm, fc - ctr) < 0f;
                            Vec3 qa = flip ? b : a, qb = flip ? a : b, qc = flip ? d : cc, qd = flip ? cc : d;
                            EmitQuadExactUV(mat, qa, qb, qc, qd, 0, 1, 1, 1, 1, 0, 0, 0, (flip ? (nrm * -1f) : nrm).Normalized());
                        };
                        emitF(0, c[0, 1, 1], c[1, 1, 1], c[1, 1, 0], c[0, 1, 0]);
                        emitF(1, c[0, 0, 0], c[1, 0, 0], c[1, 0, 1], c[0, 0, 1]);
                        emitF(2, c[1, 0, 1], c[1, 0, 0], c[1, 1, 0], c[1, 1, 1]);
                        emitF(3, c[0, 0, 0], c[0, 0, 1], c[0, 1, 1], c[0, 1, 0]);
                        emitF(4, c[1, 0, 0], c[0, 0, 0], c[0, 1, 0], c[1, 1, 0]);
                        emitF(5, c[0, 0, 1], c[1, 0, 1], c[1, 1, 1], c[0, 1, 1]);
                    }
                }

                // 2b3. Text Displays (minecraft:text_display - crisp rendered floating/mounted text!)
                foreach (var tde in _vol.TextDisplays)
                {
                    if (string.IsNullOrWhiteSpace(tde.Text)) continue;
                    _curEmissive = true; _curEmR = 1f; _curEmG = 1f; _curEmB = 1f;
                    int mText = _cat.RegisterTextDisplayMat(tde, out float wb, out float hb);
                    float yawRad = -tde.Yaw * (float)Math.PI / 180.0f;
                    float cosY = (float)Math.Cos(yawRad), sinY = (float)Math.Sin(yawRad);
                    float pitRad = tde.Pitch * (float)Math.PI / 180.0f;
                    float cosP = (float)Math.Cos(pitRad), sinP = (float)Math.Sin(pitRad);

                    Func<Vec3, Vec3> xformText = lp =>
                    {
                        Vec3 mp;
                        if (tde.Matrix16 != null && tde.Matrix16.Length >= 16)
                        {
                            var m = tde.Matrix16;
                            mp = new Vec3(
                                m[0]*lp.X + m[1]*lp.Y + m[2]*lp.Z + m[3],
                                m[4]*lp.X + m[5]*lp.Y + m[6]*lp.Z + m[7],
                                m[8]*lp.X + m[9]*lp.Y + m[10]*lp.Z + m[11]);
                        }
                        else
                        {
                            Vec3 p1 = quatRot(tde.RightRot, lp);
                            Vec3 p2 = new Vec3(p1.X * tde.Sx, p1.Y * tde.Sy, p1.Z * tde.Sz);
                            Vec3 p3 = quatRot(tde.LeftRot, p2);
                            mp = new Vec3(p3.X + tde.Tx, p3.Y + tde.Ty, p3.Z + tde.Tz);
                        }
                        if (Math.Abs(tde.Pitch) > 1e-3f)
                            mp = new Vec3(mp.X, mp.Y * cosP - mp.Z * sinP, mp.Y * sinP + mp.Z * cosP);
                        if (Math.Abs(tde.Yaw) > 1e-3f)
                            mp = new Vec3(mp.X * cosY + mp.Z * sinY, mp.Y, -mp.X * sinY + mp.Z * cosY);
                        return new Vec3(MxToWx(tde.X + mp.X), MzToWy(tde.Z + mp.Z), MyToWz(tde.Y + mp.Y));
                    };

                    // Text display local plane: centered horizontally [-wb/2..+wb/2], anchored at bottom [0..hb]
                    float hw = wb * 0.5f;
                    Vec3 p0 = xformText(new Vec3(-hw, 0f, 0f));
                    Vec3 p1 = xformText(new Vec3( hw, 0f, 0f));
                    Vec3 p2 = xformText(new Vec3( hw, hb, 0f));
                    Vec3 p3 = xformText(new Vec3(-hw, hb, 0f));
                    Vec3 nrm = Vec3.Cross(p1 - p0, p3 - p0).Normalized();
                    EmitQuadExactUV(mText, p0, p1, p2, p3, 0, 1, 1, 1, 1, 0, 0, 0, nrm);
                }
                _curEmissive = false;
            }

            // 2c. Waterlogged block fluid overlay (Z-fight-free, exact quadrant stair-wall check, seamless height-step walls!)
            {
                _curEmissive = false;
                var waterState = new BlockState { Name = "minecraft:water", Level = 0 };
                int mWater = -1;
                Func<int, int, int, bool> hasWaterAt = (wx2, wy2, wz2) =>
                {
                    if (wx2 < 0 || wx2 >= WX || wy2 < 0 || wy2 >= WY || wz2 < 0 || wz2 >= WZ) return false;
                    var wb = world[wx2, wy2, wz2];
                    return wb.Name == "minecraft:water" || wb.Waterlogged;
                };
                Func<int, int, int, float> waterHeightAt = (wx2, wy2, wz2) =>
                {
                    if (wx2 < 0 || wx2 >= WX || wy2 < 0 || wy2 >= WY || wz2 < 0 || wz2 >= WZ) return -1f;
                    var wb = world[wx2, wy2, wz2];
                    if (wb.Name != "minecraft:water" && !wb.Waterlogged) return -1f;
                    if (hasWaterAt(wx2, wy2 + 1, wz2) || (wb.Name == "minecraft:water" && (wb.Level & 8) != 0)) return _s;
                    if (wb.Name == "minecraft:water") return _s * Math.Max(0.14f, (8.0f - (wb.Level & 7)) / 9.0f);
                    return _s * (8.0f / 9.0f);
                };
                int dxE = _cfg.MirrorX ? -1 : 1;
                const float wEps = 0.14f;
                for (int x = 0; x < WX; x++)
                    for (int y = 0; y < WY; y++)
                        for (int z = 0; z < WZ; z++)
                        {
                            var bs = world[x, y, z];
                            if (!bs.Waterlogged || bs.Name == "minecraft:water") continue;
                            if (mWater < 0) mWater = _cat.GetFaceMat(waterState, 0, false);
                            string bn = bs.Name;
                            float x0 = Math.Min(MxToWx(x), MxToWx(x + 1)), x1 = Math.Max(MxToWx(x), MxToWx(x + 1));
                            float y0 = MzToWy(z + 1), y1 = MzToWy(z);
                            float z0 = MyToWz(y), zm = z0 + _s * 0.5f;
                            bool waterAbove = hasWaterAt(x, y + 1, z);
                            float wh = waterAbove ? _s : (_s * (8.0f / 9.0f));

                            // Determine solid-covered sides & vertical span of waterlogged slabs/stairs so water never bleeds or Z-fights!
                            bool isSlab = MaterialCatalog.IsSlab(bn);
                            bool isStair = MaterialCatalog.IsStairs(bn);
                            bool isTopHalf = (isSlab && bs.Type == "top") || (isStair && bs.Half == "top");
                            float wZBot = (isSlab && !isTopHalf) || (isStair && !isTopHalf) ? (zm + 0.05f) : z0;
                            float wZTop = (isSlab && isTopHalf) ? (zm - 0.05f) : (z0 + wh);
                            if (wZTop <= wZBot + 0.1f) continue;

                            bool solidPX = false, solidNX = false, solidPY = false, solidNY = false;
                            if (isStair)
                            {
                                // Exact 4-quadrant check matching Pass 1 stair geometry so outer_left/outer_right stay open!
                                bool qNE = false, qNW = false, qSE = false, qSW = false;
                                string sh = bs.Shape ?? "straight";
                                string fc = bs.Facing ?? "north";
                                if (fc == "north") { qNE = true; qNW = true; if (sh == "outer_left") qNE = false; else if (sh == "outer_right") qNW = false; else if (sh == "inner_left") qSW = true; else if (sh == "inner_right") qSE = true; }
                                else if (fc == "south") { qSE = true; qSW = true; if (sh == "outer_left") qSW = false; else if (sh == "outer_right") qSE = false; else if (sh == "inner_left") qNE = true; else if (sh == "inner_right") qNW = true; }
                                else if (fc == "east") { qNE = true; qSE = true; if (sh == "outer_left") qSE = false; else if (sh == "outer_right") qNE = false; else if (sh == "inner_left") qNW = true; else if (sh == "inner_right") qSW = true; }
                                else { qNW = true; qSW = true; if (sh == "outer_left") qNW = false; else if (sh == "outer_right") qSW = false; else if (sh == "inner_left") qSE = true; else if (sh == "inner_right") qNE = true; }
                                solidPX = qNE && qSE;
                                solidNX = qNW && qSW;
                                solidPY = qNE && qNW;
                                solidNY = qSE && qSW;
                            }

                            float hPX = waterHeightAt(x + dxE, y, z), hNX = waterHeightAt(x - dxE, y, z);
                            float hPY = waterHeightAt(x, y, z - 1),   hNY = waterHeightAt(x, y, z + 1);
                            bool wPX = hPX >= 0f, wNX = hNX >= 0f, wPY = hPY >= 0f, wNY = hNY >= 0f;

                            // Never inset edges that touch adjacent water/waterlogged blocks (unless genuinely blocked by full stair wall)
                            float ix0 = wNX ? x0 : (solidNX ? x0 + wEps : x0);
                            float ix1 = wPX ? x1 : (solidPX ? x1 - wEps : x1);
                            float iy0 = wNY ? y0 : (solidNY ? y0 + wEps : y0);
                            float iy1 = wPY ? y1 : (solidPY ? y1 - wEps : y1);

                            if (!waterAbove && !(isSlab && isTopHalf) && !(isStair && isTopHalf))
                                EmitQuad(mWater, new Vec3(ix0, iy0, wZTop), new Vec3(ix1, iy0, wZTop), new Vec3(ix1, iy1, wZTop), new Vec3(ix0, iy1, wZTop), new Vec3(0, 0, 1));

                            // Side faces: emit whenever open to non-opaque neighbor AND neighbor water height < our top (closes step gaps!)
                            Action<bool, int, int, int, float, Vec3, Vec3, Vec3> emitWlSide = (isSolidSide, nx, ny, nz, nbH, p0, p1, norm) =>
                            {
                                if (isSolidSide) return;
                                if (nx < 0 || nx >= WX || ny < 0 || ny >= WY || nz < 0 || nz >= WZ) return;
                                if (IsBlockOpaqueAt(world, WX, WY, WZ, nx, ny, nz)) return;
                                float zLow = (nbH >= 0f) ? Math.Max(wZBot, z0 + nbH) : wZBot;
                                if (zLow >= wZTop - 0.05f) return;
                                // Inset slightly only when exposed to air (not stepping onto adjacent water)
                                Vec3 offV = (nbH < 0f) ? (norm * -wEps) : new Vec3(0, 0, 0);
                                EmitQuad(mWater, new Vec3(p0.X + offV.X, p0.Y + offV.Y, zLow), new Vec3(p1.X + offV.X, p1.Y + offV.Y, zLow),
                                    new Vec3(p1.X + offV.X, p1.Y + offV.Y, wZTop), new Vec3(p0.X + offV.X, p0.Y + offV.Y, wZTop), norm);
                            };
                            emitWlSide(solidPX, x + dxE, y, z, hPX, new Vec3(ix1, iy0, 0), new Vec3(ix1, iy1, 0), new Vec3(1, 0, 0));
                            emitWlSide(solidNX, x - dxE, y, z, hNX, new Vec3(ix0, iy1, 0), new Vec3(ix0, iy0, 0), new Vec3(-1, 0, 0));
                            emitWlSide(solidPY, x, y, z - 1,   hPY, new Vec3(ix1, iy1, 0), new Vec3(ix0, iy1, 0), new Vec3(0, 1, 0));
                            emitWlSide(solidNY, x, y, z + 1,   hNY, new Vec3(ix0, iy0, 0), new Vec3(ix1, iy0, 0), new Vec3(0, -1, 0));
                        }
            }

            // 2c2. Armor Stands (minecraft:armor_stand with base plate, wooden frame, poses, and full UV-mapped armor!)
            if (_vol.ArmorStands != null && _vol.ArmorStands.Count > 0)
            {
                _curEmissive = false;
                int mStand = _cat.RegisterArmorStandMat();

                Func<string, string> resolveArmorMaterial = (itemId) =>
                {
                    if (string.IsNullOrEmpty(itemId)) return null;
                    string s = itemId.StartsWith("minecraft:") ? itemId.Substring(10).ToLowerInvariant() : itemId.ToLowerInvariant();
                    if (s == "turtle_helmet") return "turtle_scute";
                    if (s.StartsWith("leather_")) return "leather";
                    if (s.StartsWith("chainmail_")) return "chainmail";
                    if (s.StartsWith("iron_")) return "iron";
                    if (s.StartsWith("golden_")) return "gold";
                    if (s.StartsWith("diamond_")) return "diamond";
                    if (s.StartsWith("netherite_")) return "netherite";
                    if (s.StartsWith("copper_")) return "copper";
                    return null;
                };

                foreach (var astd in _vol.ArmorStands)
                {
                    float yawRad = -astd.Yaw * (float)Math.PI / 180.0f;
                    float cosY = (float)Math.Cos(yawRad), sinY = (float)Math.Sin(yawRad);
                    float bodyScale = astd.Small ? 0.5f : 1.0f;

                    // Transform a point in MC model pixels (relative to feet center (0,0,0), +Y up, +Z front, +X stand-left)
                    // with optional per-limb pivot + XYZ Euler Pose (degrees) into IW4 world space
                    Func<Vec3, Vec3, float[], float, Vec3> toWorldPx = (pPx, pivPx, poseDeg, sc) =>
                    {
                        float lx = (pPx.X - pivPx.X);
                        float ly = (pPx.Y - pivPx.Y);
                        float lz = (pPx.Z - pivPx.Z);
                        if (poseDeg != null && poseDeg.Length >= 3)
                        {
                            // Minecraft Pose Euler order: X (pitch), Y (yaw), Z (roll) in degrees
                            float rx = poseDeg[0] * (float)Math.PI / 180f;
                            float ry = poseDeg[1] * (float)Math.PI / 180f;
                            float rz = poseDeg[2] * (float)Math.PI / 180f;
                            if (Math.Abs(rx) > 1e-4f) { float c = (float)Math.Cos(rx), s = (float)Math.Sin(rx); float ny = ly * c - lz * s, nz = ly * s + lz * c; ly = ny; lz = nz; }
                            if (Math.Abs(ry) > 1e-4f) { float c = (float)Math.Cos(ry), s = (float)Math.Sin(ry); float nx = lx * c + lz * s, nz = -lx * s + lz * c; lx = nx; lz = nz; }
                            if (Math.Abs(rz) > 1e-4f) { float c = (float)Math.Cos(rz), s = (float)Math.Sin(rz); float nx = lx * c - ly * s, ny = lx * s + ly * c; lx = nx; ly = ny; }
                        }
                        float mx = (lx + pivPx.X) * sc / 16.0f;
                        float my = (ly + pivPx.Y) * sc / 16.0f;
                        float mz = (lz + pivPx.Z) * sc / 16.0f;
                        float wx = mx * cosY + mz * sinY;
                        float wz = -mx * sinY + mz * cosY;
                        return new Vec3(MxToWx(astd.X + wx), MzToWy(astd.Z + wz), MyToWz(astd.Y + my));
                    };

                    // Emit a standard Minecraft box-UV cuboid from texture sheet (texW x texH)
                    void emitMcBox(int mat, float x0, float y0, float z0, float x1, float y1, float z1,
                        float u0, float v0, float du, float dv, float dd, float texW, float texH,
                        Vec3 piv, float[] pose, float sc, bool mirrorX)
                    {
                            if (mat < 0) return;
                            var c = new Vec3[2, 2, 2];
                            float[] xs = { x0, x1 }, ys = { y0, y1 }, zs = { z0, z1 };
                            Vec3 ctr = new Vec3(0, 0, 0);
                            for (int ix = 0; ix < 2; ix++)
                                for (int iy = 0; iy < 2; iy++)
                                    for (int iz = 0; iz < 2; iz++)
                                    {
                                        c[ix, iy, iz] = toWorldPx(new Vec3(xs[ix], ys[iy], zs[iz]), piv, pose, sc);
                                        ctr = ctr + c[ix, iy, iz] * 0.125f;
                                    }
                            Action<Vec3, Vec3, Vec3, Vec3, float, float, float, float> emitF = (a, b, cc, d, ua, va, ub, vb) =>
                            {
                                float fa0 = ua / texW, fb0 = ub / texW, fv0 = va / texH, fv1 = vb / texH;
                                Vec3 fc = (a + b + cc + d) * 0.25f;
                                Vec3 nrm = Vec3.Cross(b - a, d - a);
                                bool flip = Vec3.Dot(nrm, fc - ctr) < 0f;
                                Vec3 qn = (flip ? (nrm * -1f) : nrm).Normalized();
                                // Quad corners: a=BL, b=BR, cc=TR, d=TL -> UV: (fa0,fv1),(fb0,fv1),(fb0,fv0),(fa0,fv0)
                                if (!flip) EmitQuadExactUV(mat, a, b, cc, d, fa0, fv1, fb0, fv1, fb0, fv0, fa0, fv0, qn);
                                else       EmitQuadExactUV(mat, b, a, d, cc, fb0, fv1, fa0, fv1, fa0, fv0, fb0, fv0, qn);
                            };
                            // Standard Minecraft cuboid UV faces:
                            // Top (+Y): (u0+dd, v0) -> (u0+dd+du, v0+dd)
                            // Bot (-Y): (u0+dd+du, v0) -> (u0+dd+2*du, v0+dd)
                            // Front (+Z): (u0+dd, v0+dd) -> (u0+dd+du, v0+dd+dv)
                            // Back (-Z):  (u0+2*dd+du, v0+dd) -> (u0+2*dd+2*du, v0+dd+dv)
                            // Right (-X): (u0, v0+dd) -> (u0+dd, v0+dd+dv)
                            // Left (+X):  (u0+dd+du, v0+dd) -> (u0+2*dd+du, v0+dd+dv)
                            float fU0 = mirrorX ? (u0 + dd + du) : (u0 + dd);
                            float fU1 = mirrorX ? (u0 + dd)      : (u0 + dd + du);
                            float bU0 = mirrorX ? (u0 + 2 * dd + 2 * du) : (u0 + 2 * dd + du);
                            float bU1 = mirrorX ? (u0 + 2 * dd + du)     : (u0 + 2 * dd + 2 * du);
                            float rU0 = mirrorX ? (u0 + 2 * dd + du) : u0;
                            float rU1 = mirrorX ? (u0 + dd + du)     : (u0 + dd);
                            float lU0 = mirrorX ? (u0 + dd) : (u0 + dd + du);
                            float lU1 = mirrorX ? u0        : (u0 + 2 * dd + du);

                            emitF(c[0, 1, 1], c[1, 1, 1], c[1, 1, 0], c[0, 1, 0], fU0, v0, fU1, v0 + dd);                                     // Top (+Y)
                            emitF(c[0, 0, 0], c[1, 0, 0], c[1, 0, 1], c[0, 0, 1], u0 + dd + du, v0, u0 + dd + 2 * du, v0 + dd);               // Bot (-Y)
                            emitF(c[0, 0, 1], c[1, 0, 1], c[1, 1, 1], c[0, 1, 1], fU0, v0 + dd, fU1, v0 + dd + dv);                           // Front (+Z)
                            emitF(c[1, 0, 0], c[0, 0, 0], c[0, 1, 0], c[1, 1, 0], bU0, v0 + dd, bU1, v0 + dd + dv);                           // Back (-Z)
                            emitF(c[0, 0, 0], c[0, 0, 1], c[0, 1, 1], c[0, 1, 0], rU0, v0 + dd, rU1, v0 + dd + dv);                           // Right (-X)
                            emitF(c[1, 0, 1], c[1, 0, 0], c[1, 1, 0], c[1, 1, 1], lU0, v0 + dd, lU1, v0 + dd + dv);                           // Left (+X)
                    }

                    Vec3 zeroPiv = new Vec3(0, 0, 0);
                    Vec3 headPiv = new Vec3(0, 24, 0);
                    Vec3 bodyPiv = new Vec3(0, 24, 0);
                    Vec3 rArmPiv = new Vec3(-5, 22, 0);
                    Vec3 lArmPiv = new Vec3(5, 22, 0);
                    Vec3 rLegPiv = new Vec3(-2, 12, 0);
                    Vec3 lLegPiv = new Vec3(2, 12, 0);

                    // 1. Stone base plate (12x1x12 px)
                    if (!astd.NoBasePlate && !astd.Invisible)
                        emitMcBox(mStand, -6, 0, -6, 6, 1, 6, 0, 32, 12, 1, 12, 64, 64, zeroPiv, null, 1.0f, false);

                    // 2. Wooden armor stand frame
                    if (!astd.Invisible)
                    {
                        emitMcBox(mStand, -3, 1, -1, -1, 12, 1, 8, 0, 2, 11, 2, 64, 64, rLegPiv, astd.RightLegPose, bodyScale, false);
                        emitMcBox(mStand,  1, 1, -1,  3, 12, 1, 40, 16, 2, 11, 2, 64, 64, lLegPiv, astd.LeftLegPose, bodyScale, false);
                        emitMcBox(mStand, -4, 12, -1, 4, 14, 1, 0, 48, 8, 2, 2, 64, 64, bodyPiv, astd.BodyPose, bodyScale, false);
                        emitMcBox(mStand, -3, 14, -1, -1, 21, 1, 16, 0, 2, 7, 2, 64, 64, bodyPiv, astd.BodyPose, bodyScale, false);
                        emitMcBox(mStand,  1, 14, -1,  3, 21, 1, 48, 16, 2, 7, 2, 64, 64, bodyPiv, astd.BodyPose, bodyScale, false);
                        emitMcBox(mStand, -6, 21, -1.5f, 6, 24, 1.5f, 0, 26, 12, 3, 3, 64, 64, bodyPiv, astd.BodyPose, bodyScale, false);
                        emitMcBox(mStand, -1, 24, -1, 1, 31, 1, 0, 0, 2, 7, 2, 64, 64, headPiv, astd.HeadPose, bodyScale, false);
                        if (astd.ShowArms)
                        {
                            emitMcBox(mStand, -7, 12, -1, -5, 24, 1, 24, 0, 2, 12, 2, 64, 64, rArmPiv, astd.RightArmPose, bodyScale, false);
                            emitMcBox(mStand,  5, 12, -1,  7, 24, 1, 32, 16, 2, 12, 2, 64, 64, lArmPiv, astd.LeftArmPose, bodyScale, false);
                        }
                    }

                    // 3. Equipped Armor Pieces (exact 64x32 Minecraft HumanoidArmorModel UV boxes!)
                    if (astd.Head != null && !string.IsNullOrEmpty(astd.Head.Id))
                    {
                        string am = resolveArmorMaterial(astd.Head.Id);
                        if (am != null)
                        {
                            int mHelm = _cat.RegisterArmorLayerMat(am, false, astd.Head.DyedColor);
                            float inf = 1.0f;
                            emitMcBox(mHelm, -4 - inf, 24 - inf, -4 - inf, 4 + inf, 32 + inf, 4 + inf, 0, 0, 8, 8, 8, 64, 32, headPiv, astd.HeadPose, bodyScale, false);
                        }
                        else
                        {
                            // Block/pumpkin/head worn on the head slot!
                            var hbs = new BlockState { Name = astd.Head.Id, Facing = "south" };
                            int mHeadBlk = _cat.GetFaceMat(hbs, 2, false);
                            emitMcBox(mHeadBlk, -4.5f, 24f, -4.5f, 4.5f, 33f, 4.5f, 0, 0, 16, 16, 16, 16, 16, headPiv, astd.HeadPose, bodyScale, false);
                        }
                    }
                    if (astd.Chest != null && !string.IsNullOrEmpty(astd.Chest.Id))
                    {
                        string am = resolveArmorMaterial(astd.Chest.Id);
                        if (am != null)
                        {
                            int mChest = _cat.RegisterArmorLayerMat(am, false, astd.Chest.DyedColor);
                            float inf = 1.0f;
                            emitMcBox(mChest, -4 - inf, 12 - inf, -2 - inf, 4 + inf, 24 + inf, 2 + inf, 16, 16, 8, 12, 4, 64, 32, bodyPiv, astd.BodyPose, bodyScale, false);
                            emitMcBox(mChest, -8 - inf, 12 - inf, -2 - inf, -4 + inf, 24 + inf, 2 + inf, 40, 16, 4, 12, 4, 64, 32, rArmPiv, astd.RightArmPose, bodyScale, false);
                            emitMcBox(mChest,  4 - inf, 12 - inf, -2 - inf,  8 + inf, 24 + inf, 2 + inf, 40, 16, 4, 12, 4, 64, 32, lArmPiv, astd.LeftArmPose, bodyScale, true);
                        }
                    }
                    if (astd.Legs != null && !string.IsNullOrEmpty(astd.Legs.Id))
                    {
                        string am = resolveArmorMaterial(astd.Legs.Id);
                        if (am != null)
                        {
                            int mLegs = _cat.RegisterArmorLayerMat(am, true, astd.Legs.DyedColor);
                            float inf = 0.5f;
                            emitMcBox(mLegs, -4 - inf, 12 - inf, -2 - inf, 4 + inf, 24 + inf, 2 + inf, 16, 16, 8, 12, 4, 64, 32, bodyPiv, astd.BodyPose, bodyScale, false);
                            emitMcBox(mLegs, -4 - inf, 0 - inf, -2 - inf, 0 + inf, 12 + inf, 2 + inf, 0, 16, 4, 12, 4, 64, 32, rLegPiv, astd.RightLegPose, bodyScale, false);
                            emitMcBox(mLegs,  0 - inf, 0 - inf, -2 - inf, 4 + inf, 12 + inf, 2 + inf, 0, 16, 4, 12, 4, 64, 32, lLegPiv, astd.LeftLegPose, bodyScale, true);
                        }
                    }
                    if (astd.Feet != null && !string.IsNullOrEmpty(astd.Feet.Id))
                    {
                        string am = resolveArmorMaterial(astd.Feet.Id);
                        if (am != null)
                        {
                            int mBoots = _cat.RegisterArmorLayerMat(am, false, astd.Feet.DyedColor);
                            float inf = 1.0f;
                            emitMcBox(mBoots, -4 - inf, 0 - inf, -2 - inf, 0 + inf, 12 + inf, 2 + inf, 0, 16, 4, 12, 4, 64, 32, rLegPiv, astd.RightLegPose, bodyScale, false);
                            emitMcBox(mBoots,  0 - inf, 0 - inf, -2 - inf, 4 + inf, 12 + inf, 2 + inf, 0, 16, 4, 12, 4, 64, 32, lLegPiv, astd.LeftLegPose, bodyScale, true);
                        }
                    }
                }
            }

            // 2d. Paintings (exact 3D thickness, variant dimensions from painting_variant/*.json, and front+back textures!)
            if (_vol.Paintings.Count > 0)
            {
                _curEmissive = false;
                int mBack = _cat.RegisterPaintingMat("back");
                float th = _s / 16.0f; // 1/16 block thickness (2.25 units)
                float off = 0.08f; // anti-Z-fight wall separation
                foreach (var pt in _vol.Paintings)
                {
                    string assetId = pt.Variant;
                    int pw = 1, ph = 1;
                    if (_cat.TryGetPaintingVariant(pt.Variant, out var vinfo))
                    {
                        assetId = vinfo.AssetId;
                        pw = Math.Max(1, vinfo.Width);
                        ph = Math.Max(1, vinfo.Height);
                    }
                    int mFront = _cat.RegisterPaintingMat(assetId);
                    // Facing: 0=South(+Z_mc -> -Y_iw4), 1=West(-X_mc -> -X_iw4), 2=North(-Z_mc -> +Y_iw4), 3=East(+X_mc -> +X_iw4)
                    Vec3 nrm;
                    if (pt.Facing == 1)      nrm = new Vec3(_cfg.MirrorX ? 1f : -1f, 0, 0);
                    else if (pt.Facing == 2) nrm = new Vec3(0, 1, 0);
                    else if (pt.Facing == 3) nrm = new Vec3(_cfg.MirrorX ? -1f : 1f, 0, 0);
                    else                     nrm = new Vec3(0, -1, 0);
                    Vec3 up = new Vec3(0, 0, 1);
                    Vec3 rgt = Vec3.Cross(up, nrm).Normalized();
                    Vec3 ctr = new Vec3(MxToWx(pt.X), MzToWy(pt.Z), MyToWz(pt.Y));
                    // pt.X/Y/Z is already centered on the painting thickness (0.5px off wall); push slightly outward off wall
                    Vec3 cBack = ctr - nrm * (th * 0.5f - off);
                    Vec3 cFront = cBack + nrm * th;
                    float hw = pw * _s * 0.5f - 0.05f;
                    float hh = ph * _s * 0.5f - 0.05f;

                    Vec3 fBL = cFront - rgt * hw - up * hh, fBR = cFront + rgt * hw - up * hh;
                    Vec3 fTR = cFront + rgt * hw + up * hh, fTL = cFront - rgt * hw + up * hh;
                    Vec3 bBL = cBack - rgt * hw - up * hh,  bBR = cBack + rgt * hw - up * hh;
                    Vec3 bTR = cBack + rgt * hw + up * hh,  bTL = cBack - rgt * hw + up * hh;

                    // Front painting artwork
                    EmitQuadExactUV(mFront, fBL, fBR, fTR, fTL, 0, 1, 1, 1, 1, 0, 0, 0, nrm);
                    // Wooden back & 4 1px frame rim edges
                    EmitQuadExactUV(mBack, bBR, bBL, bTL, bTR, 0, 1, 1, 1, 1, 0, 0, 0, nrm * -1f);
                    EmitQuadExactUV(mBack, fTL, fTR, bTR, bTL, 0, 1f/16f, 1, 1f/16f, 1, 0, 0, 0, up);
                    EmitQuadExactUV(mBack, bBL, bBR, fBR, fBL, 0, 1f/16f, 1, 1f/16f, 1, 0, 0, 0, up * -1f);
                    EmitQuadExactUV(mBack, fBR, bBR, bTR, fTR, 0, 1, 1f/16f, 1, 1f/16f, 0, 0, 0, rgt);
                    EmitQuadExactUV(mBack, bBL, fBL, fTL, bTL, 0, 1, 1f/16f, 1, 1f/16f, 0, 0, 0, rgt * -1f);
                }
            }

            // 3. Skybox enclosure
            _curEmissive = false;
            res.BxMin = Math.Min(MxToWx(0), MxToWx(WX));
            res.BxMax = Math.Max(MxToWx(0), MxToWx(WX));
            res.ByMin = MzToWy(WZ);
            res.ByMax = MzToWy(0);
            res.BzMin = MyToWz(0);
            res.BzMax = MyToWz(WY);

            float skyX0 = res.BxMin - 400, skyX1 = res.BxMax + 400;
            float skyY0 = res.ByMin - 400, skyY1 = res.ByMax + 400;
            float skyZ0 = res.BzMin - 200, skyZ1 = res.BzMax + 1100;
            int skyMat = _cat.RegisterSkyMat();
            EmitQuad(skyMat, new Vec3(skyX0, skyY1, skyZ1), new Vec3(skyX1, skyY1, skyZ1), new Vec3(skyX1, skyY0, skyZ1), new Vec3(skyX0, skyY0, skyZ1), new Vec3(0, 0, -1));
            EmitQuad(skyMat, new Vec3(skyX0, skyY0, skyZ0), new Vec3(skyX1, skyY0, skyZ0), new Vec3(skyX1, skyY1, skyZ0), new Vec3(skyX0, skyY1, skyZ0), new Vec3(0, 0, 1));
            EmitQuad(skyMat, new Vec3(skyX0, skyY0, skyZ0), new Vec3(skyX0, skyY1, skyZ0), new Vec3(skyX0, skyY1, skyZ1), new Vec3(skyX0, skyY0, skyZ1), new Vec3(1, 0, 0));
            EmitQuad(skyMat, new Vec3(skyX1, skyY1, skyZ0), new Vec3(skyX1, skyY0, skyZ0), new Vec3(skyX1, skyY0, skyZ1), new Vec3(skyX1, skyY1, skyZ1), new Vec3(-1, 0, 0));
            EmitQuad(skyMat, new Vec3(skyX1, skyY0, skyZ0), new Vec3(skyX0, skyY0, skyZ0), new Vec3(skyX0, skyY0, skyZ1), new Vec3(skyX1, skyY0, skyZ1), new Vec3(0, 1, 0));
            EmitQuad(skyMat, new Vec3(skyX0, skyY1, skyZ0), new Vec3(skyX1, skyY1, skyZ0), new Vec3(skyX1, skyY1, skyZ1), new Vec3(skyX0, skyY1, skyZ1), new Vec3(0, -1, 0));

            // 4. Greedy-merged collision boxes for opaque cubes + barriers + merged extra boxes + perimeter
            var solidGrid = new int[WX, WY, WZ];
            var colMatCache = new Dictionary<string, int>(256);
            for (int x = 0; x < WX; x++)
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                    {
                        if (opaqueGrid[x, y, z])
                        {
                            string bn = world[x, y, z].Name;
                            if (!colMatCache.TryGetValue(bn, out int cmId)) { cmId = MaterialCatalog.BlockColMat(bn) + 1; colMatCache[bn] = cmId; }
                            solidGrid[x, y, z] = cmId;
                        }
                        else if (world[x, y, z].Name == "minecraft:barrier")
                        {
                            solidGrid[x, y, z] = MaterialCatalog.CMAT_SKY + 1;
                        }
                    }

            Func<bool, List<ColBox>> greedyMergeSolid = ignoreMatDiff =>
            {
                var boxes = new List<ColBox>();
                var vis = new bool[WX, WY, WZ];
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                        for (int x = 0; x < WX; x++)
                        {
                            int m1 = solidGrid[x, y, z];
                            if (m1 == 0 || vis[x, y, z]) continue;
                            bool isSky = (m1 == MaterialCatalog.CMAT_SKY + 1);
                            Func<int, bool> match = mv => mv != 0 && (ignoreMatDiff ? ((mv == MaterialCatalog.CMAT_SKY + 1) == isSky) : (mv == m1));
                            int w = 1; while (x + w < WX && match(solidGrid[x + w, y, z]) && !vis[x + w, y, z]) w++;
                            int d = 1;
                            while (z + d < WZ)
                            {
                                bool ok = true;
                                for (int ix = 0; ix < w; ix++) if (!match(solidGrid[x + ix, y, z + d]) || vis[x + ix, y, z + d]) { ok = false; break; }
                                if (!ok) break; d++;
                            }
                            int h = 1;
                            while (y + h < WY)
                            {
                                bool ok = true;
                                for (int iz = 0; iz < d && ok; iz++)
                                    for (int ix = 0; ix < w; ix++)
                                        if (!match(solidGrid[x + ix, y + h, z + iz]) || vis[x + ix, y + h, z + iz]) { ok = false; break; }
                                if (!ok) break; h++;
                            }
                            for (int iy = 0; iy < h; iy++)
                                for (int iz = 0; iz < d; iz++)
                                    for (int ix = 0; ix < w; ix++)
                                        vis[x + ix, y + iy, z + iz] = true;

                            float bx0 = Math.Min(MxToWx(x), MxToWx(x + w)), bx1 = Math.Max(MxToWx(x), MxToWx(x + w));
                            boxes.Add(new ColBox
                            {
                                Min = new Vec3(bx0, MzToWy(z + d), MyToWz(y)),
                                Max = new Vec3(bx1, MzToWy(z), MyToWz(y + h)),
                                MatIdx = m1 - 1
                            });
                        }
                return boxes;
            };

            var mergedExtra = MergeExtraColBoxes(_extraColBoxes);
            var solidBoxes = greedyMergeSolid(false);
            if (solidBoxes.Count + mergedExtra.Count > 45000)
            {
                int prevCnt = solidBoxes.Count;
                solidBoxes = greedyMergeSolid(true);
                log?.Invoke($"Large map collision optimization: merged speckled solid terrain from {prevCnt:N0} -> {solidBoxes.Count:N0} brushes to stay safely under IW4x 65,535 brush limit.");
            }
            res.ColBoxes.AddRange(solidBoxes);
            res.ColBoxes.AddRange(mergedExtra);

            // 4b. Greedy-merged lava hazard AABBs (used by GSC lavaDamageMonitor to burn players who touch lava!)
            var lavaGrid = new bool[WX, WY, WZ];
            bool anyLava = false;
            for (int x = 0; x < WX; x++)
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                        if (world[x, y, z].Name == "minecraft:lava") { lavaGrid[x, y, z] = true; anyLava = true; }
            if (anyLava)
            {
                var lVis = new bool[WX, WY, WZ];
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                        for (int x = 0; x < WX; x++)
                        {
                            if (!lavaGrid[x, y, z] || lVis[x, y, z]) continue;
                            int w = 1; while (x + w < WX && lavaGrid[x + w, y, z] && !lVis[x + w, y, z]) w++;
                            int d = 1;
                            while (z + d < WZ)
                            {
                                bool ok = true;
                                for (int ix = 0; ix < w; ix++) if (!lavaGrid[x + ix, y, z + d] || lVis[x + ix, y, z + d]) { ok = false; break; }
                                if (!ok) break; d++;
                            }
                            int h = 1;
                            while (y + h < WY)
                            {
                                bool ok = true;
                                for (int iz = 0; iz < d && ok; iz++)
                                    for (int ix = 0; ix < w; ix++)
                                        if (!lavaGrid[x + ix, y + h, z + iz] || lVis[x + ix, y + h, z + iz]) { ok = false; break; }
                                if (!ok) break; h++;
                            }
                            for (int iy = 0; iy < h; iy++)
                                for (int iz = 0; iz < d; iz++)
                                    for (int ix = 0; ix < w; ix++)
                                        lVis[x + ix, y + iy, z + iz] = true;
                            float lx0 = Math.Min(MxToWx(x), MxToWx(x + w)), lx1 = Math.Max(MxToWx(x), MxToWx(x + w));
                            res.LavaBoxes.Add(new ColBox
                            {
                                Min = new Vec3(lx0, MzToWy(z + d), MyToWz(y)),
                                Max = new Vec3(lx1, MzToWy(z), MyToWz(y + h)),
                                MatIdx = 0
                            });
                        }
            }

            // 4c. Greedy-merged water swimming/buoyancy AABBs (includes minecraft:water AND waterlogged blocks!)
            var waterGrid = new bool[WX, WY, WZ];
            bool anyWater = false;
            for (int x = 0; x < WX; x++)
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                        if (world[x, y, z].Name == "minecraft:water" || world[x, y, z].Waterlogged) { waterGrid[x, y, z] = true; anyWater = true; }
            if (anyWater)
            {
                var wVis = new bool[WX, WY, WZ];
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                        for (int x = 0; x < WX; x++)
                        {
                            if (!waterGrid[x, y, z] || wVis[x, y, z]) continue;
                            int w = 1; while (x + w < WX && waterGrid[x + w, y, z] && !wVis[x + w, y, z]) w++;
                            int d = 1;
                            while (z + d < WZ)
                            {
                                bool ok = true;
                                for (int ix = 0; ix < w; ix++) if (!waterGrid[x + ix, y, z + d] || wVis[x + ix, y, z + d]) { ok = false; break; }
                                if (!ok) break; d++;
                            }
                            int h = 1;
                            while (y + h < WY)
                            {
                                bool ok = true;
                                for (int iz = 0; iz < d && ok; iz++)
                                    for (int ix = 0; ix < w; ix++)
                                        if (!waterGrid[x + ix, y + h, z + iz] || wVis[x + ix, y + h, z + iz]) { ok = false; break; }
                                if (!ok) break; h++;
                            }
                            for (int iy = 0; iy < h; iy++)
                                for (int iz = 0; iz < d; iz++)
                                    for (int ix = 0; ix < w; ix++)
                                        wVis[x + ix, y + iy, z + iz] = true;
                            float wx0 = Math.Min(MxToWx(x), MxToWx(x + w)), wx1 = Math.Max(MxToWx(x), MxToWx(x + w));
                            res.WaterBoxes.Add(new ColBox
                            {
                                Min = new Vec3(wx0, MzToWy(z + d), MyToWz(y)),
                                Max = new Vec3(wx1, MzToWy(z), MyToWz(y + h)),
                                MatIdx = 0
                            });
                        }
            }

            // 4d. Spatially clustered 3D positional sound emitters for interactive/ambient Minecraft blocks
            {
                var candidates = new List<(int Priority, string Alias, Vec3 Pos, float MinSep)>();
                for (int x = 0; x < WX; x++)
                    for (int y = 0; y < WY; y++)
                        for (int z = 0; z < WZ; z++)
                        {
                            var bs = world[x, y, z];
                            string bn = bs.Name;
                            string alias = null;
                            int pri = 5;
                            float sep = 6.0f * _s;
                            if (bn == "minecraft:stonecutter" || bn == "minecraft:grindstone") { alias = "mc_snd_sawmill"; pri = 1; sep = 5.0f * _s; }
                            else if (bn == "minecraft:jukebox") { alias = "mc_snd_jukebox"; pri = 1; sep = 22.0f * _s; }
                            else if (bn == "minecraft:brewing_stand") { alias = "mc_snd_brew"; pri = 2; sep = 6.0f * _s; }
                            else if (bn == "minecraft:beehive" || bn == "minecraft:bee_nest") { alias = "mc_snd_bees"; pri = 2; sep = 6.0f * _s; }
                            else if (bn == "minecraft:campfire" || bn == "minecraft:soul_campfire" || bn == "minecraft:fire" || bn == "minecraft:soul_fire" ||
                                     ((bn == "minecraft:furnace" || bn == "minecraft:smoker") && bs.Lit)) { alias = "mc_snd_fire"; pri = 2; sep = 6.5f * _s; }
                            else if (bn == "minecraft:lava_cauldron" || bn == "minecraft:magma_block" || (bn == "minecraft:blast_furnace" && bs.Lit)) { alias = "mc_snd_lava"; pri = 2; sep = 7.5f * _s; }
                            else if (bn == "minecraft:enchanting_table" || bn == "minecraft:beacon" || bn == "minecraft:end_portal_frame" ||
                                     bn == "minecraft:respawn_anchor" || bn == "minecraft:conduit" || bn == "minecraft:sculk_catalyst" || bn == "minecraft:sculk_shrieker") { alias = "mc_snd_arcane"; pri = 3; sep = 6.5f * _s; }
                            else if (bn.EndsWith("command_block") || bn == "minecraft:observer" || bn == "minecraft:comparator" || bn == "minecraft:repeater" ||
                                     bn == "minecraft:daylight_detector" || bn == "minecraft:crafter" || bn == "minecraft:calibrated_sculk_sensor") { alias = "mc_snd_tech"; pri = 3; sep = 7.0f * _s; }
                            else if (bn == "minecraft:piston" || bn == "minecraft:sticky_piston" || bn == "minecraft:dispenser" || bn == "minecraft:dropper" ||
                                     bn == "minecraft:hopper" || bn == "minecraft:note_block") { alias = "mc_snd_machine"; pri = 3; sep = 7.5f * _s; }
                            else if (bn == "minecraft:lantern" || bn == "minecraft:soul_lantern" || bn == "minecraft:sea_lantern" ||
                                     (bn == "minecraft:redstone_lamp" && bs.Lit) || bn == "minecraft:glowstone" || bn == "minecraft:shroomlight" ||
                                     bn.EndsWith("_froglight") || bn == "minecraft:end_rod") { alias = "mc_snd_lamp"; pri = 4; sep = 7.5f * _s; }
                            else if (bn == "minecraft:pointed_dripstone" || bn == "minecraft:water_cauldron") { alias = "mc_snd_drip"; pri = 4; sep = 7.0f * _s; }
                            else if (bn.EndsWith("copper_grate") || bn.EndsWith("lightning_rod") || bn == "minecraft:blast_furnace") { alias = "mc_snd_vent"; pri = 4; sep = 8.0f * _s; }
                            if (alias != null)
                                candidates.Add((pri, alias, new Vec3(MxToWx(x + 0.5f), MzToWy(z + 0.5f), MyToWz(y + 0.5f)), sep));
                        }
                foreach (var lb in res.LavaBoxes)
                    candidates.Add((2, "mc_snd_lava", (lb.Min + lb.Max) * 0.5f, 9.0f * _s));
                foreach (var wb in res.WaterBoxes)
                    if ((wb.Max.X - wb.Min.X) * (wb.Max.Y - wb.Min.Y) >= _s * _s * 3.5f || (wb.Max.Z - wb.Min.Z) >= _s * 1.8f)
                        candidates.Add((3, "mc_snd_water", (wb.Min + wb.Max) * 0.5f, 9.0f * _s));

                // Group by alias (ordered by priority) and pick round-robin so every present block sound
                // category (sawmill, jukebox, brew, bees, fire, lava, water, arcane, tech, machine, lamp, drip, vent) is represented!
                var byAlias = new Dictionary<string, (int Pri, List<(Vec3 Pos, float MinSep)> Items)>();
                foreach (var cand in candidates)
                {
                    if (!byAlias.TryGetValue(cand.Alias, out var g)) { g = (cand.Priority, new List<(Vec3, float)>()); byAlias[cand.Alias] = g; }
                    g.Items.Add((cand.Pos, cand.MinSep));
                }
                var groups = new List<(string Alias, int Pri, List<(Vec3 Pos, float MinSep)> Items, int Cursor, int Count)>();
                foreach (var kv in byAlias) groups.Add((kv.Key, kv.Value.Pri, kv.Value.Items, 0, 0));
                groups.Sort((a, b) => a.Pri.CompareTo(b.Pri));

                bool progress = true;
                while (res.SoundEmitters.Count < 40 && progress)
                {
                    progress = false;
                    for (int gi = 0; gi < groups.Count && res.SoundEmitters.Count < 40; gi++)
                    {
                        var g = groups[gi];
                        if (g.Count >= 6) continue;
                        while (g.Cursor < g.Items.Count)
                        {
                            var item = g.Items[g.Cursor++];
                            bool tooClose = false;
                            foreach (var ex in res.SoundEmitters)
                            {
                                float dx = ex.Pos.X - item.Pos.X, dy = ex.Pos.Y - item.Pos.Y, dz = ex.Pos.Z - item.Pos.Z;
                                float req = (ex.Alias == g.Alias) ? item.MinSep : (3.5f * _s);
                                if (dx * dx + dy * dy + dz * dz < req * req) { tooClose = true; break; }
                            }
                            if (!tooClose)
                            {
                                res.SoundEmitters.Add(new SoundEmitter { Pos = item.Pos, Alias = g.Alias });
                                g.Count++;
                                progress = true;
                                break;
                            }
                        }
                        groups[gi] = g;
                    }
                }
            }

            // Outer boundary containment walls
            float wallZ1 = res.BzMax + 900;
            res.ColBoxes.Add(new ColBox { Min = new Vec3(res.BxMin - 64, res.ByMin - 64, res.BzMin - 64), Max = new Vec3(res.BxMax + 64, res.ByMax + 64, res.BzMin), MatIdx = MaterialCatalog.CMAT_ROCK });
            res.ColBoxes.Add(new ColBox { Min = new Vec3(res.BxMin - 64, res.ByMin - 64, wallZ1), Max = new Vec3(res.BxMax + 64, res.ByMax + 64, wallZ1 + 64), MatIdx = MaterialCatalog.CMAT_SKY });
            res.ColBoxes.Add(new ColBox { Min = new Vec3(res.BxMin - 64, res.ByMin - 64, res.BzMin), Max = new Vec3(res.BxMin, res.ByMax + 64, wallZ1), MatIdx = MaterialCatalog.CMAT_SKY });
            res.ColBoxes.Add(new ColBox { Min = new Vec3(res.BxMax, res.ByMin - 64, res.BzMin), Max = new Vec3(res.BxMax + 64, res.ByMax + 64, wallZ1), MatIdx = MaterialCatalog.CMAT_SKY });
            res.ColBoxes.Add(new ColBox { Min = new Vec3(res.BxMin, res.ByMin - 64, res.BzMin), Max = new Vec3(res.BxMax, res.ByMin, wallZ1), MatIdx = MaterialCatalog.CMAT_SKY });
            res.ColBoxes.Add(new ColBox { Min = new Vec3(res.BxMin, res.ByMax, res.BzMin), Max = new Vec3(res.BxMax, res.ByMax + 64, wallZ1), MatIdx = MaterialCatalog.CMAT_SKY });

            // 5. Build balanced collision BSP tree (always guarantee >= 1 root node/plane so IW4x CM_TraceThroughTree never dereferences null cm.nodes!)
            res.BspLeafs.Add(new BspLeaf { LbnIdx = 0, Contents = 0, Bounds = Bounds.FromMinMax(new Vec3(0, 0, 0), new Vec3(0, 0, 0)) });
            res.Lbns.Add(new Lbn { BrushCount = 0, FirstBrushIdx = 0, Contents = 0 });
            var allIdx = new List<int>(res.ColBoxes.Count);
            for (int i = 0; i < res.ColBoxes.Count; i++) allIdx.Add(i);
            int bspRoot = BuildBspRec(res, allIdx, 0);
            if (res.BspNodes.Count == 0)
            {
                int pIdx = res.BspPlanes.Count;
                res.BspPlanes.Add(new BspPlane { Normal = new Vec3(1, 0, 0), Dist = (res.BxMin + res.BxMax) * 0.5f, Type = 0 });
                res.BspNodes.Add(new BspNode { PlaneIdx = pIdx, Left = bspRoot, Right = bspRoot });
            }

            // 6. Split large surfaces <= 50k verts & partition [opaque+cutout+sky] BEFORE [alpha-blended transparent]
            //    so GfxWorldDpvsStatic litOpaqueSurfs & litTransSurfs ALWAYS draw sky BEFORE glass/water!
            var rawSurfs = new List<SurfAcc>();
            foreach (var kv in _surfByMat)
            {
                var src = kv.Value;
                if (src.Indices.Count == 0) continue;
                if (src.Verts.Count <= 50000) { rawSurfs.Add(src); continue; }
                var cur = new SurfAcc { MatIdx = src.MatIdx };
                var map = new Dictionary<int, int>();
                for (int i = 0; i < src.Indices.Count; i += 3)
                {
                    if (cur.Verts.Count > 48000) { rawSurfs.Add(cur); cur = new SurfAcc { MatIdx = src.MatIdx }; map.Clear(); }
                    for (int k = 0; k < 3; k++)
                    {
                        int ov = src.Indices[i + k];
                        if (!map.TryGetValue(ov, out int nv))
                        {
                            nv = cur.Verts.Count; map[ov] = nv;
                            var v = src.Verts[ov]; cur.Verts.Add(v);
                            if (v.Pos.X < cur.Min.X) cur.Min.X = v.Pos.X; if (v.Pos.Y < cur.Min.Y) cur.Min.Y = v.Pos.Y; if (v.Pos.Z < cur.Min.Z) cur.Min.Z = v.Pos.Z;
                            if (v.Pos.X > cur.Max.X) cur.Max.X = v.Pos.X; if (v.Pos.Y > cur.Max.Y) cur.Max.Y = v.Pos.Y; if (v.Pos.Z > cur.Max.Z) cur.Max.Z = v.Pos.Z;
                        }
                        cur.Indices.Add(nv);
                    }
                }
                if (cur.Indices.Count > 0) rawSurfs.Add(cur);
            }

            foreach (var sf in rawSurfs)
            {
                var md = _cat.Materials[sf.MatIdx];
                if (!md.IsTransparent || md.IsCutout || md.IsSky) res.Surfaces.Add(sf);
            }
            res.OpaqueSurfCount = res.Surfaces.Count;
            foreach (var sf in rawSurfs)
            {
                var md = _cat.Materials[sf.MatIdx];
                if (md.IsTransparent && !md.IsCutout && !md.IsSky) res.Surfaces.Add(sf);
            }
            res.StaticWorldSurfCount = res.Surfaces.Count;

            // Append dynamic brushmodel surfaces AFTER static world surfaces (each GfxBrushModel indexes its own range!)
            foreach (var dm in res.DynSubmodels)
            {
                dm.FirstSurfIdx = res.Surfaces.Count;
                foreach (var sf in dm.Surfaces)
                    if (sf.Indices.Count > 0) res.Surfaces.Add(sf);
                dm.SurfCount = res.Surfaces.Count - dm.FirstSurfIdx;
            }

            res.SkySurfIndex = 0;
            for (int i = 0; i < res.StaticWorldSurfCount; i++)
                if (_cat.Materials[res.Surfaces[i].MatIdx].IsSky) { res.SkySurfIndex = i; break; }

            res.WorldBounds = Bounds.FromMinMax(new Vec3(skyX0 - 64, skyY0 - 64, skyZ0 - 64), new Vec3(skyX1 + 64, skyY1 + 64, skyZ1 + 64));
            res.SurfFirstVert = new int[res.Surfaces.Count];
            res.SurfBaseIdx = new int[res.Surfaces.Count];
            res.SurfBounds = new Bounds[res.Surfaces.Count];
            for (int i = 0; i < res.Surfaces.Count; i++)
            {
                res.SurfFirstVert[i] = res.AllVerts.Count;
                res.SurfBaseIdx[i] = res.AllIndices.Count;
                res.AllVerts.AddRange(res.Surfaces[i].Verts);
                foreach (int idxVal in res.Surfaces[i].Indices) res.AllIndices.Add((ushort)idxVal);
                res.SurfBounds[i] = Bounds.FromMinMax(res.Surfaces[i].Min, res.Surfaces[i].Max);
            }

            log?.Invoke($"Meshed world: {res.Surfaces.Count} surfaces, {res.AllVerts.Count:N0} verts, {res.AllIndices.Count / 3:N0} tris, {res.ColBoxes.Count:N0} collision brushes");
            return res;
        }

        private static List<ColBox> MergeExtraColBoxes(List<ColBox> src)
        {
            if (src == null || src.Count < 2) return src ?? new List<ColBox>();
            // 3-pass exact AABB coalescing (along X, then Y, then Z) for slabs, dirt paths, iron bars, glass panes, snow layers, etc.
            var list = new List<ColBox>(src);
            Func<float, int> q = v => (int)Math.Round(v * 20.0f); // 0.05u precision

            // Pass X
            list.Sort((a, b) =>
            {
                int c = a.MatIdx.CompareTo(b.MatIdx); if (c != 0) return c;
                c = q(a.Min.Z).CompareTo(q(b.Min.Z)); if (c != 0) return c;
                c = q(a.Max.Z).CompareTo(q(b.Max.Z)); if (c != 0) return c;
                c = q(a.Min.Y).CompareTo(q(b.Min.Y)); if (c != 0) return c;
                c = q(a.Max.Y).CompareTo(q(b.Max.Y)); if (c != 0) return c;
                return a.Min.X.CompareTo(b.Min.X);
            });
            var passX = new List<ColBox>(list.Count);
            foreach (var b in list)
            {
                if (passX.Count > 0)
                {
                    var prev = passX[passX.Count - 1];
                    if (prev.MatIdx == b.MatIdx &&
                        q(prev.Min.Z) == q(b.Min.Z) && q(prev.Max.Z) == q(b.Max.Z) &&
                        q(prev.Min.Y) == q(b.Min.Y) && q(prev.Max.Y) == q(b.Max.Y) &&
                        b.Min.X <= prev.Max.X + 0.08f && b.Max.X >= prev.Min.X - 0.08f)
                    {
                        passX[passX.Count - 1] = new ColBox
                        {
                            Min = new Vec3(Math.Min(prev.Min.X, b.Min.X), prev.Min.Y, prev.Min.Z),
                            Max = new Vec3(Math.Max(prev.Max.X, b.Max.X), prev.Max.Y, prev.Max.Z),
                            MatIdx = prev.MatIdx
                        };
                        continue;
                    }
                }
                passX.Add(b);
            }

            // Pass Y
            passX.Sort((a, b) =>
            {
                int c = a.MatIdx.CompareTo(b.MatIdx); if (c != 0) return c;
                c = q(a.Min.Z).CompareTo(q(b.Min.Z)); if (c != 0) return c;
                c = q(a.Max.Z).CompareTo(q(b.Max.Z)); if (c != 0) return c;
                c = q(a.Min.X).CompareTo(q(b.Min.X)); if (c != 0) return c;
                c = q(a.Max.X).CompareTo(q(b.Max.X)); if (c != 0) return c;
                return a.Min.Y.CompareTo(b.Min.Y);
            });
            var passY = new List<ColBox>(passX.Count);
            foreach (var b in passX)
            {
                if (passY.Count > 0)
                {
                    var prev = passY[passY.Count - 1];
                    if (prev.MatIdx == b.MatIdx &&
                        q(prev.Min.Z) == q(b.Min.Z) && q(prev.Max.Z) == q(b.Max.Z) &&
                        q(prev.Min.X) == q(b.Min.X) && q(prev.Max.X) == q(b.Max.X) &&
                        b.Min.Y <= prev.Max.Y + 0.08f && b.Max.Y >= prev.Min.Y - 0.08f)
                    {
                        passY[passY.Count - 1] = new ColBox
                        {
                            Min = new Vec3(prev.Min.X, Math.Min(prev.Min.Y, b.Min.Y), prev.Min.Z),
                            Max = new Vec3(prev.Max.X, Math.Max(prev.Max.Y, b.Max.Y), prev.Max.Z),
                            MatIdx = prev.MatIdx
                        };
                        continue;
                    }
                }
                passY.Add(b);
            }

            // Pass Z
            passY.Sort((a, b) =>
            {
                int c = a.MatIdx.CompareTo(b.MatIdx); if (c != 0) return c;
                c = q(a.Min.X).CompareTo(q(b.Min.X)); if (c != 0) return c;
                c = q(a.Max.X).CompareTo(q(b.Max.X)); if (c != 0) return c;
                c = q(a.Min.Y).CompareTo(q(b.Min.Y)); if (c != 0) return c;
                c = q(a.Max.Y).CompareTo(q(b.Max.Y)); if (c != 0) return c;
                return a.Min.Z.CompareTo(b.Min.Z);
            });
            var passZ = new List<ColBox>(passY.Count);
            foreach (var b in passY)
            {
                if (passZ.Count > 0)
                {
                    var prev = passZ[passZ.Count - 1];
                    if (prev.MatIdx == b.MatIdx &&
                        q(prev.Min.X) == q(b.Min.X) && q(prev.Max.X) == q(b.Max.X) &&
                        q(prev.Min.Y) == q(b.Min.Y) && q(prev.Max.Y) == q(b.Max.Y) &&
                        b.Min.Z <= prev.Max.Z + 0.08f && b.Max.Z >= prev.Min.Z - 0.08f)
                    {
                        passZ[passZ.Count - 1] = new ColBox
                        {
                            Min = new Vec3(prev.Min.X, prev.Min.Y, Math.Min(prev.Min.Z, b.Min.Z)),
                            Max = new Vec3(prev.Max.X, prev.Max.Y, Math.Max(prev.Max.Z, b.Max.Z)),
                            MatIdx = prev.MatIdx
                        };
                        continue;
                    }
                }
                passZ.Add(b);
            }
            return passZ;
        }

        private static int BuildBspRec(MeshBuildResult res, List<int> indices, int depth)
        {
            Vec3 mn = new Vec3(1e9f, 1e9f, 1e9f), mx = new Vec3(-1e9f, -1e9f, -1e9f);
            foreach (int i in indices)
            {
                var c = res.ColBoxes[i];
                if (c.Min.X < mn.X) mn.X = c.Min.X; if (c.Min.Y < mn.Y) mn.Y = c.Min.Y; if (c.Min.Z < mn.Z) mn.Z = c.Min.Z;
                if (c.Max.X > mx.X) mx.X = c.Max.X; if (c.Max.Y > mx.Y) mx.Y = c.Max.Y; if (c.Max.Z > mx.Z) mx.Z = c.Max.Z;
            }
            if (indices.Count <= 24 || depth >= 11)
            {
                int fb = res.LeafBrushes.Count;
                foreach (int idx in indices) res.LeafBrushes.Add(idx);
                int lbnIdx = res.Lbns.Count;
                res.Lbns.Add(new Lbn { BrushCount = indices.Count, FirstBrushIdx = fb, Contents = 1 });
                int leafIdx = res.BspLeafs.Count;
                res.BspLeafs.Add(new BspLeaf { LbnIdx = lbnIdx, Contents = 1, Bounds = Bounds.FromMinMax(mn, mx) });
                return -leafIdx - 1;
            }
            float sx = mx.X - mn.X, sy = mx.Y - mn.Y, sz = mx.Z - mn.Z;
            int axis = (sx >= sy && sx >= sz) ? 0 : ((sy >= sz) ? 1 : 2);
            var centers = new List<float>(indices.Count);
            foreach (int i in indices)
            {
                var c = res.ColBoxes[i];
                centers.Add(axis == 0 ? (c.Min.X + c.Max.X) * 0.5f : (axis == 1 ? (c.Min.Y + c.Max.Y) * 0.5f : (c.Min.Z + c.Max.Z) * 0.5f));
            }
            centers.Sort();
            float split = centers[centers.Count / 2];
            var front = new List<int>();
            var back = new List<int>();
            foreach (int i in indices)
            {
                var c = res.ColBoxes[i];
                float cmin = axis == 0 ? c.Min.X : (axis == 1 ? c.Min.Y : c.Min.Z);
                float cmax = axis == 0 ? c.Max.X : (axis == 1 ? c.Max.Y : c.Max.Z);
                if (cmax > split) front.Add(i);
                if (cmin < split) back.Add(i);
            }
            if (front.Count == 0 || back.Count == 0 || (front.Count + back.Count) > indices.Count * 1.45f)
            {
                int fb = res.LeafBrushes.Count;
                foreach (int idx in indices) res.LeafBrushes.Add(idx);
                int lbnIdx = res.Lbns.Count;
                res.Lbns.Add(new Lbn { BrushCount = indices.Count, FirstBrushIdx = fb, Contents = 1 });
                int leafIdx = res.BspLeafs.Count;
                res.BspLeafs.Add(new BspLeaf { LbnIdx = lbnIdx, Contents = 1, Bounds = Bounds.FromMinMax(mn, mx) });
                return -leafIdx - 1;
            }
            int pIdx = res.BspPlanes.Count;
            res.BspPlanes.Add(new BspPlane { Normal = axis == 0 ? new Vec3(1, 0, 0) : (axis == 1 ? new Vec3(0, 1, 0) : new Vec3(0, 0, 1)), Dist = split, Type = axis });
            int nodeIdx = res.BspNodes.Count;
            res.BspNodes.Add(new BspNode { PlaneIdx = pIdx });
            res.BspNodes[nodeIdx].Left = BuildBspRec(res, front, depth + 1);
            res.BspNodes[nodeIdx].Right = BuildBspRec(res, back, depth + 1);
            return nodeIdx;
        }

        public static bool TryParseSetBlock(string cmd, int baseX, int baseY, int baseZ, int WX, int WY, int WZ,
            out int tx, out int ty, out int tz, out string blockName)
        {
            tx = ty = tz = 0; blockName = null;
            if (string.IsNullOrWhiteSpace(cmd)) return false;
            string s = cmd.Trim();
            if (s.StartsWith("/")) s = s.Substring(1).Trim();
            float ax = baseX, ay = baseY, az = baseZ;
            foreach (Match pm in Regex.Matches(s, @"\bpositioned\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)", RegexOptions.IgnoreCase))
            {
                ax = ParseRelBlockCoord(pm.Groups[1].Value, ax);
                ay = ParseRelBlockCoord(pm.Groups[2].Value, ay);
                az = ParseRelBlockCoord(pm.Groups[3].Value, az);
            }
            var m = Regex.Match(s, @"\bsetblock\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)\s+([a-z0-9_:\.\-]+)", RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            tx = (int)Math.Floor(ParseRelBlockCoord(m.Groups[1].Value, ax) + 0.001f);
            ty = (int)Math.Floor(ParseRelBlockCoord(m.Groups[2].Value, ay) + 0.001f);
            tz = (int)Math.Floor(ParseRelBlockCoord(m.Groups[3].Value, az) + 0.001f);
            if (tx < 0 || tx >= WX || ty < 0 || ty >= WY || tz < 0 || tz >= WZ) return false;
            string rawBlk = m.Groups[4].Value.Trim().ToLowerInvariant();
            if (!rawBlk.Contains(":")) rawBlk = "minecraft:" + rawBlk;
            blockName = rawBlk;
            return true;
        }

        private static float ParseRelBlockCoord(string tok, float baseVal)
        {
            tok = tok.Trim();
            if (tok == "~") return baseVal;
            if (tok.StartsWith("~") && float.TryParse(tok.Substring(1), NumberStyles.Float, CultureInfo.InvariantCulture, out float off))
                return baseVal + off;
            if (float.TryParse(tok, NumberStyles.Float, CultureInfo.InvariantCulture, out float abs))
                return abs;
            return baseVal;
        }

        private HashSet<int> BuildRedstoneMechanisms(MeshBuildResult res, BlockState[,,] world, int WX, int WY, int WZ, Action<string> log)
        {
            var dynKeys = new HashSet<int>();
            var triggers = new List<(int x, int y, int z, bool isPlate, List<(int tx, int ty, int tz, string kind)> targets, List<int> cmdHeads)>();

            Func<int, int, int, bool> inB = (ix, iy, iz) => ix >= 0 && ix < WX && iy >= 0 && iy < WY && iz >= 0 && iz < WZ;
            int[] ddx = { 1, -1, 0, 0, 0, 0 };
            int[] ddy = { 0, 0, 1, -1, 0, 0 };
            int[] ddz = { 0, 0, 0, 0, 1, -1 };

            // Index impulse (regular) command blocks whose chain contains /particle, /playsound, /say, or /setblock
            var cmdByKey = new Dictionary<int, CommandBlockInfo>();
            if (_cfg.EnableCommandBlocks && _vol.CommandBlocks != null)
                foreach (var cb in _vol.CommandBlocks)
                    cmdByKey[_vol.BlockKey(cb.Mx, cb.My, cb.Mz)] = cb;

            var activeImpulseHeads = new HashSet<int>();
            var impulseHeadChains = new Dictionary<int, List<CommandBlockInfo>>();
            if (cmdByKey.Count > 0)
            {
                Action<int, int, int, string, Action<int, int, int>> stepDir = (cx, cy, cz, fc, cbPos) =>
                {
                    if (fc == "up") cbPos(cx, cy + 1, cz);
                    else if (fc == "down") cbPos(cx, cy - 1, cz);
                    else if (fc == "east") cbPos(cx + 1, cy, cz);
                    else if (fc == "west") cbPos(cx - 1, cy, cz);
                    else if (fc == "north") cbPos(cx, cy, cz - 1);
                    else cbPos(cx, cy, cz + 1);
                };
                foreach (var kv in cmdByKey)
                {
                    if (kv.Value.BlockType != "impulse") continue;
                    bool hasAction = false;
                    var chainList = new List<CommandBlockInfo>();
                    int cx = kv.Value.Mx, cy = kv.Value.My, cz = kv.Value.Mz;
                    var seen = new HashSet<int>();
                    for (int step = 0; step < 32 && inB(cx, cy, cz); step++)
                    {
                        int ck = _vol.BlockKey(cx, cy, cz);
                        if (!seen.Add(ck)) break;
                        string bName = world[cx, cy, cz].Name;
                        if (step == 0 && bName != "minecraft:command_block") break;
                        if (step > 0 && bName != "minecraft:chain_command_block") break;
                        if (cmdByKey.TryGetValue(ck, out var cbi))
                        {
                            chainList.Add(cbi);
                            string cLow = cbi.Command.TrimStart('/').ToLowerInvariant();
                            if (cLow.Contains("particle ") || cLow.Contains("playsound ") ||
                                cLow.StartsWith("say ") || cLow.Contains(" run say ") ||
                                cLow.StartsWith("setblock ") || cLow.Contains(" setblock "))
                            {
                                hasAction = true;
                            }
                        }
                        int nx = cx, ny = cy, nz = cz;
                        stepDir(cx, cy, cz, world[cx, cy, cz].Facing ?? "up", (a, b, c) => { nx = a; ny = b; nz = c; });
                        cx = nx; cy = ny; cz = nz;
                    }
                    if (hasAction)
                    {
                        activeImpulseHeads.Add(kv.Key);
                        impulseHeadChains[kv.Key] = chainList;
                    }
                }
            }

            for (int x = 0; x < WX; x++)
                for (int y = 0; y < WY; y++)
                    for (int z = 0; z < WZ; z++)
                    {
                        var bs = world[x, y, z];
                        string n = bs.Name;
                        bool isBtn = n.EndsWith("_button");
                        bool isPlt = n.EndsWith("_pressure_plate");
                        if (!isBtn && !isPlt) continue;

                        var linkedSet = new HashSet<int>();
                        var linkedList = new List<(int tx, int ty, int tz, string kind)>();
                        var linkedCmdSet = new HashSet<int>();
                        var linkedCmdList = new List<int>();
                        var visited = new HashSet<int>();
                        var q = new Queue<(int px, int py, int pz, int dist, bool isWire)>();

                        Action<int, int, int, int, bool> enq = (qx, qy, qz, d, isW) =>
                        {
                            if (!inB(qx, qy, qz) || d > 15) return;
                            int k = _vol.BlockKey(qx, qy, qz);
                            if (visited.Add(k)) q.Enqueue((qx, qy, qz, d, isW));
                        };

                        enq(x, y, z, 0, false);
                        // Also strongly power the attached support block (real Minecraft redstone rule!)
                        int sx = x, sy = y, sz = z;
                        if (isPlt || bs.Face == "floor") sy = y - 1;
                        else if (bs.Face == "ceiling") sy = y + 1;
                        else
                        {
                            if (bs.Facing == "east") sx = x - 1;
                            else if (bs.Facing == "west") sx = x + 1;
                            else if (bs.Facing == "north") sz = z + 1;
                            else sz = z - 1;
                        }
                        enq(sx, sy, sz, 0, false);

                        while (q.Count > 0)
                        {
                            var cur = q.Dequeue();
                            int curK = _vol.BlockKey(cur.px, cur.py, cur.pz);
                            if (activeImpulseHeads.Contains(curK) && linkedCmdSet.Add(curK))
                                linkedCmdList.Add(curK);

                            for (int di = 0; di < 6; di++)
                            {
                                int nx = cur.px + ddx[di], ny = cur.py + ddy[di], nz = cur.pz + ddz[di];
                                if (!inB(nx, ny, nz)) continue;
                                int nk = _vol.BlockKey(nx, ny, nz);
                                if (activeImpulseHeads.Contains(nk) && linkedCmdSet.Add(nk))
                                    linkedCmdList.Add(nk);
                                var nb = world[nx, ny, nz];
                                string nn = nb.Name;
                                if (MaterialCatalog.IsDoor(nn))
                                {
                                    int ly = (nb.Half == "upper" && ny > 0 && MaterialCatalog.IsDoor(world[nx, ny - 1, nz].Name)) ? (ny - 1) : ny;
                                    int dk = _vol.BlockKey(nx, ly, nz);
                                    if (linkedSet.Add(dk))
                                    {
                                        linkedList.Add((nx, ly, nz, "door"));
                                        // Also link adjacent double-door twin!
                                        for (int ti = 0; ti < 4; ti++)
                                        {
                                            int tx2 = nx + ddx[ti < 2 ? ti : 4 + (ti - 2)];
                                            int tz2 = nz + ddz[ti < 2 ? ti : 4 + (ti - 2)];
                                            if (inB(tx2, ly, tz2) && MaterialCatalog.IsDoor(world[tx2, ly, tz2].Name) &&
                                                world[tx2, ly, tz2].Facing == world[nx, ly, nz].Facing)
                                            {
                                                int dk2 = _vol.BlockKey(tx2, ly, tz2);
                                                if (linkedSet.Add(dk2)) linkedList.Add((tx2, ly, tz2, "door"));
                                            }
                                        }
                                    }
                                }
                                else if (MaterialCatalog.IsTrapdoor(nn))
                                {
                                    int tk = _vol.BlockKey(nx, ny, nz);
                                    if (linkedSet.Add(tk)) linkedList.Add((nx, ny, nz, "trapdoor"));
                                }
                                else if ((nn == "minecraft:piston" || nn == "minecraft:sticky_piston") && !nb.Extended)
                                {
                                    int pk = _vol.BlockKey(nx, ny, nz);
                                    if (linkedSet.Add(pk)) linkedList.Add((nx, ny, nz, "piston"));
                                }
                                else if (nn == "minecraft:redstone_wire" || nn == "minecraft:repeater" || nn == "minecraft:comparator")
                                {
                                    enq(nx, ny, nz, cur.dist + 1, true);
                                    if (nn == "minecraft:redstone_wire" && ny > 0 && MaterialCatalog.IsFullOpaqueCube(world[nx, ny - 1, nz]))
                                        enq(nx, ny - 1, nz, cur.dist + 1, false);
                                }
                            }
                        }

                        if (linkedList.Count > 0 || linkedCmdList.Count > 0)
                            triggers.Add((x, y, z, isPlt, linkedList, linkedCmdList));
                    }

            if (triggers.Count == 0) return dynKeys;

            float px = _s / 16.0f;
            float eps = 0.08f;
            float th = 3.0f * px;
            float eU = 3f / 16f;
            var moverIdxByKey = new Dictionary<int, List<int>>();

            Func<Vec3, Dictionary<int, SurfAcc>, List<ColBox>, Bounds> finalizeSub = (pivot, surfMap, cols) =>
            {
                Vec3 mn = new Vec3(1e9f, 1e9f, 1e9f), mx = new Vec3(-1e9f, -1e9f, -1e9f);
                foreach (var s in surfMap.Values)
                {
                    if (s.Min.X < mn.X) mn.X = s.Min.X; if (s.Min.Y < mn.Y) mn.Y = s.Min.Y; if (s.Min.Z < mn.Z) mn.Z = s.Min.Z;
                    if (s.Max.X > mx.X) mx.X = s.Max.X; if (s.Max.Y > mx.Y) mx.Y = s.Max.Y; if (s.Max.Z > mx.Z) mx.Z = s.Max.Z;
                }
                foreach (var c in cols)
                {
                    if (c.Min.X < mn.X) mn.X = c.Min.X; if (c.Min.Y < mn.Y) mn.Y = c.Min.Y; if (c.Min.Z < mn.Z) mn.Z = c.Min.Z;
                    if (c.Max.X > mx.X) mx.X = c.Max.X; if (c.Max.Y > mx.Y) mx.Y = c.Max.Y; if (c.Max.Z > mx.Z) mx.Z = c.Max.Z;
                }
                if (mn.X > mx.X) { mn = new Vec3(-4, -4, -4); mx = new Vec3(4, 4, 4); }
                return Bounds.FromMinMax(mn, mx);
            };

            // 1. Create mover submodels (doors & trapdoors first so decorative pistons never starve doors!)
            int doorCnt = 0, trapCnt = 0, pistonCnt = 0, sbCnt = 0;
            for (int moverPass = 0; moverPass < 2; moverPass++)
            foreach (var trig in triggers)
            {
                foreach (var tgt in trig.targets)
                {
                    if ((moverPass == 0) != (tgt.kind != "piston")) continue;
                    if (res.DynSubmodels.Count >= 96) break;
                    int mk = _vol.BlockKey(tgt.tx, tgt.ty, tgt.tz);
                    if (moverIdxByKey.ContainsKey(mk)) continue;

                    var bs = world[tgt.tx, tgt.ty, tgt.tz];
                    string n = bs.Name;
                    float x0 = Math.Min(MxToWx(tgt.tx), MxToWx(tgt.tx + 1)), x1 = Math.Max(MxToWx(tgt.tx), MxToWx(tgt.tx + 1));
                    float y0 = MzToWy(tgt.tz + 1), y1 = MzToWy(tgt.tz);
                    float z0 = MyToWz(tgt.ty), z1 = MyToWz(tgt.ty + 1);
                    float xm = (x0 + x1) * 0.5f, ym = (y0 + y1) * 0.5f;
                    int cm = MaterialCatalog.BlockColMat(n);
                    bool isIron = n.Contains("iron") || n.Contains("copper");

                    if (tgt.kind == "door")
                    {
                        bool hasUpper = (tgt.ty + 1 < WY) && MaterialCatalog.IsDoor(world[tgt.tx, tgt.ty + 1, tgt.tz].Name);
                        dynKeys.Add(mk);
                        if (hasUpper) dynKeys.Add(_vol.BlockKey(tgt.tx, tgt.ty + 1, tgt.tz));

                        // Compute hinge pivot at closed/current panel edge
                        string panelEdge = bs.Facing;
                        bool rHinge = (bs.Hinge == "right");
                        if (bs.Open)
                        {
                            if (bs.Facing == "north") panelEdge = rHinge ? "west" : "east";
                            else if (bs.Facing == "south") panelEdge = rHinge ? "east" : "west";
                            else if (bs.Facing == "east") panelEdge = rHinge ? "north" : "south";
                            else panelEdge = rHinge ? "south" : "north";
                        }

                        float hx, hy;
                        if (bs.Facing == "east")       { hx = x0 + th * 0.5f; hy = rHinge ? (y0 + th * 0.5f) : (y1 - th * 0.5f); }
                        else if (bs.Facing == "west")  { hx = x1 - th * 0.5f; hy = rHinge ? (y1 - th * 0.5f) : (y0 + th * 0.5f); }
                        else if (bs.Facing == "south") { hx = rHinge ? (x0 + th * 0.5f) : (x1 - th * 0.5f); hy = y1 - th * 0.5f; }
                        else                           { hx = rHinge ? (x1 - th * 0.5f) : (x0 + th * 0.5f); hy = y0 + th * 0.5f; }

                        Vec3 pivot = new Vec3(hx, hy, z0);
                        float deltaYaw = rHinge ? -90f : 90f;
                        if (bs.Open) deltaYaw = -deltaYaw;

                        var surfMap = new Dictionary<int, SurfAcc>();
                        _dynSurfOverride = surfMap; _dynPivot = pivot; _curEmissive = false;

                        float topZ = hasUpper ? MyToWz(tgt.ty + 2) : z1;
                        bool alongY = (panelEdge == "east" || panelEdge == "west");
                        for (int hIdx = 0; hIdx < (hasUpper ? 2 : 1); hIdx++)
                        {
                            var hbs = world[tgt.tx, tgt.ty + hIdx, tgt.tz];
                            int m = _cat.GetFaceMat(hbs, 2, false);
                            float hz0 = MyToWz(tgt.ty + hIdx);
                            float hz1 = MyToWz(tgt.ty + hIdx + 1);
                            float dzB = (hIdx == 1) ? hz0 : (hz0 + eps);
                            float dzT = (hIdx == 1) ? (hz1 - eps) : hz1;
                            float dx0, dy0, dx1, dy1;
                            if (panelEdge == "east")       { dx0 = x0 + eps; dx1 = x0 + th; dy0 = y0 + eps; dy1 = y1 - eps; }
                            else if (panelEdge == "west")  { dx0 = x1 - th; dx1 = x1 - eps; dy0 = y0 + eps; dy1 = y1 - eps; }
                            else if (panelEdge == "south") { dx0 = x0 + eps; dx1 = x1 - eps; dy0 = y1 - th; dy1 = y1 - eps; }
                            else                           { dx0 = x0 + eps; dx1 = x1 - eps; dy0 = y0 + eps; dy1 = y0 + th; }

                            // Align u=0 at the hinge pivot and u=1 at the handle edge on BOTH sides of the door!
                            bool hingeXHi = (bs.Facing == "west") || (bs.Facing == "south" && !rHinge) || (bs.Facing == "north" && rHinge);
                            bool hingeYHi = (bs.Facing == "south") || (bs.Facing == "east" && !rHinge) || (bs.Facing == "west" && rHinge);
                            bool hingeLow = alongY ? !hingeYHi : !hingeXHi;
                            float uLow = hingeLow ? 0f : 1f;
                            float uHigh = 1f - uLow;

                            if (alongY)
                            {
                                EmitQuadExactUV(m, new Vec3(dx1, dy0, dzB), new Vec3(dx1, dy1, dzB), new Vec3(dx1, dy1, dzT), new Vec3(dx1, dy0, dzT), uLow, 1, uHigh, 1, uHigh, 0, uLow, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dzB), new Vec3(dx0, dy0, dzB), new Vec3(dx0, dy0, dzT), new Vec3(dx0, dy1, dzT), uHigh, 1, uLow, 1, uLow, 0, uHigh, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dzB), new Vec3(dx1, dy0, dzB), new Vec3(dx1, dy0, dzT), new Vec3(dx0, dy0, dzT), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(dx1, dy1, dzB), new Vec3(dx0, dy1, dzB), new Vec3(dx0, dy1, dzT), new Vec3(dx1, dy1, dzT), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dzT), new Vec3(dx1, dy0, dzT), new Vec3(dx1, dy1, dzT), new Vec3(dx0, dy1, dzT), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dzB), new Vec3(dx1, dy1, dzB), new Vec3(dx1, dy0, dzB), new Vec3(dx0, dy0, dzB), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, -1));
                            }
                            else
                            {
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dzB), new Vec3(dx1, dy0, dzB), new Vec3(dx1, dy0, dzT), new Vec3(dx0, dy0, dzT), uLow, 1, uHigh, 1, uHigh, 0, uLow, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(dx1, dy1, dzB), new Vec3(dx0, dy1, dzB), new Vec3(dx0, dy1, dzT), new Vec3(dx1, dy1, dzT), uHigh, 1, uLow, 1, uLow, 0, uHigh, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(m, new Vec3(dx1, dy0, dzB), new Vec3(dx1, dy1, dzB), new Vec3(dx1, dy1, dzT), new Vec3(dx1, dy0, dzT), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dzB), new Vec3(dx0, dy0, dzB), new Vec3(dx0, dy0, dzT), new Vec3(dx0, dy1, dzT), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(dx0, dy0, dzT), new Vec3(dx1, dy0, dzT), new Vec3(dx1, dy1, dzT), new Vec3(dx0, dy1, dzT), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(m, new Vec3(dx0, dy1, dzB), new Vec3(dx1, dy1, dzB), new Vec3(dx1, dy0, dzB), new Vec3(dx0, dy0, dzB), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            }
                        }
                        _dynSurfOverride = null;

                        Vec3 cMinW, cMaxW;
                        if (panelEdge == "east")       { cMinW = new Vec3(x0, y0, z0); cMaxW = new Vec3(x0 + th, y1, topZ); }
                        else if (panelEdge == "west")  { cMinW = new Vec3(x1 - th, y0, z0); cMaxW = new Vec3(x1, y1, topZ); }
                        else if (panelEdge == "south") { cMinW = new Vec3(x0, y1 - th, z0); cMaxW = new Vec3(x1, y1, topZ); }
                        else                           { cMinW = new Vec3(x0, y0, z0); cMaxW = new Vec3(x1, y0 + th, topZ); }

                        Vec3 closedMinW, closedMaxW;
                        if (bs.Facing == "east")       { closedMinW = new Vec3(x0, y0, z0); closedMaxW = new Vec3(x0 + th, y1, topZ); }
                        else if (bs.Facing == "west")  { closedMinW = new Vec3(x1 - th, y0, z0); closedMaxW = new Vec3(x1, y1, topZ); }
                        else if (bs.Facing == "south") { closedMinW = new Vec3(x0, y1 - th, z0); closedMaxW = new Vec3(x1, y1, topZ); }
                        else                           { closedMinW = new Vec3(x0, y0, z0); closedMaxW = new Vec3(x1, y0 + th, topZ); }

                        var dm = new DynamicSubmodel
                        {
                            TargetName = $"mc_rs_door_{doorCnt++}",
                            Kind = "door",
                            Origin = pivot,
                            OpenAngles = new Vec3(0, deltaYaw, 0),
                            InitiallyOpen = bs.Open,
                            IsIron = isIron,
                            KeepSolidWhenOpen = false,
                            ClosedMin = closedMinW,
                            ClosedMax = closedMaxW,
                            OpenMin = closedMinW,
                            OpenMax = closedMaxW
                        };
                        dm.Surfaces.AddRange(surfMap.Values);
                        dm.ColBoxes.Add(new ColBox { Min = cMinW - pivot, Max = cMaxW - pivot, MatIdx = cm });
                        dm.LocalBounds = finalizeSub(pivot, surfMap, dm.ColBoxes);
                        moverIdxByKey[mk] = new List<int> { res.DynSubmodels.Count };
                        res.DynSubmodels.Add(dm);
                    }
                    else if (tgt.kind == "trapdoor")
                    {
                        // Dynamic trapdoor (2.5u thin collision slab -> 33.5u clearance > 30.0u MW2 prone height so 1-block crawl vents work!)
                        dynKeys.Add(mk);
                        int m = _cat.GetFaceMat(bs, 0, false);
                        float colTh = 2.5f;
                        float hOff = colTh * 0.5f;
                        bool isTop = (bs.Half == "top");
                        float hingeZ = isTop ? (z1 - hOff) : (z0 + hOff);
                        Vec3 pivot;
                        Vec3 openAng;
                        if (bs.Facing == "west")       { pivot = new Vec3(x1 - hOff, ym, hingeZ); openAng = new Vec3(isTop ? -90f : 90f, 0, 0); }
                        else if (bs.Facing == "east")  { pivot = new Vec3(x0 + hOff, ym, hingeZ); openAng = new Vec3(isTop ? 90f : -90f, 0, 0); }
                        else if (bs.Facing == "south") { pivot = new Vec3(xm, y1 - hOff, hingeZ); openAng = new Vec3(0, 0, isTop ? 90f : -90f); }
                        else                           { pivot = new Vec3(xm, y0 + hOff, hingeZ); openAng = new Vec3(0, 0, isTop ? -90f : 90f); }
                        if (bs.Open) openAng = openAng * -1f;

                        var surfMap = new Dictionary<int, SurfAcc>();
                        _dynSurfOverride = surfMap; _dynPivot = pivot; _curEmissive = false;
                        if (!bs.Open)
                        {
                            float tz0 = isTop ? (z1 - th) : (z0 + eps);
                            float tz1 = isTop ? (z1 - eps) : (z0 + th);
                            float tx0 = x0 + eps, tx1 = x1 - eps, ty0 = y0 + eps, ty1 = y1 - eps;
                            EmitQuadExactUV(m, new Vec3(tx0, ty0, tz1), new Vec3(tx1, ty0, tz1), new Vec3(tx1, ty1, tz1), new Vec3(tx0, ty1, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, 1));
                            EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx0, ty0, tz0), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            EmitQuadExactUV(m, new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty1, tz1), new Vec3(tx1, ty0, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(1, 0, 0));
                            EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty0, tz0), new Vec3(tx0, ty0, tz1), new Vec3(tx0, ty1, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                            EmitQuadExactUV(m, new Vec3(tx0, ty0, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty0, tz1), new Vec3(tx0, ty0, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, -1, 0));
                            EmitQuadExactUV(m, new Vec3(tx1, ty1, tz0), new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty1, tz1), new Vec3(tx1, ty1, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 1, 0));
                        }
                        else
                        {
                            float tx0, ty0, tz0 = z0 + eps, tx1, ty1, tz1 = z1 - eps;
                            bool alongY = (bs.Facing == "east" || bs.Facing == "west");
                            if (bs.Facing == "east")       { tx0 = x0 + eps; tx1 = x0 + th; ty0 = y0 + eps; ty1 = y1 - eps; }
                            else if (bs.Facing == "west")  { tx0 = x1 - th; tx1 = x1 - eps; ty0 = y0 + eps; ty1 = y1 - eps; }
                            else if (bs.Facing == "north") { tx0 = x0 + eps; tx1 = x1 - eps; ty0 = y0 + eps; ty1 = y0 + th; }
                            else                           { tx0 = x0 + eps; tx1 = x1 - eps; ty0 = y1 - th; ty1 = y1 - eps; }
                            if (alongY)
                            {
                                EmitQuadExactUV(m, new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty1, tz1), new Vec3(tx1, ty0, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty0, tz0), new Vec3(tx0, ty0, tz1), new Vec3(tx0, ty1, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(tx0, ty0, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty0, tz1), new Vec3(tx0, ty0, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(tx1, ty1, tz0), new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty1, tz1), new Vec3(tx1, ty1, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(m, new Vec3(tx0, ty0, tz1), new Vec3(tx1, ty0, tz1), new Vec3(tx1, ty1, tz1), new Vec3(tx0, ty1, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx0, ty0, tz0), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(0, 0, -1));
                            }
                            else
                            {
                                EmitQuadExactUV(m, new Vec3(tx0, ty0, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty0, tz1), new Vec3(tx0, ty0, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, -1, 0));
                                EmitQuadExactUV(m, new Vec3(tx1, ty1, tz0), new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty1, tz1), new Vec3(tx1, ty1, tz1), 0, 1, 1, 1, 1, 0, 0, 0, new Vec3(0, 1, 0));
                                EmitQuadExactUV(m, new Vec3(tx1, ty0, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty1, tz1), new Vec3(tx1, ty0, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx0, ty0, tz0), new Vec3(tx0, ty0, tz1), new Vec3(tx0, ty1, tz1), 0, 1, eU, 1, eU, 0, 0, 0, new Vec3(-1, 0, 0));
                                EmitQuadExactUV(m, new Vec3(tx0, ty0, tz1), new Vec3(tx1, ty0, tz1), new Vec3(tx1, ty1, tz1), new Vec3(tx0, ty1, tz1), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, 1));
                                EmitQuadExactUV(m, new Vec3(tx0, ty1, tz0), new Vec3(tx1, ty1, tz0), new Vec3(tx1, ty0, tz0), new Vec3(tx0, ty0, tz0), 0, eU, 1, eU, 1, 0, 0, 0, new Vec3(0, 0, -1));
                            }
                        }
                        _dynSurfOverride = null;

                        // Crawl-tunnel gate (solid floor at y-1) stays solid when flipped vertical to block the hole; floor hatch (air at y-1) goes notSolid when open so you drop cleanly!
                        bool blockBelowSolid = (tgt.ty - 1 >= 0) && !MaterialCatalog.IsAirLike(world[tgt.tx, tgt.ty - 1, tgt.tz].Name) && !MaterialCatalog.IsCrossPlant(world[tgt.tx, tgt.ty - 1, tgt.tz].Name);
                        Vec3 horizMin = new Vec3(x0, y0, isTop ? (z1 - colTh) : z0);
                        Vec3 horizMax = new Vec3(x1, y1, isTop ? z1 : (z0 + colTh));
                        Vec3 vertMin, vertMax;
                        if (bs.Facing == "east")       { vertMin = new Vec3(x0, y0, z0); vertMax = new Vec3(x0 + colTh, y1, z1); }
                        else if (bs.Facing == "west")  { vertMin = new Vec3(x1 - colTh, y0, z0); vertMax = new Vec3(x1, y1, z1); }
                        else if (bs.Facing == "north") { vertMin = new Vec3(x0, y0, z0); vertMax = new Vec3(x1, y0 + colTh, z1); }
                        else                           { vertMin = new Vec3(x0, y1 - colTh, z0); vertMax = new Vec3(x1, y1, z1); }

                        var dm = new DynamicSubmodel
                        {
                            TargetName = $"mc_rs_trap_{trapCnt++}",
                            Kind = "trapdoor",
                            Origin = pivot,
                            OpenAngles = openAng,
                            InitiallyOpen = bs.Open,
                            IsIron = isIron,
                            KeepSolidWhenOpen = blockBelowSolid,
                            ClosedMin = horizMin,
                            ClosedMax = horizMax,
                            OpenMin = vertMin,
                            OpenMax = vertMax
                        };
                        dm.Surfaces.AddRange(surfMap.Values);
                        Vec3 initCMin = bs.Open ? vertMin : horizMin;
                        Vec3 initCMax = bs.Open ? vertMax : horizMax;
                        dm.ColBoxes.Add(new ColBox { Min = initCMin - pivot, Max = initCMax - pivot, MatIdx = cm });
                        dm.LocalBounds = finalizeSub(pivot, surfMap, dm.ColBoxes);
                        moverIdxByKey[mk] = new List<int> { res.DynSubmodels.Count };
                        res.DynSubmodels.Add(dm);
                    }
                    else if (tgt.kind == "piston")
                    {
                        bool isSticky = (n == "minecraft:sticky_piston");
                        string fc = string.IsNullOrEmpty(bs.Facing) ? "up" : bs.Facing;
                        int pdx = 0, pdy = 0, pdz = 0;
                        Vec3 moveVec, pDir;
                        if (fc == "up")         { pdy = 1;  moveVec = new Vec3(0, 0, _s);  pDir = new Vec3(0, 0, 1); }
                        else if (fc == "down")  { pdy = -1; moveVec = new Vec3(0, 0, -_s); pDir = new Vec3(0, 0, -1); }
                        else if (fc == "east")  { pdx = 1;  moveVec = new Vec3(_cfg.MirrorX ? -_s : _s, 0, 0); pDir = new Vec3(_cfg.MirrorX ? -1 : 1, 0, 0); }
                        else if (fc == "west")  { pdx = -1; moveVec = new Vec3(_cfg.MirrorX ? _s : -_s, 0, 0); pDir = new Vec3(_cfg.MirrorX ? 1 : -1, 0, 0); }
                        else if (fc == "north") { pdz = -1; moveVec = new Vec3(0, _s, 0);  pDir = new Vec3(0, 1, 0); }
                        else                    { pdz = 1;  moveVec = new Vec3(0, -_s, 0); pDir = new Vec3(0, -1, 0); }

                        // Trace pushable solid blocks along piston facing (up to 12 blocks; buttons/plates/torches/carpets/etc. are NOT pushed as full cubes!)
                        var pushedBlocks = new List<(int bx, int by, int bz)>();
                        bool canPush = true;
                        for (int step = 1; step <= 13; step++)
                        {
                            int bx = tgt.tx + pdx * step, by = tgt.ty + pdy * step, bz = tgt.tz + pdz * step;
                            if (!inB(bx, by, bz)) { canPush = false; break; }
                            var pbsCheck = world[bx, by, bz];
                            string pbn = pbsCheck.Name;
                            if (MaterialCatalog.IsAirLike(pbn) || pbn == "minecraft:water" || pbn == "minecraft:lava") break;
                            if (pbn.EndsWith("_button") || pbn.EndsWith("_pressure_plate") ||
                                MaterialCatalog.IsTorchOrSmall(pbn) || MaterialCatalog.IsCrossPlant(pbn) ||
                                MaterialCatalog.IsCarpet(pbn) || MaterialCatalog.IsRail(pbn) ||
                                MaterialCatalog.IsSignOrBanner(pbn) || MaterialCatalog.IsDoor(pbn) ||
                                MaterialCatalog.IsTrapdoor(pbn) || MaterialCatalog.IsMicroBlock(pbn))
                            {
                                // Non-cube decorative attachment (e.g. button resting on decorative floor piston) -> do not push/turn into a full cube!
                                canPush = false; break;
                            }
                            if (step > 12 || pbn == "minecraft:bedrock" || pbn == "minecraft:obsidian" || pbn == "minecraft:crying_obsidian" ||
                                pbn == "minecraft:barrier" || pbn.EndsWith("command_block") || pbn == "minecraft:reinforced_deepslate" ||
                                (!MaterialCatalog.IsFullOpaqueCube(pbsCheck) && !MaterialCatalog.IsGlassOrIce(pbn)))
                            {
                                canPush = false; break;
                            }
                            pushedBlocks.Add((bx, by, bz));
                        }
                        if (!canPush) continue;

                        dynKeys.Add(mk);
                        foreach (var pb in pushedBlocks) dynKeys.Add(_vol.BlockKey(pb.bx, pb.by, pb.bz));

                        // 1a. Emit static 12px stone piston base directly into static world geometry + static collision!
                        int mInner = _cat.RegisterMinecraftMat("piston_inner", "piston_inner", false, false, false, 17, 255, 255, 255, false, 0, null, false);
                        int mBot   = _cat.RegisterMinecraftMat("piston_bottom", "piston_bottom", false, false, false, 17, 255, 255, 255, false, 0, null, false);
                        int mSide  = _cat.RegisterSubRectMat("piston_ext_side", "piston_side", 0, 4, 16, 12, 17);
                        float pth = 4f * px;
                        Vec3 baseMin, baseMax;
                        int mT = mSide, mB = mSide, mPX = mSide, mNX = mSide, mNY = mSide, mPY = mSide;
                        if (fc == "up")         { baseMin = new Vec3(x0, y0, z0);       baseMax = new Vec3(x1, y1, z1 - pth); mT = mInner; mB = mBot; }
                        else if (fc == "down")  { baseMin = new Vec3(x0, y0, z0 + pth); baseMax = new Vec3(x1, y1, z1);       mB = mInner; mT = mBot; }
                        else if (fc == "east")  { baseMin = new Vec3(x0, y0, z0);       baseMax = new Vec3(x1 - pth, y1, z1); mPX = mInner; mNX = mBot; }
                        else if (fc == "west")  { baseMin = new Vec3(x0 + pth, y0, z0); baseMax = new Vec3(x1, y1, z1);       mNX = mInner; mPX = mBot; }
                        else if (fc == "north") { baseMin = new Vec3(x0, y0, z0);       baseMax = new Vec3(x1, y1 - pth, z1); mPY = mInner; mNY = mBot; }
                        else                    { baseMin = new Vec3(x0, y0 + pth, z0); baseMax = new Vec3(x1, y1, z1);       mNY = mInner; mPY = mBot; }
                        _curEmissive = false;
                        EmitBox6Oriented(mT, mB, mPX, mNX, mNY, mPY, baseMin, baseMax, pDir);
                        _extraColBoxes.Add(new ColBox { Min = baseMin, Max = baseMax, MatIdx = MaterialCatalog.CMAT_ROCK });

                        // 1b. Create tiny hidden piston_shaft bridge (fills the 4px gap between static base & extended head shaft when extended!)
                        int mFace = _cat.RegisterMinecraftMat(isSticky ? "piston_top_sticky" : "piston_top", isSticky ? "piston_top_sticky" : "piston_top", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                        int mBack = _cat.RegisterMinecraftMat("piston_top", "piston_top", false, false, false, 21, 255, 255, 255, false, 0, null, false);
                        int mRim  = _cat.RegisterSubRectMat("piston_head_rim", "piston_side", 0, 0, 16, 4, 21);
                        int mArm  = _cat.RegisterSubRectRotated90Mat("piston_arm_wood", "piston_side", 0, 0, 16, 4, 21);
                        float rLo = 6f * px, rHi = 10f * px;
                        Vec3 pPivot = new Vec3(xm, ym, (z0 + z1) * 0.5f);

                        Vec3 shMin, shMax;
                        if (fc == "up")         { shMin = new Vec3(x0 + rLo, y0 + rLo, z1 - pth - px); shMax = new Vec3(x0 + rHi, y0 + rHi, z1 + px); }
                        else if (fc == "down")  { shMin = new Vec3(x0 + rLo, y0 + rLo, z0 - px);       shMax = new Vec3(x0 + rHi, y0 + rHi, z0 + pth + px); }
                        else if (fc == "east")  { shMin = new Vec3(x1 - pth - px, y0 + rLo, z0 + rLo); shMax = new Vec3(x1 + px, y0 + rHi, z0 + rHi); }
                        else if (fc == "west")  { shMin = new Vec3(x0 - px, y0 + rLo, z0 + rLo);       shMax = new Vec3(x0 + pth + px, y0 + rHi, z0 + rHi); }
                        else if (fc == "north") { shMin = new Vec3(x0 + rLo, y1 - pth - px, z0 + rLo); shMax = new Vec3(x0 + rHi, y1 + px, z0 + rHi); }
                        else                    { shMin = new Vec3(x0 + rLo, y0 - px, z0 + rLo);       shMax = new Vec3(x0 + rHi, y0 + pth + px, z0 + rHi); }

                        var shSurf = new Dictionary<int, SurfAcc>();
                        _dynSurfOverride = shSurf; _dynPivot = pPivot;
                        EmitBox6Oriented(mArm, mArm, mArm, mArm, mArm, mArm, shMin, shMax, pDir);
                        _dynSurfOverride = null;
                        var dmShaft = new DynamicSubmodel
                        {
                            TargetName = $"mc_rs_pshaft_{pistonCnt}",
                            Kind = "piston_shaft",
                            Origin = pPivot,
                            InitiallyVisible = false
                        };
                        dmShaft.Surfaces.AddRange(shSurf.Values);
                        dmShaft.ColBoxes.Add(new ColBox { Min = shMin - pPivot, Max = shMax - pPivot, MatIdx = MaterialCatalog.CMAT_WOOD });
                        dmShaft.LocalBounds = finalizeSub(pPivot, shSurf, dmShaft.ColBoxes);
                        int shaftIdx = res.DynSubmodels.Count;
                        res.DynSubmodels.Add(dmShaft);

                        // 1c. Create moving piston_head (4px head plate + 12px shaft hidden inside base when retracted!)
                        Vec3 hdMin, hdMax, armMin, armMax;
                        int hT = mRim, hB = mRim, hPX = mRim, hNX = mRim, hNY = mRim, hPY = mRim;
                        if (fc == "up")
                        {
                            hdMin = new Vec3(x0, y0, z1 - pth); hdMax = new Vec3(x1, y1, z1); hT = mFace; hB = mBack;
                            armMin = new Vec3(x0 + rLo, y0 + rLo, z0 + 0.5f * px); armMax = new Vec3(x0 + rHi, y0 + rHi, z1 - pth);
                        }
                        else if (fc == "down")
                        {
                            hdMin = new Vec3(x0, y0, z0); hdMax = new Vec3(x1, y1, z0 + pth); hB = mFace; hT = mBack;
                            armMin = new Vec3(x0 + rLo, y0 + rLo, z0 + pth); armMax = new Vec3(x0 + rHi, y0 + rHi, z1 - 0.5f * px);
                        }
                        else if (fc == "east")
                        {
                            hdMin = new Vec3(x1 - pth, y0, z0); hdMax = new Vec3(x1, y1, z1); hPX = mFace; hNX = mBack;
                            armMin = new Vec3(x0 + 0.5f * px, y0 + rLo, z0 + rLo); armMax = new Vec3(x1 - pth, y0 + rHi, z0 + rHi);
                        }
                        else if (fc == "west")
                        {
                            hdMin = new Vec3(x0, y0, z0); hdMax = new Vec3(x0 + pth, y1, z1); hNX = mFace; hPX = mBack;
                            armMin = new Vec3(x0 + pth, y0 + rLo, z0 + rLo); armMax = new Vec3(x1 - 0.5f * px, y0 + rHi, z0 + rHi);
                        }
                        else if (fc == "north")
                        {
                            hdMin = new Vec3(x0, y1 - pth, z0); hdMax = new Vec3(x1, y1, z1); hPY = mFace; hNY = mBack;
                            armMin = new Vec3(x0 + rLo, y0 + 0.5f * px, z0 + rLo); armMax = new Vec3(x0 + rHi, y1 - pth, z0 + rHi);
                        }
                        else
                        {
                            hdMin = new Vec3(x0, y0, z0); hdMax = new Vec3(x1, y0 + pth, z1); hNY = mFace; hPY = mBack;
                            armMin = new Vec3(x0 + rLo, y0 + pth, z0 + rLo); armMax = new Vec3(x0 + rHi, y1 - 0.5f * px, z0 + rHi);
                        }
                        var hdSurf = new Dictionary<int, SurfAcc>();
                        _dynSurfOverride = hdSurf; _dynPivot = pPivot;
                        EmitBox6Oriented(hT, hB, hPX, hNX, hNY, hPY, hdMin, hdMax, pDir);
                        EmitBox6Oriented(mArm, mArm, mArm, mArm, mArm, mArm, armMin, armMax, pDir);
                        _dynSurfOverride = null;
                        var dmHead = new DynamicSubmodel
                        {
                            TargetName = $"mc_rs_phead_{pistonCnt}",
                            Kind = "piston_head",
                            Origin = pPivot,
                            OpenMove = moveVec,
                            IsSticky = isSticky,
                            PairedShaftIdx = shaftIdx,
                            ClosedMin = hdMin,
                            ClosedMax = hdMax,
                            OpenMin = hdMin + moveVec,
                            OpenMax = hdMax + moveVec
                        };
                        dmHead.Surfaces.AddRange(hdSurf.Values);
                        dmHead.ColBoxes.Add(new ColBox { Min = hdMin - pPivot, Max = hdMax - pPivot, MatIdx = MaterialCatalog.CMAT_WOOD });
                        dmHead.LocalBounds = finalizeSub(pPivot, hdSurf, dmHead.ColBoxes);
                        int headIdx = res.DynSubmodels.Count;
                        res.DynSubmodels.Add(dmHead);

                        var idxList = new List<int> { headIdx };

                        // 1d. Create pushed block payload submodel (moves +1 block on extend; retracts ONLY if sticky!)
                        if (pushedBlocks.Count > 0)
                        {
                            Vec3 pMinAll = new Vec3(1e9f, 1e9f, 1e9f), pMaxAll = new Vec3(-1e9f, -1e9f, -1e9f);
                            foreach (var pb in pushedBlocks)
                            {
                                float pbx0 = Math.Min(MxToWx(pb.bx), MxToWx(pb.bx + 1)), pbx1 = Math.Max(MxToWx(pb.bx), MxToWx(pb.bx + 1));
                                float pby0 = MzToWy(pb.bz + 1), pby1 = MzToWy(pb.bz);
                                float pbz0 = MyToWz(pb.by), pbz1 = MyToWz(pb.by + 1);
                                if (pbx0 < pMinAll.X) pMinAll.X = pbx0; if (pby0 < pMinAll.Y) pMinAll.Y = pby0; if (pbz0 < pMinAll.Z) pMinAll.Z = pbz0;
                                if (pbx1 > pMaxAll.X) pMaxAll.X = pbx1; if (pby1 > pMaxAll.Y) pMaxAll.Y = pby1; if (pbz1 > pMaxAll.Z) pMaxAll.Z = pbz1;
                            }
                            Vec3 blkPivot = (pMinAll + pMaxAll) * 0.5f;
                            var blkSurf = new Dictionary<int, SurfAcc>();
                            var blkCols = new List<ColBox>();
                            _dynSurfOverride = blkSurf; _dynPivot = blkPivot;
                            foreach (var pb in pushedBlocks)
                            {
                                var pbs = world[pb.bx, pb.by, pb.bz];
                                float pbx0 = Math.Min(MxToWx(pb.bx), MxToWx(pb.bx + 1)), pbx1 = Math.Max(MxToWx(pb.bx), MxToWx(pb.bx + 1));
                                float pby0 = MzToWy(pb.bz + 1), pby1 = MzToWy(pb.bz);
                                float pbz0 = MyToWz(pb.by), pbz1 = MyToWz(pb.by + 1);
                                EmitBox6(_cat.GetFaceMat(pbs, 0, false), _cat.GetFaceMat(pbs, 1, false),
                                         _cat.GetFaceMat(pbs, 2, false), _cat.GetFaceMat(pbs, 3, false),
                                         _cat.GetFaceMat(pbs, 5, false), _cat.GetFaceMat(pbs, 4, false),
                                         new Vec3(pbx0, pby0, pbz0), new Vec3(pbx1, pby1, pbz1));
                                blkCols.Add(new ColBox { Min = new Vec3(pbx0, pby0, pbz0) - blkPivot, Max = new Vec3(pbx1, pby1, pbz1) - blkPivot, MatIdx = MaterialCatalog.BlockColMat(pbs.Name) });
                            }
                            _dynSurfOverride = null;
                            var dmBlk = new DynamicSubmodel
                            {
                                TargetName = $"mc_rs_pblk_{pistonCnt}",
                                Kind = "piston_block",
                                Origin = blkPivot,
                                OpenMove = moveVec,
                                IsSticky = isSticky,
                                ClosedMin = pMinAll,
                                ClosedMax = pMaxAll,
                                OpenMin = pMinAll + moveVec,
                                OpenMax = pMaxAll + moveVec
                            };
                            dmBlk.Surfaces.AddRange(blkSurf.Values);
                            dmBlk.ColBoxes.AddRange(blkCols);
                            dmBlk.LocalBounds = finalizeSub(blkPivot, blkSurf, dmBlk.ColBoxes);
                            idxList.Add(res.DynSubmodels.Count);
                            res.DynSubmodels.Add(dmBlk);
                        }
                        moverIdxByKey[mk] = idxList;
                        pistonCnt++;
                    }
                }
            }

            // 1b. Create dynamic /setblock submodels for every voxel targeted by a button/plate-linked /setblock command!
            var sbTargets = new Dictionary<int, HashSet<string>>();
            var sbTargetPos = new Dictionary<int, (int tx, int ty, int tz)>();
            foreach (var trig in triggers)
            {
                foreach (int hk in trig.cmdHeads)
                {
                    if (!impulseHeadChains.TryGetValue(hk, out var chain)) continue;
                    foreach (var cbi in chain)
                    {
                        if (TryParseSetBlock(cbi.Command, cbi.Mx, cbi.My, cbi.Mz, WX, WY, WZ, out int stx, out int sty, out int stz, out string sbName))
                        {
                            int sk = _vol.BlockKey(stx, sty, stz);
                            if (!sbTargets.TryGetValue(sk, out var states)) { states = new HashSet<string>(); sbTargets[sk] = states; sbTargetPos[sk] = (stx, sty, stz); }
                            if (!MaterialCatalog.IsAirLike(sbName)) states.Add(sbName);
                        }
                    }
                }
            }
            foreach (var kv in sbTargets)
            {
                int sk = kv.Key;
                var pos = sbTargetPos[sk];
                var initBs = world[pos.tx, pos.ty, pos.tz];
                if (!MaterialCatalog.IsAirLike(initBs.Name)) kv.Value.Add(initBs.Name);
                dynKeys.Add(sk);

                float x0 = Math.Min(MxToWx(pos.tx), MxToWx(pos.tx + 1)), x1 = Math.Max(MxToWx(pos.tx), MxToWx(pos.tx + 1));
                float y0 = MzToWy(pos.tz + 1), y1 = MzToWy(pos.tz);
                float z0 = MyToWz(pos.ty), z1 = MyToWz(pos.ty + 1);
                Vec3 pivot = new Vec3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f);

                foreach (string stateName in kv.Value)
                {
                    if (res.DynSubmodels.Count >= 112) break;
                    var sbs = (stateName == initBs.Name) ? initBs : new BlockState { Name = stateName, Facing = "north", Axis = "y" };
                    var surfMap = new Dictionary<int, SurfAcc>();
                    _dynSurfOverride = surfMap; _dynPivot = pivot; _curEmissive = false;
                    EmitBox6(_cat.GetFaceMat(sbs, 0, false), _cat.GetFaceMat(sbs, 1, false),
                             _cat.GetFaceMat(sbs, 2, false), _cat.GetFaceMat(sbs, 3, false),
                             _cat.GetFaceMat(sbs, 5, false), _cat.GetFaceMat(sbs, 4, false),
                             new Vec3(x0, y0, z0), new Vec3(x1, y1, z1));
                    _dynSurfOverride = null;
                    var dmSb = new DynamicSubmodel
                    {
                        TargetName = $"mc_rs_sb_{sbCnt++}",
                        Kind = "setblock",
                        Origin = pivot,
                        InitiallyVisible = (stateName == initBs.Name),
                        SetBlockGroupKey = sk,
                        SetBlockStateName = stateName,
                        ClosedMin = new Vec3(x0, y0, z0),
                        ClosedMax = new Vec3(x1, y1, z1)
                    };
                    dmSb.Surfaces.AddRange(surfMap.Values);
                    dmSb.ColBoxes.Add(new ColBox { Min = new Vec3(x0, y0, z0) - pivot, Max = new Vec3(x1, y1, z1) - pivot, MatIdx = MaterialCatalog.BlockColMat(stateName) });
                    dmSb.LocalBounds = finalizeSub(pivot, surfMap, dmSb.ColBoxes);
                    res.DynSubmodels.Add(dmSb);
                }
            }

            // 2. Create interactive trigger submodels (buttons & pressure plates) linked to doors/trapdoors/pistons and/or impulse command blocks
            int btnCnt = 0, pltCnt = 0;
            foreach (var trig in triggers)
            {
                if (res.DynSubmodels.Count >= 128) break;
                var linkedIdx = new List<int>();
                foreach (var tgt in trig.targets)
                {
                    if (moverIdxByKey.TryGetValue(_vol.BlockKey(tgt.tx, tgt.ty, tgt.tz), out var mlist))
                        foreach (int midx in mlist)
                            if (!linkedIdx.Contains(midx)) linkedIdx.Add(midx);
                }
                if (linkedIdx.Count == 0 && trig.cmdHeads.Count == 0) continue;

                int tk = _vol.BlockKey(trig.x, trig.y, trig.z);
                dynKeys.Add(tk);
                var bs = world[trig.x, trig.y, trig.z];
                float x0 = Math.Min(MxToWx(trig.x), MxToWx(trig.x + 1)), x1 = Math.Max(MxToWx(trig.x), MxToWx(trig.x + 1));
                float y0 = MzToWy(trig.z + 1), y1 = MzToWy(trig.z);
                float z0 = MyToWz(trig.y), z1 = MyToWz(trig.y + 1);
                float xm = (x0 + x1) * 0.5f, ym = (y0 + y1) * 0.5f, zm = (z0 + z1) * 0.5f;
                int m = _cat.GetFaceMat(bs, 0, false);
                int cm = MaterialCatalog.BlockColMat(bs.Name);

                var surfMap = new Dictionary<int, SurfAcc>();
                _curEmissive = false;
                if (!trig.isPlate)
                {
                    Vec3 bMin, bMax, moveDelta;
                    if (bs.Face == "floor")
                    {
                        bMin = new Vec3(xm - 3*px, ym - 2*px, z0); bMax = new Vec3(xm + 3*px, ym + 2*px, z0 + 2*px);
                        moveDelta = new Vec3(0, 0, -1.2f * px);
                    }
                    else if (bs.Face == "ceiling")
                    {
                        bMin = new Vec3(xm - 3*px, ym - 2*px, z1 - 2*px); bMax = new Vec3(xm + 3*px, ym + 2*px, z1);
                        moveDelta = new Vec3(0, 0, 1.2f * px);
                    }
                    else if (bs.Facing == "east")
                    {
                        bMin = new Vec3(x0, ym - 3*px, zm - 2*px); bMax = new Vec3(x0 + 2*px, ym + 3*px, zm + 2*px);
                        moveDelta = new Vec3(-1.2f * px, 0, 0);
                    }
                    else if (bs.Facing == "west")
                    {
                        bMin = new Vec3(x1 - 2*px, ym - 3*px, zm - 2*px); bMax = new Vec3(x1, ym + 3*px, zm + 2*px);
                        moveDelta = new Vec3(1.2f * px, 0, 0);
                    }
                    else if (bs.Facing == "north")
                    {
                        bMin = new Vec3(xm - 3*px, y0, zm - 2*px); bMax = new Vec3(xm + 3*px, y0 + 2*px, zm + 2*px);
                        moveDelta = new Vec3(0, -1.2f * px, 0);
                    }
                    else
                    {
                        bMin = new Vec3(xm - 3*px, y1 - 2*px, zm - 2*px); bMax = new Vec3(xm + 3*px, y1, zm + 2*px);
                        moveDelta = new Vec3(0, 1.2f * px, 0);
                    }

                    Vec3 pivot = (bMin + bMax) * 0.5f;
                    _dynSurfOverride = surfMap; _dynPivot = pivot;
                    EmitBox(m, bMin, bMax);
                    _dynSurfOverride = null;

                    // Slightly padded hitbox (±4.5u) so shooting OR knifing the button triggers effortlessly!
                    Vec3 pad = new Vec3(4.5f, 4.5f, 4.5f);
                    var dm = new DynamicSubmodel
                    {
                        TargetName = $"mc_rs_btn_{btnCnt++}",
                        Kind = "button",
                        Origin = pivot,
                        OpenMove = moveDelta,
                        HoldSeconds = bs.Name.Contains("wood") || bs.Name.Contains("oak") || bs.Name.Contains("spruce") || bs.Name.Contains("birch") || bs.Name.Contains("bamboo") || bs.Name.Contains("cherry") ? 3.0f : 2.5f,
                        LinkedTargetIndices = linkedIdx,
                        LinkedCmdHeadKeys = trig.cmdHeads
                    };
                    dm.Surfaces.AddRange(surfMap.Values);
                    dm.ColBoxes.Add(new ColBox { Min = (bMin - pad) - pivot, Max = (bMax + pad) - pivot, MatIdx = cm });
                    dm.LocalBounds = finalizeSub(pivot, surfMap, dm.ColBoxes);
                    res.DynSubmodels.Add(dm);
                }
                else
                {
                    Vec3 bMin = new Vec3(x0 + px, y0 + px, z0);
                    Vec3 bMax = new Vec3(x1 - px, y1 - px, z0 + px);
                    Vec3 pivot = new Vec3(xm, ym, z0);
                    _dynSurfOverride = surfMap; _dynPivot = pivot;
                    EmitBox(m, bMin, bMax);
                    _dynSurfOverride = null;

                    var dm = new DynamicSubmodel
                    {
                        TargetName = $"mc_rs_plt_{pltCnt++}",
                        Kind = "plate",
                        Origin = pivot,
                        OpenMove = new Vec3(0, 0, -0.7f * px),
                        HoldSeconds = 0.7f,
                        PlateMin = new Vec3(x0 - 5f, y0 - 5f, z0 - 8f),
                        PlateMax = new Vec3(x1 + 5f, y1 + 5f, z0 + 30f),
                        LinkedTargetIndices = linkedIdx,
                        LinkedCmdHeadKeys = trig.cmdHeads
                    };
                    dm.Surfaces.AddRange(surfMap.Values);
                    dm.ColBoxes.Add(new ColBox { Min = bMin - pivot, Max = bMax - pivot, MatIdx = cm });
                    dm.LocalBounds = finalizeSub(pivot, surfMap, dm.ColBoxes);
                    res.DynSubmodels.Add(dm);
                }
            }

            if (res.DynSubmodels.Count > 0)
                log?.Invoke($"Built {res.DynSubmodels.Count} interactive redstone brushmodels ({btnCnt} buttons, {pltCnt} plates, {doorCnt} doors, {trapCnt} trapdoors, {pistonCnt} pistons, {sbCnt} setblocks)");
            return dynKeys;
        }
    }
}
