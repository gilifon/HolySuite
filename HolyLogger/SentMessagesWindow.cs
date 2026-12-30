using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HolyLogger
{
    // HELP > SUPPORT > MESSAGES YOU SENT: the list on the left, the newest first; the chosen message on the right.
    public class SentMessagesWindow : Window
    {
        readonly ListBox _list;
        readonly TextBlock _subject, _when, _none;
        readonly TextBox _body;
        readonly StackPanel _pictures;
        readonly ScrollViewer _pictureRow;
        readonly Grid _both;
        readonly string _folder;

        public SentMessagesWindow(string folder = null)
        {
            _folder = folder;
            Title = "Messages you sent";
            Width = 860; Height = 680; MinWidth = 640; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var root = new DockPanel { Margin = new Thickness(16) };

            var head = Text(16, "MutedTextBrush");
            head.Text = "The messages you sent to the developers. Our answers are in your own mail.";
            head.Margin = new Thickness(0, 0, 0, 10);
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);

            var close = new Button { Content = "Close", MinWidth = 100, Height = 36, FontSize = 16, IsCancel = true,
                                     HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            close.Click += (s, e) => Close();
            DockPanel.SetDock(close, Dock.Bottom);
            root.Children.Add(close);

            _none = Text(18, "TextBrush");
            _none.Text = "No messages yet.\n\nFrom version 10.0.45, HolyLogger keeps every message you send to the developers.";
            _none.TextAlignment = TextAlignment.Center;
            _none.VerticalAlignment = VerticalAlignment.Center;

            _list = new ListBox { FontSize = 16, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            _list.SetResourceReference(BackgroundProperty, "PanelBg");
            _list.SetResourceReference(ForegroundProperty, "TextBrush");
            _list.ItemContainerStyle = RowStyle();
            _list.SelectionChanged += (s, e) => ShowChosen();

            _subject = Text(20, "AccentBrush");
            _subject.FontWeight = FontWeights.Bold;
            _when = Text(16, "MutedTextBrush");
            _when.Margin = new Thickness(0, 4, 0, 10);
            _body = new TextBox { FontSize = 16, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, Padding = new Thickness(8),
                                  VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            _body.SetResourceReference(BackgroundProperty, "PanelBg");
            _body.SetResourceReference(ForegroundProperty, "TextBrush");
            // One row, however many pictures: six of them in rows left no room for the text.
            _pictures = new StackPanel { Orientation = Orientation.Horizontal };
            _pictureRow = new ScrollViewer { Content = _pictures, Margin = new Thickness(0, 10, 0, 0), HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                                             VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            _pictureRow.PreviewMouseWheel += (s, e) => { _pictureRow.ScrollToHorizontalOffset(_pictureRow.HorizontalOffset - e.Delta); e.Handled = true; };

            var right = new DockPanel { Margin = new Thickness(14, 0, 0, 0) };
            DockPanel.SetDock(_subject, Dock.Top);
            DockPanel.SetDock(_when, Dock.Top);
            DockPanel.SetDock(_pictureRow, Dock.Bottom);
            right.Children.Add(_subject);
            right.Children.Add(_when);
            right.Children.Add(_pictureRow);
            right.Children.Add(_body);

            _both = new Grid();
            _both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            _both.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(right, 1);
            _both.Children.Add(_list);
            _both.Children.Add(right);

            var middle = new Grid();
            middle.Children.Add(_both);
            middle.Children.Add(_none);
            root.Children.Add(middle);
            Content = root;

            Fill();
            WindowBounds.Attach(this, "SentMessages");
        }

        // Windows' own chosen line is a pale grey that is hard to see; this one is the blue of the other tables.
        static Style RowStyle() => (Style)System.Windows.Markup.XamlReader.Parse(
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>"
            + "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ListBoxItem'>"
            + "<Border x:Name='B' Background='Transparent'><ContentPresenter/></Border>"
            + "<ControlTemplate.Triggers><Trigger Property='IsSelected' Value='True'>"
            + "<Setter TargetName='B' Property='Background' Value='{DynamicResource SelectionBg}'/>"
            + "<Setter Property='Foreground' Value='{DynamicResource SelectionText}'/>"
            + "</Trigger></ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter></Style>");

        static TextBlock Text(double size, string brush)
        {
            var t = new TextBlock { FontSize = size, TextWrapping = TextWrapping.Wrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, brush);
            return t;
        }

        static string When(SentMessage m) => m.Sent.ToString("dd-MM-yyyy  HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        // Also after one more was sent while this window is open.
        internal void Fill()
        {
            _list.Items.Clear();
            foreach (SentMessage m in SentMessages.All(_folder))
            {
                var row = new StackPanel { Margin = new Thickness(4, 5, 4, 5) };
                row.Children.Add(new TextBlock { Text = When(m), Opacity = 0.75 });
                row.Children.Add(new TextBlock { Text = m.Subject, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = m.Subject });
                _list.Items.Add(new ListBoxItem { Content = row, Tag = m });
            }
            bool any = _list.Items.Count > 0;
            _both.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            _none.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
            if (any) _list.SelectedIndex = 0;
        }

        void ShowChosen()
        {
            var m = (_list.SelectedItem as ListBoxItem)?.Tag as SentMessage;
            if (m == null) return;
            _subject.Text = m.Subject;
            _subject.FlowDirection = SentMessages.IsRightToLeft(m.Subject) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            _when.Text = "Sent " + When(m) + ".  The answer goes to " + m.AnswerTo + ".";
            _body.Text = m.Body;
            _body.FlowDirection = SentMessages.IsRightToLeft(m.Body) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            _body.ScrollToHome();

            _pictures.Children.Clear();
            foreach (string path in m.Pictures) AddPicture(path);
            _pictureRow.Visibility = _pictures.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            _pictureRow.ScrollToHome();
        }

        const int PictureWidth = 260;

        void AddPicture(string path)
        {
            try
            {
                var bm = new BitmapImage();
                bm.BeginInit();
                bm.CacheOption = BitmapCacheOption.OnLoad;      // so the file is not held open
                bm.DecodePixelWidth = 2 * PictureWidth;         // sharp on a 200% screen, and a huge picture stays small in memory
                bm.UriSource = new Uri(path);
                bm.EndInit();
                // The whole picture always, whatever its shape; the frame, because a white picture has no edge of its own.
                var image = new Image { Source = bm, MaxWidth = PictureWidth, MaxHeight = 150, Stretch = Stretch.Uniform };
                var frame = new Border { Child = image, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 10, 6), VerticalAlignment = VerticalAlignment.Center,
                                         Cursor = Cursors.Hand, ToolTip = "Click to see it full size" };
                frame.SetResourceReference(Border.BorderBrushProperty, "ThemeBorderBrush");
                frame.MouseLeftButtonUp += (s, e) =>
                {
                    try { System.Diagnostics.Process.Start(path); }
                    catch (Exception ex) { Log.Swallow(ex); }
                };
                _pictures.Children.Add(frame);
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }
    }
}
