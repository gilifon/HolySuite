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
    // Which spots are shown: bands, modes, spot sources, the band preview and the out-of-band mark.
    public partial class MainWindow
    {
        // Enter/leave the band-checkbox hover preview: show ONLY the hovered band's spots in the table and
        // on the map (in every state, Live Scale included), and hide the filled DX station so the map shows
        // the band instead of the DX path. The pre-hover station is restored on leave (Case 5 of the spec).
        private void EnterClusterBandHoverPreview(string band)
        {
            if (!_clusterBandHoverActive)
            {
                _clusterBandHoverActive = true;
                _clusterBandHoverSavedCall = (_clusterAutoFilledDXCall && TB_DXCallsign != null
                                              && !string.IsNullOrWhiteSpace(TB_DXCallsign.Text))
                    ? TB_DXCallsign.Text.Trim()
                    : null;
                if (!string.IsNullOrEmpty(_clusterBandHoverSavedCall))
                    TB_DXCallsign.Clear();   // ClearAzimuth restores the cluster-spots map view

                // In Live Scale the table is locked to the VFO-centered view; unlock it so the hovered
                // band shows as a normal top-down list (otherwise it centers on the VFO, which isn't in
                // this band, and looks empty). Hide the center line while previewing.
                if (clusterLiveScaleOn)
                {
                    SetClusterLiveScaleScrollSetup(false);
                    if (clusterCenterLineBand != null) clusterCenterLineBand.Visibility = Visibility.Hidden;
                }
            }
            _clusterHoverBandOverride = band;
            StartClusterBandHoverWatchdog();
            RefreshClusterVisibleSpots();

            // In Live Scale the table kept the VFO-centered scroll offset; show the previewed band from
            // the top so its spots are visible (otherwise the leftover offset can leave it looking empty).
            if (clusterLiveScaleOn && clusterSpotsDataGrid != null)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var sv = clusterSpotsScrollViewer ?? FindVisualChild<ScrollViewer>(clusterSpotsDataGrid);
                    sv?.ScrollToTop();
                }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // Ends the preview when the mouse leaves the WHOLE band-checkbox row (wired to the row's
        // MouseLeave, not each checkbox — so moving between checkboxes or across the gaps between them
        // keeps the preview alive and doesn't briefly restore the station).
        // Safety net for a MISSED MouseLeave. The row's MouseLeave is not guaranteed to fire -- e.g. the
        // pointer leaves straight onto another window, or a window opens under it. If that happened the
        // preview stayed active forever, which BOTH kept the DX box cleared and suppressed the
        // on-frequency auto-fill (it looked like "auto fill just stopped working"). This polls whether
        // the pointer is really still over the band row and ends the preview as soon as it isn't.
        private void StartClusterBandHoverWatchdog()
        {
            if (_clusterBandHoverWatchdog == null)
            {
                _clusterBandHoverWatchdog = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(250)
                };
                _clusterBandHoverWatchdog.Tick += (s, e) =>
                {
                    if (!_clusterBandHoverActive) { _clusterBandHoverWatchdog.Stop(); return; }
                    if (clusterBandRowPanel == null || !clusterBandRowPanel.IsMouseOver)
                        EndClusterBandHoverPreview();   // stops the timer itself
                };
            }
            _clusterBandHoverWatchdog.Start();
        }

        private void EndClusterBandHoverPreview()
        {
            _clusterBandHoverWatchdog?.Stop();
            if (!_clusterBandHoverActive) return;

            _clusterHoverBandOverride = null;
            string restoreCall = _clusterBandHoverSavedCall;
            _clusterBandHoverSavedCall = null;
            _clusterBandHoverActive = false;

            if (clusterLiveScaleOn)
            {
                // Re-establish Live Scale: re-lock the scroll, re-sort by frequency, re-center on the VFO.
                SetClusterLiveScaleScrollSetup(true);
                ApplyClusterLiveScaleSort();
                if (clusterCenterLineBand != null && _centerLineRevealed)
                    clusterCenterLineBand.Visibility = Visibility.Visible;
            }
            RefreshClusterVisibleSpots();

            if (!string.IsNullOrEmpty(restoreCall) && TB_DXCallsign != null)
            {
                // Re-show exactly what was filled before the hover (the re-lookup restores the
                // name/country/locator/QRZ/map path). Keep it flagged as a cluster fill so the normal
                // tune-away clear still applies afterwards.
                TB_DXCallsign.Text = restoreCall;
                _clusterAutoFilledDXCall = true;
            }
        }

        private static readonly string[] ClusterBandOptions = new[] { "160", "80", "60", "40", "30", "20", "17", "15", "12", "10", "6", "VHF", "UHF", "SHF" };
        private static readonly string[] ClusterModeOptions = new[] { "CW", "DIGI", "SSB", "FM", "FT8", "RTTY", "AM" };

        private void RebuildClusterBandSelector()
        {
            if (clusterWindow == null || clusterBandSelectorPanel == null) return;

            // Find the parent container
            var parent = clusterBandSelectorPanel.Parent as Panel;
            if (parent == null) return;

            int index = parent.Children.IndexOf(clusterBandSelectorPanel);
            if (index < 0) return;

            // Remove old panel
            parent.Children.RemoveAt(index);

            // Create new panel with updated colors
            var newPanel = BuildClusterBandSelectorPanel();
            newPanel.Margin = clusterBandSelectorPanel.Margin;
            newPanel.HorizontalAlignment = clusterBandSelectorPanel.HorizontalAlignment;

            // Insert at same position
            parent.Children.Insert(index, newPanel);

            // Update reference
            clusterBandSelectorPanel = newPanel;
        }

        // Memoized on the raw settings string: these getters are called PER SPOT in the refresh and
        // count loops (1500 spots per batch), and re-splitting the string + allocating a HashSet each
        // time was pure churn. A plain string compare serves the cached set until the setting changes.
        private string _enabledBandsRaw;
        private HashSet<string> _enabledBandsCache;

        private HashSet<string> GetEnabledClusterBands()
        {
            string raw = Properties.Settings.Default.ClusterEnabledBands ?? string.Empty;
            if (_enabledBandsCache != null && string.Equals(raw, _enabledBandsRaw, StringComparison.Ordinal))
                return _enabledBandsCache;

            var values = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(v => v.Trim().ToUpperInvariant())
                            .Where(v => !string.IsNullOrWhiteSpace(v));

            var set = new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
            if (set.Count == 0)
            {
                foreach (string band in ClusterBandOptions)
                {
                    set.Add(band);
                }
            }
            _enabledBandsRaw = raw;
            _enabledBandsCache = set;
            return set;
        }

        private void SaveEnabledClusterBands(HashSet<string> enabled)
        {
            if (enabled == null || enabled.Count == 0)
            {
                enabled = new HashSet<string>(ClusterBandOptions, StringComparer.OrdinalIgnoreCase);
            }

            string csv = string.Join(",", ClusterBandOptions.Where(b => enabled.Contains(b)));
            Properties.Settings.Default.ClusterEnabledBands = csv;
            Properties.Settings.Default.Save();
        }

        private static string NormalizeClusterBandKey(string bandText)
        {
            string b = (bandText ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(b))
                return string.Empty;

            // 2m IS the cluster's VHF band, and must be said so BEFORE the plain "<digits>M" rule
            // below turns it into "2" - a key no colour and no band checkbox has. That left the Radio
            // Control Panel's 2m button wearing the fallback orange while the cluster showed the same
            // band green (#5EFFA0), and a spot whose band arrived as "2m" matched no band filter at
            // all. 6m and 4m stay as they are: 6 is a cluster band of its own, and 4m is not a cluster
            // band at all (the panel paints it white, like 8m).
            if (b == "2M")
                return "VHF";

            if (Regex.IsMatch(b, "^\\d+M$"))
                return b.Substring(0, b.Length - 1);

            if (Regex.IsMatch(b, "^\\d+$"))
                return b;

            if (b == "VHF" || b == "UHF" || b == "SHF")
                return b;

            if (b == "2M" || b == "4M" || b == "6M")
                return b.Substring(0, b.Length - 1);

            if (b == "70CM")
                return "UHF";

            if (b.EndsWith("CM", StringComparison.Ordinal))
                return "SHF";

            return b;
        }

        // The label next to the Active Band button: the current band (green when Active mode is selected,
        // gray otherwise), or a red "out of band" when the radio frequency is outside every ham band — so
        // an empty Active-band table is always self-explanatory instead of looking like a bug.
        private void UpdateClusterActiveBandIndicatorText()
        {
            if (clusterActiveBandIndicatorText == null) return;
            string display = FormatClusterBandDisplay(TB_Band != null ? TB_Band.Text : string.Empty);
            bool isActive = string.Equals(Properties.Settings.Default.ClusterBandFilterMode, "Active", StringComparison.OrdinalIgnoreCase);
            if (display.Length > 0)
            {
                clusterActiveBandIndicatorText.Text = display;
                clusterActiveBandIndicatorText.Foreground = isActive
                    ? new SolidColorBrush(Color.FromRgb(0, 190, 0))
                    : (Brush)new SolidColorBrush(Color.FromRgb(0xAA, 0xAA, 0xAA));
            }
            else
            {
                clusterActiveBandIndicatorText.Text = "out of band";
                clusterActiveBandIndicatorText.Foreground = Brushes.Red;
            }

            // Out of band only empties the list in Active-band mode (Live Scale forces Active). Tint the
            // whole spots area red then, so it's obvious at a glance WHY the table is empty — not a bug.
            UpdateClusterOutOfBandTint(isActive && display.Length == 0);
        }

        // Pale-red wash over the spots grid while out of band; otherwise the normal themed row bg.
        private static readonly SolidColorBrush ClusterOutOfBandBrush =
            new SolidColorBrush(Color.FromRgb(0xFF, 0xD6, 0xD6));

        private void UpdateClusterOutOfBandTint(bool outOfBand)
        {
            if (clusterSpotsDataGrid == null) return;
            if (outOfBand)
                clusterSpotsDataGrid.Background = ClusterOutOfBandBrush;
            else
                clusterSpotsDataGrid.SetResourceReference(Control.BackgroundProperty, "GridRowBg");
        }

        private string FormatClusterBandDisplay(string bandText)
        {
            string normalized = NormalizeClusterBandKey(bandText);
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return string.Empty;
            }

            return Regex.IsMatch(normalized, "^\\d+$") ? normalized + "m" : normalized;
        }

        private bool IsClusterBandEnabled(string bandText)
        {
            string normalized = NormalizeClusterBandKey(bandText);
            if (string.IsNullOrWhiteSpace(normalized))
                return true;

            // While the mouse is hovering a band checkbox, momentarily show ONLY that band's spots,
            // overriding whatever filter mode/selection is normally in effect.
            if (!string.IsNullOrEmpty(_clusterHoverBandOverride))
                return string.Equals(NormalizeClusterBandKey(_clusterHoverBandOverride), normalized, StringComparison.OrdinalIgnoreCase);

            string mode = Properties.Settings.Default.ClusterBandFilterMode ?? "PreSelected";

            if (string.Equals(mode, "All", StringComparison.OrdinalIgnoreCase))
                return true;

            if (string.Equals(mode, "Active", StringComparison.OrdinalIgnoreCase))
            {
                string active = NormalizeClusterBandKey(TB_Band != null ? TB_Band.Text : string.Empty);
                // Out of band under Live Scale: keep showing the NEAREST band's spots (so the list can
                // park at that band's edge) instead of emptying.
                if (string.IsNullOrWhiteSpace(active) && clusterLiveScaleOn
                    && TryClusterNearestBandEdge(ClusterVfoMhz(), out _, out string edgeBand))
                    active = NormalizeClusterBandKey(edgeBand);
                return !string.IsNullOrWhiteSpace(active) && string.Equals(active, normalized, StringComparison.OrdinalIgnoreCase);
            }

            // PreSelected
            var enabled = GetEnabledClusterBands();
            return enabled.Contains(normalized);
        }

        // The HF/6m band edges the program already recognizes (MHz), for parking Live Scale at the band
        // edge when the radio tunes just out of a band.
        private static readonly (double Lo, double Hi, string Band)[] ClusterBandLimits =
        {
            (1.8, 2.0, "160M"), (3.5, 4.0, "80M"), (5.0, 5.4, "60M"), (7.0, 7.3, "40M"),
            (10.0, 10.15, "30M"), (14.0, 14.35, "20M"), (18.0, 18.168, "17M"), (21.0, 21.45, "15M"),
            (24.89, 24.99, "12M"), (28.0, 29.7, "10M"), (50.0, 54.0, "6M")
        };

        // The current VFO in MHz (0 when unparseable).
        private double ClusterVfoMhz()
        {
            double.TryParse((TB_Frequency != null ? (TB_Frequency.Text ?? string.Empty) : string.Empty).Trim(),
                NumberStyles.Float, CultureInfo.InvariantCulture, out double v);
            return v;
        }

        // True when the radio is outside every ham band (the frequency handler blanks TB_Band then).
        private bool IsClusterOutOfBand()
            => string.IsNullOrWhiteSpace(TB_Band != null ? TB_Band.Text : null);

        // For an out-of-band VFO, the nearest band edge (MHz) and that band's name. false if vfo <= 0.
        private bool TryClusterNearestBandEdge(double vfoMhz, out double edgeMhz, out string band)
        {
            edgeMhz = 0; band = null;
            if (vfoMhz <= 0) return false;
            double best = double.MaxValue;
            foreach (var b in ClusterBandLimits)
            {
                double e = vfoMhz < b.Lo ? b.Lo : (vfoMhz > b.Hi ? b.Hi : vfoMhz);
                double d = Math.Abs(vfoMhz - e);
                if (d < best) { best = d; edgeMhz = e; band = b.Band; }
            }
            return band != null;
        }

        private string _enabledModesRaw;
        private HashSet<string> _enabledModesCache;

        private HashSet<string> GetEnabledClusterModes()
        {
            string raw = Properties.Settings.Default.ClusterEnabledModes ?? string.Empty;
            if (_enabledModesCache != null && string.Equals(raw, _enabledModesRaw, StringComparison.Ordinal))
                return _enabledModesCache;

            var values = raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(v => v.Trim().ToUpperInvariant())
                            .Where(v => !string.IsNullOrWhiteSpace(v));

            var set = new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
            // Don't auto-fill here - let the save function handle empty sets
            _enabledModesRaw = raw;
            _enabledModesCache = set;
            return set;
        }

        private void SaveEnabledClusterModes(HashSet<string> enabled)
        {
            if (enabled == null || enabled.Count == 0)
            {
                enabled = new HashSet<string>(ClusterModeOptions, StringComparer.OrdinalIgnoreCase);
            }

            string csv = string.Join(",", ClusterModeOptions.Where(m => enabled.Contains(m)));
            Properties.Settings.Default.ClusterEnabledModes = csv;
            Properties.Settings.Default.Save();
        }

        private bool IsClusterModeEnabled(string modeText)
        {
            string normalized = (modeText ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return true;
            }

            var enabled = GetEnabledClusterModes();
            return enabled.Contains(normalized);
        }

        // ---- Spot Source ------------------------------------------------------------------
        // HolyCluster feeds four collectors into one stream: the DX-cluster telnet servers plus the
        // POTA, SOTA and WWFF web sites. Only the last three are tagged in the feed (a "type" of
        // "pota"/"sota"/"wwff"); an untagged spot came off telnet. The operator picks which of the
        // four he wants to see, and at least one is always on - see ClusterSettingsWindow.

        internal static readonly string[] ClusterSpotSourceOptions = { "telnet", "pota", "sota", "wwff" };

        // Anything the feed sends that is not one of the three tags is treated as a telnet spot,
        // so an unknown future tag still shows up rather than vanishing.
        private static string NormalizeClusterSpotSource(string typeText)
        {
            string t = (typeText ?? string.Empty).Trim().ToLowerInvariant();
            return (t == "pota" || t == "sota" || t == "wwff") ? t : "telnet";
        }

        private string _enabledSpotSourcesRaw;
        private HashSet<string> _enabledSpotSourcesCache;

        internal HashSet<string> GetEnabledClusterSpotSources()
        {
            string raw = Properties.Settings.Default.ClusterSpotSources ?? string.Empty;
            if (_enabledSpotSourcesCache != null && string.Equals(raw, _enabledSpotSourcesRaw, StringComparison.Ordinal))
                return _enabledSpotSourcesCache;

            var set = new HashSet<string>(
                raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                   .Select(v => v.Trim().ToLowerInvariant())
                   .Where(v => ClusterSpotSourceOptions.Contains(v)),
                StringComparer.OrdinalIgnoreCase);

            // An empty or corrupt setting would hide every spot, so it falls back to all four.
            if (set.Count == 0)
                set = new HashSet<string>(ClusterSpotSourceOptions, StringComparer.OrdinalIgnoreCase);

            _enabledSpotSourcesRaw = raw;
            _enabledSpotSourcesCache = set;
            return set;
        }

        // Called by the settings frame. An empty set is refused the same way as above: the last
        // remaining source cannot be turned off.
        internal void SetEnabledClusterSpotSources(IEnumerable<string> enabled)
        {
            var set = new HashSet<string>(
                (enabled ?? Enumerable.Empty<string>()).Select(v => (v ?? string.Empty).Trim().ToLowerInvariant()),
                StringComparer.OrdinalIgnoreCase);
            if (set.Count == 0)
                set = new HashSet<string>(ClusterSpotSourceOptions, StringComparer.OrdinalIgnoreCase);

            Properties.Settings.Default.ClusterSpotSources =
                string.Join(",", ClusterSpotSourceOptions.Where(o => set.Contains(o)));
            Properties.Settings.Default.Save();

            // The whole 1500-spot buffer is re-filtered, so the table reacts to the click at once
            // instead of only from the next spot onwards.
            RefreshClusterVisibleSpots();
        }

        private bool IsClusterSpotSourceEnabled(string spotSource)
        {
            return GetEnabledClusterSpotSources().Contains(NormalizeClusterSpotSource(spotSource));
        }
    }
}
