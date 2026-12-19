using System;
using System.Collections.Generic;
using System.Globalization;
using NUnit.Framework;

namespace Landfall.Core.Tests
{
    /// <summary>GHA Aries against the USNO Celestial Navigation Data service.</summary>
    public class AlmanacAriesTests
    {
        const double ToleranceArcmin = 1.0;

        static IEnumerable<object[]> UsnoRows()
        {
            foreach (string[] row in Tsv.ReadRows(FixturePath.Of("usno_gha_aries.tsv")))
                yield return new object[] { row[0], double.Parse(row[1], CultureInfo.InvariantCulture) };
        }

        static double ParseUt(string iso)
        {
            // yyyy-MM-ddTHH:mm:ssZ
            return UtTime.FromCalendar(
                int.Parse(iso.Substring(0, 4), CultureInfo.InvariantCulture),
                int.Parse(iso.Substring(5, 2), CultureInfo.InvariantCulture),
                int.Parse(iso.Substring(8, 2), CultureInfo.InvariantCulture),
                int.Parse(iso.Substring(11, 2), CultureInfo.InvariantCulture),
                int.Parse(iso.Substring(14, 2), CultureInfo.InvariantCulture),
                double.Parse(iso.Substring(17, 2), CultureInfo.InvariantCulture));
        }

        static double ErrorArcmin(string utcIso, double expectedDeg) =>
            Math.Abs(Angles.DegToArcmin(Angles.Norm180(Almanac.GhaAries(ParseUt(utcIso)) - expectedDeg)));

        [TestCaseSource(nameof(UsnoRows))]
        public void GhaAriesMatchesUsno(string utcIso, double expectedDeg)
        {
            double err = ErrorArcmin(utcIso, expectedDeg);
            Console.WriteLine("GHA Aries " + utcIso + " error " + err.ToString("F4", CultureInfo.InvariantCulture) + "'");
            Assert.That(err, Is.LessThanOrEqualTo(ToleranceArcmin));
        }

        [Test]
        public void GhaAriesWorstCase()
        {
            double worst = 0.0;
            string worstAt = "";
            int n = 0;
            foreach (object[] row in UsnoRows())
            {
                double err = ErrorArcmin((string)row[0], (double)row[1]);
                if (err >= worst) { worst = err; worstAt = (string)row[0]; }
                n++;
            }
            Console.WriteLine("GHA Aries worst error over " + n + " USNO cases: "
                + worst.ToString("F4", CultureInfo.InvariantCulture) + "' at " + worstAt);
            Assert.That(n, Is.GreaterThan(0));
            Assert.That(worst, Is.LessThanOrEqualTo(ToleranceArcmin));
        }
    }
}
