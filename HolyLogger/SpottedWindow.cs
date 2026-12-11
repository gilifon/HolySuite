using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace HolyLogger
{
    // ONE REPORT THAT SOMEBODY HEARD OR SPOTTED THE OPERATOR: a cluster spot of his callsign, an RBN
    // skimmer that decoded him, or a PSK Reporter reception report.
    public class SpottedReport : System.ComponentModel.INotifyPropertyChanged
    {
        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        // True while the mouse is on this station's dot on the map: the row lights up.
        private bool _isMapHover;
        public bool IsMapHover
        {
            get => _isMapHover;
            set
            {
                if (_isMapHover == value) return;
                _isMapHover = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(IsMapHover)));
            }
        }

        public DateTime TimeUtc { get; set; }
        public string Source { get; set; }      // Cluster, RBN, PSK Reporter
        public string HeardBy { get; set; }     // the spotter, skimmer or receiving station
        public string Country { get; set; }     // the country of HeardBy
        public double FreqKhz { get; set; }
        public string Mode { get; set; }
        public string Signal { get; set; }      // "12 dB", or empty for a cluster spot
        public string Remark { get; set; }      // cluster comment, RBN speed and type, PSK locator
        public string Key { get; set; }         // the same report seen twice has the same key

        // Where HeardBy is, for the map: PSK Reporter's locator, the cluster's spotter position, or
        // else the centre of HeardBy's country (all an RBN line gives is the skimmer's callsign).
        public double? Lat { get; set; }
        public double? Lon { get; set; }

        // The time only, to save room (his request, 2026-12-11).
        public string TimeText => TimeUtc.ToString("HH:mm", CultureInfo.InvariantCulture);
        // The table's short name for the source: "PSK Reporter" is too wide for a narrow column.
        public string SourceShort => Source == "PSK Reporter" ? "PSK Rep" : Source;
        public string FreqText => FreqKhz > 0 ? FreqKhz.ToString("0.0", CultureInfo.InvariantCulture) : string.Empty;

        // EACH SOURCE HAS ITS OWN COLOUR (his idea, 2026-12-11): a bar on the left of the row and the
        // Source word. The tick boxes at the top wear the same colours, so they are the key.
        // Mid-tone colours, readable on the light and the dark themes; no red or green, which the
        // program already uses for "wrong" and "confirmed".
        public static System.Windows.Media.SolidColorBrush BrushFor(string source)
        {
            System.Windows.Media.Color c;
            switch (source)
            {
                case "Cluster": c = System.Windows.Media.Color.FromRgb(0x1E, 0x6F, 0xD9); break;        // blue
                case "RBN": c = System.Windows.Media.Color.FromRgb(0xE0, 0x7B, 0x00); break;            // orange
                case "PSK Reporter": c = System.Windows.Media.Color.FromRgb(0x9B, 0x4D, 0xCA); break;   // purple
                default: c = System.Windows.Media.Colors.Gray; break;
            }
            var b = new System.Windows.Media.SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        public System.Windows.Media.Brush SourceBrush => BrushFor(Source);
    }

    // THE "WHO SPOTTED ME" WINDOW (his idea, 2026-12-11). A tool he opens from the View menu - it
    // never opens by itself (his decision after seeing it). New reports are added to the list while
    // it is open; the title shows how many are shown.
    public class SpottedWindow : Window
    {
        private readonly ObservableCollection<SpottedReport> _reports;
        private readonly string _myCall;
        private readonly ListCollectionView _view;
        private readonly Func<HolyParser.LatLng?> _home;
        private readonly Image _map;
        private readonly TextBlock _mapNote;
        private readonly System.Windows.Threading.DispatcherTimer _mapLater;
        private readonly DataGrid _grid;

        // What the Setup Wizard lights (AddSpottedPart): the source tick boxes, the table, the map.
        internal readonly FrameworkElement WizSources, WizTable, WizMap;
        private readonly Canvas _overlay;
        private readonly System.Windows.Shapes.Ellipse _bigDot;
        private readonly Border _label;
        private readonly TextBlock _labelText;

        // Every dot drawn: where it is and which station and source it stands for.
        private readonly System.Collections.Generic.List<MapDot> _dots = new System.Collections.Generic.List<MapDot>();
        private MapDot _hoverOnMap;            // the dot under the mouse on the map
        private SpottedReport _hoverRow;       // the table row under the mouse

        private class MapDot
        {
            public Point At;
            public string Source;
            public string HeardBy;
            public string Country;
        }

        public SpottedWindow(ObservableCollection<SpottedReport> reports, string myCall, Func<HolyParser.LatLng?> home)
        {
            _reports = reports;
            _myCall = myCall ?? string.Empty;
            _home = home;

            // The smallest size is the one he chose from the screen (2026-12-11): the narrow columns,
            // the whole map and its note under it.
            // Then wider (same day): with "Fed. Rep. of Germany" in Country the Remark column was cut
            // to "20 WPI". 1250 leaves Remark its 160 for "Locator KM08qr" and "19 WPM NCDXF B".
            Width = 1250;
            Height = 633;
            MinWidth = 1250;
            MinHeight = 633;
            FontSize = 16;
            Background = ThemeManager.Brush("WindowBg");
            UpdateTitle();

            var root = new Grid { Margin = new Thickness(12) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // WHICH SOURCES TO SHOW (his idea, 2026-12-11): PSK Reporter also carries the RBN skimmers'
            // CW reports, so with both ticked a skimmer can show twice. Unticked hides its lines and
            // its dots; the reports are still collected, so ticking it again
            // brings them back.
            _view = new ListCollectionView(_reports) { Filter = o => IsSourceShown(((SpottedReport)o).Source) };

            var head = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(new TextBlock
            {
                Text = "Show (each colour is one source):",
                FontSize = 16,
                Foreground = ThemeManager.Brush("TextBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
            });
            foreach (string source in Sources)
            {
                string src = source;
                // The colour square and the name in that colour: the key to the rows below.
                var label = new StackPanel { Orientation = Orientation.Horizontal };
                label.Children.Add(new Border
                {
                    Width = 16,
                    Height = 16,
                    Background = SpottedReport.BrushFor(src),
                    CornerRadius = new CornerRadius(3),
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                label.Children.Add(new TextBlock
                {
                    Text = src,
                    FontWeight = FontWeights.Bold,
                    Foreground = SpottedReport.BrushFor(src),
                    VerticalAlignment = VerticalAlignment.Center,
                });
                var box = new CheckBox
                {
                    Content = label,
                    ToolTip = "Show the reports from " + src + " - their rows have this colour",
                    FontSize = 16,
                    IsChecked = IsSourceShown(src),
                    VerticalAlignment = VerticalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Foreground = ThemeManager.Brush("TextBrush"),
                    Margin = new Thickness(0, 0, 18, 0),
                };
                box.Click += (s, e) => { SetSourceShown(src, box.IsChecked == true); _view.Refresh(); UpdateTitle(); DrawMap(); };
                head.Children.Add(box);
            }
            Grid.SetRow(head, 0);
            root.Children.Add(head);

            var grid = new DataGrid
            {
                ItemsSource = _view,
                AutoGenerateColumns = false,
                IsReadOnly = true,
                CanUserAddRows = false,
                HeadersVisibility = DataGridHeadersVisibility.Column,
                GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
                SelectionMode = DataGridSelectionMode.Extended,
                FontSize = 16,
            };
            grid.Columns.Add(Col("UTC", nameof(SpottedReport.TimeText), 65));
            // A thick bar in the source's colour down the left of every row.
            var rowStyle = new Style(typeof(DataGridRow));
            rowStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(8, 0, 0, 0)));
            rowStyle.Setters.Add(new Setter(Control.BorderBrushProperty, new Binding(nameof(SpottedReport.SourceBrush))));
            // Pointing at a row makes its station's dot big on the map, with its callsign beside it.
            rowStyle.Setters.Add(new EventSetter(UIElement.MouseEnterEvent, new System.Windows.Input.MouseEventHandler((s, e) =>
            {
                _hoverRow = (s as DataGridRow)?.Item as SpottedReport;
                ShowHighlight();
            })));
            rowStyle.Setters.Add(new EventSetter(UIElement.MouseLeaveEvent, new System.Windows.Input.MouseEventHandler((s, e) =>
            {
                if (((s as DataGridRow)?.Item as SpottedReport) == _hoverRow) { _hoverRow = null; ShowHighlight(); }
            })));
            // The rows of the dot under the mouse on the map light up (his request, 2026-12-11).
            var lit = new DataTrigger { Binding = new Binding(nameof(SpottedReport.IsMapHover)), Value = true };
            lit.Setters.Add(new Setter(Control.BackgroundProperty, new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF, 0xE8, 0x80))));
            lit.Setters.Add(new Setter(Control.ForegroundProperty, System.Windows.Media.Brushes.Black));
            rowStyle.Triggers.Add(lit);
            grid.RowStyle = rowStyle;
            _grid = grid;

            // The Source word in the same colour, bold.
            var sourceText = new Style(typeof(TextBlock));
            sourceText.Setters.Add(new Setter(TextBlock.ForegroundProperty, new Binding(nameof(SpottedReport.SourceBrush))));
            sourceText.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            var sourceCol = Col("Source", nameof(SpottedReport.SourceShort), 95);   // fits "PSK Rep" and "Cluster" in bold
            sourceCol.ElementStyle = sourceText;
            grid.Columns.Add(sourceCol);
            // As wide as what is in them and no wider (his request, 2026-12-11): a fixed width wide
            // enough for "Fed. Rep. of Germany" wasted room on every "Greece".
            grid.Columns.Add(AutoCol("Heard by", nameof(SpottedReport.HeardBy)));
            grid.Columns.Add(AutoCol("Country", nameof(SpottedReport.Country)));
            grid.Columns.Add(AutoCol("kHz", nameof(SpottedReport.FreqText)));
            grid.Columns.Add(AutoCol("Mode", nameof(SpottedReport.Mode)));
            grid.Columns.Add(AutoCol("Signal", nameof(SpottedReport.Signal)));
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Remark",
                Binding = new Binding(nameof(SpottedReport.Remark)),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 160,
            });
            Grid.SetRow(grid, 1);
            root.Children.Add(grid);
            Grid.SetColumnSpan(head, 2);

            // THE MAP (his idea, 2026-12-11): the polar map of the certificates page, you in the middle,
            // a dot for each station that heard you in its source's colour. The same tick boxes rule it.
            var mapPanel = new DockPanel { Margin = new Thickness(12, 0, 0, 0), Width = MapSize };
            _mapNote = new TextBlock
            {
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeManager.Brush("TextBrush"),
                Margin = new Thickness(0, 6, 0, 0),
                Text = "You are the cross in the middle. Each dot is a station that heard you, in its source's colour.",
            };
            DockPanel.SetDock(_mapNote, Dock.Bottom);
            mapPanel.Children.Add(_mapNote);
            _map = new Image
            {
                Width = MapSize,
                Height = MapSize,
                Stretch = System.Windows.Media.Stretch.Uniform,
            };
            // Over the picture: the big dot for a hovered row and the callsign label for a hovered dot.
            _overlay = new Canvas { Width = MapSize, Height = MapSize, IsHitTestVisible = false };
            _bigDot = new System.Windows.Shapes.Ellipse
            {
                Width = 20, Height = 20,
                Stroke = System.Windows.Media.Brushes.Black,
                StrokeThickness = 2,
                Visibility = Visibility.Collapsed,
            };
            _overlay.Children.Add(_bigDot);
            _labelText = new TextBlock { FontSize = 16, FontWeight = FontWeights.Bold, Foreground = System.Windows.Media.Brushes.Black };
            _label = new Border
            {
                Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xF0, 0xFF, 0xFF, 0xE8)),
                BorderBrush = System.Windows.Media.Brushes.Gray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(6, 2, 6, 2),
                Child = _labelText,
                Visibility = Visibility.Collapsed,
            };
            _overlay.Children.Add(_label);
            var mapArea = new Grid
            {
                Width = MapSize,
                Height = MapSize,
                VerticalAlignment = VerticalAlignment.Top,
                Background = System.Windows.Media.Brushes.Transparent,   // so the mouse is seen everywhere on it
            };
            mapArea.Children.Add(_map);
            mapArea.Children.Add(_overlay);
            mapArea.MouseMove += (s, e) => HoverMapAt(e.GetPosition(mapArea));
            mapArea.MouseLeave += (s, e) => { _hoverOnMap = null; ShowHighlight(); LightRowsOf(null); };
            mapPanel.Children.Add(mapArea);
            Grid.SetRow(mapPanel, 1);
            Grid.SetColumn(mapPanel, 1);
            root.Children.Add(mapPanel);
            WizSources = head;
            WizTable = grid;
            WizMap = mapPanel;

            // Reports come in bursts (one CQ brought 46): the map is drawn once the burst is over.
            _mapLater = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _mapLater.Tick += (s, e) => { _mapLater.Stop(); DrawMap(); };
            Loaded += (s, e) => DrawMap();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 10, 0, 0),
            };
            var clear = new Button { Content = "Clear list", FontSize = 16, Padding = new Thickness(16, 5, 16, 5), Margin = new Thickness(0, 0, 8, 0) };
            clear.Click += (s, e) => { _reports.Clear(); UpdateTitle(); };
            buttons.Children.Add(clear);
            var close = new Button { Content = "Close", FontSize = 16, Padding = new Thickness(16, 5, 16, 5), IsCancel = true };
            close.Click += (s, e) => Close();
            buttons.Children.Add(close);
            Grid.SetRow(buttons, 2);
            Grid.SetColumnSpan(buttons, 2);
            root.Children.Add(buttons);

            Content = root;

            _reports.CollectionChanged += Reports_CollectionChanged;
            Closed += (s, e) => { _reports.CollectionChanged -= Reports_CollectionChanged; _mapLater.Stop(); };

            WindowBounds.Attach(this, "Spotted");
        }

        private const double MapSize = 420;
        private static readonly System.Windows.Media.Pen MapRimPen = FrozenPen(System.Windows.Media.Color.FromRgb(0x2A, 0x60, 0x7A), 1.5);
        private static readonly System.Windows.Media.Pen DotPen = FrozenPen(System.Windows.Media.Color.FromRgb(0x20, 0x20, 0x20), 0.8);
        private static readonly System.Windows.Media.Pen CrossPen = FrozenPen(System.Windows.Media.Color.FromRgb(0xD7, 0x26, 0x3D), 2.5);

        private static System.Windows.Media.Pen FrozenPen(System.Windows.Media.Color c, double width)
        {
            var b = new System.Windows.Media.SolidColorBrush(c); b.Freeze();
            var p = new System.Windows.Media.Pen(b, width); p.Freeze();
            return p;
        }

        private void Reports_CollectionChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            UpdateTitle();
            _mapLater.Stop();
            _mapLater.Start();
        }

        // One dot per station and source, in the source's colour. A station heard through two sources
        // gets two dots side by side, so neither hides the other.
        private void DrawMap()
        {
            try
            {
                HolyParser.LatLng? homeOrNull = _home != null ? _home() : null;
                if (!homeOrNull.HasValue)
                {
                    _map.Source = null;
                    _mapNote.Text = "No map: set My Locator in the main window.";
                    return;
                }
                var home = homeOrNull.Value;
                const double size = MapSize;

                var drawing = new System.Windows.Media.DrawingGroup();
                using (var dc = drawing.Open())
                {
                    dc.DrawImage(PolarMapPainter.Map(home.Lat, home.Long, (int)size * 2), new Rect(0, 0, size, size));
                    dc.DrawEllipse(null, MapRimPen, new Point(size / 2, size / 2), size / 2 - 0.75, size / 2 - 0.75);

                    var drawn = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    _dots.Clear();
                    foreach (SpottedReport r in _view)
                    {
                        if (!r.Lat.HasValue || !r.Lon.HasValue) continue;
                        if (!drawn.Add(r.Source + "|" + r.HeardBy)) continue;
                        Point p = PolarMapPainter.Project(r.Lat.Value, r.Lon.Value, home.Lat, home.Long, size);
                        if (!PolarMapPainter.Inside(p, size)) continue;
                        p.X += (Array.IndexOf(Sources, r.Source) - 1) * 4;   // Cluster left, RBN centre, PSK right
                        dc.DrawEllipse(SpottedReport.BrushFor(r.Source), DotPen, p, 4.5, 4.5);
                        _dots.Add(new MapDot { At = p, Source = r.Source, HeardBy = r.HeardBy, Country = r.Country });
                    }

                    // You: a red cross in the middle.
                    var c = new Point(size / 2, size / 2);
                    dc.DrawLine(CrossPen, new Point(c.X - 7, c.Y), new Point(c.X + 7, c.Y));
                    dc.DrawLine(CrossPen, new Point(c.X, c.Y - 7), new Point(c.X, c.Y + 7));
                }
                drawing.Freeze();
                var image = new System.Windows.Media.DrawingImage(drawing);
                image.Freeze();
                _map.Source = image;
                _mapNote.Text = "You are the red cross in the middle. Each dot is a station that heard you, in its source's colour. Point at a dot to see its callsign.";
                _hoverOnMap = null;
                ShowHighlight();
                LightRowsOf(null);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The mouse on the map: the nearest dot within a few pixels gets its callsign shown. Every
        // dot at that same place is named - one skimmer heard by RBN and PSK Reporter, or two
        // stations in one country - so none hides behind another.
        private void HoverMapAt(Point m)
        {
            MapDot best = null;
            double bestD = 8 * 8;
            foreach (var d in _dots)
            {
                double dx = d.At.X - m.X, dy = d.At.Y - m.Y, dd = dx * dx + dy * dy;
                if (dd <= bestD) { bestD = dd; best = d; }
            }
            if (best == _hoverOnMap) return;
            _hoverOnMap = best;
            ShowHighlight();
            LightRowsOf(best);
        }

        // The table rows of that dot's station and source light up, and the first is scrolled into
        // view. null puts every row back.
        private void LightRowsOf(MapDot dot)
        {
            SpottedReport first = null;
            foreach (var r in _reports)
            {
                bool on = dot != null && r.Source == dot.Source && string.Equals(r.HeardBy, dot.HeardBy, StringComparison.OrdinalIgnoreCase);
                r.IsMapHover = on;
                if (on && first == null) first = r;
            }
            if (first != null)
            {
                try { _grid.ScrollIntoView(first); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // Shows the label for the dot under the mouse, or else the big dot for the hovered row.
        private void ShowHighlight()
        {
            _label.Visibility = Visibility.Collapsed;
            _bigDot.Visibility = Visibility.Collapsed;

            MapDot dot = _hoverOnMap;
            if (dot == null && _hoverRow != null)
            {
                foreach (var d in _dots)
                    if (d.Source == _hoverRow.Source && string.Equals(d.HeardBy, _hoverRow.HeardBy, StringComparison.OrdinalIgnoreCase)) { dot = d; break; }
                if (dot == null) return;   // that station is not on the map (no place known)
                _bigDot.Fill = SpottedReport.BrushFor(dot.Source);
                Canvas.SetLeft(_bigDot, dot.At.X - _bigDot.Width / 2);
                Canvas.SetTop(_bigDot, dot.At.Y - _bigDot.Height / 2);
                _bigDot.Visibility = Visibility.Visible;
            }
            if (dot == null) return;

            // Every station drawn at this same spot, each with its source.
            var names = new System.Collections.Generic.List<string>();
            foreach (var d in _dots)
            {
                double dx = d.At.X - dot.At.X, dy = d.At.Y - dot.At.Y;
                if (dx * dx + dy * dy > 6 * 6) continue;
                string line = d.HeardBy + "  (" + d.Source + ")";
                if (!names.Contains(line)) names.Add(line);
                if (names.Count == 8) { names.Add("..."); break; }
            }
            if (!string.IsNullOrEmpty(dot.Country)) names.Add(dot.Country);
            _labelText.Text = string.Join("\n", names);
            _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double w = _label.DesiredSize.Width, h = _label.DesiredSize.Height;
            double x = dot.At.X + 12, y = dot.At.Y - h / 2;
            if (x + w > MapSize) x = dot.At.X - 12 - w;            // no room on the right: to the left
            y = Math.Max(0, Math.Min(MapSize - h, y));
            Canvas.SetLeft(_label, x);
            Canvas.SetTop(_label, y);
            _label.Visibility = Visibility.Visible;
        }

        private void UpdateTitle()
        {
            int shown = _view != null ? _view.Count : _reports.Count;
            Title = "Spotted - " + _myCall + " (" + shown + ")";
        }

        public static readonly string[] Sources = { "Cluster", "RBN", "PSK Reporter" };

        // Kept as the list of UNticked sources, so a new source added later starts ticked.
        public static bool IsSourceShown(string source)
        {
            string off = Properties.Settings.Default.SpottedSourcesOff ?? string.Empty;
            foreach (string s in off.Split(','))
                if (string.Equals(s.Trim(), source, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        private static void SetSourceShown(string source, bool shown)
        {
            try
            {
                var off = new System.Collections.Generic.List<string>();
                foreach (string s in Sources)
                    if (s == source ? !shown : !IsSourceShown(s)) off.Add(s);
                Properties.Settings.Default.SpottedSourcesOff = string.Join(",", off);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static DataGridTextColumn AutoCol(string header, string path)
            => new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = DataGridLength.Auto };

        private static DataGridTextColumn Col(string header, string path, double width)
            => new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = new DataGridLength(width) };
    }
}
