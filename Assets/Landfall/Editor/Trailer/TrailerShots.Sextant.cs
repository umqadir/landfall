using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using UnityEngine;

namespace Landfall.Editor.Trailer
{
    public static partial class TrailerShots
    {
        // ---------------------------------------------------------------- 6

        /// <summary>Beat 5's cue on the sextant; the right hand lifts it, shows the two lines of sight, then the arc and
        /// the magnified drum close up.</summary>
        sealed class SextantPickup : TrailerShot
        {
            const float GripOn = 1.9f;
            public override string Name => "sextant-pickup";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:53:00Z;heading=289;sextant.reading=44.5";
            public override float Seconds => 12f;
            public override float Fov => 55f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Nautical twilight. The right hand reaches into the tray and lifts the sextant, then holds it out: its two faint lines of sight leave it, one level to the horizon, one up through the index mirror 44.5 degrees higher. Then a close pass along the graduated arc to the magnifier over the micrometer drum."),
            };

            Transform m_Model, m_Lens;
            Pose m_Home, m_Out, m_Read;
            Vector3 m_ArcA, m_ArcB, m_LensAt;

            void Plan(Take k)
            {
                if (m_Model != null) return;
                var body = k.Sextant.Body.transform;
                m_Model = body.Find("Model");
                m_Lens = m_Model.GetComponentsInChildren<Transform>(true).First(x => x.name == "LensCentre");
                var home = k.Sextant.Body.HomeWorldPose;
                m_Home = new Pose(k.ToBoat(home.position), k.RotToBoat(home.rotation));
                var fwd = new Vector3(Mathf.Sin(-8f * Mathf.Deg2Rad), 0f, Mathf.Cos(-8f * Mathf.Deg2Rad));
                m_Out = new Pose(new Vector3(0.12f, 1.45f, 0.40f), Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(0f, 0f, 6f));
                // Reading pose: the scale side toward the eye, the middle of the arc 26 cm in front of and below it.
                var eye = Eye;
                var target = eye + new Vector3(0.03f, -0.17f, 0.24f);
                var x = (target - eye).normalized;
                var y = Vector3.ProjectOnPlane(Vector3.up, x).normalized;
                var rot = Quaternion.LookRotation(Vector3.Cross(x, y), y);
                var arcMiddle = new Vector3(0.0327f, 0.058f - 0.15f, 0.093f);
                m_Read = new Pose(target - rot * ModelToBody(k, arcMiddle), rot);
            }

            // A point in the model's frame, in the body's frame (the model sits in the body with an offset).
            Vector3 ModelToBody(Take k, Vector3 p) => k.Sextant.Body.transform.InverseTransformPoint(m_Model.TransformPoint(p));

            // A point on the arc's graduations at a reading, BoatRoot space, given the body pose.
            Vector3 Arc(Take k, Pose body, float readingDeg)
            {
                float phi = (-27f + readingDeg * 0.5f) * Mathf.Deg2Rad;
                var p = new Vector3(0.0327f, 0.058f, 0.093f) + 0.152f * new Vector3(0f, -Mathf.Cos(phi), Mathf.Sin(phi));
                return body.position + body.rotation * ModelToBody(k, p);
            }

            Pose Body(float t)
            {
                if (t < GripOn) return m_Home;
                float a = Motion.Ramp(t, GripOn + 0.1f, 3.7f), b = Motion.Ramp(t, 5.0f, 6.5f);
                var p = Vector3.Lerp(Vector3.Lerp(m_Home.position, m_Out.position, a), m_Read.position, b);
                // Up out of the tray before swinging round.
                p.y += 0.06f * Mathf.Sin(Mathf.PI * a) * (1f - b);
                var r = Quaternion.Slerp(Quaternion.Slerp(m_Home.rotation, m_Out.rotation, Motion.Ramp(t, GripOn + 0.3f, 3.5f)), m_Read.rotation, b);
                return new Pose(p, r);
            }

