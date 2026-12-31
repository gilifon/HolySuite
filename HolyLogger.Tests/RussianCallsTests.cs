using System;
using System.IO;
using DXCCManager;

namespace HolyLogger.Tests
{
    // European or Asiatic Russia for the calls the country files do not list (2026-12-14).
    public static class RussianCallsTests
    {
        const string EU = "European Russia", AS = "Asiatic Russia";

        static readonly CountryLookup Lookup = new CountryLookup(new EntityResolver(), null);

        static string Country(string call) { return Lookup.Resolve(call, new DateTime(2026, 12, 1)).Name; }
        static string In2005(string call) { return Lookup.Resolve(call, new DateTime(2005, 6, 1)).Name; }

        [Test] public static void The_number_after_the_stroke_says_where_a_Russian_station_is()
        {
            Check.Equal(EU, Country("UA0JL/6"));
            Check.Equal(EU, Country("UA0QQQ/3/P"));
            Check.Equal(EU, Country("UA9QQQ/1"));
            Check.Equal(AS, Country("UA3QQQ/0"));
            Check.Equal(AS, Country("UA3QQQ/9/M"));
            Check.Equal(AS, Country("R3QQQ/8"));
        }

        [Test] public static void Perm_and_Komi_stations_stay_European_inside_8_and_9()
        {
            Check.Equal(EU, Country("RA9FQQ/9"));
            Check.Equal(EU, Country("UA9XQQ/8"));
        }

        [Test] public static void The_rare_prefixes_follow_the_same_rule_as_UA()
        {
            foreach (string p in new[] { "RB", "RH", "RP", "RR", "RS" })
            {
                Check.Equal(AS, Country(p + "0QQ"));
                Check.Equal(AS, Country(p + "8QQ"));
                Check.Equal(AS, Country(p + "9QQ"));
                Check.Equal(EU, Country(p + "9FQQ"));
                Check.Equal(EU, Country(p + "8GQQ"));
                Check.Equal(EU, Country(p + "9XQQ"));
                Check.Equal(EU, Country(p + "3QQ"));
            }
            Check.Equal(EU, Country("RI8FQQ"));
            Check.Equal(EU, Country("RI9GQQ"));
            Check.Equal(AS, Country("RI9QQ"));
        }

        [Test] public static void RI_two_digits_ANT_is_Antarctica()
        {
            Check.Equal("Antarctica", Country("RI00ANT"));
            Check.Equal("Antarctica", Country("RI55ANT"));
            Check.Equal("Antarctica", Country("RI99ANT/P"));
        }

        [Test] public static void The_new_prefixes_are_not_used_before_2010()
        {
            Check.True(In2005("RI55ANT") != "Antarctica", "RI55ANT in 2005");
            Check.Equal(EU, In2005("RB9QQ"));
        }

        [Test] public static void RA2_and_UA2_to_UI2_are_Kaliningrad_only_with_F_or_K()
        {
            foreach (string p in new[] { "RA2", "UA2", "UB2", "UI2" })
            {
                Check.Equal("Kaliningrad", Country(p + "FQQ"));
                Check.Equal("Kaliningrad", Country(p + "KQQ"));
                Check.Equal(EU, Country(p + "AQQ"));
                Check.Equal(EU, Country(p + "D/P"));
            }
            Check.Equal("Kaliningrad", In2005("UA2AB"));
            Check.Equal("Kaliningrad", Country("UA2CZ"));
            Check.Equal("Kaliningrad", Country("UA2DF/P"));
            Check.Equal("Kaliningrad", Country("UA2DC"));
            Check.Equal("Kaliningrad", Country("R2FQQ"));
            Check.Equal("Kaliningrad", Country("RN2KQQ"));
            Check.Equal("Kaliningrad", Country("UA2/DL1ABC"));
        }

