using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using HolyParser;

namespace HolyLogger.Sim
{
    // A PRIVATE TEST COPY OF THE MAIN WINDOW, IN A SANDBOX.
    // Started only with USERPROFILE / LOCALAPPDATA / APPDATA pointing at a fake user folder, so the
    // log database, the settings and holylogger.log all live there. Radio control is switched off
    // before the window is built. It then does what an operator would do and checks the result.
    public static class Sim
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static string _fake, _report;
        static readonly List<string> Lines = new List<string>();
        static int _pass, _fail;
        static string _stage = "starting";
        static MainWindow _main;
        static DataAccess _dal;
        static readonly List<string> Dialogs = new List<string>();

        static void Say(string s)
        {
            lock (Lines) { Lines.Add(s); try { File.AppendAllText(_report, s + Environment.NewLine); } catch { } }
            Console.WriteLine(s);
        }
        static void Verify(string what, bool ok, string detail = "")
        {
            if (ok) _pass++; else _fail++;
            Say((ok ? "PASS  " : "FAIL  ") + "[" + _stage + "] " + what + (detail.Length > 0 ? "  (" + detail + ")" : ""));
        }
        static void Finish(int code)
        {
            Say("");
            Say("DIALOGS ANSWERED: " + Dialogs.Count);
            foreach (string d in Dialogs) Say("   " + d);
            Say("");
            Say(_pass + " passed, " + _fail + " failed.  exit " + code);
            Environment.Exit(code);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            _fake = Path.GetFullPath(args[0]);
            _report = args[1];
            try { File.Delete(_report); } catch { }

            // ---- 1. REFUSE TO RUN OUTSIDE THE SANDBOX --------------------------------------------
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string ad = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (!lad.StartsWith(_fake, StringComparison.OrdinalIgnoreCase) || !ad.StartsWith(_fake, StringComparison.OrdinalIgnoreCase))
            { Say("NOT SANDBOXED - stopped before touching anything. LocalAppData=" + lad); return 3; }
            if (HolyLogger.Log.FilePath == null || !HolyLogger.Log.FilePath.StartsWith(_fake, StringComparison.OrdinalIgnoreCase))
            { Say("NOT SANDBOXED - the log file would be " + HolyLogger.Log.FilePath); return 3; }

            string userConfig = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal).FilePath;
            if (!userConfig.StartsWith(_fake, StringComparison.OrdinalIgnoreCase))
            { Say("NOT SANDBOXED - the settings file would be " + userConfig); return 3; }
            Say("sandbox ok: " + lad);

            // hard stop, whatever happens
            var killer = new System.Threading.Thread(() =>
            {
                System.Threading.Thread.Sleep(240000);
                Say("TIMEOUT while: " + _stage);
                Finish(4);
            });
            killer.IsBackground = true; killer.Start();

            // ---- 2. SETTINGS: everything that reaches outside is switched off --------------------
            Type st = typeof(DataAccess).Assembly.GetType("HolyLogger.Properties.Settings");
            var settings = (ApplicationSettingsBase)st.GetProperty("Default", Any).GetValue(null);
            Action<string, object> set = (n, v) => { try { settings[n] = v; } catch (Exception ex) { Say("setting " + n + " not set: " + ex.Message); } };
            set("UpdateSettings", false);
            set("EnableOmniRigCAT", false);
            set("isAutoCheckUpdates", false);
            set("ClusterActive", false);
            set("ShowClusterWindowOption", false);
            set("ClusterMapEnabled", false);
            set("CwKeyerWindowWasOpen", false);
            set("OpenCwKeyerOnCw", false);
            set("ShowMapWindow", false);
            set("ShowOnTheAir", false);
            set("ShowPhotoFromQRZ", false);
            set("EnableUDPClient", false);
            set("EnableHolyClusterUDP", false);
            set("EnableN1MMUDPClient", false);
            set("my_callsign", "4X0TEST");
            set("PersonalInfoCallsign", "4X0TEST");
            set("Operator", "4X0TEST");
            set("my_locator", "KM72");
            set("IsFilterQSOs", true);

