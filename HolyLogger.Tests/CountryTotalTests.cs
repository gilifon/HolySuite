using System;
using System.Collections.Generic;
using System.Linq;

namespace HolyLogger.Tests
{
    // The number of countries after a save: one QSO looked at, and always the same as counting them all (2026-12-27).
    public static class CountryTotalTests
    {
        sealed class Contact { public string Country; }

        static int looked;
        static string CountryOf(Contact q) { looked++; return q.Country; }
        static IEnumerable<string> Official() { return new[] { "Israel", "Italy", "Japan", "France", "Spain", "Malta" }; }

        static int All(IEnumerable<Contact> log)
        {
            return log.Select(q => q.Country).Where(c => c != null && Official().Contains(c, StringComparer.OrdinalIgnoreCase)).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        }

        [Test] public static void One_saved_QSO_is_looked_at_alone()
        {
            var log = Enumerable.Range(0, 10000).Select(i => new Contact { Country = i % 2 == 0 ? "Israel" : "Italy" }).ToList();
            var total = new CountryTotal<Contact>();
            Check.Equal(2, total.Count(log, 7, CountryOf, Official), "counted");
            for (int copy = 0; copy <= 1; copy++)
            {
                looked = 0;
                var q = new Contact { Country = copy == 0 ? "Japan" : "japan" };
                log.Insert(0, q);
                total.Saved(log, q, 7 + copy, copy, CountryOf);
                Check.Equal(3, total.Count(log, 7 + copy, CountryOf, Official), "one country more, once");
                Check.Equal(1, looked, "one QSO looked at");
            }
        }

        // Saves, edits, deletes, imports and other logs in any order: always the true number.
        [Test] public static void Always_the_same_as_counting_them_all()
        {
            var names = Official().Concat(new[] { null, "", "Not a country", "ISRAEL" }).ToArray();
            for (int seed = 0; seed < 200; seed++)
            {
                var rnd = new Random(seed);
                long version = 0;
                var log = new List<Contact>();
                var total = new CountryTotal<Contact>();
                for (int step = 0; step < 100; step++)
                {
                    var q = new Contact { Country = names[rnd.Next(names.Length)] };
                    switch (rnd.Next(8))
                    {
                        case 0: if (log.Count > 0) { log[rnd.Next(log.Count)].Country = q.Country; version++; } break;
                        case 1: if (log.Count > 0) { log.RemoveAt(rnd.Next(log.Count)); version++; } break;
                        case 2: log = log.Select(x => new Contact { Country = x.Country }).ToList(); log.Add(q); break;    // read again: sync, import, another log
                        case 3: log.Insert(0, q); version++; break;                                                       // came in by another way
                        default:
                            int copy = rnd.Next(2);
                            log.Insert(0, q); version += copy;
                            total.Saved(log, q, version, copy, CountryOf);
                            break;
                    }
                    if (rnd.Next(3) > 0) Check.Equal(All(log), total.Count(log, version, CountryOf, Official), "seed " + seed + " step " + step);
                }
            }
        }
    }
}
