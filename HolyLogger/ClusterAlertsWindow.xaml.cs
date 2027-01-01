using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // The cluster's watch list, opened from the bell under the "Latest" button. One column, typed by
    // hand: every callsign here is one the operator does not want to miss. A spot for it rings the
    // new-country sound and is framed in purple; on a band or mode the table is not showing it is
    // pinned on its own line inside the table instead, which is the whole point of a watch.
    // Below the table, "Mode alert" does the same for every spot on a ticked mode.
    //
    // There is no OK/Cancel: an edit is saved the moment the cell is left, the same way the cluster's
    // other settings behave. The list lives in Settings.ClusterAlertCallsigns as one comma-separated
    // line, and MainWindow keeps the live set the spots are matched against.
    public partial class ClusterAlertsWindow : Window
    {
        private readonly MainWindow _main;
        private readonly ObservableCollection<AlertCall> _calls = new ObservableCollection<AlertCall>();
        private bool _loading;

        public ClusterAlertsWindow(MainWindow main)
        {
            InitializeComponent();
            RightClickHint.MarkRows(GRD_Calls);   // the menu pointer on the rows: they have a right-click menu
            _main = main;
            Owner = main;

            RememberPlace();

            _loading = true;
            try
            {
                LoadRows();
            }
            finally { _loading = false; }

            GRD_Calls.ItemsSource = _calls;
            SetUpSorting();
            SetUpPickBoxes();
            BuildModeBoxes();
            BuildBandBoxes();
            CertificateWatch.Changed += CertificateWatch_Changed;
            Closed += (a, b) => CertificateWatch.Changed -= CertificateWatch_Changed;

            // Set before the handler can fire, so filling the box in does not count as a change.
            if (_main != null) CHK_Dxpedition.IsChecked = _main.ClusterAlertOnDxpeditions;
            // Covers the Delete key and the row the user removes with it; typed edits come through
            // Calls_CellEditEnding, which fires before the item is in the collection. A removal can
            // also take the blank line away, so one is put back.
            _calls.CollectionChanged += (a, b) =>
            {
                // A certificate line removed (Remove, the right-click menu or the Delete key) turns
                // that certificate's alert off; its report shows it off next time.
                if (!_loading && b.OldItems != null)
                    foreach (var gone in b.OldItems.OfType<AlertCall>().Where(r => r.IsCertificate))
                        CertificateWatch.Stop(CertificateWatch.ActiveLogId(), gone.CertId);
                SaveList();
                Dispatcher.BeginInvoke(new Action(TidyBlankLines),
                                       System.Windows.Threading.DispatcherPriority.Background);
            };

            Closing += (a, b) =>
            {
                // THE LAST CALLSIGN NEVER LEFT ITS CELL. Closing the window commits the line without a
                // CellEditEnding, so a callsign typed and then closed straight away was saved with
                // nothing said about it - which is how "TA" reached the list. Everything on the list is
                // asked about here, on the one path out that every other path ends at.
                if (!ConfirmOddCallsignsBeforeClosing()) { b.Cancel = true; return; }
                SaveList();
            };

            // OPEN WITH THE CURSOR ON THE EMPTY LINE. The window is opened to write a callsign into
            // it, so it is ready to be written in - no click, no hunting for the line at the bottom.
            Loaded += (a, b) => StartTypingOnTheEmptyLine();
        }

        // The list changed somewhere else while this window was open - "Copy to Alert" on a cluster
        // spot, for instance - so the grid is filled again from what was saved.
        internal void ReloadFromSettings()
        {
            _loading = true;
            try
            {
                _calls.Clear();
                LoadRows();
            }
            finally { _loading = false; }
        }

        // The saved list, with each line's Mode box. The settings keep only the lines that ask for one
        // mode, so a list written before the column existed comes back on "Any" throughout.
        private void LoadRows()
        {
            if (_main != null)
            {
                foreach (var entity in _main.GetClusterAlertEntities())
                    Add(AlertCall.ForEntity(entity.Key, NameOfEntity(entity.Key), NameOfMode(entity.Value)));
                foreach (var state in _main.GetClusterAlertStates())
                    Add(AlertCall.ForState(state.Key, NameOfMode(state.Value)));
                foreach (var zone in _main.GetClusterAlertZones())
                    Add(AlertCall.ForZone(zone.Key, NameOfMode(zone.Value)));

                var modes = _main.GetClusterAlertCallModes();
                foreach (string call in _main.GetClusterAlertCallsigns())
                {
                    string mode;
                    if (!modes.TryGetValue(call.Trim(), out mode)) mode = MainWindow.ClusterAlertAnyMode;
                    Add(new AlertCall { Call = call, Mode = NameOfMode(mode) });
                }
            }
            LoadCertificateRows();
            EnsureTrailingEmptyLine();
        }

        // THE CERTIFICATES ARE IN THE SAME LIST, in green, at the top (his wish, 2026-12-08: "one window
        // with alerts info no matter if it is a callsign or certificate"). They are the ones turned on
        // in a certificate report ("Alert me in the cluster"); a line cannot be typed in, only removed.
        private void LoadCertificateRows()
        {
            bool was = _loading;
            _loading = true;
            try
            {
                for (int i = _calls.Count - 1; i >= 0; i--)
                    if (_calls[i].IsCertificate) _calls.RemoveAt(i);
                int at = 0;
                foreach (var cert in CertificateWatch.Watched(CertificateWatch.ActiveLogId()))
                    _calls.Insert(at++, AlertCall.ForCertificate(cert.Key, cert.Value));
            }
            finally { _loading = was; }
        }

        // The list changed elsewhere (a report turned one on, or this window took one off).
        private void CertificateWatch_Changed()
            => Dispatcher.BeginInvoke(new Action(LoadCertificateRows));

        // ── Alert on Entity, Alert on USA State: the lists to pick from ───
        private PickBox _entityBox, _stateBox, _cqZoneBox, _ituZoneBox;

        private void SetUpPickBoxes()
        {
            // Some 340 entities and a flag apiece. Deleted entities are left out, since nobody can be
            // spotted from one.
            _entityBox = new PickBox(PNL_Entity, CB_Entity,
                () => DXCCManager.CountryLookup.Shared.AllEntities()
                    .Where(e => e.Code > 0 && !e.Deleted && !string.IsNullOrWhiteSpace(e.Name))
                    .Select(e => new SearchCountryItem(e.Name.Trim()))
                    .Where(i => i.Code > 0)
                    .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase),
                (typed, o) => AlertEntities.Rank(typed, ((SearchCountryItem)o).Code, ((SearchCountryItem)o).Name),
                o =>
                {
                    var item = (SearchCountryItem)o;
                    AddPicked(_calls.FirstOrDefault(r => r.EntityCode == item.Code)
                              ?? AlertCall.ForEntity(item.Code, item.Name, MainWindow.ClusterAlertAnyMode));
                });

            _stateBox = new PickBox(PNL_State, CB_State,
                () => AlertStates.All(),
                (typed, o) => AlertStates.Rank(typed, ((AlertStates.State)o).Code, ((AlertStates.State)o).Name),
                o =>
                {
                    var item = (AlertStates.State)o;
                    AddPicked(_calls.FirstOrDefault(r => r.StateCode == item.Code)
                              ?? AlertCall.ForState(item.Code, MainWindow.ClusterAlertAnyMode));
                });

            Action<object> zonePicked = o =>
            {
                var item = (AlertZones.Zone)o;
                AddPicked(_calls.FirstOrDefault(r => r.ZoneKey == item.Key)
                          ?? AlertCall.ForZone(item.Key, MainWindow.ClusterAlertAnyMode));
            };
            _cqZoneBox = new PickBox(PNL_CqZone, CB_CqZone, () => AlertZones.All(AlertZones.Cq),
                (typed, o) => AlertZones.Rank(typed, ((AlertZones.Zone)o).Number), zonePicked);
            _ituZoneBox = new PickBox(PNL_ItuZone, CB_ItuZone, () => AlertZones.All(AlertZones.Itu),
                (typed, o) => AlertZones.Rank(typed, ((AlertZones.Zone)o).Number), zonePicked);
        }

        // What was picked becomes a line above the callsigns. One already there is only shown.
        private void AddPicked(AlertCall row)
        {
            try
            {
                GRD_Calls.CommitEdit(DataGridEditingUnit.Row, true);
                if (!_calls.Contains(row))
                {
                    row.PropertyChanged += Row_PropertyChanged;
                    _calls.Insert(_calls.Count(r => r.IsFixed), row);   // CollectionChanged saves it
                }
                GRD_Calls.SelectedItem = row;
                GRD_Calls.ScrollIntoView(row);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static string NameOfEntity(int code)
        {
            foreach (var e in DXCCManager.CountryLookup.Shared.AllEntities())
                if (e.Code == code) return e.Name;
            return string.Empty;
        }

        // A certificate, entity or state line is not typed in.
        private void Calls_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
        {
            var row = e.Row == null ? null : e.Row.Item as AlertCall;
            if (row == null) return;
            if (row.IsFixed) { e.Cancel = true; return; }
            // The line being written in is the picked line, however he came to it, so what Remove
            // takes and what is painted are always the same line.
            row.IsBeingWritten = IsBlank(row);
            if (GRD_Calls.SelectedItem != row) GRD_Calls.SelectedItem = row;
        }

        // The stored mode is upper case; the box offers the words as they are written in it.
        private static string NameOfMode(string stored)
        {
            string m = (stored ?? string.Empty).Trim();
            if (m.Length == 0) return MainWindow.ClusterAlertAnyMode;
            foreach (string known in AlertModes)
                if (string.Equals(known, m, StringComparison.OrdinalIgnoreCase)) return known;
            return MainWindow.ClusterAlertAnyMode;
        }

        // A LINE IS ALWAYS WAITING AT THE BOTTOM, the same way the Favorite Channels window keeps one.
        // WPF's own "new item placeholder" is not enough: the moment it is typed into it BECOMES the
        // row being written, and nothing is left below it - which reads as "there is no way to add
        // another". So the window keeps the blank line itself, and opens a new one the moment the last
        // one is written in. Blank lines are dropped when the list is saved.
        private void EnsureTrailingEmptyLine()
        {
            if (_calls.Count == 0 || !IsBlank(_calls[_calls.Count - 1]))
                Add(new AlertCall());
        }

        private static bool IsBlank(AlertCall row)
        {
            return row == null || (!row.IsFixed && (row.Call ?? string.Empty).Trim().Length == 0);
        }

        // ONE EMPTY LINE, NEVER TWO. Typing opens a fresh line below; rubbing the callsign out again has
        // to close it, or every callsign written and deleted leaves another empty line behind.
        //
        // The line the operator is IN is the one that survives: he has just cleared it and may be about
        // to type again, so it becomes the empty line at the bottom and the spare one goes.
        private void TidyBlankLines()
        {
            if (_loading) return;

            var current = GRD_Calls.CurrentItem as AlertCall;
            bool keepCurrent = current != null && IsBlank(current) && _calls.Contains(current);

            for (int i = _calls.Count - 1; i >= 0; i--)
            {
                if (!IsBlank(_calls[i])) continue;
                if (keepCurrent && _calls[i] == current) continue;
                if (!keepCurrent && i == _calls.Count - 1) continue;   // the one waiting at the bottom
                _calls.RemoveAt(i);
            }

            EnsureTrailingEmptyLine();
        }

        // Every row is watched, so that the first letter typed into the last line opens the next one.
        private void Add(AlertCall row)
        {
            if (row == null) return;
            row.PropertyChanged -= Row_PropertyChanged;   // never twice
            row.PropertyChanged += Row_PropertyChanged;
            _calls.Add(row);
        }

        // Deferred: this arrives in the middle of a cell edit, and changing the bound collection right
        // then upsets the grid (and an ObservableCollection refuses a change inside its own event).
        private void Row_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_loading) return;

            // The box is saved the moment it is picked, like a tick in the mode boxes below.
            if (e.PropertyName == "Mode")
            {
                SaveList();
                return;
            }

            if (e.PropertyName != "Call") return;
            Dispatcher.BeginInvoke(new Action(TidyBlankLines),
                                   System.Windows.Threading.DispatcherPriority.Background);
        }

        // The empty line the window keeps at the bottom is simply the last row.
        private void StartTypingOnTheEmptyLine()
        {
            try
            {
                if (GRD_Calls.Items.Count == 0 || GRD_Calls.Columns.Count == 0) return;

                object newLine = GRD_Calls.Items[GRD_Calls.Items.Count - 1];
                GRD_Calls.ScrollIntoView(newLine);
                GRD_Calls.CurrentCell = new DataGridCellInfo(newLine, GRD_Calls.Columns[0]);
                GRD_Calls.Focus();
                GRD_Calls.BeginEdit();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ONE CLICK, NOT TWO. A DataGrid takes the first click as "pick this line" and only the second
        // as "write in it", which in a window whose whole purpose is typing is one click too many.
        private void Calls_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // The Mode box opens on a click of its own; putting its cell into edit here would only get
            // in the way of it.
            if (FindParentModeBox(e.OriginalSource as DependencyObject) != null) return;

            var cell = FindParentCell(e.OriginalSource as DependencyObject);
            if (cell == null || cell.IsEditing) return;

            try
            {
                GRD_Calls.CurrentCell = new DataGridCellInfo(cell);
                // Selected as well as current: Remove works on the selection, and a line clicked into
                // is the line the operator means.
                var row = cell.DataContext as AlertCall;
                if (row != null) GRD_Calls.SelectedItem = row;
                GRD_Calls.BeginEdit();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // RIGHT-CLICK ON A CALLSIGN TAKES IT OFF (user, 2026-12-01). The press makes the line under the
        // pointer the current one - the menu then acts on the line being pointed at, not on whatever
        // was last clicked - and the menu item says which callsign is going.
        private AlertCall _rightClicked;

        private void Calls_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
        {
            var cell = FindParentCell(e.OriginalSource as DependencyObject);
            _rightClicked = cell == null ? null : cell.DataContext as AlertCall;
            if (_rightClicked == null || IsBlank(_rightClicked)) return;

            try
            {
                // The line being typed into is closed first: its text would otherwise be written back
                // after the row had gone.
                GRD_Calls.CommitEdit(DataGridEditingUnit.Row, true);
                GRD_Calls.SelectedItem = _rightClicked;
                if (GRD_Calls.Columns.Count > 0)
                    GRD_Calls.CurrentCell = new DataGridCellInfo(_rightClicked, GRD_Calls.Columns[0]);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // No menu beside the lines, and none on the empty line at the bottom: there is nothing there
        // to remove, and a menu that does nothing is worse than no menu.
        private void Calls_ContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            if (_rightClicked == null || IsBlank(_rightClicked) || !_calls.Contains(_rightClicked))
            {
                e.Handled = true;
                return;
            }
            MNU_Remove.Header = "Remove " + (_rightClicked.IsFixed && !_rightClicked.IsZone ? _rightClicked.Country : (_rightClicked.Call ?? string.Empty).Trim());
        }

        private static DataGridCell FindParentCell(DependencyObject from)
        {
            while (from != null && !(from is DataGridCell))
                from = VisualTreeHelper.GetParent(from);
            return from as DataGridCell;
        }

        private static ComboBox FindParentModeBox(DependencyObject from)
        {
            while (from != null && !(from is ComboBox) && !(from is DataGridCell))
                from = VisualTreeHelper.GetParent(from);
            return from as ComboBox;
        }

        // The grid commits the cell AFTER this event, so the save is queued behind it - reading the
        // collection here would still show the pre-edit text.
        private void Calls_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (_loading) return;
            // The selection is left where it is: nothing colours it now (see the grid's CellStyle),
            // and Remove needs a line to act on.
            var edited = e.Row == null ? null : e.Row.Item as AlertCall;
            if (edited != null) edited.IsBeingWritten = false;
            Dispatcher.BeginInvoke(new Action(() => { SaveList(); CheckTypedCallsign(edited); }),
                                   System.Windows.Threading.DispatcherPriority.Background);
        }

        // THE SAME QUESTION THE DX CALLSIGN BOX ASKS, asked here for the same reason. A watch list is
        // only as good as what is typed into it: a callsign with a typo in it never rings, and nothing
        // ever tells the operator why. The two tests are the Log Fixer's own - are the characters ones
        // a callsign can hold, and is there a letter and a digit in it.
        //
        // AND IT ONLY WARNS, like the entry form: a special-event or portable call he knows to be right
        // is kept exactly as typed. The program is not the authority on callsigns; he is.
        private void CheckTypedCallsign(AlertCall row)
        {
            if (row == null || row.IsFixed) return;

            string call = (row.Call ?? string.Empty).Trim();
            if (call.Length == 0) return;               // an empty line is simply dropped when saved

            if (AlertCalls.LooksRight(call)) return;

            bool keepIt = HolyMessageBox.ShowConfirm(
                "**\"" + call + "\"** does not look like a callsign." + Environment.NewLine + Environment.NewLine
                + "Keep it on the alerts list anyway?",
                "Check the callsign", HolyMsgType.Warning, this, 0, "Keep it", "Let me fix it");

            if (keepIt)
            {
                _keptAsTyped.Add(call);   // asked and answered; the close does not ask again
                return;
            }

            // He chose to fix it: the line goes back into edit with the text selected, so the right
            // callsign can be typed straight over it.
            StartTypingOn(row);
        }

        // Callsigns he has already been asked about and kept. Asked once, not at every turn.
        private readonly HashSet<string> _keptAsTyped = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Everything on the list, checked on the way out. Returns false to keep the window open.
        private bool ConfirmOddCallsignsBeforeClosing()
        {
            var odd = new List<AlertCall>();
            foreach (var row in _calls)
            {
                if (row == null || row.IsFixed) continue;
                string call = (row.Call ?? string.Empty).Trim();
                if (call.Length == 0) continue;
                if (_keptAsTyped.Contains(call)) continue;
                if (AlertCalls.LooksRight(call)) continue;
                odd.Add(row);
            }
            if (odd.Count == 0) return true;

            string names = string.Join(", ", odd.Select(r => "**" + (r.Call ?? string.Empty).Trim() + "**"));
            bool keep = HolyMessageBox.ShowConfirm(
                (odd.Count == 1 ? names + " does not look like a callsign." + Environment.NewLine + Environment.NewLine
                                : names + " do not look like callsigns." + Environment.NewLine + Environment.NewLine)
                + "Keep them on the alerts list anyway?",
                "Check the callsigns", HolyMsgType.Warning, this, 0, "Keep them", "Let me fix them");

            if (keep)
            {
                foreach (var row in odd) _keptAsTyped.Add((row.Call ?? string.Empty).Trim());
                return true;
            }

            // He wants to fix them: the window stays open with the first one ready to be typed over.
            StartTypingOn(odd[0]);
            return false;
        }

        // Put the caret in one line, with what is there selected.
        private void StartTypingOn(AlertCall row)
        {
            try
            {
                if (row == null || GRD_Calls.Columns.Count == 0) return;
                GRD_Calls.ScrollIntoView(row);
                GRD_Calls.SelectedItem = row;
                GRD_Calls.CurrentCell = new DataGridCellInfo(row, GRD_Calls.Columns[0]);
                GRD_Calls.Focus();
                GRD_Calls.BeginEdit();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // REMOVE TAKES THE LINE THE OPERATOR IS IN. It used to ask only for the SELECTED row, and a
        // line being typed into is not necessarily selected - so pressing Remove with the cursor sitting
        // in a callsign did nothing at all, which reads as a broken button. The line being edited is
        // closed first (its text would otherwise be written back after the row had gone).
        // ONLY THE PICKED LINE, the one that is painted (user, 2026-12-13): after a line was removed
        // the grid moves on to another by itself, and a second press took that one too, unannounced.
        private void BtnRemove_Click(object sender, RoutedEventArgs e)
        {
            try { GRD_Calls.CommitEdit(DataGridEditingUnit.Row, true); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            var row = GRD_Calls.SelectedItem as AlertCall;
            if (row != null && !IsBlank(row)) _calls.Remove(row);   // CollectionChanged saves, and puts a blank line back
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        // The ? button: what stood at the top of the window, and what each kind of alert looks and
        // sounds like in the cluster (user, 2026-12-13). The same is told at length in the User Manual
        // under "Cluster alerts" - a change here belongs there too.
        // The bell's right-click turns the alerts off; the title says so, or a new line would seem not to work.
        internal void ShowAlertsOn(bool on) => Title = on ? "Alerts" : "Alerts are off - right-click the bell to turn them on";

        private void BtnWhat_Click(object sender, RoutedEventArgs e) => BuildHelp(this).ShowDialog();

        // A SAMPLE SPOT UNDER EACH EXPLANATION (user, 2026-12-14): a colour is seen, not described.
        internal static Window BuildHelp(Window owner, bool thisWindow = false)
        {
            var page = new StackPanel { Margin = new Thickness(20, 16, 20, 4) };
            Action<string, double> title = (text, above) => page.Children.Add(new TextBlock
                { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, above, 0, 6) });
            Action<string, double> say = (text, above) => page.Children.Add(new TextBlock
                { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, above, 0, 0) });
            // THE REASONS, NOT THE LOOK (user, 2026-12-14): the sample below shows how the row looks, so the
            // words say only why - each reason in bold, with a little space before the next one.
            Action<string, string[], string, double> why = (lead, reasons, sound, above) =>
            {
                var line = new WrapPanel { Margin = new Thickness(0, above, 0, 0) };
                if (lead != null) line.Children.Add(new TextBlock { Text = lead, Margin = new Thickness(0, 0, 14, 0) });
                foreach (string reason in reasons)
                    line.Children.Add(new TextBlock { Text = reason, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 22, 0) });
                if (sound != null) line.Children.Add(new TextBlock { Text = "Sound: " + sound });
                page.Children.Add(line);
            };
            Action<FrameworkElement> sample = row => { row.Margin = new Thickness(0, 5, 0, 0); page.Children.Add(row); };

            if (thisWindow)
            {
            say("Type a callsign on the empty line at the bottom, or pick an entity, a USA state or a zone.", 0);
            say("A star stands for any letters and digits: *WWA finds every callsign that ends with WWA, and 4X* every callsign that begins with 4X.", 2);
            say("Leave Mode on Any, or pick one mode to be told about that line on that mode only.", 2);
            say("Green lines are certificates you turned on in Log Statistics.", 2);
            say("The state is taken from the station's QRZ page, so it needs a QRZ subscription.", 2);
            say("A zone comes from HolyCluster when it sends one. If not, it counts only when the callsign tells it for sure: not for a call with a stroke, or from a big country with many zones, like the USA or Russia.", 2);
            }
            else
            {
            // HOW TO USE THE ALERTS WINDOW has a ? of its own, here beside the heading (user, 2026-12-15).
            var use = new Button { Content = "?", Width = 34, Height = 34, FontSize = 16, FontWeight = FontWeights.Bold,
                                   Cursor = Cursors.Hand, ToolTip = "How to use the Alerts window",
                                   HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
            use.SetResourceReference(StyleProperty, "OrangeActionButtonStyle");
            use.Click += (s, e) => BuildHelp(Window.GetWindow(use), true).ShowDialog();
            var head = new Grid();
            head.Children.Add(new TextBlock { Text = "HOW AN ALERTED SPOT LOOKS", FontWeight = FontWeights.Bold,
                                              VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(use);
            page.Children.Add(head);
            say("Press the ? for how to use the Alerts window.", 0);
            why("You chose here:", new[] { "its callsign", "its entity", "its USA state", "its CQ zone", "its ITU zone", "its mode", "its band" }, "Alerts list spot", 12);
            sample(MainWindow.SampleAlertSpot("K5HOLY", "14.025", "20", "CW", "18:42", alertTip: "State Alert: Texas is on your Alerts list."));
            why(null, new[] { "Needed for a certificate you turned on" }, "New-entity spot", 14);
            sample(MainWindow.SampleAlertSpot("DL7HOLY", "7.012", "40", "CW", "18:40", neededFor: "Fed. Rep. of Germany is not confirmed in CW,\nneeded for DXCC CW."));
            why(null, new[] { "A new entity, never worked" }, "New-entity spot", 14);
            sample(MainWindow.SampleAlertSpot("P5HOLY", "18.135", "17", "SSB", "18:37", newEntity: true));
            why(null, new[] { "You worked this entity, but it is not confirmed on LoTW" }, "Unconfirmed spot", 14);
            sample(MainWindow.SampleAlertSpot("JA1HOLY", "21.074", "15", "FT8", "18:35", unconfirmed: true));

            title("ONLY INFORMATION, NO SOUND", 18);
            why(null, new[] { "You worked this entity before, but not this station" }, null, 0);
            sample(MainWindow.SampleAlertSpot("SP5HOLY", "14.031", "20", "CW", "18:34"));
            why(null, new[] { "You worked this station before, on this band and in this mode" }, null, 14);
            sample(MainWindow.SampleAlertSpot("G4HOLY", "10.118", "30", "CW", "18:33", inLog: true));
            why("You worked this station before, but:", new[] { "not on this band", "not in this mode" }, null, 14);
            sample(MainWindow.SampleAlertSpot("F5HOLY", "28.450", "10", "SSB", "18:31", inLog: true, newBandOrMode: true));
            why(null, new[] { "A DXpedition" }, null, 14);
            sample(MainWindow.SampleAlertSpot("3B8HOLY", "24.905", "12", "CW", "18:30", dxpedition: true));
            say("If you ticked Alert on DXpedition spot, it also rings with the Alerts list sound and goes to the top.", 5);

            say("A spot you chose here goes to the top of the spots. If it is on a band or mode you are not showing, it is pinned above the table.", 16);
            say("Point at the entity name of a purple or green spot to see why it is an alert. You can try it here. The callsigns are invented.", 4);
            say("Turn the sounds on or off with the gear in the Cluster window.", 4);
            }

            var ok = new Button { Content = "OK", Width = 90, Height = 36, FontSize = 16, IsDefault = true, IsCancel = true,
                                  HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 12, 0, 14) };
            ok.SetResourceReference(StyleProperty, "GoActionButtonStyle");
            // A low screen scrolls the text; OK stays in sight below it.
            var all = new DockPanel();
            DockPanel.SetDock(ok, Dock.Bottom);
            all.Children.Add(ok);
            all.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });

            var win = new Window
            {
                Title = thisWindow ? "How to use the Alerts window" : "How the alerts work", Width = thisWindow ? 640 : 780, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                FontSize = 16, ShowInTaskbar = false, Owner = owner, Content = all,
                MaxHeight = SystemParameters.WorkArea.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner
            };
            if (owner != null) win.Icon = owner.Icon;
            win.SetResourceReference(BackgroundProperty, "WindowBg");
            win.SetResourceReference(ForegroundProperty, "TextBrush");
            ok.Click += (s, e) => win.Close();
            WindowBounds.Attach(win, thisWindow ? "AlertsUseHelp" : "AlertsHelp");
            return win;
        }

        // The cluster window's own modes, in its order.
        private static readonly string[] AlertModes = { "SSB", "CW", "FT8", "DIGI", "RTTY", "FM", "AM" };

        // What the Mode box on each line offers: "Any" first, then the same modes in the same order.
        public IEnumerable<string> ModeChoices
        {
            get { return new[] { MainWindow.ClusterAlertAnyMode }.Concat(AlertModes).ToList(); }
        }

        // A tick is saved the moment it is made, like an edit in the callsign table.
        private void BuildModeBoxes()
        {
            PNL_Modes.Columns = BoxColumns;
            BuildBoxes(PNL_Modes, AlertModes, _main == null ? null : _main.GetClusterAlertModes(), SaveModes);
        }

        // The band boxes stand in two rows, and both sections have the same number of columns, so each
        // band stands under a mode box.
        private static int BoxColumns
            => Math.Max(AlertModes.Length, (MainWindow.ClusterBandOptions.Length + 1) / 2);

        // The band boxes: the cluster window's own bands in its order.
        private void BuildBandBoxes()
        {
            PNL_Bands.Columns = BoxColumns;
            BuildBoxes(PNL_Bands, MainWindow.ClusterBandOptions, _main == null ? null : _main.GetClusterAlertBands(), SaveBands);
        }

        // THE NAME STANDS BESIDE ITS BOX, not above it (user, 2026-12-13): the two sections took too
        // much of the window's height. The name is part of the box, so clicking it ticks too.
        private static void BuildBoxes(Panel panel, IEnumerable<string> names, HashSet<string> ticked, Action save)
        {
            foreach (string name in names)
            {
                // THE TICKED NAME WEARS THE FRAME IT MAKES (user, 2026-12-28): every spot in this mode,
                // or on this band, is framed in purple in the cluster, so the name is framed in purple
                // here. The frame keeps its width and only changes colour, so no box moves when it is
                // clicked and the row of boxes never jumps.
                var mark = new Border
                {
                    BorderBrush = Brushes.Transparent,
                    BorderThickness = new Thickness(CallsignLook.FrameWidth),
                    CornerRadius = new CornerRadius(CallsignLook.FrameCorner),
                    Padding = new Thickness(1, 0, 1, 0),
                    // The frame stands in the space round the name: with room of its own it cut "RTTY".
                    Margin = new Thickness(-CallsignLook.FrameWidth - 1, 0, -CallsignLook.FrameWidth - 1, 0),
                    Child = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center }
                };
                var box = new CheckBox
                {
                    Content = mark,
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 1, 0, 1),
                    IsChecked = ticked != null && ticked.Contains(name),
                    Tag = name
                };
                if (box.IsChecked == true) mark.BorderBrush = CallsignLook.AlertFrame;
                box.Checked += (a, b) => { mark.BorderBrush = CallsignLook.AlertFrame; save(); };
                box.Unchecked += (a, b) => { mark.BorderBrush = Brushes.Transparent; save(); };
                panel.Children.Add(box);
            }
        }

        private static List<string> TickedIn(Panel panel)
            => panel.Children.OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();

        private void SaveBands()
        {
            if (_main != null) _main.SetClusterAlertBands(TickedIn(PNL_Bands));
        }

        // Saved the moment it is clicked, like the mode boxes beside it.
        private void ChkDxpedition_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading || _main == null) return;
            _main.SetClusterAlertOnDxpeditions(CHK_Dxpedition.IsChecked == true);
        }

        private void SaveModes()
        {
            if (_main != null) _main.SetClusterAlertModes(TickedIn(PNL_Modes));
        }

        // Blank lines are dropped and a callsign typed twice is kept once, so the list the cluster
        // matches against is exactly what the grid shows.
        private void SaveList()
        {
            if (_loading || _main == null) return;
            var list = new List<string>();
            var modes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in _calls)
            {
                if (row == null || row.IsFixed) continue;   // certificates: CertificateWatch; entities and states: below
                string call = (row.Call ?? string.Empty).Trim();
                if (call.Length == 0) continue;
                if (!seen.Add(call)) continue;
                list.Add(call);

                string mode = (row.Mode ?? string.Empty).Trim();
                if (mode.Length > 0 && !string.Equals(mode, MainWindow.ClusterAlertAnyMode, StringComparison.OrdinalIgnoreCase))
                    modes[call] = mode;
            }
            _main.SetClusterAlertCallsigns(list, modes);
            _main.SetClusterAlertEntities(_calls.Where(r => r != null && r.IsEntity)
                .Select(r => new KeyValuePair<int, string>(r.EntityCode, OneMode(r))));
            _main.SetClusterAlertStates(_calls.Where(r => r != null && r.IsState)
                .Select(r => new KeyValuePair<string, string>(r.StateCode, OneMode(r))));
            _main.SetClusterAlertZones(_calls.Where(r => r != null && r.IsZone)
                .Select(r => new KeyValuePair<string, string>(r.ZoneKey, OneMode(r))));
        }

        // SORT BY CALLSIGN, ENTITY OR MODE (his request, 2026-12-16): click a heading for A to Z, again
        // for Z to A, a third time for the list's own order. A triangle beside the word, in a space of
        // its own, shows which. The certificate lines are never sorted and always stay on top; the
        // empty line for typing a new callsign stays at the bottom. Only what is SHOWN is sorted: the
        // saved list keeps its own order.
        private readonly Dictionary<DataGridColumn, TextBlock> _sortMarks = new Dictionary<DataGridColumn, TextBlock>();
        private DataGridColumn _sortedBy;
        private System.ComponentModel.ListSortDirection _sortDir;

        private void SetUpSorting()
        {
            try
            {
                GRD_Calls.CanUserSortColumns = true;
                var sortable = new[] { GRD_Calls.Columns[0], GRD_Calls.Columns[2], GRD_Calls.Columns[3] };
                foreach (var col in GRD_Calls.Columns) col.CanUserSort = sortable.Contains(col);
                foreach (var col in sortable)
                {
                    var word = col.Header as TextBlock;
                    if (word == null) continue;
                    var mark = new TextBlock { Width = 18, FontSize = 14, TextAlignment = TextAlignment.Center,
                                               VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
                    col.Header = null;   // the word moves into the panel
                    // THE HINT THAT IT SORTS (his request, 2026-12-16): a black up-down arrow while not
                    // sorted, a hand pointer and "Click to sort" on the heading.
                    var head = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                    head.ToolTip = word.ToolTip != null ? word.ToolTip + "\nClick to sort." : "Click to sort.";
                    word.ToolTip = null;
                    SortHint.SetMark(mark, null);
                    col.HeaderStyle = SortHint.HandHeader(GRD_Calls, col.HeaderStyle);
                    head.Children.Add(word);
                    head.Children.Add(mark);
                    col.Header = head;
                    _sortMarks[col] = mark;
                }
                GRD_Calls.Sorting += (s, e) =>
                {
                    e.Handled = true;
                    if (!_sortMarks.ContainsKey(e.Column)) return;
                    // A line still being typed is finished first: a list cannot be re-sorted mid-edit.
                    GRD_Calls.CommitEdit(DataGridEditingUnit.Row, true);
                    if (_sortedBy != e.Column) { _sortedBy = e.Column; _sortDir = System.ComponentModel.ListSortDirection.Ascending; }
                    else if (_sortDir == System.ComponentModel.ListSortDirection.Ascending) _sortDir = System.ComponentModel.ListSortDirection.Descending;
                    else _sortedBy = null;
                    foreach (var pair in _sortMarks)
                        SortHint.SetMark(pair.Value, pair.Key != _sortedBy ? (bool?)null
                                        : _sortDir == System.ComponentModel.ListSortDirection.Ascending);
                    var view = (System.Windows.Data.ListCollectionView)System.Windows.Data.CollectionViewSource.GetDefaultView(_calls);
                    view.CustomSort = _sortedBy == null ? null
                        : new AlertOrder(_calls, SortKeyOf(_sortedBy), _sortDir == System.ComponentModel.ListSortDirection.Descending);
                };
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private Func<AlertCall, string> SortKeyOf(DataGridColumn col)
        {
            if (col == GRD_Calls.Columns[2]) return r => r.Country ?? string.Empty;
            if (col == GRD_Calls.Columns[3]) return r => r.Mode ?? string.Empty;
            return r => (r.Call ?? string.Empty).Trim();
        }

        private sealed class AlertOrder : System.Collections.IComparer
        {
            private readonly IList<AlertCall> _list;
            private readonly Func<AlertCall, string> _key;
            private readonly bool _down;
            public AlertOrder(IList<AlertCall> list, Func<AlertCall, string> key, bool down) { _list = list; _key = key; _down = down; }

            // 0 = certificate (top, own order), 1 = the rest (sorted), 2 = the empty typing line (bottom).
            private static int Group(AlertCall r) => r.IsCertificate ? 0 : IsBlank(r) ? 2 : 1;

            public int Compare(object x, object y)
            {
                var a = (AlertCall)x; var b = (AlertCall)y;
                int ga = Group(a), gb = Group(b);
                if (ga != gb) return ga.CompareTo(gb);
                if (ga == 1)
                {
                    int c = string.Compare(_key(a), _key(b), StringComparison.OrdinalIgnoreCase);
                    if (c != 0) return _down ? -c : c;
                }
                return _list.IndexOf(a).CompareTo(_list.IndexOf(b));
            }
        }

        // The one mode a line asks for, or null for any.
        private static string OneMode(AlertCall row)
            => string.Equals(row.Mode, MainWindow.ClusterAlertAnyMode, StringComparison.OrdinalIgnoreCase) ? null : row.Mode;

        // One row of the grid. The setter does the tidying (trim + upper) so a callsign typed in
        // lower case, or with a stray space, is stored in the one shape the matcher expects - and it
        // asks at once what country that callsign belongs to, so the flag and the country name appear
        // as the callsign is written rather than at some later moment nobody can predict.
        public sealed class AlertCall : INotifyPropertyChanged
        {
            // A CERTIFICATE LINE: the word "Certificate" where a callsign goes, its name where a
            // country goes, no flag and no mode.
            public string CertId { get; private set; }
            public bool IsCertificate => CertId != null;
            public Visibility ModeVisibility => IsCertificate ? Visibility.Collapsed : Visibility.Visible;

            public static AlertCall ForCertificate(string id, string name)
                => new AlertCall { CertId = id, _call = "Certificate", _country = name ?? id };

            // AN ENTITY LINE: "Entity 336" where a callsign goes, then its flag, its name and a mode.
            public int EntityCode { get; private set; }
            public bool IsEntity => EntityCode > 0;

            // A USA STATE LINE: "State TX", the USA flag, the state's name and a mode.
            public string StateCode { get; private set; }
            public bool IsState => StateCode != null;

            // A ZONE LINE: "CQ Zone 14" or "ITU Zone 39" where a callsign goes, and a mode.
            public string ZoneKey { get; private set; }
            public bool IsZone => ZoneKey != null;

            public bool IsFixed => IsCertificate || IsEntity || IsState || IsZone;   // picked, not typed

            // Painted when picked: every line but the empty one and a new callsign being written.
            private bool _isBeingWritten;
            public bool IsBeingWritten
            {
                get { return _isBeingWritten; }
                set { if (_isBeingWritten == value) return; _isBeingWritten = value; Raise("CanBePainted"); }
            }
            public bool CanBePainted => !IsBlank(this) && !_isBeingWritten;

            public static AlertCall ForEntity(int code, string name, string mode)
                => new AlertCall
                {
                    EntityCode = code,
                    _call = "Entity " + code,
                    _country = name ?? string.Empty,
                    _flagPath = MainWindow.FlagPathFromCountryName(name),
                    _mode = mode
                };

            public static AlertCall ForState(string code, string mode)
                => new AlertCall
                {
                    StateCode = code,
                    _call = "State " + code,
                    _country = AlertStates.NameOf(code),
                    _flagPath = MainWindow.FlagPathFromCountryName("United States"),
                    _mode = mode
                };

            public static AlertCall ForZone(string key, string mode)
                => new AlertCall { ZoneKey = key, _call = AlertZones.NameOf(key), _mode = mode };

            // THE MODE THIS CALLSIGN IS WANTED ON. "Any" - how every line starts, and how the watch list
            // behaved before the column existed - alerts whatever it is spotted on. One mode alerts on
            // that mode alone, whether or not the cluster window is showing it.
            private string _mode = MainWindow.ClusterAlertAnyMode;
            public string Mode
            {
                get { return _mode; }
                set
                {
                    string v = string.IsNullOrWhiteSpace(value) ? MainWindow.ClusterAlertAnyMode : value.Trim();
                    if (_mode == v) return;
                    _mode = v;
                    Raise("Mode");
                }
            }

            private string _call = string.Empty;
            public string Call
            {
                get { return _call; }
                set
                {
                    // NOT trimmed here: this setter now runs on every keystroke, and taking a space
                    // away under the caret moves it. The tidying happens where the list is read.
                    string v = (value ?? string.Empty).ToUpperInvariant();
                    if (_call == v) return;
                    _call = v;
                    LookUpCountry();
                    Raise("Call");
                    Raise("CanBePainted");
                }
            }

            private string _country = string.Empty;
            public string Country
            {
                get { return _country; }
                private set { _country = value; Raise("Country"); }
            }

            private string _flagPath;
            public string FlagPath
            {
                get { return _flagPath; }
                private set { _flagPath = value; Raise("FlagPath"); }
            }

            private void LookUpCountry()
            {
                string country = string.Empty, flag = null;
                string call = _call.Trim();
                // A line with a star is many stations, maybe of many countries: no flag and no name.
                if (call.Length > 0 && call.IndexOf('*') < 0)
                    MainWindow.ResolveCallsignCountry(call, out country, out flag);
                Country = country;
                FlagPath = flag;
            }

            private void Raise(string name)
            {
                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(name));
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        // ── window position / size persistence ────────────────────────────

        // WHERE HE CLOSED IT IS WHERE IT OPENS (user, 2026-12-13). Kept by WindowBounds, like every
        // other window. The window used to save its place itself, and only when it was closed by hand:
        // left open as the program closed, the place it had been moved to was lost. The place saved the
        // old way is taken over once; the height is not, since the window needs less of it now.
        private void RememberPlace()
        {
            const string key = "ClusterAlerts";
            var s = Properties.Settings.Default;
            if (!WindowBounds.HasSaved(key) && s.ClusterAlertsWindowWidth > 0
                && !double.IsNaN(s.ClusterAlertsWindowLeft) && !double.IsNaN(s.ClusterAlertsWindowTop))
                WindowBounds.SaveRect(key, new Rect(s.ClusterAlertsWindowLeft, s.ClusterAlertsWindowTop,
                                                    Math.Max(s.ClusterAlertsWindowWidth, MinWidth), Height));
            WindowBounds.Attach(this, key);
        }
    }

    // THE CALLSIGN LINES OF THE ALERTS LIST. A star stands for any letters and digits, or for none
    // (4X1BQ, 2027-01-01): *WWA is every callsign that ends with WWA. A line without a star is one station.
    internal static class AlertCalls
    {
        // A star alone is not a pattern: it would make every spot an alert.
        internal static bool IsPattern(string line)
        {
            string s = line ?? string.Empty;
            return s.IndexOf('*') >= 0 && CallsignIdentity.HasOnlyCallsignCharacters(s.Replace("*", string.Empty));
        }

        // Nothing to ask about when it is typed.
        internal static bool LooksRight(string line)
        {
            return IsPattern(line)
                   || (CallsignIdentity.HasOnlyCallsignCharacters(line) && CallsignIdentity.HasCallsignShape(line));
        }

        internal static bool Matches(string pattern, string callsign)
        {
            string call = (callsign ?? string.Empty).Trim();
            string[] parts = pattern.Split('*');
            string first = parts[0], last = parts[parts.Length - 1];
            if (call.Length < first.Length + last.Length
                || !call.StartsWith(first, StringComparison.OrdinalIgnoreCase)
                || !call.EndsWith(last, StringComparison.OrdinalIgnoreCase)) return false;

            int at = first.Length, end = call.Length - last.Length;
            for (int i = 1; i < parts.Length - 1; i++)
            {
                int found = call.IndexOf(parts[i], at, end - at, StringComparison.OrdinalIgnoreCase);
                if (found < 0) return false;
                at = found + parts[i].Length;
            }
            return true;
        }

        // The line that wants this callsign on this mode, or null. lines: identity bases; modes: the lines
        // that ask for one mode. A star is tried on the callsign as spotted and without its /P, so *WWA
        // finds EG3WWA/P, and */P finds every portable.
        internal static string LineOf(HashSet<string> lines, Dictionary<string, string> modes, string callsign, string mode)
        {
            string call = callsign.Trim(), own = CallsignIdentity.Base(call);
            if (lines.Contains(own) && Wanted(modes, own, mode)) return own;
            foreach (string line in lines)
                if (IsPattern(line) && (Matches(line, call) || Matches(line, own)) && Wanted(modes, line, mode))
                    return line;
            return null;
        }

        private static bool Wanted(Dictionary<string, string> modes, string line, string mode)
        {
            string wanted;
            return !modes.TryGetValue(line, out wanted) || string.IsNullOrEmpty(wanted)
                   || string.Equals(wanted, (mode ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    // ALERT ON ENTITY (user, 2026-12-13): the entities on the Alerts list, kept by their ARRL number -
    // the number is the identity, a name can be spelled two ways. Stored as one comma-separated line,
    // "336,291=CW": Israel on any mode, the United States on CW only.
    internal static class AlertEntities
    {
        // Entity number -> the mode it is wanted on, or null for any mode.
        internal static Dictionary<int, string> Parse(string stored)
        {
            var map = new Dictionary<int, string>();
            foreach (string part in (stored ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                string number = (eq < 0 ? part : part.Substring(0, eq)).Trim();
                string mode = eq < 0 ? string.Empty : part.Substring(eq + 1).Trim().ToUpperInvariant();
                int code;
                if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out code) || code <= 0) continue;
                if (map.ContainsKey(code)) continue;
                map[code] = mode.Length == 0 ? null : mode;
            }
            return map;
        }

        internal static string Format(IEnumerable<KeyValuePair<int, string>> entities)
        {
            return string.Join(",", entities.Select(e =>
                e.Key.ToString(CultureInfo.InvariantCulture)
                + (string.IsNullOrWhiteSpace(e.Value) ? string.Empty : "=" + e.Value.Trim().ToUpperInvariant())));
        }

        internal static bool IsAlert(IDictionary<int, string> entities, int code, string mode)
        {
            string wanted;
            if (code <= 0 || !entities.TryGetValue(code, out wanted)) return false;
            return string.IsNullOrEmpty(wanted)
                || string.Equals(wanted, (mode ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // HOW WELL AN ENTITY ANSWERS WHAT IS TYPED: 0 is best, -1 is not at all. Digits are matched
        // against the number, letters against the name. Any WORD of the name may begin with what is
        // typed, not only the first, because the list says "Fed. Rep. of Germany" and a man types
        // "Germany"; the names that begin with it come first.
        internal static int Rank(string typed, int code, string name)
        {
            string t = (typed ?? string.Empty).Trim();
            if (t.Length == 0) return 0;

            int wantedCode; string wantedName;
            SearchWindow.ReadCountryText(t, out wantedCode, out wantedName);
            if (wantedCode > 0)
            {
                if (code == wantedCode) return 0;
                if (wantedName.Length > 0) return -1;   // "336  Israel": one entity, already picked
                return code.ToString(CultureInfo.InvariantCulture)
                           .StartsWith(wantedCode.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) ? 1 : -1;
            }

            string n = name ?? string.Empty;
            if (n.StartsWith(t, StringComparison.OrdinalIgnoreCase)) return 0;
            for (int at = n.IndexOf(t, StringComparison.OrdinalIgnoreCase); at >= 0;
                 at = at + 1 < n.Length ? n.IndexOf(t, at + 1, StringComparison.OrdinalIgnoreCase) : -1)
                if (at > 0 && !char.IsLetterOrDigit(n[at - 1])) return 1;
            return -1;
        }
    }

    // ALERT ON USA STATE (user, 2026-12-13): the states on the Alerts list, by their two letters.
    // Stored like the entities: "TX,CA=CW".
    internal static class AlertStates
    {
        // One state as the list shows it.
        public sealed class State
        {
            public string Code { get; set; }
            public string Name { get; set; }
            public override string ToString() => Code + "  " + Name;   // what the box shows once it is picked
        }

        internal static IEnumerable<State> All()
            => Enumerable.Range(1, ArrlCertificates.StateCount)
                .Select(i => new State { Code = ArrlCertificates.StateCode(i), Name = ArrlCertificates.StateName(i) })
                .OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase);

        internal static string NameOf(string code) => ArrlCertificates.StateName(ArrlCertificates.StateIndexOf(code));

        // State -> the mode it is wanted on, or null for any mode.
        internal static Dictionary<string, string> Parse(string stored)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (stored ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                string code = ArrlCertificates.StateCode(ArrlCertificates.StateIndexOf(eq < 0 ? part : part.Substring(0, eq)));
                string mode = eq < 0 ? string.Empty : part.Substring(eq + 1).Trim().ToUpperInvariant();
                if (code.Length == 0 || map.ContainsKey(code)) continue;
                map[code] = mode.Length == 0 ? null : mode;
            }
            return map;
        }

        internal static string Format(IEnumerable<KeyValuePair<string, string>> states)
        {
            return string.Join(",", states.Select(s =>
                s.Key + (string.IsNullOrWhiteSpace(s.Value) ? string.Empty : "=" + s.Value.Trim().ToUpperInvariant())));
        }

        internal static bool IsAlert(IDictionary<string, string> states, string code, string mode)
        {
            string wanted;
            if (string.IsNullOrEmpty(code) || !states.TryGetValue(code, out wanted)) return false;
            return string.IsNullOrEmpty(wanted)
                || string.Equals(wanted, (mode ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        // As AlertEntities.Rank: the two letters first, then names beginning with what is typed, then
        // names with a later word that does ("ca": California, then North Carolina).
        internal static int Rank(string typed, string code, string name)
        {
            string t = (typed ?? string.Empty).Trim();
            if (t.Length == 0) return 0;
            if (string.Equals(t, code, StringComparison.OrdinalIgnoreCase) || t == code + "  " + name) return 0;
            if (name.StartsWith(t, StringComparison.OrdinalIgnoreCase)) return 1;
            return name.IndexOf(" " + t, StringComparison.OrdinalIgnoreCase) >= 0 ? 2 : -1;
        }
    }

    // ALERT ON CQ ZONE, ITU ZONE (user, 2026-12-15): the zones on the Alerts list, stored like the
    // states: "CQ14,ITU39=CW".
    internal static class AlertZones
    {
        internal const string Cq = "CQ", Itu = "ITU";

        // One zone as the list shows it: its number.
        public sealed class Zone
        {
            public string Key { get; set; }
            public int Number { get; set; }
            public override string ToString() => Number.ToString(CultureInfo.InvariantCulture);
        }

        internal static IEnumerable<Zone> All(string kind)
            => Enumerable.Range(1, kind == Cq ? 40 : 90).Select(n => new Zone { Key = kind + n, Number = n });

        // "CQ14" -> "CQ Zone 14".
        internal static string NameOf(string key)
        {
            string kind; int number;
            return Split(key, out kind, out number) ? kind + " Zone " + number : key;
        }

        private static bool Split(string key, out string kind, out int number)
        {
            string k = (key ?? string.Empty).Trim().ToUpperInvariant();
            kind = k.StartsWith(Itu) ? Itu : k.StartsWith(Cq) ? Cq : null;
            number = 0;
            if (kind == null || !int.TryParse(k.Substring(kind.Length), NumberStyles.None, CultureInfo.InvariantCulture, out number))
                return false;
            return number >= 1 && number <= (kind == Cq ? 40 : 90);
        }

        // Zone -> the mode it is wanted on, or null for any mode.
        internal static Dictionary<string, string> Parse(string stored)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in (stored ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                string kind; int number;
                if (!Split(eq < 0 ? part : part.Substring(0, eq), out kind, out number)) continue;
                string key = kind + number;
                string mode = eq < 0 ? string.Empty : part.Substring(eq + 1).Trim().ToUpperInvariant();
                if (map.ContainsKey(key)) continue;
                map[key] = mode.Length == 0 ? null : mode;
            }
            return map;
        }

        internal static string Format(IEnumerable<KeyValuePair<string, string>> zones)
            => AlertStates.Format(zones);

        internal static bool IsAlert(IDictionary<string, string> zones, string key, string mode)
            => AlertStates.IsAlert(zones, key, mode);

        // The number typed first, then the numbers beginning with it ("1": 1, then 10 to 19).
        internal static int Rank(string typed, int number)
        {
            string t = (typed ?? string.Empty).Trim();
            if (t.Length == 0) return 0;
            string n = number.ToString(CultureInfo.InvariantCulture);
            return n == t ? 0 : n.StartsWith(t, StringComparison.Ordinal) ? 1 : -1;
        }

        // A SPOT'S ZONES (his choice, 2026-12-15: "use both"): the zone HolyCluster sent with the spot
        // when it sent one (0 when not); else the zone the callsign says FOR SURE (his rule for zones,
        // 2026-12-08: "do not fool him") - only a plain home call of an entity that lies in one zone.
        internal static IEnumerable<string> ZonesOf(string callsign, int feedCq = 0, int feedItu = 0)
        {
            int cq = feedCq >= 1 && feedCq <= 40 ? feedCq : CertificateWatch.ZoneForSure(callsign);
            if (cq > 0) yield return Cq + cq;
            int itu = feedItu >= 1 && feedItu <= 90 ? feedItu : DXCCManager.CountryLookup.Shared.ItuZoneForSure(callsign);
            if (itu > 0) yield return Itu + itu;
        }
    }

    // A DROP-DOWN LIST THAT IS SEARCHED BY TYPING. What is typed filters the list, the best answer on
    // top; Enter or a click picks one, and the box is empty again for the next. Used by both lists of
    // the Alerts window.
    internal sealed class PickBox
    {
        private readonly ComboBox _box;
        private readonly Func<IEnumerable<object>> _load;
        private readonly Func<string, object, int> _rank;   // how well an item answers the text: 0 best, -1 not at all
        private readonly Action<object> _picked;
        private System.Windows.Data.ListCollectionView _view;
        private string _filter = string.Empty;
        private bool _busy;

        // panel: the element the box sits in. Enter and Escape are caught there, because an editable
        // ComboBox takes them for itself before its own PreviewKeyDown handler is asked.
        public PickBox(UIElement panel, ComboBox box, Func<IEnumerable<object>> load,
                       Func<string, object, int> rank, Action<object> picked)
        {
            _box = box;
            _load = load;
            _rank = rank;
            _picked = picked;
            panel.PreviewKeyDown += Panel_PreviewKeyDown;
            box.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                           new TextChangedEventHandler((a, b) => OnTextChanged()));
            box.DropDownOpened += (a, b) => EnsureList();
            // A click on an item closes the list with that item in the box.
            box.DropDownClosed += (a, b) =>
            {
                object item = _busy ? null : Chosen();
                if (item != null) Pick(item);
            };
        }

        // Built the first time it is needed.
        private void EnsureList()
        {
            if (_view != null) return;
            try
            {
                var items = _load().ToList();
                if (items.Count == 0) return;   // the data is not there yet

                var place = new Dictionary<object, int>();   // the list's own order, kept within one rank
                foreach (object item in items) place[item] = place.Count;
                _view = new System.Windows.Data.ListCollectionView(items)
                {
                    Filter = o => _rank(_filter, o) >= 0,
                    CustomSort = Comparer<object>.Create((a, b) =>
                    {
                        int byRank = _rank(_filter, a).CompareTo(_rank(_filter, b));
                        return byRank != 0 ? byRank : place[a].CompareTo(place[b]);
                    })
                };
                _box.ItemsSource = _view;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The item standing in the box, or null. Text typed over a picked one no longer counts as it.
        private object Chosen()
        {
            object item = _box.SelectedItem;
            return item != null && _box.Text == item.ToString() ? item : null;
        }

        private void OnTextChanged()
        {
            // Walking the list with the arrows writes each item into the box; that is not typing.
            if (_busy || Chosen() != null) return;
            EnsureList();
            if (_view == null) return;

            _busy = true;
            try
            {
                var edit = _box.Template.FindName("PART_EditableTextBox", _box) as TextBox;
                string typed = _box.Text ?? string.Empty;
                int caret = edit == null ? 0 : edit.CaretIndex;

                _filter = typed;
                _view.Refresh();
                _box.IsDropDownOpen = typed.Trim().Length > 0 && !_view.IsEmpty;

                // Opening the list selects the whole text, and losing the picked item empties it.
                // Either would swallow the next letter, so the text and the caret are put back.
                if (_box.Text != typed) _box.Text = typed;
                if (edit != null) edit.Select(Math.Min(caret, typed.Length), 0);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { _busy = false; }
        }

        private void Panel_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Clear();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                // The item chosen with the arrows, or else the best answer to what was typed.
                object item = Chosen();
                if (item == null && _view != null && (_box.Text ?? string.Empty).Trim().Length > 0)
                    item = _view.Cast<object>().FirstOrDefault();
                if (item != null) Pick(item);
                e.Handled = true;
            }
        }

        private void Pick(object item)
        {
            Clear();
            _picked(item);
        }

        private void Clear()
        {
            bool was = _busy;
            _busy = true;
            try
            {
                _box.IsDropDownOpen = false;
                _box.SelectedItem = null;
                _box.Text = string.Empty;
                _filter = string.Empty;
                if (_view != null) _view.Refresh();
            }
            finally { _busy = was; }
        }
    }
}
