using System;
using System.Collections;
using Landfall.App;
using Landfall.Common;
using Landfall.Core;
using Landfall.Play;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Landfall.PlayModeTests
{
    /// <summary>The voyage walks beats 1 to 5 on the real events (highlight, time scrubbed, position moved, sights marked
    /// by a stand-in sextant with readings from Core for the true position) and ends with a fix within 2 miles.</summary>
    public sealed class VoyageTests : MainSceneFixture
    {
        /// <summary>A sextant that marks perfect sights: Hs from Core's Hc at the true position and time.</summary>
        sealed class SightDouble : MonoBehaviour, ISextant
        {
            public bool Held => false;
            public bool AtEye => false;
            public double ReadingDeg { get; private set; }
            public SkyTarget Target => SkyTarget.None;
            public event Action ReadingChanged;
            public event Action<SightMark> SightMarked;

            public void Mark(int navStar)
            {
                var w = World.Instance;
                Almanac.Star(navStar, w.UtDays, out double sha, out double dec);
                double gha = Angles.Norm360(Almanac.GhaAries(w.UtDays) + sha);
                SightReduction.HcZn(w.LatitudeDeg, dec, SightReduction.Lha(gha, w.LongitudeDeg), out double ho, out _);
                double eye = w.HeightOfEyeM;
                ReadingDeg = Corrections.SimulateHs(SextantSight.Star(0.0, w.SextantIndexErrorArcmin, eye, w.TemperatureC, w.PressureHpa), ho);
                ReadingChanged?.Invoke();
                SightMarked?.Invoke(new SightMark(SkyTarget.NavStar(navStar), ReadingDeg, w.ChronometerTime, eye, Limb.Center));
            }
        }

        [TearDown]
        public void ClearBeatKey() => DebugHooks.Set(Voyage.KeyBeat, null);

        [UnityTest]
        public IEnumerator BeatsOneToFiveAdvanceOnRealEventsToAFix()
        {
            var v = Voyage.Instance;
            var w = World.Instance;
            var nav = Bootstrap.Instance.Play.Desk.Navigator;
            Assert.That(v, Is.Not.Null, "voyage installed");
            Assert.That(v.Beat, Is.EqualTo(0), "idle under the test runner");
            IEnumerator Reach(int beat) => WaitUntil(() => v.Beat == beat && !v.IsTransitioning, $"beat {beat}");

            DebugHooks.Set(Voyage.KeyBeat, "1");
            Assert.That(v.Beat, Is.EqualTo(1), "beat=1 starts the voyage");

            // 1. Stars have addresses: one star lit is not enough, a second one is.
            w.Highlight = SkyTarget.NavStar(1);
            yield return null;
            Assert.That(v.Beat == 1 && !v.IsTransitioning, "one star does not finish beat 1");
            w.Highlight = SkyTarget.NavStar(49);
            yield return Reach(2);

            // 2. The sky turns: 50 minutes is not enough, past the hour is.
            for (int i = 0; i < 20; i++) { w.ScrubTime(150.0); yield return null; }
            Assert.That(v.Beat == 2 && !v.IsTransitioning, "50 minutes of turning does not finish beat 2");
            for (int i = 0; i < 10; i++) { w.ScrubTime(150.0); yield return null; }
            yield return Reach(3);

            // 3. Move yourself: 2 degrees north is not enough, 6 is.
            double lat0 = w.LatitudeDeg;
            w.SetPosition(lat0 + 2.0, w.LongitudeDeg);
            yield return null;
            Assert.That(v.Beat == 3 && !v.IsTransitioning, "2 degrees does not finish beat 3");
            w.SetPosition(lat0 + 6.0, w.LongitudeDeg);
            yield return Reach(4);

            // 4. Measure: a Polaris sight whose circle passes through the pin.
            var go = new GameObject("Sight double");
            var sextant = go.AddComponent<SightDouble>();
            try
            {
                // The scene has the real sextant; this test marks sights through the double, so the navigator listens to it.
                nav.Bind(sextant);
                yield return WaitUntil(() => nav.IsBound && v.Sextant != null, "voyage finds a sextant and the navigator is bound");
                Assert.That(w.Frame.Twilight, Is.EqualTo(TwilightPhase.Nautical), "star beats are at nautical twilight");
                sextant.Mark(0);
                yield return Reach(5);

                // 5. Fix: two stars are not a three-body fix; the third is.
                var stars = SlipDemo.PickStars(3, w.UtDays, w.LatitudeDeg, w.LongitudeDeg);
                Assert.That(stars, Has.Count.EqualTo(3), "three stars up");
                sextant.Mark(stars[0]);
                sextant.Mark(stars[1]);
                yield return null;
                Assert.That(v.Beat == 5 && !v.IsTransitioning, "two sights do not finish beat 5");
                sextant.Mark(stars[2]);
                yield return Reach(6);

                Assert.That(nav.HasFix, Is.True, "beat 6 keeps the beat-5 fix");
                double fixNm = VoyagePlaces.DistanceNm(nav.Fix.LatDeg, nav.Fix.LonDeg, w.LatitudeDeg, w.LongitudeDeg);
                double drNm = VoyagePlaces.DistanceNm(w.DrLatitudeDeg, w.DrLongitudeDeg, w.LatitudeDeg, w.LongitudeDeg);
                TestContext.WriteLine($"fix {fixNm:F3} nm from the truth (DR {drNm:F1} nm off), {nav.Sights.Count} sights, {w.Utc:u}");
                Assert.That(drNm, Is.GreaterThan(3.0), "the DR was off, so the fix had to move");
                Assert.That(fixNm, Is.LessThan(2.0));
            }
            finally
            {
                nav.Bind(null); // the voyage rebinds the real sextant on its next lookup
                Object.Destroy(go);
            }
        }
    }
}
