using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Landfall.Common
{
    /// <summary>
    /// Static switchboard for debug, screenshot and test parameters (free-form key=value pairs plus
    /// the typed well-known keys utc, lat, lon). Has no scene dependency.
    /// </summary>
    public static class DebugHooks
    {
        public const string KeyUtc = "utc";
        public const string KeyLatitude = "lat";
        public const string KeyLongitude = "lon";

        /// <summary>Process environment variable applied at the start of every play session (see ResetForPlay).</summary>
        public const string SeedEnvironmentVariable = "LANDFALL_DEBUG";

        static readonly Dictionary<string, string> s_Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        static DateTime? s_UtcOverride;
        static double? s_LatitudeDeg;
        static double? s_LongitudeDeg;

        public static event Action<string, string> Changed;

        public static IReadOnlyDictionary<string, string> All => s_Values;

        /// <summary>Overridden UTC (treated as UT1), or null when not overridden. Always stored with Kind = Utc.</summary>
        public static DateTime? UtcOverride
        {
            get => s_UtcOverride;
            set
            {
                s_UtcOverride = value.HasValue ? ToUtc(value.Value) : (DateTime?)null;
                Store(KeyUtc, s_UtcOverride?.ToString("o", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Observer latitude in degrees, north-positive, or null when not overridden.</summary>
        public static double? LatitudeDeg
        {
            get => s_LatitudeDeg;
            set
            {
                s_LatitudeDeg = value;
                Store(KeyLatitude, value?.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Observer longitude in degrees, east-positive, or null when not overridden.</summary>
        public static double? LongitudeDeg
        {
            get => s_LongitudeDeg;
            set
            {
                s_LongitudeDeg = value;
                Store(KeyLongitude, value?.ToString("R", CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Sets a key. A null or empty value removes it. utc, lat and lon also set the typed properties
        /// and throw FormatException on values that do not parse.</summary>
        public static void Set(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Key must not be empty.", nameof(key));
            key = key.Trim();
            value = string.IsNullOrEmpty(value) ? null : value.Trim();

            if (string.Equals(key, KeyUtc, StringComparison.OrdinalIgnoreCase))
                UtcOverride = value == null ? (DateTime?)null : ParseUtc(value);
            else if (string.Equals(key, KeyLatitude, StringComparison.OrdinalIgnoreCase))
                LatitudeDeg = value == null ? (double?)null : ParseDouble(key, value);
            else if (string.Equals(key, KeyLongitude, StringComparison.OrdinalIgnoreCase))
                LongitudeDeg = value == null ? (double?)null : ParseDouble(key, value);
            else
                Store(key, value);
        }

        public static bool TryGet(string key, out string value)
        {
            if (key == null) { value = null; return false; }
            return s_Values.TryGetValue(key, out value);
        }

        public static string Get(string key, string fallback = null) => TryGet(key, out var v) ? v : fallback;

        /// <summary>Parses with the invariant culture; returns fallback when missing or unparseable.</summary>
        public static double GetDouble(string key, double fallback) =>
            TryGet(key, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : fallback;

        /// <summary>true/1/on/yes are true, false/0/off/no are false; anything else returns fallback.</summary>
        public static bool GetBool(string key, bool fallback = false)
        {
            if (!TryGet(key, out var v)) return fallback;
            switch (v.Trim().ToLowerInvariant())
            {
                case "true": case "1": case "on": case "yes": return true;
                case "false": case "0": case "off": case "no": return false;
                default: return fallback;
            }
        }

        /// <summary>Applies "a=1;b=two" (separators: semicolon, comma or whitespace). A bare key sets "true".</summary>
        public static void Apply(string keyValueList)
        {
            if (string.IsNullOrWhiteSpace(keyValueList)) return;
            foreach (var item in keyValueList.Split(new[] { ';', ',', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = item.IndexOf('=');
                if (eq < 0) Set(item, "true");
                else Set(item.Substring(0, eq), item.Substring(eq + 1));
            }
        }

        /// <summary>Removes every value. Raises Changed(key, null) for each key that was set.</summary>
        public static void Clear()
        {
            var keys = new List<string>(s_Values.Keys);
            s_Values.Clear();
            s_UtcOverride = null;
            s_LatitudeDeg = null;
            s_LongitudeDeg = null;
            foreach (var k in keys) Changed?.Invoke(k, null);
        }

        /// <summary>Stores a list for the next play session in this process (survives domain reload); null clears it.</summary>
        public static void SeedForNextPlay(string keyValueList) =>
            Environment.SetEnvironmentVariable(SeedEnvironmentVariable, string.IsNullOrWhiteSpace(keyValueList) ? null : keyValueList);

        // Statics are wiped here at the start of every play session (also with domain reload disabled), then
        // LANDFALL_DEBUG is applied: harnesses call SeedForNextPlay before entering play, or Apply after scene load.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetForPlay()
        {
            Changed = null;
            s_Values.Clear();
            s_UtcOverride = null;
            s_LatitudeDeg = null;
            s_LongitudeDeg = null;
            Apply(Environment.GetEnvironmentVariable(SeedEnvironmentVariable));
        }

        static void Store(string key, string value)
        {
            if (value == null)
            {
                if (!s_Values.Remove(key)) return;
            }
            else
            {
                if (s_Values.TryGetValue(key, out var old) && old == value) return;
                s_Values[key] = value;
            }
            Changed?.Invoke(key, value);
        }

        static DateTime ToUtc(DateTime t) =>
            t.Kind == DateTimeKind.Utc ? t : t.Kind == DateTimeKind.Local ? t.ToUniversalTime() : DateTime.SpecifyKind(t, DateTimeKind.Utc);

        static DateTime ParseUtc(string value)
        {
            if (DateTime.TryParse(value, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t))
                return DateTime.SpecifyKind(t, DateTimeKind.Utc);
            throw new FormatException($"DebugHooks: '{KeyUtc}' value '{value}' is not a date/time.");
        }

        static double ParseDouble(string key, string value)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
            throw new FormatException($"DebugHooks: '{key}' value '{value}' is not a number.");
        }
    }
}
