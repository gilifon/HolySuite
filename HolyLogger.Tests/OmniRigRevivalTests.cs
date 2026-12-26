using System;
using System.Runtime.InteropServices;

namespace HolyLogger.Tests
{
    // OmniRig stops while HolyLogger runs: it is started again, a few times, and then the operator is told (2026-12-27).
    public static class OmniRigRevivalTests
    {
        [Test] public static void Only_a_dead_OmniRig_is_let_go()
        {
            foreach (uint gone in new[] { 0x800706BA, 0x800706BE, 0x80010108, 0x80010007 })
                Check.True(OmniRigRevival.IsGone(new COMException("x", unchecked((int)gone))), gone.ToString("X"));
            foreach (uint busy in new[] { 0x80010001, 0x8001010A, 0x80004005 })
                Check.False(OmniRigRevival.IsGone(new COMException("x", unchecked((int)busy))), gone(busy));
            Check.False(OmniRigRevival.IsGone(new InvalidOperationException()), "another fault");
        }

        static string gone(uint n) { return "busy " + n.ToString("X"); }

        // Runs the clock second by second until it is given up; returns the number of tries.
        static int Tries(OmniRigRevival r, ref long now, Func<int, bool> works)
        {
            int tries = 0;
            for (int s = 0; s < 1000 && !r.GaveUp; s++, now += 1000)
            {
                if (!r.TimeToTry(now)) continue;
                tries++;
                Check.Equal(tries == 5, r.LastTry, "the last try is known, try " + tries);
                if (works(tries)) { r.CameUp(now); return tries; }
                r.Failed(now);
            }
            return tries;
        }

        [Test] public static void Started_again_at_once_and_five_times_at_most()
        {
            var r = new OmniRigRevival();
            long now = 500000;
            Check.False(r.TimeToTry(now), "nothing to do while it runs");
            r.Stopped(now);
            Check.True(r.Down, "down");
            Check.Equal(1, Tries(r, ref now, n => true), "back at the first try");
            Check.False(r.Down, "it is back");

            now += 600000;
            r.Stopped(now);
            Check.Equal(5, Tries(r, ref now, n => false), "then it is given up");
            now += 3600000;
            Check.False(r.TimeToTry(now), "and not tried for ever");
        }

        [Test] public static void One_that_stops_again_and_again_is_given_up()
        {
            var r = new OmniRigRevival();
            long now = 500000;
            int starts = 0;
            for (; starts < 50; now += 10000)       // comes up, and stops ten seconds later
            {
                r.Stopped(now);
                if (r.GaveUp) break;
                while (!r.TimeToTry(now)) now += 1000;
                starts++;
                r.CameUp(now);
            }
            Check.Equal(5, starts, "starts");
            r.CameUp(now);                          // he started it himself, and it runs well
            now += 200000;
            r.Stopped(now);
            Check.True(r.TimeToTry(now), "a new stop is tried from the beginning");
        }

        [Test] public static void Receive_is_said_another_way_when_OmniRig_is_gone()
        {
            var g = new TransmitGuard();
            var said = new System.Threading.ManualResetEvent(false);
            g.Key("voice", () => { throw new COMException(); }, () => { throw new COMException(); }, () => said.Set());
            g.ConnectionGone();
            Check.True(said.WaitOne(5000), "said without the dead connection");
            Check.False(g.Pending, "nothing is left to do");
            g.ConnectionGone();                     // nothing keyed: nothing happens
        }
    }
}
