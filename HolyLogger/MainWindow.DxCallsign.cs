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
    // The DX callsign box and the other boxes about the station being worked.
    public partial class MainWindow
    {
        private void TB_DXCallsign_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Down && CallsignSuggestionsPopup.IsOpen && LB_DXCallsignSuggestions.Items.Count > 0)
            {
                LB_DXCallsignSuggestions.SelectedIndex = Math.Min(LB_DXCallsignSuggestions.SelectedIndex + 1, LB_DXCallsignSuggestions.Items.Count - 1);
                _suggestionPickedByUser = true;
                LB_DXCallsignSuggestions.ScrollIntoView(LB_DXCallsignSuggestions.SelectedItem);
                // Arrow keys only navigate; do not auto-fill the textbox
                e.Handled = true;
            }
            else if (e.Key == Key.Up && CallsignSuggestionsPopup.IsOpen && LB_DXCallsignSuggestions.Items.Count > 0)
            {
                LB_DXCallsignSuggestions.SelectedIndex = Math.Max(LB_DXCallsignSuggestions.SelectedIndex - 1, 0);
                _suggestionPickedByUser = true;
                LB_DXCallsignSuggestions.ScrollIntoView(LB_DXCallsignSuggestions.SelectedItem);
                // Arrow keys only navigate; do not auto-fill the textbox
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                // A line he moved to himself: Enter takes it into the box, and that is all - QRZ can
                // then answer for the real callsign before a second Enter logs it.
                if (CallsignSuggestionsPopup.IsOpen && _suggestionPickedByUser && !SelectedSuggestionIsAlreadyTyped())
                {
                    ApplySelectedCallsignSuggestion();
                    e.Handled = true;
                    return;
                }
                // Otherwise the callsign stays as he typed it and the list closes. While the list still
                // offers something else, that is ALL this Enter does, and the next one logs (his wish,
                // 2026-12-19; on 2026-12-07 he had asked for one Enter here). When its only line is the
                // very callsign in the box, Enter goes on to log.
                // ESM is let through: its Enter sends the next message, and a contester cannot spare
                // an extra press for that.
                if (CallsignSuggestionsPopup.IsOpen)
                {
                    bool nothingElseOffered = LB_DXCallsignSuggestions.Items.Count == 1 && SelectedSuggestionIsAlreadyTyped();
                    CallsignSuggestionsPopup.IsOpen = false;
                    if (!nothingElseOffered && EsmNextMessage() == 0)
                    {
                        e.Handled = true;
                        return;
                    }
                }

                // ESM IS ASKED HERE TOO, not only in Window_KeyDown. This box handles Enter itself
                // and marks the key handled, so the window's handler never sees it - and this box is
                // exactly where a contester's hands are. Below the suggestion list, which owns Enter
                // when he has moved to one of its lines.
                if (TryHandleEsmEnter())
                {
                    e.Handled = true;
                }
                else if (Properties.Settings.Default.AddQSOWithEnter || !Properties.Settings.Default.DoNothing)
                {
                    AddQsoFrom("Enter in the DX Callsign box");
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.Escape)
            {
                if (CallsignSuggestionsPopup.IsOpen)
                {
                    CallsignSuggestionsPopup.IsOpen = false;
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.Space)
            {
                e.Handled = true;   // a space is never part of a callsign

                // Contest mode: Space jumps straight to the first received-exchange cell (the one
                // right after RST-R), skipping RST-R for fast entry. Tab still stops on RST-R first.
                if (Properties.Settings.Default.ContestMode && _contestRxBoxes.Count > 0)
                {
                    TextBox target = _contestRxBoxes[0];
                    target.Focus();
                    target.SelectAll();
                }
            }
        }

        private void TB_DXCallsign_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Do NOT set e.Handled here. Swallowing the mouse-down cancels the TextBox's built-in
            // caret positioning, which is why the cursor did not land where the user clicked (and
            // appeared only after a delay). Let WPF handle focus + caret placement normally.
        }

        private void ApplyHighlightedCallsignSuggestionToTextBox()
        {
            // When a '?' search pattern is active, do not feed the highlighted callsign into the
            // textbox while navigating/scrolling - that would destroy the pattern and collapse the
            // result list. The full callsign is only committed on explicit selection (Enter/click).
            if ((TB_DXCallsign.Text ?? string.Empty).IndexOf('?') >= 0) return;

            string highlighted = (LB_DXCallsignSuggestions.SelectedItem as CallsignSuggestionItem)?.FullCallsign;
            if (string.IsNullOrWhiteSpace(highlighted)) return;

            isApplyingSuggestion = true;
            TB_DXCallsign.Text = highlighted;
            TB_DXCallsign.CaretIndex = TB_DXCallsign.Text.Length;
            isApplyingSuggestion = false;
        }

        private void TB_DX_Name_TextChanged(object sender, TextChangedEventArgs e)
        {
            // The box is right-anchored: it keeps its right edge fixed and grows leftward so long
            // names stay visible. These must match the XAML placement (Margin 69, Width 264 ->
            // right edge 333) so the box does not jump when the text is cleared after saving a QSO.
            const double rightEdge = 333;   // 69 + 264, stops short of the Country label at x=340
            const double minLeft = 57;      // just right of the "Name" label, the leftmost it may grow
            const double defaultLeft = 69;  // normal resting position (matches XAML)

            var ft = new System.Windows.Media.FormattedText(
                TB_DX_Name.Text,
                System.Globalization.CultureInfo.CurrentCulture,
                System.Windows.FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface(TB_DX_Name.FontFamily, TB_DX_Name.FontStyle, TB_DX_Name.FontWeight, TB_DX_Name.FontStretch),
                TB_DX_Name.FontSize,
                System.Windows.Media.Brushes.Black,
                // The pixels-per-dip of the screen this window is actually on. The overload without it
                // is obsolete because it assumed 96 DPI, which measures the text wrongly on a scaled
                // display - and this measurement decides how far the Name box may grow.
                System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip);

            double neededWidth = ft.Width + 16; // padding
            double newLeft = rightEdge - neededWidth;
            if (newLeft > defaultLeft) newLeft = defaultLeft;
            if (newLeft < minLeft) newLeft = minLeft;

            TB_DX_Name.Margin = new Thickness(newLeft, TB_DX_Name.Margin.Top, 0, 0);
            TB_DX_Name.Width = rightEdge - newLeft;
        }

        private void TB_State_TextChanged(object sender, TextChangedEventArgs e)
        {
            TB_State.TextAlignment = TB_State.Text.Length <= 2
                ? TextAlignment.Center
                : TextAlignment.Left;
        }

        // The LoTW yellow of the cluster and the log table, on the DX Callsign box too (his request,
        // 2026-12-26): a station heard on the air and typed by hand is not in the cluster, and this says
        // whether it uses LoTW. Follows the same switch as the log table, "Mark LOTW User" in the Options.
        // Cleared, not painted back: the box then takes its own colour from the colour scheme.
        private void RefreshDxCallsignLotwMark()
        {
            if (TB_DXCallsign == null) return;

            if (Properties.Settings.Default.MarkLotwUsersInLog && LotwUserService.IsLotwUser(TB_DXCallsign.Text))
                TB_DXCallsign.SetResourceReference(Control.BackgroundProperty, "RowLotwBg");
            else
                TB_DXCallsign.ClearValue(Control.BackgroundProperty);
        }

        private void TB_DXCallsign_TextChanged(object sender, TextChangedEventArgs e)
        {
            // First, before any early return below: the mark is right for a QSO loaded for editing too.
            RefreshDxCallsignLotwMark();

            // Another callsign, or none: the strongest signal is measured from here (his rule, 2026-12-26).
            SMeter?.StartNewCall();
            if (ZoneMessage != null) HideZoneMessage();   // it was about the callsign before

            // With ESM on, a callsign appearing in (or leaving) this box changes which message Enter
            // would send, so the green button follows the typing.
            RefreshEsmHint();

            // If the user is actively editing the DX textbox, consider this a manual edit and
            // clear the cluster auto-fill flag so the cluster no longer overwrites/clears it.
            try
            {
                if (TB_DXCallsign != null && TB_DXCallsign.IsFocused && !_clusterFillingDXCall)
                {
                    _clusterAutoFilledDXCall = false;
                    _holyClusterSelectedCall = null;   // operator took over the DX field; forget the HolyCluster selection
                }
            }
            catch (Exception swallowed)
            {
                // Only two flags are set above, and losing them costs nothing worse than the cluster
                // filling the box again. Logged rather than dropped, so it is not a blank spot.
                Log.Swallow(swallowed);
            }

            // While loading a QSO into the form for editing, the callsign is set programmatically and
            // we must NOT run the typing lookup (it would clear/overwrite the QSO's saved fields).
            if (_suppressCallsignLookupForEdit)
                return;

            // Asymmetric contests (Holyland) show a different received field for an Israeli vs a DX
            // worked station — rebuild the received frame when the callsign crosses that boundary.
            RefreshContestRxForCallsign();

            // Starting a new callsign clears the log-row blue highlight left by a right-click menu.
            if (QSODataGrid != null && QSODataGrid.SelectedItem != null)
                QSODataGrid.UnselectAll();
            // Also drop any stuck map-hover blue highlight on the cluster rows.
            SetClusterRowMapHighlight(null);

            callsignLookupRevision++;
            _sinceCallsignTyped.Restart();
            PutOffWaitingHomeMap();
            string dxCallText = (TB_DXCallsign.Text ?? string.Empty).Trim();

            // A pattern containing '?' is a search filter, not a real callsign: only drive the
            // suggestions dropdown and skip DXCC / QRZ / azimuth / matrix lookups.
            if (dxCallText.IndexOf('?') >= 0)
            {
                QueueClearQrzPhoto();
                RestartCallsignLookupDebounce();
                return;
            }

            if (string.IsNullOrWhiteSpace(dxCallText))
            {
                // The DX box was emptied (F9/clear, a logged QSO, or manual delete) — release any held
                // HolyCluster selection so it isn't re-applied and normal auto-fill can resume.
                _holyClusterSelectedCall = null;

                CallsignLookupDebounceTimer.Stop();
                CallsignSuggestionsPopup.IsOpen = false;
                LB_DXCallsignSuggestions.ItemsSource = null;
                TB_DXCallsign.ToolTip = null;
                QueueClearQrzPhoto();

                // Defer ALL UI updates to allow immediate textbox response during fast deletion
                DateTime emptiedAt = DateTime.UtcNow;
                bool emptiedBySave = _skipHomeMapInClear;   // Add is clearing the form, not the operator
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    FName = string.Empty;
                    ClearDXLocator();
                    CB_DXCC.Text = "";
                    CB_DXCC.SelectedItem = null;   // or the box redraws the country he last picked
                    _countryPickedCode = 0;
                    TB_DX_Name.Text = "";
                    TB_State.Text = "";
                    TB_QTH.Text = "";
                    TB_ITUZone.Text = "";
                    TB_CQZone.Text = "";
                    UpdateCountryFlag(null);

                    ShowDxccCode(0);
                    // Use ClearAzimuth (not ClearAzimuthForTyping) so emptying the DX callsign removes
                    // the azimuth line to the deleted station and immediately restores the cluster-spots
                    // map view, instead of leaving the stale arc until the next spot batch arrives.
                    //
                    // BUT NOT A SECOND TIME. Add and F9 empty this box and then redraw the home map
                    // themselves (ClearBtn_Click), a moment before this runs - so the map was drawn
                    // twice for every saved QSO, and this second drawing was the slower one: measured
                    // 240 ms on the operator's machine. When the home map has just been drawn and no DX
                    // map since, only the azimuth is reset.
                    //
                    // AND NEVER OVER THE NEXT STATION. After Add the operator may already be typing the
                    // next callsign by the time this runs; if that station's map is up, it stays.
                    if (_dxMapDrawnAt > emptiedAt)
                    {
                        // the next station's map is showing - leave the map and its azimuth alone
                    }
                    else if (HomeMapWaiting || HomeMapJustShown())
                        ClearAzimuthForTyping();
                    else if (emptiedBySave)
                    {
                        ClearAzimuthForTyping();
                        ShowHomeMapWhenQuiet();
                    }
                    else
                        ClearAzimuth();
                    ClearMatrix();
                    L_Duplicate.Visibility = Visibility.Hidden;
                    L_Legal.Visibility = Visibility.Hidden;
                    RestoreDataContext();
                }), DispatcherPriority.Background);
            }
            else
            {
                // Defer stale value clearing to avoid blocking keyboard
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    FName = string.Empty;
                    ClearDXLocator();
                    TB_ITUZone.Text = "";
                    TB_CQZone.Text = "";
                }), DispatcherPriority.Send);

                // Keep typing snappy: skip heavy DXCC/matrix/filter work until at least 2 chars.
                if (dxCallText.Length < 2)
                {
                    CallsignLookupDebounceTimer.Stop();
                    CallsignSuggestionsPopup.IsOpen = false;
                    LB_DXCallsignSuggestions.ItemsSource = null;
                    TB_DXCallsign.ToolTip = null;
                    QueueClearQrzPhoto();
                    Prefix = dxCallText.ToUpperInvariant();
                    return;
                }

                // Prevent stale photo while callsign is not long enough for a QRZ lookup.
                if (dxCallText.Length < 3)
                {
                    CallsignLookupDebounceTimer.Stop();
                    QueueClearQrzPhoto();
                }

                // Defer all heavy operations to debounce timer for instant keyboard response
                RestartCallsignLookupDebounce();
            }
        }

        // The time since the DX Callsign box last changed, for the QRZ photo line in the log.
        private readonly System.Diagnostics.Stopwatch _sinceCallsignTyped = new System.Diagnostics.Stopwatch();

        private void RestartCallsignLookupDebounce()
        {
            CallsignLookupDebounceTimer.Stop();
            CallsignLookupDebounceTimer.Start();
        }

        private void CallsignLookupDebounceTimer_Tick(object sender, EventArgs e)
        {
            CallsignLookupDebounceTimer.Stop();
            int revisionAtTick = callsignLookupRevision;

            // Consume the suppress flag (set when the callsign came from the cluster/map, not typing).
            bool suppressSuggestions = suppressNextCallsignSuggestions;
            suppressNextCallsignSuggestions = false;

            if (string.IsNullOrWhiteSpace(TB_DXCallsign.Text))
            {
                ClearQrzPhoto();
                ClearAzimuthForTyping();
                return;
            }

            string dxCallText = TB_DXCallsign.Text.Trim();

             if (!isApplyingSuggestion && !suppressSuggestions)
            {
                UpdateCallsignSuggestions();
            }
            else if (suppressSuggestions)
            {
                CallsignSuggestionsPopup.IsOpen = false;
            }

            if (revisionAtTick != callsignLookupRevision)
            {
                return;
            }

            if (dxCallText.IndexOf('?') >= 0)
            {
                ClearQrzPhoto();
                ClearAzimuthForTyping();
                return;
            }

            if (dxCallText.Length < 3)
            {
                ClearAzimuthForTyping();
                return;
            }

            // Typing a callsign is the start of a contact, so its date and time are now - unless a QSO is
            // being edited, or the operator is holding the clock (Time: Manual).
            if (state == State.New && !Properties.Settings.Default.isTimeManual)
                RefreshDateTime_Btn_MouseUp(null, null);

            // Perform DXCC lookup. Club Log answers first when it knows this callsign on this date
            // (K9W was Wake Island, not the USA its prefix suggests); cty.dat answers otherwise and
            // always supplies the wording and the ITU zone. A QSO being edited is resolved on its own
            // date, not today's.
            DateTime lookupWhen = (state == State.Edit && QsoToUpdate != null)
                ? CountryLookup.QsoDate(QsoToUpdate.Date, QsoToUpdate.Time)
                : DateTime.UtcNow;
            DXCC dXCC = CountryLookup.Shared.Resolve(dxCallText, lookupWhen);

            // A COUNTRY CHOSEN BY HAND OUTLIVES THE NEXT KEYSTROKE ON THE CALLSIGN.
            //
            // Picking a country IS the operator saying the databases have this contact wrong. He then
            // goes on filling the form in - correcting the callsign he mistyped, very often, which is
            // why he had to pick a country in the first place - and every character of that used to
            // resolve the callsign again and put the database's answer straight back over his own.
            //
            // So his choice stands until the contact is over: logged with Add, or thrown away with F9.
            // Both go through ClearBtn_Click, and that is where it is forgotten.
            //
            // ONLY THE COUNTRY IS HELD BACK. Everything else this method goes on to do - the azimuth,
            // the QRZ.com lookup, the duplicate check, the band and mode work - still belongs to the
            // callsign that was just typed, so this is a skipped block and not an early return.
            if (_countryPickedCode == 0)
            {
                Country = dXCC.Name;
                UpdateCountryFlag(dXCC.Name);
                ShowDxccCode(dXCC.IsDxccEntity ? (dXCC.DxccCode > 0 ? dXCC.DxccCode : EntityCodeForCall(dxCallText, null)) : 0);
                // "XX" is the resolver saying it did not recognise the prefix, not a continent. Storing it
                // puts a placeholder in the QSO that every screen then has to read as data - it turned up in
                // the Log Workshop's Continent filter sitting among AF, AS, EU and the rest, as though the
                // operator had worked a place called XX. Blank is the honest answer, and it is the same rule
                // the parser, the Log Verifier and the QSO editor already follow.
                Continent = string.Equals(dXCC.Continent, "XX", StringComparison.OrdinalIgnoreCase)
                    ? string.Empty
                    : dXCC.Continent;
                QRZGrid = dXCC.Locator;
                // Fill ITU/CQ zones offline from cty.dat (entity default or the prefix-specific
                // override). A later QRZ.com lookup, when available, overrides these as the gold source.
                TB_ITUZone.Text = dXCC.ItuZone > 0 ? dXCC.ItuZone.ToString() : "";
                TB_CQZone.Text = dXCC.CqZone > 0 ? dXCC.CqZone.ToString() : "";
            }
            Prefix = dxCallText.Length >= 2 ? dxCallText.Substring(0, 2) : "";

            // Capture all UI-thread values needed for background computation.
            int capturedRevision = revisionAtTick;
            string capturedDxCall = dxCallText;
            string capturedMyCall = TB_MyCallsign.Text;
            string capturedBand = TB_Band.Text;
            string capturedMode = CB_Mode.Text;
            State capturedState = state;
            int capturedEditId = (state == State.Edit && QsoToUpdate != null) ? QsoToUpdate.id : -1;
            bool isFilterQSOs = Properties.Settings.Default.IsFilterQSOs;
            QSO capturedLastQSO = LastQSO;
            bool showLastQso = capturedLastQSO != null && capturedState != State.Edit
                               && Properties.Settings.Default.DisplayLastQSOinGrid;
            // Snapshot so background thread never touches ObservableCollection directly.
            var qsosSnapshot = Qsos.ToList();

            // QRZ IS ASKED FIRST, and answers while the work below goes on. It needs about half a second to
            // answer, and it used to be asked only after the log table and the map had been drawn, which put
            // another 0.2-0.3 s on every name and photo (measured 2026-12-13). Here, after the country block
            // above, so that QRZ's locator and zones still come last and win.
            //
            // AND ITS ANSWER DOES NOT STAND IN LINE. This method runs from a Background-priority timer, and
            // WPF gives what follows an await the priority it was started with - so QRZ's answer waited
            // behind all the drawing and every other timer: 0.4 s and 1.1 s measured, as long as QRZ itself.
            // Started under a Normal-priority context, it is taken up as soon as the window's thread is free.
            if (capturedState == State.New)
            {
                var contextBefore = System.Threading.SynchronizationContext.Current;
                System.Threading.SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(Dispatcher, DispatcherPriority.Normal));
                try { GetQrzData(); }
                finally { System.Threading.SynchronizationContext.SetSynchronizationContext(contextBefore); }
            }

            // Run all LINQ over 11k QSOs on a thread-pool thread so the UI thread
            // stays free for keystrokes while the queries execute.
            Task.Run(() =>
            {
                if (capturedRevision != callsignLookupRevision) return;

                // Matrix query
                var qsoList = qsosSnapshot
                    .Where(qso => qso.MyCall == capturedMyCall && qso.DXCall == capturedDxCall)
                    .ToList();

                // Dup / legal check
                var dupQuery = qsosSnapshot.Where(qso =>
                    qso.MyCall == capturedMyCall && qso.DXCall == capturedDxCall &&
                    qso.Band == capturedBand && AdifModes.SameMode(qso.Mode, qso.SUBMode, capturedMode, null));
                if (capturedEditId >= 0)
                    dupQuery = dupQuery.Where(p => p.id != capturedEditId);
                bool hasDups = dupQuery.Any();
                // Count all prior QSOs with this station (any band/mode) — used for the
                // "worked before" indicator, including when it is also an exact duplicate.
                int legalCount = qsosSnapshot.Count(qso =>
                    qso.MyCall == capturedMyCall && qso.DXCall == capturedDxCall);

                // Same-callsign QSOs from the ACTIVE log's copy-target log — shown in the grid for
                // reference (painted blue), never counted or treated as a duplicate. Only when
                // filtering and there is a callsign to match (an empty box would match everything).
                //
                // Asked BEFORE the decision below, because a station worked only in the copy-target
                // log is still a full match and must not be treated as "nothing found".
                List<QSO> foreignMatches = null;
                if (isFilterQSOs && !string.IsNullOrWhiteSpace(capturedDxCall))
                {
                    try
                    {
                        long? tgt = dal.GetCopyTargetLogId(dal.ActiveLogId);
                        if (tgt.HasValue)
                            foreignMatches = dal.GetQsosWithCallsignInLog(tgt.Value, capturedDxCall);
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }

                // QSO list filter.
                //
                // THE WHOLE callsign, not a part of it: 9A9RR and 9A9K are not 9A9, and listing them
                // while 9A9 is being typed reads as "worked before" for a station never worked.
                //
                // And half a callsign is not a station either, so until the typed text IS one that
                // was worked the table is left showing the log instead of being emptied - the log
                // only narrows at the moment there is something real to narrow it to.
                List<QSO> matchingQsos = null;
                bool keepWholeLog = false;
                if (isFilterQSOs)
                {
                    if (string.IsNullOrEmpty(capturedDxCall))
                    {
                        matchingQsos = qsosSnapshot.Take(1000).ToList();
                    }
                    else
                    {
                        matchingQsos = qsosSnapshot
                            .Where(p => string.Equals(p.DXCall, capturedDxCall, StringComparison.OrdinalIgnoreCase))
                            .Take(1000)
                            .ToList();
                        keepWholeLog = matchingQsos.Count == 0
                                       && (foreignMatches == null || foreignMatches.Count == 0);
                    }

                    if (showLastQso && !keepWholeLog)
                        matchingQsos.Insert(0, capturedLastQSO);
                }

                // Return to UI thread for the actual UI updates (fast — no more LINQ here).
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (capturedRevision != callsignLookupRevision) return;

                    UpdateMatrixWithData(qsoList, skipDupUpdate: true);

                    if (Properties.Settings.Default.ContestMode && hasDups)
                    {
                        L_Duplicate.Visibility = Visibility.Visible;
                        L_Legal.Visibility = Visibility.Hidden;
                        matrix?.SetDup();
                    }
                    else
                    {
                        L_Duplicate.Visibility = Visibility.Hidden;
                        if (legalCount > 0)
                            ShowLegalQsoBefore(legalCount);
                        else
                            L_Legal.Visibility = Visibility.Hidden;
                        matrix?.ClearDup();
                    }

                    if (keepWholeLog)
                    {
                        // Half a callsign: leave the log as it is. Put the unfiltered log back rather
                        // than a filtered copy of it, so the table is exactly what it is with no
                        // callsign typed - every row, and no green or blue tinting.
                        _foreignFilterRows = null;
                        FilteredQsos = null;
                        if (!ReferenceEquals(DataContext, Qsos)) DataContext = Qsos;
                    }
                    else if (matchingQsos != null)
                    {
                        var combined = new ObservableCollection<QSO>(matchingQsos);
                        var foreignSet = new HashSet<QSO>(RefEq.Instance);
                        if (foreignMatches != null)
                            foreach (var fq in foreignMatches)
                            {
                                foreignSet.Add(fq);
                                combined.Add(fq);
                            }
                        _foreignFilterRows = foreignSet.Count > 0 ? foreignSet : null;
                        FilteredQsos = combined;
                        DataContext = FilteredQsos;
                    }

                    SetAzimuth();

                }), DispatcherPriority.Background);
            });
        }
        
        private void TB_DXCallsign_LostFocus(object sender, RoutedEventArgs e)
        {
            CallsignSuggestionsPopup.IsOpen = false;
            TB_Exchange.Focusable = true;
        }
        private void SetDXLocator(string locator)
        {
            if (!string.IsNullOrWhiteSpace(locator))
            {
                TB_DXLocator.Text = locator;
            }
        }
        private void ClearDXLocator()
        {
            TB_DXLocator.Clear();            
        }

        private void PreventSpaceInCallsign(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space)
            {
                e.Handled = true;
            }
        }
    }
}