        // LoTW confirmed UE2SK (2015-04-19) as Kaliningrad; Club Log has UE2 there from 2010 with no end.
        [Test] public static void UE2_is_Kaliningrad_with_any_letters()
        {
            Check.Equal("Kaliningrad", Lookup.Resolve("UE2SK", new DateTime(2015, 4, 19)).Name);
            Check.Equal("Kaliningrad", Country("UE2SX"));
            Check.Equal("Kaliningrad", Country("UE2AQQ/P"));
            Check.Equal("Kaliningrad", Country("UE2FQQ"));
            Check.Equal(EU, Country("UE2FA"));                   // listed by itself
            Check.Equal(EU, Country("UE25FO"));                  // listed by itself
            Check.Equal(EU, Country("UD2AQQ"));                  // its neighbours keep the F or K rule
            Check.Equal(EU, Country("UF2AQQ"));
        }

        [Test] public static void Everything_else_stays_as_it_was()
        {
            Check.Equal("Kaliningrad", Country("UA2FQQ/2"));
            Check.Equal(AS, Country("RP9Y"));                    // listed by itself
            Check.Equal("Kaliningrad", Country("R1NW/2"));       // listed by itself
            Check.Equal("Franz Josef Land", Country("RI1FJ"));
            Check.Equal("Ukraine", Country("UR5ABC/3"));
            Check.Equal("United States", Country("W1AW/6"));
        }

        // Club Log knows UA0 (three characters) and not UA0JL/6. That used to outrank cty.dat, which lists
        // UA0JL/6 itself as European Russia - found in the operator's own log, not by the tests above.
        [Test] public static void Club_Log_does_not_overrule_a_stroke_call_that_cty_dat_lists()
        {
            string xml = "<clublog date='2026-12-13T20:30:08+00:00'><entities>"
                + Entity(15, "ASIATIC RUSSIA", "UA9") + Entity(54, "EUROPEAN RUSSIA", "UA")
                + Entity(126, "KALININGRAD", "UA2") + "</entities><exceptions></exceptions><prefixes>"
                + Prefix("UA0", "ASIATIC RUSSIA", 15) + Prefix("UA9", "ASIATIC RUSSIA", 15)
                + Prefix("UA", "EUROPEAN RUSSIA", 54) + Prefix("R", "EUROPEAN RUSSIA", 54)
                + Prefix("UA2", "KALININGRAD", 126) + "</prefixes></clublog>";
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, xml);
                var both = new CountryLookup(new EntityResolver(), ClubLogData.Load(file));
                Check.True(both.ClubLogAvailable, "Club Log file was read");
                var when = new DateTime(2026, 12, 1);
                DXCC d = both.Resolve("UA0JL/6", when);
                Check.Equal(EU, d.Name);
                Check.Equal("54", d.DxccCode.ToString());
                Check.Equal(EU, both.Resolve("UA0QQQ/6", when).Name);      // listed by neither
                Check.Equal("Kaliningrad", both.Resolve("R1NW/2", when).Name);
                Check.Equal(EU, both.Resolve("UA2AQQ", when).Name);
                Check.Equal(AS, both.Resolve("UA0JL", when).Name);

