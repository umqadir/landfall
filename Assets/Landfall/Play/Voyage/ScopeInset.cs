using Landfall.Common;
using Landfall.Sky;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// A small round window onto the sextant's scope image, floating in the room and turned to the head: the sky's own
    /// <see cref="IScopeOptics"/> driven from a given pose, its central <c>fieldDeg</c> enlarged to fill the disc.
    /// Marks are laid over it in degrees from the field centre (x right, y up, as the telescope sees). It drives the
    /// scope only while the sextant is not at the eye (the sextant owns it then).
    /// </summary>
    internal sealed class ScopeInset
    {
        const int MaxMarks = 4, RimPoints = 48;

        readonly Transform m_Root;
        readonly MeshRenderer m_Disc;
        readonly Material m_Image, m_MarkMaterial, m_Frame;
        readonly LineRenderer m_Rim;
        readonly LineRenderer[] m_Marks = new LineRenderer[MaxMarks];
        float m_Field = 1f;
        bool m_Driving;

        public bool Visible => m_Root.gameObject.activeSelf;

        public ScopeInset(Transform parent)
        {
            m_Root = new GameObject("Scope inset").transform;
            m_Root.SetParent(parent, false);
            m_Image = DemoKit.Material("Scope inset image", Color.white, queue: 3060);
            m_Disc = KitMeshes.CreateRenderer("Image", m_Root, DemoKit.Disc(), m_Image);
            m_Disc.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            m_Frame = DemoKit.Material("Scope inset rim", new Color(0.85f, 0.70f, 0.45f, 0.55f), queue: 3061);
            m_Rim = DemoKit.Line(m_Root, "Rim", m_Frame, 0.0012f, RimPoints, loop: true);
            m_MarkMaterial = DemoKit.Material("Scope inset marks", Color.white, queue: 3062);
            for (int i = 0; i < MaxMarks; i++)
            {
                m_Marks[i] = DemoKit.Line(m_Root, "Mark " + i, m_MarkMaterial, 0.001f);
            }
            m_Root.gameObject.SetActive(false);
        }

        static IScopeOptics Scope => SkyRoot.Instance != null ? SkyRoot.Instance.Scope : null;

        /// <summary>Shows the scope looking along <paramref name="telescope"/> (+Z line of sight, +Y up) with the given
        /// optical angle and shades; the disc sits at <paramref name="centre"/>, <paramref name="diameter"/> metres
        /// across, facing <paramref name="head"/>. False (and hidden) while the sextant holds the scope.</summary>
        public bool Show(Vector3 centre, Vector3 head, float diameter, float fieldDeg, Quaternion telescope, double opticalAngleDeg,
            int indexShade, int horizonShade, Vector3 eye, bool sextantAtEye)
        {
            var scope = Scope;
            if (scope == null || sextantAtEye) { Hide(sextantAtEye); return false; }
            scope.SetActive(true);
            scope.SetPose(eye, telescope);
            scope.SetAngle(opticalAngleDeg);
            scope.SetShades(indexShade, horizonShade);
            m_Driving = true;

            m_Field = fieldDeg;
            float s = fieldDeg / scope.TrueFieldDeg;
            m_Image.mainTexture = scope.Texture;
            m_Image.mainTextureScale = new Vector2(s, s);
            m_Image.mainTextureOffset = new Vector2(0.5f - 0.5f * s, 0.5f - 0.5f * s);

            var toHead = head - centre;
            var up = Vector3.ProjectOnPlane(telescope * Vector3.up, toHead);
            m_Root.SetPositionAndRotation(centre, Quaternion.LookRotation(-toHead, up.sqrMagnitude > 1e-8f ? up : Vector3.up));
            m_Root.localScale = Vector3.one * diameter;
            if (!m_Root.gameObject.activeSelf) m_Root.gameObject.SetActive(true);
            m_Rim.enabled = true;
            for (int i = 0; i < RimPoints; i++)
            {
                float a = i * 2f * Mathf.PI / RimPoints;
                m_Rim.SetPosition(i, m_Root.TransformPoint(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.5f));
            }
            return true;
        }

        /// <summary>Draws mark i from a to b, degrees from the field centre; colour alpha sets its strength.</summary>
        public void Mark(int i, Vector2 aDeg, Vector2 bDeg, Color color, float widthMm = 1f)
        {
            var line = m_Marks[i];
            line.enabled = true;
            line.SetPosition(0, m_Root.TransformPoint(new Vector3(aDeg.x / m_Field, aDeg.y / m_Field, -0.002f)));
            line.SetPosition(1, m_Root.TransformPoint(new Vector3(bDeg.x / m_Field, bDeg.y / m_Field, -0.002f)));
            line.startColor = line.endColor = color;
            line.widthMultiplier = widthMm * 0.001f;
        }

        public void ClearMarks()
        {
            foreach (var m in m_Marks) m.enabled = false;
        }

        /// <summary>Hides the disc and lets the scope go (unless the sextant is at the eye and owns it).</summary>
        public void Hide(bool sextantAtEye = false)
        {
            if (m_Root.gameObject.activeSelf) m_Root.gameObject.SetActive(false);
            ClearMarks();
            if (m_Driving && !sextantAtEye) Scope?.SetActive(false);
            m_Driving = false;
        }

        public void Destroy()
        {
            Object.Destroy(m_Image);
            Object.Destroy(m_MarkMaterial);
            Object.Destroy(m_Frame);
        }
    }
}
