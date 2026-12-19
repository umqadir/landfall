using System;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The true orientation of the globe and the two maps the globe is drawn with. Pure doubles.
    /// <para>Earth frame (right-handed, as <see cref="EqualAltitudeCircle.ToVector"/>): x = cos lat cos lon,
    /// y = cos lat sin lon, z = sin lat. Horizon frame (Unity world, P2.1): +X east, +Y up, +Z true north.</para>
    /// <para>For an observer at (lat, lon) the earth-to-horizon map sends the observer's own position to +Y, the north
    /// pole to (0, sin lat, cos lat) and local east to +X. Its determinant is -1: the earth frame is right-handed and
    /// Unity's axes are read left-handed, so the map includes the reflection that keeps coastlines unmirrored on screen
    /// (seen from above with north away from you, east is to the right). Because the horizon frame is the sky frame,
    /// the direction from the globe's centre to a body's geographical position is the body's direction in the sky.</para>
    /// <para>Unity transforms cannot reflect, so meshes that carry the earth (if any) are built in a fixed
    /// <see cref="EarthToLocal"/> frame (a reflection, x z y) and turned by the proper rotation <see cref="Rotation"/>.</para>
    /// </summary>
    public static class GlobeOrientation
    {
        /// <summary>Earth frame to globe-mesh local frame: (x, y, z) to (x, z, y). Its own inverse; determinant -1.</summary>
        public static readonly Mat3d EarthToLocal = new Mat3d(1, 0, 0, 0, 0, 1, 0, 1, 0);

        /// <summary>Earth frame to horizon frame for an observer at (lat, lon east+). Rows are the observer's east, up
        /// and north in earth coordinates. Determinant -1. The inverse is the transpose.</summary>
        public static Mat3d EarthToHorizon(double latDeg, double lonDeg)
        {
            double sp = Angles.Sind(latDeg), cp = Angles.Cosd(latDeg);
            double sl = Angles.Sind(lonDeg), cl = Angles.Cosd(lonDeg);
            return new Mat3d(
                -sl, cl, 0.0,                 // east
                cp * cl, cp * sl, sp,         // up (the observer's position)
                -sp * cl, -sp * sl, cp);      // north
        }

        /// <summary>Proper rotation (determinant +1) from the globe-mesh local frame to the horizon frame:
        /// EarthToHorizon · EarthToLocal.</summary>
        public static Mat3d LocalToHorizon(double latDeg, double lonDeg) => EarthToHorizon(latDeg, lonDeg) * EarthToLocal;

        /// <summary><see cref="LocalToHorizon"/> as a Unity rotation, for a transform whose children are built in the
        /// <see cref="EarthToLocal"/> frame.</summary>
        public static Quaternion Rotation(double latDeg, double lonDeg) => ToQuaternion(LocalToHorizon(latDeg, lonDeg));

        /// <summary>The latitude and longitude on top (mapped to +Y) of an earth-to-horizon map. Longitude comes from the
        /// east row, so it is defined at the poles too (where it sets the globe's turn about the vertical).</summary>
        public static void TopOf(in Mat3d earthToHorizon, out double latDeg, out double lonDeg)
        {
            var m = earthToHorizon;
            latDeg = Math.Atan2(m.M12, Math.Sqrt(m.M10 * m.M10 + m.M11 * m.M11)) * Angles.RadToDeg;
            lonDeg = Angles.Norm180(Math.Atan2(-m.M00, m.M01) * Angles.RadToDeg);
            if (lonDeg == -180.0) lonDeg = 180.0;
        }

        /// <summary>The latitude and longitude on top of a globe whose mesh-local frame is turned by
        /// <paramref name="localToHorizon"/> (the inverse of <see cref="Rotation"/>).</summary>
        public static void TopOf(Quaternion localToHorizon, out double latDeg, out double lonDeg) =>
            TopOf(FromQuaternion(localToHorizon) * EarthToLocal, out latDeg, out lonDeg);

        /// <summary>
        /// The observer position that puts the earth point <paramref name="earthPoint"/> (unit, earth frame) as close
        /// as possible to the horizon-frame direction <paramref name="target"/> (unit), with the orientation constrained
        /// to <see cref="EarthToHorizon"/>(lat, lon). Exact whenever the target is reachable; otherwise the latitude that
        /// minimises the miss and the longitude that matches the azimuth. Of the two exact solutions, the one nearer
        /// <paramref name="currentLatDeg"/> is taken, so a drag is continuous. Keeps the current value of a coordinate the
        /// geometry leaves undetermined (target due east or west of the centre; earth point at a pole).
        /// </summary>
        public static void SolveRoll(in Vec3d earthPoint, in Vec3d target, double currentLatDeg, double currentLonDeg,
                                     out double latDeg, out double lonDeg)
        {
            double sinPhiP = Math.Max(-1.0, Math.Min(1.0, earthPoint.Z));
            double cosPhiP = Math.Sqrt(Math.Max(0.0, earthPoint.X * earthPoint.X + earthPoint.Y * earthPoint.Y));
            double lonP = Math.Atan2(earthPoint.Y, earthPoint.X);
            double dx = target.X, dy = target.Y, dz = target.Z;

            // The pole maps to (0, sin lat, cos lat), so dot(target, pole image) = sin(lat of the point):
            // dy sin(lat) + dz cos(lat) = A cos(lat - theta) = sin(latP).
            double cur = currentLatDeg * Angles.DegToRad;
            double lat = cur;
            double a = Math.Sqrt(dy * dy + dz * dz);
            if (a > 1e-9)
            {
                double theta = Math.Atan2(dy, dz);
                double alpha = Math.Acos(Math.Max(-1.0, Math.Min(1.0, sinPhiP / a)));
                double half = 0.5 * Math.PI;
                double l1 = WrapPi(theta + alpha), l2 = WrapPi(theta - alpha);
                bool ok1 = l1 >= -half - 1e-12 && l1 <= half + 1e-12;
                bool ok2 = l2 >= -half - 1e-12 && l2 <= half + 1e-12;
                if (ok1 && ok2) lat = Math.Abs(l1 - cur) <= Math.Abs(l2 - cur) ? l1 : l2;
                else if (ok1) lat = l1;
                else if (ok2) lat = l2;
                else
                {
                    double c1 = Math.Max(-half, Math.Min(half, l1)), c2 = Math.Max(-half, Math.Min(half, l2));
                    lat = Math.Abs(c1 - l1) <= Math.Abs(c2 - l2) ? c1 : c2;
                }
                lat = Math.Max(-half, Math.Min(half, lat));
            }

            // With the latitude fixed, the point's longitude offset from the observer comes from the target expressed in
            // the frame of an observer at (lat, 0): p' = (dy cos lat - dz sin lat, dx, dy sin lat + dz cos lat).
            double lon = currentLonDeg * Angles.DegToRad;
            double sl = Math.Sin(lat), cl = Math.Cos(lat);
            double px = dy * cl - dz * sl, py = dx;
            if (cosPhiP > 1e-9 && px * px + py * py > 1e-18)
                lon = lonP - Math.Atan2(py, px);

            latDeg = lat * Angles.RadToDeg;
            lonDeg = Angles.Norm180(lon * Angles.RadToDeg);
            if (lonDeg == -180.0) lonDeg = 180.0;
        }

        static double WrapPi(double a)
        {
            if (a > Math.PI) return a - 2 * Math.PI;
            if (a <= -Math.PI) return a + 2 * Math.PI;
            return a;
        }

        /// <summary>
        /// Zoom lens, surface to map: a horizon-frame direction <paramref name="surface"/> at angle t from the top (+Y)
        /// shows the map direction at angle t / zoom on the same azimuth. Directions from the top are preserved.
        /// </summary>
        public static Vec3d SurfaceToMap(in Vec3d surface, double zoom)
        {
            double h = Math.Sqrt(surface.X * surface.X + surface.Z * surface.Z);
            if (h < 1e-300) // the top itself, or the bottom point (whose azimuth is undefined; +X is taken)
                return surface.Y >= 0 ? new Vec3d(0, 1, 0) : new Vec3d(Math.Sin(Math.PI / zoom), Math.Cos(Math.PI / zoom), 0);
            double t = Math.Atan2(h, surface.Y) / zoom;
            double s = Math.Sin(t) / h;
            return new Vec3d(surface.X * s, Math.Cos(t), surface.Z * s);
        }

        /// <summary>Zoom lens, map to surface (inverse of <see cref="SurfaceToMap"/>). Returns false when the map direction
        /// lies beyond the lens (more than 180° / zoom from the top), where it is not shown.</summary>
        public static bool MapToSurface(in Vec3d map, double zoom, out Vec3d surface)
        {
            double h = Math.Sqrt(map.X * map.X + map.Z * map.Z);
            double t = Math.Atan2(h, map.Y) * zoom;
            if (t > Math.PI) { surface = default; return false; }
            if (h < 1e-300) { surface = new Vec3d(0, 1, 0); return true; }
            double s = Math.Sin(t) / h;
            surface = new Vec3d(map.X * s, Math.Cos(t), map.Z * s);
            return true;
        }

        /// <summary>Unity rotation of a proper rotation matrix (determinant +1).</summary>
        public static Quaternion ToQuaternion(in Mat3d r)
        {
            double w, x, y, z;
            double tr = r.M00 + r.M11 + r.M22;
            if (tr > 0)
            {
                double s = Math.Sqrt(tr + 1.0) * 2;
                w = 0.25 * s; x = (r.M21 - r.M12) / s; y = (r.M02 - r.M20) / s; z = (r.M10 - r.M01) / s;
            }
            else if (r.M00 > r.M11 && r.M00 > r.M22)
            {
                double s = Math.Sqrt(1.0 + r.M00 - r.M11 - r.M22) * 2;
                w = (r.M21 - r.M12) / s; x = 0.25 * s; y = (r.M01 + r.M10) / s; z = (r.M02 + r.M20) / s;
            }
            else if (r.M11 > r.M22)
            {
                double s = Math.Sqrt(1.0 + r.M11 - r.M00 - r.M22) * 2;
                w = (r.M02 - r.M20) / s; x = (r.M01 + r.M10) / s; y = 0.25 * s; z = (r.M12 + r.M21) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + r.M22 - r.M00 - r.M11) * 2;
                w = (r.M10 - r.M01) / s; x = (r.M02 + r.M20) / s; y = (r.M12 + r.M21) / s; z = 0.25 * s;
            }
            double n = Math.Sqrt(w * w + x * x + y * y + z * z);
            return new Quaternion((float)(x / n), (float)(y / n), (float)(z / n), (float)(w / n));
        }

        /// <summary>Rotation matrix of a Unity rotation (column vectors, as Quaternion * Vector3 applies it).</summary>
        public static Mat3d FromQuaternion(Quaternion q)
        {
            double x = q.x, y = q.y, z = q.z, w = q.w;
            double n = Math.Sqrt(x * x + y * y + z * z + w * w);
            x /= n; y /= n; z /= n; w /= n;
            return new Mat3d(
                1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w),
                2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y));
        }
    }
}