            public override void Step(Take k, float t)
            {
                Plan(k);
                Park(k, k.Left);
                var body = Body(t);
                // Head: down at the tray, up to the lines of sight, then in close along the arc to the magnifier.
                var tray = m_Home.position + new Vector3(0f, 0.04f, 0f);
                var arcLow = Arc(k, m_Read, 12f);
                var lens = k.ToBoat(m_Lens.position);
                Vector3 headPos = Vector3.Lerp(Eye, new Vector3(0.04f, 1.50f, 0.12f), Motion.Ramp(t, 6.0f, 10.4f));
                Vector3 look;
                if (t < 3.0f) look = YawPitch(tray - headPos);
                else look = YawPitch(new Vector3(0f, 0.05f, 1f));
                float toLines = Motion.Ramp(t, 2.2f, 3.8f);
                var down = YawPitch(tray - headPos);
                var ahead = new Vector3(5f, -4f, 0f);
                var reading = Vector3.Lerp(YawPitch(arcLow - headPos), YawPitch(lens + new Vector3(0f, 0.004f, 0f) - headPos), Motion.Ramp(t, 7.0f, 10.6f));
                look = Vector3.Lerp(Vector3.Lerp(down, ahead, toLines), reading, Motion.Ramp(t, 5.0f, 6.8f));
                Head(k, t, headPos, look, seed: 31, sway: t > 5f ? 0.25f : 0.5f);

                if (t < GripOn)
                {
                    // The hand reaches in over the tray and closes on the frame.
                    var rot = Quaternion.Euler(62f, -25f, 0f);
                    var grab = k.GripAt(HandSide.Right, k.Sextant.Body.colliders[0].bounds.center, rot);
                    var from = grab + new Vector3(0.10f, 0.16f, -0.18f);
                    Hand(k.Right, t, Vector3.Lerp(from, grab, Motion.Ramp(t, 0.2f, GripOn - 0.1f)), rot, seed: 33, tremor: 0.3f);
                    k.Right.Grip = 0f;
                    return;
                }
                k.Right.Grip = 1f;
                if (k.Sextant.Held) SextantHand.Place(k, k.Right, body.position, body.rotation);
            }
        }

        // ---------------------------------------------------------------- 7 and 8

        /// <summary>
        /// Vega in nautical twilight. The sextant comes to the eye and seats; the coarse arm brings Vega down into the
        /// field, past the horizon and back; the micrometer brings her down detent by detent until she touches the
        /// horizon; the trigger marks the sight. Written as the player sees it (scope) and, from the same take, the
        /// globe's ghost circle from beside the globe (ghost-circle); a second take writes the scope texture itself at
        /// 2560 px (scope-eyepiece).
        /// </summary>
        sealed class Scope : TrailerShot
        {
            public const float Mark = 11.0f;
            const float Coarse0 = 3.0f, Coarse1 = 4.4f, Fine0 = 4.9f, Fine1 = 10.1f;
            const double Above = 1.6;   // degrees above the horizon where the micrometer takes over
            const int Vega = 49;
            readonly bool m_Eyepiece;

            public Scope(bool eyepiece) => m_Eyepiece = eyepiece;

            public override string Name => m_Eyepiece ? "scope-eyepiece" : "scope";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:55:00Z;heading=288" + (m_Eyepiece ? ";scope.res=2560" : "");
            public override float Seconds => 16f;
            public override float Fov => 50f;

            public override IEnumerable<View> Views => m_Eyepiece
                ? new[] { new View { Name = Name, Kind = View.Source.Scope, From = 2.8f, CropWidth = 0.5f, CropCentreY = 0.55f,
                    Summary = "Through the eyepiece (the middle of the sextant's scope image, 2560 px across the full field): Vega drops into the field from above as the arm swings, then the micrometer brings her down over five seconds until she touches the sea horizon, and the sight is marked." } }
                : new[]
                {
                    View.Head(Name, "Nautical twilight, facing Vega. The sextant, held low with its lines of sight, comes up to the eye and seats: the round eyepiece portal opens. The coarse arm drops Vega into the field; the micrometer (a detent per arcminute) brings her down over five seconds until she kisses the horizon, and the trigger marks the sight."),
                    new View { Name = "ghost-circle", Kind = View.Source.Camera, From = 3.4f, To = 12.2f,
                        Summary = "Beside the glass globe while the sextant arm moves (same take as scope): the ghost circle of equal altitude for Vega appears and sweeps in toward the boat pin as the arm swings, creeps onto it as the micrometer turns, and at the mark the sight's own inked circle locks in through the pin." },
                };

