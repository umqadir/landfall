using System;

namespace Landfall.Play
{
    /// <summary>The instrument sounds, all synthesised in code (<see cref="InstrumentSynth"/>).</summary>
    public enum InstrumentSound
    {
        /// <summary>Micrometer detent click; pleasant at 20 per second.</summary>
        Detent,
        /// <summary>Chronometer escapement beat (marine chronometers beat half seconds).</summary>
        Tick,
        /// <summary>Soft thud of the eyepiece seating at the eye.</summary>
        Seat,
        /// <summary>Soft, short, warm tone for a marked sight.</summary>
        Mark,
        /// <summary>A lever thrown (start and stop clack).</summary>
        Lever,
        /// <summary>A hand closing on an object.</summary>
        Grab,
        /// <summary>An object settling back into its cradle.</summary>
        Release,
        /// <summary>A hinged glass shade flipping into place.</summary>
        ShadeFlip,
        /// <summary>A knurled wheel's notch.</summary>
        WheelClick,
        /// <summary>Water against the hull: seamless loop.</summary>
        Water,
    }

    /// <summary>
    /// Deterministic synthesis of every <see cref="InstrumentSound"/> as mono float samples in [-1, 1]. Plain C#
    /// (no engine calls), so it runs in tests and can be dumped to WAV. Each one-shot starts and ends at zero with
    /// short fades, has its DC removed and is normalised to a peak of <see cref="PeakLevel"/>; playback levels are
    /// set by <see cref="InstrumentAudio"/>. <see cref="InstrumentSound.Water"/> is periodic: its last sample flows
    /// into its first.
    /// </summary>
    public static class InstrumentSynth
    {
        public const float PeakLevel = 0.89f; // -1 dBFS
        public const float WaterLoopSeconds = 8f;

        public static bool IsLoop(InstrumentSound s) => s == InstrumentSound.Water;

        public static float[] Generate(InstrumentSound sound, int sampleRate)
        {
            if (sampleRate < 8000) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            switch (sound)
            {
                case InstrumentSound.Detent: return Finish(Detent(sampleRate), sampleRate);
                case InstrumentSound.Tick: return Finish(Tick(sampleRate), sampleRate);
                case InstrumentSound.Seat: return Finish(Seat(sampleRate), sampleRate);
                case InstrumentSound.Mark: return Finish(Mark(sampleRate), sampleRate);
                case InstrumentSound.Lever: return Finish(Lever(sampleRate), sampleRate);
                case InstrumentSound.Grab: return Finish(Grab(sampleRate), sampleRate);
                case InstrumentSound.Release: return Finish(Release(sampleRate), sampleRate);
                case InstrumentSound.ShadeFlip: return Finish(ShadeFlip(sampleRate), sampleRate);
                case InstrumentSound.WheelClick: return Finish(WheelClick(sampleRate), sampleRate);
                case InstrumentSound.Water: return Water(sampleRate);
                default: throw new ArgumentOutOfRangeException(nameof(sound));
            }
        }

        // ------------------------------------------------------------------ one-shots

        // Micrometer detent: a small steel ball dropping into a notch. A 0.4 ms contact transient, two short metallic
        // partials at 2.9 and 4.7 kHz (1.2 ms decay) and a soft body at 1.1 kHz: crisp but not shrill, 14 ms.
        static float[] Detent(int sr)
        {
            var x = new float[Samples(sr, 0.014)];
            var rng = new Random(101);
            AddNoiseBurst(x, sr, 0.0, 0.0004, 0.00015, 0.5f, rng);
            AddMode(x, sr, 0.0002, 2900, 0.0012, 0.55f, 0.3);
            AddMode(x, sr, 0.0002, 4700, 0.0008, 0.30f, 1.1);
            AddMode(x, sr, 0.0003, 1100, 0.0030, 0.35f, 0.0);
            return Bandpass(x, sr, 300, 9000);
        }

        // Chronometer beat: unlocking click, then the louder drop of the escape wheel onto the detent 6 ms later with the
        // balance ringing faintly, and the brass bowl and box resonating low. 70 ms.
        static float[] Tick(int sr)
        {
            var x = new float[Samples(sr, 0.07)];
            var rng = new Random(202);
            AddNoiseBurst(x, sr, 0.0, 0.0003, 0.0001, 0.25f, rng);
            AddMode(x, sr, 0.0, 3300, 0.0010, 0.25f, 0.0);
            AddNoiseBurst(x, sr, 0.006, 0.0005, 0.00015, 0.6f, rng);
            AddMode(x, sr, 0.006, 2450, 0.0035, 0.55f, 0.7);
            AddMode(x, sr, 0.006, 4100, 0.0018, 0.30f, 1.9);
            AddMode(x, sr, 0.006, 6900, 0.0009, 0.15f, 0.4);
            AddMode(x, sr, 0.006, 640, 0.012, 0.22f, 0.0);    // box
            AddMode(x, sr, 0.006, 1520, 0.020, 0.06f, 0.0);   // balance ring
            return Bandpass(x, sr, 250, 10000);
        }

