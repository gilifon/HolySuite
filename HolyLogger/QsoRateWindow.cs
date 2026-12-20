using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using HolyParser;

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

        public void ShowTimes(IEnumerable<DateTime> qsoTimes, DateTime nowUtc, string myLocator)
        {
            int[] rates = QsoRateGraph.Rates(qsoTimes, nowUtc);
            int max = rates.Max();
            _highest.Text = max == 0
                ? "No QSOs in the last 24 hours"
                : "Highest: " + max + " at " + nowUtc.AddMinutes(Array.IndexOf(rates, max) - QsoRateGraph.Minutes)
                                                     .ToString("HH:mm", CultureInfo.InvariantCulture);
            _graph.Show(rates, nowUtc, myLocator);
        }
    }

    // The graph itself: for every minute of the last 24 hours, how many QSOs were made in the 60 minutes
    // up to it. So its right end is always the number on the status bar.
    public class QsoRateGraph : FrameworkElement
    {
        public const int Minutes = 24 * 60;
        // DAY AND NIGHT BEHIND THE LINE (his request, 2026-12-20): pale yellow by day, pale blue by night, at his
        // own square. No square set: white, as it was.
        private static readonly Color DayColor = Color.FromRgb(0xFF, 0xF6, 0xD0), NightColor = Color.FromRgb(0xCB, 0xD8, 0xEE);
        private const int SunEvery = 5;       // minutes between two looks at the sun

        public const int UsualTop = 100;      // the top of the scale, unless he did better than that

        private const double Font = 16, LeftRoom = 42, TopRoom = 24, BottomRoom = 28, RightRoom = 12;

        private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x12, 0x9A, 0x35));   // his wish

        private int[] _rates = new int[Minutes + 1];
        private DateTime _now = DateTime.UtcNow;
        private double[] _sun;                // the sun's height in degrees, every SunEvery minutes; null: no square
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

        public void Show(int[] rates, DateTime nowUtc, string myLocator)
        {
            _rates = rates;
            _now = nowUtc;
            _sun = null;
            if (MaidenheadLocator.IsValidLocator(myLocator))
            {
                LatLng home = MaidenheadLocator.LocatorToLatLng(myLocator);
                _sun = new double[Minutes / SunEvery + 1];
                for (int i = 0; i < _sun.Length; i++)
                    _sun[i] = SunHeight(nowUtc.AddMinutes(i * SunEvery - Minutes), home.Lat, home.Long);
            }
            InvalidateVisual();
        }

        // How high the sun stands, in degrees, below 0 under the horizon. The short formula of the Astronomical
        // Almanac, good to a minute or so at sunrise and sunset.
        internal static double SunHeight(DateTime utc, double lat, double lon)
        {
            const double Rad = Math.PI / 180;
            double n = (utc - new DateTime(2000, 1, 1, 12, 0, 0)).TotalDays;
            double g = (357.528 + 0.9856003 * n) * Rad;
            double along = (280.460 + 0.9856474 * n + 1.915 * Math.Sin(g) + 0.020 * Math.Sin(2 * g)) * Rad;
            double tilt = (23.439 - 0.0000004 * n) * Rad;
            double up = Math.Asin(Math.Sin(tilt) * Math.Sin(along));
            double right = Math.Atan2(Math.Cos(tilt) * Math.Sin(along), Math.Cos(along));
            double turned = (280.46062 + 360.98564737 * n + lon) * Rad - right;
            return Math.Asin(Math.Sin(lat * Rad) * Math.Sin(up)
                             + Math.Cos(lat * Rad) * Math.Cos(up) * Math.Cos(turned)) / Rad;
        }

        // Sunrise and sunset: the top edge of the sun on the horizon, as the almanacs count it.
        internal const double SunUp = -0.833;

        // 1 by day, 0 by night, and between them while it gets light or dark (the sun down to 6 degrees under).
        internal static double Daylight(double sunHeight) =>
            Math.Max(0, Math.Min(1, (sunHeight + 6) / (SunUp + 6)));

        private void DrawDayAndNight(DrawingContext dc, Rect area)
        {
            var colors = new GradientStopCollection(_sun.Length);
            for (int i = 0; i < _sun.Length; i++)
                colors.Add(new GradientStop(NightColor + (DayColor - NightColor) * (float)Daylight(_sun[i]),
                                            (double)i / (_sun.Length - 1)));
            dc.DrawRectangle(new LinearGradientBrush(colors, 0), null, area);
        }

        // "Day" and "Night" above their parts, in the middle of each and clear of the word Midnight.
        private void NameDayAndNight(DrawingContext dc, double w, double wordLeft, double wordRight, Brush text)
        {
            for (int from = 0, i = 1; i <= _sun.Length; i++)
            {
                bool day = _sun[from] > SunUp;
                if (i < _sun.Length && _sun[i] > SunUp == day) continue;

                double left = LeftRoom + w * from / (_sun.Length - 1);
                double right = LeftRoom + w * Math.Min(i, _sun.Length - 1) / (_sun.Length - 1);
                from = i;
                if (wordLeft < right && wordRight > left)
                {
                    if (wordLeft - left > right - wordRight) right = wordLeft; else left = wordRight;
                }
                FormattedText name = Words(day ? "Day" : "Night", text);
                if (right - left >= name.Width + 16) dc.DrawText(name, new Point((left + right - name.Width) / 2, 0));
                if (from >= _sun.Length) return;
            }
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
            // See-through black: the same light gray on the white, and seen on the two colours too.
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(0x22, 0, 0, 0)), 1);
            if (_sun != null) DrawDayAndNight(dc, new Rect(LeftRoom, TopRoom, w, h));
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

            // The graph: a green line, and the axes.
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
            FormattedText name = Words("Midnight", text);
            double nameAt = Keep(mid - name.Width / 2, name.Width);
            dc.DrawText(name, new Point(nameAt, 0));
            if (_sun != null) NameDayAndNight(dc, w, nameAt, nameAt + name.Width, text);

            if (double.IsNaN(_mouseX) || _mouseX < LeftRoom || _mouseX > right) return;

            // THE NUMBER RIDES ON THE GREEN LINE (his request, 2026-12-20), with its time under it - it used to
            // stand above the graph, away from where he is looking.
            int at2 = Math.Max(0, Math.Min(Minutes, (int)Math.Round((_mouseX - LeftRoom) / w * Minutes)));
            var spot = new Point(x(at2), y(_rates[at2]));
            dc.DrawLine(new Pen(text, 1), new Point(spot.X, TopRoom), new Point(spot.X, bottom));
            dc.DrawEllipse(line, new Pen(Brushes.White, 2), spot, 5, 5);

            FormattedText number = Words(_rates[at2].ToString(CultureInfo.InvariantCulture), text);
            number.SetFontSize(24);
            number.SetFontWeight(FontWeights.Bold);
            FormattedText time = Words(start.AddMinutes(at2).ToString("HH:mm", CultureInfo.InvariantCulture), text);
            var size = new Size(Math.Max(number.Width, time.Width) + 16, number.Height + time.Height + 6);
            Point place = BesideTheLine(spot, size, new Rect(LeftRoom, TopRoom, w, h),
                at => y(_rates[Math.Max(0, Math.Min(Minutes, (int)Math.Round((at - LeftRoom) / w * Minutes)))]));
            dc.DrawRoundedRectangle(Brushes.White, new Pen(line, 2), new Rect(place, size), 5, 5);
            dc.DrawText(number, new Point(place.X + (size.Width - number.Width) / 2, place.Y + 2));
            dc.DrawText(time, new Point(place.X + (size.Width - time.Width) / 2, place.Y + 2 + number.Height));
        }

        // Above the line, high enough that no part of the line under the box is covered (his request, 2026-12-20).
        // No room up there: below the line; and where it climbs from bottom to top, moved aside just enough.
        // lineAt: how high on the screen the line is, at a place across it.
        internal static Point BesideTheLine(Point spot, Size size, Rect area, Func<double, double> lineAt)
        {
            const double Gap = 12;
            Func<double, double> inside = left => Math.Max(area.Left, Math.Min(left, area.Right - size.Width));
            double middle = inside(spot.X - size.Width / 2);

            for (double aside = 0; aside <= size.Width * 2; aside += 2)
                foreach (double left in new[] { inside(middle - aside), inside(middle + aside) })
                {
                    double highest = double.MaxValue, lowest = double.MinValue;
                    double to = Math.Min(area.Right, left + size.Width + 3);
                    for (double at = Math.Max(area.Left, left - 3); at <= to; at++)
                    {
                        double line = lineAt(at);
                        highest = Math.Min(highest, line);
                        lowest = Math.Max(lowest, line);
                    }
                    if (highest - Gap - size.Height >= area.Top) return new Point(left, highest - Gap - size.Height);
                    if (lowest + Gap + size.Height <= area.Bottom) return new Point(left, lowest + Gap);
                }

            // A line jumping up and down all over: nowhere is free.
            double top = spot.Y - Gap - size.Height;
            return new Point(middle, top >= area.Top ? top : Math.Min(spot.Y + Gap, area.Bottom - size.Height));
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
