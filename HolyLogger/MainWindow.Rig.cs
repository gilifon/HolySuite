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
            => Properties.Settings.Default.EnableOmniRigCAT && Rig != null && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE;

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

            long freqHz = (long)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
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

            long freqHz = (long)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
            int? rigMode = MapClusterModeToRigMode(normalizedMode, freqMhz);
            var modeToSend = (OmniRig.RigParamX)(rigMode ?? PM_DIG_U);
            await TryTuneRigFrequencyAsync(freqHz, modeToSend);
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
            var hamlib = OmniRigEngine as HamlibEngine;
            if (hamlib != null) return hamlib.Link.Echo;        // seen from the radio itself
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

        private async void GeneralSettingsControlControlInstance_OmniRigEngine_Changed()
        {
            try
            {
                if (Properties.Settings.Default.EnableOmniRigCAT)
                {
                    StopWrongEngine();          // Omni-Rig or Hamlib may have been changed, or Hamlib's radio
                    Task starting = StartOmniRigAsync();
                    UpdateStatus();             // the bottom line says it at once, not when OmniRig has answered
                    await starting;

                    // HE MAY HAVE UNTICKED IT WHILE WINDOWS WAS STILL STARTING OMNIRIG, or shut the
                    // Options window. What is true now is what counts, not what was true at the tick.
                    if (!Properties.Settings.Default.EnableOmniRigCAT)
                        StopOmniRig();
                    else if (options != null && options.GeneralSettingsControlControlInstance != null)
                    {
                        options.GeneralSettingsControlControlInstance.Rig1 = Rig1;
                        options.GeneralSettingsControlControlInstance.Rig2 = Rig2;
                    }
                }
                else
                    StopOmniRig();

                SelectRig();
                ShowRigParams();
                UpdateVoiceMessageAvailabilityState();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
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

        private async void OpenOmniRigMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (Hamlib.InUse) { OpenHamlibSettings(); return; }

            // The window belongs to the OmniRig engine, so there has to be one. If CAT has never been
            // started in this run, start it now - opening its settings is a reason to.
            if (OmniRigEngine == null)
            {
                try { await StartOmniRigAsync(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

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

        // -- STARTING OMNIRIG WITHOUT STOPPING THE WINDOW ---------------------------------------------
        //
        // OmniRig is another program. Asking Windows for it starts OmniRig.exe and waits for it to
        // answer, and when it never does Windows waits THIRTY SECONDS before saying so. That wait used
        // to be on the window's own thread: a user's log of 2026-12-10 has the whole program not
        // answering for 60.6 s after one tick of the CAT box (the tick was pressed twice, thirty
        // seconds each), and a 33-second start the next time.
        //
        // So the waiting is done on another thread. OmniRig is woken there and HELD, and only when it
        // has answered is the engine this window uses made - here, on the window's thread, where its
        // events have always arrived - which then takes no time because OmniRig is already up. The
        // held one is let go after that. Nothing else about how the engine is used has changed.
        //
        // ONE START AT A TIME. A second tick, or a second window asking while the first wait is still
        // on, is handed the same wait instead of beginning another thirty seconds.
        private readonly OneAtATime _omniRigStart = new OneAtATime();
        private Task _omniRigStarting => _omniRigStart.Now;     // null: no start is going on

        private Task StartOmniRigAsync()
        {
            if (OmniRigEngine != null) return Task.CompletedTask;
            if (Hamlib.InUse) return StartHamlibAsync();
            return _omniRigStart.Run(StartOmniRigOffTheWindowAsync);
        }

        private async Task StartOmniRigOffTheWindowAsync()
        {
            bool catWasOn = Properties.Settings.Default.EnableOmniRigCAT;
            object held = null;
            Exception fault = null;
            try
            {
                await _hamlibEnding;            // OmniRig needs the COM port Hamlib had
                // Woken already while the window was being built (BeginEarly)? Then this does not wait at
                // all, and the radio's frequency is there when the window is first seen.
                Task<object> waking = OmniRigStart.TakeEarly() ?? Task.Run(() => OmniRigStart.Wake());
                try { held = await waking; }
                catch (Exception e) { fault = e; }

                // SWITCHED OFF WHILE WE WAITED: he does not want it any more, so nothing is started
                // and nothing is said - a warning about a thing he has just turned off is noise.
                if (catWasOn && !Properties.Settings.Default.EnableOmniRigCAT) return;
                if (Hamlib.InUse) return;       // Hamlib was chosen meanwhile

                if (fault != null) OmniRigStartFailed(fault);
                else StartOmniRig();
            }
            finally
            {
                if (held != null)
                {
                    try { Marshal.ReleaseComObject(held); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
            }
        }

        // The start of the program: begun, and the rest of the start does not wait for it.
        private async void StartOmniRigAtStartup()
        {
            try
            {
                await StartOmniRigAsync();
                UpdateStatus();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Makes this window's own engine. Called only once OmniRig has been woken (see above), so the
        // "new" below does not wait.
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
                OmniRigStartFailed(e);
            }
        }

        private void OmniRigStartFailed(Exception e)
        {
            {
                // WHAT IS ON THIS COMPUTER RIGHT NOW: is OmniRig.exe running, and with the same rights
                // as HolyLogger? That is what turns "Server execution failed" into something the
                // operator can put right, and it is written to the log for whoever reads it after him.
                OmniRigStart.Seen seen = OmniRigStart.Look();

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
                    Log.Warn("OmniRig on this computer: " + seen
                             + " | HolyLogger runs as administrator: " + (OmniRigStart.WeAreAdmin() ? "yes" : "no"));
                }
                else if (++_omniRigFailureRepeats % 20 == 0)
                {
                    Log.Warn("OmniRig still could not be started - the same fault, "
                             + _omniRigFailureRepeats + " more times.");
                }

                UnsubscribeFromEvents();    // else the next one that starts is never listened to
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
                bool weAreAdmin = OmniRigStart.WeAreAdmin();
                ReportOmniRigProblem(OmniRigStart.ProblemText(e, seen, weAreAdmin),
                                     OmniRigStart.CanOfferToClose(e, seen, weAreAdmin));
            }
        }

        // See the catch in StartOmniRig: the same fault is written to the log once, not every time.
        private string _lastOmniRigFailure;
        private int _omniRigFailureRepeats;

        // SAID ONCE IN A RUN. StartOmniRig is called again every time the CAT setting is touched, and a
        // message box that comes back on every visit to Options is a message box nobody reads.
        private bool _omniRigProblemReported;

        // offerToClose: OmniRig is running, with the same rights as HolyLogger, and does not answer.
        // The message then carries a button that closes it and tries again - advice to "close OmniRig"
        // with no way to do it from here would send him hunting through Task Manager. Offered once in
        // a run: if closing it did not help, a second go would not either.
        private bool _omniRigCloseOffered;

        private void ReportOmniRigProblem(string message, bool offerToClose = false)
        {
            if (_omniRigProblemReported) return;
            _omniRigProblemReported = true;

            if (offerToClose && !_omniRigCloseOffered)
            {
                _omniRigCloseOffered = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        bool yes = HolyMessageBox.ShowConfirm(message, "Radio control (OmniRig)",
                            HolyMsgType.Warning, this,
                            yesText: "Close OmniRig and try again", noText: "Not now");
                        if (!yes) return;

                        int closed = OmniRigStart.CloseRunning();
                        Log.Warn("OmniRig: the operator asked to close it and try again - closed " + closed + ".");

                        // The next failure, if there is one, is a different one and is to be said.
                        _omniRigProblemReported = false;
                        GeneralSettingsControlControlInstance_OmniRigEngine_Changed();
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), DispatcherPriority.ApplicationIdle);
                return;
            }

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
            _omniRigRevival.Forget();       // let go of on purpose: not to be started again behind his back
            StopTransmittingBeforeRadioChange();
            // Detach only — do NOT kill OmniRig.exe. OmniRig is a shared automation server that other
            // apps (e.g. HolyCluster's CAT server) also use to control the same radio; killing the
            // process would yank the rig out from under them. Unsubscribing and releasing our COM
            // references lets go of OmniRig cleanly while leaving the process running for others; if
            // nothing else is using it, OmniRig shuts itself down on its own.
            UnsubscribeFromEvents();
            if (OmniRigEngine is HamlibEngine) { EndHamlib(); return; }
            try
            {
                if (Rig != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(SafeOmniRig.Raw(Rig));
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
            if (_pollIntervalChecked || Hamlib.InUse) return;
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

        // WHICH RADIO IS CHOSEN IN OMNIRIG, out of the same file - there with CAT switched off too.
        // With Hamlib in use: the radio chosen for it.
        internal static string ReadOmniRigRigTypeFromFile(bool rig2)
        {
            if (Hamlib.InUse) return Hamlib.RadioName(Hamlib.Radio().Name);
            try
            {
                string path = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Afreet", "Products", "OmniRig", "OmniRig.ini");
                if (!System.IO.File.Exists(path)) return null;
                return System.IO.File.ReadAllLines(path).Select(l => (l ?? string.Empty).Trim())
                    .SkipWhile(l => !l.Equals(rig2 ? "[RIG2]" : "[RIG1]", StringComparison.OrdinalIgnoreCase)).Skip(1)
                    .TakeWhile(l => !l.StartsWith("[", StringComparison.Ordinal))
                    .Where(l => l.StartsWith("RigType=", StringComparison.OrdinalIgnoreCase))
                    .Select(l => l.Substring(8).Trim()).FirstOrDefault();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        internal static bool HasRadio(string rigType)
            => !string.IsNullOrWhiteSpace(rigType) && !rigType.Trim().Equals("NONE", StringComparison.OrdinalIgnoreCase);

        // WHICH COM PORT OMNIRIG TALKS TO THE RADIO ON, out of the same file - "COM9", or null when it
        // cannot be read. The CW keying port must never be that one: see PortKeyer.
        // With Hamlib in use: the port Hamlib has.
        internal static string ReadOmniRigCatPortFromFile(bool rig2)
        {
            if (Hamlib.InUse) { string port = Hamlib.Radio().Port; return port.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ? port : null; }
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
            var before = Rig;
            var chosen = Rig;
            try
            {
                if (OmniRigEngine is HamlibEngine || Properties.Settings.Default.SelectedOmniRig1)
                    chosen = OmniRigEngine.Rig1;
                else if (Properties.Settings.Default.SelectedOmniRig2)
                    chosen = OmniRigEngine.Rig2;
            }
            catch (Exception ex)
            {
                // OmniRig was closed a moment ago: the watch makes a new connection, and that one chooses the rig.
                if (!OmniRigRevival.IsGone(ex)) throw;
                Log.Swallow(ex);
                return;
            }
            chosen = SafeOmniRig.Around(chosen, before);
            if (before != null && !ReferenceEquals(before, chosen)) StopTransmittingBeforeRadioChange();
            Rig = chosen;
            UpdateFreqLed();   // reflect the newly-selected rig (or blank if it isn't online)
            QueueContestRadioSetup();   // RIG1/RIG2 switched with the contest-radio-setup log open
        }

        //OmniRig ParamsChange events
        private void OmniRigEngine_ParamsChange(int RigNumber, int Params)
        {
            LogRigModeChange();
            QueueShowRigParams();
            CwBandMayHaveChanged();   // the CW decoder's band bar - see MainWindow.CwDecode.cs

            // Also here: a radio already online when HolyLogger hooked OmniRig may raise no StatusChange.
            if (!_cwStartSpeedSentToRadio)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { SendCwStartSpeedToRadioOnce(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), DispatcherPriority.Background);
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
                int raw = (int)RigModeNow();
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

            // The Start speed from Options goes to the radio's keyer, once a run - see SendCwStartSpeedToRadioOnce.
            if (!_cwStartSpeedSentToRadio)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { SendCwStartSpeedToRadioOnce(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), DispatcherPriority.Background);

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
                             && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE
                             && Properties.Settings.Default.EnableOmniRigCAT;

            bool rigDrivesMode = rigOnline
                                 && !Properties.Settings.Default.isManualMode
                                 && state != State.Edit;

            // Also drops the chevron, by a trigger in FlatComboTemplate: a box that cannot be opened must
            // not look like a drop-down.
            CB_Mode.IsHitTestVisible = !rigDrivesMode;
            // The keyboard too: Tab into the box and an arrow key still changed the mode.
            CB_Mode.Focusable = !rigDrivesMode;
            if (rigDrivesMode && CB_Mode.IsDropDownOpen) CB_Mode.IsDropDownOpen = false;
            PaintModeCombo();
        }

        // The Mode drop-down's background says who sets it (his wish, 2026-12-17): light blue while the
        // radio drives it (the box is frozen, see UpdateModeComboLock), light red while the operator
        // picks it - the same pair as the Date/Time boxes and the menu-bar lock. Edit-mode yellow wins:
        // the mode is part of the QSO being edited.
        private void PaintModeCombo()
        {
            if (CB_Mode == null) return;
            if (state == State.Edit)
            {
                CB_Mode.Background = ThemeManager.Brush("EditFieldBg");
                CB_Mode.SetResourceReference(Control.ForegroundProperty, "TextBrush");
                return;
            }
            CB_Mode.Background = CB_Mode.IsHitTestVisible ? TimeManualBg : TimeAutoBg;
            CB_Mode.Foreground = Brushes.Black;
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
                string status = Rig == null ? "no rig object" : RigStatusNow().ToString();
                string rigFreq = "n/a";
                if (rigOnline)
                {
                    try { rigFreq = ((double)RigRxHzNow() / 1000000.0).ToString("###0.000000", CultureInfo.InvariantCulture); }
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

        private void ShowRigParams() { OneRadioLook(ShowRigParamsOnce); }

        private void ShowRigParamsOnce()
        {
            // The Start speed from Options goes to the radio's keyer, once a run. Here too: on his
            // IC-7610 (2026-12-16) the call from the two OmniRig events alone never sent it and the radio
            // stayed at 20 - why is not known yet; the diary line in SendCwStartSpeedToRadioOnce will say.
            try { SendCwStartSpeedToRadioOnce(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            ShowRigStatus();
            RadioChangedForSetupFlag();   // the "!" in the title bar

            // The CW decoder window: while the radio transmits, the sound is our own (see
            // CwDecodeWindow.RadioTransmitting). A rig whose OmniRig .ini does not read the PTT counts as receiving.
            try { CwDecodeWindow.RadioTransmitting = Rig != null && OmniRigEngine != null && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE && Rig.Tx == (OmniRig.RigParamX)PM_TX; }
            catch (Exception swallowed) { Log.Swallow(swallowed); CwDecodeWindow.RadioTransmitting = false; }

            // Before any of the early returns below: the panel must follow the radio even in manual
            // mode or while a QSO is being edited, when the logger's own fields deliberately do not.
            UpdateRadioPanel();
            FollowRadioModeForRtty();

            bool rigOnline = OmniRigEngine != null && Rig != null
                             && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE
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
                    double radioRX = (double)RigRxHzNow() / 1000000;
                    double radioTX = (double)Rig.TxHz() / 1000000;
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
                    // A radio that told nothing yet leaves the box as it is.
                    string rigMode = rttyDecodeWindow != null ? "RTTY" : GetNormalizedRigMode();
                    if (rigMode != null) CB_Mode.Text = rigMode;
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

    // ONE START AT A TIME, AND NEVER A FINISHED ONE HANDED OUT AGAIN (2026-12-30). When OmniRig was awake
    // already, the start finished before it could be written down as "the start that is going on", and stayed
    // written there: CAT switched off and on in Settings then did nothing until HolyLogger was restarted.
    internal sealed class OneAtATime
    {
        private Task _task;
        internal Task Now => _task != null && !_task.IsCompleted ? _task : null;
        internal Task Run(Func<Task> start) => Now ?? (_task = start());
    }

    // -- OMNIRIG: WAKING IT, AND SAYING WHY IT WOULD NOT WAKE -------------------------------------
    //
    // Kept apart from the window so the wording and the rule behind it can be tested without one.
    internal static class OmniRigStart
    {
        // OmniRig's own class, the one "new OmniRig.OmniRigX()" asks Windows for.
        private static readonly Guid OmniRigClass = new Guid("0839E8C6-ED30-4950-8087-966F970F0CAE");

        internal const int ServerExecFailure = unchecked((int)0x80080005);
        internal const int RequiresElevation = unchecked((int)0x800702E4);
        internal const int ClassNotRegistered = unchecked((int)0x80040154);

        // WOKEN AT THE VERY START OF THE PROGRAM, beside the window being built (his complaint,
        // 2026-12-26). It used to be asked for only when the window was loaded. When OmniRig was not
        // running yet it then took 2 to 4 more seconds to start and find the radio, and all that time
        // the open window showed the last frequency as if in Manual. Used once, by the first start.
        private static Task<object> _early;

        internal static void BeginEarly()
        {
            _early = Task.Run(() =>
            {
                var clock = System.Diagnostics.Stopwatch.StartNew();
                object held = Wake();
                Log.Warn("STARTUP " + Log.SinceLaunch() + "  early, beside the window: OmniRig answered after " + clock.ElapsedMilliseconds + " ms");
                return held;
            });
        }

        internal static Task<object> TakeEarly()
        {
            return System.Threading.Interlocked.Exchange(ref _early, null);
        }

        // Starts OmniRig.exe if it is not running and returns once it has answered. This is the call
        // that can take thirty seconds, so it is made off the window's thread. The caller holds what
        // comes back until its own engine exists, so OmniRig does not shut down in between.
        internal static object Wake()
        {
            return Activator.CreateInstance(Type.GetTypeFromCLSID(OmniRigClass, true));
        }

        // What was found of OmniRig.exe in this Windows session.
        //   Running    - at least one OmniRig.exe is there
        //   AsAdmin    - true: it runs as administrator. false: it does not. null: Windows would not say.
        internal struct Seen
        {
            public bool Running;
            public bool? AsAdmin;

            public override string ToString()
            {
                if (!Running) return "OmniRig.exe is not running";
                return "OmniRig.exe is running, as administrator: "
                     + (AsAdmin.HasValue ? (AsAdmin.Value ? "yes" : "no") : "unknown");
            }
        }

        // ONE LINE AT EVERY START: does HolyLogger run as administrator, and is that a setting of the
        // program's own file? Such a HolyLogger does not see the network drives Windows mapped for the
        // user, and cannot reach an OmniRig that runs normally (4X1BQ, 2026-12-28).
        internal static void LogRights()
        {
            try
            {
                string set = "";
                string exe = System.Reflection.Assembly.GetExecutingAssembly().Location;
                foreach (var root in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
                    using (var key = root.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers"))
                    {
                        string v = key == null ? null : key.GetValue(exe) as string;
                        if (!string.IsNullOrEmpty(v)) set += " " + v.Trim();
                    }
                Log.Warn("STARTUP  HolyLogger runs as administrator: " + (WeAreAdmin() ? "yes" : "no")
                         + " | compatibility settings of the program file:" + (set.Length == 0 ? " none" : set));
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        internal static bool WeAreAdmin()
        {
            try
            {
                using (var me = System.Security.Principal.WindowsIdentity.GetCurrent())
                    return new System.Security.Principal.WindowsPrincipal(me)
                        .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        internal static Seen Look()
        {
            var seen = new Seen();
            try
            {
                int mySession = Process.GetCurrentProcess().SessionId;
                bool weAreAdmin = WeAreAdmin();

                foreach (Process p in Process.GetProcessesByName("OmniRig"))
                {
                    using (p)
                    {
                        // Another person logged on to the same computer may have his own OmniRig. It
                        // is not the one Windows would give us, so it is not looked at.
                        int session;
                        try { session = p.SessionId; } catch { continue; }
                        if (session != mySession) continue;

                        seen.Running = true;
                        bool? admin = RunsAsAdmin(p.Id, weAreAdmin);
                        if (admin == true) seen.AsAdmin = true;
                        else if (admin == false && seen.AsAdmin != true) seen.AsAdmin = false;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return seen;
        }

        // Ends the OmniRig.exe of this session. Only ever on the operator's own press of the button
        // that says so - other programs may be using the same OmniRig. Returns how many were ended.
        internal static int CloseRunning()
        {
            int closed = 0;
            try
            {
                int mySession = Process.GetCurrentProcess().SessionId;
                foreach (Process p in Process.GetProcessesByName("OmniRig"))
                {
                    using (p)
                    {
                        try
                        {
                            if (p.SessionId != mySession) continue;
                            p.Kill();
                            p.WaitForExit(3000);
                            closed++;
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return closed;
        }

        // THE BUTTON IS ONLY OFFERED WHERE IT CAN WORK: OmniRig is there, did not answer, and has the
        // same rights as HolyLogger - so HolyLogger is allowed to close it, and a different-rights
        // fault (which closing would not cure) has been ruled out.
        internal static bool CanOfferToClose(Exception e, Seen seen, bool weAreAdmin)
        {
            return HResultOf(e) == ServerExecFailure
                && seen.Running && seen.AsAdmin.HasValue && seen.AsAdmin.Value == weAreAdmin;
        }

        private static int HResultOf(Exception e)
        {
            return e is COMException com ? com.HResult : 0;
        }

        // WHAT WENT WRONG, AND WHAT TO DO ABOUT IT - in the message itself, so the operator can put it
        // right without writing to anybody.
        //
        // The old text said "if it is not installed, install it" whatever had happened. 4X6OE read that
        // with OmniRig installed and working for his other logger, and it told him nothing: his real
        // fault was that OmniRig is set to run as administrator, and Windows will not let a program
        // that is not elevated start one that is. A second user (log of 2026-12-10) was told only
        // "Server execution failed" while OmniRig.exe sat there running. Windows gives the error code,
        // and what is running with which rights is looked up (Look, above); the two together say
        // which case it is.
        internal static string ProblemText(Exception e, Seen seen, bool weAreAdmin)
        {
            string head = "HolyLogger could not start OmniRig, so radio control (CAT) will not work.\n\n";
            string tail = "\n\nIf you do not use a radio interface, switch CAT off in "
                        + "Options > General and this will not come back.";

            int hr = HResultOf(e);

            // OmniRig as administrator, HolyLogger not. Either Windows said so in the code, or OmniRig
            // is seen running that way.
            if (hr == RequiresElevation
                || (hr == ServerExecFailure && seen.Running && seen.AsAdmin == true && !weAreAdmin))
                return head
                    + "OmniRig on this computer runs as administrator, and Windows does not "
                    + "let HolyLogger use it.\n\n"
                    + "To put it right:\n"
                    + "1. Find OmniRig.exe - usually in C:\\Program Files (x86)\\Afreet\\OmniRig\n"
                    + "2. Right-click it and choose Properties, then the Compatibility tab.\n"
                    + "3. Untick \"Run this program as an administrator\".\n"
                    + "4. If there is a \"Change settings for all users\" button, untick it there too.\n"
                    + "5. Restart the computer, then start HolyLogger."
                    + tail;

            // The other way round: HolyLogger as administrator, OmniRig not.
            if (hr == ServerExecFailure && seen.Running && seen.AsAdmin == false && weAreAdmin)
                return head
                    + "HolyLogger is running as administrator and OmniRig is not, and Windows does "
                    + "not let the two work together.\n\n"
                    + "To put it right:\n"
                    + "1. Close HolyLogger.\n"
                    + "2. Start it with a normal double-click, not \"Run as administrator\".\n"
                    + "3. If it still says this: right-click the HolyLogger icon, choose Properties, "
                    + "then the Compatibility tab, and untick \"Run this program as an administrator\"."
                    + tail;

            // Running, same rights, no answer. The window that shows this adds the button.
            if (CanOfferToClose(e, seen, weAreAdmin))
                return head
                    + "OmniRig is running on this computer, but it does not answer HolyLogger.\n\n"
                    + "HolyLogger can close OmniRig and start it again. Other programs that are using "
                    + "OmniRig will lose the radio until they are started again."
                    + tail;

            // Installed, but Windows could not start it, and nothing more could be seen (OmniRig not
            // running now, or its rights could not be read). This is what a friend's screen showed
            // (2026-12-17) under the old catch-all text, which told him to install a program he had.
            // The most likely cause is still OmniRig set to run as administrator, or a stuck copy
            // left behind; the steps cover both.
            if (hr == ServerExecFailure)
                return head
                    + "OmniRig is installed, but Windows could not start it.\n\n"
                    + "Most likely OmniRig is set to run as administrator, or an old copy is stuck. "
                    + "To put it right:\n"
                    + "1. Find OmniRig.exe - usually in C:\\Program Files (x86)\\Afreet\\OmniRig\n"
                    + "2. Right-click it and choose Properties, then the Compatibility tab.\n"
                    + "3. Untick \"Run this program as an administrator\", also under "
                    + "\"Change settings for all users\" if that button is there.\n"
                    + "4. Do the same for HolyLogger, so neither runs as administrator.\n"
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
                + "OmniRig is a separate free program that HolyLogger uses to talk to the radio. "
                + "Most likely fix: restart the computer, then start HolyLogger. If it still says "
                + "this, install OmniRig version 1 again over the old one."
                + tail;
        }

        // DOES THIS PROCESS RUN AS ADMINISTRATOR? Windows is asked for the process's own answer.
        // When it refuses to let us look at all, and we are not administrator ourselves, the refusal
        // is the answer: a program of our own session that we may not look at is one running with
        // more rights than we have. Anything else that goes wrong is "unknown", never a guess.
        private static bool? RunsAsAdmin(int pid, bool weAreAdmin)
        {
            const uint QueryLimited = 0x1000, TokenQuery = 0x0008;
            const int TokenElevation = 20, AccessDenied = 5;

            IntPtr process = OpenProcess(QueryLimited, false, pid);
            if (process == IntPtr.Zero)
                return (Marshal.GetLastWin32Error() == AccessDenied && !weAreAdmin) ? (bool?)true : null;
            try
            {
                IntPtr token;
                if (!OpenProcessToken(process, TokenQuery, out token))
                    return (Marshal.GetLastWin32Error() == AccessDenied && !weAreAdmin) ? (bool?)true : null;
                try
                {
                    int elevated, got;
                    if (!GetTokenInformation(token, TokenElevation, out elevated, sizeof(int), out got)) return null;
                    return elevated != 0;
                }
                finally { CloseHandle(token); }
            }
            finally { CloseHandle(process); }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetTokenInformation(IntPtr token, int infoClass, out int info, int length, out int returned);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
