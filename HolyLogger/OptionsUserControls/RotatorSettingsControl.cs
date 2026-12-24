using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HolyLogger.OptionsUserControls
{
    // TOOLS > OPTIONS > ANTENNA ROTATOR. The settings; RotatorLink does the reading and the turning.
    //
    // His decision, 2026-12-21: first the settings page, the turning comes later. The way to the
    // rotator is Hamlib (his friend's advice, checked in Hamlib's own rotctld manual, 4.7.2):
    // HolyLogger ships Hamlib's Windows files in its Hamlib folder and will start rotctld itself
    // ("rotctld -m <model> -r <port> -s <speed>", listening on TCP 4533), or - for an operator who
    // already runs Hamlib for another program - connects to his copy instead, so two programs never
    // fight over one COM port.
    //
    // NOTHING ABOUT THE ROTATORS IS TYPED IN HERE. The list of rotators is Hamlib's own
    // ("rotctld -l"), and whether a rotator hangs on a COM port or on the network, and its usual
    // speed, are Hamlib's own answer for that model ("rotctl -m <model> -L": a cable rotator lists
    // serial_speed, a network one does not). A newer Hamlib brings its new rotators with it.
    public class RotatorSettingsControl : UserControl
    {
        // Model 1 is Hamlib's pretend rotator - its place in the list is taken by HolyLogger's own virtual one -
        // and model 2 is "talk to a rotctld that already runs", the second choice on this page.
        private const int DummyModel = RotatorLink.VirtualModel;
        private const int NetRotctlModel = 2;

        private static readonly int[] Speeds = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200 };

        private class RotatorModel
        {
            public int Number;
            public string Maker;
            public string Name;
            public override string ToString() { return Maker + "  " + Name; }
        }

        private class ModelInfo
        {
            public bool UsesCable;
            public int DefaultSpeed;
        }

        private static List<RotatorModel> _models;                   // read once per run
        private static readonly Dictionary<int, ModelInfo> _info = new Dictionary<int, ModelInfo>();

        private readonly CheckBox _useRotator;
        private readonly StackPanel _body;
        private readonly CheckBox _shared;
        private readonly StackPanel _ownPanel;
        private readonly StackPanel _runningPanel;
        private readonly ComboBox _model;
        private readonly TextBlock _modelNote;
        private readonly TextBlock _choose;
        private readonly StackPanel _modelRow;
        private readonly StackPanel _cableRow;
        private readonly ComboBox _comPort;
        private readonly ComboBox _speed;
        private readonly StackPanel _networkRow;
        private readonly TextBox _networkAddress;
        private readonly TextBox _hamlibAddress;
        private readonly TextBox _hamlibPort;
        private readonly CheckBox _turnOnCall;
        private readonly TextBox _limit;
        private readonly StackPanel _limitPanel;
        internal FrameworkElement[] WizLimit => new FrameworkElement[] { _limitPanel };

        private bool _loading;

        // What the Setup Wizard's "Antenna Rotator" step lights up, part by part.
        internal FrameworkElement[] WizUse => new FrameworkElement[] { _useRotator };
        internal FrameworkElement[] WizShared => new FrameworkElement[] { _shared, _found, _runningPanel };
        internal FrameworkElement[] WizOwn => new FrameworkElement[] { _ownPanel };
        internal FrameworkElement[] WizTurn => new FrameworkElement[] { _turnOnCall, _gapPanel };
        internal FrameworkElement[] WizHowTo => new FrameworkElement[] { _howTo };
        internal FrameworkElement[] WizAsk => new FrameworkElement[] { (FrameworkElement)_ask.Parent };
        private readonly TextBox _ask;
        private readonly TextBox _gap;
        private readonly StackPanel _gapPanel;
        private readonly TextBlock _howTo;
        private readonly TextBlock _status;
        private readonly Border _statusBox;
        private readonly Button _test;
        private int _testNumber;
        internal FrameworkElement[] WizTest => new FrameworkElement[] { _test, _statusBox };
        private readonly Border _found;
        private bool _looking;

        // The operator took the tick off here: his choice, not changed again while this page lives.
        private bool _wantsOwn;

        // CONNECTED BY ITSELF. It was a yellow box with a "Use it" button: "why should I press it, why
        // wouldn't HolyLogger select it automatically?" (2026-12-23). So: a rotator is wanted, the one set
        // here does not work (or none is chosen), and another program's Hamlib gives a direction - then
        // that one is used. A rotator that works here is never left for it.
        // In the background: listing the programs that run can take a moment.
        private void LookForTheOtherProgram()
        {
            if (_looking || _wantsOwn || _useRotator.IsChecked != true || _shared.IsChecked == true) return;
            _looking = true;
            Task.Run(() =>
            {
                bool answers = RotatorLink.OtherHamlibAnswers();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _looking = false;
                    if (!answers || _wantsOwn || _useRotator.IsChecked != true || _shared.IsChecked == true) return;
                    bool ownWorks = !RotatorLink.Failed && RotatorLink.Azimuth.HasValue;
                    if (ownWorks || !(RotatorLink.Failed || _model.SelectedItem == null)) return;   // or still trying
                    UseTheOtherProgram();
                }));
            });
        }

        private void UseTheOtherProgram()
        {
            _shared.IsChecked = true;
            _hamlibAddress.Text = "127.0.0.1";
            _hamlibPort.Text = RotatorLink.UsualPort.ToString();
            Save();
            UpdateEnabled();
            _testNumber = RotatorLink.TestNow();
            ShowStatus();
        }

        private void ShowStatus()
        {
            bool testing = RotatorLink.TestsDone < _testNumber;
            string text = _useRotator.IsChecked != true ? "" : testing ? "Testing... This can take up to 25 seconds." : RotatorLink.Status;
            bool failed = !testing && RotatorLink.Failed, works = !testing && !failed && RotatorLink.Azimuth.HasValue;
            // Connected through the other program: said, with the reason and the way out. The boxes for the
            // expert are then not needed; they come back when it does not answer.
            bool shared = _useRotator.IsChecked == true && _shared.IsChecked == true;
            _found.Visibility = shared && works ? Visibility.Visible : Visibility.Collapsed;
            if (!testing) _runningPanel.Visibility = shared && !works ? Visibility.Visible : Visibility.Collapsed;
            _status.Text = (works ? "\u2714  " : failed ? "\u2716  " : "") + text;
            Color back = works ? Color.FromRgb(0xDD, 0xF3, 0xDD) : failed ? Color.FromRgb(0xFB, 0xDF, 0xDC) : Color.FromRgb(0xEE, 0xEE, 0xEE);
            Color edge = works ? Color.FromRgb(0x3A, 0x9A, 0x3A) : failed ? Color.FromRgb(0xC6, 0x40, 0x36) : Color.FromRgb(0xAA, 0xAA, 0xAA);
            _statusBox.Background = new SolidColorBrush(back);
            _statusBox.BorderBrush = new SolidColorBrush(edge);
            _statusBox.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _test.IsEnabled = !testing;
        }

        public RotatorSettingsControl()
        {
            Width = 700;
            FontSize = 16;

            var root = new StackPanel();
            Content = root;

            root.Children.Add(new TextBlock
            {
                Text = "Antenna Rotator",
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 2, 0, 2),
            });
            root.Children.Add(Note("HolyLogger can turn your antenna to the station you work. "
                + "Tell it here which rotator you have and how it is connected."));

            _useRotator = new CheckBox { Content = "I have an antenna rotator", Margin = new Thickness(0, 4, 0, 10) };
            root.Children.Add(_useRotator);

            // TWO QUESTIONS, TWO FRAMES (his request, 2026-12-24): can HolyLogger talk to the controller - and,
            // once it can, how the antenna is to be turned.
            _body = new StackPanel();
            root.Children.Add(_body);
            var connection = Frame("Connection to the rotator");
            var azimuth = Frame("Azimuth");

            // ---- FOR THE FEW: a rotctld that already runs for another program ----
            //
            // ONE TICK, ABOVE THE ROTATOR. An ordinary user never meets the word Hamlib: it is said only
            // after the tick, to somebody who knows it (2026-12-23). The tick used to be last on the page
            // and hid the rotator, its port and its speed - so nobody saw that there are rotators to choose
            // from. Now they always stay in sight and are only gray while the tick is on (his request).
            _shared = new CheckBox
            {
                Content = "Another program already controls my rotator",
                Margin = new Thickness(0, 0, 0, 8),
            };
            _runningPanel = new StackPanel { Margin = new Thickness(24, 0, 0, 6) };
            _hamlibAddress = new TextBox { Width = 240 };
            _hamlibPort = new TextBox { Width = 80 };
            _runningPanel.Children.Add(Note("For users of Hamlib (rotctld). The other program must already be running."));
            _runningPanel.Children.Add(Row("Computer", _hamlibAddress));
            _runningPanel.Children.Add(Row("Port", _hamlibPort));
            _runningPanel.Children.Add(Note("This computer is 127.0.0.1. The usual port is 4533."));
            connection.Children.Add(_shared);
            _found = new Border
            {
                Child = new TextBlock
                {
                    Text = "HolyLogger uses the rotator program that already runs on this computer. This is the best way, "
                         + "because two programs cannot share one rotator cable. You have nothing more to do.",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = Brushes.Black,
                },
                Background = new SolidColorBrush(Color.FromRgb(0xE6, 0xF0, 0xFB)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0xA7, 0xD9)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 8),
                Margin = new Thickness(0, 0, 10, 8),
                Visibility = Visibility.Collapsed,
            };
            connection.Children.Add(_found);
            connection.Children.Add(_runningPanel);

            // ---- the rotator ----
            _ownPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            connection.Children.Add(_ownPanel);

            _model = new ComboBox { Width = 380, IsEditable = false };
            _choose = Note("");
            _choose.Margin = new Thickness(0, 0, 10, 8);
            _ownPanel.Children.Add(_choose);
            _modelRow = Row("Rotator", _model);
            _ownPanel.Children.Add(_modelRow);
            _modelNote = Note("");
            _modelNote.Margin = new Thickness(0, 0, 0, 6);
            _ownPanel.Children.Add(_modelNote);

            _comPort = new ComboBox { Width = 120 };
            _speed = new ComboBox { Width = 120 };
            _cableRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _cableRow.Children.Add(Label("Port"));
            _cableRow.Children.Add(_comPort);
            _cableRow.Children.Add(new TextBlock { Text = "Speed", Margin = new Thickness(24, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            _cableRow.Children.Add(_speed);
            _ownPanel.Children.Add(_cableRow);

            _networkAddress = new TextBox { Width = 240 };
            _networkRow = Row("Address", _networkAddress);
            _networkRow.Children.Add(new TextBlock { Text = "computer:port", Opacity = 0.7, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            _ownPanel.Children.Add(_networkRow);

            // ---- how often the rotator is asked (his request, 2026-12-24) ----
            _ask = new TextBox { Width = 60, MaxLength = 1 };
            var askRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            askRow.Children.Add(new TextBlock { Text = "Read the antenna direction every", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            askRow.Children.Add(_ask);
            askRow.Children.Add(new TextBlock { Text = "seconds", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            connection.Children.Add(askRow);
            connection.Children.Add(Note("From " + RotatorLink.FastestAsk + " to " + RotatorLink.SlowestAsk + ". " + RotatorLink.FastestAsk
                + " is good for most rotators. Write more only if yours does not answer well."));

            // ---- DOES IT WORK? (his request, 2026-12-23) ----
            // The button connects afresh and asks the rotator where it looks. Green: it answered. Red: it did
            // not, and what to do. The box stays and follows the antenna, tested or not.
            _test = new Button { Content = "Test the connection", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 8) };
            _test.Click += (s, e) => { Save(); _testNumber = RotatorLink.TestNow(); ShowStatus(); };
            connection.Children.Add(_test);
            _status = new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Brushes.Black };
            _statusBox = new Border { Child = _status, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 10, 10) };
            connection.Children.Add(_statusBox);
            var look = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            int ticks = 0;
            look.Tick += (s, e) => { ShowStatus(); if (++ticks % 5 == 0) LookForTheOtherProgram(); };
            IsVisibleChanged += (s, e) => { if (IsVisible) { ShowStatus(); LookForTheOtherProgram(); look.Start(); } else look.Stop(); };

            // ---- where the antenna must stop ----
            _limit = new TextBox { Width = 60, MaxLength = 4 };
            var limitRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 4) };
            limitRow.Children.Add(new TextBlock { Text = "Limited azimuth", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            limitRow.Children.Add(_limit);
            limitRow.Children.Add(new TextBlock { Text = "degrees", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            _limitPanel = new StackPanel();
            _limitPanel.Children.Add(limitRow);
            _limitPanel.Children.Add(Note("The antenna never passes this direction, from either side, so the cables are safe. "
                + "If north is the middle of your rotator's turn, write 180. If south is the middle, write 0."));
            azimuth.Children.Add(_limitPanel);

            // ---- what the antenna does ----
            _turnOnCall = new CheckBox
            {
                Content = "Auto turn: turn the antenna to the station when I type its callsign",
                Margin = new Thickness(0, 6, 0, 6),
            };
            azimuth.Children.Add(_turnOnCall);
            _gap = new TextBox { Width = 60, MaxLength = 3 };
            var gapRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            gapRow.Children.Add(new TextBlock { Text = "Do not turn if the difference is less than", Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            gapRow.Children.Add(_gap);
            gapRow.Children.Add(new TextBlock { Text = "degrees", Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            _gapPanel = new StackPanel { Margin = new Thickness(24, 0, 0, 6) };
            _gapPanel.Children.Add(gapRow);
            _gapPanel.Children.Add(Note("The difference is between the station's direction and where your antenna looks now."));
            azimuth.Children.Add(_gapPanel);

            _howTo = Note("On the Polar map, the yellow line shows where your antenna looks now. "
                + "Drag the yellow circle to where you want the antenna, and it turns there. "
                + "Or type a callsign and click one of its two directions on the map: the short path or the long path. "
                + "While the antenna turns, a red STOP button is on the map.");
            azimuth.Children.Add(_howTo);

            // ---- fill in, then listen ----
            LoadFromSettings();

            _useRotator.Click += (s, e) => { Save(); UpdateEnabled(); ShowStatus(); LookForTheOtherProgram(); };
            _shared.Click += (s, e) => { _wantsOwn = _shared.IsChecked != true; Save(); UpdateEnabled(); ShowStatus(); };
            _model.SelectionChanged += (s, e) => OnModelChanged();
            _comPort.SelectionChanged += (s, e) => Save();
            _speed.SelectionChanged += (s, e) => Save();
            _networkAddress.LostFocus += (s, e) => Save();
            _hamlibAddress.LostFocus += (s, e) => Save();
            _hamlibPort.LostFocus += (s, e) => Save();
            _limit.LostFocus += (s, e) => Save();
            _turnOnCall.Click += (s, e) => { Save(); UpdateEnabled(); };
            _gap.LostFocus += (s, e) => Save();
            _ask.LostFocus += (s, e) => Save();
            _comPort.DropDownOpened += (s, e) => FillComPorts((string)_comPort.SelectedItem);
        }

        // Called by the Options window as it closes, so a box still being typed in is not lost.
        public void SaveAll()
        {
            Save();
        }

        // ------------------------------------------------------------------ load / save

        private void LoadFromSettings()
        {
            _loading = true;
            var st = Properties.Settings.Default;

            _useRotator.IsChecked = st.RotatorEnabled;
            _shared.IsChecked = !st.RotatorStartsHamlib;
            _hamlibAddress.Text = st.RotatorHamlibAddress;
            _hamlibPort.Text = st.RotatorHamlibPort.ToString();
            _turnOnCall.IsChecked = st.RotatorTurnOnCall;
            _limit.Text = RotatorLink.Limit.ToString();
            _gap.Text = st.RotatorGap.ToString();
            _ask.Text = RotatorLink.AskSeconds.ToString();

            FillComPorts(st.RotatorPort);
            _speed.Items.Clear();
            foreach (int sp in Speeds) _speed.Items.Add(sp);

            var models = ReadModels();
            _model.Items.Clear();
            if (models == null)
            {
                _modelNote.Text = "The rotator list could not be read. Most likely some of HolyLogger's "
                                + "files are missing - install HolyLogger again.";
            }
            else
            {
                foreach (var m in models) _model.Items.Add(m);
                _model.SelectedItem = models.FirstOrDefault(m => m.Number == st.RotatorModel);
            }
            _loading = false;

            ShowModelRows(st.RotatorModel, st.RotatorPort, st.RotatorSpeed, false);
            UpdateEnabled();
        }

        private void Save()
        {
            if (_loading) return;
            var st = Properties.Settings.Default;
            st.RotatorEnabled = _useRotator.IsChecked == true;
            st.RotatorStartsHamlib = _shared.IsChecked != true;
            st.RotatorTurnOnCall = _turnOnCall.IsChecked == true;

            int limit;
            bool newLimit = int.TryParse(_limit.Text.Trim(), out limit) && Math.Abs(limit) <= 360 && RotatorLink.Whole(limit) != RotatorLink.Limit;
            if (newLimit) st.RotatorLimit = RotatorLink.Whole(limit);
            _limit.Text = RotatorLink.Limit.ToString();      // -180 shows as 180; not a direction: the old one again

            int gap;
            if (int.TryParse(_gap.Text.Trim(), out gap) && gap >= 0 && gap <= 180) st.RotatorGap = gap;
            _gap.Text = st.RotatorGap.ToString();            // not a number of degrees: the old one again

            int ask;
            if (int.TryParse(_ask.Text.Trim(), out ask) && ask >= RotatorLink.FastestAsk && ask <= RotatorLink.SlowestAsk) st.RotatorAskSeconds = ask;
            _ask.Text = RotatorLink.AskSeconds.ToString();

            var m = _model.SelectedItem as RotatorModel;
            st.RotatorModel = m == null ? 0 : m.Number;
            if (_cableRow.Visibility == Visibility.Visible)
            {
                st.RotatorPort = (_comPort.SelectedItem as string) ?? "";
                st.RotatorSpeed = _speed.SelectedItem is int ? (int)_speed.SelectedItem : 0;
            }
            else if (_networkRow.Visibility == Visibility.Visible)
            {
                st.RotatorPort = _networkAddress.Text.Trim();
                st.RotatorSpeed = 0;
            }

            st.RotatorHamlibAddress = string.IsNullOrWhiteSpace(_hamlibAddress.Text) ? "127.0.0.1" : _hamlibAddress.Text.Trim();
            int port;
            if (int.TryParse(_hamlibPort.Text.Trim(), out port) && port > 0 && port < 65536)
                st.RotatorHamlibPort = port;
            else
                _hamlibPort.Text = st.RotatorHamlibPort.ToString();

            st.Save();
            if (newLimit) RotatorLink.LimitChanged();
        }

        private void UpdateEnabled()
        {
            bool on = _useRotator.IsChecked == true;
            _body.IsEnabled = on;
            _body.Opacity = on ? 1.0 : 0.5;
            Gray(_gapPanel, _turnOnCall.IsChecked != true);
            bool shared = _shared.IsChecked == true;
            ShowOwnRotator(shared);
            if (!shared) _runningPanel.Visibility = Visibility.Collapsed;   // else: ShowStatus
        }

        // The rotator, its port and its speed: always in sight, gray while the other program is in charge.
        // The line above them says how many rotators there are, and how to get to them.
        private void ShowOwnRotator(bool shared)
        {
            bool list = _models != null, chosen = _model.SelectedItem != null;
            Gray(_modelRow, shared || !list);
            Gray(_cableRow, shared || !chosen);
            Gray(_networkRow, shared || !chosen);
            _modelNote.Visibility = !list || (chosen && !shared) ? Visibility.Visible : Visibility.Collapsed;
            _choose.Visibility = list ? Visibility.Visible : Visibility.Collapsed;
            if (!list) return;
            _choose.Text = shared
                ? "HolyLogger can also control the rotator by itself, and knows " + (_models.Count - 1) + " kinds of rotators. "
                  + "To choose yours, close the other program and take off the tick above."
                : "Choose your rotator. HolyLogger knows " + (_models.Count - 1) + " kinds.";
        }

        private void Gray(FrameworkElement row, bool gray)
        {
            row.IsEnabled = !gray;
            row.Opacity = gray && _body.IsEnabled ? 0.5 : 1.0;      // the whole page gray: once is enough
        }

        // ------------------------------------------------------------------ the rotator chosen

        private void OnModelChanged()
        {
            if (_loading) return;
            var m = _model.SelectedItem as RotatorModel;
            // A new rotator starts from Hamlib's own port and speed for it, not the last one's.
            ShowModelRows(m == null ? 0 : m.Number, null, 0, true);
            ShowOwnRotator(_shared.IsChecked == true);
        }

        // Shows the COM port + speed row for a cable rotator, the address row for a network one.
        // Hamlib is asked in the background; the answer is a fraction of a second and is kept.
        //
        // The answer is brought back with Dispatcher.BeginInvoke, not "await": the page can be built
        // before a SynchronizationContext exists, and then an await came back on a pool thread and
        // threw "a different thread owns it" (seen in the test harness, 2026-12-21).
        private void ShowModelRows(int model, string savedPort, int savedSpeed, bool saveAfter)
        {
            // No rotator chosen yet: port and speed are seen all the same, gray (ShowOwnRotator).
            _cableRow.Visibility = model <= 0 ? Visibility.Visible : Visibility.Collapsed;
            _networkRow.Visibility = Visibility.Collapsed;
            if (model <= 0) { if (saveAfter) Save(); return; }
            if (model == RotatorLink.VirtualModel)
            {
                _modelNote.Text = "This is not a real antenna. It lets you see how the turning works, and needs no cable.";
                if (saveAfter) Save();
                return;
            }

            ModelInfo info;
            if (!_info.TryGetValue(model, out info))
            {
                _modelNote.Text = "Reading this rotator's details...";
                Task.Run(() =>
                {
                    var read = ReadModelInfo(model);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        var still = _model.SelectedItem as RotatorModel;
                        if (still == null || still.Number != model) return;   // changed again meanwhile
                        if (read != null) { _info[model] = read; ShowModelRows(model, savedPort, savedSpeed, saveAfter); }
                        else ShowNoAnswer();
                    }));
                });
                return;
            }
            ShowRowsFor(model, info, savedPort, savedSpeed, saveAfter);
        }

        private void ShowNoAnswer()
        {
            _modelNote.Text = "This rotator's details could not be read. Most likely some of HolyLogger's "
                            + "files are missing - install HolyLogger again.";
        }

        private void ShowRowsFor(int model, ModelInfo info, string savedPort, int savedSpeed, bool saveAfter)
        {
            if (info == null)
            {
                _modelNote.Text = "This rotator's details could not be read. Most likely some of HolyLogger's "
                                + "files are missing - install HolyLogger again.";
                return;
            }

            _loading = true;
            if (info.UsesCable)
            {
                _modelNote.Text = "This rotator is connected by a cable to a COM port.";
                if (!string.IsNullOrEmpty(savedPort)) FillComPorts(savedPort);
                int speed = savedSpeed > 0 ? savedSpeed : info.DefaultSpeed;
                if (speed > 0 && !_speed.Items.Contains(speed)) _speed.Items.Add(speed);
                _speed.SelectedItem = speed > 0 ? (object)speed : null;
                _cableRow.Visibility = Visibility.Visible;
            }
            else
            {
                _modelNote.Text = "This one is reached over the network: type its computer and port.";
                _networkAddress.Text = !string.IsNullOrEmpty(savedPort) ? savedPort : NetworkDefault(model, info);
                _networkRow.Visibility = Visibility.Visible;
            }
            _loading = false;
            if (saveAfter) Save();
        }

        // PstRotator is the one network "rotator" most operators will pick. PstRotator's own manual:
        // it listens for UDP commands on port 12000 by default - and it normally runs on this same
        // computer, so 127.0.0.1. (Hamlib's own default for it is 192.168.56.1:12000, somebody's home
        // network.) Every other network rotator starts empty - see NoSuchPort.
        private static string NetworkDefault(int model, ModelInfo info)
        {
            const int PstRotatorModel = 3;
            return model == PstRotatorModel ? "127.0.0.1:12000" : "";
        }

        private void FillComPorts(string keep)
        {
            bool wasLoading = _loading;
            _loading = true;
            var ports = System.IO.Ports.SerialPort.GetPortNames()
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => { int n; return int.TryParse(p.Replace("COM", ""), out n) ? n : 999; })
                .ToList();
            if (!string.IsNullOrEmpty(keep) && !ports.Contains(keep, StringComparer.OrdinalIgnoreCase))
                ports.Add(keep);                      // a port unplugged right now stays chosen
            _comPort.Items.Clear();
            foreach (var p in ports) _comPort.Items.Add(p);
            _comPort.SelectedItem = ports.FirstOrDefault(p => string.Equals(p, keep, StringComparison.OrdinalIgnoreCase));
            _loading = wasLoading;
        }

        // ------------------------------------------------------------------ asking Hamlib

        public static string HamlibFolder
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Hamlib"); }
        }

        // "rotctld -l": one line per rotator -
        //  "   603  Yaesu                  GS-232B                 20220109.0      Stable        ROT_MODEL_GS232B"
        // The columns are fixed-width under a header row; they are cut where the header's words start.
        private static List<RotatorModel> ReadModels()
        {
            if (_models != null) return _models;
            string text = RunHamlib("rotctld.exe", "-l", 5000);
            if (string.IsNullOrEmpty(text)) return null;

            var lines = text.Replace("\r", "").Split('\n');
            string header = lines.FirstOrDefault(l => l.Contains("Rot #") && l.Contains("Mfg") && l.Contains("Model"));
            if (header == null) return null;
            int mfgAt = header.IndexOf("Mfg", StringComparison.Ordinal);
            int modelAt = header.IndexOf("Model", StringComparison.Ordinal);
            int versionAt = header.IndexOf("Version", StringComparison.Ordinal);
            if (mfgAt < 0 || modelAt <= mfgAt || versionAt <= modelAt) return null;

            var list = new List<RotatorModel>();
            foreach (var line in lines)
            {
                if (line.Length < versionAt) continue;
                int number;
                if (!int.TryParse(line.Substring(0, mfgAt).Trim(), out number)) continue;
                if (number == DummyModel || number == NetRotctlModel) continue;
                list.Add(new RotatorModel
                {
                    Number = number,
                    Maker = line.Substring(mfgAt, modelAt - mfgAt).Trim(),
                    Name = line.Substring(modelAt, versionAt - modelAt).Trim(),
                });
            }
            if (list.Count == 0) return null;
            _models = list.OrderBy(m => m.Maker, StringComparer.OrdinalIgnoreCase)
                          .ThenBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToList();
            _models.Insert(0, new RotatorModel { Number = RotatorLink.VirtualModel, Maker = "Virtual rotator", Name = "(to try it, no antenna needed)" });
            return _models;
        }

        // "rotctl -m <model> -L" lists the settings Hamlib has for that rotator, e.g.
        //   rot_pathname: "Path name to the device file of the rotator"
        //       Default: /dev/rotator, Value: \\.\COM1
        //   serial_speed: "Serial port baud rate"
        //       Default: 0, Value: 9600
        // Only a cable rotator has serial_speed. rotctl then waits for commands, so its input is
        // closed at once and it ends by itself.
        //
        // NEVER LET IT TOUCH A REAL PORT. After listing, rotctl OPENS the rotator - on its default
        // port, COM1 for a GS-232B, which on many stations is the radio's CAT cable (seen here:
        // "serial port \\.\COM1 is already open"). So it is handed a port name that cannot exist;
        // the open fails, harmlessly, and the list is printed all the same. The price: Hamlib's own
        // default address for a network rotator is not seen, so that box starts empty (PstRotator
        // excepted, below).
        private const string NoSuchPort = "NUL-HOLYLOGGER";

        private static ModelInfo ReadModelInfo(int model)
        {
            string text = RunHamlib("rotctl.exe", "-m " + model + " -r " + NoSuchPort + " -L", 8000);
            if (string.IsNullOrEmpty(text) || !text.Contains("rot_pathname")) return null;

            var info = new ModelInfo();
            var speed = Regex.Match(text, @"serial_speed:[^\n]*\n\s*Default:[^,]*,\s*Value:\s*(\d+)");
            info.UsesCable = text.Contains("serial_speed:");
            if (speed.Success) int.TryParse(speed.Groups[1].Value, out info.DefaultSpeed);
            return info;
        }

        private static string RunHamlib(string exe, string args, int waitMs)
        {
            try
            {
                string file = Path.Combine(HamlibFolder, exe);
                if (!File.Exists(file)) return null;
                var psi = new ProcessStartInfo(file, args)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    RedirectStandardInput = true,
                    WorkingDirectory = HamlibFolder,
                };
                using (var p = Process.Start(psi))
                {
                    p.StandardInput.Close();
                    var err = p.StandardError.ReadToEndAsync();
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(waitMs))
                    {
                        try { p.Kill(); } catch { }
                        return null;
                    }
                    return outTask.Result;
                }
            }
            catch
            {
                return null;
            }
        }

        // ------------------------------------------------------------------ small helpers

        // A framed section of the page with its name on top. Returns the place for what goes in it.
        private StackPanel Frame(string title)
        {
            var inside = new StackPanel();
            inside.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 8) });
            _body.Children.Add(new Border
            {
                Child = inside,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x7A, 0xA7, 0xD9)),
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(14, 8, 4, 4),
                Margin = new Thickness(0, 0, 10, 12),
            });
            return inside;
        }

        private static TextBlock Note(string text)
        {
            return new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Color.FromRgb(0x55, 0x55, 0x55)),
                Margin = new Thickness(0, 0, 10, 8),
            };
        }

        private static TextBlock Label(string text)
        {
            return new TextBlock { Text = text, Width = 90, VerticalAlignment = VerticalAlignment.Center };
        }

        private static StackPanel Row(string label, FrameworkElement box)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            row.Children.Add(Label(label));
            row.Children.Add(box);
            return row;
        }
    }
}
