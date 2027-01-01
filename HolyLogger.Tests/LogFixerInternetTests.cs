using System.Linq;
using System.Reflection;
using HolyParser;

namespace HolyLogger.Tests
{
    // FULL INTERNET CHECK IN THE LOG FIXER (4X1ZQ and him, 2027-01-01): the state and the zones, from the answer that was asked
    // for the locator. An empty one is offered, another one is only "please check".
    public static class LogFixerInternetTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly System.Type W = typeof(LogVerifierWindow);

        static QSO Q(string call, int code, string country, string state, string cq, string itu) =>
            new QSO { DXCall = call, Name = "Bob", DxccCode = code, Country = country, State = state, CQZone = cq, ITUZone = itu, Date = "20261203", Time = "120000" };

        static string Run(QSO q, string page, string state, string cq, string itu)
        {
            var w = LogFixerNameTests.Fixer("Full", q);
            W.GetMethod("RememberAnswer", Any).Invoke(w, new object[] { q.DXCall, new MainWindow.QrzAnswer { Found = true, Call = page, State = state, CqZone = cq, ItuZone = itu } });
            return string.Join(", ", LogFixerNameTests.Found(w).Select(f => f.Problem + " " + f.Current + ">" + f.NewValue));
        }

        [Test] public static void Empty_ones_are_offered_and_another_one_is_to_be_checked()
        {
            Check.Equal("No state (empty)>MA, No CQ zone (empty)>5, No ITU zone (empty)>8",
                Run(Q("K1ABC", 291, "United States", "", "", null), "K1ABC", "ma", "05", "8"));
            Check.Equal("Another state MA>CA, Another CQ zone 5>3, Another ITU zone 8>6",
                Run(Q("K1ABC", 291, "United States", "MA", "5", "8"), "k1abc", "CA", "3", "6"));
            Check.Equal("", Run(Q("K1ABC", 291, "United States", "ma", "05", "08"), "K1ABC", "MA", "5", "8"), "the same");
            Check.Equal("", Run(Q("K1ABC", 291, "United States", "MA", "5", "8"), "K1ABC", "", "", ""), "nothing found");
            Check.Equal("", Run(Q("K1ABC", 291, "United States", "MA", "5", "8"), "K1ABC", "ZZ", "77", "0"), "no such state or zone");
        }

        [Test] public static void Only_from_the_page_of_this_callsign_and_in_the_same_country()
        {
            Check.Equal("", Run(Q("K1ABC/4", 291, "United States", "", "", ""), "K1ABC", "MA", "5", "8"), "not at home");
            Check.Equal("", Run(Q("K1ABC", 291, "United States", "", "", ""), "W9NEW", "IL", "4", "8"), "the page of another callsign");
            Check.Equal("", Run(Q("4X1AA", 336, "Israel", "", "20", "39"), "4X1AA", "CA", "", ""), "a state only for the USA");
            Check.Equal("", Run(Q("4X1AA", 336, "Israel", "", "20", "39"), "4X1AA", "", "", "8"), "Israel is ITU zone 39 for sure: the page is wrong");
            Check.Equal(null, LogVerifierWindow.ZoneToOffer("", "5", 40, 20), "the same for a CQ zone");
            Check.Equal("No CQ zone (empty)>20", Run(Q("4X1AA", 336, "Israel", "", "", "39"), "4X1AA", "", "20", "39"));
            Check.Equal("", Run(Q("K1ABC", 110, "Hawaii", "HI", "", ""), "K1ABC", "", "5", "8"), "was in another country then");
        }

        // 4X1ZQ, 2027-01-01: the HamQTH page of RN7A has the two zones swapped, and they were offered.
        [Test] public static void A_zone_that_the_country_does_not_have_is_not_offered()
        {
            Check.Equal("", Run(Q("RN7A", 54, "European Russia", "", "16", "29"), "RN7A", "", "29", "16"), "swapped");
            Check.Equal("", Run(Q("RN7A", 54, "European Russia", "", "", ""), "RN7A", "", "29", "16"), "also not in an empty field");
            Check.Equal("No CQ zone (empty)>16, No ITU zone (empty)>29", Run(Q("RN7A", 54, "European Russia", "", "", ""), "RN7A", "", "16", "29"), "the right ones");
            Check.Equal("Another CQ zone 16>17, Another ITU zone 29>30", Run(Q("RN7A", 54, "European Russia", "", "16", "29"), "RN7A", "", "17", "30"), "other zones of Russia: please check");
            Check.Equal("", Run(Q("K1ABC", 291, "United States", "MA", "5", "8"), "K1ABC", "", "7", "39"), "the USA has 3, 4, 5 and 6, 7, 8");
            var all = DXCCManager.CountryLookup.Shared;
            Check.False(all.ZoneIsImpossible("UA0ABC", 19, false) || all.ZoneIsImpossible("UA0ABC", 26, true) || all.ZoneIsImpossible("VE3ABC", 1, false), "real ones");
            Check.True(all.ZoneIsImpossible("DL1ABC", 20, false) && all.ZoneIsImpossible("4X1AA", 28, true), "one zone only");
            Check.False(all.ZoneIsImpossible("D1WA", 20, false), "no country known: nobody can say");
        }

