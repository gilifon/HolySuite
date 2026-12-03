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
    // Live Scale: the fixed center line at the radio's frequency, the list that scrolls under it, dragging
    // and the mouse wheel.
    public partial class MainWindow
    {
        // ── Live Scale ─────────────────────────────────────────────────────────────────────────────

        // The horizontal reference line (+ live frequency readout). The overlay fills the table area; the
        // inner "band" strip is positioned by PositionClusterCenterLine at the exact vertical center of the
        // ROWS viewport (excluding the column headers and scrollbars), and re-positioned on every resize.
        // Non-hit-test so the spots underneath stay clickable. Hidden until Live Scale is engaged.
        private FrameworkElement BuildClusterCenterLine()
        {
            var container = new Grid { IsHitTestVisible = false, Visibility = Visibility.Collapsed };

            // Two thin parallel lines, one row height apart (the strip's Height is kept at the measured
            // row height by ScrollClusterLiveScale), framing the on-frequency row instead of striking
            // through it — the station text between them stays fully readable.
            var band = new Grid { Height = 24, VerticalAlignment = VerticalAlignment.Top };

            var topLine = new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromRgb(0xE0, 0x00, 0x00)),
                SnapsToDevicePixels = true,
                UseLayoutRounding = true,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            band.Children.Add(topLine);

            var bottomLine = new Border
            {
                Height = 1,
                Background = new SolidColorBrush(Color.FromRgb(0xE0, 0x00, 0x00)),
                SnapsToDevicePixels = true,
                UseLayoutRounding = true,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            band.Children.Add(bottomLine);

            var freqText = new TextBlock
            {
                Text = string.Empty,
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0xE0, 0x00, 0x00)),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 22, 0),   // clear of the vertical scrollbar
                Padding = new Thickness(6, 1, 6, 1)
            };
            band.Children.Add(freqText);

            container.Children.Add(band);

            clusterCenterLine = container;
            clusterCenterLineBand = band;
            clusterCenterLineFreqText = freqText;
            return container;
        }

        // Puts the line at exactly the middle height of the rows area (the frame where the spots are
        // printed): finds the grid's ScrollContentPresenter — which excludes the column-header band and
        // the scrollbars — and aligns the strip's center to its vertical center. Cheap; safe to call often.
        private void PositionClusterCenterLine()
        {
            if (clusterCenterLine == null || clusterCenterLineBand == null || clusterSpotsGrid == null) return;
            if (clusterCenterLine.Visibility != Visibility.Visible) return;
            var rows = FindVisualChild<ScrollContentPresenter>(clusterSpotsGrid);
            if (rows == null || rows.ActualHeight <= 0) return;
            double centerY;
            try { centerY = rows.TransformToVisual(clusterCenterLine).Transform(new Point(0, rows.ActualHeight / 2.0)).Y; }
            catch { return; }
            double top = Math.Max(0, centerY - clusterCenterLineBand.Height / 2.0);
            if (Math.Abs(clusterCenterLineBand.Margin.Top - top) > 0.5)
                clusterCenterLineBand.Margin = new Thickness(0, top, 0, 0);
        }

        // Restart the debounce that reveals the Live Scale readout band. The band stays HIDDEN until the
        // table has stopped resizing for the interval, so it is only ever shown already-centered — no
        // startup flash at the top of the table while the window is still laying out.
        private void StartCenterLineRevealDebounce()
        {
            if (_centerLineRevealTimer == null)
            {
                _centerLineRevealTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(400)
                };
                _centerLineRevealTimer.Tick += (s, e) => { _centerLineRevealTimer.Stop(); RevealCenterLineNow(); };
            }
            _centerLineRevealTimer.Stop();
            _centerLineRevealTimer.Start();
        }

        private void RevealCenterLineNow()
        {
            if (!clusterLiveScaleOn || clusterCenterLineBand == null) return;

            var rows = FindVisualChild<ScrollContentPresenter>(clusterSpotsGrid);
            if (rows == null || rows.ActualHeight <= 0)
            {
                StartCenterLineRevealDebounce();   // layout still not ready — wait a little longer
                return;
            }

            PositionClusterCenterLine();   // final centered position
            ScrollClusterLiveScale();      // align the VFO row to it
            clusterCenterLineBand.Visibility = Visibility.Visible;
            _centerLineRevealed = true;
        }

        // Toggles the "Latest report per callsign+band" view (remembered across sessions) and refreshes.
        private void ToggleClusterLatestPerCallsign()
        {
            clusterLatestPerCallsignOn = !clusterLatestPerCallsignOn;
            Properties.Settings.Default.ClusterLatestPerCallsign = clusterLatestPerCallsignOn;
            try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (clusterLatestBtn != null)
                clusterLatestBtn.Style = MakeClusterBandFilterBtnStyle(clusterLatestPerCallsignOn);
            RefreshClusterVisibleSpots();

            // The toggle rebuilds the ENTIRE row set at once, so under Live Scale every row has to
            // re-layout before the scroll engine can measure a row height. Reset its retry budget and
            // re-align after layout, or it parks on the blank top spacer (looks like "no spots").
            if (clusterLiveScaleOn)
            {
                clusterLiveScaleAlignRetries = 0;
                Dispatcher.BeginInvoke(new Action(UpdateClusterLiveScale), System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        // Toggles Live Scale on/off: engages Active band + frequency sort (highest at top), shows the
        // center line and locks manual scroll/sort; turning off restores the previous mode + sort.
        private void ToggleClusterLiveScale(bool userInitiated = true)
        {
            // Engaging needs a valid active band: out of band there are no active-band spots, so turning
            // on would just present an empty list. On a CLICK, refuse with an explanation. On the silent
            // auto-restore of a remembered state, engage anyway — the red "out of band" label and the
            // empty table explain themselves, and spots appear as soon as the radio re-enters a band.
            if (!clusterLiveScaleOn && userInitiated)
            {
                string band = TB_Band != null ? (TB_Band.Text ?? string.Empty).Trim() : string.Empty;
                if (band.Length == 0)
                {
                    HolyMessageBox.ShowWarning(
                        "Live Scale needs the radio on a valid ham band.\n\n" +
                        "The current frequency is outside every band, so there is no active band to show. " +
                        "Tune inside a band (e.g. 14.200) and press Live Scale again.",
                        "Live Scale", clusterWindow);
                    return;
                }
            }

            clusterLiveScaleOn = !clusterLiveScaleOn;

            // The pointer may already be sitting over the table, where no MouseMove is coming to
            // correct it - so the cursor is put right here, as the switch is thrown.
            SetClusterListCursor(ClusterIdleCursor());

            // Live Scale is a remembered state: reopening the cluster (or restarting the program)
            // restores it.
            Properties.Settings.Default.ClusterLiveScaleOn = clusterLiveScaleOn;
            SettingsFlush.RequestSave();

            if (clusterLiveScaleOn)
            {
                // Snapshot what to restore later: band-filter mode + the user's current sort.
                clusterPreLiveScaleBandFilterMode = Properties.Settings.Default.ClusterBandFilterMode ?? "PreSelected";
                var v0 = GetClusterSpotsView();
                if (v0 != null)
                    foreach (var sd in v0.SortDescriptions)
                        if (sd.PropertyName != "IsNeededCountry")
                        {
                            clusterPreLiveScaleSortMember = sd.PropertyName;
                            clusterPreLiveScaleSortDir = sd.Direction;
                            break;
                        }

                ApplyClusterBandFilterMode("Active", false);   // engage Active band (don't overwrite the saved preference)
                ApplyClusterLiveScaleSort();                    // frequency, highest at top
                SetClusterLiveScaleScrollSetup(true);           // program owns the scroll from here
                if (clusterCenterLine != null) clusterCenterLine.Visibility = Visibility.Visible;
                // Keep the readout band HIDDEN until the table layout has settled, so it never flashes at
                // the top of the table while the window is still growing on startup.
                if (clusterCenterLineBand != null) clusterCenterLineBand.Visibility = Visibility.Hidden;
                _centerLineRevealed = false;
                UpdateClusterLiveScale();                       // readout + first alignment
                Dispatcher.BeginInvoke(new Action(PositionClusterCenterLine),
                    System.Windows.Threading.DispatcherPriority.Loaded);
                StartCenterLineRevealDebounce();                // reveal the band only once sizes stop changing
            }
            else
            {
                _centerLineRevealTimer?.Stop();
                _centerLineRevealed = false;
                SetClusterLiveScaleScrollSetup(false);          // unlock scroll/sort, drop the spacers
                if (clusterCenterLine != null) clusterCenterLine.Visibility = Visibility.Collapsed;
                ApplyClusterBandFilterMode(clusterPreLiveScaleBandFilterMode ?? "PreSelected", false);
                var v1 = GetClusterSpotsView();
                if (v1 != null) ApplyClusterSort(v1, clusterPreLiveScaleSortMember, clusterPreLiveScaleSortDir);
            }

            if (clusterLiveScaleBtn != null)
                clusterLiveScaleBtn.Style = MakeClusterBandFilterBtnStyle(clusterLiveScaleOn);
        }

        private System.Windows.Data.ListCollectionView GetClusterSpotsView()
        {
            if (clusterSpotsDataGrid == null) return null;
            return System.Windows.Data.CollectionViewSource.GetDefaultView(clusterSpotsDataGrid.ItemsSource)
                   as System.Windows.Data.ListCollectionView;
        }

        // Pure frequency order (highest at top). NO needed-country pin, since Live Scale's position -> frequency
        // mapping requires a strictly monotonic frequency order.
        private void ApplyClusterLiveScaleSort()
        {
            var view = GetClusterSpotsView();
            if (view == null) return;
            using (view.DeferRefresh())
            {
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new System.ComponentModel.SortDescription("FreqMhz", System.ComponentModel.ListSortDirection.Descending));
            }
            if (clusterSpotsDataGrid != null)
            {
                foreach (var col in clusterSpotsDataGrid.Columns) col.SortDirection = null;
                if (clusterFreqColumn != null) clusterFreqColumn.SortDirection = System.ComponentModel.ListSortDirection.Descending;
            }
        }

        // Refreshes the readout on the line and re-aligns the table to the current VFO. Runs on every
        // frequency change AND after every spot refresh (both via UpdateClusterFrequencyHighlight), so
        // knob turns and newly arriving spots both keep the line truthful.
        private void UpdateClusterLiveScale()
        {
            if (!clusterLiveScaleOn || clusterCenterLine == null) return;

            double vfoMhz = 0;
            double.TryParse((TB_Frequency.Text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out vfoMhz);
            if (clusterCenterLineFreqText != null)
                clusterCenterLineFreqText.Text = vfoMhz > 0
                    ? vfoMhz.ToString("0.000", CultureInfo.InvariantCulture) + " MHz"
                    : string.Empty;

            ScrollClusterLiveScale();
        }

        // Locks/unlocks the table for Live Scale: while on, the PROGRAM owns the scroll position — the
        // wheel is blocked, the vertical scrollbar is hidden, and column sorting is disabled (the scale
        // requires strict frequency order). Off restores everything, including virtualized scrolling.
        private void SetClusterLiveScaleScrollSetup(bool on)
        {
            if (clusterSpotsDataGrid == null) return;
            clusterSpotsDataGrid.CanUserSortColumns = !on;
            ScrollViewer.SetVerticalScrollBarVisibility(clusterSpotsDataGrid, on ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto);
            clusterSpotsDataGrid.PreviewMouseWheel -= ClusterLiveScale_BlockWheel;
            if (on)
            {
                clusterSpotsDataGrid.PreviewMouseWheel += ClusterLiveScale_BlockWheel;
            }
            else
            {
                _clusterScaleShift.Y = 0;
                System.Windows.Controls.VirtualizingPanel.SetScrollUnit(clusterSpotsDataGrid, System.Windows.Controls.ScrollUnit.Item);
            }
        }

        // WHERE THE SCALE IS SCROLLED TO, AS IF A VIEWPORT-HIGH SPACE SAT ABOVE AND BELOW THE ROWS.
        // Live Scale needs that space so the first and last spot can reach the line and the list can
        // slide away past them. It used to be real: a margin on the rows panel, with the grid scrolling
        // by pixels as plain content - but that switches off the grid's row virtualization, so EVERY
        // spot of the band was built and laid out again on every spot refresh and every scroll. With
        // Live Scale open the CW decoder's waterfall arrived 30-60 ms late on most frames (2026-10-02,
        // measured in its frame log: smooth all afternoon, jumpy from the moment Live Scale opened).
        // Now the grid scrolls by pixels WITH virtualization (only the visible rows exist), and the
        // part of the offset beyond the real scroll range is a shift of the rows panel instead.
        double _clusterScalePad = 0;
        readonly TranslateTransform _clusterScaleShift = new TranslateTransform();

        private double ClusterScaleOffset(ScrollViewer sv)
        {
            return _clusterScalePad + sv.VerticalOffset - _clusterScaleShift.Y;
        }

        private void SetClusterScaleOffset(ScrollViewer sv, double offset)
        {
            double inRows = offset - _clusterScalePad;
            double real = Math.Max(0, Math.Min(inRows, sv.ScrollableHeight));
            sv.ScrollToVerticalOffset(real);
            double shift = -(inRows - real);
            if (Math.Abs(_clusterScaleShift.Y - shift) > 0.01) _clusterScaleShift.Y = shift;
        }

        // A row that exists - with virtualization only the visible rows do, so row 0 may not.
        private double ClusterRealizedRowHeight()
        {
            if (clusterLiveScaleRowsHost == null) return 0;
            foreach (UIElement child in clusterLiveScaleRowsHost.Children)
                if (child is DataGridRow row && row.ActualHeight > 0) return row.ActualHeight;
            return 0;
        }

        private void ClusterLiveScale_BlockWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            e.Handled = true;   // no manual scrolling while Live Scale is on
        }

        // The Live Scale engine: scrolls the table so the current VFO frequency sits exactly on the center
        // line. Between two spots the position interpolates proportionally with frequency (so the table
        // moves fast across a 1 kHz gap and slowly across a 20 kHz gap — every row is one row tall
        // regardless of its frequency distance). Beyond the highest/lowest spot it extrapolates using the
        // list's average spacing, letting the whole list slide away off-screen. Full-viewport spacer
        // margins on the ROWS panel (never the grid itself — the column headers must not move) give the
        // scroll range needed for all of that.
        // Turning the wheel over the Live Scale list moves the radio exactly as turning it over the LED
        // does, in whole kHz - the same class decides what a notch is worth, so the first notch tidies
        // an odd frequency up to the whole kHz in the direction of the turn. The list follows, because
        // it follows the VFO.
        private readonly FrequencyWheel _clusterWheel = new FrequencyWheel();

        private void ClusterSpots_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            // Not in the ordinary list, and not while a band-hover preview has turned the table back
            // into one: there the wheel scrolls, as it always has.
            if (!clusterLiveScaleOn || _clusterBandHoverActive) return;

            // NOT HANDLED UNTIL THERE IS SOMETHING TO DO. Handling it up here swallowed the wheel in
            // Manual mode and with CAT off, where there is no radio to tune - and Live Scale's own
            // ClusterLiveScale_BlockWheel is still on this grid to keep the list from scrolling away
            // from the VFO, so nothing is needed from us for that.
            // The same question the pointer asks - see CanTuneRadioByWheel.
            if (!CanTuneRadioByWheel()) return;

            // NOT OVER THE COLUMN HEADINGS. They are a row of buttons that sort and are dragged to
            // reorder - not part of the list - and they carry the plain arrow, so tuning the radio from
            // there would be the pointer saying one thing and the wheel doing another.
            if (FindVisualParent<System.Windows.Controls.Primitives.DataGridColumnHeader>(
                    e.OriginalSource as DependencyObject) != null) return;

            // NOT OVER THE DX CALLSIGN. That cell wears the hand, and a wheel that tuned the radio
            // from under a hand would be two different promises in one place. The rest of the row -
            // the spotter's callsign with it - is the wheel's.
            // (Only while it wears the hand - while the list can be dragged it wears the drag pointer.)
            DataGridCell under = FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject);
            if (under != null && under.Column == clusterDxColumn && !ClusterDragCanStart()) return;

            double khz;
            try { khz = (double)Rig.GetRxFrequency() / 1000.0; }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return; }

            // Always the whole-kHz step: there are no digits under the pointer here to read a finer
            // one from, and a spot list is read in kHz.
            // Inside the band and no further: the edges of whatever band the radio is in now.
            var band = RadioPanelPresets.BandFor(khz);
            double lowKhz = band != null ? band.LowKhz : 0;
            double highKhz = band != null ? band.HighKhz : 0;

            double? target = _clusterWheel.Next(khz, e.Delta, 1.0, lowKhz, highKhz);
            if (target == null) return;

            e.Handled = true;   // the radio is being tuned: the wheel belongs to us for this notch
            QueueWheelTune(target.Value);
        }

        // ── Dragging the scale by hand ────────────────────────────────────────────────────────────
        //
        // In Live Scale the list is a frequency scale, so it can be taken hold of and pulled: whichever
        // spot ends up in the red frame is the station the radio is set to. No pixels-per-kHz rule is
        // invented for it - the list's own spacing IS the rule, so a crowded stretch of band moves the
        // radio slowly and an empty one moves it fast, exactly as the list looks.
        //
        // NEAREST ROW WINS. Between two spots there is no station to go to, so the row whose center is
        // closest to the frame is the one taken, and letting go snaps that row into the frame. A drag
        // therefore always lands on a real spot; the wheel remains the fine tuning between them.
        // Past the first or last spot there is none, and the drag tunes by frequency (see ClusterDragTo).
        //
        // The measurements come from the same three pieces the auto-scroll uses - the spacer pad on the
        // rows panel, the row height, and the MEASURED position of the frame - so the row this puts in
        // the frame is the row the auto-scroll will hold there when the radio reports back.
        private bool TryClusterScaleGeometry(out ScrollViewer sv, out double pad, out double rowH, out double lineY)
        {
            sv = null; pad = 0; rowH = 0; lineY = 0;
            if (clusterSpotsDataGrid == null) return false;

            sv = clusterSpotsScrollViewer ?? FindVisualChild<ScrollViewer>(clusterSpotsDataGrid);
            if (sv == null || sv.ViewportHeight <= 0 || !clusterLiveScaleOn || _clusterScalePad <= 0) return false;

            if (clusterLiveScaleRowsHost == null)
                clusterLiveScaleRowsHost = FindVisualChild<System.Windows.Controls.Primitives.DataGridRowsPresenter>(clusterSpotsDataGrid);
            if (clusterLiveScaleRowsHost == null) return false;
            pad = _clusterScalePad;

            rowH = ClusterRealizedRowHeight();
            if (rowH <= 0) return false;

            lineY = sv.ViewportHeight / 2.0;
            var rowsViewport = FindVisualChild<ScrollContentPresenter>(clusterSpotsDataGrid);
            if (rowsViewport != null && clusterCenterLineBand != null)
            {
                try
                {
                    lineY = clusterCenterLineBand.TransformToVisual(rowsViewport)
                        .Transform(new Point(0, clusterCenterLineBand.ActualHeight / 2.0)).Y;
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
            return true;
        }

        // The scroll offset that puts row i's center in the frame.
        private double ClusterOffsetForRow(int i, double pad, double rowH, double lineY)
        {
            return pad + (i + 0.5) * rowH - lineY;
        }

        private bool ClusterDragCanStart()
        {
            return clusterLiveScaleOn && !_clusterBandHoverActive && CanTuneRadioByWheel();
        }

        private void ClusterDragTo(double dy, bool letGo)
        {
            ScrollViewer sv; double pad, rowH, lineY;
            if (!TryClusterScaleGeometry(out sv, out pad, out rowH, out lineY)) return;

            int n = clusterSpotsDataGrid.Items.Count;
            if (n <= 0) return;

            double offset = _clusterDragFromOffset - dy;          // pull down -> earlier rows (higher kHz)
            SetClusterScaleOffset(sv, offset);

            // PAST AN END THE DRAG IS THE TUNING KNOB (user, 2026-10-26). Beyond the first or last spot
            // there is no station to land on, so the radio follows the hand by frequency instead, at the
            // same rate the auto-scroll uses out there (the list's average spacing per row - see
            // ScrollClusterLiveScale), so when the radio reports back the list stays where the hand left
            // it. Kept inside the band, as the wheel is. Letting go out there leaves the radio where it is.
            double rowsY = (offset + lineY - pad) / rowH;         // the frame's position in rows (row i centre = i + 0.5)
            if (rowsY < 0.5 || rowsY > n - 0.5)
            {
                var top = clusterSpotsDataGrid.Items[0] as ClusterSpotViewItem;
                var bottom = clusterSpotsDataGrid.Items[n - 1] as ClusterSpotViewItem;
                double topF = top == null ? 0 : top.FreqMhz;
                double botF = bottom == null ? 0 : bottom.FreqMhz;
                double avgGap = (n > 1 && topF > botF) ? (topF - botF) / (n - 1) : 0.001;
                double mhz = rowsY < 0.5
                    ? topF + (0.5 - rowsY) * avgGap
                    : botF - (rowsY - (n - 0.5)) * avgGap;
                double endKhz = (rowsY < 0.5 ? topF : botF) * 1000.0;
                if (endKhz <= 0) return;

                double khz = Math.Round(mhz * 10000.0) / 10.0;    // 100 Hz steps
                var band = RadioPanelPresets.BandFor(endKhz);
                if (band != null) khz = Math.Max(band.LowKhz, Math.Min(band.HighKhz, khz));

                _clusterDragLastIndex = -1;   // coming back into the list tunes to the end spot again
                QueueWheelTune(khz);
                return;
            }

            int index = (int)Math.Round(rowsY - 0.5);
            if (index < 0) index = 0; else if (index > n - 1) index = n - 1;

            if (letGo) SetClusterScaleOffset(sv, ClusterOffsetForRow(index, pad, rowH, lineY));

            if (index == _clusterDragLastIndex) return;
            _clusterDragLastIndex = index;

            var spot = clusterSpotsDataGrid.Items[index] as ClusterSpotViewItem;
            if (spot == null || spot.FreqMhz <= 0) return;
            QueueWheelTune(spot.FreqMhz * 1000.0);
        }

        private void ClusterDragEnd(bool snap)
        {
            if (_clusterDragging && snap)
            {
                ClusterDragTo(_clusterDragLastDy, true);
            }
            _clusterDragArmed = false;
            _clusterDragging = false;
            _clusterDragLastIndex = -1;
            if (clusterSpotsDataGrid != null && clusterSpotsDataGrid.IsMouseCaptured)
            {
                clusterSpotsDataGrid.ReleaseMouseCapture();
            }
            if (clusterSpotsDataGrid != null) clusterSpotsDataGrid.Cursor = null;   // never on the headings
        }

        private double _clusterDragLastDy = 0;

        private void ClusterSpotsGrid_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            bool wasDragging = _clusterDragging;
            ClusterDragEnd(true);
            if (wasDragging) e.Handled = true;   // that press was a drag, not a click on a row
        }

        private void ScrollClusterLiveScale()
        {
            // Paused while a band-hover preview owns the table (it shows that band as a normal list, not
            // the VFO-centered Live Scale view). The scroll is re-established when the hover ends.
            if (!clusterLiveScaleOn || _clusterBandHoverActive || clusterSpotsDataGrid == null) return;

            // And paused while the hand is on the list: the operator is choosing where to go, and the
            // radio's readback of the frequency he has already passed must not pull the list back.
            if (_clusterDragging) return;

            if (clusterSpotsScrollViewer == null)
                clusterSpotsScrollViewer = FindVisualChild<ScrollViewer>(clusterSpotsDataGrid);
            var sv = clusterSpotsScrollViewer;
            if (sv == null) return;

            // Pixel-precise scrolling so the line can sit BETWEEN rows - still virtualized (see
            // ClusterScaleOffset); needs a re-layout, so re-run after.
            if (System.Windows.Controls.VirtualizingPanel.GetScrollUnit(clusterSpotsDataGrid) != System.Windows.Controls.ScrollUnit.Pixel)
            {
                System.Windows.Controls.VirtualizingPanel.SetScrollUnit(clusterSpotsDataGrid, System.Windows.Controls.ScrollUnit.Pixel);
                Dispatcher.BeginInvoke(new Action(ScrollClusterLiveScale), System.Windows.Threading.DispatcherPriority.Loaded);
                return;
            }

            double vh = sv.ViewportHeight;
            if (vh <= 0) return;

            if (clusterLiveScaleRowsHost == null)
                clusterLiveScaleRowsHost = FindVisualChild<System.Windows.Controls.Primitives.DataGridRowsPresenter>(clusterSpotsDataGrid);
            if (clusterLiveScaleRowsHost == null) return;
            if (clusterLiveScaleRowsHost.RenderTransform != _clusterScaleShift)
                clusterLiveScaleRowsHost.RenderTransform = _clusterScaleShift;

            double pad = vh;   // full viewport above and below -> any frequency can reach the line
            _clusterScalePad = pad;

            int n = clusterSpotsDataGrid.Items.Count;
            double vfo = 0;
            double.TryParse((TB_Frequency.Text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out vfo);
            if (n <= 0 || vfo <= 0) return;

            // Out of band: position the list as if the radio were sitting exactly on the nearest band
            // edge, ignoring the real (out-of-band) frequency — so it parks stably at the edge.
            if (IsClusterOutOfBand() && TryClusterNearestBandEdge(vfo, out double edgeMhz, out _))
                vfo = edgeMhz;

            double rowH = ClusterRealizedRowHeight();
            if (rowH <= 0)
            {
                // Rows exist but aren't laid out yet (e.g. Live Scale restored at window open, spots
                // arriving right after). Without this retry the view stays parked on the blank top
                // spacer — an "empty" table with all the spots scrolled out of sight.
                if (clusterLiveScaleAlignRetries < 30)
                {
                    clusterLiveScaleAlignRetries++;
                    Dispatcher.BeginInvoke(new Action(ScrollClusterLiveScale), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                return;
            }
            clusterLiveScaleAlignRetries = 0;

            // Keep the two frame lines exactly one row apart: strip height = row height + both line
            // thicknesses, so the lines sit just OUTSIDE the row's edges and the row text is untouched.
            if (clusterCenterLineBand != null)
            {
                double desired = rowH + 2;   // 1px top line + 1px bottom line outside the row
                if (Math.Abs(clusterCenterLineBand.Height - desired) > 0.5)
                {
                    clusterCenterLineBand.Height = desired;
                    Dispatcher.BeginInvoke(new Action(PositionClusterCenterLine),
                        System.Windows.Threading.DispatcherPriority.Loaded);   // re-center for the new height
                }
            }

            Func<int, double> freqAt = i => (clusterSpotsDataGrid.Items[i] as ClusterSpotViewItem)?.FreqMhz ?? 0;
            double topF = freqAt(0);          // highest frequency (sorted descending)
            double botF = freqAt(n - 1);      // lowest
            // Average spacing (MHz per row) for extrapolating beyond the ends; 1 kHz fallback.
            double avgGap = (n > 1 && topF > botF) ? (topF - botF) / (n - 1) : 0.001;
            if (avgGap <= 0) avgGap = 0.001;

            // Vertical position of the VFO in row units (row i's center = i + 0.5).
            double rowsY;
            if (vfo >= topF)
                rowsY = 0.5 - (vfo - topF) / avgGap;              // above everything -> list slides down/away
            else if (vfo <= botF)
                rowsY = (n - 1) + 0.5 + (botF - vfo) / avgGap;    // below everything -> list slides up/away
            else
            {
                rowsY = (n - 1) + 0.5;
                for (int i = 0; i < n - 1; i++)
                {
                    double fi = freqAt(i), fj = freqAt(i + 1);
                    if (fi >= vfo && vfo >= fj)
                    {
                        double span = fi - fj;
                        double t = span > 0 ? (fi - vfo) / span : 0.0;   // 0 at spot i .. 1 at spot i+1
                        rowsY = i + 0.5 + t;
                        break;
                    }
                }
            }

            // Align that position (inside the padded content) with the line. Use the line's MEASURED
            // position within the rows viewport — not an assumed "viewport center" — so the drawn line and
            // the scroll target can never disagree (a half-row mismatch here put the line on the row's
            // bottom edge instead of its center).
            double lineY = vh / 2.0;
            var rowsViewport = FindVisualChild<ScrollContentPresenter>(clusterSpotsDataGrid);
            if (rowsViewport != null && clusterCenterLineBand != null)
            {
                try
                {
                    lineY = clusterCenterLineBand.TransformToVisual(rowsViewport)
                        .Transform(new Point(0, clusterCenterLineBand.ActualHeight / 2.0)).Y;
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }

            double target = pad + rowsY * rowH - lineY;
            double maxOffset = Math.Max(0, sv.ExtentHeight + 2 * pad - vh);   // the rows plus both spaces
            if (target < 0) target = 0; else if (target > maxOffset) target = maxOffset;
            SetClusterScaleOffset(sv, target);
        }
    }
}
