namespace Landfall.Core
{
    public sealed partial class DailyPage
    {
        /// <summary>
        /// Instant of the star list, as a fraction of a day after this page's 0h UT: 12h UT. The Almanac prints one list
        /// of star SHA and Dec per three-day page without stating its instant. Treating this day as the middle day of a
        /// page (as the fixture dates the printed pages, and as the planets' mean v and d here are taken over 72 h from
        /// 0h of the previous day), 12h UT is the middle of the page. Against the 342 printed daily-page star values in
        /// Bowditch's excerpts it gives 326 exact and 16 off by 0.1′; 0h UT of the middle day, the instant StarPlaceTests
        /// compares at, gives 320 and 22 (DailyPageStarsTests.Summary).
        /// </summary>
        public const double StarListDayFraction = 0.5;

        /// <summary>Fills StarSha/StarDec (exact apparent place of date) and their Almanac-rounded display values.</summary>
        partial void FillStars()
        {
            StarEpoch epoch = StarEpoch.At(Ut0 + StarListDayFraction);
            for (int i = 0; i < StarCount; i++)
            {
                Almanac.Star(i, in epoch, out double sha, out double dec);
                StarSha[i] = sha;
                StarDec[i] = dec;
                StarShaDisplay[i] = AlmanacRounding.Gha(sha);
                StarDecDisplay[i] = AlmanacRounding.Dec(dec);
            }
        }
    }
}
