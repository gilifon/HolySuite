using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace HolyLogger
{
    // SPOKEN ALERTS. The cluster's three sound alerts could only be a beep or a Windows\Media
    // chime -- all of which say the same thing, so the operator had to look at the screen to find
    // out WHICH alert had fired. These say it out loud instead: "New country", and the matching
    // words for the other two.
    //
    // No recording ships with the program. Windows speaks the words into a WAV in the program's
    // data folder the first time the sound is used, and from then on that file is just another
    // WAV -- so it plays through the ordinary WaveOutPlayer path and lands on the output device
    // chosen in Options, exactly like a Windows\Media file does.
    //
    // WHICH SPEECH ENGINE, and why this is done by reflection: Windows has two. System.Speech
    // (the old SAPI5 one) is trivial to call but on a normal Windows 10 it can only reach the
    // "Desktop" voices, which sound mechanical. The newer engine behind Narrator has the same
    // voices in a much better rendering (Microsoft David / Zira / Mark), and every Windows 10 and
    // 11 already has them -- nothing to download. That engine is WinRT, and naming a WinRT type at
    // compile time would tie the build to a Windows SDK .winmd on whoever compiles this.
    // Reflection avoids that completely: the program still builds on a PC without the SDK, and on
    // a PC where the engine is missing at RUN time it falls back to System.Speech instead of
    // throwing.
    internal static class VoiceAlerts
    {
        // The order they appear in the sound lists (a Dictionary makes no promise about order).
        internal static readonly string[] Names =
            { "Voice: New Country", "Voice: Alert Call", "Voice: Unconfirmed" };

        // The words spoken for each name. One place, so the list, the resolver and the generator
        // can never disagree.
        internal static readonly Dictionary<string, string> Words =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "Voice: New Country", "New country" },
                { "Voice: Alert Call",  "Alert call" },
                { "Voice: Unconfirmed", "Unconfirmed" },
            };

        // Used when nothing has been chosen yet: the clearest of the three on a plain Windows 10.
        // Only a starting point -- the picker in Cluster Settings overrides it.
        const string PreferredVoice = "Microsoft Zira";

        internal static bool IsVoiceName(string name)
            => !string.IsNullOrWhiteSpace(name) && Words.ContainsKey(name.Trim());

        // A RECORDING SUPPLIED WITH THE PROGRAM BEATS ANYTHING WINDOWS CAN SPEAK. Windows' voices
        // are clear but nobody mistakes them for a person. If a Voice folder next to the program
        // holds "New Country.wav" (and the other two), those are used as they are -- no speech
        // engine involved, and the "Spoken by" picker has nothing left to decide.
        //
        // The folder may hold one file, all three, or none: each phrase is looked up on its own,
        // so a single recorded phrase is fine and the rest are still spoken.
        internal static string ShippedWavFor(string name)
        {
            try
            {
                if (!IsVoiceName(name)) return null;
                string file = name.Trim();
                if (file.StartsWith("Voice:", StringComparison.OrdinalIgnoreCase))
                    file = file.Substring("Voice:".Length).Trim();   // "Voice: New Country" -> "New Country"

                string path = Path.Combine(ShippedFolder(), file + ".wav");
                return File.Exists(path) && new FileInfo(path).Length > 0 ? path : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // True when every phrase has a recording, i.e. the speech engine is out of the picture and
        // the voice picker would be a control that changes nothing.
        internal static bool AllPhrasesAreRecorded()
            => Names.All(n => ShippedWavFor(n) != null);

        // Where the recordings live: a Voice folder beside HolyLogger.exe.
        static string ShippedFolder()
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            return Path.Combine(Path.GetDirectoryName(exe) ?? string.Empty, "Voice");
        }

        // The voices this PC can actually speak with, for the picker. Empty means the newer engine
        // is not there and the old one will be used, which offers no choice worth showing.
        internal static List<string> InstalledVoiceNames()
        {
            try { return WinRt.VoiceNames(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return new List<string>(); }
        }

        // The voice the alerts will speak with: the saved choice, or Zira, or whatever this PC has
        // first. Null when the PC has no voices at all.
        internal static string SelectedVoice()
        {
            var installed = InstalledVoiceNames();
            if (installed.Count == 0) return null;

            string saved = (Properties.Settings.Default.ClusterVoiceName ?? string.Empty).Trim();
            string match = installed.FirstOrDefault(
                v => string.Equals(v, saved, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;

            // Saved voice missing (never chosen, or removed from the PC since) -> the preferred one.
            return installed.FirstOrDefault(
                       v => string.Equals(v, PreferredVoice, StringComparison.OrdinalIgnoreCase))
                   ?? installed[0];
        }

        // The WAV for a voice name, made on first use. Returns null if this PC cannot speak at all,
        // so the caller falls back to the ordinary chime rather than going silent.
        internal static string WavPathFor(string name)
        {
            try
            {
                string words;
                if (!Words.TryGetValue((name ?? string.Empty).Trim(), out words)) return null;

                string recorded = ShippedWavFor(name);
                if (recorded != null) return recorded;   // a real recording, used as it is

                string voice = SelectedVoice();
                Directory.CreateDirectory(VoiceFolder());

                // The chosen voice is part of the file name, so switching voice in the settings
                // makes new files instead of playing yesterday's voice out of the cache.
                string path = Path.Combine(VoiceFolder(),
                    SafeFileName(name.Trim() + " - " + (voice ?? "default")) + ".wav");
                if (File.Exists(path) && new FileInfo(path).Length > 0) return path;

                if (!WinRt.TrySpeakToFile(words, path, voice)) OldEngineSpeak(words, path);
                return File.Exists(path) && new FileInfo(path).Length > 0 ? path : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Speaking takes about a second, far too long to do when the spot arrives, so the files are
        // made ahead of time in the background. After this the alert just plays a file that is
        // already there.
        internal static void PrepareInBackground()
        {
            System.Threading.ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (string name in Names)
                {
                    try { WavPathFor(name); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
            });
        }

        // Throws away the cached WAVs so the next alert speaks in the newly chosen voice. Called
        // when the voice picker changes; a file in use is skipped rather than fought over.
        internal static void ClearCache()
        {
            try
            {
                if (!Directory.Exists(VoiceFolder())) return;
                foreach (string f in Directory.GetFiles(VoiceFolder(), "*.wav"))
                {
                    try { File.Delete(f); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // A CALLSIGN SAID ALOUD, LETTER BY LETTER (his request, 2026-12-10). The CW decoder turns a
        // callsign green the moment QRZ.com says it is a real one; with the box in Options ticked
        // the callsign is also spoken then, in the phonetic alphabet - "Four, Zulu, Five, Sierra,
        // Lima" - so he hears who it is without looking at the screen.
        //
        // SAID ONCE PER OVER (agreed with him, 2026-12-10). A station sends its callsign two or
        // three times in one over - "CQ CQ DE 4Z5SL 4Z5SL K" - and each printing asks for its QRZ
        // answer again (the answer is remembered, so it comes at once). Said every time it would
        // be a chatterbox; so a callsign is said the first time in an over and not again until the
        // next one. An over is what the decoded text shows as a line: the text starts a new line
        // when the turn changes hands, and says which line a callsign stands in (SayCallsign's
        // "over"). Only the text he is looking at speaks - the hidden ones read the same sound and
        // would say it twice.
        //
        // ONE AT A TIME. Two callsigns confirmed together would talk over each other, so they wait
        // in a line. In a pile-up the line would fall minutes behind the text, so only the newest
        // few wait and the oldest is dropped: a callsign said late is worse than one not said.
        const int MostCallsWaiting = 3;

        // HOW FAST A CALLSIGN IS SAID. With a pause after every word it was too slow; run together
        // at the voice's own speed (1.0) "even too fast" - "reduce the speed slightly" (his words,
        // 2026-12-10). So: run together, a little under the voice's own speed.
        const double CallsignRate = 0.88;

        static readonly Dictionary<char, string> Phonetic = new Dictionary<char, string>
        {
            { 'A', "Alfa" },    { 'B', "Bravo" },   { 'C', "Charlie" }, { 'D', "Delta" },
            { 'E', "Echo" },    { 'F', "Foxtrot" }, { 'G', "Golf" },    { 'H', "Hotel" },
            { 'I', "India" },   { 'J', "Juliett" }, { 'K', "Kilo" },    { 'L', "Lima" },
            { 'M', "Mike" },    { 'N', "November" },{ 'O', "Oscar" },   { 'P', "Papa" },
            { 'Q', "Quebec" },  { 'R', "Romeo" },   { 'S', "Sierra" },  { 'T', "Tango" },
            { 'U', "Uniform" }, { 'V', "Victor" },  { 'W', "Whiskey" }, { 'X', "X-ray" },
            { 'Y', "Yankee" },  { 'Z', "Zulu" },
            { '0', "Zero" },    { '1', "One" },     { '2', "Two" },     { '3', "Three" },
            { '4', "Four" },    { '5', "Five" },    { '6', "Six" },     { '7', "Seven" },
            { '8', "Eight" },   { '9', "Nine" },
            { '/', "Stroke" },
        };

        // "4Z5SL" -> "Four Zulu Five Sierra Lima". No commas: with them the voice stopped after
        // every word, and he found it too slow (2026-12-10) - it has to run on like a man saying
        // his call. Anything that is not a letter, a figure or a stroke is left out.
        internal static string PhoneticWords(string call)
        {
            var words = new List<string>();
            foreach (char c in (call ?? string.Empty).Trim().ToUpperInvariant())
            {
                string word;
                if (Phonetic.TryGetValue(c, out word)) words.Add(word);
            }
            return string.Join(" ", words);
        }

        static readonly object SayGate = new object();
        // Each callsign said, and the over it was last said in. The over is whatever the decoded
        // text hands in to stand for one line of it - only ever compared, never looked into.
        static readonly Dictionary<string, object> Said = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> ToSay = new Queue<string>();
        static bool _saying;
        static string _lastSaid;   // the callsign said last - not said twice running

        // Called when QRZ.com has confirmed a decoded callsign. over: the line of the decoded text
        // the callsign stands in - the same callsign in the same over is not said twice. The voice
        // can come after the next line has begun (the reading has to be final first), so "which
        // over" is asked of the word itself and not of the clock. Returns at once; the speaking
        // and the playing happen on a background thread.
        internal static void SayCallsign(string call, object over)
        {
            try
            {
                if (!Properties.Settings.Default.CwSayConfirmedCall) return;
                call = (call ?? string.Empty).Trim().ToUpperInvariant();
                if (call.Length == 0) return;

                // NEVER HIS OWN CALLSIGN, only the DX station's (his request, 2026-12-10). The
                // decoded text already keeps his own call orange and never asks QRZ about it, so it
                // should not get here at all; this is the lock on the door in case one path does.
                // /P and /M forms of his call count as his own. The Test key says it on purpose.
                if (CwDecodedText.IsOwnCall(call)) return;

                lock (SayGate)
                {
                    object lastOver;
                    bool before = Said.TryGetValue(call, out lastOver);
                    if (before && ReferenceEquals(lastOver, over)) return;   // already said in this over

                    // NOT THE SAME CALLSIGN TWICE RUNNING (agreed with him, 2026-12-10). A station
                    // calling CQ again and again starts a new over with every call, and the log had
                    // II2ZME said every ten seconds. He knows who it is after the first time; it is
                    // said again only once a different callsign has been said in between.
                    if (string.Equals(call, _lastSaid, StringComparison.OrdinalIgnoreCase)) return;
                    _lastSaid = call;
                    Said[call] = over;
                    // A line in holylogger.log each time: "she says it too often" cannot be judged
                    // by ear, only by reading when and why.
                    Log.Warn("SAY " + call + (before ? "  (again: a new over, another callsign in between)" : "  (first time)"));
                    ToSay.Enqueue(call);
                    while (ToSay.Count > MostCallsWaiting) ToSay.Dequeue();
                    if (_saying) return;                            // the line is already moving
                    _saying = true;
                }
                System.Threading.ThreadPool.QueueUserWorkItem(_ => SayWaitingCalls());
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE TEST KEY beside the box in Options (his request, 2026-12-10): says a callsign now,
        // whether or not the box is ticked and whether or not it was said before - so he hears the
        // voice, the speed and which loudspeaker it comes out of. It waits in the same line, so it
        // never talks over a callsign being said for real.
        internal static void SayCallsignNow(string call)
        {
            try
            {
                call = (call ?? string.Empty).Trim().ToUpperInvariant();
                if (call.Length == 0) return;

                lock (SayGate)
                {
                    ToSay.Enqueue(call);
                    if (_saying) return;
                    _saying = true;
                }
                System.Threading.ThreadPool.QueueUserWorkItem(_ => SayWaitingCalls());
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>The callsign has left the decoded text; if it comes back it is said again.</summary>
        internal static void ForgetSaid(string call)
        {
            if (string.IsNullOrWhiteSpace(call)) return;
            lock (SayGate)
            {
                Said.Remove(call.Trim());
                if (string.Equals(call.Trim(), _lastSaid, StringComparison.OrdinalIgnoreCase)) _lastSaid = null;
            }
        }

        /// <summary>The decoded text was cleared.</summary>
        internal static void ForgetAllSaid()
        {
            lock (SayGate) { Said.Clear(); ToSay.Clear(); _lastSaid = null; }
        }

        static void SayWaitingCalls()
        {
            while (true)
            {
                string call;
                lock (SayGate)
                {
                    if (ToSay.Count == 0) { _saying = false; return; }
                    call = ToSay.Dequeue();
                }
                try { SayNow(call); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // THE VOICE MADE READY AHEAD (his word, 2026-12-10: "the green is ahead of the voice, very
        // little - can that be improved?"). Turning the words into sound takes a moment, and it used
        // to start only when the callsign turned green. Now the decoded text calls PrepareCallsign
        // the moment it sees a callsign - while QRZ.com is still being asked - so when the answer
        // comes the sound is already there and only has to be played. Kept per callsign, so a
        // station heard again needs no work at all. The newest MostCallsReady are kept; the folder
        // is emptied at the first callsign of each run.
        const int MostCallsReady = 40;
        static readonly Dictionary<string, System.Threading.Tasks.Task<string>> Ready =
            new Dictionary<string, System.Threading.Tasks.Task<string>>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> ReadyOrder = new Queue<string>();
        static readonly object ReadyGate = new object(), SynthGate = new object();
        static bool _oldCallsignFilesGone;

        /// <summary>A callsign was seen in the decoded text: get its sound ready in the background.</summary>
        internal static void PrepareCallsign(string call)
        {
            try
            {
                if (!Properties.Settings.Default.CwSayConfirmedCall) return;
                call = (call ?? string.Empty).Trim().ToUpperInvariant();
                if (call.Length == 0 || CwDecodedText.IsOwnCall(call)) return;
                ReadyFile(call);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The callsign's sound file - being made, or made. Null in the end if it could not be made.
        static System.Threading.Tasks.Task<string> ReadyFile(string call)
        {
            string voice = SelectedVoice();
            string key = call + "|" + voice;      // another voice chosen in Options: made again
            lock (ReadyGate)
            {
                System.Threading.Tasks.Task<string> made;
                if (Ready.TryGetValue(key, out made)) return made;
                made = System.Threading.Tasks.Task.Run(() => MakeCallsignFile(call, voice));
                Ready[key] = made;
                ReadyOrder.Enqueue(key);
                while (ReadyOrder.Count > MostCallsReady)
                {
                    string old = ReadyOrder.Dequeue();
                    System.Threading.Tasks.Task<string> gone;
                    if (!Ready.TryGetValue(old, out gone)) continue;
                    Ready.Remove(old);
                    gone.ContinueWith(t =>
                    {
                        try { if (t.Result != null) File.Delete(t.Result); }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }   // being played just now: left behind
                    });
                }
                return made;
            }
        }

        static string MakeCallsignFile(string call, string voice)
        {
            try
            {
                string words = PhoneticWords(call);
                if (words.Length == 0) return null;
                string folder = Path.Combine(VoiceFolder(), "Callsigns");
                Directory.CreateDirectory(folder);
                string path = Path.Combine(folder, SafeFileName(call + "_" + voice) + ".wav");
                lock (SynthGate)     // one at a time: the engine is not asked to speak two at once
                {
                    if (!_oldCallsignFilesGone)
                    {
                        _oldCallsignFilesGone = true;
                        foreach (string old in Directory.GetFiles(folder, "*.wav"))
                        {
                            try { File.Delete(old); }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }
                        }
                    }
                    try { if (File.Exists(path)) File.Delete(path); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                    if (!WinRt.TrySpeakToFile(words, path, voice, CallsignRate)) OldEngineSpeak(words, path);
                }
                return File.Exists(path) && new FileInfo(path).Length > 0 ? path : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Plays the callsign's sound (made ahead by PrepareCallsign, or made now) to the end on the
        // alert sounds' output device, the one chosen in Options.
        static void SayNow(string call)
        {
            string path = ReadyFile(call).Result;
            if (path == null || !File.Exists(path)) return;

            uint device = WaveOutPlayer.ResolveDeviceId(Properties.Settings.Default.SoundOutputDevice);
            using (var finished = new System.Threading.ManualResetEvent(false))
            {
                WaveOutPlayer.Play(path, device, 1, () =>
                {
                    try { finished.Set(); }
                    catch (ObjectDisposedException) { }   // it ran past the wait below
                });
                finished.WaitOne(20000);
            }
        }

        // A CARD OF THE SETUP WIZARD SAID ALOUD (his request, 2026-12-20: "to check how it feels"). The same
        // voice and the same output device as the alerts. One card at a time: saying a card, or StopCard,
        // cuts the one before short. The sound files are kept, so the next time a card speaks at once.
        const double CardRate = 0.95;
        static int _card;   // goes up with every card said or stopped
        static int _cardTalking;   // the card heard now; 0 = none

        /// <summary>A card is being heard now (not while its sound is still being made).</summary>
        internal static bool CardTalking
        {
            get
            {
                int t = System.Threading.Volatile.Read(ref _cardTalking);
                return t != 0 && t == System.Threading.Volatile.Read(ref _card);
            }
        }

        // CardTalking may have changed - ask it, on your own thread: this can come from any thread, and late.
        internal static event Action CardTalkingChanged;
        static void TellCardTalking()
        {
            try { CardTalkingChanged?.Invoke(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
        static bool _oldCardFilesGone;

        internal static void SayCard(string text)
        {
            int mine = System.Threading.Interlocked.Increment(ref _card);
            TellCardTalking();   // the one before is cut short
            string words = SpokenCard(text);
            if (words.Length == 0) return;
            Func<bool> over = () => System.Threading.Volatile.Read(ref _card) != mine;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    string path = CardFile(words);
                    if (path == null || over()) return;
                    uint device = WaveOutPlayer.ResolveDeviceId(Properties.Settings.Default.SoundOutputDevice);
                    System.Threading.Volatile.Write(ref _cardTalking, mine);
                    TellCardTalking();
                    WaveOutPlayer.PlayUntil(path, device, over);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally
                {
                    // Only if no later card has begun meanwhile.
                    if (System.Threading.Interlocked.CompareExchange(ref _cardTalking, 0, mine) == mine) TellCardTalking();
                }
            });
        }

        internal static void StopCard()
        {
            System.Threading.Interlocked.Increment(ref _card);
            TellCardTalking();
        }

        /// <summary>The next card's sound, made while this one is being read.</summary>
        internal static void PrepareCard(string text)
        {
            string words = SpokenCard(text);
            if (words.Length > 0) System.Threading.Tasks.Task.Run(() => { CardFile(words); });
        }

        static string CardFile(string words)
        {
            try
            {
                string voice = SelectedVoice();
                string folder = Path.Combine(VoiceFolder(), "Wizard");
                string name;
                using (var sha = System.Security.Cryptography.SHA256.Create())
                    name = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(
                        voice + "|" + CardRate.ToString(System.Globalization.CultureInfo.InvariantCulture) + "|" + words)), 0, 12).Replace("-", "");
                string path = Path.Combine(folder, name + ".wav");
                lock (SynthGate)
                {
                    Directory.CreateDirectory(folder);
                    if (!_oldCardFilesGone)
                    {
                        // The sounds of cards whose words have changed since: nobody will ask for them again.
                        _oldCardFilesGone = true;
                        foreach (string old in Directory.GetFiles(folder))
                        {
                            try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-60)) File.Delete(old); }
                            catch (Exception swallowed) { Log.Swallow(swallowed); }
                        }
                    }
                    if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
                    // Under another name until it is whole: a file cut short must not be taken for a card.
                    string part = path + ".part";
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    if (!WinRt.TrySpeakToFile(words, part, voice, CardRate)) OldEngineSpeak(words, part);
                    if (!File.Exists(part) || new FileInfo(part).Length == 0) return null;
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(part, path);
                    Log.Warn("WIZARD  voice of a card made in " + clock.ElapsedMilliseconds + " ms");
                }
                return path;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // The card's text as it is to be SAID. The voice tries to read QSO and IARC as words, so ham short
        // names go letter by letter; signs it would pass over in silence (? < > ^) are said by name;
        // "Help > Check for updates" gets a pause, and each line a stop at its end.
        // Names said as words are left alone: SOTA, POTA, IOTA, COTA, ADIF, CAT, VOX, NOAA.
        const string SpelledNames = "IARC|QSO|QRZ|CW|CQ|DX|DXCC|ANS|RTTY|AFSK|FSK|UDP|USB|AI|API|ARRL|PTT|SSB|ITU|QTH|RST|"
            + "RBN|SFI|PSK|TQSL|QSL|UTC|USA|VFO|WWFF|AR|BT|SK|AS|VE|TT3|5NN|FT8|4X|4Z4DX|003";

        static readonly string[][] SpokenSigns =
        {
            new[] { @">>5NN<<", "two greater-than signs, 5NN, two less-than signs," },
            new[] { @"(?<=\w) > (?=\w)", ", " },             // a menu path
            new[] { @"> (?=makes)", "The greater-than sign " },
            new[] { @"< (?=makes)", "the less-than sign " },
            new[] { @"\^ (?=joins)", "The caret sign " },
            new[] { @"\^(?=[A-Z])", "caret " },
            new[] { @"4\?DX", "4, question mark, DX" },
            new[] { @"(?<=^|\s)\?(?=\s|$)", "question mark" },
            new[] { @"(?<=\s)!(?=\s)", "exclamation mark" },
            new[] { "\"!\"", "exclamation mark" },
            new[] { @"(?<=\s)\*(?=\s)", "star" },
            new[] { @"(?<=\s)\+(?=\s)", "the plus sign" },
            new[] { @"; and ' keys", "semicolon and apostrophe keys" },
            new[] { @"Qso/Hour", "QSO per hour" },
            new[] { @"day/night", "day and night" },
            new[] { @"(?<=\w) / (?=\w)", " or " },
            new[] { @"S&P", "S and P" },
            new[] { @" & ", " and " },
            new[] { @"\bCW-R\b", "CW R" },
            new[] { @"\bRST-R\b", "RST R" },
            new[] { @"\bBK-IN\b", "break-in" },
            new[] { @"\bOmni-?Rig\b", "Omni Rig" },
            new[] { @"\bHoly(Logger|Cluster)\b", "Holy $1" },
            new[] { @"\bMsg(\d?)\b", "message $1" },
            new[] { @"\bCtrl\+(\w)\b", "control $1" },
            new[] { @"\bHAM\b", "ham" },
            new[] { @"\bDIGI\b", "digi" },
            new[] { @"\bCALL\b", "call" },
            new[] { @"\bPLAY\b", "play" },
            new[] { @"\bCOM port\b", "com port" },
            new[] { @"\b1 WPM\b", "1 word per minute" },
            new[] { @"\bWPM\b", "words per minute" },
            new[] { @"\bMHz\b", "megahertz" },
            new[] { @"\bHz\b", "hertz" },
            new[] { @"\bL[oO]TW\b", "L O T W" },
            new[] { @"\bHamQTH\.com\b", "Ham Q T H dot com" },
            new[] { @"\bHamQTH\b", "Ham Q T H" },
            new[] { @"\bWAS\b", "W A S" },
            new[] { @"\beQSL\b", "E QSL" },
            new[] { @"\bDXpedition", "DX pedition" },
            new[] { @"\b(QRZ|QSL)\.(com|cc)\b", "$1 dot $2" },
            new[] { @"\bdot cc\b", "dot C C" },
        };

        internal static string SpokenCard(string text)
        {
            var lines = (text ?? string.Empty).Replace("\r", "").Split('\n')
                .Select(l => l.Trim()).Where(l => l.Length > 0)
                .Select(l => ".!?:;,".IndexOf(l[l.Length - 1]) >= 0 ? l : l + ".");
            string s = string.Join(" ", lines);
            foreach (var sign in SpokenSigns) s = System.Text.RegularExpressions.Regex.Replace(s, sign[0], sign[1]);
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\b(" + SpelledNames + @")(s?)\b",
                m => string.Join(" ", m.Groups[1].Value.ToCharArray()) + (m.Groups[2].Length > 0 ? "'s" : ""));
            return System.Text.RegularExpressions.Regex.Replace(s, " {2,}", " ").Replace(" .", ".").Trim();
        }

        // Same company/product folder the database and the log file use, with the voice files in
        // their own subfolder so they can be deleted or replaced without hunting.
        static string VoiceFolder()
        {
            var asm = Assembly.GetExecutingAssembly();
            var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location);
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                fvi.CompanyName, fvi.ProductName, "Voice");
        }

        static string SafeFileName(string s)
        {
            foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
            return s;
        }

        // LAST RESORT ONLY -- the mechanical "Desktop" voice. Reached when the newer engine is
        // absent (a stripped Windows, or a future one that drops it), because a poor voice still
        // beats an alert nobody can tell apart from the other two.
        static void OldEngineSpeak(string words, string path)
        {
            using (var synth = new System.Speech.Synthesis.SpeechSynthesizer())
            {
                synth.Rate = -1;   // two short words at full speed are easy to miss
                synth.SetOutputToWaveFile(path);
                synth.Speak(words);
                synth.SetOutputToNull();   // releases the file handle before we read it back
            }
        }

        // The newer Windows speech engine, called entirely through reflection (see the note at the
        // top of the file). Every entry point swallows and reports false, so a PC without it just
        // takes the old-engine path.
        static class WinRt
        {
            // "Windows.Media" is where the type lives on Windows 10/11; the bare "Windows"
            // assembly name is the older projection, tried second so nothing is assumed.
            static Type SynthType()
                => Type.GetType("Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows.Media, ContentType=WindowsRuntime")
                ?? Type.GetType("Windows.Media.SpeechSynthesis.SpeechSynthesizer, Windows, ContentType=WindowsRuntime");

            static Type StreamType()
                => Type.GetType("Windows.Media.SpeechSynthesis.SpeechSynthesisStream, Windows.Media, ContentType=WindowsRuntime")
                ?? Type.GetType("Windows.Media.SpeechSynthesis.SpeechSynthesisStream, Windows, ContentType=WindowsRuntime");

            internal static List<string> VoiceNames()
            {
                var names = new List<string>();
                Type synthType = SynthType();
                if (synthType == null) return names;

                var all = synthType.GetProperty("AllVoices", BindingFlags.Public | BindingFlags.Static)
                                   .GetValue(null, null) as IEnumerable;
                if (all == null) return names;
                foreach (object v in all)
                {
                    string n = v.GetType().GetProperty("DisplayName").GetValue(v, null) as string;
                    if (!string.IsNullOrWhiteSpace(n)) names.Add(n);
                }
                return names;
            }

            // voiceName null -> whatever Windows picks. Returns false if this PC has no such
            // engine, or anything at all goes wrong, so the caller can use the old one.
            internal static bool TrySpeakToFile(string words, string path, string voiceName)
                => TrySpeakToFile(words, path, voiceName, 1.0);

            // rate: 1.0 is the voice's own speed, below it slower. Windows before 1709 has no such
            // setting; there the voice simply keeps its own speed.
            internal static bool TrySpeakToFile(string words, string path, string voiceName, double rate)
            {
                try
                {
                    Type synthType = SynthType();
                    Type streamType = StreamType();
                    if (synthType == null || streamType == null) return false;

                    object synth = Activator.CreateInstance(synthType);

                    if (!string.IsNullOrWhiteSpace(voiceName))
                    {
                        var all = synthType.GetProperty("AllVoices", BindingFlags.Public | BindingFlags.Static)
                                           .GetValue(null, null) as IEnumerable;
                        object wanted = all == null ? null : all.Cast<object>().FirstOrDefault(v =>
                            string.Equals(v.GetType().GetProperty("DisplayName").GetValue(v, null) as string,
                                          voiceName, StringComparison.OrdinalIgnoreCase));
                        if (wanted != null) synthType.GetProperty("Voice").SetValue(synth, wanted, null);
                    }

                    if (rate != 1.0)
                    {
                        try
                        {
                            object options = synthType.GetProperty("Options").GetValue(synth, null);
                            options.GetType().GetProperty("SpeakingRate").SetValue(options, rate, null);
                        }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }   // an older Windows: own speed
                    }

                    object op = synthType.GetMethod("SynthesizeTextToStreamAsync", new[] { typeof(string) })
                                         .Invoke(synth, new object[] { words });
                    object stream = Await(op, streamType);
                    if (stream == null) return false;

                    object input = stream.GetType().GetMethod("GetInputStreamAt")
                                         .Invoke(stream, new object[] { (ulong)0 });

                    // Written to a file rather than spoken straight out, because this engine always
                    // uses the Windows default device and these alerts have to be able to go
                    // somewhere else -- the operator often keeps the radio USB codec as default.
                    using (Stream managed = AsManagedStream(input))
                    using (var file = File.Create(path))
                        managed.CopyTo(file);

                    var disposable = synth as IDisposable;
                    if (disposable != null) disposable.Dispose();
                    return true;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
            }

            // A WinRT async operation cannot be waited on through plain reflection (the object is a
            // COM wrapper with nothing to reflect over), so it is turned into a normal Task first.
            // AsTask lives in System.Runtime.WindowsRuntime, part of .NET Framework 4.8 itself.
            static object Await(object op, Type resultType)
            {
                Type ext = Interop().GetType("System.WindowsRuntimeSystemExtensions");
                MethodInfo asTask = ext.GetMethods().First(m =>
                    m.Name == "AsTask" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1 &&
                    m.GetParameters()[0].ParameterType.GetGenericTypeDefinition().Name == "IAsyncOperation`1");
                object task = asTask.MakeGenericMethod(resultType).Invoke(null, new[] { op });
                ((System.Threading.Tasks.Task)task).Wait();
                return task.GetType().GetProperty("Result").GetValue(task, null);
            }

            static Stream AsManagedStream(object inputStream)
            {
                Type ext = Interop().GetType("System.IO.WindowsRuntimeStreamExtensions");
                MethodInfo asRead = ext.GetMethods()
                                       .First(m => m.Name == "AsStreamForRead" && m.GetParameters().Length == 1);
                return (Stream)asRead.Invoke(null, new[] { inputStream });
            }

            static Assembly Interop()
                => Assembly.Load("System.Runtime.WindowsRuntime, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089");
        }
    }
}
