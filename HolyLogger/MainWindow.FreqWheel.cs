using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // Tuning with the mouse wheel over the frequency display: the wheel zones, the digit marks, and
    // sending the new frequency to the radio.
    public partial class MainWindow
    {
        private void FreqLed_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            _ledZoneX = e.GetPosition(FreqLedLive).X;
            TuneRigByWheel(e, _ledWheel, LedStepUnderPointer(_ledZoneX.Value));
        }

        // offsetKhz: how far the display under the pointer stands above the radio's dial. 0 but for the
        // satellite receive frequency (SatRx_PreviewMouseWheel): the steps are counted on what is shown.
        private void TuneRigByWheel(System.Windows.Input.MouseWheelEventArgs e, FrequencyWheel wheel, double step, double offsetKhz = 0)
        {
            // NOT HANDLED UNTIL THERE IS SOMETHING TO DO. Marking the event handled first meant that in
            // Manual mode, or with CAT off, the wheel was swallowed here and never reached whatever it
            // would otherwise have scrolled - the wheel simply stopped working on the window.
            //
            // MANUAL MODE IS NOT A REASON TO REFUSE. It says the LOG takes its frequency from the
            // operator rather than from the radio - it does not say the radio is unreachable, and the
            // Radio Control Panel has always tuned in manual mode. Refusing here made the wheel work in
            // one window and not the other, for no reason the operator could see.
            if (!Properties.Settings.Default.EnableOmniRigCAT) return;
            if (OmniRigEngine == null || Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE) return;

            // Chase DX with split on: the wheel is locked, so the listening frequency is not moved by mistake.
            if (WheelLockedForChaseDx()) { e.Handled = true; return; }

            double khz;
            try { khz = (double)Rig.RxHz() / 1000.0; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return; }

            // Inside the band and no further: the edges of whatever band the radio is in now.
            var band = RadioPanelPresets.BandFor(khz);
            double lowKhz = band != null ? band.LowKhz : 0;
            double highKhz = band != null ? band.HighKhz : 0;

            double? target = NextWithOffset(wheel, khz, e.Delta, step, lowKhz, highKhz, offsetKhz);
            if (target == null) return;

            e.Handled = true;   // the radio is being tuned: the wheel belongs to us for this notch
            QueueWheelTune(LimitWheelForIAmDx(target.Value));
        }

        private static double? NextWithOffset(FrequencyWheel wheel, double khz, int delta, double step,
                                              double lowKhz, double highKhz, double offsetKhz)
        {
            double? target = wheel.Next(khz + offsetKhz, delta, step, lowKhz > 0 ? lowKhz + offsetKhz : 0,
                                        highKhz > 0 ? highKhz + offsetKhz : 0);
            return target == null ? (double?)null : Math.Round(target.Value - offsetKhz, 3);
        }

        // In manual mode (and whenever CAT is off) the LED is hidden and this white box stands in its
        // place. The wheel works on it too, but it moves only the number the operator is going to log -
        // never the radio. Its base is what the BOX says, not what the radio says: in manual mode the
        // box is the one the operator is working with, and the two need not agree.
        private readonly FrequencyWheel _noCatWheel = new FrequencyWheel();

        private void FreqNoCat_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (TB_FreqNoCat == null) return;

            // An empty or half-typed box has no frequency to step from: only a settled one (no '_').
            if (!NoCatWheelReady()) return;
            string shown = TB_FreqNoCat.Text ?? string.Empty;

            // MHz.kHz.Hz: the LAST dot divides kHz from Hz, as on the LED - 1 kHz to its left, 0.1 kHz
            // to its right.
            int dot = shown.LastIndexOf('.');
            double step = 1.0;
            if (dot >= 0)
            {
                try
                {
                    Rect dotRect = TB_FreqNoCat.GetRectFromCharacterIndex(dot);
                    if (e.GetPosition(TB_FreqNoCat).X > dotRect.Right) step = 0.1;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            if (!MoveNoCatByWheel(e, _noCatWheel, step)) return;

            // The digits just moved under the pointer; the band moves with them.
            _noCatZoneX = e.GetPosition(TB_FreqNoCat).X;
            ShowNoCatWheelZone();
        }

        // A settled frequency - or, in satellite mode, one typed in full: there the digits are what they
        // read as before Enter too.
        private bool NoCatWheelReady()
        {
            return (_noCatEntry.IsComplete || (SatelliteRxShowing && _noCatEntry.ShownHz > 0))
                   && (TB_FreqNoCat.Text ?? string.Empty).IndexOf('_') < 0;
        }

        // offsetKhz as in TuneRigByWheel. False when there was nothing to move.
        private bool MoveNoCatByWheel(System.Windows.Input.MouseWheelEventArgs e, FrequencyWheel wheel, double step, double offsetKhz = 0)
        {
            double khz = _noCatEntry.ShownHz / 1000.0;
            var band = RadioPanelPresets.BandFor(khz);
            double lowKhz = band != null ? band.LowKhz : 0;
            double highKhz = band != null ? band.HighKhz : 0;

            double? target = NextWithOffset(wheel, khz, e.Delta, step, lowKhz, highKhz, offsetKhz);
            if (target == null) return false;

            e.Handled = true;

            _noCatEntry.Load((long)Math.Round(target.Value * 1000.0));
            // The logged frequency and the Band box follow the number. No band question: the wheel
            // stays inside the band it started in.
            CommitFreqNoCat(askAboutBand: false);

            // NEVER THE RADIO. This box is on screen in Manual mode or with CAT off, and Manual means
            // the operator's number and the radio go their own ways: the radio's knob does not move
            // this box, so this box does not move the radio either. It used to tune the radio as well
            // when one was connected; he ruled that out (2026-11-26).
            return true;
        }

        /// <summary>
        /// Where the number stands on the LED: the x it starts at, the x of the decimal point's right
        /// edge, and the x it ends at. False when there is no point on show and so nothing to divide.
        ///
        /// The LED is right-aligned inside a fixed width, so where the point sits on screen depends on
        /// how many digits the frequency has. The text is measured as it is actually drawn - same font,
        /// same size, same screen - rather than guessed at from character counts, which a seven-segment
        /// font with its narrow dot would get wrong.
        /// </summary>
        private bool LedTextBounds(out double start, out double split, out double end)
        {
            return LedTextBounds(FreqLedLive, out start, out split, out end);
        }

        private bool LedTextBounds(TextBlock led, out double start, out double split, out double end)
        {
            start = split = end = 0;

            if (led == null) return false;

            // Read from the runs themselves: the display is built of Inlines, and TextBlock.Text does
            // not reliably give their text back (measured empty in a test window, 2026-10-01).
            string text = string.Concat(LedRuns(led.Inlines).Select(r => r.Text));
            // The LAST point: the display reads MHz.kHz.Hz, and the wheel divides at kHz/Hz.
            int dot = text.LastIndexOf('.');
            if (dot < 0) return false;

            double dpi = VisualTreeHelper.GetDpi(led).PixelsPerDip;
            var typeface = new Typeface(led.FontFamily, led.FontStyle,
                                        led.FontWeight, led.FontStretch);

            double whole = Measure(text, typeface, led.FontSize, dpi);
            // The space after the point goes with it, as it does in the kHz run PaintLedDigits colours.
            int cut = dot + 1;
            while (cut < text.Length && text[cut] == ' ') cut++;
            double uptoDot = Measure(text.Substring(0, cut), typeface, led.FontSize, dpi);

            // Right-aligned: the text ends at the right edge, so it begins that far back from it.
            start = led.ActualWidth - whole;
            split = start + uptoDot;
            end = start + whole;
            return true;
        }

        /// <summary>
        /// Which digits the pointer is over on the LED: 1 kHz to the left of the decimal point, 0.1 kHz
        /// to the right of it - the display is read the way the radio's own dial is, the digit you are
        /// pointing at being the one that moves.
        /// </summary>
        private double LedStepUnderPointer(double x)
        {
            try
            {
                double start, split, end;
                if (!LedTextBounds(out start, out split, out end)) return 1.0;

                return x > split ? 0.1 : 1.0;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return 1.0;
        }

        // Every Run on the LED in order, through the Spans LedSpan wraps them in.
        private static IEnumerable<System.Windows.Documents.Run> LedRuns(System.Windows.Documents.InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is System.Windows.Documents.Run run) yield return run;
                else if (inline is System.Windows.Documents.Span span)
                    foreach (var inner in LedRuns(span.Inlines)) yield return inner;
            }
        }

        private double Measure(string text, Typeface typeface, double fontSize, double pixelsPerDip)
        {
            var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                                       typeface, fontSize, System.Windows.Media.Brushes.Black,
                                       pixelsPerDip);
            // Spaces are drawn at half size on the LED (MainWindow.LedSpan), so measured that way too.
            for (int i = 0; i < text.Length; i++)
                if (text[i] == ' ') ft.SetFontSize(FreqLedLive.FontSize / 2, i, 1);
            return ft.WidthIncludingTrailingWhitespace;
        }

        // -- WHICH HALF THE WHEEL WOULD MOVE -------------------------------------
        //
        // The step depends on which side of the decimal point the pointer is, and nothing said so: the
        // operator had to roll the wheel to find out which half he was on. So the half under the
        // pointer wears a band of the EditFieldBg yellow while the mouse is over the number - here on
        // the LED, on the white box that stands in its place in manual mode, and on the Radio Control
        // Panel's box, all three reading the same rule.

        // Where the pointer was last seen, in the coordinates of the number it is over, or null when
        // the mouse is not over it. Kept because the digits move under a still mouse: a reading comes
        // in from the radio, the right-aligned text grows or shrinks a digit, and the band has to be
        // redrawn over what is now standing there.
        private double? _ledZoneX;
        private double? _noCatZoneX;

        private void FreqLed_MouseMove(object sender, MouseEventArgs e)
        {
            _ledZoneX = e.GetPosition(FreqLedLive).X;
            ShowLedWheelZone();
        }

        private void FreqLed_MouseLeave(object sender, MouseEventArgs e)
        {
            _ledZoneX = null;
            ShowLedWheelZone();
        }

        private void FreqNoCat_MouseMove(object sender, MouseEventArgs e)
        {
            _noCatZoneX = e.GetPosition(TB_FreqNoCat).X;
            ShowNoCatWheelZone();
        }

        private void FreqNoCat_MouseLeave(object sender, MouseEventArgs e)
        {
            _noCatZoneX = null;
            ShowNoCatWheelZone();
        }

        /// <summary>Repaints both bands after the number - or the state of the radio - changed.</summary>
        internal void RefreshFreqZoneMarks()
        {
            ShowLedWheelZone();
            ShowNoCatWheelZone();
            ShowSatRxWheelZone();
        }

        /// <summary>
        /// The band on the LED. It shows only when a notch would actually do something: CAT on, the
        /// rig online, the LED itself on show and the inline editor closed - the very conditions
        /// FreqLed_PreviewMouseWheel tunes under.
        /// </summary>
        private void ShowLedWheelZone()
        {
            if (FreqLedZoneMark == null) return;

            try
            {
                bool wheelTunes = _ledZoneX != null
                                  && FreqLedBezel != null && FreqLedBezel.Visibility == Visibility.Visible
                                  && Properties.Settings.Default.EnableOmniRigCAT
                                  && OmniRigEngine != null && Rig != null
                                  && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;

                // CHASE DX WITH SPLIT ON: THE WHEEL IS LOCKED, AND THE LED MUST NOT PROMISE OTHERWISE
                // (his point, 2026-12-04). The plain arrow in place of the scroll pointer, no band
                // under the digits, and a tooltip that says why. Looked at only while the mouse is
                // over the LED, which is the only time any of the three can be seen.
                if (wheelTunes)
                {
                    bool locked = WheelLockedForChaseDx();
                    // The LED answers a right-click, so each pointer is the one with the small menu sign.
                    FreqLedBezel.Cursor = RightClickHint.With(locked ? Cursors.Arrow : Cursors.ScrollNS);
                    FreqLedBezel.ToolTip = locked
                        ? "Split is on (Chase DX): the mouse wheel is locked here"
                        : "Frequency from the radio — roll the mouse wheel to move the radio 1 kHz";
                    if (locked) wheelTunes = false;
                }

                double start, split, end;
                if (!wheelTunes || !LedTextBounds(out start, out split, out end))
                {
                    HideLedZone();
                    return;
                }

                bool fraction = _ledZoneX.Value > split;
                double left = fraction ? split : start;
                double right = fraction ? end : split;

                if (right - left <= 0)
                {
                    HideLedZone();
                    return;
                }

                FreqLedZoneMark.Margin = new Thickness(left, 0, 0, 0);
                FreqLedZoneMark.Width = right - left;
                FreqLedZoneMark.Visibility = Visibility.Visible;
                PaintLedDigits(fraction);   // the digits now standing on the band go black
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                HideLedZone();
            }
        }

        /// <summary>The band goes out and the digits go back to their own colours.</summary>
        private void HideLedZone()
        {
            FreqLedZoneMark.Visibility = Visibility.Collapsed;
            PaintLedDigits(null);
        }

        /// <summary>
        /// The digits standing on the yellow band go black - amber and soft white are both unreadable
        /// on it. Which half turns needs no measuring: the display is built as two runs divided at the
        /// decimal point, the very line the band is drawn on. Null puts both back to their own colour.
        /// </summary>
        private void PaintLedDigits(bool? fraction)
        {
            if (FreqLedLive == null) return;

            try
            {
                // Spans since the half-size spaces (LedSpan); the digits inside take the span's colour.
                var runs = FreqLedLive.Inlines.OfType<System.Windows.Documents.Span>().ToList();
                if (runs.Count == 0) return;

                // The kHz run first, the Hz run second - the blank display ("-------.---") has only
                // the one, and then there is nothing to divide.
                runs[0].Foreground = fraction == false ? LedOverBandBrush : LedAmberBrush;
                if (runs.Count > 1)
                    runs[1].Foreground = fraction == true ? LedOverBandBrush : LedWhiteBrush;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>
        /// The band on the white box that stands in the LED's place in manual mode, and whenever CAT
        /// is off. Its wheel steps by what the BOX says, so an empty or half-typed box marks nothing:
        /// there is no number there to step from.
        /// </summary>
        private void ShowNoCatWheelZone()
        {
            if (FreqNoCatZoneMark == null) return;

            try
            {
                if (_noCatZoneX == null || TB_FreqNoCat == null
                    || FreqNoCatBezel == null || FreqNoCatBezel.Visibility != Visibility.Visible)
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                // Only a settled frequency has digits to step: not the empty places, not one being typed.
                string text = TB_FreqNoCat.Text ?? string.Empty;
                if (!NoCatWheelReady())
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                // The text may have been set a moment ago, in this same call stack: without this the
                // character rectangles are still the ones of the frequency before last.
                TB_FreqNoCat.UpdateLayout();

                Rect first = TB_FreqNoCat.GetRectFromCharacterIndex(0);
                Rect last = TB_FreqNoCat.GetRectFromCharacterIndex(text.Length - 1, true);
                if (first.IsEmpty || last.IsEmpty)
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                // Divided at the LAST point (kHz / Hz), the line the wheel's step changes at.
                int dot = text.LastIndexOf('.');
                double? split = dot < 0 ? (double?)null : TB_FreqNoCat.GetRectFromCharacterIndex(dot).Right;
                bool fraction = split != null && _noCatZoneX.Value > split.Value;

                double left = fraction ? split.Value : first.Left;
                double right = split == null ? last.Right : (fraction ? last.Right : split.Value);

                if (right - left <= 0)
                {
                    FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                FreqNoCatZoneMark.Margin = new Thickness(left, 0, 0, 0);
                FreqNoCatZoneMark.Width = right - left;
                FreqNoCatZoneMark.Visibility = Visibility.Visible;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                FreqNoCatZoneMark.Visibility = Visibility.Collapsed;
            }
        }

        // ---- the wheel's own way to the radio ------------------------------------------------
        //
        // WHY THE WHEEL DOES NOT GO THROUGH TuneRadioToKhz. That path is written for a jump to a spot:
        // it reads the rig's mode, WRITES the mode, writes the frequency, and then polls GetRxFrequency
        // up to eight times over a second to make sure the radio arrived. Perfectly right for one press
        // of a band button - and ruinous ten times a second, which is what a spun wheel asks for. A ten
        // notch spin cost ten mode writes, ten frequency writes and up to eighty readback polls, and the
        // radio ended up chasing a queue of commands long after the wheel had stopped.
        //
        // This path carries one thing to the radio: the newest frequency. No mode is written (the wheel
        // never changes the mode), nothing is polled back (OmniRig reports the new frequency on its own
        // ParamsChange, which is what draws the LED anyway), and while the wheel is being spun at most
        // one command goes out every 50 ms - always the LATEST target, never a backlog of stale ones.

        private DispatcherTimer _wheelSendTimer;
        private double _wheelPendingKhz;
        private DateTime _wheelSentAtUtc;

        // Rig.WriteableParams over COM, asked once per rig rather than once per notch. Cleared whenever
        // the rig or its status changes, which is the only time the answer can differ.
        private int _writeableParamsCache = -1;

        internal void ForgetWriteableParams()
        {
            _writeableParamsCache = -1;
            _typeRead = null;       // the radio's name too (RigTypeSoon)
        }

        /// <summary>
        /// A wheel notch's worth of tuning: kept until the next send slot, so a fast spin costs one
        /// command per 50 ms instead of one per notch.
        /// </summary>
        internal void QueueWheelTune(double khz)
        {
            if (khz <= 0) return;

            _wheelPendingKhz = khz;

            double sinceLast = (DateTime.UtcNow - _wheelSentAtUtc).TotalMilliseconds;
            if (sinceLast >= 50)
            {
                SendWheelTune();
                return;
            }

            if (_wheelSendTimer == null)
            {
                _wheelSendTimer = new DispatcherTimer(DispatcherPriority.Send)
                {
                    Interval = TimeSpan.FromMilliseconds(50)
                };
                _wheelSendTimer.Tick += (s, e) =>
                {
                    _wheelSendTimer.Stop();
                    SendWheelTune();
                };
            }

            if (!_wheelSendTimer.IsEnabled) _wheelSendTimer.Start();
        }

        private void SendWheelTune()
        {
            double khz = _wheelPendingKhz;
            _wheelPendingKhz = 0;
            if (khz <= 0) return;

            if (!Properties.Settings.Default.EnableOmniRigCAT || Rig == null
                || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                return;
            }

            _wheelSentAtUtc = DateTime.UtcNow;
            long frequencyHz = (long)Math.Round(khz * 1000.0);

            try
            {
                if (_writeableParamsCache < 0) _writeableParamsCache = (int)Rig.WriteableParams;

                if ((_writeableParamsCache & PM_FREQ) != 0) Rig.SetHz(true, frequencyHz);
                else if ((_writeableParamsCache & PM_FREQA) != 0) Rig.SetHz(false, frequencyHz);
                else return;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                _writeableParamsCache = -1;   // ask again next time; the rig may have gone
                return;
            }

            // The LED moves NOW, not when the radio gets round to answering. OmniRig polls the rig on
            // its own interval - half a second on many .ini files - and a display that only caught up
            // then made the wheel feel broken. ShowRigParams overwrites this with the radio's own word
            // as soon as it arrives, so nothing here can survive being wrong.
            try
            {
                // With the satellite shift, as ShowRigParams writes it: without it both displays jumped to
                // the radio's own dial for a moment at every notch.
                double shownMhz = frequencyHz / 1000000.0
                                  + (Properties.Settings.Default.IsSatelliteMode ? Properties.Settings.Default.SatelliteShift : 0);
                TB_Frequency.Text = shownMhz.ToString("###0.000000", CultureInfo.InvariantCulture);
                UpdateFreqLed();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>
        /// The one way the panel and the LED move the radio: a frequency in kHz, and the mode it
        /// should be in - or null for "leave the mode alone", which is what the wheel asks for.
        /// </summary>
        internal async void TuneRadioToKhz(double khz, string mode, string widthColumn = null)
        {
            if (khz <= 0) return;

            if (!Properties.Settings.Default.EnableOmniRigCAT || Rig == null
                || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                UpdateRadioPanel();   // the panel says so itself; no dialog to dismiss
                return;
            }

            long frequencyHz = (long)Math.Round(khz * 1000.0);
            string wanted = string.IsNullOrWhiteSpace(mode)
                ? (GetNormalizedRigMode() ?? "SSB")
                : mode.Trim().ToUpperInvariant();

            // Same mapping the cluster and the log use, so SSB below 10 MHz is LSB and above it USB.
            int? rigMode = MapClusterModeToRigMode(wanted, frequencyHz / 1000000.0);
            // No mode asked for ("leave the mode alone") is not HolyLogger changing the mode, so no width.
            await TryTuneRigFrequencyAsync(frequencyHz, (OmniRig.RigParamX)(rigMode ?? PM_SSB_U),
                                           sendSpectrumWidth: !string.IsNullOrWhiteSpace(mode), widthColumn: widthColumn);

            UpdateRadioPanel();
        }
    }
}
