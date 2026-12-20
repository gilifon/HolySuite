using System;
using System.Windows.Threading;

namespace HolyLogger
{
    // DOES A THING AS SOON AS NO DIALOG IS OPEN, ONCE.
    //
    // The new-version question gave up for an hour when another dialog was open at the start. The notice
    // about a callsign not set up for LoTW/eQSL opens at EVERY start until that is put right, so such an
    // operator was never told at a start about a new version (found 2026-12-20).
    //
    // A timer and not another Dispatcher post: a dialog goes on pumping the dispatcher, so a post would
    // come straight back while it is still open, and spin.
    internal sealed class AfterDialogs
    {
        private readonly Func<bool> _dialogOpen;
        private readonly Action _go;
        private readonly DispatcherTimer _timer;

        public AfterDialogs(Func<bool> dialogOpen, Action go, TimeSpan lookEvery)
        {
            _dialogOpen = dialogOpen;
            _go = go;
            _timer = new DispatcherTimer { Interval = lookEvery };
            _timer.Tick += (s, e) =>
            {
                if (_dialogOpen()) return;
                _timer.Stop();
                _go();
            };
        }

        public bool Waiting { get { return _timer.IsEnabled; } }

        // Asked twice while waiting: still once.
        public void Wait() { if (!_timer.IsEnabled) _timer.Start(); }

        public void Cancel() { _timer.Stop(); }
    }
}
