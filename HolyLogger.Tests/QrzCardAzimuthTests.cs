namespace HolyLogger.Tests
{
    // THE AZIMUTH ON THE QRZ CARD OF THE DECODERS (his request, 2026-12-14).
    public static class QrzCardAzimuthTests
    {
        static string At(string home, string grid, string call, string found = null)
        {
            return QrzCallsignWindow.AzimuthText(home, grid, call, found ?? call);
        }

        [Test] public static void It_points_at_the_station_s_grid()
        {
            int expected = (int)System.Math.Round(HolyParser.MaidenheadLocator.Azimuth("KM72OR", "FM05GW"));
            Check.True(expected > 305 && expected < 325, "North Carolina from Israel is north-west, not " + expected);
            Check.Equal(expected + "°", At("KM72OR", "FM05gw", "W3KHG"), "W3KHG");
        }

        [Test] public static void Without_a_grid_it_says_about()
        {
            string middle = At("KM72OR", "", "LY2PX");
            Check.True(middle != null && middle.StartsWith("About "), "no grid: " + middle);
            Check.Equal(middle, At("KM72OR", "AA00JJ", "LY2PX"), "AA00 is no place");
            string abroad = At("KM72OR", "JO31AA", "3B8/DL1ABC", "DL1ABC");
            Check.True(abroad != null && abroad.StartsWith("About 1"), "Mauritius is south, not Germany: " + abroad);
        }

        [Test] public static void Nothing_is_said_without_my_locator()
        {
            Check.Equal(null, At("", "KO15KG", "LY2PX"), "no locator");
            Check.Equal(null, At("KM", "KO15KG", "LY2PX"), "half a locator");
        }
    }
}
