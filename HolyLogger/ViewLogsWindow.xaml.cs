using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using HolyParser;

namespace HolyLogger
{
    // The log manager: lists every Log with its stats, and lets the user open (activate), rename,
    // delete, or export a selected log to ADIF / Cabrillo.
    public partial class ViewLogsWindow : Window
    {
        private readonly MainWindow _main;
        private readonly DataAccess _dal;
        private readonly string _filterCallsign;   // when set, list only logs whose identity callsign matches

        // CONTEST LOGS ONLY. Set when this window is opened from the Activity list's Contest line by
        // somebody who says he already has a contest log: showing him his forty general logs as well
        // makes him hunt for the one he came for. Unlike the callsign filter above, this one is NOT
        // dropped when it matches nothing - the caller has already checked there is something to show.
        private readonly bool _contestOnly;

        // One grid row.
        public class Row
        {
            public int Num { get; set; }
            public string Name { get; set; }
            public string EventType { get; set; }
            public string StartDate { get; set; }
            public string EndDate { get; set; }
            public int QsoCount { get; set; }
            public long Id { get; set; }
            public bool IsContest { get; set; }
            public bool IsActive { get; set; }
            public string Identity { get; set; }      // the log's station callsign (one of them: sorting + the plain cell)
            public string IdentityTip { get; set; }   // all of them, one per line, for the tooltip
            public List<string> Callsigns { get; set; }   // current first, then the older ones
            // More than one -> the cell is a drop-down instead of a line of text, so a log with a
            // lifetime of callsigns behind it never has to widen the column to be read.
            public bool HasManyCallsigns { get; set; }
            public string CopiesTo { get; set; }    // target log name, or "—"
            public long? CopyTargetLogId { get; set; }
            public string Callsign { get; set; }
            public string Operator { get; set; }
        }

        public ViewLogsWindow(MainWindow main, DataAccess dal, string filterCallsign = null, bool contestOnly = false,
            long selectLogId = 0)
        {
            InitializeComponent();
            RightClickHint.MarkRows(LogsGrid);   // the menu pointer on the logs: they have a right-click menu
            WindowBounds.Attach(this, "ViewLogs");   // remember position + size
            _main = main;
            _dal = dal;
            _filterCallsign = (filterCallsign ?? string.Empty).Trim();
            _contestOnly = contestOnly;

            // Columns are Auto-width (they size to their own content), and the window is
            // SizeToContent="Width" so it grows to fit -- but it must never grow past the screen's
            // usable width (excludes the taskbar), so cap it here rather than in XAML.
            MaxWidth = SystemParameters.WorkArea.Width;

            // Same header look as the QSO log table (user's chosen color, default burlywood).
            LogsGrid.ColumnHeaderStyle = MainWindow.BuildLogTableHeaderStyle();

            // Opened because the operator changed the station callsign: show ONLY logs for that callsign
            // (logs for other callsigns are irrelevant here and would confuse) and explain the view.
            if (_filterCallsign.Length > 0)
                Title = "Logs for " + _filterCallsign;
            else if (_contestOnly)
                Title = "Your contest logs";

            LoadLogs(selectLogId);   // sets the hint line, which depends on whether the callsign has any log
            ShowSyncState();
            ContentRendered += (s, e) => HoldSmallestSize();

            // The main window can be used while this one is open: a QSO logged, a log made or opened there. So the list
            // is read again when he comes back from it.
            if (_main != null)
            {
                bool mainUsed = false;
                EventHandler used = (s, e) => mainUsed = true;
                _main.Activated += used;
                Closed += (s, e) => _main.Activated -= used;
                Activated += (s, e) =>
                {
                    if (!mainUsed || _lockedForBusy != null) return;
                    mainUsed = false;
                    LoadLogs(Selected == null ? 0 : Selected.Id);
                    ShowSyncState();
                };
            }
        }