        // Eyepiece seating: rubber cup meeting the brow, a dull low thump with a muffled contact. 160 ms.
        static float[] Seat(int sr)
        {
            var x = new float[Samples(sr, 0.16)];
            var rng = new Random(303);
            var n = new float[x.Length];
            AddNoiseBurst(n, sr, 0.0, 0.025, 0.004, 0.8f, rng);
            n = Lowpass(n, sr, 700);
            for (int i = 0; i < x.Length; i++) x[i] += n[i];
            AddMode(x, sr, 0.002, 120, 0.035, 0.9f, 0.0);
            AddMode(x, sr, 0.002, 230, 0.020, 0.35f, 0.0);
            return Bandpass(x, sr, 50, 3000);
        }

        // Marked sight: a soft, warm bell-like tone (A4 with a quiet octave and a quieter twelfth), gentle attack,
        // 0.5 s.
        static float[] Mark(int sr)
        {
            int len = Samples(sr, 0.5);
            var x = new float[len];
            for (int i = 0; i < len; i++)
            {
                double t = i / (double)sr;
                double attack = 1.0 - Math.Exp(-t / 0.006);
                double env = attack * Math.Exp(-t / 0.16);
                x[i] = (float)(env * (Math.Sin(2 * Math.PI * 440 * t) + 0.28 * Math.Sin(2 * Math.PI * 880 * t + 0.4) * Math.Exp(-t / 0.08)
                                      + 0.10 * Math.Sin(2 * Math.PI * 1320 * t + 1.1) * Math.Exp(-t / 0.05)));
            }
            return x;
        }

        // Lever thrown: a short sliding scrape between a soft start click and a firm stop clack. 140 ms.
        static float[] Lever(int sr)
        {
            var x = new float[Samples(sr, 0.14)];
            var rng = new Random(505);
            AddNoiseBurst(x, sr, 0.0, 0.0006, 0.0002, 0.3f, rng);
            AddMode(x, sr, 0.0, 1800, 0.002, 0.25f, 0.0);
            var scrape = new float[x.Length];
            AddNoiseBurst(scrape, sr, 0.004, 0.05, 0.015, 0.12f, rng);
            scrape = Bandpass(scrape, sr, 900, 3500);
            for (int i = 0; i < x.Length; i++) x[i] += scrape[i];
            AddNoiseBurst(x, sr, 0.06, 0.0008, 0.0002, 0.7f, rng);
            AddMode(x, sr, 0.06, 1350, 0.006, 0.6f, 0.2);
            AddMode(x, sr, 0.06, 2900, 0.003, 0.3f, 0.9);
            AddMode(x, sr, 0.06, 420, 0.015, 0.3f, 0.0);
            return Bandpass(x, sr, 120, 9000);
        }

        // Grab: fingers closing on brass and wood, a soft mid-band rustle and a faint knock. 80 ms.
        static float[] Grab(int sr)
        {
            var x = new float[Samples(sr, 0.08)];
            var rng = new Random(606);
            AddNoiseBurst(x, sr, 0.0, 0.03, 0.006, 0.5f, rng);
            x = Bandpass(x, sr, 400, 2200);
            AddMode(x, sr, 0.004, 520, 0.010, 0.35f, 0.0);
            return x;
        }

        // Release: the object settling into its cradle, a soft low knock on felt. 110 ms.
        static float[] Release(int sr)
        {
            var x = new float[Samples(sr, 0.11)];
            var rng = new Random(707);
            AddNoiseBurst(x, sr, 0.0, 0.012, 0.003, 0.4f, rng);
            x = Lowpass(x, sr, 1500);
            AddMode(x, sr, 0.0, 190, 0.025, 0.7f, 0.0);
            AddMode(x, sr, 0.0, 410, 0.012, 0.25f, 0.0);
            return Bandpass(x, sr, 60, 4000);
        }

        // Shade flip: hinge click then the small glass shade's inharmonic ring. 90 ms.
        static float[] ShadeFlip(int sr)
        {
            var x = new float[Samples(sr, 0.09)];
            var rng = new Random(808);
            AddNoiseBurst(x, sr, 0.0, 0.0006, 0.0002, 0.5f, rng);
            AddMode(x, sr, 0.0, 2100, 0.003, 0.45f, 0.0);
            AddMode(x, sr, 0.0015, 3870, 0.020, 0.22f, 0.3);
            AddMode(x, sr, 0.0015, 5930, 0.012, 0.14f, 1.2);
            AddMode(x, sr, 0.0015, 8210, 0.007, 0.07f, 2.0);
            return Bandpass(x, sr, 300, 11000);
        }

