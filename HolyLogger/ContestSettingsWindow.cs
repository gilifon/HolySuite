using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using HolyLogger.Contests;

namespace HolyLogger
{
    // The contest's own settings (ContestSettingsCatalog), opened after the Contest Information
    // window when a new contest log is made. Built from the catalog, filled from what was saved for
    // this contest last time (or the defaults the first time). Save keeps them for this contest;
    // Skip changes nothing. Values is null unless Save was pressed.
    public class ContestSettingsWindow : Window
    {
        private readonly List<ContestSettingField> _fields;
        private readonly Contest _contest;
        private readonly Dictionary<string, FrameworkElement> _inputs = new Dictionary<string, FrameworkElement>();
        // Choice lists made when the window opens (value, shown text) - e.g. the logs Copy QSO can go to.
        private readonly IDictionary<string, IList<KeyValuePair<string, string>>> _choiceItems;
        // What each Button field does, given this window as the owner - e.g. Radio Commands opens the
        // radios' command window. A Button with no action here is not shown.
        private readonly IDictionary<string, Action<Window>> _actions;
        private const double InputWidth = 220;
        // CheckList fields: their tick boxes, each one's Tag the choice it stands for.
        private readonly Dictionary<string, List<CheckBox>> _checkLists = new Dictionary<string, List<CheckBox>>();
        // A CheckList shows this many rows; more than that and it scrolls (his request, 2026-12-03).
        private const int CheckListRows = 5;
        private const double CheckListRowHeight = 28;
        // ONE WIDTH FOR EVERY DROP-DOWN IN THE LEFT COLUMN (his request, 2026-12-03): wide enough for the
        // longest of the fixed choices (LoTW's "Do not upload" ...). A list of the operator's own names (his
        // logs) gets the same width: it opens as wide as its longest name, and a long chosen one shows in
        // full when the mouse rests on it.
        private double _compactChoiceWidth = 140;

        public Dictionary<string, string> Values { get; private set; }

        // VALUES A BUTTON'S OWN WINDOW CHOSE (Log Table, 2026-12-03): held here and saved with the rest on
        // Save, dropped on Skip - so that window's OK is not a save behind the operator's back.
        private readonly Dictionary<string, string> _pending = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal string Pending(string key) { return _pending.TryGetValue(key, out string v) ? v : null; }
        internal void SetPending(string key, string value) { _pending[key] = value ?? string.Empty; }

        public ContestSettingsWindow(Contest contest, IList<ContestSettingField> fields,
            IDictionary<string, string> current, bool savedBefore,
            IDictionary<string, IList<KeyValuePair<string, string>>> choiceItems = null,
            IDictionary<string, Action<Window>> actions = null)
        {
            _contest = contest;
            _choiceItems = choiceItems ?? new Dictionary<string, IList<KeyValuePair<string, string>>>();
            _actions = actions ?? new Dictionary<string, Action<Window>>();
            fields = (fields ?? new List<ContestSettingField>())
                .Where(f => f.Input != ContestSettingInput.Button || _actions.ContainsKey(f.Key)).ToList();
            _fields = new List<ContestSettingField>(fields ?? new List<ContestSettingField>());
            double fixedWidest = 0;
            foreach (var f in _fields)
                if (f.Column != 1 && f.Input == ContestSettingInput.Choice && !_choiceItems.ContainsKey(f.Key))
                    foreach (var c in f.Choices) fixedWidest = Math.Max(fixedWidest, TextWidth(c));
            if (fixedWidest > 0) _compactChoiceWidth = Math.Min(InputWidth, Math.Max(100, Math.Ceiling(fixedWidest) + 40));
            current = current ?? new Dictionary<string, string>();

            Title = "Contest Settings";
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ResizeMode = ResizeMode.NoResize;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new StackPanel { Margin = new Thickness(16) };

            string name = contest?.Name ?? contest?.CabrilloName ?? "this contest";
            root.Children.Add(new TextBlock
            {
                Text = "Contest Settings — " + name,
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeManager.Brush("AccentBrush"),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 520
            });
            root.Children.Add(new TextBlock
            {
                Text = savedBefore
                    ? "These are your settings from last time for this contest. Save them as they are, or change them first."
                    : "Set these for this contest. They will be offered again the next time you open a log for it.",
                FontSize = 16,
                Foreground = ThemeManager.Brush("MutedTextBrush"),
                // ON ONE ROW (his request, 2026-12-03): the window is wide enough, and a second row only pushed
                // everything down.
                TextWrapping = TextWrapping.NoWrap,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 4, 0, 8)
            });

