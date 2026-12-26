using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace HolyLogger
{
    /// <summary>What the row needs from the program. All of it is called on the window's thread.</summary>
    internal sealed class RadioFinderHost
    {
        public Func<RadioFinder> Finder;
        public Func<List<CatPortInfo>> Ports;
        public Func<Tuple<string, int>> Now;              // OmniRig's port and speed: "COM9", 19200
        public Func<Task<string>> Free;                   // closes OmniRig. null: closed. "": he said no. Else why not
        public Func<FoundRadio, int, string> Save;        // port and speed into OmniRig. null: done
        public Func<Task> Start;                          // OmniRig again
        public Func<string, bool> AskAgain;               // the same with "Look again" and "Cancel"
        public Action<string> Tell;                       // a message he cannot miss: the line at the foot of the window he did (2026-12-26)
    }

    // THE CONNECTION, IN THE FREE SPACE UNDER THE SETUP PROFILE ROW (his request and drawing, 2026-12-25):
    // connected or not, the port and the speed, and "Find my radio". The search and its questions are in the same line.
    internal sealed class RadioConnectionRow : StackPanel
    {
        enum Step { Normal, Working, Searching, Found, Speeds, NotFound }

        static readonly Brush Green = Fixed("#2E9E3F"), Amber = Fixed("#F0A000"), Red = Fixed("#C62828");
        static Brush Fixed(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }

        static string Way { get { return Hamlib.InUse ? "Hamlib" : "OmniRig"; } }       // how the radio is reached

        readonly SetupModel _model;
        readonly RadioFinderHost _host;
        readonly Action<string> _say;
        readonly Ellipse _dot = new Ellipse { Width = 13, Height = 13, Margin = new Thickness(2, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock _text = new TextBlock { FontSize = 16, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        readonly TextBlock _place = new TextBlock { FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        readonly ComboBox _speeds = new ComboBox { Width = 100, Height = 34, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
        readonly Button _find, _keep, _change, _set, _again, _cancel;

        Step _step;
        bool _connected, _may, _closed;
        string _problem;
        RadioFinder _finder;
        FoundRadio _found;
        CancellationTokenSource _stop;

        public RadioConnectionRow(SetupModel model, RadioFinderHost host, Action<string> say)
        {
            _model = model; _host = host; _say = say;
            Orientation = Orientation.Horizontal; VerticalAlignment = VerticalAlignment.Center;
            _find = Make("Find my radio", Find, "Looks for the radio on every COM port, at every speed. Nothing is changed before you choose");
            _keep = Make("Keep", () => Use(_found.Speed), "Sets " + Way + " to the speed the radio has now");
            _change = Make("Change speed", ChooseSpeed, "Choose another speed");
            _set = Make(model.Icom ? "Set this speed" : "Set radio and " + Way, ChangeSpeed, model.Icom ? "Sets " + Way + " to this speed, after the radio has answered at it" : "Sets this speed in the radio and in " + Way);
            _again = Make("Try again", Search, "Search once more");
            _cancel = Make("Cancel", Cancel, "Leave everything as it was");
            foreach (UIElement e in new UIElement[] { _dot, _text, _place, _speeds, _find, _keep, _change, _set, _again, _cancel }) Children.Add(e);
            ShowPlace();
            Show(Step.Normal);
        }

        static Button Make(string text, Action click, string tip)
        {
            var b = new Button { Content = text, FontSize = 16, Height = 34, MinWidth = 80, Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(2, 0, 2, 0), ToolTip = tip };
            b.Click += (s, e) => click();
            return b;
        }

        /// <summary>The search has the port, and OmniRig is closed.</summary>
        public bool Busy { get { return _step != Step.Normal; } }

        /// <summary>From the window, at every turn of the radio. may: nothing is on its way, on the air or to the radio.</summary>
        public void ShowLink(bool connected, string problem, bool may)
        {
            if (connected != _connected) ShowPlace();
            _connected = connected; _problem = problem; _may = may;
            if (_step == Step.Normal) Show(_step);
            // OmniRig is never closed while the radio transmits or is being set.
            foreach (var b in new[] { _find, _keep, _change, _set, _again }) b.IsEnabled = _may;
        }

        void ShowPlace()
        {
            var now = _host.Now();
            _place.Text = now == null || now.Item1 == null ? "" : now.Item1 + (now.Item2 > 0 ? "   " + now.Item2 : "");
        }

        void Show(Step step, string text = null)
        {
            _step = step;
            _dot.Fill = step == Step.Normal ? (_connected ? Green : Red) : step == Step.Found || step == Step.Speeds ? Green : step == Step.NotFound ? Red : Amber;
            _text.Text = text ?? (step == Step.Normal ? (_connected ? "Connected" : _problem ?? "Not connected")
                       : step == Step.Found ? _model.Name + " found on " + _found.Port.Name + " at " + _found.Speed
                       : step == Step.Speeds ? "New speed" : _text.Text);
            Action<UIElement, bool> see = (e, on) => e.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            see(_place, step == Step.Normal || step == Step.Searching);
            see(_find, step == Step.Normal);
            see(_keep, step == Step.Found); see(_change, step == Step.Found);
            see(_speeds, step == Step.Speeds); see(_set, step == Step.Speeds);
            see(_again, step == Step.NotFound);
            see(_cancel, step != Step.Normal && step != Step.Working);
            if (step == Step.Found) _keep.Content = "Keep " + _found.Speed;
            if (step == Step.Speeds)
            {
                _speeds.Items.Clear();
                foreach (int s in _found.Speeds.Where(s => s != _found.Speed).OrderByDescending(s => s)) _speeds.Items.Add(s);
                _speeds.SelectedItem = _speeds.Items.Cast<int>().Where(s => s <= 38400).DefaultIfEmpty((int)_speeds.Items[0]).First();
            }
        }

        // OMNIRIG IS LEFT ALONE WHILE THE RADIO IS CONNECTED (his request, 2026-12-26): its port and speed are known then. Other
        // programs lose the radio when OmniRig closes - his SmartKnob did - and the next start of CAT is slow.
        void Find()
        {
            try
            {
                var now = _host.Now();
                _finder = _host.Finder();
                var radio = _connected && now != null ? _finder.AsConnected(_host.Ports(), now.Item1, now.Item2) : null;
                if (radio == null) { Search(); return; }
                _say("");
                _found = radio;
                Show(Step.Found);
            }
            catch (Exception ex) { Log.Swallow(ex); Search(); }
        }

        async void Search()
        {
            try
            {
                _say("");
                Show(Step.Working, "Closing " + Way + "...");
                string why = await _host.Free();
                if (why != null) { await Back(); if (why != "" && !_closed) _host.Tell(why); return; }
                if (_closed) { await Back(); return; }

                var ports = _host.Ports();
                var now = _host.Now();
                _finder = _host.Finder();
                _place.Text = "";
                Show(Step.Searching, "Looking for the " + _model.Name + "...");
                _stop = new CancellationTokenSource();
                var cancel = _stop.Token;
                Action<string, int> trying = (port, speed) => Dispatcher.BeginInvoke(new Action(() => { if (_step == Step.Searching) _place.Text = port + "   " + speed; }));
                var found = await Task.Run(() =>
                {
                    var r = _finder.Find(ports, now == null ? 0 : now.Item2, trying, cancel);
                    if (r != null && r.Other == null) _finder.AskSpeeds(r, trying, cancel);
                    return r;
                });
                // The port is free again: OmniRig comes back at once, not only when he has chosen (he saw it stay closed, 2026-12-26).
                if (cancel.IsCancellationRequested) { await Back(); return; }
                await StartOmniRig();
                if (_closed) { Show(Step.Normal); return; }
                if (found != null && found.Other == null) { _found = found; Show(Step.Found); return; }

                Show(Step.NotFound, "The " + _model.Name + " was not found");
                if (found != null && _model.Icom)
                    _host.Tell("An Icom radio answers on " + found.Port.Name + ", with the CI-V " + found.Other + ". If it is your " + _model.Name + ", set its CI-V address to " + _finder.Address + ": on the radio MENU, SET, Connectors, CI-V.");
                else if (found != null) _host.Tell("Another Yaesu radio answers on " + found.Port.Name + ". Is the right radio chosen in " + Way + "?");
                else if (ports.Count == 0) _host.Tell("This computer has no COM port. Connect the radio's USB cable. The radio may need its USB driver, from the maker's web site.");
                else _host.Tell("The " + _model.Name + " was not found.\n\nIs the radio on, and its USB cable connected?" + (_finder.Busy.Count > 0 ? "\n\nUsed by another program, so not asked: " + string.Join(", ", _finder.Busy) + "." : ""));
            }
            catch (Exception ex) { await Failed(ex); }
        }

        void ChooseSpeed()
        {
            _say("");
            if (_found.Speeds.Length > 1) { Show(Step.Speeds); return; }
            // Said at once, not after a try that cannot succeed (his request, 2026-12-26).
            if (_host.AskAgain(OnTheRadio("the speed you want"))) Search();
        }

        // The names are Icom's own, from the menu of the IC-7610 and the IC-7300.
        static string OnTheRadio(string speed)
        {
            return "The speed of an Icom can be changed only on the radio itself:\n\n"
                 + "1. On the radio press MENU, then touch SET, Connectors, CI-V.\n"
                 + "2. CI-V USB Port must be: Unlink from [REMOTE].\n"
                 + "3. Set CI-V USB Baud Rate to Auto, or to " + speed + ".\n"
                 + "4. Then press Look again here.";
        }

        async void ChangeSpeed()
        {
            try
            {
                if (!(_speeds.SelectedItem is int)) return;
                int speed = (int)_speeds.SelectedItem;
                _say("");
                Show(Step.Working, "Changing to " + speed + "...");
                string why = await _host.Free();
                if (why != null) { await StartOmniRig(); if (_closed) return; Show(Step.Found); if (why != "") _host.Tell(why); return; }
                var result = await Task.Run(() => _finder.Change(_found, speed));
                if (result == SpeedChange.Done) { _found.Speed = speed; await Save(speed); return; }
                await StartOmniRig();
                if (_closed) { Show(Step.Normal); return; }
                if (result == SpeedChange.Stayed)
                {
                    Show(Step.Found, "The " + _model.Name + " stayed at " + _found.Speed);
                    string stayed = "The radio stayed at " + _found.Speed + ".\n\n";
                    if (!_model.Icom) _host.Tell(stayed + "You can keep " + _found.Speed + ".");
                    else if (_host.AskAgain(stayed + OnTheRadio(speed.ToString()))) Search();
                }
                else
                {
                    Show(Step.NotFound, "The " + _model.Name + " does not answer now");
                    _host.Tell("The radio does not answer now.\n\nSwitch the radio off and on, then press Try again.");
                }
            }
            catch (Exception ex) { await Failed(ex); }
        }

        async void Use(int speed)
        {
            try { await Save(speed); }
            catch (Exception ex) { await Failed(ex); }
        }

        async Task Save(int speed)
        {
            // Kept as it is in OmniRig already: nothing to write, so OmniRig is left alone.
            var now = _host.Now();
            if (_connected && now != null && now.Item1 == _found.Port.Name && now.Item2 == speed)
            {
                await Back();
                if (!_closed) _say(Way + " has this speed already: " + now.Item1 + ", " + speed + ".");
                return;
            }
            Show(Step.Working, "Setting " + Way + "...");
            // OmniRig reads its settings only when it starts.
            string why = await _host.Free();
            if (why == null) why = _host.Save(_found, speed);
            if (why != null && !_closed) { await StartOmniRig(); Show(Step.Found); if (why != "") _host.Tell(why); return; }
            string port = _found.Port.Name;
            await Back();
            if (!_closed) _say(Way + " is set: " + port + ", " + speed + ".");
        }

        // OmniRig again, and the row as it always is.
        async Task Back()
        {
            await StartOmniRig();
            ShowPlace();
            Show(Step.Normal);
        }

        async Task StartOmniRig()
        {
            Show(Step.Working, "Starting " + Way + "...");
            await _host.Start();
        }

        async void Cancel()
        {
            try
            {
                if (_step == Step.Searching) { _stop.Cancel(); Show(Step.Working, "Stopping..."); return; }
                _say("");
                await Back();
            }
            catch (Exception ex) { await Failed(ex); }
        }

        async Task Failed(Exception ex)
        {
            Log.Warn("Find my radio: " + ex);
            try { await Back(); }
            catch (Exception again) { Log.Swallow(again); Show(Step.Normal); }
            if (!_closed) _host.Tell("It did not work: " + ex.Message);
        }

        /// <summary>The window was closed. OmniRig comes back, whatever step this was at.</summary>
        public void Close()
        {
            _closed = true;
            if (_step == Step.Searching || _step == Step.Found || _step == Step.Speeds || _step == Step.NotFound) Cancel();
        }
    }
}
