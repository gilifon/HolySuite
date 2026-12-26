using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // Things that grew as long as the program ran (2026-12-26).
    public static class LeakTests
    {
        [Test] public static void Sent_CW_does_not_pile_up_while_no_decoder_listens()
        {
            double now = CwDecodeWindow.TxClockMs;
            for (int i = 0; i < 5000; i++) CwDecodeWindow.TxLetter("E", now - 200000);
            CwDecodeWindow.TxLetter("T", now);
            Check.True(CwDecodeWindow.SentWaiting <= 2, "the old ones are gone: " + CwDecodeWindow.SentWaiting);
            CwDecodeWindow.TxLetter("K", now + 30000);
            CwDecodeWindow.CatCwStopped();
            Check.Equal(1, CwDecodeWindow.SentWaiting, "a text stopped by Esc was not sent");
        }

        [Test] public static void The_cluster_log_does_not_grow_for_ever()
        {
            string dir = Path.Combine(Path.GetTempPath(), "HolyLeak-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string log = Path.Combine(dir, "cluster_connection.log");
            for (int i = 0; i < 500; i++) MainWindow.AppendWithLimit(log, "line " + i + "\r\n", 1000);
            Check.True(new FileInfo(log).Length < 1100, "the log stays small");
            Check.True(File.ReadAllText(log).Contains("line 499"), "the newest line is in it");
            Check.Equal(2, Directory.GetFiles(dir).Length, "it and the one before it");
            foreach (string f in Directory.GetFiles(dir)) File.Delete(f);
            Directory.Delete(dir);
        }

        // The window is closed while its timer blinks: it must leave the memory.
        [Test] public static void A_closed_timer_window_leaves_the_memory()
        {
            Exception fault = null; bool alive = true;
            var t = new Thread(() =>
            {
                try
                {
                    WeakReference w = OpenAndClose();
                    for (int i = 0; i < 20 && w.IsAlive; i++)
                    {
                        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                        Thread.Sleep(50);
                    }
                    alive = w.IsAlive;
                }
                catch (Exception ex) { fault = ex; }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start(); t.Join();
            if (fault != null) throw new CheckFailed(fault.ToString());
            Check.False(alive, "gone after it was closed");
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference OpenAndClose()
        {
            var w = new TimerWindow("4X0TEST");
            typeof(TimerWindow).GetMethod("CountDownFinished", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w, null);
            typeof(TimerWindow).GetMethod("TimerWindow_Closed", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(w, new object[] { null, EventArgs.Empty });
            return new WeakReference(w);
        }
    }
}
