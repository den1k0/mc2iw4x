using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mc2Iw4x.Models
{
    public sealed class StructurePlacement
    {
        public string FilePath { get; set; } = "";
        public int OffsetX { get; set; }
        public int OffsetY { get; set; }
        public int OffsetZ { get; set; }
    }

    public sealed class WorldRegionSelection
    {
        public string WorldDir { get; set; } = "";
        public string WorldName { get; set; } = "";
        public string RegionDir { get; set; } = "";
        public string EntitiesDir { get; set; } = "";
        public string DimensionLabel { get; set; } = "Overworld";
        public int ChunkMinX { get; set; }
        public int ChunkMaxX { get; set; }
        public int ChunkMinZ { get; set; }
        public int ChunkMaxZ { get; set; }
        public int MinY { get; set; } = -64;
        public int MaxY { get; set; } = 320;
        public bool AutoTrimY { get; set; } = true;

        [JsonIgnore]
        public int ChunkWidth => Math.Max(0, ChunkMaxX - ChunkMinX + 1);
        [JsonIgnore]
        public int ChunkDepth => Math.Max(0, ChunkMaxZ - ChunkMinZ + 1);
        [JsonIgnore]
        public int BlockWidth => ChunkWidth * 16;
        [JsonIgnore]
        public int BlockDepth => ChunkDepth * 16;
    }

    public sealed class MapBuildConfig
    {
        public string MapName { get; set; } = "mp_minecraft_map";
        public string DisplayName { get; set; } = "Minecraft Map";
        public string Description { get; set; } = "Minecraft map ported to IW4x with mc2iw4x.";
        public string Iw4xDir { get; set; } = @"D:\Games\iw4x";
        public string MinecraftJarPath { get; set; } = "";
        public string TemplateZone { get; set; } = "mp_penton";

        /// <summary>IW4 units per Minecraft block (36.0 = 1:1 MW2 player scale: 0.5-block step = 18 = STEPSIZE, 1-block jump = 36 <= 39, 1x2 doorway = 36x72 > 30x70).</summary>
        public float BlockScale { get; set; } = 36.0f;

        public List<StructurePlacement> Placements { get; set; } = new List<StructurePlacement>();
        public WorldRegionSelection WorldSelection { get; set; }

        // Visual & atmosphere presets
        public string BiomePreset { get; set; } = "Snowy Taiga"; // Snowy Taiga, Plains, Forest, Desert, Jungle
        public string WeatherPreset { get; set; } = "Snow (Derail)"; // Snow (Derail), Rain (Underpass), Overcast Fog, Clear Day, Indoor / Dungeon, None (No FX/Fog)
        public string SkyPreset { get; set; } = "Auto (From Weather)";
        public string SkyImage { get; set; } = "sky_sp_cliffhanger_ft";

        public static readonly (string Label, string Image)[] SkyPresets = {
            ("Auto (From Weather)", null),
            ("Clear Blue Day (Bailout)", "sky_mp_bailout_ft"),
            ("Overcast / Snow (Cliffhanger)", "sky_sp_cliffhanger_ft"),
            ("Stormy Dark (Gulag)", "sky_sp_gulag_ft"),
            ("Night / Storm (Cargoship)", "sky_mp_cargoship_sh_ft"),
            ("Sunset / Golden (Boneyard)", "sky_mp_boneyard_ft"),
            ("Suburban Evening (Arcadia)", "sky_sp_arcadia_ft"),
            ("Urban Dusk (Big City)", "sky_bigcity_ft"),
            ("Cloudy Rural (Wasteland)", "sky_mp_brecourt_ft"),
            ("Gloomy Fog (Vacant)", "sky_mp_vacant_ft"),
            ("Industrial Haze (Quarry)", "sky_mp_quarry_ft"),
            ("Desert Noon (Karachi)", "sky_mp_checkpoint_ft"),
            ("Desert Canyon (Afghan Chase)", "sky_sp_af_chase_ft"),
            ("Sunny Coastal (Trailer Park)", "sky_mp_trailerpark_ft"),
            ("Cold Steel (Salvage)", "sky_mp_compact_ft")
        };
        public string AmbientSound { get; set; } = "ambient_mp_snow";
        public bool EnableSnowFx { get; set; } = true;
        public bool EnableRainFx { get; set; } = false;
        public bool EnableFog { get; set; } = true;
        public float FogStart { get; set; } = 950f;
        public float FogHalfDist { get; set; } = 5000f;
        public float FogR { get; set; } = 0.86f;
        public float FogG { get; set; } = 0.90f;
        public float FogB { get; set; } = 0.96f;
        public float FogMaxOpacity { get; set; } = 0.14f;

        // Team / arena config
        public string AlliesChar { get; set; } = "socom_141_arctic";
        public string AxisChar { get; set; } = "opforce_snow";
        public string Environment { get; set; } = "iw3";
        public bool UseTeamZones { get; set; } = true;
        public string Gametypes { get; set; } = "dm war dom sd sab ctf koth";

        public static readonly (string Label, string Allies, string Axis)[] FactionPresets = {
            ("Arctic TF141 vs Snow OpFor",          "socom_141_arctic",   "opforce_snow"),
            ("Desert TF141 vs Africa OpFor",        "socom_141_desert",   "opforce_africa"),
            ("Forest TF141 vs Woodland OpFor",      "socom_141_forest",   "opforce_woodland"),
            ("US Army Rangers vs OpFor Composite",  "us_army",            "opforce_composite"),
            ("US Army Rangers vs OpFor Airborne",   "us_army",            "opforce_airborne"),
            ("US Army Rangers vs Urban OpFor",      "us_army",            "opforce_urban"),
            ("US Army Rangers vs Militia",          "us_army",            "militia"),
            ("Navy SEALs vs Arctic Spetsnaz",       "seals_udt",          "opforce_arctic"),
            ("Navy SEALs vs Airborne OpFor",        "seals_udt",          "opforce_air"),
            ("Delta Force vs PMC Africa",           "delta_multicam",     "pmc_africa"),
            ("GIGN Paris vs OpFor Henchmen",        "gign_paris",         "opforce_henchmen"),
            ("SAS Urban vs Urban OpFor",            "sas_urban",          "opforce_urban"),
            ("CoD4 SAS Urban vs Spetsnaz Urban",    "iw3_sas_urban",      "iw3_spetsnaz_urban"),
            ("CoD4 SAS Woodland vs Spetsnaz Wood",  "iw3_sas_woodland",   "iw3_spetsnaz_woodland"),
            ("CoD4 USMC Desert vs OpFor Desert",    "iw3_usmc_desert",    "iw3_opfor_desert")
        };

        // Build options
        public bool CompileWithZoneBuilder { get; set; } = true;
        public bool CleanTempFiles { get; set; } = true;
        public bool MirrorX { get; set; } = false;
        public bool EnableRedstone { get; set; } = true;
        public bool EnableCommandBlocks { get; set; } = true;

        /// <summary>Optional tag names used for NBT Marker entities (matches pvw / custom datapack maps).</summary>
        public string DefenderMarkerTag { get; set; } = "witherspawn";
        public string AttackerMarkerTag { get; set; } = "piglinspawn";
        public string DynamicSpawnMarkerTag { get; set; } = "spawn";
        public string BombSiteMarkerTag { get; set; } = "bombplant";
        public string HardpointMarkerTag { get; set; } = "hardpoint";

        public void GetBiomeTints(out byte grassR, out byte grassG, out byte grassB,
                                  out byte foliageR, out byte foliageG, out byte foliageB,
                                  out byte waterR, out byte waterG, out byte waterB)
        {
            switch (BiomePreset)
            {
                case "Plains":
                    grassR = 145; grassG = 189; grassB = 89;
                    foliageR = 119; foliageG = 171; foliageB = 47;
                    waterR = 63; waterG = 118; waterB = 228;
                    break;
                case "Forest":
                    grassR = 121; grassG = 192; grassB = 90;
                    foliageR = 89; foliageG = 174; foliageB = 48;
                    waterR = 63; waterG = 118; waterB = 228;
                    break;
                case "Desert":
                    grassR = 191; grassG = 183; grassB = 85;
                    foliageR = 174; foliageG = 164; foliageB = 42;
                    waterR = 63; waterG = 118; waterB = 228;
                    break;
                case "Jungle":
                    grassR = 89; grassG = 201; grassB = 60;
                    foliageR = 48; foliageG = 187; foliageB = 11;
                    waterR = 63; waterG = 118; waterB = 228;
                    break;
                default: // Snowy Taiga
                    grassR = 128; grassG = 180; grassB = 151;
                    foliageR = 96; foliageG = 161; foliageB = 123;
                    waterR = 52; waterG = 118; waterB = 235;
                    break;
            }
        }

        public void ApplyWeatherPreset(string preset)
        {
            WeatherPreset = preset;
            switch (preset)
            {
                case "Snow (Derail)":
                case "Snowy Winter":
                    WeatherPreset = "Snow (Derail)";
                    SkyImage = "sky_sp_cliffhanger_ft";
                    AmbientSound = "ambient_mp_snow";
                    EnableSnowFx = true;
                    EnableRainFx = false;
                    EnableFog = true;
                    FogStart = 950f; FogHalfDist = 5000f;
                    FogR = 0.86f; FogG = 0.90f; FogB = 0.96f; FogMaxOpacity = 0.14f;
                    break;
                case "Rain (Underpass)":
                case "Rainy / Storm":
                    WeatherPreset = "Rain (Underpass)";
                    SkyImage = "sky_mp_vacant_ft";
                    AmbientSound = "ambient_mp_rain";
                    EnableSnowFx = false;
                    EnableRainFx = true;
                    EnableFog = true;
                    FogStart = 700f; FogHalfDist = 3800f;
                    FogR = 0.56f; FogG = 0.62f; FogB = 0.70f; FogMaxOpacity = 0.22f;
                    break;
                case "Clear Day":
                    SkyImage = "sky_mp_bailout_ft";
                    AmbientSound = "ambient_mp_estate";
                    EnableSnowFx = false;
                    EnableRainFx = false;
                    EnableFog = true;
                    FogStart = 1800f; FogHalfDist = 8000f;
                    FogR = 0.78f; FogG = 0.86f; FogB = 0.95f; FogMaxOpacity = 0.08f;
                    break;
                case "Overcast Fog":
                    SkyImage = "sky_sp_cliffhanger_ft";
                    AmbientSound = "ambient_boneyard_ext0";
                    EnableSnowFx = false;
                    EnableRainFx = false;
                    EnableFog = true;
                    FogStart = 650f; FogHalfDist = 3500f;
                    FogR = 0.72f; FogG = 0.76f; FogB = 0.82f; FogMaxOpacity = 0.22f;
                    break;
                case "Indoor / Dungeon":
                    SkyImage = "sky_sp_cliffhanger_ft";
                    AmbientSound = "ambient_gulag_hall_int0";
                    EnableSnowFx = false;
                    EnableRainFx = false;
                    EnableFog = true;
                    FogStart = 450f; FogHalfDist = 2600f;
                    FogR = 0.14f; FogG = 0.12f; FogB = 0.16f; FogMaxOpacity = 0.20f;
                    break;
                case "None (No FX/Fog)":
                    SkyImage = "sky_mp_bailout_ft";
                    AmbientSound = "";
                    EnableSnowFx = false;
                    EnableRainFx = false;
                    EnableFog = false;
                    break;
            }
            ApplySkyPreset(SkyPreset);
        }

        public void ApplySkyPreset(string preset)
        {
            if (string.IsNullOrWhiteSpace(preset) || preset == "Auto (From Weather)")
            {
                SkyPreset = "Auto (From Weather)";
                return;
            }
            SkyPreset = preset;
            foreach (var sp in SkyPresets)
            {
                if (sp.Image != null && (sp.Label.Equals(preset, StringComparison.OrdinalIgnoreCase) || sp.Image.Equals(preset, StringComparison.OrdinalIgnoreCase)))
                {
                    SkyPreset = sp.Label;
                    SkyImage = sp.Image;
                    return;
                }
            }
            // Allow custom raw IW4x skybox image name (e.g. sky_mp_paris_ft)
            SkyImage = preset.Trim();
        }

        public static string DetectLatestMinecraftJar()
        {
            try
            {
                string appData = System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData);
                string versionsDir = Path.Combine(appData, ".minecraft", "versions");
                if (!Directory.Exists(versionsDir)) return "";
                var allJars = Directory.GetDirectories(versionsDir)
                    .Select(d => Path.Combine(d, Path.GetFileName(d) + ".jar"))
                    .Where(File.Exists)
                    .OrderByDescending(f => new FileInfo(f).LastWriteTimeUtc)
                    .ToList();
                // Prefer vanilla release client JARs over mod-loader wrapper JARs (fabric/forge/optifine/neoforge)
                var vanilla = allJars.FirstOrDefault(f =>
                {
                    string name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                    return !name.Contains("fabric") && !name.Contains("forge") && !name.Contains("optifine") && !name.Contains("quilt");
                });
                return vanilla ?? allJars.FirstOrDefault() ?? "";
            }
            catch { return ""; }
        }

        public static string DetectDefaultIw4xDir()
        {
            string[] candidates = {
                @"D:\Games\iw4x",
                @"C:\Games\iw4x",
                @"C:\Program Files (x86)\Steam\steamapps\common\Call of Duty Modern Warfare 2",
                @"D:\Steam\steamapps\common\Call of Duty Modern Warfare 2"
            };
            foreach (string c in candidates)
                if (File.Exists(Path.Combine(c, "iw4x.exe"))) return c;
            return candidates[0];
        }

        public static string SanitizeMapName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "mp_custom";
            string s = raw.Trim().ToLowerInvariant();
            var chars = s.Select(c => (char.IsLetterOrDigit(c) || c == '_') ? c : '_').ToArray();
            s = new string(chars).Trim('_');
            if (s.Length == 0) s = "custom";
            if (!s.StartsWith("mp_")) s = "mp_" + s;
            return s;
        }

        public void SaveJson(string path)
        {
            var opts = new JsonSerializerOptions { WriteIndented = true };
            File.WriteAllText(path, JsonSerializer.Serialize(this, opts));
        }

        public static MapBuildConfig LoadJson(string path)
        {
            var cfg = JsonSerializer.Deserialize<MapBuildConfig>(File.ReadAllText(path));
            return cfg ?? new MapBuildConfig();
        }
    }
}
