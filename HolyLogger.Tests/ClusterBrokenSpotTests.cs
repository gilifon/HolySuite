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
