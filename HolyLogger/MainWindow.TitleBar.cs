using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // The title bar of the main window: its buttons and the log, profile and macro set names shown on it.
    public partial class MainWindow
    {
        // Custom title bar button handlers (WindowStyle="None" -- see MainWindow.xaml). These call
        // the same SystemCommands the native caption buttons would, so behavior (Aero snap,
        // taskbar thumbnail preview, Alt+Space system menu, etc.) is unchanged.
        private void TitleBar_Minimize_Click(object sender, RoutedEventArgs e) => System.Windows.SystemCommands.MinimizeWindow(this);

        private void TitleBar_MaxRestore_Click(object sender, RoutedEventArgs e)
        {
            if (WindowState == WindowState.Maximized) System.Windows.SystemCommands.RestoreWindow(this);
            else System.Windows.SystemCommands.MaximizeWindow(this);
        }

        private void TitleBar_Close_Click(object sender, RoutedEventArgs e) => System.Windows.SystemCommands.CloseWindow(this);

        // Keeps the maximize/restore glyph in sync when the window is maximized/restored by any
        // means (the button, double-click on the title bar, Win+Up/Down, dragging to a screen edge).
        private void MainWindow_StateChanged(object sender, EventArgs e)
        {
            if (TitleBar_MaxRestoreBtn == null) return;
            bool maximized = WindowState == WindowState.Maximized;
            TitleBar_MaxRestoreBtn.Content = maximized ? "\uE923" : "\uE922";
            TitleBar_MaxRestoreBtn.ToolTip = maximized ? "Restore Down" : "Maximize";
        }

        // The custom title bar shows the title in three runs so just "Log:" can be bold: prefix, the bold
        // "Log:" label, then the log name. (Window.Title stays a plain string for the taskbar.)
        private string _titlePrefix = string.Empty;
        public string TitlePrefix { get => _titlePrefix; private set { _titlePrefix = value; OnPropertyChanged("TitlePrefix"); } }
        private string _titleLogLabel = string.Empty;
        public string TitleLogLabel { get => _titleLogLabel; private set { _titleLogLabel = value; OnPropertyChanged("TitleLogLabel"); } }
        private string _titleLogName = string.Empty;
        public string TitleLogName { get => _titleLogName; private set { _titleLogName = value; OnPropertyChanged("TitleLogName"); } }

        // Shows the active log's name in the window title bar.
        public void UpdateActiveLogTitle()
        {
            string name = null;
            try
            {
                if (dal != null) name = dal.GetLogName(dal.ActiveLogId);
            }
            catch (Exception ex)
            {
                // Transient DB failure (e.g. the connection is briefly busy during startup): keep the
                // title already shown rather than silently dropping the log name to the bare title.
                // Not swallowed silently anymore, and MainWindow_Loaded re-asserts the title later.
                System.Diagnostics.Debug.WriteLine("UpdateActiveLogTitle failed: " + ex.Message);
                return;
            }
            if (string.IsNullOrEmpty(name))
            {
                // No log open is a state the operator chose (they deleted the last one), so the title
                // says it outright rather than going quiet and leaving them to wonder which log the
                // empty table belongs to.
                bool noLog = dal != null && !dal.HasActiveLog;
                this.Title = noLog ? title + "  —  no log open" : title;
                TitlePrefix = title.TrimEnd();
                TitleLogLabel = string.Empty;   // no dash in the title bar (his request, 2026-12-02)
                TitleLogName = noLog ? "no log open" : string.Empty;
            }
            else
            {
                this.Title = title + "  —  Log: " + name;
                // No dash (his request, 2026-12-02), and not the 3 spaces "title" ends with: the gap before
                // "Log:" is the label's own 8 px margin, nothing else.
                TitlePrefix = title.TrimEnd();
                TitleLogLabel = "Log: ";
                TitleLogName = name;
            }

            UpdateProfileTitle();
        }

        // ── AND WHICH PROFILE ───────────────────────────────────────────────────────────────────
        //
        // While a profile is in use, every start begins from what it holds, and closing asks about
        // changes to it - so which one it is matters as much as which log. Shown after the log, in the
        // same way: "Profile:" bold, the name plain; "----" when no profile is in use.
        private string _titleProfileSeparator = string.Empty;
        public string TitleProfileSeparator { get => _titleProfileSeparator; private set { _titleProfileSeparator = value; OnPropertyChanged("TitleProfileSeparator"); } }
        private string _titleProfileLabel = string.Empty;
        public string TitleProfileLabel { get => _titleProfileLabel; private set { _titleProfileLabel = value; OnPropertyChanged("TitleProfileLabel"); } }
        private string _titleProfileName = string.Empty;
        public string TitleProfileName { get => _titleProfileName; private set { _titleProfileName = value; OnPropertyChanged("TitleProfileName"); } }

        public void UpdateProfileTitle()
        {
            string profile = null;
            try
            {
                string active = ProfileManager.ActiveProfile;
                if (!string.IsNullOrWhiteSpace(active) && ProfileManager.Exists(active)) profile = active;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // Window.Title (the taskbar) gets it too; strip an old profile part first, since this runs
            // again after the Profile Manager closes without the log title being rebuilt.
            string plain = this.Title ?? string.Empty;
            int at = plain.IndexOf("     Profile: ", StringComparison.Ordinal);
            if (at >= 0) plain = plain.Substring(0, at);

            // No profile in use: "Profile: ----", so the operator sees there is none rather than
            // wondering whether the title simply does not show it (his choice, 2026-11-16).
            string shown = profile ?? "----";
            // Only a gap before it, no dash: the dash stays between the program name and the log.
            // AND THE ACTIVE CW MACRO SET after it (his request, 2026-12-01), the same way. In the same
            // line of text, so a long profile name pushes it on rather than running over it.
            string macroSet = string.Empty;
            try { macroSet = MacroFolders.ActiveName; } catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (string.IsNullOrWhiteSpace(macroSet)) macroSet = MacroFolders.MainName;

            this.Title = plain + "     Profile: " + shown + "     Macro Set: " + macroSet;
            TitleProfileSeparator = string.Empty;   // the gap is the label's own 8 px margin (his request, 2026-12-02)
            TitleProfileLabel = "Profile: ";
            TitleProfileName = shown;
            TitleMacroSetSeparator = "     ";
            TitleMacroSetLabel = "Macro Set: ";
            TitleMacroSetName = macroSet;
            TitleMacroSetTip = macroSet;   // just the name (his request, 2026-12-02)
            // In the set's own colour, in the same small frame the keyer's bar shows it in (his request).
            try { if (TitleMacroSetTag != null) TitleMacroSetTag.Background = MacroFolders.ActiveBrush; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // MACRO SET JUST BEFORE THE UTC CLOCK (his request, 2026-12-02). The clock is centred over the map
        // (L_TitleClock's margin: 677 from the left, 6 from the right), so its left edge is worked out from the
        // title bar's width and the width of "00:00:00 UTC". Room is kept for a 10-letter name - the width of
        // "ABCDEFGHIJ" in the box's bold, so wide letters (WWW...) may still end in "..." - and the label is put
        // where that room ends 10 px before the "!" (TitleSetupFlag), which stands 8 px before the clock (his
        // request, 2026-12-14). The "!" keeps its place when it is not up, so nothing moves as it comes and goes. The log name gives way when the title before it would
        // reach the label: it trims sooner (never under 40 px), its whole name still in its tooltip.
        private double _titleMacroNameRoom = -1;

        private void PlaceTitleMacroSet()
        {
            try
            {
                if (TitleGrid == null || TitleMacroSetPanel == null || L_TitleClock == null) return;
                double gridW = TitleGrid.ActualWidth;
                if (gridW <= 0) return;
                double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                Func<string, TextBlock, double, FontWeight, double> width = (text, like, size, weight) =>
                    new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        new Typeface(like.FontFamily, like.FontStyle, weight, like.FontStretch), size, Brushes.Black, dip)
                        .WidthIncludingTrailingWhitespace;

                if (_titleMacroNameRoom < 0)
                {
                    _titleMacroNameRoom = Math.Ceiling(width("ABCDEFGHIJ", TitleMacroSetText, TitleMacroSetText.FontSize, FontWeights.Bold));
                    TitleMacroSetText.MaxWidth = _titleMacroNameRoom;
                }

                Thickness cm = L_TitleClock.Margin;
                double clockW = width("00:00:00 UTC", L_TitleClock, L_TitleClock.FontSize, L_TitleClock.FontWeight);
                double clockLeft = cm.Left + (gridW - cm.Left - cm.Right - clockW) / 2;

                double flagLeft = Math.Max(0, Math.Floor(clockLeft - 8 - TitleSetupFlag.Width));
                if (Math.Abs(TitleSetupFlag.Margin.Left - flagLeft) > 0.5)
                    TitleSetupFlag.Margin = new Thickness(flagLeft, 0, 0, 0);

                Thickness bt = TitleMacroSetTag.BorderThickness, pd = TitleMacroSetTag.Padding;
                double room = TitleMacroSetLabelText.ActualWidth + bt.Left + bt.Right + pd.Left + pd.Right + _titleMacroNameRoom;
                double left = Math.Max(0, Math.Floor(flagLeft - 10 - room));
                if (Math.Abs(TitleMacroSetPanel.Margin.Left - left) > 0.5)
                    TitleMacroSetPanel.Margin = new Thickness(left, 0, 0, 0);

                // The log name gives way so the title before it stops 12 px short of the label.
                double leftX = TitleLeftPanel.TranslatePoint(new Point(0, 0), TitleGrid).X;
                double other = TitleLeftPanel.ActualWidth - TitleLogNameText.ActualWidth;
                if (CopyLivePanel.IsVisible) other += CopyLivePanel.ActualWidth + CopyLivePanel.Margin.Left;
                double allowed = Math.Floor(left - 12 - leftX - other);
                double max = Math.Max(40, Math.Min(180, allowed));
                if (Math.Abs(TitleLogNameText.MaxWidth - max) > 0.5) TitleLogNameText.MaxWidth = max;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A click on the set's name lists them all to pick the active one (his request, 2026-12-01).
        private void TitleMacroSetTag_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            MacroFolders.ShowPickList(TitleMacroSetTag, ActivateMacroFolder);
        }

        // Right-click opens CW Macros, as it does on the Macro buttons (his request, 2026-12-01).
        private void TitleMacroSetTag_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            OpenCwMacroEditor();
        }

        private string _titleMacroSetSeparator = string.Empty;
        public string TitleMacroSetSeparator { get => _titleMacroSetSeparator; private set { _titleMacroSetSeparator = value; OnPropertyChanged("TitleMacroSetSeparator"); } }
        private string _titleMacroSetLabel = string.Empty;
        public string TitleMacroSetLabel { get => _titleMacroSetLabel; private set { _titleMacroSetLabel = value; OnPropertyChanged("TitleMacroSetLabel"); } }
        private string _titleMacroSetName = string.Empty;
        public string TitleMacroSetName { get => _titleMacroSetName; private set { _titleMacroSetName = value; OnPropertyChanged("TitleMacroSetName"); } }
        // Its tooltip: just the whole name - the box may end it in "...".
        private string _titleMacroSetTip = string.Empty;
        public string TitleMacroSetTip { get => _titleMacroSetTip; private set { _titleMacroSetTip = value; OnPropertyChanged("TitleMacroSetTip"); } }
    }
}
