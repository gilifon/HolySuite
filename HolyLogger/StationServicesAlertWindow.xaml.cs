using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using HolyParser;

namespace HolyLogger
{
    public partial class StationServicesAlertWindow : Window
    {
        // Only the two calls we need — no AttachThreadInput (that caused the deadlock).
        // SetFocus is safe without AttachThreadInput because this window lives on the same
        // UI thread as the caller, so no cross-thread synchronisation is required.
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr hWnd);

        public StationServicesAlertWindow(
            string callsign,
            bool eqslOk, string eqslMsg,
            bool lotwOk, string lotwMsg,
            bool qrzOk,  string qrzMsg,
            bool clublogOk, string clublogMsg)
        {
            InitializeComponent();

            TB_Callsign.Text = callsign;

            bool allOk = eqslOk && lotwOk && qrzOk && clublogOk;
            TB_SubHeader.Text = allOk
                ? "All services are configured for this callsign."
                : "One or more services need attention for this callsign.";
            TB_SubHeader.Foreground = allOk
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2E7D32"))
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#B35C00"));

            AddServiceRow("eQSL",        eqslOk, eqslMsg, isLast: false);
            AddServiceRow("LoTW",        lotwOk, lotwMsg, isLast: false);
            AddServiceRow("QRZ Logbook", qrzOk,  qrzMsg,  isLast: false);
            AddServiceRow("Club Log",    clublogOk, clublogMsg, isLast: true);

            // Hook Win32 messages so WM_KEYDOWN/Escape is caught at the OS level,
            // bypassing any WPF focus-routing issues entirely.
            SourceInitialized += (s, e) =>
            {
                var src = PresentationSource.FromVisual(this) as HwndSource;
                src?.AddHook(WndHook);
            };

            // Pull Win32 keyboard focus onto this HWND as soon as the window is painted.
            ContentRendered += (s, e) => GrabFocus();

            // Re-assert on every activation (e.g. user alt-tabs back).
            Activated += (s, e) => GrabFocus();
        }

        // Moves Win32 keyboard focus to this dialog's HWND so WM_KEYDOWN is delivered here.
        // SetFocus alone (no AttachThreadInput) is sufficient because this window is on the
        // same thread as the caller.
        private void GrabFocus()
        {
            try
            {
                Activate();
                IntPtr h = new WindowInteropHelper(this).Handle;
                if (h == IntPtr.Zero) return;
                SetForegroundWindow(h);
                SetFocus(h);
                Keyboard.Focus(Btn_Close);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104, VK_ESCAPE = 0x1B.
        // Fires whenever our HWND receives a keydown — catches Escape before WPF sees it.
        private IntPtr WndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if ((msg == 0x0100 || msg == 0x0104) && (int)wParam == 0x1B)
            {
                handled = true;
                Dispatcher.BeginInvoke(new Action(Close));
            }
            return IntPtr.Zero;
        }

        // Belt-and-suspenders WPF layer.
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
        }

        private void Btn_Close_Click(object sender, RoutedEventArgs e) => Close();

