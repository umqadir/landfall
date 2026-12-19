using System;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;

namespace Landfall.Desk.Tests
{
    /// <summary>The globe's true orientation: position on top, axis to the celestial pole, globe parallel to the sky
    /// (checked against Core's sight reduction), no mirroring, and the inverse used by rolling.</summary>
    public sealed class GlobeOrientationTests
    {
        const double Tol = 1e-12;

        static readonly double[][] Positions =
        {
            new[] { 40.0, -40.0 }, new[] { 0.0, 0.0 }, new[] { -60.0, 150.0 }, new[] { 89.5, -170.0 },
            new[] { -89.9, 33.3 }, new[] { 12.34, 179.9 }, new[] { -33.9, 18.4 }, new[] { 51.5, -0.1 },
        };

        static Vec3d Apply(in Mat3d m, double lat, double lon) => m.Mul(EqualAltitudeCircle.ToVector(lat, lon));

        static void AssertVec(Vec3d expected, Vec3d actual, double tol, string what)
        {
            double err = Math.Max(Math.Abs(expected.X - actual.X), Math.Max(Math.Abs(expected.Y - actual.Y), Math.Abs(expected.Z - actual.Z)));
            Assert.That(err, Is.LessThanOrEqualTo(tol),
                $"{what}: expected ({expected.X:F12}, {expected.Y:F12}, {expected.Z:F12}), was ({actual.X:F12}, {actual.Y:F12}, {actual.Z:F12})");
        }

        [Test]
        public void ObserverPositionMapsToUp()
        {
            foreach (var p in Positions)
                AssertVec(new Vec3d(0, 1, 0), Apply(GlobeOrientation.EarthToHorizon(p[0], p[1]), p[0], p[1]), Tol, $"top at {p[0]}, {p[1]}");
        }

        [Test]
        public void NorthPoleIsElevatedByTheLatitudeTowardNorth()
        {
            foreach (var p in Positions)
            {
                var pole = GlobeOrientation.EarthToHorizon(p[0], p[1]).Mul(new Vec3d(0, 0, 1));
                AssertVec(new Vec3d(0, Angles.Sind(p[0]), Angles.Cosd(p[0])), pole, Tol, $"pole image at {p[0]}, {p[1]}");
                Assert.That(Angles.Atan2d(pole.Y, Math.Sqrt(pole.X * pole.X + pole.Z * pole.Z)), Is.EqualTo(p[0]).Within(1e-9), "pole elevation");
            }
        }

        // The direction from the centre to a GP is the body's direction in the sky: (sin Zn cos Hc, sin Hc, cos Zn cos Hc)
        // with Hc and Zn from Core's sight reduction for the same latitude, declination and LHA.
        [Test]
        public void GpDirectionIsParallelToTheBodyInTheSky()
        {
            double[] ghas = { 0.0, 17.25, 95.5, 180.0, 233.7, 301.1, 359.9 };
            double[] decs = { -62.0, -23.4, -5.0, 0.0, 7.4, 38.8, 89.26 };
            int cases = 0;
            foreach (var p in Positions)
            {
                var m = GlobeOrientation.EarthToHorizon(p[0], p[1]);
                foreach (double gha in ghas)
                foreach (double dec in decs)
                {
                    EqualAltitudeCircle.GeographicalPosition(gha, dec, out double gpLat, out double gpLon);
                    SightReduction.HcZn(p[0], dec, SightReduction.Lha(gha, p[1]), out double hc, out double zn);
                    var sky = new Vec3d(Angles.Sind(zn) * Angles.Cosd(hc), Angles.Sind(hc), Angles.Cosd(zn) * Angles.Cosd(hc));
                    AssertVec(sky, Apply(m, gpLat, gpLon), 1e-12, $"lat {p[0]} lon {p[1]} GHA {gha} Dec {dec}");
                    cases++;
                }
            }
            Assert.That(cases, Is.EqualTo(Positions.Length * ghas.Length * decs.Length));
        }

        // Seen from above with north away from you, east is to the right: a point a little east of the observer maps to
        // +X, which is screen-right for a camera looking straight down with +Z (north) as its up.
        [Test]
        public void EastOfTheObserverIsScreenRightFromAbove_NotMirrored()
        {
            var camera = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            var screenRight = camera * Vector3.right;
            var screenUp = camera * Vector3.up;
            foreach (var p in Positions)
            {
                var m = GlobeOrientation.EarthToHorizon(p[0], p[1]);
                EqualAltitudeCircle.Destination(p[0], p[1], 90.0, 1.0, out double eLat, out double eLon);
                EqualAltitudeCircle.Destination(p[0], p[1], 0.0, 1.0, out double nLat, out double nLon);
                var east = Apply(m, eLat, eLon);
                var north = Apply(m, nLat, nLon);
                Assert.That(east.X, Is.EqualTo(Angles.Sind(1.0)).Within(1e-9), $"east point at {p[0]}, {p[1]} lies along +X");
                Assert.That(north.Z, Is.EqualTo(Angles.Sind(1.0)).Within(1e-9), $"north point at {p[0]}, {p[1]} lies along +Z");
                Assert.That(Vector3.Dot(new Vector3((float)east.X, (float)east.Y, (float)east.Z), screenRight), Is.GreaterThan(0.01f), "east is screen-right");
                Assert.That(Vector3.Dot(new Vector3((float)north.X, (float)north.Y, (float)north.Z), screenUp), Is.GreaterThan(0.01f), "north is screen-up");
            }
            Assert.That(GlobeOrientation.EarthToHorizon(40, -40).Determinant, Is.EqualTo(-1.0).Within(Tol), "earth-to-horizon includes the reflection");
        }

