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
    // The four message buttons (Msg1-4): their texts, names, colors and tips.
    public partial class MainWindow
    {
        private void MessageButton_Click(object sender, RoutedEventArgs e)
        {
            if (TakeClickAfterHold()) return;   // a long press, already repeating - see MainWindow.MsgRepeat

            if (sender is Button button && int.TryParse(button.Tag?.ToString(), out int messageNumber))
            {
                TriggerVoiceMessage(messageNumber);
            }
        }

        private void MessageButton_PreviewLeftDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            // With no radio to send to, the left-press is taken here so the button does not animate
            // as though something went out. Right-click - the CW text editor - uses a separate event
            // and still works.
            //
            // BUT IT IS NOT SWALLOWED IN SILENCE ANY MORE. Taking the press here stops Click, and
            // stopping Click stopped TriggerVoiceMessage, which is where the reason is said - so the
            // whole point of pressing the button went nowhere. The answer is given here instead.
            _msgHoldTookClick = false;
            if (_messageSendAvailable) { StartMsgHold(sender as Button); return; }
            if (!IsCwModeActive() && IsRttyModeActive()) return;   // RTTY says its own reasons when pressed

            e.Handled = true;
            Log.Warn(VoiceMsgTag + "Msg " + ((sender as Button)?.Tag ?? "?") + " clicked | " + VoiceMsgState());
            ExplainWhyMessageCannotBeSent();
        }

        // THE SET THE FOUR BUTTONS ARE ON NOW - CQ or Answer, see CwKeyboardWindow.MsgAnswerSetOn.
        private string GetCwMessageText(int messageNumber)
        {
            return GetCwMessageTextIn(CwKeyboardWindow.MsgAnswerSetOn, messageNumber);
        }

        private void SetCwMessageText(int messageNumber, string text)
        {
            SetCwMessageTextIn(CwKeyboardWindow.MsgAnswerSetOn, messageNumber, text);
        }

        private string GetCwMessageTextIn(bool answerSet, int messageNumber)
        {
            if (answerSet)
            {
                string[] texts = CwKeyboardWindow.LoadAnsMsgTexts();
                return messageNumber >= 1 && messageNumber <= 4 ? texts[messageNumber - 1] : string.Empty;
            }

            switch (messageNumber)
            {
                case 1: return Properties.Settings.Default.CwMsgText1 ?? string.Empty;
                case 2: return Properties.Settings.Default.CwMsgText2 ?? string.Empty;
                case 3: return Properties.Settings.Default.CwMsgText3 ?? string.Empty;
                case 4: return Properties.Settings.Default.CwMsgText4 ?? string.Empty;
                default: return string.Empty;
            }
        }

        private void SetCwMessageTextIn(bool answerSet, int messageNumber, string text)
        {
            if (answerSet)
            {
                if (messageNumber < 1 || messageNumber > 4) return;
                string[] texts = CwKeyboardWindow.LoadAnsMsgTexts();
                texts[messageNumber - 1] = text ?? string.Empty;
                CwKeyboardWindow.SaveAnsMsgTexts(texts);
                return;
            }

            switch (messageNumber)
            {
                case 1: Properties.Settings.Default.CwMsgText1 = text; break;
                case 2: Properties.Settings.Default.CwMsgText2 = text; break;
                case 3: Properties.Settings.Default.CwMsgText3 = text; break;
                case 4: Properties.Settings.Default.CwMsgText4 = text; break;
                default: Log.Warn("SetCwMessageText: unsupported message number " + messageNumber); return;
            }

            try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The name the operator has given one of the four, and the way to change just that one. CW and
        // voice keep separate names now - see VoiceMsgLabelsSetting - so which file this reads and
        // writes depends on the mode the name was given (or is being given) in.
        private static string MsgButtonLabel(int messageNumber, bool isCw)
        {
            // SSB NAMES FOLLOW THE SOURCE (his request, 2026-11-26): one set while the keys play PC
            // files, another while they play the radio's memory - see AudioMessages.PcName.
            if (!isCw && AudioMessages.UsePc) return AudioMessages.PcName(messageNumber);

            string setting = isCw ? CwKeyboardWindow.MsgLabelsSettingFor(CwKeyboardWindow.MsgAnswerSetOn)
                                  : CwKeyboardWindow.VoiceMsgLabelsSetting;
            string[] labels = CwKeyboardWindow.ReadLabels(setting, 4);

            return messageNumber >= 1 && messageNumber <= labels.Length
                 ? (labels[messageNumber - 1] ?? string.Empty).Trim()
                 : string.Empty;
        }

        private static void SaveMsgButtonLabel(int messageNumber, string label, bool isCw)
        {
            if (messageNumber < 1 || messageNumber > 4) return;
            if (!isCw && AudioMessages.UsePc) { AudioMessages.SetPcName(messageNumber, label); return; }

            string setting = isCw ? CwKeyboardWindow.MsgLabelsSettingFor(CwKeyboardWindow.MsgAnswerSetOn)
                                  : CwKeyboardWindow.VoiceMsgLabelsSetting;
            string[] labels = CwKeyboardWindow.ReadLabels(setting, 4);
            labels[messageNumber - 1] = (label ?? string.Empty).Trim();
            CwKeyboardWindow.SaveLabels(setting, labels, 4);
        }

        private Button GetMessageButton(int messageNumber)
        {
            switch (messageNumber)
            {
                case 1: return Btn_Msg1;
                case 2: return Btn_Msg2;
                case 3: return Btn_Msg3;
                case 4: return Btn_Msg4;
                default: return null;
            }
        }

        private void UpdateMessageButtonLabels()
        {
            bool isCw = IsCwModeActive();
            bool isRtty = !isCw && IsRttyModeActive();
            UpdateMessageButtonLabel(Btn_Msg1, 1, isCw, isRtty);
            UpdateMessageButtonLabel(Btn_Msg2, 2, isCw, isRtty);
            UpdateMessageButtonLabel(Btn_Msg3, 3, isCw, isRtty);
            UpdateMessageButtonLabel(Btn_Msg4, 4, isCw, isRtty);
            PaintMsgSetToggle(isCw);
            PaintQsoAudioBar();
        }

        // -- CQ / ANS: WHICH SET THE FOUR SEND IN CW --------------------------------------------
        //
        // Two sets of four texts (CwKeyboardWindow.MsgAnswerSetOn): one for calling CQ, one for
        // answering somebody else's CQ. A two-halves pill on the top bar, like CAT / Manual: both
        // choices in sight, the chosen one filled and bold.
        private void PaintMsgSetToggle(bool isCw)
        {
            if (MsgSetToggle == null) return;

            MsgSetToggle.Visibility = isCw ? Visibility.Visible : Visibility.Collapsed;

            bool answer = CwKeyboardWindow.MsgAnswerSetOn;
            RB_MsgSetCq.IsChecked = !answer;
            RB_MsgSetAns.IsChecked = answer;
            RB_MsgSetCq.FontWeight = answer ? FontWeights.Normal : FontWeights.Bold;
            RB_MsgSetAns.FontWeight = answer ? FontWeights.Bold : FontWeights.Normal;
        }

        private void MsgSet_Click(object sender, RoutedEventArgs e)
        {
            bool answer = sender == RB_MsgSetAns;
            if (answer == CwKeyboardWindow.MsgAnswerSetOn) { PaintMsgSetToggle(IsCwModeActive()); return; }

            CwKeyboardWindow.MsgAnswerSetOn = answer;

            // Faces, names and colour all follow at once; the CQ button's red QRL? look goes too.
            UpdateMessageButtonLabels();
            PaintCqMessageButton();
        }

        // THREE STATES (RTTY joined voice and CW on 2026-10-22, his request): purple keycaps play the
        // radio's voice memories, cyan ones send CW text, yellow ones send RTTY text - see MainWindow.Rtty.
        private void UpdateMessageButtonLabel(Button button, int messageNumber, bool isCw, bool? isRttyGiven = null)
        {
            if (button == null) return;

            // A caller that does not say (the CQ painter, the keyer's rename) gets RTTY worked out here -
            // left to them, button 1 went back to the voice look in RTTY (his screenshot, 2026-10-22).
            bool isRtty = isRttyGiven ?? (!isCw && IsRttyModeActive());

            var panel = button.Content as StackPanel;
            if (panel == null || panel.Children.Count < 1) return;

            if (panel.Children[0] is TextBlock labelBlock)
            {
                // HIS OWN NAME FOR IT WHERE HE HAS GIVEN ONE, AND THE KEY WHERE HE HAS NOT.
                //
                // It used to fall back to "Txt 1" or "Msg1", which says which of the four it is and
                // nothing else - the number was already under it in the key line, so the button said
                // the same thing twice and neither line said what it holds. An unnamed button now
                // carries the key that presses it, and nothing at all while the CW keyer has taken
                // that key for its own macros: a button naming a key that would do something else is
                // worse than a blank one.
                string own = isRtty ? RttyMsgButtonLabel(messageNumber) : MsgButtonLabel(messageNumber, isCw);

                // THE CQ BUTTON HAS A SECOND NAME while the next press would ask QRL? rather than
                // call - see CwKeyboardWindow.QrlLabel. Only where he has given it one.
                if (!isRtty && messageNumber == 1 && ShouldAskQrlNow())
                {
                    string asking = CwKeyboardWindow.QrlLabel();
                    if (asking.Length > 0) own = asking;
                }

                string key = "F" + (messageNumber + 4);

                // "OURS" MEANS THE KEYER IS NOT USING THEM FOR CW. It takes F1-F12 for its own
                // macros only while it is in front of a radio in CW - and only while it holds the
                // focus at that. Now that it opens on any mode, an open keyer over an SSB radio
                // takes nothing: these four keys still play the radio's voice messages from here,
                // so the button goes on naming the key that presses it.
                bool keysAreOurs = cwKeyboard == null || !isCw;

                labelBlock.Text = own.Length > 0 ? own : (keysAreOurs ? key : string.Empty);
                labelBlock.Foreground = System.Windows.Media.Brushes.Black;

                // A KEY THAT SWITCHES MACRO SET gets an arrow before its name (his request, 2026-12-01);
                // its colour is put on in UpdateVoiceMessageButtonHighlight, which owns the background.
                // With no name of its own it shows the set's name, not the key.
                bool askingQrl = messageNumber == 1 && ShouldAskQrlNow();
                string switchesTo = isCw && !isRtty && !askingQrl ? MacroFolders.FolderIn(GetCwMessageText(messageNumber)) : null;
                if (switchesTo != null)
                    labelBlock.Text = MacroFolders.SwitchArrow + (own.Length > 0 ? own : switchesTo);

                // The key line under it carries the key only when the name above is the operator's
                // own; otherwise the name IS the key and printing it twice helps nobody.
                ShowMessageKeyName(button, own.Length > 0 && keysAreOurs ? key : string.Empty);
            }

            // SSB only: the small computer / SD-card picture at the bottom-right.
            ShowMessageSourceIcon(button, !isCw && !isRtty);

            // Swap the entire style so hover/press colours are also correct
            Style cwStyle  = (Style)FindResource("MsgButtonCwStyle");
            Style ssbStyle = (Style)FindResource("MsgButtonStyle");
            Style rttyStyle = (Style)FindResource("MsgButtonRttyStyle");
            button.Style = isRtty ? rttyStyle : isCw ? cwStyle : ssbStyle;
            if (isCw && !isRtty) UpdateVoiceMessageButtonHighlight(button, messageNumber);
            PaintMsgButtonWriting(button);
            ApplyMsgButtonTip(button, messageNumber);

            // GREYED OUT when it switches to a macro set this contest does not use (Contest Settings > Macros,
            // his request 2026-12-03); its tooltip still says why.
            string setTo = isCw && !isRtty ? MacroFolders.FolderIn(GetCwMessageText(messageNumber)) : null;
            button.IsEnabled = setTo == null || Contests.ContestMacroSets.IsAllowed(setTo);
            ToolTipService.SetShowOnDisabled(button, true);
        }

        // WHITE WRITING ON A DARK KEY (his request, 2026-12-03) - a dark colour he gave the macro - and the
        // usual black name and grey key line on every other face (voice, RTTY, the light highlights).
        private static readonly Brush MsgKeyLineBrush = MakeMsgKeyLineBrush();

        private static Brush MakeMsgKeyLineBrush()
        {
            var b = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44));
            b.Freeze();
            return b;
        }

        private static void PaintMsgButtonWriting(Button button)
        {
            var panel = button == null ? null : button.Content as StackPanel;
            if (panel == null || panel.Children.Count < 1) return;
            var local = button.ReadLocalValue(Control.BackgroundProperty) as Brush;
            bool dark = local != null && MacroColors.IsDark(local);

            if (panel.Children[0] is TextBlock name) name.Foreground = dark ? Brushes.White : Brushes.Black;
            TextBlock keyLine = panel.Children.Count > 1 ? panel.Children[1] as TextBlock : null;
            if (keyLine == null && panel.Children.Count > 1 && panel.Children[1] is Grid keyRow && keyRow.Children.Count > 0)
                keyLine = keyRow.Children[0] as TextBlock;
            if (keyLine != null) keyLine.Foreground = dark ? MacroColors.LightKeyLine : MsgKeyLineBrush;
        }

        // -- THE CQ BUTTON AND ITS QUESTION ------------------------------------------------------
        //
        // THE SAME RULE THE KEYER'S FIRST BUTTON WORKS BY, on the first of the four Msg buttons: a CQ
        // on top of a QSO already in progress is the rudest thing a man can do on a band, and it is
        // almost always an accident - he tunes away, comes back to something that looks empty, and
        // presses the button out of habit. So on a frequency this program has not called on, the first
        // press asks whether it is free; the second calls CQ.
        //
        // The rule itself, the question's own words and how long a quiet frequency stays his are all in
        // CwKeyboardWindow, and the mark - where and when the CQ last went out - is shared between the
        // two buttons: it is one CQ on one radio, wherever it was pressed from.
        private string EditCqMessageText(CwKeyboardWindow.ButtonName name)
        {
            string qrl = CwKeyboardWindow.QrlText();

            // The same keycap, named for the other thing it does - see CwKeyboardWindow.QrlLabel.
            var askingName = new CwKeyboardWindow.ButtonName
            {
                Label = CwKeyboardWindow.QrlLabel(),
                BoxWidth = name.BoxWidth,
                FaceFontSize = name.FaceFontSize,
                FaceFontFamily = name.FaceFontFamily
            };

            string extra;
            string result = ShowCwTextEditDialog(
                "Edit CW Text 1 (F5)", GetCwMessageText(1),
                "Calls CQ",
                "Asks whether the frequency is free",
                "Sent instead of the CQ when the radio has moved off the frequency it last called "
                + "on, or has sat on it too long without calling. Recommended: QRL?",
                qrl,
                "What the button sends once QRL was asked",
                out extra, name, askingName);

            if (result == null) return null;

            CwKeyboardWindow.SaveQrlLabel(askingName.Label);

            // The question is one setting for the whole program - the keyer's first button asks with
            // the same words - so it is saved whichever editor was used to change it.
            try
            {
                Properties.Settings.Default.CwKeyerQrlText = (extra ?? string.Empty).Trim();
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return result;
        }

        // Where the radio is listening, so the CQ button can tell a frequency it has already called on
        // from one it has only just arrived at.
        private double RxFrequencyHz()
        {
            try
            {
                if (!IsCatLive()) return 0;
                return RigRxHzNow();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // AND IT SAYS SO BEFORE IT IS PRESSED. The button turns red while the next press would ask
        // rather than call - the same red the keyer paints its own first button - so the operator is
        // never surprised by a question going out when he meant to call.
        //
        // ASKED ONCE A SECOND, on the clock's own tick: it is a question that leaves the program for
        // the radio's frequency, and the answer cannot change faster than a hand can turn the dial.
        private static readonly System.Windows.Media.Brush QrlWarningBrush = MakeQrlWarningBrush();

        // The name the CQ button is wearing at this moment - see PaintCqMessageButton.
        private string _qrlNameShown = string.Empty;

        private static System.Windows.Media.Brush MakeQrlWarningBrush()
        {
            var brush = new System.Windows.Media.SolidColorBrush(
                System.Windows.Media.Color.FromRgb(0xFF, 0x6E, 0x6E));
            brush.Freeze();
            return brush;
        }

        // Only in CW. In voice the four buttons play audio files and there is no CQ among them.
        // And not in the Answer set, where button 1 answers somebody else's CQ.
        private bool ShouldAskQrlNow()
        {
            if (CwKeyboardWindow.MsgAnswerSetOn) return false;
            return IsCwModeActive() && CwKeyboardWindow.ShouldAskQrl(RxFrequencyHz());
        }

        private void PaintCqMessageButton()
        {
            var button = Btn_Msg1;
            if (button == null) return;

            // The colour is put on by the one painter that owns it; this only asks it to look again,
            // because the answer can change with the dial and nothing else would tell it.
            UpdateVoiceMessageButtonHighlight(button, 1);

            // AND THE NAME WITH IT, whenever the name it should wear has changed - the state turning
            // over, the words edited in the keyer's own editor, or the name taken away again. Asking
            // "is there a name?" was not enough: clearing one left the old word on the keycap.
            // The QRL? question is CW's: in RTTY the CQ button is just the CQ.
            bool askQrl = !(!IsCwModeActive() && IsRttyModeActive()) && ShouldAskQrlNow();
            string wantedName = askQrl ? CwKeyboardWindow.QrlLabel() : string.Empty;

            if (!string.Equals(wantedName, _qrlNameShown, StringComparison.Ordinal))
            {
                _qrlNameShown = wantedName;
                UpdateMessageButtonLabel(button, 1, IsCwModeActive());
            }

            ApplyMsgButtonTip(button, 1);
        }

        // -- EACH MACRO BUTTON SHOWS ITS OWN MACRO (his request, 2026-12-01) ----------------------------
        //
        // In CW and RTTY the mouse over one of the four buttons shows what it sends - the CQ or ANS set in
        // use, or the RTTY text - in place of the row's general "Send CW text (F5-F8)" tip. The CQ button
        // says first when the press would ask QRL? instead. In SSB the button has no tip of its own, so the
        // row's tip about the voice messages shows as before. Built again each time it opens, so a macro
        // edited a moment ago is the one shown.
        private bool _msgTipsHooked;

        private void ApplyMsgButtonTip(Button button, int messageNumber)
        {
            if (button == null) return;

            if (!_msgTipsHooked)
            {
                _msgTipsHooked = true;
                var all = new[] { Btn_Msg1, Btn_Msg2, Btn_Msg3, Btn_Msg4 };
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i] == null) continue;
                    int n = i + 1;
                    Button b = all[i];
                    b.ToolTipOpening += (s, e) => { var tip = MsgButtonTip(n); if (tip != null) b.ToolTip = tip; };
                }
            }

            // THE TEXT IS MADE WHEN THE TIP OPENS (above), not here: this runs every second. Until then only something for
            // Windows to open.
            if (!IsCwModeActive() && !IsRttyModeActive()) button.ClearValue(ToolTipProperty);
            else if (button.ToolTip == null) button.ToolTip = " ";
        }

        private object MsgButtonTip(int messageNumber)
        {
            bool isCw = IsCwModeActive();
            bool isRtty = !isCw && IsRttyModeActive();
            if (!isCw && !isRtty) return null;

            // What it will key: sent text in bold blue, shortcuts with no value yet in black (AddCwMacroSends).
            // RTTY texts take the same shortcuts - its sending runs them through ExpandMacros too.
            string text = (isRtty ? GetRttyMessageText(messageNumber) : GetCwMessageText(messageNumber)) ?? string.Empty;
            var block = new TextBlock { FontSize = 16, Foreground = Brushes.Black };
            if (!isRtty && messageNumber == 1 && ShouldAskQrlNow())
                block.Inlines.Add(new Run("Sends " + CwKeyboardWindow.QrlText()
                                          + " first - this frequency has not been called on yet." + Environment.NewLine));
            if (text.Trim().Length == 0) block.Inlines.Add(new Run("Empty - right-click to write it."));
            else AddCwMacroSends(block.Inlines, text.Trim(), s => isRtty ? ExpandMacros(s, false) : ExpandCwMacros(s), isRtty);
            return block;
        }

        private bool IsCwModeActive()
        {
            string mode = null;
            // Trust the radio's reported mode ONLY when it's actually online. A disconnected/off radio
            // (Rig may still be non-null) reports a meaningless default mode, so in that case fall back
            // to the mode chosen in the UI Mode dropdown.
            bool rigOnline = Properties.Settings.Default.EnableOmniRigCAT
                             && OmniRigEngine != null && Rig != null
                             && RigStatusNow() == OmniRig.RigStatusX.ST_ONLINE;
            if (rigOnline)
                mode = GetNormalizedRigMode();

            if (string.IsNullOrEmpty(mode))
            {
                if (CB_Mode != null && CB_Mode.SelectedItem is ComboBoxItem item)
                    mode = item.Content as string;
                else if (CB_Mode != null)
                    mode = CB_Mode.Text;
            }
            return string.Equals((mode ?? string.Empty).Trim(), "CW", StringComparison.OrdinalIgnoreCase);
        }

        // THE LOCK SITS RIGHT AFTER HELP NOW (his request, 2026-11-18). It used to be pushed right at
        // startup to stand over the Holyland Square box (his request, 2026-10-20); that took the room the
        // CQ / ANS button needs, so the lock keeps the margin the XAML gives it.

        // THE TYPING BOX ENDS WHERE F8 ENDS (his request, 2026-11-18): CQ / ANS, the key icon, the box and
        // WPM move together (CwBarGroup) until the box's right edge stands over F8's right edge. Measured
        // after layout, because the menu's width depends on the fonts. Runs again whenever the group
        // changes size - the keyer appearing or going, CQ / ANS showing or hiding. Moving the group does
        // not change its size, so this cannot set itself off. Nothing is moved while the box is not shown.
        private void CwBarGroup_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(AlignCwBarToF8), DispatcherPriority.Loaded);
        }

        private void AlignCwBarToF8()
        {
            try
            {
                // SINCE 2026-11-18 (later the same day): the right edge of the frame round the four Macro
                // buttons, which itself ends where Spot ends - so the box, the four and Spot share one edge.
                if (CwBarGroup == null || PlayCommandsBorder == null || CwLiteKeyerHost == null) return;
                if (!PlayCommandsBorder.IsVisible || !CwBarGroup.IsVisible) return;

                // PLACED BY WHERE THE STRIP STARTS, NOT BY THE STRIP ITSELF. The strip only arrives
                // once the radio is connected - or never, with no radio that can key - and placing the
                // group by its frame left CQ / ANS beside the lock all through loading, then jumped
                // (his screenshots). The strip's width up to the frame's right edge is fixed, so the
                // spot where it starts is known before it exists; measured from the real one when it
                // is there.
                // AND STARTS WHERE THE FOUR START (his request, 2026-11-28): the group moves left until the
                // box's frame stands over the left edge of the Macro buttons' frame, and the box grows to
                // reach F8 from there. If CQ / ANS and the key cannot go that far left, the box starts
                // where they let it and is narrower by that much - its right edge stays on F8.
                double hostLeft = CwLiteKeyerHost.TranslatePoint(new Point(0, 0), this).X;
                double playLeft = PlayCommandsBorder.TranslatePoint(new Point(0, 0), this).X;
                double f8Right = PlayCommandsBorder.TranslatePoint(new Point(PlayCommandsBorder.ActualWidth, 0), this).X;

                double margin = CwBarGroup.Margin.Left;
                double left = margin + (playLeft - hostLeft - CwLiteKeyer.LeftToFrameLeft);
                if (left < 0) left = 0;   // no room to reach it: as far left as it goes

                double frameLeft = hostLeft + (left - margin) + CwLiteKeyer.LeftToFrameLeft;
                double box = Math.Max(120, f8Right - frameLeft - CwLiteKeyer.FrameChrome);
                if (Math.Abs(box - CwLiteKeyer.WantedBoxWidth) >= 0.5)
                {
                    CwLiteKeyer.WantedBoxWidth = box;
                    if (cwLiteKeyer != null) cwLiteKeyer.ApplyBoxWidth();
                }

                if (Math.Abs(left - margin) < 0.5) return;
                var m = CwBarGroup.Margin;
                CwBarGroup.Margin = new Thickness(left, m.Top, m.Right, m.Bottom);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        

        private void MessageButton_RightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is Button button && int.TryParse(button.Tag?.ToString(), out int messageNumber))
            {
                e.Handled = true;
                // Right-click opens the full editor - text and name together - only while the buttons
                // are in their CW ("Txt") look. In voice ("Msg") mode the buttons play the radio's own
                // memory, so there's no text to edit here, but the name is still his to give.
                // CW: THE MACROS EDITOR, with this key's macro in the set CQ / ANS is on framed in red
                // (his request, 2026-12-01) - not the one-text editor any more.
                if (IsCwModeActive())
                    OpenCwMacroEditor(CwKeyboardWindow.MsgAnswerSetOn ? CwMacroEditorWindow.Spot.MsgAns
                                                                      : CwMacroEditorWindow.Spot.MsgCq,
                                      messageNumber - 1);
                else if (IsRttyModeActive())
                    ShowRttyMessageEditDialog(messageNumber);
                else
                    // SSB: ALWAYS THE AUDIO MESSAGES WINDOW (his rule, 2026-11-25), whichever source is
                    // chosen - recording, listening, renaming and the PC / radio switch are all there.
                    OpenAudioMessagesWindow(messageNumber);
            }
        }
    }
}
