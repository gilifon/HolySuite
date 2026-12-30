using System;
using System.Collections;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HolyLogger.Pictures
{
    // What every picture needs: a HolyLogger with invented settings in a folder of its own, no network and no radio,
    // and a way to draw a window into a file. It stops at once if anything of it points to the operator's own files.
    //
    // The scenes reach into the program by the NAMES of its fields and methods. When one is renamed the scene stops
    // with that name, and update-website.ps1 keeps the old picture and says so: never a wrong picture in silence.
    static class Stage
    {
        public const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        public static readonly Assembly Holy = typeof(DataAccess).Assembly;
        // The clock of every picture. The same each time, so that two pictures differ only where the program does.
        public static readonly DateTime Now = new DateTime(2026, 12, 30, 9, 22, 13, DateTimeKind.Utc);
        public static string Out, Data;
        public static ApplicationSettingsBase Settings;
        public static Application App;

        public static void Say(string s) { File.AppendAllText(Path.Combine(Out, "said.txt"), s + "\r\n"); }
        public static string[] Lines(string name) { return File.ReadAllLines(Path.Combine(Data, name)).Where(l => l.Trim().Length > 0).ToArray(); }
        public static void Set(string name, object value) { Settings[name] = value; }

        public static void Open(string sandbox)
        {
            Action<string, string> mine = (path, what) =>
            {
                if (!path.StartsWith(sandbox, StringComparison.OrdinalIgnoreCase)) throw new Exception(what + " is not in the sandbox: nothing was done");
            };
            mine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalAppData");
            mine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AppData");
            System.Net.WebRequest.DefaultWebProxy = new System.Net.WebProxy("http://127.0.0.1:1");   // nothing reaches the network
            mine(Holy.GetType("HolyLogger.Log").GetProperty("FilePath", Any).GetValue(null).ToString(), "holylogger.log");

            Settings = (ApplicationSettingsBase)Holy.GetType("HolyLogger.Properties.Settings").GetProperty("Default", Any).GetValue(null);
            foreach (string n in new[] { "my_callsign", "PersonalInfoCallsign", "Operator" }) Set(n, "4Z5SL");
            foreach (string n in new[] { "UpdateSettings", "EnableOmniRigCAT", "isAutoCheckUpdates", "ClusterActive", "ShowClusterWindowOption", "ClusterMapEnabled", "CwKeyerWindowWasOpen",
                                         "OpenCwKeyerOnCw", "ShowOnTheAir", "ShowPhotoFromQRZ", "EnableUDPClient", "EnableHolyClusterUDP", "EnableN1MMUDPClient", "RotatorEnabled", "MapAutoZoom" }) Set(n, false);
            Set("my_locator", "KM72OR"); Set("my_square", "K07YZ"); Set("qrz_username", "demo"); Set("qrz_password", "demo");

            var dal = DataAccess.GetInstance();
            mine((string)typeof(DataAccess).GetField("dbPath", Any).GetValue(dal), "The log");
            long id = dal.CreateLog("Main Log", "", "4Z5SL", null);
            dal.ActiveLogId = id; Set("ActiveLogId", id);
            Settings.Save();

            typeof(Application).GetField("_resourceAssembly", Any).SetValue(null, Holy);
            App = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (string d in new[] { "Themes/Controls.xaml", "Themes/ConfirmationColumns.xaml" })
                App.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/HolyLogger;component/" + d) });
            App.Resources["Settings"] = Activator.CreateInstance(Settings.GetType(), true);
            Holy.GetType("HolyLogger.ThemeManager").GetMethod("Apply", new[] { typeof(string) }).Invoke(null, new object[] { "light" });
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(App.Dispatcher));
        }

        public static void Rest(int ms)
        {
            var end = DateTime.Now.AddMilliseconds(ms);
            do { App.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.ApplicationIdle); Thread.Sleep(10); } while (DateTime.Now < end);
        }

        public static IEnumerable<DependencyObject> All(DependencyObject d)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var c = VisualTreeHelper.GetChild(d, i);
                yield return c;
                foreach (var x in All(c)) yield return x;
            }
        }

        // Twice the size on the screen, so it stays sharp on a telephone and when it is opened big.
        public static RenderTargetBitmap Draw(Visual v, double w, double h)
        {
            var b = new RenderTargetBitmap((int)Math.Ceiling(w * 2), (int)Math.Ceiling(h * 2), 192, 192, PixelFormats.Pbgra32);
            b.Render(v);
            return b;
        }
        public static void Save(BitmapSource b, string name)
        {
            var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b));
            using (var o = File.Create(Path.Combine(Out, name + ".png"))) e.Save(o);
            Say("picture " + name + " " + b.PixelWidth + "x" + b.PixelHeight);
        }
        public static void Save(FrameworkElement e, string name) { Save(Draw(e, e.ActualWidth, e.ActualHeight), name); }

        // Where something stands, in the picture's own pixels: for join.py.
        public static void Place(string name, FrameworkElement e, Visual window)
        {
            var p = e.TransformToAncestor(window).Transform(new Point());
            File.AppendAllText(Path.Combine(Out, "places.txt"), string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "{0} {1:0} {2:0} {3:0} {4:0}\r\n", name, p.X * 2, p.Y * 2, e.ActualWidth * 2, e.ActualHeight * 2));
        }

        public static FieldInfo Field(Type t, string name)
        {
            for (var x = t; x != null; x = x.BaseType) { var f = x.GetField(name, Any | BindingFlags.DeclaredOnly); if (f != null) return f; }
            throw new Exception(t.Name + " has no field " + name + " any more");
        }
        public static object Get(object o, string name) { return Field(o as Type ?? o.GetType(), name).GetValue(o is Type ? null : o); }
        public static T Get<T>(object o, string name) where T : class
        {
            var v = Get(o, name);
            return v as T ?? throw new Exception(name + " is " + (v == null ? "empty" : v.GetType().Name) + ", not " + typeof(T).Name);
        }
        public static void Put(object o, string name, object value) { Field(o as Type ?? o.GetType(), name).SetValue(o is Type ? null : o, value); }
        public static object Call(object o, string name, params object[] a)
        {
            var t = o as Type ?? o.GetType();
            var m = t.GetMethods(Any).FirstOrDefault(x => x.Name == name && x.GetParameters().Length == a.Length);
            if (m == null) throw new Exception(t.Name + " has no " + name + " with " + a.Length + " parameters any more");
            return m.Invoke(o is Type ? null : o, a);
        }
    }
}
