using System;
using System.IO;

namespace HolyLogger.Tests
{
    // Recordings saved and played as MP3 (2026-12-12). Windows makes and reads them.
    public static class Mp3FileTests
    {
        static short[] Tone(int rate, int seconds)
        {
            var s = new short[rate * seconds];
            for (int i = 0; i < s.Length; i++) s[i] = (short)(8000 * Math.Sin(2 * Math.PI * 1000 * i / rate));
            return s;
        }

        static void InTempFolder(Action<string> run)
        {
            string dir = Path.Combine(Path.GetTempPath(), "HolyMp3Test_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try { run(dir); }
            finally { Directory.Delete(dir, true); }
        }

        static void IsTheTone(string path, int seconds)
        {
            short[] back; int rate;
            Check.True(AudioMessages.Load(path, out back, out rate), "loaded");
            Check.Near(seconds, back.Length / (double)rate, 0.15, "length");
            int crossings = 0;
            for (int i = rate / 2; i < rate * 3 / 2; i++) if ((back[i] >= 0) != (back[i - 1] >= 0)) crossings++;
            Check.Near(1000, crossings / 2.0, 3, "pitch");
        }

        [Test] public static void Every_recording_rate_comes_back_as_it_went()
        {
            InTempFolder(dir =>
            {
                foreach (uint rate in AudioMessages.VoiceRates)
                {
                    string path = Path.Combine(dir, rate + ".mp3");
                    Check.True(AudioMessages.Save(path, Tone((int)rate, 3), (int)rate), "saved at " + rate);
                    IsTheTone(path, 3);
                }
                Check.Equal(AudioMessages.VoiceRates.Length, Directory.GetFiles(dir).Length, "no leftover files");
            });
        }

        [Test] public static void A_QSO_recording_becomes_an_MP3()
        {
            InTempFolder(dir =>
            {
                string wav = Path.Combine(dir, "a.wav"), mp3 = Path.Combine(dir, "a.mp3");
                var w = new QsoWavWriter(wav, 22050);
                short[] tone = Tone(22050, 5);
                w.Write(tone, tone.Length);
                Check.True(w.Finish(), "wav finished");
                Check.True(Mp3File.FromRecordedWav(wav, mp3), "mp3 made");
                IsTheTone(mp3, 5);
                Check.True(new FileInfo(mp3).Length * 4 < new FileInfo(wav).Length, "much smaller");
            });
        }

        [Test] public static void A_changed_file_is_read_again_and_a_bad_one_is_refused()
        {
            InTempFolder(dir =>
            {
                string path = Path.Combine(dir, "a.mp3");
                AudioMessages.Save(path, Tone(22050, 2), 22050);
                IsTheTone(path, 2);
                AudioMessages.Save(path, Tone(22050, 4), 22050);
                IsTheTone(path, 4);
                File.WriteAllText(path, "not sound");
                short[] s; int rate;
                Check.False(AudioMessages.Load(path, out s, out rate), "bad file");
            });
        }

        static void WriteWav(string path, int format, int bits, bool extensible)
        {
            const int rate = 48000;
            short[] tone = Tone(rate, 2);
            int wide = bits / 8, fmt = extensible ? 40 : 16;
            using (var w = new BinaryWriter(File.Create(path)))
            {
                Action<string> id = t => w.Write(System.Text.Encoding.ASCII.GetBytes(t));
                id("RIFF"); w.Write(20 + fmt + tone.Length * wide); id("WAVE");
                id("fmt "); w.Write(fmt);
                w.Write((ushort)(extensible ? 0xFFFE : format)); w.Write((short)1);
                w.Write(rate); w.Write(rate * wide); w.Write((short)wide); w.Write((short)bits);
                if (extensible)
                {
                    w.Write((short)22); w.Write((short)bits); w.Write(4);
                    w.Write(new Guid(format, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71).ToByteArray());
                }
                id("data"); w.Write(tone.Length * wide);
                foreach (short s in tone)
                {
                    if (format == 3) w.Write(s / 32767f);
                    else if (bits == 8) w.Write((byte)((s >> 8) + 128));
                    else if (bits == 16) w.Write(s);
                    else if (bits == 24) { w.Write((byte)0); w.Write(s); }
                    else w.Write(s << 16);
                }
            }
        }

        [Test] public static void Every_common_WAV_plays_whatever_the_setting()
        {
            string was = Properties.Settings.Default.RecordingFormat;
            try
            {
                foreach (string setting in new[] { "WAV", "MP3" })
                {
                    Properties.Settings.Default.RecordingFormat = setting;
                    InTempFolder(dir =>
                    {
                        string path = Path.Combine(dir, "a.wav");
                        foreach (bool ext in new[] { false, true })
                        {
                            foreach (int bits in new[] { 8, 16, 24, 32 }) { WriteWav(path, 1, bits, ext); IsTheTone(path, 2); Loud(path); }
                            WriteWav(path, 3, 32, ext); IsTheTone(path, 2); Loud(path);
                        }
                        string mp3 = Path.Combine(dir, "a.mp3");
                        AudioMessages.Save(mp3, Tone(22050, 2), 22050);
                        IsTheTone(mp3, 2);
                    });
                }
            }
            finally { Properties.Settings.Default.RecordingFormat = was; }
        }

        static void Loud(string path)
        {
            short[] s; int rate; int peak = 0;
            AudioMessages.Load(path, out s, out rate);
            foreach (short v in s) peak = Math.Max(peak, Math.Abs((int)v));
            Check.Near(8000, peak, 300, "loudness");
        }

        [Test] public static void A_WAV_is_still_a_WAV()
        {
            InTempFolder(dir =>
            {
                string path = Path.Combine(dir, "a.wav");
                Check.True(AudioMessages.Save(path, Tone(22050, 2), 22050), "saved");
                Check.Equal((byte)'R', File.ReadAllBytes(path)[0]);
                IsTheTone(path, 2);
            });
        }
    }
}
