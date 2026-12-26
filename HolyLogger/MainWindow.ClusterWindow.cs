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
    // The cluster window itself: making it, its title bar, opening, closing, and keeping it on the screen.
    public partial class MainWindow
    {
        private void ClusterMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (clusterWindow != null)
            {
                var existingWindow = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == clusterWindow);

                if (existingWindow != null)
                {
                    // Minimized: Activate alone leaves it on the taskbar, so bring it back first.
                    if (existingWindow.WindowState == WindowState.Minimized) existingWindow.WindowState = WindowState.Normal;
                    existingWindow.Activate();
                    return;
                }
            }

            // Update the Visible setting when user opens cluster from View menu
            Properties.Settings.Default.ShowClusterWindowOption = true;
            // Asking for the cluster from the menu means wanting to see it, not a minimized one.
            Properties.Settings.Default.ClusterWindowMinimized = false;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Refresh the settings dialog if it's open
            var optionsWindow = Application.Current.Windows.OfType<OptionsWindow>().FirstOrDefault();
            optionsWindow?.RefreshClusterSettings();

            GenerateNewClusterWindow();
        }

        // The cluster window is a plain Window built in code, so App.MayMinimise knows it by this name.
        internal const string ClusterWindowName = "HolyLoggerClusterWindow";

        private async void GenerateNewClusterWindow()
        {
            Log.Warn("STARTUP " + Log.SinceLaunch() + "  cluster window: building");

            clusterLiveScaleOn = false;   // engaged below (after the window is built) if it was remembered on
            clusterLastMinutesFilterValue = LoadClusterLastMinutesFilterSetting();

            var undoButton = BuildClusterUndoButton();

            var statusText = new TextBlock
            {
                Text = string.Empty,
                FontSize = 12,
                Foreground = Brushes.DimGray,
                Margin = new Thickness(0, 0, 0, 8),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                Visibility = Visibility.Collapsed
            };

            var spotsGrid = BuildClusterSpotsGrid();
            var headerGrid = BuildClusterHeaderPanel(undoButton);
            var showBandsPanel = BuildClusterBandFilterPanel();
            var lastMinutesFilterPanel = BuildClusterLastMinutesPanel();

            var headerCanvas = new Canvas { Height = ClusterHeaderCanvasHeight, IsHitTestVisible = true };
            clusterHeaderCanvas = headerCanvas;
            Panel.SetZIndex(headerCanvas, 1);

            Canvas.SetTop(showBandsPanel, 0);
            Canvas.SetLeft(showBandsPanel, ClusterOffScreenPosition);
            headerCanvas.Children.Add(showBandsPanel);

            Canvas.SetTop(lastMinutesFilterPanel, 0);
            Canvas.SetLeft(lastMinutesFilterPanel, ClusterOffScreenPosition);
            headerCanvas.Children.Add(lastMinutesFilterPanel);

            if (clusterSpotCountBadge != null)
            {
                Canvas.SetTop(clusterSpotCountBadge, 0);
                Canvas.SetLeft(clusterSpotCountBadge, ClusterOffScreenPosition);
                headerCanvas.Children.Add(clusterSpotCountBadge);
            }

            if (clusterModeSelectorPanel != null)
            {
                Canvas.SetTop(clusterModeSelectorPanel, 0);
                Canvas.SetLeft(clusterModeSelectorPanel, ClusterOffScreenPosition);
                headerCanvas.Children.Add(clusterModeSelectorPanel);
            }

            // The Alerts bell rides the canvas like the other floating controls, so hanging it under the
            // "Latest" toggle costs the header block no height and moves nothing in the legend.
            clusterAlertsBtn = BuildClusterAlertsButton();
            clusterAlertsFrame = BuildClusterAlertsFrame(clusterAlertsBtn);
            Canvas.SetTop(clusterAlertsFrame, 0);
            Canvas.SetLeft(clusterAlertsFrame, ClusterOffScreenPosition);
            headerCanvas.Children.Add(clusterAlertsFrame);

            var layoutGrid = new Grid { Margin = new Thickness(12, 8, 4, 12) };
            // Default text in the whole cluster window follows the theme (band/mode labels, legend,
            // counts). Colored/explicit text overrides it. Resource reference => live toggle.
            layoutGrid.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
            layoutGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layoutGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layoutGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // The spots table is wrapped in a host Grid together with the Live Scale center line, so the
            // line overlays the TABLE AREA only: it spans the table side to side and sits at exactly the
            // table frame's middle height (VerticalAlignment=Center of the host that fills row 2).
            var tableHost = new Grid();
            tableHost.Children.Add(spotsGrid);
            var centerLine = BuildClusterCenterLine();
            Panel.SetZIndex(centerLine, 50);
            tableHost.Children.Add(centerLine);
            // Keep the line on the rows-area center — and the table aligned to it — through any resize
            // (the spacer margins and scroll target both depend on the viewport height).
            spotsGrid.SizeChanged += (s, e) =>
            {
                PositionClusterCenterLine();
                ScrollClusterLiveScale();
                // While the band is still hidden on startup, keep pushing the reveal out until the table
                // stops resizing — so it's only shown once at its final centered position.
                if (clusterLiveScaleOn && !_centerLineRevealed)
                    StartCenterLineRevealDebounce();
            };

            Grid.SetRow(headerGrid, 0);
            Grid.SetRow(headerCanvas, 1);
            Grid.SetRow(tableHost, 2);
            layoutGrid.Children.Add(headerGrid);
            layoutGrid.Children.Add(headerCanvas);
            layoutGrid.Children.Add(tableHost);

            // Outer grid keeps the custom title bar flush with the frame edge (layoutGrid has its
            // own inset margin, above, so nesting the title bar inside it would push the bar in too).
            var clusterOuter = new Grid();
            clusterOuter.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            clusterOuter.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var clusterTitleBar = BuildClusterTitleBar();
            Grid.SetRow(clusterTitleBar, 0);
            Grid.SetRow(layoutGrid, 1);
            clusterOuter.Children.Add(clusterTitleBar);
            clusterOuter.Children.Add(layoutGrid);
            // Clip content to the frame's rounded rectangle so the top corners (title bar) follow
            // the curve like the bottom ones (radius 8 minus the 2px border => 6).
            clusterOuter.SizeChanged += (s, e) =>
                clusterOuter.Clip = new RectangleGeometry(
                    new Rect(0, 0, clusterOuter.ActualWidth, clusterOuter.ActualHeight), 6, 6);

            var clusterFrame = new Border
            {
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Child = clusterOuter
            };

            MakeRoomForFourMeters();
            clusterWindow = new NoInsideAutomationWindow   // not described to accessibility programs - see that class
            {
                Title = "Cluster",
                WindowStyle = WindowStyle.None,
                Width = Properties.Settings.Default.ClusterWindowWidth > 0 ? Properties.Settings.Default.ClusterWindowWidth : 600,
                Height = Properties.Settings.Default.ClusterWindowHeight > 0 ? Properties.Settings.Default.ClusterWindowHeight : 400,
                // WIDE ENOUGH TO STILL SHOW THE GEAR. 355 was the narrowest width that kept the
                // band row whole; the gear stands at the end of that row, and a window dragged to the
                // old floor cut it off - which is the one control in the header that cannot be reached
                // any other way. Its 26 and the 6 beside it are added to the floor.
                //
                // The last 4 are the frame that now goes round the A/K/SFI bars - 2px of border on each
                // side, and no padding there. The left block, gear and all, is what gives way when the
                // header runs out of room, so anything added on the RIGHT has to be added to this floor
                // too or it is paid for by the gear.
                MinWidth = 355 + 32 + 4 + ClusterFourMetersWidth,
                MinHeight = 260,
                Left = Properties.Settings.Default.ClusterWindowLeft,
                Top = Properties.Settings.Default.ClusterWindowTop,
                Content = clusterFrame
            };
            // OWNED BY THE MAIN WINDOW, AND ITS OWN TASKBAR BUTTON - the same pair as the Radio Control
            // Panel. Owned, Windows never lets it go behind the log. Unowned it could, and after a new
            // install - when it can open somewhere other than where it was left - users found it
            // buried behind the main window and thought it was missing (2026-11-17). An owned window
            // with ShowInTaskbar still gets its own button, so App.MayMinimise lets it keep its
            // minimise (it names this window, by ClusterWindowName, as it names the panel).
            // It goes down with the main window when that is minimised, as the panel does.
            clusterWindow.Name = ClusterWindowName;
            try { clusterWindow.Owner = this; } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            clusterWindow.ShowInTaskbar = true;
            // Resource reference, not a brush snapshot, so the body follows live scheme switches.
            clusterWindow.SetResourceReference(Window.BackgroundProperty, "WindowBg");

            // Same custom-chrome setup as MainWindow: CaptionHeight matches the title bar we just
            // built, so drag/double-click-maximize/Aero snap all keep working via the app-drawn bar.
            System.Windows.Shell.WindowChrome.SetWindowChrome(clusterWindow, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = 32,
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(6),
                UseAeroCaptionButtons = false
            });
            clusterWindow.StateChanged += ClusterWindow_StateChanged;

            // Ensure window is visible on screen
            EnsureClusterWindowOnScreen();

            clusterUndoButton = undoButton;
            // Don't clear the shared history when the cluster window opens — it may already hold undo
            // states from the log table. Just sync the freshly-built button to the current count.
            UpdateClusterUndoButtonState();

            undoButton.Click += ClusterUndoButton_Click;
            // Long press (hold) clears the whole cluster undo stack, same as the log undo icon.
            undoButton.PreviewMouseLeftButtonDown += ClusterUndoButton_PreviewMouseLeftButtonDown;
            undoButton.PreviewMouseLeftButtonUp += ClusterUndoButton_PreviewMouseLeftButtonUp;
            undoButton.MouseLeave += ClusterUndoButton_MouseLeave;
            undoButton.PreviewMouseRightButtonUp += ClusterUndoButton_RightClick;
            RightClickHint.Mark(undoButton);   // the menu pointer: it answers a right-click

            clusterWindow.LocationChanged += ClusterWindow_LocationChanged;
            clusterWindow.SizeChanged += ClusterWindow_SizeChanged;
            clusterWindow.Closed += ClusterWindow_Closed;
            clusterWindow.PreviewKeyDown += ForwardGlobalFunctionKeys;

            clusterWorkedCountries = GetWorkedCountriesFromLog();
            // Once per program: the certificates' needs mark the spots (see CertificateWatch).
            CertificateWatch.Changed -= CertificateWatch_Changed;
            CertificateWatch.Changed += CertificateWatch_Changed;
            CertificateWatch.LookedUp -= CertificateWatch_LookedUp;
            CertificateWatch.LookedUp += CertificateWatch_LookedUp;
            Log.Warn("STARTUP " + Log.SinceLaunch() + "  cluster window: showing");
            clusterWindow.Show();
            ApplyAlwaysOnTop();   // Options > User Interface > Always on top

            // Minimized when he last left it so. Done after the window has laid out (and Live Scale
            // re-engaged, queued below at Loaded), so its measurements are real when he brings it back.
            if (Properties.Settings.Default.ClusterWindowMinimized)
            {
                var minimizeWin = clusterWindow;
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (clusterWindow == minimizeWin) minimizeWin.WindowState = WindowState.Minimized;
                }), System.Windows.Threading.DispatcherPriority.Background);
            }

            // The cluster is up, so the CW keyer may open now if the radio is in CW. It is held back
            // until this point so that a radio already in CW at startup does not put the keyer on the
            // desktop ahead of the log and the cluster. Does nothing after the first call, so opening
            // the cluster from the View menu later costs nothing.
            MarkStartupWindowsReady();

            // The A / K / SFI bars start reading now and stop when this window closes - there is no
            // point asking NOAA about the sun for a window nobody has open.
            StartPropagationUpdates();

            // Live Scale is a remembered state: if it was on when the cluster was last used, re-engage it
            // now (after the window has laid out, so the grid/scroll measurements are real).
            if (Properties.Settings.Default.ClusterLiveScaleOn)
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!clusterLiveScaleOn) ToggleClusterLiveScale(userInitiated: false);
                }), System.Windows.Threading.DispatcherPriority.Loaded);

            // Only start WebSocket if not already connected
            if (clusterWebSocketCts == null || clusterWebSocketCts.IsCancellationRequested)
            {
                await ConnectClusterWebSocketAsync(statusText, clusterVisibleSpots);
            }
        }

        // Custom title bar for the Cluster window (built in code since the window itself is), mirroring
        // MainWindow's XAML title bar: icon, "Cluster" title, minimize/maximize/close buttons using the
        // app-wide CaptionButtonStyle/CaptionCloseButtonStyle from Themes/Controls.xaml.
        private Border BuildClusterTitleBar()
        {
            var minimizeBtn = new Button
            {
                Content = "\uE921",
                Style = Application.Current.Resources["CaptionButtonStyle"] as Style,
                ToolTip = "Minimize"
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(minimizeBtn, true);
            minimizeBtn.Click += (s, e) => System.Windows.SystemCommands.MinimizeWindow(clusterWindow);

            clusterMaxRestoreBtn = new Button
            {
                Content = "\uE922",
                Style = Application.Current.Resources["CaptionButtonStyle"] as Style,
                ToolTip = "Maximize"
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(clusterMaxRestoreBtn, true);
            clusterMaxRestoreBtn.Click += (s, e) =>
            {
                if (clusterWindow.WindowState == WindowState.Maximized) System.Windows.SystemCommands.RestoreWindow(clusterWindow);
                else System.Windows.SystemCommands.MaximizeWindow(clusterWindow);
            };

            var closeBtn = new Button
            {
                Content = "\uE8BB",
                Style = Application.Current.Resources["CaptionCloseButtonStyle"] as Style,
                ToolTip = "Close"
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(closeBtn, true);
            closeBtn.Click += (s, e) => System.Windows.SystemCommands.CloseWindow(clusterWindow);

            // THE GEAR IS NOT UP HERE ANY MORE. It sat in the title bar beside the window buttons,
            // where an operator wrote in that he could barely see it: a small grey glyph on the bar's
            // own grey, among three other glyphs of the same colour. It is now in the header itself,
            // above the A / K / SFI bars and to the right of the undo icon - see BuildClusterHeaderPanel.
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(minimizeBtn);
            buttons.Children.Add(clusterMaxRestoreBtn);
            buttons.Children.Add(closeBtn);
            DockPanel.SetDock(buttons, Dock.Right);

            // Keep on top: Log4OM's up arrow at the top-left (KeepOnTopButton, WindowBounds.cs) - the same
            // switch as Options > User Interface > Always on top.
            var keepOnTop = new KeepOnTopButton { SettingName = "TopmostCluster", Margin = new Thickness(4, 0, 0, 0) };
            DockPanel.SetDock(keepOnTop, Dock.Left);

            var icon = new Image { Source = new BitmapImage(new Uri("Images/crown.png", UriKind.Relative)), Width = 16, Height = 16, Margin = new Thickness(4, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            // Resource references (not brush snapshots) so the title bar follows a live scheme
            // switch -- a snapshot froze whatever theme was active when the window opened, leaving
            // a dark bar on a light scheme after toggling.
            var titleText = new TextBlock { Text = "Cluster", FontSize = 15, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            titleText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var dock = new DockPanel { LastChildFill = true };
            dock.Children.Add(buttons);
            dock.Children.Add(keepOnTop);
            dock.Children.Add(icon);
            dock.Children.Add(titleText);

            var bar = new Border { Height = 32, Child = dock };
            bar.SetResourceReference(Border.BackgroundProperty, "TitleBarBg");
            WindowFit.SetIsTitleBar(bar, true);
            return bar;
        }

        // The gear opens the Cluster Settings window: one home for the cluster's display/behaviour
        // settings. Single instance -- clicking the gear again focuses the open window.
        private void OpenClusterSettingsWindow()
        {
            // The two LoTW options are mutually exclusive. A stale config (or an older build) can have
            // both saved as on; if so, keep the mark and drop the filter so they never load both-checked.
            if (Properties.Settings.Default.ClusterShowLotw && Properties.Settings.Default.ClusterLotwOnly)
            {
                Properties.Settings.Default.ClusterLotwOnly = false;
                Properties.Settings.Default.Save();
            }

            if (clusterSettingsWindow != null)
            {
                clusterSettingsWindow.Activate();
                return;
            }

            var win = new ClusterSettingsWindow(this);
            clusterSettingsWindow = win;
            win.Closed += (s, e) => clusterSettingsWindow = null;
            win.Show();
        }

        // "Show LoTW" toggle: turn the yellow LoTW row highlight on/off. Repaint the grid so every
        // visible row re-reads RowBackground (which is gated on this setting).
        internal void SetClusterShowLotw(bool on)
        {
            Properties.Settings.Default.ClusterShowLotw = on;
            Properties.Settings.Default.Save();
            CallsignLook.RaiseChanged();   // the decoded text looks the same
            try { clusterSpotsGrid?.Items.Refresh(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // "LoTW only" toggle: show only LoTW spots. Re-run the visible-spot filter (which now honors it).
        internal void SetClusterLotwOnly(bool on)
        {
            Properties.Settings.Default.ClusterLotwOnly = on;
            Properties.Settings.Default.Save();
            RefreshClusterVisibleSpots();
        }

        // Keeps the Cluster window's maximize/restore glyph in sync, same reasoning as MainWindow_StateChanged.
        private void ClusterWindow_StateChanged(object sender, EventArgs e)
        {
            // REMEMBERS BEING MINIMIZED, so a cluster he put on the taskbar starts there next time
            // (GenerateNewClusterWindow). Maximized and Normal both count as "not minimized".
            bool minimizedNow = clusterWindow.WindowState == WindowState.Minimized;
            if (Properties.Settings.Default.ClusterWindowMinimized != minimizedNow)
            {
                Properties.Settings.Default.ClusterWindowMinimized = minimizedNow;
                SettingsFlush.RequestSave();
            }

            if (clusterMaxRestoreBtn == null) return;
            bool maximized = clusterWindow.WindowState == WindowState.Maximized;
            clusterMaxRestoreBtn.Content = maximized ? "\uE923" : "\uE922";
            clusterMaxRestoreBtn.ToolTip = maximized ? "Restore Down" : "Maximize";
        }

        private void ClusterWindow_Closed(object sender, EventArgs e)
        {
            StopPropagationUpdates();

            Properties.Settings.Default.ClusterColWidthDX = clusterDxColumn != null ? clusterDxColumn.ActualWidth : Properties.Settings.Default.ClusterColWidthDX;
            Properties.Settings.Default.ClusterColWidthSpotter = clusterSpotterColumn != null ? clusterSpotterColumn.ActualWidth : Properties.Settings.Default.ClusterColWidthSpotter;
            if (clusterCountryColumn != null)
            {
                SaveClusterCountryColumnWidthSetting(clusterCountryColumn.ActualWidth);
                SaveClusterCountryColumnDisplayIndexSetting(clusterCountryColumn.DisplayIndex);
            }
            Properties.Settings.Default.ClusterColWidthFreq = clusterFreqColumn != null ? clusterFreqColumn.ActualWidth : Properties.Settings.Default.ClusterColWidthFreq;
            Properties.Settings.Default.ClusterColWidthUtc = clusterUtcColumn != null ? clusterUtcColumn.ActualWidth : Properties.Settings.Default.ClusterColWidthUtc;
            Properties.Settings.Default.ClusterColWidthMode = clusterModeColumn != null ? clusterModeColumn.ActualWidth : Properties.Settings.Default.ClusterColWidthMode;
            Properties.Settings.Default.ClusterColWidthComment = clusterCommentColumn != null ? clusterCommentColumn.ActualWidth : Properties.Settings.Default.ClusterColWidthComment;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            if (clusterSettingsWindow != null)
            {
                clusterSettingsWindow.Close();
                clusterSettingsWindow = null;
            }

            // Only close WebSocket and clear map if cluster is being deactivated, not just hidden
            if (!Properties.Settings.Default.ClusterActive)
            {
                CloseClusterWebSocket();
                ClearClusterSpotsFromMap();
                clusterVisibleSpots = null;
                clusterWorkedCountries = null;
            }

            try { _clusterWidthHandlerCleanup?.Invoke(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            _clusterWidthHandlerCleanup = null;
            clusterUndoButton = null;
            clusterUndoCountText = null;
            clusterSpotCountText = null;
            clusterSpotCountBadge = null;
            clusterLegendPanel = null;
            clusterNewCountryCountText = null;
            _clusterNewCountryBlinkTimer?.Stop();
            _clusterNewCountryBlinkTimer = null;
            _lastNewCountryCount = 0;
            clusterActiveBandIndicatorText = null;
            clusterDxColumn = null;
            clusterSpotterColumn = null;
            clusterFreqColumn = null;
            clusterUtcColumn = null;
            clusterCountryColumn = null;
            clusterModeColumn = null;
            clusterCommentColumn = null;
            clusterSpotsScrollViewer = null;
            clusterSpotsRowsArea = null;
            clusterLiveScaleOn = false;
            clusterLiveScaleBtn = null;
            clusterCenterLine = null;
            clusterCenterLineBand = null;
            clusterCenterLineFreqText = null;
            clusterLiveScaleRowsHost = null;
            _clusterScalePad = 0; _clusterScaleShift.Y = 0;
            clusterLastMinutesFilterPanel = null;
            clusterBandSelectorPanel = null;
            clusterModeSelectorPanel = null;
            clusterAlertsBtn = null;
            clusterOnlyAlertsBtn = null;
            clusterAlertsFrame = null;
            clusterAlertsCountText = null;
            clusterAlertStrip = null;
            clusterAlertStripScroller = null;
            clusterAlertStripSpots = null;
            clusterBandSpotCountTexts.Clear();
            clusterLastMinutesComboBox = null;
            clusterBandFilterAllBtn = null;
            clusterBandFilterPreSelectedBtn = null;
            clusterBandFilterActiveBtn = null;
            clusterShowBandsPanel = null;
            if (clusterSingleClickOpenQrzTimer != null)
            {
                clusterSingleClickOpenQrzTimer.Stop();
                clusterSingleClickOpenQrzTimer.Tick -= ClusterSingleClickOpenQrzTimer_Tick;
                clusterSingleClickOpenQrzTimer = null;
            }
            clusterPendingQrzCallsign = null;
            // Keep the shared undo history when the cluster window closes — the main-GUI undo icon still
            // uses it. (Previously this stack was cluster-only and was cleared here.) Refresh the main
            // icon so it reflects the history now that the cluster button is going away.
            clusterWindow = null;
            UpdateLogRadioUndoButtonState();
        }

        private void EnsureClusterWindowOnScreen()
        {
            if (clusterWindow == null)
                return;

            // Check if window position is valid (not off-screen or at invalid coordinates)
            bool needsRepositioning = false;

            // Get screen bounds
            var screenWidth = SystemParameters.VirtualScreenWidth;
            var screenHeight = SystemParameters.VirtualScreenHeight;
            var screenLeft = SystemParameters.VirtualScreenLeft;
            var screenTop = SystemParameters.VirtualScreenTop;

            // Check if window is completely off-screen or at invalid position
            if (clusterWindow.Left < screenLeft - clusterWindow.Width + 50 ||
                clusterWindow.Left > screenLeft + screenWidth - 50 ||
                clusterWindow.Top < screenTop - clusterWindow.Height + 50 ||
                clusterWindow.Top > screenTop + screenHeight - 50)
            {
                needsRepositioning = true;
            }

            // If invalid, position relative to main window
            if (needsRepositioning && this.IsLoaded)
            {
                clusterWindow.Left = this.Left + 50;
                clusterWindow.Top = this.Top + 50;
            }
        }

        // ONCE PER INSTALLATION: 4 m joined the band row (2026-12-14) and made it one box longer. A
        // cluster left at its old width would pay for that with one of the A/K/SFI bars, so it is made
        // that much wider - to the right only, and never past the edge of the desktop. An operator who
        // had every band ticked gets 4 m ticked too; anyone who picked his bands keeps his choice.
        private static void MakeRoomForFourMeters()
        {
            var s = Properties.Settings.Default;
            if (s.ClusterFourMetersAdded) return;
            s.ClusterFourMetersAdded = true;

            if (s.ClusterWindowWidth > 0)
            {
                double room = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
                              - (s.ClusterWindowLeft + s.ClusterWindowWidth);
                s.ClusterWindowWidth += Math.Max(0, Math.Min(ClusterFourMetersWidth, room));
            }

            s.ClusterEnabledBands = AddFourMeters(s.ClusterEnabledBands);
            SettingsFlush.RequestSave();
        }

        // The ticked bands with 4 m added when every other band is ticked; otherwise as they were.
        internal static string AddFourMeters(string enabledBands)
        {
            var ticked = new HashSet<string>((enabledBands ?? string.Empty)
                .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(b => b.Trim()),
                StringComparer.OrdinalIgnoreCase);
            return ClusterBandOptions.All(b => b == "4" || ticked.Contains(b))
                ? string.Join(",", ClusterBandOptions) : enabledBands;
        }

        private void ClusterWindow_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (clusterWindow == null)
            {
                return;
            }

            if (clusterWindow.Width >= 0)
                Properties.Settings.Default.ClusterWindowWidth = clusterWindow.Width;
            if (clusterWindow.Height >= 0)
                Properties.Settings.Default.ClusterWindowHeight = clusterWindow.Height;
            SettingsFlush.RequestSave();   // fires per pixel while resizing; debounce the disk write
        }

        private void ApplyClusterWindowSetting()
        {
            // Start cluster connection if Active, regardless of visibility
            if (Properties.Settings.Default.ClusterActive)
            {
                // Initialize cluster structures and start WebSocket
                HandleClusterActiveChanged(true);
            }
            else
            {
                // Clean up cluster if not active
                if (clusterWindow != null)
                {
                    clusterWindow.Close();
                    clusterWindow = null;
                }
            }
        }
    }
}
