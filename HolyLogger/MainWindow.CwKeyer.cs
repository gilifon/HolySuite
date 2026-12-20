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
    // The CW keyer window, the small keyer and the hand key.
    public partial class MainWindow
    {
        // ---- THE CW KEYER ----------------------------------------------------------------------
        //
        // The canned messages above send a whole text at one press. This is the other half: a window
        // the operator types into, going out of the radio as it is typed. The window itself is in
        // CwKeyboardWindow - see the note at the top of that file for how the pacing works and why the
        // typing is sent in chunks rather than letter by letter.
        //
        // IT OPENS ON ANY MODE, AND IT STILL GOES WHEN THE RADIO LEAVES CW. Those are not in
        // conflict, and the difference is who asked. The radio leaving CW takes the keyer with it,
        // because a keyer standing in front of an SSB radio is a trap - the operator types, presses
        // nothing, and hears nothing. But this window is also the ONLY place the twelve macros, the
        // two banks, the button labels and the keyer's own settings can be written, and a man does
        // that when he has a minute, which is not the minute he is calling CQ. So Ctrl+K and the View
        // menu open it whatever the radio is doing, and it then says plainly that nothing will go
        // out - the same answer already given for a radio that cannot be keyed by CAT at all (see
        // CannotKey). Opened by hand it stays: the closing is on the EDGE out of CW, which has
        // already passed (see UpdateVoiceMessageAvailabilityState).
        //
        // It also OPENS BY ITSELF the moment the radio goes to CW - the operator should not have to
        // The keyer window itself, while it is open.
        private CwKeyboardWindow cwKeyboard;

        // NOTHING TO SAY AND NOTHING TO SILENCE. This took a "silent" flag, because the auto-open
        // used to meet a refusal - no CAT, radio offline - and had to swallow the message box that
        // came with it. The window opens in all of those now and says on its own face why it cannot
        // send, so there is no message to keep quiet.
        private void OpenCwKeyboard([System.Runtime.CompilerServices.CallerMemberName] string from = "")
        {
            if (cwKeyboard != null)
            {
                cwKeyboard.Activate();
                return;
            }

            // NOTHING KEEPS THIS WINDOW SHUT ANY MORE - not a radio that cannot be keyed, not a mode
            // other than CW, and not CAT being down. It refused to open on all three, and it was the
            // wrong answer every time: the twelve macros, their names, the banks, the speed and the
            // whole gear window are SETTINGS, and a man sets them when he has a minute - which is
            // rarely the minute his radio is connected and in CW.
            //
            // What any of those takes away is SENDING, and only sending. WhyTheKeyerCannotSend says
            // which of them it is, in the operator's own words, and the window puts that across its
            // top and stops pretending it can key.
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);

            cwKeyboard = new CwKeyboardWindow(
                chunk =>
                {
                    // KEYED FROM A PORT: HolyLogger makes the Morse itself - see PortCwKeyer.
                    if (CwByPort) return SendCwByPort(chunk);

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
                },
                () =>
                {
                    StopMsgRepeat("CW stopped");
                    if (CwByPort) { StopCwByPort(); return; }

                    CwDecodeWindow.CatCwStopped();
                    string stop = CwRadio.BuildCwStopCommand(rigType);
                    if (!string.IsNullOrWhiteSpace(stop)) TrySendOmniRigCustomCommand(stop);
                },
                // From a port the speed is HolyLogger's own and exact, so there is nothing to learn.
                () => CwByPort ? CwPortWpm : cwLearnedWpm,
                () => CwByPort || cwWpmMeasured,
                CwRadio.CwChunkSizeFor(rigType),
                // Whether the radio is keying RIGHT NOW. The keyer times its line breaks from this
                // rather than from the program's estimate of how long the keying would take. From a
                // port it is known exactly: the keying thread says when it has finished.
                () => CwByPort ? CwPortBusy : Rig != null && Rig.Tx == (OmniRig.RigParamX)PM_TX,
                // Its eight buttons hold the same kind of text as the four here, so they get the same
                // macros and the same editor rather than copies of either.
                ExpandCwMacros,
                DescribeCwMacroProblem,
                // The keyer measures the radio's real keying speed too now, not only the Msg buttons.
                // Same light smoothing, so one odd reading cannot swing the estimate.
                measured =>
                {
                    if (CwByPort) return;       // the speed is set here, not measured
                    if (measured >= 5 && measured <= 80)
                    {
                        cwLearnedWpm = (cwLearnedWpm * 0.8) + (measured * 0.2);
                        cwWpmMeasured = true;
                    }
                },
                (title, text, name, keys) => ShowCwTextEditDialog(title, text, null, null, null, null, null,
                                                                  out _, name, null, keys),
                // Only so a keyer opening for the first time can take a COPY of the four Msg texts into
                // its own first four - see LoadButtonTexts. After that the two sets are apart.
                // THE CQ SET, ALWAYS - the macro editor reads and writes the Answer set on its own.
                n => GetCwMessageTextIn(false, n),
                // A Yaesu has no character buffer: the keyer must let each memory finish playing
                // before it writes the next one over the top of it. Not from a port: nothing is
                // written to the radio's memory there at all.
                !CwByPort && CwRadio.IsYaesuKeyer(rigType),

                // The WPM readout in its title bar shows what speeds this radio will accept: a
                // number read back from it that could not be one is dropped rather than shown, and
                // the wheel over it stops at both ends of the same range.
                (out int low, out int high) => KeyerSpeedRange(rigType, out low, out high),

                // What {LOG} and {WIPE} in a button's text do when that button is pressed.
                LogQsoFromCwMacro,
                WipeFormFromCwMacro)
            {
                Owner = this,
                Icon = Icon
            };

            cwKeyboard.CannotKey(WhyTheKeyerCannotSend());

            // And the other reason nothing may go out, the one that comes and goes with the mode
            // knob. Kept up to date from UpdateVoiceMessageAvailabilityState, which runs on every
            // ParamsChange the radio reports.
            cwKeyboard.SetCwMode(IsCwModeActive());

            // ONE OR THE OTHER. The lite keyer leaves the bar while this window is open: two places
            // to type CW into, both feeding one radio, is two half-sent messages.
            if (cwLiteKeyer != null) cwLiteKeyer.KeyerWindowOpen = true;

            // Enter with nothing waiting in the keyer's row walks the contact from there, the same
            // walk the main window's own Enter does - see TryHandleEsmEnter.
            cwKeyboard.EsmEnter = TryHandleEsmEnter;

            // The readout follows the radio's own knob from here on - see BuildCwSpeedReadCommand.
            cwKeyboard.AskSpeed = AskRadioCwSpeed;

            // The key icon in its title bar, pressed with the mouse - see HandKeyDown.
            cwKeyboard.HandKeyDown = HandKeyDown;
            cwKeyboard.HandKeyUp = HandKeyUp;

            // {MACROSET:name} in a keyer button - see ActivateMacroFolder.
            cwKeyboard.SwitchFolder = ActivateMacroFolder;

            // {RUN:name} in a keyer button - see RunMacroPrograms.
            cwKeyboard.RunPrograms = RunMacroPrograms;

            cwKeyboard.CanSendSkAndAs = CanSendSkAndAsNow;
            cwKeyboard.SignTrouble = SignTroubleNow;
            cwKeyboard.ChangeSpeed = ChangeCwSpeedBy;            // > and < in a macro
            cwKeyboard.KeysSpeedMarksItself = () => CwByPort;
            cwKeyboard.SpeedShown = CwSpeedShown;

            // The BK-IN button beside its speed - see AskRadioBreakIn.
            cwKeyboard.BreakInPress = PressBreakIn;
            cwKeyboard.ShowBreakIn(_breakInState);

            // And the wheel over that readout sets it - see SetRadioCwSpeed.
            cwKeyboard.SetSpeed = wpm => SetRadioCwSpeed(rigType, wpm);

            // The CQ button holds two texts and is edited as two - see EditCqButton.
            cwKeyboard.EditTwoTexts = (string title, string mainText, ref string extraText,
                                       CwKeyboardWindow.ButtonName name,
                                       CwKeyboardWindow.ButtonName askingName,
                                       CwKeyboardWindow.KeyerKeyEdit keys) =>
            {
                string extra;
                string result = ShowCwTextEditDialog(
                    title, mainText,
                    "Calls CQ",
                    "Asks whether the frequency is free",
                    "Sent instead of the CQ when the radio has moved off the frequency it last called "
                    + "on, or has sat on it too long without calling. Recommended: QRL?",
                    extraText,
                    "What the button sends once QRL was asked",
                    out extra, name, askingName, keys);

                extraText = extra;
                return result;
            };

            // The macro editor writes the four Msg texts as well as the keyer's own twelve.
            // The CQ set, always; all four faces redrawn, because the editor saves the Answer set
            // just before this and the buttons may be showing that one.
            cwKeyboard.SetMsgText = (number, text) =>
            {
                SetCwMessageTextIn(false, number, text);
                UpdateMessageButtonLabels();
            };

            // Where the radio is listening, so the CQ button can tell a frequency it has already called
            // on from one it has only just arrived at - see ShouldAskQrl.
            cwKeyboard.RadioFrequencyHz = RxFrequencyHz;
            cwKeyboard.MacroPressed = PutCursorInDxCallsign;
            cwKeyboard.FKeyPressed = PressKeyerKey;
            cwKeyboard.PressTakenByRepeat = KeyerRepeatTakesPress;
            cwKeyboard.SpaceTakenByRepeat = SpaceStopsRepeat;
            cwKeyboard.TypedInRow = () => StopMsgRepeat("typing in the keyer");
            ApplyAlwaysOnTop();   // Options > User Interface > Always on top

            cwKeyboard.Closed += (s, e) =>
            {
                cwKeyboard = null;
                if (_repeatKeyer >= 0 || _heldKeyer >= 0) StopMsgRepeat("the keyer closed");
                // Closed by him IN CW: closed at the next start too, and the next time the radio comes
                // into CW. Closed by him OUTSIDE CW says nothing about CW - see CwWindowRule. Not when
                // the program closed it, or is going.
                if (!_keyerClosingByProgram && !_isShutdownCleanupDone)
                {
                    bool inCw = IsCwModeActive();
                    RememberCwKeyerOpen(CwWindowRule.OpensWithCwAfterClose(
                        Properties.Settings.Default.CwKeyerWindowWasOpen, byHand: true, inCw: inCw));
                }
                LogCwWindowClosed("CW keyer", ref _cwKeyerCloseWhy,
                                  Properties.Settings.Default.OpenCwKeyerOnCw && Properties.Settings.Default.CwKeyerWindowWasOpen);
                UpdateActionKeyLabels();
                TakeBackTheKeyboard();

                // And the one line comes back to the bar - see CanTypeCwOnTheBar.
                if (cwLiteKeyer != null) cwLiteKeyer.KeyerWindowOpen = false;
            };
            cwKeyboard.Show();
            RememberCwKeyerOpen(true);
            Log.Warn("CW WINDOW  CW keyer opened, asked for by " + from + " | " + CwWindowsRadioNote());

            // The CW decoder is NOT opened or closed with the keyer (his rule, 2026-10-21): each window
            // has its own control, from the View menu. It used to come up with the keyer and go down
            // with it, so closing the decoder and then opening the keyer brought the decoder back.
            UpdateActionKeyLabels();
            RefreshEsmHint();   // its first four buttons show the ESM hint from the moment it opens
        }

        // ADD AND CLEAR SAY WHICH KEY PRESSES THEM, AND ONLY WHILE IT REALLY DOES. With the keyer
        // open F1 and F9 are two of its twelve macros, so a button still reading "Add (F1)" would be
        // telling the operator something that is no longer true - press F1 then and a CQ goes out.
        // The keyer opens and closes with CW, so in SSB the two keys are always the operator's and
        // the labels always name them.
        private void UpdateActionKeyLabels()
        {
            bool keysAreOurs = cwKeyboard == null;

            // WHAT THE BUTTON DOES, AND ONLY THEN WHICH KEY DOES IT. Editing a QSO the two read
            // Update and Exit; a new one, Add and Clear. The key is added to whichever word it is,
            // and only while the key is really ours.
            //
            // BOTH LABELS ARE WRITTEN HERE AND NOWHERE ELSE. There was a second place - it painted
            // "Add (F1)" and "Clear (F9)" whenever the form changed between new and editing, with no
            // idea the keyer was open, and it did it by REPLACING the Clear button's whole content.
            // That threw away the text block this line writes to, so from the first edit onwards the
            // Clear button could never lose its "(F9)" again however often this ran. Which is exactly
            // what an operator saw: the keyer open, Add reading "Add", and Clear still promising F9
            // that belonged to the keyer's ninth macro.
            string addWord = state == State.Edit ? "Update" : "Add";
            string clearWord = state == State.Edit ? "Exit" : "Clear";

            if (AddBtn != null) AddBtn.Content = keysAreOurs ? addWord + " (F1)" : addWord;
            if (ClearBtnText != null) ClearBtnText.Text = keysAreOurs ? clearWord + " (F9)" : clearWord;

            // AND THE SAME FOR THE FOUR MSG KEYS. They carry F5 to F8, and while the keyer is open
            // those four keys are its own macros - the same key printed on two windows meaning two
            // different things is exactly what the operator asked about. Which line the key goes on
            // depends on whether he has named the button, so it is decided in one place:
            // UpdateMessageButtonLabel.
            UpdateMessageButtonLabels();
        }

        private static void ShowMessageKeyName(Button button, string keyName)
        {
            var panel = button != null ? button.Content as StackPanel : null;
            if (panel == null || panel.Children.Count < 2) return;

            // The key line shares its row with the SSB source picture (MainWindow.AudioMessages), so it
            // sits inside a Grid now; the row's own visibility is settled by ShowMessageSourceIcon.
            TextBlock keyLine = panel.Children[1] as TextBlock;
            if (keyLine == null && panel.Children[1] is Grid keyRow && keyRow.Children.Count > 0)
                keyLine = keyRow.Children[0] as TextBlock;
            if (keyLine == null) return;

            // COLLAPSED, NOT EMPTIED. An empty line still takes its height, which left the name sitting
            // in the top half of the button with a gap under it. Out of the layout altogether, the name
            // has the whole keycap and centres itself in it - and the button is the same size either
            // way, because its height is fixed in the XAML.
            bool showing = !string.IsNullOrEmpty(keyName);
            keyLine.Text = keyName;
            keyLine.Visibility = showing ? Visibility.Visible : Visibility.Collapsed;
        }

        // THE KEYBOARD COMES BACK HERE WHEN THE KEYER GOES AWAY. Closing it with its own X left no
        // window holding the keys at all, so Ctrl+K - the very key that opens it again - went nowhere
        // and it took a click on the log before anything responded. An owned window closing is
        // supposed to hand activation back to its owner; this one wears its own chrome and does not,
        // so it is asked for outright. AFTER the close has finished, or there is nothing to activate.
        private void TakeBackTheKeyboard()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { Activate(); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }), DispatcherPriority.Background);
        }

        // WHY NOTHING CAN GO OUT, OR NULL WHEN IT CAN. Three reasons and they are answered in the
        // order the operator would meet them: no CAT at all, a radio that is not answering, and a
        // radio no maker's command will key. The mode is NOT here - the keyer is told that separately
        // (SetCwMode), because it comes and goes with a knob rather than with the equipment.
        private string WhyTheKeyerCannotSend()
        {
            // From a port, CAT is not needed at all - only the port.
            if (CwByPort) return PortKeyer() != null ? null : PortKeyerTrouble();

            if (!Properties.Settings.Default.EnableOmniRigCAT || OmniRigEngine == null || Rig == null)
                return "CAT is off, so nothing typed or pressed here will go out. Everything else "
                     + "works: right-click a button to write its macro, and the gear holds the rest. "
                     + "Tick Enable Omni-Rig CAT in Options > General to send.";

            if (Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
                return "The radio is not answering, so nothing typed or pressed here will go out. "
                     + "Everything else works. When CAT is working the radio's name shows in green at "
                     + "the right of the status bar.";

            string rigType = NormalizeRigType(Rig.RigType);

            if (!CwRadio.CanKeyCw(rigType))
                return "This radio (" + rigType + ") cannot be keyed by CAT, so nothing typed here "
                     + "will go out. Send CW from the radio's own memory keys."
                     + (string.IsNullOrEmpty(CwRadio.RigFileTrouble) ? string.Empty : "  " + CwRadio.RigFileTrouble)
                     + "  You can still write and edit the macros below - right-click one.";

            return null;
        }

        private void CloseCwKeyboard()
        {
            if (cwKeyboard == null) return;

            try { cwKeyboard.Close(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            cwKeyboard = null;
            UpdateActionKeyLabels();
            TakeBackTheKeyboard();
        }

        // -- THE LITE KEYER ON THE MENU ROW ------------------------------------------------------
        //
        // The window is the full keyer; this is the one line. It is on the bar only while that window
        // is closed and only while this radio can actually be keyed in CW - see CwLiteKeyer, which
        // holds the typing and the tinting. Everything below is the radio end of it, and it is the
        // same radio end the keyer window uses.
        private CwLiteKeyer cwLiteKeyer;

        private void BuildCwLiteKeyer()
        {
            if (cwLiteKeyer != null || CwLiteKeyerHost == null) return;

            cwLiteKeyer = new CwLiteKeyer(
                SendCwChunkToRadio,
                StopCwOnRadio,
                () => CwByPort ? CwPortBusy : Rig != null && Rig.Tx == (OmniRig.RigParamX)PM_TX,
                () => CwRadio.CwChunkSizeFor(NormalizeRigType(Rig != null ? Rig.RigType : null)),
                () => !CwByPort && CwRadio.IsYaesuKeyer(NormalizeRigType(Rig != null ? Rig.RigType : null)),
                CanTypeCwOnTheBar,
                AskRadioCwSpeed);
            cwLiteKeyer.CanSendSkAndAs = CanSendSkAndAsNow;
            cwLiteKeyer.SignTrouble = SignTroubleNow;
            cwLiteKeyer.SpeedShown = CwSpeedShown;

            // The wheel over its WPM number sets the radio, the same wheel the keyer window carries -
            // see SetRadioCwSpeed. The rig is read at the moment it is turned, not now.
            cwLiteKeyer.SetSpeed = wpm => SetRadioCwSpeed(NormalizeRigType(Rig != null ? Rig.RigType : null), wpm);
            cwLiteKeyer.SpeedRange = (out int low, out int high) =>
                KeyerSpeedRange(NormalizeRigType(Rig != null ? Rig.RigType : null), out low, out high);

            cwLiteKeyer.HandKeyDown = HandKeyDown;
            cwLiteKeyer.HandKeyUp = HandKeyUp;
            cwLiteKeyer.BreakInPress = PressBreakIn;
            cwLiteKeyer.ShowBreakIn(_breakInState);

            CwLiteKeyerHost.Content = cwLiteKeyer;
            cwLiteKeyer.KeyerWindowOpen = cwKeyboard != null;
        }

        // THE KEY ICON AS A STRAIGHT KEY (his request, 2026-11-26). Mouse down on the icon in the keyer
        // window or on the bar holds the keying line on, mouse up lets it go - the same line his own key
        // is wired to. COM PORT ONLY for now: with CW via CAT the radio is handed text, and whether any
        // radio has a CAT command that holds the key down is still to be checked in the makers' manuals.
        // False - and nothing is keyed - outside CW, or when the port is not there.
        private bool HandKeyDown()
        {
            // A PRESS THAT CANNOT KEY SAYS WHY (his request, 2026-12-03): with CW via CAT the key did
            // nothing at all and he could not tell why. Shown once the press is over - a window opened
            // inside the mouse press would take its mouse-up.
            string why = HandKeyTrouble(out bool inOptions);
            if (why != null)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (inOptions) OfferUploadServiceOptions(why, "CW key", o => o.GeneralItem);
                    else HolyMessageBox.ShowWarning(why, "CW key", this, fitLongestLine: true);
                }));
                return false;
            }
            var keyer = PortKeyer();
            if (keyer == null) return false;
            CheckRadioUsbKeying();     // the radio's own USB port: is the radio set to key from it?

            // Break-in has to be on for the key to transmit, as with any sending from here.
            if (IsCatLive()) AskIcomBreakInBeforeCw(NormalizeRigType(Rig != null ? Rig.RigType : null));
            return keyer.HandDown();
        }

        private void HandKeyUp()
        {
            if (portCwKeyer != null) portCwKeyer.HandUp();
        }

        // The first reason the key icon cannot key, in plain words; null when it can. inOptions: the
        // fix is in Options > General, so the message gets an Open Options button. A text already going
        // out is not a trouble - the press is refused quietly then, as before.
        private string HandKeyTrouble(out bool inOptions)
        {
            inOptions = true;
            string usbToo = UsbKeyingHint();   // the radio on CAT: can it key over its own USB cable?

            if (!string.Equals(Properties.Settings.Default.CwVia, "PORT", StringComparison.OrdinalIgnoreCase))
                return "This key sends CW only by a COM port.\n" + usbToo
                       + "\n\nPress Open Options and, under CW via, choose \"Key from\".";

            if (string.IsNullOrWhiteSpace(Properties.Settings.Default.CwKeyPort))
                return "No keying port is chosen.\n" + usbToo
                       + "\n\nPress Open Options and choose the port beside \"Key from\".";

            if (PortKeyer() == null)
            {
                string why = PortKeyerTrouble()
                    .Replace(" Choose the port in Options > General.", string.Empty)
                    .Replace(" Choose it in Options > General.", string.Empty);
                if (why.EndsWith("is being used by another program.", StringComparison.Ordinal))
                {
                    inOptions = false;
                    return why + "\nClose that program and try again.";
                }
                return why + "\n\nPress Open Options and choose the keying port.";
            }

            if (!IsCwModeActive())
            {
                inOptions = false;
                return NotInCwText().Replace(" and press Test again.", ".");
            }
            return null;
        }

        private void CwKeyboardMenuItem_Click(object sender, RoutedEventArgs e)
        {
            OpenCwKeyboard();
        }

        // Whether the radio was in CW and reachable last time this was worked out, so the keyboard is
        // opened on the CHANGE into CW and not on every pass through it.
        private bool _cwKeyboardWasWanted = false;

        // THE KEYER WINDOW IS SHOWN UNLESS HE CLOSED IT (his rule, 2026-10-21: "the user must know that there is a
        // keyer window"). He closed it, closed HolyLogger, and at the next start it came up again because the
        // radio was in CW; then, closed in CW, it came up again the moment the radio went to SSB and back.
        // Now one rule: closed BY HIM, it stays closed - at the next start and when the radio comes back into
        // CW - until he opens it himself (Ctrl+K, the View menu). Not closed by him, it comes up at start
        // only with the radio in CW (2026-12-11 - before, in any mode), and with the radio coming into CW. Closed by the program (the
        // radio leaving CW, a contest without CW) does not count as his.
        private bool _keyerClosingByProgram;

        private void CloseCwKeyboardByProgram(string why)
        {
            if (cwKeyboard != null) _cwKeyerCloseWhy = why;
            _keyerClosingByProgram = true;
            try { CloseCwKeyboard(); }
            finally { _keyerClosingByProgram = false; }
        }

        // WHY A CW WINDOW CLOSED (4X1ZQ's report, 2026-12-09: the keyer and the decoder "shut suddenly",
        // and his log had nothing to say about it). Every open and close of the two CW windows goes into
        // the log with who asked for it and what the radio was doing at that moment, so the next report
        // can be read rather than guessed at. The program's own closes set the reason just before they
        // close; a close with no reason set is his own (its X, Ctrl+K, the View menu) or the program going.
        string _cwKeyerCloseWhy, _cwDecodeCloseWhy;

        void LogCwWindowClosed(string window, ref string why, bool opensAgainWithCw)
        {
            try
            {
                string reason = why ?? (_isShutdownCleanupDone ? "the program is closing"
                                                               : "by hand (its X, Ctrl+K or the View menu)");
                why = null;
                Log.Warn("CW WINDOW  " + window + " closed: " + reason + " | " + CwWindowsRadioNote()
                         + " | opens again by itself with CW: " + (opensAgainWithCw ? "yes" : "no"));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // What the program believed about the radio at that moment - the very things the CW windows
        // follow (see UpdateVoiceMessageAvailabilityState): CAT online, the radio's mode, the Mode box
        // (what IsCwModeActive falls back to when the radio is not online), and Manual mode.
        string CwWindowsRadioNote()
        {
            try
            {
                bool online = Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null && Rig != null
                              && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;
                string rigMode = online ? (GetNormalizedRigMode() ?? "?") : "-";
                string boxMode = CB_Mode != null ? CB_Mode.Text : "?";
                return "radio " + (online ? "online" : "NOT online") + ", radio mode " + rigMode
                       + ", Mode box " + boxMode + ", Manual " + (Properties.Settings.Default.isManualMode ? "on" : "off");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return "radio state not known"; }
        }

        // WITH NO RADIO THE MODE IS THE MODE BOX'S, so the keyer follows the box out of CW as it follows
        // the radio (his report, 2026-12-13: no radio connected, the box on SSB and the keyer still up).
        // Only the change out of CW closes it: a keyer he opens himself in SSB stays.
        private bool? _modeBoxWasCw;      // null until the box changes for the first time

        private void CloseCwKeyerIfModeBoxLeftCw(string mode, SelectionChangedEventArgs e)
        {
            if (_modeBoxWasCw == null)
                _modeBoxWasCw = e.RemovedItems.OfType<ComboBoxItem>().Any(i => (i.Content as string) == "CW");

            // Editing a QSO puts that QSO's mode in the box and then puts his own back: not a mode change.
            // Empty: the box is between two modes.
            if (state == State.Edit || string.IsNullOrEmpty(mode)) return;

            bool wasCw = _modeBoxWasCw.Value;
            _modeBoxWasCw = mode == "CW";

            bool radioOnline = Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null && Rig != null
                               && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;
            if (cwKeyboard == null || !CwWindowRule.ClosesWithModeBox(wasCw, mode == "CW", radioOnline)) return;

            // After the box has finished changing, not from inside its own event.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { if (!IsCwModeActive()) CloseCwKeyboardByProgram("the Mode box left CW, no radio"); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), DispatcherPriority.Background);
        }

        private static void RememberCwKeyerOpen(bool open)
        {
            if (Properties.Settings.Default.CwKeyerWindowWasOpen == open) return;
            Properties.Settings.Default.CwKeyerWindowWasOpen = open;
            SettingsFlush.RequestSave();
        }

        private void ReopenCwKeyerIfItWasOpen()
        {
            try
            {
                // A clean first start (ApplyFirstStartLayoutIfNeeded) brings the keyer up with CW only.
                if (_firstStartLayout && !IsCwModeActive()) return;
                if (cwKeyboard != null) return;

                if (CwWindowRule.OpensAtStart(Properties.Settings.Default.CwKeyerWindowWasOpen, IsCwModeActive()))
                    OpenCwKeyboard();
                else if (Properties.Settings.Default.CwKeyerWindowWasOpen)
                    Log.Warn("CW WINDOW  start: CW keyer not opened - the radio is not in CW; it opens when the radio comes into CW");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }

    // -- WHEN A CW WINDOW CLOSED BY HAND STAYS CLOSED -----------------------------------------------
    //
    // The CW keyer and the CW decoder open by themselves when the radio comes into CW, unless the
    // operator closed them himself. A friend's log of 2026-12-10 showed where that went wrong: the
    // keyer came up at the start with the radio in DIGI, he closed it there - it had nothing to do
    // in DIGI - and that was taken as "not in CW either", so going to CW opened nothing.
    //
    // HIS RULE NOW (2026-12-10): a close by hand counts only while the radio is IN CW. Closed outside
    // CW, the window still opens the next time the radio comes into CW.
    //
    // And the start of the program: the keyer comes up only with the radio in CW (2026-12-11).
    internal static class CwWindowRule
    {
        // "Opens by itself with CW" after a close. was: what it said before the close.
        internal static bool OpensWithCwAfterClose(bool was, bool byHand, bool inCw)
        {
            return (byHand && inCw) ? false : was;
        }

        // Does the window open as the radio comes into CW? always: his tick in Options, "Open ... on
        // any switching to CW" - it then opens also after he closed it by hand in CW. Not ticked, it
        // is as before: allowed (the keyer's older Options box; the decoder has none) and not closed
        // by hand in CW last time.
        internal static bool OpensOnComingIntoCw(bool always, bool allowed, bool wasOpen)
        {
            return always || (allowed && wasOpen);
        }

        // Does the keyer come up at the start of the program? HIS RULE (2026-12-11, log 33: it came up
        // at the start with the radio in SSB): only with the radio in CW. Outside CW it waits, and opens
        // when the radio comes into CW. This replaces the 2026-10-21 rule that brought it up in any mode.
        internal static bool OpensAtStart(bool wasOpen, bool inCwNow)
        {
            return wasOpen && inCwNow;
        }

        // Does the keyer close as the Mode box changes? Only as the box leaves CW, and only with no radio
        // answering: with one, the radio's own mode decides.
        internal static bool ClosesWithModeBox(bool boxWasCw, bool boxIsCw, bool radioOnline)
        {
            return boxWasCw && !boxIsCw && !radioOnline;
        }
    }
}
