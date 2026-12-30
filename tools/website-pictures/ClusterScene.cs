using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using HolyParser;
using static HolyLogger.Pictures.Stage;

namespace HolyLogger.Pictures
{
    // The Cluster with invented spots, and the Radio Control Panel. The program's own rules give every colour and
    // frame: from a small log, one LoTW list, two alerts and one certificate, all invented here.
    static class ClusterScene
    {
        static readonly Type T = typeof(MainWindow);
        static object M;

        public static void Small()
        {
            var w = Cluster(796, 512, "spots-short.txt"); Save(w, "cluster");
            Panel(true);
        }

        // As the Factory Layout puts them: the Cluster as wide as its table needs, the panel at its left.
        public static void Tall()
        {
            var w = Cluster(900, 802, "spots-long.txt");
            for (int i = 0; i < 2; i++) { w.Width = (double)Call(M, "ClusterWidthToSpaceWeatherBox"); Rest(500); }
            w.Height = 802; Mark(); Rest(500);
            Save(w, "cluster");
            Panel(false);
        }

        static void Panel(bool split)
        {
            var p = new RadioControlPanelWindow((MainWindow)M); p.Show(); Rest(300);
            p.ShowRigState(true, 14025.0, "CW", false);
            if (split) p.ShowSplit(true, true, true, 2, 14027.0); else p.ShowSplit(true, true, false, 1, 0);
            Rest(400);
            Save(p, "panel");
        }

        static void Mark() { Call(M, "UpdateClusterActiveBandIndicatorPosition"); Call(M, "UpdateClusterFrequencyHighlight"); }

        static Window Cluster(double width, double height, string spots)
        {
            Set("ClusterLiveScaleOn", false); Set("ClusterUseActiveBand", false); Set("ClusterOnlyAlerts", false); Set("ClusterLotwOnly", false);
            Set("ClusterEnabledBands", "160,80,60,40,30,20,17,15,12,10,6"); Set("ClusterEnabledModes", "CW,SSB,DIGI,FT8");
            Set("ClusterBandFilterMode", "PreSelected"); Set("ClusterPreferredBandMode", "PreSelected"); Set("ClusterFourMetersAdded", true);
            Set("ClusterAlertCallsigns", "K5HOLY,VK9HOLY"); Set("ClusterAlertDxpedition", true); Set("ClusterLastMinutesFilter", 15);
            Set("LotwConfirmedEntities", "Germany|Italy|Spain|England|Fed. Rep. of Germany|United States|United States of America|France|Sweden|Finland|Greece");
            Set("ClusterCountryColumnWidth", 172.0); Set("ClusterColWidthSpotter", 96.0); Set("ClusterColWidthFreq", 72.0); Set("ClusterColWidthComment", 175.0); Set("ClusterColWidthDX", 118.0);
            Set("ClusterColWidthsByHand", "DX=112;Entity=190;Country=190;Spotter=104;Comment=178");
            Set("ClusterWindowWidth", width); Set("ClusterWindowHeight", height); Set("ClusterWindowLeft", 40.0); Set("ClusterWindowTop", 40.0);

            // The Cluster belongs to the main window. One is made without running it, with only the parts the Cluster asks for.
            M = FormatterServices.GetUninitializedObject(T); GC.SuppressFinalize(M);
            typeof(DispatcherObject).GetField("_dispatcher", Any).SetValue(M, Dispatcher.CurrentDispatcher);
            var own = T.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly);
            foreach (var f in own)
            {
                var t = f.FieldType;
                bool list = typeof(IEnumerable).IsAssignableFrom(t) && t != typeof(string) && !typeof(DependencyObject).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) != null;
                bool box = t == typeof(TextBox) || t == typeof(ComboBox) || (t == typeof(TextBlock) && !f.Name.StartsWith("cluster") && !f.Name.StartsWith("_prop"));
                if ((list || box) && f.GetValue(M) == null) f.SetValue(M, Activator.CreateInstance(t));
            }
            Action<string, string> text = (n, v) => { var o = Get(M, n); o.GetType().GetProperty("Text").SetValue(o, v); };
            text("TB_MyCallsign", "4Z5SL"); text("TB_Band", "20M"); text("TB_Frequency", "14.025");
            Put(M, "clusterLatestPerCallsignOn", true); Put(M, "clusterAlertsOn", true); Put(M, "clusterWorkedCountries", null);
            foreach (var f in own) if (f.Name.StartsWith("_clusterAlert") && !f.FieldType.IsValueType && !f.IsInitOnly) f.SetValue(M, null);

            // What was worked before.
            var p = T.GetProperty("Qsos", Any);
            var log = (IList)Activator.CreateInstance(p != null ? p.PropertyType : Field(T, "Qsos").FieldType);
            foreach (string l in Lines("worked-before.txt")) { var q = l.Split(','); log.Add(new QSO { DXCall = q[0], Band = q[1], Mode = q[2], Date = "20240501", Time = "100000", MyCall = "4Z5SL" }); }
            if (p != null) p.SetValue(M, log); else Put(M, "Qsos", log);

