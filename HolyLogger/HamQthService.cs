using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace HolyLogger
{
    /// <summary>What HamQTH.com knows about a callsign. Nothing is ever null.</summary>
    internal sealed class HamQthAnswer
    {
        public string Name = "", Grid = "", Qth = "", State = "", Call = "", CqZone = "", ItuZone = "";
        public bool Found;       // HamQTH knows the callsign
        public bool Answered;    // it answered, with a record or with "not found". False: no login, no internet, refused
    }

    // HamQTH.com, a free callbook. QRZ gives a locator only to paying members, so whoever has a free QRZ account, or
    // none, gets the name and the locator from here (4X1ZQ, 2026-12-31). QRZ is always asked first.
    //
    // Their API v2 (hamqth.com/developers.php): a login gives a token for an hour, and the token goes with each question.
    // Every operator needs an account of his own, it is free. Without a login they answer 401.
    internal static class HamQthService
    {
        internal const string RegisterUrl = "https://www.hamqth.com/register";
        private const string Api = "https://www.hamqth.com/api/v2/";

        internal enum LoginResult { Ok, WrongPassword, TooMany, NoConnection }

        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        // The request itself; a test puts its own answers here. Started off the window's thread: the proxy is worked
        // out on whichever thread starts a request.
        internal static Func<HttpRequestMessage, Task<HttpResponseMessage>> Send = r => Task.Run(() => Client.SendAsync(r));

        private static readonly SemaphoreSlim OneLogin = new SemaphoreSlim(1);
        private static string _token, _tokenOf;       // _tokenOf: the user name and password it was given for
        private static DateTime _tokenEnds;
        private static string _refused;               // a user name and password that HamQTH refused
        private static DateTime _waitUntil;           // "too many": left alone until then

        private static string UserName => (Properties.Settings.Default.hamqth_username ?? "").Trim();
        private static string Password => Properties.Settings.Default.hamqth_password ?? "";
        private static string Login => UserName + "\n" + Password;

        /// <summary>Switched on, a user name and a password are there, and HamQTH did not refuse them.</summary>
        internal static bool Ready => Properties.Settings.Default.UseHamQth
            && UserName.Length > 0 && Password.Length > 0 && Login != _refused && DateTime.UtcNow >= _waitUntil;

        internal static void Forget()
        {
            _token = _tokenOf = _refused = null;
            _waitUntil = DateTime.MinValue;
        }

        // A WRONG PASSWORD IS SENT ONCE. After several of them HamQTH refuses even the right one for a while.
        internal static async Task<LoginResult> LoginAsync()
        {
            string login = Login;
            await OneLogin.WaitAsync().ConfigureAwait(false);   // eight questions at once share one login
            try
            {
                if (_token != null && _tokenOf == login && DateTime.UtcNow < _tokenEnds) return LoginResult.Ok;
                if (login == _refused) return LoginResult.WrongPassword;

                string body = JsonConvert.SerializeObject(new Dictionary<string, string> { { "callsign", UserName }, { "password", Password } });
                using (var request = new HttpRequestMessage(HttpMethod.Post, Api + "login")
                       { Content = new StringContent(body, Encoding.UTF8, "application/json") })
                using (var response = await Send(request).ConfigureAwait(false))
                {
                    int status = (int)response.StatusCode;
                    if (status == 429) { Wait(response); return LoginResult.TooMany; }
                    if (status == 401 || status == 422)
                    {
                        _refused = login;
                        Log.Warn("HamQTH: the user name or password was not accepted");
                        return LoginResult.WrongPassword;
                    }
                    if (!response.IsSuccessStatusCode) return LoginResult.NoConnection;

                    var answer = JObject.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                    string token = (string)answer["token"];
                    if (string.IsNullOrEmpty(token)) return LoginResult.NoConnection;
                    _token = token;
                    _tokenOf = login;
                    _tokenEnds = DateTime.UtcNow.AddSeconds(((int?)answer["expiresIn"] ?? 3600) - 60);
                    return LoginResult.Ok;
                }
            }
            catch (Exception ex)   // no internet, no answer in time, or an answer that is not theirs
            {
                Log.Warn("HamQTH login failed: " + ex.Message);
                return LoginResult.NoConnection;
            }
            finally { OneLogin.Release(); }
        }

        /// <summary>Never null and never throws.</summary>
        internal static async Task<HamQthAnswer> LookUpAsync(string bareCall)
        {
            var nothing = new HamQthAnswer();
            if (string.IsNullOrWhiteSpace(bareCall) || !Ready) return nothing;
            try
            {
                for (int round = 0; round < 2; round++)
                {
                    if (await LoginAsync().ConfigureAwait(false) != LoginResult.Ok) return nothing;
                    string token = _token;
                    using (var request = new HttpRequestMessage(HttpMethod.Get,
                               Api + "callbook/" + Uri.EscapeDataString(bareCall.Trim()) + "?app=HolyLogger"))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        using (var response = await Send(request).ConfigureAwait(false))
                        {
                            int status = (int)response.StatusCode;
                            if (status == 401) { if (_token == token) _token = null; continue; }   // the hour is over: log in again, once
                            if (status == 429) { Wait(response); return nothing; }
                            if (status == 404) return new HamQthAnswer { Answered = true };
                            if (!response.IsSuccessStatusCode) return nothing;
                            return Read(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                        }
                    }
                }
            }
            catch (Exception) { }   // not logged: without internet it would be a line per callsign
            return nothing;
        }

        private static void Wait(HttpResponseMessage response)
        {
            double seconds = response.Headers.RetryAfter?.Delta?.TotalSeconds ?? 60;
            _waitUntil = DateTime.UtcNow.AddSeconds(Math.Max(5, Math.Min(seconds, 3600)));
            Log.Warn("HamQTH refuses for " + seconds.ToString("0", CultureInfo.InvariantCulture) + " s");
        }

        internal static HamQthAnswer Read(string json)
        {
            JObject o = JObject.Parse(json);
            Func<string, string> of = path => ((string)o.SelectToken(path) ?? "").Trim();
            string name = of("name");   // hidden when the station wants that; the nickname always shows
            return new HamQthAnswer
            {
                Answered = true, Found = true, Call = of("callsign"),
                Name = name.Length > 0 ? name : of("nick"),
                Grid = of("location.grid").ToUpperInvariant(),
                Qth = of("qth"), State = of("region.usState"),
                CqZone = of("cq"), ItuZone = of("itu"),
            };
        }
    }
}
