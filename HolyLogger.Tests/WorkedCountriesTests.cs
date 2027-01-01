using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using DXCCManager;
using HolyParser;

namespace HolyLogger.Tests
{
    // The countries the cluster's colours are made from: only new and changed QSOs are looked up (2027-01-01), and the
    // answer is always the same as looking them all up.
    public static class WorkedCountriesTests
    {
        static readonly string[] Calls = { "4X1AA", "DL1ABC", "JA1XYZ", "F5AAA", "EA6/DK5ON", "OK2OII", "PJ2/LY4F", "4N1A", "W1AW", "w1aw ", "G3ABC", "VK2AA", "ZL1BB", "NH8S", "", null, "???" };
        static readonly string[] Dates = { "19910510", "20070301", "20120907", "20200101", "20261201", "", null, "nonsense" };
        static readonly string[] Times = { "000000", "0359", "182700", "", null };

        static QSO Any(Random rnd)
        {
            return new QSO { DXCall = Calls[rnd.Next(Calls.Length)], Date = Dates[rnd.Next(Dates.Length)], Time = Times[rnd.Next(Times.Length)] };
        }

        // As it was done before, QSO by QSO.
        static string All(IEnumerable<QSO> log)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var q in log)
            {
                if (string.IsNullOrWhiteSpace(q.DXCall)) continue;
                var d = CountryLookup.Shared.Resolve(q.DXCall.Trim(), CountryLookup.QsoDate(q.Date, q.Time));
                if (d != null && !string.IsNullOrWhiteSpace(d.Entity) && d.Entity != "-1") set.Add(d.Entity);
            }
            return Said(set);
        }

        static string Said(IEnumerable<string> set) { return string.Join(",", set.OrderBy(x => x, StringComparer.Ordinal)); }

        // The main window's own function, as the cluster asks it.
        static readonly MethodInfo Ask = typeof(MainWindow).GetMethod("GetWorkedCountriesFromLog", BindingFlags.Instance | BindingFlags.NonPublic);

        static MainWindow Window(ObservableCollection<QSO> log)
        {
            var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
            var f = typeof(MainWindow).GetField("_workedCountries", BindingFlags.Instance | BindingFlags.NonPublic);
            if (f != null) f.SetValue(w, new WorkedCountries());
            w.Qsos = log;
            return w;
        }

        [Test] public static void Always_the_same_as_looking_them_all_up()
        {
            for (int seed = 0; seed < 40; seed++)
            {
                var rnd = new Random(seed);
                var log = new ObservableCollection<QSO>(Enumerable.Range(0, 30).Select(i => Any(rnd)));
                MainWindow w = Window(log);
                for (int step = 0; step < 40; step++)
                {
                    switch (rnd.Next(6))
                    {
                        case 0: log.Insert(0, Any(rnd)); break;
                        case 1: case 2: if (log.Count > 0) log.RemoveAt(rnd.Next(log.Count)); break;
                        case 3:                                                                         // edited in place
                            if (log.Count == 0) break;
                            QSO q = log[rnd.Next(log.Count)], n = Any(rnd);
                            if (rnd.Next(2) == 0) q.DXCall = n.DXCall; else { q.Date = n.Date; q.Time = n.Time; }
                            break;
                        case 4:                                                                         // read again from the database
                            w.Qsos = log = new ObservableCollection<QSO>(log.Select(x => new QSO { DXCall = x.DXCall, Date = x.Date, Time = x.Time }));
                            break;
                        default: if (rnd.Next(8) == 0) w.Qsos = log = new ObservableCollection<QSO>(Enumerable.Range(0, 20).Select(i => Any(rnd))); break;
                    }
                    Check.Equal(All(log), Said((HashSet<string>)Ask.Invoke(w, null)), "seed " + seed + " step " + step);
                }
            }
        }

        [Test] public static void Only_what_changed_is_looked_up()
        {
            var log = new ObservableCollection<QSO>(Enumerable.Range(0, 3000).Select(i => new QSO { DXCall = (i % 2 == 0 ? "DL1" : "F5") + (char)('A' + i % 26) + (char)('A' + i / 26 % 26), Date = "20200101", Time = (i % 2400).ToString("0000") }));
            log.Insert(0, new QSO { DXCall = "JA1XYZ", Date = "20200102", Time = "1200" });
            var worked = new WorkedCountries();
            HashSet<string> first = worked.In(log);
            Check.Equal(3, first.Count);

            Check.Equal(Said(first), Said(worked.In(log)), "the second time at the start");
            Check.Equal(0, worked.LookedUp, "nothing changed");

            log.RemoveAt(0);
            Check.Equal(2, worked.In(log).Count, "Japan went with its only QSO");
            Check.Equal(0, worked.LookedUp, "a delete needs no looking up");

            log.Insert(0, new QSO { DXCall = "ZL1BB", Date = "20200103", Time = "1200" });
            log[5].DXCall = "VK2AA";
            Check.Equal(4, worked.In(log).Count);
            Check.Equal(2, worked.LookedUp, "the new one and the changed one");
        }

        // The cluster adds to the set it got: the next one must not carry that.
        [Test] public static void Each_answer_is_a_set_of_its_own()
        {
            var log = new ObservableCollection<QSO> { new QSO { DXCall = "DL1ABC", Date = "20200101", Time = "1200" } };
            MainWindow w = Window(log);
            var set = (HashSet<string>)Ask.Invoke(w, null);
            set.Add("something");
            Check.False(((HashSet<string>)Ask.Invoke(w, null)).Contains("something"), "made afresh");
            w.Qsos = null;
            Check.Equal(0, ((HashSet<string>)Ask.Invoke(w, null)).Count, "no log");
        }
    }
}
