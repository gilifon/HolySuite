using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE FULL-LOG QRZ SERVICE WRITES ONLY WHAT QRZ GAVE (2027-01-01). The real step for one contact is run on a main
    // window that is never opened, a throwaway database and a pretend QRZ. Nothing goes to the internet.
    public static class QrzFullLogTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        sealed class PretendQrz : HttpMessageHandler
        {
            public static Uri Asked;
            public Func<HttpResponseMessage> Answer;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Asked = request.RequestUri; return Task.Run(Answer); }
        }

        static HttpResponseMessage Xml(string inside) => new HttpResponseMessage { Content = new StringContent("<QRZDatabase xmlns=\"http://xmldata.qrz.com\">" + inside + "</QRZDatabase>") };
        const string Session = "<Session><Key>pretend</Key></Session>";

        // What the contact holds in the database afterwards, and whether QRZ would be asked about it again.
        static string After(Func<HttpResponseMessage> answer, string name = "", string locator = "", string key = "pretend")
        {
            FieldInfo client = typeof(MainWindow).GetField("_sharedHttpClient", Any);
            object real = client.GetValue(null);
            try
            {
                client.SetValue(null, new HttpClient(new PretendQrz { Answer = answer }));
                DataAccess dal = TestDb.New();
                long log = dal.CreateLog("A", "", "4X0TEST", null); dal.ActiveLogId = log;
                dal.Insert(new QSO { MyCall = "4X0TEST", DXCall = "K1ABC", Date = "20261203", Time = "120000", Band = "20M", Mode = "CW", Freq = "14.025", Name = name, DXLocator = locator });
                QSO q = dal.GetQSOsForLog(log).Single();

                var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                var noData = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                typeof(MainWindow).GetField("dal", Any).SetValue(w, dal);
                typeof(MainWindow).GetField("_qrzNoData", Any).SetValue(w, noData);
                typeof(MainWindow).GetField("_SessionKey", Any).SetValue(w, key);
                w.isNetworkAvailable = false;
                var step = (Task)typeof(MainWindow).GetMethod("FillFromQrz", Any).Invoke(w, new object[] { new[] { q } });
                Check.True(step.Wait(10000), "it ended");

                QSO saved = dal.GetQSOsForLog(log).Single();
                Check.Equal(saved.Name + "|" + saved.DXLocator, q.Name + "|" + q.DXLocator, "the table shows what is saved");
                return saved.Name + "|" + saved.DXLocator + "|" + (noData.Count == 0 ? "ask again" : "done");
            }
            finally { client.SetValue(null, real); }
        }

        [Test] public static void No_answer_writes_nothing_and_is_asked_again()
        {
            Check.Equal("||ask again", After(() => { throw new HttpRequestException("no internet"); }), "no internet");
            Check.Equal("||ask again", After(() => { throw new TaskCanceledException("20 seconds are over"); }), "too slow");
            Check.Equal("||ask again", After(() => new HttpResponseMessage { Content = new StringContent("<html>busy") }), "not an answer of QRZ");
            Check.Equal("||ask again", After(() => new HttpResponseMessage((System.Net.HttpStatusCode)429)), "QRZ refuses for a while");
            Check.Equal("||ask again", After(() => Xml("<Session><Error>Session Timeout</Error></Session>")), "the login has ended");
            Check.Equal("||ask again", After(() => Xml(Session), key: ""), "not logged in");
            Check.Equal("Bob||ask again", After(() => { throw new HttpRequestException(); }, name: "Bob"), "his own name stays");
            Check.Equal("|FN42|ask again", After(() => { throw new HttpRequestException(); }, locator: "FN42"), "his own locator stays");
        }

        [Test] public static void What_QRZ_does_not_have_stays_empty()
        {
            Check.Equal("||done", After(() => Xml("<Session><Key>pretend</Key><Error>Not found: K1ABC</Error></Session>")), "no such callsign");
            Check.Equal("Bob Smith||done", After(() => Xml("<Callsign><call>K1ABC</call><fname>Bob</fname><name>Smith</name></Callsign>" + Session)), "a name, no locator");
            Check.Equal("|FN42aa|done", After(() => Xml("<Callsign><call>K1ABC</call><grid>FN42aa</grid></Callsign>" + Session)), "a locator, no name");
        }

        [Test] public static void Only_what_is_empty_is_filled()
        {
            Func<HttpResponseMessage> both = () => Xml("<Callsign><call>K1ABC</call><fname>Bob</fname><name>Smith</name><grid>FN42aa</grid></Callsign>" + Session);
            Check.Equal("Bob Smith|KM72|ask again", After(both, locator: "KM72"), "the locator he logged stays");
            Check.Equal("Robert|FN42aa|ask again", After(both, name: "Robert"), "the name he logged stays");
            Check.Equal("Bob Smith|FN42aa|ask again", After(both, name: "N/A", locator: "AA00JJ"), "what the old version wrote is no name and no locator");
            Check.Equal("Robert|FN42aa|ask again", After(both, name: "Robert", locator: "AA00JJ"));
            Check.Equal("N/A|KM72|ask again", After(() => { throw new HttpRequestException(); }, name: "N/A", locator: "KM72"), "no answer, no change");
        }

        // The login key goes with every question, so it never travels open (2027-01-01).
        [Test] public static void The_question_goes_over_the_locked_connection()
        {
            PretendQrz.Asked = null;
            After(() => Xml(Session));
            Check.Equal("https://xmldata.qrz.com/xml/current/?s=pretend;callsign=K1ABC", PretendQrz.Asked.ToString());

            string dir = Environment.GetEnvironmentVariable("HOLY_SRC");
            if (string.IsNullOrWhiteSpace(dir) || !System.IO.Directory.Exists(dir)) return;
            foreach (string file in System.IO.Directory.GetFiles(dir, "*.cs"))
                Check.True(!System.IO.File.ReadAllText(file).Contains("\"http://xmldata.qrz.com/"), System.IO.Path.GetFileName(file) + " asks QRZ openly");
        }

        // THE WHOLE SERVICE: a log of these callsigns, and how QRZ answers the n-th question. -> what the operator is told,
        // the questions that went out, and the contacts filled.
        static string Service(string[] calls, Func<int, HttpResponseMessage> answer, out int asked, out int filled, string key = "pretend", bool online = true, int stopAfter = -1)
        {
            FieldInfo client = typeof(MainWindow).GetField("_sharedHttpClient", Any);
            object real = client.GetValue(null);
            string user = Properties.Settings.Default.qrz_username, password = Properties.Settings.Default.qrz_password;
            string report = System.IO.Path.Combine(DataAccess.ReportsFolder, "qrz_missing_debug.txt");      // his own file: put back as it was
            byte[] was = System.IO.File.Exists(report) ? System.IO.File.ReadAllBytes(report) : null;
            int n = 0;
            try
            {
                Properties.Settings.Default.qrz_username = Properties.Settings.Default.qrz_password = "";   // in memory only: no login goes out
                client.SetValue(null, new HttpClient(new PretendQrz { Answer = () => answer(Interlocked.Increment(ref n)) }));
                DataAccess dal = TestDb.New();
                long log = dal.CreateLog("A", "", "4X0TEST", null); dal.ActiveLogId = log;
                for (int i = 0; i < calls.Length; i++)
                    dal.Insert(new QSO { MyCall = "4X0TEST", DXCall = calls[i], Date = "20261203", Time = "12" + i.ToString("00") + "00", Band = "20M", Mode = "CW", Freq = "14.025" });
                var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                typeof(MainWindow).GetField("dal", Any).SetValue(w, dal);
                typeof(MainWindow).GetField("_qrzNoData", Any).SetValue(w, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                typeof(MainWindow).GetField("_SessionKey", Any).SetValue(w, key);
                w.isNetworkAvailable = online;
                w.Qsos = dal.GetQSOsForLog(log);
                var stop = new CancellationTokenSource();
                var progress = new Counter { Each = i => { if (i == stopAfter) stop.Cancel(); } };
                var run = (Task)typeof(MainWindow).GetMethod("GetQrzForEntireLogAsync", Any).Invoke(w, new object[] { progress, stop.Token });
                Check.True(run.Wait(60000), "it ended");
                asked = n;
                filled = dal.GetQSOsForLog(log).Count(q => q.Name == "Bob" && q.DXLocator == "FN42");
                return run.GetType().GetProperty("Result").GetValue(run) as string;
            }
            finally
            {
                client.SetValue(null, real);
                Properties.Settings.Default.qrz_username = user; Properties.Settings.Default.qrz_password = password;
                if (was != null) System.IO.File.WriteAllBytes(report, was); else System.IO.File.Delete(report);
            }
        }

        sealed class Counter : IProgress<string>
        {
            int _n;
            public Action<int> Each;
            public void Report(string value) { Each(++_n); }
        }

        static HttpResponseMessage Bob() => Xml("<Callsign><call>K1ABC</call><fname>Bob</fname><grid>FN42</grid></Callsign>" + Session);
        static HttpResponseMessage Silence() { throw new HttpRequestException("no internet"); }

        [Test] public static void Each_callsign_is_asked_for_once()
        {
            int asked, filled;
            var calls = new[] { "K1ABC", "W2XYZ", "K1ABC", "k1abc", "K1ABC/P", "K1ABC", "W2XYZ", "K1ABC" };
            Check.Equal(null, Service(calls, i => Bob(), out asked, out filled), "nothing to tell");
            Check.Equal("3 questions, 8 filled", asked + " questions, " + filled + " filled");
        }

        [Test] public static void When_nobody_answers_it_stops_and_says_so()
        {
            int asked, filled;
            var calls = Enumerable.Range(0, 12).Select(i => "K1AB" + (char)('A' + i)).ToArray();
            string told = Service(calls, i => Silence(), out asked, out filled);
            Check.True(told != null && told.StartsWith("QRZ.com does not answer.") && !told.Contains("filled"), "told: " + told);
            Check.Equal("3|0", asked + "|" + filled, "three tries, not twelve");

            told = Service(calls, i => i <= 5 ? Bob() : Silence(), out asked, out filled);
            Check.True(told != null && told.EndsWith("5 QSOs were filled, and they stay in your log."), "told: " + told);
            Check.Equal("8|5", asked + "|" + filled);

            told = Service(calls, i => i % 3 == 0 ? Bob() : Silence(), out asked, out filled);
            Check.Equal("|12|4", told + "|" + asked + "|" + filled, "two bad ones in between do not stop it");
        }

        [Test] public static void It_stops_at_once_when_refused_or_not_logged_in_or_offline()
        {
            int asked, filled;
            var calls = new[] { "K1ABC", "W2XYZ", "K3LLL", "K4MMM" };
            string told = Service(calls, i => i == 1 ? Bob() : new HttpResponseMessage((System.Net.HttpStatusCode)429) { Content = new StringContent("slow down") }, out asked, out filled);
            Check.True(told != null && told.StartsWith("QRZ.com refuses more questions now.") && told.EndsWith("1 QSO was filled, and it stays in your log."), "told: " + told);
            Check.Equal(2, asked, "no more questions");
            told = Service(calls, i => Bob(), out asked, out filled, key: "");
            Check.True(told != null && told.StartsWith("You are not logged in to QRZ.com."), "told: " + told); Check.Equal(0, asked);
            told = Service(calls, i => Xml("<Session><Error>Session Timeout</Error></Session>"), out asked, out filled);
            Check.True(told != null && told.StartsWith("You are not logged in to QRZ.com."), "the login ended, and a new one fails: " + told); Check.Equal(1, asked);
            told = Service(calls, i => Bob(), out asked, out filled, online: false);
            Check.True(told != null && told.StartsWith("QRZ.com does not answer."), "told: " + told); Check.Equal(0, asked);
            told = Service(calls, i => Bob(), out asked, out filled, stopAfter: 3);
            Check.Equal("|2|2", told + "|" + asked + "|" + filled, "he pressed Stop himself: nothing to tell");
        }

        [Test] public static void What_QRZ_gives_is_saved()
        {
            Check.Equal("Bob Smith|FN42aa|ask again", After(() => Xml("<Callsign><call>K1ABC</call><fname>Bob</fname><name>Smith</name><grid>FN42aa</grid></Callsign>" + Session)));
        }
    }
}
