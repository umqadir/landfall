using System;
using System.Collections.Generic;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The instruments' sound service (<see cref="InstrumentsRoot.Audio"/>). Every clip is synthesised once at start-up
    /// by <see cref="InstrumentSynth"/> (deterministic, no assets) and played through a small pool of 3D AudioSources.
    /// Levels are balanced here: the water bed is the loudest continuous sound; ticks and detents sit under it.
    /// </summary>
    public sealed class InstrumentAudio : MonoBehaviour
    {
        public const int SampleRate = 48000;
        public const int Voices = 16;

        /// <summary>Per-sound playback level (multiplied by the volume argument) and 3D min distance (metres).</summary>
        public static float DefaultVolume(InstrumentSound s)
        {
            switch (s)
            {
                case InstrumentSound.Water: return 0.55f;
                case InstrumentSound.Tick: return 0.18f;
                case InstrumentSound.Detent: return 0.06f;
                case InstrumentSound.WheelClick: return 0.10f;
                case InstrumentSound.Seat: return 0.35f;
                case InstrumentSound.Mark: return 0.16f;
                case InstrumentSound.Lever: return 0.22f;
                case InstrumentSound.Grab: return 0.14f;
                case InstrumentSound.Release: return 0.18f;
                case InstrumentSound.ShadeFlip: return 0.16f;
                default: return 0.2f;
            }
        }

        public static float MinDistance(InstrumentSound s) => s == InstrumentSound.Water ? 2.0f : 0.3f;

        /// <summary>Random pitch spread (fraction) applied per play, so repeats do not sound mechanical.</summary>
        public static float PitchSpread(InstrumentSound s) =>
            s == InstrumentSound.Detent || s == InstrumentSound.WheelClick ? 0.04f : s == InstrumentSound.Tick ? 0.006f : 0.02f;

        /// <summary>Hull positions (BoatRoot space) of the water bed started by <see cref="StartWaterBed"/>: port, starboard
        /// and stern, just above the waterline (sea level y = -2).</summary>
        public static readonly Vector3[] WaterBedPositions = { new Vector3(-1.3f, -1.8f, 0.4f), new Vector3(1.3f, -1.8f, 0.4f), new Vector3(0f, -1.8f, 2.0f) };

        /// <summary>Master volume for everything this service plays.</summary>
        public float Volume { get; set; } = 1f;

        /// <summary>Total one-shots played (tests).</summary>
        public int PlayCount { get; private set; }

        /// <summary>Raised for every one-shot: sound, world position, final volume.</summary>
        public event Action<InstrumentSound, Vector3, float> Played;

        readonly Dictionary<InstrumentSound, AudioClip> m_Clips = new Dictionary<InstrumentSound, AudioClip>();
        readonly List<AudioSource> m_Pool = new List<AudioSource>();
        readonly Dictionary<int, AudioSource> m_Loops = new Dictionary<int, AudioSource>();
        readonly System.Random m_Random = new System.Random(7);
        int m_NextVoice, m_NextLoopId = 1;

        /// <summary>Creates the service under the root and synthesises every clip. Called by InstrumentsRoot.Install.</summary>
        public static InstrumentAudio Install(InstrumentsRoot root)
        {
            var go = new GameObject("Audio");
            go.transform.SetParent(root.transform, false);
            var a = go.AddComponent<InstrumentAudio>();
            a.Build();
            return a;
        }

        /// <summary>Plays through the installed root's service, if there is one.</summary>
        public static void PlayIfAvailable(InstrumentSound sound, Vector3 worldPosition, float volume = 1f)
        {
            var root = InstrumentsRoot.Instance;
            if (root != null && root.Audio != null) root.Audio.Play(sound, worldPosition, volume);
        }

        void Build()
        {
            foreach (InstrumentSound s in Enum.GetValues(typeof(InstrumentSound)))
            {
                var data = InstrumentSynth.Generate(s, SampleRate);
                var clip = AudioClip.Create("Instrument " + s, data.Length, 1, SampleRate, false);
                clip.SetData(data, 0);
                m_Clips[s] = clip;
            }
            for (int i = 0; i < Voices; i++) m_Pool.Add(CreateSource("Voice " + i, transform));
        }

        AudioSource CreateSource(string name, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.maxDistance = 30f;
            src.dopplerLevel = 0f;
            src.spread = 0f;
            return src;
        }

        /// <summary>The synthesised clip of a sound.</summary>
        public AudioClip Clip(InstrumentSound sound) => m_Clips[sound];

        /// <summary>Plays a one-shot at a world position. <paramref name="volume"/> scales the sound's balanced default
        /// level. Steals the oldest voice when all are busy. Returns the source used.</summary>
        public AudioSource Play(InstrumentSound sound, Vector3 worldPosition, float volume = 1f)
        {
            if (InstrumentSynth.IsLoop(sound)) throw new ArgumentException($"{sound} is a loop; use StartLoop.", nameof(sound));
            AudioSource src = null;
            for (int i = 0; i < m_Pool.Count && src == null; i++)
            {
                var candidate = m_Pool[(m_NextVoice + i) % m_Pool.Count];
                if (!candidate.isPlaying) src = candidate;
            }
            if (src == null) src = m_Pool[m_NextVoice];
            m_NextVoice = (m_Pool.IndexOf(src) + 1) % m_Pool.Count;

            float spread = PitchSpread(sound);
            float v = Volume * DefaultVolume(sound) * Mathf.Max(0f, volume) * (1f + (float)(m_Random.NextDouble() * 2 - 1) * 0.08f);
            src.Stop();
            src.clip = m_Clips[sound];
            src.minDistance = MinDistance(sound);
            src.pitch = 1f + (float)(m_Random.NextDouble() * 2 - 1) * spread;
            src.volume = v;
            src.loop = false;
            src.transform.position = worldPosition;
            src.Play();
            PlayCount++;
            Played?.Invoke(sound, worldPosition, v);
            return src;
        }

        /// <summary>Starts a looping sound attached to <paramref name="parent"/> at a local position. Returns a handle for
        /// <see cref="StopLoop"/>. <paramref name="startFraction"/> (0..1) offsets the start so copies decorrelate.</summary>
        public int StartLoop(InstrumentSound sound, Transform parent, Vector3 localPosition, float volume = 1f, float startFraction = 0f)
        {
            var src = CreateSource("Loop " + sound, parent != null ? parent : transform);
            src.transform.localPosition = localPosition;
            src.clip = m_Clips[sound];
            src.loop = true;
            src.minDistance = MinDistance(sound);
            src.volume = Volume * DefaultVolume(sound) * Mathf.Max(0f, volume);
            src.timeSamples = Mathf.Clamp((int)(Mathf.Repeat(startFraction, 1f) * src.clip.samples), 0, src.clip.samples - 1);
            src.Play();
            int id = m_NextLoopId++;
            m_Loops[id] = src;
            return id;
        }

        /// <summary>Stops and removes a loop started with <see cref="StartLoop"/>.</summary>
        public void StopLoop(int handle)
        {
            if (!m_Loops.TryGetValue(handle, out var src)) return;
            m_Loops.Remove(handle);
            if (src != null) Destroy(src.gameObject);
        }

        /// <summary>Number of loops playing.</summary>
        public int LoopCount => m_Loops.Count;

        /// <summary>Starts the water bed at <see cref="WaterBedPositions"/> under the boat (decorrelated copies).</summary>
        public void StartWaterBed(Transform boatRoot)
        {
            for (int i = 0; i < WaterBedPositions.Length; i++)
                StartLoop(InstrumentSound.Water, boatRoot, WaterBedPositions[i], 1f / Mathf.Sqrt(WaterBedPositions.Length), i / (float)WaterBedPositions.Length);
        }

        void OnDestroy()
        {
            foreach (var c in m_Clips.Values) if (c != null) Destroy(c);
            m_Clips.Clear();
        }
    }
}
