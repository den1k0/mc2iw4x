using System;
using System.Collections.Generic;

namespace Mc2Iw4x.Models
{
    public struct Vec3
    {
        public float X, Y, Z;
        public Vec3(float x, float y, float z) { X = x; Y = y; Z = z; }
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, float s) => new Vec3(a.X * s, a.Y * s, a.Z * s);
        public float Length() => (float)Math.Sqrt(X * X + Y * Y + Z * Z);
        public Vec3 Normalized()
        {
            float l = Length();
            return l > 1e-6f ? new Vec3(X / l, Y / l, Z / l) : new Vec3(0, 0, 1);
        }
        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
    }

    public struct Bounds
    {
        public Vec3 Mid, Half;
        public static Bounds FromMinMax(Vec3 mn, Vec3 mx) => new Bounds
        {
            Mid = new Vec3((mn.X + mx.X) * 0.5f, (mn.Y + mx.Y) * 0.5f, (mn.Z + mx.Z) * 0.5f),
            Half = new Vec3((mx.X - mn.X) * 0.5f, (mx.Y - mn.Y) * 0.5f, (mx.Z - mn.Z) * 0.5f)
        };
    }

    public struct BlockState
    {
        public string Name;
        public string Axis, Facing, Half, Type, Shape, Face, VertDir, Thick, Part;
        public bool Open, Lit, Hanging, Powered, Waterlogged;
        public string Hinge;
        public int Layers, Level, Rotation, Candles;
        public bool FaceUp, FaceDown, FaceN, FaceS, FaceE, FaceW;
        public string WallN, WallS, WallE, WallW;
    }

    public sealed class SignData
    {
        public string[] FrontLines = new string[4];
        public string FrontColor = "black";
        public bool FrontGlow = false;
        public string[] BackLines = new string[4];
        public string BackColor = "black";
        public bool BackGlow = false;
    }

    public sealed class NbtMarker
    {
        public float Mx, My, Mz;
        public string Tag;
    }

    public struct WorldVert
    {
        public Vec3 Pos;
        public float BinormalSign;
        public uint Color;
        public float U, V, LmU, LmV;
        public uint Normal, Tangent;
    }

    public sealed class SurfAcc
    {
        public int MatIdx;
        public List<WorldVert> Verts = new List<WorldVert>();
        public List<int> Indices = new List<int>();
        public Vec3 Min = new Vec3(1e9f, 1e9f, 1e9f), Max = new Vec3(-1e9f, -1e9f, -1e9f);
    }

    public sealed class ColBox
    {
        public Vec3 Min, Max;
        public int MatIdx;
    }

    public struct BspPlane { public Vec3 Normal; public float Dist; public int Type; }
    public sealed class BspNode { public int PlaneIdx, Left, Right; }
    public sealed class BspLeaf { public int LbnIdx, Contents; public Bounds Bounds; }
    public sealed class Lbn { public int BrushCount, FirstBrushIdx, Contents; }

    public sealed class MatDef
    {
        public int Id;
        public string Key, MatName, ImageName;
        public bool IsTransparent, IsCutout, IsDoubleSided, IsGlossy, IsSky;
        public int SurfType;
        public byte AvgR, AvgG, AvgB;
    }

    public sealed class MinecraftWorldVolume
    {
        public int WX { get; set; }
        public int WY { get; set; }
        public int WZ { get; set; }
        public BlockState[,,] Blocks { get; set; }
        public Dictionary<int, SignData> SignDataMap { get; set; } = new Dictionary<int, SignData>();
        public List<NbtMarker> Markers { get; set; } = new List<NbtMarker>();

        public int BlockKey(int x, int y, int z) => (x * WY + y) * WZ + z;
    }
}
