using System;
using Landfall.Play;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Landfall.Desk.Tests
{
    /// <summary>
    /// Land mask checks against real geography. CPU: decodes LandMask50m.bytes with the documented face table.
    /// GPU: samples the Cubemap from Coastlines.LoadLandMask through Coastlines.MaskDirection, which proves Unity's
    /// cube face orientation matches the bake.
    /// </summary>
    public class CoastlineMaskTests
    {
        // lat, lon, expected sign (+1 land, -1 sea), minimum |distance| in degrees
        static readonly double[,] Probes =
        {
            { -25.0, 134.0, +1, 5 },     // central Australia
            { 72.0, -40.0, +1, 2 },      // Greenland ice sheet
            { 30.0, -40.0, -1, 5 },      // mid-Atlantic
            { 10.0, -140.0, -1, 5 },     // mid-Pacific
            { -48.88, -123.39, -1, 22 }, // Point Nemo, about 24 degrees from land
            { -89.9, 0.0, +1, 4 },       // South Pole; the Ross Sea grounding line is near 85 S (ice shelves are not land)
            { 89.9, 0.0, -1, 5 },        // North Pole
            { -25.0, -134.0, -1, 1 },    // Australia with longitude mirrored: Pacific
            { 25.0, 134.0, -1, 1 },      // Australia with latitude mirrored: Pacific
            { 72.0, 40.0, -1, 1 },       // Greenland with longitude mirrored: Barents Sea
            { 0.5, 45.0, -1, 0.5 },      // off Somalia, on the +X/+Z face seam (lon 45)
            { 40.0, 45.0, +1, 1 },       // Caucasus, near the +Y face edge
        };

        static byte[] raw;
        static int n;

        static float CpuSample(double lat, double lon)
        {
            if (raw == null)
            {
                var asset = Resources.Load<TextAsset>("Desk/LandMask50m");
                raw = asset.bytes;
                n = BitConverter.ToInt32(raw, 8);
            }
            Vector3 d = Coastlines.MaskDirection(lat, lon);
            float ax = Mathf.Abs(d.x), ay = Mathf.Abs(d.y), az = Mathf.Abs(d.z);
            int face; float sc, tc, ma;
            if (ax >= ay && ax >= az) { face = d.x > 0 ? 0 : 1; ma = ax; sc = d.x > 0 ? -d.z : d.z; tc = -d.y; }
            else if (ay >= az) { face = d.y > 0 ? 2 : 3; ma = ay; sc = d.x; tc = d.y > 0 ? d.z : -d.z; }
            else { face = d.z > 0 ? 4 : 5; ma = az; sc = d.z > 0 ? d.x : -d.x; tc = -d.y; }
            int col = Mathf.Clamp((int)((sc / ma + 1) * 0.5f * n), 0, n - 1);
            int row = Mathf.Clamp((int)((tc / ma + 1) * 0.5f * n), 0, n - 1);
            int o = 16 + ((face * n + row) * n + col) * 2;
            return Mathf.HalfToFloat((ushort)(raw[o] | raw[o + 1] << 8));
        }

        [Test]
        public void BakedMaskMatchesGeography()
        {
            for (int i = 0; i < Probes.GetLength(0); i++)
            {
                float v = CpuSample(Probes[i, 0], Probes[i, 1]);
                Assert.AreEqual(Probes[i, 2], Math.Sign(v), $"probe {i} ({Probes[i, 0]}, {Probes[i, 1]}) = {v}");
                Assert.That(Math.Abs(v), Is.GreaterThanOrEqualTo(Probes[i, 3]), $"probe {i} distance");
            }
        }

        const string ProbeShader = @"Shader ""Hidden/LandfallTests/LandMaskProbe"" {
  SubShader { Pass { ZTest Always Cull Off ZWrite Off
    CGPROGRAM
    #pragma vertex vert
    #pragma fragment frag
    #include ""UnityCG.cginc""
    samplerCUBE _Mask; float4 _Dirs[16]; float _Count; float _Lod;
    struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; };
    v2f vert(appdata_img v) { v2f o; o.pos = UnityObjectToClipPos(v.vertex); o.uv = v.texcoord; return o; }
    float4 frag(v2f i) : SV_Target { int k = min((int)(i.uv.x * _Count), 15); return texCUBElod(_Mask, float4(_Dirs[k].xyz, _Lod)).rrrr; }
    ENDCG } } }";

        static float[] GpuSample(float lod)
        {
            int count = Probes.GetLength(0);
            var dirs = new Vector4[16];
            for (int i = 0; i < count; i++) dirs[i] = Coastlines.MaskDirection(Probes[i, 0], Probes[i, 1]);
            var shader = ShaderUtil.CreateShaderAsset(ProbeShader);
            var mat = new Material(shader);
            mat.SetTexture("_Mask", Coastlines.LoadLandMask());
            mat.SetVectorArray("_Dirs", dirs);
            mat.SetFloat("_Count", count);
            mat.SetFloat("_Lod", lod);
            var rt = RenderTexture.GetTemporary(count, 1, 0, RenderTextureFormat.RFloat, RenderTextureReadWrite.Linear);
            var readback = new Texture2D(count, 1, TextureFormat.RFloat, false, true);
            try
            {
                Graphics.Blit(null, rt, mat);
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                readback.ReadPixels(new Rect(0, 0, count, 1), 0, 0);
                RenderTexture.active = prev;
                var result = new float[count];
                for (int i = 0; i < count; i++) result[i] = readback.GetPixel(i, 0).r;
                return result;
            }
            finally
            {
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(readback);
                UnityEngine.Object.DestroyImmediate(mat);
                UnityEngine.Object.DestroyImmediate(shader);
            }
        }

        [Test]
        public void GpuCubemapSamplesMatchBake()
        {
            var cube = Coastlines.LoadLandMask();
            Assert.AreSame(cube, Coastlines.LoadLandMask(), "cached");
            Assert.AreEqual(TextureFormat.RHalf, cube.format);
            Assert.That(cube.mipmapCount, Is.GreaterThan(5));
            float[] gpu = GpuSample(0);
            for (int i = 0; i < gpu.Length; i++)
            {
                float cpu = CpuSample(Probes[i, 0], Probes[i, 1]);
                Assert.AreEqual(cpu, gpu[i], 0.25f, $"probe {i} ({Probes[i, 0]}, {Probes[i, 1]})");
            }
            // Mip 5 (32 px faces) still separates the big land and sea probes: mipmaps were generated.
            float[] coarse = GpuSample(5);
            for (int i = 0; i < 5; i++)
                Assert.AreEqual(Probes[i, 2], Math.Sign(coarse[i]), $"probe {i} at mip 5 = {coarse[i]}");
        }
    }
}
