using System;
using System.Linq;

namespace HolyLogger.Tests
{
    // SMALL QUESTIONS ABOUT A CW MACRO TEXT, and how a long text is cut into pieces for a radio
    // that takes only a few letters in one command.
    public static class CwMacroMarksTests
    {
        [Test] public static void LOG_and_WIPE_marks_are_found_only_in_capitals()
        {
            Check.True(CwMacroMarks.CwMacroLogsQso("TU {LOG} 73"), "{LOG}");
            Check.False(CwMacroMarks.CwMacroLogsQso("TU {log} 73"), "{log} in small letters");
            Check.False(CwMacroMarks.CwMacroLogsQso("TU LOG 73"), "LOG without braces");
            Check.False(CwMacroMarks.CwMacroLogsQso(null), "nothing");
            Check.False(CwMacroMarks.CwMacroLogsQso(""), "empty");

            Check.True(CwMacroMarks.CwMacroWipesForm("{WIPE}"), "{WIPE}");
            Check.False(CwMacroMarks.CwMacroWipesForm("TU {LOG}"), "{LOG} is not {WIPE}");
            Check.False(CwMacroMarks.CwMacroWipesForm(null), "nothing");
        }

        [Test] public static void A_CQ_is_a_word_of_its_own()
        {
            foreach (string cq in new[] { "CQ CQ DE {MYCALL} K", "cq cq de *", "TEST CQ", "CQ", "CQCQ DE 4Z1KD", "CQDX {MYCALL}",
                                          "CQTEST *", ">CQ< {MYCALL}", "{MYCALL} CQ", "CQ{MYCALL}", "CQ DE 4Z1CQ", "CQ CQ7X CQ7X", "CQ, CQ" })
                Check.True(CwMacroMarks.CwMacroCallsCq(cq, "4Z1KD"), cq);

            foreach (string not in new[] { null, "", "TU 73", "{MYCALL}", "DE CQ7X K", "4Z1CQ", "CQ/4Z1KD", "4Z1KD/CQ", "CQ3A/P",
                                           "TU {MACROSET:CQ}", "{RUN:CQ}", "QRZ", "ACQ", "HISCQ" })
                Check.False(CwMacroMarks.CwMacroCallsCq(not, "4Z1KD"), not ?? "nothing");
        }

        [Test] public static void His_own_callsign_is_never_a_CQ()
        {
            Check.False(CwMacroMarks.CwMacroCallsCq("DE 4Z1CQ 4Z1CQ K", "4Z1CQ"), "4Z1CQ");
            Check.False(CwMacroMarks.CwMacroCallsCq("DE 4Z1 CQ K", "4z1cq"), "4Z1 CQ");
            Check.False(CwMacroMarks.CwMacroCallsCq("TU CQ 7X", "CQ7X"), "CQ 7X");
            Check.True(CwMacroMarks.CwMacroCallsCq("CQ CQ DE 4Z1CQ", "4Z1CQ"), "a real CQ beside 4Z1CQ");
            Check.True(CwMacroMarks.CwMacroCallsCq("CQ CQ7X", "CQ7X"), "a real CQ beside CQ7X");
            Check.True(CwMacroMarks.CwMacroCallsCq("CQ DE *", null), "no callsign set yet");
        }

        [Test] public static void What_does_more_than_send_is_not_repeated()
        {
            Check.False(CwMacroMarks.CwMacroDoesMore("CQ CQ DE {MYCALL} K"), "only sends");
            Check.True(CwMacroMarks.CwMacroDoesMore("CQ {LOG}"), "{LOG}");
            Check.True(CwMacroMarks.CwMacroDoesMore("CQ {WIPE}"), "{WIPE}");
            Check.True(CwMacroMarks.CwMacroDoesMore("CQ {MACROSET:Run}"), "{MACROSET}");
        }

        [Test] public static void Any_one_of_the_given_marks_is_enough()
        {
            Check.True(CwMacroMarks.UsesCwMacro("CQ {MYCALL}", "{HISCALL}", "{MYCALL}"), "second mark is there");
            Check.False(CwMacroMarks.UsesCwMacro("CQ {MYCALL}", "{HISCALL}", "!"), "none of them");
            Check.False(CwMacroMarks.UsesCwMacro("CQ {MYCALL}"), "no marks asked about");
            Check.True(CwMacroMarks.UsesCwMacro("5NN #", "#"), "the serial number mark");
        }

