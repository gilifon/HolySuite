using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // THE QSO/HOUR GRAPH (his request, 2026-12-19): the last 24 hours, up to now. Opened by pressing the
    // Qso/Hour words on the status bar, and drawn again whenever that number is counted again - see
    // MainWindow.UpdateQsoRate, which hands over the QSO times.
    public class QsoRateWindow : Window
    {
        private readonly QsoRateGraph _graph = new QsoRateGraph();
        private readonly TextBlock _highest = new TextBlock { FontSize = 16, VerticalAlignment = VerticalAlignment.Center };

        public QsoRateWindow()
        {
            Title = "Qso/Hour";
            Width = 900;
            Height = 420;
            MinWidth = 480;
            MinHeight = 260;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Background = Brushes.White;     // white with black words in every theme (his wish, 2026-12-19)

            var title = new TextBlock { Text = "QSOs per hour, last 24 hours (UTC)", FontSize = 17, FontWeight = FontWeights.Bold };
            title.Foreground = Brushes.Black;
            _highest.Foreground = Brushes.Black;

            // Wraps under the title when the window is narrow.
            var head = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
            title.Margin = new Thickness(0, 0, 24, 0);
            head.Children.Add(title);
            head.Children.Add(_highest);
            DockPanel.SetDock(head, Dock.Top);

            var root = new DockPanel { Margin = new Thickness(14, 10, 14, 10) };
            root.Children.Add(head);
            root.Children.Add(_graph);
            Content = root;

            WindowBounds.Attach(this, "QsoRate");   // remembers its size and place
        }

        public void ShowTimes(IEnumerable<DateTime> qsoTimes, DateTime nowUtc)
        {
            int[] rates = QsoRateGraph.Rates(qsoTimes, nowUtc);
            int max = rates.Max();
            _highest.Text = max == 0
                ? "No QSOs in the last 24 hours"
                : "Highest: " + max + " at " + nowUtc.AddMinutes(Array.IndexOf(rates, max) - QsoRateGraph.Minutes)
                                                     .ToString("HH:mm", CultureInfo.InvariantCulture);
            _graph.Show(rates, nowUtc);
        }
    }

    // The graph itself: for every minute of the last 24 hours, how many QSOs were made in the 60 minutes
    // up to it. So its right end is always the number on the status bar.
    public class QsoRateGraph : FrameworkElement
    {
        public const int Minutes = 24 * 60;
        public const int UsualTop = 100;      // the top of the scale, unless he did better than that

        private const double Font = 16, LeftRoom = 42, TopRoom = 24, BottomRoom = 28, RightRoom = 12;

        private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x12, 0x9A, 0x35));   // his wish

        private int[] _rates = new int[Minutes + 1];
        private DateTime _now = DateTime.UtcNow;
        private double _mouseX = double.NaN;

        public QsoRateGraph()
        {
            ClipToBounds = true;
            MouseMove += (s, e) => { _mouseX = e.GetPosition(this).X; InvalidateVisual(); };
            MouseLeave += (s, e) => { _mouseX = double.NaN; InvalidateVisual(); };
        }

        // Entry i is the rate (i - Minutes) minutes from now; the last entry is now.
        internal static int[] Rates(IEnumerable<DateTime> qsoTimes, DateTime nowUtc)
        {
            // One QSO counts in every minute from the first mark at or after it until 60 minutes later:
            // +1 where it starts, -1 where it ends, then added up.
            var step = new int[Minutes + 2];
            foreach (DateTime t in qsoTimes)
            {
                if (t > nowUtc) continue;
                int from = Minutes - (int)Math.Floor((nowUtc - t).TotalMinutes);
                int to = from + 60;
                if (to <= 0) continue;
                step[Math.Max(0, from)]++;
                if (to <= Minutes) step[to]--;
            }
            var rates = new int[Minutes + 1];
            for (int i = 0, sum = 0; i <= Minutes; i++) { sum += step[i]; rates[i] = sum; }
            return rates;
        }

        internal static int TopOfScale(int[] rates) => Math.Max(UsualTop, rates.Max());

        public void Show(int[] rates, DateTime nowUtc)
        {
            _rates = rates;
            _now = nowUtc;
            InvalidateVisual();
        }

        private FormattedText Words(string s, Brush brush) =>
            new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                              new Typeface("Segoe UI"), Font, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        protected override void OnRender(DrawingContext dc)
        {
            // Something under the whole area, so the mouse is felt between the lines too.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

            double w = ActualWidth - LeftRoom - RightRoom, h = ActualHeight - TopRoom - BottomRoom;
            if (w < 50 || h < 30) return;
            double bottom = TopRoom + h, right = LeftRoom + w;

            Brush text = Brushes.Black, line = Green;
            var grid = new Pen(new SolidColorBrush(Color.FromRgb(0xDD, 0xDD, 0xDD)), 1);
            var axis = new Pen(text, 1.5);

            int top = TopOfScale(_rates);
            Func<double, double> x = minute => LeftRoom + w * minute / Minutes;
            Func<double, double> y = rate => bottom - h * rate / top;

            // The scale on the left: round steps, as close as the height allows, and always the top value.
            int stepY = new[] { 10, 20, 25, 50, 100, 200, 250, 500, 1000 }.FirstOrDefault(s => h * s / top >= 26);
            if (stepY == 0) stepY = top;
            for (int v = 0; v <= top; v += stepY)
            {
                if (v != top && y(v) - y(top) < 22) continue;   // would touch the top number
                ScaleLine(dc, v, y(v), right, grid, text);
            }
            if (top % stepY != 0) ScaleLine(dc, top, y(top), right, grid, text);

            // Round hours along the bottom.
            int stepH = new[] { 1, 2, 3, 4, 6, 12 }.First(s => s == 12 || w * s / 24 >= 58);
            DateTime start = _now.AddMinutes(-Minutes);
            DateTime midnight = _now.Date;      // the one midnight inside the last 24 hours
            for (DateTime t = start.Date; t <= _now; t = t.AddHours(stepH))
            {
                if (t < start) continue;
                double at = x((t - start).TotalMinutes);
                dc.DrawLine(grid, new Point(at, TopRoom), new Point(at, bottom + 4));
                FormattedText hour = Words(t.ToString("HH:mm", CultureInfo.InvariantCulture), text);
                dc.DrawText(hour, new Point(Keep(at - hour.Width / 2, hour.Width), bottom + 5));
            }

            // The graph: a green line on the white, and the axes.
            var edge = new StreamGeometry();
            using (StreamGeometryContext stroke = edge.Open())
            {
                stroke.BeginFigure(new Point(x(0), y(_rates[0])), false, false);
                for (int i = 1; i <= Minutes; i++) stroke.LineTo(new Point(x(i), y(_rates[i])), true, true);
            }
            dc.DrawLine(axis, new Point(LeftRoom, TopRoom), new Point(LeftRoom, bottom));
            dc.DrawLine(axis, new Point(LeftRoom, bottom), new Point(right, bottom));
            dc.DrawGeometry(null, new Pen(line, 3) { LineJoin = PenLineJoin.Round }, edge);

            // Midnight, over the graph so a busy night does not hide it.
            double mid = x((midnight - start).TotalMinutes);
            dc.DrawLine(new Pen(text, 2) { DashStyle = new DashStyle(new double[] { 3, 2 }, 0) },
                        new Point(mid, TopRoom), new Point(mid, bottom));
            bool pointing = !double.IsNaN(_mouseX) && _mouseX >= LeftRoom && _mouseX <= right;
            if (!pointing)
            {
                FormattedText name = Words("Midnight", text);
                dc.DrawText(name, new Point(Keep(mid - name.Width / 2, name.Width), 0));
                return;
            }

            // Under the mouse: the time and the number, on the line above the graph.
            int at2 = Math.Max(0, Math.Min(Minutes, (int)Math.Round((_mouseX - LeftRoom) / w * Minutes)));
            dc.DrawLine(new Pen(text, 1), new Point(x(at2), TopRoom), new Point(x(at2), bottom));
            dc.DrawEllipse(line, new Pen(Brushes.White, 2), new Point(x(at2), y(_rates[at2])), 5, 5);
            FormattedText said = Words(start.AddMinutes(at2).ToString("HH:mm", CultureInfo.InvariantCulture)
                                       + "  -  " + _rates[at2] + " Qso/Hour", text);
            said.SetFontWeight(FontWeights.Bold);
            dc.DrawText(said, new Point(Keep(x(at2) - said.Width / 2, said.Width), 0));
        }

        private void ScaleLine(DrawingContext dc, int value, double at, double right, Pen pen, Brush text)
        {
            dc.DrawLine(pen, new Point(LeftRoom, at), new Point(right, at));
            FormattedText number = Words(value.ToString(CultureInfo.InvariantCulture), text);
            dc.DrawText(number, new Point(LeftRoom - 8 - number.Width, at - number.Height / 2));
        }

        // Words near an edge stay whole.
        private double Keep(double left, double width) => Math.Max(0, Math.Min(left, ActualWidth - width));
    }
}