        // Wheel notch: a duller, lower click than the detent (knurled brass wheel on a spring pawl). 20 ms.
        static float[] WheelClick(int sr)
        {
            var x = new float[Samples(sr, 0.02)];
            var rng = new Random(909);
            AddNoiseBurst(x, sr, 0.0, 0.0006, 0.0002, 0.4f, rng);
            AddMode(x, sr, 0.0002, 1650, 0.0025, 0.6f, 0.0);
            AddMode(x, sr, 0.0002, 3100, 0.0012, 0.25f, 0.8);
            AddMode(x, sr, 0.0003, 700, 0.004, 0.25f, 0.0);
            return Bandpass(x, sr, 200, 8000);
        }

        // ------------------------------------------------------------------ water loop

        // Water against the hull: low-passed noise whose level rises and falls with a slow slosh (periods that divide
        // the loop), soft slaps as wavelets meet the hull, and a faint fizz on the crests. Everything is built and
        // filtered circularly, so the loop is seamless.
        static float[] Water(int sr)
        {
            int n = Samples(sr, WaterLoopSeconds);
            var rng = new Random(4242);
            var white = new float[n];
            for (int i = 0; i < n; i++) white[i] = (float)(rng.NextDouble() * 2.0 - 1.0);

            // Slosh envelope: integer cycles per loop.
            var slosh = new float[n];
            for (int i = 0; i < n; i++)
            {
                double ph = 2 * Math.PI * i / n;
                double s = 0.45 * Math.Sin(2 * ph + 0.3) + 0.30 * Math.Sin(3 * ph + 1.7) + 0.18 * Math.Sin(5 * ph + 4.1) + 0.10 * Math.Sin(7 * ph + 2.2);
                slosh[i] = (float)(0.5 + 0.5 * Math.Tanh(1.6 * s));
            }

            var wash = CircularLowpass2(CircularHighpass(white, sr, 70), sr, 420);
            var hiss = CircularBandpass(white, sr, 1400, 3200);
            var x = new float[n];
            for (int i = 0; i < n; i++)
            {
                float s = slosh[i];
                float crest = slosh[(i + n / 7) % n];
                x[i] = wash[i] * (0.35f + 0.65f * s) + hiss[i] * 0.06f * crest * crest;
            }

            // Slaps: band-passed noise bursts at irregular times, wrapped around the loop.
            var slapNoise = new float[n];
            double t = 0.15;
            while (t < WaterLoopSeconds)
            {
                double dur = 0.12 + rng.NextDouble() * 0.12;
                double amp = 0.35 + rng.NextDouble() * 0.45;
                int start = (int)(t * sr);
                int len = Samples(sr, dur);
                for (int i = 0; i < len; i++)
                {
                    double tt = i / (double)sr;
                    double env = (1 - Math.Exp(-tt / 0.012)) * Math.Exp(-tt / (dur * 0.35));
                    slapNoise[(start + i) % n] += (float)(env * amp * (rng.NextDouble() * 2.0 - 1.0));
                }
                t += 0.55 + rng.NextDouble() * 1.1;
            }
            var slaps = CircularBandpass(slapNoise, sr, 180, 900);
            for (int i = 0; i < n; i++) x[i] += slaps[i] * 0.9f;

            x = CircularHighpass(x, sr, 30);
            RemoveMean(x);
            Normalise(x, PeakLevel);
            return x;
        }

        // ------------------------------------------------------------------ building blocks

        static int Samples(int sr, double seconds) => Math.Max(1, (int)Math.Round(seconds * sr));

        // Exponentially decaying sine starting at t0.
        static void AddMode(float[] x, int sr, double t0, double freq, double tau, float amp, double phase)
        {
            int start = (int)(t0 * sr);
            for (int i = start; i < x.Length; i++)
            {
                double t = (i - start) / (double)sr;
                double e = Math.Exp(-t / tau);
                if (e < 1e-5) break;
                x[i] += (float)(amp * e * Math.Sin(2 * Math.PI * freq * t + phase));
            }
        }

        // White noise with a raised attack and exponential decay.
        static void AddNoiseBurst(float[] x, int sr, double t0, double tau, double attack, float amp, Random rng)
        {
            int start = (int)(t0 * sr);
            for (int i = start; i < x.Length; i++)
            {
                double t = (i - start) / (double)sr;
                double e = (1 - Math.Exp(-t / Math.Max(attack, 1e-6))) * Math.Exp(-t / tau);
                if (t > attack * 4 && e < 1e-5) break;
                x[i] += (float)(amp * e * (rng.NextDouble() * 2.0 - 1.0));
            }
        }

