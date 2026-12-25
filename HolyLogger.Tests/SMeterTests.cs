namespace HolyLogger.Tests
{
    // The main window's S meter: which radios have it, and the number in the radio's answer.
    public static class SMeterTests
    {
        static void Reads(string rig, string answer, string shown)
        {
            SMeterRadio r = SMeterRadio.For(rig);
            Check.True(r != null, rig);
            int? v = r.ValueIn(answer);
            Check.Equal(shown, v.HasValue ? r.Text(v.Value) : null, rig);
        }

        [Test] public static void S_meter_answers_are_understood()
        {
            Reads("FT-891", "SM0130", "S9");
            Reads("FT-891", "SM0000", "S0");
            Reads("FT-710", "SM0172000", "+20");
            Reads("IC-7300", "15 02 01 20", "S9");
            Reads("IC-7610-DATA", "15 02 02 41", "+60");
            Reads("IC-706 MKIIG", "15 02 01 13", "S7");
            Reads("FT-857", "87", "S7");
            Reads("FT-817", "0B", "+20");
            Reads("FTDX101D", "SM0160", "S9");
            Reads("FTDX10", "SM0130", "S9");
            Reads("TS-590", "SM00015", "S9");
            Reads("TS-480", "SM00020", "+60");
            Reads("TS-890S", "SM0035", "S9");
            Reads("Elecraft K3", "SM0006", "S9");
        }

        [Test] public static void S_meter_every_radio_in_the_manual_has_it()
        {
            string manual = System.IO.File.ReadAllText(System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("HOLY_SRC"), "Help", "UserManual.md"));
            string part = manual.Substring(manual.IndexOf("## Radios with the S meter"));
            part = part.Substring(0, part.IndexOf("With any other radio"));
            int seen = 0;
            foreach (string line in part.Split('\n'))
            {
                int colon = line.IndexOf(":**");
                if (colon < 0) continue;
                foreach (string rig in line.Substring(colon + 3).Split(',')) { seen++; Check.True(SMeterRadio.For(rig.Trim()) != null, rig); }
            }
            Check.True(seen > 50, "the list was found");
        }

        [Test] public static void S_meter_not_an_answer()
        {
            foreach (string rig in new[] { "FT-891", "IC-7300", "TS-590", "Elecraft K3", "FT-817" })
                foreach (string bad in new[] { null, "?", "", "SM0", "15 02", "SM0abcd" })
                    Check.True(SMeterRadio.For(rig).ValueIn(bad) == null, rig + ": " + bad);
        }

        [Test] public static void S_meter_no_bar_for_a_radio_that_does_not_tell_it()
        {
            foreach (string rig in new[] { "IC-706", "IC-706 MKII", "IC-735", "IC-756", "IC-775", "IC-78", "IC-781", "IC-725", "TS-440", "FT-747", "FT-1000 MP", "Kenwood", "HRD", "", null })
                Check.True(SMeterRadio.For(rig) == null, rig);
        }
    }
}
