using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The six inks that identify a sight everywhere on the desk: its circle on the globe and the sheet, its slip.
    /// Chosen to read both as ink on warm paper and as a thin line on glass, and to stay distinct from each other
    /// and from graphite. sRGB colours.
    /// </summary>
    public static class DeskPalette
    {
        /// <summary>Number of inks.</summary>
        public const int Count = 6;

        static readonly Color[] s_Inks =
        {
            new Color(0.72f, 0.14f, 0.12f), // vermilion
            new Color(0.10f, 0.32f, 0.66f), // prussian blue
            new Color(0.12f, 0.48f, 0.26f), // viridian
            new Color(0.56f, 0.20f, 0.56f), // violet
            new Color(0.78f, 0.46f, 0.05f), // ochre
            new Color(0.04f, 0.50f, 0.55f), // teal
        };

        /// <summary>Ink for a colour index (wraps around; negative indices count from the end).</summary>
        public static Color Ink(int index) => s_Inks[((index % Count) + Count) % Count];
    }
}
