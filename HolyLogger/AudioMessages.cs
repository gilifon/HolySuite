using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using Newtonsoft.Json;

namespace HolyLogger
{
    // ── THE FOUR SSB MESSAGES THIS PROGRAM PLAYS ITSELF (his design, 2026-11-25) ─────────────────────
    //
    // Until now the Msg buttons in SSB could only tell the radio to play a message recorded INTO the
    // radio - by the one CAT command a few makers document (see VoiceProfileFor in MainWindow). On every
    // other radio they did nothing at all. Now the operator records his four messages here, on the PC,
    // and the buttons key the radio by CAT and play the recording through the sound card that goes to
    // the radio. That works on any radio OmniRig can key.
    //
    // ONE SWITCH FOR ALL FOUR (his choice): the buttons play either these recordings or the radio's own
    // memory, never a mix. The keycaps carry a small picture of which - a computer or an SD card.
    //
    // ONLY FOUR. The CQ / Answer sets belong to CW and the digital modes, not to SSB (his correction).
    //
    // WHERE THEY LIVE: msg1.wav to msg4.wav and settings.json, in an AudioMessages folder next to the
    // log database. Plain 16-bit mono WAV files, so he can play them in any program, or copy them to
    // another PC. The settings are a file of their own rather than Properties.Settings, so the recordings
    // and what they need to play travel together.
    internal static class AudioMessages
    {
        public const int Count = 4;

        // The longest message that may be recorded. A minute is far more than a CQ needs; the cap is there
        // so a Record left running does not fill the disk, and so a message keys the radio for a bounded
        // time.
        public const int MaxSeconds = 60;

        // Voice wants more than the CW decoder's 8000 a second - he listens to these on his speakers. 22050
        // is clean speech and still small; the rest are for a device that refuses it.
        public static readonly uint[] VoiceRates = { 22050, 16000, 44100, 48000, 11025, 8000 };

        public sealed class Config
        {
            public bool UsePc { get; set; }
            public string InputDevice { get; set; } = string.Empty;
            public string RadioDevice { get; set; } = string.Empty;
            public double RadioLevel { get; set; } = 0.5;      // 0 .. 1
            public string SpeakerDevice { get; set; } = string.Empty;
            public bool TrimSilence { get; set; } = true;

            // HOW THE TRANSMITTER IS SWITCHED ON (his request, 2026-11-25) - for radios with no CAT:
            //   CAT  - OmniRig's transmit command (the default; needs CAT working).
            //   PORT - a COM port's RTS or DTR line, through the transistor or opto-coupler in an
            //          interface box to the radio's PTT.
            //   VOX  - nothing at all: the radio's own VOX hears the message and transmits.
            public string PttVia { get; set; } = PttCat;
            public string PttPort { get; set; } = string.Empty;
            public string PttLine { get; set; } = "RTS";

            // THE FILE EACH KEY PLAYS (his request, 2026-11-26): any WAV or MP3 file he chooses -
            // recorded here and saved where he said, or one he picked with Browse. Index 0 is Msg1.
            // Null in a settings file from before this, which is how the old msg1-4.wav get adopted.
            public List<string> MessageFiles { get; set; }

            // Where Save As and Browse open next time: the folder he last saved to or picked from.
            public string LastFolder { get; set; } = string.Empty;

            // The same for the Record / Play buttons over the Msg keys - their own folder, so saving a
            // QSO does not move where the Msg recordings open.
            public string QsoFolder { get; set; } = string.Empty;

            // THE KEYS' NAMES WHILE THEY PLAY PC FILES (his request, 2026-11-26). The radio's memory
            // keeps its own names (VoiceMsgLabelsJson); these are a second set, so switching the source
            // switches the names. Null until first used, when they start as copies of the radio names.
            public List<string> PcButtonNames { get; set; }

            // THE RADIO MENU ITEMS HOLYLOGGER SWITCHED TO "USB ALONE" FOR A MESSAGE, and what each was
            // before (his request, 2026-12-01). Written BEFORE the radio is changed and cleared only once
            // the old values are back, so a crash or a lost CAT link in the middle still gets them put back
            // - see MainWindow.AudioMessages, PutBackRadioInput.
            public RadioInputRestore PendingRadioRestore { get; set; }
        }

        public sealed class RadioInputRestore
        {
            public string Radio { get; set; }                         // the radio's name as OmniRig gives it
            public List<string> Asks { get; set; } = new List<string>();   // TxAudioItem.Ask of each changed item
            public List<int> Values { get; set; } = new List<int>();       // its value before HolyLogger changed it
        }

        public const string PttCat = "CAT", PttPort = "PORT", PttVox = "VOX";

        public static string PttVia
        {
            get
            {
                string v = (Settings.PttVia ?? string.Empty).Trim().ToUpperInvariant();
                return v == PttPort || v == PttVox ? v : PttCat;
            }
        }