        // NOT SMALLER THAN WHAT IT SHOWS (4Z1TL, 2027-01-01): every button, every column and four logs. Asked again when
        // the list changes, as a long log name makes its column wider.
        private void HoldSmallestSize()
        {
            try
            {
                UpdateLayout();
                Func<Panel, double> wide = p => p.Children.OfType<FrameworkElement>().Sum(c => c.DesiredSize.Width);
                double buttons = Toolbar.Children.OfType<Panel>()
                    .Max(row => row is DockPanel ? row.Children.OfType<Panel>().Sum(wide) : wide(row));
                double columns = LogsGrid.Columns.Where(c => c.Visibility == Visibility.Visible).Sum(c => c.ActualWidth)
                               + SystemParameters.VerticalScrollBarWidth + 4;      // 4: the edges of the table

                var line = LogsGrid.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
                double row0 = line == null || line.ActualHeight <= 0 ? 28 : line.ActualHeight;
                double table = 5 * row0 + 12 + SystemParameters.HorizontalScrollBarHeight;      // the titles and four logs

                Size frame = WindowFit.FrameOf(this);
                Thickness edge = ((FrameworkElement)Content).Margin;
                WindowFit.SetFirmMinimum(this,
                    Math.Ceiling(Math.Max(buttons, columns) + edge.Left + edge.Right + frame.Width),
                    Math.Ceiling(Toolbar.DesiredSize.Height + table + BottomLine.DesiredSize.Height + edge.Top + edge.Bottom + frame.Height));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE SYNC BUTTON: the whole database is synced or it is not - never per log (his rule, so
        // nobody has to wonder which logs are shared). Green when signed in to Google Drive, red when
        // the database lives only on this computer. The tooltip says the same in a sentence or two.
        private void ShowSyncState()
        {
            try
            {
                bool on = GoogleDrive.Registered && GoogleDrive.SignedIn;
                if (on)
                {
                    DateTime? sent = GoogleDrive.LastUploadUtc;
                    string when = sent.HasValue ? sent.Value.ToLocalTime().ToString("d MMM yyyy, HH:mm") : "not yet";
                    SyncText.Text = "Database synced";
                    Btn_Sync.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2E, 0x7D, 0x32));
                    Btn_Sync.Foreground = System.Windows.Media.Brushes.White;
                    Btn_Sync.ToolTip = "This database is kept in your Google Drive (" + GoogleDrive.Email + ").\n"
                                     + "Last sent: " + when + ".\n"
                                     + "Click to see more or to sign out.";
                }
                else
                {
                    SyncText.Text = "Database not synced";
                    Btn_Sync.Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28));
                    Btn_Sync.Foreground = System.Windows.Media.Brushes.White;
                    Btn_Sync.ToolTip = GoogleDrive.Registered
                        ? "This database is only on this computer.\nClick to sign in with Google and keep it the same on all your computers."
                        : "Google Drive Sync is not available in this copy of HolyLogger.";
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Exactly what File > Google Drive Sync does, then the button shows the new state.
        private async void Btn_Sync_Click(object sender, RoutedEventArgs e)
        {
            await _main.ShowGoogleDriveSync(this);
            ShowSyncState();
        }

        // selectId: the log to leave selected (a log just created). 0 = the active log, as before.
        private void LoadLogs(long selectId = 0)
        {
            var allLogs = _dal.GetLogs();
            // Target-name lookup uses ALL logs so a filtered view still resolves a copy-target that
            // happens to belong to a different callsign.
            var nameById = allLogs.ToDictionary(l => l.Id, l => l.Name);
            var logs = allLogs.AsEnumerable();

            // Which callsigns each log holds QSOs under - read once here, and used both to filter the
            // list and to show each log's callsigns in the Callsigns column.
            Dictionary<long, HashSet<string>> callsignsByLog;
            try { callsignsByLog = _dal.GetCallsignsByLog(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); callsignsByLog = new Dictionary<long, HashSet<string>>(); }

            // Filtered to one callsign: a log qualifies if that is its current callsign OR it already
            // holds QSOs under it. A log whose callsign changed over the years must still be findable
            // under the older call - that is where those QSOs live.
            //
            // AND IF NOTHING MATCHES, THE FILTER IS DROPPED. This window is opened by the callsign guard
            // for a callsign that usually has NO log yet - that is why the guard opened it - so filtering
            // left an empty table and a man looking at a blank window, unable to see the logs he does
            // have. Every log is shown instead, and the line at the bottom says the callsign has none.
            // A log is a contest log when it names an event; everything else is a general log.
            if (_contestOnly)
                logs = logs.Where(l => !string.IsNullOrEmpty(l.EventType));

            bool filterFoundNothing = false;
            if (_filterCallsign.Length > 0)
            {
                string filterBase = CallsignIdentity.Base(_filterCallsign);
                var matching = logs.Where(l => CallsignIdentity.Same(l.Callsign, _filterCallsign) ||
                                               (callsignsByLog.TryGetValue(l.Id, out var held) && held.Contains(filterBase)))
                                   .ToList();
                if (matching.Count > 0) logs = matching;
                else filterFoundNothing = true;
            }
            UpdateFilterHint(filterFoundNothing);
            var rows = new List<Row>();
            int n = 1;
            foreach (var li in logs)
            {
                bool isContest = !string.IsNullOrEmpty(li.EventType);
                string eventDisplay = isContest
                    ? (Contests.ContestService.FindById(li.EventType)?.Name ?? li.EventType)
                    : "General";
                string copiesTo = "—";
                if (li.CopyTargetLogId.HasValue && nameById.TryGetValue(li.CopyTargetLogId.Value, out var tName))
                    copiesTo = tName;
                rows.Add(new Row
                {
                    Num = n++,
                    Name = li.Name,
                    IsActive = li.Id == _dal.ActiveLogId,
                    EventType = eventDisplay,
                    StartDate = FormatQsoDate(li.StartDate),
                    EndDate = FormatQsoDate(li.EndDate),
                    QsoCount = li.QsoCount,
                    Id = li.Id,
                    IsContest = isContest,
                    Identity = BuildCallsigns(li.Callsign,
                                              callsignsByLog.TryGetValue(li.Id, out var logCalls) ? logCalls : null),
                    IdentityTip = BuildCallsignsTooltip(li.Callsign, logCalls),
                    Callsigns = CallsignList(li.Callsign, logCalls),
                    HasManyCallsigns = CallsignList(li.Callsign, logCalls).Count > 1,
                    CopiesTo = copiesTo,
                    CopyTargetLogId = li.CopyTargetLogId,
                    Callsign = li.Callsign,
                    Operator = li.Operator,
                });
            }
            LogsGrid.ItemsSource = rows;

            // Pre-select the active log so Export ADIF/Cabrillo, Rename and Delete default to it
            // (and a single log always appears selected). SelectionChanged then updates Open Log.
            // A log just created is selected instead, so it can be activated with one more press.
            var preselect = (selectId > 0 ? rows.FirstOrDefault(r => r.Id == selectId) : null)
                            ?? rows.FirstOrDefault(r => r.Id == _dal.ActiveLogId) ?? rows.FirstOrDefault();
            if (preselect != null)
            {
                LogsGrid.SelectedItem = preselect;
                LogsGrid.ScrollIntoView(preselect);
            }
            if (IsLoaded) HoldSmallestSize();
        }

        // QSO dates are stored as YYYYMMDD; show them as e.g. "30 Sep 2006". Empty stays empty.
        private static string FormatQsoDate(string yyyymmdd)
        {
            if (string.IsNullOrWhiteSpace(yyyymmdd)) return string.Empty;
            if (DateTime.TryParseExact(yyyymmdd.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
            return yyyymmdd;   // unexpected format -> show as-is
        }

        // "callsign / operator", or "—" when the log has no identity set yet.
        // The line along the bottom. Three situations, and each one says what to do next from here:
        // no filter at all, a callsign that has logs, and a callsign that has none yet.
        private void UpdateFilterHint(bool filterFoundNothing)
        {
            if (Hint == null) return;

            if (_filterCallsign.Length == 0)
            {
                Hint.Text = _contestOnly
                    ? "Only your contest logs are shown. Select one and Activate & Open it."
                    : "";   // the plain line was removed at his request (2026-11-11)
                return;
            }

            Hint.Text = filterFoundNothing
                ? "No log holds " + _filterCallsign + " yet, so all your logs are shown. Create a new log — it "
                  + "takes " + _filterCallsign + " as its callsign — or open one of these and use Callsigns to add "
                  + _filterCallsign + " to it."
                : "Showing only logs for station callsign " + _filterCallsign + ". Select one and Activate & Open "
                  + "it, or create a new log — it takes " + _filterCallsign + " as its callsign automatically.";
        }

        // What the Station Callsigns column shows: the log's current callsign first, then the older ones
        // its QSOs were made under. A log for one call reads as that one call, exactly as before.
        //
        // A CELL IS ONE LINE WIDE. A club station, or a log carried through three callsign changes, has
        // more names than fit, and a column that grows until the window hits the edge of the screen
        // pushes every other column out of sight. So a log with more than one callsign gets a DROP-DOWN
        // in its cell (see the column's template): closed it shows the current callsign, opened it lists
        // them all. This text is what a log with a single callsign shows, and what the column sorts on.
        private static List<string> CallsignList(string current, HashSet<string> held)
        {
            current = CallsignIdentity.Base((current ?? string.Empty).Trim());
            var all = new List<string>();
            if (current.Length > 0) all.Add(current);
            all.AddRange((held ?? new HashSet<string>())
                .Where(c => !string.Equals(c, current, StringComparison.OrdinalIgnoreCase))
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase));
            return all;
        }

        private static string BuildCallsigns(string current, HashSet<string> held)
        {
            var all = CallsignList(current, held);
            return all.Count == 0 ? "—" : all[0];
        }

        // The whole list, one per line, for the cell's tooltip - nothing is hidden, it is only folded.
        private static string BuildCallsignsTooltip(string current, HashSet<string> held)
        {
            var all = CallsignList(current, held);
            if (all.Count == 0) return "This log has no station callsign yet.";
            if (all.Count == 1) return "Station callsign: " + all[0];
            return "Station callsigns in this log (current first):" + Environment.NewLine
                   + string.Join(Environment.NewLine, all);
        }

        private Row Selected => LogsGrid.SelectedItem as Row;

        // ONE CLICK, NOT TWO, AND IT SELECTS NOTHING. Inside a DataGrid the first click on a control in
        // a cell is swallowed giving the cell focus, so the list only opened on the second press. It is
        // opened here on the first press instead - and the click is stopped from reaching the grid, so
        // looking at which callsigns a log holds does not make it the selected log. Reading is not
        // choosing: the row stays exactly as it was, and Rename / Delete / Open still point where they
        // pointed before.
        private void CallsignCombo_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var combo = sender as ComboBox;
            if (combo == null || combo.IsDropDownOpen) return;

            combo.IsDropDownOpen = true;
            e.Handled = true;
        }

        // The callsigns this log holds: which one it is for now, and the ones its QSOs were made under.
        // This is where a log gets a second callsign (an operator whose call changed keeps one log), and
        // where a log that never had one gets its first.
        private void Btn_Callsigns_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireSelection()) return;
            long id = Selected.Id;
            var dlg = new LogCallsignsWindow(_dal, id, _dal.GetLogName(id) ?? Selected.Name,
                                             _main.CurrentStationCallsign) { Owner = this };
            dlg.ShowDialog();
            if (!dlg.Changed) return;

            // The active log's current callsign is what the main window shows, so put it back in step.
            if (id == _dal.ActiveLogId) _main.SyncStationCallsignFromActiveLog();
            _main.RefreshCopyIndicator();
            LoadLogs(id);
        }

