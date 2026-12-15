using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace HolyLogger
{
    // WHAT IS GOING ON WHILE THE NEW VERSION COMES DOWN (user, 2026-12-14). The installer is about 80 MB.
    // After "Install" it used to download with nothing at all on the screen, and on a slow line the
    // operator waited minutes without knowing why - until HolyLogger suddenly closed.
    //
    // Not modal: he can go on logging while it downloads. Cancel and the X both stop the download.
    public class UpdateDownloadWindow : Window
    {
        private readonly TextBlock _title;
        private readonly TextBlock _status;
        private readonly ProgressBar _bar;
        private readonly Button _cancel;
        private readonly DispatcherTimer _tick;

        private readonly Stopwatch _sinceStart = Stopwatch.StartNew();
        private readonly Stopwatch _sinceData = Stopwatch.StartNew();
        private long _received;
        private long _total;
        private bool _finished;

        // He pressed Cancel or the X.
        public event Action CancelAsked;

        public UpdateDownloadWindow(string version)
        {
            Title = "HolyLogger Update";
            Width = 540;
            Height = 270;
            MinWidth = 460;
            MinHeight = 270;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = ThemeManager.Brush("WindowBg");
            FontSize = 16;

            _title = new TextBlock
            {
                Text = ("Downloading version " + version).Trim() + "…",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeManager.Brush("TextBrush"),
            };
            _bar = new ProgressBar
            {
                Height = 18,
                Maximum = 100,
                IsIndeterminate = true,
                Margin = new Thickness(0, 14, 0, 10),
                Foreground = ThemeManager.Brush("AccentBrush"),
            };
            _status = new TextBlock
            {
                Text = StatusText(0, 0, 0, 0),
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeManager.Brush("TextBrush"),
            };
            var next = new TextBlock
            {
                Text = "Then HolyLogger closes and the installation starts.",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
                Foreground = ThemeManager.Brush("TextBrush"),
            };
            _cancel = new Button
            {
                Content = "Cancel",
                FontSize = 16,
                Padding = new Thickness(16, 5, 16, 5),
                HorizontalAlignment = HorizontalAlignment.Right,
                IsCancel = true,
            };
            _cancel.Click += (s, e) => Close();

            var root = new DockPanel { Margin = new Thickness(20, 16, 20, 16) };
            DockPanel.SetDock(_cancel, Dock.Bottom);
            root.Children.Add(_cancel);
            var lines = new StackPanel();
            lines.Children.Add(_title);
            lines.Children.Add(_bar);
            lines.Children.Add(_status);
            lines.Children.Add(next);
            root.Children.Add(lines);
            Content = root;

            // Once a second, so that a line that has gone quiet is said too - no data, no event from it.
            _tick = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _tick.Tick += (s, e) => ShowStatus();
            _tick.Start();

            WindowBounds.Attach(this, "UpdateDownload");
            Closed += (s, e) =>
            {
                _tick.Stop();
                if (!_finished) CancelAsked?.Invoke();
            };
        }

        // A download begins - the first one, or the second address after the first failed.
        public void Restart()
        {
            _received = 0;
            _total = 0;
            _sinceStart.Restart();
            _sinceData.Restart();
            ShowStatus();
        }

        public void Report(long received, long total)
        {
            if (received > _received) _sinceData.Restart();
            _received = received;
            _total = total;
        }

        // All of it is here: say what comes next, and have it on the screen before the program is busy closing.
        public void ShowInstalling()
        {
            _finished = true;
            _tick.Stop();
            _title.Text = "Download finished";
            _bar.IsIndeterminate = false;
            _bar.Value = 100;
            _status.Text = "Starting the installation…";
            _cancel.IsEnabled = false;
            Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }

        // It failed: the window goes away without this counting as his Cancel.
        public void CloseQuietly()
        {
            _finished = true;
            Close();
        }

        private void ShowStatus()
        {
            if (_finished) return;
            _bar.IsIndeterminate = _total <= 0 || _received <= 0;
            if (!_bar.IsIndeterminate) _bar.Value = 100.0 * _received / _total;
            _status.Text = StatusText(_received, _total, _sinceStart.Elapsed.TotalSeconds, _sinceData.Elapsed.TotalSeconds);
        }

        internal static string StatusText(long received, long total, double seconds, double quietSeconds)
        {
            const double MB = 1024 * 1024;
            string text = received <= 0 ? "Connecting…"
                : total <= 0 ? (received / MB).ToString("0") + " MB downloaded"
                : (received / MB).ToString("0") + " of " + (total / MB).ToString("0") + " MB (" + (100 * received / total) + "%)";

            if (quietSeconds >= 10) return text + " - waiting for the internet";

            // Not before five seconds: the first guesses jump about.
            if (received <= 0 || total <= received || seconds < 5) return text;
            double left = (total - received) * seconds / received;
            if (left < 60) return text + " - less than a minute left";
            int minutes = (int)Math.Ceiling(left / 60);
            return text + " - about " + minutes + " minutes left";
        }
    }
}
