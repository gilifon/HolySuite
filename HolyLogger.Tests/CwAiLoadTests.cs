using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

namespace HolyLogger.Tests
{
    // THE AI FILES OF THE CW DECODER ARE READ ON THE READER'S OWN THREAD (2027-01-01): the window used to stand still for
    // 2 to 7 s while it opened. What is heard before the files are in must still be read, at its own time.
    public static class CwAiLoadTests
    {
        const BindingFlags All = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static FieldInfo F(string name) { return typeof(CwDeepDecoder).GetField(name, All); }

        // As the program is when it starts: nothing read yet. `folder` null = the program's own files.
        static void Fresh(string folder = null)
        {
            F("_shared").SetValue(null, null);
            F("_sharedWeak").SetValue(null, null);
            F("_tried").SetValue(null, false);
            if (F("_fileThere") != null) F("_fileThere").SetValue(null, null);
            if (F("_folder") != null) F("_folder").SetValue(null, folder ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data"));
        }

        static readonly Dictionary<char, string> Morse = new Dictionary<char, string>
        {
            {'C',"-.-."},{'Q',"--.-"},{'D',"-.."},{'E',"."},{'L',".-.."},{'1',".----"},{'A',".-"},{'B',"-..."},{'K',"-.-"},{'T',"-"},{'S',"..."}
        };

        // `text` at 20 WPM on 600 Hz, a little noise under it; 8000 samples a second.
        static short[] Sound(string text, double before, double after)
        {
            var keyed = new List<bool>();
            Action<bool, double> key = (on, dits) => keyed.AddRange(Enumerable.Repeat(on, (int)(dits * 0.06 * 8000)));
            keyed.AddRange(Enumerable.Repeat(false, (int)(before * 8000)));
            foreach (char c in text)
            {
                if (c == ' ') { key(false, 4); continue; }
                foreach (char m in Morse[c]) { key(true, m == '-' ? 3 : 1); key(false, 1); }
                key(false, 2);
            }
            keyed.AddRange(Enumerable.Repeat(false, (int)(after * 8000)));
            var rnd = new Random(1);
            double level = 0;
            return keyed.Select((on, i) =>
            {
                level += ((on ? 1 : 0) - level) * 0.02;
                return (short)(level * 9000 * Math.Sin(2 * Math.PI * 600 * i / 8000) + (rnd.NextDouble() - 0.5) * 200);
            }).ToArray();
        }

        [Test] public static void Opening_does_not_wait_for_the_files_and_loses_no_sound()
        {
            Fresh();
            Check.True(CwDeepDecoder.Available, "the AI file is beside the program");
            Check.True(F("_shared").GetValue(null) == null, "asking for it does not read it");

            // Held here until all the sound is given: a slow computer, where the files come in late.
            object loading = F("_loadGate").GetValue(null);
            Monitor.Enter(loading);
            var deep = new CwDeepDecoder(8000) { PitchHz = 600 };
            try
            {
                var gate = new object();
                var heard = new List<KeyValuePair<string, double>>();
                deep.Reread += s => { lock (gate) { heard.RemoveAll(h => h.Value >= s.From); heard.AddRange(s.Letters); } };
                // 2 s of silence, the call, 7 s of silence.
                short[] sound = Sound("CQ DE DL1ABC K", 2, 7);
                for (int at = 0; at < sound.Length; at += 400)
                {
                    deep.Process(sound.Skip(at).Take(400).ToArray(), Math.Min(400, sound.Length - at));
                    deep.Note(at > 16800 ? 600 : 0);
                }
                Check.True(F("_shared").GetValue(null) == null, "the sound was given before the files were in");
                Monitor.Exit(loading);

                string text = "";
                for (int i = 0; i < 1200 && !text.Contains("DL1ABC"); i++)
                {
                    Thread.Sleep(50);
                    lock (gate) text = string.Concat(heard.Select(h => h.Key));
                }
                Check.True(text.Contains("DL1ABC"), "what was heard while loading is read: \"" + text + "\"");
                lock (gate)
                {
                    double last = heard.Last(h => h.Key == "C").Value;
                    Check.True(Math.Abs(last - 9.7) < 0.5, "the last C is sent until 9.7 s, and read at " + last.ToString("F1"));
                }
                Check.True(CwDeepDecoder.Available, "still there once read");
            }
            finally { if (Monitor.IsEntered(loading)) Monitor.Exit(loading); deep.Dispose(); }
        }

        // CLEAR PRESSED WHILE THE AI IS READING: what it was reading is from before, and must not come into the empty text.
        [Test] public static void What_was_heard_before_Clear_does_not_come_back()
        {
            const BindingFlags Own = BindingFlags.Instance | BindingFlags.NonPublic;
            Func<string, FieldInfo> f = name => typeof(CwDeepDecoder).GetField(name, Own);
            Fresh();
            foreach (bool clear in new[] { true, false })
            {
                var deep = new CwDeepDecoder(8000) { PitchHz = 600 };
                try
                {
                    for (int i = 0; i < 1200 && f("_net").GetValue(deep) == null; i++) Thread.Sleep(50);
                    int readings = 0;
                    deep.Reread += s => Interlocked.Increment(ref readings);
                    object net = F("_sharedWeak").GetValue(null) ?? F("_shared").GetValue(null);
                    object reading = typeof(CwDeepNet).GetField("_forwardGate", Own).GetValue(net);
                    lock (reading)                                   // the AI is held in the middle of its reading
                    {
                        long before = (long)f("_nextRun").GetValue(deep);
                        for (int i = 0; i < 200 && before == 0; i++) { Thread.Sleep(10); before = (long)f("_nextRun").GetValue(deep); }
                        short[] sound = Sound("CQ DE DL1ABC K", 2, 7);
                        deep.Process(sound, sound.Length);
                        for (int i = 0; i < 500 && (long)f("_nextRun").GetValue(deep) == before; i++) Thread.Sleep(10);
                        Check.True((long)f("_nextRun").GetValue(deep) != before, "it is reading");
                        Thread.Sleep(300);
                        if (clear) deep.Reset();
                    }
                    for (int i = 0; i < 600 && (clear ? (bool)f("_resetAsked").GetValue(deep) : readings == 0); i++) Thread.Sleep(50);
                    Check.Equal(clear ? 0 : 1, Math.Min(1, readings), clear ? "nothing from before the Clear" : "without a Clear it is given out");

                    if (!clear) continue;                            // and it goes on reading what comes after
                    short[] next = Sound("TEST DE K", 1, 14);
                    for (int at = 0; at < next.Length; at += 800) deep.Process(next.Skip(at).Take(800).ToArray(), Math.Min(800, next.Length - at));
                    for (int i = 0; i < 600 && readings == 0; i++) Thread.Sleep(50);
                    Check.True(readings > 0, "the new sound is read");
                }
                finally { deep.Dispose(); }
            }
        }

        [Test] public static void Closed_and_opened_again_while_loading_reads_the_files_once()
        {
            Fresh();
            var first = new CwDeepDecoder(8000);
            first.Dispose();
            var second = new CwDeepDecoder(8000);
            var third = new CwDeepDecoder(8000);
            try
            {
                FieldInfo net = typeof(CwDeepDecoder).GetField("_net", BindingFlags.Instance | BindingFlags.NonPublic);
                for (int i = 0; i < 1200 && (net.GetValue(second) == null || net.GetValue(third) == null); i++) Thread.Sleep(50);
                Check.True(net.GetValue(second) != null, "the second has its network");
                Check.True(ReferenceEquals(net.GetValue(second), net.GetValue(third)), "both read with the same one");
            }
            finally { second.Dispose(); third.Dispose(); }
        }

        [Test] public static void A_broken_file_is_told_and_then_the_AI_is_not_offered()
        {
            string folder = Path.Combine(Path.GetTempPath(), "CwAiLoad" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                File.WriteAllText(Path.Combine(folder, CwDeepNet.WeightsFileName), "CWH2 cut short");
                Fresh(folder);
                Check.True(CwDeepDecoder.Available, "the file is there");
                var gate = new object();
                int told = 0;
                // Two at once: both wait for the one reading of the file, and both are told.
                CwDeepDecoder a, b;
                var hold = F("_loadGate").GetValue(null);
                lock (hold)
                {
                    a = new CwDeepDecoder(8000); b = new CwDeepDecoder(8000);
                    a.NotLoaded += () => { lock (gate) told++; };
                    b.NotLoaded += () => { lock (gate) told++; };
                }
                for (int i = 0; i < 400; i++) { Thread.Sleep(25); lock (gate) if (told == 2) break; }
                Check.Equal(2, told);
                Check.False(CwDeepDecoder.Available, "the window goes to Plain");
                a.Process(new short[400], 400); a.Reset(); a.Dispose(); b.Dispose();       // still safe to use

                Fresh(Path.Combine(folder, "nothing"));
                Check.False(CwDeepDecoder.Available, "no file, no AI");
            }
            finally { Fresh(); Directory.Delete(folder, true); }
        }
    }
}
