using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace HolyLogger
{
    /// <summary>
    /// THE SETTINGS WINDOW STAYS IN FRONT UNTIL HE CLOSES IT (his request, 2027-01-02). In it he chose Omni-Rig; the CW
    /// decoder was opened by the program at that moment, and it and the main window covered the settings.
    ///
    /// IN FRONT OF HOLYLOGGER'S OWN WINDOWS, not of other programs: each time one of ours comes forward - opened,
    /// shown again or clicked - this window is put over it, without taking the keyboard.
    /// Not owned by the main window instead: that would not keep it over the decoder (owned too, so they are equals),
    /// and an owned window loses its minimise button (App.MayMinimise).
    ///
    /// NEVER OVER A QUESTION: while a dialog is open nothing is moved. Nor over the guided tour and the setup
    /// wizard, which lead him through this same window.
    /// </summary>
    internal static class KeepInFront
    {
        private static Window _front;
        private static bool _hooked;

        internal static void Attach(Window front)
        {
            _front = front;
            front.Closed += (s, e) => { if (_front == front) _front = null; };
            if (!_hooked)
            {
                _hooked = true;
                // Its first size is how a new window is noticed. Not Loaded: WPF does not raise that one for a window
                // in which nobody listens to it.
                EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent,
                    new SizeChangedEventHandler((s, e) => { if (Watch(s as Window)) CameForward(s, e); }));
                // A question over a settings window that is always on top (see Raise) must not open behind it.
                ComponentDispatcher.EnterThreadModal += (s, e) =>
                {
                    try
                    {
                        if (_front == null || !_front.Topmost) return;
                        IntPtr question = GetActiveWindow();
                        _front.Topmost = false;     // Windows puts it over all ordinary windows, the question too
                        if (question != IntPtr.Zero && question != new WindowInteropHelper(_front).Handle) ToTop(question);
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
            }
            if (Application.Current != null)
                foreach (Window w in Application.Current.Windows) Watch(w);
        }

        private static readonly DependencyProperty WatchedProperty =
            DependencyProperty.RegisterAttached("Watched", typeof(bool), typeof(KeepInFront), new PropertyMetadata(false));

        // True when this window was not known yet.
        private static bool Watch(Window w)
        {
            if (w == null || (bool)w.GetValue(WatchedProperty)) return false;
            w.SetValue(WatchedProperty, true);
            w.Activated += CameForward;
            w.IsVisibleChanged += VisibleChanged;    // the map is hidden and shown again, not built again
            return true;
        }

        private static void VisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if ((bool)e.NewValue) CameForward(sender, EventArgs.Empty);
        }

        /// <summary>An "always on top" was ticked or unticked for w, perhaps in this very window.</summary>
        internal static void TopmostChanged(Window w) => CameForward(w, EventArgs.Empty);

        private static void CameForward(object sender, EventArgs e)
        {
            var w = sender as Window;
            if (w == null || _front == null) return;
            // NOT AT ONCE: a dialog is only known as one when its Show has finished, and a question must never end up
            // behind this window. A moment later Windows has also finished bringing w forward. Before the next drawing.
            w.Dispatcher.BeginInvoke(new Action(() => Raise(w)), DispatcherPriority.Normal);
        }

        private static void Raise(Window over)
        {
            try
            {
                Window front = _front;
                if (front == null || !front.IsVisible || front.WindowState == WindowState.Minimized) return;
                if (over == front || !over.IsVisible || over is SetupWizardWindow || over is CwSendMonitorWindow) return;
                if (ComponentDispatcher.IsThreadModal || WizardSpotlight.Running) return;
                for (Window o = over.Owner; o != null; o = o.Owner) if (o == front) return;   // opened from it

                // A window he keeps always on top is over every ordinary one, so this one joins it there - and comes
                // back down when no such window is left.
                bool pinned = over.Topmost;
                if (Application.Current != null) foreach (Window w in Application.Current.Windows)
                    if (w != front && w.Topmost && w.IsVisible && !(w is CwSendMonitorWindow)) pinned = true;
                if (front.Topmost != pinned) front.Topmost = pinned;

                IntPtr hwnd = new WindowInteropHelper(front).Handle;
                if (hwnd != IntPtr.Zero) ToTop(hwnd);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private static void ToTop(IntPtr hwnd)
            => SetWindowPos(hwnd, IntPtr.Zero /* HWND_TOP */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);   // no size, no move, no activate

        [DllImport("user32.dll")]
        private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }
}
