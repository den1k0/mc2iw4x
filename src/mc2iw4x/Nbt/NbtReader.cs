using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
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

        private static BlockState ParseBlockState(Dictionary<string, object> pd)
        {
            string bname = pd.ContainsKey("Name") ? pd["Name"].ToString()
                : (pd.ContainsKey("id") ? pd["id"].ToString() : "minecraft:air");
            var bs = new BlockState
            {
                Name = bname,
                Layers = 1,
                Level = 0,
                Candles = 1,
                Power = 0,
                Amount = 1,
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
                WallW = "none",
                Lit = bname.Contains("redstone_") && bname.Contains("torch")
            };
            Dictionary<string, object> pr = null;
            if (pd.ContainsKey("Properties") && pd["Properties"] is Dictionary<string, object> pr1) pr = pr1;
            else if (pd.ContainsKey("properties") && pd["properties"] is Dictionary<string, object> pr2) pr = pr2;
            if (pr != null)
            {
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
                if ((v = g("attachment")) != null) bs.Attachment = v;
                if ((v = g("vertical_direction")) != null) bs.VertDir = v;
                if ((v = g("thickness")) != null) bs.Thick = v;
                if ((v = g("open")) != null) bs.Open = (v == "true");
                if ((v = g("lit")) != null) bs.Lit = (v == "true");
                if ((v = g("hanging")) != null) bs.Hanging = (v == "true");
                if ((v = g("powered")) != null) bs.Powered = (v == "true");
                if ((v = g("waterlogged")) != null) bs.Waterlogged = (v == "true");
                if ((v = g("extended")) != null) bs.Extended = (v == "true");
                if ((v = g("conditional")) != null) bs.Conditional = (v == "true");
                if ((v = g("layers")) != null) int.TryParse(v, out bs.Layers);
                if ((v = g("level")) != null) int.TryParse(v, out bs.Level);
                if ((v = g("rotation")) != null) int.TryParse(v, out bs.Rotation);
                if ((v = g("candles")) != null) int.TryParse(v, out bs.Candles);
                if ((v = g("power")) != null) int.TryParse(v, out bs.Power);
                if ((v = g("flower_amount")) != null) int.TryParse(v, out bs.Amount);
                if ((v = g("segment_amount")) != null) int.TryParse(v, out bs.Amount);
                if ((v = g("pickles")) != null) int.TryParse(v, out bs.Amount);
                if ((v = g("up")) != null) bs.FaceUp = (v == "true");
                if ((v = g("down")) != null) bs.FaceDown = (v == "true");
                if ((v = g("north")) != null) { bs.FaceN = (v == "true"); bs.WallN = v; }
                if ((v = g("south")) != null) { bs.FaceS = (v == "true"); bs.WallS = v; }
                if ((v = g("east")) != null) { bs.FaceE = (v == "true"); bs.WallE = v; }
                if ((v = g("west")) != null) { bs.FaceW = (v == "true"); bs.WallW = v; }
            }
            // Aquatic blocks that are always intrinsically waterlogged in Minecraft (no waterlogged property in NBT)
            if (bname == "minecraft:kelp" || bname == "minecraft:kelp_plant" ||
                bname == "minecraft:seagrass" || bname == "minecraft:tall_seagrass" ||
                bname == "minecraft:bubble_column")
                bs.Waterlogged = true;
            return bs;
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
                    pal.Add(ParseBlockState((Dictionary<string, object>)po));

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
                        if (bnbt.ContainsKey("patterns") || bnbt.ContainsKey("Patterns"))
                        {
                            var bdata = new BannerData();
                            if (bnbt.ContainsKey("patterns") && bnbt["patterns"] is List<object> plist)
                            {
                                foreach (var po2 in plist)
                                {
                                    if (po2 is Dictionary<string, object> pd2)
                                    {
                                        string pat = pd2.ContainsKey("pattern") ? pd2["pattern"].ToString() : null;
                                        string col = pd2.ContainsKey("color") ? pd2["color"].ToString() : "white";
                                        if (!string.IsNullOrEmpty(pat)) bdata.Patterns.Add(new BannerPatternLayer { Pattern = pat, Color = col });
                                    }
                                }
                            }
                            if (bnbt.ContainsKey("Patterns") && bnbt["Patterns"] is List<object> legacyList)
                            {
                                foreach (var po2 in legacyList)
                                {
                                    if (po2 is Dictionary<string, object> pd2)
                                    {
                                        string pat = pd2.ContainsKey("Pattern") ? pd2["Pattern"].ToString() : null;
                                        string col = pd2.ContainsKey("Color") ? Mc2Iw4x.Textures.BannerRenderer.ColorFromLegacyId(Convert.ToInt32(pd2["Color"])) : "white";
                                        if (!string.IsNullOrEmpty(pat)) bdata.Patterns.Add(new BannerPatternLayer { Pattern = pat, Color = col });
                                    }
                                }
                            }
                            if (bdata.Patterns.Count > 0)
                                vol.BannerDataMap[vol.BlockKey(gx, gy, gz)] = bdata;
                        }
                        if (bnbt.ContainsKey("Command") && bnbt["Command"] != null)
                        {
                            string cmd = bnbt["Command"].ToString().Trim();
                            if (!string.IsNullOrEmpty(cmd))
                            {
                                string cbType = (bstate.Name == "minecraft:repeating_command_block") ? "repeating"
                                    : (bstate.Name == "minecraft:chain_command_block" ? "chain" : "impulse");
                                bool isAuto = bnbt.ContainsKey("auto") && Convert.ToInt32(bnbt["auto"]) != 0;
                                vol.CommandBlocks.Add(new CommandBlockInfo
                                {
                                    Mx = gx, My = gy, Mz = gz,
                                    Command = cmd,
                                    BlockType = cbType,
                                    Facing = string.IsNullOrEmpty(bstate.Facing) ? "up" : bstate.Facing,
                                    Auto = isAuto
                                });
                            }
                        }
                        if (bnbt.ContainsKey("sherds") && bnbt["sherds"] is List<object> sherdList && sherdList.Count > 0)
                        {
                            var dpd = new DecoratedPotData();
                            for (int si = 0; si < Math.Min(4, sherdList.Count); si++)
                                dpd.Sherds[si] = sherdList[si]?.ToString();
                            vol.DecoratedPotMap[vol.BlockKey(gx, gy, gz)] = dpd;
                        }
                    }
                }

                if (root.ContainsKey("entities"))
                {
                    foreach (var eo in (List<object>)root["entities"])
                    {
                        var ed = (Dictionary<string, object>)eo;
                        if (!ed.ContainsKey("nbt") || !ed.ContainsKey("pos")) continue;
                        var nbt = (Dictionary<string, object>)ed["nbt"];
                        var pos = (List<object>)ed["pos"];
                        float ex = ox + (float)Convert.ToDouble(pos[0]);
                        float ey = oy + (float)Convert.ToDouble(pos[1]);
                        float ez = oz + (float)Convert.ToDouble(pos[2]);
                        ParseEntityCompound(nbt, ex, ey, ez, vol, 0);
                    }
                }
            }

            log?.Invoke($"Assembled world volume: {wx} x {wy} x {wz} ({vol.SignDataMap.Count} signs, {vol.BannerDataMap.Count} banners, {vol.BlockDisplays.Count} block_displays, {vol.ItemDisplays.Count} item_displays, {vol.TextDisplays.Count} text_displays, {vol.ArmorStands.Count} armor_stands, {vol.Paintings.Count} paintings, {vol.CommandBlocks.Count} cmd_blocks, {vol.Markers.Count} markers)");
            return vol;
        }

        private static ArmorItemInfo ParseArmorItem(object obj)
        {
            if (!(obj is Dictionary<string, object> d) || !d.ContainsKey("id")) return null;
            string id = d["id"]?.ToString();
            if (string.IsNullOrEmpty(id) || id == "minecraft:air") return null;
            int? dye = null;
            if (d.ContainsKey("components") && d["components"] is Dictionary<string, object> comp)
            {
                if (comp.TryGetValue("minecraft:dyed_color", out var dc))
                {
                    if (dc is Dictionary<string, object> dcd && dcd.TryGetValue("rgb", out var rgb))
                        dye = Convert.ToInt32(rgb) & 0xFFFFFF;
                    else if (dc != null)
                        dye = Convert.ToInt32(dc) & 0xFFFFFF;
                }
            }
            else if (d.ContainsKey("tag") && d["tag"] is Dictionary<string, object> tag &&
                     tag.TryGetValue("display", out var dispObj) && dispObj is Dictionary<string, object> disp &&
                     disp.TryGetValue("color", out var colObj))
            {
                dye = Convert.ToInt32(colObj) & 0xFFFFFF;
            }
            return new ArmorItemInfo { Id = id, DyedColor = dye };
        }

        private static void ReadPoseVec(Dictionary<string, object> pose, string key, ref float[] dst)
        {
            if (pose.TryGetValue(key, out var v) && v is List<object> list && list.Count >= 3)
                dst = new[] { (float)Convert.ToDouble(list[0]), (float)Convert.ToDouble(list[1]), (float)Convert.ToDouble(list[2]) };
        }

        private static void ParseEntityCompound(Dictionary<string, object> nbt, float ex, float ey, float ez, MinecraftWorldVolume vol, int depth)
        {
            if (nbt == null || nbt.Count == 0 || depth > 8) return;

            if (nbt.ContainsKey("Tags") && nbt["Tags"] is List<object> tagList)
            {
                foreach (var t in tagList)
                    vol.Markers.Add(new NbtMarker { Mx = ex, My = ey, Mz = ez, Tag = t.ToString() });
            }

            string eid = nbt.ContainsKey("id") ? nbt["id"].ToString() : "";
            if (eid == "minecraft:block_display" && nbt.ContainsKey("block_state"))
            {
                BlockState bstate;
                if (nbt["block_state"] is Dictionary<string, object> bsDict)
                    bstate = ParseBlockState(bsDict);
                else if (nbt["block_state"] is string bsStr)
                    bstate = ParseBlockState(new Dictionary<string, object> { ["id"] = bsStr });
                else
                    bstate = new BlockState { Name = "minecraft:air" };

                var bde = new BlockDisplayEntity { X = ex, Y = ey, Z = ez, State = bstate };
                ReadDisplayTransform(nbt, ref bde.Yaw, ref bde.Pitch, ref bde.Tx, ref bde.Ty, ref bde.Tz,
                    ref bde.Sx, ref bde.Sy, ref bde.Sz, ref bde.LeftRot, ref bde.RightRot, ref bde.Matrix16);
                if (!string.IsNullOrEmpty(bde.State.Name) && bde.State.Name != "minecraft:air")
                    vol.BlockDisplays.Add(bde);
            }
            else if (eid == "minecraft:item_display" && nbt.ContainsKey("item"))
            {
                string itemId = null;
                if (nbt["item"] is Dictionary<string, object> itemDict)
                    itemId = itemDict.ContainsKey("id") ? itemDict["id"].ToString() : null;
                else if (nbt["item"] is string itemStr)
                    itemId = itemStr;
                if (!string.IsNullOrEmpty(itemId) && itemId != "minecraft:air")
                {
                    var ide = new ItemDisplayEntity
                    {
                        X = ex, Y = ey, Z = ez,
                        ItemId = itemId,
                        DisplayMode = nbt.ContainsKey("item_display") ? nbt["item_display"].ToString() : "none",
                        Billboard = nbt.ContainsKey("billboard") ? nbt["billboard"].ToString() : "fixed"
                    };
                    ReadDisplayTransform(nbt, ref ide.Yaw, ref ide.Pitch, ref ide.Tx, ref ide.Ty, ref ide.Tz,
                        ref ide.Sx, ref ide.Sy, ref ide.Sz, ref ide.LeftRot, ref ide.RightRot, ref ide.Matrix16);
                    vol.ItemDisplays.Add(ide);
                }
            }
            else if (eid == "minecraft:text_display" && nbt.ContainsKey("text"))
            {
                var tde = new TextDisplayEntity
                {
                    X = ex, Y = ey, Z = ez,
                    Alignment = nbt.ContainsKey("alignment") ? nbt["alignment"].ToString() : "center",
                    Billboard = nbt.ContainsKey("billboard") ? nbt["billboard"].ToString() : "fixed",
                    LineWidth = nbt.ContainsKey("line_width") ? Math.Max(20, Convert.ToInt32(nbt["line_width"])) : 200,
                    Shadow = nbt.ContainsKey("shadow") && Convert.ToInt32(nbt["shadow"]) != 0
                };
                bool defBg = nbt.ContainsKey("default_background") && Convert.ToInt32(nbt["default_background"]) != 0;
                if (!defBg && nbt.ContainsKey("background"))
                    tde.BackgroundArgb = Convert.ToInt32(nbt["background"]);
                if (nbt.ContainsKey("text_opacity"))
                {
                    int op = Convert.ToInt32(nbt["text_opacity"]);
                    if (op < 0) op += 256;
                    tde.TextOpacity = (byte)Math.Max(16, Math.Min(255, op == 0 ? 255 : op));
                }
                ParseTextComponent(nbt["text"], tde);
                ReadDisplayTransform(nbt, ref tde.Yaw, ref tde.Pitch, ref tde.Tx, ref tde.Ty, ref tde.Tz,
                    ref tde.Sx, ref tde.Sy, ref tde.Sz, ref tde.LeftRot, ref tde.RightRot, ref tde.Matrix16);
                if (!string.IsNullOrWhiteSpace(tde.Text))
                    vol.TextDisplays.Add(tde);
            }
            else if (eid == "minecraft:armor_stand")
            {
                var astd = new ArmorStandEntity
                {
                    X = ex, Y = ey, Z = ez,
                    Small = nbt.ContainsKey("Small") && Convert.ToInt32(nbt["Small"]) != 0,
                    ShowArms = nbt.ContainsKey("ShowArms") && Convert.ToInt32(nbt["ShowArms"]) != 0,
                    NoBasePlate = nbt.ContainsKey("NoBasePlate") && Convert.ToInt32(nbt["NoBasePlate"]) != 0,
                    Invisible = nbt.ContainsKey("Invisible") && Convert.ToInt32(nbt["Invisible"]) != 0
                };
                if (nbt.ContainsKey("Rotation") && nbt["Rotation"] is List<object> rList && rList.Count >= 1)
                    astd.Yaw = (float)Convert.ToDouble(rList[0]);
                if (nbt.ContainsKey("Pose") && nbt["Pose"] is Dictionary<string, object> pose)
                {
                    ReadPoseVec(pose, "Head", ref astd.HeadPose);
                    ReadPoseVec(pose, "Body", ref astd.BodyPose);
                    ReadPoseVec(pose, "LeftArm", ref astd.LeftArmPose);
                    ReadPoseVec(pose, "RightArm", ref astd.RightArmPose);
                    ReadPoseVec(pose, "LeftLeg", ref astd.LeftLegPose);
                    ReadPoseVec(pose, "RightLeg", ref astd.RightLegPose);
                }
                if (nbt.ContainsKey("equipment") && nbt["equipment"] is Dictionary<string, object> eq)
                {
                    if (eq.TryGetValue("head", out var eh)) astd.Head = ParseArmorItem(eh);
                    if (eq.TryGetValue("chest", out var ec)) astd.Chest = ParseArmorItem(ec);
                    if (eq.TryGetValue("legs", out var el)) astd.Legs = ParseArmorItem(el);
                    if (eq.TryGetValue("feet", out var ef)) astd.Feet = ParseArmorItem(ef);
                }
                else if (nbt.ContainsKey("ArmorItems") && nbt["ArmorItems"] is List<object> ai && ai.Count >= 4)
                {
                    astd.Feet = ParseArmorItem(ai[0]);
                    astd.Legs = ParseArmorItem(ai[1]);
                    astd.Chest = ParseArmorItem(ai[2]);
                    astd.Head = ParseArmorItem(ai[3]);
                }
                vol.ArmorStands.Add(astd);
            }
            else if (eid == "minecraft:painting")
            {
                string variant = nbt.ContainsKey("variant") ? nbt["variant"].ToString()
                    : (nbt.ContainsKey("Motive") ? nbt["Motive"].ToString() : "kebab");
                if (variant.StartsWith("minecraft:")) variant = variant.Substring(10);
                int facing = 0;
                if (nbt.ContainsKey("facing")) facing = Convert.ToInt32(nbt["facing"]);
                else if (nbt.ContainsKey("Facing")) facing = Convert.ToInt32(nbt["Facing"]);
                vol.Paintings.Add(new PaintingEntity { X = ex, Y = ey, Z = ez, Variant = variant, Facing = facing });
            }

            // Recursively parse Passengers (e.g., BDStudio multi-part block_display / item_display models!)
            if (nbt.ContainsKey("Passengers") && nbt["Passengers"] is List<object> paxList)
            {
                double pwx = 0, pwy = 0, pwz = 0;
                bool hasParentPos = nbt.ContainsKey("Pos") && nbt["Pos"] is List<object> pp && pp.Count >= 3;
                if (hasParentPos)
                {
                    var ppList = (List<object>)nbt["Pos"];
                    pwx = Convert.ToDouble(ppList[0]);
                    pwy = Convert.ToDouble(ppList[1]);
                    pwz = Convert.ToDouble(ppList[2]);
                }
                foreach (var po in paxList)
                {
                    if (!(po is Dictionary<string, object> pnbt)) continue;
                    float cx = ex, cy = ey, cz = ez;
                    if (hasParentPos && pnbt.ContainsKey("Pos") && pnbt["Pos"] is List<object> cp && cp.Count >= 3)
                    {
                        cx = ex + (float)(Convert.ToDouble(cp[0]) - pwx);
                        cy = ey + (float)(Convert.ToDouble(cp[1]) - pwy);
                        cz = ez + (float)(Convert.ToDouble(cp[2]) - pwz);
                    }
                    ParseEntityCompound(pnbt, cx, cy, cz, vol, depth + 1);
                }
            }
        }

        private static void ReadDisplayTransform(Dictionary<string, object> nbt,
            ref float yaw, ref float pitch, ref float tx, ref float ty, ref float tz,
            ref float sx, ref float sy, ref float sz, ref float[] leftRot, ref float[] rightRot, ref float[] matrix16)
        {
            if (nbt.ContainsKey("Rotation") && nbt["Rotation"] is List<object> rotList && rotList.Count >= 2)
            {
                yaw = (float)Convert.ToDouble(rotList[0]);
                pitch = (float)Convert.ToDouble(rotList[1]);
            }
            if (!nbt.ContainsKey("transformation")) return;
            var tfObj = nbt["transformation"];
            if (tfObj is Dictionary<string, object> tfDict)
            {
                if (tfDict.ContainsKey("translation") && tfDict["translation"] is List<object> tl && tl.Count >= 3)
                {
                    tx = (float)Convert.ToDouble(tl[0]);
                    ty = (float)Convert.ToDouble(tl[1]);
                    tz = (float)Convert.ToDouble(tl[2]);
                }
                if (tfDict.ContainsKey("scale") && tfDict["scale"] is List<object> sl && sl.Count >= 3)
                {
                    sx = (float)Convert.ToDouble(sl[0]);
                    sy = (float)Convert.ToDouble(sl[1]);
                    sz = (float)Convert.ToDouble(sl[2]);
                }
                if (tfDict.ContainsKey("left_rotation") && tfDict["left_rotation"] is List<object> lr && lr.Count >= 4)
                    leftRot = new[] { (float)Convert.ToDouble(lr[0]), (float)Convert.ToDouble(lr[1]), (float)Convert.ToDouble(lr[2]), (float)Convert.ToDouble(lr[3]) };
                if (tfDict.ContainsKey("right_rotation") && tfDict["right_rotation"] is List<object> rr && rr.Count >= 4)
                    rightRot = new[] { (float)Convert.ToDouble(rr[0]), (float)Convert.ToDouble(rr[1]), (float)Convert.ToDouble(rr[2]), (float)Convert.ToDouble(rr[3]) };
            }
            else if (tfObj is List<object> matList && matList.Count >= 16)
            {
                matrix16 = new float[16];
                for (int mi = 0; mi < 16; mi++) matrix16[mi] = (float)Convert.ToDouble(matList[mi]);
            }
        }

        private static void ParseTextComponent(object obj, TextDisplayEntity td)
        {
            if (obj == null) return;
            if (obj is string raw)
            {
                raw = raw.Trim();
                if (raw.StartsWith("{"))
                {
                    var mcCol = Regex.Match(raw, "\"color\"\\s*:\\s*\"([^\"]+)\"");
                    if (mcCol.Success) td.ColorName = mcCol.Groups[1].Value;
                    if (Regex.IsMatch(raw, "\"bold\"\\s*:\\s*(true|1)")) td.Bold = true;
                    if (Regex.IsMatch(raw, "\"italic\"\\s*:\\s*(true|1)")) td.Italic = true;
                    var sb = new StringBuilder();
                    foreach (Match m in Regex.Matches(raw, "\"text\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\""))
                        sb.Append(Regex.Unescape(m.Groups[1].Value));
                    td.Text = sb.Length > 0 ? sb.ToString() : CleanSignLine(raw);
                }
                else
                {
                    td.Text = CleanSignLine(raw);
                }
                return;
            }
            if (obj is Dictionary<string, object> dict)
            {
                var sb = new StringBuilder();
                ExtractTextCompDict(dict, sb, td);
                td.Text = sb.ToString();
                return;
            }
            if (obj is List<object> list)
            {
                var sb = new StringBuilder();
                foreach (var it in list)
                {
                    if (it is string s) sb.Append(s);
                    else if (it is Dictionary<string, object> d) ExtractTextCompDict(d, sb, td);
                }
                td.Text = sb.ToString();
            }
        }

        private static void ExtractTextCompDict(Dictionary<string, object> d, StringBuilder sb, TextDisplayEntity td)
        {
            if (d.ContainsKey("color") && td.ColorName == "white") td.ColorName = d["color"].ToString();
            if (d.ContainsKey("bold") && Convert.ToInt32(d["bold"]) != 0) td.Bold = true;
            if (d.ContainsKey("italic") && Convert.ToInt32(d["italic"]) != 0) td.Italic = true;
            if (d.ContainsKey("text") && d["text"] != null) sb.Append(d["text"].ToString());
            if (d.ContainsKey("extra") && d["extra"] is List<object> exList)
            {
                foreach (var it in exList)
                {
                    if (it is string s) sb.Append(s);
                    else if (it is Dictionary<string, object> cd) ExtractTextCompDict(cd, sb, td);
                }
            }
        }
    }
}
