using System;
using System.IO;
using DXCCManager;

namespace HolyLogger.Tests
{
    // THE ARRL IS THE JUDGE (2026-12-16): its start dates, its special prefix periods, and its continent
    // and ITU zone, whatever cty.dat and Club Log say. Tested with BOTH lists, as the program runs.
    public static class ArrlRulesTests
    {
        static DateTime D(int y, int m, int d) { return new DateTime(y, m, d, 12, 0, 0, DateTimeKind.Utc); }

        // A small Club Log file holding the real records that disagree with the ARRL.
        static void WithBothLists(Action<CountryLookup> test)
        {
            string xml = "<clublog date='2026-12-16T00:00:00+00:00'><entities>"
                + Entity(22, "PALAU", "T8") + Entity(462, "REPUBLIC OF SOUTH AFRICA", "ZS")
                + Entity(344, "DPRK (NORTH KOREA)", "P5") + Entity(51, "ERITREA", "E3")
                + Entity(381, "SINGAPORE", "9V") + Entity(299, "WEST MALAYSIA", "9M2")
                + Entity(283, "UK BASES ON CYPRUS", "ZC4") + Entity(215, "CYPRUS", "5B")
                + Entity(501, "BOSNIA-HERZEGOVINA", "E7") + Entity(480, "BURKINA FASO", "XT")
                + Entity(453, "REUNION ISLAND", "FR") + Entity(13, "ANTARCTICA", "CE9")
                + Entity(199, "PETER 1 ISLAND", "3Y/P") + Entity(76, "GUATEMALA", "TG")
                + Entity(37, "COCOS ISLAND", "TI9") + Entity(234, "SOUTH COOK ISLANDS", "E5/S")
                + Entity(105, "GUANTANAMO BAY", "KG4") + Entity(291, "UNITED STATES OF AMERICA", "K")
                + "</entities><exceptions></exceptions><prefixes>"
                + Prefix("KG4", "GUANTANAMO BAY", 105, null, null)
                + Prefix("K", "UNITED STATES OF AMERICA", 291, null, null)
                + Prefix("XT", "BURKINA FASO", 480, "1960-08-05T00:00:00+00:00", null)
                + Prefix("FR", "REUNION ISLAND", 453, null, null)
                + Prefix("TG", "GUATEMALA", 76, null, null)
                + Prefix("TI9", "COCOS ISLAND", 37, null, null)
                + Prefix("CE9", "ANTARCTICA", 13, null, null)
                + Prefix("T8", "REPUBLIC OF SOUTH AFRICA", 462, null, "1994-12-31T23:59:59+00:00")
                + Prefix("T8", "PALAU", 22, "1996-01-01T00:00:00+00:00", null)
                + Prefix("ZS", "REPUBLIC OF SOUTH AFRICA", 462, null, null)
                + Prefix("P5", "DPRK (NORTH KOREA)", 344, "1978-01-01T00:00:00+00:00", null)
                + Prefix("E3", "ERITREA", 51, "1993-05-24T00:00:00+00:00", null)
                + Prefix("9V", "SINGAPORE", 381, "1966-02-01T00:00:00+00:00", null)
                + Prefix("9M2", "WEST MALAYSIA", 299, null, null)
                + Prefix("ZC4", "CYPRUS", 215, null, "1962-06-30T23:59:59+00:00")
                + Prefix("ZC4", "UK BASES ON CYPRUS", 283, "1964-09-17T00:00:00+00:00", null)
                + Prefix("5B", "CYPRUS", 215, null, null)
                + Prefix("T9", "BOSNIA-HERZEGOVINA", 501, "1991-10-10T00:00:00+00:00", null)
                + Prefix("E7", "BOSNIA-HERZEGOVINA", 501, null, null)
                + "</prefixes></clublog>";
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, xml);
                var both = new CountryLookup(new EntityResolver(), ClubLogData.Load(file));
                Check.True(both.ClubLogAvailable, "Club Log file was read");
                test(both);
            }
            finally { File.Delete(file); }
        }

        static int Code(CountryLookup l, string call, DateTime when) { return l.Resolve(call, when).DxccCode; }

        [Test] public static void Palau_T8_from_1994_even_where_Club_Log_says_South_Africa()
        {
            WithBothLists(l =>
            {
                Check.Equal("22", Code(l, "T88AB", D(1994, 6, 1)).ToString());
                Check.Equal("22", Code(l, "T88AB", D(1995, 6, 1)).ToString());
                Check.Equal("22", Code(l, "T88AB", D(2020, 6, 1)).ToString());
                Check.Equal("Palau", l.Resolve("T88AB", D(1994, 6, 1)).Name);
            });
        }

        [Test] public static void A_contact_before_the_ARRL_start_date_counts_for_no_country()
        {
            WithBothLists(l =>
            {
                Check.Equal("0", Code(l, "P5RS7", D(1980, 6, 1)).ToString());      // Club Log: from 1978
                Check.Equal("344", Code(l, "P5RS7", D(1995, 5, 15)).ToString());
                Check.Equal("0", Code(l, "T94AB", D(1991, 10, 12)).ToString());    // Club Log: from 10 Oct
                Check.Equal("501", Code(l, "T94AB", D(1991, 10, 16)).ToString());
                Check.Equal("0", Code(l, "XT2AB", D(1960, 8, 10)).ToString());
                Check.Equal("480", Code(l, "XT2AB", D(1960, 8, 17)).ToString());
                Check.Equal("0", Code(l, "FR5AB", D(1959, 6, 1)).ToString());
                Check.Equal("453", Code(l, "FR5AB", D(1961, 6, 1)).ToString());
            });
        }

        [Test] public static void Eritrea_counts_up_to_1962_and_again_from_May_1991()
        {
            WithBothLists(l =>
            {
                Check.Equal("51", Code(l, "E31AB", D(1960, 1, 1)).ToString());
                Check.Equal("0", Code(l, "E31AB", D(1975, 1, 1)).ToString());
                Check.Equal("51", Code(l, "E31AB", D(1992, 1, 1)).ToString());    // Club Log: from 1993
                Check.Equal("51", Code(l, "E31AB", D(2020, 1, 1)).ToString());
            });
        }

        [Test] public static void Singapore_1963_to_1965_counts_for_West_Malaysia()
        {
            WithBothLists(l =>
            {
                Check.Equal("299", Code(l, "9V1AB", D(1964, 6, 1)).ToString());
                Check.Equal("381", Code(l, "9V1AB", D(1970, 6, 1)).ToString());
            });
        }

        [Test] public static void ZC4_is_UK_Bases_from_August_1960()
        {
            WithBothLists(l =>
            {
                Check.Equal("283", Code(l, "ZC4AB", D(1961, 1, 1)).ToString());   // Club Log: Cyprus
                Check.Equal("283", Code(l, "ZC4AB", D(1963, 1, 1)).ToString());
                Check.Equal("283", Code(l, "ZC4AB", D(2020, 1, 1)).ToString());
            });
        }

        [Test] public static void A_country_that_does_not_count_yet_is_flagged_for_Log_Fixer_and_awards()
        {
            Check.True(ArrlDates.NotCounting(344, D(1980, 1, 1)), "North Korea 1980");
            Check.True(!ArrlDates.NotCounting(344, D(2000, 1, 1)), "North Korea 2000");
            Check.True(ArrlDates.NotCounting(522, D(2017, 1, 1)), "Kosovo 2017");
            Check.True(!ArrlDates.NotCounting(522, D(2018, 1, 21)), "Kosovo from 21 Jan 2018");
            Check.True(ArrlDates.NotCounting(517, new DateTime(2010, 10, 10, 3, 59, 0, DateTimeKind.Utc)), "Curacao before 04:00");
            Check.True(!ArrlDates.NotCounting(517, new DateTime(2010, 10, 10, 4, 0, 0, DateTimeKind.Utc)), "Curacao at 04:00");
            Check.True(!ArrlDates.NotCounting(291, D(1950, 1, 1)), "a country with no ARRL date");
        }

        [Test] public static void Continent_and_ITU_zone_follow_the_ARRL_table()
        {
            WithBothLists(l =>
            {
                Check.Equal("AN", l.EntityDetails(13).Continent);
                Check.Equal("AN", l.EntityDetails(199).Continent);
                Check.Equal("12", l.EntityDetails(76).ItuZone.ToString());
                Check.Equal("12", l.EntityDetails(37).ItuZone.ToString());
                Check.Equal("62", l.EntityDetails(234).ItuZone.ToString());
            });
            var ctyOnly = new CountryLookup(new EntityResolver(), null);
            Check.Equal("12", ctyOnly.Resolve("TG9AB", D(2026, 1, 1)).ItuZone.ToString());
            Check.Equal("AN", ctyOnly.Resolve("KC4AAA", D(2026, 1, 1)).Continent);
        }

        // His rule (2026-12-16): an answer from one of OUR rules says so - never only "the lists disagree".
        [Test] public static void The_explanation_names_our_own_rule_when_it_decided()
        {
            WithBothLists(l =>
            {
                var kg4 = l.Explain("KG4PLT", D(2016, 4, 16));
                Check.Equal("291", kg4.FinalCode.ToString());
                Check.True(kg4.OurRule != null && kg4.OurRule.Contains("KG4"), kg4.OurRule ?? "(none)");
                Check.True(!kg4.Agree, "KG4PLT must not read as the lists agreeing");
                Check.True(kg4.Headline.Contains("KG4"), kg4.Headline);

                var palau = l.Explain("T88AB", D(1994, 6, 1));
                Check.True(palau.OurRule != null && palau.OurRule.Contains("ARRL"), palau.OurRule ?? "(none)");

                var early = l.Explain("P5RS7", D(1980, 6, 1));
                Check.True(early.OurRule != null && early.OurRule.Contains("did not count"), early.OurRule ?? "(none)");

                var plain = l.Explain("ZS6AB", D(2020, 6, 1));
                Check.True(plain.OurRule == null, plain.OurRule ?? "(none)");

                var guantanamo = l.Explain("KG4AB", D(2020, 6, 1));
                Check.True(guantanamo.OurRule == null, guantanamo.OurRule ?? "(none)");
            });
        }

        static string Entity(int code, string name, string prefix)
        {
            return "<entity><adif>" + code + "</adif><name>" + name + "</name><prefix>" + prefix
                 + "</prefix><deleted>false</deleted><cqz>16</cqz><cont>AF</cont></entity>";
        }

        static string Prefix(string call, string name, int code, string start, string end)
        {
            return "<prefix record='1'><call>" + call + "</call><entity>" + name + "</entity><adif>" + code
                 + "</adif><cqz>16</cqz><cont>AF</cont>"
                 + (start != null ? "<start>" + start + "</start>" : "")
                 + (end != null ? "<end>" + end + "</end>" : "") + "</prefix>";
        }
    }
}
