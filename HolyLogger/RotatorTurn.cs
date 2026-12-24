using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace HolyLogger
{
    // HOW THE ANTENNA GETS TO A DIRECTION WITHOUT PASSING THE LIMITED AZIMUTH. No cable and no clock in here:
    // it is given the directions read and the seconds, and says what to order. RotatorLink does the talking.
    //
    // Everything is counted from the middle of the rotator's turn, opposite the limit: -180 to +180, both ends
    // being the limited azimuth. So the way from one place to another is a plain line, and never crosses it.
    //
    // THE CONTROLLER CHOOSES ITS OWN WAY to a direction it is given, and some take the shorter one. So nothing
    // farther than 150 degrees is ordered at once: a longer way goes in steps, each the short way.
    //
    // AND IT IS WATCHED: an antenna that goes the other way, or does not move at all, is stopped.
    internal sealed class RotatorTurn
    {
        public enum Act { Nothing, Go, Arrived, DoesNotMove, WrongWay }

        // Not to the last degree: an antenna that stops a hair past the limit reads as if it were at the other end.
        public const double End = 178;
        private const double LongestStep = 150, Step = 120, NextStepAt = 60;
        private const double GaveUpAfter = 15;      // seconds without moving

        public readonly int Limit;
        private bool _known, _doubt;
        private double _place, _lastAz;             // _place may be a little past an end: the antenna coasts
        private double? _want, _sent;
        private double _best, _movedAt, _movedPlace;

        public RotatorTurn(int limit) { Limit = limit; }

        public bool Turning { get { return _want.HasValue; } }
        public double Place { get { return _place; } }

        // IT SHOWS THE DIRECTION IT WAS SENT TO, now, at the last reading. Not yet Arrived: that waits to see it stand
        // still, and until then it is watched. Only after it was seen away from there with the order given: an
        // antenna dragged back to where it is just passing has not come to it yet.
        public bool There { get; private set; }
        private bool _wasAway;

        public static double Short(double d) { return ((d % 360) + 540) % 360 - 180; }          // -180 to 180
        public static double PlaceOf(double azimuth, int limit) { return Short(azimuth - limit - 180); }
        public static double AzimuthOf(double place, int limit) { return ((place + limit + 180) % 360 + 360) % 360; }

        // The direction the antenna will really be sent to: the asked one, held off the limit.
        public static double Allowed(double azimuth, int limit)
        {
            double p = PlaceOf(azimuth, limit);
            return Math.Abs(p) <= End ? ((azimuth % 360) + 360) % 360 : AzimuthOf(Math.Max(-End, Math.Min(End, p)), limit);
        }

        // AUTO TURN LEAVES THE ANTENNA ALONE WHEN THE STATION IS NEARLY IN FRONT OF IT (his request, 2026-12-24):
        // a beam hears well some degrees to the side, and every start wears the rotator.
        public static bool WorthTurning(double station, double antenna, int gap)
        {
            return Math.Abs(Short(station - antenna)) >= Math.Max(1, gap);
        }

        public void Read(double azimuth)
        {
            double place = PlaceOf(azimuth, Limit);
            if (_known)
            {
                // The one next to where it was: 181 after 179 is a hair past the end, not the other end.
                double near = _place + Short(azimuth - _lastAz);
                if (Math.Abs(near - _place) <= 45 && Math.Abs(near) <= 360) place = near;
            }
            _place = place;
            _lastAz = azimuth;
            _known = true;
        }

        public void Order(double azimuth, double now)
        {
            _want = PlaceOf(Allowed(azimuth, Limit), Limit);
            _sent = null;
            _best = double.MaxValue;
            _movedAt = now;
            _movedPlace = _place;
            _doubt = Math.Abs(_place) >= 175;       // at the limit: which of its two sides?
        }

        public void Cancel() { _want = null; _sent = null; }

        // After every reading. go: the direction to order, for Act.Go only.
        public Act Next(double now, out double go)
        {
            go = 0;
            There = false;
            if (!_want.HasValue) return Act.Nothing;
            double left = _want.Value - _place;
            if (_sent != _want) _wasAway = false;
            else if (Math.Abs(left) >= 1) _wasAway = true;
            else There = _wasAway;
            if (Math.Abs(_place - _movedPlace) >= 1) { _movedPlace = _place; _movedAt = now; }

            // Arrived only when the order was given and it stands still. An antenna still on its way somewhere else
            // can be at this very place just now: dragged back to it, the circle must stop it there (his bug, 2026-12-24).
            double still = now - _movedAt;
            if (_sent.HasValue && ((Math.Abs(left) <= 1 && still >= 1) || (Math.Abs(left) <= 6 && still >= 4))) { Cancel(); return Act.Arrived; }
            if (now - _movedAt >= GaveUpAfter) { Cancel(); return Act.DoesNotMove; }

            _best = Math.Min(_best, Math.Abs(left));
            if (Math.Abs(left) > _best + 15)
            {
                // It started at the limit and its own stop sent it the other way: it was on the other side.
                if (!_doubt) { Cancel(); return Act.WrongWay; }
                _place -= Math.Sign(_place) * 360;
                left = _want.Value - _place;
                _best = Math.Abs(left);
                _movedPlace = _place;
                _doubt = false;
                _sent = null;
            }
            if (_sent.HasValue && (_sent.Value == _want.Value || Math.Abs(_sent.Value - _place) >= NextStepAt)) return Act.Nothing;
            _sent = Math.Abs(left) <= LongestStep ? _want.Value : _place + Math.Sign(left) * Step;
            go = AzimuthOf(_sent.Value, Limit);
            return Act.Go;
        }
    }

    // THE VIRTUAL ROTATOR (his request, 2026-12-24): he has no antenna to turn, and wants to see that this is
    // what he meant. First in the rotator list in Options.
    //
    // It is a controller, not a short cut: it speaks the Yaesu GS-232B language on a port of this computer,
    // and HolyLogger reaches it through Hamlib exactly as it reaches a real one on a cable. It has stops
    // like a real one: it cannot pass the limited azimuth. It turns 6 degrees a second.
    internal sealed class VirtualRotator : IDisposable
    {
        public const double DegreesPerSecond = 6;   // a full turn in one minute, as real ones do

        private static readonly object Gate = new object();
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static double _place, _to, _at;     // kept while HolyLogger runs: an antenna stays where it is

        private readonly TcpListener _listener;
        private readonly List<TcpClient> _clients = new List<TcpClient>();
        public readonly int Port;

        public VirtualRotator()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            new Thread(Accept) { IsBackground = true, Name = "Virtual rotator" }.Start();
        }

        public void Dispose()
        {
            try { _listener.Stop(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            lock (_clients) foreach (var c in _clients) c.Close();
        }

        private void Accept()
        {
            try
            {
                while (true)
                {
                    var c = _listener.AcceptTcpClient();
                    lock (_clients) _clients.Add(c);
                    new Thread(() => Serve(c)) { IsBackground = true, Name = "Virtual rotator" }.Start();
                }
            }
            catch (Exception) { }                   // the listener was closed: over
        }

        private static void Serve(TcpClient c)
        {
            try
            {
                var s = c.GetStream();
                var command = new StringBuilder();
                while (true)
                {
                    int b = s.ReadByte();
                    if (b < 0) return;
                    if (b != '\r') { if (b > ' ' || command.Length > 0) command.Append((char)b); continue; }
                    string answer = Answer(command.ToString().Trim());
                    command.Clear();
                    if (answer == null) continue;
                    var bytes = Encoding.ASCII.GetBytes(answer);
                    s.Write(bytes, 0, bytes.Length);
                }
            }
            catch (Exception) { }                   // the other side went away
        }

        internal static string Answer(string command)
        {
            lock (Gate)
            {
                Move();
                if (command == "C" || command == "C2")
                {
                    string az = ((int)Math.Round(RotatorTurn.AzimuthOf(_place, RotatorLink.Limit)) % 360).ToString("000", CultureInfo.InvariantCulture);
                    return "AZ=" + az + (command == "C2" ? "EL=000" : "") + "\r\n";
                }
                int to;
                if (command.Length >= 4 && (command[0] == 'M' || command[0] == 'W') && int.TryParse(command.Substring(1, 3), out to))
                    _to = RotatorTurn.PlaceOf(to, RotatorLink.Limit);
                else if (command == "S" || command == "A")
                    _to = _place;
                return null;
            }
        }

        private static void Move()
        {
            double now = Clock.Elapsed.TotalSeconds, far = (now - _at) * DegreesPerSecond;
            _at = now;
            _place += Math.Max(-far, Math.Min(far, _to - _place));
        }
    }
}
