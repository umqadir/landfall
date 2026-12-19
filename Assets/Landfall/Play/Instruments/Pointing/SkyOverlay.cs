using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// Drawing helpers for marks that belong to the sky (star names, the pole marker, a daily circle). They are placed
    /// <see cref="Distance"/> metres from the head along a sky direction, where the eyes' 6 cm baseline gives under
    /// 0.0004 degrees of disparity, so both eyes fuse them with the stars; sizes are given as angles. Hand lines use
    /// the same unlit material.
    /// </summary>
    internal static class SkyOverlay
    {
        /// <summary>Distance of sky marks from the head, metres (inside the head camera's 5000 m far plane).</summary>
        public const float Distance = 1000f;

        /// <summary>Resources path of the project's unlit, alpha-blended vertex-colour shader (Shaders/Instruments/Resources).</summary>
        const string LineShader = "Instruments/OverlayLine";

        static Material s_Line;

        public static Material LineMaterial
        {
            get
            {
                if (s_Line != null) return s_Line;
                var shader = Resources.Load<Shader>(LineShader);
                if (shader == null) Debug.LogError($"SkyOverlay: shader Resources/{LineShader} not found.");
                s_Line = new Material(shader) { name = "Sky overlay line" };
                return s_Line;
            }
        }

        /// <summary>World point at sky distance along <paramref name="direction"/> as seen from <paramref name="head"/>.</summary>
        public static Vector3 At(Vector3 head, Vector3 direction) => head + direction.normalized * Distance;

        /// <summary>World size at sky distance of an angle in degrees.</summary>
        public static float Size(float degrees) => Distance * Mathf.Tan(degrees * Mathf.Deg2Rad);

        /// <summary>A world-space, camera-facing line with no shadows and the overlay material.</summary>
        public static LineRenderer CreateLine(Transform parent, string name, int points, bool loop = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = LineMaterial;
            line.useWorldSpace = true;
            line.loop = loop;
            line.positionCount = points;
            line.numCapVertices = 0;
            line.numCornerVertices = 0;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            line.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            line.enabled = false;
            return line;
        }

        /// <summary>Colour with alpha fading linearly from <paramref name="a0"/> to <paramref name="a1"/> along the line.</summary>
        public static void SetFade(LineRenderer line, Color color, float a0, float a1)
        {
            line.startColor = new Color(color.r, color.g, color.b, a0);
            line.endColor = new Color(color.r, color.g, color.b, a1);
        }
    }
}
