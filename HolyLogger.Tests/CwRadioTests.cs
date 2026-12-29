using System;
using System.Linq;
using System.Text;

namespace HolyLogger.Tests
{
    // WHAT EACH RADIO IS TOLD FOR CW. These commands go straight to a transmitter, and nobody here
    // owns every radio on the list - so the text of each command is pinned down here, against the
    // makers' documents quoted in CwRadio.cs. A change to one family must not move another.
    public static class CwRadioTests
    {
        // An Icom's address comes from OmniRig's own rig file when there is one, so the tests ask
        // for it instead of assuming it.
        static string Icom(string rig) { return CwRadio.GetIcomCivAddress(rig); }

        [Test] public static void The_model_name_is_cut_out_of_OmniRigs_name()
        {
            Check.Equal("IC9700SAT", RadioName.VoiceModelKey("IC-9700-SAT"));
            Check.Equal("FT891WA2FZW", RadioName.VoiceModelKey("FT-891 - WA2FZW"));
            Check.Equal("FTDX3000", RadioName.VoiceModelKey("FTdx3000"));
            Check.Equal("K3", RadioName.VoiceModelKey("Elecraft K3"));
            Check.Equal("", RadioName.VoiceModelKey(null));
            Check.Equal("", RadioName.VoiceModelKey("   "));
        }

        [Test] public static void Kenwood_and_Elecraft_are_keyed_by_KY_and_Yaesu_is_not()
        {
            foreach (string rig in new[] { "TS-590SG", "TS-890", "TS-2000", "Elecraft K3", "Elecraft K4", "Elecraft KX2", "Elecraft KX3", "K3", "kx3" })
                Check.True(CwRadio.KeyedByKyCommand(rig), rig + " is keyed by KY");
            foreach (string rig in new[] { "FT-991A", "FTDX101D", "FT-710", "IC-7610", "Elecraft K2", "", null })
                Check.False(CwRadio.KeyedByKyCommand(rig), (rig ?? "(nothing)") + " is not keyed by KY");
        }

        [Test] public static void Which_radios_can_be_keyed_at_all()
        {
            foreach (string rig in new[] { "IC-7610", "IC-7300", "TS-590SG", "Elecraft K3", "FT-991A", "FT-891", "FTDX10", "FTDX101D", "FT-710" })
                Check.True(CwRadio.CanKeyCw(rig), rig + " can be keyed");
            foreach (string rig in new[] { "", null, "FT-817", "FT-857", "Some Unknown Radio" })
                Check.False(CwRadio.CanKeyCw(rig), (rig ?? "(nothing)") + " cannot be keyed");
        }

        [Test] public static void Icoms_without_the_CW_command_are_refused_but_keep_their_address()
        {
            // The IC-718 and IC-7200 are Icoms, but their own command tables have no command 17.
            foreach (string rig in new[] { "IC-718", "IC-7200" })
            {
                Check.Equal(null, CwRadio.IcomCwAddress(rig), rig + " CW address");
                Check.Equal(null, CwRadio.BuildCwSendCommand(rig, "CQ"), rig + " send command");
                Check.Equal(null, CwRadio.BuildCwStopCommand(rig), rig + " stop command");
            }
        }

        [Test] public static void Icom_text_is_command_17_with_the_letters_as_bytes()
        {
            string a = Icom("IC-7610");
            Check.True(a != null && a.Length == 2, "IC-7610 has a two-digit address");
            Check.Equal("FE FE " + a + " E0 17 43 51 FD", CwRadio.BuildCwSendCommand("IC-7610", "CQ"));
            Check.Equal("FE FE " + a + " E0 17 43 51 FD", CwRadio.BuildCwChunkCommand("IC-7610", "cq"));       // capitals
            Check.Equal("FE FE " + a + " E0 17 43 51 20 34 5A FD", CwRadio.BuildCwSendCommand("IC-7610", "CQ 4z"));
            Check.Equal("FE FE " + a + " E0 17 FF FD", CwRadio.BuildCwStopCommand("IC-7610"));
            // the same radio under OmniRig's other names for it
            Check.Equal(a, Icom("IC-7610-DATA"));
        }

        [Test] public static void Icom_text_is_cut_at_30_letters_and_odd_characters_are_left_out()
        {
            string a = Icom("IC-7300");
            string forty = new string('E', 40);
            string sent = CwRadio.BuildCwSendCommand("IC-7300", forty);
            Check.Equal(30, sent.Split(' ').Count(x => x == "45"), "letters sent out of 40");
            Check.Equal("FE FE " + a + " E0 17 41 42 FD", CwRadio.BuildCwSendCommand("IC-7300", "a{b}~"));      // { } ~ are not CW
            Check.Equal(null, CwRadio.BuildCwSendCommand("IC-7300", "{}~"));
            Check.Equal(null, CwRadio.BuildCwChunkCommand("IC-7300", ""));
            Check.Equal(null, CwRadio.BuildCwChunkCommand("IC-7300", null));
        }

