using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Data;

namespace HolyLogger
{
    // Date and Time sort TOGETHER, by the real moment of the QSO.
    //
    // A table that shows the date and the time in two columns used to sort them one at a time:
    // clicking Time put every 00:01 first whatever its day, and clicking Date compared the shown
    // text "dd-MM-yyyy" letter by letter, so 01-05-2024 came before 31-01-2020. Here a click on
    // either column orders the rows by date THEN time, the date read as a real date whatever way
    // the cell spells it. Rows whose date cannot be read go to the bottom in both directions.
    //
    // Used by every table with separate Date and Time columns: the main log, Log Workshop, both
    // Duplicates lists, Log Fixer, LoTW Restore, Paper Cards and the Statistics QSO list.
    public static class DateTimeSort
    {
        // datePath / timePath are the columns' SortMemberPath: a property name ("Date") or a
        // dictionary key in brackets ("[QSO_DATE]").
        public static void Attach(DataGrid grid, string datePath, string timePath)
        {
            if (grid == null || string.IsNullOrEmpty(datePath)) return;

            grid.Sorting += (s, e) =>
            {
                string path = e.Column.SortMemberPath;
                if (!Same(path, datePath) && !Same(path, timePath)) return;

                var view = CollectionViewSource.GetDefaultView(grid.ItemsSource) as ListCollectionView;
                if (view == null) return;

                // First click: newest first (what an operator looks for); then it flips.
                ListSortDirection direction = e.Column.SortDirection == ListSortDirection.Descending
                    ? ListSortDirection.Ascending
                    : ListSortDirection.Descending;

                // Both the Date and the Time column show the arrow, pointing the same way, so the
                // operator sees the two sort as one (his wish, 2026-12-17). Any other column gets
                // a single arrow from the DataGrid's own sort, which clears these two.
                foreach (var col in grid.Columns)
                    col.SortDirection = Same(col.SortMemberPath, datePath) || Same(col.SortMemberPath, timePath)
                        ? direction
                        : (ListSortDirection?)null;
                view.CustomSort = new MomentComparer(datePath, timePath, direction == ListSortDirection.Ascending);
                e.Handled = true;
            };
        }

        private static bool Same(string a, string b) =>
            !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // "yyyyMMddHHmmss", or null when the date cannot be read.
        public static string MomentKey(string date, string time)
        {
            string d = (date ?? string.Empty).Trim();
            if (d.Length == 0) return null;
            if (!DateTime.TryParseExact(d, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return null;

            string digits = new string((time ?? string.Empty).Where(char.IsDigit).ToArray());
            if (digits.Length == 3 || digits.Length == 5) digits = "0" + digits;   // 932 = 09:32
            if (digits.Length > 6) digits = digits.Substring(0, 6);
            digits = digits.PadRight(6, '0');
            return dt.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + digits;
        }

        private static readonly string[] DateFormats =
        {
            "yyyyMMdd", "yyyy-MM-dd", "yyyy/MM/dd",
            "dd-MM-yyyy", "dd/MM/yyyy", "dd.MM.yyyy",
            "d-M-yyyy", "d/M/yyyy", "d.M.yyyy",
            "dd-MM-yy", "dd/MM/yy", "dd.MM.yy", "dd MMM yyyy"
        };

        private sealed class MomentComparer : IComparer
        {
            private readonly string _datePath, _timePath;
            private readonly int _sign;
            private readonly Dictionary<object, string> _keys = new Dictionary<object, string>();
            private readonly RowValueReader _read = new RowValueReader();

            public MomentComparer(string datePath, string timePath, bool ascending)
            {
                _datePath = datePath;
                _timePath = timePath;
                _sign = ascending ? 1 : -1;
            }

            public int Compare(object x, object y)
            {
                string a = Key(x), b = Key(y);
                if (a == null && b == null) return 0;
                if (a == null) return 1;    // unreadable dates always at the bottom
                if (b == null) return -1;
                return _sign * string.CompareOrdinal(a, b);
            }

            // Keys are read once per sort; the comparer is thrown away at the next click, and a
            // row added later simply has its key read when it is first compared.
            private string Key(object item)
            {
                if (item == null) return null;
                if (_keys.TryGetValue(item, out string k)) return k;
                k = MomentKey(_read.Read(item, _datePath), _read.Read(item, _timePath));
                _keys[item] = k;
                return k;
            }
        }
    }

    // What a row has under a path: a property ("Band") or a dictionary key in brackets ("[BAND]").
    internal sealed class RowValueReader
    {
        private readonly Dictionary<string, PropertyInfo> _props = new Dictionary<string, PropertyInfo>();

        public string Read(object item, string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (path.StartsWith("[") && path.EndsWith("]"))
            {
                string field = path.Substring(1, path.Length - 2);
                if (item is IDictionary<string, string> dict)
                    return dict.TryGetValue(field, out string v) ? v : null;
                if (item is IDictionary map)
                    return map.Contains(field) ? map[field]?.ToString() : null;
                return null;
            }
            // Property lookup per (type, path); a row type without it gives null.
            Type t = item.GetType();
            string cacheKey = t.FullName + "|" + path;
            if (!_props.TryGetValue(cacheKey, out PropertyInfo p))
            {
                p = t.GetProperty(path, BindingFlags.Public | BindingFlags.Instance);
                _props[cacheKey] = p;
            }
            return p?.GetValue(item)?.ToString();
        }
    }
}
