using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HolyLogger.Contests;

namespace HolyLogger
{
    // THE LOG TABLE FOR ONE CONTEST (his design, 2026-12-03) - see Contests.ContestLogTable.
    //
    // Two tables, one above the other, each in a frame the same size:
    //   - on top, the log table EXACTLY as his main window shows it (his correction, 2026-12-03): every
    //     column in his order and at his widths, the same height, the same QSOs, a scroll bar when it is
    //     wider than the window - with a tick ABOVE each column: show it in this contest or not;
    //   - below, only the ticked columns, in this contest's order. He drags them there into place.
    // Both are built from the main window's own columns (their cell templates and header looks).
    // OK hands back the lower table's columns, left to right (Result); Cancel hands back nothing.
    public class ContestLogTableWindow : Window
    {
        private const int SampleRows = 40;
        private const double TickRowHeight = 24;

        private readonly DataGrid _source;
        private readonly DataGrid _top;
        private readonly DataGrid _bottom;
        private readonly Dictionary<string, CheckBox> _ticks = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        private readonly Canvas _tickRow = new Canvas { Height = TickRowHeight, ClipToBounds = true };
        private double _tableHeight = 220;
        private bool _building;
        private readonly bool _contestOn;
        private readonly HashSet<string> _regular;   // what his regular table shows - see LogTableColumns

        public List<string> Result { get; private set; }

        // chosen: this contest's columns left to right, or null for the regular table (the columns he shows
        // there). contestOn: the main window is showing a contest's own table now, not the regular one.
        public ContestLogTableWindow(Contest contest, DataGrid source, IEnumerable sampleRows, IList<string> chosen,
                                     bool contestOn = false)
        {
            _contestOn = contestOn;
            _regular = LogTableColumns.Main.Parse(Properties.Settings.Default.LogColumnsChosen);
            _source = source;
            var rows = (sampleRows ?? new object[0]).Cast<object>().Take(SampleRows).ToList();

            Title = "Log Table";
            // As wide as the main window's table (WindowBounds keeps the width he gives it after that).
            Width = source != null && source.ActualWidth > 300 ? source.ActualWidth + 70 : 1300;
            if (source != null && source.ActualHeight > 120) _tableHeight = source.ActualHeight;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock
            {
                Text = "Log Table — " + (contest?.Name ?? contest?.CabrilloName ?? "this contest"),
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeManager.Brush("AccentBrush")
            });
            root.Children.Add(new TextBlock
            {
                Text = "Tick the columns to show in this contest's log. Drag them in the lower table to where you want them.",
                FontSize = 16,
                Foreground = ThemeManager.Brush("MutedTextBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 8)
            });

            var all = SourceColumns(chosen);
            var regular = all.Where(c => LogTableColumns.Main.IsShown(c.Column, _regular)).Select(c => c.Key).ToList();
            var shown = chosen == null
                ? regular
                : chosen.Where(k => all.Any(c => c.Key == k)).Distinct().ToList();
            if (shown.Count == 0) shown = regular;

            _building = true;
            _top = NewTable(rows, reorder: false);
            foreach (var c in all) _top.Columns.Add(TopColumn(c.Key, c.Column, c.Width, shown.Contains(c.Key)));
            _bottom = NewTable(rows, reorder: true);
            foreach (var key in shown) { var c = all.First(x => x.Key == key); _bottom.Columns.Add(Clone(c.Column, key, c.Width)); }
            ConfirmationColumnGroup.Attach(_bottom);
            // Pulled together only once the table is drawn: before that the columns have no places yet, and
            // the block was put at the far left (his screen, 2026-12-03).
            _bottom.Loaded += (s, e) => ConfirmationColumnGroup.Normalize(_bottom);
            _building = false;

            var topBox = new StackPanel();
            topBox.Children.Add(_tickRow);
            topBox.Children.Add(_top);
            _top.LayoutUpdated += (s, e) => PlaceTicks();
            root.Children.Add(Framed("Your log table - tick the columns this contest shows", topBox));
            root.Children.Add(Framed("This contest's log table", _bottom));

            var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            var standard = new Button { Content = "Standard", MinWidth = 110, Height = 34, FontSize = 16,
                                        ToolTip = "The same columns as in your log table" };
            standard.Click += (s, e) => BackToStandard(all);
            DockPanel.SetDock(standard, Dock.Left);
            var ok = new Button { Content = "OK", MinWidth = 120, Height = 34, FontSize = 16, FontWeight = FontWeights.Bold, IsDefault = true };
            ok.Click += (s, e) =>
            {
                Result = _bottom.Columns.OrderBy(c => c.DisplayIndex).Select(KeyOf).ToList();
                DialogResult = true;
            };
            var cancel = new Button { Content = "Cancel", MinWidth = 90, Height = 34, FontSize = 16, IsCancel = true, Margin = new Thickness(0, 0, 10, 0) };
            DockPanel.SetDock(ok, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            buttons.Children.Add(standard);
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);

            Content = root;
            WindowBounds.Attach(this, "ContestLogTable");
        }

