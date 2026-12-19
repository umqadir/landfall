using System;
using System.Collections.Generic;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Synthetic sights computed from Core for screenshots and tests (debug key slips.demo=N): navigational stars more
    /// than 15° up at the true position, each "observed" by a perfect observer (Corrections.SimulateHs, read to 0.1′)
    /// with height of eye 3.6 m and index error +1.5′, reduced by Corrections.Reduce and worked at a DR a few miles off
    /// with SightReduction and PositionFix.ComputeLop. With N ≥ 4 the last sight is the Moon (or the Sun) when it is up,
    /// otherwise the Sun at the nearest time it is, so the SD and PA lines are filled.
    /// </summary>
    public static class SlipDemo
    {
        public const double DefaultLatDeg = 40.0, DefaultLonDeg = -40.0;
        public static readonly DateTime DefaultUtc = new DateTime(2026, 11, 23, 21, 30, 0, DateTimeKind.Utc);
        public const double HeightOfEyeM = 3.6, IndexErrorArcmin = 1.5;
        /// <summary>DR offset from the true position, arcminutes of latitude and of longitude.</summary>
        public const double DrOffsetLatArcmin = 4.0, DrOffsetLonArcmin = -6.0;
        public const double MinAltitudeDeg = 15.0, MaxAltitudeDeg = 75.0;
        public const int SecondsBetweenSights = 134;

        /// <summary>Index colours for the demo (the owner of the sights assigns the real ones).</summary>
        public static readonly Color[] Colours =
        {
            new Color(0.78f, 0.24f, 0.19f), new Color(0.18f, 0.42f, 0.72f), new Color(0.20f, 0.56f, 0.33f),
            new Color(0.86f, 0.58f, 0.12f), new Color(0.52f, 0.30f, 0.66f),
        };

        /// <summary>One worked demo sight with the Core quantities behind each line of the slip.</summary>
        public struct Sight
        {
            public string Name;
            public int StarIndex;          // -1 for a body
            public NavBody Body;
            public DateTime Utc;
            public double Ut;
            public SextantSight Sextant;   // with Hs set
            public SightBreakdown Breakdown;
            public double TrueHoDeg;       // geocentric observed altitude at the true position
            public double GhaDeg, DecDeg, LhaDeg, HcDeg, ZnDeg, InterceptNm;
            public double DrLatDeg, DrLonDeg;
            public bool ShowSemiDiameter, ShowParallax;
        }

        /// <summary>Works <paramref name="count"/> sights (1..5) for an observer at (lat, lon east+) from <paramref name="utc"/>.</summary>
        public static Sight[] Compute(int count, DateTime utc, double latDeg, double lonDeg)
        {
            count = Math.Max(1, Math.Min(5, count));
            double drLat = latDeg + DrOffsetLatArcmin / 60.0;
            double drLon = lonDeg + DrOffsetLonArcmin / 60.0;
            double ut0 = UtTime.FromDateTime(utc);

            NavBody body = NavBody.Sun;
            DateTime bodyUtc = utc;
            bool withBody = count >= 4;
            if (withBody)
            {
                if (BodyAltitude(NavBody.Moon, ut0, latDeg, lonDeg) >= MinAltitudeDeg) body = NavBody.Moon;
                else if (BodyAltitude(NavBody.Sun, ut0, latDeg, lonDeg) >= MinAltitudeDeg) body = NavBody.Sun;
                else bodyUtc = NearestSunUp(utc, latDeg, lonDeg);
            }

            var stars = PickStars(count - (withBody ? 1 : 0), ut0, latDeg, lonDeg);
            var sights = new Sight[stars.Count + (withBody ? 1 : 0)];
            for (int k = 0; k < stars.Count; k++)
                sights[k] = Work(stars[k], NavBody.Sun, utc.AddSeconds(k * SecondsBetweenSights), latDeg, lonDeg, drLat, drLon);
            if (withBody)
            {
                var t = bodyUtc == utc ? utc.AddSeconds(stars.Count * SecondsBetweenSights) : bodyUtc;
                sights[stars.Count] = Work(-1, body, t, latDeg, lonDeg, drLat, drLon);
            }
            return sights;
        }

        /// <summary>The slip lines for a worked sight, formatted through DeskFormat and SlipFormat, every correction
        /// printed with the sign Core applies it with.</summary>
        public static SlipContent ToContent(in Sight s, Color colour)
        {
            var b = s.Breakdown;
            return new SlipContent
            {
                Body = s.Name,
                Limb = s.ShowSemiDiameter ? s.Sextant.Limb : Limb.Center,
                Time = SlipFormat.Time(s.Utc),
                Colour = colour,
                Hs = DeskFormat.Angle(b.Hs),
                IndexError = DeskFormat.Arcmin(b.IndexCorrectionArcmin),
                Dip = DeskFormat.Arcmin(b.DipArcmin),
                Ha = DeskFormat.Angle(b.Ha),
                Refraction = DeskFormat.Arcmin(b.RefractionArcmin),
                SemiDiameter = s.ShowSemiDiameter ? DeskFormat.Arcmin(b.SemiDiameterArcmin) : null,
                Parallax = s.ShowParallax ? DeskFormat.Arcmin(b.ParallaxArcmin) : null,
                Ho = DeskFormat.Angle(b.Ho),
                Gha = SlipFormat.HourAngle(s.GhaDeg),
                Dec = SlipFormat.Declination(s.DecDeg),
                Lha = SlipFormat.HourAngle(s.LhaDeg),
                Hc = DeskFormat.Angle(s.HcDeg),
                Zn = DeskFormat.Azimuth(s.ZnDeg),
                Intercept = SlipFormat.Intercept(s.InterceptNm),
                ShowSemiDiameter = s.ShowSemiDiameter,
                ShowParallax = s.ShowParallax,
            };
        }

        static Sight Work(int star, NavBody body, DateTime utc, double lat, double lon, double drLat, double drLon)
        {
            double ut = UtTime.FromDateTime(utc);
            double gha, dec, hp = 0, sd = 0;
            string name;
            if (star >= 0)
            {
                Almanac.Star(star, ut, out double sha, out dec);
                gha = Angles.Norm360(Almanac.GhaAries(ut) + sha);
                name = NavStars.Names[star];
            }
            else
            {
                var a = Almanac.Body(body, ut);
                gha = a.Gha; dec = a.Dec; hp = a.HpArcmin; sd = a.SdArcmin;
                name = body.ToString();
            }

            SightReduction.HcZn(lat, dec, SightReduction.Lha(gha, lon), out double trueHo, out double trueZn);
            SextantSight sextant;
            bool showSd = false, showPa = false;
            if (star >= 0) sextant = SextantSight.Star(0.0, IndexErrorArcmin, HeightOfEyeM);
            else if (body == NavBody.Moon)
            {
                sextant = SextantSight.Moon(0.0, IndexErrorArcmin, HeightOfEyeM, Limb.Lower, hp, lat, trueZn);
                showSd = showPa = true;
            }
            else if (body == NavBody.Sun)
            {
                sextant = SextantSight.Sun(0.0, IndexErrorArcmin, HeightOfEyeM, Limb.Lower, sd);
                showSd = showPa = true;
            }
            else
            {
                sextant = SextantSight.Planet(0.0, IndexErrorArcmin, HeightOfEyeM, hp);
                showPa = body == NavBody.Venus || body == NavBody.Mars;
            }

            // The reading a perfect observer would set, read off the drum to 0.1′ as a navigator reads it.
            double hs = Corrections.SimulateHs(sextant, trueHo);
            hs = Math.Round(hs * 600.0, MidpointRounding.AwayFromZero) / 600.0;
            sextant = sextant.WithHs(hs);
            var breakdown = Corrections.Reduce(sextant);

            var lop = PositionFix.ComputeLop(new Core.Sight(ut, gha, dec, breakdown.Ho), drLat, drLon);
            return new Sight
            {
                Name = name, StarIndex = star, Body = body, Utc = utc, Ut = ut,
                Sextant = sextant, Breakdown = breakdown, TrueHoDeg = trueHo,
                GhaDeg = gha, DecDeg = dec, LhaDeg = SightReduction.Lha(gha, drLon),
                HcDeg = lop.HcDeg, ZnDeg = lop.ZnDeg, InterceptNm = lop.InterceptNm,
                DrLatDeg = drLat, DrLonDeg = drLon,
                ShowSemiDiameter = showSd, ShowParallax = showPa,
            };
        }

        /// <summary>Navigational stars between <see cref="MinAltitudeDeg"/> and <see cref="MaxAltitudeDeg"/> at (lat, lon east+):
        /// brightest first, each next star as far in azimuth from those taken as the spread allows.</summary>
        public static List<int> PickStars(int count, double ut, double lat, double lon)
        {
            double ghaAries = Almanac.GhaAries(ut);
            var candidates = new List<(int index, double mag, double zn)>();
            for (int i = 0; i < NavStars.Count; i++)
            {
                Almanac.Star(i, ut, out double sha, out double dec);
                SightReduction.HcZn(lat, dec, SightReduction.Lha(Angles.Norm360(ghaAries + sha), lon), out double hc, out double zn);
                if (hc >= MinAltitudeDeg && hc <= MaxAltitudeDeg) candidates.Add((i, NavStars.All[i].Vmag, zn));
            }
            candidates.Sort((a, b) => a.mag.CompareTo(b.mag));

            var picked = new List<int>();
            var pickedZn = new List<double>();
            for (double sep = 0.75 * 360.0 / Math.Max(1, count); picked.Count < count && sep >= 0.0; sep -= 10.0)
            {
                foreach (var c in candidates)
                {
                    if (picked.Count >= count) break;
                    if (picked.Contains(c.index)) continue;
                    bool spread = true;
                    foreach (var z in pickedZn)
                        if (Math.Abs(Angles.Norm180(c.zn - z)) < sep) { spread = false; break; }
                    if (!spread) continue;
                    picked.Add(c.index);
                    pickedZn.Add(c.zn);
                }
            }
            return picked;
        }

        static double BodyAltitude(NavBody body, double ut, double lat, double lon)
        {
            var a = Almanac.Body(body, ut);
            SightReduction.HcZn(lat, a.Dec, SightReduction.Lha(a.Gha, lon), out double hc, out _);
            return hc;
        }

        static DateTime NearestSunUp(DateTime utc, double lat, double lon)
        {
            for (int step = 1; step <= 72; step++)
            for (int sign = -1; sign <= 1; sign += 2)
            {
                var t = utc.AddMinutes(sign * step * 10);
                if (BodyAltitude(NavBody.Sun, UtTime.FromDateTime(t), lat, lon) >= MinAltitudeDeg + 5.0) return t;
            }
            return utc;
        }
    }
}
