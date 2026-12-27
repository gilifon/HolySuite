using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace HolyLogger.Tests
{
    // Choose Columns (LogTableColumns): what is kept, what can never be hidden, and that every tick stands
    // for something real - a column of the log table, or a field of a QSO.
    public static class LogTableColumnsTests
    {
        private static LogTableColumns.Choice[] All()
        {
            return LogTableColumns.Main.Groups.SelectMany(g => g.Choices).ToArray();
        }

        [Test] public static void Nothing_saved_is_the_normal_table()
        {
            var shown = LogTableColumns.Main.Parse("");
            Check.True(All().All(c => shown.Contains(c.Key) == !c.Extra), "old columns shown, new ones hidden");
            Check.Equal("", LogTableColumns.Main.ToValue(shown), "and nothing to save");
        }

        [Test] public static void The_choice_comes_back()
        {
            var shown = LogTableColumns.Main.Parse("");
            shown.Remove("Km"); shown.Add("State"); shown.Remove(LogTableColumns.Confirmations);
            var back = LogTableColumns.Main.Parse(LogTableColumns.Main.ToValue(shown));
            Check.True(back.SetEquals(shown), "the same columns");
        }

        [Test] public static void Date_time_and_callsign_cannot_be_hidden()
        {
            var shown = LogTableColumns.Main.Parse("-Date|-Time|-Callsign|-Nonsense|+|");
            Check.True(shown.Contains("Date") && shown.Contains("Time") && shown.Contains("Callsign"), "all three stay");
        }

        [Test] public static void Every_tick_is_a_real_column_or_field()
        {
            string xaml = File.ReadAllText(Path.Combine(Environment.GetEnvironmentVariable("HOLY_SRC"), "MainWindow.xaml"));
            string grid = xaml.Substring(xaml.IndexOf("x:Name=\"QSODataGrid\"", StringComparison.Ordinal));
            grid = grid.Substring(0, grid.IndexOf("</DataGrid.Columns>", StringComparison.Ordinal));
            var heads = Regex.Matches(grid, "<DataGrid\\w+Column [^>]*?Header=\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Check.True(heads.Count > 20, "found the table's columns");

            foreach (var c in All().Where(c => c.Extra))
            {
                Check.True(typeof(HolyParser.QSO).GetProperty(c.Path) != null, "a QSO has " + c.Path);
                Check.True(!heads.Contains(c.Key), c.Key + " is not already a column");
            }
            var group = new[] { "LoTW", "QRZ", "eQSL", "Club", "Paper", "Grant" };
            foreach (var c in All().Where(c => !c.Extra && c.Key != LogTableColumns.Confirmations))
                Check.True(heads.Contains(c.Key), "the table has " + c.Key);
            foreach (string h in heads.Where(h => h != "Id" && !group.Contains(h)))
                Check.True(All().Any(c => c.Key == h), "a tick for " + h);
        }

        [Test] public static void A_hidden_column_is_saved_without_a_width()
        {
            var grid = new DataGrid();
            grid.Columns.Add(new DataGridTextColumn { Header = "Date" });
            grid.Columns.Add(new DataGridTextColumn { Header = "State", Visibility = Visibility.Collapsed });
            Check.True(GridColumnLayout.Capture(grid).EndsWith("State=0"), "0, not WPF's smallest width");
        }

        [Test] public static void Every_Workshop_tick_is_a_real_column_or_field()
        {
            string src = Environment.GetEnvironmentVariable("HOLY_SRC");
            string xaml = File.ReadAllText(Path.Combine(src, "SearchWindow.xaml"));
            string grid = xaml.Substring(xaml.IndexOf("x:Name=\"ResultsGrid\"", StringComparison.Ordinal));
            grid = grid.Substring(0, grid.IndexOf("</DataGrid.Columns>", StringComparison.Ordinal));
            var heads = Regex.Matches(grid, "<DataGrid\\w+Column [^>]*?Header=\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            var filters = Regex.Matches(File.ReadAllText(Path.Combine(src, "SearchWindow.xaml.cs")), "AddFilterColumn\\(\"([^\"]+)\"")
                               .Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            Check.True(heads.Count > 20 && filters.Count > 10, "found the table's columns");

            var all = LogTableColumns.Workshop.Groups.SelectMany(g => g.Choices).ToArray();
            foreach (var c in all.Where(c => c.Key != LogTableColumns.Confirmations))
            {
                if (c.Path != null)
                {
                    Check.True(typeof(HolyParser.QSO).GetProperty(c.Path) != null, "a QSO has " + c.Path);
                    Check.True(c.Extra && !heads.Contains(c.Key) && !filters.Contains(c.Key), c.Key + " is not there already");
                }
                else if (c.Extra) Check.True(filters.Contains(c.Key), "a hidden column for " + c.Key);
                else Check.True(heads.Contains(c.Key), "the table has " + c.Key);
            }
            var group = new[] { "LoTW", "QRZ", "eQSL", "Club", "Paper", "Grant" };
            foreach (string h in heads.Concat(filters).Where(h => !group.Contains(h)))
                Check.True(all.Any(c => c.Key == h), "a tick for " + h);
        }

        [Test] public static void The_confirmation_columns_go_together_and_a_saved_order_is_kept()
        {
            var grid = new DataGrid();
            grid.Columns.Add(new DataGridTemplateColumn { Header = "Date" });
            grid.Columns.Add(new DataGridTemplateColumn { Header = "LoTW", SortMemberPath = "LotwStatusRank" });
            grid.Columns.Add(new DataGridTemplateColumn { Header = "Grant", SortMemberPath = "CreditGranted" });
            grid.Columns.Add(new DataGridTemplateColumn { Header = "Km" });
            LogTableColumns.Main.AddTo(grid);
            LogTableColumns.Main.Apply(grid, "-" + LogTableColumns.Confirmations + "|+State");
            GridColumnLayout.Apply(grid, "Km=60|Date=90|LoTW=40|Grant=40");

            Func<string, DataGridColumn> col = h => grid.Columns.First(c => (string)c.Header == h);
            Check.True(col("LoTW").Visibility == Visibility.Collapsed && col("Grant").Visibility == Visibility.Collapsed, "both hidden");
            Check.True(col("State").Visibility == Visibility.Visible, "State shown");
            Check.True(col("County").Visibility == Visibility.Collapsed, "County still hidden");
            Check.True(LogTableColumns.Main.Apply(grid, "+State") == col("LoTW"), "the first one that came back is reported");
        }
    }
}
