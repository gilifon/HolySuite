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
    // The list of spots shown now: rebuilding it, the counts per band, the spots on the map and the LoTW
    // marks.
    public partial class MainWindow
    {
        // WHY THE WHOLE LIST WAS DRAWN AGAIN, in the diary (his report, 2027-01-01: "I move with my mouse and sometimes it
        // is reprinted"). Who asked for it, and where the mouse was. Rows that only come and go are not written.
        private void LogClusterRedraw(List<ClusterSpotViewItem> rows)
        {
            try
            {
                int before = clusterVisibleSpots.Count;
                bool same = before == rows.Count && clusterVisibleSpots.SequenceEqual(rows);
                string mouse = clusterBandRowPanel != null && clusterBandRowPanel.IsMouseOver ? "on the band boxes"
                             : clusterSpotsDataGrid != null && clusterSpotsDataGrid.IsMouseOver ? "on the list"
                             : clusterWindow != null && clusterWindow.IsMouseOver ? "elsewhere in the cluster window" : "outside the cluster window";
                Log.Warn("CLUSTER LIST drawn again: " + before + " -> " + rows.Count + " rows" + (same ? " (the same ones)" : "")
                         + " | mouse " + mouse
                         + (_clusterHoverBandOverride != null ? " | showing only band " + _clusterHoverBandOverride : "")
                         + " | asked by " + FreezeWatch.Frames(new StackTrace(2, false), 4, ownOnly: true));
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void RefreshClusterVisibleSpots()
        {
            if (clusterVisibleSpots == null)
            {
                return;
            }

            bool lotwOnly = Properties.Settings.Default.ClusterLotwOnly;
            long clusterCutoffUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (clusterLastMinutesFilterValue * 60L);
            var ordered = clusterAllSpots.Where(s => IsClusterBandEnabled(s.BandText) && IsClusterModeEnabled(s.Mode))
                                         .Where(s => IsClusterSpotSourceEnabled(s.SpotSource))
                                         .Where(s => !lotwOnly || s.IsLotwUser)
                                         .Where(IsClusterSpotLetByOnly)
                                         .Where(s => s.UnixTime > 0 && s.UnixTime >= clusterCutoffUnix)
                                         .OrderByDescending(s => s.UnixTime);

            // A watched callsign spotted on a band or mode the table is not showing does NOT join the
            // list: in Live Scale the list is a frequency scale, and a 7 MHz row among 14 MHz ones lands
            // at the far end where nobody looks. It is lifted out and pinned above the table instead
            // (user, 2026-09-03). Newest per callsign+band, and the same "Last N min" window as the table.
            List<ClusterSpotViewItem> stripSpots = null;
            if (HasClusterAlerts())
            {
                stripSpots = clusterAllSpots
                    .Where(s => s.IsAlertCallsign)
                    .Where(s => s.UnixTime > 0 && s.UnixTime >= clusterCutoffUnix)
                    .Where(s => !(IsClusterBandEnabled(s.BandText) && IsClusterModeEnabled(s.Mode) &&
                                  IsClusterSpotSourceEnabled(s.SpotSource) &&
                                  (!lotwOnly || s.IsLotwUser)))
                    .GroupBy(s => (s.DXCallsign ?? string.Empty).Trim().ToUpperInvariant() + "|" + ClusterBands.NormalizeClusterBandKey(s.BandText))
                    .Select(g => g.OrderByDescending(x => x.UnixTime).First())
                    .OrderByDescending(s => s.UnixTime)
                    .ToList();   // NO CAP (user, 2026-10-25): every alert is seen; the strip scrolls instead
            }
            // THE ONE THE RADIO IS ON GOES IN THE FRAME (user, 2026-10-26). A pinned spot double-clicked
            // sent the radio to it, but the red frame is in the table and the table had no row there - so
            // the frame sat on empty space. While the radio is on its frequency it joins the table (and
            // leaves the pinned lines); when the radio moves off, it goes back. UpdateClusterFrequencyHighlight
            // calls for this refresh whenever that set changes.
            clusterHiddenAlertCandidates = stripSpots;
            var alertsInFrame = new List<ClusterSpotViewItem>();
            double radioMhz = ClusterRadioFreqMhz();
            if (stripSpots != null && radioMhz > 0)
                alertsInFrame = stripSpots.Where(s => IsClusterSpotOnFreq(s, radioMhz)).ToList();
            if (stripSpots != null)
                foreach (var s in stripSpots.Where(s => s.UsaState.Length == 0))
                    s.UsaState = CertificateWatch.StateToShow(s.DXCallsign, s.DxccCode);
            _clusterAlertsInFrameSig = ClusterSpotKeysSig(alertsInFrame);
            clusterHiddenAlertSpots = stripSpots == null ? null : stripSpots.Except(alertsInFrame).ToList();

            List<ClusterSpotViewItem> collapsed;
            if (clusterLatestPerCallsignOn)
            {
                // Keep only the newest spot for each callsign+band. Source is newest-first, so the
                // first item seen for a (call|band) key is the one to keep. Then collapse again by
                // FREQUENCY: when two different stations sit on the same frequency, show only the newest
                // one (an older spot on that frequency is stale — the frequency is now the newer station's).
                // A watched call is exempt from THAT second pass: it must not be dropped because someone
                // else was spotted on the same frequency a minute later.
                collapsed = ordered
                    .GroupBy(s => (s.DXCallsign ?? string.Empty).Trim().ToUpperInvariant() + "|" + ClusterBands.NormalizeClusterBandKey(s.BandText))
                    .Select(g => g.First())
                    .GroupBy(s => s.IsAlertCallsign
                        ? "_W" + s.SpotKey                                            // watch list -> always its own group
                        : (s.FreqMhz > 0
                            ? s.FreqMhz.ToString("F5", CultureInfo.InvariantCulture)  // one entry per exact frequency
                            : "_" + s.SpotKey))                                       // no freq -> never collapse
                    .Select(g => g.OrderByDescending(x => x.UnixTime).First())
                    .OrderByDescending(s => s.UnixTime)
                    .ToList();
            }
            else
            {
                collapsed = ordered.ToList();
            }

            var filtered = collapsed.Take(500).ToList();
            // The 500 is a display cap, not a filter. On a busy evening a watched spot could be pushed
            // past it and disappear exactly when it matters, so any that fall outside are put back.
            if (collapsed.Count > filtered.Count && HasClusterAlerts())
                filtered.AddRange(collapsed.Skip(500).Where(s => s.IsAlertCallsign));
            filtered.AddRange(alertsInFrame.Where(s => !filtered.Contains(s)));

            // One pass over the log builds an O(1) lookup set; the old per-spot IsClusterCallsignInLog
            // scanned the whole log for EVERY spot (500 spots x 11k QSOs per refresh, on the UI thread).
            var loggedDxCalls = BuildLoggedDxCallSet();
            foreach (var item in filtered)
            {
                bool inLog = loggedDxCalls.Contains((item.DXCallsign ?? string.Empty).Trim());
                bool star = inLog && IsSpotNewBandOrMode(item.DXCallsign, item.BandText, item.Mode);
                item.IsInLog = inLog;
                item.IsNewBandOrMode = star;
                // Only the spots on show: QRZ.com is asked once about each callsign, and no more than needed.
                if (item.UsaState.Length == 0)
                    item.UsaState = CertificateWatch.StateToShow(item.DXCallsign, item.DxccCode);
            }

            // New spots from the feed, or a QSO saved or deleted: keep the rows already shown and change
            // only the ones that come or go. The "in the log" blue and the red star repaint their own
            // row (see ClusterSpotViewItem). Everything else (a filter clicked, a setting or the colours
            // changed) still redraws the whole table - about 0.7 s of a save went on that redraw.
            bool keptRows = _clusterRefreshKeepRows && clusterVisibleSpots.SyncTo(filtered, 40);
            if (!keptRows)
            {
                LogClusterRedraw(filtered);
                clusterVisibleSpots.ReplaceAll(filtered);   // one Reset event, one DataGrid layout pass
            }

            UpdateClusterFrequencyHighlight();

            // Re-align Live Scale AFTER the new rows have been laid out.
            //
            // The call above reaches ScrollClusterLiveScale synchronously, in the same call stack as the
            // ReplaceAll a few lines up - so it measures the table as it was BEFORE the new spots were
            // arranged. The engine's own retry only rescues the case where a row reports zero height;
            // right after a Reset the old containers usually still report their PREVIOUS height, so the
            // measurement looks valid, one wrong offset is applied, and nothing tries again.
            //
            // The result was a centre line that drifted off its row as spots arrived and stayed off,
            // until some later event - a turn of the VFO knob - happened to recompute it against a
            // settled layout, at which point the row snapped into the frame.
            if (clusterLiveScaleOn && !_clusterBandHoverActive)
                Dispatcher.BeginInvoke(new Action(ScrollClusterLiveScale),
                                       System.Windows.Threading.DispatcherPriority.Loaded);

            UpdateClusterSpotCountIndicator();
            UpdateClusterBandSpotCounts();
            RequestClusterHeaderAlignmentRefresh();
            UpdateClusterSpotsOnMap();
            RequestClusterAlertStripUpdate();
        }

        // Per-band spot counts shown under each band checkbox. Counts spots on each band within the
        // current "Last" time window and respecting the mode filter, independent of which bands are
        // enabled. Recomputed on every RefreshClusterVisibleSpots (new spot or "Last" change).
        private void UpdateClusterBandSpotCounts()
        {
            if (clusterBandSpotCountTexts == null || clusterBandSpotCountTexts.Count == 0)
            {
                return;
            }

            long cutoff = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (clusterLastMinutesFilterValue * 60L);
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (clusterAllSpots != null)
            {
                // When "Latest" is on the visible list keeps one row per callsign+band AND one row per
                // frequency (newest wins), so these per-band counters must apply the SAME collapse to
                // match the table. Iterate newest-first so "first seen = the one kept".
                var seen = clusterLatestPerCallsignOn ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                var seenFreq = clusterLatestPerCallsignOn ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) : null;
                IEnumerable<ClusterSpotViewItem> source = clusterLatestPerCallsignOn
                    ? clusterAllSpots.OrderByDescending(s => s.UnixTime)
                    : (IEnumerable<ClusterSpotViewItem>)clusterAllSpots;
                foreach (var s in source)
                {
                    if (s.UnixTime <= 0 || s.UnixTime < cutoff)
                        continue;
                    if (!IsClusterModeEnabled(s.Mode))
                        continue;
                    if (!IsClusterSpotSourceEnabled(s.SpotSource))
                        continue;
                    if (!IsClusterSpotLetByOnly(s))
                        continue;
                    if (string.IsNullOrWhiteSpace(s.BandText))
                        continue;
                    if (seen != null &&
                        !seen.Add((s.DXCallsign ?? string.Empty).Trim().ToUpperInvariant() + "|" + s.BandText.Trim().ToUpperInvariant()))
                        continue;   // already counted this callsign on this band
                    if (seenFreq != null &&
                        !seenFreq.Add(s.FreqMhz > 0 ? s.FreqMhz.ToString("F5", CultureInfo.InvariantCulture) : ("_" + s.SpotKey)))
                        continue;   // a newer station already occupies this frequency
                    counts.TryGetValue(s.BandText, out int c);
                    counts[s.BandText] = c + 1;
                }
            }

            foreach (var kv in clusterBandSpotCountTexts)
            {
                counts.TryGetValue(kv.Key, out int c);
                kv.Value.Text = c.ToString(CultureInfo.InvariantCulture);
            }
        }

        private void UpdateClusterSpotsOnMap()
        {
            if (MapControl == null || MapControl.Visibility != Visibility.Visible)
                return;
            if (!Properties.Settings.Default.ClusterMapEnabled)
                return;
            if (_dxQsoInProgress)
                return;
            if (HomeMapWaiting)
                return;   // it will draw the spots, these included, when the operator pauses
            if (_mapUpdateDebounceTimer == null)
            {
                DoUpdateClusterSpotsOnMap();
                return;
            }
            _mapUpdateDebounceTimer.Stop();
            _mapUpdateDebounceTimer.Start();
        }

        // homeToo: the home map is being shown as well (ShowHomeMap) - then the map draws home and
        // spots as ONE page instead of two, see MapUserControl.ShowHomeWithSpots.
        // Answers whether the spots were drawn; ShowHomeMap draws the plain home map when they were not.
        private bool DoUpdateClusterSpotsOnMap(bool homeToo = false)
        {
            if (MapControl == null || MapControl.Visibility != Visibility.Visible)
                return false;
            if (!Properties.Settings.Default.ClusterMapEnabled)
                return false;

            if (string.IsNullOrWhiteSpace(TB_MyLocator.Text))
                return false;

            if (clusterVisibleSpots == null)
                return false;

            try
            {
                var homell = MaidenheadLocator.LocatorToLatLng(TB_MyLocator.Text);
                var spots = new System.Collections.Generic.List<HolyLogger.ToolsUserControls.ClusterSpotInfo>();
                foreach (var spot in clusterVisibleSpots)
                {
                    if (spot.DxLat.HasValue && spot.DxLon.HasValue)
                    {
                        double freqMhz = 0;
                        if (double.TryParse(spot.FreqText ?? string.Empty, System.Globalization.NumberStyles.Float, CultureInfo.InvariantCulture, out double fv) && fv > 0)
                            freqMhz = fv >= 1000 ? fv / 1000.0 : fv;

                        spots.Add(new HolyLogger.ToolsUserControls.ClusterSpotInfo
                        {
                            Lat = spot.DxLat.Value,
                            Lon = spot.DxLon.Value,
                            SpotterLat = spot.SpotterLat,
                            SpotterLon = spot.SpotterLon,
                            Callsign = spot.DXCallsign ?? string.Empty,
                            Freq = freqMhz > 0 ? freqMhz.ToString("0.###", CultureInfo.InvariantCulture) : (spot.FreqText ?? string.Empty),
                            Mode = spot.Mode ?? string.Empty,
                            Color = GetBandColor(spot.BandText ?? string.Empty),
                            Band = ClusterBands.NormalizeClusterBandKey(spot.BandText),
                            IsOnFrequency = spot.IsOnFrequency
                        });
                    }
                }

                if (homeToo) MapControl.ShowHomeWithSpots(homell.Lat, homell.Long, GetMapRadiusKm(), spots);
                else MapControl.ShowClusterSpots(spots, homell.Lat, homell.Long, GetMapRadiusKm());
                return true;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private void ClearClusterSpotsFromMap()
        {
            if (MapControl == null)
                return;

            try
            {
                var emptySpots = new System.Collections.Generic.List<HolyLogger.ToolsUserControls.ClusterSpotInfo>();
                if (!string.IsNullOrWhiteSpace(TB_MyLocator.Text))
                {
                    var homell = MaidenheadLocator.LocatorToLatLng(TB_MyLocator.Text);
                    MapControl.ShowClusterSpots(emptySpots, homell.Lat, homell.Long, GetMapRadiusKm());
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void UpdateClusterSpotCountIndicator()
        {
            if (clusterSpotCountText == null)
            {
                return;
            }

            int count = clusterVisibleSpots != null ? clusterVisibleSpots.Count : 0;
            clusterSpotCountText.Text = count.ToString(CultureInfo.InvariantCulture);

            if (clusterNewCountryCountText != null)
            {
                int newCountry = clusterVisibleSpots != null
                    ? clusterVisibleSpots.Count(s => s.IsNeededCountry)
                    : 0;
                clusterNewCountryCountText.Text = newCountry.ToString(CultureInfo.InvariantCulture);
                // Black when there are no new countries, red when there are.
                clusterNewCountryCountText.Foreground = newCountry > 0 ? (Brush)Brushes.Red : ThemeManager.Brush("TextBrush");
                if (newCountry > _lastNewCountryCount)
                    StartNewCountryBlink();
                _lastNewCountryCount = newCountry;
            }

            if (clusterUnconfirmedCountText != null)
            {
                int unconfirmed = clusterVisibleSpots != null
                    ? clusterVisibleSpots.Count(s => s.IsUnconfirmedCountry)
                    : 0;
                clusterUnconfirmedCountText.Text = unconfirmed.ToString(CultureInfo.InvariantCulture);
                // Theme text at 0, amber when there are worked-but-unconfirmed spots on view.
                clusterUnconfirmedCountText.Foreground = unconfirmed > 0
                    ? (Brush)new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00))
                    : ThemeManager.Brush("TextBrush");
            }
        }

        // The LoTW user list is read on a worker at startup, so a spot built before it landed was
        // marked "not a LoTW user" for want of the list. Cheap to put right - the buffer holds 1500
        // spots at most - and called only when the list arrives late (see OnLotwUserListReady).
        internal void RefreshClusterLotwMarks()
        {
            if (clusterAllSpots == null || clusterAllSpots.Count == 0) return;
            foreach (var spot in clusterAllSpots)
                spot.IsLotwUser = LotwUserService.IsLotwUser(spot.DXCallsign);
            RefreshClusterVisibleSpots();
        }

        // What country a typed callsign belongs to, and the flag that goes with it. The Alerts window
        // asks this of every callsign written into its list; it is the same question, answered the same
        // way, as the one asked of every spot that arrives (see the spot builder).
        internal static void ResolveCallsignCountry(string callsign, out string country, out string flagPath)
        {
            country = string.Empty;
            flagPath = null;
            try
            {
                string call = (callsign ?? string.Empty).Trim();
                if (call.Length == 0) return;

                var dxcc = CountryLookup.Shared.Resolve(call);
                country = dxcc != null ? dxcc.Name : string.Empty;

                // HALF A CALLSIGN HAS NO COUNTRY YET. The resolver answers "Unknown" for anything it
                // cannot place, and a box that reads "Unknown" while a man is still typing tells him he
                // has made a mistake when he has not. Nothing is shown until there is something to show.
                if (string.Equals(country, "Unknown", StringComparison.OrdinalIgnoreCase))
                    country = string.Empty;

                flagPath = FlagPathFromCountryName(country);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
