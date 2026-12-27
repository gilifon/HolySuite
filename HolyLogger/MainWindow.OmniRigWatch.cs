using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace HolyLogger
{
    // OMNIRIG CLOSED OR CRASHED WHILE HOLYLOGGER RUNS (2026-12-27). The connection to it was kept for ever though it was
    // dead, so CAT stayed gone until CAT was switched off and on, or HolyLogger was started again. Now it is asked
    // every two seconds whether it is there; when it is gone it is let go of and started again. It is never closed
    // from here: other programs may be using it.
    //
    // IT IS NOT A START OF HOLYLOGGER (he asked, 2026-12-27). Only the connection is made again, the same way as when CAT
    // is ticked: no backup, no sync, no log is opened. What goes to the radio once a run or once a contest log
    // (_cwStartSpeedSentToRadio, _contestRadioSetupDoneFor) is remembered here, not in OmniRig, and does not go again.
    public partial class MainWindow
    {
        readonly OmniRigRevival _omniRigRevival = new OmniRigRevival();
        DispatcherTimer _omniRigWatch;
        bool _omniRigWatchBusy;

        void StartOmniRigWatch()
        {
            if (_omniRigWatch != null) return;
            _omniRigWatch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _omniRigWatch.Tick += OmniRigWatch_Tick;
            _omniRigWatch.Start();
        }

        async void OmniRigWatch_Tick(object sender, EventArgs e)
        {
            if (_omniRigWatchBusy) return;          // a try takes up to thirty seconds
            _omniRigWatchBusy = true;
            try
            {
                if (_isShutdownCleanupDone) { _omniRigWatch.Stop(); return; }
                if (!Properties.Settings.Default.EnableOmniRigCAT || Hamlib.InUse) { _omniRigRevival.Forget(); return; }
                if (_omniRigStarting != null || _findingRadio) return;     // the search in Settings has the port

                if (OmniRigEngine != null)
                {
                    if (!OmniRigIsGone())
                    {
                        // Back by another way: Tools > Open OmniRig, or the CAT box.
                        if (_omniRigRevival.Down) OmniRigIsBack();
                        return;
                    }
                    LetGoOfDeadOmniRig();
                    _omniRigRevival.Stopped(_lookClock.ElapsedMilliseconds);
                    UpdateStatus();
                    if (_omniRigRevival.GaveUp) { SayOmniRigKeepsStopping(); return; }
                }

                if (!_omniRigRevival.TimeToTry(_lookClock.ElapsedMilliseconds)) return;
                // Quiet until the last try: that one says what is wrong, and what to do.
                bool quiet = !_omniRigRevival.LastTry;
                _omniRigProblemReported = quiet;
                await StartOmniRigAsync();
                if (quiet) _omniRigProblemReported = false;     // a start that HE asks for between the tries may speak
                if (_isShutdownCleanupDone || !Properties.Settings.Default.EnableOmniRigCAT || Hamlib.InUse) return;
                if (OmniRigEngine != null) OmniRigIsBack();
                else _omniRigRevival.Failed(_lookClock.ElapsedMilliseconds);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            finally { _omniRigWatchBusy = false; }
        }

        bool OmniRigIsGone()
        {
            try { int version = OmniRigEngine.InterfaceVersion; return false; }
            catch (Exception ex)
            {
                if (!OmniRigRevival.IsGone(ex)) return false;
                Log.Warn("OMNIRIG STOPPED: " + ex.Message.Trim() + " - it will be started again");
                return true;
            }
        }

        void OmniRigIsBack()
        {
            _omniRigRevival.CameUp(_lookClock.ElapsedMilliseconds);
            _omniRigProblemReported = false;        // the next trouble is another one
            Log.Warn("OMNIRIG IS BACK: connected again");
            UpdateStatus();
            UpdateVoiceMessageAvailabilityState();
        }

        // StopOmniRig for one that is gone: nothing can be said through it any more.
        void LetGoOfDeadOmniRig()
        {
            // The radio may have been left on transmit. A connection of its own says receive, and starts OmniRig for it.
            // A message that keys the radio by a COM port or by VOX does not need OmniRig, and goes on.
            bool messageGoesOn = _pcMsgKeyed && _pcMsgKeyedVia != AudioMessages.PttCat;
            try { if (_pcMsgKeyed && !messageGoesOn) StopPcMessage(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            try { if (_rttyTransmitOn) StopRtty(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (!messageGoesOn) _txGuard.ConnectionGone();

            UnsubscribeFromEvents();
            foreach (object held in new object[] { SafeOmniRig.Raw(Rig), OmniRigEngine })
                try { if (held != null) Marshal.ReleaseComObject(held); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            Rig = null;
            OmniRigEngine = null;
            UpdateFreqLed();
        }

        void SayOmniRigKeepsStopping()
        {
            _omniRigProblemReported = false;
            ReportOmniRigProblem("OmniRig keeps stopping, so radio control (CAT) does not work now.\n\n"
                + "HolyLogger started it again several times.\n\n"
                + "To try once more, choose Tools > Open OmniRig.");
        }
    }
}
