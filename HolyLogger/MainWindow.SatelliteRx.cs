using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // CHANGING THE RECEIVE FREQUENCY (satellite mode; his request, 2026-12-24). What comes down is always
    // the Rx shift above what goes up, so moving one moves the other: a new receive frequency is turned
    // into its transmit frequency, and THAT is what is stored, logged, or sent to the radio.
    //
    // The wheel works as on the transmit display: with CAT on it tunes the radio, in Manual mode or with
    // CAT off it moves the number. Typing works where typing the transmit frequency does - Manual mode or
    // CAT off - with the same nine places and the same rules (FreqEntry). While he types, the transmit
    // box shows the frequency that goes with it; it is taken on Enter or when the box is left.
    public partial class MainWindow
    {
        private readonly FreqEntry _satRxEntry = new FreqEntry();
        private readonly FrequencyWheel _satRxNoCatWheel = new FrequencyWheel();
        private readonly FrequencyWheel _satRxLedWheel = new FrequencyWheel();

        // True until the first key: the number on show is the settled one, and a digit starts a new one.
        private bool _satRxFresh = true;
        private bool _satRxHasProblem;
        private bool _satRxRefocusing;
        private long _satRxShownHz;
        private double? _satRxZoneX;

        private bool SatRxTyping => !_satRxFresh && SatelliteRxShowing && FreqNoCatShowing && TB_SatRx != null
                                    && (TB_SatRx.IsFocused || _satRxHasProblem);

        /// <summary>The transmit frequency that goes with a receive frequency, in Hz; 0 when there is none.</summary>
        internal static long SatelliteTransmitHz(long rxHz, double rxShift)
        {
            return rxHz <= 0 ? 0 : Math.Max(0, rxHz - (long)Math.Round(rxShift * 1000000.0));
        }

        /// <summary>
        /// What was typed as a receive frequency, read as the Hz on the screen. It is judged by its
        /// transmit frequency: the receive one needs no ham band of its own.
        /// </summary>
        internal static FreqCheck CheckSatelliteRx(FreqEntry entry, double rxShift)
        {
            FreqCheck check = entry.Check(plainIsHz: true);
            if (check.Kind == FreqCheckKind.Empty || check.Kind == FreqCheckKind.Error) return check;

            long tx = SatelliteTransmitHz(check.Hz, rxShift);
            if (tx <= 0)
                return FreqCheck.Error(FreqEntry.Format(check.Hz) + " cannot be the receive frequency."
                                       + Environment.NewLine + Environment.NewLine
                                       + "It must be above " + FreqEntry.Format((long)Math.Round(rxShift * 1000000.0)) + ", the Rx shift.");
            if (FreqEntry.BandOf(tx) == null)
                return FreqCheck.OutOfBand(check.Hz, "The transmit frequency:" + Environment.NewLine + FreqEntry.OutOfBandMessage(tx));
            return FreqCheck.Ok(check.Hz);
        }

        // What the transmit box shows while the receive frequency is being typed: 0 = nothing yet.
        private long SatRxTypedTxHz() => SatelliteTransmitHz(_satRxEntry.ShownHz, Properties.Settings.Default.SatelliteRxShift);

        // Every place typed, Enter not pressed yet: the wheel works on it already (he tried, 2026-12-24).
        private bool SatRxTypedInFull => SatRxTypedTxHz() > 0 && _satRxEntry.EditingText().IndexOf('_') < 0;

        // WHERE IT CAN BE TYPED IT LOOKS LIKE THE TRANSMIT BOX: the same pink and red frame, dark digits in the
        // font he types in. On the black display 4Z1ZV did not see that typing works here (2026-12-26). With
        // CAT on it is the green display again. The arrow's colour is the digits' colour.
        private static readonly Brush SatRxPink = FrozenBrush(0xFF, 0xB0, 0xB0), SatRxRed = FrozenBrush(0xD3, 0x2F, 0x2F),
                                      SatRxDarkGreen = FrozenBrush(0x0B, 0x5D, 0x1E), SatRxDarkRed = FrozenBrush(0xB7, 0x1C, 0x1C),
                                      SatRxBlack = FrozenBrush(0x08, 0x08, 0x08), SatRxGray = FrozenBrush(0x3A, 0x3A, 0x3A),
                                      SatRxGreen = FrozenBrush(0x5B, 0xE3, 0x6B), SatRxLightRed = FrozenBrush(0xFF, 0x6B, 0x5E);
        private bool? _satRxAsBox;
        private FontFamily _satRxLedFont;

        private static Brush FrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void LookOfSatRx(bool box)
        {
            if (_satRxAsBox == box) return;
            _satRxAsBox = box;
            if (_satRxLedFont == null) _satRxLedFont = SatRxLive.FontFamily;

            SatRxBezel.Background = box ? SatRxPink : SatRxBlack;
            SatRxBezel.BorderBrush = box ? SatRxRed : SatRxGray;
            SatRxBezel.BorderThickness = new Thickness(box ? 2 : 1);
            SatRxArrow.Fill = box ? SatRxDarkGreen : SatRxGreen;
            SatRxWarning.Foreground = box ? SatRxDarkRed : SatRxLightRed;
            SatRxLive.FontFamily = box ? TB_SatRx.FontFamily : _satRxLedFont;
            SatRxLive.LayoutTransform = box ? Transform.Identity : new ScaleTransform(0.83, 1);
            TB_SatRx.Foreground = TB_SatRx.CaretBrush = SatRxArrow.Fill;
        }

        // Draws the receive frequency: hz = 0 is dashes. Two spans, divided where the wheel's step changes.
        private void ShowSatRx(long hz, string dashes)
        {
            // A number typed in full turns into the display's own digits while the mouse is over it, so the
            // wheel, its yellow band and its step are the same as on a settled one.
            bool typing = SatRxTyping;
            if (typing && _satRxZoneX != null && SatRxTypedInFull)
            {
                typing = false;
                hz = _satRxEntry.ShownHz;
            }
            _satRxShownHz = hz;
            bool box = FreqNoCatShowing;
            LookOfSatRx(box);
            string point = box ? "." : LedPoint;
            string text = hz > 0 ? FreqEntry.Format(hz).Replace(".", point) : dashes.Replace(LedPoint, point);
            int cut = text.LastIndexOf(point, StringComparison.Ordinal) + point.Length;
            SatRxLive.Inlines.Clear();
            SatRxLive.Inlines.Add(LedSpan(text.Substring(0, cut), SatRxArrow.Fill));
            SatRxLive.Inlines.Add(LedSpan(text.Substring(cut), SatRxArrow.Fill));

            // The box he types in lies over the digits. Until a key is pressed it is empty: only its caret shows.
            TB_SatRx.Visibility = FreqNoCatShowing ? Visibility.Visible : Visibility.Collapsed;
            SatRxLive.Visibility = typing ? Visibility.Hidden : Visibility.Visible;
            if (typing) RenderSatRxTyping();
            else if (TB_SatRx.Text.Length > 0) TB_SatRx.Text = string.Empty;
            ShowSatRxWheelZone();
        }

        private void RenderSatRxTyping()
        {
            string text = _satRxEntry.EditingText();
            TB_SatRx.Text = text;
            TB_SatRx.CaretIndex = Math.Min(_satRxEntry.CaretIndex(), text.Length);
        }

        private void OnSatRxEdited()
        {
            _satRxHasProblem = false;
            FillFreqNoCatFromFrequency();   // the transmit box follows
            UpdateSatelliteRx();
        }

        // The first key: a digit starts from an empty box, Backspace from the number on show.
        private void StartSatRxTyping(bool keepNumber)
        {
            if (!_satRxFresh) return;
            _satRxFresh = false;
            if (keepNumber) _satRxEntry.Load(_satRxShownHz);
            else _satRxEntry.Clear();
        }

        private void StopSatRxTyping()
        {
            _satRxFresh = true;
            _satRxHasProblem = false;
        }

        private void TB_SatRx_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            e.Handled = true;
            bool changed = false;
            foreach (char ch in e.Text ?? string.Empty)
            {
                if (char.IsControl(ch)) continue;

                bool took = false;
                if (ch >= '0' && ch <= '9') { StartSatRxTyping(false); took = _satRxEntry.TypeDigit(ch); }
                else if (ch == '.' || ch == ',') { StartSatRxTyping(false); took = _satRxEntry.TypeDot(); }

                if (took) changed = true;
                else System.Media.SystemSounds.Beep.Play();
            }
            if (changed) OnSatRxEdited();
        }

        private void TB_SatRx_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Back:
                    e.Handled = true;
                    StartSatRxTyping(true);
                    if (!_satRxEntry.Backspace()) System.Media.SystemSounds.Beep.Play();
                    OnSatRxEdited();
                    break;

                case Key.Delete:
                    e.Handled = true;
                    StartSatRxTyping(false);
                    _satRxEntry.Clear();
                    OnSatRxEdited();
                    break;

                case Key.Enter:
                    e.Handled = true;
                    CommitSatRx();
                    break;

                case Key.Escape:
                    if (!SatRxTyping) break;
                    e.Handled = true;
                    StopSatRxTyping();   // nothing was stored yet: show what is stored again
                    FillFreqNoCatFromFrequency();
                    UpdateSatelliteRx();
                    break;

                // The caret stays where the next digit goes.
                case Key.Space:
                case Key.Left:
                case Key.Right:
                case Key.Home:
                case Key.End:
                    e.Handled = true;
                    break;
            }
        }

        // As in the transmit box: a paste goes through the entry, and nothing else may change the text.
        private void TB_SatRx_PreviewExecuted(object sender, ExecutedRoutedEventArgs e)
        {
            if (e.Command == ApplicationCommands.Copy || e.Command == ApplicationCommands.SelectAll) return;
            if (e.Command != ApplicationCommands.Paste)
            {
                if (e.Command is RoutedUICommand && (e.Command == ApplicationCommands.Cut || e.Command == ApplicationCommands.Undo
                    || e.Command == ApplicationCommands.Redo || e.Command == EditingCommands.Delete
                    || e.Command == EditingCommands.Backspace || e.Command == EditingCommands.DeleteNextWord
                    || e.Command == EditingCommands.DeletePreviousWord || e.Command == EditingCommands.ToggleInsert))
                    e.Handled = true;
                return;
            }

            e.Handled = true;
            string text = null;
            try { if (Clipboard.ContainsText()) text = Clipboard.GetText(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (!FreqEntry.TryParsePasted(text, out long hz))
            {
                System.Media.SystemSounds.Beep.Play();
                return;
            }
            StartSatRxTyping(false);
            _satRxEntry.Load(hz);
            OnSatRxEdited();
        }

        private void TB_SatRx_GotFocus(object sender, RoutedEventArgs e)
        {
            if (!_satRxRefocusing) StopSatRxTyping();
        }

        private void TB_SatRx_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitSatRx(deferMessage: true);
        }

        /// <summary>
        /// Takes what was typed: its transmit frequency becomes the working frequency. False when it is a
        /// mistake, which is explained - after the focus has finished moving when deferMessage is set.
        /// </summary>
        private bool CommitSatRx(bool deferMessage = false)
        {
            if (_satRxFresh) return true;   // nothing was typed
            if (!SatelliteRxShowing || !FreqNoCatShowing)
            {
                StopSatRxTyping();          // satellite mode or Manual went off under it
                return true;
            }

            FreqCheck check = CheckSatelliteRx(_satRxEntry, Properties.Settings.Default.SatelliteRxShift);
            if (check.Kind == FreqCheckKind.Error)
            {
                _satRxHasProblem = true;
                if (deferMessage) Dispatcher.BeginInvoke(new Action(() => ExplainSatRxProblem(check.Message)));
                else ExplainSatRxProblem(check.Message);
                return false;
            }

            // The same question as for a typed transmit frequency.
            long tx = SatelliteTransmitHz(check.Hz, Properties.Settings.Default.SatelliteRxShift);
            if (check.Kind == FreqCheckKind.OutOfBand && Properties.Settings.Default.ValidateHamFrequency
                && tx != _noCatKeptOutOfBandHz)
            {
                _satRxHasProblem = true;
                if (deferMessage)
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (_satRxHasProblem && FreqNoCatShowing && IsVisible) CommitSatRx();
                    }));
                    return false;
                }
                if (!HolyMessageBox.ShowConfirm(check.Message, "Frequency", HolyMsgType.Warning, this,
                                                yesText: "Keep it", noText: "Change it", enterSaysNo: true))
                {
                    RefocusSatRx();
                    return false;
                }
                _noCatKeptOutOfBandHz = tx;
            }

            StopSatRxTyping();
            if (check.Kind == FreqCheckKind.Empty)
            {
                // Emptied on purpose: no frequency, as when the transmit box is emptied.
                _noCatEntry.Clear();
                CommitFreqNoCat(askAboutBand: false);
            }
            else
                AcceptFreqNoCat(tx);
            return true;
        }

        private void ExplainSatRxProblem(string message)
        {
            if (!_satRxHasProblem || !SatelliteRxShowing || !FreqNoCatShowing || !IsVisible) return;

            HolyMessageBox.Show(message, "Frequency", HolyMsgType.Warning, this);
            RefocusSatRx();
        }

        private void RefocusSatRx()
        {
            _satRxRefocusing = true;
            try
            {
                TB_SatRx.Focus();
                Keyboard.Focus(TB_SatRx);
            }
            finally { _satRxRefocusing = false; }
            RenderSatRxTyping();
        }

        // ---- the wheel -----------------------------------------------------------------------------

        // The very conditions a notch does something under: a settled frequency on show, and either the
        // no-CAT box or a radio that may be tuned.
        private bool SatRxWheelWorks()
        {
            if (!SatelliteRxShowing || _satRxShownHz <= 0) return false;
            if (SatRxTyping) return SatRxTypedInFull;
            if (FreqNoCatShowing) return NoCatWheelReady();
            return Properties.Settings.Default.EnableOmniRigCAT && OmniRigEngine != null && Rig != null
                   && Rig.Status == OmniRig.RigStatusX.ST_ONLINE && !WheelLockedForChaseDx();
        }

        private void SatRx_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!SatRxWheelWorks()) return;
            _satRxZoneX = e.GetPosition(SatRxLive).X;
            if (SatRxTyping)
            {
                UpdateSatelliteRx();        // the typed digits, on the display
                SatRxLive.UpdateLayout();
            }
            double step = 1.0;
            if (LedTextBounds(SatRxLive, out double start, out double split, out double end) && _satRxZoneX.Value > split)
                step = 0.1;

            // The steps are counted on the receive frequency, the one he is looking at, so that is the one
            // that lands on a whole kHz.
            double rxShiftKhz = Properties.Settings.Default.SatelliteRxShift * 1000.0;
            if (FreqNoCatShowing) MoveNoCatByWheel(e, _satRxNoCatWheel, step, rxShiftKhz);
            else TuneRigByWheel(e, _satRxLedWheel, step, rxShiftKhz + Properties.Settings.Default.SatelliteShift * 1000.0);
        }

        private void SatRx_MouseMove(object sender, MouseEventArgs e)
        {
            bool came = _satRxZoneX == null;
            _satRxZoneX = e.GetPosition(SatRxLive).X;
            if (came && SatRxTyping) UpdateSatelliteRx();
            ShowSatRxWheelZone();
        }

        private void SatRx_MouseLeave(object sender, MouseEventArgs e)
        {
            _satRxZoneX = null;
            if (SatRxTyping) UpdateSatelliteRx();   // back to the box he was typing in
            ShowSatRxWheelZone();
        }

        // The yellow band under the digits a notch would move, and those digits in black.
        private void ShowSatRxWheelZone()
        {
            if (SatRxZoneMark == null || SatRxLive == null) return;

            bool works = false, fraction = false;
            try
            {
                works = _satRxZoneX != null && SatRxWheelWorks();
                if (_satRxZoneX != null) SatRxBezel.Cursor = works ? Cursors.ScrollNS : Cursors.Arrow;
                if (works)
                {
                    SatRxLive.UpdateLayout();   // the digits may have been written a moment ago
                    works = LedTextBounds(SatRxLive, out double start, out double split, out double end);
                    fraction = _satRxZoneX.Value > split;
                    // The digits are drawn narrower than they measure (their LayoutTransform).
                    UIElement place = (UIElement)SatRxZoneMark.Parent;
                    double left = SatRxLive.TranslatePoint(new Point(fraction ? split : start, 0), place).X;
                    double right = SatRxLive.TranslatePoint(new Point(fraction ? end : split, 0), place).X;
                    if (right <= left) works = false;
                    else
                    {
                        SatRxZoneMark.Margin = new Thickness(left, 0, 0, 0);
                        SatRxZoneMark.Width = right - left;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); works = false; }

            SatRxZoneMark.Visibility = works ? Visibility.Visible : Visibility.Collapsed;
            var halves = SatRxLive.Inlines.OfType<Span>().ToList();
            for (int i = 0; i < halves.Count; i++)
                halves[i].Foreground = works && (i == 1) == fraction ? LedOverBandBrush : SatRxArrow.Fill;
        }
    }
}