        // Opens the per-log Copy settings dialog: set/change/stop the copy-target.
        private void Btn_CopySettings_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireSelection()) return;
            var dlg = new CopySettingsWindow(_dal, Selected.Id, Selected.Callsign,
                                             Selected.CopyTargetLogId) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            // The callsign stays as it is; only the target changes here. The target needs nothing of its
            // own - any log can receive copies - so there is nothing left to warn about.
            _dal.SetCopyTarget(Selected.Id, dlg.CopyTargetLogId);
            _main.RefreshCopyIndicator();   // the active log's copy state may have changed
            LoadLogs();
        }

        // "Open Log" is only meaningful for a log that is NOT already the active one.
        private void LogsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            Btn_Open.IsEnabled = Selected != null && Selected.Id != _dal.ActiveLogId;
            // Callsigns applies to any selected log: one that has none yet gets its first here, and one
            // that has one can be given another.
            Btn_Callsigns.IsEnabled = Selected != null;
        }

        // Searches ANY log, not just the one being logged into. The Search window works on the QSO
        // list it is handed, so the selected log's QSOs are simply loaded and passed straight to it -
        // no need to activate the log first, which would disturb where new QSOs are being written.
        //
        // Edits made in that window go to the database through DataAccess.Update, so they land in the
        // right log whichever one is active.
        // Verify the SELECTED log, like Search In Log: the log does not have to be activated, so the log
        // being worked in is left alone. Modal, because it writes corrections and the list on screen must
        // not go stale underneath the operator while he ticks rows.
        private void Btn_Verify_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireSelection()) return;

            long id = Selected.Id;
            string name = Selected.Name;
            try
            {
                var qsos = _dal.GetQSOsForLog(id);
                if (qsos == null || qsos.Count == 0)
                {
                    HolyMessageBox.ShowWarning($"\"{name}\" has no QSOs to check.", "Log Fixer", this);
                    return;
                }

                var verifier = new LogVerifierWindow(qsos, name) { Owner = this };
                verifier.ShowDialog();
                LoadLogs();   // a corrected callsign or band can change what this list shows
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Could not check this log.\n\n" + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, "press Log Fixer"),
                    "Log Fixer", this);
            }
        }

        private void Btn_Search_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireSelection()) return;

            long id = Selected.Id;
            string name = Selected.Name;
            try
            {
                var qsos = _dal.GetQSOsForLog(id);
                if (qsos == null || qsos.Count == 0)
                {
                    HolyMessageBox.ShowWarning($"\"{name}\" has no QSOs to search.", "Search Log", this);
                    return;
                }

                var search = new SearchWindow(qsos, name) { Owner = this };
                search.Show();
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError(
                    "Could not open the search for this log.\n\n" + ex.Message + "\n\n"
                    + HolyMessageBox.WhatToDo(ex.Message, "press Search In Log"),
                    "Search Log", this);
            }
        }

        private bool RequireSelection()
        {
            if (Selected == null)
            {
                HolyMessageBox.ShowWarning("Please select a log first.", "Logs", this);
                return false;
            }
            return true;
        }

        // The rest of the file being imported would go into the other log. (2026-12-27)
        private bool ImportIsInTheWay(string what)
        {
            if (!_main.ImportRunning) return false;
            HolyMessageBox.ShowWarning("A file is being imported into the open log.\n\nWait until it has finished, then " + what + ".",
                                       "Logs", this);
            return true;
        }

        private void OpenSelected()
        {
            if (!RequireSelection()) return;
            if (Selected.Id == _dal.ActiveLogId)
            {
                // Already active: just close the manager and bring main window to foreground
                Close();
                try { _main.Activate(); _main.Focus(); } catch { }
                return;
            }

            if (ImportIsInTheWay("open another log")) return;

            // Opening a log puts ITS callsign into the main window, so a log for another callsign than
            // the one typed there is a real change of station - asked about, never done silently. It is
            // not refused: opening a log is exactly how you move from one callsign to another, and
            // refusing would leave him unable to open his own logs until he cleared the box first.
            string typed = _main.CurrentStationCallsign;
            string logCall = (Selected.Callsign ?? string.Empty).Trim();
            if (typed.Length > 0 && logCall.Length > 0 && !_dal.LogAcceptsCallsign(Selected.Id, typed))
            {
                // The log's name in bold and without quotes around it, and a width that keeps the first
                // line from wrapping in the middle of that name.
                if (!HolyMessageBox.ShowConfirm(
                        "The log: **" + Selected.Name + "** is a log for " + logCall + ", and you have " +
                        typed + " as the current station callsign in the main window.",
                        "Open a log for " + logCall + "?", HolyMsgType.Warning, this, width: 620,
                        yesText: "Open and use " + logCall, noText: "Cancel",
                        picture: Helper.StationCallsignPicture(typed, out _),
                        messageAfter: "Opening it changes your station callsign to **" + logCall + "**.\n" +
                                      "New QSOs will be logged as **" + logCall + "**."))
                    return;
            }

            _main.SwitchActiveLog(Selected.Id);
            Close();
            try { _main.Activate(); _main.Focus(); } catch { }
            // A contest log: the windows its contest's settings ask for open, the others close.
            _main.ApplyContestWindows(Contests.ContestService.Active);   // nothing for a regular log
        }

        private void Btn_Open_Click(object sender, RoutedEventArgs e) => OpenSelected();

        private void Btn_NewContestLog_Click(object sender, RoutedEventArgs e)
        {
            // Made but not opened: the list shows it, selected, as with a new regular log.
            long id = _main.CreateNewContestLog(this);
            if (id > 0) LoadLogs(id);
        }

        // The new log is created but NOT activated, so this window stays open on the list it was
        // showing, with the new log selected and ready to be activated (or left alone).
        private void Btn_NewRegularLog_Click(object sender, RoutedEventArgs e)
        {
            long id = _main.CreateNewRegularLog(this);
            if (id > 0) LoadLogs(id);
        }

        // Only a double-click ON A LOG opens it. A double-click on a column header's edge (to fit the
        // column) or on the empty space under the rows opened the selected log too (his bug, 2026-12-02).
        private void LogsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var origin = e.OriginalSource as DependencyObject;
            var row = origin == null ? null : ItemsControl.ContainerFromElement(LogsGrid, origin) as DataGridRow;
            if (row == null) return;
            if (Selected != null) OpenSelected();
        }

        // RIGHT-CLICK A LOG: Rename and Delete, and Edit Contest Settings on a contest log (his request, 2026-12-02). They were buttons in the row
        // above the table; now they are on the log itself, Delete with the red bin the Log Workshop's
        // menu uses. The rows wear the menu pointer (RightClickHint) so he can see the menu is there.
        // Built on button-down, as in the Log Fixer: a menu attached in ContextMenuOpening came one
        // click late. The clicked row is selected first - Rename and Delete act on the selected log.
        private void LogsGrid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            LogsGrid.ContextMenu = null;
            var origin = e.OriginalSource as DependencyObject;
            var row = origin == null ? null : ItemsControl.ContainerFromElement(LogsGrid, origin) as DataGridRow;
            var log = row?.Item as Row;
            if (log == null) return;   // not on a log: no menu
            LogsGrid.SelectedItem = log;

            var blue = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x15, 0x65, 0xC0));
            var red = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28));

            var menu = new ContextMenu { FontSize = 16 };
            menu.Items.Add(RowMenuParts.MakeMenuTitle(log.Name, null));
            menu.Items.Add(new Separator());

            // Deferred until the menu has closed: each opens a window of its own.
            // A contest log only: the Cabrillo information and the contest settings (it was a button,
            // "Contest Info", until 2026-12-02).
            if (log.IsContest)
            {
                long id = log.Id;
                // "Edit" in bold, as in the other right-click menus (his wish, 2026-12-22).
                var contestHeader = new TextBlock();
                contestHeader.Inlines.Add(new System.Windows.Documents.Run("Edit") { FontWeight = FontWeights.Bold });
                contestHeader.Inlines.Add(new System.Windows.Documents.Run(" Contest Settings…"));
                var contest = new MenuItem { Header = contestHeader, Icon = MenuGlyph("", blue) };
                // Then the table again: its Copy New Qso to... column may have changed.
                contest.Click += (s, a) => Dispatcher.BeginInvoke(new Action(() => { _main.EditContestInfo(id, this); LoadLogs(id); }),
                                                                  System.Windows.Threading.DispatcherPriority.Background);
                menu.Items.Add(contest);
            }

            // The whole log, once, into another log (his request, 2026-12-08). Segoe MDL2 "Copy".
            var copyAll = new MenuItem { Header = "Copy whole log into…", Icon = MenuGlyph("", blue) };
            copyAll.Click += (s, a) => Dispatcher.BeginInvoke(new Action(CopySelectedLogIntoAnother),
                                                              System.Windows.Threading.DispatcherPriority.Background);
            menu.Items.Add(copyAll);

            var rename = new MenuItem { Header = "Rename…", Icon = MenuGlyph("", blue) };   // Segoe MDL2 "Rename" - not the pencil Edit Contest Settings wears
            rename.Click += (s, a) => Dispatcher.BeginInvoke(new Action(RenameSelectedLog),
                                                             System.Windows.Threading.DispatcherPriority.Background);
            menu.Items.Add(rename);

            var delete = new MenuItem { Header = "Delete", Foreground = red, Icon = MenuGlyph("", red) };
            delete.Click += (s, a) => Dispatcher.BeginInvoke(new Action(DeleteSelectedLog),
                                                             System.Windows.Threading.DispatcherPriority.Background);
            menu.Items.Add(delete);

            LogsGrid.ContextMenu = menu;
        }

        private static TextBlock MenuGlyph(string glyph, System.Windows.Media.Brush color)
        {
            return new TextBlock
            {
                Text = glyph,
                FontFamily = new System.Windows.Media.FontFamily("Segoe MDL2 Assets"),
                FontSize = 16,
                Foreground = color,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        private void RenameSelectedLog()
        {
            if (!RequireSelection()) return;
            long id = Selected.Id;
            string current = _dal.GetLogName(id);
            var dlg = new NewLogWindow(_dal, "Enter a new name for this log:", current, id) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            _dal.RenameLog(id, dlg.LogName);
            if (id == _dal.ActiveLogId) _main.UpdateActiveLogTitle();
            LoadLogs();
        }

        // COPY WHOLE LOG INTO… (right-click a log; his request, 2026-12-08). The picking, the confirm and
        // the contest warning are CopyToLog's, shared with copying selected QSOs from a log table.
        private async void CopySelectedLogIntoAnother()
        {
            if (!RequireSelection()) return;
            long sourceId = Selected.Id;
            string sourceName = _dal.GetLogName(sourceId) ?? Selected.Name;
            int sourceCount = Selected.QsoCount;

            if (sourceCount == 0)
            {
                HolyMessageBox.ShowWarning("\"" + sourceName + "\" has no QSOs to copy.", "Copy Whole Log", this);
                return;
            }

            long targetId = await CopyToLog.Run(this, _dal, null, sourceId, sourceName, sourceCount, ShowBusy);
            if (targetId > 0) LoadLogs(sourceId);   // the target's QSO count changed
        }

        // Puts the spinner up (or takes it down). The work it covers must be on another thread - an
        // overlay shown in front of work that blocks THIS thread is a still picture of a spinner.
        private List<Window> _lockedForBusy;
        private void ShowBusy(string what)
        {
            // Nothing may be logged into a log that is being saved and deleted, or copied.
            if (what == null)
            {
                if (_lockedForBusy != null) foreach (var w in _lockedForBusy) WindowFit.SetLocked(w, false);
                _lockedForBusy = null;
            }
            else if (_lockedForBusy == null) _lockedForBusy = WindowFit.LockAllBut(this);

            if (BusyOverlay == null) return;
            if (what == null) { BusyOverlay.Visibility = Visibility.Collapsed; return; }
            BusyText.Text = what;
            BusyOverlay.Visibility = Visibility.Visible;
        }

        // async: the two slow steps - writing the ADIF copy and removing the rows - are awaited off
        // this thread, so the window keeps painting and the ring keeps turning while they run.
        private async void DeleteSelectedLog()
        {
            if (!RequireSelection()) return;
            long id = Selected.Id;

            // The open log CAN be deleted, and so can the last one. Neither is a hazard once the program
            // is allowed to hold nothing open: what used to be dangerous was leaving ActiveLogId naming
            // a row that no longer exists, so new QSOs went to a log nothing could read. Deleting the
            // open log now closes it - the id becomes 0 and the window says so.
            bool deletingOpenLog = id == _dal.ActiveLogId;
            if (deletingOpenLog && ImportIsInTheWay("delete this log")) return;

            // Warn if OTHER logs copy their new QSOs INTO this one — deleting it turns their copying off.
            var sources = (LogsGrid.ItemsSource as System.Collections.Generic.IEnumerable<Row>)
                          ?.Where(r => r.CopyTargetLogId == id).Select(r => r.Name).ToList()
                          ?? new System.Collections.Generic.List<string>();
            //
            // ONE SENTENCE TO A LINE, here and in openNote below. The window widens itself to hold its
            // longest line whole (fitLongestLine), so two sentences run together on one line made a
            // window as wide as the screen to say something that reads better in two.
            string copyNote = sources.Count > 0
                ? "\n\n" + string.Join(", ", sources) + " " + (sources.Count == 1 ? "copies" : "copy") +
                  " new QSOs into this log.\nThat copying will be turned off." +
                  "\nQSOs already copied are not affected."
                : string.Empty;

            // Deleting the log that is OPEN closes it, and the operator is told so before they agree:
            // the log table empties, and nothing can be logged until a log is opened or created.
            string openNote = deletingOpenLog
                ? "\n\nThis log is the one currently open, and deleting it will CLOSE it." +
                  "\nYou cannot log a QSO until you open or create another log."
                : string.Empty;

            // The delete is still a delete - but the QSOs are written out to an ADIF file first, so it
            // is no longer the end of them. Said here, before he agrees, because a man deciding whether
            // to press Delete needs to know a copy is kept, and where it will be.
            //
            // THE TWO THINGS HE MUST READ WHOLE - which log this is, and where its copy goes - each get
            // a line of their own under the words that name them, and fitLongestLine widens the window
            // so neither a long log name nor a long path is broken across two lines.
            string logName = _dal.GetLogName(id);
            string message =
                "**Log:**\n"
                + "**##" + logName + "##**  (" + Selected.QsoCount.ToString("N0") + " QSOs)\n\n"
                + "For your safety, an **ADIF** file of this log will be saved at:\n"
                + "**##" + DeletedLogsArchive.Folder + "##**"
                + openNote + copyNote
                // An empty row above Delete and Cancel (his request, 2026-12-06). A no-break space,
                // because a bare line break at the very end can leave no row at all.
                + "\n ";

            if (!HolyMessageBox.ShowConfirm(message, "Delete Log", HolyMsgType.Warning, this,
                                            yesText: "Delete", noText: "Cancel",
                                            // White on red: this button destroys (his request, 2026-12-06).
                                            yesBackground: "#D32F2F", yesForeground: "#FFFFFF", yesBorder: "#B71C1C",
                                            fitLongestLine: true))
                return;

            // THE COPY IS WRITTEN FIRST, AND NOTHING IS DELETED IF IT FAILS. A delete that went ahead
            // after losing its own safety copy would be the exact accident this was built to stop, so a
            // full disk, a folder that has been moved away, or a drive that is not plugged in, stops the
            // delete - rather than being reported afterwards, over a log that is already gone.
            // Read on this thread, before the work moves off it: Selected is a grid row.
            string callsign = Selected.Identity;

            bool saved = false;
            string savedFile = null, saveError = null;
            ShowBusy("Saving a copy of the log\u2026");
            try
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    string file, error;
                    saved = DeletedLogsArchive.TrySave(_dal, id, logName, callsign, out file, out error);
                    savedFile = file;
                    saveError = error;
                });
            }
            finally { ShowBusy(null); }

            if (!saved)
            {
                HolyMessageBox.ShowError(
                    "The log was NOT deleted, because its ADIF copy could not be written.\n\n"
                    + saveError + "\n\nThe folder is:\n" + DeletedLogsArchive.Folder
                    + "\n\nYour log is untouched. Choose another folder in File > Backups & Restore, "
                    + "or make room on the disk, then delete again.",
                    "Delete Log", this);
                return;
            }

            // Close it BEFORE the row goes, so ActiveLogId never names a log that is not there - that
            // gap is what would have let a QSO be written to a log nothing could read.
            if (deletingOpenLog) _main.CloseActiveLog();

            // Removing the rows is its own wait on a big log - the QSOs, and their fix history with
            // them - so it gets the same spinner rather than a frozen window at the last moment.
            ShowBusy("Deleting the log\u2026");
            try { await System.Threading.Tasks.Task.Run(() => _dal.DeleteLog(id)); }
            finally { ShowBusy(null); }

            _main.RefreshCopyIndicator();
            LoadLogs();

            // FOLDER ON ONE ROW, FILE NAME ON THE NEXT (his request, 2026-12-06): the whole path on one
            // line made a box as wide as the screen. Each row is still whole - never broken mid-name -
            // so neither has to be pieced back together.
            Log.Warn("Deleted log saved to " + savedFile);
            string folder = System.IO.Path.GetDirectoryName(savedFile);
            string fileName = System.IO.Path.GetFileName(savedFile);
            HolyMessageBox.ShowSuccess(
                "The log was deleted.\n\nIts QSOs were saved in:\n" + folder + "\n" + fileName,
                "Delete Log", this, fitLongestLine: true);
        }

        // The folder holding every log that was deleted, one ADIF file each. Beside Delete on purpose:
        // the way back sits next to the thing that needs it, so nobody has to know it exists first.
        private void Btn_DeletedLogs_Click(object sender, RoutedEventArgs e)
        {
            DeletedLogsArchive.OpenFolder(this);
        }

        // BRINGING A DELETED LOG BACK. The same import as the button on its left, started in the
        // folder where deleted logs are kept, so he is looking at a list of them instead of hunting
        // through AppData for a folder he has never opened. The file he picks then goes through the
        // ordinary import - naming the new log, choosing the callsign, merge or replace - because a
        // log coming back deserves the same questions as any other file.
        private void Btn_ImportDeleted_Click(object sender, RoutedEventArgs e)
        {
            string folder = DeletedLogsArchive.Folder;

            string[] files;
            try
            {
                System.IO.Directory.CreateDirectory(folder);
                files = System.IO.Directory.GetFiles(folder, "*.adi");
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                HolyMessageBox.ShowError(
                    "This folder could not be opened:\n" + folder + "\n\n" + ex.Message,
                    "Import Deleted Log", this);
                return;
            }

            // NOTHING TO SHOW IS NOT AN ERROR. An empty file dialog opening on an empty folder says
            // nothing; this says what the folder is for and that he has not lost anything yet.
            if (files.Length == 0)
            {
                HolyMessageBox.Show(
                    "You have not deleted any log yet, so there is nothing to bring back.\n\n"
                    + "When you delete a log, it is saved as an ADIF file here first:\n" + folder,
                    "Import Deleted Log", HolyMsgType.Info, this);
                return;
            }

            var open = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose the deleted log to bring back",
                Filter = "Deleted logs (*.adi)|*.adi",
                InitialDirectory = folder,
                CheckFileExists = true
            };
            if (open.ShowDialog() != true) return;

            // Import runs on the main window with its own dialogs, so this window goes first -
            // the same order Import ADIF uses, and for the same reason.
            string picked = open.FileName;
            Close();
            _main.Dispatcher.BeginInvoke(new System.Action(async () => await _main.ImportAdifFile(picked)),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        // Import runs on the main window with its own dialogs, so close the Log Manager first,
        // then kick off the import once this window is gone. Reopen the Log Manager to see the new log.
        private void Btn_Import_Click(object sender, RoutedEventArgs e)
        {
            Close();
            _main.Dispatcher.BeginInvoke(new System.Action(() => _main.ImportAdif()),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        private void Btn_Adif_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireSelection()) return;
            _main.ExportQsosToAdif(_dal.GetQSOsForLog(Selected.Id), this, Selected.Name);
        }

        private void Btn_ExtractDb_Click(object sender, RoutedEventArgs e)
        {
            new ExtractDatabaseWindow(_dal) { Owner = this }.ShowDialog();
        }

        private void Btn_Cabrillo_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireSelection()) return;
            if (!Selected.IsContest)
            {
                HolyMessageBox.ShowWarning("Cabrillo export is for contest logs. This log is a normal (day-by-day) log — use Export ADIF instead.", "Export Cabrillo", this);
                return;
            }
            _main.ExportQsosToCabrillo(_dal.GetQSOsForLog(Selected.Id), Selected.Id, this);
        }
    }

    // ── The callsigns of one log ────────────────────────────────────────────────────────────────────
    // A log is for ONE station callsign at a time - its current one - but it keeps every callsign its
    // QSOs were made under. An operator whose call changes therefore keeps one log for his whole life
    // instead of splitting it: the old QSOs stay where they are, and typing the old call is not an
    // error, because the log genuinely holds contacts made with it.
    //
    // This window is the ONE place a callsign is deliberately added to a log, and the one place the
    // current callsign is changed. Adding only: a callsign with QSOs behind it cannot be removed
    // without the list lying about what is in the log.
    //
    // Built in code rather than XAML so no new file has to be added to the project while Visual Studio
    // has it open (CwKeyboardWindow.cs does the same).
    public class LogCallsignsWindow : Window
    {
        private readonly DataAccess _dal;
        private readonly long _logId;
        private readonly ListBox _list = new ListBox { FontSize = 16, Height = 190, Margin = new Thickness(0, 8, 0, 0) };
        private readonly TextBox _add = new TextBox
        {
            FontSize = 16,
            Width = 160,
            Padding = new Thickness(4, 3, 4, 3),
            CharacterCasing = CharacterCasing.Upper,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        private readonly Button _btnCurrent = new Button { Content = "Make current", FontSize = 16, Height = 32, Padding = new Thickness(9, 0, 9, 0), IsEnabled = false };

        // True when the log's current callsign was changed, so the caller reloads its list.
        public bool Changed { get; private set; }

        public LogCallsignsWindow(DataAccess dal, long logId, string logName, string mainWindowCallsign)
        {
            _dal = dal;
            _logId = logId;

            Title = "Callsigns — " + logName;
            Width = 520;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

            root.Children.Add(new TextBlock
            {
                Text = "The station callsigns this log holds QSOs under. The current one is the log's "
                     + "callsign now: opening the log puts it into the main window's Station callsign.",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap
            });
            root.Children.Add(_list);
            _list.SelectionChanged += (s, e) =>
            {
                var sel = _list.SelectedItem as LogCallsignUse;
                _btnCurrent.IsEnabled = sel != null && !sel.IsCurrent;
            };

            var currentRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            _btnCurrent.Click += MakeCurrent_Click;
            currentRow.Children.Add(_btnCurrent);
            root.Children.Add(currentRow);

            root.Children.Add(new Border
            {
                BorderBrush = System.Windows.Media.Brushes.LightGray,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = new Thickness(0, 14, 0, 12)
            });

            root.Children.Add(new TextBlock
            {
                Text = "Add a callsign to this log",
                FontSize = 16,
                FontWeight = FontWeights.Bold
            });
            root.Children.Add(new TextBlock
            {
                Text = "Use this when your station callsign changes and you want to keep logging into "
                     + "this same log. The callsign you add becomes the log's current one; the earlier "
                     + "ones stay, because their QSOs are still here.",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.Gray,
                Margin = new Thickness(0, 4, 0, 0)
            });

            var addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            addRow.Children.Add(_add);
            var btnAdd = new Button { Content = "Add", FontSize = 16, Height = 32, Width = 90, Margin = new Thickness(8, 0, 0, 0) };
            btnAdd.Click += Add_Click;
            addRow.Children.Add(btnAdd);
            root.Children.Add(addRow);

            // Pre-filled with what is in the main window, which is where the operator has just typed the
            // callsign he wants to use - but only when this log does not have it already.
            string typed = (mainWindowCallsign ?? string.Empty).Trim();
            if (typed.Length > 0 && !_dal.LogAcceptsCallsign(_logId, typed)) _add.Text = typed;

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 18, 0, 0)
            };
            var btnClose = new Button { Content = "Close", FontSize = 16, Height = 32, Width = 100, IsCancel = true };
            btnClose.Click += (s, e) => Close();
            buttons.Children.Add(btnClose);
            root.Children.Add(buttons);

            Content = root;
            LoadCallsigns();
        }

        private void LoadCallsigns()
        {
            try
            {
                var uses = _dal.GetCallsignsInLog(_logId);
                _list.DisplayMemberPath = "Display";
                _list.ItemsSource = uses;
                _list.SelectedItem = uses.FirstOrDefault(u => u.IsCurrent);
                _btnCurrent.IsEnabled = false;   // the current one is selected, so there is nothing to change
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void MakeCurrent_Click(object sender, RoutedEventArgs e)
        {
            var sel = _list.SelectedItem as LogCallsignUse;
            if (sel == null || sel.IsCurrent) return;

            if (!HolyMessageBox.ShowConfirm(
                    "This log becomes a log for \"" + sel.Callsign + "\".\n\n" +
                    "Opening it will put " + sel.Callsign + " into the main window's Station callsign, and new " +
                    "QSOs made with it belong here. Nothing already in the log changes.\n\nMake " +
                    sel.Callsign + " the current callsign?",
                    "Callsigns", HolyMsgType.Info, this))
                return;

            _dal.SetCurrentLogCallsign(_logId, sel.Callsign);
            Changed = true;
            LoadCallsigns();
        }

        private void Add_Click(object sender, RoutedEventArgs e)
        {
            string call = CallsignIdentity.Base((_add.Text ?? string.Empty).Trim());
            if (call.Length == 0)
            {
                HolyMessageBox.ShowWarning("Type the callsign to add to this log.", "Callsigns", this);
                _add.Focus();
                return;
            }

            // SHAPED LIKE A CALLSIGN? The same test the entry form and the Alerts list use, and like
            // them it only WARNS: a real callsign this program has never met is still his to type, and
            // the one thing that must not happen is the log refusing a call that is genuinely his.
            if (!CallsignIdentity.LooksLikeCallsign(call)
                && !HolyMessageBox.ShowConfirm(
                        "\"" + call + "\" is not shaped like a callsign.\n\nUse it anyway?",
                        "Callsigns", HolyMsgType.Warning, this))
            {
                _add.Focus();
                return;
            }

            // Already here: nothing to add. Make it the current one instead - that is the only thing
            // pressing Add could have meant.
            if (_dal.LogAcceptsCallsign(_logId, call))
            {
                var uses = _dal.GetCallsignsInLog(_logId);
                if (uses.Any(u => CallsignIdentity.Same(u.Callsign, call) && u.IsCurrent))
                {
                    HolyMessageBox.Show("\"" + call + "\" is already this log's current callsign.", "Callsigns", HolyMsgType.Info, this);
                    return;
                }
                if (!HolyMessageBox.ShowConfirm(
                        "This log already holds QSOs made with \"" + call + "\".\n\n" +
                        "Make it the log's current callsign?",
                        "Callsigns", HolyMsgType.Info, this))
                    return;
            }
            else if (!HolyMessageBox.ShowConfirm(
                    "From now on this log is for \"" + call + "\".\n\n" +
                    "New QSOs made with " + call + " belong here, and opening the log will put " + call +
                    " into the main window's Station callsign. The callsigns already in the log stay as " +
                    "they are — their QSOs are still here.\n\nAdd " + call + " to this log?",
                    "Callsigns", HolyMsgType.Warning, this))
                return;

            _dal.SetCurrentLogCallsign(_logId, call);
            Changed = true;
            _add.Text = string.Empty;
            LoadCallsigns();
        }
    }

    // COPYING QSOs INTO ANOTHER LOG (his request, 2026-12-08), from three places: a whole log (Log
    // Manager, right-click a log), and one QSO or a selection (right-click in the main log table or the
    // Log Workshop). One place for the questions so all three ask them alike:
    //   1. which log to copy into - any log but the one the QSOs come from;
    //   2. always a confirm before anything is written;
    //   3. in that confirm, "Be careful" when the target is a contest log and the QSOs come from a log
    //      that is not of that same contest: they probably lack the exchange that contest needs. Into a
    //      general log, or between two logs of the same contest, there is nothing to warn about.
    // The copies are independent QSOs (DataAccess.CopyQsosToLog). QSOs already in the target are skipped.
    internal static class CopyToLog
    {
        // qsos: the QSOs to copy, or null with wholeLogId to copy every QSO of that log.
        // showBusy: the caller's spinner, when it has one (null takes it down). Returns the target log's
        // Id, or 0 when nothing was copied (cancelled, or failed and already reported).
        public static async System.Threading.Tasks.Task<long> Run(Window owner, DataAccess dal, IList<QSO> qsos,
            long wholeLogId, string wholeLogName, int count, Action<string> showBusy)
        {
            const string title = "Copy to Another Log";
            if (dal == null || count <= 0) return 0;
            bool whole = qsos == null;

            HashSet<long> sourceLogs;
            try { sourceLogs = whole ? new HashSet<long> { wholeLogId } : dal.GetLogIdsOfQsos(qsos); }
            catch (Exception ex) { Log.Swallow(ex); sourceLogs = new HashSet<long>(); }

            // Every log but the one the QSOs come from. (A selection drawn from several logs - possible
            // in a Log Workshop over all logs - may go into any of them; what is already there is skipped.)
            List<LogInfo> others = dal.GetLogs()
                .Where(l => !(sourceLogs.Count == 1 && sourceLogs.Contains(l.Id)))
                .ToList();
            if (others.Count == 0)
            {
                HolyMessageBox.ShowWarning("There is no other log to copy into.\nCreate a new log first.", title, owner);
                return 0;
            }

            string what = whole ? "all QSOs of " + wholeLogName
                        : count == 1 ? "the QSO with " + (qsos[0].DXCall ?? "?")
                        : count.ToString("N0") + " QSOs";
            LogInfo target = PickTarget(owner, "Copy " + what + " into:", others);
            if (target == null) return 0;

            string targetEvent = target.EventType ?? string.Empty;
            bool needsWarning = false;
            if (targetEvent.Length > 0)
                foreach (long id in sourceLogs.DefaultIfEmpty(0))
                    if (!string.Equals(id > 0 ? dal.GetLogEventType(id) : string.Empty, targetEvent, StringComparison.OrdinalIgnoreCase))
                        needsWarning = true;

            string message = whole
                ? "Copy all " + count.ToString("N0") + " QSOs of:\n**##" + wholeLogName + "##**\ninto:\n**##" + target.Name + "##**\n\n"
                : "Copy " + (count == 1 ? "the QSO with **" + (qsos[0].DXCall ?? "?") + "**" : count.ToString("N0") + " QSOs")
                  + " into:\n**##" + target.Name + "##**\n\n";
            message += count == 1 ? "If it is already there, it will not be copied again."
                                  : "QSOs that are already there will not be copied again.";
            if (needsWarning)
            {
                string contestName = Contests.ContestService.FindById(targetEvent)?.Name ?? targetEvent;
                message += "\n\n**Be careful:** " + target.Name + " is a log for the " + contestName + " contest.\n"
                         + "The QSOs you copy may not have the exchange this contest needs.";
            }
            message += "\n ";   // an empty row above the buttons, as in Delete Log

            if (!HolyMessageBox.ShowConfirm(message, title, needsWarning ? HolyMsgType.Warning : HolyMsgType.Info, owner,
                                            yesText: "Copy", noText: "Cancel", fitLongestLine: true))
                return 0;

            int copied = 0, skipped = 0;
            string error = null;
            showBusy?.Invoke("Copying\u2026");
            try
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        copied = whole ? dal.CopyWholeLog(wholeLogId, target.Id, out skipped)
                                       : dal.CopyQsosToLog(qsos, target.Id, out skipped);
                    }
                    catch (Exception ex) { error = ex.Message; Log.Warn("Copy to log " + target.Id + " FAILED: " + ex); }
                });
            }
            finally { showBusy?.Invoke(null); }

            if (error != null)
            {
                HolyMessageBox.ShowError("Nothing was copied.\n\n" + error, title, owner);
                return 0;
            }

            // The open log just grew: show it.
            if (target.Id == dal.ActiveLogId)
                (Application.Current?.MainWindow as MainWindow)?.ReloadActiveLogQsos();

            string done = copied.ToString("N0") + (copied == 1 ? " QSO was" : " QSOs were") + " copied into " + target.Name + ".";
            if (skipped > 0)
                done += "\n" + skipped.ToString("N0") + (skipped == 1 ? " QSO was" : " QSOs were")
                      + " already there and " + (skipped == 1 ? "was" : "were") + " not copied again.";
            HolyMessageBox.ShowSuccess(done, title, owner);
            return target.Id;
        }

        // The small window that asks which log. Built in code: one line, one list, two buttons.
        private static LogInfo PickTarget(Window owner, string question, List<LogInfo> logs)
        {
            var win = new Window
            {
                Title = "Copy to Another Log",
                Width = 480,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Owner = owner,
            };
            win.SetResourceReference(Control.BackgroundProperty, "WindowBg");
            WindowBounds.Attach(win, "CopyToLog");   // remember where he put it

            var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            panel.Children.Add(new TextBlock
            {
                Text = question,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8),
            });

            // Each log by name, with its contest after it, so a contest log is seen as one before choosing.
            var items = logs.Select(l => new KeyValuePair<LogInfo, string>(l,
                string.IsNullOrEmpty(l.EventType)
                    ? l.Name
                    : l.Name + "  (" + (Contests.ContestService.FindById(l.EventType)?.Name ?? l.EventType) + ")"))
                .ToList();
            var combo = new ComboBox { FontSize = 16, ItemsSource = items, DisplayMemberPath = "Value", SelectedIndex = 0 };
            panel.Children.Add(combo);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                                           Margin = new Thickness(0, 18, 0, 0) };
            var ok = new Button { Content = "Next", Width = 100, Height = 32, FontSize = 16, FontWeight = FontWeights.Bold,
                                  IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Cancel", Width = 100, Height = 32, FontSize = 16, IsCancel = true };
            ok.Click += (s, a) => { win.DialogResult = true; };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            win.Content = panel;

            if (win.ShowDialog() != true || combo.SelectedItem == null) return null;
            return ((KeyValuePair<LogInfo, string>)combo.SelectedItem).Key;
        }
    }
}
