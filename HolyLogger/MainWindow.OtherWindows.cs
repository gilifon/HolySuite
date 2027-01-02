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
    // Menu items that open other windows, folders and web pages.
    public partial class MainWindow
    {
        // The report the notice in the status bar is about, so clicking it opens that file.
        private string _lastReportPath;

        // A report was written, somewhere in the program. Raised on whatever thread wrote it - an
        // upload runs on a worker - so the hop to the UI happens here.
        private void OnReportWritten(string path)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action<string>(OnReportWritten), path);
                return;
            }

            // NOT IN THE STATUS BAR. That strip already carries the QSO count, the Holyland squares,
            // the DXCC total, the rig, the clock and the frequency mode - it is a dashboard, not a
            // place for passing announcements, and one more thing appearing and vanishing in it makes
            // the rest harder to read. Remembered here for File > Open Reports Folder and for whatever
            // is chosen to show it.
            _lastReportPath = path;
        }

        private void ReportsFolderMenuItem_Click(object sender, RoutedEventArgs e)
        {
            Reports.OpenFolder();
        }

        private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Close() runs the normal Window_Closing path (unsaved-QSO guard + upload-on-exit),
            // unlike Application.Shutdown() which force-tears-down and can skip that flow.
            this.Close();
        }
        private void OpenFolderItem_Click(object sender, RoutedEventArgs e)
        {
            Process.Start(AppDomain.CurrentDomain.BaseDirectory);
        }

        private void ExpotCSVMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Export the ACTIVE log only (the "(Active Log)" menu label), via the shared helper.
            ExportQsosToCsv(dal.GetQSOsForLog(dal.ActiveLogId), this);
        }

        private void ResetRecentQSOCounterMenuItem_Click(object sender, RoutedEventArgs e)
        {
            Properties.Settings.Default.RecentQSOCounter = 0;
        }

        private void UploadMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (logupload != null)
            {
                var existingWindow = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == logupload /* return "true" if 'w' is the window your are about to open */);

                if (existingWindow != null)
                {
                    existingWindow.Activate();
                }
                else
                {
                    GenerateNewLogUploasWindow();
                }
            }
            else
            {
                GenerateNewLogUploasWindow();
            }
        }

        private void GenerateNewLogUploasWindow()
        {
            // The log that is open is the one sent, whatever kind it is - so he is told which one first.
            if (!HolyMessageBox.ShowConfirm("Upload the log **" + SafeActiveLogName() + "** to IARC?",
                                            "Log Upload", HolyMsgType.Info, this, fitLongestLine: true))
                return;

            logupload = new LogUploadWindow();
            logupload.Left = Properties.Settings.Default.LogUploadWindowLeft < 0 ? 0 : Properties.Settings.Default.LogUploadWindowLeft;
            logupload.Top = Properties.Settings.Default.LogUploadWindowTop < 0 ? 0 : Properties.Settings.Default.LogUploadWindowTop;
            logupload.SendLog += L_SendLog;
            logupload.Show();
        }

        private void SearchMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireActiveLog("search")) return;
            OpenSearchWindow();
        }

        // Opens the Search window (or re-activates the existing one). If a callsign is supplied
        // (e.g. from a log-row right-click), the Callsign box is pre-filled so the user only has
        // to press Search.
        private void OpenSearchWindow(string presetCallsign = null)
        {
            if (searchWindow != null && searchWindow.IsLoaded)
            {
                if (!string.IsNullOrWhiteSpace(presetCallsign))
                    searchWindow.SetCallsign(presetCallsign, runSearch: true);
                searchWindow.Activate();
                return;
            }
            // NO OWNER, DELIBERATELY. An owned window is pinned above its owner for ever: the Workshop
            // sat over the main window and clicking the main window could not bring it forward. It is
            // not a dialog - it is a second place to work, open for as long as the operator wants - so
            // it is a window in its own right, orderable like any other, with its own taskbar button
            // and its own minimise.
            //
            // Nothing is left running by this: the app is ShutdownMode="OnMainWindowClose", and the
            // main window closes this one explicitly on its way out.
            searchWindow = new SearchWindow(Qsos, SafeActiveLogName());
            searchWindow.Closed += (s, _) => searchWindow = null;
            searchWindow.EnableStatistics(OpenFilteredStatistics);
            searchWindow.Show();
            if (!string.IsNullOrWhiteSpace(presetCallsign))
                searchWindow.SetCallsign(presetCallsign, runSearch: true);
        }

        // Opens the Search window filtered by a country and runs the search — used from the
        // Statistics window's worked-countries list.
        private void OpenSearchWindowForCountry(string country)
        {
            if (string.IsNullOrWhiteSpace(country)) return;
            if (searchWindow != null && searchWindow.IsLoaded)
            {
                searchWindow.SetCountry(country, runSearch: true);
                searchWindow.Activate();
                return;
            }
            searchWindow = new SearchWindow(Qsos, SafeActiveLogName());   // no owner - see OpenSearchWindow
            searchWindow.Closed += (s, _) => searchWindow = null;
            searchWindow.EnableStatistics(OpenFilteredStatistics);
            searchWindow.Show();
            searchWindow.SetCountry(country, runSearch: true);
        }

        private void StatisticsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Statistics are a log's statistics, and confirmations are fetched INTO a log. With none
            // open the window would offer to check LoTW for a log that is not there.
            if (!RequireActiveLog("show statistics for")) return;
            OpenStatisticsWindow();
        }

        // Opens the Statistics window (or re-activates the existing one). Single-instance like the
        // Search window; it gets the full QSO collection to compute stats from.
        private void OpenStatisticsWindow()
        {
            if (statisticsWindow != null && statisticsWindow.IsLoaded)
            {
                statisticsWindow.Activate();
                return;
            }
            statisticsWindow = new StatisticsWindow(Qsos);
            statisticsWindow.Dal = dal;
            statisticsWindow.CountrySearchRequested += OpenSearchWindowForCountry;
            statisticsWindow.QsoSubsetRequested += OpenWorkshopForSubset;

            // A subset Workshop opened from a figure in this window is OWNED by it, so that opening it
            // does not throw the main GUI in front (see OpenWorkshopForSubset). An owned window is
            // closed with its owner, and that part is wrong here: the Workshop is where QSOs get
            // edited, uploaded and deleted, and closing a window of numbers must not take it away
            // mid-job. So hand it to the main window on the way out - it stays open, and from then on
            // behaves like any other Workshop.
            statisticsWindow.Closing += (s, _) =>
            {
                if (subsetWorkshop != null && subsetWorkshop.IsLoaded
                    && ReferenceEquals(subsetWorkshop.Owner, s))
                    subsetWorkshop.Owner = this;
            };
            statisticsWindow.Closed += (s, _) => statisticsWindow = null;
            statisticsWindow.Show();
        }

        // THE STATISTICS OF A FILTERED LIST - the Workshop's "Statistics" button. A SECOND Statistics
        // window, not the log's own: that one stays the whole log's, with its downloads. Single-instance
        // in its own right: asking again closes the old one and opens the new list in its place (the
        // placement is remembered, so it comes back where it was).
        private StatisticsWindow filteredStatisticsWindow;

        private void OpenFilteredStatistics(ObservableCollection<QSO> rows)
        {
            if (rows == null || rows.Count == 0) return;
            try
            {
                if (filteredStatisticsWindow != null && filteredStatisticsWindow.IsLoaded)
                    filteredStatisticsWindow.Close();

                int logTotal = Qsos != null ? Qsos.Count : rows.Count;
                var win = new StatisticsWindow(rows, $"{rows.Count:N0} of {logTotal:N0} QSOs");
                win.Dal = dal;
                win.CountrySearchRequested += OpenSearchWindowForCountry;
                win.QsoSubsetRequested += OpenWorkshopForSubset;
                win.Closed += (s, _) => { if (ReferenceEquals(filteredStatisticsWindow, s)) filteredStatisticsWindow = null; };
                filteredStatisticsWindow = win;
                win.Show();
            }
            catch (System.Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Could not open the statistics for those QSOs.\n\n"
                    + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Statistics", this);
            }
        }

        // A Log Workshop over a SLICE of the log - the QSOs behind a figure the Statistics window shows,
        // e.g. the deleted DXCC entities behind its "N deleted" link.
        //
        // A SECOND Workshop, not the main one: that one is the operator's view of the whole log, and
        // quietly repointing it at seven QSOs would take their working window away from them. This one is
        // single-instance in its own right, so asking twice re-uses it rather than stacking windows, and
        // its caption names the slice so a small count cannot be mistaken for a shrunken log.
        private SearchWindow subsetWorkshop;

        private void OpenWorkshopForSubset(ObservableCollection<QSO> qsos, string what)
        {
            if (qsos == null || qsos.Count == 0) return;
            string label = (what ?? "selected QSOs") + " — " + SafeActiveLogName();

            // OWNED BY THE WINDOW THE OPERATOR CAME FROM, not by the main window. Windows raises the
            // whole owner chain when an owned window opens, so owning this from the main window threw
            // the ENTIRE main GUI in front of the Statistics window on the way - the operator clicked
            // "3 deleted" and watched the log they were not looking at come up first. Owned from the
            // Statistics window, the only window raised is the one already on screen.
            //
            // Ownership by Statistics would normally mean this window closes with it. It must not:
            // OpenStatisticsWindow hands it to the main window as Statistics closes, so it survives.
            Window owner = (statisticsWindow != null && statisticsWindow.IsLoaded)
                ? (Window)statisticsWindow
                : this;
            try
            {
                if (subsetWorkshop != null && subsetWorkshop.IsLoaded)
                {
                    subsetWorkshop.SetTitleLog(label);
                    subsetWorkshop.ReplaceSource(qsos);
                    subsetWorkshop.IgnoreClicksBriefly();   // a double-click must not tick a row
                    subsetWorkshop.Activate();
                    return;
                }
                subsetWorkshop = new SearchWindow(qsos, label) { Owner = owner };
                subsetWorkshop.Closed += (s, _) => subsetWorkshop = null;
                subsetWorkshop.EnableStatistics(OpenFilteredStatistics);
                subsetWorkshop.IgnoreClicksBriefly();       // a double-click must not tick a row
                subsetWorkshop.Show();
            }
            catch (System.Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Could not open the Log Workshop for those QSOs.\n\n"
                    + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Log Workshop", this);
            }
        }

        private void OptionsMenuItemMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (options != null)
            {
                var existingWindow = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == options /* return "true" if 'w' is the window your are about to open */);
                GetRigTypes();

                if (existingWindow != null)
                {
                    // FORWARD, WHATEVER IT IS DOING. Activate alone does nothing for a minimized window,
                    // and left one buried behind the main window: "pressing Tools > Options does not
                    // open the setting window". Restored, shown, and lifted over everything for an
                    // instant, then put back to an ordinary window.
                    if (existingWindow.WindowState == WindowState.Minimized) existingWindow.WindowState = WindowState.Normal;
                    existingWindow.Show();
                    existingWindow.Activate();
                    existingWindow.Topmost = true;
                    existingWindow.Topmost = false;
                    existingWindow.Focus();
                }
                else
                {
                    GenerateNewOptionsWindow();
                }
            }
            else
            {
                GenerateNewOptionsWindow();
            }
            // Taken off before it is put on: this runs at every Tools > Options, and without it the
            // same Options window called the handler once for each time it had been opened.
            options.GeneralSettingsControlControlInstance.OmniRigEngine_Changed -= GeneralSettingsControlControlInstance_OmniRigEngine_Changed;
            options.GeneralSettingsControlControlInstance.OmniRigEngine_Changed += GeneralSettingsControlControlInstance_OmniRigEngine_Changed;
            options.GeneralSettingsControlControlInstance.Rig1 = Rig1;
            options.GeneralSettingsControlControlInstance.Rig2 = Rig2;
        }

        // Open Options on the General page — where the app-wide Sounds settings live. Used by the
        // "Sounds" link in the Cluster Settings window so the operator can jump straight there.
        internal void OpenOptionsOnGeneralPage()
        {
            try
            {
                bool inTour = WizardSpotlight.Running;
                OptionsMenuItemMenuItem_Click(null, null);
                if (options != null)
                {
                    var win = options;
                    win.GeneralItem.IsSelected = true;
                    win.Activate();
                    var g = win.GeneralSettingsControlControlInstance;
                    if (g == null) return;
                    // THE BOX IS LIT (his report, 2026-12-09: the page opened and showed nothing). Done,
                    // Options closes again if the Setup Wizard's tour sent him here, and the tour goes on.
                    win.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            WizardSpotlight.ShowAside(win,
                                new WizardSpotlight.Part("Select audio device: the cluster alert sounds play here.\n"
                                    + "Pick your speakers, not the radio's USB codec.", GroupBoxOf(g.CB_SoundDevice)),
                                () => { if (inTour) { try { win.Close(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); } } });
                        }
                        catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    }), System.Windows.Threading.DispatcherPriority.Loaded);
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The gear at the end of the menu line: exactly Tools > Options.
        private void MainSettingsGear_Click(object sender, RoutedEventArgs e)
        {
            OptionsMenuItemMenuItem_Click(sender, e);
        }

        // Open Options on the General page, at the CW Decoder box - the gear on the CW decoder's bar.
        internal void OpenOptionsOnCwDecoder()
        {
            try
            {
                OptionsMenuItemMenuItem_Click(null, null);
                if (options != null)
                {
                    options.GeneralItem.IsSelected = true;
                    options.Activate();
                    options.GeneralSettingsControlControlInstance?.FocusCwPitch();
                    options.GeneralSettingsControlControlInstance?.ShowCwDecoderBox();
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Open Options on the General page, where RTTY sending is set. Used by the RTTY decoder's gear.
        internal void OpenOptionsOnRtty()
        {
            try
            {
                OptionsMenuItemMenuItem_Click(null, null);
                if (options != null)
                {
                    options.GeneralItem.IsSelected = true;
                    options.Activate();
                    options.GeneralSettingsControlControlInstance?.ShowRttyBox();
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Open Options on the Radio Control Panel page — the band frequencies the panel's buttons
        // send the radio to. Used by the gear beside the panel's frequency box.
        internal void OpenOptionsOnRadioPanelPage()
        {
            try
            {
                OptionsMenuItemMenuItem_Click(null, null);
                if (options != null)
                {
                    options.RadioPanelItem.IsSelected = true;
                    options.Activate();
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Open Options on the General page with focus + the mouse pointer parked on the
        // "Validate for HAM frequency" checkbox. Reached from the "here" link in the warning above.
        internal void OpenOptionsOnHamFreqValidation()
        {
            try
            {
                OptionsMenuItemMenuItem_Click(null, null);
                if (options != null)
                {
                    options.GeneralItem.IsSelected = true;
                    options.Activate();
                    options.GeneralSettingsControlControlInstance?.FocusHamFrequencyValidation();
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private enum OnlineLogger { Lotw, Eqsl, Qrz, Clublog }

        private void MyLotwMenuItem_Click(object sender, RoutedEventArgs e)    => OpenLoggerPersonalArea(OnlineLogger.Lotw);
        private void MyEqslMenuItem_Click(object sender, RoutedEventArgs e)    => OpenLoggerPersonalArea(OnlineLogger.Eqsl);
        private void MyQrzMenuItem_Click(object sender, RoutedEventArgs e)     => OpenLoggerPersonalArea(OnlineLogger.Qrz);
        private void MyClublogMenuItem_Click(object sender, RoutedEventArgs e) => OpenLoggerPersonalArea(OnlineLogger.Clublog);

        private ChannelsWindow _channelsWindow;

        // ── ABOVE EVERY OTHER PROGRAM ───────────────────────────────────────────────────────────
        //
        // Options > User Interface > "Always on top", one tick per window. Topmost, not Owner: Owner
        // only holds a window above HolyLogger's own, and what he asked for is above the browser and
        // the digital-mode programs as well.
        //
        // A TICK EACH, deliberately, and every one off by default. Topmost is heavy-handed - the QRZ
        // photo window was Topmost once and buried the Channels window, which then could not be raised
        // by clicking and had no title bar left to drag (see ShowQrzPhotoWindow). One window at a time,
        // chosen by the operator, is the safe version of that.
        //
        // Called when a tick changes and when each window is built, so a window opened later comes up
        // the way the ticks say. A window that is not open is simply skipped.
        internal void ApplyAlwaysOnTop()
        {
            var s = Properties.Settings.Default;
            SetTopmost(this, s.TopmostMainWindow);
            SetTopmost(clusterWindow, s.TopmostCluster);
            SetTopmost(radioPanel, s.TopmostControlPanel);
            SetTopmost(_channelsWindow, s.TopmostChannels);
            SetTopmost(cwKeyboard, s.TopmostCwKeyer);
            SetTopmost(qrzPhotoWindow, s.TopmostQrzPhoto);
            // The two decoders have no tick in Options - only their Keep on top arrow (his request,
            // 2026-12-01) - but they are remembered and applied the same way.
            SetTopmost(cwDecodeWindow, s.TopmostCwDecoder);
            SetTopmost(rttyDecodeWindow, s.TopmostRttyDecoder);
        }

        private static void SetTopmost(Window w, bool on)
        {
            if (w == null) return;
            try { if (w.Topmost != on) { w.Topmost = on; KeepInFront.TopmostChanged(w); } }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Opening from the menu ALWAYS starts unpinned. Pinning is a deliberate act that means "bring
        // this back next time"; it must never be inherited just because the window was opened again.
        // Only the pin button itself turns it on, and only the startup path below opens it still pinned.
        private void MyChannelsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (Properties.Settings.Default.ChannelsWindowPinned)
            {
                Properties.Settings.Default.ChannelsWindowPinned = false;
                try { Properties.Settings.Default.Save(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                // Already open (and pinned): just refresh its pin icon to the new state.
                try { _channelsWindow?.RefreshPinButton(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            ShowChannelsWindow();
        }

        // Opens (or focuses) the window WITHOUT touching the pinned state.
        //
        // "Was it open?" is written the moment it opens and the moment it closes, NOT only at shutdown.
        // Recording it at shutdown alone was wrong in one direction that matters: any exit that does not
        // reach DoShutdownCleanup - a crash, an end-of-session teardown - leaves the last "yes" standing
        // for ever, and the window then opens on every start whatever the operator does with it. Written
        // here it is always the truth about the last thing that actually happened to the window.
        private void ShowChannelsWindow()
        {
            if (_channelsWindow != null)
            {
                try { _channelsWindow.Activate(); return; }
                catch { _channelsWindow = null; }
            }
            _channelsWindow = new ChannelsWindow(this);
            ApplyAlwaysOnTop();   // Options > User Interface > Always on top
            _channelsWindow.Closed += (s, ev) => _channelsWindow = null;
            _channelsWindow.Show();
        }

        private void OpenLoggerPersonalArea(OnlineLogger logger)
        {
            string name, url;
            bool configured;
            switch (logger)
            {
                case OnlineLogger.Lotw:
                    name = "LoTW";
                    url = "https://lotw.arrl.org/lotwuser/default";
                    // Uploads use a TQSL certificate (not the web login), so treat LoTW as configured if
                    // EITHER the web credentials or a TQSL path is set -- don't nag someone who already
                    // uploads to LoTW but never entered web credentials.
                    configured = (!string.IsNullOrWhiteSpace(Properties.Settings.Default.LotwWebUser)
                                  && !string.IsNullOrWhiteSpace(Properties.Settings.Default.LotwWebPassword))
                                 || !string.IsNullOrWhiteSpace(Properties.Settings.Default.LotwTqslPath);
                    break;
                case OnlineLogger.Eqsl:
                    name = "eQSL";
                    url = "https://www.eqsl.cc/qslcard/";
                    // eQSL isn't a single login — it's the per-callsign accounts table (eqsl_accounts).
                    // "Configured" means at least one account row exists.
                    configured = HasEqslAccount();
                    break;
                case OnlineLogger.Qrz:
                    name = "QRZ.com";
                    url = "https://www.qrz.com/";
                    // QRZ can be set up as a lookup login (username/password) or a logbook API key.
                    configured = (!string.IsNullOrWhiteSpace(Properties.Settings.Default.qrz_username)
                                  && !string.IsNullOrWhiteSpace(Properties.Settings.Default.qrz_password))
                                 || !string.IsNullOrWhiteSpace(Properties.Settings.Default.qrz_api_key);
                    break;
                default: // Clublog
                    name = "Club Log";
                    url = "https://clublog.org/";
                    configured = !string.IsNullOrWhiteSpace(Properties.Settings.Default.ClublogEmail)
                                 && !string.IsNullOrWhiteSpace(Properties.Settings.Default.ClublogPassword);
                    break;
            }

            if (configured)
            {
                OpenUrlInBrowser(url);
                return;
            }

            bool goToSettings = HolyMessageBox.ShowConfirm(
                $"Your {name} username and password are not set yet.\n\nWould you like to open the {name} settings to enter them?",
                name + " not configured", HolyMsgType.Info, this);
            if (goToSettings)
                OpenLoggerSettings(logger);
        }

        // eQSL is configured when at least one per-callsign account exists in the eqsl_accounts table.
        private bool HasEqslAccount()
        {
            try { return dal != null && dal.GetEqslAccounts().Count > 0; }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private void OpenLoggerSettings(OnlineLogger logger)
        {
            OptionsMenuItemMenuItem_Click(null, null);
            if (options == null) return;
            switch (logger)
            {
                case OnlineLogger.Lotw:    options.LotwItem.IsSelected = true;    break;
                case OnlineLogger.Eqsl:    options.EqslItem.IsSelected = true;    break;
                case OnlineLogger.Qrz:     options.QRZItem.IsSelected = true;     break;
                case OnlineLogger.Clublog: options.ClublogItem.IsSelected = true; break;
            }
        }

        private void OpenUrlInBrowser(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (System.Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Could not open the browser.\n\n" + ex.Message + "\n\n"
                    + "Open the address in your own browser instead.",
                    "Open Link", this);
            }
        }

        private void GenerateNewOptionsWindow()
        {
            // HOW LONG THE SETTINGS WINDOW TAKES TO OPEN, part by part (2026-12-20: 13 s once, 2 s the next time).
            var before = StopClues.Now();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            options = new OptionsWindow();
            long built = clock.ElapsedMilliseconds;
            options.Closed += Options_Closed;

            double savedLeft = Properties.Settings.Default.OptionsWindowLeft;
            double savedTop  = Properties.Settings.Default.OptionsWindowTop;

            if (savedLeft <= 0 && savedTop <= 0)
            {
                options.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            }
            else
            {
                // Use the screen that contains the saved position (multi-monitor aware).
                var screen = System.Windows.Forms.Screen.FromPoint(
                    new System.Drawing.Point((int)savedLeft, (int)savedTop));
                var wa = screen.WorkingArea;
                options.Left = Math.Max(wa.Left, Math.Min(savedLeft, wa.Right  - options.Width));
                options.Top  = Math.Max(wa.Top,  Math.Min(savedTop,  wa.Bottom - options.Height));
            }

            // Subscribe to graphics box mode changes for immediate refresh
            options.UserInterfaceControlInstance.GraphicsBoxModeChanged += UserInterfaceControl_GraphicsBoxModeChanged;
            // "Show Control Panel" acts at once, not when Options is closed.
            options.UserInterfaceControlInstance.ShowRadioControlPanelChanged += (s2, e2) => ApplyRadioControlPanelVisibility();
            // Refresh the QRZ icon as soon as the user tests the connection in QRZ Service options.
            options.QRZServicesControlInstance.ConnectionTested += QRZServiceControl_ConnectionTested;
            // Give the LoTW control access to the database so it can reset the upload queue.
            options.LotwControlInstance.Dal = dal;
            options.LotwControlInstance.CurrentCallsign = TB_MyCallsign.Text?.Trim();
            options.LotwControlInstance.LotwQueueChanged += UpdateLotwMenuCount;
            options.EqslServiceControlInstance.EqslQueueChanged += UpdateEqslQueueIndicator;
            options.QRZServicesControlInstance.QrzQueueChanged += UpdateQrzMenuCount;
            options.ClublogServiceControlInstance.ClublogQueueChanged += UpdateClublogMenuCount;

            long prepared = clock.ElapsedMilliseconds;
            options.Show();
            KeepInFront.Attach(options);   // over our other windows until he closes it
            long shown = clock.ElapsedMilliseconds;
            Log.Warn("SETTINGS WINDOW  opened in " + shown + " ms (built " + built + ", prepared " + (prepared - built)
                     + ", shown " + (shown - prepared) + ")" + StopClues.Since(before));
        }

        private void UserInterfaceControl_GraphicsBoxModeChanged(object sender, EventArgs e)
        {
            // Immediately refresh graphics box display when settings change
            UpdateGraphicsBoxDisplay();
        }

        // Fired when the user presses "Test Connection" in QRZ Service options: light or gray the QRZ
        // icon to match the result, and reuse the freshly obtained session key.
        private void QRZServiceControl_ConnectionTested(bool success, string sessionKey)
        {
            if (success && !string.IsNullOrWhiteSpace(sessionKey))
                _SessionKey = sessionKey;
            SetQrzConnected(success);
        }

        private async void Options_Closed(object sender, EventArgs e)
        {
            OptionsWindow optionWindow = (OptionsWindow)sender;
            // Mirror any credential the operator just entered/changed to the identity-independent store,
            // so it survives the next version upgrade or reinstall even if user.config does not.
            CredentialStore.Backup();
            if(optionWindow.QRZServicesControlInstance.HasChanged)
            {
                _SessionKey = isNetworkAvailable ? await Helper.LoginToQRZAsync() : "";
                // Refresh the QRZ icon to reflect the (possibly corrected) credentials.
                SetQrzConnected(isNetworkAvailable && !string.IsNullOrWhiteSpace(_SessionKey));
            }
            ToggleMatrixControl();
            UpdateSatelliteModeIcon();
            ToggleAzimuthControl();
            RefreshSetupFlag(true);   // a service set up or switched off: the "!" in the title bar follows
            if (optionWindow.GeneralSettingsControlControlInstance.HasChanged)
            {
                SelectRig();
                ShowRigParams();
            }
            if (optionWindow.UserInterfaceControlInstance.HasChanged)
            {
                // The UTC timer always runs now (it also refreshes the QSO Date/Time pickers);
                // UpdateTitleClock() itself shows/hides the clock label per the setting. Not
                // calling StartUTCTimer() again also avoids stacking duplicate Tick handlers.
                UpdateActiveLogTitle();   // keep the "— Log: <name>" suffix; don't reset to the bare title
                UpdateTitleClock();

                ApplyCallsignSuggestionRowsSetting();
            }
            if (optionWindow.SatelliteControlInstance.HasChanged)
            {
                ShowRigParams();
                UpdateSatelliteModeIcon();      // the dish by the clock comes or goes with the mode
                ReloadRadioPanelPresets();      // and the panel drops the HF buttons, or gets them back
            }
            if (optionWindow.RadioControlPanelControlInstance.HasChanged)
            {
                // A band frequency was edited: the open panel rebuilds its buttons around the new one.
                ReloadRadioPanelPresets();
            }
            // Open, close or move the UDP listeners to match the UDP Ports table, which the
            // operator may have just changed (see MainWindow.Udp.cs).
            ApplyUdpListeners();
            // Same for the ADIF Monitor list.
            ApplyAdifMonitors();

            NetworkFlagItem.Visibility = Properties.Settings.Default.ShowNetworkFlag ? Visibility.Visible : Visibility.Collapsed;
            // Lock via IsReadOnly (not IsEnabled) so the field keeps full opacity — a disabled TextBox
            // dims to ~56%, which washed out the lock-blue background and greyed the text.
            ApplyStationBoxLock();
            setLockBtnState();

            // The eQSL accounts table may have changed (a callsign added/removed). Re-evaluate the "!"
            // badge so QSOs whose callsign just became listed show up (or removed ones disappear)
            // immediately, without waiting for the next refresh.
            UpdateEqslQueueIndicator();
            UpdateQrzMenuCount();

            // Save the window position so it reopens in the same place next time.
            Properties.Settings.Default.OptionsWindowLeft = (int)optionWindow.Left;
            Properties.Settings.Default.OptionsWindowTop  = (int)optionWindow.Top;
            Properties.Settings.Default.Save();
        }

        // Fills View > Color Scheme with one radio-checked item per scheme in ThemePalette.Schemes,
        // plus the "Customize Colors" editor entry. Schemes are edited in place, so there is no
        // separate "Custom" entry. Adding a scheme to the palette automatically shows up here.
        private void BuildColorSchemeMenu()
        {
            if (ColorSchemeMenuItem == null) return;
            ColorSchemeMenuItem.Items.Clear();

            foreach (var scheme in ThemePalette.Schemes)
                ColorSchemeMenuItem.Items.Add(MakeSchemeItem(scheme.Id, scheme.DisplayName));

            ColorSchemeMenuItem.Items.Add(new Separator());
            var customize = new MenuItem
            {
                Header = "Customize Current Color Scheme",
                ToolTip = "Change individual colors of the scheme you are using now; your changes are saved to that scheme and can be undone with Reset"
            };
            customize.Click += CustomizeColorsItem_Click;
            ColorSchemeMenuItem.Items.Add(customize);
        }

        private MenuItem MakeSchemeItem(string id, string displayName)
        {
            var item = new MenuItem
            {
                Header = displayName,
                IsCheckable = true,
                IsChecked = id == ThemeManager.CurrentSchemeId,
                Tag = id
            };
            item.Click += ColorSchemeItem_Click;
            return item;
        }

        private void ColorSchemeItem_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as MenuItem)?.Tag is string id)
                ThemeManager.Apply(id);
            RefreshColorSchemeChecks();
        }

        // Re-check exactly the active scheme (clicking a checked radio item must not un-check it).
        private void RefreshColorSchemeChecks()
        {
            foreach (var item in ColorSchemeMenuItem.Items.OfType<MenuItem>())
                if (item.Tag is string id)
                    item.IsChecked = id == ThemeManager.CurrentSchemeId;
        }

        private void CustomizeColorsItem_Click(object sender, RoutedEventArgs e)
        {
            var editor = new ColorSchemeEditorWindow { Owner = this };
            editor.ShowDialog();
            // Edits stay on the active scheme; rebuild only to keep the checkmark correct.
            BuildColorSchemeMenu();
        }

        // Re-run code-driven coloring for the new palette. QSO rows are painted in LoadingRow, so a
        // grid refresh re-fires it against the new theme brushes.
        private void OnThemeChanged()
        {
            try { QSODataGrid?.Items.Refresh(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            // Grid bg/fg and the table headers auto-update via resource references; refresh
            // re-evaluates the per-spot colors (DXForeground / RowBackground) which read the
            // palette at getter time.
            try { clusterSpotsGrid?.Items.Refresh(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            CallsignLook.RaiseChanged();   // callsigns in the decoded text
            try { UpdateEditModeBackground(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }                    // re-theme the QSO entry fields
            try { UpdateStatus(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }                                // re-color the CAT/RIG status text (was hard-coded black)
            try { UpdateContestLabelContrast(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }                  // black/white contest labels per frame brightness
            try { _mapWindow?.Map.ApplyBackground(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }             // the area around the polar globe
        }

        // THE GREEN LIGHT AT THE END OF A LINE IN VIEW (his choice, 2026-12-27, in place of the map's tick):
        // this window is open now. Worked out each time the menu opens, from the windows themselves, so no
        // window has to report that it opened or closed. A minimized window is open too. The light itself
        // is in the menu item's template (Themes/Controls.xaml).
        private void ViewMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            ShowOpenLight(ClusterMenuItem, clusterWindow);
            ShowOpenLight(RadioControlPanelMenuItem, radioPanel);
            ShowOpenLight(CwKeyboardMenuItem, cwKeyboard);
            ShowOpenLight(CwDecodeMenuItem, cwDecodeWindow);
            ShowOpenLight(RttyDecodeMenuItem, rttyDecodeWindow);
            ShowOpenLight(SignboardMenuItem, signboard);
            ShowOpenLight(TimerItem, timerscreen);
            ShowOpenLight(MatrixMenuItem, matrix);
            ShowOpenLight(SpottedMenuItem, _spottedWindow);
            ShowOpenLight(MapMenuItem, _mapWindow);
        }

        private static void ShowOpenLight(MenuItem item, Window window)
        {
            item.Tag = window != null && window.IsVisible ? "WindowOpen" : null;
        }

        private void SignboardMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (signboard != null)
            {
                var existingWindow = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == signboard /* return "true" if 'w' is the window your are about to open */);

                if (existingWindow != null)
                {
                    existingWindow.Activate();
                }
                else
                {
                    GenerateNewSignboardWindow();
                }
            }
            else
            {
                GenerateNewSignboardWindow();
            }

        }

        private void TimerMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (timerscreen != null)
            {
                var existingWindow = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == timerscreen /* return "true" if 'w' is the window your are about to open */);

                if (existingWindow != null)
                {
                    existingWindow.Activate();
                }
                else
                {
                    GenerateNewTimerWindow();
                }
            }
            else
            {
                GenerateNewTimerWindow();
            }

        }

        // The Matrix, the Sign Board and the Timer come back if they were open when the program was
        // last closed. HERE, not in the constructor: each one sets Owner = this, and an owner that has
        // never been shown makes WPF throw - out of the constructor, which took the whole program down
        // before its window appeared. One that fails now is caught and logged, and the rest still open:
        // a window nobody can see must never again stop the log itself from coming up.
        private void ReopenTheWindowsThatWereLeftOpen()
        {
            if (Properties.Settings.Default.MatrixWindowIsOpen)
            {
                try { GenerateNewMatrixWindow(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            if (Properties.Settings.Default.SignBoardWindowIsOpen)
            {
                try { GenerateNewSignboardWindow(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            if (Properties.Settings.Default.TimerWindowIsOpen)
            {
                try { GenerateNewTimerWindow(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // ── A CLEAN FIRST START (his rule, 2026-12-06) ───────────────────────────────────────────────
        //
        // A friend came to 10.0.4 straight from 8.x and the program opened with every window stacked on
        // top of the others - the log, the cluster, the map, the radio panel, the CW keyer - "a very bad
        // start". His rule for any start that did NOT come from a 10.x release in one step (a brand-new
        // install, or an old version brought forward): only THREE windows show - the log, the cluster and
        // the Radio Control Panel - set side by side on the screen the log is on; the program starts in
        // SSB; and the CW decoder and keyer are still switched on, so they come up the moment the mode
        // goes to CW, but not before. An operator coming from the previous release keeps everything as he
        // left it - this never runs for him.
        //
        // How we tell: whatsnew.seen (ReleaseNotes.LastSeenVersion) holds the last version this operator
        // ran, written on every start. Empty, or older than 10, is a start that needs the layout. Read here
        // in the constructor, before the first-start greeting overwrites it with this version - which is
        // also what makes this happen once only.
        internal bool _firstStartLayout;

        private static bool CameFromA10Release()
        {
            try
            {
                string seen = ReleaseNotes.LastSeenVersion;
                return System.Version.TryParse((seen ?? "").Trim(), out System.Version v) && v.Major >= 10;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return true; }   // unsure: leave him as he is
        }

        // HIS CHOICES WIN OVER AN OLD VERSION'S (his rule, 2026-12-07): a friend who uninstalled version 8
        // and installed 10.0.6 got version 8's ticks back, carried over from its user.config. These
        // settings start as his - their defaults in Settings.settings are his values - for a new install
        // and for anyone coming from before 10. Coming from 10.x, the operator's own values stay.
        // Not in the list: anything personal (callsign, keys, paths), one-time markers, isLocked (it
        // locks the My Station boxes), and which windows are open - the layout below decides those.
        private static readonly string[] InstallDefaultSettings =
        {
            "AddQSOWithEnter", "CwAutoSnap", "CwMsgAnswerSet", "CwKeyerQrlOn", "EnableN1MMUDPClient",
            "EnableUDPClient", "MapBlackWhite", "IsParseDuplicates", "UseEqslService", "UseLotwService",
            "UseQrzLogbook",
            "ClusterEnabledModes", "ClusterEnabledBands", "ClusterLatestPerCallsign", "ClusterOnlyAlerts", "ClusterAlertsOn", "ClusterLiveScaleOn",
            "ClusterUseActiveBand", "ClusterBandFilterMode", "ClusterPreferredBandMode", "ClusterBandColors",
            "ClusterLastMinutesFilter", "ClusterAutoFillDxCall", "ClusterHoverPopupEnabled", "ClusterQrzCardOn",
            "ClusterNewCountrySoundOn", "ClusterNewCountrySound", "ClusterAlertCallSoundOn",
            "ClusterAlertCallSound", "ClusterUnconfirmedSoundOn", "ClusterUnconfirmedSound",
        };

        private static void ResetToInstallDefaults()
        {
            var s = Properties.Settings.Default;
            foreach (string name in InstallDefaultSettings)
            {
                try
                {
                    var p = s.Properties[name];
                    if (p == null) { Log.Warn("FIRST START: no setting " + name); continue; }
                    s[name] = System.ComponentModel.TypeDescriptor.GetConverter(p.PropertyType)
                                  .ConvertFromInvariantString((p.DefaultValue as string) ?? "");
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            Log.Warn("FIRST START: " + InstallDefaultSettings.Length + " settings set to the install defaults.");
        }

        // The same arrangement as View > Window Layout > Factory Layout, once the log, the Radio Control
        // Panel and the Cluster are on the screen (they open on the log's first paint).
        private void RunFactoryLayoutWhenShown()
        {
            EventHandler once = null;
            once = (s, e) =>
            {
                ContentRendered -= once;
                var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                wait.Tick += (s2, e2) =>
                {
                    wait.Stop();
                    try { ResetWindowLayout(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
                wait.Start();
            };
            ContentRendered += once;
        }

        private void ApplyFirstStartLayoutIfNeeded()
        {
            if (CameFromA10Release()) return;
            _firstStartLayout = true;
            ResetToInstallDefaults();
            RunFactoryLayoutWhenShown();
            try
            {
                var s = Properties.Settings.Default;

                // The three that show.
                s.ShowClusterWindowOption = true;
                s.ShowRadioControlPanel = true;
                s.RadioPanelMinimized = false;

                // The map shows too, pinned on the main window, so a new user sees it for sure
                // (View > Map is ticked). His call, 2026-12-15.
                s.ShowMapWindow = true;
                s.MapWindowPinned = true;

                // Everything else that would open by itself at the start stays shut until he asks for it.
                s.MatrixWindowIsOpen = false;
                s.SignBoardWindowIsOpen = false;
                s.TimerWindowIsOpen = false;
                s.ChannelsWindowWasOpen = false;

                // CW windows: on, so CW brings them up - and the start is SSB, so it does not.
                s.CwDecodeWindowWasOpen = true;
                s.CwKeyerWindowWasOpen = true;
                s.Mode = "SSB";

                // SIDE BY SIDE on the screen the log was going to open on: the log at the top-left, the
                // panel at its right, the cluster to the right of the panel. A screen too narrow for all
                // three (1600x900 at 125% is 1280 wide) puts the cluster in the bottom-right corner, where
                // it covers the least of the log and every title bar can still be grabbed.
                Rect wa = WorkAreaContaining(
                    IsPositionOnScreen(s.MainWindowLeft, s.MainWindowTop) ? s.MainWindowLeft + 40 : SystemParameters.WorkArea.Left + 40,
                    IsPositionOnScreen(s.MainWindowLeft, s.MainWindowTop) ? s.MainWindowTop + 10 : SystemParameters.WorkArea.Top + 10);

                double mainW = Math.Min(s.MainWindowWidth > 0 ? s.MainWindowWidth : 760, wa.Width);
                double mainH = Math.Min(s.MainWindowHeight > 0 ? s.MainWindowHeight : 660, wa.Height);
                s.MainWindowWidth = mainW;
                s.MainWindowHeight = mainH;
                s.MainWindowLeft = wa.Left;
                s.MainWindowTop = wa.Top;

                const double panelW = 248;   // RadioControlPanelWindow.xaml
                double panelLeft = Math.Min(wa.Left + mainW, wa.Right - panelW);
                s.RadioPanelWindowLeft = Math.Max(panelLeft, wa.Left + 1);
                s.RadioPanelWindowTop = wa.Top + 1;

                double clW = Math.Min(s.ClusterWindowWidth > 0 ? s.ClusterWindowWidth : 700, wa.Width);
                double clH = Math.Min(s.ClusterWindowHeight > 0 ? s.ClusterWindowHeight : 420, wa.Height);
                s.ClusterWindowWidth = clW;
                s.ClusterWindowHeight = clH;
                if (panelLeft + panelW + clW <= wa.Right)
                {
                    s.ClusterWindowLeft = panelLeft + panelW;
                    s.ClusterWindowTop = wa.Top;
                }
                else
                {
                    s.ClusterWindowLeft = wa.Right - clW;
                    s.ClusterWindowTop = wa.Bottom - clH;
                }

                s.Save();
                Log.Warn($"FIRST START: clean layout (last version seen '{ReleaseNotes.LastSeenVersion}'), screen {wa}, "
                         + $"log {s.MainWindowLeft},{s.MainWindowTop} {mainW}x{mainH}, panel {s.RadioPanelWindowLeft},{s.RadioPanelWindowTop}, "
                         + $"cluster {s.ClusterWindowLeft},{s.ClusterWindowTop} {clW}x{clH}.");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void GenerateNewSignboardWindow()
        {
            signboard = new SignboardWindow(TB_MyCallsign.Text, TB_MyHolyland.Text, TB_MyLocator.Text) { Owner = this };

            // One handler for the life of the window, as with the contest grid copy: it follows
            // whichever signboard is current.
            if (!_signboardLocatorWired)
            {
                _signboardLocatorWired = true;
                TB_MyLocator.TextChanged += (s, e) =>
                {
                    if (signboard != null) signboard.signboardData.Locator = TB_MyLocator.Text;
                };
            }

            // Same as the Timer above: a position saved on a monitor that has since gone opens the
            // window where it cannot be seen, and clamping only negatives never noticed.
            double left = Properties.Settings.Default.SignBoardWindowLeft;
            double top = Properties.Settings.Default.SignBoardWindowTop;
            if (IsPositionOnScreen(left, top))
            {
                signboard.Left = left;
                signboard.Top = top;
            }
            else
            {
                signboard.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }

            double w = Properties.Settings.Default.SignBoardWindowWidth;
            double h = Properties.Settings.Default.SignBoardWindowHeight;
            if (w >= 120) signboard.Width = w;
            if (h >= 120) signboard.Height = h;

            // Remember open/closed. Closed by the USER clears it; closed because the program is closing
            // does not, so the window comes back on the next start.
            var thisSignboard = signboard;
            thisSignboard.Closed += (s2, e2) =>
            {
                if (_isShutdownCleanupDone || _closeInProgress) return;
                Properties.Settings.Default.SignBoardWindowIsOpen = false;
                try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            };

            signboard.Show();
            Properties.Settings.Default.SignBoardWindowIsOpen = true;
            try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void GenerateNewTimerWindow()
        {
            timerscreen = new TimerWindow("kuku") { Owner = this };

            // "PRESSING TIMER DOES NOTHING." It did open - at Left 2,998, Top 832, saved from a monitor
            // that was not there any more, so it opened where nothing could show it. The old line only
            // pulled a NEGATIVE position back to zero, which says nothing about whether the spot exists:
            // 2,998 is a perfectly positive number and perfectly out of reach. Same test the Matrix
            // window already uses - is the title bar somewhere a mouse can reach it? - and if not, the
            // window opens over the program that opened it instead.
            double left = Properties.Settings.Default.TimerWindowLeft;
            double top = Properties.Settings.Default.TimerWindowTop;
            if (IsPositionOnScreen(left, top))
            {
                timerscreen.Left = left;
                timerscreen.Top = top;
            }
            else
            {
                timerscreen.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }

            // A saved size of nothing is not a size. Zero came from a session that never got to paint
            // the window, and restoring it opens a window with no window in it.
            double w = Properties.Settings.Default.TimerWindowWidth;
            double h = Properties.Settings.Default.TimerWindowHeight;
            if (w >= 120) timerscreen.Width = w;
            if (h >= 120) timerscreen.Height = h;

            timerscreen.Show();
        }

        private void MatrixMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (matrix != null)
            {
                var existingWindow = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == matrix); /* return "true" if 'w' is the window your are about to open */

                if (existingWindow != null)
                {
                    existingWindow.Activate();
                }
                else
                {
                    GenerateNewMatrixWindow();
                }
            }
            else
            {
                GenerateNewMatrixWindow();
            }
        }

        
        private void GenerateNewMatrixWindow()
        {
            matrix = new MatrixWindow { Owner = this };
            ApplyMatrixModes();

            // A saved spot is used only when it is REACHABLE. Clamping a negative Left to 0 - what this
            // used to do - is not a fix but a bug of its own: on a desk whose second monitor sits to the
            // LEFT of the primary, every position on that monitor is negative, so the clamp dragged this
            // window onto the primary screen every single time, away from the program that opened it.
            double mLeft = Properties.Settings.Default.MatrixWindowLeft;
            double mTop  = Properties.Settings.Default.MatrixWindowTop;
            if (IsPositionOnScreen(mLeft, mTop))
            {
                matrix.Left = mLeft;
                matrix.Top  = mTop;
            }
            else
            {
                matrix.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }
            matrix.Show();
        }

        // File > Profile Manager
        private void ProfilesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            // Owner, not just a constructor argument: the XAML asks for CenterOwner, and without an
            // Owner WPF quietly falls back to centring on the PRIMARY screen.
            new ProfilesWindow(this) { Owner = this }.ShowDialog();

            // Saved as a new profile, renamed or deleted without a restart: the title follows.
            UpdateProfileTitle();
        }

        private void GridSquareMenuItem_Click(object sender, RoutedEventArgs e)
        {
            string url = "https://tools.iarc.org/holysquare/";
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception)
            {
                HolyMessageBox.Show("Please install 'Chrome' and try again.", "HolyLogger", HolyMsgType.Info, this);
            }
        }

        // DXView: a live map of the HF bands that are open now (his request, 2026-12-28).
        private void PropagationMapMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start("https://hf.dxview.org/map");
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                HolyMessageBox.Show("The page did not open. Most likely Windows has no default browser. Choose one in Windows Settings > Apps > Default apps, and try again.",
                                    "HolyLogger", HolyMsgType.Info, this);
            }
        }

        // IARC's page listing every Sukkot log uploaded so far.
        private const string SukkotLogsUrl = "https://tools.iarc.org/sukkot/";

        private void SukkotLogsMenuItem_Click(object sender, RoutedEventArgs e) => OpenInBrowser(SukkotLogsUrl);

        private void OpenInBrowser(string url)
        {
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception)
            {
                HolyMessageBox.Show("Please install 'Chrome' and try again.", "HolyLogger", HolyMsgType.Info, this);
            }
        }

        private void OnTheAirMenuItem_Click(object sender, RoutedEventArgs e)
        {
            string url = "https://tools.iarc.org/ontheair/";
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception)
            {
                HolyMessageBox.Show("Please install 'Chrome' and try again.", "HolyLogger", HolyMsgType.Info, this);
            }
        }

        private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (about != null)
            {
                var existingWindow = Application.Current.Windows.Cast<Window>().SingleOrDefault(w => w == about /* return "true" if 'w' is the window your are about to open */);

                if (existingWindow != null)
                {
                    existingWindow.Activate();
                }
                else
                {
                    GenerateNewAboutWindow();
                }
            }
            else
            {
                GenerateNewAboutWindow();
            }

        }

        private void GenerateNewAboutWindow()
        {
            about = new AboutWindow(callsignListVersion, callsignIndex == null ? -1 : callsignIndex.Count);
            about.Show();
        }

        // HELP > SUPPORT > SEND MAIL TO THE DEVELOPERS. The callsign is filled in from the station's own
        // - the operator has already typed it once today and should not be asked again.
        //
        // THE LOG STAYS FREE (4X1BQ, 2026-12-28: "the log cannot be reached while the mail window is
        // open"). He writes about what he sees, so he has to be able to look at it, and to log a QSO in
        // the middle. One mail window at a time: a second click brings back the one he is writing in.
        private SupportMailWindow _supportMail;

        private void SendMailToDevelopersMenuItem_Click(object sender, RoutedEventArgs e)
        {
            OpenSupportMail();
        }

        // Also from the Log Fixer, which locks this window and its menu while it is open. The mail window still belongs
        // to this one, so closing the Log Fixer does not close a mail that is only half written.
        internal void OpenSupportMail()
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;   // it would hide the mail with it
            if (_supportMail != null)
            {
                _supportMail.BringBack();
                return;
            }
            string from = (TB_MyCallsign != null ? (TB_MyCallsign.Text ?? string.Empty) : string.Empty).Trim();
            var w = new SupportMailWindow(from) { Owner = this };
            _supportMail = w;
            w.Closed += (s, a) => { if (_supportMail == w) _supportMail = null; };
            w.Show();
        }

        // HELP > SUPPORT > MESSAGES YOU SENT (4Z1TL's wish, his place for it, 2026-12-30).
        private SentMessagesWindow _sentMessages;

        private void SentMessagesMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (_sentMessages != null)
            {
                _sentMessages.Fill();
                if (_sentMessages.WindowState == WindowState.Minimized) _sentMessages.WindowState = WindowState.Normal;
                _sentMessages.Activate();
                return;
            }
            _sentMessages = new SentMessagesWindow { Owner = this };
            _sentMessages.Closed += (s, a) => _sentMessages = null;
            _sentMessages.Show();
        }

        // Closing HolyLogger closes the mail window with it, and what he wrote would be gone without a
        // word. True: go on closing.
        private bool GuardUnsentMail()
        {
            if (_supportMail == null || !_supportMail.HasUnsentMessage) return true;
            bool close = HolyMessageBox.ShowConfirm(
                "Your mail to the developers was not sent yet.\n\nClose HolyLogger and lose the mail?",
                "Mail not sent", HolyMsgType.Warning, this);
            if (!close && _supportMail != null) _supportMail.Activate();
            return close;
        }

        // HELP > SUPPORT > OPEN THE ERROR LOG.
        // Everywhere the program catches a fault and keeps going, it writes a line here first. That is
        // the only trace such a fault leaves, and until this menu existed the file could only be reached
        // by being told its path - which is no use at all to someone whose program is misbehaving.
        // Opened with Notepad by name rather than by letting Windows choose: ".log" is very often
        // registered to nothing at all, and then Process.Start on the file offers "how do you want to
        // open this?" instead of showing the operator their log.
        private void OpenErrorLogMenuItem_Click(object sender, RoutedEventArgs e)
        {
            string path = Log.FilePath;
            if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
            {
                MessageBox.Show(this,
                    "There is no error log yet.\n\nThat is good news: it means nothing has gone wrong " +
                    "that HolyLogger had to write down.",
                    "Error log", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            try
            {
                System.Diagnostics.Process.Start("notepad.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                MessageBox.Show(this, "The log could not be opened.\n\nIt is here:\n" + path,
                    "Error log", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        // The same file, shown in its folder - which is also where logDB.db lives, so this is the way to
        // reach the database for a backup or to send a copy to the developer.
        private void ShowErrorLogFolderMenuItem_Click(object sender, RoutedEventArgs e)
        {
            string path = Log.FilePath;
            try
            {
                if (!string.IsNullOrEmpty(path) && System.IO.File.Exists(path))
                {
                    System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\"");
                    return;
                }

                // No log file yet: open the folder it would be written to, which still holds the database.
                string dir = string.IsNullOrEmpty(path) ? null : System.IO.Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir))
                    System.Diagnostics.Process.Start("explorer.exe", "\"" + dir + "\"");
                else
                    MessageBox.Show(this, "The folder could not be found.", "Error log",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                MessageBox.Show(this, "The folder could not be opened.\n\nIt is here:\n" + path,
                    "Error log", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void HolyLoggerMenuItem_Click(object sender, RoutedEventArgs e)
        {
            string url = "https://4z1kd.github.io/HolyLogger/";
            try
            {
                System.Diagnostics.Process.Start(url);
            }
            catch (Exception)
            {
                HolyMessageBox.Show("Please install 'Chrome' and try again.", "HolyLogger", HolyMsgType.Info, this);
            }
        }

        // HELP > WHAT'S NEW. THE WHOLE HISTORY, not merely the version that happens to be running.
        //
        // It used to show one section - the current version's - and that answered the wrong question.
        // A release with one small fix in it then looked like the sum of the program's news, and
        // everything done in the versions before it was invisible to anyone who had not been watching
        // at the time. The file keeps every section for exactly this reason; showing one of them threw
        // that away.
        //
        // The window that opens BY ITSELF after an update is still the narrow one: there, "what has
        // changed since the version I was running" is precisely the question.
        //
        // Fetched fresh every time. The file is a few hundred bytes and the operator asking deserves
        // the current answer, not whatever was true the day he installed.
        // HELP > VISIT HOLYLOGGER SITE. The address is written once, here, and nowhere else in the
        // program - a URL kept in two places is a URL that is right in one of them.
        private const string SiteUrl = "https://4z1kd.github.io/HolyLogger/";

        private void VisitSiteMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start(SiteUrl);
            }
            catch (Exception ex)
            {
                // A machine with no browser registered, or one that refuses to start it. The address
                // is given in full so it can be typed or copied, rather than a shrug.
                Log.Swallow(ex);
                HolyMessageBox.ShowWarning(
                    "The browser could not be opened." + Environment.NewLine + Environment.NewLine
                    + "The address is " + SiteUrl,
                    "Visit HolyLogger site", this);
            }
        }

        // Help > User Manual. One window only - asking again brings it forward.
        private UserManualWindow _userManualWindow;

        private void UserManualMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (_userManualWindow != null)
            {
                if (_userManualWindow.WindowState == WindowState.Minimized) _userManualWindow.WindowState = WindowState.Normal;
                _userManualWindow.Activate();
                return;
            }
            _userManualWindow = new UserManualWindow { Owner = this };
            _userManualWindow.Closed += (s, a) => _userManualWindow = null;
            _userManualWindow.Show();
        }

        // Help > Which radios can send CW. A reference page, so it opens from Help rather than from
        // the keyer's settings - the keyer only links to it.
        private void CwRadiosMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try { CwRadiosWindow.Show(this); }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                HolyMessageBox.ShowError(
                    "That page could not be opened.\n\n" + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Which radios can send CW", this);
            }
        }

        // Help > Which radios can play a voice message. The twin of the page above, for the other
        // thing the four Msg buttons do.
        private void VoiceRadiosMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try { CwRadiosWindow.ShowVoice(this); }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                HolyMessageBox.ShowError(
                    "That page could not be opened.\n\n" + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Which radios can play a voice message", this);
            }
        }
    }
}
