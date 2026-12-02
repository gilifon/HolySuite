using System;
using System.Collections.Generic;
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
        private const double InputWidth = 220;

        public Dictionary<string, string> Values { get; private set; }

        public ContestSettingsWindow(Contest contest, IList<ContestSettingField> fields,
            IDictionary<string, string> current, bool savedBefore,
            IDictionary<string, IList<KeyValuePair<string, string>>> choiceItems = null)
        {
            _choiceItems = choiceItems ?? new Dictionary<string, IList<KeyValuePair<string, string>>>();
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
            var list = new StackPanel { Margin = new Thickness(0, 0, 0, 4) };
            Grid.SetIsSharedSizeScope(list, true);
            StackPanel group = null;
            string lastGroup = null;
            foreach (var f in _fields)
            {
                if (group == null || f.Group != lastGroup)
                {
                    lastGroup = f.Group;
                    group = new StackPanel { Margin = new Thickness(4, 0, 4, 4) };
                    FrameworkElement frame = string.IsNullOrEmpty(f.Group)
                        ? (FrameworkElement)group
                        : CwMacroEditorWindow.SetFrame(f.Group, group);
                    frame.Margin = new Thickness(0, 0, 0, 6);
                    list.Children.Add(frame);
                }
                group.Children.Add(BuildRow(f, current));
            }
            root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list });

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
                    if (field.Input == ContestSettingInput.Number)
                        tb.PreviewTextInput += (s, e) =>
                        {
                            foreach (char ch in e.Text) if (!char.IsDigit(ch)) { e.Handled = true; return; }
                        };
                    input = tb;
                    break;
            }
            input.Margin = new Thickness(0, 3, 0, 3);
            Grid.SetColumn(input, 1);
            grid.Children.Add(input);
            _inputs[field.Key] = input;

            if (!string.IsNullOrWhiteSpace(field.Hint))
            {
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
            return grid;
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
            return d;
        }
    }
}
