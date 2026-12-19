using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Play
{
    /// <summary>Shared resources for every slip: meshes, materials and the font. Built once per <see cref="SightSlips"/>.</summary>
    internal sealed class SlipKit
    {
        public const string PaperShaderPath = "Desk/SlipPaper", InkShaderPath = "Desk/SlipInk", ShadowShaderPath = "Desk/SlipShadow";
        public const string FontPath = "Fonts & Materials/LiberationSans SDF";

        public readonly Mesh PaperMesh, ShadowMesh;
        public readonly Material Paper, PrintedInk, PencilInk, Shadow;
        public readonly TMP_FontAsset Font;

        public SlipKit()
        {
            var paperShader = Resources.Load<Shader>(PaperShaderPath);
            var inkShader = Resources.Load<Shader>(InkShaderPath);
            var shadowShader = Resources.Load<Shader>(ShadowShaderPath);
            Font = Resources.Load<TMP_FontAsset>(FontPath);
            if (paperShader == null || inkShader == null || shadowShader == null)
                Debug.LogError("SightSlips: a slip shader is missing from Resources/Desk.");
            if (Font == null)
                Debug.LogError($"SightSlips: TextMeshPro font Resources/{FontPath} is missing.");

            PaperMesh = BuildPaperMesh();
            ShadowMesh = BuildShadowMesh();

            Paper = new Material(paperShader) { name = "Slip paper" };

            PrintedInk = NewInk(inkShader, "Slip printed ink");
            PrintedInk.SetColor("_FaceColor", new Color(0.25f, 0.155f, 0.09f, 1f));
            PrintedInk.SetFloat("_Dilate", 0.08f);

            // Soft pencil, written upright and firm: dark graphite, a little paper tooth, no slant or wobble.
            PencilInk = NewInk(inkShader, "Slip pencil");
            PencilInk.SetColor("_FaceColor", new Color(0.085f, 0.088f, 0.10f, 1f));
            PencilInk.SetFloat("_Dilate", 0.15f);
            PencilInk.SetFloat("_Grain", 0.30f);
            PencilInk.SetFloat("_Sheen", 0.35f);
            PencilInk.SetFloat("_Slant", 0f);
            PencilInk.SetFloat("_Jitter", 0f);

            Shadow = new Material(shadowShader) { name = "Slip shadow" };
            Shadow.SetVector("_Slip", new Vector4(SlipForm.Width, SlipForm.Depth, SlipForm.CurlReachX, SlipForm.CurlReachY));
        }

        Material NewInk(Shader shader, string name)
        {
            var m = new Material(shader) { name = name };
            if (Font != null)
            {
                m.SetTexture("_MainTex", Font.atlasTexture);
                var src = Font.material;
                if (src != null && src.HasProperty("_GradientScale"))
                {
                    m.SetFloat("_GradientScale", src.GetFloat("_GradientScale"));
                    m.SetFloat("_TextureWidth", src.GetFloat("_TextureWidth"));
                    m.SetFloat("_TextureHeight", src.GetFloat("_TextureHeight"));
                }
            }
            return m;
        }

        // Paper in the slip's own frame (metres; x right, z away from the reader, y up), uv = millimetres.
        // A grid fine enough to carry the corner curl; normals from the curl's gradient.
        static Mesh BuildPaperMesh()
        {
            const int nx = 50, ny = 24;
            var verts = new Vector3[(nx + 1) * (ny + 1)];
            var normals = new Vector3[verts.Length];
            var uvs = new Vector2[verts.Length];
            for (int j = 0; j <= ny; j++)
            for (int i = 0; i <= nx; i++)
            {
                float x = SlipForm.Width * i / nx, y = SlipForm.Depth * j / ny;
                int k = j * (nx + 1) + i;
                verts[k] = new Vector3(x, SlipForm.Lift(x, y), y) * 0.001f;
                var g = SlipForm.LiftGradient(x, y);
                normals[k] = new Vector3(-g.x, 1f, -g.y).normalized;
                uvs[k] = new Vector2(x, y);
            }
            var tris = new int[nx * ny * 6];
            int t = 0;
            for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * (nx + 1) + i, b = a + 1, c = a + nx + 1, d = c + 1;
                tris[t++] = a; tris[t++] = c; tris[t++] = d;
                tris[t++] = a; tris[t++] = d; tris[t++] = b;
            }
            var mesh = new Mesh { name = "Slip paper", vertices = verts, normals = normals, uv = uvs, triangles = tris };
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildShadowMesh()
        {
            const float m = 7f, below = -0.00025f;
            float x0 = -m, y0 = -m, x1 = SlipForm.Width + m, y1 = SlipForm.Depth + m;
            var mesh = new Mesh
            {
                name = "Slip shadow",
                vertices = new[]
                {
                    new Vector3(x0 * 0.001f, below, y0 * 0.001f), new Vector3(x0 * 0.001f, below, y1 * 0.001f),
                    new Vector3(x1 * 0.001f, below, y1 * 0.001f), new Vector3(x1 * 0.001f, below, y0 * 0.001f),
                },
                uv = new[] { new Vector2(x0, y0), new Vector2(x0, y1), new Vector2(x1, y1), new Vector2(x1, y0) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }

    /// <summary>One paper slip: its paper, shadow, printed labels and pencilled values.</summary>
    internal sealed class SlipView
    {
        public const int BodySlot = SlipForm.RowKindCount, TimeSlot = SlipForm.RowKindCount + 1, SlotCount = SlipForm.RowKindCount + 2;

        // Write-in: a pencil stroke crossing the figures left to right.
        const float RevealBase = 0.10f, RevealPerChar = 0.045f, RevealSoftMm = 2.4f;
        const float HighlightRate = 14f;

        static readonly int s_Reveal = Shader.PropertyToID("_Reveal");
        static readonly int s_RevealSoft = Shader.PropertyToID("_RevealSoft");
        static readonly int s_BandColor = Shader.PropertyToID("_BandColor");
        static readonly int s_HoverRect = Shader.PropertyToID("_HoverRect");
        static readonly int s_HoverAmount = Shader.PropertyToID("_HoverAmount");
        static readonly int s_ActiveRect = Shader.PropertyToID("_ActiveRect");
        static readonly int s_ActiveAmount = Shader.PropertyToID("_ActiveAmount");
        static readonly int s_LimbMark = Shader.PropertyToID("_LimbMark");
        static readonly int s_Rules = Shader.PropertyToID("_Rules");
        static readonly int s_RuleInk = Shader.PropertyToID("_RuleInk");
        static readonly int s_RuleCount = Shader.PropertyToID("_RuleCount");
        static readonly List<Vector4> s_RuleRects = new List<Vector4>(40);
        static readonly List<float> s_RuleInkList = new List<float>(40);
        static readonly Vector4[] s_RuleArray = new Vector4[40];
        static readonly float[] s_RuleInkArray = new float[40];
        static readonly char[] s_Chars = new char[64];
        static MaterialPropertyBlock s_Block;

        struct Reveal
        {
            public bool Active;
            public float Start, Duration;
            public float From, To;
            public Renderer[] Renderers;
        }

        public readonly Transform Root;
        readonly SlipKit m_Kit;
        readonly MeshRenderer m_PaperRenderer;
        readonly MaterialPropertyBlock m_PaperBlock = new MaterialPropertyBlock();
        readonly TextMeshPro[] m_Labels = new TextMeshPro[SlipForm.RowKindCount];
        readonly TextMeshPro[] m_Values = new TextMeshPro[SlotCount];
        readonly TextMeshPro[] m_Suffixes = new TextMeshPro[SlotCount];
        readonly string[] m_Current = new string[SlotCount];
        readonly Reveal[] m_Reveals = new Reveal[SlotCount * 2];
        bool m_ShowSd = true, m_ShowPa = true, m_FormBuilt;
        Color m_Colour = new Color(-1, -1, -1, -1);
        Vector4 m_LimbMark;   // paper: centre x, y, radius (mm), side (-1 lower, +1 upper, 0 none)

        Vector4 m_HoverRect, m_ActiveRect;
        float m_HoverTarget, m_HoverAmount, m_ActiveTarget, m_ActiveAmount;

        public SlipContent Content;

        /// <summary>False until the slip has been put at its place once (it appears there, then slides when moved).</summary>
        public bool Placed;

        public SlipView(Transform parent, SlipKit kit, int index)
        {
            m_Kit = kit;
            var go = new GameObject("Slip " + index);
            go.layer = parent.gameObject.layer;
            Root = go.transform;
            Root.SetParent(parent, false);

            var shadow = NewChild("Shadow");
            shadow.AddComponent<MeshFilter>().sharedMesh = kit.ShadowMesh;
            var sr = shadow.AddComponent<MeshRenderer>();
            sr.sharedMaterial = kit.Shadow;
            Quiet(sr);

            var paper = NewChild("Paper");
            paper.AddComponent<MeshFilter>().sharedMesh = kit.PaperMesh;
            var pr = paper.AddComponent<MeshRenderer>();
            pr.sharedMaterial = kit.Paper;
            m_PaperRenderer = pr;
            Quiet(pr);

            // Ink lies 0.15 mm above the paper, in a millimetre frame whose x is right and y away from the reader.
            var ink = NewChild("Ink").transform;
            ink.localPosition = new Vector3(0f, 0.00015f, 0f);
            ink.localRotation = Quaternion.Euler(90f, 0f, 0f);
            ink.localScale = Vector3.one * 0.001f;

            for (int k = 0; k < SlipForm.RowKindCount; k++)
            {
                var cell = SlipForm.Cells[k];
                m_Labels[k] = NewText(ink, "Label " + cell.Kind, kit.PrintedInk, SlipForm.LabelEm, SlipForm.LabelCondense, false, cell.LabelX, cell.Baseline);
                m_Labels[k].SetText(cell.Label);
                m_Values[k] = NewText(ink, "Value " + cell.Kind, kit.PencilInk, SlipForm.ValueEm, SlipForm.ValueCondense, true, cell.ValueRight, cell.Baseline);
                if (cell.HasSuffix)
                    m_Suffixes[k] = NewText(ink, "Suffix " + cell.Kind, kit.PencilInk, SlipForm.ValueEm, SlipForm.ValueCondense, false, cell.SuffixX, cell.Baseline);
            }
            m_Values[BodySlot] = NewText(ink, "Body", kit.PencilInk, SlipForm.ValueEm, SlipForm.ValueCondense, false, SlipForm.BodyX, SlipForm.HeaderBaseline);
            m_Values[TimeSlot] = NewText(ink, "Time", kit.PencilInk, SlipForm.ValueEm, SlipForm.ValueCondense, true, SlipForm.TimeRight, SlipForm.HeaderBaseline);

            Content = default;
            Apply(Content, false);
        }

        GameObject NewChild(string name)
        {
            var go = new GameObject(name);
            go.layer = Root.gameObject.layer;
            go.transform.SetParent(Root, false);
            return go;
        }

        static void Quiet(Renderer r)
        {
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        TextMeshPro NewText(Transform parent, string name, Material material, float emMm, float condense, bool right, float x, float baseline)
        {
            var go = new GameObject(name);
            go.layer = parent.gameObject.layer;
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshPro>();
            var rt = t.rectTransform;
            rt.pivot = new Vector2(right ? 1f : 0f, 0.5f);
            rt.sizeDelta = new Vector2(120f, 0f);
            rt.localPosition = new Vector3(x, baseline, 0f);
            rt.localRotation = Quaternion.identity;
            rt.localScale = new Vector3(condense, 1f, 1f);
            t.font = m_Kit.Font;
            t.fontSharedMaterial = material;
            t.fontSize = emMm * 10f; // 3D TextMeshPro: em = fontSize × 0.1 local units (mm here)
            t.alignment = right ? TextAlignmentOptions.BaselineRight : TextAlignmentOptions.BaselineLeft;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.richText = false;
            t.parseCtrlCharacters = false;
            t.extraPadding = true;
            t.isOrthographic = false;
            t.fontFeatures.Clear(); // no kerning: figures stay on their tabular grid
            t.color = Color.white;
            Quiet(go.GetComponent<MeshRenderer>());
            return t;
        }

        /// <summary>Shows new content. Values that arrive (null to text) write in unless <paramref name="animate"/> is false;
        /// values that change in place are replaced without moving anything.</summary>
        public void Apply(in SlipContent c, bool animate)
        {
            Content = c;
            if (!m_FormBuilt || c.ShowSemiDiameter != m_ShowSd || c.ShowParallax != m_ShowPa)
            {
                m_FormBuilt = true;
                m_ShowSd = c.ShowSemiDiameter;
                m_ShowPa = c.ShowParallax;
                SlipForm.BuildRules(m_ShowSd, m_ShowPa, s_RuleRects, s_RuleInkList);
                for (int k = 0; k < s_RuleRects.Count; k++) { s_RuleArray[k] = s_RuleRects[k]; s_RuleInkArray[k] = s_RuleInkList[k]; }
                m_PaperBlock.SetVectorArray(s_Rules, s_RuleArray);
                m_PaperBlock.SetFloatArray(s_RuleInk, s_RuleInkArray);
                m_PaperBlock.SetFloat(s_RuleCount, s_RuleRects.Count);
                m_PaperRenderer.SetPropertyBlock(m_PaperBlock);
            }
            if (c.Colour != m_Colour)
            {
                m_Colour = c.Colour;
                m_PaperBlock.SetColor(s_BandColor, c.Colour.a > 0f ? c.Colour : new Color(0.55f, 0.52f, 0.46f, 1f));
                m_PaperRenderer.SetPropertyBlock(m_PaperBlock);
            }

            for (int k = 0; k < SlipForm.RowKindCount; k++)
            {
                var kind = (SlipRowKind)k;
                bool shown = c.Shows(kind);
                if (m_Labels[k].enabled != shown) m_Labels[k].enabled = shown;
                SetSlot(k, shown ? c.Get(kind) : null, animate);
            }
            SetSlot(BodySlot, c.Body, animate);
            SetSlot(TimeSlot, c.Time, animate);

            var mark = Vector4.zero;
            if (c.Limb != Landfall.Core.Limb.Center && !string.IsNullOrEmpty(c.Body))
            {
                float nameRight = SlipForm.BodyX + m_Values[BodySlot].GetPreferredValues(c.Body).x * SlipForm.ValueCondense;
                mark = new Vector4(nameRight + SlipForm.LimbGap + SlipForm.LimbRadius, SlipForm.LimbCentreY, SlipForm.LimbRadius,
                    c.Limb == Landfall.Core.Limb.Upper ? 1f : -1f);
            }
            if (mark != m_LimbMark)
            {
                m_LimbMark = mark;
                m_PaperBlock.SetVector(s_LimbMark, mark);
                m_PaperRenderer.SetPropertyBlock(m_PaperBlock);
            }
        }

        /// <summary>Whether the limb mark is pencilled beside the body name.</summary>
        public bool ShowsLimb => m_LimbMark.w != 0f;

        /// <summary>The limb mark's touch target (x0, y0, x1, y1), mm: the header height, from the gap after the name.</summary>
        public Vector4 LimbRect => new Vector4(m_LimbMark.x - SlipForm.LimbRadius - 1.6f, SlipForm.HeaderRuleY,
            m_LimbMark.x + SlipForm.LimbRadius + 4f, SlipForm.Depth);

        /// <summary>The body name's touch target: the header up to the limb mark when there is one.</summary>
        public Vector4 BodyRect => ShowsLimb ? new Vector4(SlipForm.BodyRect.x, SlipForm.BodyRect.y, LimbRect.x, SlipForm.BodyRect.w) : SlipForm.BodyRect;

        void SetSlot(int slot, string value, bool animate)
        {
            string old = m_Current[slot];
            if (ReferenceEquals(old, value) || string.Equals(old, value)) return;
            m_Current[slot] = value;
            var text = m_Values[slot];
            var suffix = m_Suffixes[slot];

            if (string.IsNullOrEmpty(value))
            {
                text.SetText(string.Empty);
                if (suffix != null) suffix.SetText(string.Empty);
                m_Reveals[slot * 2].Active = false;
                m_Reveals[slot * 2 + 1].Active = false;
                ClearReveal(text);
                if (suffix != null) ClearReveal(suffix);
                return;
            }

            int n = Mathf.Min(value.Length, s_Chars.Length);
            value.CopyTo(0, s_Chars, 0, n);
            bool split = suffix != null && n >= 3 && s_Chars[n - 2] == ' ' && char.IsLetter(s_Chars[n - 1]);
            if (split)
            {
                text.SetText(s_Chars, 0, n - 2);
                suffix.SetText(s_Chars, n - 1, 1);
            }
            else
            {
                text.SetText(value);
                if (suffix != null) suffix.SetText(string.Empty);
            }

            if (animate && string.IsNullOrEmpty(old))
            {
                float now = Time.time;
                float d = RevealBase + RevealPerChar * (split ? n - 2 : n);
                StartReveal(slot * 2, text, now, d);
                if (split) StartReveal(slot * 2 + 1, suffix, now + d * 0.85f, RevealBase + RevealPerChar);
            }
        }

        void StartReveal(int i, TextMeshPro text, float start, float duration)
        {
            text.ForceMeshUpdate();
            var b = text.textBounds;
            float soft = RevealSoftMm / SlipForm.ValueCondense;
            m_Reveals[i] = new Reveal
            {
                Active = true, Start = start, Duration = duration,
                From = b.min.x - soft, To = b.max.x + soft,
                Renderers = text.GetComponentsInChildren<Renderer>(),
            };
            SetReveal(m_Reveals[i].Renderers, m_Reveals[i].From, soft);
        }

        static void SetReveal(Renderer[] renderers, float x, float soft)
        {
            if (s_Block == null) s_Block = new MaterialPropertyBlock();
            s_Block.Clear();
            s_Block.SetFloat(s_Reveal, x);
            s_Block.SetFloat(s_RevealSoft, soft);
            foreach (var r in renderers) if (r != null) r.SetPropertyBlock(s_Block);
        }

        static void ClearReveal(TextMeshPro text)
        {
            foreach (var r in text.GetComponentsInChildren<Renderer>()) r.SetPropertyBlock(null);
        }

        /// <summary>Hover wash on one cell (rect in mm) with a strength 0..1; zero strength fades it out.</summary>
        public void SetHover(Vector4 rect, float amount)
        {
            if (amount > 0f) m_HoverRect = rect;
            m_HoverTarget = amount;
        }

        /// <summary>Active highlight on one cell, or none.</summary>
        public void SetActive(Vector4? rect)
        {
            if (rect.HasValue) m_ActiveRect = rect.Value;
            m_ActiveTarget = rect.HasValue ? 1f : 0f;
        }

        /// <summary>Advances write-ins and highlight fades. Call once per frame.</summary>
        public void Tick(float now, float dt, bool instant)
        {
            for (int i = 0; i < m_Reveals.Length; i++)
            {
                ref var r = ref m_Reveals[i];
                if (!r.Active) continue;
                float p = Mathf.Clamp01((now - r.Start) / r.Duration);
                if (p >= 1f || instant)
                {
                    r.Active = false;
                    foreach (var rr in r.Renderers) if (rr != null) rr.SetPropertyBlock(null);
                }
                else
                {
                    // Ease out: the pencil slows toward the last figure.
                    float e = 1f - (1f - p) * (1f - p);
                    SetReveal(r.Renderers, Mathf.Lerp(r.From, r.To, e), RevealSoftMm / SlipForm.ValueCondense);
                }
            }

            float k = instant ? 1f : 1f - Mathf.Exp(-HighlightRate * dt);
            float hover = Mathf.Lerp(m_HoverAmount, m_HoverTarget, k);
            float active = Mathf.Lerp(m_ActiveAmount, m_ActiveTarget, k);
            if (Mathf.Abs(hover - m_HoverTarget) < 0.002f) hover = m_HoverTarget;
            if (Mathf.Abs(active - m_ActiveTarget) < 0.002f) active = m_ActiveTarget;
            if (hover != m_HoverAmount || instant)
            {
                m_HoverAmount = hover;
                m_PaperBlock.SetVector(s_HoverRect, m_HoverRect);
                m_PaperBlock.SetFloat(s_HoverAmount, hover);
                m_PaperRenderer.SetPropertyBlock(m_PaperBlock);
            }
            if (active != m_ActiveAmount || instant)
            {
                m_ActiveAmount = active;
                m_PaperBlock.SetVector(s_ActiveRect, m_ActiveRect);
                m_PaperBlock.SetFloat(s_ActiveAmount, active);
                m_PaperRenderer.SetPropertyBlock(m_PaperBlock);
            }
        }

        /// <summary>Point on the paper surface (world) at (x, y) mm.</summary>
        public Vector3 PaperPoint(float xMm, float yMm) =>
            Root.TransformPoint(new Vector3(xMm, SlipForm.Lift(xMm, yMm), yMm) * 0.001f);

        public void Destroy()
        {
            Object.Destroy(Root.gameObject);
        }
    }
}
