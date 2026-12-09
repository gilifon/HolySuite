using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HolyLogger
{
    // Downloads the RECEIVED confirmations (the "In Box / Archive") for one eQSL account and parses them
    // into confirmations ready for DataAccess.MarkEqslConfirmed. eQSL's download is TWO steps: a request
    // to DownloadInBox.cfm returns an HTML page linking to a freshly generated .adi under /downloadedfiles,
    // which is then fetched. The In Box has no <STATION_CALLSIGN> per record (the whole file is "Received
    // eQSLs for <account>"), so the account's own callsign is stamped onto every confirmation for scoping,
    // and no <DXCC> is present, so DxccCode is left 0 (the caller resolves the entity from the callsign).
    public static class EqslConfirmationService
    {
        public const string InboxUrl = "https://www.eQSL.cc/qslcard/DownloadInBox.cfm";
        public const string FilesBase = "https://www.eQSL.cc/downloadedfiles/";

        public class EqslFetchResult
        {
            public bool Ok;
            public bool NetworkError;
            public string Reason;
            public int Count;
            public List<DataAccess.LotwConfirmation> Confirmations = new List<DataAccess.LotwConfirmation>();
        }

        private static readonly HttpClient _http = CreateClient();

        private static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
            string ver;
            try { ver = Assembly.GetExecutingAssembly().GetName().Version.ToString(); }
            catch { ver = "1.0"; }
            c.DefaultRequestHeaders.UserAgent.ParseAdd("HolyLogger/" + ver);
            return c;
        }

        // Downloads and parses one eQSL account's In Box. stationCallsign is stamped on every confirmation
        // (used to scope the match to this operator's QSOs).
        //
        // rcvdSince (yyyyMMddHHmm, or null/empty for the whole In Box) becomes eQSL's RcvdSince
        // parameter - "everything that was entered into the database on or after this date/time" -
        // which is what makes a quick repeat check possible. Note it filters on when the CARD ARRIVED,
        // not on the QSO's date, so the marker the caller stores has to be the moment of the last
        // check, not the date of any QSO.
        public static async Task<EqslFetchResult> FetchInboxAsync(string username, string password, string stationCallsign,
                                                                  string rcvdSince = null,
                                                                  System.Threading.CancellationToken ct = default(System.Threading.CancellationToken))
        {
            var result = new EqslFetchResult();
            // EVERY STEP IS WRITTEN TO THE LOG (his request, 2026-12-09: "why did the eQSL In Box not
            // answer me?" and the log had nothing to say). Never the password, never the URL (it holds it).
            string who = "eQSL In Box " + (stationCallsign ?? "").Trim() + ": ";
            var clock = System.Diagnostics.Stopwatch.StartNew();
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                Log.Warn(who + "no user name or password - not asked");
                result.Reason = "auth";
                return result;
            }
            Log.Warn(who + "asking eQSL (user " + username.Trim() + ", "
                     + (string.IsNullOrWhiteSpace(rcvdSince) ? "whole In Box" : "cards since " + rcvdSince.Trim()) + ")");

            // Step 1: ask eQSL to generate the In Box file; the response is an HTML page with the link.
            string html;
            try
            {
                string url = InboxUrl
                    + "?UserName=" + Uri.EscapeDataString(username.Trim())
                    + "&Password=" + Uri.EscapeDataString(password)
                    + (string.IsNullOrWhiteSpace(rcvdSince) ? "" : "&RcvdSince=" + Uri.EscapeDataString(rcvdSince.Trim()));
                // Started on a background thread: on .NET Framework the proxy for a request is resolved
                // on whichever thread starts it, and the In Box fetch is asked for from the UI thread.
                using (var resp = await Task.Run(() => _http.GetAsync(url, ct), ct))
                {
                    html = await resp.Content.ReadAsStringAsync();
                    Log.Warn(who + "step 1 answered HTTP " + (int)resp.StatusCode + ", " + (html ?? "").Length + " characters, after "
                             + clock.ElapsedMilliseconds + " ms");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Log.Warn(who + "stopped by the user after " + clock.ElapsedMilliseconds + " ms");
                throw;
            }
            catch (Exception ex)
            {
                // HttpClient's own time limit ends as a TaskCanceledException that nobody asked for.
                Log.Warn(who + "step 1 got no answer after " + clock.ElapsedMilliseconds + " ms: "
                         + (ex is OperationCanceledException ? "time limit of " + _http.Timeout.TotalSeconds + " s reached" : ex.GetType().Name + ": " + DownloadLog.Inner(ex)));
                result.NetworkError = true;
                return result;
            }
            html = html ?? string.Empty;

            // eQSL returns the error text in the page for a bad login.
            if (html.IndexOf("No such", StringComparison.OrdinalIgnoreCase) >= 0
                || html.IndexOf("Bad password", StringComparison.OrdinalIgnoreCase) >= 0
                || html.IndexOf("not found", StringComparison.OrdinalIgnoreCase) >= 0
                    && html.IndexOf("downloadedfiles", StringComparison.OrdinalIgnoreCase) < 0)
            {
                Log.Warn(who + "eQSL rejected the user name / password: " + DownloadLog.PageText(html, password));
                result.Reason = "eQSL rejected the user name / password";
                return result;
            }

            // Step 2: pull the generated .adi filename out of the page and download it.
            var m = Regex.Match(html, @"downloadedfiles/([A-Za-z0-9_.\-]+\.adi)", RegexOptions.IgnoreCase);

            // eQSL'S OWN ERROR PAGE (2026-12-09: "Oops! Sorry, we have experienced an error on Server ...
            // Error Executing Database Query." - his screenshot of eqsl.cc that morning). It has no file
            // link either, and the quick check below took it for "no new cards" and told him there was
            // nothing to update. It is a failure, said as one.
            if (!m.Success && IsEqslErrorPage(html))
            {
                Log.Warn(who + "eQSL answered with its own error page: " + DownloadLog.PageText(html, password));
                result.Reason = "eQSL had an error on its own side. Try again later.";
                return result;
            }
            if (!m.Success)
            {
                // With a RcvdSince filter, no link means eQSL found nothing in that window - which is
                // the ordinary answer to "anything new since yesterday?", not a failure. Reporting it as
                // one told the operator their In Box could not be read when in truth it had nothing to
                // add. An unfiltered request with no link IS a fault, and still says so.
                if (!string.IsNullOrWhiteSpace(rcvdSince))
                {
                    Log.Warn(who + "no file link - nothing new since " + rcvdSince.Trim() + ". eQSL said: " + DownloadLog.PageText(html, password));
                    result.Ok = true;              // nothing new; Confirmations stays empty
                    return result;
                }
                Log.Warn(who + "no file link in eQSL's answer. eQSL said: " + DownloadLog.PageText(html, password));
                result.Reason = "eQSL did not return a download link";
                return result;
            }

            string adif;
            try
            {
                using (var resp = await Task.Run(() => _http.GetAsync(FilesBase + m.Groups[1].Value, ct), ct))
                {
                    adif = await resp.Content.ReadAsStringAsync();
                    Log.Warn(who + "step 2 (file " + m.Groups[1].Value + ") answered HTTP " + (int)resp.StatusCode + ", "
                             + (adif ?? "").Length + " characters, after " + clock.ElapsedMilliseconds + " ms");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                Log.Warn(who + "stopped by the user after " + clock.ElapsedMilliseconds + " ms");
                throw;
            }
            catch (Exception ex)
            {
                Log.Warn(who + "step 2 got no answer after " + clock.ElapsedMilliseconds + " ms: "
                         + (ex is OperationCanceledException ? "time limit of " + _http.Timeout.TotalSeconds + " s reached" : ex.GetType().Name + ": " + DownloadLog.Inner(ex)));
                result.NetworkError = true;
                return result;
            }

            result.Confirmations = ParseInbox(adif ?? string.Empty, (stationCallsign ?? string.Empty).Trim());
            result.Count = result.Confirmations.Count;
            result.Ok = true;
            Log.Warn(who + result.Count + " received card(s) read, " + clock.ElapsedMilliseconds + " ms in all");
            return result;
        }

        // The words of eQSL's server-error page, as seen on 2026-12-09.
        internal static bool IsEqslErrorPage(string html)
        {
            if (string.IsNullOrEmpty(html)) return false;
            return html.IndexOf("Oops", StringComparison.OrdinalIgnoreCase) >= 0
                || html.IndexOf("Error Executing", StringComparison.OrdinalIgnoreCase) >= 0
                || html.IndexOf("experienced an error", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Parses eQSL's In Box ADIF (plain length-prefixed <field:len[:type]>value, records ended by
        // <eor>). Only records eQSL flags received (EQSL_QSL_RCVD = Y) are kept.
        private static List<DataAccess.LotwConfirmation> ParseInbox(string adif, string stationCallsign)
        {
            var list = new List<DataAccess.LotwConfirmation>();
            if (string.IsNullOrEmpty(adif)) return list;

            // Skip the header (everything up to <eoh>), if present.
            int eoh = adif.IndexOf("<eoh>", StringComparison.OrdinalIgnoreCase);
            int i = eoh >= 0 ? eoh + 5 : 0;
            int n = adif.Length;

            var cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            while (i < n)
            {
                int lt = adif.IndexOf('<', i);
                if (lt < 0) break;
                int gt = adif.IndexOf('>', lt + 1);
                if (gt < 0) break;
                string tag = adif.Substring(lt + 1, gt - lt - 1);
                i = gt + 1;

                if (tag.Equals("eor", StringComparison.OrdinalIgnoreCase))
                {
                    Add(list, cur, stationCallsign);
                    cur.Clear();
                    continue;
                }

                string[] parts = tag.Split(':');       // name : len [ : type ]
                if (parts.Length < 2) continue;
                string name = parts[0].Trim();
                int len;
                if (!int.TryParse(parts[1].Trim(), out len) || len < 0) continue;
                if (i + len > n) len = n - i;
                string val = adif.Substring(i, len);
                i += len;
                if (name.Length > 0) cur[name] = val;
            }
            Add(list, cur, stationCallsign);   // trailing record, if any
            return list;
        }

        private static string F(Dictionary<string, string> f, string name)
        {
            string v;
            return f.TryGetValue(name, out v) ? (v ?? string.Empty).Trim() : string.Empty;
        }

        private static void Add(List<DataAccess.LotwConfirmation> list, Dictionary<string, string> f, string stationCallsign)
        {
            string call = F(f, "call");
            if (string.IsNullOrWhiteSpace(call)) return;

            string rcvd = F(f, "eqsl_qsl_rcvd");
            if (!rcvd.StartsWith("Y", StringComparison.OrdinalIgnoreCase)) return;   // only received cards

            list.Add(new DataAccess.LotwConfirmation
            {
                Call = call,
                Band = F(f, "band"),
                Mode = F(f, "mode"),
                QsoDate = F(f, "qso_date"),
                QslRDate = F(f, "eqsl_qslrdate"),
                StationCallsign = stationCallsign,   // the In Box belongs to this account's callsign
                DxccCode = 0,                         // eQSL sends no <DXCC>; entity resolved by the caller

                // KEPT FOR THE CONTACTS THIS LOG NO LONGER HAS. Matching needs none of these - a card is
                // matched on callsign, band, mode and date - but a confirmation for a contact the log has
                // lost can be turned back into that contact, and then everything eQSL kept is worth
                // having. Per eQSL's own description of the In Box download, TIME_ON, RST_SENT and
                // RST_RCVD are always sent; SUBMODE, PROP_MODE and GRIDSQUARE appear when they are not
                // blank (the square only when it is four characters or longer).
                TimeOn = F(f, "time_on"),
                RstSent = F(f, "rst_sent"),
                RstRcvd = F(f, "rst_rcvd"),
                SubMode = F(f, "submode"),
                PropMode = F(f, "prop_mode"),
                Grid = F(f, "gridsquare")
            });
        }
    }

    // FOR THE LOG: what a confirmation download got back, in words (his request, 2026-12-09 - eQSL's
    // server failed, the program said "nothing new", and the log had nothing to show for it). Used by
    // the LoTW, eQSL, QRZ and Club Log downloads. Never given a URL: those hold the password.
    internal static class DownloadLog
    {
        // The innermost exception's message: HttpClient wraps the real cause (no such host, refused...).
        internal static string Inner(Exception ex)
        {
            while (ex.InnerException != null) ex = ex.InnerException;
            return ex.Message;
        }

        // A service's page as plain text, short, for the log: tags and runs of space removed, the password
        // blanked in case the page ever repeats it.
        internal static string PageText(string html, string password)
        {
            string t = Regex.Replace(html ?? "", @"<script[\s\S]*?</script>|<style[\s\S]*?</style>", " ", RegexOptions.IgnoreCase);
            t = Regex.Replace(t, "<[^>]+>", " ");
            t = Regex.Replace(System.Net.WebUtility.HtmlDecode(t), @"\s+", " ").Trim();
            if (!string.IsNullOrEmpty(password)) t = t.Replace(password, "***");
            return t.Length == 0 ? "(an empty page)" : t.Length > 300 ? t.Substring(0, 300) + "..." : t;
        }

    }
}
