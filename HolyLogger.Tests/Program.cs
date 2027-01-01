using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace HolyLogger.Tests
{
    // Marks one check. Any public static void method with this on it is run.
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class TestAttribute : Attribute { }

    public sealed class CheckFailed : Exception
    {
        public CheckFailed(string message) : base(message) { }
    }

    public static class Check
    {
        public static void Equal<T>(T expected, T actual, string what = "")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                throw new CheckFailed((what.Length > 0 ? what + ": " : "")
                    + "expected <" + Show(expected) + "> but got <" + Show(actual) + ">");
        }

        public static void True(bool condition, string what)
        {
            if (!condition) throw new CheckFailed(what + ": expected true, got false");
        }

        public static void False(bool condition, string what)
        {
            if (condition) throw new CheckFailed(what + ": expected false, got true");
        }

        public static void Near(double expected, double actual, double tolerance, string what = "")
        {
            if (Math.Abs(expected - actual) > tolerance)
                throw new CheckFailed((what.Length > 0 ? what + ": " : "")
                    + "expected " + expected + " (+/- " + tolerance + ") but got " + actual);
        }

        static string Show(object o) { return o == null ? "null" : o.ToString(); }
    }

    // THE RUNNER. Finds every [Test] method in this program, runs each one, and prints one line per
    // test. Exit code 0 only when every test passed, so a script can trust it.
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            // Before anything in HolyLogger can write a line: its log file goes to a temporary
            // folder, never to the operator's own holylogger.log.
            TestDb.SendTheProgramsLogToATempFile();

            // Speed of the map pages, each in its own run (see MapPageTests.cs).
            if (args.Length > 0 && args[0] == "--map-time") return MapPageRig.Time();
            if (args.Length > 0 && args[0] == "--map-first") return MapPageRig.First(null);
            if (args.Length > 0 && args[0] == "--map-first-flat") return MapPageRig.First("flat");
            if (args.Length > 0 && args[0] == "--map-first-polar") return MapPageRig.First("polar");
            if (args.Length > 0 && args[0] == "--map-parts") return MapPageRig.Parts();
            if (args.Length > 0 && args[0] == "--map-polar-steps") return MapPageRig.PolarSteps();

            if (args.Length > 0 && args[0] == "--options-time") return OptionsWindowTests.Time();
            if (args.Length > 0 && args[0] == "--statistics-close") return StatisticsCloseTests.Run();
            if (args.Length > 0 && args[0] == "--extract-window") return DatabaseToAdifTests.Windows();

            string only = args.Length > 0 ? args[0] : null;

            var tests = Assembly.GetExecutingAssembly().GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(m => m.GetCustomAttribute<TestAttribute>() != null)
                .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.Name)
                .ToList();

            int passed = 0, failed = 0;
            foreach (MethodInfo m in tests)
            {
                string name = m.DeclaringType.Name + "." + m.Name;
                if (only != null && name.IndexOf(only, StringComparison.OrdinalIgnoreCase) < 0) continue;

                var clock = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    m.Invoke(null, null);
                    passed++;
                    Console.WriteLine("PASS  " + name + "  (" + clock.ElapsedMilliseconds + " ms)");
                }
                catch (TargetInvocationException ex)
                {
                    failed++;
                    Exception inner = ex.InnerException ?? ex;
                    Console.WriteLine("FAIL  " + name + "  - " + inner.GetType().Name + ": " + inner.Message);
                    if (!(inner is CheckFailed)) Console.WriteLine(inner.StackTrace);
                }
            }

            TestDb.DeleteTempFiles();

            Console.WriteLine();
            Console.WriteLine(passed + " passed, " + failed + " failed.");
            return failed == 0 ? 0 : 1;
        }
    }
}
