using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace HolyLogger
{
    public enum HolyMsgType { Info, Success, Warning, Error }

    public partial class HolyMessageBox : Window
    {
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern IntPtr SetFocus(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern IntPtr SetActiveWindow(IntPtr hWnd);
        [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
        [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

        public bool Confirmed { get; private set; }

        // WHICH of up to three buttons was pressed: 1 = the Yes button, 2 = the extra button, 0 = No,
        // Escape, or the X. Confirmed stays exactly what it always was - true only for Yes - so no
        // caller that asks a plain question has to know this exists.
        public int Choice { get; private set; }

        // CLOSED WITHOUT ANSWERING - the X or Esc, rather than any of the buttons. Starts true and is
        // cleared by the button handlers, so a window that is simply shut is never read as a pressed
        // button. Callers that ask a question with consequences (open another window, delete, upload)
        // can then leave everything alone instead of doing what the last button would have done.
        public bool Dismissed { get; private set; } = true;

        // **BOLD** in a message becomes bold on screen. Menu paths and button names have to stand out
        // from the sentence around them - "select Tools > Log Workshop and press Log Verifier" is three
        // things to find in a program, buried in prose - and a message box that takes only a flat
        // string had no way to say so. Two asterisks either side, the convention everybody already
        // knows from chat and Markdown.
        //
        // A message with no asterisks is set as plain text exactly as before, so no existing caller
        // changes behaviour. An odd number of markers means somebody wrote a literal asterisk: the
        // trailing piece is added as plain text rather than swallowed.
        private void SetMessage(string message) => SetMessage(MessageText, message);

        private void SetMessage(System.Windows.Controls.TextBlock target, string message)
        {
            string text = message ?? string.Empty;
            if (text.IndexOf("**", StringComparison.Ordinal) < 0 && text.IndexOf("##", StringComparison.Ordinal) < 0
                && text.IndexOf("%%", StringComparison.Ordinal) < 0)
            {
                target.Text = text;
                return;
            }

            target.Text = string.Empty;
            target.Inlines.Clear();
            AddMarkup(target, text);
        }

        // Appends text to whatever is already in the message, turning **...** into bold. Separate from
        // SetMessage so a caller can add a line AFTER the links it put below the message.
        private void AddMarkup(string text) => AddMarkup(MessageText, text);

        private void AddMarkup(System.Windows.Controls.TextBlock target, string text)
        {
            if (string.IsNullOrEmpty(text)) return;

            // ##BLUE## as well (2026-12-06): a NAME the reader must not run together with the words
            // around it - "Log4OM_80M   -   146 QSOs" read as though the count were part of the name.
            // %%GREEN%% too (2026-12-21): the "agree" of the Log Fixer, bold and green as in its list.
            int at = 0;
            bool bold = false, blue = false, green = false;
            while (at < text.Length)
            {
                int b = text.IndexOf("**", at, StringComparison.Ordinal);
                int h = text.IndexOf("##", at, StringComparison.Ordinal);
                int g = text.IndexOf("%%", at, StringComparison.Ordinal);
                int mark = -1;
                foreach (int m in new[] { b, h, g }) if (m >= 0 && (mark < 0 || m < mark)) mark = m;
                string piece = mark < 0 ? text.Substring(at) : text.Substring(at, mark - at);

                if (piece.Length > 0)
                {
                    var run = new System.Windows.Documents.Run(piece);
                    if (bold) run.FontWeight = FontWeights.Bold;
                    if (blue) run.Foreground = new System.Windows.Media.SolidColorBrush(
                                  System.Windows.Media.Color.FromRgb(0x00, 0x5A, 0xC8));
                    if (green)
                    {
                        run.FontWeight = FontWeights.Bold;
                        run.Foreground = new System.Windows.Media.SolidColorBrush(ThemeManager.IsDark
                            ? System.Windows.Media.Color.FromRgb(0x54, 0xD6, 0x6A)
                            : System.Windows.Media.Color.FromRgb(0x2E, 0x7D, 0x32));
                    }
                    target.Inlines.Add(run);
                }

                if (mark < 0) break;
                if (mark == b) bold = !bold; else if (mark == h) blue = !blue; else green = !green;
                at = mark + 2;
            }
        }

        // THE SECOND ROW OF A BULLET STARTS UNDER ITS WORDS, not under the bullet (his request, 2026-12-14).
        // A TextBlock has no hanging indent, so a line that starts with a bullet becomes two blocks side by
        // side: the bullet, and its words wrapping in the room that is left. Every other line stays as it was.
        private void LineUpBullets(System.Windows.Controls.TextBlock target)
        {
            try
            {
                var old = System.Linq.Enumerable.ToList(target.Inlines);
                if (!old.Exists(i => i is System.Windows.Documents.Run r && r.Text.IndexOf('\u2022') >= 0)) return;

                target.Inlines.Clear();
                var line = new System.Collections.Generic.List<System.Windows.Documents.Inline>();
                Action endLine = () => { AddLine(target, line); line.Clear(); };
                foreach (var piece in old)
                {
                    var run = piece as System.Windows.Documents.Run;
                    if (run == null)
                    {
                        bool ends = piece is System.Windows.Documents.LineBreak;
                        if (ends) endLine();
                        if (ends) target.Inlines.Add(piece); else line.Add(piece);
                        continue;
                    }
                    string[] parts = run.Text.Replace("\r\n", "\n").Split('\n');
                    for (int i = 0; i < parts.Length; i++)
                    {
                        if (i > 0) { endLine(); target.Inlines.Add(new System.Windows.Documents.LineBreak()); }
                        if (parts[i].Length == 0) continue;
                        var part = new System.Windows.Documents.Run(parts[i]);
                        object weight = run.ReadLocalValue(System.Windows.Documents.TextElement.FontWeightProperty);
                        object ink = run.ReadLocalValue(System.Windows.Documents.TextElement.ForegroundProperty);
                        if (weight is FontWeight) part.FontWeight = (FontWeight)weight;
                        if (ink is Brush) part.Foreground = (Brush)ink;
                        line.Add(part);
                    }
                }
                endLine();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void AddLine(System.Windows.Controls.TextBlock target, System.Collections.Generic.List<System.Windows.Documents.Inline> line)
        {
            var first = line.Count > 0 ? line[0] as System.Windows.Documents.Run : null;
            var bullet = first == null ? null : System.Text.RegularExpressions.Regex.Match(first.Text, "^\\s*\u2022\\s*");
            if (bullet == null || !bullet.Success)
            {
                foreach (var piece in line) target.Inlines.Add(piece);
                return;
            }
            first.Text = first.Text.Substring(bullet.Length);

            var drawn = new FormattedText(bullet.Value, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(target.FontFamily, target.FontStyle, target.FontWeight, target.FontStretch), target.FontSize,
                Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var mark = new System.Windows.Controls.TextBlock { Text = bullet.Value, FontSize = target.FontSize, Width = drawn.WidthIncludingTrailingWhitespace };
            var words = new System.Windows.Controls.TextBlock { FontSize = target.FontSize, TextWrapping = TextWrapping.Wrap };
            // A TAB after the first words ("Icom:<tab>IC-705, ...") starts the next rows under what follows the
            // tab (his request, 2026-12-14). The first words then stand in a block of their own.
            System.Windows.Controls.TextBlock lead = null;
            int tabAt = line.FindIndex(i => i is System.Windows.Documents.Run t && t.Text.IndexOf('\t') >= 0);
            if (tabAt >= 0)
            {
                var split = (System.Windows.Documents.Run)line[tabAt];
                int cut = split.Text.IndexOf('\t');
                lead = new System.Windows.Controls.TextBlock { FontSize = target.FontSize, Margin = new Thickness(0, 0, target.FontSize * 0.3, 0) };
                for (int i = 0; i < tabAt; i++) lead.Inlines.Add(line[i]);
                lead.Inlines.Add(new System.Windows.Documents.Run(split.Text.Substring(0, cut)) { FontWeight = split.FontWeight });
                split.Text = split.Text.Substring(cut + 1);
                line.RemoveRange(0, tabAt);
            }
            foreach (var piece in line) words.Inlines.Add(piece);

            var row = new System.Windows.Controls.DockPanel();
            System.Windows.Controls.DockPanel.SetDock(mark, System.Windows.Controls.Dock.Left);
            row.Children.Add(mark);
            if (lead != null)
            {
                System.Windows.Controls.DockPanel.SetDock(lead, System.Windows.Controls.Dock.Left);
                row.Children.Add(lead);
            }
            row.Children.Add(words);
            // As wide as the text may be, also after he drags the window's edge.
            row.SetBinding(WidthProperty, new System.Windows.Data.Binding("ViewportWidth") { Source = MessageScroller });
            target.Inlines.Add(new System.Windows.Documents.InlineUIContainer(row) { BaselineAlignment = BaselineAlignment.Bottom });
        }

        private HolyMessageBox(string message, string title, HolyMsgType type, Window owner, bool confirm, double width = 0,
                               UIElement picture = null, string messageAfter = null, string heading = null)
        {
            InitializeComponent();
            Title = title;
            SetMessage(message);
            if (!string.IsNullOrWhiteSpace(heading))
            {
                MessageHeading.Text = heading;
                MessageHeading.Visibility = Visibility.Visible;
            }
            if (picture != null)
            {
                MessagePicture.Content = picture;
                MessagePicture.Visibility = Visibility.Visible;
            }
            if (!string.IsNullOrWhiteSpace(messageAfter))
            {
                SetMessage(MessageTextAfter, messageAfter);
                MessageTextAfter.Visibility = Visibility.Visible;
            }
            // AN OWNER THAT HAS NOT BEEN SHOWN YET IS NOT AN OWNER. WPF throws "Cannot set Owner
            // property to a Window that has not been shown previously" - and a dialog raised from
            // inside MainWindow's constructor hits exactly that. It took HolyLogger down at startup on
            // an operator's machine: the HolyCluster UDP port was busy, the catch tried to warn him,
            // and the warning killed the program before it ever appeared. A message that cannot say
            // who owns it is still worth showing; being unable to start is not.
            if (owner != null)
            {
                try { Owner = owner; }
                catch (InvalidOperationException swallowed) { Log.Swallow(swallowed); }
            }
            if (width > 0) { Width = width; _widthWasChosen = true; }
            ApplyType(type);
            ChooseWidth();

            // EVERY WORD MUST BE READABLE, whatever the message turns out to say.
            //
            // These boxes are 460 wide and as tall as their text needs, which suited the one-line
            // messages they used to carry. They now carry the error itself and two or three lines of
            // advice under it, and a long one - a database error quoting a full path, say - made a
            // narrow ribbon of a window taller than the screen, with its own OK button below the
            // bottom edge. Sized here, once, when everything that is going into it is in.
            // The bullets first: they change how tall the text is. At Loaded, so the widths above have been
            // chosen from the plain words.
            Loaded += (s, e) => { LineUpBullets(MessageText); LineUpBullets(MessageTextAfter); CapHeight(); };

            // Remember where the user last placed any of these popups: restore that spot if it still
            // lands on a visible monitor, otherwise fall back to the XAML default (centered on owner).
            // The dialog is NoResize + SizeToContent, so only the position is persisted, not the size.
            var cfg = Properties.Settings.Default;
            if (IsPositionOnScreen(cfg.MsgBoxWindowLeft, cfg.MsgBoxWindowTop, Width, 160))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = cfg.MsgBoxWindowLeft;
                Top  = cfg.MsgBoxWindowTop;
            }

            // Save the position the moment this popup closes, so the next one opens in the same place.
            Closing += (s, e) => SavePosition();

            if (confirm)
            {
                OkBtn.Visibility = Visibility.Collapsed;
                ConfirmPanel.Visibility = Visibility.Visible;
            }

            // Esc must close the dialog even at STARTUP, when the app may not yet be the foreground
            // window. PreviewKeyDown (registered with handledEventsToo) tunnels from the window before
            // any child and fires even if a child marked the key handled — as long as keyboard focus is
            // somewhere inside this window. ContentRendered forces the window to the foreground and puts
            // focus on a button so that's guaranteed.
            AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(OnDialogPreviewKeyDown), true);

            // Raw Win32 hook: acts on Esc directly the moment WM_KEYDOWN reaches this dialog's HWND,
            // so it works even if WPF's input routing is being bypassed.
            SourceInitialized += (s, e) =>
            {
                var src = PresentationSource.FromVisual(this) as HwndSource;
                if (src != null) src.AddHook(WndHook);
            };

            ContentRendered += (s, e) =>
            {
                try
                {
                    ForceKeyboardFocus();
                    IInputElement btn = OkBtn.Visibility == Visibility.Visible ? (IInputElement)OkBtn : YesBtn;
                    Keyboard.Focus(btn);
                }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            };

            // If the dialog opens while another window (e.g. the embedded WebBrowser map) still holds
            // the Win32 keyboard focus, simply becoming the foreground window is NOT enough — physical
            // keystrokes go to GetFocus(), which stays null/elsewhere, so Esc is silently dropped even
            // though the dialog looks active. Re-assert real keyboard focus whenever we are activated.
            Activated += (s, e) => { try { ForceKeyboardFocus(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); } };
        }

        // Force this dialog's HWND to actually own the Win32 keyboard focus. AttachThreadInput ties our
        // input queue to the current foreground thread so SetForegroundWindow/SetFocus are honoured even
        // when another window currently has focus; without this, GetFocus() can stay 0 and no key events
        // are delivered to the window.
        private void ForceKeyboardFocus()
        {
            Activate();
            IntPtr h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;

            IntPtr fg = GetForegroundWindow();
            uint myThread = GetCurrentThreadId();
            uint fgThread = fg != IntPtr.Zero ? GetWindowThreadProcessId(fg, out _) : myThread;

            bool attached = fgThread != myThread && AttachThreadInput(myThread, fgThread, true);
            try
            {
                SetForegroundWindow(h);
                SetActiveWindow(h);
                SetFocus(h);
            }
            finally
            {
                if (attached) AttachThreadInput(myThread, fgThread, false);
            }
        }

        // Win32 message hook on this dialog's window. WM_KEYDOWN = 0x0100, WM_SYSKEYDOWN = 0x0104,
        // VK_ESCAPE = 0x1B. Closes the dialog the moment an Esc keystroke reaches this HWND.
        private IntPtr WndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == 0x0100 || msg == 0x0104)
            {
                int vk = (int)wParam;
                if (vk == 0x1B) // Esc — close directly from the raw message
                {
                    Confirmed = false;
                    handled = true;
                    Dispatcher.BeginInvoke(new Action(Close));
                }
            }
            return IntPtr.Zero;
        }

        private void OnDialogPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) { Confirmed = false; e.Handled = true; Close(); }
        }

        // Esc closes the dialog (also wired as Window.KeyDown in XAML). For confirm dialogs Esc = No.
        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Confirmed = false;
                Close();
            }
        }

        private void ApplyType(HolyMsgType type)
        {
            switch (type)
            {
                case HolyMsgType.Success:
                    IconCircle.Fill = Brush("#34A853");
                    IconPath.Data = Geometry.Parse("M9 16.17L4.83 12l-1.42 1.41L9 19 21 7l-1.41-1.41z");
                    IconPath.Fill = Brushes.White;
                    break;
                case HolyMsgType.Warning:
                    IconCircle.Fill = Brush("#F9A825");
                    IconPath.Data = Geometry.Parse("M1 21h22L12 2 1 21zm12-3h-2v-2h2v2zm0-4h-2v-4h2v4z");
                    IconPath.Fill = Brushes.White;
                    break;
                case HolyMsgType.Error:
                    IconCircle.Fill = Brush("#D32F2F");
                    IconPath.Data = Geometry.Parse("M19 6.41L17.59 5 12 10.59 6.41 5 5 6.41 10.59 12 5 17.59 6.41 19 12 13.41 17.59 19 19 17.59 13.41 12z");
                    IconPath.Fill = Brushes.White;
                    break;
                default: // Info
                    // A FILLED GREEN CIRCLE, like the other three. It used to draw a white "i" on a
                    // TRANSPARENT circle - white on a white window, so the icon was all but invisible.
                    // Green because an information message is saying that all is well.
                    IconCircle.Fill = Brush("#34A853");
                    // Drawn a little thicker and taller than the stock 24x24 glyph, and still centred on
                    // (12,12): the dot spans y 6-9, the stem y 11-18, both 3 wide about x 12.
                    IconPath.Data = Geometry.Parse("M10.5 6h3v3h-3z M10.5 11h3v7h-3z");
                    IconPath.Fill = Brushes.White;

                    // CENTRED BY GIVING IT THE WHOLE SQUARE TO SIT IN. The other three glyphs fill
                    // their 24x24 box, so stretching them to the Viewbox lands them in the middle. The
                    // "i" is 2 wide and 10 tall: stretched the same way it is scaled off its own centre
                    // and ends up sitting high and left of the circle it is drawn on. So it is NOT
                    // stretched - it is drawn at its true position inside a 24x24 square, where it is
                    // centred on (12,12) by design, and that whole square is what the Viewbox scales.
                    var square = new System.Windows.Controls.Grid { Width = 24, Height = 24 };
                    IconViewbox.Child = null;
                    IconPath.Stretch = Stretch.None;
                    square.Children.Add(IconPath);
                    IconViewbox.Child = square;
                    // Nearly the whole circle: the square is mostly empty air around a small glyph, so a
                    // 26 box left the "i" tiny. 40 across the 44 circle, 2 in from each edge.
                    IconViewbox.Width = 40;
                    IconViewbox.Height = 40;
                    IconViewbox.Margin = new System.Windows.Thickness(2, 2, 0, 0);
                    break;
            }
        }

        private static SolidColorBrush Brush(string hex) =>
            new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));

        // Persist this popup's on-screen corner (shared by all HolyMessageBox popups).
        private void SavePosition()
        {
            if (double.IsNaN(Left) || double.IsNaN(Top) ||
                double.IsInfinity(Left) || double.IsInfinity(Top))
                return;
            Properties.Settings.Default.MsgBoxWindowLeft = Left;
            Properties.Settings.Default.MsgBoxWindowTop  = Top;
            try { Properties.Settings.Default.Save(); }
            catch (System.Exception swallowed) { Log.Swallow(swallowed); }
        }

        // True when a window at (left, top) would still be reachable on some monitor of the current
        // virtual desktop — so a position saved on a monitor that's since been removed/rearranged
        // doesn't strand the popup off-screen. NaN/Infinity (never-saved) returns false → use default.
        private static bool IsPositionOnScreen(double left, double top, double width, double height)
        {
            if (double.IsNaN(left) || double.IsNaN(top) ||
                double.IsInfinity(left) || double.IsInfinity(top))
                return false;

            double vsLeft   = SystemParameters.VirtualScreenLeft;
            double vsTop    = SystemParameters.VirtualScreenTop;
            double vsRight  = vsLeft + SystemParameters.VirtualScreenWidth;
            double vsBottom = vsTop  + SystemParameters.VirtualScreenHeight;

            return left >= vsLeft - 10 && top >= vsTop - 10 &&
                   left <= vsRight - 100 && top <= vsBottom - 60;
        }

        // Two columns: the label, then the count at the END of the row with every count ending on the
        // same edge. The number column is right-aligned and given a floor of its own so a run of
        // single digits does not sit hard against the words beside it.
        private static System.Windows.Controls.Grid BuildCounts(
            System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>> counts)
        {
            var table = new System.Windows.Controls.Grid();
            table.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });
            table.ColumnDefinitions.Add(new System.Windows.Controls.ColumnDefinition { Width = GridLength.Auto });

            int row = 0;
            foreach (var entry in counts)
            {
                table.RowDefinitions.Add(new System.Windows.Controls.RowDefinition { Height = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = entry.Key,
                    FontSize = 18,
                    Margin = new Thickness(0, 0, 24, 3),
                };
                label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                System.Windows.Controls.Grid.SetRow(label, row);
                System.Windows.Controls.Grid.SetColumn(label, 0);
                table.Children.Add(label);

                var number = new TextBlock
                {
                    Text = entry.Value.ToString(System.Globalization.CultureInfo.CurrentCulture),
                    FontSize = 18,
                    FontWeight = FontWeights.Bold,
                    TextAlignment = TextAlignment.Right,
                    MinWidth = 34,
                    Margin = new Thickness(0, 0, 0, 3),
                };
                number.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                System.Windows.Controls.Grid.SetRow(number, row);
                System.Windows.Controls.Grid.SetColumn(number, 1);
                table.Children.Add(number);

                row++;
            }

            return table;
        }

        private void OkBtn_Click(object sender, RoutedEventArgs e) { Dismissed = false; Close(); }
        private void YesBtn_Click(object sender, RoutedEventArgs e) { Confirmed = true; Choice = 1; Dismissed = false; Close(); }
        private void ExtraBtn_Click(object sender, RoutedEventArgs e) { Confirmed = false; Choice = 2; Dismissed = false; Close(); }
        private void Extra2Btn_Click(object sender, RoutedEventArgs e) { Confirmed = false; Choice = 3; Dismissed = false; Close(); }
        private void NoBtn_Click(object sender, RoutedEventArgs e) { Confirmed = false; Choice = 0; Dismissed = false; Close(); }

        // ── Static helpers ────────────────────────────────────────────────

        // fitLongestLine: for a message whose point is a path or a file name. See
        // FitWidthToLongestLine - the window is widened so the line is read whole, not in two halves.
        public static void Show(string message, string title = "HolyLogger",
            HolyMsgType type = HolyMsgType.Info, Window owner = null, double width = 0,
            bool fitLongestLine = false)
        {
            var dlg = new HolyMessageBox(message, title, type, owner, confirm: false, width);
            if (fitLongestLine)
            {
                dlg.FitWidthToLongestLine();
                // A message that ends in a file's path: OK in the middle (his request, 2026-12-03), as
                // ShowWithLinks already has it for the messages that end in clickable files.
                dlg.OkBtn.HorizontalAlignment = HorizontalAlignment.Center;
            }
            dlg.ShowDialog();
        }

        // width, like Show's: a question carrying a list - the changes in a new version, say - reads
        // as a wall of text at the default 460.
        // YES AND NO ARE THE ANSWERS TO A QUESTION; OK AND CANCEL ARE THE ANSWERS TO A STATEMENT.
        //
        // "Delete these three QSOs?" is a question and Yes/No is right. "6 QSOs will be checked by AI"
        // is not a question, and answering a statement with "Yes" reads as a mistake in the program.
        // So the two words can be named per dialog. Left unnamed they are Yes and No, which is what
        // every other confirm in the program already asks.
        //
        // yesLooksLikeButton: the Yes button PAINTED AS A BUTTON THE READER ALREADY KNOWS. A message
        // that says "press the yellow Create New Contest Log button" is asking somebody to go and find
        // a button; showing that same yellow button here, doing that same thing, is not asking anything.
        // The three colours are the button's own, passed in by the caller so this dialog does not have
        // to know about any particular window's palette.
        public static bool ShowConfirm(string message, string title = "HolyLogger",
            HolyMsgType type = HolyMsgType.Warning, Window owner = null, double width = 0,
            string yesText = null, string noText = null,
            string yesBackground = null, string yesForeground = null, string yesBorder = null,
            UIElement picture = null, string messageAfter = null, string heading = null,
            bool fitLongestLine = false, bool enterSaysNo = false)
        {
            var dlg = new HolyMessageBox(message, title, type, owner, confirm: true, width, picture, messageAfter, heading);

            if (!string.IsNullOrWhiteSpace(yesText)) dlg.YesBtn.Content = yesText;
            if (!string.IsNullOrWhiteSpace(noText)) dlg.NoBtn.Content = noText;
            // enterSaysNo: when Yes does something a stray Enter must not do (transmit, say).
            if (enterSaysNo) { dlg.YesBtn.IsDefault = false; dlg.NoBtn.IsDefault = true; }

            PaintButton(dlg.YesBtn, yesBackground, yesForeground, yesBorder);
            dlg.FitWidthToButtons();   // the words just set may need more room than the text did
            if (fitLongestLine) dlg.FitWidthToLongestLine();

            dlg.ShowDialog();
            return dlg.Confirmed;
        }

        // THE SAME QUESTION, PLUS "HE DIDN'T ANSWER". Identical to ShowConfirm above, except that
        // closing the window with the X or Esc is reported through dismissed instead of being folded
        // into the No button. Use this whenever No does something on its own (opens a window, starts
        // a job): shutting a question must be allowed to mean "nothing for now".
        public static bool ShowConfirm(string message, string title, HolyMsgType type, Window owner,
            out bool dismissed, string yesText = null, string noText = null, double width = 0)
        {
            var dlg = new HolyMessageBox(message, title, type, owner, confirm: true, width);

            if (!string.IsNullOrWhiteSpace(yesText)) dlg.YesBtn.Content = yesText;
            if (!string.IsNullOrWhiteSpace(noText)) dlg.NoBtn.Content = noText;

            dlg.FitWidthToButtons();
            dlg.ShowDialog();

            dismissed = dlg.Dismissed;
            return dlg.Confirmed;
        }

        // A button wearing another button's colours. Named as strings ("#FFC107") so a caller can hand
        // over the exact three values that are written in its own XAML, and this dialog never has to
        // know about anybody's palette. Nothing happens when no background is named.
        private static void PaintButton(System.Windows.Controls.Button b, string background, string foreground, string border)
        {
            if (b == null || string.IsNullOrWhiteSpace(background)) return;

            var conv = new System.Windows.Media.BrushConverter();
            b.Background = (System.Windows.Media.Brush)conv.ConvertFromString(background);
            b.FontWeight = FontWeights.Bold;
            if (!string.IsNullOrWhiteSpace(foreground))
                b.Foreground = (System.Windows.Media.Brush)conv.ConvertFromString(foreground);
            if (!string.IsNullOrWhiteSpace(border))
            {
                b.BorderBrush = (System.Windows.Media.Brush)conv.ConvertFromString(border);
                b.BorderThickness = new Thickness(1.5);
            }
        }

        // THREE ANSWERS. Returns 1 for the first button, 2 for the middle one, 0 for the last one and
        // for Escape or the X - so "did they say no" is still one comparison, and the two positive
        // answers are told apart by number rather than by a second dialog.
        // extra2Text: a FOURTH button, between the middle one and the last. Returns 3.
        public static int ShowChoice(string message, string title, HolyMsgType type, Window owner,
            string yesText, string extraText, string noText,
            string yesBackground = null, string yesForeground = null, string yesBorder = null,
            string extraBackground = null, string extraForeground = null, string extraBorder = null,
            double width = 0, string extra2Text = null, bool topmost = false)
        {
            var dlg = new HolyMessageBox(message, title, type, owner, confirm: true, width);
            // topmost: a question that blocks the program must not hide under a window kept on top
            // (the CW decoder's Keep on top arrow) - he was left stuck with nothing to click (2026-12-17).
            if (topmost) dlg.Topmost = true;

            if (!string.IsNullOrWhiteSpace(yesText)) dlg.YesBtn.Content = yesText;
            if (!string.IsNullOrWhiteSpace(noText)) dlg.NoBtn.Content = noText;
            if (!string.IsNullOrWhiteSpace(extraText))
            {
                dlg.ExtraBtn.Content = extraText;
                dlg.ExtraBtn.Visibility = Visibility.Visible;
            }
            if (!string.IsNullOrWhiteSpace(extra2Text))
            {
                dlg.Extra2Btn.Content = extra2Text;
                dlg.Extra2Btn.Visibility = Visibility.Visible;
            }

            PaintButton(dlg.YesBtn, yesBackground, yesForeground, yesBorder);
            PaintButton(dlg.ExtraBtn, extraBackground, extraForeground, extraBorder);

            // LEFT, AND LINED UP WITH THE TEXT - not centred, and not against the window's edge either.
            // Two buttons centred under a paragraph read as a pair belonging to it; three of different
            // widths centred read as a row that was dropped in and left where it fell. Putting the row
            // in the text's own column starts it on the same left edge every line above it starts on,
            // which is the line the eye is already following down the window.
            System.Windows.Controls.Grid.SetColumn(dlg.ConfirmPanel, 1);
            System.Windows.Controls.Grid.SetColumnSpan(dlg.ConfirmPanel, 1);
            dlg.ConfirmPanel.HorizontalAlignment = HorizontalAlignment.Left;

            dlg.FitWidthToButtons();
            dlg.ShowDialog();
            return dlg.Choice;
        }

        // True when the caller named a width itself. Its number is a deliberate choice about one
        // particular message and is never overruled by the general rule below.
        private bool _widthWasChosen;

        // ── A WINDOW BIG ENOUGH FOR WHAT IT HAS TO SAY ──────────────────────────────────────────
        //
        // TWO SIZES, DECIDED IN THIS ORDER.
        //
        // The WIDTH first, because the height depends on it: 460 is a comfortable measure for a
        // sentence or two and a poor one for fifteen lines, where the same text in a wider box is
        // shorter, squarer and quicker to read. Long messages are given more room before anything is
        // measured. A width the caller asked for is left exactly as asked.
        //
        // Then the HEIGHT, which is the one that can actually hide something. SizeToContent grows the
        // window until the text fits, with nothing stopping it at the edge of the monitor - and what
        // goes over that edge is the bottom of the window, which is where the OK button lives. So the
        // height is capped at what the screen can show, and the scroller in the XAML takes over from
        // there. The cap is only ever reached by a message far longer than any of ours.
        //
        // MEASURED, NOT GUESSED FROM THE CHARACTER COUNT. The text can carry line breaks, bold runs
        // and a list of file paths; WPF is asked what it actually needs.
        // The window's own furniture, in pixels, so the sums below are about the TEXT and not about
        // guessing: 24 of margin each side, the 56-wide icon column, and - for the height - the 20 of
        // top and bottom margin, the 16 spacer row and the 38 of button under it, plus the title bar.
        private const double SideFurniture = 24 + 24 + 56;
        private const double TallFurniture = 20 + 16 + 38 + 20 + 40;

        private void ChooseWidth()
        {
            try
            {
                if (MessageText == null) return;

                // ── WIDTH ────────────────────────────────────────────────────────────────────────
                //
                // 460 STAYS THE ANSWER UNTIL IT IS THE WRONG ONE. Every dialog in the program is that
                // width and has been for years; widening them all because the wording changed would be
                // a change nobody asked for. So the message is laid out at 460 first, and only a
                // message that comes out TALL is given more room - one that would otherwise be a narrow
                // ribbon of a window, which is both harder to read and the thing that runs off the
                // bottom of the screen.
                //
                // The text is measured on its own rather than by asking the TextBlock: inside a
                // scroller it has already been told how wide it may be, and it answers with that.
                if (_widthWasChosen) return;

                string plain = MessageText.Text ?? string.Empty;
                if (plain.Length == 0) return;

                double room = Math.Max(460, SystemParameters.WorkArea.Width - 160);
                foreach (double candidate in new[] { 460.0, 620.0, 760.0, 880.0 })
                {
                    if (candidate > room) break;
                    if (HeightAt(plain, candidate) <= 340 || candidate >= 880) { Width = candidate; break; }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A WINDOW WIDE ENOUGH FOR ITS OWN BUTTONS. The width above is chosen for the TEXT, but a
        // confirm may name its buttons ("Add 4Z1KD to this log" / "Choose a log…") and two of those do
        // not fit across 460 - the reader was shown "Choose a lo". The buttons are measured for the
        // words they now carry and the window is widened to hold them, even past a width the caller
        // asked for: a choice that cannot be read is worse than a window wider than requested.
        internal void FitWidthToButtons()
        {
            try
            {
                if (YesBtn == null || NoBtn == null) return;

                var free = new Size(double.PositiveInfinity, double.PositiveInfinity);
                YesBtn.Measure(free);
                NoBtn.Measure(free);

                // The 10 between the buttons, the 24 of margin each side, and a little air. The third
                // button counts only when it is showing - and then so does the second 10px gap.
                double needed = YesBtn.DesiredSize.Width + NoBtn.DesiredSize.Width + 10 + 24 + 24 + 16;
                if (ExtraBtn != null && ExtraBtn.Visibility == Visibility.Visible)
                {
                    ExtraBtn.Measure(free);
                    needed += ExtraBtn.DesiredSize.Width + 10;
                }
                if (Extra2Btn != null && Extra2Btn.Visibility == Visibility.Visible)
                {
                    Extra2Btn.Measure(free);
                    needed += Extra2Btn.DesiredSize.Width + 10;
                }

                // The buttons moved into the text's column give up the 56 the icon column takes, so the
                // window has to be that much wider for the same row of words to fit.
                if (ConfirmPanel != null && System.Windows.Controls.Grid.GetColumn(ConfirmPanel) == 1)
                    needed += 56;
                if (needed <= Width) return;

                double room = Math.Max(460, SystemParameters.WorkArea.Width - 80);
                Width = Math.Min(needed, room);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A MESSAGE WHOSE LINES MUST NOT BE BROKEN. Most text reads the same however it wraps, but
        // some messages carry a thing the reader has to take in whole - a log name, a folder path -
        // and a line break dropped into the middle of one turns it into two half-words he then has to
        // put back together. Every line is measured as it stands and the window is made wide enough
        // for the longest, up to what the screen can hold; past that, wrapping is the lesser evil.
        internal void FitWidthToLongestLine()
        {
            try
            {
                if (MessageText == null) return;
                // A message with **bold** in it is held as Inlines, and then Text reads EMPTY - so the
                // box measured nothing and stayed narrow, breaking the very path this is here to keep
                // whole (2026-12-06, "Log:" made bold in Delete Log). Read the words from the runs.
                string plain = MessageText.Inlines.Count > 0
                    ? string.Concat(System.Linq.Enumerable.Select(
                          System.Linq.Enumerable.OfType<System.Windows.Documents.Run>(MessageText.Inlines), r => r.Text))
                    : (MessageText.Text ?? string.Empty);
                if (plain.Length == 0) return;

                double widest = 0;
                foreach (string line in plain.Replace("\r\n", "\n").Split('\n'))
                {
                    if (line.Length == 0) continue;
                    widest = Math.Max(widest, WidthOf(line));
                }

                double room = Math.Max(460, SystemParameters.WorkArea.Width - 80);
                double needed = widest + SideFurniture + 8;   // 8 of air, so nothing sits on the edge
                if (needed > Width) Width = Math.Min(needed, room);

                // AND CHECKED AGAINST THE ROOM THE TEXT REALLY GOT. SideFurniture does not count the
                // window's own frame, so a line that is bold for real (a path in bold blue, Delete Log,
                // 2026-12-06) came out a few pixels short and its last word folded onto a row of its own.
                // Once laid out, the space the text actually has is known: any shortfall is added.
                // Measured 2026-12-06: Width 648 left the text 528, not 544 - the frame took 16. The check
                // runs after Loaded has finished its own layout, or the viewport still reads its old size.
                Loaded += (s, e) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        UpdateLayout();
                        double have = MessageScroller.ViewportWidth;
                        if (have <= 0) return;
                        double shortBy = widest + 2 - have;
                        if (shortBy > 0) Width = Math.Min(Width + shortBy, room);
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // One line, unwrapped, in the message's own font. Bold, like HeightAt below, so a line that
        // turns out to be bold is never measured short.
        private double WidthOf(string line)
        {
            var drawn = new System.Windows.Media.FormattedText(
                line,
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface(MessageText.FontFamily, MessageText.FontStyle,
                                                  FontWeights.Bold, MessageText.FontStretch),
                MessageText.FontSize,
                System.Windows.Media.Brushes.Black,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            return drawn.Width;
        }

        // How tall this message would be if the window were `windowWidth` across. Bold throughout, so a
        // message with bold in it is never measured short.
        private double HeightAt(string text, double windowWidth)
        {
            var drawn = new System.Windows.Media.FormattedText(
                text,
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface(MessageText.FontFamily, MessageText.FontStyle,
                                                  FontWeights.Bold, MessageText.FontStretch),
                MessageText.FontSize,
                System.Windows.Media.Brushes.Black,
                // Without this the text is measured as if the screen were at 100%. On a scaled
                // display the height came back wrong, so the "does it fit" test below was too.
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            drawn.MaxTextWidth = Math.Max(50, windowWidth - SideFurniture);
            return drawn.Height;
        }

        // Run when the window is up, because it needs the scroller that is in it. The width is
        // decided before that, in the constructor - it is a measurement of text and needs no window
        // at all, and doing it there was the fix for a real fault: at Loaded the assignment simply
        // did not take, and every message came out 460 wide however long its longest line was.
        private void CapHeight()
        {
            try
            {
                if (MessageScroller == null) return;

                // ── HEIGHT ───────────────────────────────────────────────────────────────────────
                //
                // THE CAP GOES ON THE SCROLLER, NOT ON THE WINDOW. A MaxHeight on the window only
                // CLIPS: the message row is sized to its content, so the scroller was handed all the
                // room it asked for, never scrolled, and the window then cut off whatever hung below
                // the limit - starting with its own OK button. Measured on a sixty-line message: the
                // text wanted 4,333 pixels, the viewport was given all 4,333, and the window was
                // chopped at 960. Capping the SCROLLER makes it scroll, and the window - which sizes
                // itself to its content - then comes out exactly as tall as the screen allows.
                // THE SCREEN THIS BOX IS ON, AND THE ROOM UNDER ITS OWN TOP EDGE.
                //
                // SystemParameters.WorkArea answers for the PRIMARY monitor only, so on the second
                // screen the figure was simply wrong. And the height of the screen is not the room
                // this window has: the box opens where it was last left, or centred on its owner, and
                // a box as tall as the desktop that starts 200 pixels down ends 200 pixels below the
                // bottom - starting with its OK button. The cap is measured from where the window
                // actually is, downwards.
                double usableTop = SystemParameters.WorkArea.Top;
                double usableBottom = usableTop + SystemParameters.WorkArea.Height;
                try
                {
                    IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    if (hwnd != IntPtr.Zero)
                    {
                        var src = PresentationSource.FromVisual(this);
                        double sy = src != null && src.CompositionTarget != null
                                  ? src.CompositionTarget.TransformToDevice.M22 : 1.0;
                        if (sy <= 0) sy = 1.0;

                        var wa = System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea;
                        usableTop = wa.Top / sy;
                        usableBottom = wa.Bottom / sy;
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                double room = usableBottom - usableTop - TallFurniture;

                // Where the window starts. Only a window placed by hand has a Top worth trusting;
                // a centred one has not been positioned yet when this runs.
                if (WindowStartupLocation == WindowStartupLocation.Manual
                    && !double.IsNaN(Top) && Top > usableTop)
                {
                    // 12 of air, so the bottom edge is not flush with the taskbar.
                    room = Math.Min(room, usableBottom - Top - TallFurniture - 12);
                }

                if (room > 200) MessageScroller.MaxHeight = room;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ── WHAT TO DO ABOUT IT ─────────────────────────────────────────────────────────────────
        //
        // A message that says only what went wrong leaves the operator holding a fault and no next
        // move. These messages now end with one, and it is CHOSEN rather than offered to everybody.
        //
        // "Try again" is the honest answer to exactly one kind of failure: the log database being held
        // for a moment by something else - an upload writing a status, a backup reading the file.
        // SQLite says so in the error itself, in those words. Every other cause - a full disk, a file
        // the program may not write, a database that is damaged - is untouched by pressing the same
        // button a second time, and telling a man to press it wastes his time and leaves him no wiser.
        //
        // `pressAgain` is the button in HIS words - "press Add", "press Save" - so the sentence names
        // the thing in front of him rather than describing an action in general.
        internal static string WhatToDo(string error, string pressAgain)
        {
            string said = (error ?? string.Empty).ToLowerInvariant();
            string again = string.IsNullOrWhiteSpace(pressAgain) ? null : pressAgain.Trim();

            if (said.Contains("lock") || said.Contains("busy"))
                return "The log database is busy" + (again == null ? " — wait a moment and try once more."
                                                                   : " — wait a moment and " + again + " again.");

            return "Close HolyLogger and open it again"
                 + (again == null ? "." : ", then " + again + ".")
                 + " If it keeps happening, use Help → Support and paste the line above.";
        }

        public static void ShowSuccess(string message, string title = "HolyLogger", Window owner = null, double width = 0,
                                       bool fitLongestLine = false)
            => Show(message, title, HolyMsgType.Success, owner, width, fitLongestLine);

        public static void ShowError(string message, string title = "HolyLogger", Window owner = null, double width = 0,
                                     bool fitLongestLine = false)
            => Show(message, title, HolyMsgType.Error, owner, width, fitLongestLine);

        public static void ShowWarning(string message, string title = "HolyLogger", Window owner = null, double width = 0,
                                       bool fitLongestLine = false)
            => Show(message, title, HolyMsgType.Warning, owner, width, fitLongestLine);

        // A message with file paths written out at the end as LINKS the operator can click. A path is
        // worth printing in full - it can be read, copied, and pasted into an editor - but a path that
        // is only text makes the reader go and find the file by hand. Printed and clickable is both,
        // which is why there is no "open it" button beside OK: the path IS the button.
        //
        // links is caption -> path; onLink is given the path that was clicked, so the caller decides
        // how a file gets opened rather than this dialog deciding for it.
        public static void ShowWithLinks(string message, string title, HolyMsgType type, Window owner,
                                         System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>> links,
                                         Action<string> onLink, double width = 0, string footer = null,
                                         System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, int>> counts = null,
                                         string linkToolTip = "Click to open this file")
        {
            var dlg = new HolyMessageBox(message, title, type, owner, confirm: false, width);

            // A TALLY IS A TABLE, AND A TABLE CANNOT BE MADE OUT OF SPACES.
            //
            // Counts written into the message - "The AI thinks your log is correct:   4" - line up
            // only in a typewriter font, and nothing here is one. However many spaces go in front of
            // the number, each label is a different width on the screen and the numbers come out
            // scattered. So the tally is laid out as two real columns and put above the message: the
            // labels as wide as the widest of them, and the numbers ending on one edge.
            if (counts != null && counts.Count > 0)
            {
                var table = BuildCounts(counts);
                var holder = new System.Windows.Documents.InlineUIContainer(table);

                if (dlg.MessageText.Inlines.FirstInline != null)
                {
                    // TWO BREAKS: a blank line between the tally and the words under it. One left
                    // the sentence sitting against the bottom row of numbers, so the four of them
                    // read as a single block and the eye had nowhere to stop.
                    dlg.MessageText.Inlines.InsertBefore(dlg.MessageText.Inlines.FirstInline,
                                                         new System.Windows.Documents.LineBreak());
                    dlg.MessageText.Inlines.InsertBefore(dlg.MessageText.Inlines.FirstInline,
                                                         new System.Windows.Documents.LineBreak());
                    dlg.MessageText.Inlines.InsertBefore(dlg.MessageText.Inlines.FirstInline, holder);
                }
                else
                {
                    dlg.MessageText.Inlines.Add(holder);
                }
            }

            if (links != null)
                foreach (var entry in links)
                {
                    string path = entry.Value;
                    if (string.IsNullOrWhiteSpace(path)) continue;

                    dlg.MessageText.Inlines.Add(new System.Windows.Documents.LineBreak());
                    dlg.MessageText.Inlines.Add(new System.Windows.Documents.LineBreak());
                    if (!string.IsNullOrWhiteSpace(entry.Key))
                    {
                        dlg.MessageText.Inlines.Add(new System.Windows.Documents.Run(entry.Key));
                        dlg.MessageText.Inlines.Add(new System.Windows.Documents.LineBreak());
                    }

                    // A shade smaller than the message: a full path is long, and it is a reference
                    // rather than something to read at the same weight as the sentence above it.
                    var link = new System.Windows.Documents.Hyperlink(
                        new System.Windows.Documents.Run(path) { FontSize = 16 })
                    {
                        ToolTip = linkToolTip,
                    };
                    link.Click += (s, e) =>
                    {
                        try { onLink?.Invoke(path); }
                        catch (System.Exception swallowed) { Log.Swallow(swallowed); }
                    };
                    dlg.MessageText.Inlines.Add(link);
                }

            // A closing line AFTER the links. The links are added here rather than being part of the
            // message, so anything meant to come below them cannot be written into the message string -
            // it would land above. Understands **bold** like the message does.
            if (!string.IsNullOrWhiteSpace(footer))
            {
                dlg.MessageText.Inlines.Add(new System.Windows.Documents.LineBreak());
                dlg.MessageText.Inlines.Add(new System.Windows.Documents.LineBreak());
                dlg.AddMarkup(footer);
            }

            // OK in the middle for this kind of message only. The rest of the program keeps it on the
            // right, where every dialog has always had it.
            dlg.OkBtn.HorizontalAlignment = HorizontalAlignment.Center;

            dlg.ShowDialog();
        }
    }
}
