namespace HolyLogger.Tests
{
    // THE RED STAR IN THE CLUSTER. A spotted callsign that is in the log gets a small red star when the
    // spot is on a band it was never worked on, or in a mode it was never worked in. Modes count in
    // three groups: CW, Phone, Digital.
    public static class ClusterStarTests
    {
        static WorkedOn Worked(params string[] bandThenMode)
        {
            var on = new WorkedOn();
            for (int i = 0; i < bandThenMode.Length; i += 2) on.Add(bandThenMode[i], bandThenMode[i + 1]);
            return on;
        }

        [Test] public static void Same_band_and_mode_has_no_star()
        {
            var on = Worked("20M", "CW");
            Check.False(on.IsNew("20M", "CW"), "20M CW again");
            Check.False(on.IsNew("20", "cw"), "the cluster writes the band without M");
            Check.False(on.IsNew("20m", "CW"), "or with a small m");
        }

        [Test] public static void A_new_band_has_a_star()
        {
            Check.True(Worked("20M", "CW").IsNew("15M", "CW"), "15M was never worked");
        }

        [Test] public static void A_new_mode_has_a_star()
        {
            var on = Worked("20M", "CW");
            Check.True(on.IsNew("20M", "SSB"), "never on phone");
            Check.True(on.IsNew("20M", "FT8"), "never on digital");
        }

        [Test] public static void Band_and_mode_are_each_looked_at_alone()
        {
            // His rule: a new band OR a new mode. 20M was worked and SSB was worked, so no star,
            // although 20M SSB together was not.
            Check.False(Worked("20M", "CW", "15M", "SSB").IsNew("20M", "SSB"), "band known, mode known");
        }

        [Test] public static void Modes_of_one_group_are_one_mode()
        {
            Check.False(Worked("20M", "FT8").IsNew("20M", "RTTY"), "both digital");
            Check.False(Worked("20M", "FT8").IsNew("20M", "DIGI"), "the cluster's DIGI");
            Check.False(Worked("40M", "SSB").IsNew("40M", "FM"), "both phone");
        }

        [Test] public static void A_spot_that_does_not_say_is_not_judged()
        {
            var on = Worked("20M", "CW");
            Check.False(on.IsNew("20M", ""), "no mode in the spot");
            Check.False(on.IsNew("", "CW"), "no band in the spot");
            Check.True(on.IsNew("", "SSB"), "no band, but the mode is new");
        }
    }
}
