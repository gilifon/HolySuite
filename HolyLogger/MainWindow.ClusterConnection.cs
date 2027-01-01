using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // The spot feed: connecting to HolyCluster, reading the spots that arrive, and turning the cluster on
    // and off.
    public partial class MainWindow
    {
        private static void AppendClusterLog(string message)
        {
            try
            {
                string dir = System.IO.Path.GetDirectoryName(ClusterLogPath);
                if (!System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                string line = string.Format("[{0:yyyy-MM-dd HH:mm:ss}] {1}{2}",
                    DateTime.Now, message, Environment.NewLine);
                AppendWithLimit(ClusterLogPath, line, 2 * 1024 * 1024);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Past the limit the file is kept as "...prev.log", in place of the one before it, as holylogger.log is.
        internal static void AppendWithLimit(string path, string line, long limit)
        {
            var file = new System.IO.FileInfo(path);
            if (file.Exists && file.Length > limit)
            {
                string prev = System.IO.Path.ChangeExtension(path, ".prev.log");
                System.IO.File.Delete(prev);
                System.IO.File.Move(path, prev);
            }
            System.IO.File.AppendAllText(path, line, Encoding.UTF8);
        }

        private async Task ConnectClusterWebSocketAsync(TextBlock statusText, ObservableCollection<ClusterSpotViewItem> spots)
        {
            CloseClusterWebSocket();
            clusterWebSocketCts = new CancellationTokenSource();
            CancellationToken token = clusterWebSocketCts.Token;
            int attempt = 0;
            bool connectedBefore = false;

            AppendClusterLog("Cluster connection started.");

            while (!token.IsCancellationRequested)
            {
                attempt++;
                try
                {
                    DisposeClusterWebSocket();
                    clusterWebSocket = new ClientWebSocket();

                    AppendClusterLog(string.Format("Connecting to cluster (attempt {0})...", attempt));

                    // The attempt is given a deadline, because ConnectAsync has none of its own. A
                    // network that REFUSES is not the problem - Windows gives up on that in about
                    // twenty seconds and the loop below comes round again. The problem is a network
                    // that accepts the connection and then never answers: a captive portal, the hotel
                    // wifi still waiting for someone to click "I agree". There the wait never ends,
                    // the loop never comes round, and the cluster stays silently dead until the
                    // window is closed and reopened. Cancelling the attempt puts it back in the loop.
                    using (var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(token))
                    {
                        attemptCts.CancelAfter(ClusterConnectTimeoutMs);
                        try
                        {
                            await clusterWebSocket.ConnectAsync(new Uri(HolyClusterWebSocketUrl), attemptCts.Token);
                        }
                        catch (OperationCanceledException) when (!token.IsCancellationRequested)
                        {
                            // The deadline, not the window closing. Say which, and let the loop retry.
                            throw new TimeoutException("The cluster did not answer within "
                                + (ClusterConnectTimeoutMs / 1000) + " seconds.");
                        }
                    }
                    AppendClusterLog("Connected successfully.");
                    attempt = 0;
                    // Everything the server sends from here that is OLDER than this moment is backlog.
                    // NOT AFTER A DROPPED CONNECTION (2027-01-01): he was here all the time, so what was spotted while
                    // the line was down is news. It rang for none of it. Spots he already had are not rung again:
                    // the server sends only what came after the last one, and ApplyClusterPayload knows the rest.
                    if (!connectedBefore) _clusterConnectedUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                    connectedBefore = true;

                    if (statusText != null)
                    {
                        _ = statusText.Dispatcher.BeginInvoke(new Action(() =>
                        {
                            statusText.Text = "(connected)";
                            statusText.Foreground = new SolidColorBrush(Color.FromRgb(0, 190, 0));
                        }));
                    }

                    string initJson = clusterLastSpotTime > 0
                        ? "{\"last_time\":" + clusterLastSpotTime.ToString(CultureInfo.InvariantCulture) + "}"
                        : "{\"initial\":true}";

                    byte[] initBytes = Encoding.UTF8.GetBytes(initJson);
                    await clusterWebSocket.SendAsync(new ArraySegment<byte>(initBytes), WebSocketMessageType.Text, true, token);

                    await ReceiveClusterMessagesAsync(statusText, spots, token);

                    AppendClusterLog("WebSocket receive loop ended (connection closed by server).");
                }
                catch (OperationCanceledException)
                {
                    AppendClusterLog("Cluster connection cancelled (window closed).");
                    break;
                }
                catch (Exception ex)
                {
                    AppendClusterLog(string.Format("Disconnected with error: {0}", ex.Message));
                }

                if (token.IsCancellationRequested)
                    break;

                AppendClusterLog("Waiting 10 seconds before reconnecting...");
                if (statusText != null)
                {
                    _ = statusText.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        statusText.Text = "(reconnecting...)";
                        statusText.Foreground = Brushes.Orange;
                    }));
                }

                try
                {
                    await Task.Delay(10000, token);
                }
                catch (OperationCanceledException)
                {
                    AppendClusterLog("Cluster connection cancelled during reconnect wait (window closed).");
                    break;
                }
            }

            if (statusText != null)
            {
                _ = statusText.Dispatcher.BeginInvoke(new Action(() =>
                {
                    statusText.Text = "(disconnected)";
                    statusText.Foreground = Brushes.Red;
                }));
            }
        }

        private async Task ReceiveClusterMessagesAsync(TextBlock statusText, ObservableCollection<ClusterSpotViewItem> spots, CancellationToken cancellationToken)
        {
            byte[] buffer = new byte[8192];

            while (clusterWebSocket != null && clusterWebSocket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
            {
                WebSocketReceiveResult result;
                using (var ms = new MemoryStream())
                {
                    do
                    {
                        result = await clusterWebSocket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
                        if (result.MessageType == WebSocketMessageType.Close)
                        {
                            await clusterWebSocket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closed", CancellationToken.None);
                            if (statusText != null)
                            {
                                _ = statusText.Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    statusText.Text = "(disconnected)";
                                    statusText.Foreground = Brushes.Red;
                                }));
                            }
                            return;
                        }

                        ms.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    string payload = Encoding.UTF8.GetString(ms.ToArray());
                    await ApplyClusterPayload(payload, spots);
                }
            }
        }

        private string ExtractClusterSpotLocator(JToken spotToken, string comment)
        {
            if (spotToken == null)
            {
                return ExtractValidMaidenheadLocator(comment);
            }

            string[] preferredFieldNames =
            {
                "locator", "dx_locator", "grid", "dx_grid", "dxlocator", "maidenhead", "dx_loc"
            };

            foreach (string fieldName in preferredFieldNames)
            {
                JToken valueToken = spotToken[fieldName];
                string locator = string.Empty;

                if (valueToken != null && valueToken.Type == JTokenType.Array)
                {
                    var arr = valueToken as JArray;
                    if (arr != null && arr.Count >= 2)
                    {
                        double lon;
                        double lat;
                        if (double.TryParse(arr[0].ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out lon)
                            && double.TryParse(arr[1].ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out lat))
                        {
                            try
                            {
                                locator = MaidenheadLocator.LatLngToLocator(lat, lon);
                            }
                            catch
                            {
                                locator = string.Empty;
                            }
                        }
                    }
                }

                if (string.IsNullOrWhiteSpace(locator))
                {
                    locator = ExtractValidMaidenheadLocator(valueToken != null ? valueToken.ToString() : string.Empty);
                }

                if (!string.IsNullOrWhiteSpace(locator))
                {
                    return locator;
                }
            }

            var spotObject = spotToken as JObject;
            if (spotObject != null)
            {
                foreach (var prop in spotObject.Properties())
                {
                    string name = prop.Name ?? string.Empty;
                    if (name.IndexOf("loc", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("grid", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        string locator = ExtractValidMaidenheadLocator(prop.Value != null ? prop.Value.ToString() : string.Empty);
                        if (!string.IsNullOrWhiteSpace(locator))
                        {
                            return locator;
                        }
                    }
                }
            }

            return ExtractValidMaidenheadLocator(comment);
        }

        // THE FIRST BATCH AFTER THE START IS UP TO 1500 SPOTS (2027-01-01). Read in one go it held the window for a second or
        // two on a busy computer, and his diary had such a freeze six times. The text is taken apart beside the window's
        // thread, and every few spots the window gets its turn. The spots read so far go into the list BEFORE that:
        // a mark that changes meanwhile (a QSO logged, an answer of QRZ) then reaches them too.
        private async Task ApplyClusterPayload(string payload, ObservableCollection<ClusterSpotViewItem> spots)
        {
            try
            {
                JObject root = payload.Length < 50000 ? JObject.Parse(payload) : await Task.Run(() => JObject.Parse(payload));
                JToken spotsToken;
                if (!root.TryGetValue("spots", out spotsToken) || spotsToken == null || spotsToken.Type != JTokenType.Array)
                {
                    return;
                }

                // Use the cached worked-countries set (rebuilt only when the log changes) instead of
                // rescanning all ~11k QSOs on every payload. Also build an O(1) lookup of logged DX
                // callsigns ONCE per payload, so the per-spot "in log?" test is a hash lookup instead
                // of a linear scan of the entire log for every single spot. With a big log this is the
                // difference between the UI thread freezing on each spot batch and staying responsive.
                var workedCountries = clusterWorkedCountries ?? GetWorkedCountriesFromLog();
                var confirmedEntities = GetClusterConfirmedEntities();   // LoTW-confirmed names (empty if never fetched)
                var loggedDxCalls = BuildLoggedDxCallSet();

                var newItems = new System.Collections.Generic.List<ClusterSpotViewItem>();
                int listed = 0, read = 0;
                Action putInList = () =>
                {
                    for (; listed < newItems.Count; listed++)
                    {
                        AskAgainIfHomeCame(newItems[listed]);
                        clusterAllSpots.Insert(0, newItems[listed]);
                    }
                };
                var turn = System.Diagnostics.Stopwatch.StartNew();

                foreach (JToken spotToken in spotsToken)
                {
                    if (++read % 25 == 0 && turn.ElapsedMilliseconds > 30)
                    {
                        putInList();
                        await System.Windows.Threading.Dispatcher.Yield(DispatcherPriority.Background);
                        workedCountries = clusterWorkedCountries ?? GetWorkedCountriesFromLog();   // the log may have changed
                        confirmedEntities = GetClusterConfirmedEntities();
                        loggedDxCalls = BuildLoggedDxCallSet();
                        turn.Restart();
                    }

                    // ONE BROKEN SPOT COSTS ONLY ITSELF (2027-01-01). A frequency that is no number threw the whole
                    // batch away, and the good ones in it, already marked as seen, never came back.
                    try
                    {
                        var item = ReadClusterSpot(spotToken, workedCountries, confirmedEntities, loggedDxCalls);
                        if (item != null) newItems.Add(item);
                    }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                }

                if (newItems.Count == 0)
                    return;

                // Single dispatcher call for the whole batch
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    putInList();

                    // A spot of the operator's own callsign goes to the Spotted window too.
                    RefreshSpottedMyCall();
                    foreach (var item in newItems)
                    {
                        if (!IsSpottedMe(item.DXCallsign)) continue;
                        double kHz;
                        double.TryParse(item.FreqText, NumberStyles.Float, CultureInfo.InvariantCulture, out kHz);
                        ReportSpotted(new SpottedReport
                        {
                            TimeUtc = item.UnixTime > 0 ? DateTimeOffset.FromUnixTimeSeconds(item.UnixTime).UtcDateTime : DateTime.UtcNow,
                            Source = "Cluster",
                            HeardBy = item.SpotterCallsign,
                            Country = string.Empty,
                            FreqKhz = kHz,
                            Mode = item.Mode,
                            Signal = string.Empty,
                            Remark = item.Comment,
                            Key = "C|" + item.SpotKey,
                            Lat = item.SpotterLat,
                            Lon = item.SpotterLon,
                        });
                    }
                    // Trim excess once after inserting the whole batch
                    while (clusterAllSpots.Count > 1500)
                    {
                        var evicted = clusterAllSpots[clusterAllSpots.Count - 1];
                        if (evicted.SpotKey != null)
                            clusterSpotKeys.Remove(evicted.SpotKey);
                        clusterAllSpots.RemoveAt(clusterAllSpots.Count - 1);
                    }

                    // ONLY WHILE THE CLUSTER WINDOW IS OPEN. Closing it does not close the connection -
                    // the spots still feed the map in the main window - so the alerts went on sounding
                    // for a table nobody had in front of them. A sound is a summons: it says "look at
                    // the cluster", and there is nothing to look at. clusterWindow is set to null when
                    // that window closes, which makes it the whole test.
                    // The Test buttons in Cluster Settings are unaffected: they play the sound directly.
                    if (clusterWindow != null)
                    {
                        // The watch list is asked FIRST: a callsign the operator typed in himself is the
                        // one he is waiting for, so it wins the single ring a batch is allowed.
                        if (newItems.Any(ClusterSpotQualifiesForAlertCallsignAlert))
                            PlayAlertCallsignAlert();
                        else if (newItems.Any(ClusterSpotQualifiesForNewCountryAlert))
                            PlayNewCountrySpotAlert();
                        else if (newItems.Any(ClusterSpotQualifiesForCertificateAlert))
                            PlayCertificateSpotAlert();
                        else if (newItems.Any(ClusterSpotQualifiesForUnconfirmedAlert))
                            PlayUnconfirmedSpotAlert();
                    }

                    RefreshClusterVisibleSpotsKeepingRows();
                }));
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // One spot of the feed, or null when it is here already.
        private ClusterSpotViewItem ReadClusterSpot(JToken spotToken, HashSet<string> workedCountries,
                                                    HashSet<string> confirmedEntities, HashSet<string> loggedDxCalls)
        {
            string dx = (string)spotToken["dx_callsign"] ?? string.Empty;
            string spotter = (string)spotToken["spotter_callsign"] ?? string.Empty;
            long unixTime = spotToken["time"] != null ? (long)spotToken["time"] : 0;
            string key = dx + "|" + spotter + "|" + unixTime.ToString(CultureInfo.InvariantCulture);

            if (clusterSpotKeys.Contains(key))
            {
                return null;
            }

            double freq = spotToken["freq"] != null ? (double)spotToken["freq"] : 0;
            string bandText = spotToken["band"] != null ? spotToken["band"].ToString() : string.Empty;
            string mode = (string)spotToken["mode"] ?? string.Empty;
            string comment = (string)spotToken["comment"] ?? string.Empty;
            // Where the spot came from. HolyCluster tags only its three award-programme
            // collectors ("pota"/"sota"/"wwff"); an ordinary DX-cluster spot carries no
            // "type" at all, so no tag means telnet. Kept as one of the four lowercase
            // names the Spot Source settings frame stores.
            string spotSource = ClusterBands.NormalizeClusterSpotSource((string)spotToken["type"]);
            // The feed says itself which spots are DXpeditions ("is_dxpedition"), so nothing
            // here has to keep a list of them or guess from a callsign.
            bool isDxpedition = spotToken["is_dxpedition"] != null
                                && spotToken["is_dxpedition"].Type == JTokenType.Boolean
                                && (bool)spotToken["is_dxpedition"];
            string dxLocator = ExtractClusterSpotLocator(spotToken, comment);
            // Its zones, when it knows them (-1 when not).
            Func<string, int, int> zoneOf = (name, top) =>
            {
                var z = spotToken[name];
                int n;
                return z != null && int.TryParse(z.ToString(), System.Globalization.NumberStyles.Integer, CultureInfo.InvariantCulture, out n)
                       && n >= 1 && n <= top ? n : 0;
            };
            int feedCq = zoneOf("dx_cq_zone", 40), feedItu = zoneOf("dx_itu_zone", 90);

            double? dxLat = null;
            double? dxLon = null;
            var dxLocToken = spotToken["dx_loc"];
            if (dxLocToken != null && dxLocToken.Type == JTokenType.Array)
            {
                var arr = dxLocToken as Newtonsoft.Json.Linq.JArray;
                if (arr != null && arr.Count >= 2)
                {
                    double tmpLon, tmpLat;
                    if (double.TryParse(arr[0].ToString(), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out tmpLon)
                        && double.TryParse(arr[1].ToString(), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out tmpLat))
                    {
                        dxLon = tmpLon;
                        dxLat = tmpLat;
                    }
                }
            }

            double? spotterLat = null;
            double? spotterLon = null;
            var spotterLocToken = spotToken["spotter_loc"];
            if (spotterLocToken != null && spotterLocToken.Type == Newtonsoft.Json.Linq.JTokenType.Array)
            {
                var arr2 = spotterLocToken as Newtonsoft.Json.Linq.JArray;
                if (arr2 != null && arr2.Count >= 2)
                {
                    double tmpLon2, tmpLat2;
                    if (double.TryParse(arr2[0].ToString(), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out tmpLon2)
                        && double.TryParse(arr2[1].ToString(), System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out tmpLat2))
                    {
                        spotterLon = tmpLon2;
                        spotterLat = tmpLat2;
                    }
                }
            }

            // Fall back to the spotter's DXCC-entity location when the cluster didn't send
            // spotter_loc, so the spotter->DX arc can be drawn (and highlighted on hover)
            // for every spot, not only the few that carry exact spotter coordinates.
            if ((!spotterLat.HasValue || !spotterLon.HasValue) && !string.IsNullOrWhiteSpace(spotter))
            {
                try
                {
                    var spDxcc = CountryLookup.Shared.Resolve(spotter.Trim());
                    if (spDxcc != null && !string.IsNullOrWhiteSpace(spDxcc.Locator))
                    {
                        var spll = MaidenheadLocator.LocatorToLatLng(spDxcc.Locator);
                        spotterLat = spll.Lat;
                        spotterLon = spll.Long;
                    }
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }

            var dxccInfo = CountryLookup.Shared.Resolve(dx.Trim());
            string countryName = dxccInfo != null ? dxccInfo.Name : string.Empty;
            string flagPath = GetFlagPathFromCountryName(countryName);
            // cty.dat alone gives a name without a number; the number is then found by the name.
            int dxccCode = ClusterEntityCodeOf(dxccInfo);
            var item = new ClusterSpotViewItem
            {
                UnixTime = unixTime,
                TimeUtc = unixTime > 0
                    ? DateTimeOffset.FromUnixTimeSeconds(unixTime).UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture)
                    : string.Empty,
                FreqText = freq > 0 ? freq.ToString("0.0", CultureInfo.InvariantCulture) : string.Empty,
                FreqDisplayText = freq > 0 ? ((freq >= 1000 ? (freq / 1000.0) : freq).ToString("0.000", CultureInfo.InvariantCulture)) : string.Empty,
                BandText = bandText,
                Mode = mode,
                DXCallsign = dx,
                SpotterCallsign = spotter,
                Comment = comment,
                SpotSource = spotSource,
                Locator = dxLocator,
                DxLat = dxLat,
                DxLon = dxLon,
                SpotterLat = spotterLat,
                SpotterLon = spotterLon,
                Country = countryName,
                DxccCode = dxccCode,
                FlagPath = flagPath,
                IsDxpedition = isDxpedition,
                FeedCqZone = feedCq,
                FeedItuZone = feedItu,
                SpotKey = key
            };

            MarkSpotCallsign(item, dxccInfo, workedCountries, confirmedEntities, loggedDxCalls);

            // Only now, when it was read whole: a broken one with an impossible time would be "the last spot",
            // and the next connection would ask for what came after it - nothing.
            clusterSpotKeys.Add(key);
            if (unixTime > clusterLastSpotTime)
            {
                clusterLastSpotTime = unixTime;
            }

            return item;
        }

        private static int ClusterEntityCodeOf(DXCC dxcc)
        {
            return dxcc == null || !dxcc.IsDxccEntity ? 0
                 : dxcc.DxccCode > 0 ? dxcc.DxccCode
                 : CountryLookup.Shared.EntityCodeForCountry(dxcc.Name);
        }

        // Everything the look of a spot's callsign depends on. For a spot from the feed, and for a callsign
        // read by the decoder (LookOfCallsign): one test for both, so they cannot come out different.
        // dxcc: the callsign's country, worked out once by the caller - it was worked out up to seven times for one spot.
        private void MarkSpotCallsign(ClusterSpotViewItem item, DXCC dxcc, HashSet<string> workedCountries,
                                      HashSet<string> confirmedEntities, HashSet<string> loggedDxCalls)
        {
            string dx = item.DXCallsign;
            if (string.IsNullOrWhiteSpace(dx)) dxcc = null;
            SpotHome.Info home;
            item.HomeWasKnown = SpotHome.TryGet(dx, out home);   // before the marks that ask for it
            item.IsInLog = !string.IsNullOrWhiteSpace(dx) && loggedDxCalls.Contains(dx.Trim());
            item.IsNewBandOrMode = IsSpotNewBandOrMode(dx, item.BandText, item.Mode);
            item.IsMyCallsign = IsMyStationCallsign(dx);
            item.IsNeededCountry = IsNeededCountry(dxcc, workedCountries);
            item.IsUnconfirmedCountry = IsUnconfirmedCountry(dxcc, workedCountries, confirmedEntities);
            item.IsLotwUser = LotwUserService.IsLotwUser(dx);
            item.NeededFor = ClusterNeededFor(dx, item.BandText, item.Mode, dxcc);
            MarkClusterAlertSpot(item);
        }

        // QRZ ANSWERED BETWEEN THE READING OF A SPOT AND ITS PLACE IN THE LIST (2027-01-01). The answer marks the spots
        // in the list (CertificateWatch_LookedUp) and this one was not there yet, so an alert on its USA state, or
        // a certificate that needs it, never came. Called on the window's thread, just before it goes in: an
        // answer that comes later finds it there.
        private void AskAgainIfHomeCame(ClusterSpotViewItem item)
        {
            SpotHome.Info home;
            if (item.HomeWasKnown || !SpotHome.TryGet(item.DXCallsign, out home)) return;
            item.HomeWasKnown = true;
            item.NeededFor = ClusterNeededFor(item.DXCallsign, item.BandText, item.Mode);
            MarkClusterAlertSpot(item);
        }

        // A CALLSIGN IN THE DECODED TEXT LOOKS AS IT WOULD IN THE CLUSTER (his request, 2026-12-14): it is made
        // into a spot on the band and mode it was heard on, and asked the spot's own questions. No sound - he
        // does not want to be disturbed. A DXpedition is known only from the feed, so it is one when the cluster
        // has a spot that says so.
        private CallsignAppearance LookOfCallsign(string call, string band, string mode)
        {
            if (clusterWorkedCountries == null) clusterWorkedCountries = GetWorkedCountriesFromLog();
            var dxcc = CountryLookup.Shared.Resolve(call);
            // The zones too come from a cluster spot of the same callsign, when there is one.
            var spotted = clusterAllSpots == null ? null : clusterAllSpots.FirstOrDefault(s => (s.FeedCqZone > 0 || s.FeedItuZone > 0)
                          && string.Equals((s.DXCallsign ?? string.Empty).Trim(), call, StringComparison.OrdinalIgnoreCase));
            var item = new ClusterSpotViewItem
            {
                DXCallsign = call, BandText = band, Mode = mode,
                Country = dxcc != null ? dxcc.Name : string.Empty,
                DxccCode = ClusterEntityCodeOf(dxcc),
                FeedCqZone = spotted != null ? spotted.FeedCqZone : 0,
                FeedItuZone = spotted != null ? spotted.FeedItuZone : 0,
                IsDxpedition = clusterAllSpots != null && clusterAllSpots.Any(s => s.IsDxpedition
                               && string.Equals((s.DXCallsign ?? string.Empty).Trim(), call, StringComparison.OrdinalIgnoreCase))
            };
            MarkSpotCallsign(item, dxcc, clusterWorkedCountries, GetClusterConfirmedEntities(), BuildLoggedDxCallSet());
            return new CallsignAppearance
            {
                Ink = CallsignLook.InkOf(item.IsMyCallsign, item.IsNeededCountry, item.IsUnconfirmedCountry, item.IsInLog, true),
                Patch = CallsignLook.PatchOf(item.IsMyCallsign, item.IsLotwUser, true),
                Frame = CallsignLook.FrameOf(item.NeededFor != null, item.IsDxpedition),
                AlertFrame = item.ShowsAlertFrame ? CallsignLook.AlertFrame : null,
                Star = item.IsInLog && item.IsNewBandOrMode,
                Why = WhyThisLook(item)
            };
        }

        // What the look says, in words, a line for each mark - for the card that opens when the mouse is on the
        // callsign (his request, 2026-12-14). The alert lines are the cluster's own (ClusterAlertReason).
        // withLotw false: no "Uses LoTW." line - the cluster's small card says it with its yellow paper instead.
        private static string WhyThisLook(ClusterSpotViewItem item, bool withLotw = true)
        {
            var why = new List<string>();
            if (item.EntityAlertTip != null) why.Add(item.EntityAlertTip);
            if (item.IsNeededCountry) why.Add(CallsignLook.InRows("New entity:", "you have never worked " + item.Country + "."));
            else if (item.IsUnconfirmedCountry) why.Add(CallsignLook.InRows("You worked " + item.Country + ",", "but it is not confirmed on LoTW."));
            if (item.IsInLog)
                why.Add(item.IsNewBandOrMode ? CallsignLook.InRows("Worked before,", "but not on this band or not in this mode.")
                                             : "You worked this station before.");
            if (item.IsDxpedition && (item.EntityAlertTip == null || item.EntityAlertTip.IndexOf("DXpedition", StringComparison.Ordinal) < 0))
                why.Add("It is a DXpedition.");
            if (item.IsLotwUser && withLotw) why.Add("Uses LoTW.");
            return why.Count == 0 ? null : string.Join(Environment.NewLine, why);
        }

        private void DisposeClusterWebSocket()
        {
            try
            {
                if (clusterWebSocket != null)
                {
                    clusterWebSocket.Dispose();
                    clusterWebSocket = null;
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void CloseClusterWebSocket()
        {
            try
            {
                if (clusterWebSocketCts != null)
                {
                    clusterWebSocketCts.Cancel();
                    clusterWebSocketCts.Dispose();
                    clusterWebSocketCts = null;
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            try
            {
                if (clusterWebSocket != null)
                {
                    clusterWebSocket.Dispose();
                    clusterWebSocket = null;
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        public void UpdateClusterMapFromSettings()
        {
            if (Properties.Settings.Default.ClusterMapEnabled)
            {
                UpdateClusterSpotsOnMap();
            }
            else
            {
                ClearClusterSpotsFromMap();
            }
        }

        public void HandleClusterActiveChanged(bool isActive)
        {
            if (!isActive)
            {
                if (clusterWindow != null)
                {
                    clusterWindow.Close();
                }
                CloseClusterWebSocket();
                ClearClusterSpotsFromMap();
                if (clusterVisibleSpots != null)
                {
                    clusterVisibleSpots.Clear();
                }
            }
            else
            {
                // Initialize cluster data structures if needed
                if (clusterVisibleSpots == null)
                {
                    clusterVisibleSpots = new BulkObservableCollection<ClusterSpotViewItem>();
                }
                if (clusterWorkedCountries == null)
                {
                    clusterWorkedCountries = GetWorkedCountriesFromLog();
                }
                Log.Step("cluster: worked countries read from the log");

                // Load filter settings even if window is not shown
                clusterLastMinutesFilterValue = LoadClusterLastMinutesFilterSetting();

                // Refresh visible spots and map with any existing data
                RefreshClusterVisibleSpots();
                Log.Step("cluster: visible spots refreshed");

                // Start WebSocket connection for cluster activity
                StartClusterConnectionAsync();
                Log.Step("cluster: websocket connection started");

                // Open window only if Visible is checked - and AFTER the main window has been painted.
                //
                // THE SMALL WINDOW USED TO ARRIVE FIRST. This runs from the main window's Loaded, which
                // is over before that window has been drawn even once; the cluster is small and paints
                // in a moment, so it stood on the screen a second and a half ahead of the program it
                // belongs to (measured 2026-09-03: cluster shown +5.9s, main window painted +7.5s).
                // The operator saw the cluster appear out of nothing and then waited for the log.
                //
                // The CONNECTION is not held back - only the window. Spots keep arriving for the map
                // and for the alert sounds exactly as before.
                if (Properties.Settings.Default.ShowClusterWindowOption && clusterWindow == null)
                {
                    if (_mainWindowPainted)
                    {
                        GenerateNewClusterWindow();
                    }
                    else
                    {
                        EventHandler openWhenPainted = null;
                        openWhenPainted = (s, e) =>
                        {
                            ContentRendered -= openWhenPainted;
                            Log.Step("painted: cluster window - starting");
                            if (Properties.Settings.Default.ClusterActive &&
                                Properties.Settings.Default.ShowClusterWindowOption &&
                                clusterWindow == null)
                                GenerateNewClusterWindow();
                            Log.Step("painted: cluster window - done");
                        };
                        ContentRendered += openWhenPainted;
                    }
                }
            }
        }

        private async void StartClusterConnectionAsync()
        {
            // Speaking the words takes about a second, far too long to do when the spot arrives,
            // so the files are made now, in the background, before the first spot can land.
            if (VoiceAlerts.IsVoiceName(Properties.Settings.Default.ClusterNewCountrySound) ||
                VoiceAlerts.IsVoiceName(Properties.Settings.Default.ClusterAlertCallSound) ||
                VoiceAlerts.IsVoiceName(Properties.Settings.Default.ClusterUnconfirmedSound))
            {
                VoiceAlerts.PrepareInBackground();
            }

            if (clusterVisibleSpots == null)
            {
                clusterVisibleSpots = new BulkObservableCollection<ClusterSpotViewItem>();
            }

            await ConnectClusterWebSocketAsync(null, clusterVisibleSpots);
        }

        public void HandleClusterVisibilityChanged(bool isVisible)
        {
            if (!Properties.Settings.Default.ClusterActive)
            {
                return; // Don't show window if cluster is not active
            }

            if (isVisible)
            {
                if (clusterWindow == null)
                {
                    GenerateNewClusterWindow();
                }
            }
            else
            {
                if (clusterWindow != null)
                {
                    clusterWindow.Close();
                }
            }
        }
    }
}
