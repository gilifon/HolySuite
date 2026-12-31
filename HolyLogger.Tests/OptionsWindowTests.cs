using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;

namespace HolyLogger.Tests
{
    // The Settings window lays out the page that is shown and no other (2026-12-26). In a run of its own, since it
    // needs the program's Application object. The window is never put on the screen.
    public static class OptionsWindowTests
    {
        [Test] public static void Settings_lays_out_only_the_page_that_is_shown()
        {
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, "--options-time")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using (var p = Process.Start(start))
            {
                string said = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                Check.True(p.ExitCode == 0, said);
            }
        }

        static FrameworkElement[] Pages(OptionsWindow w) => new FrameworkElement[]
        {
            w.GeneralSettingsControlControlInstance, w.UserInterfaceControlInstance, w.PersonalInfoControlInstance,
            w.QRZServicesControlInstance, w.EqslServiceControlInstance, w.ClublogServiceControlInstance,
            w.LotwControlInstance, w.HamQthServiceControlInstance, w.ImportControlInstance, w.SatelliteControlInstance, w.RadioControlPanelControlInstance,
        };

        static TreeViewItem[] Rows(OptionsWindow w) => new[]
        {
            w.GeneralItem, w.UlItem, w.PersonalInfoItem, w.QRZItem, w.EqslItem, w.ClublogItem, w.LotwItem, w.HamQthItem,
            w.ImportItem, w.SatelliteItem, w.RadioPanelItem,
        };

        static long LayOut(OptionsWindow w)
        {
            var clock = Stopwatch.StartNew();
            var inside = (FrameworkElement)w.Content;
            inside.Measure(new Size(1184, 881));
            inside.Arrange(new Rect(0, 0, 1184, 881));
            inside.UpdateLayout();
            return clock.ElapsedMilliseconds;
        }

        public static int Time()
        {
            try
            {
                // Never the operator's database: the program finds a test one already open.
                typeof(DataAccess).GetField("instance", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, TestDb.New());
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                foreach (string name in new[] { "Controls", "ConfirmationColumns" })
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    { Source = new Uri("/HolyLogger;component/Themes/" + name + ".xaml", UriKind.Relative) });
                app.Resources["Settings"] = new Properties.Settings();
                ThemeManager.Apply("light");

                for (int round = 0; round < 8; round++)
                {
                    bool asBefore = round % 2 == 0;
                    var clock = Stopwatch.StartNew();
                    var w = new OptionsWindow();
                    long built = clock.ElapsedMilliseconds;
                    if (asBefore)
                        foreach (var p in Pages(w)) if (p.Visibility != Visibility.Visible) p.Visibility = Visibility.Hidden;
                    Console.WriteLine((asBefore ? "all pages laid out: " : "the shown page only: ") + "built " + built + " ms, laid out " + LayOut(w) + " ms");
                }

                foreach (var make in new Func<object>[] {
                    () => new OptionsUserControls.GeneralSettingsControl(), () => new OptionsUserControls.UserInterfaceControl(),
                    () => new OptionsUserControls.PersonalInfoControl(), () => new OptionsUserControls.QRZServicesControl(),
                    () => new OptionsUserControls.EqslServiceControl(), () => new OptionsUserControls.ClublogServiceControl(),
                    () => new OptionsUserControls.LotwControl(), () => new OptionsUserControls.HamQthServiceControl(), () => new OptionsUserControls.ImportControl(),
                    () => new OptionsUserControls.SatelliteControl(), () => new OptionsUserControls.RadioControlPanelControl() })
                {
                    make();
                    var clock = Stopwatch.StartNew();
                    string name = make().GetType().Name;
                    Console.WriteLine("  " + name + " built in " + clock.ElapsedMilliseconds + " ms");
                }

                var win = new OptionsWindow();
                LayOut(win);
                var pages = Pages(win);
                var rows = Rows(win);
                for (int i = 0; i < rows.Length; i++)
                {
                    rows[i].IsSelected = true;
                    long ms = LayOut(win);
                    Console.WriteLine("  page " + (i + 1) + " shown in " + ms + " ms");
                    for (int k = 0; k < pages.Length; k++)
                    {
                        if ((k == i) != (pages[k].Visibility == Visibility.Visible)) throw new Exception("page " + i + ": wrong page shown, " + k);
                        if (k == i && (pages[k].ActualHeight < 20 || pages[k].DesiredSize.Height < 20)) throw new Exception("page " + i + " is empty");
                        if (k > i && pages[k].ActualHeight > 0) throw new Exception("page " + k + " was laid out before it was asked for");
                    }
                }
                Console.WriteLine("OK");
                return 0;
            }
            catch (Exception ex) { Console.WriteLine(ex); return 1; }
            finally { TestDb.DeleteTempFiles(); }
        }
    }
}