        // The main table's columns as he has them in a regular log: his order, his widths, without the hidden
        // Id column. With a contest's own table on (some columns hidden), the regular arrangement is the one
        // saved in LogColumnLayout, which the main window keeps untouched while a contest's table is on.
        //
        // The fields that are not normally columns (LogTableColumns.IsExtra) are here only when he shows them in
        // his regular table or this contest already has them: all of them would make the table twice as wide.
        private List<(string Key, DataGridColumn Column, double Width)> SourceColumns(IList<string> chosen)
        {
            var list = new List<(string, DataGridColumn, double)>();
            if (_source == null) return list;
            var cols = _source.Columns.Where(c => c is DataGridTemplateColumn).ToList();
            bool contestOn = _contestOn;

            var saved = new Dictionary<string, (int Index, double Width)>(StringComparer.Ordinal);
            if (contestOn)
            {
                int i = 0;
                foreach (string part in (Properties.Settings.Default.LogColumnLayout ?? string.Empty).Split('|'))
                {
                    int eq = part.LastIndexOf('=');
                    if (eq <= 0) continue;
                    double.TryParse(part.Substring(eq + 1), System.Globalization.NumberStyles.Float,
                                    System.Globalization.CultureInfo.InvariantCulture, out double w);
                    saved[part.Substring(0, eq)] = (i++, w);
                }
            }

            foreach (var col in cols.OrderBy(c => contestOn && saved.TryGetValue(GridColumnLayout.BaseHeader(c) ?? "", out var p)
                                                   ? p.Index : (contestOn ? 1000 + c.DisplayIndex : c.DisplayIndex)))
            {
                string key = GridColumnLayout.BaseHeader(col);
                if (string.IsNullOrWhiteSpace(key) || key == "Id") continue;
                if (LogTableColumns.Main.IsExtra(key) && !_regular.Contains(key) && (chosen == null || !chosen.Contains(key))) continue;
                double width = col.Visibility == Visibility.Visible ? col.ActualWidth : 0;
                if (contestOn && saved.TryGetValue(key, out var p2) && p2.Width > 0) width = p2.Width;
                list.Add((key, col, width));
            }
            return list;
        }

