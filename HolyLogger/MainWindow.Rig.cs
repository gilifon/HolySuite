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
    // Rig / CAT control via Omni-Rig: engine lifecycle, frequency/mode sync, set-radio-to-QSO, undo.
    // Move-only split from MainWindow.xaml.cs; no behavior change.
    public partial class MainWindow
    {
        
        private string _IsOmniRigEnabled;
        public string IsOmniRigEnabled
        {
            get { return _IsOmniRigEnabled; }
            set
            {
                _IsOmniRigEnabled = value;
                OnPropertyChanged("IsOmniRigEnabled");
            }
        }

        // ---- TUNE: the station the decoder hears, moved to his pitch (2026-10-17, his request) ----------
        //
        // The decoder measures the note it hears the station on; his pitch is set in Options > General.
        // The dial moves by the difference - up or down depending on which side the radio's CW listens on,
        // which on OmniRig is CW_U (upper) or CW_L (lower), turned round by "Swap CW and CW-R" for an Icom
        // whose menu has its normal CW side changed. The decoder checks the note afterwards and, if it went
        // the wrong way on this radio, says so (TuneWentWrongWay) and the other way is used from then on.
        bool _tuneTheOtherWay;

        /// <summary>Moves the dial so a note heard offHz too high comes down by offHz (negative: up).
        /// Returns null when sent, else a short reason for the operator.</summary>
        internal string ShiftRigForPitch(double offHz)
        {
            if (!IsCatLive()) return "No radio";
            try
            {
                int mode = (int)Rig.Mode;
                bool upper;
                if (mode == PM_CW_U) upper = true;
                else if (mode == PM_CW_L) upper = false;
                else return "Not in CW";
                if (Properties.Settings.Default.SwapCwSideband) upper = !upper;
                if (_tuneTheOtherWay) upper = !upper;

                if (_writeableParamsCache < 0) _writeableParamsCache = (int)Rig.WriteableParams;
                bool viaFreq = (_writeableParamsCache & PM_FREQ) != 0;
                if (!viaFreq && (_writeableParamsCache & PM_FREQA) == 0) return "Cannot tune";
                int now = viaFreq ? Rig.Freq : Rig.FreqA;
                if (now <= 0) now = viaFreq ? Rig.FreqA : Rig.Freq;
                if (now <= 0) return "No frequency";

                int to = now + (int)Math.Round(upper ? offHz : -offHz);
                if (viaFreq) Rig.Freq = to; else Rig.FreqA = to;
                try
                {
                    TB_Frequency.Text = (to / 1000000.0).ToString("###0.000000", CultureInfo.InvariantCulture);
                    UpdateFreqLed();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                return null;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
                return "No answer";
            }
        }

        internal void TuneWentWrongWay() { _tuneTheOtherWay = !_tuneTheOtherWay; }

        // CAT is "live" only when OmniRig is enabled AND the selected rig is actually online.
        internal bool IsCatLive()
            => Properties.Settings.Default.EnableOmniRigCAT && Rig != null && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;

        // Set the radio to a Channels-window entry (frequency in MHz + mode). Mirrors SetRadioToQsoFreq:
        // captures the current freq/mode onto the log-radio undo stack (which pops the undo icon), reflects
        // the values in the logger fields, and tunes the rig when CAT is live.
        internal async void SetRadioToChannel(double freqMhz, string mode)
        {
            if (freqMhz <= 0) return;

            string normalizedMode = NormalizeClusterModeForLogger(mode);

            // Already on this channel's frequency and mode? Do nothing — no radio change, so don't
            // capture an identical undo state or bump the undo counter.
            if (double.TryParse((TB_Frequency.Text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double currentMhz)
                && Math.Abs(currentMhz - freqMhz) * 1000.0 < 0.1   // within 0.1 kHz
                && string.Equals((CB_Mode.Text ?? string.Empty).Trim(), normalizedMode, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            CaptureLogRadioUndoState();

            // A channel carries no callsign, so wipe any leftover DX entry (call, name, locator, QRZ
            // photo…) before we move. Setting the frequency below re-runs the on-frequency auto-fill,
            // which repopulates the DX callsign if a cluster spot sits on this frequency, or leaves it
            // blank if none does. Undo (captured above) restores the previous call + frequency.
            TB_DXCallsign.Text = string.Empty;

            TB_Frequency.Text = freqMhz.ToString("0.0###", CultureInfo.InvariantCulture);
            SelectLoggerMode(normalizedMode);

            if (!IsCatLive()) return;

            int freqHz = (int)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
            // Map from the RAW channel mode (not the SSB-normalized one) so an explicit USB/LSB choice
            // sets that exact sideband on the rig.
            int? rigMode = MapClusterModeToRigMode(mode, freqMhz);
            var modeToSend = (OmniRig.RigParamX)(rigMode ?? PM_DIG_U);
            await TryTuneRigFrequencyAsync(freqHz, modeToSend);
        }

        private async void SetRadioToQsoFreq(QSO qso)
        {
            if (qso == null) return;

            string freqText = (qso.Freq ?? string.Empty).Trim();
            if (!double.TryParse(freqText, NumberStyles.Float, CultureInfo.InvariantCulture, out double freqValue) || freqValue <= 0)
            {
                HolyMessageBox.ShowWarning(
                    "This QSO has no frequency to tune to.\n\n"
                    + "Double-click the QSO and type the frequency in MHz — 14.200 — then try again.",
                    "Set Radio to Frequency", this);
                return;
            }

            double freqMhz = freqValue >= 1000 ? (freqValue / 1000.0) : freqValue;
            string normalizedMode = NormalizeClusterModeForLogger(qso.Mode);

            // Capture the current freq/mode onto the LOG-ROW undo stack (independent of the cluster undo),
            // so the log undo icon's counter increments and the user can step back to the original.
            CaptureLogRadioUndoState();

            // Reflect the QSO's freq/mode in the logger fields (mirrors cluster-spot behavior so undo restores them).
            TB_Frequency.Text = freqMhz.ToString("0.0###", CultureInfo.InvariantCulture);
            SelectLoggerMode(normalizedMode);

            if (!Properties.Settings.Default.EnableOmniRigCAT || Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                return;
            }

            int freqHz = (int)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
            int? rigMode = MapClusterModeToRigMode(normalizedMode, freqMhz);
            var modeToSend = (OmniRig.RigParamX)(rigMode ?? PM_DIG_U);
            await TryTuneRigFrequencyAsync(freqHz, modeToSend);
        }

        // ---- Log-row "Set Radio to Freq" undo (independent of the cluster undo) ----

        private void CaptureLogRadioUndoState()
        {
            string frequencyText = (TB_Frequency.Text ?? string.Empty).Trim();
            string modeText = (CB_Mode.Text ?? string.Empty).Trim().ToUpperInvariant();
            string dxCallsignText = (TB_DXCallsign.Text ?? string.Empty).Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(frequencyText) || string.IsNullOrWhiteSpace(modeText))
            {
                return;
            }

            if (logRadioUndoStates.Count > 0)
            {
                var last = logRadioUndoStates.Peek();
                if (string.Equals(last.FrequencyText, frequencyText, StringComparison.Ordinal)
                    && string.Equals(last.ModeText, modeText, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(last.DxCallsignText, dxCallsignText, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            logRadioUndoStates.Push((frequencyText, modeText, dxCallsignText));
            UpdateRadioUndoButtons();   // shared list — refresh the cluster button too
            PulseUndoIcon();   // a new undo state was added — make the icon jump so it's not missed
        }

        // Right-click the undo icon -> a small "Reset undo list" popup, mirroring the cluster undo icon.
        private void MainUndoButton_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (logRadioUndoStates.Count == 0) return;
            e.Handled = true;

            var resetBtn = new System.Windows.Controls.Button
            {
                Content = "Reset undo list",
                Padding = new Thickness(14, 7, 14, 7),
                FontSize = 16,
                Cursor = System.Windows.Input.Cursors.Hand,
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x8B, 0x22, 0x22)),
                Foreground = System.Windows.Media.Brushes.White,
                BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE5, 0x73, 0x73)),
                BorderThickness = new Thickness(1)
            };

            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = MainUndoButton,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                Child = new System.Windows.Controls.Border
                {
                    Background = System.Windows.Media.Brushes.White,
                    BorderBrush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xAA, 0xAA, 0xAA)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6),
                    Child = resetBtn
                }
            };

            resetBtn.Click += (s, ev) =>
            {
                popup.IsOpen = false;
                ResetLogRadioUndo();
            };

            popup.PreviewKeyDown += (s, ev) =>
            {
                if (ev.Key == System.Windows.Input.Key.Escape)
                {
                    popup.IsOpen = false;
                    ev.Handled = true;
                }
            };

            popup.IsOpen = true;
        }

        // Briefly bounces the undo icon so the operator notices it appear/increment (e.g. after tuning
        // to a channel or a spot). Purely visual; the icon settles back to its normal size.
        private void PulseUndoIcon()
        {
            if (MainUndoIconGrid == null || MainUndoIconScale == null) return;
            try
            {
                var pulse = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 1.0,
                    To = 1.7,
                    Duration = TimeSpan.FromMilliseconds(200),
                    AutoReverse = true,
                    RepeatBehavior = new System.Windows.Media.Animation.RepeatBehavior(3),
                    EasingFunction = new System.Windows.Media.Animation.SineEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut
                    }
                };
                MainUndoIconScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, pulse);
                MainUndoIconScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, pulse);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Clears the entire log-radio undo stack (the "reset" action triggered by a long press).
        private void ResetLogRadioUndo()
        {
            if (logRadioUndoStates.Count == 0) return;
            logRadioUndoStates.Clear();
            UpdateRadioUndoButtons();   // shared list — refresh the cluster button too
            if (QSODataGrid != null && QSODataGrid.SelectedItem != null)
                QSODataGrid.UnselectAll();
        }

        private async void LogRadioUndoButton_Click(object sender, RoutedEventArgs e)
        {
            // async void: an exception here would be unhandled and crash the app, so the whole body
            // is guarded.
            try
            {
                // If a long press just cleared the stack, swallow this click so it doesn't also undo.
                if (_undoResetFired)
                {
                    _undoResetFired = false;
                    return;
                }

                if (logRadioUndoStates.Count == 0)
                {
                    return;
                }

                var undoState = logRadioUndoStates.Pop();
                UpdateRadioUndoButtons();   // shared list — refresh the cluster button too

                // Clear the log-row blue highlight once an undo step is taken.
                if (QSODataGrid != null && QSODataGrid.SelectedItem != null)
                    QSODataGrid.UnselectAll();

                string freqText = undoState.FrequencyText;
                string modeText = undoState.ModeText;
                string dxCallsignText = undoState.DxCallsignText;

                if (!double.TryParse(freqText, NumberStyles.Float, CultureInfo.InvariantCulture, out double freqMhz) || freqMhz <= 0)
                {
                    return;
                }

                TB_Frequency.Text = freqMhz.ToString("0.0###", CultureInfo.InvariantCulture);
                SelectLoggerMode(modeText);
                // Restored callsign is a complete call, not typing — don't pop the suggestions dropdown.
                suppressNextCallsignSuggestions = true;
                TB_DXCallsign.Text = dxCallsignText;

                if (Properties.Settings.Default.EnableOmniRigCAT && Rig != null && Rig.Status == OmniRig.RigStatusX.ST_ONLINE)
                {
                    int freqHz = (int)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
                    int? rigMode = MapClusterModeToRigMode(modeText, freqMhz);
                    var modeToSend = (OmniRig.RigParamX)(rigMode ?? PM_DIG_U);
                    await TryTuneRigFrequencyAsync(freqHz, modeToSend);
                }
            }
            catch (Exception ex)
            {
                // NEVER CRASH THE APP FROM THE UNDO BUTTON - but never fail in silence
                // either. What is being undone here is a change to the RADIO; if it does
                // not happen, the rig is left where it was and the screen says otherwise.
                Log.Warn("Radio undo failed: " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private void UpdateLogRadioUndoButtonState()
        {
            bool hasUndo = logRadioUndoStates.Count > 0;

            if (MainUndoIconGrid != null)
            {
                MainUndoIconGrid.Visibility = hasUndo ? Visibility.Visible : Visibility.Collapsed;
            }
            if (MainUndoCountText != null)
            {
                MainUndoCountText.Text = hasUndo ? logRadioUndoStates.Count.ToString(CultureInfo.InvariantCulture) : string.Empty;
            }
        }

        private bool TrySendOmniRigCustomCommand(string command)
            => TrySendOmniRigCustomCommand(command, 0, string.Empty);

        // WITH AN ANSWER EXPECTED. Almost everything this program sends the radio is an order and
        // there is nothing to read back, which is why the plain call above asks for no reply. A
        // question is different: OmniRig has to be told how long the answer will be, or what
        // character ends it, or it will not raise CustomReply with anything in it.
        private bool TrySendOmniRigCustomCommand(string command, int replyLength, string replyEnd)
        {
            try
            {
                byte[] rawCommand = ParseCustomCommand(command);
                // ICOM: WAIT FOR THE RADIO'S ANSWER. CI-V on the radio's jack is ONE wire for both
                // directions. An order sent without waiting goes out while the radio is still echoing
                // and answering the one before, the two collide and the radio drops the order - on his
                // IC-910 Send now's five commands, 2 ms apart, changed nothing, while 06 03 sent alone
                // put the radio in CW (2026-10-01). Asking for the radio's 6-byte OK (plus the echo of
                // the command, when this radio echoes) makes OmniRig wait for it before sending
                // anything else. Kenwood and Yaesu answer no order at all, so they are left alone.
                if (replyLength == 0 && string.IsNullOrEmpty(replyEnd)
                    && rawCommand.Length >= 6 && rawCommand[0] == 0xFE && rawCommand[1] == 0xFE
                    && rawCommand[rawCommand.Length - 1] == 0xFD)
                {
                    bool? echo = IcomEchoesCommands(NormalizeRigType(Rig.RigType));
                    if (echo.HasValue) replyLength = (echo.Value ? rawCommand.Length : 0) + 6;
                }
                Rig.SendCustomCommand(rawCommand, replyLength, replyEnd ?? string.Empty);
                return true;
            }
            catch
            {
                return false;
            }
        }

        // Whether this Icom echoes each command back before its OK, read from the radio's own OmniRig
        // file: an order there (pmSplitOff, pmFreq...) waits for the command's length + 6 when the
        // radio echoes, and for 6 alone when it does not. That file is what already works with this
        // radio, so it is the answer, not a guess per model. Null when the file cannot tell - then
        // nothing changes from before.
        private readonly Dictionary<string, bool?> _icomEchoByRig = new Dictionary<string, bool?>(StringComparer.OrdinalIgnoreCase);

        private bool? IcomEchoesCommands(string rigType)
        {
            if (string.IsNullOrEmpty(rigType)) return null;
            if (_icomEchoByRig.TryGetValue(rigType, out bool? known)) return known;

            bool? echo = null;
            try
            {
                string dir = Contests.ContestRadioCommands.OmniRigRigsFolder();
                string path = dir == null ? null : System.IO.Path.Combine(dir, rigType + ".ini");
                if (path != null && System.IO.File.Exists(path))
                {
                    string section = null, cmd = null;
                    int? reply = null;
                    foreach (string rawLine in System.IO.File.ReadAllLines(path).Concat(new[] { "[end]" }))
                    {
                        string line = rawLine.Trim();
                        if (line.StartsWith("[", StringComparison.Ordinal))
                        {
                            // The section just finished: an order (pm...) with an Icom command and a reply length.
                            if (section != null && section.StartsWith("pm", StringComparison.OrdinalIgnoreCase)
                                && cmd != null && reply.HasValue)
                            {
                                int len = cmd.Length / 2;
                                if (reply.Value == len + 6) { echo = true; break; }
                                if (reply.Value == 6) { echo = false; break; }
                            }
                            section = line.Trim('[', ']');
                            cmd = null; reply = null;
                            continue;
                        }
                        if (line.StartsWith("Command=", StringComparison.OrdinalIgnoreCase))
                        {
                            string hex = line.Substring(8).Replace(".", "").Trim();
                            if (hex.StartsWith("FEFE", StringComparison.OrdinalIgnoreCase) && hex.Length % 2 == 0) cmd = hex;
                        }
                        else if (line.StartsWith("ReplyLength=", StringComparison.OrdinalIgnoreCase)
                                 && int.TryParse(line.Substring(12).Trim(), out int n))
                            reply = n;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            _icomEchoByRig[rigType] = echo;
            Log.Warn("Icom echo for " + rigType + " from its OmniRig file: " + (echo.HasValue ? (echo.Value ? "yes" : "no") : "unknown"));
            return echo;
        }

        private void RigLabel_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
            => OptionsMenuItemMenuItem_Click(null, null);

        private void GeneralSettingsControlControlInstance_OmniRigEngine_Changed()
        {
            if (Properties.Settings.Default.EnableOmniRigCAT)
            {
                StartOmniRig();
                options.GeneralSettingsControlControlInstance.Rig1 = Rig1;
                options.GeneralSettingsControlControlInstance.Rig2 = Rig2;
            }
            else
                StopOmniRig();

            SelectRig();
            ShowRigParams();
            UpdateVoiceMessageAvailabilityState();
        }

        /// <summary>
        /// Tools > Open OmniRig: shows OmniRig's OWN settings window, where the radio and its COM port
        /// are chosen. OmniRig raises its status and params events when the operator changes something
        /// there, and HolyLogger already listens to those, so the new radio takes effect straight away
        /// with nothing to restart.
        /// </summary>
        // The same door from the options page, which has just told him what the poll interval is.
        internal void OpenOmniRigSettings()
        {
            OpenOmniRigMenuItem_Click(null, null);
        }

        private void OpenOmniRigMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // The window belongs to the OmniRig engine, so there has to be one. If CAT has never been
            // started in this run, start it now - opening its settings is a reason to.
            if (OmniRigEngine == null) StartOmniRig();

            // StartOmniRig says why itself (wrong version, not installed) and says it once.
            if (OmniRigEngine == null) return;

            try
            {
                OmniRigEngine.DialogVisible = true;

                // HE HAS JUST BEEN IN THERE, so the poll interval may be a different number now -
                // whether he came here from our own advice or on his own. The one-a-session check is
                // armed again so the next time the radio reports in, what is read is what he has just
                // set. It says nothing at 500 or better, so a man who has just fixed it hears nothing.
                _pollIntervalChecked = false;
            }
            catch (Exception ex)
            {
                Log.Warn("OmniRig settings window could not be opened: " + ex.GetType().Name + ": " + ex.Message);
                HolyMessageBox.ShowWarning(
                    "OmniRig would not open its settings window." + Environment.NewLine + Environment.NewLine
                    + "Reason: " + ex.Message + Environment.NewLine + Environment.NewLine
                    + "Its own window can still be opened from the OmniRig icon in the Windows "
                    + "notification area, next to the clock.",
                    "Radio control (OmniRig)", this);
            }
        }

        private void OmnirigMenuItem_Click(object sender, RoutedEventArgs e)
        {
            string url = "http://www.dxatlas.com/OmniRig/";

            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception)
            {
                HolyMessageBox.Show("Please install 'Chrome' and try again.", "HolyLogger", HolyMsgType.Info, this);
            }
        }


        public string Rig1 { get; set; }
        public string Rig2 { get; set; }

        /// <summary>
        /// The omni rig engine
        /// </summary>
        OmniRig.OmniRigX OmniRigEngine;
        /// <summary>
        /// The rig
        /// </summary>
        OmniRig.RigX Rig;
        private bool _showRigParamsQueued;

        private void StartOmniRig()
        {
            try
            {
                if (OmniRigEngine != null)
                {
                    //MessageBox.Show("OmniRig Is running");
                }
                else
                {

                    OmniRigEngine = new OmniRig.OmniRigX();

                    // WE WANT OMNIRIG'S 1.x INTERFACE - 1.01 to 1.99 - because a 2.0 would very likely
                    // not be compatible with it.
                    //
                    // THE TEST USED TO BE "&&", which asks for a number that is at once below 0x101 and
                    // above 0x299. No number is, so the check never once fired and the message behind
                    // it was never shown, whatever was installed. It also carried on into GetRigTypes
                    // afterwards, having just set the engine to null.
                    int version = OmniRigEngine.InterfaceVersion;
                    if (version < 0x101 || version > 0x299)
                    {
                        OmniRigEngine = null;
                        Status = "Wrong version";
                        ReportOmniRigProblem(
                            "The OmniRig on this computer answers with interface version "
                            + (version >> 8) + "." + (version & 0xFF).ToString("00")
                            + ", and HolyLogger works with version 1.\n\n"
                            + "Radio control (CAT) will not work until a version 1 OmniRig is installed.");
                        return;
                    }

                    GetRigTypes();
                    SubscribeToEvents();
                    SelectRig();
                    ShowRigParams();
                }
            }
            catch (Exception e)
            {
                // SAID ONCE, NOT FORTY-FOUR TIMES. 4X6OE's log carried the same line 44 times in one
                // day - StartOmniRig runs at every start and every time the CAT setting is touched -
                // which buries everything else in the log. The first one is written in full; the ones
                // after it are counted, and only every twentieth says the fault is still there.
                string what = e.GetType().Name + ": " + e.Message;
                if (!string.Equals(what, _lastOmniRigFailure, StringComparison.Ordinal))
                {
                    _lastOmniRigFailure = what;
                    _omniRigFailureRepeats = 0;
                    Log.Warn("OmniRig could not be started: " + what);
                }
                else if (++_omniRigFailureRepeats % 20 == 0)
                {
                    Log.Warn("OmniRig still could not be started - the same fault, "
                             + _omniRigFailureRepeats + " more times.");
                }

                OmniRigEngine = null;
                Status = "Not installed";

                // AND THE OPERATOR IS TOLD.
                //
                // This used to fail in silence: the exception was swallowed, a small label read "Not
                // installed", and the radio simply never answered - with nothing on screen to say why.
                // His words: "if the program have problems with OmniRig, the program must tell it to
                // the user".
                //
                // Only reached when CAT is switched ON in Options, so an operator with no radio
                // interface is never shown it.
                ReportOmniRigProblem(OmniRigProblemText(e));
            }
        }

        // WHAT WENT WRONG, AND WHAT TO DO ABOUT IT - in the message itself, so the operator can put it
        // right without writing to anybody.
        //
        // The old text said "if it is not installed, install it" whatever had happened. 4X6OE read that
        // with OmniRig installed and working for his other logger, and it told him nothing: his real
        // fault was that OmniRig is set to run as administrator, and Windows will not let a program
        // that is not elevated start one that is. Windows says which it is in the error code; these two
        // are the ones that reach real operators.
        private static string OmniRigProblemText(Exception e)
        {
            const int RequiresElevation = unchecked((int)0x800702E4);
            const int ClassNotRegistered = unchecked((int)0x80040154);

            string head = "HolyLogger could not start OmniRig, so radio control (CAT) will not work.\n\n";
            string tail = "\n\nIf you do not use a radio interface, switch CAT off in "
                        + "Options > General and this will not come back.";

            int hr = e is System.Runtime.InteropServices.COMException com ? com.HResult : 0;

            if (hr == RequiresElevation)
                return head
                    + "OmniRig on this computer is set to run as administrator, and Windows does not "
                    + "let HolyLogger start it.\n\n"
                    + "To put it right:\n"
                    + "1. Find OmniRig.exe - usually in C:\\Program Files (x86)\\Afreet\\OmniRig\n"
                    + "2. Right-click it and choose Properties, then the Compatibility tab.\n"
                    + "3. Untick \"Run this program as an administrator\".\n"
                    + "4. If there is a \"Change settings for all users\" button, untick it there too.\n"
                    + "5. Restart the computer, then start HolyLogger."
                    + tail;

            if (hr == ClassNotRegistered)
                return head
                    + "Windows cannot find OmniRig on this computer.\n\n"
                    + "OmniRig is a separate free program that HolyLogger uses to talk to the radio, "
                    + "and HolyLogger works with OmniRig version 1. Install it, then start HolyLogger "
                    + "again."
                    + tail;

            return head
                + "Reason: " + e.Message + "\n\n"
                + "OmniRig is a separate free program that HolyLogger uses to talk to the radio. If it "
                + "is not installed, install it and start HolyLogger again."
                + tail;
        }

        // See the catch in StartOmniRig: the same fault is written to the log once, not every time.
        private string _lastOmniRigFailure;
        private int _omniRigFailureRepeats;

        // SAID ONCE IN A RUN. StartOmniRig is called again every time the CAT setting is touched, and a
        // message box that comes back on every visit to Options is a message box nobody reads.
        private bool _omniRigProblemReported;

        private void ReportOmniRigProblem(string message)
        {
            if (_omniRigProblemReported) return;
            _omniRigProblemReported = true;

            // NOT WHILE THE WINDOW IS STILL COMING UP. One caller is Window_Loaded, and a dialog there
            // stands in front of a window that has not finished appearing - the operator sees a warning
            // over a half-drawn program and cannot tell what it belongs to. At ApplicationIdle the log
            // is on screen and the message can be read for what it is.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { HolyMessageBox.ShowWarning(message, "Radio control (OmniRig)", this); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), DispatcherPriority.ApplicationIdle);
        }
        private void StopOmniRig()
        {
            // Detach only — do NOT kill OmniRig.exe. OmniRig is a shared automation server that other
            // apps (e.g. HolyCluster's CAT server) also use to control the same radio; killing the
            // process would yank the rig out from under them. Unsubscribing and releasing our COM
            // references lets go of OmniRig cleanly while leaving the process running for others; if
            // nothing else is using it, OmniRig shuts itself down on its own.
            UnsubscribeFromEvents();
            try
            {
                if (Rig != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(Rig);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            try
            {
                if (OmniRigEngine != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(OmniRigEngine);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            OmniRigEngine = null;
            Rig = null;
            UpdateStatus();
        }
        // -- HOW OFTEN OMNIRIG ASKS THE RADIO ------------------------------------------------------
        //
        // Everything this program knows about the radio arrives on OmniRig's poll: the frequency as the
        // knob is turned, the mode, the band, and whether it is transmitting. OmniRig asks every
        // "Poll int., ms" - five hundred by default - and at three thousand the frequency box crawls a
        // dial's turn behind the radio and the CW windows hold their text three seconds after the last
        // dit. Nothing this program does can make up for it.
        //
        // SAID ONCE, WITH THE WAY TO FIX IT. OmniRig owns the file and has it open, so we do not write
        // to it - the message opens OmniRig's own settings instead, where one number is changed. And it
        // can be switched off for good by a man who has his reasons.
        private const int RecommendedPollMs = 500;
        private bool _pollIntervalChecked;

        private void CheckOmniRigPollInterval()
        {
            if (_pollIntervalChecked) return;
            _pollIntervalChecked = true;

            try
            {
                if (Properties.Settings.Default.OmniRigPollNagOff) return;

                int pollMs = ReadOmniRigPollMs();
                if (pollMs <= RecommendedPollMs) return;

                Dispatcher.BeginInvoke(new Action(() => ShowPollIntervalAdvice(pollMs)),
                                       System.Windows.Threading.DispatcherPriority.Background);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Straight out of OmniRig's own settings file, for the rig this program is using. Returns 0 when
        // there is nothing to read - a fresh install, a file somewhere else - and then nothing is said.
        private int ReadOmniRigPollMs()
        {
            return ReadOmniRigPollMsFromFile(Properties.Settings.Default.SelectedOmniRig2);
        }

        // IT DOES NOT NEED OMNIRIG TO BE RUNNING. The number lives in OmniRig's settings file, which is
        // there whether the program is up or not - so the options page can show it with CAT switched
        // off, before a radio has ever been connected.
        internal static int ReadOmniRigPollMsFromFile(bool rig2)
        {
            try
            {
                string path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Afreet", "Products", "OmniRig", "OmniRig.ini");

                if (!System.IO.File.Exists(path)) return 0;

                string wanted = rig2 ? "[RIG2]" : "[RIG1]";
                bool inSection = false;

                foreach (string raw in System.IO.File.ReadAllLines(path))
                {
                    string line = (raw ?? string.Empty).Trim();
                    if (line.Length == 0) continue;

                    if (line.StartsWith("[", StringComparison.Ordinal))
                    {
                        inSection = string.Equals(line, wanted, StringComparison.OrdinalIgnoreCase);
                        continue;
                    }

                    if (!inSection) continue;
                    if (!line.StartsWith("PollMs", StringComparison.OrdinalIgnoreCase)) continue;

                    int at = line.IndexOf('=');
                    if (at < 0) return 0;

                    int ms;
                    return int.TryParse(line.Substring(at + 1).Trim(), out ms) ? ms : 0;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return 0;
        }

        // WHICH COM PORT OMNIRIG TALKS TO THE RADIO ON, out of the same file - "COM9", or null when it
        // cannot be read. The CW keying port must never be that one: see PortKeyer.
        internal static string ReadOmniRigCatPortFromFile(bool rig2)
        {
            try
            {
                string path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Afreet", "Products", "OmniRig", "OmniRig.ini");
                if (!System.IO.File.Exists(path)) return null;

                string wanted = rig2 ? "[RIG2]" : "[RIG1]";
                bool inSection = false;
                foreach (string raw in System.IO.File.ReadAllLines(path))
                {
                    string line = (raw ?? string.Empty).Trim();
                    if (line.StartsWith("[", StringComparison.Ordinal))
                    {
                        inSection = string.Equals(line, wanted, StringComparison.OrdinalIgnoreCase);
                        continue;
                    }
                    if (!inSection || !line.StartsWith("Port=", StringComparison.OrdinalIgnoreCase)) continue;

                    int number;
                    return int.TryParse(line.Substring(5).Trim(), out number) && number > 0 ? "COM" + number : null;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        private void ShowPollIntervalAdvice(int pollMs)
        {
            var said = new System.Text.StringBuilder();
            said.Append("OmniRig is asking your radio for its state every ").Append(pollMs)
                .Append(" milliseconds.").Append(Environment.NewLine).Append(Environment.NewLine);
            said.Append("Everything HolyLogger shows about the radio arrives on that: the frequency ")
                .Append("as you turn the dial, the mode, the band, and whether it is transmitting. ")
                .Append("At ").Append(pollMs).Append(" ms all of it is up to ")
                .Append((pollMs / 1000.0).ToString("0.#", CultureInfo.InvariantCulture))
                .Append(" seconds behind the radio.").Append(Environment.NewLine).Append(Environment.NewLine);
            said.Append("We recommend 500 ms or less. It is the \"Poll int., ms\" box in OmniRig's own ")
                .Append("settings.").Append(Environment.NewLine).Append(Environment.NewLine);
            said.Append("Faster than that is fine and makes the radio follow more closely - but not ")
                .Append("below 100 ms, which is as fast as OmniRig is meant to be driven and starts ")
                .Append("crowding out the commands we send the radio.");

            var choice = ShowThreeWay(said.ToString(), "OmniRig polling",
                                      "Open OmniRig", "Not now", "Do not show this again");

            if (choice == 2)
            {
                try
                {
                    Properties.Settings.Default.OmniRigPollNagOff = true;
                    Properties.Settings.Default.Save();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                return;
            }

            if (choice == 0) OpenOmniRigMenuItem_Click(null, null);
        }

        // Three buttons and no checkbox: a checkbox on a message somebody sees once is a thing to read
        // AND a thing to tick, where the three answers he might give are the three buttons themselves.
        private int ShowThreeWay(string message, string title, string first, string second, string third)
        {
            int answer = 1;

            var text = new TextBlock
            {
                Text = message,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 18)
            };
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            var stack = new StackPanel { Margin = new Thickness(16) };
            stack.Children.Add(text);
            stack.Children.Add(row);

            var dialog = new Window
            {
                Title = title,
                Width = 620,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Icon = Icon,
                Content = stack
            };
            dialog.SetResourceReference(BackgroundProperty, "WindowBg");

            string[] words = { first, second, third };
            for (int i = 0; i < words.Length; i++)
            {
                int mine = i;
                var button = new Button
                {
                    Content = words[i],
                    FontSize = 16,
                    Height = 32,
                    MinWidth = 110,
                    Padding = new Thickness(14, 0, 14, 0),
                    Margin = new Thickness(i == 0 ? 0 : 10, 0, 0, 0)
                };
                button.Click += (s, e) => { answer = mine; dialog.DialogResult = true; };
                row.Children.Add(button);
            }

            dialog.ShowDialog();
            return answer;
        }

        private void SelectRig()
        {
            ForgetWriteableParams();   // another rig, another set of writeable parameters
            UpdateRigLabel();
            if (OmniRigEngine == null) { UpdateFreqLed(); return; }
            if (Properties.Settings.Default.SelectedOmniRig1)
                Rig = OmniRigEngine.Rig1;
            else if (Properties.Settings.Default.SelectedOmniRig2)
                Rig = OmniRigEngine.Rig2;
            UpdateFreqLed();   // reflect the newly-selected rig (or blank if it isn't online)
            QueueContestRadioSetup();   // RIG1/RIG2 switched with the contest-radio-setup log open
        }

        //OmniRig ParamsChange events
        private void OmniRigEngine_ParamsChange(int RigNumber, int Params)
        {
            LogRigModeChange();
            QueueShowRigParams();
        }

        // The last raw mode value seen, so only CHANGES are logged - OmniRig raises ParamsChange for
        // every frequency tick, and logging each one would bury the mode changes we are looking for.
        private int _lastLoggedRigMode = -1;

        // Records exactly what OmniRig reports for the rig's mode, and what HolyLogger makes of it.
        //
        // OmniRig has only eight mode values (CW_U/CW_L, SSB_U/SSB_L, DIG_U/DIG_L, AM, FM) - there is
        // no "USB-D". Whether a rig's data sub-mode arrives as DIG_U or as plain SSB_U is decided by
        // that rig's .ini file in OmniRig, not here. This line settles which of the two it is, instead
        // of reasoning about what the rig "should" send.
        private void LogRigModeChange()
        {
            try
            {
                if (Rig == null) return;
                int raw = (int)Rig.Mode;
                if (raw == _lastLoggedRigMode) return;
                _lastLoggedRigMode = raw;

                string name;
                switch (raw)
                {
                    case PM_CW_U:  name = "PM_CW_U";  break;
                    case PM_CW_L:  name = "PM_CW_L";  break;
                    case PM_SSB_U: name = "PM_SSB_U"; break;
                    case PM_SSB_L: name = "PM_SSB_L"; break;
                    case PM_DIG_U: name = "PM_DIG_U"; break;
                    case PM_DIG_L: name = "PM_DIG_L"; break;
                    case PM_AM:    name = "PM_AM";    break;
                    case PM_FM:    name = "PM_FM";    break;
                    default:       name = "(unknown)"; break;
                }

                Log.Warn($"OmniRig mode: {name} (0x{raw:X8}) -> HolyLogger shows \"{GetNormalizedRigMode()}\"");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        //OmniRig StatusChange events
        private void OmniRigEngine_StatusChange(int RigNumber)
        {
            ForgetWriteableParams();   // a rig that just came online may answer differently
            QueueShowRigParams();

            // The first time a radio actually answers is the moment to look at how often OmniRig is
            // asking it - see CheckOmniRigPollInterval. Once a session, and nothing is said at 500.
            if (IsCatLive()) CheckOmniRigPollInterval();

            // A radio that comes on CAT after the contest-radio-setup log was opened is set up now.
            QueueContestRadioSetup();
        }

        private void QueueShowRigParams()
        {
            if (_showRigParamsQueued)
            {
                return;
            }

            _showRigParamsQueued = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _showRigParamsQueued = false;
                ShowRigParams();
            }), DispatcherPriority.Background);
        }

        // The Mode combo is frozen while the radio is driving it, and only then — otherwise the operator
        // must be able to set the mode by hand.
        //
        // The three conditions below are exactly the ones ShowRigParams itself checks before it writes
        // CB_Mode.Text: online, not Manual, not editing an existing QSO. It used to lock on "online"
        // alone, which froze the box in the two cases where the rig is online but deliberately ignored -
        // a QSO typed in Manual mode, and a QSO being edited - so neither the radio nor the operator was
        // setting the mode and it simply could not be changed.
        //
        // Called from ShowRigParams (rig events, Manual/CAT switches) and from UpdateState (entering and
        // leaving edit), so it never waits for the next rig poll to catch up.
        private void UpdateModeComboLock()
        {
            if (CB_Mode == null) return;

            bool rigOnline = OmniRigEngine != null && Rig != null
                             && Rig.Status == OmniRig.RigStatusX.ST_ONLINE
                             && Properties.Settings.Default.EnableOmniRigCAT;

            bool rigDrivesMode = rigOnline
                                 && !Properties.Settings.Default.isManualMode
                                 && state != State.Edit;

            CB_Mode.IsHitTestVisible = !rigDrivesMode;
        }

        // ── "The panel shows the radio, the main window does not" ────────────────────────────────────
        // Reported from another station, with a photograph: the Radio Control Panel on 14030.000 while
        // the main window's box held a different frequency entirely, in CAT mode. Both are written from
        // the same reading, a few lines apart, so a picture cannot say which of the three gates below
        // stopped the second one - and only that station can reproduce it.
        //
        // So the program says it itself. One line whenever the ANSWER CHANGES (not on every report from
        // OmniRig, which arrives constantly): the mode, whether CAT is enabled, what OmniRig says about
        // the rig, what the form is doing, what the radio reads, and what the box holds. The next
        // occurrence names its own cause instead of being read off a screenshot.
        private string _lastRigDecision;

        private void LogRigDecision(bool rigOnline)
        {
            try
            {
                string status = Rig == null ? "no rig object" : Rig.Status.ToString();
                string rigFreq = "n/a";
                if (rigOnline)
                {
                    try { rigFreq = ((double)Rig.GetRxFrequency() / 1000000.0).ToString("###0.000000", CultureInfo.InvariantCulture); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); rigFreq = "read failed"; }
                }

                string outcome = !rigOnline ? "BOX NOT UPDATED (no live rig)"
                               : Properties.Settings.Default.isManualMode ? "BOX NOT UPDATED (Manual mode)"
                               : state == State.Edit ? "BOX NOT UPDATED (editing a QSO)"
                               : "box updated from the radio";

                string line = "RIG  " + outcome
                            + " | manual=" + Properties.Settings.Default.isManualMode
                            + " | CAT enabled=" + Properties.Settings.Default.EnableOmniRigCAT
                            + " | OmniRig=" + status
                            + " | form=" + state
                            + " | radio=" + rigFreq
                            + " | box=" + (TB_Frequency != null ? (TB_Frequency.Text ?? string.Empty).Trim() : "(none)")
                            + " | band=" + (TB_Band != null ? (TB_Band.Text ?? string.Empty).Trim() : "(none)");

                if (line == _lastRigDecision) return;   // nothing changed -> nothing to say
                _lastRigDecision = line;
                Log.Warn(line);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ShowRigParams()
        {
            ShowRigStatus();

            // The CW decoder window: while the radio transmits, the sound is our own (see
            // CwDecodeWindow.RadioTransmitting). A rig whose OmniRig .ini does not read the PTT counts as receiving.
            try { CwDecodeWindow.RadioTransmitting = Rig != null && OmniRigEngine != null && Rig.Status == OmniRig.RigStatusX.ST_ONLINE && Rig.Tx == (OmniRig.RigParamX)PM_TX; }
            catch (Exception swallowed) { Log.Swallow(swallowed); CwDecodeWindow.RadioTransmitting = false; }

            // Before any of the early returns below: the panel must follow the radio even in manual
            // mode or while a QSO is being edited, when the logger's own fields deliberately do not.
            UpdateRadioPanel();
            FollowRadioModeForRtty();

            bool rigOnline = OmniRigEngine != null && Rig != null
                             && Rig.Status == OmniRig.RigStatusX.ST_ONLINE
                             && Properties.Settings.Default.EnableOmniRigCAT;

            LogRigDecision(rigOnline);

            UpdateModeComboLock();

            if (!rigOnline)
            {
                ClearVoiceMessageState();
                // THE ROW IS DIMMED HERE, on the event, rather than by a timer noticing half a second
                // later. This is the path taken when the radio goes away - switched off, cable pulled,
                // OmniRig stopped - and it is exactly the moment the send buttons stop being usable.
                UpdateVoiceMessageAvailabilityState();
                UpdateFreqLed();   // no live rig -> blank the LED instead of showing a stale value
                return;
            }

            if (Properties.Settings.Default.isManualMode || state == State.Edit)
            {
                // Still worth refreshing: the radio IS online, and that alone can change whether the
                // buttons may be used, even when this method goes no further.
                UpdateVoiceMessageAvailabilityState();
                return;
            }
            try
            {
                this.Dispatcher.Invoke(() =>
                {
                    double radioRX = (double)Rig.GetRxFrequency() / 1000000;
                    double radioTX = (double)Rig.GetTxFrequency() / 1000000;
                    if (radioRX > 0) lastRealRigKhz = radioRX * 1000.0;

                    // THE SATELLITE SHIFT, ADDED WHILE SATELLITE MODE IS ON. It is the transverter's
                    // offset, not a decoration: the radio sits on a 70cm IF and the transverter puts the
                    // signal out on 2400 MHz, so 432.200 on the dial IS 2400.200 on the air - which is
                    // what belongs in the log. Hence the shipped 1968 (2400 - 432), and hence 308 QSOs
                    // in this operator's log sitting correctly at 2400.x on 13CM.
                    //
                    // Removed on 2026-09-17 after a demonstration showed a radio on 7.036 MHz lighting
                    // the LED as 1975036.000 kHz with the Band box on 160M, and put back on 2026-09-18
                    // when the log showed what the shift is for. The demo fault was not the shift: it
                    // was satellite mode left on while working HF, with nothing on screen saying so.
                    // Three QSOs in 105,855 were logged that way (2019-12-30 and 2020-04-05). The dish
                    // beside the UTC clock - UpdateSatelliteModeIcon - is the answer to that, not
                    // taking the shift away from the operators who use it.
                    if (Properties.Settings.Default.IsSatelliteMode)
                        radioRX += Properties.Settings.Default.SatelliteShift;

                    // OmniRig can fire StatusChange before it has polled the rig's frequency
                    // register; GetRxFrequency returns 0 in that window. Skip the update so
                    // the LED keeps showing the previous known frequency instead of blank dashes.
                    // The immediately following ParamsChange will carry the real value.
                    if (radioRX > 0)
                    {
                        // INVARIANT, LIKE EVERY OTHER FREQUENCY THE PROGRAM WRITES. Left to the machine's
                        // own regional settings, this one line wrote "14,030000" on a Windows set to a
                        // comma country - and the band lookup reads a comma as a thousands mark, so the
                        // radio on 14.030 became fourteen million and the wrong band was logged. The
                        // string also goes into the settings file, where the same dot is expected back.
                        RX = radioRX.ToString("###0.000000", CultureInfo.InvariantCulture);
                        TX = radioTX.ToString("###0.000000", CultureInfo.InvariantCulture);
                        TB_Frequency.Text = RX;
                        Properties.Settings.Default.Frequency = RX;
                    }

                    // RTTY WHILE THE RTTY DECODER IS OPEN (his rule, 2026-10-23): with AFSK the radio is on SSB,
                    // but nobody makes an SSB contact with the RTTY window open - so the mode box, and with it
                    // the log and the 599 report, says RTTY.
                    CB_Mode.Text = rttyDecodeWindow != null ? "RTTY" : GetNormalizedRigMode();
                    UpdateVoiceMessageState();
                    UpdateVoiceMessageAvailabilityState();
                    // Always refresh the LED — WPF skips no-op binding updates so TextChanged
                    // may not fire when the frequency value didn't change.
                    UpdateFreqLed();
                });
            }
            catch (Exception e)
            {
                System.Windows.Forms.MessageBox.Show("Error: " + e.Message);
            }

        }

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

        private void FreqLed_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            // NOT HANDLED UNTIL THERE IS SOMETHING TO DO. Marking the event handled first meant that in
            // Manual mode, or with CAT off, the wheel was swallowed here and never reached whatever it
            // would otherwise have scrolled - the wheel simply stopped working on the window.
            //
            // MANUAL MODE IS NOT A REASON TO REFUSE. It says the LOG takes its frequency from the
            // operator rather than from the radio - it does not say the radio is unreachable, and the
            // Radio Control Panel has always tuned in manual mode. Refusing here made the wheel work in
            // one window and not the other, for no reason the operator could see.
            if (!Properties.Settings.Default.EnableOmniRigCAT) return;
            if (OmniRigEngine == null || Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;

            double khz;
            try { khz = (double)Rig.GetRxFrequency() / 1000.0; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return; }

            // Inside the band and no further: the edges of whatever band the radio is in now.
            var band = RadioPanelPresets.BandFor(khz);
            double lowKhz = band != null ? band.LowKhz : 0;
            double highKhz = band != null ? band.HighKhz : 0;

            _ledZoneX = e.GetPosition(FreqLedLive).X;

            double? target = _ledWheel.Next(khz, e.Delta,
                                            LedStepUnderPointer(_ledZoneX.Value), lowKhz, highKhz);
            if (target == null) return;

            e.Handled = true;   // the radio is being tuned: the wheel belongs to us for this notch
            QueueWheelTune(target.Value);
        }

        // In manual mode (and whenever CAT is off) the LED is hidden and this white box stands in its
        // place. The wheel works on it too, but it moves only the number the operator is going to log -
        // never the radio. Its base is what the BOX says, not what the radio says: in manual mode the
        // box is the one the operator is working with, and the two need not agree.
        private readonly FrequencyWheel _noCatWheel = new FrequencyWheel();

        private void FreqNoCat_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (TB_FreqNoCat == null) return;

            string typed = (TB_FreqNoCat.Text ?? string.Empty).Trim();
            if (!double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out double khz) || khz <= 0)
                return;   // an empty or half-typed box has no frequency to step from

            var band = RadioPanelPresets.BandFor(khz);
            double lowKhz = band != null ? band.LowKhz : 0;
            double highKhz = band != null ? band.HighKhz : 0;

            int dot = typed.IndexOf('.');
            double step = 1.0;
            if (dot >= 0)
            {
                try
                {
                    Rect dotRect = TB_FreqNoCat.GetRectFromCharacterIndex(dot);
                    if (e.GetPosition(TB_FreqNoCat).X > dotRect.Right) step = 0.1;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            double? target = _noCatWheel.Next(khz, e.Delta, step, lowKhz, highKhz);
            if (target == null) return;

            e.Handled = true;

            TB_FreqNoCat.Text = target.Value.ToString("0.000", CultureInfo.InvariantCulture);
            CommitFreqNoCat();   // the logged frequency and the Band box follow the number

            // The digits just moved under the pointer; the band moves with them.
            _noCatZoneX = e.GetPosition(TB_FreqNoCat).X;
            ShowNoCatWheelZone();

            // NEVER THE RADIO. This box is on screen in Manual mode or with CAT off, and Manual means
            // the operator's number and the radio go their own ways: the radio's knob does not move
            // this box, so this box does not move the radio either. It used to tune the radio as well
            // when one was connected; he ruled that out (2026-11-26).
        }

        /// <summary>
        /// Where the number stands on the LED: the x it starts at, the x of the decimal point's right
        /// edge, and the x it ends at. False when there is no point on show and so nothing to divide.
        ///
        /// The LED is right-aligned inside a fixed width, so where the point sits on screen depends on
        /// how many digits the frequency has. The text is measured as it is actually drawn - same font,
        /// same size, same screen - rather than guessed at from character counts, which a seven-segment
        /// font with its narrow dot would get wrong.
        /// </summary>
        private bool LedTextBounds(out double start, out double split, out double end)
        {
            start = split = end = 0;

            if (FreqLedLive == null) return false;

            // Read from the runs themselves: the display is built of Inlines, and TextBlock.Text does
            // not reliably give their text back (measured empty in a test window, 2026-10-01).
            string text = string.Concat(LedRuns(FreqLedLive.Inlines).Select(r => r.Text));
            // The LAST point: the display reads MHz.kHz.Hz, and the wheel divides at kHz/Hz.
            int dot = text.LastIndexOf('.');
            if (dot < 0) return false;

            double dpi = VisualTreeHelper.GetDpi(FreqLedLive).PixelsPerDip;
            var typeface = new Typeface(FreqLedLive.FontFamily, FreqLedLive.FontStyle,
                                        FreqLedLive.FontWeight, FreqLedLive.FontStretch);

            double whole = Measure(text, typeface, dpi);
            // The space after the point goes with it, as it does in the kHz run PaintLedDigits colours.
            int cut = dot + 1;
            while (cut < text.Length && text[cut] == ' ') cut++;
            double uptoDot = Measure(text.Substring(0, cut), typeface, dpi);

            // Right-aligned: the text ends at the right edge, so it begins that far back from it.
            start = FreqLedLive.ActualWidth - whole;
            split = start + uptoDot;
            end = start + whole;
            return true;
        }

        /// <summary>
        /// Which digits the pointer is over on the LED: 1 kHz to the left of the decimal point, 0.1 kHz
        /// to the right of it - the display is read the way the radio's own dial is, the digit you are
        /// pointing at being the one that moves.
        /// </summary>
        private double LedStepUnderPointer(double x)
        {
            try
            {
                double start, split, end;
                if (!LedTextBounds(out start, out split, out end)) return 1.0;

                return x > split ? 0.1 : 1.0;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return 1.0;
        }

        // Every Run on the LED in order, through the Spans LedSpan wraps them in.
        private static IEnumerable<System.Windows.Documents.Run> LedRuns(System.Windows.Documents.InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is System.Windows.Documents.Run run) yield return run;
                else if (inline is System.Windows.Documents.Span span)
                    foreach (var inner in LedRuns(span.Inlines)) yield return inner;
            }
        }

        private double Measure(string text, Typeface typeface, double pixelsPerDip)
        {
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                       typeface, FreqLedLive.FontSize, System.Windows.Media.Brushes.Black,
                                       pixelsPerDip);
            // Spaces are drawn at half size on the LED (MainWindow.LedSpan), so measured that way too.
            for (int i = 0; i < text.Length; i++)
                if (text[i] == ' ') ft.SetFontSize(FreqLedLive.FontSize / 2, i, 1);
            return ft.WidthIncludingTrailingWhitespace;
        }

        // -- WHICH HALF THE WHEEL WOULD MOVE -------------------------------------
        //
        // The step depends on which side of the decimal point the pointer is, and nothing said so: the
        // operator had to roll the wheel to find out which half he was on. So the half under the
        // pointer wears a band of the EditFieldBg yellow while the mouse is over the number - here on
        // the LED, on the white box that stands in its place in manual mode, and on the Radio Control
        // Panel's box, all three reading the same rule.

        // Where the pointer was last seen, in the coordinates of the number it is over, or null when
        // the mouse is not over it. Kept because the digits move under a still mouse: a reading comes
        // in from the radio, the right-aligned text grows or shrinks a digit, and the band has to be
        // redrawn over what is now standing there.
        private double? _ledZoneX;
        private double? _noCatZoneX;

        private void FreqLed_MouseMove(object sender, MouseEventArgs e)
        {
            _ledZoneX = e.GetPosition(FreqLedLive).X;
            ShowLedWheelZone();
        }

        private void FreqLed_MouseLeave(object sender, MouseEventArgs e)
        {
            _ledZoneX = null;
            ShowLedWheelZone();
        }

        private void FreqNoCat_MouseMove(object sender, MouseEventArgs e)
        {
            _noCatZoneX = e.GetPosition(TB_FreqNoCat).X;
            ShowNoCatWheelZone();
        }

        private void FreqNoCat_MouseLeave(object sender, MouseEventArgs e)
        {
            _noCatZoneX = null;
            ShowNoCatWheelZone();
        }

        /// <summary>Repaints both bands after the number - or the state of the radio - changed.</summary>
        internal void RefreshFreqZoneMarks()
        {
            ShowLedWheelZone();
            ShowNoCatWheelZone();
        }

        /// <summary>
        /// The band on the LED. It shows only when a notch would actually do something: CAT on, the
        /// rig online, the LED itself on show and the inline editor closed - the very conditions
        /// FreqLed_PreviewMouseWheel tunes under.
        /// </summary>
        private void ShowLedWheelZone()
        {
            if (FreqLedZoneMark == null) return;

            try
            {
                bool wheelTunes = _ledZoneX != null
                                  && FreqLedBezel != null && FreqLedBezel.Visibility == Visibility.Visible
                                  && Properties.Settings.Default.EnableOmniRigCAT
                                  && OmniRigEngine != null && Rig != null
                                  && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;

                double start, split, end;
                if (!wheelTunes || !LedTextBounds(out start, out split, out end))
                {
                    HideLedZone();
                    return;
                }

                bool fraction = _ledZoneX.Value > split;
                double left = fraction ? split : start;
                double right = fraction ? end : split;

                if (right - left <= 0)
                {
                    HideLedZone();
                    return;
                }

                FreqLedZoneMark.Margin = new Thickness(left, 0, 0, 0);
                FreqLedZoneMark.Width = right - left;
                FreqLedZoneMark.Visibility = Visibility.Visible;
                PaintLedDigits(fraction);   // the digits now standing on the band go black
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                HideLedZone();
            }
        }

        /// <summary>The band goes out and the digits go back to their own colours.</summary>
        private void HideLedZone()
        {
            FreqLedZoneMark.Visibility = Visibility.Collapsed;
            PaintLedDigits(null);
        }

        /// <summary>
        /// The digits standing on the yellow band go black - amber and soft white are both unreadable
        /// on it. Which half turns needs no measuring: the display is built as two runs divided at the
        /// decimal point, the very line the band is drawn on. Null puts both back to their own colour.
        /// </summary>
        private void PaintLedDigits(bool? fraction)
        {
            if (FreqLedLive == null) return;

            try
            {
                // Spans since the half-size spaces (LedSpan); the digits inside take the span's colour.
                var runs = FreqLedLive.Inlines.OfType<System.Windows.Documents.Span>().ToList();
                if (runs.Count == 0) return;

                // The kHz run first, the Hz run second - the blank display ("-------.---") has only
                // the one, and then there is nothing to divide.
                runs[0].Foreground = fraction == false ? LedOverBandBrush : LedAmberBrush;
                if (runs.Count > 1)
                    runs[1].Foreground = fraction == true ? LedOverBandBrush : LedWhiteBrush;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>
        /// The band on the white box that stands in the LED's place in manual mode, and whenever CAT
        /// is off. Its wheel steps by what the BOX says, so an empty or half-typed box marks nothing:
        /// there is no number there to step from.
        /// </summary>
        private void ShowNoCatWheelZone()
        {
            if (FreqNoCatZoneMark == null) return;

            try
            {
                if (_noCatZoneX == null || TB_FreqNoCat == null
                    || FreqNoCatBezel == null || FreqNoCatBezel.Visibility != Visibility.Visible)
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                string text = TB_FreqNoCat.Text ?? string.Empty;
                if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                                     out double khz) || khz <= 0)
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                // The text may have been set a moment ago, in this same call stack: without this the
                // character rectangles are still the ones of the frequency before last.
                TB_FreqNoCat.UpdateLayout();

                Rect first = TB_FreqNoCat.GetRectFromCharacterIndex(0);
                Rect last = TB_FreqNoCat.GetRectFromCharacterIndex(text.Length - 1, true);
                if (first.IsEmpty || last.IsEmpty)
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                // No point typed means one step for the whole box, so the whole number lights rather
                // than half of a division that is not there.
                int dot = text.IndexOf('.');
                double? split = dot < 0 ? (double?)null : TB_FreqNoCat.GetRectFromCharacterIndex(dot).Right;
                bool fraction = split != null && _noCatZoneX.Value > split.Value;

                double left = fraction ? split.Value : first.Left;
                double right = split == null ? last.Right : (fraction ? last.Right : split.Value);

                if (right - left <= 0)
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                FreqNoCatZoneMark.Margin = new Thickness(left, 0, 0, 0);
                FreqNoCatZoneMark.Width = right - left;
                FreqNoCatZoneMark.Visibility = Visibility.Visible;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
            }
        }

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
            bool online = Properties.Settings.Default.EnableOmniRigCAT
                          && OmniRigEngine != null && Rig != null
                          && Rig.Status == OmniRig.RigStatusX.ST_ONLINE
                          && !Properties.Settings.Default.isManualMode;

            double khz = 0;
            string mode = null;
            string ssbSide = null;   // "U" / "L": which sideband the radio's SSB is on, for the SSB button
            bool? transmitting = null;
            bool canSplit = false;
            bool? splitOn = null;
            double splitOffsetKhz = 0;

            if (online)
            {
                try
                {
                    // The radio's real frequency, with no satellite shift applied: the shift belongs to
                    // what is logged, not to which band the radio is actually sitting on.
                    khz = (double)Rig.GetRxFrequency() / 1000.0;
                    if (khz > 0) lastRealRigKhz = khz;
                    else khz = lastRealRigKhz;   // not polled yet: keep the last real reading
                    mode = GetNormalizedRigMode();
                    var rigMode = Rig.Mode;
                    if (rigMode == (OmniRig.RigParamX)PM_SSB_U) ssbSide = "U";
                    else if (rigMode == (OmniRig.RigParamX)PM_SSB_L) ssbSide = "L";

                    // GetNormalizedRigMode collapses both of OmniRig's digital slots into "DIGI" -
                    // right for the main GUI's Mode box, which has no RTTY entry of its own, but wrong
                    // for the Radio Control Panel's RTTY button: RTTY presses PM_DIG_L specifically
                    // (see MapClusterModeToRigMode), so a radio actually sitting on that slot should
                    // light RTTY there, not leave every mode button dark because none of them says
                    // "DIGI". PM_DIG_U (FT8/data) is left alone and still reports as "DIGI".
                    if (string.Equals(mode, "DIGI", StringComparison.OrdinalIgnoreCase)
                        && Rig.Mode == (OmniRig.RigParamX)PM_DIG_L)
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
                        if (splitOn == true)
                            // While split is being switched on the radio passes through 0 and its own +5 on the
                            // way (A=B, then its own offset); the box shows what was asked for, not that.
                            splitOffsetKhz = _splitWantedKhz ?? (((double)Rig.GetTxFrequency() - (double)Rig.GetRxFrequency()) / 1000.0);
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
                            double sel = khz;
                            double oth = khz + splitOffsetKhz;
                            double leave = Math.Max(1,
                                string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase)
                                    ? Properties.Settings.Default.SplitCwLeaveKhz
                                    : Properties.Settings.Default.SplitLeaveKhz);
                            if (_splitAnchorKhz == null)
                            {
                                _splitAnchorKhz = sel;
                                _splitVfoAIsSelected = true;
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
                                    _splitAnchorKhz = null;
                                    _splitLeaveSince = null;
                                    TurnSplitOffIfOn();
                                    splitOn = false;
                                    splitOffsetKhz = SplitOffsetIfSwitchedOn(mode);
                                }
                            }
                            else _splitLeaveSince = null;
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
            try { radioPanel.ShowRigState(online, khz, mode, transmitting); radioPanel.ShowSplit(online, canSplit, splitOn, splitOffsetKhz); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ---- split: the radio's other VFO ----------------------------------------------------------
        //
        // Split is switched with PM_SPLITON / PM_SPLITOFF and the transmit frequency is simply the
        // radio's other VFO, written through FreqA / FreqB. SetSplitMode is not used: what it does to the
        // VFOs differs from radio to radio.

        internal bool RigCanSplit()
        {
            try
            {
                if (Rig == null) return false;
                if (_writeableParamsCache < 0) _writeableParamsCache = (int)Rig.WriteableParams;
                int c = _writeableParamsCache;
                return (c & PM_SPLITON) != 0 && (c & PM_SPLITOFF) != 0 && (c & PM_FREQA) != 0 && (c & PM_FREQB) != 0;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
                return false;
            }
        }

        // The VFO that is NOT the main one: A unless the radio is listening on B alone.
        private bool OtherVfoIsA(long rxHz)
        {
            long a = Rig.FreqA, b = Rig.FreqB;
            return rxHz == b && rxHz != a;
        }

        // What the box shows (in grey) while split is off: the From value of the mode in use (CW has its
        // own), which is exactly where switching split on will put the other VFO.
        private double SplitOffsetIfSwitchedOn(string mode)
        {
            bool cw = string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase);
            int from = Math.Max(1, cw ? Properties.Settings.Default.SplitCwRangeFromKhz : Properties.Settings.Default.SplitRangeFromKhz);
            return from;
        }

        /// <summary>Switch split on or off. Switching on first moves the other VFO into the From..To window, so it never starts on a leftover frequency far away.</summary>
        internal void ToggleRadioSplit(int fromKhz, int toKhz)
        {
            try
            {
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;

                if (Rig.Split == (OmniRig.RigParamX)PM_SPLITON)
                {
                    Rig.Split = (OmniRig.RigParamX)PM_SPLITOFF;
                }
                else
                {
                    long rx = Rig.GetRxFrequency();
                    if (rx <= 0) return;
                    bool otherIsA = OtherVfoIsA(rx);
                    // Always starts at the From value: a leftover frequency on the other VFO (say +5
                    // from an earlier SSB split) is no guide for this one.
                    double offKhz = fromKhz;

                    // The other VFO must be in the SAME MODE as the main one, and the radio's mode
                    // commands only touch the VFO that is selected - writing its frequency leaves its old
                    // mode as it was. "A=B" (pmVfoEqual) copies the main VFO to the other one, mode
                    // included, so it goes first; the frequency is written after it.
                    if ((_writeableParamsCache & PM_VFOEQUAL) != 0)
                        Rig.Vfo = (OmniRig.RigParamX)PM_VFOEQUAL;

                    int hz = (int)Math.Round(rx + offKhz * 1000.0);

                    // THE RADIO MUST NOT HAVE THE LAST WORD (his observation: the radio went to +1 and
                    // at once to +5 - it put the other VFO back to a frequency of its own). So split goes on
                    // first, the frequency is written after it, and then the radio is asked what it
                    // really holds; if it is not the wanted offset the frequency is written again.
                    Rig.Split = (OmniRig.RigParamX)PM_SPLITON;
                    // The log showed the radio's other VFO coming back to its OLD frequency about a
                    // second after split went on, whatever was written in that first second (the IC-7610
                    // has Main and Sub bands, not A and B, and brings the Sub band up when split starts).
                    // So the frequency is written once that has settled, and checked again after it.
                    EnforceSplitOffset(offKhz, 0);
                }
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }

        // Looks again after the radio has had time to settle and, if the transmit VFO is not where it
        // was told to go, writes it again - up to three times.
        private bool _splitVfoAIsSelected = true;   // which slot (selected / other) VFO A is in now
        private double _splitPrevSel, _splitPrevOth;
        private DateTime? _splitLeaveSince;
        private double? _splitAnchorKhz;   // the main frequency when split was seen to start
        private double? _splitWantedKhz;   // set from the press of SPLIT until the radio has settled on it

        private void EnforceSplitOffset(double wantedKhz, int attempt)
        {
            _splitWantedKhz = wantedKhz;
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1200) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                bool again = false;
                try
                {
                    if (Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;
                    if (Rig.Split != (OmniRig.RigParamX)PM_SPLITON) return;   // he switched it off meanwhile
                    long rx = Rig.GetRxFrequency();
                    double now = ((double)Rig.GetTxFrequency() - rx) / 1000.0;
                    if (attempt > 0 && Math.Abs(now - wantedKhz) < 0.05) return;
                    if (attempt >= 4) return;
                    int hz = (int)Math.Round(rx + wantedKhz * 1000.0);
                    if (OtherVfoIsA(rx)) Rig.FreqA = hz; else Rig.FreqB = hz;
                    again = true;
                    EnforceSplitOffset(wantedKhz, attempt + 1);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally
                {
                    if (!again)
                    {
                        _splitWantedKhz = null;
                        UpdateRadioPanel();
                    }
                }
            };
            timer.Start();
        }

        /// <summary>Switch split off if it is on; does nothing otherwise.</summary>
        internal void TurnSplitOffIfOn()
        {
            try
            {
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;
                if (Rig.Split == (OmniRig.RigParamX)PM_SPLITON) Rig.Split = (OmniRig.RigParamX)PM_SPLITOFF;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }

        /// <summary>Put the transmit VFO this many kHz above the main frequency.</summary>
        internal void SetSplitOffsetKhz(double offsetKhz)
        {
            try
            {
                if (!RigCanSplit() || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;
                long rx = Rig.GetRxFrequency();
                if (rx <= 0) return;
                int hz = (int)Math.Round(rx + offsetKhz * 1000.0);
                if (OtherVfoIsA(rx)) Rig.FreqA = hz; else Rig.FreqB = hz;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;
            }
        }

        // ---- the wheel's own way to the radio ------------------------------------------------
        //
        // WHY THE WHEEL DOES NOT GO THROUGH TuneRadioToKhz. That path is written for a jump to a spot:
        // it reads the rig's mode, WRITES the mode, writes the frequency, and then polls GetRxFrequency
        // up to eight times over a second to make sure the radio arrived. Perfectly right for one press
        // of a band button - and ruinous ten times a second, which is what a spun wheel asks for. A ten
        // notch spin cost ten mode writes, ten frequency writes and up to eighty readback polls, and the
        // radio ended up chasing a queue of commands long after the wheel had stopped.
        //
        // This path carries one thing to the radio: the newest frequency. No mode is written (the wheel
        // never changes the mode), nothing is polled back (OmniRig reports the new frequency on its own
        // ParamsChange, which is what draws the LED anyway), and while the wheel is being spun at most
        // one command goes out every 50 ms - always the LATEST target, never a backlog of stale ones.

        private DispatcherTimer _wheelSendTimer;
        private double _wheelPendingKhz;
        private DateTime _wheelSentAtUtc;

        // Rig.WriteableParams over COM, asked once per rig rather than once per notch. Cleared whenever
        // the rig or its status changes, which is the only time the answer can differ.
        private int _writeableParamsCache = -1;

        internal void ForgetWriteableParams()
        {
            _writeableParamsCache = -1;
        }

        /// <summary>
        /// A wheel notch's worth of tuning: kept until the next send slot, so a fast spin costs one
        /// command per 50 ms instead of one per notch.
        /// </summary>
        internal void QueueWheelTune(double khz)
        {
            if (khz <= 0) return;

            _wheelPendingKhz = khz;

            double sinceLast = (DateTime.UtcNow - _wheelSentAtUtc).TotalMilliseconds;
            if (sinceLast >= 50)
            {
                SendWheelTune();
                return;
            }

            if (_wheelSendTimer == null)
            {
                _wheelSendTimer = new DispatcherTimer(DispatcherPriority.Send)
                {
                    Interval = TimeSpan.FromMilliseconds(50)
                };
                _wheelSendTimer.Tick += (s, e) =>
                {
                    _wheelSendTimer.Stop();
                    SendWheelTune();
                };
            }

            if (!_wheelSendTimer.IsEnabled) _wheelSendTimer.Start();
        }

        private void SendWheelTune()
        {
            double khz = _wheelPendingKhz;
            _wheelPendingKhz = 0;
            if (khz <= 0) return;

            if (!Properties.Settings.Default.EnableOmniRigCAT || Rig == null
                || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                return;
            }

            _wheelSentAtUtc = DateTime.UtcNow;
            int frequencyHz = (int)Math.Round(khz * 1000.0);

            try
            {
                if (_writeableParamsCache < 0) _writeableParamsCache = (int)Rig.WriteableParams;

                if ((_writeableParamsCache & PM_FREQ) != 0) Rig.Freq = frequencyHz;
                else if ((_writeableParamsCache & PM_FREQA) != 0) Rig.FreqA = frequencyHz;
                else return;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;   // ask again next time; the rig may have gone
                return;
            }

            // The LED moves NOW, not when the radio gets round to answering. OmniRig polls the rig on
            // its own interval - half a second on many .ini files - and a display that only caught up
            // then made the wheel feel broken. ShowRigParams overwrites this with the radio's own word
            // as soon as it arrives, so nothing here can survive being wrong.
            try
            {
                TB_Frequency.Text = (frequencyHz / 1000000.0).ToString("###0.000000", CultureInfo.InvariantCulture);
                UpdateFreqLed();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>
        /// The one way the panel and the LED move the radio: a frequency in kHz, and the mode it
        /// should be in - or null for "leave the mode alone", which is what the wheel asks for.
        /// </summary>
        internal async void TuneRadioToKhz(double khz, string mode, string widthColumn = null)
        {
            if (khz <= 0) return;

            if (!Properties.Settings.Default.EnableOmniRigCAT || Rig == null
                || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                UpdateRadioPanel();   // the panel says so itself; no dialog to dismiss
                return;
            }

            int frequencyHz = (int)Math.Round(khz * 1000.0);
            string wanted = string.IsNullOrWhiteSpace(mode)
                ? (GetNormalizedRigMode() ?? "SSB")
                : mode.Trim().ToUpperInvariant();

            // Same mapping the cluster and the log use, so SSB below 10 MHz is LSB and above it USB.
            int? rigMode = MapClusterModeToRigMode(wanted, frequencyHz / 1000000.0);
            // No mode asked for ("leave the mode alone") is not HolyLogger changing the mode, so no width.
            await TryTuneRigFrequencyAsync(frequencyHz, (OmniRig.RigParamX)(rigMode ?? PM_SSB_U),
                                           sendSpectrumWidth: !string.IsNullOrWhiteSpace(mode), widthColumn: widthColumn);

            UpdateRadioPanel();
        }

        // ---- Which of OmniRig's two CW modes is plain CW on THIS radio ----------------------
        //
        // OmniRig has no "CW". It has CW_U and CW_L, and WHICH ONE means CW normal is decided by
        // the rig's own .ini file. HolyLogger always sent CW_U, and on an IC-7610 that .ini turns
        // CW_U into the CI-V bytes for CW-R - so the CW button put the radio into reverse.
        //
        // It is NOT "Icom is the other way round". The split runs through Icom itself: in
        // OmniRig's Rigs folder IC-7300 / IC-7610 / IC-705 have [pmCW_U] = 06 07 (CW-R), while
        // the older IC-706 / 718 / 746 / 756 / 7800 have [pmCW_U] = 06 03 (CW normal). Deciding
        // on the rig's NAME would fix the new Icoms and break the old ones.
        //
        // So we read the same file OmniRig reads. On a CI-V radio (the command starts FEFE) the
        // mode byte is fixed by the protocol - 03 is CW and 07 is CW-R - whatever badge is on the
        // front, which also catches the CI-V clones (Xiegu G90, X-6200) and correctly leaves the
        // Ten-Tec CI-V rigs alone, whose CW_U really is CW. Everything else - the Kenwood, Yaesu
        // and Elecraft ASCII commands, or a file we cannot read - keeps CW_U, which is right for
        // all of them.
        //
        // The one thing the file cannot know is an Icom whose own menu has CW Normal Side changed
        // from LSB to USB. That is what the "Swap CW and CW-R" box in Options is for.

        // The .ini does not change while the program runs, and this is asked on every tune.
        private readonly Dictionary<string, bool> _cwUpperIsNormalCache =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// The OmniRig mode to send for plain "CW" on the radio that is connected right now.
        /// </summary>
        private int CwRigModeForConnectedRig()
        {
            bool upperIsNormal = CwUpperIsNormal(ConnectedRigName());

            if (Properties.Settings.Default.SwapCwSideband)
            {
                upperIsNormal = !upperIsNormal;
            }

            return upperIsNormal ? PM_CW_U : PM_CW_L;
        }

        // True when OmniRig's CW_U is this radio's CW normal (the usual case), false when CW_U is
        // its CW-R and plain CW therefore has to be sent as CW_L.
        private bool CwUpperIsNormal(string rigType)
        {
            if (string.IsNullOrWhiteSpace(rigType))
            {
                return true;
            }

            bool cached;
            lock (_cwUpperIsNormalCache)
            {
                if (_cwUpperIsNormalCache.TryGetValue(rigType, out cached))
                {
                    return cached;
                }
            }

            bool upperIsNormal = ReadCwUpperIsNormalFromIni(rigType);

            lock (_cwUpperIsNormalCache)
            {
                _cwUpperIsNormalCache[rigType] = upperIsNormal;
            }

            Log.Warn("CW mode for \"" + rigType + "\": OmniRig CW_" + (upperIsNormal ? "U" : "L")
                     + " is CW normal on this radio, so that is what the CW button sends.");
            return upperIsNormal;
        }

        private bool ReadCwUpperIsNormalFromIni(string rigType)
        {
            try
            {
                string folder = CwRadio.OmniRigRigsFolder();
                if (folder == null)
                {
                    return true;
                }

                string path = Path.Combine(folder, rigType + ".ini");
                if (!File.Exists(path))
                {
                    return true;
                }

                string command = ReadIniCommand(path, "pmCW_U");
                if (command == null)
                {
                    return true;
                }

                int mode = CivModeByte(command);
                if (mode < 0)
                {
                    return true;   // not a CI-V set-mode command, so leave CW_U alone
                }

                return mode != 0x07;   // 07 is CW-R, so CW normal is the other slot
            }
            catch (Exception e)
            {
                Log.Warn("Could not read the CW mode from the OmniRig .ini for \"" + rigType
                         + "\": " + e.GetType().Name + ": " + e.Message);
                return true;
            }
        }

        // The first Command= line of a section, e.g. "FEFE94E0.06.07.FD" under [pmCW_U].
        private static string ReadIniCommand(string path, string section)
        {
            bool inSection = false;

            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith(";"))
                {
                    continue;
                }

                if (line.StartsWith("["))
                {
                    if (inSection)
                    {
                        return null;   // the section ended without a Command= line
                    }

                    inSection = string.Equals(line.Trim('[', ']').Trim(), section,
                                              StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (inSection && line.StartsWith("Command", StringComparison.OrdinalIgnoreCase))
                {
                    int equals = line.IndexOf('=');
                    if (equals > 0)
                    {
                        return line.Substring(equals + 1).Trim();
                    }
                }
            }

            return null;
        }

        // FEFE <to> <from> <command> ... FD, written in the .ini with dots wherever the author felt
        // like one: "FEFE94E0.06.07.FD", "FEFE76E0.0603.FD" and "FEFE94E0.2600.07.FD" are all the
        // same bytes once the dots are gone. Command 06 is "set mode" and the mode byte follows it;
        // command 26 is "set mode, VFO and filter" and a VFO byte comes first. Returns -1 for
        // anything else, including the (MD7;) style ASCII commands of the other makers.
        private static int CivModeByte(string command)
        {
            string hex = (command ?? string.Empty).Replace(".", string.Empty)
                                                  .Replace(" ", string.Empty)
                                                  .Trim()
                                                  .ToUpperInvariant();

            foreach (char c in hex)
            {
                if (!Uri.IsHexDigit(c))
                {
                    return -1;
                }
            }

            if (hex.Length < 12 || !hex.StartsWith("FEFE"))
            {
                return -1;
            }

            string civCommand = hex.Substring(8, 2);
            int modeAt = civCommand == "06" ? 10
                       : civCommand == "26" ? 12
                       : -1;

            if (modeAt < 0 || hex.Length < modeAt + 2)
            {
                return -1;
            }

            return Convert.ToInt32(hex.Substring(modeAt, 2), 16);
        }


        // ── THE RADIO'S OWN USB PORT AS THE CW KEY (his request, 2026-12-03) ──────────────────────────
        //
        // "Key from" may be the radio's own USB port - many radios show Windows two virtual COM ports on
        // the one USB cable, so no keying cable is needed. But the radio keys from that port only when its
        // menu says so, and HIS RULE: when HolyLogger relies on a radio setting, the program checks it by
        // CAT and offers to set it; where it cannot, it says so - never silence.
        //
        // WHICH RADIO A PORT BELONGS TO, from Windows:
        //   Icom writes the model, serial and the port's letter into the USB chip, and Windows keeps it as
        //   the instance name - USB\VID_10C4&PID_EA60\IC-7610_13001194_B on his PC (COM9 = A, COM10 = B).
        //   Yaesu and the Kenwood TS-890S use a dual chip that Windows names "... Enhanced COM Port" and
        //   "... Standard COM Port" (FTDX10 / FTDX101 CAT References say so). Such a port belongs to the
        //   radio on CAT when it hangs off the same USB device as the CAT port.
        //
        // EACH RADIO FROM THE MAKER'S OWN DOCUMENT (copies in his Radio Manuals folder, read 2026-12-03):
        //   Icom, 1A 05 <item>, 00=OFF 01=(A) DTR 02=(A) RTS 03=(B) DTR 04=(B) RTS; the CW line may not be
        //   the USB SEND line ("You cannot select the same setting"):
        //     IC-7610    CI-V Reference p. 7: CW 00 96, SEND 00 95 ("USB1 (A)"...)
        //     IC-7300MK2 CI-V Reference: CW 00 97, SEND 00 96
        //     IC-9700    CI-V Reference: CW 01 21, SEND 01 20
        //     IC-705     CI-V Reference: CW 01 26, SEND 01 25, and not the RTTY line either (01 27)
        //     IC-905     CI-V Reference: CW 01 37, SEND 01 36
        //     IC-7760    CI-V Reference: CW 01 34, SEND 01 33 (the 2 virtual ports on the controller's [USB B])
        //     IC-7850/51 Instruction Manual, CI-V table: CW 01 61, SEND 01 60 (USB1 = CI-V side, USB2 = DECODE side)
        //   Yaesu, PC KEYING by EX (CW keying on the Standard COM Port):
        //     FTDX10     CAT Reference Table 2: EX 02 01 16, 0 OFF 1 DAKY 2 RTS 3 DTR
        //     FTDX101    CAT Reference Table 2: EX 02 01 15, the same values
        //     FT-710     CAT Reference (Japanese edition): EX 02 01 15, 0 OFF 1 RTS 2 DTR 3 DAKY - its own order
        //     FT-991A    CAT Reference: EX 060, 0 OFF 1 DAKY 2 RTS 3 DTR
        //     FT-891     CAT Reference: EX 0712, the same values
        //   Kenwood TS-890S, PC Command Reference "EX Menu Setting" + Instruction Manual: Advanced Menu
        //     17 Virtual Standard COM Port-RTS (Flow Control/CW Keying/RTTY Keying/PTT/DATA SEND),
        //     18 Standard-DTR, 19 Enhanced-RTS, 20 Enhanced-DTR (Off/CW Keying/...). EX1001x P4 P5; with
        //     P4 a space: "EX10018 001;". Told from other Kenwoods by its ID; 024.
        // CANNOT, from the same documents: IC-7300 and Elecraft K3/KX3/KX2 key only on the one port CAT
        // already holds; IC-7600, IC-9100, IC-7410, IC-7100, IC-7200, IC-7000, IC-756 series, TS-990S,
        // TS-590S/SG, TS-480, TS-2000 have no keying line on USB at all (no DTR/RTS in their manuals).
        // Elecraft K4: its PK command sets it, but HolyLogger cannot tell its USB-PC1 from USB-PC2, so it
        // is left to the K4's menu.
        enum UsbKeyFamily { Icom, Yaesu, Kenwood }

        sealed class UsbKeyingRadio
        {
            public string Key;          // VoiceModelKey's start; for Icom also the model in the port's name, dashes out
            public string Name;         // as people write it
            public UsbKeyFamily Family;
            public string Path;         // where it is in the radio's menu (Kenwood: per port, see KenwoodUsbKeyItem)
            public string[] Values;     // what each value means, in the radio's words
            public string Item;         // Icom: the CW item after 1A 05
            public string[] Exclusive;  // Icom: the items the CW line may not share (USB SEND...)
            public string Ask;          // Yaesu: the read command
            public int Rts, Dtr;        // Yaesu: the values meaning RTS and DTR
            public int KenwoodId;       // Kenwood: the radio's ID; answer
        }

        static readonly string[] IcomUsbKeyValues = { "OFF", "USB (A) DTR", "USB (A) RTS", "USB (B) DTR", "USB (B) RTS" };
        const string IcomUsbKeyPath = "SET > Connectors > USB SEND/Keying > USB Keying (CW)";
        static readonly string[] YaesuPcKeyingValues = { "OFF", "DAKY", "RTS", "DTR" };

        // Order matters where one name starts another: IC7300MK2 before IC7300, FTDX101 before FTDX10.
        static readonly UsbKeyingRadio[] UsbKeyingRadios =
        {
            new UsbKeyingRadio { Key = "IC7610", Name = "IC-7610", Family = UsbKeyFamily.Icom, Item = "00 96", Exclusive = new[] { "00 95" },
                Path = IcomUsbKeyPath, Values = new[] { "OFF", "USB1 (A) DTR", "USB1 (A) RTS", "USB1 (B) DTR", "USB1 (B) RTS" } },
            new UsbKeyingRadio { Key = "IC7300MK2", Name = "IC-7300MK2", Family = UsbKeyFamily.Icom, Item = "00 97", Exclusive = new[] { "00 96" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC9700", Name = "IC-9700", Family = UsbKeyFamily.Icom, Item = "01 21", Exclusive = new[] { "01 20" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC705", Name = "IC-705", Family = UsbKeyFamily.Icom, Item = "01 26", Exclusive = new[] { "01 25", "01 27" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC905", Name = "IC-905", Family = UsbKeyFamily.Icom, Item = "01 37", Exclusive = new[] { "01 36" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC7760", Name = "IC-7760", Family = UsbKeyFamily.Icom, Item = "01 34", Exclusive = new[] { "01 33" },
                Path = IcomUsbKeyPath, Values = IcomUsbKeyValues },
            new UsbKeyingRadio { Key = "IC785", Name = "IC-7850/7851", Family = UsbKeyFamily.Icom, Item = "01 61", Exclusive = new[] { "01 60" },
                Path = "SET > Others > USB Keying (CW)", Values = new[] { "OFF", "USB1 DTR", "USB1 RTS", "USB2 DTR", "USB2 RTS" } },
            new UsbKeyingRadio { Key = "FTDX101", Name = "FTDX101", Family = UsbKeyFamily.Yaesu, Ask = "EX020115;", Rts = 2, Dtr = 3,
                Path = "CW SETTING > MODE CW > PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "FTDX10", Name = "FTDX10", Family = UsbKeyFamily.Yaesu, Ask = "EX020116;", Rts = 2, Dtr = 3,
                Path = "CW SETTING > MODE CW > PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "FT710", Name = "FT-710", Family = UsbKeyFamily.Yaesu, Ask = "EX020115;", Rts = 1, Dtr = 2,
                Path = "CW SETTING > MODE CW > PC KEYING", Values = new[] { "OFF", "RTS", "DTR", "DAKY" } },
            new UsbKeyingRadio { Key = "FT991", Name = "FT-991A", Family = UsbKeyFamily.Yaesu, Ask = "EX060;", Rts = 2, Dtr = 3,
                Path = "MENU 060 PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "FT891", Name = "FT-891", Family = UsbKeyFamily.Yaesu, Ask = "EX0712;", Rts = 2, Dtr = 3,
                Path = "MENU 07-12 PC KEYING", Values = YaesuPcKeyingValues },
            new UsbKeyingRadio { Key = "TS", Name = "TS-890S", Family = UsbKeyFamily.Kenwood, KenwoodId = 24 },
        };

        // The ones whose documents say they cannot (see above), by VoiceModelKey's start.
        static readonly string[] UsbKeyingOnCatPortOnly = { "IC7300", "K3", "KX3", "KX2" };
        static readonly string[] UsbKeyingNone = { "IC7600", "IC9100", "IC7410", "IC7100", "IC7200", "IC7000", "IC756",
                                                   "TS990", "TS590", "TS480", "TS2000" };
        static readonly Dictionary<int, string> KenwoodNames = new Dictionary<int, string>
            { { 21, "TS-590S" }, { 22, "TS-990S" }, { 23, "TS-590SG" }, { 24, "TS-890S" } };

        // TS-890S Advanced Menu 17-20: the item for a port (S = Standard, E = Enhanced) and line.
        static string KenwoodUsbKeyItem(char side, bool rts, out string path, out string[] values)
        {
            int n = side == 'S' ? (rts ? 17 : 18) : (rts ? 19 : 20);
            path = "Advanced Menu " + n + " Virtual " + (side == 'S' ? "Standard" : "Enhanced") + " COM Port-" + (rts ? "RTS" : "DTR");
            values = new[] { n == 17 ? "Flow Control" : "Off", "CW Keying", "RTTY Keying", "PTT", "DATA SEND" };
            return "EX100" + n;
        }

        // port|line already settled this run - right, set, or answered "Not now" / told why not. Emptied
        // when Options changes "CW via", the port or the line.
        readonly HashSet<string> _usbKeyingSettled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool _usbKeyingChecking;

        internal void ForgetUsbKeyingChecks()
        {
            _usbKeyingSettled.Clear();
        }

        [System.Runtime.InteropServices.DllImport("cfgmgr32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int CM_Locate_DevNodeW(out uint devInst, string deviceId, int flags);
        [System.Runtime.InteropServices.DllImport("cfgmgr32.dll")]
        static extern int CM_Get_Parent(out uint parent, uint devInst, int flags);
        [System.Runtime.InteropServices.DllImport("cfgmgr32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int CM_Get_Device_IDW(uint devInst, StringBuilder buffer, int length, int flags);

        // "COM10" -> its device's instance id and the name Device Manager shows; null when no device has it.
        static string PortDevice(string port, out string friendly)
        {
            friendly = null;
            try
            {
                using (var enumKey = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum"))
                {
                    if (enumKey == null) return null;
                    foreach (string bus in enumKey.GetSubKeyNames())
                        using (var busKey = enumKey.OpenSubKey(bus))
                        {
                            if (busKey == null) continue;
                            foreach (string device in busKey.GetSubKeyNames())
                                using (var deviceKey = busKey.OpenSubKey(device))
                                {
                                    if (deviceKey == null) continue;
                                    foreach (string instance in deviceKey.GetSubKeyNames())
                                        using (var parameters = deviceKey.OpenSubKey(instance + @"\Device Parameters"))
                                        {
                                            string p = parameters == null ? null : parameters.GetValue("PortName") as string;
                                            if (!string.Equals(p, port, StringComparison.OrdinalIgnoreCase)) continue;
                                            using (var instanceKey = deviceKey.OpenSubKey(instance))
                                                friendly = instanceKey == null ? null : instanceKey.GetValue("FriendlyName") as string;
                                            return bus + @"\" + device + @"\" + instance;
                                        }
                                }
                        }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        // The device a plugged-in device hangs off, or null (not plugged in now).
        static string ParentDevice(string instanceId)
        {
            try
            {
                if (instanceId == null || CM_Locate_DevNodeW(out uint node, instanceId, 0) != 0) return null;
                if (CM_Get_Parent(out uint parent, node, 0) != 0) return null;
                var id = new StringBuilder(512);
                return CM_Get_Device_IDW(parent, id, id.Capacity, 0) == 0 ? id.ToString() : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Whose port is this? model: an Icom from the port's own name (else null = the radio on CAT).
        // side: A / B (Icom), S / E (Standard / Enhanced). False when it is not a radio's own port.
        static bool RadioUsbPortOf(string port, string catPort, out string model, out char side)
        {
            model = null; side = ' ';
            string id = PortDevice(port, out string friendly);
            if (id == null) return false;

            var icom = System.Text.RegularExpressions.Regex.Match(id.Substring(id.LastIndexOf('\\') + 1),
                @"^(IC-[0-9A-Z]+)_[0-9A-Z]+_([AB])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (icom.Success)
            {
                model = icom.Groups[1].Value.ToUpperInvariant();
                side = char.ToUpperInvariant(icom.Groups[2].Value[0]);
                return true;
            }

            string name = friendly ?? string.Empty;
            bool standard = name.IndexOf("Standard COM Port", StringComparison.OrdinalIgnoreCase) >= 0;
            bool enhanced = name.IndexOf("Enhanced COM Port", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!standard && !enhanced || catPort == null) return false;
            string parent = ParentDevice(id);
            if (parent == null || !string.Equals(parent, ParentDevice(PortDevice(catPort, out _)), StringComparison.OrdinalIgnoreCase))
                return false;
            side = standard ? 'S' : 'E';
            return true;
        }

        // A Kenwood answers its ID; once per radio name (FindTxAudioRadio keeps the same table).
        async Task<int> KenwoodIdOf(string rigType)
        {
            if (_kenwoodIds.TryGetValue(rigType ?? string.Empty, out int known)) return known;
            int id = await AskRig(Rig, "ID;", 0, ";", AsciiNumberAfter("ID"));
            if (id >= 0) _kenwoodIds[rigType] = id;
            return id;
        }

        // ONE LINE FOR THE KEY'S MESSAGE: can the radio on CAT key CW over its own USB cable?
        internal string UsbKeyingHint()
        {
            const string general = "On many radios their own USB port can do it - no cable needed.";
            try
            {
                if (!IsCatLive()) return general;
                string rigType = NormalizeRigType(Rig.RigType);
                string key = RadioName.VoiceModelKey(rigType);
                string can = " can do it over its own USB cable - no keying cable needed.";
                string cannot = " cannot key CW over its USB cable - it needs a keying cable.";

                if (key.StartsWith("TS", StringComparison.Ordinal) && _kenwoodIds.TryGetValue(rigType, out int id) && KenwoodNames.ContainsKey(id))
                    return "Your " + KenwoodNames[id] + (id == 24 ? can : cannot);
                var radio = UsbKeyingRadios.FirstOrDefault(r => r.Family != UsbKeyFamily.Kenwood && key.StartsWith(r.Key, StringComparison.Ordinal));
                if (radio != null) return "Your " + radio.Name + can;
                if (key.StartsWith("K4", StringComparison.Ordinal))
                    return "Your K4 can do it over its own USB cable - set it in the K4's Serial USB-PC menu.";
                if (UsbKeyingOnCatPortOnly.Any(k => key.StartsWith(k, StringComparison.Ordinal)))
                    return "Your " + rigType + " keys only on the USB port CAT uses - it needs a keying cable.";
                if (UsbKeyingNone.Any(k => key.StartsWith(k, StringComparison.Ordinal)))
                    return "Your " + rigType + cannot;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return general;
        }

        // One readable, settable menu item of one radio, for the port and line chosen.
        sealed class UsbKeySetting
        {
            public string Read; public int Length; public string End; public Func<byte[], int> Parse;
            public Func<int, string> Write;
            public string Path; public string[] Values; public int Wanted;
            public string Name(int v) => v < 0 ? "(no answer)" : v < Values.Length ? Values[v] : "(" + v + ")";
        }

        UsbKeySetting UsbKeySettingFor(UsbKeyingRadio radio, char side, bool rts, string address, bool? echo, string item = null)
        {
            var s = new UsbKeySetting { Path = radio.Path, Values = radio.Values };
            switch (radio.Family)
            {
                case UsbKeyFamily.Icom:
                {
                    string cmd = "1A 05 " + (item ?? radio.Item);
                    int asked = cmd.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length + 5;
                    var raw = IcomValueAfter(cmd);
                    s.Read = "FE FE " + address + " E0 " + cmd + " FD";
                    s.Length = (echo == false ? 0 : asked) + asked + 1;
                    s.End = string.Empty;
                    s.Parse = b => { int v = raw(b); return v < 0 ? v : (v >> 4) * 10 + (v & 0x0F); };   // BCD
                    s.Write = v => "FE FE " + address + " E0 " + cmd + " " + v.ToString("00") + " FD";
                    s.Wanted = (side == 'A' ? 1 : 3) + (rts ? 1 : 0);
                    break;
                }
                case UsbKeyFamily.Yaesu:
                {
                    string ask = radio.Ask.TrimEnd(';');
                    s.Read = radio.Ask; s.Length = 0; s.End = ";";
                    s.Parse = AsciiNumberAfter(ask);
                    s.Write = v => ask + v + ";";
                    s.Wanted = rts ? radio.Rts : radio.Dtr;
                    break;
                }
                default:
                {
                    string ex = KenwoodUsbKeyItem(side, rts, out string path, out string[] values);
                    var answer = new System.Text.RegularExpressions.Regex(ex + @"\s?(\d+);");
                    s.Read = ex + ";"; s.Length = 0; s.End = ";";
                    s.Parse = b =>
                    {
                        var m = answer.Match(System.Text.Encoding.ASCII.GetString(b));
                        return m.Success && int.TryParse(m.Groups[1].Value, out int v) ? v : -1;
                    };
                    s.Write = v => ex + " " + v.ToString("000") + ";";
                    s.Path = path; s.Values = values; s.Wanted = 1;   // CW Keying
                    break;
                }
            }
            return s;
        }

        // Called as CW is about to go out by the port (Msg, keyer, the key icon, Test) and when Options
        // picks a port. Never holds the sending up: the radio is asked on the side, and anything to say
        // comes a moment later.
        internal async void CheckRadioUsbKeying()
        {
            if (_usbKeyingChecking) return;
            string port = (Properties.Settings.Default.CwKeyPort ?? string.Empty).Trim();
            bool rts = string.Equals(Properties.Settings.Default.CwKeyLine, "RTS", StringComparison.OrdinalIgnoreCase);
            if (!CwByPort || port.Length == 0) return;
            string line = rts ? "RTS" : "DTR";
            string settledKey = port + "|" + line;
            if (_usbKeyingSettled.Contains(settledKey)) return;

            _usbKeyingChecking = true;
            try
            {
                string catPort = ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
                if (!RadioUsbPortOf(port, catPort, out string model, out char side))
                {
                    _usbKeyingSettled.Add(settledKey);      // a keying cable of its own - nothing in a radio to set
                    return;
                }
                Log.Warn("USB keying: " + port + " is " + (model ?? "the CAT radio") + "'s own USB port (" + side + ")");

                bool catOn = Properties.Settings.Default.EnableOmniRigCAT && Rig != null;
                UsbKeyingRadio radio = null;
                string radioName = model;
                if (model != null)
                {
                    string key = model.Replace("-", string.Empty);
                    radio = UsbKeyingRadios.FirstOrDefault(r => r.Family == UsbKeyFamily.Icom && key.StartsWith(r.Key, StringComparison.Ordinal));
                    if (radio != null) radioName = radio.Name;
                }
                else
                {
                    if (!catOn)
                    {
                        _usbKeyingSettled.Add(settledKey);
                        HolyMessageBox.ShowWarning("HolyLogger cannot check your radio's CW keying: CAT is off.\n"
                            + "In the radio's menu, set CW keying to " + port + "'s " + line + ".", "CW key", ActiveOwner(), fitLongestLine: true);
                        return;
                    }
                    if (!IsCatLive()) return;                // not answering yet - asked again on the next send
                    string rigType = NormalizeRigType(Rig.RigType);
                    string key = RadioName.VoiceModelKey(rigType);
                    radioName = rigType;
                    if (key.StartsWith("TS", StringComparison.Ordinal))
                    {
                        int id = await KenwoodIdOf(rigType);
                        if (id < 0) return;                  // no answer - asked again on the next send
                        radio = UsbKeyingRadios.FirstOrDefault(r => r.Family == UsbKeyFamily.Kenwood && r.KenwoodId == id);
                        if (KenwoodNames.ContainsKey(id)) radioName = KenwoodNames[id];
                    }
                    else
                        radio = UsbKeyingRadios.FirstOrDefault(r => r.Family == UsbKeyFamily.Yaesu && key.StartsWith(r.Key, StringComparison.Ordinal));
                    if (radio != null) radioName = radio.Name;
                }

                if (radio == null)
                {
                    _usbKeyingSettled.Add(settledKey);
                    Log.Warn("USB keying: no documented command to read " + radioName + "'s keying setting");
                    HolyMessageBox.ShowWarning("HolyLogger cannot check your " + radioName + "'s USB keying from here.\n"
                        + "In the radio's menu, set CW keying to " + port + "'s " + line + ".", "CW key", ActiveOwner(), fitLongestLine: true);
                    return;
                }

                // Yaesu keys CW on the Standard COM Port only (its CAT References: Enhanced = CAT).
                if (radio.Family == UsbKeyFamily.Yaesu && side != 'S')
                {
                    _usbKeyingSettled.Add(settledKey);
                    OfferUploadServiceOptions("Your " + radio.Name + " keys CW only on its Standard COM Port.\n\n"
                        + "Press Open Options and choose that port beside \"Key from\".", "CW key", o => o.GeneralItem);
                    return;
                }

                string menuIfNoCat = radio.Family == UsbKeyFamily.Kenwood
                    ? "Advanced Menu " + (side == 'S' ? (rts ? 17 : 18) : (rts ? 19 : 20)) + " = CW Keying"
                    : radio.Path + " = " + radio.Values[radio.Family == UsbKeyFamily.Yaesu ? (rts ? radio.Rts : radio.Dtr) : (side == 'A' ? 1 : 3) + (rts ? 1 : 0)];
                if (!catOn)
                {
                    _usbKeyingSettled.Add(settledKey);
                    HolyMessageBox.ShowWarning("HolyLogger cannot check your " + radio.Name + ": CAT is off.\n"
                        + "In the radio's menu, set:\n" + menuIfNoCat, "CW key", ActiveOwner(), fitLongestLine: true);
                    return;
                }
                if (!IsCatLive()) return;

                string rigNow = NormalizeRigType(Rig.RigType);
                if (model != null && !RadioName.VoiceModelKey(rigNow).StartsWith(radio.Key, StringComparison.Ordinal))
                {
                    _usbKeyingSettled.Add(settledKey);
                    HolyMessageBox.ShowWarning("HolyLogger cannot check your " + radio.Name + ": CAT talks to " + rigNow + ".\n"
                        + "In the " + radio.Name + "'s menu, set:\n" + menuIfNoCat, "CW key", ActiveOwner(), fitLongestLine: true);
                    return;
                }

                string address = radio.Family == UsbKeyFamily.Icom ? CwRadio.GetIcomCivAddress(rigNow) : null;
                if (radio.Family == UsbKeyFamily.Icom && address == null) { Log.Warn("USB keying: no CI-V address for " + rigNow); return; }
                bool? echo = radio.Family == UsbKeyFamily.Icom ? IcomEchoesCommands(rigNow) : null;

                var setting = UsbKeySettingFor(radio, side, rts, address, echo);
                string menu = setting.Path + " = " + setting.Name(setting.Wanted);
                int now = await AskRig(Rig, setting.Read, setting.Length, setting.End, setting.Parse);
                Log.Warn("USB keying: " + radio.Name + " " + setting.Path + " = " + setting.Name(now) + ", wanted " + setting.Name(setting.Wanted));
                if (now < 0) return;                         // no answer - asked again on the next send
                if (now == setting.Wanted) { _usbKeyingSettled.Add(settledKey); return; }

                // A LINE THE RADIO WILL NOT GIVE TWICE (Icom: USB SEND, and on the IC-705 the RTTY line too).
                foreach (string other in radio.Exclusive ?? new string[0])
                {
                    var o = UsbKeySettingFor(radio, side, rts, address, echo, other);
                    if (await AskRig(Rig, o.Read, o.Length, o.End, o.Parse) != setting.Wanted) continue;
                    _usbKeyingSettled.Add(settledKey);
                    OfferUploadServiceOptions("Your " + radio.Name + " already uses " + port + "'s " + line + " for something else\n"
                        + "(to go to transmit, or for RTTY), so CW cannot use it too.\n\n"
                        + "Press Open Options and choose " + (rts ? "DTR" : "RTS") + " beside \"Key from\".", "CW key", o2 => o2.GeneralItem);
                    return;
                }

                bool yes = HolyMessageBox.ShowConfirm("Your " + radio.Name + " is not set to take CW from " + port + ".\n"
                        + "Now:      " + setting.Name(now) + "\n"
                        + "Needed:  " + setting.Name(setting.Wanted) + "\n\nSet it now?",
                    "CW key", HolyMsgType.Warning, ActiveOwner(), yesText: "Set it", noText: "Not now",
                    yesBackground: "#2E7D32", yesForeground: "#FFFFFF", yesBorder: "#1B5E20", fitLongestLine: true);
                _usbKeyingSettled.Add(settledKey);
                if (!yes) return;

                bool took = SendToRig(Rig, setting.Write(setting.Wanted), 0)
                            && await AskRig(Rig, setting.Read, setting.Length, setting.End, setting.Parse) == setting.Wanted;
                Log.Warn("USB keying: " + radio.Name + " set to " + setting.Name(setting.Wanted) + " - " + (took ? "the radio took it" : "THE RADIO DID NOT TAKE IT"));
                if (took)
                    HolyMessageBox.ShowSuccess("Done. Your " + radio.Name + " now takes CW from " + port + ".", "CW key", ActiveOwner(), fitLongestLine: true);
                else
                    HolyMessageBox.ShowWarning("Your " + radio.Name + " did not take the change.\nIn the radio's menu, set:\n" + menu,
                        "CW key", ActiveOwner(), fitLongestLine: true);
            }
            catch (Exception ex) { Log.Swallow(ex); }
            finally { _usbKeyingChecking = false; }
        }

        // The window he is looking at - Options while he picks the port there, else the main window.
        Window ActiveOwner()
        {
            try
            {
                var active = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive && w.IsVisible);
                if (active != null) return active;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return this;
        }

    }
}