            readonly ArmDriver m_Arm = new ArmDriver();
            double m_R0 = double.NaN, m_Start;
            float m_Yaw;
            Pose m_Low, m_InHead;
            Vector3 m_GlobeTop, m_Toward;

            public override IEnumerator Prepare(Take k)
            {
                m_Yaw = Navigation.BoatYaw(k.World, Navigation.Azimuth(k.World, SkyTarget.NavStar(Vega)));
                var fwd = Quaternion.Euler(0f, m_Yaw, 0f) * Vector3.forward;
                m_Low = new Pose(Eye + Quaternion.Euler(0f, m_Yaw, 0f) * new Vector3(0.12f, -0.21f, 0.36f),
                    Quaternion.LookRotation(Quaternion.Euler(0f, 6f, 0f) * fwd, Vector3.up) * Quaternion.Euler(-4f, 0f, 5f));
                Step(k, 0f);
                yield return SextantHand.PickUp(k, k.Right, HandSide.Right);
                for (int i = 0; i < 10; i++) { SextantHand.Place(k, k.Right, m_Low.position, m_Low.rotation); yield return null; }
                m_R0 = Navigation.StarHs(k.World, Vega) - 5.4;
                k.Sextant.SetReading(m_R0);
                var g = k.Desk.Globe;
                m_GlobeTop = k.ToBoat(g.Centre) + Vector3.up * Globe.Radius;
                m_Toward = k.DirToBoat(k.World.Direction(SkyTarget.NavStar(Vega)));
            }

            double Want(Take k, float t)
            {
                double target = Navigation.StarHs(k.World, Vega);
                if (t < Coarse0) return m_R0;
                if (t < Coarse1) return m_R0 + (target - Above - m_R0) * Motion.Ramp(t, Coarse0, Coarse1);
                if (t < Fine0) return target - Above;
                // Steady through the middle, slowing for the touch.
                float s = Mathf.Clamp01((t - Fine0) / (Fine1 - Fine0));
                double f = s < 0.15f ? 0.5 * s * s / 0.15 : s < 0.65f ? 0.075 + (s - 0.15) : 0.575 + 0.175 * (1.0 - Mathf.Pow(1f - (s - 0.65f) / 0.35f, 2f));
                return target - Above * (1.0 - f / 0.75);
            }

            public override void Step(Take k, float t)
            {
                var look = new Vector3(m_Yaw, 0.05f, 0f);
                Head(k, t, Eye, look, seed: 41, sway: 0.35f);
                Park(k, k.Left);

                // Ghost-circle camera: beside the globe, looking down across the pin toward Vega's side.
                var across = Vector3.ProjectOnPlane(m_Toward, Vector3.up).normalized;
                var side = Vector3.Cross(Vector3.up, across);
                float dolly = Motion.Ramp(t, 3.4f, 12.2f);
                k.CamPosition = m_GlobeTop - across * (0.15f - 0.02f * dolly) + side * 0.05f + Vector3.up * (0.17f - 0.015f * dolly);
                k.CamRotation = Quaternion.LookRotation(m_GlobeTop + across * 0.035f - k.CamPosition, Vector3.up);
                k.CamFov = 40f;

                if (!k.Sextant.Held) return;
                k.Right.Grip = 1f;
                // Up to the eye; once seated the hand stays where it is relative to the head.
                if (!k.Sextant.AtEye || t < 3f)
                {
                    var eye = SextantHand.AtEye(k);
                    float a = Motion.Ramp(t, 1.0f, 2.7f);
                    var p = Vector3.Lerp(m_Low.position, eye.position, a);
                    p.y += 0.04f * Mathf.Sin(Mathf.PI * a);
                    var r = Quaternion.Slerp(m_Low.rotation, eye.rotation, Motion.Ramp(t, 1.0f, 2.2f));
                    SextantHand.Place(k, k.Right, p, r);
                }
                if (t < Coarse0 || t > Mark - 0.3f) { k.Right.Stick = Vector2.zero; m_Arm.Reset(); }
                else k.Right.Stick = m_Arm.Stick(k.Sextant.ReadingDeg, Want(k, t));
                k.Right.Trigger = Press.Between(t, Mark) ? 1f : 0f;
            }
        }

