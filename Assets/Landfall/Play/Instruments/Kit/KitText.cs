using TMPro;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// World-space TextMeshPro labels with the instruments' settings: LiberationSans SDF (TMP essentials), sized by
    /// cap height in metres, no wrapping, centred on the transform. The text faces the transform's -Z (TMP reads
    /// correctly when you look along the label's +Z), so rotate the label so its +Z points away from the reader;
    /// to lay one flat on a surface facing up, rotate it 90 degrees about X.
    /// <para>TextMeshPro's SDF shader is unlit. Dark fills (engraving on brass or silver, numerals on a white dial) look
    /// right in any light as they are; for light-coloured text in the world pass <c>lit: true</c>, which adds a
    /// <see cref="LitLabel"/> that scales the colour by the light falling on the label each frame.</para>
    /// </summary>
    public static class KitText
    {
        /// <summary>Resources path of the font inside TMP essentials.</summary>
        public const string FontResource = "Fonts & Materials/LiberationSans SDF";

        static TMP_FontAsset s_Font;

        /// <summary>The label font (TMP default font, else LiberationSans SDF). Null only if TMP essentials are missing.</summary>
        public static TMP_FontAsset Font
        {
            get
            {
                if (s_Font != null) return s_Font;
                s_Font = TMP_Settings.defaultFontAsset != null ? TMP_Settings.defaultFontAsset : Resources.Load<TMP_FontAsset>(FontResource);
                if (s_Font == null) Debug.LogError($"KitText: TMP font Resources/{FontResource} not found; import TMP Essential Resources.");
                return s_Font;
            }
        }

        /// <summary>Font size that makes capital letters <paramref name="capHeightMetres"/> tall at unit scale.</summary>
        public static float FontSizeForCapHeight(float capHeightMetres)
        {
            var font = Font;
            if (font == null) return capHeightMetres * 14f;
            var face = font.faceInfo;
            float capFraction = face.capLine > 0f ? face.capLine / face.pointSize * face.scale : 0.7f;
            return capHeightMetres / (0.1f * capFraction);
        }

        /// <summary>
        /// Creates a TextMeshPro label under <paramref name="parent"/> at the parent's origin. Engraved scale numerals:
        /// use a dark colour (e.g. near-black on brass or silver) and a cap height of at least 2.5 mm at arm's length
        /// for Quest 3 legibility (about 0.4 degrees at 0.4 m).
        /// </summary>
        public static TextMeshPro CreateLabel(Transform parent, string text, float capHeightMetres, Color color,
            TextAlignmentOptions alignment = TextAlignmentOptions.Center, string name = null, bool lit = false)
        {
            var go = new GameObject(name ?? "Label " + text);
            go.transform.SetParent(parent, false);
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.font = Font;
            tmp.text = text;
            tmp.fontSize = FontSizeForCapHeight(capHeightMetres);
            tmp.color = color;
            tmp.alignment = alignment;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.richText = false;
            tmp.rectTransform.sizeDelta = new Vector2(capHeightMetres * 10f, capHeightMetres * 2f);
            var r = tmp.GetComponent<MeshRenderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            if (lit) go.AddComponent<LitLabel>().BaseColor = color;
            return tmp;
        }
    }

    /// <summary>Scales a TextMeshPro label's colour by the light on its face (ambient, main light, chart lamp) every
    /// frame, so light-coloured text dims at night like the surface it sits on. Added by KitText.CreateLabel(lit: true).</summary>
    [RequireComponent(typeof(TextMeshPro))]
    public sealed class LitLabel : MonoBehaviour
    {
        /// <summary>The label's colour under unit white light (sRGB).</summary>
        public Color BaseColor { get; set; } = Color.white;

        TextMeshPro m_Text;

        void Awake() => m_Text = GetComponent<TextMeshPro>();

        void LateUpdate()
        {
            var e = InstrumentLighting.Irradiance(transform.position, -transform.forward);
            var c = BaseColor.linear;
            var lit = new Color(c.r * e.r, c.g * e.g, c.b * e.b, 1f).gamma;
            m_Text.color = new Color(Mathf.Clamp01(lit.r), Mathf.Clamp01(lit.g), Mathf.Clamp01(lit.b), BaseColor.a);
        }
    }
}
