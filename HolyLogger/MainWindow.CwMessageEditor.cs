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
    // The windows where CW messages and macros are written and named.
    public partial class MainWindow
    {
        // The Msg buttons' editor: the shared one below, and then the one thing only they need done
        // afterwards - their own face redrawn.
        private void ShowCwMessageEditDialog(int messageNumber)
        {
            // BUTTON 1 IS THE CQ, AND IT HOLDS TWO TEXTS - the call itself and the question that goes
            // out instead of it on a frequency this program has not called on. So it gets the same
            // editor the keyer's first button gets, with both boxes on it; the other three hold one
            // text and get the plain one.
            var name = new CwKeyboardWindow.ButtonName
            {
                Label = MsgButtonLabel(messageNumber, isCw: true),
                BoxWidth = GetMessageButton(messageNumber) != null ? GetMessageButton(messageNumber).ActualWidth : 0,

                // The keycap's own writing - see the label TextBlock in the XAML. Eleven point in the
                // system font, which holds half again as many letters as the editor's sixteen would.
                FaceFontSize = 11,
                FaceFontFamily = null,
                FaceBold = true,
                FaceRoom = MsgKeyFaceRoom(messageNumber),
                OffersMacroEditor = true
            };

            bool answerSet = CwKeyboardWindow.MsgAnswerSetOn;
            string updated = messageNumber == 1 && !answerSet
                           ? EditCqMessageText(name)
                           : ShowCwTextEditDialog("Edit CW Text " + messageNumber + " (F" + (messageNumber + 4) + ")"
                                                  + (answerSet ? " - Answer set" : " - CQ set"),
                                                  GetCwMessageText(messageNumber), name);
            if (updated == null)
            {
                if (name.WantsMacroEditor) OpenCwMacroEditor();
                return;
            }

            SaveMsgButtonLabel(messageNumber, name.Label, isCw: true);
            SetCwMessageText(messageNumber, updated);
            UpdateMessageButtonLabel(GetMessageButton(messageNumber), messageNumber, isCw: true);

            // The keyer shows these same four along its bottom row. Edited here, redrawn there.
        }

        // THE CW MACROS WINDOW, OPENED FROM HERE rather than from the keyer - the same window, wired
        // the same way the keyer wires it (the CQ set through these two; the Answer set and the
        // keyer's twelve it reads and writes itself). An open keyer redraws its own faces after.
        private void OpenCwMacroEditor()
        {
            OpenCwMacroEditor(null, -1);
        }

        private void OpenCwMacroEditor(CwMacroEditorWindow.Spot? spot, int index)
        {
            var editor = new CwMacroEditorWindow(this,
                n => GetCwMessageTextIn(false, n),
                (n, text) =>
                {
                    SetCwMessageTextIn(false, n, text);
                    UpdateMessageButtonLabels();
                });
            if (spot.HasValue) editor.ShowSpot(spot.Value, index);
            if (editor.ShowDialog() != true) return;

            UpdateMessageButtonLabels();
            if (cwKeyboard != null) cwKeyboard.ReloadButtonTexts();
        }

        // VOICE MODE'S RIGHT-CLICK. There is no macro text to open here - what a voice button sends is
        // a fixed command to the radio's own memory, not anything typed in this program - so this asks
        // for only the one thing that IS his to set from this side: the name. CW AND VOICE EACH KEEP
        // THEIR OWN NAME (VoiceMsgLabelsSetting vs. CwKeyboardWindow.MsgLabelsSetting) - one keycap can
        // mean two different things depending on the mode the radio is in, same as its text already did,
        // so naming it here must not rename what CW mode shows for the same physical key.
        private void ShowMsgButtonRenameDialog(int messageNumber)
        {
            var name = new CwKeyboardWindow.ButtonName
            {
                Label = MsgButtonLabel(messageNumber, isCw: false),
                BoxWidth = GetMessageButton(messageNumber) != null ? GetMessageButton(messageNumber).ActualWidth : 0,

                // Same face the keycap itself wears - see ShowCwMessageEditDialog above.
                FaceFontSize = 11,
                FaceFontFamily = null,
                FaceBold = true,
                FaceRoom = MsgKeyFaceRoom(messageNumber)
            };

            Border face = KeycapNameBox(name, out TextBox nameBox);

            string key = "F" + (messageNumber + 4);
            var dialog = new Window
            {
                Title = "Name Msg " + messageNumber + " (" + key + ")"
                        + (AudioMessages.UsePc ? " - PC files" : " - radio memory"),
                Width = 340,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Owner = this,
                Icon = Icon
            };

            var panel = new StackPanel { Margin = new Thickness(14) };
            panel.Children.Add(CwEditHeading("Button name"));
            panel.Children.Add(face);
            panel.Children.Add(CwEditHint("What this button is called. Leave it empty and the button "
                                         + "shows the key that presses it (" + key + ")."));

            Button btnSave = new Button
            {
                Content = "Save", FontSize = 16, Width = 90, Height = 32,
                Margin = new Thickness(0, 14, 10, 0), IsDefault = true
            };
            Button btnCancel = new Button
            {
                Content = "Cancel", FontSize = 16, Width = 90, Height = 32,
                Margin = new Thickness(0, 14, 0, 0), IsCancel = true
            };
            var buttonRow = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center
            };
            buttonRow.Children.Add(btnSave);
            buttonRow.Children.Add(btnCancel);
            panel.Children.Add(buttonRow);

            dialog.Content = panel;

            btnSave.Click += (s, e) => { dialog.DialogResult = true; };
            btnCancel.Click += (s, e) => { dialog.DialogResult = false; };

            nameBox.SelectAll();
            nameBox.Focus();

            if (dialog.ShowDialog() != true) return;

            SaveMsgButtonLabel(messageNumber, (nameBox.Text ?? string.Empty).Trim(), isCw: false);
            UpdateMessageButtonLabel(GetMessageButton(messageNumber), messageNumber, isCw: false);
        }

        // ONE EDITOR FOR EVERY STORED CW TEXT - the four Msg buttons here and the eight in the keyer.
        // It hands back the new text, or null when the operator cancelled; what to do with the text
        // afterwards is the caller's business, and that is the only part that differed between them.
        // THE ONE LIST OF WHAT MAY GO IN A MACRO, kept where both editors can reach it. It used to be a
        // const inside the single-text dialog, so the table in the Macros Editor - written later - had
        // no rule at all and would take Hebrew, curly quotes, anything: stored happily, then dropped
        // character by character on the way to the radio, leaving the keyer to say "nothing to send"
        // about a button with text plainly written on it.
        internal static class CwMacroText
        {
            // The keyable characters, plus the macro marks. * and ! are never keyed - they are replaced
            // by a callsign before anything reaches the radio - but they have to be typeable.
            // : since 2026-12-01, for {MACROSET:name}. It is never keyed - the mark is taken out before sending.
            internal const string Allowed = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789 .,?/@=+-*!#${}:[]^<>";

            internal static bool Accepts(string text)
            {
                if (string.IsNullOrEmpty(text)) return true;

                foreach (char c in text.ToUpperInvariant())
                    if (Allowed.IndexOf(c) < 0) return false;

                return true;
            }

            internal static string Clean(string text)
            {
                if (string.IsNullOrEmpty(text)) return string.Empty;

                var kept = new StringBuilder(text.Length);
                foreach (char c in text.ToUpperInvariant())
                    if (Allowed.IndexOf(c) >= 0) kept.Append(c);

                return kept.ToString();
            }

            // Typing and pasting held to the same rule - a paste is CLEANED rather than refused, so what
            // can be keyed goes in and the rest is left behind.
            internal static void Guard(TextBox box)
            {
                if (box == null) return;
                CwSpeedPairs.Attach(box);

                box.PreviewTextInput += (s, e) =>
                {
                    if (Accepts(e.Text)) return;

                    e.Handled = true;
                    BeepRefusedKey();
                };

                DataObject.AddPastingHandler(box, (s, e) =>
                {
                    string pasted = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                                  ? e.DataObject.GetData(DataFormats.UnicodeText) as string
                                  : null;

                    if (pasted == null) { e.CancelCommand(); return; }

                    string clean = Clean(pasted);
                    if (clean.Length == pasted.Length) return;

                    e.CancelCommand();
                    BeepRefusedKey();

                    var target = s as TextBox;
                    if (target == null || clean.Length == 0) return;

                    int at = target.SelectionStart;
                    target.Text = target.Text.Remove(at, target.SelectionLength).Insert(at, clean);
                    target.SelectionStart = at + clean.Length;
                    target.SelectionLength = 0;
                });
            }
        }

        // A macro box like the window's own, for the two sets the operator did not come in for. Held
        // to what a keyer can send, exactly as the main one is.
        private static TextBox CwMacroBox(string text)
        {
            var box = new TextBox
            {
                Text = text ?? string.Empty,
                FontSize = 16,
                Height = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(4, 0, 4, 0),
                CharacterCasing = CharacterCasing.Upper,
                MaxLength = 120
            };
            CwMacroText.Guard(box);

            return box;
        }

        // One line of the three: a heading over each half, the name box on the left and the macro on
        // the right. The S&P line has no name of its own - it wears the contest name above it - so the
        // left half is simply left empty rather than repeated.
        private static void CwEditRow(Grid rows, int row, string nameHeading, string textHeading,
                                      UIElement nameFace, TextBox textBox)
        {
            if (!string.IsNullOrEmpty(nameHeading))
            {
                var head = CwEditHeading(nameHeading);
                Grid.SetRow(head, row);
                Grid.SetColumn(head, 0);
                rows.Children.Add(head);
            }

            var textHead = CwEditHeading(textHeading);
            Grid.SetRow(textHead, row);
            Grid.SetColumn(textHead, 2);
            rows.Children.Add(textHead);

            if (nameFace != null)
            {
                Grid.SetRow(nameFace, row + 1);
                Grid.SetColumn(nameFace, 0);
                rows.Children.Add(nameFace);
            }

            textBox.Margin = new Thickness(0, 0, 0, 10);
            Grid.SetRow(textBox, row + 1);
            Grid.SetColumn(textBox, 2);
            rows.Children.Add(textBox);
        }

        // A BOX THAT LOOKS LIKE THE KEYCAP IT NAMES, and stops the typing where the keycap's own face
        // runs out. Built twice now - once for the button's ordinary name, once for the name it wears
        // while it is asking QRL? - so it is built in one place.
        // What one of the four Msg keys has to write its name in: its width, less its 1 + 1 border and
        // the 4 + 4 margin round the writing (MsgButton*Style). 38 at the 48 they are now.
        private double MsgKeyFaceRoom(int messageNumber)
        {
            var button = GetMessageButton(messageNumber);
            double width = button != null && button.ActualWidth > 0 ? button.ActualWidth : 48;
            return width - 10;
        }

        private Border KeycapNameBox(CwKeyboardWindow.ButtonName name, out TextBox box)
        {
            double boxWidth = name.BoxWidth > 0 ? name.BoxWidth : 60;
            if (boxWidth < 44) boxWidth = 44;

            double faceSize = name.FaceFontSize > 0 ? name.FaceFontSize : 16;
            var faceFamily = string.IsNullOrEmpty(name.FaceFontFamily)
                           ? SystemFonts.MessageFontFamily
                           : new System.Windows.Media.FontFamily(name.FaceFontFamily);

            double faceRoom = name.FaceRoom > 0 ? name.FaceRoom : boxWidth - 8;
            if (faceRoom < 20) faceRoom = 20;
            bool faceBold = name.FaceBold;

            var idBox = new TextBox
            {
                Text = name.Label ?? string.Empty,
                FontSize = 16,
                Height = 28,
                Width = Math.Max(boxWidth, faceRoom * (16.0 / faceSize) + 14),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(4, 0, 4, 0),
                MaxLength = 24,
                Background = System.Windows.Media.Brushes.Transparent,
                Foreground = System.Windows.Media.Brushes.Black,
                BorderThickness = new Thickness(0),
                CaretBrush = System.Windows.Media.Brushes.Black,
                ToolTip = "What this button is called. The typing stops where the button's own face "
                        + "runs out." + Environment.NewLine + Environment.NewLine
                        + "Leave it empty and the button shows the key that presses it."
            };

            string lastThatFits = idBox.Text;
            bool restoring = false;

            idBox.TextChanged += (s2, e2) =>
            {
                if (restoring) return;

                if (MeasuredWidth(idBox.Text ?? string.Empty, faceFamily, faceSize, faceBold) <= faceRoom)
                {
                    lastThatFits = idBox.Text;
                    return;
                }

                restoring = true;
                int caret = idBox.CaretIndex;
                idBox.Text = lastThatFits;
                idBox.CaretIndex = Math.Min(Math.Max(0, caret - 1), idBox.Text.Length);
                restoring = false;
                BeepRefusedKey();
            };

            box = idBox;

            return new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0x7F, 0xFE, 0xFF)),
                BorderBrush = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0x00, 0x9A, 0x9C)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(2, 0, 2, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                Child = idBox
            };
        }

        // How wide a word really is in a given font, asked of WPF rather than guessed at from a
        // character count. Bold is not asked for: the keycaps are not bold, and a measurement taken in
        // a heavier face would refuse names that fit.
        private double MeasuredWidth(string word, System.Windows.Media.FontFamily family, double size, bool bold = false)
        {
            if (string.IsNullOrEmpty(word)) return 0;

            try
            {
                var typeface = new System.Windows.Media.Typeface(
                    family ?? SystemFonts.MessageFontFamily, FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal,
                    FontStretches.Normal);

                return new System.Windows.Media.FormattedText(
                    word, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size,
                    System.Windows.Media.Brushes.Black,
                    System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip).Width;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        private static TextBlock CwEditHeading(string text)
        {
            var block = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 4)
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            return block;
        }

        private static TextBlock CwEditHint(string text)
        {
            var block = new TextBlock
            {
                Text = text ?? string.Empty,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0)
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");

            return block;
        }

        internal string ShowCwTextEditDialog(string title, string currentText,
                                             CwKeyboardWindow.ButtonName name = null, bool rtty = false)
        {
            string ignored;
            return ShowCwTextEditDialog(title, currentText, null, null, null, null, null, out ignored, name, null, null, rtty);
        }

        // ONE EDITOR, WITH ROOM FOR A SECOND TEXT. The CQ button holds two - the call, and the question
        // it asks instead on a frequency it has not called on - and they are edited together or the
        // operator only ever meets half his own button. Everything else about the window is unchanged:
        // the same typing rules, the same preview of what would go on air, and the same list of macro
        // marks underneath, which is the reason to extend this window rather than build another.
        //
        // The extra box is ABOVE the main one, in the order the button uses them.
        internal string ShowCwTextEditDialog(string title, string currentText,
                                             string mainHeading,
                                             string extraHeading, string extraHint, string extraText,
                                             string mainHint,
                                             out string extraResult,
                                             CwKeyboardWindow.ButtonName name = null,
                                             CwKeyboardWindow.ButtonName askingName = null,
                                             CwKeyboardWindow.KeyerKeyEdit keys = null,
                                             bool rtty = false)
        {
            extraResult = extraText;
            Window dialog = new Window
            {
                Title = title,

                // Wider and taller than it was: there is a line under the box showing what the text
                // would actually key - a callsign or an exchange in place of a macro needs more room
                // than the macro did - and under that, the list of the marks themselves.
                //
                // THE LIST BELONGS HERE, in the window where a message is written. It was in the
                // keyer's help, three clicks away behind the gear, which is no use to a man in the
                // middle of writing a message and wondering how to put his callsign in it.
                Width = 560,

                // THE HEIGHT IS THE CONTENT'S, not a number typed here. What is under the box grew
                // twice in a week - a preview line, then the list of marks - and each time the fixed
                // height had to be guessed at again, with the Save button falling off the bottom when
                // the guess was low. Let it measure itself and it cannot be got wrong.
                SizeToContent = SizeToContent.Height,

                // WIDER BY HAND FOR A LONG MACRO (his request, 2026-11-23): the box grows with the
                // window, and the width is remembered. Never narrower than it opens.
                ResizeMode = ResizeMode.CanResize,
                MinWidth = 560,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Owner = this,
                Icon = Icon
            };
            WindowBounds.Attach(dialog, "CwTextEdit");

            TextBox nameBox = null;
            TextBox askingNameBox = null;
            TextBox contestBox = null;
            TextBox[] keyBoxes = null;

            // WHICH BOX THE "Sends:" LINE IS ABOUT. With three macros in the window it has to be the
            // one the caret is in, or it describes a text he is not looking at - which is what an
            // operator saw: he typed in the Run box and the line under it went on showing the General
            // one. Declared here because the boxes are built before the line that reads them.
            TextBox previewFrom = null;
            Action refreshPreview = null;

            Grid grid = new Grid { Margin = new Thickness(10) };
            // TWO ROWS, one under the other: what is typed, and what that would put on air. The
            // buttons move down to make room - the second row belongs against the first, not below
            // the Save button where it would read as an afterthought.
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // what you type
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // what it sends
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(12) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // the marks
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(14) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // buttons
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBox tb = new TextBox
            {
                Text = currentText,
                FontSize = 16,
                Height = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(4, 0, 4, 0),
                CharacterCasing = CharacterCasing.Upper,
                MaxLength = 120
            };

            // The one list of what may be typed OR pasted here, so the two can never drift.
            // ] and [ are Morse signs (SK and AS): an RTTY text cannot hold them.
            string validChars = rtty ? CwMacroText.Allowed.Replace("[", "").Replace("]", "").Replace("^", "").Replace("<", "").Replace(">", "") : CwMacroText.Allowed;

            // Add validation for CW-valid characters only
            tb.PreviewTextInput += (s, e) =>
            {
                // Valid CW characters: A-Z, 0-9, space, . , ? / @ = + -
                // Compare case-insensitively so lowercase typing (Caps Lock off) is accepted;
                // CharacterCasing.Upper still displays the letters as capitals.
                // The keyable characters, plus the two macro marks. * and ! are never keyed - they
                // are replaced by a callsign before anything reaches the radio - but they have to be
                // typeable here or the messages that use them could not be written.
                if (!validChars.Contains(e.Text.ToUpperInvariant()))
                {
                    e.Handled = true;  // Block invalid character
                }
            };

            if (!rtty) CwSpeedPairs.Attach(tb);       // > and < come in pairs

            // AND THE SAME RULE FOR PASTE, which the handler above never sees: PreviewTextInput fires
            // for typing and for nothing else, so Ctrl+V walked straight past it. A message pasted from
            // a web page or a mail - Hebrew, curly quotes, a bullet - was stored happily and then had
            // every character of it dropped on the way to the radio, leaving the keyer to say "nothing
            // to send" about a button with text plainly written on it.
            //
            // The paste is not refused, it is CLEANED: what can be keyed goes in and the rest is left
            // out, which is what the operator meant by pasting it.
            DataObject.AddPastingHandler(tb, (s2, e2) =>
            {
                try
                {
                    string pasted = e2.DataObject.GetDataPresent(DataFormats.UnicodeText)
                                  ? e2.DataObject.GetData(DataFormats.UnicodeText) as string
                                  : null;
                    if (pasted == null) { e2.CancelCommand(); return; }

                    var clean = new StringBuilder(pasted.Length);
                    foreach (char c in pasted.ToUpperInvariant())
                        if (validChars.IndexOf(c) >= 0) clean.Append(c);

                    if (clean.Length == pasted.Length) return;   // nothing to strip

                    var wrapped = new DataObject();
                    wrapped.SetData(DataFormats.UnicodeText, clean.ToString());
                    e2.DataObject = wrapped;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); e2.CancelCommand(); }
            });

            // -- THE NAME AND THE TEXT, SIDE BY SIDE ---------------------------------------------
            //
            // A button has two halves and they were written in two different windows: the text here,
            // on a right-click, and the name behind the gear in the macro editor. So a man who wanted
            // to call a button MYCALL had to be told where the other half lived.
            //
            // THE NAME BOX IS THE WIDTH OF THE BUTTON HE PRESSED. The keyer's twelve are wider than
            // the four on the main window, and a box of one fixed size would say nothing about how
            // much of a name will actually fit on the keycap he is naming.
            //
            // EMPTY IS A REAL ANSWER, and the buttons already know what to do with it: the keyer's
            // twelve fall back to the key that presses them, and the four on the main window show
            // their key while it is theirs and nothing while the keyer has taken it.
            // WHAT WOULD GO ON AIR IS THE POINT OF THIS WINDOW, so it is not written in the grey kept
            // for notes: bold blue in a white box of its own, under the macro it is about and the same
            // width as it, so the eye reads the two as one thing. "Sends:" stands outside the box,
            // because that word is not part of the message.
            var preview = new TextBlock
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                Foreground = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0x15, 0x65, 0xC0)),
                MinHeight = 20
            };

            var previewBox = new Border
            {
                Background = System.Windows.Media.Brushes.White,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 2, 4, 2),
                Child = preview
            };
            previewBox.SetResourceReference(Border.BorderBrushProperty, "MutedTextBrush");

            var previewLabel = CwEditHint("Sends:");

            if (name == null)
            {
                Grid.SetRow(tb, 0);
                Grid.SetColumnSpan(tb, 3);
                grid.Children.Add(tb);
            }
            else if (keys != null)
            {
                // -- ONE KEY, ALL THREE OF ITS SETS ---------------------------------------------
                //
                // A right-click used to open the set that happened to be showing and nothing else, so
                // a man who wanted the same words on his everyday key and his Run key had to switch
                // the bar, right-click again, and remember what he had written. The key's whole row
                // is here now: General, Run and S&P, one under the other, with the set he came in
                // from at the top and already selected.
                //
                // THE BOX HE CAME IN FOR IS THE ONE THE WINDOW ALREADY HAD - tb - so the preview line
                // under it, the typing rule and the paste rule are the ones this window has always
                // used. The other two are its equals, built here.
                var rows = new Grid();
                rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
                rows.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

                for (int r = 0; r < 7; r++) rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                TextBox contestNameBox;
                var genFace = KeycapNameBox(keys.GenName, out nameBox);
                var contestFace = KeycapNameBox(keys.ContestName, out contestNameBox);

                // Which box holds which set, and which of them is the one he right-clicked.
                TextBox genBox = keys.Showing == CwKeyboardWindow.Bank.Off ? tb : CwMacroBox(keys.GenText);
                TextBox runBox = keys.Showing == CwKeyboardWindow.Bank.Run ? tb : CwMacroBox(keys.RunText);
                TextBox spBox  = keys.Showing == CwKeyboardWindow.Bank.Sp  ? tb : CwMacroBox(keys.SpText);

                CwEditRow(rows, 0, "Button ID (Gen)", "General macro", genFace, genBox);
                CwEditRow(rows, 2, "Button ID (Run / S&P)", "Run macro", contestFace, runBox);
                CwEditRow(rows, 4, null, "S&P macro", null, spBox);

                // Hard against the box it belongs to. Left where the name boxes start it stood a
                // column's width away and read as a heading for nothing in particular.
                Grid.SetRow(previewLabel, 6);
                Grid.SetColumn(previewLabel, 0);
                Grid.SetColumnSpan(previewLabel, 2);
                previewLabel.HorizontalAlignment = HorizontalAlignment.Right;
                previewLabel.VerticalAlignment = VerticalAlignment.Center;
                previewLabel.Margin = new Thickness(0, 0, 8, 0);
                rows.Children.Add(previewLabel);

                Grid.SetRow(previewBox, 6);
                Grid.SetColumn(previewBox, 2);
                rows.Children.Add(previewBox);

                Grid.SetRow(rows, 0);
                Grid.SetColumnSpan(rows, 3);
                grid.Children.Add(rows);

                keyBoxes = new[] { genBox, runBox, spBox };
                contestBox = contestNameBox;

                foreach (TextBox box in keyBoxes)
                {
                    TextBox mine = box;
                    mine.GotFocus += (s2, e2) => { previewFrom = mine; if (refreshPreview != null) refreshPreview(); };
                    mine.TextChanged += (s2, e2) => { previewFrom = mine; if (refreshPreview != null) refreshPreview(); };
                }
            }
            else
            {
                // ONE BUILDER FOR BOTH NAME BOXES - this one and the one over the QRL? question -
                // so the keycap look, the width, and the rule that stops the typing where the
                // button's own face runs out cannot drift apart between them. See KeycapNameBox.
                var idFace = KeycapNameBox(name, out nameBox);

                var pair = new Grid();
                pair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                // A HAND'S WIDTH BETWEEN THEM. The two boxes were a hair apart and read as one long
                // box in two pieces; the macro box has more room than its text ever fills, so the gap
                // is taken from there and costs nothing.
                pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                pair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var idHead = CwEditHeading("Button ID");
                Grid.SetRow(idHead, 0);
                Grid.SetColumn(idHead, 0);
                pair.Children.Add(idHead);

                // The CQ button names its own text ("Calls CQ"); everything else is simply the macro.
                var textHead = CwEditHeading(string.IsNullOrEmpty(mainHeading) ? "The Macro text" : mainHeading);
                Grid.SetRow(textHead, 0);
                Grid.SetColumn(textHead, 2);
                pair.Children.Add(textHead);

                Grid.SetRow(idFace, 1);
                Grid.SetColumn(idFace, 0);
                pair.Children.Add(idFace);

                Grid.SetRow(tb, 1);
                Grid.SetColumn(tb, 2);
                pair.Children.Add(tb);

                Grid.SetRow(pair, 0);
                Grid.SetColumnSpan(pair, 3);
                grid.Children.Add(pair);

            }

            // THE PAIR SITS IN THE MIDDLE, Save on the left, the way the rest of the program's windows
            // put them. They were pinned to the two outside corners of the window, which on a box this
            // wide left them a hand's width apart with nothing between them.
            Button btnSave = new Button
            {
                Content = "Save",
                FontSize = 16,
                Width = 90,
                Height = 32,
                Margin = new Thickness(0, 0, 10, 0),
                IsDefault = true
            };

            Button btnCancel = new Button
            {
                Content = "Cancel",
                FontSize = 16,
                Width = 90,
                Height = 32,
                IsCancel = true
            };

            var buttonRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            buttonRow.Children.Add(btnSave);
            buttonRow.Children.Add(btnCancel);

            // THE MAIN WINDOW'S FOUR ALSO GET A WAY TO ALL THE MACROS - on the left, so Save and
            // Cancel stay where they always are. Pressing it closes this one unsaved.
            var buttonLine = new Grid();
            buttonLine.Children.Add(buttonRow);
            if (name != null && name.OffersMacroEditor)
            {
                // The keyer's own button - same words, size and blue.
                var btnMacros = CwKeyboardWindow.NewMacroEditorButton();
                btnMacros.HorizontalAlignment = HorizontalAlignment.Left;
                btnMacros.ToolTip = "Close this and open all CW macros in one window.";
                btnMacros.Click += (s, e) => { name.WantsMacroEditor = true; dialog.DialogResult = false; };
                buttonLine.Children.Add(btnMacros);
            }

            Grid.SetRow(buttonLine, 6);
            Grid.SetColumn(buttonLine, 0);
            Grid.SetColumnSpan(buttonLine, 3);
            grid.Children.Add(buttonLine);

            // WHAT WOULD GO ON AIR, worked out again on every keystroke. A macro is only ever as good
            // as what is behind it, and until now the only way to find out was to press the button.
            // Where it goes: with three macros in the window it is a row of its own under them, in the
            // macro column so it lines up with the boxes it describes. With one, it sits under that one.
            if (keys == null)
            {
                Grid.SetRow(previewBox, 2);
                Grid.SetColumnSpan(previewBox, 3);
                grid.Children.Add(previewBox);
            }

            refreshPreview = () =>
            {
                // NO REFUSAL HERE. A message is written long before it is sent, with the entry form
                // empty and no contest running - that is the normal case, not a fault. Saying
                // "cannot send" over a text being composed reads as though something is wrong with
                // it. What is missing is named in its place instead, so the operator sees where the
                // callsign will go. The refusal still stands at the moment of sending.
                TextBox source = previewFrom ?? tb;

                preview.Text = ExpandCwMacrosForPreview(source.Text ?? string.Empty, rtty);
            };

            tb.TextChanged += (s, e) => refreshPreview();
            refreshPreview();

            // CLICK A MACRO TO PUT IT IN (his request, 2026-11-23: "I do not want to type"). It goes
            // into the macro box last used, at its cursor, over anything selected there.
            tb.GotFocus += (s, e) => { previewFrom = tb; refreshPreview(); };
            var marks = BuildCwMacroLegend(token => InsertCwMacroToken(previewFrom ?? tb, token), null, !rtty);
            Grid.SetRow(marks, 4);
            Grid.SetColumnSpan(marks, 3);
            grid.Children.Add(marks);

            // Nothing extra asked for: the window is exactly what it always was.
            TextBox extraBox = null;

            if (string.IsNullOrEmpty(extraHeading))
            {
                dialog.Content = grid;
            }
            else
            {
                // A QUESTION, NOT A MESSAGE. QRL? is four characters and a bare ? is one; a box the width
                // of the window invited something neither of them is. Ten characters is as much as any
                // form of the question takes, and the box is only as wide as that.
                extraBox = new TextBox
                {
                    Text = extraText ?? string.Empty,
                    FontSize = 16,
                    Height = 28,
                    Width = 120,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 0, 4, 0),
                    CharacterCasing = CharacterCasing.Upper,
                    MaxLength = 10
                };

                var above = new StackPanel { Margin = new Thickness(10, 10, 10, 0) };

                // THE QUESTION HAS A NAME TOO. A button that says CQ and sends QRL? is telling the
                // operator something untrue at the one moment it matters, so the question may carry
                // its own name for the keycap to wear while the next press would ask. Laid out like
                // the pair above it: the name on the left, the words on the right, each under its own
                // heading.
                if (askingName == null)
                {
                    above.Children.Add(CwEditHeading(extraHeading));
                    above.Children.Add(extraBox);
                }
                else
                {
                    var askBox = KeycapNameBox(askingName, out askingNameBox);

                    var askPair = new Grid();
                    askPair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    askPair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
                    askPair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    askPair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    askPair.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                    var askHead = CwEditHeading("Button ID while asking");
                    Grid.SetRow(askHead, 0);
                    Grid.SetColumn(askHead, 0);
                    askPair.Children.Add(askHead);

                    var wordsHead = CwEditHeading(extraHeading);
                    Grid.SetRow(wordsHead, 0);
                    Grid.SetColumn(wordsHead, 2);
                    askPair.Children.Add(wordsHead);

                    Grid.SetRow(askBox, 1);
                    Grid.SetColumn(askBox, 0);
                    askPair.Children.Add(askBox);

                    Grid.SetRow(extraBox, 1);
                    Grid.SetColumn(extraBox, 2);
                    extraBox.HorizontalAlignment = HorizontalAlignment.Left;
                    askPair.Children.Add(extraBox);

                    above.Children.Add(askPair);
                }

                if (!string.IsNullOrEmpty(extraHint)) above.Children.Add(CwEditHint(extraHint));

                // With a name box in the window the macro's own heading already stands over it, so
                // only the line explaining it is left to print here.
                var mainTitle = new StackPanel { Margin = new Thickness(10, 18, 10, 0) };
                if (name == null) mainTitle.Children.Add(CwEditHeading(mainHeading));
                if (!string.IsNullOrEmpty(mainHint)) mainTitle.Children.Add(CwEditHint(mainHint));

                var both = new StackPanel();
                both.Children.Add(above);
                both.Children.Add(mainTitle);
                both.Children.Add(grid);

                dialog.Content = both;
            }

            btnSave.Click += (s, e) =>
            {
                // A sign this radio cannot send: said as he saves it, and saved all the same.
                if (!rtty)
                {
                    string rig = CwRigOverCat();
                    var found = new List<MacroSignCheck.Found>();
                    var boxes = new List<TextBox> { tb };
                    if (extraBox != null) boxes.Add(extraBox);
                    if (keyBoxes != null) foreach (var b in keyBoxes) if (b != null && !boxes.Contains(b)) boxes.Add(b);
                    foreach (var b in boxes)
                    {
                        string sign = MacroSignCheck.SignIn(b.Text, rig);
                        if (sign != null) found.Add(new MacroSignCheck.Found { Where = b.Text.Trim(), Sign = sign });
                    }
                    // Not saved while {LOG} and its like stand between > and <.
                    var misplaced = boxes.Where(b => CwRadio.ActionBetweenSpeedMarks(b.Text) != null)
                                         .Select(b => new MacroSignCheck.Found { Where = b.Text.Trim(), Sign = CwRadio.ActionBetweenSpeedMarks(b.Text) }).ToList();
                    if (MacroSignCheck.TellMisplaced(misplaced, dialog)) return;

                    MacroSignCheck.Tell(found, rig, dialog);
                }
                dialog.DialogResult = true;
            };
            btnCancel.Click += (s, e) => { dialog.DialogResult = false; };

            tb.SelectAll();
            tb.Focus();

            if (dialog.ShowDialog() != true) return null;

            if (extraBox != null) extraResult = (extraBox.Text ?? string.Empty).Trim();
            if (nameBox != null && name != null) name.Label = (nameBox.Text ?? string.Empty).Trim();
            if (askingNameBox != null && askingName != null)
                askingName.Label = (askingNameBox.Text ?? string.Empty).Trim();

            if (keys != null && keyBoxes != null)
            {
                keys.GenText = (keyBoxes[0].Text ?? string.Empty).Trim();
                keys.RunText = (keyBoxes[1].Text ?? string.Empty).Trim();
                keys.SpText = (keyBoxes[2].Text ?? string.Empty).Trim();

                // The General Button ID box was only ever copied into `name`, never into the row that
                // SaveKeyRow writes, so clearing it changed nothing.
                if (keys.GenName != null && nameBox != null)
                    keys.GenName.Label = (nameBox.Text ?? string.Empty).Trim();

                if (keys.ContestName != null && contestBox != null)
                    keys.ContestName.Label = (contestBox.Text ?? string.Empty).Trim();
            }
            return tb.Text.Trim();
        }

        // WHAT MAY BE PUT IN A MESSAGE, listed where the message is written. Both spellings of each
        // are shown: the single character, and the long form for a man who writes his messages the
        // way N1MM writes them.
        internal static UIElement BuildCwMacroLegend(Action<string> insert = null, Func<IEnumerable<string>> setNames = null,
                                                     bool morseSigns = true)
        {
            var pairs = new[]
            {
                // # first (his request, 2026-12-01).
                new[] { "#  or  {EXCHANGE#}", "the serial number  (contest mode)" },
                new[] { "*  or  {MYCALL}", "your Station Callsign" },
                new[] { "!  or  {CALL}",   "the DX Callsign" },
                new[] { "$  or  {EXCH}",   "the rest of your sent exchange  (contest mode)" },
                new[] { "{ZONE}",          "your CQ zone" },
                new[] { "{SENTRST}",       "the RST you are sending" },
                new[] { "{SENTRSTCUT}",    "always sends 9 as N  (5NN)" },
                new[] { "{GRID}",          "your My Locator" },
                new[] { "{GRIDSQUARE}",    "his DX Locator" },
                new[] { "{NAME}",          "his Name" },
                new[] { "{LASTCALL}",      "the last callsign logged" },
                // The four joined signs, as N1MM writes them (his request, 2026-12-12). Not for RTTY.
                new[] { "+  or  {AR}",     "<AR>  end of message" },
                new[] { "=  or  {BT}",     "<BT>  a pause between parts" },
                new[] { "]  or  {SK}",     "<SK>  end of contact" },
                new[] { "[  or  {AS}",     "<AS>  please wait" },
                new[] { ">  or  <",        "1 WPM faster, or 1 WPM slower" },
                new[] { "^",               "joins letters: ^VE sends <VE>" },
                new[] { "{LOG}",           "logs the QSO, like pressing Add" },
                new[] { "{WIPE}",          "clears the form, like pressing Clear" },
                // His request, 2026-12-01: the folder macro explained with the others.
                new[] { "{MACROSET:name}",      "after sending, makes that macro set active" },
                // His request, 2026-12-04: starts a program on this computer (see MacroPrograms).
                new[] { "{RUN:name}",           "starts a program, with shortcuts like {CALL} filled in" }
            };

            if (!morseSigns) pairs = pairs.Where(p => "+=][^>".IndexOf(p[0][0]) < 0).ToArray();

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(insert != null ? 6 : 12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < pairs.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var mark = new TextBlock
                {
                    Text = pairs[i][0],
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                    Margin = new Thickness(0, 2, 0, 2)
                };
                UIElement markCell = mark;

                // The long form when there is one ("*  or  {MYCALL}" puts in {MYCALL}), else the mark.
                // DRAWN AS A SMALL BUTTON (his request, 2026-12-01): as plain text nobody guessed it could be
                // clicked. "*  or  " stays plain beside it. Same row height as before: the button's 1 margin +
                // 1 rim equal the text's 2 margin, so no window had to grow.
                // The short sign ("*", "!", "$", "#") is a button of its own too (his "???", 2026-12-01: a
                // plain * beside a boxed {MYCALL} looked as if only one of them worked) - every box clicks.
                if (insert != null)
                {
                    string shown = pairs[i][0];
                    int brace = shown.IndexOf('{');
                    if (shown[0] == '>') brace = shown.IndexOf('<');     // two keys here too: > and <
                    var font = mark.FontFamily;
                    Func<string, Border> makeKey = token =>
                    {
                        var key = new Border
                        {
                            Child = new TextBlock
                            {
                                Text = token,
                                FontSize = 16,
                                FontWeight = FontWeights.Bold,
                                FontFamily = font,
                                Foreground = Brushes.Black,
                                HorizontalAlignment = HorizontalAlignment.Center
                            },
                            Background = Brushes.White,
                            BorderBrush = new SolidColorBrush(Color.FromRgb(0x6F, 0x9F, 0xD8)),
                            BorderThickness = new Thickness(1),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(3, 0, 3, 0),
                            Margin = new Thickness(0, 1, 0, 1),
                            // A one-letter sign gets a square-ish key, not a sliver.
                            MinWidth = 24,
                            HorizontalAlignment = HorizontalAlignment.Left,
                            VerticalAlignment = VerticalAlignment.Top,
                            Cursor = System.Windows.Input.Cursors.Hand,
                            ToolTip = token.StartsWith("{MACROSET:", StringComparison.OrdinalIgnoreCase)
                                      ? "Click to pick a macro set from the list"
                                      : token.StartsWith("{RUN:", StringComparison.OrdinalIgnoreCase)
                                      ? "Click to pick a program, or add a new one"
                                      : "Click to put " + token + " in the macro"
                        };
                        var hover = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0x9E));
                        key.MouseEnter += (s, e) => key.Background = hover;
                        key.MouseLeave += (s, e) => key.Background = Brushes.White;
                        key.MouseLeftButtonUp += (s, e) =>
                        {
                            e.Handled = true;
                            if (token.StartsWith("{MACROSET:", StringComparison.OrdinalIgnoreCase))
                                ShowMacroSetChoice(key, setNames, insert);
                            else if (token.StartsWith("{RUN:", StringComparison.OrdinalIgnoreCase))
                                MacroPrograms.ShowChoice(key, insert);
                            else
                                insert(token);
                        };
                        return key;
                    };

                    if (brace > 0)
                    {
                        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
                        row.Children.Add(makeKey(shown.Substring(0, brace).Replace("or", "").Trim()));
                        row.Children.Add(new TextBlock
                        {
                            Text = " or ",
                            FontSize = 16,
                            FontWeight = FontWeights.Bold,
                            FontFamily = font,
                            VerticalAlignment = VerticalAlignment.Center
                        });
                        row.Children.Add(makeKey(shown.Substring(brace)));
                        markCell = row;
                    }
                    else markCell = makeKey(shown.Trim());
                }
                Grid.SetRow(markCell, i);
                Grid.SetColumn(markCell, 0);
                grid.Children.Add(markCell);

                var meaning = new TextBlock
                {
                    Text = pairs[i][1],
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 2)
                };
                Grid.SetRow(meaning, i);
                Grid.SetColumn(meaning, 2);
                grid.Children.Add(meaning);
            }

            return grid;
        }

        // {MACROSET:name} CLICKED: a drop-down of the macro sets there are (his request, 2026-12-01), so
        // the name is picked, never typed - a misspelt one would only be found when the key was pressed.
        private static void ShowMacroSetChoice(FrameworkElement under, Func<IEnumerable<string>> setNames, Action<string> insert)
        {
            var names = new List<string>();
            try
            {
                if (setNames != null) names.AddRange(setNames());
                else foreach (var f in MacroFolders.Load().Folders) names.Add(f.Name);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            var menu = new ContextMenu
            {
                PlacementTarget = under,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                FontSize = 16
            };
            foreach (string n in names)
            {
                if (string.IsNullOrWhiteSpace(n)) continue;
                string name = n.Trim();
                var item = new MenuItem { Header = name, FontSize = 16 };
                item.Click += (s, e) => insert("{MACROSET:" + name + "}");
                menu.Items.Add(item);
            }
            if (menu.Items.Count == 0) { System.Media.SystemSounds.Beep.Play(); return; }
            menu.IsOpen = true;
        }

        // Puts a macro mark into a macro box at its cursor (over any selection), with a space
        // either side where it would otherwise run into a word. Refused quietly past the box's
        // length limit, rather than cutting the macro in half.
        internal static void InsertCwMacroToken(TextBox box, string token)
        {
            if (box == null || string.IsNullOrEmpty(token)) return;
            // > and <: the same as typing it.
            if (token.Length == 1 && CwRadio.IsSpeedMark(token[0])) { box.Focus(); CwSpeedPairs.Type(box, token[0]); return; }

            string text = box.Text ?? string.Empty;
            int start = Math.Min(Math.Max(0, box.SelectionStart), text.Length);
            int length = Math.Min(box.SelectionLength, text.Length - start);
            string before = text.Substring(0, start);
            string after = text.Substring(start + length);

            string put = token;
            // No space just inside the speed marks: >>>{CALL}<<<.
            bool opened = CwSpeedPairs.Opens(text, start - 1), closes = CwSpeedPairs.Closes(text, start + length);
            if (before.Length > 0 && !before.EndsWith(" ") && !opened) put = " " + put;
            if (after.Length > 0 && !after.StartsWith(" ") && !closes) put = put + " ";

            string result = before + put + after;
            if (box.MaxLength > 0 && result.Length > box.MaxLength) { System.Media.SystemSounds.Beep.Play(); return; }

            box.Text = result;
            box.Focus();
            box.CaretIndex = before.Length + put.Length;
        }
    }

    // > AND < TYPED IN PAIRS (his request, 2026-12-13). Typing > writes >< with the cursor between; another > makes it
    // >>|<<, and so on; then he writes what goes out faster. < does the same for slower. So the closing ones cannot be
    // forgotten. Out of the pair with one press of the right arrow, or by typing the closing signs - the cursor steps
    // over the ones that are there. Backspace or Delete on one takes its partner too. Text that is selected is put
    // between the pair.
    internal static class CwSpeedPairs
    {
        // Each mark's partner, -1 for one that has none. An opening mark stands before its partner.
        private static int[] Partners(string text)
        {
            var partner = new int[text.Length];
            var open = new Stack<int>();
            for (int i = 0; i < text.Length; i++)
            {
                partner[i] = -1;
                if (!CwRadio.IsSpeedMark(text[i])) continue;
                if (open.Count > 0 && text[open.Peek()] != text[i]) { int o = open.Pop(); partner[o] = i; partner[i] = o; }
                else open.Push(i);
            }
            return partner;
        }

        internal static bool Opens(string text, int at)
        {
            if (at < 0 || at >= text.Length || !CwRadio.IsSpeedMark(text[at])) return false;
            int p = Partners(text)[at];
            return p < 0 || p > at;
        }

        internal static bool Closes(string text, int at)
        {
            return at >= 0 && at < text.Length && CwRadio.IsSpeedMark(text[at]) && !Opens(text, at);
        }

        // The text and cursor after typing this mark.
        internal static string Typed(string text, int start, int length, char mark, out int caret, out int selected)
        {
            char other = mark == '>' ? '<' : '>';
            selected = length;
            if (length > 0)
            {
                caret = start + 1;
                return text.Substring(0, start) + mark + text.Substring(start, length) + other + text.Substring(start + length);
            }

            caret = start + 1;
            if (start < text.Length && text[start] == mark && Closes(text, start)) return text;       // it is there: over it

            int[] partner = Partners(text);

            // Beside an opening one of its own kind: the pair grows, the other sign going to the far end.
            int beside = start > 0 && text[start - 1] == mark && Opens(text, start - 1) ? start - 1
                       : start < text.Length && text[start] == mark ? start : -1;
            if (beside >= 0)
            {
                int far = partner[beside];
                if (far >= 0) text = text.Insert(beside == start ? far + 1 : far, other.ToString());
                return text.Insert(start, mark.ToString());
            }

            // One that was left open before the cursor is closed by this one.
            for (int i = 0; i < start; i++)
                if (text[i] == other && partner[i] < 0) return text.Insert(start, mark.ToString());

            return text.Insert(start, mark.ToString() + other);
        }

        // The text and cursor after taking out the mark at this place, and its partner.
        internal static string Without(string text, int at, out int caret)
        {
            int p = Partners(text)[at];
            caret = at;
            if (p >= 0 && p < at) caret--;
            if (p < 0) return text.Remove(at, 1);
            return text.Remove(Math.Max(at, p), 1).Remove(Math.Min(at, p), 1);
        }

        // The right arrow: past all the closing marks at the cursor; the same place when there are none.
        internal static int PastClosing(string text, int caret)
        {
            while (Closes(text, caret)) caret++;
            return caret;
        }

        internal static void Type(TextBox box, char mark)
        {
            int caret, selected;
            string text = Typed(box.Text ?? string.Empty, box.SelectionStart, box.SelectionLength, mark, out caret, out selected);
            if (box.MaxLength > 0 && text.Length > box.MaxLength) { System.Media.SystemSounds.Beep.Play(); return; }
            Put(box, text, caret, selected);
        }

        // Only what changed is replaced, so Ctrl+Z takes back this one step.
        private static void Put(TextBox box, string text, int caret, int selected)
        {
            string old = box.Text ?? string.Empty;
            if (old != text)
            {
                int same = 0;
                while (same < old.Length && same < text.Length && old[same] == text[same]) same++;
                int tail = 0;
                while (tail < old.Length - same && tail < text.Length - same && old[old.Length - 1 - tail] == text[text.Length - 1 - tail]) tail++;
                box.Select(same, old.Length - same - tail);
                box.SelectedText = text.Substring(same, text.Length - same - tail);
            }
            box.Select(caret, selected);
        }

        internal static void Attach(TextBox box)
        {
            box.PreviewTextInput += (s, e) =>
            {
                if (e.Handled || e.Text == null || e.Text.Length != 1 || !CwRadio.IsSpeedMark(e.Text[0])) return;
                e.Handled = true;
                Type(box, e.Text[0]);
            };
            box.PreviewKeyDown += (s, e) =>
            {
                if (e.Handled || box.SelectionLength > 0 || System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.None) return;
                string text = box.Text ?? string.Empty;
                int caret = box.CaretIndex;
                if (e.Key == System.Windows.Input.Key.Right)
                {
                    int past = PastClosing(text, caret);
                    if (past == caret) return;
                    e.Handled = true;
                    box.CaretIndex = past;
                    return;
                }
                int at = e.Key == System.Windows.Input.Key.Back ? caret - 1 : e.Key == System.Windows.Input.Key.Delete ? caret : -1;
                if (at < 0 || at >= text.Length || !CwRadio.IsSpeedMark(text[at])) return;
                e.Handled = true;
                text = Without(text, at, out caret);
                Put(box, text, caret, 0);
            };
        }
    }
}
