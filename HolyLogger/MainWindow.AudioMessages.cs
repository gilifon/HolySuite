using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HolyLogger
{
    // ── SSB MESSAGES PLAYED FROM THIS COMPUTER (his design, 2026-11-25) ─────────────────────────────
    //
    // See AudioMessages for the why. This file is the main window's side of it: the Tools menu item,
    // the window, the picture on the keycaps, and sending a recording on the air - transmitter on by
    // CAT, the recording played to the radio's sound card, transmitter off when it ends or is stopped.
    public partial class MainWindow
    {
        AudioMessageManagerWindow _audioMessagesWindow;
        AudioClipPlayer _pcMsgPlayer;
        int _pcMsgNumber;              // 0 = nothing going out
        bool _pcMsgKeyed;
        bool _audioMessagesHooked;

        // The radio needs a moment to change over to transmit before the first word.
        const int PcMsgLeadMs = 250;

        private void AudioMessagesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            OpenAudioMessagesWindow(0);
        }

        void OpenAudioMessagesWindow(int pointAt)
        {
            try
            {
                if (_audioMessagesWindow != null)
                {
                    _audioMessagesWindow.Activate();
                    _audioMessagesWindow.PointAt(pointAt);
                    return;
                }
                _audioMessagesWindow = new AudioMessageManagerWindow(
                    n => MsgButtonLabel(n, isCw: false),
                    n => ShowMsgButtonRenameDialog(n),
                    RadioMemoryNote);
                try { _audioMessagesWindow.Owner = this; } catch (Exception swallowed) { Log.Swallow(swallowed); }
                _audioMessagesWindow.Closed += (s, args) => _audioMessagesWindow = null;
                _audioMessagesWindow.Show();
                _audioMessagesWindow.PointAt(pointAt);
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                _audioMessagesWindow = null;
            }
        }

        // What the window says under "The radio's own memory": nothing when the radio has the command (or
        // no radio is connected to ask), and the plain fact when it has not.
        string RadioMemoryNote()
        {
            try
            {
                if (Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return null;
                string rigType = NormalizeRigType(Rig.RigType);
                if (rigType.Length == 0 || VoiceRadio.VoiceProfileFor(rigType) != null) return null;
                return "This radio (" + rigType + ") cannot be told to play its memory by CAT.";
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // ── THE WINDOW GOES WHEN THE RADIO LEAVES SSB (his request, 2026-11-26) ──────────────────────
        //
        // These are SSB messages, so the window has nothing to do in CW, RTTY or digital. ON THE CHANGE
        // ONLY: opened on purpose while the radio is in CW (to record ahead), it stays until the next time
        // the radio goes from SSB to something else. The mode is the radio's when it answers, else the
        // Mode box.
        string _audioWindowLastMode;

        void FollowModeWithAudioMessagesWindow()
        {
            try
            {
                string mode = null;
                bool rigOnline = Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null && Rig != null
                                 && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE;
                if (rigOnline) mode = GetNormalizedRigMode();
                if (string.IsNullOrEmpty(mode))
                {
                    if (CB_Mode != null && CB_Mode.SelectedItem is ComboBoxItem item) mode = item.Content as string;
                    else if (CB_Mode != null) mode = CB_Mode.Text;
                }
                mode = (mode ?? string.Empty).Trim().ToUpperInvariant();
                if (mode.Length == 0) return;

                bool leftSsb = _audioWindowLastMode == "SSB" && mode != "SSB";
                _audioWindowLastMode = mode;
                if (leftSsb && _audioMessagesWindow != null) _audioMessagesWindow.Close();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Called once the main window is built: the keycap pictures follow the switch.
        void HookAudioMessages()
        {
            if (_audioMessagesHooked) return;
            _audioMessagesHooked = true;
            AudioMessages.SourceChanged += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (!AudioMessages.UsePc) StopPcMessage();
                    UpdateMessageButtonLabels();
                    UpdateVoiceMessageAvailabilityState();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));

            // REC QSO follows the radio's sound card: chosen in Options, plugged in or pulled out.
            CwDecodeWindow.InputDeviceChanged += () => Dispatcher.BeginInvoke(new Action(RefreshRadioSoundCard));
            AudioMessages.SettingsSaved += () => Dispatcher.BeginInvoke(new Action(RefreshRadioSoundCard));
            SourceInitialized += (s, e) =>
            {
                try
                {
                    var src = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
                    if (src != null) src.AddHook(SoundCardChangeHook);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
            RefreshRadioSoundCard();
        }

        // ── THE PICTURE ON THE KEYCAP ───────────────────────────────────────────────────────────────
        //
        // HIS LAYOUT: the key name moves to the bottom-left of the button, and the picture sits at the
        // bottom-right. Only in SSB - in CW and RTTY the buttons send text and there is no "where from".
        static readonly Brush KeycapIconInk = MakeKeycapInk();
        static Brush MakeKeycapInk() { var b = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)); b.Freeze(); return b; }

        static void ShowMessageSourceIcon(Button button, bool ssb)
        {
            var panel = button != null ? button.Content as StackPanel : null;
            if (panel == null || panel.Children.Count < 2) return;
            var row = panel.Children[1] as Grid;
            if (row == null || row.Children.Count < 2) return;

            var keyLine = row.Children[0] as TextBlock;
            var holder = row.Children[1] as Border;
            if (keyLine == null || holder == null) return;

            if (!ssb)
            {
                holder.Child = null;
                holder.Visibility = Visibility.Collapsed;
                keyLine.HorizontalAlignment = HorizontalAlignment.Center;
                row.Visibility = keyLine.Visibility;
                return;
            }

            Path icon = AudioMessages.UsePc ? AudioSourceIcons.Pc(1.0, KeycapIconInk) : AudioSourceIcons.Sd(1.0, KeycapIconInk);
            holder.Child = icon;
            holder.Visibility = Visibility.Visible;
            keyLine.HorizontalAlignment = HorizontalAlignment.Left;
            row.Visibility = Visibility.Visible;
        }

        // ── ON THE AIR ──────────────────────────────────────────────────────────────────────────────

        bool PcMessageGoingOut(int n) { return _pcMsgNumber != 0 && _pcMsgNumber == n; }

        // ── WHAT A MSG PRESS DID, STEP BY STEP, IN THE LOG (his request, 2026-11-27) ─────────────────
        //
        // A friend's radio did not go to transmit when he sent a recording from his PC, and his log had
        // not one line about it: the press, the checks it passed or failed, the transmit switch and the
        // sound card were all silent. Every step now leaves a "VOICE MSG" line, so the next log says
        // where it stopped. Log.Warn is called directly (not through a helper) so each line keeps the
        // file and line it came from.
        const string VoiceMsgTag = "VOICE MSG  ";

        // Everything a press depends on, in one line - written once per press.
        string VoiceMsgState()
        {
            var sb = new System.Text.StringBuilder();
            try
            {
                sb.Append("from=").Append(AudioMessages.UsePc ? "PC recordings" : "radio memory");
                sb.Append(" | transmit by=").Append(AudioMessages.PttVia);
                if (AudioMessages.PttVia == AudioMessages.PttPort)
                    sb.Append(" (").Append(AudioMessages.Settings.PttPort).Append(' ').Append(AudioMessages.Settings.PttLine).Append(')');
                sb.Append(" | card to radio=").Append(string.IsNullOrEmpty(AudioMessages.Settings.RadioDevice) ? "(none)" : AudioMessages.Settings.RadioDevice);
                sb.Append(" | level=").Append((int)Math.Round(AudioMessages.Settings.RadioLevel * 100)).Append('%');
                sb.Append(" | CAT enabled=").Append(Properties.Settings.Default.EnableOmniRigCAT);
                sb.Append(" | OmniRig=").Append(Rig == null ? "(none)" : Rig.Status.ToString());
                sb.Append(" | radio=").Append(NormalizeRigType(Rig != null ? Rig.RigType : null));
                sb.Append(" | radio mode=").Append(GetNormalizedRigMode() ?? "(none)");
                sb.Append(" | Mode box=").Append(CB_Mode != null ? CB_Mode.Text : string.Empty);
                sb.Append(" | buttons available=").Append(_messageSendAvailable);
            }
            catch (Exception ex) { sb.Append(" | (reading the state failed: ").Append(ex.GetType().Name).Append(": ").Append(ex.Message).Append(')'); }
            return sb.ToString();
        }

        async void TriggerPcMessage(int n)
        {
            if (_txAudioChecking) return;   // still asking the radio for the press before this one

            // A second press of the one going out stops it; a press of another stops it and sends that.
            if (_pcMsgNumber != 0)
            {
                int was = _pcMsgNumber;
                Log.Warn(VoiceMsgTag + "Msg " + n + " pressed while Msg " + was + " is going out - stopping Msg " + was);
                StopPcMessage();
                if (was == n) { PutCursorInDxCallsign(); return; }
            }

            if (!AudioMessages.HasRecording(n))
            {
                // No file chosen, or the chosen one is gone (moved, deleted, a USB stick taken out).
                string chosen = AudioMessages.FilePath(n);
                Log.Warn(VoiceMsgTag + "Msg " + n + " NOT SENT: no recording - "
                         + (chosen.Length == 0 ? "no file chosen" : "file missing: " + chosen));
                string why = chosen.Length == 0
                    ? "Msg " + n + " has no sound file yet."
                    : "The sound file of Msg " + n + " is not there any more:\n" + chosen;
                if (HolyMessageBox.ShowConfirm(why + "\n\nOpen Audio Messages to record or choose one?",
                                               "Voice Message", HolyMsgType.Info, this))
                    OpenAudioMessagesWindow(n);
                return;
            }

            if (!RadioCardReady(n, "Voice Message")) return;
            if (!await SetRadioInputForPcSound()) return;

            short[] samples; int rate;
            if (!AudioMessages.Load(n, out samples, out rate))
            {
                Log.Warn(VoiceMsgTag + "Msg " + n + " NOT SENT: the recording cannot be read: " + AudioMessages.FilePath(n));
                HolyMessageBox.ShowWarning("The recording of Msg " + n + " cannot be read.\n\nRecord it again in Audio Messages.",
                                           "Voice Message", this);
                return;
            }

            Log.Warn(VoiceMsgTag + "Msg " + n + " recording read: " + AudioMessages.FilePath(n) + " | "
                     + (samples != null ? samples.Length : 0) + " samples at " + rate + " Hz = "
                     + (rate > 0 && samples != null ? (samples.Length / (double)rate).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) : "?") + " s");
            SendClipOnAir(samples, rate, n, "Voice Message");
            // Going out: the cursor to the DX Callsign box, as after a CW macro (his request, 2026-12-12).
            if (_pcMsgNumber == n) PutCursorInDxCallsign();
        }

        // Is the sound card that goes to the radio chosen and plugged in? Shared by the Msg buttons and
        // the Play button over them, so both say the same thing when it is not.
        bool RadioCardReady(int pointAt, string title)
        {
            string card = AudioMessages.Settings.RadioDevice;
            if (string.IsNullOrEmpty(card))
            {
                Log.Warn(VoiceMsgTag + "NOT SENT: no sound card to the radio is chosen");
                if (HolyMessageBox.ShowConfirm("Choose the sound card that goes to the radio first.\n\nOpen Audio Messages?",
                                               title, HolyMsgType.Info, this))
                    OpenAudioMessagesWindow(pointAt);
                return false;
            }
            var outputs = WaveOutPlayer.GetOutputDeviceNames();
            if (WaveInRecorder.FindDevice(outputs, card) == null)
            {
                Log.Warn(VoiceMsgTag + "NOT SENT: the sound card to the radio (" + card + ") is not connected | sound cards there now: "
                         + string.Join(", ", outputs));
                HolyMessageBox.ShowWarning("The sound card to the radio (" + card + ") is not connected.\n\n"
                                         + "Is the radio on, and its USB cable in?", title, this);
                return false;
            }
            return true;
        }

        // Transmitter on, the clip to the radio's sound card, transmitter off when it ends. number is
        // the Msg key (1-4) or QsoPlayNumber for the Play button; Esc stops either.
        void SendClipOnAir(short[] samples, int rate, int number, string title)
        {
            string card = AudioMessages.Settings.RadioDevice;

            string whyNotKeyed;
            if (!KeyRadio(true, out whyNotKeyed))
            {
                Log.Warn(VoiceMsgTag + (number == QsoPlayNumber ? "PLAY" : "Msg " + number) + " NOT SENT: transmit could not be switched on: "
                         + (whyNotKeyed ?? "(no reason given)"));
                HolyMessageBox.ShowWarning((whyNotKeyed ?? "The radio could not be switched to transmit.") + "\n\nNothing was sent.",
                                           title, this);
                return;
            }

            string error;
            object key = _txGuard.KeyOf(TxVoice);
            AudioClipPlayer player = null;
            player = AudioClipPlayer.Start(samples, rate, WaveOutPlayer.ResolveDeviceId(card), AudioMessages.Settings.RadioLevel,
                PcMsgLeadMs,
                () =>
                {
                    _txGuard.MustEndWithin(key, TxWindowMs);   // a window that hangs must not keep the radio on transmit
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_pcMsgPlayer != player) return;   // already stopped by hand
                        EndPcMessage();
                    }));
                },
                out error);

            if (player == null)
            {
                Log.Warn(VoiceMsgTag + (number == QsoPlayNumber ? "PLAY" : "Msg " + number) + " NOT SENT: the sound card to the radio ("
                         + card + ") did not start: " + error + " - back to receive");
                UnkeyRadio();
                HolyMessageBox.ShowWarning(error + "\n\nNothing was sent.", title, this);
                return;
            }

            Log.Warn(VoiceMsgTag + (number == QsoPlayNumber ? "PLAY" : "Msg " + number) + " playing to " + card + " at "
                     + (int)Math.Round(AudioMessages.Settings.RadioLevel * 100) + "% after a " + PcMsgLeadMs + " ms lead");
            _pcMsgPlayer = player;
            _pcMsgNumber = number;
            UpdateVoiceMessageButtonHighlight();
            PaintQsoAudioBar();
        }

        // -- SWITCHING THE TRANSMITTER (his request, 2026-11-25: radios with no CAT too) --------------
        //
        // Three ways, chosen in the Audio Messages window: CAT, a COM port line, or the radio's own VOX.
        // Whichever way it went on is remembered, so it goes off the same way even if the choice is
        // changed while a message is playing.
        string _pcMsgKeyedVia;
        System.IO.Ports.SerialPort _pttPort;
        bool _pttUseRts;

        /// <summary>True when the messages key the radio by CAT - and so need CAT to be working.</summary>
        static bool PcMessagesKeyByCat { get { return AudioMessages.PttVia == AudioMessages.PttCat; } }

        bool KeyRadio(bool on, out string whyNot)
        {
            whyNot = null;
            if (!on) { UnkeyRadio(); return true; }

            string via = AudioMessages.PttVia;
            try
            {
                if (via == AudioMessages.PttVox)
                {
                    // Nothing to switch: the radio's VOX hears the message and transmits by itself.
                    Log.Warn(VoiceMsgTag + "transmit by VOX: HolyLogger switches nothing - the radio's VOX must hear the sound");
                    _pcMsgKeyed = true;
                    _pcMsgKeyedVia = via;
                    return true;
                }

                if (via == AudioMessages.PttPort)
                {
                    string port = (AudioMessages.Settings.PttPort ?? string.Empty).Trim();
                    bool rts = !string.Equals(AudioMessages.Settings.PttLine, "DTR", StringComparison.OrdinalIgnoreCase);
                    if (port.Length == 0) { whyNot = "Choose the COM port for transmit in Audio Messages."; return false; }

                    // NEVER THE RADIO'S OWN CAT PORT - OmniRig holds it, and its lines are not a PTT.
                    string catPort = ReadOmniRigCatPortFromFile(Properties.Settings.Default.SelectedOmniRig2);
                    if (Properties.Settings.Default.EnableOmniRigCAT && catPort != null
                        && string.Equals(catPort, port, StringComparison.OrdinalIgnoreCase))
                    {
                        whyNot = port + " is the radio's CAT port. Choose the interface's own port in Audio Messages.";
                        return false;
                    }

                    // ONE CABLE, TWO JOBS. An interface box often keys CW on one line and PTT on the
                    // other of the same port, so the CW keyer may be holding it: let it go; it opens
                    // again by itself on the next CW message.
                    if (portCwKeyer != null && string.Equals(portCwKeyer.PortName, port, StringComparison.OrdinalIgnoreCase))
                        ClosePortKeyer();

                    var sp = new System.IO.Ports.SerialPort(port)
                    {
                        // Both lines off BEFORE it opens, so the radio never sees one rise by itself.
                        DtrEnable = false, RtsEnable = false, Handshake = System.IO.Ports.Handshake.None
                    };
                    try { sp.Open(); }
                    catch (UnauthorizedAccessException) { sp.Dispose(); whyNot = port + " is being used by another program."; return false; }
                    catch (System.IO.IOException) { sp.Dispose(); whyNot = port + " is not there - is the interface cable plugged in?"; return false; }

                    Action lineOff = () => { if (rts) sp.RtsEnable = false; else sp.DtrEnable = false; };
                    _txGuard.Key(TxVoice, () => true, lineOff, lineOff);
                    _pttPort = sp;
                    _pttUseRts = rts;
                    if (rts) sp.RtsEnable = true; else sp.DtrEnable = true;
                    Log.Warn(VoiceMsgTag + "transmit ON by " + port + " " + (rts ? "RTS" : "DTR") + " (line raised)");
                    _pcMsgKeyed = true;
                    _pcMsgKeyedVia = via;
                    return true;
                }

                if (!IsCatLive() || Rig == null) { whyNot = "CAT is not working, so the radio cannot be switched to transmit."; return false; }

                // OmniRig drops a command its rig file has no line for WITHOUT an error, so whether the
                // file has a transmit line ([pmTx]) is written down first.
                bool txInFile = false;
                try { txInFile = ((int)Rig.WriteableParams & PM_TX) != 0; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                Log.Warn(VoiceMsgTag + "transmit ON by CAT: sending OmniRig Tx=TX to " + NormalizeRigType(Rig.RigType)
                         + " | its rig file " + (txInFile ? "has" : "HAS NO") + " transmit command");
                GuardCatTransmit(TxVoice);
                if (_txKeyCommand != null)
                {
                    // The radio's own transmit command (TS-590: TX1; = DATA SEND, USB input) - see the table.
                    Log.Warn(VoiceMsgTag + "transmit ON by CAT with " + _txKeyCommand + " (the radio's own command for the USB input)");
                    if (!TrySendOmniRigCustomCommand(_txKeyCommand)) { UnkeyRadio(); whyNot = "The radio could not be switched to transmit."; return false; }
                }
                else
                    Rig.Tx = (OmniRig.RigParamX)PM_TX;
                _pcMsgKeyed = true;
                _pcMsgKeyedVia = AudioMessages.PttCat;
                LogTxReadbackSoon();
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn(VoiceMsgTag + "transmit by " + via + " FAILED: " + ex.GetType().Name + ": " + ex.Message);
                Log.Swallow(ex);
                UnkeyRadio();
                whyNot = "The radio could not be switched to transmit.";
                return false;
            }
        }

        // Back to receive, the same way it went to transmit. Safe to call when nothing is keyed.
        void UnkeyRadio()
        {
            string via = _pcMsgKeyedVia;
            _pcMsgKeyed = false;
            _pcMsgKeyedVia = null;

            ReleaseTransmit(TxVoice);   // by CAT: the radio that was keyed, until it has heard it. By a port: its line down.

            var sp = _pttPort;
            _pttPort = null;
            if (sp != null)
            {
                try { if (_pttUseRts) sp.RtsEnable = false; else sp.DtrEnable = false; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                try { sp.Close(); sp.Dispose(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            if (via != null || sp != null)
                Log.Warn(VoiceMsgTag + "transmit OFF (back to receive) by " + (via ?? "port"));
        }

        // DID THE RADIO REALLY GO TO TRANSMIT? OmniRig takes Tx=TX and says nothing either way, so
        // the radio's own state is read a moment later, once OmniRig has polled it, and written down.
        async void LogTxReadbackSoon()
        {
            try
            {
                await System.Threading.Tasks.Task.Delay(800);
                if (Rig == null) { Log.Warn(VoiceMsgTag + "800 ms after transmit ON: no radio to ask"); return; }
                int tx = (int)Rig.Tx;
                string said = tx == PM_TX ? "TRANSMIT" : tx == PM_RX ? "RECEIVE" : "unknown (0x" + tx.ToString("X8") + ")";
                Log.Warn(VoiceMsgTag + "800 ms after transmit ON the radio reports: " + said
                         + " | OmniRig=" + Rig.Status + " | still sending=" + (_pcMsgNumber != 0));
            }
            catch (Exception ex) { Log.Warn(VoiceMsgTag + "reading the radio's transmit state failed: " + ex.GetType().Name + ": " + ex.Message); }
        }

        /// <summary>
        /// May the SSB Msg buttons send a PC recording with no CAT at all? Only when they key by a COM
        /// port or VOX. The mode comes from the radio when it answers, or else from the Mode box he sets
        /// by hand.
        /// </summary>
        bool PcMessagesSendableWithoutCat()
        {
            if (!AudioMessages.UsePc || PcMessagesKeyByCat) return false;
            bool rigOnline = Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null && Rig != null
                             && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;
            if (rigOnline) return IsVoiceMessageModeActive();
            string mode = null;
            if (CB_Mode != null && CB_Mode.SelectedItem is ComboBoxItem item) mode = item.Content as string;
            else if (CB_Mode != null) mode = CB_Mode.Text;
            return string.Equals((mode ?? string.Empty).Trim(), "SSB", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Stops a PC message going out, if one is. True when something was stopped.</summary>
        bool StopPcMessage()
        {
            StopMsgRepeat("stopped");
            var p = _pcMsgPlayer;
            bool was = p != null || _pcMsgKeyed;
            if (was) Log.Warn(VoiceMsgTag + (_pcMsgNumber == QsoPlayNumber ? "PLAY" : "Msg " + _pcMsgNumber) + " stopped by hand");
            _pcMsgPlayer = null;
            if (p != null) p.Stop();
            EndPcMessage();
            return was;
        }

        void EndPcMessage()
        {
            if (_pcMsgNumber != 0)
                Log.Warn(VoiceMsgTag + (_pcMsgNumber == QsoPlayNumber ? "PLAY" : "Msg " + _pcMsgNumber) + " ended");
            _pcMsgPlayer = null;
            _pcMsgNumber = 0;
            // ALWAYS BACK TO RECEIVE, whatever happened: a transmitter left on is the one thing that
            // must never come out of this.
            if (_pcMsgKeyed || _pttPort != null) UnkeyRadio();
            _txKeyCommand = null;
            // And the radio's own SSB input back to what it was before the message.
            if (!_isShutdownCleanupDone && AudioMessages.Settings.PendingRadioRestore != null) PutBackRadioInputAfterMessage();
            try { UpdateVoiceMessageButtonHighlight(); PaintQsoAudioBar(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── IS THE RADIO'S SOUND CARD THERE? (his rule, 2026-11-26) ─────────────────────────────────
        //
        // REC QSO works (is not grey) only when we are sure there is something to record from: the device named
        // in Options > Listen to: (the radio's USB codec, or whatever interface brings its sound in), and
        // that device is plugged in right now. "System default" is not enough - it is most often the
        // PC's own microphone, and a recording of the shack is not a recording of the QSO.
        //
        // Read once and kept, not on every repaint: the Msg labels repaint often. Read again when Options
        // changes the device, and when Windows says a device came or went (a USB plug), once the burst
        // of messages a plug-in makes has been quiet for a moment.
        //
        // PLAY THE SAME WAY, for the other direction: only when the sound card that goes TO the radio
        // (Tools > Audio Messages) is chosen and plugged in. Read again whenever Audio Messages saves
        // its settings, so picking the card there lights PLAY at once.
        bool _radioSoundCardPresent;
        bool _radioSoundOutPresent;
        DispatcherTimer _soundCardSettle;
        const int WM_DEVICECHANGE_MSG = 0x0219;

        void RefreshRadioSoundCard()
        {
            bool present = false, outPresent = false;
            try
            {
                string device = Properties.Settings.Default.CwDecodeInputDevice ?? string.Empty;
                if (device.Trim().Length > 0)
                    present = WaveInRecorder.FindDevice(WaveInRecorder.GetInputDeviceNames(), device) != null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            try
            {
                string card = AudioMessages.Settings.RadioDevice ?? string.Empty;
                if (card.Trim().Length > 0)
                    outPresent = WaveInRecorder.FindDevice(WaveOutPlayer.GetOutputDeviceNames(), card) != null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            _radioSoundCardPresent = present;
            _radioSoundOutPresent = outPresent;
            PaintQsoAudioBar();
        }

        IntPtr SoundCardChangeHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_DEVICECHANGE_MSG) return IntPtr.Zero;
            if (_soundCardSettle == null)
            {
                _soundCardSettle = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                _soundCardSettle.Tick += (s, e) => { _soundCardSettle.Stop(); RefreshRadioSoundCard(); };
            }
            _soundCardSettle.Stop();
            _soundCardSettle.Start();
            return IntPtr.Zero;
        }
    }

    // A WAV file written as the sound arrives: header first with the sizes left at 0, the samples
    // appended block by block, and the two sizes filled in at Finish. 16-bit mono, like the Msg files,
    // so AudioMessages.Load plays it back.
    internal sealed class QsoWavWriter
    {
        readonly object _gate = new object();
        System.IO.FileStream _fs;
        System.IO.BinaryWriter _w;
        long _samples;

        public int Rate { get; private set; }
        public long Samples { get { lock (_gate) return _samples; } }

        public QsoWavWriter(string path, int rate)
        {
            Rate = rate;
            _fs = new System.IO.FileStream(path, System.IO.FileMode.Create, System.IO.FileAccess.Write, System.IO.FileShare.Read);
            _w = new System.IO.BinaryWriter(_fs);
            _w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
            _w.Write(36);
            _w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
            _w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
            _w.Write(16);
            _w.Write((short)1);          // PCM
            _w.Write((short)1);          // mono
            _w.Write(rate);
            _w.Write(rate * 2);
            _w.Write((short)2);
            _w.Write((short)16);
            _w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
            _w.Write(0);
        }

        public void Write(short[] block, int count)
        {
            lock (_gate)
            {
                if (_w == null) return;
                try
                {
                    for (int i = 0; i < count; i++) _w.Write(block[i]);
                    _samples += count;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        /// <summary>Fills in the sizes and closes the file. False if it could not be finished.</summary>
        public bool Finish()
        {
            lock (_gate)
            {
                if (_w == null) return false;
                bool ok = true;
                try
                {
                    long dataBytes = _samples * 2;
                    _w.Flush();
                    _fs.Seek(4, System.IO.SeekOrigin.Begin);
                    _w.Write((int)(36 + dataBytes));
                    _fs.Seek(40, System.IO.SeekOrigin.Begin);
                    _w.Write((int)dataBytes);
                    _w.Flush();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); ok = false; }
                try { _w.Dispose(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                _w = null;
                _fs = null;
                return ok;
            }
        }
    }

    // THE SMALL CHOICE WINDOW behind REC QSO and PLAY: buttons one under the other, and nothing else.
    // It remembers where he put it. The LAST button is always Cancel. Returns 1, 2, ... for the others,
    // 0 for Cancel, for Esc and for the X. defaultChoice is the one Enter presses (0 = none - so a
    // stray Enter never puts anything on the air).
    internal sealed class QsoAudioChoiceWindow : Window
    {
        int _choice;

        // ── HOW EACH BUTTON LOOKS (his design, 2026-11-26) ──────────────────────────────────────────
        //
        // Transmit: light red, with a radiating mast. Listen: light green, with a speaker. Cancel: white
        // on blue. Anything else (the Save window's two) a plain light grey. Icon and words centred in the
        // button, like Cancel (his request). Drawn here, not image files: they take the text colour and stay
        // sharp at any screen scaling. Their own template, so the mouse only lightens a button's own colour
        // instead of Windows painting its pale blue over it.
        internal enum Look { Plain, Transmit, Listen, Cancel }

        static Look LookOf(string text, bool isCancel)
        {
            if (isCancel) return Look.Cancel;
            if (text.StartsWith("Transmit", StringComparison.OrdinalIgnoreCase)) return Look.Transmit;
            if (text.StartsWith("Listen", StringComparison.OrdinalIgnoreCase)) return Look.Listen;
            return Look.Plain;
        }

        static Brush Frozen(string hex)
        {
            var b = (Brush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        static readonly Brush DarkInk = Frozen("#222222");

        static ControlTemplate _template;
        static ControlTemplate ChoiceTemplate
        {
            get
            {
                if (_template == null)
                    _template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
                        "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'"
                      + " xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>"
                      + "<Grid SnapsToDevicePixels='True'>"
                      + "<Border Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='1' CornerRadius='5'/>"
                      + "<Border x:Name='Shade' Background='White' Opacity='0' CornerRadius='5' Margin='1'/>"
                      + "<ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/>"
                      + "</Grid>"
                      + "<ControlTemplate.Triggers>"
                      + "<Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Shade' Property='Opacity' Value='0.3'/></Trigger>"
                      + "<Trigger Property='IsPressed' Value='True'><Setter TargetName='Shade' Property='Background' Value='Black'/><Setter TargetName='Shade' Property='Opacity' Value='0.12'/></Trigger>"
                      + "</ControlTemplate.Triggers>"
                      + "</ControlTemplate>");
                return _template;
            }
        }

        // A mast with waves going out both sides - "on the air".
        static UIElement TransmitIcon(Brush ink)
        {
            var c = new Canvas { Width = 24, Height = 24 };
            c.Children.Add(Stroke("M12,11 L8,22 M12,11 L16,22 M9.1,19 L14.9,19", ink));
            c.Children.Add(Stroke("M8.2,5.6 A5,5 0 0 0 8.2,12.4 M15.8,5.6 A5,5 0 0 1 15.8,12.4", ink));
            c.Children.Add(Stroke("M5.2,2.8 A9,9 0 0 0 5.2,15.2 M18.8,2.8 A9,9 0 0 1 18.8,15.2", ink));
            c.Children.Add(new Ellipse { Width = 4, Height = 4, Fill = ink, Margin = new Thickness(10, 7, 0, 0) });
            return new Viewbox { Width = 22, Height = 22, Child = c };
        }

        // A loudspeaker with two sound waves - "in my speakers".
        static UIElement SpeakerIcon(Brush ink)
        {
            var c = new Canvas { Width = 24, Height = 24 };
            c.Children.Add(new Path { Data = Geometry.Parse("M3,9 L7,9 L12,4.5 L12,19.5 L7,15 L3,15 Z"), Fill = ink });
            c.Children.Add(Stroke("M15,9 A4.2,4.2 0 0 1 15,15", ink));
            c.Children.Add(Stroke("M17.6,6 A8,8 0 0 1 17.6,18", ink));
            return new Viewbox { Width = 22, Height = 22, Child = c };
        }

        // The button's words, with LAST in bold wherever it appears (his request) - it is the name of a
        // file, and the eye should find it.
        static TextBlock Words(string text, Brush ink)
        {
            var tb = new TextBlock { Foreground = ink, VerticalAlignment = VerticalAlignment.Center };
            const string bold = "LAST";
            int at = 0;
            while (true)
            {
                int i = text.IndexOf(bold, at, StringComparison.Ordinal);
                if (i < 0) { if (at < text.Length) tb.Inlines.Add(new System.Windows.Documents.Run(text.Substring(at))); break; }
                if (i > at) tb.Inlines.Add(new System.Windows.Documents.Run(text.Substring(at, i - at)));
                tb.Inlines.Add(new System.Windows.Documents.Run(bold) { FontWeight = FontWeights.Bold });
                at = i + bold.Length;
            }
            return tb;
        }

        static Path Stroke(string data, Brush ink)
        {
            return new Path
            {
                Data = Geometry.Parse(data),
                Stroke = ink,
                StrokeThickness = 1.9,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
        }

        QsoAudioChoiceWindow(string title, string key, int defaultChoice, string[] choices)
        {
            Title = title;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Background = ThemeManager.Brush("WindowBg");
            Foreground = ThemeManager.Brush("TextBrush");
            FontSize = 16;
            if (!WindowBounds.HasSaved(key)) WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var panel = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
            int last = choices.Length - 1;
            for (int i = 0; i < choices.Length; i++)
            {
                int value = i == last ? 0 : i + 1;
                var b = Choice(choices[i], value, isDefault: value != 0 && value == defaultChoice, isCancel: i == last);
                if (i == last) b.Margin = new Thickness(0);
                panel.Children.Add(b);
            }
            Content = panel;

            WindowBounds.Attach(this, key);
        }

        Button Choice(string text, int value, bool isDefault, bool isCancel)
        {
            Look look = LookOf(text, isCancel);
            // EVERY BUTTON IN A FINE BLACK FRAME with rounded corners (his request): one pixel, the same
            // round corners as the face.
            Brush back, ink;
            Brush border = Brushes.Black;
            switch (look)
            {
                case Look.Transmit: back = Frozen("#FFCDD2"); ink = DarkInk; break;
                case Look.Listen:   back = Frozen("#C8E6C9"); ink = DarkInk; break;
                case Look.Cancel:   back = Frozen("#1565C0"); ink = Brushes.White; break;
                default:            back = Frozen("#E8E8E8"); ink = DarkInk; break;
            }

            TextBlock words = Words(text, ink);
            object content = words;
            var align = HorizontalAlignment.Center;
            if (look == Look.Transmit || look == Look.Listen)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(look == Look.Transmit ? TransmitIcon(ink) : SpeakerIcon(ink));
                words.Margin = new Thickness(12, 0, 0, 0);
                row.Children.Add(words);
                content = row;
            }

            var b = new Button
            {
                Content = content,
                Template = ChoiceTemplate,
                Background = back,
                BorderBrush = border,
                Foreground = ink,
                MinWidth = 240,
                Height = 38,
                Padding = new Thickness(16, 0, 16, 0),
                HorizontalContentAlignment = align,
                Margin = new Thickness(0, 0, 0, 8),
                Cursor = System.Windows.Input.Cursors.Hand,
                IsDefault = isDefault,
                IsCancel = isCancel
            };
            b.Click += (s, e) => { _choice = value; Close(); };
            return b;
        }

        public static int Ask(Window owner, string title, string key, int defaultChoice, params string[] choices)
        {
            try
            {
                if (choices == null || choices.Length < 2) return 0;
                var w = new QsoAudioChoiceWindow(title, key, defaultChoice, choices);
                try { w.Owner = owner; } catch (Exception swallowed) { Log.Swallow(swallowed); }
                w.ShowDialog();
                return w._choice;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }
    }
}
