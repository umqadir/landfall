using System;
using System.Collections.Generic;
using Landfall.Common;
using NUnit.Framework;

namespace Landfall.Editor.Tests
{
    public sealed class DebugHooksTests
    {
        readonly List<(string key, string value)> m_Changes = new List<(string, string)>();

        void Record(string key, string value) => m_Changes.Add((key, value));

        [SetUp]
        public void SetUp()
        {
            DebugHooks.Clear();
            m_Changes.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            DebugHooks.Changed -= Record;
            DebugHooks.Clear();
        }

        [Test]
        public void Apply_SetsTypedAndFreeFormKeys()
        {
            DebugHooks.Apply("utc=2024-03-20T03:06:00Z;lat=41.5;lon=-70.25;a=1");

            Assert.That(DebugHooks.UtcOverride, Is.EqualTo(new DateTime(2024, 3, 20, 3, 6, 0, DateTimeKind.Utc)));
            Assert.That(DebugHooks.UtcOverride.Value.Kind, Is.EqualTo(DateTimeKind.Utc));
            Assert.That(DebugHooks.LatitudeDeg, Is.EqualTo(41.5));
            Assert.That(DebugHooks.LongitudeDeg, Is.EqualTo(-70.25));
            Assert.That(DebugHooks.GetDouble("lat", double.NaN), Is.EqualTo(41.5));
            Assert.That(DebugHooks.GetDouble("LON", double.NaN), Is.EqualTo(-70.25), "keys are case-insensitive");
            Assert.That(DebugHooks.GetBool("a"), Is.True);
            Assert.That(DebugHooks.Get("a"), Is.EqualTo("1"));
            Assert.That(DebugHooks.All.Keys, Is.EquivalentTo(new[] { "utc", "lat", "lon", "a" }));
        }

        [Test]
        public void Apply_AcceptsCommaAndWhitespaceSeparatorsAndBareKeys()
        {
            DebugHooks.Apply("x=2.5, y=off\tflag");

            Assert.That(DebugHooks.GetDouble("x", 0), Is.EqualTo(2.5));
            Assert.That(DebugHooks.GetBool("y", fallback: true), Is.False);
            Assert.That(DebugHooks.GetBool("flag"), Is.True, "a bare key means true");
        }

        [Test]
        public void GetDoubleAndGetBool_ReturnFallbackWhenMissingOrUnparseable()
        {
            DebugHooks.Set("word", "maybe");

            Assert.That(DebugHooks.GetDouble("word", 7.5), Is.EqualTo(7.5));
            Assert.That(DebugHooks.GetBool("word", fallback: true), Is.True);
            Assert.That(DebugHooks.GetBool("word", fallback: false), Is.False);
            Assert.That(DebugHooks.GetDouble("missing", -1), Is.EqualTo(-1));
            Assert.That(DebugHooks.GetBool("missing"), Is.False);
        }

        [Test]
        public void Apply_ThrowsOnUnparseableTypedValue()
        {
            Assert.Throws<FormatException>(() => DebugHooks.Apply("lat=north"));
            Assert.Throws<FormatException>(() => DebugHooks.Apply("utc=yesterday"));
            Assert.That(DebugHooks.LatitudeDeg, Is.Null);
            Assert.That(DebugHooks.UtcOverride, Is.Null);
        }

        [Test]
        public void Clear_RemovesEverythingAndRaisesChangedForEachKey()
        {
            DebugHooks.Apply("utc=2024-03-20T03:06:00Z;lat=1;b=2");
            DebugHooks.Changed += Record;

            DebugHooks.Clear();

            Assert.That(DebugHooks.All, Is.Empty);
            Assert.That(DebugHooks.UtcOverride, Is.Null);
            Assert.That(DebugHooks.LatitudeDeg, Is.Null);
            Assert.That(m_Changes, Is.EquivalentTo(new[] { ("utc", (string)null), ("lat", null), ("b", null) }));
        }

        [Test]
        public void Changed_RaisedOnSetAndRemove_NotWhenValueIsUnchanged()
        {
            DebugHooks.Changed += Record;

            DebugHooks.Set("k", "v");
            DebugHooks.Set("k", "v");
            DebugHooks.Set("k", null);
            DebugHooks.LatitudeDeg = 12.25;

            Assert.That(m_Changes, Is.EqualTo(new[] { ("k", "v"), ("k", (string)null), ("lat", "12.25") }));
        }
    }
}
