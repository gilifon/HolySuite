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
    // The contest exchange on the entry form: its cells and layout, the serial number, and the checks
    // before a QSO is saved.
    public partial class MainWindow
    {
        // Builds the received-exchange boxes for the active contest (one per non-RST received field;
        // RST keeps its own RST-R box), or restores the normal single Exchange box when not in a
        // contest. Each box's value is mirrored into TB_Exchange so the existing save/log path
        // captures the received exchange.
        private void ApplyContestExchangeUI()
        {
            if (ContestRxPanel == null) return;

            foreach (var b in _contestRxBoxes) b.TextChanged -= ContestRxBox_TextChanged;
            _contestRxBoxes.Clear();
            foreach (var cb in _contestCommentBoxes) cb.PreviewLostKeyboardFocus -= ContestCommentBox_PreviewLostKeyboardFocus;
            _contestCommentBoxes.Clear();
            if (_contestRxGridBox != null)
            {
                _contestRxGridBox.TextChanged -= ContestRxGridBox_TextChanged;
                _contestRxGridBox.PreviewLostKeyboardFocus -= ContestRxGridBox_PreviewLostKeyboardFocus;
            }
            _contestRxGridBox = null;
            ContestRxPanel.Children.Clear();
            if (ContestTxPanel != null) ContestTxPanel.Children.Clear();
            _contestChannelBox = null;
            _contestChannelHint = null;

            Contests.Contest contest = Contests.ContestService.Active;
            bool inContest = contest != null;

            // The original exchange-row controls show only when NOT in a contest; in a contest the
            // received row is rebuilt as ordered cells in ContestRxPanel and the sent row in ContestTxPanel.
            Visibility orig = inContest ? Visibility.Collapsed : Visibility.Visible;
            if (TB_Exchange != null) TB_Exchange.Visibility = orig;
            if (TB_RSTSent != null) TB_RSTSent.Visibility = orig;
            if (TB_RSTRcvd != null) TB_RSTRcvd.Visibility = orig;
            if (L_RstSLabel != null) L_RstSLabel.Visibility = orig;
            if (L_RstRLabel != null) L_RstRLabel.Visibility = orig;
            // QTH shares the exchange row: in a contest the coloured exchange frame covers this strip,
            // so the box would sit under it.
            if (TB_QTH != null) TB_QTH.Visibility = orig;
            if (L_QTHLabel != null) L_QTHLabel.Visibility = orig;
            // The received label is two lines in both modes: "Exchange / (received)" outside a contest,
            // so an operator who meets a contester knows the box is for what the DX station SENT, and
            // "Exchange / received" inside one.
            SetExchangeLabel(L_ExchangeLabel, "Exchange", inContest ? "received" : "(received)", true);

            if (!inContest)
            {
                ContestRxPanel.Visibility = Visibility.Collapsed;
                if (ContestTxPanel != null) ContestTxPanel.Visibility = Visibility.Collapsed;
                if (L_SendLabel != null) L_SendLabel.Visibility = Visibility.Collapsed;
                ApplyContestLayout(false);
                UpdateContestLabelContrast();   // label now on the plain form -> theme text color
                return;
            }

            string myCall = TB_MyCallsign != null ? TB_MyCallsign.Text : string.Empty;
            string dxCall = TB_DXCallsign != null ? TB_DXCallsign.Text : string.Empty;
            string myCont = ContinentOf(myCall);
            string dxCont = ContinentOf(dxCall);

            // RECEIVED: what the WORKED station sends (asymmetric contests switch on the DX callsign).
            var fields = Contests.ContestService.GetReceivedFields(contest, dxCall, dxCont)
                .Where(f => !IsRstField(f)).ToList();
            _contestRxSig = string.Join(",", fields);

            // RECEIVED frame: RST(R) first, then the contest items. Tab flows DX callsign -> items:
            // RST-R is skipped by Tab, because in a contest the report is always 59/599 and the
            // exchange is what the operator actually types (still editable with a click). The RST
            // you send lives in the SEND frame instead.
            int tab = 9;

            TextBox rstr = AddContestCell("RST R", 52, null, ContestRxPanel);
            // AddContestCell only gives tab-stop boxes the edit highlight; RST-R is received data too.
            if (state == State.Edit) rstr.Background = ThemeManager.Brush("EditFieldBg");
            _contestRstRcvdBox = rstr;
            rstr.Text = TB_RSTRcvd != null ? TB_RSTRcvd.Text : "59";
            // The same digit limit the hidden box behind it has - 2 on voice, 3 on CW - since whatever
            // is typed here is copied straight into it.
            rstr.MaxLength = _rstDigits;
            GuardContestField(rstr, "RST", contest);
            rstr.TextChanged += (s, e2) => { if (TB_RSTRcvd != null) TB_RSTRcvd.Text = rstr.Text; };

            foreach (string field in fields)
            {
                ContestFieldUi(field, out string label, out double width);
                TextBox box = AddContestCell(label, width, tab++, ContestRxPanel);
                box.Text = _contestRxBoxes.Count == 0 && TB_Exchange != null ? TB_Exchange.Text : string.Empty;
                box.TextChanged += ContestRxBox_TextChanged;
                if (IsSerialField(field)) AllowDigitsOnly(box);
                GuardContestField(box, field, contest);
                if (string.Equals(field, "GRID", StringComparison.OrdinalIgnoreCase))
                {
                    _contestRxGridBox = box;
                    box.TextChanged += ContestRxGridBox_TextChanged;
                    box.PreviewLostKeyboardFocus += ContestRxGridBox_PreviewLostKeyboardFocus;
                }
                _contestRxBoxes.Add(box);
            }

            // Boxes that are NOT the exchange (see Contest.CommentFields): after the exchange, in the
            // same row, but kept out of _contestRxBoxes so they never reach TB_Exchange / SRX.
            if (contest.CommentFields != null)
                foreach (string field in contest.CommentFields)
                {
                    ContestFieldUi(field, out string label, out double width);
                    TextBox box = AddContestCell(label, width, tab++, ContestRxPanel);
                    box.Tag = (field ?? string.Empty).ToUpperInvariant();
                    // As wide as its label, both starting at the same left edge (his layout).
                    if (box.Parent is StackPanel cell && cell.Children.Count > 0 && cell.Children[0] is TextBlock caption)
                    {
                        caption.HorizontalAlignment = HorizontalAlignment.Left;
                        box.HorizontalAlignment = HorizontalAlignment.Left;
                        caption.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        box.Width = Math.Max(width, Math.Ceiling(caption.DesiredSize.Width));
                    }
                    box.PreviewLostKeyboardFocus += ContestCommentBox_PreviewLostKeyboardFocus;
                    _contestCommentBoxes.Add(box);
                }

            // SEND frame: RST(S) first (aligned under RST-R), then EVERY field of the SENT exchange
            // (asymmetric contests switch on MY callsign). Each is auto-filled (serial/zone/area) or a
            // remembered editable value, and skipped by Tab — the operator types received data.
            _contestSendSerialBox = null;
            _contestSendGridBox = null;
            _contestSendUtcBox = null;
            _contestSendBoxes.Clear();
            if (ContestTxPanel != null)
            {
                TextBox rsts = AddContestCell("RST S", 52, null, ContestTxPanel);
                rsts.Text = TB_RSTSent != null ? TB_RSTSent.Text : "59";
                rsts.MaxLength = _rstDigits;
                GuardContestField(rsts, "RST", contest);
                _contestRstSentBox = rsts;
                rsts.TextChanged += (s, e2) => { if (TB_RSTSent != null) TB_RSTSent.Text = rsts.Text; };

                var sentFields = Contests.ContestService.GetSentFields(contest, myCall, myCont)
                    .Where(f => !IsRstField(f)).ToList();
                foreach (string sf in sentFields)
                {
                    ContestFieldUi(sf, out string slabel, out double swidth);
                    TextBox sbox = AddContestCell(slabel, swidth, null, ContestTxPanel);
                    sbox.IsTabStop = false;                 // auto-filled, but editable; skipped by Tab
                    if (string.Equals(sf, "GRID", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowAsCopyOfMyLocator(sbox);
                        _contestSendBoxes.Add(sbox);
                        continue;
                    }
                    if (string.Equals(sf, "UTC_TIME", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowAsCopyOfQsoTime(sbox);
                        _contestSendBoxes.Add(sbox);
                        continue;
                    }
                    sbox.Text = GetSendFieldValue(sf, myCall);   // set before wiring, so it isn't "an edit"
                    string fieldKey = (sf ?? string.Empty).ToUpperInvariant();
                    sbox.TextChanged += (s, e2) => SaveSendFieldEdit(fieldKey, sbox.Text);
                    if (IsSerialField(fieldKey)) AllowDigitsOnly(sbox);
                    GuardContestField(sbox, fieldKey, contest);
                    if (fieldKey == "SERIAL") _contestSendSerialBox = sbox;
                    _contestSendBoxes.Add(sbox);
                }
                _contestChannelLeft = double.NaN;
                if (contest.Channels != null && contest.Channels.Count > 0)
                    AddContestChannelCell(contest.Channels);
                AlignContestCommentCells();
                ContestTxPanel.Visibility = Visibility.Visible;
                LayoutContestScore(contest);   // shrinks the band and shows Score, for a scored contest
            }
            SetExchangeLabel(L_SendLabel, "Exchange", "send", true);
            if (L_SendLabel != null) L_SendLabel.Visibility = Visibility.Visible;

            ContestRxPanel.Visibility = Visibility.Visible;
            ApplyContestLayout(true);
            UpdateContestLabelContrast();   // labels now on the frames -> contrast per frame color
        }

        // Tracks the current received-field signature and the auto serial box so callsign changes can
        // rebuild the received frame, and Add can advance the serial, without a full re-render otherwise.
        private string _contestRxSig = string.Empty;
        private TextBox _contestRstRcvdBox;   // the RST-R cell in ContestRxPanel (edit-highlight follows the form)
        private TextBox _contestRstSentBox;   // the RST-S cell in ContestTxPanel

        // THE CONTEST RST CELLS FOLLOW THE MODE. They copied the report once, when the row was built,
        // so a contest opened on SSB and then switched to RTTY/CW kept sending 59 while the real
        // report boxes had already moved to 599. ResetRstForMode calls this after every mode change.
        private void ResetContestRstCells(string best)
        {
            foreach (TextBox cell in new[] { _contestRstRcvdBox, _contestRstSentBox })
            {
                if (cell == null) continue;
                cell.MaxLength = _rstDigits;
                cell.Text = best;
            }
        }
        private TextBox _contestSendSerialBox;
        private readonly List<TextBox> _contestSendBoxes = new List<TextBox>();

        // The sent-exchange string stored on a QSO (ADIF stx_string). In a contest it's the joined
        // send-box values (serial / zone / area / …); otherwise the Holyland square, as before. For
        // Holyland this resolves to the same square value, so existing logs are unchanged.
        private string ContestSendExchangeForLog()
        {
            if (Contests.ContestService.Active != null && _contestSendBoxes.Count > 0)
                return string.Join(" ", _contestSendBoxes
                    .Select(b => (b.Text ?? string.Empty).Trim())
                    .Where(s => s.Length > 0));
            return TB_MyHolyland.Text;
        }

        // After logging a QSO in a contest whose sent exchange is a serial number, bump the running
        // serial and refresh the (read-only) send box so the next QSO shows the new number.
        private void AdvanceContestSerial()
        {
            var c = Contests.ContestService.Active;
            if (c == null) return;
            string myCall = TB_MyCallsign != null ? TB_MyCallsign.Text : string.Empty;
            bool sendsSerial = Contests.ContestService.GetSentFields(c, myCall, ContinentOf(myCall))
                .Any(f => string.Equals(f, "SERIAL", StringComparison.OrdinalIgnoreCase));
            if (!sendsSerial) return;

            Properties.Settings.Default.ContestNextSerial++;
            Properties.Settings.Default.Save();
            if (_contestSendSerialBox != null)
                _contestSendSerialBox.Text = Properties.Settings.Default.ContestNextSerial.ToString("000");
        }

        // In an asymmetric contest the received field can change with the DX callsign (Holyland: Area
        // vs Serial). Rebuild the received/send frames only when that field set actually changes.
        private void RefreshContestRxForCallsign()
        {
            var c = Contests.ContestService.Active;
            if (c == null || !c.Asymmetric) return;
            string dxCall = TB_DXCallsign != null ? TB_DXCallsign.Text : string.Empty;
            var rf = Contests.ContestService.GetReceivedFields(c, dxCall, ContinentOf(dxCall))
                .Where(f => !IsRstField(f));
            if (string.Join(",", rf) != _contestRxSig)
                ApplyContestExchangeUI();
        }

        // Adds one [label-above, box] cell to a contest exchange panel and returns the box. A null
        // tabIndex makes the box skip the Tab order.
        private TextBox AddContestCell(string label, double width, int? tabIndex, StackPanel target)
        {
            var col = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 10, 0) };
            col.Children.Add(ContestCellLabel(label));
            var box = new TextBox
            {
                Width = width,
                Height = 26,
                Margin = new Thickness(0, 1, 0, 0),
                FontSize = 16,
                CharacterCasing = CharacterCasing.Upper,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            if (tabIndex.HasValue) box.TabIndex = tabIndex.Value; else box.IsTabStop = false;
            // Match the plain form: the received (tab-stop) exchange boxes highlight with the
            // "Field being edited" color (EditFieldBg token, editable in the Color Scheme editor)
            // while editing an existing QSO; otherwise the normal input surface. Send boxes are
            // auto-filled, so they keep the plain surface.
            box.Background = (state == State.Edit && tabIndex.HasValue)
                ? ThemeManager.Brush("EditFieldBg")
                : ThemeManager.Brush("ControlBg");
            col.Children.Add(box);
            target.Children.Add(col);
            return box;
        }

        // The blue label above a contest cell.
        private static TextBlock ContestCellLabel(string label)
        {
            // The cell has to fit inside the 48px coloured band (1px border, so 46px of room) with a
            // pixel clear at the top and bottom, and the band cannot grow - the divider line is right
            // under it. A natural 16px line is 21.3px, which with a 28px box made the cell 49.3 and
            // left the boxes hanging out of the band's lower edge.
            // So: LineHeight 17 (same tight-line idiom as L_RstSLabel/L_RstRLabel) + 1px of air + a
            // 26px box = 44. The 1px of air is not decoration: measured, a 'g'/'y'/'q' tail still
            // inks down to y=17 in a 17px line, so without it the box's top edge shaves the tail off
            // labels like "Age" and "Holyland Square".
            return new TextBlock
            {
                Text = label,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)),
                LineHeight = 17,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        // Switches the lower block (everything below the divider) between its normal positions and the
        // condensed contest positions: the divider drops 44px, the rows tighten and slide down so the
        // bottom row ends just above the band-button (X-icon) array, and the freed strip holds the
        // "You send" band. The X icons and the log table never move.
        private void ApplyContestLayout(bool contest)
        {
            Grid grid = AddLogGrid;
            if (grid == null) return;

            if (_rowOrigTop == null)
            {
                _rowOrigTop = new Dictionary<FrameworkElement, double>();
                foreach (FrameworkElement fe in grid.Children.OfType<FrameworkElement>())
                    if (Grid.GetRow(fe) == 1)
                        _rowOrigTop[fe] = fe.Margin.Top;
            }

            foreach (var kv in _rowOrigTop)
            {
                FrameworkElement fe = kv.Key;
                double baseTop = kv.Value;
                double off = contest ? RowShift(fe, baseTop) : 0;
                Thickness m = fe.Margin;
                fe.Margin = new Thickness(m.Left, baseTop + off, m.Right, m.Bottom);
            }

            if (ContestSendBand != null)
                ContestSendBand.Visibility = contest ? Visibility.Visible : Visibility.Collapsed;
            if (ContestExchangeFrame != null)
                ContestExchangeFrame.Visibility = contest ? Visibility.Visible : Visibility.Collapsed;
            // Leaving the contest takes the Score frame with it; entering one shows it again only for a
            // scored contest (LayoutContestScore, run when the send cells are built).
            if (ContestScoreFrame != null && !contest)
            {
                ContestScoreFrame.Visibility = Visibility.Collapsed;
                _contestScoreTimer?.Stop();
            }

            // The activity row (IOTA / SOTA / POTA / WWFF) has nowhere to go in contest mode: the
            // contest layout slides the lower rows down and already reaches the bottom of the form.
            // It is no loss - in a contest the exchange is the contest's own - and hiding it is what
            // keeps every contest position identical to what it was before the row existed.
            SetActivityRowVisible(!contest);

            // The log-row "Set Radio to Freq" undo icon: the generic row-shift above would drop it
            // onto the packed contest exchange row. In contest mode park it just under the Spot (F3)
            // button instead — horizontally centered to that button (button center x 619.5, icon
            // 26 wide) and vertically centered on the send-exchange band (band center y 97). In
            // normal (non-contest) mode leave it in its usual XAML spot.
            if (MainUndoIconGrid != null)
                MainUndoIconGrid.Margin = contest
                    ? new Thickness(607, 84, 0, 0)
                    : new Thickness(16, 144, 0, 0);
        }

        private void ContestRxBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TB_Exchange != null)
                TB_Exchange.Text = string.Join(" ",
                    _contestRxBoxes.Select(b => b.Text).Where(t => !string.IsNullOrWhiteSpace(t)));
        }

        // THE GRID THE STATION SENDS IS WHERE IT IS. In a contest that asks for the grid (Sukkot), a
        // station often works from somewhere other than home - so the map places it ONLY by the grid
        // typed into this box, never by QRZ's grid or its country (see SetAzimuth). The map follows
        // as soon as the box holds a whole grid, and drops the line the moment it does not (KM72 ->
        // KM7 took the line away; before, it stayed on KM72 while the box said KM7).
        private TextBox _contestRxGridBox;
        private bool _contestGridOnMap;

        private void ContestRxGridBox_TextChanged(object sender, TextChangedEventArgs e)
            => AfterGridTypingPause(ContestRxGridSettled);

        private void ContestRxGridSettled()
        {
            string grid = (_contestRxGridBox != null ? _contestRxGridBox.Text ?? string.Empty : string.Empty).Trim();
            bool whole = MapGridOf(grid) != null;   // KM72O counts too: the map shows KM72
            if (!whole && !_contestGridOnMap) return;   // nothing on the map to take away
            _contestGridOnMap = whole;
            // No callsign: only the 4X map draws from the grid alone (see MapIs4X).
            if (string.IsNullOrWhiteSpace(TB_DXCallsign.Text) && !MapIs4X) return;
            if (whole) SetAzimuth(); else ClearAzimuth();
        }

        // THE RECEIVED GRID IS CHECKED like My Locator: on leaving the box, and again on Add (below) -
        // in a contest the operator often types the grid and presses F1 without leaving the box. Empty
        // is let through here; whether the exchange may be empty is Validate's question.
        private bool ContestRxGridIsWrong(out string grid)
        {
            grid = (_contestRxGridBox != null ? _contestRxGridBox.Text ?? string.Empty : string.Empty).Trim().ToUpperInvariant();
            return grid.Length > 0 && !MaidenheadLocator.IsValidLocator(grid);
        }

        // THE DX GRID A CONTEST QSO IS SAVED WITH. In a contest whose received exchange is a grid
        // (Sukkot), that grid is where the station really is - and the DX Locator box holds QRZ's grid,
        // its HOME, which for 4X/KC1USQ was Boston and scored 8,804 km. So the received grid replaces
        // it, and the distance (QSO.FillDistance) is measured to it. Anything else: the box as typed.
        private string DxLocatorForLog()
        {
            string typed = TB_DXLocator.Text;
            if (_contestRxGridBox == null) return typed;
            string grid = (_contestRxGridBox.Text ?? string.Empty).Trim().ToUpperInvariant();
            return MaidenheadLocator.IsValidLocator(grid) ? grid : typed;
        }

        private string ContestRxGridMessage(string grid)
            => "\"" + grid + "\" is not a grid locator.\n\nType " + MaidenheadLocator.ShortFormatHint + ".";

        private void ContestRxGridBox_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_fieldWarningOpen) return;
            // ONLY WHEN HE MOVES ON TO ANOTHER BOX IN THIS WINDOW. Clicking the window's close button,
            // a menu, the map or another program took the focus too - and the warning then pulled it
            // back into this box every time, so HolyLogger could not be closed. Add checks it anyway.
            var to = e.NewFocus as DependencyObject;
            if (!(to is TextBox || to is ComboBox) || Window.GetWindow(to) != this) return;
            if (!ContestRxGridIsWrong(out string grid)) return;
            e.Handled = true;
            WarnInvalidField(_contestRxGridBox, ContestRxGridMessage(grid), "Wrong Grid Locator");
        }

        // Called by Add: false (and the warning shown) when the received grid is not a grid locator -
        // or is EMPTY: in a contest that asks for the grid it is the exchange, and a QSO without it
        // was saved all the same (nothing else checks the contest boxes).
        // Not while HolyLogger is closing: pressing X always closes it. If he answered "save" to the
        // unsaved-QSO question on the way out, the QSO is saved as typed rather than lost - a wrong
        // grid can be put right later in the Log Workshop, a lost QSO cannot.
        private bool _closeInProgress;

        // THE GRID YOU SEND IS MY LOCATOR. There were two boxes for the station's own grid - My Locator
        // and the Grid Locator in the Exchange send row - and the log took one for ADIF MY_GRIDSQUARE and
        // the other for the sent exchange (STX, the Cabrillo QSO line), so changing one left the log
        // carrying two grids. His rule: the send-row grid is a copy of My Locator, shown as text that
        // cannot be typed in, and My Locator must be a good grid before a QSO is added.
        private TextBox _contestSendGridBox;
        private bool _myLocatorCopyWired;

        // THE SENT UTC (BARTG RTTY sends the QSO's time, HHMM) IS THE QSO TIME. It used to fall into
        // the "remembered last typed value" bucket, so it went out stale after the first QSO. Now it is
        // a read-only copy of the QSO Time box: that box ticks with the clock, stops when the operator
        // sets the time by hand (Time Manual) or edits a QSO, and is what the QSO is logged with -
        // so the sent time and the logged time can never disagree.
        private TextBox _contestSendUtcBox;
        private bool _qsoTimeCopyWired;

        private string QsoTimeForExchange()
        {
            return TP_Time != null && TP_Time.Value.HasValue
                ? TP_Time.Value.Value.ToString("HHmm", System.Globalization.CultureInfo.InvariantCulture)
                : DateTime.UtcNow.ToString("HHmm", System.Globalization.CultureInfo.InvariantCulture);
        }

        private void ShowAsCopyOfQsoTime(TextBox box)
        {
            _contestSendUtcBox = box;
            box.IsReadOnly = true;
            box.Focusable = false;
            box.IsTabStop = false;
            // Looks like the other send boxes (his choice), it just cannot be typed in.
            box.Cursor = System.Windows.Input.Cursors.Arrow;
            box.ToolTip = "The QSO time - change it there.";
            box.Text = QsoTimeForExchange();

            // One handler for the life of the window (the send row is rebuilt on every callsign change).
            if (_qsoTimeCopyWired || TP_Time == null) return;
            _qsoTimeCopyWired = true;
            TP_Time.ValueChanged += (s, e) =>
            {
                if (_contestSendUtcBox == null) return;
                string t = QsoTimeForExchange();
                if (_contestSendUtcBox.Text != t) _contestSendUtcBox.Text = t;
            };
        }

        private string MyLocatorForExchange()
            => TB_MyLocator != null ? (TB_MyLocator.Text ?? string.Empty).Trim().ToUpperInvariant() : string.Empty;

        private void ShowAsCopyOfMyLocator(TextBox box)
        {
            _contestSendGridBox = box;
            box.IsReadOnly = true;
            box.Focusable = false;
            box.IsTabStop = false;
            box.Background = System.Windows.Media.Brushes.Transparent;
            box.BorderThickness = new Thickness(0);
            box.FontWeight = FontWeights.Bold;
            box.Cursor = System.Windows.Input.Cursors.Arrow;
            box.ToolTip = "Copied from My Locator - change it there.";
            box.Text = MyLocatorForExchange();

            // One handler for the life of the window: the send row is rebuilt on every callsign change,
            // and a handler added per rebuild would pile up.
            if (_myLocatorCopyWired || TB_MyLocator == null) return;
            _myLocatorCopyWired = true;
            TB_MyLocator.TextChanged += (s, e) =>
            {
                if (_contestSendGridBox != null) _contestSendGridBox.Text = MyLocatorForExchange();
            };
        }

        // Called by Add in a contest that sends the grid: false (and the warning shown) when My Locator
        // is empty or not a grid square, since that is what goes out as the exchange.
        internal bool ContestMyGridOkBeforeSave()
        {
            if (_closeInProgress || _contestSendGridBox == null || _fieldWarningOpen) return true;
            string grid = MyLocatorForExchange();
            if (grid.Length > 0 && MaidenheadLocator.IsValidLocator(grid)) return true;

            string message = grid.Length == 0
                ? "My Locator is empty.\n\nThis contest sends your grid locator. Type it in My Locator."
                : "\"" + grid + "\" in My Locator is not a valid grid square.\n\n" + MaidenheadLocator.FormatHint;
            if (Properties.Settings.Default.isLocked)
                message += "\n\nThe station boxes are locked - press the lock to change it.";
            WarnInvalidField(TB_MyLocator, message, grid.Length == 0 ? "No My Locator" : "Invalid My Locator");
            return false;
        }

        internal bool ContestRxGridOkBeforeSave()
        {
            if (_closeInProgress || _contestRxGridBox == null) return true;
            if (string.IsNullOrWhiteSpace(_contestRxGridBox.Text))
            {
                if (!_fieldWarningOpen)
                    WarnInvalidField(_contestRxGridBox, "The Grid Locator is empty.\n\nType the grid the station gave you.", "No Grid Locator");
                return false;
            }
            if (!ContestRxGridIsWrong(out string grid)) return true;
            if (!_fieldWarningOpen)
                WarnInvalidField(_contestRxGridBox, ContestRxGridMessage(grid), "Wrong Grid Locator");
            return false;
        }

        // Empties the contest received-exchange cells beside RST-R. Called from the form Clear (F9/F1)
        // so those cells reset like every other QSO field; the RST-R cell is handled by the normal
        // RST reset. No-op outside contest mode (the list is empty).
        internal void ClearContestReceivedExchange()
        {
            foreach (var b in _contestRxBoxes)
                b.Text = string.Empty;
            foreach (var b in _contestCommentBoxes)
                b.Text = string.Empty;
        }

        // THE COMMENT BOXES (Contest.CommentFields - Sukkot's Holyland Square): not the exchange, not
        // Cabrillo; on Add what is typed in them is put after whatever he typed in the Comment, so it is
        // in every ADIF export. Only the value itself - "K07YZ", no label (his wording).
        private readonly List<TextBox> _contestCommentBoxes = new List<TextBox>();

        // Sukkot: the Holyland Square box starts exactly under the Channel box above it (his layout).
        // Where the Channel box starts is kept by AddContestChannelCell; the gap in front of the first
        // comment box is whatever takes it there. No Channel box (another contest): left as it is.
        private double _contestChannelLeft = double.NaN;

        private void AlignContestCommentCells()
        {
            if (double.IsNaN(_contestChannelLeft) || _contestCommentBoxes.Count == 0) return;
            if (!(_contestCommentBoxes[0].Parent is StackPanel first)) return;
            double used = 0;
            foreach (UIElement cell in ContestRxPanel.Children)
            {
                if (cell == first) break;
                cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                used += cell.DesiredSize.Width;     // includes the cell's own right margin
            }
            double gap = Math.Max(10, _contestChannelLeft - ContestRxPanel.Margin.Left - used);
            first.Margin = new Thickness(gap, first.Margin.Top, first.Margin.Right, first.Margin.Bottom);
        }

        internal string CommentWithContestNotes(string typedComment)
        {
            if (_contestCommentBoxes.Count == 0) return typedComment;   // not such a contest: unchanged
            string comment = (typedComment ?? string.Empty).Trim();
            foreach (var b in _contestCommentBoxes)
            {
                string value = ContestNoteValue(b);
                if (value.Length == 0) continue;
                comment = comment.Length == 0 ? value : comment + " " + value;
            }
            return comment;
        }

        // A square is stored the way it is typed on the form: no dashes, capitals (K07YZ).
        private static string ContestNoteValue(TextBox box)
            => (box.Text ?? string.Empty).Trim().Replace("-", string.Empty).Replace(" ", string.Empty).ToUpperInvariant();

        private bool ContestNoteIsWrong(TextBox box, out string value)
        {
            value = ContestNoteValue(box);
            return value.Length > 0 && string.Equals(box.Tag as string, "HOLYLAND_AREA") && !IsHolylandSquare(value);
        }

        private static string HolylandSquareMessage(string value)
            => "\"" + value + "\" is not a Holyland square.\n\nA square is a letter, 2 digits and 2 letters (e.g. K07YZ), and must be one of the official Holyland squares.";

        // Checked like the Grid Locator: on moving to another box, and again on Add. Empty is fine.
        private void ContestCommentBox_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_fieldWarningOpen) return;
            var box = sender as TextBox;
            var to = e.NewFocus as DependencyObject;
            if (box == null || !(to is TextBox || to is ComboBox) || Window.GetWindow(to) != this) return;
            if (!ContestNoteIsWrong(box, out string value)) return;
            e.Handled = true;
            WarnInvalidField(box, HolylandSquareMessage(value), "Wrong Holyland Square");
        }

        // AN EMPTY EXCHANGE BOX IS SAID ON ADD (his request, 2026-12-03). A contest QSO used to be saved
        // with empty exchange boxes and no word, and a QSO missing part of the exchange is one the
        // adjudicator throws out. It only asks: he may know better (a station that sent nothing for a
        // field, a contact logged now and fixed later). Read-only boxes (sent UTC, sent grid) are left
        // out - they fill themselves, and My Locator has its own check.
        internal bool ConfirmContestExchangeBeforeSave()
        {
            if (!Properties.Settings.Default.ContestMode || Contests.ContestService.Active == null) return true;

            var received = new List<TextBox>();
            if (_contestRstRcvdBox != null) received.Add(_contestRstRcvdBox);
            received.AddRange(_contestRxBoxes);
            var sent = new List<TextBox>();
            if (_contestRstSentBox != null) sent.Add(_contestRstSentBox);
            sent.AddRange(_contestSendBoxes);

            Func<TextBox, bool> empty = b => b != null && !b.IsReadOnly && b.IsVisible
                                             && string.IsNullOrWhiteSpace(b.Text);
            var emptyReceived = received.Where(empty).ToList();
            var emptySent = sent.Where(empty).ToList();
            if (emptyReceived.Count == 0 && emptySent.Count == 0) return true;

            Func<TextBox, string> name = b =>
                b.Parent is StackPanel cell && cell.Children.Count > 0 && cell.Children[0] is TextBlock caption
                    ? caption.Text : "?";
            var lines = new List<string>();
            if (emptyReceived.Count > 0) lines.Add("Received: **" + string.Join(", ", emptyReceived.Select(name)) + "**");
            if (emptySent.Count > 0) lines.Add("Send: **" + string.Join(", ", emptySent.Select(name)) + "**");

            bool logItAnyway = HolyMessageBox.ShowConfirm(
                "Empty exchange box:" + Environment.NewLine + string.Join(Environment.NewLine, lines)
                + Environment.NewLine + Environment.NewLine + "Log the QSO anyway?",
                "Check the exchange", HolyMsgType.Warning, this, 0, "Log it anyway", "Let me fill it");

            if (!logItAnyway)
            {
                TextBox first = emptyReceived.Concat(emptySent).First();
                try { first.Focus(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                return false;
            }

            // AND THE COPY-TARGET LOG? (his request, 2026-12-03). A QSO saved with part of its exchange
            // missing may be one he does not want in his other log too, so when this log copies its
            // QSOs, he is asked. Only asked here, after "Log it anyway" - a full QSO is copied as always.
            try
            {
                long? target = dal.GetCopyTargetLogId(dal.ActiveLogId);
                // Never asked about a contest log: QSOs are never copied into one (CopyQsoToTargetIfConfigured).
                if (target.HasValue && target.Value > 0 && target.Value != dal.ActiveLogId
                    && string.IsNullOrWhiteSpace(dal.GetLogEventType(target.Value)))
                {
                    string targetName = (dal.GetLogName(target.Value) ?? string.Empty).Trim();
                    bool copyToo = HolyMessageBox.ShowConfirm(
                        "Copy this QSO to the log **" + (targetName.Length > 0 ? targetName : "it copies to") + "** too?",
                        "Copy to the other log", HolyMsgType.Info, this, 0, "Copy it too", "Only this log");
                    _skipCopyForThisAdd = !copyToo;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return true;
        }

        // Set by the question above for the one Add that asked it; AddBtn_Click clears it each time.
        private bool _skipCopyForThisAdd;

        internal bool ContestNotesOkBeforeSave()
        {
            if (_closeInProgress) return true;   // X wins, as for the Grid Locator
            foreach (var b in _contestCommentBoxes)
                if (ContestNoteIsWrong(b, out string value))
                {
                    if (!_fieldWarningOpen) WarnInvalidField(b, HolylandSquareMessage(value), "Wrong Holyland Square");
                    return false;
                }
            return true;
        }

        // A RECEIVED UTC IS A TIME, HHMM. He typed "SDFG" into it and it was taken. Now only digits go
        // in, at most four, and only ones that can still make a real time: hour 00-23, minute 00-59.
        // Each keystroke (and a paste) is checked against what the box WOULD hold, so a half-typed
        // time like "1" or "23" is fine but "24" or "236" is refused on the spot.
        private static bool IsPartialUtcTime(string t)
        {
            if (t.Length > 4) return false;
            foreach (char c in t) if (c < '0' || c > '9') return false;
            if (t.Length >= 1 && t[0] > '2') return false;
            if (t.Length >= 2 && (t[0] - '0') * 10 + (t[1] - '0') > 23) return false;
            if (t.Length >= 3 && t[2] > '5') return false;
            return true;
        }

        // EVERY CONTEST BOX REFUSES RUBBISH (his request, 2026-12-02: "SDFG" in the UTC box, "SDAF" in
        // CQ Zone). Each field gets the characters its value is made of, and where the value has a fixed
        // form, only text that can still become that form. Each keystroke and each paste is checked
        // against what the box WOULD hold, so a half-typed value is fine but a wrong one never gets in.
        // Only rules that are certain from the contests' own definitions; GRID and HOLYLAND_AREA keep
        // their own checks, SERIAL keeps AllowDigitsOnly.
        private static readonly string[] Continents = { "AF", "AN", "AS", "EU", "NA", "OC", "SA" };

        private static Func<string, bool> ContestFieldRule(string field, Contests.Contest contest)
        {
            string f = (field ?? string.Empty).Trim().ToUpperInvariant();
            Func<string, bool> digits = t => t.All(c => c >= '0' && c <= '9');
            Func<string, bool> lettersDigits = t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z'));
            Func<int, int, Func<string, bool>> number = (maxLen, max) => t =>
                t.Length <= maxLen && digits(t)
                && (t.Length == 0 || int.Parse(t, System.Globalization.CultureInfo.InvariantCulture) <= max);
            // IARU HF: HQ stations send their society (ARRL, DARC...) where the others send a zone, and
            // the box cannot tell which is coming - so there a zone box takes letters too.
            bool hqContest = contest?.Exchange != null
                && contest.Exchange.Keys.Any(k => k.EndsWith("_HQ", StringComparison.OrdinalIgnoreCase));

            switch (f)
            {
                case "UTC_TIME":  return IsPartialUtcTime;                       // HHMM, 0000-2359
                case "CQ_ZONE":   return number(2, 40);
                case "ITU_ZONE":  return hqContest ? lettersDigits : number(2, 90);
                case "AGE":       return number(2, 99);                          // "00" = not told
                case "CHECK":     return number(2, 99);                          // last 2 digits of a year
                case "RST": case "RS": return t => t.Length <= 3 && digits(t);
                case "PRECEDENCE": return t => t.Length <= 1 && t.All(c => "ABMQSU".IndexOf(c) >= 0);
                case "CONTINENT": return t => t.Length <= 2 && Continents.Any(x => x.StartsWith(t, StringComparison.Ordinal));
                case "NAME":      return t => t.All(c => (c >= 'A' && c <= 'Z') || c == '-');
                case "AGE_GROUP": return t => t.All(c => (c >= 'A' && c <= 'Z') || c == ' ');   // OM / YL / YOUTH / YOUTH YL
                case "CALLSIGN":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '/');
                case "IOTA_REF":
                case "POTA_REF":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '-');
                case "SOTA_REF":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '-' || c == '/');
                case "GRID":
                case "HOLYLAND_AREA":
                case "SERIAL":    return null;                                   // checked elsewhere
                default:          return lettersDigits;   // states, provinces, districts, sections, classes, power, member numbers
            }
        }

        private static void GuardContestField(TextBox box, string field, Contests.Contest contest)
        {
            if (box == null) return;
            Func<string, bool> rule = ContestFieldRule(field, contest);
            if (rule == null) return;
            string f = (field ?? string.Empty).Trim().ToUpperInvariant();
            if (f == "UTC_TIME") box.MaxLength = 4;
            else if (f == "CQ_ZONE" || f == "AGE" || f == "CHECK" || f == "CONTINENT"
                     || (f == "ITU_ZONE" && !rule("A"))) box.MaxLength = 2;   // ITU: not in IARU HF
            bool spaceOk = rule("A A");

            Func<string, string> after = typed =>
            {
                string cur = box.Text ?? string.Empty;
                int start = Math.Min(box.SelectionStart, cur.Length);
                int len = Math.Min(box.SelectionLength, cur.Length - start);
                return cur.Remove(start, len).Insert(start, typed ?? string.Empty).ToUpperInvariant();
            };

            box.PreviewTextInput += (s, e) => { if (!rule(after(e.Text))) e.Handled = true; };
            // The space bar does not raise PreviewTextInput as printable text in a TextBox.
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Space && !(spaceOk && rule(after(" ")))) e.Handled = true; };
            DataObject.AddPastingHandler(box, (s, e) =>
            {
                string pasted = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                    ? (e.DataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty).Trim()
                    : string.Empty;
                if (!rule(after(pasted))) e.CancelCommand();
            });
        }

        private static bool IsSerialField(string field)
            => string.Equals((field ?? string.Empty).Trim(), "SERIAL", StringComparison.OrdinalIgnoreCase);

        // A SERIAL IS A NUMBER. Nothing else can be sent or received in that cell, and a contest log
        // carrying "FIX IT" where a serial belongs is a QSO the adjudicator throws out - so the letters
        // are refused as they are typed rather than found at Cabrillo time. Typing AND pasting: a paste
        // is the way a wrong value most often arrives, and blocking only the keyboard would leave the
        // rule half-enforced. (STATE_OR_SERIAL is deliberately not included: in those contests the cell
        // holds a state OR a serial, and letters are correct there.)
        private static void AllowDigitsOnly(TextBox box)
        {
            if (box == null) return;

            box.PreviewTextInput += (s, e) =>
            {
                foreach (char c in e.Text ?? string.Empty)
                    if (!char.IsDigit(c)) { e.Handled = true; return; }
            };

            // The space bar does not raise PreviewTextInput as printable text in a TextBox.
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Space) e.Handled = true; };

            DataObject.AddPastingHandler(box, (s, e) =>
            {
                string pasted = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                    ? (e.DataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty)
                    : string.Empty;
                if (pasted.Length > 0 && pasted.All(char.IsDigit)) return;   // clean paste -> let it through
                e.CancelCommand();
            });
        }

        // Friendly label + box width for a contest exchange field name.
        private static void ContestFieldUi(string field, out string label, out double width)
        {
            switch ((field ?? string.Empty).ToUpperInvariant())
            {
                case "SERIAL": label = "Serial"; width = 60; break;
                case "CQ_ZONE": label = "CQ Zone"; width = 52; break;
                case "ITU_ZONE": label = "ITU"; width = 48; break;
                case "CONTINENT": label = "Cont"; width = 52; break;
                case "HOLYLAND_AREA": label = "Holyland Square"; width = 100; break;
                case "STATE": case "STATE_PROVINCE": case "PROVINCE": label = "State/Prov"; width = 72; break;
                case "NAME": label = "Name"; width = 90; break;
                case "AGE": label = "Age"; width = 44; break;
                case "POWER": label = "Power"; width = 52; break;
                case "ARRL_SECTION": case "FIELD_DAY_SECTION": label = "Section"; width = 60; break;
                case "IOTA_REF": label = "IOTA"; width = 64; break;
                case "PRECEDENCE": label = "Prec"; width = 44; break;
                case "CHECK": label = "Check"; width = 48; break;
                case "MEMBER_NR": label = "Member#"; width = 64; break;
                case "CALLSIGN": label = "Call"; width = 90; break;
                case "FIELD_DAY_CLASS": label = "Class"; width = 56; break;
                case "GRID": label = "Grid Locator"; width = 100; break;   // as wide as its label
                case "DXCC": label = "DXCC"; width = 56; break;
                case "STATE_PROVINCE_DXCC": label = "St/Pr/DX"; width = 72; break;
                case "STATE_OR_SERIAL": label = "St/Ser"; width = 64; break;
                case "UTC_TIME": label = "UTC"; width = 56; break;
                case "IARU_HQ_ABBREVIATION": label = "Zone/HQ"; width = 64; break;
                case "AGE_GROUP": label = "Age"; width = 48; break;
                case "DX": label = "Power"; width = 56; break;
                default: label = field; width = 70; break;
            }
        }

        // Right-click either contest frame to pick its colour in place. The frames are palette
        // tokens (ContestRxBg / ContestTxBg), so this shortcut writes the choice into the user's
        // Custom color scheme -- the exact same place View > Color Scheme > Customize Colors edits
        // it -- and DynamicResource repaints the frame instantly.
        private void ContestExchangeFrame_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            PickCustomTokenColor("ContestRxBg");
            e.Handled = true;
        }

        private void ContestSendBand_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            PickCustomTokenColor("ContestTxBg");
            e.Handled = true;
        }
    }
}
