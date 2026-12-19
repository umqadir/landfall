using System;
using Landfall.Core;
using UnityEngine;

namespace Landfall.Common
{
    public enum SkyTargetKind : byte { None, Star, Body }

    /// <summary>A thing in the sky. Star: Id = index into World.Stars (Core StarField order). Body: Id = (int)NavBody.</summary>
    public readonly struct SkyTarget : IEquatable<SkyTarget>
    {
        public readonly SkyTargetKind Kind;
        public readonly int Id;
        public static readonly SkyTarget None = default;

        SkyTarget(SkyTargetKind kind, int id) { Kind = kind; Id = id; }

        public static SkyTarget Star(int fieldIndex) => new SkyTarget(SkyTargetKind.Star, fieldIndex);
        public static SkyTarget Body(NavBody body) => new SkyTarget(SkyTargetKind.Body, (int)body);

        /// <summary>The star with Core navigational index 0..57 (0 = Polaris), or None when the field lacks it.</summary>
        public static SkyTarget NavStar(int navStarIndex)
        {
            int i = World.FieldIndexOfNavStar(navStarIndex);
            return i < 0 ? None : Star(i);
        }

        /// <summary>A body, Polaris, or one of the 57 Almanac stars.</summary>
        public bool IsNavigational => Kind == SkyTargetKind.Body || NavStarIndex >= 0;

        /// <summary>Core navigational star index 0..57, or -1.</summary>
        public int NavStarIndex => Kind == SkyTargetKind.Star ? World.NavIndexOfFieldStar(Id) : -1;

        public NavBody AsBody => (NavBody)Id;

        public bool Equals(SkyTarget other) => Kind == other.Kind && Id == other.Id;
        public override bool Equals(object obj) => obj is SkyTarget t && Equals(t);
        public override int GetHashCode() => ((int)Kind << 24) ^ Id;
        public static bool operator ==(SkyTarget a, SkyTarget b) => a.Equals(b);
        public static bool operator !=(SkyTarget a, SkyTarget b) => !a.Equals(b);
        public override string ToString() => Kind == SkyTargetKind.None ? "None" : Kind == SkyTargetKind.Body ? AsBody.ToString() : "Star " + Id;
    }

    /// <summary>One immutable frame of sky for the true position, time and height of eye (see World.Frame).</summary>
    public sealed class SkyFrame
    {
        public double UtDays, GhaAriesDeg, DipArcmin, HeightOfEyeM;
        public Mat3d EquatorToHorizon;
        public Matrix4x4 EquatorToWorld;
        public BodyState[] Bodies;                    // indexed by (int)NavBody
        public double SunAltTrueDeg;
        public TwilightPhase Twilight;
        public double LimitingMagnitude, HorizonContrast;
    }

    public struct BodyState
    {
        public double GhaDeg, DecDeg, SdArcmin, HpArcmin, Magnitude;       // geocentric, as the Almanac tabulates
        public double AltTrueDeg, AltApparentDeg, AzimuthDeg;             // topocentric centre
        public double SdTopocentricArcmin;                                 // as seen from here (augmented for the Moon)
        public Vector3 Direction;                                          // apparent, world
        /// <summary>Illuminated fraction 0..1 (Sun 1). Bright-limb angle: position angle of the midpoint of the bright
        /// limb from the north point of the disc through east, degrees [0, 360) (NaN for the Sun).</summary>
        public double IlluminatedFraction, BrightLimbAngleDeg;             // Moon and planets
    }

    /// <summary>Sextant scope image. Implemented by sky, driven by instruments.</summary>
    public interface IScopeOptics
    {
        void SetActive(bool on);
        /// <summary>telescope +Z = line of sight, +Y = frame up.</summary>
        void SetPose(Vector3 eyePosition, Quaternion telescope);
        /// <summary>True angle between the two lines of sight (reading − index error), degrees.</summary>
        void SetAngle(double opticalAngleDeg);
        /// <summary>0 = none.</summary>
        void SetShades(int indexShade, int horizonShade);
        /// <summary>Eyepiece image, square.</summary>
        Texture Texture { get; }
        /// <summary>About 7.</summary>
        float TrueFieldDeg { get; }
    }

    /// <summary>Implemented by instruments, read by desk and voyage.</summary>
    public interface ISextant
    {
        bool Held { get; }
        bool AtEye { get; }
        /// <summary>What the arc and drum show.</summary>
        double ReadingDeg { get; }
        /// <summary>Body nearest the index-mirror line of sight, or None.</summary>
        SkyTarget Target { get; }
        event Action ReadingChanged;
        event Action<SightMark> SightMarked;
    }

    public readonly struct SightMark
    {
        public readonly SkyTarget Target;             // inferred; the player may correct it on the slip
        public readonly double HsDeg;                 // exactly as set
        public readonly DateTime ChronometerTime;     // what the chronometer showed
        public readonly double HeightOfEyeM;
        public readonly Limb Limb;                    // inferred (InferLimb) for Sun and Moon; the player may flip it on the slip

        public SightMark(SkyTarget target, double hsDeg, DateTime chronometerTime, double heightOfEyeM, Limb limb)
        {
            Target = target; HsDeg = hsDeg; ChronometerTime = chronometerTime; HeightOfEyeM = heightOfEyeM; Limb = limb;
        }

        /// <summary>
        /// Which limb of the Sun or Moon a reading put on the horizon: the one whose predicted reading is nearer (Core's
        /// topocentric altitude of the centre ± the semi-diameter, refracted, plus dip and index error, from the current
        /// frame). When the two are about equally near (the reading within a quarter semi-diameter of the centre's), the
        /// Moon's lit limb, else the lower. Center for stars and planets. Only labels the sight; the reading is untouched.
        /// </summary>
        public static Limb InferLimb(SkyTarget target, double hsDeg)
        {
            if (target.Kind != SkyTargetKind.Body || (target.AsBody != NavBody.Sun && target.AsBody != NavBody.Moon)) return Limb.Center;
            var w = World.Instance;
            if (w == null) return Limb.Lower;
            SkyFrame f = w.Frame;
            BodyState b = f.Bodies[target.Id];
            double sd = b.SdTopocentricArcmin / 60.0, offset = (f.DipArcmin + w.SextantIndexErrorArcmin) / 60.0;
            double toLower = Math.Abs(hsDeg - Corrections.ApparentFromTrueAltitude(b.AltTrueDeg - sd, w.TemperatureC, w.PressureHpa) - offset);
            double toUpper = Math.Abs(hsDeg - Corrections.ApparentFromTrueAltitude(b.AltTrueDeg + sd, w.TemperatureC, w.PressureHpa) - offset);
            if (Math.Abs(toLower - toUpper) >= 0.5 * sd) return toUpper < toLower ? Limb.Upper : Limb.Lower;
            if (target.AsBody != NavBody.Moon) return Limb.Lower;
            // The lit limb faces the Sun along the great circle: upper when that way leads up the Moon's vertical.
            Vector3 moon = b.Direction, sun = f.Bodies[(int)NavBody.Sun].Direction;
            return Vector3.Dot(sun - moon * Vector3.Dot(sun, moon), Vector3.up - moon * moon.y) > 0f ? Limb.Upper : Limb.Lower;
        }
    }
}
