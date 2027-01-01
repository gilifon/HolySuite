using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using HolyParser;

namespace HolyLogger.Tests
{
    // CLOSING STATISTICS STOPS ITS DOWNLOAD (2027-01-01). The real window, never put on the screen, in a run of its own (it needs
    // the program's Application object), with a pretend QRZ and Club Log that never answer. Only checks that are
    // stopped are run: one that finishes would save the operator's settings.
    public static class StatisticsCloseTests
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        [Test] public static void Closing_Statistics_stops_its_download()
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--statistics-close")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var p = Process.Start(start))
            {
                string said = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                Check.True(p.ExitCode == 0, said);
            }
        }

        sealed class Silent : HttpMessageHandler
        {
            public volatile bool Asked, Stopped;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Asked = true;
                try { await Task.Delay(60000, ct); } catch (OperationCanceledException) { Stopped = true; throw; }
                return new HttpResponseMessage();
            }
        }

        static bool Pump(Func<bool> until, int ms)
        {
            var clock = Stopwatch.StartNew();
            while (!until() && clock.ElapsedMilliseconds < ms)
            {
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
            return until();
        }

        static StatisticsWindow Window(DataAccess dal, ObservableCollection<QSO> qsos)
        {
            var w = new StatisticsWindow(qsos);
            w.Dal = dal;
            typeof(StatisticsWindow).GetField("_otherStationAccepted", Any).SetValue(w, true);      // a made-up callsign: do not ask
            return w;
        }

        static object Get(object o, string field) => o.GetType().GetField(field, Any).GetValue(o);

        static int Listeners(ObservableCollection<QSO> list, object window) =>
            ((Delegate)typeof(ObservableCollection<QSO>).GetField("CollectionChanged", Any).GetValue(list))?.GetInvocationList().Count(d => ReferenceEquals(d.Target, window)) ?? 0;

        public static int Run()
        {
            try
            {
                DataAccess dal = TestDb.New();      // never the operator's database
                typeof(DataAccess).GetField("instance", Any).SetValue(null, dal);
                long log = dal.CreateLog("A", "", "4X0TEST", null); dal.ActiveLogId = log;
                dal.Insert(new QSO { MyCall = "4X0TEST", DXCall = "K1ABC", Date = "20261203", Time = "120000", Band = "20M", Mode = "CW", Freq = "14.025" });
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                foreach (string name in new[] { "Controls", "ConfirmationColumns" })
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("/HolyLogger;component/Themes/" + name + ".xaml", UriKind.Relative) });
                app.Resources["Settings"] = new Properties.Settings();
                ThemeManager.Apply("light");
                var set = Properties.Settings.Default;      // in memory only
                set.qrz_api_key = "0000-PRETEND"; set.ClublogEmail = "x@example.com"; set.ClublogPassword = "x";

                int windows = 0;
                EventManager.RegisterClassHandler(typeof(HolyMessageBox), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
                { windows++; ((Window)s).Dispatcher.BeginInvoke(new Action(((Window)s).Close)); }));

                foreach (string service in new[] { "QrzLogbookService", "ClublogService" })
                {
                    var qrz = new Silent();
                    Type type = typeof(StatisticsWindow).Assembly.GetType("HolyLogger." + service);
                    type.GetField("_http", Any).SetValue(null, new HttpClient(qrz));
                    var list = dal.GetQSOsForLog(log);
                    StatisticsWindow w = Window(dal, list);
                    if (service == "QrzLogbookService")
                        typeof(StatisticsWindow).GetMethod("RunQrzCheck", Any).Invoke(w, new object[] { false });
                    else
                        typeof(StatisticsWindow).GetMethod("BTN_CheckClublog_Click", Any).Invoke(w, new object[] { null, null });
                    Check.True(Pump(() => qrz.Asked, 20000), service + " is asked");
                    Check.True(Get(w, "_checkCts") != null, service + ": the check runs");
                    Check.Equal(1, Listeners(list, w), "the window follows the log");

                    w.Close();
                    Check.True(Pump(() => qrz.Stopped && Get(w, "_checkCts") == null, 5000), service + ": the download ends with the window");
                    Pump(() => false, 300);
                    Check.Equal(0, windows, service + ": and nothing is said after that");

                    // a check that was already in the log when the window closed: its last step does not hold the list again
                    var last = (Task)typeof(StatisticsWindow).GetMethod("ReloadQsosAfterCheck", Any).Invoke(w, new object[] { true });
                    Check.True(Pump(() => last.IsCompleted, 10000), "the last step ends");
                    Check.Equal(0, Listeners(list, w) + Listeners((ObservableCollection<QSO>)Get(w, "_allQsos"), w), "a closed window follows nothing");
                    Check.Equal(0, dal.GetQrzConfirmedCount(log) + dal.GetClublogConfirmedCount(log), "the log is as it was");
                }
                Console.WriteLine("OK");
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
            finally { TestDb.DeleteTempFiles(); }
        }
    }
}
