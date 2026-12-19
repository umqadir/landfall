using System;
using System.IO;
using Landfall.Play;
using UnityEngine;

namespace Landfall.Editor.Trailer
{
    /// <summary>
    /// Writes the game's own synthesised sounds (<see cref="InstrumentSynth"/>, the clips InstrumentAudio plays) as
    /// 48 kHz mono 24-bit WAV files to artifacts/trailer/sfx. The water bed is the seamless 8 s loop. The game has no
    /// separate bell or fix sound: the bell plays the mark tone at 1.5x its level, the wake cue at 0.45x.
    /// <c>tools/unity.sh -- -executeMethod Landfall.Editor.Trailer.TrailerSfx.Export -quit</c>
    /// </summary>
    public static class TrailerSfx
    {
        public const int SampleRate = 48000;

        static string FileName(InstrumentSound s)
        {
            switch (s)
            {
                case InstrumentSound.Water: return "water-bed-loop";
                case InstrumentSound.Tick: return "chronometer-tick";
                case InstrumentSound.Detent: return "micrometer-detent";
                case InstrumentSound.Mark: return "mark-tone";
                case InstrumentSound.Seat: return "eyepiece-seat";
                case InstrumentSound.Lever: return "chronometer-lever";
                case InstrumentSound.Grab: return "grab";
                case InstrumentSound.Release: return "release-to-cradle";
                case InstrumentSound.ShadeFlip: return "shade-flip";
                case InstrumentSound.WheelClick: return "chronometer-wheel-click";
                default: return s.ToString().ToLowerInvariant();
            }
        }

        public static void Export()
        {
            try
            {
                string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "artifacts", "trailer", "sfx");
                Directory.CreateDirectory(dir);
                foreach (InstrumentSound s in Enum.GetValues(typeof(InstrumentSound)))
                {
                    var samples = InstrumentSynth.Generate(s, SampleRate);
                    string path = Path.Combine(dir, FileName(s) + ".wav");
                    WriteWav(path, samples, SampleRate);
                    Debug.Log($"[Landfall] Trailer sfx: {path} ({samples.Length / (double)SampleRate:F3} s)");
                }
                BatchExit.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError("[Landfall] Trailer sfx: " + e);
                BatchExit.Exit(1);
            }
        }

        static void WriteWav(string path, float[] x, int rate)
        {
            const int bytesPerSample = 3;
            using var w = new BinaryWriter(File.Create(path));
            int data = x.Length * bytesPerSample;
            w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
            w.Write(36 + data);
            w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E', (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            w.Write(16);
            w.Write((short)1);                     // PCM
            w.Write((short)1);                     // mono
            w.Write(rate);
            w.Write(rate * bytesPerSample);
            w.Write((short)bytesPerSample);
            w.Write((short)(8 * bytesPerSample));
            w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
            w.Write(data);
            foreach (float v in x)
            {
                int s = Mathf.Clamp(Mathf.RoundToInt(v * 8388607f), -8388608, 8388607);
                w.Write((byte)(s & 0xff));
                w.Write((byte)((s >> 8) & 0xff));
                w.Write((byte)((s >> 16) & 0xff));
            }
        }
    }
}
