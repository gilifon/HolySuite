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
    // Voice messages: which radio can play them, sending one, stopping it, and the state of the buttons.
    public partial class MainWindow
    {
        private void TriggerVoiceMessage(int messageNumber)
        {
            if (messageNumber < 1 || messageNumber > 4)
            {
                return;
            }

            if (MsgRepeatTakesPress(messageNumber)) return;

            Log.Warn(VoiceMsgTag + "Msg " + messageNumber + " pressed | " + VoiceMsgState());

            // RTTY sends its own text by its own road (FSK or AFSK) - see MainWindow.Rtty.
            if (!IsCwModeActive() && IsRttyModeActive())
            {
                Log.Warn(VoiceMsgTag + "Msg " + messageNumber + " goes to RTTY (the mode is RTTY)");
                TriggerRttyTextMessage(messageNumber);
                return;
            }

            // Sending needs the radio/CAT. The buttons stay enabled only so they can be right-clicked
            // to edit the CW text - but a left-click that did NOTHING AT ALL was the fault here: the
            // row dims and the reason sits in a tooltip, and a man pressing F5 does not hover.
            if (!_messageSendAvailable)
            {
                ExplainWhyMessageCannotBeSent();
                return;
            }

            if (IsCwModeActive())
            {
                Log.Warn(VoiceMsgTag + "Msg " + messageNumber + " goes to CW (the mode is CW)");
                TriggerCwTextMessage(messageNumber);
                return;
            }

            // HIS OWN RECORDINGS, played from this PC - see MainWindow.AudioMessages.
            if (AudioMessages.UsePc)
            {
                TriggerPcMessage(messageNumber);
                return;
            }

            if (!TryGetVoiceCommandProfile(out VoiceRadio.RadioVoiceCommandProfile profile, out string rigType, out string errorMessage))
            {
                Log.Warn(VoiceMsgTag + "Msg " + messageNumber + " NOT SENT (radio memory): " + (errorMessage ?? "no voice commands for " + rigType));
                HolyMessageBox.ShowWarning(errorMessage, "Voice Message", this);
                return;
            }

            int? currentMessageNumber = activeVoiceMessageNumber ?? pendingVoiceMessageNumber;

            if (currentMessageNumber.HasValue)
            {
                if (!string.IsNullOrWhiteSpace(profile.StopCommand) && !TrySendOmniRigCustomCommand(profile.StopCommand))
                {
                    HolyMessageBox.ShowWarning(
                    "Failed to stop the voice message on " + rigType + ".\n\n"
                    + "The radio may still be transmitting.\n\n"
                    + "Stop it at the radio itself - press its own key, or change mode.",
                    "Voice Message", this);
                    return;
                }

                ClearVoiceMessageState();

                if (currentMessageNumber.Value == messageNumber)
                {
                    PutCursorInDxCallsign();
                    return;
                }
            }

            string command = profile.MessageCommands[messageNumber - 1];

            if (string.IsNullOrWhiteSpace(command))
            {
                Log.Warn(VoiceMsgTag + "Msg " + messageNumber + " NOT SENT (radio memory): no command for this button on " + rigType);
                HolyMessageBox.ShowWarning(
                    "No voice message is set for this button on this radio.\n\n"
                    + "HolyLogger knows the commands for some radio models and not for others, and "
                    + "this is not one it knows. Send it from the radio's own memory buttons instead.",
                    "Voice Message", this);
                return;
            }

            if (!TrySendOmniRigCustomCommand(command))
            {
                Log.Warn(VoiceMsgTag + "Msg " + messageNumber + " NOT SENT (radio memory): OmniRig did not take " + command);
                HolyMessageBox.ShowWarning(
                    "Failed to send the voice message to " + rigType + ".\n\n"
                    + "Nothing was sent.\n\n"
                    + "When CAT is working, the radio's name shows in green at the right of the "
                    + "status bar. Anything else there means it is not.",
                    "Voice Message", this);
                return;
            }

            Log.Warn(VoiceMsgTag + "Msg " + messageNumber + " (radio memory) play command sent to " + rigType + ": " + command);
            pendingVoiceMessageNumber = messageNumber;
            activeVoiceMessageNumber = null;
            pendingVoiceMessageDeadlineUtc = DateTime.UtcNow.AddSeconds(30);
            WatchMessageEnd();
            PutCursorInDxCallsign();   // as after a CW macro (his request, 2026-12-12)
        }

        // ── WHY THAT BUTTON DID NOTHING ─────────────────────────────────────────────────────────
        //
        // SAID ONCE, NOT ON EVERY PRESS. F5 is a key a man leans on, and four message boxes in a row
        // are worse than the silence they replaced. The situation is remembered as the radio and the
        // reason together, so a different radio - or the same radio for a different reason - is
        // still worth saying out loud.
        private string _messageRefusalTold;

        private void ExplainWhyMessageCannotBeSent()
        {
            string gap = Environment.NewLine + Environment.NewLine;
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            string reason;

            if (AudioMessages.UsePc && !PcMessagesKeyByCat && !IsCwModeActive())
            {
                // No CAT needed for these - only SSB.
                reason = "These buttons play your recordings only in SSB." + gap
                       + "Set the Mode to SSB.";
            }
            else if (!Properties.Settings.Default.EnableOmniRigCAT || OmniRigEngine == null || Rig == null)
            {
                reason = "CAT is not available." + gap
                       + "Tick Enable CAT in Options > General, and check the radio is "
                       + "powered and its cable connected.";
            }
            else if (Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                reason = "The radio is offline." + gap
                       + "When CAT is working, the radio's name shows in green at the right of the "
                       + "status bar. Anything else there means it is not.";
            }
            else if (IsCwModeActive())
            {
                // In CW these buttons send CW text, and that path says its own piece with the
                // radio's name in it. Two answers to one press is one too many.
                Log.Warn(VoiceMsgTag + "NOT SENT: the Msg buttons are not available (CW)");
                return;
            }
            else if (!IsVoiceMessageModeActive())
            {
                reason = "These buttons play a message recorded in the radio itself, and the radio "
                       + "will only play one in SSB." + gap
                       + "In CW they send CW text instead.";
            }
            else
            {
                reason = "This radio (" + rigType + ") has no CAT command for playing a recorded "
                       + "voice message, so HolyLogger cannot start one." + gap
                       + "Record your messages on this PC instead: Tools > Audio Messages.";
            }

            string situation = rigType + "|" + reason;
            bool toldBefore = string.Equals(_messageRefusalTold, situation, StringComparison.Ordinal);
            // In the log EVERY time, even when the screen stays quiet because it was said already.
            Log.Warn(VoiceMsgTag + "NOT SENT: the Msg buttons are not available: " + reason.Replace(gap, " ")
                     + (toldBefore ? " (said on screen before - not shown again)" : " (shown on screen)"));
            if (toldBefore) return;
            _messageRefusalTold = situation;

            HolyMessageBox.ShowWarning(reason, "Voice Message", this);
        }

        // Aborts any message transmission in progress (SSB voice or CW) by sending the radio's stop
        // CAT command and resetting the message state. Returns true if something was actually stopped.
        // Best-effort: if the stop CAT command can't be sent we still reset state so the UI recovers.
        // Called by Esc (which otherwise clears the entry form).
        // Esc pressed in another window - the CW Decoder (2026-12-03). True when something was stopped.
        internal bool StopTransmissionFromEsc()
        {
            try { return StopActiveMessageTransmission(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private bool StopActiveMessageTransmission()
        {
            // A repeating message: in the silence between two sends there is nothing else to stop.
            bool wasRepeating = StopMsgRepeat("Esc");

            // Esc stops RTTY going out too, whichever way it was started.
            if (rttyKeyer != null && rttyKeyer.Busy)
            {
                StopRtty();
                return true;
            }

            // And a recording from this PC going out.
            if (_pcMsgNumber != 0 && StopPcMessage()) return true;

            // And PLAY's Listen to LAST / file - only in the speakers, but Esc stops it the same way.
            if (StopQsoListen()) return true;

            int? current = activeVoiceMessageNumber ?? pendingVoiceMessageNumber;

            // CW THAT NO MACRO BUTTON STARTED STOPS TOO (his report, 2026-12-03: Esc did not stop the CW).
            // A message from the keyer window - its F-keys, ; and ', or typing - goes out with no Macro
            // button marked, so this returned "nothing to stop" and Esc only cleared the form while the
            // COM port went on keying. Now the keyer's own sending and a busy keying port count as well.
            bool portBusy = CwPortBusy;
            bool keyerSending = cwKeyboard != null && cwKeyboard.IsSending;
            bool liteSending = cwLiteKeyer != null && cwLiteKeyer.IsSending;   // the small keyer on the bar
            if (!current.HasValue && !portBusy && !keyerSending && !liteSending)
                return wasRepeating;

            if (keyerSending) cwKeyboard.StopSendingNow();   // its typing row emptied and its own stop sent
            if (liteSending) cwLiteKeyer.StopSendingNow();   // its box emptied at once, not when the radio is back

            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);

            if (CwByPort && (IsCwModeActive() || portBusy))
            {
                StopCwByPort();
            }
            else if (IsCwModeActive())
            {
                CwDecodeWindow.CatCwStopped();
                string stopCommand = CwRadio.BuildCwStopCommand(rigType);
                if (!string.IsNullOrWhiteSpace(stopCommand))
                    TrySendOmniRigCustomCommand(stopCommand);
            }
            else if (TryGetVoiceCommandProfile(out VoiceRadio.RadioVoiceCommandProfile profile, out _, out _)
                     && !string.IsNullOrWhiteSpace(profile.StopCommand))
            {
                TrySendOmniRigCustomCommand(profile.StopCommand);
            }

            ClearVoiceMessageState();
            return true;
        }

        private bool TryGetVoiceCommandProfile(out VoiceRadio.RadioVoiceCommandProfile profile, out string rigType, out string errorMessage)
        {
            profile = null;
            if (!TryGetVoiceMessageAvailability(out rigType, out errorMessage))
            {
                return false;
            }

            profile = VoiceRadio.VoiceProfileFor(rigType);
            return profile != null;
        }



        private bool TryGetVoiceMessageAvailability(out string rigType, out string errorMessage)
        {
            rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            errorMessage = null;

            // RECORDINGS KEYED BY A COM PORT OR THE RADIO'S VOX NEED NO CAT AT ALL (his request,
            // 2026-11-25, for old radios) - only SSB, from the radio or from the Mode box.
            if (AudioMessages.UsePc && !PcMessagesKeyByCat)
            {
                if (PcMessagesSendableWithoutCat()) return true;
                errorMessage = "Voice-message buttons are available only in SSB mode.";
                return false;
            }

            if (!Properties.Settings.Default.EnableOmniRigCAT || OmniRigEngine == null || Rig == null)
            {
                errorMessage = "CAT is not available.";
                return false;
            }

            if (RigStatusNow() != OmniRig.RigStatusX.ST_ONLINE)
            {
                errorMessage = "The radio is offline.";
                return false;
            }

            // THE RADIO IS ASKED FOR ONCE, HERE. VoiceProfileFor is what decides whether this model
            // has a play-back command at all - and on an Icom it also has to reach OmniRig's rig
            // file for the address, which can fail on its own. Either way there is nothing to send.
            // NOT ASKED AT ALL when the messages come from this PC: then any radio CAT can key will do.
            if (!AudioMessages.UsePc && (string.IsNullOrWhiteSpace(rigType) || VoiceRadio.VoiceProfileFor(rigType) == null))
            {
                errorMessage = "Playing a recorded voice message by CAT is not supported for this radio model.";
                return false;
            }

            if (!IsVoiceMessageModeActive())
            {
                errorMessage = "Voice-message buttons are available only in SSB mode.";
                return false;
            }

            return true;
        }

        private string NormalizeRigType(string rigType)
        {
            return string.IsNullOrWhiteSpace(rigType) ? string.Empty : rigType.Trim();
        }

        private bool IsVoiceMessageModeActive()
        {
            if (Rig == null)
            {
                return false;
            }

            return string.Equals(GetNormalizedRigMode(), "SSB", StringComparison.OrdinalIgnoreCase);
        }

        // The band/mode matrix has three columns - SSB (phone), CW, DIGI. Parsing the log's mode as the
        // enum used to leave every name it did not know (FT8, FT4, RTTY, PSK31 ...) on the default, SSB,
        // so a digital QSO lit the phone row. Now: CW is CW, the voice modes are SSB, everything else
        // that is named is digital. An empty mode keeps the old default, SSB.
        private static HolyLogger.Mode MatrixModeOf(string mode)
        {
            string m = (mode ?? "").Trim().ToUpperInvariant();
            switch (m)
            {
                case "":
                case "SSB": case "USB": case "LSB": case "AM": case "FM":
                case "PH": case "PHONE": case "DIGITALVOICE":
                    return HolyLogger.Mode.SSB;
                case "CW":
                    return HolyLogger.Mode.CW;
                default:
                    return HolyLogger.Mode.DIGI;
            }
        }

        // A RADIO JUST CONNECTED HAS TOLD NOTHING YET: no mode and no frequency. That is not "DIGI". His log,
        // 2027-01-02: a click on Omni-Rig in the settings, and for 7 ms the radio "left CW" - the CW decoder was closed
        // and opened again. Until it tells, there is no mode, and the Mode box counts.
        // With a frequency it did tell: a radio whose OmniRig file does not read the mode stays DIGI, as before.
        internal static bool RadioToldNothingYet(int rawMode, long rxHz)
            => (rawMode == 0 || rawMode == PM_UNKNOWN) && rxHz <= 0;

        private string GetNormalizedRigMode()
        {
            if (Rig == null)
            {
                return null;
            }

            switch (RigModeNow())
            {
                case (OmniRig.RigParamX)PM_CW_L:
                case (OmniRig.RigParamX)PM_CW_U:
                    return "CW";
                case (OmniRig.RigParamX)PM_SSB_L:
                case (OmniRig.RigParamX)PM_SSB_U:
                    return "SSB";
                case (OmniRig.RigParamX)PM_FM:
                    return "FM";
                case (OmniRig.RigParamX)PM_AM:
                    return "AM";
                case (OmniRig.RigParamX)PM_DIG_L:
                    // OmniRig has no RTTY: its lower digital slot is where the radio's .ini puts RTTY
                    // (MapClusterModeToRigMode sends RTTY there), so a radio sitting on it is on RTTY.
                    return "RTTY";
                case (OmniRig.RigParamX)PM_DIG_U:
                    return "DIGI";
                default:
                    return RadioToldNothingYet((int)RigModeNow(), RigRxHzNow()) ? null : "DIGI";
            }
        }

        private byte[] ParseCustomCommand(string command)
        {
            string[] parts = command.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool isHexCommand = parts.Length > 1 && parts.All(part => part.Length == 2 && part.All(Uri.IsHexDigit));

            if (isHexCommand)
            {
                return parts.Select(part => byte.Parse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToArray();
            }

            return Encoding.ASCII.GetBytes(command);
        }

        private void UpdateVoiceMessageState()
        {
            // From a port the keying thread says exactly when a message starts and ends - see
            // OnCwPortBusyChanged - so the radio's transmit flag is not read for CW at all.
            if (CwByPort && IsCwModeActive())
            {
                if (pendingVoiceMessageNumber.HasValue && !CwPortBusy
                    && DateTime.UtcNow >= pendingVoiceMessageDeadlineUtc)
                {
                    pendingVoiceMessageNumber = null;
                    CloseCwSendMonitor(false);
                }
                UpdateVoiceMessageButtonHighlight();
                return;
            }

            if (Rig == null)
            {
                ClearVoiceMessageState();
                return;
            }

            bool txOn = Rig.Tx == (OmniRig.RigParamX)PM_TX;

            if (pendingVoiceMessageNumber.HasValue)
            {
                if (txOn)
                {
                    activeVoiceMessageNumber = pendingVoiceMessageNumber;
                    pendingVoiceMessageNumber = null;
                    cwTxOffSinceUtc = DateTime.MinValue;
                    OnCwTransmitStarted();
                }
                else if (DateTime.UtcNow >= pendingVoiceMessageDeadlineUtc)
                {
                    pendingVoiceMessageNumber = null;
                    CloseCwSendMonitor(false);
                }
            }
            else if (activeVoiceMessageNumber.HasValue && !txOn && IsVoiceMessageModeActive())
            {
                // A VOICE MESSAGE IS OVER THE MOMENT THE RADIO IS BACK ON RECEIVE (his report,
                // 2026-11-19). The waits below are CW's: break-in drops the transmit flag between
                // letters. Voice has no such gaps, and the wait only ended on the next rig event or
                // the 5-second tick - so for up to 5 s the button still counted as playing, and a
                // press sent Stop instead of the message.
                activeVoiceMessageNumber = null;
                cwTxOffSinceUtc = DateTime.MinValue;
                OnCwTransmitEnded();
            }
            else if (activeVoiceMessageNumber.HasValue && txOn)
            {
                // KEYING AGAIN: the silence that was being timed is over. Without this the time of the
                // FIRST gap in a message was kept, so once it was half a second old any later short
                // break-in gap between letters read as the end, and the sending window closed in the
                // middle of the message (his report, 2026-11-23 - "after the first 5NN"). It hid while
                // the end was looked for only on rig events; the 5-times-a-second look found it.
                cwTxOffSinceUtc = DateTime.MinValue;
            }
            else if (activeVoiceMessageNumber.HasValue && !txOn)
            {
                // TOO SOON TO BE OVER, at a speed no station exceeds.
                if (DateTime.UtcNow < cwMonitorEarliestDoneUtc) return;

                // NOR WHILE A LONG MESSAGE STILL HAS PIECES TO GO, or the radio has not yet keyed the
                // last one handed over - see StartMsgPieces.
                if (_msgPieces.Count > 0 || DateTime.UtcNow < _msgPiecesBusyUntil)
                {
                    cwTxOffSinceUtc = DateTime.MinValue;
                    return;
                }

                // AND THE SILENCE HAS TO LAST. With full break-in the radio is off air between every
                // character, so "not transmitting" on its own means nothing - the first gap past the
                // earliest-finish time closed the window with half the message still to go. The end of a
                // message is a silence LONGER THAN A WORD GAP, which is seven units at the speed being
                // sent, and it is given half as long again on top for the transmit flag's own lateness.
                // THE TEXT IS ALL COUNTED OUT: this is the end, and there is nothing to wait for. A
                // break-in gap can only happen while there are units still to send, so once the cursor
                // has reached the end of the message a radio reporting receive has finished it. The
                // wait below is only for the case where the counting is behind the radio.
                bool textDone = cwSendMonitor != null && cwSendMonitor.TextDone;

                if (!textDone)
                {
                    if (cwTxOffSinceUtc == DateTime.MinValue)
                    {
                        cwTxOffSinceUtc = DateTime.UtcNow;
                        return;
                    }
                }

                // JUST LONG ENOUGH TO KNOW IT IS OVER, and not a moment more - this window closes when
                // the sending stops. A word gap and a half at the speed being sent is longer than any
                // silence inside a message and shorter than anything the eye reads as a delay: about
                // six tenths of a second at twenty words a minute. The keyer's own "clear the line"
                // seconds are deliberately NOT used here - that is about a line staying readable, and
                // this window has nothing to keep readable once the message has gone.
                double wpm = CwWpmNow();
                if (wpm < 5) wpm = 5;
                double wordGapSeconds = CwSendMonitorWindow.WordGapUnits * 1.2 / wpm;

                if (!textDone && DateTime.UtcNow - cwTxOffSinceUtc < TimeSpan.FromSeconds(wordGapSeconds * 1.5)) return;

                activeVoiceMessageNumber = null;
                cwTxOffSinceUtc = DateTime.MinValue;
                OnCwTransmitEnded();
            }

            UpdateVoiceMessageButtonHighlight();
        }

        private void ClearVoiceMessageState()
        {
            StopMsgRepeat("stopped");
            // The radio gone or the row no longer usable: a recording from this PC stops too, and the
            // transmitter is let go.
            if (_pcMsgNumber != 0 && _pcMsgKeyedVia == AudioMessages.PttCat) StopPcMessage();
            StopMsgPieces();   // a stopped long message sends none of its remaining pieces
            pendingVoiceMessageNumber = null;
            activeVoiceMessageNumber = null;
            pendingVoiceMessageDeadlineUtc = DateTime.MinValue;
            CloseCwSendMonitor(false);
            UpdateVoiceMessageButtonHighlight();
        }

        // THE WHOLE CAT STATE, NOT ONLY THE MESSAGE ROW.
        //
        // The Manual/CAT pill and the red frame round the frequency box are both worked out from
        // Rig.Status, and until now they were repainted ONLY by OmniRig's StatusChange/ParamsChange -
        // plus one look during Window_Loaded. When no event arrives (OmniRig does not always raise one
        // for a rig that was already on-line before HolyLogger started, and the log shows whole runs
        // with not a single event), that one look decided the rest of the session: the program came up
        // saying Manual, with the frequency box framed red, while CAT was chosen and the radio was
        // answering perfectly well. Nothing the operator could do put it right - clicking CAT is
        // refused while the program believes there is no rig.
        //
        // This tick already asks the rig for its status every five seconds for the message row. Asking
        // for the rest of the CAT state in the same breath costs a couple of COM reads and puts the
        // program back in step within five seconds, event or no event. ShowRigParams refreshes the
        // message row itself on every path it takes, so the row is still handled.
        private void VoiceMessageAvailabilityTimer_Tick(object sender, EventArgs e)
        {
            ShowRigParams();
            ForgetRadioTxAudioWhenOffline();   // the next Msg press asks the radio again
        }

        // True when sending CW/voice messages to the radio is actually possible (CAT online). The Msg
        // buttons stay ENABLED regardless, so they can always be right-clicked to edit the CW text;
        // this flag gates only the left-click / F-key SEND action.
        private bool _messageSendAvailable = false;

        private void UpdateVoiceMessageAvailabilityState()
        {
            if (PlayCommandsBorder == null)
            {
                return;
            }

            // Audio Messages closes when the radio goes from SSB to another mode.
            FollowModeWithAudioMessagesWindow();

            bool isCw = IsCwModeActive();
            bool isRtty = !isCw && IsRttyModeActive();
            bool isVoiceAvailable = TryGetVoiceMessageAvailability(out _, out string errorMessage);
            bool isAvailable = (isRtty && IsCatLive())
                               || isVoiceAvailable
                               || (isCw && CwByPort && PortKeyer() != null)
                               || (isCw && !CwByPort && Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null && Rig != null && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE);

            _messageSendAvailable = isAvailable;
            // Keep the row ENABLED at all times so the buttons can always be right-clicked to edit the
            // CW text (a disabled button ignores right-clicks too). When sending isn't available the row
            // is just dimmed, and a left-click / F-key send is ignored.
            PlayCommandsBorder.IsEnabled = true;
            SetVoiceMessageButtonsEnabled(true);
            PlayCommandsBorder.Opacity = isAvailable ? 1.0 : 0.5;

            if (isRtty)
            {
                PlayCommandsBorder.ToolTip = isAvailable
                    ? "Send RTTY text (F5-F8) - right-click to edit"
                    : "Radio off - sending is disabled. Right-click a button to edit its RTTY text.";
            }
            else if (isCw)
            {
                PlayCommandsBorder.ToolTip = isAvailable
                    ? "Send CW text to radio (F5-F8) — hold the button to repeat, right-click to edit"
                    : "Radio off — sending is disabled. Right-click a button to edit its CW text.";
            }
            else
            {
                PlayCommandsBorder.ToolTip = !isVoiceAvailable ? errorMessage
                    : AudioMessages.UsePc ? "Play my recordings from this PC (F5-F8) - hold the button to repeat, right-click for Audio Messages"
                    : "Play radio voice messages (F5-F8) - hold the button to repeat, right-click for Audio Messages";
            }

            if (!isAvailable)
            {
                ClearVoiceMessageState();
                if (_pcMsgNumber != 0) StopPcMessage();   // keyed by a port or VOX: the mode left SSB
            }

            // THE CW KEYBOARD FOLLOWS THE RADIO. Not in CW, or not there at all, and it goes; in CW
            // and reachable, and it comes up by itself. This runs on every ParamsChange (see
            // ShowRigParams), so "by itself" means as the mode changes, not five seconds later.
            //
            // ON THE EDGE ONLY. Opening on the state, rather than on the change into it, would put the
            // window back the instant the operator closed it - a window that cannot be closed. Closed
            // by hand, it stays closed until the radio leaves CW and comes back.
            //
            // NOT BEFORE THE MAIN WINDOW IS UP. This also runs from the constructor, where a child
            // window cannot take an Owner that has never been shown. The flag is left alone in that
            // case, so a radio already in CW at startup gets its keyboard on the next pass instead.
            // MANUAL MODE COUNTS AS NOT WANTED. In Manual the program is not following the radio at
            // all, so the keyer has no business being up - and, more to the point, going to Manual and
            // back is then a real change out of CW and into it again. Without this the state never
            // moved, so the keyer that had been closed during Manual never came back when CAT
            // returned, even with the radio sitting in CW the whole time.
            bool cwKeyboardWanted = isCw && isAvailable && !Properties.Settings.Default.isManualMode;

            // THE MENU NO LONGER ASKS ABOUT THE MODE. The keyer opens on any mode now (see
            // OpenCwKeyboard) because it is where the macros and the keyer's settings are written,
            // so the only thing left that can stop it opening is the radio not being reachable at
            // all - which is what OpenCwKeyboard itself refuses on, with a message saying why.
            if (CwKeyboardMenuItem != null) CwKeyboardMenuItem.IsEnabled = true;

            // The window is told the mode either way, so one opened by hand outside CW says on its
            // own face that nothing will go out - see CwKeyboardWindow.SetCwMode.
            if (cwKeyboard != null) cwKeyboard.SetCwMode(isCw);

            // AND WHY IT CANNOT SEND, kept current: CAT off, a silent radio, or one that cannot be
            // keyed. It used to CLOSE the window when CAT went - the operator asked for it back, and
            // he is right: he opened it to write his macros, and the radio going quiet is no reason
            // to take that away from him.
            if (cwKeyboard != null) cwKeyboard.CannotKey(WhyTheKeyerCannotSend());

            if (!isAvailable)
            {
                // LEAVING CW FOR A MODE WITH NOTHING TO SEND IS STILL LEAVING CW (his report, 2026-10-22: CW
                // to RTTY left the CW decoder up; CW to SSB closed it). Out of CW, nothing here can be
                // sent - no keyer, no voice messages in RTTY - and that used to only drop the flag,
                // closing nothing. The radio going quiet while still IN CW is not a leaving, and still
                // closes nothing (he wants the keyer kept then - see CannotKey above).
                if (_cwKeyboardWasWanted && !isCw) { CloseCwKeyboardByProgram("the radio left CW"); CloseCwDecodeByProgram("the radio left CW"); }
                _cwKeyboardWasWanted = false;
            }
            else if (!cwKeyboardWanted)
            {
                // LEAVING CW CLOSES IT, BUT ONLY THE LEAVING. This used to fire on the STATE - for as
                // long as the radio was out of CW - and that is a window which cannot be opened: the
                // operator pressed Ctrl+K to write a macro and the next ParamsChange, a fraction of a
                // second later, shut it again. On the edge, the keyer goes as the radio leaves CW,
                // and a keyer he then opens by hand stays open for as long as he wants it, because
                // the radio only leaves CW once.
                if (_cwKeyboardWasWanted)
                {
                    string why = Properties.Settings.Default.isManualMode ? "Manual mode went on" : "the radio left CW";
                    CloseCwKeyboardByProgram(why);
                    CloseCwDecodeByProgram(why);
                }
                _cwKeyboardWasWanted = false;
            }
            else if (!_cwKeyboardWasWanted && IsLoaded && _startupWindowsReady)
            {
                // ONLY THE OPENING IS HIS TO REFUSE. A man who does not want a window appearing at him
                // every time the radio goes into CW turns this off, and then the keyer comes up when he
                // asks for it and not before - Ctrl+K and the View menu are untouched either way.
                //
                // The state still moves, so switching it back on does not open the keyer retrospectively
                // for a mode change that happened while it was off: the next time he comes INTO CW is the
                // next time it opens.
                if (CwWindowRule.OpensOnComingIntoCw(Properties.Settings.Default.AlwaysOpenCwKeyerOnCw,
                        Properties.Settings.Default.OpenCwKeyerOnCw, Properties.Settings.Default.CwKeyerWindowWasOpen)) OpenCwKeyboard();
                else if (cwKeyboard == null)
                    Log.Warn("CW WINDOW  radio came into CW: CW keyer not opened - "
                             + (!Properties.Settings.Default.OpenCwKeyerOnCw ? "opening it with CW is turned off in Options"
                                                                             : "it was closed by hand in CW last time (Ctrl+K opens it)"));
                OpenCwDecodeOnCw();     // the CW decoder comes into CW with the radio too (see MainWindow.CwDecode)
                _cwKeyboardWasWanted = true;
            }

            UpdateMessageButtonLabels();

            // THE SAME MOMENTS THE CW BUTTONS ARE JUDGED AT, and AFTER the keyer window above has been
            // opened or closed - never before it. Judged first, the strip appeared on the bar and was
            // taken off again a moment later by the very same pass, which is what the operator saw at
            // startup: a line that flashed up and vanished.
            BuildCwLiteKeyer();
            if (cwLiteKeyer != null) cwLiteKeyer.Refresh();

            // The radio arriving or going away changes whether ESM can send at all, and with it which
            // button - if any - should be lit.
            RefreshEsmHint();
        }

        private void SetVoiceMessageButtonsEnabled(bool isEnabled)
        {
            if (Btn_Msg1 != null) Btn_Msg1.IsEnabled = isEnabled;
            if (Btn_Msg2 != null) Btn_Msg2.IsEnabled = isEnabled;
            if (Btn_Msg3 != null) Btn_Msg3.IsEnabled = isEnabled;
            if (Btn_Msg4 != null) Btn_Msg4.IsEnabled = isEnabled;
        }

        private void UpdateVoiceMessageButtonHighlight()
        {
            UpdateVoiceMessageButtonHighlight(Btn_Msg1, 1);
            UpdateVoiceMessageButtonHighlight(Btn_Msg2, 2);
            UpdateVoiceMessageButtonHighlight(Btn_Msg3, 3);
            UpdateVoiceMessageButtonHighlight(Btn_Msg4, 4);
        }

        private void UpdateVoiceMessageButtonHighlight(Button button, int messageNumber)
        {
            if (button == null)
            {
                return;
            }

            // A repeating one stays orange through its silences: it is about to go out again.
            bool isActive = activeVoiceMessageNumber == messageNumber || _repeatMsg == messageNumber;

            // Going out beats about to go out: while a message is being keyed, that is the thing worth
            // showing, and the green one is a second away anyway.
            bool isEsmNext = !isActive && EsmNextMessage() == messageNumber;

            // In CW mode the style controls the idle colour (bright cyan). Use ClearValue (not
            // Background = null) when idle: a local null value would beat the style's Background
            // setter and make the inner KeyFace transparent, exposing the dark outer border across
            // the whole button. While transmitting, apply the same orange highlight as SSB.
            //
            // RTTY THE SAME WAY (2026-10-22): its yellow keycap from the style, orange on the one whose
            // text is going out. Without this the voice colour below was painted over the yellow.
            if (!IsCwModeActive() && IsRttyModeActive())
            {
                if (RttyMessageGoingOut(messageNumber)) button.Background = VoiceMessageActiveBrush;
                else button.ClearValue(Control.BackgroundProperty);
                return;
            }
            if (IsCwModeActive())
            {
                if (isActive)
                {
                    button.Background = VoiceMessageActiveBrush;
                }
                else if (messageNumber == 1 && ShouldAskQrlNow())
                {
                    // AND THE CQ'S OWN WARNING LIVES HERE TOO, not in a painter of its own. It had one,
                    // and the two fought: this one clears the colour every time it runs, so the button
                    // went red on the clock's tick and back to its keycap cyan the moment anything
                    // refreshed the row - a button changing colour by itself with nobody touching
                    // anything. One painter owns the background now, and this is it.
                    //
                    // AND IT IS ASKED BEFORE THE ESM GREEN, which is the order the keyer has always
                    // used (CwKeyboardWindow.ShowEsmNext skips button 0 while the question is due).
                    // Asked the other way round the two windows disagreed about the same CQ on the
                    // same radio - green here, red on the keyer - and the red is the one that matters:
                    // it says this press will ASK whether the frequency is free rather than call on it.
                    button.Background = QrlWarningBrush;
                }
                else if (isEsmNext && messageNumber != EsmCqMessage)
                {
                    // NOT ON THE CQ, THOUGH. The green says "Enter sends this one next", which is worth
                    // showing while it MOVES - it walks 2, 3, 4 as the QSO does. On CQ it never moves:
                    // Run mode with an empty callsign box is where the program sits between every
                    // contact, and ESM points at CQ the whole time, so the button was green from the
                    // moment the form cleared until the next callsign was typed. A mark that is on
                    // permanently marks nothing; it just left one of four keycaps looking wrong.
                    // The CQ's own two states still show: red while the next press would ask QRL?,
                    // orange while it is going out.
                    button.Background = EsmNextBrush;
                }
                else
                {
                    // HIS OWN COLOUR FOR THIS MACRO first (MacroColors, his request 2026-12-03), else the colour of
                    // the macro set it switches to, if it does (2026-12-01), else the keycap's own.
                    var setBrush = MacroColors.BrushFor(MacroColors.MsgId(CwKeyboardWindow.MsgAnswerSetOn, messageNumber))
                                   ?? MacroFolders.TargetBrush(GetCwMessageText(messageNumber));
                    if (setBrush != null) button.Background = setBrush;
                    else button.ClearValue(Control.BackgroundProperty);
                }
                PaintMsgButtonWriting(button);
                return;
            }

            // VOICE LEAVES THE GREEN ALONE. ESM's "this one goes next" mark belongs to CW, where the
            // four buttons are the keyer's own macros and the operator is watching them walk the QSO.
            // In voice they are the radio's four recorded messages and are meant to read as one set:
            // a green CQ standing beside three lavender ones looks like a fault in the button, not a
            // hint about Enter. Orange still says what is going out, which is the one that matters.
            isActive = isActive || PcMessageGoingOut(messageNumber);
            button.Background = isActive ? VoiceMessageActiveBrush : VoiceMessageDefaultBrush;
        }
    }
}