        [Test] public static void KY_text_is_padded_to_24_for_a_message_and_not_padded_for_typing()
        {
            Check.Equal("KY " + "CQ".PadRight(24) + ";", CwRadio.BuildCwSendCommand("TS-590SG", "cq"));
            Check.Equal("KY " + new string('E', 24) + ";", CwRadio.BuildCwSendCommand("Elecraft K3", new string('e', 40)));
            Check.Equal("KY CQ;", CwRadio.BuildCwChunkCommand("TS-590SG", "cq"));       // typing: no padding, or words would break
            Check.Equal(null, CwRadio.BuildCwStopCommand("TS-590SG"));
        }

        // + AR, = BT, ] SK, [ AS - each maker's own spelling, out of its CAT manual.
        [Test] public static void AR_BT_SK_and_AS_in_each_radios_own_spelling()
        {
            Check.Equal("TU _ [ > <", CwRadio.SignsForRadio("TS-590SG", "TU + = ] ["), "Kenwood");
            Check.Equal("TU _ [ > <", CwRadio.SignsForRadio("TS-480", "TU + = ] ["), "TS-480");
            Check.Equal("TU + =  ", CwRadio.SignsForRadio("TS-2000", "TU + = ] ["), "TS-2000 has no signs for SK and AS");
            Check.Equal("TU + = * %", CwRadio.SignsForRadio("Elecraft K3", "TU + = ] ["), "Elecraft");
            Check.Equal("TU + = ^SK ^AS", CwRadio.SignsForRadio("IC-7610", "TU + = ] ["), "Icom");
            Check.Equal("TU^SK DE", CwRadio.SignsForRadio("IC-7610", "TU]DE"), "Icom: what follows is not joined on");
            Check.Equal("KM5TU + = ;", CwRadio.BuildYaesuCwCommands("FT-991A", "TU + = ]")[0], "Yaesu");

            string a = CwRadio.GetIcomCivAddress("IC-7610");
            Check.Equal("FE FE " + a + " E0 17 5E 53 4B FD", CwRadio.BuildCwSendCommand("IC-7610", "]"));
            Check.Equal("FE FE " + a + " E0 17 2B FD", CwRadio.BuildCwChunkCommand("IC-7610", "+"));
            Check.Equal("KY >;", CwRadio.BuildCwChunkCommand("TS-890", "]"));

            foreach (string rig in new[] { "IC-7610", "TS-590SG", "TS-990", "Elecraft K4", "K3" })
                Check.True(CwRadio.CanSendSkAndAs(rig), rig + " can");
            foreach (string rig in new[] { "TS-2000", "FT-991A", "FTDX10", "Some Unknown Radio", null })
                Check.False(CwRadio.CanSendSkAndAs(rig), rig + " cannot");
        }

        // 27 letters, a space and ] are 29 as typed and 31 as an Icom gets them: one command would lose the K.
        [Test] public static void A_text_that_grows_past_one_command_is_cut_in_pieces()
        {
            var pieces = CwRadio.SplitLongCwText("IC-7610", new string('E', 27) + " ]");
            Check.True(pieces != null, "it goes in pieces");
            Check.Equal(new string('E', 27) + " ]", string.Concat(pieces));
            Check.True(CwRadio.SplitLongCwText("TS-590SG", new string('E', 22) + " ]") == null, "a Kenwood's sign is one character");
        }

        [Test] public static void The_four_signs_are_shown_by_name()
        {
            Check.Equal("TEST <AR> <BT> <SK><AS>", CwRadio.ShownSigns("TEST + = ]["));
            Check.Equal("CQ DE 4Z5SL/P K", CwRadio.ShownSigns("CQ DE 4Z5SL/P K"));
            Check.Equal("", CwRadio.ShownSigns(null));
            Check.Equal("<AR> {RUN:a+b} {CALL}", CwRadio.ShownSigns("+ {RUN:a+b} {CALL}"), "a name in braces is left alone");
            Check.Equal("TU + = ] [ {CALL}", CwMacroMarks.SignsFromLongForms("TU {AR} {BT} {SK} {AS} {CALL}"), "the long forms");
        }

        [Test] public static void The_four_signs_have_their_own_Morse()
        {
            string p;
            Check.True(CwSendMonitorWindow.TryGetMorse('+', out p), "+ has Morse"); Check.Equal(".-.-.", p, "AR");
            Check.True(CwSendMonitorWindow.TryGetMorse('=', out p), "= has Morse"); Check.Equal("-...-", p, "BT");
            Check.True(CwSendMonitorWindow.TryGetMorse(']', out p), "] has Morse"); Check.Equal("...-.-", p, "SK");
            Check.True(CwSendMonitorWindow.TryGetMorse('[', out p), "[ has Morse"); Check.Equal(".-...", p, "AS");
        }

