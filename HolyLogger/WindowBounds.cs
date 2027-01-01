using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Newtonsoft.Json;

namespace HolyLogger
{
    // Remembers a window's position and size across sessions.
    //
    // Every placement lives in ONE setting (Settings.WindowBoundsJson) keyed by a short name, instead of
    // four typed settings per window. That means a new window opts in with a single Attach() call and no
    // Settings.settings edit, and a PROFILE (which snapshots Properties.Settings) captures every window's
    // placement automatically.
    //
    // Usage, at the end of a window's constructor:  WindowBounds.Attach(this, "ViewLogs");
    internal static class WindowBounds
    {
        private class Box
        {
            public double L { get; set; }
            public double T { get; set; }
            public double W { get; set; }
            public double H { get; set; }
        }

        // Every window currently using this helper, so the placement of windows still OPEN at
        // shutdown can be saved too (see SaveAllOpen).
        private static readonly Dictionary<Window, string> _attached = new Dictionary<Window, string>();

        // Restores the saved placement now and saves it again when the window closes.
        public static void Attach(Window window, string key)
        {
            if (window == null || string.IsNullOrWhiteSpace(key)) return;
            Restore(window, key);
            _attached[window] = key;
            window.Closing += (s, e) => Save(window, key);
            window.Closed += (s, e) => _attached.Remove(window);
        }

