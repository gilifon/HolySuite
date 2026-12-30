using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using HolyParser;
using static HolyLogger.Pictures.Stage;

namespace HolyLogger.Pictures
{
    static class LogScenes
    {
        static void Value(QSO q, string name, string v)
        {
            if (v.Length == 0) return;
            var p = typeof(QSO).GetProperty(name) ?? throw new Exception("A QSO has no " + name + " any more");
            p.SetValue(q, Convert.ChangeType(v, Nullable.GetUnderlyingType(p.PropertyType) ?? p.PropertyType));
        }

        // The Log Workshop after a search for CW contacts with Europe.
        public static void Workshop()
        {
            var log = new ObservableCollection<QSO>(); var dal = DataAccess.GetInstance();
            foreach (string l in Lines("log-workshop.txt"))
            {
                var z = l.Split(',');
                var q = new QSO { Date = z[0], Time = z[1], DXCall = z[2], Name = z[3], Country = z[4], Freq = z[5], Band = z[6], Mode = z[7], RST_RCVD = z[8], RST_SENT = z[9], MyCall = "4Z5SL", Operator = "4Z5SL" };
                Value(q, "DxccCode", z[10]); Value(q, "DXCC", z[10]); Value(q, "Continent", z[11]); Value(q, "CQZone", z[12]); Value(q, "ITUZone", z[13]); Value(q, "DXLocator", z[14]); Value(q, "Qth", z[15]);
                q = dal.Insert(q) ?? q;
                if (z[17] == "1") Value(q, "LotwQslRcvd", "1");
                if (z[18] == "1") Value(q, "QrzQslRcvd", "1");
                log.Add(q);
            }
            var w = new SearchWindow(log, "Main Log") { WindowStartupLocation = WindowStartupLocation.Manual, Left = 10, Top = 10 };
            w.Show(); w.Width = 1322; w.Height = 764; Rest(500);
            Get<Button>(w, "Btn_Statistics").Visibility = Visibility.Visible;
            foreach (var want in new[] { new[] { "CB_Mode", "CW" }, new[] { "CB_Continent", "EU" } })
            {
                var box = Get<ComboBox>(w, want[0]); box.Text = want[1];
                foreach (var i in box.Items) if (((i as ComboBoxItem)?.Content ?? i).ToString() == want[1]) box.SelectedItem = i;
            }
            Rest(300);
            Get<Button>(w, "Btn_Search").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); Rest(900);
            if (Get<DataGrid>(w, "ResultsGrid").Items.Count == 0) throw new Exception("The Log Workshop found nothing");
            System.Windows.Input.Keyboard.ClearFocus(); Rest(200);   // no blinking cursor
            Save(w, "workshop");
        }

        // Two wrong locators in the Log Fixer: the left part of its table.
        public static void Fixer()
        {
            Func<string, string, QSO> q = (call, locator) => new QSO { DXCall = call, Date = "20200808", Time = "120000", Band = "20M", Mode = "SSB", Freq = "14.200000", Country = "Ukraine", DxccCode = 288, Continent = "EU",
                                                                       CQZone = "16", ITUZone = "29", DXLocator = locator, MyCall = "4Z5SL" };
            var w = new LogVerifierWindow(new[] { q("US0HOLY", "KO8O"), q("UR5HOLY", "K08OCE") }) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 10, Top = 10 };
            w.Show(); w.Width = 1500; w.Height = 850;
            var grid = Get<DataGrid>(w, "FindingsGrid");
            for (int i = 0; i < 100 && grid.Items.Count < 2; i++) Rest(100);
            Rest(1500); Say("rows " + grid.Items.Count);
            Save(w, "fixer");
            foreach (var x in All(w).OfType<DataGrid>().Where(g => g.IsVisible && g.ActualHeight > 0)) Place("grid", x, w);
            foreach (var h in All(w).OfType<DataGridColumnHeader>().Where(h => h.IsVisible && h.Content != null)) Place("column:" + h.Content.ToString().Replace(' ', '_'), h, w);
            foreach (var r in All(w).OfType<DataGridRow>().Where(r => r.IsVisible)) Place("row", r, w);
        }
    }
}
