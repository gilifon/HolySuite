using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // THE FIRST SPOTS OF THE CLUSTER COME ALL AT ONCE (2027-01-01), and the window stood still until the last one was read.
    // The real reading, on a main window that is never shown.
    public static class ClusterBigBatchTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Any);

        [Test] public static void The_window_gets_its_turn_while_many_spots_are_read()
        {
            string[] prefix = { "DL", "K", "W", "JA", "PY", "G", "F", "I", "UA", "VK", "ZS", "LU", "SM", "OH", "4X", "EA", "HB9", "ON", "SP", "OK" };
            var calls = Enumerable.Range(0, 1500).Select(i => prefix[i % 20] + (i % 10) + (char)('A' + i % 26) + (char)('A' + i / 26 % 26) + "X").ToList();
            string payload = "{\"spots\":[" + string.Join(",", calls.Select((c, i) =>
                "{\"dx_callsign\":\"" + c + "\",\"spotter_callsign\":\"" + calls[(i * 7 + 3) % 1500] + "\",\"time\":" + (1798790000 + i)
                + ",\"freq\":14025.0,\"band\":20,\"mode\":\"CW\",\"comment\":\"\",\"dx_loc\":[10.5,50.5]}")) + "]}";
            DXCCManager.CountryLookup.Shared.Resolve("K1AA");          // the program has read the country list long before
            Exception error = null;
            var t = new Thread(() =>
            {
                try
                {
                    var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                    typeof(Window).GetConstructor(Type.EmptyTypes).Invoke(w, null);
                    SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(w.Dispatcher));
                    w.Dispatcher.UnhandledException += (s, e) => e.Handled = true;          // no table here
                    F("clusterAllSpots").SetValue(w, Activator.CreateInstance(F("clusterAllSpots").FieldType));
                    F("clusterSpotKeys").SetValue(w, new HashSet<string>());
                    F("clusterWorkedCountries").SetValue(w, new HashSet<string>());
                    var all = (IList)F("clusterAllSpots").GetValue(w);

                    // A key pressed, again and again: how long does it wait?
                    int turns = 0; double longest = 0; var since = Stopwatch.StartNew(); bool done = false;
                    Action key = null;
                    key = () =>
                    {
                        longest = Math.Max(longest, since.Elapsed.TotalMilliseconds); since.Restart();
                        if (all.Count > 0 && all.Count < 1500) turns++;
                        if (!done) w.Dispatcher.BeginInvoke(key, DispatcherPriority.Background);
                    };
                    var total = Stopwatch.StartNew();
                    w.Dispatcher.BeginInvoke(key, DispatcherPriority.Background);
                    w.Dispatcher.BeginInvoke(new Action(() => typeof(MainWindow).GetMethod("ApplyClusterPayload", Any).Invoke(w, new object[] { payload, null })));
                    while (all.Count < 1500 && total.ElapsedMilliseconds < 50000) w.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    w.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);
                    done = true;
                    Console.WriteLine("      1500 spots: " + total.ElapsedMilliseconds + " ms in all, the longest wait " + (int)longest + " ms, turns " + turns);

                    PropertyInfo call = typeof(MainWindow).GetNestedType("ClusterSpotViewItem", Any).GetProperty("DXCallsign", Any);
                    Check.Equal(string.Join(" ", calls), string.Join(" ", all.Cast<object>().Select(s => (string)call.GetValue(s)).Reverse()), "all of them, in their order");
                    Check.True(turns >= 2, "the window had its turn in between: " + turns);
                }
                catch (Exception ex) { error = ex; }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });
            t.SetApartmentState(ApartmentState.STA); t.Start();
            Check.True(t.Join(90000), "it ended");
            if (error != null) throw new Exception(error.ToString());
        }
    }
}
