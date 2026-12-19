using System;

namespace Landfall.Core
{
    /// <summary>One reduced observation: time, the body's GHA and Dec at that time, and the observed altitude Ho.</summary>
    public struct Sight
    {
        /// <summary>Time of observation, days since J2000.0 (UT). Only differences to the fix time are used.</summary>
        public double Ut;

        /// <summary>Greenwich hour angle of the body at <see cref="Ut"/>, degrees.</summary>
        public double GhaDeg;

        /// <summary>Declination of the body at <see cref="Ut"/>, degrees, north positive.</summary>
        public double DecDeg;

        /// <summary>Observed altitude Ho (fully corrected), degrees.</summary>
        public double HoDeg;

        /// <summary>Creates a sight.</summary>
        public Sight(double ut, double ghaDeg, double decDeg, double hoDeg)
        {
            Ut = ut;
            GhaDeg = ghaDeg;
            DecDeg = decDeg;
            HoDeg = hoDeg;
        }
    }

    /// <summary>
    /// A line of position as plotted by the Almanac's section 10: from the position the sight was reduced from (AP),
    /// along the azimuth Zn, a distance p toward the body (away if p is negative); the LOP is the line at right
    /// angles to the azimuth through that foot point.
    /// </summary>
    public struct Lop
    {
        /// <summary>Latitude of the position the sight was reduced from, degrees.</summary>
        public double ApLatDeg;

        /// <summary>Longitude (east-positive) of the position the sight was reduced from, degrees.</summary>
        public double ApLonDeg;

        /// <summary>Calculated altitude at the AP, degrees.</summary>
        public double HcDeg;

        /// <summary>True azimuth of the body from the AP, degrees.</summary>
        public double ZnDeg;

        /// <summary>Intercept Ho - Hc in nautical miles (+ toward).</summary>
        public double InterceptNm;

        /// <summary>Latitude of the point of the LOP closest to the AP (AP moved p along Zn), degrees.</summary>
        public double FootLatDeg;

        /// <summary>Longitude of the point of the LOP closest to the AP, degrees.</summary>
        public double FootLonDeg;

        /// <summary>
        /// End points of a drawn LOP segment, <paramref name="halfLengthNm"/> either side of the foot point along the
        /// great circle that crosses the azimuth line at right angles at the foot: end 1 toward Zn - 90, end 2 toward Zn + 90.
        /// </summary>
        public void EndPoints(double halfLengthNm, out double lat1Deg, out double lon1Deg,
                              out double lat2Deg, out double lon2Deg)
        {
            EqualAltitudeCircle.Basis(ApLatDeg, ApLonDeg, out Vec3d ap, out Vec3d north, out Vec3d east);
            SightReduction.SinCosDeg(ZnDeg, out double sz, out double cz);
            SightReduction.SinCosDeg(InterceptNm / SightReduction.NmPerDegree, out double sp, out double cp);
            Vec3d u = north * cz + east * sz;          // azimuth direction at the AP
            Vec3d foot = ap * cp + u * sp;             // AP moved p along the azimuth
            Vec3d tangent = u * cp - ap * sp;          // azimuth direction at the foot
            Vec3d w = Vec3d.Cross(foot, tangent);      // LOP direction at the foot, toward Zn - 90
            SightReduction.SinCosDeg(halfLengthNm / SightReduction.NmPerDegree, out double sd, out double cd);
            EqualAltitudeCircle.ToLatLon(foot * cd + w * sd, out lat1Deg, out lon1Deg);
            EqualAltitudeCircle.ToLatLon(foot * cd - w * sd, out lat2Deg, out lon2Deg);
        }
    }

    /// <summary>The intermediate quantities of one pass of the Almanac's least-squares procedure (section 11).</summary>
    public struct LeastSquaresStep
    {
        /// <summary>A = sum cos^2 Z.</summary>
        public double A;
        /// <summary>B = sum cos Z sin Z.</summary>
        public double B;
        /// <summary>C = sum sin^2 Z.</summary>
        public double C;
        /// <summary>D = sum p cos Z (p in degrees).</summary>
        public double D;
        /// <summary>E = sum p sin Z (p in degrees).</summary>
        public double E;
        /// <summary>G = A C - B^2.</summary>
        public double G;
        /// <summary>Longitude correction (A E - B D)/(G cos B_F), degrees.</summary>
        public double DLonDeg;
        /// <summary>Latitude correction (C D - B E)/G, degrees.</summary>
        public double DLatDeg;
        /// <summary>Improved longitude L_I, degrees, (-180, 180].</summary>
        public double LonIDeg;
        /// <summary>Improved latitude B_I, degrees.</summary>
        public double LatIDeg;
        /// <summary>d = 60 sqrt((L_I - L_F)^2 cos^2 B_F + (B_I - B_F)^2), nautical miles.</summary>
        public double DistanceNm;
        /// <summary>4G/(A + C)^2 in [0, 1]: 1 for perpendicular LOPs, 0 for parallel ones.</summary>
        public double Conditioning;
        /// <summary>True when the LOPs were too close to parallel for the printed formulas (see <see cref="PositionFix.IllConditionedBelow"/>).</summary>
        public bool IllConditioned;
    }

