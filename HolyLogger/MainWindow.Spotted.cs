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
                _spottedWindow = new SpottedWindow(_spottedReports, _spottedMyCall, SpottedHome, SpottedRadioBridge()) { Owner = this };
                _spottedWindow.Closed += (s, e) => _spottedWindow = null;
                _spottedWindow.Show();
                return;
            }
            if (_spottedWindow.WindowState == WindowState.Minimized) _spottedWindow.WindowState = WindowState.Normal;
            _spottedWindow.Activate();
        }

        // THE RADIO UNDER THE SPOTTED WINDOW (his request, 2026-12-15): the frequency on an LED like the
        // main window's, a CW button that puts the radio on CW, and a CALL button that sends his own
        // text at 20 WPM - "CQ" and his callsign, which is what the RBN skimmers need to report him.
        // The window only asks; everything is done here, the way the Msg buttons do it.
        private const int SpottedCallNumber = 9;    // the Msg buttons are 1-4: 9 lights none of them

        private SpottedRadio SpottedRadioBridge()
        {
            return new SpottedRadio
            {
                FreqHz = () => { try { return IsCatLive() ? RxFrequencyHz() : 0; } catch { return 0; } },
                IsCw = () => { try { return IsCatLive() && GetNormalizedRigMode() == "CW"; } catch { return false; } },
                CatLive = () => { try { return IsCatLive(); } catch { return false; } },
                SetCw = () =>
                {
                    try
                    {
                        double khz = RxFrequencyHz() / 1000.0;
                        if (khz > 0) TuneRadioToKhz(khz, "CW");
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                },
                Sending = () => activeVoiceMessageNumber == SpottedCallNumber || pendingVoiceMessageNumber == SpottedCallNumber,
                SendCall = w => SendSpottedCall(w),
            };
        }

        // AT 20 WPM (his request): the radio's keyer is put at 20 for the call, and back at his own
        // speed once it has gone out. A radio that never said its speed has none to go back to; it is
        // left at 20 and the log says so. From a COM port without CAT speed the port keys at 20 anyway.
        private const int SpottedCallWpm = 20;
        private int _spottedSpeedBack;                     // the speed to put back, 0 = none
        private System.Windows.Threading.DispatcherTimer _spottedSpeedWatch;

        private void SendSpottedCall(Window from)
        {
            try
            {
                // Pressed while it is going out: the Msg buttons' own way stops it.
                bool sending = activeVoiceMessageNumber == SpottedCallNumber || pendingVoiceMessageNumber == SpottedCallNumber;
                string text = Properties.Settings.Default.SpottedCallText ?? string.Empty;
                if (!sending)
                {
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        HolyMessageBox.ShowWarning("The CALL text is empty. Right-click CALL to write it.", "CALL", from);
                        return;
                    }
                    string problem = DescribeCwMacroProblem(text);
                    if (problem != null)
                    {
                        HolyMessageBox.ShowWarning("The CALL text cannot be sent: " + problem + ".", "CALL", from);
                        return;
                    }
                    SpottedSpeedTo20();
                }
                TriggerCwTextMessage(SpottedCallNumber, text);
                if (!sending && (activeVoiceMessageNumber == SpottedCallNumber || pendingVoiceMessageNumber == SpottedCallNumber))
                    WatchSpottedSpeedBack();
                else
                    SpottedSpeedBack();   // nothing went out, or it was stopped
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void SpottedSpeedTo20()
        {
            if (CwByPort && !PortFollowsRadio) return;              // the port keys at 20 already
            if (cwSpeedOffset != 0) return;                         // a macro has the speed now: leave it
            string rigType = NormalizeRigType(Rig != null ? Rig.RigType : null);
            if (CwRadio.BuildCwSpeedCommand(rigType, SpottedCallWpm) == null) return;   // this radio's speed cannot be set
            if (cwRadioWpm == SpottedCallWpm) return;
            if (_spottedSpeedBack == 0) _spottedSpeedBack = cwRadioWpm;   // 0 when the radio never said
            if (_spottedSpeedBack == 0) Log.Warn("CALL: the radio has not said its CW speed - it stays at 20 WPM after the call.");
            SetRadioCwSpeed(rigType, SpottedCallWpm);
        }

        private void SpottedSpeedBack()
        {
            int back = _spottedSpeedBack;
            _spottedSpeedBack = 0;
            if (back <= 0 || back == SpottedCallWpm) return;
            try { SetRadioCwSpeed(NormalizeRigType(Rig != null ? Rig.RigType : null), back); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The speed goes back once the call has gone out (the Msg buttons' end watch clears the number).
        private void WatchSpottedSpeedBack()
        {
            if (_spottedSpeedBack == 0) return;
            if (_spottedSpeedWatch == null)
            {
                _spottedSpeedWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                _spottedSpeedWatch.Tick += (s, e) =>
                {
                    if (activeVoiceMessageNumber == SpottedCallNumber || pendingVoiceMessageNumber == SpottedCallNumber) return;
                    _spottedSpeedWatch.Stop();
                    SpottedSpeedBack();
                };
            }
            if (!_spottedSpeedWatch.IsEnabled) _spottedSpeedWatch.Start();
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