            // ---- 3. A THROWAWAY LOG ---------------------------------------------------------------
            _dal = DataAccess.GetInstance();
            string dbPath = (string)typeof(DataAccess).GetField("dbPath", Any).GetValue(_dal);
            if (!dbPath.StartsWith(_fake, StringComparison.OrdinalIgnoreCase))
            { Say("NOT SANDBOXED - the database would be " + dbPath); return 3; }
            Say("database: " + dbPath);

            long logA = _dal.CreateLog("Sim A", "", "4X0TEST", null);
            long logB = _dal.CreateLog("Sim B", "", "4X0TEST", null);
            _dal.ActiveLogId = logA;
            _dal.RunInTransaction(() =>
            {
                for (int i = 0; i < 300; i++) _dal.Insert(Q("K" + (i % 10) + "S" + i.ToString("000"), (10 + i / 60).ToString("00") + (i % 60).ToString("00") + "00"));
                for (int i = 0; i < 20; i++) _dal.Insert(Q("K" + (i % 10) + "S" + i.ToString("000"), (10 + i / 60).ToString("00") + (i % 60).ToString("00") + "30"));
            });
            _dal.ActiveLogId = logB;
            _dal.RunInTransaction(() => { for (int i = 0; i < 50; i++) _dal.Insert(Q("DL" + (i % 10) + "B" + i.ToString("00"), "09" + i.ToString("00") + "00", "40M")); });
            _dal.ActiveLogId = logA;
            set("ActiveLogId", logA);
            settings.Save();
            Say("seeded: log A " + _dal.GetQsoCountForLog(logA) + " QSOs (20 are duplicates), log B " + _dal.GetQsoCountForLog(logB));

