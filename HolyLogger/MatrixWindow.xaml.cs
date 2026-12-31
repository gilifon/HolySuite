using Blue.Windows;
using HolyParser;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HolyLogger
{
    /// <summary>
    /// Interaction logic for MatrixWindow.xaml
    /// </summary>
    public partial class MatrixWindow : Window
    {
        string x_path = "Images/x.PNG";
        string v_path = "Images/v.PNG";
        string satx_path = "Images/satX.PNG";
        string satv_path = "Images/satV.PNG";

        BitmapImage x;
        BitmapImage v;
        BitmapImage satx;
        BitmapImage satv;

        private StickyWindow _stickyWindow;

        public MatrixWindow()
        {
            InitializeComponent();
            this.Loaded += MatrixWindow_Loaded; ;
            x = new BitmapImage(new Uri(x_path, UriKind.Relative));
            v = new BitmapImage(new Uri(v_path, UriKind.Relative));
                 satx = new BitmapImage(new Uri(satx_path, UriKind.Relative));
            satv = new BitmapImage(new Uri(satv_path, UriKind.Relative));
            Clear();
        }

        private void MatrixWindow_Loaded(object sender, RoutedEventArgs e)
        {
            _stickyWindow = new StickyWindow(this);
            _stickyWindow.StickToScreen = true;
            _stickyWindow.StickToOther = true;
            _stickyWindow.StickOnResize = true;
            _stickyWindow.StickOnMove = true;
        }

        public void Clear()
        {
            ClearMatrix();
            ClearDup();
        }
        public void ClearMatrix()
        {
            foreach (var yellow in _yellow) ((Panel)Content).Children.Remove(yellow);
            _yellow.Clear();

            SSB4.Source = x;
            SSB6.Source = x;
            SSB10.Source = x;
            SSB15.Source = x;
            SSB20.Source = x;
            SSB40.Source = x;
            SSB80.Source = x;
            SSB160.Source = x;
            SSBSAT.Source = satx;

            CW4.Source = x;
            CW6.Source = x;
            CW10.Source = x;
            CW15.Source = x;
            CW20.Source = x;
            CW40.Source = x;
            CW80.Source = x;
            CW160.Source = x;
            CWSAT.Source = satx;

            DIGI4.Source = x;
            DIGI6.Source = x;
            DIGI10.Source = x;
            DIGI15.Source = x;
            DIGI20.Source = x;
            DIGI40.Source = x;
            DIGI80.Source = x;
            DIGI160.Source = x;
            DIGISAT.Source = satx;
        }

        /// <summary>Shows these modes only, side by side from the band names on.</summary>
        public void ShowOnly(ICollection<Mode> modes)
        {
            double[] places = { SSB4.Margin.Left, CW4.Margin.Left, DIGI4.Margin.Left };
            int next = 0;
            ShowColumn(modes.Contains(Mode.SSB), places, ref next, LSSB, SSB4, SSB6, SSB10, SSB15, SSB20, SSB40, SSB80, SSB160, SSBSAT);
            ShowColumn(modes.Contains(Mode.CW), places, ref next, LCW, CW4, CW6, CW10, CW15, CW20, CW40, CW80, CW160, CWSAT);
            ShowColumn(modes.Contains(Mode.DIGI), places, ref next, LDIGI, DIGI4, DIGI6, DIGI10, DIGI15, DIGI20, DIGI40, DIGI80, DIGI160, DIGISAT);
        }

        // A shown column moves to the first free place, so no empty column stays between the bands and the marks.
        private static void ShowColumn(bool shown, double[] places, ref int next, params FrameworkElement[] parts)
        {
            double left = shown ? parts[1].Margin.Left - places[next++] : 0;
            foreach (var part in parts)
            {
                part.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
                part.RenderTransform = left == 0 ? Transform.Identity : new TranslateTransform(-left, 0);
            }
        }

        // Yellow behind the tick of a band that is confirmed, as in the main window's line. It goes with its
        // tick: hidden and moved together with it when only one mode is shown.
        private readonly List<Border> _yellow = new List<Border>();

        // A paper card is white with a black frame; with both, half yellow and half white (his design, 2026-12-31).
        private static readonly Brush YellowAndPaper = new LinearGradientBrush(new GradientStopCollection
        {
            new GradientStop(Color.FromRgb(0xFF, 0xF1, 0x76), 0.5), new GradientStop(Colors.White, 0.5),
        }, 0);

        private void PutBehind(Image mark, bool confirmed, bool paper)
        {
            Border before = _yellow.FirstOrDefault(y => ReferenceEquals(y.Tag, mark));
            if (before != null)
            {
                bool hadPaper = before.BorderThickness.Left > 0;
                confirmed |= !hadPaper || ReferenceEquals(before.Background, YellowAndPaper);
                paper |= hadPaper;
                _yellow.Remove(before);
                ((Panel)Content).Children.Remove(before);
            }
            const double rim = 5;
            var yellow = new Border
            {
                Tag = mark, Width = mark.Width + 2 * rim, Height = mark.Height + 2 * rim, CornerRadius = new CornerRadius(4),
                Margin = new Thickness(mark.Margin.Left - rim, mark.Margin.Top - rim, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            };
            if (paper)
            {
                yellow.Background = confirmed ? YellowAndPaper : Brushes.White;
                yellow.BorderBrush = Brushes.Black;
                yellow.BorderThickness = new Thickness(1.5);
                yellow.CornerRadius = new CornerRadius(0);
            }
            else yellow.SetResourceReference(Border.BackgroundProperty, "RowLotwBg");
            yellow.SetBinding(VisibilityProperty, new System.Windows.Data.Binding("Visibility") { Source = mark });
            yellow.SetBinding(RenderTransformProperty, new System.Windows.Data.Binding("RenderTransform") { Source = mark });
            _yellow.Add(yellow);
            ((Panel)Content).Children.Insert(0, yellow);
        }

        public void SetMatrix(Mode mode, string band, bool confirmed, bool paper = false)
        {
            SetMatrix(mode, band);
            if (!confirmed && !paper) return;
            var mark = FindName(mode + (band == "13CM" ? "SAT" : (band ?? "").TrimEnd('M'))) as Image;
            if (mark != null) PutBehind(mark, confirmed, paper);
        }

        private void SetMatrix(Mode mode, string band)
        {
            switch (mode)
            {
                case Mode.SSB:
                    if (band == "4M") SSB4.Source = v;
                    if (band == "6M") SSB6.Source = v;
                    if (band == "10M") SSB10.Source = v;
                    if (band == "15M") SSB15.Source = v;
                    if (band == "20M") SSB20.Source = v;
                    if (band == "40M") SSB40.Source = v;
                    if (band == "80M") SSB80.Source = v;
                    if (band == "160M") SSB160.Source = v;
                    if (band == "13CM") SSBSAT.Source = satv;
                    break;
                case Mode.CW:
                    if (band == "4M") CW4.Source = v;
                    if (band == "6M") CW6.Source = v;
                    if (band == "10M") CW10.Source = v;
                    if (band == "15M") CW15.Source = v;
                    if (band == "20M") CW20.Source = v;
                    if (band == "40M") CW40.Source = v;
                    if (band == "80M") CW80.Source = v;
                    if (band == "160M") CW160.Source = v;
                    if (band == "13CM") CWSAT.Source = satv;
                    break;
                case Mode.DIGI:
                    if (band == "4M") DIGI4.Source = v;
                    if (band == "6M") DIGI6.Source = v;
                    if (band == "10M") DIGI10.Source = v;
                    if (band == "15M") DIGI15.Source = v;
                    if (band == "20M") DIGI20.Source = v;
                    if (band == "40M") DIGI40.Source = v;
                    if (band == "80M") DIGI80.Source = v;
                    if (band == "160M") DIGI160.Source = v;
                    if (band == "13CM") DIGISAT.Source = satv;
                    break;
                default:
                    break;
            }
        }

        public void ClearDup()
        {
            L_dup.Visibility = Visibility.Hidden;
        }
        public void SetDup()
        {
            L_dup.Visibility = Visibility.Visible;
        }

        private void MatrixWindow1_LocationChanged(object sender, EventArgs e)
        {
            if (this.Left >= 0)
                Properties.Settings.Default.MatrixWindowLeft = this.Left;
            if (this.Top >= 0)
                Properties.Settings.Default.MatrixWindowTop = this.Top;
        }
    }
}
