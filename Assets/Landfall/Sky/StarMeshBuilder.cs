using UnityEngine;
using UnityEngine.Rendering;

namespace Landfall.Sky
{
    /// <summary>
    /// Builds the point-source meshes drawn by Stars.shader: four vertices per source (one screen-space quad each).
    ///   stream 0  POSITION  float3  catalog stars: equator-of-date unit vector (rewritten when StarField refreshes);
    ///                               planets: unused (zero), the direction comes from uniforms
    ///   stream 1  TEXCOORD0 float4  corner x, corner y (+-1), V magnitude, twinkle phase 0..1
    ///             TEXCOORD1 float4  linear-sRGB colour (Rec. 709 luminance 1), planet index (-1 for a catalog star)
    /// </summary>
    static class StarMeshBuilder
    {
        /// <summary>Fraction of the blackbody chroma kept (0 white, 1 full). Below 1: a fully saturated tint reads as
        /// false colour on a display; high enough that the bright stars' colours read at a glance (the shader fades the
        /// tint out toward threshold, where the eye sees none).</summary>
        public const float ColourSaturation = 0.8f;

        /// <summary>Published B−V of the planets: Mallama, Krobusek and Pavlov (2017), "Comprehensive wide-band
        /// magnitudes and albedos for the planets", Icarus 282, 19-33, Table 3 reference B and V at phase 0
        /// (Venus -3.68/-4.38, Mars -0.24/-1.60, Jupiter -8.54/-9.40, Saturn -7.84/-8.91). Order: Venus, Mars, Jupiter, Saturn.</summary>
        public static readonly float[] PlanetBV = { 0.70f, 1.36f, 0.86f, 1.07f };

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3, 0),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4, 1),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4, 1),
        };

        struct Attributes
        {
            public Vector4 Uv0;
            public Vector4 Uv1;
        }

        static readonly Vector2[] Corners = { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f) };

        /// <summary>The catalog mesh. Positions are left zero; fill them with WriteDirections.</summary>
        public static Mesh BuildCatalog(float[] magnitudes, float[] colorBV)
        {
            int n = magnitudes.Length;
            var attrs = new Attributes[4 * n];
            for (int i = 0; i < n; i++)
            {
                Vector3 c = ColourFromBV(colorBV[i]);
                float phase = Hash01((uint)i);
                for (int k = 0; k < 4; k++)
                {
                    attrs[4 * i + k].Uv0 = new Vector4(Corners[k].x, Corners[k].y, magnitudes[i], phase);
                    attrs[4 * i + k].Uv1 = new Vector4(c.x, c.y, c.z, -1f);
                }
            }
            return Build("Stars", n, attrs);
        }

        /// <summary>The four planets (Venus, Mars, Jupiter, Saturn), indices 0..3 into the shader's planet uniforms.</summary>
        public static Mesh BuildPlanets()
        {
            const int n = 4;
            var attrs = new Attributes[4 * n];
            for (int i = 0; i < n; i++)
            {
                Vector3 c = ColourFromBV(PlanetBV[i]);
                for (int k = 0; k < 4; k++)
                {
                    attrs[4 * i + k].Uv0 = new Vector4(Corners[k].x, Corners[k].y, 0f, 0f);
                    attrs[4 * i + k].Uv1 = new Vector4(c.x, c.y, c.z, i);
                }
            }
            var mesh = Build("Planets", n, attrs);
            mesh.SetVertexBufferData(new Vector3[4 * n], 0, 0, 4 * n, 0, NoChecks);
            return mesh;
        }

        const MeshUpdateFlags NoChecks = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds
                                         | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        /// <summary>Copies StarField.DirectionsOfDate (xyz per star) into the four vertices of each star and uploads
        /// them. scratch must hold 4 x star count; nothing is allocated.</summary>
        public static void WriteDirections(Mesh mesh, float[] directions, Vector3[] scratch)
        {
            int n = directions.Length / 3;
            for (int i = 0; i < n; i++)
            {
                var d = new Vector3(directions[3 * i], directions[3 * i + 1], directions[3 * i + 2]);
                int v = 4 * i;
                scratch[v] = d; scratch[v + 1] = d; scratch[v + 2] = d; scratch[v + 3] = d;
            }
            mesh.SetVertexBufferData(scratch, 0, 0, 4 * n, 0, NoChecks);
        }

        static Mesh Build(string name, int quads, Attributes[] attrs)
        {
            int verts = 4 * quads;
            var mesh = new Mesh { name = name };
            mesh.SetVertexBufferParams(verts, Layout);
            mesh.SetVertexBufferData(attrs, 0, 0, verts, 1, NoChecks);
            var idx = new ushort[6 * quads];
            for (int i = 0; i < quads; i++)
            {
                int v = 4 * i, j = 6 * i;
                idx[j] = (ushort)v; idx[j + 1] = (ushort)(v + 2); idx[j + 2] = (ushort)(v + 1);
                idx[j + 3] = (ushort)v; idx[j + 4] = (ushort)(v + 3); idx[j + 5] = (ushort)(v + 2);
            }
            mesh.SetIndexBufferParams(idx.Length, IndexFormat.UInt16);
            mesh.SetIndexBufferData(idx, 0, 0, idx.Length, NoChecks);
            mesh.subMeshCount = 1;
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, idx.Length), NoChecks);
            mesh.bounds = SkyLayout.Everywhere;
            mesh.UploadMeshData(false);
            return mesh;
        }

        /// <summary>
        /// Linear-sRGB colour of a star of colour index B−V, scaled to Rec. 709 luminance 1 so that it is exactly as
        /// bright as a white star of the same magnitude. NaN (unknown) gives white.
        /// Temperature: Ballesteros (2012), "New insights into black bodies", EPL 97, 34008: T = 4600 K (1/(0.92 (B−V) + 1.7) + 1/(0.92 (B−V) + 0.62)).
        /// Chromaticity of a blackbody at T: the cubic-spline fit to the Planckian locus of Kang et al. (2002),
        /// J. Korean Phys. Soc. 41, 865 (valid 1667-25000 K). CIE XYZ to linear sRGB: IEC 61966-2-1 matrix (D65 white,
        /// so a star of about 6500 K, B−V about 0.45, is neutral). The chroma is then reduced to ColourSaturation.
        /// </summary>
        public static Vector3 ColourFromBV(float bv)
        {
            if (float.IsNaN(bv)) return Vector3.one;
            double b = Mathf.Clamp(bv, -0.4f, 2.0f);
            double t = 4600.0 * (1.0 / (0.92 * b + 1.7) + 1.0 / (0.92 * b + 0.62));
            t = System.Math.Max(1667.0, System.Math.Min(25000.0, t));
            double t1 = 1e3 / t, t2 = t1 * t1, t3 = t2 * t1;
            double x = t <= 4000.0
                ? -0.2661239 * t3 - 0.2343589 * t2 + 0.8776956 * t1 + 0.179910
                : -3.0258469 * t3 + 2.1070379 * t2 + 0.2226347 * t1 + 0.240390;
            double x2 = x * x, x3 = x2 * x;
            double y = t <= 2222.0 ? -1.1063814 * x3 - 1.34811020 * x2 + 2.18555832 * x - 0.20219683
                     : t <= 4000.0 ? -0.9549476 * x3 - 1.37418593 * x2 + 2.09137015 * x - 0.16748867
                     : 3.0817580 * x3 - 5.87338670 * x2 + 3.75112997 * x - 0.37001483;
            double cx = x / y, cz = (1.0 - x - y) / y;   // XYZ with Y = 1
            double r = 3.2406 * cx - 1.5372 - 0.4986 * cz;
            double g = -0.9689 * cx + 1.8758 + 0.0415 * cz;
            double bl = 0.0557 * cx - 0.2040 + 1.0570 * cz;
            var c = new Vector3((float)System.Math.Max(r, 0.0), (float)System.Math.Max(g, 0.0), (float)System.Math.Max(bl, 0.0));
            c = Vector3.Lerp(Vector3.one, c / Luminance(c), ColourSaturation);
            return c / Luminance(c);
        }

        static float Luminance(Vector3 c) => 0.2126f * c.x + 0.7152f * c.y + 0.0722f * c.z;

        static float Hash01(uint i)
        {
            i ^= i >> 16; i *= 0x7feb352d; i ^= i >> 15; i *= 0x846ca68b; i ^= i >> 16;
            return (i & 0xffffff) / 16777216f;
        }
    }
}
