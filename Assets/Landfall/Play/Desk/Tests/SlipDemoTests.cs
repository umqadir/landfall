using System;
using System.Globalization;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;

namespace Landfall.Desk.Tests
{
    /// <summary>
    /// The demo slips are labelled and signed as Core works the sight: each printed line is Core's quantity through the
    /// desk formatter, corrections carry the sign Core applies, and the printed figures add up as a navigator would
    /// check them (to the 0.1′ of rounding). Nothing here re-derives navigation; it checks the slip against Core.
    /// </summary>
    public class SlipDemoTests
    {
        const double RoundingArcmin = 0.1 + 1e-9;

        [Test]
        public void DemoLinesAreCoresQuantitiesWithCoresSigns()
        {
            var sights = SlipDemo.Compute(4, SlipDemo.DefaultUtc, SlipDemo.DefaultLatDeg, SlipDemo.DefaultLonDeg);
            Assert.That(sights.Length, Is.EqualTo(4));
            bool sawBody = false;
            foreach (var s in sights)
            {
                var b = s.Breakdown;
                var c = SlipDemo.ToContent(s, SlipDemo.Colours[0]);
                string who = s.Name;

                // The breakdown is Core's reduction of the sextant reading on the slip.
                var again = Corrections.Reduce(s.Sextant);
                Assert.That(again.Ho, Is.EqualTo(b.Ho).Within(1e-12), who + " Ho");
                Assert.That(b.Hs, Is.EqualTo(s.Sextant.Hs), who + " Hs");

                // Signs: IE = +1.5′ (on the arc) is applied as −1.5′; dip and refraction are subtracted.
                Assert.That(b.IndexCorrectionArcmin, Is.EqualTo(-SlipDemo.IndexErrorArcmin), who + " IC = −IE");
                Assert.That(c.IndexError, Is.EqualTo("−1.5′"), who + " IC line");
                Assert.That(c.Dip, Does.StartWith("−"), who + " dip line");
                Assert.That(c.Refraction, Does.StartWith("−"), who + " R line");
                Assert.That(c.IndexError, Is.EqualTo(DeskFormat.Arcmin(b.IndexCorrectionArcmin)));
                Assert.That(c.Dip, Is.EqualTo(DeskFormat.Arcmin(b.DipArcmin)));
                Assert.That(c.Refraction, Is.EqualTo(DeskFormat.Arcmin(b.RefractionArcmin)));

                // Ha = Hs + IC + Dip and Ho = Ha + R + PA + SD as Core signs them, and as printed.
                Assert.That(b.Ha, Is.EqualTo(b.Hs + (b.IndexCorrectionArcmin + b.DipArcmin) / 60.0).Within(1e-12), who + " Ha");
                Assert.That(b.Ho, Is.EqualTo(b.Ha + (b.RefractionArcmin + b.ParallaxArcmin + b.SemiDiameterArcmin) / 60.0).Within(1e-12), who + " Ho");
                Assert.That(c.Ha, Is.EqualTo(DeskFormat.Angle(b.Ha)));
                Assert.That(c.Ho, Is.EqualTo(DeskFormat.Angle(b.Ho)));
                Assert.That(Arcmin(c.Ha), Is.EqualTo(Arcmin(c.Hs) + Arcmin(c.IndexError) + Arcmin(c.Dip)).Within(2 * RoundingArcmin), who + " printed Ha adds up");
                double printedHo = Arcmin(c.Ha) + Arcmin(c.Refraction)
                                   + (c.ShowParallax ? Arcmin(c.Parallax) : 0) + (c.ShowSemiDiameter ? Arcmin(c.SemiDiameter) : 0);
                Assert.That(Arcmin(c.Ho), Is.EqualTo(printedHo).Within(3 * RoundingArcmin), who + " printed Ho adds up");

                // A perfect observer: the reduced altitude is the true one, to the 0.1′ the reading was taken to.
                Assert.That((b.Ho - s.TrueHoDeg) * 60.0, Is.EqualTo(0).Within(0.1), who + " Ho vs truth");

                // Almanac and result lines are Core's, worked at the DR.
                var lop = PositionFix.ComputeLop(new Sight(s.Ut, s.GhaDeg, s.DecDeg, b.Ho), s.DrLatDeg, s.DrLonDeg);
                Assert.That(c.Lha, Is.EqualTo(SlipFormat.HourAngle(SightReduction.Lha(s.GhaDeg, s.DrLonDeg))));
                Assert.That(c.Hc, Is.EqualTo(DeskFormat.Angle(lop.HcDeg)));
                Assert.That(c.Zn, Is.EqualTo(DeskFormat.Azimuth(lop.ZnDeg)));
                Assert.That(c.Intercept, Is.EqualTo(SlipFormat.Intercept(lop.InterceptNm)));
                Assert.That(Arcmin(c.Ho) - Arcmin(c.Hc), Is.EqualTo(SignedIntercept(c.Intercept)).Within(2 * RoundingArcmin), who + " Int = Ho − Hc");

                if (s.StarIndex < 0)
                {
                    sawBody = true;
                    Assert.That(c.ShowSemiDiameter && c.ShowParallax, Is.True, who + " shows SD and PA");
                    Assert.That(c.SemiDiameter, Is.EqualTo(DeskFormat.Arcmin(b.SemiDiameterArcmin)));
                    Assert.That(b.SemiDiameterArcmin, Is.GreaterThan(0), who + " lower limb adds SD");
                    Assert.That(c.Parallax, Is.EqualTo(DeskFormat.Arcmin(b.ParallaxArcmin)));
                }
                else
                {
                    Assert.That(c.ShowSemiDiameter || c.ShowParallax, Is.False, who + " star has no SD or PA");
                    Assert.That(s.TrueHoDeg, Is.InRange(SlipDemo.MinAltitudeDeg, SlipDemo.MaxAltitudeDeg));
                }
            }
            Assert.That(sawBody, Is.True, "four sights include the Sun or Moon");
        }

        [Test]
        public void SlipFormats()
        {
            Assert.AreEqual("21:14:07", SlipFormat.Time(new DateTime(2026, 11, 23, 21, 14, 7, DateTimeKind.Utc)));
            Assert.AreEqual("045°12.4′", SlipFormat.HourAngle(45.0 + 12.4 / 60));
            Assert.AreEqual("38°47.1′ N", SlipFormat.Declination(38.0 + 47.1 / 60));
            Assert.AreEqual("8°03.0′ S", SlipFormat.Declination(-(8.0 + 3.0 / 60)));
            Assert.AreEqual("3.2 T", SlipFormat.Intercept(3.24));
            Assert.AreEqual("0.6 A", SlipFormat.Intercept(-0.55));
        }

        // Printed angle "41°23.6′" or correction "−2.9′" to arcminutes.
        static double Arcmin(string s)
        {
            s = s.Replace('−', '-').Replace("′", "");
            int deg = s.IndexOf('°');
            if (deg < 0) return double.Parse(s, CultureInfo.InvariantCulture);
            bool neg = s.StartsWith("-");
            double d = double.Parse(s.Substring(0, deg).TrimStart('-'), CultureInfo.InvariantCulture);
            double m = double.Parse(s.Substring(deg + 1), CultureInfo.InvariantCulture);
            return (neg ? -1 : 1) * (d * 60 + m);
        }

        static double SignedIntercept(string s) =>
            double.Parse(s.Substring(0, s.Length - 2), CultureInfo.InvariantCulture) * (s.EndsWith("A") ? -1 : 1);
    }
}
