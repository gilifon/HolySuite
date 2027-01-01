using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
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
