using System;
using System.Collections.Generic;
using System.Globalization;
using Landfall.Common;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The sight slips: one printed paper form per sight, lying along the front edge of the chart table, pencilled in
    /// as the working becomes known. Up to three lie side by side; older ones tuck under the left-hand slip with only
    /// their coloured edge showing. Each line is a touch target for a fingertip or controller tip (hover shade first,
    /// then contact within a few millimetres); the slip only reports touches, the owner shows the cause.
    /// <para>Debug keys (read at Create and on DebugHooks.Changed): slips.demo=N (1..5 sights worked by Core for the
    /// lat/lon hooks, default 40 N 40 W, at the utc hook, default 2026-11-23T21:30:00Z), slips.partial=k (only the
    /// first k lines of the last slip filled), slips.active=&lt;slip&gt;/&lt;SlipRowKind&gt;, slips.hover=&lt;slip&gt;/&lt;SlipRowKind, Body or Limb&gt;.</para>
    /// </summary>
    public sealed class SightSlips : MonoBehaviour
    {
        public const string KeyDemo = "slips.demo", KeyPartial = "slips.partial", KeyActive = "slips.active", KeyHover = "slips.hover";

        /// <summary>Most slips kept on the table: three in full and four tucked under.</summary>
        public const int MaxVisible = 3, MaxTucked = 4;

        /// <summary>Contact: tip within this height of the paper (m). Release above <see cref="ReleaseHeight"/>.</summary>
        public const float ContactHeight = 0.006f, ReleaseHeight = 0.011f;
        /// <summary>Hover shade starts this high above the paper (m).</summary>
        public const float HoverHeight = 0.045f;
        /// <summary>How far outside a line's cell a tip still counts as on it (m); the nearest line wins.</summary>
        public const float TargetSlack = 0.006f;

        const float SlipW = SlipForm.Width * 0.001f, SlipD = SlipForm.Depth * 0.001f;
        const float FrontZ = DeskLayout.SlipMinZ; // front edge 9 mm behind the front fiddle, clear of it from the standing eye
        const float LayerBase = 0.0004f, LayerStep = 0.00035f;
        const float TuckStep = 0.0026f;
        const float MaxGap = 0.0045f;
        const float LayoutRate = 12f;
        const int BodyTarget = SlipForm.RowKindCount, LimbTarget = BodyTarget + 1, NoTarget = -1;

        /// <summary>A line of a slip was touched (contact began).</summary>
        public event Action<int, SlipRowKind> RowTouched;
        /// <summary>A line is held (true on contact) and let go (false). "No air" is shown while held.</summary>
        public event Action<int, SlipRowKind, bool> RowHeld;
        /// <summary>The body name in a slip's header was touched (the owner cycles the inferred body).</summary>
        public event Action<int> BodyTouched;
        /// <summary>The limb mark beside a slip's body name was touched (the owner flips the limb and works it again).</summary>
        public event Action<int> LimbTouched;

        /// <summary>Touch point in hand space: the controller tip ahead of the grip pose (m). Set for tracked hands.</summary>
        public Vector3 TipOffset { get; set; } = new Vector3(0f, -0.005f, 0.055f);

        public int Count => m_Views.Count;

        Rig m_Rig;
        SlipKit m_Kit;
        readonly List<SlipView> m_Views = new List<SlipView>();
        readonly List<Pose> m_Targets = new List<Pose>();
        readonly List<bool> m_Shown = new List<bool>();
        int[] m_ActiveRow = new int[0];
        bool m_SnapLayout = true;

        struct HandTouch { public int Slip, Target; public bool Contact; public float Height; }
        readonly HandTouch[] m_Hands = { new HandTouch { Slip = -1, Target = NoTarget }, new HandTouch { Slip = -1, Target = NoTarget } };
        int m_DebugHoverSlip = -1, m_DebugHoverTarget = NoTarget;

        /// <summary>Builds the (empty) slip row under <paramref name="parent"/> (BoatRoot space) and applies the debug keys.</summary>
        public static SightSlips Create(Transform parent, Rig rig)
        {
            var go = new GameObject("SightSlips");
            go.transform.SetParent(parent, false);
            var slips = go.AddComponent<SightSlips>();
            slips.m_Rig = rig;
            slips.m_Kit = new SlipKit();
            slips.ApplyDebugKeys();
            DebugHooks.Changed += slips.OnHookChanged;
            return slips;
        }

        void OnDestroy()
        {
            DebugHooks.Changed -= OnHookChanged;
            foreach (var v in m_Views) v.Destroy();
            m_Views.Clear();
        }

        /// <summary>Sets the number of slips. New slips are blank forms; removed slips go from the end.</summary>
        public void SetCount(int n)
        {
            n = Mathf.Max(0, n);
            while (m_Views.Count > n)
            {
                int i = m_Views.Count - 1;
                ReleaseTouchesOn(i);
                m_Views[i].Destroy();
                m_Views.RemoveAt(i);
            }
            while (m_Views.Count < n)
            {
                var view = new SlipView(transform, m_Kit, m_Views.Count);
                m_Views.Add(view);
            }
            if (m_ActiveRow.Length != n)
            {
                var a = new int[n];
                for (int i = 0; i < n; i++) a[i] = i < m_ActiveRow.Length ? m_ActiveRow[i] : NoTarget;
                m_ActiveRow = a;
            }
            Layout();
        }

        /// <summary>Shows a slip's content. Values that arrive write in briefly; values that change update in place.
        /// Cheap when only values change: nothing is rebuilt and only the changed lines' text is set.</summary>
        public void SetContent(int index, in SlipContent content) => SetContent(index, content, true);

        /// <summary>Marks one line of a slip as active (highlighted while its demonstration runs), or none.</summary>
        public void SetActiveRow(int index, SlipRowKind? kind)
        {
            if ((uint)index >= (uint)m_Views.Count) return;
            m_ActiveRow[index] = kind.HasValue ? (int)kind.Value : NoTarget;
            m_Views[index].SetActive(kind.HasValue ? SlipForm.Cells[(int)kind.Value].Rect : (Vector4?)null);
        }

        /// <summary>The current content of a slip.</summary>
        public SlipContent GetContent(int index) => m_Views[index].Content;

        /// <summary>World position of the middle of a line's cell on the paper (to draw from it, or to touch it).</summary>
        public Vector3 RowCentre(int index, SlipRowKind kind)
        {
            var r = SlipForm.Cells[(int)kind].Rect;
            return m_Views[index].PaperPoint(0.5f * (r.x + r.z), 0.5f * (r.y + r.w));
        }

        /// <summary>World position of a slip's body name.</summary>
        public Vector3 BodyCentre(int index) => m_Views[index].PaperPoint(SlipForm.BodyX + 16f, SlipForm.HeaderBaseline + 3.5f);

        /// <summary>Whether a slip lies in full view (false while it is tucked under a newer one).</summary>
        public bool IsInView(int index) => (uint)index < (uint)m_Views.Count && index >= m_Views.Count - MaxVisible;

        void SetContent(int index, in SlipContent content, bool animate)
        {
            if ((uint)index >= (uint)m_Views.Count) throw new ArgumentOutOfRangeException(nameof(index));
            m_Views[index].Apply(content, animate);
        }

        // ---------------------------------------------------------------- layout

        void Layout()
        {
            int n = m_Views.Count;
            int visible = Mathf.Min(n, MaxVisible);
            int tucked = Mathf.Min(n - visible, MaxTucked);
            float left = DeskLayout.SlipMinX + tucked * TuckStep;
            float gap = visible > 1 ? Mathf.Min(MaxGap, (DeskLayout.SlipMaxX - left - visible * SlipW) / (visible - 1)) : 0f;

            m_Targets.Clear();
            m_Shown.Clear();
            for (int i = 0; i < n; i++) { m_Targets.Add(default); m_Shown.Add(false); }

            int rank = 0;
            for (int j = tucked; j >= 1; j--)
            {
                int i = n - visible - j;
                m_Targets[i] = SlipPose(left - j * TuckStep, rank++, (j % 2 == 0 ? 0.5f : -0.6f));
                m_Shown[i] = true;
            }
            for (int k = 0; k < visible; k++)
            {
                int i = n - visible + k;
                m_Targets[i] = SlipPose(left + k * (SlipW + gap), rank++, Wobble(i));
                m_Shown[i] = true;
            }
            for (int i = 0; i < n; i++)
                if (m_Views[i].Root.gameObject.activeSelf != m_Shown[i]) m_Views[i].Root.gameObject.SetActive(m_Shown[i]);
        }

        // A slip's pose from its left edge, stacking rank and a small yaw (degrees) about its centre.
        static Pose SlipPose(float leftX, int rank, float yawDeg)
        {
            var rot = Quaternion.Euler(0f, yawDeg, 0f);
            var centre = new Vector3(leftX + 0.5f * SlipW, DeskLayout.TableTopY + LayerBase + rank * LayerStep, FrontZ + 0.5f * SlipD);
            return new Pose(centre - rot * new Vector3(0.5f * SlipW, 0f, 0.5f * SlipD), rot);
        }

        // Each slip lies a fraction of a degree off square, as paper put down by hand does.
        static float Wobble(int index)
        {
            float h = Mathf.Repeat(Mathf.Sin(index * 12.9898f + 4.1414f) * 43758.547f, 1f);
            return (h - 0.5f) * 0.9f;
        }

        // ---------------------------------------------------------------- per frame

        void Update()
        {
            float dt = Time.deltaTime;
            float k = m_SnapLayout ? 1f : 1f - Mathf.Exp(-LayoutRate * dt);
            for (int i = 0; i < m_Views.Count; i++)
            {
                var view = m_Views[i];
                var t = view.Root;
                var target = m_Targets[i];
                float ki = view.Placed ? k : 1f;
                view.Placed = true;
                t.localPosition = Vector3.Lerp(t.localPosition, target.position, ki);
                t.localRotation = Quaternion.Slerp(t.localRotation, target.rotation, ki);
            }

            UpdateTouch();

            float now = Time.time;
            for (int i = 0; i < m_Views.Count; i++)
            {
                int target = NoTarget;
                float amount = 0f;
                for (int h = 0; h < 2; h++)
                {
                    var ht = m_Hands[h];
                    if (ht.Slip != i || ht.Target == NoTarget) continue;
                    float a = ht.Contact ? 1f : Mathf.Lerp(0.85f, 0.35f, Mathf.InverseLerp(ContactHeight, HoverHeight, ht.Height));
                    if (a > amount) { amount = a; target = ht.Target; }
                }
                if (i == m_DebugHoverSlip && m_DebugHoverTarget != NoTarget) { target = m_DebugHoverTarget; amount = 0.8f; }
                m_Views[i].SetHover(target == NoTarget ? Vector4.zero : TargetRect(i, target), amount);
                m_Views[i].Tick(now, dt, m_SnapLayout);
            }
            m_SnapLayout = false;
        }

        Vector4 TargetRect(int slip, int target) =>
            target == BodyTarget ? m_Views[slip].BodyRect : target == LimbTarget ? m_Views[slip].LimbRect : SlipForm.Cells[target].Rect;

        static bool IsRow(int target) => target >= 0 && target < BodyTarget;

        void UpdateTouch()
        {
            if (m_Rig == null) return;
            UpdateHand(0, m_Rig.LeftHand);
            UpdateHand(1, m_Rig.RightHand);
        }

        void UpdateHand(int h, Transform hand)
        {
            int slip = -1, target = NoTarget;
            float height = float.MaxValue;
            if (hand != null && hand.gameObject.activeInHierarchy)
                FindTarget(hand.TransformPoint(TipOffset), out slip, out target, out height);

            ref var s = ref m_Hands[h];
            bool sameTarget = slip == s.Slip && target == s.Target;
            if (s.Contact && (!sameTarget || height > ReleaseHeight))
            {
                s.Contact = false;
                if (IsRow(s.Target) && s.Slip >= 0 && s.Slip < m_Views.Count)
                    RowHeld?.Invoke(s.Slip, (SlipRowKind)s.Target, false);
            }
            s.Slip = slip;
            s.Target = target;
            s.Height = height;
            if (!s.Contact && target != NoTarget && height <= ContactHeight)
            {
                s.Contact = true;
                if (target == BodyTarget) BodyTouched?.Invoke(slip);
                else if (target == LimbTarget) LimbTouched?.Invoke(slip);
                else
                {
                    RowTouched?.Invoke(slip, (SlipRowKind)target);
                    RowHeld?.Invoke(slip, (SlipRowKind)target, true);
                }
            }
        }

        // Nearest line (or body name) of the topmost slip under the tip, with the tip's height above the paper.
        void FindTarget(Vector3 tipWorld, out int slip, out int target, out float height)
        {
            slip = -1; target = NoTarget; height = float.MaxValue;
            float best = float.MaxValue;
            float bestLayer = float.MinValue;
            for (int i = 0; i < m_Views.Count; i++)
            {
                if (!m_Shown[i] || !IsInView(i)) continue;
                var root = m_Views[i].Root;
                var local = root.InverseTransformPoint(tipWorld) * 1000f; // mm: x right, y up, z away
                float x = local.x, y = local.z;
                float slack = TargetSlack * 1000f;
                if (x < -slack || x > SlipForm.Width + slack || y < -slack || y > SlipForm.Depth + slack) continue;
                float h = (local.y - SlipForm.Lift(Mathf.Clamp(x, 0f, SlipForm.Width), Mathf.Clamp(y, 0f, SlipForm.Depth))) * 0.001f;
                if (h > HoverHeight || h < -0.02f) continue;

                var c = m_Views[i].Content;
                for (int t = 0; t <= LimbTarget; t++)
                {
                    if (IsRow(t) && !c.Shows((SlipRowKind)t)) continue;
                    if (t == LimbTarget && !m_Views[i].ShowsLimb) continue;
                    float d = RectDistance(TargetRect(i, t), x, y);
                    if (d > slack) continue;
                    float layer = root.localPosition.y;
                    // The topmost slip wins where slips overlap; on one slip the nearest line wins.
                    if (layer > bestLayer + 1e-5f || (Mathf.Abs(layer - bestLayer) <= 1e-5f && d < best))
                    {
                        best = d; bestLayer = layer; slip = i; target = t; height = h;
                    }
                }
            }
        }

        static float RectDistance(Vector4 r, float x, float y)
        {
            float dx = Mathf.Max(Mathf.Max(r.x - x, 0f), x - r.z);
            float dy = Mathf.Max(Mathf.Max(r.y - y, 0f), y - r.w);
            return Mathf.Sqrt(dx * dx + dy * dy);
        }

        void ReleaseTouchesOn(int index)
        {
            for (int h = 0; h < 2; h++)
            {
                ref var s = ref m_Hands[h];
                if (s.Slip != index) continue;
                if (s.Contact && IsRow(s.Target))
                    RowHeld?.Invoke(index, (SlipRowKind)s.Target, false);
                s = new HandTouch { Slip = -1, Target = NoTarget };
            }
        }

        // ---------------------------------------------------------------- debug keys

        void OnHookChanged(string key, string value)
        {
            if (key == null) return;
            if (key.StartsWith("slips.", StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, DebugHooks.KeyUtc, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, DebugHooks.KeyLatitude, StringComparison.OrdinalIgnoreCase)
                || string.Equals(key, DebugHooks.KeyLongitude, StringComparison.OrdinalIgnoreCase))
                ApplyDebugKeys();
        }

        void ApplyDebugKeys()
        {
            int demo = (int)DebugHooks.GetDouble(KeyDemo, 0);
            if (demo > 0)
            {
                var utc = DebugHooks.UtcOverride ?? SlipDemo.DefaultUtc;
                double lat = DebugHooks.LatitudeDeg ?? SlipDemo.DefaultLatDeg;
                double lon = DebugHooks.LongitudeDeg ?? SlipDemo.DefaultLonDeg;
                var sights = SlipDemo.Compute(demo, utc, lat, lon);
                SetCount(sights.Length);
                for (int i = 0; i < sights.Length; i++)
                {
                    var c = SlipDemo.ToContent(sights[i], SlipDemo.Colours[i % SlipDemo.Colours.Length]);
                    if (i == sights.Length - 1 && DebugHooks.TryGet(KeyPartial, out _))
                        KeepFirstLines(ref c, (int)DebugHooks.GetDouble(KeyPartial, 0));
                    SetContent(i, c, false);
                }
            }

            for (int i = 0; i < m_Views.Count; i++) SetActiveRow(i, null);
            if (ParseSlipRow(DebugHooks.Get(KeyActive), out int slip, out int row) && IsRow(row) && slip < m_Views.Count)
                SetActiveRow(slip, (SlipRowKind)row);
            m_DebugHoverSlip = -1;
            m_DebugHoverTarget = NoTarget;
            if (ParseSlipRow(DebugHooks.Get(KeyHover), out slip, out row))
            {
                m_DebugHoverSlip = slip;
                m_DebugHoverTarget = row;
            }
        }

        /// <summary>Clears every line after the first <paramref name="k"/> printed lines, in working order.</summary>
        static void KeepFirstLines(ref SlipContent c, int k)
        {
            int kept = 0;
            for (int r = 0; r < SlipForm.RowKindCount; r++)
            {
                var kind = (SlipRowKind)r;
                if (!c.Shows(kind)) continue;
                if (kept++ >= k) c.Set(kind, null);
            }
        }

        static bool ParseSlipRow(string value, out int slip, out int target)
        {
            slip = -1; target = NoTarget;
            if (string.IsNullOrEmpty(value)) return false;
            int slash = value.IndexOf('/');
            if (slash <= 0) return false;
            if (!int.TryParse(value.Substring(0, slash), NumberStyles.Integer, CultureInfo.InvariantCulture, out slip)) return false;
            string name = value.Substring(slash + 1);
            if (string.Equals(name, "Body", StringComparison.OrdinalIgnoreCase)) { target = BodyTarget; return slip >= 0; }
            if (string.Equals(name, "Limb", StringComparison.OrdinalIgnoreCase)) { target = LimbTarget; return slip >= 0; }
            if (!Enum.TryParse(name, true, out SlipRowKind kind)) return false;
            target = (int)kind;
            return slip >= 0;
        }
    }
}
