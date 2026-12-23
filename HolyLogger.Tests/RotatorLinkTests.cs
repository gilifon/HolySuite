namespace HolyLogger.Tests
{
    // WHAT IS TAKEN FOR A DIRECTION (2026-12-23): a controller that knows only azimuth.
    public static class RotatorLinkTests
    {
        static double? Azimuth(string answer)
        {
            double a;
            return RotatorLink.TryAzimuthOnly(answer, out a) ? a : (double?)null;
        }

        [Test] public static void Azimuth_only_answers_are_read()
        {
            Check.True(Azimuth("+0123\r\n\n\n") == 123, "GS-232A");
            Check.True(Azimuth("+0123\r") == 123, "GS-232A, return only");
            Check.True(Azimuth("AZ=007\r\n") == 7, "GS-232B");
            Check.True(Azimuth("+0123+0045\r\n") == 123, "with elevation");
            Check.True(Azimuth("\r\n+0359\r\n") == 359, "after an empty line");
            Check.True(Azimuth("+0400\r\n") == 40, "past north");
        }

        [Test] public static void Nothing_else_is_a_direction()
        {
            foreach (string s in new[] { null, "", "\n", "?>\r\n", "RPRT -5\n", "+01234\r\n", "+0999\r\n", "FA00014250000;", "EL=012" })
                Check.True(Azimuth(s) == null, "not a direction: " + s);
        }
    }
}
