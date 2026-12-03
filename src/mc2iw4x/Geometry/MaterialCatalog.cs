using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Mc2Iw4x.Models;
using Mc2Iw4x.Textures;

namespace Mc2Iw4x.Geometry
{
    public sealed class MaterialCatalog
    {
        public const int CMAT_ROCK = 0, CMAT_WOOD = 1, CMAT_METAL = 2, CMAT_DIRT = 3, CMAT_SNOW = 4,
                         CMAT_ICE = 5, CMAT_GLASS = 6, CMAT_WATER = 7, CMAT_FOLIAGE = 8, CMAT_CLOTH = 9,
                         CMAT_GRAVEL = 10, CMAT_PLASTER = 11, CMAT_LADDER = 12, CMAT_SKY = 13, CMAT_COUNT = 14;

        public static readonly string[] ClipMatNames = {
            "mc_rock","mc_wood","mc_metal","mc_dirt","mc_snow","mc_ice","mc_glass","mc_water",
            "mc_foliage","mc_cloth","mc_gravel","mc_plaster","mc_ladder","mc_sky"
        };

        public static readonly int[] ClipSurfaceFlags = {
            17 << 20, 21 << 20, 13 << 20, 6 << 20, 18 << 20, 12 << 20, 9 << 20, 20 << 20,
            8 << 20, 4 << 20, 11 << 20, 16 << 20, (13 << 20) | 0x8, 0x4
        };

        private readonly MinecraftTextureLoader _texLoader;
        private readonly MapBuildConfig _cfg;
        private readonly string _prefix;
        private readonly Action<string> _warn;
        private readonly byte _grassR, _grassG, _grassB;
        private readonly byte _foliageR, _foliageG, _foliageB;
        private readonly byte _waterR, _waterG, _waterB;

        private readonly Dictionary<string, int> _matByKey = new Dictionary<string, int>();
        private int _signCounter = 0;
        private int _bannerCounter = 0;
        private int _textDisplayCounter = 0;

        public List<MatDef> Materials { get; } = new List<MatDef>();
        public Dictionary<string, byte[]> IwiFiles { get; } = new Dictionary<string, byte[]>();
        public MinecraftTextureLoader TexLoader => _texLoader;

        public string SpecMatteName => _prefix + "_spec_matte";
        public string SpecGlossName => _prefix + "_spec_gloss";
        public string SkyMatName => "wc/" + _prefix + "_00_sky";

        public MaterialCatalog(MinecraftTextureLoader texLoader, MapBuildConfig cfg, Action<string> warn = null)
        {
            _texLoader = texLoader;
            _cfg = cfg;
            _warn = warn;
            // Short unique texture prefix from map name (e.g. "mp_vokzal" -> "vok", "mp_castle" -> "cas")
            string shortTag = cfg.MapName.StartsWith("mp_") ? cfg.MapName.Substring(3) : cfg.MapName;
            if (shortTag.Length > 6) shortTag = shortTag.Substring(0, 6);
            if (shortTag.Length == 0) shortTag = "mc";
            _prefix = shortTag;
            cfg.GetBiomeTints(out _grassR, out _grassG, out _grassB,
                              out _foliageR, out _foliageG, out _foliageB,
                              out _waterR, out _waterG, out _waterB);
        }

        public static int BlockColMat(string n)
        {
            if (n == "minecraft:ladder") return CMAT_LADDER;
            if (n == "minecraft:barrier") return CMAT_SKY;
            if (n == "minecraft:water") return CMAT_WATER;
            if (n.Contains("snow")) return CMAT_SNOW;
            if (n.Contains("ice")) return CMAT_ICE;
            if (n.Contains("glass") || n == "minecraft:beacon" || n == "minecraft:amethyst_block" || n == "minecraft:budding_amethyst") return CMAT_GLASS;
            if (n.Contains("leaves") || n.Contains("moss") || n.Contains("hay") || n.Contains("kelp") || n.Contains("grass") || n.Contains("fern") || n.Contains("bush")) return CMAT_FOLIAGE;
            if (n == "minecraft:dirt" || n == "minecraft:coarse_dirt" || n == "minecraft:rooted_dirt" || n == "minecraft:dirt_path" || n == "minecraft:sand") return CMAT_DIRT;
            if (n == "minecraft:gravel") return CMAT_GRAVEL;
            if (n.Contains("wool") || n.Contains("carpet") || n.Contains("bed") || n.Contains("banner")) return CMAT_CLOTH;
            if (n.Contains("iron") || n.Contains("copper") || n.Contains("rail") || n.Contains("chain") || n.Contains("lantern") || n.Contains("anvil") || n.Contains("hopper") || n.Contains("bell") || n.Contains("cauldron") || n.Contains("blast_furnace") || n.Contains("lightning") || n.Contains("gold")) return CMAT_METAL;
            if (n.Contains("oak") || n.Contains("spruce") || n.Contains("birch") || n.Contains("jungle") || n.Contains("acacia") || n.Contains("mangrove") || n.Contains("cherry") || n.Contains("bamboo") || n.Contains("wood") || n.Contains("log") || n.Contains("plank") || n.Contains("barrel") || n.Contains("chest") || n.Contains("bookshelf") || n.Contains("crafting") || n.Contains("lectern") || n.Contains("composter") || n.Contains("fence") || n.Contains("door") || n.Contains("sign") || n.Contains("campfire") || n.Contains("scaffolding") || n.Contains("torch")) return CMAT_WOOD;
            if (n.Contains("concrete") || n.Contains("terracotta") || n.Contains("calcite") || n.Contains("quartz") || n.Contains("plaster")) return CMAT_PLASTER;
            return CMAT_ROCK;
        }

        public static int ColMatToSurfType(int cm)
        {
            switch (cm)
            {
                case CMAT_WOOD: return 21;
                case CMAT_METAL: return 13;
                case CMAT_DIRT: return 6;
                case CMAT_SNOW: return 18;
                case CMAT_ICE: return 12;
                case CMAT_GLASS: return 9;
                case CMAT_WATER: return 20;
                case CMAT_FOLIAGE: return 8;
                case CMAT_CLOTH: return 4;
                case CMAT_GRAVEL: return 11;
                case CMAT_PLASTER: return 16;
                case CMAT_LADDER: return 13;
                default: return 17;
            }
        }

        public static bool IsAirLike(string n) => string.IsNullOrEmpty(n) || n == "minecraft:air" || n == "minecraft:cave_air" || n == "minecraft:void_air" || n == "minecraft:light" || n == "minecraft:structure_void";
        public static bool IsStairs(string n) => n.EndsWith("_stairs");
        public static bool IsSlab(string n) => n.EndsWith("_slab");
        public static bool IsWall(string n) => n.EndsWith("_wall");
        public static bool IsFence(string n) => n.EndsWith("_fence") || n.EndsWith("_fence_gate");
        public static bool IsDoor(string n) => n.EndsWith("_door");
        public static bool IsTrapdoor(string n) => n.EndsWith("_trapdoor");
        public static bool IsCarpet(string n) => n.EndsWith("_carpet");
        public static bool IsRail(string n) => n.EndsWith("_rail") || n == "minecraft:rail";
        public static bool IsPaneOrBars(string n) => n.EndsWith("_pane") || n == "minecraft:iron_bars";
        public static bool IsBed(string n) => n.EndsWith("_bed");
        public static bool IsSignOrBanner(string n) => n.Contains("_sign") || n.Contains("_banner");

        public static bool IsCrossPlant(string n) =>
            n == "minecraft:short_grass" || n == "minecraft:grass" || n == "minecraft:tall_grass" ||
            n == "minecraft:fern" || n == "minecraft:large_fern" ||
            n == "minecraft:poppy" || n == "minecraft:dandelion" || n.EndsWith("_tulip") ||
            n == "minecraft:oxeye_daisy" || n == "minecraft:sweet_berry_bush" || n == "minecraft:cobweb" ||
            n == "minecraft:hanging_roots" || n == "minecraft:spore_blossom" || n == "minecraft:pointed_dripstone" ||
            n == "minecraft:amethyst_cluster" || n.EndsWith("_amethyst_bud") ||
            n == "minecraft:fire" || n == "minecraft:soul_fire" ||
            n == "minecraft:flower_pot" || n.StartsWith("minecraft:potted_") ||
            n == "minecraft:dead_bush" || n == "minecraft:cornflower" || n == "minecraft:blue_orchid" ||
            n == "minecraft:allium" || n == "minecraft:azure_bluet" || n == "minecraft:lily_of_the_valley" ||
            n == "minecraft:wither_rose" || n == "minecraft:torchflower" || n == "minecraft:sunflower" ||
            n == "minecraft:lilac" || n == "minecraft:rose_bush" || n == "minecraft:peony" || n == "minecraft:pitcher_plant" ||
            n == "minecraft:sugar_cane" || n == "minecraft:seagrass" || n == "minecraft:tall_seagrass" ||
            n == "minecraft:kelp" || n == "minecraft:kelp_plant" || n == "minecraft:cave_vines" || n == "minecraft:cave_vines_plant" ||
            n == "minecraft:wheat" || n == "minecraft:carrots" || n == "minecraft:potatoes" || n == "minecraft:beetroots" || n == "minecraft:nether_wart" ||
            n == "minecraft:pale_hanging_moss" || n == "minecraft:big_dripleaf" || n == "minecraft:small_dripleaf" ||
            n.EndsWith("_fungus") || n.EndsWith("_mushroom") || n.EndsWith("_sapling") || n == "minecraft:mangrove_propagule" ||
            n == "minecraft:crimson_roots" || n == "minecraft:warped_roots" || n == "minecraft:nether_sprouts" ||
            n == "minecraft:weeping_vines" || n == "minecraft:weeping_vines_plant" ||
            n == "minecraft:twisting_vines" || n == "minecraft:twisting_vines_plant" ||
            (n.EndsWith("_coral") && !n.EndsWith("_coral_block")) || n.EndsWith("_coral_fan") || n.EndsWith("_coral_wall_fan");

