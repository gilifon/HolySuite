using System;
using System.Diagnostics;
using System.Threading;

namespace HolyLogger
{
    /// <summary>
    /// A TRANSMITTER LEFT ON IS THE WORST THIS PROGRAM CAN DO (2026-12-26). "Back to receive" used to be said
    /// once, to whatever radio was selected at that moment, and forgotten: with CAT gone for that second, the
    /// radio changed, the window frozen or the program crashing, the radio stayed on transmit.
    ///
    /// This remembers the radio that was really switched to transmit, and says "receive" to it until it was
    /// said while the radio was there, and the radio was still there a moment later.
    ///
    /// IT DOES NOT ASK THE RADIO WHETHER IT STILL TRANSMITS: after a message the operator often answers with his own
    /// microphone at once, and that must not be cut off.
    ///
    /// The window's work is in MainWindow.TransmitGuard.cs. Nothing here knows OmniRig, so it can be tested.
    /// </summary>
    internal sealed class TransmitGuard
    {
        sealed class Keyed
        {
            public string Owner;
            public Func<bool> Online;       // is the radio there? may throw
            public Action Receive;          // on the window's thread
            public Action Emergency;        // needs neither the window nor its thread
            public bool Released;           // the message is over
            public volatile bool Said;      // Receive came back
            public bool SaidOnline;         // ... and the radio was there
            public long SaidAt;
            public int Dead;                // times in a row that Online threw
            public int EmergencyDone;
            public int Tries;
        }

        // How often Online may throw before the radio's own program is taken to be gone.
        const int DeadAfter = 3;
        // A radio that is there and takes no "receive" at all is not asked for ever.
        const int MostTries = 30;

        readonly object _gate = new object();
        readonly Stopwatch _clock = Stopwatch.StartNew();
        Keyed _now;
        Timer _late;

        // The one the crash handlers ask (App.xaml.cs).
        static volatile TransmitGuard _current;
        public TransmitGuard() { _current = this; }

        /// <summary>Something was switched to transmit, or "receive" has not surely arrived yet.</summary>
        public bool Pending { get { lock (_gate) return _now != null; } }

        /// <summary>The message is over and "receive" has not surely arrived yet: Check is to be called.</summary>
        public bool Waiting { get { lock (_gate) return _now != null && _now.Released; } }

        /// <summary>This owner's transmission now, for MustEndWithin. Null: none.</summary>
        public object KeyOf(string owner) { lock (_gate) return _now != null && _now.Owner == owner ? _now : null; }

        /// <summary>Call BEFORE the radio is told to transmit: from here on it is brought back whatever happens.</summary>
        public void Key(string owner, Func<bool> online, Action receive, Action emergency)
        {
            lock (_gate)
            {
                StopLate();
                _now = new Keyed { Owner = owner, Online = online, Receive = receive, Emergency = emergency };
            }
        }

        /// <summary>The message is over. Does nothing when it was not this owner who switched to transmit.</summary>
        public void Release(string owner)
        {
            Keyed k;
            lock (_gate)
            {
                k = _now;
                if (k == null || k.Owner != owner || k.Released) return;
                k.Released = true;
            }
            Say(k);
            lock (_gate) StopLate();
        }

        /// <summary>Every second while Waiting.</summary>
        public void Check()
        {
            Keyed k;
            lock (_gate) k = _now;
            if (k == null || !k.Released) return;

            bool there = false;
            try { there = k.Online(); k.Dead = 0; }
            catch (Exception swallowed) { Log.Swallow(swallowed); k.Dead++; }

            if (there && k.SaidOnline) { Done(k); return; }
            if (there) { Log.Warn("TRANSMIT GUARD: the radio is back - receive is said again"); Say(k); return; }
            k.SaidOnline = false;
            if (k.Dead < DeadAfter) return;
            // The radio's program is gone and this connection to it will not come back.
            Log.Warn("TRANSMIT GUARD: the radio's program does not answer - receive is said another way");
            RunEmergency(k, 0);
            Done(k);
        }

