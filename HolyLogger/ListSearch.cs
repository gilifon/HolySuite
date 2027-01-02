using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace HolyLogger
{
    // A SEARCH BOX ON TOP OF A LONG DROP-DOWN LIST (4Z1ZV, 2027-01-02: about 300 radios to scroll). Type "7300" and only the
    // lines with it stay. The lines are hidden and not filtered out, so what is chosen stays chosen while he types.
    internal sealed class ListSearch
    {
        readonly ComboBox _list;
        TextBox _box;
        TextBlock _none;

        ListSearch(ComboBox list)
        {
            _list = list;
            list.DropDownOpened += (s, e) => Opened();
            list.DropDownClosed += (s, e) => { if (_box != null) _box.Text = ""; };
        }

        /// <summary>whenEmpty: what the closed list says while nothing is chosen. It is not a line of the list (his request).</summary>
        public static void Attach(ComboBox list, string whenEmpty)
        {
            new ListSearch(list);
            var text = new TextBlock { Text = whenEmpty, FontSize = list.FontSize, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left,
                                       Margin = new Thickness(list.Margin.Left + 7, 0, 20, 0) };
            Grid.SetRow(text, Grid.GetRow(list));
            Grid.SetColumn(text, Grid.GetColumn(list));
            ((Grid)list.Parent).Children.Add(text);
            Action show = () => text.Visibility = list.SelectedItem == null ? Visibility.Visible : Visibility.Collapsed;
            list.SelectionChanged += (s, e) => show();
            show();
        }

        // Every word he typed is somewhere in the line. Dashes, spaces and capitals do not count: "ic7300", "icom 7300".
        internal static bool Matches(string line, string typed)
        {
            string all = Plain(line);
            return (typed ?? "").Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).All(w => all.Contains(Plain(w)));
        }

        static string Plain(string text) { return new string((text ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray()); }

        void Opened()
        {
            if (_box == null) PutBox();
            if (_box != null) _list.Dispatcher.BeginInvoke(new Action(() => { if (_list.IsDropDownOpen) _box.Focus(); }), DispatcherPriority.Input);
        }

        // The box goes above the lines, inside the list's own drop-down. A list drawn in another way keeps working without it.
        void PutBox()
        {
            _list.ApplyTemplate();
            var popup = _list.Template == null ? null : _list.Template.FindName("PART_Popup", _list) as Popup;
            var lines = popup == null ? null : Under(popup.Child).OfType<ScrollViewer>().FirstOrDefault();
            var frame = lines == null ? null : lines.Parent as Decorator;
            if (frame == null) return;

            _box = new TextBox { FontSize = 16, Padding = new Thickness(2, 3, 2, 3), Background = Brushes.Transparent, VerticalContentAlignment = VerticalAlignment.Center };
            var hint = new TextBlock { Text = "Search", FontSize = 16, Foreground = Brushes.Gray, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0) };
            _none = new TextBlock { Text = "Nothing found", FontSize = 16, Margin = new Thickness(7, 2, 7, 6), Visibility = Visibility.Collapsed };
            var top = new Grid { Margin = new Thickness(4), Background = Brushes.White };
            top.Children.Add(hint);
            top.Children.Add(_box);

            frame.Child = null;
            var inside = new DockPanel();
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(_none, Dock.Top);
            inside.Children.Add(top);
            inside.Children.Add(_none);
            inside.Children.Add(lines);
            frame.Child = inside;

            _box.TextChanged += (s, e) =>
            {
                hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                inside.MinWidth = Math.Max(inside.MinWidth, inside.ActualWidth);     // it does not jump narrower while he types
                Show();
                lines.ScrollToTop();
            };
            _box.PreviewKeyDown += Key_Down;
        }

        void Show()
        {
            string typed = _box.Text;
            bool any = false;
            foreach (var line in Lines())
            {
                bool on = typed.Trim().Length == 0 || Matches(_list.ItemContainerGenerator.ItemFromContainer(line).ToString(), typed);
                line.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
                any |= on;
            }
            _none.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        }

        IEnumerable<ComboBoxItem> Lines()
        {
            return Enumerable.Range(0, _list.Items.Count).Select(i => _list.ItemContainerGenerator.ContainerFromIndex(i)).OfType<ComboBoxItem>();
        }

        // Enter takes the first line found, the down arrow goes into the lines.
        void Key_Down(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Down) return;
            var first = Lines().FirstOrDefault(l => l.Visibility == Visibility.Visible);
            e.Handled = true;
            if (first == null) return;
            if (e.Key == Key.Down) { first.Focus(); return; }
            if (_box.Text.Trim().Length > 0) _list.SelectedItem = _list.ItemContainerGenerator.ItemFromContainer(first);
            _list.IsDropDownOpen = false;
        }

        static IEnumerable<DependencyObject> Under(DependencyObject top)
        {
            if (top == null) yield break;
            yield return top;
            foreach (var child in LogicalTreeHelper.GetChildren(top).OfType<DependencyObject>())
                foreach (var d in Under(child)) yield return d;
        }
    }
}
