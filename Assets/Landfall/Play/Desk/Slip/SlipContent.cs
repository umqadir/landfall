using Landfall.Core;
using UnityEngine;

namespace Landfall.Play
{
    /// <summary>A line of the sight slip, in the order the working is done.</summary>
    public enum SlipRowKind
    {
        /// <summary>Sextant altitude as read.</summary>
        Hs,
        /// <summary>Index correction, printed "IC" with the sign that is applied (−IE).</summary>
        IndexError,
        /// <summary>Dip correction (negative).</summary>
        Dip,
        /// <summary>Apparent altitude: Hs + IC + Dip.</summary>
        Ha,
        /// <summary>Refraction correction, printed "R" (negative above the horizon).</summary>
        Refraction,
        /// <summary>Semi-diameter correction (Sun and Moon; + lower limb, − upper limb).</summary>
        SemiDiameter,
        /// <summary>Parallax in altitude, printed "PA" (Sun, Moon, Venus, Mars).</summary>
        Parallax,
        /// <summary>Observed altitude: Ha + R + PA + SD.</summary>
        Ho,
        /// <summary>Greenwich hour angle of the body.</summary>
        Gha,
        /// <summary>Declination of the body.</summary>
        Dec,
        /// <summary>Local hour angle at the assumed position.</summary>
        Lha,
        /// <summary>Calculated altitude at the assumed position.</summary>
        Hc,
        /// <summary>True azimuth of the body from the assumed position.</summary>
        Zn,
        /// <summary>Intercept Ho − Hc, nautical miles toward (T) or away (A).</summary>
        Intercept,
    }

    /// <summary>
    /// What one slip shows. Every value is a plain string already formatted by the caller (through
    /// <see cref="DeskFormat"/> and <see cref="SlipFormat"/>); null means "not known yet" and leaves the printed label
    /// over an empty rule. A trailing " N", " S", " T" or " A" is set in a hanging column so values stay aligned.
    /// </summary>
    public struct SlipContent
    {
        /// <summary>Body name for the header, e.g. "Vega"; touching it raises <see cref="SightSlips.BodyTouched"/>.</summary>
        public string Body;
        /// <summary>Limb observed (Sun and Moon), pencilled beside the body name as a disc with a bar under it (lower) or
        /// over it (upper); touching it raises <see cref="SightSlips.LimbTouched"/>. Center: no mark.</summary>
        public Limb Limb;
        /// <summary>Chronometer time of the sight, e.g. "21:14:07".</summary>
        public string Time;
        /// <summary>The sight's index colour (the same colour marks its circle on the globe and the sheet).</summary>
        public Color Colour;

        public string Hs, IndexError, Dip, Ha, Refraction, SemiDiameter, Parallax, Ho, Gha, Dec, Lha, Hc, Zn, Intercept;

        /// <summary>Print the SD line (Sun and Moon).</summary>
        public bool ShowSemiDiameter;
        /// <summary>Print the PA line (Sun, Moon, Venus, Mars).</summary>
        public bool ShowParallax;

        /// <summary>The value of one row.</summary>
        public readonly string Get(SlipRowKind kind)
        {
            switch (kind)
            {
                case SlipRowKind.Hs: return Hs;
                case SlipRowKind.IndexError: return IndexError;
                case SlipRowKind.Dip: return Dip;
                case SlipRowKind.Ha: return Ha;
                case SlipRowKind.Refraction: return Refraction;
                case SlipRowKind.SemiDiameter: return SemiDiameter;
                case SlipRowKind.Parallax: return Parallax;
                case SlipRowKind.Ho: return Ho;
                case SlipRowKind.Gha: return Gha;
                case SlipRowKind.Dec: return Dec;
                case SlipRowKind.Lha: return Lha;
                case SlipRowKind.Hc: return Hc;
                case SlipRowKind.Zn: return Zn;
                case SlipRowKind.Intercept: return Intercept;
                default: return null;
            }
        }

        /// <summary>Sets the value of one row.</summary>
        public void Set(SlipRowKind kind, string value)
        {
            switch (kind)
            {
                case SlipRowKind.Hs: Hs = value; break;
                case SlipRowKind.IndexError: IndexError = value; break;
                case SlipRowKind.Dip: Dip = value; break;
                case SlipRowKind.Ha: Ha = value; break;
                case SlipRowKind.Refraction: Refraction = value; break;
                case SlipRowKind.SemiDiameter: SemiDiameter = value; break;
                case SlipRowKind.Parallax: Parallax = value; break;
                case SlipRowKind.Ho: Ho = value; break;
                case SlipRowKind.Gha: Gha = value; break;
                case SlipRowKind.Dec: Dec = value; break;
                case SlipRowKind.Lha: Lha = value; break;
                case SlipRowKind.Hc: Hc = value; break;
                case SlipRowKind.Zn: Zn = value; break;
                case SlipRowKind.Intercept: Intercept = value; break;
            }
        }

        /// <summary>Whether a row is printed on this slip (SD and PA only when asked for).</summary>
        public readonly bool Shows(SlipRowKind kind) =>
            kind == SlipRowKind.SemiDiameter ? ShowSemiDiameter : kind != SlipRowKind.Parallax || ShowParallax;
    }
}
