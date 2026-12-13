
using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace HolyLogger
{
    public partial class QRZPhotoWindow : Window
    {
        private static double? LastLeft;
        private static double? LastTop;
        private static double? LastWidth;
        private static double? LastHeight;

        public QRZPhotoWindow()
        {
            InitializeComponent();
        }

        private static bool IsValidCoord(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        public void SetPhoto(BitmapImage photo)
        {
            PhotoImage.Source = photo;
        }

        // SEEN ONLY WITH THE PHOTO IN IT. Windows shows a new window white for a moment, until WPF has drawn
        // into it. So it is opened cloaked - Windows does not show it, but it is laid out and painted - and
        // the cloak comes off after the first painting (the map window does the same, MainWindow.Map.cs).
        // Whatever happens, it comes off after a second.
        public void ShowWhenPainted()
        {
            try { new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle(); Cloak(true); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            ContentRendered += (s, e) => UncloakIn(16);   // one frame later, so the painting is on the screen
            UncloakIn(1000);
            Show();
        }

        private void UncloakIn(int ms)
        {
            var timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Send)
            { Interval = TimeSpan.FromMilliseconds(ms) };
            timer.Tick += (s, e) => { timer.Stop(); Cloak(false); };
            timer.Start();
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private void Cloak(bool on)
        {
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;      // closed meanwhile
            int value = on ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 13 /* DWMWA_CLOAK */, ref value, sizeof(int));
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (LastWidth.HasValue && LastHeight.HasValue && IsValidCoord(LastWidth.Value) && IsValidCoord(LastHeight.Value))
            {
                Width = LastWidth.Value;
                Height = LastHeight.Value;
            }

            if (LastLeft.HasValue && LastTop.HasValue && IsValidCoord(LastLeft.Value) && IsValidCoord(LastTop.Value))
            {
                Left = LastLeft.Value;
                Top = LastTop.Value;
            }
            else if (Owner != null)
            {
                Left = Owner.Left + Owner.Width - Width;
                Top = Owner.Top + Owner.Height - Height;
            }
        }

        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        protected override void OnLocationChanged(EventArgs e)
        {
            base.OnLocationChanged(e);
            if (WindowState == WindowState.Normal)
            {
                if (IsValidCoord(Left) && IsValidCoord(Top))
                {
                    LastLeft = Left;
                    LastTop = Top;
                }
            }
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
        {
            base.OnRenderSizeChanged(sizeInfo);
            if (WindowState == WindowState.Normal)
            {
                if (IsValidCoord(Width) && IsValidCoord(Height))
                {
                    LastWidth = Width;
                    LastHeight = Height;
                }
            }
        }

        private void Window_Closing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
            if (IsValidCoord(bounds.Left) && IsValidCoord(bounds.Top))
            {
                LastLeft = bounds.Left;
                LastTop = bounds.Top;
            }

            if (IsValidCoord(bounds.Width) && IsValidCoord(bounds.Height))
            {
                LastWidth = bounds.Width;
                LastHeight = bounds.Height;
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
            }
        }
    }
}
