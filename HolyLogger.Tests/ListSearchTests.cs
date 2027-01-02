using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // THE SEARCH BOX IN THE LIST OF RADIOS (ListSearch.cs).
    public static class ListSearchTests
    {
        [Test] public static void The_radio_is_found_as_people_write_it()
        {
            foreach (string typed in new[] { "7300", "ic7300", "IC-7300", "icom 7300", "7300 icom", "" })
                Check.True(ListSearch.Matches("Icom IC-7300", typed), typed);
            Check.False(ListSearch.Matches("Icom IC-7300", "yaesu 7300"), "another maker");
            Check.False(ListSearch.Matches("Icom IC-7300", "7301"), "another number");
        }

        [Test] public static void Typing_leaves_only_the_radios_found_and_the_chosen_one_stays()
        {
            var list = new ComboBox { Width = 230, ItemsSource = new[] { "Hamlib NET rigctl", "Icom IC-7300", "Icom IC-7300MK2", "Yaesu FT-891" }, SelectedIndex = -1 };
            var grid = new Grid(); grid.Children.Add(list);
            int changes = 0;
            list.SelectionChanged += (s, e) => changes++;
            ListSearch.Attach(list, "Choose your radio");
            var hint = grid.Children.OfType<TextBlock>().Single();
            Check.Equal(Visibility.Visible, hint.Visibility, "nothing chosen"); list.SelectedIndex = 3; Check.Equal(Visibility.Collapsed, hint.Visibility, "chosen"); changes = 0;
            var w = new Window { Content = grid, Left = -5000, Top = -5000, Width = 300, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            w.Show();
            try
            {
                list.IsDropDownOpen = true;
                Idle();
                var popup = (Popup)list.Template.FindName("PART_Popup", list);
                var box = Find<TextBox>(popup.Child);
                Check.True(box != null, "the box is in the list");
                box.Text = "7300";
                Idle();
                Check.Equal("Icom IC-7300,Icom IC-7300MK2", Seen(list));
                Check.Equal(3, list.SelectedIndex, "the chosen radio"); Check.Equal(0, changes);
                box.Text = "zzz";
                Check.Equal("", Seen(list));
                box.Text = "";
                Check.Equal(4, Seen(list).Split(',').Length, "all are back");
            }
            finally { w.Close(); }
        }

        static void Idle() { Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); }

        static string Seen(ComboBox list)
        {
            return string.Join(",", Enumerable.Range(0, list.Items.Count).Where(i => ((UIElement)list.ItemContainerGenerator.ContainerFromIndex(i)).Visibility == Visibility.Visible).Select(i => list.Items[i]));
        }

        static T Find<T>(DependencyObject d) where T : DependencyObject
        {
            if (d == null || d is T) return (T)d;
            return Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(d)).Select(i => Find<T>(VisualTreeHelper.GetChild(d, i))).FirstOrDefault(x => x != null);
        }
    }
}
