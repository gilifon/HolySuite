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
                var step = (Task)typeof(MainWindow).GetMethod("FillFromQrz", Any).Invoke(w, new object[] { q });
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

        [Test] public static void What_QRZ_gives_is_saved()
        {
            Check.Equal("Bob Smith|FN42aa|ask again", After(() => Xml("<Callsign><call>K1ABC</call><fname>Bob</fname><name>Smith</name><grid>FN42aa</grid></Callsign>" + Session)));
        }
    }
}
