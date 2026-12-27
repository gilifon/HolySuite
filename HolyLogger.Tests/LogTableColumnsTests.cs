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

        // 4X1ZQ, 2026-12-27: the two lists called the same field by different names.
        [Test] public static void Both_lists_use_the_same_names()
        {
            string src = Environment.GetEnvironmentVariable("HOLY_SRC");
            Func<string, string, string> pathIn = (file, key) =>
            {
                string text = File.ReadAllText(Path.Combine(src, file));
                var m = Regex.Match(text, "Header=\"" + Regex.Escape(key) + "\"[^>]*?SortMemberPath=\"([^\"]+)\"");
                if (!m.Success) m = Regex.Match(text, "AddFilterColumn\\(\"" + Regex.Escape(key) + "\",\\s*\"([^\"]+)\"");
                return m.Success ? m.Groups[1].Value : null;
            };
            Func<LogTableColumns, string[], System.Collections.Generic.Dictionary<string, string>> fields = (table, files) =>
                table.Groups.SelectMany(g => g.Choices).Where(c => c.Key != LogTableColumns.Confirmations)
                     .Select(c => new { c.Text, Path = c.Path ?? files.Select(f => pathIn(f, c.Key)).FirstOrDefault(p => p != null) })
                     .Where(c => c.Path != null).ToDictionary(c => c.Path, c => c.Text);
            var main = fields(LogTableColumns.Main, new[] { "MainWindow.xaml" });
            var workshop = fields(LogTableColumns.Workshop, new[] { "SearchWindow.xaml", "SearchWindow.xaml.cs" });
            var both = main.Keys.Intersect(workshop.Keys).ToList();
            Check.True(both.Count > 30, "fields in both: " + both.Count);
            foreach (string path in both) Check.Equal(main[path], workshop[path], path);

            Func<LogTableColumns, string[]> order = t => t.Groups.SelectMany(g => g.Choices).Select(c => c.Text).ToArray();
            string[] a = order(LogTableColumns.Main), b = order(LogTableColumns.Workshop);
            Check.Equal(string.Join("|", a.Intersect(b)), string.Join("|", b.Intersect(a)), "and the same order");
            Check.Equal("", string.Join("|", a.Except(b)), "the Workshop has all of the main table's");
        }

        [Test] public static void A_choice_and_a_place_saved_under_an_old_name_are_kept()
        {
            Check.Equal("+Sent Exchange|+DX Locator|+My Fauna|+Sat Name",
                LogTableColumns.Main.ToValue(LogTableColumns.Main.Parse("+Grid|+Satellite|+My WWFF|+Sent Exchange")));
            Check.Equal("+Sent Exchange|+My Locator", LogTableColumns.Workshop.ToValue(LogTableColumns.Workshop.Parse("+My Grid|+My Square")));

            var grid = new DataGrid();
            foreach (string h in new[] { "Date", "Time", "DX Locator" }) grid.Columns.Add(new DataGridTextColumn { Header = h });
            GridColumnLayout.Apply(grid, "Grid=77|Date=90|Time=64");
            Check.Equal(0, grid.Columns[2].DisplayIndex, "its place");
            Check.Equal(77.0, grid.Columns[2].Width.Value, "its width");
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
