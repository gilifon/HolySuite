using System;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // The new-version question waits for the window in front of it and then comes, once. It used to give
    // up for an hour, and the LoTW/eQSL notice opens at every start (2026-12-20).
    public static class AfterDialogsTests
    {
        private static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var end = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            end.Tick += (s, e) => { end.Stop(); frame.Continue = false; };
            end.Start();
            Dispatcher.PushFrame(frame);
        }

        [Test] public static void It_waits_while_a_dialog_is_open_and_then_runs_once()
        {
            bool open = true;
            int runs = 0;
            var after = new AfterDialogs(() => open, () => runs++, TimeSpan.FromMilliseconds(20));
            after.Wait();
            after.Wait();
            Pump(300);
            Check.Equal(0, runs, "nothing while the dialog is open");
            Check.True(after.Waiting, "still waiting");

            open = false;
            Pump(300);
            Check.Equal(1, runs, "once, after it closed");
            Check.False(after.Waiting, "done waiting");

            open = true;
            after.Wait();
            open = false;
            Pump(300);
            Check.Equal(2, runs, "a later wait works too");
        }

        [Test] public static void Cancelled_it_does_not_run()
        {
            int runs = 0;
            var after = new AfterDialogs(() => false, () => runs++, TimeSpan.FromMilliseconds(20));
            after.Wait();
            after.Cancel();
            Pump(200);
            Check.Equal(0, runs, "he asked from the menu instead");
        }
    }
}
