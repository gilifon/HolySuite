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
