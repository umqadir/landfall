using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Landfall.Common;
using Landfall.Play;
using UnityEngine;

namespace Landfall.Editor.Trailer
{
    /// <summary>The trailer's takes, in trailer order. Times are UT around the new Moon of 2026 December 9 at 40 N 40 W,
    /// where every voyage starts.</summary>
    public static partial class TrailerShots
    {
        public static readonly TrailerShot[] All =
        {
            new OpenNight(),
            new PointStars(),
            new SkyGrabShot(),
            new Chronometer(),
            new GlobeRoll(),
            new SextantPickup(),
            new Scope(eyepiece: false),
            new Scope(eyepiece: true),
            new Fix(),
            new SunNoon(),
            new DemoDip(),
            new LostBell(),
            new ClosingWide(),
            // Inserts (TrailerShots.Inserts.cs).
            new InsReachSextant(),
            new InsMicrometer(),
            new InsTriggerMark(),
            new InsThreeNames(),
            new InsWheelSky(),
            new InsGlobeHand(),
            new InsShades(),
            new InsBell(),
            new InsSlipTouch(),
            new InsCue(),
        };

        public const string Place = "lat=40;lon=-40";
        /// <summary>Evening nautical twilight, Sun 9.5 degrees down: stars out, the horizon sharp.</summary>
        public const string Twilight = "utc=2026-12-09T20:05:00Z";
        public static readonly Vector3 Eye = new Vector3(0f, 1.62f, 0f);

        static Vector3 YawPitch(Vector3 boatDir, float roll = 0f) => Motion.Look(boatDir, roll);

        static (Vector3, Quaternion, float) LookAt(Vector3 from, Vector3 at, float fov, float roll = 0f) =>
            (from, Quaternion.LookRotation(at - from, Vector3.up) * Quaternion.Euler(0f, 0f, roll), fov);

        // ---------------------------------------------------------------- pointing helpers

        /// <summary>Plays the hand's pick rule (SkyPointing.UpdateHand: nothing below 4 degrees, keep the last pick
        /// inside its sticky cone, else the nearest navigational body or star in the cone, else the nearest named star)
        /// along an aim path, frame by frame. Returns the pick at t1 and the number of frames something else was named.</summary>
        static (SkyTarget last, int wrong) Simulate(Take k, Path3 path, SkyTarget start, SkyTarget target, float t0, float t1)
        {
            var w = k.World;
            var pick = start;
            int wrong = 0;
            float min = Mathf.Sin(SkyPointing.MinHandAltitudeDeg * Mathf.Deg2Rad);
            for (float t = t0; t <= t1 + 1e-4f; t += 1f / Take.Fps)
            {
                var dir = k.Boat.rotation * (Motion.Euler(path.At(t)) * Vector3.forward);
                if (dir.y < min) pick = SkyTarget.None;
                else if (!(pick.Kind != SkyTargetKind.None && w.IsVisible(pick)
                           && Vector3.Angle(dir, w.Direction(pick)) <= SkyPointing.HandConeDeg * SkyPointing.StickyFactor))
                {
                    if (w.Pick(dir, SkyPointing.HandConeDeg, true, out var nav)) pick = nav;
                    else if (w.Pick(dir, SkyPointing.HandConeDeg, false, out var any) && SkyPointing.LabelText(w, any).Length > 0) pick = any;
                    else pick = SkyTarget.None;
                }
                if (pick.Kind != SkyTargetKind.None && pick != target && pick != start) wrong++;
            }
            return (pick, wrong);
        }

        static readonly int[] Detours = { 0, 2, -2, 4, -4, 6, -6, 8, -8, 11, -11, 14, -14, 18, -18, 24, -24 };

        /// <summary>An aim that comes up from below the horizon (where a hand names nothing) and flicks onto a target,
        /// by the way (of several) that ends on the target and names least on the way.</summary>
        static Path3 Rise(Take k, Path3 before, Vector3 low, SkyTarget target, Vector3 aim, float t0, float t1)
        {
            Path3 best = null;
            int bestWrong = int.MaxValue;
            foreach (int d in Detours)
            foreach (float pitch in new[] { 1f, aim.y + 14f })
            {
                var p = Copy(before).Key(t0, low).Key(t1 - 0.32f, new Vector3(aim.x + d, pitch < aim.y ? pitch : pitch, aim.z)).Key(t1, aim, hold: true);
                var (last, wrong) = Simulate(k, p, SkyTarget.None, target, t0, t1 + 0.2f);
                if (last == target && wrong < bestWrong) { best = p; bestWrong = wrong; }
            }
            if (best == null) Debug.LogWarning("[Landfall] Trailer: no rise ends on " + k.World.Name(target));
            else Debug.Log($"[Landfall] Trailer: rise to {k.World.Name(target)} names others for {bestWrong} frames");
            return best ?? Copy(before).Key(t0, low).Key(t1, aim, hold: true);
        }

