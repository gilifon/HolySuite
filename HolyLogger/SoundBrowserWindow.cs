using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace HolyLogger
{
    // THE SOUND BROWSER (his request, 2026-12-28). Windows' own Open window made him open it, pick a file, hear
    // it, and open it again for the next one. Here the folder's sounds are one list, and moving to a sound
    // plays it, like going through the pictures on a telephone. Every place that picks a sound file uses it:
    // the sound of a saved QSO, the three cluster alerts, the Msg keys, and PLAY.
    //
    // It plays on the speakers of whoever asked (Ask.Device). With none chosen there it is the Windows default
    // device, as for every alert - which on some PCs is the radio's own card. It never keys the radio.
    internal sealed class SoundBrowserWindow : Window
    {
        internal sealed class Ask
        {
            public string Title;
            public string Current;              // the one in use now: a path, a name from Names, or a Windows sound's file name
            public string Folder;               // where to open when Current is not a file
            public string Device;               // "" = the Windows default
            public string OkText = "OK";
            public bool OnAir;                  // OK sends it on the air: Enter alone must not do that
            public bool NewestFirst;            // recordings: the last one made is the one looked for
            public double Level = 1;
            public Func<short[], short[]> Prepare;      // how the caller changes the sound before playing it
            public IReadOnlyList<string> Names;         // sounds that are not files, listed before the Windows sounds
            public Func<string, string> FileOfName;     // the file a name plays, or null: then PlayName plays it
            public Action<string> PlayName;
        }

        internal sealed class Entry
        {
            public string Name { get; set; }
            public string Value;                // what is handed back
            public string Path;                 // null for a name
            public bool InUse { get; set; }
            public string Mark { get { return InUse ? "in use now" : string.Empty; } }
            public override string ToString() { return Name; }   // typing a letter goes to the name
        }

        private sealed class Place
        {
            public string Name, Folder;
            public override string ToString() { return Name; }
        }

        private readonly Ask _ask;
        private readonly ComboBox _places = new ComboBox { FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center };
        private readonly ListBox _list = new ListBox { FontSize = 16, MinHeight = 160 };
        private readonly TextBlock _status = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, MinHeight = 24, Margin = new Thickness(0, 8, 0, 0) };
        private readonly Button _previous, _play, _next, _ok;
        private readonly DispatcherTimer _wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        private bool _filling;
        private Entry _checked;                 // the last one that was read and can be played

        private readonly object _gate = new object();
        private volatile int _turn;             // moving on makes what is still being read out of date
        private volatile AudioClipPlayer _playing;

        // A folder he went to stays in the list of folders until HolyLogger closes.
        private static string _otherFolder;

        /// <summary>Lets him choose. Null when he cancelled; else a path, or a name (see Ask).</summary>
        internal static string Pick(Window owner, Ask ask)
        {
            var win = new SoundBrowserWindow(ask) { Owner = owner };
            return win.ShowDialog() == true ? win.Chosen : null;
        }

        internal string Chosen { get; private set; }
        internal ListBox List { get { return _list; } }
        internal string StatusText { get { return _status.Text; } }

        internal static string WindowsFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media"); }
        }

        internal SoundBrowserWindow(Ask ask)
        {
            _ask = ask;
            Title = ask.Title;
            Width = 600; Height = 620; MinWidth = 520; MinHeight = 430;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");
            _status.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var root = new DockPanel { Margin = new Thickness(14) };

            var how = new TextBlock
            {
                Text = "Move with the ↑ and ↓ keys, or click a sound, to hear it.",
                FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            };
            how.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            DockPanel.SetDock(how, Dock.Top);
            root.Children.Add(how);

            var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var label = new TextBlock { Text = "Folder:", FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var other = MakeKey("Other Folder...", "Choose another folder with WAV or MP3 files.", OtherFolder);
            other.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(label, Dock.Left);
            DockPanel.SetDock(other, Dock.Right);
            top.Children.Add(label);
            top.Children.Add(other);
            top.Children.Add(_places);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            _ok = MakeKey(ask.OkText, null, Accept);
            _ok.FontWeight = FontWeights.Bold;
            _ok.MinWidth = 120;
            _ok.IsDefault = !ask.OnAir;
            var cancel = MakeKey("Cancel", null, Close);
            cancel.IsCancel = true;
            cancel.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(_ok, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            bottom.Children.Add(_ok);
            bottom.Children.Add(cancel);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(bottom);

            DockPanel.SetDock(_status, Dock.Bottom);
            root.Children.Add(_status);

            _previous = MakeKey("◀ Previous", "Play the sound before this one.", () => Move(-1));
            _play = MakeKey("Play", "Play this sound again, or stop it. The Space key does the same.", PlayOrStop);
            _next = MakeKey("Next ▶", "Play the sound after this one.", () => Move(1));
            var keys = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Margin = new Thickness(0, 8, 0, 0) };
            _play.Margin = new Thickness(8, 0, 8, 0);
            keys.Children.Add(_previous);
            keys.Children.Add(_play);
            keys.Children.Add(_next);
            DockPanel.SetDock(keys, Dock.Bottom);
            root.Children.Add(keys);

            _list.ItemTemplate = Row();
            var line = new Style(typeof(ListBoxItem), TryFindResource(typeof(ListBoxItem)) as Style);
            line.Setters.Add(new Setter(ForegroundProperty, new DynamicResourceExtension("TextBrush")));
            line.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            var chosen = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };   // on light blue in both themes
            chosen.Setters.Add(new Setter(ForegroundProperty, System.Windows.Media.Brushes.Black));
            line.Triggers.Add(chosen);
            _list.ItemContainerStyle = line;
            _list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            _list.SelectionChanged += (s, e) => { if (!_filling) Selected(); };
            _list.PreviewKeyDown += ListKey;
            _list.PreviewMouseLeftButtonDown += ClickedAgain;
            root.Children.Add(_list);
            Content = root;

            _wait.Tick += (s, e) => { _wait.Stop(); PlaySelected(); };
            _places.SelectionChanged += (s, e) => { if (!_filling && _places.SelectedItem is Place p) ShowFolder(p.Folder); };

            FillPlaces();
            ShowFolder(StartFolder());

            Loaded += (s, e) => FocusSelected();
            Closed += (s, e) => { _wait.Stop(); StopSound(); };
            WindowBounds.Attach(this, "SoundBrowser");
        }

        private static Button MakeKey(string text, string tip, Action click)
        {
            var b = new Button { Content = text, MinWidth = 100, MinHeight = 34, Padding = new Thickness(10, 2, 10, 2), FontSize = 16, ToolTip = tip };
            b.Click += (s, e) => click();
            return b;
        }

        private static DataTemplate Row()
        {
            var row = new FrameworkElementFactory(typeof(DockPanel));
            var mark = new FrameworkElementFactory(typeof(TextBlock));
            mark.SetValue(DockPanel.DockProperty, Dock.Right);
            mark.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Mark"));
            mark.SetValue(TextBlock.FontStyleProperty, FontStyles.Italic);
            mark.SetValue(MarginProperty, new Thickness(12, 3, 6, 3));
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
            name.SetBinding(ToolTipProperty, new System.Windows.Data.Binding("Name"));
            name.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            name.SetValue(MarginProperty, new Thickness(4, 3, 0, 3));
            row.AppendChild(mark);
            row.AppendChild(name);
            return new DataTemplate { VisualTree = row };
        }

        // ── The folders ──

        private void FillPlaces()
        {
            _filling = true;
            _places.Items.Clear();
            AddPlace("Windows sounds", WindowsFolder);
            AddPlace("Audio Messages", AudioMessages.Folder);
            AddPlace("QSO Recordings", MainWindow.QsoDefaultFolder);
            AddPlace(null, _otherFolder);
            AddPlace(null, _ask.Folder);
            if (IsPath(_ask.Current)) AddPlace(null, FolderOf(_ask.Current));
            _filling = false;
        }

        private Place AddPlace(string name, string folder)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return null;
                var there = _places.Items.Cast<Place>().FirstOrDefault(p => Same(p.Folder, folder));
                if (there != null) return there;
                var place = new Place { Name = name ?? Named(folder), Folder = folder };
                _places.Items.Add(place);
                return place;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Its own name first: a long path would show only where it begins.
        private static string Named(string folder)
        {
            string last = Path.GetFileName(folder.TrimEnd('\\', '/'));
            return string.IsNullOrEmpty(last) ? folder : last + "  (" + folder + ")";
        }

        private string StartFolder()
        {
            string now = IsPath(_ask.Current) ? FolderOf(_ask.Current) : null;
            foreach (string folder in new[] { now, _ask.Folder, WindowsFolder })
                if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder)) return folder;
            return null;
        }

        private void OtherFolder()
        {
            StopSound();
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose a folder with WAV or MP3 files", ShowNewFolderButton = false })
            {
                if (_places.SelectedItem is Place p) dlg.SelectedPath = p.Folder;
                if (dlg.ShowDialog(new Win32Owner(this)) != System.Windows.Forms.DialogResult.OK) return;
                _otherFolder = dlg.SelectedPath;
            }
            AddPlace(null, _otherFolder);
            ShowFolder(_otherFolder);
            FocusSelected();
        }

        private sealed class Win32Owner : System.Windows.Forms.IWin32Window
        {
            public Win32Owner(Window w) { Handle = new System.Windows.Interop.WindowInteropHelper(w).Handle; }
            public IntPtr Handle { get; private set; }
        }

        internal void ShowFolder(string folder)
        {
            StopSound();
            _wait.Stop();
            var all = folder == null ? new List<Entry>() : Entries(folder, _ask);
            _filling = true;
            _places.SelectedItem = _places.Items.Cast<Place>().FirstOrDefault(p => Same(p.Folder, folder));
            _places.ToolTip = folder;
            _list.ItemsSource = all;
            _list.SelectedItem = all.FirstOrDefault(e => e.InUse);   // shown, not played: nothing sounds before he moves
            _filling = false;
            if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
            _status.Text = all.Count == 0 ? "No WAV or MP3 files in this folder. Choose another folder." : string.Empty;
            ShowKeys();
        }

        internal static List<Entry> Entries(string folder, Ask ask)
        {
            var all = new List<Entry>();
            bool windows = Same(folder, WindowsFolder);
            if (windows && ask.Names != null)
                all.AddRange(ask.Names.Select(n => new Entry { Name = n, Value = n }));
            try
            {
                var files = new DirectoryInfo(folder).EnumerateFiles()
                    .Where(f => IsSound(f.Name) && (f.Attributes & FileAttributes.Hidden) == 0);
                files = ask.NewestFirst ? files.OrderByDescending(f => f.LastWriteTimeUtc)
                                        : files.OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase);
                // The cluster alerts keep a Windows WAV by its file name alone, as they always have.
                all.AddRange(files.Select(f => new Entry
                {
                    Name = f.Name,
                    Path = f.FullName,
                    Value = windows && ask.Names != null && !Mp3File.IsMp3(f.Name) ? f.Name : f.FullName
                }));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }   // a folder that has gone, or is not his to read
            foreach (var e in all) e.InUse = string.Equals(e.Value, (ask.Current ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
            return all;
        }

        internal static bool IsSound(string name)
        {
            return name.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || Mp3File.IsMp3(name);
        }

        private static bool IsPath(string value)
        {
            try { return !string.IsNullOrWhiteSpace(value) && Path.IsPathRooted(value.Trim()); }
            catch (ArgumentException) { return false; }
        }

        private static string FolderOf(string file)
        {
            try { return Path.GetDirectoryName(file.Trim()); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        private static bool Same(string a, string b)
        {
            return a != null && b != null && string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }

        // ── Moving, and hearing ──

        internal void Move(int step)
        {
            int n = _list.Items.Count;
            if (n == 0) return;
            int to = _list.SelectedIndex < 0 ? 0 : Math.Max(0, Math.Min(n - 1, _list.SelectedIndex + step));
            if (to == _list.SelectedIndex) return;
            _list.SelectedIndex = to;
            FocusSelected();
        }

        private void FocusSelected()
        {
            if (_list.SelectedItem == null) { _list.Focus(); return; }
            _list.ScrollIntoView(_list.SelectedItem);
            _list.UpdateLayout();
            var row = _list.ItemContainerGenerator.ContainerFromItem(_list.SelectedItem) as ListBoxItem;
            if (row != null) row.Focus(); else _list.Focus();
        }

        private void ListKey(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Up: case Key.Left: Move(-1); break;
                case Key.Down: case Key.Right: Move(1); break;
                case Key.Space: PlayOrStop(); break;
                default: return;
            }
            e.Handled = true;
        }

        // A click on the sound that is already chosen changes nothing in the list, and must still play it.
        private void ClickedAgain(object sender, MouseButtonEventArgs e)
        {
            var row = ItemsControl.ContainerFromElement(_list, e.OriginalSource as DependencyObject) as ListBoxItem;
            if (row != null && row.IsSelected) { _wait.Stop(); PlaySelected(); }
        }

        // A short wait: with the arrow key held down the list runs, and only where it stops is played.
        private void Selected()
        {
            StopSound();
            _status.Text = string.Empty;
            ShowKeys();
            _wait.Stop();
            if (_list.SelectedItem != null) _wait.Start();
        }

        private void PlayOrStop()
        {
            if (_playing != null) { StopSound(); ShowKeys(); return; }
            if (_list.SelectedItem == null) Move(1);
            else { _wait.Stop(); PlaySelected(); }
        }

        private void StopSound()
        {
            _turn++;
            var p = _playing;
            _playing = null;
            if (p != null) p.Stop();
        }

        private void PlaySelected()
        {
            var entry = _list.SelectedItem as Entry;
            StopSound();
            if (entry == null) return;
            int mine = _turn;
            _status.Text = "Opening...";

            // Reading an MP3, a long recording or a file on a cloud drive takes time: never on the window's thread.
            Task.Run(() =>
            {
                try
                {
                    lock (_gate)
                    {
                        if (mine != _turn) return;
                        string path = entry.Path ?? (_ask.FileOfName != null ? _ask.FileOfName(entry.Value) : null);
                        if (path == null && entry.Path == null)
                        {
                            Say(mine, () => { _checked = entry; if (_ask.PlayName != null) _ask.PlayName(entry.Value); _status.Text = entry.Name; });
                            return;
                        }

                        short[] samples; int rate;
                        if (!AudioMessages.Load(path, out samples, out rate) || samples.Length == 0)
                        {
                            Say(mine, () => _status.Text = "This file cannot be played. Most likely it is damaged, or not a real sound file. Choose another one.");
                            return;
                        }
                        if (mine != _turn) return;
                        double seconds = samples.Length / (double)rate;
                        if (_ask.Prepare != null) samples = _ask.Prepare(samples);

                        string error;
                        var player = AudioClipPlayer.Start(samples, rate, WaveOutPlayer.ResolveDeviceId(_ask.Device), _ask.Level, 0,
                            () => Say(mine, () => { _playing = null; }), out error);
                        _playing = player;
                        if (mine != _turn && player != null) { player.Stop(); if (_playing == player) _playing = null; return; }
                        Say(mine, () =>
                        {
                            _checked = entry;
                            _status.Text = player == null
                                ? "The sound could not be played. Most likely the speakers are not connected."
                                : entry.Name + "  (" + Length(seconds) + ")";
                        });
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        // On the window's thread, and only if he has not moved on since.
        private void Say(int turn, Action what)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (turn != _turn) return;
                what();
                ShowKeys();
            }));
        }

        internal static string Length(double seconds)
        {
            if (seconds < 10) return seconds.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " seconds";
            int s = (int)Math.Round(seconds);
            return s < 60 ? s + " seconds" : s / 60 + ":" + (s % 60).ToString("00") + " minutes";
        }

        private void ShowKeys()
        {
            var entry = _list.SelectedItem as Entry;
            int at = _list.SelectedIndex, n = _list.Items.Count;
            _previous.IsEnabled = at > 0;
            _next.IsEnabled = n > 0 && at < n - 1;
            _play.IsEnabled = n > 0;
            _play.Content = _playing != null ? "Stop" : "Play";
            // Only a sound that was read and can be played - or the one in use, which changes nothing.
            _ok.IsEnabled = entry != null && (entry == _checked || (entry.InUse && !_ask.OnAir));
        }

        private void Accept()
        {
            var entry = _list.SelectedItem as Entry;
            if (entry == null) return;
            Chosen = entry.Value;
            StopSound();
            DialogResult = true;
        }
    }
}
