using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Landfall.App;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using Object = UnityEngine.Object;

namespace Landfall.PlayModeTests
{
    /// <summary>
    /// Sights through the player's own instruments, at 40 N 40 W with the DR about 30 miles off the truth. The right
    /// hand lifts the sextant from its tray and seats it at the eye; the head turns to the body's azimuth, and the
    /// reading that brings the body's image (a star's centroid, or a limb of the Sun or Moon) down onto the sea
    /// horizon is found from the pixels of the scope texture alone (image against the horizon edge, then a line fitted
    /// through readings either side); the trigger marks the sight and the Navigator reduces it. Core is used only to
    /// choose the time, the bodies and their azimuths, and afterwards to score each reading and the result.
    /// <list type="bullet">
    /// <item>Three stars in the evening nautical twilight of 2026-11-23: the fix.</item>
    /// <item>The Sun at local noon on 2026-11-23: unusable without an index shade (the field whites out); with one, the
    /// lower limb on the horizon gives the latitude from the meridian altitude.</item>
    /// <item>The Moon, its lower limb lit, well up in twilight (the first such time after 2026-11-23): the line of
    /// position. Its parallax is about a degree, so this holds only if the topocentric place, the limb, the
    /// semi-diameter and the oblateness term agree between what is drawn and what is reduced.</item>
    /// <item>The Moon a day before full, its upper limb lit, at 23:00 UT on 2026-11-23: the upper limb on the horizon,
    /// the sextant infers the upper limb from the reading, the line of position; the slip's limb mark flips it.</item>
    /// </list>
    /// </summary>
    public sealed class EndToEndSightTests : MainSceneFixture
    {
        const double Lat = 40.0, Lon = -40.0;
        const double DrDLatDeg = 0.40, DrDLonDeg = -0.35;          // about 29 nm
        const double IndexErrorArcmin = -1.5;                       // the navigator must take it off
        const double TwilightSunAltDeg = -9.0;                      // middle of nautical twilight
        const int Frames = 6;                                       // composites averaged per measurement
        const int StarBand = 3, StarWindow = 4;                     // px: centre columns searched, centroid half-size
        const int EdgeFit = 3;                                      // px: rows from a candidate edge to the sky and sea fits
        const int DiscBackground = 110, DiscBackgroundOuter = 300;  // px: horizon columns either side of a disc
        const int SunShade = 2;                                     // index shade for the Sun
        static readonly double[] FitOffsetsArcmin = { -12, -8, -5, 5, 8, 12 };

        static readonly Vector3 k_LeftParked = new Vector3(-0.5f, 1.0f, 0.1f);
        static readonly float[] s_SrgbToLinear = Enumerable.Range(0, 256).Select(i => Mathf.GammaToLinearSpace(i / 255f)).ToArray();

        static DeskRoot Desk => Bootstrap.Instance.Play.Desk;
        static Landfall.Sky.ScopeOptics Scope => (Landfall.Sky.ScopeOptics)Bootstrap.Instance.Sky.Scope;

        int m_N;
        double m_PxPerTan;
        Texture2D m_Readback;
        float[] m_Luma, m_Sum;

        // The sextant at the eye (TakeUpSextant).
        SextantDevice m_Sextant;
        XRSimulatedHMD m_Hmd;
        XRSimulatedController m_RightController;
        Vector3 m_HeadTracking, m_HandPosition;
        Quaternion m_HandRotation;
        readonly List<SightMark> m_Marks = new List<SightMark>();

