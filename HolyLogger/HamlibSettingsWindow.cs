using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HolyLogger
{
    // OPEN HAMLIB (his request, 2026-12-26): the settings of one radio, the ones OmniRig's own window has. It opens filled in
    // with the usual values for this radio, so most users only look at it.
    internal sealed class HamlibSettingsWindow : Window
    {
        readonly HamlibRadioSetup _setup;
        readonly HamlibModelInfo _info;
        readonly Func<HamlibRadioSetup, HamlibModelInfo, Task<Tuple<bool, string>>> _test;
        readonly ComboBox _port, _speed, _dataBits, _parity, _stopBits, _rts, _dtr, _ask;
        readonly TextBox _address, _wait, _netPort;
        readonly TextBlock _note;
        readonly Button _testButton, _ok;
        readonly Grid _rows = new Grid();

        /// <summary>What was chosen, after OK.</summary>
        public HamlibRadioSetup Setup { get; private set; }

        public HamlibSettingsWindow(int number, HamlibRadioSetup setup, HamlibModelInfo info, int sharedPort, Func<HamlibRadioSetup, HamlibModelInfo, Task<Tuple<bool, string>>> test)
        {
            _setup = setup; _info = info; _test = test;
            Title = "Rig " + number + ": " + setup.Name;
            FontSize = 16; ResizeMode = ResizeMode.NoResize; SizeToContent = SizeToContent.Height; Width = 560; ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Brushes.White;

            _rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
            _rows.ColumnDefinitions.Add(new ColumnDefinition());

            _port = List(null, info.ComPort ? "The port of the radio's cable" : "The radio's address on the network, or its COM port");
            _port.IsEditable = !info.ComPort;
            bool another = setup.IsAnotherProgram;
            _netPort = Box("The port the other program shows. Usually " + Hamlib.UsualPort);
            if (another)
            {
                _port.ToolTip = "127.0.0.1 is this computer. For a program on another computer, type that computer's address";
                Row("Address", _port); Row("Port", _netPort);
            }
            else Row("COM port", _port);
            _speed = List(info.Speeds.Cast<object>().ToArray(), "The same speed (baud rate) as in the radio's own menu");
            _dataBits = List(new object[] { 7, 8 }, null);
            _parity = List(new object[] { "None", "Even", "Odd" }, null);
            _stopBits = List(new object[] { 1, 2 }, null);
            _rts = List(new object[] { "Usual", "On", "Off" }, "Usual: off, unless the radio itself needs it. On some cables it is the PTT");
            _dtr = List(new object[] { "Usual", "On", "Off" }, "Usual: off. On some cables it keys the radio");
            _address = Box("Two characters, as in the radio's own CI-V menu");
            _ask = List(new object[] { "200 ms", "500 ms", "1000 ms" }, "How often HolyLogger asks the radio for its frequency and mode");
            _wait = Box("How long to wait for the radio's answer, in milliseconds");
            if (info.ComPort)
            {
                Row("Speed", _speed); Row("Data bits", _dataBits); Row("Parity", _parity); Row("Stop bits", _stopBits);
                Row("RTS", _rts); Row("DTR", _dtr);
            }
            if (info.Icom) Row("Icom address", _address);
            Row("Ask the radio every", _ask);
            var wait = new StackPanel { Orientation = Orientation.Horizontal };
            _wait.Width = 80; wait.Children.Add(_wait);
            wait.Children.Add(new TextBlock { Text = "ms", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });
            if (!another) Row("Wait for an answer", wait);

            _note = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 44, Margin = new Thickness(0, 8, 0, 0), FontWeight = FontWeights.Bold };
            // THE OTHER PROGRAMS (the goal of all this): they connect to HolyLogger's Hamlib, not to the COM port.
            var share = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 10, 0, 0),
                Text = another ? "The other program holds the radio. In it, switch on sharing by Hamlib NET rigctl (rigctld)."
                     : "Other programs can use the radio too, while HolyLogger runs. In them, choose Hamlib NET rigctl, address 127.0.0.1, port "
                     + (sharedPort > 0 ? sharedPort : Hamlib.UsualPort) + "."
            };

            var usual = Key("Usual values", "GoActionButtonStyle", 130, () => { Fill(new HamlibRadioSetup { Model = _setup.Model, Name = _setup.Name, Port = _setup.IsAnotherProgram ? "" : PortNow() }); Say("", true); });
            _testButton = Key("Test", "GoActionButtonStyle", 90, Test);
            _ok = Key("OK", "GoActionButtonStyle", 90, Ok);
            var cancel = Key("Cancel", "GoActionButtonStyle", 90, () => Close());
            cancel.IsCancel = true;
            var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(_ok); right.Children.Add(cancel);
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(usual); left.Children.Add(_testButton);
            var buttons = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            buttons.Children.Add(left); buttons.Children.Add(right);

            var all = new StackPanel { Margin = new Thickness(18, 14, 18, 16) };
            all.Children.Add(_rows); all.Children.Add(share); all.Children.Add(_note); all.Children.Add(buttons);
            Content = all;
            Fill(setup);
        }

        void Row(string label, FrameworkElement control)
        {
            int r = _rows.RowDefinitions.Count;
            _rows.RowDefinitions.Add(new RowDefinition { Height = new GridLength(37) });
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, r); Grid.SetRow(control, r); Grid.SetColumn(control, 1);
            _rows.Children.Add(text); _rows.Children.Add(control);
        }

        static ComboBox List(object[] items, string tip)
        {
            var c = new ComboBox { FontSize = 16, Height = 30, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = tip };
            foreach (var i in items ?? new object[0]) c.Items.Add(i);
            return c;
        }

        static TextBox Box(string tip) { return new TextBox { FontSize = 16, Height = 30, Width = 80, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = tip }; }

        static Button Key(string text, string style, double width, Action click)
        {
            var b = new Button { Content = text, Width = width, Height = 34, FontSize = 16, Margin = new Thickness(0, 0, 8, 0) };
            b.SetResourceReference(StyleProperty, style);
            b.Click += (o, e) => click();
            return b;
        }

        sealed class Port
        {
            public string Name, Text;
            public override string ToString() { return Text; }
        }

        void Fill(HamlibRadioSetup s)
        {
            string keep = s.Port;
            _port.Items.Clear();
            if (_info.ComPort)
            {
                var friendly = OptionsUserControls.GeneralSettingsControl.FriendlyPortNames();
                var names = System.IO.Ports.SerialPort.GetPortNames().Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n.Length).ThenBy(n => n).ToList();
                bool there = names.Contains(keep, StringComparer.OrdinalIgnoreCase);
                if (keep.Length > 0 && !there) names.Add(keep);
                foreach (string n in names)
                {
                    string what;
                    friendly.TryGetValue(n, out what);
                    _port.Items.Add(new Port { Name = n, Text = n + (n == keep && !there ? "  (not plugged in)" : string.IsNullOrEmpty(what) ? "" : "  " + what) });
                }
                _port.SelectedItem = _port.Items.Cast<Port>().FirstOrDefault(p => string.Equals(p.Name, keep, StringComparison.OrdinalIgnoreCase));
            }
            else if (_setup.IsAnotherProgram)
            {
                int colon = keep.LastIndexOf(':');
                _port.Text = colon > 0 ? keep.Substring(0, colon) : "127.0.0.1";
                _netPort.Text = colon > 0 ? keep.Substring(colon + 1) : Hamlib.UsualPort.ToString(CultureInfo.InvariantCulture);
            }
            else _port.Text = keep;

            Choose(_speed, s.Speed > 0 ? s.Speed : _info.Speed);
            Choose(_dataBits, s.DataBits > 0 ? s.DataBits : _info.DataBits);
            Choose(_parity, s.Parity.Length > 0 ? s.Parity : _info.Parity);
            Choose(_stopBits, s.StopBits > 0 ? s.StopBits : _info.StopBits);
            Choose(_rts, s.Rts.Length > 0 ? s.Rts : "Usual");
            Choose(_dtr, s.Dtr.Length > 0 ? s.Dtr : "Usual");
            _address.Text = s.CivAddress.Length > 0 ? s.CivAddress : _info.CivAddress;
            Choose(_ask, s.AskMs + " ms");
            _wait.Text = (s.WaitMs > 0 ? s.WaitMs : _info.WaitMs).ToString(CultureInfo.InvariantCulture);
        }

        static void Choose(ComboBox c, object value)
        {
            if (!c.Items.Contains(value)) c.Items.Add(value);
            c.SelectedItem = value;
        }

        string PortNow() { var p = _port.SelectedItem as Port; return p != null ? p.Name : _info.ComPort ? "" : (_port.Text ?? "").Trim(); }

        // The usual values are not written down as his choice: they are then Hamlib's, whatever it says.
        /// <summary>What the window shows. Null: something is wrong, and the note says what.</summary>
        internal HamlibRadioSetup Read()
        {
            var s = new HamlibRadioSetup { Model = _setup.Model, Name = _setup.Name, Port = PortNow() };
            if (s.Port.Length == 0) { Say(_info.ComPort ? "Choose the COM port." : _setup.IsAnotherProgram ? "Type the address." : "Type the radio's address.", false); return null; }
            if (_setup.IsAnotherProgram)
            {
                int net;
                if (!int.TryParse(_netPort.Text.Trim(), out net) || net < 1 || net > 65535) { Say("The port is a number from 1 to 65535.", false); return null; }
                s.Port += ":" + net;
            }
            if (s.Port.IndexOfAny(new[] { ' ', '"', '\\' }) >= 0) { Say("The address cannot have spaces.", false); return null; }
            if (_info.ComPort)
            {
                s.Speed = (int)_speed.SelectedItem;
                if ((int)_dataBits.SelectedItem != _info.DataBits) s.DataBits = (int)_dataBits.SelectedItem;
                if ((string)_parity.SelectedItem != _info.Parity) s.Parity = (string)_parity.SelectedItem;
                if ((int)_stopBits.SelectedItem != _info.StopBits) s.StopBits = (int)_stopBits.SelectedItem;
                if ((string)_rts.SelectedItem != "Usual") s.Rts = (string)_rts.SelectedItem;
                if ((string)_dtr.SelectedItem != "Usual") s.Dtr = (string)_dtr.SelectedItem;
            }
            if (_info.Icom)
            {
                string a = _address.Text.Trim().ToUpperInvariant().TrimEnd('H');
                int n;
                if (!int.TryParse(a, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n) || n < 1 || n > 0xDF) { Say("The Icom address is two characters, from 01 to DF.", false); return null; }
                a = n.ToString("X2");
                if (a != _info.CivAddress) s.CivAddress = a;
            }
            s.AskMs = int.Parse(((string)_ask.SelectedItem).Split(' ')[0]);
            int wait;
            if (!int.TryParse(_wait.Text.Trim(), out wait) || wait < 50 || wait > 10000) { Say("Wait for an answer: from 50 to 10000 ms.", false); return null; }
            if (wait != _info.WaitMs) s.WaitMs = wait;
            return s;
        }

        internal void Say(string text, bool good)
        {
            _note.Text = text;
            _note.Foreground = good ? Brushes.DarkGreen : Brushes.Firebrick;
        }

        async void Test()
        {
            var s = Read();
            if (s == null) return;
            _testButton.IsEnabled = _ok.IsEnabled = false;
            Say("Asking the radio...", true);
            try { var r = await _test(s, _info); Say(r.Item2, r.Item1); }
            catch (Exception ex) { Log.Swallow(ex); Say("It did not work: " + ex.Message, false); }
            finally { _testButton.IsEnabled = _ok.IsEnabled = true; }
        }

        void Ok()
        {
            Setup = Read();
            if (Setup != null) DialogResult = true;
        }
    }
}