        // Him, 2027-01-01: the log itself had such zones, and nobody said it. OK2IOZ: the page with the swapped zones says 28 again.
        [Test] public static void A_zone_in_the_log_that_the_country_does_not_have_is_shown()
        {
            System.Func<QSO, string> scan = q =>
            {
                var all = (System.Collections.Generic.List<LogVerifierWindow.Finding>)W.GetMethod("Scan", Any).Invoke(null, new object[] { new System.Collections.Generic.List<QSO> { q } });
                return string.Join(", ", all.Where(f => f.Problem.StartsWith("Impossible")).Select(f => f.Problem + " " + f.Current + ">" + (f.Fixable ? f.Field + " " + f.NewValue : f.Suggested)));
            };
            Check.Equal("Impossible CQ zone 28>CQZone 15, Impossible ITU zone 15>by hand", scan(Q("OK2IOZ", 503, "Czech Republic", "", "28", "15")).Replace("ITUZone 28", "by hand"), "one zone: it is offered");
            string russia = scan(Q("RN7A", 54, "European Russia", "", "29", "16"));
            Check.True(russia.Contains("CQ zone 29>Check by hand") && russia.Contains("has CQ zones 16, 17") && russia.Contains("has ITU zones 19, 20, 29, 30"), russia);
            Check.Equal("", scan(Q("RN7A", 54, "European Russia", "", "17", "30")), "zones of Russia");
            Check.Equal("", scan(Q("OK2IOZ", 503, "Czech Republic", "", "", null)), "empty is not wrong");
            Check.Equal("", scan(Q("OK2IOZ", 503, "Czech Republic", "", "015", "28")), "right");
            Check.Equal("", scan(Q("OK2IOZ", 291, "United States", "", "5", "8")), "another country in the log: that one first");
            Check.Equal("", scan(Q("OK2IOZ/MM", 0, "", "", "28", "15")), "at sea");
            Check.Equal("", Run(Q("OK2IOZ", 503, "Czech Republic", "", "28", "15"), "OK2IOZ", "", "15", "28"), "not offered twice");
            var fix = new LogVerifierWindow.Finding { Qso = Q("OK2IOZ", 503, "Czech Republic", "", "28", "15"), Field = "CQZone", NewValue = "15" };
            W.GetMethod("ApplyTo", Any).Invoke(null, new object[] { fix.Qso, fix });
            Check.Equal("15 15", fix.Qso.CQZone + " " + fix.Qso.ITUZone, "Fix writes this field only");
        }

        // The main window, for a new QSO (him, 2027-01-01).
        [Test] public static void The_main_window_does_not_take_an_impossible_zone_and_says_so()
        {
            System.Func<string, string, string, string, string> box = (call, cq, itu, now) =>
            {
                string told = MainWindow.RefusedZones("QRZ.com", call, DXCCManager.CountryLookup.Shared.Resolve(call), now, now, ref cq, ref itu);
                return (cq ?? "-") + "/" + (itu ?? "-") + "|" + told;
            };
            System.Func<string, string, string, string> take = (call, cq, itu) => box(call, cq, itu, "");
            Check.Equal("15/28|The CQ and ITU zones are swapped on QRZ.com. Corrected.", take("OK2IOZ", "28", " 15 "));
            Check.Equal("15/28|Wrong CQ 18, ITU 25 on QRZ.com. Corrected to CQ 15, ITU 28.", take("OK2IOZ", "18", "25"));
            Check.Equal("15/28|Wrong CQ 20 on QRZ.com. Corrected to CQ 15.", take("OE5JQN", "20", "28"));
            Check.Equal("15/28|Wrong ITU 1 on QRZ.com. Corrected to ITU 28.", take("OK2IOZ", "15", "1"));
            Check.Equal("17/30|", take("RN7A", "17", "30"), "another zone of the same country is taken");
            Check.Equal("3/6|", take("K1ABC", "3", "6"), "a station that moved inside the USA");
            Check.Equal("-/-|", take("OK2IOZ", "", null), "the page has none");
            Check.Equal("15/28|", take("OK2IOZ", "0", "0"), "0 is none: the zones of the country, and no message");
            Check.Equal("17/-|Wrong CQ 29 on QRZ.com. Corrected to CQ 17.", box("RN7A", "29", null, "17"), "a possible zone in the box stays");
            Check.Equal("15/-|Wrong CQ 28 on QRZ.com. Corrected to CQ 15.", box("OK2IOZ", "28", null, "28"), "an old QSO with the wrong zone in the box");
            Check.Equal("28/15|", take("OK2IOZ/MM", "28", "15"), "no country: nobody knows");
        }

