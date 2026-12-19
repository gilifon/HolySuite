using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace HolyLogger
{
    // ── HOLD A MSG BUTTON AND IT REPEATS (his request, 2026-12-19) ──────────────────────────────────
    //
    // Like the voice memory keys on an Icom: a long press sends the message, waits a few seconds (CW
    // Macros window, "Hold a Msg button"), and sends it again, until he answers with the PTT. Voice -
    // the radio's memories and this PC's recordings - and CW. Not RTTY.
    //
    // IT STOPS ON: the PTT or the key (the radio reports transmit while HolyLogger is silent), Esc, a
    // press of any Msg button, the mode or the frequency changed, CAT gone, or a send that failed.
    // Every stop is one call, StopMsgRepeat, and it only ends the REPEATING - whoever calls it decides
    // about the message on the air.
    public partial class MainWindow
    {
        const int MsgHoldMs = 1000;
        const double MsgRepeatDialMovedHz = 500;

        enum MsgRepeatStep { Off, Starting, Sending, Waiting }

        MsgRepeatStep _repeatStep = MsgRepeatStep.Off;
        int _repeatMsg;                    // 1-4 while repeating, 0 when not
        bool _repeatPressing;              // the press now going through TriggerVoiceMessage is ours
        bool _repeatInCw;
        int _repeatSends;                  // how many times it went out, the long press included
        bool _repeatSeenPending;
        bool _repeatSeenReceive;           // the radio was back on receive in this wait
        double _repeatDialHz;
        double _repeatFirstSeconds;        // how long the first one took, radio memories only
        DateTime _repeatStepSinceUtc;
        DispatcherTimer _repeatTimer;

        DispatcherTimer _msgHoldTimer;
        Button _msgHeldButton;
        bool _msgHoldTookClick;            // the release of a long press is not a press of its own

        internal static int MsgRepeatSeconds
        {
            get { return Math.Min(60, Math.Max(1, Properties.Settings.Default.MsgRepeatSeconds)); }
        }

        // ── The long press ──────────────────────────────────────────────────────────────────────────

        void StartMsgHold(Button button)
        {
            _msgHeldButton = button;
            if (_msgHoldTimer == null)
            {
                _msgHoldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MsgHoldMs) };
                _msgHoldTimer.Tick += (s, e) => MsgHeldLongEnough();
            }
            _msgHoldTimer.Stop();
            _msgHoldTimer.Start();
        }

        void MsgHeldLongEnough()
        {
            _msgHoldTimer.Stop();
            var button = _msgHeldButton;
            _msgHeldButton = null;

            int n;
            if (button == null || !button.IsPressed || Mouse.LeftButton != MouseButtonState.Pressed) return;
            if (!int.TryParse(button.Tag?.ToString(), out n) || n < 1 || n > 4) return;

            // Left to the release, which is an ordinary press: something already going out or repeating
            // (it stops), and RTTY.
            if (_repeatStep != MsgRepeatStep.Off || AnyMsgGoingOut()) return;
            bool cw = IsCwModeActive();
            if (!_messageSendAvailable || (!cw && IsRttyModeActive())) return;

            // A MACRO THAT DOES SOMETHING BESIDES SENDING IS SENT ONCE: logging the QSO, clearing the form,
            // changing the macro set or starting a program every few seconds is nobody's wish.
            if (cw)
            {
                string text = GetCwMessageText(n);
                if (CwMacroMarks.CwMacroLogsQso(text) || CwMacroMarks.CwMacroWipesForm(text)
                    || MacroFolders.FolderIn(text) != null || MacroPrograms.NamesIn(text).Count > 0) return;
            }

            _msgHoldTookClick = true;
            StartMsgRepeat(n, cw);
        }

        /// <summary>True when the click now arriving is only the release of a long press.</summary>
        bool TakeClickAfterHold()
        {
            if (_msgHoldTimer != null) _msgHoldTimer.Stop();
            bool took = _msgHoldTookClick;
            _msgHoldTookClick = false;
            return took;
        }

        // ── Repeating ───────────────────────────────────────────────────────────────────────────────

        bool AnyMsgGoingOut()
        {
            return pendingVoiceMessageNumber.HasValue || activeVoiceMessageNumber.HasValue || _pcMsgNumber != 0;
        }

        void StartMsgRepeat(int n, bool cw)
        {
            _repeatMsg = n;
            _repeatInCw = cw;
            _repeatFirstSeconds = 0;
            _repeatSends = 0;
            _repeatDialHz = RxFrequencyHz();
            Log.Warn(VoiceMsgTag + "Msg " + n + " held - repeating, " + MsgRepeatSeconds + " s between");

            if (_repeatTimer == null)
            {
                _repeatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                _repeatTimer.Tick += (s, e) =>
                {
                    try { MsgRepeatTick(); }
                    catch (Exception ex) { Log.Swallow(ex); StopMsgRepeat("an error"); }
                };
            }
            SendRepeatedMsg();
        }

        void SendRepeatedMsg()
        {
            GoToRepeatStep(MsgRepeatStep.Starting);
            _repeatSeenPending = false;
            _repeatSends++;
            _repeatTimer.Start();
            _repeatPressing = true;
            try { TriggerVoiceMessage(_repeatMsg); }
            finally { _repeatPressing = false; }
        }

        /// <summary>A message is repeating and this send was nobody's press.</summary>
        bool MsgSentAgainByItself { get { return _repeatStep != MsgRepeatStep.Off && _repeatSends > 1; } }

        void GoToRepeatStep(MsgRepeatStep step)
        {
            _repeatStep = step;
            _repeatStepSinceUtc = DateTime.UtcNow;
        }

        /// <summary>Ends the repeating, if there is any. What is on the air is left to the caller.</summary>
        bool StopMsgRepeat(string why)
        {
            if (_repeatStep == MsgRepeatStep.Off) return false;
            Log.Warn(VoiceMsgTag + "Msg " + _repeatMsg + " stops repeating: " + why);
            _repeatStep = MsgRepeatStep.Off;
            _repeatMsg = 0;
            if (_repeatTimer != null) _repeatTimer.Stop();
            UpdateVoiceMessageButtonHighlight();
            return true;
        }

        /// <summary>
        /// A Msg button or F5-F8 pressed while one repeats. True when that was all the press was for: the
        /// same button, in the silence between two sends. While it is on the air the press goes on to
        /// TriggerVoiceMessage, which stops it, and another button goes on and is sent.
        /// </summary>
        bool MsgRepeatTakesPress(int n)
        {
            if (_repeatPressing || _repeatStep == MsgRepeatStep.Off) return false;
            bool onlyStops = n == _repeatMsg && _repeatStep == MsgRepeatStep.Waiting;
            StopMsgRepeat("Msg " + n + " pressed");
            return onlyStops;
        }

        bool RadioSaysTransmit()
        {
            return IsCatLive() && Rig != null && Rig.Tx == (OmniRig.RigParamX)PM_TX;
        }

        void MsgRepeatTick()
        {
            if (_repeatStep == MsgRepeatStep.Off) { _repeatTimer.Stop(); return; }

            double seconds = (DateTime.UtcNow - _repeatStepSinceUtc).TotalSeconds;
            bool onAir = activeVoiceMessageNumber == _repeatMsg || _pcMsgNumber == _repeatMsg;
            bool pending = pendingVoiceMessageNumber == _repeatMsg;

            switch (_repeatStep)
            {
                case MsgRepeatStep.Starting:
                    if (onAir) { GoToRepeatStep(MsgRepeatStep.Sending); return; }
                    if (pending) { _repeatSeenPending = true; return; }
                    if (_repeatSeenPending)
                    {
                        // Keyed from a COM port, a one-letter message can be over between two looks.
                        if (_repeatInCw && CwByPort) { StartRepeatWait(); return; }

                        // SENT, AND THE RADIO NEVER SAID IT WAS TRANSMITTING: neither the end of a message
                        // nor his PTT can be seen on this radio, so repeating would be blind.
                        StopMsgRepeat("the radio never reported transmit");
                        HolyMessageBox.ShowWarning(
                            "This radio does not tell HolyLogger when it transmits, so the message cannot be repeated.\n\n"
                            + "A short press still sends it once.", "Repeat message", this);
                        return;
                    }
                    // Not sent at all; TriggerVoiceMessage has said why. (Asking an Icom for its sound
                    // input comes before a PC recording and takes a moment.)
                    if (!_txAudioChecking && seconds > 1.5) StopMsgRepeat("nothing was sent");
                    return;

                case MsgRepeatStep.Sending:
                    if (onAir)
                    {
                        // HIS PTT IN THE MIDDLE OF A RADIO MEMORY: the radio drops the memory and stays on
                        // transmit with his voice, so the only sign is a "message" longer than it can be.
                        if (_repeatFirstSeconds > 0 && seconds > _repeatFirstSeconds + 1.5)
                            StopMsgRepeat("transmitting longer than the message - his PTT");
                        return;
                    }
                    if (_repeatFirstSeconds == 0 && !_repeatInCw && !AudioMessages.UsePc) _repeatFirstSeconds = seconds;
                    StartRepeatWait();
                    return;

                case MsgRepeatStep.Waiting:
                    if (IsCwModeActive() != _repeatInCw || (!_repeatInCw && IsRttyModeActive()))
                    {
                        StopMsgRepeat("the mode changed");
                        return;
                    }
                    if (AnyMsgGoingOut() || (_repeatInCw && CwByPort && CwPortBusy))
                    {
                        StopMsgRepeat("something else is being sent");
                        return;
                    }

                    // TRANSMIT WHILE WE ARE SILENT IS HIM. But the radio's report runs a little behind,
                    // so straight after our own message it is believed only once receive has been seen -
                    // or when it has gone on for longer than any such delay.
                    if (RadioSaysTransmit())
                    {
                        if (_repeatSeenReceive || seconds > 2) StopMsgRepeat("PTT");
                        return;
                    }
                    _repeatSeenReceive = true;

                    // ANOTHER FREQUENCY IS ANOTHER STATION'S: never call on one he only tuned to.
                    double dial = RxFrequencyHz();
                    if (_repeatDialHz == 0) _repeatDialHz = dial;
                    if (dial != 0 && Math.Abs(dial - _repeatDialHz) > MsgRepeatDialMovedHz)
                    {
                        StopMsgRepeat("the frequency changed");
                        return;
                    }

                    if (seconds >= MsgRepeatSeconds) SendRepeatedMsg();
                    return;
            }
        }

        void StartRepeatWait()
        {
            _repeatSeenReceive = false;
            GoToRepeatStep(MsgRepeatStep.Waiting);
            UpdateVoiceMessageButtonHighlight();
        }
    }
}
