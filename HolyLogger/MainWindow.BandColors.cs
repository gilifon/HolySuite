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
    // The color of each band.
    public partial class MainWindow
    {
        private static readonly Dictionary<string, string> DefaultBandColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "160", "#156184" }, { "80", "#903727" }, { "60", "#152F47" }, { "40", "#18A018" },
            { "30", "#F1E00A" }, { "20", "#DC2828" }, { "17", "#751F6B" }, { "15", "#1515CB" },
            { "12", "#47DFF0" }, { "10", "#E87421" }, { "6",  "#FF61EA" },
            { "4", "#666062" },   // The Holy Cluster's own colour for 4 m
            { "VHF", "#5EFFA0" }, { "UHF", "#5ECFFF" }, { "SHF", "#A07CFF" }
        };

        private static Dictionary<string, string> _bandColorCache = null;

        // Single source of truth for band colors: built-in defaults overridden by any colors the
        // user customised via the band-selection checkboxes (stored in ClusterBandColors). The band
        // checkboxes, the cluster list Freq color, and the map spot dots all resolve through here so
        // they always show the exact same color per band.
        private static Dictionary<string, string> GetBandColors()
        {
            if (_bandColorCache != null) return _bandColorCache;
            var colors = new Dictionary<string, string>(DefaultBandColors, StringComparer.OrdinalIgnoreCase);
            try
            {
                string raw = Properties.Settings.Default.ClusterBandColors ?? string.Empty;
                if (!string.IsNullOrWhiteSpace(raw))
                {
                    var saved = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(raw);
                    if (saved != null)
                        foreach (var kv in saved) colors[kv.Key] = kv.Value;
                }
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            _bandColorCache = colors;
            return colors;
        }

        // Resolves a raw band string (e.g. "40", "40M", "70CM") to its color, normalizing it to the
        // same key the band checkboxes use so the colors match exactly. Internal (not private) so
        // BandColorConverter, below, can reuse this single source of truth for the QSO log grid's
        // Band/Frequency columns instead of duplicating the lookup.
        internal static string GetBandColor(string band)
        {
            var colors = GetBandColors();
            string key = ClusterBands.NormalizeClusterBandKey(band);
            if (!string.IsNullOrEmpty(key) && colors.TryGetValue(key, out string c)) return c;
            return "#FF6600";
        }

        // Frozen-brush cache in front of GetBandColor. The cluster grid's FreqForeground and the
        // QSO grid's Band/Frequency cells resolve a brush per cell on every refresh; allocating a
        // BrushConverter + SolidColorBrush each time added constant GC churn. Keyed by hex (a few
        // distinct values), invalidated together with _bandColorCache when the user edits a color.
        private static Dictionary<string, SolidColorBrush> _bandBrushCache = new Dictionary<string, SolidColorBrush>(StringComparer.OrdinalIgnoreCase);

        internal static SolidColorBrush GetBandBrush(string band)
        {
            string hex = GetBandColor(band);
            lock (_bandBrushCache)
            {
                if (!_bandBrushCache.TryGetValue(hex, out SolidColorBrush b))
                {
                    b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                    b.Freeze();   // frozen => shareable across the UI thread and render thread
                    _bandBrushCache[hex] = b;
                }
                return b;
            }
        }

        private void SaveBandColors(Dictionary<string, string> colors)
        {
            try
            {
                Properties.Settings.Default.ClusterBandColors = Newtonsoft.Json.JsonConvert.SerializeObject(colors);
                Properties.Settings.Default.Save();
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            _bandColorCache = null;
            lock (_bandBrushCache) _bandBrushCache.Clear();
        }

        private void EditBandColor(string band)
        {
            if (string.IsNullOrWhiteSpace(band)) return;

            var colors = GetBandColors();
            string currentColorHex = colors.ContainsKey(band) ? colors[band] : "#FF6600";

            // Show color picker dialog
            string newColorHex = PickColorHex(currentColorHex);
            if (string.IsNullOrWhiteSpace(newColorHex)) return; // User cancelled

            // Update the color
            colors[band] = newColorHex;
            SaveBandColors(colors);

            // Rebuild the band selector panel to show the new color
            RebuildClusterBandSelector();
            UpdateBandTextBoxColor();

            // The Radio Control Panel wears the same colours on its band buttons, and paints them once
            // when the buttons are built - so it has to be told, or it keeps the old one.
            try { radioPanel?.RefreshBandColors(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            // Repaint everything already on screen with the new color instead of waiting for the
            // next spot to arrive: the cluster list's Freq color (FreqForeground is re-evaluated on
            // refresh) and the map spot dots.
            try { clusterSpotsDataGrid?.Items.Refresh(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            if (Properties.Settings.Default.ClusterMapEnabled
                && MapControl != null && MapControl.Visibility == Visibility.Visible)
            {
                DoUpdateClusterSpotsOnMap();
            }
        }

        private static string PickColorHex(string currentHex)
        {
            Color current;
            try { current = (Color)ColorConverter.ConvertFromString(currentHex); }
            catch { current = Colors.OrangeRed; }

            using (var dlg = new System.Windows.Forms.ColorDialog())
            {
                dlg.AllowFullOpen = true;
                dlg.FullOpen = true;
                dlg.Color = System.Drawing.Color.FromArgb(current.A, current.R, current.G, current.B);

                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    return null;
                }

                return string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B);
            }
        }
    }
}
