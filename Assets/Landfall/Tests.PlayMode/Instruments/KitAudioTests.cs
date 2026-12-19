using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// The synthesised instrument sounds, checked numerically since nobody listens in CI: every clip is dumped to
    /// artifacts/audio/&lt;Sound&gt;.wav (16-bit mono, for a human to audition) with its metrics in metrics.tsv, then
    /// checked for clipping, DC offset, silent ends (one-shots), a seamless wrap (the water loop), sensible loudness and
    /// the mix balance at the listener (ticks and detents under the water bed).
    /// </summary>
    public sealed class KitAudioTests
    {
        const int Rate = InstrumentAudio.SampleRate;

        // Typical distances from the listener's head (metres): chronometer box on the table, sextant drum at the eye.
        const float TickDistance = 1.0f;
        const float DetentDistance = 0.15f;
        const float WaterDistance = 3.6f;

        static string OutputDir => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "audio"));

        struct Metrics
        {
            public int Samples;
            public float Peak, Mean, Rms, LoudestWindowRms, First, Last, WrapStep, MaxStep;
        }

        static Metrics Measure(float[] x, int rate)
        {
            var m = new Metrics { Samples = x.Length, First = x[0], Last = x[x.Length - 1] };
            double sum = 0, sq = 0;
            foreach (var v in x) { m.Peak = Math.Max(m.Peak, Math.Abs(v)); sum += v; sq += v * (double)v; }
            m.Mean = (float)(sum / x.Length);
            m.Rms = (float)Math.Sqrt(sq / x.Length);
            int w = Math.Max(1, rate / 100); // 10 ms
            double ws = 0;
            for (int i = 0; i < x.Length; i++)
            {
                ws += x[i] * (double)x[i];
                if (i >= w) ws -= x[i - w] * (double)x[i - w];
                if (i >= w - 1) m.LoudestWindowRms = Math.Max(m.LoudestWindowRms, (float)Math.Sqrt(Math.Max(0, ws) / w));
            }
            if (x.Length < w) m.LoudestWindowRms = m.Rms;
            for (int i = 1; i < x.Length; i++) m.MaxStep = Math.Max(m.MaxStep, Math.Abs(x[i] - x[i - 1]));
            m.WrapStep = Math.Abs(x[0] - x[x.Length - 1]);
            return m;
        }

        static void WriteWav(string path, float[] x, int rate)
        {
            using (var w = new BinaryWriter(File.Create(path)))
            {
                int bytes = x.Length * 2;
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt ")); w.Write(16); w.Write((short)1); w.Write((short)1);
                w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
                foreach (var v in x) w.Write((short)Mathf.Clamp(Mathf.RoundToInt(v * 32767f), -32768, 32767));
            }
        }

        [Test]
        public void Synth_ClipsAreCleanAndBalanced_DumpedToWav()
        {
            Directory.CreateDirectory(OutputDir);
            var table = new StringBuilder("sound\tseconds\tpeak\tmean\trms\tloudest10ms\tfirst\tlast\twrapStep\tmaxStep\tdefaultVolume\tlistenerLevel\n");
            var sounds = (InstrumentSound[])Enum.GetValues(typeof(InstrumentSound));
            var level = new float[sounds.Length];
            foreach (var s in sounds)
            {
                var x = InstrumentSynth.Generate(s, Rate);
                var again = InstrumentSynth.Generate(s, Rate);
                Assert.That(again.SequenceEqual(x), Is.True, $"{s}: deterministic");
                WriteWav(Path.Combine(OutputDir, s + ".wav"), x, Rate);
                var m = Measure(x, Rate);

                Assert.That(m.Peak, Is.LessThanOrEqualTo(0.95f).And.GreaterThan(0.5f), $"{s}: peak (no clipping, not silent)");
                Assert.That(Math.Abs(m.Mean), Is.LessThan(0.002f), $"{s}: DC offset");
                if (InstrumentSynth.IsLoop(s))
                {
                    Assert.That(m.Samples, Is.EqualTo((int)Math.Round(InstrumentSynth.WaterLoopSeconds * Rate)), $"{s}: loop length");
                    Assert.That(m.WrapStep, Is.LessThanOrEqualTo(m.MaxStep), $"{s}: last-to-first step no larger than any step inside the loop");
                    Assert.That(m.WrapStep, Is.LessThan(m.Rms * 0.5f), $"{s}: loop seam continuous");
                    Assert.That(m.Rms, Is.InRange(0.06f, 0.4f), $"{s}: RMS of the bed (not a hiss, not silent)");
                }
                else
                {
                    Assert.That(Math.Abs(m.First), Is.LessThan(1e-3f), $"{s}: starts at zero");
                    Assert.That(Math.Abs(m.Last), Is.LessThan(1e-3f), $"{s}: ends at zero");
                    Assert.That(m.Rms, Is.InRange(0.01f, 0.5f), $"{s}: RMS");
                }

                float distance = s == InstrumentSound.Water ? WaterDistance : s == InstrumentSound.Detent ? DetentDistance : TickDistance;
                float attenuation = Mathf.Min(1f, InstrumentAudio.MinDistance(s) / distance);   // logarithmic rolloff
                float rms = InstrumentSynth.IsLoop(s) ? m.Rms : m.LoudestWindowRms;
                level[(int)s] = rms * InstrumentAudio.DefaultVolume(s) * attenuation;
                table.AppendLine(string.Join("\t", s, (m.Samples / (float)Rate).ToString("F4", CultureInfo.InvariantCulture),
                    F(m.Peak), F(m.Mean), F(m.Rms), F(m.LoudestWindowRms), F(m.First), F(m.Last), F(m.WrapStep), F(m.MaxStep),
                    F(InstrumentAudio.DefaultVolume(s)), F(level[(int)s])));
            }
            // The water bed plays from three decorrelated hull positions at 1/sqrt(3) each: same total power as one.
            float water = level[(int)InstrumentSound.Water];
            File.WriteAllText(Path.Combine(OutputDir, "metrics.tsv"), table.ToString());
            TestContext.WriteLine(table.ToString());

            Assert.That(level[(int)InstrumentSound.Tick], Is.LessThan(water), "a chronometer tick at 1 m sits under the water bed");
            Assert.That(level[(int)InstrumentSound.Detent], Is.LessThan(water), "a micrometer detent at the eye sits under the water bed");
            Assert.That(InstrumentSynth.Generate(InstrumentSound.Detent, Rate).Length, Is.LessThan(Rate / 20), "detent shorter than 50 ms (20 per second do not overlap)");
        }

        static string F(float v) => v.ToString("F5", CultureInfo.InvariantCulture);
    }
}
