using System;
using System.Collections.Generic;
using System.Globalization;

namespace Landfall.Core
{
    /// <summary>One star of the bright-star asset (Yale BSC5, J2000 FK5 positions).</summary>
    public readonly struct BrightStar
    {
        /// <summary>Harvard Revised (HR) number.</summary>
        public readonly int Hr;

        /// <summary>Henry Draper number (0 if none).</summary>
        public readonly int Hd;

        /// <summary>Flamsteed number and Bayer letter with constellation, as in BSC5 (may be empty).</summary>
        public readonly string Name;

        /// <summary>Right ascension J2000, epoch J2000, degrees.</summary>
        public readonly double RaDeg;

        /// <summary>Declination J2000, epoch J2000, degrees.</summary>
        public readonly double DecDeg;

        /// <summary>Proper motion in right ascension times cos(dec), arcsec per year.</summary>
        public readonly double PmRaCosDecArcsecYr;

        /// <summary>Proper motion in declination, arcsec per year.</summary>
        public readonly double PmDecArcsecYr;

        /// <summary>Johnson V magnitude.</summary>
        public readonly double Vmag;

        /// <summary>Johnson B−V, magnitudes; NaN where BSC5 gives none.</summary>
        public readonly double BV;

        /// <summary>Creates an entry.</summary>
        public BrightStar(int hr, int hd, string name, double raDeg, double decDeg,
            double pmRaCosDecArcsecYr, double pmDecArcsecYr, double vmag, double bv)
        {
            Hr = hr;
            Hd = hd;
            Name = name;
            RaDeg = raDeg;
            DecDeg = decDeg;
            PmRaCosDecArcsecYr = pmRaCosDecArcsecYr;
            PmDecArcsecYr = pmDecArcsecYr;
            Vmag = vmag;
            BV = bv;
        }

        /// <summary>The same star as catalog astrometry (epoch J2000, no parallax or radial velocity).</summary>
        public StarAstrometry ToAstrometry() => new StarAstrometry(0, Hd, RaDeg, DecDeg, 2000.0,
            PmRaCosDecArcsecYr * 1000.0, PmDecArcsecYr * 1000.0, 0.0, 0.0, Vmag, BV);
    }

    /// <summary>Parses the bright-star text asset (Assets/Landfall/Data/bright_stars.txt).</summary>
    public static class BrightStarCatalog
    {
        /// <summary>
        /// Parses the asset's content. Tab-separated columns: HR, HD, name, RA (deg), Dec (deg), pmRA·cos(dec)
        /// (″/yr), pmDec (″/yr), V, B−V (empty when unknown). Lines starting with '#' and blank lines are skipped.
        /// </summary>
        public static BrightStar[] Parse(string text)
        {
            var list = new List<BrightStar>(9200);
            int lineNo = 0;
            int pos = 0;
            while (pos < text.Length)
            {
                int end = text.IndexOf('\n', pos);
                if (end < 0) end = text.Length;
                string line = text.Substring(pos, end - pos).TrimEnd('\r');
                pos = end + 1;
                lineNo++;
                if (line.Length == 0 || line[0] == '#') continue;
                string[] f = line.Split('\t');
                if (f.Length != 9)
                    throw new FormatException("bright_stars line " + lineNo + ": expected 9 tab-separated fields, got " + f.Length);
                list.Add(new BrightStar(
                    int.Parse(f[0], CultureInfo.InvariantCulture),
                    f[1].Length == 0 ? 0 : int.Parse(f[1], CultureInfo.InvariantCulture),
                    f[2],
                    D(f[3]), D(f[4]), D(f[5]), D(f[6]), D(f[7]),
                    f[8].Length == 0 ? double.NaN : D(f[8])));
            }
            return list.ToArray();
        }

        static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
    }
}
