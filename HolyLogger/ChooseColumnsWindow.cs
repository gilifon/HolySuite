using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace HolyLogger
{
    // CHOOSE COLUMNS (his request, 2026-12-27): a tick for every column the log table can show - see
    // LogTableColumns. The table behind the window follows each tick at once, so he sees what he gets.
    // OK keeps it; Cancel, or closing the window, puts the table back as it was.
    public class ChooseColumnsWindow : Window
    {
        private readonly LogTableColumns _table;
        private readonly string _before;
        private readonly Action<string> _changed;
        private readonly HashSet<string> _shown;
        private readonly Dictionary<string, CheckBox> _ticks = new Dictionary<string, CheckBox>(StringComparer.Ordinal);
        private bool _building;
        private bool _accepted;

        // What the Setup Wizard lights.
        internal FrameworkElement WizTicks { get; private set; }
        internal FrameworkElement WizConfirmations { get; private set; }
        internal FrameworkElement WizButtons { get; private set; }

        // choice: as kept in the setting. changed: told of every tick, and of the way back on Cancel.
        internal ChooseColumnsWindow(LogTableColumns table, string choice, Action<string> changed)
        {
            _table = table;
            bool workshop = table == LogTableColumns.Workshop;
            _before = choice ?? string.Empty;
            _changed = changed;
            _shown = _table.Parse(_before);

            Title = "Choose Columns";
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new StackPanel { Margin = new Thickness(16) };
            root.Children.Add(new TextBlock
            {
                Text = "Tick the columns to show in the " + (workshop ? "Log Workshop" : "log table"),
                FontSize = 17,
                FontWeight = FontWeights.Bold,
                Foreground = ThemeManager.Brush("AccentBrush")
            });
            var note = new TextBlock
            {
                Text = "A hidden column is only out of sight. Nothing is deleted from your log."
                     + (workshop ? "\nA column you search by shows even when it is not ticked." : ""),
                FontSize = 16,
                Margin = new Thickness(0, 4, 0, 6)
            };
            note.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            root.Children.Add(note);

            _building = true;
            var frames = new Grid();
            var stacks = new List<StackPanel>();
            for (int i = 0; i <= _table.Groups.Max(g => g.Column); i++)
            {
                frames.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var stack = new StackPanel { Margin = new Thickness(i == 0 ? 0 : 12, 0, 0, 0) };
                Grid.SetColumn(stack, i);
                frames.Children.Add(stack);
                stacks.Add(stack);
            }
            foreach (var g in _table.Groups)
            {
                var list = new StackPanel { Margin = new Thickness(2, 2, 6, 4) };
                foreach (var c in g.Choices) list.Children.Add(TickFor(c));
                var frame = CwMacroEditorWindow.SetFrame(g.Name, list);
                frame.Margin = new Thickness(0, 4, 0, 8);
                stacks[g.Column].Children.Add(frame);
                if (g.Name == "Confirmations") WizConfirmations = frame;
            }
            _building = false;
            WizTicks = frames;
            root.Children.Add(frames);

            var buttons = new DockPanel { Margin = new Thickness(0, 8, 0, 0), LastChildFill = false };
            var standard = new Button
            {
                Content = "Standard", MinWidth = 110, Height = 34, FontSize = 16,
                ToolTip = "Back to the columns HolyLogger comes with"
            };
            standard.Click += (s, e) => BackToStandard();
            DockPanel.SetDock(standard, Dock.Left);
            var ok = new Button { Content = "OK", MinWidth = 120, Height = 34, FontSize = 16, FontWeight = FontWeights.Bold, IsDefault = true };
            ok.Click += (s, e) => { _accepted = true; Close(); };
            var cancel = new Button { Content = "Cancel", MinWidth = 90, Height = 34, FontSize = 16, Margin = new Thickness(0, 0, 10, 0), IsCancel = true };
            cancel.Click += (s, e) => Close();   // the wizard opens this window without blocking: IsCancel alone would not close it
            DockPanel.SetDock(ok, Dock.Right);
            DockPanel.SetDock(cancel, Dock.Right);
            buttons.Children.Add(standard);
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            WizButtons = buttons;
            root.Children.Add(buttons);

            Content = root;
            Closed += (s, e) => { if (!_accepted && _table.ToValue(_shown) != _before) _changed?.Invoke(_before); };
            WindowBounds.Attach(this, workshop ? "ChooseWorkshopColumns" : "ChooseColumns");
        }

        private CheckBox TickFor(LogTableColumns.Choice c)
        {
            var tick = new CheckBox
            {
                Content = c.Text,
                FontSize = 16,
                Margin = new Thickness(0, 3, 0, 3),
                VerticalContentAlignment = VerticalAlignment.Center,
                IsChecked = _shown.Contains(c.Key),
                IsEnabled = !c.Locked,
                ToolTip = c.Tip
            };
            ToolTipService.SetShowOnDisabled(tick, true);
            tick.SetResourceReference(ForegroundProperty, "TextBrush");
            tick.Checked += (s, e) => Ticked(c.Key, true);
            tick.Unchecked += (s, e) => Ticked(c.Key, false);
            _ticks[c.Key] = tick;
            return tick;
        }

        private void Ticked(string key, bool on)
        {
            if (_building) return;
            if (on) _shown.Add(key); else _shown.Remove(key);
            _changed?.Invoke(_table.ToValue(_shown));
        }

        private void BackToStandard()
        {
            var normal = _table.Parse(null);
            _building = true;
            foreach (var t in _ticks) t.Value.IsChecked = normal.Contains(t.Key);
            _building = false;
            _shown.Clear();
            _shown.UnionWith(normal);
            _changed?.Invoke(_table.ToValue(_shown));
        }
    }
}
