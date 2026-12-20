using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Bopl2.Audio
{
    /// <summary>
    /// Presentation-only audio for Bopl². Sounds are synthesised offline (tools/assetgen/sfxgen.py), embedded
    /// in the DLL as 16-bit WAV and decoded once into AudioClips.
    ///
    /// Mixing rules that keep five powers pleasant when they all fire at once:
    ///   * each sound has a polyphony cap and a minimum re-trigger interval (no machine-gun stacking);
    ///   * when many voices play, every new voice is ducked by a smooth gain curve (headroom, no clipping);
    ///   * sounds are panned by their horizontal position on screen (spatialisation without 3D falloff, which
    ///     would be confusing in a single-screen arena);
    ///   * the final gain follows the game's own SFX volume setting and Bopl²'s MasterVolume.
    /// Never called from simulation code with a result that matters: audio can fail silently.
    /// </summary>
    internal sealed class Sfx : MonoBehaviour
    {
        private sealed class Spec
        {
            public AudioClip Clip;
            public float Gain = 1f;
            public int MaxVoices = 3;
            public float MinInterval = 0.04f;
            public float LastPlay = -10f;
        }

        private sealed class Voice
        {
            public AudioSource Src;
            public string Id;
            public float BaseGain;
            public float StartTime;
            public string LoopKey;
            public float FadeOut = -1f;
            public float FadeSpeed;
            /// <summary>0..1 ramp applied when a loop starts (a loop file cannot carry its own fade-in).</summary>
            public float FadeIn = 1f;
            public int Priority;
        }

        private const int VoiceCount = 20;
        private const float LoopFadeIn = 0.04f;
        private static Sfx instance;
        private readonly Dictionary<string, Spec> specs = new Dictionary<string, Spec>();
        private readonly List<Voice> voices = new List<Voice>();
        private readonly Dictionary<string, Voice> loops = new Dictionary<string, Voice>();
        private bool loaded;

        private static Sfx Get()
        {
            if (instance != null) return instance;
            var go = new GameObject("Bopl2.Sfx");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<Sfx>();
            instance.Init();
            return instance;
        }

        private void Init()
        {
            for (int i = 0; i < VoiceCount; i++)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                src.dopplerLevel = 0f;
                voices.Add(new Voice { Src = src });
            }
            LoadAll();
        }

        private void LoadAll()
        {
            if (loaded) return;
            loaded = true;
            var asm = typeof(Sfx).Assembly;
            foreach (var res in asm.GetManifestResourceNames())
            {
                if (!res.StartsWith("Bopl2.Sfx.", StringComparison.Ordinal) || !res.EndsWith(".wav", StringComparison.Ordinal)) continue;
                string id = res.Substring("Bopl2.Sfx.".Length, res.Length - "Bopl2.Sfx.".Length - 4);
                try
                {
                    using (var s = asm.GetManifestResourceStream(res))
                    {
                        var clip = WavDecoder.Decode(id, s);
                        if (clip != null) specs[id] = new Spec { Clip = clip };
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Bopl²: could not decode sound {id}: {e.Message}"); }
            }
            SoundTable.Configure((id, gain, maxVoices, minInterval) =>
            {
                if (!specs.TryGetValue(id, out var sp)) { Plugin.Log.LogWarning("Bopl²: missing sound " + id); return; }
                sp.Gain = gain; sp.MaxVoices = maxVoices; sp.MinInterval = minInterval;
            });
        }

        private static float OutputGain()
        {
            float game = 1f;
            try { var am = AudioManager.Get(); if (am != null) game = Mathf.Clamp01(am.sfxVolume); } catch { }
            return game * Mathf.Clamp01(Bopl2Config.MasterVolume.Value);
        }

        private static float PanFor(float worldX) => Mathf.Clamp(worldX / 26f, -0.75f, 0.75f);

        /// <summary>Fire-and-forget one-shot. <paramref name="pitch"/> 1 = original.</summary>
        public static void Play(string id, float worldX, float volume = 1f, float pitch = 1f, int priority = 0)
        {
            try { Get().PlayInternal(id, worldX, volume, pitch, priority, null); }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² audio: " + e.Message); }
        }

        /// <summary>Starts (or keeps alive) a looping sound identified by <paramref name="key"/>.</summary>
        public static void Loop(string key, string id, float worldX, float volume, float pitch = 1f)
        {
            try
            {
                var s = Get();
                if (s.loops.TryGetValue(key, out var v) && v.Src != null && v.Src.isPlaying && v.LoopKey == key)
                {
                    v.BaseGain = volume * s.SpecGain(id);
                    v.FadeOut = -1f;
                    v.Src.pitch = pitch;
                    v.Src.panStereo = PanFor(worldX);
                    return;
                }
                s.PlayInternal(id, worldX, volume, pitch, 5, key);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Bopl² audio: " + e.Message); }
        }

        public static void StopLoop(string key, float fadeSeconds = 0.25f)
        {
            if (instance == null) return;
            if (instance.loops.TryGetValue(key, out var v))
            {
                v.FadeOut = 1f;
                v.FadeSpeed = 1f / Mathf.Max(0.01f, fadeSeconds);
                instance.loops.Remove(key);
            }
        }

        /// <summary>Stops every Bopl² sound (round end, scene change).</summary>
        public static void StopAll()
        {
            if (instance == null) return;
            foreach (var v in instance.voices) { if (v.Src != null) v.Src.Stop(); v.LoopKey = null; v.Id = null; }
            instance.loops.Clear();
        }

        private float SpecGain(string id) => specs.TryGetValue(id, out var sp) ? sp.Gain : 1f;

        private void PlayInternal(string id, float worldX, float volume, float pitch, int priority, string loopKey)
        {
            if (!specs.TryGetValue(id, out var spec) || spec.Clip == null) return;
            float now = Time.unscaledTime;
            if (loopKey == null && now - spec.LastPlay < spec.MinInterval) return;

            int sameCount = 0, playing = 0;
            Voice oldestSame = null, free = null, weakest = null;
            foreach (var v in voices)
            {
                if (v.Src.isPlaying)
                {
                    playing++;
                    if (v.Id == id && v.LoopKey == null)
                    {
                        sameCount++;
                        if (oldestSame == null || v.StartTime < oldestSame.StartTime) oldestSame = v;
                    }
                    if (v.LoopKey == null && (weakest == null || v.Priority < weakest.Priority || (v.Priority == weakest.Priority && v.StartTime < weakest.StartTime))) weakest = v;
                }
                else if (free == null) free = v;
            }
            Voice voice;
            if (loopKey == null && sameCount >= spec.MaxVoices) voice = oldestSame; // steal own oldest
            else voice = free ?? (weakest != null && weakest.Priority <= priority ? weakest : null);
            if (voice == null) return;

            // Smooth ducking keeps headroom when many sounds pile up (measured worst case: 23 one-shots in 1.2 s
            // plus three loops): 1 voice -> 1.0, 6 -> ~0.70, 12 -> ~0.55.
            float duck = 1f / Mathf.Sqrt(1f + playing * 0.19f);
            spec.LastPlay = now;
            voice.Id = id;
            voice.LoopKey = loopKey;
            voice.Priority = priority;
            voice.StartTime = now;
            voice.FadeOut = -1f;
            voice.FadeIn = loopKey != null ? 0f : 1f;
            voice.BaseGain = volume * spec.Gain * duck;
            voice.Src.clip = spec.Clip;
            voice.Src.loop = loopKey != null;
            voice.Src.pitch = pitch;
            voice.Src.panStereo = PanFor(worldX);
            voice.Src.volume = voice.BaseGain * OutputGain() * voice.FadeIn;
            voice.Src.Play();
            if (loopKey != null) loops[loopKey] = voice;
        }

        private void Update()
        {
            float g = OutputGain();
            float dt = Time.unscaledDeltaTime;
            foreach (var v in voices)
            {
                if (v.Src == null || !v.Src.isPlaying) continue;
                if (v.FadeIn < 1f) v.FadeIn = Mathf.Min(1f, v.FadeIn + dt / LoopFadeIn);
                if (v.FadeOut >= 0f)
                {
                    v.FadeOut -= v.FadeSpeed * dt;
                    if (v.FadeOut <= 0f) { v.Src.Stop(); v.LoopKey = null; continue; }
                    v.Src.volume = v.BaseGain * g * v.FadeOut * v.FadeIn;
                }
                else v.Src.volume = v.BaseGain * g * v.FadeIn;
            }
        }
    }

    /// <summary>Minimal PCM WAV reader (mono/stereo, 16-bit) — enough for our own generated assets.</summary>
    internal static class WavDecoder
    {
        public static AudioClip Decode(string name, Stream s)
        {
            using (var br = new BinaryReader(s))
            {
                if (new string(br.ReadChars(4)) != "RIFF") return null;
                br.ReadInt32();
                if (new string(br.ReadChars(4)) != "WAVE") return null;
                int channels = 1, rate = 44100, bits = 16;
                byte[] data = null;
                while (br.BaseStream.Position < br.BaseStream.Length - 8)
                {
                    string chunk = new string(br.ReadChars(4));
                    int size = br.ReadInt32();
                    if (chunk == "fmt ")
                    {
                        br.ReadInt16(); channels = br.ReadInt16(); rate = br.ReadInt32();
                        br.ReadInt32(); br.ReadInt16(); bits = br.ReadInt16();
                        if (size > 16) br.ReadBytes(size - 16);
                    }
                    else if (chunk == "data") { data = br.ReadBytes(size); break; }
                    else br.ReadBytes(size);
                }
                if (data == null || bits != 16) return null;
                int samples = data.Length / 2;
                var f = new float[samples];
                for (int i = 0; i < samples; i++) f[i] = (short)(data[2 * i] | (data[2 * i + 1] << 8)) / 32768f;
                var clip = AudioClip.Create("Bopl2_" + name, samples / channels, channels, rate, false);
                clip.SetData(f, 0);
                return clip;
            }
        }
    }
}
