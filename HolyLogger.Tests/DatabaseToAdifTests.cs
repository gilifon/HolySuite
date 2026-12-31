using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HolyParser;

namespace HolyLogger.Tests
{
    // EXTRACT DATABASE TO ADIF, on throwaway databases: one file per log, nothing lost, nothing changed.
    public static class DatabaseToAdifTests
    {
        static QSO Q(string call, string time)
        {
            return new QSO { MyCall = "4X0TEST", DXCall = call, Date = "20261226", Time = time, Band = "20M", Mode = "CW", Freq = "14.025",
                             RST_RCVD = "599", RST_SENT = "599", Comment = "\u05e9\u05dc\u05d5\u05dd", SRX = "", STX = "", Name = "Jos\u00e9" };
        }

        static void Put(DataAccess dal, long log, params string[] calls)
        {
            dal.ActiveLogId = log;
            for (int i = 0; i < calls.Length; i++) dal.Insert(Q(calls[i], "18000" + i));
        }

        static string NewFolder(DataAccess dal)
        {
            string f = Path.Combine(Path.GetDirectoryName(TestDb.FileOf(dal)), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(f);
            return f;
        }

        static int Records(string file) =>
            System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(file), "<eor>", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count;

        static DatabaseToAdif.Result Run(Action<string> copy, string to, CancellationToken c = default(CancellationToken)) =>
            DatabaseToAdif.Run(copy, to, "Out", null, c);

        [Test] public static void Extract_database_writes_one_file_for_each_log()
        {
            DataAccess dal = TestDb.New();
            Put(dal, dal.CreateLog("A/B", ""), "K1AAA", "K1BBB");
            Put(dal, dal.CreateLog("A:B", ""), "K1CCC");
            dal.CreateLog("Empty one", "");
            Put(dal, 987654, "K1DDD");                       // its log is gone
            string to = NewFolder(dal);

            var r = Run(dal.CopyDatabaseTo, to);
            Check.Equal(null, r.Error);
            Check.Equal(3, r.Files); Check.Equal(4, r.Qsos); Check.Equal(1, r.EmptyLogs);
            string[] names = Directory.GetFiles(r.Folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check.Equal("A_B (2).adi|A_B.adi|" + DatabaseToAdif.NoLogName + ".adi", string.Join("|", names));
            Check.Equal(2, Records(Path.Combine(r.Folder, "A_B.adi")));
            Check.True(File.ReadAllText(Path.Combine(r.Folder, "A_B.adi")).Contains("K1AAA"), "the callsign is missing");

            // The open database got no new log and lost no QSO; a second time goes to a folder of its own.
            Check.Equal(3L, TestDb.Scalar(dal, "SELECT count(*) FROM logs"));
            Check.Equal(4L, TestDb.Scalar(dal, "SELECT count(*) FROM qso"));
            string first = r.Folder;
            r = Run(dal.CopyDatabaseTo, to);
            Check.Equal(first + " (2)", r.Folder);
        }

        [Test] public static void Extract_database_leaves_a_backup_as_it_was()
        {
            DataAccess dal = TestDb.New();
            Put(dal, dal.CreateLog("Main", ""), "K1AAA");
            string to = NewFolder(dal), backup = Path.Combine(to, "logDB-2026-01-01.db");
            dal.CopyDatabaseTo(backup);
            // As an old backup: from before there were logs.
            using (var con = new System.Data.SQLite.SQLiteConnection("Data Source=" + backup + ";Version=3"))
            {
                con.Open();
                using (var cmd = new System.Data.SQLite.SQLiteCommand("UPDATE qso SET log_id = NULL; DROP TABLE logs;", con)) cmd.ExecuteNonQuery();
            }
            byte[] before = File.ReadAllBytes(backup);
            File.SetAttributes(backup, FileAttributes.ReadOnly);

            var r = Run(t => File.Copy(backup, t, true), to);
            File.SetAttributes(backup, FileAttributes.Normal);
            Check.Equal(null, r.Error);
            Check.Equal(1, r.Qsos);
            Check.True(before.SequenceEqual(File.ReadAllBytes(backup)), "the backup was changed");
        }

        [Test] public static void Extract_database_stopped_or_failed_leaves_no_files()
        {
            DataAccess dal = TestDb.New();
            Put(dal, dal.CreateLog("One", ""), "K1AAA");
            Put(dal, dal.CreateLog("Two", ""), "K1BBB");
            string to = NewFolder(dal);

            var r = DatabaseToAdif.Run(dal.CopyDatabaseTo, to, "Out",
                s => { if (s.StartsWith("Log 2")) throw new IOException("the drive is gone"); }, CancellationToken.None);
            Check.True(r.Error != null && r.Folder == null, "a failure was not told");
            Check.Equal(0, Directory.GetFileSystemEntries(to).Length);

            var stop = new CancellationTokenSource();
            r = DatabaseToAdif.Run(dal.CopyDatabaseTo, to, "Out", s => { if (s.StartsWith("Log 1")) stop.Cancel(); }, stop.Token);
            Check.True(r.Cancelled && r.Folder == null, "it did not stop");
            Check.Equal(0, Directory.GetFileSystemEntries(to).Length);
        }

        [Test] public static void Extract_database_makes_file_names_Windows_takes()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Check.Equal("_CON.adi", DatabaseToAdif.FileName("CON", used));
            Check.Equal("Trip.adi", DatabaseToAdif.FileName("Trip...", used));
            Check.Equal("trip (2).adi", DatabaseToAdif.FileName("trip", used));
        }

        // The two windows are built and laid out, off the screen, in a run of their own (they need the
        // Application object). HOLY_SHOTS = a folder: pictures of them are saved there.
        [Test] public static void Extract_database_window_and_its_button_fit()
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--extract-window")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var p = Process.Start(start))
            {
                string said = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                Check.True(p.ExitCode == 0, said);
            }
        }

