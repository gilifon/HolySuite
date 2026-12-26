using System;
using System.Windows;

namespace HolyLogger
{
    // Everything the main window needs for CW decoding lives in this file and nowhere else.
    //
    // KEPT APART ON PURPOSE. The decoding work belongs to the 64-bit branch, while bug fixes and
    // improvements go on being made on the 32-bit one and are merged across. Every line of this work
    // that sits inside MainWindow.xaml.cs is a line those merges have to argue about; in a file of
    // its own there is nothing to argue about.
    public partial class MainWindow
    {
        // IT FOLLOWS THE RADIO INTO AND OUT OF CW, UNLESS HE CLOSED IT (2026-10-21, his rules, in this order):
        // first it was tied to the keyer, which brought it back when he had closed it; then it was left to him
        // alone, and stayed on in SSB ("this is not good"). Now: the radio leaving CW closes it, coming into CW
        // opens it - the same moments the keyer uses (UpdateVoiceMessageAvailabilityState). Closed BY HIM, it
        // stays closed, in CW too, until he opens it from the View menu - as the keyer does. Closed by the
        // program (leaving CW, or the program closing) does not count as his.
        CwDecodeWindow cwDecodeWindow;
        bool _cwDecodeClosingByProgram;

        void CloseCwDecodeByProgram(string why)
        {
            if (cwDecodeWindow == null) return;
            _cwDecodeCloseWhy = why;
            _cwDecodeClosingByProgram = true;
            try { cwDecodeWindow.Close(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { _cwDecodeClosingByProgram = false; }
        }

        // The radio came into CW: open, unless he closed it himself.
        void OpenCwDecodeOnCw()
        {
            try
            {
                if (cwDecodeWindow != null) return;
                if (CwWindowRule.OpensOnComingIntoCw(Properties.Settings.Default.AlwaysOpenCwDecoderOnCw, true,
                        Properties.Settings.Default.CwDecodeWindowWasOpen)) OpenCwDecodeWindow();
                else Log.Warn("CW WINDOW  radio came into CW: CW decoder not opened - it was closed by hand in CW last time (the View menu opens it)");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>
        /// A callsign double-clicked in the decoded text goes into the DX Callsign box - the same
        /// box he would have typed it into, so everything downstream follows on its own: {CALL} in
        /// a keyer macro reads from there, and so does Add.
        ///
        /// TYPED IN, NOT LOGGED. It is put in the box and no further: the decoder gets characters
        /// wrong, and a callsign that arrived by machine deserves the same look-over as one typed by
        /// hand before it goes in the log.
        /// </summary>
        void TakeCallsignFromDecode(string callsign)
        {
            if (string.IsNullOrWhiteSpace(callsign)) return;

            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (TB_DXCallsign == null) return;

                        TB_DXCallsign.Text = callsign.Trim().ToUpperInvariant();
                        TB_DXCallsign.CaretIndex = TB_DXCallsign.Text.Length;

                        // The focus goes with it: the next thing he does is nearly always to fill in
                        // the rest of the contact, and a callsign that lands in a box he then has to
                        // click into has saved him nothing.
                        TB_DXCallsign.Focus();
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // CTRL+K AND CTRL+D FROM ANY HOLYLOGGER WINDOW (his report, 2026-12-11: with the focus on another
        // of our windows - the Cluster, the Radio Control Panel, the log - neither key did anything; each
        // was heard only by the main window, the keyer and the decoder). Caught here, before any window,
        // box or menu sees the key, for every window of the program at once.
        //
        // Not while a dialog waits for an answer (a message box, Options): a window opening behind it
        // could not be used anyway, and the dialog's own keys stay its own. Held keys repeat; a repeat
        // is ignored, or holding Ctrl+K would open and close the keyer over and over.
        bool _cwKeysHooked;

        void HookCwWindowKeys()
        {
            if (_cwKeysHooked) return;
            _cwKeysHooked = true;
            System.Windows.Input.InputManager.Current.PreProcessInput += CwWindowKeysBeforeAll;
        }

        void CwWindowKeysBeforeAll(object sender, System.Windows.Input.PreProcessInputEventArgs e)
        {
            try
            {
                var k = e.StagingItem.Input as System.Windows.Input.KeyEventArgs;
                if (k == null || k.RoutedEvent != System.Windows.Input.Keyboard.PreviewKeyDownEvent) return;
                if (k.Key != System.Windows.Input.Key.K && k.Key != System.Windows.Input.Key.D) return;
                if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;   // Ctrl+Shift+D is the decoder's developer mode
                if (System.Windows.Interop.ComponentDispatcher.IsThreadModal) return;
                e.Cancel();
                if (k.IsRepeat) return;

                bool keyer = k.Key == System.Windows.Input.Key.K;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (!keyer) ToggleCwDecodeWindow();
                        else if (cwKeyboard != null) CloseCwKeyboard();
                        else OpenCwKeyboard();
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Ctrl+D, from the main window, the keyer or the decoder itself: opens it, or puts it away.
        // Put away with the key, it is closed by hand - the same as its X.
        internal void ToggleCwDecodeWindow()
        {
            try
            {
                Log.Warn("CW WINDOW  Ctrl+D pressed: the CW decoder is " + (cwDecodeWindow != null ? "open, closing it" : "closed, opening it"));
                if (cwDecodeWindow != null) cwDecodeWindow.Close();
                else OpenCwDecodeWindow();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE KEYBOARD STAYS WITH THE PROGRAM WHEN THE DECODER GOES AWAY (his report, 2026-12-11: Ctrl+D
        // closed it and then would not open it). The same thing the keyer had - see TakeBackTheKeyboard:
        // the window that held the keys is gone and no other window of ours has them, so the next
        // Ctrl+D goes nowhere. If none of our windows is active once the close has finished, the main
        // window takes the keys.
        void KeepTheKeyboardAfterDecoderClosed()
        {
            if (_isShutdownCleanupDone) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    foreach (Window w in Application.Current.Windows) if (w.IsActive) return;
                    Activate();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void CwDecodeMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Modeless, and only ever one of it: the operator watches the decode while he works the
            // station, so it must not hold the log hostage the way a dialog would.
            if (cwDecodeWindow != null)
            {
                try { cwDecodeWindow.Activate(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                return;
            }

            OpenCwDecodeWindow();
        }

        void OpenCwDecodeWindow([System.Runtime.CompilerServices.CallerMemberName] string from = "")
        {
            try
            {
                // Never placed before (no place of its own, none from the old settings either): it opens
                // where Reset Window Layout would put it - above the log, as wide as the log.
                try
                {
                    if (!WindowBounds.HasSaved("CwDecode") && double.IsNaN(Properties.Settings.Default.CwDecodeWindowLeft))
                        WindowBounds.SaveRect("CwDecode", CwDecodeRectAboveLog());
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                cwDecodeWindow = new CwDecodeWindow();
                try { cwDecodeWindow.Owner = this; } catch (Exception swallowed) { Log.Swallow(swallowed); }
                cwDecodeWindow.Closed += (s, args) =>
                {
                    cwDecodeWindow = null;
                    StopCwFilterAsk();
                    // Closed by him IN CW, it stays closed the next time the radio comes into CW. Closed by
                    // him outside CW says nothing about CW (see CwWindowRule); closed by the program
                    // (leaving CW, or the program going), it comes back.
                    if (!_isShutdownCleanupDone && !_cwDecodeClosingByProgram)
                        RememberCwDecodeOpen(CwWindowRule.OpensWithCwAfterClose(
                            Properties.Settings.Default.CwDecodeWindowWasOpen, byHand: true, inCw: IsCwModeActive()));
                    LogCwWindowClosed("CW decoder", ref _cwDecodeCloseWhy, Properties.Settings.Default.CwDecodeWindowWasOpen);
                    KeepTheKeyboardAfterDecoderClosed();
                };
                cwDecodeWindow.CallsignChosen += TakeCallsignFromDecode;
                cwDecodeWindow.ReportChosen += TakeReportFromDecode;
                cwDecodeWindow.ShiftRadio = ShiftRigForPitch;
                cwDecodeWindow.WentWrongWay = TuneWentWrongWay;
                cwDecodeWindow.OpenSettings = OpenOptionsOnCwDecoder;
                cwDecodeWindow.DialHz = CwDialHz;
                cwDecodeWindow.CwSide = CwSideNow;
                cwDecodeWindow.Show();
                cwDecodeWindow.CheckBandNow();   // the band bar is there with the window, not a moment after
                ApplyAlwaysOnTop();   // its Keep on top arrow, remembered (TopmostCwDecoder)
                StartCwFilterAsk();
                RememberCwDecodeOpen(true);
                Log.Warn("CW WINDOW  CW decoder opened, asked for by " + from + " | " + CwWindowsRadioNote());
                TurnOnSideToneToPc();
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                cwDecodeWindow = null;
            }
        }

        // HIS SIDE TONE TO THE PC (his request, 2026-11-13). The CW window reads his own straight-key sending from
        // the radio's side tone (see CwDecodeWindow.OneClearNote), which the radio sends down the USB sound only with
        // its "AF Beep/Speech... Output" menu item ON - OFF from the factory. So opening the window turns it on, for
        // the radios whose maker's own CI-V table names the item (read 2026-11-13):
        //   IC-7610 - CI-V Reference Guide (IC-7610_ENG_CI-V_4): 1A 05 00 84, "Connectors > USB AF/IF Output >
        //             AF Beep/Speech... Output (00=OFF, 01=ON)". Tried on his radio: the side tone comes through.
        //   IC-7300 - Full Manual (IC-7300_ENG_FM_12b) p. 19-4: 1A 05 00 62, "beep and speech output setting to
        //             ACC/USB (00=OFF, 01=ON)". Not tried on a radio: the manual says beep and speech, not side tone.
        //   IC-7300MK2 - CI-V Reference Guide (IC-7300MK2_ENG_CI-V_0): 1A 05 00 72, "SET > Connectors > USB AF/IF
        //             Output", AF Beep/Speech... Output (00=OFF, 01=ON); 00 77 is the same item for ACC. Not tried on
        //             a radio. A different number from the IC-7300's, so it comes first: "IC7300" matches it too.
        // Yaesu's manuals (FTDX10, FTDX101, FT-991A, FT-710) name no such item. Left ON when the window closes: it
        // only adds the radio's beeps and voice announcements to the PC sound.
        //
        // THE OTHER TWO ITEMS FOR THE SOUND TO THE PC (his request, 2026-11-15), set only from Options' "Set the radio
        // for CW decoding" button: Output Select = AF (on IF the radio sends a 12 kHz IF signal, nothing a decoder
        // can read) and AF SQL = OFF (Open) (ON cuts the sound whenever the radio's squelch is closed). From the same
        // documents, the same menu (IC-7300: Full Manual p. 19-5, 1A 05 00 59 "AF/IF signal output to ACC/USB
        // (00=AF, 01=IF)" and 00 61 "squelch function for the AF signal output to ACC/USB (00=OFF (Open), 01=ON)").
        // The AF Output Level is left alone on purpose: no one value is right, and other programs (WSJT-X) share it.
        // Columns: model; Output Select, AF SQL, AF Beep/Speech... Output - each the item after 1A 05, or null when the
        // radio has no such item; the three items' names as the radio's own menu writes them, so the window shows the
        // names he will find there; and the radio's name as people write it, for the list an unsupported radio is shown.
        //
        // MORE ICOMS (his request, 2026-11-15: "the most common CW radios"), each from Icom's own document:
        //   IC-705 (CI-V guide IC-705_ENG_CI-V_6), IC-9700 (IC-9700_ENG_CI-V_4), IC-7760 (IC-7760_ENG_CI-V_2):
        //     SET > Connectors > USB AF/IF Output > Output Select / AF SQL / AF Beep/Speech... Output.
        //   IC-7100 (Full Manual IC-7100_ENG_FM_5): 0084 "ACC and USB output setting (00=AF, 01=IF)", 0083 "USB audio
        //     squelch setting (00=OFF (OPEN), 01=ON)"; no beep item.
        //   IC-7410 (IC-7410_ENG_01) 0036, IC-9100 (IC-9100_ENG_2a) 0053, IC-7600 (IC-7600_ENG_4) 0028: "USB Audio SQL"
        //     only - their manuals say "the beep tones and the voice synthesizer announcements are not sent".
        //   IC-7850/7851 have no USB sound (ACC and S/PDIF only), so they are not here.
        // Order matters where one name starts another: IC7300MK2 before IC7300.
        static readonly string[,] PcSoundItems =
        {
            { "IC7610", "00 80", "00 83", "00 84", "USB AF/IF Output > Output Select", "USB AF/IF Output > AF SQL", "USB AF/IF Output > AF Beep/Speech... Output", "IC-7610" },
            { "IC7300MK2", "00 69", "00 71", "00 72", "USB AF/IF Output > Output Select", "USB AF/IF Output > AF SQL", "USB AF/IF Output > AF Beep/Speech... Output", "IC-7300MK2" },
            { "IC7300", "00 59", "00 61", "00 62", "ACC/USB Output Select", "ACC/USB AF SQL", "ACC/USB AF Beep/Speech... Output", "IC-7300" },
            { "IC705", "01 09", "01 11", "01 12", "USB AF/IF Output > Output Select", "USB AF/IF Output > AF SQL", "USB AF/IF Output > AF Beep/Speech... Output", "IC-705" },
            { "IC9700", "01 05", "01 07", "01 08", "USB AF/IF Output > Output Select", "USB AF/IF Output > AF SQL", "USB AF/IF Output > AF Beep/Speech... Output", "IC-9700" },
            { "IC7760", "01 03", "01 06", "01 07", "USB AF/IF Output > Output Select", "USB AF/IF Output > AF SQL", "USB AF/IF Output > AF Beep/Speech... Output", "IC-7760" },
            { "IC7100", "00 84", "00 83", null, "ACC/USB Output Select", "USB Audio SQL", null, "IC-7100" },
            { "IC7410", null, "00 36", null, null, "USB Audio SQL", null, "IC-7410" },
            { "IC9100", null, "00 53", null, null, "USB Audio SQL", null, "IC-9100" },
            { "IC7600", null, "00 28", null, null, "USB Audio SQL", null, "IC-7600" },
        };

        // The row for this radio, and its address, or -1.
        int PcSoundRow(OmniRig.RigX rig, out string address)
        {
            address = null;
            if (!Properties.Settings.Default.EnableOmniRigCAT || rig == null || rig.Status != OmniRig.RigStatusX.ST_ONLINE) return -1;
            string rigType = NormalizeRigType(rig.RigType);
            string key = RadioName.VoiceModelKey(rigType);
            for (int i = 0; i < PcSoundItems.GetLength(0); i++)
                if (key.StartsWith(PcSoundItems[i, 0], StringComparison.Ordinal))
                {
                    address = CwRadio.GetIcomCivAddress(rigType);
                    return address == null ? -1 : i;
                }
            return -1;
        }

        // A command to this rig - TrySendOmniRigCustomCommand's way, but to the rig named rather than the one in use.
        // replyLength 0 = an order: wait for the radio's OK (plus its echo, when it echoes), as that method does.
        bool SendToRig(OmniRig.RigX rig, string command, int replyLength, string replyEnd = "")
        {
            try
            {
                byte[] raw = ParseCustomCommand(command);
                if (replyLength == 0 && string.IsNullOrEmpty(replyEnd))
                {
                    bool? echo = IcomEchoesCommands(NormalizeRigType(rig.RigType));
                    if (echo.HasValue) replyLength = (echo.Value ? raw.Length : 0) + 6;
                }
                rig.SendCustomCommand(raw, replyLength, replyEnd ?? string.Empty);
                return true;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                return false;
            }
        }

        bool SetPcSoundItem(OmniRig.RigX rig, string address, string item, string value)
        {
            return SendToRig(rig, "FE FE " + address + " E0 1A 05 " + item + " " + value + " FD", 0);
        }

        // THE RIG TICKED IN OPTIONS, not the one in use (his screen, 2026-11-15): "2: ID-5100A" was ticked and the
        // window spoke to the IC-7610 on Rig 1, because a new choice of rig only takes effect when Options closes.
        // The window is opened from Options, so it means the rig Options shows.
        OmniRig.RigX OptionsRig()
        {
            if (OmniRigEngine == null) return null;
            return SafeOmniRig.Around(Properties.Settings.Default.SelectedOmniRig2 && !(OmniRigEngine is HamlibEngine) ? OmniRigEngine.Rig2 : OmniRigEngine.Rig1, Rig);
        }

        void TurnOnSideToneToPc()
        {
            try
            {
                string address;
                int row = PcSoundRow(Rig, out address);
                if (row >= 0 && PcSoundItems[row, 3] != null) SetPcSoundItem(Rig, address, PcSoundItems[row, 3], "01");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── OPTIONS' "SET THE RADIO FOR CW DECODING" (his design, 2026-11-15) ────────────────
        //
        // A SENSITIVE ACTION GETS FEEDBACK: the button opens RadioPcSoundWindow, which shows each setting, what the
        // radio has now, what it will be set to and the exact command; nothing goes to the radio before OK; then
        // each setting is read back from the radio and shown as taken or not.
        //
        // THE KENWOOD TS-590 (his request, 2026-11-15: "many CW users use it"). One item: the beeps - and on the
        // TS-590SG, by its manual (Menu No. 75), the side tone and the voice guide too - mixed into the USB sound.
        // PC Control Command Reference Guide (ts_590_g_pc_command_e): EX P1 (3 digits) P2 (00) P3 (0) P4 (0) P5;
        // TS-590S menu 068 and TS-590SG menu 075 "External AF output beep mix", 0=OFF 1=ON. THE TWO NUMBERS SWAP
        // MEANINGS: on the TS-590SG menu 068 is the USB port's speed, on the TS-590S 075 is CTCSS mute - and OmniRig
        // has one file, TS-590, for both. So the radio is asked first: ID; answers ID021; (TS-590S) or ID023;
        // (TS-590SG), same guide. When it does not say, nothing is sent at all.

        /// <summary>One radio menu item the window sets.</summary>
        internal sealed class PcSoundSetting
        {
            public string Name;                  // as the radio's own menu names it
            public int Wanted;                   // the value to set
            public string[] Values;              // what each value means, in the radio's words
            public string Command;               // the set command, shown to him and sent
            public string Ask;                   // the command that reads it back
            public int AskLength;                // the bytes OmniRig is to wait for (Icom), or 0
            public string AskEnd;                // or the character the answer ends with (Kenwood)
            public Func<byte[], int> ValueIn;    // the value in an answer, or -1
        }

        internal sealed class PcSoundPlanResult
        {
            public System.Collections.Generic.List<PcSoundSetting> Settings;   // null when nothing can be done
            public string Radio;                                                  // the radio, as he will know it
            public string Why;                                                    // when Settings is null
        }

        // The rig the window is working on - Options' choice when it opened (see OptionsRig).
        OmniRig.RigX _pcSoundRig;

        /// <summary>What the window will set on the radio ticked in Options - or why nothing.</summary>
        internal async System.Threading.Tasks.Task<PcSoundPlanResult> PcSoundPlanAsync()
        {
            var result = new PcSoundPlanResult();
            try
            {
                var rig = _pcSoundRig = OptionsRig();
                if (!Properties.Settings.Default.EnableOmniRigCAT || rig == null || rig.Status != OmniRig.RigStatusX.ST_ONLINE)
                {
                    result.Why = rig != null && Properties.Settings.Default.EnableOmniRigCAT
                        ? "Rig " + (Hamlib.InUse ? Hamlib.Selected : Properties.Settings.Default.SelectedOmniRig2 ? 2 : 1) + " (" + rig.RigType + ") is not connected."
                        : "HolyLogger is not connected to the radio.";
                    return result;
                }
                result.Radio = rig.RigType;

                string address;
                int row = PcSoundRow(rig, out address);
                if (row >= 0) { result.Settings = IcomPcSoundPlan(rig, row, address); return result; }

                if (RadioName.VoiceModelKey(NormalizeRigType(rig.RigType)).StartsWith("TS590", StringComparison.Ordinal))
                {
                    int id = await AskRig(rig, "ID;", 0, ";", RadioAnswers.AsciiNumberAfter("ID"));
                    if (id == 21) { result.Radio = "TS-590S"; result.Settings = KenwoodBeepMix("068", "Menu 68, External AF output beep mix"); }
                    else if (id == 23) { result.Radio = "TS-590SG"; result.Settings = KenwoodBeepMix("075", "Menu 75, Mixing beep tones for ACC2/USB audio output"); }
                    else result.Why = "The radio did not say whether it is a TS-590S or a TS-590SG, so nothing will be sent.";
                    return result;
                }

                // THE KENWOOD TS-890S (2026-11-15). Its PC Control Command Reference Guide (ts890_pc_command_en_rev1):
                // EX P1 (0) P2 (07) P3 (11) P4 (space) P5 (3 digits); menu 0-07-11 "Audio Output Type (Rear Connectors)",
                // 000 = All, 001 = Received Audio Only. Its manual (16-7): "All: Enables output of beep tone, voice
                // guidance, audio of voice message memory and recorded audio or sidetone" to the USB-B connector - and
                // All is the factory setting. Asked first like the TS-590 (ID; answers ID024;), since OmniRig has no
                // file of its own for it and a file made for another Kenwood could carry the name.
                if (RadioName.VoiceModelKey(NormalizeRigType(rig.RigType)).StartsWith("TS890", StringComparison.Ordinal))
                {
                    int id = await AskRig(rig, "ID;", 0, ";", RadioAnswers.AsciiNumberAfter("ID"));
                    if (id == 24)
                    {
                        result.Radio = "TS-890S";
                        result.Settings = new System.Collections.Generic.List<PcSoundSetting>
                        {
                            new PcSoundSetting
                            {
                                Name = "Menu 7-11, Audio Output Type (Rear Connectors)",
                                Wanted = 0,
                                Values = new[] { "All", "Received Audio Only" },
                                Command = "EX00711 000;",
                                Ask = "EX00711;",
                                AskLength = 0,
                                AskEnd = ";",
                                ValueIn = RadioAnswers.AsciiNumberAfter("EX00711 "),
                            },
                        };
                    }
                    else result.Why = "The radio did not say it is a TS-890S, so nothing will be sent.";
                    return result;
                }

                // THE LIST ONLY WHEN IT HELPS (his choice, 2026-11-15): a supported radio's owner never sees it.
                var names = new System.Collections.Generic.List<string>();
                for (int i = 0; i < PcSoundItems.GetLength(0); i++) names.Add(PcSoundItems[i, 7]);
                names.Add("TS-590S");
                names.Add("TS-590SG");
                names.Add("TS-890S");
                result.Why = "Your " + rig.RigType + " is not supported yet. Supported: " + string.Join(", ", names) + ".";
                return result;
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                result.Settings = null;
                result.Why = "HolyLogger could not talk to the radio.";
                return result;
            }
        }

        System.Collections.Generic.List<PcSoundSetting> IcomPcSoundPlan(OmniRig.RigX rig, int row, string address)
        {
            // Nine bytes of question, echoed back when this radio echoes, then the ten of the answer.
            bool? echo = IcomEchoesCommands(NormalizeRigType(rig.RigType));
            var plan = new System.Collections.Generic.List<PcSoundSetting>();
            string[][] values = { new[] { "AF", "IF" }, new[] { "OFF (Open)", "ON" }, new[] { "OFF", "ON" } };
            int[] wanted = { 0, 0, 1 };
            for (int k = 0; k < 3; k++)
            {
                string item = PcSoundItems[row, k + 1];
                if (item == null) continue;            // this radio has no such item
                plan.Add(new PcSoundSetting
                {
                    Name = PcSoundItems[row, k + 4],
                    Wanted = wanted[k],
                    Values = values[k],
                    Command = "FE FE " + address + " E0 1A 05 " + item + " " + wanted[k].ToString("X2") + " FD",
                    Ask = "FE FE " + address + " E0 1A 05 " + item + " FD",
                    AskLength = (echo == false ? 0 : 9) + 10,
                    AskEnd = string.Empty,
                    ValueIn = RadioAnswers.IcomValueOf(item),
                });
            }
            return plan;
        }

        static System.Collections.Generic.List<PcSoundSetting> KenwoodBeepMix(string menu, string name)
        {
            return new System.Collections.Generic.List<PcSoundSetting>
            {
                new PcSoundSetting
                {
                    Name = name,
                    Wanted = 1,
                    Values = new[] { "OFF", "ON" },
                    Command = "EX" + menu + "00001;",
                    Ask = "EX" + menu + "0000;",
                    AskLength = 0,
                    AskEnd = ";",
                    ValueIn = RadioAnswers.AsciiNumberAfter("EX" + menu + "0000"),
                },
            };
        }

        internal bool WritePcSoundSetting(PcSoundSetting s)
        {
            return _pcSoundRig != null && SendToRig(_pcSoundRig, s.Command, 0);
        }

        /// <summary>The value the radio has for this item now, or -1 when it did not answer in 2 s.</summary>
        internal System.Threading.Tasks.Task<int> ReadPcSoundSetting(PcSoundSetting s)
        {
            return AskRig(_pcSoundRig, s.Ask, s.AskLength, s.AskEnd, s.ValueIn);
        }

        // The window waiting for one answer from the radio; OmniRigEngine_CustomReply hands every reply to it.
        volatile Action<byte[]> _pcSoundReply;

        internal void PcSoundReplyArrived(object reply)
        {
            var listener = _pcSoundReply;
            if (listener == null) return;
            byte[] raw = CwRadio.ReplyBytes(reply);
            if (raw != null) listener(raw);
        }

        // A question to the rig, and the value read from its answer - or -1 when none came in 2 s.
        async System.Threading.Tasks.Task<int> AskRig(OmniRig.RigX rig, string ask, int length, string end, Func<byte[], int> valueIn)
        {
            if (rig == null) return -1;
            var done = new System.Threading.Tasks.TaskCompletionSource<int>(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
            _pcSoundReply = b => { int v = valueIn(b); if (v >= 0) done.TrySetResult(v); };
            try
            {
                if (!SendToRig(rig, ask, length, end)) return -1;
                var first = await System.Threading.Tasks.Task.WhenAny(done.Task, System.Threading.Tasks.Task.Delay(2000));
                return first == done.Task ? done.Task.Result : -1;
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                return -1;
            }
            finally { _pcSoundReply = null; }
        }

        // ---- THE FILTER WATERFALL'S QUESTIONS TO THE RADIO (2026-11-22) -----------------------------------------
        //
        // The CW window's filter waterfall is as wide as the radio's filter and centred on the radio's own CW pitch.
        // Both are asked of the radio once a second while the window is open, from the maker's own table
        // (IC-7610 CI-V Reference Guide, IC-7610_ENG_CI-V_4):
        //   1A 03  "Send/read the selected IF filter width" - in CW 00-09 = 50-500 Hz in 50 Hz steps,
        //          10-40 = 600 Hz-3.6 kHz in 100 Hz steps. The answer FE FE E0 <radio> 1A 03 dd FD.
        //   14 09  "Send/read CW pitch (5 Hz steps)" - 0000 = 300 Hz, 0128 = 600 Hz, 0255 = 900 Hz.
        // THE RADIOS WHOSE GUIDE WAS READ FOR THIS - the same two commands, the same numbers (2026-11-23, his request
        // after his IC-7300 showed "BW ~250", the "~" meaning measured): IC-7610 (IC-7610_ENG_CI-V_4), IC-7300MK2
        // (its CI-V Reference Guide, p. 19 and the command table) and IC-9700 (its CI-V Reference Guide). The IC-7300
        // goes with its MK2. Copies in his Downloads\Radio Manuals. The IC-705 guide was not found: the IC-705 and
        // every other radio get the width measured from the sound (see CwFilterSpectrum.MeasureFilter).
        System.Windows.Threading.DispatcherTimer _cwFilterAskTimer;

        void StartCwFilterAsk()
        {
            if (_cwFilterAskTimer == null)
            {
                _cwFilterAskTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _cwFilterAskTimer.Tick += (s, e) => AskRadioCwFilter();
            }
            _cwPitchToRadio = true;      // his pitch goes to the radio on the first tick the radio can take it
            if (!_cwPitchHooked)
            {
                _cwPitchHooked = true;
                // Changed in Options: sent again, on the next tick.
                CwDecodeWindow.PitchChanged += () => _cwPitchToRadio = true;
            }
            _cwFilterAskTimer.Start();
        }

        // HIS PITCH TO THE RADIO (his request, 2026-11-22). The radio centres its CW filter on its OWN pitch, the
        // waterfall's red line is the pitch in Options - on his radio 750 against 700, so the line sat 55 Hz off the
        // middle of a 300 Hz filter and a station snapped to it sat near the filter's edge. So the pitch in Options
        // is sent to the radio: when the window opens, and again whenever it is changed in Options. Not every
        // second - a turn of the radio's own pitch knob is his, and is not undone.
        // IC-7610 CI-V Reference Guide: 14 09 "Send/read CW pitch (5 Hz steps)", 0000 = 300 Hz, 0128 = 600 Hz,
        // 0255 = 900 Hz - the same command the waterfall reads it with. A pitch outside 300-900 Hz is not sent.
        volatile bool _cwPitchToRadio;
        bool _cwPitchHooked;

        void SendCwPitchToRadio(string icom)
        {
            _cwPitchToRadio = false;
            int pitch = Properties.Settings.Default.CwPitchHz;
            if (pitch < 300 || pitch > 900) return;
            int level = (int)Math.Round((pitch - 300) * 255 / 600.0);
            string bcd = (level / 100).ToString("00") + " " + (level % 100).ToString("00");
            TrySendOmniRigCustomCommand("FE FE " + icom + " E0 14 09 " + bcd + " FD");
            // read back on the next tick, like every second, so the waterfall centres on it
        }

        void StopCwFilterAsk()
        {
            if (_cwFilterAskTimer != null) _cwFilterAskTimer.Stop();
        }

        static bool ReadsCwFilterFromRadio(string rigType)
        {
            string name = System.Text.RegularExpressions.Regex.Replace(rigType ?? string.Empty, "[^A-Za-z0-9]", string.Empty);
            return name.StartsWith("IC7610", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("IC7300", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("IC9700", StringComparison.OrdinalIgnoreCase);
        }

        void AskRadioCwFilter()
        {
            try
            {
                if (cwDecodeWindow == null) { StopCwFilterAsk(); return; }
                if (!IsCatLive()) return;
                // Not while sending: a question on the wire in the middle of a message competes with it.
                if (CwDecodeWindow.KeyerTransmitting || CwDecodeWindow.RadioTransmitting) return;
                if (DateTime.UtcNow - lastCwSendUtc < TimeSpan.FromSeconds(3)) return;

                string rigType = NormalizeRigType(Rig.RigType);
                int mode = (int)Rig.Mode;
                if (mode != PM_CW_U && mode != PM_CW_L) return;

                // Kenwood and Yaesu: their own words, answered in text ending ";" (see AsciiFilterFamily).
                _asciiFilterFamily = RadioAnswers.AsciiFilterFamily(rigType);
                if (_asciiFilterFamily != null)
                {
                    if (_cwPitchToRadio) { SendCwPitchAscii(_asciiFilterFamily); return; }
                    string pitchAsk = _asciiFilterFamily == "TS590" ? null : _asciiFilterFamily.StartsWith("TS") ? "PT;" : "KP;";
                    if (pitchAsk != null) TrySendOmniRigCustomCommand(pitchAsk, 0, ";");
                    TrySendOmniRigCustomCommand(_asciiFilterFamily == "TS590" ? "FW;" : _asciiFilterFamily.StartsWith("TS") ? "SL0;" : "SH0;", 0, ";");
                    return;
                }

                if (!ReadsCwFilterFromRadio(rigType)) return;
                string icom = CwRadio.GetIcomCivAddress(rigType);
                if (icom == null) return;

                if (_cwPitchToRadio) { SendCwPitchToRadio(icom); return; }

                // The radio echoes the 7 bytes sent, then answers (see BuildCwSpeedReadCommand).
                bool echo = IcomEchoesCommands(rigType) != false;
                // The pitch every second too (his choice, 2026-11-22; it was every 5th): a turn of the radio's pitch
                // knob re-centres the waterfall within a second.
                TrySendOmniRigCustomCommand("FE FE " + icom + " E0 14 09 FD", (echo ? 7 : 0) + 9, string.Empty);
                TrySendOmniRigCustomCommand("FE FE " + icom + " E0 1A 03 FD", (echo ? 7 : 0) + 8, string.Empty);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ---- KENWOOD AND YAESU (2026-11-23, his request "please check other radios as well") ----------------------
        //
        // Each from the maker's own command guide, copies in his Downloads\Radio Manuals; every table read off the
        // page itself, not the text copy (its columns slip). Only the CW column, and only asked in CW.
        //   TS-590S/SG  FW;  -> FWnnnn;  the DSP filter width in Hz (CW: 50 ... 2500). No pitch command (menu only).
        //   TS-890S     SL0; -> SL0nn;   passband width ID, CW column (p. 61); PT; -> PTnnn; 000-160 = 300-1100 Hz, 5 Hz steps
        //   TS-990S     SL0; -> SL0nn;   main band, CW column (p. 52);        PT; -> PTnnn; 000-080 = 300-1100 Hz, 10 Hz steps
        //   FTDX10, FTDX101  SH0; -> SH00nn;  Table 3 CW column;  KP; -> KPnn; 00-75 = 300-1050 Hz, 10 Hz steps
        //   FT-991A, FT-891  SH0; -> SH0nn;   CW (Narrow/Wide) columns, one list by number; same KP
        // ID 00 on the Yaesus is "default" - its width is not in the table, so it is left to the measuring.
        static readonly int[] Ts890CwWidth = { 50, 80, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000, 1500, 2000, 2500 };
        static readonly int[] Ts990CwWidth = { 50, 80, 100, 150, 200, 250, 300, 400, 500, 600, 1000, 1500, 2000, 2500 };
        static readonly int[] FtdxCwWidth = { 0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 600, 800, 1200, 1400, 1700, 2000, 2400, 3000 };
        static readonly int[] Ft991CwWidth = { 0, 50, 100, 150, 200, 250, 300, 350, 400, 450, 500, 800, 1200, 1400, 1700, 2000, 2400, 3000 };
        volatile string _asciiFilterFamily;

        // His pitch to the radio, as SendCwPitchToRadio does for the Icoms.
        void SendCwPitchAscii(string family)
        {
            _cwPitchToRadio = false;
            int pitch = Properties.Settings.Default.CwPitchHz;
            if (family == "TS890" && pitch >= 300 && pitch <= 1100) TrySendOmniRigCustomCommand("PT" + ((pitch - 300) / 5).ToString("000") + ";");
            else if (family == "TS990" && pitch >= 300 && pitch <= 1100) TrySendOmniRigCustomCommand("PT" + ((pitch - 300) / 10).ToString("000") + ";");
            else if ((family == "FTDX" || family == "FT991") && pitch >= 300 && pitch <= 1050) TrySendOmniRigCustomCommand("KP" + ((pitch - 300) / 10).ToString("00") + ";");
        }

        // A Kenwood or Yaesu answer: true when it was one of ours.
        bool CwFilterAsciiReply(byte[] b)
        {
            string family = _asciiFilterFamily;
            if (family == null) return false;
            string s = System.Text.Encoding.ASCII.GetString(b);
            var m = System.Text.RegularExpressions.Regex.Match(s, family == "TS590" ? @"FW(\d{4});"
                                                                : family.StartsWith("TS") ? @"SL0(\d\d);"
                                                                : family == "FTDX" ? @"SH00(\d\d);" : @"SH0(\d\d);");
            if (m.Success)
            {
                int v = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int[] table = family == "TS890" ? Ts890CwWidth : family == "TS990" ? Ts990CwWidth : family == "FTDX" ? FtdxCwWidth : family == "FT991" ? Ft991CwWidth : null;
                int hz = table == null ? v : v < table.Length ? table[v] : 0;
                if (hz > 0) Dispatcher.BeginInvoke(new Action(() => { if (cwDecodeWindow != null) cwDecodeWindow.RadioFilter(hz); }));
                return true;
            }
            m = System.Text.RegularExpressions.Regex.Match(s, family.StartsWith("TS") ? @"PT(\d{3});" : @"KP(\d\d);");
            if (m.Success && family != "TS590")
            {
                int v = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int pitch = family == "TS890" ? 300 + v * 5 : 300 + v * 10;
                Dispatcher.BeginInvoke(new Action(() => { if (cwDecodeWindow != null) cwDecodeWindow.RadioPitch(pitch); }));
                return true;
            }
            return false;
        }

        // From OmniRigEngine_CustomReply, on OmniRig's thread: the answers to 1A 03 and 14 09, addressed to us (E0
        // in the TO place, which tells the answer from the echo of the question).
        void CwFilterReplyArrived(object reply)
        {
            if (cwDecodeWindow == null) return;
            byte[] b = CwRadio.ReplyBytes(reply);
            if (b == null) return;
            if (CwFilterAsciiReply(b)) return;
            for (int i = 0; i + 7 < b.Length; i++)
            {
                if (b[i] != 0xFE || b[i + 1] != 0xFE || b[i + 2] != 0xE0) continue;
                if (b[i + 4] == 0x1A && b[i + 5] == 0x03 && b[i + 7] == 0xFD)
                {
                    int d = RadioAnswers.Bcd(b[i + 6]);
                    int hz = d < 0 ? 0 : d <= 9 ? (d + 1) * 50 : d <= 40 ? 600 + (d - 10) * 100 : 0;
                    if (hz > 0) Dispatcher.BeginInvoke(new Action(() => { if (cwDecodeWindow != null) cwDecodeWindow.RadioFilter(hz); }));
                    return;
                }
                if (i + 8 < b.Length && b[i + 4] == 0x14 && b[i + 5] == 0x09 && b[i + 8] == 0xFD)
                {
                    int hi = RadioAnswers.Bcd(b[i + 6]), lo = RadioAnswers.Bcd(b[i + 7]);
                    int level = hi < 0 || lo < 0 ? -1 : hi * 100 + lo;
                    if (level < 0 || level > 255) return;
                    int pitch = (int)(Math.Round((300 + level * 600 / 255.0) / 5) * 5);
                    Dispatcher.BeginInvoke(new Action(() => { if (cwDecodeWindow != null) cwDecodeWindow.RadioPitch(pitch); }));
                    return;
                }
            }
        }

        /// <summary>The radio's dial in Hz, for the filter waterfall's ruler; 0 when there is no radio.</summary>
        // THE BAND BAR FOLLOWS THE RADIO'S OWN REPORT (his word, 2026-12-10: "faster than now"). OmniRig raises
        // ParamsChange the moment it has read a new frequency; the decoder is told then, instead of finding out at
        // its next look, up to a quarter of a second later. The event comes for every step of the dial and not on
        // the screen's thread, so one look is queued at a time.
        int _cwBandLookQueued;
        internal void CwBandMayHaveChanged()
        {
            if (cwDecodeWindow == null) return;
            if (System.Threading.Interlocked.Exchange(ref _cwBandLookQueued, 1) == 1) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                _cwBandLookQueued = 0;
                try { if (cwDecodeWindow != null) cwDecodeWindow.CheckBandNow(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));
        }

        internal double CwDialHz()
        {
            if (!IsCatLive()) return 0;
            try
            {
                long f = Rig.RxHz();
                if (f <= 0) f = Rig.Freq;
                if (f <= 0) f = Rig.FreqA;
                return f > 0 ? f : 0;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        /// <summary>+1 when the radio hears CW on the upper side, -1 on the lower, 0 when not known - worked out as
        /// ShiftRigForPitch does, so the waterfall and the move it makes always agree.</summary>
        internal int CwSideNow()
        {
            if (!IsCatLive()) return 0;
            try
            {
                int mode = (int)Rig.Mode;
                bool upper;
                if (mode == PM_CW_U) upper = true;
                else if (mode == PM_CW_L) upper = false;
                else return 0;
                if (Properties.Settings.Default.SwapCwSideband) upper = !upper;
                if (_tuneTheOtherWay) upper = !upper;
                return upper ? 1 : -1;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        static void RememberCwDecodeOpen(bool open)
        {
            if (Properties.Settings.Default.CwDecodeWindowWasOpen == open) return;
            Properties.Settings.Default.CwDecodeWindowWasOpen = open;
            SettingsFlush.RequestSave();
        }
    }

    /// <summary>
    /// "Set the radio for CW decoding" (his design, 2026-11-15): the settings, what the radio has now, what they
    /// will be and the exact commands; OK sends them; then each is read back and marked taken or not. Kept in
    /// this file rather than one of its own so the project file need not change while Visual Studio has it open.
    /// </summary>
    internal sealed class RadioPcSoundWindow : Window
    {
        readonly MainWindow _main;
        readonly System.Windows.Controls.StackPanel _stack;
        readonly System.Windows.Controls.TextBlock _say;
        readonly System.Windows.Controls.Button _ok, _cancel;
        System.Collections.Generic.List<MainWindow.PcSoundSetting> _plan;
        System.Windows.Controls.TextBlock[] _now, _result;

        internal RadioPcSoundWindow(Window owner, MainWindow main)
        {
            _main = main;
            Owner = owner;
            Title = "Set the radio for CW decoding";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Background = ThemeManager.Brush("WindowBg");
            FontSize = 16;

            _stack = new System.Windows.Controls.StackPanel { Margin = new Thickness(18, 14, 18, 14), MinWidth = 420 };
            _say = Words("Asking the radio...", 0);
            _say.MaxWidth = 560;                                  // a long list of radios wraps instead of widening
            _say.TextWrapping = TextWrapping.Wrap;
            _stack.Children.Add(_say);

            _ok = new System.Windows.Controls.Button { Content = "OK", MinWidth = 110, Height = 34, Margin = new Thickness(0, 0, 10, 0), IsDefault = true, IsEnabled = false };
            _cancel = new System.Windows.Controls.Button { Content = "Cancel", MinWidth = 110, Height = 34, IsCancel = true };
            _cancel.Click += (s, e) => Close();
            _ok.Click += async (s, e) => await SendAndCheck();

            var buttons = new System.Windows.Controls.StackPanel
            {
                Orientation = System.Windows.Controls.Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0),
            };
            buttons.Children.Add(_ok);
            buttons.Children.Add(_cancel);
            _stack.Children.Add(buttons);
            Content = _stack;

            // The plan may need the radio's own answer first (which TS-590 it is), so it is made once the window is up.
            Loaded += async (s, e) => await Fill();
        }

        async System.Threading.Tasks.Task Fill()
        {
            var made = await _main.PcSoundPlanAsync();
            _plan = made.Settings;
            if (_plan == null)
            {
                _say.Text = made.Why;
                _ok.Visibility = Visibility.Collapsed;
                _cancel.Content = "Close";
                return;
            }
            _say.Text = "Radio: " + made.Radio + ". These settings will be sent:";

            var grid = new System.Windows.Controls.Grid { Margin = new Thickness(0, 12, 0, 0) };
            for (int c = 0; c < 5; c++) grid.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
            string[] heads = { "Setting", "Now", "Set to", "Command", "" };
            grid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());
            for (int c = 0; c < heads.Length; c++) Put(grid, Words(heads[c], 0, true), 0, c);

            _now = new System.Windows.Controls.TextBlock[_plan.Count];
            _result = new System.Windows.Controls.TextBlock[_plan.Count];
            for (int r = 0; r < _plan.Count; r++)
            {
                var p = _plan[r];
                grid.RowDefinitions.Add(new System.Windows.Controls.RowDefinition());
                Put(grid, Words(p.Name, 0), r + 1, 0);
                Put(grid, _now[r] = Words("reading...", 0), r + 1, 1);
                Put(grid, Words(p.Values[p.Wanted], 0), r + 1, 2);
                var cmd = Words(p.Command, 0);
                cmd.FontFamily = new System.Windows.Media.FontFamily("Consolas");
                Put(grid, cmd, r + 1, 3);
                Put(grid, _result[r] = Words("", 0, true), r + 1, 4);
            }
            _stack.Children.Insert(1, grid);

            // What the radio has now - read before anything is sent, so he sees what will change.
            // Each in the log too (his request, 2026-12-16): after this button his IC-7300 sent PC messages it had
            // not sent before, and the log could not say what the button had found on the radio.
            for (int r = 0; r < _plan.Count; r++)
            {
                _now[r].Text = Shown(_plan[r], await _main.ReadPcSoundSetting(_plan[r]));
                Log.Warn("SET RADIO FOR CW DECODING  " + made.Radio + " " + _plan[r].Name + ": now " + _now[r].Text
                         + ", to be set to " + _plan[r].Values[_plan[r].Wanted]);
            }
            _ok.IsEnabled = true;
        }

        static System.Windows.Controls.TextBlock Words(string text, double top, bool bold = false)
        {
            var t = new System.Windows.Controls.TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 16,
                Margin = new Thickness(0, top, 18, 6),
                VerticalAlignment = VerticalAlignment.Center,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            };
            t.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextBrush");
            return t;
        }

        static void Put(System.Windows.Controls.Grid grid, UIElement e, int row, int col)
        {
            System.Windows.Controls.Grid.SetRow(e, row);
            System.Windows.Controls.Grid.SetColumn(e, col);
            grid.Children.Add(e);
        }

        static string Shown(MainWindow.PcSoundSetting p, int value)
        {
            if (value < 0) return "no answer";
            return value < p.Values.Length ? p.Values[value] : value.ToString();
        }

        async System.Threading.Tasks.Task SendAndCheck()
        {
            _ok.IsEnabled = false;
            _cancel.IsEnabled = false;
            _say.Text = "Sending...";
            for (int r = 0; r < _plan.Count; r++) _main.WritePcSoundSetting(_plan[r]);

            int taken = 0;
            for (int r = 0; r < _plan.Count; r++)
            {
                int value = await _main.ReadPcSoundSetting(_plan[r]);
                bool ok = value == _plan[r].Wanted;
                if (ok) taken++;
                _now[r].Text = Shown(_plan[r], value);
                _result[r].Text = ok ? "✓ taken" : "✗ not taken";
                Log.Warn("SET RADIO FOR CW DECODING  " + _plan[r].Name + " set to " + _plan[r].Values[_plan[r].Wanted]
                         + " - the radio now reads " + Shown(_plan[r], value) + (ok ? "" : " - NOT TAKEN"));
                _result[r].Foreground = ok ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2E, 0x9E, 0x44))
                                           : System.Windows.Media.Brushes.Firebrick;
            }
            _say.Text = taken == _plan.Count ? "Done. The radio took every setting." : "The radio did not take every setting - see the marks.";
            _ok.Visibility = Visibility.Collapsed;
            _cancel.Content = "Close";
            _cancel.IsEnabled = true;
        }
    }
}
