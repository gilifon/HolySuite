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
    // The radio control panel: showing it, its presets, and keeping it up to date with the radio.
    public partial class MainWindow
    {
        // ---- Radio Control Panel ------------------------------------------------------------
        //
        // A small window of its own: a frequency box, one button per band and SSB/CW. It holds no state
        // about the radio - it asks the radio to move, and what it SHOWS is written by
        // UpdateRadioPanel from what the radio reports, so a band or mode changed on the radio's own
        // knobs lights up here exactly as a button press does.

        private RadioControlPanelWindow radioPanel;

        /// <summary>
        /// View > Radio Control Panel. The panel already had one switch - the "Show Control Panel"
        /// tick in Options - which is a long way to go for a window you open and close all evening.
        /// This writes the same setting, so the tick and the menu never disagree, and then lets
        /// ApplyRadioControlPanelVisibility do the opening (or the activating, if it is already up).
        /// </summary>
        private void RadioControlPanelMenuItem_Click(object sender, RoutedEventArgs e)
        {
            Properties.Settings.Default.ShowRadioControlPanel = true;
            Properties.Settings.Default.RadioPanelMinimized = false;
            try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            ApplyRadioControlPanelVisibility();
        }

        /// <summary>Opens or closes the panel to match the "Show Control Panel" setting.</summary>
        internal void ApplyRadioControlPanelVisibility()
        {
            if (Properties.Settings.Default.ShowRadioControlPanel)
            {
                if (radioPanel == null)
                {
                    radioPanel = new RadioControlPanelWindow(this);
                    ApplyAlwaysOnTop();   // Options > User Interface > Always on top
                    try { radioPanel.Owner = this; } catch (Exception swallowed) { Log.Swallow(swallowed); }
                    radioPanel.Closed += RadioPanel_Closed;
                    radioPanel.Show();
                    // Minimized when he last left it so (RadioControlPanelWindow.OnStateChanged). The
                    // View menu clears this first: asking for the panel means wanting to see it.
                    // NOT BEFORE IT HAS BEEN DRAWN ONCE: minimized straight after Show it had never
                    // painted, and the taskbar's hover preview of it was an empty window.
                    if (Properties.Settings.Default.RadioPanelMinimized)
                    {
                        var drawnPanel = radioPanel;
                        EventHandler minimizeWhenDrawn = null;
                        minimizeWhenDrawn = (s, e) =>
                        {
                            drawnPanel.ContentRendered -= minimizeWhenDrawn;
                            if (radioPanel == drawnPanel) drawnPanel.WindowState = WindowState.Minimized;
                        };
                        drawnPanel.ContentRendered += minimizeWhenDrawn;
                    }
                }
                else
                {
                    // Minimized (it has a minimize button and its own taskbar button since 2026-10-01):
                    // Activate alone leaves it down there, so the menu item brings it back first.
                    try
                    {
                        if (radioPanel.WindowState == WindowState.Minimized) radioPanel.WindowState = WindowState.Normal;
                        radioPanel.Activate();
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }

                UpdateRadioPanel();
                return;
            }

            var panel = radioPanel;
            radioPanel = null;
            if (panel == null) return;

            panel.Closed -= RadioPanel_Closed;   // we are closing it because it was switched off
            try { panel.Close(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>
        /// Called as the program shuts down, BEFORE the main window closes.
        ///
        /// WHY IT EXISTS: the panel is owned by the main window, so Windows closes it as part of the
        /// shutdown, and that ran RadioPanel_Closed while the program was tearing itself down. Back
        /// when that handler wrote ShowRadioControlPanel = false, every exit cleared the tick in
        /// Options and the panel never came back. The handler writes nothing now, but letting go of
        /// it on the way out is still right: a close Windows performs is not the operator closing
        /// the panel.
        /// </summary>
        internal void DetachRadioPanelForShutdown()
        {
            if (radioPanel == null) return;
            try { radioPanel.Closed -= RadioPanel_Closed; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The LED on the main window tunes on the wheel exactly as the panel's box does - same class,
        // same first-notch rule - so there is one behaviour to learn and one place it is written.
        private readonly FrequencyWheel _ledWheel = new FrequencyWheel();

        private void RadioPanel_Closed(object sender, EventArgs e)
        {
            radioPanel = null;
            // CLOSING THE WINDOW DOES NOT UNTICK THE SETTING. It used to: closing the panel wrote
            // ShowRadioControlPanel = false, and the exit saved that - so a panel closed once was
            // gone from every future start, and the only way back was the tick in Options. That tick
            // (and the View menu, which sets it) is the operator's "I want this panel"; a close is
            // "not now". The cluster window has always worked this way, and this now matches it.
        }

        /// <summary>Rebuild the panel's buttons after the frequencies were edited in Options.</summary>
        internal void ReloadRadioPanelPresets()
        {
            try { radioPanel?.ReloadPresets(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The radio's last real (non-zero) RX frequency in kHz, with no satellite shift. OmniRig can
        // answer 0 before it has polled the frequency register; the LED already skips those, and the
        // panel must too - taking the 0 left no band lit and made the mode buttons do nothing (they
        // had no frequency to go to) until the radio itself moved and OmniRig reported again.
        private double lastRealRigKhz;

        /// <summary>
        /// Tells the panel what the radio is doing. Called from ShowRigParams, which runs on every
        /// OmniRig params/status event, so the panel follows the radio without a timer of its own.
        /// </summary>
        internal void UpdateRadioPanel()
        {
            if (radioPanel == null) return;

            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(UpdateRadioPanel));
                return;
            }

            // Manual counts as no radio here: in Manual the program is not working with the CAT radio
            // (a Sukkot channel on a radio with no CAT, say), so the panel greys out exactly as it does
            // with the radio off, rather than offer buttons for a radio that is not the one in use.
            bool radioThere = Properties.Settings.Default.EnableOmniRigCAT
                              && OmniRigEngine != null && Rig != null
                              && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE;
            bool online = radioThere && !Properties.Settings.Default.isManualMode;

            double khz = 0;
            string mode = null;
            string ssbSide = null;   // "U" / "L": which sideband the radio's SSB is on, for the SSB button
            bool? transmitting = null;
            bool canSplit = false;
            bool? splitOn = null;
            double splitOffsetKhz = 0;
            double splitTxKhz = 0;   // where the radio transmits while split is on (the panel's TX row)

            if (online)
            {
                try
                {
                    // The radio's real frequency, with no satellite shift applied: the shift belongs to
                    // what is logged, not to which band the radio is actually sitting on.
                    khz = (double)Rig.RxHz() / 1000.0;
                    if (khz > 0) lastRealRigKhz = khz;
                    else khz = lastRealRigKhz;   // not polled yet: keep the last real reading
                    mode = GetNormalizedRigMode();
                    var rigMode = RigModeNow();
                    if (rigMode == (OmniRig.RigParamX)PM_SSB_U) ssbSide = "U";
                    else if (rigMode == (OmniRig.RigParamX)PM_SSB_L) ssbSide = "L";

                    // GetNormalizedRigMode collapses both of OmniRig's digital slots into "DIGI" -
                    // right for the main GUI's Mode box, which has no RTTY entry of its own, but wrong
                    // for the Radio Control Panel's RTTY button: RTTY presses PM_DIG_L specifically
                    // (see MapClusterModeToRigMode), so a radio actually sitting on that slot should
                    // light RTTY there, not leave every mode button dark because none of them says
                    // "DIGI". PM_DIG_U (FT8/data) is left alone and still reports as "DIGI".
                    if (string.Equals(mode, "DIGI", StringComparison.OrdinalIgnoreCase)
                        && RigModeNow() == (OmniRig.RigParamX)PM_DIG_L)
                    {
                        mode = "RTTY";
                    }

                    // NO POLLING OF OUR OWN. OmniRig polls the radio on its own timer and raises
                    // ParamsChange when anything moves; this is that event, and Rig.Tx is the state it
                    // has already read. The CW keyer reads the same property in the same way.
                    //
                    // A rig whose OmniRig .ini does not read the PTT line answers PM_UNKNOWN, and the
                    // panel then lights neither lamp rather than guess at "receiving".
                    var txState = Rig.Tx;
                    if (txState == (OmniRig.RigParamX)PM_TX) transmitting = true;
                    else if (txState == (OmniRig.RigParamX)PM_RX) transmitting = false;

                    // Split: the radio's own word on whether it is on, and how far above the main
                    // frequency it transmits. A rig that does not say stays unlit.
                    canSplit = RigCanSplit();
                    if (canSplit)
                    {
                        var splitState = Rig.Split;
                        if (splitState == (OmniRig.RigParamX)PM_SPLITON) splitOn = true;
                        else if (splitState == (OmniRig.RigParamX)PM_SPLITOFF) splitOn = false;
                        // I am DX (see RadioControlPanelWindow): he transmits on the other VFO and listens
                        // ABOVE it, so the box shows listen minus transmit; Chase DX shows transmit minus
                        // listen. Either way a positive number for "up".
                        bool iAmDx = Properties.Settings.Default.SplitIAmDx;
                        double txMinusRxKhz = 0;
                        if (splitOn == true)
                        {
                            // While split is being switched on the radio passes through 0 and its own +5 on the
                            // way (A=B, then its own offset); the box shows what was asked for, not that.
                            txMinusRxKhz = ((double)Rig.TxHz() - (double)Rig.RxHz()) / 1000.0;
                            splitOffsetKhz = _splitWantedKhz ?? (iAmDx ? -txMinusRxKhz : txMinusRxKhz);
                            // The same for the TX row: while I am DX is being set up it is the
                            // frequency being held, and for Chase DX the main one plus what was asked.
                            if (_splitWantedKhz != null)
                                splitTxKhz = _splitDxTxHz > 0 ? _splitDxTxHz / 1000.0 : khz + _splitWantedKhz.Value;
                            else
                                splitTxKhz = khz + txMinusRxKhz;
                        }
                        else if (splitOn == false)
                            splitOffsetKhz = SplitOffsetIfSwitchedOn(mode);

                        // Split lasts only while the main frequency stays near where it was started: a
                        // small nudge to follow a drifting station is normal, but a move of more than
                        // the Options distance (5 kHz as delivered) means he has left that station, and
                        // split goes off (his request). While split is still being set up the radio
                        // passes through frequencies of its own, so nothing is judged then.
                        // SPLIT LASTS WHILE "VFO A" STAYS PUT (his rule). VFO A is whichever VFO was the main one
                        // when split started; it is followed whether it is the one being listened to or not.
                        // So pressing VFO B to hear the DX station on its own frequency does not end split,
                        // and VFO B may be tuned as far as he likes - only VFO A moving more than the Options
                        // distance means he has changed station.
                        //
                        // OmniRig does not name the radio's VFOs: its FreqA is "the selected one" and FreqB
                        // "the other" (IC-7300 file, commands 25 00 / 25 01), and after VFO B is pressed the two
                        // simply trade values. So which of the two is VFO A is carried along here: when the
                        // selected frequency jumps onto where the other one was (or the other one onto where
                        // the selected was) the two have traded places, and VFO A is then the other slot.
                        if (splitOn == true && _splitWantedKhz == null)
                        {
                            const double same = 0.05;   // kHz: 50 Hz counts as the same frequency
                            // I AM DX: the VFO that must stay put is the one he TRANSMITS on (the other
                            // one); the one he listens on is the one he tunes across the pile-up. So the
                            // anchor is taken from the other VFO, and the rest below follows it the same way.
                            double sel = khz;
                            double oth = khz + txMinusRxKhz;
                            double leave = Math.Max(1,
                                string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase)
                                    ? Properties.Settings.Default.SplitCwLeaveKhz
                                    : Properties.Settings.Default.SplitLeaveKhz);
                            if (_splitAnchorKhz == null)
                            {
                                _splitAnchorKhz = iAmDx ? oth : sel;
                                _splitVfoAIsSelected = !iAmDx;
                                _splitLeaveSince = null;
                            }
                            else
                            {
                                bool selectedTookOthers = Math.Abs(sel - _splitPrevSel) > same && Math.Abs(sel - _splitPrevOth) <= same;
                                bool otherTookSelected = Math.Abs(oth - _splitPrevOth) > same && Math.Abs(oth - _splitPrevSel) <= same;
                                if (selectedTookOthers || otherTookSelected) _splitVfoAIsSelected = !_splitVfoAIsSelected;
                            }
                            _splitPrevSel = sel;
                            _splitPrevOth = oth;

                            double vfoA = _splitVfoAIsSelected ? sel : oth;
                            if (Math.Abs(vfoA - _splitAnchorKhz.Value) > leave)
                            {
                                // The radio reports the two VFOs one after the other, so for a moment after a
                                // swap they can look wrong: split goes off only if this lasts.
                                if (_splitLeaveSince == null)
                                {
                                    _splitLeaveSince = DateTime.UtcNow;
                                    var recheck = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(900) };
                                    recheck.Tick += (rs, re) => { recheck.Stop(); UpdateRadioPanel(); };
                                    recheck.Start();
                                }
                                else if ((DateTime.UtcNow - _splitLeaveSince.Value).TotalMilliseconds >= 800)
                                {
                                    Log.Warn(SplitTag + "the frequency LEFT the station: it is "
                                             + Math.Abs(vfoA - _splitAnchorKhz.Value).ToString("0.###", CultureInfo.InvariantCulture)
                                             + " kHz from where split started (" + _splitAnchorKhz.Value.ToString("0.###", CultureInfo.InvariantCulture)
                                             + "), more than the Leave distance of " + leave.ToString("0.###", CultureInfo.InvariantCulture)
                                             + " kHz, so split goes off | " + SplitRadioNow());
                                    _splitAnchorKhz = null;
                                    _splitLeaveSince = null;
                                    TurnSplitOffIfOn();
                                    splitOn = false;
                                    splitOffsetKhz = SplitOffsetIfSwitchedOn(mode);
                                }
                            }
                            else _splitLeaveSince = null;

                            // I AM DX: LISTENING STAYS INSIDE FROM..TO (his report, 2026-12-04: the radio's
                            // own knob took him above the To limit - the box clamps, the knob did not). When
                            // the listening VFO goes past either end it is put back on that end. Only while
                            // the transmit VFO is still the other one: after a VFO swap he is listening on
                            // his own transmit frequency on purpose.
                            if (splitOn == true && iAmDx && !_splitVfoAIsSelected)
                            {
                                double listenUp = sel - oth;
                                double from, to;
                                SplitRangeKhz(mode, out from, out to);
                                double limit = listenUp > to + same ? to : (listenUp < from - same ? from : double.NaN);
                                if (!double.IsNaN(limit) && (DateTime.UtcNow - _splitClampAt).TotalMilliseconds > 250)
                                {
                                    _splitClampAt = DateTime.UtcNow;
                                    HoldListenAt(limit);
                                    splitOffsetKhz = limit;
                                }
                            }
                        }
                        if (splitOn != true && _splitWantedKhz == null) _splitAnchorKhz = null;
                    }
                }
                catch (Exception swallowed)
                {
                    Log.Swallow(swallowed);
                    online = false;
                }
            }

            // AFSK (his request, 2026-10-23): the radio is on SSB and the decoder makes it RTTY - so both
            // buttons light, RTTY in its yellow beside SSB in its blue.
            radioPanel.RttyOverSsb = online && rttyDecodeWindow != null && RttyByAfsk()
                                     && string.Equals(mode, "SSB", StringComparison.OrdinalIgnoreCase);
            radioPanel.SsbSide = online ? ssbSide : null;
            radioPanel.ShowManualHint(radioThere && Properties.Settings.Default.isManualMode);
            LogSplitSeen(online, canSplit, splitOn, splitTxKhz);
            try { radioPanel.ShowRigState(online, khz, mode, transmitting); radioPanel.ShowSplit(online, canSplit, splitOn, splitOffsetKhz, splitTxKhz); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
