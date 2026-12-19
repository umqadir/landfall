using System;
using UnityEngine;

namespace Landfall.Play
{
    public static partial class Coastlines
    {
        /// <summary>Edge length in texels of each land mask cube face.</summary>
        public static int LandMaskFaceSize { get; private set; }

        static Cubemap landMask;

        /// <summary>
        /// Cached signed-distance land mask baked from Natural Earth 1:50m land polygons (LandMask50m.bytes).
        /// <para>Encoding: RHalf (16-bit float, linear), trilinear, mipmapped, 1024 per face. The red channel is the
        /// great-circle distance in degrees from the sample direction to the nearest coast: positive over land,
        /// negative over sea, zero on the coast (1 unit = 1 degree = 60 nautical miles; range about -25.5 .. +22.3).
        /// Half precision keeps the value within about 0.0005 degree near the coast, coarser far from it. Bilinear
        /// filtering reconstructs a smooth zero contour, e.g. <c>saturate(0.5 + d / fwidth(d))</c> or
        /// <c>smoothstep(-w, w, d)</c> for the land tint; the crisp coast comes from the polylines.</para>
        /// <para>Direction: sample with <c>texCUBE(mask, float3(e.x, e.z, e.y))</c> where e is the earth-fixed unit
        /// vector (cos lat cos lon, cos lat sin lon, sin lat). That is <see cref="EarthToMaskDirection(Vector3)"/>:
        /// north pole = +Y, longitude 0 on the equator = +X, 90 E = +Z. A globe mesh built with that object frame
        /// (Y to the north pole, X through 0 E, Z through 90 E) can sample with its object-space normal directly.
        /// The direction need not be normalised.</para>
        /// The texture is not CPU-readable after load (saves about 16 MB). Main thread only.
        /// </summary>
        public static Cubemap LoadLandMask()
        {
            if (landMask != null) return landMask;
            var asset = Resources.Load<TextAsset>("Desk/LandMask50m");
            if (asset == null) throw new InvalidOperationException("Coastlines: Resources/Desk/LandMask50m.bytes not found");
            var data = asset.GetData<byte>();
            int n = ReadLandMaskHeader(data.Length, i => data[i]);
            var cube = new Cubemap(n, TextureFormat.RHalf, true)
            {
                name = "LandMask50m",
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp,
                anisoLevel = 1,
                hideFlags = HideFlags.DontSave,
            };
            for (int f = 0; f < 6; f++)
                cube.SetPixelData(data, 0, (CubemapFace)f, LandMaskHeaderBytes + f * n * n * 2);
            cube.Apply(true, true);
            Resources.UnloadAsset(asset);
            LandMaskFaceSize = n;
            return landMask = cube;
        }

        /// <summary>Earth-fixed vector (x to 0 N 0 E, y to 0 N 90 E, z to the north pole) to land mask cube direction: (x, z, y).</summary>
        public static Vector3 EarthToMaskDirection(Vector3 earth) => new Vector3(earth.x, earth.z, earth.y);

        /// <summary>Land mask cube direction (unit length) for a latitude and east-positive longitude in degrees.</summary>
        public static Vector3 MaskDirection(double latDeg, double lonDeg)
        {
            double la = latDeg * Math.PI / 180, lo = lonDeg * Math.PI / 180;
            return EarthToMaskDirection(new Vector3((float)(Math.Cos(la) * Math.Cos(lo)), (float)(Math.Cos(la) * Math.Sin(lo)), (float)Math.Sin(la)));
        }

        internal const int LandMaskHeaderBytes = 16;

        /// <summary>Validates the "LFLM" header (version 1, format 1 = RHalf) and returns the face size.</summary>
        internal static int ReadLandMaskHeader(int length, Func<int, byte> at)
        {
            int Int(int o) => at(o) | at(o + 1) << 8 | at(o + 2) << 16 | at(o + 3) << 24;
            if (length < LandMaskHeaderBytes || at(0) != 'L' || at(1) != 'F' || at(2) != 'L' || at(3) != 'M' || Int(4) != 1 || Int(12) != 1)
                throw new InvalidOperationException("Coastlines: LandMask50m has an unknown format");
            int n = Int(8);
            if (length != LandMaskHeaderBytes + 6 * n * n * 2) throw new InvalidOperationException("Coastlines: LandMask50m is truncated or corrupt");
            return n;
        }
    }
}