        [Test] public static void Cut_numbers_send_N_for_9()
        {
            Check.Equal("5NN", CwMacroMarks.CutNumbers("599"));
            Check.Equal("57N", CwMacroMarks.CutNumbers("579"));
            Check.Equal("55N", CwMacroMarks.CutNumbers("559"));
            Check.Equal("123", CwMacroMarks.CutNumbers("123"), "only the nines change");
            Check.Equal("", CwMacroMarks.CutNumbers(null));
        }

        [Test] public static void Short_serial_sends_T_for_0_and_N_for_9()
        {
            Check.Equal("TT3", CwMacroMarks.CutSerial("003"));
            Check.Equal("1TN", CwMacroMarks.CutSerial("109"));
            Check.Equal("12345678", CwMacroMarks.CutSerial("12345678"), "only 0 and 9 change");
            Check.Equal("", CwMacroMarks.CutSerial(null));
        }

        [Test] public static void A_short_text_is_not_cut_and_Yaesu_text_is_never_cut()
        {
            Check.True(CwRadio.SplitLongCwText("TS-590SG", new string('E', CwRadio.KyTextLimit)) == null, "Kenwood, exactly one command");
            Check.True(CwRadio.SplitLongCwText("IC-7610", new string('E', CwRadio.IcomCwTextLimit - 1)) == null, "Icom, exactly one command");
            Check.True(CwRadio.SplitLongCwText("FT-991A", new string('E', 500)) == null, "Yaesu plays a memory, the text is not cut");
            Check.True(CwRadio.SplitLongCwText("TS-590SG", null) == null, "nothing");
        }

        [Test] public static void A_long_text_is_cut_at_spaces_and_nothing_is_lost()
        {
            const string text = "cq cq cq de 4x1aa 4x1aa 4x1aa pse k {x} cq test de 4x1aa";
            // What goes out: capitals, and only the characters from space to Z.
            string sent = new string(text.ToUpper().Where(c => c >= ' ' && c <= 'Z').ToArray());
            foreach (string rig in new[] { "TS-590SG", "IC-7610", "Elecraft K3" })
            {
                var pieces = CwRadio.SplitLongCwText(rig, text);
                Check.True(pieces != null && pieces.Count > 1, rig + ": the text is cut");
                Check.Equal(sent, string.Concat(pieces), rig + ": the pieces together are the whole text");
                int size = CwRadio.CwChunkSizeFor(rig);
                for (int i = 0; i < pieces.Count; i++)
                {
                    Check.True(pieces[i].Length > 0 && pieces[i].Length <= size, rig + ": piece " + i + " fits in one command");
                    if (i < pieces.Count - 1)
                        Check.True(pieces[i].EndsWith(" "), rig + ": piece " + i + " ends at a space, not inside a word: [" + pieces[i] + "]");
                }
            }
        }

        [Test] public static void A_word_longer_than_one_command_is_cut_inside()
        {
            int size = CwRadio.CwChunkSizeFor("TS-590SG");
            var pieces = CwRadio.SplitLongCwText("TS-590SG", new string('E', size * 2 + 3));
            Check.Equal(3, pieces.Count);
            Check.Equal(size, pieces[0].Length);
            Check.Equal(size, pieces[1].Length);
            Check.Equal(3, pieces[2].Length);
        }

        [Test] public static void Keying_time_follows_the_speed()
        {
            // PARIS is 43 units without the gap after it; one unit lasts 1.2 / WPM seconds.
            Check.Near(43 * 1.2 / 20, CwRadio.CwKeyingTime("PARIS", 20).TotalSeconds, 1e-9, "20 WPM");
            Check.Near(43 * 1.2 / 40, CwRadio.CwKeyingTime("PARIS", 40).TotalSeconds, 1e-9, "40 WPM");
            Check.Near(43 * 1.2 / 5, CwRadio.CwKeyingTime("PARIS", 0).TotalSeconds, 1e-9, "a speed under 5 counts as 5");
            Check.Near(0, CwRadio.CwKeyingTime("", 20).TotalSeconds, 1e-9, "no text");
        }
    }
}
