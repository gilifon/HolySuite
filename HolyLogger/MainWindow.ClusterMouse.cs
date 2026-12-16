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
    // The mouse over the spots table: cursor, hover tip, click, and tuning by the wheel.
    public partial class MainWindow
    {
        // THE POINTER OVER THE SPOT LIST, where nothing under it is clickable. With Live Scale on the
        // list is scrolling itself - the rows move under a still mouse - and a plain arrow says
        // nothing about that. ScrollNS is the cursor Windows uses for a view that runs up and down on
        // its own, so the pointer tells the operator what the table is doing before he wonders why it
        // will not hold still.
        //
        // The Hand on the DX and spotter callsign cells is untouched: those are still a click that
        // does something, and that is worth more than repeating what the whole table is up to.
        //
        // AND ONLY WHILE THE RADIO CAN ACTUALLY BE TUNED. Live Scale on with no CAT - the setting
        // off, OmniRig not running, the radio not on line, whatever the reason - is a list nothing
        // is driving and a wheel with nothing to turn. The pointer said otherwise, and a pointer
        // that promises a thing the wheel will not do is worse than a plain arrow. It asks exactly
        // what the wheel itself asks, so the two cannot come to disagree.
        private System.Windows.Input.Cursor ClusterIdleCursor()
        {
            return clusterLiveScaleOn && CanTuneRadioByWheel() ? Cursors.ScrollNS : Cursors.Arrow;
        }

        // THE POINTER GOES ON THE LIST, NOT ON THE TABLE. It used to be set on the DataGrid itself, and
        // a cursor set on a parent shows through everything inside it - the column headings included,
        // where nothing scrolls and the wheel is now kept out. Putting it on the rows viewport (the
        // template's PART_ScrollContentPresenter, which holds the rows and the empty space under them)
        // and on the pinned Alerts strip, which is a spot line like any other, puts the pointer exactly
        // where the wheel does something. Nothing has to be taken back anywhere, so there is no second
        // rule to keep in step with this one.
        private System.Windows.Input.Cursor _clusterRowCursor;

        private static System.Collections.Generic.IEnumerable<DataGridRow> FindClusterRows(DependencyObject parent)
        {
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
                var row = child as DataGridRow;
                if (row != null) { yield return row; continue; }
                foreach (var inner in FindClusterRows(child)) yield return inner;
            }
        }

        private void SetClusterListCursor(System.Windows.Input.Cursor cursor)
        {
            if (clusterSpotsDataGrid == null) return;

            if (clusterSpotsRowsArea == null)
            {
                clusterSpotsRowsArea = FindVisualChild<ScrollContentPresenter>(clusterSpotsDataGrid);
            }
            if (clusterSpotsRowsArea != null) clusterSpotsRowsArea.Cursor = cursor;

            // The rows themselves (they have a right-click menu) wear the same pointer with the menu
            // sign added. Only when it changes, so a mouse move does not walk the rows for nothing.
            var rowCursor = RightClickHint.With(cursor);
            if (!ReferenceEquals(rowCursor, _clusterRowCursor))
            {
                _clusterRowCursor = rowCursor;
                foreach (var row in FindClusterRows(clusterSpotsDataGrid)) row.Cursor = rowCursor;
            }
            if (clusterAlertStrip != null) clusterAlertStrip.Cursor = cursor;

            // The empty part of the list (see ListBackdrop in the grid's template).
            var sv = clusterSpotsScrollViewer;
            var backdrop = sv == null || sv.Template == null ? null : sv.Template.FindName("ListBackdrop", sv) as FrameworkElement;
            if (backdrop != null) backdrop.Cursor = cursor;
        }

        // IS THERE A RADIO TO TURN? Manual mode says where the LOG gets its frequency, not whether
        // the radio can be tuned, so it has no part in this.
        //
        // THE ANSWER IS KEPT FOR A FIFTH OF A SECOND. This is asked on every mouse move across the
        // spot list, and asking OmniRig is a question that leaves the program - it cannot change
        // meaningfully inside that, and a pointer a fifth of a second behind a radio going off line
        // is not something anybody can see.
        private DateTime _wheelTunableAskedUtc = DateTime.MinValue;
        private bool _wheelTunable;

        private bool CanTuneRadioByWheel()
        {
            if (DateTime.UtcNow - _wheelTunableAskedUtc < TimeSpan.FromMilliseconds(200)) return _wheelTunable;
            _wheelTunableAskedUtc = DateTime.UtcNow;

            try
            {
                _wheelTunable = Properties.Settings.Default.EnableOmniRigCAT
                             && OmniRigEngine != null
                             && Rig != null
                             && Rig.Status == OmniRig.RigStatusX.ST_ONLINE;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); _wheelTunable = false; }

            return _wheelTunable;
        }

        private void ClusterSpotsGrid_MouseMove(object sender, MouseEventArgs e)
        {
            var dataGrid = sender as DataGrid;
            if (dataGrid == null)
            {
                return;
            }

            // The hand on the scale comes first: while it is down, the list is being pulled and none of
            // the hover work below applies.
            if (_clusterDragArmed)
            {
                if (e.LeftButton != MouseButtonState.Pressed)
                {
                    ClusterDragEnd(true);
                }
                else
                {
                    double dy = e.GetPosition(dataGrid).Y - _clusterDragFrom.Y;
                    if (!_clusterDragging && Math.Abs(dy) >= 4)
                    {
                        _clusterDragging = true;
                        dataGrid.CaptureMouse();
                        // THE DRAG POINTER STAYS WHILE THE HAND IS DOWN (user, 2026-10-26). With the mouse
                        // captured, WPF asks the GRID for the pointer, not the rows under it - and the grid
                        // has none of its own, so it fell back to the plain arrow the moment the drag began.
                        // Given the scale's pointer only for the drag; ClusterDragEnd takes it back.
                        dataGrid.Cursor = Cursors.ScrollNS;

                        // This press is a drag, so it is not the click that opens QRZ.
                        if (clusterSingleClickOpenQrzTimer != null) clusterSingleClickOpenQrzTimer.Stop();
                        clusterPendingQrzCallsign = null;
                        CloseClusterCallsignCard();
                    }

                    if (_clusterDragging)
                    {
                        _clusterDragLastDy = dy;
                        ClusterDragTo(dy, false);
                        return;
                    }
                }
            }

            // THE MOUSE DID NOT MOVE, THE LIST DID (his report, 2026-12-16): a new spot pushes the rows down, and
            // WPF then reports a "move" over whatever row now lies under the still mouse - the card jumped to that
            // callsign before he could read the first. While a card is open, a move is only a move when the mouse
            // itself went somewhere. (Live Scale sliding the list as the radio is tuned is the same case.)
            Point mouseOnScreen;
            try { mouseOnScreen = dataGrid.PointToScreen(e.GetPosition(dataGrid)); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); mouseOnScreen = new Point(double.NaN, double.NaN); }
            bool mouseStill = _clusterCardCall != null && mouseOnScreen == _clusterMouseOnScreen;
            _clusterMouseOnScreen = mouseOnScreen;
            if (mouseStill) return;

            DataGridCell cell = FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject);
            if (cell == null)
            {
                SetClusterListCursor(ClusterIdleCursor());
                ClearClusterMapHover();
                CloseClusterCallsignCard();
                return;
            }

            // Enlarge the hovered DX station's dot on the map — only while hovering the DX callsign
            // column (not the other columns of the row). Only refresh when the callsign changes.
            if (cell.Column == clusterDxColumn)
            {
                string hoveredCall = (cell.DataContext as ClusterSpotViewItem)?.DXCallsign;
                if (!string.IsNullOrEmpty(hoveredCall))
                {
                    if (hoveredCall != _lastHoveredSpotCall)
                    {
                        _lastHoveredSpotCall = hoveredCall;
                        try { MapControl?.HighlightSpot(hoveredCall); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    }
                }
                else
                {
                    ClearClusterMapHover();
                }
            }
            else
            {
                ClearClusterMapHover();
            }

            // THE HAND IS FOR THE DX CALLSIGN AND NOTHING ELSE - the station being worked, the one
            // cell the wheel is kept out of. Everywhere else in the row, the spotter's callsign
            // included, belongs to the list: it wears the list's pointer and the wheel tunes from it.
            // A single click on the spotter still opens its QRZ page; the wheel and the click do not
            // get in each other's way.
            //
            // EXCEPT WHILE THE LIST CAN BE DRAGGED (user, 2026-10-26): then the whole list wears the drag
            // pointer, the DX callsign included - and the wheel tunes from there too, so the two agree.
            bool isInteractiveColumn = cell.Column == clusterDxColumn && !ClusterDragCanStart();
            SetClusterListCursor(isInteractiveColumn ? Cursors.Hand : ClusterIdleCursor());

            // The small green "QRZ" / "Set Radio" pop-up that followed the mouse was deleted 2026-12-16 (his
            // ruling: it did not help; it had been switched off since 2026-12-09). The QRZ card replaces it.
            if (cell.Column == clusterDxColumn && OpenClusterCallsignCard(cell)) return;
            CloseClusterCallsignCard();
        }

        private void ClusterSpotsGrid_MouseLeave(object sender, MouseEventArgs e)
        {
            if (sender is DataGrid)
                SetClusterListCursor(ClusterIdleCursor());
            ClearClusterMapHover();
            CloseClusterCallsignCard();
        }

        // THE QRZ CARD OF A SPOTTED CALLSIGN (his request, 2026-12-16): the mouse on the DX callsign opens the
        // same card as on a callsign in the decoded text - photo, name, place, and the reason for its colours -
        // next to the callsign, and it goes when the mouse leaves it. Not while the list is being dragged, not
        // without a QRZ login (the card needs one), and not when he unticked it in Cluster Settings (ClusterQrzCardOn).
        private string _clusterCardCall;
        private Point _clusterMouseOnScreen = new Point(double.NaN, double.NaN);   // where the last move left the mouse

        private bool OpenClusterCallsignCard(DataGridCell cell)
        {
            try
            {
                if (_clusterDragging || !QrzLookup.HasLogin || !Properties.Settings.Default.ClusterQrzCardOn) return false;
                var spot = cell.DataContext as ClusterSpotViewItem;
                string call = (spot?.DXCallsign ?? string.Empty).Trim().ToUpperInvariant();
                if (call.Length == 0) return false;
                if (call == _clusterCardCall) return true;
                _clusterCardCall = call;

                // Where the callsign stands, in screen pixels, so the card never covers it.
                Point a = cell.PointToScreen(new Point(0, 0));
                Point b = cell.PointToScreen(new Point(cell.ActualWidth, cell.ActualHeight));
                // A LoTW user's card is the same yellow as his callsign (his request, 2026-12-16), and then it needs no
                // "Uses LoTW." line. The yellow of the light scheme: the card is always white paper. Only when the
                // cluster marks LoTW users at all (Cluster Settings), as the callsign itself.
                Brush paper = CallsignLook.PatchOf(false, spot.IsLotwUser, true);
                QrzCallsignWindow.Open(call, clusterWindow, true, WhyThisLook(spot, paper == null), new Rect(a, b),
                                       compact: true, paper: paper, whyColour: WhyColourOf(spot));
                return true;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // The colour of the spot's strongest mark, for the reason's box on the card - the same order the marks win
        // in the list: Alerts list (purple frame), certificate (green frame), new entity (red), not confirmed
        // (amber), DXpedition (yellow frame). Null for a spot with none of them: the quiet grey box.
        private static Brush WhyColourOf(ClusterSpotViewItem spot)
        {
            if (spot.IsAlertCallsign) return CallsignLook.AlertFrame;
            if (spot.NeededFor != null) return CallsignLook.CertificateFrame;
            if (spot.IsNeededCountry) return CallsignLook.InkOf(false, true, false, false, true);
            if (spot.IsUnconfirmedCountry) return CallsignLook.InkOf(false, false, true, false, true);
            if (spot.IsDxpedition) return CallsignLook.DxpeditionFrame;
            return null;
        }

        private void CloseClusterCallsignCard()
        {
            if (_clusterCardCall == null) return;
            _clusterCardCall = null;
            QrzCallsignWindow.CloseIfOpenedByMouse();
        }

        // Restores all map spot dots to normal size once the hover leaves a row / the cluster grid.
        private void ClearClusterMapHover()
        {
            if (_lastHoveredSpotCall != null)
            {
                _lastHoveredSpotCall = null;
                try { MapControl?.ClearSpotHighlight(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        private void ClusterSpotsGrid_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var dataGrid = sender as DataGrid;
            if (dataGrid == null)
            {
                return;
            }

            DataGridCell cell = FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject);

            // A press on a spot may turn out to be a drag of the scale. It is only ARMED here - nothing
            // moves until the pointer has travelled far enough to mean it (see ClusterSpotsGrid_MouseMove),
            // so an ordinary click, and the double-click that sends the radio to a spot, are untouched.
            //
            // ANYWHERE IN THE LIST, NOT ONLY ON A ROW (user, 2026-10-26). Once the list has slid away
            // past its end, what is under the hand is empty space, and a drag that had to start on a row
            // could not bring it back. The column headings and the scroll bars are not the list.
            if (e.ClickCount == 1 && ClusterDragCanStart() && IsInClusterListArea(e.OriginalSource as DependencyObject))
            {
                ScrollViewer sv; double pad, rowH, lineY;
                if (TryClusterScaleGeometry(out sv, out pad, out rowH, out lineY))
                {
                    _clusterDragArmed = true;
                    _clusterDragging = false;
                    _clusterDragFrom = e.GetPosition(dataGrid);
                    _clusterDragFromOffset = ClusterScaleOffset(sv);
                    _clusterDragLastDy = 0;
                    _clusterDragLastIndex = -1;
                }
            }

            if (cell == null)
            {
                return;
            }

            DataGridRow row = FindVisualParent<DataGridRow>(cell);
            var spot = (row != null ? row.Item : cell.DataContext) as ClusterSpotViewItem;
            if (spot == null) return;

            if (e.ClickCount >= 2)
            {
                if (clusterSingleClickOpenQrzTimer != null)
                {
                    clusterSingleClickOpenQrzTimer.Stop();
                }

                clusterPendingQrzCallsign = null;
                TuneToClusterSpot(spot);
                e.Handled = true;
                return;
            }

            if (cell.Column == clusterDxColumn || cell.Column == clusterSpotterColumn)
            {
                clusterPendingQrzCallsign = cell.Column == clusterDxColumn ? spot.DXCallsign : spot.SpotterCallsign;
                if (clusterSingleClickOpenQrzTimer != null)
                {
                    clusterSingleClickOpenQrzTimer.Stop();
                    clusterSingleClickOpenQrzTimer.Start();
                }

                e.Handled = true;
                return;
            }

            // Prevent default DataGrid row selection highlight on other columns (UTC/Mode/Comment/Freq single-click).
            e.Handled = true;
        }

        // The rows, the space around them and the pinned Alerts lines - everything under the column
        // headings except the scroll bars.
        private static bool IsInClusterListArea(DependencyObject source)
        {
            if (source == null) return false;
            if (FindVisualParent<System.Windows.Controls.Primitives.DataGridColumnHeader>(source) != null) return false;
            if (FindVisualParent<System.Windows.Controls.Primitives.DataGridColumnHeadersPresenter>(source) != null) return false;
            if (FindVisualParent<System.Windows.Controls.Primitives.ScrollBar>(source) != null) return false;
            return true;
        }

        private void ClusterSingleClickOpenQrzTimer_Tick(object sender, EventArgs e)
        {
            if (clusterSingleClickOpenQrzTimer != null)
            {
                clusterSingleClickOpenQrzTimer.Stop();
            }

            string callsign = (clusterPendingQrzCallsign ?? string.Empty).Trim().ToUpperInvariant();
            clusterPendingQrzCallsign = null;
            if (string.IsNullOrWhiteSpace(callsign))
            {
                return;
            }

            string url = "https://www.qrz.com/db/" + callsign;
            try
            {
                Process.Start(url);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ClusterWindow_LocationChanged(object sender, EventArgs e)
        {
            if (clusterWindow == null || clusterWindow.WindowState == WindowState.Minimized)
            {
                return;   // a minimised window reports -32000; never save that as its place
            }

            Properties.Settings.Default.ClusterWindowLeft = clusterWindow.Left;
            Properties.Settings.Default.ClusterWindowTop = clusterWindow.Top;
            SettingsFlush.RequestSave();   // fires per pixel while dragging; debounce the disk write
        }
    }
}
