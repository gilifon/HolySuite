using System;

namespace HolyLogger.Tests
{
    // HIS OWN CALLSIGN IN THE DECODED CW TEXT (2026-12-05): shown in orange, never offered for the log,
    // and no piece of it is ever painted as somebody else's callsign.
    //
    // The Station Callsign is set here in memory only - never saved, so the operator's settings file
    // is not touched - and put back when each check ends.
    public static class CwOwnCallTests
    {
        static void WithMyCall(string call, Action check)
        {
            string was = Properties.Settings.Default.my_callsign;
            Properties.Settings.Default.my_callsign = call;
            try { check(); }
            finally { Properties.Settings.Default.my_callsign = was; }
        }

        [Test] public static void His_own_callsign_and_its_stroke_forms_are_his_own()
        {
            WithMyCall("4Z5SL", () =>
            {
                Check.True(CwDecodedText.IsOwnCall("4Z5SL"), "4Z5SL");
                Check.True(CwDecodedText.IsOwnCall("4Z5SL/P"), "4Z5SL/P");
                Check.True(CwDecodedText.IsOwnCall("4Z5SL/M"), "4Z5SL/M");
                Check.False(CwDecodedText.IsOwnCall("4Z5S"), "4Z5S is a piece, not his callsign");
                Check.False(CwDecodedText.IsOwnCall("4Z5SR"), "4Z5SR is somebody else");
                Check.False(CwDecodedText.IsOwnCall("DL1ABC"), "DL1ABC");
                Check.False(CwDecodedText.IsOwnCall(""), "empty");
                Check.False(CwDecodedText.IsOwnCall(null), "nothing");
            });
        }

        [Test] public static void With_no_Station_Callsign_nothing_is_his_own()
        {
            WithMyCall("", () =>
            {
                Check.False(CwDecodedText.IsOwnCall("4Z5SL"), "4Z5SL");
                Check.False(CwDecodedText.IsPieceOfOwnCall("4Z5S"), "4Z5S");
            });
        }

        [Test] public static void A_piece_of_his_own_callsign_is_known_as_a_piece()
        {
            WithMyCall("4Z5SL", () =>
            {
                Check.True(CwDecodedText.IsPieceOfOwnCall("4Z5S"), "4Z5S");
                Check.True(CwDecodedText.IsPieceOfOwnCall("Z5SL"), "Z5SL");
                Check.False(CwDecodedText.IsPieceOfOwnCall("4Z5SL"), "the whole callsign is not a piece");
                Check.False(CwDecodedText.IsPieceOfOwnCall("DL1ABC"), "DL1ABC");
                Check.False(CwDecodedText.IsPieceOfOwnCall(null), "nothing");
            });
        }

        // His screen, 2026-12-05: "4Z5S" was read once as a word, and after it every 4Z5SL was shown
        // with a blue 4Z5S patch and a plain L.
        [Test] public static void A_piece_of_his_own_callsign_is_not_found_inside_a_word()
        {
            WithMyCall("4Z5SL", () =>
            {
                var seen = new SeenCalls();
                seen.Saw("4Z5S", 10);
                Check.True(seen.Inside("4Z5SL", 20) == null, "4Z5S inside 4Z5SL");
                Check.True(seen.Inside("4Z5SLK", 20) == null, "4Z5S inside 4Z5SLK");
            });
        }

        [Test] public static void Another_callsign_heard_a_moment_ago_is_still_found_inside_a_word()
        {
            WithMyCall("4Z5SL", () =>
            {
                var seen = new SeenCalls();
                seen.Saw("IT9ECY", 10);
                Check.Equal("IT9ECY", seen.Inside("IT9ECIT9ECY", 20));
            });
        }
    }
}