        [Test]
        public void QuaternionTurnsTheLocalFrameLikeTheMatrix()
        {
            foreach (var p in Positions)
            {
                var m = GlobeOrientation.EarthToHorizon(p[0], p[1]);
                var q = GlobeOrientation.Rotation(p[0], p[1]);
                Assert.That(GlobeOrientation.LocalToHorizon(p[0], p[1]).Determinant, Is.EqualTo(1.0).Within(Tol), "proper rotation");
                foreach (var v in new[] { new Vec3d(1, 0, 0), new Vec3d(0, 1, 0), new Vec3d(0, 0, 1), EqualAltitudeCircle.ToVector(-20, 75) })
                {
                    var l = GlobeOrientation.EarthToLocal.Mul(v);
                    var r = q * new Vector3((float)l.X, (float)l.Y, (float)l.Z);
                    AssertVec(m.Mul(v), new Vec3d(r.x, r.y, r.z), 2e-6, $"quaternion at {p[0]}, {p[1]}");
                }
            }
        }

        [Test]
        public void TopRoundTripsThroughMatrixAndQuaternion()
        {
            foreach (var p in Positions)
            {
                GlobeOrientation.TopOf(GlobeOrientation.EarthToHorizon(p[0], p[1]), out double lat, out double lon);
                Assert.That(lat, Is.EqualTo(p[0]).Within(1e-10), "lat from matrix");
                Assert.That(Angles.Norm180(lon - p[1]), Is.EqualTo(0.0).Within(1e-10), "lon from matrix");
                GlobeOrientation.TopOf(GlobeOrientation.Rotation(p[0], p[1]), out lat, out lon);
                Assert.That(lat, Is.EqualTo(p[0]).Within(2e-4), "lat from quaternion");
                Assert.That(Angles.Norm180(lon - p[1]), Is.EqualTo(0.0).Within(p[0] > 89 || p[0] < -89 ? 5e-2 : 2e-4), "lon from quaternion");
            }
        }

        // Rolling: the observer that brings a grabbed earth point under a target direction is recovered exactly.
        [Test]
        public void SolveRollRecoversThePositionThatPutsThePointUnderTheHand()
        {
            var rng = new System.Random(7);
            for (int i = 0; i < 400; i++)
            {
                double lat = rng.NextDouble() * 178 - 89, lon = rng.NextDouble() * 360 - 180;
                double pLat = rng.NextDouble() * 170 - 85, pLon = rng.NextDouble() * 360 - 180;
                var p = EqualAltitudeCircle.ToVector(pLat, pLon);
                var target = GlobeOrientation.EarthToHorizon(lat, lon).Mul(p);
                                GlobeOrientation.SolveRoll(p, target, lat, lon + 5, out double sLat, out double sLon);
                var got = GlobeOrientation.EarthToHorizon(sLat, sLon).Mul(p);
                AssertVec(target, got, 1e-9, $"case {i}: point under the hand");
                Assert.That(sLat, Is.EqualTo(lat).Within(1e-7), $"case {i}: latitude (the solution nearer the current one)");
                Assert.That(Angles.Norm180(sLon - lon), Is.EqualTo(0).Within(1e-7), $"case {i}: longitude");
            }
        }

        [Test]
        public void SolveRollMovesTheTopTheWayTheHandPulls()
        {
            // Grab the top and pull it toward the player's south: the earth point that was on top moves south of the
            // top, so the new top is north of the old one.
            var p = EqualAltitudeCircle.ToVector(40, -40);
            var target = new Vec3d(0, Math.Cos(0.1), -Math.Sin(0.1));
            GlobeOrientation.SolveRoll(p, target, 40, -40, out double lat, out double lon);
            Assert.That(lat, Is.EqualTo(40 + 0.1 * Angles.RadToDeg).Within(1e-9));
            Assert.That(lon, Is.EqualTo(-40).Within(1e-9));
            // Pull it east: the old top is now east of the new one, so the new top is west.
            target = new Vec3d(Math.Sin(0.05), Math.Cos(0.05), 0);
            GlobeOrientation.SolveRoll(p, target, 40, -40, out lat, out lon);
            Assert.That(lon, Is.LessThan(-40.0));
        }

        [Test]
        public void ZoomLensPreservesAzimuthAndDividesDistanceFromTheTop()
        {
            var s = new Vec3d(Math.Sin(1.0) * Math.Sin(0.7), Math.Cos(1.0), Math.Sin(1.0) * Math.Cos(0.7));
            var m = GlobeOrientation.SurfaceToMap(s, 4.0);
            Assert.That(Math.Acos(m.Y), Is.EqualTo(0.25).Within(1e-12), "angle from the top divided by the zoom");
            Assert.That(Math.Atan2(m.X, m.Z), Is.EqualTo(0.7).Within(1e-12), "azimuth kept");
            Assert.That(GlobeOrientation.MapToSurface(m, 4.0, out var back), Is.True);
            AssertVec(s, back, 1e-12, "round trip");
            Assert.That(GlobeOrientation.MapToSurface(EqualAltitudeCircle.ToVector(0, 0), 4.0, out _), Is.False, "90° away is beyond a 4x lens");
            AssertVec(s, GlobeOrientation.SurfaceToMap(s, 1.0), 1e-15, "zoom 1 is the identity");
        }
    }
}
