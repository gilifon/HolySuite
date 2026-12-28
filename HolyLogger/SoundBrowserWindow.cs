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
            public string Where;                // the folder, shown when the list is from many folders
            public string Mark { get { return InUse ? "in use now" : Where ?? string.Empty; } }
            public string Tip { get { return Where != null ? Path : Name; } }
            public override string ToString() { return Name; }   // typing a letter goes to the name
        }

        private sealed class Place
        {
            public string Name, Folder;
            public bool Mine;                   // not a folder: what Find My Sounds found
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

        // What Find My Sounds found is kept until HolyLogger closes: the next Browse need not search again.
        private static List<string> _mine;
        private volatile int _search;           // a new search, another folder or closing ends the one that runs
        private readonly TextBlock _found = new TextBlock { FontSize = 16, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        // Moves while the disks are searched: the words alone were not noticed.
        private readonly ProgressBar _busy = new ProgressBar { Height = 14, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed };
        private readonly Button _find;
        private bool _searching;

        // Which kinds the list shows (his request): kept until HolyLogger closes. Never none of them.
        private static bool _showMp3 = true, _showWav = true;
        private readonly CheckBox _mp3 = KindBox("MP3"), _wav = KindBox("WAV");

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
        // What the Setup Wizard lights, one after the other.
        internal FrameworkElement WizFolders { get; private set; }
        internal FrameworkElement WizKinds { get; private set; }
        internal FrameworkElement WizKeys { get; private set; }
        internal FrameworkElement WizButtons { get; private set; }
        internal string StatusText { get { return _status.Text; } }

        internal static string WindowsFolder
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media"); }
        }

        internal SoundBrowserWindow(Ask ask)
        {
            _ask = ask;
            Title = ask.Title;
            Width = 680; Height = 680; MinWidth = 600; MinHeight = 500;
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
            _find = MakeKey("Find My Sounds", "Find the MP3 files on this computer, and the WAV files in Music, Documents, Desktop and Downloads.", FindMine);
            _find.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(_find, Dock.Right);
            top.Children.Add(label);
            top.Children.Add(_find);
            top.Children.Add(other);
            top.Children.Add(_places);
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);
            WizFolders = top;

            var kindsRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var show = new TextBlock { Text = "Show:", FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
            show.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            kindsRow.Children.Add(show);
            kindsRow.Children.Add(_mp3);
            kindsRow.Children.Add(_wav);
            _mp3.IsChecked = _showMp3;
            _wav.IsChecked = _showWav;
            _mp3.Click += (s, e) => KindClicked(_wav);
            _wav.Click += (s, e) => KindClicked(_mp3);
            DockPanel.SetDock(kindsRow, Dock.Top);
            root.Children.Add(kindsRow);
            WizKinds = kindsRow;
            _found.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            DockPanel.SetDock(_found, Dock.Top);
            root.Children.Add(_found);
            DockPanel.SetDock(_busy, Dock.Top);
            root.Children.Add(_busy);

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
            WizButtons = bottom;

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
            WizKeys = keys;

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
            _places.SelectionChanged += (s, e) => { if (!_filling && _places.SelectedItem is Place p) { if (p.Mine) ShowMine(); else ShowFolder(p.Folder); } };

            FillPlaces();
            ShowFolder(StartFolder());

            Loaded += (s, e) => FocusSelected();
            Closed += (s, e) => { _search++; _wait.Stop(); StopSound(); };
            WindowBounds.Attach(this, "SoundBrowser");
        }

        private static CheckBox KindBox(string kind)
        {
            // The kind in bold: he did not notice the boxes without it.
            var text = new TextBlock();
            text.Inlines.Add(new System.Windows.Documents.Run(kind) { FontWeight = FontWeights.Bold });
            text.Inlines.Add(new System.Windows.Documents.Run(" files"));
            var box = new CheckBox { Content = text, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 24, 0) };
            box.SetResourceReference(ForegroundProperty, "TextBrush");
            return box;
        }

        // With both unticked the list would be empty for no reason: taking one off puts the other one on.
        private void KindClicked(CheckBox other)
        {
            if (_mp3.IsChecked != true && _wav.IsChecked != true) other.IsChecked = true;
            _showMp3 = _mp3.IsChecked == true;
            _showWav = _wav.IsChecked == true;
            var place = _places.SelectedItem as Place;
            if (place == null) return;
            if (!place.Mine) { ShowFolder(place.Folder); return; }
            StopSound();
            _wait.Stop();
            _status.Text = string.Empty;
            _filling = true;
            ((System.Windows.Data.ListCollectionView)_list.ItemsSource).Refresh();   // a search that runs goes on
            _filling = false;
            ShowFound();
            ShowKeys();
        }

        internal static bool Shown(string file, bool mp3, bool wav)
        {
            return Mp3File.IsMp3(file) ? mp3 : wav;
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
            name.SetBinding(ToolTipProperty, new System.Windows.Data.Binding("Tip"));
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
            if (_mine != null) MinePlace();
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

        // ── Find My Sounds ──

        private Place MinePlace()
        {
            var place = _places.Items.Cast<Place>().FirstOrDefault(p => p.Mine);
            if (place == null) _places.Items.Add(place = new Place { Name = "My sounds", Mine = true });
            return place;
        }

        private Entry FoundEntry(string file)
        {
            return new Entry
            {
                Name = Path.GetFileName(file), Path = file, Value = file,
                Where = Path.GetFileName(Path.GetDirectoryName(file)),
                InUse = string.Equals(file, (_ask.Current ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)
            };
        }

        private System.Collections.ObjectModel.ObservableCollection<Entry> StartMine(IEnumerable<string> files)
        {
            StopSound();
            _wait.Stop();
            _search++;
            var all = new System.Collections.ObjectModel.ObservableCollection<Entry>(files.Select(FoundEntry));
            _filling = true;
            _places.SelectedItem = MinePlace();
            _places.ToolTip = null;
            // No groups with a title here: WPF's list fell over (a null in VirtualizingStackPanel) when a group was
            // still empty. AddFound keeps the MP3 files first, and the two boxes divide the list.
            var view = new System.Windows.Data.ListCollectionView(all);
            view.Filter = e => Shown(((Entry)e).Name, _showMp3, _showWav);
            _list.ItemsSource = view;
            _list.SelectedItem = all.FirstOrDefault(e => e.InUse);
            _filling = false;
            if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
            _status.Text = string.Empty;
            _found.Visibility = Visibility.Visible;
            Searching(false);
            ShowKeys();
            return all;
        }

        private void ShowMine()
        {
            if (_mine == null) { FindMine(); return; }
            StartMine(_mine);
            ShowFound();
        }

        private void Searching(bool on)
        {
            _searching = on;
            _find.IsEnabled = !on;
            _busy.IsIndeterminate = on;
            _busy.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _found.FontWeight = on ? FontWeights.Bold : FontWeights.Normal;
        }

        private void ShowFound()
        {
            int n = _list.Items.Count;
            _found.Text = !_searching ? HowMany(n) : n == 0 ? "Searching..." : "Searching... " + HowMany(n) + " You can listen meanwhile.";
        }

        internal static string HowMany(int n)
        {
            return n == 0 ? "No sounds were found." : n == 1 ? "1 sound found." : n + " sounds found.";
        }

        // The list fills while the search runs, and he can listen meanwhile.
        internal void FindMine()
        {
            var all = StartMine(new string[0]);
            int mine = _search;
            Searching(true);
            ShowFound();
            _list.Focus();

            var files = new List<string>();
            int mp3s = 0;
            var worker = new System.Threading.Thread(() =>
            {
                try
                {
                    SoundFinder.Search(() => mine != _search, here => InSearch(mine, () =>
                    {
                        foreach (string f in here)
                        {
                            int at = Mp3File.IsMp3(f) ? mp3s++ : files.Count;   // MP3 first, then WAV
                            files.Insert(at, f);
                            all.Insert(at, FoundEntry(f));
                        }
                        ShowFound();
                        ShowKeys();
                    }));
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                InSearch(mine, () => { _mine = files; Searching(false); ShowFound(); });
            });
            worker.IsBackground = true;
            worker.Priority = System.Threading.ThreadPriority.BelowNormal;
            worker.Name = "SoundFinder";
            worker.Start();
        }

        private void InSearch(int turn, Action what)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => { if (turn == _search) what(); }));
        }

        internal void ShowFolder(string folder)
        {
            StopSound();
            _wait.Stop();
            _search++;
            Searching(false);
            _found.Visibility = Visibility.Collapsed;
            var all = folder == null ? new List<Entry>() : Entries(folder, _ask).Where(e => e.Path == null || Shown(e.Name, _showMp3, _showWav)).ToList();
            _filling = true;
            _places.SelectedItem = _places.Items.Cast<Place>().FirstOrDefault(p => Same(p.Folder, folder));
            _places.ToolTip = folder;
            _list.ItemsSource = all;
            _list.SelectedItem = all.FirstOrDefault(e => e.InUse);   // shown, not played: nothing sounds before he moves
            _filling = false;
            if (_list.SelectedItem != null) _list.ScrollIntoView(_list.SelectedItem);
            _status.Text = all.Count == 0 ? "No " + (!_showWav ? "MP3" : !_showMp3 ? "WAV" : "WAV or MP3") + " files in this folder. Choose another folder." : string.Empty;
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
