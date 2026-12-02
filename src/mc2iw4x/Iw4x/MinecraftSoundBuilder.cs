using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Mc2Iw4x.Geometry;
using Mc2Iw4x.Models;
using NVorbis;

namespace Mc2Iw4x.Iw4x
{
    public sealed class CmdPlaySoundDef
    {
        public string SoundId;
        public Vec3 Pos;
        public float Volume = 1.0f;
        public float Pitch = 1.0f;
        public bool IsOneShot;
        public int TriggerHeadKey = -1;
        public string Alias;
    }

    public static class MinecraftSoundBuilder
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private const int TargetRate = 22050;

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

        public static bool TryParsePlaySoundCommand(
            string cmd, float ax, float ay, float az,
            MinecraftWorldVolume vol, WorldMesher mesher,
            out CmdPlaySoundDef def)
        {
            def = null;
            // playsound <sound> <source> <targets> [<x> <y> <z> [volume] [pitch] [minVolume]]
            var m = Regex.Match(cmd,
                @"\bplaysound\s+([^\s]+)\s+([^\s]+)\s+([^\s]+)(?:\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)\s+(~[-0-9.]*|[-0-9.]+)(?:\s+([0-9.]+))?(?:\s+([0-9.]+))?)?",
                RegexOptions.IgnoreCase);
            if (!m.Success) return false;

            string rawSnd = m.Groups[1].Value.Trim().ToLowerInvariant();
            if (rawSnd.StartsWith("minecraft:")) rawSnd = rawSnd.Substring(10);
            if (string.IsNullOrEmpty(rawSnd)) return false;

            float sx = m.Groups[4].Success ? ParseRelCoord(m.Groups[4].Value, ax) : ax;
            float sy = m.Groups[5].Success ? ParseRelCoord(m.Groups[5].Value, ay) : ay;
            float sz = m.Groups[6].Success ? ParseRelCoord(m.Groups[6].Value, az) : az;

            // Ignore out-of-bounds absolute coordinates (e.g. from another dimension/lobby)
            if (sx < -12 || sx > vol.WX + 12 || sy < -16 || sy > vol.WY + 20 || sz < -12 || sz > vol.WZ + 12)
                return false;

            float volume = 1.0f;
            float pitch = 1.0f;
            if (m.Groups[7].Success && float.TryParse(m.Groups[7].Value, NumberStyles.Float, Inv, out float v))
                volume = Math.Max(0.01f, Math.Min(100f, v));
            if (m.Groups[8].Success && float.TryParse(m.Groups[8].Value, NumberStyles.Float, Inv, out float p))
                pitch = Math.Max(0.25f, Math.Min(2.0f, p));

            def = new CmdPlaySoundDef
            {
                SoundId = rawSnd,
                Pos = new Vec3(mesher.MxToWx(sx + 0.5f), mesher.MzToWy(sz + 0.5f), mesher.MyToWz(sy + 0.5f)),
                Volume = volume,
                Pitch = pitch
            };
            return true;
        }