        public static int Windows()
        {
            try
            {
                DataAccess dal = TestDb.New();
                Put(dal, dal.CreateLog("Main", ""), "K1AAA");
                typeof(DataAccess).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, dal);
                Directory.CreateDirectory(dal.BackupsFolder);
                dal.CopyDatabaseTo(Path.Combine(dal.BackupsFolder, "logDB-2026-12-30.db"));
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                foreach (string name in new[] { "Controls", "ConfirmationColumns" })
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("/HolyLogger;component/Themes/" + name + ".xaml", UriKind.Relative) });
                app.Resources["Settings"] = new Properties.Settings();
                ThemeManager.Apply("light");

                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                var extract = new ExtractDatabaseWindow(dal);
                Shot(extract, 684, 500, "extract");
                if (extract.LB_Databases.Items.Count != 2) throw new Exception("databases listed: " + extract.LB_Databases.Items.Count);

                // A folder of his own, with the backups of two computers in it.
                string other = NewFolder(dal);
                foreach (string pc in new[] { "PC1", "PC2" })
                {
                    Directory.CreateDirectory(Path.Combine(other, pc));
                    dal.CopyDatabaseTo(Path.Combine(other, pc, "logDB-2026-12-2" + pc[2] + ".db"));
                }
                extract.ShowPlace(other);
                Wait(() => extract.LB_Databases.Items.Count == 3, "the other folder's backups");
                var chosen = (BackupRestoreWindow.BackupItem)extract.LB_Databases.SelectedItem;
                if (chosen.From != "PC2") throw new Exception("the newest backup there was not chosen: " + chosen.DisplayLabel);
                Wait(() => chosen.Contents.StartsWith("1 QSOs"), "what the backup holds");
                Shot(extract, 684, 560, "extract-other");

                extract.ShowPlace(NewFolder(dal));
                Wait(() => extract.TB_Progress.Text.StartsWith("No backups"), "word that the folder has none");

                var logs = new ViewLogsWindow(null, dal);
                Shot(logs, 1150, 400, "logs");
                double left = logs.Btn_ExtractDb.TranslatePoint(new Point(0, 0), logs.Btn_Verify).X;
                if (left < logs.Btn_Verify.ActualWidth) throw new Exception("the new button is over Log Fixer: " + left);
                Console.WriteLine("OK");
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
            finally { TestDb.DeleteTempFiles(); }
        }

        static void Wait(Func<bool> done, string what)
        {
            var clock = Stopwatch.StartNew();
            while (!done())
            {
                if (clock.ElapsedMilliseconds > 10000) throw new Exception("never came: " + what);
                System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                Thread.Sleep(10);
            }
        }

        static void Shot(Window w, double width, double height, string name)
        {
            var inside = (FrameworkElement)w.Content;
            inside.Measure(new Size(width, height));
            inside.Arrange(new Rect(0, 0, width, height));
            inside.UpdateLayout();
            string to = Environment.GetEnvironmentVariable("HOLY_SHOTS");
            if (string.IsNullOrEmpty(to)) return;
            var bmp = new RenderTargetBitmap((int)width + 32, (int)height + 32, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(inside);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bmp));
            using (var f = File.Create(Path.Combine(to, name + ".png"))) png.Save(f);
        }
    }
}
