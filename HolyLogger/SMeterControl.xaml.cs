using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HolyLogger
{
    // The radio's S meter: its value in words ("S7", "+20"), then a thin bar in two sections that show even with no
    // signal (his request, 2026-12-25): S1 to S9 pale green, over S9 pale red, filled with the strong colour as the
    // signal grows. A line at every S and every 10 dB. No numbers on the scale: no room for size 16.
    public partial class SMeterControl : UserControl
    {
        // The bar begins under the white of the RST S box, 1px inside its frame: under the frame itself it looked too far left (his eye). "S9" fits before it; "+35" is wider, so it
        // begins further left, the + standing out and its digits about where the S is.
        const double OverTextLeft = -8.7;
        const double BarLeft = 24, BarTop = 8, BarHeight = 8, LineTop = 4;
        static readonly Brush Green = Fixed(0x2E, 0x9E, 0x3F), Over = Fixed(0xD3, 0x2F, 0x2F),
                              PaleGreen = Fixed(0xBF, 0xE6, 0xC5), PaleOver = Fixed(0xF6, 0xC4, 0xC4),
                              TextGreen = Fixed(0x0B, 0x5D, 0x1E), TextOver = Fixed(0xC6, 0x1A, 0x1A);
        static Brush Fixed(byte r, byte g, byte b) { var brush = new SolidColorBrush(Color.FromRgb(r, g, b)); brush.Freeze(); return brush; }

        SMeterRadio _radio;
        int _value = -1;

        // THE STRONGEST SIGNAL OF THE CURRENT CALL (his rule, 2026-12-26). The level moves all the time, so the report
        // is the highest since the DX callsign was last typed or changed, or the QSO saved.
        readonly SMeterPeak _peak = new SMeterPeak();
        const string HowToUse = "S meter\nDouble-click to fill in RST S\nRight-click to reset the strongest signal";

        /// <summary>Double-clicked: write the report.</summary>
        internal event Action ReportWanted;

        public SMeterControl()
        {
            InitializeComponent();
            // It looks no different under the mouse, only the hand shows: he did not want a frame (2026-12-26).
            MouseDoubleClick += (s, e) =>
            {
                if (e.ChangedButton != System.Windows.Input.MouseButton.Left) return;
                e.Handled = true;
                ReportWanted?.Invoke();
            };
            // The tooltip is how he learns that the bar can be pressed (his request, 2026-12-26).
            ToolTip = HowToUse;
            ToolTipOpening += (s, e) =>
                ToolTip = HowToUse + (_radio == null || _peak.Value < 0 ? "" : "\nStrongest signal in this call: " + _radio.Text(_peak.Value));
        }

        // A strong station or a burst of noise in the middle of the contact counts as the strongest signal of the call,
        // and the report comes out too high. Right-click forgets it, and the measuring starts again (his request,
        // 2026-12-30). RST S is not touched: a report already there is his. No menu when nothing was measured.
        protected override void OnMouseRightButtonUp(System.Windows.Input.MouseButtonEventArgs e)
        {
            base.OnMouseRightButtonUp(e);
            ContextMenu menu = ResetMenu();
            if (menu == null) return;
            e.Handled = true;
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }

        internal ContextMenu ResetMenu()
        {
            if (_radio == null || _peak.Value < 0) return null;
            string strongest = _radio.Text(_peak.Value);
            var menu = new ContextMenu { Style = (Style)FindResource("HolyCtxMenu") };
            menu.Items.Add(new MenuItem
            {
                Style = (Style)FindResource("HolyCtxTitle"),
                Header = new TextBlock { Text = "Strongest signal in this call: " + strongest, FontSize = 16, Foreground = Brushes.Black, Margin = new Thickness(6, 2, 6, 4) }
            });
            var reset = new MenuItem { Style = (Style)FindResource("HolyCtxItemGo"), Header = "Reset it" };
            reset.Click += (s, e) =>
            {
                Log.Warn("S meter: the strongest signal (" + strongest + ") was reset by hand");
                _peak.Reset();
            };
            menu.Items.Add(reset);
            return menu;
        }

        internal void StartNewCall() { _peak.Reset(); }

        internal void Transmitting() { _peak.Transmitting(); }

        /// <summary>The report for the strongest signal of this call, or null when nothing was measured yet.</summary>
        internal string Report(bool voice) { return _radio == null || _peak.Value < 0 ? null : _radio.Report(_peak.Value, voice); }

        /// <summary>-1: the radio transmits or has not answered - an empty bar and no value.</summary>
        internal void Show(SMeterRadio radio, int value)
        {
            if (radio != _radio) _peak.Reset();         // another radio counts in other numbers
            _peak.Add(value, Environment.TickCount);
            if (radio == _radio && value == _value) return;
            _radio = radio; _value = value;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            Brush ink = Brushes.Black;      // always on the white plate, so never the theme's own light text colour
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));      // the tooltip, over all of it
            if (_radio == null || ActualWidth <= BarLeft) return;

            SMeterScale scale = _radio.Scale;
            double wide = ActualWidth - BarLeft, place = scale.PlaceOf(_value), green = Math.Min(place, SMeterScale.S9), s9 = wide * SMeterScale.S9;
            // A white plate behind the bar and its marks (his choice from a picture, 2026-12-28): they stand out on it.
            dc.DrawRectangle(Brushes.White, null, new Rect(BarLeft - 2, LineTop - 2, wide + 4, BarTop + BarHeight - LineTop + 4));
            dc.DrawRectangle(PaleGreen, null, new Rect(BarLeft, BarTop, s9, BarHeight));
            dc.DrawRectangle(PaleOver, null, new Rect(BarLeft + s9, BarTop, wide - s9, BarHeight));
            if (green > 0) dc.DrawRectangle(Green, null, new Rect(BarLeft, BarTop, wide * green, BarHeight));
            if (place > green) dc.DrawRectangle(Over, null, new Rect(BarLeft + wide * green, BarTop, wide * (place - green), BarHeight));
            for (int i = 0; i < scale.Values.Length; i++)
            {
                double at = SMeterScale.PlaceOfMark(i), top = SMeterScale.IsLong(i) ? LineTop : LineTop + 2;
                dc.DrawRectangle(i > 9 ? Over : ink, null, new Rect(BarLeft + Math.Min(Math.Round(wide * at), wide - 1), top, 1, BarTop - top));
            }
            // S9, where the two sections meet: a line through the whole bar.
            dc.DrawRectangle(ink, null, new Rect(BarLeft + Math.Round(s9), LineTop, 1, BarTop + BarHeight - LineTop));

            var face = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
            string value = _radio.Text(_value);
            // Dark green for S0 to S9, red for +5 and up (his request).
            var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 16, value.StartsWith("+", StringComparison.Ordinal) ? TextOver : TextGreen, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(text, new Point(value.StartsWith("+", StringComparison.Ordinal) ? OverTextLeft : 0, 0));
        }
    }

    // The highest reading since Reset. OmniRig tells that the radio transmits up to about a second late, and some radios
    // give their POWER in the same answer then, so a reading counts for good only when no transmitting followed it at once.
    internal sealed class SMeterPeak
    {
        const int SureAfterMs = 1500;
        readonly System.Collections.Generic.Queue<Tuple<int, int>> _fresh = new System.Collections.Generic.Queue<Tuple<int, int>>();
        int _sure = -1;

        public int Value { get { return _fresh.Aggregate(_sure, (max, r) => Math.Max(max, r.Item2)); } }

        public void Reset() { _fresh.Clear(); _sure = -1; }

        public void Transmitting() { _fresh.Clear(); }

        public void Add(int value, int nowMs)
        {
            while (_fresh.Count > 0 && unchecked(nowMs - _fresh.Peek().Item1) >= SureAfterMs) _sure = Math.Max(_sure, _fresh.Dequeue().Item2);
            if (value >= 0) _fresh.Enqueue(Tuple.Create(nowMs, value));
        }
    }

    // What a radio answers at S0 to S9 and at +10 to +60 dB. On the bar S0 to S9 is the left half, as on a radio's own meter.
    internal sealed class SMeterScale
    {
        public const double S9 = 0.5;
        public int[] Values;

        public static SMeterScale Of(int[] s, int[] over) { return new SMeterScale { Values = s.Concat(over).ToArray() }; }
        public static double PlaceOfMark(int i) { return i <= 9 ? i / 18.0 : S9 + (i - 9) / 12.0; }
        public static bool IsLong(int i) { return i % 2 == 1; }        // S1, S3 ... S9, +20, +40, +60

        /// <summary>0 to 1 along the bar.</summary>
        public double PlaceOf(int value)
        {
            if (value <= Values[0]) return 0;
            for (int i = 1; i < Values.Length; i++)
                if (value <= Values[i])
                    return PlaceOfMark(i - 1) + (PlaceOfMark(i) - PlaceOfMark(i - 1)) * (value - Values[i - 1]) / (Values[i] - Values[i - 1]);
            return 1;
        }
    }

    // WHICH RADIOS TELL THEIR S METER OVER CAT, AND HOW (his request, 2026-12-25: no bar for a radio that does not).
    //
    // KEEP IN STEP with the list in Help\UserManual.md, "Radios with the S meter".
    // A radio not on this list gets no bar: it has no such command (IC-706, IC-706MKII, IC-725 to 738, IC-756, IC-775,
    // TS-440 ...), or how it answers was not established (older Yaesus, TenTec, FlexRadio, the programs that act as a
    // radio). The questions and the S9 points are those of the Hamlib library, which many programs read these radios
    // with. Where Hamlib has no measured S9 for an Icom (IC-718, 910, 9100, R9500) the usual Icom 0 / 120 / 241 is used,
    // so there the bar is close and not exact. Only the three Icoms of Radio Setup were checked in their books.
    internal sealed class SMeterRadio
    {
        public bool Icom;
        public string Ask;              // as AskRadio wants it
        public int Digits;              // of the value: Yaesu 3, Kenwood and Elecraft 4; 0 for one byte
        public SMeterScale Scale;
        string[] _names;

        static readonly SMeterScale UsualIcom = Even(0, 120, 241);
        static readonly SMeterScale OldIcom = SMeterScale.Of(new[] { 46, 54, 64, 76, 84, 94, 104, 113, 123, 133 }, new[] { 144, 156, 170, 181, 192, 204 });
        static readonly SMeterScale Yaesu = SMeterScale.Of(new[] { 0, 12, 27, 40, 55, 65, 80, 95, 112, 130 }, new[] { 150, 172, 190, 220, 240, 255 });

        // The first that fits is taken, so a longer name stands before a shorter one that begins it.
        static readonly SMeterRadio[] All =
        {
            I(OldIcom, "IC706MKIIG", "IC703"),
            I(SMeterScale.Of(new[] { 0, 21, 37, 51, 64, 77, 87, 96, 107, 120 }, new[] { 125, 129, 133, 138, 142, 146 }), "IC746"),
            I(Even(0, 116, 247), "IC756PRO"),
            I(SMeterScale.Of(new[] { 0, 11, 21, 34, 50, 59, 75, 93, 103, 124 }, new[] { 145, 160, 183, 204, 222, 246 }), "IC7600"),
            I(Even(0, 124, 246), "IC7410"),
            I(SMeterScale.Of(new[] { 37, 52, 61, 72, 86, 95, 109, 124, 128, 146 }, new[] { 166, 186, 199, 225, 233, 255 }), "ICR75"),
            I(SMeterScale.Of(new[] { 0, 10, 32, 46, 62, 82, 98, 112, 124, 134 }, new[] { 156, 177, 192, 211, 228, 238 }), "ICR8500"),
            I(UsualIcom, "IC7300", "IC7610", "IC705", "IC9700", "IC7100", "IC7000", "IC7200", "IC7700", "IC7760", "IC7800", "IC7850", "IC7851",
                         "IC718", "IC9100", "IC910", "ICR9500", "X6200", "G90", "XIEGUG90"),
            T("SM0;", 3, Even(10, 125, 240), "FT450"),
            T("SM0;", 3, SMeterScale.Of(new[] { 17, 25, 34, 51, 68, 85, 102, 119, 136, 160 }, new[] { 176, 192, 208, 223, 239, 255 }), "FTDX101"),
            T("SM0;", 3, Yaesu, "FT891", "FT710", "FT991", "FT950", "FT2000", "FT2K", "FT9000", "FTDX9000", "FTDX5000", "FTDX1200", "FTDX3000", "FTDX10"),
            // One byte, its low half 0 to 15: S0 to S9, then 10 dB each.
            new SMeterRadio { Ask = "00 00 00 00 E7|1", Digits = 0, Scale = SMeterScale.Of(Enumerable.Range(0, 10).ToArray(), Enumerable.Range(10, 6).ToArray()),
                              _names = new[] { "FT817", "FT818", "FT857", "FT897" } },
            T("SM0;", 4, Even(0, 11, 20), "TS480"),
            T("SM0;", 4, Even(0, 15, 30), "TS590", "TS2000"),
            T("SM0;", 4, Even(0, 35, 70), "TS990"),
            T("SM;", 4, Even(0, 35, 70), "TS890"),
            T("SM;", 4, Even(0, 15, 30), "TS870", "TS850", "TS690", "TS570"),
            T("SM;", 4, Even(0, 6, 15), "K2", "K3", "K4", "KX2", "KX3"),
        };

        static SMeterRadio I(SMeterScale scale, params string[] names) { return new SMeterRadio { Icom = true, Ask = "15 02|2", Scale = scale, _names = names }; }
        static SMeterRadio T(string ask, int digits, SMeterScale scale, params string[] names) { return new SMeterRadio { Ask = ask, Digits = digits, Scale = scale, _names = names }; }

        static SMeterScale Even(int s0, int s9, int over60)
        {
            return SMeterScale.Of(Enumerable.Range(0, 10).Select(i => (int)Math.Round(s0 + i * (s9 - s0) / 9.0)).ToArray(),
                                          Enumerable.Range(1, 6).Select(i => (int)Math.Round(s9 + i * (over60 - s9) / 6.0)).ToArray());
        }

        /// <summary>How this radio is asked, or null when it gets no bar.</summary>
        public static SMeterRadio For(string rigType)
        {
            string key = RadioName.VoiceModelKey(rigType);
            return All.FirstOrDefault(r => r._names.Any(n => key.StartsWith(n, StringComparison.Ordinal)));
        }

        /// <summary>The value in the radio's answer - "SM0095", "15 02 01 20", or one byte "07" - or null when it is not one.</summary>
        public int? ValueIn(string answer)
        {
            if (answer == null) return null;
            int v;
            if (Icom)
                return answer.StartsWith("15 02 ", StringComparison.Ordinal) && int.TryParse(answer.Substring(6).Replace(" ", ""), NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : (int?)null;
            if (Digits == 0)
                return answer.Length == 2 && int.TryParse(answer, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out v) ? v & 15 : (int?)null;
            string start = Ask.TrimEnd(';');
            return answer.StartsWith(start, StringComparison.Ordinal) && answer.Length >= start.Length + Digits
                && int.TryParse(answer.Substring(start.Length, Digits), NumberStyles.None, CultureInfo.InvariantCulture, out v) ? v : (int?)null;
        }

        /// <summary>The RST for this value (his rule, 2026-12-26): 57 or 59+15 on voice; 579 with a tone, and never a plus there.</summary>
        public string Report(int value, bool voice)
        {
            string s = Text(value);
            string over = s.StartsWith("+", StringComparison.Ordinal) ? s : "";
            string strength = over.Length > 0 ? "9" : s == "S0" ? "1" : s.Substring(1);        // there is no report 50
            return "5" + strength + (voice ? over : "9");
        }

        /// <summary>"S7" up to S9; over it only the "+20" (his request - there is no room for both).</summary>
        public string Text(int value)
        {
            if (value < 0) return "";
            double place = Scale.PlaceOf(value);
            int over = (int)Math.Round((place - 0.5) * 24) * 5;            // in steps of 5 dB
            return over > 0 ? "+" + over : "S" + Math.Min(9, (int)Math.Round(place * 18));
        }
    }
}
