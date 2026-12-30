using System;

// Only the pretend radio is taken from the tests, not all of them: a new test must never stop the pictures.
// Its file also holds checks, which are not run here, so the words they use only have to exist.
namespace HolyLogger.Tests
{
    [AttributeUsage(AttributeTargets.Method)]
    sealed class TestAttribute : Attribute { }

    static class Check
    {
        public static void Equal<T>(T expected, T actual, string what = "") { }
        public static void True(bool condition, string what) { }
        public static void False(bool condition, string what) { }
        public static void Near(double expected, double actual, double tolerance, string what = "") { }
    }
}
