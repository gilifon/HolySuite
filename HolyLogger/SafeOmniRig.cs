using System;
using System.Runtime.InteropServices;

namespace HolyLogger
{
    /// <summary>
    /// THE RADIO AS OMNIRIG GIVES IT, SAFE TO ASK WHEN OMNIRIG IS GONE (his complaint, 2026-12-27: every time OmniRig was
    /// closed HolyLogger stopped). Every question to a closed OmniRig is an error, about a hundred places ask, and
    /// many of them do not expect one. So a question to an OmniRig that is gone is answered here, "the radio is not
    /// there" - which every place knows already, from a radio that is switched off. After the first such error the dead
    /// connection is not asked again. MainWindow.OmniRigWatch.cs makes a new one.
    /// An ORDER to a dead OmniRig still throws: who sent it must know that it did not arrive. So does every other error.
    /// </summary>
    internal sealed class SafeOmniRig : OmniRig.RigX
    {
        const int Unknown = 1;      // OmniRig's own "not known"
        readonly OmniRig.RigX _raw;
        volatile bool _gone;

        SafeOmniRig(OmniRig.RigX raw) { _raw = raw; }

        /// <summary>The same object as before when it is the same radio: many places compare them.</summary>
        internal static OmniRig.RigX Around(OmniRig.RigX raw, OmniRig.RigX before)
        {
            if (raw == null || raw is HamlibRig || raw is SafeOmniRig) return raw;
            var old = before as SafeOmniRig;
            return old != null && ReferenceEquals(old._raw, raw) ? old : new SafeOmniRig(raw);
        }

        /// <summary>OmniRig's own object: to let go of it, and for the transmit guard, which wants the error.</summary>
        internal static OmniRig.RigX Raw(OmniRig.RigX rig)
        {
            var safe = rig as SafeOmniRig;
            return safe != null ? safe._raw : rig;
        }

        T Ask<T>(Func<T> question, T whenGone)
        {
            if (_gone) return whenGone;
            try { return question(); }
            catch (Exception ex)
            {
                if (!OmniRigRevival.IsGone(ex)) throw;
                _gone = true;
                Log.Warn("OMNIRIG does not answer any more: " + ex.Message.Trim() + " - the radio counts as not there");
                return whenGone;
            }
        }

        static readonly OmniRig.RigParamX NotKnown = (OmniRig.RigParamX)Unknown;

        public string RigType { get { return Ask(() => _raw.RigType, ""); } }
        public int ReadableParams { get { return Ask(() => _raw.ReadableParams, 0); } }
        public int WriteableParams { get { return Ask(() => _raw.WriteableParams, 0); } }
        public bool IsParamReadable(OmniRig.RigParamX p) { return Ask(() => _raw.IsParamReadable(p), false); }
        public bool IsParamWriteable(OmniRig.RigParamX p) { return Ask(() => _raw.IsParamWriteable(p), false); }
        public OmniRig.RigStatusX Status { get { return Ask(() => _raw.Status, OmniRig.RigStatusX.ST_NOTRESPONDING); } }
        public string StatusStr { get { return Ask(() => _raw.StatusStr, "OmniRig is not running"); } }
        public int GetRxFrequency() { return Ask(() => _raw.GetRxFrequency(), 0); }
        public int GetTxFrequency() { return Ask(() => _raw.GetTxFrequency(), 0); }
        public int FrequencyOfTone(int tone) { return Ask(() => _raw.FrequencyOfTone(tone), 0); }
        public OmniRig.PortBits PortBits { get { return Ask(() => _raw.PortBits, null); } }

        public int Freq { get { return Ask(() => _raw.Freq, 0); } set { _raw.Freq = value; } }
        public int FreqA { get { return Ask(() => _raw.FreqA, 0); } set { _raw.FreqA = value; } }
        public int FreqB { get { return Ask(() => _raw.FreqB, 0); } set { _raw.FreqB = value; } }
        public int RitOffset { get { return Ask(() => _raw.RitOffset, 0); } set { _raw.RitOffset = value; } }
        public int Pitch { get { return Ask(() => _raw.Pitch, 0); } set { _raw.Pitch = value; } }
        public OmniRig.RigParamX Vfo { get { return Ask(() => _raw.Vfo, NotKnown); } set { _raw.Vfo = value; } }
        public OmniRig.RigParamX Split { get { return Ask(() => _raw.Split, NotKnown); } set { _raw.Split = value; } }
        public OmniRig.RigParamX Rit { get { return Ask(() => _raw.Rit, NotKnown); } set { _raw.Rit = value; } }
        public OmniRig.RigParamX Xit { get { return Ask(() => _raw.Xit, NotKnown); } set { _raw.Xit = value; } }
        public OmniRig.RigParamX Tx { get { return Ask(() => _raw.Tx, NotKnown); } set { _raw.Tx = value; } }
        public OmniRig.RigParamX Mode { get { return Ask(() => _raw.Mode, NotKnown); } set { _raw.Mode = value; } }

        public void ClearRit() { _raw.ClearRit(); }
        public void SetSimplexMode(int freq) { _raw.SetSimplexMode(freq); }
        public void SetSplitMode(int rx, int tx) { _raw.SetSplitMode(rx, tx); }
        public void SendCustomCommand(object command, int replyLength, object replyEnd) { _raw.SendCustomCommand(command, replyLength, replyEnd); }
    }
}