        private void AddServiceRow(string name, bool ok, string message, bool isLast)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, isLast ? 4 : 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var circle = new Ellipse
            {
                Width = 22, Height = 22,
                Fill = ok
                    ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34A853"))
                    : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F9A825")),
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 0, 0)
            };
            Grid.SetColumn(circle, 0);
            row.Children.Add(circle);

            var icon = new Viewbox
            {
                Width = 14, Height = 14,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(4, 6, 0, 0)
            };
            var path = new Path
            {
                Stretch = Stretch.Uniform,
                Fill = Brushes.White,
                Data = ok
                    ? Geometry.Parse("M9 16.17L4.83 12l-1.42 1.41L9 19 21 7l-1.41-1.41z")
                    : Geometry.Parse("M1 21h22L12 2 1 21zm12-3h-2v-2h2v2zm0-4h-2v-4h2v4z")
            };
            icon.Child = path;
            Grid.SetColumn(icon, 0);
            row.Children.Add(icon);

            var textPanel = new StackPanel();
            textPanel.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeManager.Brush("AccentBrush")
            });
            textPanel.Children.Add(new TextBlock
            {
                Text = message,
                FontSize = 16,
                Foreground = ThemeManager.Brush("MutedTextBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });
            Grid.SetColumn(textPanel, 1);
            row.Children.Add(textPanel);

            ServicesPanel.Children.Add(row);

            if (!isLast)
            {
                ServicesPanel.Children.Add(new Separator
                {
                    Background = ThemeManager.Brush("GridLine"),
                    Margin = new Thickness(0, 0, 0, 12),
                    Height = 1
                });
            }
        }
    }

    // ── CHECK MY SETTINGS ─────────────────────────────────────────────────────────────────────────
    //
    // His design, 2026-12-14: one report of what is set and what is not, a box for each subject. Only
    // "Station and log" holds settings that MUST be set (his list: callsign, operator, locator, a log
    // for that callsign); everything else is in use, started but not finished, or not used - all fine.
    // It is a report and a warning: it blocks nothing and writes no setting of its own.
    // Kept in this file, beside the services check it grew from, while VS holds the .csproj.
    internal enum CheckMark { Ready, MustSet, NotFinished, NotUsed }

    // Where a row's Set button goes (MainWindow.GoToSetting).
    internal enum CheckGoTo { Callsign, Operator, Locator, Log, Radio, CwVia, Lotw, Eqsl, Qrz, Clublog, SoundIn, SoundOut, Backup, Layout, Cluster, CwMacros, SsbMessages }

    internal class CheckRow
    {
        public string Name, Text;
        public CheckMark Mark;
        public CheckGoTo GoTo;
        // The radio is off. The title bar's "!" is up for this too (his answer, 2026-12-14).
        public bool RadioOff;
    }

    internal class CheckSubject
    {
        public string Title;
        public List<CheckRow> Rows = new List<CheckRow>();
        public int Must => Rows.Count(r => r.Mark == CheckMark.MustSet);
        public int NotFinished => Rows.Count(r => r.Mark == CheckMark.NotFinished);

        // The one word for the whole box: its worst row, or Optional when nothing in it is in use.
        public CheckMark Mark => Must > 0 ? CheckMark.MustSet
                               : NotFinished > 0 ? CheckMark.NotFinished
                               : Rows.Any(r => r.Mark == CheckMark.Ready) ? CheckMark.Ready : CheckMark.NotUsed;
        public string Badge => Must > 0 ? Must + " must be set"
                             : NotFinished > 0 ? NotFinished + " not ready"
                             : Mark == CheckMark.Ready ? "Ready" : "Optional";
    }

    // How things stand now, read by MainWindow.ReadSettingsFacts. Plain values, so the rules below are
    // tested without a window, a radio or a database.
    internal class SettingsFacts
    {
        public string Callsign, Operator, Locator, LogName;
        public bool LogOpen, LogFitsCallsign;

        public bool CatOn, RadioOnline, RadioKeysCw;
        public string RadioName;
        public bool CwByPort, CwPortPresent;
        public string CwPort;

        public bool UseLotw, LotwSeveral;
        public string LotwLocation;
        public bool UseEqsl, EqslAccount;
        public bool UseQrz, QrzKey, QrzKeyValid;
        public bool UseClublog, ClublogLogin;

        public string SoundIn, SoundOut;             // empty = the Windows default
        public bool SoundInPresent, SoundOutPresent;

        public string BackupFolder;
        public bool? BackupFolderFound;              // null = still looking
        public string BackupFolder2;                 // the second extra folder, the same way
        public bool? BackupFolder2Found;

        public string Layout;                        // "Factory", "Mine", "Mine2", "Seen", or empty: never looked at
        public bool MyLayoutSaved, ClusterReviewed;
        public bool RadioChosen;             // a radio is set up in OmniRig, connected now or not
        public bool CwMacrosReviewed, OwnCwMacros, SsbReviewed, OwnSsbMessages;
    }

    internal static class SettingsCheck
    {
        // The must-set rows alone: cheap enough for every letter typed, and the same rule for the
        // orange button on the main window as for the report.
        internal static CheckSubject Station(SettingsFacts f)
        {
            var s = new CheckSubject { Title = "Station and log" };
            string call = (f.Callsign ?? string.Empty).Trim(), oper = (f.Operator ?? string.Empty).Trim(),
                   grid = (f.Locator ?? string.Empty).Trim();

            Add(s, "My callsign", CheckGoTo.Callsign, call.Length > 0 ? CheckMark.Ready : CheckMark.MustSet,
                call.Length > 0 ? call : "Must be set");
            Add(s, "Operator", CheckGoTo.Operator, oper.Length > 0 ? CheckMark.Ready : CheckMark.MustSet,
                oper.Length > 0 ? oper : "Must be set");

            bool gridOk = grid.Length > 0 && MaidenheadLocator.IsValidLocator(grid);
            Add(s, "My locator", CheckGoTo.Locator, gridOk ? CheckMark.Ready : CheckMark.MustSet,
                grid.Length == 0 ? "Must be set" : gridOk ? grid : grid + " is not a locator");

            bool logOk = f.LogOpen && f.LogFitsCallsign;
            Add(s, "Open log", CheckGoTo.Log, logOk ? CheckMark.Ready : CheckMark.MustSet,
                !f.LogOpen ? "No log is open"
                : !f.LogFitsCallsign ? "The open log is not for " + (call.Length > 0 ? call : "your callsign")
                : string.IsNullOrWhiteSpace(f.LogName) ? "Open" : f.LogName);
            return s;
        }

        internal static List<CheckSubject> Build(SettingsFacts f)
        {
            var all = new List<CheckSubject> { Station(f) };
            string call = (f.Callsign ?? string.Empty).Trim();
            string forCall = call.Length > 0 ? call : "your callsign";

            var radio = new CheckSubject { Title = "Radio" };
            string rig = string.IsNullOrWhiteSpace(f.RadioName) ? "The radio" : f.RadioName.Trim();
            // TURNED OFF, WITH A RADIO SET UP IN OMNIRIG (his report, 2026-12-14: he disconnected his radio and no
            // "!" came). "Not used" is for a man with no radio there.
            if (!f.CatOn) Add(radio, "Radio connection", CheckGoTo.Radio, f.RadioChosen ? CheckMark.NotFinished : CheckMark.NotUsed,
                f.RadioChosen ? "Turned off" : "Not used");
            else if (f.RadioOnline) Add(radio, "Radio connection", CheckGoTo.Radio, CheckMark.Ready, rig + " is connected");
            else Add(radio, "Radio connection", CheckGoTo.Radio, CheckMark.NotFinished, rig + " is off or not answering").RadioOff = true;

            if (f.CwByPort)
            {
                string port = (f.CwPort ?? string.Empty).Trim();
                if (port.Length == 0) Add(radio, "CW sending", CheckGoTo.CwVia, CheckMark.NotFinished, "No keying port is chosen");
                else if (!f.CwPortPresent) Add(radio, "CW sending", CheckGoTo.CwVia, CheckMark.NotFinished, port + " is not on this computer now");
                else Add(radio, "CW sending", CheckGoTo.CwVia, CheckMark.Ready, "By " + port);
            }
            else if (!f.CatOn) Add(radio, "CW sending", CheckGoTo.CwVia, CheckMark.NotUsed, "Needs the radio connection");
            // SET, BUT THE RADIO IS OFF (his report, 2026-12-14): the gray dash looked as if he had
            // never set it. "!" and what it is set to.
            else if (!f.RadioOnline) Add(radio, "CW sending", CheckGoTo.CwVia, CheckMark.NotFinished, "By CAT, but the radio is off or not answering").RadioOff = true;
            else if (f.RadioKeysCw) Add(radio, "CW sending", CheckGoTo.CwVia, CheckMark.Ready, "By the radio's CAT");
            else Add(radio, "CW sending", CheckGoTo.CwVia, CheckMark.NotUsed, "Not possible by CAT on this radio");
            all.Add(radio);

            var up = new CheckSubject { Title = "Upload services" };
            if (!f.UseLotw) Add(up, "LoTW", CheckGoTo.Lotw, CheckMark.NotUsed, "Not used");
            else if (f.LotwSeveral) Add(up, "LoTW", CheckGoTo.Lotw, CheckMark.NotFinished, "Choose the TQSL location for " + forCall);
            else if (string.IsNullOrWhiteSpace(f.LotwLocation)) Add(up, "LoTW", CheckGoTo.Lotw, CheckMark.NotFinished, "No TQSL location for " + forCall);
            else Add(up, "LoTW", CheckGoTo.Lotw, CheckMark.Ready, "Ready for " + forCall);

            if (!f.UseEqsl) Add(up, "eQSL", CheckGoTo.Eqsl, CheckMark.NotUsed, "Not used");
            else if (!f.EqslAccount) Add(up, "eQSL", CheckGoTo.Eqsl, CheckMark.NotFinished, "No account for " + forCall);
            else Add(up, "eQSL", CheckGoTo.Eqsl, CheckMark.Ready, "Ready for " + forCall);

            if (!f.UseQrz) Add(up, "QRZ Logbook", CheckGoTo.Qrz, CheckMark.NotUsed, "Not used");
            else if (!f.QrzKey) Add(up, "QRZ Logbook", CheckGoTo.Qrz, CheckMark.NotFinished, "No API key");
            else if (!f.QrzKeyValid) Add(up, "QRZ Logbook", CheckGoTo.Qrz, CheckMark.NotFinished, "The API key was not accepted yet");
            else Add(up, "QRZ Logbook", CheckGoTo.Qrz, CheckMark.Ready, "Ready");

            if (!f.UseClublog) Add(up, "Club Log", CheckGoTo.Clublog, CheckMark.NotUsed, "Not used");
            else if (!f.ClublogLogin) Add(up, "Club Log", CheckGoTo.Clublog, CheckMark.NotFinished, "No e-mail or password");
            else Add(up, "Club Log", CheckGoTo.Clublog, CheckMark.Ready, "Ready");
            all.Add(up);

            var sound = new CheckSubject { Title = "Sound" };
            string sin = (f.SoundIn ?? string.Empty).Trim(), sout = (f.SoundOut ?? string.Empty).Trim();
            if (sin.Length == 0) Add(sound, "Sound from radio", CheckGoTo.SoundIn, CheckMark.NotUsed, "Not chosen");
            else if (!f.SoundInPresent) Add(sound, "Sound from radio", CheckGoTo.SoundIn, CheckMark.NotFinished, sin + " is not connected");
            else Add(sound, "Sound from radio", CheckGoTo.SoundIn, CheckMark.Ready, sin);
            if (sout.Length == 0) Add(sound, "Alerts play on", CheckGoTo.SoundOut, CheckMark.Ready, "System default");
            else if (!f.SoundOutPresent) Add(sound, "Alerts play on", CheckGoTo.SoundOut, CheckMark.NotFinished, sout + " is not connected");
            else Add(sound, "Alerts play on", CheckGoTo.SoundOut, CheckMark.Ready, sout);
            all.Add(sound);

            // So he knows he can have macros and messages of his own (his request, 2026-12-14). Having some
            // already says he does.
            var macros = new CheckSubject { Title = "Macros and messages" };
            Add(macros, "CW macros", CheckGoTo.CwMacros, f.OwnCwMacros || f.CwMacrosReviewed ? CheckMark.Ready : CheckMark.NotFinished,
                f.OwnCwMacros ? "Your own" : f.CwMacrosReviewed ? "Reviewed" : "Not reviewed yet");
            Add(macros, "SSB messages", CheckGoTo.SsbMessages, f.OwnSsbMessages || f.SsbReviewed ? CheckMark.Ready : CheckMark.NotFinished,
                f.OwnSsbMessages ? "Your own" : f.SsbReviewed ? "Reviewed" : "Not reviewed yet");
            all.Add(macros);

            var backup = new CheckSubject { Title = "Backup" };
            string folder = (f.BackupFolder ?? string.Empty).Trim();
            if (folder.Length == 0) Add(backup, "Extra backup folder", CheckGoTo.Backup, CheckMark.NotUsed, "Not used");   // his choice, not something missing
            else if (f.BackupFolderFound == false) Add(backup, "Extra backup folder", CheckGoTo.Backup, CheckMark.NotFinished, "Cannot save now to " + folder);
            else Add(backup, "Extra backup folder", CheckGoTo.Backup, CheckMark.Ready, folder);
            // The second one is listed only when he has chosen it.
            string folder2 = (f.BackupFolder2 ?? string.Empty).Trim();
            if (folder2.Length > 0)
                Add(backup, "Second backup folder", CheckGoTo.Backup, f.BackupFolder2Found == false ? CheckMark.NotFinished : CheckMark.Ready,
                    f.BackupFolder2Found == false ? "Cannot save now to " + folder2 : folder2);
            all.Add(backup);

            // LOOKED AT ONCE (his request, 2026-12-14): the program works without it, but he should know
            // that there are layouts, and which spots the cluster shows. A saved My Layout is proof.
            var windows = new CheckSubject { Title = "Windows and cluster" };
            string layout = f.Layout == "Factory" ? "Factory Layout"
                          : MainWindow.IsMyLayout(f.Layout) ? "My Layout " + MainWindow.NumberOf(f.Layout)
                          : f.MyLayoutSaved ? "My Layout"
                          : !string.IsNullOrEmpty(f.Layout) ? "Reviewed" : null;
            Add(windows, "Window layout", CheckGoTo.Layout, layout != null ? CheckMark.Ready : CheckMark.NotFinished, layout ?? "Not reviewed yet");
            Add(windows, "Cluster settings", CheckGoTo.Cluster, f.ClusterReviewed ? CheckMark.Ready : CheckMark.NotFinished,
                f.ClusterReviewed ? "Reviewed" : "Not reviewed yet");
            all.Add(windows);
            return all;
        }

        private static CheckRow Add(CheckSubject s, string name, CheckGoTo go, CheckMark mark, string text)
        {
            var row = new CheckRow { Name = name, GoTo = go, Mark = mark, Text = text };
            s.Rows.Add(row);
            return row;
        }

        // Settings turned on and not ready, for the title bar's "!". radioToo: a radio that is off counts.
        internal static int NotReady(List<CheckSubject> all, bool radioToo)
            => all.Sum(s => s.Rows.Count(r => r.Mark == CheckMark.NotFinished && (radioToo || !r.RadioOff)));

        internal static string FlagTip(int must, int open)
            => must > 0 ? (must == 1 ? "1 setting" : must + " settings") + " must be set before you log. Click to see."
             : open == 0 ? "All settings are ready. Click to see."
             : (open == 1 ? "1 setting is" : open + " settings are") + " not ready. Click to see.";

        // All the boxes in one line, for the top of the window.
        internal static string Headline(List<CheckSubject> all, out CheckMark mark)
        {
            int must = all.Sum(s => s.Must), open = all.Sum(s => s.NotFinished);
            mark = must > 0 ? CheckMark.MustSet : open > 0 ? CheckMark.NotFinished : CheckMark.Ready;
            return must > 0 ? must + " must be set before you log"
                 : open > 0 ? "Ready to log, " + open + " not ready" : "Ready to log";
        }
    }

    // The report's window. Not modal: he goes to a setting and comes back, and it reads everything
    // again each time it is in front.
    internal class CheckSettingsWindow : Window
    {
        private readonly Func<SettingsFacts> _read;
        private readonly Action<CheckGoTo> _go;
        private readonly Func<string> _radioNow;
        private readonly Grid _boxes;
        // One place per box, kept while the box in it is painted anew: the Setup Wizard's light stands on it.
        private readonly Dictionary<string, Decorator> _slots = new Dictionary<string, Decorator>();
        private readonly ContentControl _head;
        private readonly System.Windows.Threading.DispatcherTimer _radioWatch;
        private string _radioWas;
        private string _shown;          // what is painted now, so an unchanged report is left alone
        private string _folderAsked;
        private bool? _folderFound;

        // What the Setup Wizard lights (MainWindow.CheckSettingsParts).
        internal FrameworkElement WizHead => _head;
        internal FrameworkElement WizCheckAgain { get; private set; }
        internal FrameworkElement[] WizColumn(int column)
            => _slots.Values.Where(d => Grid.GetColumn(d) == column).ToArray<FrameworkElement>();

        internal CheckSettingsWindow(Func<SettingsFacts> read, Action<CheckGoTo> go, Func<string> radioNow)
        {
            _read = read; _go = go; _radioNow = radioNow;
            Title = "Check My Settings";
            // TWO COLUMNS (his request, 2026-12-14), each narrower than the one column was.
            Width = 1000;
            Height = 790;
            MinWidth = 900;
            // Every box in sight - but never taller than a small screen; the boxes scroll then.
            MinHeight = Math.Min(770, SystemParameters.WorkArea.Height - 20);
            FontSize = 16;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");
            SetResourceReference(ForegroundProperty, "TextBrush");

            var page = new DockPanel { Margin = new Thickness(16, 12, 16, 12) };

            _head = new ContentControl { Focusable = false, Margin = new Thickness(0, 0, 0, 10) };
            DockPanel.SetDock(_head, Dock.Top);
            page.Children.Add(_head);

            // Check again: white on green, in the centre of the window (his request, 2026-12-14).
            var foot = new Grid { Margin = new Thickness(0, 8, 0, 0) };
            var again = new Button { Content = "Check again", Width = 170, Height = 40, FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center };
            again.SetResourceReference(StyleProperty, "GoActionButtonStyle");
            again.Click += (s, e) => { _folderAsked = null; Refresh(); };
            var close = new Button { Content = "Close", MinWidth = 100, Height = 34, FontSize = 16, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
            close.Click += (s, e) => Close();
            WizCheckAgain = again;
            foot.Children.Add(again);
            foot.Children.Add(close);
            DockPanel.SetDock(foot, Dock.Bottom);
            page.Children.Add(foot);

            // SIDE BY SIDE, THE SAME HEIGHT (his report, 2026-12-14: Radio and Sound, two rows each, were not):
            // the two boxes share a row of this grid, and their lines share heights too (Box), so a long
            // name that takes two lines in one moves the other with it.
            _boxes = new Grid();
            Grid.SetIsSharedSizeScope(_boxes, true);
            _boxes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _boxes.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 4; i++) _boxes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            page.Children.Add(new ScrollViewer
            {
                Content = _boxes,
                Focusable = false,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            });
            Content = page;

            Refresh();
            Activated += (s, e) => Refresh();

            // The radio answers when it likes - at start often some seconds after this window opens.
            _radioWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _radioWatch.Tick += (s, e) => { if (IsVisible && _radioNow() != _radioWas) Refresh(); };
            _radioWatch.Start();
            Closed += (s, e) => _radioWatch.Stop();

            WindowBounds.Attach(this, "CheckSettings2Columns");   // a key of its own: the one-column size does not fit
        }

        internal void Refresh()
        {
            try
            {
                _radioWas = _radioNow();
                var f = _read();
                LookForFolder(f.BackupFolder);
                if (f.BackupFolderFound == null) f.BackupFolderFound = _folderFound;   // the main window looks all the time

                var all = SettingsCheck.Build(f);
                // THE SAME REPORT IS NOT PAINTED AGAIN: a click on Set brings the window to the front
                // first, and buttons replaced between the press and the release would lose the click.
                string now = string.Join("\n", all.SelectMany(s => s.Rows).Select(r => r.Mark + "|" + r.Text)) + ThemeManager.IsDark;
                if (now == _shown) return;

                string headline = SettingsCheck.Headline(all, out CheckMark mark);
                // The whole window says it (his request, 2026-12-14): light green when all is OK, light red
                // when he cannot log yet, light orange for the rest - as the sign in the title bar. Deep shades of
                // the three under the white words of a dark scheme.
                bool ok = mark == CheckMark.Ready, must = mark == CheckMark.MustSet;
                Background = new SolidColorBrush(ThemeManager.IsDark
                    ? (ok ? Color.FromRgb(0x1B, 0x3A, 0x20) : must ? Color.FromRgb(0x4A, 0x20, 0x20) : Color.FromRgb(0x4D, 0x33, 0x10))
                    : (ok ? Color.FromRgb(0xD5, 0xF0, 0xD8) : must ? Color.FromRgb(0xFB, 0xD9, 0xD9) : Color.FromRgb(0xFF, 0xE2, 0xB8)));
                _head.Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Children =
                    {
                        Sign(mark, 26),
                        new TextBlock { Text = headline, FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }
                    }
                };
                // Station, Radio, Macros and Backup on the left; the services, Sound and the windows on the right.
                int left = 0, right = 0;
                foreach (var s in all)
                {
                    bool onRight = s.Title == "Upload services" || s.Title == "Sound" || s.Title == "Windows and cluster";
                    int row = onRight ? right++ : left++;
                    if (!_slots.TryGetValue(s.Title, out Decorator slot))
                    {
                        _slots[s.Title] = slot = new Decorator { Margin = onRight ? new Thickness(5, 0, 0, 8) : new Thickness(0, 0, 5, 8) };
                        Grid.SetColumn(slot, onRight ? 1 : 0);
                        Grid.SetRow(slot, row);
                        _boxes.Children.Add(slot);
                    }
                    slot.Child = Box(s, row);
                }
                _shown = now;   // only once it really is on the screen
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A folder on a drive that is away can hold Directory.Exists for many seconds, so it is asked
        // on another thread and the row is painted again only if the answer is no.
        private async void LookForFolder(string folder)
        {
            folder = (folder ?? string.Empty).Trim();
            if (folder == _folderAsked) return;
            _folderAsked = folder;
            _folderFound = null;
            if (folder.Length == 0) return;
            try
            {
                bool found = await System.Threading.Tasks.Task.Run(() => System.IO.Directory.Exists(folder));
                if (folder != _folderAsked) return;
                _folderFound = found;
                if (!found) Refresh();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private FrameworkElement Box(CheckSubject s, int pair)
        {
            var rows = new StackPanel();

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 5) };
            var badge = new Border
            {
                Background = Fill(s.Mark),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(9, 1, 9, 2),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = s.Badge, FontSize = 16, Foreground = Brushes.White }
            };
            DockPanel.SetDock(badge, Dock.Right);
            head.Children.Add(badge);
            head.Children.Add(new TextBlock { Text = s.Title, FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            rows.Children.Add(head);

            foreach (var r in s.Rows)
            {
                var g = new Grid();
                g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = 36, SharedSizeGroup = "Pair" + pair + "Line" + s.Rows.IndexOf(r) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(76) });

                g.Children.Add(Sign(r.Mark, 20));
                var name = new TextBlock { Text = r.Name, VerticalAlignment = VerticalAlignment.Center };
                Grid.SetColumn(name, 1);
                g.Children.Add(name);

                var text = new TextBlock
                {
                    Text = r.Text,
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontWeight = r.Mark == CheckMark.MustSet ? FontWeights.Bold : FontWeights.Normal,
                    Margin = new Thickness(0, 2, 8, 2)
                };
                if (r.Mark == CheckMark.NotUsed) text.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
                Grid.SetColumn(text, 2);
                g.Children.Add(text);

                if (r.Mark != CheckMark.Ready)
                {
                    var set = new Button { Content = "Set", FontSize = 16, Height = 32, Width = 70, HorizontalAlignment = HorizontalAlignment.Right };
                    if (r.Mark == CheckMark.MustSet && TryFindResource("OrangeActionButtonStyle") is Style orange) set.Style = orange;
                    CheckGoTo go = r.GoTo;
                    set.Click += (o, e) => _go(go);
                    Grid.SetColumn(set, 3);
                    g.Children.Add(set);
                }
                rows.Children.Add(g);
            }

            var box = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 7, 12, 7), Child = rows };
            box.SetResourceReference(Border.BackgroundProperty, "PanelBg");
            box.SetResourceReference(Border.BorderBrushProperty, "ThemeBorderBrush");
            return box;
        }

        // White reads on each of these, whatever the colour scheme.
        internal static Brush Fill(CheckMark m)
        {
            switch (m)
            {
                case CheckMark.Ready: return new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32));
                case CheckMark.MustSet: return new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));
                case CheckMark.NotFinished: return new SolidColorBrush(Color.FromRgb(0xC2, 0x56, 0x00));
                default: return new SolidColorBrush(Color.FromRgb(0x75, 0x75, 0x75));
            }
        }

        // A round sign, drawn: a tick, a cross, "!" or a dash - so it is not told by colour alone.
        private static FrameworkElement Sign(CheckMark m, double size)
        {
            string shape = m == CheckMark.Ready ? "M5,10.5 L8.6,14 L15,6.8"
                         : m == CheckMark.MustSet ? "M6.3,6.3 L13.7,13.7 M13.7,6.3 L6.3,13.7"
                         : m == CheckMark.NotFinished ? "M10,4.8 L10,11.2 M10,14.4 L10,14.9" : "M6,10 L14,10";
            var c = new Canvas { Width = 20, Height = 20 };
            c.Children.Add(new Ellipse { Width = 20, Height = 20, Fill = Fill(m) });
            c.Children.Add(new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(shape),
                Stroke = Brushes.White,
                StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            });
            return new Viewbox { Width = size, Height = size, Child = c, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        }
    }
}
