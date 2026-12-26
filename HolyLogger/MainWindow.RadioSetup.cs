using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace HolyLogger
{
    // Tools > Radio Setup: opening the window, and its questions to the radio through OmniRig.
    public partial class MainWindow
    {
        RadioSetupWindow _radioSetupWindow;
        RadioSetupLink _radioSetupLink;

        // THE RADIO HOLYLOGGER WORKS WITH - the rig chosen in Options > General (his request, 2026-12-25).
        private void RadioSetupMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // The type is known from OmniRig even while the radio is off, and from OmniRig's file while OmniRig is not running:
            // the window must open without a radio too, for its Find my radio.
            string rig = Rig == null ? null : NormalizeRigType(Rig.RigType);
            if (string.IsNullOrWhiteSpace(rig)) rig = NormalizeRigType(ReadOmniRigRigTypeFromFile(Properties.Settings.Default.SelectedOmniRig2));
            if (string.IsNullOrWhiteSpace(rig))
            {
                HolyMessageBox.ShowWarning("No radio is chosen.\n\nChoose it in Tools > Options > General.", "Radio Setup", this);
                return;
            }
            SetupModel model = RadioSetupModels.For(rig);
            if (model == null)
            {
                HolyMessageBox.ShowWarning("There is no Radio Setup for the " + rig + " yet.\n\nIt works with: "
                    + string.Join(", ", RadioSetupModels.All.Select(m => m.Name).OrderBy(n => n)) + ".", "Radio Setup", this);
                return;
            }
            if (_radioSetupWindow != null)
            {
                if (_radioSetupWindow.Model == model)
                {
                    if (_radioSetupWindow.WindowState == WindowState.Minimized) _radioSetupWindow.WindowState = WindowState.Normal;
                    _radioSetupWindow.Activate();
                    return;
                }
                _radioSetupWindow.Close();       // the window of the radio he had before
            }

            var link = new RadioSetupLink(model, q => AskSetupRadio(model, q), c => SendSetupRadio(model, c), () => SetupRadioProblem(model), SetupRadioMustWait);
            var window = new RadioSetupWindow(link, () => StopTransmissionFromEsc(), FinderHost(model, rig)) { Owner = this };
            WindowBounds.Attach(window, "RadioSetup" + model.Key);
            window.Closed += (s, a) => { if (_radioSetupWindow == window) _radioSetupWindow = null; };
            _radioSetupWindow = window; _radioSetupLink = link;
            window.Show();
            var running = link.Run();
        }

        // ── FIND MY RADIO (his request, 2026-12-25), for the row in the Radio Setup window ──

        RadioFinderHost FinderHost(SetupModel model, string rig)
        {
            bool rig2 = Properties.Settings.Default.SelectedOmniRig2;
            Func<bool, Tuple<string, int, bool>> place = second =>
            {
                if (Hamlib.InUse) { var s = Hamlib.Radio(); return Tuple.Create(second != rig2 || !s.Port.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ? null : s.Port, s.Speed, false); }
                string port; int speed; bool rts;
                OmniRigFile.Place(OmniRigFile.DefaultPath, second, out port, out speed, out rts);
                return Tuple.Create(port, speed, rts);
            };
            return new RadioFinderHost
            {
                Finder = () => new RadioFinder(model, model.Icom ? CwRadio.GetIcomCivAddress(rig) : null, null),
                Now = () => { var p = place(rig2); return Tuple.Create(p.Item1, p.Item2); },
                Ports = () =>
                {
                    var now = place(rig2);
                    bool other = !Hamlib.InUse && HasRadio(ReadOmniRigRigTypeFromFile(!rig2));
                    var st = Properties.Settings.Default;
                    return RadioFinder.Order(System.IO.Ports.SerialPort.GetPortNames(), OptionsUserControls.GeneralSettingsControl.FriendlyPortNames(), now.Item1, now.Item3,
                                             other ? place(!rig2).Item1 : null, st.RotatorEnabled ? st.RotatorPort : null);
                },
                Free = FreeCatPort,
                AskAgain = text => HolyMessageBox.ShowConfirm(text, "Find my radio", HolyMsgType.Info, _radioSetupWindow ?? (Window)this, yesText: "Look again", noText: "Cancel"),
                Tell = text => HolyMessageBox.ShowWarning(text, "Find my radio", _radioSetupWindow ?? (Window)this),
                Save = (radio, speed) =>
                {
                    if (!Hamlib.InUse) return OmniRigFile.Save(OmniRigFile.DefaultPath, rig2, radio.Port.Name, speed, radio.RtsHigh);
                    var s = Hamlib.Radio(); s.Port = radio.Port.Name; s.Speed = speed;
                    Hamlib.Save(Hamlib.Selected, s);
                    return null;
                },
                Start = async () =>
                {
                    if (_isShutdownCleanupDone || Dispatcher.HasShutdownStarted || !Properties.Settings.Default.EnableOmniRigCAT) return;
                    await StartOmniRigAsync();
                    UpdateStatus();
                }
            };
        }

        // OmniRig holds the COM port as long as it runs, and closes by itself when nobody uses it any more. When it does not,
        // another program may be using it, so it is closed only when he says so.
        async Task<string> FreeCatPort()
        {
            if (_omniRigStarting != null) await _omniRigStarting;
            StopOmniRig();
            await _hamlibEnding;            // Hamlib holds the port too, until it has ended
            for (int i = 0; i < 25 && OmniRigStart.Look().Running; i++) await Task.Delay(100);
            if (!OmniRigStart.Look().Running) return null;
            if (!HolyMessageBox.ShowConfirm("HolyLogger must close OmniRig to reach the radio.\n\nAnother program that uses OmniRig will lose the radio until you start that program again.",
                                            "Find my radio", HolyMsgType.Warning, ActiveOwner(), yesText: "Close OmniRig", noText: "Cancel")) return "";
            await Task.Run(() => OmniRigStart.CloseRunning());
            return OmniRigStart.Look().Running ? "OmniRig could not be closed. Close it, then try again." : null;
        }

        // Why this radio cannot be reached now, or null.
        string SetupRadioProblem(SetupModel model)
        {
            if (!IsCatLive()) return "No radio. Is CAT on, and the radio switched on?";
            string rig = NormalizeRigType(Rig.RigType);
            if (RadioSetupModels.For(rig) != model) return "The radio is now the " + rig + ". Open Radio Setup again for it.";
            if (model.Icom && CwRadio.GetIcomCivAddress(rig) == null) return "The CI-V address of the " + model.Name + " was not found in " + (Hamlib.InUse ? "Hamlib." : "OmniRig.");
            return null;
        }

        // A voice message from this PC is setting the radio or being set back, or a settings window waits for an
        // answer: this window asks nothing meanwhile. Nor while it is minimized.
        bool SetupRadioMustWait()
        {
            return _txAudioChecking || _txAudioGate.CurrentCount == 0 || _pcSoundReply != null
                || (_radioSetupWindow != null && _radioSetupWindow.WindowState == WindowState.Minimized && !_radioSetupWindow.HasWorkInHand);
        }

        // An Icom command is wrapped here: FE FE, the radio's address, E0 (us), the command, FD.
        string SetupCommand(SetupModel model, string command)
        {
            return model.Icom ? "FE FE " + CwRadio.GetIcomCivAddress(NormalizeRigType(Rig.RigType)) + " E0 " + command + " FD" : command;
        }

        bool SendSetupRadio(SetupModel model, string command)
        {
            return SetupRadioProblem(model) == null && SendToRig(Rig, SetupCommand(model, command), 0);
        }

        // The answer to OUR question: OmniRig says which command each answer belongs to.
        volatile Action<byte[], byte[]> _setupReply;

        void SetupReplyArrived(object command, object reply)
        {
            var listener = _setupReply;
            if (listener == null) return;
            byte[] answer = CwRadio.ReplyBytes(reply);
            if (answer != null) listener(CwRadio.ReplyBytes(command), answer);
        }

        // One question at a time: the main window's S meter and the Radio Setup window both ask here.
        readonly System.Threading.SemaphoreSlim _setupAskGate = new System.Threading.SemaphoreSlim(1, 1);

        Task<string> AskSetupRadio(SetupModel model, string question)
        {
            return AskRadio(model.Icom, question, () => SetupRadioProblem(model) == null);
        }

        async Task<string> AskRadio(bool icom, string question, Func<bool> ready)
        {
            await _setupAskGate.WaitAsync();
            try { return ready() ? await AskRadioNow(icom, question) : null; }
            finally { _setupAskGate.Release(); }
        }

        // Yaesu and Kenwood: the answer without its ";". Icom: the command and its value, "14 01 01 28". An older
        // Yaesu's five bytes, "00 00 00 00 E7|1": the bytes that came. "?" when the radio refused the question, null
        // when it did not answer.
        async Task<string> AskRadioNow(bool icom, string question)
        {
            var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            int bar = question.IndexOf('|'), length = 0;
            string plain = bar < 0 ? question : question.Substring(0, bar);
            string whole = icom ? "FE FE " + CwRadio.GetIcomCivAddress(NormalizeRigType(RigTypeSoon())) + " E0 " + plain + " FD" : plain;
            byte[] sent = ParseCustomCommand(whole);
            if (bar >= 0) length = int.Parse(question.Substring(bar + 1), CultureInfo.InvariantCulture);
            if (icom)
            {
                // The echo of the question when the radio echoes, then FE FE E0 <radio>, the command, the value, FD.
                bool echo = IcomEchoesCommands(NormalizeRigType(RigTypeSoon())) != false;
                length += (echo ? sent.Length : 0) + sent.Length;
            }
            _setupReply = (command, answer) =>
            {
                if (command != null && !command.SequenceEqual(sent)) return;
                // Bare bytes do not say what they answer, so they are taken only when OmniRig does.
                string a = icom ? SetupAnswers.Icom(answer, sent)
                         : bar >= 0 ? (command != null && answer.Length == length ? BitConverter.ToString(answer).Replace("-", " ") : null)
                         : SetupAnswers.Yaesu(answer, plain.TrimEnd(';'), command != null);
                if (a != null) done.TrySetResult(a);
            };
            try
            {
                if (!SendToRig(Rig, whole, length, bar >= 0 ? "" : ";")) return null;
                var first = await Task.WhenAny(done.Task, Task.Delay(1500));
                return first == done.Task ? done.Task.Result : null;
            }
            finally { _setupReply = null; }
        }

        // ── THE S METER ON THE MAIN WINDOW (his request, 2026-12-25) ──
        //
        // OmniRig has no S meter of its own, so the radio is asked for it, about five times a second. No bar for a radio
        // that cannot tell it (SMeterRadio) or does not answer, nor in a contest: the RST boxes it stands under are not there.
        // It shows together with the main window (his request, 2026-12-25), before OmniRig has started and while the radio
        // is off: empty then. The radio chosen in OmniRig is read from OmniRig's own file until OmniRig itself is up.
        string _sMeterSilentRig;        // the radio that did not answer
        string _sMeterRigFromFile;

        // THE S METER DOUBLE-CLICKED (4X1BQ's idea, his rule, 2026-12-26): the strongest signal of this call goes into
        // RST S. Only then - a report he typed is never changed by itself. Not into an old QSO opened for editing: the
        // signal heard now is not that station's.
        void SMeter_ReportWanted()
        {
            if (state == State.Edit) return;
            string report = SMeter.Report(_rstDigits == 2);
            if (report != null) TB_RSTSent.Text = report;
        }

        string SMeterRig()
        {
            if (!Properties.Settings.Default.EnableOmniRigCAT) return null;
            string rig = null;
            try { if (Rig != null) rig = NormalizeRigType(RigTypeSoon()); }
            catch (Exception ex) { Log.Swallow(ex); }
            if (!string.IsNullOrEmpty(rig)) return rig;
            if (Hamlib.InUse) return NormalizeRigType(Hamlib.RadioName(Hamlib.Radio().Name));
            if (_sMeterRigFromFile == null) _sMeterRigFromFile = NormalizeRigType(ReadOmniRigRigTypeFromFile(Properties.Settings.Default.SelectedOmniRig2));
            return _sMeterRigFromFile;
        }

        SMeterRadio ShowSMeter()
        {
            if (SMeter == null) return null;
            string rig = Contests.ContestService.Active != null ? null : SMeterRig();
            SMeterRadio radio = rig == null ? null : SMeterRadio.For(rig);
            if (radio != null && radio.Icom && CwRadio.GetIcomCivAddress(rig) == null) radio = null;
            SMeter.Visibility = radio == null || rig == _sMeterSilentRig ? Visibility.Collapsed : Visibility.Visible;
            return radio;
        }

        async Task RunSMeter()
        {
            int missed = 0;
            while (!Dispatcher.HasShutdownStarted)
            {
                int wait = 1000;
                try
                {
                    SMeterRadio radio = ShowSMeter();
                    if (radio != null && WindowState != WindowState.Minimized)
                    {
                        wait = 150;
                        string rig = SMeterRig();
                        if (!IsCatLive()) { SMeter.Show(radio, -1); missed = 0; wait = 300; }
                        else if (CwDecodeWindow.KeyerTransmitting || CwDecodeWindow.RadioTransmitting) { SMeter.Transmitting(); SMeter.Show(radio, -1); }
                        // A question in the middle of a CW message competes with it. Nor while the radio's sound settings are read.
                        else if (DateTime.UtcNow - lastCwSendUtc < TimeSpan.FromSeconds(3)
                              || _txAudioChecking || _txAudioGate.CurrentCount == 0 || _pcSoundReply != null) { }
                        // The Radio Setup window reads the meter already: its number is used, and the radio is asked once.
                        else if (_radioSetupWindow != null && _radioSetupWindow.Model == RadioSetupModels.For(rig) && _radioSetupWindow.WindowState != WindowState.Minimized)
                            SMeter.Show(radio, _radioSetupLink.Connected && !_radioSetupLink.State.Transmitting ? _radioSetupLink.State.Meter : -1);
                        else
                        {
                            int? v = radio.ValueIn(await AskRadio(radio.Icom, radio.Ask, () => IsCatLive() && NormalizeRigType(RigTypeSoon()) == rig));
                            if (v.HasValue && (CwDecodeWindow.KeyerTransmitting || CwDecodeWindow.RadioTransmitting)) { missed = 0; SMeter.Transmitting(); SMeter.Show(radio, -1); }
                            else if (v.HasValue) { missed = 0; _sMeterSilentRig = null; SMeter.Show(radio, v.Value); }
                            else
                            {
                                // An unanswered question holds OmniRig up, so a silent radio is asked seldom, and its bar goes.
                                if (++missed >= 3) { _sMeterSilentRig = rig; SMeter.Show(radio, -1); }
                                wait = missed >= 3 ? 15000 : 1000;
                            }
                        }
                    }
                }
                catch (Exception ex) { Log.Swallow(ex); }
                await Task.Delay(wait);
            }
        }
    }
}
