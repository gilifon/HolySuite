using System;
using System.IO;
using DXCCManager;

namespace HolyLogger.Tests
{
    // KG4 IS SHARED (reported 2026-12-11): only a KG4 callsign with exactly two letters after the 4 is
    // Guantanamo Bay; KG4A and KG4ABC are United States. Every KG4 used to come out as Guantanamo Bay.
    public static class Kg4GuantanamoTests
    {
        static string Country(string call) { return new EntityResolver().GetDXCC(call).Name; }

        [Test] public static void Two_letters_after_KG4_is_Guantanamo_Bay()
        {
            Check.Equal("Guantanamo Bay", Country("KG4AA"));
            Check.Equal("Guantanamo Bay", Country("KG4ZZ"));
            Check.Equal("Guantanamo Bay", Country("KG4AA/P"));
        }

        [Test] public static void One_or_three_letters_after_KG4_is_the_United_States()
        {
            Check.Equal("United States", Country("KG4A"));
            Check.Equal("United States", Country("KG4ABC"));
            Check.Equal("United States", Country("KG4ZXN"));
            Check.Equal("United States", Country("KG4ABC/P"));
        }

        [Test] public static void A_stroke_KG4_is_Guantanamo_Bay()
        {
            Check.Equal("Guantanamo Bay", Country("W4ABC/KG4"));
            Check.Equal("Guantanamo Bay", Country("W1AW/KG4"));
        }

        [Test] public static void A_callsign_the_country_file_lists_by_itself_stays()
        {
            Check.Equal("Guantanamo Bay", Country("KG44WW"));
        }

        [Test] public static void Other_callsigns_are_not_touched()
        {
            Check.Equal("United States", Country("KG5ABC"));
            Check.Equal("United States", Country("K4AA"));
        }

        // OUR RULE WINS OVER BOTH LISTS (his rule, 2026-12-15): Club Log, which gives every KG4 to
        // Guantanamo Bay, overruled the rule, and the Log Fixer offered Guantanamo Bay for KG4NEP.
        [Test] public static void The_rule_wins_over_Club_Log_too()
        {
            string xml = "<clublog date='2026-12-13T20:30:08+00:00'><entities>"
                + Entity(291, "UNITED STATES OF AMERICA", "K") + Entity(105, "GUANTANAMO BAY", "KG4")
                + "</entities><exceptions></exceptions><prefixes>"
                + Prefix("K", "UNITED STATES OF AMERICA", 291) + Prefix("KG4", "GUANTANAMO BAY", 105)
                + "</prefixes></clublog>";
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, xml);
                var both = new CountryLookup(new EntityResolver(), ClubLogData.Load(file));
                Check.True(both.ClubLogAvailable, "Club Log file was read");
                foreach (var when in new[] { new DateTime(2004, 3, 27), new DateTime(2024, 5, 2) })
                {
                    foreach (string call in new[] { "KG4NEP", "KG4NXT", "KG4TTQ", "KG4OJT", "KG4A", "KG4NEP/P" })
                        Check.Equal("291", both.Resolve(call, when).DxccCode.ToString());
                    Check.Equal("105", both.Resolve("KG4AA", when).DxccCode.ToString());
                    Check.Equal("105", both.Resolve("W4ABC/KG4", when).DxccCode.ToString());
                }
            }
            finally { File.Delete(file); }
        }

        static string Entity(int code, string name, string prefix)
        {
            return "<entity><adif>" + code + "</adif><name>" + name + "</name><prefix>" + prefix
                 + "</prefix><deleted>false</deleted><cqz>5</cqz><cont>NA</cont></entity>";
        }

        static string Prefix(string call, string name, int code)
        {
            return "<prefix record='1'><call>" + call + "</call><entity>" + name + "</entity><adif>" + code
                 + "</adif><cqz>5</cqz><cont>NA</cont></prefix>";
        }
    }
}
