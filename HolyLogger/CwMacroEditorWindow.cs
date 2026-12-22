using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HolyLogger
{
    /// <summary>
    /// EVERY MACRO IN ONE PLACE.
    ///
    /// They could always be written one at a time, by right-clicking the button - and they still can,
    /// which is the quickest way to fix one during a contest. What that never showed was the SET: which
    /// key holds what, whether the Run and Search-and-Pounce versions of a key still say the same kind
    /// of thing, and which of the twelve are still empty. This window is the set, laid out as it is
    /// used: one row per key.
    ///
    /// TWO TABLES, BECAUSE THEY ARE TWO DIFFERENT THINGS. The twelve keyer buttons are the contest set
    /// and have two versions of every text. The four Msg buttons on the main window are for ordinary
    /// working and have one each. Putting them in one grid would have meant two empty cells on every
    /// one of those four rows and a column heading that lied about them.
    ///
    /// THE NAME IS SHARED BY BOTH BANKS, and the macros are not - see RefreshButtonFace on the keyer
    /// for why. Nothing is written until OK, so a man can look through the lot and change his mind.
    /// </summary>
    internal class CwMacroEditorWindow : Window
    {
        // TAKEN FROM THE KEYER, not written out again. Two copies of the same twelve meant that
        // changing one of them made this window throw as it opened - the arrays it fills come
        // from the keyer and are the keyer's length.
        private const int KeyerButtons = CwKeyboardWindow.ButtonCount;
        private const int MsgButtons = 4;

        private readonly TextBox[] _labels = new TextBox[KeyerButtons];
        private readonly TextBox[] _run = new TextBox[KeyerButtons];
        private readonly TextBox[] _sp = new TextBox[KeyerButtons];

        // THE OFF SET: the everyday keyer's own twelve, with names of their own. Run and S&P are the
        // contest pair and share their names; this one is what the same twelve keys hold when the bar
        // says Off, and it has nothing to do with a contest exchange.
        private readonly TextBox[] _offLabels = new TextBox[KeyerButtons];
        private readonly TextBox[] _off = new TextBox[KeyerButtons];

        private readonly TextBox[] _msgLabels = new TextBox[MsgButtons];
        private readonly TextBox[] _msgTexts = new TextBox[MsgButtons];

        // The same four keys' Answer set - see BuildMsgTable.
        private readonly TextBox[] _ansLabels = new TextBox[MsgButtons];
        private readonly TextBox[] _ansTexts = new TextBox[MsgButtons];

        private TextBox _qrlText;
        private CheckBox _qrlOn;
        private CheckBox _shortNumbers;

        // The shortcuts frame on the right, and the macro box a click on a shortcut goes into.
        private const double ShortcutsWidth = 470;
        private TextBox _lastMacroBox;

        private readonly Func<int, string> _getMsgText;
        private readonly Action<int, string> _setMsgText;

        // THE SETUP WIZARD'S TOUR of this window (MainWindow, the Macro Buttons step) lights these.
        internal FrameworkElement WizFolders, WizKeyerTable, WizMsgTable, WizShortcuts, WizQrl, WizSave, WizStandard, WizRepeat;
        internal FrameworkElement WizShortNumbers => _shortNumbers;

        internal CwMacroEditorWindow(Window owner, Func<int, string> getMsgText, Action<int, string> setMsgText)
        {
            _getMsgText = getMsgText;
            _setMsgText = setMsgText;

            Title = "CW Macros";
            Owner = owner;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SizeToContent = SizeToContent.Height;
            // WIDE ENOUGH FOR THE LONGEST MACRO ANYBODY WRITES, and no wider. "CQ TEST {MYCALL}
            // {MYCALL} TEST" is thirty characters, which is what a macro box holds at this size -
            // and there are four of them now: the everyday set's one, and the contest pair's two,
            // with a name box in front of each set. A box that showed half a macro was the first
            // thing the operator said about the new layout.
            // AND NEVER NARROWER THAN WHAT IS IN IT, counted from the layout rather than measured.
            //
            // Measuring was tried and it is wrong here: with SizeToContent the wrapping heading over
            // the table reports the width of its whole sentence UNWRAPPED, so the window came up as
            // wide as two screens side by side. The sum below is the one that matters and it is short:
            // the key column, the General frame, the gap, and the Contest frame, plus the window's own
            // margins.
            //
            //   key 40 + gap 6 + (96 + 280 + 20) + gap 12 + (96 + 280 + 280 + 20) + margins 50
            //
            // ONE WIDTH, AND IT IS NOT A CHOICE. Everything across this window is fixed - the key
            // column, four macro boxes, three name boxes and two frames - so there is exactly one
            // width that shows all of it, and nothing to be gained by dragging it wider: the boxes do
            // not grow, only the empty space between them does.
            //
            // The floor and the ceiling are the same number, so a size restored from an earlier
            // session cannot bring back a window spread across two screens. The height is still his,
            // and still remembered.
            //
            // PLUS THE SHORTCUTS FRAME on the right (his request, 2026-11-27: the list the one-message editor
            // shows was missing here): ShortcutsWidth more.
            Width = 1184 + ShortcutsWidth;
            MinWidth = 1184 + ShortcutsWidth;
            MaxWidth = 1184 + ShortcutsWidth;
            SetResourceReference(BackgroundProperty, "WindowBg");
            CwKeyboardWindow.UseBigTooltips(this);

            // A FIXED WIDTH FOR THE TABLES, 1119 - what they had with the scroll bar showing. Once the
            // window fitted without one, the panel grew by the bar's width, the right-aligned Contest frame
            // moved with it and the answer frame below no longer ended on the same line (measured).
            var stack = new StackPanel
            {
                Width = 1119,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            // The folders first - the tables below are read from the active one (see InitFolders).
            InitFolders();
            // THE KEYER TABLE ON TOP: its green "standard contest texts" button hangs below it, and since the
            // Macro buttons heading came up beside it (2026-12-01) that heading lay over the button and took
            // its clicks (measured: the heading's TextBlock was hit at the button's centre).
            var keyerTable = BuildKeyerTable();
            WizKeyerTable = keyerTable as FrameworkElement;
            Panel.SetZIndex(keyerTable, 1);
            stack.Children.Add(keyerTable);
            stack.Children.Add(BuildMsgTable());
            WizMsgTable = stack.Children[stack.Children.Count - 1] as FrameworkElement;
            LoadColorsIntoBoxes();   // each macro's key colour, onto the boxes just built (MacroColors)

            // THE MACRO SET'S FRAME (his request, 2026-12-01): the tabs' line goes on down the left,
            // the bottom and the right, round all the tables, as a folder does. Built in the 16 margin
            // the tables had, so they stay where they were and the window keeps its size:
            // 8 outside + 2 line + 6 inside = 16.
            // Filled with the shown set's colour, the same as its tab (his request, 2026-12-01) - see RefreshFolderBar.
            var setFrame = _setFrame = new Border
            {
                Child = stack,
                BorderBrush = FolderLineBrush,
                // ITS OWN TOP LINE NOW, so the top-right corner rounds like the other three (his screenshot,
                // 2026-12-01 - the tabs' line met the side square). Pulled up 2 under the tabs: the tabs
                // stand on it, and the shown one, drawn over it, hides it as before.
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(0, 6, 6, 6),
                Padding = new Thickness(6, 8, 6, 6),
                Margin = new Thickness(0, -2, 0, 0)
            };
            var setPanel = new StackPanel
            {
                Margin = new Thickness(8, 16, 8, 8),
                Width = 1119 + 16,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var folderBar = BuildFolderBar();
            WizFolders = folderBar as FrameworkElement;
            Panel.SetZIndex(folderBar, 1);
            setPanel.Children.Add(folderBar);
            setPanel.Children.Add(setFrame);
            // Save and Cancel are in the right column now, at its foot - see below.

            // THE SHORTCUTS, CLICKED IN (his request, 2026-11-27). The same list and the same click as the
            // one-message editor (MainWindow.BuildCwMacroLegend): a click puts the shortcut into the macro
            // box he was last in, at its cursor. Only a macro box counts - a NAME box is written on the
            // keycap, and a shortcut there would show as "{CALL}" on the key.
            PreviewGotKeyboardFocus += (s, e) =>
            {
                var box = e.NewFocus as TextBox;
                if (box != null && box.MaxLength == MacroLength) _lastMacroBox = box;
                ShowSends(box != null && box.MaxLength == MacroLength ? box : null);
            };
            // ESC AND ENTER END THE EDITING OF A BOX, AND NEVER CLOSE THE WINDOW (his requests, 2026-12-01): the
            // caret leaves the box, what he typed stays. Elsewhere Esc does nothing, and Enter on a focused
            // button still presses it.
            PreviewKeyDown += (s, e) =>
            {
                bool esc = e.Key == System.Windows.Input.Key.Escape;
                bool enter = e.Key == System.Windows.Input.Key.Enter || e.Key == System.Windows.Input.Key.Return;
                if (!esc && !enter) return;
                bool inBox = System.Windows.Input.Keyboard.FocusedElement is TextBox;
                if (!inBox && !esc) return;
                e.Handled = true;
                if (inBox)
                {
                    if (esc && ReferenceEquals(System.Windows.Input.Keyboard.FocusedElement, _tabNameBox)) _tabNameUndo = true;
                    System.Windows.Input.Keyboard.ClearFocus();
                    ShowSends(null);
                }
            };
            PreviewLostKeyboardFocus += (s, e) =>
            {
                if (e.NewFocus == null || !(e.NewFocus is TextBox) || ((TextBox)e.NewFocus).MaxLength != MacroLength)
                    ShowSends(null);
            };
            // The sets as they stand in this window - a set added a moment ago, not yet saved, is offered too.
            var shortcutsFrame = BuildShortcutsFrame(() => _lastMacroBox,
                                                     () => _book.Folders.ConvertAll(f => f.Name),
                                                     BuildShortNumbers());
            shortcutsFrame.VerticalAlignment = VerticalAlignment.Top;
            WizShortcuts = shortcutsFrame as FrameworkElement;
            shortcutsFrame.Margin = new Thickness(0, 16, 0, 0);
            // ITS BLUE LINE LEVEL WITH THE MACRO SET FRAME'S TOP LINE (his choice, 2026-12-01; until then its
            // top was on the General and Contest frames' top, 2026-11-27). The "Shortcuts" caption then stands
            // up beside the tabs. Taken from where both lines really land - the Shortcuts line sits under its
            // caption, the set frame's under the tabs and the Name box.
            var shortcutsLine = (FrameworkElement)((Grid)shortcutsFrame).Children[0];
            stack.LayoutUpdated += (s, e) =>
            {
                if (_setFrame == null || !_setFrame.IsVisible || !shortcutsLine.IsVisible) return;
                double lineInFrame = shortcutsLine.TranslatePoint(new Point(0, 0), shortcutsFrame).Y;
                double top = _setFrame.TranslatePoint(new Point(0, 0), setPanel).Y + setPanel.Margin.Top - lineInFrame;
                if (Math.Abs(shortcutsFrame.Margin.Top - top) > 0.5) shortcutsFrame.Margin = new Thickness(0, top, 0, 0);
            };

            // THE RIGHT COLUMN: the Shortcuts, and under them the QRL question (his hint, 2026-12-01 - it sat
            // under the two Macro sets and made the window a row taller while this room stood empty).
            var qrl = (FrameworkElement)BuildQrlSection();
            WizQrl = qrl;
            qrl.Margin = new Thickness(0, 14, 0, 0);
            // THE ROOM OF SAVE AND CANCEL KEPT FREE at the foot (40 and a gap): they stand in the same column, and
            // one more shortcut line put the QRL row under them (measured, 2026-12-13). The window grows instead.
            var rightTop = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 0, 0, 48) };
            rightTop.Children.Add(shortcutsFrame);
            rightTop.Children.Add(qrl);

            // SAVE AND CANCEL AT THE FOOT OF THE RIGHT COLUMN (his request, 2026-12-01): that corner was
            // empty, and the row they had under the tables made the window taller than a 1080 screen.
            // Their bottom on the bottom of the last Macro frame - the column ends 16 up, as the tables do.
            var saveCancel = (FrameworkElement)BuildButtons();
            WizSave = saveCancel;
            saveCancel.Margin = new Thickness(0);
            saveCancel.VerticalAlignment = VerticalAlignment.Bottom;

            var rightColumn = new Grid
            {
                Width = ShortcutsWidth - 16,
                Margin = new Thickness(0, 0, 16, 16)
            };
            rightColumn.Children.Add(rightTop);
            rightColumn.Children.Add(saveCancel);

            // DOCKED, NOT A GRID. In a two-column Grid here the tables came out 2156 wide - the wrapping
            // heading over them stretched to its whole sentence and pushed the shortcuts off the window (his
            // screen, 2026-11-27). Docked on the right, the tables keep the 1136 they always had: measured on
            // the real window in a test program (build/uiharness/MacroWin.cs).
            var both = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(rightColumn, Dock.Right);
            both.Children.Add(rightColumn);
            both.Children.Add(setPanel);

            // Grows to its content but never past the screen - the same rule the keyer's settings window
            // works by, and with twenty-eight rows in here it is not a theoretical one.
            Content = new ScrollViewer
            {
                Content = both,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = Math.Max(400, SystemParameters.WorkArea.Height - 120),
                // AT THE TOP, not centred (his screenshot, 2026-12-01): a remembered window height taller
                // than this cap left an empty band above the first line.
                VerticalAlignment = VerticalAlignment.Top
            };

            WindowBounds.Attach(this, "CwMacroEditor");

            // AND ITS SIZE IS REMEMBERED AGAIN, as it is for every other window here. It was forced
            // to a fixed width for a while, which threw away a size the operator had set himself -
            // the cure for a two-screen window I had caused, and worse than the disease. The floor
            // above is what stops that happening: too narrow is refused, too wide is his business.
        }

        private static TextBlock Heading(string text, int column, int row)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 10, 6),
                VerticalAlignment = VerticalAlignment.Center
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Grid.SetColumn(block, column);
            Grid.SetRow(block, row);

            return block;
        }

        // THE KEY DRAWN AS A KEY (his request, 2026-12-01): a small keycap - light grey top, darker edge,
        // a thicker lip at the bottom - with the key's name on it. Fixed colours: it is a picture of a
        // keyboard key and looks the same in every scheme. 30 + 4 is narrower than the "Key" heading, so the
        // Key column keeps its width and nothing to its right moves (measured in a test program).
        // THE KEY HE SHOWED (2026-12-01): flat, like a keyboard icon - a white top, light grey sides
        // that show more on the right and at the bottom, a thin dark outline. No gradients, no shadow.
        private static readonly Brush KeycapTop = FrozenColor(0xF8, 0xF8, 0xF8);
        private static readonly Brush KeycapSkirt = FrozenColor(0xD2, 0xD2, 0xD2);
        private static readonly Brush KeycapRim = FrozenColor(0xA6, 0xA6, 0xA6);
        private static readonly Brush KeycapEdge = FrozenColor(0x5C, 0x5C, 0x5C);

        private static Brush KeycapBrush(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
        {
            var brush = new LinearGradientBrush(Color.FromRgb(r1, g1, b1), Color.FromRgb(r2, g2, b2), 90);
            brush.Freeze();
            return brush;
        }

        private static Brush FrozenColor(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private static TextBlock KeyName(string text, int row)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 10, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Grid.SetColumn(block, 0);
            Grid.SetRow(block, row);

            return block;
        }

        // Only the ; and ' rows wear it (his request, 2026-12-01) - the F-keys keep their plain names.
        private static Border KeyCapName(string text, int row)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black,
                // The ; sits low in its own line, so it goes up a few more (his request, 2026-12-01).
                Margin = new Thickness(0, text == ";" ? -6 : -2, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            // MORE LIKE A REAL KEY (his request, 2026-12-01): a dark skirt round a lighter dished top. The
            // skirt shows thin at the top and sides and thick at the bottom - the key's front face - and
            // the top is lit from above, white fading to grey, with a faint shadow under the whole key.
            var face = new Border
            {
                Background = KeycapTop,
                BorderBrush = KeycapRim,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2),
                SnapsToDevicePixels = true,
                Child = block
            };

            var cap = new Border
            {
                Width = 30,
                Height = RowHeight - 4,     // 26 cut the tail off the ; and showed it as :
                Background = KeycapSkirt,
                BorderBrush = KeycapEdge,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(3),
                Padding = new Thickness(2, 2, 4, 4),
                Margin = new Thickness(0, 0, 4, 4),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                SnapsToDevicePixels = true,
                Child = face
            };
            Grid.SetColumn(cap, 0);
            Grid.SetRow(cap, row);

            return cap;
        }

        // THE SAME SQUARE KEY in the Button text column of the ; and ' rows (his request, 2026-12-01) -
        // where the F-keys show their blue keys - centred where a blue key stands (the column less the
        // cells' right margin of 10). It was as wide as a blue key; he wants it exactly like the square one.
        private static Border WideKeyCap(string text, int row)
        {
            var cap = KeyCapName(text, row);
            cap.HorizontalAlignment = HorizontalAlignment.Center;
            cap.Margin = new Thickness(0, 0, 10, 4);
            cap.IsHitTestVisible = false;
            return cap;
        }

        // AS LONG AS THE KEYCAP, AND NO LONGER, for the name columns. A macro is as long as it needs
        // to be and is trimmed with an ellipsis on the face - it is read in the tooltip. A NAME that
        // does not fit is a name he cannot read at a glance, which is the only reason it exists.
        //
        // NOT COUNTED IN CHARACTERS ANY MORE. Ten was the keyer's cap and seven the main window's,
        // and a count can only be wrong in one direction or the other: ten M's do not fit on a key
        // that holds twelve I's. Every name box is MEASURED instead - the word he is typing, in the
        // font that keycap writes in - and refused at the letter that would not fit. See
        // CwKeyboardWindow.HoldToKeycap, which the right-click editor uses for the same job.
        //
        // The keyer's keys are about 77 points of writing at sixteen point; the four on the main
        // window are 36 at eleven.

        // AND THE SAME CEILING ON EVERY MACRO, the four and the twelve alike. Fifty is what one of
        // these boxes shows without scrolling, and it is past what any radio takes in one go anyway -
        // an Icom's CW command holds thirty characters, a Kenwood's twenty-four - so a message longer
        // than this is one the keyer has to break up regardless.
        // Raised from 50 to 100 (his request, 2026-12-16): his answer macro was 65 long, so the full box
        // refused every key, > included. The keyer already sends a long macro in pieces.
        private const int MacroLength = 100;

        private static TextBox Cell(string text, int column, int row, int maxLength = 0)
        {
            var box = new TextBox
            {
                Text = text ?? string.Empty,
                FontSize = 16,
                Margin = new Thickness(0, 0, 10, 4),
                Padding = new Thickness(4, 2, 4, 2),
                MaxLength = maxLength,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(box, column);
            Grid.SetRow(box, row);

            // A MACRO CELL IS HELD TO WHAT A KEYER CAN SEND, exactly as the single-text editor holds
            // its box - typing filtered, a paste cleaned rather than refused. A name is not: it is
            // written on the keycap and never goes near the radio, so it can say whatever he likes.
            if (maxLength == MacroLength)
            {
                MainWindow.CwMacroText.Guard(box);

                // THE BOX HE IS TYPING IN IS PALE YELLOW (his question, 2026-12-08: "how can we give a
                // more clear indication in which text box he is in?"). A whole box in color is seen at
                // a glance where the theme's thin focus line was not; back to white when he leaves.
                box.GotKeyboardFocus += (s, e) => box.Background = TypingBoxBrush;
                box.LostKeyboardFocus += (s, e) => box.ClearValue(Control.BackgroundProperty);
            }

            return box;
        }

        // The hint sits BEHIND the box and takes no mouse, so clicking where it is puts the caret in the
        // box as though it were not there. It goes when anything is typed and comes back when the box is
        // emptied again - which is how he clears a name he no longer wants.
        private static UIElement WithPlaceholder(TextBox box, string placeholder)
        {
            var hint = new TextBlock
            {
                Text = placeholder,
                FontSize = 16,
                FontFamily = new FontFamily("Consolas"),
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                IsHitTestVisible = false,
                Foreground = Brushes.Gray
            };

            // GONE WHILE HE TYPES IN THE BOX (2026-12-07: a click on "Txt 1" changed nothing he could see - the
            // grey hint stayed and the caret hid behind it). Back when he leaves the box still empty.
            TextChangedEventHandler show = (s2, e2) =>
                hint.Visibility = string.IsNullOrEmpty(box.Text) && !box.IsKeyboardFocused ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += show;
            box.GotKeyboardFocus += (s2, e2) => show(box, null);
            box.LostKeyboardFocus += (s2, e2) => show(box, null);
            show(box, null);

            var cell = new Grid();
            Grid.SetColumn(cell, Grid.GetColumn(box));
            Grid.SetRow(cell, Grid.GetRow(box));
            Grid.SetColumn(box, 0);
            Grid.SetRow(box, 0);

            cell.Children.Add(box);
            cell.Children.Add(hint);

            return cell;
        }

        // A NAME BOX DRESSED AS THE KEY IT NAMES (his request, 2026-11-27: "all the button text boxes to look like
        // the button on the keyer"). The keycap of MsgButtonCwStyle (Themes/Controls.xaml) drawn round the box:
        // the cyan face with its thin blue edge, the darker bottom edge of a real key, rounded corners - and
        // the name in the keyer's bold Consolas, centred, so what he types looks as it will on the key. Fixed
        // colours, like the keycap, which is one colour in every scheme. `content` is the box itself, or the
        // box with its placeholder; it hands its place in the grid (and the box its margin) to the keycap.
        private static readonly Brush KeyFaceBrush = FrozenBrush(Color.FromRgb(0x7F, 0xFE, 0xFF));
        private static readonly Brush KeyEdgeBrush = FrozenBrush(Color.FromRgb(0x00, 0xCC, 0xFF));
        private static readonly Brush KeyBottomBrush = FrozenBrush(Color.FromRgb(0x00, 0x99, 0xCC));
        private static readonly Brush TypingBoxBrush = FrozenBrush(Color.FromRgb(0xFF, 0xF5, 0x9D));  // the macro box being typed in
        private static readonly Brush KeyTypingBrush =FrozenBrush(Color.FromRgb(0x0D, 0x47, 0xA1));   // the key being typed on

        private static Brush FrozenBrush(Color colour)
        {
            var brush = new SolidColorBrush(colour);
            brush.Freeze();
            return brush;
        }

        // A NAME KEYCAP WHOSE MACRO SWITCHES MACRO SET (his request, 2026-12-01): the face in the colour of
        // the set it goes to and an arrow at its left, as the key itself will show - followed live while
        // the macro is typed. The sets are read from this window, so a set added here and not yet saved
        // counts. Several macro boxes: the Contest name serves Run and S&P, the first that switches wins.
        private readonly List<Action> _setKeyPainters = new List<Action>();

        private void LinkSetKey(UIElement keycap, TextBox nameBox, params TextBox[] macros)
        {
            var key = keycap as Border;
            var face = key == null ? null : key.Child as Border;
            if (face == null) return;
            var content = face.Child;
            // The grey "Txt 1" hint behind an empty Macro-button name, if this keycap has one.
            var grid = content as Grid;
            var hint = grid != null && grid.Children.Count > 1 ? grid.Children[1] as TextBlock : null;
            var arrow = new TextBlock
            {
                Text = MacroFolders.SwitchArrow.Trim(),
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            var holder = new DockPanel();
            DockPanel.SetDock(arrow, Dock.Left);
            face.Child = null;
            holder.Children.Add(arrow);
            holder.Children.Add(content);
            face.Child = holder;

            Action paint = () =>
            {
                Brush colour = null;
                string goesTo = null;
                foreach (var box in macros)
                {
                    string name = MacroFolders.FolderIn(box.Text);
                    if (name == null) continue;
                    goesTo = name;
                    var f = _book == null ? null : _book.Find(name);
                    colour = f != null ? MacroFolders.BrushOf(f) : KeyFaceBrush;
                    break;
                }
                // His own colour for the first macro first (MacroColors, 2026-12-03) - in Contest the Run one;
                // the S&P one shows on its own square.
                Brush own = macros.Length > 0 ? MacroColors.ToBrush(GetMacroColor(macros[0])) : null;
                face.Background = own ?? colour ?? KeyFaceBrush;
                // White writing on a dark key (2026-12-03), black otherwise - the name, its caret and the arrow.
                Brush writing = MacroColors.IsDark(face.Background) ? Brushes.White : Brushes.Black;
                nameBox.Foreground = writing;
                nameBox.CaretBrush = writing;
                arrow.Foreground = writing;
                arrow.Visibility = colour != null ? Visibility.Visible : Visibility.Collapsed;
                // An empty name shows the set's name, as the key will (and the "Txt 1" hint steps aside).
                bool unnamed = string.IsNullOrEmpty(nameBox.Text);
                arrow.Text = MacroFolders.SwitchArrow.Trim() + (goesTo != null && unnamed ? " " + goesTo : string.Empty);
                if (hint != null) hint.Opacity = goesTo != null ? 0 : 1;
            };
            foreach (var box in macros) box.TextChanged += (s, e) => paint();
            nameBox.TextChanged += (s, e) => paint();
            _setKeyPainters.Add(paint);
            paint();
        }

        // -- WHAT THE BOX WILL SEND, WHILE HE WRITES IT (his request, 2026-12-01) -------------------------
        //
        // A thin "Sends:" strip under the macro box the caret is in - ABOVE it on the lowest row of its frame,
        // where under would hang over the frame's edge (his idea). Worked out again on every keystroke, in the
        // tooltips' colours: what goes on air bold blue, a shortcut with nothing behind it yet plain black
        // (MainWindow.AddCwMacroSends). An adorner, so it covers the row it lies on instead of pushing the
        // table about, and goes when the caret leaves the macro boxes.
        private sealed class SendsAdorner : System.Windows.Documents.Adorner
        {
            internal readonly Border Strip;
            internal readonly TextBlock Text;
            private readonly bool _above;

            internal SendsAdorner(UIElement box, bool above) : base(box)
            {
                _above = above;
                IsHitTestVisible = false;
                Text = new TextBlock { FontSize = 16, Foreground = Brushes.Black, TextWrapping = TextWrapping.NoWrap };
                Strip = new Border
                {
                    Child = Text,
                    Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xFD, 0xE7)),
                    BorderBrush = Brushes.Black,                 // a black frame, his request 2026-12-07 (was light grey)
                    BorderThickness = new Thickness(1.5),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(4, 0, 4, 1)
                };
                AddVisualChild(Strip);
            }

            protected override int VisualChildrenCount { get { return 1; } }
            protected override Visual GetVisualChild(int index) { return Strip; }

            // Seven characters of the box's own writing, after its edge and padding (and the text box's own 2).
            private double SevenCharacters(Control box)
            {
                if (box == null) return 0;
                try
                {
                    var face = new Typeface(box.FontFamily, box.FontStyle, box.FontWeight, box.FontStretch);
                    double text = new FormattedText("0000000", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                                                    face, box.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(box).PixelsPerDip).Width;
                    return Math.Min(box.ActualWidth / 2, box.BorderThickness.Left + box.Padding.Left + 2 + text);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
            }

            protected override Size MeasureOverride(Size constraint)
            {
                Strip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                return AdornedElement.RenderSize;
            }

            protected override Size ArrangeOverride(Size finalSize)
            {
                var box = (FrameworkElement)AdornedElement;
                double h = Strip.DesiredSize.Height;
                // SEVEN CHARACTERS IN FROM THE BOX'S LEFT EDGE (his request, 2026-12-07): starting at the left it
                // hid the whole row under it, and he could not see that row or tell he could click it; from the
                // middle was "too much to the right". About seven characters of the row under it stay in sight.
                double x = SevenCharacters(box as Control);
                double w = Math.Max(Strip.DesiredSize.Width, box.ActualWidth - x);
                Strip.Arrange(new Rect(x, _above ? -h - 1 : box.ActualHeight + 1, w, h));
                return finalSize;
            }
        }

        private SendsAdorner _sends;
        private readonly HashSet<TextBox> _sendsHooked = new HashSet<TextBox>();

        private void ShowSends(TextBox box)
        {
            if (_sends != null)
            {
                var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(_sends.AdornedElement);
                if (layer != null) layer.Remove(_sends);
                _sends = null;
            }
            if (box == null) return;

            var grid = box.Parent as Grid;
            bool lowest = grid != null && Grid.GetRow(box) == grid.RowDefinitions.Count - 1;
            var adornerLayer = System.Windows.Documents.AdornerLayer.GetAdornerLayer(box);
            if (adornerLayer == null) return;

            _sends = new SendsAdorner(box, lowest);
            adornerLayer.Add(_sends);
            FillSends(box);

            if (_sendsHooked.Add(box))
                box.TextChanged += (s, e) => { if (_sends != null && _sends.AdornedElement == box) FillSends(box); };
        }

        private void FillSends(TextBox box)
        {
            var text = _sends.Text;
            text.Inlines.Clear();
            string macro = (box.Text ?? string.Empty).Trim();
            _sends.Visibility = macro.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (macro.Length == 0) return;

            MainWindow main = null;
            foreach (Window w in Application.Current.Windows) { main = w as MainWindow; if (main != null) break; }

            text.Inlines.Add(new System.Windows.Documents.Run("Sends: "));
            // By the tick as it stands here, saved or not.
            bool shortNumbers = _shortNumbers != null && _shortNumbers.IsChecked == true;
            MainWindow.AddCwMacroSends(text.Inlines, macro, main != null ? (Func<string, string>)(m => main.ExpandMacros(m, shortNumbers)) : null);
            _sends.InvalidateMeasure();
            _sends.InvalidateArrange();
        }

        // -- A ROW DRAGGED TO ANOTHER PLACE (his request, 2026-12-01) ------------------------------------
        //
        // Drag a blue key up or down and drop it on another row of the same frame: the whole row goes there
        // - its name and its macro (in Contest the one name with both Run and S&P) - and the rows between
        // close up behind it. Dragged down, they move up one; dragged up, they move down one.
        //
        // FROM THE BLUE KEY, NOT THE MACRO BOX: dragging inside a box already means selecting its text. And
        // only an UP-OR-DOWN drag of half a row starts it, so dragging sideways across a name still selects.
        // The texts move, not the boxes, so everything else that follows a box (the set-switching colour,
        // the length checks) follows by itself. Nothing is kept until Save, so Cancel undoes it.
        private const string RowDragFormat = "HolyLogger.MacroRow";

        private sealed class RowDrag
        {
            public Grid Grid;
            public int From;
        }

        private static int RowAt(Grid grid, double y)
        {
            double top = 0;
            for (int r = 0; r < grid.RowDefinitions.Count; r++)
            {
                top += grid.RowDefinitions[r].ActualHeight;
                if (y < top) return r;
            }
            return -1;
        }

        private static int ColumnAt(Grid grid, double x)
        {
            double left = 0;
            for (int c = 0; c < grid.ColumnDefinitions.Count; c++)
            {
                left += grid.ColumnDefinitions[c].ActualWidth;
                if (x < left) return c;
            }
            return -1;
        }

        // `rows` data rows, starting at grid row 1 (row 0 is the headings). Each array in `columns` is one
        // column's boxes, index 0 = the first data row.
        private static void MakeRowsMovable(Grid grid, int rows, params TextBox[][] columns)
        {
            grid.Background = Brushes.Transparent;   // so the gaps between the boxes take the drop too
            grid.AllowDrop = true;

            // Where the row will land: a red frame round the whole target row.
            var marker = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(-3, -2, 6, 1),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            Grid.SetColumnSpan(marker, Math.Max(1, grid.ColumnDefinitions.Count));
            Panel.SetZIndex(marker, 100);
            grid.Children.Add(marker);

            // THE MOUSE SAYS SO (his request, 2026-12-01: nothing told him the key could be dragged). Over a
            // blue key the pointer is the up-and-down arrow - forced, or the name box inside would show its
            // text-cursor - and the key's tip says what it does. Clicking into the name to type still works.
            for (int k = 0; k < rows; k++)
            {
                FrameworkElement key = columns[0][k];
                while (key != null && key.Parent != grid) key = key.Parent as FrameworkElement;
                if (key == null) continue;
                key.Cursor = System.Windows.Input.Cursors.SizeNS;
                key.ForceCursor = true;
                // AND THAT ITS TEXT CAN BE CHANGED (2026-12-07: he edited it only after being told how - "the
                // program did not give me any hint"). The tip says both, and a click on the key marks the
                // whole text (see the mouse-up below), so he sees it is ready for typing.
                // "Click" and "Drag" in bold (his request, 2026-12-08): the two things he can do, seen first.
                if (key.ToolTip == null)
                {
                    var tip = new TextBlock();
                    tip.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run("Click")));
                    tip.Inlines.Add(new System.Windows.Documents.Run(" to change the text."));
                    tip.Inlines.Add(new System.Windows.Documents.LineBreak());
                    tip.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run("Drag")));
                    tip.Inlines.Add(new System.Windows.Documents.Run(" up or down to move this row."));
                    key.ToolTip = tip;
                }
            }

            Point? start = null;
            int from = -1;
            bool wasInBox = false;   // the press landed in a name box that already had the caret

            // THE TEXTS MOVE WHILE HE DRAGS, not only the red frame (his request, 2026-12-01: a frame
            // moving over texts that stay put "is not intuitive at all"). The texts as they were when the
            // drag began are kept; at each row the mouse passes, the rows are shown as they would be if he
            // let go there - the carried row in its red frame, the others already shifted. Let go outside
            // the frame, or Esc, and they go back as they were.
            string[][] before = null;
            string[][] beforeColor = null;   // each box's key colour travels with its text (MacroColors)
            int shownAt = -1;
            Action<int> arrange = to =>
            {
                if (before == null || to == shownAt) return;
                shownAt = to;
                var order = new List<int>();
                for (int k = 0; k < rows; k++) order.Add(k);
                order.RemoveAt(from);
                order.Insert(to, from);
                for (int c = 0; c < columns.Length; c++)
                    for (int k = 0; k < rows; k++)
                    {
                        if (columns[c][k].Text != before[c][order[k]]) columns[c][k].Text = before[c][order[k]];
                        if (GetMacroColor(columns[c][k]) != beforeColor[c][order[k]]) SetMacroColor(columns[c][k], beforeColor[c][order[k]]);
                    }
                Grid.SetRow(marker, to + 1);
                marker.Visibility = Visibility.Visible;
            };

            grid.PreviewMouseLeftButtonDown += (s, e) =>
            {
                start = null;
                var p = e.GetPosition(grid);
                int r = RowAt(grid, p.Y);
                if (ColumnAt(grid, p.X) == 0 && r >= 1 && r <= rows)
                {
                    start = p;
                    from = r - 1;
                    wasInBox = columns[0][from].IsKeyboardFocused;
                    // THE FRAME AT ONCE, on the press (his request, 2026-12-01) - before any move, so he
                    // sees the row is taken hold of. Gone again if he lets go without dragging.
                    Grid.SetRow(marker, r);
                    marker.Visibility = Visibility.Visible;
                }
            };

            grid.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if (start == null) return;
                start = null;
                marker.Visibility = Visibility.Collapsed;
                // A CLICK, NOT A DRAG: the whole text marked, ready to be typed over - the first click only; a
                // second click in the same box puts the caret where he clicks, as in any text box. After the
                // box's own handling of the click, which would put a bare caret there.
                if (!wasInBox && from >= 0 && from < rows)
                {
                    var box = columns[0][from];
                    grid.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (!box.IsKeyboardFocused) box.Focus();
                        box.SelectAll();
                    }), System.Windows.Threading.DispatcherPriority.Input);
                }
            };

            grid.PreviewMouseMove += (s, e) =>
            {
                if (start == null) return;
                if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed)
                {
                    start = null;
                    marker.Visibility = Visibility.Collapsed;
                    return;
                }
                if (Math.Abs(e.GetPosition(grid).Y - start.Value.Y) < RowHeight / 2.0) return;

                start = null;
                System.Windows.Input.Mouse.Capture(null);   // the name box took the mouse to select text
                before = new string[columns.Length][];
                beforeColor = new string[columns.Length][];
                for (int c = 0; c < columns.Length; c++)
                {
                    before[c] = new string[rows];
                    beforeColor[c] = new string[rows];
                    for (int k = 0; k < rows; k++) { before[c][k] = columns[c][k].Text; beforeColor[c][k] = GetMacroColor(columns[c][k]); }
                }
                shownAt = -1;
                arrange(from);   // the frame round the row he picked up, at once
                var done = DragDrop.DoDragDrop(grid, new DataObject(RowDragFormat, new RowDrag { Grid = grid, From = from }),
                                               DragDropEffects.Move);
                if (done == DragDropEffects.None) arrange(from);   // not dropped here: back as they were
                before = null;
                marker.Visibility = Visibility.Collapsed;
            };

            Func<DragEventArgs, int> target = e =>
            {
                var drag = e.Data.GetData(RowDragFormat) as RowDrag;
                if (drag == null || drag.Grid != grid) return -1;
                int r = RowAt(grid, e.GetPosition(grid).Y);
                return r >= 1 && r <= rows ? r - 1 : -1;
            };

            DragEventHandler over = (s, e) =>
            {
                if (!e.Data.GetDataPresent(RowDragFormat)) return;
                e.Handled = true;   // and the boxes underneath do not take it as text dropped into them
                int to = target(e);
                e.Effects = to >= 0 ? DragDropEffects.Move : DragDropEffects.None;
                // Off the rows (the heading, the ; and ' rows): shown back where it came from.
                arrange(to >= 0 ? to : from);
            };
            grid.PreviewDragEnter += over;
            grid.PreviewDragOver += over;

            grid.PreviewDragLeave += (s, e) =>
            {
                var p = e.GetPosition(grid);
                if (p.X < 0 || p.Y < 0 || p.X >= grid.ActualWidth || p.Y >= grid.ActualHeight)
                    arrange(from);
            };

            // The rows already stand as he sees them; dropping keeps them so.
            grid.PreviewDrop += (s, e) =>
            {
                if (!e.Data.GetDataPresent(RowDragFormat)) return;
                e.Handled = true;
                int to = target(e);
                arrange(to >= 0 ? to : from);
                e.Effects = to >= 0 ? DragDropEffects.Move : DragDropEffects.None;
            };
        }

        // -- THE COLOUR SQUARE BESIDE EACH MACRO BOX (his request, 2026-12-03) - see MacroColors ----------------
        //
        // A small square at the right end of the box, inside it: the key's colour now (the keycap cyan when he
        // has chosen none). Click: the Windows colour picker, the same one the macro sets use. Right-click:
        // back to the standard colour. The colour rides on the box (MacroColor), so dragging a row takes its
        // colour with it, and it is written to the settings with the texts - nothing is kept until Save.
        internal static readonly DependencyProperty MacroColorProperty = DependencyProperty.RegisterAttached(
            "MacroColor", typeof(string), typeof(CwMacroEditorWindow), new PropertyMetadata(null, OnMacroColorChanged));
        private static readonly DependencyProperty ColorSquareProperty = DependencyProperty.RegisterAttached(
            "ColorSquare", typeof(Border), typeof(CwMacroEditorWindow), new PropertyMetadata(null));

        private static string GetMacroColor(TextBox box) { return box == null ? null : (string)box.GetValue(MacroColorProperty); }
        private static void SetMacroColor(TextBox box, string hex) { if (box != null) box.SetValue(MacroColorProperty, string.IsNullOrWhiteSpace(hex) ? null : hex); }

        private static void OnMacroColorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var square = d.GetValue(ColorSquareProperty) as Border;
            if (square != null) PaintSquare(square, e.NewValue as string);
            var window = Window.GetWindow(d) as CwMacroEditorWindow;
            if (window != null) window.RepaintSetKeys();
        }

        private static void PaintSquare(Border square, string hex)
        {
            square.Background = MacroColors.ToBrush(hex) ?? KeyFaceBrush;
        }

        private readonly List<KeyValuePair<TextBox, string>> _colorBoxes = new List<KeyValuePair<TextBox, string>>();
        private string _copiedColor;   // null = nothing copied yet; "" = the standard colour was copied

        private void AddColorSquare(Grid grid, TextBox box, string id)
        {
            box.Padding = new Thickness(box.Padding.Left, box.Padding.Top, 24, box.Padding.Bottom);   // text stops short of it
            var square = new Border
            {
                Width = 16,
                Height = 16,
                CornerRadius = new CornerRadius(3),
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x60, 0x60, 0x60)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                // The cell's own margins (10 right, 4 below) and 4 inside the box's edge.
                Margin = new Thickness(0, 0, 10 + 4, 4),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "The key's color. Click to set or paste one. Right-click to copy it or go back to standard."
            };
            Grid.SetRow(square, Grid.GetRow(box));
            Grid.SetColumn(square, Grid.GetColumn(box));
            Panel.SetZIndex(square, 5);
            box.SetValue(ColorSquareProperty, square);
            PaintSquare(square, GetMacroColor(box));

            // TWO MENUS (his design, 2026-12-03). Left click puts a color ON the key: Set color (the picker) or
            // Paste color, which shows the copied color in a square so he knows exactly what the key will
            // look like - greyed out until something is copied. Right-click takes FROM the key: Copy color,
            // or back to the Standard color.
            square.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                var set = new MenuItem { Header = "Set color...", FontSize = 16 };
                set.Click += (s2, e2) => PickMacroColor(box);

                var pasteHeader = new StackPanel { Orientation = Orientation.Horizontal };
                pasteHeader.Children.Add(new TextBlock { Text = "Paste color", VerticalAlignment = VerticalAlignment.Center });
                if (_copiedColor != null)
                    pasteHeader.Children.Add(new Border
                    {
                        Width = 16, Height = 16, Margin = new Thickness(10, 0, 0, 0),   // the same square as beside the boxes
                        CornerRadius = new CornerRadius(3),
                        BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
                        Background = MacroColors.ToBrush(_copiedColor) ?? KeyFaceBrush,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                var paste = new MenuItem { Header = pasteHeader, FontSize = 16, IsEnabled = _copiedColor != null };
                paste.Click += (s2, e2) => SetMacroColor(box, _copiedColor == string.Empty ? null : _copiedColor);

                var menu = PlainMenu(); menu.Items.Add(set); menu.Items.Add(paste);
                menu.PlacementTarget = square; menu.IsOpen = true;
            };
            square.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                var copy = new MenuItem { Header = "Copy color", FontSize = 16 };
                copy.Click += (s2, e2) => _copiedColor = GetMacroColor(box) ?? string.Empty;   // "" = the standard color
                // WITH ITS SQUARE TOO (his request, 2026-12-03), like Paste: the color the key goes back to - the
                // keycap's own, or for a key that switches macro set that set's color (as LinkSetKey paints it).
                string goesTo = MacroFolders.FolderIn(box.Text);
                var goesToSet = goesTo == null || _book == null ? null : _book.Find(goesTo);
                var standardHeader = new StackPanel { Orientation = Orientation.Horizontal };
                standardHeader.Children.Add(new TextBlock { Text = "Standard color", VerticalAlignment = VerticalAlignment.Center });
                standardHeader.Children.Add(new Border
                {
                    Width = 16, Height = 16, Margin = new Thickness(10, 0, 0, 0),
                    CornerRadius = new CornerRadius(3),
                    BorderThickness = new Thickness(1), BorderBrush = Brushes.Gray,
                    Background = goesToSet != null ? MacroFolders.BrushOf(goesToSet) : KeyFaceBrush,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var standard = new MenuItem { Header = standardHeader, FontSize = 16, IsEnabled = GetMacroColor(box) != null };
                standard.Click += (s2, e2) => SetMacroColor(box, null);
                var menu = PlainMenu(); menu.Items.Add(copy); menu.Items.Add(standard);
                menu.PlacementTarget = square; menu.IsOpen = true;
            };

            grid.Children.Add(square);
            _colorBoxes.Add(new KeyValuePair<TextBox, string>(box, id));
        }

        // A MENU WITHOUT THE ICON-COLUMN LINE (his screen, 2026-12-03): Windows' own menu draws a thin vertical
        // line down the left for icons these menus do not have. Its own frame instead - white, a grey edge.
        private static ContextMenu PlainMenu()
        {
            var host = new FrameworkElementFactory(typeof(StackPanel));
            host.SetValue(Panel.IsItemsHostProperty, true);
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.BackgroundProperty, Brushes.White);
            frame.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0xA0, 0xA0, 0xA0)));
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetValue(Border.PaddingProperty, new Thickness(2));
            frame.AppendChild(host);
            return new ContextMenu { Template = new ControlTemplate(typeof(ContextMenu)) { VisualTree = frame } };
        }

        private void PickMacroColor(TextBox box)
        {
            Color current = Colors.White;
            var brush = MacroColors.ToBrush(GetMacroColor(box)) as SolidColorBrush ?? KeyFaceBrush as SolidColorBrush;
            if (brush != null) current = brush.Color;

            using (var dlg = new LiveColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                SetMacroColor(box, string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B));
            }
        }

        // The settings' colours onto the boxes (the shown set's - called wherever the texts are filled).
        private void LoadColorsIntoBoxes()
        {
            var colors = MacroColors.Load();
            foreach (var kv in _colorBoxes)
            {
                string hex;
                SetMacroColor(kv.Key, colors.TryGetValue(kv.Value, out hex) ? hex : null);
            }
        }

        // The boxes' colours into the settings, with the texts (WriteBoxesToSettings).
        private void WriteColorsToSettings()
        {
            var colors = new Dictionary<string, string>();
            foreach (var kv in _colorBoxes)
            {
                string hex = GetMacroColor(kv.Key);
                if (!string.IsNullOrWhiteSpace(hex)) colors[kv.Value] = hex;
            }
            MacroColors.Put(colors);
        }

        private void RepaintSetKeys()
        {
            foreach (var paint in _setKeyPainters) paint();
        }

        private static UIElement AsKeycap(UIElement content, TextBox box)
        {
            box.Background = Brushes.Transparent;
            box.BorderThickness = new Thickness(0);
            box.Foreground = Brushes.Black;
            box.FontFamily = new FontFamily("Consolas");
            box.FontWeight = FontWeights.Bold;
            box.FontSize = 16;
            box.TextAlignment = TextAlignment.Center;
            box.Padding = new Thickness(2, 0, 2, 0);
            Thickness place = box.Margin;
            box.Margin = new Thickness(0);

            var face = new Border
            {
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                BorderBrush = KeyEdgeBrush,
                Background = KeyFaceBrush,
                SnapsToDevicePixels = true
            };
            var key = new Border
            {
                CornerRadius = new CornerRadius(5),
                Background = KeyBottomBrush,
                Padding = new Thickness(0, 0, 0, 3),
                Margin = place,
                SnapsToDevicePixels = true,
                Child = face
            };
            Grid.SetColumn(key, Grid.GetColumn(content));
            Grid.SetRow(key, Grid.GetRow(content));
            Grid.SetColumn(content, 0);
            Grid.SetRow(content, 0);
            face.Child = content;
            // THE KEY BEING TYPED ON IS FRAMED (2026-12-07: "the program did not give me any hint that the text
            // is editable"): a thick dark-blue edge while its name box has the caret, the thin one again after.
            box.GotKeyboardFocus += (s, e) => { face.BorderBrush = KeyTypingBrush; face.BorderThickness = new Thickness(2); };
            box.LostKeyboardFocus += (s, e) => { face.BorderBrush = KeyEdgeBrush; face.BorderThickness = new Thickness(1); };
            return key;
        }

        // THE SHORTCUTS FRAME, the same in both windows that edit macros here (his request, 2026-11-27): the list
        // of MainWindow.BuildCwMacroLegend, and a click puts the shortcut into the macro box `target` names - the
        // one he was last in - at its cursor. A beep if he has not been in one yet.
        //
        // COLOURED INSIDE (his request, 2026-11-27): "it is not an editable area" - the white boxes are what he
        // types in, this is a list he only clicks. The light blue of the A / K / SFI box on the cluster and of
        // the main entry form (FormBg, his choice the same night, first cyan), so it follows the colour scheme
        // and Customize Colors as they do - with the scheme's own writing colour on it.
        private static FrameworkElement BuildShortcutsFrame(Func<TextBox> target, Func<IEnumerable<string>> setNames = null,
                                                            UIElement foot = null)
        {
            var legend = MainWindow.BuildCwMacroLegend(token =>
            {
                TextBox box = target();
                if (box == null) { System.Media.SystemSounds.Beep.Play(); return; }
                MainWindow.InsertCwMacroToken(box, token);
            }, setNames);
            var shortcuts = new StackPanel();
            var how = new TextBlock
            {
                Text = "Click one to put it in the macro box you are in.",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            shortcuts.Children.Add(how);
            shortcuts.Children.Add(legend);
            if (foot != null) shortcuts.Children.Add(foot);
            var frame = SetFrame("Shortcuts", shortcuts);
            ((Border)((Grid)frame).Children[0]).SetResourceReference(Border.BackgroundProperty, "FormBg");
            shortcuts.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextBrush");
            frame.Width = ShortcutsWidth - 16;
            frame.VerticalAlignment = VerticalAlignment.Top;
            return frame;
        }

        // SHORT NUMBERS (his request, 2026-12-12): the tick under the shortcuts it changes - see
        // CwMacroMarks.CutSerial. One tick for every macro set; written by Save like the rest of the window.
        private UIElement BuildShortNumbers()
        {
            _shortNumbers = new CheckBox
            {
                Content = new TextBlock
                {
                    Text = "Short numbers in CW: 0 sent as T, 9 as N\n{EXCHANGE#}: 003 = TT3     {SENTRST}: 599 = 5NN",
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap
                },
                FontSize = 16,
                IsChecked = Properties.Settings.Default.CwShortNumbers,
                VerticalContentAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 10, 0, 6),
                ToolTip = "Ticked: # , {EXCHANGE#} and {SENTRST} send short numbers.\n"
                        + "The log keeps the full number. RTTY always sends it in full."
            };
            _shortNumbers.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            return _shortNumbers;
        }

        private static TextBlock SectionTitle(string text, string note, Thickness margin, params string[] boldInNote)
        {
            var block = new TextBlock
            {
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Margin = margin
            };
            block.Inlines.Add(new System.Windows.Documents.Run(text) { FontWeight = FontWeights.Bold });

            // A WORD OR TWO OF THE NOTE CAN BE BOLD AS WELL - "Run" and "S&P" where they name the two
            // frames below, so the words on the page match the words on the frames rather than being
            // buried in a sentence they are the whole point of.
            if (boldInNote != null && boldInNote.Length > 0)
                AddNoteWithBoldWords(block, "   " + note, boldInNote);
            else
                block.Inlines.Add(new System.Windows.Documents.Run("   " + note));

            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            return block;
        }

        // Splits a note at each occurrence of the given words - taken in the order they appear in the
        // text, not the order they are listed - and bolds only those. Everything else keeps the note's
        // ordinary weight.
        private static void AddNoteWithBoldWords(TextBlock block, string note, string[] boldWords)
        {
            string remaining = note;

            while (remaining.Length > 0)
            {
                int bestAt = -1;
                string bestWord = null;

                foreach (string word in boldWords)
                {
                    int at = remaining.IndexOf(word, StringComparison.Ordinal);
                    if (at < 0) continue;
                    if (bestAt < 0 || at < bestAt) { bestAt = at; bestWord = word; }
                }

                if (bestAt < 0)
                {
                    block.Inlines.Add(new System.Windows.Documents.Run(remaining));
                    return;
                }

                if (bestAt > 0)
                    block.Inlines.Add(new System.Windows.Documents.Run(remaining.Substring(0, bestAt)));

                block.Inlines.Add(new System.Windows.Documents.Run(bestWord) { FontWeight = FontWeights.Bold });
                remaining = remaining.Substring(bestAt + bestWord.Length);
            }
        }

        private UIElement BuildKeyerTable()
        {
            string[] offLabels = CwKeyboardWindow.LoadBankLabels(CwKeyboardWindow.Bank.Off);
            string[] off = CwKeyboardWindow.LoadBank(CwKeyboardWindow.Bank.Off);
            string[] labels = CwKeyboardWindow.LoadBankLabels(CwKeyboardWindow.Bank.Run);
            string[] run = CwKeyboardWindow.LoadBank(CwKeyboardWindow.Bank.Run);
            string[] sp = CwKeyboardWindow.LoadBank(CwKeyboardWindow.Bank.Sp);

            // THE KEY COLUMN STAYS WHERE IT WAS, on the left, naming the row for all three sets at
            // once - F1 holds an Off text, a Run text and an S&P text, and they are one key.
            var keys = new Grid();
            keys.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // DROPPED BY THE SAME AMOUNT THE FRAMES ARE INSET FROM THEIR OWN TOP EDGE. "Key" and "F1"
            // sat flush with the top of the row, a frame's own height above "Button text" and its
            // first data row - the caption sits there, outside the border, and the key column had
            // nothing standing in that space to match it. Nothing else here moves; only this column
            // does.
            keys.Margin = new Thickness(0, FrameContentTop, 0, 0);
            for (int r = 0; r <= KeyerButtons + ExtraKeys; r++) keys.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            keys.RowDefinitions[0].Height = GridLength.Auto;
            keys.Children.Add(Heading("Key", 0, 0));

            // THE EVERYDAY SET, in the room the contest pair gave up.
            var offGrid = new Grid();
            offGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameBoxWidth) });
            offGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MacroBoxWidth) });
            for (int r = 0; r <= KeyerButtons + ExtraKeys; r++) offGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            offGrid.RowDefinitions[0].Height = GridLength.Auto;
            offGrid.Children.Add(Heading("Button text", 0, 0));
            offGrid.Children.Add(Heading("Macro", 1, 0));

            // AND THE CONTEST PAIR, RIGHT-JUSTIFIED IN ITS OWN FRAME. Three columns that belong
            // together and are used together; the frame says so without a word.
            var runGrid = new Grid();
            runGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameBoxWidth) });
            runGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MacroBoxWidth) });
            runGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MacroBoxWidth) });
            for (int r = 0; r <= KeyerButtons + ExtraKeys; r++) runGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            runGrid.RowDefinitions[0].Height = GridLength.Auto;
            runGrid.Children.Add(Heading("Button text", 0, 0));
            runGrid.Children.Add(Heading("Run macro", 1, 0));
            runGrid.Children.Add(Heading("S&P macro", 2, 0));

            for (int i = 0; i < KeyerButtons; i++)
            {
                int row = i + 1;
                keys.Children.Add(KeyName("F" + (i + 1), row));

                _offLabels[i] = Cell(offLabels[i], 0, row);
                _off[i] = Cell(off[i], 1, row, MacroLength);
                var offCap = AsKeycap(_offLabels[i], _offLabels[i]);
                offGrid.Children.Add(offCap);
                LinkSetKey(offCap, _offLabels[i], _off[i]);
                offGrid.Children.Add(_off[i]);
                AddColorSquare(offGrid, _off[i], MacroColors.IdFor(CwKeyboardWindow.Bank.Off, i));

                _labels[i] = Cell(labels[i], 0, row);
                _run[i] = Cell(run[i], 1, row, MacroLength);
                _sp[i] = Cell(sp[i], 2, row, MacroLength);
                var runCap = AsKeycap(_labels[i], _labels[i]);
                runGrid.Children.Add(runCap);
                LinkSetKey(runCap, _labels[i], _run[i], _sp[i]);
                runGrid.Children.Add(_run[i]);
                runGrid.Children.Add(_sp[i]);
                AddColorSquare(runGrid, _run[i], MacroColors.IdFor(CwKeyboardWindow.Bank.Run, i));
                AddColorSquare(runGrid, _sp[i], MacroColors.IdFor(CwKeyboardWindow.Bank.Sp, i));

                // A NAME IS ONLY WORTH WHAT THE KEYCAP CAN SHOW - measured in the font the keycap
                // writes in, so the typing stops where the key does. See the keyer's own editor,
                // which holds its one name box the same way.
                HoldNameToTheKeycap(_offLabels[i]);
                HoldNameToTheKeycap(_labels[i]);
            }

            // THE ; AND ' KEYS, UNDER F12: a macro in each set and no name box - nothing to name.
            for (int k = 0; k < ExtraKeys; k++)
            {
                int row = KeyerButtons + 1 + k;
                // The mark alone, larger - a word beside it would widen the key column and push the
                // frames to its right.
                var name = KeyCapName(CwKeyboardWindow.ExtraKeyNames[k], row);
                name.ToolTip = "While the keyer is open, this key sends its macro from the set the keyer's bar is on.";
                keys.Children.Add(name);

                // And in the Button text column of both frames, where the F-keys have their blue keys.
                offGrid.Children.Add(WideKeyCap(CwKeyboardWindow.ExtraKeyNames[k], row));
                runGrid.Children.Add(WideKeyCap(CwKeyboardWindow.ExtraKeyNames[k], row));

                for (int b = 0; b < ExtraBanks.Length; b++)
                {
                    string text = CwKeyboardWindow.LoadExtraKeys(ExtraBanks[b])[k];
                    var box = b == 0 ? Cell(text, 1, row, MacroLength) : Cell(text, b, row, MacroLength);
                    _extraBoxes[b, k] = box;
                    if (b == 0) offGrid.Children.Add(box); else runGrid.Children.Add(box);
                }
            }

            // F1 to F12 only: the ; and ' rows are keys of their own and stay where they are.
            MakeRowsMovable(offGrid, KeyerButtons, _offLabels, _off);
            MakeRowsMovable(runGrid, KeyerButtons, _labels, _run, _sp);

            var row3 = new Grid();
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                    // key
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                    // Off
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row3.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                    // Run + S&P

            // THE BUTTON THAT FILLS THE CONTEST FRAME HANGS UNDER IT, right-justified to it - that
            // frame (Run and S&P) is exactly what it fills. It sat in a row of its own above the
            // frames, which cost the window a row (his request, 2026-11-19, moved it here).
            //
            // AND IT TAKES NO ROOM OF ITS OWN: it sits at the bottom of the Contest frame's cell and is
            // drawn 4 below it, so the next section comes up beside it - its heading is on the left,
            // this button on the right. ("Shift up what can be shifted", same day.)
            row3.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var standardBtn = (FrameworkElement)BuildStandardTextsButton();
            WizStandard = standardBtn;
            standardBtn.HorizontalAlignment = HorizontalAlignment.Right;
            standardBtn.VerticalAlignment = VerticalAlignment.Bottom;
            var hang = new TranslateTransform();
            standardBtn.RenderTransform = hang;
            standardBtn.SizeChanged += (s, e) => hang.Y = standardBtn.ActualHeight + 4;
            Grid.SetColumn(standardBtn, 4);
            Grid.SetRow(standardBtn, 0);

            Grid.SetColumn(keys, 0);
            Grid.SetRow(keys, 0);
            row3.Children.Add(keys);

            var offFrame = SetFrame("General", offGrid);
            Grid.SetColumn(offFrame, 2);
            Grid.SetRow(offFrame, 0);
            row3.Children.Add(offFrame);

            var runFrame = SetFrame("Contest", runGrid);
            Grid.SetColumn(runFrame, 4);
            Grid.SetRow(runFrame, 0);
            runFrame.HorizontalAlignment = HorizontalAlignment.Right;
            row3.Children.Add(runFrame);
            row3.Children.Add(standardBtn);

            var holder = new StackPanel();
            // IN LINE WITH THE GENERAL FRAME, past the Key column, and the second line starts at "General"
            // (his request, 2026-12-01) - the same as the Macro buttons heading below.
            var keyerTitle = SectionTitle("The CW keyer's twelve buttons",
                // Two lines, not three (2026-12-01): the folder tabs above took the room.
                "F1 to F12 and the ; and ' keys, while the keyer is open.\nGeneral operation: the bar on Gen. "
                + "Contest: Run and S&P, sharing one set of names.",
                new Thickness(0, 0, 0, 10),
                // ; and ', F1, F12 and Gen bold too (his requests, 2026-12-01) - each the only one in this note.
                // F12 BEFORE F1: at the same place the first in the list wins, so "F12" is not cut to "F1".
                // "Gen." with its dot, so the "Gen" at the start of "General operation" stays plain.
                "Run", "S&P", ";", "'", "Gen.", "F12", "F1");
            keys.SizeChanged += (s, e) => keyerTitle.Margin = new Thickness(keys.ActualWidth + 6, 0, 0, 10);
            // THE REPEAT'S SECONDS ON THE UPPER LINE, at the right edge (his request, 2026-12-20): laid over the
            // heading, whose first line ends well before it. Up 3, so its words - centred on the taller
            // box - stand level with the line's own.
            var repeat = (FrameworkElement)BuildRepeatRow();
            repeat.HorizontalAlignment = HorizontalAlignment.Right;
            repeat.VerticalAlignment = VerticalAlignment.Top;
            repeat.Margin = new Thickness(0, -3, 0, 0);
            WizRepeat = repeat;
            var heading = new Grid();
            heading.Children.Add(keyerTitle);
            heading.Children.Add(repeat);
            holder.Children.Add(heading);
            holder.Children.Add(row3);

            return holder;
        }

        // Every row the same height in all three grids, so the key on the left lines up with the boxes
        // beside it however long a macro is.
        private const double RowHeight = 32;

        // A name box the width of the keycap it names, and a macro box that holds a whole macro:
        // thirty characters at this size, which is "CQ TEST {MYCALL} {MYCALL} TEST" and the longest
        // any of the standard texts runs to. It was narrower and cut them off; the room comes out of
        // the gap between the two frames, which had nothing in it.
        private const double NameBoxWidth = 96;
        private const double MacroBoxWidth = 280;

        // THE FOUR MSG BUTTONS' MACROS ARE LONGER - a whole QSO line, not a contest exchange. The
        // longest standard one, "{CALL} DE {MYCALL} R TNX UR {SENTRST} {SENTRST} BK", is 391 wide at
        // 16 and was cut off in a 280 box (his screenshot, 2026-11-19). Two of these sets side by side
        // still fit inside the width the keyer table fixes for the window.
        // 416, not 420 (2026-12-01): at 420 the second frame ended 8 past the panel and its right side was
        // cut off (his screenshot). Measured in a test program: the panel is 1119 wide, and at 416 the
        // answer frame ends at 1119, on the same line as the Contest frame above it.
        private const double MsgMacroBoxWidth = 416;

        // THE BLUE FRAME ROUND A SET, WITH ITS NAME CUT INTO THE TOP LINE - General and Contest -
        // the way a frame has named what it holds since forms were printed on paper. The name sat
        // under the line first and read as one more heading among the column headings.
        //
        // HOW THE LINE IS BROKEN: the frame is pushed down by half the name's height and the name is
        // laid over it, painted in the window's own background so the line simply stops on one side of
        // the word and starts again on the other. The background is a resource reference, not a
        // colour, or the gap would stay light after a switch to a dark scheme.
        // WHAT STANDS BETWEEN A FRAME'S OWN TOP EDGE AND THE HEADINGS INSIDE IT: the gap left for the
        // caption to sit in (FrameMarginTop), the border stroke itself, and the padding beyond it.
        // Named rather than left as three numbers inside SetFrame, because the Key column outside the
        // frames has to drop by exactly this much to have its own "Key" and "F1" line up with
        // "Button text" and the row under it - see BuildKeyerTable.
        // 17, not 10 (2026-12-01): the name's box is about 31 high and centred on the frame's top line, so
        // half of it - 16 - stands above the frame. With only 10 there, its top edge was cut off (his
        // screenshots: "upper rim is cut").
        private const double FrameMarginTop = 17;
        private const double FrameBorderTop = 2;
        // 16 below the line for the same reason: the box reaches about 16 below it, and must not touch
        // the "Button text" heading under it.
        private const double FramePaddingTop = 18;
        private const double FrameContentTop = FrameMarginTop + FrameBorderTop + FramePaddingTop;

        // Also used by the Contest Settings window, so its subjects are framed the same way.
        internal static FrameworkElement SetFrame(string caption, UIElement inside, string highlight = null)
        {
            var blue = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0));

            var border = new Border
            {
                BorderBrush = blue,
                BorderThickness = new Thickness(FrameBorderTop),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, FramePaddingTop, 8, 2),
                Margin = new Thickness(0, FrameMarginTop, 0, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = inside
            };

            var name = new TextBlock
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = blue
            };

            // ONE WORD WHITE ON BLUE (his request, 2026-12-01): "call" and "answer" in the two Macro-button
            // frames, so the word that tells the two sets apart is the one the eye lands on.
            caption = caption ?? string.Empty;
            int at = string.IsNullOrEmpty(highlight) ? -1 : caption.IndexOf(highlight, StringComparison.Ordinal);
            if (at < 0) name.Text = caption;
            else
            {
                // A Run with a background, not a box inside the line: the box was taller than the line
                // and cut through the caption frame's top edge (his screenshot). A Run is the line's
                // own height.
                name.Inlines.Add(new System.Windows.Documents.Run(caption.Substring(0, at)));
                name.Inlines.Add(new System.Windows.Documents.Run(" " + highlight + " ")
                {
                    Background = blue,
                    Foreground = Brushes.White
                });
                name.Inlines.Add(new System.Windows.Documents.Run(caption.Substring(at + highlight.Length)));
            }

            // THE NAME IN A SMALL FRAME OF ITS OWN, WHITE INSIDE (his request, 2026-11-27 - first for Shortcuts,
            // then "the same for all the other frames"). It used to break the line with a patch of window colour,
            // which hung down into the Shortcuts frame's light blue and looked like a mistake. Now every frame's
            // name sits in a box with the frame's blue edge, centred on the frame's top line. White, fixed - it
            // reads the same in every scheme, blue writing on white.
            var tag = new Border
            {
                BorderBrush = blue,
                BorderThickness = new Thickness(FrameBorderTop),
                CornerRadius = new CornerRadius(4),
                Background = Brushes.White,
                // 3 above and below, so a white-on-blue word (SetFrame's highlight) stands clear of the
                // box's edge rather than touching it (his screenshot, 2026-12-01).
                Padding = new Thickness(6, 3, 6, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                IsHitTestVisible = false,
                Child = name
            };
            tag.SizeChanged += (s2, e2) =>
                tag.Margin = new Thickness(14, FrameMarginTop + FrameBorderTop / 2 - tag.ActualHeight / 2, 0, 0);

            var holder = new Grid { VerticalAlignment = VerticalAlignment.Top };
            holder.Children.Add(border);
            holder.Children.Add(tag);

            return holder;
        }

        // The keyer's keycaps write at sixteen point in Consolas and hold about this much; the typing
        // stops where they do - see CwKeyboardWindow.HoldToKeycap, which both editors use.
        // What the main window's four Msg keys have room for: 48 points wide, less their own border and margin.
        // 48 wide since 2026-11-18, less 1 + 1 border and 4 + 4 margin - and the names are BOLD there.
        private const double MsgKeycapRoom = 38;

        private void HoldNameToTheKeycap(TextBox box)
        {
            CwKeyboardWindow.HoldToKeycap(box, CwKeyboardWindow.KeycapRoom, "Consolas", 16, this);
        }

        // -- THE FOUR MSG BUTTONS: TWO SETS SIDE BY SIDE (his request, 2026-11-18) ---------------
        //
        // The same four keys hold one set for calling CQ and one for answering somebody else's CQ;
        // the CQ / ANS button on the main window's top bar picks which one they send. Laid out like
        // the keyer's table above: the key column on the left, then one blue frame per set. The QRL
        // question belongs to the CQ set and sits under the two frames.
        private UIElement BuildMsgTable()
        {
            string[] cqLabels = CwKeyboardWindow.ReadLabels(CwKeyboardWindow.MsgLabelsSetting, MsgButtons);
            string[] ansLabels = CwKeyboardWindow.ReadLabels(CwKeyboardWindow.AnsMsgLabelsSetting, MsgButtons);
            string[] ansTexts = CwKeyboardWindow.LoadAnsMsgTexts();

            var keys = new Grid { Margin = new Thickness(0, FrameContentTop, 0, 0) };
            keys.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int r = 0; r <= MsgButtons; r++) keys.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            keys.RowDefinitions[0].Height = GridLength.Auto;
            keys.Children.Add(Heading("Key", 0, 0));

            Grid cqGrid = NewMsgSetGrid();
            Grid ansGrid = NewMsgSetGrid();

            for (int i = 0; i < MsgButtons; i++)
            {
                int row = i + 1;
                keys.Children.Add(KeyName("F" + (i + 5), row));

                string text = string.Empty;
                try { if (_getMsgText != null) text = _getMsgText(i + 1) ?? string.Empty; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                _msgLabels[i] = Cell(cqLabels[i], 0, row);
                _msgTexts[i] = Cell(text, 1, row, MacroLength);
                _ansLabels[i] = Cell(ansLabels[i], 0, row);
                _ansTexts[i] = Cell(ansTexts[i], 1, row, MacroLength);

                // The four write at eleven point in the system font - see the label TextBlock in the
                // main window's XAML - so their names are measured against that and not against the
                // keyer's larger keys.
                CwKeyboardWindow.HoldToKeycap(_msgLabels[i], MsgKeycapRoom, null, 11, this, bold: true);
                CwKeyboardWindow.HoldToKeycap(_ansLabels[i], MsgKeycapRoom, null, 11, this, bold: true);

                // WHAT THE KEY SAYS TODAY, greyed out behind an empty name box.
                var cqCap = AsKeycap(WithPlaceholder(_msgLabels[i], "Txt " + (i + 1)), _msgLabels[i]);
                cqGrid.Children.Add(cqCap);
                LinkSetKey(cqCap, _msgLabels[i], _msgTexts[i]);
                cqGrid.Children.Add(_msgTexts[i]);
                AddColorSquare(cqGrid, _msgTexts[i], MacroColors.MsgId(false, i + 1));
                var ansCap = AsKeycap(WithPlaceholder(_ansLabels[i], "Txt " + (i + 1)), _ansLabels[i]);
                ansGrid.Children.Add(ansCap);
                LinkSetKey(ansCap, _ansLabels[i], _ansTexts[i]);
                ansGrid.Children.Add(_ansTexts[i]);
                AddColorSquare(ansGrid, _ansTexts[i], MacroColors.MsgId(true, i + 1));
            }

            MakeRowsMovable(cqGrid, MsgButtons, _msgLabels, _msgTexts);
            MakeRowsMovable(ansGrid, MsgButtons, _ansLabels, _ansTexts);

            var sets = new Grid();
            sets.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // key
            sets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
            sets.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // CQ
            sets.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            sets.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });   // Answer

            Grid.SetColumn(keys, 0);
            sets.Children.Add(keys);

            var cqFrame = SetFrame("When you call CQ", cqGrid, "call");
            Grid.SetColumn(cqFrame, 2);
            sets.Children.Add(cqFrame);

            var ansFrame = SetFrame("When you answer a CQ", ansGrid, "answer");
            Grid.SetColumn(ansFrame, 4);
            sets.Children.Add(ansFrame);

            // UP INTO THE EMPTY ROW AND IN LINE WITH THE FRAMES (his request, 2026-12-01): the heading starts
            // where the "When you call CQ" frame starts, past the Key column, and comes up beside the green
            // button that hangs under the Contest frame (it was 24 below, under an empty row).
            var holder = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            var msgTitle = SectionTitle("The 4 Macro buttons on the main window",
                // "Two sets" starts the second line (his request, 2026-11-19).
                // "Two groups", not "two sets" (2026-12-01): "macro set" now names the tabs at the top.
                "F5 to F8 with the keyer closed.\nTwo groups: the CQ / ANS button on the top bar of the "
                + "main window picks which one they send.",
                new Thickness(0, 0, 0, 10),
                "CQ / ANS");
            keys.SizeChanged += (s, e) => msgTitle.Margin = new Thickness(keys.ActualWidth + 6, 0, 0, 10);
            holder.Children.Add(msgTitle);
            holder.Children.Add(sets);

            // THE QRL QUESTION MOVED to the right column, under the Shortcuts (his hint, 2026-12-01): the
            // room there was empty and the window was a row taller than it needed to be. See the constructor.

            return holder;
        }

        // -- THE ; AND ' KEYS (his request, 2026-12-01, after N1MM) --------------------------------
        //
        // Two more macros for each of the keyer's three sets, sent by the ; and ' keys while the keyer
        // is open - see CwKeyboardWindow.PressExtraKey. Two more rows of the keyer's own table, under F12
        // (his request, same day: "actually in the main frame below the F12 row"), with no name box -
        // they have no keycap. [set, key]: set 0 General, 1 Run, 2 S&P.
        private readonly TextBox[,] _extraBoxes = new TextBox[3, 2];
        private static readonly CwKeyboardWindow.Bank[] ExtraBanks =
            { CwKeyboardWindow.Bank.Off, CwKeyboardWindow.Bank.Run, CwKeyboardWindow.Bank.Sp };
        private const int ExtraKeys = 2;

        // -- OPENED FROM A RIGHT-CLICK, ON THAT MACRO (his request, 2026-12-01) ------------------
        //
        // A right-click on a keyer button or on one of the four Macro buttons opens this window
        // straight away, with a red frame round the macro box of the key that was clicked, the caret
        // in it and the window scrolled to it.
        internal enum Spot { KeyerGen, KeyerRun, KeyerSp, MsgCq, MsgAns }

        private static readonly Brush SpotFrameBrush = FrozenColor(0xD3, 0x2F, 0x2F);

        internal void ShowSpot(Spot spot, int index)
        {
            TextBox box = null;
            try
            {
                switch (spot)
                {
                    case Spot.KeyerGen: if (index >= 0 && index < KeyerButtons) box = _off[index]; break;
                    case Spot.KeyerRun: if (index >= 0 && index < KeyerButtons) box = _run[index]; break;
                    case Spot.KeyerSp:  if (index >= 0 && index < KeyerButtons) box = _sp[index]; break;
                    case Spot.MsgCq:    if (index >= 0 && index < MsgButtons) box = _msgTexts[index]; break;
                    case Spot.MsgAns:   if (index >= 0 && index < MsgButtons) box = _ansTexts[index]; break;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (box == null) return;

            // A FRAME OF ITS OWN laid over the box, in the box's own grid cell - not the box's border:
            // the theme repaints a focused box's border, and the red was gone the moment it took the caret.
            var grid = box.Parent as Grid;
            if (grid != null)
            {
                // A BROKEN LINE, A LITTLE OUTSIDE THE BOX (his request, 2026-12-01).
                var frame = new System.Windows.Shapes.Rectangle
                {
                    Stroke = SpotFrameBrush,
                    StrokeThickness = 2,
                    StrokeDashArray = new DoubleCollection { 3, 2 },
                    RadiusX = 3,
                    RadiusY = 3,
                    Margin = new Thickness(box.Margin.Left - 4, box.Margin.Top - 4, box.Margin.Right - 4, box.Margin.Bottom - 4),
                    IsHitTestVisible = false
                };
                Grid.SetRow(frame, Grid.GetRow(box));
                Grid.SetColumn(frame, Grid.GetColumn(box));

                // A PALE RED-ORANGE FLASH over the whole box while it blinks - a big area catches the
                // eye where a thin line did not (his words, 2026-12-08: "it did not catch my eye").
                // See-through, so the macro text stays readable under it; gone when the blinking ends.
                var glow = new System.Windows.Shapes.Rectangle
                {
                    Fill = new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0x8A, 0x65)),
                    RadiusX = 3,
                    RadiusY = 3,
                    Margin = frame.Margin,
                    IsHitTestVisible = false,
                    Opacity = 0
                };
                Grid.SetRow(glow, Grid.GetRow(box));
                Grid.SetColumn(glow, Grid.GetColumn(box));
                grid.Children.Add(glow);
                grid.Children.Add(frame);

                // THE FRAME GOES once he moves to another box (his report, 2026-12-08: it stayed round
                // TU while he was editing QSO B4). Any other text box taking the caret removes it.
                System.Windows.Input.KeyboardFocusChangedEventHandler leave = null;
                leave = (s, e) =>
                {
                    if (!(e.NewFocus is TextBox other) || ReferenceEquals(other, box)) return;
                    PreviewGotKeyboardFocus -= leave;
                    frame.BeginAnimation(UIElement.OpacityProperty, null);
                    glow.BeginAnimation(UIElement.OpacityProperty, null);
                    grid.Children.Remove(frame);
                    grid.Children.Remove(glow);
                };
                PreviewGotKeyboardFocus += leave;

                // IT BLINKS FOR 2.5 SECONDS when the window is up, one on-off beat a second (his request:
                // 2 s fast, then 5 s slower, then 2026-12-08 with the flash "too long", 2 s, then 2.5 s). While it blinks the frame is a
                // solid 4 px line; after it, the thin broken frame stays.
                Loaded += (s, e) =>
                {
                    try
                    {
                        frame.StrokeThickness = 4;
                        frame.StrokeDashArray = null;

                        System.Windows.Media.Animation.DoubleAnimation Blink() =>
                            new System.Windows.Media.Animation.DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500))
                            {
                                AutoReverse = true,
                                RepeatBehavior = new System.Windows.Media.Animation.RepeatBehavior(TimeSpan.FromSeconds(2.5)),
                                FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop
                            };

                        var frameBlink = Blink();
                        frameBlink.Completed += (s2, e2) =>
                        {
                            frame.StrokeThickness = 2;
                            frame.StrokeDashArray = new DoubleCollection { 3, 2 };
                            grid.Children.Remove(glow);
                        };
                        frame.BeginAnimation(UIElement.OpacityProperty, frameBlink);
                        glow.BeginAnimation(UIElement.OpacityProperty, Blink());
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
            }

            // Once the window is laid out: then the box can be scrolled to and take the caret.
            Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    box.BringIntoView();
                    box.Focus();
                    box.CaretIndex = (box.Text ?? string.Empty).Length;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private static Grid NewMsgSetGrid()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameBoxWidth) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MsgMacroBoxWidth) });
            for (int r = 0; r <= MsgButtons; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            grid.RowDefinitions[0].Height = GridLength.Auto;
            grid.Children.Add(Heading("Button text", 0, 0));
            grid.Children.Add(Heading("Macro", 1, 0));
            return grid;
        }


        // THE NINTH TEXT. QRL? is not on any button, but it is a text the radio sends, and a man who
        // has come here to write what he sends should not have to go back to the settings window to
        // change it. The waiting time came with it: it is the same question, and splitting a question
        // across two windows is how a man ends up hunting for the half he wants.
        //
        // A BLOCK OF ITS OWN, beside the four Macro buttons rather than inside their table. Its title
        // wraps onto two lines and the two lines that follow sit straight under it - nothing here can
        // move a row of the table beside it, and nothing there can move these.
        private UIElement BuildQrlSection()
        {
            // NO FIXED WIDTH SINCE IT MOVED UNDER THE TWO SETS (2026-11-18): it has the window's whole
            // width now, and the text box and the minutes sit on one row (his request).
            var block = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Top
            };

            block.Children.Add(SectionTitle("Asking if Frequency is free",
                "The CQ button sends this instead of CQ when the radio's frequency has moved by 150 Hz.",
                new Thickness(0, 0, 0, 10)));

            _qrlText = new TextBox
            {
                Text = CwKeyboardWindow.QrlText(),
                FontSize = 16,
                Width = 80,     // "QRL?" with room to spare; was 150 (his request, 2026-11-19)
                Padding = new Thickness(4, 2, 4, 2),
                CharacterCasing = CharacterCasing.Upper,
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                // THE SAME RED THE CQ KEY WEARS while its next press would send this (his request,
                // 2026-11-19), so the box and the key it changes are plainly one thing.
                Background = CwKeyboardWindow.QrlWarningBrush,
                Foreground = Brushes.Black,
                ToolTip = "The CQ button sends this first, to ask if the frequency is free."
            };

            // "RECOMMENDED" FIRST, THE BOX SECOND - it reads as a sentence that way round rather than
            // as a label glued to the wrong side of the thing it names.
            var note = new TextBlock
            {
                Text = "Recommended: QRL?",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            note.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");

            // THE TICK FIRST: on or off, with nothing to type (his request, 2026-11-19). Off greys
            // out the rest of the row - none of it does anything then.
            _qrlOn = new CheckBox
            {
                Content = "Ask",
                FontSize = 16,
                IsChecked = CwKeyboardWindow.QrlOn,
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 24, 0),
                ToolTip = "Ticked: the CQ button asks if the frequency is free before calling CQ.\n"
                        + "Not ticked: it never asks - it always sends CQ."
            };

            var asking = new StackPanel { Orientation = Orientation.Horizontal };

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(_qrlOn);
            row.Children.Add(asking);
            asking.Children.Add(note);

            // DRESSED AS A KEY, like the Button text keys in this window (his request, 2026-12-01) - in the
            // CQ key's red, the face it wears while it would send this. Paler when Ask is off.
            var qrlKey = (Border)AsKeycap(_qrlText, _qrlText);
            var qrlFace = (Border)qrlKey.Child;
            qrlFace.Background = CwKeyboardWindow.QrlWarningBrush;
            qrlFace.BorderBrush = FrozenBrush(Color.FromRgb(0xE0, 0x40, 0x40));
            qrlKey.Background = FrozenBrush(Color.FromRgb(0xB7, 0x2B, 0x2B));
            // The size of a Button text key: its column less the cells' 10 right margin, its row less 4 below.
            _qrlText.ClearValue(FrameworkElement.WidthProperty);
            _qrlText.HorizontalAlignment = HorizontalAlignment.Stretch;   // so the word sits in the middle
            qrlKey.Width = NameBoxWidth - 10;
            qrlKey.Height = RowHeight - 4;
            qrlKey.VerticalAlignment = VerticalAlignment.Center;
            qrlKey.HorizontalAlignment = HorizontalAlignment.Left;
            asking.Children.Add(qrlKey);
            asking.IsEnabledChanged += (s, e) => qrlKey.Opacity = asking.IsEnabled ? 1 : 0.5;
            block.Children.Add(row);

            // "ALSO ASK AFTER N MINUTES" IS GONE (his request, 2026-12-01): only a move of the dial asks.

            asking.IsEnabled = _qrlOn.IsChecked == true;
            qrlKey.Opacity = asking.IsEnabled ? 1 : 0.5;
            _qrlOn.Checked += (s, e) => asking.IsEnabled = true;
            _qrlOn.Unchecked += (s, e) => asking.IsEnabled = false;

            return block;
        }

        // THE REPEAT'S WAIT (his request, 2026-12-19). On the keyer heading's upper line. One number for voice
        // and CW, whatever macro set is active - see MainWindow.MsgRepeat.
        private TextBox _repeatSeconds;

        private UIElement BuildRepeatRow()
        {
            _repeatSeconds = new TextBox
            {
                Text = MainWindow.MsgRepeatSeconds.ToString(CultureInfo.InvariantCulture),
                FontSize = 16,
                Width = 36,
                MaxLength = 2,
                Padding = new Thickness(4, 2, 4, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0)
            };
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Background = Brushes.Transparent,
                ToolTip = "Hold one of the 4 Macro buttons on the main window and it sends again and again,\n"
                        + "waiting this long between. Voice and CW.\n"
                        + "On the keyboard: hold F5 in voice, or in CW the key of a macro that calls CQ.\n"
                        + "PTT, Esc or another press of the button stops it."
            };
            // "Hold" and "Macro" bold (his request, 2026-12-20).
            var words = Words(string.Empty);
            AddNoteWithBoldWords(words, "Hold 1 second a Macro to repeat every", new[] { "Hold", "Macro" });
            row.Children.Add(words);
            row.Children.Add(_repeatSeconds);
            row.Children.Add(Words("seconds"));
            return row;
        }

        private static TextBlock Words(string text)
        {
            var block = new TextBlock
            {
                Text = text,
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center
            };
            block.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            return block;
        }

        // THE STANDARD SET, in one press - what most CW contesters have on F1 to F8: the Run macros,
        // the Search-and-Pounce ones, and the name on each key. It used to sit in the settings window,
        // a long way from the texts it rewrites; here it fills the boxes in front of him and NOTHING IS
        // SAVED UNTIL SAVE, so Cancel is the undo it never had.
        //
        // F9 TO F12 WERE LEFT ALONE until 2026-11-27, when the set became his to keep: see StandardRows.
        private UIElement BuildStandardTextsButton()
        {
            var button = new Button
            {
                Content = "Use the standard contest texts",
                FontSize = 16,
                // Green, his choice (2026-11-19) - the green the Log Fixer and Duplicates use.
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Padding = new Thickness(12, 4, 12, 4),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                ToolTip = "Shows the standard texts for F1 to F12, to accept or change."
            };

            // IT SHOWS THEM FIRST, AND THEY CAN BE HIS OWN (his request, 2026-11-27). It used to ask "Write them /
            // Leave mine" with a sentence about the set and never showed a text; and the set was the program's,
            // fixed. Now it opens the eight rows, which he can change, and keep as HIS standard for next time.
            button.Click += (s, e) => ShowStandardTexts();

            return button;
        }

        // HIS OWN STANDARD SET, kept beside HolyLogger's other files of his (as AudioMessages keeps its own):
        // three lists of twelve - names, Run macros, S&P macros. No file means the program's set.
        private sealed class StandardSet
        {
            public string[] Labels;
            public string[] Run;
            public string[] Sp;
        }

        // ALL TWELVE KEYS (his request, 2026-11-27): it was F1 to F8, because the program's set has texts for
        // those only. With a standard of his own, F9 to F12 belong in it too.
        private const int StandardRows = KeyerButtons;

        private static string StandardSetPath
        {
            get
            {
                var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return System.IO.Path.Combine(appData, fvi.CompanyName ?? "HolyLogger", fvi.ProductName ?? "HolyLogger",
                                              "cw_standard_texts.json");
            }
        }

        // For the profiles (ProfileParts): the file as it is, null when he has no standard of his own.
        internal static string ReadStandardFile()
            => System.IO.File.Exists(StandardSetPath) ? System.IO.File.ReadAllText(StandardSetPath) : null;

        // Null: back to the program's own texts - his are set aside beside it, not deleted.
        internal static void WriteStandardFile(string text)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(StandardSetPath));
            if (text != null) { System.IO.File.WriteAllText(StandardSetPath, text); return; }
            if (!System.IO.File.Exists(StandardSetPath)) return;
            System.IO.File.Copy(StandardSetPath, StandardSetPath + ".bak", true);
            System.IO.File.Delete(StandardSetPath);
        }

        private static StandardSet ProgramStandard()
        {
            return new StandardSet
            {
                Labels = TakeAll(CwKeyboardWindow.StandardLabels),
                Run = TakeAll(CwKeyboardWindow.StandardTexts),
                Sp = TakeAll(CwKeyboardWindow.StandardSpTexts)
            };
        }

        private static string[] TakeAll(string[] from)
        {
            var all = new string[StandardRows];
            for (int i = 0; i < StandardRows; i++) all[i] = from != null && i < from.Length ? from[i] ?? string.Empty : string.Empty;
            return all;
        }

        private static StandardSet LoadStandard()
        {
            try
            {
                if (System.IO.File.Exists(StandardSetPath))
                {
                    var mine = Newtonsoft.Json.JsonConvert.DeserializeObject<StandardSet>(System.IO.File.ReadAllText(StandardSetPath));
                    if (mine != null)
                        return new StandardSet { Labels = TakeAll(mine.Labels), Run = TakeAll(mine.Run), Sp = TakeAll(mine.Sp) };
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return ProgramStandard();
        }

        private static bool SameSet(StandardSet a, StandardSet b)
        {
            for (int i = 0; i < StandardRows; i++)
                if (a.Labels[i] != b.Labels[i] || a.Run[i] != b.Run[i] || a.Sp[i] != b.Sp[i]) return false;
            return true;
        }

        // THE WINDOW BEHIND THE GREEN BUTTON (his design, 2026-11-27): all the standard macros, in boxes he can
        // change. He accepts them as they are, or edits and then confirms. CONFIRM writes them into F1 to F12 here
        // (nothing reaches the keyer until Save, as before) AND makes them the updated standard: the green button
        // opens with them from then on, all twelve. Until he has one, F9 to F12 open with what he has there now
        // - the program's set has nothing for them, and a Confirm must not wipe his own texts.
        private void ShowStandardTexts()
        {
            var dialog = new Window
            {
                Title = "Standard contest texts",
                Owner = this,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize
            };
            dialog.SetResourceReference(BackgroundProperty, "WindowBg");

            var labels = new TextBox[StandardRows];
            var run = new TextBox[StandardRows];
            var sp = new TextBox[StandardRows];

            // THE SHORTCUTS HERE TOO (his request, 2026-11-27), so the macros can be written by clicking.
            TextBox lastBox = null;
            dialog.PreviewGotKeyboardFocus += (s2, e2) =>
            {
                var box = e2.NewFocus as TextBox;
                if (box != null && box.MaxLength == MacroLength) lastBox = box;
            };
            var shortcutsFrame = BuildShortcutsFrame(() => lastBox);
            shortcutsFrame.Margin = new Thickness(16, 0, 0, 0);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(NameBoxWidth + 10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MacroBoxWidth + 10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(MacroBoxWidth + 10) });
            for (int r = 0; r <= StandardRows; r++) grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
            grid.Children.Add(Heading("Key", 0, 0));
            grid.Children.Add(Heading("Button text", 1, 0));
            grid.Children.Add(Heading("Run macro", 2, 0));
            grid.Children.Add(Heading("S&P macro", 3, 0));
            for (int i = 0; i < StandardRows; i++)
            {
                int row = i + 1;
                grid.Children.Add(KeyName("F" + (i + 1), row));
                labels[i] = Cell(string.Empty, 1, row);
                run[i] = Cell(string.Empty, 2, row, MacroLength);
                sp[i] = Cell(string.Empty, 3, row, MacroLength);
                CwKeyboardWindow.HoldToKeycap(labels[i], CwKeyboardWindow.KeycapRoom, "Consolas", 16, dialog);
                grid.Children.Add(AsKeycap(labels[i], labels[i]));
                grid.Children.Add(run[i]);
                grid.Children.Add(sp[i]);
            }

            var said = new TextBlock { FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            said.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            Action<StandardSet> show = set =>
            {
                for (int i = 0; i < StandardRows; i++)
                {
                    labels[i].Text = set.Labels[i];
                    run[i].Text = set.Run[i];
                    sp[i].Text = set.Sp[i];
                }
            };
            Func<StandardSet> read = () =>
            {
                var set = new StandardSet { Labels = new string[StandardRows], Run = new string[StandardRows], Sp = new string[StandardRows] };
                for (int i = 0; i < StandardRows; i++)
                {
                    set.Labels[i] = (labels[i].Text ?? string.Empty).Trim();
                    set.Run[i] = (run[i].Text ?? string.Empty).Trim();
                    set.Sp[i] = (sp[i].Text ?? string.Empty).Trim();
                }
                return set;
            };
            bool ownKept = System.IO.File.Exists(StandardSetPath);
            var opened = LoadStandard();
            if (!ownKept)
                for (int i = 8; i < StandardRows; i++)
                {
                    opened.Labels[i] = (_labels[i].Text ?? string.Empty).Trim();
                    opened.Run[i] = (_run[i].Text ?? string.Empty).Trim();
                    opened.Sp[i] = (_sp[i].Text ?? string.Empty).Trim();
                }

            // NO LINE SAYING WHOSE TEXTS THESE ARE (his request, 2026-11-27: "remove this line"). The line under
            // the table shows only if keeping them fails.
            show(opened);

            var confirm = new Button { Content = "Confirm", FontSize = 16, Height = 32, Width = 110, IsDefault = true };
            var cancel = new Button { Content = "Cancel", FontSize = 16, Height = 32, Width = 110, IsCancel = true, Margin = new Thickness(10, 0, 0, 0) };
            confirm.ToolTip = "Puts these into the keys and keeps them as your standard.\nNothing reaches the keyer until you press Save.";

            confirm.Click += (s2, e2) =>
            {
                var set = read();
                try
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(StandardSetPath));
                    System.IO.File.WriteAllText(StandardSetPath,
                        Newtonsoft.Json.JsonConvert.SerializeObject(set, Newtonsoft.Json.Formatting.Indented));
                }
                catch (Exception ex)
                {
                    Log.Swallow(ex);
                    said.Text = "Could not keep them: " + ex.Message;
                    said.Visibility = Visibility.Visible;
                    return;
                }
                Fill(_labels, set.Labels);
                Fill(_run, set.Run);
                Fill(_sp, set.Sp);
                dialog.DialogResult = true;
            };

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 16, 0, 0)
            };
            buttons.Children.Add(confirm);
            buttons.Children.Add(cancel);

            var top = new TextBlock
            {
                FontSize = 16,
                Margin = new Thickness(0, 0, 0, 10),
                Text = "The standard texts for F1 to F12. Accept them, or change them and then Confirm."
            };
            top.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var table = new StackPanel();
            table.Children.Add(grid);
            table.Children.Add(said);
            // Docked, as in the big window - the table on the left, the shortcuts on its right.
            var sides = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(shortcutsFrame, Dock.Right);
            sides.Children.Add(shortcutsFrame);
            sides.Children.Add(table);
            // ITS BOTTOM ON THE F12 BOXES' BOTTOM (his request, 2026-11-28): the frame is drawn down to the lower edge
            // of the last row, taken from where that box really lands. AT LEAST there, never shorter than its own
            // list: as a fixed height it cut off {WIPE}, {MACROSET:name} and {RUN:name} (seen 2026-12-12).
            var frameBorder = (Border)((Grid)shortcutsFrame).Children[0];
            sides.LayoutUpdated += (s2, e2) =>
            {
                TextBox last = sp[StandardRows - 1];
                if (!last.IsVisible || !shortcutsFrame.IsVisible) return;
                double bottom = last.TranslatePoint(new Point(0, last.ActualHeight), shortcutsFrame).Y;
                if (bottom > 0 && Math.Abs(shortcutsFrame.MinHeight - bottom) > 0.5)
                {
                    frameBorder.VerticalAlignment = VerticalAlignment.Stretch;
                    shortcutsFrame.MinHeight = bottom;
                }
            };

            var page = new StackPanel { Margin = new Thickness(16) };
            page.Children.Add(top);
            page.Children.Add(sides);
            // Confirm and Cancel centred on the whole window, not under the table alone (his screen, 2026-11-28).
            page.Children.Add(buttons);
            dialog.Content = page;

            CwKeyboardWindow.UseBigTooltips(dialog);
            WindowBounds.Attach(dialog, "CwStandardTexts");
            dialog.ShowDialog();
        }

        private static void Fill(TextBox[] boxes, string[] texts)
        {
            for (int i = 0; i < boxes.Length && i < texts.Length; i++) boxes[i].Text = texts[i];
        }

        private UIElement BuildButtons()
        {
            // SAVE, not OK. Nothing in this window is written until it is pressed, and "Save" says that
            // where "OK" only agrees with something.
            // EASY TO FIND (his request, 2026-12-01): bigger, and Save in the green of the standard-texts
            // button - the one thing in this window that writes anything.
            var ok = new Button
            {
                Content = "Save",
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20)),
                BorderThickness = new Thickness(1),
                Cursor = System.Windows.Input.Cursors.Hand,
                Width = 130,
                Height = 40
                // NOT IsDefault (his request, 2026-12-01): Enter in a box saved and closed the window. Enter
                // now ends the editing of the box, as Esc does - see the window's PreviewKeyDown.
            };
            var cancel = new Button
            {
                Content = "Cancel",
                FontSize = 18,
                Width = 130,
                Height = 40,
                Cursor = System.Windows.Input.Cursors.Hand,
                // NOT IsCancel (his request, 2026-12-01): Esc closed the whole window and threw away every
                // change in it. Esc now only ends the editing of the box he is in - see the window's
                // PreviewKeyDown. Cancel is a click (or the window's X).
                Margin = new Thickness(14, 0, 0, 0)
            };
            cancel.Click += (s, e) => DialogResult = false;

            ok.Click += (s, e) => { if (Save()) DialogResult = true; };

            var okCancel = new StackPanel { Orientation = Orientation.Horizontal };
            okCancel.Children.Add(ok);
            okCancel.Children.Add(cancel);

            // SAVE AND CANCEL, CENTRED. The standard-texts button no longer lives down here - it sits
            // above the Contest frame it fills, in BuildKeyerTable - so this row holds only the two
            // that end the window.
            var panel = new Grid { Margin = new Thickness(0, 20, 0, 0) };
            okCancel.HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(okCancel);

            return panel;
        }

        // The macros that were already wrong for this radio when the window opened: he is told of the ones he
        // wrote or changed now, not of the same old ones at every Save.
        private readonly HashSet<string> _toldBefore = new HashSet<string>();

        private static string CwRig()
        {
            var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
            return main == null ? null : main.CwRigOverCat();
        }

        private void TellOfSignsTheRadioCannotSend()
        {
            try
            {
                string rig = CwRig();
                var found = MacroSignCheck.InSets(_book, rig);
                found.RemoveAll(f => _toldBefore.Contains(f.Where + "|" + f.Macro));
                MacroSignCheck.Tell(found, rig, this);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // SAVE: every folder kept, and the one marked Active put where the macros are read from.
        private bool Save()
        {
            if (!FolderNamesOk()) return false;

            if (!int.TryParse((_repeatSeconds.Text ?? string.Empty).Trim(), out int repeatSeconds)
                || repeatSeconds < 1 || repeatSeconds > 60)
            {
                HolyMessageBox.ShowWarning("Type the seconds between repeats: a whole number from 1 to 60.",
                                           "CW Macros", this);
                _repeatSeconds.Focus();
                _repeatSeconds.SelectAll();
                return false;
            }

            StashShown();
            if (MacroSignCheck.TellMisplaced(MacroSignCheck.Misplaced(_book), this)) return false;
            CarryRenamesIntoMacros();

            var active = _book.Find(_pendingActive) ?? _book.Folders[0];
            MacroFolders.Apply(active.Values);
            _book.Active = active.Name;
            Properties.Settings.Default.CwShortNumbers = _shortNumbers.IsChecked == true;
            Properties.Settings.Default.MsgRepeatSeconds = repeatSeconds;
            MacroFolders.Save(_book);       // the folders, and the active one's macros, to disk

            // The main window's four faces redrawn from the folder that is now active.
            for (int i = 0; i < MsgButtons; i++)
            {
                try
                {
                    string text = (Properties.Settings.Default["CwMsgText" + (i + 1)] as string) ?? string.Empty;
                    if (_setMsgText != null) _setMsgText(i + 1, text);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            TellOfSignsTheRadioCannotSend();
            return true;
        }

        // Every box into the settings - the folder that is showing, on its way into its snapshot.
        private void WriteBoxesToSettings()
        {
            WriteColorsToSettings();

            var labels = new string[KeyerButtons];
            var run = new string[KeyerButtons];
            var sp = new string[KeyerButtons];
            var offLabels = new string[KeyerButtons];
            var off = new string[KeyerButtons];

            for (int i = 0; i < KeyerButtons; i++)
            {
                labels[i] = (_labels[i].Text ?? string.Empty).Trim();
                run[i] = (_run[i].Text ?? string.Empty).Trim();
                sp[i] = (_sp[i].Text ?? string.Empty).Trim();
                offLabels[i] = (_offLabels[i].Text ?? string.Empty).Trim();
                off[i] = (_off[i].Text ?? string.Empty).Trim();
            }

            CwKeyboardWindow.SaveLabels(CwKeyboardWindow.KeyerLabelsSetting, labels, KeyerButtons);
            CwKeyboardWindow.SaveBank(run, CwKeyboardWindow.Bank.Run);
            CwKeyboardWindow.SaveBank(sp, CwKeyboardWindow.Bank.Sp);

            CwKeyboardWindow.SaveLabels(CwKeyboardWindow.LabelsSettingName(CwKeyboardWindow.Bank.Off),
                                        offLabels, KeyerButtons);
            CwKeyboardWindow.SaveBank(off, CwKeyboardWindow.Bank.Off);

            // The ; and ' keys, all three sets.
            var extra = new Dictionary<CwKeyboardWindow.Bank, string[]>();
            for (int b = 0; b < ExtraBanks.Length; b++)
                extra[ExtraBanks[b]] = new[]
                {
                    (_extraBoxes[b, 0].Text ?? string.Empty).Trim(),
                    (_extraBoxes[b, 1].Text ?? string.Empty).Trim()
                };
            CwKeyboardWindow.SaveExtraKeys(extra);

            // THE NAMES ARE WRITTEN FIRST, and this is not tidiness. Handing a text to the main window
            // makes it redraw that button's face, and the face reads the name out of the setting - so
            // saving the names afterwards left every one of the four showing the name it had BEFORE the
            // editor was opened, which is exactly what the operator reported.
            // THE ANSWER SET FIRST: the CQ set's texts below redraw the main window's four faces, and
            // the faces may be showing this set.
            var ansLabels = new string[MsgButtons];
            var ansTexts = new string[MsgButtons];
            for (int i = 0; i < MsgButtons; i++)
            {
                ansLabels[i] = (_ansLabels[i].Text ?? string.Empty).Trim();
                ansTexts[i] = (_ansTexts[i].Text ?? string.Empty).Trim();
            }
            CwKeyboardWindow.SaveLabels(CwKeyboardWindow.AnsMsgLabelsSetting, ansLabels, MsgButtons);
            CwKeyboardWindow.SaveAnsMsgTexts(ansTexts);

            var msgLabels = new string[MsgButtons];
            for (int i = 0; i < MsgButtons; i++)
                msgLabels[i] = (_msgLabels[i].Text ?? string.Empty).Trim();

            CwKeyboardWindow.SaveLabels(CwKeyboardWindow.MsgLabelsSetting, msgLabels, MsgButtons);

            // Straight into the settings rather than through the main window: this may be a folder
            // that is not the active one, and the main window's faces must not show it.
            for (int i = 0; i < MsgButtons; i++)
            {
                try { Properties.Settings.Default["CwMsgText" + (i + 1)] = (_msgTexts[i].Text ?? string.Empty).Trim(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            try
            {
                Properties.Settings.Default.CwKeyerQrlText = (_qrlText.Text ?? string.Empty).Trim();
                Properties.Settings.Default.CwKeyerQrlOn = _qrlOn.IsChecked == true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Every box from the settings - a folder put there a moment before (ShowFolder).
        private void FillBoxesFromSettings()
        {
            string[] offLabels = CwKeyboardWindow.LoadBankLabels(CwKeyboardWindow.Bank.Off);
            string[] off = CwKeyboardWindow.LoadBank(CwKeyboardWindow.Bank.Off);
            string[] labels = CwKeyboardWindow.LoadBankLabels(CwKeyboardWindow.Bank.Run);
            string[] run = CwKeyboardWindow.LoadBank(CwKeyboardWindow.Bank.Run);
            string[] sp = CwKeyboardWindow.LoadBank(CwKeyboardWindow.Bank.Sp);
            for (int i = 0; i < KeyerButtons; i++)
            {
                _offLabels[i].Text = offLabels[i];
                _off[i].Text = off[i];
                _labels[i].Text = labels[i];
                _run[i].Text = run[i];
                _sp[i].Text = sp[i];
            }

            for (int b = 0; b < ExtraBanks.Length; b++)
            {
                string[] texts = CwKeyboardWindow.LoadExtraKeys(ExtraBanks[b]);
                for (int k = 0; k < ExtraKeys; k++) _extraBoxes[b, k].Text = texts[k];
            }

            string[] cqLabels = CwKeyboardWindow.ReadLabels(CwKeyboardWindow.MsgLabelsSetting, MsgButtons);
            string[] ansLabels = CwKeyboardWindow.ReadLabels(CwKeyboardWindow.AnsMsgLabelsSetting, MsgButtons);
            string[] ansTexts = CwKeyboardWindow.LoadAnsMsgTexts();
            for (int i = 0; i < MsgButtons; i++)
            {
                _msgLabels[i].Text = cqLabels[i];
                _ansLabels[i].Text = ansLabels[i];
                _ansTexts[i].Text = ansTexts[i];
                try { _msgTexts[i].Text = (Properties.Settings.Default["CwMsgText" + (i + 1)] as string) ?? string.Empty; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            _qrlText.Text = CwKeyboardWindow.QrlText();
            _qrlOn.IsChecked = CwKeyboardWindow.QrlOn;
            LoadColorsIntoBoxes();
        }

        // -- THE FOLDERS (his request, 2026-12-01) - see MacroFolders ------------------------------
        //
        // Tabs across the top like the Statistics window's folders: Main first, then his own, then +
        // to add one (a copy of Main). Beside them the shown folder's name, Active and Delete.
        //
        // THE SETTINGS ALWAYS HOLD THE ACTIVE FOLDER while this window is open, as they did when it
        // opened (_original): a folder is shown by putting it in the settings, reading the boxes from
        // them and putting _original straight back, all in one go, so nothing else ever reads a folder
        // that is not active. Nothing reaches the active macros until Save; Cancel leaves them as found.
        private MacroFolders.Book _book;
        private Dictionary<string, string> _original;
        private int _shown;
        private string _pendingActive;

        private StackPanel _folderTabs;
        // THE TABS SCROLL SIDEWAYS when there are more sets than fit (his report, 2026-12-03: with seven sets
        // the "+" had slid under the Name box). "+" has a place of its own, so it is always there; the arrows
        // show only while some tabs are out of sight.
        private ScrollViewer _tabScroller;
        private Button _tabLeft, _tabRight;
        // RENAMED ON THE TAB ITSELF (his request, 2026-12-03 - the Name box went): a click on the tab that is
        // already shown turns its name into a box. Enter or a click elsewhere keeps it, Esc puts the old one back.
        private TextBox _tabNameBox;
        private bool _tabNameUndo;
        private System.Windows.Threading.DispatcherTimer _renameTimer;
        private Border _colorSwatch;

        private void PickFolderColor()
        {
            var f = _book.Folders[_shown];
            Color current;
            try { current = (Color)ColorConverter.ConvertFromString(f.Color ?? MacroFolders.Palette[0]); }
            catch { current = Colors.White; }

            using (var dlg = new LiveColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                f.Color = string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B);
            }
            RefreshFolderBar();
        }
        private Button _activeBtn;
        private Button _deleteBtn;

        // Red Delete button. Its own template, because the standard one turns a coloured
        // button light blue under the mouse (white text on light blue cannot be read).
        // Greyed out when disabled (Main is shown).
        private static ControlTemplate RedButtonTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border), "bd");
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28)));
            border.SetValue(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0x8E, 0x1B, 0x1B)));
            border.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(3));
            border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
            var text = new FrameworkElementFactory(typeof(ContentPresenter), "cp");
            text.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            text.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(System.Windows.Documents.TextElement.ForegroundProperty, Brushes.White);
            text.SetValue(System.Windows.Documents.TextElement.FontWeightProperty, FontWeights.Bold);
            border.AppendChild(text);

            var t = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xA3, 0x1A, 0x1A)), "bd"));
            t.Triggers.Add(hover);
            var off = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
            off.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF4)), "bd"));
            off.Setters.Add(new Setter(Border.BorderBrushProperty, new SolidColorBrush(Color.FromRgb(0xAD, 0xB2, 0xB5)), "bd"));
            off.Setters.Add(new Setter(System.Windows.Documents.TextElement.ForegroundProperty, new SolidColorBrush(Color.FromRgb(0x83, 0x83, 0x83)), "cp"));
            off.Setters.Add(new Setter(System.Windows.Documents.TextElement.FontWeightProperty, FontWeights.Normal, "cp"));
            t.Triggers.Add(off);
            return t;
        }
        private Border _setFrame;

        private void InitFolders()
        {
            _book = MacroFolders.Load();
            _original = MacroFolders.Snapshot();
            var active = _book.Find(_book.Active);
            active.Values = new Dictionary<string, string>(_original);
            foreach (var f in MacroSignCheck.InSets(_book, CwRig())) _toldBefore.Add(f.Where + "|" + f.Macro);
            _shown = _book.Folders.IndexOf(active);
            _pendingActive = active.Name;
            // Each set's name as it was saved - Save compares, and carries a rename into the macros.
            _savedNames = new Dictionary<MacroFolders.Folder, string>();
            foreach (var f in _book.Folders) _savedNames[f] = f.Name;
        }
        private Dictionary<MacroFolders.Folder, string> _savedNames;

        // Every {MACROSET:old} in every set made {MACROSET:new} for each set renamed in this window.
        private void CarryRenamesIntoMacros()
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in _book.Folders)
            {
                string old;
                if (!_savedNames.TryGetValue(f, out old) || string.IsNullOrWhiteSpace(old)) continue;
                string now = (f.Name ?? string.Empty).Trim();
                if (now.Length > 0 && !string.Equals(old.Trim(), now, StringComparison.Ordinal)) map[old.Trim()] = now;
            }
            if (map.Count == 0) return;
            foreach (var f in _book.Folders)
                foreach (string key in new List<string>(f.Values.Keys))
                    f.Values[key] = MacroFolders.RenameMarks(f.Values[key], map);
            Log.Warn("CW macro sets renamed, their {MACROSET:} macros changed with them: " + string.Join(", ", map.Keys) + " -> " + string.Join(", ", map.Values));
            Contests.ContestMacroSets.Rename(map);   // and each contest's ticks follow the new names
        }

        // The boxes into the shown folder's snapshot; the settings back to the active folder.
        private void StashShown()
        {
            WriteBoxesToSettings();
            _book.Folders[_shown].Values = MacroFolders.Snapshot();
            RestoreOriginal();
        }

        private void RestoreOriginal()
        {
            MacroFolders.Apply(_original);
            try { Properties.Settings.Default.Save(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ShowFolder(int index)
        {
            _shown = Math.Max(0, Math.Min(index, _book.Folders.Count - 1));
            MacroFolders.Apply(_book.Folders[_shown].Values);
            FillBoxesFromSettings();
            RestoreOriginal();
            RefreshFolderBar();
        }

        private void SwitchFolder(int index)
        {
            if (index == _shown) return;
            StashShown();
            ShowFolder(index);
        }

        private void AddFolder()
        {
            StashShown();
            int n = 2;
            while (_book.Find("Set " + n) != null) n++;
            var copy = new MacroFolders.Folder
            {
                Name = "Set " + n,
                Color = MacroFolders.NextColor(_book),
                Values = new Dictionary<string, string>(_book.Folders[0].Values)
            };
            _book.Folders.Add(copy);
            ShowFolder(_book.Folders.Count - 1);
            // Its name ready to type over, on its own tab.
            Dispatcher.BeginInvoke(new Action(StartTabRename), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void DeleteShownFolder()
        {
            if (_shown == 0) return;
            string name = _book.Folders[_shown].Name;

            // USED BY A MACRO? Said before it goes (his request, 2026-12-01). Its name now, and the name
            // it was saved under if he renamed it here - the macros still say that one until Save.
            StashShown();
            var doomed = _book.Folders[_shown];
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { (name ?? string.Empty).Trim() };
            string saved;
            if (_savedNames.TryGetValue(doomed, out saved) && !string.IsNullOrWhiteSpace(saved)) names.Add(saved.Trim());
            int uses = 0;
            var usedIn = new List<string>();
            foreach (var f in _book.Folders)
            {
                if (f == doomed) continue;
                int here = 0;
                foreach (var v in f.Values.Values) here += MacroFolders.CountMarks(v, names);
                if (here > 0) { uses += here; usedIn.Add(f.Name); }
            }
            if (uses > 0)
            {
                string message = (uses == 1 ? "1 macro" : uses + " macros") + " in " + string.Join(", ", usedIn)
                               + " switch to \"" + name + "\".\nThey will not send until you change them.\n\nDelete \"" + name + "\" anyway?";
                if (!HolyMessageBox.ShowConfirm(message, "CW Macros", HolyMsgType.Warning, this,
                                                yesText: "Delete", noText: "Keep", enterSaysNo: true))
                    return;
            }

            _book.Folders.RemoveAt(_shown);
            if (string.Equals(_pendingActive, name, StringComparison.OrdinalIgnoreCase)) _pendingActive = MacroFolders.MainName;
            ShowFolder(0);
        }

        private bool FolderNamesOk()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in _book.Folders)
            {
                string name = (f.Name ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    HolyMessageBox.ShowWarning("Every macro set needs a name.", "CW Macros", this);
                    return false;
                }
                if (name.Length > MacroFolders.NameMaxLength)
                {
                    HolyMessageBox.ShowWarning("The macro set \"" + name + "\" has a name longer than "
                        + MacroFolders.NameMaxLength + " letters. Make it shorter.", "CW Macros", this);
                    return false;
                }
                if (!seen.Add(name))
                {
                    HolyMessageBox.ShowWarning("Two macro sets are called \"" + name + "\". Give one of them another name.", "CW Macros", this);
                    return false;
                }
                f.Name = name;
            }
            return true;
        }

        private UIElement BuildFolderBar()
        {
            _folderTabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom };

            _activeBtn = new Button
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Height = 32,
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(10, 0, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Makes this macro set the one the keys send from, when you press Save."
            };
            _activeBtn.Click += (s, e) => { _pendingActive = _book.Folders[_shown].Name; RefreshFolderBar(); };

            _deleteBtn = new Button
            {
                Content = "Delete",
                FontSize = 16,
                Height = 32,
                Padding = new Thickness(14, 0, 14, 0),
                Margin = new Thickness(10, 0, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Removes this macro set when you press Save. Main cannot be removed.",
                Template = RedButtonTemplate()
            };
            _deleteBtn.Click += (s, e) => DeleteShownFolder();

            // THE FOLDER'S COLOUR, a square to click - the same Windows colour picker as Customize Colors.
            _colorSwatch = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(4),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(10, 0, 0, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "This macro set's color - click to change it."
            };
            _colorSwatch.MouseLeftButtonUp += (s, e) => PickFolderColor();

            var controls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 6)
            };
            controls.Children.Add(_colorSwatch);
            controls.Children.Add(_activeBtn);
            controls.Children.Add(_deleteBtn);

            // The line the tabs stand on is the top of the set's frame below (see the constructor); the
            // shown tab hides it under itself, as in Statistics.
            // Tabs | arrows | + | Name, colour, Active, Delete - side by side, so nothing can cover anything.
            _tabScroller = new ScrollViewer
            {
                Content = _folderTabs,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalAlignment = VerticalAlignment.Bottom,
                Focusable = false
            };
            _tabScroller.PreviewMouseWheel += (s, e) =>
            {
                if (_tabScroller.ScrollableWidth <= 0) return;
                _tabScroller.ScrollToHorizontalOffset(_tabScroller.HorizontalOffset - e.Delta / 2.0);
                e.Handled = true;
            };
            _tabScroller.ScrollChanged += (s, e) => UpdateTabArrows();

            _tabLeft = TabArrow("◀", -1);
            _tabRight = TabArrow("▶", +1);
            var arrows = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(4, 0, 0, 4)
            };
            arrows.Children.Add(_tabLeft);
            arrows.Children.Add(_tabRight);

            var plus = FolderTab("+", false, FolderTabBrush, AddFolder, "Adds a macro set - a copy of Main.");
            plus.Margin = new Thickness(4, 0, 10, 2);
            controls.HorizontalAlignment = HorizontalAlignment.Left;

            // "+" right after the last tab while they all fit: the tabs, arrows and "+" are one left-aligned
            // grid, so it is only as wide as they need - and once that is more than the room, the tabs'
            // star column gives way and they scroll.
            var tabsAndPlus = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            tabsAndPlus.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabsAndPlus.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            tabsAndPlus.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(arrows, 1);
            Grid.SetColumn(plus, 2);
            tabsAndPlus.Children.Add(_tabScroller);
            tabsAndPlus.Children.Add(arrows);
            tabsAndPlus.Children.Add(plus);

            var bar = new Grid();
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(controls, 1);
            bar.Children.Add(tabsAndPlus);
            bar.Children.Add(controls);

            RefreshFolderBar();
            return bar;
        }

        private static readonly Brush FolderLineBrush = FrozenColor(0x15, 0x65, 0xC0);
        private static readonly Brush FolderTabBrush = FrozenColor(0xE3, 0xEC, 0xF7);
        private static readonly Brush ActiveGreen = FrozenColor(0x2E, 0x7D, 0x32);

        private void RefreshFolderBar()
        {
            if (_folderTabs == null) return;
            RefreshTabs();

            var shown = _book.Folders[_shown];
            _colorSwatch.Background = MacroFolders.BrushOf(shown);
            if (_setFrame != null) _setFrame.Background = MacroFolders.BrushOf(shown);
            RepaintSetKeys();   // a set's colour or name may have changed under a key that goes to it

            bool isActive = string.Equals(_pendingActive, shown.Name, StringComparison.OrdinalIgnoreCase);
            _activeBtn.Content = isActive ? "✓ Active" : "Active";
            _activeBtn.Background = isActive ? ActiveGreen : null;
            _activeBtn.Foreground = isActive ? Brushes.White : Brushes.Black;
            if (!isActive) _activeBtn.ClearValue(Control.BackgroundProperty);
            _activeBtn.IsHitTestVisible = !isActive;

            _deleteBtn.IsEnabled = _shown != 0;
            // NOT THERE AT ALL ON MAIN (his request, 2026-12-01) - a grey Delete looked like the red one
            // had gone. Hidden, not collapsed, so Name and Active do not jump when the tab changes.
            _deleteBtn.Visibility = _shown != 0 ? Visibility.Visible : Visibility.Hidden;
        }

        // ONE TAB PER FOLDER, drawn like the Statistics window's: rounded top, the shown one bold and
        // standing on the line; the active one green so it is found at a glance. "+" adds a folder.
        private void RefreshTabs()
        {
            if (_tabNameBox != null) EndTabRename(false);   // a name being typed is kept, not lost with its tab
            _folderTabs.Children.Clear();
            for (int i = 0; i < _book.Folders.Count; i++)
            {
                int index = i;
                var f = _book.Folders[i];
                bool shown = i == _shown;
                bool active = string.Equals(_pendingActive, f.Name, StringComparison.OrdinalIgnoreCase);
                // Each tab in its folder's own colour; the active one carries a tick.
                string name = string.IsNullOrWhiteSpace(f.Name) ? "(no name)" : f.Name;
                string tip = shown
                    ? (active ? "The active macro set - the keys send from it." : "The macro set shown below.")
                      + (index > 0 ? "\nClick to rename it." : "")
                    : (active ? "The active macro set - the keys send from it." : "Click to show this macro set.");
                _folderTabs.Children.Add(FolderTab(active ? "✓ " + name : name, shown, MacroFolders.BrushOf(f),
                                                   () =>
                                                   {
                                                       if (_closedByTab) return;
                                                       if (index == _shown) { if (index > 0) ScheduleTabRename(); }
                                                       else SwitchFolder(index);
                                                   },
                                                   tip + "\nDouble-click: make it active, save and close.",
                                                   () => { StopRenameTimer(); UseFolderNow(index); }));
            }
            // The shown tab scrolled into sight once the row is laid out.
            Dispatcher.BeginInvoke(new Action(ShowShownTab), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // A click on the shown tab renames it - but only once it is plain the click was not the first half
        // of a double-click (make active, save and close).
        private void ScheduleTabRename()
        {
            StopRenameTimer();
            _renameTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(System.Windows.Forms.SystemInformation.DoubleClickTime)
            };
            _renameTimer.Tick += (s, e) => { StopRenameTimer(); if (!_closedByTab && IsVisible) StartTabRename(); };
            _renameTimer.Start();
        }

        private void StopRenameTimer()
        {
            if (_renameTimer == null) return;
            _renameTimer.Stop();
            _renameTimer = null;
        }

        // The shown tab's name becomes a box, all of it selected. Main keeps its name.
        private void StartTabRename()
        {
            if (_shown <= 0 || _shown >= _folderTabs.Children.Count || _tabNameBox != null) return;
            var tab = _folderTabs.Children[_shown] as Border;
            if (tab == null) return;
            int index = _shown;
            string old = _book.Folders[index].Name ?? string.Empty;

            var box = new TextBox
            {
                Text = old,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                MinWidth = 70,
                MaxLength = MacroFolders.NameMaxLength,   // 10 letters: typing and pasting stop there
                Padding = new Thickness(2, 0, 2, 0),
                Margin = new Thickness(-4, -2, -4, -2),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "Type the new name. Enter keeps it, Esc puts the old one back."
            };
            box.PreviewTextInput += (s, e) =>
            {
                foreach (char c in e.Text)
                    if (!MacroFolders.NameCharOk(c)) { e.Handled = true; MainWindow.BeepRefusedKey(); return; }
            };
            // Pasted text keeps only what may be typed.
            DataObject.AddPastingHandler(box, (s, e) =>
            {
                string text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
                if (text == null) return;
                var kept = new string(System.Linq.Enumerable.ToArray(System.Linq.Enumerable.Where(text, MacroFolders.NameCharOk)));
                if (kept != text) { e.CancelCommand(); box.SelectedText = kept; }
            });
            box.LostKeyboardFocus += (s, e) => EndTabRename(true);

            _renameIndex = index;
            _renameOld = old;
            _tabNameBox = box;
            _tabNameUndo = false;
            tab.Child = box;
            box.Focus();
            box.SelectAll();
        }

        private int _renameIndex;
        private string _renameOld;

        // refresh false: the tabs are being redrawn anyway (another tab clicked, a colour picked) - the name is
        // only kept.
        private void EndTabRename(bool refresh)
        {
            var box = _tabNameBox;
            if (box == null) return;
            _tabNameBox = null;
            int index = _renameIndex;
            string old = _renameOld ?? string.Empty;
            string now = (box.Text ?? string.Empty).Trim();
            if (_tabNameUndo || now.Length == 0) now = old;   // Esc, or nothing left: the old name
            _tabNameUndo = false;
            if (index >= 0 && index < _book.Folders.Count && now != old)
            {
                _book.Folders[index].Name = now;
                if (string.Equals(_pendingActive, old, StringComparison.OrdinalIgnoreCase)) _pendingActive = now;
            }
            if (refresh) RefreshFolderBar();
        }

        private void ShowShownTab()
        {
            if (_tabScroller == null || _shown < 0 || _shown >= _folderTabs.Children.Count) return;
            try
            {
                var tab = (FrameworkElement)_folderTabs.Children[_shown];
                double left = tab.TransformToAncestor(_folderTabs).Transform(new Point(0, 0)).X;
                double right = left + tab.ActualWidth;
                if (_shown == _folderTabs.Children.Count - 1) _tabScroller.ScrollToRightEnd();   // the last: all the way
                else if (left < _tabScroller.HorizontalOffset) _tabScroller.ScrollToHorizontalOffset(left);
                else if (right > _tabScroller.HorizontalOffset + _tabScroller.ViewportWidth)
                    _tabScroller.ScrollToHorizontalOffset(right - _tabScroller.ViewportWidth);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            UpdateTabArrows();
        }

        private Button TabArrow(string text, int way)
        {
            var b = new Button
            {
                Content = text,
                FontSize = 16,
                Width = 30,
                Height = 30,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 2, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
                Visibility = Visibility.Collapsed,
                ToolTip = way < 0 ? "More macro sets to the left" : "More macro sets to the right"
            };
            b.Click += (s, e) => _tabScroller.ScrollToHorizontalOffset(_tabScroller.HorizontalOffset + way * 150);
            return b;
        }

        // The arrows only while some tabs are out of sight; each greyed out at its end.
        private void UpdateTabArrows()
        {
            if (_tabScroller == null || _tabLeft == null) return;
            bool overflow = _tabScroller.ScrollableWidth > 0.5;
            _tabLeft.Visibility = _tabRight.Visibility = overflow ? Visibility.Visible : Visibility.Collapsed;
            _tabLeft.IsEnabled = _tabScroller.HorizontalOffset > 0.5;
            _tabRight.IsEnabled = _tabScroller.HorizontalOffset < _tabScroller.ScrollableWidth - 0.5;
        }

        // DOUBLE-CLICK ON A TAB (his request, 2026-12-01): that set made active, everything saved and the
        // window closed - Active and Save in one go. The first click of the two has already shown it.
        private void UseFolderNow(int index)
        {
            if (index != _shown) SwitchFolder(index);
            _pendingActive = _book.Folders[index].Name;
            RefreshFolderBar();
            if (!Save()) return;
            // The second click's button-up still comes after this; showing a set then would put the
            // macros as they were when the window opened back over the ones just saved.
            _closedByTab = true;
            DialogResult = true;
        }
        private bool _closedByTab;

        private static Border FolderTab(string text, bool shown, Brush color, Action click, string tip, Action doubleClick = null)
        {
            var label = new TextBlock
            {
                Text = text,
                FontSize = 16,
                FontWeight = shown ? FontWeights.Bold : FontWeights.Normal,
                Foreground = Brushes.Black
            };
            var tab = new Border
            {
                Child = label,
                Background = color,
                BorderBrush = shown ? FolderLineBrush : FrozenColor(0x9E, 0xB4, 0xCC),
                BorderThickness = shown ? new Thickness(2, 2, 2, 0) : new Thickness(1, 1, 1, 0),
                CornerRadius = new CornerRadius(7, 7, 0, 0),
                // The shown tab reaches down over the line and hides it; the others stand on it.
                Padding = new Thickness(18, 5, 18, shown ? 7 : 5),
                Margin = new Thickness(0, 0, 3, shown ? 0 : 2),
                VerticalAlignment = VerticalAlignment.Bottom,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = tip
            };
            tab.MouseLeftButtonUp += (s, e) => click();
            // The tabs are rebuilt by the first click, so the second lands on a new tab - WPF counts the
            // clicks by time and place, not by element, so ClickCount is still 2 here.
            if (doubleClick != null)
                tab.MouseLeftButtonDown += (s, e) => { if (e.ClickCount == 2) { e.Handled = true; doubleClick(); } };
            return tab;
        }
    }

    /// <summary>
    /// MACRO FOLDERS (his request, 2026-12-01). Every CW macro this program has - the keyer's twelve
    /// in Gen, Run and S&amp;P with their names, the ; and ' keys, the four Macro buttons in both sets
    /// with their names, and the QRL question - is one FOLDER. "Main" is the one there always was (its
    /// name cannot be changed); more can be added, each starting as a copy of Main, named, edited and
    /// made active. A macro carrying {MACROSET:name} makes that folder active after it has gone out.
    ///
    /// THE ACTIVE FOLDER LIVES WHERE THE MACROS ALWAYS LIVED - the ordinary settings below - so nothing
    /// that sends or shows a macro had to change. The others are kept as snapshots of those same
    /// settings in CwMacroFoldersJson, and making one active swaps the snapshots over.
    /// </summary>
    // -- THE MACROS IN ONE FILE, THE SAME FOR EVERY COPY OF HOLYLOGGER (his request, 2026-12-01) --------------
    //
    // Settings live in a user.config per program location and version, so the copy Visual Studio builds and the
    // installed copy each had macros of their own - he wrote macros while developing and the installed program
    // did not have them. Every CW macro (MacroFolders.Keys) and the macro sets (CwMacroFoldersJson) are now kept
    // also in cw_macros.json beside the log (%LOCALAPPDATA%\4Z1KD\HolyLogger), which every copy reads at start
    // and writes at every settings save. The file wins at start; with no file yet, it is written from the
    // settings as they are - so an upgrading operator keeps exactly the macros he had.
    internal static class MacroStore
    {
        private static string _lastWritten;

        private static string[] AllKeys
        {
            get
            {
                var keys = new List<string>(MacroFolders.Keys);
                keys.Add("CwMacroFoldersJson");
                return keys.ToArray();
            }
        }

        private static string FilePath
        {
            get
            {
                var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                    fvi.CompanyName ?? "4Z1KD", fvi.ProductName ?? "HolyLogger");
                System.IO.Directory.CreateDirectory(dir);
                return System.IO.Path.Combine(dir, "cw_macros.json");
            }
        }

        // At start, once, after the settings have been upgraded: the file into the settings (or the settings
        // into a new file), and from then on every save of the settings writes the file again.
        //
        // A PROFILE IN USE WINS (profile sync, 2026-12-22). The profile was applied a moment before this
        // (App, ApplyActiveProfileAtStartup), and the file then put the OLD macros back over it - so
        // macros that came from his other computer, or from a profile he switched to, were lost at every
        // start. With a profile in use, its macros are kept and the file is written from them.
        internal static void Start()
        {
            try
            {
                string path = FilePath;
                bool profileInUse = ProfileManager.Exists(ProfileManager.ActiveProfile);
                if (!profileInUse && System.IO.File.Exists(path))
                {
                    var values = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(
                                     System.IO.File.ReadAllText(path, Encoding.UTF8));
                    if (values != null && Differs(values))
                    {
                        Put(values);
                        try { Properties.Settings.Default.Save(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }
                }
                Write();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            Properties.Settings.Default.SettingsSaving += (s, e) => Write();
        }

        private static Dictionary<string, string> Read()
        {
            var values = new Dictionary<string, string>();
            foreach (string key in AllKeys)
            {
                try
                {
                    object v = Properties.Settings.Default[key];
                    values[key] = v == null ? string.Empty : Convert.ToString(v, CultureInfo.InvariantCulture);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            return values;
        }

        private static bool Differs(Dictionary<string, string> values)
        {
            var now = Read();
            foreach (var kv in values)
            {
                string mine;
                if (now.TryGetValue(kv.Key, out mine) && !string.Equals(mine, kv.Value ?? string.Empty, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static void Put(Dictionary<string, string> values)
        {
            foreach (string key in AllKeys)
            {
                string v;
                if (!values.TryGetValue(key, out v)) continue;
                try
                {
                    var type = Properties.Settings.Default.Properties[key].PropertyType;
                    if (type == typeof(bool)) Properties.Settings.Default[key] = string.Equals(v, "True", StringComparison.OrdinalIgnoreCase);
                    else Properties.Settings.Default[key] = v ?? string.Empty;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // Only when something in it changed - the settings are saved for many reasons (window sizes...).
        // Written beside and then swapped in, so a crash half way never leaves half a file.
        private static void Write()
        {
            try
            {
                string json = Newtonsoft.Json.JsonConvert.SerializeObject(Read(), Newtonsoft.Json.Formatting.Indented);
                if (string.Equals(json, _lastWritten, StringComparison.Ordinal)) return;
                string path = FilePath;
                if (System.IO.File.Exists(path) && string.Equals(System.IO.File.ReadAllText(path, Encoding.UTF8), json, StringComparison.Ordinal))
                {
                    _lastWritten = json;
                    return;
                }
                string temp = path + ".new";
                System.IO.File.WriteAllText(temp, json, new UTF8Encoding(false));
                if (System.IO.File.Exists(path)) System.IO.File.Replace(temp, path, null);
                else System.IO.File.Move(temp, path);
                _lastWritten = json;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }

    // -- EACH MACRO'S OWN KEY COLOUR (his request, 2026-12-03) ----------------------------------------------------
    //
    // A colour he picks per macro, worn by the key that sends it - the keyer's F-keys (per bar: Gen, Run, S&P) and
    // the main window's four Macro buttons (per group: CQ, ANS). No colour = the key as it always was. One setting,
    // CwMacroColorsJson, { "Run3": "#FFCC80", "Cq1": "#C8E6C9", ... }; it is one of MacroFolders.Keys, so every
    // macro set has colours of its own and the shared macro file carries them. Ids: Off1-12, Run1-12, Sp1-12,
    // Cq1-4, Ans1-4 (1-based, as the keys are numbered).
    internal static class MacroColors
    {
        internal static Dictionary<string, string> Load()
        {
            try
            {
                string json = Properties.Settings.Default.CwMacroColorsJson;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var d = Newtonsoft.Json.JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                    if (d != null) return d;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return new Dictionary<string, string>();
        }

        // Into the settings only; the caller saves.
        internal static void Put(Dictionary<string, string> colors)
        {
            var keep = new Dictionary<string, string>();
            if (colors != null)
                foreach (var kv in colors)
                    if (!string.IsNullOrWhiteSpace(kv.Value)) keep[kv.Key] = kv.Value;
            try { Properties.Settings.Default.CwMacroColorsJson = keep.Count == 0 ? string.Empty : Newtonsoft.Json.JsonConvert.SerializeObject(keep); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal static string IdFor(CwKeyboardWindow.Bank bank, int index)
        {
            string prefix = bank == CwKeyboardWindow.Bank.Off ? "Off" : bank == CwKeyboardWindow.Bank.Sp ? "Sp" : "Run";
            return prefix + (index + 1).ToString(CultureInfo.InvariantCulture);
        }

        internal static string MsgId(bool answerSet, int messageNumber)
        {
            return (answerSet ? "Ans" : "Cq") + messageNumber.ToString(CultureInfo.InvariantCulture);
        }

        // The brush for one id, or null when he has chosen none.
        internal static Brush BrushFor(string id)
        {
            string hex;
            if (!Load().TryGetValue(id, out hex)) return null;
            return ToBrush(hex);
        }

        // A DARK COLOUR TAKES WHITE WRITING (his request, 2026-12-03: black on dark blue could not be read).
        // Perceived brightness, the usual 0.299 / 0.587 / 0.114 weights; below 140 of 255 the writing goes white.
        internal static bool IsDark(Brush background)
        {
            var solid = background as SolidColorBrush;
            if (solid == null) return false;
            var c = solid.Color;
            return 0.299 * c.R + 0.587 * c.G + 0.114 * c.B < 140;
        }

        internal static readonly Brush LightKeyLine = MakeFrozen(Color.FromRgb(0xE0, 0xE0, 0xE0));   // the F-key line on a dark key

        private static Brush MakeFrozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        internal static Brush ToBrush(string hex)
        {
            if (string.IsNullOrWhiteSpace(hex)) return null;
            try
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                b.Freeze();
                return b;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }
    }

    // MACROS THE RADIO CANNOT SEND (his request, 2026-12-12: "any time the user selects a rig ... and every time
    // he edits a macro"). Only over CAT, and only the signs: <SK>, <AS> and the ^ ones - see CwRadio.SignTrouble.
    // He is told and nothing is changed: the macro may be meant for his other radio.
    internal static class MacroSignCheck
    {
        internal sealed class Found
        {
            public string Where;        // "Main, keyer F3 Run"
            public string Macro;
            public string Sign;         // "<SK>"
        }

        private const int MostLines = 12;

        // Every macro of every set that this radio cannot send. rigType null or not one HolyLogger keys: none.
        internal static List<Found> InSets(MacroFolders.Book book, string rigType)
        {
            var found = new List<Found>();
            if (book == null || string.IsNullOrWhiteSpace(rigType) || !CwRadio.CanKeyCw(rigType)) return found;

            foreach (var set in book.Folders)
                foreach (var macro in MacrosIn(set.Values))
                {
                    string sign = SignIn(macro.Value, rigType);
                    if (sign != null) found.Add(new Found { Where = set.Name + ", " + macro.Key, Macro = macro.Value, Sign = sign });
                }
            return found;
        }

        // The sign in this macro that the radio cannot send, as it is shown - null when there is none.
        internal static string SignIn(string macro, string rigType)
        {
            if (string.IsNullOrWhiteSpace(macro) || string.IsNullOrWhiteSpace(rigType) || !CwRadio.CanKeyCw(rigType)) return null;
            string text = CwMacroMarks.SignsFromLongForms(
                MacroPrograms.WithoutRunMarks(MacroFolders.WithoutFolderMarks(macro)));
            int at, length;
            return CwRadio.SignTrouble(rigType, text, out at, out length) == null
                 ? null : CwRadio.ShownSigns(text.Substring(at, length));
        }

        internal static void Tell(List<Found> found, string rigType, Window owner)
        {
            if (found == null || found.Count == 0) return;

            var text = new StringBuilder();
            text.Append("Your radio, ").Append(rigType).Append(", cannot send these signs over CAT:\n\n");
            for (int i = 0; i < found.Count && i < MostLines; i++)
                text.Append(found[i].Where).Append(":  ").Append(found[i].Sign).Append('\n');
            if (found.Count > MostLines) text.Append("and ").Append(found.Count - MostLines).Append(" more.\n");
            text.Append("\nThese macros will not be sent. Change them, or key the radio from a COM port: "
                        + "Options, General, CW via.");
            HolyMessageBox.ShowWarning(text.ToString(), "CW Macros", owner);
        }

        // {LOG}, {WIPE}, {MACROSET:name} or {RUN:name} between > and <, in any set (CwRadio.ActionBetweenSpeedMarks).
        internal static List<Found> Misplaced(MacroFolders.Book book)
        {
            var found = new List<Found>();
            foreach (var set in book.Folders)
                foreach (var macro in MacrosIn(set.Values))
                {
                    string token = CwRadio.ActionBetweenSpeedMarks(macro.Value);
                    if (token != null) found.Add(new Found { Where = set.Name + ", " + macro.Key, Macro = macro.Value, Sign = token });
                }
            return found;
        }

        // True when there was something to say: then nothing is saved and the window stays open.
        internal static bool TellMisplaced(List<Found> found, Window owner)
        {
            if (found.Count == 0) return false;
            HolyMessageBox.ShowWarning(MisplacedText(found), "CW Macros", owner);
            return true;
        }

        internal static string MisplacedText(List<Found> found)
        {
            var text = new StringBuilder("These cannot stand between the > and < signs:\n\n");
            for (int i = 0; i < found.Count && i < MostLines; i++)
                text.Append(found[i].Where).Append(":  ").Append(found[i].Sign).Append('\n');
            if (found.Count > MostLines) text.Append("and ").Append(found.Count - MostLines).Append(" more.\n");
            return text.Append("\nMove them outside the signs and save again.").ToString();
        }

        private static IEnumerable<KeyValuePair<string, string>> MacrosIn(Dictionary<string, string> values)
        {
            foreach (var bank in new[] { new[] { "CwKeyerButtonsOffJson", "" }, new[] { "CwKeyerButtonsJson", " Run" },
                                         new[] { "CwKeyerButtonsSpJson", " S&P" } })
            {
                string[] keys = Texts<string[]>(values, bank[0]);
                for (int i = 0; keys != null && i < keys.Length; i++)
                    yield return new KeyValuePair<string, string>("keyer F" + (i + 1) + bank[1], keys[i]);
            }

            var extra = Texts<Dictionary<string, string[]>>(values, "CwKeyerExtraKeysJson");
            if (extra != null)
                foreach (var bank in extra)
                    for (int i = 0; bank.Value != null && i < bank.Value.Length; i++)
                        yield return new KeyValuePair<string, string>(
                            "keyer key " + (i == 0 ? ";" : "'") + (bank.Key == "Run" ? " Run" : bank.Key == "Sp" ? " S&P" : ""), bank.Value[i]);

            for (int i = 1; i <= 4; i++)
            {
                string cq;
                if (values.TryGetValue("CwMsgText" + i, out cq)) yield return new KeyValuePair<string, string>("Msg " + i + " CQ", cq);
            }

            string[] answers = Texts<string[]>(values, "CwMsgAnsTextsJson");
            for (int i = 0; answers != null && i < answers.Length; i++)
                yield return new KeyValuePair<string, string>("Msg " + (i + 1) + " ANS", answers[i]);

            string asks;
            if (values.TryGetValue("CwKeyerQrlText", out asks)) yield return new KeyValuePair<string, string>("the QRL? question", asks);
        }

        private static T Texts<T>(Dictionary<string, string> values, string key) where T : class
        {
            try
            {
                string json;
                return values.TryGetValue(key, out json) && !string.IsNullOrWhiteSpace(json)
                     ? Newtonsoft.Json.JsonConvert.DeserializeObject<T>(json) : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }
    }

    internal static class MacroFolders
    {
        internal const string MainName = "Main";
        // AT MOST 10 LETTERS (his decision, 2026-12-02): the set's name stands in the title bar just before
        // the UTC clock, in a place worked out for 10 letters (MainWindow.PlaceTitleMacroSet).
        internal const int NameMaxLength = 10;

        // Every setting a folder holds. (MacroStore below keeps the same ones in its shared file.)
        internal static readonly string[] Keys =
        {
            "CwKeyerButtonsJson", "CwKeyerButtonsSpJson", "CwKeyerButtonsOffJson",
            "CwKeyerLabelsJson", "CwKeyerLabelsOffJson", "CwKeyerExtraKeysJson",
            "CwMsgText1", "CwMsgText2", "CwMsgText3", "CwMsgText4", "CwMsgLabelsJson",
            "CwMsgAnsTextsJson", "CwMsgAnsLabelsJson",
            "CwKeyerQrlText", "CwKeyerQrlLabel", "CwKeyerQrlOn",
            "CwMacroColorsJson"     // each macro's own key colour (MacroColors), his request 2026-12-03
        };

        internal sealed class Folder
        {
            public string Name;
            // ITS OWN COLOUR (his request, 2026-12-01), "#RRGGBB", chosen with the same Windows colour
            // picker Customize Colors uses. On its tab here and behind its name on the keyer's bar.
            public string Color;
            public Dictionary<string, string> Values = new Dictionary<string, string>();
        }

        // Light colours, so black writing reads on every one. Main takes the first; a new folder the
        // first that no other folder has yet.
        internal static readonly string[] Palette =
            { "#DCE8F5", "#FFE0B2", "#E1BEE7", "#C8E6C9", "#FFF9C4", "#F8BBD0", "#B2EBF2", "#D7CCC8" };

        internal static string NextColor(Book book)
        {
            foreach (string c in Palette)
            {
                bool used = false;
                foreach (var f in book.Folders) if (string.Equals(f.Color, c, StringComparison.OrdinalIgnoreCase)) used = true;
                if (!used) return c;
            }
            return Palette[book.Folders.Count % Palette.Length];
        }

        internal static Brush BrushOf(Folder f)
        {
            try
            {
                var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(
                            string.IsNullOrWhiteSpace(f == null ? null : f.Color) ? Palette[0] : f.Color));
                b.Freeze();
                return b;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return Brushes.White; }
        }

        internal static Brush ActiveBrush
        {
            get { try { var b = Load(); return BrushOf(b.Find(b.Active)); } catch (Exception swallowed) { Log.Swallow(swallowed); return Brushes.White; } }
        }

        internal sealed class Book
        {
            public string Active = MainName;
            public List<Folder> Folders = new List<Folder>();

            internal Folder Find(string name)
            {
                foreach (var f in Folders)
                    if (string.Equals(f.Name, (name ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase)) return f;
                return null;
            }
        }

        // Main always there and always first; the active name always one that exists.
        internal static Book Load()
        {
            Book book = null;
            try
            {
                string json = Properties.Settings.Default.CwMacroFoldersJson;
                if (!string.IsNullOrWhiteSpace(json)) book = Newtonsoft.Json.JsonConvert.DeserializeObject<Book>(json);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            if (book == null) book = new Book();
            if (book.Folders == null) book.Folders = new List<Folder>();
            book.Folders.RemoveAll(f => f == null || string.IsNullOrWhiteSpace(f.Name));

            var main = book.Find(MainName);
            if (main == null) { main = new Folder { Name = MainName }; book.Folders.Insert(0, main); }
            else if (book.Folders.IndexOf(main) != 0) { book.Folders.Remove(main); book.Folders.Insert(0, main); }
            main.Name = MainName;
            foreach (var f in book.Folders) if (f.Values == null) f.Values = new Dictionary<string, string>();
            if (string.IsNullOrWhiteSpace(main.Color)) main.Color = Palette[0];
            foreach (var f in book.Folders) if (string.IsNullOrWhiteSpace(f.Color)) f.Color = NextColor(book);

            if (book.Find(book.Active) == null) book.Active = MainName;
            book.Active = book.Find(book.Active).Name;
            return book;
        }

        internal static void Save(Book book)
        {
            try
            {
                Properties.Settings.Default.CwMacroFoldersJson = Newtonsoft.Json.JsonConvert.SerializeObject(book);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            // The main window's title bar shows the active set - told here, whoever saved.
            try { Saved?.Invoke(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal static event Action Saved;

        internal static string ActiveName
        {
            get { try { return Load().Active; } catch (Exception swallowed) { Log.Swallow(swallowed); return MainName; } }
        }

        // What the settings hold now - the active folder.
        internal static Dictionary<string, string> Snapshot()
        {
            var values = new Dictionary<string, string>();
            foreach (string key in Keys)
            {
                try
                {
                    object v = Properties.Settings.Default[key];
                    values[key] = v == null ? string.Empty : Convert.ToString(v, CultureInfo.InvariantCulture);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            return values;
        }

        // Puts a folder into the settings. Not saved to disk here - the caller decides when.
        internal static void Apply(Dictionary<string, string> values)
        {
            if (values == null) return;
            foreach (string key in Keys)
            {
                string v;
                // A set saved before key colours existed has none - not the colours of the set shown before it.
                if (!values.TryGetValue(key, out v))
                {
                    if (key != "CwMacroColorsJson") continue;
                    v = string.Empty;
                }
                try
                {
                    var type = Properties.Settings.Default.Properties[key].PropertyType;
                    if (type == typeof(bool)) Properties.Settings.Default[key] = string.Equals(v, "True", StringComparison.OrdinalIgnoreCase);
                    else Properties.Settings.Default[key] = v ?? string.Empty;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // MAKES A FOLDER ACTIVE - from the {MACROSET:name} macro. The folder that was active is kept as it
        // is now, the new one goes into the settings. False when there is no folder of that name.
        internal static bool Activate(string name)
        {
            var book = Load();
            var target = book.Find(name);
            if (target == null) return false;
            if (string.Equals(target.Name, book.Active, StringComparison.OrdinalIgnoreCase)) return true;

            var current = book.Find(book.Active);
            if (current != null) current.Values = Snapshot();
            Apply(target.Values);
            book.Active = target.Name;
            Save(book);
            Log.Warn("CW macro set now active: " + target.Name);
            return true;
        }

        // {MACROSET:name} in a stored macro: the name, or null. The first one counts. Spelled {SET:name}
        // for a few hours on 2026-12-01 until he chose MACROSET; the short form still works, so a macro
        // written then is not sent out as text.
        private static readonly System.Text.RegularExpressions.Regex FolderMark =
            new System.Text.RegularExpressions.Regex(@"\{(?:MACRO)?SET:([^}]*)\}",System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal static string FolderIn(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            var m = FolderMark.Match(text);
            return m.Success ? m.Groups[1].Value.Trim() : null;
        }

        internal static string WithoutFolderMarks(string text)
        {
            return string.IsNullOrEmpty(text) ? text : FolderMark.Replace(text, string.Empty);
        }

        // CLICK THE ACTIVE SET'S NAME - on the main title bar or the keyer's bar - FOR A LIST OF THEM ALL
        // (his request, 2026-12-01): each with its colour, the active one ticked; picking one makes it active.
        internal static void ShowPickList(FrameworkElement under, Action<string> activate)
        {
            Book book;
            try { book = Load(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return; }

            var menu = new ContextMenu
            {
                PlacementTarget = under,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                FontSize = 16
            };
            foreach (var f in book.Folders)
            {
                string name = f.Name;
                bool active = string.Equals(name, book.Active, StringComparison.OrdinalIgnoreCase);
                // In a contest log, only the sets it uses (Contest Settings > Macros, his request 2026-12-03).
                if (!active && !Contests.ContestMacroSets.IsAllowed(name)) continue;
                var item = new MenuItem
                {
                    // The tick in the name, as on the tabs in CW Macros (a checked MenuItem hides its icon).
                    Header = active ? "✓ " + name : name,
                    FontSize = 16,
                    FontWeight = active ? FontWeights.Bold : FontWeights.Normal,
                    Icon = new Border
                    {
                        Width = 16,
                        Height = 16,
                        CornerRadius = new CornerRadius(3),
                        BorderBrush = Brushes.Black,
                        BorderThickness = new Thickness(1),
                        Background = BrushOf(f)
                    }
                };
                item.Click += (s, e) => { if (!active) activate(name); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        // A KEY THAT SWITCHES SETS IS PAINTED IN THE COLOUR OF THE SET IT GOES TO, with an arrow before its
        // name (his request, 2026-12-01). The brush, or null when the macro switches nothing.
        internal const string SwitchArrow = "→ ";
        internal static Brush TargetBrush(string macroText)
        {
            string name = FolderIn(macroText);
            if (name == null) return null;
            try { var f = Load().Find(name); return f == null ? null : BrushOf(f); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // A RENAMED SET TAKES ITS MACROS WITH IT (his request, 2026-12-01): every {MACROSET:old} in the
        // text becomes {MACROSET:new}. One pass over a whole old->new map, so two sets that swapped names
        // are not turned into each other twice.
        internal static string RenameMarks(string text, IDictionary<string, string> oldToNew)
        {
            if (string.IsNullOrEmpty(text) || oldToNew == null || oldToNew.Count == 0) return text;
            return FolderMark.Replace(text, m =>
            {
                string now;
                return oldToNew.TryGetValue(m.Groups[1].Value.Trim(), out now) ? "{MACROSET:" + now + "}" : m.Value;
            });
        }

        // How many {MACROSET:...} marks in the text name one of these sets.
        internal static int CountMarks(string text, ICollection<string> names)
        {
            if (string.IsNullOrEmpty(text) || names == null || names.Count == 0) return 0;
            int count = 0;
            foreach (System.Text.RegularExpressions.Match m in FolderMark.Matches(text))
                if (names.Contains(m.Groups[1].Value.Trim())) count++;
            return count;
        }

        // What a folder name may hold: what a macro box lets him type, less the macro marks.
        internal static bool NameCharOk(char c)
        {
            return char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '.' || c == '/';
        }
    }
}
