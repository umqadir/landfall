using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using UnityEngine;

namespace Landfall.Editor.Trailer
{
    /// <summary>Inserts: short first-person takes, a controller doing one thing and the world answering in the same
    /// frame. Three to four seconds each; the edit uses one and a half to two and a half.</summary>
    public static partial class TrailerShots
    {
        // ---------------------------------------------------------------- i1

        /// <summary>The right hand reaches into the tray, grips and lifts the sextant out toward the eye.</summary>
        sealed class InsReachSextant : TrailerShot
        {
            const float GripOn = 0.85f;
            public override string Name => "ins-reach-sextant";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:53:00Z;heading=289";
            public override float Seconds => 3.5f;
            public override float Fov => 55f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Nautical twilight, leaning over the sextant's tray. The right controller is already reaching in; it closes on the frame and lifts the sextant straight up out of the tray and toward the eye in one quick move."),
            };

            Pose m_Home, m_Up;
            Vector3 m_Grab, m_From;
            Quaternion m_Rot;
            bool m_Planned;

            void Plan(Take k)
            {
                if (m_Planned) return;
                m_Planned = true;
                var home = k.Sextant.Body.HomeWorldPose;
                m_Home = new Pose(k.ToBoat(home.position), k.RotToBoat(home.rotation));
                var fwd = new Vector3(Mathf.Sin(-8f * Mathf.Deg2Rad), 0f, Mathf.Cos(-8f * Mathf.Deg2Rad));
                m_Up = new Pose(new Vector3(0.17f, 1.33f, 0.36f), Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(0f, 0f, 8f));
                m_Rot = Quaternion.Euler(62f, -25f, 0f);
                m_Grab = k.GripAt(HandSide.Right, k.Sextant.Body.colliders[0].bounds.center, m_Rot);
                m_From = m_Grab + new Vector3(0.07f, 0.12f, -0.13f);
            }

            public override void Step(Take k, float t)
            {
                Plan(k);
                Park(k, k.Left);
                // Leaning in over the tray, then straightening a little as the sextant comes up.
                var head = Vector3.Lerp(new Vector3(0.13f, 1.47f, 0.16f), new Vector3(0.08f, 1.53f, 0.08f), Motion.Ramp(t, 1.0f, 2.6f));
                var tray = m_Home.position + new Vector3(0f, 0.04f, 0f);
                var look = Vector3.Lerp(YawPitch(tray - head), YawPitch(m_Up.position - head) + new Vector3(0f, -4f, 0f), Motion.Ramp(t, 1.0f, 2.4f));
                Head(k, t, head, look, seed: 111, sway: 0.4f);
                if (t < GripOn)
                {
                    Hand(k.Right, t, Vector3.Lerp(m_From, m_Grab, Motion.Ramp(t, 0f, GripOn - 0.05f)), m_Rot, seed: 113, tremor: 0.3f);
                    k.Right.Grip = 0f;
                    return;
                }
                k.Right.Grip = 1f;
                if (!k.Sextant.Held) return;
                float a = Motion.Ramp(t, GripOn + 0.08f, 2.1f);
                var p = Vector3.Lerp(m_Home.position, m_Up.position, a);
                p.y += 0.05f * Mathf.Sin(Mathf.PI * a);
                var r = Quaternion.Slerp(m_Home.rotation, m_Up.rotation, Motion.Ramp(t, GripOn + 0.15f, 2.0f));
                SextantHand.Place(k, k.Right, p, r);
            }
        }

        // ---------------------------------------------------------------- i2

        /// <summary>Close on the magnifier over the micrometer drum while the thumbstick turns it; the twilight horizon
        /// beyond. Field of view 40 degrees: the drum is small.</summary>
        sealed class InsMicrometer : TrailerShot
        {
            public override string Name => "ins-micrometer";
            public override string Hooks => $"{Base};{Place};{Twilight};heading=250;sextant.reading=40.2";
            public override float Seconds => 3.5f;
            public override float Fov => 40f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Nautical twilight, the sextant held up close with its scale toward the eye and the sunset horizon beyond. The thumbstick turns the micrometer: through the round magnifier the drum's arcminute figures roll past the vernier, a detent per minute, through about a degree."),
            };

