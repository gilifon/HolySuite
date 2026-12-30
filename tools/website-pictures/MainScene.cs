using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using HolyParser;
using static HolyLogger.Pictures.Stage;

namespace HolyLogger.Pictures
{
    // The main window, connected to a pretend radio on CW.
    // The program itself paints what the radio decides - the frequency, the band, the mode box, the radio's name.
    // (Painted by hand here once, the mode box stayed a drop-down on the website after the program had changed.)
    static class MainScene
    {
        static readonly Type T = typeof(MainWindow);
        static MainWindow M;

        // The picture at the top of the page.
        public static void Front() { Build(1031, 664, "log-short.txt", 14010015, "20"); Picture("main"); Map("#2C4ED3"); }

        // "A closer look": DL in the callsign box with the list of callsigns, and a text in the CW keyer.
        public static void Tour()
        {
            Build(1060, 590, "log-short.txt", 14010015, "20");
            var index = Activator.CreateInstance(Field(T, "callsignIndex").FieldType, true);
            foreach (string c in Lines("calls.txt")) Call(index, "Add", c.Trim());
            Put(M, "callsignIndex", index);
            var net = Get<Image>(M, "QRZBtn"); var source = net.Source; double opacity = net.Opacity;
            Call(M, "ApplyCallsignSuggestionsEnabled", true);
            Get<TextBox>(M, "TB_DXCallsign").Text = "DL"; Rest(50);
            Call(M, "UpdateCallsignSuggestions");
            var pop = Get<Popup>(M, "CallsignSuggestionsPopup"); pop.IsOpen = true; Rest(50);
            Save((FrameworkElement)pop.Child, "list"); pop.IsOpen = false;
            net.Source = source; net.Opacity = opacity;
            KeyerText("UR 5NN TU");
            Picture("main");
            // The arrows on the page point to these. join.py says when one of them has moved.
            foreach (string n in new[] { "SMeter", "PlayCommandsBorder", "TB_DXCallsign", "CwLiteKeyerHost", "MapPinArea" }) Place(n, Get<FrameworkElement>(M, n), M);
            Map("#2C4ED3");
        }

        // The window in the middle of the Factory Layout, and the menu of the layouts.
        public static void Layout() { Build(1031, 802, "log-long.txt", 14025000, "20"); Picture("main"); Map("#2C4ED3"); Menu(); }

