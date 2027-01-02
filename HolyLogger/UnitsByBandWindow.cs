using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // THE 50 STATES, BAND BY BAND (4X1ZQ's wish, 2026-12-31). Opened from a WAS certificate, where the report
    // itself only says how many states each band has, not which. A mark that is worked opens its QSOs in Log
    // Workshop. The ARRL's own WAS credit is not shown: the log holds credits for DXCC only.
    // The same table for the entities of a DXCC certificate (4X1ZQ, 2027-01-01). There a gold G takes the place
    // of the tick where the ARRL has credited one of the QSOs.
    public class UnitsByBandWindow : Window
    {
        public sealed class Row
        {
            public string Name { get; set; }
            public string Code { get; set; }
            public IComparable CodeOrder { get; set; }     // an entity's number is sorted as a number
            public Mark[] Marks { get; set; }
        }

        public sealed class Mark
        {
            public string Sign { get; set; }
            public Brush Colour { get; set; }
            public string Tip { get; set; }
            public int Rank { get; set; }
            public Cursor Hand { get; set; }
            public List<CertQso> Qsos;
            public string Where;
        }

        private static readonly Brush Green = Frozen("#2E9E4F"), Amber = Frozen("#C98000"), Red = Frozen("#D13438");

        private static Brush Frozen(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        /// <summary>units: every state or entity there is; nameOf and codeOf: what its row says; grantedAnyhow: granted, whatever the band.</summary>
        public UnitsByBandWindow(CertResult r, IEnumerable<int> units, Func<int, string> nameOf, Func<int, string> codeOf, Action<List<CertQso>, string> openQsos, ICollection<int> grantedAnyhow = null)
        {
            UnitBands t = ArrlCertificates.UnitsByBand(r, units);
            string those = r.States ? "the 50 states" : "the " + r.Units;
            double nameWidth = r.States ? 150 : 270;
            Title = char.ToUpper(r.Units[0]) + r.Units.Substring(1) + " by band - " + r.Name;
            Height = 760;
            MinWidth = 640;
            MinHeight = 400;
            Width = 170 + nameWidth + 62 * (t.Bands.Count + 1);
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new DockPanel { Margin = new Thickness(16) };
            var head = new StackPanel();
            DockPanel.SetDock(head, Dock.Top);
            head.Children.Add(new TextBlock { Text = r.Name + ": " + those + " by band", FontSize = 20, FontWeight = FontWeights.Bold,
                                              Foreground = ThemeManager.Brush("AccentBrush"), TextWrapping = TextWrapping.Wrap });
            var legend = new WrapPanel { Margin = new Thickness(0, 6, 0, 10) };
            void Say(string sign, Brush colour, string words)
            {
                legend.Children.Add(new TextBlock { Text = sign, FontSize = 16, FontWeight = FontWeights.Bold, Foreground = colour });
                var w = new TextBlock { Text = " - " + words, FontSize = 16, Margin = new Thickness(0, 0, 18, 0) };
                w.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                legend.Children.Add(w);
            }
            if (r.ShowsGranted) Say("G", CountryItem.GrantedGold, "Granted by the ARRL");
            Say("✔", Green, "Confirmed by " + r.Confirmer);
            Say("W", Amber, "Worked, waiting for a QSL");
            Say("✖", Red, "Not worked");
            head.Children.Add(legend);
            root.Children.Add(head);

            var close = new Button { Content = "Close", Width = 110, Height = 36, FontSize = 16, IsCancel = true };
            close.Click += (s, e) => Close();
            var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
            DockPanel.SetDock(close, Dock.Right);
            foot.Children.Add(close);
            var hint = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "The number under a band: " + r.Units + " confirmed on it.\nClick " + (r.ShowsGranted ? "G, " : "") + "✔ or W to see its QSOs in Log Workshop.", FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
            hint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            foot.Children.Add(hint);
            DockPanel.SetDock(foot, Dock.Bottom);
            root.Children.Add(foot);

            var grid = new DataGrid
            {
                AutoGenerateColumns = false, IsReadOnly = true, CanUserAddRows = false, CanUserDeleteRows = false,
                CanUserResizeRows = false, CanUserReorderColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Single, GridLinesVisibility = DataGridGridLinesVisibility.All, FontSize = 16,
                FrozenColumnCount = 2, ColumnHeaderStyle = MainWindow.BuildLogTableHeaderStyle(),
            };
            foreach (var p in new[] { DataGrid.HorizontalGridLinesBrushProperty, DataGrid.VerticalGridLinesBrushProperty })
                grid.SetResourceReference(p, "GridLine");
            foreach (var p in new[] { DataGrid.BackgroundProperty, DataGrid.RowBackgroundProperty, DataGrid.AlternatingRowBackgroundProperty })
                grid.SetResourceReference(p, "PanelBg");

            var name = new Style(typeof(TextBlock));
            name.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 3, 6, 3)));
            var middle = new Style(typeof(TextBlock));
            middle.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center));
            middle.Setters.Add(new Setter(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center));
            grid.Columns.Add(new DataGridTextColumn { Header = r.UnitHeader, Binding = new Binding("Name"), ElementStyle = name, Width = nameWidth });
            grid.Columns.Add(new DataGridTextColumn { Header = new TextBlock { Text = r.States ? "State\nCode" : r.UnitHeader + "\nnumber", TextAlignment = TextAlignment.Center },
                                                      Binding = new Binding("Code"), SortMemberPath = "CodeOrder", ElementStyle = middle, Width = r.States ? 74 : 86 });
            for (int c = 0; c <= t.Bands.Count; c++)
            {
                // The band, and under it how many are confirmed there.
                var top = new TextBlock { TextAlignment = TextAlignment.Center, ToolTip = r.Units + " confirmed by " + r.Confirmer };
                top.Inlines.Add(c == t.Bands.Count ? "All" : BandText(t.Bands[c]));
                top.Inlines.Add(new System.Windows.Documents.LineBreak());
                top.Inlines.Add(new System.Windows.Documents.Run(t.ConfirmedOn(c).ToString()) { FontWeight = FontWeights.Bold });

                var sign = new FrameworkElementFactory(typeof(TextBlock));
                string cell = "Marks[" + c + "].";
                sign.SetBinding(TextBlock.TextProperty, new Binding(cell + "Sign"));
                sign.SetBinding(TextBlock.ForegroundProperty, new Binding(cell + "Colour"));
                sign.SetBinding(FrameworkElement.ToolTipProperty, new Binding(cell + "Tip"));
                sign.SetBinding(FrameworkElement.CursorProperty, new Binding(cell + "Hand"));
                sign.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
                sign.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                sign.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
                sign.SetValue(TextBlock.PaddingProperty, new Thickness(8, 2, 8, 2));
                int column = c;
                sign.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
                {
                    Mark m = ((s as FrameworkElement)?.DataContext as Row)?.Marks[column];
                    if (m != null && m.Qsos.Count > 0) openQsos?.Invoke(m.Qsos, r.Name + ", " + m.Where);
                }));
                grid.Columns.Add(new DataGridTemplateColumn { Header = top, CellTemplate = new DataTemplate { VisualTree = sign },
                                                              SortMemberPath = cell + "Rank", Width = 62 });
            }
            grid.ItemsSource = Rows(r, t, nameOf, codeOf, grantedAnyhow);
            root.Children.Add(grid);
            Content = root;
            WindowBounds.Attach(this, r.States ? "StatesByBand" : "EntitiesByBand");
        }

        private static string BandText(string band) => band.EndsWith("m") ? band : band + "m";

        internal static List<Row> Rows(CertResult r, UnitBands t, Func<int, string> nameOf, Func<int, string> codeOf, ICollection<int> grantedAnyhow = null)
        {
            return t.Units.Select((unit, row) => new Row
            {
                Name = nameOf(unit),
                Code = codeOf(unit),
                CodeOrder = r.States ? codeOf(unit) : (IComparable)unit,
                Marks = Enumerable.Range(0, t.Bands.Count + 1).Select(c =>
                {
                    List<CertQso> qsos = t.Worked[row, c], good = t.Confirmed[row, c];
                    string where = nameOf(unit) + ", " + (c == t.Bands.Count ? "all bands" : BandText(t.Bands[c]));
                    // A credit that no QSO here carries has no known band, so it shows only under "All".
                    bool granted = r.ShowsGranted && good.Count > 0 && (good.Any(q => q.Granted) || c == t.Bands.Count && grantedAnyhow?.Contains(unit) == true);
                    int rank = granted ? 0 : good.Count > 0 ? 1 : qsos.Count > 0 ? 2 : 3;
                    return new Mark
                    {
                        Sign = new[] { "G", "✔", "W", "✖" }[rank], Colour = new[] { CountryItem.GrantedGold, Green, Amber, Red }[rank], Rank = rank,
                        Tip = where + ": " + (rank == 0 ? "granted by the ARRL for DXCC" : rank == 1 ? "confirmed by " + r.Confirmer : rank == 2 ? "worked, waiting for a QSL" : "not worked"),
                        Hand = rank < 3 ? Cursors.Hand : null,
                        Qsos = rank < 2 ? good : qsos, Where = where,
                    };
                }).ToArray(),
            }).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }
}
