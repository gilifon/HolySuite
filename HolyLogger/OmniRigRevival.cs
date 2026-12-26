using System;
using System.Runtime.InteropServices;

namespace HolyLogger
{
    /// <summary>
    /// OMNIRIG STOPPED WHILE WE USED IT (2026-12-27): when to start it again, and when to give up. Only the plan is
    /// here, so it can be tested; the work is in MainWindow.OmniRigWatch.cs.
    /// </summary>
    internal sealed class OmniRigRevival
    {
        // The wait before each try. After the last one the operator is told, once.
        static readonly int[] WaitMs = { 0, 5000, 15000, 30000, 60000 };
        // Up this long, a stop is a new one. Sooner, it is the same trouble and the tries go on being counted.
        const int SteadyMs = 120000;

        int _tries;
        long _due = -1;
        long _upAt;

        /// <summary>It stopped, and it is not back yet.</summary>
        public bool Down { get; private set; }
        public bool GaveUp { get; private set; }
        public bool LastTry { get { return _tries >= WaitMs.Length; } }

        public void Stopped(long now)
        {
            if (now - _upAt >= SteadyMs) _tries = 0;
            Down = true;
            Plan(now);
        }

        public void Failed(long now) { Plan(now); }

        public void CameUp(long now) { _upAt = now; _due = -1; Down = GaveUp = false; }

        /// <summary>CAT was switched off, or another program is used for the radio.</summary>
        public void Forget() { _tries = 0; _due = -1; Down = GaveUp = false; }

        /// <summary>True: try now. Then CameUp or Failed is to be called.</summary>
        public bool TimeToTry(long now)
        {
            if (_due < 0 || now < _due) return false;
            _due = -1;
            _tries++;
            return true;
        }

        void Plan(long now)
        {
            GaveUp = LastTry;
            _due = GaveUp ? -1 : now + WaitMs[_tries];
        }

        /// <summary>The program at the other end is gone, and this connection will never answer again. A busy OmniRig
        /// (call rejected, try later) is not that.</summary>
        internal static bool IsGone(Exception e)
        {
            if (e is InvalidComObjectException) return true;
            if (!(e is COMException)) return false;
            switch (unchecked((uint)e.HResult))
            {
                case 0x800706BA:    // the RPC server is unavailable
                case 0x800706BE:    // the remote procedure call failed
                case 0x800706BF:    // ... and did not execute
                case 0x80010007:    // the server died
                case 0x80010012:    // the server died, the call did not execute
                case 0x80010108:    // the object has disconnected from its clients
                case 0x800401FD:    // object is not connected to server
                    return true;
                default:
                    return false;
            }
        }
    }
}
