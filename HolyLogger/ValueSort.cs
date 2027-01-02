using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Controls;
using System.Windows.Data;
using HolyParser;

namespace HolyLogger
{
    // A COLUMN SORTS BY WHAT ITS CELLS MEAN, not letter by letter (4X1ZQ's wish, 2027-01-01: sort every table
    // by a click on any column). The DataGrid's own sort reads "14.2" before "7.1", and the bands as 10M, 160M,
    // 20M. Here: the bands from 160M up in frequency, numbers as numbers (reports, exchanges, country numbers),
    // dates as dates, and then the texts. Empty cells are at the bottom in both directions.
    // Callsigns, names and modes are real texts and keep the DataGrid's own sort. Date and Time: DateTimeSort.
    public static class ValueSort
    {
        // paths: the SortMemberPath of each column to sort this way ("Band", "[BAND]").
        public static void Attach(DataGrid grid, params string[] paths)
        {
            if (grid != null) grid.Sorting += (s, e) => Sort(grid, e, paths);
        }

        public static void Sort(DataGrid grid, DataGridSortingEventArgs e, params string[] paths)
        {
            string path = e.Column.SortMemberPath;
            if (e.Handled || string.IsNullOrEmpty(path) || !paths.Contains(path)) return;
            var view = CollectionViewSource.GetDefaultView(grid.ItemsSource) as ListCollectionView;
            if (view == null) return;

            ListSortDirection direction = e.Column.SortDirection == ListSortDirection.Ascending
                ? ListSortDirection.Descending
                : ListSortDirection.Ascending;
            foreach (var column in grid.Columns) column.SortDirection = null;   // one arrow only
            e.Column.SortDirection = direction;
            view.CustomSort = new ValueComparer(path, direction == ListSortDirection.Ascending);
            e.Handled = true;
        }

        private static readonly Regex BandText = new Regex(@"^(\d+(?:\.\d+)?)\s*(MM|CM|M)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex NumberText = new Regex(@"^[+-]?\d+(\.\d+)?$", RegexOptions.Compiled);

        // The number a text stands for, or null for a real text.
        internal static double? NumberOf(string text)
        {
            string t = (text ?? string.Empty).Trim();
            Match band = BandText.Match(t);
            if (band.Success)
            {
                string unit = band.Groups[2].Value.ToUpperInvariant();
                return -Number(band.Groups[1].Value) * (unit == "MM" ? 0.001 : unit == "CM" ? 0.01 : 1);   // the longest wave first
            }
            if (NumberText.IsMatch(t)) return Number(t);
            string moment = DateTimeSort.MomentKey(t, null);
            return moment == null ? (double?)null : Number(moment);
        }

        private static double Number(string t) => double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture);

        internal sealed class ValueComparer : IComparer
        {
            private sealed class Value { public string Text; public double? Number; }

            private readonly string _path;
            private readonly int _sign;
            private readonly RowValueReader _read = new RowValueReader();
            private readonly Dictionary<object, Value> _keys = new Dictionary<object, Value>();

            public ValueComparer(string path, bool ascending) { _path = path; _sign = ascending ? 1 : -1; }

            public int Compare(object x, object y)
            {
                Value a = Key(x), b = Key(y);
                if (a.Text.Length == 0 || b.Text.Length == 0) return (a.Text.Length == 0).CompareTo(b.Text.Length == 0);
                if (a.Number != null && b.Number != null) return _sign * a.Number.Value.CompareTo(b.Number.Value);
                if (a.Number != null || b.Number != null) return _sign * (a.Number != null ? -1 : 1);
                return _sign * string.Compare(a.Text, b.Text, StringComparison.OrdinalIgnoreCase);
            }

            // Read once per sort; a row added later has its value read when it is first compared.
            private Value Key(object item)
            {
                if (item == null) return new Value { Text = string.Empty };
                if (_keys.TryGetValue(item, out Value k)) return k;
                string text = (_read.Read(item, _path) ?? string.Empty).Trim();
                // A QSO's frequency may be kept in kHz (14200): read as MHz when that is on a band. A number that
                // is on no band either way (1084.48) stays as it is shown.
                if (_path == "Freq")
                {
                    string mhz = HolyLogParser.NormalizeFreqToMhz(text);
                    if (mhz != null && !string.IsNullOrEmpty(HolyLogParser.convertFreqToBand(mhz))) text = mhz;
                }
                return _keys[item] = new Value { Text = text, Number = NumberOf(text) };
            }
        }
    }
}
