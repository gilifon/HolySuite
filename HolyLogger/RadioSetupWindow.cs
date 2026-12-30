using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // THE RADIO SETUP WINDOW (his request, 2026-12-25): every control of the radio on one page, and the Setup Profiles
    // in the top line. One window for all the radios: it is built from the radio's own list (RadioSetupModels.cs).
    // Bands, modes and frequency are not here - the Radio Control Panel has them.
    //
    // It holds nothing of its own: what it shows is what the radio answered (RadioSetupLink), so a knob turned on the
    // radio moves here too.
    internal sealed class RadioSetupWindow : Window
    {
        readonly RadioSetupLink _radio;
        readonly SetupModel _model;
        readonly SetupProfiles _files;
        readonly Action _stopOthers;
        readonly List<Action> _refresh = new List<Action>();
        readonly List<FrameworkElement> _needRadio = new List<FrameworkElement>();
        readonly TextBlock _status, _mode, _signal, _onAir;
        readonly RadioConnectionRow _connection;
        const double MeterWidth = 350;
        readonly RadioMeter _meter;
        readonly FrequencyLed _led;
        readonly ComboBox _profiles;
        readonly Button _send, _save, _delete;
        ComboBox _pause;
        int _message = 1;
        bool _filling, _working;
        bool? _shownConnected;

        static readonly Brush LitBack = Frozen("#1565C0"), Red = Frozen("#C62828"), Green = Frozen("#2E7D32"), GreyBar = Frozen("#C4C4C4");
        static Brush Frozen(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }

        public SetupModel Model { get { return _model; } }

        // For the Setup Wizard's tour (MainWindow.TourRadioSetup). WizVoice is null when the radio has no voice messages.
        internal readonly FrameworkElement[] WizSettings, WizProfiles, WizNow;
        internal readonly FrameworkElement WizStop, WizVoice;
        internal FrameworkElement WizConnection { get { return _connection; } }

        public RadioSetupWindow(RadioSetupLink radio, Action stopOthers, RadioFinderHost finder)
        {
            _radio = radio; _model = radio.Model; _files = new SetupProfiles(_model); _stopOthers = stopOthers;
            int count = _model.Groups.Max(g => g.Column) + 1;
            Title = "Radio Setup - " + _model.Name;
            Width = Math.Max(count * 370 + 30, 1420); Height = 990; MinWidth = Math.Max(count * 350 + 25, 1400);   // 1400: the whole top line
             MinHeight = 500;
            FontSize = 16;
            SetResourceReference(BackgroundProperty, "WindowBg");
            SetResourceReference(ForegroundProperty, "TextBrush");

            var root = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };

            // ── the Setup Profiles and their buttons, Stop transmitting, and the radio's name at the right ──
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            DockPanel.SetDock(top, Dock.Top);
            var name = Text(_model.Name); name.FontWeight = FontWeights.Bold; name.Margin = new Thickness(0, 0, 6, 0);
            name.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            name.FontSize = 26; name.HorizontalAlignment = HorizontalAlignment.Right;
            // As wide as the S meter's bar below, so the frequency begins exactly above the bar's beginning.
            var right = new Grid { Width = MeterWidth - RadioMeter.Left + 6 };
            _led = new FrequencyLed { Width = 162, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(_led);
            // Its foot level with the foot of the digits.
            var hz = Text("Hz"); hz.FontWeight = FontWeights.Bold; hz.HorizontalAlignment = HorizontalAlignment.Left; hz.VerticalAlignment = VerticalAlignment.Bottom;
            hz.Margin = new Thickness(_led.Width + 4, 0, 0, 9);
            right.Children.Add(hz);
            right.Children.Add(name);
            DockPanel.SetDock(right, Dock.Right);
            top.Children.Add(right);
            var label = Text("Setup Profile"); label.FontWeight = FontWeights.Bold; label.Margin = new Thickness(0, 0, 8, 0);
            top.Children.Add(label);
            _profiles = new ComboBox { Width = 200, FontSize = 16, Height = 40, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            _profiles.SelectionChanged += (s, e) => ShowProfileButtons();
            top.Children.Add(_profiles);
            _send = MakeButton("Send to radio", SendProfile, "Set the radio as in the chosen Setup Profile", 130);
            Fill(_send, Green);   // white on green, as Switch in the Profiles window (his request, 2026-12-26)
            _save = MakeButton("Save", () => SaveProfile(Chosen), "Save the radio's settings into the chosen Setup Profile", 70);
            var saveAs = MakeButton("Save as...", () => SaveProfile(null), "Save the radio's settings as a new Setup Profile", 100);
            _delete = MakeButton("Delete", DeleteProfile, "Delete the chosen Setup Profile", 80);
            // Always live, whatever the window believes: it is the way out of a stuck transmission.
            var stop = MakeButton("Stop transmitting", StopAll, "Ends a voice message or tuning, and puts the radio back to receive", 150);
            Fill(stop, Red);
            foreach (var b in new[] { _send, _save, saveAs, _delete, stop }) { b.Height = 40; top.Children.Add(b); }
            stop.Margin = new Thickness(18, 2, 2, 2);
            _needRadio.Add(saveAs);
            _mode = Text(""); _mode.FontWeight = FontWeights.Bold; _mode.FontSize = 18; _mode.HorizontalAlignment = HorizontalAlignment.Right; _mode.Margin = new Thickness(0, 0, 10, 0);
            top.Children.Add(_mode);
            root.Children.Add(top);

            // ── at the left the connection and Find my radio; at the right the S meter, its end above the end of the last frame ──
            var line = new DockPanel { Margin = new Thickness(0, 0, 6, 4) };
            DockPanel.SetDock(line, Dock.Top);
            _meter = new RadioMeter { Width = MeterWidth, Height = 39 };
            DockPanel.SetDock(_meter, Dock.Right);
            line.Children.Add(_meter);
            // S6 beside the bar, "SWR" on transmit. Its end stands under the end of the mode above it.
            _signal = Text(""); _signal.FontWeight = FontWeights.Bold; _signal.Margin = new Thickness(0, 0, 10 - RadioMeter.Left, 2);
            DockPanel.SetDock(_signal, Dock.Right);
            line.Children.Add(_signal);
            _onAir = new TextBlock { Text = " ON AIR ", FontWeight = FontWeights.Bold, Background = Red, Foreground = Brushes.White, Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
            // The words stand on the line of the bar itself (his request), not of the numbers above it.
            _signal.VerticalAlignment = VerticalAlignment.Bottom;
            _onAir.Margin = new Thickness(0, 0, 14, 0);
            DockPanel.SetDock(_onAir, Dock.Right);
            line.Children.Add(_onAir);
            _connection = new RadioConnectionRow(_model, finder, Say);
            line.Children.Add(_connection);
            root.Children.Add(line);

            var page = new Grid { Margin = new Thickness(0, 0, 6, 0) };
            var columns = new StackPanel[count];
            for (int i = 0; i < count; i++)
            {
                page.ColumnDefinitions.Add(new ColumnDefinition());
                columns[i] = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 5, 0, i == count - 1 ? 0 : 5, 0) };
                Grid.SetColumn(columns[i], i);
                page.Children.Add(columns[i]);
            }
            // His order (2026-12-25): Transmit, Filters with Radio below them, Receive, CW.
            foreach (var g in _model.Groups.OrderBy(x => x.Title == "Radio" ? 1 : 0)) BuildGroup(Box(columns[g.Column], g.Title), g);
            if (_model.VoiceMessages > 0) BuildVoice(Box(columns[count - 1], "Voice messages in the radio"));
            // Nothing is kept free under the frames, so the window can close right up to the lowest one before the scroll bar
            // comes (his request, 2026-12-26). The messages stand in the empty place under the last column, the shortest one.
            foreach (var c in columns) ((Border)c.Children[c.Children.Count - 1]).Margin = new Thickness(0);
            _status = new TextBlock { FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 10, 4, 0) };
            columns[count - 1].Children.Add(_status);
            root.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = root;

            WizSettings = columns.Take(count - 1).ToArray();      // not the last one: the bubble needs the room
            WizProfiles = new FrameworkElement[] { label, _profiles, _send, _save, saveAs, _delete };
            WizNow = new FrameworkElement[] { _mode, right, _signal, _meter };
            WizStop = stop;
            if (_model.VoiceMessages > 0) WizVoice = columns[count - 1].Children.OfType<Border>().Last();   // the frame, not the messages under it

            FillProfiles(_files.Last);
            _radio.Changed += ShowRadio;
            _radio.Said += Say;
            Closed += (s, e) => { _radio.Changed -= ShowRadio; _radio.Said -= Say; _radio.Stop(); _connection.Close(); };
            ShowRadio();
        }

        // ── building blocks ──

        static TextBlock Text(string t) { return new TextBlock { Text = t, FontSize = 16, VerticalAlignment = VerticalAlignment.Center }; }

        static Button MakeButton(string text, Action click, string tip, double minWidth = 0)
        {
            var b = new Button { Content = text, FontSize = 16, Height = 34, MinWidth = minWidth, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(2), ToolTip = tip };
            if (click != null) b.Click += (s, e) => click();
            return b;
        }

        // White on its own colour. The style keeps the colour under the mouse, where the standard button turns pale and hides white text.
        static void Fill(Button b, Brush back)
        {
            b.SetResourceReference(StyleProperty, "FilledButton");
            b.Background = back;
        }

        static Panel Box(Panel column, string title)
        {
            var inside = new StackPanel();
            var head = Text(title); head.FontWeight = FontWeights.Bold; head.FontSize = 17; head.Margin = new Thickness(2, 0, 0, 4);
            head.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
            inside.Children.Add(head);
            var border = new Border { Child = inside, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 6, 8, 8), Margin = new Thickness(0, 0, 0, 10) };
            border.SetResourceReference(Border.BorderBrushProperty, "ThemeBorderBrush");
            border.SetResourceReference(Border.BackgroundProperty, "PanelBg");
            column.Children.Add(border);
            return inside;
        }

        static UniformGrid Row(Panel p, int columns)
        {
            var r = new UniformGrid { Columns = columns, Margin = new Thickness(0, 2, 0, 2) };
            p.Children.Add(r);
            return r;
        }

        static void Light(Button b, bool on)
        {
            // FilledButton keeps the blue under the mouse; the standard button turned pale and hid the white text (4X1BQ, 2026-12-29).
            // Only when it changes: this runs at every reading of the radio.
            if (on == (b.Background == LitBack)) return;
            if (on) { b.FontWeight = FontWeights.Normal; Fill(b, LitBack); }   // the same weight, or the button would grow
            else { b.ClearValue(StyleProperty); b.ClearValue(BackgroundProperty); b.ClearValue(FontWeightProperty); }
        }

        bool Fits(SetupItem item) { return _radio.Connected && !_working && item.When(_radio.State.Mode) && Possible(item) && _radio.State.Get(item.Key).HasValue; }
        bool Possible(SetupItem item) { return item.Possible == null || item.Possible(_radio.State); }

        void Put(SetupItem item, int value) { _radio.Set(item.Key, value); ShowRadio(); }

        // Sliders and choices one under the other; switches and buttons that follow each other, two in a line.
        void BuildGroup(Panel p, SetupGroup g)
        {
            Panel pairs = null;
            // THE NAME OVER THE BAR IS THE ON/OFF BUTTON (his request, 2026-12-26): he moved the level with the noise reduction off
            // and heard nothing, for the button stood far below.
            var over = g.Parts.OfType<SetupItem>().Where(i => i.SwitchedBy != null).ToDictionary(i => i.SwitchedBy);
            foreach (object part in g.Parts)
            {
                var item = part as SetupItem;
                if (item != null && over.ContainsKey(item.Key)) continue;
                if (item != null && item.SwitchedBy != null)
                {
                    pairs = null;
                    Slide(p, item, g.Parts.OfType<SetupItem>().First(i => i.Key == item.SwitchedBy));
                    continue;
                }
                if (item != null && item.Kind != SetupKind.Switch)
                {
                    pairs = null;
                    if (item.Kind == SetupKind.Slider) Slide(p, item); else Choose(p, item);
                    continue;
                }
                if (pairs == null) pairs = Row(p, 2);
                if (item == null) { Once(pairs, (SetupAction)part); continue; }
                Toggle(pairs, item);
                if (item.Key == "Equalizer" && _model.Equalizer.Length > 0)
                {
                    var b = MakeButton("Set equalizer...", OpenEqualizer, "Set the mic equalizer");
                    _needRadio.Add(b);
                    pairs.Children.Add(b);
                }
            }
        }

        Button Toggle(Panel p, SetupItem item)
        {
            var b = MakeButton(item.Name, () => Put(item, _radio.State.Get(item.Key) == 1 ? 0 : 1), item.Tip);
            _refresh.Add(() => { Light(b, _radio.State.Get(item.Key) == 1); b.IsEnabled = Fits(item); });
            p.Children.Add(b);
            return b;
        }

        void Once(Panel p, SetupAction action)
        {
            var b = MakeButton(action.Text, () => { _radio.Run(action); ShowRadio(); }, action.Tip);
            if (action.Transmits) { b.BorderBrush = Red; b.BorderThickness = new Thickness(2); }
            _refresh.Add(() => b.IsEnabled = _radio.Connected && !_working && action.When(_radio.State));
            p.Children.Add(b);
        }

        void Slide(Panel p, SetupItem item, SetupItem onOff = null)
        {
            var head = new DockPanel { Margin = new Thickness(2, 3, 2, 0) };
            var value = Text("");
            DockPanel.SetDock(value, Dock.Right);
            head.Children.Add(value);
            if (onOff == null) head.Children.Add(Text(item.Name));
            else
            {
                head.Margin = new Thickness(0, 3, 2, 2);
                var b = Toggle(head, onOff);
                b.MinWidth = 150; b.HorizontalAlignment = HorizontalAlignment.Left;
            }
            var s = MakeSlider(item, value, v => _radio.Set(item.Key, v), () => _filling);
            _refresh.Add(() =>
            {
                int? v = _radio.State.Get(item.Key);
                s.IsEnabled = Fits(item);
                Paint(s, SetupBars.Works(item.Key, _radio.State));
                if (v == null) { value.Text = "-"; return; }
                if (s.IsMouseCaptureWithin) return;
                _filling = true;
                if (v > s.Maximum && v <= item.Top && item.Key != "ClarifierHz") s.Maximum = item.Top;   // the older edition's range - see the FT-891
                s.Value = v.Value;
                _filling = false;
                value.Text = item.Show(v.Value);
            });
            p.Children.Add(head);
            p.Children.Add(s);
        }

        static void Paint(Slider s, bool works) { if (works) s.ClearValue(ForegroundProperty); else s.Foreground = GreyBar; }

        static Slider MakeSlider(SetupItem item, TextBlock value, Action<int> put, Func<bool> filling)
        {
            var s = new Slider
            {
                Minimum = item.Min, Maximum = item.Max, SmallChange = item.Step, LargeChange = Math.Max(item.Step, (item.Max - item.Min) / 10),
                IsSnapToTickEnabled = true, TickFrequency = item.Step, IsMoveToPointEnabled = true, ToolTip = item.Tip
            };
            s.ValueChanged += (o, e) =>
            {
                if (filling()) return;
                int v = (int)Math.Round(s.Value);
                value.Text = item.Show(v);
                put(v);
            };
            // The mouse wheel over it moves it by one step.
            s.PreviewMouseWheel += (o, e) => { s.Value += e.Delta > 0 ? item.Step : -item.Step; e.Handled = true; };
            return s;
        }

        void Choose(Panel p, SetupItem item)
        {
            string[] names = item.Choices;
            if (names != null && names.Length <= 5 && names.Sum(n => n.Length) <= 22)
            {
                // Up to four beside the name; five need the whole line.
                var row = new DockPanel();
                var name = Text(item.Name); name.Margin = new Thickness(2, 3, 6, 0); name.ToolTip = item.Tip;
                bool above = names.Length > 4;
                DockPanel.SetDock(name, above ? Dock.Top : Dock.Left);
                if (!above) name.Width = 112;
                row.Children.Add(name);
                var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(buttons);
                for (int i = 0; i < names.Length; i++)
                {
                    int n = item.Min + i;
                    var b = MakeButton(names[i], () => Put(item, n), item.Tip);
                    b.Padding = new Thickness(1, 0, 1, 0);
                    buttons.Children.Add(b);
                    _refresh.Add(() => { Light(b, _radio.State.Get(item.Key) == n); b.IsEnabled = Fits(item); });
                }
                p.Children.Add(row);
                return;
            }

            var line = new DockPanel { Margin = new Thickness(2, 3, 2, 2) };
            var box = new ComboBox { Width = 130, Height = 34, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = item.Tip };
            DockPanel.SetDock(box, Dock.Right);
            line.Children.Add(box);
            line.Children.Add(Text(item.Name));
            p.Children.Add(line);
            int[] values = names == null ? new int[0] : Enumerable.Range(item.Min, names.Length).ToArray();
            if (names != null) foreach (string n in names) box.Items.Add(n);
            box.SelectionChanged += (s, e) => { if (!_filling && box.SelectedIndex >= 0) _radio.Set(item.Key, values[box.SelectedIndex]); };
            string filledFor = null;
            _refresh.Add(() =>
            {
                box.IsEnabled = _radio.Connected && !_working && item.When(_radio.State.Mode) && Possible(item);
                if (box.IsDropDownOpen) return;
                _filling = true;
                if (item.ChoiceValues != null && filledFor != _radio.State.Mode)
                {
                    filledFor = _radio.State.Mode;
                    values = item.ChoiceValues(filledFor);
                    box.Items.Clear();
                    foreach (int v in values) box.Items.Add(v);
                }
                int? now = _radio.State.Get(item.Key);
                box.SelectedIndex = now.HasValue ? Array.IndexOf(values, now.Value) : -1;
                _filling = false;
            });
        }

        void BuildVoice(Panel p)
        {
            var numbers = Row(p, _model.VoiceMessages);
            for (int i = 1; i <= _model.VoiceMessages; i++)
            {
                int n = i;
                var b = MakeButton(i.ToString(), () => { _message = n; ShowRadio(); }, "Message " + i);
                numbers.Children.Add(b);
                _refresh.Add(() => { Light(b, _message == n); b.IsEnabled = _radio.Connected && !_radio.Playing && _radio.Recording == 0; });
            }
            // WHY PLAY IS GREY (his request, 2026-12-30: his IC-7610 was in CW, and "a user will not guess it").
            var why = Text(""); why.Foreground = Red; why.FontWeight = FontWeights.Bold; why.TextWrapping = TextWrapping.Wrap; why.Margin = new Thickness(2, 0, 6, 0);
            var needs = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var toSsb = MakeButton("Change to SSB", () => _radio.ChangeToSsb(), "Puts the radio in LSB or USB, as usual on this frequency. It does not transmit.");
            DockPanel.SetDock(toSsb, Dock.Right);
            needs.Children.Add(toSsb); needs.Children.Add(why);
            p.Children.Add(needs);
            _refresh.Add(() =>
            {
                string no = _radio.Connected && !_radio.Playing ? VoiceNeeds(_model, _radio.State.Mode) : null;
                why.Text = no ?? ""; needs.Visibility = no == null ? Visibility.Collapsed : Visibility.Visible;
                toSsb.IsEnabled = !_working && !_radio.State.Transmitting;
            });
            var r = Row(p, _model.RecordVoice != null ? 3 : 2);
            // THE BUTTON THAT STARTED IT STOPS IT, like the function keys (his yes, 2026-12-30, after 4X1BQ could not stop his radio).
            var play = MakeButton("Play", null, null); play.Click += (s, e) => PlayOrStop(play, false);
            var repeat = MakeButton("Repeat", null, null); repeat.Click += (s, e) => PlayOrStop(repeat, true);
            foreach (var b in new[] { play, repeat }) { b.BorderBrush = Red; b.BorderThickness = new Thickness(2); r.Children.Add(b); }
            // Icom has no command for recording, so there is no button for it.
            var record = MakeButton("Record", RecordOrStop, "Record this message with the radio's mic");
            if (_model.RecordVoice != null) r.Children.Add(record);
            var row = new DockPanel { Margin = new Thickness(2, 2, 2, 0) };
            _pause = new ComboBox { Width = 90, Height = 34, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center };
            foreach (int s in new[] { 2, 3, 5, 8, 10, 15, 20, 30 }) _pause.Items.Add(s);
            _pause.SelectedItem = 5;
            DockPanel.SetDock(_pause, Dock.Right);
            row.Children.Add(_pause);
            row.Children.Add(Text("Seconds between repeats"));
            p.Children.Add(row);
            _refresh.Add(() =>
            {
                bool can = _radio.Connected && !_working && _model.VoiceWhen(_radio.State.Mode) && !_radio.Playing;
                ShowPlay(play, "Play", "TRANSMITS the message once", _radio.Playing && !_radio.Repeating, can && _radio.Recording == 0);
                ShowPlay(repeat, "Repeat", "TRANSMITS the message again and again, until you press Stop", _radio.Playing && _radio.Repeating, can && _radio.Recording == 0);
                record.IsEnabled = can;
                record.Content = _radio.Recording != 0 ? "Stop rec." : "Record";
                Light(record, _radio.Recording != 0);
            });
        }

        /// <summary>What to change on the radio before a voice message can play, or null when it can (or the mode is not known yet).</summary>
        internal static string VoiceNeeds(SetupModel model, string mode)
        {
            if (string.IsNullOrEmpty(mode) || model.VoiceWhen(mode)) return null;
            // "USB-D1", "DATA-U": the radio shows USB, so "change to SSB" would puzzle him.
            bool data = mode.Contains("-D") || mode.StartsWith("DATA");
            return "The radio is in " + (data ? "data mode" : mode) + ". Messages play in SSB.";
        }

        void PlayOrStop(Button b, bool repeat)
        {
            // What the button SAYS counts: a message may have ended a moment ago, and a press on Stop must never transmit.
            if (_radio.Playing || Equals(b.Content, "Stop")) { StopAll(); return; }
            _radio.PlayVoice(_message, repeat, PauseSeconds);
            ShowRadio();
        }

        // Red with white text while it plays. FilledButton keeps that under the mouse, which is still on the button he has just pressed.
        static void ShowPlay(Button b, string name, string tip, bool playing, bool can)
        {
            b.IsEnabled = playing || can;
            object text = playing ? "Stop" : name;
            if (Equals(b.Content, text) && b.ToolTip != null) return;
            b.Content = text;
            b.ToolTip = playing ? "Stops the message and puts the radio back to receive" : tip;
            if (playing) Fill(b, Red);
            else { b.ClearValue(StyleProperty); b.ClearValue(BackgroundProperty); }
        }

        int PauseSeconds { get { return _pause.SelectedItem is int ? (int)_pause.SelectedItem : 5; } }

        // ── what happens ──

        /// <summary>A message repeating or a profile on its way must go on while the window is minimized.</summary>
        public bool HasWorkInHand { get { return SettingRadio || _connection.Busy; } }
        bool SettingRadio { get { return _working || _radio.Playing || _radio.Recording != 0; } }

        void Say(string text) { _status.Text = text; }

        void ShowRadio()
        {
            var s = _radio.State;
            bool changed = _shownConnected != _radio.Connected;
            _shownConnected = _radio.Connected;
            if (!_radio.Connected) _working = false;      // the radio went away: what waited is gone too
            foreach (var c in _needRadio) c.IsEnabled = _radio.Connected && !_working;
            foreach (var r in _refresh) r();
            ShowProfileButtons();
            _connection.ShowLink(_radio.Connected, _radio.Problem ?? "Looking for the " + _model.Name + "...", !_radio.Connected || (!s.Transmitting && !SettingRadio));
            if (!_radio.Connected)
            {
                _led.Show(0); _mode.Text = ""; _signal.Text = "";
                _meter.Show(_model.SignalScale, 0); _onAir.Visibility = Visibility.Collapsed;
                if (changed && !_connection.Busy) Say("");
                return;
            }
            _led.Show(s.FrequencyHz); _mode.Text = s.Mode;
            _signal.Text = s.Transmitting ? _model.TransmitMeter : _model.Signal(s.Meter);
            _meter.Show(s.Transmitting ? _model.SwrScale : _model.SignalScale, s.Meter);
            _onAir.Visibility = s.Transmitting ? Visibility.Visible : Visibility.Collapsed;
        }

        void StopAll()
        {
            _radio.StopTransmit();
            _stopOthers();
            Say("Stopped.");
            ShowRadio();
        }

        void RecordOrStop()
        {
            if (_radio.Recording != 0) { _radio.StopRecording(); return; }
            if (HolyMessageBox.ShowConfirm("Record message " + _message + " with the radio's mic?\n\nThe old message " + _message + " will be replaced.",
                                           "Radio Setup", HolyMsgType.Info, this)) _radio.Record(_message);
        }

        void OpenEqualizer() { new EqualizerWindow(_radio) { Owner = this }.ShowDialog(); }

        // ── Setup Profiles ──

        string Chosen { get { return _profiles.SelectedItem as string; } }

        void FillProfiles(string choose)
        {
            _profiles.Items.Clear();
            foreach (string n in _files.Names()) _profiles.Items.Add(n);
            _profiles.SelectedItem = choose;
            ShowProfileButtons();
        }

        void ShowProfileButtons()
        {
            bool one = Chosen != null && !_working;
            _send.IsEnabled = _save.IsEnabled = one && _radio.Connected;
            _delete.IsEnabled = one;
            _profiles.IsEnabled = !_working;
        }

        void SaveProfile(string name)
        {
            if (name == null)
            {
                name = SetupProfiles.CleanName(AskName());
                if (name == null) return;
            }
            if (_files.Exists(name)
                && !HolyMessageBox.ShowConfirm("Replace the Setup Profile \"" + name + "\" with the radio's settings now?", "Radio Setup", HolyMsgType.Info, this)) return;
            Work("Reading the radio...", async () =>
            {
                var unread = new List<string>();
                var p = await _radio.Collect(unread);
                if (p == null) { Say("The radio did not answer. Nothing was saved."); return; }
                _files.Save(name, p);
                _files.Last = name; FillProfiles(name);
                Say("Saved: " + name + "." + (unread.Count > 0 ? " Not read from the radio: " + string.Join(", ", unread) + "." : ""));
            });
        }

        void SendProfile()
        {
            string name = Chosen;
            var p = name == null ? null : _files.Load(name);
            if (p == null) { HolyMessageBox.ShowWarning("This Setup Profile cannot be read.", "Radio Setup", this); return; }
            Work("Setting the radio...", async () =>
            {
                var refused = await _radio.Apply(p);
                if (refused != null && !refused.Contains("Mode")) _files.Last = name;
                if (refused == null) Say("The radio is transmitting. Nothing was sent.");
                else if (refused.Count == 0) Say("The radio is set: " + name + ".");
                else if (refused.Contains("Mode")) Say("The radio did not change to " + p.Mode + ". Nothing else was sent.");
                else Say("The radio is set: " + name + ". It did not take: " + string.Join(", ", refused) + ".");
            });
        }

        void Work(string what, Func<System.Threading.Tasks.Task> job)
        {
            if (!_radio.Connected) return;
            _working = true; Say(what); ShowRadio();
            _radio.Do(async () =>
            {
                try { await job(); }
                catch (Exception ex) { Log.Swallow(ex); Say("It did not work: " + ex.Message); }
                finally { _working = false; }
            });
        }

        void DeleteProfile()
        {
            string name = Chosen;
            if (name == null || !HolyMessageBox.ShowConfirm("Delete the Setup Profile \"" + name + "\"?", "Radio Setup", HolyMsgType.Warning, this)) return;
            try { _files.Delete(name); Say("Deleted: " + name + "."); }
            catch (Exception ex) { Log.Swallow(ex); Say("It could not be deleted."); }
            FillProfiles(null);
        }

        string AskName()
        {
            var w = new Window { Title = "Setup Profile", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.Height, Width = 460, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false };
            w.SetResourceReference(BackgroundProperty, "WindowBg");
            w.SetResourceReference(ForegroundProperty, "TextBrush");
            var p = new StackPanel { Margin = new Thickness(16) };
            p.Children.Add(Text("Name of the Setup Profile:"));
            var box = new TextBox { FontSize = 18, Height = 36, MaxLength = 60, Margin = new Thickness(0, 8, 0, 12), VerticalContentAlignment = VerticalAlignment.Center };
            p.Children.Add(box);
            var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var ok = MakeButton("Save", () => w.DialogResult = true, null, 100); ok.IsDefault = true;
            var no = MakeButton("Cancel", null, null, 100); no.IsCancel = true;
            ok.IsEnabled = false;
            box.TextChanged += (s, e) => ok.IsEnabled = SetupProfiles.CleanName(box.Text) != null;
            row.Children.Add(ok); row.Children.Add(no);
            p.Children.Add(row);
            w.Content = p;
            w.Loaded += (s, e) => box.Focus();
            return w.ShowDialog() == true ? box.Text : null;
        }

        // ── the equalizer ──
        sealed class EqualizerWindow : Window
        {
            public EqualizerWindow(RadioSetupLink radio)
            {
                Title = radio.Model.Name + " Equalizer";
                Width = 780; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                SetResourceReference(BackgroundProperty, "WindowBg");
                SetResourceReference(ForegroundProperty, "TextBrush");
                var page = new StackPanel { Margin = new Thickness(12) };
                var refresh = new List<Action>();
                bool filling = false;
                for (int set = 0; set < 2; set++)
                {
                    int withProcessor = set;
                    var grid = Row(Box(page, set == 0 ? "Processor off" : "Processor on"), 3);
                    for (int part = 0; part < 3; part++)
                    {
                        var column = new StackPanel { Margin = new Thickness(6, 0, 6, 0) };
                        grid.Children.Add(column);
                        var title = Text(new[] { "Low", "Middle", "High" }[part]); title.FontWeight = FontWeights.Bold; column.Children.Add(title);
                        foreach (string what in new[] { "Freq", "Level", "Width" })
                        {
                            var item = radio.Model.Find(SetupModel.EqKey(set, part) + what);
                            var head = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
                            var value = Text("-");
                            DockPanel.SetDock(value, Dock.Right);
                            head.Children.Add(value);
                            head.Children.Add(Text(what == "Freq" ? "Frequency" : what));
                            var s = MakeSlider(item, value, v => radio.Set(item.Key, v), () => filling);
                            s.IsEnabled = false;
                            refresh.Add(() =>
                            {
                                int? v = radio.State.Get(item.Key);
                                s.IsEnabled = radio.Connected && v.HasValue;
                                Paint(s, radio.State.Get("Equalizer") == 1 && (radio.State.Get("Processor") ?? 0) == withProcessor);
                                if (!v.HasValue || s.IsMouseCaptureWithin) return;
                                filling = true; s.Value = v.Value; filling = false;
                                value.Text = item.Show(v.Value);
                            });
                            column.Children.Add(head);
                            column.Children.Add(s);
                        }
                    }
                }
                var close = MakeButton("Close", null, null, 110); close.IsCancel = true; close.HorizontalAlignment = HorizontalAlignment.Center;
                page.Children.Add(close);
                Content = page;

                Action show = () => { foreach (var r in refresh) r(); };
                radio.Changed += show;
                Closed += (o, e) => radio.Changed -= show;
                // Not asked for all the time like the rest: read once, when this opens.
                radio.Do(async () => { foreach (var item in radio.Model.Equalizer) await radio.Read(item); });
                show();
            }
        }
    }

    // THE FREQUENCY AS ON THE MAIN WINDOW'S LED (his request, 2026-12-25): the same box, font, sizes and colours as
    // FreqLedBezel in MainWindow.xaml - the dim all-segments 8s behind, MHz.kHz amber and the Hz white. Display only.
    internal sealed class FrequencyLed : Border
    {
        const string Point = " . ";                       // the spaces are drawn at half size, see MainWindow's LedPoint
        static readonly Brush Amber = Fixed("#FFB000"), White = Fixed("#F0F0F0");
        static Brush Fixed(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }

        readonly TextBlock _ghost = Layer(), _live = Layer();
        long _shown = -1;

        public FrequencyLed()
        {
            Height = 35; Background = Fixed("#080808"); BorderBrush = Fixed("#3A3A3A"); BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(4);
            ToolTip = "Frequency from the radio";
            _ghost.Foreground = Fixed("#1E1500");
            var inside = new Grid { Margin = new Thickness(4, 1, 4, 2) };
            inside.Children.Add(_ghost); inside.Children.Add(_live);
            Child = inside;
        }

        static TextBlock Layer()
        {
            return new TextBlock
            {
                FontFamily = new FontFamily(new Uri("pack://application:,,,/HolyLogger;component/"), "./Fonts/#DSEG7 Classic"),
                FontWeight = FontWeights.Bold, FontSize = 21, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4.5), TextAlignment = TextAlignment.Right
            };
        }

        /// <summary>14.034.000, up to 10.368.100.000 (his request), or dashes for 0: no radio. The box keeps its size, so a
        /// longer number has smaller digits; they stand on the same line, level with the "Hz".</summary>
        public void Show(long hz)
        {
            if (hz == _shown) return;
            _shown = hz;
            _ghost.FontSize = _live.FontSize = hz >= 1000000000 ? 16 : hz >= 100000000 ? 18.5 : 21;
            string big = hz > 0 ? (hz >= 1000000000 ? hz / 1000000000 + Point + (hz / 1000000 % 1000).ToString("000") : (hz / 1000000).ToString()) + Point + (hz / 1000 % 1000).ToString("000") : "--" + Point + "---", small = hz > 0 ? (hz % 1000).ToString("000") : "---";
            _ghost.Inlines.Clear(); _live.Inlines.Clear();
            Add(_ghost, new string((big + Point + small).Select(c => c == '.' || c == ' ' ? c : '8').ToArray()), null);
            Add(_live, big + Point, Amber);
            Add(_live, small, hz > 0 ? White : Amber);
        }

        static void Add(TextBlock t, string text, Brush colour)
        {
            foreach (char c in text)
            {
                var run = new System.Windows.Documents.Run(c.ToString());
                if (c == ' ') run.FontSize = t.FontSize / 2;
                if (colour != null) run.Foreground = colour;
                t.Inlines.Add(run);
            }
        }
    }

    // THE METER WITH ITS SCALE (his request, 2026-12-25): the numbers above, a line for each step, and the bar below them -
    // green up to S9, red over it. On transmit the same meter shows the SWR on the SWR's own scale.
    // The bar ends at the very edge, so the last number is written to the left of its line and not over it.
    internal sealed class RadioMeter : FrameworkElement
    {
        public const double Left = 4;
        const double BarTop = 24, BarHeight = 9;
        static readonly Brush Green = Fixed("#2E9E3F"), Over = Fixed("#D32F2F");
        // The empty bar: light green up to S9, light red over it (his request). See-through, so they suit both themes.
        static readonly Brush PaleGreen = Fixed("#552E9E3F"), PaleOver = Fixed("#55D32F2F");
        static Brush Fixed(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }

        MeterScale _scale; double _place;

        public void Show(MeterScale scale, int value)
        {
            _scale = scale; _place = scale.PlaceOf(value);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (_scale == null) return;
            Brush text = TryFindResource("TextBrush") as Brush ?? Brushes.Black;
            double wide = ActualWidth - Left, dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
            dc.DrawRectangle(PaleGreen, null, new Rect(Left, BarTop, wide * _scale.RedFrom, BarHeight));
            if (_scale.RedFrom < 1) dc.DrawRectangle(PaleOver, null, new Rect(Left + wide * _scale.RedFrom, BarTop, wide * (1 - _scale.RedFrom), BarHeight));
            double green = Math.Min(_place, _scale.RedFrom);
            if (green > 0) dc.DrawRectangle(Green, null, new Rect(Left, BarTop, wide * green, BarHeight));
            if (_place > green) dc.DrawRectangle(Over, null, new Rect(Left + wide * green, BarTop, wide * (_place - green), BarHeight));
            foreach (var m in _scale.Marks)
            {
                double x = Left + wide * m.Place;
                Brush ink = m.Place > _scale.RedFrom ? Over : text;
                dc.DrawRectangle(ink, null, new Rect(Math.Min(x - 0.75, ActualWidth - 1.5), m.Label != null ? BarTop - 5 : BarTop - 3, 1.5, m.Label != null ? 5 : 3));
                if (m.Label == null) continue;
                var t = new FormattedText(m.Label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 16, ink, dpi);
                dc.DrawText(t, new Point(Math.Max(0, Math.Min(ActualWidth - t.Width, x - t.Width / 2)), 0));
            }
        }
    }
}
