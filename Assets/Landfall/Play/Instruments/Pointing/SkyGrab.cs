using Landfall.Common;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Sky grab. Squeeze the grip while a hand points above the horizon and drag: the grabbed sky point
    /// stays under the hand. Only the hand ray's motion about the celestial pole counts; that angle becomes time through
    /// <see cref="World.ScrubTime"/> at the sidereal rate. A release with motion coasts with <see cref="Inertia1D"/> and
    /// settles. While dragging or coasting a faint ring marks the pole and a thin arc shows the grabbed point's daily
    /// circle. A hand that holds or hovers an instrument does not start a grab. Installed by <see cref="SkyPointing"/>.
    /// <para>Debug key <c>skygrab.demo=on</c>: the right hand drags as if its grip were held (screenshots; with
    /// <c>point.at</c> the grab holds that star still).</para>
    /// </summary>
    public sealed class SkyGrab : MonoBehaviour
    {
        public const string KeyDemo = "skygrab.demo";

        /// <summary>Rotation of the sky about the pole per second of UT: 360.98564736629 degrees per day (GMST rate).</summary>
        public const double SiderealDegPerSecond = 360.98564736629 / 86400.0;

        /// <summary>A hand ray closer than this to the pole has no usable hour angle; those frames do not move time.</summary>
        public const float MinPoleSeparationDeg = 6f;

        const float PoleRingDeg = 0.9f, PoleRingWidthDeg = 0.05f;
        const float ArcHalfDeg = 50f, ArcWidthDeg = 0.04f;
        const int RingPoints = 40, ArcPoints = 61;
        const float PoleOpacity = 0.5f, ArcOpacity = 0.35f;
        const float ShowSeconds = 0.2f, HideSeconds = 0.6f;
        static readonly Color MarkColor = new Color(0.78f, 0.85f, 0.96f);

        InstrumentsRoot m_Root;
        SkyPointing m_Pointing;
        readonly Inertia1D m_Inertia = new Inertia1D(3.0, 12.0) { MaxSpeed = 240.0, MinCoastSpeed = 2.0, SmoothingSeconds = 0.06 };
        Vector3 m_GrabEquator;      // the grabbed point, equatorial frame of date
        LineRenderer m_Pole, m_Arc;
        float m_MarkAlpha;
        readonly GradientAlphaKey[] m_ArcAlpha = new GradientAlphaKey[3];
        readonly GradientColorKey[] m_ArcColor = { new GradientColorKey(MarkColor, 0f), new GradientColorKey(MarkColor, 1f) };
        readonly Gradient m_ArcGradient = new Gradient();

        /// <summary>The hand dragging the sky, or null.</summary>
        public HandInput DraggingHand { get; private set; }

        /// <summary>True while the sky coasts after a release.</summary>
        public bool IsCoasting => m_Inertia.IsCoasting;

        internal void Init(InstrumentsRoot root, SkyPointing pointing)
        {
            m_Root = root;
            m_Pointing = pointing;
            m_Pole = SkyOverlay.CreateLine(transform, "Pole marker", RingPoints, loop: true);
            m_Pole.startWidth = m_Pole.endWidth = SkyOverlay.Size(PoleRingWidthDeg);
            m_Arc = SkyOverlay.CreateLine(transform, "Daily circle", ArcPoints);
            m_Arc.startWidth = m_Arc.endWidth = SkyOverlay.Size(ArcWidthDeg);
        }

        /// <summary>The celestial pole above the horizon, world: (0, sin lat, cos lat), or its opposite south of the equator.</summary>
        public static Vector3 VisiblePole(World world)
        {
            float lat = (float)(world.LatitudeDeg * Mathf.Deg2Rad);
            var north = new Vector3(0f, Mathf.Sin(lat), Mathf.Cos(lat));
            return north.y >= 0f ? north : -north;
        }

        static Vector3 NorthPole(World world)
        {
            float lat = (float)(world.LatitudeDeg * Mathf.Deg2Rad);
            return new Vector3(0f, Mathf.Sin(lat), Mathf.Cos(lat));
        }

        /// <summary>Angle of a direction about the north celestial pole, degrees, increasing westward (the way the sky
        /// turns as time runs): atan2 against east and pole × east.</summary>
        public static float HourPhase(Vector3 direction, Vector3 northPole)
        {
            var east = Vector3.right;
            var e2 = Vector3.Cross(northPole, east);
            return Mathf.Atan2(Vector3.Dot(direction, e2), Vector3.Dot(direction, east)) * Mathf.Rad2Deg;
        }

        void Update()
        {
            var world = World.Instance;
            if (world == null) return;
            float dt = Time.deltaTime;
            bool demo = DebugHooks.GetBool(KeyDemo);

            if (DraggingHand == null)
            {
                if (WantsStart(world, m_Root.Right, demo)) Begin(world, m_Root.Right);
                else if (WantsStart(world, m_Root.Left, demo)) Begin(world, m_Root.Left);
            }

            if (DraggingHand != null)
            {
                bool held = DraggingHand.GripPressed || (demo && DraggingHand.Side == HandSide.Right);
                if (!held || !DraggingHand.IsTracked) End();
                else Drag(world, dt);
            }
            else if (m_Inertia.IsCoasting)
            {
                double step = m_Inertia.Step(dt);
                if (step != 0.0) world.ScrubTime(step / SiderealDegPerSecond);
            }
        }

        bool WantsStart(World world, HandInput hand, bool demo)
        {
            if (!hand.IsTracked) return false;
            if (!hand.GripPressedThisFrame && !(demo && hand.Side == HandSide.Right)) return false;
            if (SkyPointing.IsBusy(hand)) return false;
            var dir = m_Pointing.Aim(hand).direction;
            return dir.y > 0f && Vector3.Angle(dir, NorthPole(world)) > MinPoleSeparationDeg
                   && Vector3.Angle(dir, -NorthPole(world)) > MinPoleSeparationDeg;
        }

        void Begin(World world, HandInput hand)
        {
            var dir = m_Pointing.Aim(hand).direction.normalized;
            m_GrabEquator = world.Frame.EquatorToWorld.transpose.MultiplyVector(dir);
            DraggingHand = hand;
            m_Inertia.BeginDrag();
            hand.Pulse(0.12f, 0.02f);
        }

        void Drag(World world, float dt)
        {
            var dir = m_Pointing.Aim(DraggingHand).direction;
            var pole = NorthPole(world);
            float fromPole = Vector3.Angle(dir, pole);
            if (fromPole < MinPoleSeparationDeg || fromPole > 180f - MinPoleSeparationDeg)
            {
                m_Inertia.Drag(0.0, dt);
                return;
            }
            var grabbed = world.Frame.EquatorToWorld.MultiplyVector(m_GrabEquator);
            double delta = Mathf.DeltaAngle(HourPhase(grabbed, pole), HourPhase(dir, pole));
            if (delta != 0.0) world.ScrubTime(delta / SiderealDegPerSecond);
            m_Inertia.Drag(delta, dt);
        }

        void End()
        {
            DraggingHand = null;
            m_Inertia.Release();
        }

        // ------------------------------------------------------------------ pole marker and daily circle

        void LateUpdate()
        {
            var world = World.Instance;
            var head = m_Root.Rig != null ? m_Root.Rig.Head : null;
            if (world == null || head == null) return;
            bool active = DraggingHand != null || m_Inertia.IsCoasting;
            m_MarkAlpha = Mathf.MoveTowards(m_MarkAlpha, active ? 1f : 0f, Time.deltaTime / (active ? ShowSeconds : HideSeconds));
            bool on = m_MarkAlpha > 0f;
            m_Pole.enabled = m_Arc.enabled = on;
            if (!on) return;
            float a = KitInteraction.Ease(m_MarkAlpha);
            var eye = head.position;

            var pole = VisiblePole(world);
            var u = Vector3.Cross(pole, Vector3.right).normalized;
            var v = Vector3.Cross(pole, u);
            float r = Mathf.Tan(PoleRingDeg * Mathf.Deg2Rad);
            for (int i = 0; i < RingPoints; i++)
            {
                float t = i * (2f * Mathf.PI / RingPoints);
                m_Pole.SetPosition(i, SkyOverlay.At(eye, pole + r * (Mathf.Cos(t) * u + Mathf.Sin(t) * v)));
            }
            SkyOverlay.SetFade(m_Pole, MarkColor, PoleOpacity * a, PoleOpacity * a);

            // The grabbed point's daily circle, ±ArcHalfDeg about it, cut where it meets the horizon.
            var north = NorthPole(world);
            var east = Vector3.right;
            var e2 = Vector3.Cross(north, east);
            var g = world.Frame.EquatorToWorld.MultiplyVector(m_GrabEquator);
            float z = Vector3.Dot(g, north);
            float radius = Mathf.Sqrt(Mathf.Max(0f, 1f - z * z));
            float phase0 = HourPhase(g, north) * Mathf.Deg2Rad;
            Vector3 OnCircle(float k)
            {
                float phi = phase0 + (k / (ArcPoints - 1) * 2f - 1f) * ArcHalfDeg * Mathf.Deg2Rad;
                return north * z + radius * (Mathf.Cos(phi) * east + Mathf.Sin(phi) * e2);
            }
            int mid = ArcPoints / 2, lo = mid, hi = mid;
            if (g.y <= 0f) { m_Arc.enabled = false; return; }
            while (lo > 0 && OnCircle(lo - 1).y > 0f) lo--;
            while (hi < ArcPoints - 1 && OnCircle(hi + 1).y > 0f) hi++;
            int n = hi - lo + 1;
            m_Arc.positionCount = n;
            for (int i = 0; i < n; i++) m_Arc.SetPosition(i, SkyOverlay.At(eye, OnCircle(lo + i)));
            // Brightest at the grabbed point, fading toward both ends of the full arc.
            float span = ArcPoints - 1;
            m_ArcAlpha[0] = new GradientAlphaKey(ArcOpacity * a * (1f - Mathf.Abs(lo - mid) / (span / 2f)), 0f);
            m_ArcAlpha[1] = new GradientAlphaKey(ArcOpacity * a, n > 1 ? (mid - lo) / (float)(n - 1) : 0.5f);
            m_ArcAlpha[2] = new GradientAlphaKey(ArcOpacity * a * (1f - Mathf.Abs(hi - mid) / (span / 2f)), 1f);
            m_ArcGradient.SetKeys(m_ArcColor, m_ArcAlpha);
            m_Arc.colorGradient = m_ArcGradient;
        }
    }
}
