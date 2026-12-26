using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace HolyLogger
{
    // Switching the radio to transmit by CAT, and surely back - see TransmitGuard.
    public partial class MainWindow
    {
        const string TxVoice = "voice", TxRtty = "RTTY";
        // How long the window has to switch back after the sound has ended, before it is done without it.
        const int TxWindowMs = 3000;

        readonly TransmitGuard _txGuard = new TransmitGuard();
        DispatcherTimer _txGuardTimer;

        /// <summary>Call just before the radio in use is told to transmit by CAT.</summary>
        void GuardCatTransmit(string owner)
        {
            // THIS radio, also when another one is chosen before the message ends.
            var rig = SafeOmniRig.Raw(Rig);     // it counts the errors of an OmniRig that is gone
            var hamlib = OmniRigEngine as HamlibEngine;
            bool second = Properties.Settings.Default.SelectedOmniRig2;
            Action emergency;
            if (hamlib != null) emergency = () => hamlib.Link.ReceiveNow(2000);
            else emergency = () => OmniRigReceive(second);
            _txGuard.Key(owner,
                () => rig.Status == OmniRig.RigStatusX.ST_ONLINE,
                () => rig.Tx = (OmniRig.RigParamX)PM_RX,
                emergency);
        }

        /// <summary>Back to receive. Said again each second until the radio was there to hear it.</summary>
        void ReleaseTransmit(string owner)
        {
            _txGuard.Release(owner);
            if (!_txGuard.Waiting) return;
            if (_txGuardTimer == null)
            {
                _txGuardTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _txGuardTimer.Tick += (s, e) =>
                {
                    _txGuard.Check();
                    if (!_txGuard.Waiting) _txGuardTimer.Stop();
                };
            }
            _txGuardTimer.Start();
        }

        // The radio is about to be let go or changed: whatever is being sent stops first, and "receive" gets the
        // time to reach the radio - OmniRig only queues it, and may close when we let go.
        void StopTransmittingBeforeRadioChange()
        {
            try { if (_pcMsgKeyed) StopPcMessage(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            try { if (_rttyTransmitOn) StopRtty(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            _txGuard.Finish(1000);
        }

        // A CONNECTION OF ITS OWN: the window's belongs to the window's thread and waits for it, and this is for
        // when that thread hangs or is crashing. OmniRig serves many at once.
        static void OmniRigReceive(bool second)
        {
            var engine = new OmniRig.OmniRigX();
            try
            {
                var rig = second ? engine.Rig2 : engine.Rig1;
                rig.Tx = (OmniRig.RigParamX)PM_RX;
                // An OmniRig that was only just started has not found the radio yet, and may not send it: said again then.
                if (rig.Status != OmniRig.RigStatusX.ST_ONLINE)
                {
                    for (int i = 0; i < 40 && rig.Status != OmniRig.RigStatusX.ST_ONLINE; i++) Thread.Sleep(250);
                    rig.Tx = (OmniRig.RigParamX)PM_RX;
                }
                Thread.Sleep(1000);     // it is only queued there
                Marshal.ReleaseComObject(rig);
            }
            finally { Marshal.ReleaseComObject(engine); }
        }
    }
}
