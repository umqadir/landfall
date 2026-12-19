using Landfall.Play;
using NUnit.Framework;

namespace Landfall.Desk.Tests
{
    public class DeskFormatTests
    {
        [Test]
        public void Positions()
        {
            Assert.AreEqual("41°23.6′ N", DeskFormat.Latitude(41.0 + 23.6 / 60));
            Assert.AreEqual("0°30.0′ S", DeskFormat.Latitude(-0.5));
            Assert.AreEqual("140°00.0′ W", DeskFormat.Longitude(-139.9999999));
            Assert.AreEqual("42°00.0′ N", DeskFormat.Latitude(41.99999));
        }

        [Test]
        public void CorrectionsAndAzimuth()
        {
            Assert.AreEqual("−2.9′", DeskFormat.Arcmin(-2.94));
            Assert.AreEqual("+0.3′", DeskFormat.Arcmin(0.26));
            Assert.AreEqual("047.3°", DeskFormat.Azimuth(47.31));
            Assert.AreEqual("000.0°", DeskFormat.Azimuth(359.98));
        }
    }
}