    /// <summary>Result of an iterated least-squares fix.</summary>
    public struct FixResult
    {
        /// <summary>Latitude of the fix, degrees.</summary>
        public double LatDeg;
        /// <summary>Longitude of the fix, east-positive (-180, 180], degrees.</summary>
        public double LonDeg;
        /// <summary>Number of least-squares passes performed.</summary>
        public int Iterations;
        /// <summary>True when the last pass moved the estimate by less than <see cref="PositionFix.ConvergedBelowNm"/>.</summary>
        public bool Converged;
        /// <summary>Shift d of the last pass, nautical miles.</summary>
        public double LastShiftNm;
        /// <summary>Root mean square of the intercepts at the fix, nautical miles.</summary>
        public double ResidualRmsNm;
        /// <summary>4G/(A + C)^2 of the last pass (1 = perpendicular LOPs, 0 = parallel).</summary>
        public double Conditioning;
        /// <summary>
        /// True when the LOPs are (nearly) parallel or fewer than two sights were given: the position along the
        /// lines is then not determined and only the across-line correction was applied.
        /// </summary>
        public bool IllConditioned;
    }

    /// <summary>
    /// Position from intercepts and azimuths by least squares, The Nautical Almanac 2019 "Sight Reduction Procedures"
    /// sections 10-12, iterated until the shift is below <see cref="ConvergedBelowNm"/> (the Almanac iterates while
    /// d exceeds about 20 nm; a simulator iterates further). Allocation-free.
    /// </summary>
    public static class PositionFix
    {
        /// <summary>Iteration stops when the shift d of a pass is below this, nautical miles.</summary>
        public const double ConvergedBelowNm = 0.001;

        /// <summary>
        /// Conditioning 4G/(A + C)^2 below which the LOPs are treated as parallel (for two sights, an angle between
        /// azimuths under about 0.06 degrees). The position is then corrected only across the lines.
        /// </summary>
        public const double IllConditionedBelow = 1e-6;

        /// <summary>The LOP of a sight reduced from (latDeg, lonDeg).</summary>
        public static Lop ComputeLop(in Sight sight, double latDeg, double lonDeg)
        {
            double lha = SightReduction.Lha(sight.GhaDeg, lonDeg);
            SightReduction.HcZn(latDeg, sight.DecDeg, lha, out double hc, out double zn);
            double p = SightReduction.InterceptNm(sight.HoDeg, hc);
            EqualAltitudeCircle.Destination(latDeg, lonDeg, zn, p / SightReduction.NmPerDegree,
                out double footLat, out double footLon);
            return new Lop
            {
                ApLatDeg = latDeg,
                ApLonDeg = lonDeg,
                HcDeg = hc,
                ZnDeg = zn,
                InterceptNm = p,
                FootLatDeg = footLat,
                FootLonDeg = footLon,
            };
        }

        /// <summary>
        /// Position at the time of an observation by dead reckoning from the estimated position at the time of fix,
        /// as printed in the Almanac (section 10): Long = L_F + t (V/60) sin T / cos B_F, Lat = B_F + t (V/60) cos T,
        /// t in hours, positive after the fix.
        /// </summary>
        public static void PositionAtObservation(double latFDeg, double lonFDeg, double courseDeg, double speedKn,
                                                 double hoursFromFix, out double latDeg, out double lonDeg)
        {
            SightReduction.SinCosDeg(courseDeg, out double sT, out double cT);
            double run = hoursFromFix * (speedKn / SightReduction.NmPerDegree);
            lonDeg = lonFDeg + run * sT / CosLat(latFDeg);
            latDeg = latFDeg + run * cT;
        }

