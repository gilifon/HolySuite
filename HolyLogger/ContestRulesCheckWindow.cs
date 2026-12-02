using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HolyLogger.Contests;

namespace HolyLogger
{
    // Shown when a contest is picked for a new log (his request, 2026-12-02): "Check the rules?" with
    // Skip and Check. Check downloads the contest's official rules page (RulesCheck) and says, in plain
    // words, whether it came, why not when it did not, and whether the page changed since the contest
    // list was last checked. Whatever happens, Continue goes on to make the log - the check never blocks.
    public class ContestRulesCheckWindow : Window
    {
        private readonly Contest _contest;
        private readonly TextBlock _heading, _message;
        private readonly TextBox _address;
        private readonly Button _skip, _check, _open, _again, _continue;

        public ContestRulesCheckWindow(Contest contest)
        {
            _contest = contest;
            string name = contest?.Name ?? "this contest";

            Title = "Contest Rules";
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new StackPanel { Margin = new Thickness(16), Width = 480 };
            _heading = new TextBlock
            {
                Text = "Rules — " + name,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeManager.Brush("AccentBrush"),
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(_heading);

            _message = new TextBlock
            {
                Text = "Check that the rules of this contest have not changed?",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeManager.Brush("TextBrush"),
                Margin = new Thickness(0, 8, 0, 0)
            };
            root.Children.Add(_message);

            // The address, so he can see which page was asked for (and copy it).
            _address = new TextBox
            {
                Text = contest?.RulesUrl ?? string.Empty,
                FontSize = 16,
                IsReadOnly = true,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Foreground = ThemeManager.Brush("MutedTextBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0)
            };
            root.Children.Add(_address);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            _skip = MakeButton("Skip", false);
            _check = MakeButton("Check", true);
            _open = MakeButton("Open Rules Page", false);
            _again = MakeButton("Try Again", false);
            _continue = MakeButton("Continue", true);
            _open.Visibility = _again.Visibility = _continue.Visibility = Visibility.Collapsed;

            _skip.Click += (s, e) => Close();
            _continue.Click += (s, e) => Close();
            _check.Click += async (s, e) => await RunCheck();
            _again.Click += async (s, e) => await RunCheck();
            _open.Click += (s, e) => OpenPage();

            buttons.Children.Add(_skip);
            buttons.Children.Add(_open);
            buttons.Children.Add(_again);
            buttons.Children.Add(_check);
            buttons.Children.Add(_continue);
            root.Children.Add(buttons);

            Content = root;
            WindowBounds.Attach(this, "ContestRulesCheck");
        }

        private static Button MakeButton(string text, bool main) => new Button
        {
            Content = text,
            MinWidth = 100,
            Height = 34,
            FontSize = 16,
            Padding = new Thickness(12, 0, 12, 0),
            Margin = new Thickness(10, 0, 0, 0),
            FontWeight = main ? FontWeights.Bold : FontWeights.Normal,
            IsDefault = main
        };

        private async System.Threading.Tasks.Task RunCheck()
        {
            _skip.Visibility = _check.Visibility = _again.Visibility = _open.Visibility = Visibility.Collapsed;
            _continue.Visibility = Visibility.Collapsed;
            _message.Foreground = ThemeManager.Brush("TextBrush");
            _message.Text = "Getting the rules page…";

            RulesFetchResult r;
            try { r = await RulesCheck.FetchAsync(_contest.RulesUrl); }
            catch (Exception ex) { Log.Swallow(ex); r = new RulesFetchResult { Status = RulesFetchStatus.SiteError }; }

            string checkedOn = ContestService.LastUpdated;
            string since = string.IsNullOrWhiteSpace(checkedOn) ? "" : " (" + checkedOn + ")";
            if (!r.Ok)
            {
                _message.Foreground = ThemeManager.Brush("Danger");
                _message.Text = "Could not get the rules: " + r.Reason;
                _again.Visibility = Visibility.Visible;
                _open.Visibility = Visibility.Visible;   // a browser may still get it (USKA needs TLS 1.3)
                Log.Warn("Rules check " + _contest.Id + ": failed, " + r.Status + " " + r.HttpCode);
            }
            else if (string.IsNullOrEmpty(_contest.RulesFingerprint))
            {
                _message.Text = "The rules page can be reached, but HolyLogger cannot read it by itself. Open it and read the rules.";
                _open.Visibility = Visibility.Visible;
            }
            else if (string.Equals(r.Fingerprint, _contest.RulesFingerprint, StringComparison.OrdinalIgnoreCase))
            {
                _message.Text = "The rules page has not changed since the contest list was updated" + since + ".";
                _open.Visibility = Visibility.Visible;

                // ALL GOOD: the whole window turns green (his request, 2026-12-02). Fixed colours, not
                // theme ones, so the text stays dark on the light green in every theme.
                var darkGreen = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20));
                Background = new SolidColorBrush(Color.FromRgb(0xC8, 0xE6, 0xC9));
                _heading.Foreground = darkGreen;
                _message.Foreground = darkGreen;
                _address.Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x69, 0x1E));
            }
            else
            {
                _message.Foreground = ThemeManager.Brush("Danger");
                _message.Text = "Warning: the rules page has changed since the contest list was updated" + since
                    + ". Read it to see what is different.";
                _open.Visibility = Visibility.Visible;
                Log.Warn("Rules check " + _contest.Id + ": CHANGED " + _contest.RulesFingerprint + " -> " + r.Fingerprint);
            }
            _continue.Visibility = Visibility.Visible;
        }

        private void OpenPage()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_contest.RulesUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                _message.Foreground = ThemeManager.Brush("Danger");
                _message.Text = "Could not open the browser. The address is below.";
            }
        }
    }
}
