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
        static void ParkHidden(SimHand h, float x)
        {
            h.Release();
            h.Pose(new Vector3(x, -0.6f, 0f), Quaternion.Euler(60f, 0f, 0f));
        }

        /// <summary>One sight taken while preparing: the head turns to the star's azimuth, the sextant (seated) is set to
        /// the reading plus the navigator's error, and the trigger marks it.</summary>
        static IEnumerator TakeSight(Take k, int navStar, double errorArcmin)
        {
            var w = k.World;
            k.HeadRotation = Quaternion.Euler(-0.05f, Navigation.BoatYaw(w, Navigation.Azimuth(w, SkyTarget.NavStar(navStar))), 0f);
            yield return Take.Frames(2);
            if (!k.Sextant.AtEye) yield return SextantHand.Seat(k, k.Right);
            yield return Take.Frames(20);
            int before = k.Desk.Navigator.Sights.Count;
            k.Sextant.SetReading(Navigation.StarHs(w, navStar) + errorArcmin / 60.0);
            k.Right.Trigger = 1f;
            yield return Take.Frames(4);
            k.Right.Trigger = 0f;
            yield return Take.Until(() => k.Desk.Navigator.Sights.Count == before + 1, "sight taken");
        }

        /// <summary>Beat 8 worked to a fix while preparing: three sights with small errors, the sextant back in its tray,
        /// both hands parked; the bell then carries the cue.</summary>
        static IEnumerator LostFix(Take k)
        {
            yield return Take.Until(() => k.Voyage.Beat == 8 && !k.Voyage.IsTransitioning, "beat 8");
            var w = k.World;
            var stars = SlipDemo.PickStars(3, w.UtDays, w.LatitudeDeg, w.LongitudeDeg);
            TrailerShot.Park(k, k.Left);
            yield return SextantHand.PickUp(k, k.Right, HandSide.Right);
            double[] err = { 0.7, -0.9, 0.5 };
            for (int i = 0; i < stars.Count; i++) yield return TakeSight(k, stars[i], err[i]);
            yield return Take.Until(() => k.Desk.Navigator.HasFix, "fix");
            var home = k.Sextant.Body.HomeWorldPose;
            for (int i = 0; i < 20; i++)
            {
                SextantHand.Place(k, k.Right, k.ToBoat(home.position) + Vector3.up * 0.02f, k.RotToBoat(home.rotation));
                yield return null;
            }
            k.Right.Grip = 0f;
            yield return Take.Frames(40);
            TrailerShot.Park(k, k.Right);
        }

        // ---------------------------------------------------------------- 9

        /// <summary>
        /// The second and third star sights land on the table (Vega was taken before): circles cross at the pin on the
        /// globe, slips appear, the fix comes; the sextant goes back to its tray and both hands pull the plotting sheet out
        /// from ocean scale to 30 miles, where the circles are three straight lines of position through the fix.
        /// </summary>
        sealed class Fix : TrailerShot
        {
            const int Vega = 49, Capella = 12, Fomalhaut = 56;
            const float Mark2 = 1.2f, Turn0 = 1.5f, Turn1 = 3.4f, Arm0 = 2.0f, Arm1 = 4.5f, Mark3 = 5.0f, Lower0 = 5.5f, Lower1 = 7.0f;
            static readonly float[] Pulls = { 8.0f, 9.75f, 11.5f };
            const float PullIn = 0.4f, PullSpread = 0.95f, D0 = 0.085f, D1 = 0.42f;
            public override string Name => "fix";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:58:00Z;heading=289";
            public override float Seconds => 17f;
            public override IEnumerable<View> Views => new[]
            {
                new View { Name = "fix-globe", Kind = View.Source.Camera, To = 6.0f, Pose = GlobePose,
                    Summary = "Close over the glass globe in nautical twilight, Vega's circle already through the boat pin. Capella's sight lands and its circle appears; then Fomalhaut's: three circles of equal altitude cross at the pin." },
                new View { Name = "fix-slips", Kind = View.Source.Camera, To = 6.0f, Pose = SlipsPose,
                    Summary = "Same moments, close on the sight slips along the table's edge: Capella's slip and then Fomalhaut's appear beside Vega's, each worked through to its intercept." },
                new View { Name = Name, Kind = View.Source.Camera, From = 7.2f, Pose = SheetPose,
                    Summary = "Close over the plotting sheet: both hands pull it out in three strokes from ocean scale to 30 nautical miles; the circles straighten into three lines of position meeting at the fix, its latitude and longitude written beside it; the hands leave and it holds." },
            };

            (Vector3, Quaternion, float) GlobePose(Take k, float t)
            {
                var top = k.ToBoat(k.Desk.Globe.Centre) + Vector3.up * Globe.Radius;
                var from = top + new Vector3(0.10f, 0.20f, -0.16f) + new Vector3(-0.02f, -0.01f, 0.02f) * Motion.Ramp(t, 0f, 7f);
                return LookAt(from, top + new Vector3(0f, -0.03f, 0.02f), 42f);
            }

            (Vector3, Quaternion, float) SlipsPose(Take k, float t)
            {
                var from = new Vector3(0.05f, 1.22f, 0.05f) + new Vector3(-0.015f, -0.01f, 0.01f) * Motion.Ramp(t, 0f, 6f);
                return LookAt(from, new Vector3(0.04f, 0.925f, 0.335f), 40f);
            }

            (Vector3, Quaternion, float) SheetPose(Take k, float t)
            {
                var from = new Vector3(0.045f, 1.32f, 0.38f) + new Vector3(0f, -0.04f, 0.02f) * Motion.Ramp(t, 7.2f, 17f);
                return LookAt(from, new Vector3(0.045f, 0.92f, 0.635f), 38f);
            }

            readonly ArmDriver m_Arm = new ArmDriver();
            float m_YawC, m_YawF;
            Pose? m_LowerFrom;
            Pose m_Tray;
            Vector3 m_Mid;
            bool m_HasMid;

            public override IEnumerator Prepare(Take k)
            {
                var w = k.World;
                w.DrLatitudeDeg = w.LatitudeDeg + SlipDemo.DrOffsetLatArcmin / 60.0;
                w.DrLongitudeDeg = w.LongitudeDeg + SlipDemo.DrOffsetLonArcmin / 60.0;
                m_YawC = Navigation.BoatYaw(w, Navigation.Azimuth(w, SkyTarget.NavStar(Capella)));
                m_YawF = m_YawC + Mathf.DeltaAngle(m_YawC, Navigation.BoatYaw(w, Navigation.Azimuth(w, SkyTarget.NavStar(Fomalhaut))));
                var home = k.Sextant.Body.HomeWorldPose;
                m_Tray = new Pose(k.ToBoat(home.position) + Vector3.up * 0.025f, k.RotToBoat(home.rotation));
                Park(k, k.Left);
                yield return SextantHand.PickUp(k, k.Right, HandSide.Right);
                yield return TakeSight(k, Vega, 0.3);
                k.HeadRotation = Quaternion.Euler(-0.05f, m_YawC, 0f);
                yield return Take.Frames(30);
                k.Sextant.SetReading(Navigation.StarHs(w, Capella));
            }

            public override void Step(Take k, float t)
            {
                var w = k.World;
                // The navigator, at the eye until the third sight, then back to the table.
                float yaw = Mathf.Lerp(m_YawC, m_YawF, Motion.Ramp(t, Turn0, Turn1));
                var look = new Vector3(yaw, 0.05f, 0f);
                look = Vector3.Lerp(look, new Vector3(4f, -42f, 0f), Motion.Ramp(t, Lower0, Lower1 + 0.5f));
                if (t > Lower0) look.x = Mathf.Lerp(m_YawF, 4f + (m_YawF > 0 ? 0f : -0f), Motion.Ramp(t, Lower0, Lower1 + 0.5f));
                Head(k, t, Eye, look, seed: 61, sway: 0.3f);


                // The sextant: sights 2 and 3, then down to the tray.
                if (k.Sextant.Held)
                {
                    k.Right.Grip = 1f;
                    if (t < Mark3 + 0.3f)
                    {
                        double want = t < Arm0 ? Navigation.StarHs(w, Capella) : Navigation.StarHs(w, Capella) +
                            (Navigation.StarHs(w, Fomalhaut) - Navigation.StarHs(w, Capella) - 0.4 / 60.0) * Motion.Ramp(t, Arm0, Arm1);
                        bool armOn = t < Mark2 - 0.2f || (t > Arm0 && t < Mark3 - 0.25f);
                        k.Right.Stick = armOn ? m_Arm.Stick(k.Sextant.ReadingDeg, want) : Vector2.zero;
                        if (!armOn) m_Arm.Reset();
                        k.Right.Trigger = Press.Between(t, Mark2) || Press.Between(t, Mark3) ? 1f : 0f;
                    }
                    else
                    {
                        k.Right.Stick = Vector2.zero;
                        k.Right.Trigger = 0f;
                        if (m_LowerFrom == null)
                        {
                            var hand = new Pose(k.ToWorld(k.Right.Position), k.RotToWorld(k.Right.Rotation));
                            var body = Holdable.Compose(hand, k.Sextant.Body.HandOffset);
                            m_LowerFrom = new Pose(k.ToBoat(body.position), k.RotToBoat(body.rotation));
                        }
                        float a = Motion.Ramp(t, Lower0, Lower1);
                        var p = Vector3.Lerp(m_LowerFrom.Value.position, m_Tray.position, a);
                        p.y += 0.10f * Mathf.Sin(Mathf.PI * a);
                        SextantHand.Place(k, k.Right, p, Quaternion.Slerp(m_LowerFrom.Value.rotation, m_Tray.rotation, Motion.Ramp(t, Lower0, Lower1 - 0.3f)));
                        if (t > Lower1) k.Right.Grip = 0f;
                    }
                    Park(k, k.Left);
                    return;
                }

                // Both hands on the sheet: three pulls outward about the fix. Between pulls the hands come back over
                // the fix where the sheet now draws it; while they grip, the sheet keeps the point under them still.
                bool gripping = k.Left.Grip > 0.5f;
                if (k.Desk.Navigator.HasFix && !gripping)
                {
                    var sheet = k.Desk.Sheet;
                    var fix = k.Desk.Navigator.Fix;
                    if (sheet.LatLonToPaper(fix.LatDeg, fix.LonDeg, out double x, out double y))
                    {
                        m_Mid = k.ToBoat(sheet.transform.TransformPoint(new Vector3((float)x, 0f, (float)y)));
                        m_HasMid = true;
                    }
                }
                if (!m_HasMid) { Park(k, k.Left); return; }
                bool grip = false;
                float d = D0, lift = 0.10f;
                float enter = Motion.Ramp(t, Pulls[0] - 1.1f, Pulls[0]);
                for (int i = 0; i < Pulls.Length; i++)
                {
                    float s = t - Pulls[i];
                    if (s < 0f) break;
                    float spread = Motion.Ramp(s, PullIn, PullIn + PullSpread);
                    float back = i + 1 < Pulls.Length ? Motion.Ramp(t, Pulls[i + 1] - 0.55f, Pulls[i + 1]) : 0f;
                    d = Mathf.Lerp(Mathf.Lerp(D0, D1, spread), D0, back);
                    lift = s < PullIn ? Mathf.Lerp(0.10f, 0.045f, Motion.Ramp(s, 0f, PullIn - 0.05f)) : 0.045f + 0.05f * Motion.Ramp(s, PullIn + PullSpread + 0.05f, PullIn + PullSpread + 0.35f);
                    grip = s >= PullIn - 0.02f && s < PullIn + PullSpread + 0.05f;
                }
                float leave = Motion.Ramp(t, Pulls[2] + PullIn + PullSpread + 0.3f, Pulls[2] + PullIn + PullSpread + 1.6f);
                for (int side = -1; side <= 1; side += 2)
                {
                    var h = side < 0 ? k.Left : k.Right;
                    var on = m_Mid + new Vector3(side * d * 0.5f, lift, 0f);
                    var parked = side < 0 ? Take.LeftParked : Take.RightParked;
                    var pos = Vector3.Lerp(Vector3.Lerp(parked, on, enter), on + new Vector3(side * 0.12f, 0.12f, -0.30f), leave);
                    var rot = Quaternion.LookRotation(new Vector3(-side * 0.35f, -0.75f, 1f), Vector3.up) * Quaternion.Euler(0f, 0f, side * 20f);
                    // No tremor on the paper: at ocean scale a millimetre is fifteen miles.
                    h.Pose(pos, rot);
                    h.Grip = grip ? 1f : 0f;
                    h.Stick = Vector2.zero;
                    h.Trigger = 0f;
                }
            }
        }

        // ---------------------------------------------------------------- 11

        /// <summary>The finger holds a slip's dip line: plumb line and sight line appear beside the player, and the
        /// magnified horizon over the slip moves as the head goes down and comes back up.</summary>
        sealed class DemoDip : TrailerShot
        {
            const float Touch = 1.6f;
            public override string Name => "demo-dip";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T19:52:00Z;heading=289;sights=demo";
            public override float Seconds => 7f;
            public override float Fov => 45f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Twilight at the table, three worked sights on their slips. The right controller touches and holds the Dip line of a slip: a plumb line from eye height to the sea and a sight line dipping to the horizon appear to the right, and a magnified window on the horizon opens above the slip. The player crouches and stands again: the plumb line shortens and lengthens, the horizon in the window closes on the eye-level line and opens again, and the dip on the slip is re-worked live."),
            };

            Vector3 m_Row;
            Vector3 m_Tip;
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
                float down = Motion.Ramp(t, 2.3f, 4.0f) - Motion.Ramp(t, 4.5f, 6.3f);
                var head = new Vector3(0.02f, 1.62f - 0.36f * down, -0.10f + 0.03f * down);
                var inset = m_Row + new Vector3(0f, 0.15f, 0.04f);
                var look = YawPitch(inset + new Vector3(0.13f, 0.04f, 0.18f) - head);
                Head(k, t, head, look, seed: 81, sway: 0.5f);
                // The tip comes down onto the line and stays on it.
                var touch = m_Row + Vector3.up * 0.0015f - m_Rot * m_Tip;
                var above = touch + new Vector3(0.05f, 0.09f, -0.06f);
                var parked = Take.RightParked;
                var pos = t < 1.0f ? Vector3.Lerp(parked, above, Motion.Ramp(t, 0f, 1.0f)) : Vector3.Lerp(above, touch, Motion.Ramp(t, 1.0f, Touch));
                Hand(k.Right, t, pos, m_Rot, seed: 83, tremor: t > Touch ? 0.08f : 0.3f);
            }
        }

        // ---------------------------------------------------------------- 12

        /// <summary>Beat 8, lost: after three sights (taken before recording) the left hand strikes the bell; the score
        /// in nautical miles appears and the globe comes back with the pin at the truth.</summary>
        sealed class LostBell : TrailerShot
        {
            const float Strike = 2.2f;
            public override string Name => "lost-bell";
            public override string Hooks => $"{Base};utc=2026-12-09T12:00:00Z;beat=8;cue.light=off";
            public override float Seconds => 8f;
            public override float Fov => 50f;
            public override IEnumerable<View> Views => new[]
            {
                View.Head(Name, "Beat 8, lost: a random ocean, three sights worked to a fix. The brass bell glows with the voyage's cue; the left hand strikes it, the bell swings, the fix error in nautical miles appears above it and the globe returns with the pin at the true position."),
            };

            Vector3 m_Bell, m_Head;
            Quaternion m_Rot;

            public override IEnumerator Prepare(Take k)
            {
                yield return LostFix(k);
                var pivot = k.Voyage.Bell.Grip.transform;
                m_Rot = Quaternion.LookRotation(new Vector3(0.35f, -0.7f, 0.65f), Vector3.up) * Quaternion.Euler(0f, 0f, 20f);
                m_Bell = k.GripAt(HandSide.Left, pivot.TransformPoint(new Vector3(0f, 0.03f, 0f)), m_Rot);
                m_Head = k.ToBoat(k.Voyage.Bell.transform.position) + new Vector3(0.15f, 0.26f, -0.22f);
                Step(k, 0f);
            }

            public override void Step(Take k, float t)
            {
                Park(k, k.Right);
                var bell = k.ToBoat(k.Voyage.Bell.transform.position);
                var globe = k.ToBoat(k.Desk.Globe.Centre);
                var focus = Vector3.Lerp(bell + new Vector3(0f, 0.06f, 0f), globe, 0.18f);
                var head = m_Head + new Vector3(-0.015f, -0.02f, 0.035f) * Motion.Ramp(t, 2.5f, 8f);
                Head(k, t, head, YawPitch(focus - head), seed: 91, sway: 0.5f);
                var away = m_Bell + new Vector3(0.10f, 0.12f, -0.22f);
                Vector3 pos = t < Strike ? Vector3.Lerp(Take.LeftParked, Vector3.Lerp(away, m_Bell, Motion.Ramp(t, 1.2f, Strike)), Motion.Ramp(t, 0.4f, 1.4f))
                    : Vector3.Lerp(m_Bell, away + new Vector3(-0.05f, 0.02f, -0.05f), Motion.Ramp(t, Strike + 0.25f, Strike + 1.6f));
                Hand(k.Left, t, pos, m_Rot, seed: 93, tremor: 0.3f);
                k.Left.Grip = Press.Between(t, Strike, 0.25f) ? 1f : 0f;
            }
        }

        // ---------------------------------------------------------------- 13

        /// <summary>Twilight from aboard: a slow crane up from the lamp-lit chart table and back over the stern, ending
        /// on the whole yacht from aft, mast off centre, the sunset sky and first stars above.</summary>
        sealed class ClosingWide : TrailerShot
        {
            public override string Name => "closing-wide";
            public override string Hooks => $"{Base};{Place};utc=2026-12-09T20:21:00Z;heading=70";
            public override float Seconds => 14f;
            public override IEnumerable<View> Views => new[]
            {
                View.Camera(Name, "End of nautical twilight, nobody at the table, looking forward along the yacht into the last of the sunset. The camera starts close over the chart table in the red glow of the chart lamp and rises slowly up and back over the stern until the whole deck, the cabin top, the boom and the mast lie in the lower part of the frame and the twilight and the first stars fill the upper half; it holds there."),
            };

            readonly Path3 m_Pos = new Path3()
                .Key(0f, 0.18f, 1.42f, 1.02f)
                .Key(1.0f, 0.20f, 1.46f, 1.10f)
                .Key(6.5f, 0.45f, 1.95f, 1.85f)
                .Key(12.0f, 0.60f, 2.25f, 2.25f)
                .Key(14.0f, 0.61f, 2.27f, 2.28f);
            readonly Path3 m_At = new Path3()
                .Key(0f, 0.02f, 0.93f, 0.60f)
                .Key(1.0f, 0.01f, 0.95f, 0.55f)
                .Key(6.5f, 0.2f, 1.20f, -1.6f)
                .Key(12.0f, 4.5f, 3.05f, -9.0f)
                .Key(14.0f, 4.55f, 3.07f, -9.2f);

            public override void Step(Take k, float t)
            {
                Head(k, t, Eye + new Vector3(0f, 0f, -0.6f), new Vector3(180f, 0f, 0f), seed: 101, sway: 0f);
                ParkHidden(k.Left, -0.3f);
                ParkHidden(k.Right, 0.3f);
                k.CamPosition = m_Pos.At(t) + 0.004f * Motion.Drift(103, t, 0.5f);
                k.CamRotation = Quaternion.LookRotation(m_At.At(t) - k.CamPosition, Vector3.up) * Quaternion.Euler(0f, 0f, 0.3f * Motion.Drift(105, t, 0.4f).x);
                k.CamFov = Mathf.Lerp(46f, 58f, Motion.Ramp(t, 1f, 12f));
            }
        }
    }
}