                // The Log Fixer leaves a stroke call alone when the saved entity is one side of it. For a
                // Russian district number the home side is no excuse.
                Check.True(!both.StrokeSettledByLog("RL3AA/0", 54, when), "RL3AA/0 as European is reported");
                Check.True(both.StrokeSettledByLog("RL3AA/0", 15, when), "RL3AA/0 as Asiatic is right");
                Check.True(!both.StrokeSettledByLog("UA3QQQ/0", 54, when), "UA3QQQ/0 as European is reported");
                Check.True(both.StrokeSettledByLog("UA9/UA3QQQ", 54, when), "UA9/UA3QQQ: either side stands");
            }
            finally { File.Delete(file); }
        }

        // 4Z1TL, 2026-12-29: FR/T/F6KDF was on Tromelin, his log said Reunion, and the Log Fixer kept silent.
        [Test] public static void A_stroke_call_that_Club_Log_lists_itself_is_not_settled_by_the_log()
        {
            string xml = "<clublog date='2026-12-13T20:30:08+00:00'><entities>"
                + Entity(453, "REUNION ISLAND", "FR") + Entity(276, "TROMELIN ISLAND", "FT/T") + Entity(227, "FRANCE", "F")
                + "</entities><exceptions>"
                + "<exception record='1'><call>FR/T/F6KDF</call><entity>TROMELIN ISLAND</entity><adif>276</adif><cqz>39</cqz><cont>AF</cont></exception>"
                + "<exception record='2'><call>FR/F6KDF/T</call><entity>TROMELIN ISLAND</entity><adif>276</adif><cqz>39</cqz><cont>AF</cont>"
                + "<start>2000-07-30T00:00:00+00:00</start><end>2000-08-15T23:59:59+00:00</end></exception>"
                + "</exceptions><prefixes>" + Prefix("FR", "REUNION ISLAND", 453) + Prefix("FR/T", "TROMELIN ISLAND", 276)
                + Prefix("F", "FRANCE", 227) + "</prefixes></clublog>";
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, xml);
                var both = new CountryLookup(new EntityResolver(), ClubLogData.Load(file));
                var when = new DateTime(2000, 8, 8);
                Check.Equal("276", both.Resolve("FR/T/F6KDF", when).DxccCode.ToString());
                Check.True(!both.StrokeSettledByLog("FR/T/F6KDF", 453, when), "Reunion is reported");
                Check.True(!both.StrokeSettledByLog("fr/t/f6kdf ", 453, when), "small letters too");
                Check.True(!both.StrokeSettledByLog("FR/F6KDF/T", 453, when), "listed for that date");
                Check.True(both.StrokeSettledByLog("FR/F6KDF/T", 453, new DateTime(2005, 1, 1)), "not listed for that date");
                Check.True(both.StrokeSettledByLog("FR/F5ZZZ", 453, when), "not listed: the log is trusted, as before");
                Check.True(both.StrokeSettledByLog("FR/F5ZZZ", 227, when), "the other side too");
            }
            finally { File.Delete(file); }
        }

        [Test] public static void Log_Fixer_hides_only_what_the_operator_answered()
        {
            const string p = "Wrong continent";
            Check.True(!LogVerifierWindow.IsSettled(new HolyParser.QSO { ReviewState = 0 }, p), "never checked");
            // a problem that is found again was not fixed well: he decides (his rule, 2026-12-31)
            Check.True(!LogVerifierWindow.IsSettled(new HolyParser.QSO { ReviewState = 1 }, p), "fixed");
            Check.True(!LogVerifierWindow.IsSettled(new HolyParser.QSO { ReviewState = LogVerifierWindow.EditedByUserState }, p), "edited by him");
            Check.True(LogVerifierWindow.IsSettled(new HolyParser.QSO { ReviewState = 2 }, p), "approved");
            Check.True(LogVerifierWindow.IsSettled(new HolyParser.QSO { ReviewState = 4 }, p), "approved with AI");
        }

        [Test] public static void A_contact_found_clean_comes_back_when_a_problem_is_found()
        {
            var clean = new HolyParser.QSO { ReviewState = 3 };
            Check.True(!LogVerifierWindow.IsSettled(clean, LogVerifierWindow.CountryNeedsDecision), "needs a decision");
            Check.True(!LogVerifierWindow.IsSettled(clean, LogVerifierWindow.CountryBothAgree), "both agree");
            Check.True(!LogVerifierWindow.IsSettled(clean, "DX Locator does not match the entity"), "locator");
            Check.True(LogVerifierWindow.IsSettled(new HolyParser.QSO { ReviewState = 2 },
                                                   LogVerifierWindow.CountryNeedsDecision), "approved by him");
            Check.True(!LogVerifierWindow.IsSettled(new HolyParser.QSO(), "anything"), "never checked");
        }

        static string Entity(int code, string name, string prefix)
        {
            return "<entity><adif>" + code + "</adif><name>" + name + "</name><prefix>" + prefix
                 + "</prefix><deleted>false</deleted><cqz>16</cqz><cont>EU</cont></entity>";
        }

        static string Prefix(string call, string name, int code)
        {
            return "<prefix record='1'><call>" + call + "</call><entity>" + name + "</entity><adif>" + code
                 + "</adif><cqz>16</cqz><cont>EU</cont></prefix>";
        }

        [Test] public static void The_explanation_does_not_claim_the_files_agree()
        {
            var e = Lookup.Explain("UA0QQQ/6", new DateTime(2026, 12, 1));
            Check.Equal(EU, e.FinalName);
            Check.True(!e.Agree, "files agree");
            Check.True(e.Headline.Contains("UA6"), e.Headline);
        }
    }
}
