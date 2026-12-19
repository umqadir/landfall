namespace Landfall.Core
{
    /// <summary>
    /// Catalog astrometry of one star: barycentric ICRS position at a catalog epoch, proper motion,
    /// parallax and radial velocity, plus V and B−V for display.
    /// </summary>
    public readonly struct StarAstrometry
    {
        /// <summary>Hipparcos number (0 if none).</summary>
        public readonly int Hip;

        /// <summary>Henry Draper number (0 if none); used to match catalogs.</summary>
        public readonly int Hd;

        /// <summary>Right ascension at the catalog epoch, ICRS, degrees.</summary>
        public readonly double RaDeg;

        /// <summary>Declination at the catalog epoch, ICRS, degrees.</summary>
        public readonly double DecDeg;

        /// <summary>Catalog epoch of the position as a Julian year (TT), e.g. 1991.25 for Hipparcos.</summary>
        public readonly double EpochJulianYear;

        /// <summary>Proper motion in right ascension times cos(dec), mas per Julian year.</summary>
        public readonly double PmRaCosDecMasYr;

        /// <summary>Proper motion in declination, mas per Julian year.</summary>
        public readonly double PmDecMasYr;

        /// <summary>Parallax, mas (0 or negative means unknown: the star is treated as very distant).</summary>
        public readonly double ParallaxMas;

        /// <summary>Radial velocity, km/s, positive receding (0 if unknown).</summary>
        public readonly double RvKmS;

        /// <summary>Johnson V magnitude.</summary>
        public readonly double Vmag;

        /// <summary>Johnson B−V colour index, magnitudes.</summary>
        public readonly double BV;

        /// <summary>Creates a catalog entry.</summary>
        public StarAstrometry(int hip, int hd, double raDeg, double decDeg, double epochJulianYear,
            double pmRaCosDecMasYr, double pmDecMasYr, double parallaxMas, double rvKmS, double vmag, double bv)
        {
            Hip = hip;
            Hd = hd;
            RaDeg = raDeg;
            DecDeg = decDeg;
            EpochJulianYear = epochJulianYear;
            PmRaCosDecMasYr = pmRaCosDecMasYr;
            PmDecMasYr = pmDecMasYr;
            ParallaxMas = parallaxMas;
            RvKmS = rvKmS;
            Vmag = vmag;
            BV = bv;
        }
    }
}
