using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HolyLogger
{
    // WHAT MOVES ON THE SCREEN IN THE MIX BOX (2026-12-08, his report: "the already printed part of a line is
    // re-printed"). HybridJump compared the text and found nothing; this compares the PIXELS.
    //
    //   HybridPix.exe record <CwDeep.bin> <events.txt> <wav>
    //       runs Plain and the network over the WAV as the decode window does (slow, minutes) and writes every
    //       call CwMixText would get, with the 0.1 s block it came in.
    //   HybridPix.exe pix <events.txt> <out prefix> [box width, default 840]
    //       plays the events into HolyLogger's own CwMixText (seconds), draws the box after every block that
    //       changed it, and compares with the drawing before. Any pixel that changed ABOVE the row of the first
    //       letter that differs, or LEFT of that letter on its row, is text that was already on the screen being
    //       drawn again: written to <out>.txt, and the first few as <out>_NN_a.png / _b.png.
    static class HybridPix
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        [STAThread]
        static int Main(string[] a)
        {
            if (a[0] == "record") return Record(a[1], a[2], a[3]);
            return Pix(a[1], a[2], a.Length > 3 ? double.Parse(a[3], Inv) : 840);
        }

        static int Record(string netPath, string outPath, string wav)
        {
            var net = new CwDeepNet(); string err;
            if (!net.Load(netPath, out err)) { Console.WriteLine(err); return 1; }
            var ctor = typeof(CwDeepDecoder).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                new[] { typeof(int), typeof(CwDeepNet), typeof(bool), typeof(CwDeepNet) }, null);
            byte[] raw = File.ReadAllBytes(wav);
            int rate = BitConverter.ToInt32(raw, 24);
            var plain = new CwDecoder(rate);
            var deep = (CwDeepDecoder)ctor.Invoke(new object[] { rate, net, false, null });
            double note = 0, speed = 0;
            long blockNo = 0;
            var sb = new StringBuilder();
            Func<double> early = () => 0.8 * 1.2 / (plain.Wpm >= 5 ? plain.Wpm : 20);
            Func<double, string> f = d => d.ToString("R", Inv);
            plain.LetterTimed += (l, s0, s1) => sb.Append(blockNo).Append("\tP\t").Append(l).Append('\t').Append(f(s1 / (double)rate)).Append('\t').Append(f(note)).Append('\t').Append(f(speed)).Append('\n');
            plain.WordGapTimed += () => sb.Append(blockNo).Append("\tS\t\t0\t").Append(f(note)).Append('\t').Append(f(speed)).Append('\n');
            deep.LetterTimed += (l, sec) => sb.Append(blockNo).Append("\tN\t").Append(l == " " ? "_" : l).Append('\t').Append(f(l == " " ? sec : sec - early())).Append('\n');
            deep.Covered += (from, to) => sb.Append(blockNo).Append("\tC\t").Append(f(from - early())).Append('\t').Append(f(to - early())).Append('\n');

            int block = rate / 10;
            var b = new short[block];
            long samples = (raw.Length - 44) / 2;
            long silence = 18L * rate;
            for (long done = 0; done + block <= samples + silence; done += block, blockNo++)
            {
                for (int n = 0; n < block; n++)
                {
                    long k = done + n;
                    b[n] = k < samples ? BitConverter.ToInt16(raw, 44 + (int)(2 * k)) : (short)0;
                }
                plain.Process(b, block);
                note = plain.SignalPresent ? plain.ToneHz : 0;
                speed = plain.SignalPresent ? plain.Wpm : 0;
                deep.Process(b, block);
                deep.Note(note);
            }
            File.WriteAllText(outPath, sb.ToString());
            Console.WriteLine("recorded " + blockNo + " blocks");
            return 0;
        }

        struct Ch { public char C; public bool Bold; public Run Run; public int At; }

        static List<Ch> Snap(RichTextBox box)
        {
            var list = new List<Ch>();
            var p = box.Document.Blocks.FirstBlock as Paragraph;
            if (p == null) return list;
            foreach (Inline i in p.Inlines)
            {
                if (i is LineBreak) { list.Add(new Ch { C = '\n' }); continue; }
                var r = i as Run;
                if (r == null) continue;
                bool bold = r.FontWeight == FontWeights.Bold && r.Foreground != Brushes.Gray;
                for (int k = 0; k < r.Text.Length; k++) list.Add(new Ch { C = r.Text[k], Bold = bold, Run = r, At = k });
            }
            return list;
        }

        static string Row(List<Ch> s, int at)
        {
            if (s.Count == 0) return "";
            at = Math.Max(0, Math.Min(at, s.Count - 1));
            int a = at, b = at;
            while (a > 0 && s[a - 1].C != '\n') a--;
            while (b < s.Count && s[b].C != '\n') b++;
            var sb = new StringBuilder();
            for (int k = a; k < b; k++)
            {
                if (k == at) sb.Append('^');
                if (s[k].Bold && (k == a || !s[k - 1].Bold)) sb.Append('[');
                sb.Append(s[k].C);
                if (s[k].Bold && (k == b - 1 || !s[k + 1].Bold)) sb.Append(']');
            }
            return sb.ToString();
        }

        static byte[] Draw(RichTextBox box, int w, int h, out RenderTargetBitmap bmp)
        {
            box.Measure(new Size(w, h));
            box.Arrange(new Rect(0, 0, w, h));
            box.UpdateLayout();
            bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(box);
            var px = new byte[w * h * 4];
            bmp.CopyPixels(px, w * 4, 0);
            return px;
        }

        static void Save(BitmapSource bmp, string path)
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(path)) enc.Save(fs);
        }

        static int Pix(string eventsPath, string outPrefix, double width)
        {
            var mix = new CwMixText();
            mix.HideUnconfirmed = true;
            var box = (RichTextBox)mix.Box;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            int w = (int)width, h = 2400;

            var report = new StringBuilder();
            RenderTargetBitmap bmpBefore, bmpNow;
            byte[] pxBefore = Draw(box, w, h, out bmpBefore);
            List<Ch> before = Snap(box);
            int frames = 0, redrawn = 0, shownPng = 0, aiFrames = 0, aiRedrawn = 0;
            bool ai = false;

            Action<long> endBlock = blockNo =>
            {
                List<Ch> now = Snap(box);
                int same = 0;
                while (same < before.Count && same < now.Count && before[same].C == now[same].C && before[same].Bold == now[same].Bold) same++;
                if (same == before.Count && same == now.Count) { ai = false; return; }
                byte[] pxNow = Draw(box, w, h, out bmpNow);
                frames++;
                if (ai) aiFrames++;

                // Where the first letter that differs is drawn now (or was, if the new text is shorter).
                Rect at = Rect.Empty;
                try
                {
                    if (same < now.Count && now[same].Run != null)
                        at = now[same].Run.ContentStart.GetPositionAtOffset(now[same].At).GetCharacterRect(LogicalDirection.Forward);
                    else if (same > 0 && same - 1 < now.Count && now[same - 1].Run != null)
                    {
                        at = now[same - 1].Run.ContentStart.GetPositionAtOffset(now[same - 1].At).GetCharacterRect(LogicalDirection.Forward);
                        at.X += at.Width > 0 ? at.Width : 9.9;
                    }
                }
                catch { }
                if (at.IsEmpty) { before = now; pxBefore = pxNow; bmpBefore = bmpNow; ai = false; return; }

                // Pixels that changed above that row, or left of that letter on its row.
                int rowTop = (int)Math.Floor(at.Top) - 1, rowBottom = (int)Math.Ceiling(at.Top + CwStripes.LineHeight);
                int leftOf = (int)Math.Floor(at.X) - 2;
                int above = 0, left = 0, minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int k = (y * w + x) * 4;
                        if (pxNow[k] == pxBefore[k] && pxNow[k + 1] == pxBefore[k + 1] && pxNow[k + 2] == pxBefore[k + 2]) continue;
                        bool bad = false;
                        if (y < rowTop) { above++; bad = true; }
                        else if (y < rowBottom && x < leftOf) { left++; bad = true; }
                        if (bad) { if (x < minX) minX = x; if (x > maxX) maxX = x; if (y < minY) minY = y; if (y > maxY) maxY = y; }
                    }
                if (above + left > 0)
                {
                    redrawn++;
                    if (ai) aiRedrawn++;
                    if (redrawn <= 40)
                        report.AppendFormat(Inv, "{0,6:0.0}s {1}: {2} px changed above the row, {3} px left of the change (first change drawn at x={4:0} y={5:0}; changed area x {6}..{7}, y {8}..{9})\n   was: {10}\n   now: {11}\n",
                            blockNo / 10.0, ai ? "AI pass" : "new letter", above, left, at.X, at.Top, minX, maxX, minY, maxY, Row(before, same), Row(now, same));
                    if (shownPng < 6)
                    {
                        shownPng++;
                        int top = Math.Max(0, minY - 30), height = Math.Min(h - top, Math.Max(120, rowBottom + 30 - top));
                        Save(new CroppedBitmap(bmpBefore, new Int32Rect(0, top, w, height)), outPrefix + "_" + shownPng.ToString("00") + "_a.png");
                        Save(new CroppedBitmap(bmpNow, new Int32Rect(0, top, w, height)), outPrefix + "_" + shownPng.ToString("00") + "_b.png");
                    }
                }
                before = now; pxBefore = pxNow; bmpBefore = bmpNow; ai = false;
            };

            long current = 0;
            foreach (string line in File.ReadLines(eventsPath))
            {
                string[] c = line.Split('\t');
                long blockNo = long.Parse(c[0], Inv);
                if (blockNo != current) { endBlock(current); current = blockNo; }
                switch (c[1])
                {
                    case "P": mix.AddPlain(c[2], double.Parse(c[3], Inv), double.Parse(c[4], Inv), double.Parse(c[5], Inv)); break;
                    case "S": mix.AddPlain(" ", double.NaN, double.Parse(c[4], Inv), double.Parse(c[5], Inv)); break;
                    case "N": mix.AddNet(c[2] == "_" ? " " : c[2], double.Parse(c[3], Inv)); break;
                    case "C": ai = true; mix.Covered(double.Parse(c[2], Inv), double.Parse(c[3], Inv)); break;
                }
            }
            endBlock(current);

            report.Insert(0, string.Format(Inv, "updates drawn: {0} ({1} of them AI passes)\nupdates that re-drew text already on the screen: {2} ({3} of them AI passes)\ntext height used: {4:0} of {5}\n\n",
                frames, aiFrames, redrawn, aiRedrawn, box.ExtentHeight, h));
            File.WriteAllText(outPrefix + ".txt", report.ToString());
            Save(bmpBefore, outPrefix + "_final.png");
            Console.WriteLine("updates " + frames + ", re-drew old text " + redrawn);
            return 0;
        }
    }
}