        // Has this window ever been placed by the operator? Asked BEFORE opening a window that wants
        // its own first-time position (Try Again opens centred on the log table). Once there is a
        // saved placement, that placement wins and the first-time rule never applies again.
        public static bool HasSaved(string key)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(key)) return false;
                return Load().TryGetValue(key, out Box b) && b != null && IsRealNumber(b.L) && IsRealNumber(b.T);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // FOR A WINDOW THAT IS NOT ALWAYS WHERE THE OPERATOR PUT IT. The map window spends part of its
        // life pinned onto the main window, and that place is not its own - so it cannot use Attach,
        // which would save whatever it happened to be at closing. It stores its FLOATING placement
        // itself, through these two, in the same one setting as every other window.
        public static bool TryGetSaved(string key, out Rect rect)
        {
            rect = Rect.Empty;
            try
            {
                if (string.IsNullOrWhiteSpace(key)) return false;
                if (!Load().TryGetValue(key, out Box b) || b == null) return false;
                if (!IsRealNumber(b.L) || !IsRealNumber(b.T) || b.W <= 0 || b.H <= 0) return false;
                rect = new Rect(b.L, b.T, b.W, b.H);
                return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        public static void SaveRect(string key, Rect r)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(key) || r.IsEmpty) return;
                if (!IsRealNumber(r.Left) || !IsRealNumber(r.Top) || r.Width <= 0 || r.Height <= 0) return;
                var all = Load();
                all[key] = new Box { L = r.Left, T = r.Top, W = r.Width, H = r.Height };
                Properties.Settings.Default.WindowBoundsJson = JsonConvert.SerializeObject(all);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The name an attached window is kept under, null for a window that is not attached.
        internal static string KeyOf(Window window)
        {
            string key;
            return window != null && _attached.TryGetValue(window, out key) ? key : null;
        }

        // A size smaller than the layout's minimum (see WindowFit). Size.Empty: no such size any more.
        internal static void SaveSmall(string key, Size size)
        {
            if (!size.IsEmpty) { SaveRect(key, new Rect(0, 0, size.Width, size.Height)); return; }
            var all = Load();
            if (!all.Remove(key)) return;
            Properties.Settings.Default.WindowBoundsJson = JsonConvert.SerializeObject(all);
            Properties.Settings.Default.Save();
        }

        // The same rescue Attach runs after a restore, for a window that places itself.
        public static void KeepOnScreen(Window window) => EnsureVisibleOnSomeScreen(window);

        // Saves the placement of every attached window that is still open.
        //
        // Closing a window yourself saves it, but when the PROGRAM closes the child windows are torn
        // down without that handler doing the work - so a window left open at exit lost the position it
        // had been moved to. The main window calls this during shutdown, before settings are flushed.
        public static void SaveAllOpen()
        {
            WindowFit.SaveAllOpen();
            foreach (var pair in new List<KeyValuePair<Window, string>>(_attached))
            {
                try { Save(pair.Key, pair.Value); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        private static void Restore(Window window, string key)
        {
            try
            {
                var all = Load();
                if (!all.TryGetValue(key, out Box b) || b == null) return;

                // Size first, so the visibility net below measures the real window.
                //
                // A saved size SMALLER than the window's own minimum is raised to that minimum, not
                // thrown away. Discarding it was the old rule, and it turned a 20px correction into a
                // window that jumped to a completely different size: My Favorite Channels had 300 saved,
                // its MinWidth went to 380 so the OK button would stop being cut off, and the whole 300
                // was ignored - so the window opened at its XAML default of 540 and looked as though it
                // had forgotten everything. Clamping keeps the operator's own size wherever it is still
                // usable, which is what a remembered size is for.
                // A window whose WIDTH is content-driven is left alone, for the same reason the height
                // is below: its width is worked out from what it is showing, and a width saved from a
                // session when it was showing something else is not an improvement on that. Without
                // this, a window that had been made content-sized went on opening at whatever width it
                // happened to have before the change - so no adjustment to its layout ever reached the
                // operator, and it looked as though nothing had been done.
                bool widthIsAuto = window.SizeToContent == SizeToContent.Width
                                || window.SizeToContent == SizeToContent.WidthAndHeight;
                if (!widthIsAuto && b.W > 0) window.Width = Math.Max(b.W, window.MinWidth);

                // A window whose height is content-driven (SizeToContent="Height" / "WidthAndHeight") must
                // never have Height set explicitly - WPF throws if you try, and the whole point of that
                // setting is to always fit the CURRENT content, not a size saved from a session when the
                // content was a different height (this is what previously left a stale, oversized empty
                // area under a window's content after that content was trimmed down).
                bool heightIsAuto = window.SizeToContent == SizeToContent.Height
                                 || window.SizeToContent == SizeToContent.WidthAndHeight;
                if (!heightIsAuto && b.H > 0) window.Height = Math.Max(b.H, window.MinHeight);

                // Apply the saved corner whenever it is a real number - including on a second monitor.
                // This used to be gated on a test against SystemParameters.VirtualScreen*, which WPF
                // reports in device-independent units; on a scaled multi-monitor desktop that rejected
                // perfectly good positions and silently re-centred the window, which is exactly what
                // "it does not remember where I put it" looked like.
                if (IsRealNumber(b.L) && IsRealNumber(b.T))
                {
                    window.WindowStartupLocation = WindowStartupLocation.Manual;
                    window.Left = b.L;
                    window.Top = b.T;
                }

                window.Loaded += (s, e) =>
                {
                    EnsureVisibleOnSomeScreen(window);

                    // A window that disables the rest of the program while it is up must never be the
                    // one the operator cannot find. The Log Fixer opened behind the Log Workshop on a
                    // second screen, and every other window went dead with nothing on screen to say
                    // why - the program looked hung and there was no way back without the Task Manager.
                    try { window.Activate(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static bool IsRealNumber(double v) => !double.IsNaN(v) && !double.IsInfinity(v);

        // Safety net, after layout: the WHOLE window is brought inside the work area of the screen it
        // is mostly on - size first, then position.
        //
        // It used to ask only whether a grab handle's worth of title bar touched some monitor, and
        // that is not the same question. A Log Fixer restored to 2190,-27 passed it: the second screen
        // begins a little above zero, so a sliver of title bar was technically on it. In practice the
        // window sat behind the Log Workshop with its title bar level with the top edge of the screen,
        // it was MODAL so every other window went dead, and the program could not be used or escaped
        // from at all. "Technically reachable" is not the standard; "fully on a screen" is.
        //
        // Measured against the real monitor rectangles, converted into the same device-independent
        // units the window's Left/Top use, so a scaled multi-monitor desktop is judged correctly.
        // SystemParameters.WorkArea is never consulted: it answers for the primary screen only, and
        // trusting it is what stranded a window on this very desktop once before.
        private static void EnsureVisibleOnSomeScreen(Window window)
        {
            try
            {
                if (window.WindowState != WindowState.Normal) return;
                if (!IsRealNumber(window.Left) || !IsRealNumber(window.Top)) return;

                var src = PresentationSource.FromVisual(window);
                double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
                double sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
                if (sx <= 0) sx = 1.0;
                if (sy <= 0) sy = 1.0;

                double w = IsRealNumber(window.Width) && window.Width > 0 ? window.Width : window.ActualWidth;
                double h = IsRealNumber(window.Height) && window.Height > 0 ? window.Height : window.ActualHeight;
                if (w <= 0 || h <= 0) return;
                var current = new Rect(window.Left, window.Top, w, h);

                // The screen this window is MOSTLY on, so a rescue never throws it onto a different
                // monitor from the one the operator put it on. Nothing overlapping at all -> primary.
                Rect best = Rect.Empty;
                double bestArea = -1;
                foreach (var screen in System.Windows.Forms.Screen.AllScreens)
                {
                    var wa = screen.WorkingArea;
                    var dips = new Rect(wa.Left / sx, wa.Top / sy, wa.Width / sx, wa.Height / sy);
                    Rect over = Rect.Intersect(dips, current);
                    double area = over.IsEmpty ? 0 : over.Width * over.Height;
                    if (area > bestArea) { bestArea = area; best = dips; }
                    if (screen.Primary && bestArea <= 0) best = dips;
                }
                if (best.IsEmpty) return;

                // A window taller or wider than its screen pushes its own title bar off the top: that
                // is how a 1010-high window landed on an 840-high screen with nothing left to grab.
                double newW = Math.Min(w, best.Width);
                double newH = Math.Min(h, best.Height);

                double newL = Math.Min(Math.Max(window.Left, best.Left), best.Right - newW);
                double newT = Math.Min(Math.Max(window.Top, best.Top), best.Bottom - newH);

                bool sizeChanged = Math.Abs(newW - w) > 0.5 || Math.Abs(newH - h) > 0.5;
                bool moved = Math.Abs(newL - window.Left) > 0.5 || Math.Abs(newT - window.Top) > 0.5;
                if (!sizeChanged && !moved) return;   // already wholly on a screen: leave it alone

                Log.Warn($"Window '{window.Title}' at {window.Left},{window.Top} {w}x{h} is not wholly on a "
                         + $"screen - moving to {newL},{newT} {newW}x{newH}.");

                // A content-sized window must never have its Height set - WPF throws, and its height is
                // the content's business anyway.
                bool heightIsAuto = window.SizeToContent == SizeToContent.Height
                                 || window.SizeToContent == SizeToContent.WidthAndHeight;
                bool widthIsAuto = window.SizeToContent == SizeToContent.Width
                                || window.SizeToContent == SizeToContent.WidthAndHeight;

                if (!widthIsAuto && sizeChanged) window.Width = Math.Max(newW, window.MinWidth);
                if (!heightIsAuto && sizeChanged) window.Height = Math.Max(newH, window.MinHeight);
                window.Left = newL;
                window.Top = newT;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void Save(Window window, string key)
        {
            try
            {
                // RestoreBounds when maximized/minimized, so we store the real (un-maximized) placement
                // rather than 0,0 and the full screen size.
                Rect r = window.WindowState == WindowState.Normal
                    ? new Rect(window.Left, window.Top, window.Width, window.Height)
                    : window.RestoreBounds;

                if (double.IsNaN(r.Left) || double.IsInfinity(r.Left) ||
                    double.IsNaN(r.Top) || double.IsInfinity(r.Top) ||
                    r.Width <= 0 || r.Height <= 0)
                    return;

                var all = Load();
                all[key] = new Box { L = r.Left, T = r.Top, W = r.Width, H = r.Height };
                Properties.Settings.Default.WindowBoundsJson = JsonConvert.SerializeObject(all);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static Dictionary<string, Box> Load()
        {
            try
            {
                string json = Properties.Settings.Default.WindowBoundsJson;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var parsed = JsonConvert.DeserializeObject<Dictionary<string, Box>>(json);
                    if (parsed != null) return parsed;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return new Dictionary<string, Box>(StringComparer.OrdinalIgnoreCase);
        }


    }

    // EVERY WINDOW FITS THE SCREEN, CAN BE DRAGGED BY ITS EDGES, AND SCROLLS WHAT DOES NOT FIT.
    //
    // He ran HolyLogger on a notebook with a low-resolution screen (2026-12-14): some windows opened
    // bigger than the screen and could not be dragged smaller, so their buttons could not be reached.
    // Half the dialogs refused resizing, and others stopped at a MinWidth/MinHeight bigger than that
    // screen. His rule, for ALL windows:
    //   1. a window opens wholly inside the screen;
    //   2. its edges can be dragged, smaller and bigger;
    //   3. what does not fit is reached with scroll bars;
    //   4. a window that fits looks exactly as it did before.
    //
    // DONE ONCE, FOR EVERY WINDOW THERE IS OR WILL BE. Install() gives every window a template with a
    // WindowFitHost round its content and handles its Loaded. No window has to ask for it.
    //
    // MinWidth/MinHeight KEEP THEIR MEANING: "the smallest size the layout is good at". Below it the
    // layout is no longer squeezed - it keeps that size and is scrolled. So the rule takes the minimum
    // off the window (leaving a small floor) and gives it to the host. Code may go on setting MinWidth
    // at any time; code that must READ the layout's minimum asks DesignMinWidth/DesignMinHeight.
    internal static class WindowFit
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool EnableWindow(IntPtr hWnd, bool enable);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool IsWindowEnabled(IntPtr hWnd);

        // Clicks and keys reach this window, or do not: what ShowDialog does to all the other windows.
        internal static void SetLocked(Window w, bool locked)
        {
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            if (hwnd != IntPtr.Zero) EnableWindow(hwnd, !locked);
        }

        // Every other window, for the time of a job they may not touch. Gives back the ones it locked.
        internal static List<Window> LockAllBut(Window free)
        {
            var locked = new List<Window>();
            if (Application.Current == null) return locked;
            foreach (Window w in Application.Current.Windows)
            {
                IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
                if (w == free || w is SupportMailWindow || hwnd == IntPtr.Zero || !IsWindowEnabled(hwnd)) continue;
                SetLocked(w, true);
                locked.Add(w);
            }
            return locked;
        }

        public const double FloorWidth = 200;
        public const double FloorHeight = 120;

        private static ControlTemplate _template;
        private static bool _installed;

        // Used by the app-wide Window style (Themes/Controls.xaml), which reaches the windows built as
        // plain "new Window"; every Window subclass gets it from Install.
        public static ControlTemplate Template
        {
            get
            {
                if (_template != null) return _template;
                // WPF's own window template, with the host added inside the border.
                var border = new FrameworkElementFactory(typeof(Border));
                border.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
                border.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
                border.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
                border.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
                var host = new FrameworkElementFactory(typeof(WindowFitHost));
                var adorners = new FrameworkElementFactory(typeof(System.Windows.Documents.AdornerDecorator));
                adorners.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
                host.AppendChild(adorners);
                border.AppendChild(host);
                var t = new ControlTemplate(typeof(Window)) { VisualTree = border };
                t.Seal();
                return _template = t;
            }
        }

        // Before the first window is made.
        public static void Install()
        {
            if (_installed) return;
            _installed = true;
            try
            {
                var style = new Style(typeof(Window));
                style.Setters.Add(new Setter(Control.TemplateProperty, Template));
                style.Seal();
                FrameworkElement.StyleProperty.OverrideMetadata(typeof(Window), new FrameworkPropertyMetadata(style));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnLoaded));
        }

        // Not windows the operator handles: the splash, and the CW sending display (clicks go through it).
        // And the map: it can be dragged already, its picture is drawn to the window's size, and pinned it
        // is a part of the main window. Its browser could not be scrolled this way either.
        private static bool IsLeftAlone(Window w) => w is SplashWindow || w is CwSendMonitorWindow || w is MapWindow;

        // A window's own title bar, when it is built in code (in XAML it is named CustomTitleBar). It stays
        // at the top, as wide as the window, while what is under it is scrolled.
        public static readonly DependencyProperty IsTitleBarProperty = DependencyProperty.RegisterAttached(
            "IsTitleBar", typeof(bool), typeof(WindowFit), new PropertyMetadata(false));
        public static void SetIsTitleBar(DependencyObject d, bool value) => d.SetValue(IsTitleBarProperty, value);
        public static bool GetIsTitleBar(DependencyObject d) => (bool)d.GetValue(IsTitleBarProperty);

        internal sealed class State
        {
            public WindowFitHost Host;
            public double DesignW, DesignH;        // the smallest WINDOW size the layout is good at
            public double LastW, LastH;            // the size before the change now going on
            public double FirstW, FirstH;          // the size it opened at, before the screen cut it down
            public double OpenedW = double.NaN, OpenedH = double.NaN;   // what the screen cut it down to
            public bool AutoW, AutoH;              // sized by its content when it opened
            public bool Firm;                      // not smaller than its layout (SetFirmMinimum)
            public bool Setting;                   // we are setting the minimum, not the window's own code
        }

        private static readonly Dictionary<Window, State> _states = new Dictionary<Window, State>();

        internal static bool IsAutoW(Window w) => w.SizeToContent == SizeToContent.Width || w.SizeToContent == SizeToContent.WidthAndHeight;
        internal static bool IsAutoH(Window w) => w.SizeToContent == SizeToContent.Height || w.SizeToContent == SizeToContent.WidthAndHeight;

        public static double DesignMinWidth(Window w)
        {
            State st;
            return w != null && _states.TryGetValue(w, out st) ? st.DesignW : (w == null ? 0 : w.MinWidth);
        }

        public static double DesignMinHeight(Window w)
        {
            State st;
            return w != null && _states.TryGetValue(w, out st) ? st.DesignH : (w == null ? 0 : w.MinHeight);
        }

        private static T FindBelow<T>(DependencyObject d, Predicate<T> wanted) where T : class
        {
            for (int i = 0; d != null && i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var child = VisualTreeHelper.GetChild(d, i);
                var hit = child as T;
                if (hit != null && wanted(hit)) return hit;
                hit = FindBelow(child, wanted);
                if (hit != null) return hit;
            }
            return null;
        }

        private static void OnLoaded(object sender, RoutedEventArgs e)
        {
            var w = sender as Window;
            KeepOffTheTaskbar(w);
            if (w == null || _states.ContainsKey(w) || IsLeftAlone(w)) return;
            try { Attach(w); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void Attach(Window w)
        {
            var host = FindBelow<WindowFitHost>(w, x => true);
            if (host == null) { Log.Warn("Window '" + w.Title + "' has a template of its own - it does not scroll."); return; }

            var st = new State { Host = host, AutoW = IsAutoW(w), AutoH = IsAutoH(w) };

            // A maximum that is the window's own size only said "this size and no other".
            if (w.MaxWidth <= Math.Max(w.MinWidth, st.AutoW ? 0 : w.ActualWidth)) w.MaxWidth = double.PositiveInfinity;
            if (w.MaxHeight <= Math.Max(w.MinHeight, st.AutoH ? 0 : w.ActualHeight)) w.MaxHeight = double.PositiveInfinity;

            bool wasFixed = w.ResizeMode == ResizeMode.NoResize || w.ResizeMode == ResizeMode.CanMinimize;
            if (wasFixed) MakeResizable(w, st);

            // A window nobody could resize was made for one size: that is its layout's minimum.
            st.DesignW = w.MinWidth;
            st.DesignH = w.MinHeight;
            if (wasFixed && !st.AutoW) st.DesignW = Math.Max(st.DesignW, double.IsNaN(w.Width) ? w.ActualWidth : w.Width);
            if (wasFixed && !st.AutoH) st.DesignH = Math.Max(st.DesignH, double.IsNaN(w.Height) ? w.ActualHeight : w.Height);
            st.LastW = st.FirstW = w.ActualWidth;
            st.LastH = st.FirstH = w.ActualHeight;

            _states[w] = st;
            host.Fit = st;

            var title = w.FindName("CustomTitleBar") as FrameworkElement ?? w.FindName("TitleBar") as FrameworkElement
                        ?? FindBelow<FrameworkElement>(host, GetIsTitleBar);
            if (title != null) host.SetTitleBar(title);

            LowerMinimum(w, st, true);
            LowerMinimum(w, st, false);
            var minW = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FrameworkElement.MinWidthProperty, typeof(Window));
            var minH = System.ComponentModel.DependencyPropertyDescriptor.FromProperty(FrameworkElement.MinHeightProperty, typeof(Window));
            EventHandler onMinW = (s, a) => MinimumChanged(w, st, true);
            EventHandler onMinH = (s, a) => MinimumChanged(w, st, false);
            minW.AddValueChanged(w, onMinW);
            minH.AddValueChanged(w, onMinH);

            w.SizeChanged += (s, a) =>
            {
                if (w.WindowState != WindowState.Normal) return;
                // The window's own code is raising its minimum, and WPF grew the window before telling anyone:
                // the size before that is what MinimumChanged needs.
                if (!st.Firm && (w.MinWidth > FloorWidth + 0.5 || w.MinHeight > FloorHeight + 0.5)) return;
                double wasW = st.LastW, wasH = st.LastH;
                st.LastW = w.ActualWidth;      // not the event's own size: that may be one change behind
                st.LastH = w.ActualHeight;

                // A WINDOW SIZED BY ITS CONTENT THAT GROWS is kept inside too: Audio Messages went off the
                // bottom of his notebook's screen (2026-12-14). Only when it was wholly inside before it
                // grew - one the operator himself has moved half off the screen stays where he put it.
                bool grew = (IsAutoW(w) && st.LastW > wasW + 0.5) || (IsAutoH(w) && st.LastH > wasH + 0.5);
                if (grew && wasW > 0 && wasH > 0 && !double.IsNaN(w.Left) && !double.IsNaN(w.Top)
                    && IsWhollyVisible(new Rect(w.Left, w.Top, wasW, wasH), ScaleOf(w)))
                    w.Dispatcher.BeginInvoke(new Action(() => { if (_states.ContainsKey(w)) FitNow(w, st); }),
                                             System.Windows.Threading.DispatcherPriority.Loaded);
            };
            w.Closing += (s, a) => SaveSmall(w, st);
            w.Closed += (s, a) =>
            {
                minW.RemoveValueChanged(w, onMinW);   // these two would keep the window alive for ever
                minH.RemoveValueChanged(w, onMinH);
                _states.Remove(w);
            };

            RestoreSmall(w, st);
            FitNow(w, st);
            // Once more when it is painted: many windows fill themselves in between.
            EventHandler painted = null;
            painted = (s, a) => { w.ContentRendered -= painted; FitNow(w, st); };
            w.ContentRendered += painted;
        }

        // ---- full screen ---------------------------------------------------------------------------
        //
        // A window with no Windows frame (WindowStyle None: the log, the Cluster, the Log Workshop ...) is
        // maximized by Windows over the whole monitor and 7 pixels past it on every side - measured on a
        // 1920 x 1080 screen: 47 pixels of the bottom behind the taskbar, and the log table's bottom scroll
        // bar with them (4X1ZQ, 2026-12-28). So such a window says itself how big full screen is: the work
        // area of the screen it is on.
        private const int WM_GETMINMAXINFO = 0x0024;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MINMAXINFO { public int ReservedX, ReservedY, MaxW, MaxH, MaxX, MaxY, MinTrackW, MinTrackH, MaxTrackW, MaxTrackH; }

        private static void KeepOffTheTaskbar(Window w)
        {
            try
            {
                if (w == null || w.WindowStyle != WindowStyle.None || w.AllowsTransparency) return;
                var source = PresentationSource.FromVisual(w) as System.Windows.Interop.HwndSource;
                if (source == null) return;
                source.RemoveHook(FullScreenIsTheWorkArea);   // Loaded can come more than once
                source.AddHook(FullScreenIsTheWorkArea);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static IntPtr FullScreenIsTheWorkArea(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg != WM_GETMINMAXINFO || lParam == IntPtr.Zero) return IntPtr.Zero;
            try
            {
                var screen = System.Windows.Forms.Screen.FromHandle(hwnd);
                var info = (MINMAXINFO)System.Runtime.InteropServices.Marshal.PtrToStructure(lParam, typeof(MINMAXINFO));
                // The place is counted from the corner of the monitor, not of the desktop.
                info.MaxX = screen.WorkingArea.Left - screen.Bounds.Left;
                info.MaxY = screen.WorkingArea.Top - screen.Bounds.Top;
                info.MaxW = screen.WorkingArea.Width;
                info.MaxH = screen.WorkingArea.Height;
                System.Runtime.InteropServices.Marshal.StructureToPtr(info, lParam, false);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return IntPtr.Zero;      // not "handled": WPF still puts in the smallest and biggest size
        }

        // ---- the edges -----------------------------------------------------------------------------
        private const int GWL_STYLE = -16, WS_MAXIMIZEBOX = 0x00010000, WS_MINIMIZEBOX = 0x00020000;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int value);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT r);

        private static void MakeResizable(Window w, State st)
        {
            bool couldMinimise = w.ResizeMode == ResizeMode.CanMinimize;
            Size before = FrameOf(w);

            if (w.WindowStyle == WindowStyle.None)
            {
                // No Windows frame to take hold of: the edge is ours. Any caption it had stays as it was.
                var chrome = System.Windows.Shell.WindowChrome.GetWindowChrome(w);
                System.Windows.Shell.WindowChrome.SetWindowChrome(w, new System.Windows.Shell.WindowChrome
                {
                    CaptionHeight = chrome == null ? 0 : chrome.CaptionHeight,
                    CornerRadius = new CornerRadius(0),
                    GlassFrameThickness = new Thickness(0),
                    ResizeBorderThickness = new Thickness(6),
                    UseAeroCaptionButtons = false
                });
            }
            w.ResizeMode = ResizeMode.CanResize;

            // Only the edges are new: no maximise (or minimise) button where there was none.
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            if (hwnd != IntPtr.Zero)
            {
                int style = GetWindowLong(hwnd, GWL_STYLE) & ~WS_MAXIMIZEBOX;
                if (!couldMinimise) style &= ~WS_MINIMIZEBOX;
                SetWindowLong(hwnd, GWL_STYLE, style);
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0004 | 0x0010 | 0x0020);
            }

            // A frame that can be dragged is a few pixels thicker. The window grows by them, so what is
            // inside keeps the size it had.
            // Not for a window with no Windows frame: its edge is inside it.
            if (w.WindowStyle == WindowStyle.None) return;
            Size after = FrameOf(w);
            double width = w.ActualWidth + after.Width - before.Width, height = w.ActualHeight + after.Height - before.Height;
            if (!st.AutoW) SetSide(w, true, width);
            if (!st.AutoH) SetSide(w, false, height);
        }

        // A WIDTH SET WHILE THE HEIGHT IS THE CONTENT'S IS NOT CARRIED OUT by WPF while the window is opening:
        // Width said 470 and the window stayed 460 (measured). So sizing by the content is off for that moment.
        private static void SetSide(Window w, bool width, double size)
        {
            SizeToContent mode = w.SizeToContent;
            if (mode != SizeToContent.Manual) w.SizeToContent = SizeToContent.Manual;
            if (width) w.Width = size; else w.Height = size;
            if (mode != SizeToContent.Manual) w.SizeToContent = mode;
        }

        // What the Windows frame takes from the window's size, in WPF units.
        internal static Size FrameOf(Window w)
        {
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            RECT o, c;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out o) || !GetClientRect(hwnd, out c)) return new Size(0, 0);
            Point scale = ScaleOf(w);
            return new Size(Math.Max(0, (o.Right - o.Left) - (c.Right - c.Left)) / scale.X,
                            Math.Max(0, (o.Bottom - o.Top) - (c.Bottom - c.Top)) / scale.Y);
        }

        private static Point ScaleOf(Window w)
        {
            var src = PresentationSource.FromVisual(w);
            double sx = src?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double sy = src?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;
            return new Point(sx > 0 ? sx : 1.0, sy > 0 ? sy : 1.0);
        }

        // ---- the minimum ---------------------------------------------------------------------------
        private static void LowerMinimum(Window w, State st, bool width)
        {
            st.Setting = true;
            try
            {
                if (width) w.MinWidth = Math.Min(FloorWidth, st.DesignW);
                else w.MinHeight = Math.Min(FloorHeight, st.DesignH);
            }
            finally { st.Setting = false; }
            st.Host.InvalidateMeasure();
        }

        // THE ONE KIND OF WINDOW THAT CANNOT BE DRAGGED SMALLER THAN ITS LAYOUT (the Logs window, 4Z1TL, 2027-01-01):
        // it stops there. On a screen smaller than that it stops at the screen, and the rest is scrolled as always.
        internal static void SetFirmMinimum(Window w, double width, double height)
        {
            State st;
            if (w == null || !_states.TryGetValue(w, out st)) return;
            bool first = !st.Firm;
            st.Firm = true;
            st.DesignW = width;
            st.DesignH = height;
            HoldFirm(w, st);
            if (first) w.LocationChanged += (s, a) => HoldFirm(w, st);      // it may be moved to a smaller screen
            w.UpdateLayout();
            FitNow(w, st);                                                  // it may have grown over the edge
        }

        private static void HoldFirm(Window w, State st)
        {
            Rect work = WorkAreaOf(w);
            double width = Math.Min(st.DesignW, work.Width), height = Math.Min(st.DesignH, work.Height);
            if (Math.Abs(w.MinWidth - width) < 0.5 && Math.Abs(w.MinHeight - height) < 0.5) return;
            st.Setting = true;
            try { w.MinWidth = width; w.MinHeight = height; }
            finally { st.Setting = false; }
            st.Host.InvalidateMeasure();
        }

        // The window's own code has set its minimum (the log follows the pinned map, the Support window
        // its pictures). WPF has already grown the window to it, as it always did. Only an operator who
        // had made the window smaller than its layout keeps his size.
        private static void MinimumChanged(Window w, State st, bool width)
        {
            if (st.Setting) return;
            bool manual = w.WindowState == WindowState.Normal && w.SizeToContent == SizeToContent.Manual;
            if (width)
            {
                double last = st.LastW;
                bool small = manual && last < st.DesignW - 1;
                st.DesignW = w.MinWidth;
                LowerMinimum(w, st, true);
                // Width still SAYS that size, so setting it again would do nothing: changed and put back.
                if (small) { w.Width = last + 1; w.Width = last; } else st.LastW = w.ActualWidth;
            }
            else
            {
                double last = st.LastH;
                bool small = manual && last < st.DesignH - 1;
                st.DesignH = w.MinHeight;
                LowerMinimum(w, st, false);
                if (small) { w.Height = last + 1; w.Height = last; } else st.LastH = w.ActualHeight;
            }
        }

        // ---- the screen ----------------------------------------------------------------------------

        // For the tests only: a screen of this size instead of the real one.
        internal static Rect? TestScreen;

        // The work area of the screen the window is mostly on, in WPF units. Never SystemParameters.WorkArea:
        // that one is the primary screen, whatever screen the window is on.
        internal static Rect WorkAreaOf(Window w)
        {
            if (TestScreen.HasValue) return TestScreen.Value;
            Point scale = ScaleOf(w);
            IntPtr hwnd = new System.Windows.Interop.WindowInteropHelper(w).Handle;
            var wa = hwnd != IntPtr.Zero ? System.Windows.Forms.Screen.FromHandle(hwnd).WorkingArea
                                         : System.Windows.Forms.Screen.PrimaryScreen.WorkingArea;
            return new Rect(wa.Left / scale.X, wa.Top / scale.Y, wa.Width / scale.X, wa.Height / scale.Y);
        }

        // Where a window of this size and place must go to be wholly inside the work area.
        // A window already inside it - give or take the 8 pixels of Windows' invisible edge - is not touched.
        internal static Rect PlaceInside(Rect window, Rect work)
        {
            const double edge = 8;
            if (window.Left >= work.Left - edge && window.Right <= work.Right + edge
                && window.Top >= work.Top && window.Bottom <= work.Bottom + edge) return window;
            double width = Math.Min(window.Width, work.Width);
            double height = Math.Min(window.Height, work.Height);
            return new Rect(Math.Min(Math.Max(window.Left, work.Left), work.Right - width),
                            Math.Min(Math.Max(window.Top, work.Top), work.Bottom - height), width, height);
        }

        // A window spread over two screens on purpose is wholly visible: it stays.
        private static bool IsWhollyVisible(Rect r, Point scale)
        {
            if (TestScreen.HasValue) return TestScreen.Value.Contains(r);
            double seen = 0;
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var wa = screen.WorkingArea;
                Rect over = Rect.Intersect(r, new Rect(wa.Left / scale.X, wa.Top / scale.Y, wa.Width / scale.X, wa.Height / scale.Y));
                if (!over.IsEmpty) seen += over.Width * over.Height;
            }
            return seen >= r.Width * r.Height - 1;
        }

        private static void FitNow(Window w, State st)
        {
            try
            {
                if (w.WindowState != WindowState.Normal || double.IsNaN(w.Left) || double.IsNaN(w.Top)) return;
                w.UpdateLayout();
                double width = w.ActualWidth, height = w.ActualHeight;
                if (width <= 0 || height <= 0) return;
                var now = new Rect(w.Left, w.Top, width, height);
                if (IsWhollyVisible(now, ScaleOf(w))) return;
                Rect to = PlaceInside(now, WorkAreaOf(w));
                if (to == now) return;

                Log.Warn($"Window '{w.Title}' {now} does not fit the screen - now {to}.");
                // A side sized by its content has been held to the screen by the host already.
                if (!IsAutoW(w) && to.Width < width - 0.5) { SetSide(w, true, to.Width); st.OpenedW = st.LastW = to.Width; }
                if (!IsAutoH(w) && to.Height < height - 0.5) { SetSide(w, false, to.Height); st.OpenedH = st.LastH = to.Height; }
                w.Left = to.Left;
                w.Top = to.Top;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ---- a size smaller than the layout is remembered --------------------------------------------
        //
        // Every window restores its own size in its constructor, and raises it to its minimum - which is
        // right for a size saved before a minimum was made bigger. A size the OPERATOR made smaller is
        // therefore kept apart, and put on after that. Not for a size the content decides (a message box is
        // different every time), and not for one the screen forced: on a bigger screen it opens whole again.
        private static string SmallKey(Window w)
        {
            string key = WindowBounds.KeyOf(w);
            if (key == null)
            {
                key = w.GetType().Name;
                if (w.GetType() == typeof(Window)) key += "." + w.Title;
            }
            return "Small:" + key;
        }

        private static void SaveSmall(Window w, State st)
        {
            try
            {
                if (w.WindowState != WindowState.Normal) return;
                double width = w.ActualWidth, height = w.ActualHeight;
                bool smallW = !st.AutoW && width < st.DesignW - 1 && !(Math.Abs(width - st.OpenedW) < 1);
                bool smallH = !st.AutoH && height < st.DesignH - 1 && !(Math.Abs(height - st.OpenedH) < 1);
                // A side that is not small is written as 1: "as the window decides". SaveRect takes no zero.
                WindowBounds.SaveSmall(SmallKey(w), smallW || smallH ? new Size(smallW ? width : 1, smallH ? height : 1) : Size.Empty);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal static void SaveAllOpen()
        {
            foreach (var pair in new List<KeyValuePair<Window, State>>(_states)) SaveSmall(pair.Key, pair.Value);
        }

        private static void RestoreSmall(Window w, State st)
        {
            Rect r;
            if (w.WindowState != WindowState.Normal || !WindowBounds.TryGetSaved(SmallKey(w), out r)) return;
            // LastW/LastH now, not at SizeChanged: the window may set its own minimum before that comes.
            if (!st.AutoW && r.Width > 1 && r.Width < st.DesignW) SetSide(w, true, st.LastW = Math.Max(r.Width, w.MinWidth));
            if (!st.AutoH && r.Height > 1 && r.Height < st.DesignH) SetSide(w, false, st.LastH = Math.Max(r.Height, w.MinHeight));
        }

        // The part of an element that is not scrolled out of sight, in the element's own units: all of it in
        // a window that is not scrolled, Rect.Empty when none of it is seen.
        public static Rect VisiblePart(Window w, FrameworkElement element)
        {
            var whole = new Rect(0, 0, element.ActualWidth, element.ActualHeight);
            State st;
            if (w == null || !_states.TryGetValue(w, out st) || !st.Host.IsScrolling) return whole;
            Rect view = element.TransformToAncestor(st.Host).Inverse.TransformBounds(st.Host.View);
            view.Intersect(whole);
            return view;
        }
    }

    // The box round a window's content. While the content fits it does nothing at all: the content gets
    // the same size it would get without it. When the window is smaller than the layout's minimum, the
    // content keeps that minimum and this box shows a part of it, with scroll bars.
    //
    // Not a ScrollViewer: that tells its content "you have endless room", and a layout made to fill the
    // window (a table taking what is left) has no answer to that.
    internal sealed class WindowFitHost : Decorator
    {
        private readonly ScrollBar _v = new ScrollBar { Orientation = Orientation.Vertical, Visibility = Visibility.Collapsed, SmallChange = 40, Focusable = false };
        private readonly ScrollBar _h = new ScrollBar { Orientation = Orientation.Horizontal, Visibility = Visibility.Collapsed, SmallChange = 40, Focusable = false };
        private readonly Border _corner = new Border();     // the square where the two bars meet
        private double _needW, _needH;            // the content's smallest size now
        private double _naturalW;                 // the width a content-sized window worked out for itself
        private double _overW, _overH;            // what the content was seen to need beyond its declared minimum
        private double _outW, _outH;              // the window's frame and border
        private bool _askedAgain;
        private FrameworkElement _title;
        private readonly TranslateTransform _titleMove = new TranslateTransform();
        private WindowFit.State _fit;

        public WindowFitHost()
        {
            ClipToBounds = true;
            AddVisualChild(_v);
            AddVisualChild(_h);
            AddVisualChild(_corner);
            _corner.SetResourceReference(Border.BackgroundProperty, SystemColors.ControlBrushKey);
            _v.ValueChanged += (s, e) => InvalidateArrange();
            _h.ValueChanged += (s, e) => InvalidateArrange();
            AddHandler(RequestBringIntoViewEvent, new RequestBringIntoViewEventHandler(OnBringIntoView));
        }

        internal WindowFit.State Fit { get { return _fit; } set { _fit = value; InvalidateMeasure(); } }

        internal ScrollBar VerticalBar => _v;
        internal ScrollBar HorizontalBar => _h;
        public bool IsScrolling => _v.Visibility == Visibility.Visible || _h.Visibility == Visibility.Visible;

        // Where the content is seen, in this box's units.
        public Rect View => new Rect(0, TitleBottom,
            Math.Max(0, RenderSize.Width - BarWidth), Math.Max(0, RenderSize.Height - BarHeight - TitleBottom));

        private double BarWidth => _v.Visibility == Visibility.Visible ? SystemParameters.VerticalScrollBarWidth : 0;
        private double BarHeight => _h.Visibility == Visibility.Visible ? SystemParameters.HorizontalScrollBarHeight : 0;
        private double TitleBottom => _title != null && _title.Visibility == Visibility.Visible ? _title.ActualHeight : 0;

        protected override int VisualChildrenCount => base.VisualChildrenCount + 3;
        protected override Visual GetVisualChild(int index)
        {
            int own = base.VisualChildrenCount;
            if (index < own) return base.GetVisualChild(index);
            if (index == own) return _v;
            if (index == own + 1) return _h;
            if (index == own + 2) return _corner;
            throw new ArgumentOutOfRangeException("index");
        }

        internal void SetTitleBar(FrameworkElement bar)
        {
            if (ReferenceEquals(_title, bar)) return;
            _title = bar;
            bar.RenderTransform = _titleMove;
            InvalidateMeasure();
        }

        protected override Size MeasureOverride(Size room)
        {
            var w = TemplatedParent as Window;
            if (Child == null || w == null) return base.MeasureOverride(room);

            bool autoW = WindowFit.IsAutoW(w), autoH = WindowFit.IsAutoH(w);

            // What surrounds this box in the window: the Windows frame and the window's own border.
            Size frame = WindowFit.FrameOf(w);
            double outW = frame.Width + w.BorderThickness.Left + w.BorderThickness.Right + w.Padding.Left + w.Padding.Right;
            double outH = frame.Height + w.BorderThickness.Top + w.BorderThickness.Bottom + w.Padding.Top + w.Padding.Bottom;

            double maxW = room.Width, maxH = room.Height;
            if ((autoW || autoH) && w.WindowState == WindowState.Normal)
            {
                Rect work = WindowFit.WorkAreaOf(w);
                if (autoW) maxW = Math.Min(maxW, Math.Max(1, work.Width - outW));
                if (autoH) maxH = Math.Min(maxH, Math.Max(1, work.Height - outH));
            }

            _outW = outW;
            _outH = outH;
            double designW = _fit == null ? 0 : Math.Max(0, _fit.DesignW - outW);
            double designH = _fit == null ? 0 : Math.Max(0, _fit.DesignH - outH);
            // Only in a window made smaller than it opened: at its own size it looks as it always did.
            if (_fit != null && !autoW && room.Width + outW < _fit.FirstW - 1) designW = Math.Max(designW, _overW);
            if (_fit != null && !autoH && room.Height + outH < _fit.FirstH - 1) designH = Math.Max(designH, _overH);
            bool wasAutoW = _fit != null && _fit.AutoW && !autoW;
            bool wasAutoH = _fit != null && _fit.AutoH && !autoH;

            bool v = false, h = false;
            Size content = new Size();
            for (int pass = 0; ; pass++)
            {
                double barW = v ? SystemParameters.VerticalScrollBarWidth : 0;
                double barH = h ? SystemParameters.HorizontalScrollBarHeight : 0;

                double minW = wasAutoW ? Math.Max(designW, _naturalW) : designW;
                double giveW = autoW ? room.Width : Math.Max(Math.Max(0, maxW - barW), minW);
                double minH = designH, giveH = room.Height;
                LimitTitle(autoW && !h ? 0 : giveW, maxW);
                if (!autoH)
                {
                    if (wasAutoH)
                    {
                        // Its height was its content's: that is asked again, as the width may have changed it.
                        double most = w.MaxHeight - outH;
                        Child.Measure(new Size(giveW, most > 0 ? most : double.PositiveInfinity));
                        minH = Math.Max(minH, Child.DesiredSize.Height);
                    }
                    giveH = Math.Max(Math.Max(0, maxH - barH), minH);
                }
                Child.Measure(new Size(giveW, giveH));
                content = Child.DesiredSize;

                _needW = autoW ? content.Width : minW;
                _needH = autoH ? content.Height : minH;
                if (autoW) _naturalW = content.Width;

                // Only ever added: taking a bar away again could go round for ever.
                bool needV = v || _needH > maxH - barH + 1;   // 1: windows come in whole pixels
                bool needH = h || _needW > maxW - barW + 1;
                if ((needV == v && needH == h) || pass == 3) break;
                v = needV;
                h = needH;
            }

            _v.Visibility = v ? Visibility.Visible : Visibility.Collapsed;
            _h.Visibility = h ? Visibility.Visible : Visibility.Collapsed;
            _v.Measure(new Size(SystemParameters.VerticalScrollBarWidth, double.PositiveInfinity));
            _h.Measure(new Size(double.PositiveInfinity, SystemParameters.HorizontalScrollBarHeight));
            _corner.Measure(new Size(BarWidth, BarHeight));

            return new Size(Math.Min(content.Width + BarWidth, maxW), Math.Min(content.Height + BarHeight, maxH));
        }

        // The title bar is never wider than the window, or its close button would be scrolled away.
        private void LimitTitle(double contentW, double windowW)
        {
            if (_title == null) return;
            if (double.IsInfinity(windowW) || double.IsInfinity(contentW) || contentW <= windowW + 0.5)
            {
                if (_title.ReadLocalValue(WidthProperty) != DependencyProperty.UnsetValue)
                {
                    _title.ClearValue(WidthProperty);
                    _title.ClearValue(HorizontalAlignmentProperty);
                }
                return;
            }
            double width = Math.Max(0, windowW - TitleInset());
            if (double.IsNaN(_title.Width) || Math.Abs(_title.Width - width) > 0.5)
            {
                _title.Width = width;
                _title.HorizontalAlignment = HorizontalAlignment.Left;
            }
        }

        // A frame drawn inside the content (the blue edge of the Log Workshop) stands on both its sides.
        private double TitleInset()
        {
            try
            {
                var content = Child as Visual;
                if (content == null || !content.IsAncestorOf(_title)) return 0;
                double left = _title.TransformToAncestor(content).Transform(new Point(0, 0)).X - _titleMove.X;
                return Math.Max(0, 2 * left);
            }
            catch (InvalidOperationException) { return 0; }
        }

        protected override Size ArrangeOverride(Size size)
        {
            if (Child == null) return size;
            double viewW = Math.Max(0, size.Width - BarWidth), viewH = Math.Max(0, size.Height - BarHeight);
            double w = Math.Max(viewW, _needW), h = Math.Max(viewH, _needH);
            if (_h.Visibility != Visibility.Visible) w = viewW;
            if (_v.Visibility != Visibility.Visible) h = viewH;

            _v.Maximum = Math.Max(0, h - viewH);
            _h.Maximum = Math.Max(0, w - viewW);
            _v.ViewportSize = viewH; _v.LargeChange = Math.Max(40, viewH - 40);
            _h.ViewportSize = viewW; _h.LargeChange = Math.Max(40, viewW - 40);
            double x = Math.Round(Math.Min(_h.Value, _h.Maximum)), y = Math.Round(Math.Min(_v.Value, _v.Maximum));

            Child.Arrange(new Rect(-x, -y, w, h));
            SeeWhatSticksOut(size, w, h);
            _titleMove.X = x;
            _titleMove.Y = y;
            RaiseTitle(x > 0 || y > 0);

            // The vertical bar starts under the title bar: the close button is up there, and in a window
            // that draws its own title Windows takes every press on that strip for a drag of the window.
            double top = Math.Min(TitleBottom, viewH);
            _v.Arrange(new Rect(viewW, top, BarWidth, viewH - top));
            _h.Arrange(new Rect(0, viewH, viewW, BarHeight));
            _corner.Arrange(new Rect(viewW, viewH, BarWidth, BarHeight));
            return size;
        }

        // While it is scrolled, the title bar is painted over what passes under it. It may stand inside a panel
        // of its own (the main window's does, with the menu), so every panel up to the content is raised too.
        // Put back as they were when nothing is scrolled.
        private readonly List<KeyValuePair<UIElement, int>> _raised = new List<KeyValuePair<UIElement, int>>();
        private void RaiseTitle(bool raise)
        {
            if (_title == null || raise == (_raised.Count > 0)) return;
            if (raise)
            {
                for (DependencyObject d = _title; d != null && !ReferenceEquals(d, Child); d = VisualTreeHelper.GetParent(d))
                {
                    var u = d as UIElement;
                    if (u == null) continue;
                    _raised.Add(new KeyValuePair<UIElement, int>(u, Panel.GetZIndex(u)));
                    Panel.SetZIndex(u, 1000);
                }
                return;
            }
            foreach (var pair in _raised) Panel.SetZIndex(pair.Key, pair.Value);
            _raised.Clear();
        }

        // A MINIMUM CAN BE WRITTEN TOO SMALL, or not at all. A grid whose rows have minimums of their own is
        // then bigger than the room it was given, and its end is cut off. What sticks out is added to the
        // content's smallest size, so the bars reach it.
        private void SeeWhatSticksOut(Size room, double w, double h)
        {
            var window = TemplatedParent as Window;
            var c = window == null ? null : window.Content as FrameworkElement;
            if (_fit == null || c == null || !c.IsArrangeValid) return;
            double wide = c.ActualWidth + c.Margin.Left + c.Margin.Right, high = c.ActualHeight + c.Margin.Top + c.Margin.Bottom;
            bool more = false;
            if (!WindowFit.IsAutoW(window) && room.Width + _outW < _fit.FirstW - 1 && wide > w + 1 && wide > _overW + 1) { _overW = wide; more = true; }
            if (!WindowFit.IsAutoH(window) && room.Height + _outH < _fit.FirstH - 1 && high > h + 1 && high > _overH + 1) { _overH = high; more = true; }
            if (!more || _askedAgain) return;
            _askedAgain = true;
            Dispatcher.BeginInvoke(new Action(() => { _askedAgain = false; InvalidateMeasure(); }),
                                   System.Windows.Threading.DispatcherPriority.Loaded);
        }

        protected override void OnMouseWheel(System.Windows.Input.MouseWheelEventArgs e)
        {
            base.OnMouseWheel(e);
            if (e.Handled || !IsScrolling) return;
            bool sideways = _v.Visibility != Visibility.Visible
                            || (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
            var bar = sideways && _h.Visibility == Visibility.Visible ? _h : _v;
            bar.Value = Math.Max(0, Math.Min(bar.Maximum, bar.Value - e.Delta / 120.0 * 60));
            e.Handled = true;
        }

        // The Tab key must not walk into a box nobody can see.
        private void OnBringIntoView(object sender, RequestBringIntoViewEventArgs e)
        {
            if (!IsScrolling) return;
            var target = e.TargetObject as FrameworkElement;
            if (target == null || ReferenceEquals(target, this) || !IsAncestorOf(target)) return;
            if (_title != null && (ReferenceEquals(target, _title) || _title.IsAncestorOf(target))) return;
            try
            {
                Rect part = e.TargetRect.IsEmpty ? new Rect(target.RenderSize) : e.TargetRect;
                Rect r = target.TransformToAncestor(this).TransformBounds(part);
                Rect view = View;
                _h.Value = Math.Max(0, Math.Min(_h.Maximum, _h.Value + Step(r.Left, r.Right, view.Left, view.Right)));
                _v.Value = Math.Max(0, Math.Min(_v.Maximum, _v.Value + Step(r.Top, r.Bottom, view.Top, view.Bottom)));
            }
            catch (InvalidOperationException swallowed) { Log.Swallow(swallowed); }
        }

        // How far to scroll so that from..to is seen. Something bigger than the view is left alone while any
        // of it shows: a click in a big table must not make the window jump.
        internal static double Step(double from, double to, double viewFrom, double viewTo)
        {
            if (from >= viewFrom && to <= viewTo) return 0;
            if (to - from > viewTo - viewFrom) return from < viewTo && to > viewFrom ? 0 : from - viewFrom;
            return from < viewFrom ? from - viewFrom : to - viewTo;
        }
    }

    // "KEEP ON TOP" - the small up-arrow button at a window's top-left.
    //
    // Drawn and named the way Log4OM draws and names its own (a thin black up arrow in a small square,
    // tooltip "Keep on top"), so the operators who come from Log4OM know it on sight (his request,
    // 2026-12-01, from a Log4OM screenshot).
    //
    // ONE SWITCH, TWO PLACES. It is the same setting as the window's tick in Options > User Interface >
    // Always on top: a click writes that setting and asks the main window to apply it (ApplyAlwaysOnTop,
    // which already knows every window and its tick), and the button follows the setting when the tick
    // is changed in Options. The two can never disagree, and nothing here sets Topmost itself.
    //
    // Not focusable: a click must not pull the keyboard away from the callsign box or the CW keyer's
    // text. Lives in this file, not its own, so the project file did not have to change while VS was open.
    //
    // Usage: <local:KeepOnTopButton SettingName="TopmostChannels"/>, or new KeepOnTopButton { SettingName = ... }.
    // The look is KeepOnTopButtonStyle in Themes/Controls.xaml.
    public sealed class KeepOnTopButton : System.Windows.Controls.Primitives.ToggleButton
    {
        // The name of a bool in Properties.Settings (TopmostMainWindow, TopmostCluster, ...).
        public string SettingName { get; set; }

        public KeepOnTopButton()
        {
            SetResourceReference(StyleProperty, "KeepOnTopButtonStyle");

            // In a WindowChrome title bar Windows takes every press for the caption - the button must
            // claim its own, as the minimise and close buttons do.
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);

            Loaded += (s, e) =>
            {
                Properties.Settings.Default.PropertyChanged -= Settings_PropertyChanged;
                Properties.Settings.Default.PropertyChanged += Settings_PropertyChanged;
                Refresh();
            };
            Unloaded += (s, e) => Properties.Settings.Default.PropertyChanged -= Settings_PropertyChanged;
        }

        private bool ReadSetting()
        {
            if (string.IsNullOrEmpty(SettingName)) return false;
            try { return (bool)Properties.Settings.Default[SettingName]; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private void Refresh()
        {
            IsChecked = ReadSetting();
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e == null || string.IsNullOrEmpty(e.PropertyName) || e.PropertyName == SettingName) Refresh();
        }

        // The setting decides, not the button: flip the setting, and Refresh shows what it now says.
        protected override void OnToggle()
        {
            if (string.IsNullOrEmpty(SettingName)) return;
            try
            {
                Properties.Settings.Default[SettingName] = !ReadSetting();
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            Refresh();

            try
            {
                var main = Application.Current != null ? Application.Current.MainWindow as MainWindow : null;
                if (main != null) main.ApplyAlwaysOnTop();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
