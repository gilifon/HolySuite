using System;
using System.Collections.Generic;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using HolyLogger.ToolsUserControls;

namespace HolyLogger.Tests
{
    // THE MAP PAGES. The map window shows a web page that the program writes itself. These tests ask
    // the real MapUserControl for each of its four pages, with fixed inputs, and look at the text.
    //
    // The control is made but never shown, and the page is never loaded into its browser: the file
    // name it is given is one the browser step cannot use, so the work stops right after the page
    // is written. Nothing appears on screen.
    //
    // SAME PAGE BEFORE AND AFTER A CHANGE (the "golden" check): set HOLY_MAP_GOLDEN to a folder. The
    // first run writes every page there; every later run must produce exactly the same bytes.
    //   1. run with the old code   -> the pages are written
    //   2. change the code
    //   3. run again               -> any difference fails the test
    // Speed: HolyLogger.Tests.exe --map-time   and   --map-first   (see Time and First below).
    public static class MapPageRig
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly Type T = typeof(MapUserControl);
        static readonly string WorkDir = Path.Combine(Path.GetTempPath(), "HolyLoggerMapTest-" + Guid.NewGuid().ToString("N"));
        static MapUserControl _map;
        static ApplicationSettingsBase _settings;

        public sealed class Case
        {
            public string Name, Page;                       // Page: ClusterFlat, ClusterPolar, Flat, Polar
            public string Unit = "KM"; public bool DayNight = true, BlackWhite, AutoZoom = true, Is4X;
            public double Margin = 1.15; public int Radius = 3500;
            public double Lat = 52.5, Lon = 13.0; public double? Azimuth, HomeLat, HomeLon, SpotterLat, SpotterLon;
            public List<ClusterSpotInfo> Spots = new List<ClusterSpotInfo>();
            public string Culture;
        }

        static List<ClusterSpotInfo> ThreeSpots()
        {
            return new List<ClusterSpotInfo>
            {
                new ClusterSpotInfo { Lat = 41.7, Lon = -72.7, Callsign = "W1AW", Freq = "14.025", Mode = "CW", Color = "#DC2828", Band = "20", IsOnFrequency = true },
                new ClusterSpotInfo { Lat = 35.68, Lon = 139.69, SpotterLat = 48.85, SpotterLon = 2.35, Callsign = "JA1\"X\\Y", Freq = "7.074", Mode = "FT8", Color = null, Band = "40" },
                new ClusterSpotInfo { Lat = -33.87, Lon = 151.21, SpotterLat = 32.08, SpotterLon = 34.78, Callsign = "VK2/4X1AB/P", Freq = "28.495", Mode = "SSB", Color = "#00AA00", Band = "10" },
            };
        }

        public static List<Case> Cases()
        {
            var list = new List<Case>();
            foreach (string page in new[] { "ClusterFlat", "ClusterPolar" })
            {
                list.Add(new Case { Name = page + "-empty", Page = page, HomeLat = 32.5, HomeLon = 35.0 });
                list.Add(new Case { Name = page + "-spots-miles", Page = page, HomeLat = 32.5, HomeLon = 35.0, Spots = ThreeSpots(), Unit = "Miles", DayNight = false, BlackWhite = true, AutoZoom = false, Margin = 1.5, Radius = 20000 });
                list.Add(new Case { Name = page + "-bad-margin", Page = page, HomeLat = -41.29, HomeLon = 174.78, Spots = ThreeSpots(), Margin = 3.0, Radius = 100 });
                list.Add(new Case { Name = page + "-german", Page = page, HomeLat = 32.5123, HomeLon = 35.0456, Spots = ThreeSpots(), Margin = 1.25, Radius = 7500, Culture = "de-DE" });
            }
            list.Add(new Case { Name = "ClusterFlat-4X", Page = "ClusterFlat", HomeLat = 32.08, HomeLon = 34.78, Spots = ThreeSpots(), Is4X = true, Radius = 500 });
            foreach (string page in new[] { "Flat", "Polar" })
            {
                list.Add(new Case { Name = page + "-plain", Page = page });
                list.Add(new Case { Name = page + "-all-miles", Page = page, Azimuth = 370.456, HomeLat = 32.5, HomeLon = 35.0, SpotterLat = 48.85, SpotterLon = 2.35, Unit = "Miles", Margin = 1.3, Radius = 1000, BlackWhite = true });
                list.Add(new Case { Name = page + "-negative-azimuth", Page = page, Lat = -33.87, Lon = 151.21, Azimuth = -45, HomeLat = 32.5, HomeLon = 35.0, Radius = 20000 });
                list.Add(new Case { Name = page + "-german", Page = page, Lat = 35.68, Lon = 139.69, Azimuth = 59.5, HomeLat = 32.5123, HomeLon = 35.0456, Margin = 1.25, Radius = 7500, Culture = "de-DE" });
            }
            return list;
        }