        /// <summary>
        /// The sound has ended, and the window is to switch back to receive now. If it has not done so in this
        /// time - it hangs - the radio is brought back without it. From any thread.
        /// </summary>
        public void MustEndWithin(object key, int ms)
        {
            lock (_gate)
            {
                // Only the transmission it was made for: a message stopped by hand ends a moment later, and the
                // next one may be on the air by then.
                Keyed k = _now;
                if (k == null || k != key || k.Said) return;
                StopLate();
                _late = new Timer(o =>
                {
                    lock (_gate) if (_now != k || k.Said) return;
                    Log.Warn("TRANSMIT GUARD: the window did not switch back to receive in " + ms + " ms - done without it");
                    RunEmergency(k, 0);
                }, null, ms, Timeout.Infinite);
            }
        }

        /// <summary>
        /// The connection to the radio is about to be let go. Says receive if that was not done, and gives it
        /// time to leave for the radio. Waits only when something was being sent a moment ago.
        /// </summary>
        public void Finish(int ms)
        {
            Keyed k;
            lock (_gate) { k = _now; if (k == null) return; k.Released = true; StopLate(); }
            if (!k.Said || !k.SaidOnline) Say(k);
            long left = ms - (_clock.ElapsedMilliseconds - k.SaidAt);
            if (left > 0) Thread.Sleep((int)Math.Min(left, ms));
            Done(k);
        }

        /// <summary>The program the radio was reached through is gone. If the radio was switched to transmit, receive is
        /// said at once by the other way.</summary>
        public void ConnectionGone()
        {
            Keyed k;
            lock (_gate) { k = _now; if (k == null) return; k.Released = true; StopLate(); }
            Log.Warn("TRANSMIT GUARD: the radio's program is gone - receive is said another way");
            RunEmergency(k, 0);
            Done(k);
        }

        /// <summary>The program is crashing: whatever was switched to transmit goes back to receive, in at most this time.</summary>
        public static void ProgramIsCrashing(int ms)
        {
            try
            {
                TransmitGuard g = _current;
                Keyed k;
                if (g == null) return;
                lock (g._gate) k = g._now;
                if (k == null) return;
                Log.Warn("TRANSMIT GUARD: the program is crashing - back to receive");
                RunEmergency(k, ms);
            }
            catch { }       // nothing may stand in the way of the crash being written down
        }

        void Say(Keyed k)
        {
            bool there = false;
            try { there = k.Online(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            // Said even when the radio does not seem to be there: it costs nothing, and it may hear it.
            try { k.Receive(); k.SaidOnline = there; }
            catch (NotSupportedException) { k.SaidOnline = true; }   // it cannot transmit by CAT at all, so it does not
            catch (Exception swallowed) { Log.Swallow(swallowed); k.SaidOnline = false; }
            k.SaidAt = _clock.ElapsedMilliseconds;
            k.Said = true;
            if (k.SaidOnline) return;
            if (there && ++k.Tries >= MostTries) { Log.Warn("TRANSMIT GUARD: the radio does not take receive - given up"); Done(k); return; }
            Log.Warn("TRANSMIT GUARD: receive was said, but the radio was not there - it will be said again");
        }

        void Done(Keyed k) { lock (_gate) if (_now == k) { _now = null; StopLate(); } }

        // Inside the lock.
        void StopLate() { if (_late != null) { _late.Dispose(); _late = null; } }

        // On a thread of its own: the window may hang, and the way to the radio may hang too.
        static void RunEmergency(Keyed k, int waitMs)
        {
            if (k.Emergency == null || Interlocked.Exchange(ref k.EmergencyDone, 1) == 1) return;
            var t = new Thread(() =>
            {
                try { k.Emergency(); Log.Warn("TRANSMIT GUARD: receive was said without the window"); }
                catch (Exception ex) { Log.Warn("TRANSMIT GUARD: receive could not be said: " + ex.Message); }
            }) { IsBackground = true, Name = "Back to receive" };
            t.Start();
            if (waitMs > 0) t.Join(waitMs);
        }
    }
}
