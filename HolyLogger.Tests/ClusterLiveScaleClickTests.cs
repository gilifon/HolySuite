using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Configuration;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HolyLogger.Tests
{
    // "SELECTED" OR "ALL BANDS" PRESSED WHILE LIVE SCALE IS ON: Live Scale goes off, and the table is built once (2027-01-01).
    // The real click on a main window that is never shown. The settings of the tests are their own, and are put back.
    public static class ClusterLiveScaleClickTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static FieldInfo F(string name) => typeof(MainWindow).GetField(name, Any);

        [Test] public static void Leaving_Live_Scale_by_a_band_button_builds_the_table_once()
        {
            var settings = (ApplicationSettingsBase)typeof(MainWindow).Assembly.GetType("HolyLogger.Properties.Settings").GetProperty("Default", Any).GetValue(null);
            string[] names = { "ClusterBandFilterMode", "ClusterPreferredBandMode", "ClusterUseActiveBand", "ClusterLiveScaleOn" };
            var before = names.ToDictionary(n => n, n => settings[n]);
            Exception error = null;
            var t = new Thread(() =>
            {
                try
                {
                    foreach (string mode in new[] { "All", "PreSelected" })
                        foreach (string old in new[] { "All", "PreSelected" })       // what was on before Live Scale
                        {
                            var w = (MainWindow)FormatterServices.GetUninitializedObject(typeof(MainWindow));
                            typeof(Window).GetConstructor(Type.EmptyTypes).Invoke(w, null);
                            F("TB_Frequency").SetValue(w, new TextBox());
                            F("TB_Band").SetValue(w, new TextBox { Text = "20M" });
                            F("clusterLastMinutesFilterValue").SetValue(w, 60);
                            F("clusterLiveScaleOn").SetValue(w, true);
                            F("clusterPreLiveScaleBandFilterMode").SetValue(w, old);
                            settings["ClusterBandFilterMode"] = "Active"; settings["ClusterPreferredBandMode"] = old; settings["ClusterUseActiveBand"] = true;
                            F("clusterAllSpots").SetValue(w, Activator.CreateInstance(F("clusterAllSpots").FieldType));
                            object shown = Activator.CreateInstance(F("clusterVisibleSpots").FieldType);
                            F("clusterVisibleSpots").SetValue(w, shown);
                            int built = 0;
                            ((INotifyCollectionChanged)shown).CollectionChanged += (s, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) built++; };

                            typeof(MainWindow).GetMethod("ApplyClusterBandFilterMode", Any).Invoke(w, new object[] { mode, true });

                            string what = old + " -> " + mode + ": ";
                            Check.Equal(false, (bool)F("clusterLiveScaleOn").GetValue(w), what + "Live Scale is off");
                            Check.Equal(false, (bool)settings["ClusterLiveScaleOn"], what + "and remembered as off");
                            Check.Equal(mode, (string)settings["ClusterBandFilterMode"], what + "the bands shown");
                            Check.Equal(mode, (string)settings["ClusterPreferredBandMode"], what + "the bands he chose");
                            Check.Equal(false, (bool)settings["ClusterUseActiveBand"], what + "not the radio's band");
                            Check.Equal(1, built, what + "times the table was built");
                            string diary = System.IO.File.ReadAllLines(Log.FilePath).Last(l => l.Contains("CLUSTER LIST drawn again"));
                            Check.True(diary.Contains("0 -> 0 rows (the same ones) | mouse outside the cluster window | asked by MainWindow.ApplyClusterBandFilterMode < MainWindow.ToggleClusterLiveScale"),
                                       what + "the diary says why: " + diary);
                        }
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
