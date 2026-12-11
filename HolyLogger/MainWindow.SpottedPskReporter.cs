using System;
using System.Globalization;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace HolyLogger
{
    // PSK REPORTER: who received the operator's signal (FT8, FT4, PSK, CW...). Its public query
    // (https://pskreporter.info/pskdev.html, read 2026-12-11) asks programs to fetch "no more often than
    // once every five minutes", so it is asked every five minutes and no oftener; lastseqno makes each
    // answer hold only what is new since the one before. No appcontact: that would send his e-mail.
    public partial class MainWindow
    {
        private static readonly TimeSpan PskReporterEvery = TimeSpan.FromMinutes(5);
        private CancellationTokenSource _pskReporterCts;

        private void StartPskReporterWatch()
        {
            if (_pskReporterCts != null) return;
            _pskReporterCts = new CancellationTokenSource();
            var token = _pskReporterCts.Token;
            Task.Run(() => PskReporterLoop(token));
        }

        private async Task PskReporterLoop(CancellationToken token)
        {
            long lastSeq = 0;
            string askedFor = string.Empty;
            using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) })
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        string me = _spottedMyCall;
                        if (me.Length > 0)
                        {
                            // A new callsign starts over: its last 15 minutes, then only what is new.
                            if (!string.Equals(me, askedFor, StringComparison.OrdinalIgnoreCase)) { lastSeq = 0; askedFor = me; }
                            string url = "https://retrieve.pskreporter.info/query?senderCallsign=" + Uri.EscapeDataString(me)
                                       + "&rronly=1&noactive=1"
                                       + (lastSeq > 0 ? "&lastseqno=" + lastSeq.ToString(CultureInfo.InvariantCulture)
                                                      : "&flowStartSeconds=-900");
                            string xml = await http.GetStringAsync(url).ConfigureAwait(false);
                            lastSeq = ReadPskReporterAnswer(xml, me, lastSeq);
                        }
                    }
                    catch (Exception ex) { Log.Warn("PSK Reporter: " + ex.Message); }

                    try { await Task.Delay(PskReporterEvery, token).ConfigureAwait(false); }
                    catch (TaskCanceledException) { break; }
                }
            }
        }

        // Returns the sequence number to ask from next time.
        private long ReadPskReporterAnswer(string xml, string me, long lastSeq)
        {
            var doc = XDocument.Parse(xml);
            var root = doc.Root;
            if (root == null) return lastSeq;

            var seqEl = root.Element("lastSequenceNumber");
            long seq;
            if (seqEl != null && long.TryParse((string)seqEl.Attribute("value"), NumberStyles.Integer, CultureInfo.InvariantCulture, out seq))
                lastSeq = seq;   // ">= lastseqno": the last one may come again; its key drops it

            foreach (var r in root.Elements("receptionReport"))
            {
                string sender = (string)r.Attribute("senderCallsign") ?? string.Empty;
                if (!CallsignIdentity.Same(sender, me)) continue;   // the answer is checked, not trusted

                string receiver = (string)r.Attribute("receiverCallsign") ?? string.Empty;
                long start;
                long.TryParse((string)r.Attribute("flowStartSeconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out start);
                double hz;
                double.TryParse((string)r.Attribute("frequency"), NumberStyles.Float, CultureInfo.InvariantCulture, out hz);
                string snr = (string)r.Attribute("sNR");
                string loc = (string)r.Attribute("receiverLocator") ?? string.Empty;
                double? lat = null, lon = null;
                if (HolyParser.MaidenheadLocator.IsValidLocator(loc))
                {
                    var ll = HolyParser.MaidenheadLocator.LocatorToLatLng(loc);
                    lat = ll.Lat; lon = ll.Long;
                }

                ReportSpotted(new SpottedReport
                {
                    TimeUtc = start > 0 ? DateTimeOffset.FromUnixTimeSeconds(start).UtcDateTime : DateTime.UtcNow,
                    Source = "PSK Reporter",
                    HeardBy = receiver,
                    Country = (string)r.Attribute("receiverDXCC") ?? string.Empty,
                    FreqKhz = hz / 1000.0,
                    Mode = (string)r.Attribute("mode") ?? string.Empty,
                    Signal = string.IsNullOrEmpty(snr) ? string.Empty : snr + " dB",
                    Remark = loc.Length > 0 ? "Locator " + loc : string.Empty,
                    Lat = lat,
                    Lon = lon,
                    Key = "P|" + receiver + "|" + start.ToString(CultureInfo.InvariantCulture) + "|" + ((long)hz).ToString(CultureInfo.InvariantCulture),
                });
            }
            return lastSeq;
        }
    }
}