        /// <summary>An aim that swings from one star to another through the bend that ends on the target and names
        /// least on the way.</summary>
        static Path3 Swing(Take k, Path3 before, SkyTarget from, Vector3 a, SkyTarget target, Vector3 b, float t0, float t1)
        {
            Path3 best = null;
            int bestWrong = int.MaxValue;
            foreach (int d in Detours)
            {
                var mid = Vector3.Lerp(a, b, 0.5f) + new Vector3(0f, d, 0f);
                var p = Copy(before).Key(t0, a, hold: true).Key(0.5f * (t0 + t1), mid).Key(t1, b, hold: true);
                var (last, wrong) = Simulate(k, p, from, target, t0, t1 + 0.2f);
                if (last == target && wrong < bestWrong) { best = p; bestWrong = wrong; }
            }
            if (best == null) Debug.LogWarning("[Landfall] Trailer: no swing ends on " + k.World.Name(target));
            else Debug.Log($"[Landfall] Trailer: swing to {k.World.Name(target)} names others for {bestWrong} frames");
            return best ?? Copy(before).Key(t0, a, hold: true).Key(t1, b, hold: true);
        }

        static Path3 Copy(Path3 p) => p.Clone();

        // ---------------------------------------------------------------- 1

        /// <summary>Full night, no Moon: from the sea horizon with Sirius just up, rising to Orion.</summary>
        sealed class OpenNight : TrailerShot
        {
            public override string Name => "open-night";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T00:30:00Z;heading=125";
            public override float Seconds => 12f;
            public override float Fov => 50f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Moonless full night at 40 N 40 W, looking east-south-east. The frame starts low over the sea with Sirius and Procyon just risen, and rises slowly through Orion to Aldebaran."),
            };

            readonly Path3 m_Look = new Path3()
                .Key(0f, -6f, 6.5f, 0.4f)
                .Key(1.5f, -5.4f, 7.5f, 0.3f)
                .Key(6.5f, -2.5f, 18f, 0f)
                .Key(11f, 0.5f, 31f, -0.4f)
                .Key(12f, 0.8f, 32f, -0.4f);

            public override void Step(Take k, float t)
            {
                Head(k, t, new Vector3(0.1f, 1.64f, -0.05f), m_Look.At(t), seed: 3, sway: 0.5f);
                Park(k, k.Left);
                Park(k, k.Right);
            }
        }

        // ---------------------------------------------------------------- 2

        /// <summary>Deep twilight over the sunset: the right hand points at Vega, then swings to Altair. A second view
        /// from beside the globe shows each one's dot light.</summary>
        sealed class PointStars : TrailerShot
        {
            const int Vega = 49, Altair = 51;
            const float RiseAt = 1.0f, OnVega = 2.9f, SwingAt = 6.0f, OnAltair = 6.55f;
            public override string Name => "point-stars";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T20:20:00Z;heading=268";
            public override float Seconds => 12f;
            public override float Fov => 42f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Deep twilight, facing west over the last of the sunset. The right controller rises and points at Vega: the hairline pick and the name fade in. It holds, then swings to Altair, which is named in turn."),
                new View { Name = "point-stars-globe", Kind = View.Source.Camera, Pose = GlobePose,
                    Summary = "Same take, close on the glass globe from the west: Vega's dot lights and is named as the hand picks Vega, then Altair's as it picks Altair." },
            };

            Path3 m_Aim;
            Vector3 m_Mid;
            readonly Vector3 m_Look = new Vector3(0f, 31f, 0f);

            void Plan(Take k)
            {
                if (m_Aim != null) return;
                var a = YawPitch(k.SkyDir(SkyTarget.NavStar(Vega)), -14f);
                var b = YawPitch(k.SkyDir(SkyTarget.NavStar(Altair)), -14f);
                var low = new Vector3(a.x + 8f, -40f, -14f);
                var p = Rise(k, new Path3().Key(0f, low), low, SkyTarget.NavStar(Vega), a, RiseAt, OnVega);
                m_Aim = Swing(k, p, SkyTarget.NavStar(Vega), a, SkyTarget.NavStar(Altair), b, SwingAt, OnAltair).Key(12f, b);
                m_Mid = (k.SkyDir(SkyTarget.NavStar(Vega)) + k.SkyDir(SkyTarget.NavStar(Altair))).normalized;
            }

