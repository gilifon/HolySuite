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
    // The log table: sorting, row marks, column order and widths.
    public partial class MainWindow
    {
        // Default log ordering on load: newest QSO first (Date desc, then Time desc) so the operator
        // immediately sees the last QSO he made at the top, with the sort arrow marking the Date column.
        private void ApplyDefaultLogSort()
        {
            if (Qsos == null)
                return;

            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(Qsos);
            if (view != null)
            {
                using (view.DeferRefresh())
                {
                    view.SortDescriptions.Clear();
                    view.SortDescriptions.Add(new System.ComponentModel.SortDescription("Date", System.ComponentModel.ListSortDirection.Descending));
                    view.SortDescriptions.Add(new System.ComponentModel.SortDescription("Time", System.ComponentModel.ListSortDirection.Descending));
                }
            }

            // Mark the Date AND Time columns as the active descending sort (they sort as one, so both
            // show the arrow), then paint the arrows.
            if (QSODataGrid != null)
            {
                foreach (var col in QSODataGrid.Columns)
                {
                    if (col.SortMemberPath == "Date" || col.SortMemberPath == "Time")
                        col.SortDirection = System.ComponentModel.ListSortDirection.Descending;
                    else
                        col.SortDirection = null;
                }
                UpdateSortArrows();
            }
        }

        // The DataGridColumnHeader.SortDirection that a header ControlTemplate's triggers read does not
        // sync reliably in this app, so the arrow glyph is painted directly into the header text instead,
        // driven by the column's own SortDirection (which IS set correctly when sorting).
        private void QSODataGrid_Sorting(object sender, DataGridSortingEventArgs e)
        {
            // Let WPF perform the sort first; it updates the column's SortDirection afterwards.
            Dispatcher.BeginInvoke(new Action(UpdateSortArrows), System.Windows.Threading.DispatcherPriority.Background);
        }

        private void QSODataGrid_LoadingRow(object sender, DataGridRowEventArgs e)
        {
            bool isAlternate = e.Row.GetIndex() % 2 != 0;
            bool isLastQso = LastQSO != null && e.Row.Item == LastQSO;

            // The plain (untinted) colour this row would have had. The Frequency and Band cells paint
            // themselves with it through the PlainRowBgCell style in the XAML, so their band-coloured
            // text stays readable when the row itself is tinted by the filter. Set from the same
            // isAlternate test used just below, so the stripes always line up.
            e.Row.Tag = isAlternate
                ? ThemeManager.Brush("GridAltRowBg")
                : ThemeManager.Brush("GridRowBg");

            if (FilteredQsos != null && !isLastQso)
            {
                // Filter active. A row from the ACTIVE log's copy-target (worked-before reference) is
                // light blue; a match from the active log itself is light green. Both theme-aware.
                bool foreign = _foreignFilterRows != null && (e.Row.Item is QSO qr) && _foreignFilterRows.Contains(qr);
                if (foreign)
                    e.Row.Background = isAlternate
                        ? ThemeManager.Brush("WorkedElsewhereAltBg")
                        : ThemeManager.Brush("WorkedElsewhereBg");
                else
                    e.Row.Background = isAlternate
                        ? ThemeManager.Brush("FilterRowAltBg")
                        : ThemeManager.Brush("FilterRowBg");
            }
            else
            {
                // Normal state (or pinned last-QSO row): themed row alternation.
                e.Row.Background = isAlternate
                    ? ThemeManager.Brush("GridAltRowBg")
                    : ThemeManager.Brush("GridRowBg");
            }
        }

        // Reference rows shown from the copy-target log (blue) are for information only — block editing.
        private void QSODataGrid_BeginningEdit(object sender, DataGridBeginningEditEventArgs e)
        {
            if (_foreignFilterRows != null && e.Row?.Item is QSO qr && _foreignFilterRows.Contains(qr))
                e.Cancel = true;
        }

        // The Paper QSL checkbox was ticked/unticked in the log grid. The two-way binding has already
        // updated the QSO; persist it to the database and tell the Statistics window (if open) so its
        // Paper QSL folder recomputes its confirmed countries live - no recalculate button needed.
        // Attached at the DataGrid level (CheckBox.Checked/Unchecked="PaperQsl_Changed" on QSODataGrid, in
        // the XAML), so this fires for the shared PaperQslTemplate's checkbox via routed-event bubbling -
        // that template has no handler of its own, since it is shared with the Log Workshop's grid too.
        // Bubbling means `sender` is the DataGrid the handler is registered on, NOT the checkbox that was
        // actually clicked - e.OriginalSource is the one that raised it.
        private void PaperQsl_Changed(object sender, RoutedEventArgs e)
        {
            if (!((e.OriginalSource as System.Windows.Controls.CheckBox)?.DataContext is QSO qso)) return;
            try
            {
                dal?.SetPaperQslConfirmed(qso.id, qso.PaperQslConfirmed);
                if (statisticsWindow != null && statisticsWindow.IsLoaded)
                    statisticsWindow.NotifyPaperQslChanged(qso.id, qso.PaperQslConfirmed);
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        private void UpdateConfirmationStripPosition()
        {
            // Both ends of the group on the screen, or no caption: with the group hidden (Choose Columns, or a
            // contest's own table) it would be left standing over whatever column took its place.
            var want = QSODataGrid.Columns.Count(c => c.Visibility == Visibility.Visible
                           && (c.SortMemberPath == "LotwStatusRank" || c.SortMemberPath == "CreditGranted")) == 2
                       ? Visibility.Visible : Visibility.Collapsed;
            if (ConfirmationStripLabel.Visibility != want) ConfirmationStripLabel.Visibility = want;
            if (want != Visibility.Visible) return;
            ConfirmationStripHelper.UpdatePosition(QSODataGrid, ConfirmationStripLabel, ref _confirmationStripLastRect,
                "LotwStatusRank", "CreditGranted");
        }

        private void UpdateSortArrows()
        {
            if (QSODataGrid == null)
                return;

            foreach (var col in QSODataGrid.Columns)
            {
                string baseHeader = GetBaseColumnHeader(col);
                if (string.IsNullOrEmpty(baseHeader))
                    continue;

                if (col.SortDirection == System.ComponentModel.ListSortDirection.Ascending)
                    col.Header = baseHeader + "  ▲";   // ▲
                else if (col.SortDirection == System.ComponentModel.ListSortDirection.Descending)
                    col.Header = baseHeader + "  ▼";   // ▼
                else
                    col.Header = baseHeader;
            }
        }

        // Returns the column header text without any sort-arrow suffix.
        private string GetBaseColumnHeader(DataGridColumn col)
        {
            string header = col.Header as string;
            if (string.IsNullOrEmpty(header))
                return header;

            int idx = header.IndexOfAny(new[] { '▲', '▼' });
            if (idx >= 0)
                header = header.Substring(0, idx).TrimEnd();
            return header;
        }
        
        // A FILE DROPPED ON THE LOG IS THE SAME IMPORT AS THE ONE IN THE MENU. It used to be a path
        // of its own: straight into the log that was open, with nothing asked - no choice of which log,
        // no merge or replace, no callsign. Where the file came from is not a reason to treat it
        // differently, so a drop now runs the whole flow, one file at a time.
        private async void QSODataGrid_Drop(object sender, DragEventArgs e)
        {
            if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;

            // Note that you can have more than one file.
            string[] files = (string[])e.Data.GetData(DataFormats.FileDrop);
            foreach (var file in files)
            {
                await ImportAdifFile(file);
                await ImportFinished();     // the next file's questions wait for this one
            }
        }

       
        
        private void QSODataGrid_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // NEVER LEFT TO THE TABLE. The table's own delete only took the row out of the list it was
            // showing: no Undo was offered, and with a callsign typed in - when that list is a filtered
            // copy - the QSO went from the screen and stayed in the log. So the key asks for the same
            // delete as the right-click menu.
            if (e.Key != Key.Delete || Keyboard.Modifiers != ModifierKeys.None) return;

            // Typing in a cell: Delete is for the letters there, not for the QSO.
            if (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase) return;

            e.Handled = true;
            DeleteSelectedQsos(QSODataGrid.SelectedItems.OfType<QSO>().ToList());
        }

        private void QSODataGrid_ColumnDisplayIndexChanged(object sender, DataGridColumnEventArgs e)
        {
            SaveLogColumnLayout();
        }

        // ── THE LOG TABLE'S COLUMN LAYOUT ─────────────────────────────────
        //
        // Captured and restored by GridColumnLayout, which the Log Workshop's table uses too - see there
        // for the format and for why it replaced the old one-setting-per-column scheme.

        // Set while the saved layout is being applied, so the DisplayIndex changes made here do not each
        // fire the handler and write a half-applied order back over the setting.
        private bool _applyingLogColumnLayout;

        // False until the saved layout has been put on the grid. WPF raises ColumnDisplayIndexChanged
        // while it is still assigning the XAML's own indexes at load, and saving then would write the
        // default arrangement straight over the one the operator arranged in the last session.
        private bool _logColumnLayoutApplied;

        private void SaveLogColumnLayout()
        {
            if (_applyingLogColumnLayout || !_logColumnLayoutApplied || QSODataGrid == null) return;
            try
            {
                // A contest's own table is on (ApplyContestLogTable): the regular layout stays as it was,
                // and a drag moves the column in the contest's order instead.
                if (_contestLogTableOn) { SaveContestLogTableOrder(); return; }
                Properties.Settings.Default.LogColumnLayout = GridColumnLayout.Capture(QSODataGrid);
                SettingsFlush.RequestSave();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ApplyLogColumnLayout()
        {
            if (QSODataGrid == null) return;
            try
            {
                _applyingLogColumnLayout = true;

                // Which columns show, first: a hidden column is not given its saved width.
                LogTableColumns.Apply(QSODataGrid, Properties.Settings.Default.LogColumnsChosen);

                // Nothing saved by this scheme yet - so this is either a new installation or the first run
                // after upgrading from the per-column settings. Seed from those, so an operator who has
                // already arranged their table does not find it rearranged by the upgrade.
                string layout = (Properties.Settings.Default.LogColumnLayout ?? string.Empty).Trim();
                if (layout.Length == 0)
                {
                    ApplyLegacyLogColumnLayout();
                    return;
                }

                GridColumnLayout.Apply(QSODataGrid, layout);

                // THE RST COLUMNS FIT THEIR 599 (2026-12-03): their heads are now "RST" over R / S, two short
                // lines, and a width saved from the old one-line "RST-R" would keep them as wide as before.
                // The same for Date, now shown with a two-digit year (QsoShortDateDisplayConverter), and for
                // Frequency, its head now "Frequency" over "MHz".
                foreach (var col in QSODataGrid.Columns)
                {
                    string head = GridColumnLayout.BaseHeader(col);
                    if (head == "RST-R" || head == "RST-S" || head == "Date" || head == "Frequency") col.Width = DataGridLength.Auto;
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            finally
            {
                _applyingLogColumnLayout = false;
                _logColumnLayoutApplied = true;   // from here on, a drag or a resize is the operator's
            }
        }

        // The layout as the pre-8.8.7 settings held it: a position for thirteen of the columns and a width
        // for three. Read once, on the first run after the upgrade, and then written back out in the new
        // form - after which these settings are never read again.
        private void ApplyLegacyLogColumnLayout()
        {
            var saved = new List<KeyValuePair<string, int>>
            {
                new KeyValuePair<string, int>("Date", Properties.Settings.Default.Date_index),
                new KeyValuePair<string, int>("Time", Properties.Settings.Default.Time_index),
                new KeyValuePair<string, int>("Callsign", Properties.Settings.Default.Callsign_index),
                new KeyValuePair<string, int>("Name", Properties.Settings.Default.Name_index),
                new KeyValuePair<string, int>("Country", Properties.Settings.Default.Country_index),
                new KeyValuePair<string, int>("Frequency", Properties.Settings.Default.Frequency_index),
                new KeyValuePair<string, int>("Band", Properties.Settings.Default.Band_index),
                new KeyValuePair<string, int>("RST-R", Properties.Settings.Default.RSTrcvd_index),
                new KeyValuePair<string, int>("RST-S", Properties.Settings.Default.RSTsent_index),
                new KeyValuePair<string, int>("Mode", Properties.Settings.Default.Mode_index),
                new KeyValuePair<string, int>("Exchange", Properties.Settings.Default.Exchange_index),
                new KeyValuePair<string, int>("Comment", Properties.Settings.Default.Comment_index),
                new KeyValuePair<string, int>("LoTW", Properties.Settings.Default.Lotw_index),
            };

            foreach (var col in QSODataGrid.Columns)
            {
                string header = GetBaseColumnHeader(col);
                var pos = saved.FirstOrDefault(p => p.Key == header);
                // A column with no saved position keeps the place the XAML gave it. -1 means "never
                // saved" for a known column and is left alone for the same reason.
                if (pos.Key == null) continue;
                if (pos.Value < 0 || pos.Value >= QSODataGrid.Columns.Count) continue;
                col.DisplayIndex = pos.Value;
            }

            // Only LoTW's position was remembered out of the five confirmation columns, so the other four
            // are still where the XAML put them. Pull the block back together around LoTW, or the group
            // arrives split - see ConfirmationColumnGroup.
            ConfirmationColumnGroup.Normalize(QSODataGrid);

            ApplyLegacyWidth("Callsign", Properties.Settings.Default.ColWidthCallsign);
            ApplyLegacyWidth("Name", Properties.Settings.Default.ColWidthName);
            ApplyLegacyWidth("Country", Properties.Settings.Default.ColWidthCountry);
        }

        private void ApplyLegacyWidth(string header, double width)
        {
            if (width <= 0 || double.IsNaN(width)) return;
            var col = QSODataGrid.Columns.FirstOrDefault(c =>
                string.Equals(GetBaseColumnHeader(c), header, StringComparison.Ordinal));
            if (col != null) col.Width = new DataGridLength(width);
        }

        private void QSODataGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Enter edit mode on a double-click. Handling it here (Preview, which tunnels from the
            // window before focus logic can swallow the first click) makes it work on the FIRST
            // double-click even when focus was elsewhere or the grid was just rebound after F1/Add.
            if (e.ClickCount != 2) return;

            var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
            if (row == null) return; // not on a data row (header / empty area)

            QSO qso = row.Item as QSO;
            if (qso == null) return;

            QSODataGrid.SelectedItem = qso;
            e.Handled = true;
            EditQsoInTheForm(qso);
        }
    }
}
