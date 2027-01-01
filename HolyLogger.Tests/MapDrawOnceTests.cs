using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using HolyLogger.ToolsUserControls;

namespace HolyLogger.Tests
{
    // A SPOT IS DRAWN ONCE (his rule, 2027-01-01). The real round spots page in the real browser part of Windows, never shown
    // on the screen: opened, dragged, resized, zoomed and given new spots, with Auto Zoom off and on.
    // HOLY_MAP_PICTURE = a folder: the finished drawing of every step is written there, to compare old and new.
    public static class MapDrawOnceTests
    {
        const string Wipe = "overlaysG.selectAll('*').remove();";
        // The same sun for every run, so two drawings can be compared; and a count of the drawings.
        const string Helpers = @"<script>
var drawn = 0, began = 0;
function take() { var n = drawn; drawn = 0; return n; }
function timed(f) { take(); var t = performance.now(); f(); return take() + ' ' + Math.round(performance.now() - t); }
function mouse(type, x, y, on) { var e = document.createEvent('MouseEvents');
  e.initMouseEvent(type, true, true, window, 1, x, y, x, y, false, false, false, false, 0, null); on.dispatchEvent(e); }
function dragStart() { mouse('mousedown', 300, 300, document.getElementById('polar-svg')); }
function dragStep(x, y) { mouse('mousemove', x, y, window); }
function dragEnd() { mouse('mouseup', 300, 300, window); }
function picture() { return new XMLSerializer().serializeToString(document.getElementById('polar-svg')) + document.getElementById('radius-stack').innerHTML; }
function opened() { return window.openedSaid; }
function step(name) { return timed(function() {
  if (name === 'drag') dragStep(330, 320); else if (name === 'drag again') dragStep(345, 290);
  else if (name === 'new spot') updateClusterSpots(JSON.stringify(clusterSpots.concat([{c:[170,-40],sp:null,cs:'ZL1NEW',f:'14.01',m:'CW',k:'#DC2828',b:'20',of:0}])));
  else if (name === 'same place') updateClusterSpots(JSON.stringify(clusterSpots.slice(0)));
  else if (name === 'center') centerOnHome(); else if (name === 'radius') onRadiusChange(5000); else if (name === 'recenter') recenter();
  }); }
</script>";

        static List<ClusterSpotInfo> Spots(int count)
        {
            var random = new Random(7);
            var list = new List<ClusterSpotInfo>();
            for (int i = 0; i < count; i++)
                list.Add(new ClusterSpotInfo { Lat = random.NextDouble() * 110 - 50, Lon = random.NextDouble() * 300 - 150, SpotterLat = random.NextDouble() * 60, SpotterLon = random.NextDouble() * 60,
                                               Callsign = "K" + i + "AA", Freq = "14.0" + i, Mode = i % 2 == 0 ? "CW" : "FT8", Color = "#DC2828", Band = "20", IsOnFrequency = i == 3 });
            return list;
        }

        [Test] public static void Every_action_on_the_round_map_draws_the_spots_once()
        {
            var said = new List<string>();
            Exception error = null;
            string folder = Environment.GetEnvironmentVariable("HOLY_MAP_PICTURE");
            var t = new Thread(() =>
            {
                string file = Path.Combine(Path.GetTempPath(), "HolyMapOnce-" + Guid.NewGuid().ToString("N") + ".html");
                try
                {
                    foreach (bool auto in new[] { false, true })
                    {
                        string html = MapPageRig.Build(new MapPageRig.Case { Name = "once", Page = "ClusterPolar", HomeLat = 32.5, HomeLon = 35.0, Radius = 7500, AutoZoom = auto, Spots = Spots(300) });
                        Check.True(html.Split(new[] { Wipe }, StringSplitOptions.None).Length == 2, "the place where the drawing starts");
                        html = html.Replace(Wipe, "drawn++; " + Wipe)
                                   .Replace("<!DOCTYPE html>", "<!DOCTYPE html>\r\n<!-- saved from url=(0014)about:internet -->\r\n")   // or a page from the disk may not run scripts in this program
                                   .Replace("<head>", "<head>" + Helpers)
                                   .Replace("var centerLat = ", "began = performance.now(); var centerLat = ")
                                   .Replace("function getSolarPosition() {", "function getSolarPosition() { return { lat: -20, lon: 40 };")
                                   .Replace("function onRadiusChange(km) {", "window.openedSaid = take() + ' ' + Math.round(performance.now() - began);\nfunction onRadiusChange(km) {");
                        File.WriteAllText(file, html, System.Text.Encoding.UTF8);
                        using (var browser = new System.Windows.Forms.WebBrowser { ScriptErrorsSuppressed = true, ScrollBarsEnabled = false, Width = 900, Height = 700 })
                        {
                            var h = browser.Handle;
                            bool loaded = false;
                            browser.DocumentCompleted += (s, e) => { if (e.Url.IsFile) loaded = true; };
                            browser.Navigate(new Uri(file));
                            var clock = Stopwatch.StartNew();
                            while (!loaded && clock.ElapsedMilliseconds < 30000)
                            { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }

                            Action<string, object> note = (name, answer) =>
                            {
                                string key = (auto ? "auto zoom, " : "") + name;
                                said.Add(key + ": " + answer);
                                if (!string.IsNullOrEmpty(folder)) File.WriteAllText(Path.Combine(folder, key.Replace(", ", "-") + ".svg"), browser.Document.InvokeScript("picture") as string);
                            };
                            note("open", browser.Document.InvokeScript("opened"));
                            browser.Document.InvokeScript("dragStart");
                            foreach (string name in new[] { "drag", "drag again", "same place", "new spot", "center", "recenter" })
                                note(name, browser.Document.InvokeScript("step", new object[] { name }));
                            browser.Document.InvokeScript("dragEnd");
                            note("radius", browser.Document.InvokeScript("step", new object[] { "radius" }));
                            browser.Document.InvokeScript("take");
                            browser.Width = 1000;
                            for (int i = 0; i < 40; i++) { System.Windows.Forms.Application.DoEvents(); Thread.Sleep(5); }
                            note("resize", browser.Document.InvokeScript("take") + " 0");
                        }
                    }
                }
                catch (Exception ex) { error = ex; }
                finally { MapPageRig.CleanUp(); try { File.Delete(file); } catch (IOException) { } }
            });
            t.SetApartmentState(ApartmentState.STA); t.Start();
            Check.True(t.Join(120000), "it ended");
            if (error != null) throw new Exception(error.ToString());
            Console.WriteLine("  drawings and ms:  " + string.Join(" | ", said));
            Check.Equal(18, said.Count, "all the steps ran");
            foreach (string s in said)
                Check.Equal("1", s.Substring(s.LastIndexOf(": ", StringComparison.Ordinal) + 2).Split(' ')[0], s);
        }
    }
}