        static Config _config;
        static string _folder;

        /// <summary>Raised when the source switch changes, so the keycaps can redraw their picture.</summary>
        public static event Action SourceChanged;

        public static string Folder
        {
            get
            {
                if (_folder == null)
                {
                    var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(Assembly.GetExecutingAssembly().Location);
                    string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    _folder = Path.Combine(appData, fvi.CompanyName ?? "HolyLogger", fvi.ProductName ?? "HolyLogger", "AudioMessages");
                }
                return _folder;
            }
        }

        static string ConfigPath { get { return Path.Combine(Folder, "settings.json"); } }

        public static Config Settings
        {
            get
            {
                if (_config == null)
                {
                    try
                    {
                        if (File.Exists(ConfigPath))
                            _config = JsonConvert.DeserializeObject<Config>(File.ReadAllText(ConfigPath));
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                    if (_config == null) _config = new Config();
                    AdoptOldRecordings(_config);
                }
                return _config;
            }
        }

        public static void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(ConfigPath, JsonConvert.SerializeObject(Settings, Formatting.Indented));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // The PLAY button over the Msg keys shows only when the card to the radio is there.
            var saved = SettingsSaved;
            if (saved != null)
            {
                try { saved(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        /// <summary>Raised after the settings were written - for example, a new sound card to the radio.</summary>
        public static event Action SettingsSaved;

        /// <summary>True: the Msg buttons play the recordings on this PC. False: the radio's own memory.</summary>
        public static bool UsePc
        {
            get { return Settings.UsePc; }
            set
            {
                if (Settings.UsePc == value) return;
                Settings.UsePc = value;
                SaveSettings();
                var raise = SourceChanged;
                if (raise != null) raise();
            }
        }

        /// <summary>Tells the main window something that decides whether the buttons can send has changed.</summary>
        public static void RaiseChanged()
        {
            var raise = SourceChanged;
            if (raise != null) raise();
        }

        // Where recordings were kept before he chose his own files (2026-11-25 to 26).
        static string OldFilePath(int n) { return Path.Combine(Folder, "msg" + n + ".wav"); }

        // RECORDINGS MADE BEFORE THE KEYS HAD FILES OF THEIR OWN are kept: each becomes its key's file,
        // once. After that an empty entry means he cleared it, and it stays empty.
        static void AdoptOldRecordings(Config cfg)
        {
            if (cfg.MessageFiles != null) { while (cfg.MessageFiles.Count < Count) cfg.MessageFiles.Add(string.Empty); return; }
            cfg.MessageFiles = new List<string>();
            bool any = false;
            for (int n = 1; n <= Count; n++)
            {
                string old = OldFilePath(n);
                bool there = false;
                try { there = File.Exists(old); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                cfg.MessageFiles.Add(there ? old : string.Empty);
                any |= there;
            }
            if (any) SaveSettings();
        }

        // The PC set of names, made on first use as a copy of the radio set so no key goes blank.
        static List<string> PcNames()
        {
            var cfg = Settings;
            if (cfg.PcButtonNames == null)
            {
                cfg.PcButtonNames = new List<string>(CwKeyboardWindow.ReadLabels(CwKeyboardWindow.VoiceMsgLabelsSetting, Count));
                SaveSettings();
            }
            while (cfg.PcButtonNames.Count < Count) cfg.PcButtonNames.Add(string.Empty);
            return cfg.PcButtonNames;
        }

        /// <summary>Key n's name while the keys play PC files.</summary>
        public static string PcName(int n)
        {
            if (n < 1 || n > Count) return string.Empty;
            return (PcNames()[n - 1] ?? string.Empty).Trim();
        }

        public static void SetPcName(int n, string name)
        {
            if (n < 1 || n > Count) return;
            PcNames()[n - 1] = (name ?? string.Empty).Trim();
            SaveSettings();
        }

        /// <summary>The file key n plays, or empty when none is chosen.</summary>
        public static string FilePath(int n)
        {
            var files = Settings.MessageFiles;
            if (n < 1 || n > Count || files == null || files.Count < n) return string.Empty;
            return (files[n - 1] ?? string.Empty).Trim();
        }

        /// <summary>Sets (or, with null / empty, clears) the file key n plays. The file itself is not touched.</summary>
        public static void SetFile(int n, string path)
        {
            if (n < 1 || n > Count) return;
            var files = Settings.MessageFiles;
            while (files.Count < Count) files.Add(string.Empty);
            files[n - 1] = path ?? string.Empty;
            SaveSettings();
        }

        public static bool HasRecording(int n)
        {
            string path = FilePath(n);
            if (path.Length == 0) return false;
            try { return File.Exists(path); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        /// <summary>Length of a recording in seconds, or 0 when there is none.</summary>
        public static double LengthSeconds(int n)
        {
            short[] s; int rate;
            if (!Load(n, out s, out rate) || rate <= 0) return 0;
            return s.Length / (double)rate;
        }

        // ── WAV FILES ──────────────────────────────────────────────────────────────────────────────

        /// <summary>Writes a recording to the file he chose - an MP3 when its name ends in .mp3, else a WAV.</summary>
        public static bool Save(string path, short[] samples, int rate)
        {
            if (Mp3File.IsMp3(path)) return Mp3File.Save(path, samples, rate);
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string temp = path + ".tmp";
                using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write))
                using (var w = new BinaryWriter(fs))
                {
                    int dataBytes = samples.Length * 2;
                    w.Write(new[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F' });
                    w.Write(36 + dataBytes);
                    w.Write(new[] { (byte)'W', (byte)'A', (byte)'V', (byte)'E' });
                    w.Write(new[] { (byte)'f', (byte)'m', (byte)'t', (byte)' ' });
                    w.Write(16);
                    w.Write((short)1);          // PCM
                    w.Write((short)1);          // mono
                    w.Write(rate);
                    w.Write(rate * 2);
                    w.Write((short)2);
                    w.Write((short)16);
                    w.Write(new[] { (byte)'d', (byte)'a', (byte)'t', (byte)'a' });
                    w.Write(dataBytes);
                    foreach (short s in samples) w.Write(s);
                }
                // Written to the side and then moved over the old one, so a failed write never leaves
                // half a message behind.
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        /// <summary>
        /// Reads a recording as mono 16-bit samples. A file he put there himself in stereo is mixed down;
        /// a WAV may be 8, 16, 24 or 32-bit, or 32-bit float. An MP3 is read by Windows (Mp3File). The choice
        /// in Options > General has no say here: both kinds always play (his ruling, 2026-12-12).
        /// </summary>
        public static bool Load(int n, out short[] samples, out int rate)
        {
            return Load(FilePath(n), out samples, out rate);
        }

        /// <summary>The same, for any file - Browse asks it whether a file he picked can be played.</summary>
        public static bool Load(string path, out short[] samples, out int rate)
        {
            samples = null; rate = 0;
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
                if (Mp3File.IsMp3(path)) return Mp3File.Load(path, out samples, out rate);
                byte[] b = File.ReadAllBytes(path);
                if (b.Length < 12 || b[0] != 'R' || b[1] != 'I' || b[2] != 'F' || b[3] != 'F'
                    || b[8] != 'W' || b[9] != 'A' || b[10] != 'V' || b[11] != 'E') return false;

                int channels = 0, bits = 0, format = 0;
                int pos = 12;
                while (pos + 8 <= b.Length)
                {
                    string id = System.Text.Encoding.ASCII.GetString(b, pos, 4);
                    int size = BitConverter.ToInt32(b, pos + 4);
                    int body = pos + 8;
                    if (size < 0) break;
                    if (body + size > b.Length) size = b.Length - body;   // a file cut short still plays what it has

                    if (id == "fmt " && size >= 16)
                    {
                        format = BitConverter.ToUInt16(b, body);
                        channels = BitConverter.ToUInt16(b, body + 2);
                        rate = BitConverter.ToInt32(b, body + 4);
                        bits = BitConverter.ToUInt16(b, body + 14);
                        // "Extensible": the real kind is the start of the long id further on.
                        if (format == 0xFFFE && size >= 26) format = BitConverter.ToUInt16(b, body + 24);
                    }
                    else if (id == "data")
                    {
                        bool whole = format == 1 && (bits == 8 || bits == 16 || bits == 24 || bits == 32);
                        bool real = format == 3 && bits == 32;
                        if ((!whole && !real) || channels < 1) return false;
                        int wide = bits / 8;
                        int frames = size / (wide * channels);
                        samples = new short[frames];
                        for (int i = 0; i < frames; i++)
                        {
                            int sum = 0;
                            for (int c = 0; c < channels; c++)
                                sum += OneSample(b, body + (i * channels + c) * wide, bits, real);
                            samples[i] = (short)(sum / channels);
                        }
                        return rate > 0;
                    }
                    pos = body + size + (size & 1);
                }
                return false;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); samples = null; rate = 0; return false; }
        }

        // One sample of any of those WAV kinds, as 16-bit: the two top bytes, or the float scaled up.
        static short OneSample(byte[] b, int at, int bits, bool real)
        {
            if (real)
            {
                float f = BitConverter.ToSingle(b, at);
                if (float.IsNaN(f)) return 0;
                return (short)(Math.Max(-1f, Math.Min(1f, f)) * short.MaxValue);
            }
            if (bits == 8) return (short)((b[at] - 128) << 8);      // 8-bit WAV has no minus sign: 128 is silence
            return BitConverter.ToInt16(b, at + bits / 8 - 2);
        }

        // ── SILENCE AT THE ENDS ───────────────────────────────────────────────────────────────────────
        //
        // The second between pressing Record and starting to speak, and between finishing and pressing
        // Stop, is dead air on the band. Cut off, with a fifth of a second kept each side so the first and
        // last syllables are not clipped. "Quiet" is judged against the recording's own loudest moment, so
        // a soft voice and a loud one are cut the same way.
        public static short[] TrimSilence(short[] s, int rate)
        {
            if (s == null || s.Length == 0 || rate <= 0) return s;
            int peak = 0;
            foreach (short v in s) { int a = Math.Abs((int)v); if (a > peak) peak = a; }
            if (peak < 300) return s;                            // nothing but noise: leave it for him to hear
            int threshold = Math.Max(300, peak / 12);

            int window = Math.Max(1, rate / 50);                 // 20 ms
            int first = -1, last = -1;
            for (int i = 0; i < s.Length; i += window)
            {
                int end = Math.Min(s.Length, i + window), loud = 0;
                for (int j = i; j < end; j++) { int a = Math.Abs((int)s[j]); if (a > loud) loud = a; }
                if (loud >= threshold) { if (first < 0) first = i; last = end; }
            }
            if (first < 0) return s;

            int keep = rate / 5;
            first = Math.Max(0, first - keep);
            last = Math.Min(s.Length, last + keep);
            var trimmed = new short[last - first];
            Array.Copy(s, first, trimmed, 0, trimmed.Length);
            return trimmed;
        }
    }

    // ── PLAYS ONE RECORDING TO ONE SOUND CARD, AND CAN BE STOPPED ────────────────────────────────────
    //
    // WaveOutPlayer plays a file and cannot be stopped or turned down; a message going over the air must
    // be both. The whole clip goes to the device in one buffer - a minute of 22 kHz voice is 2.6 MB - and
    // a background thread waits for the device to say it is done, or for Stop.
    internal sealed class AudioClipPlayer
    {
        const uint WHDR_DONE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        class WAVEFORMATEX
        {
            public ushort wFormatTag;
            public ushort nChannels;
            public uint nSamplesPerSec;
            public uint nAvgBytesPerSec;
            public ushort nBlockAlign;
            public ushort wBitsPerSample;
            public ushort cbSize;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WAVEHDR
        {
            public IntPtr lpData;
            public uint dwBufferLength;
            public uint dwBytesRecorded;
            public IntPtr dwUser;
            public uint dwFlags;
            public uint dwLoops;
            public IntPtr lpNext;
            public IntPtr reserved;
        }

        [DllImport("winmm.dll")] static extern uint waveOutOpen(out IntPtr hWaveOut, uint deviceID, WAVEFORMATEX fmt, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] static extern uint waveOutPrepareHeader(IntPtr hWaveOut, IntPtr hdr, uint cbSize);
        [DllImport("winmm.dll")] static extern uint waveOutWrite(IntPtr hWaveOut, IntPtr hdr, uint cbSize);
        [DllImport("winmm.dll")] static extern uint waveOutUnprepareHeader(IntPtr hWaveOut, IntPtr hdr, uint cbSize);
        [DllImport("winmm.dll")] static extern uint waveOutReset(IntPtr hWaveOut);
        [DllImport("winmm.dll")] static extern uint waveOutClose(IntPtr hWaveOut);

        readonly ManualResetEvent _stop = new ManualResetEvent(false);
        volatile bool _finished;

        public bool IsPlaying { get { return !_finished; } }

        AudioClipPlayer() { }

        /// <summary>
        /// Starts playing. level 0..1 scales the samples (1 = as recorded). leadMs of silence goes first -
        /// the time a radio needs to change over to transmit before the first word. onFinished runs once,
        /// on a background thread, when the clip has played out or was stopped. Returns null with a
        /// plain-words reason when the device cannot be opened (onFinished is then not called).
        /// </summary>
        public static AudioClipPlayer Start(short[] samples, int rate, uint deviceId, double level, int leadMs,
                                            Action onFinished, out string error)
        {
            error = null;
            if (samples == null || samples.Length == 0 || rate <= 0) { error = "The recording is empty."; return null; }

            level = Math.Max(0, Math.Min(1, level));
            int lead = Math.Max(0, rate * leadMs / 1000);
            int tail = rate / 20;                                   // 50 ms, so the last word is not cut by the switch back
            byte[] data = new byte[(lead + samples.Length + tail) * 2];
            for (int i = 0; i < samples.Length; i++)
            {
                int v = (int)Math.Round(samples[i] * level);
                if (v > short.MaxValue) v = short.MaxValue; else if (v < short.MinValue) v = short.MinValue;
                int at = (lead + i) * 2;
                data[at] = (byte)(v & 0xFF);
                data[at + 1] = (byte)((v >> 8) & 0xFF);
            }

            var fmt = new WAVEFORMATEX
            {
                wFormatTag = 1, nChannels = 1, nSamplesPerSec = (uint)rate,
                nAvgBytesPerSec = (uint)rate * 2, nBlockAlign = 2, wBitsPerSample = 16, cbSize = 0
            };

            IntPtr hwo;
            uint r = waveOutOpen(out hwo, deviceId, fmt, IntPtr.Zero, IntPtr.Zero, 0);
            if (r != 0 || hwo == IntPtr.Zero)
            {
                error = r == 4 ? "Another program is using this sound card." : "This sound card cannot be opened.";
                Log.Warn("VOICE MSG  sound card " + deviceId + " did not open: waveOutOpen code " + r);
                return null;
            }

            var player = new AudioClipPlayer
            {
                _onFinished = onFinished,
                _maxMs = data.Length / 2.0 * 1000.0 / rate + 3000
            };
            var thread = new Thread(() => player.Run(hwo, data)) { IsBackground = true, Name = "AudioClipPlayer" };
            thread.Start();
            return player;
        }

        public void Stop() { try { _stop.Set(); } catch (Exception swallowed) { Log.Swallow(swallowed); } }

        void Run(IntPtr hwo, byte[] data)
        {
            GCHandle pin = default(GCHandle);
            IntPtr hdr = IntPtr.Zero;
            bool prepared = false;
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            string how = "?";                       // how the sound ended, for the log
            var started = DateTime.UtcNow;
            try
            {
                pin = GCHandle.Alloc(data, GCHandleType.Pinned);
                // The header lives in unmanaged memory: the driver writes its DONE flag into it while we
                // wait, and a managed struct is free to move.
                hdr = Marshal.AllocHGlobal(hdrSize);
                var h = new WAVEHDR { lpData = pin.AddrOfPinnedObject(), dwBufferLength = (uint)data.Length };
                Marshal.StructureToPtr(h, hdr, false);

                uint r = waveOutPrepareHeader(hwo, hdr, (uint)hdrSize);
                if (r != 0) { how = "the sound card refused it (prepare code " + r + ")"; return; }
                prepared = true;
                r = waveOutWrite(hwo, hdr, (uint)hdrSize);
                if (r != 0) { how = "the sound card refused it (write code " + r + ")"; return; }

                // Done, stopped, or the clip's own length and some to spare - a device that never says
                // DONE must not keep the radio keyed.
                started = DateTime.UtcNow;
                while (true)
                {
                    if (_stop.WaitOne(20)) { how = "stopped"; break; }
                    var now = (WAVEHDR)Marshal.PtrToStructure(hdr, typeof(WAVEHDR));
                    if ((now.dwFlags & WHDR_DONE) != 0) { how = "played to the end"; break; }
                    if ((DateTime.UtcNow - started).TotalMilliseconds > _maxMs) { how = "the sound card never said it was done - cut off"; break; }
                }
            }
            catch (Exception swallowed) { how = "error " + swallowed.GetType().Name; Log.Swallow(swallowed); }
            finally
            {
                Log.Warn("VOICE MSG  sound out: " + how + " after " + (int)(DateTime.UtcNow - started).TotalMilliseconds + " ms");
                try { waveOutReset(hwo); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                if (prepared) try { waveOutUnprepareHeader(hwo, hdr, (uint)hdrSize); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                try { waveOutClose(hwo); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                if (hdr != IntPtr.Zero) Marshal.FreeHGlobal(hdr);
                if (pin.IsAllocated) pin.Free();
                _finished = true;
                var done = _onFinished;
                if (done != null) try { done(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        double _maxMs;
        Action _onFinished;
    }

    // ── MP3 FILES (his request, 2026-12-12) ──────────────────────────────────────────────────────────
    //
    // Options > General > "Save recordings as": WAV or MP3. Both kinds always play. Windows itself makes and
    // reads the MP3 (Media Foundation), so nothing is shipped or installed for it. A Windows "N" edition
    // without Microsoft's Media Feature Pack has no Media Foundation: every call here then returns false
    // and the caller keeps the WAV.
    internal static class Mp3File
    {
        public const string Extension = ".mp3";

        /// <summary>The choice in Options > General: true = new recordings are offered as MP3.</summary>
        public static bool Preferred
        {
            get { return string.Equals(Properties.Settings.Default.RecordingFormat, "MP3", StringComparison.OrdinalIgnoreCase); }
        }

        /// <summary>".mp3" or ".wav", as chosen in Options > General.</summary>
        public static string PreferredExtension { get { return Preferred ? Extension : ".wav"; } }

        public static bool IsMp3(string path)
        {
            return (path ?? string.Empty).EndsWith(Extension, StringComparison.OrdinalIgnoreCase);
        }

        // What the Open windows show, and what the Save As windows offer - the chosen kind first.
        public const string OpenFilter = "Sound files (*.wav;*.mp3)|*.wav;*.mp3";
        public static string SaveFilter
        {
            get
            {
                const string wav = "WAV sound file (*.wav)|*.wav", mp3 = "MP3 sound file (*.mp3)|*.mp3";
                return Preferred ? mp3 + "|" + wav : wav + "|" + mp3;
            }
        }

        /// <summary>Writes mono 16-bit samples as an MP3 file. False when it could not be made.</summary>
        public static bool Save(string path, short[] samples, int rate)
        {
            int at = 0;
            return Encode(path, rate, block =>
            {
                int n = Math.Min(block.Length, samples.Length - at);
                Array.Copy(samples, at, block, 0, n);
                at += n;
                return n;
            });
        }

        /// <summary>
        /// Makes an MP3 of a WAV file QsoWavWriter wrote (44-byte header, 16-bit mono), a little at a time:
        /// an hour's recording is never all in memory. The WAV is left where it is.
        /// </summary>
        public static bool FromRecordedWav(string wavPath, string mp3Path)
        {
            try
            {
                using (var fs = new FileStream(wavPath, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (var r = new BinaryReader(fs))
                {
                    fs.Seek(24, SeekOrigin.Begin);
                    int rate = r.ReadInt32();
                    fs.Seek(44, SeekOrigin.Begin);
                    return Encode(mp3Path, rate, block =>
                    {
                        byte[] b = r.ReadBytes(block.Length * 2);
                        Buffer.BlockCopy(b, 0, block, 0, b.Length & ~1);
                        return b.Length / 2;
                    });
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // next fills the block and says how many samples it put there; 0 = the end.
        static bool Encode(string path, int rate, Func<short[], int> next)
        {
            string temp = path + ".tmp" + Extension;      // Windows picks the file kind by the ending
            IMFSinkWriter writer = null;
            bool started = false;
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                MFStartup(MF_VERSION, 0);
                started = true;

                // The encoder takes only some rates. The low ones a sound card may have fallen back to are
                // raised by a whole number of times, with straight lines between the samples.
                int times = TimesFor(rate);
                int outRate = rate * times;

                MFCreateSinkWriterFromURL(temp, null, null, out writer);
                IMFMediaType mp3 = AudioType(Mp3Subtype, outRate);
                mp3.SetUINT32(AvgBytesPerSecond, BytesPerSecond);
                int stream;
                writer.AddStream(mp3, out stream);
                IMFMediaType pcm = AudioType(PcmSubtype, outRate);
                pcm.SetUINT32(BitsPerSample, 16);
                pcm.SetUINT32(BlockAlignment, 2);
                pcm.SetUINT32(AvgBytesPerSecond, outRate * 2);
                writer.SetInputMediaType(stream, pcm, null);
                writer.BeginWriting();

                var block = new short[16384];
                var raised = new short[block.Length * times];
                long done = 0;
                short last = 0;
                int n;
                while ((n = next(block)) > 0)
                {
                    short[] data = block;
                    int count = n;
                    if (times > 1)
                    {
                        for (int i = 0; i < n; i++)
                        {
                            for (int k = 1; k <= times; k++)
                                raised[i * times + k - 1] = (short)(last + (block[i] - last) * k / times);
                            last = block[i];
                        }
                        data = raised;
                        count = n * times;
                    }

                    IMFMediaBuffer buffer;
                    MFCreateMemoryBuffer(count * 2, out buffer);
                    IntPtr p; int max, cur;
                    buffer.Lock(out p, out max, out cur);
                    Marshal.Copy(data, 0, p, count);
                    buffer.Unlock();
                    buffer.SetCurrentLength(count * 2);
                    IMFSample sample;
                    MFCreateSample(out sample);
                    sample.AddBuffer(buffer);
                    sample.SetSampleTime(done * 10000000L / outRate);
                    sample.SetSampleDuration(count * 10000000L / outRate);
                    writer.WriteSample(stream, sample);
                    done += count;
                    // Given back now, not when .NET gets round to it: an hour is thousands of these.
                    Marshal.ReleaseComObject(sample);
                    Marshal.ReleaseComObject(buffer);
                }
                if (done == 0) return false;
                writer.DoFinalize();
                Marshal.ReleaseComObject(writer);          // closes the file
                writer = null;

                // Written to the side and then moved over the old one, as with a WAV.
                if (File.Exists(path)) File.Delete(path);
                File.Move(temp, path);
                return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
            finally
            {
                if (writer != null) try { Marshal.ReleaseComObject(writer); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                try { if (File.Exists(temp)) File.Delete(temp); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                if (started) try { MFShutdown(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        const int BytesPerSecond = 8000;      // 64 kbit/s: clean speech

        static int TimesFor(int rate)
        {
            foreach (int times in new[] { 1, 2, 3, 4, 6 })
                if (rate * times == 44100 || rate * times == 48000 || rate * times == 32000) return times;
            return 1;                         // unknown rate: the encoder says yes or no itself
        }

        // THE SHORT ONES ARE REMEMBERED: the Msg recordings are read again on every press and every time their
        // lengths are shown, and unpacking an MP3 takes a moment. A file changed on disk is read afresh.
        // The samples are shared, so nobody may write into them.
        sealed class Read { public DateTime Written; public long Size; public short[] Samples; public int Rate; }
        static readonly Dictionary<string, Read> _read = new Dictionary<string, Read>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Reads an MP3 as mono 16-bit samples. False when it is not one Windows can read.</summary>
        public static bool Load(string path, out short[] samples, out int rate)
        {
            samples = null; rate = 0;
            try
            {
                var info = new FileInfo(path);
                DateTime written = info.LastWriteTimeUtc;
                long size = info.Length;
                lock (_read)
                {
                    Read old;
                    if (_read.TryGetValue(path, out old) && old.Written == written && old.Size == size)
                    {
                        samples = old.Samples; rate = old.Rate;
                        return true;
                    }
                }
                if (!Decode(path, out samples, out rate)) return false;
                if (samples.Length <= rate * (AudioMessages.MaxSeconds + 1))
                    lock (_read)
                    {
                        if (_read.Count >= 8) _read.Clear();
                        _read[path] = new Read { Written = written, Size = size, Samples = samples, Rate = rate };
                    }
                return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); samples = null; rate = 0; return false; }
        }

        static bool Decode(string path, out short[] samples, out int rate)
        {
            samples = null; rate = 0;
            IMFSourceReader reader = null;
            bool started = false;
            try
            {
                MFStartup(MF_VERSION, 0);
                started = true;
                MFCreateSourceReaderFromURL(path, null, out reader);

                IMFMediaType want;
                MFCreateMediaType(out want);
                want.SetGUID(MajorType, AudioMajor);
                want.SetGUID(Subtype, PcmSubtype);
                want.SetUINT32(BitsPerSample, 16);
                reader.SetCurrentMediaType(FirstAudioStream, IntPtr.Zero, want);

                int channels = 0;
                short[] all = new short[1 << 20];
                int have = 0;
                byte[] bytes = new byte[0];
                ReadFormat(reader, out rate, out channels);
                while (true)
                {
                    int actual, flags; long time; IMFSample sample;
                    reader.ReadSample(FirstAudioStream, 0, out actual, out flags, out time, out sample);
                    if ((flags & ReaderError) != 0) return false;
                    if ((flags & ReaderTypeChanged) != 0)
                    {
                        int newRate;
                        ReadFormat(reader, out newRate, out channels);
                        if (have == 0) rate = newRate;
                        else if (newRate != rate) return false;
                    }
                    if (sample != null)
                    {
                        IMFMediaBuffer buffer;
                        sample.ConvertToContiguousBuffer(out buffer);
                        IntPtr p; int max, len;
                        buffer.Lock(out p, out max, out len);
                        if (bytes.Length < len) bytes = new byte[len];
                        Marshal.Copy(p, bytes, 0, len);
                        buffer.Unlock();
                        Marshal.ReleaseComObject(buffer);
                        Marshal.ReleaseComObject(sample);

                        int frames = len / (2 * channels);
                        if (have + frames > all.Length) Array.Resize(ref all, Math.Max(all.Length * 2, have + frames));
                        for (int i = 0; i < frames; i++)
                        {
                            int sum = 0;
                            for (int c = 0; c < channels; c++) sum += BitConverter.ToInt16(bytes, (i * channels + c) * 2);
                            all[have++] = (short)(sum / channels);
                        }
                    }
                    if ((flags & ReaderEnd) != 0) break;
                }
                if (have == 0 || rate <= 0) return false;
                Array.Resize(ref all, have);
                samples = all;
                return true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); samples = null; rate = 0; return false; }
            finally
            {
                if (reader != null) try { Marshal.ReleaseComObject(reader); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                if (started) try { MFShutdown(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        static void ReadFormat(IMFSourceReader reader, out int rate, out int channels)
        {
            IMFMediaType now;
            reader.GetCurrentMediaType(FirstAudioStream, out now);
            now.GetUINT32(SamplesPerSecond, out rate);
            now.GetUINT32(NumChannels, out channels);
            if (channels < 1) throw new InvalidDataException("no channels");
        }

        static IMFMediaType AudioType(Guid subtype, int rate)
        {
            IMFMediaType t;
            MFCreateMediaType(out t);
            t.SetGUID(MajorType, AudioMajor);
            t.SetGUID(Subtype, subtype);
            t.SetUINT32(SamplesPerSecond, rate);
            t.SetUINT32(NumChannels, 1);
            return t;
        }

        // ── Windows Media Foundation ────────────────────────────────────────────────────────────────
        const int MF_VERSION = 0x00020070;
        const int FirstAudioStream = unchecked((int)0xFFFFFFFD);
        const int ReaderError = 0x1, ReaderEnd = 0x2, ReaderTypeChanged = 0x20;

        static readonly Guid MajorType = new Guid("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
        static readonly Guid Subtype = new Guid("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
        static readonly Guid NumChannels = new Guid("37e48bf5-645e-4c5b-89de-ada9e29b696a");
        static readonly Guid SamplesPerSecond = new Guid("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
        static readonly Guid AvgBytesPerSecond = new Guid("1aab75c8-cfef-451c-ab95-ac034b8e1731");
        static readonly Guid BlockAlignment = new Guid("322de230-9eeb-43bd-ab7a-ff412251541d");
        static readonly Guid BitsPerSample = new Guid("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
        static readonly Guid AudioMajor = new Guid("73647561-0000-0010-8000-00AA00389B71");
        static readonly Guid PcmSubtype = new Guid("00000001-0000-0010-8000-00AA00389B71");
        static readonly Guid Mp3Subtype = new Guid("00000055-0000-0010-8000-00AA00389B71");

        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFStartup(int version, int flags);
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFShutdown();
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMediaType(out IMFMediaType type);
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateSample(out IMFSample sample);
        [DllImport("mfplat.dll", PreserveSig = false)] static extern void MFCreateMemoryBuffer(int size, out IMFMediaBuffer buffer);
        [DllImport("mfreadwrite.dll", PreserveSig = false, CharSet = CharSet.Unicode)]
        static extern void MFCreateSourceReaderFromURL(string url, [MarshalAs(UnmanagedType.IUnknown)] object attributes, out IMFSourceReader reader);
        [DllImport("mfreadwrite.dll", PreserveSig = false, CharSet = CharSet.Unicode)]
        static extern void MFCreateSinkWriterFromURL(string url, [MarshalAs(UnmanagedType.IUnknown)] object stream,
                                                     [MarshalAs(UnmanagedType.IUnknown)] object attributes, out IMFSinkWriter writer);

        // COM calls go by POSITION in the interface, so every method must be counted: the ones not used
        // here stand as empty places (_1, _2 ...).
        [ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaType
        {
            void _1(); void _2(); void _3(); void _4();
            void GetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, out int value);
            void _6(); void _7(); void _8(); void _9(); void _10(); void _11(); void _12(); void _13(); void _14();
            void _15(); void _16(); void _17(); void _18();
            void SetUINT32([MarshalAs(UnmanagedType.LPStruct)] Guid key, int value);
            void _20(); void _21();
            void SetGUID([MarshalAs(UnmanagedType.LPStruct)] Guid key, [MarshalAs(UnmanagedType.LPStruct)] Guid value);
        }

        [ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSample
        {
            void _1(); void _2(); void _3(); void _4(); void _5(); void _6(); void _7(); void _8(); void _9(); void _10();
            void _11(); void _12(); void _13(); void _14(); void _15(); void _16(); void _17(); void _18(); void _19(); void _20();
            void _21(); void _22(); void _23(); void _24(); void _25(); void _26(); void _27(); void _28(); void _29(); void _30();
            void _31(); void _32(); void _33();
            void SetSampleTime(long time);
            void _35();
            void SetSampleDuration(long duration);
            void _37(); void _38();
            void ConvertToContiguousBuffer(out IMFMediaBuffer buffer);
            void AddBuffer(IMFMediaBuffer buffer);
        }

        [ComImport, Guid("045FA593-8799-42b8-BC8D-8968C6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFMediaBuffer
        {
            void Lock(out IntPtr data, out int maxLength, out int currentLength);
            void Unlock();
            void _3();
            void SetCurrentLength(int length);
        }

        [ComImport, Guid("70ae66f2-c809-4e4f-8915-bdcb406b7993"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSourceReader
        {
            void _1(); void _2(); void _3();
            void GetCurrentMediaType(int stream, out IMFMediaType type);
            void SetCurrentMediaType(int stream, IntPtr reserved, IMFMediaType type);
            void _6();
            void ReadSample(int stream, int control, out int actualStream, out int flags, out long time, out IMFSample sample);
        }

        [ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMFSinkWriter
        {
            void AddStream(IMFMediaType target, out int stream);
            void SetInputMediaType(int stream, IMFMediaType input, [MarshalAs(UnmanagedType.IUnknown)] object parameters);
            void BeginWriting();
            void WriteSample(int stream, IMFSample sample);
            void _5(); void _6(); void _7(); void _8();
            void DoFinalize();
        }
    }
}