            static readonly Vector3 HeadAt = new Vector3(0.03f, 1.55f, 0.05f);
            Vector3 m_LensAt;
            Pose m_Body;

            public override IEnumerator Prepare(Take k)
            {
                Park(k, k.Left);
                k.HeadPosition = HeadAt;
                yield return SextantHand.PickUp(k, k.Right, HandSide.Right);
                var body = k.Sextant.Body.transform;
                var lens = body.GetComponentsInChildren<Transform>(true).First(x => x.name == "LensCentre");
                var lensInBody = body.InverseTransformPoint(lens.position);
                var d = Motion.Euler(new Vector3(-4f, -13f, 0f)) * Vector3.forward;
                m_LensAt = HeadAt + d * 0.10f;
                var y = Vector3.ProjectOnPlane(Vector3.up, d).normalized;
                var rot = Quaternion.LookRotation(Vector3.Cross(d, y), y);
                m_Body = new Pose(m_LensAt - rot * lensInBody, rot);
                for (int i = 0; i < 20; i++) { SextantHand.Place(k, k.Right, m_Body.position, m_Body.rotation); yield return null; }
            }

            public override void Step(Take k, float t)
            {
                Park(k, k.Left);
                Head(k, t, HeadAt, YawPitch(m_LensAt - HeadAt), seed: 121, sway: 0.2f);
                if (!k.Sextant.Held) return;
                k.Right.Grip = 1f;
                var drift = 0.0008f * Motion.Drift(123, t, 1.2f);
                SextantHand.Place(k, k.Right, m_Body.position + drift, m_Body.rotation);
                float on = Motion.Ramp(t, 0.25f, 0.8f) * (1f - Motion.Ramp(t, 3.0f, 3.25f));
                k.Right.Stick = new Vector2(on > 0.01f ? 0.16f + 0.84f * on : 0f, 0f);
            }
        }

        // ---------------------------------------------------------------- i3

        /// <summary>At the eye with Vega on the horizon: the trigger marks the sight, the sextant comes down and the head
        /// drops to the table, where the new slip lies.</summary>
        sealed class InsTriggerMark : TrailerShot
        {
            const int Vega = 49;
            const float Mark = 0.7f, Lower0 = 1.15f, Lower1 = 2.1f, Look0 = 1.3f, Look1 = 2.5f;
            public override string Name => "ins-trigger-mark";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:58:00Z;heading=288";
            public override float Seconds => 4f;
            public override float Fov => 55f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Nautical twilight, the sextant at the eye: in the round eyepiece Vega sits on the sea horizon. The trigger marks the sight (the game answers with a tone and a haptic tick; nothing changes in the eyepiece), the sextant comes down and the eyepiece closes, and the head drops to the table where Vega's new sight slip lies, worked."),
            };

            float m_Yaw;
            Pose? m_From;
            Vector3 m_Slips;

            public override IEnumerator Prepare(Take k)
            {
                m_Yaw = Navigation.BoatYaw(k.World, Navigation.Azimuth(k.World, SkyTarget.NavStar(Vega)));
                m_Slips = new Vector3(0.04f, 0.925f, 0.41f);
                Park(k, k.Left);
                k.HeadRotation = Quaternion.Euler(-0.05f, m_Yaw, 0f);
                yield return SextantHand.PickUp(k, k.Right, HandSide.Right);
                yield return SextantHand.Seat(k, k.Right);
                yield return Take.Frames(20);
                k.Sextant.SetReading(Navigation.StarHs(k.World, Vega));
            }

            public override void Step(Take k, float t)
            {
                var down = YawPitch(m_Slips - Eye) + new Vector3(0f, 9f, 0f);
                Head(k, t, Eye, Vector3.Lerp(new Vector3(m_Yaw, 0.05f, 0f), down, Motion.Ramp(t, Look0, Look1)), seed: 131, sway: 0.3f);
                Park(k, k.Left);
                if (!k.Sextant.Held) return;
                k.Right.Grip = 1f;
                k.Right.Trigger = Press.Between(t, Mark) ? 1f : 0f;
                if (t < Lower0)
                {
                    if (!k.Sextant.AtEye) { var e = SextantHand.AtEye(k); SextantHand.Place(k, k.Right, e.position, e.rotation); }
                    return;
                }
                if (m_From == null)
                {
                    var hand = new Pose(k.ToWorld(k.Right.Position), k.RotToWorld(k.Right.Rotation));
                    var body = Holdable.Compose(hand, k.Sextant.Body.HandOffset);
                    m_From = new Pose(k.ToBoat(body.position), k.RotToBoat(body.rotation));
                }
                var yaw = Quaternion.Euler(0f, m_Yaw, 0f);
                var low = Eye + yaw * new Vector3(0.24f, -0.33f, 0.28f);
                var lowRot = yaw * Quaternion.LookRotation(Quaternion.Euler(0f, 10f, 0f) * Vector3.forward, Vector3.up) * Quaternion.Euler(-20f, 0f, 12f);
                float a = Motion.Ramp(t, Lower0, Lower1);
                SextantHand.Place(k, k.Right, Vector3.Lerp(m_From.Value.position, low, a), Quaternion.Slerp(m_From.Value.rotation, lowRot, a));
            }
        }

        // ---------------------------------------------------------------- i4

        /// <summary>The right hand flicks from Altair to Vega to Deneb, about a second each: hairline and name each time.</summary>
        sealed class InsThreeNames : TrailerShot
        {
            const int Altair = 51, Vega = 49, Deneb = 53;
            const float OnA = 0.75f, SwingB = 1.45f, OnB = 1.85f, SwingC = 2.65f, OnC = 3.05f;
            public override string Name => "ins-three-names";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T20:20:00Z;heading=268";
            public override float Seconds => 4f;
            public override float Fov => 55f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Deep twilight over the west. The right controller, low in frame, flicks up onto Altair (hairline and name), then across to Vega, then up to Deneb, about a second each: each one named as the pointer lands."),
            };

            Path3 m_Aim, m_Head;
            float m_Pitch;

            void Plan(Take k)
            {
                if (m_Aim != null) return;
                var ta = SkyTarget.NavStar(Altair); var tb = SkyTarget.NavStar(Vega); var tc = SkyTarget.NavStar(Deneb);
                var a = YawPitch(k.SkyDir(ta), -14f);
                var b = YawPitch(k.SkyDir(tb), -14f);
                var c = YawPitch(k.SkyDir(tc), -14f);
                // Yaws on one branch (no wrap through 180).
                b.x = a.x + Mathf.DeltaAngle(a.x, b.x);
                c.x = b.x + Mathf.DeltaAngle(b.x, c.x);
                var low = new Vector3(a.x + 6f, -30f, -14f);
                var p = Rise(k, new Path3().Key(0f, low), low, ta, a, 0.1f, OnA);
                p = Swing(k, p, ta, a, tb, b, SwingB, OnB);
                m_Aim = Swing(k, p, tb, b, tc, c, SwingC, OnC).Key(4f, c);
                float mid = 0.5f * (Mathf.Min(a.x, Mathf.Min(b.x, c.x)) + Mathf.Max(a.x, Mathf.Max(b.x, c.x)));
                float Toward(float x) => mid + 0.3f * (x - mid);
                m_Head = new Path3().Key(0f, Toward(a.x), 0f, 0f).Key(OnA, Toward(a.x), 0f, 0f).Key(OnB, Toward(b.x), 0f, 0f).Key(OnC, Toward(c.x), 0f, 0f).Key(4f, Toward(c.x), 0f, 0f);
                m_Pitch = 0.5f * (Mathf.Min(a.y, Mathf.Min(b.y, c.y)) + Mathf.Max(a.y, Mathf.Max(b.y, c.y))) - 7f;
                Debug.Log($"[Landfall] Trailer: three names at yaw {a.x:F0}/{b.x:F0}/{c.x:F0}, pitch {a.y:F0}/{b.y:F0}/{c.y:F0}; head pitch {m_Pitch:F0}");
            }

            public override void Step(Take k, float t)
            {
                Plan(k);
                var look = new Vector3(m_Head.At(t).x, m_Pitch, 0f);
                Head(k, t, Eye, look, seed: 141, sway: 0.4f);
                Park(k, k.Left);
                var held = Eye + Motion.Euler(look) * new Vector3(0.19f, -0.15f, 0.42f);
                var pos = Vector3.Lerp(held + Motion.Euler(look) * new Vector3(0.05f, -0.12f, 0.02f), held, Motion.Ramp(t, 0f, 0.7f));
                Hand(k.Right, t, pos, Motion.Euler(m_Aim.At(t)), seed: 143, tremor: 0.3f);
                k.Right.Release();
            }
        }

        // ---------------------------------------------------------------- i5

        /// <summary>The right hand spins the chronometer wheel low in frame; above the stern the dusk sky wheels down
        /// into night.</summary>
        sealed class InsWheelSky : TrailerShot
        {
            static readonly float[] Strokes = { 0.45f, 1.35f, 2.25f };
            const float StrokeSeconds = 0.5f, ReleaseAt = 0.56f, Sweep = 90f;
            public override string Name => "ins-wheel-sky";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:25:00Z;heading=216";
            public override float Seconds => 4f;
            public override float Fov => 60f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Leaning over the sextant's tray beside the boxed chronometer at dusk, looking past its knurled wheel over the stern rail into the sunset. The right controller spins the wheel three times; with each spin the sky wheels: the afterglow sinks and fades, the stars over the sea slide down toward the horizon and more come out."),
            };

            Vector3 m_Axis, m_Centre, m_GripPoint, m_HeadAt, m_Look;
            Quaternion m_HandRot;

            void Plan(Take k)
            {
                if (m_Axis != Vector3.zero) return;
                var pivot = k.Instruments.Chronometer.Wheel.transform;
                m_Axis = k.DirToBoat(pivot.right);
                m_Centre = k.ToBoat(pivot.position);
                m_HandRot = Quaternion.LookRotation(new Vector3(0.25f, -0.55f, 1f), Vector3.up) * Quaternion.Euler(0f, 0f, -25f);
                m_GripPoint = k.GripAt(HandSide.Right, pivot.TransformPoint(new Vector3(0f, 0.012f, -0.02f)), m_HandRot);
                // Above the sextant's tray (which would otherwise hide the wheel), the wheel low in frame.
                m_HeadAt = m_Centre + new Vector3(-0.12f, 0.24f, -0.27f);
                var yp = YawPitch(m_Centre - m_HeadAt);
                m_Look = new Vector3(yp.x - 4f, yp.y + 20f, 0f);
                Debug.Log($"[Landfall] Trailer: wheel-sky looks at true azimuth {k.World.BoatHeadingDeg + m_Look.x:F0}, pitch {m_Look.y:F0}");
            }

            float Angle(float t, out bool grip)
            {
                grip = false;
                for (int i = 0; i < Strokes.Length; i++)
                {
                    float s = (t - Strokes[i]) / StrokeSeconds;
                    if (s < 0f) break;
                    if (s < 1f)
                    {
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
                Head(k, t, m_HeadAt, m_Look, seed: 151, sway: 0.3f);
                Park(k, k.Left);
                float a = Angle(t, out bool grip);
                var turn = Quaternion.AngleAxis(a, m_Axis);
                var pos = m_Centre + turn * (m_GripPoint - m_Centre);
                var away = pos + new Vector3(0.06f, -0.05f, -0.07f);
                Hand(k.Right, t, Vector3.Lerp(away, pos, Motion.Ramp(t, 0f, 0.4f)), turn * m_HandRot, seed: 153, tremor: 0.3f);
                k.Right.Grip = grip ? 1f : 0f;
                if (t < 0.5f / Take.Fps || Mathf.Abs(t - 3.9f) < 0.5f / Take.Fps)
                    k.Note("clock", $"{k.World.ChronometerTime:HH:mm:ss}, Sun {k.World.Frame.SunAltTrueDeg:F1}");
            }
        }

        // ---------------------------------------------------------------- i6

        /// <summary>Crouched behind the globe: the left hand grips the glass and rolls it; the pin stays on top and the
        /// sky ahead climbs. Rolled square to the Sun's bearing so the twilight holds.</summary>
        sealed class InsGlobeHand : TrailerShot
        {
            const float GripOn = 0.7f, GripOff = 3.2f, From = -6f, Roll = -22f;
            public override string Name => "ins-globe-hand";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:58:00Z;heading=6";
            public override float Seconds => 4f;
            public override float Fov => 55f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Nautical twilight, crouched behind the glass globe looking over it to the sea. The left controller comes down onto the glass, grips and rolls it toward the player: the boat pin stays on top while the sky behind tilts, the stars ahead climbing twenty degrees out of the sea."),
            };

            Vector3 m_Centre, m_Toward, m_Axis, m_HeadAt;

            void Plan(Take k)
            {
                if (m_Toward != Vector3.zero) return;
                m_Centre = k.ToBoat(k.Desk.Globe.Centre);
                float az = (float)Navigation.Azimuth(k.World, SkyTarget.Body(NavBody.Sun)) + 90f;
                m_Toward = k.DirToBoat(new Vector3(Mathf.Sin(az * Mathf.Deg2Rad), 0f, Mathf.Cos(az * Mathf.Deg2Rad)));
                m_Axis = Vector3.Cross(Vector3.up, m_Toward);
                m_HeadAt = m_Centre - m_Toward * 0.48f + Vector3.up * 0.15f;
                Debug.Log($"[Landfall] Trailer: globe-hand head at {m_HeadAt}, looking boat yaw {YawPitch(m_Toward).x:F0}");
            }

            Vector3 On(float phiDeg) => Quaternion.AngleAxis(phiDeg, m_Axis) * Vector3.up;

            public override void Step(Take k, float t)
            {
                Plan(k);
                Head(k, t, m_HeadAt, YawPitch(m_Toward) + new Vector3(0f, -7f, 0f), seed: 161, sway: 0.3f);
                Park(k, k.Right);
                float phi = From + Roll * Motion.Ramp(t, GripOn + 0.1f, GripOff - 0.1f);
                const float r = Globe.Radius + 0.04f;
                var u = On(phi);
                var rot = Quaternion.LookRotation(Vector3.ProjectOnPlane(-m_Toward, u).normalized, u) * Quaternion.Euler(-15f, 0f, 0f);
                var on = m_Centre + u * r;
                var lifted = m_Centre + On(From) * (r + 0.07f) - m_Toward * 0.04f;
                Vector3 pos;
                if (t < GripOn) pos = Vector3.Lerp(lifted, on, Motion.Ramp(t, 0f, GripOn - 0.05f));
                else if (t < GripOff + 0.1f) pos = on;
                else pos = Vector3.Lerp(on, on + u * 0.06f - m_Toward * 0.06f, Motion.Ramp(t, GripOff + 0.1f, 4f));
                Hand(k.Left, t, pos, rot, seed: 163, tremor: t > GripOn && t < GripOff ? 0.1f : 0.3f);
                k.Left.Grip = t >= GripOn && t < GripOff ? 1f : 0f;
                if (t < 0.5f / Take.Fps || Mathf.Abs(t - GripOff) < 0.5f / Take.Fps)
                    k.Note("position", $"{k.World.LatitudeDeg:F1} {k.World.LongitudeDeg:F1}, Sun {k.World.Frame.SunAltTrueDeg:F1}");
            }
        }

        // ---------------------------------------------------------------- i7

        /// <summary>Noon, the sextant at the eye: the unshaded Sun whites out the eyepiece; the face buttons click the
        /// shades in and the Sun becomes a clean disc.</summary>
        sealed class InsShades : TrailerShot
        {
            const float Shade1 = 0.8f, Shade2 = 1.15f, Shade3 = 1.5f, HorizonShade = 1.85f;
            public override string Name => "ins-shades";
            public override string Hooks => $"{Base};{Place};utc={SunNoon.Start:yyyy-MM-ddTHH:mm:ss}Z;heading=180";
            public override float Seconds => 3.5f;
            public override float Fov => 50f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Local noon, facing south, the sextant at the eye (the holding controller is hidden while it holds). The unshaded Sun whites out the round eyepiece; the face buttons click three index shades and a horizon shade in, a click each, and the glare resolves into a clean Sun disc over the horizon."),
            };

            float m_Yaw;

            public override IEnumerator Prepare(Take k)
            {
                m_Yaw = Navigation.BoatYaw(k.World, Navigation.Azimuth(k.World, SkyTarget.Body(NavBody.Sun)));
                Step(k, 0f);
                yield return SextantHand.PickUp(k, k.Right, HandSide.Right);
                yield return SextantHand.Seat(k, k.Right);
                k.Sextant.SetReading(Navigation.LowerLimbHs(k.World, NavBody.Sun) - 0.35);
            }

            public override void Step(Take k, float t)
            {
                Head(k, t, Eye, new Vector3(m_Yaw, 0.05f, 0f), seed: 171, sway: 0.35f);
                Park(k, k.Left);
                if (!k.Sextant.Held) return;
                k.Right.Grip = 1f;
                if (!k.Sextant.AtEye) { var e = SextantHand.AtEye(k); SextantHand.Place(k, k.Right, e.position, e.rotation); }
                k.Right.Primary = Press.Between(t, Shade1, 0.1f) || Press.Between(t, Shade2, 0.1f) || Press.Between(t, Shade3, 0.1f);
                k.Right.Secondary = Press.Between(t, HorizonShade, 0.1f);
            }
        }

        // ---------------------------------------------------------------- i8

        /// <summary>Beat 8 with a fix: the left hand strikes the bell; the error in nautical miles appears over it.</summary>
        sealed class InsBell : TrailerShot
        {
            const float Strike = 1.2f;
            public override string Name => "ins-bell";
            public override string Hooks => $"{Base};utc=2026-12-09T12:00:00Z;beat=8";
            public override float Seconds => 3.5f;
            public override float Fov => 50f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Beat 8, lost: three sights worked to a fix. Close over the brass bell, which carries the soft cue glow; the left controller comes in and strikes it, the bell swings and rings, and the fix error in nautical miles appears above it."),
            };

            Vector3 m_Bell, m_Head, m_Focus;
            Quaternion m_Rot;

            public override IEnumerator Prepare(Take k)
            {
                yield return LostFix(k);
                var pivot = k.Voyage.Bell.Grip.transform;
                m_Rot = Quaternion.LookRotation(new Vector3(0.35f, -0.7f, 0.65f), Vector3.up) * Quaternion.Euler(0f, 0f, 20f);
                m_Bell = k.GripAt(HandSide.Left, pivot.TransformPoint(new Vector3(0f, 0.03f, 0f)), m_Rot);
                var bell = k.ToBoat(k.Voyage.Bell.transform.position);
                m_Head = bell + new Vector3(0.11f, 0.27f, -0.19f);
                m_Focus = bell + new Vector3(0f, 0.065f, 0f);
                Step(k, 0f);
            }

            public override void Step(Take k, float t)
            {
                Park(k, k.Right);
                Head(k, t, m_Head + new Vector3(0f, 0f, 0.015f) * Motion.Ramp(t, 1.4f, 3.5f), YawPitch(m_Focus - m_Head), seed: 181, sway: 0.4f);
                var away = m_Bell + new Vector3(-0.13f, 0.08f, -0.04f);
                Vector3 pos = t < Strike ? Vector3.Lerp(away, m_Bell, Motion.Ramp(t, 0.35f, Strike))
                    : Vector3.Lerp(m_Bell, away + new Vector3(-0.03f, 0.03f, 0f), Motion.Ramp(t, Strike + 0.25f, Strike + 1.4f));
                Hand(k.Left, t, pos, m_Rot, seed: 183, tremor: 0.3f);
                k.Left.Grip = Press.Between(t, Strike, 0.25f) ? 1f : 0f;
            }
        }

        // ---------------------------------------------------------------- i9

        /// <summary>The controller's tip touches a slip's dip line: the plumb line and the dipping sight line appear.</summary>
        sealed class InsSlipTouch : TrailerShot
        {
            const float Touch = 1.0f;
            public override string Name => "ins-slip-touch";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:58:00Z;heading=289;sights=demo";
            public override float Seconds => 3.5f;
            public override float Fov => 50f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Nautical twilight at the table, three worked sight slips. The right controller comes down and its tip touches the Dip line of a slip: a plumb line from eye height to the sea and a sight line dipping to the horizon appear beside the player, and a magnified window on the horizon opens above the slip."),
            };

            Vector3 m_Row, m_Tip;
            readonly Quaternion m_Rot = Quaternion.LookRotation(new Vector3(-0.2f, -0.75f, 0.55f), Vector3.up) * Quaternion.Euler(0f, 0f, 12f);

            public override IEnumerator Prepare(Take k)
            {
                var slips = k.Desk.Slips;
                yield return Take.Until(() => slips.Count >= 3, "three slips");
                yield return Take.Frames(10);
                int best = -1;
                for (int i = 0; i < slips.Count; i++)
                    if (slips.IsInView(i) && (best < 0 || slips.RowCentre(i, SlipRowKind.Dip).x > slips.RowCentre(best, SlipRowKind.Dip).x)) best = i;
                m_Row = k.ToBoat(slips.RowCentre(best, SlipRowKind.Dip));
                m_Tip = slips.TipOffset;
            }

            public override void Step(Take k, float t)
            {
                Park(k, k.Left);
                var head = new Vector3(0.02f, 1.60f, -0.08f);
                var look = YawPitch(m_Row + new Vector3(0.13f, 0.19f, 0.22f) - head);
                Head(k, t, head, look, seed: 191, sway: 0.4f);
                var touch = m_Row + Vector3.up * 0.0015f - m_Rot * m_Tip;
                var above = touch + new Vector3(0.05f, 0.09f, -0.06f);
                var pos = Vector3.Lerp(above + new Vector3(0.04f, 0.04f, -0.05f), above, Motion.Ramp(t, 0f, 0.5f));
                pos = Vector3.Lerp(pos, touch, Motion.Ramp(t, 0.5f, Touch));
                Hand(k.Right, t, pos, m_Rot, seed: 193, tremor: t > Touch ? 0.08f : 0.3f);
            }
        }

        // ---------------------------------------------------------------- i10

        /// <summary>Beat 4 starts: the soft cue glow on the sextant in its tray, and the ghost controller shows the
        /// gesture once (grip it, raise it to the eye).</summary>
        sealed class InsCue : TrailerShot
        {
            const float GhostAt = 0.3f;
            public override string Name => "ins-cue";
            public override string Hooks => $"{Base};utc=2026-12-09T12:00:00Z;beat=4";
            public override float Seconds => 4f;
            public override float Fov => 55f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Beat 4 (measure Polaris) at evening twilight: the sextant in its tray carries the voyage's soft, breathing cue glow. A translucent ghost controller drifts in, closes on the sextant and lifts a ghost of the gesture up toward the eye, once, and fades."),
            };

            public override IEnumerator Prepare(Take k)
            {
                yield return Take.Until(() => k.Voyage.Beat == 4 && !k.Voyage.IsTransitioning, "beat 4");
                k.Voyage.Ghost.FirstDelaySeconds = 1e6f;
                yield return Take.Frames(60);
            }

            public override void Step(Take k, float t)
            {
                ParkHidden(k.Left, -0.3f);
                ParkHidden(k.Right, 0.3f);
                Head(k, t, Eye, new Vector3(36f, -34f, 0f) + new Vector3(0f, 6f, 0f) * Motion.Ramp(t, 1.6f, 3.4f), seed: 201, sway: 0.4f);
                if (t >= GhostAt && k.Voyage.Ghost.FirstDelaySeconds > 1f)
                {
                    k.Voyage.Ghost.FirstDelaySeconds = 0f;
                    k.Note("ghost");
                }
            }
        }
    }
}
