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
    // Cluster alerts: new country, not confirmed, watched callsigns and modes, the bell, the alert strip
    // and the sounds.
    public partial class MainWindow
    {
        // THE ALERTS BELL, drawn once and used wherever the alerts are offered - the button under the
        // "Latest" toggle, and the "Copy to Alert" line on a spot's right-click card. Vector paths
        // rather than a bitmap or an icon-font glyph: sharp at every DPI, and one red in one place.
        //
        // A NEW ONE EVERY TIME, not a shared instance: a WPF element belongs to one parent only, so a
        // single bell could hang in one place at a time.
        internal static FrameworkElement MakeAlertBell(double size, bool on = true)
        {
            // Gray while the alerts are turned off.
            var red = new SolidColorBrush(on ? Color.FromRgb(0xD9, 0x3B, 0x3B) : Color.FromRgb(0x9E, 0x9E, 0x9E));
            red.Freeze();

            var art = new Canvas { Width = 24, Height = 24 };

            // Bell: knob, dome and flared lip in one shape, with the clapper below it.
            art.Children.Add(new System.Windows.Shapes.Path
            {
                Fill = red,
                Data = Geometry.Parse("M 12 2.1 C 13.05 2.1 13.75 2.9 13.75 3.85 L 13.75 4.5 C 16.65 5.35 18.6 7.95 18.6 11.0 L 18.6 15.5 C 18.6 16.3 19.0 16.6 19.6 17.0 C 20.35 17.5 20.3 18.35 19.35 18.35 L 4.65 18.35 C 3.7 18.35 3.65 17.5 4.4 17.0 C 5.0 16.6 5.4 16.3 5.4 15.5 L 5.4 11.0 C 5.4 7.95 7.35 5.35 10.25 4.5 L 10.25 3.85 C 10.25 2.9 10.95 2.1 12 2.1 Z")
            });
            art.Children.Add(new System.Windows.Shapes.Path
            {
                Fill = red,
                Data = Geometry.Parse("M 9.7 18.75 A 2.3 2.3 0 0 0 14.3 18.75 Z")
            });

            // Two ringing arcs on each side.
            foreach (string arc in new[]
            {
                "M 5.3 3.3 A 7.8 7.8 0 0 0 1.5 9.5",
                "M 6.7 4.7 A 5.6 5.6 0 0 0 3.7 9.6",
                "M 18.7 3.3 A 7.8 7.8 0 0 1 22.5 9.5",
                "M 17.3 4.7 A 5.6 5.6 0 0 1 20.3 9.6"
            })
            {
                art.Children.Add(new System.Windows.Shapes.Path
                {
                    Stroke = red,
                    StrokeThickness = 1.15,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Data = Geometry.Parse(arc)
                });
            }

            return new Viewbox { Width = size, Height = size, Stretch = Stretch.Uniform, Child = art };
        }

        // The Alerts bell as a button, sitting under the "Latest" toggle, with HOW MANY CALLSIGNS ARE ON
        // THE LIST written across it - the same idea as the number on the undo icon above it. A list
        // typed once and forgotten is the way this feature fails quietly; the number keeps it in sight.
        private Button BuildClusterAlertsButton()
        {
            // White on the bell's red body, and NOT centred: the bell's mass is below its middle, so a
            // number sitting on the true centre would stand half on the dome and half in the air.
            clusterAlertsCountText = new TextBlock
            {
                Text = string.Empty,
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, -1, 0, 0),
                IsHitTestVisible = false
            };

            var content = new Grid();
            content.Children.Add(MakeAlertBell(28, clusterAlertsOn));
            content.Children.Add(clusterAlertsCountText);

            var btn = new Button
            {
                Width = 36,
                Height = 36,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = ClusterAlertsBellTip(),
                Content = content
            };
            // Opt out of the app-wide themed Button style, whose padding would squeeze the icon — the
            // undo icon just above it does the same.
            btn.Style = null;
            btn.Click += (s, e) => OpenClusterAlertsWindow();
            btn.MouseRightButtonUp += (s, e) => { e.Handled = true; ToggleClusterAlerts(); };

            UpdateClusterAlertsCount();
            return btn;
        }

        // THE BELL AND "ONLY" IN ONE FRAME, so it is plain that "Only" speaks of the bell and not of "Last"
        // under it (his picture, 2026-12-26; asked for by 4X1BQ). The frame is the legend's.
        private FrameworkElement BuildClusterAlertsFrame(Button bell)
        {
            clusterOnlyAlertsBtn = new Button
            {
                Content = "Only",
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, -7, 0, 0),   // the bell's drawing ends above its button's edge
                Padding = new Thickness(6, 0, 6, 0),
                Style = MakeClusterBandFilterBtnStyle(clusterOnlyAlertsOn),
                ToolTip = "Show only the spots on your Alerts list. Click again to see all the spots."
            };
            clusterOnlyAlertsBtn.Click += (s, e) => ToggleClusterOnlyAlerts();
            bell.Margin = new Thickness(0, -2, 0, 0);
            ShowClusterOnlyButton();

            var both = new StackPanel();
            both.Children.Add(bell);
            both.Children.Add(clusterOnlyAlertsBtn);
            return new Border
            {
                Width = 40,
                Height = 54,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Child = both
            };
        }

        // Remembered like "Latest". The pinned lines above the table and the sounds do not change.
        private void ToggleClusterOnlyAlerts()
        {
            clusterOnlyAlertsOn = !clusterOnlyAlertsOn;
            Properties.Settings.Default.ClusterOnlyAlerts = clusterOnlyAlertsOn;
            try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            ShowClusterOnlyButton();
            AfterClusterOnlyChange();
        }

        private void AfterClusterOnlyChange()
        {
            RefreshClusterVisibleSpots();

            // As with "Latest": the whole table changed, so Live Scale is lined up again after the layout.
            if (clusterLiveScaleOn)
            {
                clusterLiveScaleAlignRetries = 0;
                Dispatcher.BeginInvoke(new Action(UpdateClusterLiveScale), System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        // With the alerts off "Only" has nothing to show, so it rests: gray, and it hides no spot. It is itself
        // again when they are turned on.
        private void ShowClusterOnlyButton()
        {
            if (clusterOnlyAlertsBtn == null) return;
            clusterOnlyAlertsBtn.Style = MakeClusterBandFilterBtnStyle(clusterOnlyAlertsOn && clusterAlertsOn);
            clusterOnlyAlertsBtn.IsEnabled = clusterAlertsOn;
            clusterOnlyAlertsBtn.Opacity = clusterAlertsOn ? 1 : 0.45;
        }

        // ALL THE ALERTS OFF FOR A WHILE, THE LIST KEPT (asked for by 4X1BQ; the right-click is the user's
        // idea, 2026-12-27). Off: no purple or green frame, no pinned line, no alert sound - every spot looks
        // as if the list were empty, in the decoders too. New entity and unconfirmed are not on the list and
        // go on. Remembered; the gray bell says it is off.
        private void ToggleClusterAlerts()
        {
            clusterAlertsOn = !clusterAlertsOn;
            Properties.Settings.Default.ClusterAlertsOn = clusterAlertsOn;
            try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }

            var art = clusterAlertsBtn == null ? null : clusterAlertsBtn.Content as Grid;
            if (art != null)
            {
                art.Children.RemoveAt(0);
                art.Children.Insert(0, MakeAlertBell(28, clusterAlertsOn));
                clusterAlertsBtn.ToolTip = ClusterAlertsBellTip();
            }
            ShowClusterOnlyButton();
            if (clusterAlertsWindow != null) clusterAlertsWindow.ShowAlertsOn(clusterAlertsOn);

            if (clusterAllSpots != null)
            {
                MarkClusterNeededFor();
                foreach (var spot in clusterAllSpots) MarkClusterAlertSpot(spot);
            }
            AfterClusterOnlyChange();
            CallsignLook.RaiseChanged();   // the decoded text looks the same
        }

        private string ClusterAlertsBellTip()
        {
            return clusterAlertsOn
                ? "Alerts: the callsigns, entities, USA states and modes you are waiting for. A spot for one of them rings and is framed in purple."
                  + Environment.NewLine + "Click: open the list. Right-click: turn the alerts off."
                : "The alerts are off. Your list is kept."
                  + Environment.NewLine + "Click: open the list. Right-click: turn the alerts on.";
        }

        // What a ticked certificate needs this spot for; nothing while the alerts are off.
        private string ClusterNeededFor(string callsign, string band, string mode, DXCC dxcc = null)
        {
            return clusterAlertsOn ? CertificateWatch.NeededFor(callsign, band, mode, dxcc) : null;
        }

        // The purple frames and the green ones: the certificates ticked are on the Alerts list too.
        private bool IsClusterSpotLetByOnly(ClusterSpotViewItem spot)
        {
            return !clusterOnlyAlertsOn || !clusterAlertsOn || spot.IsAlertCallsign || spot.NeededFor != null;
        }

        // THE NUMBER IS ALWAYS THERE, zero included (user, 2026-09-05): a bell reading 0 says the list
        // is empty, which is worth knowing - a bell with nothing written on it only says nobody looked.
        private void UpdateClusterAlertsCount()
        {
            if (clusterAlertsCountText == null) return;

            // Callsigns and ticked modes alike (user, 2026-10-26): a bell reading 0 while CW is ticked
            // under Mode alert says nothing is watched, which is not so.
            // And the certificates watched (2026-12-08), listed in the same window.
            int count = GetClusterAlertCallSet().Count + GetClusterAlertModes().Count
                        + GetClusterAlertBands().Count
                        + GetClusterAlertEntities().Count
                        + GetClusterAlertStates().Count
                        + GetClusterAlertZones().Count
                        + (ClusterAlertOnDxpeditions ? 1 : 0)
                        + CertificateWatch.Ticked(CertificateWatch.ActiveLogId()).Count;
            clusterAlertsCountText.Text = count.ToString(CultureInfo.InvariantCulture);

            // The bell's body is thirteen pixels across at its widest, so two digits at the one-digit
            // size stand on its edges. They step down instead of running over the red.
            clusterAlertsCountText.FontSize = clusterAlertsCountText.Text.Length >= 2 ? 9.5 : 11;
        }

        // ── New-country spot sound alert ───────────────────────────────────────────────────────────
        // A "New Country" spot can arrive invisibly: Live Scale narrows the table to the active band
        // and sorts strictly by frequency (no top pin), so a rare one on another band — or far from
        // the VFO — never catches the eye. The sound alert fires on ARRIVAL, judged against the
        // user's OWN band/mode preferences (never Live Scale's temporary Active-band narrowing).

        private bool ClusterSpotQualifiesForNewCountryAlert(ClusterSpotViewItem item)
        {
            if (item == null || !item.IsNeededCountry) return false;
            return ClusterSpotPassesNewCountryGates(item);
        }

        // NEEDED FOR A TICKED CERTIFICATE (his idea, 2026-12-08): rings like a new country - the same
        // on/off switch, the same band and mode gates - since a country a certificate needs is news of
        // the same kind.
        private bool ClusterSpotQualifiesForCertificateAlert(ClusterSpotViewItem item)
        {
            if (item == null || item.NeededFor == null) return false;
            return ClusterSpotPassesNewCountryGates(item);
        }

        // The new-country sound - unless that sound is the spoken "New country", which would be a
        // wrong word here; then the plain Windows chime.
        private void PlayCertificateSpotAlert()
        {
            string sound = Properties.Settings.Default.ClusterNewCountrySound;
            var now = DateTime.UtcNow;
            if ((now - _lastNewCountryAlertUtc).TotalSeconds < 3) return;
            _lastNewCountryAlertUtc = now;
            if (VoiceAlerts.IsVoiceName(sound)) System.Media.SystemSounds.Asterisk.Play();
            else PlayClusterAlertSound(sound);
        }

        // The tests every new-country-sound spot must pass: the switch is on, the mode and band are
        // ones he follows, and the spot is fresh and arrived while connected.
        private bool ClusterSpotPassesNewCountryGates(ClusterSpotViewItem item)
        {
            if (!Properties.Settings.Default.ClusterNewCountrySoundOn) return false;
            if (!IsClusterModeEnabled(item.Mode)) return false;
            if (!ClusterSpotArrivedWhileConnected(item)) return false;

            // Ignore stale spots outside the "Last N min" window.
            if (item.UnixTime <= 0 ||
                item.UnixTime < DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (clusterLastMinutesFilterValue * 60L))
                return false;

            // Band gate: the user's preference, not Live Scale's forced Active mode.
            string mode = clusterLiveScaleOn
                ? (clusterPreLiveScaleBandFilterMode ?? "PreSelected")
                : (Properties.Settings.Default.ClusterBandFilterMode ?? "PreSelected");
            if (string.Equals(mode, "All", StringComparison.OrdinalIgnoreCase)) return true;
            string band = ClusterBands.NormalizeClusterBandKey(item.BandText);
            if (string.Equals(mode, "Active", StringComparison.OrdinalIgnoreCase))
            {
                string active = ClusterBands.NormalizeClusterBandKey(TB_Band != null ? TB_Band.Text : string.Empty);
                return !string.IsNullOrWhiteSpace(active) && string.Equals(active, band, StringComparison.OrdinalIgnoreCase);
            }
            return GetEnabledClusterBands().Contains(band);
        }

        // THE SOUND IS FOR SPOTS THAT ARRIVE WHILE YOU ARE THERE. On connect the program asks the server
        // for the backlog ({"initial":true}, or everything since the last spot it saw), and those spots
        // come down the same pipe as live ones. They are recent - that is what a backlog is - so the
        // "Last N min" test lets them through, and the program rang the moment it started, for a spot
        // that had been on the air before it was even launched. A spot posted before this connection was
        // made is not news; it is history, and history is read, not announced. A connection that dropped and
        // came back is still the same one here (see ConnectClusterWebSocketAsync).
        private bool ClusterSpotArrivedWhileConnected(ClusterSpotViewItem item)
        {
            if (_clusterConnectedUnix <= 0) return true;   // not connected through the socket -> nothing to judge
            return item.UnixTime >= _clusterConnectedUnix;
        }

        // A SPOKEN new-country alert says the words THREE TIMES, then stops. Once is easy to miss
        // across the room or under headphones; three is enough to turn your head, and a fixed count
        // means it never nags. A chime keeps its single ring - three chimes carry no more meaning
        // than one, they are just louder for longer.
        const int NewCountrySpokenRepeats = 3;

        // 0/1 rather than a bool because the flag is cleared from the playback thread: while a run
        // of three is in the air, further new-country spots do NOT start a second run on top of it.
        // The run finishes, and the next new country after that gets its own three.
        static int _newCountrySpeaking;

        // One ring per burst: a batch (or reconnect backlog) with several needed spots plays once.
        private void PlayNewCountrySpotAlert()
        {
            string sound = Properties.Settings.Default.ClusterNewCountrySound;

            if (VoiceAlerts.IsVoiceName(sound))
            {
                if (System.Threading.Interlocked.CompareExchange(ref _newCountrySpeaking, 1, 0) != 0)
                    return;   // still speaking the last one

                PlayClusterAlertSound(sound, NewCountrySpokenRepeats,
                    () => System.Threading.Interlocked.Exchange(ref _newCountrySpeaking, 0));
                return;
            }

            var now = DateTime.UtcNow;
            if ((now - _lastNewCountryAlertUtc).TotalSeconds < 3) return;
            _lastNewCountryAlertUtc = now;
            PlayClusterAlertSound(sound);
        }

        // Same arrival test as the new-country alert, but for a worked-but-unconfirmed-on-LoTW spot.
        private bool ClusterSpotQualifiesForUnconfirmedAlert(ClusterSpotViewItem item)
        {
            if (item == null || !item.IsUnconfirmedCountry) return false;
            if (!Properties.Settings.Default.ClusterUnconfirmedSoundOn) return false;
            if (!IsClusterModeEnabled(item.Mode)) return false;
            if (!ClusterSpotArrivedWhileConnected(item)) return false;

            if (item.UnixTime <= 0 ||
                item.UnixTime < DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (clusterLastMinutesFilterValue * 60L))
                return false;

            string mode = clusterLiveScaleOn
                ? (clusterPreLiveScaleBandFilterMode ?? "PreSelected")
                : (Properties.Settings.Default.ClusterBandFilterMode ?? "PreSelected");
            if (string.Equals(mode, "All", StringComparison.OrdinalIgnoreCase)) return true;
            string band = ClusterBands.NormalizeClusterBandKey(item.BandText);
            if (string.Equals(mode, "Active", StringComparison.OrdinalIgnoreCase))
            {
                string active = ClusterBands.NormalizeClusterBandKey(TB_Band != null ? TB_Band.Text : string.Empty);
                return !string.IsNullOrWhiteSpace(active) && string.Equals(active, band, StringComparison.OrdinalIgnoreCase);
            }
            return GetEnabledClusterBands().Contains(band);
        }

        private void PlayUnconfirmedSpotAlert()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastUnconfirmedAlertUtc).TotalSeconds < 3) return;
            _lastUnconfirmedAlertUtc = now;
            PlayClusterAlertSound(Properties.Settings.Default.ClusterUnconfirmedSound);
        }

        // ── Alerts: the watch list ──────────────────────────────────────────────────
        // The callsigns typed into the Alerts window, kept as one comma-separated line in the settings.
        // Matching uses the log's own identity rule, so 4Z5SL also catches 4Z5SL/M and 4Z5SL/P — but not
        // 4X/4Z5SL, which is a different operation in a different country.

        internal List<string> GetClusterAlertCallsigns()
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string raw = Properties.Settings.Default.ClusterAlertCallsigns ?? string.Empty;
            foreach (string part in raw.Split(new[] { ',', ';', '\n', '\r', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string call = part.Trim().ToUpperInvariant();
                if (call.Length == 0 || !seen.Add(call)) continue;
                list.Add(call);
            }
            return list;
        }

        // The set every spot is matched against: identity BASES, so the stroke-suffix rule is applied
        // once here instead of on each of 1500 spots. Cleared (and rebuilt) when the list is edited.
        private HashSet<string> GetClusterAlertCallSet()
        {
            // Read into a local first: the spots are parsed on the websocket thread while an edit in
            // the Alerts window clears this field on the UI thread, and returning the field itself
            // could hand back the null that lands between the two.
            var set = _clusterAlertCalls;
            if (set == null)
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (string call in GetClusterAlertCallsigns())
                    set.Add(CallsignIdentity.Base(call));
                _clusterAlertCalls = set;
            }
            return set;
        }

        internal bool IsClusterAlertCallsign(string callsign)
        {
            if (string.IsNullOrWhiteSpace(callsign)) return false;
            var set = GetClusterAlertCallSet();
            if (set.Count == 0) return false;
            return set.Contains(CallsignIdentity.Base(callsign.Trim()));
        }

        // Called by the Alerts window after every edit. The whole spot buffer is re-marked, so a callsign
        // typed in now also catches the spots that arrived before it was typed.
        internal void SetClusterAlertCallsigns(IEnumerable<string> calls)
        {
            SetClusterAlertCallsigns(calls, GetClusterAlertCallModes());
        }

        internal void SetClusterAlertCallsigns(IEnumerable<string> calls, IDictionary<string, string> callModes)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string c in (calls ?? Enumerable.Empty<string>()))
            {
                string call = (c ?? string.Empty).Trim().ToUpperInvariant();
                if (call.Length == 0 || !seen.Add(call)) continue;
                list.Add(call);
            }

            // Only callsigns still on the list, and only the ones asking for one mode: a call taken off
            // takes its answer with it, so putting it back later starts from the plain any-mode watch
            // everybody gets.
            var pairs = new List<string>();
            var pairsSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (callModes != null)
                foreach (var kv in callModes)
                {
                    string call = (kv.Key ?? string.Empty).Trim().ToUpperInvariant();
                    string mode = (kv.Value ?? string.Empty).Trim().ToUpperInvariant();
                    if (call.Length == 0 || mode.Length == 0) continue;
                    if (string.Equals(mode, ClusterAlertAnyMode, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!seen.Contains(call) || !pairsSeen.Add(call)) continue;
                    pairs.Add(call + "=" + mode);
                }

            Properties.Settings.Default.ClusterAlertCallsigns = string.Join(",", list);
            Properties.Settings.Default.ClusterAlertCallsignModes = string.Join(",", pairs);
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            _clusterAlertCalls = null;   // rebuilt on the next match
            _clusterAlertCallModes = null;
            RemarkClusterAlertSpots();
            UpdateClusterAlertsCount();   // the number on the bell follows the list
        }

        // ── Alerts: the mode each watched callsign is wanted on ──────────────────────
        // A watched callsign normally reaches the operator whatever mode it is spotted on - that is what
        // a watch is for. But a man who only works SSB does not want his watched call ringing on FT8
        // (4X1ZQ, 2026-11-21), so every line of the list carries a mode: "Any", or one of the modes the
        // cluster knows. "Any" is how a line starts and how the list behaved before the column existed.
        // A line asking for CW rings on CW and on nothing else - and it rings even when CW is unticked
        // in the cluster window, because the line itself already says which mode is wanted.
        //
        // Kept as a second comma-separated line of CALL=MODE pairs, holding only the lines that ask for
        // one mode; an empty setting - what every existing installation has - means Any throughout.
        internal const string ClusterAlertAnyMode = "Any";
        Dictionary<string, string> _clusterAlertCallModes = null;   // identity base -> mode, upper case

        // The pairs as they are stored: keyed by the callsign as it is written on the list, for the
        // Alerts window to fill its boxes from.
        internal Dictionary<string, string> GetClusterAlertCallModes()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string raw = Properties.Settings.Default.ClusterAlertCallsignModes ?? string.Empty;
            foreach (string part in raw.Split(new[] { ',', ';', '\n', '\r', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string call = part.Substring(0, eq).Trim().ToUpperInvariant();
                string mode = part.Substring(eq + 1).Trim().ToUpperInvariant();
                if (call.Length == 0 || mode.Length == 0) continue;
                map[call] = mode;
            }
            return map;
        }

        // Identity bases, like the watch list itself, so 4Z5SL/M answers for 4Z5SL here too.
        private Dictionary<string, string> GetClusterAlertCallModeSet()
        {
            var map = _clusterAlertCallModes;
            if (map == null)
            {
                map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in GetClusterAlertCallModes())
                    map[CallsignIdentity.Base(kv.Key)] = kv.Value;
                _clusterAlertCallModes = map;
            }
            return map;
        }

        // The mode this watched callsign is wanted on, or null for any mode.
        private string ClusterAlertCallMode(string callsign)
        {
            if (string.IsNullOrWhiteSpace(callsign)) return null;
            var map = GetClusterAlertCallModeSet();
            if (map.Count == 0) return null;
            string mode;
            return map.TryGetValue(CallsignIdentity.Base(callsign.Trim()), out mode) ? mode : null;
        }

        // ── Alerts: the Mode alert boxes ─────────────────────────────────────────────
        // The modes ticked under "Mode alert" in the Alerts window. A spot on one of them is treated
        // exactly like a spot for a watched callsign (user, 2026-10-25): it rings the Alerts sound, is
        // framed in purple, sorted to the top, and pinned above the table when the table hides it.
        // Kept as one comma-separated line, in the same words as the cluster's own mode boxes.

        internal HashSet<string> GetClusterAlertModes()
        {
            var set = _clusterAlertModes;
            if (set == null)
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string raw = Properties.Settings.Default.ClusterAlertModes ?? string.Empty;
                foreach (string part in raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string mode = part.Trim().ToUpperInvariant();
                    if (mode.Length > 0) set.Add(mode);
                }
                _clusterAlertModes = set;
            }
            return set;
        }

        internal void SetClusterAlertModes(IEnumerable<string> modes)
        {
            var list = (modes ?? Enumerable.Empty<string>())
                .Select(m => (m ?? string.Empty).Trim().ToUpperInvariant())
                .Where(m => m.Length > 0)
                .Distinct()
                .ToList();

            Properties.Settings.Default.ClusterAlertModes = string.Join(",", list);
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            _clusterAlertModes = null;   // rebuilt on the next match
            RemarkClusterAlertSpots();
            UpdateClusterAlertsCount();   // the number on the bell counts the ticked modes too
        }

        private bool IsClusterAlertMode(string mode)
        {
            string m = (mode ?? string.Empty).Trim();
            if (m.Length == 0) return false;
            return GetClusterAlertModes().Contains(m);
        }

        // ── Alerts: the band alert boxes ─────────────────────────────────────────────
        // The bands ticked under "Alert on every spot in these bands" (user, 2026-12-09). A spot on one
        // of them is treated exactly like a spot on a ticked mode. Kept as one comma-separated line,
        // in the cluster's own band keys (160, 80 ... 6, VHF, UHF, SHF).

        internal HashSet<string> GetClusterAlertBands()
        {
            var set = _clusterAlertBands;
            if (set == null)
            {
                set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string raw = Properties.Settings.Default.ClusterAlertBands ?? string.Empty;
                foreach (string part in raw.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string band = part.Trim().ToUpperInvariant();
                    if (band.Length > 0) set.Add(band);
                }
                _clusterAlertBands = set;
            }
            return set;
        }

        internal void SetClusterAlertBands(IEnumerable<string> bands)
        {
            var list = (bands ?? Enumerable.Empty<string>())
                .Select(b => (b ?? string.Empty).Trim().ToUpperInvariant())
                .Where(b => b.Length > 0)
                .Distinct()
                .ToList();

            Properties.Settings.Default.ClusterAlertBands = string.Join(",", list);
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            _clusterAlertBands = null;   // rebuilt on the next match
            RemarkClusterAlertSpots();
            UpdateClusterAlertsCount();   // the number on the bell counts the ticked bands too
        }

        private bool IsClusterAlertBand(string bandText)
        {
            var set = GetClusterAlertBands();
            if (set.Count == 0) return false;
            string band = ClusterBands.NormalizeClusterBandKey(bandText);
            return band.Length > 0 && set.Contains(band);
        }

        // ── Alerts: the entities ─────────────────────────────────────────────────────
        // The entities picked under "Alert on Entity" (user, 2026-12-13). A spot from one of them is
        // treated exactly like a spot for a watched callsign, worked before or not. See AlertEntities.
        internal Dictionary<int, string> GetClusterAlertEntities()
        {
            // A local first, as in GetClusterAlertCallSet: spots are parsed on another thread.
            var map = _clusterAlertEntities;
            if (map == null)
            {
                map = AlertEntities.Parse(Properties.Settings.Default.ClusterAlertEntities);
                _clusterAlertEntities = map;
            }
            return map;
        }

        internal void SetClusterAlertEntities(IEnumerable<KeyValuePair<int, string>> entities)
        {
            string line = AlertEntities.Format(entities ?? Enumerable.Empty<KeyValuePair<int, string>>());
            if (line == (Properties.Settings.Default.ClusterAlertEntities ?? string.Empty)) return;
            Properties.Settings.Default.ClusterAlertEntities = line;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            _clusterAlertEntities = null;   // rebuilt on the next match
            RemarkClusterAlertSpots();
            UpdateClusterAlertsCount();     // the number on the bell counts the entities too
        }

        // ── Alerts: the USA states ───────────────────────────────────────────────────
        // The states picked under "Alert on USA State" (user, 2026-12-13), the same way as the entities.
        // A spot does not say its state: it is the station's home on its QRZ page, as for the WAS
        // certificate's alert (see CertificateWatch and SpotHome).
        internal Dictionary<string, string> GetClusterAlertStates()
        {
            var map = _clusterAlertStates;   // a local first, as above
            if (map == null)
            {
                map = AlertStates.Parse(Properties.Settings.Default.ClusterAlertStates);
                _clusterAlertStates = map;
            }
            return map;
        }

        internal void SetClusterAlertStates(IEnumerable<KeyValuePair<string, string>> states)
        {
            string line = AlertStates.Format(states ?? Enumerable.Empty<KeyValuePair<string, string>>());
            if (line == (Properties.Settings.Default.ClusterAlertStates ?? string.Empty)) return;
            Properties.Settings.Default.ClusterAlertStates = line;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            _clusterAlertStates = null;   // rebuilt on the next match
            RemarkClusterAlertSpots();
            UpdateClusterAlertsCount();
        }

        // ── Alerts: the CQ and ITU zones ─────────────────────────────────────────────
        // Picked under "Alert on CQ Zone" and "ITU Zone" (user, 2026-12-15), the same way as the states.
        // A spot counts only when its callsign says its zone for sure (see AlertZones.ZonesOf).
        private Dictionary<string, string> _clusterAlertZones;   // "CQ14", "ITU39" -> mode (null: any); built on demand

        internal Dictionary<string, string> GetClusterAlertZones()
        {
            var map = _clusterAlertZones;
            if (map == null)
            {
                map = AlertZones.Parse(Properties.Settings.Default.ClusterAlertZones);
                _clusterAlertZones = map;
            }
            return map;
        }

        internal void SetClusterAlertZones(IEnumerable<KeyValuePair<string, string>> zones)
        {
            string line = AlertZones.Format(zones ?? Enumerable.Empty<KeyValuePair<string, string>>());
            if (line == (Properties.Settings.Default.ClusterAlertZones ?? string.Empty)) return;
            Properties.Settings.Default.ClusterAlertZones = line;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            _clusterAlertZones = null;   // rebuilt on the next match
            RemarkClusterAlertSpots();
            UpdateClusterAlertsCount();
        }

        // The picked zones this spot is in ("CQ14", "ITU39"), none when it is in none of them.
        private List<string> ClusterAlertZonesOf(string callsign, string mode, int feedCq, int feedItu)
        {
            var zones = GetClusterAlertZones();
            var found = new List<string>();
            if (zones.Count == 0 || string.IsNullOrWhiteSpace(callsign)) return found;
            if (!zones.Keys.Any(z => AlertZones.IsAlert(zones, z, mode))) return found;
            try
            {
                foreach (string zone in AlertZones.ZonesOf(callsign, feedCq, feedItu))
                    if (AlertZones.IsAlert(zones, zone, mode)) found.Add(zone);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            return found;
        }

        // The picked state this spot is in ("TX"), or null. QRZ is asked about a station only when its
        // answer could matter: a USA station, on a mode one of the picked states is wanted on.
        private string ClusterAlertStateOf(string callsign, int dxccCode, string mode)
        {
            var states = GetClusterAlertStates();
            if (states.Count == 0 || string.IsNullOrWhiteSpace(callsign)) return null;
            if (dxccCode != ArrlCertificates.UsaEntity && dxccCode != ArrlCertificates.AlaskaEntity
                && dxccCode != ArrlCertificates.HawaiiEntity) return null;
            if (!states.Keys.Any(s => AlertStates.IsAlert(states, s, mode))) return null;
            try
            {
                string state = CertificateWatch.StateOf(callsign);
                return AlertStates.IsAlert(states, state, mode) ? state : null;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // What to say about where a spot is from: the entity alert, the state alert, both, or null.
        private string ClusterPlaceAlertText(string entityName, int dxccCode, string callsign, string mode, int feedCq, int feedItu)
        {
            var lines = new List<string>();
            string entity = ClusterEntityAlertText(entityName, dxccCode, mode);
            if (entity != null) lines.Add(entity);
            string state = ClusterAlertStateOf(callsign, dxccCode, mode);
            if (state != null)
            {
                string wanted;
                GetClusterAlertStates().TryGetValue(state, out wanted);
                lines.Add(CallsignLook.InRows("State Alert: " + AlertStates.NameOf(state), "is on your Alerts list"
                          + (string.IsNullOrEmpty(wanted) ? "." : " for " + wanted + ".")));
            }
            foreach (string zone in ClusterAlertZonesOf(callsign, mode, feedCq, feedItu))
            {
                string wanted;
                GetClusterAlertZones().TryGetValue(zone, out wanted);
                lines.Add(CallsignLook.InRows("Zone Alert: " + AlertZones.NameOf(zone), "is on your Alerts list"
                          + (string.IsNullOrEmpty(wanted) ? "." : " for " + wanted + ".")));
            }
            return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
        }

        // What to say about a spot whose entity is on the list; null when it is not.
        private string ClusterEntityAlertText(string entityName, int dxccCode, string mode)
        {
            var entities = GetClusterAlertEntities();
            if (!AlertEntities.IsAlert(entities, dxccCode, mode)) return null;
            return CallsignLook.InRows("Entity Alert: " + entityName, "is on your Alerts list"
                   + (string.IsNullOrEmpty(entities[dxccCode]) ? "." : " for " + entities[dxccCode] + "."));
        }

        // A watched callsign OR a ticked mode OR a ticked band OR a picked entity or state. IsAlertCallsign carries them all, so
        // everything that frames, pins and rings for a watched callsign does the same for these.
        //
        // A watched callsign asking for one mode counts on that mode only; on any other it is an
        // ordinary spot the table's own filters deal with, exactly as if it had never been watched.
        private bool IsClusterAlertSpot(string callsign, string mode, bool isDxpedition, string bandText, int dxccCode,
                                        int feedCq, int feedItu)
        {
            if (!clusterAlertsOn) return false;
            if (isDxpedition && ClusterAlertOnDxpeditions) return true;
            return IsClusterAlertApartFromDxpedition(callsign, mode, bandText, dxccCode, feedCq, feedItu);
        }

        // THE SAME QUESTION WITHOUT THE DXPEDITION TICK (user, 2026-12-28). A DXpedition wears its yellow
        // frame and nothing else: no purple frame over it. So the row has to know whether the tick is the
        // ONLY reason the spot is an alert - if it is, the spot is still pinned, sorted up and rung, but
        // the frame stays yellow.
        private bool IsClusterAlertApartFromDxpedition(string callsign, string mode, string bandText, int dxccCode,
                                                       int feedCq, int feedItu)
        {
            if (!clusterAlertsOn) return false;

            if (IsClusterAlertCallsign(callsign))
            {
                string wanted = ClusterAlertCallMode(callsign);
                if (string.IsNullOrEmpty(wanted)) return true;
                if (string.Equals(wanted, (mode ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return IsClusterAlertMode(mode) || IsClusterAlertBand(bandText)
                   || AlertEntities.IsAlert(GetClusterAlertEntities(), dxccCode, mode)
                   || ClusterAlertStateOf(callsign, dxccCode, mode) != null
                   || ClusterAlertZonesOf(callsign, mode, feedCq, feedItu).Count > 0;
        }

        // The reason a spot is an alert, in the words of the Alerts window - one line per reason, since
        // a spot can be on the list twice over (a watched callsign on a ticked band). Null when there is
        // none. Shown in the popup of a pinned alert line, and of the entity name in the table.
        private string ClusterAlertReason(ClusterSpotViewItem spot)
        {
            if (spot == null || !clusterAlertsOn) return null;
            var why = new List<string>();
            string call = (spot.DXCallsign ?? string.Empty).Trim();
            string mode = (spot.Mode ?? string.Empty).Trim();

            if (IsClusterAlertCallsign(call))
            {
                string wanted = ClusterAlertCallMode(call);
                if (string.IsNullOrEmpty(wanted))
                    why.Add("Alert: " + call + " is on your Alerts list.");
                else if (string.Equals(wanted, mode, StringComparison.OrdinalIgnoreCase))
                    why.Add(CallsignLook.InRows("Alert: " + call, "is on your Alerts list for " + mode + "."));
            }
            string placeAlert = ClusterPlaceAlertText(spot.Country, spot.DxccCode, call, mode, spot.FeedCqZone, spot.FeedItuZone);
            if (placeAlert != null) why.Add(placeAlert);
            if (spot.IsDxpedition && ClusterAlertOnDxpeditions)
                why.Add("Alert: it is a DXpedition.");
            if (IsClusterAlertMode(mode))
                why.Add("Alert: every " + mode + " spot.");
            if (IsClusterAlertBand(spot.BandText))
            {
                string band = ClusterBands.NormalizeClusterBandKey(spot.BandText);
                if (band.Length > 0 && char.IsDigit(band[0])) band += "m";
                why.Add("Alert: every " + band + " spot.");
            }
            return why.Count == 0 ? null : string.Join(Environment.NewLine, why);
        }

        // ── Alerts: every DXpedition ──────────────────────────────────────────────────
        // One tick in the Alerts window (user, 2026-12-05). The feed marks DXpedition spots itself, so
        // the operator does not have to know in advance which callsign is on the air this week: ticked,
        // every such spot is treated like a watched callsign - it rings, it is framed and sorted to the
        // top, and it reaches him whatever band or mode the table is filtering by. The yellow frame
        // round a DXpedition's callsign is not this tick: that is shown either way.
        internal bool ClusterAlertOnDxpeditions
        {
            get { return Properties.Settings.Default.ClusterAlertDxpedition; }
        }

        internal void SetClusterAlertOnDxpeditions(bool on)
        {
            if (Properties.Settings.Default.ClusterAlertDxpedition == on) return;
            Properties.Settings.Default.ClusterAlertDxpedition = on;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            RemarkClusterAlertSpots();
            UpdateClusterAlertsCount();   // the bell counts this tick too
        }

        // The radio's frequency as the log shows it, in MHz; 0 when there is none.
        private double ClusterRadioFreqMhz()
        {
            double mhz = 0;
            string text = TB_Frequency == null ? null : TB_Frequency.Text;
            double.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out mhz);
            return mhz;
        }

        // The same half-kHz the on-frequency tint uses.
        private static bool IsClusterSpotOnFreq(ClusterSpotViewItem spot, double radioMhz)
        {
            return spot != null && spot.FreqMhz > 0 && radioMhz > 0
                   && Math.Abs(spot.FreqMhz - radioMhz) * 1000.0 <= 0.5;
        }

        private static string ClusterSpotKeysSig(IEnumerable<ClusterSpotViewItem> spots)
        {
            return string.Join("|", spots.Select(x => x.SpotKey ?? string.Empty));
        }

        private bool HasClusterAlerts()
        {
            if (!clusterAlertsOn) return false;
            return GetClusterAlertCallSet().Count > 0 || GetClusterAlertModes().Count > 0
                   || GetClusterAlertBands().Count > 0
                   || GetClusterAlertEntities().Count > 0
                   || GetClusterAlertStates().Count > 0
                   || GetClusterAlertZones().Count > 0
                   || ClusterAlertOnDxpeditions;
        }

        private void MarkClusterAlertSpot(ClusterSpotViewItem spot)
        {
            // Worked out in two halves, so a spot that is an alert ONLY because it is a DXpedition can
            // keep its yellow frame alone (user, 2026-12-28). It is pinned, sorted up and rung just the same.
            bool other = IsClusterAlertApartFromDxpedition(spot.DXCallsign, spot.Mode, spot.BandText, spot.DxccCode,
                                                           spot.FeedCqZone, spot.FeedItuZone);
            bool byDxpedition = clusterAlertsOn && spot.IsDxpedition && ClusterAlertOnDxpeditions;
            spot.AlertByDxpeditionOnly = byDxpedition && !other;
            spot.IsAlertCallsign = other || byDxpedition;
            spot.EntityAlertTip = ClusterAlertReason(spot);
        }

        // The whole spot buffer is re-marked, so a change made now also catches the spots that
        // arrived before it.
        private void RemarkClusterAlertSpots()
        {
            if (clusterAllSpots != null)
                foreach (var spot in clusterAllSpots)
                    MarkClusterAlertSpot(spot);
            RefreshClusterVisibleSpots();
            CallsignLook.RaiseChanged();   // the decoded text looks the same
        }

        // ── Alerts strip: the watched spots the table is not showing ─────────────────────────
        // One line per such spot, directly above the table and outside it, framed in purple and lined up
        // with the table's own columns (each cell follows its column's live width, so the strip stays in
        // step when a column is dragged wider). Empty -> collapsed, and the window looks as it always did.

        private FrameworkElement BuildClusterAlertStrip()
        {
            clusterAlertStrip = new StackPanel
            {
                Orientation = Orientation.Vertical,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 1, 0, 1)
            };
            // The table's own text size, so a pinned line reads as one of its rows.
            TextElement.SetFontSize(clusterAlertStrip, 13);

            // More pinned lines than fit get a scroll bar of their own, never a cap: an alert that is
            // not on screen is no alert. MaxHeight follows the table's height (see the grid's SizeChanged).
            clusterAlertStripScroller = new ScrollViewer
            {
                Content = clusterAlertStrip,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Focusable = false,
                MaxHeight = 150
            };
            return clusterAlertStripScroller;
        }

        // EVERY ALERT IN SIGHT, ALWAYS (user, 2026-10-25). The strip holds two kinds of line: alert
        // spots the table's filters leave out, and alert rows that ARE in the table but have scrolled
        // out of its window - in Live Scale a row sits at its own frequency, and dragging the list moved
        // it off the edge. Such a row is pinned until it scrolls back into view.
        //
        // Run after layout and coalesced: it is asked on every scroll, and the strip changing height
        // changes the rows' window and asks again. That settles - a taller strip can only push rows out,
        // a shorter one only bring them back - and the strip is rebuilt only when its lines change.
        private void RequestClusterAlertStripUpdate()
        {
            if (_clusterAlertStripUpdatePending || clusterAlertStrip == null) return;
            _clusterAlertStripUpdatePending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _clusterAlertStripUpdatePending = false;
                try { UpdateClusterAlertStrip(); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void UpdateClusterAlertStrip()
        {
            if (clusterAlertStrip == null) return;

            var spots = new List<ClusterSpotViewItem>();
            if (clusterHiddenAlertSpots != null) spots.AddRange(clusterHiddenAlertSpots);
            if (clusterVisibleSpots != null && clusterSpotsDataGrid != null)
                foreach (var spot in clusterVisibleSpots)
                    if (spot.IsAlertCallsign && !IsClusterRowInView(spot))
                        spots.Add(spot);
            spots = spots.OrderByDescending(s => s.UnixTime).ToList();

            var shown = clusterAlertStripSpots ?? new List<ClusterSpotViewItem>();
            if (shown.SequenceEqual(spots)) return;   // nothing changed: no rebuild, no new layout pass
            RefreshClusterAlertStrip(spots);
        }

        // Whole row inside the table's window (a few pixels of slack). A row with no container has been
        // virtualized away, which means it is nowhere near the window.
        private bool IsClusterRowInView(ClusterSpotViewItem spot)
        {
            var row = clusterSpotsDataGrid.ItemContainerGenerator.ContainerFromItem(spot) as DataGridRow;
            if (row == null || !row.IsVisible) return false;

            var sv = clusterSpotsScrollViewer;
            var rowsWindow = sv == null ? null : sv.Template.FindName("PART_ScrollContentPresenter", sv) as FrameworkElement;
            if (rowsWindow == null) return true;

            try
            {
                double top = row.TransformToVisual(rowsWindow).Transform(new Point(0, 0)).Y;
                const double slack = 3;
                return top >= -slack && top + row.ActualHeight <= rowsWindow.ActualHeight + slack;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return true; }
        }

        private void RefreshClusterAlertStrip(List<ClusterSpotViewItem> spots)
        {
            clusterAlertStripSpots = spots;
            if (clusterAlertStrip == null) return;

            clusterAlertStrip.Children.Clear();
            if (spots == null || spots.Count == 0 || clusterSpotsGrid == null)
            {
                clusterAlertStrip.Visibility = Visibility.Collapsed;
                return;
            }

            foreach (var spot in spots)
                clusterAlertStrip.Children.Add(BuildClusterAlertStripRow(spot));
            clusterAlertStrip.Visibility = Visibility.Visible;
        }

        private FrameworkElement BuildClusterAlertStripRow(ClusterSpotViewItem spot)
        {
            var cells = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var col in clusterSpotsGrid.Columns.OrderBy(c => c.DisplayIndex))
            {
                string key;
                if (!clusterColumnKeys.TryGetValue(col, out key)) continue;

                var holder = new Border
                {
                    Padding = new Thickness(2, 0, 2, 0),
                    ClipToBounds = true,
                    Child = BuildClusterAlertStripCell(key)
                };
                // The column's live width, so the strip stays lined up with the table through a resize
                // or a column drag without anything having to notice that it happened.
                holder.SetBinding(FrameworkElement.WidthProperty,
                                  new System.Windows.Data.Binding("ActualWidth") { Source = col });
                cells.Children.Add(holder);
            }

            var frame = new Border
            {
                // The watch-list purple - but a line pinned only because it is a DXpedition wears the
                // DXpedition yellow instead, so no purple is ever drawn round a DXpedition (user, 2026-12-28).
                BorderBrush = spot.AlertByDxpeditionOnly ? CallsignLook.DxpeditionFrame : CallsignLook.AlertFrame,
                BorderThickness = new Thickness(2),
                Padding = new Thickness(0, 1, 0, 1),
                Margin = new Thickness(0, 0, 0, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
                DataContext = spot,
                // No pointer of its own: it takes the list's (see SetClusterListCursor), so in Live
                // Scale it wears the drag pointer like the rest of the list.
                ToolTip = "An alert, pinned here so you can see it. Double-click to tune to it.",
                Child = cells
            };
            // WHY IS THIS ONE AN ALERT (user, 2026-12-10): the popup says which line of the Alerts
            // window put the spot here. Worked out as the popup opens, so it is true to the list as
            // it stands now.
            frame.ToolTipOpening += (s, e) =>
            {
                string why = ClusterAlertReason(spot);
                frame.ToolTip = (why != null ? why + Environment.NewLine : string.Empty)
                                + "Double-click to tune to it.";
            };
            frame.SetResourceReference(Border.BackgroundProperty, "GridRowBg");
            frame.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2) TuneToClusterSpot(spot);   // same as double-clicking a row
            };
            return frame;
        }

        // One cell of a strip line, built to look exactly like the same column's cell in the table.
        // The spot is the line's DataContext, so these are the same bindings the table columns use.
        private FrameworkElement BuildClusterAlertStripCell(string columnKey)
        {
            if (columnKey == "Flag")
            {
                var flag = new System.Windows.Controls.Image
                {
                    Width = 24,
                    Height = 16,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                flag.SetBinding(System.Windows.Controls.Image.SourceProperty, new System.Windows.Data.Binding("FlagPath"));
                return flag;
            }

            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            switch (columnKey)
            {
                case "DX":
                    text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("DXCallsign"));
                    text.SetBinding(TextBlock.FontWeightProperty, new System.Windows.Data.Binding("DXFontWeight"));
                    text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("DXForeground"));
                    text.SetBinding(TextBlock.BackgroundProperty, new System.Windows.Data.Binding("DXBackground"));
                    // The USA state after it, as in the table.
                    var state = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
                    state.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("UsaStateText"));
                    state.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    var callAndState = new StackPanel { Orientation = Orientation.Horizontal };
                    callAndState.Children.Add(text);
                    callAndState.Children.Add(state);
                    return callAndState;
                case "Freq":
                    text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("FreqDisplayText"));
                    text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("FreqForeground"));
                    text.FontWeight = FontWeights.Bold;
                    break;
                case "Mode":
                    text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Mode"));
                    text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("ModeForeground"));
                    text.SetBinding(TextBlock.FontWeightProperty, new System.Windows.Data.Binding("ModeFontWeight"));
                    text.TextAlignment = TextAlignment.Center;
                    text.HorizontalAlignment = HorizontalAlignment.Center;
                    break;
                case "UTC":
                    text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("TimeUtc"));
                    text.TextAlignment = TextAlignment.Center;
                    text.HorizontalAlignment = HorizontalAlignment.Center;
                    text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    break;
                case "Spotter":
                    text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("SpotterCallsign"));
                    text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    break;
                case "Country":
                    text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Country"));
                    text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    break;
                default:   // Comment
                    text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Comment"));
                    text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    break;
            }
            return text;
        }

        // A SPOT AS THE TABLE SHOWS IT, for the Alerts window's ? (user, 2026-12-14): one sample for each kind
        // of alert and mark. Colours, frames and the entity's tooltip are read from the table's own row item, so a
        // sample cannot look different from the real thing. The callsigns are invented.
        internal static FrameworkElement SampleAlertSpot(string callsign, string mhz, string band, string mode, string utc,
                                                         string alertTip = null, string neededFor = null,
                                                         bool newEntity = false, bool unconfirmed = false,
                                                         bool inLog = false, bool newBandOrMode = false, bool dxpedition = false)
        {
            string entity, flag;
            ResolveCallsignCountry(callsign, out entity, out flag);
            var spot = new ClusterSpotViewItem
            {
                DXCallsign = callsign, FreqDisplayText = mhz, BandText = band, Mode = mode, TimeUtc = utc,
                Country = entity, FlagPath = flag,
                IsAlertCallsign = alertTip != null, EntityAlertTip = alertTip, NeededFor = neededFor,
                IsNeededCountry = newEntity, IsUnconfirmedCountry = unconfirmed,
                IsInLog = inLog, IsNewBandOrMode = newBandOrMode, IsDxpedition = dxpedition
            };

            var cells = new Grid { Height = 26 };
            Action<double, FrameworkElement> add = (width, cell) =>
            {
                cells.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
                cell.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetColumn(cell, cells.ColumnDefinitions.Count - 1);
                cells.Children.Add(cell);
            };
            Func<string, Brush, FontWeight, TextBlock> words = (text, brush, weight) =>
            {
                var t = new TextBlock { Text = text, FontWeight = weight, Margin = new Thickness(4, 0, 4, 0) };
                if (brush != null) t.Foreground = brush; else t.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                return t;
            };

            var call = words(spot.DXCallsign, spot.DXForeground, spot.DXFontWeight);
            call.Margin = new Thickness(0);
            var callAndStar = new StackPanel { Orientation = Orientation.Horizontal };
            callAndStar.Children.Add(call);
            callAndStar.Children.Add(new TextBlock
            {
                Text = "*", Foreground = Brushes.Red, FontWeight = FontWeights.Bold, Visibility = spot.DXStarVisibility,
                ToolTip = "Worked before, but not on this band or not in this mode."
            });
            add(118, new Border
            {
                Child = callAndStar, BorderBrush = spot.DxpeditionBrush, BorderThickness = spot.DxpeditionThickness,
                CornerRadius = new CornerRadius(2), Padding = new Thickness(2, 0, 2, 0), Margin = new Thickness(4, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, ToolTip = spot.NeededForTip
            });
            var image = new System.Windows.Controls.Image { Width = 24, Height = 16, Stretch = Stretch.Uniform };
            if (flag != null)
                try { image.Source = (ImageSource)new ImageSourceConverter().ConvertFromString(flag); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            add(40, image);
            var where = words(spot.Country, null, FontWeights.Normal);
            where.ToolTip = spot.EntityAlertTip;
            add(200, where);
            add(76, words(spot.FreqDisplayText, spot.FreqForeground, FontWeights.Bold));
            add(54, words(spot.Mode, spot.ModeForeground, spot.ModeFontWeight));
            add(58, words(spot.TimeUtc, null, FontWeights.Normal));

            // The table's own blue line round the row, and inside it the purple frame when there is one.
            var row = new Border
            {
                Child = new Border { Child = cells, BorderBrush = spot.RowBorderBrush, BorderThickness = spot.RowBorderThickness },
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)), BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Left, SnapsToDevicePixels = true
            };
            TextBlock.SetFontSize(row, 16);
            row.SetResourceReference(Border.BackgroundProperty, "GridRowBg");
            return row;
        }

        // The bell under "Latest". One window only — clicking the bell again brings it forward.
        private void OpenClusterAlertsWindow()
        {
            if (clusterAlertsWindow != null)
            {
                clusterAlertsWindow.Activate();
                return;
            }
            clusterAlertsWindow = new ClusterAlertsWindow(this);
            clusterAlertsWindow.Closed += (s, e) => clusterAlertsWindow = null;
            clusterAlertsWindow.ShowAlertsOn(clusterAlertsOn);
            clusterAlertsWindow.Show();
        }

        // A spot for a watched callsign. Unlike the other two alerts this one asks nothing about band or
        // mode: the operator named the station, so where it turns up is not a reason to stay quiet. The
        // clock still applies — the same "Last N min" window the table shows.
        //
        // ITS OWN SWITCH AND ITS OWN SOUND (user, 2026-09-03). It used to follow the new-country switch,
        // which tied two unrelated things together: a man who does not want to be told about new
        // countries was also silently deprived of the alerts he had typed in himself. They are separate
        // settings now, and the Alerts sound is a different one, so the ear can tell them apart.
        private bool ClusterSpotQualifiesForAlertCallsignAlert(ClusterSpotViewItem item)
        {
            if (item == null || !item.IsAlertCallsign) return false;
            if (!Properties.Settings.Default.ClusterAlertCallSoundOn) return false;
            if (!ClusterSpotArrivedWhileConnected(item)) return false;

            return item.UnixTime > 0 &&
                   item.UnixTime >= DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (clusterLastMinutesFilterValue * 60L);
        }

        // Its own sound, and its own three-second throttle so a burst rings once.
        private void PlayAlertCallsignAlert()
        {
            var now = DateTime.UtcNow;
            if ((now - _lastAlertCallsignAlertUtc).TotalSeconds < 3) return;
            _lastAlertCallsignAlertUtc = now;
            PlayClusterAlertSound(Properties.Settings.Default.ClusterAlertCallSound);
        }

        // Plays the alert sound named in Options → General. A *.wav name plays from C:\Windows\Media,
        // anything else is one of the five system sounds. Also used by the options page's Test button,
        // hence static. This overload uses the saved output device.
        static System.Media.SoundPlayer _clusterAlertWavPlayer;   // kept alive so playback isn't GC-cut

        internal static void PlayClusterAlertSound(string name)
            => PlayClusterAlertSound(name, Properties.Settings.Default.SoundOutputDevice);

        // times: how many times the sound is played, one after the other. onFinished (may be null)
        // runs once the last one has finished, on a background thread.
        internal static void PlayClusterAlertSound(string name, int times, Action onFinished)
            => PlayClusterAlertSound(name, Properties.Settings.Default.SoundOutputDevice, times, onFinished);

        // deviceName empty/default -> the Windows default device (original behavior). A specific device
        // (e.g. the speakers, chosen so alerts don't go down a USB radio codec) needs a WAV to target it,
        // so a system-sound name is mapped to a comparable Windows\Media WAV in that case.
        internal static void PlayClusterAlertSound(string name, string deviceName)
            => PlayClusterAlertSound(name, deviceName, 1, null);

        internal static void PlayClusterAlertSound(string name, string deviceName, int times, Action onFinished)
        {
            try
            {
                string n = (name ?? string.Empty).Trim();
                uint deviceId = WaveOutPlayer.ResolveDeviceId(deviceName);
                bool specificDevice = !string.IsNullOrWhiteSpace(deviceName) && deviceId != 0xFFFFFFFF;

                // A file of his own, WAV or MP3, from any folder (the sound browser, 2026-12-28). One that has
                // gone, or cannot be read, becomes the chime.
                if (System.IO.Path.IsPathRooted(n))
                {
                    if (System.IO.File.Exists(n)) { PlayOwnAlertFile(n, deviceName, deviceId, times, onFinished); return; }
                    n = "Chime";
                }

                if (specificDevice)
                {
                    string wav = ResolveAlertWavPath(n);
                    if (wav != null) { WaveOutPlayer.Play(wav, deviceId, times, onFinished); return; }
                    // No WAV available -> fall through to default-device playback below.
                }

                // A spoken alert ("New country") is a WAV in the program's own data folder, made
                // on first use by Windows' speech engine. If this PC has no usable voice we fall
                // through to the chime below rather than letting the alert go silent.
                if (VoiceAlerts.IsVoiceName(n))
                {
                    string voice = VoiceAlerts.WavPathFor(n);
                    if (voice != null) { PlayWavOnDefaultDevice(voice, times, onFinished); return; }
                }

                if (n.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                {
                    string path = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", n);
                    if (System.IO.File.Exists(path))
                    {
                        PlayWavOnDefaultDevice(path, times, onFinished);
                        return;
                    }
                    // fall through to the default chime if the file vanished
                }
                switch (n)
                {
                    case "Beep": System.Media.SystemSounds.Beep.Play(); break;
                    case "Exclamation": System.Media.SystemSounds.Exclamation.Play(); break;
                    case "Question": System.Media.SystemSounds.Question.Play(); break;
                    case "Critical": System.Media.SystemSounds.Hand.Play(); break;
                    default: System.Media.SystemSounds.Asterisk.Play(); break;   // "Chime"
                }
                if (onFinished != null) onFinished();   // nothing to wait for; release the caller
            }
            catch (System.Exception swallowed)
            {
                Log.Swallow(swallowed);
                // The caller may be holding a "still playing" flag on the strength of this call.
                // Releasing it here is what stops one failed alert from silencing all the rest.
                if (onFinished != null) onFinished();
            }
        }

        // Plays a WAV on the Windows default device, optionally several times over. One play with
        // nothing waiting on it keeps the old fire-and-forget path; a repeat run needs a thread of
        // its own, because waiting for each play to end is the only way to start the next one
        // cleanly and that must not happen on the UI thread.
        static void PlayWavOnDefaultDevice(string path, int times, Action onFinished)
        {
            if (times <= 1 && onFinished == null)
            {
                _clusterAlertWavPlayer = new System.Media.SoundPlayer(path);
                _clusterAlertWavPlayer.Play();   // async; no blocking of the UI thread
                return;
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    using (var player = new System.Media.SoundPlayer(path))
                    {
                        player.Load();
                        for (int i = 0; i < Math.Max(1, times); i++)
                        {
                            if (i > 0) System.Threading.Thread.Sleep(WaveOutPlayer.RepeatGapMs);
                            player.PlaySync();
                        }
                    }
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                finally { if (onFinished != null) onFinished(); }
            });
        }

        static void PlayOwnAlertFile(string path, string deviceName, uint deviceId, int times, Action onFinished)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                bool played = false;
                try
                {
                    if (AudioMessages.Load(path, out short[] samples, out int rate))
                        for (int i = 0; i < Math.Max(1, times); i++)
                        {
                            if (i > 0) System.Threading.Thread.Sleep(WaveOutPlayer.RepeatGapMs);
                            using (var ended = new System.Threading.ManualResetEventSlim())
                            {
                                var player = AudioClipPlayer.Start(samples, rate, deviceId, 1.0, 0, ended.Set, out string error);
                                if (player == null) break;
                                played = true;
                                // An alert, not a concert: a long file is cut, as a long Windows sound is.
                                if (!ended.Wait(15000)) { player.Stop(); ended.Wait(); }
                            }
                        }
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                if (!played) PlayClusterAlertSound("Chime", deviceName, 1, onFinished);
                else if (onFinished != null) onFinished();
            });
        }

        /// <summary>The file a saved alert sound plays when it is not one of the names: a full path, or a file in Windows\Media.</summary>
        internal static string AlertSoundFile(string n)
            => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", n);

        // A playable WAV path for a sound name, or null if none exists. A *.wav name resolves in
        // C:\Windows\Media; the five system-sound names map to a comparable Windows\Media WAV so they
        // can still be routed to a chosen device (System.Media system sounds can't target a device).
        static string ResolveAlertWavPath(string n)
        {
            // The spoken alerts live in our own folder, not Windows\Media.
            if (VoiceAlerts.IsVoiceName(n)) return VoiceAlerts.WavPathFor(n);

            string mediaDir = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");
            string file;
            if (n.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                file = n;
            else
                switch (n)
                {
                    case "Beep": file = "Windows Ding.wav"; break;
                    case "Exclamation": file = "Windows Exclamation.wav"; break;
                    case "Question": file = "Windows Ding.wav"; break;
                    case "Critical": file = "Windows Critical Stop.wav"; break;
                    default: file = "Windows Notify.wav"; break;   // "Chime"
                }
            string path = System.IO.Path.Combine(mediaDir, file);
            return System.IO.File.Exists(path) ? path : null;
        }
    }
}
