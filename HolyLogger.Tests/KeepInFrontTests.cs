using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // THE SETTINGS WINDOW STAYS IN FRONT (KeepInFront.cs), and the radio that has told nothing yet.
    public static class KeepInFrontTests
    {
        [Test] public static void The_settings_window_stays_over_a_window_that_opens_or_is_clicked()
        {
            Window main = Make(), settings = Make(), decoder = Make(), child = Make();
            try
            {
                KeepInFront.Attach(settings);   // first: there is no Application here whose windows it could go through
                main.Show(); settings.Show();

                decoder.Show(); Idle();
                Check.True(Over(settings, decoder), "over the decoder that opened by itself");

                foreach (var w in new[] { main, decoder })
                {
                    ToTop(w); Check.False(Over(settings, w), "covered");
                    SendMessage(H(w), 0x0006 /* WM_ACTIVATE */, new IntPtr(1), IntPtr.Zero); Idle();
                    Check.True(Over(settings, w), "over the window that was clicked");
                }

                main.Hide(); main.Show(); Idle();
                Check.True(Over(settings, main), "over a window shown again");

                decoder.Topmost = true; decoder.Hide(); decoder.Show(); Idle();
                Check.True(settings.Topmost && Over(settings, decoder), "over a window that is always on top");
                decoder.Topmost = false; decoder.Hide(); decoder.Show(); Idle();
                Check.False(settings.Topmost, "and back to an ordinary window");

                Window ask = Make(); bool over = false;
                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => { Idle(); over = Over(ask, settings); ask.Close(); }), DispatcherPriority.ApplicationIdle);
                ask.ShowDialog();
                Check.True(over, "a question is over the settings");

                child.Owner = settings; child.Show(); Idle();
                Check.True(Over(child, settings), "a window opened from the settings is over them");

                settings.Close(); ToTop(main); main.Hide(); main.Show(); Idle();   // closed: nothing left to do, no error
            }
            finally { foreach (var w in new[] { child, decoder, settings, main }) try { w.Close(); } catch { } }
        }

        [Test] public static void A_radio_that_told_nothing_yet_has_no_mode()
        {
            Check.True(MainWindow.RadioToldNothingYet(1, 0), "his log, 2027-01-02 13:30:25: mode unknown, frequency 0");
            Check.True(MainWindow.RadioToldNothingYet(0, 0), "nothing at all");
            Check.False(MainWindow.RadioToldNothingYet(1, 7017870), "a radio whose file does not read the mode");
            Check.False(MainWindow.RadioToldNothingYet(0x01000000, 0), "CW, no frequency yet");
        }

        static Window Make() => new Window { Left = -5000, Top = -5000, Width = 200, Height = 100, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        static IntPtr H(Window w) => new WindowInteropHelper(w).Handle;
        static void ToTop(Window w) => SetWindowPos(H(w), IntPtr.Zero, 0, 0, 0, 0, 0x13);
        static void Idle() => Dispatcher.CurrentDispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle);
        static bool Over(Window a, Window b)
        {
            for (IntPtr h = GetWindow(H(a), 2 /* the next one below */); h != IntPtr.Zero; h = GetWindow(h, 2)) if (h == H(b)) return true;
            return false;
        }

        [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    }
}