        static void Ready()
        {
            Directory.CreateDirectory(WorkDir);   // every time: CleanUp removes it between tests
            if (_map != null) return;
            Type st = T.Assembly.GetType("HolyLogger.Properties.Settings");
            _settings = (ApplicationSettingsBase)st.GetProperty("Default", Any).GetValue(null);
            _map = new MapUserControl();
        }

        static void Set(string field, object value) { T.GetField(field, Any).SetValue(_map, value); }

        // Asks the real control for one page. For the two cluster pages the control writes the page to
        // a file and then loads it; here the file name is one that can be written but not loaded, so
        // the page is read back from the file and the browser is never touched.
        public static string Build(Case c)
        {
            Ready();
            var before = System.Threading.Thread.CurrentThread.CurrentCulture;
            if (c.Culture != null) System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo(c.Culture);
            try
            {
                Apply(c);
                if (c.Page == "Flat" || c.Page == "Polar")
                    return (string)Invoke(c.Page == "Flat" ? "BuildFlatMapHtml" : "BuildPolarMapHtml", PageArgs(c));

                string file = "page-" + Guid.NewGuid().ToString("N") + ".html";   // relative: writable, not loadable
                string old = Directory.GetCurrentDirectory();
                Directory.SetCurrentDirectory(WorkDir);
                try
                {
                    Set("_tempMapFile", file);
                    try { Invoke("RenderClusterMap"); }
                    catch (UriFormatException) { }                                 // the browser step, refused
                    return File.ReadAllText(Path.Combine(WorkDir, file), Encoding.UTF8);
                }
                finally { Directory.SetCurrentDirectory(old); }
            }
            finally { System.Threading.Thread.CurrentThread.CurrentCulture = before; }
        }

        static void Apply(Case c)
        {
            _settings["MapDistanceUnit"] = c.Unit;
            _settings["MapShowDayNight"] = c.DayNight;
            _settings["MapBlackWhite"] = c.BlackWhite;
            _settings["MapAutoZoom"] = c.AutoZoom;
            _settings["MapAutoFitMargin"] = c.Margin;
            Set("_is4X", c.Is4X);
            Set("_isPolar", c.Page == "ClusterPolar");
            Set("_clusterSpots", c.Spots);
            Set("_clusterHomeLat", c.HomeLat ?? 0.0);
            Set("_clusterHomeLon", c.HomeLon ?? 0.0);
            Set("_currentRadiusKm", c.Radius);
        }

        static object[] PageArgs(Case c)
        {
            return new object[] { c.Lat, c.Lon, c.Radius, c.Azimuth, c.HomeLat, c.HomeLon, c.Margin, c.SpotterLat, c.SpotterLon };
        }

