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
        readonly TextBlock _status, _where, _onAir;
        readonly ProgressBar _meter;
        readonly ComboBox _profiles;
        readonly Button _send, _save, _delete;
        ComboBox _pause;
        int _message = 1;
        bool _filling, _working;
        bool? _shownConnected;

        static readonly Brush LitBack = Frozen("#1565C0"), Red = Frozen("#C62828");
        static Brush Frozen(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }

        public SetupModel Model { get { return _model; } }

        public RadioSetupWindow(RadioSetupLink radio, Action stopOthers)
        {
            _radio = radio; _model = radio.Model; _files = new SetupProfiles(_model); _stopOthers = stopOthers;
            int count = _model.Groups.Max(g => g.Column) + 1;
            Title = "Radio Setup - " + _model.Name;
            Width = count * 370 + 30; Height = 990; MinWidth = count * 350 + 25; MinHeight = 500;
            FontSize = 16;
            SetResourceReference(BackgroundProperty, "WindowBg");
            SetResourceReference(ForegroundProperty, "TextBrush");

            var root = new DockPanel { Margin = new Thickness(12) };

            // ── the Setup Profiles, and Stop ──
            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(top, Dock.Top);
            var stop = MakeButton("STOP", StopAll, "Back to receive now", 120);
            stop.FontWeight = FontWeights.Bold; stop.Background = Red; stop.Foreground = Brushes.White; stop.Height = 40;
            DockPanel.SetDock(stop, Dock.Right);
            top.Children.Add(stop);
            var label = Text("Setup Profile"); label.FontWeight = FontWeights.Bold; label.Margin = new Thickness(0, 0, 8, 0);
            top.Children.Add(label);
            _delete = MakeButton("Delete", DeleteProfile, "Delete the chosen Setup Profile", 90);
            var saveAs = MakeButton("Save as...", () => SaveProfile(null), "Save the radio's settings as a new Setup Profile", 110);
            _save = MakeButton("Save", () => SaveProfile(Chosen), "Save the radio's settings into the chosen Setup Profile", 80);
            _send = MakeButton("Send to radio", SendProfile, "Set the radio as in the chosen Setup Profile", 140);
            _send.FontWeight = FontWeights.Bold;
            foreach (var b in new[] { _delete, saveAs, _save, _send }) { DockPanel.SetDock(b, Dock.Right); b.Height = 40; top.Children.Add(b); }
            _needRadio.Add(saveAs);
            _profiles = new ComboBox { FontSize = 16, Height = 40, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            _profiles.SelectionChanged += (s, e) => ShowProfileButtons();
            top.Children.Add(_profiles);
            root.Children.Add(top);

            // ── where the radio is ──
            var line = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(line, Dock.Top);
            _onAir = new TextBlock { Text = " ON AIR ", FontWeight = FontWeights.Bold, Background = Red, Foreground = Brushes.White, Visibility = Visibility.Hidden, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_onAir, Dock.Right);
            line.Children.Add(_onAir);
            _meter = new ProgressBar { Width = 200, Height = 14, Maximum = 255, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_meter, Dock.Right);
            line.Children.Add(_meter);
            _where = Text(""); _where.FontWeight = FontWeights.Bold; _where.FontSize = 18;
            line.Children.Add(_where);
            root.Children.Add(line);

            _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), MinHeight = 22 };
            DockPanel.SetDock(_status, Dock.Bottom);
            root.Children.Add(_status);

            var page = new Grid { Margin = new Thickness(0, 0, 6, 0) };
            var columns = new StackPanel[count];
            for (int i = 0; i < count; i++)
            {
                page.ColumnDefinitions.Add(new ColumnDefinition());
                columns[i] = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 5, 0, i == count - 1 ? 0 : 5, 0) };
                Grid.SetColumn(columns[i], i);
                page.Children.Add(columns[i]);
            }
            foreach (var g in _model.Groups) BuildGroup(Box(columns[g.Column], g.Title), g);
            if (_model.VoiceMessages > 0) BuildVoice(Box(columns[count - 1], "Voice messages in the radio"));
            root.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            Content = root;

            FillProfiles(null);
            _radio.Changed += ShowRadio;
            _radio.Said += Say;
            Closed += (s, e) => { _radio.Changed -= ShowRadio; _radio.Said -= Say; _radio.Stop(); };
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
            if (on) { b.Background = LitBack; b.Foreground = Brushes.White; }
            else { b.ClearValue(BackgroundProperty); b.ClearValue(ForegroundProperty); }
        }

        bool Fits(SetupItem item) { return _radio.Connected && !_working && item.When(_radio.State.Mode) && _radio.State.Get(item.Key).HasValue; }

        void Put(SetupItem item, int value) { _radio.Set(item.Key, value); ShowRadio(); }

        // Sliders and choices one under the other; switches and buttons that follow each other, two in a line.
        void BuildGroup(Panel p, SetupGroup g)
        {
            Panel pairs = null;
            foreach (object part in g.Parts)
            {
                var item = part as SetupItem;
                if (item != null && item.Kind != SetupKind.Switch)
                {
                    pairs = null;
                    if (item.Kind == SetupKind.Slider) Slide(p, item); else Choose(p, item);
                    continue;
                }
                if (pairs == null) pairs = Row(p, 2);
                if (item == null) { Once(pairs, (SetupAction)part); continue; }
                Toggle(pairs, item);
                if (item.Key == "Equalizer")
                {
                    var b = MakeButton("Set equalizer...", OpenEqualizer, "Set the mic equalizer");
                    _needRadio.Add(b);
                    pairs.Children.Add(b);
                }
            }
        }

        void Toggle(Panel p, SetupItem item)
        {
            var b = MakeButton(item.Name, () => Put(item, _radio.State.Get(item.Key) == 1 ? 0 : 1), item.Tip);
            _refresh.Add(() => { Light(b, _radio.State.Get(item.Key) == 1); b.IsEnabled = Fits(item); });
            p.Children.Add(b);
        }

        void Once(Panel p, SetupAction action)
        {
            var b = MakeButton(action.Text, () => { _radio.Run(action); ShowRadio(); }, action.Tip);
            if (action.Transmits) { b.BorderBrush = Red; b.BorderThickness = new Thickness(2); }
            _refresh.Add(() => b.IsEnabled = _radio.Connected && !_working && action.When(_radio.State));
            p.Children.Add(b);
        }

        void Slide(Panel p, SetupItem item)
        {
            var head = new DockPanel { Margin = new Thickness(2, 3, 2, 0) };
            var value = Text("");
            DockPanel.SetDock(value, Dock.Right);
            head.Children.Add(value);
            head.Children.Add(Text(item.Name));
            var s = MakeSlider(item, value, v => _radio.Set(item.Key, v), () => _filling);
            _refresh.Add(() =>
            {
                int? v = _radio.State.Get(item.Key);
                s.IsEnabled = Fits(item);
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
                box.IsEnabled = _radio.Connected && !_working && item.When(_radio.State.Mode);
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
                _refresh.Add(() => { Light(b, _message == n); b.IsEnabled = _radio.Connected && _radio.Voice == 0 && _radio.Recording == 0; });
            }
            var r = Row(p, _model.RecordVoice != null ? 3 : 2);
            var play = MakeButton("Play", () => _radio.PlayVoice(_message, false, 0), "TRANSMITS the message once");
            var repeat = MakeButton("Repeat", () => _radio.PlayVoice(_message, true, PauseSeconds), "TRANSMITS the message again and again, until STOP");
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
                bool can = _radio.Connected && !_working && _model.VoiceWhen(_radio.State.Mode) && _radio.Voice == 0;
                play.IsEnabled = repeat.IsEnabled = can && _radio.Recording == 0;
                record.IsEnabled = can;
                record.Content = _radio.Recording != 0 ? "Stop rec." : "Record";
                Light(play, _radio.Voice != 0 && !_radio.Repeating);
                Light(repeat, _radio.Voice != 0 && _radio.Repeating);
                Light(record, _radio.Recording != 0);
            });
        }

        int PauseSeconds { get { return _pause.SelectedItem is int ? (int)_pause.SelectedItem : 5; } }

        // ── what happens ──

        /// <summary>A message repeating or a profile on its way must go on while the window is minimized.</summary>
        public bool HasWorkInHand { get { return _working || _radio.Voice != 0 || _radio.Recording != 0; } }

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
            if (!_radio.Connected)
            {
                _where.Text = _radio.Problem ?? "Looking for the " + _model.Name + "...";
                _meter.Value = 0; _onAir.Visibility = Visibility.Hidden;
                if (changed) Say("");
                return;
            }
            _where.Text = (s.FrequencyHz / 1000.0).ToString("#,0.00", CultureInfo.InvariantCulture) + " kHz   " + s.Mode
                        + (s.Transmitting ? "   SWR" : "   " + _model.Signal(s.Meter));
            _meter.Value = Math.Min(255, s.Meter);
            _onAir.Visibility = s.Transmitting ? Visibility.Visible : Visibility.Hidden;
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
                FillProfiles(name);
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
}
