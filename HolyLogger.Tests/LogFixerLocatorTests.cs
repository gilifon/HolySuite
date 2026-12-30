namespace HolyLogger.Tests
{
    // AA00JJ is what is written when no locator was given; the Log Fixer must not check it as a place.
    public static class LogFixerLocatorTests
    {
        [Test] public static void AA00_means_no_locator()
        {
            Check.True(LogVerifierWindow.IsNoLocator("AA00JJ"), "AA00JJ");
            Check.True(LogVerifierWindow.IsNoLocator(" aa00aa"), "aa00aa");
            Check.True(LogVerifierWindow.IsNoLocator("AA00"), "AA00");
        }

        static bool Fits(string country, string grid)
        {
            double km, allowed;
            Check.True(LogVerifierWindow.TryCheckLocator(country, grid, out km, out allowed), country + " " + grid + " is checked");
            return km <= allowed;
        }

        // 4Z1TL, 2026-12-29: IW9ELR in Palermo, 9H4JX with the 4-sign JM76.
        [Test] public static void Good_locators_in_Sicily_and_Malta_fit()
        {
            foreach (string grid in new[] { "JM68PD", "JM68", "JM77", "JM76", "JN61", "JN45" }) Check.True(Fits("Italy", grid), "Italy " + grid);
            foreach (string grid in new[] { "JM75", "JM76", "JM75FV", "JM76DA" }) Check.True(Fits("Malta", grid), "Malta " + grid);
        }

        [Test] public static void Wrong_locators_are_still_found()
        {
            foreach (string grid in new[] { "KM72", "JO62", "JN18", "KM18", "JM76HX99", "IO91" })
                Check.True(!Fits("Malta", grid), "Malta " + grid);
            foreach (string grid in new[] { "KM72", "JO62", "JN18", "KM18", "IO91WM" }) Check.True(!Fits("Italy", grid), "Italy " + grid);
            Check.True(!Fits("Israel", "JM76"), "Israel JM76"); Check.True(Fits("Israel", "KM72"), "Israel KM72");
        }

        [Test] public static void Only_a_short_locator_counts_as_a_whole_square()
        {
            double km, allowed;
            LogVerifierWindow.TryCheckLocator("Malta", "JM76LL", out km, out allowed);   // the middle of JM76
            Check.True(km > allowed, "six signs are a place, not a big square: " + km);
            Check.True(!LogVerifierWindow.TryCheckLocator("Malta", "XX", out km, out allowed), "not a locator");
        }

        [Test] public static void A_real_locator_is_still_checked()
        {
            Check.True(!LogVerifierWindow.IsNoLocator("KM72"), "KM72");
            Check.True(!LogVerifierWindow.IsNoLocator("JJ00AA"), "JJ00AA");
            Check.True(!LogVerifierWindow.IsNoLocator("AA01JJ"), "AA01JJ");
            Check.True(!LogVerifierWindow.IsNoLocator(""), "empty");
            Check.True(!LogVerifierWindow.IsNoLocator(null), "null");
        }
    }
}
