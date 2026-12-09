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
    // Cluster settings that are read and saved: hover tip, last minutes, column widths and order.
    public partial class MainWindow
    {
        // Cluster settings window removed - settings now in cluster header and main User Interface settings
        // private void OpenClusterSettingsWindow() { ... }

        // These settings used to live in loose .txt files under AppData. They now live in
        // Properties.Settings like everything else, so a profile (which snapshots Properties.Settings)
        // captures them too. MigrateLegacyFileSettings imports any old file once.
        // ALWAYS OFF SINCE 2026-12-09: the "Turn On PopUps while mouse hover" tick was removed from Cluster
        // Settings (his ruling), so the saved ClusterHoverPopupEnabled is no longer read. Off was the
        // default and his own setting.
        private bool LoadClusterHoverPopupSetting() => false;

        private void SaveClusterHoverPopupSetting(bool enabled)
        {
            Properties.Settings.Default.ClusterHoverPopupEnabled = enabled;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private int LoadClusterLastMinutesFilterSetting()
        {
            int value = Properties.Settings.Default.ClusterLastMinutesFilter;
            return (value == 5 || value == 15 || value == 30 || value == 60) ? value : 60;
        }

        private void SaveClusterLastMinutesFilterSetting(int minutes)
        {
            if (!(minutes == 5 || minutes == 15 || minutes == 30 || minutes == 60)) return;
            Properties.Settings.Default.ClusterLastMinutesFilter = minutes;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private double LoadClusterCountryColumnWidthSetting()
        {
            double value = Properties.Settings.Default.ClusterCountryColumnWidth;
            return (!double.IsNaN(value) && !double.IsInfinity(value) && value >= 40) ? value : 100;
        }

        private void SaveClusterCountryColumnWidthSetting(double width)
        {
            if (double.IsNaN(width) || double.IsInfinity(width) || width < 40)
            {
                return;
            }

            try
            {
                Properties.Settings.Default.ClusterCountryColumnWidth = width;
                Properties.Settings.Default.Save();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private int LoadClusterCountryColumnDisplayIndexSetting()
        {
            int value = Properties.Settings.Default.ClusterCountryColumnDisplayIndex;
            return value >= 0 ? value : 2;
        }

        private void SaveClusterCountryColumnDisplayIndexSetting(int displayIndex)
        {
            if (displayIndex < 0) return;
            Properties.Settings.Default.ClusterCountryColumnDisplayIndex = displayIndex;
            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Persists the column order (comma-separated stable keys, left-to-right). Widths dragged by
        // hand are kept separately - see ClusterColWidthsByHand.
        private void SaveClusterColumnOrder(DataGrid grid)
        {
            if (grid == null) return;
            try
            {
                var order = grid.Columns
                    .Where(c => clusterColumnKeys.ContainsKey(c))
                    .OrderBy(c => c.DisplayIndex)
                    .Select(c => clusterColumnKeys[c]);
                Properties.Settings.Default.ClusterColumnOrder = string.Join(",", order);
                Properties.Settings.Default.Save();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ApplyClusterColumnOrder(DataGrid grid)
        {
            if (grid == null) return;
            try
            {
                string content = (Properties.Settings.Default.ClusterColumnOrder ?? string.Empty).Trim();
                if (string.IsNullOrWhiteSpace(content)) return;

                var keys = content.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
                int index = 0;
                foreach (var key in keys)
                {
                    var col = grid.Columns.FirstOrDefault(c =>
                        clusterColumnKeys.TryGetValue(c, out var k) &&
                        string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
                    if (col != null)
                    {
                        col.DisplayIndex = index;
                        index++;
                    }
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        public bool GetClusterHoverPopupEnabled()
        {
            return clusterHoverPopupEnabled;
        }

        public void SetClusterHoverPopupEnabled(bool enabled)
        {
            clusterHoverPopupEnabled = enabled;
            SaveClusterHoverPopupSetting(enabled);
            if (!enabled)
            {
                if (clusterHoverToolTip != null)
                {
                    clusterHoverToolTip.IsOpen = false;
                }
                SetClusterListCursor(ClusterIdleCursor());
                clusterLastHoverToolTipColumn = null;
            }
        }
    }
}
