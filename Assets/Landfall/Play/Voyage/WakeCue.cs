using Landfall.Common;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The voyage's only way of saying "this one": a soft, slowly breathing pool of warm light over an object and a
    /// quiet tone from it now and then, until the player takes it up. One cue at a time; <see cref="Show"/> moves it.
    /// The light is a camera-facing soft disc a little in front of the object (unlit, alpha-blended).
    /// Debug key <c>cue.light=off</c> hides the light (the tone still sounds).
    /// </summary>
    public sealed class WakeCue : MonoBehaviour
    {
        public const float BreathSeconds = 2.6f, PeakAlpha = 0.30f, FadeSeconds = 0.8f;
        public const float ChimeEverySeconds = 9f;
        public const int MaxChimes = 4;
        public const string KeyLight = "cue.light";
        static readonly Color Warm = new Color(1f, 0.80f, 0.50f);

        static Texture2D s_Glow;
        static Mesh s_Quad;

        Rig m_Rig;
        MeshRenderer m_Renderer;
        Material m_Material;
        Transform m_Target;
        Vector3 m_Offset;
        float m_Radius, m_Level, m_Phase, m_NextChime;
        int m_Chimes;

        /// <summary>True from <see cref="Show"/> until <see cref="Hide"/> (the light then fades out).</summary>
        public bool IsOn { get; private set; }

        /// <summary>The object the cue is on, or null.</summary>
        public Transform Target => IsOn ? m_Target : null;

        public static WakeCue Create(Transform parent, Rig rig)
        {
            var go = new GameObject("Wake cue");
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<WakeCue>();
            c.m_Rig = rig;
            c.m_Material = OverlayMaterial("Wake cue", Glow(), 3100);
            c.m_Renderer = CreateQuad(go.transform, c.m_Material);
            return c;
        }

        /// <summary>Puts the cue on <paramref name="target"/> at a local offset, sized to <paramref name="radius"/> metres,
        /// and sounds it once at once.</summary>
        public void Show(Transform target, Vector3 localOffset, float radius)
        {
            if (target == null) { Hide(); return; }
            bool moved = !IsOn || target != m_Target;
            m_Target = target;
            m_Offset = localOffset;
            m_Radius = radius;
            IsOn = true;
            if (!moved) return;
            m_Level = 0f;
            m_Phase = 0f;
            m_Chimes = 0;
            m_NextChime = Time.time + 0.6f;
        }

        public void Hide() => IsOn = false;

        void LateUpdate()
        {
            m_Level = Mathf.MoveTowards(m_Level, IsOn ? 1f : 0f, Time.deltaTime / FadeSeconds);
            bool visible = m_Level > 0f && m_Target != null && m_Target.gameObject.activeInHierarchy && DebugHooks.GetBool(KeyLight, true);
            m_Renderer.enabled = visible;
            if (!visible) return;

            Vector3 centre = m_Target.TransformPoint(m_Offset);
            Vector3 head = m_Rig != null && m_Rig.Head != null ? m_Rig.Head.position : centre - Vector3.forward;
            Vector3 toHead = (head - centre).normalized;
            transform.SetPositionAndRotation(centre + toHead * (m_Radius * 0.8f), Quaternion.LookRotation(-toHead, Vector3.up));
            transform.localScale = Vector3.one * (m_Radius * 2.6f);

            m_Phase += Time.deltaTime / BreathSeconds;
            float breath = 0.5f - 0.5f * Mathf.Cos(m_Phase * 2f * Mathf.PI);
            m_Material.color = new Color(Warm.r, Warm.g, Warm.b, m_Level * PeakAlpha * (0.3f + 0.7f * breath));

            if (IsOn && m_Chimes < MaxChimes && Time.time >= m_NextChime)
            {
                InstrumentAudio.PlayIfAvailable(InstrumentSound.Mark, centre, 0.45f);
                m_Chimes++;
                m_NextChime = Time.time + ChimeEverySeconds;
            }
        }

        void OnDestroy()
        {
            if (m_Material != null) Destroy(m_Material);
        }

        // ---------------------------------------------------------------- shared overlay pieces

        /// <summary>An unlit alpha-blended material with a texture and queue: the voyage's textured shader
        /// (<c>Resources/Voyage/Demo</c>), since the sky overlay's line shader draws vertex colour only and would show
        /// the glow as a flat square.</summary>
        internal static Material OverlayMaterial(string name, Texture texture, int queue)
        {
            var m = DemoKit.Material(name, Color.white, queue: queue);
            if (texture != null) m.mainTexture = texture;
            return m;
        }

        /// <summary>A unit quad (XY plane, centred) with no shadows or probes.</summary>
        internal static MeshRenderer CreateQuad(Transform parent, Material material)
        {
            if (s_Quad == null)
            {
                s_Quad = new Mesh { name = "Voyage quad" };
                s_Quad.SetVertices(new[] { new Vector3(-0.5f, -0.5f), new Vector3(0.5f, -0.5f), new Vector3(-0.5f, 0.5f), new Vector3(0.5f, 0.5f) });
                s_Quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(0, 1), new Vector2(1, 1) });
                s_Quad.SetColors(new[] { Color.white, Color.white, Color.white, Color.white });
                s_Quad.SetTriangles(new[] { 0, 2, 1, 1, 2, 3 }, 0);
                s_Quad.RecalculateBounds();
            }
            var r = KitMeshes.CreateRenderer("Quad", parent, s_Quad, material);
            r.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            r.enabled = false;
            return r;
        }

        // Soft round falloff, white with alpha (Gaussian, zero at the rim).
        static Texture2D Glow()
        {
            if (s_Glow != null) return s_Glow;
            const int n = 64;
            s_Glow = new Texture2D(n, n, TextureFormat.RGBA32, false) { name = "Voyage glow", wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float dx = (x + 0.5f) / n * 2f - 1f, dy = (y + 0.5f) / n * 2f - 1f;
                    float r2 = dx * dx + dy * dy;
                    float a = r2 >= 1f ? 0f : Mathf.Exp(-3.5f * r2) * (1f - r2);
                    px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * a));
                }
            s_Glow.SetPixels32(px);
            s_Glow.Apply(false, true);
            return s_Glow;
        }
    }
}
