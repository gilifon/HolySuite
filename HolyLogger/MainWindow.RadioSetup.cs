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

        // THE RADIO HOLYLOGGER WORKS WITH - the rig chosen in Options > General (his request, 2026-12-25).
        private void RadioSetupMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // The type is known from OmniRig even while the radio is off.
            string rig = Rig == null ? null : NormalizeRigType(Rig.RigType);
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
            var window = new RadioSetupWindow(link, () => StopTransmissionFromEsc()) { Owner = this };
            WindowBounds.Attach(window, "RadioSetup" + model.Key);
            window.Closed += (s, a) => { if (_radioSetupWindow == window) _radioSetupWindow = null; };
            _radioSetupWindow = window;
            window.Show();
            var running = link.Run();
        }

        // Why this radio cannot be reached now, or null.
        string SetupRadioProblem(SetupModel model)
        {
            if (!IsCatLive()) return "No radio. Is CAT on, and the radio switched on?";
            string rig = NormalizeRigType(Rig.RigType);
            if (RadioSetupModels.For(rig) != model) return "The radio is now the " + rig + ". Open Radio Setup again for it.";
            if (model.Icom && CwRadio.GetIcomCivAddress(rig) == null) return "The CI-V address of the " + model.Name + " was not found in OmniRig.";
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

        // Yaesu: the answer without its ";". Icom: the command and its value, "14 01 01 28". "?" when the radio
        // refused the question, null when it did not answer.
        async Task<string> AskSetupRadio(SetupModel model, string question)
        {
            if (SetupRadioProblem(model) != null) return null;
            var done = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            int bar = question.IndexOf('|'), length = 0;
            string plain = bar < 0 ? question : question.Substring(0, bar), whole = SetupCommand(model, plain);
            byte[] sent = ParseCustomCommand(whole);
            if (model.Icom)
            {
                // The echo of the question when the radio echoes, then FE FE E0 <radio>, the command, the value, FD.
                int value = int.Parse(question.Substring(bar + 1), CultureInfo.InvariantCulture);
                bool echo = IcomEchoesCommands(NormalizeRigType(Rig.RigType)) != false;
                length = (echo ? sent.Length : 0) + sent.Length + value;
            }
            _setupReply = (command, answer) =>
            {
                if (command != null && !command.SequenceEqual(sent)) return;
                string a = model.Icom ? SetupAnswers.Icom(answer, sent) : SetupAnswers.Yaesu(answer, plain.TrimEnd(';'), command != null);
                if (a != null) done.TrySetResult(a);
            };
            try
            {
                if (!SendToRig(Rig, whole, length, model.Icom ? "" : ";")) return null;
                var first = await Task.WhenAny(done.Task, Task.Delay(1500));
                return first == done.Task ? done.Task.Result : null;
            }
            finally { _setupReply = null; }
        }
    }
}
