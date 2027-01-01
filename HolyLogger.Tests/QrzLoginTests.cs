using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace HolyLogger.Tests
{
    // THE QRZ LOGIN (2027-01-01): the whole password goes out, and a QRZ that does not answer is not waited for. The real login
    // is run against a pretend QRZ with made-up names and passwords. Nothing goes to the internet.
    public static class QrzLoginTests
    {
        sealed class PretendQrz : HttpMessageHandler
        {
            public Uri Asked;
            public Func<CancellationToken, Task<HttpResponseMessage>> Answer;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) { Asked = request.RequestUri; return Answer(ct); }
        }
        static Task<HttpResponseMessage> Session(string inside) => Task.FromResult(new HttpResponseMessage { Content = new StringContent(
            "<?xml version=\"1.0\"?><QRZDatabase version=\"1.34\" xmlns=\"http://xmldata.qrz.com\"><Session>" + inside + "</Session></QRZDatabase>") });

        static string Login(PretendQrz qrz, string user, string password, int ms = 5000)
        {
            Task<string> login = Helper.LoginToQRZAsync(new HttpClient(qrz), user, password, TimeSpan.FromMilliseconds(ms));
            Check.True(login.Wait(10000), "it ended");
            return login.Result;
        }

        [Test] public static void The_whole_password_is_sent()
        {
            foreach (string password in new[] { "plain123", "a#b", "a&b", "a;b=c", "100%25", "a+b c", "?x/y\\z", "שלום", "é\"'<>" })
            {
                var qrz = new PretendQrz { Answer = ct => Session("<Key>abc123</Key>") };
                Check.Equal("abc123", Login(qrz, "4X0TEST", password), "the key");
                // read as a web server reads it: cut at ; and &, then each part is decoded
                Check.Equal("", qrz.Asked.Fragment, "nothing is left behind a #");
                var got = qrz.Asked.Query.TrimStart('?').Split(';', '&').Select(p => p.Split(new[] { '=' }, 2)).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1].Replace("+", " ")));
                Check.Equal("4X0TEST|" + password + "|2", got["username"] + "|" + got["password"] + "|" + got.Count);
                Check.Equal("https", qrz.Asked.Scheme);
            }
        }

        [Test] public static void No_answer_is_not_waited_for()
        {
            foreach (bool deaf in new[] { false, true })      // true: it does not even listen to being stopped
            {
                var qrz = new PretendQrz { Answer = async ct => { await Task.Delay(8000, deaf ? CancellationToken.None : ct); return new HttpResponseMessage(); } };
                var clock = Stopwatch.StartNew();
                Check.Equal("", Login(qrz, "4X0TEST", "x", 300), "not logged in");
                Check.True(clock.ElapsedMilliseconds < 3000, "it took " + clock.ElapsedMilliseconds + " ms");
            }
            var held = new PretendQrz { Answer = ct => { Thread.Sleep(4000); return Session("<Key>late</Key>"); } };     // the proxy is looked for
            var c2 = Stopwatch.StartNew();
            Check.Equal("", Login(held, "4X0TEST", "x", 300));
            Check.True(c2.ElapsedMilliseconds < 3000, "it took " + c2.ElapsedMilliseconds + " ms");
        }

        // The login every lookup uses, with pretend settings (in memory only, and put back).
        [Test] public static void A_refused_password_is_not_sent_again()
        {
            FieldInfo client = typeof(Helper).GetField("_qrzLoginClient", BindingFlags.Static | BindingFlags.NonPublic);
            object real = client.GetValue(null);
            var set = Properties.Settings.Default;
            string user = set.qrz_username, password = set.qrz_password;
            int asked = 0;
            Func<Task<HttpResponseMessage>> answer = null;
            Func<bool, string> login = again =>
            {
                MethodInfo m = typeof(Helper).GetMethods().Single(x => x.Name == "LoginToQRZAsync");
                var t = (Task<string>)m.Invoke(null, m.GetParameters().Length == 0 ? null : new object[] { again });
                Check.True(t.Wait(10000), "it ended");
                return t.Result;
            };
            try
            {
                client.SetValue(null, new HttpClient(new PretendQrz { Answer = ct => { asked++; return answer(); } }) { Timeout = TimeSpan.FromSeconds(5) });
                set.qrz_username = "4X0TEST"; set.qrz_password = "wrong-one";

                answer = () => { throw new HttpRequestException("no internet"); };
                for (int i = 0; i < 3; i++) Check.Equal("", login(false));
                Check.Equal(3, asked, "no internet: tried each time");

                answer = () => Session("<Error>Connection refused</Error>");
                for (int i = 0; i < 2; i++) Check.Equal("", login(false), "busy is no login");
                Check.Equal(5, asked, "busy: tried each time"); asked = 3;

                answer = () => Session("<Error>Username/password incorrect</Error>");
                for (int i = 0; i < 5; i++) Check.Equal("", login(false));
                Check.Equal(4, asked, "refused: asked once, not five times");
                Check.Equal("", login(true)); Check.Equal(5, asked, "Test Connection always asks");
                Check.Equal("", login(false)); Check.Equal(5, asked);

                answer = () => Session("<Key>abc</Key>");
                set.qrz_password = "right-one";
                Check.Equal("abc", login(false), "another password"); Check.Equal(6, asked);
                set.qrz_password = "wrong-one";                       // put right at QRZ.com itself
                Check.Equal("", login(false)); Check.Equal(6, asked);
                Check.Equal("abc", login(true), "tested, and it is good now");
                Check.Equal("abc", login(false), "and from here on"); Check.Equal(8, asked);
            }
            finally
            {
                client.SetValue(null, real);
                set.qrz_username = user; set.qrz_password = password;
            }
        }

        // Only a key is a login: an error that is not about the password is no login, and the next one asks again.
        [Test] public static void An_error_is_never_taken_as_the_key()
        {
            foreach (string said in new[] { "<Error>Connection refused</Error>", "<Error>Session Timeout</Error>", "<Error></Error>", "<Key></Key><Error>Too many logins</Error>", "<GMTime>Fri Jan 1</GMTime>", "" })
                Check.Equal("", Login(new PretendQrz { Answer = ct => Session(said) }, "4X0TEST", "x"), said);
            // The key is the key wherever it stands, and a message beside it does not hide it.
            foreach (string said in new[] { "<Key>k1</Key><Count>5</Count><Error>A subscription is required</Error>", "<Count>5</Count><Message>hello</Message><Key>k1</Key>" })
                Check.Equal("k1", Login(new PretendQrz { Answer = ct => Session(said) }, "4X0TEST", "x"), said);
            Check.Equal("", Login(new PretendQrz { Answer = ct => Task.FromResult(new HttpResponseMessage { Content = new StringContent("<html><body>Sign in to the hotel</body></html>") }) }, "4X0TEST", "x"), "a web page, not QRZ");
        }

        [Test] public static void The_Test_buttons_always_ask()
        {
            string src = Environment.GetEnvironmentVariable("HOLY_SRC");
            if (string.IsNullOrEmpty(src)) return;
            foreach (string f in new[] { "QRZServiceControl", "QRZServicesControl" })
            {
                string path = System.IO.Directory.GetFiles(src, f + ".xaml.cs", System.IO.SearchOption.AllDirectories).First();
                Check.True(System.IO.File.ReadAllText(path).Contains("LoginToQRZAsync(askAgain: true)"), f);
            }
        }

        [Test] public static void The_other_answers_are_as_before()
        {
            Check.Equal("", Login(new PretendQrz { Answer = ct => Session("<Error>Username/password incorrect</Error>") }, "4X0TEST", "x"), "refused");
            Check.Equal("", Login(new PretendQrz { Answer = ct => { throw new HttpRequestException("no internet"); } }, "4X0TEST", "x"), "no internet");
            Check.Equal("", Login(new PretendQrz { Answer = ct => Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable)) }, "4X0TEST", "x"), "closed for now");
            var nobody = new PretendQrz { Answer = ct => Session("<Key>k</Key>") };
            Check.Equal("", Login(nobody, "4X0TEST", ""), "no password");
            Check.True(nobody.Asked == null, "and nobody is asked");
        }
    }
}
