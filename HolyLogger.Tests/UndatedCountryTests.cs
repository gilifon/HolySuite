using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DXCCManager;
using HolyParser;

namespace HolyLogger.Tests
{
    // N4GN (4Z1TL, 2027-01-01): cty.dat lists it under Puerto Rico, without dates, and Club Log does not know it. The country in
    // the log stays. When Club Log knows the callsign, its dates decide, as before.
    public static class UndatedCountryTests
    {
        static string Xml()
        {
            Func<int, string, string, string> entity = (code, name, prefix) => "<entity><adif>" + code + "</adif><name>" + name + "</name><prefix>" + prefix + "</prefix><deleted>false</deleted><cqz>5</cqz><cont>NA</cont></entity>";
            Func<string, string, int, string> prefixOf = (call, name, code) => "<prefix record='1'><call>" + call + "</call><entity>" + name + "</entity><adif>" + code + "</adif><cqz>5</cqz><cont>NA</cont></prefix>";
            return "<clublog date='2026-12-13T20:30:08+00:00'><entities>"
                + entity(291, "UNITED STATES OF AMERICA", "K") + entity(202, "PUERTO RICO", "KP4") + entity(248, "ITALY", "I")
                + "<entity><adif>23</adif><name>BLENHEIM REEF</name><prefix>1B</prefix><deleted>true</deleted><cqz>39</cqz><cont>AF</cont><start>1967-05-04T00:00:00+00:00</start><end>1975-06-30T23:59:59+00:00</end></entity>"
                + "</entities><exceptions><exception record='2'><call>AA2ZN</call><entity>PUERTO RICO</entity><adif>202</adif><cqz>8</cqz><cont>NA</cont>"
                + "<start>2002-10-08T00:00:00+00:00</start><end>2009-03-07T23:59:59+00:00</end></exception></exceptions><prefixes>"
                + prefixOf("K", "UNITED STATES OF AMERICA", 291) + prefixOf("N", "UNITED STATES OF AMERICA", 291) + prefixOf("AA", "UNITED STATES OF AMERICA", 291) + prefixOf("KP4", "PUERTO RICO", 202)
                + "</prefixes></clublog>";
        }

        static void With(Action<CountryLookup> test)
        {
            string file = Path.GetTempFileName();
            try { File.WriteAllText(file, Xml()); test(new CountryLookup(new EntityResolver(), ClubLogData.Load(file))); }
            finally { File.Delete(file); }
        }

        [Test] public static void Only_a_callsign_that_Club_Log_never_heard_of()
        {
            With(both =>
            {
                var then = new DateTime(2004, 9, 25);
                Check.Equal(202, both.Resolve("N4GN", then).DxccCode, "what the two lists together say today");
                Check.True(both.OnlyUndatedListSays("N4GN", then), "N4GN");
                Check.True(both.OnlyUndatedListSays("n4gn/p ", then), "on the road");
                Check.False(both.OnlyUndatedListSays("AA2ZN", then), "Club Log has its dates");
                Check.False(both.OnlyUndatedListSays("AA2ZN", new DateTime(2015, 1, 1)), "also outside of them");
                Check.False(both.OnlyUndatedListSays("N4ABC", then), "nobody lists it");
                Check.False(both.OnlyUndatedListSays("KP4/N4GN", then), "it says by itself where it is");
                Check.False(both.OnlyUndatedListSays("KP4AA", then) || both.OnlyUndatedListSays("", then), "its own prefix, and nothing");
            });
            Check.False(new CountryLookup(new EntityResolver(), null).OnlyUndatedListSays("N4GN", DateTime.UtcNow), "no Club Log file: nobody can say that it does not know it");
        }

        static string Scan(string call, string country, int code, string date)
        {
            return string.Join(",", Findings(call, country, code, date).Where(f => f.Field == "Country").Select(f => f.Problem + " " + f.NewCode));
        }

        static List<LogVerifierWindow.Finding> Findings(string call, string country, int code, string date)
        {
            var q = new QSO { DXCall = call, Country = country, DxccCode = code, Continent = "NA", Date = date, Time = "120000", Band = "15M", Freq = "21.080", Mode = "RTTY" };
            MethodInfo scan = typeof(LogVerifierWindow).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                .Single(m => m.ReturnType == typeof(List<LogVerifierWindow.Finding>) && m.GetParameters().Length > 0 && m.GetParameters()[0].ParameterType == typeof(List<QSO>) && !m.Name.Contains("<"));
            var args = scan.GetParameters().Select(p => p.ParameterType == typeof(List<QSO>) ? new List<QSO> { q } : p.HasDefaultValue ? p.DefaultValue : null).ToArray();
            return (List<LogVerifierWindow.Finding>)scan.Invoke(null, args);
        }