        // DC removal, 0.5 ms fade in, 3 ms fade out to exact zero, peak normalisation.
        static float[] Finish(float[] x, int sr)
        {
            x = Highpass(x, sr, 25);
            RemoveMean(x);
            int fin = Math.Min(x.Length / 4, Samples(sr, 0.0005));
            int fout = Math.Min(x.Length / 3, Samples(sr, 0.003));
            for (int i = 0; i < fin; i++) x[i] *= (float)(0.5 - 0.5 * Math.Cos(Math.PI * i / fin));
            for (int i = 0; i < fout; i++) x[x.Length - 1 - i] *= (float)(0.5 - 0.5 * Math.Cos(Math.PI * i / fout));
            x[0] = 0f;
            x[x.Length - 1] = 0f;
            RemoveMeanWindowed(x);
            Normalise(x, PeakLevel);
            return x;
        }

        // Removes the mean with a Hann-shaped correction, so the ends stay exactly zero.
        static void RemoveMeanWindowed(float[] x)
        {
            int n = x.Length;
            if (n < 3) return;
            double m = 0, wsum = 0;
            foreach (var v in x) m += v;
            var w = new double[n];
            for (int i = 0; i < n; i++) { w[i] = 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (n - 1)); wsum += w[i]; }
            for (int i = 0; i < n; i++) x[i] -= (float)(m * w[i] / wsum);
        }

        static void RemoveMean(float[] x)
        {
            double m = 0;
            foreach (var v in x) m += v;
            m /= x.Length;
            for (int i = 0; i < x.Length; i++) x[i] -= (float)m;
        }

        static void Normalise(float[] x, float peak)
        {
            float p = 0f;
            foreach (var v in x) p = Math.Max(p, Math.Abs(v));
            if (p <= 0f) return;
            float g = peak / p;
            for (int i = 0; i < x.Length; i++) x[i] *= g;
        }

        // RBJ biquad.
        struct Biquad
        {
            double b0, b1, b2, a1, a2, z1, z2;

            public static Biquad LowPass(int sr, double f, double q) => Make(sr, f, q, 0);
            public static Biquad HighPass(int sr, double f, double q) => Make(sr, f, q, 1);

            static Biquad Make(int sr, double f, double q, int kind)
            {
                double w = 2 * Math.PI * Math.Min(f, sr * 0.45) / sr, cw = Math.Cos(w), alpha = Math.Sin(w) / (2 * q);
                double a0 = 1 + alpha;
                var b = new Biquad();
                if (kind == 0) { b.b0 = (1 - cw) / 2; b.b1 = 1 - cw; b.b2 = (1 - cw) / 2; }
                else { b.b0 = (1 + cw) / 2; b.b1 = -(1 + cw); b.b2 = (1 + cw) / 2; }
                b.a1 = -2 * cw; b.a2 = 1 - alpha;
                b.b0 /= a0; b.b1 /= a0; b.b2 /= a0; b.a1 /= a0; b.a2 /= a0;
                return b;
            }

            public float Process(float x)
            {
                double y = b0 * x + z1;
                z1 = b1 * x - a1 * y + z2;
                z2 = b2 * x - a2 * y;
                return (float)y;
            }
        }

        const double Butterworth = 0.70710678;

        static float[] Run(float[] x, Biquad f)
        {
            var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++) y[i] = f.Process(x[i]);
            return y;
        }

        static float[] Lowpass(float[] x, int sr, double f) => Run(x, Biquad.LowPass(sr, f, Butterworth));
        static float[] Highpass(float[] x, int sr, double f) => Run(x, Biquad.HighPass(sr, f, Butterworth));
        static float[] Bandpass(float[] x, int sr, double lo, double hi) => Lowpass(Highpass(x, sr, lo), sr, hi);

        // Periodic signals: run the filter over one period to reach its steady state, then again to keep.
        static float[] RunCircular(float[] x, Biquad f)
        {
            for (int i = 0; i < x.Length; i++) f.Process(x[i]);
            return Run(x, f);
        }

        static float[] CircularLowpass2(float[] x, int sr, double f) =>
            RunCircular(RunCircular(x, Biquad.LowPass(sr, f, Butterworth)), Biquad.LowPass(sr, f, Butterworth));
        static float[] CircularHighpass(float[] x, int sr, double f) => RunCircular(x, Biquad.HighPass(sr, f, Butterworth));
        static float[] CircularBandpass(float[] x, int sr, double lo, double hi) =>
            RunCircular(RunCircular(x, Biquad.HighPass(sr, lo, Butterworth)), Biquad.LowPass(sr, hi, Butterworth));
    }
}
