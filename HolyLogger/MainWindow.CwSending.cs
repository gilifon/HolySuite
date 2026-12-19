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
    // Sending CW: by the radio or by a COM port, long texts in pieces, and the send monitor.
    public partial class MainWindow
    {
        // -- THE "CW VIA" TEST BUTTON (his request, 2026-11-26) -----------------------------------
        //
        // Sends VVV the way every CW from here goes out, with what Options > General has chosen at
        // that moment (the page saves "CW via" the moment it changes, and CAT on/off too). The radio
        // transmitting is the proof it works; the words are for when it did not - every reason this
        // program can SEE, each with the thing to do about it. What it cannot see - the wrong line,
        // the wiring, the radio's own menu - is named in the line that follows a good send.
        //
        // report: where the answer goes, now or a moment later (BK-IN off on an Icom comes back as
        // the radio's reply to a question, after the send). bad = true paints it red.
        private Action<string, bool> _cwTestReport;
        private DateTime _cwTestAtUtc = DateTime.MinValue;

        internal void TestCwVia(Action<string, bool> report)
        {
            string trouble = null;
            try { trouble = CwTestTrouble(); }
            catch (Exception ex) { trouble = "The test could not run: " + ex.Message; }

            if (trouble != null) { report(trouble, true); return; }

            bool byPort = CwByPort;
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);

            // Asked afresh for the test, and its answer comes here rather than in a box of its own.
            _cwTestReport = report;
            _cwTestAtUtc = DateTime.UtcNow;
            lastCwSendUtc = DateTime.MinValue;
            breakInWarnedUtc = DateTime.MinValue;

            bool sent;
            try { sent = SendCwChunkToRadio("VVV"); }
            catch (Exception swallowed) { Log.Swallow(swallowed); sent = false; }

            if (!sent)
            {
                report(byPort
                    ? "VVV could not be sent on the port. Unplug the keying cable, plug it back in and press Test again."
                    : "The radio did not take the CW command. Close any other program that uses the radio's CAT, and press Test again.",
                    true);
                return;
            }

            string menu = UsbKeyingMenuName(rigType);
            string menuWords = menu == null ? "the radio's menu setting for keying from USB" : "\"" + menu + "\" in the radio's menu";

            report(byPort
                ? "VVV sent. If the radio did not transmit, try the other line (DTR / RTS), and check " + menuWords + "."
                : "VVV sent. If the radio did not transmit, check that BK-IN is on at the radio. "
                  + "To key with the mouse, choose Key from and the radio's own USB port, and set " + menuWords + ".",
                false);
        }

        // THE MENU ITEM THAT LETS A RADIO KEY CW FROM ITS OWN USB PORT'S DTR / RTS, as the makers' own
        // CAT references name it (read 2026-11-26): Icom IC-7300MK2 / IC-7610 / IC-9700 "USB Keying (CW)" under
        // SET > Connectors > USB SEND/Keying; Yaesu FT-991A, FT-891, FTDX10, FTDX101 "PC KEYING";
        // Kenwood TS-890S its virtual COM port's DTR / RTS set to CW Keying. Null when the documents
        // name nothing for this radio, and the message then says it in general words.
        private static string UsbKeyingMenuName(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim().ToUpperInvariant();
            if (name.Length == 0) return null;
            if (CwRadio.GetIcomCivAddress(rigType) != null) return "USB Keying (CW)";
            if (CwRadio.IsYaesuKeyer(rigType)) return "PC KEYING";
            if (name.StartsWith("TS-890") || name.StartsWith("TS890")) return "Virtual COM Port DTR / RTS: CW Keying";
            return null;
        }

        // The first reason nothing can go out, in the order the operator would put them right; null
        // when VVV may be sent.
        private string CwTestTrouble()
        {
            bool portChosen = string.Equals(Properties.Settings.Default.CwVia, "PORT", StringComparison.OrdinalIgnoreCase);

            if (portChosen)
            {
                string port = (Properties.Settings.Default.CwKeyPort ?? string.Empty).Trim();
                if (port.Length == 0) return "Choose the keying port first.";

                if (PortKeyer() == null)
                {
                    // The page itself is Options > General, so the "choose it there" half is dropped.
                    string why = (portCwKeyerTrouble ?? "The keying port could not be opened.")
                                 .Replace(" Choose the port in Options > General.", string.Empty);
                    if (why.EndsWith("is being used by another program.", StringComparison.Ordinal))
                        why += " Close that program and press Test again.";
                    return why;
                }

                if (!IsCwModeActive()) return NotInCwText();
                return null;
            }

            if (!Properties.Settings.Default.EnableOmniRigCAT || OmniRigEngine == null || Rig == null)
                return "CAT is off. Tick Enable Omni-Rig CAT above, then press Test again.";

            if (Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
                return "The radio is not answering CAT. Check that it is on and its cable is plugged in.";

            string rigType = NormalizeRigType(Rig.RigType);
            if (!CwRadio.CanKeyCw(rigType))
                return "This radio (" + rigType + ") cannot send CW by CAT. Choose Key from a COM port instead.";

            if (!IsCwModeActive()) return NotInCwText();
            return null;
        }

        // The mode in the words the radio or the Mode box gives it - the same place IsCwModeActive looks.
        private string NotInCwText()
        {
            string mode = null;
            try
            {
                if (IsCatLive()) mode = GetNormalizedRigMode();
                if (string.IsNullOrEmpty(mode) && CB_Mode != null)
                    mode = CB_Mode.SelectedItem is ComboBoxItem item ? item.Content as string : CB_Mode.Text;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            string where = IsCatLive() ? "The radio" : "The Mode box";
            return string.IsNullOrWhiteSpace(mode)
                ? where + " is not on CW. Switch it to CW and press Test again."
                : where + " is on " + mode.Trim() + ", not CW. Switch it to CW and press Test again.";
        }

        // THE RIG IS ASKED EACH TIME, not once when the strip was built: the operator can change
        // radios, or turn CAT off and on, without this line ever leaving the bar.
        private bool SendCwChunkToRadio(string chunk)
        {
            if (CwByPort) return SendCwByPort(chunk);

            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            AskIcomBreakInBeforeCw(rigType);

            // A Yaesu takes two: the text into a memory, then the memory played.
            CwDecodeWindow.CatCwSent(chunk, CwWpmGoingOut());   // the decoder: our sending, not his station
            string[] pair = CwRadio.BuildYaesuCwCommands(rigType, chunk);
            if (pair != null)
            {
                foreach (string one in pair)
                    if (!TrySendOmniRigCustomCommand(one)) return false;
                return true;
            }

            string command = CwRadio.BuildCwChunkCommand(rigType, chunk);
            return command != null && TrySendOmniRigCustomCommand(command);
        }

        private void StopCwOnRadio()
        {
            StopMsgRepeat("CW stopped");
            if (CwByPort) { StopCwByPort(); return; }

            CwDecodeWindow.CatCwStopped();
            string stop = CwRadio.BuildCwStopCommand(NormalizeRigType(Rig != null ? Rig.RigType : null));
            if (!string.IsNullOrWhiteSpace(stop)) TrySendOmniRigCustomCommand(stop);
        }

        // -- CW VIA A COM PORT ------------------------------------------------------------------------
        //
        // Options > General > "CW via": CAT commands (the radio keys the text, as it always did) or a
        // COM port, where HolyLogger keys the radio itself through one line of the port - see
        // PortCwKeyer. Everything that sends CW asks CwByPort first and takes the port's road when it
        // is chosen: the keyer window, the lite keyer on the bar, the Msg buttons and Run/S&P, which
        // all come through the functions below.
        //
        // THE PORT IS OPENED WHEN IT IS FIRST NEEDED and held open after that, because opening one
        // takes a moment and a keyer that opened the port per chunk would stutter. A change in Options
        // closes it (OnCwViaChanged) and the next send opens the new one.
        private PortCwKeyer portCwKeyer;
        private string portCwKeyerTrouble;

        private bool CwByPort { get { return CwRadio.CwByPortSetting(); } }

        // ONE SPEED, WHICHEVER WAY THE CW GOES (his request, 2026-11-26: VVV by CAT and VVV from COM4
        // came out at two speeds). With CAT up and a radio whose speed can be read, the port keys at
        // the RADIO'S speed - the knob on the radio, the same number CAT keying uses - and the wheel
        // over the readout turns the radio. Only without that does HolyLogger keep a speed of its own.
        private bool PortFollowsRadio
        {
            get
            {
                try
                {
                    if (!IsCatLive()) return false;
                    int length; string end;
                    return CwRadio.BuildCwSpeedReadCommand(NormalizeRigType(Rig != null ? Rig.RigType : null), out length, out end) != null;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
            }
        }

        // The speed the port keys at: the radio's (see PortFollowsRadio), else a FIXED speed (his rule,
        // 2026-11-26) - with no CAT there is no radio speed to follow, and the wheel does not move it.
        // Was always 20; since 2026-12-16 it is the Start speed he picks in Options > CW via (15-30).
        internal static int PortWpmWithoutCat { get { return CwStartWpm(); } }

        // THE START SPEED (his request, 2026-12-16): Options > CW via, a list of 15 to 30 WPM, default 20.
        // The port's speed with no CAT, and the speed the keyer counts with until the radio tells its own.
        internal const int CwStartWpmLowest = 15, CwStartWpmHighest = 30, CwStartWpmDefault = 20;

        internal static int CwStartWpm()
        {
            int wpm = CwStartWpmDefault;
            try { wpm = Properties.Settings.Default.CwStartWpm; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return wpm < CwStartWpmLowest || wpm > CwStartWpmHighest ? CwStartWpmDefault : wpm;
        }

        /// <summary>
        /// Options changed the start speed. Nothing measured from the radio yet: count with the new one.
        /// A port with no CAT keys at it from the next letter, and the readouts show it at once.
        /// </summary>
        internal void OnCwStartWpmChanged()
        {
            if (!cwWpmMeasured) cwLearnedWpm = CwStartWpm();
            try { if (CwByPort && !PortFollowsRadio) ShowCwPortSpeed(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private int CwPortWpm
        {
            get
            {
                int wpm = PortFollowsRadio && cwRadioWpm > 0 ? cwRadioWpm : PortWpmWithoutCat;
                return Math.Max(PortCwKeyer.SlowestWpm, Math.Min(PortCwKeyer.FastestWpm, wpm));
            }
        }

        private bool CwPortBusy { get { return portCwKeyer != null && portCwKeyer.Busy; } }

        // The open keyer, opening it - or opening it again after the choice changed - if need be.
        // Null when it cannot be opened; PortKeyerTrouble() then says why in words.
        private PortCwKeyer PortKeyer()
        {
            if (!CwByPort) { ClosePortKeyer(); return null; }

            // NOT WHILE CLOSING. The log showed the port opened again a fifth of a second after
            // shutdown had released it - a timer still asking whether CW could be sent - followed by
            // three ObjectDisposedExceptions. Once the program is going, the port stays shut.
            if (_isShutdownCleanupDone) return null;

            string port = (Properties.Settings.Default.CwKeyPort ?? string.Empty).Trim();
            bool rts = string.Equals(Properties.Settings.Default.CwKeyLine, "RTS", StringComparison.OrdinalIgnoreCase);

            if (portCwKeyer != null
                && string.Equals(portCwKeyer.PortName, port, StringComparison.OrdinalIgnoreCase)
                && portCwKeyer.Line == (rts ? "RTS" : "DTR"))
                return portCwKeyer;

            ClosePortKeyer();

            // NEVER THE RADIO'S OWN CAT PORT. OmniRig holds it open anyway, so it would fail - but it
            // is worth saying plainly rather than as "being used by another program".
            string catPort = ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
            if (Properties.Settings.Default.EnableOmniRigCAT && catPort != null
                && string.Equals(catPort, port, StringComparison.OrdinalIgnoreCase))
            {
                portCwKeyerTrouble = port + " is the radio's CAT port. Choose the keying cable's port in Options > General.";
                return null;
            }

            string whyNot;
            portCwKeyer = PortCwKeyer.Open(port, rts, CwPortWpm, out whyNot);
            portCwKeyerTrouble = whyNot == null ? null : whyNot + " Choose the port in Options > General.";

            if (portCwKeyer != null)
            {
                portCwKeyer.BusyChanged += busy =>
                {
                    // The CW network waits while we key - it would break the timing (see HoldForKeying).
                    // Set here, on the spot, not through the dispatcher: the first dit must not wait for it.
                    CwDeepDecoder.HoldForKeying = busy;
                    CwDecodeWindow.KeyerTransmitting = busy;   // the decoder window: our keying, not his station
                    Dispatcher.BeginInvoke(new Action(() => OnCwPortBusyChanged(busy)));
                };
                // Every key-down and key-up, for the decoder's waterfall to draw our sending from.
                portCwKeyer.Edge += (down, ms) => CwDecodeWindow.KeyEdge(down);
                // And every letter as it is finished, written under its marks there.
                portCwKeyer.LetterSent += (letter, lengthMs) => CwDecodeWindow.TxLetter(letter, CwDecodeWindow.TxClockMs - lengthMs / 2);
                Log.Warn("CW keying port " + port + " (" + portCwKeyer.Line + ") opened at " + CwPortWpm + " WPM.");
            }
            return portCwKeyer;
        }

        private string PortKeyerTrouble()
        {
            return portCwKeyerTrouble ?? "The keying port could not be opened. Choose it in Options > General.";
        }

        private void ClosePortKeyer()
        {
            var keyer = portCwKeyer;
            portCwKeyer = null;
            CwDeepDecoder.HoldForKeying = false;   // a keyer closed mid-message must not leave the network held
            CwDecodeWindow.KeyerTransmitting = false;
            if (keyer == null) return;
            try { keyer.Dispose(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private bool SendCwByPort(string text)
        {
            var keyer = PortKeyer();
            if (keyer == null) return false;
            CheckRadioUsbKeying();     // the radio's own USB port: is the radio set to key from it?

            // The radio still has to be in break-in to transmit on the key, just as with CAT - asked
            // over CAT when there is CAT to ask with.
            if (IsCatLive()) AskIcomBreakInBeforeCw(NormalizeRigType(Rig != null ? Rig.RigType : null));

            keyer.Wpm = CwPortWpm;
            return keyer.Send(text);
        }

        private void StopCwByPort()
        {
            if (portCwKeyer != null) portCwKeyer.Stop();
        }

        // The keying thread started or finished. A Msg button's message is live from its first dit and
        // over after its last, exactly - there is no transmit flag to wait for.
        private void OnCwPortBusyChanged(bool busy)
        {
            if (busy && pendingVoiceMessageNumber.HasValue)
            {
                activeVoiceMessageNumber = pendingVoiceMessageNumber;
                pendingVoiceMessageNumber = null;
                cwTxOffSinceUtc = DateTime.MinValue;
                OnCwTransmitStarted();
            }
            else if (!busy && !CwPortBusy && activeVoiceMessageNumber.HasValue && IsCwModeActive())
            {
                activeVoiceMessageNumber = null;
                cwTxOffSinceUtc = DateTime.MinValue;
                OnCwTransmitEnded();
            }
            UpdateVoiceMessageButtonHighlight();
        }

        // The readout shows the port's fixed Start speed (no CAT): nothing to ask the radio.
        private void ShowCwPortSpeed()
        {
            int wpm = CwPortWpm;
            if (portCwKeyer != null) portCwKeyer.Wpm = wpm;
            if (cwKeyboard != null) cwKeyboard.ShowSpeed(wpm);
            if (cwLiteKeyer != null) cwLiteKeyer.ShowSpeed(wpm);
            if (cwSendMonitor != null) cwSendMonitor.UpdateWpm(wpm);
        }

        /// <summary>
        /// Options changed "CW via", the port or the line. The open port is let go - the next send opens
        /// the new one - and the keyers are told what they can do now.
        /// </summary>
        internal void OnCwViaChanged()
        {
            ClosePortKeyer();
            portCwKeyerTrouble = null;
            ForgetUsbKeyingChecks();
            CheckRadioUsbKeying();     // a port just picked may be the radio's own USB port

            // A CHANGE IN OPTIONS IS NOT THE RADIO GOING INTO CW. The keyer window opens by itself on the
            // edge into "CW and able to send" (see UpdateVoiceMessageAvailabilityState), and choosing a
            // port moved that edge: the keyer - owned by the main window - came up, and the main window
            // jumped in front of Options while he was still choosing. So the edge is set to where it now
            // stands before that runs, and nothing opens or closes because of a setting.
            try
            {
                bool isCw = IsCwModeActive();
                bool voice = TryGetVoiceMessageAvailability(out _, out _);
                bool canSend = voice
                               || (isCw && CwByPort && PortKeyer() != null)
                               || (isCw && !CwByPort && Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null
                                   && Rig != null && Rig.Status == OmniRig.RigStatusX.ST_ONLINE);
                _cwKeyboardWasWanted = isCw && canSend && !Properties.Settings.Default.isManualMode;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            try
            {
                if (cwKeyboard != null)
                {
                    cwKeyboard.CannotKey(WhyTheKeyerCannotSend());
                    AskRadioCwSpeed();
                }
                if (cwLiteKeyer != null) AskRadioCwSpeed();
                UpdateVoiceMessageAvailabilityState();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // NOT OFFERED WHERE IT CANNOT WORK. A line to type CW into is worth nothing with the radio in
        // SSB, with CAT off, or on a radio no maker's command will key - and a control that looks
        // ready and does nothing is worse than no control. It is off the bar in all of those, and off
        // it while the keyer window is open, which does the same job in a bigger space.
        private bool CanTypeCwOnTheBar()
        {
            // From a port: CW mode (the radio's, or the Mode box when CAT is off) and a port that opens.
            if (CwByPort) return IsCwModeActive() && _startupWindowsReady && PortKeyer() != null;

            if (!Properties.Settings.Default.EnableOmniRigCAT) return false;
            if (OmniRigEngine == null || Rig == null) return false;
            if (Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return false;
            if (!IsCwModeActive()) return false;

            // NOT WHILE THE PROGRAM IS STILL OPENING. The keyer window comes up by itself for a radio
            // already in CW, and it cannot do that until the main window is up - so a strip shown
            // before then is a strip shown for a second and then taken away again.
            if (!_startupWindowsReady) return false;

            return CwRadio.CanKeyCw(NormalizeRigType(Rig.RigType));
        }

        // storedTextOverride: ESM sends the CW KEYER's twelve texts, not the four Msg texts - the two
        // sets are apart now. Everything else about the send is identical, so it is one parameter here
        // rather than a second copy of this method.
        private void TriggerCwTextMessage(int messageNumber, string storedTextOverride = null)
        {
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            bool byPort = CwByPort;

            if (!byPort && (!Properties.Settings.Default.EnableOmniRigCAT || OmniRigEngine == null || Rig == null))
            {
                HolyMessageBox.ShowWarning(
                    "OmniRig CAT is not available.\n\n"
                    + "Nothing was sent.\n\n"
                    + "Tick Enable Omni-Rig CAT in Options → General, and check the radio is "
                    + "powered and its cable connected.",
                    "CW Text", this);
                return;
            }

            if (!byPort && Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                HolyMessageBox.ShowWarning(
                    "The radio is offline.\n\n"
                    + "Nothing was sent.\n\n"
                    + "When CAT is working, the radio's name shows in green at the right of the "
                    + "status bar. Anything else there means it is not.",
                    "CW Text", this);
                return;
            }

            // Toggle/stop: if a CW message is already being sent, a second press aborts it
            // (same pattern as SSB voice messages, using the radio-specific CW stop command).
            int? currentMessageNumber = activeVoiceMessageNumber ?? pendingVoiceMessageNumber;

            if (currentMessageNumber.HasValue && byPort)
            {
                StopCwByPort();
                ClearVoiceMessageState();
                if (currentMessageNumber.Value == messageNumber) return;
            }
            else if (currentMessageNumber.HasValue)
            {
                CwDecodeWindow.CatCwStopped();
                string stopCommand = CwRadio.BuildCwStopCommand(rigType);

                if (!string.IsNullOrWhiteSpace(stopCommand) && !TrySendOmniRigCustomCommand(stopCommand))
                {
                    HolyMessageBox.ShowWarning(
                    "Failed to stop the CW message on " + rigType + ".\n\n"
                    + "The radio may still be transmitting.\n\n"
                    + "Stop it at the radio itself - press its own key, or change mode.",
                    "CW Text", this);
                    return;
                }

                ClearVoiceMessageState();

                if (currentMessageNumber.Value == messageNumber)
                {
                    return;
                }
            }

            string storedText = storedTextOverride ?? GetCwMessageText(messageNumber);

            // BUTTON 1 IS THE CQ - see PaintCqMessageButton. Everything below this line treats the
            // question as any other text: it is expanded, sent and monitored the same way. Not for
            // ESM's texts, which are the keyer's own twelve and carry their own first button.
            bool isCqButton = messageNumber == 1 && storedTextOverride == null && !CwKeyboardWindow.MsgAnswerSetOn;
            if (isCqButton && CwKeyboardWindow.ShouldAskQrl(RxFrequencyHz()))
                storedText = CwKeyboardWindow.QrlText();

            if (string.IsNullOrWhiteSpace(storedText))
            {
                HolyMessageBox.ShowWarning("CW text " + messageNumber + " is empty. Right-click the button to edit it.", "CW Text", this);
                return;
            }

            // A macro with nothing behind it is said plainly here, rather than keyed as a silence in
            // the middle of the message.
            string macroProblem = DescribeCwMacroProblem(storedText);

            if (macroProblem != null)
            {
                HolyMessageBox.ShowWarning("CW text " + messageNumber + " cannot be sent: " + macroProblem + ".", "CW Text", this);
                return;
            }

            string cwText = ExpandCwMacros(storedText);
            bool logsQso = CwMacroMarks.CwMacroLogsQso(storedText);
            bool wipesForm = CwMacroMarks.CwMacroWipesForm(storedText);
            string folder = MacroFolders.FolderIn(storedText);

            if (string.IsNullOrWhiteSpace(cwText))
            {
                // A button that only logs is a button doing its job, not an empty one.
                if (logsQso || wipesForm || folder != null || MacroPrograms.NamesIn(storedText).Count > 0) { RunCwMacroActions(logsQso, wipesForm, folder, storedText); return; }

                HolyMessageBox.ShowWarning(
                    "CW text " + messageNumber + " has nothing a keyer can send.\n\n"
                    + "Only letters, digits and  . , ? / @ = + - [ ] ^  go out over the air.\n\n"
                    + "Right-click the button to change its text.",
                    "CW Text", this);
                return;
            }

            // FROM A PORT: HolyLogger keys it. The monitor and the button state follow the keying
            // thread itself (OnCwPortBusyChanged) rather than the radio's transmit flag.
            if (byPort)
            {
                if (!SendCwByPort(cwText))
                {
                    HolyMessageBox.ShowWarning(PortKeyerTrouble() + "\n\nNothing was sent.", "CW Text", this);
                    return;
                }

                pendingVoiceMessageNumber = messageNumber;
                activeVoiceMessageNumber = null;
                pendingVoiceMessageDeadlineUtc = DateTime.UtcNow.AddSeconds(30);
                WatchMessageEnd();
                if (isCqButton) CwKeyboardWindow.RememberCq(RxFrequencyHz());
                ShowCwSendMonitor(cwText);
                RunCwMacroActions(logsQso, wipesForm, folder, storedText);
                return;
            }

            AskIcomBreakInBeforeCw(rigType);

            // > AND < IN IT: cut at the marks, with the speed changed between the pieces - see StartMsgSpeedPieces.
            if (CwRadio.HasSpeedMarks(cwText) && CwRadio.CanKeyCw(rigType))
            {
                StopMsgPieces();
                if (!StartMsgSpeedPieces(rigType, cwText))
                {
                    HolyMessageBox.ShowWarning(
                        "Failed to send the CW text to " + rigType + ".\n\n"
                        + "Nothing was sent.\n\n"
                        + "When CAT is working, the radio's name shows in green at the right of the "
                        + "status bar. Anything else there means it is not.",
                        "CW Text", this);
                    return;
                }

                pendingVoiceMessageNumber = messageNumber;
                activeVoiceMessageNumber = null;
                pendingVoiceMessageDeadlineUtc = DateTime.UtcNow.AddSeconds(30);
                WatchMessageEnd();
                if (isCqButton) CwKeyboardWindow.RememberCq(RxFrequencyHz());
                ShowCwSendMonitor(cwText);
                RunCwMacroActions(logsQso, wipesForm, folder, storedText);
                return;
            }

            // A Yaesu takes two commands - the text into memory 5, then that memory played - so it is
            // handled before the single-command path rather than inside it.
            CwDecodeWindow.CatCwSent(cwText, CwWpmNow());   // the decoder: our sending, not his station
            string[] yaesu = CwRadio.BuildYaesuCwCommands(rigType, cwText);
            if (yaesu != null)
            {
                foreach (string one in yaesu)
                {
                    if (TrySendOmniRigCustomCommand(one)) continue;

                    HolyMessageBox.ShowWarning(
                        "Failed to send the CW text to " + rigType + ".\n\n"
                        + "Nothing was sent.\n\n"
                        + "When CAT is working, the radio's name shows in green at the right of the "
                        + "status bar. Anything else there means it is not.",
                        "CW Text", this);
                    return;
                }

                pendingVoiceMessageNumber = messageNumber;
                activeVoiceMessageNumber = null;
                pendingVoiceMessageDeadlineUtc = DateTime.UtcNow.AddSeconds(30);
                WatchMessageEnd();

                // ONLY NOW, WITH SOMETHING REALLY GOING OUT. Marked any earlier, an empty button or a
                // macro that could not be filled in would count as having called on this frequency,
                // and the question would then be skipped where it was most needed.
                if (isCqButton) CwKeyboardWindow.RememberCq(RxFrequencyHz());

                ShowCwSendMonitor(cwText);
                RunCwMacroActions(logsQso, wipesForm, folder, storedText);
                return;
            }

            // Too long for one command: the first piece now, the rest after it (StartMsgPieces).
            StopMsgPieces();
            List<string> pieces = CwRadio.SplitLongCwText(rigType, cwText);
            string command = pieces != null ? CwRadio.BuildCwChunkCommand(rigType, pieces[0])
                                            : CwRadio.BuildCwSendCommand(rigType, cwText);

            if (command == null)
            {
                HolyMessageBox.ShowWarning(
                    "CW text keying via CAT is not supported for this radio model (" + rigType + ").\n\n"
                    + "Nothing was sent.\n\n"
                    + (string.IsNullOrEmpty(CwRadio.RigFileTrouble) ? string.Empty : CwRadio.RigFileTrouble + "\n\n")
                    + "Use the radio's own memory keyer instead.",
                    "CW Text", this);
                return;
            }

            if (!TrySendOmniRigCustomCommand(command))
            {
                HolyMessageBox.ShowWarning(
                    "Failed to send the CW text to " + rigType + ".\n\n"
                    + "Nothing was sent.\n\n"
                    + "When CAT is working, the radio's name shows in green at the right of the "
                    + "status bar. Anything else there means it is not.",
                    "CW Text", this);
                return;
            }

            pendingVoiceMessageNumber = messageNumber;
            activeVoiceMessageNumber = null;
            pendingVoiceMessageDeadlineUtc = DateTime.UtcNow.AddSeconds(30);
            WatchMessageEnd();

            // The rest of a long text, handed over piece by piece - see SplitLongCwText.
            if (pieces != null) StartMsgPieces(rigType, pieces);

            if (isCqButton) CwKeyboardWindow.RememberCq(RxFrequencyHz());

            ShowCwSendMonitor(cwText);
            RunCwMacroActions(logsQso, wipesForm, folder, storedText);
        }

        // ── A LONG MSG TEXT GOES IN PIECES (his bug, 2026-11-23) ─────────────────────────────
        //
        // One CAT command carries at most 30 characters on an Icom (its CI-V reference: "Send CW
        // messages, up to 30 characters") and 24 on Kenwood/Elecraft. A Msg button used to send its
        // whole text as ONE command, cut to that length - and on the Icom the 00 byte in front of the
        // text counts too, so a 42-letter macro went out as 31 bytes and the IC-7610 answered NG:
        // nothing was keyed at all (his log, 23:07-23:08). The keyer window never had this problem:
        // it hands the radio 12 characters at a time, each piece just before the last one ends. The
        // Msg buttons now do the same, with the same piece size, cut at spaces, and the same lead.
        // Text short enough for one command still goes as one command, exactly as before.
        private readonly Queue<string> _msgPieces = new Queue<string>();
        private string _msgPiecesRig;
        private DateTime _msgPiecesBusyUntil = DateTime.MinValue;
        private System.Windows.Threading.DispatcherTimer _msgPiecesTimer;
        private static readonly TimeSpan MsgPiecesLead = TimeSpan.FromSeconds(0.6);   // the keyer's Lead

        // ── > AND < IN A MSG TEXT, OVER CAT (his request, 2026-12-13) ────────────────────────
        //
        // The same queue, with each run of marks a piece of its own: when its turn comes the radio is left to
        // finish what it has, its speed is changed, and the next piece follows at once. A Yaesu, which plays one
        // memory at a time, is also waited for until it is back in receive. False when the first text was not sent.
        private bool _msgSpeed;             // this message changes the speed
        private int _msgSpeedOffset;
        private string _msgBefore;          // the text piece handed over last
        private DateTime _msgSpeedAskedUtc;

        private bool StartMsgSpeedPieces(string rigType, string cwText)
        {
            _msgPieces.Clear();
            foreach (string piece in CwRadio.SpeedPieces(rigType, cwText)) _msgPieces.Enqueue(piece);
            _msgPiecesRig = rigType;
            _msgPiecesBusyUntil = DateTime.MinValue;
            _msgSpeed = true;
            _msgSpeedOffset = 0;
            _msgBefore = string.Empty;

            // ITS SPEED ASKED FIRST. With the keyer closed nobody asks, and he may have turned the radio's own
            // knob since: "back to his speed" would then be back to an old one.
            _msgSpeedAskedUtc = DateTime.UtcNow;
            AskRadioCwSpeed();

            if (!SendNextSpeedPiece()) { StopMsgPieces(); return false; }
            StartMsgPiecesTimer(30);
            return true;
        }

        // Everything whose time has come. False when the radio did not take it.
        private bool SendNextSpeedPiece()
        {
            bool yaesu = CwRadio.IsYaesuKeyer(_msgPiecesRig);
            while (_msgPieces.Count > 0)
            {
                DateTime now = DateTime.UtcNow;
                string piece = _msgPieces.Peek();
                bool marks = CwRadio.IsSpeedMark(piece[0]);
                if (yaesu && _msgBefore.Length > 0 && Rig != null && Rig.Tx == (OmniRig.RigParamX)PM_TX) return true;

                if (marks)
                {
                    if (now < _msgPiecesBusyUntil + CwRadio.SpeedChangeAfter(_msgBefore, _msgPieces.Count > 1, CwWpmGoingOut())) return true;
                    // No answer in a second: the text goes out all at the one speed.
                    bool heard = cwSpeedHeardUtc >= _msgSpeedAskedUtc;
                    if (!heard && now - _msgSpeedAskedUtc < TimeSpan.FromSeconds(1)) return true;
                    _msgPieces.Dequeue();
                    _msgSpeedOffset += CwRadio.SpeedOffset(piece);
                    if (heard || cwSpeedOffset != 0) ChangeCwSpeedBy(_msgSpeedOffset);
                    else Log.Warn("CW macro speed: the radio did not say its speed - not changed.");
                    if (_msgPieces.Count == 0) return true;
                    piece = _msgPieces.Peek();
                }
                else if (now + (yaesu ? TimeSpan.Zero : MsgPiecesLead) < _msgPiecesBusyUntil) return true;

                _msgPieces.Dequeue();
                CwDecodeWindow.CatCwSent(piece, CwWpmGoingOut());
                string[] commands = CwRadio.BuildYaesuCwCommands(_msgPiecesRig, piece)
                                    ?? new[] { CwRadio.BuildCwChunkCommand(_msgPiecesRig, piece) };
                foreach (string one in commands)
                    if (one == null || !TrySendOmniRigCustomCommand(one)) return false;

                _msgBefore = piece;
                _msgPiecesBusyUntil = (_msgPiecesBusyUntil > now ? _msgPiecesBusyUntil : now) + CwRadio.CwKeyingTime(piece, CwWpmGoingOut());
            }
            return true;
        }

        private void StartMsgPiecesTimer(int milliseconds)
        {
            if (_msgPiecesTimer == null)
            {
                _msgPiecesTimer = new System.Windows.Threading.DispatcherTimer();
                _msgPiecesTimer.Tick += (s, e) => SendNextMsgPiece();
            }
            _msgPiecesTimer.Interval = TimeSpan.FromMilliseconds(milliseconds);
            if (!_msgPiecesTimer.IsEnabled) _msgPiecesTimer.Start();
        }

        // The first piece has just gone out; the rest follow on a short tick.
        private void StartMsgPieces(string rigType, List<string> pieces)
        {
            _msgPieces.Clear();
            for (int i = 1; i < pieces.Count; i++) _msgPieces.Enqueue(pieces[i]);
            _msgPiecesRig = rigType;
            _msgPiecesBusyUntil = DateTime.UtcNow + CwRadio.CwKeyingTime(pieces[0], CwWpmNow());
            if (_msgPieces.Count == 0) return;

            StartMsgPiecesTimer(100);
        }

        private void SendNextMsgPiece()
        {
            try
            {
                if (_msgPieces.Count == 0) { _msgPiecesTimer.Stop(); return; }
                if (_msgSpeed)
                {
                    if (!SendNextSpeedPiece()) StopMsgPieces();
                    return;
                }
                DateTime now = DateTime.UtcNow;
                if (now + MsgPiecesLead < _msgPiecesBusyUntil) return;   // the radio still has enough

                string piece = _msgPieces.Dequeue();
                string command = CwRadio.BuildCwChunkCommand(_msgPiecesRig, piece);
                if (command == null || !TrySendOmniRigCustomCommand(command))
                {
                    StopMsgPieces();   // the rest would only key half a message
                    return;
                }

                DateTime from = _msgPiecesBusyUntil > now ? _msgPiecesBusyUntil : now;
                _msgPiecesBusyUntil = from + CwRadio.CwKeyingTime(piece, CwWpmNow());
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); StopMsgPieces(); }
        }

        // Stop pressed, or another message started: nothing more of this one goes out.
        private void StopMsgPieces()
        {
            _msgPieces.Clear();
            _msgPiecesBusyUntil = DateTime.MinValue;
            if (_msgSpeed) { _msgSpeed = false; ChangeCwSpeedBy(0); }     // back to his own speed
            if (_msgPiecesTimer != null) _msgPiecesTimer.Stop();
        }

        // Opens (or replaces) the CW sending monitor window for the given text. The cursor does not
        // start moving until the radio actually keys up (UpdateVoiceMessageState detects TX on);
        // this keeps the visual aligned with the real start of transmission regardless of CAT latency.
        private bool cwMonitorMixedSpeed;

        private void ShowCwSendMonitor(string cwText)
        {
            CloseCwSendMonitor(false);

            if (string.IsNullOrWhiteSpace(cwText))
            {
                return;
            }

            try
            {
                cwMonitorTotalUnits = CwSendMonitorWindow.ComputeTotalUnits(cwText);
                cwMonitorCursorStarted = false;
                cwMonitorMixedSpeed = CwRadio.HasSpeedMarks(cwText);

                // Asked again here because the keyer window may not be open, and it is the keyer that
                // normally keeps this number fresh. The answer arrives while the message is going out,
                // in time for the cursor's own speed to be set below on the next one.
                AskRadioCwSpeed();

                cwSendMonitor = new CwSendMonitorWindow(cwText, CwWpmNow(), "CW Sending");
                cwSendMonitor.Owner = this;
                cwSendMonitor.Closed += (s, e) =>
                {
                    if (ReferenceEquals(s, cwSendMonitor))
                    {
                        cwSendMonitor = null;
                    }
                };
                cwSendMonitor.Show();
            }
            catch
            {
                cwSendMonitor = null;
            }
        }

        // Called when the radio reports it has actually started transmitting. Starts the cursor and
        // records the real start time so we can learn the radio's true WPM when TX ends.
        // TOO SOON TO BE OVER. The radio's transmit flag is not a message boundary: with full break-in
        // it drops between characters, and the monitor - which closed the moment it saw the flag go
        // down - shut itself in the middle of the message and left the operator watching nothing while
        // the rest went out. So the flag is not believed until the text COULD have been sent, worked
        // out at a speed no station on earth exceeds. The keyer window has had this all along; the four
        // Msg buttons never did.
        private const double FastestPlausibleWpm = 60.0;
        private DateTime cwMonitorEarliestDoneUtc = DateTime.MinValue;

        // When the radio was first seen off air in THIS message. MinValue while it is keying.
        private DateTime cwTxOffSinceUtc = DateTime.MinValue;

        private void OnCwTransmitStarted()
        {
            cwMonitorStartUtc = DateTime.UtcNow;
            cwTxOffSinceUtc = DateTime.MinValue;
            cwMonitorEarliestDoneUtc = cwMonitorTotalUnits > 0
                ? DateTime.UtcNow.AddSeconds(cwMonitorTotalUnits * 1.2 / FastestPlausibleWpm)
                : DateTime.MinValue;

            if (cwSendMonitor != null && !cwMonitorCursorStarted)
            {
                cwMonitorCursorStarted = true;
                cwSendMonitor.UpdateWpm(CwWpmNow());
                cwSendMonitor.StartCursor();
            }
        }

        // Called when the radio reports it has returned to receive after keying our message.
        // Self-calibration: real elapsed TX seconds / PARIS units gives the unit duration, from which
        // we derive the radio's actual WPM (units/sec * 1.2). This refines the cursor speed used for
        // the next message, so changing the radio's keyer speed is automatically tracked.
        private void OnCwTransmitEnded()
        {
            if (cwMonitorCursorStarted && cwMonitorTotalUnits > 0 && !cwMonitorMixedSpeed)      // > and <: a mixed speed teaches nothing
            {
                double elapsed = (DateTime.UtcNow - cwMonitorStartUtc).TotalSeconds;
                if (elapsed > 0.2)
                {
                    double unitSeconds = elapsed / cwMonitorTotalUnits;
                    double measuredWpm = 1.2 / unitSeconds;
                    if (measuredWpm >= 5 && measuredWpm <= 80)
                    {
                        // HEAVY smoothing, not light. Each reading carries the error of a transmit
                        // state polled a few times a second, and at four-tenths' weight the number
                        // on screen moved after every message and never looked settled. At a fifth
                        // it takes a few messages to move and then stays where it is put.
                        cwLearnedWpm = (cwLearnedWpm * 0.8) + (measuredWpm * 0.2);
                        cwWpmMeasured = true;
                    }
                }
            }

            CloseCwSendMonitor(true);
        }

        // Closes the CW monitor. completed=true flashes the "done" state briefly and auto-closes;
        // completed=false freezes the cursor (used when the transmission was aborted).
        private void CloseCwSendMonitor(bool completed)
        {
            var monitor = cwSendMonitor;
            cwSendMonitor = null;
            cwMonitorCursorStarted = false;

            if (monitor == null)
            {
                return;
            }

            try
            {
                if (completed)
                {
                    monitor.Complete();
                }
                else
                {
                    monitor.Freeze();
                }
            }
            catch
            {
                try { monitor.Close(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }
    }
}
