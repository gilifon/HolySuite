using System;
using System.Collections.Generic;
using System.Linq;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE RULES THE WHOLE PROGRAM LEANS ON. Each of these is asked in many places - the import, the
    // Log Fixer, Remove Duplicates, the entry form - so a slip in one of them shows up everywhere.
    public static class CallsignTests
    {
        [Test] public static void Base_drops_a_stroke_after_the_callsign()
        {
            Check.Equal("4Z5SL", CallsignIdentity.Base("4Z5SL/M"));
            Check.Equal("4Z5SL", CallsignIdentity.Base("4Z5SL/P"));
            Check.Equal("4Z5SL", CallsignIdentity.Base("4Z5SL/QRP"));
            Check.Equal("4Z5SL", CallsignIdentity.Base("4Z5SL/2"));
            Check.Equal("OK1DL", CallsignIdentity.Base("OK1DL"));
        }

        [Test] public static void Base_keeps_a_country_prefix_in_front()
        {
            Check.Equal("4X/OK1DL", CallsignIdentity.Base("4X/OK1DL"));
            Check.Equal("4X/OK1DL", CallsignIdentity.Base("4X/OK1DL/P"));
        }

        [Test] public static void Base_of_nothing_is_empty_and_spaces_are_trimmed()
        {
            Check.Equal("", CallsignIdentity.Base(null));
            Check.Equal("", CallsignIdentity.Base("   "));
            Check.Equal("4Z5SL", CallsignIdentity.Base("  4Z5SL/M "));
        }

        [Test] public static void Same_ignores_strokes_and_letter_case()
        {
            Check.True(CallsignIdentity.Same("4Z5SL/M", "4z5sl"), "4Z5SL/M and 4z5sl");
            Check.True(CallsignIdentity.Same("4Z5SL/P", "4Z5SL/M"), "4Z5SL/P and 4Z5SL/M");
        }

        [Test] public static void Same_does_not_join_a_visitor_with_his_home_callsign()
        {
            Check.False(CallsignIdentity.Same("4X/OK1DL", "OK1DL"), "4X/OK1DL and OK1DL");
            Check.False(CallsignIdentity.Same("4Z5SL", "4Z5SM"), "4Z5SL and 4Z5SM");
        }

        [Test] public static void LooksLikeCallsign_tells_a_callsign_from_a_user_name()
        {
            Check.True(CallsignIdentity.LooksLikeCallsign("4Z5SL"), "4Z5SL");
            Check.True(CallsignIdentity.LooksLikeCallsign("4X/OK1DL/P"), "4X/OK1DL/P");
            Check.True(CallsignIdentity.LooksLikeCallsign("w1aw"), "w1aw");
            Check.False(CallsignIdentity.LooksLikeCallsign("dan_k"), "dan_k");
            Check.False(CallsignIdentity.LooksLikeCallsign("4X"), "4X");
            Check.False(CallsignIdentity.LooksLikeCallsign(""), "empty");
            Check.False(CallsignIdentity.LooksLikeCallsign(null), "null");
        }

        [Test] public static void HasOnlyCallsignCharacters_catches_damage()
        {
            Check.True(CallsignIdentity.HasOnlyCallsignCharacters("4Z5SL/M"), "4Z5SL/M");
            Check.True(CallsignIdentity.HasOnlyCallsignCharacters(" 4z5sl "), "4z5sl with spaces around");
            Check.False(CallsignIdentity.HasOnlyCallsignCharacters("4Z5 SL"), "a space inside");
            Check.False(CallsignIdentity.HasOnlyCallsignCharacters("[4Z5SL]"), "brackets");
            Check.False(CallsignIdentity.HasOnlyCallsignCharacters(""), "empty");
            Check.False(CallsignIdentity.HasOnlyCallsignCharacters(null), "null");
        }

        [Test] public static void HasCallsignShape_accepts_long_special_event_calls()
        {
            Check.True(CallsignIdentity.HasCallsignShape("LZ1771SDG"), "LZ1771SDG");
            Check.True(CallsignIdentity.HasCallsignShape("OE2008OHO"), "OE2008OHO");
            Check.True(CallsignIdentity.HasCallsignShape("DL40RRDXA"), "DL40RRDXA");
            Check.False(CallsignIdentity.HasCallsignShape("HELLO"), "a word");
            Check.False(CallsignIdentity.HasCallsignShape("12345"), "only digits");
            Check.False(CallsignIdentity.HasCallsignShape(""), "empty");
        }

        [Test] public static void Split_cuts_at_the_last_digit()
        {
            string p, s;
            CallsignIdentity.Split("4Z5SL", out p, out s);       Check.Equal("4Z5", p);    Check.Equal("SL", s);
            CallsignIdentity.Split("4Z5SL/M", out p, out s);     Check.Equal("4Z5", p);    Check.Equal("SL/M", s);
            CallsignIdentity.Split("4X/OK1DL", out p, out s);    Check.Equal("4X/OK1", p); Check.Equal("DL", s);
            CallsignIdentity.Split("4X/OK1DL/P", out p, out s);  Check.Equal("4X/OK1", p); Check.Equal("DL/P", s);
            CallsignIdentity.Split("4X", out p, out s);          Check.Equal("4X", p);     Check.Equal("", s);
        }
    }

    public static class MatchKeyTests
    {
        static QSO Q(string call, string date, string time, string band = "20M", string mode = "CW")
        {
            return new QSO { DXCall = call, Date = date, Time = time, Band = band, Mode = mode };
        }

        [Test] public static void Key_is_call_date_band_mode_minute()
        {
            Check.Equal("W1AW|20261203|20M|CW|1234", QSO.MatchKey(Q("W1AW", "20261203", "1234")));
        }

        [Test] public static void Letter_case_and_spaces_do_not_matter()
        {
            Check.Equal(QSO.MatchKey(Q("W1AW", "20261203", "1234")),
                        QSO.MatchKey(Q(" w1aw ", "20261203", "1234", "20m", "cw")));
        }

        [Test] public static void Seconds_do_not_matter_but_the_minute_does()
        {
            string a = QSO.MatchKey(Q("W1AW", "20261203", "123400"));
            Check.Equal(a, QSO.MatchKey(Q("W1AW", "20261203", "123459")), "same minute");
            Check.Equal(a, QSO.MatchKey(Q("W1AW", "20261203", "1234")), "no seconds");
            Check.False(a == QSO.MatchKey(Q("W1AW", "20261203", "123500")), "next minute is the same contact");
        }

        [Test] public static void A_date_that_carries_a_time_uses_only_the_day()
        {
            Check.Equal(QSO.MatchKey(Q("W1AW", "20261203", "1234")),
                        QSO.MatchKey(Q("W1AW", "20261203 123456", "1234")));
        }

        [Test] public static void Band_mode_day_and_call_each_make_a_different_contact()
        {
            string a = QSO.MatchKey(Q("W1AW", "20261203", "1234"));
            Check.False(a == QSO.MatchKey(Q("W1AW", "20261203", "1234", "40M")), "other band");
            Check.False(a == QSO.MatchKey(Q("W1AW", "20261203", "1234", "20M", "SSB")), "other mode");
            Check.False(a == QSO.MatchKey(Q("W1AW", "20261204", "1234")), "other day");
            Check.False(a == QSO.MatchKey(Q("W1AX", "20261203", "1234")), "other callsign");
        }

        [Test] public static void Frequency_operator_and_station_callsign_are_not_part_of_it()
        {
            QSO a = Q("W1AW", "20261203", "1234");
            QSO b = Q("W1AW", "20261203", "1234");
            a.Freq = "14.025"; a.Operator = "4Z5SL"; a.MyCall = "4Z5SL";
            b.Freq = "14.03";  b.Operator = "";      b.MyCall = "4X0X";
            Check.Equal(QSO.MatchKey(a), QSO.MatchKey(b));
        }

        [Test] public static void A_record_without_a_call_or_a_date_has_no_key()
        {
            Check.Equal(null, QSO.MatchKey(null), "null QSO");
            Check.Equal(null, QSO.MatchKey(Q("", "20261203", "1234")), "no callsign");
            Check.Equal(null, QSO.MatchKey(Q("W1AW", "", "1234")), "no date");
            Check.Equal(null, QSO.MatchKey(Q("  ", "20261203", "1234")), "blank callsign");
        }
    }

    public static class DuplicateScanTests
    {
        static QSO Q(int id, string call, string time, string comment = "")
        {
            return new QSO { id = id, DXCall = call, Date = "20261203", Time = time, Band = "20M", Mode = "CW", Comment = comment };
        }

        [Test] public static void No_contacts_no_groups()
        {
            Check.Equal(0, DuplicateScan.Find(null).Count, "null");
            Check.Equal(0, DuplicateScan.Find(new List<QSO>()).Count, "empty");
        }

        [Test] public static void Different_contacts_are_not_grouped()
        {
            var log = new List<QSO> { Q(1, "W1AW", "1200"), Q(2, "K1ABC", "1200"), Q(3, "W1AW", "1201") };
            Check.Equal(0, DuplicateScan.Find(log).Count);
        }

        [Test] public static void The_same_contact_twice_is_one_group_and_the_earliest_stays()
        {
            var log = new List<QSO> { Q(7, "W1AW", "120030"), Q(3, "K1ABC", "1200"), Q(5, "W1AW", "120010"), Q(9, "W1AW", "120010") };
            var groups = DuplicateScan.Find(log);
            Check.Equal(1, groups.Count, "groups");
            Check.Equal(3, groups[0].Members.Count, "members");
            Check.Equal(5, groups[0].Keep.id, "the one that stays");
            Check.Equal("9,7", string.Join(",", groups[0].Extras.Select(q => q.id)), "the ones removed");
        }

        static QSO As(QSO q, string own) { q.MyCall = own; return q; }

        [Test] public static void Made_under_another_own_callsign_is_another_contact()
        {
            Check.Equal(0, DuplicateScan.Find(new List<QSO> { As(Q(1, "K4GMH", "0044"), "4Z4TL"), As(Q(2, "K4GMH", "0044"), "4X0L") }).Count, "two own callsigns");
            Check.Equal(1, DuplicateScan.Find(new List<QSO> { As(Q(1, "K4GMH", "0044"), "4Z4TL"), As(Q(2, "K4GMH", "0044"), " 4z4tl ") }).Count, "the same own callsign");
            Check.Equal(1, DuplicateScan.Find(new List<QSO> { As(Q(1, "K4GMH", "0044"), "4Z4TL"), As(Q(2, "K4GMH", "0044"), "") }).Count, "one does not say it");
            var mixed = DuplicateScan.Find(new List<QSO> { As(Q(1, "K4GMH", "0044"), "4Z4TL"), As(Q(2, "K4GMH", "0044"), "4X0L"), As(Q(3, "K4GMH", "0044"), ""), As(Q(4, "K4GMH", "0044"), "4X0L") });
            Check.Equal("2,4", string.Join("/", mixed.Select(g => string.Join(",", g.Members.Select(q => q.id).OrderBy(i => i)))), "only the real pair");
        }

        static string Rec(string own, string comment = "")
        {
            return "<CALL:5>K4GMH<QSO_DATE:8>20050212<TIME_ON:4>0044<BAND:3>40M<MODE:4>RTTY" + own
                 + (comment == "" ? "" : "<COMMENT:" + comment.Length + ">" + comment) + "<EOR>\n";
        }
        const string Tl = "<STATION_CALLSIGN:5>4Z4TL", X0 = "<STATION_CALLSIGN:4>4X0L";

        static List<QSO> Read(string adif, out Dictionary<string, List<QSO>> copies)
        {
            var p = new HolyLogParser(adif, HolyLogParser.IsIsraeliStation("4Z4TL") ? HolyLogParser.Operator.Israeli : HolyLogParser.Operator.Foreign, false, true);
            p.DefaultStationCall = "4Z4TL";
            p.Parse();
            copies = p.GetDroppedCommentCopies();
            return p.GetRawQSO();
        }

        [Test] public static void Import_keeps_the_contact_of_each_own_callsign()
        {
            Dictionary<string, List<QSO>> copies;
            List<QSO> read = Read("<EOH>\n" + Rec(Tl, "a") + Rec(X0, "c") + Rec(Tl, "b") + Rec(X0, "d") + Rec(""), out copies);
            Check.Equal("4X0L,4Z4TL", string.Join(",", read.Select(q => q.MyCall).OrderBy(c => c)), "one for each own callsign");
            Check.Equal("a+b/c+d", string.Join("/", copies.Values.Select(g => string.Join("+", g.Select(q => q.Comment))).OrderBy(s => s)), "comments stay apart");

            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("Two calls", "");
            dal.ActiveLogId = log;
            dal.InsertBatch(Read("<EOH>\n" + Rec(X0), out copies));
            int done, unclear;
            Check.Equal(0, dal.CompleteExistingQsos(Read("<EOH>\n" + Rec(""), out copies), log, out done, out unclear).Count, "a file that does not say it doubles nothing");
            Check.Equal(0, dal.CompleteExistingQsos(Read("<EOH>\n" + Rec("<OPERATOR:5>4Z4TL"), out copies), log, out done, out unclear).Count, "the operator is not the station");
            List<QSO> left = dal.CompleteExistingQsos(Read("<EOH>\n" + Rec(Tl) + Rec(X0), out copies), log, out done, out unclear);
            Check.Equal("4Z4TL", string.Join(",", left.Select(q => q.MyCall)), "only the other own callsign is new");
        }

        [Test] public static void A_record_without_a_callsign_is_never_grouped()
        {
            var log = new List<QSO> { Q(1, "", "1200"), Q(2, "", "1200") };
            Check.Equal(0, DuplicateScan.Find(log).Count);
        }

        [Test] public static void One_comment_in_the_group_is_kept_without_asking()
        {
            var groups = DuplicateScan.Find(new List<QSO> { Q(1, "W1AW", "1200"), Q(2, "W1AW", "1200", "nice signal") });
            Check.Equal(1, groups.Count, "groups");
            Check.False(groups[0].NeedsChoice, "needs a choice");
            Check.Equal("nice signal", groups[0].ChosenComment);
        }

        [Test] public static void Two_different_comments_must_be_asked_about()
        {
            var groups = DuplicateScan.Find(new List<QSO> { Q(1, "W1AW", "1200", "first"), Q(2, "W1AW", "1200", "second") });
            Check.True(groups[0].NeedsChoice, "needs a choice");
        }

        [Test] public static void The_same_comment_twice_is_one_comment()
        {
            var groups = DuplicateScan.Find(new List<QSO> { Q(1, "W1AW", "1200", "QRP"), Q(2, "W1AW", "1200", "qrp") });
            Check.False(groups[0].NeedsChoice, "needs a choice");
        }
    }

    public static class CommentMergeTests
    {
        [Test] public static void Add_joins_with_a_slash()
        {
            Check.Equal("a / b", CommentMerge.Add("a", "b"));
            Check.Equal("x", CommentMerge.Add("", "x"));
            Check.Equal("x", CommentMerge.Add(null, " x "));
            Check.Equal("a", CommentMerge.Add("a", ""));
        }

        [Test] public static void Add_never_writes_the_same_note_twice()
        {
            Check.Equal("a", CommentMerge.Add("a", "A"));
            Check.Equal("a / b", CommentMerge.Add("a / b", "B"));
        }

        [Test] public static void Join_skips_blanks_and_repeats()
        {
            Check.Equal("a / b", CommentMerge.Join(new[] { "a", "", null, "b", "a" }));
            Check.Equal("", CommentMerge.Join(null));
        }
    }

    public static class BandTests
    {
        [Test] public static void Megahertz_is_read()
        {
            Check.Equal("160M", HolyLogParser.convertFreqToBand("1.83"));
            Check.Equal("80M",  HolyLogParser.convertFreqToBand("3.75"));
            Check.Equal("40M",  HolyLogParser.convertFreqToBand("7.1"));
            Check.Equal("20M",  HolyLogParser.convertFreqToBand("14.074"));
            Check.Equal("10M",  HolyLogParser.convertFreqToBand("28.5"));
            Check.Equal("6M",   HolyLogParser.convertFreqToBand("50.313"));
            Check.Equal("2M",   HolyLogParser.convertFreqToBand("144.3"));
            Check.Equal("70CM", HolyLogParser.convertFreqToBand("432.1"));
        }

        [Test] public static void Kilohertz_is_read()
        {
            Check.Equal("20M", HolyLogParser.convertFreqToBand("14074"));
            Check.Equal("40M", HolyLogParser.convertFreqToBand("7100"));
            Check.Equal("2M",  HolyLogParser.convertFreqToBand("144300"));
        }

        [Test] public static void Twenty_three_centimetres_typed_as_megahertz_is_read()
        {
            Check.Equal("23CM", HolyLogParser.convertFreqToBand("1296"));
            Check.Equal("23CM", HolyLogParser.convertFreqToBand("1296.2"));
        }

        [Test] public static void Between_the_bands_and_rubbish_give_no_band()
        {
            Check.Equal("", HolyLogParser.convertFreqToBand("15.5"));
            Check.Equal("", HolyLogParser.convertFreqToBand("abc"));
            Check.Equal("", HolyLogParser.convertFreqToBand(""));
        }
    }

    public static class LocatorTests
    {
        [Test] public static void KM72_is_in_the_middle_of_its_square()
        {
            var ll = MaidenheadLocator.LocatorToLatLng("KM72");
            Check.Near(35.0, ll.Long, 0.0001, "longitude");
            Check.Near(32.5, ll.Lat, 0.0001, "latitude");
        }

        [Test] public static void Small_letters_and_spaces_are_accepted()
        {
            var ll = MaidenheadLocator.LocatorToLatLng(" km72 ");
            Check.Near(35.0, ll.Long, 0.0001, "longitude");
            Check.Near(32.5, ll.Lat, 0.0001, "latitude");
        }

        [Test] public static void Valid_and_invalid_locators()
        {
            Check.True(MaidenheadLocator.IsValidLocator("KM72"), "KM72");
            Check.True(MaidenheadLocator.IsValidLocator("km72lb"), "km72lb");
            Check.True(MaidenheadLocator.IsValidLocator("KM72LB58"), "KM72LB58");
            Check.False(MaidenheadLocator.IsValidLocator("ZZ99"), "ZZ99 - field letters stop at R");
            Check.False(MaidenheadLocator.IsValidLocator("KM72ZZ"), "KM72ZZ - subsquare letters stop at X");
            Check.False(MaidenheadLocator.IsValidLocator("KM7"), "KM7");
            Check.False(MaidenheadLocator.IsValidLocator(""), "empty");
            Check.False(MaidenheadLocator.IsValidLocator(null), "null");
        }

        [Test] public static void A_point_goes_back_to_the_square_it_came_from()
        {
            foreach (string loc in new[] { "KM72", "JO62", "FN31", "AA00", "RR99", "PM95", "QF56" })
            {
                var ll = MaidenheadLocator.LocatorToLatLng(loc);
                string back = MaidenheadLocator.LatLngToLocator(ll.Lat, ll.Long);
                Check.True(back.StartsWith(loc, StringComparison.OrdinalIgnoreCase), loc + " came back as " + back);
            }
        }

        [Test] public static void Distance_is_zero_to_itself_and_the_same_both_ways()
        {
            Check.Near(0, MaidenheadLocator.Distance("KM72", "KM72"), 0.0001, "to itself");
            Check.Near(MaidenheadLocator.Distance("KM72", "JO62"), MaidenheadLocator.Distance("JO62", "KM72"), 0.001, "both ways");
        }

        [Test] public static void Distance_from_Israel_to_Berlin_is_right()
        {
            // Worked out here independently (haversine, same 6367 km earth) from the two square centres.
            double lat1 = 32.5 * Math.PI / 180, lon1 = 35 * Math.PI / 180;
            double lat2 = 52.5 * Math.PI / 180, lon2 = 13 * Math.PI / 180;
            double a = Math.Pow(Math.Sin((lat2 - lat1) / 2), 2)
                     + Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin((lon2 - lon1) / 2), 2);
            double km = 6367 * 2 * Math.Asin(Math.Sqrt(a));
            Check.Near(km, MaidenheadLocator.Distance("KM72", "JO62"), 1.0, "km");
        }
    }

    public static class MorseTests
    {
        [Test] public static void PARIS_is_43_units_without_the_gap_after_it()
        {
            Check.Near(43, CwSendMonitorWindow.ComputeTotalUnits("PARIS"), 0.0001);
            Check.Near(43, CwSendMonitorWindow.ComputeTotalUnits("paris"), 0.0001, "small letters");
        }

        [Test] public static void A_word_gap_is_seven_units_not_ten()
        {
            Check.Near(93, CwSendMonitorWindow.ComputeTotalUnits("PARIS PARIS"), 0.0001);
        }

        [Test] public static void Several_spaces_are_one_word_gap()
        {
            Check.Near(93, CwSendMonitorWindow.ComputeTotalUnits("PARIS   PARIS"), 0.0001);
        }

        [Test] public static void Spaces_at_the_ends_cost_nothing_extra()
        {
            Check.Near(43, CwSendMonitorWindow.ComputeTotalUnits(" PARIS"), 0.0001, "space in front");
        }

        [Test] public static void Single_letters()
        {
            Check.Near(1, CwSendMonitorWindow.ComputeTotalUnits("E"), 0.0001, "E");
            Check.Near(3, CwSendMonitorWindow.ComputeTotalUnits("T"), 0.0001, "T");
            Check.Near(0, CwSendMonitorWindow.ComputeTotalUnits(""), 0.0001, "empty");
            Check.Near(0, CwSendMonitorWindow.ComputeTotalUnits(null), 0.0001, "null");
        }

        [Test] public static void The_Morse_table_knows_its_letters()
        {
            string p;
            Check.True(CwSendMonitorWindow.TryGetMorse('a', out p), "a");  Check.Equal(".-", p);
            Check.True(CwSendMonitorWindow.TryGetMorse('S', out p), "S");  Check.Equal("...", p);
            Check.True(CwSendMonitorWindow.TryGetMorse('0', out p), "0");  Check.Equal("-----", p);
        }
    }
}
