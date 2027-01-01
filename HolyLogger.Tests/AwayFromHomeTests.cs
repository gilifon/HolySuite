using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;
using HolyParser;

namespace HolyLogger.Tests
{
    // A STATION WORKING FROM ANOTHER COUNTRY NEVER GETS ITS HOME LOCATOR (his rule, 2027-01-01). The real lookups, on a main
    // window that is never opened, with a pretend QRZ that holds these pages. Nothing goes to the internet.
    public static class AwayFromHomeTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Any);

        const string Home = "<call>DK5ON</call><fname>Hans</fname><state>NW</state><addr2>Kassel</addr2><grid>JO41GX</grid><ituzone>28</ituzone><cqzone>14</cqzone>";
        static string Trip(string grid) => "<call>EA6/DK5ON</call><fname>Hans</fname><addr2>Palma</addr2><grid>" + grid + "</grid><ituzone>37</ituzone><cqzone>14</cqzone>";

        sealed class PretendQrz : HttpMessageHandler
        {
            public readonly Dictionary<string, string> Pages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Asked = new List<string>();
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                string call = Uri.UnescapeDataString(request.RequestUri.ToString().Split(new[] { ";callsign=" }, StringSplitOptions.None)[1]), page;
                lock (Asked) Asked.Add(call);
                string body = Pages.TryGetValue(call, out page) ? "<Callsign>" + page + "</Callsign><Session><Key>pretend</Key></Session>"
                                                                : "<Session><Key>pretend</Key><Error>Not found: " + call + "</Error></Session>";
                return Task.FromResult(new HttpResponseMessage { Content = new StringContent("<QRZDatabase xmlns=\"http://xmldata.qrz.com\">" + body + "</QRZDatabase>") });
            }
        }

        static void WithQrz(Action<PretendQrz, MainWindow> test)
        {
            object real = F("_sharedHttpClient").GetValue(null);
            var before = SynchronizationContext.Current;
            var qrz = new PretendQrz();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            try
            {
                F("_sharedHttpClient").SetValue(null, new HttpClient(qrz));
                var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                F("_SessionKey").SetValue(w, "pretend");
                F("_qrzNoData").SetValue(w, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                w.isNetworkAvailable = false;
                test(qrz, w);
            }
            finally { F("_sharedHttpClient").SetValue(null, real); SynchronizationContext.SetSynchronizationContext(before); }
        }

        static void Wait(Func<bool> done)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!done() && clock.ElapsedMilliseconds < 10000) { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background); Thread.Sleep(5); }
            Check.True(done(), "it ended");
        }

        // name | state | town | ITU | CQ after typing the callsign; the country's own zones were 37 and 14.
        static string OnTheForm(PretendQrz qrz, MainWindow w, string call)
        {
            foreach (string box in new[] { "TB_DXCallsign", "TB_DX_Name", "TB_State", "TB_QTH", "TB_ITUZone", "TB_CQZone", "TB_DXLocator", "TB_MyLocator" }) F(box).SetValue(w, new TextBox());
            F("_sinceCallsignTyped").SetValue(w, System.Diagnostics.Stopwatch.StartNew());
            Func<string, TextBox> box2 = n => (TextBox)F(n).GetValue(w);
            box2("TB_DXCallsign").Text = call; box2("TB_ITUZone").Text = "37"; box2("TB_CQZone").Text = "14"; w.FName = ""; w.QRZGrid = "JM19"; box2("TB_MyLocator").Text = "KM72KC";
            var t = (Task)typeof(MainWindow).GetMethod("AskQrzForForm", Any).Invoke(w, new object[] { false });
            Wait(() => t.IsCompleted);
            return string.Join("|", w.FName, box2("TB_State").Text, box2("TB_QTH").Text, box2("TB_ITUZone").Text, box2("TB_CQZone").Text, w.QRZGrid);
        }

        [Test] public static void The_entry_form_takes_only_the_name_from_the_home_page()
        {
            WithQrz((qrz, w) =>
            {
                qrz.Pages["DK5ON"] = Home;
                Check.Equal("Hans|||37|14|JM19", OnTheForm(qrz, w, "EA6/DK5ON"), "no page of the trip");
                Check.Equal("EA6/DK5ON DK5ON", string.Join(" ", qrz.Asked), "asked as written, then the home call");
                qrz.Pages["EA6/DK5ON"] = Home;
                Check.Equal("Hans|||37|14|JM19", OnTheForm(qrz, w, "EA6/DK5ON"), "QRZ gives the home page for it");
                qrz.Pages["EA6/DK5ON"] = Trip("JM19HN");
                Check.Equal("Hans||Palma|37|14|JM19HN", OnTheForm(qrz, w, "EA6/DK5ON"), "the page of the trip, whole");
                qrz.Pages["EA6/DK5ON"] = Trip("JO41GX");
                Check.Equal("Hans||Palma|37|14|JM19", OnTheForm(qrz, w, "EA6/DK5ON"), "a page of the trip with the home locator");
                Check.Equal("Hans|NW|Kassel|28|14|JO41GX", OnTheForm(qrz, w, "DK5ON"), "at home, as always");
                Check.Equal("Hans|NW|Kassel|28|14|JO41GX", OnTheForm(qrz, w, "DK5ON/P"), "in its own country, as always");
            });
        }

        // THE ANTENNA TURNS TO THE COUNTRY, THE LOG GETS NO LOCATOR (his rule, 2027-01-01). Azimuth is what the rotator is sent.
        [Test] public static void The_antenna_turns_to_the_country_he_is_in()
        {
            WithQrz((qrz, w) =>
            {
                qrz.Pages["DK5ON"] = Home;
                Func<string> locator = () => ((TextBox)F("TB_DXLocator").GetValue(w)).Text;
                int balearic = (int)Math.Round(MaidenheadLocator.Azimuth("KM72KC", "JM19")), germany = (int)Math.Round(MaidenheadLocator.Azimuth("KM72KC", "JO41GX"));
                Check.True(Math.Abs(balearic - germany) > 15, "two different directions: " + balearic + " and " + germany);
                OnTheForm(qrz, w, "EA6/DK5ON");
                Check.Equal(balearic + "|", (int)Math.Round(w.Azimuth) + "|" + locator(), "the Balearic Islands, and no locator for the log");
                OnTheForm(qrz, w, "DK5ON");
                Check.Equal(germany + "|JO41GX", (int)Math.Round(w.Azimuth) + "|" + locator(), "at home: his own place");
            });
        }

        static string Filled(MainWindow w, string call)
        {
            DataAccess dal = TestDb.New();
            long log = dal.CreateLog("A", "", "4X0TEST", null); dal.ActiveLogId = log;
            dal.Insert(new QSO { MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = "120000", Band = "20M", Mode = "CW", Freq = "14.025" });
            F("dal").SetValue(w, dal);
            var t = (Task)typeof(MainWindow).GetMethod("FillFromQrz", Any).Invoke(w, new object[] { new[] { dal.GetQSOsForLog(log).Single() } });
            Wait(() => t.IsCompleted);
            QSO q = dal.GetQSOsForLog(log).Single();
            var udp = (Task<(string Name, string Grid)>)typeof(MainWindow).GetMethod("GetQrzForCall", Any).Invoke(w, new object[] { call });
            Wait(() => udp.IsCompleted);
            Check.Equal(q.Name.Trim() + "|" + q.DXLocator, udp.Result.Name.Trim() + "|" + udp.Result.Grid, "a contact from WSJT-X gets the same");
            return q.Name.Trim() + "|" + q.DXLocator;
        }

        [Test] public static void The_full_log_service_and_WSJTX_do_not_write_the_home_locator()
        {
            WithQrz((qrz, w) =>
            {
                qrz.Pages["DK5ON"] = Home;
                foreach (string call in new[] { "EA6/DK5ON", "DK5ON/EA6", "OE/DK5ON", "DK5ON/MM" }) Check.Equal("Hans|", Filled(w, call), call);
                qrz.Pages["EA6/DK5ON"] = Trip("JM19HN");
                Check.Equal("Hans|JM19HN", Filled(w, "EA6/DK5ON"), "its own page");
                Check.Equal("Hans|JO41GX", Filled(w, "DK5ON"), "at home");
                Check.Equal("Hans|JO41GX", Filled(w, "DK5ON/P"), "in its own country");
            });
        }

        [Test] public static void HamQTH_gives_only_the_name_too()
        {
            Func<string, string, string, string> after = (call, page, grid) =>
            {
                var a = MainWindow.WithoutHome(call, new HamQthAnswer { Found = true, Answered = true, Name = "Hans", Call = page, Grid = grid, Qth = "town", State = "NW", CqZone = "14", ItuZone = "28" });
                return string.Join("|", a.Found, a.Name, a.Grid, a.Qth, a.State, a.CqZone, a.ItuZone);
            };
            Check.Equal("True|Hans|||||", after("EA6/DK5ON", "DK5ON", "JO41GX"));
            Check.Equal("True|Hans|JM19HN|town|NW|14|28", after("EA6/DK5ON", "EA6/DK5ON", "JM19HN"), "its own page");
            Check.Equal("True|Hans|JO41GX|town|NW|14|28", after("DK5ON", "DK5ON", "JO41GX"), "at home");
        }

        [Test] public static void The_Log_Fixer_does_not_offer_a_home_near_the_border()
        {
            // Salzburg is at the border: a home in Freilassing, Germany, passes as Austria on the map.
            Func<string, string, string> offered = (call, foundAs) =>
            {
                var f = new LogVerifierWindow.Finding { Problem = "DX Locator does not match the entity", Qso = new QSO { DXCall = call, Country = "Austria", DXLocator = "KM72", Date = "20180727" }, Current = "KM72", Suggested = "far away" };
                LogVerifierWindow.SettleLocator(f, null, LogVerifierWindow.LookupAnswer.Answered, "JN67LU", foundAs);
                return f.ClearsLocator ? "deleted" : f.NewValue;
            };
            double km, allowed;
            Check.True(LogVerifierWindow.TryCheckLocator("Austria", "JN67LU", out km, out allowed) && km <= allowed, "the map lets it pass");
            Check.Equal("deleted", offered("OE/DL1ABC", "DL1ABC"), "his home");
            Check.Equal("JN67LU", offered("OE/DL1ABC", "OE/DL1ABC"), "his own page of the trip");
            Check.Equal("JN67LU", offered("OE2ABC", "OE2ABC"), "an Austrian at home");
        }

        [Test] public static void Who_is_away()
        {
            foreach (string c in new[] { "EA6/DK5ON", "DK5ON/EA6", "F/G4AAA/P", "K1ABC/MM", "k1abc/am" }) Check.True(MainWindow.IsAway(c), c);
            foreach (string c in new[] { "DK5ON", "DK5ON/P", "K1ABC/4", "G4AAA/QRP", "DK5ON/M", "", null }) Check.False(MainWindow.IsAway(c), "" + c);
        }
    }
}
