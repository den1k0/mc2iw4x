using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using Mc2Iw4x.Models;

namespace Mc2Iw4x.Nbt
{
    public sealed class NbtReader
    {
        private readonly BinaryReader _br;

        private NbtReader(Stream s) { _br = new BinaryReader(s, Encoding.UTF8); }

        private short RShort() { byte[] b = _br.ReadBytes(2); Array.Reverse(b); return BitConverter.ToInt16(b, 0); }
        private int RInt() { byte[] b = _br.ReadBytes(4); Array.Reverse(b); return BitConverter.ToInt32(b, 0); }
        private long RLong() { byte[] b = _br.ReadBytes(8); Array.Reverse(b); return BitConverter.ToInt64(b, 0); }
        private float RFloat() { byte[] b = _br.ReadBytes(4); Array.Reverse(b); return BitConverter.ToSingle(b, 0); }
        private double RDouble() { byte[] b = _br.ReadBytes(8); Array.Reverse(b); return BitConverter.ToDouble(b, 0); }
        private string RStr() { ushort l = (ushort)RShort(); return l == 0 ? "" : Encoding.UTF8.GetString(_br.ReadBytes(l)); }

        private object ReadPayload(byte t)
        {
            switch (t)
            {
                case 1: return _br.ReadSByte();
                case 2: return RShort();
                case 3: return RInt();
                case 4: return RLong();
                case 5: return RFloat();
                case 6: return RDouble();
                case 7: return _br.ReadBytes(RInt());
                case 8: return RStr();
                case 9:
                    byte ct = _br.ReadByte();
                    int len = RInt();
                    var list = new List<object>(Math.Max(0, len));
                    for (int i = 0; i < len; i++) list.Add(ReadPayload(ct));
                    return list;
                case 10:
                    var d = new Dictionary<string, object>();
                    while (true)
                    {
                        byte nt = _br.ReadByte();
                        if (nt == 0) break;
                        d[RStr()] = ReadPayload(nt);
                    }
                    return d;
                case 11:
                    int il = RInt();
                    var ia = new int[il];
                    for (int i = 0; i < il; i++) ia[i] = RInt();
                    return ia;
                case 12:
                    int ll = RInt();
                    var la = new long[ll];
                    for (int i = 0; i < ll; i++) la[i] = RLong();
                    return la;
                default:
                    throw new InvalidDataException("Unknown NBT tag type: " + t);
            }
        }

        public static Dictionary<string, object> ReadFile(string path)
        {
            byte[] raw = File.ReadAllBytes(path);
            bool isGzip = raw.Length >= 2 && raw[0] == 0x1F && raw[1] == 0x8B;
            using (var ms = new MemoryStream(raw))
            using (Stream s = isGzip ? (Stream)new GZipStream(ms, CompressionMode.Decompress) : ms)
            {
                var r = new NbtReader(s);
                byte rt = r._br.ReadByte();
                if (rt != 10) throw new InvalidDataException("NBT root is not TAG_Compound in " + path);
                r.RStr();
                return (Dictionary<string, object>)r.ReadPayload(10);
            }
        }

        public static string CleanSignLine(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw.Trim();
            if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"')
                s = s.Substring(1, s.Length - 2);
            // Also handle JSON text component {"text":"..."}
            if (s.StartsWith("{") && s.Contains("\"text\""))
            {
                int idx = s.IndexOf("\"text\"");
                int c = s.IndexOf(':', idx);
                int q1 = c >= 0 ? s.IndexOf('"', c + 1) : -1;
                int q2 = q1 >= 0 ? s.IndexOf('"', q1 + 1) : -1;
                if (q1 >= 0 && q2 > q1) s = s.Substring(q1 + 1, q2 - q1 - 1);
            }
            s = s.Replace("\\\"", "\"").Replace("\\\\", "\\");
            return s.Trim();
        }

