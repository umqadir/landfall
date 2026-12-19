using UnityEngine;

namespace Landfall.Sky
{
    /// <summary>One body as the renderers need it. Direction is topocentric and UNREFRACTED; shaders refract.</summary>
    struct BodyInput
    {
        public bool Present;                 // false: not drawn
        public Vector3 DirTrue;              // world, unit
        public float SdRad;                  // angular semi-diameter
        public float Magnitude;
        public float IlluminatedFraction;    // 0..1 (Moon and planets)
        public float AltTrueDeg => Mathf.Atan2(DirTrue.y, new Vector2(DirTrue.x, DirTrue.z).magnitude) * Mathf.Rad2Deg;
    }

    /// <summary>Everything the sky renderers read for one frame. Filled by an ISkyInputSource, completed by
    /// SkyExposure.Resolve, published to shaders by SkyGlobals.Push and handed to every ISkyPart.</summary>
    struct SkyInputs
    {
        public BodyInput Sun, Moon, Venus, Mars, Jupiter, Saturn;
        public bool StarsPresent;            // false: no star rotation available, stars are not drawn
        public Matrix4x4 EquatorToWorld;     // rotation, Core equator-of-date frame -> world
        public float DipRad;                 // sea horizon is at apparent altitude -dip
        public float HeightOfEyeM;
        public float SeaLevelY;              // world y of the sea surface
        public float RefractionF;            // Core RefractionFactor(T, P) x World.RefractionScale
        public float Exposure;               // display = SkyTone(cd/m2 x Exposure); NaN = let SkyExposure choose
        public float LimitingMagnitude;      // naked eye, zenith (Core Visibility)
        public float HorizonContrast;        // 0..1 (Core Visibility)
        public float TimeSec;                // animation clock (twinkle, waves), real seconds

        public BodyInput Body(int navBody)
        {
            switch (navBody)
            {
                case 0: return Sun; case 1: return Moon; case 2: return Venus;
                case 3: return Mars; case 4: return Jupiter; default: return Saturn;
            }
        }

        /// <summary>Unit vector from a body's centre toward the Sun as its sphere must be lit to show the right
        /// phase and orientation from here: phase angle i from the illuminated fraction k = (1 + cos i)/2, tilted
        /// toward the Sun's place in the sky (the bright limb always faces the Sun along the great circle).</summary>
        public Vector3 LightDirection(in BodyInput body)
        {
            float cosI = Mathf.Clamp(2f * body.IlluminatedFraction - 1f, -1f, 1f);
            float sinI = Mathf.Sqrt(1f - cosI * cosI);
            Vector3 toward = Sun.DirTrue - Vector3.Dot(Sun.DirTrue, body.DirTrue) * body.DirTrue;
            toward = toward.sqrMagnitude > 1e-12f ? toward.normalized : Vector3.up;
            return -body.DirTrue * cosI + toward * sinI;
        }
    }

    interface ISkyInputSource
    {
        SkyInputs Read();
    }

    /// <summary>A renderer under SkyRoot. Install once; Apply every frame in LateUpdate after the globals are pushed.</summary>
    interface ISkyPart
    {
        void Install(SkyRoot root);
        void Apply(in SkyInputs inputs);
    }

    /// <summary>Per-camera optics, pushed as _SkyCam just before that camera renders.</summary>
    struct SkyCameraParams
    {
        public float PathGain;          // light gain of the optical path (shades, mirror); 1 for the eye
        public float StarMagOffset;     // added to every point source's magnitude; negative = brighter
        public bool IsScope;
        public float MinStarFootprintPx;

        public static readonly SkyCameraParams NakedEye = new SkyCameraParams
            { PathGain = 1f, StarMagOffset = 0f, IsScope = false, MinStarFootprintPx = 2.2f };
    }

    static class SkyLayout
    {
        /// <summary>Everything at infinity (background, stars, bodies) is on this layer and nothing else is;
        /// scope cameras render only it.</summary>
        public const int Layer = 28;
        public const int LayerMask = 1 << Layer;

        // Draw order: opaques (boat, instruments) first; background fills what is left at the far plane; bodies
        // and stars add light on top (Blend OneMinusDstColor One, see SkyTone), depth-tested and not
        // depth-written; transparent glass (3000+) comes after.
        public const int BackgroundQueue = 2500;
        public const int BodiesQueue = 2600;
        public const int StarsQueue = 2610;

        public const string ShaderResources = "LandfallSky/";   // Assets/Landfall/Shaders/Sky/Resources/LandfallSky

        public static Bounds Everywhere => new Bounds(Vector3.zero, Vector3.one * 2e6f);

        public static Shader LoadShader(string name)
        {
            var s = Resources.Load<Shader>(ShaderResources + name);
            if (s == null) Debug.LogError("Sky: shader Resources/" + ShaderResources + name + " is missing.");
            return s;
        }
    }
}
