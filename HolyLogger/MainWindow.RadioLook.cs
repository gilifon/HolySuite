using System;
using System.Diagnostics;

namespace HolyLogger
{
    // ONE LOOK AT THE RADIO SERVES THE WHOLE PASS (2026-12-26). Every "is it on? which mode?" is a call into OmniRig, another
    // program, and the window waits for the answer. The clock's tick asked the same two things about fifteen times each
    // second, and the refresh every five seconds many more. Inside OneRadioLook the first answer is kept.
    //
    // Outside it nothing is kept: a change of mode is read back at once, as always.
    public partial class MainWindow
    {
        // A pass that waits in the middle - a message box, a window being built - asks again after this.
        const long RadioLookMs = 300;

        sealed class RadioLook
        {
            public OmniRig.RigX Rig;
            public long At;
            public OmniRig.RigStatusX? Status;
            public OmniRig.RigParamX? Mode;
            public long? RxHz;
        }

        RadioLook _look;                // null = nothing is kept now
        static readonly Stopwatch _lookClock = Stopwatch.StartNew();

        void OneRadioLook(Action pass)
        {
            RadioLook outer = _look;
            _look = new RadioLook { Rig = Rig, At = _lookClock.ElapsedMilliseconds };
            try { pass(); }
            finally { _look = outer; }
        }

        // Null when nothing may be kept: no pass is running, or another thread asks.
        RadioLook LookNow()
        {
            RadioLook look = _look;
            if (look == null || !Dispatcher.CheckAccess()) return null;
            if (!ReferenceEquals(look.Rig, Rig) || _lookClock.ElapsedMilliseconds - look.At > RadioLookMs)
            {
                look.Rig = Rig; look.At = _lookClock.ElapsedMilliseconds;
                look.Status = null; look.Mode = null; look.RxHz = null;
            }
            return look;
        }

        OmniRig.RigStatusX RigStatusNow()
        {
            RadioLook look = LookNow();
            if (look == null) return Rig.Status;
            if (!look.Status.HasValue) look.Status = Rig.Status;
            return look.Status.Value;
        }

        OmniRig.RigParamX RigModeNow()
        {
            RadioLook look = LookNow();
            if (look == null) return Rig.Mode;
            if (!look.Mode.HasValue) look.Mode = Rig.Mode;
            return look.Mode.Value;
        }

        long RigRxHzNow()
        {
            RadioLook look = LookNow();
            if (look == null) return Rig.RxHz();
            if (!look.RxHz.HasValue) look.RxHz = Rig.RxHz();
            return look.RxHz.Value;
        }

        // THE RADIO'S NAME, for the S meter, which asked for it five times at each reading. Read again every two seconds,
        // and at once when OmniRig says that the radio changed (ForgetWriteableParams).
        OmniRig.RigX _typeOfRig;
        volatile string _typeRead;
        long _typeAt;

        string RigTypeSoon()
        {
            OmniRig.RigX rig = Rig;
            string known = _typeRead;
            if (known != null && ReferenceEquals(rig, _typeOfRig) && _lookClock.ElapsedMilliseconds - _typeAt < 2000) return known;
            string type = rig.RigType;
            _typeOfRig = rig;
            _typeAt = _lookClock.ElapsedMilliseconds;
            _typeRead = string.IsNullOrEmpty(type) ? null : type;
            return type;
        }
    }
}
