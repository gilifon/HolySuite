using System;

namespace HolyLogger.Tests
{
    // THE CLOUD ON THE MAIN WINDOW: turning while sync works, the tick only when it is done.
    public static class SyncCloudTests
    {
        private static SyncWork.Look Look(bool signedIn = true, bool problem = false, bool reached = true,
                                          double seconds = 0, bool moved = false, bool more = false)
            => SyncWork.Decide(signedIn, problem, reached, TimeSpan.FromSeconds(seconds), moved, more);

        [Test] public static void The_tick_means_done_and_the_arrows_mean_working()
        {
            Check.True(Look() == SyncWork.Look.Done, "nothing going on: the tick");
            Check.True(Look(seconds: 1) == SyncWork.Look.Done, "the short look every minute is not shown");
            Check.True(Look(seconds: 10) == SyncWork.Look.Working, "a long read or send turns");
            Check.True(Look(more: true) == SyncWork.Look.Working, "half of a diary is here: not done");
            Check.True(Look(reached: false) == SyncWork.Look.Working, "after the start, before the first answer");
        }

        [Test] public static void No_sign_in_and_no_internet_are_never_shown_as_working()
        {
            Check.True(Look(signedIn: false, seconds: 10) == SyncWork.Look.NotSynced, "signed out: red");
            Check.True(Look(problem: true, seconds: 10) == SyncWork.Look.Problem, "no internet, still trying: orange");
            Check.True(Look(problem: true, seconds: 10, moved: true) == SyncWork.Look.Working, "it arrives again: turning");
        }

        [Test] public static void Work_is_seen_while_it_runs_and_the_rest_of_a_cut_read_is_not_forgotten()
        {
            using (SyncWork.Begin(true))
            {
                System.Threading.Thread.Sleep(30);
                Check.True(SyncWork.Running(out bool receiving, out _) > TimeSpan.Zero && receiving, "reading");
                SyncWork.MoreToCome = true;
            }
            Check.True(SyncWork.MoreToCome, "kept until the next read");
            SyncWork.Begin(true).Dispose();
            Check.False(SyncWork.MoreToCome, "the next read starts clean");
            System.Threading.Thread.Sleep(1700);
            Check.True(SyncWork.Running(out _, out _) == TimeSpan.Zero, "over");
        }
    }
}
