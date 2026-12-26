using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
// For the Run elements inside the TX/RX label - Foreground is TextElement's, not TextBlock's.
using System.Windows.Documents;
using System.Windows.Input;

namespace HolyLogger
{
    /// <summary>
    /// The Radio Control Panel: a frequency box, one button per band, and five mode buttons - SSB,
    /// CW, RTTY, AM and FM.
    ///
    /// IT NEVER DECIDES WHAT IS LIT. Pressing a button asks the radio to move; what the panel shows
    /// comes back from the radio itself, through MainWindow.UpdateRadioPanel. So turning the VFO on
    /// the radio to another band, or changing its mode there, lights the matching button here just
    /// the same as pressing it would - which is the whole point of the panel.
    /// </summary>
    public partial class RadioControlPanelWindow : Window
    {
        private readonly MainWindow _main;

        private List<RadioBandPreset> _bands;
        private readonly List<ToggleButton> _bandButtons = new List<ToggleButton>();
        // The small memory number (1-3) at the top left of each band button, see RefreshMemoryNumbers.
        private readonly Dictionary<ToggleButton, TextBlock> _memoryNumbers = new Dictionary<ToggleButton, TextBlock>();
        private ToggleButton _ssbButton;
        private ToggleButton _cwButton;
        private ToggleButton _rttyButton;
        private ToggleButton _amButton;
        private ToggleButton _fmButton;

        // Every mode button, paired with the word BandButton_Click/ModeButton_Click and OmniRig know
        // it by. One list, read by ShowRigState, so lighting a sixth mode later is one line here
        // instead of another hand-written IsChecked/IsEnabled pair.
        private List<(ToggleButton Button, string Mode)> _modeButtons;

        // Which of a band's frequencies a band button uses. It follows the radio whenever the radio
        // is on SSB, CW or RTTY; on AM or FM the last of those three is kept, so a band button still
        // has an answer even though neither AM nor FM has a frequency of its own.
        private string _mode = "SSB";

        // The last of SSB, CW and RTTY the radio was on - what an HF band button goes back to when the
        // radio is on FM or AM (see BandButton_Click). SSB until the radio has said otherwise.
        private string _lastHfMode = "SSB";

        private static bool IsHfMode(string mode)
        {
            return string.Equals(mode, "SSB", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, "RTTY", StringComparison.OrdinalIgnoreCase);
        }

        // True while the box is showing the radio's own frequency. The first character typed wipes
        // that reading and starts a fresh number - nobody edits 14246.660 into 14250 digit by digit -
        // and until Enter is pressed, or the box is left, the radio no longer writes into it.
        private bool _boxShowsRadio = true;

