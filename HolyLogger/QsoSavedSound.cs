using System;
using System.IO;
using System.Threading.Tasks;

namespace HolyLogger
{
    // THE SOUND OF A SAVED QSO (his request, 2026-12-28). Options > General > Audio Alerts: a tick, a WAV or
    // MP3 file of his own and its volume. With no file chosen, or a file that has gone, it is a Windows chime:
    // a sound he asked for must never turn into silence. It plays on the alert sounds' device.
    internal static class QsoSavedSound
    {
        static readonly object _gate = new object();
        static AudioClipPlayer _playing;

        // The last file read, kept: an MP3 need not be decoded again for every QSO.
        static string _loadedKey;
        static short[] _samples;
        static int _rate;

        public static void PlayIfOn()
        {
            if (Properties.Settings.Default.QsoSavedSoundOn) Play();
        }

        // Never holds up the caller: reading the file and opening the sound card are done on another thread.
        public static void Play()
        {
            string file = Properties.Settings.Default.QsoSavedSoundFile;
            string device = Properties.Settings.Default.SoundOutputDevice;
            double level = Level(Properties.Settings.Default.QsoSavedSoundVolume);
            Task.Run(() =>
            {
                try
                {
                    lock (_gate)
                    {
                        if (_playing != null) _playing.Stop();   // a long sound does not run into the next one
                        _playing = null;
                        if (!Read(file, ChimePath))
                        {
                            if (level > 0) System.Media.SystemSounds.Asterisk.Play();
                            return;
                        }
                        string error;
                        _playing = AudioClipPlayer.Start(_samples, _rate, WaveOutPlayer.ResolveDeviceId(device), level, 0, null, out error);
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            });
        }

        internal static double Level(int percent)
        {
            return Math.Max(0, Math.Min(100, percent)) / 100.0;
        }

        internal static string ChimePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Windows Notify.wav"); }
        }

        static bool Read(string file, string chime)
        {
            short[] samples; int rate; string key;
            if (!Choose(file, chime, _loadedKey, out key, out samples, out rate)) return false;
            if (samples != null) { _loadedKey = key; _samples = samples; _rate = rate; }
            return true;
        }

        // His file, or the chime when his cannot be played. samples stays null when it is the one already read.
        internal static bool Choose(string file, string chime, string loadedKey, out string key, out short[] samples, out int rate)
        {
            key = null; samples = null; rate = 0;
            foreach (string path in new[] { (file ?? string.Empty).Trim(), chime })
            {
                if (path.Length == 0 || !File.Exists(path)) continue;
                key = path + "|" + File.GetLastWriteTimeUtc(path).Ticks;   // a file he changed is read again
                if (key == loadedKey) return true;
                if (AudioMessages.Load(path, out samples, out rate) && samples.Length > 0) return true;
                samples = null;
            }
            return false;
        }
    }
}
