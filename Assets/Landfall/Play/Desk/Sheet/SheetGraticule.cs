using System;
using System.Collections.Generic;
using System.Globalization;
using Landfall.Core;
using TMPro;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>
    /// The printed graticule of the sheet: meridians and parallels at a step that adapts continuously to the scale
    /// (30°, 10°, 5°, 1°, 30′, 10′, 5′, 1′), each line's strength a smooth function of its spacing on the paper so
    /// levels cross-fade and nothing pops; graded ticks in the scale band where each line meets the border (at the
    /// fine end every minute of latitude, i.e. every nautical mile); margin labels; and the scale bar.
    /// </summary>
    static class SheetGraticule
    {
        /// <summary>Steps in arcminutes, coarse to fine. Every step divides 180°, so a meridian's partner across the pole has the same rank.</summary>
        static readonly int[] s_StepsArcmin = { 1800, 600, 300, 60, 30, 10, 5, 1 };

        public static readonly Color Ink = new Color(0.20f, 0.24f, 0.29f);          // printed slate ink (sRGB)
        public static readonly Color LabelInk = new Color(0.17f, 0.20f, 0.25f);

        const int EdgeSamples = 160;

        // Interior line strength, tick strength and length, label visibility, as functions of a level's spacing on the paper.
        static float LineAlpha(double sp) => Smooth(0.020, 0.042, sp);
        static float TickAlpha(double sp) => Smooth(0.0011, 0.0026, sp);
        static float TickLength(double sp, float band) => band * (0.26f + 0.74f * Smooth(0.004, 0.05, sp));
        // A margin label is about 5.6 cap heights long ("40°05′N"); it shows once its line's spacing leaves room for it.
        static float LabelAlpha(double sp, float cap) => Smooth(1.35 * 5.6 * cap, 1.5 * 5.6 * cap, sp);

        public struct Bounds { public double LatMin, LatMax, LonMin, LonMax; public bool PoleInView; }

        static readonly List<double> s_Pos = new List<double>();
        static readonly List<long> s_Val = new List<long>();
        static double[] s_Xs = new double[256], s_Ys = new double[256];

        /// <summary>Draws graticule lines, border ticks and margin labels; returns the lat/lon box in view.</summary>
        public static Bounds Build(in SheetProjection.View v, Vector2 mapHalf, float band, SheetInkMesh ink, SheetLabels labels, float labelCap)
        {
            Color inkLin = Ink.linear;
            double S = v.MetresPerRadian;
            double cosLat = Math.Max(Math.Cos(v.CentreLatDeg * Angles.DegToRad), 0.02);
            double SpacingLat(int stepAm) => stepAm / 60.0 * Angles.DegToRad * S;
            double SpacingLon(int stepAm) => SpacingLat(stepAm) * cosLat;

            Bounds b = ViewBounds(v, mapHalf);
            double diag = Math.Sqrt(mapHalf.x * mapHalf.x + mapHalf.y * mapHalf.y) + 0.002;

            // Interior lines.
            int latStep = FinestStep(SpacingLat, LineAlpha, 0.004f);
            int lonStep = FinestStep(SpacingLon, LineAlpha, 0.004f);
            if (latStep > 0)
            {
                long a0 = (long)Math.Ceiling(b.LatMin * 60.0 / latStep), a1 = (long)Math.Floor(b.LatMax * 60.0 / latStep);
                for (long j = a0; j <= a1 && j - a0 < 400; j++)
                {
                    long am = j * latStep;
                    if (Math.Abs(am) >= 90 * 60) continue;
                    double sp = SpacingLat(Rank(am));
                    float alpha = LineAlpha(sp);
                    var c = SheetProjection.Circle(v, new Vec3d(0, 0, 1), 90.0 - am / 60.0);
                    DrawCurve(c, diag, ink, LineHalfWidth(sp), inkLin, alpha * 0.62f);
                }
            }
            if (lonStep > 0)
            {
                double lo = b.PoleInView ? -90.0 : b.LonMin, hi = b.PoleInView ? 90.0 : b.LonMax;
                long a0 = (long)Math.Ceiling(lo * 60.0 / lonStep), a1 = (long)Math.Floor(hi * 60.0 / lonStep);
                if (b.PoleInView) a1 = a0 + (180 * 60 / lonStep) - 1;
                var seen = new HashSet<long>();
                for (long j = a0; j <= a1 && j - a0 < 400; j++)
                {
                    long am = j * lonStep;
                    long key = ((am % 10800) + 10800) % 10800;   // a meridian and its partner across the pole are one great circle
                    if (!seen.Add(key)) continue;
                    double sp = SpacingLon(Rank(am));
                    float alpha = LineAlpha(sp);
                    double lon = am / 60.0;
                    var axis = new Vec3d(-Math.Sin(lon * Angles.DegToRad), Math.Cos(lon * Angles.DegToRad), 0.0);
                    var c = SheetProjection.Circle(v, axis, 90.0);
                    DrawCurve(c, diag, ink, LineHalfWidth(sp), inkLin, alpha * 0.62f);
                }
            }

            // Border ticks and labels: meridians on the top and bottom edges, parallels on the left and right.
            int tickLon = FinestStep(SpacingLon, TickAlpha, 0.01f);
            int tickLat = FinestStep(SpacingLat, TickAlpha, 0.01f);
            for (int side = 0; side < 4; side++)
            {
                bool horizontal = side < 2;            // top, bottom
                double sign = side % 2 == 0 ? 1.0 : -1.0;
                int step = horizontal ? tickLon : tickLat;
                if (step <= 0) continue;
                EdgeCrossings(v, mapHalf, horizontal, sign, step);
                double edge = horizontal ? mapHalf.y : mapHalf.x;
                for (int n = 0; n < s_Pos.Count; n++)
                {
                    long am = s_Val[n];
                    double sp = horizontal ? SpacingLon(Rank(am)) : SpacingLat(Rank(am));
                    float ta = TickAlpha(sp);
                    float len = TickLength(sp, band);
                    double along = s_Pos[n];
                    if (horizontal) ink.Segment(along, sign * edge, along, sign * (edge + len), 0.00008f, inkLin, ta * 0.95f, false);
                    else ink.Segment(sign * edge, along, sign * (edge + len), along, 0.00008f, inkLin, ta * 0.95f, false);

                    // Labels need room along the edge where they actually fall (meridians converge toward a pole).
                    double room = double.MaxValue;
                    int rank = Rank(am);
                    for (int j = 0; j < s_Pos.Count; j++)
                        if (j != n && s_Val[j] % rank == 0) room = Math.Min(room, Math.Abs(s_Pos[j] - along));
                    float la = Math.Min(LabelAlpha(sp, labelCap), LabelAlpha(room, labelCap));
                    if (la <= 0.01f) continue;
                    double limit = (horizontal ? mapHalf.x : mapHalf.y) - (horizontal ? 0.004 : 0.012);
                    if (Math.Abs(along) > limit) continue;
                    double off = edge + band + 0.0018 + labelCap * 0.5;
                    if (horizontal)
                        labels.Add(FormatLon(am), along, sign * off, labelCap, LabelInk, la, TextAlignmentOptions.Center, SheetLabels.Turn.None, FontStyles.Bold);
                    else
                        labels.Add(FormatLat(am), sign * off, along, labelCap, LabelInk, la, TextAlignmentOptions.Center, SheetLabels.Turn.Left, FontStyles.Bold);
                }
            }
            return b;
        }

        /// <summary>A scale bar of a round number of nautical miles in the lower-left corner of the map, true at its own position.</summary>
        public static void ScaleBar(in SheetProjection.View v, Vector2 mapHalf, SheetInkMesh ink, SheetLabels labels, float labelCap)
        {
            double x0 = -mapHalf.x + 0.008, y0 = -mapHalf.y + 0.009;
            // Local scale of the stereographic projection grows as sec²(θ/2) away from the centre.
            double mx = x0 + 0.03, my = y0;
            double u2 = (mx * mx + my * my) / (v.MetresPerRadian * v.MetresPerRadian);
            double metresPerNm = v.MetresPerNm * (1.0 + u2 / 4.0);
            double target = 0.07 / metresPerNm, value = 0;
            double pow = Math.Pow(10, Math.Floor(Math.Log10(target)));
            foreach (double f in new[] { 1.0, 2.0, 5.0, 10.0 }) if (f * pow <= target) value = f * pow;
            double len = value * metresPerNm;
            int digit = (int)Math.Round(value / Math.Pow(10, Math.Floor(Math.Log10(value) + 1e-9)));
            int parts = digit == 2 ? 4 : 5;
            Color inkLin = Ink.linear;
            const float h = 0.0007f;
            for (int i = 0; i < parts; i += 2)
                ink.Segment(x0 + len * i / parts, y0, x0 + len * (i + 1) / parts, y0, h, inkLin, 0.9f, false);
            ink.Segment(x0, y0 + h, x0 + len, y0 + h, 0.00007f, inkLin, 0.95f, false);
            ink.Segment(x0, y0 - h, x0 + len, y0 - h, 0.00007f, inkLin, 0.95f, false);
            for (int i = 0; i <= parts; i++)
            {
                double x = x0 + len * i / parts;
                ink.Segment(x, y0 - h, x, y0 + h + (i == 0 || i == parts ? 0.0012 : 0.0), 0.00007f, inkLin, 0.95f, false);
            }
            string num = value.ToString(value < 1 ? "0.0" : "0", CultureInfo.InvariantCulture);
            labels.Add("0", x0, y0 + h + 0.0016 + labelCap * 0.5, labelCap, LabelInk, 1f, TextAlignmentOptions.Center);
            labels.Add(num + " nm", x0 + len, y0 + h + 0.0016 + labelCap * 0.5, labelCap, LabelInk, 1f, TextAlignmentOptions.Center);
        }

        /// <summary>Tessellates the visible part of a curve into the ink mesh (clipped to the map by the shader).</summary>
        public static void DrawCurve(in SheetCurve c, double radius, SheetInkMesh ink, float halfWidth, Color linearInk, float alpha)
        {
            if (alpha <= 0.002f) return;
            double half = SheetProjection.VisibleHalfRange(c, radius);
            if (half < 0) return;
            double k = Math.Abs(c.K);
            double step = k > 0 ? Math.Min(Math.Sqrt(1.6e-5 / k), 0.03) : 0.03;   // sagitta ≤ 2 µm
            int n = Math.Min(Math.Max((int)Math.Ceiling(2 * half / step), 1), 4000) + 1;
            if (s_Xs.Length < n) { s_Xs = new double[n * 2]; s_Ys = new double[n * 2]; }
            for (int i = 0; i < n; i++)
                SheetProjection.PointAt(c, -half + 2 * half * i / (n - 1), out s_Xs[i], out s_Ys[i]);
            ink.Polyline(s_Xs, s_Ys, n, halfWidth, linearInk, alpha, true);
        }

        static float LineHalfWidth(double sp) => 0.00007f + 0.00005f * Smooth(0.07, 0.2, sp);

        static int FinestStep(Func<int, double> spacing, Func<double, float> alpha, float min)
        {
            int best = 0;
            foreach (int s in s_StepsArcmin) if (alpha(spacing(s)) > min) best = s;
            return best;
        }

        /// <summary>Coarsest step dividing a value in arcminutes.</summary>
        static int Rank(long am)
        {
            foreach (int s in s_StepsArcmin) if (am % s == 0) return s;
            return 1;
        }

        static float Smooth(double a, double b, double x)
        {
            double t = Math.Max(0.0, Math.Min(1.0, (x - a) / (b - a)));
            return (float)(t * t * (3 - 2 * t));
        }

        /// <summary>Latitude/longitude box of the map (longitudes unwrapped about the centre), from its boundary.</summary>
        public static Bounds ViewBounds(in SheetProjection.View v, Vector2 mapHalf)
        {
            var b = new Bounds { LatMin = 90, LatMax = -90, LonMin = 1e9, LonMax = -1e9 };
            double prev = 0; bool first = true;
            const int n = 64;
            for (int i = 0; i < 4 * n; i++)
            {
                int e = i / n; double f = (i % n) / (double)n;
                double x, y;
                switch (e)
                {
                    case 0: x = -mapHalf.x + 2 * mapHalf.x * f; y = mapHalf.y; break;
                    case 1: x = mapHalf.x; y = mapHalf.y - 2 * mapHalf.y * f; break;
                    case 2: x = mapHalf.x - 2 * mapHalf.x * f; y = -mapHalf.y; break;
                    default: x = -mapHalf.x; y = -mapHalf.y + 2 * mapHalf.y * f; break;
                }
                SheetProjection.Inverse(v, x, y, out double lat, out double lon);
                double rel = Angles.Norm180(lon - v.CentreLonDeg);
                if (!first) { while (rel - prev > 180) rel -= 360; while (rel - prev < -180) rel += 360; }
                first = false; prev = rel;
                b.LatMin = Math.Min(b.LatMin, lat); b.LatMax = Math.Max(b.LatMax, lat);
                b.LonMin = Math.Min(b.LonMin, v.CentreLonDeg + rel); b.LonMax = Math.Max(b.LonMax, v.CentreLonDeg + rel);
            }
            foreach (double pole in new[] { 90.0, -90.0 })
            {
                if (SheetProjection.Forward(v, pole, 0, out double px, out double py) && Math.Abs(px) <= mapHalf.x && Math.Abs(py) <= mapHalf.y)
                {
                    b.PoleInView = true;
                    if (pole > 0) b.LatMax = 90; else b.LatMin = -90;
                }
            }
            if (b.PoleInView || b.LonMax - b.LonMin >= 360) { b.LonMin = v.CentreLonDeg - 180; b.LonMax = v.CentreLonDeg + 180; b.PoleInView = true; }
            return b;
        }

        // Positions along one edge of the map where lines of the given step cross it, with their values in arcminutes.
        static void EdgeCrossings(in SheetProjection.View v, Vector2 mapHalf, bool horizontal, double sign, int stepAm)
        {
            s_Pos.Clear(); s_Val.Clear();
            double extent = horizontal ? mapHalf.x : mapHalf.y;
            double fixedC = sign * (horizontal ? mapHalf.y : mapHalf.x);
            double lonC = v.CentreLonDeg;
            double prevVal = 0, prevPos = 0;
            for (int i = 0; i <= EdgeSamples; i++)
            {
                double pos = -extent + 2 * extent * i / EdgeSamples;
                double val = EdgeValue(v, horizontal, fixedC, pos, lonC, i == 0 ? (double?)null : prevVal);
                if (i > 0)
                {
                    double lo = Math.Min(prevVal, val), hi = Math.Max(prevVal, val);
                    if (hi - lo < 90 * 60)
                    {
                        long j0 = (long)Math.Ceiling(lo / stepAm), j1 = (long)Math.Floor(hi / stepAm);
                        for (long j = j0; j <= j1; j++)
                        {
                            double target = j * stepAm;
                            if (target == val && i < EdgeSamples) continue;   // counted by the next interval
                            double a = prevPos, fa = prevVal - target, c = pos, fc = val - target;
                            double x = fc != fa ? a - fa * (c - a) / (fc - fa) : a;
                            for (int it = 0; it < 3; it++)   // secant refinement
                            {
                                double fx = EdgeValue(v, horizontal, fixedC, x, lonC, target) - target;
                                if (Math.Abs(fx) < 1e-9) break;
                                if (Math.Sign(fx) == Math.Sign(fa)) { a = x; fa = fx; } else { c = x; fc = fx; }
                                x = fc != fa ? a - fa * (c - a) / (fc - fa) : x;
                            }
                            long am = (long)j * stepAm;
                            if (!horizontal) { s_Pos.Add(x); s_Val.Add(am); }
                            else
                            {
                                // Normalise the longitude to (-180°, 180°] for the label, keep the rank.
                                long norm = ((am + 10800) % 21600 + 21600) % 21600 - 10800;
                                if (norm == -10800) norm = 10800;
                                s_Pos.Add(x); s_Val.Add(norm);
                            }
                        }
                    }
                }
                prevVal = val; prevPos = pos;
            }
        }

        // Longitude (unwrapped near a reference) or latitude in arcminutes at a point of an edge.
        static double EdgeValue(in SheetProjection.View v, bool horizontal, double fixedC, double pos, double lonC, double? near)
        {
            double x = horizontal ? pos : fixedC, y = horizontal ? fixedC : pos;
            SheetProjection.Inverse(v, x, y, out double lat, out double lon);
            if (!horizontal) return lat * 60.0;
            double val = (lonC + Angles.Norm180(lon - lonC)) * 60.0;
            if (near.HasValue)
            {
                while (val - near.Value > 10800) val -= 21600;
                while (val - near.Value < -10800) val += 21600;
            }
            return val;
        }

        /// <summary>Latitude label: 41°N, 41°20′N, 0°.</summary>
        public static string FormatLat(long am)
        {
            if (am == 0) return "0°";
            long a = Math.Abs(am);
            return DegMin(a) + (am > 0 ? "N" : "S");
        }

        /// <summary>Longitude label: 40°W, 40°20′W, 0°, 180°.</summary>
        public static string FormatLon(long am)
        {
            if (am == 0 || Math.Abs(am) == 10800) return DegMin(Math.Abs(am));
            return DegMin(Math.Abs(am)) + (am > 0 ? "E" : "W");
        }

        static string DegMin(long a)
        {
            long d = a / 60, m = a % 60;
            return m == 0
                ? d.ToString(CultureInfo.InvariantCulture) + "°"
                : d.ToString(CultureInfo.InvariantCulture) + "°" + m.ToString("00", CultureInfo.InvariantCulture) + "′";
        }
    }
}
