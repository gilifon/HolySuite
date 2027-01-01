using System;
using System.Configuration;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // MY LAYOUT SAVED WITH A WINDOW THAT FILLS A MONITOR, AND THAT MONITOR IS OFF NOW (2027-01-01): the window is left alone.
    // The real "My Layout" on windows that are never shown. The settings of the tests are their own, and are put back.
    public static class MyLayoutMissingMonitorTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Any);

        [Test] public static void A_window_on_a_monitor_that_is_off_does_not_fill_the_other_one()
        {
            var settings = (ApplicationSettingsBase)typeof(MainWindow).Assembly.GetType("HolyLogger.Properties.Settings").GetProperty("Default", Any).GetValue(null);
            string[] names = { "MyWindowLayout", "MainWindowLeft", "MainWindowTop", "MainWindowWidth", "MainWindowHeight",
                               "ClusterWindowLeft", "ClusterWindowTop", "ClusterWindowWidth", "ClusterWindowHeight" };
            var before = names.ToDictionary(n => n, n => settings[n]);
            Exception error = null;
            var t = new Thread(() =>
            {
                try
                {
                    var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                    typeof(Window).GetConstructor(Type.EmptyTypes).Invoke(w, null);
                    var cluster = new Window();
                    F("clusterWindow").SetValue(w, cluster);
                    Func<string, string, string> apply = (main, other) =>
                    {
                        w.WindowState = cluster.WindowState = WindowState.Normal;
                        settings["MyWindowLayout"] = "Main=" + main + ",1000,600;Cluster=" + other + ",400,500;Max=Main,Cluster";
                        typeof(MainWindow).GetMethod("ApplyMyLayout", Any).Invoke(w, new object[] { 1, false });
                        return w.WindowState + " " + cluster.WindowState;
                    };
                    Check.Equal("Maximized Maximized", apply("100,100", "200,100"), "both on a screen");
                    Check.Equal("Normal Maximized", apply("90000,100", "200,100"), "the log's monitor is off");
                    Check.Equal("Maximized Normal", apply("100,100", "90000,100"), "the cluster's monitor is off");
                }
                catch (Exception ex) { error = ex; }
                finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
            });
            t.SetApartmentState(ApartmentState.STA); t.Start();
            try { Check.True(t.Join(60000), "it ended"); }
            finally { foreach (string n in names) settings[n] = before[n]; settings.Save(); }
            if (error != null) throw new Exception(error.ToString());
        }
    }
}