        [Test] public static void A_state_of_another_entity_is_not_offered()
        {
            Check.Equal(null, LogVerifierWindow.StateToOffer(6, "AK", "TX"), "an Alaska call that lives in Texas");
            Check.Equal(null, LogVerifierWindow.StateToOffer(291, "TX", "AK"));
            Check.Equal("AK", LogVerifierWindow.StateToOffer(6, "", "ak"));
            Check.Equal("HI", LogVerifierWindow.StateToOffer(110, null, "HI"));
            Check.Equal(null, LogVerifierWindow.StateToOffer(291, "MD", "DC"), "DC counts as Maryland");
            Check.Equal("DC", LogVerifierWindow.StateToOffer(291, "", "DC"));
        }

        [Test] public static void Do_not_change_holds_and_an_old_approval_of_the_whole_QSO_does_not()
        {
            foreach (bool old in new[] { false, true })
            {
                QSO q = Q("K1ABC", 291, "United States", "MA", "5", "8");
                if (old) q.ReviewState = 2; else q.FixerMarks = LogVerifierWindow.MarksAfter(q, LogVerifierWindow.StateDiffers, FixerMarks.Approved, true);
                var w = LogFixerNameTests.Fixer("Full", q);
                W.GetField("_hideAlreadySettled", Any).SetValue(w, true);
                W.GetMethod("RememberAnswer", Any).Invoke(w, new object[] { "K1ABC", new MainWindow.QrzAnswer { Found = true, Call = "K1ABC", State = "CA", CqZone = "3" } });
                Check.Equal(old ? "StateCQZone" : "CQZone", string.Concat(LogFixerNameTests.Found(w).Select(f => f.Field)));
            }
        }

        [Test] public static void Fix_writes_only_that_field_and_it_can_be_put_back()
        {
            foreach (var t in new[] { new[] { "State", "State", "CA" }, new[] { "CQZone", "CQ Zone", "3" }, new[] { "ITUZone", "ITU Zone", "6" } })
            {
                QSO q = Q("K1ABC", 291, "United States", "MA", "5", "8");
                var f = new LogVerifierWindow.Finding { Qso = q, Field = t[0], NewValue = t[2] };
                var before = LogFixerNameTests.Snapshot(q);
                W.GetMethod("ApplyTo", Any).Invoke(null, new object[] { q, f });
                var after = LogFixerNameTests.Snapshot(q);
                Check.Equal(t[1] + " " + t[2], string.Join(",", after.Keys.Where(k => after[k] != before[k]).Select(k => k + " " + after[k])));
                Check.Equal(t[1], (string)W.GetMethod("ColumnOf", Any).Invoke(null, new object[] { f }), "its column");
                W.GetMethod("RestoreField", Any).Invoke(null, new object[] { q, t[1], before[t[1]] });
                Check.Equal(0, LogFixerNameTests.Snapshot(q).Count(k => k.Value != before[k.Key]), "reverted");
            }
        }

        [Test] public static void The_answer_of_QRZ_holds_them_and_HamQTH_fills_only_from_the_same_page()
        {
            var qrz = MainWindow.ReadQrzAnswer(200, "<QRZDatabase xmlns=\"http://xmldata.qrz.com\"><Callsign><call>K1ABC</call><state>MA</state><cqzone>5</cqzone><ituzone>8</ituzone></Callsign></QRZDatabase>");
            Check.Equal("MA 5 8", qrz.State + " " + qrz.CqZone + " " + qrz.ItuZone);
            var a = MainWindow.WithHamQth(qrz, new HamQthAnswer { Answered = true });
            Check.Equal("K1ABC MA 5", a.Call + " " + a.State + " " + a.CqZone, "HamQTH does not know it: the page of QRZ stays");
            a = MainWindow.WithHamQth(new MainWindow.QrzAnswer { Found = true, Call = "K1ABC", State = "MA" }, new HamQthAnswer { Answered = true, Found = true, Call = "K1ABC", Grid = "FN42", State = "TX", CqZone = "5", ItuZone = "8" });
            Check.Equal("FN42 MA 5 8", a.Grid + " " + a.State + " " + a.CqZone + " " + a.ItuZone, "the state is of QRZ");
            a = MainWindow.WithHamQth(new MainWindow.QrzAnswer { Found = true, Call = "K1ABC", State = "MA", CqZone = "5" }, new HamQthAnswer { Answered = true, Found = true, Call = "KH6/K1ABC", Grid = "BL11", CqZone = "31" });
            Check.Equal("KH6/K1ABC  31", a.Call + " " + a.State + " " + a.CqZone, "two pages are not mixed");
        }
    }
}
