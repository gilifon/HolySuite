using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace HolyLogger
{
    // WHERE A SPOTTED STATION LIVES, FROM ITS QRZ PAGE (his idea, 2026-12-08: "holylogger do know what
    // is the state of a callsign, look in the main window"). The cluster alert of a certificate that
    // counts US states, US counties or grid squares asks here: the state, county and grid on the
    // station's QRZ record - the same lookup the main window does when a callsign is typed.
    //
    // NOT A LOAD ON THE PROGRAM (his question, 2026-12-08): a callsign is looked up once and the answer
    // is kept for the session; only callsigns a ticked certificate could need are asked (CertificateWatch
    // decides); one lookup at a time, in the background; nothing at all without a QRZ user name and
    // password in Options, and a failed login waits 10 minutes before the next try. Only the callsign
    // goes to QRZ.
    //
    // The first spot of a callsign is not marked while its lookup is out; when the answer comes,
    // Found is raised and the cluster asks again (and rings, if the spot is still fresh).
    public static class SpotHome
    {
        public sealed class Info
        {
            public string State, County, Grid;
        }

        private static readonly object Gate = new object();
        private static readonly Dictionary<string, Info> Known = new Dictionary<string, Info>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<string> Waiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> Queue = new Queue<string>();
        private static bool _running;
        private static string _key;
        private static DateTime _noLoginUntil = DateTime.MinValue;
        private const int MaxWaiting = 200;
        private static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

        // Raised (on a worker thread) when a lookup brought an answer: the callsign.
        public static event Action<string> Found;

        // The answer for a callsign: true and the record (null = QRZ has no such callsign) when it was
        // looked up, false while it was not.
        public static bool TryGet(string callsign, out Info info)
        {
            lock (Gate) return Known.TryGetValue(Clean(callsign), out info);
        }

        // Asks QRZ about a callsign, in the background, unless it was asked already.
        public static void Request(string callsign)
        {
            string call = Clean(callsign);
            if (call.Length < 3) return;
            lock (Gate)
            {
                if (Known.ContainsKey(call) || Waiting.Contains(call)) return;
                if (DateTime.UtcNow < _noLoginUntil || Waiting.Count >= MaxWaiting) return;
                Waiting.Add(call);
                Queue.Enqueue(call);
                if (_running) return;
                _running = true;
            }
            Task.Run(Work);
        }

        private static string Clean(string callsign) => (callsign ?? "").Trim().ToUpperInvariant();

        private static async Task Work()
        {
            while (true)
            {
                string call;
                lock (Gate)
                {
                    if (Queue.Count == 0) { _running = false; return; }
                    call = Queue.Peek();
                }
                bool asked = false;
                Info info = null;
                try { asked = Look(call, out info, await KeyAsync()); }
                catch (Exception ex) { Log.Warn("Spot QRZ lookup failed for " + call + ": " + ex.Message); }
                if (!asked && string.IsNullOrEmpty(_key))
                {
                    // No login (no user name, no network, a wrong password): stop, and try again later.
                    lock (Gate)
                    {
                        _noLoginUntil = DateTime.UtcNow.AddMinutes(10);
                        Queue.Clear();
                        Waiting.Clear();
                        _running = false;
                    }
                    return;
                }
                lock (Gate)
                {
                    Queue.Dequeue();
                    Waiting.Remove(call);
                    if (asked) Known[call] = info;
                }
                if (asked && info != null)
                {
                    try { Found?.Invoke(call); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
            }
        }

        private static async Task<string> KeyAsync()
        {
            if (!string.IsNullOrEmpty(_key)) return _key;
            _key = await Helper.LoginToQRZAsync().ConfigureAwait(false);
            return _key;
        }

        // True when QRZ answered about the callsign: info is its record, or null when it has none.
        private static bool Look(string call, out Info info, string key)
        {
            info = null;
            if (string.IsNullOrEmpty(key)) return false;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string url = "https://xmldata.qrz.com/xml/current/?s=" + key + ";callsign=" + Uri.EscapeDataString(call);
                string xml = Task.Run(() => Http.GetStringAsync(url)).GetAwaiter().GetResult();
                XDocument doc = XDocument.Parse(xml);
                XNamespace ns = doc.Root.GetDefaultNamespace();
                XElement record = doc.Root.Element(ns + "Callsign");
                if (record != null)
                {
                    string Field(string name) => (record.Element(ns + name)?.Value ?? "").Trim();
                    info = new Info { State = Field("state"), County = Field("county"), Grid = Field("grid").ToUpperInvariant() };
                    return true;
                }
                string error = (doc.Root.Element(ns + "Session")?.Element(ns + "Error")?.Value ?? "").Trim();
                if (error.StartsWith("Not found", StringComparison.OrdinalIgnoreCase)) return true;   // no such callsign on QRZ
                // Any other error is about the session ("Session Timeout"): log in again, once.
                _key = Helper.LoginToQRZAsync().GetAwaiter().GetResult();
                key = _key;
                if (string.IsNullOrEmpty(key)) return false;
            }
            return false;
        }
    }
}