        public static bool IsTorchOrSmall(string n) =>
            (n.Contains("torch") && n != "minecraft:torchflower") || n == "minecraft:candle" || n.EndsWith("_candle") || n == "minecraft:lever" ||
            n.EndsWith("_button") || n == "minecraft:tripwire_hook" || n.Contains("_skull") || (n.Contains("_head") && n != "minecraft:piston_head") ||
            n.EndsWith("_pressure_plate") || n == "minecraft:sea_pickle" || n == "minecraft:heavy_core";

        public static bool IsMicroBlock(string n) =>
            n == "minecraft:chain" || n.EndsWith("_chain") || n == "minecraft:lantern" || n == "minecraft:soul_lantern" || n.EndsWith("copper_lantern") ||
            n == "minecraft:end_rod" || n.EndsWith("lightning_rod") || n == "minecraft:ladder" ||
            n == "minecraft:vine" || n == "minecraft:glow_lichen" || n == "minecraft:sculk_vein" || n == "minecraft:lily_pad" ||
            n == "minecraft:redstone_wire" || n == "minecraft:repeater" || n == "minecraft:comparator" ||
            n == "minecraft:daylight_detector" || n == "minecraft:campfire" || n == "minecraft:soul_campfire" ||
            n == "minecraft:anvil" || n == "minecraft:chipped_anvil" || n == "minecraft:damaged_anvil" ||
            n == "minecraft:hopper" || n == "minecraft:lectern" || n == "minecraft:stonecutter" ||
            n == "minecraft:bell" || n == "minecraft:grindstone" || n == "minecraft:decorated_pot" ||
            n == "minecraft:piston_head" || n == "minecraft:chest" || n == "minecraft:trapped_chest" ||
            n == "minecraft:ender_chest" || n == "minecraft:scaffolding" ||
            n == "minecraft:enchanting_table" || n == "minecraft:brewing_stand" || n == "minecraft:end_portal_frame" ||
            n == "minecraft:cake" || n == "minecraft:farmland" || n == "minecraft:cactus" || n == "minecraft:bamboo" ||
            n == "minecraft:azalea" || n == "minecraft:flowering_azalea" ||
            n == "minecraft:pink_petals" || n == "minecraft:leaf_litter" || n == "minecraft:wildflowers" ||
            n == "minecraft:tripwire" || n == "minecraft:composter" ||
            n == "minecraft:cauldron" || n == "minecraft:water_cauldron" || n == "minecraft:lava_cauldron" || n == "minecraft:powder_snow_cauldron" ||
            n == "minecraft:sculk_sensor" || n == "minecraft:calibrated_sculk_sensor" || n == "minecraft:sculk_shrieker";

        public static bool IsAxisPillar(string n) =>
            n.EndsWith("_log") || n.EndsWith("_stem") ||
            n == "minecraft:basalt" || n == "minecraft:polished_basalt" ||
            n == "minecraft:quartz_pillar" || n == "minecraft:purpur_pillar" ||
            n == "minecraft:bone_block" || n == "minecraft:hay_block" ||
            n == "minecraft:bamboo_block" || n == "minecraft:stripped_bamboo_block" ||
            n == "minecraft:deepslate" || n == "minecraft:muddy_mangrove_roots" ||
            n == "minecraft:ochre_froglight" || n == "minecraft:verdant_froglight" || n == "minecraft:pearlescent_froglight";

        public static bool IsGlassOrIce(string n) => n.Contains("glass") || n == "minecraft:ice" || n == "minecraft:slime_block" || n == "minecraft:honey_block" || n == "minecraft:beacon" || n.Contains("copper_grate");

        public static bool IsFullOpaqueCube(BlockState bs)
        {
            string n = bs.Name;
            if (IsAirLike(n) || n == "minecraft:barrier" || n == "minecraft:water" || n == "minecraft:lava") return false;
            if (n == "minecraft:snow" && bs.Layers < 8) return false;
            if (n == "minecraft:dirt_path") return false;
            if ((n == "minecraft:piston" || n == "minecraft:sticky_piston") && bs.Extended) return false;
            if (n == "minecraft:barrel" && bs.Facing != "up" && bs.Facing != "down") return false;
            if (IsStairs(n) || IsWall(n) || IsFence(n) || IsDoor(n) || IsTrapdoor(n) || IsCarpet(n) || IsRail(n) || IsPaneOrBars(n) || IsBed(n) || IsSignOrBanner(n) || IsCrossPlant(n) || IsTorchOrSmall(n) || IsMicroBlock(n)) return false;
            if (IsSlab(n) && bs.Type != "double") return false;
            if (IsGlassOrIce(n)) return false;
            return true;
        }

