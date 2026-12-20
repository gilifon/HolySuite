using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace HolyLogger
{
    // Sends the callsigns the big list does not have to the server, from where every user gets them.
    internal class CallsignUploader : IDisposable
    {
        private const string EndpointUrl = "https://tools.iarc.org/holyland/server/addcallsign.php";
        private const int BatchSize = 100;

        private static readonly HttpClient _http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);
        private readonly PendingCallsigns _pending;

        public CallsignUploader(PendingCallsigns pending)
        {
            _pending = pending;
            NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
        }

        private void OnNetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            if (e.IsAvailable)
            {
                TrySendFireAndForget();
            }
        }

        /// <summary>Fire-and-forget: safe to call from non-async code.</summary>
        public void TrySendFireAndForget()
        {
            Task.Run(async () =>
            {
                try { await TrySendAsync().ConfigureAwait(false); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        private async Task TrySendAsync()
        {
            // Skip if already running: that run looks at the file again before it ends.
            if (!await _lock.WaitAsync(0).ConfigureAwait(false)) return;
            try
            {
                while (true)
                {
                    List<string> waiting = _pending.All();
                    if (waiting.Count == 0) return;

                    List<string> batch = waiting.GetRange(0, Math.Min(BatchSize, waiting.Count));
                    if (!await SendAsync(batch).ConfigureAwait(false)) return;   // kept for the next try
                    _pending.Remove(batch);
                }
            }
            finally
            {
                _lock.Release();
            }
        }

        private static async Task<bool> SendAsync(List<string> batch)
        {
            var payload = new List<Dictionary<string, string>>(batch.Count);
            foreach (string call in batch)
                payload.Add(new Dictionary<string, string> { { "callsign", call } });

            string calls = string.Join(" ", batch);
            try
            {
                var content = new StringContent(JsonConvert.SerializeObject(payload), Encoding.UTF8, "application/json");
                HttpResponseMessage response = await _http.PostAsync(EndpointUrl, content).ConfigureAwait(false);
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var result = JsonConvert.DeserializeObject<ServerResponse>(body);
                bool ok = result != null && result.success;

                Log.Warn("New callsigns sent to the server: " + calls + " | "
                         + (ok ? "added " + result.inserted + ", already there " + result.ignored
                               : "NOT accepted, kept for later. HTTP " + (int)response.StatusCode + " "
                                 + body.Substring(0, Math.Min(200, body.Length))));
                return ok;
            }
            catch (Exception ex)
            {
                Log.Warn("New callsigns not sent, kept for later: " + calls + " | " + ex.Message);
                return false;
            }
        }

        private class ServerResponse
        {
            public bool success { get; set; }
            public int inserted { get; set; }
            public int ignored { get; set; }
        }

        public void Dispose()
        {
            NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        }
    }
}
