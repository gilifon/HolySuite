using System;

namespace HolyLogger.Tests
{
    // REFERENCES OF THE ACTIVITY PROGRAMS: what a correct IOTA, SOTA, POTA, WWFF or castle number
    // looks like, which program a number belongs to, and the guess for a badly typed park number.
    public static class ActivityReferenceTests
    {
        [Test] public static void IOTA_is_a_continent_a_dash_and_three_digits()
        {
            foreach (string ok in new[] { "EU-005", "AS-100", " NA-001 ", "AF-999", "AN-016", "OC-001", "SA-099" })
                Check.True(ActivityReference.IsValidIota(ok), ok);
            foreach (string bad in new[] { null, "", "EU-05", "EU-0055", "XX-005", "EU005", "eu-005", "EU-00A" })
                Check.False(ActivityReference.IsValidIota(bad), bad ?? "(nothing)");
        }

        [Test] public static void SOTA_is_association_slash_region_dash_three_digits()
        {
            foreach (string ok in new[] { "4X/HG-001", "W7W/KG-116", "G/LD-001", " OE/TI-123 " })
                Check.True(ActivityReference.IsValidSota(ok), ok);
            foreach (string bad in new[] { null, "", "4X-HG-001", "4X/HG-01", "4X/H-001", "4X/HGG-001", "4x/hg-001" })
                Check.False(ActivityReference.IsValidSota(bad), bad ?? "(nothing)");
        }

        // 4X70ZM of 4X1ZQ: "SES op: 4z5sl from appolonaia WWFF-0041" (2026-12-29).
        [Test] public static void A_WWFF_park_is_found_in_a_comment()
        {
            WwffDirectory.List.UseCsv(new System.IO.StringReader("reference,status,name,iaruLocator\n"
                + "4XFF-0041,active,Apollonia National Park,KM72JE\n4XFF-0016,active,Other,KM72\nDLFF-0041,active,German,JO50\nFFF-0010,active,French,JN10\n"));
            System.Func<string, string> park = c => { var p = ActivityReference.WwffParkIn(c, x => x == "4X"); return p == null ? null : p.Ref; };
            foreach (string c in new[] { "SES op: 4z5sl from appolonaia WWFF-0041", "WWFF0041", "wwff 41", "WWFF: 4XFF-0041", "park 4xff41, 73", "4XFF 0041", "WWFF#0041 and 4XFF-0041" })
                Check.Equal("4XFF-0041", park(c), c);
            Check.Equal("DLFF-0041", park("DLFF-0041 tnx"), "the country that was written wins");
            foreach (string c in new[] { "STAFF 12", "OFF 10", "5 watt", "WWFF-9999", "4XFF-0041 and 4XFF-0016", "4XFF-00412", "", null })
                Check.True(park(c) == null, c + " gives no park");
        }

        [Test] public static void WWFF_is_a_country_FF_a_dash_and_four_digits()
        {
            foreach (string ok in new[] { "4XFF-0016", "DLFF-0123", " ONFF-0001 ", "KFF-4567" })
                Check.True(ActivityReference.IsValidWwff(ok), ok);
            foreach (string bad in new[] { null, "", "4XFF-016", "4XFF-00160", "4XFF0016", "4X-0016", "4xff-0016" })
                Check.False(ActivityReference.IsValidWwff(bad), bad ?? "(nothing)");
        }

        [Test] public static void POTA_is_a_country_a_dash_and_four_or_five_digits_and_may_be_a_list()
        {
            foreach (string ok in new[] { "US-1234", "K-12345", "4X-0001", "US-1234@US-CA", "US-1234, US-5678", " IL-0042 " })
                Check.True(ActivityReference.IsValidPota(ok), ok);
            foreach (string bad in new[] { null, "", "   ", "US-123", "US-123456", "US1234", "US-1234,", "US-1234, nothing", "us-1234" })
                Check.False(ActivityReference.IsValidPota(bad), bad ?? "(nothing)");
        }

        [Test] public static void A_castle_number_is_a_country_a_dash_and_five_digits()
        {
            foreach (string ok in new[] { "4X-00012", "DL-01234", " ON-00001 " })
                Check.True(ActivityReference.IsValidCastle(ok), ok);
            foreach (string bad in new[] { null, "", "4X-0012", "4X-000123", "4X00012", "4x-00012" })
                Check.False(ActivityReference.IsValidCastle(bad), bad ?? "(nothing)");
        }

        [Test] public static void The_program_is_told_from_the_shape_of_the_reference()
        {
            Check.Equal("IOTA", ActivityReference.ProgramOf("EU-005"));
            Check.Equal("IOTA", ActivityReference.ProgramOf(" eu-005 "), "small letters are accepted here");
            Check.Equal("SOTA", ActivityReference.ProgramOf("4X/HG-001"));
            Check.Equal("WWFF", ActivityReference.ProgramOf("4XFF-0016"));
            Check.Equal("POTA", ActivityReference.ProgramOf("US-1234"));
            Check.Equal(null, ActivityReference.ProgramOf(null));
            Check.Equal(null, ActivityReference.ProgramOf("  "));
            Check.Equal(null, ActivityReference.ProgramOf("hello"));
        }

        [Test] public static void A_badly_typed_park_number_is_guessed()
        {
            Check.Equal("4XFF-0016", ActivityReference.GuessWwff("4xff16"));
            Check.Equal("4XFF-0016", ActivityReference.GuessWwff("4XFF 16"));
            Check.Equal("4XFF-0016", ActivityReference.GuessWwff("4XFF-016"));
            Check.Equal("4XFF-0016", ActivityReference.GuessWwff("4XF-16"), "one F");
            Check.Equal("DLFF-0123", ActivityReference.GuessWwff("DLFF/123"));
            Check.Equal(null, ActivityReference.GuessWwff("4XFF-0016"), "already right: nothing to guess");
            Check.Equal(null, ActivityReference.GuessWwff("4XFF-00160"), "too many digits");
            Check.Equal(null, ActivityReference.GuessWwff("hello"));
            Check.Equal(null, ActivityReference.GuessWwff(null));
        }

        [Test] public static void The_messages_about_a_wrong_park_number()
        {
            string nl = Environment.NewLine;
            Check.Equal("My Fauna \"4xff16\" is not a park number." + nl
                        + "Write it as: country, FF, a dash, four digits - 4XFF-0016." + nl
                        + "It is probably 4XFF-0016.",
                        ActivityReference.WwffHowToFix("My Fauna", " 4xff16 "));
            Check.Equal("Fauna \"hello\" is not a park number." + nl
                        + "Write it as: country, FF, a dash, four digits - 4XFF-0016.",
                        ActivityReference.WwffHowToFix("Fauna", "hello"), "no guess, no last line");
            Check.Equal("4XFF-9999 is not on the WWFF park list. Check the number.", ActivityReference.ParkNotListedTip("4XFF-9999"));
        }
    }
}
