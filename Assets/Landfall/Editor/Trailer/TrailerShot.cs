using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Landfall.Editor.Trailer
{
    /// <summary>One sequence written from a take: the player's head camera, a free camera, or the sextant's scope
    /// texture cropped to the frame. <see cref="From"/>/<see cref="To"/> select part of the take (seconds).</summary>
    public sealed class View
    {
        public enum Source { Head, Camera, Scope }

        public string Name, Summary;
        public Source Kind;
        public float From, To = -1f;
        /// <summary>Camera views: the camera's pose (BoatRoot space) and vertical field of view at a time; null uses the
        /// take's free camera.</summary>
        public Func<Take, float, (Vector3 position, Quaternion rotation, float fov)> Pose;
        /// <summary>Scope views: the part of the scope image shown, as a fraction of its width, and its centre height (uv).</summary>
        public float CropWidth = 1f, CropCentreY = 0.5f;

        public static View Head(string name, string summary) => new View { Name = name, Summary = summary, Kind = Source.Head };
        public static View Camera(string name, string summary) => new View { Name = name, Summary = summary, Kind = Source.Camera };
        public static View ScopeImage(string name, string summary) => new View { Name = name, Summary = summary, Kind = Source.Scope };
    }

    /// <summary>
    /// A take: the world it starts in (DebugHooks), how long it runs (handles included), what happens before recording
    /// (<see cref="Prepare"/>, one yield per frame) and what the head and hands do at each recorded frame
    /// (<see cref="Step"/>, t in seconds from the first recorded frame). Poses are BoatRoot space.
    /// </summary>
    public abstract class TrailerShot
    {
        public abstract string Name { get; }
        public abstract string Hooks { get; }
        public abstract float Seconds { get; }
        public virtual float Fov => 65f;
        public abstract IEnumerable<View> Views { get; }

        public virtual IEnumerator Prepare(Take k) { yield break; }
        public abstract void Step(Take k, float t);

        public int FrameCount => Mathf.RoundToInt(Seconds * Take.Fps);

        /// <summary>Common hooks: no gaze naming (camera moves must not pick stars by looking).</summary>
        protected const string Base = "point.gaze=off";

        // ---------------------------------------------------------------- shared moves

        /// <summary>The head standing at the table with a little sway; yaw/pitch/roll in degrees.</summary>
        protected static void Head(Take k, float t, Vector3 position, Vector3 yawPitchRoll, int seed = 1, float sway = 1f)
        {
            var d = Motion.Drift(seed, t);
            var r = Motion.Drift(seed + 17, t, 0.8f);
            k.HeadPosition = position + sway * new Vector3(0.004f * d.x, 0.003f * d.y, 0.004f * d.z);
            k.HeadRotation = Motion.Euler(yawPitchRoll + sway * new Vector3(0.35f * r.x, 0.25f * r.y, 0.3f * r.z));
        }

        /// <summary>A hand with a little tremor.</summary>
        protected static void Hand(SimHand h, float t, Vector3 position, Quaternion rotation, int seed, float tremor = 1f)
        {
            var d = Motion.Drift(seed, t, 1.3f);
            var r = Motion.Drift(seed + 5, t, 1.1f);
            h.Position = position + tremor * 0.0025f * d;
            h.Rotation = rotation * Quaternion.Euler(tremor * 0.5f * r);
        }

        protected internal static void Park(Take k, SimHand h)
        {
            h.Release();
            h.Position = h == k.Left ? Take.LeftParked : Take.RightParked;
            h.Rotation = Quaternion.Euler(60f, 0f, 0f);
        }
    }
}
