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
    //
    // AND FROM THE KEYBOARD (his request, 2026-12-20): in voice F5, in CW the key of a macro that calls CQ -
    // F5-F8 for the Msg buttons, F1-F12 while the CW keyer is open. The message goes out with the press, as
    // always; still held a second later, that send becomes the first of the repeats.
    /// <summary>A message button drawn pushed in because its F key is held down. WPF's own IsPressed cannot be set.</summary>
    public static class KeyHeldLook
    {
        public static readonly DependencyProperty IsInProperty = DependencyProperty.RegisterAttached(
            "IsIn", typeof(bool), typeof(KeyHeldLook), new PropertyMetadata(false));
        public static bool GetIsIn(DependencyObject o) { return (bool)o.GetValue(IsInProperty); }
        public static void SetIsIn(DependencyObject o, bool value) { o.SetValue(IsInProperty, value); }
    }

    public partial class MainWindow
    {
        const int MsgHoldMs = 1000;
        const double MsgRepeatDialMovedHz = 500;

        enum MsgRepeatStep { Off, Starting, Sending, Waiting }

        MsgRepeatStep _repeatStep = MsgRepeatStep.Off;
        int _repeatMsg;                    // 1-4 while repeating, 0 when not
        int _repeatKeyer = -1;             // the CW keyer's button, 0-11, when it is one of those
        bool _repeatByKey;                 // started from the keyboard, with the message already on its way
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
                if (CwMacroMarks.CwMacroDoesMore(GetCwMessageText(n))) return;
            }

            _msgHoldTookClick = true;
            // THE BUTTON COMES UP NOW, still held: his sign that it was held long enough (2026-12-20). It
            // used to come up only as a side effect of the send. Not pressed, it makes no click either.
            button.ReleaseMouseCapture();
            if (!button.IsPressed) _msgHoldTookClick = false;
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

        // ── The same from the keyboard ──────────────────────────────────────────────────────────────

        DispatcherTimer _keyHoldTimer;
        Key _heldKey;
        int _heldMsg;                      // 1-4, or 0
        int _heldKeyer = -1;               // 0-11, or -1
        double _heldDialHz;

        /// <summary>F5-F8 with the keyer closed.</summary>
        void PressMsgKey(Key key)
        {
            int n = key - Key.F4;
            CancelKeyHold();

            // Pressed to stop what is going out: it is not the start of a new one.
            bool stops = pendingVoiceMessageNumber == n || activeVoiceMessageNumber == n || _pcMsgNumber == n
                         || _repeatMsg == n;
            bool cw = IsCwModeActive();
            bool mayRepeat = !stops && (cw ? MacroMayRepeat(GetCwMessageText(n)) : n == 1 && !IsRttyModeActive());

            // Not when there is no radio to send to - as with the mouse, see MessageButton_PreviewLeftDown.
            if (_messageSendAvailable || (!cw && IsRttyModeActive()))
                PushButtonIn(key, n == 1 ? Btn_Msg1 : n == 2 ? Btn_Msg2 : n == 3 ? Btn_Msg3 : Btn_Msg4);
            TriggerVoiceMessage(n);

            // Not sent - and its window has said why - is nothing to repeat. (An Icom is asked for its sound
            // input first, and only then the recording goes out.)
            if (mayRepeat && (AnyMsgGoingOut() || _txAudioChecking)) StartKeyHold(key, n, -1);
        }

        /// <summary>F1-F12 with the keyer open, pressed in either window.</summary>
        void PressKeyerKey(Key key)
        {
            if (cwKeyboard == null) return;
            int index = key - Key.F1;
            CancelKeyHold();

            bool mayRepeat = _repeatKeyer != index && MacroMayRepeat(cwKeyboard.ButtonText(index));
            PushButtonIn(key, cwKeyboard.KeyButton(index));
            cwKeyboard.PressButton(index);
            if (mayRepeat && cwKeyboard != null && cwKeyboard.StillKeying) StartKeyHold(key, 0, index);
        }

        bool MacroMayRepeat(string text)
        {
            return CwMacroMarks.CwMacroCallsCq(text, MyCallForMacro())
                && !CwMacroMarks.CwMacroDoesMore(text);
        }

        // THE BUTTON ON THE SCREEN GOES IN WITH THE KEY AND COMES UP WHEN THE REPEATING STARTS (his request,
        // 2026-12-20: "very important that the user will know"), as it does under the mouse. Nothing to
        // repeat, or let go sooner: it comes up with the key. The key is watched and not waited for, because
        // it can be let go in any window, or in another program.
        DispatcherTimer _keyInTimer;
        Button _keyInButton;
        Key _keyIn;

        void PushButtonIn(Key key, Button button)
        {
            LetButtonUp();
            if (button == null) return;
            _keyIn = key;
            _keyInButton = button;
            KeyHeldLook.SetIsIn(button, true);
            if (_keyInTimer == null)
            {
                _keyInTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
                _keyInTimer.Tick += (s, e) => { if (!KeyStillHeld(_keyIn)) LetButtonUp(); };
            }
            _keyInTimer.Start();
        }

        void LetButtonUp()
        {
            if (_keyInTimer != null) _keyInTimer.Stop();
            if (_keyInButton != null) KeyHeldLook.SetIsIn(_keyInButton, false);
            _keyInButton = null;
        }

        // With another program in front the key's release never reaches us.
        static bool KeyStillHeld(Key key)
        {
            if (!Keyboard.IsKeyDown(key)) return false;
            foreach (Window w in Application.Current.Windows) if (w.IsActive) return true;
            return false;
        }

        void StartKeyHold(Key key, int msg, int keyer)
        {
            _heldKey = key;
            _heldMsg = msg;
            _heldKeyer = keyer;
            _heldDialHz = RxFrequencyHz();
            if (_keyHoldTimer == null)
            {
                _keyHoldTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(MsgHoldMs) };
                _keyHoldTimer.Tick += (s, e) => KeyHeldLongEnough();
            }
            _keyHoldTimer.Start();
        }

        void CancelKeyHold()
        {
            if (_keyHoldTimer != null) _keyHoldTimer.Stop();
            _heldMsg = 0;
            _heldKeyer = -1;
        }

        void KeyHeldLongEnough()
        {
            int msg = _heldMsg, keyer = _heldKeyer;
            CancelKeyHold();
            if (_repeatStep != MsgRepeatStep.Off || (msg == 0 && keyer < 0)) return;

            if (!KeyStillHeld(_heldKey)) return;

            LetButtonUp();
            StartMsgRepeat(msg, IsCwModeActive(), keyer, true);
        }

        // ── Repeating ───────────────────────────────────────────────────────────────────────────────

        bool AnyMsgGoingOut()
        {
            return pendingVoiceMessageNumber.HasValue || activeVoiceMessageNumber.HasValue || _pcMsgNumber != 0;
        }

        void StartMsgRepeat(int n, bool cw, int keyer = -1, bool byKey = false)
        {
            _repeatMsg = n;
            _repeatKeyer = keyer;
            _repeatByKey = byKey;
            _repeatInCw = cw;
            _repeatFirstSeconds = 0;
            _repeatSends = 0;
            _repeatDialHz = byKey ? _heldDialHz : RxFrequencyHz();
            Log.Warn(VoiceMsgTag + RepeatName() + (byKey ? " key" : "") + " held - repeating, " + MsgRepeatSeconds + " s between");

            if (_repeatTimer == null)
            {
                _repeatTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
                _repeatTimer.Tick += (s, e) =>
                {
                    try { MsgRepeatTick(); ShowRepeatCountdown(); }
                    catch (Exception ex) { Log.Swallow(ex); StopMsgRepeat("an error"); }
                };
            }
            if (!byKey) { SendRepeatedMsg(); return; }

            // The press has sent it already: this only follows it to its end.
            _repeatSends = 1;
            _repeatSeenPending = false;
            GoToRepeatStep(MsgRepeatStep.Starting);
            if (_repeatKeyer >= 0) cwKeyboard.ShowRepeating(_repeatKeyer);
            UpdateVoiceMessageButtonHighlight();
            _repeatTimer.Start();

            // Short enough to be over within the second he held the key.
            if (keyer >= 0 ? !cwKeyboard.StillKeying : !AnyMsgGoingOut() && !_txAudioChecking) StartRepeatWait();
        }

        string RepeatName()
        {
            return _repeatKeyer >= 0 ? "keyer F" + (_repeatKeyer + 1) : "Msg " + _repeatMsg;
        }

        void SendRepeatedMsg()
        {
            GoToRepeatStep(MsgRepeatStep.Starting);
            _repeatSeenPending = false;
            _repeatSends++;
            _repeatTimer.Start();
            _repeatPressing = true;
            try
            {
                if (_repeatKeyer >= 0) cwKeyboard.SendAgain(_repeatKeyer);
                else TriggerVoiceMessage(_repeatMsg);
            }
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
            CancelKeyHold();
            if (_repeatStep == MsgRepeatStep.Off) return false;
            Log.Warn(VoiceMsgTag + RepeatName() + " stops repeating: " + why);
            _repeatStep = MsgRepeatStep.Off;
            _repeatMsg = 0;
            _repeatKeyer = -1;
            if (_repeatTimer != null) _repeatTimer.Stop();
            ShowRepeatCountdown();
            if (cwKeyboard != null) { cwKeyboard.ShowRepeating(-1); RefreshEsmHint(); }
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
            if (_repeatPressing) return false;
            CancelKeyHold();
            if (_repeatStep == MsgRepeatStep.Off) return false;
            bool onlyStops = n == _repeatMsg && _repeatStep == MsgRepeatStep.Waiting;
            StopMsgRepeat("Msg " + n + " pressed");
            return onlyStops;
        }

        /// <summary>
        /// A button of the CW keyer pressed, by mouse or key, -1 for its ; and ' keys. True when the press was
        /// only to stop the repeating: the same button, on the air or in the silence.
        /// </summary>
        bool KeyerRepeatTakesPress(int index)
        {
            CancelKeyHold();
            if (_repeatStep == MsgRepeatStep.Off) return false;
            bool same = index >= 0 && index == _repeatKeyer;
            bool onAir = _repeatStep != MsgRepeatStep.Waiting;
            StopMsgRepeat("keyer button pressed");
            if (same && onAir) cwKeyboard.StopSendingNow();
            return same;
        }

        bool RadioSaysTransmit()
        {
            return IsCatLive() && Rig != null && Rig.Tx == (OmniRig.RigParamX)PM_TX;
        }

        void MsgRepeatTick()
        {
            if (_repeatStep == MsgRepeatStep.Off) { _repeatTimer.Stop(); return; }

            double seconds = (DateTime.UtcNow - _repeatStepSinceUtc).TotalSeconds;
            if (_repeatKeyer >= 0 && _repeatStep != MsgRepeatStep.Waiting) { KeyerRepeatTick(seconds); return; }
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
                        StopRepeatRadioSilent();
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
                    // The first one of a held key was already under way when the watching began: too short.
                    if (_repeatFirstSeconds == 0 && !_repeatInCw && !AudioMessages.UsePc
                        && !(_repeatByKey && _repeatSends == 1)) _repeatFirstSeconds = seconds;
                    StartRepeatWait();
                    return;

                case MsgRepeatStep.Waiting:
                    if (IsCwModeActive() != _repeatInCw || (!_repeatInCw && IsRttyModeActive()))
                    {
                        StopMsgRepeat("the mode changed");
                        return;
                    }
                    if (AnyMsgGoingOut() || (_repeatInCw && CwByPort && CwPortBusy)
                        || (_repeatKeyer >= 0 && (cwKeyboard == null || cwKeyboard.StillKeying)))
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

        // A message keyed by the CW keyer window: it knows by itself when the radio has finished.
        void KeyerRepeatTick(double seconds)
        {
            if (cwKeyboard == null) { StopMsgRepeat("the keyer closed"); return; }
            bool keying = cwKeyboard.StillKeying;
            if (cwKeyboard.SawTransmit) _repeatSeenPending = true;   // here: the radio was seen transmitting

            if (_repeatStep == MsgRepeatStep.Starting)
            {
                if (keying) GoToRepeatStep(MsgRepeatStep.Sending);
                else if (seconds > 1.5) StopMsgRepeat("nothing was sent");
                return;
            }
            if (keying) return;
            if (_repeatSeenPending) StartRepeatWait();
            else StopRepeatRadioSilent();
        }

        void StopRepeatRadioSilent()
        {
            StopMsgRepeat("the radio never reported transmit");
            HolyMessageBox.ShowWarning(
                "This radio does not tell HolyLogger when it transmits, so the message cannot be repeated.\n\n"
                + "A short press still sends it once.", "Repeat message", this);
        }

        void StartRepeatWait()
        {
            _repeatSeenReceive = false;
            GoToRepeatStep(MsgRepeatStep.Waiting);
            UpdateVoiceMessageButtonHighlight();
            ShowRepeatCountdown();
        }

        bool _spaceStoppedRepeat;

        /// <summary>
        /// SPACE STOPS THE COUNTDOWN (his request, 2026-12-20), in the main window, the Cluster, the CW keyer
        /// and the CW decoder. True when the key was used up by that - the rest of a held Space with it, or it
        /// would go on into the box with the cursor. While the message itself is on the air Space is only a
        /// space; Esc stops that.
        /// </summary>
        internal bool SpaceStopsRepeat(bool isRepeat)
        {
            if (isRepeat && _spaceStoppedRepeat) return true;
            _spaceStoppedRepeat = !isRepeat && _repeatStep == MsgRepeatStep.Waiting
                                  && Keyboard.Modifiers == ModifierKeys.None && StopMsgRepeat("Space");
            return _spaceStoppedRepeat;
        }

        /// <summary>The green seconds below the four buttons: there only in the silence before the next send.</summary>
        void ShowRepeatCountdown()
        {
            if (_repeatStep != MsgRepeatStep.Waiting)
            {
                RepeatCountdownBox.Visibility = Visibility.Collapsed;
                return;
            }
            double left = MsgRepeatSeconds - (DateTime.UtcNow - _repeatStepSinceUtc).TotalSeconds;
            RepeatCountdownText.Text = Math.Max(1, (int)Math.Ceiling(left)).ToString();
            RepeatCountdownBox.Visibility = Visibility.Visible;
        }
    }
}
