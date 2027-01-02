using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace HolyLogger
{
    // Hamlib as the way to the radio: starting and ending its link, what Options > General shows about the connection, and
    // Find my radio on that page - for Hamlib and for Omni-Rig alike. The link: HamlibRig.cs. What is remembered: HamlibRadio.cs.
    public partial class MainWindow
    {
        Task _hamlibEnding = Task.CompletedTask;        // its COM port is free when this is done
        bool _findingRadio;

        async Task StartHamlibAsync()
        {
            await _hamlibEnding;
            if (_findingRadio || OmniRigEngine != null || _isShutdownCleanupDone
                || !Hamlib.InUse || !Properties.Settings.Default.EnableOmniRigCAT) return;
            var setup = Hamlib.Radio();
            if (!setup.Ready) { SelectRig(); UpdateStatus(); return; }
            var engine = new HamlibEngine(setup, a => Dispatcher.BeginInvoke(a));
            OmniRigEngine = engine;
            SubscribeToEvents();
            SelectRig();
            engine.Start();
            ShowRigParams();
        }

        // Ending it can take a second, so the window does not wait. From StopOmniRig, with the events already let go.
        void EndHamlib()
        {
            var engine = (HamlibEngine)OmniRigEngine;
            Rig = null;
            OmniRigEngine = null;
            _hamlibEnding = Task.Run(() => engine.Dispose());
            UpdateStatus();
        }

        // Omni-Rig is running and Hamlib was chosen, or the other way, or another radio of Hamlib's, or its settings changed.
        void StopWrongEngine()
        {
            if (OmniRigEngine == null) return;
            var hamlib = OmniRigEngine as HamlibEngine;
            bool right = hamlib == null ? !Hamlib.InUse : Hamlib.InUse && hamlib.Link.Setup.Write() == Hamlib.Radio().Write();
            if (!right) StopOmniRig();
        }

        // Tools > Open OmniRig is Open Hamlib while Hamlib is in use.
        void ShowCatMenu()
        {
            if (OpenOmniRigMenuItem == null) return;
            bool hamlib = Hamlib.InUse;
            OpenOmniRigMenuItem.Header = hamlib ? "Open Hamlib" : "Open OmniRig";
            OpenOmniRigMenuItem.ToolTip = hamlib ? "The COM port and speed of your radio" : "Open OmniRig's own settings window, to pick the radio and its COM port";
            var icon = OpenOmniRigMenuItem.Icon as UIElement;
            if (icon != null) icon.Visibility = hamlib ? Visibility.Hidden : Visibility.Visible;
        }

        // ── the connection, for Options > General ──

        /// <summary>The page turns a spinner beside this one.</summary>
        internal const string ConnectingText = "Connecting to Hamlib...";

        /// <summary>In plain words. good: true connected, false not, null: nothing to be connected.</summary>
        internal string ConnectionText(out bool? good)
        {
            good = null;
            if (!Properties.Settings.Default.EnableOmniRigCAT) return "CAT is off.";
            good = false;
            Func<string, int, string> connected = (port, speed) => "Connected: " + port + (speed > 0 ? ", speed " + speed : "");
            if (Hamlib.InUse)
            {
                var setup = Hamlib.Radio();
                if (!setup.Chosen) return "Choose your radio.";
                if (!setup.Ready) return "Not connected. Click Find my radio.";
                var engine = OmniRigEngine as HamlibEngine;
                // Gray while it is only waiting: red is for a radio that does not answer (his screenshot, 2027-01-02).
                if (engine == null) { if (_hamlibTest != "Not connected.") good = null; return _hamlibTest ?? ConnectingText; }
                if (engine.Link.Online) { good = true; return connected(setup.Port, setup.Speed); }
                if (engine.Link.Connecting) { good = null; return ConnectingText; }
                return HamlibLink.TroubleText(engine.Link.Trouble, setup, engine.Link.NeverAnswered);
            }
            if (OmniRigEngine == null || Rig == null || OmniRigEngine is HamlibEngine) return _omniRigStarting != null ? "Starting OmniRig..." : "Not connected.";
            if (Rig.Status == OmniRig.RigStatusX.ST_ONLINE)
            {
                string port; int speed; bool rts;
                OmniRigFile.Place(OmniRigFile.DefaultPath, Properties.Settings.Default.SelectedOmniRig2, out port, out speed, out rts);
                good = true;
                return port == null ? "Connected." : connected(port, speed);
            }
            return "Not connected: " + Rig.StatusStr;
        }

        /// <summary>He chose Hamlib and agreed: OmniRig is let go of and closed, and the radio's COM port is free. False: it could not be closed.</summary>
        internal async Task<bool> CloseOmniRigAsync()
        {
            if (_omniRigStarting != null) await _omniRigStarting;
            if (OmniRigEngine != null && !(OmniRigEngine is HamlibEngine)) StopOmniRig();
            return await Task.Run(() => { OmniRigStart.CloseRunning(); return !OmniRigStart.Look().Running; });
        }

        // ── OPEN HAMLIB ──

        // What Options > General says while the Test of this window has taken the radio from the link. Null: nothing to say.
        string _hamlibTest;

        internal async void OpenHamlibSettings()
        {
            try
            {
                int number = Hamlib.Selected;
                var setup = Hamlib.Radio(number);
                if (!setup.Chosen)
                {
                    HolyMessageBox.ShowWarning("Choose your radio first, in Tools > Options > General.", "Hamlib", ActiveOwner());
                    return;
                }
                var info = await Task.Run(() => Hamlib.Info(setup.Model));
                if (info == null) { HolyMessageBox.ShowWarning(HamlibMissing, "Hamlib", ActiveOwner()); return; }

                var engine = OmniRigEngine as HamlibEngine;
                var window = new HamlibSettingsWindow(number, setup, info, engine != null ? engine.Link.SharedPort : 0, TestHamlibAsync) { Owner = ActiveOwner() };
                WindowBounds.Attach(window, "HamlibSettings");
                try { if (window.ShowDialog() == true) Hamlib.Save(number, window.Setup); }
                finally { _hamlibTest = null; }
                StopWrongEngine();
                if (Properties.Settings.Default.EnableOmniRigCAT) await StartOmniRigAsync();    // Test may have ended the link
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        const string HamlibMissing = "Hamlib did not start. An antivirus program may block it, or its folder is missing.\n\nInstall HolyLogger again.";

        /// <summary>One question to the radio with these settings. good: it answered.</summary>
        async Task<Tuple<bool, string>> TestHamlibAsync(HamlibRadioSetup setup, HamlibModelInfo info)
        {
            _hamlibTest = "Testing...";
            Tuple<bool, string> answer = null;
            try { answer = await AskWithHamlibAsync(setup, info); }
            finally { if (_hamlibTest != null) _hamlibTest = answer != null && answer.Item1 ? "Click OK to connect." : "Not connected."; }
            // The settings in use were tested and are right: connected again at once, not only when the window closes.
            if (answer.Item1 && setup.Write() == Hamlib.Radio().Write() && Properties.Settings.Default.EnableOmniRigCAT) await StartOmniRigAsync();
            return answer;
        }

        async Task<Tuple<bool, string>> AskWithHamlibAsync(HamlibRadioSetup setup, HamlibModelInfo info)
        {
            if (OmniRigEngine is HamlibEngine) StopOmniRig();       // it holds the port
            await _hamlibEnding;
            string why = await Task.Run(() => HamlibLink.PlaceTrouble(setup));
            if (why != null && !setup.IsAnotherProgram && OmniRigStart.Look().Running)
            {
                string held = await FreeCatPort();
                if (held == null) why = await Task.Run(() => HamlibLink.PortTrouble(setup.Port));
                else if (held != "") why = held;
            }
            if (why != null) return Tuple.Create(false, why);
            long hz = await Task.Run(() => Hamlib.AskOnce(setup, info, 15000, null));
            return hz > 0 ? Tuple.Create(true, "The radio answers: " + (hz / 1000000.0).ToString("0.000000", System.Globalization.CultureInfo.InvariantCulture) + " MHz")
                          : Tuple.Create(false, setup.SilentText);
        }

        // ── FIND MY RADIO, on Options > General ──
        //
        // One press: it looks, saves the port and speed the radio was found at, and connects. The radio itself is not changed.
        // (Radio Setup has its own row, where a new speed can be chosen too.)

        /// <summary>Omni-Rig: only for the radios the search knows how to ask. Hamlib: every radio on a cable.</summary>
        internal static bool CanFindRadio()
        {
            if (Hamlib.InUse) return !Hamlib.Radio().IsAnotherProgram;      // it has an address, not a COM port to look for
            return RadioSetupModels.For(ReadOmniRigRigTypeFromFile(Properties.Settings.Default.SelectedOmniRig2) ?? "") != null;
        }

        /// <summary>Null: found and connecting, or cancelled. Else what to tell him.</summary>
        internal async Task<string> FindMyRadioAsync(Action<string> say, CancellationToken cancel)
        {
            if (_findingRadio) return null;
            if (IsCatLive()) { bool? good; return "Your radio is connected already.\n\n" + ConnectionText(out good); }
            _findingRadio = true;
            string tell;
            try { tell = Hamlib.InUse ? await FindWithHamlib(say, cancel) : await FindWithOmniRig(say, cancel); }
            catch (Exception ex) { Log.Warn("Find my radio: " + ex); tell = "It did not work: " + ex.Message; }
            finally { _findingRadio = false; }
            try
            {
                if (Properties.Settings.Default.EnableOmniRigCAT) await StartOmniRigAsync();
                UpdateStatus();
            }
            catch (Exception ex) { Log.Swallow(ex); }
            return cancel.IsCancellationRequested ? null : tell;
        }

        // Not "Closing OmniRig...": the question whether to close it may stand in front of this text (his picture, 2027-01-02).
        // After Cancel the page shows the connection again, as before.
        const string FindingText = "Finding my radio...";

        async Task<string> FindWithOmniRig(Action<string> say, CancellationToken cancel)
        {
            bool rig2 = Properties.Settings.Default.SelectedOmniRig2;
            string rig = NormalizeRigType(ReadOmniRigRigTypeFromFile(rig2));
            var model = RadioSetupModels.For(rig);
            if (model == null) return "Find my radio does not know this radio. Click Open OmniRig and choose the COM port and speed there.";
            var host = FinderHost(model, rig);
            say(FindingText);
            string why = await host.Free();
            if (why != null) return why == "" ? null : why;
            var ports = host.Ports();
            var now = host.Now();
            var finder = host.Finder();
            var found = await Task.Run(() => finder.Find(ports, now == null ? 0 : now.Item2, (p, s) => say("Looking: " + p + ", speed " + s), cancel));
            if (cancel.IsCancellationRequested) return null;
            if (found == null || found.Other != null) return NotFoundText(model.Name, model.Icom, found, ports.Count, finder.Busy);
            why = host.Save(found, found.Speed);
            if (why == null) TurnCatOn();
            return why;
        }

        async Task<string> FindWithHamlib(Action<string> say, CancellationToken cancel)
        {
            int number = Hamlib.Selected;
            var setup = Hamlib.Radio(number);
            if (!setup.Chosen) return "Choose your radio in the list first. Then click Find my radio.";
            // OmniRig can go on running with Hamlib chosen, and it holds the radio's port: his IC-7610 was "not found", 2026-12-26.
            say(FindingText);
            string held = await FreeCatPort();
            if (held != null) return held == "" ? null : held;
            await _hamlibEnding;
            say("Looking on every COM port...");
            var info = await Task.Run(() => Hamlib.Info(setup.Model));
            if (info == null) return HamlibMissing;
            if (!info.ComPort) return "The " + setup.Name + " is not connected by a COM port. Click Open Hamlib and type its address there.";

            var st = Properties.Settings.Default;
            var ports = RadioFinder.Order(System.IO.Ports.SerialPort.GetPortNames(), OptionsUserControls.GeneralSettingsControl.FriendlyPortNames(),
                                          setup.Port, false, null, st.RotatorEnabled ? st.RotatorPort : null);
            // A question on a keying cable's port could key the radio.
            ports.RemoveAll(p => string.Equals(p.Name, st.CwKeyPort, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(p.Name, st.RttyKeyPort, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(p.Name, AudioMessages.Settings.PttPort, StringComparison.OrdinalIgnoreCase));
            var finder = new HamlibFinder(setup, info);
            var found = await Task.Run(() => finder.Find(ports, (p, s) => say("Looking: " + p + ", speed " + s), cancel));
            if (cancel.IsCancellationRequested) return null;
            if (found == null || found.Other != null) return NotFoundText(setup.Name, info.Icom, found, ports.Count, finder.Busy);
            setup.Port = found.Port.Name;
            setup.Speed = found.Speed;
            Hamlib.Save(number, setup);
            TurnCatOn();
            return null;
        }

        // He asked for the radio, so it is connected too.
        static void TurnCatOn()
        {
            if (!Properties.Settings.Default.EnableOmniRigCAT) Properties.Settings.Default.EnableOmniRigCAT = true;
        }

        internal static string NotFoundText(string name, bool icom, FoundRadio other, int ports, List<string> busy)
        {
            if (other != null && icom)
                return "An Icom radio answers on " + other.Port.Name + ", with the CI-V " + other.Other + ". If it is your " + name + ", its address was changed: "
                     + (Hamlib.InUse ? "click Open Hamlib and type that address." : "set its CI-V address in OmniRig's own file.");
            if (other != null) return "Another radio answers on " + other.Port.Name + ". Did you choose the right radio?";
            if (ports == 0) return "This computer has no COM port for the radio.\n\nConnect the radio's USB cable. The radio may need its USB driver, from the maker's web page.";
            return "The " + name + " was not found.\n\nIs the radio on, and its USB cable connected?"
                 + (busy.Count > 0 ? "\n\nUsed by another program: " + string.Join(", ", busy.Distinct()) + ". Close that program and try again." : "");
        }
    }
}
