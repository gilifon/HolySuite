using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace HolyLogger
{
    // HYBRID WITH BOTH NETWORKS, AS THE WINDOW FEEDS IT (2026-12-29): Plain at once, the AI bold at 3 s, corrected
    // at 6 s (CwMixText.Reread). Built against a HolyLogger.exe; OLD = one from before that day (LetterTimed + Covered).
    // <out>.txt the box at the end, unconfirmed letters hidden; <out>_net.txt the AI's final text;
    // <out>_first.txt the box as every letter FIRST turned up in bold is not kept - instead the log <out>.log says
    // how often bold text changed and how old the newest bold letter was.
    //   HybridTwice.exe <CwDeep.bin> <CwDeepWeak.bin> <out prefix> <wav> [<wav> ...]
    static class HybridTwice
    {
        [STAThread]
        static int Main(string[] a)
        {
            // the program's own dll files are beside it
            var all = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            var ctor = typeof(CwDeepDecoder).GetConstructor(all, null, new[] { typeof(int), typeof(CwDeepNet), typeof(bool), typeof(CwDeepNet) }, null);
            var net = new CwDeepNet(); var weak = new CwDeepNet(); string err;
            if (!net.Load(a[0], out err) || !weak.Load(a[1], out err)) { Console.WriteLine(err); return 1; }
            var shown = new StringBuilder(); var nets = new StringBuilder(); var log = new StringBuilder();
            for (int w = 3; w < a.Length; w++) One(ctor, net, weak, a[w], shown, nets, log);
            File.WriteAllText(a[2] + ".txt", shown.ToString());
            File.WriteAllText(a[2] + "_net.txt", nets.ToString());
            File.WriteAllText(a[2] + ".log", log.ToString());
            return 0;
        }

        static void One(ConstructorInfo ctor, CwDeepNet net, CwDeepNet weak, string path, StringBuilder shown, StringBuilder nets, StringBuilder log)
        {
            byte[] raw = File.ReadAllBytes(path);
            int rate = BitConverter.ToInt32(raw, 24);
            string name = Path.GetFileNameWithoutExtension(path);
            var plain = new CwDecoder(rate);
            var deep = (CwDeepDecoder)ctor.Invoke(new object[] { rate, net, false, weak });
            var mix = new CwMixText { HideUnconfirmed = true };
            var netText = new StringBuilder();
            double note = 0, speed = 0, newest = 0;
            Func<double> early = () => 0.8 * 1.2 / (plain.Wpm >= 5 ? plain.Wpm : 20);
            plain.LetterTimed += (l, s0, s1) => mix.AddPlain(l, s1 / (double)rate, note, speed);
            plain.WordGapTimed += () => mix.AddPlain(" ", double.NaN, note, speed);
            deep.Text += t => netText.Append(t);
            bool got = false;
#if OLD
            deep.LetterTimed += (l, sec) => { mix.AddNet(l, l == " " ? sec : sec - early()); if (l != " ") newest = sec; };
            deep.Covered += (f, t) => { mix.Covered(f - early(), t - early()); got = true; };
#else
            deep.Reread += r =>
            {
                mix.Reread(r.Letters, r.From, r.Final, r.To, early());
                foreach (var l in r.Letters) if (l.Key != " ") newest = Math.Max(newest, l.Value);
                got = true;
            };
#endif
            var box = (RichTextBox)mix.Box;
            int block = rate / 10, changed = 0, readings = 0; double late = 0; int lates = 0;
            string before = "";
            var b = new short[block];
            long samples = (raw.Length - 44) / 2, silence = 18L * rate;
            for (long done = 0; done + block <= samples + silence; done += block)
            {
                for (int n = 0; n < block; n++) { long k = done + n; b[n] = k < samples ? BitConverter.ToInt16(raw, 44 + (int)(2 * k)) : (short)0; }
                plain.Process(b, block);
                note = plain.SignalPresent ? plain.ToneHz : 0;
                speed = plain.SignalPresent ? plain.Wpm : 0;
                double had = newest;
                deep.Process(b, block);
                deep.Note(note);
                if (!got) continue;
                got = false; readings++;
                if (newest > had) { late += (done + block) / (double)rate - newest; lates++; }
                string now = Bold(box);
                int same = 0;
                while (same < before.Length && same < now.Length && before[same] == now[same]) same++;
                if (same < before.Length)
                {
                    changed++;
                    int from = Math.Max(0, same - 20);
                    log.AppendFormat(CultureInfo.InvariantCulture, "{0} {1:F1} s: [{2}] -> [{3}]\n", name, (done + block) / (double)rate, before.Substring(from), now.Substring(Math.Min(from, now.Length)));
                }
                before = now;
            }
            string line = string.Format(CultureInfo.InvariantCulture, "{0}: {1} readings, bold text changed {2} times, newest bold letter {3:F1} s old when shown", name, readings, changed, lates > 0 ? late / lates : 0);
            log.Append(line).Append('\n'); Console.WriteLine(line);
            shown.Append(name).Append('\t').Append(Flat(new TextRange(box.Document.ContentStart, box.Document.ContentEnd).Text)).Append('\n');
            nets.Append(name).Append('\t').Append(Flat(netText.ToString())).Append('\n');
        }

        static string Bold(RichTextBox box)
        {
            var sb = new StringBuilder();
            foreach (Inline i in ((Paragraph)box.Document.Blocks.FirstBlock).Inlines)
            {
                var r = i as Run;
                if (r != null && r.FontWeight == FontWeights.Bold) sb.Append(r.Text);
            }
            return sb.ToString();
        }

        static string Flat(string s) { return s.Replace("\r", " ").Replace("\n", " ").Replace("\t", " "); }
    }
}