        [TearDown]
        public void DestroyReadback()
        {
            if (m_Readback != null) Object.Destroy(m_Readback);
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator ThreeStarsThroughTheSextant_FixWithinOneMile()
        {
            var w = World.Instance;
            DateTime utc = EveningTwilight(Lat, Lon, w.HeightOfEyeM);
            double drNm = PoseWorld(utc);
            Assert.That(w.Frame.Twilight, Is.EqualTo(TwilightPhase.Nautical), $"{utc:u}: Sun at {w.Frame.SunAltTrueDeg:F2} deg");
            var stars = SlipDemo.PickStars(3, w.UtDays, Lat, Lon);
            Assert.That(stars, Has.Count.EqualTo(3), "three navigational stars up");
            TestContext.WriteLine($"{utc:u} Sun {w.Frame.SunAltTrueDeg:F2} deg ({w.Frame.Twilight}); DR {drNm:F1} nm off; IE {IndexErrorArcmin:+0.0;-0.0}'; stars " +
                                  string.Join(", ", stars.Select(s => $"{NavStars.Names[s]} Zn {w.AltAz(SkyTarget.NavStar(s)).Azimuth:F0}")));

            var nav = Desk.Navigator;
            yield return TakeUpSextant(w.AltAz(SkyTarget.NavStar(stars[0])).Azimuth);

            var errors = new List<double>();
            foreach (int star in stars)
            {
                var sight = new Sight();
                yield return Shoot(SkyTarget.NavStar(star), Limb.Center, sight);
                var mark = sight.Mark;

                // Score against Core: the Hs a perfect observer would read for this star at this time and place.
                double ut = UtTime.FromDateTime(mark.ChronometerTime.AddSeconds(-w.ChronometerErrorSec));
                Almanac.Star(star, ut, out double sha, out double dec);
                SightReduction.HcZn(Lat, dec, SightReduction.Lha(Angles.Norm360(Almanac.GhaAries(ut) + sha), Lon), out double ho, out _);
                double hsCore = Corrections.SimulateHs(SextantSight.Star(0.0, IndexErrorArcmin, mark.HeightOfEyeM, w.TemperatureC, w.PressureHpa), ho);
                double errArcmin = (mark.HsDeg - hsCore) * 60.0;
                errors.Add(errArcmin);
                TestContext.WriteLine($"{sight.Name}: Zn {sight.AzimuthDeg:F1}, reading {Fmt(mark.HsDeg)} vs Core {Fmt(hsCore)}: error {errArcmin:+0.00;-0.00}' ({sight.Fit})");
            }

            Assert.That(nav.HasFix, Is.True, "fix from three sights");
            double fixNm = DistanceNm(nav.Fix.LatDeg, nav.Fix.LonDeg, Lat, Lon);
            TestContext.WriteLine($"fix {nav.Fix.LatDeg:F4}, {nav.Fix.LonDeg:F4}: {fixNm:F3} nm from the truth (DR was {drNm:F1} nm off); reading errors " +
                                  string.Join(", ", errors.Select(e => $"{e:+0.00;-0.00}'")));
            Assert.That(Desk.Slips.Count, Is.EqualTo(3), "a slip per sight");
            Assert.That(Desk.Slips.GetContent(2).Intercept, Is.Not.Null, "slips worked to the intercept");
            Assert.That(Desk.Sheet.SightCount, Is.EqualTo(3), "three lines of position on the sheet");
            var circles = typeof(Globe).GetField("m_CircleCount", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            Assert.That(circles?.GetValue(Desk.Globe), Is.EqualTo(3), "three circles of equal altitude on the globe");
            Assert.That(errors.Select(Math.Abs).Max(), Is.LessThan(0.1), "every star reading within 0.1' of Core");
            Assert.That(fixNm, Is.LessThan(1.0), "fix within one nautical mile of the true position");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator SunAtNoonThroughTheShade_LatitudeWithinOneMile()
        {
            var w = World.Instance;
            double transit = MeridianPassage.TransitUt(NavBody.Sun, UtTime.FromCalendar(2026, 11, 23, 12, 0, 0.0) - Lon / 360.0, Lon);
            DateTime utc = UtTime.ToDateTime(transit);
            double drNm = PoseWorld(utc);
            var sunTarget = SkyTarget.Body(NavBody.Sun);
            Horizontal sun = w.AltAz(sunTarget);
            TestContext.WriteLine($"{utc:u} local noon: Sun true alt {sun.AltTrue:F3} Zn {sun.Azimuth:F2}; DR {drNm:F1} nm off; IE {IndexErrorArcmin:+0.0;-0.0}'");
            yield return TakeUpSextant(sun.Azimuth);

            // No shade: sweep the whole arc. Where the Sun is in the index mirror's view (the whitest field) the field
            // whites out and the horizon is gone, as through a real sextant.
            Assert.That(m_Sextant.IndexShade, Is.Zero, "no index shade at first");
            var m = new Measure();
            double whiteAt = double.NaN, whiteMean = 0, whiteDarkest = 0, clearMean = 1;
            bool whiteFound = false;
            for (double r = 2.0; r <= 90.0; r += 2.0)
            {
                m_Sextant.SetReading(r);
                yield return Capture(m, Limb.Lower);
                clearMean = Math.Min(clearMean, m.FieldMean);
                if (whiteMean > 0.99 && m.FieldMean < whiteMean - 0.05) break;   // past the Sun
                if (m.FieldMean <= whiteMean) continue;
                whiteAt = r; whiteMean = m.FieldMean; whiteDarkest = m.DarkestRow; whiteFound = m.Found;
            }
            TestContext.WriteLine($"no shade: whitest field at reading {whiteAt:F0}, mean {whiteMean:F4} (linear; {clearMean:F3} with the Sun out of view), " +
                                  $"darkest row {whiteDarkest:F4}");
            Assert.That(whiteMean, Is.GreaterThan(0.99), "the unshaded Sun whites out the field");
            Assert.That(whiteDarkest, Is.GreaterThan(0.99), "no horizon to see in the whited-out field: every row white");
            Assert.That(whiteFound, Is.False, "no limb to bring down in the whited-out field");

            // Shade on with the face button, then the lower limb to the horizon.
            for (int k = 0; k < SunShade; k++)
            {
                QueueController(m_RightController, m_HandPosition, m_HandRotation, grip: 1f, primary: true);
                yield return WaitFrames(3);
                QueueController(m_RightController, m_HandPosition, m_HandRotation, grip: 1f);
                yield return WaitFrames(3);
            }
            Assert.That(m_Sextant.IndexShade, Is.EqualTo(SunShade), "index shade on");
            yield return WaitUntil(() => Scope.IndexShade == SunShade, "scope shaded");

            var sight = new Sight();
            yield return Shoot(sunTarget, Limb.Lower, sight);
            var mark = sight.Mark;
            Assert.That(mark.Limb, Is.EqualTo(Limb.Lower), "lower limb");

            // Score: Core's apparent place of the lower limb (topocentric centre minus semi-diameter, refracted as that
            // limb), plus dip and index error.
            double hsCore = LimbHs(NavBody.Sun, Limb.Lower, mark, out double sdArcmin);
            double errArcmin = (mark.HsDeg - hsCore) * 60.0;
            var ns = Desk.Navigator.Sights[Desk.Navigator.Sights.Count - 1];
            double lat = MeridianPassage.LatitudeFromMeridianAltitude(ns.Breakdown.Ho, ns.DecDeg, bodyBearsSouth: true);
            double latErrNm = (lat - Lat) * 60.0;
            TestContext.WriteLine($"Sun lower limb: reading {Fmt(mark.HsDeg)} vs Core {Fmt(hsCore)}: error {errArcmin:+0.00;-0.00}' ({sight.Fit}); " +
                                  $"SD {sdArcmin:F2}'; Ho {Fmt(ns.Breakdown.Ho)} Dec {ns.DecDeg:F4}: latitude {lat:F4}, {latErrNm:+0.00;-0.00} nm");
            Assert.That(Math.Abs(errArcmin), Is.LessThan(0.1), "lower-limb reading within 0.1' of Core");
            Assert.That(Math.Abs(latErrNm), Is.LessThan(1.0), "latitude from the meridian altitude within one nautical mile");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator MoonLowerLimb_LineOfPositionWithinOneMile()
        {
            var w = World.Instance;
            DateTime utc = MoonTime(Lat, Lon, w.HeightOfEyeM, out double limbFromDownDeg);
            double drNm = PoseWorld(utc);
            var moonTarget = SkyTarget.Body(NavBody.Moon);
            Horizontal moon = w.AltAz(moonTarget);
            BodyState mb = w.Frame.Bodies[(int)NavBody.Moon];
            TestContext.WriteLine($"{utc:u}: Moon true alt {moon.AltTrue:F2} Zn {moon.Azimuth:F1}, illuminated {mb.IlluminatedFraction:F2}, bright limb " +
                                  $"{limbFromDownDeg:F0} deg from straight down, HP {mb.HpArcmin:F2}'; Sun {w.Frame.SunAltTrueDeg:F1} deg ({w.Frame.Twilight}); DR {drNm:F1} nm off");
            Assert.That(w.Frame.HorizonContrast, Is.GreaterThan(0.9), "horizon clear");
            yield return TakeUpSextant(moon.Azimuth);

            var sight = new Sight();
            yield return Shoot(moonTarget, Limb.Lower, sight);
            var mark = sight.Mark;
            Assert.That(mark.Limb, Is.EqualTo(Limb.Lower), "lower limb");

            double hsCore = LimbHs(NavBody.Moon, Limb.Lower, mark, out double sdArcmin);
            double errArcmin = (mark.HsDeg - hsCore) * 60.0;
            var ns = Desk.Navigator.Sights[Desk.Navigator.Sights.Count - 1];
            double lopNm = DistanceFromLopNm(ns.Lop, Lat, Lon);
            SightReduction.HcZn(Lat, ns.DecDeg, SightReduction.Lha(ns.GhaDeg, Lon), out double hcTrue, out _);
            double circleNm = (ns.Breakdown.Ho - hcTrue) * 60.0;
            TestContext.WriteLine($"Moon lower limb: reading {Fmt(mark.HsDeg)} vs Core {Fmt(hsCore)}: error {errArcmin:+0.00;-0.00}' ({sight.Fit}); " +
                                  $"SD {sdArcmin:F2}' topocentric; parallax {ns.Breakdown.ParallaxArcmin:F2}', SD {ns.Breakdown.SemiDiameterArcmin:F2}' in the reduction; " +
                                  $"intercept {ns.Lop.InterceptNm:+0.0;-0.0} nm from the DR; LOP {lopNm:F3} nm from the truth (circle {circleNm:+0.000;-0.000} nm)");
            Assert.That(Math.Abs(errArcmin), Is.LessThan(0.1), "lower-limb reading within 0.1' of Core");
            Assert.That(lopNm, Is.LessThan(1.0), "line of position within one nautical mile of the true position");
        }

        [UnityTest, Timeout(600000)]
        public IEnumerator MoonUpperLimb_InferredAndLineOfPositionWithinOneMile()
        {
            var w = World.Instance;
            var utc = new DateTime(2026, 11, 23, 23, 0, 0, DateTimeKind.Utc);
            double drNm = PoseWorld(utc);
            var moonTarget = SkyTarget.Body(NavBody.Moon);
            Horizontal moon = w.AltAz(moonTarget);
            BodyState mb = w.Frame.Bodies[(int)NavBody.Moon];
            double limbFromDownDeg = BrightLimbFromDownDeg(Lat, Lon, w.HeightOfEyeM, UtTime.FromDateTime(utc));
            TestContext.WriteLine($"{utc:u}: Moon true alt {moon.AltTrue:F2} Zn {moon.Azimuth:F1}, illuminated {mb.IlluminatedFraction:F3}, bright limb " +
                                  $"{limbFromDownDeg:F0} deg from straight down; Sun {w.Frame.SunAltTrueDeg:F1} deg, horizon contrast {w.Frame.HorizonContrast:F2}; DR {drNm:F1} nm off");
            Assert.That(mb.IlluminatedFraction, Is.GreaterThan(0.95), "Moon near full");
            Assert.That(limbFromDownDeg, Is.GreaterThan(120.0), "upper limb lit");
            yield return TakeUpSextant(moon.Azimuth);

            var sight = new Sight();
            yield return Shoot(moonTarget, Limb.Upper, sight);
            var mark = sight.Mark;
            Assert.That(mark.Limb, Is.EqualTo(Limb.Upper), "upper limb inferred from the reading");

            double hsCore = LimbHs(NavBody.Moon, Limb.Upper, mark, out double sdArcmin);
            double errArcmin = (mark.HsDeg - hsCore) * 60.0;
            var nav = Desk.Navigator;
            int index = nav.Sights.Count - 1;
            var ns = nav.Sights[index];
            double lopNm = DistanceFromLopNm(ns.Lop, Lat, Lon);
            TestContext.WriteLine($"Moon upper limb: reading {Fmt(mark.HsDeg)} vs Core {Fmt(hsCore)}: error {errArcmin:+0.00;-0.00}' ({sight.Fit}); " +
                                  $"SD {sdArcmin:F2}' topocentric, {ns.Breakdown.SemiDiameterArcmin:+0.00;-0.00}' in the reduction; " +
                                  $"intercept {ns.Lop.InterceptNm:+0.0;-0.0} nm from the DR; LOP {lopNm:F3} nm from the truth");
            Assert.That(Desk.Slips.GetContent(index).Limb, Is.EqualTo(Limb.Upper), "slip shows the upper limb");
            Assert.That(Math.Abs(errArcmin), Is.LessThan(0.1), "upper-limb reading within 0.1' of Core");
            Assert.That(lopNm, Is.LessThan(1.0), "line of position within one nautical mile of the true position");

            // The slip's limb mark flips the sight to the lower limb and back, reworking it each time.
            double ho = ns.Breakdown.Ho;
            nav.FlipLimb(index);
            Assert.That(nav.Sights[index].Mark.Limb, Is.EqualTo(Limb.Lower), "flipped to the lower limb");
            Assert.That(Desk.Slips.GetContent(index).Limb, Is.EqualTo(Limb.Lower), "slip shows the lower limb");
            Assert.That((nav.Sights[index].Breakdown.Ho - ho) * 60.0, Is.EqualTo(-2.0 * ns.Breakdown.SemiDiameterArcmin).Within(0.05),
                "lower limb: Ho up by twice the semi-diameter");
            nav.FlipLimb(index);
            Assert.That(nav.Sights[index].Breakdown.Ho, Is.EqualTo(ho).Within(1e-9), "flipped back");
        }

        // ---------------------------------------------------------------- the player

        // The world: true position and time, DR off the truth, an index error, time stopped. Returns the DR's miss, nm.
        double PoseWorld(DateTime utc)
        {
            var w = World.Instance;
            w.TimeScale = 0;
            w.SetTime(utc);
            w.SetPosition(Lat, Lon);
            w.SextantIndexErrorArcmin = IndexErrorArcmin;
            w.DrLatitudeDeg = Lat + DrDLatDeg;
            w.DrLongitudeDeg = Lon + DrDLonDeg;
            double drNm = DistanceNm(w.DrLatitudeDeg, w.DrLongitudeDeg, Lat, Lon);
            Assert.That(drNm, Is.InRange(20.0, 40.0), "DR 20 to 40 nm off");
            return drNm;
        }

        Vector3 Level(double azimuthDeg) => new Vector3((float)Angles.Sind(azimuthDeg), 0f, (float)Angles.Cosd(azimuthDeg));

        void Look(double azimuthDeg)
        {
            var space = Rig.Origin.CameraFloorOffsetObject.transform;
            var rot = Quaternion.Inverse(space.rotation) * Quaternion.LookRotation(Level(azimuthDeg), Vector3.up);
            var s = new XRSimulatedHMDState();
            s.Reset();
            s.isTracked = true;
            s.trackingState = (int)(UnityEngine.XR.InputTrackingState.Position | UnityEngine.XR.InputTrackingState.Rotation);
            s.centerEyePosition = s.devicePosition = s.leftEyePosition = s.rightEyePosition = m_HeadTracking;
            s.centerEyeRotation = s.deviceRotation = s.leftEyeRotation = s.rightEyeRotation = rot;
            InputSystem.QueueStateEvent(m_Hmd, s);
        }

        // Picks the sextant up with the right hand and seats it at the eye, looking along the given azimuth.
        IEnumerator TakeUpSextant(double azimuthDeg)
        {
            m_Sextant = (SextantDevice)InstrumentsRoot.Instance.Sextant;
            Assert.That(Desk.Navigator.IsBound, Is.True, "Navigator bound to PlayRoot.Instruments.Sextant");
            m_Marks.Clear();
            m_Sextant.SightMarked += m => m_Marks.Add(m);

            SpawnSimulator();
            yield return WaitForSimulatedDevices();
            TakeOverSimulatedControllers();
            m_Hmd = InputSystem.GetDevice<XRSimulatedHMD>();
            var space = Rig.Origin.CameraFloorOffsetObject.transform;
            m_HeadTracking = m_Hmd.centerEyePosition.ReadValue();
            if (m_HeadTracking.y < 1.2f) m_HeadTracking = new Vector3(0f, 1.6f, 0f);
            Look(azimuthDeg);

            var right = m_RightController = SimulatedController(right: true);
            var hand = InstrumentsRoot.Instance.Right;
            QueueController(SimulatedController(right: false), k_LeftParked, Quaternion.identity);
            var rotation = Quaternion.identity;
            var position = new Vector3(0.2f, 1.0f, 0.3f);
            QueueController(right, position, rotation);
            yield return WaitUntil(() => hand.Modality == HandModality.Controller && Rig.RightController.activeInHierarchy, "right controller tracked");
            yield return WaitFrames(3);
            var interactor = Rig.RightController.GetComponentsInChildren<NearFarInteractor>().Single();
            var castOffset = interactor.nearInteractionCaster.effectiveCastOrigin.position - Rig.RightController.transform.position;
            position = space.InverseTransformPoint(m_Sextant.Body.colliders[0].bounds.center - castOffset);
            QueueController(right, position, rotation);
            yield return WaitFrames(3);
            QueueController(right, position, rotation, grip: 1f);
            yield return WaitUntil(() => m_Sextant.Held && m_Sextant.Body.Holder == hand, "sextant held by the right hand");

            var turned = Quaternion.FromToRotation(m_Sextant.Body.transform.forward, Rig.Head.forward) * rotation;
            QueueController(right, position, turned, grip: 1f);
            yield return WaitFrames(5);
            var eyepiece = Holdable.Compose(hand.Pose, m_Sextant.Body.HandOffset).position;
            position += space.InverseTransformVector(Rig.Head.position + Rig.Head.forward * 0.03f - eyepiece);
            QueueController(right, position, turned, grip: 1f);
            yield return WaitUntil(() => m_Sextant.AtEye, "sextant seated at the eye");
            m_HandPosition = position;
            m_HandRotation = turned;

            // Wiring: the portal shows the live scope texture.
            var portal = Rig.Head.Find("Sextant Eyepiece");
            Assert.That(portal != null && portal.gameObject.activeInHierarchy, Is.True, "eyepiece portal shown at the eye");
            Assert.That(portal.GetComponentInChildren<Renderer>().sharedMaterial.GetTexture("_MainTex"), Is.SameAs(Scope.Texture), "portal shows Scope.Texture");
            Assert.That(Scope.Active, Is.True, "scope cameras running");

            m_N = Scope.Texture.width;
            m_PxPerTan = 0.5 * m_N / Math.Tan(0.5 * Scope.TrueFieldDeg * Angles.DegToRad);
            m_Readback = new Texture2D(m_N, m_N, TextureFormat.RGBA32, false, false);
            m_Luma = new float[m_N * m_N];
            m_Sum = new float[m_N * m_N];
        }

        sealed class Sight
        {
            public SightMark Mark;
            public string Name, Fit;
            public double AzimuthDeg;
        }

        // One sight: turn to the target's azimuth, find the reading of coincidence from the scope image (a star's
        // centroid, or the given limb of the Sun or Moon), set it, mark it with the trigger, check the Navigator took it.
        IEnumerator Shoot(SkyTarget target, Limb limb, Sight result)
        {
            bool disc = limb != Limb.Center;
            var w = World.Instance;
            var nav = Desk.Navigator;
            string name = w.Name(target);
            double az = w.AltAz(target).Azimuth;
            var toward = Level(az);
            Look(az);
            yield return WaitUntil(() => Vector3.Angle(Rig.Head.forward, toward) < 0.01f
                                         && Vector3.Angle(m_Sextant.TelescopeRotation * Vector3.forward, toward) < 0.01f,
                $"head and telescope on {name}'s azimuth");

            // Coarse: sweep the arc until the body shows in the centre column, then step the reading by the angle
            // between its image and the horizon's until it is close (a limb is measured clear of the horizon only).
            double tolerance = (disc ? 2.0 : 0.5) / 60.0;
            double reading = double.NaN;
            var m = new Measure();
            var trail = new List<string>();
            for (double r = 2.0; r <= 90.0 && double.IsNaN(reading); r += 6.0)
            {
                m_Sextant.SetReading(r);
                yield return Capture(m, limb);
                trail.Add(m.Found ? $"{r:F2}: {m.AboveHorizonDeg * 60.0:+0.0;-0.0}'" : $"{r:F2}: -");
                if (!m.Found) continue;
                double next = r + m.AboveHorizonDeg;
                for (int it = 0; it < 4 && m.Found; it++)
                {
                    m_Sextant.SetReading(next);
                    yield return Capture(m, limb);
                    trail.Add(m.Found ? $"{next:F2}: {m.AboveHorizonDeg * 60.0:+0.0;-0.0}'" : $"{next:F2}: -");
                    if (!m.Found) break;
                    next += m.AboveHorizonDeg;
                    if (Math.Abs(m.AboveHorizonDeg) < tolerance) { reading = next; break; }
                }
            }
            Assert.That(reading, Is.Not.NaN, $"{name}: found in the scope and brought near the horizon (reading: image above the horizon) " + string.Join(", ", trail));

            // The horizon, measured with the arm swung 20 degrees clear of the body: it depends only on the telescope's
            // pointing, and a body in the field veils the whole field with its glare (the Moon at night lowers the
            // horizon step twentyfold, and the glare's gradient then reads the horizon a third of a pixel low).
            m_Sextant.SetReading(reading < 25.0 ? reading + 20.0 : reading - 20.0);
            yield return Capture(m, limb);
            double horizonRow = m.HorizonRow;

            // Fine: image height above that horizon against the reading, either side of coincidence, clear of the
            // edge; the reading where the fitted line crosses zero.
            double sx = 0, sy = 0, sxx = 0, sxy = 0;
            foreach (double off in FitOffsetsArcmin)
            {
                double r = reading + off / 60.0;
                m_Sextant.SetReading(r);
                yield return Capture(m, limb);
                Assert.That(m.Found, Is.True, $"{name}: seen at reading {r:F3}");
                double above = AboveDeg(m.ImageRow, horizonRow);
                sx += r; sy += above; sxx += r * r; sxy += r * above;
            }
            int n = FitOffsetsArcmin.Length;
            double slope = (n * sxy - sx * sy) / (n * sxx - sx * sx);
            double intercept = (sy - slope * sx) / n;
            double coincidence = -intercept / slope;
            Assert.That(slope, Is.EqualTo(-1.0).Within(0.05), $"{name}: the image moves one for one with the arc");

            // Set it, look once more, and mark with the trigger.
            m_Sextant.SetReading(coincidence);
            yield return Capture(m, limb);
            double residualArcmin = AboveDeg(m.ImageRow, horizonRow) * 60.0;
            int before = m_Marks.Count, sightsBefore = nav.Sights.Count;
            QueueController(m_RightController, m_HandPosition, m_HandRotation, grip: 1f, trigger: 1f);
            yield return WaitUntil(() => m_Marks.Count == before + 1, $"{name}: SightMarked after the trigger");
            QueueController(m_RightController, m_HandPosition, m_HandRotation, grip: 1f);
            yield return WaitFrames(3);

            var mark = m_Marks[before];
            Assert.That(mark.Target, Is.EqualTo(target), $"{name}: World.Pick along the index mirror's line of sight");
            Assert.That(mark.HsDeg, Is.EqualTo(coincidence), $"{name}: Hs is the reading as set");
            Assert.That(nav.Sights.Count, Is.EqualTo(sightsBefore + 1), $"{name}: the Navigator took the sight");
            Assert.That(nav.Sights[nav.Sights.Count - 1].Reduced, Is.True, $"{name}: reduced");
            result.Mark = mark;
            result.Name = name;
            result.AzimuthDeg = az;
            // (A limb touching the horizon cannot be measured against it, so only a star's residual is reported.)
            result.Fit = $"fit slope {slope:F4}, " + (disc ? "" : $"star {residualArcmin:+0.00;-0.00}' above the horizon after setting, ") +
                         $"height of eye {mark.HeightOfEyeM:F2} m";
        }

        // ---------------------------------------------------------------- the scope image

        sealed class Measure
        {
            public bool Found;
            /// <summary>Star centroid or limb, and horizon edge: rows from the bottom of the image, continuous.</summary>
            public double ImageRow, HorizonRow;
            /// <summary>Angle of the body's image above the horizon's, degrees (telescope frame).</summary>
            public double AboveHorizonDeg;
            /// <summary>Mean linear luminance inside the field stop, the darkest row of the horizon columns, and the horizon
            /// step's contrast (sky - sea) / (sky + sea).</summary>
            public double FieldMean, DarkestRow, HorizonContrast;
        }

        // Averages Frames fresh composites of the scope texture into linear luminance, then measures the horizon edge
        // (from columns away from the centre) and the star or the disc's limb in the centre column.
        IEnumerator Capture(Measure m, Limb limb)
        {
            Array.Clear(m_Sum, 0, m_Sum.Length);
            int start = Scope.CompositeCount;
            for (int f = 0; f < Frames; f++)
            {
                int target = start + 2 + f;
                for (int frames = 0; Scope.CompositeCount < target; frames++)
                {
                    yield return null;
                    Assert.That(frames, Is.LessThan(120), "scope composites");
                }
                var prev = RenderTexture.active;
                RenderTexture.active = (RenderTexture)Scope.Texture;
                m_Readback.ReadPixels(new Rect(0, 0, m_N, m_N), 0, 0, false);
                m_Readback.Apply(false);
                RenderTexture.active = prev;
                var px = m_Readback.GetPixels32();
                for (int i = 0; i < px.Length; i++)
                    m_Sum[i] += 0.2126f * s_SrgbToLinear[px[i].r] + 0.7152f * s_SrgbToLinear[px[i].g] + 0.0722f * s_SrgbToLinear[px[i].b];
            }
            for (int i = 0; i < m_Sum.Length; i++) m_Luma[i] = m_Sum[i] / Frames;
            Analyse(m, limb);
        }

        void Analyse(Measure m, Limb limb)
        {
            bool disc = limb != Limb.Center;
            int n = m_N, c = n / 2;
            int lo = c - (int)(0.42 * n), hi = c + (int)(0.42 * n);   // rows well inside the field stop

            double fieldSum = 0;
            int fieldCount = 0;
            for (int y = lo; y <= hi; y++)
            for (int x = lo; x <= hi; x++)
            {
                if ((x - c) * (x - c) + (y - c) * (y - c) > (hi - c) * (hi - c)) continue;
                fieldSum += m_Luma[y * n + x];
                fieldCount++;
            }
            m.FieldMean = fieldSum / fieldCount;

            // Row background: mean over two column blocks either side of the centre (the horizon is level), clear of
            // the star or of the disc and the brightest of its glow.
            int inner = disc ? DiscBackground : 3 * StarBand, outer = disc ? DiscBackgroundOuter : 150;
            var row = new double[n];
            for (int y = lo; y <= hi; y++)
            {
                double s = 0;
                int count = 0;
                for (int x = c - outer; x <= c + outer; x++)
                {
                    if (Math.Abs(x - c) < inner) continue;
                    s += m_Luma[y * n + x];
                    count++;
                }
                row[y] = s / count;
            }
            m.DarkestRow = row.Skip(c - 250).Take(501).Min();   // rows whose horizon columns are all inside the field stop

            // Horizon: the step between a smooth sky above and a smooth sea below. Lines are fitted to the rows
            // EdgeFit..EdgeFit+5 away on each side of a candidate row; the candidate whose step is largest against
            // the scatter about those lines wins (the wave-textured sea further down scatters and loses). Only rows whose
            // horizon columns are all inside the field stop: where they cross it, the stop is a step of its own, and
            // under a moonlit night sky (a weak horizon) it would win.
            int k = -1;
            double bestScore = 0;
            for (int y = Math.Max(lo, c - 250) + EdgeFit + 6; y <= Math.Min(hi, c + 250) - EdgeFit - 6; y++)
            {
                FitLine(row, y + EdgeFit, y + EdgeFit + 5, y, out double skyAt, out double skyRms);
                FitLine(row, y - EdgeFit - 5, y - EdgeFit, y, out double seaAt, out double seaRms);
                double score = Math.Abs(skyAt - seaAt) / (skyRms + seaRms + 1e-5);
                if (score > bestScore) { bestScore = score; k = y; }
            }
            m.Found = false;
            m.HorizonRow = double.NaN;
            m.HorizonContrast = 0;
            if (k < 0) return;   // no horizon (a whited-out field): nothing to measure against
            m.HorizonRow = Edge(row, k, EdgeFit, out m.HorizonContrast);

            if (disc) DiscLimb(m, lo, hi, limb == Limb.Upper);
            else Star(m, row, lo, hi);
            if (m.Found) m.AboveHorizonDeg = AboveDeg(m.ImageRow, m.HorizonRow);
        }

        // Angle of an image row above a horizon row, degrees (telescope frame).
        double AboveDeg(double imageRow, double horizonRow) =>
            (Math.Atan((imageRow - 0.5 * m_N) / m_PxPerTan) - Math.Atan((horizonRow - 0.5 * m_N) / m_PxPerTan)) * Angles.RadToDeg;

        // A step edge drawn with one pixel of box coverage, brighter or darker above: exactly one row p is partly
        // covered, and the edge is p plus the fraction of it that takes the value below. That fraction is measured
        // against the profile above and below extrapolated into p from its clean neighbours: a line through the four
        // rows above, a parabola through the three below. Neighbours farther out are not used: a profile that steepens
        // into the edge (the sea brightening toward the horizon under aerial perspective) is then misread, and a line
        // through rows 3 to 8 below read the horizon half a pixel low on such a sea.
        static double Edge(double[] profile, int near, int search, out double contrast)
        {
            int p = near;
            for (int y = near - search; y <= near + search; y++)
                if (Math.Abs(profile[y + 1] - profile[y - 1]) > Math.Abs(profile[p + 1] - profile[p - 1])) p = y;
            double above = profile[p + 1] + 0.5 * profile[p + 2] - 0.5 * profile[p + 4];
            double below = 3.0 * profile[p - 1] - 3.0 * profile[p - 2] + profile[p - 3];
            contrast = Math.Abs(above - below) / (above + below + 1e-9);
            return p + (above - profile[p]) / (above - below);
        }

        // Star: the telescope looks along the star's azimuth, so its image is in the centre column. The largest 3x3 sum
        // of excess over the row background there, against the scatter of such sums, then its centroid.
        void Star(Measure m, double[] row, int lo, int hi)
        {
            int n = m_N, c = n / 2;
            int bx = c, by = -1;
            double best = 0, s2 = 0;
            int samples = 0;
            for (int y = lo + 1; y <= hi - 1; y++)
            for (int x = c - StarBand; x <= c + StarBand; x++)
            {
                double v = 0;
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                    v += m_Luma[(y + dy) * n + x + dx] - row[y + dy];
                s2 += v * v;
                samples++;
                if (v > best) { best = v; bx = x; by = y; }
            }
            double noise = Math.Sqrt(s2 / samples);
            m.Found = by >= 0 && best > 7.0 * noise;
            if (!m.Found) return;
            double sw = 0, swy = 0;
            for (int y = by - StarWindow; y <= by + StarWindow; y++)
            for (int x = bx - StarWindow; x <= bx + StarWindow; x++)
            {
                if (y < lo || y > hi) continue;
                double v = m_Luma[y * n + x] - row[y];
                sw += v; swy += v * (y + 0.5);
            }
            m.ImageRow = swy / sw;
        }

        // Lower or upper limb of the Sun or Moon: the telescope looks along the body's azimuth, so the disc's lowest and
        // highest points are in the centre column. Its bright run (within a fifth of the column's range of its brightest
        // value) must be at least 8 rows tall and end clear of the window; the edge at its foot (lower) or head (upper)
        // is measured as the horizon's.
        void DiscLimb(Measure m, int lo, int hi, bool upper)
        {
            int n = m_N, c = n / 2;
            var col = new double[n];
            double max = 0, min = double.MaxValue;
            for (int y = lo; y <= hi; y++)
            {
                for (int x = c - 1; x <= c + 1; x++) col[y] += m_Luma[y * n + x] / 3.0;
                max = Math.Max(max, col[y]);
                min = Math.Min(min, col[y]);
            }
            m.Found = false;
            if (max - min < 0.1) return;
            double bright = max - 0.2 * (max - min);
            int step = upper ? -1 : 1;
            for (int y = upper ? hi - 8 : lo + 8; upper ? y >= lo + 12 : y <= hi - 12; y += step)
            {
                if (col[y] < bright || col[y - step] >= bright) continue;
                int run = 0;
                while (y + step * run >= lo && y + step * run <= hi && col[y + step * run] >= bright) run++;
                if (run < 8) continue;
                // Edge expects the disc above and the glow-lit background below; for the upper limb, mirror the column
                // (row i spans [i, i + 1], so a mirrored edge at e is at n - e).
                double contrast;
                double edge = upper ? n - Edge(col.Reverse().ToArray(), n - 1 - y, 1, out contrast) : Edge(col, y, 1, out contrast);
                if (contrast < 0.01) return;
                m.ImageRow = edge;
                m.Found = true;
                return;
            }
        }

        // Least-squares line through rows y0..y1 of a profile: its value at row `at` and the RMS scatter about it.
        static void FitLine(double[] profile, int y0, int y1, int at, out double value, out double rms)
        {
            double n = y1 - y0 + 1, sx = 0, sy = 0, sxx = 0, sxy = 0;
            for (int y = y0; y <= y1; y++) { sx += y; sy += profile[y]; sxx += (double)y * y; sxy += y * profile[y]; }
            double b = (n * sxy - sx * sy) / (n * sxx - sx * sx), a = (sy - b * sx) / n;
            double ss = 0;
            for (int y = y0; y <= y1; y++) { double r = profile[y] - (a + b * y); ss += r * r; }
            value = a + b * at;
            rms = Math.Sqrt(ss / n);
        }

        // ---------------------------------------------------------------- Core helpers

        /// <summary>The first minute after noon UT on 2026-11-23 when the Sun sinks through the middle of nautical
        /// twilight at the given place (Core's Sun).</summary>
        static DateTime EveningTwilight(double lat, double lon, double eye)
        {
            var observer = new Observer(lat, lon, eye, Corrections.StandardTemperatureC, Corrections.StandardPressureHpa);
            var t0 = new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);
            double prev = Landfall.Core.Sky.SunAltitude(UtTime.FromDateTime(t0), observer);
            for (int minute = 1; minute <= 12 * 60; minute++)
            {
                var t = t0.AddMinutes(minute);
                double alt = Landfall.Core.Sky.SunAltitude(UtTime.FromDateTime(t), observer);
                if (prev > TwilightSunAltDeg && alt <= TwilightSunAltDeg) return t;
                prev = alt;
            }
            throw new InvalidOperationException("no evening twilight found");
        }

        /// <summary>The first ten-minute mark after 2026-11-23 00:00 UT when, at the given place, the Moon stands 35 to 60
        /// degrees high in twilight (Sun 3 to 9 degrees down, horizon clear, Moon bright against the sky) at least 40
        /// degrees from the Sun, with its lower limb lit: the bright limb within 60 degrees of straight down (Core's
        /// topocentric places; the bright limb faces the Sun along the great circle).</summary>
        static DateTime MoonTime(double lat, double lon, double eye, out double limbFromDownDeg)
        {
            var observer = new Observer(lat, lon, eye, Corrections.StandardTemperatureC, Corrections.StandardPressureHpa);
            var t0 = new DateTime(2026, 11, 23, 0, 0, 0, DateTimeKind.Utc);
            var down = new Vec3d(0, -1, 0);
            for (int step = 0; step < 60 * 144; step++)
            {
                var t = t0.AddMinutes(10 * step);
                double ut = UtTime.FromDateTime(t);
                double sunAlt = Landfall.Core.Sky.SunAltitude(ut, observer);
                if (sunAlt < -9.0 || sunAlt > -3.0) continue;
                Vec3d moon = Landfall.Core.Sky.BodyDirection(NavBody.Moon, ut, observer, false);
                double moonAlt = Angles.Asind(moon.Y);
                if (moonAlt < 35.0 || moonAlt > 60.0) continue;
                Vec3d sun = Landfall.Core.Sky.BodyDirection(NavBody.Sun, ut, observer, false);
                if (Angles.Acosd(Vec3d.Dot(sun, moon)) < 40.0) continue;
                Vec3d toward = (sun - moon * Vec3d.Dot(sun, moon)).Normalized, below = (down - moon * Vec3d.Dot(down, moon)).Normalized;
                limbFromDownDeg = Angles.Acosd(Math.Max(-1.0, Math.Min(1.0, Vec3d.Dot(toward, below))));
                if (limbFromDownDeg <= 60.0) return t;
            }
            throw new InvalidOperationException("no Moon sight time found");
        }

        /// <summary>Angle of the Moon's bright limb (toward the Sun along the great circle) from straight down the Moon's
        /// vertical, degrees (Core's topocentric places): over 90 means the upper limb is the lit one.</summary>
        static double BrightLimbFromDownDeg(double lat, double lon, double eye, double ut)
        {
            var observer = new Observer(lat, lon, eye, Corrections.StandardTemperatureC, Corrections.StandardPressureHpa);
            Vec3d moon = Landfall.Core.Sky.BodyDirection(NavBody.Moon, ut, observer, false);
            Vec3d sun = Landfall.Core.Sky.BodyDirection(NavBody.Sun, ut, observer, false);
            var down = new Vec3d(0, -1, 0);
            Vec3d toward = (sun - moon * Vec3d.Dot(sun, moon)).Normalized, below = (down - moon * Vec3d.Dot(down, moon)).Normalized;
            return Angles.Acosd(Math.Max(-1.0, Math.Min(1.0, Vec3d.Dot(toward, below))));
        }

        /// <summary>The Hs a perfect observer reads with a body's lower (upper) limb on the horizon: Core's topocentric
        /// true altitude of the centre minus (plus) the topocentric semi-diameter, made apparent with that limb's
        /// refraction, plus dip and index error, at the mark's time and height of eye.</summary>
        static double LimbHs(NavBody body, Limb limb, in SightMark mark, out double sdArcmin)
        {
            var w = World.Instance;
            double ut = UtTime.FromDateTime(mark.ChronometerTime.AddSeconds(-w.ChronometerErrorSec));
            var observer = new Observer(Lat, Lon, mark.HeightOfEyeM, w.TemperatureC, w.PressureHpa);
            Horizontal h = Landfall.Core.Sky.Body(body, ut, observer);
            sdArcmin = h.SemiDiameterArcmin;
            double side = limb == Limb.Upper ? 1.0 : -1.0;
            double ha = Corrections.ApparentFromTrueAltitude(h.AltTrue + side * sdArcmin / 60.0, w.TemperatureC, w.PressureHpa);
            return ha + (Corrections.DipArcmin(mark.HeightOfEyeM) + IndexErrorArcmin) / 60.0;
        }

        /// <summary>Distance of a position from a line of position (the great circle through its foot at right angles
        /// to the azimuth), nautical miles.</summary>
        static double DistanceFromLopNm(in Lop lop, double lat, double lon)
        {
            Vec3d ap = EqualAltitudeCircle.ToVector(lop.ApLatDeg, lop.ApLonDeg);
            var north = new Vec3d(-Angles.Sind(lop.ApLatDeg) * Angles.Cosd(lop.ApLonDeg), -Angles.Sind(lop.ApLatDeg) * Angles.Sind(lop.ApLonDeg), Angles.Cosd(lop.ApLatDeg));
            var east = new Vec3d(-Angles.Sind(lop.ApLonDeg), Angles.Cosd(lop.ApLonDeg), 0.0);
            double p = lop.InterceptNm / SightReduction.NmPerDegree;
            Vec3d u = north * Angles.Cosd(lop.ZnDeg) + east * Angles.Sind(lop.ZnDeg);
            Vec3d tangent = u * Angles.Cosd(p) - ap * Angles.Sind(p);     // azimuth direction at the foot: the LOP's pole
            return Math.Abs(Angles.Asind(Vec3d.Dot(EqualAltitudeCircle.ToVector(lat, lon), tangent))) * SightReduction.NmPerDegree;
        }

        static double DistanceNm(double lat1, double lon1, double lat2, double lon2)
        {
            Vec3d a = EqualAltitudeCircle.ToVector(lat1, lon1), b = EqualAltitudeCircle.ToVector(lat2, lon2);
            return Math.Atan2(Vec3d.Cross(a, b).Length, Vec3d.Dot(a, b)) * Angles.RadToDeg * 60.0;
        }

        static string Fmt(double deg) => $"{Math.Floor(deg):F0}° {(deg - Math.Floor(deg)) * 60.0:00.00}'";
    }
}
