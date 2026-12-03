using System;

namespace HolyLogger.Tests
{
    // WHAT EACH RADIO IS TOLD TO PLAY ITS OWN VOICE MEMORIES (Msg1-4 in SSB). The text of every
    // command is pinned down here, so a change for one maker cannot move another.
    public static class VoiceRadioTests
    {
        static string[] Messages(string rig) { return VoiceRadio.VoiceProfileFor(rig).MessageCommands; }
        static string Stop(string rig) { return VoiceRadio.VoiceProfileFor(rig).StopCommand; }

        [Test] public static void Icom_voice_memories_are_command_28_00()
        {
            foreach (string rig in new[] { "IC-705", "IC-7300", "IC-7610", "IC-9700", "IC-7760", "IC-9700-SAT" })
            {
                string a = CwRadio.GetIcomCivAddress(rig);
                Check.True(a != null && a.Length == 2, rig + " has a two-digit address");
                string head = "FE FE " + a + " E0 28 00 ";
                string[] m = Messages(rig);
                Check.Equal(4, m.Length, rig + " message count");
                Check.Equal(head + "01 FD", m[0], rig + " message 1");
                Check.Equal(head + "02 FD", m[1], rig + " message 2");
                Check.Equal(head + "03 FD", m[2], rig + " message 3");
                Check.Equal(head + "04 FD", m[3], rig + " message 4");
                Check.Equal(head + "00 FD", Stop(rig), rig + " stop");
            }
        }

        [Test] public static void Yaesu_voice_memories_are_PB_with_two_digits()
        {
            foreach (string rig in new[] { "FT-710", "FT-891", "FT-891 - WA2FZW", "FT-991A", "FTDX10", "FTDX101D", "FTdx3000" })
            {
                Check.Equal("PB01;|PB02;|PB03;|PB04;", string.Join("|", Messages(rig)), rig);
                Check.Equal("PB00;", Stop(rig), rig + " stop");
            }
        }

        [Test] public static void Kenwood_TS590_has_four_messages_and_TS480_has_three()
        {
            Check.Equal("PB1;|PB2;|PB3;|PB4;", string.Join("|", Messages("TS-590SG")));
            Check.Equal("PB0;", Stop("TS-590SG"));

            string[] ts480 = Messages("TS-480");
            Check.Equal("PB1;", ts480[0]);
            Check.Equal("PB2;", ts480[1]);
            Check.Equal("PB3;", ts480[2]);
            Check.Equal(null, ts480[3], "the TS-480 has no fourth message");
            Check.Equal("PB0;", Stop("TS-480"));
        }

        [Test] public static void Elecraft_K4_uses_PB_and_K3_presses_its_own_keys()
        {
            Check.Equal("PB1;|PB2;|PB3;|PB4;", string.Join("|", Messages("Elecraft K4")));
            Check.Equal("PB0;", Stop("Elecraft K4"));

            Check.Equal("SWT21;|SWT31;|SWT35;|SWT39;", string.Join("|", Messages("Elecraft K3")));
            Check.Equal(null, Stop("Elecraft K3"), "the K3 has no stop command");
        }

        [Test] public static void A_radio_that_is_not_on_the_list_gets_nothing()
        {
            foreach (string rig in new[] { null, "", "   ", "IC-718", "IC-7200", "FT-817", "TS-2000", "Some Unknown Radio" })
                Check.True(VoiceRadio.VoiceProfileFor(rig) == null, (rig ?? "(nothing)") + " has no voice commands");
        }
    }
}