        // 4Z1TL, 2027-01-01: a QSO with a country that had ended can be deleted by Fix, one row at a time.
        [Test] public static void A_country_that_had_ended_can_be_deleted()
        {
            FieldInfo shared = typeof(CountryLookup).GetField("_shared", BindingFlags.Static | BindingFlags.NonPublic);
            object real = shared.GetValue(null);
            With(both =>
            {
                shared.SetValue(null, both);
                try
                {
                    var f = Findings("1B1AB", "Blenheim Reef", 23, "20070702").Single(x => x.Problem == LogVerifierWindow.EntityEnded);
                    Check.True(f.Fixable && f.Deletes && f.OneByOne && f.Group == null, "it deletes, and is not a copy");
                    string why = LogVerifierWindow.WhyText(f);
                    Check.True(why.Contains("Fix by deleting the QSO") && why.Contains("Press Edit"), why);
                    f = Findings("K1ABC", "Blenheim Reef", 23, "20070702").Single(x => x.Problem == LogVerifierWindow.EntityEnded);
                    Check.False(f.Fixable || f.Deletes, "the right country is offered, so not deleting");
                    Check.False(Findings("1B1AB", "Blenheim Reef", 23, "19700702").Any(x => x.Problem == LogVerifierWindow.EntityEnded), "then it was a country");
                }
                finally { shared.SetValue(null, real); }
            });
            Check.True(LogVerifierWindow.SingleDeleteText(1).Contains("1 QSO will be") && LogVerifierWindow.SingleDeleteText(6).Contains("6 QSOs will be"), "the question");
        }

        // 4Z1TL, 2027-01-01: D1WA and 2B0Y belong to no country, and the Log Fixer said nothing about them.
        [Test] public static void A_callsign_of_no_known_country_is_shown()
        {
            FieldInfo shared = typeof(CountryLookup).GetField("_shared", BindingFlags.Static | BindingFlags.NonPublic);
            object real = shared.GetValue(null);
            With(both =>
            {
                shared.SetValue(null, both);
                try
                {
                    Func<string, string, int, string, int> shown = (call, country, code, date) =>
                        Findings(call, country, code, date).Count(x => x.Problem == LogVerifierWindow.NoKnownCountry);
                    foreach (string call in new[] { "D1WA", "D0DX", "2B0Y", "2B0A" })
                    {
                        Check.Equal(1, shown(call, "", 0, "20240102"), call);
                        Check.Equal(1, shown(call, "Somewhere", 291, "20240102"), call + ", also with a country in the log");
                    }
                    var f = Findings("D1WA", "", 0, "20240102").Single(x => x.Problem == LogVerifierWindow.NoKnownCountry);
                    Check.False(f.Fixable || f.Deletes, "nothing is changed by itself");
                    string why = LogVerifierWindow.WhyText(f);
                    Check.True(why.Contains("D1WA") && why.Contains("Press Edit") && why.Contains("Do not change"), why);
                    foreach (string call in new[] { "K1ABC", "I2AA", "K1ABC/MM", "D1WA/MM", "D1WA/AM", "D1(WA" })
                        Check.Equal(0, shown(call, "", 0, "20240102"), call);
                    Check.Equal(0, shown("1B1AB", "Blenheim Reef", 23, "20070702"), "said already: the country had ended");
                }
                finally { shared.SetValue(null, real); }
            });
        }

        [Test] public static void The_Log_Fixer_leaves_the_country_of_the_log()
        {
            FieldInfo shared = typeof(CountryLookup).GetField("_shared", BindingFlags.Static | BindingFlags.NonPublic);
            object real = shared.GetValue(null);
            With(both =>
            {
                shared.SetValue(null, both);
                try
                {
                    Check.Equal("", Scan("N4GN", "United States", 291, "20040925"), "as it was loaded");
                    Check.Equal("", Scan("N4GN", "Puerto Rico", 202, "20040925"), "this one too");
                    Check.True(Scan("AA2ZN", "United States", 291, "20040925").EndsWith(" 202"), "Club Log says Puerto Rico on that day");
                    Check.True(Scan("N4ABC", "Puerto Rico", 202, "20040925").EndsWith(" 291"), "no list has it there");
                    Check.True(Scan("KP4/N4GN", "Italy", 248, "20040925").EndsWith(" 202"), "the callsign says it");
                }
                finally { shared.SetValue(null, real); }
            });
        }
    }
}