        // ---------------------------------------------------------------- 10

        /// <summary>Local noon: the unshaded Sun whites out the eyepiece; two index shades go in and the micrometer
        /// brings the lower limb down to the horizon; the sight is marked.</summary>
        sealed class SunNoon : TrailerShot
        {
            const float Shade1 = 1.3f, Shade2 = 1.7f, Shade3 = 2.1f, HorizonShade = 2.5f, Fine0 = 3.0f, Fine1 = 6.2f, Mark = 6.8f;
            public override string Name => "sun-noon";
            public override string Hooks => $"{Base};{Place};utc={Start:yyyy-MM-ddTHH:mm:ss}Z;heading=180";
            public override float Seconds => 9f;
            public override float Fov => 50f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Local noon, facing south, the sextant at the eye. Unshaded, the Sun whites out the eyepiece; three index shades and a horizon shade click in and the disc appears; the micrometer brings the Sun's lower limb down to the horizon and the trigger marks the noon sight."),
            };

            /// <summary>Half a minute before the Sun's meridian passage on 2026-12-09 at 40 W.</summary>
            internal static DateTime Start
            {
                get
                {
                    double transit = MeridianPassage.TransitUt(NavBody.Sun, UtTime.FromCalendar(2026, 12, 9, 12, 0, 0.0) + 40.0 / 360.0, -40.0);
                    var t = UtTime.ToDateTime(transit).AddSeconds(-30);
                    return new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second, DateTimeKind.Utc);
                }
            }

            readonly ArmDriver m_Arm = new ArmDriver();
            float m_Yaw;
            double m_R0;

            public override IEnumerator Prepare(Take k)
            {
                m_Yaw = Navigation.BoatYaw(k.World, Navigation.Azimuth(k.World, SkyTarget.Body(NavBody.Sun)));
                Step(k, 0f);
                yield return SextantHand.PickUp(k, k.Right, HandSide.Right);
                yield return SextantHand.Seat(k, k.Right);
                m_R0 = Navigation.LowerLimbHs(k.World, NavBody.Sun) - 0.45;
                k.Sextant.SetReading(m_R0);
            }

            public override void Step(Take k, float t)
            {
                Head(k, t, Eye, new Vector3(m_Yaw, 0.05f, 0f), seed: 51, sway: 0.35f);
                Park(k, k.Left);
                if (!k.Sextant.Held) return;
                k.Right.Grip = 1f;
                if (!k.Sextant.AtEye) { var e = SextantHand.AtEye(k); SextantHand.Place(k, k.Right, e.position, e.rotation); }
                k.Right.Primary = Press.Between(t, Shade1, 0.1f) || Press.Between(t, Shade2, 0.1f) || Press.Between(t, Shade3, 0.1f);
                k.Right.Secondary = Press.Between(t, HorizonShade, 0.1f);
                double target = Navigation.LowerLimbHs(k.World, NavBody.Sun);
                if (t < Fine0 || t > Mark - 0.3f) { k.Right.Stick = Vector2.zero; m_Arm.Reset(); }
                else k.Right.Stick = m_Arm.Stick(k.Sextant.ReadingDeg, m_R0 + (target - m_R0) * Motion.Ramp(t, Fine0, Fine1), allowCoarse: false);
                k.Right.Trigger = Press.Between(t, Mark) ? 1f : 0f;
            }
        }
    }
}
