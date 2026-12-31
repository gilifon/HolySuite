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

        static HolyParser.QSO Q(string call, string country, string grid, string date)
        {
            return new HolyParser.QSO { DXCall = call, Country = country, DXLocator = grid, Date = date, Time = "120000" };
        }

        static LogVerifierWindow.Finding Wrong(HolyParser.QSO q)
        {
            return new LogVerifierWindow.Finding { Qso = q, Problem = "DX Locator does not match the entity", Suggested = "Check by hand \u2014 far away" };
        }

        // He asked, 2026-12-31: why does the Log Fixer not propose what the locator shall be?
        [Test] public static void The_right_locator_comes_from_the_log_first_nearest_in_time()
        {
            var bad = Q("CN3A", "Morocco", "PL08OP", "20170325");
            var log = new[] { bad, Q("CN3A", "Morocco", "IM52", "20081027"), Q("cn3a", "MOROCCO", "IM61ap", "20180101"), Q("CN3A", "Morocco", "JO22AA", "20170326"),
                              Q("CN3A", "Spain", "IM76", "20170325"), Q("EY7AD", "Tajikistan", "MM58CX", "20170325") };
            var f = Wrong(bad);
            string own = LogVerifierWindow.FromOwnLog(bad, LogVerifierWindow.GoodLocators(log, new[] { f }));
            Check.Equal("IM61AP", own);
            LogVerifierWindow.SettleLocator(f, own, LogVerifierWindow.LookupAnswer.Answered, "IM63");
            Check.True(f.Fixable && !f.ClearsLocator, "offered"); Check.Equal("IM61AP", f.NewValue); Check.Equal("DXLocator", f.Field);
        }

        [Test] public static void Then_the_lookup_and_only_then_Fix_deletes()
        {
            var ask = LogVerifierWindow.LookupAnswer.Answered;
            var f = Wrong(Q("OH3GD", "Finland", "JJ00XA", "20261218"));
            LogVerifierWindow.SettleLocator(f, null, LogVerifierWindow.LookupAnswer.NotAsked, null);
            Check.False(f.Fixable, "nobody was asked yet");
            LogVerifierWindow.SettleLocator(f, null, ask, "kp10wd");
            Check.True(f.Fixable && !f.ClearsLocator, "looked up"); Check.Equal("KP10WD", f.NewValue);

            foreach (string home in new[] { "JO41GX", "", null, "AA00JJ" })     // its home in Germany, or nothing
            {
                f = Wrong(Q("EA6/DK5ON", "Balearic Islands", "JO41gx", "20180727"));
                LogVerifierWindow.SettleLocator(f, null, ask, home, "DK5ON");
                Check.True(f.Fixable && f.ClearsLocator && f.NewValue == "", "deleted: " + home);
            }
            Check.True(LogVerifierWindow.WhyText(f).Contains("Fix by deleting") && LogVerifierWindow.ClearNote(f).StartsWith("Fix by deleting only the locator: "), LogVerifierWindow.WhyText(f));

// What the station itself wrote counts: KL7YK lives in Texas. The same as the log is not a problem.
            foreach (string page in new[] { "EM11", "em11db", "EM11XX", "FN20" })
            {
                f = Wrong(Q("KL7YK", "Alaska", "EM11db", "20180807"));
                LogVerifierWindow.SettleLocator(f, null, ask, page, "KL7YK");
                if (page == "FN20") Check.True(!f.SameOnInternet && f.Fixable && f.NewValue == "FN20" && !f.ClearsLocator, "another one is proposed");
                else Check.True(f.SameOnInternet && !f.Fixable, "the same: " + page);
            }
        }

        [Test] public static void Nothing_is_deleted_when_the_lookup_did_not_answer()
        {
            foreach (var a in new[] { LogVerifierWindow.LookupAnswer.NoAnswer, LogVerifierWindow.LookupAnswer.Refused })
            {
                var f = Wrong(Q("OH3GD", "Finland", "JJ00XA", "20261218"));
                LogVerifierWindow.SettleLocator(f, null, a, null); LogVerifierWindow.SettleLocator(f, null, a, null);
                Check.True(!f.Fixable && !f.ClearsLocator && f.Field == null, a.ToString());
                Check.Equal(2, f.Suggested.Split(new[] { "Check " }, System.StringSplitOptions.None).Length - (a == LogVerifierWindow.LookupAnswer.NoAnswer ? 2 : 1), "said once: " + f.Suggested);
            }
            var g = Wrong(Q("OH3GD", "Finland", "JJ00XA", "20261218"));
            LogVerifierWindow.SettleLocator(g, null, LogVerifierWindow.LookupAnswer.NobodyToAsk, null);
            Check.True(g.Fixable && g.ClearsLocator, "no lookup is set, so it can only be deleted");
        }

        [Test] public static void A_station_in_another_country_is_asked_as_written()
        {
            foreach (string c in new[] { "SM6/DL1HTW", "EA6/DK5ON", "OX/NA1SA", "DK5ON/EA6", "F/G4AAA/P" }) Check.True(LogVerifierWindow.MayHaveOwnPage(c), c);
            foreach (string c in new[] { "DL1HTW", "DK5ON/P", "K1ABC/4", "G4AAA/QRP", "", null }) Check.False(LogVerifierWindow.MayHaveOwnPage(c), "" + c);
            var f = Wrong(Q("SM6/DL1HTW", "Sweden", "JO51xk", "20180707"));
            LogVerifierWindow.SettleLocator(f, null, LogVerifierWindow.LookupAnswer.Answered, "JO57XR", "SM6/DL1HTW");
            Check.True(LogVerifierWindow.WhyText(f).EndsWith("Why: found on the internet, under the callsign SM6/DL1HTW."), LogVerifierWindow.WhyText(f));
            Check.True(f.Fixable && f.NewValue == "JO57XR" && !f.ClearsLocator, "its own page is in Sweden");

            // Asked for SM6/DL1HTW, QRZ gave the page of DL1HTW, with the locator of the log: his home, so not "the same".
            string xml = "<QRZDatabase xmlns=\"http://xmldata.qrz.com\"><Callsign><call>DL1HTW</call><grid>JO51xk</grid></Callsign><Session><Key>k</Key></Session></QRZDatabase>";
            string page = MainWindow.ReadQrzAnswer(200, xml).Call;
            Check.False(LogVerifierWindow.IsOwnPage("SM6/DL1HTW", page), "the page of " + page);
            Check.True(LogVerifierWindow.IsOwnPage("SM6/DL1HTW", "sm6/dl1htw"), "its own page");
            LogVerifierWindow.SettleLocator(f, null, LogVerifierWindow.LookupAnswer.Answered, "JO51xk", page);
            Check.True(!f.SameOnInternet && f.ClearsLocator, "shown, and only deleting is left");
        }

        // 4Z1TL, 2026-12-31: a space inside a callsign. The user: also other signs, and say that he decides.
        [Test] public static void A_callsign_is_offered_without_its_odd_sign()
        {
            foreach (string c in new[] { "DF1P I", "df1p.i", "DF1P?I", "DF1 P I", "DF1P\u00A0I", "DF1P*I" }) Check.Equal("DF1PI", LogVerifierWindow.WithoutOddSigns(c));
            Check.Equal("EA6/DK5ON", LogVerifierWindow.WithoutOddSigns("EA6/ DK5ON"));
            Check.Equal("LZ1771SDG", LogVerifierWindow.WithoutOddSigns("LZ1771 SDG"));
            foreach (string c in new[] { "DL-1213867", "N1WON/P(KP2)", "SWL F11DMH", "IW1QEA_TORR", "R4H-20", "OK 1", "", null })
                Check.True(LogVerifierWindow.WithoutOddSigns(c) == null, "nothing to offer: " + c);
            var f = new LogVerifierWindow.Finding { Problem = LogVerifierWindow.OddCallsign, Current = "DF1P I", Suggested = "DF1PI", NewValue = "DF1PI", Fixable = true };
            foreach (bool? known in new bool?[] { true, false, null })
            {
                f.Evidence = LogVerifierWindow.CallHint(known);
                string why = LogVerifierWindow.WhyText(f);
                Check.True(f.Evidence.EndsWith("You decide if it is right") && why.Contains("responsibility are yours"), why);
                Check.Equal(known == false, why.Contains("NOT found"), "not found is said");
            }
        }

        // 4Z1TL, 2026-12-31: the "?" window showed all the problems of a QSO as one text.
        [Test] public static void The_question_mark_shows_the_chosen_problem_first()
        {
            var band = new LogVerifierWindow.Finding { Qso = Q("DL1AA", "Germany", "ZZ99", "20180708"), Problem = "Frequency is outside the ham bands", Current = "24.0", Suggested = "x" };
            var loc = new LogVerifierWindow.Finding { Qso = band.Qso, Problem = "DX Locator is wrong", Current = "ZZ99", Suggested = "y" };
            var both = new[] { band, loc };
            string s = LogVerifierWindow.WhyParts(both, "DX Locator is wrong", "The country report");
            int a = s.IndexOf("**DX Locator is wrong**"), t = s.IndexOf("**Other problems in this QSO**"), b = s.IndexOf("**Frequency"), c = s.IndexOf("The country report");
            Check.True(a == 0 && t > a && b > t && c > b, s);
            Check.True(LogVerifierWindow.WhyParts(both, "Frequency is outside the ham bands", null).Contains("**Another problem in this QSO**"), "one other");
            Check.False(LogVerifierWindow.WhyParts(both, null, null).Contains("in this QSO**"), "no kind chosen");
            Check.False(LogVerifierWindow.WhyParts(new[] { loc }, "DX Locator is wrong", null).Contains("in this QSO**"), "only one problem");
        }

        [Test] public static void The_chosen_kind_stays_while_it_has_QSOs()
        {
            Check.Equal("DX Locator is wrong", LogVerifierWindow.KindToKeep("DX Locator is wrong", new[] { "Duplicate contact", "DX Locator is wrong" }));
            Check.True(LogVerifierWindow.KindToKeep("DX Locator is wrong", new[] { "Duplicate contact" }) == null, "none left: all kinds");
            Check.True(LogVerifierWindow.KindToKeep(null, new[] { "Duplicate contact" }) == null, "none was chosen");
        }

        [Test] public static void One_sign_too_many_is_cut()
        {
            var f = Wrong(Q("OH3GD", "Finland", "KP10W", "20261218"));
            LogVerifierWindow.SettleLocator(f, null, LogVerifierWindow.LookupAnswer.NotAsked, null);
            Check.Equal("KP10", f.NewValue);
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
