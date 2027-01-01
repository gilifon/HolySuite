using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // ONE BROKEN SPOT COSTS ONLY ITSELF (2027-01-01). The real reading of what the cluster sends, on a main window that is
    // never shown.
    public static class ClusterBrokenSpotTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Any);

        static string Spot(string call, string freq = "14025.0", string time = "1798790000") =>
            "{\"dx_callsign\":\"" + call + "\",\"spotter_callsign\":\"DL1ABC\",\"time\":" + time + ",\"freq\":" + freq + ",\"band\":20,\"mode\":\"CW\",\"comment\":\"\"}";

        static void WithCluster(Action<Func<string[], string>, Func<long>> test)
        {
            Exception error = null;
            var t = new Thread(() =>
            {
                try
                {
                    var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                    typeof(Window).GetConstructor(Type.EmptyTypes).Invoke(w, null);
                    w.Dispatcher.UnhandledException += (s, e) => e.Handled = true;          // no table here
                    F("clusterAllSpots").SetValue(w, Activator.CreateInstance(F("clusterAllSpots").FieldType));
                    F("clusterSpotKeys").SetValue(w, new HashSet<string>());
                    F("clusterWorkedCountries").SetValue(w, new HashSet<string>());
                    PropertyInfo call = typeof(MainWindow).GetNestedType("ClusterSpotViewItem", Any).GetProperty("DXCallsign", Any);
                    test(spots =>
                    {
                        typeof(MainWindow).GetMethod("ApplyClusterPayload", Any).Invoke(w, new object[] { "{\"spots\":[" + string.Join(",", spots) + "]}", null });
                        w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                        return string.Join(" ", ((IEnumerable)F("clusterAllSpots").GetValue(w)).Cast<object>().Select(s => (string)call.GetValue(s)).Reverse());
                    }, () => (long)F("clusterLastSpotTime").GetValue(w));
                }
                catch (Exception ex) { error = ex; }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });
            t.SetApartmentState(ApartmentState.STA); t.Start();
            Check.True(t.Join(60000), "it ended");
            if (error != null) throw new Exception(error.ToString());
        }

        // ALERT ON A USA STATE: QRZ says where the station lives after the spot was read and before it is in the list.
        // Nothing goes to QRZ: the callsigns are already "being asked", and the answer is put in by hand.
        [Test] public static void An_answer_of_QRZ_before_the_spot_is_in_the_list_still_makes_the_alert()
        {
            Func<string, object> home = name => typeof(SpotHome).GetField(name, Any).GetValue(null);
            var waiting = (HashSet<string>)home("Waiting"); var known = (Dictionary<string, SpotHome.Info>)home("Known");
            var lookup = DXCCManager.CountryLookup.Shared;
            var codes = (IDictionary<string, int>)lookup.GetType().GetField("codeByCountryName", Any).GetValue(lookup);
            string usa = (string)lookup.GetType().GetMethod("Flatten", Any).Invoke(null, new object[] { lookup.Resolve("K5TXA").Name });
            bool had = codes.ContainsKey(usa);
            if (!had) codes[usa] = 291;                       // there is no Club Log file here
            string[] calls = { "K5TXA", "K5TXB", "K5TXC" };
            Exception error = null;
            try
            {
                foreach (string c in calls) waiting.Add(c);
                var t = new Thread(() =>
                {
                    try
                    {
                        var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                        typeof(Window).GetConstructor(Type.EmptyTypes).Invoke(w, null);
                        w.Dispatcher.UnhandledException += (s, e) => e.Handled = true;          // no table here
                        F("clusterAllSpots").SetValue(w, Activator.CreateInstance(F("clusterAllSpots").FieldType));
                        F("clusterSpotKeys").SetValue(w, new HashSet<string>());
                        F("clusterWorkedCountries").SetValue(w, new HashSet<string>());
                        F("clusterAlertsOn").SetValue(w, true);
                        F("_clusterAlertStates").SetValue(w, new Dictionary<string, string> { { "TX", null } });
                        typeof(MainWindow).GetMethod("ApplyClusterPayload", Any).Invoke(w, new object[] { "{\"spots\":[" + string.Join(",", calls.Select(c => Spot(c))) + "]}", null });
                        known["K5TXA"] = new SpotHome.Info { State = "TX" };
                        known["K5TXB"] = new SpotHome.Info { State = "OK" };
                        w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

                        Type item = typeof(MainWindow).GetNestedType("ClusterSpotViewItem", Any);
                        string alerts = string.Join(" ", ((IEnumerable)F("clusterAllSpots").GetValue(w)).Cast<object>().Reverse()
                            .Select(s => item.GetProperty("DXCallsign", Any).GetValue(s) + "=" + item.GetProperty("IsAlertCallsign", Any).GetValue(s)));
                        Check.Equal("K5TXA=True K5TXB=False K5TXC=False", alerts, "Texas, another state, not answered yet");
                    }
                    catch (Exception ex) { error = ex; }
                    finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
                });
                t.SetApartmentState(ApartmentState.STA); t.Start();
                Check.True(t.Join(60000), "it ended");
            }
            finally
            {
                foreach (string c in calls) { waiting.Remove(c); known.Remove(c); }
                if (!had) codes.Remove(usa);
            }
            if (error != null) throw new Exception(error.ToString());
        }

        [Test] public static void The_good_spots_round_a_broken_one_are_shown()
        {
            WithCluster((shown, last) =>
            {
                Check.Equal("K1AAA K2BBB", shown(new[] { Spot("K1AAA"), Spot("K2BBB") }), "all good");
                Check.Equal("K1AAA K2BBB K3CCC K4DDD", shown(new[] { Spot("K3CCC"), Spot("BAD1", freq: "\"what\""), Spot("K4DDD") }), "a frequency that is no number");
                Check.Equal("K1AAA K2BBB K3CCC K4DDD K5EEE", shown(new[] { Spot("BAD2", time: "\"yesterday\""), Spot("BAD3", time: "99999999999999999"), "7", "null", Spot("K5EEE") }), "a time that is none, and no spot at all");
                Check.Equal("K1AAA K2BBB K3CCC K4DDD K5EEE", shown(new[] { Spot("K1AAA"), Spot("K5EEE") }), "sent again: not shown twice");
                Check.Equal(1798790000L, last(), "the time the next connection asks from is that of a good spot");
            });
        }
    }
}
