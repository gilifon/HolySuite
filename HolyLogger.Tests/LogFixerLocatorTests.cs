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

        // The "?" of a row speaks of the row's own problem (E79D of 4Z1TL: 3.573 logged as 10M).
        [Test] public static void The_question_mark_explains_its_own_row()
        {
            string s = LogVerifierWindow.WhyText(new LogVerifierWindow.Finding { Qso = new HolyParser.QSO { DXCall = "E79D", Band = "10M", Freq = "3.573" },
                Problem = "Band does not match the frequency", Current = "10M  (3.573)", Suggested = "80M", NewValue = "80M", Fixable = true });
            Check.True(s.Contains("The log says 10M, but 3.573 MHz is in the 80M band."), s);
            s = LogVerifierWindow.WhyText(new LogVerifierWindow.Finding { Qso = new HolyParser.QSO(), Problem = LogVerifierWindow.FrequencyOutside,
                Current = "24.000", Suggested = "Check by hand \u2014 it is outside 12M", Evidence = "the log" });
            Check.True(s.Contains("In the log: 24.000") && s.Contains("Note: It is outside 12M"), s);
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

        // His own six, 2026-12-31: Tasmania and the north of Serbia were missing in the old map.
        [Test] public static void Every_part_of_a_country_is_in_it()
        {
            foreach (string s in new[] { "Australia QE38LP", "Serbia JN95PM", "Denmark JO75IC", "Italy JM65HM", "Ukraine KN74BX", "European Russia KN74BX",
                "European Russia LN04BO", "Greece KM18", "Crete KM25NH", "Dodecanese KM46TD", "New Zealand RF80", "Asiatic Turkey KM69KW", "Asiatic Russia QN16IW",
                "Hawaii BL11BH", "Alaska BP51BE", "Canada GN37PN", "Spain IN80DK", "Balearic Islands JM19HN", "Canary Islands IL18TC", "Fiji RH91", "Fiji AH02",
                "Willis Island QH43XR", "Market Reef JP90NH", "Vatican City JN61FV", "Gibraltar IM76HD", "Israel KM72LS", "Israel KL79LN", "Republic of Kosovo KN02NQ" })
            {
                int i = s.LastIndexOf(' ');
                Check.True(Fits(s.Substring(0, i), s.Substring(i + 1)), s);
            }
        }

        [Test] public static void Every_entity_has_an_area()
        {
            int n = 0;
            foreach (string line in DXCCManager.EntityResolver.GetEmbeddedCtyDat().Split('\n'))
            {
                if (line.Length == 0 || char.IsWhiteSpace(line[0]) || line.Split(':').Length < 8) continue;
                string name = line.Split(':')[0].Trim();
                n++; Check.True(DXCCManager.CountryBoundaryService.HasBoundary(name), name);
            }
            Check.True(n > 330, n + " entities");
            foreach (string other in new[] { "DENMARK", "UNITED STATES OF AMERICA", "Turkey", "Cape Verde", "FEDERAL REPUBLIC OF GERMANY" })
                Check.True(DXCCManager.CountryBoundaryService.HasBoundary(other), other);
        }

        // A square with the border in it is good for both; deeper inside it is good for one.
        [Test] public static void A_locator_on_a_border_is_good_for_both_neighbours()
        {
            Check.True(Fits("France", "JN38VN") && Fits("Fed. Rep. of Germany", "JN38VN"), "Strasbourg and Kehl");
            Check.True(Fits("Israel", "KM72") && Fits("Jordan", "KM72") && Fits("Palestine", "KM72"), "a 4-sign square of three");
            Check.True(!Fits("France", "JN48LR") && !Fits("Fed. Rep. of Germany", "JN18EU"), "Karlsruhe is not in France, Paris not in Germany");
            Check.True(Fits("Lesotho", "KG30RQ") && !Fits("South Africa", "KG40CK"), "Lesotho is not South Africa");
        }

        [Test] public static void Only_a_short_locator_counts_as_a_whole_square()
        {
            double km, allowed;
            LogVerifierWindow.TryCheckLocator("Malta", "JM76LL", out km, out allowed);   // the middle of JM76
            Check.True(km > allowed, "six signs are a place, not a big square: " + km);
            Check.True(!LogVerifierWindow.TryCheckLocator("Malta", "XX", out km, out allowed), "not a locator");
        }

        // US0LW of 4Z1TL, and the four of 4X1ZQ (2026-12-29).
        [Test] public static void The_wrong_sign_is_named()
        {
            Check.Equal("The 4th sign is the letter O. It must be a number.", LogVerifierWindow.LocatorFault("KO8O"));
            Check.Equal("The 2nd sign is the number 1. It must be a letter.", LogVerifierWindow.LocatorFault("K104IO"));
            Check.Equal("It has 5 signs. A locator has 4, 6, 8 or 10.", LogVerifierWindow.LocatorFault("JO3GK"));
            Check.Equal("It has 7 signs. A locator has 4, 6, 8 or 10.", LogVerifierWindow.LocatorFault("VARIOUS"));
            Check.Equal("The 1st sign is the letter Z. It must be a letter from A to R.", LogVerifierWindow.LocatorFault("ZO80"));
            Check.Equal("The 5th sign is the letter Y. It must be a letter from A to X.", LogVerifierWindow.LocatorFault("ko80ya"));
            Check.Equal("The 3rd sign is \"-\". It must be a number.", LogVerifierWindow.LocatorFault("KO-80A"));
        }

        [Test] public static void Only_a_mixed_up_sign_in_the_right_country_is_repaired()
        {
            Check.Equal("KO80", LogVerifierWindow.RepairedLocator("KO8O", "Ukraine"));
            Check.Equal("KO80CE", LogVerifierWindow.RepairedLocator(" k08oce", "Ukraine"));
            Check.True(LogVerifierWindow.RepairedLocator("KO8O", "Portugal") == null, "another country");
            Check.True(LogVerifierWindow.RepairedLocator("KO8O", "No such place") == null, "a country that cannot be checked");
            foreach (string bad in new[] { "JO3GK", "VARIOUS", "KN7BW", "ZO80", "", null })
                Check.True(LogVerifierWindow.RepairedLocator(bad, "Ukraine") == null, bad + " cannot be guessed");
        }

        // 4U1ITU of 4Z1TL: 24.000001 MHz on 12M (2026-12-29). The range is told, no frequency is offered.
        [Test] public static void A_frequency_outside_its_band_shows_the_range()
        {
            Check.Equal("It is outside 12M. 12M is 24.890 to 24.990", LogVerifierWindow.OutsideBandText("12m"));
            Check.Equal("It is on no ham band", LogVerifierWindow.OutsideBandText(""));
        }

        [Test] public static void A_typed_frequency_must_be_in_a_ham_band()
        {
            string band;
            Check.Equal("24.905000", LogVerifierWindow.TypedFrequency(" 24.905 ", out band)); Check.Equal("12M", band);
            Check.Equal("24.905000", LogVerifierWindow.TypedFrequency("24,905", out band));
            Check.Equal("24.905000", LogVerifierWindow.TypedFrequency("24905", out band)); Check.Equal("12M", band);
            Check.Equal("14.074000", LogVerifierWindow.TypedFrequency("14.074", out band)); Check.Equal("20M", band);
            foreach (string bad in new[] { "24", "24.000001", "abc", "", null, "-7", "24.9.1" })
                Check.True(LogVerifierWindow.TypedFrequency(bad, out band) == null, bad + " is on no ham band");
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