        // One colour per mode, and one brush shared by every lit button (see PanelLitBrush in the
        // XAML), so the band button and the mode button always agree about which mode the panel is
        // on - pressing RTTY paints the current band's own button the same yellow as the RTTY button.
        // Only ever shows on a CHECKED button: the style's IsChecked trigger is what paints
        // PanelLitBrush onto a button's face at all, so an unchecked button stays the plain ButtonBg
        // it always wore - none of these colours is visible except on the one button (or two, band
        // and mode together) for whichever mode the radio is actually on right now.
        private static readonly System.Windows.Media.Brush SsbLit =
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x15, 0x65, 0xC0));
        private static readonly System.Windows.Media.Brush CwLit =
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xD3, 0x2F, 0x2F));
        // The exact colour the Cluster's own UHF band checkbox uses (Properties.Settings.Default.
        // ClusterBandColors, "UHF": "#5ECFFF") - asked for by eye, confirmed against the saved setting.
        private static readonly System.Windows.Media.Brush AmLit =
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x5E, 0xCF, 0xFF));
        // Same green as the RX lamp below (RxLit) - a colour this window already uses, rather than a
        // fourth green invented for the occasion.
        private static readonly System.Windows.Media.Brush FmLit =
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x00, 0xA6, 0x50));

        // Lamp colours. Red is the same red as a lit CW button, green is the panel's own.
        private static readonly System.Windows.Media.Color TxLitColor =
            System.Windows.Media.Color.FromRgb(0xD3, 0x2F, 0x2F);
        private static readonly System.Windows.Media.Color RxLitColor =
            System.Windows.Media.Color.FromRgb(0x00, 0xA6, 0x50);
        private static readonly System.Windows.Media.Brush TxLit =
            new System.Windows.Media.SolidColorBrush(TxLitColor);
        private static readonly System.Windows.Media.Brush RxLit =
            new System.Windows.Media.SolidColorBrush(RxLitColor);

        // SAME COLOUR, DIFFERENT AMOUNT OF IT. The lamp is a solid fill and reaches its colour
        // exactly. The two words above it are thin strokes, and most of a stroke's pixels are edges
        // blended into whatever is behind them - so the SAME brush comes out lighter in the letters
        // than in the bar. Rendered and measured: "RX" in #00A650 averages #2CB46E, a lighter and
        // yellower green, which is why the label and the lamp read as two greens while being one.
        //
        // So the words are given a colour that AVERAGES to the lamp's rather than one that equals
        // it. Coverage came out at about 0.83 of full for this font at this size and weight; the
        // remaining 0.17 of each pixel is the background, which is why this READS the background
        // instead of assuming it. The panel follows the colour scheme, and a compensation worked out
        // against the light one would be wrong against the dark one - and wrong the other way round,
        // too light instead of too dark.
        private const double GlyphCoverage = 0.83;

        private static System.Windows.Media.Color _wordBackground;
        private static readonly System.Collections.Generic.Dictionary<System.Windows.Media.Color, System.Windows.Media.Brush> _wordBrushes =
            new System.Collections.Generic.Dictionary<System.Windows.Media.Color, System.Windows.Media.Brush>();

        private System.Windows.Media.Brush WordThatReadsAs(System.Windows.Media.Color target)
        {
            System.Windows.Media.Color background;
            try { background = ThemeManager.Brush("WindowBg").Color; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return new System.Windows.Media.SolidColorBrush(target); }

            // Worked out once per colour, not on every rig poll - but thrown away the moment the
            // scheme changes, because every answer in it was computed against the old background.
            if (background != _wordBackground)
            {
                _wordBackground = background;
                _wordBrushes.Clear();
            }

            System.Windows.Media.Brush cached;
            if (_wordBrushes.TryGetValue(target, out cached)) return cached;

            var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(
                Compensate(target.R, background.R),
                Compensate(target.G, background.G),
                Compensate(target.B, background.B)));
            brush.Freeze();
            _wordBrushes[target] = brush;
            return brush;
        }

        // rendered = coverage*ink + (1-coverage)*background, solved for the ink that renders as the
        // target. Clamped, because a target far enough from the background cannot be reached at all
        // through 83% coverage - there the honest answer is "as far as this channel goes".
        private static byte Compensate(byte target, byte background)
        {
            double ink = (target - (1.0 - GlyphCoverage) * background) / GlyphCoverage;
            return (byte)Math.Max(0, Math.Min(255, Math.Round(ink)));
        }

        private RadioBandPreset _currentBand;
        private bool _rigOnline;
        private double _rigKhz;

        // True transmitting, false receiving, null when the radio does not say. Some rigs' OmniRig
        // .ini files do not read the PTT line at all, and a green RX lamp invented for those would be
        // a reading the program does not have - so both lamps stay dark instead.
        private bool? _transmitting;

        public RadioControlPanelWindow(MainWindow main)
        {
            _main = main;
            InitializeComponent();
            BuildButtons();
            ShowRigState(false, 0, null);
            RestorePosition();

            // Typing is filtered by PreviewTextInput; a paste does not go through it, so it is caught
            // here as well - otherwise a right-click Paste could drop a callsign into the box.
            DataObject.AddPastingHandler(TB_Frequency, TB_Frequency_Pasting);

            // Right-click anywhere on the band buttons: a menu, its first item resets the band memories.
            // Transparent, not null, so the gaps between the buttons answer the right-click too.
            ButtonGrid.Background = System.Windows.Media.Brushes.Transparent;
            var bandMenu = new ContextMenu { FontSize = 16 };
            // In a red frame, so it stands out (his request).
            var resetItem = new MenuItem
            {
                Header = new Border
                {
                    BorderBrush = System.Windows.Media.Brushes.Red,
                    BorderThickness = new Thickness(2),
                    CornerRadius = new CornerRadius(3),
                    Padding = new Thickness(6, 2, 6, 2),
                    Child = new TextBlock { Text = "Reset band memories" }
                }
            };
            resetItem.Click += ResetBandMemories_Click;
            bandMenu.Items.Add(resetItem);
            ButtonGrid.ContextMenu = bandMenu;

            // The pointer with a small menu sign over everything that answers a right-click (his
            // request, a trial on this panel first): the band buttons and SPLIT.
            RightClickHint.Mark(ButtonGrid, SplitButton);

            ShowSplitSide();
        }

        private void ResetBandMemories_Click(object sender, RoutedEventArgs e)
        {
            if (!HolyMessageBox.ShowConfirm(
                    "Reset all band memories?\n\nEvery band goes back to its frequency from the Options table, in SSB (30m in CW).",
                    "Reset band memories", HolyMsgType.Warning, this, width: 580, yesText: "Reset", noText: "Cancel"))
                return;
            BandStackMemory.ResetAll();
            RefreshMemoryNumbers();
        }

        // ---- where the panel sits ----------------------------------------------------------
        //
        // It comes back where it was left, INCLUDING on a second monitor - which is why the saved
        // corner is checked against every screen the machine has (System.Windows.Forms.Screen), and
        // not against SystemParameters.WorkArea: that one only ever describes the primary screen, and
        // a panel left on the second one would be dragged back onto the first every time.
        private void RestorePosition()
        {
            double left = Properties.Settings.Default.RadioPanelWindowLeft;
            double top = Properties.Settings.Default.RadioPanelWindowTop;

            if (NeverPlaced(left, top))
            {
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                return;
            }

            if (!IsOnAScreen(left, top))
            {
                // The screen it was left on is gone (a laptop undocked, a monitor unplugged). Anywhere
                // it is visible beats a window nobody can reach.
                WindowStartupLocation = WindowStartupLocation.CenterOwner;
                return;
            }

            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }

        // -1,-1 is the setting's default: no place saved yet. 0,0 IS a place - Factory Layout puts the
        // panel there on a small screen (1366 x 768), and taking it for "never placed" opened the panel
        // in the middle of the log at the next start (2026-12-14). Below 0 is a screen to the left.
        internal static bool NeverPlaced(double left, double top)
            => double.IsNaN(left) || double.IsNaN(top) || (left == -1 && top == -1);

        internal static bool IsOnAScreen(double left, double top)
        {
            try
            {
                // A point just inside the title bar: enough of the window must be somewhere visible
                // for it to be grabbed and moved.
                var corner = new System.Drawing.Point((int)(left + 40), (int)(top + 10));
                foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                {
                    if (screen.WorkingArea.Contains(corner)) return true;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return false;
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);

            if (WindowState != WindowState.Normal) return;   // a minimized window reports -32000
            if (double.IsNaN(Left) || double.IsNaN(Top)) return;

            Properties.Settings.Default.RadioPanelWindowLeft = Left;
            Properties.Settings.Default.RadioPanelWindowTop = Top;

            // Same debounce every other window uses: dragging writes per pixel, and each Save()
            // rewrites user.config. One write shortly after the drag ends.
            SettingsFlush.RequestSave();
        }

        // REMEMBERS BEING MINIMIZED, so a panel he put down on the taskbar starts there next time
        // instead of having to be minimized again after every start. Only Minimized and Normal are
        // written: the panel cannot be maximized.
        protected override void OnStateChanged(EventArgs e)
        {
            base.OnStateChanged(e);
            if (WindowState == WindowState.Maximized) return;
            bool minimized = WindowState == WindowState.Minimized;
            if (Properties.Settings.Default.RadioPanelMinimized == minimized) return;
            Properties.Settings.Default.RadioPanelMinimized = minimized;
            SettingsFlush.RequestSave();
        }

        // Our own title bar's two buttons (the Windows one was replaced so Keep on top could stand in
        // it). They do what the Windows buttons did: minimise to the taskbar, and close.
        private void TitleBar_Minimize_Click(object sender, RoutedEventArgs e)
        {
            SystemCommands.MinimizeWindow(this);
        }

        private void TitleBar_Close_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        /// <summary>Rebuild the buttons after the frequencies were edited in Options.</summary>
        public void ReloadPresets()
        {
            BuildButtons();
            ShowRigState(_rigOnline, _rigKhz, _mode);
        }

        private void BuildButtons()
        {
            // THE PANEL FOLLOWS THE MODE. In satellite mode the HF buttons are not just unused, they
            // are wrong: the station is on a 432 IF feeding a transverter, and a press on 20m would
            // take the radio away from the satellite. So satellite mode shows 2m and up, and nothing
            // else; switch the mode off and the whole list comes back. Rebuilt whenever Options
            // closes, which is where the mode is changed.
            // and the ordinary panel carries everything a radio tunes directly: 160m up to 70cm, with
            // the microwave bands left out - nobody works 3cm without a transverter. The two lists
            // overlap on 2m and 70cm, which belong to both worlds: terrestrial contacts on one side,
            // the satellite's IF on the other. The Options page still lists every band, so the
            // frequencies behind both lists can be set up there.
            var all = RadioPanelPresets.Load();
            _bands = all.Where(b => Properties.Settings.Default.IsSatelliteMode
                                        ? b.LowKhz >= 144000
                                        : b.LowKhz < 1000000).ToList();
            _bandButtons.Clear();
            _memoryNumbers.Clear();
            ButtonGrid.Children.Clear();
            ModeRow.Children.Clear();
            RttySlot.Children.Clear();
            FmSlot.Children.Clear();

            var style = (Style)Resources["PanelToggleStyle"];

            // THE GRID'S ROW COUNT IS WORKED OUT, NOT WRITTEN DOWN. It was fixed at 5 in the XAML,
            // which fitted the 13 bands that existed then exactly, and any other number either cut
            // the bottom row off or left an empty one. The window is SizeToContent="Height", so it
            // grows to whatever this asks for.
            //
            // A FULL LAST ROW IS LEFT FULL. The lone last band centred between two blanks is what to
            // do with a row that cannot be filled - with 15 bands it wasted a whole row, putting 70cm
            // by itself under a complete row of three. When the count divides by three, every button
            // simply follows the one before it.
            bool lastRowIsFull = _bands.Count > 0 && _bands.Count % 3 == 0;
            ButtonGrid.Rows = lastRowIsFull
                ? _bands.Count / 3
                : (int)Math.Ceiling((_bands.Count + 2) / 3.0);

            // SSB, AM and CW are not in this grid at all - they fill ModeRow, just below the divider.
            if (lastRowIsFull)
            {
                foreach (var band in _bands)
                    ButtonGrid.Children.Add(MakeBandButton(band, style));
            }
            else
            {
                for (int i = 0; i < _bands.Count - 1; i++)
                    ButtonGrid.Children.Add(MakeBandButton(_bands[i], style));

                ButtonGrid.Children.Add(new Border());   // blank - left of the last band

                if (_bands.Count > 0)
                    ButtonGrid.Children.Add(MakeBandButton(_bands[_bands.Count - 1], style));

                ButtonGrid.Children.Add(new Border());   // blank - right of the last band
            }

            _ssbButton = MakeModeButton("SSB", style);
            ModeRow.Children.Add(_ssbButton);

            _amButton = MakeModeButton("AM", style);
            ModeRow.Children.Add(_amButton);

            _cwButton = MakeModeButton("CW", style);
            ModeRow.Children.Add(_cwButton);

            // RTTY and FM moved out of the button grid entirely, into the row shared with TX/RX - the
            // XAML's RttySlot/FmSlot flank the centred TX/RX block, in the space that was already
            // free there. Same shared style as everything else - PanelLitTextBrush (see ShowRigState)
            // is what keeps RTTY's text readable on its yellow, not a separate style.
            _rttyButton = MakeModeButton("RTTY", style);
            RttySlot.Children.Add(_rttyButton);

            _fmButton = MakeModeButton("FM", style);
            FmSlot.Children.Add(_fmButton);

            _modeButtons = new List<(ToggleButton, string)>
            {
                (_ssbButton, "SSB"),
                (_cwButton, "CW"),
                (_rttyButton, "RTTY"),
                (_amButton, "AM"),
                (_fmButton, "FM"),
            };
        }

        private ToggleButton MakeBandButton(RadioBandPreset band, Style style)
        {
            var text = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            // LineHeight, not the font's own: at 18 and 16 point the two lines carry about 8 points
            // of air between them and the same again above and below, which is what made the button
            // tall. Pinning the line box to just over the letters closes that gap without making a
            // single letter smaller.
            text.Children.Add(new TextBlock
            {
                Text = band.Label,
                FontSize = 18,
                LineHeight = 18,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            text.Children.Add(new TextBlock
            {
                Text = band.Name,
                FontSize = 12,
                FontWeight = FontWeights.Normal,
                LineHeight = 12,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                // Three points of air under the band name: pinned to its line box it sat right on
                // the button's bottom edge and read as touching the frame.
                Margin = new Thickness(0, 0, 0, 3),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            // The number of the band's memory in use (1-3), small, top left - drawn over the button's
            // own text, so it takes no room and does not make the button any bigger.
            var number = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.Bold,
                LineHeight = 12,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-3, 3, 0, 0),
                IsHitTestVisible = false
            };
            // A fixed width, nearly the button's whole inner width, so the number sits at the button's own
            // left edge instead of at the edge of whatever text the band has.
            var content = new Grid { Width = 54 };
            content.Children.Add(text);
            content.Children.Add(number);

            var button = new ToggleButton
            {
                Style = style,
                Content = content,
                Tag = band
            };
            button.Click += BandButton_Click;
            _memoryNumbers[button] = number;

            // The band's own colour, same source as the Cluster's band checkboxes (MainWindow.
            // GetBandBrush); 8m is not among the Cluster's own bands, so it is marked
            // white instead of its shared fallback orange. No Binding and no attached property here -
            // both were tried, and neither one ever actually painted anything, for reasons that never
            // showed themselves even under an isolated reproduction of the same markup. Forcing the
            // template to exist (ApplyTemplate) and reaching directly into it by name (FindName) does
            // not depend on any binding resolving at all - it just sets Fill on the actual Path.
            button.ApplyTemplate();
            PaintCornerMark(button);

            _bandButtons.Add(button);
            return button;
        }

        /// <summary>Shows on every band button which of the band's three memories it is in.</summary>
        private void RefreshMemoryNumbers()
        {
            foreach (var pair in _memoryNumbers)
            {
                var band = pair.Key.Tag as RadioBandPreset;
                int n = band == null ? 0 : BandStackMemory.CurrentNumber(band);
                string text = n > 0 ? n.ToString() : string.Empty;
                if (pair.Value.Text != text) pair.Value.Text = text;
            }
        }

        // The band's colour on one button. The mark is part of the template and sits over the face, so
        // it reads the same whether the button is lit or not.
        private static void PaintCornerMark(ToggleButton button)
        {
            var band = button.Tag as RadioBandPreset;
            if (band == null) return;
            var fill = band.Name == "8m"
                ? System.Windows.Media.Brushes.White
                : (System.Windows.Media.Brush)MainWindow.GetBandBrush(band.Name);
            var mark = button.Template == null ? null : button.Template.FindName("CornerMark", button) as System.Windows.Shapes.Path;
            if (mark != null) mark.Fill = fill;
        }

        // Called when a band's colour is changed in the Cluster: the marks are painted once, when the
        // buttons are built, so without this the panel kept the old colour while everything else - the
        // cluster's own band boxes, its list, the map - had already moved to the new one.
        internal void RefreshBandColors()
        {
            foreach (var button in _bandButtons) PaintCornerMark(button);
        }

        private ToggleButton MakeModeButton(string mode, Style style)
        {
            object content = mode;
            if (mode == "SSB")
            {
                // U or L, small, top left - the same place as the memory number on a band button: which
                // sideband the radio's SSB is on (his request). Clicking SSB while on SSB swaps the two.
                _ssbSideText = new TextBlock
                {
                    FontSize = 12,
                    FontWeight = FontWeights.Bold,
                    LineHeight = 12,
                    LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(-3, 3, 0, 0),
                    IsHitTestVisible = false
                };
                var grid = new Grid { Width = 54 };
                grid.Children.Add(new TextBlock { Text = mode, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
                grid.Children.Add(_ssbSideText);
                content = grid;
            }
            var button = new ToggleButton { Style = style, Content = content, Tag = mode };
            button.Click += ModeButton_Click;
            return button;
        }

        private TextBlock _ssbSideText;

        /// <summary>Set by the main window: "U" or "L" while the radio is on USB or LSB, otherwise null.</summary>
        internal string SsbSide { get; set; }

        // ---- what the radio is doing -------------------------------------------------------

        /// <summary>
        /// Called by MainWindow every time the radio reports anything. Everything the panel shows is
        /// decided here and nowhere else.
        /// </summary>
        public void ShowRigState(bool rigOnline, double khz, string mode)
        {
            ShowRigState(rigOnline, khz, mode, _transmitting);
        }

        /// <summary>Set by the main window: AFSK RTTY on SSB - the RTTY button lights too, in its own yellow.</summary>
        internal bool RttyOverSsb { get; set; }

        public void ShowRigState(bool rigOnline, double khz, string mode, bool? transmitting)
        {
            _rigOnline = rigOnline;
            _rigKhz = khz;
            _transmitting = transmitting;
            if (!rigOnline) ShowSplit(false, false, null, 0, 0);
            ShowTxRx(rigOnline ? transmitting : null);
            ShowWwffHint();

            if (_modeButtons != null && _modeButtons.Any(m => string.Equals(m.Mode, mode, StringComparison.OrdinalIgnoreCase)))
            {
                _mode = mode.ToUpperInvariant();
                if (IsHfMode(_mode)) _lastHfMode = _mode;
            }

            if (_ssbSideText != null)
            {
                string side = rigOnline ? (SsbSide ?? string.Empty) : string.Empty;
                if (_ssbSideText.Text != side) _ssbSideText.Text = side;
            }

            Resources["PanelLitBrush"] = BrushForMode(_mode);
            // White reads fine on every lit colour except RTTY's yellow, where the ordinary text
            // colour is what the main GUI itself uses over that same yellow on an edited QSO field,
            // and AM's blue, asked to keep black text regardless of theme.
            Resources["PanelLitTextBrush"] = TextBrushForMode(_mode);

            _currentBand = rigOnline && khz > 0
                ? _bands.FirstOrDefault(b => b.Contains(khz))
                : null;

            foreach (var button in _bandButtons)
                button.IsChecked = rigOnline && ReferenceEquals(button.Tag, _currentBand);

            // The band memory (like the IC-7610's band stacking register) follows the radio while it
            // sits on a band, so leaving a band saves where it was. Not during an activation: then the
            // band buttons use the activity's own frequencies and the ordinary memory stays as it was.
            if (rigOnline && _currentBand != null && khz > 0 && _main.ActivityFrequencySet == null)
                BandStackMemory.Observe(_currentBand, khz, RttyOverSsb ? "RTTY" : mode);
            RefreshMemoryNumbers();

            // 30m has no phone allocation by international band plan - CW and digital only, nothing
            // WARC calls "All modes" the way 17m gets one. SSB, AM and FM all go dark while the radio
            // is showing 30m, however it got there (the band button, the wheel, the radio's own VFO)
            // - this only ever turns a button off, never touches the radio itself. CW and RTTY, the
            // modes the band actually allows, stay lit.
            bool on30m = _currentBand != null && string.Equals(_currentBand.Name, "30m", StringComparison.OrdinalIgnoreCase);

            if (_modeButtons != null)
            {
                foreach (var entry in _modeButtons)
                {
                    bool rttyOverSsb = RttyOverSsb && string.Equals(entry.Mode, "RTTY", StringComparison.OrdinalIgnoreCase);
                    entry.Button.IsChecked = rigOnline && (rttyOverSsb || string.Equals(mode, entry.Mode, StringComparison.OrdinalIgnoreCase));
                    // Its own lit colours on the button itself, over the shared ones, which are SSB's blue.
                    if (rttyOverSsb)
                    {
                        entry.Button.Resources["PanelLitBrush"] = BrushForMode("RTTY");
                        entry.Button.Resources["PanelLitTextBrush"] = TextBrushForMode("RTTY");
                    }
                    else
                    {
                        entry.Button.Resources.Remove("PanelLitBrush");
                        entry.Button.Resources.Remove("PanelLitTextBrush");
                    }
                    bool isPhoneMode = string.Equals(entry.Mode, "SSB", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(entry.Mode, "AM", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(entry.Mode, "FM", StringComparison.OrdinalIgnoreCase);
                    bool blockedOn30m = on30m && isPhoneMode;
                    entry.Button.IsEnabled = rigOnline && !blockedOn30m;
                }
            }

            // Not every radio covers every band this panel offers. A band unchecked on the Options
            // page stays disabled and grey no matter what the radio itself is doing - it never comes
            // back with the rig, the way every other button does. The corner mark dims right along
            // with it for free: it is part of the same template, under the same IsEnabled trigger.
            // During a WWFF activation it is the WWFF folder's Select that counts (IsOffered).
            ApplyBandsOffered();
            TB_Frequency.IsEnabled = rigOnline;

            // A dead box marks nothing: the band goes out with the radio.
            if (!rigOnline) { ShowWheelZone(); return; }

            // The box shows where the radio is, until it is typed in - written the way the LED on the
            // main window writes it, so the two never disagree about where the radio is.
            if (_boxShowsRadio && khz > 0)
            {
                // 10.489.500.000 needs the whole box: smaller digits, and the wheel sign gives up its place.
                bool wide = khz >= 10000000;
                TB_Frequency.FontSize = wide ? 16 : 18;
                TB_Frequency.Padding = new Thickness(0, 0, wide ? 0 : 14, 0);
                FreqWheelSign.Opacity = wide ? 0 : 1;   // its Visibility belongs to the wheel lock
                TB_Frequency.Text = RadioText(khz);
            }

            // The digits may have shifted under a mouse that never moved.
            ShowWheelZone();
        }

        // ---- split ------------------------------------------------------------------------------
        //
        // The button follows the radio's own answer (like every other lamp here): a click asks the
        // radio, and the lamp lights only when the radio says split is on. The box beside it shows how
        // many kHz the transmit VFO sits above the main frequency, and can be changed - by typing or
        // by the wheel - but only inside the From..To range set on the Options page (5 to 10 as
        // delivered), because that is where DX stations listen in split.

        private bool? _splitOn;
        private double _splitOffsetKhz;

        // CW has its own range and step (his request: 1 to 5 kHz, 0.1 a notch as delivered); every
        // other mode uses the general ones. The panel's mode is the radio's own, as last reported.
        private bool SplitIsCw { get { return string.Equals(_mode, "CW", StringComparison.OrdinalIgnoreCase); } }
        private int SplitFrom { get { return Math.Max(1, SplitIsCw ? Properties.Settings.Default.SplitCwRangeFromKhz : Properties.Settings.Default.SplitRangeFromKhz); } }
        private int SplitTo { get { return Math.Max(SplitFrom, SplitIsCw ? Properties.Settings.Default.SplitCwRangeToKhz : Properties.Settings.Default.SplitRangeToKhz); } }

        public void ShowSplit(bool rigOnline, bool canSplit, bool? splitOn, double offsetKhz, double txKhz)
        {
            _splitOn = rigOnline && canSplit ? splitOn : null;
            _splitOffsetKhz = offsetKhz;

            SplitButton.IsEnabled = rigOnline && canSplit;
            SplitButton.IsChecked = _splitOn == true;
            SplitOffsetBox.IsEnabled = rigOnline && canSplit && _splitOn == true;
            // Grey while split is not on: the number means nothing then.
            if (_splitOn == true) SplitOffsetBox.SetResourceReference(TextBox.ForegroundProperty, "TextBrush");
            else SplitOffsetBox.Foreground = System.Windows.Media.Brushes.Gray;
            SplitOffsetBox.ToolTip = "Wheel or type: " + SplitFrom + " to " + SplitTo
                + (IAmDx ? " kHz: where you listen, above your transmit frequency, " : " kHz: where you transmit, above the DX station, ")
                + SplitStep.ToString("0.#", CultureInfo.InvariantCulture) + " kHz a notch. Right-click SPLIT for range and step.";

            // The transmit frequency, in its own row, only while split is on.
            bool showTx = _splitOn == true && txKhz > 0;
            SplitFreqRow.Visibility = showTx ? Visibility.Visible : Visibility.Collapsed;
            if (showTx) ShowTxLed(txKhz);
            // WHICH FREQUENCY IS WHICH (his point, 2026-12-04: the two sides looked the same and he
            // could not tell where he transmits). "RX" after the box at the top - that is where he
            // listens - and the TX row says whether its frequency stays or is the one that moves.
            SplitTxLabel.Text = IAmDx ? "TX fixed" : "TX moves";
            FreqRxSign.Text = showTx ? " RX" : string.Empty;
            FreqUnitText.ToolTip = showTx ? "Split is on: this is the frequency you listen on." : null;
            // Chase DX: the wheel over this row moves the transmit frequency, the same as over the box
            // above (his request, 2026-12-04). I am DX: the transmit frequency stays, so no wheel here.
            SplitFreqRow.Cursor = IAmDx ? Cursors.Arrow : Cursors.ScrollNS;
            SplitFreqRow.ToolTip = IAmDx
                ? "The frequency you transmit on. It stays while split is on."
                : "The frequency you transmit on. Roll the mouse wheel to move it.";
            SetTxBlink(showTx && _transmitting == true);

            // CHASE DX WITH SPLIT ON: THE WHEEL OVER THE FREQUENCY BOX IS LOCKED, AND THE BOX MUST NOT
            // PROMISE OTHERWISE (his point, 2026-12-04): the ordinary text pointer in place of the
            // scroll pointer, the two arrows beside the number gone, no band under the digits.
            TB_Frequency.Cursor = WheelLocked ? Cursors.IBeam : Cursors.ScrollNS;
            FreqWheelSign.Visibility = WheelLocked ? Visibility.Hidden : Visibility.Visible;
            if (WheelLocked) FreqZoneMark.Visibility = Visibility.Collapsed;

            // Never rewritten under the user's fingers while they type.
            if (!SplitOffsetBox.IsKeyboardFocused)
                SplitOffsetBox.Text = _splitOn != null ? OffsetText(offsetKhz) : "\u2014";
        }

        // While the radio is transmitting in split, the TX row blinks yellow / red: that is the frequency
        // the signal is going out on, and it is not the one on the main display.
        private System.Windows.Threading.DispatcherTimer _txBlinkTimer;
        private bool _txBlinkRed;

        private void SetTxBlink(bool on)
        {
            if (on)
            {
                if (_txBlinkTimer == null)
                {
                    _txBlinkTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                    _txBlinkTimer.Tick += (s, e) => PaintTxRow(!_txBlinkRed);
                    Closed += (s, e) => _txBlinkTimer.Stop();   // running, it would keep the closed panel in memory
                }
                if (!_txBlinkTimer.IsEnabled)
                {
                    PaintTxRow(true);
                    _txBlinkTimer.Start();
                }
            }
            else
            {
                if (_txBlinkTimer != null) _txBlinkTimer.Stop();
                PaintTxRow(false);
            }
        }

        private void PaintTxRow(bool red)
        {
            _txBlinkRed = red;
            SplitFreqRow.Background = new System.Windows.Media.SolidColorBrush(
                (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(red ? "#E53935" : "#FFEB3B"));
            // The "TX" label only: the LED keeps its own colours on its own black.
            var text = red ? System.Windows.Media.Brushes.White : System.Windows.Media.Brushes.Black;
            foreach (var child in ((Grid)SplitFreqRow.Child).Children.OfType<TextBlock>())
                child.Foreground = text;
        }

        // ---- the TX row's LED -----------------------------------------------------------------------
        //
        // Drawn exactly as the main window draws its own (MainWindow.UpdateFreqLed / LedSpan): shown as
        // MHz.kHz.Hz, amber up to the second point and soft white after it, every digit of the ghost an
        // 8, and each space at half the font size so the point - which DSEG7 draws with no width of
        // its own - sits in the middle of a small gap.
        private static readonly System.Windows.Media.Brush TxLedAmber = FrozenBrush(0xFF, 0xB0, 0x00);
        private static readonly System.Windows.Media.Brush TxLedWhite = FrozenBrush(0xF0, 0xF0, 0xF0);
        private const string TxLedPoint = " . ";

        private static System.Windows.Media.Brush FrozenBrush(byte r, byte g, byte b)
        {
            var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void ShowTxLed(double khz)
        {
            long hz = (long)Math.Round(khz * 1000.0);
            if (hz <= 0) return;
            string intPart = (hz / 1000000).ToString(CultureInfo.InvariantCulture) + TxLedPoint
                             + (hz / 1000 % 1000).ToString("D3", CultureInfo.InvariantCulture);   // MHz.kHz
            string fracPart = (hz % 1000).ToString("D3", CultureInfo.InvariantCulture);           // Hz
            string full = intPart + TxLedPoint + fracPart;

            var ghost = new System.Text.StringBuilder(full.Length);
            foreach (char c in full) ghost.Append(c == '.' || c == ' ' ? c : '8');
            SplitLedGhost.Inlines.Clear();
            SplitLedGhost.Inlines.Add(TxLedSpan(ghost.ToString(), null));

            SplitLedLive.Inlines.Clear();
            SplitLedLive.Inlines.Add(TxLedSpan(intPart + TxLedPoint, TxLedAmber));
            SplitLedLive.Inlines.Add(TxLedSpan(fracPart, TxLedWhite));
        }

        private System.Windows.Documents.Span TxLedSpan(string text, System.Windows.Media.Brush colour)
        {
            var span = new System.Windows.Documents.Span();
            if (colour != null) span.Foreground = colour;
            var digits = new System.Text.StringBuilder();
            foreach (char c in text)
            {
                if (c != ' ') { digits.Append(c); continue; }
                if (digits.Length > 0) { span.Inlines.Add(new System.Windows.Documents.Run(digits.ToString())); digits.Clear(); }
                span.Inlines.Add(new System.Windows.Documents.Run(" ") { FontSize = SplitLedLive.FontSize / 2 });
            }
            if (digits.Length > 0) span.Inlines.Add(new System.Windows.Documents.Run(digits.ToString()));
            return span;
        }

        private static string OffsetText(double khz)
        {
            return khz.ToString("0.#", CultureInfo.InvariantCulture);
        }

        // Chase DX or I am DX (see the XAML). Kept in the settings, so it is the same next time.
        private static bool IAmDx { get { return Properties.Settings.Default.SplitIAmDx; } }

        // The wheel over the frequency box does nothing while this is true (MainWindow.WheelLockedForChaseDx).
        private bool WheelLocked { get { return _splitOn == true && !IAmDx; } }

        private void ShowSplitSide()
        {
            SplitChaseButton.IsChecked = !IAmDx;
            SplitIAmDxButton.IsChecked = IAmDx;
        }

        private void SplitSideButton_Click(object sender, RoutedEventArgs e)
        {
            bool dx = ReferenceEquals(sender, SplitIAmDxButton);
            if (dx != IAmDx)
            {
                // Split that is on was set up the other way round, so it goes off; the next press of
                // SPLIT sets it up the new way.
                if (_main != null && _splitOn == true) _main.TurnSplitOffIfOn();
                Properties.Settings.Default.SplitIAmDx = dx;
                SettingsFlush.RequestSave();
                Log.Warn("SPLIT  side changed to " + (dx ? "I am DX" : "Chase DX"));
            }
            ShowSplitSide();
            if (_main != null) _main.UpdateRadioPanel();
        }

        private void SplitButton_Click(object sender, RoutedEventArgs e)
        {
            // The click flipped the button; put it back - the radio's answer lights it.
            SplitButton.IsChecked = _splitOn == true;
            if (_main != null) _main.ToggleRadioSplit(SplitFrom, SplitTo);
        }

        // One wheel notch, in kHz: 0.1, 0.5 or 1, chosen on the Options page.
        private double SplitStep
        {
            get
            {
                double step = SplitIsCw ? Properties.Settings.Default.SplitCwStepKhz : Properties.Settings.Default.SplitStepKhz;
                return step > 0.05 && step <= 1.0 ? step : 1.0;
            }
        }

        // Right-click on SPLIT opens the split settings in a small window of their own (his request: the
        // whole Options window was slow to open).
        private void SplitButton_RightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            SplitSettingsWindow.ShowFor(this);
        }

        private void SendSplitOffset(double khz)
        {
            khz = Math.Round(Math.Max(SplitFrom, Math.Min(SplitTo, khz)), 1);
            _splitOffsetKhz = khz;
            SplitOffsetBox.Text = OffsetText(khz);
            // Chase DX: the TX row moves now, not when the radio gets round to answering (the wheel
            // over that row felt dead otherwise); the radio's own word overwrites it when it comes.
            if (!IAmDx && _rigKhz > 0) ShowTxLed(_rigKhz + khz);
            if (_main != null) _main.SetSplitOffsetKhz(khz);
        }

        private void SplitOffsetBox_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            // Digits and one decimal point (0.1 kHz steps are possible).
            e.Handled = !e.Text.All(c => char.IsDigit(c) || c == '.')
                        || (e.Text.Contains('.') && SplitOffsetBox.Text.Contains('.'));
        }

        private void SplitOffsetBox_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                CommitSplitText();
                Keyboard.ClearFocus();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                SplitOffsetBox.Text = _splitOn == true ? OffsetText(_splitOffsetKhz) : "\u2014";
                Keyboard.ClearFocus();
                e.Handled = true;
            }
        }

        private void SplitOffsetBox_LostFocus(object sender, RoutedEventArgs e)
        {
            CommitSplitText();
        }

        private void CommitSplitText()
        {
            if (_splitOn != true) return;
            double typed;
            if (double.TryParse(SplitOffsetBox.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out typed)
                && Math.Abs(typed - _splitOffsetKhz) > 0.0001)
                SendSplitOffset(typed);
            else
                SplitOffsetBox.Text = OffsetText(_splitOffsetKhz);
        }

        private void SplitOffsetBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (_splitOn != true || e.Delta == 0) return;
            SendSplitOffset(_splitOffsetKhz + (e.Delta > 0 ? SplitStep : -SplitStep));
        }

        // The wheel over the TX row: Chase DX only, and exactly what the wheel over the box does - one
        // step up or down, inside From..To.
        private void SplitFreqRow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            e.Handled = true;
            if (_splitOn != true || IAmDx || e.Delta == 0) return;
            SendSplitOffset(_splitOffsetKhz + (e.Delta > 0 ? SplitStep : -SplitStep));
        }

        /// <summary>
        /// The red WWFF above "kHz": shown while Activity on the main window is WWFF, because then the
        /// band buttons go to the WWFF frequencies and not the ordinary ones.
        /// </summary>
        public void ShowWwffHint()
        {
            string set = _main?.ActivityFrequencySet;
            WwffHint.Text = set ?? "WWFF";
            WwffHint.ToolTip = (set ?? "WWFF") + " activation: the band buttons go to the " + (set ?? "WWFF") + " frequencies";
            WwffHint.Visibility = set != null ? Visibility.Visible : Visibility.Collapsed;
            // Activity just changed, maybe: the WWFF folder has its own Select, so the band buttons
            // that work may be different now - without waiting for the radio's next report.
            ApplyBandsOffered();
        }

        private void ApplyBandsOffered()
        {
            if (_bandButtons == null) return;
            string set = _main?.ActivityFrequencySet;
            foreach (var button in _bandButtons)
            {
                var band = button.Tag as RadioBandPreset;
                button.IsEnabled = _rigOnline && (band == null || band.IsOffered(set));
            }
        }

        /// <summary>
        /// The colour every lit button on the panel wears while the radio is on this mode.
        /// </summary>
        private static System.Windows.Media.Brush BrushForMode(string mode)
        {
            if (string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase)) return CwLit;
            // The same yellow the main GUI paints a QSO field with while it is being edited
            // (EditFieldBg - see ThemePalette), so RTTY reads as "this is what changed" the same way
            // an edited field does. Read live rather than cached once: a scheme change repaints it.
            if (string.Equals(mode, "RTTY", StringComparison.OrdinalIgnoreCase)) return ThemeManager.Brush("EditFieldBg");
            if (string.Equals(mode, "AM", StringComparison.OrdinalIgnoreCase)) return AmLit;
            if (string.Equals(mode, "FM", StringComparison.OrdinalIgnoreCase)) return FmLit;
            return SsbLit;   // SSB, and anything the radio reports that the panel does not know
        }

        /// <summary>
        /// The colour every lit button's TEXT wears for this mode - the counterpart to BrushForMode,
        /// since a colour bright enough to read well itself does not always leave white legible on it.
        /// </summary>
        private System.Windows.Media.Brush TextBrushForMode(string mode)
        {
            if (string.Equals(mode, "RTTY", StringComparison.OrdinalIgnoreCase))
                return (System.Windows.Media.Brush)FindResource("TextBrush");
            if (string.Equals(mode, "AM", StringComparison.OrdinalIgnoreCase))
                return System.Windows.Media.Brushes.Black;
            return System.Windows.Media.Brushes.White;
        }

        /// <summary>
        /// The one lamp under the TX/RX label: green while the radio listens, red while it transmits,
        /// dark when there is no radio or the radio does not report which it is doing.
        /// </summary>
        private void ShowTxRx(bool? transmitting)
        {
            if (transmitting == true) TxRxLamp.Background = TxLit;
            else if (transmitting == false) TxRxLamp.Background = RxLit;
            else TxRxLamp.Background = (System.Windows.Media.Brush)FindResource("ButtonBg");

            // With the window a fixed size there is no room for a line of explanation, so the label
            // itself carries it: a dark lamp over "NO RADIO" says why nothing in the panel answers.
            //
            // The label is three runs, not one string, so that each word wears its own state's
            // colour - TX in the same red the lamp goes when transmitting, RX in the same green it
            // goes when listening. The words are coloured always, not only when that state is
            // current: they are a key to the lamp, and a key that only appears once you already
            // know what the colour means is no key at all. Reusing TxLit/RxLit rather than a second
            // pair of literals is what keeps the two agreeing after anyone retunes either.
            if (_rigOnline)
            {
                TxWord.Text = "TX";
                TxRxSlash.Text = "/";
                RxWord.Text = "RX";

                // NOT TxLit/RxLit THEMSELVES - a colour that READS as them. See WordThatReadsAs.
                TxWord.Foreground = WordThatReadsAs(TxLitColor);
                RxWord.Foreground = WordThatReadsAs(RxLitColor);

                // Only the slash follows the theme - see below for why it is a resource reference.
                TxRxSlash.SetResourceReference(Run.ForegroundProperty, "TextBrush");
            }
            else
            {
                // AND IT SAYS IT IN RED. A dark lamp is the absence of something, which is easy to
                // look straight past; the words in the theme's own red are not. Emptying the other
                // two runs rather than hiding them keeps the lamp exactly as wide as whichever
                // wording is showing, which is the whole reason the label and lamp share a stack.
                TxWord.Text = "NO RADIO";
                TxRxSlash.Text = string.Empty;
                RxWord.Text = string.Empty;

                // SetResourceReference rather than a brush taken once: the panel is open across
                // scheme changes, and a colour copied out of the palette would keep the old
                // scheme's red.
                TxWord.SetResourceReference(Run.ForegroundProperty, "Danger");
            }
        }

        // ---- the operator presses something ------------------------------------------------

        private void BandButton_Click(object sender, RoutedEventArgs e)
        {
            var button = (ToggleButton)sender;
            var band = button.Tag as RadioBandPreset;

            // The press itself must not light the button: only the radio's own answer does. Put the
            // lamp back the way the radio last left it and let the reply move it.
            button.IsChecked = ReferenceEquals(band, _currentBand);

            if (band == null) return;

            // THE BAND BUTTON WORKS LIKE THE IC-7610's (his request): it goes to where the radio last
            // was on that band - frequency AND mode - and pressing the button of the band the radio is
            // already on steps to the next of that band's three memories. During a WWFF / COTA
            // activation the activity's own frequencies still win, as before.
            if (_main.ActivityFrequencySet == null)
            {
                _main.TurnSplitOffIfOn();
                bool sameBand = ReferenceEquals(band, _currentBand);
                var slot = sameBand ? BandStackMemory.Next(band) : BandStackMemory.Latest(band);
                if (slot == null) return;

                string recallMode = slot.Mode;
                double recallKhz = slot.Khz;
                // 30m has no phone by band plan: a phone memory there goes to its CW frequency instead.
                if (string.Equals(band.Name, "30m", StringComparison.OrdinalIgnoreCase)
                    && (recallMode == "SSB" || recallMode == "AM" || recallMode == "FM"))
                {
                    recallMode = "CW";
                    recallKhz = band.CwKhz;
                }

                string recallSend = recallMode, recallWidth = null;
                if (recallMode == "RTTY" && MainWindow.RttyByAfsk())
                {
                    recallSend = "LSB";
                    recallWidth = "RTTY";
                    if (slot.FromRttyPreset) recallKhz += 2.125;   // the Options frequency is the signal, the dial sits above it
                }

                // With AFSK the radio reports RTTY as SSB (it is on LSB), so the mode the panel is
                // really on is RTTY while the decoder makes it so - compared as SSB, an SSB memory
                // recalled from AFSK RTTY left the decoder open and the memory was saved back as RTTY.
                string panelMode = RttyOverSsb ? "RTTY" : _mode;
                if (!string.Equals(recallMode, panelMode, StringComparison.OrdinalIgnoreCase))
                {
                    _mode = recallMode;
                    if (IsHfMode(recallMode)) _lastHfMode = recallMode;
                    _main.FollowPanelMode(recallMode);
                }

                BandStackMemory.WaitForArrival(_rigKhz, recallKhz);
                RefreshMemoryNumbers();
                _main.TuneRadioToKhz(recallKhz, recallSend, recallWidth);
                return;
            }

            // 30m has no SSB by international band plan - pressing its button always asks for CW,
            // whatever mode the panel was on, rather than repeating whatever the operator was last
            // doing on a band that allows it. Every other band keeps the panel's current mode.
            string mode = string.Equals(band.Name, "30m", StringComparison.OrdinalIgnoreCase) ? "CW" : _mode;

            // FM AND AM DO NOT CARRY OVER TO HF (his call, 2026-09-30). The band buttons send the radio
            // to the SSB/CW part of the band, where FM has no business - he pressed 40m straight after a
            // Sukkot FM session and landed on 7130 in FM. On 160m-10m the radio goes back to the last of
            // SSB/CW/RTTY it was on (SSB if none yet), at that mode's frequency - the WWFF one during an
            // activation. 6m and up keep FM: it is normal there, and Sukkot is worked that way.
            bool hf = band.HighKhz <= 30000;
            if (hf && !IsHfMode(mode)) mode = _lastHfMode;

            // A new band, a new conversation: whatever the other VFO was doing on the old band says
            // nothing about this one, so split goes back OFF before the radio moves (his request).
            _main.TurnSplitOffIfOn();
            _main.TuneRadioToKhz(band.FrequencyFor(mode, _main.ActivityFrequencySet), mode);
        }

        private void ModeButton_Click(object sender, RoutedEventArgs e)
        {
            var button = (ToggleButton)sender;
            string mode = (string)button.Tag;

            button.IsChecked = _rigOnline && string.Equals(mode, _mode, StringComparison.OrdinalIgnoreCase);

            // SSB PRESSED WHILE THE RADIO IS ALREADY ON SSB SWAPS USB AND LSB (his request), on the same
            // frequency. Not while AFSK RTTY is on (the radio is on LSB then): that press means "leave
            // RTTY for SSB", as before.
            string swapTo = null;
            if (_rigOnline && mode == "SSB" && !RttyOverSsb
                && string.Equals(_mode, "SSB", StringComparison.OrdinalIgnoreCase))
            {
                if (SsbSide == "U") swapTo = "LSB";
                else if (SsbSide == "L") swapTo = "USB";
            }
            if (swapTo != null)
            {
                if (_rigKhz > 0) _main.TuneRadioToKhz(_rigKhz, swapTo);
                return;
            }

            // A new mode on the main band leaves the other band behind in the old one, so split goes
            // OFF first, the same as for a band button (his request).
            _main.TurnSplitOffIfOn();

            _mode = mode;
            if (IsHfMode(mode)) _lastHfMode = mode.ToUpperInvariant();

            // RTTY opens the RTTY decoder and any other mode shuts it (his request, 2026-10-22).
            _main.FollowPanelMode(mode);

            // A MODE BUTTON CHANGES THE MODE AND NOTHING ELSE (his request, like the IC-7610): the radio
            // stays on the frequency it is on. During a WWFF / COTA activation the band's activity
            // frequency for that mode still applies, as before.
            bool hasOwnFrequency = string.Equals(mode, "SSB", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, "RTTY", StringComparison.OrdinalIgnoreCase);
            bool activity = _main.ActivityFrequencySet != null;
            double khz = activity && hasOwnFrequency && _currentBand != null ? _currentBand.FrequencyFor(mode, _main.ActivityFrequencySet) : _rigKhz;
            if (khz <= 0) return;

            // AFSK (his request, 2026-10-23): the tones come from the sound card, so the radio goes to LSB,
            // not its RTTY mode. The dial 2.125 kHz above the band's RTTY frequency, so a station there
            // sits on the 2125 Hz line - the same place the RTTY mode would show it.
            // And the RTTY span on the radio's scope, as with FSK - not the SSB one LSB would bring.
            string sendMode = mode, widthColumn = null;
            if (string.Equals(mode, "RTTY", StringComparison.OrdinalIgnoreCase) && MainWindow.RttyByAfsk())
            {
                sendMode = "LSB";
                widthColumn = "RTTY";
                if (activity && _currentBand != null) khz += 2.125;
            }

            // The new mode goes into the band's memory now, not when the radio next reports it - leaving
            // the band a moment later must not lose it. For a moment after, the radio's reports (still
            // the old mode until it has switched) are not taken into the memory.
            if (!activity && _currentBand != null && _rigKhz > 0)
            {
                BandStackMemory.Remember(_currentBand, _rigKhz, mode);
                BandStackMemory.PauseObserving(1500);
            }

            _main.TuneRadioToKhz(khz, sendMode, widthColumn);
        }

        // The gear beside the frequency box. What a band button sends the radio to is set on the
        // panel's own page in Options, so the gear opens Options already on that page rather than
        // leaving the operator to find it in the list.
        private void PanelSettingsBtn_Click(object sender, RoutedEventArgs e)
        {
            _main.OpenOptionsOnRadioPanelPage();
        }

        // ---- only a frequency can be typed into the box ------------------------------------
        //
        // Digits and one decimal point, nothing else: no letters, no spaces, no second point. The
        // check is made on what the box WOULD hold after the keystroke, so it also refuses a point
        // pasted or typed into the middle of a number that already has one.

        private void TB_Frequency_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            StartTypingIfShowingRadio();
            e.Handled = !StaysAFrequency(e.Text);
        }

        /// <summary>
        /// The first character typed (or pasted) empties the box, so the operator types the new
        /// frequency into an empty field instead of editing the radio's reading.
        /// </summary>
        private void StartTypingIfShowingRadio()
        {
            if (!_boxShowsRadio) return;

            _boxShowsRadio = false;
            TB_Frequency.Clear();
        }

        private void TB_Frequency_Pasting(object sender, DataObjectPastingEventArgs e)
        {
            string pasted = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                ? (string)e.DataObject.GetData(DataFormats.UnicodeText)
                : null;

            StartTypingIfShowingRadio();
            if (pasted == null || !StaysAFrequency(pasted)) e.CancelCommand();
        }

        private bool StaysAFrequency(string typed)
        {
            string text = TB_Frequency.Text ?? string.Empty;
            int start = TB_Frequency.SelectionStart;
            int length = TB_Frequency.SelectionLength;

            if (start > text.Length) start = text.Length;
            if (start + length > text.Length) length = text.Length - start;

            string after = text.Substring(0, start) + typed + text.Substring(start + length);
            return System.Text.RegularExpressions.Regex.IsMatch(after, @"^[0-9]*\.?[0-9]*$");
        }

        // ---- the wheel tunes ---------------------------------------------------------------
        //
        // A notch of the wheel over the box moves the radio one kHz, up or down. What that means for
        // an odd frequency, and for a fast spin, is decided in FrequencyWheel - the LED on the main
        // window turns the wheel through the same class, so the two behave identically.
        private readonly FrequencyWheel _wheel = new FrequencyWheel();

        private void TB_Frequency_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (!_rigOnline) return;   // nothing to tune: leave the wheel to whatever else wants it

            // Chase DX with split on: the wheel is locked, so the listening frequency is not moved by mistake.
            if (_main.WheelLockedForChaseDx()) { e.Handled = true; return; }

            _zonePointerX = e.GetPosition(TB_Frequency).X;

            // Inside the band and no further: the edges of whatever band the radio is in now.
            var band = RadioPanelPresets.BandFor(_rigKhz);
            double lowKhz = band != null ? band.LowKhz : 0;
            double highKhz = band != null ? band.HighKhz : 0;

            double? target = _wheel.Next(_rigKhz, e.Delta,
                                         StepUnderPointer(_zonePointerX.Value), lowKhz, highKhz);
            if (target == null) return;

            e.Handled = true;   // the radio is being tuned: the wheel belongs to us for this notch

            // I am DX with split on: the wheel stops at the From..To listening range.
            target = _main.LimitWheelForIAmDx(target.Value);

            // The box follows the radio again, and no mode is named: turning the dial is not a
            // request to change from data to SSB.
            _boxShowsRadio = true;
            TB_Frequency.Text = RadioText(target.Value);
            ShowWheelZone();   // the digits just moved under the pointer; the band moves with them

            // QueueWheelTune, not TuneRadioToKhz: the wheel's path writes the frequency and nothing
            // else - no mode, no readback poll - and sends at most one command per 50 ms however fast
            // the wheel is spun.
            _main.QueueWheelTune(target.Value);
        }

        /// <summary>
        /// The radio's frequency as the box shows it: 7.157.030 - a point after the MHz and one after
        /// the kHz, the same as the LED on the main window (his request, 2026-12-04: the LED had the
        /// point after the MHz and this box did not). This is only how the READING is written. What
        /// is typed into the box is still kHz with one point, and the box is emptied at the first
        /// key, so a reading is never edited or read back as a number.
        /// </summary>
        private static string RadioText(double khz)
        {
            long hz = (long)Math.Round(khz * 1000.0);
            return (hz / 1000000).ToString(CultureInfo.InvariantCulture) + "."
                 + (hz / 1000 % 1000).ToString("D3", CultureInfo.InvariantCulture) + "."
                 + (hz % 1000).ToString("D3", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// x of the LAST point in the box - the one after the kHz - or null when there is not one on
        /// show. This is the one line that divides the kHz digits from the fraction: the wheel's step
        /// and the band that marks it both read it here, so what is lit is exactly what would move.
        /// The last one, because a reading has a point after the MHz as well (RadioText).
        /// </summary>
        private double? DotSplitX()
        {
            try
            {
                int dot = (TB_Frequency.Text ?? string.Empty).LastIndexOf('.');
                if (dot < 0) return null;

                return TB_Frequency.GetRectFromCharacterIndex(dot).Right;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return null;
        }

        /// <summary>
        /// 1 kHz with the pointer over the kHz digits, 0.1 kHz once it is past the decimal point -
        /// the box is read the way the radio's own dial is: the digit you are pointing at is the one
        /// that moves.
        /// </summary>
        private double StepUnderPointer(double x)
        {
            double? split = DotSplitX();
            return split != null && x > split.Value ? 0.1 : 1.0;
        }

        // ── WHICH HALF THE WHEEL WOULD MOVE ─────────────────────────────────────
        //
        // The step depends on where the pointer is, and nothing said so: the operator had to roll the
        // wheel to find out which half he was on. So the half under the pointer wears the yellow the
        // box itself used to wear - it lights while the mouse is over the box and goes out when the
        // mouse leaves, and it is the answer to "what does one notch do from here" before the notch.

        // Where the pointer was last seen inside the box, in the box's own coordinates, or null when
        // the mouse is not over it. Kept because the digits move under a still mouse: a reading comes
        // in from the radio, the text is re-centred, and the band has to be redrawn over what is now
        // standing there.
        private double? _zonePointerX;

        private void TB_Frequency_MouseMove(object sender, MouseEventArgs e)
        {
            _zonePointerX = e.GetPosition(TB_Frequency).X;
            ShowWheelZone();
        }

        private void TB_Frequency_MouseLeave(object sender, MouseEventArgs e)
        {
            _zonePointerX = null;
            ShowWheelZone();
        }

        /// <summary>
        /// Paints the band over the half of the number a notch of the wheel would move: the kHz
        /// digits with the pointer left of the point, the fraction with it right of the point.
        /// </summary>
        private void ShowWheelZone()
        {
            if (_zonePointerX == null || !_rigOnline || !TB_Frequency.IsEnabled || WheelLocked)
            {
                FreqZoneMark.Visibility = Visibility.Collapsed;
                return;
            }

            try
            {
                string text = TB_Frequency.Text ?? string.Empty;
                if (text.Length == 0)
                {
                    FreqZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                // The text may have been set a moment ago, in this same call stack: without this the
                // character rectangles are still the ones of the frequency before last.
                TB_Frequency.UpdateLayout();

                Rect first = TB_Frequency.GetRectFromCharacterIndex(0);
                Rect last = TB_Frequency.GetRectFromCharacterIndex(text.Length - 1, true);
                if (first.IsEmpty || last.IsEmpty)
                {
                    FreqZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                // No point on show means the whole box is the one step there is, so the whole number
                // lights rather than half of a division that is not there.
                double? split = DotSplitX();
                bool fraction = split != null && _zonePointerX.Value > split.Value;

                double left = fraction ? split.Value : first.Left;
                double right = split == null ? last.Right : (fraction ? last.Right : split.Value);

                if (right - left <= 0)
                {
                    FreqZoneMark.Visibility = Visibility.Collapsed;
                    return;
                }

                Canvas.SetLeft(FreqZoneMark, left);
                Canvas.SetTop(FreqZoneMark, first.Top);
                FreqZoneMark.Width = right - left;
                FreqZoneMark.Height = first.Height;
                FreqZoneMark.Visibility = Visibility.Visible;
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                FreqZoneMark.Visibility = Visibility.Collapsed;
            }
        }

        private void TB_Frequency_KeyDown(object sender, KeyEventArgs e)
        {
            if ((e.Key == Key.Back || e.Key == Key.Delete) && _boxShowsRadio)
            {
                StartTypingIfShowingRadio();
                e.Handled = true;
                return;
            }

            if (e.Key != Key.Enter) return;
            e.Handled = true;

            string typed = (TB_Frequency.Text ?? string.Empty).Trim();
            // Nothing but digits and one point can be in the box, so the only things left that do
            // not parse are an empty box or a bare point. Neither is a frequency; neither is worth a
            // message either.
            if (!double.TryParse(typed, NumberStyles.Float, CultureInfo.InvariantCulture, out double khz) || khz <= 0)
                return;

            // Handed back to the radio: from here the box follows the reading again, which is also
            // how the operator sees that the radio actually went where it was sent.
            _boxShowsRadio = true;
            _main.TuneRadioToKhz(khz, _mode);
        }

        /// <summary>
        /// Leaving the box without pressing Enter abandons what was typed: the radio was not moved,
        /// so the box goes back to showing where the radio actually is.
        /// </summary>
        private void TB_Frequency_LostFocus(object sender, RoutedEventArgs e)
        {
            _boxShowsRadio = true;
            ShowRigState(_rigOnline, _rigKhz, _mode);
        }
    }
}
