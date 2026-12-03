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
    // The keyboard: function keys, shortcuts, and what may be typed into the boxes.
    public partial class MainWindow
    {
        // Tunnels from the window root for EVERY key, regardless of which field has focus — so Esc
        // can clear a selected log row even though keyboard focus normally stays on the entry fields.
        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            if (QSODataGrid == null) return;

            // Leave an in-progress cell edit alone: there the source is the edit TextBox inside a
            // DataGridCell, and Esc should cancel that edit (handled by the grid further down the tunnel).
            bool editingGridCell = (e.OriginalSource is System.Windows.Controls.Primitives.TextBoxBase)
                                   && FindVisualParent<DataGridCell>(e.OriginalSource as DependencyObject) != null;
            if (editingGridCell) return;

            // If a log row (or cell) is highlighted, Esc clears the selection (row returns to its
            // normal color) and is consumed so it doesn't also fire the global Esc = Clear-the-entry-
            // form. When nothing is selected, Esc falls through unchanged and still clears the form.
            bool hasSelection = QSODataGrid.SelectedItem != null
                                || QSODataGrid.SelectedItems.Count > 0
                                || QSODataGrid.SelectedCells.Count > 0;
            if (hasSelection)
            {
                QSODataGrid.UnselectAll();
                QSODataGrid.UnselectAllCells();
                QSODataGrid.SelectedItem = null;
                e.Handled = true;
            }
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            // Ctrl+K: the CW keyer, the same key every contest logger uses for it. It TOGGLES -
            // the key that opened the window also puts it away. The same key does the same job from
            // inside the window itself (see CwKeyboardWindow), which is where the focus usually is.
            if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                if (cwKeyboard != null) CloseCwKeyboard(); else OpenCwKeyboard();
                e.Handled = true;
                return;
            }

            // Ctrl+M: ESM off and on, the same key N1MM uses.
            if (e.Key == Key.M && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                ToggleEsm();
                e.Handled = true;
                return;
            }

            // ESM first: with it on, Enter sends the message this contact is up to. It hands the key
            // back untouched when it is off, when there is no radio, and in S&P over an empty form -
            // so "Enter adds the QSO" still works everywhere ESM has nothing to say.
            if (e.Key == Key.Enter && TryHandleEsmEnter())
            {
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter && Properties.Settings.Default.AddQSOWithEnter)
            {
                AddQsoFrom("Enter (Add QSO with Enter is on)");
                return;
            }

            if (HandleGlobalFunctionKey(e.Key, e.IsRepeat))
            {
                e.Handled = true;
            }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.Insert)
            {
                e.Handled = true;
                return;
            }

            // Handle the function/message keys here (tunneling preview) so they work regardless of
            // which child control currently has keyboard focus. The bubbling Window_KeyDown only
            // fires if the focused control (e.g. the callsign box or QSO grid) doesn't consume the
            // key first, which is why the keys appeared "blocked" until a control was clicked.
            if (HandleGlobalFunctionKey(e.Key, e.IsRepeat))
            {
                e.Handled = true;
            }
        }

        protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseLeftButtonDown(e);

            // When a log row is selected (highlighted blue) and the user left-clicks somewhere
            // that is not inside the log grid (e.g. the DX Callsign box), drop the selection so the
            // row no longer stays blue. Right-click / context-menu keeps the row highlighted via the
            // grid's InactiveSelection resource, which is a separate path and unaffected here.
            if (QSODataGrid != null && QSODataGrid.SelectedItem != null)
            {
                var grid = FindVisualParent<DataGrid>(e.OriginalSource as DependencyObject);
                if (grid != QSODataGrid)
                {
                    QSODataGrid.UnselectAll();
                }
            }
        }

        // True while the caret is in the no-CAT frequency box. It treats Esc as "undo this edit", which
        // only reaches it if the window-wide Esc stands aside.
        private bool IsEditingFrequency()
        {
            return TB_FreqNoCat != null && TB_FreqNoCat.IsKeyboardFocused;
        }

        // Central handler for the application-wide function keys. Returns true if the key was handled.
        // Shared by the main window preview and the cluster window so the keys keep responding even
        // when a secondary window (e.g. the Cluster window) has keyboard focus.
        // Ignores auto-repeat for the F5-F8 message keys so a held key doesn't toggle CW on and off.
        private bool FreeTextHasFocus()
        {
            var focused = Keyboard.FocusedElement;
            return focused != null
                   && (focused == TB_DX_Name || focused == TB_QTH || focused == TB_Comment || focused == TB_ActivitySigInfo);
        }

        private bool HandleGlobalFunctionKey(Key key, bool isRepeat, string fromWindow = "the main window")
        {
            // THE KEYER TAKES ALL TWELVE WHILE IT IS OPEN. That is the set a contester's hands already
            // know from N1MM, and it is why the keyer exists - so F1 is his CQ and not Add QSO for as
            // long as the window is up. Close the keyer and every key below means what it always meant.
            //
            // NOTHING BECOMES UNREACHABLE. Add, Options, Spot, Suggest and Clear all have a button or a
            // menu item of their own, Esc still clears the form, and inside a contest the QSO is logged
            // by the {LOG} in the TU text or by Enter with ESM on.
            if (cwKeyboard != null && key >= Key.F1 && key <= Key.F12)
            {
                if (!isRepeat) cwKeyboard.PressButton(key - Key.F1);
                return true;
            }

            // AND ; AND ' (his request, 2026-12-01, after N1MM) - each sends its own macro, written in
            // CW Macros under Keyboard keys. Not with Shift (: and "), and not while he is typing into a
            // box where those marks are ordinary text: the name, the QTH, the comment, the activity info.
            // From the main window only: the Cluster window's boxes are not the QSO form.
            if (cwKeyboard != null && (key == Key.OemSemicolon || key == Key.OemQuotes)
                && fromWindow == "the main window"
                && Keyboard.Modifiers == ModifierKeys.None && !FreeTextHasFocus())
            {
                if (!isRepeat) cwKeyboard.PressExtraKey(key == Key.OemSemicolon ? 0 : 1);
                return true;
            }

            if (key == Key.F1)
            {
                AddQsoFrom("F1 in " + fromWindow);
                return true;
            }
            // F2, F3 AND F4 ARE NOT SHORTCUTS ANY MORE. They went to Options, Spot and the callsign
            // suggestions, and the CW keyer needs the whole run of twelve for its macros. Each of the
            // three has a control of its own that never went anywhere - the Options menu item, the Spot
            // button, the Suggest button - so nothing became unreachable; only the key is gone, and the
            // labels no longer name one.
            if (key == Key.F9 || key == Key.Escape)
            {
                // Esc belongs to whichever frequency editor the caret is sitting in: there it undoes the
                // edit in progress and puts back the frequency that was there. This is a TUNNELING
                // handler, so without stepping aside it consumed Esc before the box ever saw it - and
                // ClearBtn_Click deliberately leaves the frequency alone, so what the operator had just
                // typed survived and looked as though Esc had accepted it. F9 still clears the form from
                // anywhere, including from inside these boxes.
                //
                // A TRANSMISSION GOING OUT COMES FIRST (2026-11-26): Esc stops it even with the caret in
                // a frequency box - before, the box took Esc and the transmitter stayed on. Once nothing
                // is going out, the next Esc undoes the frequency edit as before.
                if (key == Key.Escape && StopActiveMessageTransmission())
                    return true;

                if (key == Key.Escape && IsEditingFrequency())
                    return false;

                // Esc also aborts a message transmission in progress (SSB voice or CW, a Msg key or the
                // Play button) — the same as pressing the sending key again. If nothing is being
                // transmitted it clears the entry form as before. (F9 keeps its clear-only behaviour.)
                ClearBtn_Click(null, null);
                return true;
            }
            if (key >= Key.F5 && key <= Key.F8)
            {
                if (!isRepeat)
                {
                    TriggerVoiceMessage(key - Key.F4);
                }
                return true;
            }

            return false;
        }

        // Forwards function keys pressed while a secondary window (e.g. the Cluster window or the
        // Cluster Settings window) has focus, so F1/F2/F3/F5-F8/F9 keep working without switching
        // back to the main window first. Attach this to any new top-level window that should
        // inherit the global function-key behavior.
        private void ForwardGlobalFunctionKeys(object sender, KeyEventArgs e)
        {
            if (HandleGlobalFunctionKey(e.Key, e.IsRepeat, "the Cluster window"))
            {
                e.Handled = true;
            }
        }

        private void TB_Exchange_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            //if (!char.IsDigit(e.Text, e.Text.Length - 1))
            //    e.Handled = true;
        }

        // ITU/CQ zone boxes accept digits only.
        private void ZoneTextBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            foreach (char c in e.Text)
            {
                if (!char.IsDigit(c)) { e.Handled = true; return; }
            }
        }

        // True only when every character belongs to the Latin script (or is a common digit,
        // space or punctuation symbol). Standard ASCII plus the Latin accented ranges are
        // allowed — so names like "José" or "Müller" pass — while non-Latin scripts such as
        // Hebrew, Cyrillic, Greek, Arabic and CJK are rejected.
        private static bool IsEnglishOnly(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            foreach (char c in text)
            {
                if (!IsAllowedLatinChar(c))
                    return false;
            }
            return true;
        }

        private static bool IsAllowedLatinChar(char c)
        {
            // Printable ASCII: English letters, digits and common punctuation (U+0020..U+007E).
            if (c >= ' ' && c <= '~') return true;
            // Latin-1 Supplement: accented Western letters (U+00A0..U+00FF).
            if (c >= ' ' && c <= 'ÿ') return true;
            // Latin Extended-A and Extended-B (U+0100..U+024F).
            if (c >= 'Ā' && c <= 'ɏ') return true;
            // Latin Extended Additional (U+1E00..U+1EFF, e.g. Vietnamese letters).
            if (c >= 'Ḁ' && c <= 'ỿ') return true;
            // Everything else - Hebrew, Cyrillic, Greek, Arabic, CJK, etc. - is rejected.
            return false;
        }

        // Throttles the "wrong keyboard language" beep so a held-down key (auto-repeat) or fast
        // mashing does not machine-gun the sound; a deliberate keystroke still beeps each time.
        private DateTime _lastNonEnglishBeepUtc = DateTime.MinValue;

        // Blocks non-English characters typed into any text box, and beeps so the operator notices
        // their keyboard is in a non-English state (e.g. Hebrew) — otherwise the blocked keystroke
        // is silent and looks like the field is broken.
        private void GlobalTextBox_EnglishOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (SupportMailWindow.TakesAnyLanguage(sender as TextBox)) return;
            if (!IsEnglishOnly(e.Text))
            {
                e.Handled = true;
                BeepRefusedKey();
            }
        }

        // THE SAME BEEP FOR EVERY REFUSED KEY, wherever it was refused. It was written for a keyboard
        // left in Hebrew, but a character blocked for any other reason is just as silent and looks just
        // as much like a broken field - a % or a ; in a CW macro, which no keyer can send. Static so
        // the macro editor and the keyer's own line can reach it; they are not this window.
        internal static void BeepRefusedKey()
        {
            var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
            if (main == null) return;

            main.PlayRefusedKeyBeep();
        }

        private void PlayRefusedKeyBeep()
        {
            try
            {
                if (!Properties.Settings.Default.NonEnglishKeyBeep) return;

                var now = DateTime.UtcNow;
                if ((now - _lastNonEnglishBeepUtc).TotalMilliseconds <= 200) return;

                _lastNonEnglishBeepUtc = now;

                // Route to the user's chosen device (e.g. speakers) so it doesn't go into a USB codec.
                PlayClusterAlertSound("Beep", Properties.Settings.Default.SoundOutputDevice);
            }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Cancels a paste into any text box when the clipboard text contains non-English characters.
        //
        // A LINE BREAK IS NOT A FOREIGN LETTER. Tab, carriage return and line feed sit below space in
        // the table, so the English test refused them - and a paste is all or nothing, which meant that
        // copying a whole line from Notepad, a web page or a spreadsheet put NOTHING in the box and said
        // nothing about why. Text is judged with those three taken out; a box that does not accept
        // returns then gets the same text as one line, breaks and tabs turned into single spaces.
        private void GlobalTextBox_EnglishOnly_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            if (e.DataObject.GetDataPresent(DataFormats.UnicodeText) || e.DataObject.GetDataPresent(DataFormats.Text))
            {
                string text = (e.DataObject.GetData(DataFormats.UnicodeText) ?? e.DataObject.GetData(DataFormats.Text)) as string;
                if (!SupportMailWindow.TakesAnyLanguage(sender as TextBox) && !IsEnglishOnly((text ?? string.Empty).Replace("\t", "").Replace("\r", "").Replace("\n", "")))
                {
                    e.CancelCommand();
                    return;
                }

                var box = sender as TextBox;
                if (box != null && !box.AcceptsReturn && text != null && text.IndexOfAny(new[] { '\t', '\r', '\n' }) >= 0)
                {
                    e.DataObject = new DataObject(DataFormats.UnicodeText, OneLine(text));
                }
            }
            else
            {
                // Non-text payload (e.g. an image) - disallow.
                e.CancelCommand();
            }
        }

        // Pasted text as a single line: every run of breaks, tabs and spaces becomes one space.
        private static string OneLine(string text)
        {
            var said = new StringBuilder();
            bool gap = false;
            foreach (char c in text ?? string.Empty)
            {
                if (c == '\t' || c == '\r' || c == '\n' || c == ' ') { gap = said.Length > 0; continue; }
                if (gap) { said.Append(' '); gap = false; }
                said.Append(c);
            }
            return said.ToString();
        }
    }
}
