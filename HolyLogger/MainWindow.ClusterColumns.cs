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
    // Column widths and order of the spots table, and keeping the header lined up with it.
    public partial class MainWindow
    {
        private void AttachClusterColumnWidthTracking(params DataGridColumn[] columns)
        {
            var widthDescriptor = DependencyPropertyDescriptor.FromProperty(DataGridColumn.WidthProperty, typeof(DataGridColumn));
            if (widthDescriptor == null || columns == null)
            {
                return;
            }

            EventHandler handler = (s, e) =>
            {
                RememberClusterColumnWidthByHand(s as DataGridColumn);
                RequestClusterHeaderAlignmentRefresh();
            };

            foreach (var column in columns)
            {
                if (column == null)
                {
                    continue;
                }

                widthDescriptor.AddValueChanged(column, handler);
            }

            // Store cleanup so we can remove handlers when the cluster window closes
            var capturedColumns = columns;
            _clusterWidthHandlerCleanup = () =>
            {
                foreach (var col in capturedColumns)
                {
                    if (col != null)
                    {
                        try { widthDescriptor.RemoveValueChanged(col, handler); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    }
                }
            };
        }

        // ── Column widths the operator set by hand ────────────────────────────────────────────────
        // Kept as "DX=95;Comment=210" in ClusterColWidthsByHand, and ONLY for a column he dragged:
        // a column still at the width it was built with (or still Auto) has no entry, so it keeps
        // following the program's own default. (The ClusterColWidth* settings written on close were
        // never read back - and they hold every column's width, dragged or not, so they cannot tell
        // a choice from a default.)
        // The width the column was built with, by key - what "not changed by hand" means.
        readonly Dictionary<string, DataGridLength> clusterColumnBuiltWidths = new Dictionary<string, DataGridLength>(StringComparer.OrdinalIgnoreCase);

        private static Dictionary<string, double> ReadClusterColWidthsByHand()
        {
            var map = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            string raw = Properties.Settings.Default.ClusterColWidthsByHand ?? string.Empty;
            foreach (string part in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                if (double.TryParse(part.Substring(eq + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out double w)
                    && w >= 20 && w <= 2000)
                    map[part.Substring(0, eq).Trim()] = w;
            }
            return map;
        }

        // Called while the cluster grid is being built, after the columns have their keys.
        private void ApplyClusterColWidthsByHand(DataGrid grid)
        {
            clusterColumnBuiltWidths.Clear();
            var saved = ReadClusterColWidthsByHand();
            foreach (var col in grid.Columns)
            {
                if (!clusterColumnKeys.TryGetValue(col, out string key)) continue;
                clusterColumnBuiltWidths[key] = col.Width;
                if (col.CanUserResize && saved.TryGetValue(key, out double w))
                    col.Width = new DataGridLength(w);
            }
        }

        private void RememberClusterColumnWidthByHand(DataGridColumn col)
        {
            if (col == null || !col.CanUserResize || !col.Width.IsAbsolute) return;
            if (!clusterColumnKeys.TryGetValue(col, out string key)) return;
            if (!clusterColumnBuiltWidths.TryGetValue(key, out DataGridLength built)) return;   // still being built

            var map = ReadClusterColWidthsByHand();
            double w = Math.Round(col.Width.Value, 1);
            if (built.IsAbsolute && Math.Abs(built.Value - w) < 0.5)
            {
                if (!map.Remove(key)) return;   // back at its default: forget it
            }
            else
            {
                if (map.TryGetValue(key, out double old) && Math.Abs(old - w) < 0.5) return;
                map[key] = w;
            }
            Properties.Settings.Default.ClusterColWidthsByHand = string.Join(";",
                map.Select(p => p.Key + "=" + p.Value.ToString("0.#", CultureInfo.InvariantCulture)));
            SettingsFlush.RequestSave();   // fires per pixel while dragging; debounce the disk write
        }

        private void RequestClusterHeaderAlignmentRefresh()
        {
            if (clusterHeaderAlignmentRefreshPending || clusterWindow == null || clusterSpotsDataGrid == null)
            {
                return;
            }

            clusterHeaderAlignmentRefreshPending = true;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateClusterActiveBandIndicatorPosition();
                clusterHeaderAlignmentRefreshPending = false;
            }), DispatcherPriority.Render);
        }

        private void UpdateClusterActiveBandIndicatorPosition()
        {
            if (clusterActiveBandIndicatorText == null)
            {
                return;
            }

            double utcStart = GetClusterColumnLeft(clusterUtcColumn);
            double horizontalOffset = clusterSpotsScrollViewer != null ? clusterSpotsScrollViewer.HorizontalOffset : 0;

            // The band-filter group (Selected / All Bands / Active Band + band indicator) is anchored
            // to the LEFT, just past the legend's right edge — independent of the Freq column and of
            // the total window width, so resizing/reordering grid columns no longer moves it.
            // Vertical target inside the unit: Active Band button bottom aligned to dropdown bottom.
            if (clusterShowBandsPanel != null && clusterHeaderCanvas != null)
            {
                double panelWidth = clusterShowBandsPanel.ActualWidth > 0 ? clusterShowBandsPanel.ActualWidth : ClusterShowBandsPanelWidth;

                double legendRight = 0;
                if (clusterLegendPanel != null)
                {
                    try
                    {
                        Point legendRightInCanvas = clusterLegendPanel.TranslatePoint(
                            new Point(clusterLegendPanel.ActualWidth, 0), clusterHeaderCanvas);
                        legendRight = legendRightInCanvas.X;
                    }
                    catch
                    {
                        legendRight = 0;
                    }
                }

                double panelLeft = legendRight + ClusterLegendToBandGroupGap;
                if (panelLeft < 0) panelLeft = 0;
                Canvas.SetLeft(clusterShowBandsPanel, panelLeft);

                double showPanelTop = 0;
                if (clusterBandFilterActiveBtn != null && clusterLastMinutesComboBox != null && clusterLastMinutesFilterPanel != null)
                {
                    try
                    {
                        Point activeBtnTopInShow = clusterBandFilterActiveBtn.TranslatePoint(new Point(0, 0), clusterShowBandsPanel);
                        double activeBtnBottomOffset = activeBtnTopInShow.Y + clusterBandFilterActiveBtn.ActualHeight;

                        Point comboTopInDrop = clusterLastMinutesComboBox.TranslatePoint(new Point(0, 0), clusterLastMinutesFilterPanel);
                        double dropdownPanelTop = 0;
                        double dropdownBottomInCanvas = dropdownPanelTop + comboTopInDrop.Y + clusterLastMinutesComboBox.ActualHeight;

                        showPanelTop = dropdownBottomInCanvas - activeBtnBottomOffset;
                    }
                    catch
                    {
                        showPanelTop = 0;
                    }
                }

                double showTop = showPanelTop + ClusterBaseSharedVerticalShift;

                if (clusterBandFilterActiveBtn != null && clusterOnMyFreqLegendItem != null)
                {
                    try
                    {
                        Point activeBtnOffset = clusterBandFilterActiveBtn.TranslatePoint(new Point(0, 0), clusterShowBandsPanel);
                        double activeBtnCenterInPanel = activeBtnOffset.Y + clusterBandFilterActiveBtn.ActualHeight / 2.0;

                        Point onMyFreqInCanvas = clusterOnMyFreqLegendItem.TranslatePoint(new Point(0, 0), clusterHeaderCanvas);
                        double onMyFreqCenterInCanvas = onMyFreqInCanvas.Y + clusterOnMyFreqLegendItem.ActualHeight / 2.0;

                        double delta = onMyFreqCenterInCanvas - (showTop + activeBtnCenterInPanel);
                        showTop += delta;
                    }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                }

                Canvas.SetTop(clusterShowBandsPanel, showTop);

                // Spot-count badge floats just to the right of the band-filter group; its bottom is
                // pinned a small gap above the table top (canvas-Y == ClusterTableTopGap), so it never
                // touches the grid header.
                double tableTopInCanvas = ClusterTableTopGap;
                if (clusterSpotCountBadge != null)
                {
                    // Out of band the label reads "out of band" — wider than a band name, which pushed the
                    // badge rightward into the Last dropdown. Simplest cure (user 2026-07-12): hide the
                    // badge entirely while out of band.
                    bool bandValid = TB_Band != null && !string.IsNullOrWhiteSpace(TB_Band.Text);
                    clusterSpotCountBadge.Visibility = bandValid ? Visibility.Visible : Visibility.Collapsed;

                    // Anchor the badge to the right edge of the "Active Band + <band>" row so adding the
                    // Live Scale button to the row above (which widens the whole panel) doesn't push it.
                    double badgeLeft = panelLeft + panelWidth + ClusterBandGroupToCounterGap;   // fallback
                    if (clusterActiveBandIndicatorText != null)
                    {
                        try
                        {
                            Point indRight = clusterActiveBandIndicatorText.TranslatePoint(
                                new Point(clusterActiveBandIndicatorText.ActualWidth, 0), clusterHeaderCanvas);
                            badgeLeft = indRight.X + ClusterBandGroupToCounterGap;
                        }
                        catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    }
                    double badgeTop = tableTopInCanvas - ClusterControlsToTableGap - clusterSpotCountBadge.Height;
                    Canvas.SetLeft(clusterSpotCountBadge, badgeLeft);
                    Canvas.SetTop(clusterSpotCountBadge, badgeTop);
                }

                // Mode checkboxes: right edge aligned to the right edge of the band checkboxes (the
                // last band, not the undo icon), and the whole block sits ABOVE the Selected/All
                // Bands buttons (its bottom a couple px above the Selected button top) so it never
                // overlaps them when the window is narrow.
                if (clusterModeSelectorPanel != null && clusterBandFilterPreSelectedBtn != null && clusterBandSelectorPanel != null)
                {
                    try
                    {
                        Point selBtnInPanel = clusterBandFilterPreSelectedBtn.TranslatePoint(new Point(0, 0), clusterShowBandsPanel);
                        double selBtnTopInCanvas = showTop + selBtnInPanel.Y;
                        double modesTop = selBtnTopInCanvas - clusterModeSelectorPanel.ActualHeight - 2;

                        Point bandsTopRight = clusterBandSelectorPanel.TranslatePoint(new Point(clusterBandSelectorPanel.ActualWidth, 0), clusterHeaderCanvas);
                        double modesLeft = bandsTopRight.X - clusterModeSelectorPanel.ActualWidth;

                        Canvas.SetLeft(clusterModeSelectorPanel, modesLeft);
                        Canvas.SetTop(clusterModeSelectorPanel, modesTop);
                    }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                }

                // Alerts bell: directly under the "Latest" toggle and centred on it. The canvas starts
                // just below the header block, so the button's own bottom edge — translated into canvas
                // coordinates — is the only measurement needed, and it follows Latest through any resize.
                if (clusterAlertsBtn != null && clusterLatestBtn != null)
                {
                    try
                    {
                        Point latestBottom = clusterLatestBtn.TranslatePoint(
                            new Point(0, clusterLatestBtn.ActualHeight), clusterHeaderCanvas);
                        double bellWidth = clusterAlertsBtn.ActualWidth > 0 ? clusterAlertsBtn.ActualWidth : clusterAlertsBtn.Width;
                        Canvas.SetLeft(clusterAlertsBtn, latestBottom.X + (clusterLatestBtn.ActualWidth - bellWidth) / 2.0);
                        Canvas.SetTop(clusterAlertsBtn, latestBottom.Y + ClusterAlertsBellGap);
                    }
                    catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                }

                // The Last/dropdown stays anchored to UTC horizontally (set below), but its bottom is
                // pinned the same small gap above the table top so the frame nearly meets the grid.
                if (clusterLastMinutesFilterPanel != null)
                {
                    double dropH = clusterLastMinutesFilterPanel.ActualHeight > 0 ? clusterLastMinutesFilterPanel.ActualHeight : 40;
                    Canvas.SetTop(clusterLastMinutesFilterPanel, tableTopInCanvas - ClusterControlsToTableGap - dropH);
                }
            }

            if (clusterLastMinutesFilterPanel != null && clusterHeaderCanvas != null)
            {
                Canvas.SetLeft(clusterLastMinutesFilterPanel, utcStart - horizontalOffset);
            }

            }

        private double GetClusterColumnLeft(DataGridColumn targetColumn)
        {
            if (clusterSpotsDataGrid == null || targetColumn == null)
            {
                return 0;
            }

            double left = clusterSpotsDataGrid.RowHeaderActualWidth;
            foreach (var column in clusterSpotsDataGrid.Columns.OrderBy(c => c.DisplayIndex))
            {
                if (column == targetColumn)
                {
                    return left;
                }

                left += GetClusterColumnWidth(column);
            }

            return left;
        }

        private static double GetClusterColumnWidth(DataGridColumn column)
        {
            if (column == null)
            {
                return 0;
            }

            if (column.ActualWidth > 0)
            {
                return column.ActualWidth;
            }

            return column.Width.DisplayValue > 0 ? column.Width.DisplayValue : 40;
        }

        private void EnsureClusterGridScrollTracking()
        {
            if (clusterSpotsDataGrid == null)
            {
                return;
            }

            var scrollViewer = FindVisualChild<ScrollViewer>(clusterSpotsDataGrid);
            if (scrollViewer == null || scrollViewer == clusterSpotsScrollViewer)
            {
                return;
            }

            if (clusterSpotsScrollViewer != null)
            {
                clusterSpotsScrollViewer.ScrollChanged -= ClusterSpotsScrollViewer_ScrollChanged;
            }

            clusterSpotsScrollViewer = scrollViewer;
            clusterSpotsScrollViewer.ScrollChanged += ClusterSpotsScrollViewer_ScrollChanged;
            UpdateClusterActiveBandIndicatorPosition();
        }

        private void ClusterSpotsScrollViewer_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            UpdateClusterActiveBandIndicatorPosition();
            RequestClusterAlertStripUpdate();   // an alert row may just have scrolled out of sight
        }
    }
}