            (Vector3, Quaternion, float) GlobePose(Take k, float t)
            {
                Plan(k);
                // From above and behind the globe, on the player's side, looking down onto its western face.
                var c = k.ToBoat(k.Desk.Globe.Centre);
                var side = Vector3.ProjectOnPlane(m_Mid, Vector3.up).normalized;
                var at = c + m_Mid * Globe.Radius;
                var from = c + Vector3.up * 0.30f - side * 0.10f + Vector3.Cross(Vector3.up, side) * (0.03f - 0.02f * Motion.Ramp(t, 0f, 12f));
                return LookAt(from, at, 36f);
            }

            public override void Step(Take k, float t)
            {
                Plan(k);
                Head(k, t, Eye, m_Look + new Vector3(0.8f * Motion.Ramp(t, 0f, 12f), 0f, 0f), seed: 5, sway: 0.5f);
                Park(k, k.Left);
                // The hand rises into the lower right of the view and stays there while the aim moves.
                var held = Eye + Motion.Euler(m_Look) * new Vector3(0.19f, -0.10f, 0.44f);
                var pos = Vector3.Lerp(Take.RightParked, held, Motion.Ramp(t, RiseAt - 0.2f, OnVega - 0.2f));
                Hand(k.Right, t, pos, Motion.Euler(m_Aim.At(t)), seed: 11, tremor: 0.4f);
                k.Right.Release();
            }
        }

        // ---------------------------------------------------------------- 3

        /// <summary>The right hand grips Vega and drags the sky about the pole from dusk into deep twilight, then lets it coast.</summary>
        sealed class SkyGrabShot : TrailerShot
        {
            const int Vega = 49;
            const float GripOn = 1.7f, GripOff = 9.6f;
            public override string Name => "sky-grab";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:26:00Z;heading=318";
            public override float Seconds => 14f;
            public override float Fov => 55f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Civil dusk, looking north-west between Vega and the pole. The right controller points at Vega (named) and grips the sky: the pole ring and Vega's daily arc appear, and the drag wheels the stars about the pole while the dusk deepens toward night and more stars come out. On release the sky coasts to a stop."),
            };

            Vector3 m_Grab, m_Pole, m_Look;   // world, world, yaw/pitch/roll
            float m_Sign;
            readonly Path3 m_Turn = new Path3()
                .Key(GripOn, 0f, 0f, 0f, hold: true)
                .Key(GripOn + 1.4f, 1.5f, 0f, 0f)
                .Key(GripOn + 5.0f, 8.0f, 0f, 0f)
                .Key(GripOff, 12.3f, 0f, 0f)
                .Key(GripOff + 0.6f, 13.1f, 0f, 0f)
                .Key(14f, 13.4f, 0f, 0f);

            void Plan(Take k)
            {
                if (m_Pole != Vector3.zero) return;
                float lat = (float)k.World.LatitudeDeg * Mathf.Deg2Rad;
                m_Pole = new Vector3(0f, Mathf.Sin(lat), Mathf.Cos(lat));
                m_Grab = k.World.Direction(SkyTarget.NavStar(Vega));
                var turned = Quaternion.AngleAxis(1f, m_Pole) * m_Grab;
                m_Sign = Mathf.DeltaAngle(SkyGrab.HourPhase(m_Grab, m_Pole), SkyGrab.HourPhase(turned, m_Pole)) > 0f ? 1f : -1f;
                // Look between where Vega will be mid-drag and the pole, a little low so the horizon glow shows.
                var vegaMid = Quaternion.AngleAxis(m_Sign * 7f, m_Pole) * m_Grab;
                m_Look = YawPitch(k.DirToBoat((vegaMid + m_Pole).normalized)) + new Vector3(0f, -3f, 0f);
            }

            public override void Step(Take k, float t)
            {
                Plan(k);
                Head(k, t, Eye, m_Look + new Vector3(-1.5f * Motion.Ramp(t, GripOn, 14f), -1f * Motion.Ramp(t, GripOn, 14f), 0f), seed: 7, sway: 0.5f);
                Park(k, k.Left);
                // Aim: up from the hip onto Vega, then along Vega's daily circle as the hand drags.
                var dir = Quaternion.AngleAxis(m_Sign * m_Turn.At(t).x, m_Pole) * m_Grab;
                var aim = YawPitch(k.DirToBoat(dir), -14f);
                float up = Motion.Ramp(t, 0.1f, 1.4f);
                var low = new Vector3(aim.x + 10f, -40f, -10f);
                var held = Eye + Motion.Euler(m_Look) * new Vector3(0.20f, -0.16f, 0.45f);
                var drag = held + Motion.Euler(m_Look) * new Vector3(-0.06f, -0.03f, 0f) * Motion.Ramp(t, GripOn, GripOff + 0.5f);
                Hand(k.Right, t, Vector3.Lerp(Take.RightParked, drag, up), Motion.Euler(Vector3.Lerp(low, aim, up)), seed: 13, tremor: 0.4f);
                k.Right.Grip = t >= GripOn && t < GripOff ? 1f : 0f;
            }
        }

        // ---------------------------------------------------------------- 4

        /// <summary>Close on the chronometer's dial while the right hand spins the knurled wheel.</summary>
        sealed class Chronometer : TrailerShot
        {
            public override string Name => "chronometer";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:40:00Z;heading=289";
            public override float Seconds => 7f;
            public override float Fov => 46f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Leaning over the boxed chronometer at dusk. The right hand flicks the knurled wheel three times: the minute and hour hands sweep on through the evening, the clock stops (its lever swings to STOP) and the red chart lamp starts to come up as the time passes."),
            };

            static readonly float[] Strokes = { 1.0f, 2.3f, 3.6f };
            const float StrokeSeconds = 0.64f, ReleaseAt = 0.56f, Sweep = 80f;

            Vector3 m_Axis, m_Centre, m_GripPoint, m_Bowl, m_HeadAt;
            Quaternion m_HandRot;

            void Plan(Take k)
            {
                if (m_Axis != Vector3.zero) return;
                var c = k.Instruments.Chronometer;
                var pivot = c.Wheel.transform;
                m_Axis = k.DirToBoat(pivot.right);
                m_Centre = k.ToBoat(pivot.position);
                var bowl = c.GetComponentsInChildren<Transform>(true).First(x => x.name == "Bowl");
                m_Bowl = k.ToBoat(bowl.position);
                m_HandRot = Quaternion.LookRotation(new Vector3(0.25f, -0.55f, 1f), Vector3.up) * Quaternion.Euler(0f, 0f, -25f);
                m_GripPoint = k.GripAt(HandSide.Right, pivot.TransformPoint(new Vector3(0f, 0.012f, -0.02f)), m_HandRot);
                var toEye = (new Vector3(0.05f, 1.62f, 0.05f) - m_Bowl).normalized;
                m_HeadAt = m_Bowl + toEye * 0.30f;
            }

            // Wheel angle of the hand: each stroke turns it forward by Sweep, the hand going back between strokes.
            float Angle(float t, out bool grip)
            {
                grip = false;
                for (int i = 0; i < Strokes.Length; i++)
                {
                    float s = (t - Strokes[i]) / StrokeSeconds;
                    if (s < 0f) break;
                    if (s < 1f)
                    {
                        // Fastest mid-stroke, where the hand lets go so the wheel coasts on.
                        grip = s < ReleaseAt;
                        return Sweep * (s - Mathf.Sin(2f * Mathf.PI * s) / (2f * Mathf.PI));
                    }
                    float back = Strokes.Length > i + 1 ? Strokes[i + 1] - Strokes[i] - StrokeSeconds : 1f;
                    float r = (t - Strokes[i] - StrokeSeconds) / back;
                    if (r < 1f) return Sweep * (1f - Motion.Smooth(r));
                }
                return 0f;
            }

            public override void Step(Take k, float t)
            {
                Plan(k);
                var look = YawPitch(Vector3.Lerp(m_Bowl, m_Centre, 0.35f) - m_HeadAt);
                Head(k, t, m_HeadAt + new Vector3(0f, -0.006f, 0.01f) * Motion.Ramp(t, 0f, 7f), look, seed: 9, sway: 0.4f);
                Park(k, k.Left);
                float a = Angle(t, out bool grip);
                var turn = Quaternion.AngleAxis(a, m_Axis);
                var reach = Motion.Ramp(t, 0f, 0.9f);
                var pos = m_Centre + turn * (m_GripPoint - m_Centre);
                var away = pos + new Vector3(0.12f, -0.10f, -0.12f);
                Hand(k.Right, t, Vector3.Lerp(away, pos, reach), turn * m_HandRot, seed: 15, tremor: 0.4f);
                k.Right.Grip = grip ? 1f : 0f;
                if (t < 0.5f / Take.Fps || Mathf.Abs(t - 6.9f) < 0.5f / Take.Fps) k.Note("clock", k.World.ChronometerTime.ToString("HH:mm:ss"));
            }
        }

        // ---------------------------------------------------------------- 5

        /// <summary>The left hand rolls the globe 24 degrees toward the north-north-west, square to the Sun's bearing so
        /// the twilight stays as it is; the northern sky climbs. Seen from beside the globe.</summary>
        sealed class GlobeRoll : TrailerShot
        {
            const float GripOn = 2.2f, GripOff = 7.2f, From = -8f, Roll = -24f;
            public override string Name => "globe-roll";
            public override string Hooks => $"{Base};{Place};{Twilight};heading=338";
            public override float Seconds => 10f;
            public override IEnumerable<View> Views => new[]
            {
                new View { Name = Name, Kind = View.Source.Camera, Pose = CamPose,
                    Summary = "Nautical twilight, low behind the glass globe looking north-north-west over it to the sea. The left hand comes onto the glass and rolls the globe so the pin on top travels 24 degrees north-north-west: the whole sky re-tilts, the northern stars climb out of the sea and up out of frame. The roll is square to the Sun's bearing, so the twilight stays as it was." },
            };

            Vector3 m_Centre, m_Toward, m_Axis;

            void Plan(Take k)
            {
                if (m_Toward != Vector3.zero) return;
                m_Centre = k.ToBoat(k.Desk.Globe.Centre);
                float az = (float)Navigation.Azimuth(k.World, SkyTarget.Body(Landfall.Core.NavBody.Sun)) + 90f;
                m_Toward = k.DirToBoat(new Vector3(Mathf.Sin(az * Mathf.Deg2Rad), 0f, Mathf.Cos(az * Mathf.Deg2Rad)));
                m_Axis = Vector3.Cross(Vector3.up, m_Toward);
            }

            (Vector3, Quaternion, float) CamPose(Take k, float t)
            {
                Plan(k);
                var side = -m_Axis;
                var from = m_Centre - m_Toward * (0.46f - 0.03f * Motion.Ramp(t, 0f, 10f)) + Vector3.up * 0.19f + side * 0.07f;
                var at = from + Quaternion.AngleAxis(9f, m_Axis) * m_Toward;
                return LookAt(from, at, 55f);
            }

            // Direction from the centre at angle phi from the top toward the roll's heading (negative: back toward the camera).
            Vector3 On(float phiDeg) => Quaternion.AngleAxis(phiDeg, m_Axis) * Vector3.up;

            public override void Step(Take k, float t)
            {
                Plan(k);
                Head(k, t, Eye, YawPitch(m_Centre - Eye), seed: 21, sway: 0.5f);
                Park(k, k.Right);
                float phi = From + Roll * Motion.Ramp(t, GripOn + 0.2f, GripOff - 0.2f);
                const float r = Globe.Radius + 0.04f;
                var u = On(phi);
                // Palm down on the glass: the controller's ring up, its handle resting on the surface.
                var rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(-m_Toward, u).normalized, u) * Quaternion.Euler(-15f, 0f, 0f);
                var on = m_Centre + u * r;
                var lifted = m_Centre + On(From) * (r + 0.05f);
                var approach = Take.LeftParked + new Vector3(0.12f, 0.3f, 0.3f);
                Vector3 pos;
                if (t < GripOn) pos = Vector3.Lerp(Vector3.Lerp(approach, lifted, Motion.Ramp(t, 0.3f, GripOn - 0.4f)), on, Motion.Ramp(t, GripOn - 0.45f, GripOn - 0.05f));
                else if (t < GripOff + 0.2f) pos = on;
                else pos = Vector3.Lerp(on, on + u * 0.06f - m_Toward * 0.08f + Vector3.up * 0.04f, Motion.Ramp(t, GripOff + 0.2f, 10f));
                Hand(k.Left, t, pos, rot, seed: 23, tremor: t > GripOn && t < GripOff ? 0.1f : 0.4f);
                k.Left.Grip = t >= GripOn && t < GripOff ? 1f : 0f;
                if (t < 0.5f / Take.Fps || Mathf.Abs(t - GripOff) < 0.5f / Take.Fps)
                    k.Note("position", $"{k.World.LatitudeDeg:F1} {k.World.LongitudeDeg:F1}, Sun {k.World.Frame.SunAltTrueDeg:F1}");
            }
        }
    }
}