            var homes = Holy.GetType("HolyLogger.SpotHome"); var known = (IDictionary)Get(homes, "Known"); var info = homes.GetNestedType("Info", Any);
            foreach (string kv in new[] { "K5HOLY=TX", "W1HOLY=MA", "N6HOLY=CA" })
            {
                var i = Activator.CreateInstance(info, true); var state = info.GetProperty("State", Any);
                if (state != null) state.SetValue(i, kv.Split('=')[1]); else Put(i, "State", kv.Split('=')[1]);
                known[kv.Split('=')[0]] = i;
            }
            var lotw = Get<HashSet<string>>(Holy.GetType("HolyLogger.LotwUserService"), "_users");
            foreach (string c in new[] { "DL7HOLY", "JA1HOLY", "K5HOLY", "3B8HOLY" }) lotw.Add(c);

            // DL7HOLY is missing for a certificate.
            var watch = typeof(CertificateWatch); object countries = null;
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type t = null; try { t = a.GetTypes().FirstOrDefault(x => x.Name == "CountryLookup"); } catch (ReflectionTypeLoadException) { }
                if (t == null) continue;
                var s = t.GetProperty("Shared", Any); countries = s != null ? s.GetValue(null) : Get(t, "Shared"); break;
            }
            if (countries == null) throw new Exception("There is no CountryLookup any more");
            var need = new CertificateWatch.Need { Id = "x", Name = "DXCC CW" };
            need.Countries.Add((string)Call(watch, "CountryKey", "DL7HOLY", Call(countries, "Resolve", "DL7HOLY")));
            Put(watch, "_needs", new List<CertificateWatch.Need> { need }); Put(watch, "_loadedFor", CertificateWatch.ActiveLogId());

            // No connection: the feed counts as connected, and the numbers of the sun are given here.
            Put(M, "clusterWebSocketCts", new CancellationTokenSource());
            var sun = Holy.GetType("HolyLogger.SolarDataService"); Put(sun, "_reading", 1);
            Call(M, "GenerateNewClusterWindow"); var w = Get<Window>(M, "clusterWindow"); Rest(800);
            var r = Activator.CreateInstance(sun.GetNestedType("Reading", Any));
            Put(r, "AIndex", (double?)6); Put(r, "KIndex", (double?)2); Put(r, "Sfi", (double?)148); Put(r, "ReadAtUtc", (DateTime?)DateTime.UtcNow);
            Call(M, "ShowPropagation", r);

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); var js = new List<string>();
            foreach (string l in Lines(spots))
            {
                var q = l.Split(',');
                js.Add("{\"dx_callsign\":\"" + q[0] + "\",\"freq\":" + q[1] + ",\"band\":\"" + q[2] + "\",\"mode\":\"" + q[3] + "\",\"spotter_callsign\":\"" + q[4] + "\",\"comment\":\"" + q[5]
                     + "\",\"time\":" + (now - 60 * int.Parse(q[6])) + ",\"type\":\"telnet\",\"is_dxpedition\":" + (q[7] == "1" ? "true" : "false") + "}");
            }
            js.Reverse();
            Call(M, "ApplyClusterPayload", "{\"spots\":[" + string.Join(",", js) + "]}", Get(M, "clusterVisibleSpots")); Rest(1000);
            if (Get<IList>(M, "clusterAllSpots").Count != js.Count) throw new Exception("The Cluster did not take the demo spots");
            // The number beside New Entity blinks when it grows: let it end, or it may be missing.
            Put(M, "_clusterNewCountryBlinkStopTime", DateTime.MinValue); Rest(1500);
            if (Get<TextBlock>(M, "clusterNewCountryCountText").Opacity < 1) throw new Exception("The number of new entities still blinks");
            // The spots are of "a few minutes ago"; the clock of the pictures says when that is.
            foreach (object spot in Get<IList>(M, "clusterAllSpots").Cast<object>().Concat(Get<IEnumerable>(M, "clusterVisibleSpots").Cast<object>()))
            {
                var call = (string)spot.GetType().GetProperty("DXCallsign").GetValue(spot);
                var q = Lines(spots).Select(l => l.Split(',')).First(x => x[0] == call);
                spot.GetType().GetProperty("TimeUtc").SetValue(spot, Now.AddMinutes(-int.Parse(q[6])).ToString("HH:mm"));
            }
            foreach (var g in All(w).OfType<DataGrid>()) g.Items.Refresh();
            Rest(200);
            Mark();
            foreach (var i in All(w).OfType<Image>()) if (i.Width == 16 && i.Height == 16) { i.Source = new BitmapImage(new Uri("pack://application:,,,/HolyLogger;component/Images/crown.png")); break; }
            Rest(800);
            return w;
        }
    }
}
