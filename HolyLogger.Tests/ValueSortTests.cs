using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Data;
using HolyParser;

namespace HolyLogger.Tests
{
    // A COLUMN SORTS BY WHAT ITS CELLS MEAN (ValueSort.cs).
    public static class ValueSortTests
    {
        static string Sorted(string path, bool up, params string[] values)
        {
            var rows = values.Select(v => new Dictionary<string, string> { ["X"] = v }).ToList();
            rows.Sort((a, b) => new ValueSort.ValueComparer("[X]", up).Compare(a, b));
            return string.Join(" ", rows.Select(r => r["X"]));
        }

        [Test] public static void Bands_numbers_and_dates_are_not_letters()
        {
            Check.Equal("160M 80M 40M 20M 10M 6M 2M 70CM 3CM", Sorted("X", true, "10M", "3CM", "160M", "2M", "20M", "70CM", "80M", "6M", "40M"));
            Check.Equal("-20 -9 +3 59 599", Sorted("X", true, "599", "-9", "59", "+3", "-20"));
            Check.Equal("2 10 100 E14TA K07YZ", Sorted("X", true, "K07YZ", "100", "2", "E14TA", "10"));
            Check.Equal("31 Dec 2025,01 Feb 2026", string.Join(",", new[] { "01 Feb 2026", "31 Dec 2025" }.OrderBy(x => ValueSort.NumberOf(x))));
        }

        [Test] public static void Empty_cells_are_last_in_both_directions()
        {
            Check.Equal("7 14 ", Sorted("X", true, "", "14", "7"));
            Check.Equal("14 7 ", Sorted("X", false, "", "7", "14"));
        }

        // A QSO logged while the table is sorted goes to its place and is not lost.
        [Test] public static void A_new_QSO_joins_a_sorted_table()
        {
            var qsos = new System.Collections.ObjectModel.ObservableCollection<QSO>
            { new QSO { DXCall = "A", Freq = "14.2" }, new QSO { DXCall = "B", Freq = "7.1" }, new QSO { DXCall = "C", Freq = "" } };
            var view = (ListCollectionView)CollectionViewSource.GetDefaultView(qsos);
            view.CustomSort = new ValueSort.ValueComparer("Freq", true);
            Check.Equal("BAC", string.Concat(view.Cast<QSO>().Select(q => q.DXCall)));
            qsos.Insert(0, new QSO { DXCall = "D", Freq = "10.1" });
            Check.Equal("BDAC", string.Concat(view.Cast<QSO>().Select(q => q.DXCall)));
            foreach (string f in new[] { "1084.48", "14300", "1296.1" }) qsos.Add(new QSO { DXCall = "<" + f + ">", Freq = f });
            Check.Equal("BDA<14300><1084.48><1296.1>C", string.Concat(view.Cast<QSO>().Select(q => q.DXCall)), "kHz, a frequency on no band, 23 cm");
            for (int i = 0; i < 3; i++) qsos.RemoveAt(4);
            qsos.RemoveAt(0);
            Check.Equal("BAC", string.Concat(view.Cast<QSO>().Select(q => q.DXCall)));
        }

        // No column of the main log is shut out of sorting any more.
        [Test] public static void Every_column_of_the_main_log_sorts()
        {
            string xaml = System.IO.File.ReadAllText(System.IO.Path.Combine(System.Environment.GetEnvironmentVariable("HOLY_SRC"), "MainWindow.xaml"));
            int from = xaml.IndexOf("x:Name=\"QSODataGrid\""), to = xaml.IndexOf("</DataGrid>", from);
            Check.False(xaml.Substring(from, to - from).Contains("CanUserSort=\"False\""), "a column that does not sort");
        }
    }
}