            // ---- 4. THE APPLICATION AND THE REAL MAIN WINDOW -------------------------------------
            // "pack://application:,,,/Images/..." must mean HolyLogger's own pictures, not this test program's.
            typeof(Application).GetField("_resourceAssembly", Any).SetValue(null, typeof(DataAccess).Assembly);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (string dict in new[] { "Themes/Controls.xaml", "Themes/ConfirmationColumns.xaml" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/HolyLogger;component/" + dict) });
            app.Resources["Settings"] = Activator.CreateInstance(st, true);
            typeof(DataAccess).Assembly.GetType("HolyLogger.ThemeManager").GetMethod("Apply", new[] { typeof(string) }).Invoke(null, new object[] { "light" });

            app.DispatcherUnhandledException += (s, e) =>
            {
                Say("UNHANDLED on the UI thread while " + _stage + ": " + e.Exception);
                _fail++;
                e.Handled = true;
            };

            // answers every dialog the program opens, and writes down what it said
            var answer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(250) };
            answer.Tick += (s, e) => AnswerDialogs();
            answer.Start();

            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    _stage = "building the main window";
                    _main = new MainWindow();
                    _main.Show();
                    var hb = typeof(MainWindow).GetField("HeartbeatTimer", Any).GetValue(_main) as DispatcherTimer;
                    if (hb != null) hb.Stop();
                    Say("main window is up");
                    var _ = Scenario(logA, logB);
                }
                catch (Exception ex) { Say("FAILED to build the main window: " + ex); Finish(5); }
            }), DispatcherPriority.Normal);

            app.Run();
            return 0;
        }

        static QSO Q(string call, string time, string band = "20M")
        {
            return new QSO
            {
                MyCall = "4X0TEST", Operator = "4X0TEST", DXCall = call, Date = "20261203", Time = time, Band = band, Mode = "CW",
                Freq = band == "40M" ? "7.025" : "14.025", RST_RCVD = "599", RST_SENT = "599", Comment = "", SRX = "", STX = "", Name = ""
            };
        }

        // ------------------------------------------------------------------------------------------
        static T Field<T>(object o, string name) where T : class
        {
            FieldInfo f = o.GetType().GetField(name, Any);
            return f == null ? null : f.GetValue(o) as T;
        }
        static object Call(object o, string name, params object[] a)
        {
            MethodInfo m = o.GetType().GetMethods(Any).First(x => x.Name == name && x.GetParameters().Length == a.Length);
            return m.Invoke(o, a);
        }
        static int Handlers(ObservableCollection<QSO> c)
        {
            if (c == null) return 0;
            var f = typeof(ObservableCollection<QSO>).GetField("CollectionChanged", Any);
            var d = f.GetValue(c) as MulticastDelegate;
            return d == null ? 0 : d.GetInvocationList().Count(x => ReferenceEquals(x.Target, _main) && x.Method.Name == "Qsos_CollectionChanged");
        }
        static async Task<bool> Until(Func<bool> done, int ms)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < ms)
            {
                if (done()) return true;
                await Task.Delay(100);
            }
            return done();
        }
        static async Task Settle(int ms = 400)
        {
            await Task.Delay(ms);
            await _main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        }

        // The state every reload must leave behind.
        static void CheckScreen(int expected, string after)
        {
            var grid = Field<DataGrid>(_main, "QSODataGrid");
            var qsos = _main.Qsos;
            int inDb = _dal.GetQsoCountForLog(_dal.ActiveLogId);
            Verify(after + ": database holds " + expected, inDb == expected, "database " + inDb);
            Verify(after + ": the list holds what the database holds", qsos != null && qsos.Count == inDb, "list " + (qsos == null ? -1 : qsos.Count));
            Verify(after + ": the table shows that list", ReferenceEquals(grid.ItemsSource, qsos) && ReferenceEquals(_main.DataContext, qsos),
                   "table rows " + grid.Items.Count);
            Verify(after + ": the table has the same number of rows", grid.Items.Count == inDb, "rows " + grid.Items.Count);
            Verify(after + ": the list reports to the window exactly once", Handlers(qsos) == 1, "handlers " + Handlers(qsos));
            Verify(after + ": no callsign filter left over", _main.FilteredQsos == null);
            string shown = (string)(_main.GetType().GetProperty("NumOfQSOs", Any) != null ? _main.GetType().GetProperty("NumOfQSOs", Any).GetValue(_main) : null);
            Verify(after + ": the QSO count at the bottom is right", shown == inDb.ToString(), "shows " + shown);
            var sw = Field<Window>(_main, "searchWindow");
            if (sw != null && sw.IsLoaded)
            {
                var theirs = sw.GetType().GetField("_allQsos", Any).GetValue(sw);
                Verify(after + ": the Log Workshop looks at the same list", ReferenceEquals(theirs, qsos));
            }
        }

        static async Task Scenario(long logA, long logB)
        {
            try
            {
                await Settle(1500);

                _stage = "start";
                CheckScreen(320, "program start");

                // ---- open another log, and come back -------------------------------------------
                _stage = "open another log";
                var before = _main.Qsos;
                _main.SwitchActiveLog(logB);
                await Settle(800);
                CheckScreen(50, "log B opened");
                Verify("the old list no longer reports to the window", Handlers(before) == 0, "handlers " + Handlers(before));
                Verify("the table shows log B's callsigns", _main.Qsos.All(q => q.DXCall.StartsWith("DL")));
                _main.SwitchActiveLog(logA);
                await Settle(800);
                CheckScreen(320, "log A opened again");

                // ---- Log Workshop open from here on ---------------------------------------------
                _stage = "open the Log Workshop";
                Call(_main, "OpenSearchWindow", new object[] { null });
                await Settle(1200);
                var sw0 = Field<Window>(_main, "searchWindow");
                Verify("the Log Workshop opened", sw0 != null && sw0.IsLoaded);

                // ---- a callsign filter, then a reload --------------------------------------------
                _stage = "filter then reload";
                var box = Field<TextBox>(_main, "TB_DXCallsign");
                box.Text = "K5S005";
                await Until(() => _main.FilteredQsos != null, 4000);
                Say("      callsign typed: filter list " + (_main.FilteredQsos == null ? "not made" : _main.FilteredQsos.Count + " rows"));
                before = _main.Qsos;
                _main.ReloadActiveLogQsos();
                await Settle();
                CheckScreen(320, "reload with a callsign typed");
                Verify("the old list no longer reports to the window", Handlers(before) == 0);
                box.Text = "";
                await Settle(800);

                // ---- delete five QSOs, then Undo -------------------------------------------------
                _stage = "delete 5 then Undo";
                var five = _main.Qsos.Skip(40).Take(5).ToList();
                var fiveKeys = new HashSet<string>(five.Select(q => QSO.MatchKey(q)));
                Call(_main, "DeleteSelectedQsos", five);
                await Until(() => _dal.GetQsoCountForLog(logA) == 315 && _main.Qsos.Count == 315, 15000);
                await Settle();
                CheckScreen(315, "5 QSOs deleted");
                Verify("the 5 deleted QSOs are off the table", !_main.Qsos.Any(q => five.Contains(q)));
                before = _main.Qsos;
                Call(_main, "Btn_DeleteUndo_Click", null, null);
                await Until(() => _dal.GetQsoCountForLog(logA) == 320 && _main.Qsos.Count == 320, 15000);
                await Settle();
                CheckScreen(320, "Undo");
                Verify("the 5 QSOs are back on the table", fiveKeys.All(k => _main.Qsos.Any(q => QSO.MatchKey(q) == k)));
                Verify("the old list no longer reports to the window", Handlers(before) == 0);

                // ---- Remove Duplicates -----------------------------------------------------------
                _stage = "Remove Duplicates";
                before = _main.Qsos;
                Call(_main, "RemoveDuplicatesMenuItem_Click", null, null);
                await Until(() => _dal.GetQsoCountForLog(logA) == 300 && _main.Qsos.Count == 300, 30000);
                await Settle(800);
                CheckScreen(300, "duplicates removed");
                Verify("no duplicates are left on the table", DuplicateScan.Find(_main.Qsos).Count == 0);
                Verify("the table is a NEW list (not emptied and refilled)", !ReferenceEquals(before, _main.Qsos));
                Verify("the old list no longer reports to the window", Handlers(before) == 0);

                // ---- a QSO logged now lands on the table -----------------------------------------
                _stage = "a new QSO after the reloads";
                QSO fresh = _dal.Insert(Q("W1AW", "235900"));
                _main.Qsos.Insert(0, fresh);
                await Settle();
                var grid = Field<DataGrid>(_main, "QSODataGrid");
                Verify("a QSO added to the list shows on the table", grid.Items.Contains(fresh) && grid.Items.Count == 301, "rows " + grid.Items.Count);

                // ---- import an ADIF file ---------------------------------------------------------
                _stage = "import ADIF";
                string adif = Path.Combine(_fake, "sim-import.adi");
                var sb = new System.Text.StringBuilder("Sim import\r\n<adif_ver:5>3.1.4<eoh>\r\n");
                for (int i = 0; i < 10; i++)
                    sb.Append("<call:6>JA1S" + i.ToString("00") + "<qso_date:8>20261202<time_on:6>08" + i.ToString("00") + "00<band:3>15M<mode:2>CW<freq:6>21.025"
                              + "<rst_sent:3>599<rst_rcvd:3>599<station_callsign:7>4X0TEST<operator:7>4X0TEST<eor>\r\n");
                File.WriteAllText(adif, sb.ToString());
                before = _main.Qsos;
                var import = (Task)Call(_main, "ImportAdifFile", adif);
                bool imported = await Until(() => _dal.GetQsoCountForLog(_dal.ActiveLogId) == 311 && _main.Qsos.Count == 311, 45000);
                await Settle(1500);
                Say("      import finished: " + imported + ", active log " + _dal.ActiveLogId + " (A is " + logA + ")");
                CheckScreen(311, "10 QSOs imported");
                Verify("the imported callsigns are on the table", _main.Qsos.Count(q => q.DXCall.StartsWith("JA1S")) == 10);
                Verify("the old list no longer reports to the window", Handlers(before) == 0);

                _stage = "done";
                Finish(_fail == 0 ? 0 : 1);
            }
            catch (Exception ex)
            {
                Say("STOPPED while " + _stage + ": " + (ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex));
                Finish(2);
            }
        }

        // ------------------------------------------------------------------------------------------
        static string TextOf(DependencyObject root)
        {
            var parts = new List<string>();
            Collect(root, parts, 0);
            string all = string.Join(" | ", parts.Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Replace("\r", " ").Replace("\n", " ").Trim()).Distinct());
            return all.Length > 260 ? all.Substring(0, 260) + "..." : all;
        }
        static void Collect(DependencyObject o, List<string> parts, int depth)
        {
            if (o == null || depth > 30) return;
            var tb = o as TextBlock; if (tb != null && tb.IsVisible) parts.Add(tb.Text);
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(o);
            for (int i = 0; i < n; i++) Collect(System.Windows.Media.VisualTreeHelper.GetChild(o, i), parts, depth + 1);
        }
        static IEnumerable<ButtonBase> Buttons(DependencyObject o)
        {
            if (o == null) yield break;
            var b = o as ButtonBase; if (b != null && b.IsVisible && b.IsEnabled && !(b is ToggleButton) && !(b is RepeatButton)) yield return b;
            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(o);
            for (int i = 0; i < n; i++) foreach (var x in Buttons(System.Windows.Media.VisualTreeHelper.GetChild(o, i))) yield return x;
        }
        static readonly HashSet<Window> Answered = new HashSet<Window>();
        static readonly Dictionary<Window, int> Seen = new Dictionary<Window, int>();

        static void AnswerDialogs()
        {
            foreach (Window w in Application.Current.Windows.OfType<Window>().ToList())
            {
                if (w == _main || !w.IsLoaded || !w.IsVisible || Answered.Contains(w)) continue;
                string type = w.GetType().Name;
                if (type == "SearchWindow" || type == "StatisticsWindow" || type == "SplashWindow") continue;
                // only windows shown with ShowDialog are answered
                bool modal = (bool)typeof(Window).GetField("_showingAsDialog", Any).GetValue(w);
                if (!modal) { if (!Seen.ContainsKey(w)) { Seen[w] = 1; Say("      (window open, not a dialog: " + type + " \"" + w.Title + "\")"); } continue;}

                int ticks; Seen.TryGetValue(w, out ticks); Seen[w] = ticks + 1;
                if (ticks < 2) continue;                       // let it lay out and paint first

                var buttons = Buttons(w).ToList();
                ButtonBase pick = null;
                Func<string, ButtonBase> byText = t => buttons.FirstOrDefault(b => string.Equals(b.Content as string, t, StringComparison.OrdinalIgnoreCase));
                if (type == "HolyMessageBox" && w.Title == "Extra backup copy")
                    pick = buttons.FirstOrDefault(b => b.Name == "NoBtn");
                else if (type == "HolyMessageBox")
                    pick = buttons.FirstOrDefault(b => b.Name == "YesBtn") ?? buttons.FirstOrDefault(b => b.Name == "OkBtn");
                else if (w.Title == "Import ADIF")
                    pick = byText("Current log") ?? byText("Merge");
                else if (type == "DuplicatesWindow")
                    pick = buttons.FirstOrDefault(b => b.Name == "Btn_Delete") ?? buttons.FirstOrDefault(b => b.Name == "Btn_MergeAll");
                if (pick == null) pick = buttons.OfType<Button>().FirstOrDefault(b => b.IsDefault);

                string names = string.Join(", ", buttons.Select(b => (string.IsNullOrEmpty(b.Name) ? "?" : b.Name) + "=\"" + (b.Content is string ? (string)b.Content : TextOf(b)) + "\""));
                Answered.Add(w);
                if (pick == null)
                {
                    Dialogs.Add("[" + _stage + "] " + type + " \"" + w.Title + "\": NO BUTTON CHOSEN, closed. Buttons: " + names + " :: " + TextOf(w));
                    try { w.Close(); } catch { }
                    continue;
                }
                Dialogs.Add("[" + _stage + "] " + type + " \"" + w.Title + "\" -> pressed " + pick.Name + " \"" + (pick.Content is string ? (string)pick.Content : TextOf(pick)) + "\" :: " + TextOf(w)
                            + (type == "HolyMessageBox" ? "" : "  [buttons: " + names + "]"));
                pick.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, pick));
            }
        }
    }
}
