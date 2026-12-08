using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HolyLogger
{
    // THE REAL CW DECODER WINDOW, IN A THROWAWAY PROCESS, FILMED (2026-12-08: the Mix box went blank for a moment on
    // his screen; a bare CwMixText in a test window - HybridFlash - never did). Listens to the radio as his own
    // window does, so it needs CW on the air.
    //
    //   HybridLive.exe <out prefix> <seconds>
    //
    // MUST be started with USERPROFILE / LOCALAPPDATA / APPDATA pointing at a fake user folder (a copy of his
    // settings.json in it), so nothing of his is written. Ends by killing itself: nothing is saved on the way out.
    static class HybridLive
    {
        static readonly System.Diagnostics.Stopwatch Clock = System.Diagnostics.Stopwatch.StartNew();
        static readonly System.Collections.Generic.List<double> BlankAt = new System.Collections.Generic.List<double>();

        [STAThread]
        static int Main(string[] a)
        {
            string outPrefix = a[0];
            int seconds = int.Parse(a[1]);
            string lad = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (lad.IndexOf("scratchpad", StringComparison.OrdinalIgnoreCase) < 0)
            { Console.WriteLine("NOT SANDBOXED - stopped. LocalAppData=" + lad); return 3; }

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            foreach (string theme in new[] { "Themes/Controls.xaml", "Themes/ConfirmationColumns.xaml" })
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/HolyLogger;component/" + theme) });
            ThemeManager.Apply("light");

            var win = new CwDecodeWindow();
            if (a.Length > 4 && a[4].Contains("short")) win.Height = 250;      // a few rows only, so the text has to scroll
            var report = new StringBuilder();
            int blanks = 0, shots = 0, saved = 0, maxInk = 0;
            System.Drawing.Rectangle area = System.Drawing.Rectangle.Empty;
            Func<string> probeDump = null;

            var camera = new Thread(() =>
            {
                int inkBefore = 0;
                System.Drawing.Bitmap before = null;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long blankSince = -1;
                while (sw.Elapsed.TotalSeconds < seconds)
                {
                    var bmp = new System.Drawing.Bitmap(area.Width, area.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
                    using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(area.X, area.Y, 0, 0, bmp.Size);
                    var d = bmp.LockBits(new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height), System.Drawing.Imaging.ImageLockMode.ReadOnly, bmp.PixelFormat);
                    var px = new byte[d.Stride * d.Height];
                    System.Runtime.InteropServices.Marshal.Copy(d.Scan0, px, 0, px.Length);
                    bmp.UnlockBits(d);
                    int ink = 0;
                    for (int k = 0; k < px.Length; k += 4) if (px[k] + px[k + 1] + px[k + 2] < 240) ink++;
                    shots++;
                    if (ink > maxInk) maxInk = ink;
                    if (shots % 1500 == 0 || shots == 5900) bmp.Save(outPrefix + "_sample" + (shots / 1500) + (shots == 5900 ? "_last" : "") + ".png");
                    if (inkBefore > 300 && ink < inkBefore / 2)
                    {
                        blanks++;
                        blankSince = sw.ElapsedMilliseconds;
                        lock (BlankAt) BlankAt.Add(Clock.Elapsed.TotalMilliseconds);
                        report.AppendFormat("blank at {0,6} ms: ink {1} -> {2}\r\n", sw.ElapsedMilliseconds, inkBefore, ink);
                        if (saved < 6)
                        {
                            saved++;
                            before.Save(outPrefix + "_" + saved.ToString("00") + "_a.png");
                            bmp.Save(outPrefix + "_" + saved.ToString("00") + "_b.png");
                        }
                    }
                    else if (blankSince >= 0 && ink > 300 && ink >= inkBefore)
                    {
                        report.AppendFormat("   back after {0} ms\r\n", sw.ElapsedMilliseconds - blankSince);
                        blankSince = -1;
                    }
                    if (before != null) before.Dispose();
                    before = bmp;
                    inkBefore = ink;
                }
                report.Insert(0, string.Format("pictures {0}, blanks {1}, most ink {2}, area {3}\r\n\r\n", shots, blanks, maxInk, area));
                if (probeDump != null) { string dump = null; win.Dispatcher.Invoke(new Action(() => dump = probeDump())); report.Append(dump); }
                File.WriteAllText(outPrefix + ".txt", report.ToString());
                System.Diagnostics.Process.GetCurrentProcess().Kill();
            }) { IsBackground = true };

            win.ContentRendered += (s, e) =>
            {
                var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                wait.Tick += (s2, e2) =>
                {
                    wait.Stop();
                    var frame = (Border)typeof(CwDecodeWindow).GetField(a.Length > 4 && a[4].Contains("plain") ? "_mainFrame" : "_mixFrame", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(win);   // "plain": run with Data\CwDeep.bin hidden, so the Plain box is on show
                    Point at = frame.PointToScreen(new Point(0, 0));
                    area = new System.Drawing.Rectangle((int)at.X + 3, (int)at.Y + 3, (int)frame.ActualWidth - 26, (int)frame.ActualHeight - 6);
                    if (area.Width < 50 || area.Height < 20)
                    {
                        File.WriteAllText(outPrefix + ".txt", "the Mix box is not on show: " + area + "\r\n");
                        System.Diagnostics.Process.GetCurrentProcess().Kill();
                    }
                    if (a.Length > 2)
                    {
                        // The recording instead of the radio: the recorder's own samples are cut off and the WAV is fed
                        // to the window's OnSamples in real time, at the rate the recorder opened.
                        var recorder = typeof(CwDecodeWindow).GetField("_recorder", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(win);
                        int rate = (int)recorder.GetType().GetProperty("ActualSampleRate").GetValue(recorder, null);
                        recorder.GetType().GetField("Samples", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(recorder, null);
                        var onSamples = (Action<short[], int>)Delegate.CreateDelegate(typeof(Action<short[], int>), win,
                            typeof(CwDecodeWindow).GetMethod("OnSamples", BindingFlags.Instance | BindingFlags.NonPublic));
                        double speed = a.Length > 3 ? double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture) : 1;
                        string mode = a.Length > 4 ? a[4] : "";
                        if (mode.Contains("nostrip"))
                        {
                            var stripField = typeof(CwDecodeWindow).GetField("_strip", BindingFlags.Instance | BindingFlags.NonPublic);
                            object strip = stripField.GetValue(win);
                            strip.GetType().GetMethod("Close").Invoke(strip, null);
                            stripField.SetValue(win, null);
                        }
                        if (mode.Contains("nospec")) typeof(CwDecodeWindow).GetField("_spectrum", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(win, null);
                        if (mode.Contains("noring"))      // the filter waterfall still painted, but its two pictures no longer moved
                            ((Array)typeof(CwDecodeWindow).GetField("_specRing", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(win)).SetValue(null, 0);
                        if (mode.Contains("probe"))
                        {
                            // WHO TAKES THE LINES OFF: after every piece of work the screen thread does, the number of
                            // drawn things under the Mix box's document view is counted; a fall is written out with the
                            // work just before and after it.
                            object mixObj = typeof(CwDecodeWindow).GetField("_mix", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(win);
                            var rtb = (RichTextBox)mixObj.GetType().GetProperty("Box").GetValue(mixObj, null);
                            System.Windows.Media.Visual view = null;
                            Action<System.Windows.Media.Visual> find = null;
                            find = v =>
                            {
                                if (view != null) return;
                                if (v.GetType().Name == "FlowDocumentView") { view = v; return; }
                                for (int k = 0; k < System.Windows.Media.VisualTreeHelper.GetChildrenCount(v); k++)
                                    find((System.Windows.Media.Visual)System.Windows.Media.VisualTreeHelper.GetChild(v, k));
                            };
                            find(rtb);
                            Func<System.Windows.Media.Visual, int> count = null;
                            count = v =>
                            {
                                int n = 1;
                                for (int k = 0; k < System.Windows.Media.VisualTreeHelper.GetChildrenCount(v); k++)
                                    n += count((System.Windows.Media.Visual)System.Windows.Media.VisualTreeHelper.GetChild(v, k));
                                return n;
                            };
                            var log = new System.Collections.Generic.List<string>();
                            var drops = new System.Collections.Generic.List<int>();
                            var logAt = new System.Collections.Generic.List<double>();
                            int last = 0;
                            var clock2 = System.Diagnostics.Stopwatch.StartNew();
                            var methodField = typeof(DispatcherOperation).GetField("_method", BindingFlags.Instance | BindingFlags.NonPublic);
                            Action<string> sample = what =>
                            {
                                int n = view != null ? count(view) : -1;
                                if (n < last - 1) drops.Add(log.Count);
                                last = n;
                                logAt.Add(Clock.Elapsed.TotalMilliseconds); log.Add(string.Format("{0,8:0.0} ms  drawn {1,3}  offset {2:0} view {3:0} extent {4:0}  {5}", Clock.Elapsed.TotalMilliseconds, n, rtb.VerticalOffset, rtb.ViewportHeight, rtb.ExtentHeight, what));
                            };
                            win.Dispatcher.Hooks.OperationCompleted += (s3, e3) =>
                            {
                                string name = "?";
                                try { var del = methodField != null ? methodField.GetValue(e3.Operation) as Delegate : null; if (del != null) name = del.Method.DeclaringType.Name + "." + del.Method.Name; } catch { }
                                sample(e3.Operation.Priority + " " + name);
                            };
                            var stacks = new System.Collections.Generic.Dictionary<string, int>();
                            win.LayoutUpdated += (s3, e3) =>
                            {
                                sample("   LayoutUpdated");
                                string st = Environment.StackTrace;
                                if (st.Contains("FireTick") || !st.Contains("MediaContext.Render"))
                                {
                                    // Only the frames between UpdateLayout and the dispatcher: who asked for the layout.
                                    var keep = new StringBuilder();
                                    bool on = false;
                                    foreach (string line in st.Split('\n'))
                                    {
                                        if (line.Contains("ContextLayoutManager.UpdateLayout")) { on = true; continue; }
                                        if (!on) continue;
                                        if (line.Contains("ExceptionWrapper") || line.Contains("Dispatcher.")) break;
                                        keep.Append(line.Trim()).Append("\r\n");
                                    }
                                    string key = keep.ToString();
                                    int seen; stacks.TryGetValue(key, out seen); stacks[key] = seen + 1;
                                }
                            };
                            System.Windows.Media.CompositionTarget.Rendering += (s3, e3) => sample("   Rendering event");
                            probeDump = () =>
                            {
                                var sb = new StringBuilder();
                                sb.AppendFormat("\r\nprobe: {0} samples, {1} falls\r\n", log.Count, drops.Count);
                                foreach (var kv in stacks) sb.AppendFormat("\r\n=== layout outside the drawing of a frame, {0} times, asked for by:\r\n{1}", kv.Value, kv.Key);
                                double[] blanksSeen; lock (BlankAt) blanksSeen = BlankAt.ToArray();
                                int shown = 0;
                                foreach (double b in blanksSeen)
                                {
                                    if (b < 20000 || shown >= 1) continue;
                                    shown++;
                                    sb.AppendFormat("\r\n--- the camera saw a blank at {0:0.0} ms (the picture is taken up to 17 ms after the screen changed)\r\n", b);
                                    for (int k = 0; k < log.Count; k++) if (logAt[k] > b - 90 && logAt[k] < b + 25) sb.Append("   ").Append(log[k]).Append("\r\n");
                                }
                                return sb.ToString();
                            };
                        }
                        if (mode.Contains("latepaint"))
                        {
                            // The filter waterfall painted AFTER the frame went to the screen, not in the Rendering event.
                            var frameMethod = typeof(CwDecodeWindow).GetMethod("OnSpectrumFrame", BindingFlags.Instance | BindingFlags.NonPublic);
                            var frameHandler = (EventHandler)Delegate.CreateDelegate(typeof(EventHandler), win, frameMethod);
                            System.Windows.Media.CompositionTarget.Rendering -= frameHandler;
                            DispatcherPriority when = mode.Contains("latepaintLoaded") ? DispatcherPriority.Loaded : DispatcherPriority.Input;
                            System.Windows.Media.CompositionTarget.Rendering += (s4, e4) =>
                                win.Dispatcher.BeginInvoke(when, new Action(() => frameHandler(s4, e4)));
                        }
                        report.AppendFormat("speed {0}, mode '{1}'\r\n", speed, mode);
                        byte[] raw = File.ReadAllBytes(a[2]);
                        int wavRate = BitConverter.ToInt32(raw, 24);
                        long wavSamples = (raw.Length - 44) / 2;
                        report.AppendFormat("feeding {0} at {1} Hz into a window listening at {2} Hz\r\n", Path.GetFileName(a[2]), wavRate, rate);
                        new Thread(() =>
                        {
                            var clock = System.Diagnostics.Stopwatch.StartNew();
                            int n = rate / 10;
                            var block = new short[n];
                            for (long done = 0; ; done += n)
                            {
                                for (int k = 0; k < n; k++)
                                {
                                    double pos = (done + k) * (double)wavRate / rate;
                                    long i = (long)pos;
                                    if (i + 1 >= wavSamples) { block[k] = 0; continue; }
                                    double f = pos - i;
                                    block[k] = (short)(BitConverter.ToInt16(raw, 44 + (int)(2 * i)) * (1 - f) + BitConverter.ToInt16(raw, 44 + (int)(2 * i + 2)) * f);
                                }
                                onSamples(block, n);
                                long ahead = (long)((done + n) * 1000.0 / rate / speed) - clock.ElapsedMilliseconds;
                                if (ahead > 0) Thread.Sleep((int)ahead);
                            }
                        }) { IsBackground = true }.Start();
                    }
                    camera.Start();
                };
                wait.Start();
            };
            win.Topmost = true;        // or another window laid over it is filmed instead
            win.Show();
            app.Run();
            return 0;
        }
    }
}