        public static MinecraftWorldVolume LoadPlacements(IList<StructurePlacement> placements, Action<string> log = null)
        {
            if (placements == null || placements.Count == 0)
                throw new ArgumentException("At least one .nbt structure file is required.");

            var loaded = new List<Tuple<StructurePlacement, Dictionary<string, object>, int, int, int>>();
            int minX = int.MaxValue, minY = int.MaxValue, minZ = int.MaxValue;
            int maxX = int.MinValue, maxY = int.MinValue, maxZ = int.MinValue;

            foreach (var pl in placements)
            {
                if (!File.Exists(pl.FilePath))
                    throw new FileNotFoundException("NBT structure file not found: " + pl.FilePath, pl.FilePath);

                var root = ReadFile(pl.FilePath);
                int sx = 1, sy = 1, sz = 1;
                if (root.ContainsKey("size"))
                {
                    var szList = (List<object>)root["size"];
                    sx = Convert.ToInt32(szList[0]);
                    sy = Convert.ToInt32(szList[1]);
                    sz = Convert.ToInt32(szList[2]);
                }
                if (pl.OffsetX < minX) minX = pl.OffsetX;
                if (pl.OffsetY < minY) minY = pl.OffsetY;
                if (pl.OffsetZ < minZ) minZ = pl.OffsetZ;
                if (pl.OffsetX + sx > maxX) maxX = pl.OffsetX + sx;
                if (pl.OffsetY + sy > maxY) maxY = pl.OffsetY + sy;
                if (pl.OffsetZ + sz > maxZ) maxZ = pl.OffsetZ + sz;

                loaded.Add(Tuple.Create(pl, root, sx, sy, sz));
                log?.Invoke($"  Loaded {Path.GetFileName(pl.FilePath)} ({sx}x{sy}x{sz}) at ({pl.OffsetX}, {pl.OffsetY}, {pl.OffsetZ})");
            }

            int wx = Math.Max(1, maxX - minX);
            int wy = Math.Max(1, maxY - minY);
            int wz = Math.Max(1, maxZ - minZ);

            var vol = new MinecraftWorldVolume
            {
                WX = wx,
                WY = wy,
                WZ = wz,
                Blocks = new BlockState[wx, wy, wz]
            };
            for (int x = 0; x < wx; x++)
                for (int y = 0; y < wy; y++)
                    for (int z = 0; z < wz; z++)
                        vol.Blocks[x, y, z] = new BlockState { Name = "minecraft:air", Layers = 1 };

            foreach (var item in loaded)
            {
                var pl = item.Item1;
                var root = item.Item2;
                int ox = pl.OffsetX - minX;
                int oy = pl.OffsetY - minY;
                int oz = pl.OffsetZ - minZ;

                var pal = new List<BlockState>();
                foreach (var po in (List<object>)root["palette"])
                {
                    var pd = (Dictionary<string, object>)po;
                    var bs = new BlockState
                    {
                        Name = (string)pd["Name"],
                        Layers = 1,
                        Level = 0,
                        Candles = 1,
                        Half = "bottom",
                        Type = "bottom",
                        Shape = "straight",
                        Facing = "north",
                        Axis = "y",
                        Face = "wall",
                        Hinge = "left",
                        VertDir = "down",
                        Thick = "tip",
                        Part = "foot",
                        WallN = "none",
                        WallS = "none",
                        WallE = "none",
                        WallW = "none"
                    };
                    if (pd.ContainsKey("Properties"))
                    {
                        var pr = (Dictionary<string, object>)pd["Properties"];
                        string v;
                        Func<string, string> g = k => pr.ContainsKey(k) ? pr[k].ToString() : null;
                        if ((v = g("axis")) != null) bs.Axis = v;
                        if ((v = g("facing")) != null) bs.Facing = v;
                        if ((v = g("half")) != null) bs.Half = v;
                        if ((v = g("type")) != null) bs.Type = v;
                        if ((v = g("shape")) != null) bs.Shape = v;
                        if ((v = g("face")) != null) bs.Face = v;
                        if ((v = g("hinge")) != null) bs.Hinge = v;
                        if ((v = g("part")) != null) bs.Part = v;
                        if ((v = g("vertical_direction")) != null) bs.VertDir = v;
                        if ((v = g("thickness")) != null) bs.Thick = v;
                        if ((v = g("open")) != null) bs.Open = (v == "true");
                        if ((v = g("lit")) != null) bs.Lit = (v == "true");
                        if ((v = g("hanging")) != null) bs.Hanging = (v == "true");
                        if ((v = g("powered")) != null) bs.Powered = (v == "true");
                        if ((v = g("waterlogged")) != null) bs.Waterlogged = (v == "true");
                        if ((v = g("layers")) != null) int.TryParse(v, out bs.Layers);
                        if ((v = g("level")) != null) int.TryParse(v, out bs.Level);
                        if ((v = g("rotation")) != null) int.TryParse(v, out bs.Rotation);
                        if ((v = g("candles")) != null) int.TryParse(v, out bs.Candles);
                        if ((v = g("up")) != null) bs.FaceUp = (v == "true");
                        if ((v = g("down")) != null) bs.FaceDown = (v == "true");
                        if ((v = g("north")) != null) { bs.FaceN = (v == "true"); bs.WallN = v; }
                        if ((v = g("south")) != null) { bs.FaceS = (v == "true"); bs.WallS = v; }
                        if ((v = g("east")) != null) { bs.FaceE = (v == "true"); bs.WallE = v; }
                        if ((v = g("west")) != null) { bs.FaceW = (v == "true"); bs.WallW = v; }
                    }
                    pal.Add(bs);
                }

                foreach (var bo in (List<object>)root["blocks"])
                {
                    var bd = (Dictionary<string, object>)bo;
                    var pos = (List<object>)bd["pos"];
                    int gx = ox + Convert.ToInt32(pos[0]);
                    int gy = oy + Convert.ToInt32(pos[1]);
                    int gz = oz + Convert.ToInt32(pos[2]);
                    if (gx < 0 || gx >= wx || gy < 0 || gy >= wy || gz < 0 || gz >= wz) continue;

                    int stIdx = Convert.ToInt32(bd["state"]);
                    var bstate = pal[stIdx];
                    if (bstate.Name != "minecraft:structure_void")
                        vol.Blocks[gx, gy, gz] = bstate;

                    if (bd.ContainsKey("nbt"))
                    {
                        var bnbt = (Dictionary<string, object>)bd["nbt"];
                        if (bnbt.ContainsKey("front_text") || bnbt.ContainsKey("back_text") || bnbt.ContainsKey("Text1"))
                        {
                            var sd = new SignData();
                            Action<string, string[], Action<string>, Action<bool>> parseFace = (k, linesArr, setCol, setGlow) =>
                            {
                                if (!bnbt.ContainsKey(k)) return;
                                var ft = (Dictionary<string, object>)bnbt[k];
                                if (ft.ContainsKey("color")) setCol(ft["color"].ToString());
                                if (ft.ContainsKey("has_glowing_text")) setGlow(Convert.ToInt32(ft["has_glowing_text"]) != 0);
                                if (ft.ContainsKey("messages"))
                                {
                                    var msgs = (List<object>)ft["messages"];
                                    for (int mi = 0; mi < Math.Min(4, msgs.Count); mi++)
                                        linesArr[mi] = CleanSignLine(msgs[mi].ToString());
                                }
                            };
                            parseFace("front_text", sd.FrontLines, c => sd.FrontColor = c, g => sd.FrontGlow = g);
                            parseFace("back_text", sd.BackLines, c => sd.BackColor = c, g => sd.BackGlow = g);
                            // Legacy pre-1.20 sign format (Text1..Text4)
                            if (bnbt.ContainsKey("Text1"))
                            {
                                for (int ti = 0; ti < 4; ti++)
                                    if (bnbt.ContainsKey("Text" + (ti + 1)))
                                        sd.FrontLines[ti] = CleanSignLine(bnbt["Text" + (ti + 1)].ToString());
                                if (bnbt.ContainsKey("Color")) sd.FrontColor = bnbt["Color"].ToString();
                                if (bnbt.ContainsKey("GlowingText")) sd.FrontGlow = Convert.ToInt32(bnbt["GlowingText"]) != 0;
                            }
                            vol.SignDataMap[vol.BlockKey(gx, gy, gz)] = sd;
                        }
                    }
                }

                if (root.ContainsKey("entities"))
                {
                    foreach (var eo in (List<object>)root["entities"])
                    {
                        var ed = (Dictionary<string, object>)eo;
                        if (!ed.ContainsKey("nbt")) continue;
                        var nbt = (Dictionary<string, object>)ed["nbt"];
                        if (!nbt.ContainsKey("Tags")) continue;
                        var pos = (List<object>)ed["pos"];
                        float ex = ox + (float)Convert.ToDouble(pos[0]);
                        float ey = oy + (float)Convert.ToDouble(pos[1]);
                        float ez = oz + (float)Convert.ToDouble(pos[2]);
                        foreach (var t in (List<object>)nbt["Tags"])
                            vol.Markers.Add(new NbtMarker { Mx = ex, My = ey, Mz = ez, Tag = t.ToString() });
                    }
                }
            }

            log?.Invoke($"Assembled world volume: {wx} x {wy} x {wz} ({vol.SignDataMap.Count} signs, {vol.Markers.Count} markers)");
            return vol;
        }
    }
}