            // EACH SUBJECT IN A FRAME OF ITS OWN (his request, 2026-12-02), the same frame as the CW
            // macro editor's: blue rounded edge, the subject's name in a small white box on its top line.
            // One shared label column across all frames, so every box lines up.
            // TWO COLUMNS (his request, 2026-12-03): each field says which (Column); Radio Setup is on the
            // right. Each column lines up its own labels. A column with nothing in it takes no room.
            var columns = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            var lists = new StackPanel[2];
            for (int i = 0; i < 2; i++)
            {
                columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                lists[i] = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(i == 0 ? 0 : 14, 0, 0, 0) };
                Grid.SetIsSharedSizeScope(lists[i], true);
            }
            // SKIP AND SAVE AT THE FOOT OF THE RIGHT COLUMN (his screen, 2026-12-03), in the room left under its
            // last frame, level with the left column's last frame - not on a row of their own below both.
            var rightSide = new DockPanel { LastChildFill = true };
            Grid.SetColumn(lists[0], 0);
            Grid.SetColumn(rightSide, 1);
            columns.Children.Add(lists[0]);
            columns.Children.Add(rightSide);
            for (int col = 0; col < 2; col++)
            {
                StackPanel group = null;
                string lastGroup = null;
                foreach (var f in _fields)
                {
                    if ((f.Column == 1 ? 1 : 0) != col) continue;
                    if (group == null || f.Group != lastGroup)
                    {
                        lastGroup = f.Group;
                        group = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
                        FrameworkElement frame = string.IsNullOrEmpty(f.Group)
                            ? (FrameworkElement)group
                            : CwMacroEditorWindow.SetFrame(f.Group, group);
                        frame.Margin = new Thickness(0, 0, 0, 6);
                        lists[col].Children.Add(frame);
                        if (!string.IsNullOrEmpty(f.Group)) _frames[f.Group] = frame;
                    }
                    // A two-column group's tick boxes are laid out together, once its last one is reached.
                    if (f.Group != null && ContestSettingsCatalog.TwoColumnGroups.Contains(f.Group) && f.Input == ContestSettingInput.CheckBox)
                    {
                        if (group.Tag == null)
                        {
                            var ticks = _fields.Where(x => x.Group == f.Group && x.Input == ContestSettingInput.CheckBox
                                                           && (x.Column == 1 ? 1 : 0) == col).ToList();
                            group.Children.Add(BuildTwoColumnTicks(ticks, current));
                            group.Tag = "two columns";
                        }
                        continue;
                    }
                    group.Children.Add(BuildRow(f, current));
                }
            }
            if (lists[1].Children.Count == 0) lists[1].Margin = new Thickness(0);
            root.Children.Add(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = columns
            });

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 12, 0, 6)   // its foot level with the left column's last frame (6 under each)
            };
            var skip = new Button { Content = "Skip", MinWidth = 90, Height = 34, FontSize = 16, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
            skip.Click += (s, e) => { Values = null; Close(); };
            var save = new Button { Content = "Save", MinWidth = 140, Height = 34, FontSize = 16, FontWeight = FontWeights.Bold, IsDefault = true };
            save.Click += (s, e) => { Values = Collect(); Close(); };
            buttons.Children.Add(skip);
            buttons.Children.Add(save);
            DockPanel.SetDock(buttons, Dock.Bottom);
            rightSide.Children.Add(buttons);
            rightSide.Children.Add(lists[1]);

            Content = root;
            LinkMacroSetTicks();
            Loaded += (s, e) => LineUpFrames(columns);

            // Never taller than the screen it opens on: past that the list scrolls.
            Loaded += (s, e) =>
            {
                try
                {
                    var screen = System.Windows.Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle);
                    var source = PresentationSource.FromVisual(this);
                    double scale = source?.CompositionTarget != null ? source.CompositionTarget.TransformToDevice.M22 : 1.0;
                    MaxHeight = screen.WorkingArea.Height / scale;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };

            WindowBounds.Attach(this, "ContestSettings");
        }

        private FrameworkElement BuildRow(ContestSettingField field, IDictionary<string, string> current)
        {
            var grid = new Grid();
            // THE LEFT COLUMN'S BOXES ONLY AS WIDE AS WHAT THEY HOLD (his request, 2026-12-03): its frames were
            // as wide as a 220 box when "Do not upload" needs half that. The right column keeps its width.
            bool compact = field.Column != 1;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Label" });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = compact ? GridLength.Auto : new GridLength(InputWidth) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            current.TryGetValue(field.Key, out string val);
            val = val ?? field.Default ?? string.Empty;

            var label = new TextBlock
            {
                Text = field.Label,
                FontSize = 16,
                Margin = new Thickness(0, 4, 10, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = ThemeManager.Brush("TextBrush")
            };
            grid.Children.Add(label);

            FrameworkElement input;
            switch (field.Input)
            {
                case ContestSettingInput.Button:
                    // No value: the label says what it is for, the button (its text is the field's
                    // Default) opens the window. Kept out of _inputs, so nothing is saved for it.
                    var btn = new Button
                    {
                        Content = field.Default,
                        FontSize = 16,
                        Height = 32,
                        Padding = new Thickness(12, 0, 12, 0),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Margin = new Thickness(0, 3, 0, 3)
                    };
                    // A tick box to the RIGHT of the button (his call, 2026-12-03: swapped), saved under
                    // the field's CheckKey.
                    FrameworkElement place = btn;
                    if (!string.IsNullOrEmpty(field.CheckKey))
                    {
                        current.TryGetValue(field.CheckKey, out string on);
                        var check = new CheckBox
                        {
                            IsChecked = string.Equals(on, "true", StringComparison.OrdinalIgnoreCase),
                            VerticalAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(10, 0, 0, 0)
                        };
                        _inputs[field.CheckKey] = check;
                        var pair = new StackPanel { Orientation = Orientation.Horizontal };
                        pair.Children.Add(btn);
                        pair.Children.Add(check);
                        place = pair;
                    }
                    btn.Click += (s, e) =>
                    {
                        try { _actions[field.Key](this); }
                        catch (Exception ex) { Log.Swallow(ex); }
                    };
                    Grid.SetColumn(place, 1);
                    grid.Children.Add(place);
                    AddHint(grid, field);
                    return grid;

                case ContestSettingInput.File:
                    // THE FILE IN FULL (his request, 2026-12-03: "how will the user find it later?"), and Change...
                    // to pick another name or place. Never chosen = the contest's name in the Decoder Text folder.
                    bool rtty = field.Key == ContestSettingsCatalog.RttyTextFile;
                    var path = new TextBox
                    {
                        Text = string.IsNullOrWhiteSpace(val) ? DecoderTextSaver.DefaultFile(_contest, rtty) : val,
                        IsReadOnly = true,
                        FontSize = 16,
                        TextWrapping = TextWrapping.Wrap,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 3, 0, 3)
                    };
                    var change = new Button
                    {
                        Content = "Change…",
                        FontSize = 16,
                        Height = 32,
                        Padding = new Thickness(12, 0, 12, 0),
                        Margin = new Thickness(8, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Top
                    };
                    change.Click += (s, e) =>
                    {
                        try
                        {
                            string now = path.Text ?? string.Empty;
                            var dialog = new Microsoft.Win32.SaveFileDialog
                            {
                                Title = rtty ? "Save the RTTY decoder text to" : "Save the CW decoder text to",
                                Filter = "Text files (*.txt)|*.txt",
                                DefaultExt = ".txt",
                                AddExtension = true,
                                OverwritePrompt = false,   // an old file is added to, never wiped
                                InitialDirectory = System.IO.Path.GetDirectoryName(now),
                                FileName = System.IO.Path.GetFileName(now)
                            };
                            if (dialog.ShowDialog(this) == true) path.Text = dialog.FileName;
                        }
                        catch (Exception ex) { Log.Swallow(ex); }
                    };
                    // NOT ONE PIXEL WIDER THAN THE COLUMN ALREADY IS (his rule, 2026-12-03: the left column was made
                    // narrow on purpose). "File" and Change... on one line, the path under them across the whole
                    // frame, wrapping in it.
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    change.Margin = new Thickness(0, 3, 0, 3);
                    change.HorizontalAlignment = HorizontalAlignment.Left;
                    Grid.SetColumn(change, 1);
                    Grid.SetRow(path, 1);
                    Grid.SetColumnSpan(path, 3);
                    grid.Children.Add(path);
                    grid.Children.Add(change);
                    _inputs[field.Key] = path;   // saved as the path it shows
                    return new TakesNoWidth { Child = grid };

                case ContestSettingInput.CheckList:
                    // A TICK PER CHOICE IN A LIST THAT SCROLLS past CheckListRows (his request, 2026-12-03: one
                    // day there may be many macro sets). The value is a JSON list of the ticked choices; empty
                    // means all of them.
                    var tickedNow = ParseList(val);
                    var rows = new StackPanel();
                    var boxes = new List<CheckBox>();
                    foreach (var choice in field.Choices)
                    {
                        var box = new CheckBox
                        {
                            Content = choice,
                            Tag = choice,
                            FontSize = 16,
                            Height = CheckListRowHeight,
                            VerticalContentAlignment = VerticalAlignment.Center,
                            Margin = new Thickness(6, 0, 6, 0),
                            IsChecked = tickedNow == null
                                        || tickedNow.Any(t => string.Equals(t.Trim(), choice, StringComparison.OrdinalIgnoreCase))
                        };
                        boxes.Add(box);
                        rows.Children.Add(box);
                    }
                    _checkLists[field.Key] = boxes;
                    label.VerticalAlignment = VerticalAlignment.Top;
                    input = new Border
                    {
                        BorderThickness = new Thickness(1),
                        BorderBrush = ThemeManager.Brush("MutedTextBrush"),
                        Child = new ScrollViewer
                        {
                            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                            MaxHeight = CheckListRows * CheckListRowHeight + 4,
                            Padding = new Thickness(0, 2, 0, 2),
                            Content = rows
                        }
                    };
                    input.Margin = new Thickness(0, 3, 0, 3);
                    Grid.SetColumn(input, 1);
                    grid.Children.Add(input);
                    // ITS EXPLANATION UNDER ITS NAME, in the room beside the list (his request, 2026-12-03), not
                    // under the box below it. Kept to the name column's width so it does not widen it.
                    if (!string.IsNullOrWhiteSpace(field.Hint))
                    {
                        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                        Grid.SetRowSpan(input, 2);
                        var note = new TextBlock
                        {
                            Text = field.Hint,
                            FontSize = 16,
                            TextWrapping = TextWrapping.Wrap,
                            MaxWidth = 170,
                            HorizontalAlignment = HorizontalAlignment.Left,
                            // Centred in the room between its name and the row below (his request).
                            VerticalAlignment = VerticalAlignment.Center,
                            Foreground = ThemeManager.Brush("MutedTextBrush"),
                            Margin = new Thickness(0, 3, 10, 0)   // measured: even gaps to both names' text
                        };
                        Grid.SetRow(note, 1);
                        grid.Children.Add(note);
                    }
                    return grid;

                case ContestSettingInput.CheckBox:
                    input = new CheckBox
                    {
                        IsChecked = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    break;
                case ContestSettingInput.Choice:
                    var combo = new ComboBox { FontSize = 16, Height = 30 };
                    IList<KeyValuePair<string, string>> items;
                    if (!_choiceItems.TryGetValue(field.Key, out items) || items == null)
                    {
                        items = new List<KeyValuePair<string, string>>();
                        foreach (var c in field.Choices) items.Add(new KeyValuePair<string, string>(c, c));
                    }
                    foreach (var kv in items)
                    {
                        var item = new ComboBoxItem { Content = kv.Value, Tag = kv.Key, ToolTip = kv.Value };
                        combo.Items.Add(item);
                        if (kv.Key == val) combo.SelectedItem = item;
                    }
                    if (combo.SelectedItem == null && combo.Items.Count > 0) combo.SelectedIndex = 0;
                    if (compact)
                    {
                        combo.Width = _compactChoiceWidth;
                        combo.HorizontalAlignment = HorizontalAlignment.Left;
                        // The chosen text in full on the box itself, for a name too long to show.
                        System.Action tipNow = () => combo.ToolTip = (combo.SelectedItem as ComboBoxItem)?.Content;
                        combo.SelectionChanged += (s, e) => tipNow();
                        tipNow();
                    }
                    input = combo;
                    break;
                default:   // Text, Number
                    var tb = new TextBox { FontSize = 16, Height = 30, Text = val, VerticalContentAlignment = VerticalAlignment.Center };
                    if (compact) tb.Width = InputWidth;
                    // Digits, and one decimal point (a frequency like 1840.5 kHz).
                    if (field.Input == ContestSettingInput.Number)
                        tb.PreviewTextInput += (s, e) =>
                        {
                            foreach (char ch in e.Text)
                                if (!char.IsDigit(ch) && !(ch == '.' && !tb.Text.Contains("."))) { e.Handled = true; return; }
                        };
                    input = tb;
                    break;
            }
            input.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetColumn(input, 1);
            grid.Children.Add(input);
            _inputs[field.Key] = input;
            AddHint(grid, field);
            return grid;
        }

        // THE LEFT FRAMES LINED UP WITH THE RIGHT ONES (his request, 2026-12-03), once the window has its size:
        //   Copy QSO's lower edge level with Macros' lower edge, the room this takes shared evenly above and below
        //   Logging Service, so it sits in the middle between Windows to open and Copy QSO;
        //   then the CW Decoder's (or RTTY Decoder's) upper edge level with Log Table's.
        // A frame is only ever moved down, never up into the one above it. A contest without one of these frames
        // keeps the plain order.
        private readonly Dictionary<string, FrameworkElement> _frames = new Dictionary<string, FrameworkElement>();

        private void LineUpFrames(FrameworkElement columns)
        {
            try
            {
                FrameworkElement service, copy, macros, table, decoder;
                _frames.TryGetValue(ContestSettingsCatalog.ServiceGroup, out service);
                _frames.TryGetValue(ContestSettingsCatalog.CopyGroup, out copy);
                _frames.TryGetValue(ContestMacroSets.Group, out macros);
                _frames.TryGetValue(ContestLogTable.Group, out table);
                if (!_frames.TryGetValue(ContestSettingsCatalog.CwDecoderGroup, out decoder))
                    _frames.TryGetValue(ContestSettingsCatalog.RttyDecoderGroup, out decoder);

                Func<FrameworkElement, double> top = fe => fe.TranslatePoint(new Point(0, 0), columns).Y;
                Func<FrameworkElement, double> bottom = fe => top(fe) + fe.ActualHeight;
                Action<FrameworkElement, double> lower = (fe, by) =>
                {
                    if (by <= 0.5) return;
                    var m = fe.Margin;
                    fe.Margin = new Thickness(m.Left, m.Top + by, m.Right, m.Bottom);
                };

                if (copy != null && macros != null)
                {
                    double by = bottom(macros) - bottom(copy);
                    if (service != null) { lower(service, by / 2); lower(copy, by - by / 2); }
                    else lower(copy, by);
                    columns.UpdateLayout();
                }
                if (decoder != null && table != null)
                {
                    lower(decoder, top(table) - top(decoder));
                    columns.UpdateLayout();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A ROW THAT ASKS FOR NO WIDTH: it is laid out across whatever width the frame has from its other rows,
        // and only its height counts. Measured again at that width once it is known, so wrapped text is not cut.
        private sealed class TakesNoWidth : Decorator
        {
            private double _width = 200;

            protected override Size MeasureOverride(Size constraint)
            {
                if (Child == null) return new Size();
                Child.Measure(new Size(_width, double.PositiveInfinity));
                return new Size(0, Child.DesiredSize.Height);
            }

            protected override Size ArrangeOverride(Size arrangeSize)
            {
                if (Math.Abs(arrangeSize.Width - _width) > 0.5)
                {
                    _width = arrangeSize.Width;
                    InvalidateMeasure();
                }
                if (Child != null) Child.Arrange(new Rect(arrangeSize));
                return arrangeSize;
            }
        }

        // TICK BOXES IN TWO COLUMNS (his request, 2026-12-03): down the first column, then the second, each its
        // name then its box, as the one-column rows have them.
        private FrameworkElement BuildTwoColumnTicks(IList<ContestSettingField> ticks, IDictionary<string, string> current)
        {
            // THE TWO HALVES OF THE FRAME ARE EQUAL (his request, 2026-12-03): the second column's names stand off
            // the frame's middle by as much as the first column's stand off its left edge - the frame's 8 padding
            // and this group's 4 margin, from the edge of a 2-wide line (half of it on each side of the middle).
            const double offTheMiddle = 1 + 8 + 4;
            var halves = new Grid();
            halves.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            halves.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int rows = (ticks.Count + 1) / 2;
            var sides = new Grid[2];
            for (int h = 0; h < 2; h++)
            {
                sides[h] = new Grid { Margin = new Thickness(h == 0 ? 0 : offTheMiddle, 0, 0, 0) };
                sides[h].ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                sides[h].ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                for (int r = 0; r < rows; r++) sides[h].RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Grid.SetColumn(sides[h], h);
                halves.Children.Add(sides[h]);
            }

            for (int i = 0; i < ticks.Count; i++)
            {
                var field = ticks[i];
                int row = i % rows;
                var side = sides[i < rows ? 0 : 1];
                current.TryGetValue(field.Key, out string val);
                val = val ?? field.Default ?? string.Empty;

                var label = new TextBlock
                {
                    Text = field.Label,
                    FontSize = 16,
                    Margin = new Thickness(0, 4, 10, 4),
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = ThemeManager.Brush("TextBrush")
                };
                var box = new CheckBox
                {
                    IsChecked = string.Equals(val, "true", StringComparison.OrdinalIgnoreCase),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 3, 0, 3)
                };
                Grid.SetRow(label, row);
                Grid.SetRow(box, row); Grid.SetColumn(box, 1);
                side.Children.Add(label);
                side.Children.Add(box);
                _inputs[field.Key] = box;
            }
            return halves;
        }

        // MACROS (his request, 2026-12-03): "Start with" offers only the ticked sets, and one set always stays
        // ticked - a contest with none could send no macro at all.
        private void LinkMacroSetTicks()
        {
            if (!_inputs.TryGetValue(ContestMacroSets.StartKey, out FrameworkElement fe) || !(fe is ComboBox start)) return;
            if (!_checkLists.TryGetValue(ContestMacroSets.SetsKey, out List<CheckBox> ticks) || ticks.Count == 0) return;

            Action sync = () =>
            {
                foreach (var item in start.Items.OfType<ComboBoxItem>())
                {
                    var t = ticks.FirstOrDefault(b => string.Equals(b.Tag as string, item.Tag as string, StringComparison.OrdinalIgnoreCase));
                    item.IsEnabled = t == null || t.IsChecked == true;
                }
                if (start.SelectedItem is ComboBoxItem sel && !sel.IsEnabled)
                    start.SelectedItem = start.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.IsEnabled);
            };
            foreach (var tick in ticks)
            {
                var box = tick;
                box.Checked += (s, e) => sync();
                box.Unchecked += (s, e) =>
                {
                    if (!ticks.Any(t => t.IsChecked == true)) { box.IsChecked = true; return; }
                    sync();
                };
            }
            sync();
        }

        // A CheckList's value: the ticked names, or null when it holds none (= all ticked).
        private static List<string> ParseList(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                var list = Newtonsoft.Json.JsonConvert.DeserializeObject<List<string>>(json);
                return list != null && list.Count > 0 ? list : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // A text's width at the window's 16 size, for sizing a box to what it holds.
        private static double TextWidth(string text)
        {
            var ft = new System.Windows.Media.FormattedText(text ?? string.Empty,
                System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
                16, System.Windows.Media.Brushes.Black, 1.0);
            return ft.WidthIncludingTrailingWhitespace;
        }

        // The field's short line under its box, when it has one.
        private static void AddHint(Grid grid, ContestSettingField field)
        {
            if (string.IsNullOrWhiteSpace(field.Hint)) return;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var hint = new TextBlock
            {
                Text = field.Hint,
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = InputWidth,
                Foreground = ThemeManager.Brush("MutedTextBrush"),
                Margin = new Thickness(0, 0, 0, 4)
            };
            Grid.SetRow(hint, 1);
            Grid.SetColumn(hint, 1);
            grid.Children.Add(hint);
        }

        private Dictionary<string, string> Collect()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in _pending) d[kv.Key] = kv.Value;   // what a button's own window chose
            foreach (var kv in _inputs)
            {
                switch (kv.Value)
                {
                    case CheckBox cb: d[kv.Key] = cb.IsChecked == true ? "true" : "false"; break;
                    case ComboBox co: d[kv.Key] = ((co.SelectedItem as ComboBoxItem)?.Tag as string) ?? string.Empty; break;
                    case TextBox tb: d[kv.Key] = (tb.Text ?? string.Empty).Trim(); break;
                }
            }
            foreach (var kv in _checkLists)
                d[kv.Key] = Newtonsoft.Json.JsonConvert.SerializeObject(
                    kv.Value.Where(b => b.IsChecked == true).Select(b => b.Tag as string).ToList());
            return d;
        }
    }
}
