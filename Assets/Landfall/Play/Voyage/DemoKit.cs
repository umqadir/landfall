using UnityEngine;

namespace Landfall.Play
{
    /// <summary>Drawing pieces shared by the correction demonstrations and the ghost cues: one unlit alpha-blended
    /// shader (<c>Resources/Voyage/Demo</c>), thin lines and a soft-edged disc.</summary>
    internal static class DemoKit
    {
        public const string ShaderResource = "Voyage/Demo";

        static Shader s_Shader;
        static Mesh s_Disc;

        static readonly int ColorId = Shader.PropertyToID("_Color");
        static readonly int RimId = Shader.PropertyToID("_Rim");
        static readonly int ZTestId = Shader.PropertyToID("_ZTest");

        /// <summary>A new material. <paramref name="throughSolids"/> draws over the deck and table (ZTest Always).</summary>
        public static Material Material(string name, Color color, bool throughSolids = false, float rim = 0f, int queue = 3050)
        {
            if (s_Shader == null) s_Shader = Resources.Load<Shader>(ShaderResource);
            if (s_Shader == null) { Debug.LogError($"DemoKit: Resources/{ShaderResource} is missing."); return new Material(SkyOverlay.LineMaterial); }
            var m = new Material(s_Shader) { name = name, renderQueue = queue };
            m.SetColor(ColorId, color);
            m.SetFloat(RimId, rim);
            m.SetFloat(ZTestId, (float)(throughSolids ? UnityEngine.Rendering.CompareFunction.Always : UnityEngine.Rendering.CompareFunction.LessEqual));
            return m;
        }

        public static void SetColor(Material m, Color c) => m.SetColor(ColorId, c);

        /// <summary>A world-space, camera-facing line with the given material (disabled until used).</summary>
        public static LineRenderer Line(Transform parent, string name, Material material, float width, int points = 2, bool loop = false)
        {
            var line = SkyOverlay.CreateLine(parent, name, points, loop);
            line.sharedMaterial = material;
            line.widthMultiplier = width;
            line.startColor = line.endColor = Color.white;
            return line;
        }

        /// <summary>Unit disc (diameter 1) in the XY plane facing -Z, UV 0..1 across it, its outer 4 % feathered to
        /// transparent through vertex alpha.</summary>
        public static Mesh Disc()
        {
            if (s_Disc != null) return s_Disc;
            const int n = 64;
            const float inner = 0.48f, outer = 0.5f;
            var v = new Vector3[1 + 2 * n];
            var uv = new Vector2[v.Length];
            var col = new Color[v.Length];
            var nrm = new Vector3[v.Length];
            var tri = new int[n * 9];
            v[0] = Vector3.zero; uv[0] = new Vector2(0.5f, 0.5f); col[0] = Color.white;
            for (int i = 0; i < n; i++)
            {
                float a = i * 2f * Mathf.PI / n;
                var d = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                v[1 + i] = d * inner; v[1 + n + i] = d * outer;
                uv[1 + i] = new Vector2(0.5f, 0.5f) + (Vector2)d * inner;
                uv[1 + n + i] = new Vector2(0.5f, 0.5f) + (Vector2)d * outer;
                col[1 + i] = Color.white; col[1 + n + i] = new Color(1f, 1f, 1f, 0f);
            }
            for (int i = 0; i < v.Length; i++) nrm[i] = Vector3.back;
            for (int i = 0, t = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                tri[t++] = 0; tri[t++] = 1 + j; tri[t++] = 1 + i;
                tri[t++] = 1 + i; tri[t++] = 1 + j; tri[t++] = 1 + n + i;
                tri[t++] = 1 + j; tri[t++] = 1 + n + j; tri[t++] = 1 + n + i;
            }
            s_Disc = new Mesh { name = "Voyage demo disc", vertices = v, uv = uv, colors = col, normals = nrm, triangles = tri };
            return s_Disc;
        }

        /// <summary>Smoothstep of a 0..1 parameter.</summary>
        public static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
