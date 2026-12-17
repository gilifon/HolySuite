using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    public partial class UploadProgressWindow : Window
    {
        private readonly TaskCompletionSource<bool> _done = new TaskCompletionSource<bool>();
        private int _success, _failed;

        public UploadProgressWindow()
        {
            InitializeComponent();
        }

        // The same window serves the Tools-menu queue uploads and the upload when HolyLogger closes.
        // It says plain "Uploading…" by default; the closing upload calls this to say "on Exit".
        public void ShowAsExitUpload()
        {
            Title = "Uploading on Exit";
            TitleText.Text = "Uploading on Exit…";
        }

        // Adds a service section header before the QSO rows for that service.
        public void StartService(string name, int count)
        {
            if (LogPanel.Children.Count > 0)
            {
                LogPanel.Children.Add(new Separator
                {
                    Margin = new Thickness(0, 6, 0, 6),
                    Background = ThemeManager.Brush("GridLine")
                });
            }
            LogPanel.Children.Add(new TextBlock
            {
                Text = $"{name}  ({count} QSO{(count != 1 ? "s" : "")})",
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeManager.Brush("AccentBrush"),
                Margin = new Thickness(0, 0, 0, 3)
            });
            ScrollToEnd();
        }

        // Adds a service that was skipped (offline, not configured).
        public void SkipService(string name, string reason)
        {
            if (LogPanel.Children.Count > 0)
            {
                LogPanel.Children.Add(new Separator
                {
                    Margin = new Thickness(0, 6, 0, 6),
                    Background = ThemeManager.Brush("GridLine")
                });
            }
            LogPanel.Children.Add(new TextBlock
            {
                Text = $"{name} — {reason}",
                FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0x5C, 0x00)),
                Margin = new Thickness(0, 0, 0, 3),
                TextWrapping = TextWrapping.Wrap
            });
            ScrollToEnd();
        }

        // Adds one QSO result row (✓ / ✗ callsign  band  mode).
        public void ReportQso(string callsign, string band, string mode, bool ok)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 1, 0, 1) };
            var okColor = ok ? Color.FromRgb(0x1E, 0x7E, 0x34) : Color.FromRgb(0xCC, 0x00, 0x00);

            row.Children.Add(new TextBlock
            {
                Text = ok ? "✓" : "✗",
                Width = 20,
                FontWeight = FontWeights.Bold,
                FontSize = 16,
                Foreground = new SolidColorBrush(okColor),
                VerticalAlignment = VerticalAlignment.Center
            });

            string label = callsign ?? "";
            if (!string.IsNullOrWhiteSpace(band)) label += "  " + band;
            if (!string.IsNullOrWhiteSpace(mode)) label += "  " + mode;

            row.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 16,
                Foreground = ok ? ThemeManager.Brush("TextBrush") : new SolidColorBrush(okColor),
                VerticalAlignment = VerticalAlignment.Center
            });

            LogPanel.Children.Add(row);
            if (ok) _success++; else _failed++;
            ScrollToEnd();
        }

        // Adds a single result line for a batch service like LoTW (TQSL signs the whole file at once).
        //
        // succeeded/failed are QSO counts, NOT row counts. A batch service draws one line on screen but
        // that line stands for many QSOs, while the summary at the bottom talks about QSOs - so counting
        // the row as a single unit is what made a 7-QSO LoTW upload announce "All 1 QSO uploaded
        // successfully". The ok flag still decides the tick/cross on the row itself.
        public void ReportBatchResult(string text, bool ok, int succeeded, int failed)
        {
            // A DockPanel, not a horizontal StackPanel: a StackPanel gives the text endless width, so
            // a long line never wrapped and ran off the right edge (seen 2026-12-17, "...left i").
            var row = new DockPanel { LastChildFill = true, Margin = new Thickness(6, 2, 0, 2) };
            var okColor = ok ? Color.FromRgb(0x1E, 0x7E, 0x34) : Color.FromRgb(0xCC, 0x00, 0x00);

            row.Children.Add(new TextBlock
            {
                Text = ok ? "✓" : "✗",
                Width = 20,
                FontWeight = FontWeights.Bold,
                FontSize = 16,
                Foreground = new SolidColorBrush(okColor),
                VerticalAlignment = VerticalAlignment.Top
            });
            row.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 16,
                Foreground = ok ? ThemeManager.Brush("TextBrush") : new SolidColorBrush(okColor),
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Top
            });

            LogPanel.Children.Add(row);
            _success += Math.Max(0, succeeded);
            _failed += Math.Max(0, failed);
            ScrollToEnd();
        }

        // Convenience for a batch line that stands for exactly one unit of work (e.g. an upload that
        // threw before any QSO count was known).
        public void ReportBatchResult(string text, bool ok) =>
            ReportBatchResult(text, ok, ok ? 1 : 0, ok ? 0 : 1);

        // Adds a neutral informational note (e.g. a service's rejection reason). Doesn't affect the
        // success/failure counters. Gray so it reads on both light and dark themes.
        public void AddNote(string text)
        {
            LogPanel.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 16,
                Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88)),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(6, 4, 0, 2)
            });
            ScrollToEnd();
        }

        // Hides the progress spinner and shows the summary + OK button. Call after all uploads finish.
        public void ShowComplete()
        {
            Spinner.Visibility = Visibility.Collapsed;

            if (_success > 0 && _failed == 0)
            {
                SummaryText.Text = $"✓  All {_success} QSO{(_success != 1 ? "s" : "")} uploaded successfully.";
                SummaryText.Foreground = new SolidColorBrush(Color.FromRgb(0x1E, 0x7E, 0x34));
            }
            else if (_success == 0 && _failed > 0)
            {
                SummaryText.Text = $"✗  {_failed} upload{(_failed != 1 ? "s" : "")} failed — those QSOs remain in the queue.";
                SummaryText.Foreground = new SolidColorBrush(Color.FromRgb(0xCC, 0x00, 0x00));
            }
            else if (_success > 0)
            {
                SummaryText.Text = $"✓ {_success} uploaded    ✗ {_failed} failed (remain in queue)";
                SummaryText.Foreground = new SolidColorBrush(Color.FromRgb(0xE6, 0x5C, 0x00));
            }
            else
            {
                SummaryText.Text = "Done.";
                SummaryText.Foreground = new SolidColorBrush(Colors.DimGray);
            }

            SummaryText.Visibility = Visibility.Visible;
            OkBtn.Visibility = Visibility.Visible;
            OkBtn.Focus();
        }

        // Awaited by UploadAllAndCloseAsync — resolves when the user clicks OK or closes the window.
        public Task WaitForOkAsync() => _done.Task;

        private void ScrollToEnd()
        {
            LogScroll.UpdateLayout();
            LogScroll.ScrollToEnd();
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e)
        {
            _done.TrySetResult(true);
            Close();
        }

        // Let the keyboard dismiss the window once the upload has finished (OK is showing).
        // Ignored while uploading so a keypress can't abort an in-progress upload.
        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (OkBtn.Visibility != Visibility.Visible) return;
            if (e.Key == Key.Escape || e.Key == Key.Enter)
            {
                e.Handled = true;
                _done.TrySetResult(true);
                Close();
            }
        }

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            _done.TrySetResult(true);  // resolve even if the window is closed via Alt+F4
        }
    }
}