        [Test] public static void Yaesu_writes_memory_5_and_plays_it()
        {
            string[] c = CwRadio.BuildYaesuCwCommands("FT-991A", "cq test");
            Check.Equal(2, c.Length, "commands for a Yaesu");
            Check.Equal("KM5CQ TEST;", c[0]);
            Check.Equal("KY5;", c[1]);
            // the FTDX101 and FT-710 play it with a two-part number
            Check.Equal("KY05;", CwRadio.BuildYaesuCwCommands("FTDX101D", "cq")[1]);
            Check.Equal("KY05;", CwRadio.BuildYaesuCwCommands("FT-710", "cq")[1]);
            // 50 characters is all the memory holds
            Check.Equal("KM5" + new string('E', 50) + ";", CwRadio.BuildYaesuCwCommands("FT-891", new string('e', 80))[0]);
            Check.Equal(null, CwRadio.BuildYaesuCwCommands("TS-590SG", "cq"));
            Check.Equal(null, CwRadio.BuildYaesuCwCommands("FT-991A", ""));
            Check.Equal(null, CwRadio.BuildCwSendCommand("FT-991A", "CQ"));              // no one-step command on a Yaesu
        }

        static string Range(string rig) { int lo, hi; CwRadio.CwSpeedRange(rig, out lo, out hi); return lo + "-" + hi; }

        [Test] public static void Each_maker_has_its_own_speed_limits()
        {
            Check.Equal("4-60", Range("TS-590SG"));
            Check.Equal("4-60", Range("TS-890"));
            Check.Equal("10-60", Range("TS-480"));
            Check.Equal("10-60", Range("TS-2000"));
            Check.Equal("4-60", Range("FT-991A"));
            Check.Equal("8-50", Range("Elecraft K3"));
            Check.Equal("8-100", Range("Elecraft K4"));
            Check.Equal("6-48", Range("IC-7610"));
            Check.Equal("0-0", Range("Some Unknown Radio"));
            Check.Equal("0-0", Range(null));
        }

        [Test] public static void Speed_commands_keep_inside_the_radios_limits()
        {
            Check.Equal("KS025;", CwRadio.BuildCwSpeedCommand("TS-590SG", 25));
            Check.Equal("KS004;", CwRadio.BuildCwSpeedCommand("TS-590SG", 1));
            Check.Equal("KS060;", CwRadio.BuildCwSpeedCommand("FT-991A", 99));
            Check.Equal("KS010;", CwRadio.BuildCwSpeedCommand("TS-480", 5));
            Check.Equal("KS050;", CwRadio.BuildCwSpeedCommand("Elecraft K3", 70));
            Check.Equal("KS070;", CwRadio.BuildCwSpeedCommand("Elecraft K4", 70));
            Check.Equal(null, CwRadio.BuildCwSpeedCommand("Some Unknown Radio", 20));

            string a = Icom("IC-7610");
            Check.Equal("FE FE " + a + " E0 14 0C 00 00 FD", CwRadio.BuildCwSpeedCommand("IC-7610", 6));
            Check.Equal("FE FE " + a + " E0 14 0C 02 55 FD", CwRadio.BuildCwSpeedCommand("IC-7610", 48));
            Check.Equal("FE FE " + a + " E0 14 0C 00 00 FD", CwRadio.BuildCwSpeedCommand("IC-7610", 2));
            Check.Equal("FE FE " + a + " E0 14 0C 02 55 FD", CwRadio.BuildCwSpeedCommand("IC-7610", 60));
        }

        [Test] public static void Asking_the_speed_uses_the_makers_read_command()
        {
            int len; string end;
            Check.Equal("KS;", CwRadio.BuildCwSpeedReadCommand("TS-590SG", out len, out end));
            Check.Equal(";", end);
            Check.Equal("FE FE " + Icom("IC-7610") + " E0 14 0C FD", CwRadio.BuildCwSpeedReadCommand("IC-7610", out len, out end));
            Check.Equal(16, len, "length of an Icom's answer");
            Check.Equal(null, CwRadio.BuildCwSpeedReadCommand("Some Unknown Radio", out len, out end));
        }

        static byte[] Hex(string spaced) { return spaced.Split(' ').Select(x => Convert.ToByte(x, 16)).ToArray(); }