        /// <summary>
        /// One pass of the Almanac's procedure from the estimated fix (latFDeg, lonFDeg) at fixUt, for a vessel on
        /// course courseDeg at speedKn (0 for a stationary observer). Writes each sight's LOP (reduced from its
        /// dead-reckoned position at the time of observation) to lops when lops is not null.
        /// </summary>
        public static LeastSquaresStep Step(Sight[] sights, int count, double latFDeg, double lonFDeg,
                                            double courseDeg, double speedKn, double fixUt, Lop[] lops = null)
        {
            double a = 0, b = 0, c = 0, d = 0, e = 0;
            for (int i = 0; i < count; i++)
            {
                double t = (sights[i].Ut - fixUt) * 24.0;
                PositionAtObservation(latFDeg, lonFDeg, courseDeg, speedKn, t, out double lat, out double lon);
                double lha = SightReduction.Lha(sights[i].GhaDeg, lon);
                SightReduction.HcZn(lat, sights[i].DecDeg, lha, out double hc, out double zn);
                double p = sights[i].HoDeg - hc;
                SightReduction.SinCosDeg(zn, out double sz, out double cz);
                a += cz * cz;
                b += cz * sz;
                c += sz * sz;
                d += p * cz;
                e += p * sz;
                if (lops != null)
                {
                    EqualAltitudeCircle.Destination(lat, lon, zn, p, out double footLat, out double footLon);
                    lops[i] = new Lop
                    {
                        ApLatDeg = lat,
                        ApLonDeg = Angles.Norm180(lon),
                        HcDeg = hc,
                        ZnDeg = zn,
                        InterceptNm = p * SightReduction.NmPerDegree,
                        FootLatDeg = footLat,
                        FootLonDeg = footLon,
                    };
                }
            }

            var s = new LeastSquaresStep { A = a, B = b, C = c, D = d, E = e, G = a * c - b * b };
            double cosB = CosLat(latFDeg);
            double tr = a + c;
            s.Conditioning = tr > 0.0 ? 4.0 * s.G / (tr * tr) : 0.0;

            double dNorth, dEastCos;
            if (count >= 2 && s.Conditioning >= IllConditionedBelow)
            {
                s.DLonDeg = (a * e - b * d) / (s.G * cosB);
                s.DLatDeg = (c * d - b * e) / s.G;
                dNorth = s.DLatDeg;
                dEastCos = s.DLonDeg * cosB;
            }
            else
            {
                // Lines (nearly) parallel: correct only along the dominant azimuth (pseudo-inverse of [[A,B],[B,C]]).
                s.IllConditioned = true;
                double half = 0.5 * (a - c);
                double lambda = 0.5 * tr + Math.Sqrt(half * half + b * b);
                double ux = b, uy = lambda - a;
                double vx = lambda - c, vy = b;
                if (vx * vx + vy * vy > ux * ux + uy * uy) { ux = vx; uy = vy; }
                double n2 = ux * ux + uy * uy;
                if (lambda > 0.0 && n2 > 0.0)
                {
                    double k = (ux * d + uy * e) / (lambda * n2);
                    dNorth = k * ux;
                    dEastCos = k * uy;
                }
                else
                {
                    dNorth = 0.0;
                    dEastCos = 0.0;
                }

                s.DLatDeg = dNorth;
                s.DLonDeg = dEastCos / cosB;
            }

            s.LonIDeg = lonFDeg + s.DLonDeg;
            s.LatIDeg = latFDeg + s.DLatDeg;
            s.DistanceNm = SightReduction.NmPerDegree * Math.Sqrt(dEastCos * dEastCos + dNorth * dNorth);
            NormalizePosition(ref s.LatIDeg, ref s.LonIDeg);
            return s;
        }

        /// <summary>Least-squares fix of a stationary observer from count sights, starting at (lat0Deg, lon0Deg).</summary>
        public static FixResult LeastSquares(Sight[] sights, int count, double lat0Deg, double lon0Deg,
                                             int maxIterations = 50)
        {
            return LeastSquares(sights, count, lat0Deg, lon0Deg, 0.0, 0.0, 0.0, maxIterations);
        }

        /// <summary>
        /// Least-squares running fix at fixUt for a vessel on a constant course and speed: each sight is reduced from
        /// the position dead-reckoned from the current estimate to its own time (Almanac section 10), and the
        /// estimate at fixUt is improved by the section 11 formulas until the shift is below <see cref="ConvergedBelowNm"/>.
        /// </summary>
        public static FixResult LeastSquares(Sight[] sights, int count, double lat0Deg, double lon0Deg,
                                             double courseDeg, double speedKn, double fixUt, int maxIterations = 50)
        {
            double lat = lat0Deg, lon = Angles.Norm180(lon0Deg);
            var r = new FixResult();
            for (int it = 1; it <= maxIterations; it++)
            {
                LeastSquaresStep s = Step(sights, count, lat, lon, courseDeg, speedKn, fixUt);
                lat = s.LatIDeg;
                lon = s.LonIDeg;
                r.Iterations = it;
                r.LastShiftNm = s.DistanceNm;
                r.Conditioning = s.Conditioning;
                r.IllConditioned = s.IllConditioned;
                if (s.DistanceNm < ConvergedBelowNm)
                {
                    r.Converged = true;
                    break;
                }
            }

            double sum = 0.0;
            for (int i = 0; i < count; i++)
            {
                double t = (sights[i].Ut - fixUt) * 24.0;
                PositionAtObservation(lat, lon, courseDeg, speedKn, t, out double la, out double lo);
                SightReduction.HcZn(la, sights[i].DecDeg, SightReduction.Lha(sights[i].GhaDeg, lo), out double hc, out _);
                double p = SightReduction.InterceptNm(sights[i].HoDeg, hc);
                sum += p * p;
            }

            r.LatDeg = lat;
            r.LonDeg = lon;
            r.ResidualRmsNm = count > 0 ? Math.Sqrt(sum / count) : 0.0;
            return r;
        }

        static double CosLat(double latDeg)
        {
            SightReduction.SinCosDeg(latDeg, out _, out double c);
            return c < 1e-9 ? 1e-9 : c;
        }

        static void NormalizePosition(ref double latDeg, ref double lonDeg)
        {
            if (latDeg > 90.0)
            {
                latDeg = 180.0 - latDeg;
                lonDeg += 180.0;
            }
            else if (latDeg < -90.0)
            {
                latDeg = -180.0 - latDeg;
                lonDeg += 180.0;
            }

            lonDeg = Angles.Norm180(lonDeg);
        }
    }
}
