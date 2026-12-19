using UnityEngine;

namespace Landfall.Sky
{
    /// <summary>
    /// The catalog stars (World.Stars, one mesh, four vertices per star) and the planets Venus, Mars, Jupiter and
    /// Saturn as point sources (a second four-quad mesh driven by uniforms), both drawn by LandfallSky/Stars.
    /// Star directions are uploaded only when World.StarsVersion changes; the shader rotates them by
    /// _SkyEquatorToWorld, refracts, sizes and shades them (see Stars.shader). Nothing is allocated per frame.
    /// </summary>
    sealed class StarRenderer : ISkyPart
    {
        static readonly int PlanetModeId = Shader.PropertyToID("_PlanetMode");
        static readonly int PlanetDirId = Shader.PropertyToID("_SkyPlanetDir");
        static readonly int PlanetMagId = Shader.PropertyToID("_SkyPlanetMag");

        SkyRoot m_Root;
        Mesh m_StarMesh, m_PlanetMesh;
        MeshRenderer m_Stars, m_Planets;
        Material m_PlanetMaterial;
        Vector3[] m_Scratch;
        int m_Version = int.MinValue;
        readonly Vector4[] m_PlanetDir = new Vector4[4];
        readonly Vector4[] m_PlanetMag = new Vector4[4];

        public void Install(SkyRoot root)
        {
            m_Root = root;
            var shader = SkyLayout.LoadShader("Stars");
            if (shader == null) return;

            var field = root.World.Stars;
            m_StarMesh = StarMeshBuilder.BuildCatalog(field.Magnitudes, field.ColorBV);
            m_Scratch = new Vector3[4 * field.Count];
            var starMat = new Material(shader) { name = "Stars", renderQueue = SkyLayout.StarsQueue };
            starMat.SetFloat(PlanetModeId, 0f);
            m_Stars = root.CreateRenderer("Stars", m_StarMesh, starMat);

            m_PlanetMesh = StarMeshBuilder.BuildPlanets();
            m_PlanetMaterial = new Material(shader) { name = "Planets", renderQueue = SkyLayout.StarsQueue };
            m_PlanetMaterial.SetFloat(PlanetModeId, 1f);
            m_PlanetMaterial.SetVectorArray(PlanetDirId, m_PlanetDir);
            m_PlanetMaterial.SetVectorArray(PlanetMagId, m_PlanetMag);
            m_Planets = root.CreateRenderer("Planets", m_PlanetMesh, m_PlanetMaterial);
        }

        public void Apply(in SkyInputs inputs)
        {
            if (m_Stars == null) return;

            var world = m_Root.World;
            if (world.StarsVersion != m_Version)
            {
                StarMeshBuilder.WriteDirections(m_StarMesh, world.Stars.DirectionsOfDate, m_Scratch);
                m_Version = world.StarsVersion;
            }
            m_Stars.enabled = inputs.StarsPresent;

            bool any = false;
            any |= SetPlanet(0, in inputs.Venus);
            any |= SetPlanet(1, in inputs.Mars);
            any |= SetPlanet(2, in inputs.Jupiter);
            any |= SetPlanet(3, in inputs.Saturn);
            m_Planets.enabled = any;
            if (any)
            {
                m_PlanetMaterial.SetVectorArray(PlanetDirId, m_PlanetDir);
                m_PlanetMaterial.SetVectorArray(PlanetMagId, m_PlanetMag);
            }
        }

        // xyz = true (unrefracted) topocentric world direction, w = semi-diameter (rad); mag x = V, y = 1 when present.
        bool SetPlanet(int i, in BodyInput b)
        {
            m_PlanetDir[i] = new Vector4(b.DirTrue.x, b.DirTrue.y, b.DirTrue.z, b.SdRad);
            m_PlanetMag[i] = new Vector4(b.Magnitude, b.Present ? 1f : 0f, 0f, 0f);
            return b.Present;
        }
    }
}
