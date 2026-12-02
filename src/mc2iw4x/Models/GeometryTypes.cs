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
        public string Axis, Facing, Half, Type, Shape, Face, VertDir, Thick, Part, Attachment;
        public bool Open, Lit, Hanging, Powered, Waterlogged, Extended, Conditional;
        public string Hinge;
        public int Layers, Level, Rotation, Candles, Power, Amount;
        public bool FaceUp, FaceDown, FaceN, FaceS, FaceE, FaceW;
        public string WallN, WallS, WallE, WallW;
    }

    public sealed class BannerPatternLayer
    {
        public string Pattern;
        public string Color;
    }

    public sealed class BannerData
    {
        public List<BannerPatternLayer> Patterns = new List<BannerPatternLayer>();
    }

    public sealed class BlockDisplayEntity
    {
        public float X, Y, Z;
        public float Tx, Ty, Tz;
        public float Sx = 1f, Sy = 1f, Sz = 1f;
        public float[] LeftRot = new float[] { 0f, 0f, 0f, 1f };
        public float[] RightRot = new float[] { 0f, 0f, 0f, 1f };
        public float[] Matrix16; // Optional raw 4x4 row-major matrix
        public float Yaw, Pitch;
        public BlockState State;
    }

    public sealed class ItemDisplayEntity
    {
        public float X, Y, Z;
        public float Tx, Ty, Tz;
        public float Sx = 1f, Sy = 1f, Sz = 1f;
        public float[] LeftRot = new float[] { 0f, 0f, 0f, 1f };
        public float[] RightRot = new float[] { 0f, 0f, 0f, 1f };
        public float[] Matrix16;
        public float Yaw, Pitch;
        public string ItemId;
        public string DisplayMode = "none";
        public string Billboard = "fixed";
    }

    public sealed class TextDisplayEntity
    {
        public float X, Y, Z;
        public float Tx, Ty, Tz;
        public float Sx = 1f, Sy = 1f, Sz = 1f;
        public float[] LeftRot = new float[] { 0f, 0f, 0f, 1f };
        public float[] RightRot = new float[] { 0f, 0f, 0f, 1f };
        public float[] Matrix16;
        public float Yaw, Pitch;
        public string Text = "";
        public string ColorName = "white";
        public bool Bold;
        public bool Italic;
        public int BackgroundArgb = 0x40000000;
        public string Alignment = "center";
        public int LineWidth = 200;
        public bool Shadow;
        public byte TextOpacity = 255;
        public string Billboard = "fixed";
    }

    public sealed class DecoratedPotData
    {
        // Order: [0]=back, [1]=left, [2]=right, [3]=front (Minecraft sherds list order)
        public string[] Sherds = new string[4];
    }

    public sealed class ArmorItemInfo
    {
        public string Id;
        public int? DyedColor; // RGB int from minecraft:dyed_color (leather armor)
    }

    public sealed class ArmorStandEntity
    {
        public float X, Y, Z;
        public float Yaw;
        public bool Small;
        public bool ShowArms;
        public bool NoBasePlate;
        public bool Invisible;
        public ArmorItemInfo Head, Chest, Legs, Feet;
        public float[] HeadPose = new float[] { 0f, 0f, 0f };
        public float[] BodyPose = new float[] { 0f, 0f, 0f };
        public float[] LeftArmPose = new float[] { -10f, 0f, -10f };
        public float[] RightArmPose = new float[] { -15f, 0f, 10f };
        public float[] LeftLegPose = new float[] { -1f, 0f, -1f };
        public float[] RightLegPose = new float[] { 1f, 0f, 1f };
    }

    public sealed class PaintingEntity
    {
        public float X, Y, Z;
        public string Variant;
        public int Facing; // 0=South(+Z_mc), 1=West(-X_mc), 2=North(-Z_mc), 3=East(+X_mc)
    }

    public sealed class CommandBlockInfo
    {
        public int Mx, My, Mz;
        public string Command;
        public string BlockType = "impulse"; // "repeating", "chain", "impulse"
        public string Facing = "up";
        public bool Auto;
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

    public sealed class DynamicSubmodel
    {
        public string TargetName;
        public string Kind; // "door", "trapdoor", "button", "plate", "piston_head", "piston_shaft", "piston_block", "setblock"
        public Vec3 Origin;
        public Vec3 OpenAngles; // (pitch, yaw, roll) target when open; closed is (0,0,0)
        public Vec3 OpenMove;   // World offset delta when pressed (buttons/plates) or extended (pistons)
        public bool InitiallyOpen;
        public bool IsIron;
        public bool IsSticky;
        public bool KeepSolidWhenOpen;
        public bool InitiallyVisible = true;
        public int PairedShaftIdx = -1;     // For piston_head: index of paired piston_shaft submodel
        public int SetBlockGroupKey = -1;   // For setblock: vol.BlockKey(tx, ty, tz)
        public string SetBlockStateName;    // For setblock: normalized block id (e.g. "minecraft:stone")
        public float HoldSeconds = 2.5f;
        public Vec3 PlateMin, PlateMax;
        public Vec3 ClosedMin, ClosedMax;
        public Vec3 OpenMin, OpenMax;
        public List<int> LinkedTargetIndices = new List<int>();
        public List<int> LinkedCmdHeadKeys = new List<int>();
        public List<SurfAcc> Surfaces = new List<SurfAcc>();
        public List<ColBox> ColBoxes = new List<ColBox>();
        public Bounds LocalBounds;
        public int FirstSurfIdx, SurfCount;
        public int ModelIdx; // 1-based *N model index in ClipMap & GfxWorld
        public int LbnIdx;
    }

    public sealed class MatDef
    {
        public int Id;
        public string Key, MatName, ImageName;
        public bool IsTransparent, IsCutout, IsDoubleSided, IsGlossy, IsSky;
        public int SurfType;
        public byte AvgR, AvgG, AvgB;
        public byte[] Thumb16; // 16x16x4 RGBA texture thumbnail for 3D map preview rendering
    }

    public sealed class MinecraftWorldVolume
    {
        public int WX { get; set; }
        public int WY { get; set; }
        public int WZ { get; set; }
        public BlockState[,,] Blocks { get; set; }
        public Dictionary<int, SignData> SignDataMap { get; set; } = new Dictionary<int, SignData>();
        public Dictionary<int, BannerData> BannerDataMap { get; set; } = new Dictionary<int, BannerData>();
        public Dictionary<int, DecoratedPotData> DecoratedPotMap { get; set; } = new Dictionary<int, DecoratedPotData>();
        public List<BlockDisplayEntity> BlockDisplays { get; set; } = new List<BlockDisplayEntity>();
        public List<ItemDisplayEntity> ItemDisplays { get; set; } = new List<ItemDisplayEntity>();
        public List<TextDisplayEntity> TextDisplays { get; set; } = new List<TextDisplayEntity>();
        public List<ArmorStandEntity> ArmorStands { get; set; } = new List<ArmorStandEntity>();
        public List<PaintingEntity> Paintings { get; set; } = new List<PaintingEntity>();
        public List<CommandBlockInfo> CommandBlocks { get; set; } = new List<CommandBlockInfo>();
        public List<NbtMarker> Markers { get; set; } = new List<NbtMarker>();

        public int BlockKey(int x, int y, int z) => (x * WY + y) * WZ + z;
    }
}
