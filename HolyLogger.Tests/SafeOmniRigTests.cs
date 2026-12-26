using System;

using System.Runtime.InteropServices;

namespace HolyLogger.Tests
{
    // OmniRig closed while HolyLogger asks the radio: no question may throw, every order must (2026-12-27).
    public static class SafeOmniRigTests
    {
        const int Gone = unchecked((int)0x800706BA), Busy = unchecked((int)0x80010001);

        sealed class FakeRig : OmniRig.RigX
        {
            public int Fault, Asked;
            T Get<T>(T v) { Asked++; if (Fault != 0) throw new COMException("fault", Fault); return v; }
            void Set() { Get(0); }
            static readonly OmniRig.RigParamX P = (OmniRig.RigParamX)0x02000000;
            public string RigType { get { return Get("IC-7610"); } }
            public int ReadableParams { get { return Get(5); } }
            public int WriteableParams { get { return Get(6); } }
            public bool IsParamReadable(OmniRig.RigParamX p) { return Get(true); }
            public bool IsParamWriteable(OmniRig.RigParamX p) { return Get(true); }
            public OmniRig.RigStatusX Status { get { return Get(OmniRig.RigStatusX.ST_ONLINE); } }
            public string StatusStr { get { return Get("On-line"); } }
            public int Freq { get { return Get(7032000); } set { Set(); } }
            public int FreqA { get { return Get(7032000); } set { Set(); } }
            public int FreqB { get { return Get(7042000); } set { Set(); } }
            public int RitOffset { get { return Get(1); } set { Set(); } }
            public int Pitch { get { return Get(600); } set { Set(); } }
            public OmniRig.RigParamX Vfo { get { return Get(P); } set { Set(); } }
            public OmniRig.RigParamX Split { get { return Get(P); } set { Set(); } }
            public OmniRig.RigParamX Rit { get { return Get(P); } set { Set(); } }
            public OmniRig.RigParamX Xit { get { return Get(P); } set { Set(); } }
            public OmniRig.RigParamX Tx { get { return Get(P); } set { Set(); } }
            public OmniRig.RigParamX Mode { get { return Get(P); } set { Set(); } }
            public void ClearRit() { Set(); }
            public void SetSimplexMode(int f) { Set(); }
            public void SetSplitMode(int r, int t) { Set(); }
            public int FrequencyOfTone(int t) { return Get(t); }
            public void SendCustomCommand(object c, int l, object e) { Set(); }
            public int GetRxFrequency() { return Get(7032000); }
            public int GetTxFrequency() { return Get(7042000); }
            public OmniRig.PortBits PortBits { get { return Get<OmniRig.PortBits>(null); } }
        }

        static readonly Action<OmniRig.RigX>[] Orders =
        {
            r => r.Freq = 1, r => r.FreqA = 1, r => r.FreqB = 1, r => r.RitOffset = 1, r => r.Pitch = 1,
            r => r.Vfo = 0, r => r.Split = 0, r => r.Rit = 0, r => r.Xit = 0, r => r.Tx = 0, r => r.Mode = 0,
            r => r.ClearRit(), r => r.SetSimplexMode(1), r => r.SetSplitMode(1, 2), r => r.SendCustomCommand(new byte[1], 0, ""),
        };

        static readonly Func<OmniRig.RigX, object>[] Questions =
        {
            r => r.Status, r => r.RigType, r => r.ReadableParams, r => r.WriteableParams, r => r.IsParamReadable(0), r => r.IsParamWriteable(0),
            r => r.StatusStr, r => r.Freq, r => r.FreqA, r => r.FreqB, r => r.RitOffset, r => r.Pitch, r => r.Vfo, r => r.Split, r => r.Rit,
            r => r.Xit, r => r.Tx, r => r.Mode, r => r.FrequencyOfTone(1), r => r.GetRxFrequency(), r => r.GetTxFrequency(), r => r.PortBits,
        };

        static bool Throws(Action a) { try { a(); return false; } catch (COMException) { return true; } }

        [Test] public static void While_OmniRig_runs_every_answer_is_the_radios_own()
        {
            var raw = new FakeRig();
            var safe = SafeOmniRig.Around(raw, null);
            for (int i = 0; i < Questions.Length; i++) Check.Equal(Questions[i](raw), Questions[i](safe), "question " + i);
            foreach (var order in Orders) { int before = raw.Asked; order(safe); Check.Equal(before + 1, raw.Asked, "the order arrives"); }
        }

        [Test] public static void No_question_to_a_closed_OmniRig_throws()
        {
            for (int i = 0; i < Questions.Length; i++)
            {
                var raw = new FakeRig { Fault = Gone };
                var safe = SafeOmniRig.Around(raw, null);
                int n = i;
                Check.False(Throws(() => Questions[n](safe)), "question " + i);
                Check.True(safe.Status != OmniRig.RigStatusX.ST_ONLINE, "not there");
                Check.Equal(1, raw.Asked, "asked once only");
            }
        }

        [Test] public static void An_order_to_a_closed_OmniRig_is_an_error_still()
        {
            var safe = SafeOmniRig.Around(new FakeRig { Fault = Gone }, null);
            for (int i = 0; i < Orders.Length; i++) { int n = i; Check.True(Throws(() => Orders[n](safe)), "order " + i); }
        }

        [Test] public static void A_busy_OmniRig_is_not_gone()
        {
            var raw = new FakeRig { Fault = Busy };
            var safe = SafeOmniRig.Around(raw, null);
            Check.True(Throws(() => { var s = safe.Status; }), "busy is said as before");
            raw.Fault = 0;
            Check.Equal(OmniRig.RigStatusX.ST_ONLINE, safe.Status, "and it is there again");
        }

        [Test] public static void The_same_radio_stays_the_same_object()
        {
            var raw = new FakeRig();
            var safe = SafeOmniRig.Around(raw, null);
            Check.True(ReferenceEquals(safe, SafeOmniRig.Around(raw, safe)), "same radio");
            Check.False(ReferenceEquals(safe, SafeOmniRig.Around(new FakeRig(), safe)), "another radio");
            Check.True(ReferenceEquals(raw, SafeOmniRig.Raw(safe)), "its own object");
            Check.True(SafeOmniRig.Raw(null) == null && SafeOmniRig.Around(null, safe) == null, "none");
        }
    }
}
