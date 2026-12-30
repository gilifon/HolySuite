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
    // Frequency, band and mode of the entry form, and the LED frequency display.
    public partial class MainWindow
    {
        // Guard so the radio buttons' Checked handler doesn't re-enter while WE are setting them.
        private bool _settingFreqModeRadios = false;

        // Clicking "Manual" or "CAT" in the status bar. Routed through the same path as the menu item so
        // there is one owner of the state.
        //
        // Compared against the SETTING, not against what the radios show. The two differ whenever CAT is
        // unavailable: the display then reads Manual (the frequency is typed, whatever the setting says)
        // while the setting is still CAT. Comparing against the display made the click a no-op there, so
        // a station with no CAT interface could never actually choose Manual - and therefore never got
        // the band picker.
        private void FreqMode_Click(object sender, RoutedEventArgs e)
        {
            if (_settingFreqModeRadios) return;
            bool wantManual = sender == RB_ManualMode;
            if (wantManual == Properties.Settings.Default.isManualMode)
            {
                // Already in that state. The click may still have moved the dot away from where the
                // display belongs (clicking CAT while it is only shown as Manual), so put it back.
                UpdateFreqModeRadios();
                return;
            }
            ToggleManualMode();
        }

        // True when the frequency really can come from the radio right now.
        private bool IsCatFrequencyAvailable =>
            Properties.Settings.Default.EnableOmniRigCAT
            && OmniRigEngine != null && Rig != null
            && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;

        // Where the frequency ACTUALLY comes from, which is what the radio buttons must show. Manual
        // mode means typed - but so does having no CAT, whatever the manual-mode setting says.
        private bool IsFrequencyTyped =>
            Properties.Settings.Default.isManualMode || !IsCatFrequencyAvailable;

        // Whether the frequency was TYPED last time the radios were refreshed. Null until the first
        // refresh, so starting the program with CAT live is not mistaken for the operator switching to
        // it - a Time: Manual saved from the last session survives the launch.
        private bool? _prevFreqTyped;

        // Selects the right radio button and disables CAT when the frequency cannot come from the radio
        // (CAT off, no rig, or rig offline) - choosing it there would promise something that can't happen.
        // Also the one place that notices CAT taking the frequency back over (see _prevFreqTyped).
        private void UpdateFreqModeRadios()
        {
            if (RB_ManualMode == null || RB_CatMode == null) return;

            bool catAvailable = IsCatFrequencyAvailable;
            bool typed = IsFrequencyTyped;

            // The frequency has just gone back to coming from the radio (the operator clicked CAT, or
            // enabled CAT / brought the rig online). Release the clock with it: a program that is
            // following the rig live has no business showing a time that stopped some while ago, and an
            // operator who set BOTH to Manual to type up a page of old contacts should not have to
            // remember the second switch on the way back.
            //
            // Deliberately an EDGE, not a standing rule: only this transition forces Auto, so choosing
            // Time: Manual afterwards, with CAT running, is left alone.
            if (_prevFreqTyped == true && !typed)
                ForceTimeAuto();
            _prevFreqTyped = typed;

            _settingFreqModeRadios = true;
            try
            {
                bool chosenManual = Properties.Settings.Default.isManualMode;

                // THE PILL SHOWS THE MODE THAT WAS CHOSEN - nothing else. Close the program in CAT and
                // it opens in CAT (since 2026-12-30 it always does: App.StartInCat).
                //
                // It used to show whichever source the frequency happened to have at that instant, so
                // "CAT is not answering right now" and "you chose Manual" looked identical. That instant
                // is the wrong thing to draw: OmniRig is asked for the rig's status once during startup,
                // and it reports a CHANGE only when one happens - a radio already switched on and left
                // untouched reports nothing at all. So a status read a moment too early stuck the program
                // in Manual for the rest of the session, with CAT chosen and the radio answering
                // perfectly well, and the operator could not get out of it (see ToggleManualMode).
                //
                // Nothing is promised by this: while the radio isn't answering, CAT dims, the frequency
                // box keeps its red frame (see UpdateStatus) and the frequency stays typed. Those say
                // "no radio yet". The pill says "this is the mode you are in", which is a different
                // question and now has a straight answer.
                RB_ManualMode.IsChecked = chosenManual;
                RB_CatMode.IsChecked = !chosenManual;

                // CAT is ALWAYS clickable, even with no radio connected: a greyed-out, unpressable CAT
                // button left a station whose rig was offline (or has no CAT at all) with no way to select
                // CAT. It still dims (0.5) while CAT can't actually read the frequency, as a cue that the
                // frequency stays typed until a radio comes online — but the click itself is never blocked.
                RB_CatMode.IsEnabled = true;
                RB_CatMode.Opacity = catAvailable ? 1.0 : 0.5;
                // The tooltips speak of the frequency and the mode ONLY. They used to promise that Manual
                // also held the date and time still; it no longer does (see UTCTimer_Elapsed), and a
                // tooltip that describes behaviour the program has stopped having is worse than none.
                RB_CatMode.ToolTip = catAvailable
                    ? "The frequency and mode are read from the radio over CAT."
                    : chosenManual
                        ? "Leave Manual. CAT is not connected, so the frequency is still typed - but the "
                          + "program goes back to the radio by itself as soon as one comes online."
                        : "CAT is not connected, so the frequency cannot be read from the radio. "
                          + "Enable it in Options > General and put the radio online.";

                // Manual is shown for two different reasons - because it was chosen, or because there is
                // no CAT to read from - and they behave differently (a chosen Manual lets you pick the
                // band, and holds even after a radio comes online). Bold says which one this is.
                // Manual is BOLD whenever it is the active mode — which includes the automatic fallback
                // when CAT can't be used (no radio, or the rig has stopped responding): there is no dial
                // to read, so Manual takes focus by itself and CAT is left unselected. Only when CAT is
                // truly live and selected does Manual drop to regular weight.
                // Bold marks the mode that is chosen, the same thing the dot marks.
                RB_ManualMode.FontWeight = chosenManual ? FontWeights.Bold : FontWeights.Normal;
                RB_CatMode.FontWeight = chosenManual ? FontWeights.Normal : FontWeights.Bold;
                RB_ManualMode.ToolTip = chosenManual
                    ? "Manual: you type the frequency and pick the mode yourself, and the program leaves "
                      + "them alone even when a radio is online."
                    : catAvailable
                        ? "You type the frequency and pick the mode yourself instead of reading them from "
                          + "the radio."
                        : "CAT is not connected, so the frequency is typed. HolyLogger stays in Manual "
                          + "until a radio comes online.";
            }
            finally { _settingFreqModeRadios = false; }
        }

        // Kept as the handler for the frequency box's "Change mode" context-menu item.
        private void ManualModeMenuItem_Click(object sender, RoutedEventArgs e) => ToggleManualMode();

        // The Follow the radio button of the Radio Control window's Manual hint.
        internal void FollowTheRadio()
        {
            if (Properties.Settings.Default.isManualMode) ToggleManualMode();
        }

        // Flips between Manual and CAT. The single owner of the state: the status-bar radios and the
        // "Change mode" context item both come through here.
        private void ToggleManualMode()
        {
            // CAT CAN ALWAYS BE CHOSEN, radio there or not.
            //
            // This used to refuse the Manual->CAT direction whenever the program could not see a rig at
            // that moment, silently: the click did nothing at all. Together with a status read taken a
            // moment too early during startup, that shut the door - the program showed Manual, the
            // operator pressed CAT, nothing happened, and Manual was what got saved on the way out. So
            // it opened in Manual the next time too, and the time after that.
            //
            // Choosing CAT with no radio promises nothing that is not already visible: CAT dims, the
            // frequency box stays framed in red, and the frequency stays typed until a radio answers.
            // What it does do is settle the question of which mode this station is in, until the program
            // closes: every start is in CAT (App.StartInCat, 2026-12-30).
            Properties.Settings.Default.isManualMode = !Properties.Settings.Default.isManualMode;

            // AND IT IS WRITTEN DOWN NOW. The mode used to reach the disk only if some later save
            // happened to carry it there, which is not a promise: choose the mode, close the program,
            // and it could come back in the other one.
            try { Properties.Settings.Default.Save(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            Log.Warn("Freq & Mode: " + (Properties.Settings.Default.isManualMode ? "MANUAL" : "CAT") + " was chosen");
            // Drive the radios from the setting, not from their own click, so they follow the state
            // however it was changed.
            UpdateFreqModeRadios();
            ShowRigParams();
            // Repaint the frequency box's border: in Manual Mode the frequency is typed, not read from
            // the radio, so it gets the same red border as CAT disabled/offline. Called directly because
            // ShowRigParams -> ShowRigStatus only reaches UpdateStatus when a rig object exists.
            UpdateStatus();
            // Swap the lit LED for the no-CAT typing box (and back). ShowRigParams returns early once
            // the rig is online, so it does not do this for us when CAT is connected.
            UpdateFreqLed();

            // The Band box becomes a drop-down in Manual with no frequency, and goes back to being a
            // read-out of the frequency the moment CAT is chosen.
            UpdateBandPickAvailability();

            UpdateRadioPanel();   // its Manual hint comes and goes at once, not with the radio's next change

            // Nothing to do about the date and time here: they are the Date/Time lock's business now (see
            // TimeLockIcon_Click), and this switch no longer touches them.
        }

        private void TB_Frequency_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TB_Band != null)
            {
                // convertMhzToBand, not convertFreqToBand: this box is always MHz, and the guessing
                // version read the satellite-shifted 1975.036 as 1975 kHz and answered 160M.
                string band = HolyLogParser.convertMhzToBand(TB_Frequency.Text);
                if (!string.IsNullOrWhiteSpace(band))
                {
                    RestartHeartbeatTimer();
                    TB_Band.Text = band;
                }
                else
                {
                    TB_Band.Text = string.Empty;
                }
            }

            UpdateBandWarningIcon();

            UpdateClusterFrequencyHighlight();
            UpdateFrequencyDisplay();

            // A frequency arriving or going away is what decides whether the band is read out or picked.
            // AFTER UpdateFrequencyDisplay, never before: that is what copies the new frequency into the
            // visible no-CAT box, and the visible box is what "is there a frequency" now reads. Asked
            // first, it still saw the empty box a moment earlier and left the picker up over a frequency
            // that had just been filled in.
            UpdateBandPickAvailability();

            // In a contest with fixed channels (Sukkot) the Channel drop-down names the channel we are on.
            SyncContestChannelPick();
        }

        // Show a red attention glyph over the band box when the operator has entered a frequency that maps
        // to no amateur band (TB_Band is then blank). Only while the HAM-frequency check is on, and never
        // for an empty frequency box — that is "not entered yet", not "wrong". Kept in step wherever the
        // frequency changes (typing, or a CAT update that writes TB_Frequency).
        private void UpdateBandWarningIcon()
        {
            if (BandWarningOverlay == null) return;
            // NOT TIED TO "Validate ham frequency" ANY MORE. That setting decides whether the program
            // stops you on Add; it was never a reason to hide the fact that the frequency on screen
            // belongs to no band. The mark states what is true and costs nothing - the operator can
            // still save whatever he likes.
            bool wrongBand = !FrequencyIsEmpty
                             && string.IsNullOrWhiteSpace(HolyLogParser.convertMhzToBand(TB_Frequency.Text));
            BandWarningOverlay.Visibility = wrongBand && !SatelliteRxShowing ? Visibility.Visible : Visibility.Collapsed;
            if (!wrongBand) return;

            // THE MARK HAS TO BE ABLE TO ANSWER "why?". It used to carry a tooltip and IsHitTestVisible
            // = False, which means the mouse went straight through it and the tooltip never appeared.
            // The text is written here rather than in the XAML because satellite mode deserves its own
            // sentence: that is the case where a perfectly good radio frequency has been moved off every
            // band by the shift, and the cure is a switch in Options, not a different radio.
            string why = Properties.Settings.Default.IsSatelliteMode
                ? "Satellite mode is on." + Environment.NewLine
                  + "The shift moved this frequency off every ham band." + Environment.NewLine
                  + "Switch it off if you are not on the satellite."
                : "This frequency is not in any ham band.";
            // Wrapped and capped: one long line ran off the right of the tooltip and lost its last
            // words. Short lines plus a width the text can fold inside means nothing is cut again.
            BandWarningOverlay.ToolTip = new TextBlock
            {
                Text = why,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 380
            };
        }

        private void TB_Frequency_GotFocus(object sender, RoutedEventArgs e)
        {
            // Editing: hide the 3-decimal overlay and reveal the real, full-precision value.
            if (TB_FrequencyDisplay != null)
                TB_FrequencyDisplay.Visibility = Visibility.Collapsed;
            TB_Frequency.Foreground = System.Windows.Media.Brushes.Black;
        }

        private void TB_Frequency_LostFocus(object sender, RoutedEventArgs e)
        {
            UpdateFrequencyDisplay();
        }

        // The old in-form overlay is superseded by the LED readout next to the Help menu. Keep it
        // permanently hidden and route updates to the LED instead.
        private void UpdateFrequencyDisplay()
        {
            if (TB_FrequencyDisplay != null)
                TB_FrequencyDisplay.Visibility = Visibility.Collapsed;
            UpdateFreqLed();
        }

        // Amber for the kHz integer part, soft white for the Hz (last three) — matching the reference
        // rig display. Cached + frozen so we don't rebuild brushes on every update.
        private static readonly System.Windows.Media.Brush LedAmberBrush =
            FreezeBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xB0, 0x00));
        private static readonly System.Windows.Media.Brush LedWhiteBrush =
            FreezeBrush(System.Windows.Media.Color.FromRgb(0xF0, 0xF0, 0xF0));
        // The digits standing on the yellow band go black: amber and soft white both vanish on it.
        private static readonly System.Windows.Media.Brush LedOverBandBrush =
            FreezeBrush(System.Windows.Media.Color.FromRgb(0x00, 0x00, 0x00));

        private static System.Windows.Media.Brush FreezeBrush(System.Windows.Media.Color c)
        {
            var b = new System.Windows.Media.SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        // Renders TB_Frequency (stored in MHz) onto the 7-segment LED as kHz with 3 decimals, e.g.
        // 21.278520 MHz -> "21278.520". Display only — TB_Frequency keeps its MHz value untouched.
        private void UpdateFreqLed()
        {
            if (FreqLedLive == null || FreqLedGhost == null) return;
            UpdateSatelliteRx();

            // The LED display is only valid when the frequency comes live from the rig — i.e. CAT is
            // enabled AND the selected rig is online. Whenever it isn't (CAT disabled, no rig defined,
            // the rig not online, or MANUAL MODE) there is no radio frequency, so switch to the
            // white/red no-CAT box where the operator types it.
            //
            // Manual mode is included deliberately: the rig may well be online, but its frequency is
            // ignored while manual, so showing the lit LED implied a live reading that was not being
            // updated. Same situation for the operator as CAT being off, so it must look the same.
            bool catEnabled = Properties.Settings.Default.EnableOmniRigCAT;
            bool manualMode = Properties.Settings.Default.isManualMode;
            bool rigOnline = catEnabled && OmniRigEngine != null && Rig != null
                             && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;
            if (manualMode || !rigOnline)
            {
                // Only initialise the no-CAT box when first switching to that mode so we don't
                // overwrite text the user is actively typing.
                if (FreqNoCatBezel != null && FreqNoCatBezel.Visibility != Visibility.Visible)
                    ShowLedNoCat();
                // Already showing: reflect a programmatic frequency change (e.g. tuning to a
                // cluster/map spot) so the visible box follows TB_Frequency — but never while the
                // user is typing in it.
                else if (TB_FreqNoCat != null && !TB_FreqNoCat.IsFocused)
                    FillFreqNoCatFromFrequency();

                // The number under the pointer changed, or the display did.
                RefreshFreqZoneMarks();
                return;
            }

            ShowLedActive();   // ensure LED bezel is visible when CAT is working

            string raw = (TB_Frequency.Text ?? string.Empty).Trim();
            if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz) || mhz <= 0)
            {
                ShowLedBlank();
                return;
            }

            // Shown as MHz.kHz.Hz - 145.275.000 - the way a radio's own dial reads (his call,
            // 2026-10-01). The second point stays the kHz/Hz divide the wheel and its band go by.
            //
            // A half space each side of each point (LedPoint): in DSEG7 the point has NO width - it is
            // drawn centred on the edge of the digit before it, squeezed into the gap, and could
            // hardly be seen. The half spaces open about 4 px and put the point in the middle of it.
            // From 1 GHz up there is a third point, 2.400.200.000 (his call, 2026-12-24), and size 21 no
            // longer fits the box: 18 there, as in satellite mode, and 16 for 10.489.500.000.
            long hz = (long)Math.Round(mhz * 1000000.0);
            FreqLedLive.FontSize = FreqLedGhost.FontSize = hz >= 10000000000 ? 16 : SatelliteRxShowing || hz >= 1000000000 ? 18 : 21;
            string settled = FreqEntry.Format(hz);
            string intPart = settled.Substring(0, settled.Length - 4).Replace(".", LedPoint);  // MHz.kHz
            string fracPart = (hz % 1000).ToString("D3", CultureInfo.InvariantCulture); // Hz
            string full = intPart + LedPoint + fracPart;

            // Ghost layer: every digit forced to 8 (all segments lit), points and spaces kept in place.
            var ghost = new StringBuilder(full.Length);
            foreach (char c in full) ghost.Append(c == '.' || c == ' ' ? c : '8');
            FreqLedGhost.Inlines.Clear();
            FreqLedGhost.Inlines.Add(LedSpan(ghost.ToString(), null));

            FreqLedLive.Inlines.Clear();
            FreqLedLive.Inlines.Add(LedSpan(intPart + LedPoint, LedAmberBrush));
            FreqLedLive.Inlines.Add(LedSpan(fracPart, LedWhiteBrush));

            // The digits may have shifted under a mouse that never moved.
            RefreshFreqZoneMarks();
        }

        // ---- SATELLITE MODE: UP AND DOWN ---------------------------------------------------------
        //
        // The big display is what goes UP to the satellite (the radio's dial plus the Tx shift). What
        // comes DOWN is the Rx shift above that, and is shown in place of the band.

        // Not while an old QSO is being edited: its frequency may be from HF, and its band has to show.
        private bool SatelliteRxShowing => Properties.Settings.Default.IsSatelliteMode && state != State.Edit;

        /// <summary>
        /// The receive frequency in Hz: the transmit frequency on the screen plus the shift, always, so
        /// the two numbers agree whatever is typed (his rule, 2026-12-24). 0 = none: nothing to add to.
        /// </summary>
        internal static long SatelliteReceiveHz(long txHz, double rxShift)
        {
            return txHz <= 0 ? 0 : Math.Max(0, txHz + (long)Math.Round(rxShift * 1000000.0));
        }

        private bool _satRxWasShowing;

        private void UpdateSatelliteRx()
        {
            if (SatRxBezel == null || SatRxLive == null || FreqLedLive == null) return;

            bool show = SatelliteRxShowing;
            if (show != _satRxWasShowing)
            {
                _satRxWasShowing = show;
                Visibility satellite = show ? Visibility.Visible : Visibility.Collapsed;
                Visibility normal = show ? Visibility.Collapsed : Visibility.Visible;
                SatRxBezel.Visibility = satellite;
                SatUpLed.Visibility = satellite;
                SatUpNoCat.Visibility = satellite;
                LBL_Band.Visibility = normal;
                LBL_Mode.Visibility = normal;
                // 2.400.200.000 with the arrow does not fit the display at its usual 21.
                FreqLedLive.FontSize = FreqLedGhost.FontSize = show ? 18 : 21;
                UpdateBandPickAvailability();
                UpdateBandWarningIcon();
                // The half spaces on the LED are sized when it is written, so write it again. This
                // comes back here once and stops: _satRxWasShowing is already set.
                UpdateFreqLed();
            }
            if (!show) return;

            // While he types, the number in the box counts already, before Enter, exactly as it reads
            // (his call, 2026-12-24). No warning sign yet: he has not finished.
            // IsFocused, not the keyboard focus: that one goes when he clicks another window, with the
            // number still standing in the box and not taken. The next report from OmniRig then cleared
            // the receive frequency under it (his picture, 2026-12-24).
            bool typing = FreqNoCatShowing && !_noCatFresh
                          && (TB_FreqNoCat.IsFocused || _noCatHasProblem);
            long tx = typing ? _noCatEntry.ShownHz : StoredFrequencyHz;
            long rx = SatelliteReceiveHz(tx, Properties.Settings.Default.SatelliteRxShift);
            bool wrongBand = !typing && tx > 0 && string.IsNullOrWhiteSpace(HolyLogParser.convertMhzToBand(TB_Frequency.Text));

            // To the Hz, like the transmit display beside it (his call, 2026-12-24).
            ShowSatRx(rx, "--" + LedPoint + "---" + LedPoint + "---" + LedPoint + "---");

            SatRxArrow.Visibility = wrongBand ? Visibility.Collapsed : Visibility.Visible;
            SatRxWarning.Visibility = wrongBand ? Visibility.Visible : Visibility.Collapsed;
            SatRxBezel.ToolTip = rx > 0 && !wrongBand
                ? "The frequency you receive from the satellite" + Environment.NewLine
                  + (FreqNoCatShowing ? "Type it or roll the mouse wheel" : "Roll the mouse wheel to move the radio") + Environment.NewLine
                  + "The transmit frequency moves with it"
                : wrongBand
                    ? "Satellite mode is on." + Environment.NewLine
                      + "The transmit frequency is not in any ham band." + Environment.NewLine
                      + "Switch satellite mode off if you are not on the satellite."
                    : "No frequency yet";
        }

        // "No live frequency" state — dashes on the LED, with the dim all-segments ghost behind.
        private void ShowLedBlank()
        {
            if (FreqLedLive == null || FreqLedGhost == null) return;
            FreqLedGhost.Inlines.Clear();
            FreqLedGhost.Inlines.Add(LedSpan("888" + LedPoint + "888" + LedPoint + "888", null));
            FreqLedLive.Inlines.Clear();
            FreqLedLive.Inlines.Add(LedSpan("---" + LedPoint + "---" + LedPoint + "---", LedAmberBrush));
        }

        // The point between digit groups on the LED, with a space each side. Every space on the LED is
        // drawn at HALF the font size (LedSpan) - 2 px each at size 20 - so the point, which DSEG7 draws
        // centred on its own position, lands in the middle of the gap. LedTextBounds measures the same way.
        private const string LedPoint = " . ";

        // LED text as a Span whose spaces are half size. Null colour leaves the TextBlock's own (the ghost).
        private System.Windows.Documents.Span LedSpan(string text, System.Windows.Media.Brush colour)
        {
            var span = new System.Windows.Documents.Span();
            if (colour != null) span.Foreground = colour;
            var digits = new StringBuilder();
            foreach (char c in text)
            {
                if (c != ' ') { digits.Append(c); continue; }
                if (digits.Length > 0) { span.Inlines.Add(new System.Windows.Documents.Run(digits.ToString())); digits.Clear(); }
                span.Inlines.Add(new System.Windows.Documents.Run(" ") { FontSize = FreqLedLive.FontSize / 2 });
            }
            if (digits.Length > 0) span.Inlines.Add(new System.Windows.Documents.Run(digits.ToString()));
            return span;
        }

        // No CAT / rig offline — switch to a plain editable textbox with a red border.
        private void ShowLedNoCat()
        {
            if (FreqLedBezel == null || FreqNoCatBezel == null) return;
            FreqLedBezel.Visibility = Visibility.Hidden;
            FreqNoCatBezel.Visibility = Visibility.Visible;
            FillFreqNoCatFromFrequency();   // pre-fill with any stored frequency
            UpdateSatelliteRx();            // the receive frequency can be typed now
        }

        // Shows TB_Frequency (MHz) in the no-CAT box the way the LED reads it - 21.278.520 - or the
        // empty nine places when there is none. Callers must not invoke this while the box has focus,
        // or they'll overwrite what the user is typing.
        private void FillFreqNoCatFromFrequency()
        {
            if (TB_FreqNoCat == null) return;
            // While the satellite receive frequency is being typed: the transmit frequency that goes with it.
            long hz = SatRxTyping ? SatRxTypedTxHz() : StoredFrequencyHz;
            if (hz > 0) _noCatEntry.Load(hz);
            else _noCatEntry.Clear();
            _noCatHasProblem = false;   // a new frequency from outside replaces whatever was wrong
            RenderFreqNoCat(false);
        }

        // CAT / rig back online — switch back to the LED display.
        private void ShowLedActive()
        {
            if (FreqNoCatBezel == null || FreqLedBezel == null) return;
            // Do NOT CommitFreqNoCat here: the rig's live frequency takes priority over whatever
            // the operator may have typed while offline. The rig will report its frequency via
            // ShowRigParams, which sets TB_Frequency directly.
            if (FreqNoCatBezel.Visibility != Visibility.Visible) return;
            FreqNoCatBezel.Visibility = Visibility.Hidden;
            FreqLedBezel.Visibility = Visibility.Visible;
            StopSatRxTyping();
            UpdateSatelliteRx();   // and no typing in the receive frequency
        }

        // ---- THE NO-CAT BOX: NINE FIELDS --------------------------------------------------------
        //
        // The box draws every place of MHz.kHz.Hz (___.___.___) and the operator's keys go into
        // FreqEntry, not into the text: what the box shows is always made from that entry, so the
        // dots never move and nothing but digits can get in. See FreqEntry for the rules.

        private readonly FreqEntry _noCatEntry = new FreqEntry();

        // From the moment the box takes the focus until the first key: a digit then starts a new
        // frequency rather than adding to the one on show.
        private bool _noCatFresh;

        // A mistake in the box has been found and not yet put right. Add looks at it, so a wrong entry
        // cannot be logged with the old frequency behind it.
        private bool _noCatHasProblem;

        // A frequency outside every band that he chose to keep, so Add does not ask about it again.
        private long _noCatKeptOutOfBandHz;

        // Set while the box is given the focus back after a message, so that is not a new edit.
        private bool _noCatRefocusing;

        // What the box held when the operator started editing it, in Hz (0 = no frequency), so Escape
        // can put it back.
        private long _freqNoCatBeforeEdit;

        private long StoredFrequencyHz
        {
            get
            {
                string raw = (TB_Frequency == null ? null : TB_Frequency.Text) ?? string.Empty;
                if (!double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double mhz)
                    || mhz <= 0)
                    return 0;
                return (long)Math.Round(mhz * 1000000.0);
            }
        }

        // Being typed: every place drawn and the caret where the next digit goes. Settled: the way the
        // LED reads, 21.264.000. Above 11 characters (2.400.000.000), and again above 13
        // (10.489.500.000), the font steps down so the number still fits the box.
        private void RenderFreqNoCat(bool editing)
        {
            if (TB_FreqNoCat == null) return;

            string text = !editing && _noCatEntry.IsComplete
                ? (SatelliteRxShowing && _noCatEntry.Value < 1000000
                    ? _noCatEntry.Value.ToString("#,0", CultureInfo.InvariantCulture).Replace(',', '.')   // 2.400, as typed
                    : FreqEntry.Format(_noCatEntry.Value))
                : _noCatEntry.EditingText();

            TB_FreqNoCat.FontSize = text.Length > 13 ? 20 : text.Length > 11 ? 22 : 26;
            TB_FreqNoCat.Text = text;
            TB_FreqNoCat.CaretIndex = editing ? Math.Min(_noCatEntry.CaretIndex(), text.Length) : text.Length;
        }

        // After every key that changed the entry.
        private void OnFreqNoCatEdited()
        {
            RenderFreqNoCat(true);

            // Clearing the box counts the moment the last digit goes, without waiting for Enter or for
            // the focus to leave. An empty frequency is what turns the Band box into its drop-down, and
            // there is nothing to press Enter ON when the box is empty. Only the empty case: a part-typed
            // number is left for CommitFreqNoCat - "14" on its way to "14.200" must not drag the band
            // along on every keystroke.
            if (_noCatEntry.IsEmpty)
            {
                if (TB_Frequency != null && (TB_Frequency.Text ?? string.Empty).Length != 0)
                    SetWorkingFrequency(string.Empty);

                // The band was READ OUT of the frequency that has just been deleted, so it goes with it -
                // cleared here directly. A band left behind is not just stale: the picker then opens with
                // that band already selected, and choosing it again is no change at all.
                if (!string.IsNullOrEmpty(TB_Band.Text))
                    TB_Band.Text = string.Empty;
            }

            UpdateBandPickAvailability();
            UpdateSatelliteRx();
            RefreshFreqZoneMarks();
        }

        private void StartFreshFreqNoCat()
        {
            if (!_noCatFresh) return;
            _noCatFresh = false;
            _noCatEntry.Clear();
        }

        private void TB_FreqNoCat_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = true;   // nothing reaches the text itself: it is drawn from the entry

            bool changed = false;
            foreach (char ch in e.Text ?? string.Empty)
            {
                if (char.IsControl(ch)) continue;   // Enter and Escape arrive here too; KeyDown has them

                bool took;
                if (ch >= '0' && ch <= '9') { StartFreshFreqNoCat(); took = _noCatEntry.TypeDigit(ch); }
                else if (ch == '.' || ch == ',') { StartFreshFreqNoCat(); took = _noCatEntry.TypeDot(); }
                else took = false;

                if (took) changed = true;
                else System.Media.SystemSounds.Beep.Play();
            }

            if (changed) OnFreqNoCatEdited();
        }

        private void TB_FreqNoCat_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Back:
                    e.Handled = true;
                    _noCatFresh = false;   // Backspace edits the frequency on show
                    if (_noCatEntry.Backspace()) OnFreqNoCatEdited();
                    else System.Media.SystemSounds.Beep.Play();
                    break;

                case Key.Delete:
                    e.Handled = true;
                    _noCatFresh = false;
                    _noCatEntry.Clear();
                    OnFreqNoCatEdited();
                    break;

                // The caret stays where the next digit goes.
                case Key.Space:
                case Key.Left:
                case Key.Right:
                case Key.Home:
                case Key.End:
                    e.Handled = true;
                    break;
            }
        }

        // Paste goes through the entry like typing; Cut, Undo and the word-deleting keys are refused,
        // because they would change the text behind the entry's back.
        private void TB_FreqNoCat_PreviewExecuted(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Command == ApplicationCommands.Paste)
            {
                e.Handled = true;
                PasteFreqNoCat();
                return;
            }

            if (e.Command == ApplicationCommands.Cut || e.Command == ApplicationCommands.Undo
                || e.Command == ApplicationCommands.Redo
                || e.Command == EditingCommands.Delete || e.Command == EditingCommands.Backspace
                || e.Command == EditingCommands.DeleteNextWord || e.Command == EditingCommands.DeletePreviousWord
                || e.Command == EditingCommands.ToggleInsert)
                e.Handled = true;
        }

        private void PasteFreqNoCat()
        {
            string text = null;
            try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            if (!FreqEntry.TryParsePasted(text, out long hz))
            {
                System.Media.SystemSounds.Beep.Play();
                return;
            }

            _noCatFresh = false;
            _noCatEntry.Load(hz);
            OnFreqNoCatEdited();
        }

        /// <summary>
        /// Settles what was typed. True when the box now holds a frequency (or none, on purpose); false
        /// when there was a mistake, which has been explained - at once, or just after the focus has
        /// finished moving when deferMessage is set (a message box in the middle of a focus change
        /// leaves the focus nowhere).
        /// askAboutBand false: a frequency outside the bands is taken without a question (the wheel,
        /// Escape).
        /// </summary>
        private bool CommitFreqNoCat(bool askAboutBand = true, bool deferMessage = false)
        {
            if (TB_FreqNoCat == null) return true;

            FreqCheck check = _noCatEntry.Check(plainIsHz: SatelliteRxShowing);
            switch (check.Kind)
            {
                case FreqCheckKind.Empty:
                    // Emptying the box is an answer, not a mistake: it says there is no frequency for this
                    // QSO, which is how the Band box becomes a picker.
                    SetWorkingFrequency(string.Empty);
                    _noCatHasProblem = false;
                    _noCatFresh = true;
                    _freqNoCatBeforeEdit = 0;   // "no frequency" is now the committed state
                    RenderFreqNoCat(false);
                    UpdateSatelliteRx();
                    return true;

                case FreqCheckKind.Error:
                    _noCatHasProblem = true;
                    if (deferMessage)
                        Dispatcher.BeginInvoke(new Action(() => ExplainFreqNoCatProblem(check.Message)));
                    else
                        ExplainFreqNoCatProblem(check.Message);
                    return false;

                case FreqCheckKind.TwoBands:
                    // 10116 is 30M or 3CM: he picks one, no retyping (his rule, 2026-12-08).
                    _noCatHasProblem = true;
                    if (deferMessage)
                    {
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (_noCatHasProblem && FreqNoCatShowing && IsVisible) CommitFreqNoCat();
                        }));
                        return false;
                    }

                    int picked = HolyMessageBox.ShowChoice(check.Message, "Frequency", HolyMsgType.Info, this,
                                                           yesText: FreqEntry.ChoiceText(check.Choices[0]),
                                                           extraText: FreqEntry.ChoiceText(check.Choices[1]),
                                                           noText: "Cancel");
                    if (picked == 0)
                    {
                        RefocusFreqNoCat();
                        return false;
                    }
                    AcceptFreqNoCat(check.Choices[picked == 1 ? 0 : 1]);
                    return true;

                case FreqCheckKind.OutOfBand:
                    if (askAboutBand && Properties.Settings.Default.ValidateHamFrequency
                        && check.Hz != _noCatKeptOutOfBandHz)
                    {
                        _noCatHasProblem = true;
                        if (deferMessage)
                        {
                            Dispatcher.BeginInvoke(new Action(() =>
                            {
                                if (_noCatHasProblem && FreqNoCatShowing && IsVisible) CommitFreqNoCat();
                            }));
                            return false;
                        }

                        // Enter says Change it: keeping a frequency outside the bands is the one to choose.
                        bool keep = HolyMessageBox.ShowConfirm(check.Message, "Frequency", HolyMsgType.Warning, this,
                                                               yesText: "Keep it", noText: "Change it", enterSaysNo: true);
                        if (!keep)
                        {
                            RefocusFreqNoCat();
                            return false;
                        }
                        _noCatKeptOutOfBandHz = check.Hz;
                    }
                    AcceptFreqNoCat(check.Hz);
                    return true;

                default:
                    AcceptFreqNoCat(check.Hz);
                    return true;
            }
        }

        private void AcceptFreqNoCat(long hz)
        {
            StopSatRxTyping();   // the receive frequency comes from this one now
            _noCatEntry.Load(hz);
            SetWorkingFrequency((hz / 1000000.0).ToString("0.0#####", CultureInfo.InvariantCulture));
            _noCatHasProblem = false;
            _noCatFresh = true;   // typing again starts a new frequency
            RenderFreqNoCat(false);

            // Committed: THIS is now what the box held before any further editing, so Escape after
            // pressing Enter goes back to what was just entered rather than to something older.
            _freqNoCatBeforeEdit = hz;
            UpdateSatelliteRx();   // no longer typing: the warning sign may show now
        }

        private bool FreqNoCatShowing =>
            TB_FreqNoCat != null && FreqNoCatBezel != null && FreqNoCatBezel.Visibility == Visibility.Visible;

        // The mistake explained, and the box given back with his digits still in it to be put right.
        private void ExplainFreqNoCatProblem(string message)
        {
            if (!_noCatHasProblem || !FreqNoCatShowing || !IsVisible) return;

            HolyMessageBox.Show(message, "Frequency", HolyMsgType.Warning, this);
            RefocusFreqNoCat();
        }

        private void RefocusFreqNoCat()
        {
            if (!FreqNoCatShowing) return;

            _noCatRefocusing = true;
            try
            {
                TB_FreqNoCat.Focus();
                Keyboard.Focus(TB_FreqNoCat);
            }
            finally { _noCatRefocusing = false; }

            _noCatFresh = false;   // the next digit adds to what is there
            RenderFreqNoCat(true);
        }

        // Add asks for this first: a frequency still being typed is settled now, and a wrong one stops
        // the QSO - otherwise it would be logged with the frequency from before.
        private bool FreqNoCatReadyForAdd()
        {
            if (!FreqNoCatShowing) return true;
            if (SatRxTyping) return CommitSatRx();
            if (!TB_FreqNoCat.IsKeyboardFocusWithin && !_noCatHasProblem) return true;
            return CommitFreqNoCat();
        }

        private void TB_FreqNoCat_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { CommitFreqNoCat(); e.Handled = true; }
            else if (e.Key == Key.Escape) { RestoreFreqNoCat(); e.Handled = true; }
        }

        private void TB_FreqNoCat_GotFocus(object sender, RoutedEventArgs e)
        {
            if (_noCatRefocusing) return;
            _freqNoCatBeforeEdit = StoredFrequencyHz;
            _noCatFresh = true;
        }

        // Escape means "forget what I just did to this box" - typed over, or deleted altogether. It goes
        // back to what the box held when the editing began, which also survives the deletion having
        // already cleared the stored frequency (there is nothing left to restore FROM by then).
        private void RestoreFreqNoCat()
        {
            if (TB_FreqNoCat == null) return;

            if (_freqNoCatBeforeEdit > 0) _noCatEntry.Load(_freqNoCatBeforeEdit);
            else _noCatEntry.Clear();
            // Puts the frequency, the band and the read-out/picker back with it. An empty snapshot goes
            // through the same path and leaves everything cleared, which is equally "as it was".
            CommitFreqNoCat(askAboutBand: false);
            UpdateBandPickAvailability();
        }

        private void TB_FreqNoCat_LostFocus(object sender, RoutedEventArgs e)
        {
            // The focus is going back to a receive frequency with a mistake in it, and this box is empty
            // only because of that: nothing here to take.
            if (_satRxHasProblem) return;
            CommitFreqNoCat(deferMessage: true);
        }

        // NO EDITING OVER THE LED. The LED shows only while the radio is on CAT, and then the frequency
        // is what the radio says - there is nothing to type. It used to open an editor on a click; a
        // typed number did not tune the radio, it only put a different frequency in the log until the
        // radio next moved, and a click that closed the right-click menu opened it by mistake (removed
        // 2026-11-26). To change frequency with CAT on: the radio's knob, or the mouse wheel on the LED.

        private void TB_Frequency_KeyDown(object sender, KeyEventArgs e)
        {

            if ((e.Key >= Key.D0 && e.Key <= Key.D9) || (e.Key >= Key.NumPad0 && e.Key <= Key.NumPad9) || e.Key == Key.OemPeriod || e.Key == Key.Decimal)
            {
                if ((e.Key == Key.OemPeriod || e.Key == Key.Decimal) && ((sender as TextBox).Text.IndexOf('.') > -1))
                {
                    e.Handled = true;
                }
            }
            else
            {
                e.Handled = true;
            }
        }

        private void TB_Band_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateDup();
            if (clusterActiveBandIndicatorText != null)
            {
                UpdateClusterActiveBandIndicatorText();   // band in green/gray, or red "out of band"
                UpdateClusterActiveBandIndicatorPosition();
            }

            UpdateActiveBandButtonVisibility();

            if (string.Equals(Properties.Settings.Default.ClusterBandFilterMode, "Active", StringComparison.OrdinalIgnoreCase))
            {
                RefreshClusterVisibleSpots();
            }

            UpdateBandTextBoxColor();
            UpdateBandPickAvailability();   // the chevron only shows while the box is still empty
        }

        // ---------- Band picker: Manual mode with no frequency -----------------------------------
        //
        // The Band box is a read-out - it is filled from the frequency and from nothing else. That
        // leaves nowhere to say which band a QSO was on when there IS no frequency, which is exactly
        // the case once the operator has chosen Manual and not typed one (logging from paper, or from a
        // radio the program cannot read). Then, and only then, the box becomes a drop-down of every
        // band the program works.
        //
        // TB_Band.Text stays the one answer to "what band are we on": the cluster filters, the duplicate
        // check, the matrix and the logged QSO all read it, so picking from the list just writes it and
        // every one of them follows without needing to know where the band came from.
        // The working frequency, in MHz. Writes BOTH ends, and everything that changes the frequency
        // outside the radio must go through here.
        //
        // TB_Frequency is a permanently collapsed box whose Text is bound TwoWay to Settings.Frequency
        // with the TextBox default UpdateSourceTrigger of LostFocus - and a collapsed box never gets
        // focus, so the setting never catches up on its own and a refresh of that binding puts the old
        // value straight back. Clearing the box alone therefore did not stick: the frequency reappeared
        // while the band, an ordinary unbound box, stayed cleared. The rig path (MainWindow.Rig.cs) has
        // always set both for the same reason.
        private void SetWorkingFrequency(string mhz)
        {
            string value = mhz ?? string.Empty;
            if (TB_Frequency == null) return;

            Properties.Settings.Default.Frequency = value;
            TB_Frequency.Text = value;
        }

        // "There is no frequency" - answered from the box the operator can SEE, whenever that box is the
        // one on screen.
        //
        // TB_Frequency is the stored value, and in the no-CAT box it only catches up when an entry is
        // committed - Enter, or the focus leaving. Asking it alone meant a frequency that had visibly
        // been deleted still counted as present, and the Band box went on showing a band derived from
        // it. What the operator is looking at decides.
        private bool FrequencyIsEmpty
        {
            get
            {
                if (FreqNoCatShowing)
                    return _noCatEntry.IsEmpty;

                return TB_Frequency == null || string.IsNullOrWhiteSpace(TB_Frequency.Text);
            }
        }

        // The band is always READ from the frequency now — manual mode included — and shown read-only, so
        // the hand-pick drop-down is never offered. In manual mode you type a frequency and the band
        // follows it; a QSO with no legal frequency is refused at save time (see Validate). Left as a
        // single flag so UpdateBandPickAvailability and the CB_Band handlers simply stay dormant.
        private bool BandPickAvailable => false;

        // Guard so filling the list, or following TB_Band, is not mistaken for the operator picking.
        private bool _settingBandPick;

        // Swaps the read-out box for the drop-down and back. Called wherever either half of the
        // condition can change - the frequency arriving or going away, and Manual/CAT - so the swap
        // happens the moment it becomes true, with no click needed to discover it.
        private void UpdateBandPickAvailability()
        {
            if (TB_Band == null || CB_Band == null) return;

            bool pickable = BandPickAvailable;

            if (pickable && CB_Band.Items.Count == 0)
                foreach (string b in HolyLogParser.KnownBands) CB_Band.Items.Add(b);

            // Whichever one is showing must show the same band, so switching between them never loses it.
            // SelectedIndex = -1 for "no band": setting SelectedItem to a string that is not in the list
            // leaves the old selection sitting there to be re-announced later.
            _settingBandPick = true;
            try
            {
                string current = (TB_Band.Text ?? string.Empty).Trim();
                if (current.Length == 0) CB_Band.SelectedIndex = -1;
                else CB_Band.SelectedItem = current;
            }
            finally { _settingBandPick = false; }

            // Shut the list BEFORE hiding the box it hangs off: picking a band fills the frequency, and
            // that swaps this control away while its own selection is still being handled.
            if (!pickable) CB_Band.IsDropDownOpen = false;
            // In satellite mode the receive frequency stands here instead (UpdateSatelliteRx).
            bool room = !SatelliteRxShowing;
            CB_Band.Visibility = room && pickable ? Visibility.Visible : Visibility.Collapsed;
            TB_Band.Visibility = room && !pickable ? Visibility.Visible : Visibility.Collapsed;
        }

        // A band chosen from the list. Writing TB_Band.Text is most of the job: everything downstream
        // watches that box, exactly as it does when the frequency fills it in.
        // The operator opened the list. This - not a flag around the assignments - is what makes a
        // selection "theirs".
        //
        // Keeping the box's selection in step with the band is done while the box is COLLAPSED, and a
        // collapsed ComboBox has generated no item containers, so WPF cannot apply the selection yet and
        // defers the event. It arrives tens of milliseconds later, once the box is shown, long after any
        // flag around the assignment has been reset - carrying the band that was selected BEFORE. Read
        // as a choice, it re-filled the frequency the operator had just deleted, which put the band back
        // too. It only failed on the first try because the stale selection is then spent.
        private bool _bandDropDownWasOpened;

        private void CB_Band_DropDownOpened(object sender, EventArgs e)
        {
            _bandDropDownWasOpened = true;
        }

        private void CB_Band_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_settingBandPick) return;
            if (!_bandDropDownWasOpened) return;   // not a choice: a deferred event from a past selection
            _bandDropDownWasOpened = false;

            string band = CB_Band.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(band)) return;

            TB_Band.Text = band;
            // force: choosing a band from this list IS the operator saying where the QSO was, so the
            // frequency follows it even if one is already showing. Without that, picking a second band
            // left the form claiming 10M at 18080 kHz - a frequency on 17m.
            AutoFillFreqFromBandMode(null, force: true);
        }

        // Band and mode together say roughly where on the dial a QSO was, and that is worth more in the
        // log than an empty frequency. Fills the frequency box from the two of them - but ONLY while it
        // is empty. A frequency that is already there was either typed or read from the radio, and
        // neither may be overwritten by a guess.
        //
        // modeOverride is for the mode combo's own SelectionChanged, where CB_Mode.Text still holds the
        // PREVIOUS mode (it is data-bound and lags one event).
        //
        // force is for a band picked by hand: that is a statement about where the QSO was, so the
        // frequency has to match it whether or not one is already showing. A mode change never forces -
        // changing mode with a frequency in the box leaves that frequency alone.
        private void AutoFillFreqFromBandMode(string modeOverride, bool force = false)
        {
            if (TB_Frequency == null || TB_Band == null) return;
            if (!force && !FrequencyIsEmpty) return;

            string band = (TB_Band.Text ?? string.Empty).Trim();
            if (band.Length == 0) return;

            string mode = !string.IsNullOrWhiteSpace(modeOverride)
                ? modeOverride
                : (CB_Mode != null ? CB_Mode.Text : null);

            string freq = HolyLogParser.BandModeToFreq(band, mode);
            if (string.IsNullOrWhiteSpace(freq)) return;

            SetWorkingFrequency(freq);   // TextChanged re-derives the band from it, and lands on the same one

            // And show it in the box the operator is looking at. UpdateFreqLed refuses to touch that box
            // while it has keyboard focus - rightly, since it will not fight someone typing in it - but
            // the caret is still sitting there right after they deleted the old frequency, so the value
            // went into the stored frequency and never appeared on screen. This one did not come from
            // typing: it came from the band they just picked, so it has to be shown.
            if (TB_FreqNoCat != null && FreqNoCatBezel != null
                && FreqNoCatBezel.Visibility == Visibility.Visible)
                FillFreqNoCatFromFrequency();
        }

        private void UpdateBandTextBoxColor()
        {
            if (TB_Band == null) return;
            string band = TB_Band.Text;
            if (string.IsNullOrWhiteSpace(band))
            {
                SetBandBoxForeground(SystemColors.ControlTextBrush);
                return;
            }
            try
            {
                SetBandBoxForeground(GetBandBrush(band));
            }
            catch
            {
                SetBandBoxForeground(SystemColors.ControlTextBrush);
            }
        }

        // Both halves of the Band box - the read-out and the drop-down that stands in for it - carry the
        // band's own colour, so which one is showing makes no difference to what the operator sees.
        private void SetBandBoxForeground(System.Windows.Media.Brush brush)
        {
            TB_Band.Foreground = brush;
            if (CB_Band != null) CB_Band.Foreground = brush;
        }

        private void CB_Mode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try
            {
                // Ensure TextBoxes are initialized before trying to update them
                if (TB_RSTSent == null || TB_RSTRcvd == null || CB_Mode == null)
                    return;

                // Inside SelectionChanged the CB_Mode.Text property can still hold the
                // previous value (it lags one event because Text is data-bound), which
                // caused the RST fields to update only on the next QSO. Read the newly
                // selected item directly so the RST fields update immediately.
                string val;
                if (e.AddedItems != null && e.AddedItems.Count > 0 && e.AddedItems[0] is ComboBoxItem addedItem)
                {
                    val = addedItem.Content as string;
                }
                else if (CB_Mode.SelectedItem is ComboBoxItem selectedItem)
                {
                    val = selectedItem.Content as string;
                }
                else
                {
                    val = CB_Mode.Text;
                }

                val = (val ?? string.Empty).Trim().ToUpperInvariant();

                ResetRstForMode(val);
                UpdateDup();
                // Later, not now: the box's Text still holds the old mode here (see above).
                Dispatcher.BeginInvoke(new Action(ApplyMatrixModes), DispatcherPriority.Background);
                CloseCwKeyerIfModeBoxLeftCw(val, e);
                // Refresh the Msg buttons so they switch to/from the CW look immediately on a mode
                // change (matters when the radio is off, where the mode comes from this dropdown).
                UpdateMessageButtonLabels();
                // Without CAT the mode is this box's, so Audio Messages follows it here too.
                FollowModeWithAudioMessagesWindow();
                // Recordings keyed without CAT go by this box, so the row is worked out again now.
                if (AudioMessages.UsePc && !PcMessagesKeyByCat) UpdateVoiceMessageAvailabilityState();
                // CW and phone live in different parts of a band, so the mode is half of the answer to
                // "which frequency". Only ever fills an EMPTY box - changing mode with a frequency
                // already in it leaves that frequency exactly where it is.
                AutoFillFreqFromBandMode(val);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"CB_Mode_SelectionChanged error: {ex.Message}");
                //throw;
            }

        }
    }
}