        public int RegisterSkyMat()
        {
            if (_matByKey.TryGetValue("sky", out int existing)) return existing;
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = "sky", MatName = SkyMatName, ImageName = _cfg.SkyImage,
                IsTransparent = false, IsDoubleSided = false, IsGlossy = false, IsSky = true, SurfType = 0,
                AvgR = 175, AvgG = 198, AvgB = 225
            });
            _matByKey["sky"] = id;
            return id;
        }

        public int RegisterMinecraftMat(string key, string pngName, bool isTransparent, bool isDoubleSided, bool isGlossy, int surfType,
            byte tintR, byte tintG, byte tintB, bool applyTint, byte alphaOverride, string overlayPng, bool opaqueLeavesBack)
        {
            if (_matByKey.TryGetValue(key, out int existing)) return existing;

            byte[] src = _texLoader.LoadPngRGBA(pngName, out int w, out int h, _warn);
            if (applyTint) MinecraftTextureLoader.MultiplyTint(src, tintR, tintG, tintB);
            if (!string.IsNullOrEmpty(overlayPng))
            {
                byte[] ov = _texLoader.LoadPngRGBA(overlayPng, out int ow, out int oh, _warn);
                if (ow != w || oh != h) ov = MinecraftTextureLoader.NearestUpscale(ov, ow, oh, w, h);
                MinecraftTextureLoader.MultiplyTint(ov, tintR, tintG, tintB);
                for (int i = 0; i < src.Length; i += 4)
                {
                    int a = ov[i + 3];
                    if (a > 0)
                    {
                        src[i] = (byte)((ov[i] * a + src[i] * (255 - a)) / 255);
                        src[i + 1] = (byte)((ov[i + 1] * a + src[i + 1] * (255 - a)) / 255);
                        src[i + 2] = (byte)((ov[i + 2] * a + src[i + 2] * (255 - a)) / 255);
                        src[i + 3] = 255;
                    }
                }
            }
            if (opaqueLeavesBack) MinecraftTextureLoader.CompositeOverSolid(src, 22, 34, 24);

            long sr = 0, sg = 0, sb = 0, cnt = 0;
            for (int i = 0; i < src.Length; i += 4)
                if (src[i + 3] > 32) { sr += src[i]; sg += src[i + 1]; sb += src[i + 2]; cnt++; }
            if (cnt == 0) cnt = 1;
            byte avgR = (byte)(sr / cnt), avgG = (byte)(sg / cnt), avgB = (byte)(sb / cnt);

            if (alphaOverride > 0)
            {
                for (int i = 0; i < src.Length; i += 4)
                    if (src[i + 3] > 0) src[i + 3] = alphaOverride;
            }
            else if (isTransparent && alphaOverride == 0 && (pngName.EndsWith("_stained_glass") || pngName == "tinted_glass"))
            {
                // Mild alpha boost so dark stained glass stays richly tinted against bright skyboxes
                for (int i = 0; i < src.Length; i += 4)
                {
                    byte a = src[i + 3];
                    if (a > 0 && a < 255)
                    {
                        double a0 = a / 255.0;
                        src[i + 3] = (byte)Math.Max(1, Math.Min(254, (int)Math.Round(255.0 * (1.0 - Math.Pow(1.0 - a0, 1.5)))));
                    }
                }
            }
            else if (!isTransparent)
            {
                for (int i = 0; i < src.Length; i += 4)
                {
                    if (src[i + 3] == 0) { src[i] = avgR; src[i + 1] = avgG; src[i + 2] = avgB; }
                    src[i + 3] = 255;
                }
            }

            byte[] thumb16 = MinecraftTextureLoader.NearestUpscale(src, w, h, 16, 16);
            byte[] up = MinecraftTextureLoader.NearestUpscale(src, w, h, 128, 128);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);

            int id = Materials.Count;
            bool isCutout = isTransparent && alphaOverride == 0
                && pngName != "glass" && !pngName.EndsWith("_stained_glass") && !pngName.Contains("glass_pane_top")
                && pngName != "ice" && pngName != "water_still" && pngName != "tripwire";
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = isTransparent, IsCutout = isCutout, IsDoubleSided = isDoubleSided, IsGlossy = isGlossy,
                IsSky = false, SurfType = surfType, AvgR = avgR, AvgG = avgG, AvgB = avgB,
                Thumb16 = thumb16
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterRotatedMat(string key, string pngName, int surfType, bool isGlossy)
        {
            if (_matByKey.TryGetValue(key, out int existing)) return existing;
            byte[] src = _texLoader.LoadPngRGBA(pngName, out int w, out int h, _warn);
            for (int i = 0; i < src.Length; i += 4) src[i + 3] = 255;
            byte[] rot = MinecraftTextureLoader.Rotate90CW(src, w, h);
            long sr = 0, sg = 0, sb = 0, cnt = Math.Max(1, w * h);
            for (int i = 0; i < rot.Length; i += 4) { sr += rot[i]; sg += rot[i + 1]; sb += rot[i + 2]; }
            byte[] up = MinecraftTextureLoader.NearestUpscale(rot, w, h, 128, 128);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = isGlossy,
                IsSky = false, SurfType = surfType,
                AvgR = (byte)(sr / cnt), AvgG = (byte)(sg / cnt), AvgB = (byte)(sb / cnt)
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterSubRectMat(string key, string sheetKey, int rx, int ry, int rw, int rh, int surfType)
        {
            if (_matByKey.TryGetValue(key, out int existing)) return existing;
            byte[] sub = _texLoader.ExtractSubRect(sheetKey, rx, ry, rw, rh);
            long sr = 0, sg = 0, sb = 0, cnt = Math.Max(1, rw * rh);
            for (int i = 0; i < sub.Length; i += 4) { sr += sub[i]; sg += sub[i + 1]; sb += sub[i + 2]; }
            byte[] up = MinecraftTextureLoader.NearestUpscale(sub, rw, rh, 128, 128);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = surfType,
                AvgR = (byte)(sr / cnt), AvgG = (byte)(sg / cnt), AvgB = (byte)(sb / cnt)
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterSubRectRotated90Mat(string key, string sheetKey, int rx, int ry, int rw, int rh, int surfType)
        {
            if (_matByKey.TryGetValue(key, out int existing)) return existing;
            byte[] sub = _texLoader.ExtractSubRect(sheetKey, rx, ry, rw, rh);
            // Rotate rw x rh -> rh x rw (90 deg CW) so horizontal strip becomes vertical strip along V
            byte[] rot = new byte[rw * rh * 4];
            for (int y = 0; y < rh; y++)
                for (int x = 0; x < rw; x++)
                {
                    int nx = rh - 1 - y, ny = x;
                    int si = (y * rw + x) * 4, di = (ny * rh + nx) * 4;
                    rot[di] = sub[si]; rot[di + 1] = sub[si + 1]; rot[di + 2] = sub[si + 2]; rot[di + 3] = 255;
                }
            long sr = 0, sg = 0, sb = 0, cnt = Math.Max(1, rw * rh);
            for (int i = 0; i < rot.Length; i += 4) { sr += rot[i]; sg += rot[i + 1]; sb += rot[i + 2]; }
            byte[] up = MinecraftTextureLoader.NearestUpscale(rot, rh, rw, 128, 128);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = surfType,
                AvgR = (byte)(sr / cnt), AvgG = (byte)(sg / cnt), AvgB = (byte)(sb / cnt)
            });
            _matByKey[key] = id;
            return id;
        }

        public bool TryGetPaintingVariant(string variant, out PaintingVariantInfo info) =>
            _texLoader.PaintingVariants.TryGetValue(variant, out info);

        public int RegisterPaintingMat(string assetId)
        {
            string pngKey = "painting_" + assetId;
            string key = "paint_" + Regex.Replace(assetId.ToLowerInvariant(), @"[^a-z0-9_]", "_");
            if (_matByKey.TryGetValue(key, out int existing)) return existing;
            byte[] src = _texLoader.LoadPngRGBADynamic(pngKey, out int w, out int h);
            long sr = 0, sg = 0, sb = 0, cnt = Math.Max(1, w * h);
            for (int i = 0; i < src.Length; i += 4) { sr += src[i]; sg += src[i + 1]; sb += src[i + 2]; }
            int dstW = (w >= 48) ? 256 : 128;
            int dstH = (h >= 48) ? 256 : 128;
            byte[] up = MinecraftTextureLoader.NearestUpscale(src, w, h, dstW, dstH);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(dstW, dstH, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = 21,
                AvgR = (byte)(sr / cnt), AvgG = (byte)(sg / cnt), AvgB = (byte)(sb / cnt)
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterArmorStandMat()
        {
            const string key = "armorstand_wood";
            if (_matByKey.TryGetValue(key, out int existing)) return existing;
            byte[] src = _texLoader.ContainsKey("armorstand_sheet")
                ? _texLoader.LoadPngRGBAFull("armorstand_sheet", out int w, out int h)
                : _texLoader.LoadPngRGBA("oak_planks", out w, out h, _warn);
            if (w <= 0 || h <= 0) { w = 64; h = 64; src = new byte[64 * 64 * 4]; }
            // Fill transparent background with oak wood average & make 100% opaque so armor stand uses crisp opaque world shader!
            long sr = 0, sg = 0, sb = 0, cnt = 0;
            for (int i = 0; i < src.Length; i += 4)
                if (src[i + 3] > 32) { sr += src[i]; sg += src[i + 1]; sb += src[i + 2]; cnt++; }
            if (cnt == 0) cnt = 1;
            byte avgR = (byte)(sr / cnt), avgG = (byte)(sg / cnt), avgB = (byte)(sb / cnt);
            for (int i = 0; i < src.Length; i += 4)
            {
                if (src[i + 3] < 128) { src[i] = avgR; src[i + 1] = avgG; src[i + 2] = avgB; }
                src[i + 3] = 255;
            }
            int dw = 512, dh = 512; // 8x per MC pixel (matches standard 16->128 block crispness!)
            byte[] up = MinecraftTextureLoader.NearestUpscale(src, w, h, dw, dh);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(dw, dh, up, false, noPicmip: true);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = 21,
                AvgR = avgR, AvgG = avgG, AvgB = avgB
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterArmorLayerMat(string armorMat, bool isLeggings, int? dyedRgb)
        {
            string m = (armorMat ?? "iron").ToLowerInvariant();
            int effectiveRgb = dyedRgb ?? (m == "leather" ? 0xA06540 : -1);
            string key = $"arm_{m}_{(isLeggings ? "l2" : "l1")}{(effectiveRgb >= 0 ? "_" + effectiveRgb.ToString("x6") : "")}";
            if (_matByKey.TryGetValue(key, out int existing)) return existing;

            string primaryKey = (isLeggings ? "armor_l_" : "armor_h_") + m;
            string legacyKey = "armor_old_" + (m == "turtle_scute" ? "turtle" : m) + (isLeggings ? "_layer_2" : "_layer_1");
            string texKey = _texLoader.ContainsKey(primaryKey) ? primaryKey
                : (_texLoader.ContainsKey(legacyKey) ? legacyKey : null);
            if (texKey == null) return -1;

            byte[] src = _texLoader.LoadPngRGBAFull(texKey, out int w, out int h);
            if (w <= 0 || h <= 0) return -1;

            if (effectiveRgb >= 0)
            {
                byte tr = (byte)((effectiveRgb >> 16) & 0xFF);
                byte tg = (byte)((effectiveRgb >> 8) & 0xFF);
                byte tb = (byte)(effectiveRgb & 0xFF);
                MinecraftTextureLoader.MultiplyTint(src, tr, tg, tb);

                // Overlay untinted leather_overlay (buckles/straps) on top!
                string ovPrimary = (isLeggings ? "armor_l_" : "armor_h_") + m + "_overlay";
                string ovLegacy = "armor_old_" + m + (isLeggings ? "_layer_2_overlay" : "_layer_1_overlay");
                string ovKey = _texLoader.ContainsKey(ovPrimary) ? ovPrimary
                    : (_texLoader.ContainsKey(ovLegacy) ? ovLegacy : null);
                if (ovKey != null)
                {
                    byte[] ov = _texLoader.LoadPngRGBAFull(ovKey, out int ow, out int oh);
                    if (ow == w && oh == h)
                    {
                        for (int i = 0; i < src.Length; i += 4)
                        {
                            int oa = ov[i + 3];
                            if (oa > 0)
                            {
                                src[i] = (byte)((ov[i] * oa + src[i] * (255 - oa)) / 255);
                                src[i + 1] = (byte)((ov[i + 1] * oa + src[i + 1] * (255 - oa)) / 255);
                                src[i + 2] = (byte)((ov[i + 2] * oa + src[i + 2] * (255 - oa)) / 255);
                                src[i + 3] = (byte)Math.Max(src[i + 3], oa);
                            }
                        }
                    }
                }
            }

            long sr = 0, sg = 0, sb = 0, cnt = 0;
            for (int i = 0; i < src.Length; i += 4)
                if (src[i + 3] > 32) { sr += src[i]; sg += src[i + 1]; sb += src[i + 2]; cnt++; }
            if (cnt == 0) cnt = 1;

            int dw = 512, dh = 256; // 8x per MC pixel (matches standard 16->128 block crispness!)
            byte[] up = MinecraftTextureLoader.NearestUpscale(src, w, h, dw, dh);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(dw, dh, up, false, noPicmip: true);

            bool glossy = m == "diamond" || m == "gold" || m == "iron" || m == "netherite" || m == "chainmail" || m == "copper";
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = true, IsCutout = true, IsDoubleSided = true, IsGlossy = glossy,
                IsSky = false, SurfType = glossy ? 15 : 4,
                AvgR = (byte)(sr / cnt), AvgG = (byte)(sg / cnt), AvgB = (byte)(sb / cnt)
            });
            _matByKey[key] = id;
            return id;
        }

        public bool HasTexture(string key) => _texLoader.ContainsKey(key);

        public int RegisterChestPartMat(string key, string sheetName, bool isTop, int surfType, bool isFront = false)
        {
            if (_matByKey.TryGetValue(key, out int existing)) return existing;
            byte[] dst = _texLoader.ExtractChestPart14x14(sheetName, isTop, isFront);
            long sr = 0, sg = 0, sb = 0;
            for (int i = 0; i < dst.Length; i += 4) { sr += dst[i]; sg += dst[i + 1]; sb += dst[i + 2]; }
            byte[] up = MinecraftTextureLoader.NearestUpscale(dst, 14, 14, 128, 128);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = surfType,
                AvgR = (byte)(sr / (14 * 14)), AvgG = (byte)(sg / (14 * 14)), AvgB = (byte)(sb / (14 * 14))
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterSignTextMat(string woodType, bool isHanging, string colorName, bool glowing, string[] lines)
        {
            string sig = (isHanging ? "HS|" : "WS|") + woodType + "|" + (colorName ?? "black") + "|" + (glowing ? "1" : "0") + "|" + string.Join("\n", lines ?? new string[0]);
            if (_matByKey.TryGetValue(sig, out int existing)) return existing;

            byte[] rgba = SignRenderer.RenderSignRGBA(_texLoader, woodType, isHanging, colorName, glowing, lines, out int W, out int H);
            string imgName = _prefix + "_sign_" + (_signCounter++);
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(W, H, rgba, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = sig, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = 21, AvgR = 110, AvgG = 82, AvgB = 56
            });
            _matByKey[sig] = id;
            return id;
        }

        public int RegisterBannerMat(string baseColorName, BannerData bd)
        {
            string patSig = "";
            if (bd != null && bd.Patterns != null)
                foreach (var p in bd.Patterns) patSig += "|" + p.Pattern + ":" + p.Color;
            string sig = "BN|" + (baseColorName ?? "white") + patSig;
            if (_matByKey.TryGetValue(sig, out int existing)) return existing;

            byte[] rgba = BannerRenderer.RenderBannerRGBA(_texLoader, baseColorName, bd, out int W, out int H, out byte ar, out byte ag, out byte ab);
            string imgName = _prefix + "_ban_" + (_bannerCounter++);
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(W, H, rgba, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = sig, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = 4, AvgR = ar, AvgG = ag, AvgB = ab
            });
            _matByKey[sig] = id;
            return id;
        }

        public int RegisterItemDisplayMat(string itemTexKey)
        {
            string key = "idisp_" + itemTexKey;
            if (_matByKey.TryGetValue(key, out int existing)) return existing;

            byte[] src = _texLoader.LoadPngRGBAFull(itemTexKey, out int sw, out int sh);
            // If animated vertical strip (height > width), use first frame (sw x sw)
            if (sh > sw && sw > 0)
            {
                byte[] f0 = new byte[sw * sw * 4];
                Buffer.BlockCopy(src, 0, f0, 0, f0.Length);
                src = f0; sh = sw;
            }
            byte[] up = MinecraftTextureLoader.NearestUpscale(src, Math.Max(1, sw), Math.Max(1, sh), 128, 128);
            long sr = 0, sg = 0, sb = 0, cnt = 0;
            for (int i = 0; i < up.Length; i += 4)
            {
                if (up[i + 3] < 64) continue;
                sr += up[i]; sg += up[i + 1]; sb += up[i + 2]; cnt++;
            }
            if (cnt == 0) cnt = 1;
            string safe = Regex.Replace(itemTexKey, "[^a-z0-9_]", "_");
            string imgName = _prefix + "_it_" + safe;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = true, IsCutout = true, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = 21,
                AvgR = (byte)(sr / cnt), AvgG = (byte)(sg / cnt), AvgB = (byte)(sb / cnt)
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterTextDisplayMat(TextDisplayEntity td, out float widthBlocks, out float heightBlocks)
        {
            byte[] rgba = TextDisplayRenderer.RenderRGBA(_texLoader, td, out int texW, out int texH, out widthBlocks, out heightBlocks, out bool hasSemiTransBg);
            string key = $"tdisp_{_textDisplayCounter}";
            string imgName = _prefix + "_td_" + (_textDisplayCounter++);
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(texW, texH, rgba, false, noPicmip: true);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = true, IsCutout = !hasSemiTransBg, IsDoubleSided = true, IsGlossy = false,
                IsSky = false, SurfType = 4, AvgR = 230, AvgG = 230, AvgB = 230
            });
            _matByKey[key] = id;
            return id;
        }

        public int RegisterRedstoneMat(bool cN, bool cS, bool cE, bool cW, int power)
        {
            // Quantize power into 4 visual tiers so material count stays small (<= 64) while showing lit/unlit glow!
            int pTier = (power <= 0) ? 0 : (power <= 5 ? 1 : (power <= 10 ? 2 : 3));
            int mask = (cN ? 1 : 0) | (cS ? 2 : 0) | (cE ? 4 : 0) | (cW ? 8 : 0);
            string key = $"rs_m{mask}_p{pTier}";
            if (_matByKey.TryGetValue(key, out int existing)) return existing;

            byte[] dot = _texLoader.LoadPngRGBA("redstone_dust_dot", out int dw, out int dh, _warn);
            byte[] lineNS = _texLoader.LoadPngRGBA("redstone_dust_line0", out int lw, out int lh, _warn);
            byte[] lineEW = MinecraftTextureLoader.Rotate90CW(lineNS, lw, lh);
            int sz = Math.Max(16, Math.Min(dw, lw));
            byte[] canvas = new byte[sz * sz * 4];

            Action<byte[], int, int, int, int> blitOver = (src, xMin, yMin, xMax, yMax) =>
            {
                for (int y = yMin; y < yMax; y++)
                    for (int x = xMin; x < xMax; x++)
                    {
                        int i = (y * sz + x) * 4;
                        int a = src[i + 3];
                        if (a > canvas[i + 3])
                        {
                            canvas[i + 0] = src[i + 0];
                            canvas[i + 1] = src[i + 1];
                            canvas[i + 2] = src[i + 2];
                            canvas[i + 3] = (byte)a;
                        }
                    }
            };

            int half = sz / 2;
            bool straightNS = cN && cS && !cE && !cW;
            bool straightEW = cE && cW && !cN && !cS;
            if (!straightNS && !straightEW) blitOver(dot, 0, 0, sz, sz);
            if (cN) blitOver(lineNS, 0, 0, sz, half + 2);
            if (cS) blitOver(lineNS, 0, half - 2, sz, sz);
            if (cW) blitOver(lineEW, 0, 0, half + 2, sz);
            if (cE) blitOver(lineEW, half - 2, 0, sz, sz);

            // Authentic Minecraft redstone power tint (dark crimson unpowered -> bright glowing scarlet powered)
            byte tR = (pTier == 0) ? (byte)96 : (pTier == 1 ? (byte)165 : (pTier == 2 ? (byte)215 : (byte)255));
            byte tG = (pTier == 0) ? (byte)6  : (pTier == 1 ? (byte)14  : (pTier == 2 ? (byte)24  : (byte)42));
            byte tB = (pTier == 0) ? (byte)6  : (byte)8;
            MinecraftTextureLoader.MultiplyTint(canvas, tR, tG, tB);

            byte[] up = MinecraftTextureLoader.NearestUpscale(canvas, sz, sz, 128, 128);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = true, IsCutout = true, IsDoubleSided = true, IsGlossy = false,
                IsSky = false, SurfType = 17, AvgR = tR, AvgG = tG, AvgB = tB
            });
            _matByKey[key] = id;
            return id;
        }

        public string ResolveBlockTexture(BlockState bs, int face, bool isSnowyGrass,
            out bool isTrans, out bool isDouble, out bool isGlossy,
            out bool applyTint, out byte tR, out byte tG, out byte tB,
            out byte alphaOverride, out string overlayPng, out bool opaqueLeavesBack)
        {
            isTrans = false; isDouble = false; isGlossy = false;
            applyTint = false; tR = 255; tG = 255; tB = 255; alphaOverride = 0; overlayPng = null; opaqueLeavesBack = false;

            string n = bs.Name.StartsWith("minecraft:") ? bs.Name.Substring(10) : bs.Name;
            if (n.StartsWith("waxed_")) n = n.Substring(6);
            if (n.StartsWith("infested_")) n = n.Substring(9);

            // Potted plants (any minecraft:potted_*!)
            if (n.StartsWith("potted_"))
            {
                if (face == 5)
                {
                    isTrans = true; isDouble = true;
                    string plant = n.Substring(7);
                    if (plant == "fern") { applyTint = true; tR = _foliageR; tG = _foliageG; tB = _foliageB; return "fern"; }
                    if (plant == "mangrove_propagule") return "mangrove_propagule";
                    if (plant == "azalea_bush") return "potted_azalea_bush_plant";
                    if (plant == "flowering_azalea_bush") return "potted_flowering_azalea_bush_plant";
                    if (plant == "cactus") { isTrans = false; isDouble = false; return "cactus_side"; }
                    if (plant == "bamboo") { isTrans = false; isDouble = false; return "bamboo_stalk"; }
                    if (_texLoader.ContainsKey(plant)) return plant;
                    if (_texLoader.ContainsKey("potted_" + plant)) return "potted_" + plant;
                    return "poppy";
                }
                return "flower_pot";
            }

            if (n == "lava") { isGlossy = true; return "lava_still"; }
            if (n == "crimson_nylium") return (face == 0) ? "crimson_nylium" : (face == 1 ? "netherrack" : "crimson_nylium_side");
            if (n == "warped_nylium") return (face == 0) ? "warped_nylium" : (face == 1 ? "netherrack" : "warped_nylium_side");
            if (n == "blackstone") return (face <= 1) ? "blackstone_top" : "blackstone";
            string axPillar = string.IsNullOrEmpty(bs.Axis) ? "y" : bs.Axis;
            bool isPillarEnd = (axPillar == "y" && face <= 1) || (axPillar == "x" && (face == 2 || face == 3)) || (axPillar == "z" && (face == 4 || face == 5));
            if (n == "basalt" || n == "polished_basalt") return isPillarEnd ? (n + "_top") : (n + "_side");
            if (n == "deepslate") return isPillarEnd ? "deepslate_top" : "deepslate";
            if (n == "command_block" || n == "repeating_command_block" || n == "chain_command_block")
            {
                string fc = string.IsNullOrEmpty(bs.Facing) ? "north" : bs.Facing;
                bool isF = (fc == "up" && face == 0) || (fc == "down" && face == 1) || (fc == "east" && face == 2) || (fc == "west" && face == 3) || (fc == "north" && face == 4) || (fc == "south" && face == 5);
                bool isB = (fc == "up" && face == 1) || (fc == "down" && face == 0) || (fc == "east" && face == 3) || (fc == "west" && face == 2) || (fc == "north" && face == 5) || (fc == "south" && face == 4);
                if (isF) return n + "_front";
                if (isB) return n + "_back";
                return bs.Conditional ? (n + "_conditional") : (n + "_side");
            }
            if (n == "mangrove_propagule") { isTrans = true; isDouble = true; return (bs.Hanging && _texLoader.ContainsKey("mangrove_propagule_hanging")) ? "mangrove_propagule_hanging" : "mangrove_propagule"; }
            if (n == "tripwire") { isTrans = true; isDouble = true; return "tripwire"; }
            if (n == "tripwire_hook") { isTrans = true; isDouble = true; return "tripwire_hook"; }
            if (n == "reinforced_deepslate") return (face == 0) ? "reinforced_deepslate_top" : (face == 1 ? "reinforced_deepslate_bottom" : "reinforced_deepslate_side");
            if (n == "ancient_debris") return (face <= 1) ? "ancient_debris_top" : "ancient_debris_side";
            if (n == "lodestone") return (face <= 1) ? "lodestone_top" : "lodestone_side";
            if (n == "respawn_anchor") return (face == 0) ? "respawn_anchor_top" : (face == 1 ? "respawn_anchor_bottom" : "respawn_anchor_side0");
            if (n == "sculk_catalyst") return (face == 0) ? "sculk_catalyst_top" : (face == 1 ? "sculk_catalyst_bottom" : "sculk_catalyst_side");
            if (n == "sculk_shrieker") return (face == 0) ? "sculk_shrieker_top" : (face == 1 ? "sculk_shrieker_bottom" : "sculk_shrieker_side");
            if (n == "sculk_sensor" || n == "calibrated_sculk_sensor") return (face == 0) ? "sculk_sensor_top" : (face == 1 ? "sculk_sensor_bottom" : "sculk_sensor_side");
            if (n == "enchanting_table") return (face == 0) ? "enchanting_table_top" : (face == 1 ? "enchanting_table_bottom" : "enchanting_table_side");
            if (n == "end_portal_frame") return (face == 0) ? "end_portal_frame_top" : (face == 1 ? "end_stone" : "end_portal_frame_side");
            if (n == "brewing_stand") { if (face == 5) { isTrans = true; isDouble = true; return "brewing_stand"; } return "brewing_stand_base"; }
            if (n == "melon") return (face <= 1) ? "melon_top" : "melon_side";
            if (n == "cactus") return (face == 0) ? "cactus_top" : (face == 1 ? "cactus_bottom" : "cactus_side");
            if (n == "cake") return (face == 0) ? "cake_top" : (face == 1 ? "cake_bottom" : "cake_side");
            if (n == "farmland") return (face == 0) ? "farmland_moist" : "dirt";
            Func<int, bool> isFrontFace = f =>
                (bs.Facing == "east" && f == 2) || (bs.Facing == "west" && f == 3) ||
                (bs.Facing == "north" && f == 4) || (bs.Facing == "south" && f == 5) ||
                (string.IsNullOrEmpty(bs.Facing) && f == 2);
            if (n == "beehive") return (face <= 1) ? "beehive_end" : (isFrontFace(face) ? "beehive_front" : "beehive_side");
            if (n == "bee_nest") return (face == 0) ? "bee_nest_top" : (face == 1 ? "bee_nest_bottom" : (isFrontFace(face) ? "bee_nest_front" : "bee_nest_side"));
            if (n == "pink_petals") { isTrans = true; isDouble = true; return (face == 5 && _texLoader.ContainsKey("pink_petals_stem")) ? "pink_petals_stem" : "pink_petals"; }
            if (n == "wildflowers") { isTrans = true; isDouble = true; return (face == 5 && _texLoader.ContainsKey("wildflowers_stem")) ? "wildflowers_stem" : "wildflowers"; }
            if (n == "leaf_litter") { isTrans = true; isDouble = true; applyTint = true; tR = 166; tG = 114; tB = 64; return "leaf_litter"; }
            if (n == "crafter") return (face == 0) ? "crafter_top" : (face == 1 ? "crafter_bottom" : (face == 2 ? "crafter_south" : "crafter_east"));
            if (n == "ochre_froglight" || n == "verdant_froglight" || n == "pearlescent_froglight") return isPillarEnd ? (n + "_top") : (n + "_side");
            if (n == "quartz_block") return (face == 0) ? "quartz_block_top" : (face == 1 ? "quartz_block_bottom" : "quartz_block_side");
            if (n == "smooth_quartz" || n == "smooth_quartz_stairs" || n == "smooth_quartz_slab") return "quartz_block_bottom";
            if (n == "quartz_stairs" || n == "quartz_slab") return (face == 0) ? "quartz_block_top" : (face == 1 ? "quartz_block_bottom" : "quartz_block_side");
            if (n == "chiseled_quartz_block") return (face <= 1) ? "chiseled_quartz_block_top" : "chiseled_quartz_block";
            if (n == "blackstone_stairs" || n == "blackstone_slab") return (face <= 1) ? "blackstone_top" : "blackstone";
            if (n == "trial_spawner") return (face == 0) ? (_texLoader.ContainsKey("trial_spawner_top_inactive") ? "trial_spawner_top_inactive" : "spawner") : (face == 1 ? (_texLoader.ContainsKey("trial_spawner_bottom") ? "trial_spawner_bottom" : "spawner") : (_texLoader.ContainsKey("trial_spawner_side_inactive") ? "trial_spawner_side_inactive" : "spawner"));
            if (n == "vault") return (face == 0) ? (_texLoader.ContainsKey("vault_top") ? "vault_top" : "spawner") : (face == 1 ? (_texLoader.ContainsKey("vault_bottom") ? "vault_bottom" : "spawner") : (isFrontFace(face) && _texLoader.ContainsKey("vault_front_off") ? "vault_front_off" : (_texLoader.ContainsKey("vault_side_off") ? "vault_side_off" : "spawner")));
            if (n == "copper_chest" || n == "copper_golem_statue") return "copper_block";
            if (n == "exposed_copper_chest" || n == "exposed_copper_golem_statue") return "exposed_copper";
            if (n == "weathered_copper_chest" || n == "weathered_copper_golem_statue") return "weathered_copper";
            if (n == "oxidized_copper_chest" || n == "oxidized_copper_golem_statue") return "oxidized_copper";
            if (n.EndsWith("candle_cake")) return (face == 0) ? "cake_top" : (face == 1 ? "cake_bottom" : "cake_side");
            if (n == "end_portal" || n == "end_gateway") return "obsidian";
            if (n == "sniffer_egg" && _texLoader.ContainsKey("sniffer_egg_not_cracked_north")) return "sniffer_egg_not_cracked_north";
            if (n == "dried_ghast" && _texLoader.ContainsKey("dried_ghast_hydration_0_north")) return "dried_ghast_hydration_0_north";
            if (n == "muddy_mangrove_roots") return isPillarEnd ? "muddy_mangrove_roots_top" : "muddy_mangrove_roots_side";
            if (n == "mangrove_roots") { isTrans = true; isDouble = true; return (face <= 1) ? "mangrove_roots_top" : "mangrove_roots_side"; }
            if (n == "creaking_heart") return (face <= 1) ? "creaking_heart_top" : "creaking_heart";
            if (n == "chiseled_tuff" || n == "chiseled_tuff_bricks") return (face <= 1) ? (n + "_top") : n;
            if (n == "bamboo_block" || n == "stripped_bamboo_block") return isPillarEnd ? (n + "_top") : n;
            if (n == "bamboo") return "bamboo_stalk";
            if (n.Contains("copper_grate")) { isTrans = true; isDouble = true; isGlossy = true; return _texLoader.ContainsKey(n) ? n : "copper_grate"; }
            if (n.Contains("copper_bulb")) { isGlossy = true; string cn = bs.Lit ? (n + "_lit") : n; return _texLoader.ContainsKey(cn) ? cn : n; }
            if (n == "crimson_stem" || n == "warped_stem" || n == "stripped_crimson_stem" || n == "stripped_warped_stem")
            {
                string ax = string.IsNullOrEmpty(bs.Axis) ? "y" : bs.Axis;
                bool isEnd = (ax == "y" && face <= 1) || (ax == "x" && (face == 2 || face == 3)) || (ax == "z" && (face == 4 || face == 5));
                return isEnd ? (n + "_top") : n;
            }
            if (n == "crimson_hyphae" || n == "warped_hyphae" || n == "stripped_crimson_hyphae" || n == "stripped_warped_hyphae")
                return n.Replace("_hyphae", "_stem");
            if (n == "sculk_vein") { isTrans = true; isDouble = true; return "sculk_vein"; }
            if (n == "moss_carpet") return "moss_block";
            if (n == "pale_moss_carpet") return _texLoader.ContainsKey("pale_moss_block") ? "pale_moss_block" : "moss_block";
            if (n.EndsWith("_coral_wall_fan"))
            {
                isTrans = true; isDouble = true;
                string fanTex = n.Replace("_coral_wall_fan", "_coral_fan");
                return _texLoader.ContainsKey(fanTex) ? fanTex : "dead_bubble_coral_fan";
            }
            if ((n.EndsWith("_coral") && !n.EndsWith("_coral_block")) || n.EndsWith("_coral_fan") ||
                n.EndsWith("_fungus") || n.EndsWith("_mushroom") || n.EndsWith("_sapling") || n.EndsWith("_amethyst_bud") ||
                n == "crimson_roots" || n == "warped_roots" || n == "nether_sprouts" ||
                n == "weeping_vines" || n == "weeping_vines_plant" || n == "twisting_vines" || n == "twisting_vines_plant" ||
                n == "wither_rose" || n == "soul_fire" || n == "torchflower" || n == "pale_hanging_moss" ||
                n == "sugar_cane" || n == "seagrass" || n == "tall_seagrass" || n == "kelp" || n == "kelp_plant" ||
                n == "cave_vines" || n == "cave_vines_plant" || n == "tall_grass" || n == "sunflower" ||
                n == "lilac" || n == "rose_bush" || n == "peony" || n == "wheat" || n == "carrots" || n == "potatoes" || n == "beetroots" || n == "nether_wart")
            {
                isTrans = true; isDouble = true;
                if (n == "soul_fire") return "soul_fire_0";
                if (n == "tall_grass" || n == "lilac" || n == "rose_bush" || n == "peony" || n == "tall_seagrass")
                {
                    string h = (bs.Half == "upper") ? "_top" : "_bottom";
                    if (n == "tall_grass") { applyTint = true; tR = _grassR; tG = _grassG; tB = _grassB; }
                    if (_texLoader.ContainsKey(n + h)) return n + h;
                }
                if (n == "sunflower") return (bs.Half == "upper") ? "sunflower_front" : "sunflower_bottom";
                if (n == "wheat") return "wheat_stage7";
                if (n == "carrots") return "carrots_stage3";
                if (n == "potatoes") return "potatoes_stage3";
                if (n == "beetroots") return "beetroots_stage3";
                if (n == "nether_wart") return "nether_wart_stage2";
                if (n == "sugar_cane") { applyTint = true; tR = _grassR; tG = _grassG; tB = _grassB; return "sugar_cane"; }
                return _texLoader.ContainsKey(n) ? n : "crimson_fungus";
            }
            if (n == "azalea" || n == "flowering_azalea")
            {
                if (face == 0) return n + "_top";
                isTrans = true; isDouble = true;
                return (face == 5 && _texLoader.ContainsKey("azalea_plant")) ? "azalea_plant" : (n + "_side");
            }
            if (n == "sea_pickle") return "sea_pickle";
            if (n.EndsWith("_shulker_box") || n == "shulker_box") return _texLoader.ContainsKey(n) ? n : "shulker_box";
            if (n == "candle" || n.EndsWith("_candle"))
            {
                string baseTex = _texLoader.ContainsKey(n) ? n : "candle";
                return (bs.Lit && _texLoader.ContainsKey(baseTex + "_lit")) ? (baseTex + "_lit") : baseTex;
            }
            if (n.EndsWith("_pressure_plate"))
            {
                string mat = n.Substring(0, n.Length - 15);
                if (_texLoader.ContainsKey(mat)) return mat;
                if (_texLoader.ContainsKey(mat + "_planks")) return mat + "_planks";
                if (_texLoader.ContainsKey(mat + "_block")) return mat + "_block";
                return "stone";
            }

            if (n == "grass_block")
            {
                if (face == 0) { applyTint = true; tR = _grassR; tG = _grassG; tB = _grassB; return "grass_block_top"; }
                if (face == 1) return "dirt";
                if (isSnowyGrass) return "grass_block_snow";
                overlayPng = "grass_block_side_overlay"; tR = _grassR; tG = _grassG; tB = _grassB;
                return "grass_block_side";
            }
            if (n == "spruce_leaves") { applyTint = true; tR = 97; tG = 153; tB = 97; opaqueLeavesBack = true; return "spruce_leaves"; }
            if (n == "mangrove_leaves") { applyTint = true; tR = 122; tG = 178; tB = 64; opaqueLeavesBack = true; return "mangrove_leaves"; }
            if (n == "oak_leaves" || n == "acacia_leaves" || n == "dark_oak_leaves" || n == "jungle_leaves") { applyTint = true; tR = _foliageR; tG = _foliageG; tB = _foliageB; opaqueLeavesBack = true; return n; }
            if (n == "birch_leaves") { applyTint = true; tR = 128; tG = 167; tB = 85; opaqueLeavesBack = true; return "birch_leaves"; }
            if (n == "short_grass" || n == "grass") { isTrans = true; isDouble = true; applyTint = true; tR = _grassR; tG = _grassG; tB = _grassB; return _texLoader.ContainsKey("short_grass") ? "short_grass" : "grass"; }
            if (n == "fern") { isTrans = true; isDouble = true; applyTint = true; tR = _grassR; tG = _grassG; tB = _grassB; return "fern"; }
            if (n == "large_fern") { isTrans = true; isDouble = true; applyTint = true; tR = _grassR; tG = _grassG; tB = _grassB; return (bs.Half == "upper") ? "large_fern_top" : "large_fern_bottom"; }
            if (n == "vine") { isTrans = true; isDouble = true; applyTint = true; tR = _foliageR; tG = _foliageG; tB = _foliageB; return "vine"; }
            if (n == "lily_pad") { isTrans = true; isDouble = true; applyTint = true; tR = 54; tG = 148; tB = 72; return "lily_pad"; }
            if (n == "water")
            {
                // Compensate for gammaWrite sRGB lift & disable white cubemap washout so water renders rich translucent Minecraft blue!
                isTrans = true; isDouble = true; isGlossy = false; applyTint = true;
                tR = (byte)Math.Max(10, (int)(_waterR * 0.36f));
                tG = (byte)Math.Max(24, (int)(_waterG * 0.56f));
                tB = (byte)Math.Min(255, (int)(_waterB * 0.94f));
                alphaOverride = 160;
                return "water_still";
            }

            if (n == "glass") { isTrans = true; isDouble = false; isGlossy = true; return "glass"; }
            if (n == "glass_pane") { isTrans = true; isDouble = false; isGlossy = true; return (face == 5 && _texLoader.ContainsKey("glass_pane_top")) ? "glass_pane_top" : "glass"; }
            if (n == "tinted_glass") { isTrans = true; isDouble = false; isGlossy = false; return _texLoader.ContainsKey("tinted_glass") ? "tinted_glass" : "glass"; }
            if (n == "white_stained_glass") { isTrans = true; isDouble = false; isGlossy = false; return "white_stained_glass"; }
            if (n == "white_stained_glass_pane") { isTrans = true; isDouble = false; isGlossy = false; return (face == 5 && _texLoader.ContainsKey("white_stained_glass_pane_top")) ? "white_stained_glass_pane_top" : "white_stained_glass"; }
            if (n.EndsWith("_stained_glass") || n.EndsWith("_stained_glass_pane"))
            {
                isTrans = true; isDouble = false; isGlossy = false;
                if (face == 5 && n.EndsWith("_pane") && _texLoader.ContainsKey(n + "_top")) return n + "_top";
                string gtex = n.EndsWith("_pane") ? n.Substring(0, n.Length - 5) : n;
                return _texLoader.ContainsKey(gtex) ? gtex : "white_stained_glass";
            }
            if (n == "ice") { isTrans = true; isGlossy = true; alphaOverride = 185; return "ice"; }
            if (n == "packed_ice" || n == "blue_ice") { isGlossy = true; return n; }
            if (n == "slime_block") { isTrans = true; alphaOverride = 190; return "slime_block"; }
            if (n == "honey_block") { isTrans = true; alphaOverride = 205; return face == 0 ? "honey_block_top" : (face == 1 ? "honey_block_bottom" : "honey_block_side"); }
            if (n == "beacon") { isTrans = true; isGlossy = true; alphaOverride = 225; return "beacon"; }

            if (n == "iron_bars" || n == "cobweb" || n == "glow_lichen" || n == "hanging_roots" || n == "spore_blossom" ||
                n == "ladder" || n == "poppy" || n == "dandelion" || n == "oxeye_daisy" || n.EndsWith("_tulip") ||
                n == "amethyst_cluster" || n == "dead_bush" || n == "cornflower" || n == "blue_orchid" || n == "allium" || n == "azure_bluet" || n == "lily_of_the_valley")
            {
                isTrans = true; isDouble = true;
                if (n == "iron_bars") isGlossy = true;
                return n;
            }
            if (n == "chain" || n.EndsWith("_chain"))
            {
                isTrans = true; isDouble = true; isGlossy = true;
                return _texLoader.ContainsKey(n) ? n : (_texLoader.ContainsKey("iron_chain") ? "iron_chain" : "chain");
            }
            if (n == "pointed_dripstone")
            {
                isTrans = true; isDouble = true;
                string vd = string.IsNullOrEmpty(bs.VertDir) ? "down" : bs.VertDir;
                string th = string.IsNullOrEmpty(bs.Thick) ? "tip" : bs.Thick;
                string cand = "pointed_dripstone_" + vd + "_" + th;
                return _texLoader.ContainsKey(cand) ? cand : ("pointed_dripstone_" + vd + "_tip");
            }
            if (n == "sweet_berry_bush") { isTrans = true; isDouble = true; return "sweet_berry_bush_stage3"; }
            if (n == "rail") { isTrans = true; isDouble = true; isGlossy = true; return (bs.Shape != null && bs.Shape.Contains("_") && bs.Shape != "north_south" && bs.Shape != "east_west" && !bs.Shape.StartsWith("ascending")) ? "rail_corner" : "rail"; }
            if (n == "powered_rail") { isTrans = true; isDouble = true; isGlossy = true; return "powered_rail_on"; }
            if (n == "detector_rail") { isTrans = true; isDouble = true; isGlossy = true; return "detector_rail"; }
            if (n == "activator_rail") { isTrans = true; isDouble = true; isGlossy = true; return "activator_rail"; }
            if (n == "iron_door")
            {
                isGlossy = true;
                if (bs.Half == "upper") { isTrans = true; isDouble = true; return "iron_door_top"; }
                return "iron_door_bottom";
            }
            if (n.EndsWith("_door"))
            {
                string cand = n + (bs.Half == "upper" ? "_top" : "_bottom");
                if (_texLoader.ContainsKey(cand)) return cand;
            }
            if (n == "lantern" || n == "soul_lantern" || n.EndsWith("copper_lantern")) { if (face == 5) { isTrans = true; isDouble = true; isGlossy = true; } return _texLoader.ContainsKey(n) ? n : "lantern"; }
            if (n == "redstone_wire") { isTrans = true; isDouble = true; applyTint = true; tR = 190; tG = 20; tB = 10; return "redstone_dust_line0"; }
            if (n == "repeater") return bs.Powered ? "repeater_on" : "repeater";
            if (n == "comparator") return bs.Powered ? "comparator_on" : "comparator";
            if (n == "fire") { isTrans = true; isDouble = true; return "fire_0"; }
            if (n == "campfire") { if (face == 5) { isTrans = true; isDouble = true; return "campfire_fire"; } return face == 4 ? "campfire_log_lit" : "campfire_log"; }
            if (n == "soul_campfire") { if (face == 5) { isTrans = true; isDouble = true; return "soul_campfire_fire"; } return face == 4 ? "campfire_log_lit" : "campfire_log"; }
            if (n == "potted_dead_bush") { if (face == 5) { isTrans = true; isDouble = true; return "dead_bush"; } return "flower_pot"; }
            if (n == "flower_pot") return "flower_pot";
            if (n == "scaffolding") { isTrans = true; isDouble = true; return (face <= 1) ? "scaffolding_top" : "scaffolding_side"; }

            if (n == "snow" || n == "snow_block") return "snow";
            if (n == "dirt_path") return (face == 0) ? "dirt_path_top" : (face == 1 ? "dirt" : "dirt_path_side");
            if (n.EndsWith("_log"))
            {
                string ax = string.IsNullOrEmpty(bs.Axis) ? "y" : bs.Axis;
                bool isEnd = (ax == "y" && face <= 1) || (ax == "x" && (face == 2 || face == 3)) || (ax == "z" && (face == 4 || face == 5));
                if (isEnd && _texLoader.ContainsKey(n + "_top")) return n + "_top";
                if (_texLoader.ContainsKey(n)) return n;
            }
            if (n.EndsWith("_wood"))
            {
                string logBase = n.Substring(0, n.Length - 5) + "_log";
                if (_texLoader.ContainsKey(logBase)) return logBase;
            }
            if (n == "hay_block") return isPillarEnd ? "hay_block_top" : "hay_block_side";
            if (n == "bone_block") return isPillarEnd ? "bone_block_top" : "bone_block_side";
            if (n == "quartz_pillar" || n == "purpur_pillar") return isPillarEnd ? (n + "_top") : n;
            if (n == "sandstone" || n == "sandstone_stairs" || n == "sandstone_slab")
                return (face == 0) ? "sandstone_top" : (face == 1 ? "sandstone_bottom" : "sandstone");
            if (n == "red_sandstone" || n == "red_sandstone_stairs" || n == "red_sandstone_slab")
                return (face == 0) ? "red_sandstone_top" : (face == 1 ? "red_sandstone_bottom" : "red_sandstone");
            if (n == "smooth_sandstone" || n == "smooth_sandstone_stairs" || n == "smooth_sandstone_slab")
                return "sandstone_top";
            if (n == "smooth_red_sandstone" || n == "smooth_red_sandstone_stairs" || n == "smooth_red_sandstone_slab")
                return "red_sandstone_top";
            if (n == "chiseled_sandstone" || n == "cut_sandstone" || n == "cut_sandstone_slab")
                return (face <= 1) ? "sandstone_top" : (n == "cut_sandstone_slab" ? "cut_sandstone" : n);
            if (n == "chiseled_red_sandstone" || n == "cut_red_sandstone" || n == "cut_red_sandstone_slab")
                return (face <= 1) ? "red_sandstone_top" : (n == "cut_red_sandstone_slab" ? "cut_red_sandstone" : n);
            if (n == "smooth_stone" || n == "smooth_stone_slab") return (n == "smooth_stone_slab" && face >= 2) ? "smooth_stone_slab_side" : "smooth_stone";
            if (n == "bookshelf") return (face <= 1) ? "oak_planks" : "bookshelf";
            if (n == "chiseled_bookshelf") return (face <= 1) ? "chiseled_bookshelf_top" : (face == 2 ? "chiseled_bookshelf_occupied" : "chiseled_bookshelf_side");
            if (n == "barrel")
            {
                string bTop = bs.Open ? "barrel_top_open" : "barrel_top";
                if (bs.Facing == "down") return (face == 1) ? bTop : (face == 0 ? "barrel_bottom" : "barrel_side");
                if (bs.Facing == "east") return (face == 2) ? bTop : (face == 3 ? "barrel_bottom" : "barrel_side");
                if (bs.Facing == "west") return (face == 3) ? bTop : (face == 2 ? "barrel_bottom" : "barrel_side");
                if (bs.Facing == "north") return (face == 4) ? bTop : (face == 5 ? "barrel_bottom" : "barrel_side");
                if (bs.Facing == "south") return (face == 5) ? bTop : (face == 4 ? "barrel_bottom" : "barrel_side");
                return (face == 0) ? bTop : (face == 1 ? "barrel_bottom" : "barrel_side");
            }
            if (n == "crafting_table") return (face == 0) ? "crafting_table_top" : (face == 1 ? "oak_planks" : "crafting_table_front");
            if (n == "cartography_table") return (face == 0) ? "cartography_table_top" : (face == 1 ? "dark_oak_planks" : "cartography_table_side1");
            if (n == "fletching_table") return (face == 0) ? "fletching_table_top" : (face == 1 ? "birch_planks" : "fletching_table_front");
            if (n == "smithing_table") return (face == 0) ? "smithing_table_top" : (face == 1 ? "smithing_table_bottom" : "smithing_table_front");
            if (n == "loom") return (face == 0) ? "loom_top" : (face == 1 ? "loom_bottom" : "loom_front");
            if (n == "composter") return (face == 5) ? (bs.Level >= 8 ? "composter_ready" : "composter_compost") : (face == 0 ? "composter_top" : (face == 1 ? "composter_bottom" : "composter_side"));
            if (n == "furnace") return (face <= 1) ? "furnace_top" : (isFrontFace(face) ? (bs.Lit ? "furnace_front_on" : "furnace_front") : "furnace_side");
            if (n == "blast_furnace") return (face <= 1) ? "blast_furnace_top" : (isFrontFace(face) ? (bs.Lit ? "blast_furnace_front_on" : "blast_furnace_front") : "blast_furnace_side");
            if (n == "smoker") return (face <= 1) ? "smoker_top" : (isFrontFace(face) ? (bs.Lit ? "smoker_front_on" : "smoker_front") : "smoker_side");
            if (n == "dispenser" || n == "dropper") return (face <= 1) ? "furnace_top" : (isFrontFace(face) ? (n + "_front") : "furnace_side");
            if (n == "observer") return (face <= 1) ? "observer_top" : (isFrontFace(face) ? "observer_front" : "observer_side");
            if (n == "piston" || n == "sticky_piston")
            {
                string fc = string.IsNullOrEmpty(bs.Facing) ? "up" : bs.Facing;
                bool isF = (fc == "up" && face == 0) || (fc == "down" && face == 1) || (fc == "east" && face == 2) || (fc == "west" && face == 3) || (fc == "north" && face == 4) || (fc == "south" && face == 5);
                bool isB = (fc == "up" && face == 1) || (fc == "down" && face == 0) || (fc == "east" && face == 3) || (fc == "west" && face == 2) || (fc == "north" && face == 5) || (fc == "south" && face == 4);
                if (isF) return bs.Extended ? "piston_inner" : (n == "sticky_piston" ? "piston_top_sticky" : "piston_top");
                if (isB) return "piston_bottom";
                return "piston_side";
            }
            if (n == "piston_head") return (face == 0 && bs.Type == "sticky") ? "piston_top_sticky" : "piston_top";
            if (n == "jukebox") return (face == 0) ? "jukebox_top" : "jukebox_side";
            if (n == "tnt") return (face == 0) ? "tnt_top" : (face == 1 ? "tnt_bottom" : "tnt_side");
            if (n == "target") return (face <= 1) ? "target_top" : "target_side";
            if (n == "pumpkin" || n == "carved_pumpkin" || n == "jack_o_lantern") return (face <= 1) ? "pumpkin_top" : (isFrontFace(face) && n != "pumpkin" ? (n == "jack_o_lantern" ? "jack_o_lantern" : "carved_pumpkin") : "pumpkin_side");
            if (n == "podzol") return (face == 0) ? "podzol_top" : (face == 1 ? "dirt" : "podzol_side");
            if (n == "mycelium") return (face == 0) ? "mycelium_top" : (face == 1 ? "dirt" : "mycelium_side");
            if (n == "dried_kelp_block") return (face <= 1) ? "dried_kelp_top" : "dried_kelp_side";
            if (n == "redstone_lamp") return bs.Lit ? "redstone_lamp_on" : "redstone_lamp";
            if (n == "daylight_detector") return (face == 0) ? "daylight_detector_top" : "daylight_detector_side";
            if (n == "anvil" || n == "chipped_anvil" || n == "damaged_anvil") return (face == 0) ? (n + "_top") : "anvil";
            if (n == "hopper") return (face == 0) ? "hopper_top" : "hopper_outside";
            if (n.EndsWith("cauldron"))
            {
                if (face == 4) return "cauldron_inner";
                if (face == 5)
                {
                    if (n == "lava_cauldron") { isGlossy = true; return "lava_still"; }
                    if (n == "powder_snow_cauldron") return "powder_snow";
                    isTrans = true; isDouble = true; isGlossy = false; applyTint = true;
                    tR = (byte)Math.Max(10, (int)(_waterR * 0.36f));
                    tG = (byte)Math.Max(24, (int)(_waterG * 0.56f));
                    tB = (byte)Math.Min(255, (int)(_waterB * 0.94f));
                    alphaOverride = 175;
                    return "water_still";
                }
                return (face == 0) ? "cauldron_top" : (face == 1 ? "cauldron_bottom" : "cauldron_side");
            }
            if (n == "lectern") return (face == 0) ? "lectern_top" : (face == 1 ? "oak_planks" : (face == 4 ? "lectern_front" : (face == 5 ? "lectern_base" : "lectern_sides")));
            if (n == "stonecutter") { if (face == 5) { isTrans = true; isDouble = true; return "stonecutter_saw"; } return (face == 0) ? "stonecutter_top" : (face == 1 ? "stonecutter_bottom" : "stonecutter_side"); }
            if (n == "grindstone") return (face == 0) ? "grindstone_round" : (face == 1 ? "grindstone_pivot" : "grindstone_side");
            if (n == "bell") return (face == 0) ? "bell_top" : (face == 1 ? "bell_bottom" : "bell_side");
            if (n == "decorated_pot") return "terracotta";
            if (n == "chest" || n == "trapped_chest") return "oak_planks";
            if (n == "ender_chest") return "obsidian";
            if (n == "end_rod") return "end_rod";
            if (n == "lightning_rod") return "lightning_rod";
            if (n == "lever") return (face == 0) ? "cobblestone" : "lever";
            if (n == "tripwire_hook") return "tripwire_hook";
            if (n == "candle") return (bs.Lit && _texLoader.ContainsKey("candle_lit")) ? "candle_lit" : "candle";
            if (n == "torch" || n == "wall_torch") return "torch";
            if (n == "soul_torch" || n == "soul_wall_torch") return "soul_torch";
            if (n == "redstone_torch" || n == "redstone_wall_torch") return "redstone_torch";
            if (n == "copper_torch" || n == "copper_wall_torch") return _texLoader.ContainsKey("copper_torch") ? "copper_torch" : "torch";
            if (n.EndsWith("_button"))
            {
                string mat = n.Substring(0, n.Length - 7);
                if (_texLoader.ContainsKey(mat)) return mat;
                if (_texLoader.ContainsKey(mat + "_planks")) return mat + "_planks";
                return "stone";
            }
            if (n == "piglin_head" || n == "piglin_wall_head") return "nether_wart_block";
            if (n.Contains("wither_skeleton")) return "coal_block";
            if (n.Contains("_skull") || n.Contains("_head")) return "bone_block_side";
            if (n.EndsWith("_trapdoor")) { isTrans = true; isDouble = true; return _texLoader.ContainsKey(n) ? n : "oak_trapdoor"; }
            if (n.EndsWith("_bed")) { string col = n.Substring(0, n.Length - 4); return _texLoader.ContainsKey(col + "_wool") ? (col + "_wool") : "red_wool"; }
            if (n.EndsWith("_carpet")) { string col = n.Substring(0, n.Length - 7); return _texLoader.ContainsKey(col + "_wool") ? (col + "_wool") : "white_wool"; }
            if (n.Contains("banner")) { string col = n.Split('_')[0]; return _texLoader.ContainsKey(col + "_wool") ? (col + "_wool") : "white_wool"; }
            if (n.Contains("sign"))
            {
                if (n.Contains("warped")) return "warped_planks";
                if (n.Contains("crimson")) return "crimson_planks";
                if (n.Contains("mangrove")) return "mangrove_planks";
                if (n.Contains("cherry")) return "cherry_planks";
                if (n.Contains("bamboo")) return "bamboo_planks";
                if (n.Contains("dark_oak")) return "dark_oak_planks";
                if (n.Contains("spruce")) return "spruce_planks";
                if (n.Contains("jungle")) return "jungle_planks";
                if (n.Contains("birch")) return "birch_planks";
                if (n.Contains("acacia")) return "acacia_planks";
                return "oak_planks";
            }

            if (n.EndsWith("_stairs") || n.EndsWith("_slab") || n.EndsWith("_wall") || n.EndsWith("_fence") || n.EndsWith("_fence_gate"))
            {
                string b = n;
                if (b.EndsWith("_fence_gate")) b = b.Substring(0, b.Length - 11);
                else if (b.EndsWith("_stairs")) b = b.Substring(0, b.Length - 7);
                else if (b.EndsWith("_slab")) b = b.Substring(0, b.Length - 5);
                else if (b.EndsWith("_wall")) b = b.Substring(0, b.Length - 5);
                else if (b.EndsWith("_fence")) b = b.Substring(0, b.Length - 6);

                string[] tries = {
                    b, b + "s", b + "_planks", b + "_block", b + "_block_side", b + "_block_top",
                    b.Replace("brick", "bricks"), b.Replace("tile", "tiles"),
                    b.Replace("smooth_", ""), b.Replace("smooth_", "") + "_block_top",
                    b + "_top", b + "_side"
                };
                foreach (string cand in tries)
                    if (_texLoader.ContainsKey(cand)) return cand;
            }

            if (_texLoader.ContainsKey(n)) return n;
            if (_texLoader.ContainsKey(n + "_top")) return n + "_top";
            if (_texLoader.ContainsKey(n + "_side")) return n + "_side";
            if (_texLoader.ContainsKey(n + "_front")) return n + "_front";
            if (_texLoader.ContainsKey(n + "_still")) return n + "_still";
            if (_texLoader.ContainsKey(n + "_0")) return n + "_0";
            if (_texLoader.ContainsKey(n + "s")) return n + "s";
            if (n.EndsWith("_block") && _texLoader.ContainsKey(n.Substring(0, n.Length - 6))) return n.Substring(0, n.Length - 6);
            return "stone";
        }

        public int RegisterShulkerSideMat(string key, string sheetKey, int surfType)
        {
            if (_matByKey.TryGetValue(key, out int existing)) return existing;
            byte[] sheet = _texLoader.LoadPngRGBAFull(sheetKey, out int sw, out int sh);
            byte[] side = new byte[16 * 16 * 4];
            if (sw >= 64 && sh >= 64)
            {
                // Base shell lower half: sheet (0..16, 44..52) -> side rows 8..16
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 16; x++)
                    {
                        int si = ((44 + y) * sw + x) * 4;
                        int di = ((8 + y) * 16 + x) * 4;
                        side[di] = sheet[si]; side[di + 1] = sheet[si + 1]; side[di + 2] = sheet[si + 2]; side[di + 3] = 255;
                    }
                for (int y = 0; y < 8; y++)
                    for (int x = 0; x < 16; x++)
                    {
                        int si = (48 * sw + x) * 4;
                        int di = (y * 16 + x) * 4;
                        side[di] = sheet[si]; side[di + 1] = sheet[si + 1]; side[di + 2] = sheet[si + 2]; side[di + 3] = 255;
                    }
                // Lid upper shell: sheet (0..16, 16..28) alpha-composited over side rows 0..12
                for (int y = 0; y < 12; y++)
                    for (int x = 0; x < 16; x++)
                    {
                        int si = ((16 + y) * sw + x) * 4;
                        int di = (y * 16 + x) * 4;
                        if (sheet[si + 3] >= 128)
                        {
                            side[di] = sheet[si]; side[di + 1] = sheet[si + 1]; side[di + 2] = sheet[si + 2]; side[di + 3] = 255;
                        }
                    }
            }
            else
            {
                for (int i = 0; i < side.Length; i += 4) { side[i] = 148; side[i + 1] = 104; side[i + 2] = 148; side[i + 3] = 255; }
            }
            long sr = 0, sg = 0, sb = 0;
            for (int i = 0; i < side.Length; i += 4) { sr += side[i]; sg += side[i + 1]; sb += side[i + 2]; }
            byte[] up = MinecraftTextureLoader.NearestUpscale(side, 16, 16, 128, 128);
            string imgName = _prefix + "_" + key;
            IwiFiles[imgName + ".iwi"] = IwiWriter.BuildIwiRGBA(128, 128, up, false);
            int id = Materials.Count;
            Materials.Add(new MatDef
            {
                Id = id, Key = key, MatName = "wc/" + imgName, ImageName = imgName,
                IsTransparent = false, IsCutout = false, IsDoubleSided = false, IsGlossy = false,
                IsSky = false, SurfType = surfType,
                AvgR = (byte)(sr / 256), AvgG = (byte)(sg / 256), AvgB = (byte)(sb / 256),
                Thumb16 = side
            });
            _matByKey[key] = id;
            return id;
        }

        public int GetFaceMat(BlockState bs, int face, bool isSnowyGrass)
        {
            if (bs.Name.EndsWith("shulker_box"))
            {
                string sn = bs.Name.StartsWith("minecraft:") ? bs.Name.Substring(10) : bs.Name;
                string shKey = (sn == "shulker_box") ? "shulker_shulker" : ("shulker_shulker_" + sn.Substring(0, sn.Length - 12));
                if (_texLoader.ContainsKey(shKey))
                {
                    string fc = string.IsNullOrEmpty(bs.Facing) ? "up" : bs.Facing;
                    bool isTop = (fc == "up" && face == 0) || (fc == "down" && face == 1) || (fc == "east" && face == 2) ||
                                 (fc == "west" && face == 3) || (fc == "north" && face == 4) || (fc == "south" && face == 5);
                    bool isBot = (fc == "up" && face == 1) || (fc == "down" && face == 0) || (fc == "east" && face == 3) ||
                                 (fc == "west" && face == 2) || (fc == "north" && face == 5) || (fc == "south" && face == 4);
                    if (isTop) return RegisterSubRectMat(sn + "_top", shKey, 16, 0, 16, 16, 17);
                    if (isBot) return RegisterSubRectMat(sn + "_bot", shKey, 32, 28, 16, 16, 17);
                    return RegisterShulkerSideMat(sn + "_side", shKey, 17);
                }
            }
            string png = ResolveBlockTexture(bs, face, isSnowyGrass,
                out bool isTrans, out bool isDouble, out bool isGlossy,
                out bool applyTint, out byte tR, out byte tG, out byte tB,
                out byte alphaOv, out string ovPng, out bool opLeaves);

            int cm = BlockColMat(bs.Name);
            int st = ColMatToSurfType(cm);
            string key = png;
            if (applyTint) key += string.Format("_{0:x2}{1:x2}{2:x2}", tR, tG, tB);
            if (!string.IsNullOrEmpty(ovPng)) key += "_ov";
            if (opLeaves) key += "_op";
            if (isTrans) key += (isDouble ? "_td" : "_tr");
            if (alphaOv > 0) key += "_a" + alphaOv;

            return RegisterMinecraftMat(key, png, isTrans, isDouble, isGlossy, st, tR, tG, tB, applyTint, alphaOv, ovPng, opLeaves);
        }
    }
}