        static void Build(double w, double h, string log, long hz, string wpm)
        {
            Set("Frequency", (hz / 1e6).ToString("0.000000", CultureInfo.InvariantCulture)); Set("ShowTitleClock", true); Settings.Save();
            M = new MainWindow { Width = w, Height = h };
            // Without its start-up work: no radio is looked for, nothing is downloaded, no message opens.
            M.Loaded -= (RoutedEventHandler)Delegate.CreateDelegate(typeof(RoutedEventHandler), M, T.GetMethod("MainWindow_Loaded", Any));
            M.WindowStartupLocation = WindowStartupLocation.Manual; M.Left = 20; M.Top = 20;
            M.Show(); M.Width = w; M.Height = h; Rest(100);

            var p = T.GetProperty("Qsos", Any);
            var qsos = (IList)(p != null ? p.GetValue(M) : Get(M, "Qsos"));
            foreach (string l in Lines(log))
            {
                var z = l.Split(',');
                qsos.Add(new QSO { Date = z[0], Time = z[1], DXCall = z[2], Name = z[3], Country = z[4], Freq = z[5], Band = z[6], Mode = z[7], RST_RCVD = z[8], RST_SENT = z[9], MyCall = "4Z5SL" });
            }

            // The radio: the program's own Hamlib link, never started, with its answers written in.
            var engine = new HamlibEngine(new HamlibRadioSetup { Model = 1, Name = "FT-891", Port = "COM9" }, a => { });
            var link = engine.Link;
            Put(link, "_freq", hz); Put(link, "_mode", "CW"); Put(link, "_tx", 0); Put(link, "_split", 0); Put(link, "_canSplit", true); Put(link, "_realName", "FT-891");
            Put(link, "_lastGood", 1000000000L);   // it answered "just now", all the time
            SetMember("OmniRigEngine", engine); SetMember("Rig", new HamlibRig(link));
            Set("EnableOmniRigCAT", true);
            Call(M, "ShowRigParams"); Rest(100);
            if (Get<ComboBox>(M, "CB_Mode").IsHitTestVisible) throw new Exception("The program does not see the pretend radio");

            var meter = Get<Control>(M, "SMeter"); meter.Visibility = Visibility.Visible;
            Call(meter, "Show", Call(Holy.GetType("HolyLogger.SMeterRadio"), "For", "FT-891"), 65);
            foreach (string n in new[] { "TB_RSTSent", "TB_RSTRcvd" }) Get<ComboBox>(M, n).Text = "599";
            var sync = (Brush)new BrushConverter().ConvertFromString("#2E7D32");
            var flag = Get<Button>(M, "TitleSetupFlag"); flag.Tag = "Ready"; flag.Background = sync; flag.Visibility = Visibility.Visible;
            Get<Shape>(M, "SyncCloudShape").Fill = sync;
            Get<System.Windows.Shapes.Path>(M, "SyncCloudMark").Data = Geometry.Parse("M10,14.5 L13.5,17.6 L19.5,11");
            foreach (var c in Get<DataGrid>(M, "QSODataGrid").Columns)
                if (c.SortMemberPath == "Comment") c.Width = new DataGridLength(c.ActualWidth + 60);
            Rest(100);

            if (T.GetField("cwLiteKeyer", Any).GetValue(M) == null) Call(M, "BuildCwLiteKeyer");
            var k = Keyer; var kind = Get(k, "_breakIn").GetType();
            Get<DispatcherTimer>(k, "_pump").Stop();
            Call(k, "ShowBreakIn", Convert.ToInt32(kind.GetField("Semi", Any).GetValue(null)));
            _wpm = wpm; KeyerShown(); Rest(50); Call(M, "AlignCwBarToF8"); Rest(50);
            Call(M, "PlaceTitleMacroSet");
        }

        static void SetMember(string name, object value)
        {
            var p = T.GetProperty(name, Any);
            if (p != null) p.SetValue(M, value); else Put(M, name, value);
        }

        static string _wpm;
        static FrameworkElement Keyer { get { return Get<FrameworkElement>(M, "cwLiteKeyer"); } }
        static void KeyerShown()
        {
            Get<DispatcherTimer>(Keyer, "_pump").Stop(); Keyer.Visibility = Visibility.Visible;
            Get<TextBlock>(Keyer, "_wpmText").Text = _wpm; Get<FrameworkElement>(Keyer, "_wpmBox").Visibility = Visibility.Visible;
        }
        static void KeyerText(string text)
        {
            Get<TextBox>(Keyer, "_box").Text = text; KeyerShown();
            var over = Get<TextBlock>(Keyer, "_overlay"); over.Inlines.Clear(); over.Inlines.Add(new Run(text) { Foreground = Brushes.Black });
            Rest(50);
        }

