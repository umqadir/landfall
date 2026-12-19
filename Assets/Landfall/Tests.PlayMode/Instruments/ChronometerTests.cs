using System;
using System.Collections;
using System.Linq;
using Landfall.Common;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// The chronometer driven by a simulated right controller: gripping and turning the scrub wheel moves World.Utc,
    /// stops the clock and raises TimeScrubbed; throwing the lever to RUN sets the clock running again.
    /// </summary>
    public sealed class ChronometerTests : MainSceneFixture
    {
        static readonly Vector3 k_RightStart = new Vector3(0.2f, 1.0f, 0.35f);
        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f);
        const float Millimetre = 0.001f;

        XRSimulatedController m_Right;

        static InstrumentsRoot Root => InstrumentsRoot.Instance;

        IEnumerator MoveHand(Vector3 world, Quaternion rotation, float grip)
        {
            var tracking = WorldToTracking(world, rotation);
            QueueController(m_Right, tracking.position, tracking.rotation, grip: grip);
            yield return WaitUntil(() => Vector3.Distance(Root.Right.Pose.position, world) < Millimetre, $"hand at {world}");
            yield return null;
        }

        // Grips at `start`, swings the hand about the axis through `pivot` by `degrees` in 5 degree steps, releases.
        IEnumerator Turn(GripControl control, Vector3 pivot, Vector3 axis, Vector3 start, float degrees)
        {
            var rot0 = Root.Right.Pose.rotation;
            yield return MoveHand(start, rot0, 0f);
            yield return MoveHand(start, rot0, 1f);
            yield return WaitUntil(() => control.IsHeld, control.name + " gripped");
            Assert.That(control.Holder, Is.SameAs(Root.Right));
            int steps = Mathf.CeilToInt(Mathf.Abs(degrees) / 5f);
            for (int i = 1; i <= steps; i++)
            {
                var q = Quaternion.AngleAxis(degrees * i / steps, axis);
                yield return MoveHand(pivot + q * (start - pivot), q * rot0, 1f);
            }
            var last = Root.Right.Pose;
            yield return MoveHand(last.position, last.rotation, 0f);
            yield return WaitUntil(() => !control.IsHeld, control.name + " released");
        }

        [UnityTest]
        public IEnumerator Wheel_ScrubsTimeAndStopsClock_LeverRunsItAgain()
        {
            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            m_Right = SimulatedController(right: true);
            QueueController(SimulatedController(right: false), k_LeftParked, Quaternion.identity);
            QueueController(m_Right, k_RightStart, Quaternion.identity);
            yield return WaitUntil(() => Root.Right.Modality == HandModality.Controller && Rig.RightController.activeInHierarchy,
                "right controller tracked and active");
            yield return WaitFrames(3);

            var chrono = Root.Chronometer;
            var world = World.Instance;
            Assert.That(chrono, Is.Not.Null, "InstrumentsRoot.Chronometer");
            Assert.That(world.TimeScale, Is.EqualTo(1.0), "clock runs at start");
            double scrubbed = 0;
            int events = 0;
            chrono.TimeScrubbed += s => { scrubbed += s; events++; };

            // Grip the front of the wheel rim and roll its top away from the player by 90 degrees: time goes forward.
            var wheel = chrono.Wheel.transform;
            var utc0 = world.Utc;
            yield return Turn(chrono.Wheel, wheel.position, wheel.right, wheel.position - wheel.forward * 0.035f, 90f);
            yield return WaitUntil(() => !chrono.Scrubbing, "wheel at rest");
            double moved = (world.Utc - utc0).TotalSeconds;
            Assert.That(events, Is.GreaterThan(0), "TimeScrubbed raised");
            Assert.That(scrubbed, Is.GreaterThan(18.0), "a quarter turn moves at least 90 x 0.2 s");
            Assert.That(moved, Is.EqualTo(scrubbed).Within(2.0), "World.Utc moved by what TimeScrubbed reported (+ real time before the stop)");
            Assert.That(world.TimeScale, Is.EqualTo(0.0), "scrubbing stops the clock");
            var stopped = world.Utc;
            yield return WaitFrames(10);
            Assert.That(world.Utc, Is.EqualTo(stopped), "time stands still while stopped");

            // Throw the lever from STOP (leaning right) to RUN (leaning left): counter-clockwise as the player sees it.
            yield return WaitUntil(() => chrono.Lever.colliders.Count > 0, "lever collider");
            var lever = chrono.Lever.transform;
            var tip = chrono.Lever.colliders.First().transform.position;
            yield return Turn(chrono.Lever, lever.position, lever.forward, tip, -ChronometerDevice.LeverStopDeg);
            Assert.That(world.TimeScale, Is.EqualTo(1.0), "lever at RUN sets TimeScale = 1");
            var running = world.Utc;
            float t0 = Time.time;
            yield return WaitUntil(() => Time.time - t0 > 0.2f, "0.2 s of play");
            Assert.That((world.Utc - running).TotalSeconds, Is.GreaterThan(0.1), "time runs again");
        }
    }
}
