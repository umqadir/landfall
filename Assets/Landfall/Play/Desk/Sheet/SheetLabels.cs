using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Pool of TextMeshPro labels lying flat on the sheet. Each rebuild calls <see cref="Begin"/>, adds what is
    /// visible, and <see cref="End"/> hides the rest. Sizes are cap heights in metres.
    /// </summary>
    sealed class SheetLabels
    {
        public enum Turn { None, Left }   // Left: reads bottom to top (side margins)

        readonly Transform m_Parent;
        readonly float m_Lift;
        readonly List<TextMeshPro> m_Pool = new List<TextMeshPro>();
        readonly TMP_FontAsset m_Font;
        int m_Used;
        static float s_CapPerFontSize;

        public SheetLabels(Transform parent, float lift)
        {
            m_Parent = parent;
            m_Lift = lift;
            m_Font = Resources.Load<TMP_FontAsset>("Fonts & Materials/LiberationSans SDF");
            if (m_Font == null) m_Font = TMP_Settings.defaultFontAsset;
        }

        /// <summary>Labels currently shown (for tests).</summary>
        public IEnumerable<TextMeshPro> Visible
        {
            get { for (int i = 0; i < m_Used; i++) yield return m_Pool[i]; }
        }

        public void Begin() => m_Used = 0;

        public void End()
        {
            for (int i = m_Used; i < m_Pool.Count; i++)
                if (m_Pool[i].gameObject.activeSelf) m_Pool[i].gameObject.SetActive(false);
        }

        /// <summary>Places a label at paper (x, y) metres.</summary>
        public void Add(string text, double x, double y, float capHeight, Color color, float alpha,
                        TextAlignmentOptions align, Turn turn = Turn.None, FontStyles style = FontStyles.Normal)
        {
            if (alpha <= 0.01f || string.IsNullOrEmpty(text)) return;
            var t = Get();
            t.fontSize = capHeight / CapPerFontSize(t);
            t.fontStyle = style;
            t.alignment = align;
            bool left = align == TextAlignmentOptions.Left, right = align == TextAlignmentOptions.Right;
            t.rectTransform.pivot = new Vector2(left ? 0f : right ? 1f : 0.5f, 0.5f);
            if (t.text != text) t.text = text;
            color.a = alpha;
            t.color = color;
            var tr = t.transform;
            tr.localPosition = new Vector3((float)x, m_Lift, (float)y);
            tr.localRotation = turn == Turn.None
                ? Quaternion.LookRotation(Vector3.down, Vector3.forward)
                : Quaternion.LookRotation(Vector3.down, Vector3.left);
        }

        TextMeshPro Get()
        {
            if (m_Used < m_Pool.Count)
            {
                var t = m_Pool[m_Used++];
                if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                return t;
            }
            var go = new GameObject("Label");
            go.transform.SetParent(m_Parent, false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.font = m_Font;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = false;
            tmp.isOrthographic = false;
            tmp.rectTransform.sizeDelta = new Vector2(0.1f, 0.02f);
            tmp.lineSpacing = -8f;
            m_Pool.Add(tmp);
            m_Used++;
            return tmp;
        }

        // Cap height of "H" per unit of fontSize, measured once from the font asset.
        float CapPerFontSize(TextMeshPro t)
        {
            if (s_CapPerFontSize > 0f) return s_CapPerFontSize;
            var font = t.font;
            float pointSize = font.faceInfo.pointSize;
            float cap = font.faceInfo.capLine;
            float scale = font.faceInfo.scale;
            // TMP (non-UI): world units per font unit = fontSize / pointSize * scale * 0.1.
            s_CapPerFontSize = pointSize > 0f && cap > 0f ? cap / pointSize * scale * 0.1f : 0.07f;
            return s_CapPerFontSize;
        }
    }
}
