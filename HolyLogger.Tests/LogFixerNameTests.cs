using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using HolyParser;

namespace HolyLogger.Tests
{
    // "NO NAME" IN THE LOG FIXER (2027-01-01): a QSO without a name, when the lookup of its callsign gave one. The Fixer's own
    // steps are run on a window that is never opened.
    public static class LogFixerNameTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly Type W = typeof(LogVerifierWindow);

        static QSO Q(string call, string name) => new QSO { DXCall = call, Name = name, DXLocator = "FN42", Country = "United States", Date = "20261203", Time = "120000" };

        internal static LogVerifierWindow Fixer(string mode, params QSO[] qsos)
        {
            var w = (LogVerifierWindow)FormatterServices.GetUninitializedObject(W);
            foreach (string f in new[] { "_qrzGrid", "_foundName", "_foundPlace", "_withFindings", "_ownPage", "_noAnswer" }) Set(w, f, f == "_qrzGrid" || f.StartsWith("_found")
                ? Activator.CreateInstance(W.GetField(f, Any).FieldType, StringComparer.OrdinalIgnoreCase) : Activator.CreateInstance(W.GetField(f, Any).FieldType));
            Set(w, "_qsos", qsos.ToList());
            Set(w, "_locatorCheck", Enum.Parse(W.GetField("_locatorCheck", Any).FieldType, mode));
            return w;
        }
        static void Set(object w, string field, object v) => W.GetField(field, Any).SetValue(w, v);
        static void Answer(LogVerifierWindow w, string call, string name) =>
            W.GetMethod("RememberName", Any).Invoke(w, new object[] { call, new MainWindow.QrzAnswer { Found = true, Name = name } });
        internal static List<LogVerifierWindow.Finding> Found(LogVerifierWindow w)
        {
            var found = new List<LogVerifierWindow.Finding>();
            W.GetMethod("ApplyLocatorAnswers", Any).Invoke(w, new object[] { found });
            return found;
        }

        [Test] public static void A_missing_name_is_offered_and_a_name_in_the_log_is_left_alone()
        {
            var w = Fixer("Full", Q("K1ABC", ""), Q("K1ABC", "Robert"), Q("K2ABC", "N/A"), Q("K3ABC", null), Q("k4abc", " "));
            Answer(w, "K1ABC", " Bob Smith"); Answer(w, "K2ABC", "Ann"); Answer(w, "K3ABC", " "); Answer(w, "K4ABC", "Joe");
            var found = Found(w);
            Check.Equal("K1ABC (empty)>Bob Smith,K2ABC N/A>Ann,k4abc (empty)>Joe", string.Join(",", found.Select(f => f.Qso.DXCall + " " + f.Current + ">" + f.NewValue)));
            Check.True(found.All(f => f.Problem == LogVerifierWindow.NameEmpty && f.Fixable), "its own kind, and it can be fixed");
            Check.Equal(3, ((HashSet<QSO>)W.GetField("_withFindings", Any).GetValue(w)).Count, "counted as QSOs with a problem");
        }

        // His request, 2027-01-01: with a kind chosen only the QSOs in the table are checked. Another QSO with the same
        // callsign was not, so nothing is shown for it.
        [Test] public static void Only_the_QSOs_that_were_in_the_table()
        {
            QSO a = Q("K1ABC", ""), b = Q("K1ABC", ""), c = Q("K2ABC", "");
            var w = Fixer("None", a, b, c); Answer(w, "K1ABC", "Bob"); Answer(w, "K2ABC", "Ann");
            var full = Enum.Parse(W.GetField("_locatorCheck", Any).FieldType, "Full");
            Action<HashSet<QSO>> check = s => { W.GetMethod("RememberChecked", Any).Invoke(w, new object[] { s }); Set(w, "_locatorCheck", full); };
            check(new HashSet<QSO> { a });
            Check.True(Found(w).Select(f => f.Qso).SequenceEqual(new[] { a }), "one in the table");
            check(new HashSet<QSO> { c });
            Check.True(Found(w).Select(f => f.Qso).SequenceEqual(new[] { a, c }), "then another kind: both stay");
            check(null);
            Check.Equal(3, Found(w).Count, "the whole log");
            check(new HashSet<QSO> { a });
            Check.Equal(3, Found(w).Count, "and a kind after it takes nothing away");
        }

        [Test] public static void Only_after_every_QSO_was_looked_up()
        {
            foreach (string mode in new[] { "None", "Broken" })
            {
                var w = Fixer(mode, Q("K1ABC", "")); Answer(w, "K1ABC", "Bob");
                Check.Equal(0, Found(w).Count, mode);
            }
        }

        [Test] public static void Fix_writes_the_name_and_only_the_name_and_it_can_be_put_back()
        {
            QSO q = Q("K1ABC", "N/A");
            var w = Fixer("Full", q); Answer(w, "K1ABC", "Bob Smith");
            var f = Found(w).Single();
            var before = Snapshot(q);
            W.GetMethod("ApplyTo", Any).Invoke(null, new object[] { q, f });
            var after = Snapshot(q);
            Check.Equal("Name", string.Join(",", after.Keys.Where(k => after[k] != before[k])), "what the Fixer's history will say");
            Check.Equal("Bob Smith", q.Name);
            W.GetMethod("RestoreField", Any).Invoke(null, new object[] { q, "Name", before["Name"] });
            Check.Equal("N/A", q.Name, "reverted");
            W.GetMethod("WriteField", Any).Invoke(null, new object[] { q, "Name", "Bobby" });
            Check.Equal("Bobby", q.Name, "typed by hand, not in capitals");
            Check.Equal("Name", (string)W.GetMethod("ColumnOf", Any).Invoke(null, new object[] { f }), "its column");
        }
        internal static Dictionary<string, string> Snapshot(QSO q) => (Dictionary<string, string>)W.GetMethod("Snapshot", Any).Invoke(null, new object[] { q });

        // A free QRZ account gives names but no locators. Looking for locators alone it stops after 20.
        [Test] public static void A_free_account_goes_on_for_the_names()
        {
            foreach (bool names in new[] { false, true })
            {
                var watch = new LogVerifierWindow.LocatorWatch { Names = names };
                for (int i = 0; i < 50; i++) watch.Add(new MainWindow.QrzAnswer { Found = true, FreeAccount = true, Name = "Bob" });
                Check.Equal(names ? "None" : "FreeAccount", watch.Stop.ToString());
                watch.Add(new MainWindow.QrzAnswer { TooMany = true });
                if (names) Check.Equal("TooMany", watch.Stop.ToString(), "a refusal still stops it");
            }
        }
    }
}
