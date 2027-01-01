using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE CLUSTER AFTER THE LOG WAS READ AGAIN (2027-01-01): contacts of the other computer and corrections of the Log Fixer
    // come in this way. The real reload is run on a main window that is never shown, with a throwaway database.
    public static class ClusterAfterReloadTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo F(string name) { return typeof(MainWindow).GetField(name, Any); }

        static QSO Q(string call) => new QSO { MyCall = "4X0TEST", DXCall = call, Date = "20261203", Time = "120000", Band = "20M", Mode = "CW", Freq = "14.025" };

        static void OnWindowThread(Action work)
        {
            Exception error = null;
            var t = new Thread(() => { try { work(); } catch (Exception ex) { error = ex; } finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); } });
            t.SetApartmentState(ApartmentState.STA); t.Start();
            Check.True(t.Join(60000), "it ended");
            if (error != null) throw new Exception(error.ToString());
        }

        [Test] public static void A_country_worked_elsewhere_is_not_needed_any_more()
        {
            OnWindowThread(() =>
            {
                DataAccess dal = TestDb.New();
                long log = dal.CreateLog("A", "", "4X0TEST", null); dal.ActiveLogId = log;
                dal.Insert(Q("DL1ABC"));

                var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                typeof(Window).GetConstructor(Type.EmptyTypes).Invoke(w, null);      // the window itself, without the program's start
                F("dal").SetValue(w, dal);
                F("_workedCountries").SetValue(w, new WorkedCountries());

                Type spot = typeof(MainWindow).GetNestedType("ClusterSpotViewItem", Any);
                var spots = (IList)Activator.CreateInstance(F("clusterAllSpots").FieldType);
                foreach (string call in new[] { "JA1XYZ", "DL5QQ", "PY2ABC" })
                {
                    object s = Activator.CreateInstance(spot, true);
                    spot.GetProperty("DXCallsign", Any).SetValue(s, call);
                    spots.Add(s);
                }
                F("clusterAllSpots").SetValue(w, spots);
                F("clusterVisibleSpots").SetValue(w, Activator.CreateInstance(F("clusterVisibleSpots").FieldType));
                F("clusterWorkedCountries").SetValue(w, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                int redrawn = 0;
                w.Dispatcher.UnhandledException += (s, e) => { if (e.Exception.StackTrace.Contains("RefreshClusterVisibleSpots")) redrawn++; e.Handled = true; };   // no table here
                Func<string> needed = () =>
                {
                    w.ReloadActiveLogQsos();
                    w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    return string.Join(" ", spots.Cast<object>().Where(s => (bool)spot.GetProperty("IsNeededCountry", Any).GetValue(s)).Select(s => (string)spot.GetProperty("DXCallsign", Any).GetValue(s)));
                };

                Check.Equal("JA1XYZ PY2ABC", needed(), "Germany is in the log");
                dal.Insert(Q("JA7AAA"));                                              // written behind the window's back, as the sync does
                Check.Equal("PY2ABC", needed(), "Japan came from the other computer");
                dal.Delete(dal.GetQSOsForLog(log).Single(q => q.DXCall == "DL1ABC").id);
                Check.Equal("DL5QQ PY2ABC", needed(), "the only German contact was taken out");

                F("clusterVisibleSpots").SetValue(w, null); F("clusterWorkedCountries").SetValue(w, null);
                w.ReloadActiveLogQsos();                                              // the cluster is closed
                Check.True(F("clusterWorkedCountries").GetValue(w) == null, "a closed cluster counts nothing");
                Console.WriteLine("      table redraws that stopped for want of a table: " + redrawn);
            });
        }
    }
}
