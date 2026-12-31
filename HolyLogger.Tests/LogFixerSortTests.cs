using System;
using System.Linq;

namespace HolyLogger.Tests
{
    // A click on a column's title in the Log Fixer (4Z1TL, 2026-12-31).
    public static class LogFixerSortTests
    {
        static string Sorted(string column, string values)
        {
            string[] v = values.Split(' ');
            Array.Sort(v, (a, b) => LogVerifierWindow.CompareText(column, a, b));
            return string.Join(" ", v);
        }

        [Test] public static void Numbers_sort_as_numbers_and_bands_from_low_to_high()
        {
            Check.Equal("7.100 14.070 144.300", Sorted("Frequency", "144.300 14.070 7.100"));
            Check.Equal("9 54 230", Sorted("Country Code", "230 54 9"));
            Check.Equal("160M 80M 20M 6M 70CM 6MM", Sorted("Band", "20M 6MM 70CM 160M 6M 80M"));
            Check.Equal("4X1AA K1ABC w1aw", Sorted("Callsign", "w1aw K1ABC 4X1AA"));
        }
    }
}