        static void Picture(string name)
        {
            KeyerShown(); Rest(300);
            // The message buttons wait for a sound card and a radio that really answers.
            var row = Get<Border>(M, "PlayCommandsBorder"); row.IsEnabled = true; row.Opacity = 1;
            foreach (var b in All(row).OfType<Button>()) { b.IsEnabled = true; b.Opacity = 1; foreach (var x in All(b).OfType<FrameworkElement>()) x.Opacity = 1; }
            Get<FrameworkElement>(M, "QrzNoConnBadge").Visibility = Visibility.Collapsed; Get<FrameworkElement>(M, "QRZBtn").Effect = null;
            Get<Ellipse>(M, "NetworkFlag").Fill = new SolidColorBrush(Color.FromRgb(0, 255, 0));
            int n = Get<DataGrid>(M, "QSODataGrid").Items.Count;
            foreach (string t in new[] { "L_numOfQSO", "L_numOfDXCC" }) Get<TextBlock>(M, t).Text = n.ToString();
            Get<TextBlock>(M, "L_QSOCounter").Text = "1";
            KeyerShown(); M.UpdateLayout();
            // Last, with nothing running after it: the program's own timers would put the real time back.
            foreach (string t in new[] { "TP_Date", "TP_Time" }) { var box = Get(M, t); box.GetType().GetProperty("Value").SetValue(box, (DateTime?)Now); }
            var clock = Get<TextBlock>(M, "L_TitleClock"); clock.Visibility = Visibility.Visible; clock.Text = Now.ToString("HH:mm:ss") + " UTC";
            M.UpdateLayout();
            Save(Draw(M, M.Width, M.Height), name);
            Place("map", Get<FrameworkElement>(M, "MapPinArea"), M);
        }

        // The globe is a web page inside the window, and a page cannot be drawn with the window: it is written
        // to a file, a hidden browser draws it, and join.py puts it in its place.
        static void Map(string sea)
        {
            var page = Holy.GetType("HolyLogger.ToolsUserControls.MapPage"); var assets = Holy.GetType("HolyLogger.ToolsUserControls.MapAssetProvider");
            Func<string, string> asset = n => (string)assets.GetProperty(n, Any).GetValue(null);
            string html = (string)Call2(page.GetProperty("ClusterPolar", Any).GetValue(null), page, "Fill", new object[] { new[] { "background", sea, "radiusOptions", "<option value='20000' selected>20000 km</option>",
                "d3Script", asset("D3ScriptTag"), "countryData", asset("CountryDataScriptTag"), "homeLat", "32.73", "homeLon", "35.2", "radiusKm", "20000", "margin", "1.1", "useMiles", "false",
                "showDayNight", "true", "blackWhite", "false", "spots", File.ReadAllText(System.IO.Path.Combine(Data, "map-spots.js")), "autoZoom", "false" } });
            string antenna = (string)Call(Holy.GetType("HolyLogger.ToolsUserControls.MapUserControl"), "RotorLineScript", (double?)315, (double?)null, 0, false, "", 0);
            // Day and night on the globe go by the clock: the clock of the pictures.
            string clock = "<script>(function(){var D=Date,t=" + new DateTimeOffset(Now).ToUnixTimeMilliseconds() + ";window.Date=class extends D{constructor(...a){a.length?super(...a):super(t)}static now(){return t}}})()</script>";
            int head = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase); if (head < 0) throw new Exception("The page of the map has no head any more");
            html = html.Insert(head + 6, clock).Replace("</body>", "<script>" + antenna + "</script></body>");
            File.WriteAllText(System.IO.Path.Combine(Out, "map.html"), html, Encoding.UTF8);
        }
        static object Call2(object o, Type t, string name, object[] a) { return t.GetMethod(name, Any).Invoke(o, a); }

        // View > Window Layout. A menu does not open on the hidden desktop: its own lines stand in a menu that does.
        static void Menu()
        {
            var menu = Get<MenuItem>(M, "WindowLayoutMenuItem"); var lines = menu.Items.Cast<object>().ToList(); menu.Items.Clear();
            var shown = new ContextMenu { FontSize = menu.FontSize, PlacementTarget = M, StaysOpen = true };
            foreach (var r in M.Resources.Keys) shown.Resources[r] = M.Resources[r];
            foreach (var l in lines) shown.Items.Add(l);
            foreach (string n in new[] { "MyLayoutMenuItem", "MyLayout2MenuItem" }) { var i = Get<MenuItem>(M, n); i.IsEnabled = true; i.Tag = null; }
            Get<MenuItem>(M, "ResetWindowLayoutMenuItem").Tag = "WindowOpen";
            shown.IsOpen = true; Rest(300);
            Save(shown, "menu");
        }
    }
}
