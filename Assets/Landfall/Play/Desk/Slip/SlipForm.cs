using System.Collections.Generic;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The printed form of a sight slip, in millimetres on the paper: x to the right, y away from the reader, origin
    /// at the front-left corner. Landscape, three stages left to right (sextant, air and body, almanac), each ending in
    /// a ruled sum on a shared results line (Ha, Ho, Hc), and under Ho and Hc the line of position (intercept, Zn).
    /// Sizes are set for legibility on a Quest 3 at about 0.8 m: value figures 7.9 mm tall, labels 5.5 mm, both condensed
    /// on the paper so that, foreshortened by the ~30° view, they read with ordinary proportions.
    /// </summary>
    internal static class SlipForm
    {
        public const float Width = 152f, Depth = 74f;

        // Type. TextMeshPro 3D: em (mm) = fontSize × 0.1 in a millimetre-scaled parent. LiberationSans figures are
        // 0.688 em tall and all 0.556 em wide (tabular), so values never shift when a figure changes.
        public const float ValueEm = 11.5f, LabelEm = 8.0f;
        public const float ValueCondense = 0.70f, LabelCondense = 0.75f;

        public const float BandWidth = 3f;
        public const float HeaderBaseline = 62.8f;
        public const float HeaderRuleY = 60.3f;
        public const float RowsTop = 59.5f, RowPitch = 11.4f;
        public const float BaselineAboveCellBottom = 2.4f;
        public const float RuleAboveCellBottom = 1.4f;

        public const float BodyX = 4.8f, TimeRight = Width - 3.0f;
        // Limb mark: a disc of LimbRadius, LimbGap after the body name, at mid figure height; its bar just beyond it.
        public const float LimbRadius = 2.1f, LimbGap = 2.6f, LimbCentreY = HeaderBaseline + 3.9f;
        public const float SuffixGap = 1.8f;

        // Corner curl (front-left, over the empty cell under Ha).
        public const float CurlReachX = 26f, CurlReachY = 14f, CurlLift = 2.6f;

        static readonly float[] s_ColumnX = { BandWidth, 47.5f, 91.5f, Width - 1.2f };
        static readonly float[] s_LabelX = { 4.8f, 49.4f, 93.4f };

        public readonly struct Cell
        {
            public readonly SlipRowKind Kind;
            public readonly int Column, Row;
            public readonly string Label;
            public readonly float ValueRight;
            public readonly bool HasSuffix;

            public Cell(SlipRowKind kind, int column, int row, string label, float valueRight, bool hasSuffix = false)
            {
                Kind = kind; Column = column; Row = row; Label = label; ValueRight = valueRight; HasSuffix = hasSuffix;
            }

            public float LabelX => s_LabelX[Column];
            public float SuffixX => ValueRight + SuffixGap;
            public float Bottom => RowsTop - (Row + 1) * RowPitch;
            public float Top => Bottom + RowPitch;
            public float Baseline => Bottom + BaselineAboveCellBottom;
            /// <summary>The cell as a rectangle (x0, y0, x1, y1), mm: the touch target and the highlight.</summary>
            public Vector4 Rect => new Vector4(s_ColumnX[Column], Bottom, s_ColumnX[Column + 1], Top);
        }

        /// <summary>Indexed by (int)SlipRowKind. Row 0 is the first line under the header.</summary>
        public static readonly Cell[] Cells =
        {
            new Cell(SlipRowKind.Hs, 0, 0, "Hs", 45.4f),
            new Cell(SlipRowKind.IndexError, 0, 1, "IC", 45.4f),
            new Cell(SlipRowKind.Dip, 0, 2, "Dip", 45.4f),
            new Cell(SlipRowKind.Ha, 0, 3, "Ha", 45.4f),
            new Cell(SlipRowKind.Refraction, 1, 0, "R", 89.4f),
            new Cell(SlipRowKind.SemiDiameter, 1, 1, "SD", 89.4f),
            new Cell(SlipRowKind.Parallax, 1, 2, "PA", 89.4f),
            new Cell(SlipRowKind.Ho, 1, 3, "Ho", 89.4f),
            new Cell(SlipRowKind.Gha, 2, 0, "GHA", 141.4f),
            new Cell(SlipRowKind.Dec, 2, 1, "Dec", 141.4f, true),
            new Cell(SlipRowKind.Lha, 2, 2, "LHA", 141.4f),
            new Cell(SlipRowKind.Hc, 2, 3, "Hc", 141.4f),
            new Cell(SlipRowKind.Zn, 2, 4, "Zn", 141.4f),
            new Cell(SlipRowKind.Intercept, 1, 4, "Int", 82.6f, true),
        };

        public const int RowKindCount = 14;

        /// <summary>The header's body-name target (x0, y0, x1, y1), mm.</summary>
        public static readonly Vector4 BodyRect = new Vector4(BandWidth, HeaderRuleY, 100f, Depth);

        /// <summary>Lift of the paper above the table at (x, y) mm, for the corner curl.</summary>
        public static float Lift(float x, float y)
        {
            float t = Mathf.Clamp01(1f - x / CurlReachX - y / CurlReachY);
            return CurlLift * t * t;
        }

        /// <summary>Gradient of <see cref="Lift"/>.</summary>
        public static Vector2 LiftGradient(float x, float y)
        {
            float t = 1f - x / CurlReachX - y / CurlReachY;
            if (t <= 0f) return Vector2.zero;
            float k = 2f * CurlLift * t;
            return new Vector2(-k / CurlReachX, -k / CurlReachY);
        }

        /// <summary>
        /// The printed rules for a slip with or without the SD and PA lines, as rectangles (mm) and ink strength.
        /// A light hairline under every value; a solid rule under the last correction of each stage (the sum line);
        /// a double rule under Ho and Hc leading to the line of position; a rule under the header; column dividers.
        /// </summary>
        public static void BuildRules(bool showSd, bool showPa, List<Vector4> rects, List<float> ink)
        {
            rects.Clear();
            ink.Clear();
            void Add(float x0, float y0, float x1, float y1, float k) { rects.Add(new Vector4(x0, y0, x1, y1)); ink.Add(k); }
            void HLine(float x0, float x1, float y, float thickness, float k) => Add(x0, y - 0.5f * thickness, x1, y + 0.5f * thickness, k);

            HLine(BandWidth + 1.2f, Width - 1.8f, HeaderRuleY, 0.30f, 1f);

            float rowsBottom = RowsTop - 5 * RowPitch;
            for (int c = 1; c <= 2; c++)
                Add(s_ColumnX[c] - 0.11f, rowsBottom + 0.6f, s_ColumnX[c] + 0.11f, RowsTop - 0.4f, 0.85f);

            foreach (var cell in Cells)
            {
                bool shown = cell.Kind == SlipRowKind.SemiDiameter ? showSd : cell.Kind != SlipRowKind.Parallax || showPa;
                float x0 = cell.LabelX - 0.6f;
                float x1 = s_ColumnX[cell.Column + 1] - 1.6f;
                float y = cell.Bottom + RuleAboveCellBottom;
                if (cell.Row == 2)
                {
                    // Last correction of the stage: the sum line is printed whether or not the line is used.
                    HLine(x0, x1, y, 0.42f, 1f);
                }
                else if (cell.Row == 3 && cell.Column > 0)
                {
                    // Ho and Hc: double rule, then the line of position below.
                    HLine(x0, x1, y + 0.35f, 0.20f, 1f);
                    HLine(x0, x1, y - 0.45f, 0.20f, 1f);
                }
                else if (shown)
                {
                    HLine(x0, x1, y, 0.16f, 0.55f);
                }
            }
        }
    }
}