        // Each tick sits over the middle of its column, and follows it as the table scrolls sideways.
        private void PlaceTicks()
        {
            try
            {
                var heads = new List<System.Windows.Controls.Primitives.DataGridColumnHeader>();
                FindHeaders(_top, heads);
                foreach (var h in heads)
                {
                    if (h.Column == null || !(h.Column.Header is string)) continue;
                    if (!_ticks.TryGetValue(GridColumnLayout.BaseHeader(h.Column), out CheckBox tick)) continue;
                    double x = h.TranslatePoint(new Point(h.ActualWidth / 2, 0), _tickRow).X - 8;
                    if (Math.Abs(Canvas.GetLeft(tick) - x) > 0.5) Canvas.SetLeft(tick, x);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void FindHeaders(DependencyObject d, List<System.Windows.Controls.Primitives.DataGridColumnHeader> into)
        {
            if (d is System.Windows.Controls.Primitives.DataGridColumnHeader h) { into.Add(h); return; }
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
                FindHeaders(System.Windows.Media.VisualTreeHelper.GetChild(d, i), into);
        }

        private static string KeyOf(DataGridColumn col)
        {
            return col.Header as string ?? GridColumnLayout.BaseHeader(col);
        }

        private DataGrid NewTable(List<object> rows, bool reorder)
        {
            var rowStyle = new Style(typeof(DataGridRow));
            rowStyle.Setters.Add(new Setter(IsHitTestVisibleProperty, false));   // a picture of the table, not the table
            var grid = new DataGrid
            {
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserResizeColumns = false,
                CanUserSortColumns = false,
                CanUserReorderColumns = reorder,
                CanUserResizeRows = false,
                HeadersVisibility = _source != null ? _source.HeadersVisibility : DataGridHeadersVisibility.Column,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,   // as the main table: there when needed
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Height = _tableHeight,
                RowStyle = rowStyle,
                ItemsSource = rows
            };
            if (_source != null)
            {
                grid.FontSize = _source.FontSize;
                grid.AlternationCount = _source.AlternationCount;
                grid.Background = _source.Background;
                grid.Foreground = _source.Foreground;
                grid.RowBackground = _source.RowBackground;
                grid.AlternatingRowBackground = _source.AlternatingRowBackground;
                grid.BorderBrush = _source.BorderBrush;
                grid.BorderThickness = _source.BorderThickness;
                grid.VerticalGridLinesBrush = _source.VerticalGridLinesBrush;
                grid.HorizontalGridLinesBrush = _source.HorizontalGridLinesBrush;
                grid.ColumnHeaderStyle = _source.ColumnHeaderStyle;
                grid.RowHeaderStyle = _source.RowHeaderStyle;
                grid.RowHeaderWidth = _source.RowHeaderWidth;
            }
            // Frequency and Band draw their cells on the row's own plain colour, which the main window hands
            // them in the row's Tag (QSODataGrid_LoadingRow) - the same here.
            grid.LoadingRow += (s, e) =>
                e.Row.Tag = e.Row.GetIndex() % 2 == 0 ? grid.RowBackground : grid.AlternatingRowBackground;
            // With no QSOs in the log the table still scrolls sideways to its far columns (his screen, 2026-12-03).
            EmptyGridScroll.Attach(grid);
            if (_source == null) FillerHeader.Hide(grid);   // the main table's header style already leaves it plain
            return grid;
        }

        // A column as the main table draws it: its cells, and its header's own look.
        // header: what the column's head says (the top table shows his own, sort arrow and all).
        private static DataGridColumn Clone(DataGridColumn src, string key, double width, object header = null)
        {
            var t = (DataGridTemplateColumn)src;
            var col = new DataGridTemplateColumn
            {
                Header = header ?? key,
                CellTemplate = t.CellTemplate,
                CellStyle = t.CellStyle,
                SortMemberPath = t.SortMemberPath,   // the confirmation block is found by it
                MinWidth = t.MinWidth,
                Width = width > 0 ? new DataGridLength(width) : DataGridLength.Auto,
                IsReadOnly = true,
                CanUserResize = false
            };
            // Only where the column has its own: a null set here hides the table's header colour.
            if (t.HeaderTemplate != null) col.HeaderTemplate = t.HeaderTemplate;
            if (t.HeaderStyle != null) col.HeaderStyle = t.HeaderStyle;
            return col;
        }

        // The top table's column: exactly the main table's, and its tick in the row above the table.
        private DataGridColumn TopColumn(string key, DataGridColumn src, double width, bool on)
        {
            var col = Clone(src, key, width, src.Header is string ? src.Header : key);
            var tick = new CheckBox
            {
                IsChecked = on,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0),
                ToolTip = "Show " + key + " in this contest's log"
            };
            Canvas.SetLeft(tick, -100);   // placed over its column once the table is drawn (PlaceTicks)
            tick.Checked += (s, e) => TickChanged(key, src, true);
            tick.Unchecked += (s, e) => TickChanged(key, src, false);
            _ticks[key] = tick;
            _tickRow.Children.Add(tick);
            return col;
        }

        // Ticked: the column joins the lower table at its right end, to be dragged from there. Unticked: it
        // leaves it. The last column cannot go - a table with no columns is no table.
        private void TickChanged(string key, DataGridColumn src, bool on)
        {
            if (_building) return;
            var there = _bottom.Columns.FirstOrDefault(c => KeyOf(c) == key);
            if (on)
            {
                if (there != null) return;
                _bottom.Columns.Add(Clone(src, key, TopWidth(key)));
                ConfirmationColumnGroup.Normalize(_bottom);
                ShowLastColumn();
            }
            else if (there != null)
            {
                if (_bottom.Columns.Count == 1)
                {
                    _building = true;
                    _ticks[key].IsChecked = true;
                    _building = false;
                    return;
                }
                _bottom.Columns.Remove(there);
            }
        }

        private void ShowLastColumn()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var scroller = FindScroller(_bottom);
                if (scroller != null) scroller.ScrollToRightEnd();
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private static ScrollViewer FindScroller(DependencyObject d)
        {
            if (d == null) return null;
            if (d is ScrollViewer sv) return sv;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var found = FindScroller(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
                if (found != null) return found;
            }
            return null;
        }

        private double TopWidth(string key)
        {
            var col = _top.Columns.FirstOrDefault(c => GridColumnLayout.BaseHeader(c) == key);
            return col != null && col.Width.IsAbsolute ? col.Width.Value : 0;
        }

        private void BackToStandard(List<(string Key, DataGridColumn Column, double Width)> all)
        {
            _building = true;
            foreach (var c in all) _ticks[c.Key].IsChecked = LogTableColumns.Main.IsShown(c.Column, _regular);
            _bottom.Columns.Clear();
            foreach (var c in all.Where(c => LogTableColumns.Main.IsShown(c.Column, _regular))) _bottom.Columns.Add(Clone(c.Column, c.Key, c.Width));
            _building = false;
        }

        private static FrameworkElement Framed(string caption, UIElement inside)
        {
            var frame = CwMacroEditorWindow.SetFrame(caption, inside);
            frame.Margin = new Thickness(0, 4, 0, 6);
            return frame;
        }
    }
}