        [Test] public static void Every_Icom_speed_set_is_read_back_as_the_same_speed()
        {
            string a = Icom("IC-7610");
            for (int wpm = 6; wpm <= 48; wpm++)
            {
                // what the radio answers is what it was sent, addressed the other way round
                string[] sent = CwRadio.BuildCwSpeedCommand("IC-7610", wpm).Split(' ');
                byte[] answer = Hex("FE FE E0 " + a + " 14 0C " + sent[6] + " " + sent[7] + " FD");
                Check.Equal(wpm, CwRadio.CwSpeedFromReply(answer), "speed read back");
            }
        }

        [Test] public static void A_KS_answer_is_read_and_rubbish_is_zero()
        {
            Check.Equal(25, CwRadio.CwSpeedFromReply(Encoding.ASCII.GetBytes("KS025;")));
            // OmniRig hands the answer over as an array of numbers, not always as bytes
            Check.Equal(25, CwRadio.CwSpeedFromReply(Encoding.ASCII.GetBytes("KS025;").Select(b => (object)(int)b).ToArray()));
            Check.Equal(0, CwRadio.CwSpeedFromReply(Encoding.ASCII.GetBytes("KSxx5;")));
            Check.Equal(0, CwRadio.CwSpeedFromReply(Encoding.ASCII.GetBytes("?;")));
            Check.Equal(0, CwRadio.CwSpeedFromReply(new byte[0]));
            Check.Equal(0, CwRadio.CwSpeedFromReply(null));
        }

        [Test] public static void Which_radios_have_a_break_in_button()
        {
            Check.Equal("ICOM", CwRadio.BreakInFamily("IC-7610"));
            Check.Equal("TS590", CwRadio.BreakInFamily("TS-590SG"));
            Check.Equal("TS890", CwRadio.BreakInFamily("TS-890"));
            Check.Equal("TS990", CwRadio.BreakInFamily("TS-990"));
            Check.Equal("YAESU", CwRadio.BreakInFamily("FT-991A"));
            Check.Equal(null, CwRadio.BreakInFamily("Elecraft K3"));
            Check.Equal(null, CwRadio.BreakInFamily(null));
        }

        // THE PROGRAM SETS THE SPEED, OR THE RADIO'S KNOB WHEN HE TURNS IT (his rule, 2026-12-29).
        static readonly DateTime T0 = new DateTime(2026, 12, 29, 9, 0, 0, DateTimeKind.Utc);

        static string Hear(CwSpeedKeeper k, int wpm, double at, bool icom = true)
        {
            bool back;
            int counts = k.Heard(wpm, T0.AddSeconds(at), icom, out back);
            return counts + (back ? " back" : "");
        }

        [Test] public static void A_radio_that_lets_go_of_the_speed_gets_it_again()
        {
            foreach (int knob in new[] { 0, 20 })           // not known yet, and known
            {
                var k = new CwSpeedKeeper { Knob = knob };
                Check.Equal("22", Hear(k, 22, 0), "before anything was sent");
                Check.Equal(knob, k.Knob, "what a radio says before that is not its knob");
                k.Set(22, T0);
                Check.Equal("22", Hear(k, 20, 1), "an answer that was on its way");
                Check.Equal("22", Hear(k, 22, 3), "it took it");
                Check.Equal("22 back", Hear(k, 20, 60), "fell back");
                Check.Equal("22", Hear(k, 22, 61), "taken again");
                Check.Equal("22 back", Hear(k, 20, 90), "and once more");
                Check.Equal(20, k.Knob, "where the knob was left");
            }
        }

        [Test] public static void The_radios_own_knob_is_respected()
        {
            var k = new CwSpeedKeeper { Knob = 20 };
            k.Set(22, T0);
            Check.Equal("22", Hear(k, 22, 3), "sent");
            Check.Equal("22 back", Hear(k, 20, 60), "the first touch: the radio jumps to the knob");
            Check.Equal("18", Hear(k, 18, 63), "he goes on turning");
            Check.Equal("20", Hear(k, 20, 70), "now the knob has the word");
            Check.Equal("25", Hear(k, 25, 80), "all the way");
            Check.Equal(25, k.Knob, "remembered");
            k.Set(24, T0.AddSeconds(100));
            Check.Equal("24 back", Hear(k, 25, 120), "after the wheel the program has it again");
        }

        [Test] public static void A_radio_that_will_not_take_the_speed_is_left_alone()
        {
            var k = new CwSpeedKeeper { Knob = 20 };
            k.Set(22, T0);
            for (int i = 1; i <= 3; i++) Check.Equal("22 back", Hear(k, 20, i * 10), "try " + i);
            Check.Equal("20", Hear(k, 20, 40), "enough");
            var kenwood = new CwSpeedKeeper { Knob = 20 };
            kenwood.Set(22, T0);
            Check.Equal("20", Hear(kenwood, 20, 10, false), "not an Icom: its word is taken");
        }
    }
}
