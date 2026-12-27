using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace HolyLogger
{
    // CHOOSE COLUMNS: which columns the log table shows (his request, 2026-12-27) - see LogTableColumns.
    // Opened by a right-click anywhere on the table, and from the View menu.
    public partial class MainWindow
    {
        private void LogTableColumnsMenuItem_Click(object sender, RoutedEventArgs e) => ChooseLogColumns();

        private void ChooseLogColumns()
        {
            // A contest with a table of its own is on the screen: that table is the one he is looking at, so
            // its own window opens, and OK there keeps it for this contest only.
            var contest = Contests.ContestService.Active;
            if (_contestLogTableOn && contest != null)
            {
                var win = NewContestLogTableWindow(this, contest, Contests.ContestLogTable.Chosen(contest.Id));
                if (win.ShowDialog() == true && win.Result != null)
                {
                    Contests.ContestSettingsStore.Save(contest.Id, new Dictionary<string, string>
                        { { Contests.ContestLogTable.Key, Contests.ContestLogTable.ToValue(win.Result) } });
                    ApplyContestLogTable(contest);
                }
                return;
            }
            NewChooseColumnsWindow().ShowDialog();
        }

        private ChooseColumnsWindow NewChooseColumnsWindow() =>
            new ChooseColumnsWindow(LogTableColumns.Main, Properties.Settings.Default.LogColumnsChosen, SetLogColumnsChosen) { Owner = this };

        private void SetLogColumnsChosen(string choice)
        {
            Properties.Settings.Default.LogColumnsChosen = choice;
            SettingsFlush.RequestSave();
            if (_contestLogTableOn) return;   // only the wizard gets here then: seen when he leaves the contest's log
            LogTableColumns.ScrollTo(QSODataGrid, LogTableColumns.Main.Apply(QSODataGrid, choice));
        }

        // The line itself, in the row menus' own look. Opened only once the menu has gone: a dialog opened
        // while the menu is still closing cannot take the click.
        private MenuItem ChooseColumnsItem()
        {
            var item = new MenuItem
            {
                Header = "Choose Columns…",
                Style = (Style)QsoCtxMenuResources["CtxItem"],
                ToolTip = "Choose which columns the log table shows.",
                Icon = MakeMenuGlyph("\uE71D", new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)))
            };
            item.Click += (s, e) => Dispatcher.BeginInvoke(new Action(ChooseLogColumns),
                                                           System.Windows.Threading.DispatcherPriority.Background);
            return item;
        }

        // In a QSO's menu, and in the menu of several.
        private void AddChooseColumns(ContextMenu menu)
        {
            menu.Items.Add(new Separator { Style = (Style)QsoCtxMenuResources["CtxSep"] });
            menu.Items.Add(ChooseColumnsItem());
        }

        // A right-click on the column names, or on the empty part of the table: only this line.
        private void ShowChooseColumnsMenu()
        {
            var menu = new ContextMenu { Style = (Style)QsoCtxMenuResources["CtxMenu"] };
            menu.Items.Add(ChooseColumnsItem());
            menu.PlacementTarget = QSODataGrid;
            menu.Placement = PlacementMode.MousePoint;
            menu.IsOpen = true;
        }
    }
}
