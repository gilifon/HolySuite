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
    // What the Spotted window may ask of the radio. Filled by MainWindow (SpottedRadioBridge).
    public class SpottedRadio
    {
        public Func<double> FreqHz;         // 0 = no live frequency
        public Func<bool> CatLive;
        public Func<bool> IsCw;
        public Func<bool> Sending;          // the CALL text is going out
        public Action SetCw;
        public Action<Window> SendCall;     // press again while sending = stop
    }

    public class SpottedWindow : Window
    {
        private readonly SpottedRadio _radio;
        private TextBlock _ledGhost, _ledLive;
        private Button _cwButton, _callButton;
        private readonly System.Windows.Threading.DispatcherTimer _radioTick;
        private bool _callAllowed;

        private static readonly System.Windows.Media.Brush LedAmber = Frozen(0xFF, 0xB0, 0x00);
        private static readonly System.Windows.Media.Brush LedWhite = Frozen(0xF0, 0xF0, 0xF0);
        // THE TEMPERATURE SCALE for the signal numbers. One scale for every source: -20 dB (a weak FT8
        // decode) is the bluest, +30 dB (a strong CW skimmer report) the reddest; outside that it stays
        // at the end. The colours are dark enough to read on the white tag - no pale yellow.
        internal const double HeatWeakDb = -20, HeatStrongDb = 30;
        private static readonly System.Windows.Media.Color[] HeatStops =
        {
            System.Windows.Media.Color.FromRgb(0x1E, 0x40, 0xFF),   // blue    - weak
            System.Windows.Media.Color.FromRgb(0x00, 0x96, 0xC8),   // cyan
            System.Windows.Media.Color.FromRgb(0x1E, 0x9A, 0x1E),   // green
            System.Windows.Media.Color.FromRgb(0xE0, 0x80, 0x00),   // orange
            System.Windows.Media.Color.FromRgb(0xD8, 0x10, 0x10),   // red     - strong
        };

        internal static System.Windows.Media.Color HeatColor(double db)
        {
            double t = (db - HeatWeakDb) / (HeatStrongDb - HeatWeakDb);
            t = Math.Max(0, Math.Min(1, t)) * (HeatStops.Length - 1);
            int i = Math.Min(HeatStops.Length - 2, (int)t);
            double f = t - i;
            var a = HeatStops[i]; var b = HeatStops[i + 1];
            return System.Windows.Media.Color.FromRgb((byte)(a.R + (b.R - a.R) * f), (byte)(a.G + (b.G - a.G) * f), (byte)(a.B + (b.B - a.B) * f));
        }

        private static System.Windows.Media.Brush HeatBrush(double db)
        {
            var br = new System.Windows.Media.SolidColorBrush(HeatColor(db));
            br.Freeze();
            return br;
        }

        // The key under the map: the colour bar with "weak" and "strong" and the two ends in dB.
        private FrameworkElement BuildHeatKey()
        {
            var grad = new System.Windows.Media.LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i < HeatStops.Length; i++)
                grad.GradientStops.Add(new System.Windows.Media.GradientStop(HeatStops[i], (double)i / (HeatStops.Length - 1)));
            grad.Freeze();
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0), LastChildFill = true };
            var left = new TextBlock { Text = "Weak " + HeatWeakDb + "dB", FontSize = 16, Foreground = ThemeManager.Brush("TextBrush"), VerticalAlignment = VerticalAlignment.Center };
            var right = new TextBlock { Text = "+" + HeatStrongDb + "dB Strong", FontSize = 16, Foreground = ThemeManager.Brush("TextBrush"), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(left, Dock.Left);
            DockPanel.SetDock(right, Dock.Right);
            row.Children.Add(left);
            row.Children.Add(right);
            row.Children.Add(new Border { Background = grad, Height = 12, CornerRadius = new CornerRadius(3), Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            row.ToolTip = "The number beside each dot: how strong that station heard you.";
            return row;
        }

        private static readonly System.Collections.Generic.Dictionary<string, System.Windows.Media.Pen> _rings =
            new System.Collections.Generic.Dictionary<string, System.Windows.Media.Pen>();
        private static System.Windows.Media.Pen SourceRingPen(string source)
        {
            System.Windows.Media.Pen p;
            if (_rings.TryGetValue(source ?? string.Empty, out p)) return p;
            p = new System.Windows.Media.Pen(SpottedReport.BrushFor(source), 2);
            p.Freeze();
            _rings[source ?? string.Empty] = p;
            return p;
        }

        private static readonly System.Windows.Media.Pen SignalHalo = MakeHalo();
        private static System.Windows.Media.Pen MakeHalo()
        {
            var p = new System.Windows.Media.Pen(System.Windows.Media.Brushes.White, 2.5) { LineJoin = System.Windows.Media.PenLineJoin.Round };
            p.Freeze();
            return p;
        }
        private static System.Windows.Media.Brush FrozenA(byte a, byte r, byte g, byte b)
        {
            var br = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(a, r, g, b));
            br.Freeze();
            return br;
        }
        private static readonly System.Windows.Media.Brush SendingBrush = Frozen(0xFF, 0xC9, 0x57);   // the Msg buttons' "going out" orange

        private static System.Windows.Media.Brush Frozen(byte r, byte g, byte b)
        {
            var br = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
            br.Freeze();
            return br;
        }

        // THE LED, built like the main window's (FreqLedBezel): a dark box, the dim all-8 segments
        // behind, the live digits over them - MHz.kHz amber, the Hz white. Display only.
        private FrameworkElement BuildLed()
        {
            var font = new System.Windows.Media.FontFamily(new Uri("pack://application:,,,/HolyLogger;component/"), "./Fonts/#DSEG7 Classic");
            _ledGhost = new TextBlock
            {
                FontFamily = font, FontWeight = FontWeights.Bold, FontSize = 21,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right,
                Foreground = Frozen(0x1E, 0x15, 0x00),
            };
            _ledLive = new TextBlock
            {
                FontFamily = font, FontWeight = FontWeights.Bold, FontSize = 21,
                VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right,
            };
            var inside = new Grid { Margin = new Thickness(6, 3, 6, 3) };
            inside.Children.Add(_ledGhost);
            inside.Children.Add(_ledLive);
            return new Border
            {
                Background = Frozen(0x08, 0x08, 0x08),
                BorderBrush = Frozen(0x3A, 0x3A, 0x3A),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Frequency from the radio",
                Child = inside,
            };
        }

        // 145.275.000 like the main window's LED, or dashes with no live frequency.
        private void ShowLed(double hzValue)
        {
            string intPart, fracPart;
            if (hzValue > 0)
            {
                long hz = (long)Math.Round(hzValue);
                intPart = (hz / 1000000).ToString(CultureInfo.InvariantCulture) + " . "
                        + (hz / 1000 % 1000).ToString("D3", CultureInfo.InvariantCulture);
                fracPart = (hz % 1000).ToString("D3", CultureInfo.InvariantCulture);
            }
            else { intPart = "--- . ---"; fracPart = "---"; }
            string full = intPart + " . " + fracPart;
            // The unlit 8s always hold THREE MHz digits (his request, 2026-12-15), so 145 MHz fits and
            // the LED keeps one width on every band; the live digits are right-aligned over them.
            const string ghostFull = "888 . 888 . 888";
            var ghost = new System.Text.StringBuilder(ghostFull);
            _ledGhost.Inlines.Clear();
            _ledGhost.Inlines.Add(LedSpan(ghost.ToString(), null));
            _ledLive.Inlines.Clear();
            _ledLive.Inlines.Add(LedSpan(intPart + " . ", LedAmber));
            _ledLive.Inlines.Add(LedSpan(fracPart, LedWhite));
        }

        // As the main window's LedSpan: every space at half size, so a point sits in the middle of its gap.
        private System.Windows.Documents.Span LedSpan(string text, System.Windows.Media.Brush colour)
        {
            var span = new System.Windows.Documents.Span();
            if (colour != null) span.Foreground = colour;
            var digits = new System.Text.StringBuilder();
            foreach (char c in text)
            {
                if (c != ' ') { digits.Append(c); continue; }
                if (digits.Length > 0) { span.Inlines.Add(new System.Windows.Documents.Run(digits.ToString())); digits.Clear(); }
                span.Inlines.Add(new System.Windows.Documents.Run(" ") { FontSize = _ledLive.FontSize / 2 });
            }
            if (digits.Length > 0) span.Inlines.Add(new System.Windows.Documents.Run(digits.ToString()));
            return span;
        }

        private double _ledShown = -1;

        // Three times a second: the LED, CW lit while the radio is not on CW, CALL only on CW.
        // THE CW PART OF EACH BAND (his rule, 2026-12-15): CALL sends only there - the RBN skimmers
        // listen there, and the band plan keeps CW there. Edges from the official IARU Region 1 HF band
        // plan (effective 16 Oct 2020), its "CW" rows, max bandwidth 200 Hz; 6 m and 2 m from the IARU
        // Region 1 VHF band plan (Dec 2020), "Telegraphy". In kHz.
        private static readonly double[,] CwParts =
        {
            { 1810, 1838 }, { 3500, 3570 }, { 5351.5, 5354 }, { 7000, 7040 }, { 10100, 10130 },
            { 14000, 14070 }, { 18068, 18095 }, { 21000, 21070 }, { 24890, 24915 }, { 28000, 28070 },
            { 50000, 50100 }, { 144025, 144100 },
        };

        internal static bool InCwPart(double hz)
        {
            double khz = hz / 1000.0;
            for (int i = 0; i < CwParts.GetLength(0); i++)
                if (khz >= CwParts[i, 0] && khz <= CwParts[i, 1]) return true;
            return false;
        }

        private void UpdateRadio()
        {
            try
            {
                double hz = _radio?.FreqHz?.Invoke() ?? 0;
                if (hz != _ledShown) { _ledShown = hz; ShowLed(hz); }
                bool cat = _radio?.CatLive?.Invoke() ?? false;
                bool cw = _radio?.IsCw?.Invoke() ?? false;
                bool sending = _radio?.Sending?.Invoke() ?? false;
                _cwButton.IsEnabled = cat && !cw;
                bool inCwPart = InCwPart(hz);
                _callAllowed = (cw && inCwPart) || sending;
                _callButton.ToolTip = cw && hz > 0 && !inCwPart
                    ? "CALL works only in the CW part of the band. Right-click to change the text."
                    : "Send your CALL text at 20 WPM. Press again to stop. Right-click to change the text.";
                _callButton.Opacity = _callAllowed ? 1.0 : 0.45;
                // Always the menu pointer (right-click edits the text): the hand with the menu sign when a
                // click sends, the arrow with it when it does not. Setting a plain pointer here every 300 ms
                // wiped the sign off.
                _callButton.Cursor = _callAllowed ? RightClickHint.HandPointer : RightClickHint.Pointer;
                _callButton.Content = sending ? "STOP" : "CALL";
                if (sending) _callButton.Background = SendingBrush;
                else _callButton.ClearValue(Control.BackgroundProperty);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Right-click CALL: the text it sends. Macros like {MYCALL} work as in the Msg buttons.
        private void EditCallText()
        {
            try
            {
                // HIS OWN CALLSIGN IN THE BOX (his request, 2026-12-15): every user sees the text with
                // his station's callsign already in it. Saved back with {MYCALL} in its place, so it
                // follows the station if the callsign is changed later.
                string myCall = (_myCall ?? string.Empty).Trim().ToUpperInvariant();
                string stored = Properties.Settings.Default.SpottedCallText ?? string.Empty;
                var box = new TextBox
                {
                    Text = myCall.Length > 0 ? stored.Replace("{MYCALL}", myCall) : stored,
                    FontSize = 16,
                    CharacterCasing = CharacterCasing.Upper,
                    Margin = new Thickness(0, 6, 0, 12),
                    Padding = new Thickness(4, 3, 4, 3),
                };
                var dlg = new Window
                {
                    Title = "CALL text",
                    Owner = this,
                    Width = 560,
                    Height = 230,
                    MinWidth = 420,
                    MinHeight = 230,
                    FontSize = 16,
                    ShowInTaskbar = false,
                    ResizeMode = ResizeMode.CanResize,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = ThemeManager.Brush("WindowBg"),
                };
                var panel = new StackPanel { Margin = new Thickness(14) };
                panel.Children.Add(new TextBlock
                {
                    Text = "What CALL sends at 20 WPM.\nRBN needs CQ and your callsign.",
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = ThemeManager.Brush("TextBrush"),
                });
                panel.Children.Add(box);
                var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                var ok = new Button { Content = "OK", FontSize = 16, Padding = new Thickness(20, 5, 20, 5), Margin = new Thickness(0, 0, 8, 0), IsDefault = true };
                ok.Click += (s, e) => dlg.DialogResult = true;
                var cancel = new Button { Content = "Cancel", FontSize = 16, Padding = new Thickness(16, 5, 16, 5), IsCancel = true };
                row.Children.Add(ok);
                row.Children.Add(cancel);
                panel.Children.Add(row);
                dlg.Content = panel;
                dlg.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
                WindowBounds.Attach(dlg, "SpottedCallText");
                if (dlg.ShowDialog() == true)
                {
                    string text = box.Text.Trim();
                    if (myCall.Length > 0)
                        text = System.Text.RegularExpressions.Regex.Replace(text,
                            @"(?<![A-Z0-9/])" + System.Text.RegularExpressions.Regex.Escape(myCall) + @"(?![A-Z0-9/])", "{MYCALL}");
                    Properties.Settings.Default.SpottedCallText = text;
                    Properties.Settings.Default.Save();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private readonly ObservableCollection<SpottedReport> _reports;
        private readonly string _myCall;
        private readonly ListCollectionView _view;
        private readonly Func<HolyParser.LatLng?> _home;
        private readonly Image _map;
        private readonly TextBlock _mapNote;

        internal FrameworkElement WizWhat { get; private set; }
        internal FrameworkElement WizRadio { get; private set; }   // the frequency, CW and CALL row

        private const string MapHelp =
            "You are the red cross in the middle of the map.\n\n" +
            "Each dot is a station that heard you.\n\n" +
            "The ring round a dot shows where the report came from: blue Cluster, orange RBN, purple PSK Reporter.\n\n" +
            "The inside of the dot, and the number beside it, show how strong you were heard: blue weak, red strong. The colour bar under the map shows the scale.\n\n" +
            "Point at a dot to see its callsign and light its rows in the table. Point at a row to make its dot big.";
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
            public string Signal;   // "16 dB", or null (a cluster spot)
        }

        // The dots, their numbers and you, at their own size over the zoomed map.
        private void DrawDots()
        {
            try
            {
                if (_dotsImage == null) return;
                const double size = MapSize;
                var drawing = new System.Windows.Media.DrawingGroup();
                using (var dc = drawing.Open())
                {
                    // The whole square, so the picture lines up with the map; nothing outside it.
                    dc.PushClip(new System.Windows.Media.RectangleGeometry(new Rect(0, 0, size, size)));
                    dc.DrawRectangle(System.Windows.Media.Brushes.Transparent, null, new Rect(0, 0, size, size));

                    // THE DOT IN THE NUMBER'S COLOUR (his request, 2026-12-15): filled by strength, with
                    // a ring in the source's colour. A report with no signal is filled in the source's colour.
                    foreach (var d in _dots)
                    {
                        Point p = OnScreen(d.At);
                        double dbHere;
                        string sigNum = (d.Signal ?? string.Empty).Replace("dB", string.Empty).Trim();
                        var fill = double.TryParse(sigNum, NumberStyles.Float, CultureInfo.InvariantCulture, out dbHere)
                            ? HeatBrush(dbHere) : SpottedReport.BrushFor(d.Source);
                        dc.DrawEllipse(fill, SourceRingPen(d.Source), p, 6, 6);
                    }

                    // HOW STRONG EACH STATION HEARD YOU: "16dB" beside its dot, the "dB" small, coloured
                    // blue weak to red strong, a thin white edge round the letters (no box). After all
                    // the dots, so no dot covers a number.
                    double dpi = System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip;
                    foreach (var d in _dots)
                    {
                        if (d.Signal == null) continue;
                        Point p = OnScreen(d.At);
                        string number = d.Signal.Replace("dB", string.Empty).Trim();
                        double db;
                        var colour = double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out db)
                            ? HeatBrush(db) : (System.Windows.Media.Brush)System.Windows.Media.Brushes.Black;
                        var ft = new System.Windows.Media.FormattedText(number + "dB", CultureInfo.InvariantCulture,
                            FlowDirection.LeftToRight, new System.Windows.Media.Typeface("Segoe UI"), 16, colour, dpi);
                        ft.SetFontWeight(FontWeights.Bold);
                        ft.SetFontSize(11, number.Length, 2);
                        var at = new Point(p.X + 9, p.Y - ft.Height / 2);
                        if (at.X + ft.Width > size) at.X = p.X - 9 - ft.Width;   // no room on the right: left of the dot
                        var shape = ft.BuildGeometry(at);
                        dc.DrawGeometry(null, SignalHalo, shape);
                        dc.DrawGeometry(colour, null, shape);
                    }

                    // You: a red cross where home is.
                    var c = OnScreen(new Point(size / 2, size / 2));
                    dc.DrawLine(CrossPen, new Point(c.X - 7, c.Y), new Point(c.X + 7, c.Y));
                    dc.DrawLine(CrossPen, new Point(c.X, c.Y - 7), new Point(c.X, c.Y + 7));
                    dc.Pop();
                }
                drawing.Freeze();
                var image = new System.Windows.Media.DrawingImage(drawing);
                image.Freeze();
                _dotsImage.Source = image;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private Image _dotsImage;

        public SpottedWindow(ObservableCollection<SpottedReport> reports, string myCall, Func<HolyParser.LatLng?> home, SpottedRadio radio)
        {
            _reports = reports;
            _myCall = myCall ?? string.Empty;
            _home = home;
            _radio = radio;

            // The smallest size is the one he chose from the screen (2026-12-11): the narrow columns,
            // the whole map and its note under it.
            // Then wider (same day): with "Fed. Rep. of Germany" in Country the Remark column was cut
            // to "20 WPI". 1250 leaves Remark its 160 for "Locator KM08qr" and "19 WPM NCDXF B".
            Width = 1250;
            Height = 670;      // +37 for the weak-to-strong colour bar under the map (2026-12-15)
            MinWidth = 1250;
            MinHeight = 420;   // shorter than this the map is too small to read (was 670: the bottom row went out of sight)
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

            // The "?" used elsewhere in the program (orange, 34x34): what the map shows.
            var what = new Button
            {
                Content = "?", Width = 34, Height = 34, FontSize = 16, FontWeight = FontWeights.Bold,
                Cursor = System.Windows.Input.Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 0, 0, 8),
                ToolTip = "What the map shows",
            };
            what.SetResourceReference(StyleProperty, "OrangeActionButtonStyle");
            what.Click += (s, e) => HolyMessageBox.Show(MapHelp, "What the map shows", HolyMsgType.Info, this, 620);
            Grid.SetRow(what, 0);
            Grid.SetColumn(what, 0);   // over the table's top right corner (his request, 2026-12-15)
            root.Children.Add(what);
            WizWhat = what;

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
            // The UTC column wears the triangle while the list is in arrival order, newest on top
            // (his request, 2026-12-15). Clicking it brings that order back.
            var utcCol = Col("UTC", nameof(SpottedReport.TimeText), 80);
            var utcMark = new TextBlock { Width = 18, FontSize = 14, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            var utcHead = new StackPanel { Orientation = Orientation.Horizontal };
            utcHead.Children.Add(new TextBlock { Text = "UTC", VerticalAlignment = VerticalAlignment.Center });
            utcHead.Children.Add(utcMark);
            utcCol.Header = utcHead;
            utcHead.ToolTip = "Click for the newest on top.";
            SortHint.SetMark(utcMark, false);   // newest on top: down
            utcCol.HeaderStyle = SortHint.HandHeader(this, utcCol.HeaderStyle);
            utcCol.CanUserSort = true;
            grid.Columns.Add(utcCol);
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
            // SORT BY STRENGTH (his request, 2026-12-15): click the Signal header - strongest first, again
            // weakest first, a third time back to newest on top. Reports with no signal (cluster spots)
            // stay at the bottom either way. Only this column sorts: the list is newest-first otherwise.
            var signalCol = AutoCol("Signal", nameof(SpottedReport.Signal));
            signalCol.CanUserSort = true;
            // The sort triangle beside the word, in a space of its own that is always kept, so the
            // column does not jump when it shows (his request, 2026-12-15). The theme's header has
            // no triangle of its own. Down = strongest first, up = weakest first, none = newest first.
            var sortMark = new TextBlock { Width = 18, FontSize = 14, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            var signalHead = new StackPanel { Orientation = Orientation.Horizontal };
            signalHead.Children.Add(new TextBlock { Text = "Signal", VerticalAlignment = VerticalAlignment.Center });
            signalHead.Children.Add(sortMark);
            signalCol.Header = signalHead;
            signalHead.ToolTip = "Click to sort by strength.";
            SortHint.SetMark(sortMark, null);   // the black up-down arrow: it sorts
            signalCol.HeaderStyle = SortHint.HandHeader(this, signalCol.HeaderStyle);
            signalCol.SortMemberPath = nameof(SpottedReport.Signal);
            grid.Columns.Add(signalCol);
            grid.Sorting += (s, e) =>
            {
                e.Handled = true;
                if (e.Column != signalCol && e.Column != utcCol) return;
                var next = e.Column == utcCol ? (System.ComponentModel.ListSortDirection?)null
                         : signalCol.SortDirection == null ? System.ComponentModel.ListSortDirection.Descending
                         : signalCol.SortDirection == System.ComponentModel.ListSortDirection.Descending ? System.ComponentModel.ListSortDirection.Ascending
                         : (System.ComponentModel.ListSortDirection?)null;
                signalCol.SortDirection = next;
                SortHint.SetMark(sortMark, next == null ? (bool?)null : next == System.ComponentModel.ListSortDirection.Ascending);
                SortHint.SetMark(utcMark, next == null ? (bool?)false : null);
                _view.CustomSort = next == null ? null : new SignalOrder(next == System.ComponentModel.ListSortDirection.Descending);
            };
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Remark",
                Binding = new Binding(nameof(SpottedReport.Remark)),
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 160,
                CanUserSort = false,
            });
            Grid.SetRow(grid, 1);
            root.Children.Add(grid);
            Grid.SetColumnSpan(head, 2);

            // THE MAP (his idea, 2026-12-11): the polar map of the certificates page, you in the middle,
            // a dot for each station that heard you in its source's colour. The same tick boxes rule it.
            // THE EXPLANATION IS BEHIND THE "?" (his request, 2026-12-15): three lines of text under the
            // map took room from it. The map and its colour bar sit at the bottom, level with the table's
            // foot; the note below shows only when there is no map at all.
            // THE WINDOW CAN BE MADE SHORTER (his request, 2026-12-15): the show-row at the top and the
            // radio/buttons row at the bottom always stay in view; the table and the map give up the
            // height. The map shrinks inside a Viewbox (only down, never past its own size), its colour
            // bar stays full under it.
            var mapPanel = new Grid { Margin = new Thickness(12, 0, 0, 0), Width = MapSize };
            mapPanel.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            mapPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            mapPanel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _mapNote = new TextBlock
            {
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeManager.Brush("TextBrush"),
                Margin = new Thickness(0, 6, 0, 0),
                Visibility = Visibility.Collapsed,
            };
            var heatKey = BuildHeatKey();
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
            // DRAG, WHEEL ZOOM AND BACK HOME (his request, 2026-12-15), as on the main window's map:
            // the wheel zooms round the mouse, a drag moves the map, the home button puts it back to
            // you in the middle at full size. Only the picture moves; the big dot and the callsign
            // label are placed over it through OnScreen, so they keep their size.
            _map.RenderTransform = _mapMove;
            mapArea.ClipToBounds = true;
            mapArea.Children.Add(_map);
            _dotsImage = new Image { Width = MapSize, Height = MapSize, Stretch = System.Windows.Media.Stretch.Fill, IsHitTestVisible = false };
            mapArea.Children.Add(_dotsImage);
            mapArea.Children.Add(_overlay);
            mapArea.MouseWheel += (s, e) =>
            {
                Point m = e.GetPosition(mapArea);
                double z = Math.Max(1, Math.Min(MaxZoom, _zoom * (e.Delta > 0 ? 1.25 : 0.8)));
                // The map point under the mouse stays under the mouse.
                double mx = (m.X - _mapMove.Matrix.OffsetX) / _zoom, my = (m.Y - _mapMove.Matrix.OffsetY) / _zoom;
                SetMapView(z, m.X - mx * z, m.Y - my * z);
                e.Handled = true;
            };
            mapArea.MouseLeftButtonDown += (s, e) =>
            {
                if (_zoom <= 1) return;   // at full size there is nothing to move
                _dragFrom = e.GetPosition(mapArea);
                _dragStart = new Point(_mapMove.Matrix.OffsetX, _mapMove.Matrix.OffsetY);
                mapArea.CaptureMouse();
                mapArea.Cursor = System.Windows.Input.Cursors.SizeAll;
                e.Handled = true;
            };
            mapArea.MouseLeftButtonUp += (s, e) =>
            {
                if (_dragFrom == null) return;
                _dragFrom = null;
                mapArea.ReleaseMouseCapture();
                mapArea.Cursor = null;
            };
            mapArea.MouseMove += (s, e) =>
            {
                if (_dragFrom != null)
                {
                    Point m = e.GetPosition(mapArea);
                    SetMapView(_zoom, _dragStart.X + m.X - _dragFrom.Value.X, _dragStart.Y + m.Y - _dragFrom.Value.Y);
                    return;
                }
                HoverMapAt(e.GetPosition(mapArea));
            };
            _homeButton = new Button
            {
                Width = 30, Height = 26,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(4),
                Padding = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Back to home, full map",
                Visibility = Visibility.Collapsed,
                Background = Frozen(0x9F, 0xCB, 0xF5),
                BorderBrush = Frozen(0x4B, 0x76, 0xA0),
                Content = new System.Windows.Shapes.Path
                {
                    // The main map's home sign.
                    Data = System.Windows.Media.Geometry.Parse("M3,10.5 L12,3 L21,10.5 M5,9.5 L5,21 L10,21 L10,15 L14,15 L14,21 L19,21 L19,9.5"),
                    Stroke = Frozen(0x33, 0x33, 0x33), StrokeThickness = 2,
                    StrokeLineJoin = System.Windows.Media.PenLineJoin.Round, StrokeStartLineCap = System.Windows.Media.PenLineCap.Round, StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
                    Width = 16, Height = 16, Stretch = System.Windows.Media.Stretch.Uniform,
                },
            };
            _homeButton.Click += (s, e) => SetMapView(1, 0, 0);
            mapArea.Children.Add(_homeButton);
            mapArea.MouseLeave += (s, e) => { _hoverOnMap = null; ShowHighlight(); LightRowsOf(null); };
            var mapFit = new Viewbox
            {
                Child = mapArea,
                Stretch = System.Windows.Media.Stretch.Uniform,
                StretchDirection = StretchDirection.DownOnly,
                VerticalAlignment = VerticalAlignment.Bottom,
            };
            mapPanel.Children.Add(mapFit);
            Grid.SetRow(heatKey, 1);
            mapPanel.Children.Add(heatKey);
            Grid.SetRow(_mapNote, 2);
            mapPanel.Children.Add(_mapNote);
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

            // THE RADIO (his request, 2026-12-15), at the level of the two buttons, left to right:
            // the frequency on an LED like the main window's, CW, and CALL.
            // SPREAD UNDER THE TABLE (his request, 2026-12-15): the LED at the left, CALL centred under
            // the middle of the table, CW halfway between them. The row spans the table's column only.
            const double callWidth = 96;   // CALL and STOP the same width, so it never moves
            var radioRow = new Grid
            {
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 10, 0, 0),
            };
            radioRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            radioRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var leftHalf = new Grid();
            leftHalf.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            leftHalf.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var led = BuildLed();
            led.HorizontalAlignment = HorizontalAlignment.Left;
            leftHalf.Children.Add(led);
            radioRow.Children.Add(leftHalf);
            _cwButton = new Button
            {
                Content = "CW",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Padding = new Thickness(16, 5, 16, 5),
                // The Radio Control Panel's CW red, white letters (his request, 2026-12-15).
                Background = Frozen(0xD3, 0x2F, 0x2F),
                Foreground = System.Windows.Media.Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, callWidth / 2, 0),   // centred in the gap up to CALL's left edge
                ToolTip = "Put the radio on CW",
            };
            _cwButton.Click += (s, e) => { try { _radio?.SetCw?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); } };
            Grid.SetColumn(_cwButton, 1);
            leftHalf.Children.Add(_cwButton);
            _callButton = new Button
            {
                Content = "CALL",
                // The CW macro keys' own keycap - cyan face, darker edge (his request, 2026-12-15).
                Style = Application.Current?.TryFindResource("MsgButtonCwStyle") as Style,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Width = callWidth,
                Height = 36,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(-callWidth / 2, 0, 0, 0),   // its middle on the table's middle
                ToolTip = "Send your CALL text at 20 WPM. Press again to stop. Right-click to change the text.",
            };
            Grid.SetColumn(_callButton, 1);
            // Not IsEnabled = false when the radio is not on CW: a disabled button gets no right-click,
            // and the text must be editable at any time. It is greyed and a left click does nothing.
            _callButton.Click += (s, e) =>
            {
                if (!_callAllowed) return;
                try { _radio?.SendCall?.Invoke(this); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                UpdateRadio();
            };
            _callButton.MouseRightButtonUp += (s, e) => { e.Handled = true; EditCallText(); };
            RightClickHint.Mark(_callButton);   // the menu pointer: right-click edits the CALL text
            radioRow.Children.Add(_callButton);
            Grid.SetRow(radioRow, 2);
            Grid.SetColumn(radioRow, 0);   // under the table only, so its middle is the table's middle
            root.Children.Add(radioRow);
            WizRadio = radioRow;

            _radioTick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            _radioTick.Tick += (s, e) => UpdateRadio();
            Loaded += (s, e) => { UpdateRadio(); _radioTick.Start(); };
            Closed += (s, e) => _radioTick.Stop();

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
                    _mapNote.Visibility = Visibility.Visible;
                    return;
                }
                var home = homeOrNull.Value;
                const double size = MapSize;

                // ONLY THE MAP ZOOMS (his request, 2026-12-15): the map picture is one image, moved and
                // scaled by the zoom; the dots, numbers and cross are a second image drawn on top at
                // their own size (DrawDots), redrawn after every zoom or drag so close stations
                // separate as you zoom in instead of growing with the map.
                var drawing = new System.Windows.Media.DrawingGroup();
                using (var dc = drawing.Open())
                {
                    dc.DrawImage(PolarMapPainter.Map(home.Lat, home.Long, (int)size * 2), new Rect(0, 0, size, size));
                    dc.DrawEllipse(null, MapRimPen, new Point(size / 2, size / 2), size / 2 - 0.75, size / 2 - 0.75);
                }
                drawing.Freeze();
                var image = new System.Windows.Media.DrawingImage(drawing);
                image.Freeze();
                _map.Source = image;

                var drawn = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
                _dots.Clear();
                foreach (SpottedReport r in _view)
                {
                    if (!r.Lat.HasValue || !r.Lon.HasValue) continue;
                    if (!drawn.Add(r.Source + "|" + r.HeardBy)) continue;
                    Point p = PolarMapPainter.Project(r.Lat.Value, r.Lon.Value, home.Lat, home.Long, size);
                    if (!PolarMapPainter.Inside(p, size)) continue;
                    p.X += (Array.IndexOf(Sources, r.Source) - 1) * 4;   // Cluster left, RBN centre, PSK right
                    _dots.Add(new MapDot { At = p, Source = r.Source, HeardBy = r.HeardBy, Country = r.Country,
                                           Signal = string.IsNullOrWhiteSpace(r.Signal) ? null : r.Signal.Trim() });
                }
                DrawDots();
                _mapNote.Visibility = Visibility.Collapsed;
                _hoverOnMap = null;
                ShowHighlight();
                LightRowsOf(null);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The mouse on the map: the nearest dot within a few pixels gets its callsign shown. Every
        // dot at that same place is named - one skimmer heard by RBN and PSK Reporter, or two
        // stations in one country - so none hides behind another.
        private const double MaxZoom = 8;
        private readonly System.Windows.Media.MatrixTransform _mapMove = new System.Windows.Media.MatrixTransform();
        private double _zoom = 1;
        private Point? _dragFrom;
        private Point _dragStart;
        private Button _homeButton;

        // Where a map point is on the screen now, after the zoom and the drag.
        private Point OnScreen(Point p)
            => new Point(p.X * _zoom + _mapMove.Matrix.OffsetX, p.Y * _zoom + _mapMove.Matrix.OffsetY);

        // Zoom and place the map; it never leaves an empty edge (the map always fills its square).
        private void SetMapView(double zoom, double offX, double offY)
        {
            _zoom = zoom;
            double min = MapSize - MapSize * zoom;   // the furthest it may go left/up
            offX = Math.Max(min, Math.Min(0, offX));
            offY = Math.Max(min, Math.Min(0, offY));
            _mapMove.Matrix = new System.Windows.Media.Matrix(zoom, 0, 0, zoom, offX, offY);
            if (_homeButton != null) _homeButton.Visibility = zoom > 1.001 ? Visibility.Visible : Visibility.Collapsed;
            DrawDots();
            ShowHighlight();
        }

        private void HoverMapAt(Point m)
        {
            MapDot best = null;
            double bestD = 8 * 8;
            foreach (var d in _dots)
            {
                Point s = OnScreen(d.At);
                double dx = s.X - m.X, dy = s.Y - m.Y, dd = dx * dx + dy * dy;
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
                Point big = OnScreen(dot.At);
                Canvas.SetLeft(_bigDot, big.X - _bigDot.Width / 2);
                Canvas.SetTop(_bigDot, big.Y - _bigDot.Height / 2);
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
            Point at = OnScreen(dot.At);
            double x = at.X + 12, y = at.Y - h / 2;
            if (x + w > MapSize) x = at.X - 12 - w;            // no room on the right: to the left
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
            => new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = DataGridLength.Auto, CanUserSort = false };

        // Strongest (or weakest) first; no signal last; equal signals newest first.
        private sealed class SignalOrder : System.Collections.IComparer
        {
            private readonly bool _strongFirst;
            public SignalOrder(bool strongFirst) { _strongFirst = strongFirst; }

            private static double? Db(SpottedReport r)
            {
                double db;
                string n = (r?.Signal ?? string.Empty).Replace("dB", string.Empty).Trim();
                return double.TryParse(n, NumberStyles.Float, CultureInfo.InvariantCulture, out db) ? db : (double?)null;
            }

            public int Compare(object x, object y)
            {
                var a = x as SpottedReport; var b = y as SpottedReport;
                double? da = Db(a), db = Db(b);
                if (da.HasValue != db.HasValue) return da.HasValue ? -1 : 1;
                if (da.HasValue && da.Value != db.Value)
                    return _strongFirst ? db.Value.CompareTo(da.Value) : da.Value.CompareTo(db.Value);
                return (b?.TimeUtc ?? DateTime.MinValue).CompareTo(a?.TimeUtc ?? DateTime.MinValue);
            }
        }

        private static DataGridTextColumn Col(string header, string path, double width)
            => new DataGridTextColumn { Header = header, Binding = new Binding(path), Width = new DataGridLength(width), CanUserSort = false };
    }
}
