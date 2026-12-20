using System;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace HolyLogger.Tests
{
    // The clues written beside a PAUSE or a FREEZE must be true: a wrong reading of Windows' own
    // table would blame the wrong program.
    public static class StopCluesTests
    {
        [Test]
        public static void Our_own_work_is_counted_as_ours()
        {
            var before = StopClues.Now();
            var mine = Process.GetCurrentProcess().TotalProcessorTime;
            var clock = Stopwatch.StartNew();
            double x = 0;
            while (clock.ElapsedMilliseconds < 1500) x += Math.Sqrt(x + 1);
            double used = (Process.GetCurrentProcess().TotalProcessorTime - mine).TotalSeconds;
            string line = StopClues.Since(before);
            var m = Regex.Match(line, @"HolyLogger used ([\d.]+) s of processor");
            Check.True(m.Success, line);
            double said = double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            Check.True(Math.Abs(said - used) < 0.4, "said " + said + ", .NET says " + used + ": " + line);
        }

        [Test]
        public static void Exceptions_are_counted_by_name()
        {
            StopClues.Listen();
            var before = StopClues.Now();
            for (int i = 0; i < 3; i++) { try { throw new InvalidOperationException("x"); } catch (InvalidOperationException) { } }
            string line = StopClues.Since(before);
            Check.True(line.Contains("InvalidOperationException x3"), line);
        }
    }
}