        private static string FindMinecraftAssetsDir(string mcJarPath)
        {
            if (!string.IsNullOrWhiteSpace(mcJarPath))
            {
                try
                {
                    var dir = new DirectoryInfo(Path.GetDirectoryName(mcJarPath));
                    for (int i = 0; i < 4 && dir != null; i++, dir = dir.Parent)
                    {
                        string cand = Path.Combine(dir.FullName, "assets");
                        if (Directory.Exists(Path.Combine(cand, "indexes")) && Directory.Exists(Path.Combine(cand, "objects")))
                            return cand;
                    }
                }
                catch { }
            }
            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".minecraft", "assets");
            if (Directory.Exists(Path.Combine(appData, "indexes")) && Directory.Exists(Path.Combine(appData, "objects")))
                return appData;
            return null;
        }

        private static Dictionary<string, string> LoadAssetIndex(string assetsDir)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string idxDir = Path.Combine(assetsDir, "indexes");
            if (!Directory.Exists(idxDir)) return map;

            var files = Directory.GetFiles(idxDir, "*.json")
                .OrderByDescending(f =>
                {
                    string name = Path.GetFileNameWithoutExtension(f);
                    return int.TryParse(name, out int num) ? num : -1;
                })
                .ThenByDescending(f => File.GetLastWriteTimeUtc(f))
                .ToList();

            foreach (string idxFile in files)
            {
                try
                {
                    using (var doc = JsonDocument.Parse(File.ReadAllText(idxFile)))
                    {
                        if (!doc.RootElement.TryGetProperty("objects", out var objs)) continue;
                        foreach (var prop in objs.EnumerateObject())
                        {
                            if (!map.ContainsKey(prop.Name) && prop.Value.TryGetProperty("hash", out var hProp))
                            {
                                string hash = hProp.GetString();
                                if (!string.IsNullOrEmpty(hash) && hash.Length >= 2)
                                {
                                    string objPath = Path.Combine(assetsDir, "objects", hash.Substring(0, 2), hash);
                                    if (File.Exists(objPath))
                                        map[prop.Name] = objPath;
                                }
                            }
                        }
                    }
                    if (map.ContainsKey("minecraft/sounds.json")) break;
                }
                catch { }
            }
            return map;
        }

        private static List<(string OggRel, float PitchMul, float VolMul)> ResolveSoundEvent(
            JsonElement soundsRoot, string eventId, int depth = 0)
        {
            var result = new List<(string, float, float)>();
            if (depth > 4) return result;
            if (!soundsRoot.TryGetProperty(eventId, out var evObj)) return result;
            if (!evObj.TryGetProperty("sounds", out var arr) || arr.ValueKind != JsonValueKind.Array) return result;

            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    string s = item.GetString();
                    if (!string.IsNullOrEmpty(s))
                    {
                        if (s.StartsWith("minecraft:")) s = s.Substring(10);
                        result.Add((s, 1.0f, 1.0f));
                    }
                }
                else if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var nProp))
                {
                    string s = nProp.GetString();
                    if (string.IsNullOrEmpty(s)) continue;
                    if (s.StartsWith("minecraft:")) s = s.Substring(10);
                    float pm = item.TryGetProperty("pitch", out var pp) && pp.TryGetSingle(out float pf) ? pf : 1.0f;
                    float vm = item.TryGetProperty("volume", out var vp) && vp.TryGetSingle(out float vf) ? vf : 1.0f;
                    string type = item.TryGetProperty("type", out var tp) ? tp.GetString() : "file";
                    if (string.Equals(type, "event", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var sub in ResolveSoundEvent(soundsRoot, s, depth + 1))
                            result.Add((sub.OggRel, sub.PitchMul * pm, sub.VolMul * vm));
                    }
                    else
                    {
                        result.Add((s, pm, vm));
                    }
                }
            }
            return result;
        }

        private static float[] DecodeOggMonoResampled(string oggPath, float totalPitch)
        {
            using (var vorbis = new VorbisReader(oggPath))
            {
                int ch = Math.Max(1, vorbis.Channels);
                int srcRate = Math.Max(8000, vorbis.SampleRate);
                var mono = new List<float>(srcRate * 2);
                float[] chunk = new float[4096 * ch];
                int read;
                while ((read = vorbis.ReadSamples(chunk, 0, chunk.Length)) > 0)
                {
                    int frames = read / ch;
                    for (int f = 0; f < frames; f++)
                    {
                        float sum = 0f;
                        for (int c = 0; c < ch; c++) sum += chunk[f * ch + c];
                        mono.Add(sum / ch);
                    }
                    // Safety cap at 12 seconds of raw input
                    if (mono.Count > srcRate * 12) break;
                }
                if (mono.Count < 8) return null;

                double step = (srcRate * Math.Max(0.25, Math.Min(2.5, totalPitch))) / TargetRate;
                int outLen = Math.Max(16, (int)Math.Floor((mono.Count - 1) / step));
                // Cap single pitched clip to 3.8s
                outLen = Math.Min(outLen, TargetRate * 38 / 10);
                float[] resampled = new float[outLen];
                for (int i = 0; i < outLen; i++)
                {
                    double pos = i * step;
                    int p0 = (int)pos;
                    int p1 = Math.Min(mono.Count - 1, p0 + 1);
                    float frac = (float)(pos - p0);
                    resampled[i] = mono[p0] * (1f - frac) + mono[p1] * frac;
                }
                // Short 4ms fade-out tail to guarantee click-free edges
                int fade = Math.Min(88, outLen / 4);
                for (int i = 0; i < fade; i++)
                    resampled[outLen - 1 - i] *= (float)i / fade;
                return resampled;
            }
        }

        private static byte[] Render20HzLoopWav(List<float[]> variants)
        {
            // Repeating command block fires at 20 Hz (every 50 ms)
            int maxClipLen = variants.Max(v => v.Length);
            int loopSec = (maxClipLen > (int)(TargetRate * 1.75)) ? 4 : 2;
            int totalSamples = TargetRate * loopSec;
            int ticks = loopSec * 20; // 40 ticks for 2s, 80 ticks for 4s
            double samplesPerTick = (double)totalSamples / ticks;

            float[] mix = new float[totalSamples];
            var rng = new Random(1337);
            for (int t = 0; t < ticks; t++)
            {
                float[] clip = variants[rng.Next(variants.Count)];
                int start = (int)Math.Round(t * samplesPerTick);
                // Slight natural tick gain jitter (0.94..1.06) avoids rigid comb-filter phasing
                float gain = 0.94f + (float)rng.NextDouble() * 0.12f;
                for (int i = 0; i < clip.Length; i++)
                {
                    int idx = (start + i) % totalSamples;
                    mix[idx] += clip[i] * gain;
                }
            }

            // Soft-limit & normalize cleanly so 20Hz overlaps never clip
            double rmsSum = 0;
            float peak = 0.0001f;
            for (int i = 0; i < totalSamples; i++)
            {
                float v = Math.Abs(mix[i]);
                if (v > peak) peak = v;
                rmsSum += mix[i] * mix[i];
            }
            float rms = (float)Math.Sqrt(rmsSum / totalSamples);
            float drive = (rms > 0.001f) ? Math.Min(2.2f / peak, 0.58f / rms) : (0.95f / peak);

            float outPeak = 0.0001f;
            for (int i = 0; i < totalSamples; i++)
            {
                mix[i] = (float)Math.Tanh(mix[i] * drive);
                float a = Math.Abs(mix[i]);
                if (a > outPeak) outPeak = a;
            }
            float norm = 0.94f / outPeak;

            using (var ms = new MemoryStream(44 + totalSamples * 2))
            using (var bw = new BinaryWriter(ms))
            {
                int dataBytes = totalSamples * 2;
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);               // PCM chunk size
                bw.Write((short)1);         // PCM
                bw.Write((short)1);         // Mono
                bw.Write(TargetRate);       // 22050 Hz
                bw.Write(TargetRate * 2);   // Byte rate
                bw.Write((short)2);         // Block align
                bw.Write((short)16);        // Bits per sample
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);
                for (int i = 0; i < totalSamples; i++)
                {
                    int s16 = (int)Math.Round(mix[i] * norm * 32767f);
                    if (s16 > 32767) s16 = 32767;
                    if (s16 < -32768) s16 = -32768;
                    bw.Write((short)s16);
                }
                return ms.ToArray();
            }
        }

        private static string BuildLoopSoundAliasJson(string alias, string wavRel, float vol, float distMin, float distMax)
        {
            string volStr = vol.ToString("0.####", Inv);
            string dMinStr = distMin.ToString("0.0", Inv);
            string dMaxStr = distMax.ToString("0.0", Inv);
            return $@"{{
    ""aliasName"": ""{alias}"",
    ""count"": 1,
    ""head"": [{{
            ""aliasName"": ""{alias}"",
            ""centerPercentage"": 0.0,
            ""chainAliasName"": null,
            ""distMax"": {dMaxStr},
            ""distMin"": {dMinStr},
            ""envelopMax"": 0.0,
            ""envelopMin"": 0.0,
            ""envelopPercentage"": 0.0,
            ""flags"": 1701,
            ""lfePercentage"": 0.0,
            ""mixerGroup"": null,
            ""pitchMax"": 1.0,
            ""pitchMin"": 1.0,
            ""probability"": 1.0,
            ""secondaryAliasName"": null,
            ""sequence"": 0,
            ""slavePercentage"": 0.85,
            ""speakerMap"": {{
                ""channelMaps"": [{{
                        ""entryCount"": 2,
                        ""speakers"": [{{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 0 }}, {{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 1 }}]
                    }}, {{
                        ""entryCount"": 6,
                        ""speakers"": [{{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 0 }}, {{ ""levels0"": 0.5, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 1 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 2 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 3 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 4 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 1, ""speaker"": 5 }}]
                    }}, {{
                        ""entryCount"": 2,
                        ""speakers"": [{{ ""levels0"": 1.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 0 }}, {{ ""levels0"": 0.0, ""levels1"": 1.0, ""numLevels"": 2, ""speaker"": 1 }}]
                    }}, {{
                        ""entryCount"": 6,
                        ""speakers"": [{{ ""levels0"": 1.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 0 }}, {{ ""levels0"": 0.0, ""levels1"": 1.0, ""numLevels"": 2, ""speaker"": 1 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 2 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 3 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 4 }}, {{ ""levels0"": 0.0, ""levels1"": 0.0, ""numLevels"": 2, ""speaker"": 5 }}]
                    }}],
                ""isDefault"": true,
                ""name"": """"
            }},
            ""soundFile"": ""{wavRel}"",
            ""startDelay"": 0,
            ""subtitle"": null,
            ""type"": 1,
            ""volMax"": {volStr},
            ""volMin"": {volStr},
            ""volumeFalloffCurve"": ""default""
        }}]
}}
";
        }

        public static List<string> GenerateAll(
            MapBuildConfig cfg, string modSrc,
            List<CmdPlaySoundDef> sounds, List<SoundEmitter> targetEmitters,
            Action<string> log = null)
        {
            var packedAliases = new List<string>();
            if (sounds == null || sounds.Count == 0) return packedAliases;

            string assetsDir = FindMinecraftAssetsDir(cfg.MinecraftJarPath);
            if (assetsDir == null)
            {
                log?.Invoke("  [WARN] Minecraft assets folder not found; skipping /playsound generation.");
                return packedAliases;
            }
            var assetIndex = LoadAssetIndex(assetsDir);
            if (!assetIndex.TryGetValue("minecraft/sounds.json", out string soundsJsonPath))
            {
                log?.Invoke("  [WARN] minecraft/sounds.json not found in MC asset index; skipping /playsound generation.");
                return packedAliases;
            }

            using (var doc = JsonDocument.Parse(File.ReadAllText(soundsJsonPath)))
            {
                var root = doc.RootElement;
                Directory.CreateDirectory(Path.Combine(modSrc, "loaded_sound", "mc_cmd"));
                Directory.CreateDirectory(Path.Combine(modSrc, "sounds"));

                var aliasBySig = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                int idxCounter = 0;

                foreach (var cs in sounds)
                {
                    float iwVol = Math.Max(0.75f, Math.Min(1.0f, 0.68f + Math.Min(cs.Volume, 2.0f) * 0.25f));
                    float distMin = cs.IsOneShot ? 140f : 120f;
                    float distMax = Math.Max(520f, Math.Min(1200f, 480f + Math.Min(cs.Volume, 3.5f) * 200f));
                    string sig = string.Format(Inv, "{0}|{1}|{2:F2}|{3:F2}", cs.IsOneShot ? "os" : "lp", cs.SoundId, cs.Pitch, iwVol);

                    if (!aliasBySig.TryGetValue(sig, out string alias))
                    {
                        var entries = ResolveSoundEvent(root, cs.SoundId);
                        var decoded = new List<float[]>();
                        foreach (var e in entries)
                        {
                            string key = "minecraft/sounds/" + e.OggRel + ".ogg";
                            if (!assetIndex.TryGetValue(key, out string oggPath)) continue;
                            try
                            {
                                var pcm = DecodeOggMonoResampled(oggPath, cs.Pitch * e.PitchMul);
                                if (pcm != null) decoded.Add(pcm);
                            }
                            catch { }
                            if (decoded.Count >= (cs.IsOneShot ? 1 : 4)) break;
                        }

                        if (decoded.Count == 0)
                        {
                            log?.Invoke($"  [WARN] Could not resolve MC sound '{cs.SoundId}' in Minecraft assets (skipping)");
                            continue;
                        }

                        alias = cs.IsOneShot ? $"mc_cmd_os_{idxCounter++}" : $"mc_cmd_snd_{idxCounter++}";
                        string wavRel = $"mc_cmd/{alias}.wav";
                        byte[] wavBytes = cs.IsOneShot ? RenderOneShotWav(decoded[0]) : Render20HzLoopWav(decoded);
                        File.WriteAllBytes(Path.Combine(modSrc, "loaded_sound", "mc_cmd", alias + ".wav"), wavBytes);

                        string aliasJson = cs.IsOneShot
                            ? BuildOneShotSoundAliasJson(alias, wavRel, iwVol, distMin, distMax)
                            : BuildLoopSoundAliasJson(alias, wavRel, iwVol, distMin, distMax);
                        File.WriteAllText(Path.Combine(modSrc, "sounds", alias + ".json"), aliasJson, Encoding.ASCII);

                        aliasBySig[sig] = alias;
                        packedAliases.Add(alias);
                    }

                    cs.Alias = alias;
                    if (!cs.IsOneShot)
                        targetEmitters.Add(new SoundEmitter { Pos = cs.Pos, Alias = alias });
                }
            }

            if (packedAliases.Count > 0)
                log?.Invoke($"Generated {packedAliases.Count} 20Hz Minecraft /playsound loops for {sounds.Count(s => !string.IsNullOrEmpty(s.Alias))} command blocks");
            return packedAliases;
        }

        private static byte[] RenderOneShotWav(float[] pcm)
        {
            int n = Math.Min(pcm.Length, TargetRate * 2);
            float peak = 0.0001f;
            for (int i = 0; i < n; i++) { float a = Math.Abs(pcm[i]); if (a > peak) peak = a; }
            float norm = 0.88f / peak;
            using (var ms = new MemoryStream(44 + n * 2))
            using (var bw = new BinaryWriter(ms))
            {
                int dataBytes = n * 2;
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + dataBytes);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)1);
                bw.Write(TargetRate);
                bw.Write(TargetRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(dataBytes);
                for (int i = 0; i < n; i++)
                {
                    int s16 = (int)Math.Round(pcm[i] * norm * 32767f);
                    if (s16 > 32767) s16 = 32767;
                    if (s16 < -32768) s16 = -32768;
                    bw.Write((short)s16);
                }
                return ms.ToArray();
            }
        }

        private static string BuildOneShotSoundAliasJson(string alias, string wavRel, float vol, float distMin, float distMax)
        {
            // Bit 0 (1) in flags is looping; 1700 = non-looping 3D loaded_sound!
            return BuildLoopSoundAliasJson(alias, wavRel, vol, distMin, distMax).Replace("\"flags\": 1701,", "\"flags\": 1700,");
        }

        public static List<string> GenerateRedstoneSounds(MapBuildConfig cfg, string modSrc, Action<string> log = null)
        {
            var packed = new List<string>();
            string assetsDir = FindMinecraftAssetsDir(cfg.MinecraftJarPath);
            if (assetsDir == null) return packed;
            var assetIndex = LoadAssetIndex(assetsDir);
            if (!assetIndex.TryGetValue("minecraft/sounds.json", out string soundsJsonPath)) return packed;

            var defs = new (string Alias, string EventId, float Pitch, float Vol)[]
            {
                ("mc_rs_btn_on",     "block.stone_button.click_on",  1.0f, 0.72f),
                ("mc_rs_btn_off",    "block.stone_button.click_off", 0.9f, 0.65f),
                ("mc_rs_iron_open",  "block.iron_door.open",         1.0f, 0.78f),
                ("mc_rs_iron_close", "block.iron_door.close",        1.0f, 0.78f),
                ("mc_rs_wood_open",  "block.wooden_door.open",       1.0f, 0.75f),
                ("mc_rs_wood_close", "block.wooden_door.close",      1.0f, 0.75f),
                ("mc_rs_piston_out", "block.piston.extend",          1.0f, 0.80f),
                ("mc_rs_piston_in",  "block.piston.contract",        1.0f, 0.78f)
            };

            using (var doc = JsonDocument.Parse(File.ReadAllText(soundsJsonPath)))
            {
                var root = doc.RootElement;
                Directory.CreateDirectory(Path.Combine(modSrc, "loaded_sound", "mc_cmd"));
                Directory.CreateDirectory(Path.Combine(modSrc, "sounds"));

                foreach (var d in defs)
                {
                    var entries = ResolveSoundEvent(root, d.EventId);
                    float[] pcm = null;
                    foreach (var e in entries)
                    {
                        string key = "minecraft/sounds/" + e.OggRel + ".ogg";
                        if (!assetIndex.TryGetValue(key, out string oggPath)) continue;
                        try { pcm = DecodeOggMonoResampled(oggPath, d.Pitch * e.PitchMul); } catch { }
                        if (pcm != null) break;
                    }
                    if (pcm == null) continue;
                    string wavRel = $"mc_cmd/{d.Alias}.wav";
                    File.WriteAllBytes(Path.Combine(modSrc, "loaded_sound", "mc_cmd", d.Alias + ".wav"), RenderOneShotWav(pcm));
                    File.WriteAllText(Path.Combine(modSrc, "sounds", d.Alias + ".json"), BuildOneShotSoundAliasJson(d.Alias, wavRel, d.Vol, 48f, 460f), Encoding.ASCII);
                    packed.Add(d.Alias);
                }
            }
            if (packed.Count > 0) log?.Invoke($"Generated {packed.Count} Minecraft redstone button/door sound effects");
            return packed;
        }
    }
}
