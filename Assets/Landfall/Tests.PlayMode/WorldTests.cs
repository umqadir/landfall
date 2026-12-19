using System;
using System.Collections;
using Landfall.App;
using Landfall.Common;
using Landfall.Core;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Landfall.PlayModeTests
{
    public sealed class WorldTests : MainSceneFixture
    {
        [UnityTest]
        public IEnumerator World_IsBuilt_AndAnswersCoreBackedQueries()
        {
            var w = World.Instance;
            Assert.That(w, Is.Not.Null);
            Assert.That(Rig.Origin.transform.parent, Is.SameAs(w.BoatRoot), "XR Origin under BoatRoot");
            Assert.That(Bootstrap.Instance.Sky.Scope, Is.Not.Null);
            Assert.That(Bootstrap.Instance.Sky.Scope.Texture, Is.Not.Null);
            Assert.That(w.Stars.Count, Is.GreaterThan(8000));

            w.TimeScale = 0;
            w.SetTime(new DateTime(2026, 3, 20, 12, 0, 0, DateTimeKind.Utc));
            yield return null;
            Assert.That(w.Utc, Is.EqualTo(new DateTime(2026, 3, 20, 12, 0, 0, DateTimeKind.Utc)).Within(TimeSpan.FromMilliseconds(1)));

            // Sun GP is its declination and -GHA straight from Core's almanac.
            BodyAlmanac sun = Almanac.Body(NavBody.Sun, w.UtDays);
            w.GeographicalPosition(SkyTarget.Body(NavBody.Sun), out double lat, out double lon);
            Assert.That(lat, Is.EqualTo(sun.Dec).Within(1e-9));
            Assert.That(Angles.Norm180(lon + sun.Gha), Is.EqualTo(0).Within(1e-9));

            // A navigational star: named, flagged, and its GP agrees with the Almanac place.
            SkyTarget vega = SkyTarget.NavStar(NavStars.IndexOf("Vega"));
            Assert.That(vega.IsNavigational, Is.True);
            Assert.That(w.Name(vega), Is.EqualTo("Vega"));
            Almanac.Star(vega.NavStarIndex, w.UtDays, out double sha, out double dec);
            w.GeographicalPosition(vega, out lat, out lon);
            Assert.That(lat, Is.EqualTo(dec).Within(1e-9));
            Assert.That(Angles.Norm180(lon + Almanac.GhaAries(w.UtDays) + sha), Is.EqualTo(0).Within(1e-9));

            w.SetHeading(90);
            Assert.That(w.BoatRoot.forward.x, Is.EqualTo(1f).Within(1e-5f), "heading 90 puts BoatRoot +Z on east");
            w.SetHeading(0);
            Assert.That(w.HeightOfEyeM, Is.GreaterThan(w.DeckHeightM - 0.01));
        }
    }
}
