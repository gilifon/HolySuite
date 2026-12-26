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
    // Going to a spot: tuning the radio, the right mode for it, and showing the spot on the map.
    public partial class MainWindow
    {
        private void ShowClusterSpotOnMap(ClusterSpotViewItem spot)
        {
            if (spot == null)
                return;

            if (MapControl == null || MapControl.Visibility != Visibility.Visible)
                return;

            // Don't show map if Empty mode is active
            if (Properties.Settings.Default.MapAreaDisplayMode == 4)
                return;

            // IN A CONTEST WHOSE EXCHANGE IS A GRID (Sukkot) the DX station is placed ONLY by the Grid
            // Locator in the received exchange (his rule) - never by where the cluster server or the
            // country says it is. SetAzimuth draws it once that grid is typed.
            if (_contestRxGridBox != null)
                return;

            if (string.IsNullOrWhiteSpace(TB_MyLocator.Text))
                return;

            try
            {
                // Use the lat/lon stored directly from the server's dx_loc field.
                // Fall back to DXCC locator only when no coordinates were received.
                double dxLat, dxLon;
                if (spot.DxLat.HasValue && spot.DxLon.HasValue)
                {
                    dxLat = spot.DxLat.Value;
                    dxLon = spot.DxLon.Value;
                }
                else
                {
                    string locator = spot.Locator;
                    if (string.IsNullOrWhiteSpace(locator))
                    {
                        var dxcc = CountryLookup.Shared.Resolve((spot.DXCallsign ?? string.Empty).Trim());
                        locator = dxcc != null ? dxcc.Locator : string.Empty;
                    }

                    if (string.IsNullOrWhiteSpace(locator))
                        return;

                    var ll = MaidenheadLocator.LocatorToLatLng(locator);
                    dxLat = ll.Lat;
                    dxLon = ll.Long;
                }

                var homell = MaidenheadLocator.LocatorToLatLng(TB_MyLocator.Text);
                var dxLatLng = new HolyParser.LatLng { Lat = dxLat, Long = dxLon };
                Azimuth = MaidenheadLocator.Azimuth(homell, dxLatLng);
                _homeMapShownAt = DateTime.MinValue;   // a DX map now, not the home map
                _dxMapDrawnAt = DateTime.UtcNow;
                _homeMapTimer?.Stop();   // this map replaces the one that was waiting
                MapControl.ShowMap(dxLat, dxLon, GetMapRadiusKm(), Azimuth, homell.Lat, homell.Long);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        private async void TuneToClusterSpot(ClusterSpotViewItem spot)
        {
            if (spot == null)
            {
                return;
            }

            // Explicitly selecting a spot cancels any earlier F9 dismissal — the user wants it filled.
            _clusterDismissedCall = null;

            // If in edit mode, exit to new mode first before applying cluster spot
            if (state == State.Edit)
            {
                ClearBtn_Click(null, null);
            }

            string freqText = (spot.FreqText ?? string.Empty).Trim();
            if (!double.TryParse(freqText, NumberStyles.Float, CultureInfo.InvariantCulture, out double freqValue) || freqValue <= 0)
            {
                return;
            }

            double freqMhz = freqValue >= 1000 ? (freqValue / 1000.0) : freqValue;
            CaptureClusterUndoState();

            TB_Frequency.Text = freqMhz.ToString("0.0###", CultureInfo.InvariantCulture);
            // Callsign is pulled from the cluster/map, not typed — don't open the suggestions dropdown.
            // Remember this spot's spotter so the map's DE button can center on it (SetAzimuth,
            // triggered by the DX callsign below, reads these).
            _selectedSpotterLat = spot.SpotterLat;
            _selectedSpotterLon = spot.SpotterLon;
            _selectedSpotterDxCall = (spot.DXCallsign ?? string.Empty).Trim().ToUpperInvariant();

            suppressNextCallsignSuggestions = true;
            TB_DXCallsign.Text = (spot.DXCallsign ?? string.Empty).Trim().ToUpperInvariant();

            // Mark this as a cluster-originated fill (like the on-frequency auto-fill does), so that when
            // the radio later tunes off this spot's frequency, the existing "left the frequency" logic in
            // UpdateClusterFrequencyHighlight clears the DX box (and its name/country/locator/QRZ photo).
            // Without this flag a double-clicked spot was treated like a hand-typed call and never cleared,
            // so stale info lingered after tuning away (e.g. re-engaging Live Scale off the spot's freq).
            // Set AFTER the assignment above: setting .Text runs TB_DXCallsign_TextChanged first.
            _clusterAutoFilledDXCall = true;
            _clusterAutoFilledFreqMhz = freqMhz;
            // CAT may still be slewing to this spot. Hold the "is it still on frequency?" rule off until
            // the radio has actually arrived, or it would clear the call the operator just double-clicked.
            _clusterAutoFilledReached = false;
            _clusterAutoFilledAtUtc = DateTime.UtcNow;

            string normalizedMode = NormalizeClusterModeForLogger(spot.Mode);
            SelectLoggerMode(normalizedMode);

            if (!Properties.Settings.Default.EnableOmniRigCAT || Rig == null || Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                return;
            }

            long freqHz = (long)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
            int? rigMode = MapClusterModeToRigMode(normalizedMode, freqMhz);
            var modeToSend = (OmniRig.RigParamX)(rigMode ?? PM_DIG_U);
            await TryTuneRigFrequencyAsync(freqHz, modeToSend);
        }

        private string NormalizeClusterModeForLogger(string clusterMode)
        {
            string mode = (clusterMode ?? string.Empty).Trim().ToUpperInvariant();
            if (mode == "CW")
            {
                return "CW";
            }

            // USB/LSB are user-chosen sidebands (Channels). The logged mode is SSB; the rig mapping
            // (MapClusterModeToRigMode) keeps the exact sideband.
            if (mode == "USB" || mode == "LSB")
            {
                return "SSB";
            }

            if (mode == "SSB" || mode == "FM" || mode == "AM")
            {
                return mode;
            }

            // RTTY has its own entry in the Mode box (and its own MODE in ADIF); the radio goes to
            // the RTTY slot for it (MapClusterModeToRigMode).
            if (mode == "RTTY")
            {
                return "RTTY";
            }

            if (mode == "DIGI" || mode == "FT8" || mode == "PSK")
            {
                return "DIGI";
            }

            return "DIGI";
        }

        private int? MapClusterModeToRigMode(string loggerMode, double freqMhz)
        {
            string mode = (loggerMode ?? string.Empty).Trim().ToUpperInvariant();
            switch (mode)
            {
                case "CW":
                    // NOT a constant: which of OmniRig's two CW modes is CW normal is
                    // read from the connected radio's own OmniRig .ini. See
                    // CwRigModeForConnectedRig in MainWindow.Rig.cs.
                    return CwRigModeForConnectedRig();
                case "USB":
                    return PM_SSB_U;   // explicit sideband (Channels) — honor the operator's choice
                case "LSB":
                    return PM_SSB_L;
                case "SSB":
                    return freqMhz < 10.0 ? PM_SSB_L : PM_SSB_U;
                case "FM":
                    return PM_FM;
                case "AM":
                    return PM_AM;
                case "DIGI":
                case "FT8":
                    return PM_DIG_U;   // data-USB: FT8/PSK/etc. The rig's OmniRig .ini maps DIG_U to
                                       // the actual DATA command.
                case "RTTY":
                    return PM_DIG_L;   // separate slot from FT8/data so the .ini can route RTTY to a
                                       // RTTY/FSK command (RTTY is traditionally lower). OmniRig has no
                                       // native RTTY mode; DIG_L is the closest, per how Log4OM/OmniRig work.
                default:
                    return null;
            }
        }
    }
}
