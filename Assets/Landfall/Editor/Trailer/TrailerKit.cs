using System;
using System.Collections;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using UnityEngine;

namespace Landfall.Editor.Trailer
{
    /// <summary>
    /// What a navigator knows and does with the instruments: the reading at which a body touches the horizon now
    /// (from Core, as the PlayMode tests score sights), the hand pose that puts the held sextant where it is wanted,
    /// and the thumbstick that makes the arm follow a planned reading through the sextant's own arm control.
    /// </summary>
    public static class Navigation
    {
        /// <summary>Hs with a star's centre on the horizon now (the reading a perfect observer sets).</summary>
        public static double StarHs(World w, int navStar)
        {
            double ut = w.UtDays;
            Almanac.Star(navStar, ut, out double sha, out double dec);
            SightReduction.HcZn(w.LatitudeDeg, dec, SightReduction.Lha(Angles.Norm360(Almanac.GhaAries(ut) + sha), w.LongitudeDeg), out double ho, out _);
            return Corrections.SimulateHs(SextantSight.Star(0.0, w.SextantIndexErrorArcmin, w.HeightOfEyeM, w.TemperatureC, w.PressureHpa), ho);
        }

        /// <summary>Hs with the Sun's or Moon's lower limb on the horizon now: topocentric centre less the semi-diameter,
        /// refracted as that limb, plus dip and index error.</summary>
        public static double LowerLimbHs(World w, NavBody body)
        {
            var observer = new Observer(w.LatitudeDeg, w.LongitudeDeg, w.HeightOfEyeM, w.TemperatureC, w.PressureHpa);
            Horizontal h = Landfall.Core.Sky.Body(body, w.UtDays, observer);
            double ha = Corrections.ApparentFromTrueAltitude(h.AltTrue - h.SemiDiameterArcmin / 60.0, w.TemperatureC, w.PressureHpa);
            return ha + (Corrections.DipArcmin(w.HeightOfEyeM) + w.SextantIndexErrorArcmin) / 60.0;
        }

        /// <summary>Azimuth of a sky target, degrees true.</summary>
        public static double Azimuth(World w, SkyTarget t) => w.AltAz(t).Azimuth;

        /// <summary>Yaw relative to the boat (BoatRoot +Z) of a true azimuth.</summary>
        public static float BoatYaw(World w, double azimuthDeg) => Mathf.DeltaAngle(0f, (float)(azimuthDeg - w.BoatHeadingDeg));
    }

    /// <summary>Moves the holding hand so the sextant body is where a shot wants it (BoatRoot space).</summary>
    public static class SextantHand
    {
        /// <summary>Hand pose for a wanted sextant body pose, from the offset captured when the hand took it.</summary>
        public static void Place(Take k, SimHand h, Vector3 bodyPosition, Quaternion bodyRotation)
        {
            var offset = k.Sextant.Body.HandOffset;
            var body = new Pose(k.ToWorld(bodyPosition), k.RotToWorld(bodyRotation));
            var hand = Holdable.Compose(body, Holdable.Inverse(offset));
            h.Position = k.ToBoat(hand.position);
            h.Rotation = k.RotToBoat(hand.rotation);
        }

        /// <summary>The sextant body at the eye: eyepiece 3 cm ahead of the eye, telescope along the head, frame upright.</summary>
        public static Pose AtEye(Take k)
        {
            var fwd = k.HeadRotation * Vector3.forward;
            var level = Vector3.ProjectOnPlane(fwd, Vector3.up);
            var rot = Quaternion.LookRotation(fwd, Vector3.ProjectOnPlane(Vector3.up, fwd).sqrMagnitude > 1e-6f ? Vector3.ProjectOnPlane(Vector3.up, fwd) : level);
            return new Pose(k.HeadPosition + fwd * 0.03f, rot);
        }

        /// <summary>Teleports the hand to the sextant in its tray and grips it (preparing only, nothing recorded).</summary>
        public static IEnumerator PickUp(Take k, SimHand h, HandSide side)
        {
            // By the handle side of the frame, the controller pointing down along it: at the eye the hand sits low
            // beside the face and nothing of the controller (its model hides while it holds) shows near the eyepiece.
            var body = k.Sextant.Body.transform;
            var rot = k.RotToBoat(body.rotation * Quaternion.LookRotation(new Vector3(0f, -1f, 0.15f), Vector3.back));
            var grab = body.TransformPoint(new Vector3(0.09f, -0.06f, 0.03f));
            h.Release();
            h.Pose(k.GripAt(side, grab, rot), rot);
            yield return Take.Frames(4);
            h.Grip = 1f;
            yield return Take.Until(() => k.Sextant.Held && k.Sextant.Body.Holder != null, "sextant held");
            yield return Take.Frames(2);
        }

        /// <summary>Brings the held sextant to the eye along the head's line of sight and waits until it seats.</summary>
        public static IEnumerator Seat(Take k, SimHand h)
        {
            var eye = AtEye(k);
            for (int i = 0; i < 30 && !k.Sextant.AtEye; i++)
            {
                Place(k, h, eye.position, eye.rotation);
                yield return null;
            }
            yield return Take.Until(() => k.Sextant.AtEye, "sextant seated");
        }
    }

    /// <summary>
    /// Drives the sextant's arm with the holding hand's thumbstick so the reading follows a planned value: stick Y for
    /// the coarse slew, stick X for the micrometer. Mirrors the arm control's response (dead zone, rates, acceleration
    /// with time held) to choose the deflection; the reading itself is whatever the arm control makes of it.
    /// </summary>
    public sealed class ArmDriver
    {
        const float Deadzone = 0.15f;
        const double CoarseMin = 1.5, CoarseMax = 20.0, FineMin = 0.25, FineMax = 12.0, Acceleration = 3.0, AccelerationSeconds = 1.5;
        const double Dt = 1.0 / Take.Fps;

        double m_Hold;

        /// <summary>Stick for this frame to move the reading from where it is to <paramref name="wantDeg"/>.</summary>
        public Vector2 Stick(double readingDeg, double wantDeg, bool allowCoarse = true)
        {
            double delta = wantDeg - readingDeg;
            double accel = 1.0 + (Acceleration - 1.0) * Math.Min(1.0, (m_Hold + Dt) / AccelerationSeconds);
            double need = Math.Abs(delta) / Dt / accel;            // degrees per second before the acceleration factor
            bool coarse = allowCoarse && need > 0.5 * (FineMax / 60.0 + CoarseMin);
            float m;
            bool on;
            if (coarse)
            {
                on = need >= CoarseMin * 0.6;
                m = (float)Math.Sqrt(Math.Max(0.0, Math.Min(1.0, (need - CoarseMin) / (CoarseMax - CoarseMin))));
            }
            else
            {
                double needArcmin = need * 60.0;
                on = needArcmin >= FineMin * 0.6;
                m = (float)Math.Pow(Math.Max(0.0, Math.Min(1.0, (needArcmin - FineMin) / (FineMax - FineMin))), 1.0 / 3.0);
            }
            if (!on) { m_Hold = 0.0; return Vector2.zero; }
            m_Hold += Dt;
            float s = Mathf.Sign((float)delta) * (Deadzone + 0.001f + (1f - Deadzone - 0.001f) * m);
            return coarse ? new Vector2(0f, s) : new Vector2(s, 0f);
        }

        public void Reset() => m_Hold = 0.0;
    }

    /// <summary>A button held down between two times (pressed on the frame t reaches the start).</summary>
    public static class Press
    {
        public static bool Between(float t, float start, float seconds = 0.15f) => t >= start && t < start + seconds;
    }
}
