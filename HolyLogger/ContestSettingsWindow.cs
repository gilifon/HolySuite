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

        public Dictionary<string, string> Values { get; private set; }

        public ContestSettingsWindow(Contest contest, IList<ContestSettingField> fields,
            IDictionary<string, string> current, bool savedBefore,
            IDictionary<string, IList<KeyValuePair<string, string>>> choiceItems = null,
            IDictionary<string, Action<Window>> actions = null)
        {
            _choiceItems = choiceItems ?? new Dictionary<string, IList<KeyValuePair<string, string>>>();
            _actions = actions ?? new Dictionary<string, Action<Window>>();
            fields = (fields ?? new List<ContestSettingField>())
                .Where(f => f.Input != ContestSettingInput.Button || _actions.ContainsKey(f.Key)).ToList();
            _fields = new List<ContestSettingField>(fields ?? new List<ContestSettingField>());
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
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 520,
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
                Grid.SetColumn(lists[i], i);
                columns.Children.Add(lists[i]);
            }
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
                Margin = new Thickness(0, 12, 0, 0)
            };
            var skip = new Button { Content = "Skip", MinWidth = 90, Height = 34, FontSize = 16, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
            skip.Click += (s, e) => { Values = null; Close(); };
            var save = new Button { Content = "Save", MinWidth = 140, Height = 34, FontSize = 16, FontWeight = FontWeights.Bold, IsDefault = true };
            save.Click += (s, e) => { Values = Collect(); Close(); };
            buttons.Children.Add(skip);
            buttons.Children.Add(save);
            root.Children.Add(buttons);

            Content = root;
            LinkMacroSetTicks();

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
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Label" });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(InputWidth) });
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
                    AddHint(grid, field);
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
                    input = combo;
                    break;
                default:   // Text, Number
                    var tb = new TextBox { FontSize = 16, Height = 30, Text = val, VerticalContentAlignment = VerticalAlignment.Center };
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
