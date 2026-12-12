using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // CONTEST RULES THAT NEED NO WINDOW: the modes of a contest, whether the mode now fits it,
    // what may be typed into each exchange field, and the label of each field.
    public static class ContestFieldsTests
    {
        static Contests.Contest WithModes(params string[] modes) { return new Contests.Contest { Modes = modes.ToList() }; }

        [Test] public static void The_modes_of_a_contest()
        {
            Check.Equal("SSB,CW", string.Join(",", ContestFields.ContestModeList(WithModes(" ssb ", "CW", "Mixed", "", null, "cw"))));
            Check.Equal("SSB,CW,FM,RTTY", string.Join(",", ContestFields.ContestModeList(WithModes("ALL"))));
            Check.Equal(0, ContestFields.ContestModeList(null).Count, "no contest");
            Check.Equal(0, ContestFields.ContestModeList(new Contests.Contest()).Count, "a contest with no mode list");
        }

        [Test] public static void The_mode_choices_start_with_SSB_and_end_with_leave_as_is()
        {
            var choices = ContestFields.ContestModeChoices(WithModes("CW", "RTTY", "SSB"));
            Check.Equal("SSB,CW,RTTY,LEAVE", string.Join(",", choices.Select(c => c.Key)));
            Check.Equal("Leave as is", choices.Last().Value);
            Check.Equal("LEAVE", ContestFields.ContestModeChoices(null).Single().Key, "no contest: only leave as is");
        }

        [Test] public static void Does_the_mode_now_fit_the_contest_mode()
        {
            Check.True(ContestFields.ContestModeMatches("SSB", "usb"), "USB is SSB");
            Check.True(ContestFields.ContestModeMatches("SSB", " LSB "), "LSB is SSB");
            Check.True(ContestFields.ContestModeMatches("SSB", "SSB"), "SSB");
            Check.False(ContestFields.ContestModeMatches("SSB", "CW"), "CW is not SSB");
            Check.True(ContestFields.ContestModeMatches("CW", "cw"), "CW");
            Check.False(ContestFields.ContestModeMatches("CW", ""), "no mode now");
            Check.False(ContestFields.ContestModeMatches("CW", null), "nothing");
            Check.True(ContestFields.ContestModeMatches("DIGITAL", "FT8"), "FT8 is digital");
            Check.True(ContestFields.ContestModeMatches("DIGITAL", "RTTY"), "RTTY is digital");
            foreach (string voiceOrCw in new[] { "SSB", "CW", "FM", "AM" })
                Check.False(ContestFields.ContestModeMatches("DIGITAL", voiceOrCw), voiceOrCw + " is not digital");
        }

        [Test] public static void Only_a_distance_contest_shows_a_score()
        {
            Check.True(ContestFields.ContestHasScore(new Contests.Contest { Score = "distance_sum" }), "distance sum");
            Check.False(ContestFields.ContestHasScore(new Contests.Contest { Score = "POINTS" }), "another kind");
            Check.False(ContestFields.ContestHasScore(new Contests.Contest()), "none");
            Check.False(ContestFields.ContestHasScore(null), "no contest");
        }

        [Test] public static void A_UTC_time_may_be_typed_digit_by_digit()
        {
            foreach (string ok in new[] { "", "0", "2", "23", "235", "2359", "0000", "1" })
                Check.True(ContestFields.IsPartialUtcTime(ok), "[" + ok + "]");
            foreach (string bad in new[] { "3", "24", "236", "2360", "12345", "1A", "12:3" })
                Check.False(ContestFields.IsPartialUtcTime(bad), "[" + bad + "]");
        }

        static bool Allowed(string field, string typed, Contests.Contest contest = null)
        {
            return ContestFields.ContestFieldRule(field, contest)(typed);
        }

        [Test] public static void What_may_be_typed_into_each_exchange_field()
        {
            Check.True(Allowed("CQ_ZONE", "40"), "zone 40");
            Check.False(Allowed("CQ_ZONE", "41"), "zone 41");
            Check.False(Allowed("CQ_ZONE", "4A"), "a letter in a zone");
            Check.True(Allowed("CQ_ZONE", ""), "nothing yet");
            Check.True(Allowed("itu_zone", "90"), "ITU 90");
            Check.False(Allowed("ITU_ZONE", "91"), "ITU 91");
            Check.False(Allowed("ITU_ZONE", "IARC"), "letters in an ITU zone");
            Check.True(Allowed("AGE", "00"), "age not told");
            Check.False(Allowed("AGE", "100"), "three digits of age");
            Check.True(Allowed("RST", "599"), "599");
            Check.False(Allowed("RST", "5999"), "four digits of report");
            Check.False(Allowed("RS", "5N"), "a letter in a report");
            Check.True(Allowed("PRECEDENCE", "A"), "precedence A");
            Check.False(Allowed("PRECEDENCE", "C"), "precedence C");
            Check.False(Allowed("PRECEDENCE", "AB"), "two letters of precedence");
            Check.True(Allowed("CONTINENT", "E"), "E, on the way to EU");
            Check.True(Allowed("CONTINENT", "EU"), "EU");
            Check.False(Allowed("CONTINENT", "EX"), "EX");
            Check.True(Allowed("NAME", "JEAN-LUC"), "a name with a dash");
            Check.False(Allowed("NAME", "DAN1"), "a digit in a name");
            Check.True(Allowed("AGE_GROUP", "YOUTH YL"), "youth YL");
            Check.True(Allowed("CALLSIGN", "4X1AA/P"), "a callsign with a stroke");
            Check.False(Allowed("CALLSIGN", "4X1AA-P"), "a callsign with a dash");
            Check.True(Allowed("IOTA_REF", "EU-005"), "IOTA");
            Check.False(Allowed("IOTA_REF", "EU/005"), "IOTA with a stroke");
            Check.True(Allowed("SOTA_REF", "4X/HG-001"), "SOTA");
            Check.True(Allowed("ARRL_SECTION", "EMA"), "any other field: letters and digits");
            Check.False(Allowed("ARRL_SECTION", "E-MA"), "any other field: no dash");
            Check.True(Allowed("UTC_TIME", "2359"), "time");
            Check.False(Allowed("UTC_TIME", "2400"), "time 2400");
        }

        [Test] public static void An_RST_report_takes_only_digits_a_plus_and_N_for_9()
        {
            Check.True(ContestFields.RstAfterTyping("5N", true) == "59", "5N");
            Check.True(ContestFields.RstAfterTyping("5nN", false) == "599", "5nN");
            foreach (string ok in new[] { "", "5", "57", "+", "+2", "+20", "59+", "59+2", "59+20" })
                Check.True(ContestFields.RstAfterTyping(ok, true) == ok, "voice [" + ok + "]");
            foreach (string bad in new[] { "A", "5A", "599", "-1", "57+10", "+200", "5 ", "5\n" })
                Check.True(ContestFields.RstAfterTyping(bad, true) == null, "voice [" + bad + "]");
            foreach (string ok in new[] { "5", "57", "599", "+05", "-", "-1", "-12" })
                Check.True(ContestFields.RstAfterTyping(ok, false) == ok, "CW and data [" + ok + "]");
            foreach (string bad in new[] { "5999", "5T9", "-123", "5-9", "--1", "XYZ" })
                Check.True(ContestFields.RstAfterTyping(bad, false) == null, "CW and data [" + bad + "]");
        }

        [Test] public static void An_RST_report_goes_into_the_log_whole()
        {
            Check.True(ContestFields.RstForLog("+20", true) == "59+20", "+20 on voice");
            Check.True(ContestFields.RstForLog("59+", true) == "59", "59+ left unfinished");
            Check.True(ContestFields.RstForLog("+", true) == "59", "a lone +");
            Check.True(ContestFields.RstForLog("57", true) == "57", "57");
            Check.True(ContestFields.RstForLog("599", false) == "599", "599");
            Check.True(ContestFields.RstForLog("+05", false) == "+05", "FT8 +05");
            Check.True(ContestFields.RstForLog("-12", false) == "-12", "FT8 -12");
        }

        [Test] public static void Fields_checked_in_another_place_have_no_typing_rule()
        {
            foreach (string field in new[] { "GRID", "HOLYLAND_AREA", "SERIAL", " serial " })
                Check.True(ContestFields.ContestFieldRule(field, null) == null, field);
        }

        [Test] public static void In_a_contest_with_HQ_stations_the_ITU_box_takes_letters_too()
        {
            var hq = new Contests.Contest { Exchange = new Dictionary<string, List<string>> { { "sent_HQ", new List<string> { "RST", "IARU_HQ_ABBREVIATION" } } } };
            Check.True(Allowed("ITU_ZONE", "IARC", hq), "an HQ name");
            Check.True(Allowed("ITU_ZONE", "39", hq), "a zone");
            Check.False(Allowed("ITU_ZONE", "IA-RC", hq), "a dash");
        }

        [Test] public static void The_serial_field_and_the_labels_of_the_fields()
        {
            Check.True(ContestFields.IsSerialField(" serial "), "serial");
            Check.False(ContestFields.IsSerialField("STATE_OR_SERIAL"), "state or serial is another field");
            Check.False(ContestFields.IsSerialField(null), "nothing");

            string label; double width;
            ContestFields.ContestFieldUi("cq_zone", out label, out width);
            Check.Equal("CQ Zone", label); Check.Equal(52.0, width);
            ContestFields.ContestFieldUi("HOLYLAND_AREA", out label, out width);
            Check.Equal("Holyland Square", label); Check.Equal(100.0, width);
            ContestFields.ContestFieldUi("PROVINCE", out label, out width);
            Check.Equal("State/Prov", label); Check.Equal(72.0, width);
            ContestFields.ContestFieldUi("Something_New", out label, out width);
            Check.Equal("Something_New", label, "an unknown field shows its own name"); Check.Equal(70.0, width);
        }
    }
}
