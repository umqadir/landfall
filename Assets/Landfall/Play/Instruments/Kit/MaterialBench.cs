using System.Collections.Generic;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// TEST FIXTURE (debug key kit.bench=1): every shared instrument material on a sphere, a bevelled cylinder, a
    /// turned knurled knob and a bevelled plate, laid out on a board at the chart-table position, each group labelled
    /// with a TextMeshPro label made from code. For judging the shader in screenshots; never part of the product.
    /// The sphere and plate meshes carry no vertex colours (they must render un-occluded); the knob carries baked
    /// occlusion in its knurl grooves.
    /// </summary>
    public static class MaterialBench
    {
        public const string RootName = "Material Bench (test fixture)";
        public const float TableTopY = 0.92f;

        /// <summary>Board-relative group positions: 7 columns, 3 rows; x across the table, z away from the player.</summary>
        public const float ColumnPitch = 0.16f;
        public const float RowPitch = 0.15f;
        public static readonly Vector3 BoardCentre = new Vector3(0f, TableTopY, 0.60f);

        // Row 0 (front, nearest the player) to row 2 (back).
        static readonly string[][] s_Rows =
        {
            new[] { InstrumentMaterials.Rope, InstrumentMaterials.Canvas, InstrumentMaterials.Felt, InstrumentMaterials.Glass, InstrumentMaterials.GlassShade, InstrumentMaterials.Mirror, InstrumentMaterials.LampRed },
            new[] { InstrumentMaterials.Wood, InstrumentMaterials.Teak, InstrumentMaterials.Caulk, InstrumentMaterials.Paint, InstrumentMaterials.DialWhite, InstrumentMaterials.Paper, InstrumentMaterials.Rubber },
            new[] { InstrumentMaterials.Brass, InstrumentMaterials.BrassDark, InstrumentMaterials.Silver, InstrumentMaterials.Steel, InstrumentMaterials.Enamel },
        };

        /// <summary>Centre of a material's group on the board top, in BoatRoot space (for close-up shots).</summary>
        public static bool TryGetGroupCentre(string material, out Vector3 boatPosition)
        {
            for (int row = 0; row < s_Rows.Length; row++)
            for (int col = 0; col < s_Rows[row].Length; col++)
                if (s_Rows[row][col] == material)
                {
                    boatPosition = BoardCentre + GroupOffset(row, col, s_Rows[row].Length);
                    return true;
                }
            boatPosition = default;
            return false;
        }

        static Vector3 GroupOffset(int row, int col, int count) =>
            new Vector3((col - (count - 1) * 0.5f) * ColumnPitch, 0f, (row - 1) * RowPitch);

        public static GameObject Build(Transform boatRoot)
        {
            var root = new GameObject(RootName);
            root.transform.SetParent(boatRoot, false);

            var sphere = KitMeshes.WithoutColors(KitMeshes.Sphere(0.018f));
            var cylinder = KitMeshes.Lathe(KitMeshes.CylinderProfile(0.015f, 0.04f, 0.0015f), 64, name: "Bench cylinder");
            var knob = Knob();
            var plate = KitMeshes.WithoutColors(KitMeshes.RoundedBox(new Vector3(0.07f, 0.006f, 0.045f), 0.0018f, 4, "Bench plate"));
            var board = KitMeshes.RoundedBox(new Vector3(1.2f, 0.024f, 0.5f), 0.004f, 3, "Bench board");

            var boardR = KitMeshes.CreateRenderer("Board (Wood)", root.transform, board, InstrumentMaterials.Get(InstrumentMaterials.Wood));
            boardR.transform.localPosition = BoardCentre + new Vector3(0f, -0.012f, 0f);

            for (int row = 0; row < s_Rows.Length; row++)
            for (int col = 0; col < s_Rows[row].Length; col++)
            {
                var name = s_Rows[row][col];
                var mat = InstrumentMaterials.Get(name);
                var g = new GameObject(name);
                g.transform.SetParent(root.transform, false);
                g.transform.localPosition = BoardCentre + GroupOffset(row, col, s_Rows[row].Length);
                Place(KitMeshes.CreateRenderer("Sphere", g.transform, sphere, mat), new Vector3(-0.045f, 0.018f, 0.025f), Quaternion.identity);
                Place(KitMeshes.CreateRenderer("Cylinder", g.transform, cylinder, mat), new Vector3(0.0f, 0f, 0.03f), Quaternion.identity);
                Place(KitMeshes.CreateRenderer("Knob", g.transform, knob, mat), new Vector3(0.045f, 0f, 0.025f), Quaternion.identity);
                // Plate leaning towards the player at 35 degrees on a small block.
                Place(KitMeshes.CreateRenderer("Plate", g.transform, plate, mat), new Vector3(0f, 0.016f, -0.025f), Quaternion.Euler(-35f, 0f, 0f));
                var label = KitText.CreateLabel(g.transform, name, 0.007f, new Color(0.92f, 0.88f, 0.78f), name: "Label", lit: true);
                label.transform.localPosition = new Vector3(0f, 0.0006f, -0.062f);
                label.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            }
            return root;
        }

        static void Place(Component c, Vector3 localPosition, Quaternion localRotation) =>
            c.transform.SetLocalPositionAndRotation(localPosition, localRotation);

        // A turned knob: flanged base, knurled body (36 ridges, occlusion baked in the grooves), domed top.
        static Mesh Knob()
        {
            var p = new List<Vector2> { new Vector2(0f, 0f), new Vector2(0.0165f, 0f) };
            p.AddRange(KitMeshes.Arc(new Vector2(0.0165f, 0.0012f), new Vector2(0.0165f, 0f), new Vector2(0.0177f, 0.0012f), 3));
            p.Add(new Vector2(0.0177f, 0.0045f));
            p.AddRange(KitMeshes.Arc(new Vector2(0.0165f, 0.0045f), new Vector2(0.0177f, 0.0045f), new Vector2(0.0165f, 0.0057f), 3));
            p.Add(new Vector2(0.0146f, 0.0062f));
            for (int i = 0; i <= 12; i++) p.Add(new Vector2(0.0146f, Mathf.Lerp(0.0072f, 0.0205f, i / 12f)));
            p.AddRange(KitMeshes.Arc(new Vector2(0.0131f, 0.0205f), new Vector2(0.0146f, 0.0205f), new Vector2(0.0131f, 0.022f), 3));
            for (int i = 1; i <= 8; i++)
            {
                float a = i / 8f * Mathf.PI * 0.5f;
                p.Add(new Vector2(0.0131f * Mathf.Cos(a), 0.022f + 0.004f * Mathf.Sin(a)));
            }
            p[p.Count - 1] = new Vector2(0f, 0.026f);
            const int ridges = 36;
            float Knurl(float angle, float y)
            {
                if (y < 0.0074f || y > 0.0203f) return 0f;
                float c = 0.5f + 0.5f * Mathf.Cos(angle * ridges);
                return c * c;
            }
            return KitMeshes.Lathe(p, ridges * 6,
                radiusScale: (a, y) => 1f - 0.055f * (1f - Knurl(a, y)) * (y >= 0.0074f && y <= 0.0203f ? 1f : 0f),
                ao: (a, y) => y < 0.0016f ? 0.55f : (y >= 0.0074f && y <= 0.0203f ? 0.62f + 0.38f * Knurl(a, y) : 1f),
                name: "Bench knob");
        }
    }
}
