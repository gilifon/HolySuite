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
    // Looking a callsign up on QRZ.com: the connection, one callsign, and the whole log.
    public partial class MainWindow
    {
        // Tracks the last known QRZ.com connection state, so the QRZ icon's click can branch:
        // connected -> normal QRZ lookup; not connected -> open the QRZ Service options page.
        private bool _qrzConnected = true;

        // The state that icon shows, readable from the other windows: their right-click "Open QRZ
        // Page" is offered only while there is a QRZ session to open a page with. UI thread only -
        // it walks the window list.
        internal static bool QrzIsConnected()
        {
            if (Application.Current == null) return false;
            foreach (Window w in Application.Current.Windows)
                if (w is MainWindow) return ((MainWindow)w)._qrzConnected;
            return false;
        }

        // Callsigns that QRZ returned no data for — skip them on subsequent service runs this session.
        private readonly HashSet<string> _qrzNoData = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Reflects QRZ.com connectivity on the main-window QRZ icon: the normal blue globe
        // (Images/qrz.png) when we have a working QRZ session, or the grayed globe + red "!" badge
        // (Images/qrz_off.png) when there is no connection to QRZ.com. Safe to call from any thread.
        private void SetQrzConnected(bool connected)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => SetQrzConnected(connected)));
                return;
            }
            _qrzConnected = connected;
            QRZBtn.Source = connected ? qrz_on_path : qrz_off_path;
            QRZBtn.ToolTip = connected
                ? "Get Data from QRZ.com and open the callsign's QRZ.com page"
                : "No connection to QRZ.com — QRZ lookups are unavailable";
            // The red "!" badge appears over the icon only when there is no QRZ.com connection.
            QrzNoConnBadge.Visibility = connected ? Visibility.Collapsed : Visibility.Visible;
        }

        // "Not found: <call>" is QRZ's answer about the callsign. Any other error is about the session
        // itself - "Session Timeout", "Invalid session key" - and a new login is the cure.
        private static bool IsQrzSessionError(string errorText)
        {
            return !string.IsNullOrWhiteSpace(errorText)
                && !errorText.TrimStart().StartsWith("Not found", StringComparison.OrdinalIgnoreCase)
                && !IsQrzTooMany(errorText);
        }

        // "Too many lookups too quickly": QRZ refuses for a while. A new login does not help, and 17,000 more
        // questions make it worse (4X1ZQ, 2026-12-29).
        private static bool IsQrzTooMany(string errorText)
        {
            return errorText != null && errorText.IndexOf("too many", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>One answer of QRZ about a callsign, and why it holds no locator.</summary>
        internal sealed class QrzAnswer
        {
            public string Name = "", Grid = "", Call = "", State = "", CqZone = "", ItuZone = "", Error, Key;   // Call: whose page it is, not always the one asked for
            public bool Found;         // QRZ knows the callsign
            public bool TooMany;       // QRZ refuses for a while
            public bool NoLogin;       // not logged in to QRZ
            public bool FreeAccount;   // QRZ says "non-subscriber"
            public bool Failed;        // no answer at all: no internet. Not the same as "no locator"
        }

        internal static QrzAnswer ReadQrzAnswer(int httpStatus, string xml)
        {
            if (httpStatus == 429) return new QrzAnswer { TooMany = true };   // its text need not be XML
            XDocument xDoc = XDocument.Parse(xml);
            XNamespace ns = xDoc.Root.GetDefaultNamespace();
            Func<string, string> of = n => xDoc.Root.Descendants(ns + n).FirstOrDefault()?.Value;
            string error = of("Error"), last = of("name");
            var a = new QrzAnswer
            {
                Error = error, Key = of("Key"), TooMany = IsQrzTooMany(error),
                Found = xDoc.Root.Descendants(ns + "call").Any(),
                FreeAccount = (of("SubExp") ?? "").IndexOf("non-subscriber", StringComparison.OrdinalIgnoreCase) >= 0
            };
            if (a.Found) { a.Name = (of("fname") ?? "") + (last == null ? "" : " " + last); a.Grid = of("grid") ?? ""; a.Call = (of("call") ?? "").Trim();
                           a.State = (of("state") ?? "").Trim(); a.CqZone = (of("cqzone") ?? "").Trim(); a.ItuZone = (of("ituzone") ?? "").Trim(); }
            return a;
        }

        // The station's own grid in QRZ's answer. null: QRZ sent none (a free account never gets it).
        internal static string GridInQrzAnswer(XDocument answer)
        {
            XNamespace ns = answer.Root.GetDefaultNamespace();
            string grid = (string)answer.Root.Descendants(ns + "grid").FirstOrDefault();
            return string.IsNullOrWhiteSpace(grid) ? null : grid.Trim().ToUpper();
        }

        // THE DX LOCATOR BOX GOES INTO THE LOG, SO IT HOLDS ONLY THE STATION'S OWN GRID (4Z1TL, 2026-12-30).
        // QRZGrid is the country's center until QRZ gives a grid, and that center was written here: 4X1ZQ was
        // logged in KM71JH, and lives in KM72KC. The map and the antenna still use the center.
        // dxcall: the callsign may have been changed while the photo was waited for.
        private void FillDxLocatorFromQrz(string dxcall, string ownGrid)
        {
            if (dxcall == (TB_DXCallsign.Text ?? string.Empty).Trim()) SetDXLocator(ownGrid);
        }

        // A STATION AWAY FROM HOME NEVER GETS ITS HOME LOCATOR (his rule, said more than once; 2027-01-01). EA6/DK5ON is in
        // the Balearic Islands, and QRZ knows DK5ON in Germany. So the callsign is asked for as it is written, and
        // the place is taken only from a page of that very callsign. From the page of the home call only what goes
        // with the person is taken: the name and the photo. Every lookup that fills a contact goes by this.
        // DK5ON/P is not away: nobody can tell where it is, and it is in its own country.
        internal static bool IsAway(string call)
        {
            string c = (call ?? string.Empty).Trim().ToUpperInvariant();
            return LogVerifierWindow.MayHaveOwnPage(c) || c.EndsWith("/MM") || c.EndsWith("/AM");
        }

        /// <summary>The page found for this callsign tells where the station lives, not where it is.</summary>
        internal static bool IsHomePage(string call, string page) { return IsAway(call) && !LogVerifierWindow.IsOwnPage(call, page); }

        // The locator of a page, or "" when it is not where the station is. A page of EA6/DK5ON that still has the
        // German locator is no help either, so for a station away it must be in the country of the callsign.
        internal static string GridWhereItIs(string call, string page, string grid)
        {
            if (!IsAway(call)) return grid ?? string.Empty;
            if (IsHomePage(call, page)) return string.Empty;
            return HamQthGridToUse(grid, CountryLookup.Shared.Resolve(call.Trim())?.Name) ?? string.Empty;
        }

        internal static HamQthAnswer WithoutHome(string call, HamQthAnswer a)
        {
            if (!a.Found || !IsAway(call)) return a;
            if (IsHomePage(call, a.Call)) return new HamQthAnswer { Found = true, Answered = true, Name = a.Name, Call = a.Call };
            a.Grid = GridWhereItIs(call, a.Call, a.Grid);
            return a;
        }

        // THE ZONES OF A WEB PAGE, when they are possible in the country of the QSO (him, 2027-01-01). Some stations swapped
        // the two on their page: OK2IOZ has CQ 28 there, and the Czech Republic is all in 15. The box keeps what it had,
        // and the operator is told.
        private void TakeZones(string site, string call, string cq, string itu)
        {
            DXCC country = _countryPickedCode > 0 ? CountryLookup.Shared.EntityDetails(_countryPickedCode) : CountryLookup.Shared.Resolve(call);
            string told = RefusedZones(site, call, country, TB_CQZone.Text, TB_ITUZone.Text, ref cq, ref itu);
            if (cq != null) TB_CQZone.Text = cq;
            if (itu != null) TB_ITUZone.Text = itu;
            if (told == null) return;
            Log.Warn("Zones for " + call + ": " + told + " Now CQ " + TB_CQZone.Text + ", ITU " + TB_ITUZone.Text);
            ShowZoneMessage(told);
        }

        // A zone that is not possible is changed to the right one: what the box has now, or the zone of the callsign in
        // cty.dat. The answer is what to tell the operator, or null. Both values are in it: he sees the right one in the box,
        // and a message with the wrong one alone was not clear (him, 2027-01-01).
        internal static string RefusedZones(string site, string call, DXCC country, string cqNow, string ituNow, ref string cq, ref string itu)
        {
            string wrongCq = Refuse(call, country, cqNow, ref cq, false), wrongItu = Refuse(call, country, ituNow, ref itu, true);
            if (wrongCq == null && wrongItu == null) return null;
            // The usual mistake. The same two numbers twice, the other way round, are hard to read (him, 2027-01-01).
            if (wrongCq != null && wrongCq == itu && wrongItu == cq) return "The CQ and ITU zones are swapped on " + site + ". Corrected.";
            return "Wrong " + ZoneWords(wrongCq, wrongItu) + " on " + site + ". Corrected to " + ZoneWords(wrongCq == null ? null : cq, wrongItu == null ? null : itu) + ".";
        }

        private static string ZoneWords(string cq, string itu)
        {
            return string.Join(", ", new[] { cq == null ? null : "CQ " + cq, itu == null ? null : "ITU " + itu }.Where(z => z != null));
        }

        private static string Refuse(string call, DXCC country, string now, ref string value, bool itu)
        {
            string given = value = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            int zone, inBox;
            if (!int.TryParse(given, out zone) || LogVerifierWindow.IsAtSeaOrInTheAir(call) || !CountryLookup.Shared.ZoneIsImpossible(call, country, DateTime.UtcNow, zone, itu)) return null;
            bool good = int.TryParse(now, out inBox) && !CountryLookup.Shared.ZoneIsImpossible(call, country, DateTime.UtcNow, inBox, itu);
            int right = good ? inBox : itu ? country.ItuZone : country.CqZone;
            value = right > 0 ? right.ToString(CultureInfo.InvariantCulture) : null;
            return zone == 0 || value == null ? null : given;      // 0 is a page with no zone: nothing to tell
        }

        // Under the zone boxes. It goes by itself, with a click, or with the next callsign.
        private DispatcherTimer _zoneMessageTimer;
        private void ShowZoneMessage(string text)
        {
            if (!TB_CQZone.IsVisible) return;
            L_ZoneMessage.Text = text;
            ZoneMessage.Margin = new Thickness(11, TB_CQZone.Margin.Top + TB_CQZone.Height + 3, 0, 0);
            ZoneMessage.Visibility = Visibility.Visible;
            if (_zoneMessageTimer == null)
            {
                _zoneMessageTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
                _zoneMessageTimer.Tick += (s, e) => HideZoneMessage();
            }
            _zoneMessageTimer.Stop();
            _zoneMessageTimer.Start();
        }

        private void HideZoneMessage()
        {
            _zoneMessageTimer?.Stop();
            ZoneMessage.Visibility = Visibility.Collapsed;
        }

        // THE LOG FIXER IN THE LINE AT THE FOOT OF THIS WINDOW (his design, 2027-01-01): a bar in two colours that fills while
        // the internet is asked, as wide as the free space is at that moment. At the end it is orange, and stays until it is
        // clicked or the Log Fixer is looked at: an hour may have passed, and he may be away.
        // done: the part that is done, 0 to 1. Null: a word for him. texts: the longest that fits is shown. One of two lines is in
        // small letters: beside a long radio name there is no room for more, and "1%" alone told him nothing (2027-01-01).
        private LogVerifierWindow _noticeOf;
        private double? _noticeDone;
        private string[] _noticeTexts;

        internal void ShowFixerNotice(LogVerifierWindow fixer, double? done, params string[] texts)
        {
            if (_noticeOf != fixer)
            {
                HideFixerNotice(null, null);
                _noticeOf = fixer;
                fixer.Activated += FixerLookedAt;
                fixer.StateChanged += FixerLookedAt;
                fixer.Closed += HideFixerNotice;
            }
            _noticeDone = done;
            _noticeTexts = texts;
            FixerBar.Visibility = Visibility.Visible;
            DrawFixerBar();
        }

        private void DrawFixerBar()
        {
            if (_noticeOf == null) return;
            if (_noticeDone == null) FixerBar.Background = new SolidColorBrush(Color.FromRgb(0xEF, 0x6C, 0x00));
            else
            {
                Color full = Color.FromRgb(0x81, 0xC7, 0x84), rest = Color.FromRgb(0xF1, 0xF1, 0xF1);
                FixerBar.Background = new LinearGradientBrush(new GradientStopCollection { new GradientStop(full, 0), new GradientStop(full, _noticeDone.Value),
                                                              new GradientStop(rest, _noticeDone.Value), new GradientStop(rest, 1) }, 0);
            }
            FixerBar.BorderBrush = new SolidColorBrush(_noticeDone == null ? Color.FromRgb(0xA3, 0x4A, 0x00) : Color.FromRgb(0x2E, 0x7D, 0x32));
            L_FixerBar.Foreground = _noticeDone == null ? Brushes.White : Brushes.Black;

            string fits = _noticeTexts.FirstOrDefault(s =>
            {
                L_FixerBar.Text = s;
                L_FixerBar.FontSize = s.Contains("\n") ? 12 : 16;
                L_FixerBar.LineHeight = s.Contains("\n") ? 13 : 20;
                L_FixerBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return L_FixerBar.DesiredSize.Width <= FixerBar.ActualWidth - 8;
            });
            L_FixerBar.Text = fits ?? "";
            bool over = _noticeDone == null && fits == null;      // no room for even the shortest word
            FixerBar.ToolTip = _noticeTexts[0] + (_noticeDone == null ? "" : "\nThe Log Fixer looks up your callsigns on the internet. Click to see it.");
            FixerBar.Opacity = fits == null ? 0 : 1;              // not collapsed: it must hear when there is room again
            Btn_FixerNotice.Content = _noticeTexts[0];
            Btn_FixerNotice.Visibility = over ? Visibility.Visible : Visibility.Collapsed;
        }

        private void FixerBar_SizeChanged(object sender, SizeChangedEventArgs e) { DrawFixerBar(); }

        private void FixerLookedAt(object sender, EventArgs e)
        {
            if (_noticeOf != null && _noticeDone == null && _noticeOf.WindowState != WindowState.Minimized) HideFixerNotice(null, null);
        }

        internal void HideFixerNotice(object sender, EventArgs e)
        {
            if (_noticeOf != null) { _noticeOf.Activated -= FixerLookedAt; _noticeOf.StateChanged -= FixerLookedAt; _noticeOf.Closed -= HideFixerNotice; }
            _noticeOf = null;
            FixerBar.Visibility = Btn_FixerNotice.Visibility = Visibility.Collapsed;
        }

        private void Btn_FixerNotice_Click(object sender, RoutedEventArgs e) { _noticeOf?.BringForward(); }

        private void ZoneMessage_MouseUp(object sender, System.Windows.Input.MouseButtonEventArgs e) { HideZoneMessage(); }

        // QRZ FIRST, THEN HamQTH FOR WHAT IS STILL MISSING. A free QRZ account gets no locator, and an operator with no
        // QRZ login gets nothing at all (4X1ZQ, 2026-12-31). Only empty boxes are filled: what QRZ gave, or what the
        // operator typed meanwhile, stays.
        private async void GetQrzData()
        {
            int revision = callsignLookupRevision;
            string dxcall = (TB_DXCallsign.Text ?? string.Empty).Trim();
            await AskQrzForForm();
            Func<bool> moved = () => revision != callsignLookupRevision || dxcall != (TB_DXCallsign.Text ?? string.Empty).Trim();
            bool noGrid = string.IsNullOrWhiteSpace(TB_DXLocator.Text);
            if (moved() || dxcall.Length < 3 || !isNetworkAvailable || !HamQthService.Ready) return;
            if (!noGrid && !string.IsNullOrWhiteSpace(FName)) return;

            var clock = System.Diagnostics.Stopwatch.StartNew();
            string bare = Services.getBareCallsign(dxcall);
            HamQthAnswer a = IsAway(dxcall) ? await HamQthService.LookUpAsync(dxcall) : new HamQthAnswer();
            if (!a.Found && !moved()) a = await HamQthService.LookUpAsync(bare);
            if (moved()) return;
            a = WithoutHome(dxcall, a);
            string grid = HamQthGridToUse(a.Grid, Country);
            Log.Warn("HamQTH lookup for " + bare + ": " + (!a.Answered ? "no answer" : !a.Found ? "not known there" : "found, "
                     + (a.Grid.Length == 0 ? "no locator" : grid == null ? "its locator is not in " + Country : "with a locator"))
                     + " | " + clock.ElapsedMilliseconds + " ms");
            if (!a.Found) return;

            if (string.IsNullOrWhiteSpace(FName)) FName = a.Name;
            if (string.IsNullOrWhiteSpace(TB_QTH.Text)) TB_QTH.Text = a.Qth;
            if (string.IsNullOrWhiteSpace(TB_State.Text)) TB_State.Text = a.State;
            TakeZones("HamQTH.com", dxcall, string.IsNullOrWhiteSpace(TB_CQZone.Text) ? a.CqZone : null, string.IsNullOrWhiteSpace(TB_ITUZone.Text) ? a.ItuZone : null);
            if (grid != null && string.IsNullOrWhiteSpace(TB_DXLocator.Text))
            {
                QRZGrid = grid;
                SetDXLocator(grid);
                SetAzimuth();
            }
        }

        // HamQTH gives the home locator, also for EA6/DK5ON. It goes into the log, so it is used only when it is in the
        // country of the contact. A country without a held border cannot be checked, and then it is taken. Else null.
        internal static string HamQthGridToUse(string grid, string country)
        {
            if (string.IsNullOrWhiteSpace(grid) || LogVerifierWindow.IsNoLocator(grid)) return null;
            try { MaidenheadLocator.LocatorToLatLng(grid); }
            catch { return null; }
            double km, allowed;
            return LogVerifierWindow.TryCheckLocator((country ?? string.Empty).Trim(), grid, out km, out allowed) && km > allowed ? null : grid;
        }

        private async Task AskQrzForForm(bool isRetry = false)
        {
            // Snapshot the lookup revision up front. Typing another character, and clearing the form
            // with F9 or Add-with-F1 (both empty the DX-callsign box, which bumps this counter), all
            // change it — so a QRZ response that comes back after the operator has moved on is
            // discarded instead of writing stale ITU/CQ zones, name, etc. onto a cleared/different
            // callsign. This mirrors the revision guard already used for the QRZ photo below.
            int revisionAtStart = callsignLookupRevision;
            // A FAILURE IS LATE TOO, AND LATER THAN ANY ANSWER: a request that hangs gives up after 20 seconds.
            // It used to empty the name, state, town and photo of whatever station was on the form by then. So
            // after every wait, a good end or a bad one, this is asked first.
            string callAtStart = (TB_DXCallsign.Text ?? string.Empty).Trim();
            Func<bool> movedOn = () => revisionAtStart != callsignLookupRevision || callAtStart != (TB_DXCallsign.Text ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(SessionKey) && isNetworkAvailable)
            {
                // Await the login instead of blocking the UI thread on a synchronous web request.
                _SessionKey = await Helper.LoginToQRZAsync();
                if (movedOn()) return;   // the callsign on the form now has a lookup of its own
            }
            if (!string.IsNullOrWhiteSpace(SessionKey) && !string.IsNullOrWhiteSpace(TB_DXCallsign.Text) && TB_DXCallsign.Text.Trim().Length >=3)
            {
                string dxcall = TB_DXCallsign.Text.Trim();
                string bare_dxcall = Services.getBareCallsign(dxcall);
                bool away = IsAway(dxcall);

                try
                {
                    string baseRequest = "https://xmldata.qrz.com/xml/current/?s=";
                    // Started on a background thread, not here. Awaiting is not enough on .NET Framework:
                    // the proxy for a request is resolved on whichever thread STARTS it, before the call
                    // goes off on its own. With "automatically detect proxy settings" on - the Windows
                    // default, and what hotel and club networks run - that resolution can take a moment,
                    // and this method runs on every callsign the operator types. The startup code dodges
                    // the same trap for the QRZ login; this is the typing path, where it matters more.
                    string lookupUrl = baseRequest + SessionKey + ";callsign=", askFirst = away ? dxcall : bare_dxcall;
                    long askedAt = _sinceCallsignTyped.ElapsedMilliseconds;   // these times: ms after the last key
                    long lookupMs = 0;   // QRZ's own time, taken off the window's thread: a busy window is not counted in it
                    var response = await Task.Run(async () =>
                    {
                        var lookupTook = System.Diagnostics.Stopwatch.StartNew();
                        var answer = await _sharedHttpClient.GetAsync(lookupUrl + askFirst).ConfigureAwait(false);
                        // No page of EA6/DK5ON: the page of DK5ON, for the name and the photo.
                        if (away && (await answer.Content.ReadAsStringAsync().ConfigureAwait(false)).IndexOf("<Error>Not found", StringComparison.OrdinalIgnoreCase) >= 0)
                            answer = await _sharedHttpClient.GetAsync(lookupUrl + bare_dxcall).ConfigureAwait(false);
                        lookupMs = lookupTook.ElapsedMilliseconds;
                        return answer;
                    });
                    var responseFromServer = await response.Content.ReadAsStringAsync();
                    long takenAt = _sinceCallsignTyped.ElapsedMilliseconds;   // the window's thread has the answer in hand
                    XDocument xDoc = XDocument.Parse(responseFromServer);
                    XNamespace ns = xDoc.Root.GetDefaultNamespace();

                    if (revisionAtStart == callsignLookupRevision && !string.IsNullOrWhiteSpace(SessionKey) && !string.IsNullOrWhiteSpace(TB_DXCallsign.Text) && (dxcall == TB_DXCallsign.Text.Trim()))
                    {
                        IEnumerable<XElement> xref = xDoc.Root.Descendants(ns + "xref");
                        IEnumerable<XElement> call = xDoc.Root.Descendants(ns + "call");
                        IEnumerable<XElement> error = xDoc.Root.Descendants(ns + "Error");

                        if (call.Count() > 0 || xref.Count() > 0)
                        {
                            IEnumerable<XElement> fname = xDoc.Root.Descendants(ns + "fname");
                            if (fname.Count() > 0)
                                FName = fname.FirstOrDefault().Value;
                            else
                                FName = "";

                            IEnumerable<XElement> lname = xDoc.Root.Descendants(ns + "name");
                            if (lname.Count() > 0)
                                FName += " " + lname.FirstOrDefault().Value;

                            //****************** AZIMUTH *****************//
                            IEnumerable<XElement> lat = xDoc.Root.Descendants(ns + "lat");
                            if (lat.Count() > 0)
                                QRZLat = lat.FirstOrDefault().Value;

                            IEnumerable<XElement> lon = xDoc.Root.Descendants(ns + "lon");
                            if (lon.Count() > 0)
                                QRZLon = lon.FirstOrDefault().Value;

                            string page = call.Select(c => c.Value).FirstOrDefault();
                            bool home = IsHomePage(dxcall, page);      // where it lives: not its place now
                            string ownGrid = GridInQrzAnswer(xDoc);
                            if (away && string.IsNullOrEmpty(ownGrid = GridWhereItIs(dxcall, page, ownGrid))) ownGrid = null;
                            if (ownGrid != null) QRZGrid = ownGrid;     // else the map keeps the country's center

                            // Override the offline (cty.dat) zones with QRZ ONLY when QRZ actually
                            // provides them. Many records (e.g. DXpeditions like VP6D) carry no
                            // zone fields; blanking them here would wipe the good cty.dat values.
                            if (!home) TakeZones("QRZ.com", dxcall, xDoc.Root.Descendants(ns + "cqzone").FirstOrDefault()?.Value,
                                                 xDoc.Root.Descendants(ns + "ituzone").FirstOrDefault()?.Value);

                            IEnumerable<XElement> stateEl = xDoc.Root.Descendants(ns + "state");
                            TB_State.Text = !home && stateEl.Count() > 0 ? stateEl.FirstOrDefault().Value.Trim() : string.Empty;

                            // The station's town. QRZ has no field called "qth": its mailing address is
                            // split into addr1 (house number and street) and addr2 (the city), so addr2
                            // is what ADIF calls QTH. Nothing extra is requested for it - the lookup
                            // already returns the whole record.
                            XElement qthEl = xDoc.Root.Descendants(ns + "addr2").FirstOrDefault();
                            TB_QTH.Text = !home && qthEl != null ? qthEl.Value.Trim() : string.Empty;

                            // Defer the QRZ photo: only fetch it once the operator has stayed on this
                            // callsign for a short predefined time. If they keep typing/correcting,
                            // callsignLookupRevision changes and the image download is skipped entirely.
                            int photoRevision = callsignLookupRevision;
                            await Task.Delay(QrzPhotoDelayMs);
                            if (photoRevision == callsignLookupRevision
                                && dxcall == (TB_DXCallsign.Text ?? string.Empty).Trim())
                            {
                                try
                                {
                                    IEnumerable<XElement> image = xDoc.Root.Descendants(ns + "image");
                                    string xmlImageUrl = image.Select(i => i.Value).FirstOrDefault();
                                    // QRZ's <image> is documented as the callsign's primary image - the
                                    // photo on its main page - and there is no request option to ask for
                                    // any other one. No <image> means no photo, so SetQrzPhoto clears it.
                                    // What used to stand here instead was a fallback that scraped the
                                    // profile page and took the FIRST cdn-bio.qrz.com link in the HTML,
                                    // which is not necessarily the main photo: for one user it returned a
                                    // picture embedded in the biography while another user, whose QRZ
                                    // account did return <image>, saw the right one for the same callsign.
                                    // Why a photo was or was not shown, so a "no QRZ photo" report can be
                                    // answered from the log. SubExp is QRZ's own word on the account's
                                    // XML subscription ("non-subscriber" or an expiry date).
                                    string subExp = xDoc.Root.Descendants(ns + "SubExp").Select(i => i.Value).FirstOrDefault();
                                    Log.Warn("QRZ photo for " + bare_dxcall + ": "
                                             + (string.IsNullOrWhiteSpace(xmlImageUrl) ? "QRZ sent no image" : "QRZ sent an image")
                                             + " | QRZ answered in " + lookupMs + " ms"
                                             + " | after the last key: asked at " + askedAt + ", answer taken at " + takenAt
                                             + ", name shown at " + _sinceCallsignTyped.ElapsedMilliseconds + " ms"
                                             + " | Show Photo From QRZ=" + Properties.Settings.Default.ShowPhotoFromQRZ
                                             + " | picture area mode=" + Properties.Settings.Default.MapAreaDisplayMode
                                             + " | QRZ subscription=" + (subExp ?? "(not given)"));
                                    SetQrzPhoto(xmlImageUrl);
                                }
                                catch (Exception ex)
                                {
                                    Log.Warn("QRZ photo for " + bare_dxcall + ": failed - " + ex.Message);
                                    ClearQrzPhoto();
                                }
                            }

                            if (movedOn()) return;   // the wait above: the map and the locator are for this station only

                            // AFTER the photo was asked for: drawing the map takes 0.1-0.2 s, and the photo
                            // downloads meanwhile.
                            SetAzimuth();
                            FillDxLocatorFromQrz(dxcall, ownGrid);
                            //*************************************************//

                            string key = xDoc.Root.Descendants(ns + "Key").FirstOrDefault().Value;
                            if (SessionKey != key)
                                if (isNetworkAvailable) _SessionKey = await Helper.LoginToQRZAsync();
                        }
                        else if (error.Count() > 0)
                        {
                            string errorText = error.FirstOrDefault().Value ?? string.Empty;

                            // THE SESSION ENDED. QRZ ends a login after a while - typically overnight -
                            // and answers "Session Timeout" instead of the record. That answer used to
                            // throw below (it has no ':' to split on) and nothing logged in again, so
                            // lookups stayed dead until a restart (4X4ZP, 8.9.14). Log in and ask once more.
                            if (IsQrzSessionError(errorText))
                            {
                                Log.Warn("QRZ lookup for " + bare_dxcall + ": QRZ answered \"" + errorText + "\" - "
                                         + (isRetry ? "still failing after a new login, giving up" : "logging in again"));
                                if (!isRetry && isNetworkAvailable)
                                {
                                    _SessionKey = await Helper.LoginToQRZAsync();
                                    SetQrzConnected(!string.IsNullOrWhiteSpace(_SessionKey));
                                    if (!string.IsNullOrWhiteSpace(_SessionKey) && revisionAtStart == callsignLookupRevision)
                                        await AskQrzForForm(isRetry: true);
                                }
                                return;
                            }

                            if (IsQrzTooMany(errorText)) Log.Warn("QRZ lookup for " + bare_dxcall + ": QRZ answered \"" + errorText + "\"");

                            string[] errorParts = errorText.Split(':');
                            string errorCall = errorParts.Length > 1 ? errorParts[1].Trim() : string.Empty;
                            if (errorCall == dxcall || errorCall == bare_dxcall)
                            {
                                Log.Warn("QRZ photo for " + bare_dxcall + ": QRZ has no record of this callsign");
                                FName = "";
                                TB_State.Text = "";
                                TB_QTH.Text = "";
                                // Keep the offline cty.dat ITU/CQ zones — QRZ not finding this call
                                // doesn't invalidate the prefix-based zones already shown.
                                ClearQrzPhoto();
                            }
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("QRZ lookup for " + bare_dxcall + " failed, so no photo: " + ex.Message);
                    if (movedOn()) return;
                    NoQrzAnswerForForm();
                }
            }
            else
            {
                NoQrzAnswerForForm();   // no login, or no internet
            }
        }

        // QRZ gave nothing for the station on the form: what may still stand there from the callsign before goes.
        // - The ITU/CQ zones stay. They come from the callsign (cty.dat), not from QRZ, and emptying them logged
        //   every contact made without QRZ with no zones.
        // - The name stays. Typing the callsign emptied it, so a name here is the operator's own.
        // - A saved contact being edited (the QRZ button) keeps everything.
        private void NoQrzAnswerForForm()
        {
            if (state == State.New)
            {
                TB_State.Text = "";
                TB_QTH.Text = "";
            }
            ClearQrzPhoto();
        }

        private async void EntireLogQrzServiseMenuItem_Click(object sender, RoutedEventArgs e)
        {
            bool anyNeedLookup = Qsos.Any(q => !_qrzNoData.Contains(q.DXCall) && LacksNameOrLocator(q));
            if (!anyNeedLookup)
            {
                bool someEmpty = Qsos.Any(LacksNameOrLocator);
                var dlg = new Window
                {
                    Title = "QRZ Lookup",
                    SizeToContent = SizeToContent.WidthAndHeight,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Owner = this,
                    ResizeMode = ResizeMode.NoResize
                };
                var btn = new System.Windows.Controls.Button
                {
                    Content = "OK", Width = 90, Height = 34, FontSize = 16,
                    Margin = new Thickness(0, 16, 0, 0),
                    IsDefault = true
                };
                btn.Click += (s2, e2) => dlg.Close();
                dlg.Content = new System.Windows.Controls.StackPanel
                {
                    Margin = new Thickness(30, 24, 30, 20),
                    Children =
                    {
                        new System.Windows.Controls.TextBlock
                        {
                            Text = someEmpty ? "QRZ.com has no more names or locators\nfor the QSOs in this log."
                                             : "Log file is fully populated —\nall QSOs already have Name and Locator.",
                            FontSize = 18, TextAlignment = TextAlignment.Center
                        },
                        btn
                    }
                };
                dlg.ShowDialog();
                return;
            }

            _qrzCts = new CancellationTokenSource();
            UploadProgressTitle = "QRZ Lookup";
            ShowStopButton(true);
            ToggleUploadProgress(Visibility.Visible);
            string stopped = null;
            try
            {
                stopped = await GetQrzForEntireLogAsync(new Progress<string>(msg => UploadProgress = msg), _qrzCts.Token);
            }
            finally
            {
                ShowStopButton(false);
                ToggleUploadProgress(Visibility.Hidden);
                UploadProgressTitle = "";
                _qrzCts.Dispose();
                _qrzCts = null;
            }
            if (stopped != null) HolyMessageBox.ShowWarning(stopped, "QRZ Lookup", this);
        }

        // The contacts of one callsign in the Full-Log QRZ Service. NO ANSWER, NOTHING WRITTEN (his rule, 2027-01-01): "N/A" and
        // AA00JJ, a place at the South Pole, used to go into the log, also when only the internet was away - and
        // the contact then looked complete and was never asked for again. What QRZ does not give stays empty.
        //
        // ONLY WHAT IS EMPTY IS FILLED (2027-01-01). QRZ knows where a station lives, not where it was: a contact that
        // only lacked its name lost the locator the station gave, and got its home instead.
        private async Task<(QrzAnswer Answer, int Filled)> FillFromQrz(IList<QSO> sameCall)
        {
            QrzAnswer a = await AskQrzWhereItIs(sameCall[0].DXCall);
            return (a, sameCall.Count(q => FillFromAnswer(q, a)));
        }

        // True when something was written.
        private bool FillFromAnswer(QSO qso, QrzAnswer a)
        {
            bool name = LogVerifierWindow.HasNoName(qso) && !string.IsNullOrWhiteSpace(a.Name);
            bool grid = HasNoLocator(qso) && !string.IsNullOrWhiteSpace(a.Grid);
            if (name) qso.Name = a.Name.Length > 15 ? a.Name.Substring(0, 15) + "..." : a.Name;
            if (grid) qso.DXLocator = a.Grid;
            if (name || grid) dal.Update(qso);

            // QRZ did answer, and has no more than this: not asked again until the next start.
            if (!a.Failed && !a.NoLogin && !a.TooMany && LacksNameOrLocator(qso)) _qrzNoData.Add(qso.DXCall);
            return name || grid;
        }

        // "N/A" and AA00JJ, which this service wrote before, are no name and no locator: they are filled too.
        private static bool HasNoLocator(QSO q) { return string.IsNullOrWhiteSpace(q.DXLocator) || LogVerifierWindow.IsNoLocator(q.DXLocator); }
        private static bool LacksNameOrLocator(QSO q) { return LogVerifierWindow.HasNoName(q) || HasNoLocator(q); }

        private const int QrzSilencesToStop = 3;     // one callsign with no answer can be bad luck, three in a row are not

        // Why the service stopped before the end, in words for the operator.
        internal static string QrzStopText(QrzAnswer a, int filled)
        {
            string why = a.NoLogin ? "You are not logged in to QRZ.com.\n\nCheck your user name and password in Options > QRZ Services, then try again."
                       : a.TooMany ? "QRZ.com refuses more questions now.\n\nTry again later."
                       : "QRZ.com does not answer.\n\nCheck your internet connection, then try again.";
            return why + (filled == 0 ? "" : "\n\n" + filled.ToString("N0") + (filled == 1 ? " QSO was filled, and it stays" : " QSOs were filled, and they stay") + " in your log.");
        }

        // EACH CALLSIGN IS ASKED FOR ONCE (2027-01-01), and its answer goes to all its contacts: a station worked ten times
        // was ten questions. And when nobody answers it stops and says so; it used to go on to the end of the
        // log, 20 seconds a contact, and then say nothing.
        // Returns what to tell the operator, or null when it went to the end or he pressed Stop.
        private async Task<string> GetQrzForEntireLogAsync(IProgress<string> progress, CancellationToken token = default)
        {
            if (!isNetworkAvailable) return QrzStopText(new QrzAnswer { Failed = true }, 0);

            var needsLookup = Qsos.Where(q => !_qrzNoData.Contains(q.DXCall) && LacksNameOrLocator(q)).ToList();
            if (needsLookup.Count == 0) return null;

            if (string.IsNullOrWhiteSpace(SessionKey)) _SessionKey = await Helper.LoginToQRZAsync();   // the login at the start may have failed

            // Debug: dump every QSO that will be re-queried so we can see what fields are missing
            try
            {
                string debugPath = System.IO.Path.Combine(
                    DataAccess.ReportsFolder,
                    "qrz_missing_debug.txt");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"QRZ re-query candidates — {DateTime.Now:yyyy-MM-dd HH:mm:ss}  ({needsLookup.Count} QSOs)");
                sb.AppendLine(new string('-', 100));
                sb.AppendLine($"{"ID",-8} {"DXCall",-12} {"Date",-10} {"Time",-8} {"Band",-6} {"Mode",-6} {"Name",-20} {"DXLocator",-12} {"Country",-20} {"Freq",-10}");
                sb.AppendLine(new string('-', 100));
                foreach (var q in needsLookup)
                    sb.AppendLine($"{q.id,-8} {q.DXCall,-12} {q.Date,-10} {q.Time,-8} {q.Band,-6} {q.Mode,-6} {(q.Name ?? ""),-20} {(q.DXLocator ?? ""),-12} {(q.Country ?? ""),-20} {(q.Freq ?? ""),-10}");
                System.IO.File.WriteAllText(debugPath, sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch { /* debug write failure must never break the main flow */ }

            // Collect per-QSO QRZ results for the debug log written after the loop.
            var debugResults = new System.Collections.Generic.List<string>();

            var byCall = needsLookup.GroupBy(q => (q.DXCall ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase).Select(g => g.ToList()).ToList();
            string stopped = null;
            int filled = 0, silences = 0, shown = 0;
            for (int i = 0; i < byCall.Count; i++)
            {
                if (token.IsCancellationRequested) break;   // Stop button pressed
                progress.Report($"{i + 1} / {byCall.Count}");
                try
                {
                    // Small delay between requests to avoid QRZ rate-limiting
                    // and to keep the UI message loop free between iterations.
                    await Task.Delay(150);
                    if (token.IsCancellationRequested) break;   // Stop pressed during the delay: write nothing
                    var step = await FillFromQrz(byCall[i]);
                    QrzAnswer a = step.Answer;
                    filled += step.Filled;
                    string name = a.Name ?? "";
                    foreach (QSO qso in byCall[i])
                        debugResults.Add($"  ID={qso.id,-6} {qso.DXCall,-12}  qrz_name=[{name}] ({name.Length} chars)  saved_name=[{qso.Name}]  saved_locator=[{qso.DXLocator}]");
                    silences = a.Failed ? silences + 1 : 0;
                    if (a.NoLogin || a.TooMany || silences >= QrzSilencesToStop)
                    {
                        stopped = QrzStopText(a, filled);
                        Log.Warn("Full-Log QRZ Service stopped at callsign " + (i + 1) + " of " + byCall.Count + ": "
                                 + (a.NoLogin ? "not logged in" : a.TooMany ? "too many questions" : "no answer"));
                        break;
                    }

                    // Refresh the grid every 25 updates so the user sees progress
                    // without paying the cost of a full refresh on every single QSO.
                    if (filled - shown >= 25)
                    {
                        shown = filled;
                        QSODataGrid?.Items.Refresh();
                    }
                }
                catch (Exception ex)
                {
                    System.Windows.Forms.MessageBox.Show("Failed to execute QRZ Service: " + ex.Message);
                    break;
                }
            }
            QSODataGrid?.Items.Refresh();

            // Append what QRZ returned and what was saved, so we can diagnose round-trip losses.
            try
            {
                string debugPath = System.IO.Path.Combine(
                    DataAccess.ReportsFolder,
                    "qrz_missing_debug.txt");
                var sb = new System.Text.StringBuilder();
                sb.AppendLine();
                sb.AppendLine($"QRZ results — {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine(new string('-', 100));
                foreach (var line in debugResults) sb.AppendLine(line);
                System.IO.File.AppendAllText(debugPath, sb.ToString(), System.Text.Encoding.UTF8);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            return stopped;
        }

        // QRZ's grid square for one callsign, for windows that are not this one - the Log Fixer offers
        // it as a suggested DX Locator. The lookup needs this window's QRZ session key and its shared
        // HTTP client, so it stays here and is reached through the running main window rather than
        // being duplicated with a second session of its own.
        //
        // Never null and never throws. The answer says WHY there is no grid: the Log Fixer used to tell a
        // logged-in operator with a free account that he was not logged in (4X1ZQ, 2026-12-29).
        /// <summary>Is there a page of this callsign on QRZ or HamQTH? Null when nobody answered: no internet, no login.</summary>
        internal static async Task<bool?> IsCallKnown(string callsign)
        {
            MainWindow mw = Application.Current == null ? null : Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
            if (mw == null || string.IsNullOrWhiteSpace(callsign)) return null;
            QrzAnswer a = await mw.AskQrzForCall(callsign);
            if (a.Found) return true;
            HamQthAnswer ham = await HamQthService.LookUpAsync(Services.getBareCallsign(callsign));
            if (ham.Answered) return ham.Found;
            return a.Failed || a.NoLogin || a.TooMany ? (bool?)null : false;
        }

        internal static async Task<QrzAnswer> QrzGridFor(string callsign, bool asWritten, bool everything)
        {
            if (string.IsNullOrWhiteSpace(callsign)) return new QrzAnswer();
            MainWindow mw = null;
            if (Application.Current != null)
                foreach (Window w in Application.Current.Windows)
                    if (w is MainWindow) { mw = (MainWindow)w; break; }
            if (mw == null) return new QrzAnswer();
            // With HamQTH ready, a QRZ that gives no locators is not asked 17,000 times first. For everything it is:
            // the state comes only from QRZ, and a free account gives it.
            bool skipQrz = HamQthService.Ready && (!everything && mw._qrzNoGridsKey != null && mw._qrzNoGridsKey == mw.SessionKey
                                                   || DateTime.UtcNow < mw._qrzRestUntil);
            QrzAnswer a = skipQrz ? new QrzAnswer() : await InTurn(QrzTurn, () => mw.AskQrzForCall(callsign, asWritten: asWritten));
            a.Grid = (a.Grid ?? "").Trim().ToUpperInvariant();
            if (a.Grid.Length > 0 || !HamQthService.Ready) return a;
            if (a.FreeAccount) mw._qrzNoGridsKey = mw.SessionKey;
            if (a.TooMany) mw._qrzRestUntil = DateTime.UtcNow.AddMinutes(10);
            HamQthAnswer ham = await InTurn(HamTurn, () => HamQthService.LookUpAsync(asWritten ? callsign : Services.getBareCallsign(callsign)));
            if (skipQrz && !asWritten && !ham.Answered) a.Failed = true;   // nobody was heard. Asked as written, the home call is asked next and tells it
            return WithHamQth(a, ham);
        }

        // TWO QUESTIONS AT A TIME TO EACH SITE. Windows sends no more than two together anyway, and the other six of a long
        // check stood in its queue: the callsign he typed meanwhile had to wait behind them all.
        private static readonly System.Threading.SemaphoreSlim QrzTurn = new System.Threading.SemaphoreSlim(2), HamTurn = new System.Threading.SemaphoreSlim(2);

        private static async Task<T> InTurn<T>(System.Threading.SemaphoreSlim turn, Func<Task<T>> ask)
        {
            await turn.WaitAsync();
            try { return await ask(); }
            finally { turn.Release(); }
        }

        private string _qrzNoGridsKey;      // the QRZ session that turned out to be a free account: no locators from it
        private DateTime _qrzRestUntil;     // QRZ said "too many"

        // HamQTH answered, so why QRZ gave nothing no longer matters: the Log Fixer goes on. It did not: QRZ's reason stands.
        internal static QrzAnswer WithHamQth(QrzAnswer qrz, HamQthAnswer ham)
        {
            if (!ham.Answered) return qrz;
            // Call is the page the locator is from, and the state and the zones go with that page only. The state is QRZ's alone.
            string page = ham.Grid.Length > 0 || qrz.Call.Length == 0 ? ham.Call : qrz.Call;
            bool fromQrz = LogVerifierWindow.IsOwnPage(page, qrz.Call), fromHam = LogVerifierWindow.IsOwnPage(page, ham.Call);
            return new QrzAnswer
            {
                Found = qrz.Found || ham.Found, Grid = ham.Grid, Call = page, Name = string.IsNullOrWhiteSpace(qrz.Name) ? ham.Name : qrz.Name,
                State = fromQrz ? qrz.State : "",
                CqZone = fromQrz && qrz.CqZone.Length > 0 ? qrz.CqZone : fromHam ? ham.CqZone : "",
                ItuZone = fromQrz && qrz.ItuZone.Length > 0 ? qrz.ItuZone : fromHam ? ham.ItuZone : ""
            };
        }

        private async Task<(string Name, string Grid)> GetQrzForCall(string callsign)
        {
            QrzAnswer a = await AskQrzWhereItIs(callsign);
            return (a.Name, a.Grid);
        }

        // AskQrzForCall for a contact that is to be filled: the locator is where the station is, or there is none.
        private async Task<QrzAnswer> AskQrzWhereItIs(string callsign)
        {
            if (!IsAway(callsign)) return await AskQrzForCall(callsign);
            QrzAnswer a = await AskQrzForCall(callsign, asWritten: true);
            if (!a.Found && !a.Failed && !a.NoLogin && !a.TooMany) a = await AskQrzForCall(callsign);
            a.Grid = GridWhereItIs(callsign, a.Call, a.Grid);
            return a;
        }

        private async Task<QrzAnswer> AskQrzForCall(string callsign, bool isRetry = false, bool asWritten = false)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(callsign)) return new QrzAnswer();
                if (string.IsNullOrWhiteSpace(SessionKey)) return new QrzAnswer { NoLogin = true };

                string baseRequest = "https://xmldata.qrz.com/xml/current/?s=";
                // Off the UI thread, like the lookup on the typing path: the proxy is resolved where
                // the request is started. This one runs once per QSO of a whole-log lookup.
                var response = await Task.Run(() => _sharedHttpClient.GetAsync(baseRequest + SessionKey + ";callsign=" + (asWritten ? callsign.Trim() : Services.getBareCallsign(callsign))));
                QrzAnswer a = ReadQrzAnswer((int)response.StatusCode, await response.Content.ReadAsStringAsync());

                if (a.Found)
                {
                    if (a.Key != null && SessionKey != a.Key) _SessionKey = await Helper.LoginToQRZAsync();
                    return a;
                }

                // Session ended (see GetQrzData): log in again and ask once more.
                if (IsQrzSessionError(a.Error))
                {
                    if (!isRetry && isNetworkAvailable)
                    {
                        Log.Warn("QRZ lookup for " + callsign + ": QRZ answered \"" + a.Error + "\" - logging in again");
                        _SessionKey = await Helper.LoginToQRZAsync();
                        if (!string.IsNullOrWhiteSpace(_SessionKey))
                            return await AskQrzForCall(callsign, isRetry: true, asWritten: asWritten);
                    }
                    a.NoLogin = true;
                }
                return a;
            }
            catch (Exception) { return new QrzAnswer { Failed = true }; }   // not logged: without internet it would be a line per callsign
        }
    }
}
