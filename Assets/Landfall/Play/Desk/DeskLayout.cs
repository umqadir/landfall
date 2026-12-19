using UnityEngine;

namespace Landfall.Play
{
    /// <summary>Desk footprint in BoatRoot space. Metres.</summary>
    public static class DeskLayout
    {
        public const float TableTopY = 0.92f;
        public const float TableMinX = -0.60f, TableMaxX = 0.60f, TableMinZ = 0.35f, TableMaxZ = 0.85f;

        public static readonly Vector3 GlobeCentre = new Vector3(-0.36f, 1.14f, 0.60f);
        public const float GlobeDiameter = 0.32f;

        // Contract centre is z = 0.56; moved back 6 cm so the sight slips fit in front of it, behind the fiddle.
        public static readonly Vector3 SheetCentre = new Vector3(0.04f, TableTopY, 0.62f);
        public const float SheetWidth = 0.44f, SheetDepth = 0.34f;

        // Sight slips lie flat along the front edge, just behind the front fiddle (z 0.351 to 0.367), in front of the sheet.
        public const float SlipMinX = -0.19f, SlipMaxX = 0.27f, SlipMinZ = 0.376f, SlipMaxZ = 0.450f;
    }
}
