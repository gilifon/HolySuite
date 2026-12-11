using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using DXCCManager;

namespace HolyLogger
{
    // "YOU WERE SPOTTED": every report that somebody heard the operator - a cluster spot of his
    // callsign, an RBN skimmer, a PSK Reporter reception report - goes into one list, which the
    // Spotted window shows when he opens it from View > Who Spotted Me.
    public partial class MainWindow
    {
        private readonly ObservableCollection<SpottedReport> _spottedReports = new ObservableCollection<SpottedReport>();
        private readonly HashSet<string> _spottedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private SpottedWindow _spottedWindow;

        // The callsign the feeds look for, kept here so their background threads never touch the box.
        private volatile string _spottedMyCall = string.Empty;

        private void RefreshSpottedMyCall()
        {
            try { _spottedMyCall = CallsignIdentity.Base(TB_MyCallsign != null ? TB_MyCallsign.Text : string.Empty).ToUpperInvariant(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private bool IsSpottedMe(string callsign)
        {
            string me = _spottedMyCall;
            return me.Length > 0 && CallsignIdentity.Same(callsign, me);
        }

        // Any thread. A report already in the list (same key) is dropped.
        private void ReportSpotted(SpottedReport report)
        {
            if (report == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    // NOT A CALLSIGN ("WESSEX", a PSK Reporter receiver's own name): no country at all
                    // (his decision, 2026-12-11). A country made from a name that is not a callsign is
                    // a guess - PSK Reporter called WESSEX, in England, "United States" for its W. Its
                    // dot is still drawn where its locator says; with no locator it gets no dot.
                    bool isCall = CallsignIdentity.LooksLikeCallsign(StripSkimmerSuffix(report.HeardBy));
                    if (!isCall) report.Country = string.Empty;
                    bool needCountry = isCall && string.IsNullOrEmpty(report.Country);
                    bool needPlace = isCall && (!report.Lat.HasValue || !report.Lon.HasValue);
                    if ((needCountry || needPlace) && !string.IsNullOrWhiteSpace(report.HeardBy))
                    {
                        try
                        {
                            var dxcc = CountryLookup.Shared.Resolve(StripSkimmerSuffix(report.HeardBy));
                            if (needCountry) report.Country = dxcc != null ? dxcc.Name : string.Empty;
                            if (needPlace && dxcc != null && HolyParser.MaidenheadLocator.IsValidLocator(dxcc.Locator))
                            {
                                var ll = HolyParser.MaidenheadLocator.LocatorToLatLng(dxcc.Locator);
                                report.Lat = ll.Lat; report.Lon = ll.Long;
                            }
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }

                    if (!_spottedKeys.Add(report.Key ?? Guid.NewGuid().ToString())) return;

                    // Newest on top, by its own time: PSK Reporter answers late and out of order.
                    int at = 0;
                    while (at < _spottedReports.Count && _spottedReports[at].TimeUtc > report.TimeUtc) at++;
                    _spottedReports.Insert(at, report);
                    while (_spottedReports.Count > 2000)
                    {
                        var gone = _spottedReports[_spottedReports.Count - 1];
                        _spottedReports.RemoveAt(_spottedReports.Count - 1);
                        if (gone.Key != null) _spottedKeys.Remove(gone.Key);
                    }

                    // The window never opens by itself (his decision, 2026-12-11): it is a tool he opens
                    // from View > Who Spotted Me. The reports are collected all the time, so it shows
                    // everything since the program started.
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));
        }

        // From the menu only: opened, or - already open - brought to the front and restored if minimized.
        private void OpenSpottedWindow()
        {
            if (_spottedWindow == null)
            {
                _spottedWindow = new SpottedWindow(_spottedReports, _spottedMyCall, SpottedHome) { Owner = this };
                _spottedWindow.Closed += (s, e) => _spottedWindow = null;
                _spottedWindow.Show();
                return;
            }
            if (_spottedWindow.WindowState == WindowState.Minimized) _spottedWindow.WindowState = WindowState.Normal;
            _spottedWindow.Activate();
        }

        // The middle of the Spotted map: My Locator, or else the centre of my callsign's country.
        private HolyParser.LatLng? SpottedHome()
        {
            try
            {
                string loc = TB_MyLocator != null ? (TB_MyLocator.Text ?? string.Empty).Trim() : string.Empty;
                if (HolyParser.MaidenheadLocator.IsValidLocator(loc)) return HolyParser.MaidenheadLocator.LocatorToLatLng(loc);
                var dxcc = CountryLookup.Shared.Resolve(_spottedMyCall);
                if (dxcc != null && HolyParser.MaidenheadLocator.IsValidLocator(dxcc.Locator))
                    return HolyParser.MaidenheadLocator.LocatorToLatLng(dxcc.Locator);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        private void SpottedMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RefreshSpottedMyCall();
                OpenSpottedWindow();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // "DL8LAS-#" (an RBN skimmer) and "4X1ZZ-1" (a cluster node) resolve as the callsign before the dash.
        private static string StripSkimmerSuffix(string call)
        {
            string c = (call ?? string.Empty).Trim();
            int dash = c.IndexOf('-');
            return dash > 0 ? c.Substring(0, dash) : c;
        }
    }
}
