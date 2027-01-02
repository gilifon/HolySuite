using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace HolyLogger
{
    // One paper card to send to the ARRL: a line of the table below and of the saved list.
    public sealed class PaperCardRow
    {
        public string Place { get; set; }     // the country, or the state for WAS
        // The entity's number, beside its name (4X1ZQ, 2026-12-31), or a state's two letters; "" for any other place.
        public string EntityCode { get; set; }
        public string Band { get; set; }
        public string Mode { get; set; }
        public string Date { get; set; }      // yyyy-MM-dd
        public string Time { get; set; }      // HH:mm UTC
        public string Call { get; set; }
        public int DxccCode { get; set; }     // for the deleted-country mark; 0 on a "not worked" line
        public string Country { get; set; }
        public int EntityNumber => int.TryParse(EntityCode, out int n) ? n : 0;   // sorts 5 before 100
    }

    // THE PAPER CARDS TO SEND, AS A TABLE (his wish, 2026-12-06: "a nice table with the QSLs he is
    // suggested to send to the ARRL, and there the option to save the list"). Opened from the blue
    // "Send N paper cards to the ARRL" line of a certificate. Each line is a confirmation that rests on a
    // paper card alone - no LoTW, no ARRL credit - on a band or certificate still short of its target
    // without it (only the cards that are a must), so it counts only once the ARRL has seen the card.
    // The window only shows; saving the list and opening the QSOs are the Statistics window's own work,
    // handed in as the two actions.
    //
    // Since the "What to do next" box (2026-12-08) the same table also shows the QSOs waiting for a
    // confirmation and the countries not worked yet: the caller gives the words, a column with nothing
    // in it is left out, and with no QSOs to open (showInWorkshop null) there is no Log Workshop button.
    public class PaperCardsWindow : Window
    {
        public PaperCardsWindow(string title, string heading, string explain, string placeHeader, List<PaperCardRow> rows,
                                Action save, Action showInWorkshop)
        {
            Title = title;
            Height = 600;
            MinWidth = 560;
            MinHeight = 360;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new DockPanel { Margin = new Thickness(16) };

            var head = new StackPanel();
            DockPanel.SetDock(head, Dock.Top);
            head.Children.Add(new TextBlock
            {
                Text = heading,
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeManager.Brush("AccentBrush"),
                TextWrapping = TextWrapping.Wrap,
            });
            head.Children.Add(new TextBlock
            {
                Text = explain,
                FontSize = 16,
                Foreground = ThemeManager.Brush("MutedTextBrush"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 10),
            });
            root.Children.Add(head);

            var buttons = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = false };
            DockPanel.SetDock(buttons, Dock.Bottom);
            var saveBtn = new Button { Content = "Save the list to a file", Padding = new Thickness(14, 0, 14, 0), Height = 36, FontSize = 16,
                                       FontWeight = FontWeights.Bold };
            saveBtn.Click += (s, e) => save?.Invoke();
            DockPanel.SetDock(saveBtn, Dock.Left);
            var workshop = new Button { Content = "Show them in Log Workshop", Padding = new Thickness(14, 0, 14, 0), Height = 36, FontSize = 16,
                                        Margin = new Thickness(10, 0, 0, 0) };
            workshop.Click += (s, e) => showInWorkshop?.Invoke();
            DockPanel.SetDock(workshop, Dock.Left);
            var close = new Button { Content = "Close", MinWidth = 100, Height = 36, FontSize = 16, IsCancel = true };
            close.Click += (s, e) => Close();
            DockPanel.SetDock(close, Dock.Right);
            buttons.Children.Add(saveBtn);
            if (showInWorkshop != null) buttons.Children.Add(workshop);
            buttons.Children.Add(close);
            root.Children.Add(buttons);

            var grid = new DataGrid
            {
                ItemsSource = rows,
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                CanUserDeleteRows = false,
                CanUserResizeRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                SelectionMode = DataGridSelectionMode.Extended,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                FontSize = 16,
            };
            grid.SetResourceReference(DataGrid.HorizontalGridLinesBrushProperty, "GridLine");
            grid.SetResourceReference(DataGrid.BackgroundProperty, "PanelBg");
            grid.SetResourceReference(DataGrid.RowBackgroundProperty, "PanelBg");
            grid.SetResourceReference(DataGrid.AlternatingRowBackgroundProperty, "PanelBg");
            double fixedColumns = 0;
            void Col(string header, string path, double width, bool bold = false, bool markDeleted = false)
            {
                // A column nobody filled (a "not worked" list has no dates or calls) is left out.
                var prop = typeof(PaperCardRow).GetProperty(path);
                if (path != "Place" && rows.TrueForAll(x => string.IsNullOrEmpty((string)prop.GetValue(x)))) return;
                fixedColumns += width;
                var style = new Style(typeof(TextBlock));
                style.Setters.Add(new Setter(FrameworkElement.MarginProperty, new Thickness(6, 2, 6, 2)));
                if (bold) style.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
                if (markDeleted) DeletedCountryMark.AddTo(style);
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = header, Binding = new Binding(path), ElementStyle = style,
                    Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
                });
            }
            // The place is marked only when it IS the country (not a state, continent or zone).
            Col(placeHeader, "Place", 0, markDeleted: placeHeader == "Country" || placeHeader == "Entity");   // Country, State, Continent or CQ zone
            // Two lines and the words of the other entity tables: "Entity" over "Code".
            Col(placeHeader + "\nCode", "EntityCode", 85);
            if (grid.Columns.Count > 1) grid.Columns[1].SortMemberPath = placeHeader == "State" ? "EntityCode" : "EntityNumber";
            Col("Band", "Band", 80);
            Col("Mode", "Mode", 90);
            Col("Date", "Date", 120);
            Col("UTC", "Time", 70);
            Col("Call", "Call", 140, bold: true, markDeleted: true);
            DateTimeSort.Attach(grid, "Date", "Time");   // date + time sort together
            ValueSort.Attach(grid, "Band");
            root.Children.Add(grid);

            Content = root;
            // THE WIDTH FITS THE COLUMNS (his wish, 2026-12-08: the "not worked" list, Country and Band,
            // at 560 wide). A list with no calls (countries only) keeps its own size, so making it narrow
            // does not make the QSO lists narrow too.
            Width = Math.Max(MinWidth, fixedColumns + 330);
            bool qsos = rows.Exists(x => !string.IsNullOrEmpty(x.Call));
            WindowBounds.Attach(this, qsos ? "PaperCardsToSend" : "CertCountryList");
        }
    }
}
