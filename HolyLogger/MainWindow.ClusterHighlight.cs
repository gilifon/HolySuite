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
    // Marks on the spots: my own callsign, needed countries, and the spot the radio is on now.
    public partial class MainWindow
    {
        private void RefreshClusterMyCallsignHighlight()
        {
            if (clusterAllSpots == null)
            {
                return;
            }

            foreach (var spot in clusterAllSpots)
            {
                spot.IsMyCallsign = IsMyStationCallsign(spot.DXCallsign);
            }
        }

        private void RefreshClusterNeededCountries()
        {
            if (clusterVisibleSpots == null || clusterWorkedCountries == null)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                // All the spots; those in the table are among them. One station has many spots: its country is worked
                // out once.
                var needed = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (var spot in (IEnumerable<ClusterSpotViewItem>)clusterAllSpots ?? clusterVisibleSpots)
                {
                    string dx = (spot.DXCallsign ?? string.Empty).Trim();
                    bool isNeeded;
                    if (!needed.TryGetValue(dx, out isNeeded))
                        needed[dx] = isNeeded = dx.Length > 0 && IsNeededCountry(CountryLookup.Shared.Resolve(dx), clusterWorkedCountries);
                    if (spot.IsNeededCountry != isNeeded) spot.IsNeededCountry = isNeeded;
                }

                UpdateClusterSpotCountIndicator();
            }));
        }

        // THE CERTIFICATE WATCH CHANGED (a tick in a report, a new count, a QSO logged): every spot is
        // asked again whether a ticked certificate needs it. Raised on any thread.
        private void CertificateWatch_Changed()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    UpdateClusterAlertsCount();   // the bell counts the watched certificates
                    if (clusterAllSpots == null) return;
                    MarkClusterNeededFor();
                    if (clusterOnlyAlertsOn) RefreshClusterVisibleSpotsKeepingRows();   // "Only" goes by it
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));
        }

        private void MarkClusterNeededFor()
        {
            var known = new Dictionary<string, string>();   // the same station on the same band and mode: asked once
            foreach (var spot in clusterAllSpots)
            {
                string same = spot.DXCallsign + "|" + spot.BandText + "|" + spot.Mode, why;
                if (!known.TryGetValue(same, out why))
                    known[same] = why = ClusterNeededFor(spot.DXCallsign, spot.BandText, spot.Mode);
                spot.NeededFor = why;
            }
        }

        // A SPOTTED STATION'S QRZ RECORD CAME (SpotHome, for the certificates that count states,
        // counties or grid squares): its spots are asked again, and one that is needed now rings - the
        // same tests as a spot that was needed when it arrived (fresh, a band and mode he follows, the
        // cluster window open). Only that callsign's spots: not the whole table at every answer.
        private void CertificateWatch_LookedUp(string callsign)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (clusterAllSpots == null || string.IsNullOrEmpty(callsign)) return;
                    bool ring = false, ringAlert = false, alertsChanged = false;
                    foreach (var spot in clusterAllSpots)
                    {
                        if (!string.Equals((spot.DXCallsign ?? "").Trim(), callsign, StringComparison.OrdinalIgnoreCase)) continue;
                        spot.UsaState = CertificateWatch.StateToShow(spot.DXCallsign, spot.DxccCode);
                        bool before = spot.NeededFor != null;
                        spot.NeededFor = ClusterNeededFor(spot.DXCallsign, spot.BandText, spot.Mode);
                        if (clusterOnlyAlertsOn && before != (spot.NeededFor != null)) alertsChanged = true;   // "Only" goes by it
                        if (!before && spot.NeededFor != null && ClusterSpotQualifiesForCertificateAlert(spot)) ring = true;

                        // "Alert on USA State": the state is known only now.
                        bool wasAlert = spot.IsAlertCallsign;
                        MarkClusterAlertSpot(spot);
                        if (spot.IsAlertCallsign == wasAlert) continue;
                        alertsChanged = true;
                        if (ClusterSpotQualifiesForAlertCallsignAlert(spot)) ringAlert = true;
                    }
                    if (clusterWindow != null)
                    {
                        if (ringAlert) PlayAlertCallsignAlert();
                        else if (ring) PlayCertificateSpotAlert();
                    }
                    if (alertsChanged) RefreshClusterVisibleSpotsKeepingRows();   // an alert goes to the top
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));
        }

        private void AddWorkedCountryAndRefreshCluster(string dxCallsign)
        {
            if (string.IsNullOrWhiteSpace(dxCallsign) || clusterWorkedCountries == null)
            {
                return;
            }

            var dxcc = CountryLookup.Shared.Resolve(dxCallsign.Trim());

            if (dxcc == null || string.IsNullOrWhiteSpace(dxcc.Entity) || dxcc.Entity == "-1")
            {
                return;
            }

            bool wasNew = clusterWorkedCountries.Add(dxcc.Entity);

            if (wasNew)
            {
                RefreshClusterNeededCountries();
            }
        }

        private void RebuildWorkedCountriesAndRefreshCluster()
        {
            CallsignLook.RaiseChanged();   // another log, or another content: the decoded text too
            if (clusterWorkedCountries == null)
            {
                return;
            }

            clusterWorkedCountries = GetWorkedCountriesFromLog();
            RefreshClusterNeededCountries();
        }

        private void UpdateClusterFrequencyHighlight()
        {
            if (clusterVisibleSpots == null)
            {
                return;
            }

            double currentFreqMhz = 0;
            string freqText = TB_Frequency.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(freqText))
            {
                double.TryParse(freqText, NumberStyles.Float, CultureInfo.InvariantCulture, out currentFreqMhz);
            }

            if (currentFreqMhz <= 0)
            {
                foreach (var spot in clusterVisibleSpots)
                {
                    spot.IsOnFrequency = false;
                }
                return;
            }

            const double toleranceKhz = 0.5; // 0.5 kHz tolerance

            // Has the radio arrived on (or left) a pinned alert spot? Then the table is rebuilt, so that
            // spot moves into the frame or back out to the pinned lines (see RefreshClusterVisibleSpots).
            var alertCandidates = clusterHiddenAlertCandidates;
            if (alertCandidates != null)
            {
                string inFrameSig = ClusterSpotKeysSig(alertCandidates.Where(s => IsClusterSpotOnFreq(s, currentFreqMhz)));
                if (!string.Equals(inFrameSig, _clusterAlertsInFrameSig, StringComparison.Ordinal))
                {
                    _clusterAlertsInFrameSig = inFrameSig;   // asked once, not on every pass until it runs
                    Dispatcher.BeginInvoke(new Action(() => RefreshClusterVisibleSpots()));   // so the diary can name this place
                }
            }

            // A station selected in HolyCluster (received over UDP) is authoritative: while its call is
            // held, the frequency-based auto-fill below neither overwrites nor clears the DX box, so the
            // exact clicked callsign stands even when that spot isn't in HolyLogger's own (filtered) feed.
            // Release the hold once the radio clearly moves off that spot's frequency (a wider tolerance
            // than the on-frequency ring, so a CW pitch offset or small drift doesn't drop it), letting
            // normal auto-fill resume.
            const double holyClusterReleaseKhz = 3.0;
            if (!string.IsNullOrWhiteSpace(_holyClusterSelectedCall) && _holyClusterSelectedFreqMhz > 0)
            {
                double diffKhz = Math.Abs(currentFreqMhz - _holyClusterSelectedFreqMhz) * 1000.0;
                if (diffKhz <= holyClusterReleaseKhz)
                    _holyClusterReachedFreq = true;    // the radio has landed on the selected spot's frequency
                else if (_holyClusterReachedFreq)
                    _holyClusterSelectedCall = null;   // ...and has since moved away -> release the hold
                else if ((DateTime.UtcNow - _holyClusterSelectedAtUtc).TotalSeconds > SuspensionTimeoutSeconds)
                {
                    // The radio never got there: CAT off, tuning refused, the operator turned the knob
                    // somewhere else. Holding for a landing that will never happen suspends the rule for
                    // the rest of the session, which is how a station stays on screen forever.
                    _holyClusterSelectedCall = null;
                }
            }
            bool holdingHolyClusterCall = !string.IsNullOrWhiteSpace(_holyClusterSelectedCall);

            // A band-hover preview that outlived its MouseLeave. The watchdog timer normally ends it;
            // this is a second, independent check on every recompute, so the rule cannot be suspended by
            // a hover the mouse left long ago.
            if (_clusterBandHoverActive && (clusterBandRowPanel == null || !clusterBandRowPanel.IsMouseOver))
                EndClusterBandHoverPreview();

            // A double-clicked spot whose frequency the radio never reached. Same reasoning as the
            // HolyCluster hold above: waiting forever for an arrival that is not coming would leave the
            // station on screen no matter where the operator tunes.
            if (_clusterAutoFilledDXCall && !_clusterAutoFilledReached
                && (DateTime.UtcNow - _clusterAutoFilledAtUtc).TotalSeconds > SuspensionTimeoutSeconds)
                _clusterAutoFilledReached = true;

            // An F9-dismissed callsign stays dismissed until the operator moves to ANOTHER filled spot
            // (a different on-frequency call gets filled -- see the auto-fill below) or double-clicks it.
            // It is NOT released merely by tuning off the frequency (e.g. to empty space and back), so a
            // dismissed spot doesn't quietly re-fill when you return to it.

            var onFreqSig = new System.Text.StringBuilder();     // which spots are on frequency right now
            var onFreqCalls = new System.Text.StringBuilder();   // their callsigns, for the in-place map restyle
            // THE PINNED ALERTS LINES COUNT TOO (user, 2026-10-25). They sit above the table, not in it,
            // so a station double-clicked there was never found on frequency, and the rule below
            // cleared its callsign the moment the radio arrived.
            var hiddenAlerts = clusterHiddenAlertSpots;
            var checkedSpots = hiddenAlerts == null || hiddenAlerts.Count == 0
                ? (IEnumerable<ClusterSpotViewItem>)clusterVisibleSpots
                : clusterVisibleSpots.Concat(hiddenAlerts).ToList();
            foreach (var spot in checkedSpots)
            {
                string spotFreqText = spot.FreqText?.Trim();
                if (!string.IsNullOrWhiteSpace(spotFreqText) &&
                    double.TryParse(spotFreqText, NumberStyles.Float, CultureInfo.InvariantCulture, out double spotFreqValue))
                {
                    // Normalize cluster frequency to MHz (cluster can be in kHz if >= 1000, otherwise MHz)
                    double spotFreqMhz = spotFreqValue >= 1000 ? (spotFreqValue / 1000.0) : spotFreqValue;

                    // Compare in kHz for better precision
                    double freqDiffKhz = Math.Abs(currentFreqMhz - spotFreqMhz) * 1000.0;
                    spot.IsOnFrequency = freqDiffKhz <= toleranceKhz;
                }
                else
                {
                    spot.IsOnFrequency = false;
                }
                if (spot.IsOnFrequency)
                {
                    onFreqSig.Append(spot.SpotKey).Append('|');
                    onFreqCalls.Append((spot.DXCallsign ?? string.Empty).Trim()).Append(',');
                }
            }

            // The map highlights on-frequency spots too (green ring). Restyle those dots IN PLACE
            // (reusing the hover-highlight mechanism) only when the SET actually changed — never a
            // full re-render, never per knob tick.
            string sig = onFreqSig.ToString();
            string onFreqCallsStr = onFreqCalls.ToString().TrimEnd(',');
            if (!string.Equals(sig, _lastMapOnFreqSig, StringComparison.Ordinal))
            {
                _lastMapOnFreqSig = sig;
                if (MapControl != null && Properties.Settings.Default.ClusterMapEnabled)
                    MapControl.SetOnFreqSpots(onFreqCallsStr);
            }

            // Has the radio actually arrived at the frequency the call was filled at? After a
            // double-click, CAT needs a moment to slew, and during that moment the station is legitimately
            // not yet on frequency. The rule below is only enforced once the radio has been there.
            if (_clusterAutoFilledFreqMhz > 0
                && Math.Abs(currentFreqMhz - _clusterAutoFilledFreqMhz) * 1000.0 <= toleranceKhz)
                _clusterAutoFilledReached = true;

            // ONE rule, tested every pass: a cluster-filled DX callsign stays only while that station is
            // still on the radio's frequency. If it is not, the box (and the name, locator, country and
            // QRZ photo that came with it) is cleared.
            //
            // The authority is the per-spot IsOnFrequency flag - the same one that tints the row green,
            // recomputed against the VFO on every pass. Earlier versions inferred the same fact
            // indirectly, from the on-frequency SET changing plus how far the VFO had moved since the
            // fill, and that inference kept being wrong in ways the flag never is:
            //   * the set emptied for another reason (a band filter, a refresh, the cluster's undo
            //     button) and the later tune-away produced no further change, so nothing ever cleared;
            //   * the spot dropped out of the list while the VFO stayed put, which the "has the radio
            //     moved?" test read as "still on the station" - leaving a callsign, photo and locator on
            //     screen for a station that was no longer being shown as on frequency at all.
            // If the operator is on the frequency, the spot is on frequency, and the flag says so.
            if (_clusterAutoFilledDXCall && _clusterAutoFilledReached && !holdingHolyClusterCall
                && !_clusterBandHoverActive)   // a band-hover preview owns the DX box; don't clear here
            {
                string onFreqSnapshot = onFreqCallsStr;
                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (!_clusterAutoFilledDXCall) return;

                            string filled = (TB_DXCallsign?.Text ?? string.Empty).Trim();
                            if (filled.Length == 0) return;                       // nothing to clear
                            if (IsCallOnFrequency(onFreqSnapshot, filled)) return; // still there: keep it

                            _clusterAutoFilledDXCall = false;
                            // Flagged as OUR clear, not the operator's, so it does not count as
                            // dismissing the call (see _clusterAutoClearingDxCall).
                            //
                            // ClearBtn_Click itself, NOT a faked F9 press. While the CW keyer is open
                            // F9 belongs to the keyer, so faking it here sent the F9 macro on the air
                            // every time the operator turned the knob off a spotted station.
                            _clusterAutoClearingDxCall = true;
                            try { ClearBtn_Click(null, null); }
                            finally { _clusterAutoClearingDxCall = false; }
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }));
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            // Auto-fill the DX callsign when there is at least one on-frequency spot -- unless the
            // operator turned that off in Cluster Settings ("Auto fill DX callsign while - On My Radio
            // Freq"), in which case only a double-click ever fills the box.
            // While a HolyCluster selection is held, leave the DX box alone — it already shows the exact
            // clicked callsign, which must not be overwritten by a different on-frequency spot. While a
            // band-hover preview is active the DX box is intentionally hidden, so don't refill it either.
            //
            // MANUAL MODE never auto-fills: the frequency is typed by the operator, not read from the
            // radio, so "on my radio frequency" is not true even when the number happens to equal a
            // spot's. Matching a typed frequency and filling a callsign the operator never tuned to
            // would be wrong. A double-click on a spot still fills it explicitly.
            if (!holdingHolyClusterCall && !_clusterBandHoverActive
                && !Properties.Settings.Default.isManualMode
                && Properties.Settings.Default.ClusterAutoFillDxCall
                && !string.IsNullOrWhiteSpace(onFreqCallsStr) && TB_DXCallsign != null)
            {
                // THE SPOT ON MY FREQUENCY MAY BE ME. Somebody works me, spots me, and the spot comes
                // back round the world onto my own screen - on my own frequency, because that is where
                // I am. Filling it in would put MY callsign in the DX box while I am calling CQ, and
                // the box has to be empty and waiting for whoever answers.
                // Skipped, not stopped: if two stations are on frequency and one of them is me, the
                // other is still a perfectly good fill. Compared by identity, so 4Z5SL spotted as
                // 4Z5SL/P is still me (see CallsignIdentity).
                string firstCall = null;
                foreach (string candidate in onFreqCallsStr.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string c = candidate.Trim();
                    if (c.Length == 0 || IsMyOwnStation(c)) continue;
                    firstCall = c;
                    break;
                }
                if (!string.IsNullOrWhiteSpace(firstCall))
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            string current = (TB_DXCallsign.Text ?? string.Empty).Trim();

                            // Don't clobber a callsign the user is actively typing. But focus alone is
                            // NOT "typing": F9/Clear (which is what the leave-frequency auto-clear calls)
                            // parks keyboard focus in this now-empty box, so a focused-but-empty box must
                            // still accept the auto-fill. Otherwise, after leaving a spot and tuning back
                            // onto its frequency, the callsign would never be re-filled.
                            //
                            // ...and a call the CLUSTER put there is not the operator's either, however
                            // the focus happens to sit. Double-clicking a spot leaves focus in this box,
                            // so without the _clusterAutoFilledDXCall test, tuning from one spotted
                            // station straight onto another left the first one standing - with its name,
                            // locator and QRZ photo - while a different station sat on the frequency.
                            // The "left the frequency" clear cannot catch that case: it only fires when
                            // NO spot is on frequency, and here one is.
                            bool userEditing = TB_DXCallsign.IsFocused
                                               && !string.IsNullOrEmpty(current)
                                               && !_clusterAutoFilledDXCall;
                            if (userEditing)
                                return;

                            // The user cleared this exact call with F9 — don't put it back. It stays
                            // dismissed until the radio lands on a DIFFERENT filled spot (below) or the
                            // spot is double-clicked (TuneToClusterSpot clears the dismissal explicitly).
                            if (!string.IsNullOrEmpty(_clusterDismissedCall)
                                && string.Equals(firstCall, _clusterDismissedCall, StringComparison.OrdinalIgnoreCase))
                                return;

                            // Reaching here with a DIFFERENT on-frequency call means the operator moved to
                            // another filled spot — so any earlier F9 dismissal no longer applies, and
                            // returning to the old spot later will fill it normally again.
                            _clusterDismissedCall = null;

                            // Only (re)fill when the callsign actually differs. Re-setting the same call
                            // used to re-run TB_DXCallsign_TextChanged every refresh, which clears the
                            // name/locator/zones and re-queries QRZ — so the Name blinked out and back on
                            // every Live Scale / spot update. (Empty and user-typed-different are covered
                            // by "differs"; a focused edit already returned above.)
                            bool shouldOverwrite = !string.Equals(current, firstCall, StringComparison.OrdinalIgnoreCase);
                            if (shouldOverwrite)
                            {
                                // Suppress the "focused edit = manual change" handling in
                                // TB_DXCallsign_TextChanged while WE are the ones setting the text; the
                                // box may legitimately hold focus here (see note above).
                                _clusterFillingDXCall = true;
                                try
                                {
                                    // Callsign comes from the cluster (on-frequency spot), not typing — it's
                                    // already a complete call, so don't pop the suggestions dropdown.
                                    suppressNextCallsignSuggestions = true;
                                    TB_DXCallsign.Text = firstCall;
                                    TB_DXCallsign.CaretIndex = TB_DXCallsign.Text.Length;
                                    _clusterAutoFilledDXCall = true;
                                    _clusterAutoFilledFreqMhz = currentFreqMhz;   // remember where we filled
                                    // Filled BECAUSE the radio is on this frequency, so it is there by
                                    // definition - no slew to wait for.
                                    _clusterAutoFilledReached = true;
                                    _clusterAutoFilledAtUtc = DateTime.UtcNow;
                                    TB_DXCallsign_TextChanged(TB_DXCallsign, null);
                                    TB_DXCallsign_LostFocus(TB_DXCallsign, new RoutedEventArgs());
                                }
                                finally { _clusterFillingDXCall = false; }
                            }
                            else if (_clusterAutoFilledDXCall)
                            {
                                TB_DXCallsign_LostFocus(TB_DXCallsign, new RoutedEventArgs());
                            }
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }), DispatcherPriority.Background);
                }
            }

            if (clusterLiveScaleOn && !_clusterBandHoverActive) UpdateClusterLiveScale();
        }

        // IS THIS SPOT ME? A station that works me may spot me, and that spot arrives back here like any
        // other - sitting on my own frequency, because that is where I am transmitting. Everything that
        // reads "the station on my frequency" has to be able to tell that one apart from a station I
        // could work.
        // The station callsign, not the operator: a spot names the station that was heard. Compared by
        // identity so a portable suffix somebody else added ("4Z5SL/P") is still recognised as me.
        private bool IsMyOwnStation(string callsign)
        {
            if (string.IsNullOrWhiteSpace(callsign)) return false;

            string mine = TB_MyCallsign != null ? (TB_MyCallsign.Text ?? string.Empty).Trim() : string.Empty;
            if (mine.Length == 0) mine = (Properties.Settings.Default.my_callsign ?? string.Empty).Trim();
            if (mine.Length == 0) return false;

            return CallsignIdentity.Same(callsign, mine);
        }

        // Signature of the spots last reported to the map as on-frequency (see above).
        private string _lastMapOnFreqSig = string.Empty;

        // Whether the DX callsign was auto-filled by the cluster on-frequency feature. If true,
        // clearing on-frequency spots should clear that auto-filled textbox (F9). False when the
        // user manually typed/changed the DX callsign.
        private bool _clusterAutoFilledDXCall = false;

        // The VFO frequency (MHz) at which the DX callsign was auto-filled (on-frequency auto-fill or a
        // cluster double-click). The leave-frequency auto-clear only fires once the radio moves off THIS
        // frequency, so a band-filter/hover refresh that transiently empties the on-frequency set while
        // the VFO stays put does not wrongly clear the filled call.
        private double _clusterAutoFilledFreqMhz = 0;

        // True once the radio has actually been ON that frequency. A double-clicked spot fills the box
        // immediately while CAT is still slewing, and until the radio arrives the station is genuinely
        // not on frequency yet - clearing then would wipe the call the operator just chose.
        private bool _clusterAutoFilledReached = false;

        // When the current call was put in the box, for the timeout above.
        private DateTime _clusterAutoFilledAtUtc = DateTime.UtcNow;

        // How long any suspension of the on-frequency rule may last before it is forced to end.
        //
        // Every suspension here waits for something that USUALLY happens: the mouse leaving a band
        // checkbox, the radio arriving where it was sent. When one of those never happens, an unbounded
        // wait does not merely delay the rule - it switches it off for the rest of the session, and the
        // DX box keeps a station the operator left long ago. Generous enough for a slow CAT slew, short
        // enough that nobody is left staring at a stale callsign.
        private const double SuspensionTimeoutSeconds = 15.0;

        // Is this callsign one of the spots currently on the radio's frequency? The list is the
        // comma-separated set built from the per-spot IsOnFrequency flags.
        private static bool IsCallOnFrequency(string onFreqCallsCsv, string callsign)
        {
            if (string.IsNullOrEmpty(onFreqCallsCsv) || string.IsNullOrWhiteSpace(callsign)) return false;
            foreach (string call in onFreqCallsCsv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                if (string.Equals(call.Trim(), callsign, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // Reentrancy guard: true only while the cluster auto-fill is programmatically setting the DX
        // callsign. TB_DXCallsign_TextChanged treats any change made while the box has focus as a
        // manual edit and drops _clusterAutoFilledDXCall; this flag suppresses that during our own
        // fill, because F9/Clear parks focus in the (empty) box before we re-fill it.
        private bool _clusterFillingDXCall = false;

        // A callsign the user cleared with F9. While set, the on-frequency auto-fill will NOT put this
        // call back — the user dismissed it on purpose. Released when the radio moves to another filled
        // spot (see UpdateClusterFrequencyHighlight); a double-click on the spot still fills it explicitly.
        private string _clusterDismissedCall;

        // True only while the code below clears the DX box ITSELF, because the radio tuned away from the
        // spot it had auto-filled. That cleanup goes through the same F9/Clear handler the operator uses,
        // and that handler records whatever it clears as "dismissed" - so without this flag simply tuning
        // off a spot marked it dismissed, and tuning back on to it would never re-fill. A dismissal must
        // only ever come from the operator actually pressing F9 / Clear.
        private bool _clusterAutoClearingDxCall;

        internal bool IsClusterAutoClearingDxCall => _clusterAutoClearingDxCall;

        private void SetClusterRowMapHighlight(string callsign)
        {
            if (clusterVisibleSpots == null) return;
            bool any = !string.IsNullOrEmpty(callsign);
            foreach (var s in clusterVisibleSpots)
            {
                s.IsMapHovered = any && string.Equals(s.DXCallsign, callsign, StringComparison.OrdinalIgnoreCase);
            }
        }
    }
}
