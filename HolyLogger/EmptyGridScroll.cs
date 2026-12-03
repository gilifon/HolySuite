using System;
using System.Collections.Specialized;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HolyLogger
{
    // A SIDEWAYS SCROLL BAR ON AN EMPTY LOG TABLE (his question, 2026-12-03: a new contest log had none until
    // the first QSO). WPF's DataGrid measures how far it can scroll from its ROWS only - the header row is
    // outside what scrolls - so with no rows there is nothing to scroll, however many columns run off the
    // right edge, and they cannot be reached. Measured: 10 columns of 150 in a 600 window, extent 0 with no
    // rows, 1506 with one.
    //
    // While the table is empty it scrolls by pixels (CanContentScroll off - nothing to virtualize anyway)
    // and the rows' presenter is made as wide as the columns, which gives the scroll bar its width; the
    // header row follows the offset as usual. The first row puts the grid back exactly as it was.
    internal static class EmptyGridScroll
    {
        public static void Attach(DataGrid grid)
        {
            if (grid == null) return;
            ItemsPresenter rows = null;
            Action update = () =>
            {
                try
                {
                    if (rows == null)
                    {
                        var presenter = Find<DataGridRowsPresenter>(grid);
                        rows = presenter == null ? null : VisualTreeHelper.GetParent(presenter) as ItemsPresenter;
                        if (rows == null) return;
                    }
                    if (grid.Items.Count == 0)
                    {
                        double width = grid.Columns.Where(c => c.Visibility == Visibility.Visible).Sum(c => c.ActualWidth);
                        if ((grid.HeadersVisibility & DataGridHeadersVisibility.Row) != 0) width += grid.RowHeaderActualWidth;
                        if (!(grid.ReadLocalValue(ScrollViewer.CanContentScrollProperty) is bool b) || b)
                            grid.SetValue(ScrollViewer.CanContentScrollProperty, false);
                        if (Math.Abs(rows.MinWidth - width) > 0.5) rows.MinWidth = width;
                    }
                    else if (rows.MinWidth != 0 || grid.ReadLocalValue(ScrollViewer.CanContentScrollProperty) != DependencyProperty.UnsetValue)
                    {
                        rows.MinWidth = 0;
                        grid.ClearValue(ScrollViewer.CanContentScrollProperty);
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };

            grid.Loaded += (s, e) => update();
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (s, e) => update();
            // Column widths settle during layout (and a divider can be dragged): followed while it is empty.
            grid.LayoutUpdated += (s, e) => { if (grid.Items.Count == 0 || (rows != null && rows.MinWidth != 0)) update(); };
        }

        private static T Find<T>(DependencyObject d) where T : DependencyObject
        {
            if (d == null) return null;
            if (d is T t) return t;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var found = Find<T>(VisualTreeHelper.GetChild(d, i));
                if (found != null) return found;
            }
            return null;
        }
    }

    // NO EMPTY COLUMN AFTER THE LAST ONE (his screen, 2026-12-03). Right of the last column WPF draws a
    // "filler" header to the edge of the table, and it wears the table's header style - the tan bar with
    // its edge line - so it read as one more, empty, column. The filler is the only header with no column:
    // it is now left plain.
    internal static class FillerHeader
    {
        public static void Hide(DataGrid grid)
        {
            if (grid == null) return;
            var style = new Style(typeof(DataGridColumnHeader), grid.ColumnHeaderStyle);
            var filler = new DataTrigger
            {
                Binding = new System.Windows.Data.Binding("Column") { RelativeSource = System.Windows.Data.RelativeSource.Self },
                Value = null
            };
            filler.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            filler.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Triggers.Add(filler);
            grid.ColumnHeaderStyle = style;
        }
    }
}
