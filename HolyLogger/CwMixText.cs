using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace HolyLogger
{
    // MIX: PLAIN AT ONCE, CORRECTED BY THE NETWORK (2026-10-17, his idea, after seeing DeepCW do it).
    //
    // Plain is quick and often right; our network is slower and better on the hard parts. So Plain
    // types every letter the moment it is heard, in ordinary weight, and when the network has read that
    // stretch (some seconds later - see CwDecodeWindow) the stretch becomes the network's reading - its letters
    // in bold, its word gaps (see Covered for why the whole reading, not letter-by-letter patching). Plain's
    // letters the network read nothing near turn GREY: probably noise (his choice, 2026-10-17) - grey, not
    // removed, as the network can miss real letters.
    //
    // HIDDEN INSTEAD OF GREY, if he ticks it (Options > General > CW Decoder, 2026-10-20): on a QSO with one
    // strong and one very weak station the grey letters were most of the screen - noise read as E and T in the
    // gaps. A word left with no letter showing takes its space with it, and a line with nothing showing its
    // line break, so the junk does not leave holes either. Nothing is thrown away: untick it and they are back.
    //
    // "There" is by time: both readers time a letter by its end, and for the same letter the two times
    // were measured within 0.03 s of each other (see CwTimeLine), so SameLetterSeconds is plenty.
    //
    // CALLSIGNS, AS IN THE OTHER BOXES (his request): a word shaped like a callsign gets the blue patch, is
    // checked on QRZ.com by itself and looks as in the cluster if QRZ knows it; double-click logs it, right-click shows
    // its QRZ card. Same test and colours as CwDecodedText.
    //
    // JUDGED AT ONCE ON PLAIN'S WORD, AND AGAIN AFTER THE NETWORK (his rule, 2026-10-17). Plain is right
    // most of the time, and an operator should not wait seconds for a call it already has: so a word is
    // judged the moment a space closes it, and checked on QRZ then. When the network has read it, it is
    // judged again on the corrected word - grey letters left out, grey meaning the network heard nothing
    // there - and the patch moves to the corrected call, or goes if it is no callsign after all.
    //
    // A NEW LINE FOR EVERY TRANSMISSION, as in the other boxes (agreed long ago; Mix lacked it - his screen,
    // 2026-10-17). The same rules as CwDecodedText, judged by the letters' own times instead of the clock:
    // after a prosign that ends a turn (<AR> <KN> <SK> <AS>) at once; after a K or BK standing alone, when
    // the next letter comes from somebody else (another note or speed) or 2 s later; and after a pause of
    // PauseInDits dits when the next letter comes from somebody else. A line break is also a word gap.
    //
    // THE NETWORK'S WORD GAPS (his choice, 2026-10-17): Plain's spaces split "LY2PX" into "L Y2PX". Once the
    // network has read a stretch, its word gaps are the spaces there.
    public sealed class CwMixText
    {
        const double SameLetterSeconds = 0.12;
        const int MostLetters = 4000;
        static readonly Brush DoubtInk = Brushes.Gray;
        static readonly Brush DoubtOnPatch = Frozen(Color.FromRgb(0xA8, 0xC8, 0xE8));
        static readonly Brush DoubtOnOwn = Frozen(Color.FromRgb(0x8A, 0x55, 0x00));     // a doubted letter of his own callsign, on the orange

        static Brush Frozen(Color colour)
        {
            var brush = new SolidColorBrush(colour);
            brush.Freeze();
            return brush;
        }

        /// <summary>A callsign the operator double-clicked, ready for the log.</summary>
        public event Action<string> CallsignChosen;

        /// <summary>A report the operator double-clicked (599).</summary>
        public event Action<string> ReportChosen;

        sealed class Entry
        {
            public string Text;
            public double T;              // NaN for a word space
            public Run Run;
            public bool Settled, FromNet, Doubted;   // Doubted: grey - a network letter just over the edge of the next stretch may still claim it
            public string Call;                      // on a word's first letter: the callsign the word is shown as, or null
            public string Judged;                    // on a word's first letter: the word as it read when last judged
            public InlineUIContainer Bar;            // the band bar (AddBand): Text and Run are empty, the bar stands after the Run
            public LineBreak BarBreak;               // and its own line break after it - not a Break: the stretches never move or drop it
            public string SplitSeen;                 // on a word's first letter: the word as it read when last looked at for 5NN, QSB ...
            public LineBreak Break;                  // a new transmission: Text is " " (a word gap), Run is empty
            public double GapSeconds, GapEnd;        // on the network's word gap: the silence before GapEnd, its next letter
            public bool Sent;                        // our own sending (AddSent) - never judged, replaced or greyed
            public bool RowSaved;                    // on a line break: the row before it was handed to RowFinished
            public double Raw;                       // the network's letter (and a grey one) on the network's own clock - see Reread
            public bool Placed;                      // a line break already put where the new over begins
            public bool Closed;                      // on a line break: nothing above it is read any more (NewListening)
        }

        // ROWS TO A TEXT FILE (his request, 2026-12-03): each row, once it is final, goes out with the moment its
        // first letter was heard - the window writes it to the file. A row is final when the network has read past
        // its line break: everything before the last settled letter is never touched again (Covered starts after
        // it). If the network falls behind, a row is taken anyway once RowGiveUpSeconds of newer sound have come.
        const double RowGiveUpSeconds = 30;

        /// <summary>A finished row: the UTC moment its first letter was heard, and its text as shown.</summary>
        public event Action<DateTime, string> RowFinished;

        // The readers' clock (seconds) against the wall clock, taken at Plain's latest letter: Plain prints a letter
        // the moment it is heard, so this turns a letter's time into the moment it appeared.
        double _clockT = double.NaN;
        DateTime _clockUtc;

        DateTime WallClock(double t)
        {
            if (double.IsNaN(_clockT) || double.IsNaN(t)) return DateTime.UtcNow;
            return _clockUtc.AddSeconds(t - _clockT);
        }

        /// <summary>Hands out every row that is final. everything: also the rows not final yet and the open one
        /// (the window closing, Clear, saving stopped).</summary>
        public void FinishRows(bool everything)
        {
            var told = RowFinished;
            if (told == null || _entries.Count == 0) return;

            // Where the last row handed out ended.
            int start = 0;
            for (int k = _entries.Count - 1; k >= 0; k--)
                if (_entries[k].Break != null && _entries[k].RowSaved) { start = k + 1; break; }

            // Nothing before the last settled letter changes any more.
            int settled = -1;
            double newest = double.NaN;
            for (int k = _entries.Count - 1; k >= start; k--)
            {
                if (double.IsNaN(_entries[k].T)) continue;
                if (double.IsNaN(newest)) newest = _entries[k].T;
                if (_entries[k].Settled && (_entries[k].Sent || _entries[k].Raw < _final)) { settled = k; break; }
            }

            int rowStart = start;
            double rowLastT = double.NaN;
            for (int k = start; k < _entries.Count; k++)
            {
                Entry e = _entries[k];
                if (!double.IsNaN(e.T)) rowLastT = e.T;
                if (e.Break == null) continue;

                bool final = everything || k < settled
                             || (!double.IsNaN(rowLastT) && !double.IsNaN(newest) && newest - rowLastT >= RowGiveUpSeconds);
                if (!final) return;
                TellRow(told, rowStart, k);
                e.RowSaved = true;
                rowStart = k + 1;
            }
            if (everything) TellRow(told, rowStart, _entries.Count);
        }

        // The row from..to (to not included), as the screen shows it: grey letters hidden if he hides them.
        void TellRow(Action<DateTime, string> told, int from, int to)
        {
            var sb = new System.Text.StringBuilder();
            double first = double.NaN;
            for (int k = from; k < to; k++)
            {
                string shown = _entries[k].Run.Text;
                if (string.IsNullOrEmpty(shown)) continue;
                if (double.IsNaN(first) && !double.IsNaN(_entries[k].T)) first = _entries[k].T;
                sb.Append(shown);
            }
            string row = sb.ToString().Trim();
            if (row.Length == 0) return;
            try { told(WallClock(first), row); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // OUR OWN SENDING IN THE ROWS (his request, 2026-11-23): the letters drawn under our cyan marks, with their
        // word gaps, on a line of their own in the cyan of the marks (darker, to read on white). Settled from the
        // start, so the network's readings never replace or grey them, and never judged as callsigns.
        static readonly Brush SentInk = Frozen(Color.FromRgb(0xC0, 0x00, 0xC0));     // bright purple - his choice
        bool _inSent;
        double _lastSentT = double.NaN;   // our last sent letter: network letters before it belong above our line

        /// <summary>A letter we sent (or " " between our words), at t on the readers' clock.</summary>
        public void AddSent(string text, double t)
        {
            if (string.IsNullOrEmpty(text)) return;

            // A NEW MESSAGE OF OURS STARTS A NEW LINE (his request, 2026-11-23) - F5 then F6 each on a
            // line of their own, not run together.
            if (text == "\n")
            {
                if (_inSent && _entries.Count > 0 && _entries[_entries.Count - 1].Break == null) AddBreak();
                return;
            }

            if (text == " ")
            {
                if (!_inSent || _entries.Count == 0 || _entries[_entries.Count - 1].Text == " ") return;
                var gap = new Entry { Text = " ", T = double.NaN, Run = new Run(" "), Settled = true, Sent = true };
                _paragraph.Inlines.Add(gap.Run);
                _entries.Add(gap);
                _changed = true;
                return;
            }
            // our over starts a line of its own - which it already has, right under the band bar
            if (!_inSent && _entries.Count > 0 && _entries[_entries.Count - 1].Bar == null && !_entries[_entries.Count - 1].Closed) AddBreak();
            _inSent = true;
            _breakNext = true;                                     // and whoever answers starts the next one
            _lastSentT = t;
            var e = new Entry { Text = text, T = t, Run = new Run(text) { Foreground = SentInk, FontWeight = FontWeights.Bold }, Settled = true, Sent = true };
            _paragraph.Inlines.Add(e.Run);
            _entries.Add(e);
            _changed = true;
            PaintOwnCallInSent();
        }

        // THE BAND BAR (his request, 2026-12-10) - see CwDecodedText.BandBar: a red bar the width of the box with
        // the band printed in it, when the decoder opens and when the radio changes band. Kept in the text the
        // way our own sending is - settled from the start and never judged or replaced - with no letters of its
        // own: the bar stands after an empty Run.
        //
        // THE BAR ENDS ITS OWN LINE, with a line break that is the bar's and nobody else's (BarBreak). The first
        // one left that to the next letter's line break, like our own sending does - and a K stood at the bar's
        // right end (his screen, 2026-12-10): the network's stretch took that break for a second break of the same
        // new over, found the one above the bar "a moment before", and dropped it (MoveToSilence). A break the
        // stretches never see cannot be dropped. So nothing after the bar asks for a line of its own any more -
        // see the three places that look at Bar: AddPlain's space, NewTransmission, AddSent.
        /// <summary>The band bar, on a line of its own. bandAbove: the band of the text over it, or null.</summary>
        public void AddBand(string band, string bandAbove)
        {
            if (string.IsNullOrEmpty(band)) return;
            if (_entries.Count > 0 && _entries[_entries.Count - 1].Break == null) AddBreak();

            // "Now" on the readers' clock: the network reads late, and its letters from before the bar must not
            // land under it - the same care as for our own sending (_lastSentT).
            double t = double.IsNaN(_clockT) ? 0 : _clockT + (DateTime.UtcNow - _clockUtc).TotalSeconds;
            var e = new Entry
            {
                Text = string.Empty, T = t, Run = new Run(string.Empty), Settled = true, Sent = true,
                Bar = CwDecodedText.BandBar(_box, band, bandAbove), BarBreak = new LineBreak()
            };
            _paragraph.Inlines.Add(e.Run);
            _paragraph.Inlines.Add(e.Bar);
            _paragraph.Inlines.Add(e.BarBreak);
            _entries.Add(e);
            _inSent = false;
            _breakNext = false;
            _handOver = false;
            _lastSentT = t;
            _changed = true;

            // In the saved text file too, as a row of its own.
            var told = RowFinished;
            if (told != null)
            {
                try { told(DateTime.UtcNow, "--- " + band + " ---"); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // HIS OWN CALLSIGN IN WHAT HE SENT IS ORANGE (his request, 2026-12-05), as it is when others send it:
        // the word of ours that ends at the letter just added. Back to our own colour if the word runs on
        // past his callsign.
        void PaintOwnCallInSent()
        {
            int from = _entries.Count;
            var word = new System.Text.StringBuilder();
            while (from > 0 && _entries[from - 1].Sent && _entries[from - 1].Text != " ")
            {
                from--;
                word.Insert(0, _entries[from].Text);
            }
            bool own = CwDecodedText.IsOwnCall(word.ToString());
            for (int k = from; k < _entries.Count; k++)
            {
                Run r = _entries[k].Run;
                if (own) { r.Background = CwDecodedText.OwnCallPatch; r.Foreground = CwDecodedText.OwnCallInk; }
                else if (ReferenceEquals(r.Background, CwDecodedText.OwnCallPatch))
                {
                    r.ClearValue(TextElement.BackgroundProperty);
                    r.Foreground = SentInk;
                }
            }
        }

        readonly CallsignMarks _marks;
        readonly RichTextBox _box;
        readonly Paragraph _paragraph;
        readonly List<Entry> _entries = new List<Entry>();
        sealed class Heard { public string Key; public double Value, Raw; }        // a letter, its time here, its time on the network's clock
        readonly List<Heard> _netWaiting = new List<Heard>();
        readonly List<KeyValuePair<string, double>> _plainHeard = new List<KeyValuePair<string, double>>();     // Plain's letters of the last 40 s
        double _final = double.PositiveInfinity;                  // the network's letters before this will not change (its own clock)
        readonly List<double> _netGaps = new List<double>();      // when the network heard a word gap, the last minute
        bool _changed;

        public Control Box { get { return _box; } }

        bool _hide;

        /// <summary>Hide the letters the network did not confirm (grey ones), instead of showing them grey.</summary>
        public bool HideUnconfirmed
        {
            get { return _hide; }
            set { if (_hide == value) return; _hide = value; ApplyHide(); }
        }

        // Every letter, space and line break shown or not, by the rule above.
        void ApplyHide()
        {
            bool wordShown = false, lineShown = false;
            foreach (Entry e in _entries)
            {
                if (e.Break != null)
                {
                    bool show = !_hide || lineShown;
                    if (show && e.Break.Parent == null) _paragraph.Inlines.InsertAfter(e.Run, e.Break);
                    else if (!show && e.Break.Parent != null) _paragraph.Inlines.Remove(e.Break);
                    lineShown = false; wordShown = false;
                    continue;
                }
                if (e.Bar != null) { lineShown = true; wordShown = false; continue; }   // the band bar always shows
                if (e.Text == " ")
                {
                    string want = !_hide || wordShown ? " " : string.Empty;
                    if (e.Run.Text != want) e.Run.Text = want;
                    wordShown = false;
                    continue;
                }
                string text = _hide && e.Doubted ? string.Empty : e.Text;
                if (e.Run.Text != text) e.Run.Text = text;
                if (text.Length > 0) { wordShown = true; lineShown = true; }
            }
            _changed = true;
        }

        public CwMixText()
        {
            _box = new RichTextBox
            {
                FontSize = 18,
                FontFamily = new FontFamily("Consolas"),
                IsReadOnly = true,
                IsTabStop = false,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Background = Brushes.White,
                Foreground = Brushes.Black
            };
            _paragraph = new Paragraph { Margin = new Thickness(0) };
            _box.Document = new FlowDocument(_paragraph) { PagePadding = new Thickness(4, 2, 4, 2), LineHeight = double.NaN };
            CwStripes.Apply(_box.Document);
            _box.MouseDoubleClick += OnDoubleClick;
            _box.ContextMenuOpening += OnContextMenuOpening;
            _marks = new CallsignMarks(_box, () => "CW");
            CwCallsignHover.Attach(_box);
        }

        public void Clear()
        {
            FinishRows(true);   // what is on the screen goes to the file before it is wiped
            _paragraph.Inlines.Clear();
            _entries.Clear();
            _netWaiting.Clear();
            _netGaps.Clear();
            _plainHeard.Clear();
            _seen.Clear();
            _breakNext = false; _handOver = false; _newLetter = false; _inSent = false; _lastSentT = double.NaN;
            _lastLetterT = double.NaN; _lastNote = 0; _lastWpm = 0;
            QrzLookup.ForgetAll();
            _changed = true;
        }

        // ANOTHER SOUND INPUT (2027-01-01). The readers are made anew and their clock starts at zero again, but the text on
        // the screen kept its old times. The network's first reading of the new sound then looked for its place by
        // time, found it in the old text, and wiped what stood there. So the old text is closed here: it ends with a
        // line break no stretch goes behind, and its times are moved to before the new clock's zero.
        /// <summary>The readers start anew. What is on the screen stays as it is, and what comes starts a new line.</summary>
        public void NewListening()
        {
            _netWaiting.Clear();
            _netGaps.Clear();
            _plainHeard.Clear();
            _final = double.PositiveInfinity;
            _breakNext = false; _handOver = false; _inSent = false; _lastSentT = double.NaN;
            _lastLetterT = double.NaN; _lastNote = 0; _lastWpm = 0;
            if (_entries.Count == 0) { _clockT = double.NaN; return; }

            double zero = double.IsNaN(_clockT) ? 0 : _clockT + (DateTime.UtcNow - _clockUtc).TotalSeconds;
            foreach (Entry e in _entries)
            {
                if (e.T >= zero) zero = e.T + 0.01;
                if (e.GapEnd >= zero) zero = e.GapEnd + 0.01;
            }
            foreach (Entry e in _entries)
            {
                e.T -= zero;                       // NaN stays NaN
                e.GapEnd -= zero;
                e.Raw = e.T;
                e.Settled = true;
            }
            _clockT -= zero;

            Entry last = _entries[_entries.Count - 1];
            if (last.Bar == null)                  // the band bar has ended its line itself, and is never read again
            {
                if (last.Break == null) AddBreak();
                _entries[_entries.Count - 1].Closed = true;
            }
            _changed = true;
            JudgeWords();                          // the line break has closed the last word
            _seen.Clear();                         // kept by the old clock
            if (_hide) ApplyHide();
        }

        static readonly string[] ProsignHandOver = { "<KN>", "<AR>", "<SK>", "<AS>" };
        const double SilenceThatProvesOver = 2.0;
        bool _breakNext, _handOver, _newLetter;
        double _lastLetterT = double.NaN, _lastNote, _lastWpm;

        /// <summary>One of Plain's letters (or " " between words), in the order Plain printed them, with the
        /// note and speed Plain hears as it prints it.</summary>
        public void AddPlain(string text, double t, double note, double wpm)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (text == "=") text = "<BT>";        // see AddNet
            bool space = text == " ";
            if (space)
            {
                if (_entries.Count == 0 || _entries[_entries.Count - 1].Text == " ") return;
                if (_entries[_entries.Count - 1].Bar != null) return;      // no space at the start of the line under the band bar
                string closed = LastWord();
                if (closed == "K" || closed == "BK") _handOver = true;
            }
            else
            {
                _inSent = false;
                if (NewTransmission(t, note, wpm)) AddBreak();
                _breakNext = Array.IndexOf(ProsignHandOver, text) >= 0;
                _handOver = false;
                _lastLetterT = t;
                if (note > 0) _lastNote = note;
                if (wpm > 0) _lastWpm = wpm;
                _newLetter = true;
                if (!double.IsNaN(t))
                {
                    _clockT = t; _clockUtc = DateTime.UtcNow;
                    _plainHeard.Add(new KeyValuePair<string, double>(text, t));
                    if (_plainHeard[0].Value < t - 60) _plainHeard.RemoveAll(p => p.Value < t - 40);
                }
            }
            var e = new Entry { Text = text, T = space ? double.NaN : t, Run = new Run(text) };
            _paragraph.Inlines.Add(e.Run);
            _entries.Add(e);
            if (_entries.Count > MostLetters)
            {
                FinishRows(false);   // rows about to be cut off the top are handed out first
                var gone = new List<string>();
                for (int i = 0; i < 500; i++)
                {
                    _paragraph.Inlines.Remove(_entries[i].Run);
                    if (_entries[i].Break != null && _entries[i].Break.Parent != null) _paragraph.Inlines.Remove(_entries[i].Break);
                    if (_entries[i].Bar != null && _entries[i].Bar.Parent != null) _paragraph.Inlines.Remove(_entries[i].Bar);
                    if (_entries[i].BarBreak != null && _entries[i].BarBreak.Parent != null) _paragraph.Inlines.Remove(_entries[i].BarBreak);
                    if (_entries[i].Call != null) gone.Add(_entries[i].Call);
                }
                _entries.RemoveRange(0, 500);
                // Its QRZ answer goes with it, unless the same call is still further down.
                foreach (string call in gone)
                    if (!_entries.Exists(x => x.Call == call)) QrzLookup.Forget(call);
            }
            _changed = true;
            if (space) JudgeWords();          // Plain has just closed a word
            FinishRows(false);
        }

        bool NewTransmission(double t, double note, double wpm)
        {
            if (_entries.Count == 0 || _entries[_entries.Count - 1].Break != null) return false;
            if (_entries[_entries.Count - 1].Bar != null) return false;    // the band bar has ended its line itself
            if (_breakNext) return true;
            if (double.IsNaN(_lastLetterT) || double.IsNaN(t)) return false;
            bool somebodyElse = (_lastNote > 0 && note > 0 && Math.Abs(note - _lastNote) >= CwDecodedText.DifferentNoteHz)
                || (_lastWpm > 0 && wpm > 0 && Math.Abs(wpm - _lastWpm) >= _lastWpm * CwDecodedText.DifferentSpeedFraction);
            double gap = t - _lastLetterT;
            if (_handOver && (somebodyElse || gap >= SilenceThatProvesOver)) return true;
            double dit = 1.2 / (_lastWpm > 0 ? _lastWpm : 20);
            return somebodyElse && gap >= dit * CwDecodedText.PauseInDits;
        }

        // The last word Plain closed (its letters since the last word gap).
        string LastWord()
        {
            var sb = new System.Text.StringBuilder();
            for (int k = _entries.Count - 1; k >= 0 && _entries[k].Text != " "; k--) sb.Insert(0, _entries[k].Text);
            return sb.ToString();
        }

        void AddBreak()
        {
            if (_entries.Count > 0 && _entries[_entries.Count - 1].Text == " " && _entries[_entries.Count - 1].Break == null)
            {
                // Plain's own word gap just before: it becomes the line break.
                Entry last = _entries[_entries.Count - 1];
                last.Break = new LineBreak();
                last.Run.Text = string.Empty;
                _paragraph.Inlines.InsertAfter(last.Run, last.Break);
                return;
            }
            var e = new Entry { Text = " ", T = double.NaN, Run = new Run(string.Empty), Settled = true, Break = new LineBreak() };
            _paragraph.Inlines.Add(e.Run);
            _paragraph.Inlines.Add(e.Break);
            _entries.Add(e);
        }

        /// <summary>One of the network's letters; held until the stretch it is in has been read whole.</summary>
        public void AddNet(string letter, double t) { AddNet(letter, t, t); }

        void AddNet(string letter, double t, double raw)
        {
            // The BT sign (-...-) is "=" from Plain and "<BT>" from the network - one sign, two spellings. Measured
            // on his 20 m session (2026-10-21, mix_truth.py): every "=" Plain read right was "replaced" by "<BT>".
            // Both are written <BT> (his choice, 2026-12-12; "=" until then), so it is confirmed like any other letter.
            if (letter == "=") letter = "<BT>";
            _netWaiting.Add(new Heard { Key = letter, Value = t, Raw = raw });
        }

        // SHOWN AT 3 SECONDS, CORRECTED AT 6 (his choice, 2026-12-29). The network now gives each stretch twice: as
        // it reads 3 s after the sound, and again 3 s later, when it has heard it once more and reads it better (see
        // CwDeepDecoder.LagSeconds). Both are shown in bold; the second takes the place of the first the way the
        // first takes the place of Plain's letters, so what reads the same stays where it is on the screen.
        //
        // `from`, `final` and `to` are on the network's own clock, and so is Entry.Raw: a letter's time here is
        // `early` sooner, and `early` follows the speed heard, so it can differ from one reading to the next.
        /// <summary>One reading of the network: all it hears in [from, to), instead of what it said of that stretch
        /// before. What is before `final` will not change again.</summary>
        public void Reread(IEnumerable<KeyValuePair<string, double>> letters, double from, double final, double to, double early)
        {
            _netWaiting.RemoveAll(n => n.Raw >= from);
            _netGaps.RemoveAll(g => g >= from);
            foreach (var n in letters) AddNet(n.Key, n.Key == " " ? n.Value : n.Value - early, n.Value);   // a gap is timed at its middle
            _final = final;
            Cover(to - early, from, early);
        }

        /// <summary>The network has finished reading [from, to): that stretch of the text becomes its reading.</summary>
        // THE NETWORK'S READING REPLACES PLAIN'S, STRETCH BY STRETCH (2026-10-27). Hybrid used to patch Plain's letters
        // one by one - each network letter matched to a Plain letter within SameLetterSeconds, a missing one put in
        // only near Plain, Plain's spaces kept next to a grey letter - and lost words the network had read: letters
        // lost at word ends ("4Z5SL" shown "SL", "10" shown "1"), spaces in words ("SUNSP OT"), words glued
        // ("LAZYDOG"). Measured (tools/HybridSim.py, his three sessions / W1AW / fist, words read):
        //     patching (before)                 898 / 1134 / 12     invented on his sessions 509
        //     the network's reading, whole     1075 / 1146 / 59                              506
        //     ... only near Plain (1 s)         933 / 1132 / 16                              350
        // The real window over the same audio (tools/HybridText.exe, line breaks and all, beam 8 bonus 2):
        //     line break moved to the silence, network word gap after a 3 s silence   1060 / 1145 / 59   536
        // Keeping only network letters near Plain lost real ones - Plain misses weak signals - and on the
        // empty-band recordings the network stays as quiet as Hybrid did (session1: 14 letters in 8 minutes vs 13).
        // Plain's letters the network did not read stay, grey (hidden unless he chose to see them).
        public void Covered(double from, double to) { Cover(to, double.PositiveInfinity, 0); }

        // again: the network's letters from here on (its own clock) are read anew.
        void Cover(double to, double again, double early)
        {
            var net = new List<Heard>();
            for (int i = _netWaiting.Count - 1; i >= 0; i--)
                if (_netWaiting[i].Value < to) { net.Add(_netWaiting[i]); _netWaiting.RemoveAt(i); }
            net.Sort((a, b) => a.Value.CompareTo(b.Value));
            var letters = new List<Heard>();
            foreach (var n in net)
                if (n.Key == " ") _netGaps.Add(n.Value); else letters.Add(n);
            // The network reads late: letters from before our own sending would land under our line - they are dropped
            // (Plain's reading of that stretch stays as it is).
            if (!double.IsNaN(_lastSentT)) letters.RemoveAll(n => n.Value <= _lastSentT);
            _netGaps.Sort();
            while (_netGaps.Count > 0 && _netGaps[0] < to - 60) _netGaps.RemoveAt(0);

            // The stretch in the text: everything after the last settled letter (one that is not read anew), up to the last letter before
            // `to`. Plain's spaces after that letter stay - the next stretch decides them.
            int first = 0;
            for (int k = _entries.Count - 1; k >= 0; k--)
                if (_entries[k].Closed || !double.IsNaN(_entries[k].T) && _entries[k].Settled && (_entries[k].Sent || _entries[k].Raw < again)) { first = k + 1; break; }
            int last = first - 1;
            for (int k = first; k < _entries.Count; k++)
                if (!double.IsNaN(_entries[k].T) && _entries[k].T < to) last = k;

            // What leaves it: Plain's letters (kept grey where the network read nothing near) and spaces; a line
            // break stays, before the first letter at or after the Plain letter it stood in front of.
            var grey = new List<Entry>();
            var breaks = new List<KeyValuePair<double, Entry>>();
            var old = new List<Entry>();
            for (int k = first; k <= last; k++)
            {
                Entry e = _entries[k];
                old.Add(new Entry { Text = e.Text, T = e.T, Run = e.Run, Break = e.Break, Doubted = e.Doubted });
                if (e.Break != null)
                {
                    // Line breaks come off at once, as before: one may be moved into settled text (MoveToSilence).
                    if (e.Break.Parent != null) _paragraph.Inlines.Remove(e.Break);
                    double at = to;
                    for (int j = k + 1; j <= last; j++) if (!double.IsNaN(_entries[j].T)) { at = _entries[j].T; break; }
                    // One already placed stays in the same silence, though the letters round it may move a little.
                    if (e.Placed)
                        for (int j = k - 1; j >= 0; j--) if (!double.IsNaN(_entries[j].T)) { at = (at + _entries[j].T) / 2; break; }
                    breaks.Add(new KeyValuePair<double, Entry>(at, e));
                }
                else if (!double.IsNaN(e.T) && !e.FromNet && !letters.Exists(n => Math.Abs(n.Value - e.T) <= SameLetterSeconds))
                {
                    e.Raw = e.T + early;
                    e.Run.FontWeight = FontWeights.Normal;
                    e.Run.Foreground = DoubtInk;
                    e.Doubted = true;
                    e.Settled = true;
                    grey.Add(e);
                }
            }
            // Read anew, the network may no longer hear a letter it had agreed with Plain on: Plain's comes back, grey.
            if (!double.IsPositiveInfinity(again))
            {
                double since = first > 0 ? LastTime(first - 1) : double.NaN;
                foreach (var p in _plainHeard)
                {
                    if (p.Value < again - early || p.Value >= to || p.Value <= since || p.Value <= _lastSentT) continue;
                    if (letters.Exists(n => Math.Abs(n.Value - p.Value) <= SameLetterSeconds)) continue;
                    bool there = false;
                    for (int k = first; k <= last && !there; k++) there = !_entries[k].FromNet && _entries[k].T == p.Value;
                    if (!there) grey.Add(new Entry { Text = p.Key, T = p.Value, Raw = p.Value + early, Settled = true, Doubted = true, Run = new Run(p.Key) { Foreground = DoubtInk } });
                }
            }
            if (last >= first) _entries.RemoveRange(first, last - first + 1);

            // What comes in, in time order: the network's letters (bold), the grey ones among them, the line breaks;
            // a space wherever the network heard a word gap between two of its letters.
            var items = new List<KeyValuePair<double, Entry>>();
            foreach (var n in letters)
                items.Add(new KeyValuePair<double, Entry>(n.Value, new Entry
                {
                    Text = n.Key, T = n.Value, Raw = n.Raw, Settled = true, FromNet = true,
                    Run = new Run(n.Key) { FontWeight = FontWeights.Bold }
                }));
            foreach (Entry g in grey) items.Add(new KeyValuePair<double, Entry>(g.T, g));
            foreach (var b in breaks) items.Add(new KeyValuePair<double, Entry>(b.Key - 1e-6, b.Value));
            items.Sort((a, b) => a.Key.CompareTo(b.Key));

            var fresh = new List<Entry>();
            double prevNet = double.NaN;
            bool afterGap = true;
            for (int k = first - 1; k >= 0; k--)
            {
                Entry e = _entries[k];
                if (e.Text == " ") break;
                if (!double.IsNaN(e.T) && !e.Doubted) { prevNet = e.T; afterGap = false; break; }
            }
            // The network's last letter before the stretch, across spaces: how long the silence before its next is.
            double lastNet = double.NaN;
            for (int k = first - 1; k >= 0 && _entries[k].Break == null; k--)
                if (!double.IsNaN(_entries[k].T) && !_entries[k].Doubted) { lastNet = _entries[k].T; break; }

            // A line break (Plain heard a new station) goes to the long silence just before, where the new over
            // really began - Plain often knows it only a word later ("PSE K CQ / CQ DE DG8NRI" on his live audio,
            // 2026-10-27). With no such silence it waits for the network's next word gap: Plain's breaks fell
            // inside words the network read whole - "RE PORT", "4Z 5SL" - and were all but one of the words Hybrid
            // lost on his 2nd and 3rd sessions.
            Entry waiting = null;
            foreach (var item in items)
            {
                Entry e = item.Value;
                if (e.Break != null)
                {
                    if (!e.Placed && MoveToSilence(e, item.Key, fresh, first)) continue;
                    if (afterGap || double.IsNaN(prevNet)) { fresh.Add(e); e.Placed = true; afterGap = true; prevNet = double.NaN; }
                    else waiting = e;
                    continue;
                }
                if (e.FromNet)
                {
                    if (!afterGap && !double.IsNaN(prevNet) && _netGaps.Exists(g => g > prevNet && g < e.T))
                    {
                        if (waiting != null) { fresh.Add(waiting); waiting.Placed = true; waiting = null; }
                        else fresh.Add(new Entry { Text = " ", T = double.NaN, Run = new Run(" "), Settled = true,
                                                   GapEnd = e.T, GapSeconds = double.IsNaN(lastNet) ? 0 : e.T - lastNet });
                    }
                    prevNet = e.T;
                    lastNet = e.T;
                    afterGap = false;
                }
                fresh.Add(e);
            }
            if (waiting != null) { waiting.Placed = false; fresh.Add(waiting); }

            // WHAT READS THE SAME STAYS ON THE SCREEN (his idea, 2026-12-08: "the jump happens only in the line being
            // printed ... a section of the line remains as it was, so there is no reason to print it again"). Every
            // letter of the stretch used to be taken off the screen and put back, so the whole row was laid out anew
            // each time the network caught up. Now every letter and space the network reads the same as Plain - in
            // the same order, wherever it is in the stretch (the longest run of them in common) - keeps its own Run,
            // only turned bold as the network's letters are; only what differs comes off or goes in. And his second
            // case, the same day: a row Plain started on a new line that the network joins to the row above - the
            // letters that stay the same stay put there too; only the line break and the changed letters move.
            int nOld = old.Count, nNew = fresh.Count;
            Func<Entry, Entry, bool> same = (o, f) =>
                ReferenceEquals(o.Run, f.Run)                                          // a grey letter, kept as it is
                // A grey letter matches only its own Run: matched by its text to another letter, two entries shared one
                // Run, and the grey one took it off the screen and put it "after" itself - "'Run' PreviousSibling does
                // not belong to this TextElementCollection" (his screen, 2026-12-08).
                || (o.Break == null && f.Break == null && !o.Doubted && !f.Doubted && o.Text == f.Text && double.IsNaN(o.T) == double.IsNaN(f.T));
            var common = new int[nOld + 1, nNew + 1];
            for (int i = nOld - 1; i >= 0; i--)
                for (int j = nNew - 1; j >= 0; j--)
                    common[i, j] = same(old[i], fresh[j]) ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
            var oldKept = new bool[nOld];
            var freshKept = new bool[nNew];
            for (int i = 0, j = 0; i < nOld && j < nNew; )
            {
                if (same(old[i], fresh[j]) && common[i, j] == common[i + 1, j + 1] + 1)
                {
                    oldKept[i] = freshKept[j] = true;
                    if (!ReferenceEquals(old[i].Run, fresh[j].Run))
                    {
                        Run r = old[i].Run;                                    // Plain's letter, the same as the network's
                        r.Text = fresh[j].Run.Text;
                        r.FontWeight = fresh[j].Run.FontWeight;
                        r.ClearValue(TextElement.ForegroundProperty);
                        r.ClearValue(TextElement.BackgroundProperty);
                        r.ClearValue(TextElement.FontSizeProperty);
                        r.ClearValue(FrameworkContentElement.CursorProperty);
                        r.ClearValue(FrameworkContentElement.ToolTipProperty);
                        r.Tag = null;
                        fresh[j].Run = r;
                    }
                    i++; j++;
                }
                else if (common[i + 1, j] >= common[i, j + 1]) i++;
                else j++;
            }
            for (int k = 0; k < nOld; k++)
                if (!oldKept[k] && old[k].Run.Parent != null) _paragraph.Inlines.Remove(old[k].Run);

            // Each new letter goes in just after the one before it (after its line break, if it has one); a new
            // letter at the very start goes in front of the first kept one, or of the text after the stretch.
            Run anchor = first < _entries.Count ? _entries[first].Run : null;
            Inline previous = null;
            for (int k = 0; k < nNew; k++)
            {
                Entry e = fresh[k];
                if (!freshKept[k])
                {
                    if (e.Run.Parent != null) _paragraph.Inlines.Remove(e.Run);     // a grey letter moving along
                    if (previous != null && previous.Parent == _paragraph && !ReferenceEquals(previous, e.Run)) _paragraph.Inlines.InsertAfter(previous, e.Run);
                    else
                    {
                        Inline next = anchor;
                        for (int j = k + 1; j < nNew; j++) if (freshKept[j]) { next = fresh[j].Run; break; }
                        if (next != null && next.Parent == _paragraph) _paragraph.Inlines.InsertBefore(next, e.Run); else _paragraph.Inlines.Add(e.Run);
                    }
                }
                previous = e.Run;
                if (e.Break != null)
                {
                    if (e.Break.Parent != null) _paragraph.Inlines.Remove(e.Break);
                    if (e.Run.Parent == _paragraph) _paragraph.Inlines.InsertAfter(e.Run, e.Break); else _paragraph.Inlines.Add(e.Break);
                    previous = e.Break;
                }
            }
            _entries.InsertRange(first, fresh);
            if (fresh.Count > 0 || last >= first) _changed = true;

            // A WORD CUT BY THE STRETCH IS JUDGED AND PAINTED AGAIN, WHOLE (his screen, 2026-11-27: "S5" green and
            // "3R" plain). A stretch ends at a time, which can fall inside a word: "S5" was replaced by one stretch,
            // "3R" by the next. The word still read "S53R", so JudgeWords saw it as already judged and the network's
            // new "3R" were never painted. Forgetting the judgement on the word's first letter repaints all of it.
            if (fresh.Count > 0 || last >= first)
                for (int k = first - 1; k >= 0 && _entries[k].Text != " " && !IsProsign(_entries[k]); k--)
                    if (k == 0 || _entries[k - 1].Text == " " || IsProsign(_entries[k - 1]))
                    {
                        _entries[k].Judged = null;
                        _entries[k].Call = null;
                        _entries[k].SplitSeen = null;      // a space put into the word (SplitWord) went with the stretch
                    }

            JudgeWords();
            if (_hide) ApplyHide();
            FinishRows(false);
        }

        // The time of the last letter up to entry k; NaN if there is none.
        double LastTime(int k)
        {
            for (; k >= 0; k--) if (!double.IsNaN(_entries[k].T)) return _entries[k].T;
            return double.NaN;
        }

        const double LongSilence = 2.0;          // seconds: a pause between overs, not between words
        const double BreakLateBy = 6.0;          // seconds: how far back from Plain's break that pause may be

        // Plain's line break `b`, heard at time t, made of the network's word gap after a long silence a little
        // earlier - in this stretch's new text or in the text already settled. Dropped (true) when another break
        // came a moment before with no such silence between: Plain often breaks twice for one new over (a K, then
        // the new note). False if there is neither.
        bool MoveToSilence(Entry b, double t, List<Entry> fresh, int first)
        {
            Entry found = null;
            bool settled = false;
            for (int k = fresh.Count - 1; k >= 0 && found == null; k--)
            {
                Entry e = fresh[k];
                if (!double.IsNaN(e.T) && e.T < t - BreakLateBy) return false;
                if (e.Break != null) return true;
                if (e.Text == " " && e.GapSeconds >= LongSilence && t - e.GapEnd <= BreakLateBy) found = e;
            }
            for (int k = first - 1; k >= 0 && found == null; k--)
            {
                Entry e = _entries[k];
                if (!double.IsNaN(e.T) && e.T < t - BreakLateBy) return false;
                if (e.Break != null) return true;
                if (e.Text == " " && e.GapSeconds >= LongSilence && t - e.GapEnd <= BreakLateBy) { found = e; settled = true; }
            }
            if (found == null) return false;
            found.Break = b.Break;
            found.Placed = true;
            found.Run.Text = string.Empty;
            if (settled) _paragraph.Inlines.InsertAfter(found.Run, found.Break);
            return true;
        }

        readonly SeenCalls _seen = new SeenCalls();

        double WordTime(int from, int to)
        {
            double t = double.NaN;
            for (int k = from; k < to; k++) if (!double.IsNaN(_entries[k].T)) t = _entries[k].T;
            return t;
        }

        // THE THREE-LETTER WORDS OF A CW CONTACT STAND ALONE (his rule, 2026-10-21): "5NN5NQSB" is "5NN 5N QSB" -
        // 5NN and QSB are whole words of their own, so wherever one comes out glued to other letters (a word gap
        // not heard) it gets a space before and after. He knows it can now and then be wrong, and takes that
        // small risk. Kept safe: only these words, which do not turn up inside ordinary English; never inside a
        // word of digits only (a serial number); and a Q-code is never taken out of a callsign - it can end one
        // (DL1QSL). 5NN, 599 and TNX are taken out even of a word shaped like a call: no callsign holds them,
        // and "5NN5NQSB" itself is call-shaped (5N is Nigeria) - it got the blue patch on his screen.
        static readonly string[] NeverInCalls = { "5NN", "599", "TNX" };

        // CQ DE IS ALWAYS TWO WORDS (his rule, 2026-10-21, on "Q CQDEDG8NRI"): "CQDE" glued together can only be
        // "CQ DE", so it is split in the middle and set off from what is glued to it. Only the pair - CQ or DE
        // alone are too short to be told from letters inside another word.
        const string CqDe = "CQDE";
        static readonly string[] QCodes =
        {
            "QRG", "QRL", "QRM", "QRN", "QRO", "QRP", "QRQ", "QRS", "QRT", "QRU", "QRV", "QRX", "QRZ",
            "QSB", "QSK", "QSL", "QSO", "QSP", "QSY", "QTH", "QTR"
        };

        // Only the last RecentEntries letters and spaces: older words are settled and were looked at already.
        const int RecentEntries = 400;

        void SplitStandAloneWords()
        {
            int first = Math.Max(0, _entries.Count - RecentEntries);
            while (first > 0 && _entries[first - 1].Text != " ") first--;     // from the start of a word
            for (int i = first; i < _entries.Count; )
            {
                if (_entries[i].Text == " " || _entries[i].Sent || IsProsign(_entries[i])) { i++; continue; }
                int j = i;
                while (j < _entries.Count && _entries[j].Text != " " && !IsProsign(_entries[j])) j++;
                if (j < _entries.Count) i = SplitWord(i, j);   // only a word already closed
                else i = j;
            }
        }

        // The word [from, to): spaces put in around every stand-alone word glued inside it. -> where the
        // next word starts.
        int SplitWord(int from, int to)
        {
            // The letters as they show (a hidden grey letter is not there for the eye), and where each sits.
            var shown = new System.Text.StringBuilder();
            var at = new List<int>();
            for (int k = from; k < to; k++)
            {
                if (_hide && _entries[k].Doubted) continue;
                foreach (char c in _entries[k].Text) { shown.Append(c); at.Add(k); }
            }
            string word = shown.ToString();
            // ONCE PER WORD, AND CHEAP FIRST (his frame log, 2026-10-21: the waterfall got worse the longer it ran).
            // Every word on the screen was looked at again whenever a word ended, each time with the callsign test
            // and its country lookup, so the work grew with the text. A word is now looked at again only when it
            // reads differently, and the callsign test runs only where a Q-code is actually inside it.
            if (_entries[from].SplitSeen == word) return to;
            _entries[from].SplitSeen = word;
            bool cqDe = word.IndexOf(CqDe, StringComparison.Ordinal) >= 0;
            if (word.Length <= 3 || !cqDe && !HasAny(word, NeverInCalls) && !HasAny(word, QCodes)) return to;
            bool digits = true;
            foreach (char c in word) if (!char.IsDigit(c)) digits = false;
            if (digits) return to;

            // The cuts, as positions in the word, then as entries a space goes in front of: first round the
            // words no call holds, then round the Q-codes in each piece that is not a callsign.
            var cuts = new SortedSet<int>();
            CutAround(word, 0, word.Length, NeverInCalls, cuts);
            for (int p = word.IndexOf(CqDe, StringComparison.Ordinal); p >= 0; p = word.IndexOf(CqDe, p + 1, StringComparison.Ordinal))
            {
                if (p > 0) cuts.Add(p);
                cuts.Add(p + 2);
                if (p + 4 < word.Length) cuts.Add(p + 4);
            }
            int start = 0;
            foreach (int end in new List<int>(cuts) { word.Length })
            {
                string piece = word.Substring(start, end - start);
                if (HasAny(piece, QCodes) && !CwDecodedText.IsOfferableCall(piece)) CutAround(word, start, end, QCodes, cuts);
                start = end;
            }
            if (cuts.Count == 0) return to;

            var before = new SortedSet<int>();
            foreach (int p in cuts) before.Add(at[p]);
            int added = 0;
            foreach (int k in before.Reverse())
            {
                if (k <= from) continue;
                var space = new Entry { Text = " ", T = double.NaN, Run = new Run(" "), Settled = true };
                _paragraph.Inlines.InsertBefore(_entries[k].Run, space.Run);
                _entries.Insert(k, space);
                added++;
            }
            if (added > 0)
            {
                _entries[from].Judged = null;
                _changed = true;
            }
            return to + added;
        }

        static bool HasAny(string word, string[] words)
        {
            foreach (string w in words) if (word.IndexOf(w, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // Positions before and after every one of `words` found in word[from, to) - the ends of the stretch excepted.
        static void CutAround(string word, int from, int to, string[] words, SortedSet<int> cuts)
        {
            foreach (string w in words)
                for (int p = word.IndexOf(w, from, to - from, StringComparison.Ordinal); p >= 0 && p + w.Length <= to;
                     p = p + 1 < to ? word.IndexOf(w, p + 1, to - p - 1, StringComparison.Ordinal) : -1)
                {
                    if (p > from) cuts.Add(p);
                    if (p + w.Length < to) cuts.Add(p + w.Length);
                }
        }

        // Every word closed by a space - Plain's as it stands, or the network's correction of it once it
        // has one: a callsign or not? A word already judged as it now reads is not asked again.
        void JudgeWords()
        {
            SplitStandAloneWords();
            int i = 0;
            while (i < _entries.Count)
            {
                if (_entries[i].Text == " " || _entries[i].Sent) { i++; continue; }
                // A PROSIGN IS A WORD OF ITS OWN, as in CwDecodedText: "LY2PX<AR>" came in glued (no gap heard
                // before the <AR>) and the call lost its patch.
                if (IsProsign(_entries[i]))
                {
                    if (_entries[i].Run.Tag != null) Paint(i, i + 1, null);
                    i++;
                    continue;
                }
                int j = i;
                var text = new System.Text.StringBuilder();
                var all = new System.Text.StringBuilder();
                for (; j < _entries.Count && _entries[j].Text != " " && !IsProsign(_entries[j]); j++)
                {
                    if (!_entries[j].Doubted) text.Append(_entries[j].Text);
                    all.Append(_entries[j].Text);
                    if (j > i) _entries[j].Judged = null;       // was the start of a word before two were joined
                }
                string word = text.ToString();
                if (j < _entries.Count && word != _entries[i].Judged)
                {
                    _entries[i].Judged = word;
                    // His own callsign: orange, never an offer (see CwDecodedText.OwnCallPatch).
                    if (CwDecodedText.IsOwnCall(word)) { Paint(i, j, null, -1, -1, true); i = j; continue; }
                    // A report: purple (see CwReport).
                    if (CwReport.Of(word) != null)
                    {
                        Paint(i, j, null, -1, -1, false, CwReport.InOver(WordsOfOverBefore(i), word));
                        i = j;
                        continue;
                    }
                    // A call sent twice with no gap: tried with its grey letters too, as one grey letter in one
                    // copy ("IT9ECYIT9ECY" with the first Y grey) would otherwise hide the repeat.
                    string call = word.IndexOf('<') >= 0 ? null
                        : CwDecodedText.IsOfferableCall(word) ? word
                        : CwDecodedText.RepeatedCall(word) ?? CwDecodedText.RepeatedCall(all.ToString());
                    double at = WordTime(i, j);
                    if (call != null)
                    {
                        _seen.Saw(call, at);
                        if (call != _entries[i].Call) Paint(i, j, call);
                    }
                    else
                    {
                        // A call heard a moment ago, inside this word: only its own letters get the patch.
                        string inside = _seen.Inside(word, at) ?? _seen.Inside(all.ToString(), at);
                        int start = inside == null ? -1 : all.ToString().IndexOf(inside, StringComparison.Ordinal);
                        int a = j, b = j;
                        if (start >= 0)
                        {
                            int pos = 0;
                            for (int k = i; k < j; k++)
                            {
                                int len = _entries[k].Text.Length;
                                if (pos + len > start && pos < start + inside.Length) { if (a == j) a = k; b = k + 1; }
                                pos += len;
                            }
                        }
                        else if (inside != null) { a = i; b = j; }
                        Paint(i, j, inside, a, b);
                    }
                }
                i = j;
            }
        }

        // The words standing before `at` in the same over - back to the line break, the band bar or our own
        // sending - as they are judged: grey letters left out.
        List<string> WordsOfOverBefore(int at)
        {
            int start = at;
            while (start > 0 && _entries[start - 1].Break == null && _entries[start - 1].Bar == null && !_entries[start - 1].Sent) start--;
            var words = new List<string>();
            var word = new System.Text.StringBuilder();
            for (int k = start; k <= at; k++)
            {
                bool sign = k < at && IsProsign(_entries[k]);
                if (k == at || sign || _entries[k].Text == " ")
                {
                    if (word.Length > 0) words.Add(word.ToString());
                    word.Clear();
                    if (sign && !_entries[k].Doubted) words.Add(_entries[k].Text);
                }
                else if (!_entries[k].Doubted) word.Append(_entries[k].Text);
            }
            return words;
        }

        static bool IsProsign(Entry e)
        {
            return e.Text.Length > 1 && e.Text[0] == '<';
        }

        // The word [from, to) shows the callsign `call` (or none): the letters [paintFrom, paintTo) get the
        // patch - all of them unless told otherwise - and the rest lose it.
        // own: the word is his own callsign - every letter orange, and nothing to click.
        // report: the word is a report (599) - purple, see CwDecodedText.ReportPatch.
        void Paint(int from, int to, string call, int paintFrom = -1, int paintTo = -1, bool own = false, string report = null)
        {
            if (paintFrom < 0) { paintFrom = from; paintTo = to; }
            _entries[from].Call = call;
            for (int k = from + 1; k < to; k++) { _entries[k].Call = null; _entries[k].Judged = null; }
            var runs = new List<Run>();
            for (int k = from; k < to; k++)
            {
                Entry e = _entries[k];
                Run r = e.Run;
                runs.Add(r);
                r.ClearValue(TextElement.FontSizeProperty);   // bigger only once QRZ.com confirms it (CallsignMarks)
                if (own)
                {
                    r.Background = CwDecodedText.OwnCallPatch;
                    r.Foreground = e.Doubted ? DoubtOnOwn : CwDecodedText.OwnCallInk;
                    r.Tag = null;
                    r.ClearValue(FrameworkContentElement.CursorProperty);
                    r.ToolTip = null;
                }
                else if (report != null)
                {
                    r.Background = CwDecodedText.ReportPatch;
                    r.Foreground = e.Doubted ? DoubtOnPatch : CwDecodedText.ReportInk;
                    r.Tag = null;
                    r.DataContext = report;
                    r.Cursor = System.Windows.Input.Cursors.Hand;
                    r.ToolTip = CwDecodedText.ReportTip(report);
                }
                else if (call != null && k >= paintFrom && k < paintTo)
                {
                    r.Background = CwDecodedText.CallsignPatch;
                    r.Foreground = e.Doubted ? DoubtOnPatch : CwDecodedText.CallsignInk;
                    r.Tag = call;
                    r.Cursor = System.Windows.Input.Cursors.Hand;
                    r.ToolTip = "Double-click to put " + call + " in the DX Callsign box.\nRight-click to check it on QRZ.com.";
                }
                else
                {
                    r.ClearValue(TextElement.BackgroundProperty);
                    if (e.Doubted) r.Foreground = DoubtInk; else r.ClearValue(TextElement.ForegroundProperty);
                    r.Tag = null;
                    r.ClearValue(FrameworkContentElement.CursorProperty);
                    r.ToolTip = null;
                }
            }
            _changed = true;
            if (call != null && QrzLookup.HasLogin) MarkIfRegistered(runs, call, OverOf(from));
        }

        // The line a word stands in, for "once per over": the line break before it (the text itself for the
        // first line). Only ever compared - see VoiceAlerts.SayCallsign.
        object OverOf(int from)
        {
            for (int k = from - 1; k >= 0; k--)
                if (_entries[k].Break != null) return _entries[k].Break;
            return _paragraph;
        }

        // Asks QRZ.com in the background; if it knows the call (and the word still shows that call) the word gets
        // the look it would have in the cluster - see CallsignLook.
        //
        // SAID ALOUD AT THE MOMENT IT TURNS GREEN (his word, 2026-12-10: "big delay !!!"). It was tried the other
        // way the same day - speak only once the network had read the word and nothing could change it - because
        // an early green reading is sometimes changed afterwards (HB9E, then HB9EZQ; ZL3XD before ZL3XDJ). That
        // made the voice seconds late, and he will not have it. So: green and voice together, and now and then
        // a callsign is said that the text then corrects. VoiceAlerts still keeps it to once per over and never
        // the same callsign twice running.
        async void MarkIfRegistered(List<Run> runs, string call, object over)
        {
            try
            {
                string band = CallsignLook.BandNow();
                VoiceAlerts.PrepareCallsign(call);   // the sound is made while QRZ.com is being asked
                QrzResult result = await QrzLookup.CheckAsync(call);
                if (result.Answer != QrzAnswer.Registered) return;
                List<Run> shown = runs.FindAll(r => r.Parent != null && r.Tag != null && r.Tag.ToString() == call);
                if (shown.Count == 0) return;
                // A letter the decoder is not sure of stays paler than the rest.
                List<bool> doubted = shown.ConvertAll(r => _entries.Exists(e => ReferenceEquals(e.Run, r) && e.Doubted));
                _marks.Confirm(shown.ToArray(), doubted.ToArray(), call, band);
                string tip = CwDecodedText.ConfirmedTip(call, LotwUserService.IsLotwUser(call));
                foreach (Run r in shown) r.ToolTip = tip;
                if (_box.IsVisible) VoiceAlerts.SayCallsign(call, over);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        Run RunUnderMouse(Point at)
        {
            var position = _box.GetPositionFromPoint(at, false);
            return position == null ? null : position.Parent as Run;
        }

        void OnDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            try
            {
                Run run = RunUnderMouse(e.GetPosition(_box));
                string report = CwDecodedText.ReportOf(run);
                if (report != null)
                {
                    var take = ReportChosen;
                    if (take != null) take(report);
                    e.Handled = true;
                    return;
                }
                if (run == null || run.Tag == null) return;
                var handler = CallsignChosen;
                if (handler == null) return;
                QrzCallsignWindow.CloseNow();   // first: filling the DX Callsign box may take a moment
                handler(run.Tag.ToString());
                e.Handled = true;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            try
            {
                Run run = RunUnderMouse(System.Windows.Input.Mouse.GetPosition(_box));
                if (run == null || run.Tag == null) return;
                string call = run.Tag.ToString().Trim().ToUpperInvariant();
                if (call.Length == 0) return;
                e.Handled = true;
                QrzCallsignWindow.Open(call, Window.GetWindow(_box), false, CallsignMarks.WhyOf(run), CallsignMarks.OnScreen(_box, run));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>Keeps the newest text in sight. On the screen timer.</summary>
        // A NEW LETTER IS ALWAYS SEEN (his rule, 2026-10-21): it used to follow only while the view was at the
        // bottom, so after he scrolled up new letters were typed out of sight. Now a new letter from Plain brings
        // the last line back into view; the network settling older letters does not move the view.
        public void Show()
        {
            if (!_changed) return;
            _changed = false;
            bool newLetter = _newLetter;
            _newLetter = false;
            if (newLetter || _box.VerticalOffset + _box.ViewportHeight >= _box.ExtentHeight - 30) ScrollToEndInFrame();
        }

        // THE SCROLL MUST NOT LAY THE TEXT OUT BY ITSELF (2026-12-08, his report for days: "the already printed part
        // of a line is re-printed", "all lines jump"). RichTextBox.ScrollToEnd lays the whole document out on the
        // spot - here, inside the 50 ms screen timer. Laying out takes the changed rows' old drawings off the screen
        // at once, but their new drawings only go to the screen with the next frame. The filter waterfall sends
        // something to the screen on every frame, so that half-done state went out too: rows already printed were
        // blank for one to three frames (16-50 ms; longer in his Debug build), then back - on every pass of the
        // network that changed a row. Found by filming the real window off the screen (Research/CwDecode/tools/
        // HybridLive.cs: 13-15 blanks in 100 s of a recording at 3x; none without the filter waterfall, and none
        // with this). The box's own scroller is asked instead: it only notes the wish and scrolls when the next
        // frame lays the text out, so the old rows leave and the new ones arrive in the same frame.
        ScrollViewer _scroller;

        void ScrollToEndInFrame()
        {
            if (_scroller == null && _box.Template != null)
                _scroller = _box.Template.FindName("PART_ContentHost", _box) as ScrollViewer;
            if (_scroller != null) _scroller.ScrollToEnd();
            else _box.ScrollToEnd();        // not drawn yet: nothing on the screen to go blank
        }
    }
}
