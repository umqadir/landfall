using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>
    /// SELF-CONSISTENCY, no reference numbers: the game loop in miniature. A true position and time (fixed seed, both
    /// hemispheres, 2000-2040) → the sky drawn by Sky (rigorous topocentric place, refraction for the air on deck, Sun and
    /// Moon limbs refracted on their own, sea horizon at the Almanac dip 1.76′√h) → the reading a perfect sextant
    /// gives (no alignment error, with index error) → a navigator's reduction (Corrections.Reduce with the Almanac's HP/SD,
    /// Almanac GHA/Dec at the chronometer time, least-squares fix from a DR 30-60 nm off). The distance from the fix to the
    /// true position is the accuracy floor of the game: the error a perfect player still sees.
    /// </summary>
    public class SimulatedVoyageTests
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static string F(double v, string fmt = "F4") => v.ToString(fmt, Inv);

        /// <summary>Game sea-horizon dip, arcminutes: the renderer's 1.76′√h, not the reduction's 0.0293°√h.</summary>
        static double GameDipArcmin(double heightM) => 1.76 * Math.Sqrt(heightM);

        sealed class Scenario
        {
            public double Lat, Lon, HeightM, TempC, PressureHpa, IeArcmin;
            public Observer Observer => new Observer(Lat, Lon, HeightM, TempC, PressureHpa);
        }

        static Scenario NewScenario(Random rng) => new Scenario
        {
            Lat = -60.0 + 120.0 * rng.NextDouble(),
            Lon = -180.0 + 360.0 * rng.NextDouble(),
            HeightM = 2.0 + 4.0 * rng.NextDouble(),          // deck plus a standing or crouching player
            TempC = -5.0 + 35.0 * rng.NextDouble(),
            PressureHpa = 990.0 + 40.0 * rng.NextDouble(),
            IeArcmin = -3.0 + 6.0 * rng.NextDouble(),
        };

        static double RandomUt(Random rng) => UtTime.FromCalendar(2000, 1, 1, 0, 0, 0) + rng.NextDouble() * 40.0 * 365.25;

        static double DistanceNm(double lat1, double lon1, double lat2, double lon2) =>
            60.0 * Angles.Acosd(Vec3d.Dot(EqualAltitudeCircle.ToVector(lat1, lon1), EqualAltitudeCircle.ToVector(lat2, lon2)));

        static void Dr(Random rng, double lat, double lon, out double drLat, out double drLon) =>
            EqualAltitudeCircle.Destination(lat, lon, 360.0 * rng.NextDouble(), (30.0 + 30.0 * rng.NextDouble()) / 60.0, out drLat, out drLon);

        /// <summary>What a perfect sextant reads: the limb's true altitude, refracted, above the game horizon, plus IE.</summary>
        static double PerfectHs(in Horizontal h, Limb limb, Scenario s)
        {
            double sd = limb == Limb.Lower ? -h.SemiDiameterArcmin : limb == Limb.Upper ? h.SemiDiameterArcmin : 0.0;
            double app = Corrections.ApparentFromTrueAltitude(h.AltTrue + sd / 60.0, s.TempC, s.PressureHpa);
            return app + (GameDipArcmin(s.HeightM) + s.IeArcmin) / 60.0;
        }

        /// <summary>The navigator's sight: Almanac GHA/Dec at the chronometer time, Corrections.Reduce for Ho.</summary>
        static Sight Reduce(int star, NavBody body, Limb limb, double hs, double chronoUt, Scenario s, double drLat, double drLon)
        {
            double gha, dec;
            SextantSight ss;
            if (star >= 0)
            {
                Almanac.Star(star, chronoUt, out double sha, out dec);
                gha = Angles.Norm360(Almanac.GhaAries(chronoUt) + sha);
                ss = SextantSight.Star(hs, s.IeArcmin, s.HeightM, s.TempC, s.PressureHpa);
            }
            else
            {
                BodyAlmanac b = Almanac.Body(body, chronoUt);
                gha = b.Gha; dec = b.Dec;
                if (body == NavBody.Sun) ss = SextantSight.Sun(hs, s.IeArcmin, s.HeightM, limb, b.SdArcmin, s.TempC, s.PressureHpa);
                else if (body == NavBody.Moon)
                {
                    // OB needs latitude and azimuth: the navigator uses the DR and the Zn computed there.
                    SightReduction.HcZn(drLat, dec, SightReduction.Lha(gha, drLon), out _, out double zn);
                    ss = SextantSight.Moon(hs, s.IeArcmin, s.HeightM, limb, b.HpArcmin, drLat, zn, s.TempC, s.PressureHpa);
                }
                else ss = SextantSight.Planet(hs, s.IeArcmin, s.HeightM, b.HpArcmin, s.TempC, s.PressureHpa);
            }
            return new Sight(chronoUt, gha, dec, Corrections.Reduce(ss).Ho);
        }

        /// <summary>First time from ut0 (5-min steps, 2 days) with the Sun's centre between -10° and -7° (nautical twilight).</summary>
        static bool FindTwilight(Scenario s, double ut0, SkySnapshot frame, out double ut)
        {
            for (int k = 0; k < 576; k++)
            {
                ut = ut0 + k * 5.0 / 1440.0;
                double alt = Sky.SunAltitude(ut, s.Observer);
                if (alt <= -7.0 && alt >= -10.0) { frame.Update(ut, s.Observer); return true; }
            }
            ut = 0.0;
            return false;
        }

        static double AzGap(double a, double b)
        {
            double d = Math.Abs(Angles.Norm180(a - b));
            return Math.Min(d, 180.0 - d); // LOPs 180° apart are parallel
        }

        /// <summary>Up to `want` navigational stars 15-70° high, the brightest first, then greedily spread in azimuth.</summary>
        static List<int> PickStars(SkySnapshot frame, int want, List<double> takenAz)
        {
            var cand = new List<int>();
            for (int i = 0; i < NavStars.Count; i++)
            {
                double a = frame.Star(i).AltApparent;
                if (a >= 15.0 && a <= 70.0) cand.Add(i);
            }
            var chosen = new List<int>();
            var az = new List<double>(takenAz);
            while (chosen.Count < want && cand.Count > 0)
            {
                int best = -1;
                double bestScore = -1.0;
                foreach (int i in cand)
                {
                    double zi = frame.Star(i).Azimuth;
                    double score = az.Count == 0 ? 10.0 - NavStars.All[i].Vmag : double.MaxValue;
                    foreach (double z in az) score = Math.Min(score, AzGap(zi, z));
                    if (score > bestScore) { bestScore = score; best = i; }
                }
                if (az.Count > 0 && bestScore < 25.0) break;
                chosen.Add(best);
                az.Add(frame.Star(best).Azimuth);
                cand.Remove(best);
            }
            return chosen;
        }

        sealed class Stats
        {
            public readonly List<double> Errors = new List<double>();
            public double Worst;
            public string WorstAt = "";
            public void Add(double e, string at) { Errors.Add(e); if (e > Worst) { Worst = e; WorstAt = at; } }
            public double Rms { get { double s = 0; foreach (double e in Errors) s += e * e; return Errors.Count > 0 ? Math.Sqrt(s / Errors.Count) : 0.0; } }
            public override string ToString() => "n=" + Errors.Count + " worst " + F(Worst) + " nm (" + WorstAt + "), rms " + F(Rms) + " nm";
        }

        // ================================================================ star fixes at twilight

        /// <summary>Star-only fix (and, when planets are up, a second fix with them). Returns false if no twilight.</summary>
        static bool StarFix(Random rng, Stats stars, Stats withPlanets, double clockErrorS, out double dLatArcmin, out double dLonArcmin)
        {
            dLatArcmin = dLonArcmin = 0.0;
            Scenario s = NewScenario(rng);
            var frame = new SkySnapshot();
            if (!FindTwilight(s, RandomUt(rng), frame, out double ut)) return false;
            List<int> picked = PickStars(frame, 4, new List<double>());
            if (picked.Count < 3) return false;
            Dr(rng, s.Lat, s.Lon, out double drLat, out double drLon);
            var sights = new Sight[8];
            int n = 0;
            for (int k = 0; k < picked.Count; k++)
            {
                double t = ut + k * 2.0 / 1440.0;            // one sight every 2 minutes, stationary observer
                Horizontal h = Sky.Star(picked[k], t, s.Observer);
                sights[n++] = Reduce(picked[k], NavBody.Sun, Limb.Center, PerfectHs(h, Limb.Center, s), t + clockErrorS / 86400.0, s, drLat, drLon);
            }
            FixResult f = PositionFix.LeastSquares(sights, n, drLat, drLon);
            string at = "lat " + F(s.Lat, "F1") + " " + UtTime.ToDateTime(ut).ToString("yyyy-MM-dd HH:mm", Inv);
            stars?.Add(DistanceNm(f.LatDeg, f.LonDeg, s.Lat, s.Lon), at);
            dLatArcmin = (f.LatDeg - s.Lat) * 60.0;
            dLonArcmin = Angles.Norm180(f.LonDeg - s.Lon) * 60.0;

            if (withPlanets != null)
            {
                int m = n;
                foreach (NavBody p in new[] { NavBody.Venus, NavBody.Mars, NavBody.Jupiter, NavBody.Saturn })
                {
                    Horizontal h = Sky.Body(p, ut, s.Observer);
                    if (h.AltApparent < 15.0 || h.AltApparent > 75.0) continue;
                    sights[m++] = Reduce(-1, p, Limb.Center, PerfectHs(h, Limb.Center, s), ut, s, drLat, drLon);
                }
                if (m > n)
                {
                    FixResult fp = PositionFix.LeastSquares(sights, m, drLat, drLon);
                    withPlanets.Add(DistanceNm(fp.LatDeg, fp.LonDeg, s.Lat, s.Lon), at + ", " + (m - n) + " planet(s)");
                }
            }
            return true;
        }

        // ================================================================ Moon at twilight

        static bool MoonFix(Random rng, Limb limb, Stats moon)
        {
            Scenario s = NewScenario(rng);
            var frame = new SkySnapshot();
            double ut0 = RandomUt(rng);
            for (int tries = 0; tries < 30; tries++, ut0 += 0.5)
            {
                if (!FindTwilight(s, ut0, frame, out double ut)) return false;
                Horizontal hm = frame.Body(NavBody.Moon);
                if (hm.AltApparent < 15.0 || hm.AltApparent > 70.0) continue;
                List<int> picked = PickStars(frame, 2, new List<double> { hm.Azimuth });
                if (picked.Count < 2) continue;
                Dr(rng, s.Lat, s.Lon, out double drLat, out double drLon);
                var sights = new Sight[3];
                sights[0] = Reduce(-1, NavBody.Moon, limb, PerfectHs(hm, limb, s), ut, s, drLat, drLon);
                for (int k = 0; k < 2; k++)
                {
                    double t = ut + (k + 1) * 2.0 / 1440.0;
                    Horizontal h = Sky.Star(picked[k], t, s.Observer);
                    sights[k + 1] = Reduce(picked[k], NavBody.Sun, Limb.Center, PerfectHs(h, Limb.Center, s), t, s, drLat, drLon);
                }
                FixResult f = PositionFix.LeastSquares(sights, 3, drLat, drLon);
                moon.Add(DistanceNm(f.LatDeg, f.LonDeg, s.Lat, s.Lon),
                    limb + " limb, Moon alt " + F(hm.AltApparent, "F1") + ", lat " + F(s.Lat, "F1") + " " + UtTime.ToDateTime(ut).ToString("yyyy-MM-dd HH:mm", Inv));
                return true;
            }
            return false;
        }

        // ================================================================ Sun running fix at 6 kn

        static bool SunRunningFix(Random rng, Stats sun, double speed)
        {
            Scenario s = NewScenario(rng);
            double course = 360.0 * rng.NextDouble();
            double ut0 = Math.Floor(RandomUt(rng) - 0.5) + 0.5 - s.Lon / 360.0; // about local midnight
            // Morning sight: first time after local midnight with the Sun 20° up; then +2.5 h and +5 h.
            double t1 = double.NaN;
            for (int k = 0; k < 288; k++)
            {
                double t = ut0 + k * 5.0 / 1440.0;
                if (Sky.SunAltitude(t, s.Observer) >= 20.0) { t1 = t; break; }
            }
            if (double.IsNaN(t1)) return false;
            double[] times = { t1, t1 + 2.5 / 24.0, t1 + 5.0 / 24.0 };
            var sights = new Sight[3];
            double tLat = s.Lat, tLon = s.Lon;
            for (int i = 0; i < 3; i++)
            {
                double run = speed * (times[i] - t1) * 24.0;
                Sailings.Advance(s.Lat, s.Lon, course, run, out tLat, out tLon); // the boat really sails a rhumb line
                var at = new Scenario { Lat = tLat, Lon = tLon, HeightM = s.HeightM, TempC = s.TempC, PressureHpa = s.PressureHpa, IeArcmin = s.IeArcmin };
                Horizontal h = Sky.Body(NavBody.Sun, times[i], at.Observer);
                if (h.AltApparent < 15.0 || h.AltApparent > 80.0) return false;
                sights[i] = Reduce(-1, NavBody.Sun, Limb.Lower, PerfectHs(h, Limb.Lower, s), times[i], s, tLat, tLon);
            }
            Dr(rng, tLat, tLon, out double drLat, out double drLon);
            FixResult f = PositionFix.LeastSquares(sights, 3, drLat, drLon, course, speed, times[2]);
            if (f.IllConditioned) return false;
            sun.Add(DistanceNm(f.LatDeg, f.LonDeg, tLat, tLon), "lat " + F(tLat, "F1") + " course " + F(course, "F0") + " "
                + UtTime.ToDateTime(t1).ToString("yyyy-MM-dd HH:mm", Inv));
            return true;
        }

        // ================================================================ tests

        [Test]
        public void FixErrorFloor()
        {
            var rng = new Random(424242);
            Stats stars = new Stats(), planets = new Stats(), moonLower = new Stats(), moonUpper = new Stats(), sun = new Stats(), sunStill = new Stats();
            int guard = 0;
            while (stars.Errors.Count < 150 && guard++ < 2000) StarFix(rng, stars, planets, 0.0, out _, out _);
            guard = 0;
            while (moonLower.Errors.Count < 60 && guard++ < 2000) MoonFix(rng, Limb.Lower, moonLower);
            guard = 0;
            while (moonUpper.Errors.Count < 60 && guard++ < 2000) MoonFix(rng, Limb.Upper, moonUpper);
            guard = 0;
            while (sun.Errors.Count < 100 && guard++ < 2000) SunRunningFix(rng, sun, 6.0);
            guard = 0;
            while (sunStill.Errors.Count < 50 && guard++ < 2000) SunRunningFix(rng, sunStill, 0.0);

            Console.WriteLine("SELF-CONSISTENCY (no reference values): fix from perfect sextant readings of the rendered sky vs true position.");
            Console.WriteLine("  stars only (3-4, twilight)     " + stars);
            Console.WriteLine("  stars + planets                " + planets);
            Console.WriteLine("  Moon lower limb + 2 stars      " + moonLower);
            Console.WriteLine("  Moon upper limb + 2 stars      " + moonUpper);
            Console.WriteLine("  Sun lower limb, running fix    " + sun + " (3 sights over 5 h at 6 kn)");
            Console.WriteLine("  Sun lower limb, stopped        " + sunStill + " (same, 0 kn)");
            // What dominates (measured by swapping one ingredient at a time, not asserted here):
            //  - stars: the game horizon is drawn at 1.76'√h but Reduce removes 0.0293°√h = 1.758'√h (Almanac
            //    procedures), a 0.005' bias at 6 m; with the same dip constant on both sides the star floor drops from about
            //    0.0095 nm to 0.0045 nm (the rest is diurnal aberration, ≤ 0.005', which the Almanac ignores);
            //  - Moon: the Almanac's PA = HP cos H + OB formula, up to 0.027' (SkyTests.RigorousGeometryVsAlmanacFormulas);
            //  - Sun running fix: PositionFix's dead reckoning (Almanac sec. 10: Long = L_F + t V sin T / cos B_F) against a
            //    boat that really sails a rhumb line; stopped, the same sights fix to ≤ 0.007 nm.
            Assert.That(stars.Errors.Count, Is.GreaterThanOrEqualTo(150));
            Assert.That(moonLower.Errors.Count + moonUpper.Errors.Count, Is.GreaterThanOrEqualTo(120));
            Assert.That(sun.Errors.Count, Is.GreaterThanOrEqualTo(100));
            Assert.That(stars.Worst, Is.LessThanOrEqualTo(0.05), "star fix floor, nm");
            Assert.That(planets.Worst, Is.LessThanOrEqualTo(0.05), "star+planet fix floor, nm");
            Assert.That(Math.Max(moonLower.Worst, moonUpper.Worst), Is.LessThanOrEqualTo(0.1), "Moon fix floor, nm");
            Assert.That(sun.Worst, Is.LessThanOrEqualTo(0.1), "Sun running fix floor, nm");
            Assert.That(sunStill.Worst, Is.LessThanOrEqualTo(0.05), "Sun fix floor (stopped), nm");
        }

        [Test]
        public void ChronometerErrorOfFourSecondsMovesTheFixOneMinuteOfLongitude()
        {
            // Beat 6: a clock 4 s fast puts every GHA 1' (stars: 1.0027') too far west-going, so the fix moves 1' west.
            Console.WriteLine("SELF-CONSISTENCY: star fix with the chronometer 4 s fast, minus the same fix with a correct clock.");
            double worstLon = 0.0, worstLat = 0.0;
            for (int i = 0; i < 20; i++)
            {
                var r1 = new Random(1000 + i);
                var r2 = new Random(1000 + i);
                if (!StarFix(r1, null, null, 0.0, out double lat0, out double lon0)) continue;
                StarFix(r2, null, null, 4.0, out double lat4, out double lon4);
                double expected = -4.0 * 15.0 * 1.00273790935 / 60.0; // arcmin; sidereal rate
                worstLon = Math.Max(worstLon, Math.Abs(lon4 - lon0 - expected));
                worstLat = Math.Max(worstLat, Math.Abs(lat4 - lat0));
                if (i < 3) Console.WriteLine("  shift: dLon " + F(lon4 - lon0) + "' (expected " + F(expected) + "'), dLat " + F(lat4 - lat0) + "'");
            }
            Console.WriteLine("  worst |dLon - expected| " + F(worstLon, "F5") + "', worst |dLat| " + F(worstLat, "F5") + "'");
            Assert.That(worstLon, Is.LessThan(0.001));
            Assert.That(worstLat, Is.LessThan(0.001));
        }
    }
}