        static object Invoke(string method, params object[] args)
        {
            MethodInfo m = T.GetMethods(Any).First(x => x.Name == method && x.GetParameters().Length == args.Length);
            try { return m.Invoke(_map, args); }
            catch (TargetInvocationException ex) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException ?? ex).Throw(); throw; }
        }

        public static void CleanUp()
        {
            try { if (Directory.Exists(WorkDir)) Directory.Delete(WorkDir, true); } catch { }
        }

        // ---- SPEED ---------------------------------------------------------------------------------
        // One call of each page, timed the same way whatever the code inside looks like. For the two
        // cluster pages the file name points into a folder that does not exist, so the page is built
        // and the write is refused at once: the time is the building, not the disk or the browser.
        static Action Timed(Case c)
        {
            Ready();
            Apply(c);
            if (c.Page == "Flat" || c.Page == "Polar")
            {
                MethodInfo m = T.GetMethods(Any).First(x => x.Name == (c.Page == "Flat" ? "BuildFlatMapHtml" : "BuildPolarMapHtml"));
                object[] args = PageArgs(c);
                return () => m.Invoke(_map, args);
            }
            MethodInfo r = T.GetMethods(Any).First(x => x.Name == "RenderClusterMap" && x.GetParameters().Length == 0);
            Set("_tempMapFile", Path.Combine(WorkDir, "no-such-folder", "page.html"));
            return () => { try { r.Invoke(_map, null); } catch (TargetInvocationException) { } };
        }

        static Case Typical(string page)
        {
            return new Case { Name = page, Page = page, Azimuth = 59.5, HomeLat = 32.5, HomeLon = 35.0, SpotterLat = 48.85, SpotterLon = 2.35, Spots = Many(60) };
        }
        static List<ClusterSpotInfo> Many(int n)
        {
            var list = new List<ClusterSpotInfo>();
            for (int i = 0; i < n; i++)
                list.Add(new ClusterSpotInfo { Lat = -60 + i * 2, Lon = -170 + i * 5.5, SpotterLat = 40 + (i % 9), SpotterLon = 10 + (i % 13), Callsign = "K" + (i % 10) + "ABC", Freq = "14." + (i * 7).ToString("000"), Mode = "CW", Color = "#DC2828", Band = "20" });
            return list;
        }

        // The very first call of each page in a new process, in microseconds.
        //   --map-first          all four pages, straight after the control is made
        //   --map-first-flat     the two flat pages, 400 ms after the control is made (as in the program,
        //   --map-first-polar    where the first draw comes a moment after the window is built)
        public static int First(string which)
        {
            Type st = T.Assembly.GetType("HolyLogger.Properties.Settings");
            var settings = (ApplicationSettingsBase)st.GetProperty("Default", Any).GetValue(null);
            string[] pages = { "ClusterFlat", "ClusterPolar", "Flat", "Polar" };
            if (which == "flat") { settings["MapUsePolar"] = false; pages = new[] { "ClusterFlat", "Flat" }; }
            if (which == "polar") { settings["MapUsePolar"] = true; pages = new[] { "ClusterPolar", "Polar" }; }
            Ready();
            if (which != null) System.Threading.Thread.Sleep(400);
            foreach (string page in pages)
            {
                Action a = Timed(Typical(page));
                // HOLY_GC_FIRST=1: clean the memory before the call, so no clean-up lands inside it
                if (Environment.GetEnvironmentVariable("HOLY_GC_FIRST") == "1") { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); }
                int g0 = GC.CollectionCount(0), g2 = GC.CollectionCount(2);
                var sw = Stopwatch.StartNew(); a(); sw.Stop();
                int d0 = GC.CollectionCount(0) - g0, d2 = GC.CollectionCount(2) - g2;
                var sw2 = Stopwatch.StartNew(); a(); sw2.Stop();
                Console.WriteLine("FIRST " + page + " " + (sw.Elapsed.TotalMilliseconds * 1000).ToString("0")
                    + " gc0 " + d0 + " gc2 " + d2 + " second " + (sw2.Elapsed.TotalMilliseconds * 1000).ToString("0"));
            }
            CleanUp();
            return 0;
        }

        // Where the first Polar page's time goes, 400 ms after the control is made and after one
        // cluster page: each step on its own, in microseconds, with the memory clean-ups it caused.
        public static int PolarSteps()
        {
            Type st = T.Assembly.GetType("HolyLogger.Properties.Settings");
            var settings = (ApplicationSettingsBase)st.GetProperty("Default", Any).GetValue(null);
            settings["MapUsePolar"] = true;
            Ready();
            System.Threading.Thread.Sleep(400);
            Action<string, Action> time = (what, a) =>
            {
                int g0 = GC.CollectionCount(0), g2 = GC.CollectionCount(2);
                var sw = Stopwatch.StartNew(); a(); sw.Stop();
                Console.WriteLine("STEP " + what + " " + (sw.Elapsed.TotalMilliseconds * 1000).ToString("0")
                    + " gc0 " + (GC.CollectionCount(0) - g0) + " gc2 " + (GC.CollectionCount(2) - g2));
            };
            time("ClusterPolar-first", Timed(Typical("ClusterPolar")));
            Type page = T.Assembly.GetType("HolyLogger.ToolsUserControls.MapPage");
            Type assets = T.Assembly.GetType("HolyLogger.ToolsUserControls.MapAssetProvider");
            foreach (string name in new[] { "D3ScriptTag", "CountryDataScriptTag" })
            {
                PropertyInfo p = assets.GetProperty(name, Any);
                time("asset-" + name, () => p.GetValue(null));
            }
            if (page != null)
            {
                PropertyInfo p = page.GetProperty("Polar", Any);
                time("page-Polar", () => p.GetValue(null));
            }
            Action polar = Timed(Typical("Polar"));
            time("Polar-first", polar);
            time("Polar-second", polar);
            time("Polar-third", polar);
            CleanUp();
            return 0;
        }

        // Where the first call's time goes: each one-time step on its own, in microseconds.
        public static int Parts()
        {
            Type page = T.Assembly.GetType("HolyLogger.ToolsUserControls.MapPage");
            Type assets = T.Assembly.GetType("HolyLogger.ToolsUserControls.MapAssetProvider");
            Action<string, Action> time = (what, a) =>
            {
                var sw = Stopwatch.StartNew(); a(); sw.Stop();
                Console.WriteLine("PART " + what + " " + (sw.Elapsed.TotalMilliseconds * 1000).ToString("0"));
            };
            if (page != null)
                foreach (string name in new[] { "ClusterFlat", "ClusterPolar", "Flat", "Polar" })
                {
                    PropertyInfo p = page.GetProperty(name, Any);
                    time("page-" + name, () => p.GetValue(null));
                }
            foreach (string name in new[] { "LeafletStyleTag", "CountryDataScriptTag", "LeafletScriptTag", "LeafletDefaultIconScriptTag", "D3ScriptTag" })
            {
                PropertyInfo p = assets.GetProperty(name, Any);
                time("asset-" + name, () => p.GetValue(null));
                time("again-" + name, () => p.GetValue(null));
            }
            return 0;
        }

        // Steady speed: the middle one of 15 batches of 200 calls, in microseconds per call.
        public static int Time()
        {
            try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.High; } catch { }
            foreach (string page in new[] { "ClusterFlat", "ClusterPolar", "Flat", "Polar" })
            {
                Action a = Timed(Typical(page));
                for (int i = 0; i < 300; i++) a();
                var batches = new List<double>();
                for (int b = 0; b < 15; b++)
                {
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    var sw = Stopwatch.StartNew();
                    for (int i = 0; i < 200; i++) a();
                    sw.Stop();
                    batches.Add(sw.Elapsed.TotalMilliseconds * 1000 / 200);
                }
                batches.Sort();
                Console.WriteLine("TIME " + page + " median " + batches[7].ToString("0.0") + " best " + batches[0].ToString("0.0"));
            }
            CleanUp();
            return 0;
        }
    }

    public static class MapPageTests
    {
        [Test] public static void Every_map_page_is_a_whole_page_with_its_values_in_it()
        {
            foreach (MapPageRig.Case c in MapPageRig.Cases())
            {
                string html = MapPageRig.Build(c);
                Check.True(html.StartsWith("<!DOCTYPE html>"), c.Name + " starts as a web page");
                Check.True(html.TrimEnd().EndsWith("</html>"), c.Name + " ends as a web page");
                Check.False(html.Contains("{{") && System.Text.RegularExpressions.Regex.IsMatch(html, @"\{\{[A-Za-z]\w*\}\}"), c.Name + " still has an unfilled {{name}} in it");
                Check.True(html.Length > 20000, c.Name + " is " + html.Length + " characters long");
                if (c.Spots.Count > 0 && c.Page.StartsWith("Cluster"))
                {
                    Check.True(html.Contains("\"cs\":\"W1AW\""), c.Name + " holds the spot W1AW");
                    Check.True(html.Contains("JA1\\\"X\\\\Y"), c.Name + " holds the awkward callsign, escaped");
                }
                if (c.Culture == "de-DE")
                    Check.False(html.Contains("32,5123") || html.Contains("35,0456"), c.Name + " wrote a number with a comma");
            }
            MapPageRig.CleanUp();
        }

        [Test] public static void Map_pages_are_the_same_bytes_as_the_golden_copies()
        {
            string dir = Environment.GetEnvironmentVariable("HOLY_MAP_GOLDEN");
            if (string.IsNullOrWhiteSpace(dir)) { Console.WriteLine("      (skipped: HOLY_MAP_GOLDEN is not set)"); return; }
            Directory.CreateDirectory(dir);

            int written = 0, compared = 0;
            var different = new List<string>();
            foreach (MapPageRig.Case c in MapPageRig.Cases())
            {
                byte[] now = Encoding.UTF8.GetBytes(MapPageRig.Build(c));
                string file = Path.Combine(dir, c.Name + ".html");
                if (!File.Exists(file)) { File.WriteAllBytes(file, now); written++; continue; }
                byte[] golden = File.ReadAllBytes(file);
                compared++;
                if (!golden.SequenceEqual(now))
                {
                    int at = 0; while (at < golden.Length && at < now.Length && golden[at] == now[at]) at++;
                    File.WriteAllBytes(Path.Combine(dir, c.Name + ".DIFFERENT.html"), now);
                    different.Add(c.Name + " (first difference at byte " + at + " of " + golden.Length + "/" + now.Length + ")");
                }
            }
            MapPageRig.CleanUp();
            Console.WriteLine("      golden pages: " + written + " written, " + compared + " compared");
            Check.True(different.Count == 0, "pages that changed: " + string.Join("; ", different));
        }
    }
}
