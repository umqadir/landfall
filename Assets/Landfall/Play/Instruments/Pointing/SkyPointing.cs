using System.Collections.Generic;
using System.Text.RegularExpressions;
using Landfall.Common;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace Landfall.Play
{
    /// <summary>
    /// Pointing and names. Aim either hand at a visible star or planet, or look steadily at one for
    /// <see cref="GazeDwellSeconds"/>, and it becomes <see cref="World.Highlight"/>; navigational stars and planets win
    /// over other stars in the pick cone. Whatever <see cref="World.Highlight"/> is, whoever set it (the globe too), gets
    /// one name label beside it at sky distance. A pointing hand also shows a hair-thin line toward its pick. Nothing is
    /// labelled otherwise. Installs <see cref="SkyGrab"/> beside it.
    /// <para>Debug key <c>point.at=&lt;star name&gt;</c>: the right hand aims at that navigational star (screenshots);
    /// <c>point.gaze=off</c>: the gaze names nothing (camera moves that should not pick by looking).</para>
    /// </summary>
    public sealed class SkyPointing : MonoBehaviour
    {
        public const string KeyPointAt = "point.at";
        public const string KeyGaze = "point.gaze";

        /// <summary>Pick cone half-angle for a hand's aim ray, degrees.</summary>
        public const float HandConeDeg = 3f;
        /// <summary>Pick cone half-angle for the gaze, degrees.</summary>
        public const float GazeConeDeg = 2.5f;
        /// <summary>A pick is kept until the ray leaves this multiple of its cone (no flicker between neighbours).</summary>
        public const float StickyFactor = 1.6f;
        /// <summary>A hand names nothing while its ray is lower than this (a resting hand does not pick the horizon), degrees.</summary>
        public const float MinHandAltitudeDeg = 4f;
        /// <summary>Seconds the gaze must rest on one target before it is named.</summary>
        public const float GazeDwellSeconds = 1f;

        const float LabelCapDeg = 0.48f;          // cap height of the name, degrees (about 12 Quest 3 pixels)
        const float LabelGapDeg = 0.85f;          // from the target to the start of its name
        const float LabelOpacity = 0.9f;
        const float FadeInSeconds = 0.25f, FadeOutSeconds = 0.45f;
        const float LineStart = 0.04f, LineLength = 3f;      // metres from the aim origin
        const float LineWidthNear = 0.0012f, LineWidthFar = 0.0003f;
        const float LineOpacity = 0.35f;
        static readonly Color LabelColor = new Color(0.86f, 0.89f, 0.94f);
        static readonly Color LineColor = new Color(0.82f, 0.87f, 0.95f);

        sealed class HandPick
        {
            public HandInput Hand;
            public SkyTarget Target, Shown;
            public float Since, Alpha;
            public LineRenderer Line;
        }

        InstrumentsRoot m_Root;
        SkyGrab m_Grab;
        readonly HandPick[] m_Hands = new HandPick[2];
        SkyTarget m_GazeCandidate, m_GazeTarget, m_Set;
        float m_GazeTime;
        TextMeshPro m_Label;
        SkyTarget m_LabelTarget;
        float m_LabelAlpha;
        string m_DebugName;
        SkyTarget m_DebugTarget;

        static readonly List<IXRInteractor> s_Interactors = new List<IXRInteractor>();

        /// <summary>The sky grab installed with this component.</summary>
        public SkyGrab Grab => m_Grab;

        /// <summary>What a hand is pointing at now (None when it points at nothing named).</summary>
        public SkyTarget HandTarget(HandSide side) => m_Hands[(int)side].Target;

        /// <summary>The target named by the gaze dwell, or None.</summary>
        public SkyTarget GazeTarget => m_GazeTarget;

        public static SkyPointing Install(InstrumentsRoot root)
        {
            var go = new GameObject("Sky Pointing");
            go.transform.SetParent(root.transform, false);
            var p = go.AddComponent<SkyPointing>();
            p.m_Root = root;
            foreach (var hand in new[] { root.Left, root.Right })
            {
                var line = SkyOverlay.CreateLine(go.transform, hand.Side + " pick line", 2);
                line.startWidth = LineWidthNear;
                line.endWidth = LineWidthFar;
                p.m_Hands[(int)hand.Side] = new HandPick { Hand = hand, Line = line };
                hand.BeforeRender += p.OnHandBeforeRender;
            }
            p.m_Label = KitText.CreateLabel(go.transform, "", Mathf.Tan(LabelCapDeg * Mathf.Deg2Rad), LabelColor,
                TextAlignmentOptions.Left, "Sky name");
            p.m_Label.rectTransform.pivot = new Vector2(0f, 0.5f);
            p.m_Label.characterSpacing = 4f;
            p.m_Label.enabled = false;
            p.m_Grab = go.AddComponent<SkyGrab>();
            p.m_Grab.Init(root, p);
            return p;
        }

        void OnDestroy()
        {
            foreach (var h in m_Hands)
                if (h != null && h.Hand != null) h.Hand.BeforeRender -= OnHandBeforeRender;
        }

        // ------------------------------------------------------------------ aim and pick

        /// <summary>The hand's aim ray, or with <c>point.at</c> set, the right hand aiming at that star.</summary>
        internal Ray Aim(HandInput hand)
        {
            var ray = hand.AimRay;
            if (hand.Side != HandSide.Right) return ray;
            string name = DebugHooks.Get(KeyPointAt);
            if (string.IsNullOrEmpty(name)) return ray;
            if (name != m_DebugName)
            {
                m_DebugName = name;
                m_DebugTarget = FindNavStar(name);
                if (m_DebugTarget.Kind == SkyTargetKind.None) Debug.LogWarning($"SkyPointing: {KeyPointAt}='{name}' is not a navigational star.");
            }
            var world = World.Instance;
            return m_DebugTarget.Kind == SkyTargetKind.None || world == null ? ray : new Ray(hand.Anchor.position, world.Direction(m_DebugTarget));
        }

        /// <summary>True while the hand holds or hovers an interactable (an instrument, a desk object).</summary>
        internal static bool IsBusy(HandInput hand)
        {
            // The globe and the plotting sheet take the raw grip rather than an XRI selection.
            var play = hand.GetComponentInParent<PlayRoot>();
            var desk = play != null ? play.Desk : null;
            if (desk != null && (desk.Globe.InReach(hand.Pose.position) || desk.Sheet.InReach(hand.Pose.position))) return true;
            var manager = hand.Rig != null ? hand.Rig.InteractionManager : null;
            if (manager == null) return false;
            manager.GetRegisteredInteractors(s_Interactors);
            foreach (var i in s_Interactors)
            {
                if (!hand.Owns(i)) continue;
                if (i is IXRSelectInteractor s && s.hasSelection) return true;
                if (i is IXRHoverInteractor h && h.hasHover) return true;
            }
            return false;
        }

        static SkyTarget FindNavStar(string name)
        {
            var world = World.Instance;
            if (world == null) return SkyTarget.None;
            for (int k = 0; k < 64; k++)
            {
                var t = SkyTarget.NavStar(k);
                if (t.Kind != SkyTargetKind.None && string.Equals(world.Name(t), name, System.StringComparison.OrdinalIgnoreCase)) return t;
            }
            return SkyTarget.None;
        }

        /// <summary>The navigational target nearest the direction within the cone, else the nearest named star.</summary>
        static SkyTarget PickNamed(World world, Vector3 direction, float coneDeg)
        {
            if (world.Pick(direction, coneDeg, true, out var t)) return t;
            if (world.Pick(direction, coneDeg, false, out t) && LabelText(world, t).Length > 0) return t;
            return SkyTarget.None;
        }

        static bool Keeps(World world, Vector3 direction, SkyTarget t, float coneDeg) =>
            t.Kind != SkyTargetKind.None && world.IsVisible(t) && Vector3.Angle(direction, world.Direction(t)) <= coneDeg;

        void Update()
        {
            var world = World.Instance;
            if (world == null) return;

            HandPick latest = null;
            foreach (var p in m_Hands)
            {
                UpdateHand(world, p);
                if (p.Target.Kind != SkyTargetKind.None && (latest == null || p.Since > latest.Since)) latest = p;
            }
            UpdateGaze(world, latest == null && m_Grab.DraggingHand == null);

            var want = latest != null ? latest.Target : m_GazeTarget;
            if (want != m_Set)
            {
                if (want.Kind != SkyTargetKind.None) world.Highlight = want;
                else if (world.Highlight == m_Set) world.Highlight = SkyTarget.None;
                m_Set = want;
            }
        }

        void UpdateHand(World world, HandPick p)
        {
            var hand = p.Hand;
            if (!hand.IsTracked || IsBusy(hand))
            {
                p.Target = SkyTarget.None;
                return;
            }
            var dir = Aim(hand).direction;
            if (dir.y < Mathf.Sin(MinHandAltitudeDeg * Mathf.Deg2Rad))
            {
                p.Target = SkyTarget.None;
                return;
            }
            if (Keeps(world, dir, p.Target, HandConeDeg * StickyFactor)) return;
            var t = PickNamed(world, dir, HandConeDeg);
            if (t == p.Target) return;
            p.Target = t;
            p.Since = Time.time;
        }

        void UpdateGaze(World world, bool allowed)
        {
            var head = m_Root.Rig != null ? m_Root.Rig.Head : null;
            if (!allowed || head == null || !DebugHooks.GetBool(KeyGaze, true))
            {
                m_GazeTarget = m_GazeCandidate = SkyTarget.None;
                m_GazeTime = 0f;
                return;
            }
            var dir = head.forward;
            if (Keeps(world, dir, m_GazeTarget, GazeConeDeg * StickyFactor)) return;
            m_GazeTarget = SkyTarget.None;
            var c = PickNamed(world, dir, GazeConeDeg);
            if (c != m_GazeCandidate)
            {
                m_GazeCandidate = c;
                m_GazeTime = 0f;
            }
            else if (c.Kind != SkyTargetKind.None && (m_GazeTime += Time.deltaTime) >= GazeDwellSeconds)
                m_GazeTarget = c;
        }

        // ------------------------------------------------------------------ drawing

        void LateUpdate()
        {
            var world = World.Instance;
            var head = m_Root.Rig != null ? m_Root.Rig.Head : null;
            if (world == null || head == null) return;
            float dt = Time.deltaTime;
            UpdateLabel(world, head, dt);
            foreach (var p in m_Hands)
            {
                bool on = p.Target.Kind != SkyTargetKind.None;
                if (on && p.Target != p.Shown)
                {
                    p.Shown = p.Target;
                    p.Alpha = 0f;
                }
                p.Alpha = Mathf.MoveTowards(p.Alpha, on ? 1f : 0f, dt / (on ? FadeInSeconds : FadeOutSeconds));
                p.Line.enabled = p.Alpha > 0f && p.Shown.Kind != SkyTargetKind.None;
                if (!p.Line.enabled) continue;
                SkyOverlay.SetFade(p.Line, LineColor, LineOpacity * KitInteraction.Ease(p.Alpha), 0f);
                PlaceLine(world, p);
            }
        }

        void OnHandBeforeRender(HandInput hand)
        {
            var world = World.Instance;
            var p = m_Hands[(int)hand.Side];
            if (world != null && p.Line.enabled) PlaceLine(world, p);
        }

        void PlaceLine(World world, HandPick p)
        {
            var origin = Aim(p.Hand).origin;
            var dir = world.Direction(p.Shown);
            p.Line.SetPosition(0, origin + dir * LineStart);
            p.Line.SetPosition(1, origin + dir * LineLength);
        }

        void UpdateLabel(World world, Transform head, float dt)
        {
            var h = world.Highlight;
            bool show = h.Kind != SkyTargetKind.None && world.Direction(h).y > -0.01f;
            if (show && h != m_LabelTarget)
            {
                m_LabelTarget = h;
                m_Label.text = LabelText(world, h);
                m_LabelAlpha = 0f;
            }
            m_LabelAlpha = Mathf.MoveTowards(m_LabelAlpha, show ? 1f : 0f, dt / (show ? FadeInSeconds : FadeOutSeconds));
            m_Label.enabled = m_LabelAlpha > 0f && m_LabelTarget.Kind != SkyTargetKind.None;
            if (!m_Label.enabled)
            {
                if (!show) m_LabelTarget = SkyTarget.None;
                return;
            }
            m_Label.alpha = LabelOpacity * KitInteraction.Ease(m_LabelAlpha);

            // Horizontal text beside the target, to its right as seen from the head; near the zenith, the head's up.
            var dir = world.Direction(m_LabelTarget);
            var up = Mathf.Abs(dir.y) > 0.97f ? head.up : Vector3.up;
            var frame = Quaternion.LookRotation(dir, up);
            var at = (frame * new Vector3(Mathf.Tan(LabelGapDeg * Mathf.Deg2Rad), 0f, 1f)).normalized;
            var t = m_Label.transform;
            t.SetPositionAndRotation(SkyOverlay.At(head.position, at), Quaternion.LookRotation(at, up));
            t.localScale = Vector3.one * SkyOverlay.Distance;
        }

        // ------------------------------------------------------------------ names

        static readonly Regex s_Designation = new Regex(@"^(\d*)([A-Z][a-z]{1,2})?(\d?)\s*([A-Z][A-Za-z]{2})$");

        static readonly Dictionary<string, string> s_Greek = new Dictionary<string, string>
        {
            { "Alp", "α" }, { "Bet", "β" }, { "Gam", "γ" }, { "Del", "δ" }, { "Eps", "ε" }, { "Zet", "ζ" },
            { "Eta", "η" }, { "The", "θ" }, { "Iot", "ι" }, { "Kap", "κ" }, { "Lam", "λ" }, { "Mu", "μ" },
            { "Nu", "ν" }, { "Xi", "ξ" }, { "Omi", "ο" }, { "Pi", "π" }, { "Rho", "ρ" }, { "Sig", "σ" },
            { "Tau", "τ" }, { "Ups", "υ" }, { "Phi", "φ" }, { "Chi", "χ" }, { "Psi", "ψ" }, { "Ome", "ω" },
        };

        /// <summary>The label for a target: World.Name for bodies and navigational stars; for other stars the BSC5
        /// designation written as a sky atlas does ("21Alp And" as "α And", "61 Cyg" as "61 Cyg"); empty when it has none.</summary>
        public static string LabelText(World world, SkyTarget t)
        {
            string name = world.Name(t) ?? "";
            if (t.IsNavigational || name.Length == 0) return name;
            var m = s_Designation.Match(name.Trim());
            if (!m.Success) return name.Trim();
            string constellation = m.Groups[4].Value;
            if (m.Groups[2].Success && s_Greek.TryGetValue(m.Groups[2].Value, out var greek))
                return greek + m.Groups[3].Value + " " + constellation;
            return m.Groups[1].Value.Length > 0 ? m.Groups[1].Value + " " + constellation : name.Trim();
        }
    }
}
