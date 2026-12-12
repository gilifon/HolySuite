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
    // The RST boxes.
    public partial class MainWindow
    {
        // How many digits an RST report has in the current mode: 2 on voice, 3 on CW and the data modes,
        // where the report carries a tone digit as well. The contest RST cells read it too, since what is
        // typed in those is copied straight into these boxes.
        private int _rstDigits = 2;

        // The two RST boxes, set to the report the current mode uses - 59 on voice, 599 everywhere else -
        // and, on voice only, offering 59 down to 51 on a chevron. Rebuilt on every mode change rather
        // than written out in the XAML, so the two boxes can never disagree about the current mode.
        //
        // The digit limit moves with the mode as well, so the box will not ACCEPT a third digit on SSB or
        // a fourth on CW. It only limits typing - WPF leaves text assigned in code alone (measured) - so
        // opening an old QSO for editing still shows whatever was logged, however long it is, rather than
        // quietly dropping its last digit.
        //
        // The mode is passed in from CB_Mode's SelectionChanged, where CB_Mode.Text still holds the
        // PREVIOUS mode; everywhere else the dropdown itself is the truth.
        private void ResetRstForMode(string modeOverride = null)
        {
            if (TB_RSTSent == null || TB_RSTRcvd == null) return;

            string mode = (modeOverride ?? (CB_Mode == null ? "" : CB_Mode.Text) ?? "").Trim().ToUpperInvariant();
            bool voice = mode == "SSB" || mode == "FM" || mode == "AM";
            // A CONTEST WITH NO VOICE MODE IS NEVER 59. With the BARTG RTTY log open the mode box still
            // read SSB, so the report went out as 59 (his screenshot, 2026-12-02). The contest's own "modes" in
            // contests.json settle it: CW / RTTY / Digital only -> 599. "All" and "Mixed" count as voice.
            var activeContest = Properties.Settings.Default.ContestMode ? Contests.ContestService.Active : null;
            if (voice && activeContest != null && activeContest.Modes != null && activeContest.Modes.Count > 0
                && !activeContest.Modes.Any(m =>
                {
                    string cm = (m ?? string.Empty).Trim().ToUpperInvariant();
                    return cm == "SSB" || cm == "FM" || cm == "AM" || cm == "PHONE" || cm == "ALL" || cm == "MIXED";
                }))
                voice = false;

            _rstDigits = voice ? 2 : 3;
            string best = voice ? "59" : "599";

            // The list is offered on voice only. On CW and the data modes the report is 599 almost
            // without exception, so those boxes lose the chevron and go back to being plain typing boxes.
            ControlTemplate look = TryFindResource(voice ? "FlatEditableComboTemplate" : "FlatTypeOnlyComboTemplate") as ControlTemplate;

            foreach (ComboBox box in new[] { TB_RSTSent, TB_RSTRcvd })
            {
                if (look != null && !ReferenceEquals(box.Template, look)) box.Template = look;

                box.Items.Clear();
                // Best at the top, worst at the bottom: first the over-S9 reports, strongest first, then
                // the strength digit counting down from 9 to 1 while readability stays 5 - below R5 you
                // are not completing the contact.
                if (voice)
                {
                    foreach (string over in RstOverS9) box.Items.Add(over);
                    for (int s = 9; s >= 1; s--) box.Items.Add("5" + s);
                }
                box.Text = best;

                TextBox editor = RstEditor(box);
                // On voice there must be room to type 59+20; RstAfterTyping still stops a plain third digit.
                if (editor != null) editor.MaxLength = voice ? 5 : _rstDigits;
                GuardRstBox(box);
            }
            ResetContestRstCells(best);
        }

        // A report double-clicked in the decoded text (his request, 2026-12-12): into RST-R, and in a contest into
        // the cell that stands in for it.
        private void TakeReportFromDecode(string report)
        {
            try
            {
                if (TB_RSTRcvd == null || _rstDigits != 3) return;      // a voice report has no tone
                if (_contestRstRcvdBox != null) _contestRstRcvdBox.Text = report;
                TB_RSTRcvd.Text = report;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The TextBox inside an editable ComboBox. WPF builds it from the control template and insists on
        // the name PART_EditableTextBox; it is where MaxLength and the caret actually live, neither of
        // which the ComboBox itself exposes. ApplyTemplate is called first because this can run before
        // the window has ever been laid out.
        private static TextBox RstEditor(ComboBox box)
        {
            if (box == null) return null;
            try
            {
                box.ApplyTemplate();
                return box.Template == null ? null : box.Template.FindName("PART_EditableTextBox", box) as TextBox;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // THE WHOLE BOX OPENS THE LIST, not just the chevron. The chevron is 10px wide in a 36px box and
        // hitting it with a mouse mid-QSO is a nuisance, so a click anywhere on the box does what a click
        // on the chevron does. Typing is untouched: the box keeps the keyboard focus while the list is
        // open (StaysOpenOnEdit), so a report can still simply be typed over.
        //
        // ON THE BUTTON COMING UP, NOT GOING DOWN. Opening it on the way down looks like doing nothing at
        // all: the list appears and the ComboBox's own handling of the release closes it again before
        // anything is drawn. Measured all four ways in a test harness - open on down, open on down and
        // swallow the release, defer the opening, open on up - and only opening on the way up survives.
        //
        // Two things this must not break. On CW there IS no list - the box has no items and wears the
        // plain template - so it returns at once and stays an ordinary typing box. And a click on a value
        // in the open list must select that value: those clicks tunnel through this handler on their way
        // down, and are told apart by being outside the box's own rectangle, the popup hanging below it.
        private void RST_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            ComboBox box = sender as ComboBox;
            if (box == null || box.Items.Count == 0) return;

            Point p = e.GetPosition(box);
            if (p.X < 0 || p.Y < 0 || p.X > box.ActualWidth || p.Y > box.ActualHeight) return;

            TextBox editor = RstEditor(box);
            if (editor != null && !editor.IsKeyboardFocusWithin) editor.Focus();

            box.IsDropDownOpen = !box.IsDropDownOpen;
            e.Handled = true;
        }

        // NO DIGIT IS EVER LEFT HIGHLIGHTED. Landing in the box used to select the strength digit so that
        // typing one number changed 59 to 57, and picking a report off the list leaves WPF's own
        // selection over the value; both painted a block of colour across a two-digit box and read as if
        // something was wrong with it. The selection is dropped and the caret parked at the end instead.
        //
        // Typing still replaces rather than being refused by a full box: the box is marked FRESH while it
        // is newly focused, and the first character typed empties it first (RST_PreviewTextInput). So
        // "5", "7" gives 57, exactly as before, and nothing is tinted on the way.
        private ComboBox _rstFresh;

        private void RST_GotFocus(object sender, RoutedEventArgs e)
        {
            _rstFresh = sender as ComboBox;
            ClearRstSelection(sender as ComboBox);
        }

        // Only a number gets in, with N turned into 9 - the rule is ContestFields.RstAfterTyping.
        private void RST_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            string typed = e.Text;
            if (string.IsNullOrEmpty(typed) || typed.All(char.IsControl)) return;   // Enter, Esc
            e.Handled = true;
            TypeIntoRst(sender as ComboBox, typed);
        }

        // Puts the typed or pasted text into the box, or leaves the box as it is when the result would
        // not be a report.
        private void TypeIntoRst(ComboBox box, string typed)
        {
            TextBox editor = RstEditor(box);
            if (editor == null) return;

            bool fresh = ReferenceEquals(box, _rstFresh);
            string cur = fresh ? "" : editor.Text ?? "";
            int start = fresh ? 0 : Math.Min(editor.SelectionStart, cur.Length);
            int len = fresh ? 0 : Math.Min(editor.SelectionLength, cur.Length - start);

            string next = ContestFields.RstAfterTyping(cur.Remove(start, len).Insert(start, typed), _rstDigits == 2);
            if (next == null) return;

            _rstFresh = null;
            editor.Text = next;
            editor.CaretIndex = Math.Min(start + typed.Length, editor.Text.Length);
        }

        // The space bar does not arrive as typed text, and a paste arrives on its own event. Added once
        // per box: ResetRstForMode runs again on every mode change.
        private readonly HashSet<ComboBox> _rstGuarded = new HashSet<ComboBox>();

        private void GuardRstBox(ComboBox box)
        {
            if (!_rstGuarded.Add(box)) return;
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Space) e.Handled = true; };
            DataObject.AddPastingHandler(box, (s, e) =>
            {
                string pasted = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                    ? (e.DataObject.GetData(DataFormats.UnicodeText) as string ?? "").Trim()
                    : "";
                e.CancelCommand();
                if (pasted.Length > 0) TypeIntoRst(box, pasted);
            });
        }

        private void RST_DropDownClosed(object sender, EventArgs e)
        {
            ComboBox box = sender as ComboBox;
            _rstFresh = box;                        // typing after a pick starts a new report
            ClearRstSelection(box);
        }

        // AND AGAIN WHEN THE LIST OPENS. Opening the drop-down makes the ComboBox select the whole value
        // in its text box, and it does that AFTER the click that opened it - so clearing the selection on
        // focus alone left both digits highlighted, which is what a click looked like. Measured: with
        // this handler a click leaves 0 characters selected, without it 2.
        private void RST_DropDownOpened(object sender, EventArgs e)
        {
            ClearRstSelection(sender as ComboBox);
        }

        // Queued at Input priority because the ComboBox selects the text itself as focus comes back to
        // the box, after these events have been raised - clearing it any sooner would be undone.
        private void ClearRstSelection(ComboBox box)
        {
            TextBox editor = RstEditor(box);
            if (editor == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                editor.SelectionLength = 0;
                editor.CaretIndex = editor.Text.Length;
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        // OVER-S9 REPORTS. The list offers 59+5 ... 59+30, but the box is 42px wide and "59+30" needs
        // 45px at size 16, so the box shows only the "+30" part and the log gets the whole "59+30" back
        // from RstForLog. Even "+30" needs a smaller font, and the user wants it bold: measured in a
        // 42px box with this template and the left gap cut from 3px to 0, the text has 28px, and bold
        // "+30" is 27.9px at size 15. The size-16 minimum is waived for these values only, by the
        // user's explicit choice (2026-11-17); 59 down to 51 stay at 16, normal weight, 3px gap.
        private static readonly string[] RstOverS9 = { "59+30", "59+20", "59+15", "59+10", "59+5" };
        private const double RstOverS9FontSize = 15;

        // What an RST box holds as it goes into the log: "+10" in the box is "59+10" in the log.
        private string RstForLog(ComboBox box)
        {
            return ContestFields.RstForLog(box == null ? "" : box.Text, _rstDigits == 2);
        }

        // Fires for both RST boxes. A picked (or loaded) "59+10" is cut down to "+10", and the font
        // follows what the box holds: small for an over-S9 report, the usual 16 for anything else.
        // The cut is queued, not done here, because the ComboBox is still settling its own Text when
        // this event is raised.
        private void RST_TextChanged(object sender, TextChangedEventArgs e)
        {
            ComboBox box = sender as ComboBox;
            if (box == null) return;
            string text = box.Text ?? "";

            if (text.StartsWith("59+") && text.Length > 3)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if ((box.Text ?? "").StartsWith("59+") && box.Text.Length > 3)
                    {
                        box.Text = box.Text.Substring(2);
                        // At once, not only queued below: the next digit of a typed 59+20 goes after the 2.
                        TextBox typing = RstEditor(box);
                        if (typing != null) typing.CaretIndex = typing.Text.Length;
                        ClearRstSelection(box);
                    }
                }), System.Windows.Threading.DispatcherPriority.Input);
            }

            TextBox editor = RstEditor(box);
            if (editor == null) return;
            bool over = text.StartsWith("+") || text.StartsWith("59+");
            editor.FontSize = over ? RstOverS9FontSize : 16;
            editor.FontWeight = over ? FontWeights.Bold : FontWeights.Normal;
            editor.Padding = new Thickness(over ? 0 : 3, 0, 0, 0);
        }

        private void TB_RSTSent_TextChanged(object sender, TextChangedEventArgs e)
        {
            RST_TextChanged(sender, e);
            if (SMeter == null) return;
            if (TB_RSTSent.Text.StartsWith("+"))
                SMeter.SetSValue(9);
            else if (TB_RSTSent.Text.Length >= 2 && int.TryParse(TB_RSTSent.Text[1].ToString(), out int s))
                SMeter.SetSValue(s);
            else
                SMeter.SetSValue(0);
        }
    }
}
