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
    }
}
