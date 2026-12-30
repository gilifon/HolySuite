using System.Linq;

namespace HolyLogger.Tests
{
    // Check locators in the Log Fixer: when it stops asking QRZ, and the reason it gives (4X1ZQ, 2026-12-29).
    public static class QrzLocatorStopTests
    {
        const string Head = "<?xml version='1.0'?><QRZDatabase version='1.36' xmlns='http://xmldata.qrz.com'>";
        static string Record(string grid, string sub) => Head + "<Callsign><call>DL1AA</call><fname>Hans</fname><name>Muster</name>"
            + (grid == null ? "" : "<grid>" + grid + "</grid>") + "</Callsign><Session><Key>abc</Key><SubExp>" + sub + "</SubExp></Session></QRZDatabase>";
        static string Error(string text) => Head + "<Session><Error>" + text + "</Error></Session></QRZDatabase>";
        static MainWindow.QrzAnswer Read(string xml, int status = 200) => MainWindow.ReadQrzAnswer(status, xml);

        [Test] public static void QRZ_answers_are_read()
        {
            var a = Read(Record("JO62", "Wed Jan 1 12:34:03 2030"));
            Check.Equal("Hans Muster", a.Name); Check.Equal("JO62", a.Grid); Check.True(a.Found && !a.FreeAccount, "a paid account");
            a = Read(Record(null, "non-subscriber"));
            Check.True(a.Found && a.FreeAccount && a.Grid == "", "a free account");
            Check.True(Read(Error("Too many lookups too quickly")).TooMany, "refused in the text");
            Check.True(Read("slow down", 429).TooMany, "refused by the status, no XML");
            Check.False(Read(Error("Not found: DL1AA")).TooMany, "not found");
        }

        static LogVerifierWindow.LocatorWatch After(params MainWindow.QrzAnswer[] answers)
        {
            var w = new LogVerifierWindow.LocatorWatch();
            foreach (var a in answers) w.Add(a);
            return w;
        }

        [Test] public static void Stops_when_refused_or_not_logged_in()
        {
            var w = After(Read(Record("JO62", "x")), Read(Error("Too many lookups too quickly")));
            Check.Equal(LogVerifierWindow.LocatorStop.TooMany, w.Stop);
            Check.True(w.Message(1).Contains("too many questions") && w.Message(1).Contains("found so far: 1"), w.Message(1));
            w = After(new MainWindow.QrzAnswer { NoLogin = true });
            Check.Equal(LogVerifierWindow.LocatorStop.NoLogin, w.Stop);
            Check.True(w.Message(0).Contains("not logged in"), w.Message(0));
        }

        [Test] public static void A_free_account_stops_only_after_enough_empty_answers()
        {
            var empty = Enumerable.Repeat(0, LogVerifierWindow.LocatorWatch.EnoughWithoutGrid).Select(_ => Read(Record(null, "non-subscriber"))).ToArray();
            Check.Equal(LogVerifierWindow.LocatorStop.None, After(empty.Skip(1).ToArray()).Stop);
            var w = After(empty);
            Check.Equal(LogVerifierWindow.LocatorStop.FreeAccount, w.Stop);
            Check.True(w.Message(0).Contains("account is free") && !w.Message(0).Contains("logged in"), w.Message(0));
            Check.Equal(LogVerifierWindow.LocatorStop.None, After(new[] { Read(Record("JO62", "non-subscriber")) }.Concat(empty).ToArray()).Stop);
        }

        [Test] public static void A_paid_account_never_stops_by_itself()
        {
            var w = After(Enumerable.Repeat(0, 100).Select(_ => Read(Record(null, "Wed Jan 1 12:34:03 2030"))).ToArray());
            Check.Equal(LogVerifierWindow.LocatorStop.None, w.Stop);
            Check.False(w.Message(0).Contains("free") || w.Message(0).Contains("logged in"), w.Message(0));
        }
    }
}
