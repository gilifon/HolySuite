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
    // The Try Again list: stations to come back to later.
    public partial class MainWindow
    {
        // Sends one cluster spot to the Try Again list. The frequency is stored exactly as the cluster
        // gave it, so pressing Try later tunes to the same place the spot said.
        private void CopySpotIntoTryAgain(ClusterSpotViewItem spot)
        {
            if (spot == null || dal == null) return;

            string call = (spot.DXCallsign ?? string.Empty).Trim();
            if (call.Length == 0) return;

            try
            {
                dal.AddTryAgain(call, spot.FreqText, spot.Mode, spot.BandText);
                // Whether it was added or was already there, the list is not empty now: show the
                // button, and let an open Try Again window pick the new row up.
                RefreshTryAgain();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ---------------------------------------------------------------------------------------
        // TRY AGAIN
        //
        // A list of stations the operator saw on the cluster and meant to come back to. Kept in the
        // database rather than in memory, so it is still there tomorrow - the whole point of "try
        // again" is that the try does not have to be today.
        // ---------------------------------------------------------------------------------------

        // The open Try Again window, or null. One at a time: a second copy of the same list would show
        // stale rows the moment the other one deleted something.
        private TryAgainWindow _tryAgainWindow;

        // Brings the button and any open window back in step with the table. Called after anything
        // that can change the list: a spot copied in, a row deleted, a QSO logged.
        private void RefreshTryAgain()
        {
            try
            {
                int n = dal != null ? dal.GetTryAgainCount() : 0;

                if (Btn_TryAgain != null)
                {
                    // Hidden entirely at zero: the button's only job is to open a list, and an empty
                    // list is not worth a trip.
                    Btn_TryAgain.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;

                    // THE COUNT IS THE WHOLE QUESTION - how many are still waiting - so it is on the
                    // face, not only in the tooltip. It used to be kept off because a wider key ran
                    // into what is beside it; SizeTryAgainKey is the answer to that (see there).
                    if (n > 0)
                    {
                        Btn_TryAgain.Content = "Try Again (" + n.ToString(CultureInfo.InvariantCulture) + ")";
                        SizeTryAgainKey();
                    }

                    UpdateActivityHintWidth();   // the activity hint beside it sizes to what is left

                    Btn_TryAgain.ToolTip = n == 1
                        ? "1 station waiting to be tried again"
                        : string.Format(CultureInfo.InvariantCulture, "{0} stations waiting to be tried again", n);
                }

                if (_tryAgainWindow != null)
                    _tryAgainWindow.ReloadList();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── HOW WIDE THE TRY AGAIN KEY IS ALLOWED TO BE ─────────────────────────────────────────
        //
        // The row is a Canvas, so nothing moves out of another thing's way by itself - a key given
        // more width simply paints over its neighbour. What is around it, left to right:
        //
        //     335   the activity hint's text starts here, and it is told where to stop
        //     436   this key's left edge as drawn in the XAML
        //     532   its right edge
        //     542   Undo's left edge - the 10px between them is the gap that makes them a pair
        //     638   Undo's right edge, and the right edge of the row
        //
        // So the number is paid for on the LEFT. The right edge stays at 532 whatever the key says,
        // Undo is never touched, and the key grows towards the hint, which is text with an ellipsis
        // that is told to stop sooner (UpdateActivityHintWidth reads this key's real left edge). The
        // key stops growing 6px short of where the hint begins, so the hint is never wiped out.
        private const double TryAgainRightEdge = 532;
        private const double TryAgainMinWidth = 96;    // Undo's width: the pair reads as one size
        private const double TryAgainLeftLimit = 341;  // hint starts at 335, plus its 6px of gap

        private void SizeTryAgainKey()
        {
            try
            {
                if (Btn_TryAgain == null) return;

                // Asked of the key itself rather than worked out from the font: the keycap template
                // has a border and its own margins, and the button knows about those where a sum
                // written here would only be a guess that goes stale when the template changes.
                Btn_TryAgain.Width = double.NaN;
                Btn_TryAgain.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

                double wanted = Math.Ceiling(Btn_TryAgain.DesiredSize.Width) + 10;   // a little air
                double width = Math.Max(TryAgainMinWidth, wanted);
                width = Math.Min(width, TryAgainRightEdge - TryAgainLeftLimit);

                Btn_TryAgain.Width = width;
                Canvas.SetLeft(Btn_TryAgain, TryAgainRightEdge - width);
            }
            catch (System.Exception swallowed)
            {
                Log.Swallow(swallowed);
                // Whatever went wrong, leave a key that is at least the size it was drawn.
                if (Btn_TryAgain != null && double.IsNaN(Btn_TryAgain.Width))
                {
                    Btn_TryAgain.Width = TryAgainMinWidth;
                    Canvas.SetLeft(Btn_TryAgain, TryAgainRightEdge - TryAgainMinWidth);
                }
            }
        }

        private void Btn_TryAgain_Click(object sender, RoutedEventArgs e)
        {
            ShowTryAgainWindow();
        }

        private void ShowTryAgainWindow()
        {
            try
            {
                if (_tryAgainWindow != null)
                {
                    // Already open, possibly behind something or on the other screen. Un-minimise and
                    // raise it rather than opening a second one.
                    if (_tryAgainWindow.WindowState == WindowState.Minimized)
                        _tryAgainWindow.WindowState = WindowState.Normal;
                    _tryAgainWindow.Activate();
                    return;
                }

                // NOT owned by the main window, for the same reason the Log Workshop is not: an owned
                // window is pinned above its owner for ever, so clicking the main window could never
                // bring it forward. This is a second place to work, not a dialog.
                //
                // Asked BEFORE the window is built, because building it restores any saved placement.
                bool firstEverOpen = !WindowBounds.HasSaved("TryAgain");

                var win = new TryAgainWindow(dal);
                win.TryRequested += TryAgainEntryPressed;
                win.ListChanged += RefreshTryAgain;
                win.Closed += (s, args) => { _tryAgainWindow = null; };
                _tryAgainWindow = win;

                if (firstEverOpen)
                    CenterOnLogTable(win);

                win.Show();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // FIRST EVER OPENING: over the middle of the log table. Only the first, and only when the
        // operator has never placed this window himself - after that his own position is restored and
        // this is never consulted again.
        //
        // Measured from the LOG TABLE'S OWN position on screen, which is a real rectangle on whichever
        // monitor the main window is on. SystemParameters.WorkArea is not consulted and must not be:
        // it answers for the primary screen only, and trusting it is what stranded a window on this
        // desktop once before. PointToScreen returns device pixels while Left/Top are measured in
        // device-INDEPENDENT units, so the two are converted through the window's own transform - on a
        // scaled desktop, skipping that puts the window a long way from the middle of anything.
        private void CenterOnLogTable(Window win)
        {
            try
            {
                if (win == null || QSODataGrid == null) return;
                if (!QSODataGrid.IsVisible || QSODataGrid.ActualWidth <= 0 || QSODataGrid.ActualHeight <= 0) return;

                var source = PresentationSource.FromVisual(this);
                double sx = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double sy = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                if (sx <= 0) sx = 1.0;
                if (sy <= 0) sy = 1.0;

                Point topLeftDevice = QSODataGrid.PointToScreen(new Point(0, 0));
                double centerX = (topLeftDevice.X / sx) + (QSODataGrid.ActualWidth / 2.0);
                double centerY = (topLeftDevice.Y / sy) + (QSODataGrid.ActualHeight / 2.0);

                win.WindowStartupLocation = WindowStartupLocation.Manual;

                // BOTH sizes are the window's own business now (SizeToContent="WidthAndHeight"), worked
                // out from the list it is about to show. That means neither Width nor Height exists to
                // centre on yet - both read NaN until the window has measured itself, and NaN/2 would
                // put it nowhere at all. So the whole placement waits for Loaded, which runs after the
                // measure and before the window is painted.
                RoutedEventHandler placeIt = null;
                placeIt = (s, args) =>
                {
                    win.Loaded -= placeIt;
                    double w = win.ActualWidth;
                    double h = win.ActualHeight;
                    if (w > 0) win.Left = centerX - (w / 2.0);
                    if (h > 0) win.Top = centerY - (h / 2.0);
                };
                win.Loaded += placeIt;
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE TRY BUTTON. Everything it has to do is already written: a spot's callsign, frequency and
        // mode go to the radio through TuneToClusterSpot, which is what a double-click on a live spot
        // does. A Try Again entry is those same three things, so it is handed over as one.
        private void TryAgainEntryPressed(TryAgainEntry entry)
        {
            if (entry == null) return;

            TuneToClusterSpot(new ClusterSpotViewItem
            {
                DXCallsign = entry.DXCallsign,
                FreqText = entry.FreqText,
                Mode = entry.Mode
            });

            // The main window is where the QSO gets typed, so bring it forward - the operator pressed
            // Try in order to work the station, not to keep looking at the list.
            try { Activate(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // He is in the log now, so he comes off the list. Matched on the callsign's identity, so
        // logging 4Z5SL/M clears an entry that says 4Z5SL, and every entry for that station goes -
        // on whatever band it was spotted.
        private void RemoveFromTryAgainAfterLogging(string dxCallsign)
        {
            try
            {
                if (dal == null || string.IsNullOrWhiteSpace(dxCallsign)) return;
                if (dal.RemoveTryAgainForCallsign(dxCallsign) > 0)
                    RefreshTryAgain();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
