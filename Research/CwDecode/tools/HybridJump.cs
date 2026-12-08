using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HolyLogger
{
    // WHERE THE AI'S PRINTED TEXT CHANGES AGAIN (2026-12-08, his report: "the line of the decoded text is kind of
    // re-printed and looks very jumpy"; his rule: Plain fast, the AI fixes it a few seconds later, and what the AI
    // printed is never printed again). Feeds HolyLogger's own CwMixText as HybridText does, unconfirmed letters
    // hidden (his setting), and after every 0.1 s block compares the box with the block before: any change to
    // text that was already bold (the AI's) is written out, with the row before and after.
    //
    //   HybridJump.exe <HolyLogger.exe> <CwDeep.bin> <out.txt> <wav> [<wav> ...]
    static class HybridJump
    {
        [STAThread]
        static int Main(string[] a)
        {
            Assembly hl = Assembly.LoadFrom(a[0]);
            var net = new CwDeepNet(); string err;
            if (!net.Load(a[1], out err)) { Console.WriteLine(err); return 1; }
            var ctor = typeof(CwDeepDecoder).GetConstructor(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null,
                new[] { typeof(int), typeof(CwDeepNet), typeof(bool), typeof(CwDeepNet) }, null);
            var report = new StringBuilder();
            int total = 0;
            for (int w = 3; w < a.Length; w++)
            {
                int n = One(ctor, net, a[w], report);
                total += n;
                Console.WriteLine(Path.GetFileName(a[w]) + ": " + n + " changes to AI text");
            }
            report.Insert(0, "changes to already-printed AI text: " + total + "\n\n");
            File.WriteAllText(a[2], report.ToString());
            return 0;
        }

        struct Ch { public char C; public bool Bold; }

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
                bool bold = r.FontWeight == FontWeights.Bold && r.Foreground != System.Windows.Media.Brushes.Gray;
                foreach (char c in r.Text) list.Add(new Ch { C = c, Bold = bold });
            }
            return list;
        }

        static HashSet<Run> Runs(RichTextBox box)
        {
            var set = new HashSet<Run>();
            var p = box.Document.Blocks.FirstBlock as Paragraph;
            if (p != null) foreach (Inline i in p.Inlines) { var r = i as Run; if (r != null && r.Text.Length > 0) set.Add(r); }
            return set;
        }

        static string Row(List<Ch> s, int at)
        {
            int a = at, b = at;
            while (a > 0 && s[a - 1].C != '\n') a--;
            while (b < s.Count && s[b].C != '\n') b++;
            var sb = new StringBuilder();
            for (int k = a; k < b; k++)
            {
                if (s[k].Bold && (k == a || !s[k - 1].Bold)) sb.Append('[');
                sb.Append(s[k].C);
                if (s[k].Bold && (k == b - 1 || !s[k + 1].Bold)) sb.Append(']');
            }
            return sb.ToString();
        }

        static int One(ConstructorInfo ctor, CwDeepNet net, string path, StringBuilder report)
        {
            byte[] raw = File.ReadAllBytes(path);
            int rate = BitConverter.ToInt32(raw, 24);
            var plain = new CwDecoder(rate);
            var deep = (CwDeepDecoder)ctor.Invoke(new object[] { rate, net, false, null });
            var mix = new CwMixText();
            mix.HideUnconfirmed = true;
            double note = 0, speed = 0;
            Func<double> early = () => 0.8 * 1.2 / (plain.Wpm >= 5 ? plain.Wpm : 20);
            plain.LetterTimed += (l, s0, s1) => mix.AddPlain(l, s1 / (double)rate, note, speed);
            plain.WordGapTimed += () => mix.AddPlain(" ", double.NaN, note, speed);
            deep.LetterTimed += (l, sec) => mix.AddNet(l, l == " " ? sec : sec - early());
            bool coveredNow = false;
            deep.Covered += (f, t) => { coveredNow = true; mix.Covered(f - early(), t - early()); };
            int rewritesAi = 0, rewritesOther = 0, rowsMoved = 0, otherShown = 0;

            var box = (RichTextBox)mix.Box;
            int block = rate / 10;
            var b = new short[block];
            long samples = (raw.Length - 44) / 2;
            long silence = 18L * rate;
            List<Ch> before = Snap(box);
            var runsBefore = Runs(box);
            int runsRemoved = 0;
            int changes = 0, kinds = 0;
            var byKind = new Dictionary<string, int>();
            report.Append("=== ").Append(Path.GetFileName(path)).Append('\n');
            for (long done = 0; done + block <= samples + silence; done += block)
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

                List<Ch> now = Snap(box);
                // The last bold letter shown before: everything up to it was the AI's printed text.
                int lastBold = -1;
                for (int k = before.Count - 1; k >= 0; k--) if (before[k].Bold) { lastBold = k; break; }
                if (lastBold >= 0)
                {
                    int diff = -1;
                    for (int k = 0; k <= lastBold; k++)
                        if (k >= now.Count || now[k].C != before[k].C || now[k].Bold != before[k].Bold) { diff = k; break; }
                    if (diff >= 0)
                    {
                        changes++;
                        string kind = diff < now.Count && before[diff].C != '\n' && now[diff].C == '\n' ? "new line break inside AI text"
                                    : diff < now.Count && before[diff].C == '\n' && now[diff].C != '\n' ? "line break removed from AI text"
                                    : diff < now.Count && before[diff].C != ' ' && now[diff].C == ' ' ? "space put into AI text"
                                    : diff < now.Count && before[diff].C == ' ' && now[diff].C != ' ' ? "space taken out of AI text"
                                    : "letter changed in AI text";
                        int c0; byKind[kind] = byKind.TryGetValue(kind, out c0) ? c0 + 1 : 1;
                        if (kinds++ < 40)
                            report.AppendFormat("{0,7:0.0}s {1}\n   was: {2}\n   now: {3}\n", done / (double)rate, kind,
                                Row(before, diff), Row(now, Math.Min(diff, Math.Max(0, now.Count - 1))));
                    }
                }
                // ANY CHANGE THAT IS NOT JUST NEW LETTERS AT THE END: what he sees as the row being printed again.
                int same = 0;
                while (same < before.Count && same < now.Count && before[same].C == now[same].C && before[same].Bold == now[same].Bold) same++;
                if (same < before.Count)
                {
                    if (coveredNow) rewritesAi++;
                    else
                    {
                        rewritesOther++;
                        if (otherShown++ < 25)
                            report.AppendFormat("{0,7:0.0}s rewrite NOT from the AI\n   was: {1}\n   now: {2}\n", done / (double)rate,
                                Row(before, same), Row(now, Math.Min(same, Math.Max(0, now.Count - 1))));
                    }
                    int linesBefore = before.Count(c => c.C == '\n'), linesNow = now.Count(c => c.C == '\n');
                    int breaksBefore = 0; for (int k = 0; k < same; k++) if (before[k].C == '\n') breaksBefore++;
                    if (before.Skip(same).Count(c => c.C == '\n') != now.Skip(same).Count(c => c.C == '\n')) rowsMoved++;
                }
                // Letters taken off the screen and put back: Runs that were there before and are gone now.
                var runsNow = Runs(box);
                foreach (Run r in runsBefore) if (!runsNow.Contains(r)) runsRemoved++;
                runsBefore = runsNow;
                coveredNow = false;
                before = now;
            }
            report.AppendFormat("   letters taken off the screen and put back: {0}\n", runsRemoved);
            report.Append("   final text: ").Append(new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text.Replace("\r", "").Replace("\n", " | ")).Append('\n');
            report.AppendFormat("   rewrites by the AI pass: {0}; rewrites NOT from the AI: {1}; of them changing the number of rows: {2}\n",
                rewritesAi, rewritesOther, rowsMoved);
            foreach (var kv in byKind) report.Append("   ").Append(kv.Value).Append(" x ").Append(kv.Key).Append('\n');
            report.Append('\n');
            return changes;
        }
    }
}
