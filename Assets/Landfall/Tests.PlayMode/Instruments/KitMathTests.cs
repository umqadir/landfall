using System;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;

namespace Landfall.PlayModeTests
{
    /// <summary>Pure Kit math (no scene): GripControl's twist and slide helpers and Inertia1D.</summary>
    public sealed class KitMathTests
    {
        static Pose P(Vector3 position, float yawDeg) => new Pose(position, Quaternion.AngleAxis(yawDeg, Vector3.up));

        [Test]
        public void TwistAboutAxis_RotationOnly_NearTheAxis()
        {
            // Hand on the axis (a knob gripped at its centre): only the hand's rotation counts.
            double d = GripControl.TwistAboutAxis(Vector3.up, P(Vector3.zero, 10f), P(Vector3.zero, 40f));
            Assert.That(d, Is.EqualTo(30.0).Within(1e-3));
            // A rotation about another axis has no twist about +Y.
            d = GripControl.TwistAboutAxis(Vector3.up, new Pose(Vector3.zero, Quaternion.identity), new Pose(Vector3.zero, Quaternion.AngleAxis(25f, Vector3.right)));
            Assert.That(d, Is.EqualTo(0.0).Within(1e-3));
        }

        [Test]
        public void TwistAboutAxis_PositionOnly_AtTheRim()
        {
            // Hand at 0.2 m (a wheel rim) moving 20 degrees round the axis without turning: the sweep counts.
            var p0 = new Vector3(0.2f, 0.05f, 0f);
            var p1 = Quaternion.AngleAxis(20f, Vector3.up) * p0;
            double d = GripControl.TwistAboutAxis(Vector3.up, new Pose(p0, Quaternion.identity), new Pose(p1, Quaternion.identity));
            Assert.That(d, Is.EqualTo(20.0).Within(1e-3));
            Assert.That(GripControl.TwistAboutAxis(Vector3.up, new Pose(p1, Quaternion.identity), new Pose(p0, Quaternion.identity)), Is.EqualTo(-20.0).Within(1e-3));
        }

        [Test]
        public void TwistAboutAxis_SummedSteps_UnwrapAcross180()
        {
            // 400 degrees in 8-degree steps, hand at the rim turning with the wheel: the running sum has no jumps.
            double total = 0;
            var r = new Vector3(0f, 0f, 0.15f);
            for (int i = 0; i < 50; i++)
            {
                float a0 = i * 8f, a1 = (i + 1) * 8f;
                var prev = new Pose(Quaternion.AngleAxis(a0, Vector3.up) * r, Quaternion.AngleAxis(a0, Vector3.up));
                var cur = new Pose(Quaternion.AngleAxis(a1, Vector3.up) * r, Quaternion.AngleAxis(a1, Vector3.up));
                double d = GripControl.TwistAboutAxis(Vector3.up, prev, cur);
                Assert.That(d, Is.EqualTo(8.0).Within(1e-2), $"step {i}");
                total += d;
            }
            Assert.That(total, Is.EqualTo(400.0).Within(0.05));
        }

        [Test]
        public void SlideAlong_ProjectsOnTheDirection()
        {
            var pose = new Pose(new Vector3(0.03f, 0.5f, -0.02f), Quaternion.identity);
            Assert.That(GripControl.SlideAlong(Vector3.right, pose), Is.EqualTo(0.03f).Within(1e-6f));
            Assert.That(GripControl.SlideAlong(new Vector3(0f, 0f, -2f), pose), Is.EqualTo(0.02f).Within(1e-6f));
        }

        [Test]
        public void Inertia1D_CoastIsFrameRateIndependentAndSettlesToZero()
        {
            double Coast(double hz, out int frames)
            {
                var inertia = new Inertia1D(friction: 2.5, deceleration: 4.0);
                inertia.Fling(90.0);
                double x = 0;
                frames = 0;
                while (inertia.IsCoasting && frames < 100000) { x += inertia.Step(1.0 / hz); frames++; }
                Assert.That(inertia.Velocity, Is.EqualTo(0.0), "velocity exactly zero at rest");
                Assert.That(inertia.Step(1.0 / hz), Is.EqualTo(0.0), "no motion after settling");
                return x;
            }
            double x60 = Coast(60, out int f60);
            double x90 = Coast(90, out int f90);
            double x13 = Coast(13.7, out _);
            double expected = new Inertia1D(2.5, 4.0).CoastDistance(90.0);
            Assert.That(x60, Is.EqualTo(expected).Within(1e-9));
            Assert.That(x90, Is.EqualTo(expected).Within(1e-9));
            Assert.That(x13, Is.EqualTo(expected).Within(1e-9));
            Assert.That(f60, Is.LessThan(60 * 3), "settles within 3 s");
            Assert.That(expected, Is.GreaterThan(0.0).And.LessThan(90.0 / 2.5), "travels less than the friction-only distance");
            TestContext.WriteLine($"coast from 90/s: {expected:F6} units, {f60} frames at 60 Hz, {f90} at 90 Hz");
        }

        [Test]
        public void Inertia1D_DragEstimatesVelocityAndReleaseCoastsInThatDirection()
        {
            var inertia = new Inertia1D();
            inertia.BeginDrag();
            for (int i = 0; i < 60; i++) inertia.Drag(-0.5, 1.0 / 90.0);   // -45 units/s
            Assert.That(inertia.Velocity, Is.EqualTo(-45.0).Within(0.05));
            Assert.That(inertia.Step(1.0 / 90.0), Is.EqualTo(0.0), "no coasting while dragging");
            inertia.Release();
            Assert.That(inertia.IsCoasting, Is.True);
            Assert.That(inertia.Step(1.0 / 90.0), Is.LessThan(0.0), "coasts the way it was dragged");
            // Holding still for half a second before letting go leaves (almost) nothing to coast with.
            inertia.BeginDrag();
            for (int i = 0; i < 60; i++) inertia.Drag(-0.5, 1.0 / 90.0);
            for (int i = 0; i < 45; i++) inertia.Drag(0.0, 1.0 / 90.0);
            Assert.That(Math.Abs(inertia.Velocity), Is.LessThan(0.01));
        }
    }
}
