using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace HolyLogger
{
    // A SPINNER THAT KEEPS TURNING WHILE THE WINDOW IS BUSY (his wish, 2026-12-06: the Potential
    // Certificates folder took a second or two to open and only said "Working out your certificates...").
    //
    // The slow part - counting the certificates and building the report's table - runs on the window's own
    // thread, and an ordinary WPF animation is ticked by that same thread, so it would stand still for
    // exactly as long as the wait lasts. This one lives on a thread of its own: its picture is drawn into a
    // HostVisual through a VisualTarget owned by that thread, so it turns however busy the window is.
    //
    // It shows itself only after a quarter of a second, so a quick report does not flash it.
    public sealed class BusySpinner : FrameworkElement
    {
        private const double W = 440, H = 76;
        private readonly HostVisual _host = new HostVisual();
        private Dispatcher _spinnerThread;
        private TextBlock _text;
        private Border _box;
        private Grid _root;
        private Storyboard _turn;
        private DispatcherTimer _delay;

        public BusySpinner()
        {
            AddVisualChild(_host);
            Visibility = Visibility.Collapsed;
            IsHitTestVisible = false;
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _host;
        protected override Size MeasureOverride(Size available) => new Size(W, H);
        protected override Size ArrangeOverride(Size final) => new Size(W, H);

        // Shows the spinner with these words (after the short delay) and starts it turning.
        public void Show(string words)
        {
            try
            {
                EnsureThread();
                Visibility = Visibility.Visible;
                _spinnerThread.BeginInvoke(new Action(() =>
                {
                    _text.Text = words;
                    _root.UpdateLayout();                 // the frame fits the new words
                    _box.Opacity = 0;
                    _turn.Begin(_box, true);
                    _delay.Stop();
                    _delay.Start();
                }));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public void Hide()
        {
            Visibility = Visibility.Collapsed;
            try
            {
                _spinnerThread?.BeginInvoke(new Action(() =>
                {
                    _delay.Stop();
                    _box.Opacity = 0;
                    _turn.Stop(_box);
                }));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Ends the spinner's thread; the window calls this when it closes.
        public void Shut()
        {
            try { _spinnerThread?.BeginInvokeShutdown(DispatcherPriority.Normal); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            _spinnerThread = null;
        }

        private void EnsureThread()
        {
            if (_spinnerThread != null) return;
            using (var ready = new ManualResetEvent(false))
            {
                var thread = new Thread(() =>
                {
                    var target = new VisualTarget(_host);
                    var source = new TargetSource(target) { RootVisual = Build() };
                    _spinnerThread = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    try { Dispatcher.Run(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                    // NOTHING TO TIDY BY HAND. Shutting the dispatcher down already disposed the target,
                    // and touching it after that threw on this thread - an exception no one catches, which
                    // takes the whole program down (his report, 2026-12-06: HolyLogger hung on closing).
                    // Whatever happens here must never leave this thread.
                    try { if (!target.Dispatcher.HasShutdownFinished) target.Dispose(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                })
                { IsBackground = true, Name = "Busy spinner" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.WaitOne();
            }
        }

        // Built on the spinner's thread: its brushes and shapes belong to that thread.
        // THE FRAME FITS ITS WORDS (his wish, 2026-12-08: "the frame is much wider than the text"): the
        // frame is as wide as the ring and the words need, centred in the spinner's fixed place.
        private Grid Build()
        {
            var accent = new SolidColorBrush(Color.FromRgb(0x1E, 0x6F, 0xD0));
            var track = new SolidColorBrush(Color.FromRgb(0xD6, 0xE4, 0xF5));

            var ring = new Grid { Width = 44, Height = 44, Margin = new Thickness(0, 0, 16, 0) };
            ring.Children.Add(new Ellipse { Stroke = track, StrokeThickness = 6 });
            // A quarter of the ring in the accent colour, turning.
            var arc = new Path
            {
                Stroke = accent, StrokeThickness = 6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Data = Geometry.Parse("M 22,3 A 19,19 0 0 1 41,22"),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new RotateTransform(0),
            };
            arc.Name = "Arc";
            ring.Children.Add(arc);

            _text = new TextBlock
            {
                FontSize = 18, FontWeight = FontWeights.Bold, Foreground = accent,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            row.Children.Add(ring);
            row.Children.Add(_text);

            _box = new Border
            {
                Height = H, MaxWidth = W, HorizontalAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(18, 0, 22, 0), CornerRadius = new CornerRadius(8),
                Background = Brushes.White, BorderBrush = accent, BorderThickness = new Thickness(1.5),
                Child = row, Opacity = 0,
            };
            NameScope.SetNameScope(_box, new NameScope());
            _box.RegisterName("Arc", arc);

            var spin = new DoubleAnimation(0, 360, new Duration(TimeSpan.FromSeconds(0.9))) { RepeatBehavior = RepeatBehavior.Forever };
            Storyboard.SetTargetName(spin, "Arc");
            Storyboard.SetTargetProperty(spin, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
            _turn = new Storyboard();
            _turn.Children.Add(spin);

            _delay = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _delay.Tick += (s, e) => { _delay.Stop(); _box.Opacity = 1; };

            _root = new Grid { Width = W, Height = H };
            _root.Children.Add(_box);
            _root.Measure(new Size(W, H));
            _root.Arrange(new Rect(0, 0, W, H));
            return _root;
        }

        // Lets a VisualTarget take a tree of elements: lays the tree out when it is set.
        private sealed class TargetSource : PresentationSource
        {
            private readonly VisualTarget _target;
            public TargetSource(VisualTarget target) { _target = target; }

            public override Visual RootVisual
            {
                get { return _target.RootVisual; }
                set
                {
                    Visual old = _target.RootVisual;
                    _target.RootVisual = value;
                    RootChanged(old, value);
                }
            }

            public override bool IsDisposed => false;
            protected override CompositionTarget GetCompositionTargetCore() => _target;
        }
    }
}
