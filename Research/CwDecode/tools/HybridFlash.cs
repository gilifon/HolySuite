using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace HolyLogger
{
    // DOES THE MIX BOX GO BLANK FOR A MOMENT? (2026-12-08. A film of his real window showed it: on a network pass
    // every row from the top down to the changed one was empty for about 0.1 s, then back. HybridPix draws the box
    // itself and never saw it - it only shows on a real window on the real screen.)
    //
    //   HybridFlash.exe <events.txt> <out prefix> [blocks per 50 ms tick, default 4] [box width 726] [box height 214]
    //
    // A real window with HolyLogger's own CwMixText in it; the events HybridPix recorded are played in on a 50 ms
    // timer as the decode window does (FlushPendingText, then Show), and the box is photographed off the screen as
    // fast as it goes. A picture with far less ink than the one before is a blank: counted, and the first few
    // saved as <out>_NN_a.png (before) / _b.png (blank).
    static class HybridFlash
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [STAThread]
        static int Main(string[] a)
        {
            string eventsPath = a[0], outPrefix = a[1];
            int perTick = a.Length > 2 ? int.Parse(a[2], Inv) : 4;
            double boxW = a.Length > 3 ? double.Parse(a[3], Inv) : 726, boxH = a.Length > 4 ? double.Parse(a[4], Inv) : 214;

            var lines = File.ReadAllLines(eventsPath);
            var mix = new CwMixText();
            mix.HideUnconfirmed = true;
            var box = (RichTextBox)mix.Box;
            var frame = new Border { Width = boxW, Height = boxH, Child = box, Margin = new Thickness(6) };
            var win = new Window
            {
                Title = "replay test (closes by itself)", Content = frame, SizeToContent = SizeToContent.WidthAndHeight,
                Topmost = true, ShowActivated = false, ResizeMode = ResizeMode.NoResize
            };

            int next = 0;
            long block = 0;
            long lastBlock = long.Parse(lines[lines.Length - 1].Split('\t')[0], Inv);
            int aiTick = 0, tick = 0;                 // the tick of the last network pass
            var report = new StringBuilder();
            int blanks = 0, shots = 0, saved = 0, maxInk = 0;
            int load = a.Length > 5 ? int.Parse(a[5], Inv) : 0;       // ms of work on the screen thread on every frame
            bool done = false;
            System.Drawing.Rectangle area = System.Drawing.Rectangle.Empty;

            var camera = new Thread(() =>
            {
                int inkBefore = 0;
                System.Drawing.Bitmap before = null;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                long blankSince = -1;
                while (!done)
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
                    if (shots == 1500) bmp.Save(outPrefix + "_sample.png");
                    if (inkBefore > 300 && ink < inkBefore / 2)
                    {
                        blanks++;
                        blankSince = sw.ElapsedMilliseconds;
                        report.AppendFormat(Inv, "blank at {0,6} ms, block {1}, tick {2} (last network pass at tick {3}): ink {4} -> {5}\n",
                            sw.ElapsedMilliseconds, Interlocked.Read(ref block), tick, aiTick, inkBefore, ink);
                        if (saved < 6)
                        {
                            saved++;
                            before.Save(outPrefix + "_" + saved.ToString("00") + "_a.png");
                            bmp.Save(outPrefix + "_" + saved.ToString("00") + "_b.png");
                        }
                    }
                    else if (blankSince >= 0 && ink >= inkBefore)
                    {
                        if (ink > 300) { report.AppendFormat(Inv, "   back after {0} ms\n", sw.ElapsedMilliseconds - blankSince); blankSince = -1; }
                    }
                    if (before != null) before.Dispose();
                    before = bmp;
                    inkBefore = ink;
                }
            }) { IsBackground = true };

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            timer.Tick += (s, e) =>
            {
                tick++;
                long upTo = Interlocked.Read(ref block) + perTick;
                while (next < lines.Length)
                {
                    string[] c = lines[next].Split('\t');
                    if (long.Parse(c[0], Inv) >= upTo) break;
                    next++;
                    switch (c[1])
                    {
                        case "P": mix.AddPlain(c[2], double.Parse(c[3], Inv), double.Parse(c[4], Inv), double.Parse(c[5], Inv)); break;
                        case "S": mix.AddPlain(" ", double.NaN, double.Parse(c[4], Inv), double.Parse(c[5], Inv)); break;
                        case "N": mix.AddNet(c[2] == "_" ? " " : c[2], double.Parse(c[3], Inv)); break;
                        case "C": aiTick = tick; mix.Covered(double.Parse(c[2], Inv), double.Parse(c[3], Inv)); break;
                    }
                }
                Interlocked.Exchange(ref block, upTo);
                mix.Show();
                if (upTo > lastBlock + 20) { timer.Stop(); done = true; win.Close(); }
            };

            win.ContentRendered += (s, e) =>
            {
                Point at = frame.PointToScreen(new Point(0, 0));
                area = new System.Drawing.Rectangle((int)at.X + 2, (int)at.Y + 2, (int)boxW - 24, (int)boxH - 4);   // not the scroll bar
                if (load > 0) System.Windows.Media.CompositionTarget.Rendering += (s2, e2) => Thread.Sleep(load);
                camera.Start();
                timer.Start();
            };
            new Application().Run(win);
            done = true;
            camera.Join(2000);
            report.Insert(0, string.Format(Inv, "pictures {0}, blanks {1}, most ink {2}\n\n", shots, blanks, maxInk));
            File.WriteAllText(outPrefix + ".txt", report.ToString());
            Console.WriteLine("pictures " + shots + ", blanks " + blanks);
            return 0;
        }
    }
}
