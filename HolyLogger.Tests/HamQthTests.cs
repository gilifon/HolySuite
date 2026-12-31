using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;

namespace HolyLogger.Tests
{
    // HamQTH.com, asked when QRZ gives no locator (4X1ZQ, 2026-12-31). Nothing here goes on the internet.
    public static class HamQthTests
    {
        // The example of hamqth.com/developers.php, shortened.
        const string Petr = "{\"callsign\":\"OK2CQR\",\"nick\":\"Petr\",\"name\":\"Petr Hlozek\",\"qth\":\"Neratovice\",\"cq\":15,\"itu\":28,"
            + "\"location\":{\"lat\":50.25,\"lon\":14.51,\"grid\":\"JO70gg\"},\"region\":{\"district\":\"BME\",\"usState\":null}}";

        static HttpResponseMessage Say(int status, string body = "{}") => new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body) };

        // Runs with a login of its own and a server made of answers; the settings are put back.
        static List<string> With(Func<HttpRequestMessage, int, HttpResponseMessage> server, Action test)
        {
            var s = Properties.Settings.Default;
            string user = s.hamqth_username, password = s.hamqth_password; bool use = s.UseHamQth; var send = HamQthService.Send;
            var asked = new List<string>();
            try
            {
                s.hamqth_username = "4X0TEST"; s.hamqth_password = "secret"; s.UseHamQth = true;
                HamQthService.Forget();
                HamQthService.Send = r => { asked.Add(r.Method + " " + r.RequestUri.AbsolutePath); return Task.FromResult(server(r, asked.Count)); };
                test();
            }
            finally
            {
                s.hamqth_username = user; s.hamqth_password = password; s.UseHamQth = use; HamQthService.Send = send;
                HamQthService.Forget();
            }
            return asked;
        }

        static bool IsLogin(HttpRequestMessage r) => r.RequestUri.AbsolutePath.EndsWith("/login");
        const string Token = "{\"token\":\"t\",\"expiresIn\":3600}";

        [Test] public static void A_record_is_read()
        {
            var a = HamQthService.Read(Petr);
            Check.Equal("Petr Hlozek", a.Name); Check.Equal("JO70GG", a.Grid); Check.Equal("Neratovice", a.Qth);
            Check.Equal("", a.State); Check.Equal("15", a.CqZone); Check.Equal("28", a.ItuZone);
            a = HamQthService.Read("{\"nick\":\"Petr\",\"name\":null,\"location\":null,\"region\":null}");
            Check.Equal("Petr", a.Name, "the name is hidden"); Check.Equal("", a.Grid, "no place at all");
        }

        [Test] public static void One_login_serves_many_questions()
        {
            var asked = With((r, n) => IsLogin(r) ? Say(200, Token) : r.RequestUri.AbsolutePath.EndsWith("ZZ9ZZZ") ? Say(404) : Say(200, Petr), () =>
            {
                Check.Equal("JO70GG", HamQthService.LookUpAsync("OK2CQR").Result.Grid);
                var none = HamQthService.LookUpAsync("ZZ9ZZZ").Result;
                Check.True(none.Answered && !none.Found, "not known there is an answer");
            });
            Check.Equal(3, asked.Count, string.Join(", ", asked));
        }

        [Test] public static void A_token_that_ended_is_renewed_once()
        {
            var asked = With((r, n) => IsLogin(r) ? Say(200, Token) : n == 2 ? Say(401) : Say(200, Petr),
                () => Check.Equal("JO70GG", HamQthService.LookUpAsync("OK2CQR").Result.Grid));
            Check.Equal(4, asked.Count, string.Join(", ", asked));
            asked = With((r, n) => IsLogin(r) ? Say(200, Token) : Say(401), () => Check.False(HamQthService.LookUpAsync("OK2CQR").Result.Answered, "refused twice"));
            Check.Equal(4, asked.Count, "and then given up: " + string.Join(", ", asked));
        }

        [Test] public static void A_wrong_password_is_sent_once()
        {
            var asked = With((r, n) => Say(401), () =>
            {
                Check.True(HamQthService.Ready, "before the first try");
                for (int i = 0; i < 5; i++) Check.False(HamQthService.LookUpAsync("OK2CQR").Result.Answered, "refused");
                Check.False(HamQthService.Ready, "after it was refused");
                Properties.Settings.Default.hamqth_password = "another";
                Check.True(HamQthService.Ready, "a new password is tried again");
            });
            Check.Equal(1, asked.Count);
        }

        [Test] public static void Switched_off_or_no_login_asks_nothing()
        {
            var asked = With((r, n) => Say(200, Token), () =>
            {
                Properties.Settings.Default.UseHamQth = false;
                Check.False(HamQthService.LookUpAsync("OK2CQR").Result.Answered, "switched off");
                Properties.Settings.Default.UseHamQth = true; Properties.Settings.Default.hamqth_password = "";
                Check.False(HamQthService.LookUpAsync("OK2CQR").Result.Answered, "no password");
            });
            Check.Equal(0, asked.Count);
            Check.Equal("True", (string)Properties.Settings.Default.Properties["UseHamQth"].DefaultValue, "on in a new installation");
        }

        [Test] public static void Only_a_locator_in_the_country_of_the_contact_is_used()
        {
            Check.Equal("JO70GG", MainWindow.HamQthGridToUse("JO70GG", "Czech Republic"));
            Check.True(MainWindow.HamQthGridToUse("JO70GG", "Israel") == null, "another country");
            Check.True(MainWindow.HamQthGridToUse("AA00AA", "Israel") == null && MainWindow.HamQthGridToUse("KM7", "Israel") == null
                       && MainWindow.HamQthGridToUse("", "Israel") == null, "no locator");
        }

        [Test] public static void The_Log_Fixer_goes_on_when_HamQTH_answers()
        {
            var free = new MainWindow.QrzAnswer { Found = true, FreeAccount = true, Name = "Petr" };
            var a = MainWindow.WithHamQth(free, HamQthService.Read(Petr));
            Check.Equal("JO70GG", a.Grid); Check.False(a.FreeAccount, "no reason to stop");
            Check.False(MainWindow.WithHamQth(new MainWindow.QrzAnswer { NoLogin = true }, new HamQthAnswer { Answered = true }).NoLogin, "not known there, but answered");
            Check.True(MainWindow.WithHamQth(free, new HamQthAnswer()).FreeAccount, "no answer: the reason of QRZ stands");
        }
    }
}
