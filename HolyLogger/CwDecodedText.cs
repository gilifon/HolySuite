using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Xml.Linq;

namespace HolyLogger
{
    // THE DECODED TEXT, WITH THE CALLSIGNS IN IT PICKED OUT AND READY TO BE LOGGED.
    //
    // This is where reading turns into logging. A decoder that only prints leaves the operator to
    // read a callsign off the screen and type it again; picking it out and letting him double-click
    // it into the log is the whole difference between a curiosity and a tool.
    //
    // COLOURED MEANS "SHAPED LIKE A CALLSIGN", NOT "CORRECT". The decoder gets characters wrong, so
    // a wrong group can look every bit as much like a callsign as a right one - 4Z5SR for 4Z5SL. It
    // is therefore never put into the log by itself: the operator double-clicks the one he means,
    // having heard the station himself. The colour is an offer, not an answer.
    //
    // The test for what looks like a callsign is CallsignIdentity's, the same one the entry form
    // warns with and the Log Fixer repairs by - so this window and the rest of the program cannot
    // disagree about what a callsign is. His own callsign is never offered back to him, and the same
    // class knows 4Z5SL/M is still him.
    public class CwDecodedText
    {
        // Words are only judged when they are finished, so a callsign is coloured as its last letter
        // arrives rather than flickering through every wrong shape on the way.
        const int MostBlocks = 400;
        const int BlocksTrimmedAtOnce = 100;

        // WHAT PROVES A "K" MEANT "OVER".
        //
        // Not the K. K is a letter as much as a signal - it turns up alone in spaced-out sending, in
        // a callsign read back letter by letter, and in whatever the decoder makes of a burst of
        // noise. Breaking the line on the K alone chops transmissions in half.
        //
        // Silence after it was the second guess and it was wrong too, for the opposite reason: when
        // a K really does mean over, the other station comes straight back, often inside a second.
        // Waiting for a long quiet misses exactly the handovers it was meant to catch.
        //
        // WHAT ACTUALLY CHANGES IS THE STATION. A different operator is on a slightly different note
        // - nobody zero-beats exactly - and sends at a different speed. Both are already measured,
        // every moment, by the decoder feeding this window. So the question "did the turn change?"
        // is answered by "is this a different man sending?", which is the same question and a far
        // easier one.
        //
        // A tone this far apart is a different station. The note is now measured to a few Hz - see
        // InterpolatedNote in CwDecoder, which fits a curve through the strongest filter and its two
        // neighbours instead of rounding to the nearest 25 - so fifteen is comfortably outside what
        // the measurement itself can wobble by, and well inside how far apart two operators net.
        internal const double DifferentNoteHz = 25.0;

        // And a speed this much apart, as a fraction. Operators an eighth apart in speed are not the
        // same operator; the same operator does not change by an eighth in one second.
        internal const double DifferentSpeedFraction = 0.20;

        // With the note and speed both unchanged - two stations truly nose to nose - there is
        // nothing left but the gap. Long, because a gap this size inside one transmission would be
        // remarkable, and a wrong break costs more than a missed one.
        static readonly TimeSpan SilenceThatProvesOver = TimeSpan.FromSeconds(2.0);

        // How long a pause has to be, counted in dits so it follows the speed, before it can be the
        // turnaround between two stations rather than a gap between two words.
        //
        // TWELVE WAS FAR TOO EAGER. A word gap is seven dits, so twelve leaves almost no margin: at
        // 32 WPM it is 450 milliseconds against a word gap of 262, and an operator who pauses to
        // think beats it every time. Lines were breaking three and four times inside one
        // transmission - after "BE", after "EE", after a lone C. Thirty is about a second at 32 WPM
        // and over a second and a half at 20, which is a turnaround and not a hesitation.
        internal const double PauseInDits = 30.0;

        // WHITE ON BLUE, not blue text. A callsign in the middle of decoded text has to be findable
        // at a glance while the operator is listening, and a coloured word among black ones is easy
        // to miss; a filled patch is not. It also reads the same on every colour scheme, where blue
        // text on dark paper does not.
        internal static readonly Brush CallsignInk = Brushes.White;
        internal static readonly Brush CallsignPatch = Frozen(Color.FromRgb(0x00, 0x77, 0xCC));

        // WHEN QRZ.COM KNOWS IT, IT LOOKS AS IT WOULD IN THE CLUSTER (his rule, 2026-12-14; it was a green patch,
        // and yellow for an LoTW user). Blue says only "shaped like a callsign", and the decoder can make a
        // wrong one look every bit as right - 4Z5SR for 4Z5SL. A callsign with a QRZ record is far more
        // likely to be what was sent, so it is checked by itself as it is decoded, and then takes the
        // cluster's colours, frames and star - all of them from CallsignLook, none of them written here.
        // Still an offer and not an answer: a misread can land on somebody else's real call. Stays blue
        // when QRZ says no, and when it cannot be asked.
        readonly CallsignMarks _marks;

        /// <summary>What a callsign confirmed by QRZ.com says when the mouse rests on it.</summary>
        internal static string ConfirmedTip(string call, bool lotw)
        {
            return call + (lotw ? " is registered on QRZ.com and uses LoTW." : " is registered on QRZ.com.")
                 + "\nDouble-click to put it in the DX Callsign box.";
        }

        // ORANGE IS HIS OWN CALLSIGN (his request, 2026-12-05): the callsign in the Station Callsign box, and
        // its /P and /M forms. He sees at once that somebody is calling him, and where his own call went out
        // in what he sent. Black on orange, and never an offer: no double-click, no QRZ check - a man does
        // not log himself.
        internal static readonly Brush OwnCallInk = Brushes.Black;
        internal static readonly Brush OwnCallPatch = Frozen(Color.FromRgb(247, 160, 138));   // his pick 2026-12-06 (243,109,75), then "lighter" (was FF9800)

        // PURPLE IS A REPORT (his request, 2026-12-12): 5NN, 599, 57N ... - see CwReport. Double-click puts it in
        // the RST-R box. The run carries the report in DataContext, not in Tag: Tag means "a callsign" to the
        // QRZ card, the double-click and the joining of pieces.
        internal static readonly Brush ReportInk = Brushes.White;
        internal static readonly Brush ReportPatch = Frozen(Color.FromRgb(0x6A, 0x1B, 0x9A));

        internal static string ReportTip(string report)
        {
            return "Double-click to put " + report + " in the RST-R box.";
        }

        /// <summary>The report this word is shown as (599), or null when it is not shown as one.</summary>
        internal static string ReportOf(Run run)
        {
            return run != null && ReferenceEquals(run.Background, ReportPatch) ? run.DataContext as string : null;
        }

        // WHAT THE STATION CALLSIGN BOX SHOWS (his screen, 2026-12-06): with a 4X1ZQ log open he typed 4Z5SL
        // in the box; the change guard kept the saved setting at 4X1ZQ, so his 4Z5SL came out green, not
        // orange. Orange follows the box he sees; the saved setting only when the box can't be read here.
        static string MyCall()
        {
            try
            {
                var main = System.Windows.Application.Current?.MainWindow as MainWindow;
                if (main != null && main.Dispatcher.CheckAccess())
                {
                    string box = main.CurrentStationCallsign;
                    if (box.Length > 0) return box;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            try { return (Properties.Settings.Default.my_callsign ?? string.Empty).Trim(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
        }

        /// <summary>Is this word his own callsign (a stroke form of it included)?</summary>
        internal static bool IsOwnCall(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            string mine = MyCall();
            return mine.Length > 0 && CallsignIdentity.LooksLikeCallsign(word) && CallsignIdentity.Same(word, mine);
        }

        // A PIECE OF HIS OWN CALLSIGN IS NOT A CALLSIGN HEARD INSIDE A WORD (his screen, 2026-12-05): the
        // decoder once read "4Z5S" as a word, a good callsign shape, and for the next minute and a half every
        // 4Z5SL was shown with a blue 4Z5S patch and a plain L.
        internal static bool IsPieceOfOwnCall(string call)
        {
            if (string.IsNullOrEmpty(call)) return false;
            string mine = MyCall();
            return call.Length < mine.Length && mine.IndexOf(call, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static Brush Frozen(Color colour)
        {
            var brush = new SolidColorBrush(colour);
            brush.Freeze();
            return brush;
        }

        readonly RichTextBox _box;
        readonly Paragraph _paragraph;
        Run _word;
        bool _atLineStart = true;
        DateTime _handedOverAt = DateTime.MinValue;
        double _noteAtHandover, _speedAtHandover;
        bool _lastWasProsignEnd;
        DateTime _lastLetterAt = DateTime.MinValue;
        double _lastNote, _lastSpeed;

        /// <summary>
        /// The note and speed the decoder is hearing right now. Set by the window before each
        /// Append, and used to tell a new station from the same one carrying on - see the note above
        /// DifferentNoteHz.
        /// </summary>
        public double ToneHz { get; set; }
        public double Wpm { get; set; }

        /// <summary>A line feed in the text starts a new line (RTTY); off for CW.</summary>
        public bool LineEndsAsSent { get; set; }

        // OUR OWN SENDING, in its own colour (the RTTY window, 2026-10-22): what went out, written into the
        // same running text as what came in, so the QSO reads as one conversation. Never offered as a
        // callsign - it is our own text.
        static readonly Brush SentInk = MakeSentInk();
        static Brush MakeSentInk()
        {
            var b = new SolidColorBrush(Color.FromRgb(0xB7, 0x1C, 0x1C));
            b.Freeze();
            return b;
        }

        Run _sentWord;      // the word of ours being written: one Run a word, so his own callsign can be orange

        /// <summary>Text we sent ourselves: written in red, line ends kept, no callsigns picked out of it -
        /// only his own, in orange.</summary>
        public void AppendSent(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            EndWordHere();
            _word = null;
            _overWords.Clear();      // whoever is heard after us is a new over
            foreach (char c in text)
            {
                if (c == '\r') continue;
                if (c == '\n') { _sentWord = null; BreakLineNow(); continue; }
                if (c == ' ' && _atLineStart) continue;
                if (_atLineStart) _rowStartedUtc = DateTime.UtcNow;
                _atLineStart = false;

                if (c == ' ')
                {
                    _sentWord = null;
                    _paragraph.Inlines.Add(new Run(" ") { Foreground = SentInk });
                    continue;
                }
                if (_sentWord == null || !ReferenceEquals(_paragraph.Inlines.LastInline, _sentWord))
                {
                    _sentWord = new Run(string.Empty) { Foreground = SentInk };
                    _paragraph.Inlines.Add(_sentWord);
                }
                _sentWord.Text += c;

                // His callsign as its last letter goes out; back to red if the word runs on past it.
                if (IsOwnCall(_sentWord.Text)) ColourAsOwnCall(_sentWord);
                else if (ReferenceEquals(_sentWord.Background, OwnCallPatch))
                {
                    _sentWord.ClearValue(TextElement.BackgroundProperty);
                    _sentWord.ClearValue(TextElement.FontWeightProperty);
                    _sentWord.Foreground = SentInk;
                }
            }
            Trim();
            ScrollToEndInFrame(_box);
        }

        // THE BAND BAR (his request, 2026-12-10): a red bar across the whole width of the decoder with the band
        // printed in it several times - "20M   20M   20M" - put into the text when the decoder opens and every
        // time the radio changes band, so he can see which band everything under it was heard on. A bar and not a
        // line of letters, so that it cannot be mistaken for something a station sent. The window decides when
        // (CwDecodeWindow.ShowBandWhenChanged); this draws it, for this box and for the Mix box alike.
        //
        // WHICH WAY EACH BAND LIES (his screen, 2026-12-10): a down arrow by the band - "▼ 20M" - because the bar
        // names what is UNDER it; and when there is text of another band above, that band too, with up arrows -
        // "▲ 40M" - so the bar reads as the border between the two.
        const int BandTimesInBar = 5;
        static readonly Brush BandBarBrush = Frozen(Color.FromRgb(0xD3, 0x2F, 0x2F));   // the CW key's red

        /// <summary>bandAbove: the band of the text over the bar, or null when there is none (the decoder has
        /// just opened, or the text was cleared).</summary>
        internal static InlineUIContainer BandBar(RichTextBox box, string band, string bandAbove)
        {
            // ONE BAR, ONE LINE, EXACTLY (his screen, 2026-12-10: the bars lay over the text above and below).
            // Every line of the decoded text is CwStripes.LineHeight tall whatever stands in it (BlockLineHeight),
            // so anything taller simply spills over its neighbours: the first bar had a margin, and the second a
            // second row for the band above. Measured in a test window: a bar of exactly that height, no margin,
            // lands exactly on its own line, for every font and size tried. So there is never a second row.
            //
            // His layout for a change of band: the old band at the two ends with up arrows, the new band in the
            // three places between with down arrows -  "▲ 20M   ▼ 40M   ▼ 40M   ▼ 40M   ▲ 20M".
            // With nothing above (just opened, or cleared) all five are the band below.
            bool change = !string.IsNullOrEmpty(bandAbove) && bandAbove != band;
            var row = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1 };
            for (int i = 0; i < BandTimesInBar; i++)
            {
                bool end = i == 0 || i == BandTimesInBar - 1;
                string name = change && end ? bandAbove : band;
                string arrow = change && end ? "▲" : "▼";
                // The arrow stands before the band everywhere but in the last place, where it stands after
                // it - the two ends mirror each other (his request, 2026-12-10): "▲ 20M  ...  20M ▲".
                bool arrowAfter = i == BandTimesInBar - 1;
                row.Children.Add(new TextBlock
                {
                    Text = arrowAfter ? name + " " + arrow : arrow + " " + name,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    // The two end ones pushed out to the bar's edges, the three between left where they
                    // were, in the middle of their places (his request, 2026-12-10).
                    HorizontalAlignment = i == 0 ? HorizontalAlignment.Left
                                        : i == BandTimesInBar - 1 ? HorizontalAlignment.Right
                                        : HorizontalAlignment.Center,
                    Margin = new Thickness(i == 0 ? 8 : 0, 0, i == BandTimesInBar - 1 ? 8 : 0, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            var bar = new Border
            {
                Background = BandBarBrush,
                Height = CwStripes.LineHeight,
                Child = row,
                SnapsToDevicePixels = true,
                Width = BandBarWidth(box)
            };
            var holder = new InlineUIContainer(bar) { BaselineAlignment = BaselineAlignment.Top };

            // AS WIDE AS THE LINE, to the last pixel a letter could stand in (the first one was a scroll bar's width
            // short, and a decoded K sat at its right end - his screen). It follows the box when the window is made
            // wider or narrower, and when the scroll bar comes or goes. A bar no longer in the text (Clear, or
            // trimmed off the top) lets go of the box at the next change.
            ScrollViewer watched = null;
            SizeChangedEventHandler fit = null;
            ScrollChangedEventHandler scrolled = null;
            Action letGo = () =>
            {
                box.SizeChanged -= fit;
                if (watched != null) watched.ScrollChanged -= scrolled;
            };
            scrolled = (s, e) =>
            {
                if (holder.Parent == null) { letGo(); return; }
                if (e.ViewportWidthChange != 0) bar.Width = BandBarWidth(box);
            };
            fit = (s, e) =>
            {
                if (holder.Parent == null) { letGo(); return; }
                if (watched == null)
                {
                    watched = TextScroller(box);
                    if (watched != null) watched.ScrollChanged += scrolled;
                }
                bar.Width = BandBarWidth(box);
            };
            box.SizeChanged += fit;
            watched = TextScroller(box);
            if (watched != null) watched.ScrollChanged += scrolled;
            return holder;
        }

        static ScrollViewer TextScroller(RichTextBox box)
        {
            return box.Template != null ? box.Template.FindName("PART_ContentHost", box) as ScrollViewer : null;
        }

        // The width of a line of the text: what the box shows (less the scroll bar when there is one), less the
        // page's side padding. A box not shown yet has no width; the bar is fitted when it gets one.
        static double BandBarWidth(RichTextBox box)
        {
            ScrollViewer scroller = TextScroller(box);
            double shown = scroller != null && scroller.ViewportWidth > 0 ? scroller.ViewportWidth : box.ActualWidth;
            double padding = 8;
            var page = box.Document;
            if (page != null) padding = page.PagePadding.Left + page.PagePadding.Right;
            return Math.Max(120, shown - padding - 2);
        }

        /// <summary>The band bar, on a line of its own; what is decoded next starts under it.</summary>
        public void AppendBand(string band, string bandAbove)
        {
            if (string.IsNullOrEmpty(band)) return;
            EndWordHere();
            _word = null;
            _sentWord = null;
            if (!_atLineStart) BreakLineNow();

            _paragraph.Inlines.Add(BandBar(_box, band, bandAbove));
            _paragraph.Inlines.Add(new LineBreak());
            _atLineStart = true;
            _over = new object();

            // In the saved text file too, as a row of its own.
            var told = RowFinished;
            if (told != null)
            {
                try { told(DateTime.UtcNow, "--- " + band + " ---"); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            Trim();
            ScrollToEndInFrame(_box);
        }

        // THE SCROLL MUST NOT LAY THE TEXT OUT BY ITSELF (2026-12-08; found in the Hybrid box, see CwMixText.Show):
        // RichTextBox.ScrollToEnd lays the document out on the spot, inside the screen timer, which takes the
        // changed row's old drawing off the screen a frame before its new one goes out - the row blinks when
        // something else (the filter waterfall) sends every frame to the screen. The box's own scroller only
        // notes the wish and scrolls when the next frame lays the text out.
        internal static void ScrollToEndInFrame(RichTextBox box)
        {
            var scroller = box.Template != null ? box.Template.FindName("PART_ContentHost", box) as ScrollViewer : null;
            if (scroller != null) scroller.ScrollToEnd();
            else box.ScrollToEnd();         // not drawn yet: nothing on the screen to blink
        }

        /// <summary>A callsign the operator double-clicked, ready for the log.</summary>
        public event Action<string> CallsignChosen;

        /// <summary>A report the operator double-clicked (599).</summary>
        public event Action<string> ReportChosen;

        // The words heard so far in this over (this line), for CwReport. What we sent is not among them.
        readonly List<string> _overWords = new List<string>();

        /// <summary>
        /// The turn has changed hands - raised at the same moment the line breaks, and for the same
        /// reasons: a proven K, BK or prosign, or a pause followed by somebody else sending.
        ///
        /// This window is where the handover is worked out, and until now the decoder never heard
        /// about it: it went on using the old operator's speed and misread the first seconds of the
        /// new one. So what is decided here is told back to it - see ForgetTheOperator.
        /// </summary>
        public event Action TurnChanged;

        void TurnHasChanged()
        {
            TellRowEnded();
            _paragraph.Inlines.Add(new LineBreak());
            _atLineStart = true;
            _over = new object();   // a callsign is said once per over
            _overWords.Clear();
            var told = TurnChanged;
            if (told != null) told();
        }

        public RichTextBox Box { get { return _box; } }

        // ROWS TO A TEXT FILE (his request, 2026-12-03): each row as it ends - a new line, Clear, or the window
        // asking for the open one - goes out with the UTC moment its first letter was shown. The window writes it.
        public event Action<DateTime, string> RowFinished;
        DateTime _rowStartedUtc = DateTime.MinValue;

        /// <summary>Hands out the row being written now (the window closing, saving stopped). It is not
        /// handed out again when it ends.</summary>
        public void FinishOpenRow() { TellRowEnded(); }

        void TellRowEnded()
        {
            DateTime started = _rowStartedUtc;
            _rowStartedUtc = DateTime.MinValue;
            var told = RowFinished;
            if (told == null || started == DateTime.MinValue) return;

            var parts = new System.Collections.Generic.List<string>();
            for (Inline i = _paragraph.Inlines.LastInline; i != null && !(i is LineBreak); i = i.PreviousInline)
            {
                var run = i as Run;
                if (run != null) parts.Add(run.Text);
            }
            parts.Reverse();
            string row = string.Concat(parts).Trim();
            if (row.Length == 0) return;
            try { told(started, row); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        public CwDecodedText(RichTextBox box)
        {
            _box = box;
            _paragraph = new Paragraph { Margin = new Thickness(0) };
            _box.Document = new FlowDocument(_paragraph)
            {
                PagePadding = new Thickness(4, 2, 4, 2),
                LineHeight = double.NaN
            };
            _box.MouseDoubleClick += OnDoubleClick;
            _box.ContextMenuOpening += OnContextMenuOpening;
            _marks = new CallsignMarks(_box, () => LineEndsAsSent ? "RTTY" : "CW");   // LineEndsAsSent: the RTTY window
            CwCallsignHover.Attach(_box);
        }

        public void Clear()
        {
            TellRowEnded();   // what is on the screen goes to the file before it is wiped
            _paragraph.Inlines.Clear();
            QrzLookup.ForgetAll();
            _word = null;
            _atLineStart = true;
            _handedOverAt = DateTime.MinValue;
            _noteAtHandover = 0; _speedAtHandover = 0;
            _lastLetterAt = DateTime.MinValue; _lastNote = 0; _lastSpeed = 0;
            _recentCalls.Clear(); _recentCallOrder.Clear();
            _overWords.Clear();
            _seen.Clear();
        }

        /// <summary>Adds newly decoded text, colouring any callsign as its last letter arrives.</summary>
        public void Append(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            // In CW "=" is the BT sign, shown as the other signs are (his choice, 2026-12-12). RTTY's "=" is an "=".
            if (!LineEndsAsSent) text = text.Replace("=", "<BT>");

            foreach (char c in text)
            {
                // A PROSIGN IS A WORD OF ITS OWN, whatever is written against it. They arrive with no
                // space around them - "E74MW<SK>EE" is what came off the air - so without this the
                // callsign, the prosign and whatever follows are one long word: not a callsign, so
                // not offered for the log, and not <SK>, so the turn never ended. The brackets are
                // the boundary, because only a prosign has them.
                if (c == '<') EndWordHere();
                if (_lastWasProsignEnd) { EndWordHere(); _lastWasProsignEnd = false; }
                _lastWasProsignEnd = c == '>';

                // RTTY SENDS ITS OWN LINE ENDS (the RTTY decoder sets this): a station's CR LF is a new line
                // in the box, as it was on his screen. CW has none, and keeps its turn rules below.
                if (LineEndsAsSent && (c == '\r' || c == '\n'))
                {
                    EndWordHere();
                    if (c == '\n') BreakLineNow();
                    continue;
                }

                if (c == ' ' || c == '\r' || c == '\n')
                {
                    // A TURN ENDS, SO THE LINE ENDS - but the K alone does not prove the turn ended.
                    // Noted here, and acted on below only if he really did stop.
                    EndWordHere();

                    // No run of blank space at the start of a fresh line.
                    if (_atLineStart) continue;

                    _paragraph.Inlines.Add(new Run(c.ToString()));
                    continue;
                }

                // IS THIS THE SAME MAN STILL SENDING, OR THE ONE ANSWERING HIM? That is the whole
                // question, and it is asked HERE - as the next letter arrives after a K - rather
                // than at the K itself, because the K alone proves nothing. The two rules that were
                // tried before this one, and why each was wrong, are at the top of this file.
                // A TURN CHANGES WHETHER OR NOT THE "K" SURVIVED THE DECODING.
                //
                // Waiting for a clean K is too fragile: it arrives welded to whatever came before -
                // "E74MW<SK>EE", "-HW?BK" - because the space in front of it was never decoded, and
                // sometimes it is simply misread. So the K is no longer the only way in.
                //
                // The other way needs no K at all: a PAUSE, and then a DIFFERENT MAN sending. Both
                // halves are required. A pause alone is just a gap between words; a different note
                // alone is the signal drifting or fading. Together they are somebody else taking the
                // frequency, which is exactly what a new line is for.
                if (_handedOverAt == DateTime.MinValue && _lastLetterAt != DateTime.MinValue)
                {
                    double dit = Wpm > 0 ? 1200.0 / Wpm : 60.0;
                    bool realPause = (DateTime.UtcNow - _lastLetterAt).TotalMilliseconds > dit * PauseInDits;

                    if (realPause && SomebodyElse(_lastNote, _lastSpeed) && !_atLineStart)
                    {
                        TurnHasChanged();
                        EndWordHere();
                    }
                }

                _lastLetterAt = DateTime.UtcNow;
                if (ToneHz > 0) _lastNote = ToneHz;
                if (Wpm > 0) _lastSpeed = Wpm;

                if (_handedOverAt != DateTime.MinValue)
                {
                    bool differentNote = _noteAtHandover > 0 && ToneHz > 0
                                         && Math.Abs(ToneHz - _noteAtHandover) >= DifferentNoteHz;

                    bool differentSpeed = _speedAtHandover > 0 && Wpm > 0
                                          && Math.Abs(Wpm - _speedAtHandover)
                                             >= _speedAtHandover * DifferentSpeedFraction;

                    bool longEnoughGap = DateTime.UtcNow - _handedOverAt >= SilenceThatProvesOver;

                    if ((differentNote || differentSpeed || longEnoughGap) && !_atLineStart)
                        TurnHasChanged();
                    _handedOverAt = DateTime.MinValue;
                }

                if (_atLineStart) _rowStartedUtc = DateTime.UtcNow;
                _atLineStart = false;

                if (_word == null)
                {
                    _word = new Run(string.Empty);
                    _paragraph.Inlines.Add(_word);
                }
                _word.Text += c;
            }

            Trim();
            ScrollToEndInFrame(_box);
        }

        // Is this a different operator from the one who was sending a moment ago? The same two
        // tests as after a K - the note he nets on and the speed of his fist.
        bool SomebodyElse(double wasNote, double wasSpeed)
        {
            bool note = wasNote > 0 && ToneHz > 0 && Math.Abs(ToneHz - wasNote) >= DifferentNoteHz;
            bool speed = wasSpeed > 0 && Wpm > 0
                         && Math.Abs(Wpm - wasSpeed) >= wasSpeed * DifferentSpeedFraction;
            return note || speed;
        }

        // NO AMATEUR CALLSIGN BEGINS WITH TWO DIGITS. A prefix is letters, or a letter and a digit,
        // or a digit and a letter - 4Z5SL, 9A1A, 2E0ABC - but never digit-digit, because no such
        // prefix has ever been allocated.
        //
        // The program's own callsign test does not know that, and it is right not to: it exists to
        // tell a callsign from a LoTW username, where being generous costs nothing. Here it costs
        // something, because run-together words get offered for the log. "73 TU EE" arriving glued
        // as "73TUEE" reads as prefix 7, digit 3, suffix TUE-E - a perfectly good callsign shape.
        //
        // This is the extra question, asked only here, and it turns that whole family down without
        // touching what the rest of the program believes. The underlying fault is still the missing
        // spaces; this only stops them being offered as somebody's call.
        // AND NO PREFIX HAS THREE LETTERS BEFORE ITS FIRST DIGIT. Every prefix ever allocated is one
        // letter, two letters, a letter and a digit, or a digit and a letter - G3, LY2, 4Z5, 2E0 -
        // so the run of letters at the front of a callsign is never longer than two.
        //
        // This is the same fault as the two digits above wearing a different hat: run-together words
        // arriving with the space missed. "N H EEE 50" came off the air glued as "EEE50", which has
        // the shape of prefix EEE, digit 5, suffix 0 - and was offered for the log. Three letters
        // then a digit turns the whole family down.
        // A STROKE CALL IS TESTED PIECE BY PIECE. "BW/JA1APE" is a Japanese operator in Taiwan, and
        // reading it as one run makes "BW/JA" four letters before the digit - so the rule threw out
        // three thousand perfectly good calls in his own list until each side of the stroke was
        // asked separately. Only a piece that has a digit in it is a callsign; the others are the
        // country he is in or the /M and /P that say how, and they prove nothing either way.
        static bool CouldStartACallsign(string call)
        {
            string s = (call ?? string.Empty).TrimStart('<');
            if (s.Length < 2) return false;

            bool foundTheCallsign = false;

            foreach (string piece in s.Split('/'))
            {
                bool hasALetter = false, hasADigit = false;
                foreach (char c in piece)
                {
                    if (char.IsDigit(c)) hasADigit = true;
                    else if (char.IsLetter(c)) hasALetter = true;
                }

                // "BW", "M", "P" - where he is and how. "1", "70" - which call area. Neither is the
                // callsign, and neither says anything about whether this is one.
                if (!hasALetter || !hasADigit) continue;

                foundTheCallsign = true;
                if (!IsCallsignShaped(piece)) return false;
            }

            return foundTheCallsign;
        }

        static bool IsCallsignShaped(string piece)
        {
            if (piece.Length < 2) return false;

            // No prefix has ever been allocated as digit-digit.
            if (char.IsDigit(piece[0]) && char.IsDigit(piece[1])) return false;

            // And none has three letters in front of its first digit.
            int letters = 0;
            while (letters < piece.Length && !char.IsDigit(piece[letters])) letters++;
            return letters <= 2;
        }

        // Ends the line here and now, with nothing further to prove.
        void BreakLineNow()
        {
            if (_atLineStart) return;

            TellRowEnded();
            _paragraph.Inlines.Add(new LineBreak());
            _atLineStart = true;
            _over = new object();   // a callsign is said once per over
            _overWords.Clear();
            _handedOverAt = DateTime.MinValue;
        }

        // Closes the word being gathered without writing a space - used at the two edges of a
        // prosign, which has no spaces around it but is a word all the same.
        void EndWordHere()
        {
            if (_word == null || _word.Text.Length == 0) return;

            if (FinishWord())
            {
                _handedOverAt = DateTime.UtcNow;
                _noteAtHandover = ToneHz;
                _speedAtHandover = Wpm;
            }
        }

        // THE WORDS THAT MEAN "OVER TO YOU". Only when one of them stands ALONE as a word: K is a
        // letter as well as a signal, and KM72OR and TNX FER QSO OM both hold one without anybody
        // handing over. A CQ call ends in K too - that is an invitation to everybody rather than to
        // one station, but it is still the end of a turn, so it earns its new line just the same.
        // A PROSIGN NEEDS NO PROOF. These are not letters - <SK> is six elements run together, and
        // nobody sends one by accident or decodes one out of noise. When one arrives the turn is
        // over, and the line breaks there and then.
        static readonly string[] ProsignHandOver = { "<KN>", "<AR>", "<SK>", "<AS>" };

        // THESE DO need proof, because they are ordinary letters as well as signals. A bare K turns
        // up inside spaced-out sending and in a callsign read back letter by letter; BK is two
        // common letters. So they only note that a turn MIGHT have ended, and the line breaks later
        // if the next letter comes from a different man - see the note at the top of this file.
        static readonly string[] LetterHandOver = { "K", "BK" };

        // A word has ended: decide whether it is a callsign worth offering, and whether it hands the
        // frequency over. Returns true when the turn is finished.
        bool FinishWord()
        {
            var word = _word;
            _word = null;
            if (word == null || word.Text.Length == 0) return false;

            string call = word.Text.Trim();

            foreach (string over in ProsignHandOver)
                if (string.Equals(call, over, StringComparison.Ordinal)) { BreakLineNow(); return false; }

            foreach (string over in LetterHandOver)
                if (string.Equals(call, over, StringComparison.Ordinal)) { _overWords.Add(call); return true; }

            string report = CwReport.InOver(_overWords, call);
            _overWords.Add(call);
            if (report != null) { ColourAsReport(word, report); return false; }

            if (IsOwnCall(call)) { ColourAsOwnCall(word); return false; }

            string repeated = RepeatedCall(call);
            string inside;
            if (IsOfferableCall(call))
            {
                ColourAsCallsign(word, call);
                RememberCall(call, new[] { word });
                _seen.Saw(call, Clock());
            }
            else if (repeated != null) { ColourAsCallsign(word, repeated); _seen.Saw(repeated, Clock()); }
            else if ((inside = _seen.Inside(call, Clock())) != null) ColourAsCallsign(word, inside);
            else JoinPiecesEndingWith(word);

            return false;
        }

        // Shaped like a callsign, and not his own - never a stroke variant of it either, a man does
        // not log himself.
        //
        // AND ITS PREFIX IS A REAL COUNTRY'S (his rule, 2026-10-17): a word whose prefix belongs to no
        // DXCC entity in cty.dat is not painted at all - the same file the rest of the program resolves
        // countries by.
        internal static bool IsOfferableCall(string call)      // also Mix's test (CwMixText)
        {
            if (!CallsignIdentity.LooksLikeCallsign(call)) return false;
            if (!CouldStartACallsign(call)) return false;
            if (!HasRealPrefix(call)) return false;

            string mine = MyCall();
            return string.IsNullOrWhiteSpace(mine) || !CallsignIdentity.Same(call, mine);
        }

        // A CALL SENT TWICE (OR THREE TIMES) WITH NO GAP HEARD BETWEEN: "IT9ECYIT9ECY" (his screen,
        // 2026-10-17). Neither reader heard the word gap, so it arrived as one word - no callsign shape, and
        // not offered. A word that is the same callsign over again is that callsign.
        internal static string RepeatedCall(string word)
        {
            if (string.IsNullOrEmpty(word)) return null;
            for (int k = 2; k <= 3; k++)
            {
                if (word.Length % k != 0) continue;
                string part = word.Substring(0, word.Length / k);
                bool same = true;
                for (int i = 1; i < k && same; i++) same = string.CompareOrdinal(word, i * part.Length, part, 0, part.Length) == 0;
                if (same && IsOfferableCall(part)) return part;
            }
            return null;
        }

        readonly SeenCalls _seen = new SeenCalls();
        static double Clock() { return DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond; }

        static DXCCManager.EntityResolver _resolver;

        static bool HasRealPrefix(string call)
        {
            try
            {
                if (_resolver == null) _resolver = new DXCCManager.EntityResolver();
                return _resolver.GetDXCC(call).Entity != "-1";
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return true; }     // cannot tell: do not hide it
        }

        // His own callsign: orange, and nothing to click - see OwnCallPatch.
        static void ColourAsOwnCall(Run word)
        {
            word.Foreground = OwnCallInk;
            word.Background = OwnCallPatch;
            word.FontWeight = FontWeights.Bold;
        }

        static void ColourAsReport(Run word, string report)
        {
            word.Foreground = ReportInk;
            word.Background = ReportPatch;
            word.FontWeight = FontWeights.Bold;
            word.DataContext = report;
            word.Cursor = System.Windows.Input.Cursors.Hand;
            word.ToolTip = ReportTip(report);
        }

        void ColourAsCallsign(Run word, string call)
        {
            word.ClearValue(TextElement.FontSizeProperty);   // the usual size until QRZ.com confirms it
            word.Foreground = CallsignInk;
            word.Background = CallsignPatch;
            word.FontWeight = FontWeights.Bold;
            word.Tag = call;
            word.Cursor = System.Windows.Input.Cursors.Hand;
            word.ToolTip = "Double-click to put " + call + " in the DX Callsign box.\nRight-click to check it on QRZ.com.";

            if (QrzLookup.HasLogin) MarkIfRegistered(word, call);
        }

        // A CALLSIGN SENT WITH PAUSES IN IT - "HB9 D NP", then "HB 9 D NP", then "H B9 DNP".
        //
        // Every letter was heard right; what the decoder got wrong were the spaces. Many operators
        // pause inside their own call, and a pause a little longer than the gap between letters is
        // read as the gap between words. So the call never arrives as one word and is never offered,
        // while a man listening picks it up at once - because the same letters keep coming back.
        //
        // That is exactly the test used here, and nothing is guessed: the short pieces just printed
        // are joined, and if they make a callsign shape AND the same callsign has already been seen
        // nearby - whole, or joined from other pieces - every piece is coloured as that callsign, and
        // a double-click on any of them logs the whole call. The text on screen stays exactly as it
        // was heard; not one letter is added or changed. Seen only once, it is not offered: one
        // chance joining of words is too easy to make.
        const int MostPiecesJoined = 4;
        const int LongestJoinedCall = 10;
        const int RecentCallsKept = 30;

        // Words that are part of every exchange and never part of a callsign sent in pieces.
        // Without them "UR 5NN", sent in every QSO, joins into UR5NN - a perfectly good callsign shape.
        static readonly HashSet<string> NeverAPiece = new HashSet<string>(StringComparer.Ordinal)
        {
            "DE", "UR", "RST", "5NN", "599", "TU", "ES", "CQ", "BK", "73", "TNX", "FB", "HR", "OP",
            "NAME", "QTH", "GM", "GA", "GE", "PSE", "AGN", "QSL", "QRZ", "TEST"
        };

        readonly Dictionary<string, List<Run[]>> _recentCalls =
            new Dictionary<string, List<Run[]>>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<string> _recentCallOrder = new Queue<string>();

        void JoinPiecesEndingWith(Run last)
        {
            var pieces = new List<Run>();
            int length = 0;

            for (Inline at = last; at != null && pieces.Count < MostPiecesJoined; at = at.PreviousInline)
            {
                var run = at as Run;
                if (run == null) break;                      // a line break: the turn changed
                string text = run.Text.Trim();
                if (text.Length == 0) continue;              // the space between two words
                if (text.IndexOf('<') >= 0 || NeverAPiece.Contains(text)) break;
                if (ReportOf(run) != null) break;
                // What we sent is not something heard, and his own callsign is nobody's piece.
                if (ReferenceEquals(run.Foreground, SentInk) || ReferenceEquals(run.Background, OwnCallPatch)) break;
                // A word that is a callsign by itself stays one. A piece already coloured as part of
                // a JOINED call may yet belong to a longer one - see WhyTheLongerCallWins.
                if (run.Tag != null && string.Equals(run.Tag.ToString(), text, StringComparison.OrdinalIgnoreCase)) break;

                pieces.Insert(0, run);
                length += text.Length;
                if (length > LongestJoinedCall) break;
                if (pieces.Count < 2) continue;

                string joined = string.Concat(pieces.Select(p => p.Text.Trim()));
                if (IsOfferableCall(joined)) RememberCall(joined, pieces.ToArray());
            }
        }

        void RememberCall(string call, Run[] pieces)
        {
            List<Run[]> seen;
            if (!_recentCalls.TryGetValue(call, out seen))
            {
                seen = new List<Run[]>();
                _recentCalls[call] = seen;
                _recentCallOrder.Enqueue(call);
                while (_recentCallOrder.Count > RecentCallsKept)
                    _recentCalls.Remove(_recentCallOrder.Dequeue());
            }
            seen.Add(pieces);

            // Seen twice: now every copy sent in pieces is shown as the callsign it is, the earlier
            // ones included.
            if (seen.Count < 2) return;
            foreach (Run[] group in seen)
            {
                if (group.Length < 2) continue;
                foreach (Run piece in group)
                    if (piece.Tag == null || WhyTheLongerCallWins(piece.Tag.ToString(), call))
                        ColourAsCallsign(piece, call);
            }
        }

        // THE LONGER CALL WINS. Pieces arrive one at a time, so the front of a callsign can be proved
        // before its end has even been sent: "HB9 D NP" twice over holds "HB9 D" twice, and HB9D is a
        // perfectly good callsign shape. It was offered - measured on exactly that text - and the NP
        // left hanging. So a piece coloured as a joined call gives way to a longer joined call that
        // contains it. A call already the same is simply coloured again.
        static bool WhyTheLongerCallWins(string was, string now)
        {
            if (string.Equals(was, now, StringComparison.OrdinalIgnoreCase)) return true;
            return now.Length > was.Length && now.IndexOf(was, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Asks QRZ.com in the background and gives the word the cluster's look if it knows the callsign. The text
        // keeps coming while it asks; a word already trimmed off the top by then is simply not seen.
        // Stands for the line being printed: a callsign is said aloud once per over (VoiceAlerts.SayCallsign),
        // and an over is a line here. A new one at every line break.
        object _over = new object();

        async void MarkIfRegistered(Run word, string call)
        {
            try
            {
                object over = _over;   // the line the word stands in, before the wait: QRZ may answer a line later
                string band = CallsignLook.BandNow();
                VoiceAlerts.PrepareCallsign(call);   // the sound is made while QRZ.com is being asked
                QrzResult result = await QrzLookup.CheckAsync(call);
                if (result.Answer != QrzAnswer.Registered) return;
                // Shown as a longer callsign by now (WhyTheLongerCallWins): that one is asked by itself.
                if (word.Tag == null || word.Tag.ToString() != call) return;

                _marks.Confirm(new[] { word }, new[] { false }, call, band);
                word.ToolTip = ConfirmedTip(call, LotwUserService.IsLotwUser(call));
                // Aloud too, if he ticked the box in Options - from the text he is looking at only.
                if (_box.IsVisible) VoiceAlerts.SayCallsign(call, over);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Anything the operator double-clicks that was marked as a callsign goes to the log. A
        // double-click rather than a single one: the text is there to be read, and a stray click
        // while reading must not quietly change what is about to be logged.
        void OnDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            try
            {
                var position = _box.GetPositionFromPoint(e.GetPosition(_box), false);
                if (position == null) return;

                var run = position.Parent as Run;
                string report = ReportOf(run);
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

        // A RIGHT-CLICK ON A CALLSIGN SHOWS WHETHER QRZ.COM KNOWS IT. The blue patch only says
        // "shaped like a callsign"; a QRZ record is a quick hint that the decoder read it right -
        // 4Z5SR with no record is probably 4Z5SL misheard. No menu in between: the right-click IS the
        // question. Anywhere else the box keeps its usual menu.
        void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
        {
            try
            {
                var position = _box.GetPositionFromPoint(System.Windows.Input.Mouse.GetPosition(_box), false);
                var run = position == null ? null : position.Parent as Run;
                if (run == null || run.Tag == null) return;

                string call = run.Tag.ToString().Trim().ToUpperInvariant();
                if (call.Length == 0) return;

                e.Handled = true;
                QrzCallsignWindow.Open(call, Window.GetWindow(_box), false, CallsignMarks.WhyOf(run), CallsignMarks.OnScreen(_box, run));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The callsign of a word QRZ.com has confirmed (it has the cluster's look), or null for any other word.
        internal static string ConfirmedCallsignOf(Run run)
        {
            if (CallsignMarks.LookOf(run) == null) return null;
            string call = run.Tag.ToString().Trim().ToUpperInvariant();
            return call.Length == 0 ? null : call;
        }

        // The document is trimmed from the front, so the newest text is always kept and a window
        // left open all evening never becomes the reason the program is slow.
        void Trim()
        {
            if (_paragraph.Inlines.Count <= MostBlocks) return;

            var gone = new System.Collections.Generic.List<string>();

            for (int i = 0; i < BlocksTrimmedAtOnce && _paragraph.Inlines.Count > 0; i++)
            {
                var first = _paragraph.Inlines.FirstInline;
                if (first == null || ReferenceEquals(first, _word)) break;
                if (first.Tag != null) gone.Add(first.Tag.ToString());
                _paragraph.Inlines.Remove(first);
            }

            // Its QRZ answer goes with it - unless the same callsign is still further down the text,
            // as it usually is for the station being worked, which sends it over after over.
            foreach (string call in gone)
            {
                bool stillThere = false;
                foreach (Inline left in _paragraph.Inlines)
                    if (left.Tag != null && string.Equals(left.Tag.ToString(), call, StringComparison.OrdinalIgnoreCase))
                    { stillThere = true; break; }

                if (!stillThere) QrzLookup.Forget(call);
            }
        }
    }

    // CALLSIGNS HEARD IN THE LAST MINUTE AND A HALF, to find one inside a word the readers ran together.
    //
    // "IT9ECIT9ECY" (his screen, 2026-10-17): the call sent twice with no gap heard, and one copy misread, so
    // the word is neither a callsign nor one callsign twice. A listener still knows it at once - he heard
    // IT9ECY a moment ago. So does this: a word holding a callsign heard as a word of its own in the last
    // KeepSeconds is shown as that callsign (the longest, if several). Only calls of Shortest letters or
    // more, and only in a word at most three times as long, so a short call is not found in any run of
    // letters that happens to hold it.
    internal sealed class SeenCalls
    {
        const double KeepSeconds = 90;
        const int Shortest = 4;
        readonly List<KeyValuePair<string, double>> _calls = new List<KeyValuePair<string, double>>();

        public void Clear() { _calls.Clear(); }

        public void Saw(string call, double t)
        {
            if (string.IsNullOrEmpty(call) || double.IsNaN(t)) return;
            _calls.RemoveAll(c => c.Key == call);
            _calls.Add(new KeyValuePair<string, double>(call, t));
            if (_calls.Count > 100) _calls.RemoveAt(0);
        }

        /// <summary>Was this very callsign heard as a word of its own before - an earlier word, not this one
        /// judged a second time (a callsign takes more than a second to send)?</summary>
        public bool SawBefore(string call, double t)
        {
            if (string.IsNullOrEmpty(call) || double.IsNaN(t)) return false;
            foreach (var c in _calls)
                if (c.Key == call && t - c.Value <= KeepSeconds && c.Value < t - 1) return true;
            return false;
        }

        public string Inside(string word, double t)
        {
            if (string.IsNullOrEmpty(word) || double.IsNaN(t)) return null;
            string best = null;
            foreach (var c in _calls)
            {
                string call = c.Key;
                if (t - c.Value > KeepSeconds || c.Value > t + 1) continue;
                if (call.Length < Shortest || call.Length >= word.Length || word.Length > 3 * call.Length) continue;
                if (CwDecodedText.IsPieceOfOwnCall(call)) continue;
                if (word.IndexOf(call, StringComparison.Ordinal) < 0) continue;
                if (best == null || call.Length > best.Length) best = call;
            }
            return best;
        }
    }

    // A SMALL CARD SAYING WHETHER QRZ.COM KNOWS A CALLSIGN - opened by right-clicking a blue callsign
    // in the decoded text.
    //
    // Not the QRZ web page: that is a full browser window over the logging screen, when all the
    // operator wants to know is "is this a real station?". The photo, name, town and country answer
    // that at a glance, and the card is gone with Esc.
    //
    // It uses the same QRZ login as the DX Callsign lookup (Options), through the XML service, so no
    // browser is involved. Without a login there is no way to ask, and the web page opens instead.
    //
    // It lives in this file rather than its own only because the project file could not be edited
    // while Visual Studio had it open; it can move to QrzCallsignWindow.cs at any time.
    public class QrzCallsignWindow : Window
    {
        static readonly Brush HeaderPatch = Frozen(Color.FromRgb(0x00, 0x77, 0xCC));
        static readonly Brush NotFoundInk = Frozen(Color.FromRgb(0xC6, 0x28, 0x28));
        static readonly Brush LabelInk = Frozen(Color.FromRgb(0x6B, 0x75, 0x80));
        static readonly Brush ValueInk = Frozen(Color.FromRgb(0x1E, 0x2A, 0x34));
        static readonly Brush PhotoFrame = Frozen(Color.FromRgb(0xD5, 0xDB, 0xE1));
        static readonly Brush WhyPatch = Frozen(Color.FromRgb(0xEE, 0xF2, 0xF6));

        static Brush Frozen(Color colour)
        {
            var brush = new SolidColorBrush(colour);
            brush.Freeze();
            return brush;
        }

        // One card at a time. Right-clicking another callsign while it is open shows that one in the
        // same card, instead of stacking a pile of them over the decoder.
        static QrzCallsignWindow _open;

        readonly TextBlock _callText, _status, _why;
        readonly Border _whyFrame;
        ImageSource _flagPicture;   // the flag of the callsign's entity (FindEntity), or null
        Button _fullPage;
        readonly Image _photo;
        readonly Border _photoFrame;
        readonly StackPanel _details;
        string _call;
        string _entity;   // the entity the callsign belongs to (FindEntity), or null
        bool _byHover;    // opened because the mouse came onto a callsign: closes when it leaves
        readonly bool _compact;   // the small card of the cluster (his request, 2026-12-16): see the constructor
        Image _headerFlag;        // small card: the flag beside the callsign (his request, 2026-12-16)
        int _revision;

        // byHover: the mouse rested on a confirmed callsign - nobody clicked. The card then opens
        // WITHOUT taking the keyboard (he may be typing a callsign), never opens a web page, and is
        // left alone when it already shows this callsign.
        //
        // why: the reason for the callsign's colours, frames and star in the decoded text, a line each (his
        // request, 2026-12-14). Null: there is none, or QRZ.com has not confirmed it yet.
        // word: where the callsign stands on the screen, in screen pixels: the card never covers it (Place).
        // compact: the small card, for the cluster list. paper: the card's colour, null = white (the small card of a
        // LoTW user is LoTW yellow, like the callsign - his request, 2026-12-16).
        public static void Open(string call, Window owner, bool byHover = false, string why = null, Rect word = default(Rect),
                                bool compact = false, Brush paper = null, Brush whyColour = null)
        {
            if (!QrzLookup.HasLogin)
            {
                if (!byHover) OpenWebPage(call);
                return;
            }

            // The other size is open (the decoder's card while the mouse comes onto the cluster): this one replaces it.
            if (_open != null && _open._compact != compact) _open.Close();

            if (_open == null)
            {
                _open = new QrzCallsignWindow(compact);
                if (owner != null && owner.IsVisible)
                {
                    _open.Owner = owner;
                    _open.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                }
                else _open.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                // Where he last left the card, until Place puts it next to the callsign.
                _open.RestoreHome(owner);
                _open.ShowActivated = !byHover;
                _open._byHover = byHover;
                // Closing, not Closed: the mouse "leaves" the card while it goes, and a window that is being closed
                // may not be closed again.
                _open.Closing += (s, a) => _open = null;
                _open._word = word;
                _open.Background = paper ?? Brushes.White;
                _open.ShowWhy(why, whyColour);
                _open.Lookup(call);
                _open.Place();
                _open.Show();
            }
            else
            {
                if (!byHover) _open._byHover = false;   // asked for by a click: it stays
                // The same callsign again, maybe another copy of it on another row: the card is not filled in again,
                // but it moves next to this one, so it cannot be left lying over it.
                if (byHover && string.Equals(_open._call, call, StringComparison.OrdinalIgnoreCase))
                {
                    if (word.Width > 0) { _open._word = word; _open.Place(); }
                    return;
                }
                _open._word = word;
                _open.Background = paper ?? Brushes.White;
                _open.ShowWhy(why, whyColour);
                _open.Lookup(call);
                _open.Place();
                if (!byHover) _open.Activate();
            }
        }

        // THE CARD OPENS NEXT TO THE CALLSIGN IT IS ABOUT, never over it (NextTo; his request, 2026-12-14). It first
        // opened where he had last dragged it, and that was sometimes far away. That place (its home) is used now
        // only when it is not known where the callsign stands.
        // (Not WindowBounds.Attach: that saves wherever the card happened to stand when it closed.)
        const string HomeKey = "QrzCallsignCard";
        Rect _home = Rect.Empty;    // in WPF units; empty until it is known
        Rect _word;                 // in screen pixels; no size = not known
        double _scaleX = 1, _scaleY = 1;

        void RestoreHome(Window owner)
        {
            ReadScale(owner);
            Rect saved;
            if (WindowBounds.TryGetSaved(HomeKey, out saved))
            {
                _home = saved;
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = saved.Left;
                Top = saved.Top;
            }
            Loaded += (s, a) =>
            {
                ReadScale(this);
                if (_home.IsEmpty) _home = new Rect(Left, Top, ActualWidth, ActualHeight);
                Place();
                WindowBounds.KeepOnScreen(this);
            };
            SizeChanged += (s, a) => { if (IsLoaded) Place(); };    // the record came, and the card is taller
            // Let go after a drag: this is its home from now on, and it stays there until the next callsign.
            SourceInitialized += (s, a) =>
            {
                var source = PresentationSource.FromVisual(this) as System.Windows.Interop.HwndSource;
                if (source != null) source.AddHook(OnMessage);
            };
        }

        void ReadScale(Window window)
        {
            var source = window == null ? null : PresentationSource.FromVisual(window);
            if (source == null || source.CompositionTarget == null) return;
            _scaleX = source.CompositionTarget.TransformToDevice.M11;
            _scaleY = source.CompositionTarget.TransformToDevice.M22;
        }

        IntPtr OnMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int ExitSizeMove = 0x0232;    // WM_EXITSIZEMOVE
            if (message == ExitSizeMove)
            {
                _home = new Rect(Left, Top, ActualWidth, ActualHeight);
                _word = default(Rect);
                WindowBounds.SaveRect(HomeKey, _home);
            }
            return IntPtr.Zero;
        }

        void Place()
        {
            try
            {
                if (_home.IsEmpty) return;
                double height = ActualHeight > 0 ? ActualHeight : _home.Height;
                // The small card is as wide as its text (SizeToContent): its Width is not set, so the measured one.
                double width = ActualWidth > 0 ? ActualWidth : double.IsNaN(Width) ? MaxWidth : Width;
                var card = new Rect(_home.Left, _home.Top, width, height);
                Point at = card.TopLeft;
                if (_word.Width > 0)
                {
                    // The screen the callsign is on (he has two), never the primary one by default.
                    var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(
                        (int)(_word.Left + _word.Width / 2), (int)(_word.Top + _word.Height / 2))).WorkingArea;
                    at = NextTo(card.Size, InUnits(_word), InUnits(new Rect(area.Left, area.Top, area.Width, area.Height)));
                }
                if (Math.Abs(Left - at.X) > 0.5) Left = at.X;
                if (Math.Abs(Top - at.Y) > 0.5) Top = at.Y;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        Rect InUnits(Rect pixels)
        {
            return new Rect(pixels.Left / _scaleX, pixels.Top / _scaleY, pixels.Width / _scaleX, pixels.Height / _scaleY);
        }

        // The free space between the callsign and the card, in WPF units (about 4 mm).
        const double Gap = 15;

        // Where the card goes: slightly to the right of the callsign and slightly below it, always next to it
        // (his request, 2026-12-14). No room on the right: it moves left, still below. No room below: above it.
        // Neither: beside it. It never covers the callsign.
        internal static Point NextTo(Size card, Rect word, Rect screen)
        {
            double left = Math.Max(screen.Left, Math.Min(word.Right + Gap, screen.Right - card.Width));
            double below = word.Bottom + Gap, above = word.Top - Gap - card.Height;
            if (below + card.Height <= screen.Bottom) return new Point(left, below);
            if (above >= screen.Top) return new Point(left, above);

            double top = Math.Max(screen.Top, screen.Bottom - card.Height);
            bool fitsRight = word.Right + Gap + card.Width <= screen.Right;
            return new Point(fitsRight ? word.Right + Gap : Math.Max(screen.Left, word.Left - Gap - card.Width), top);
        }

        // AN EXAMPLE CARD, for the Setup Wizard's step about it (his request, 2026-12-14): an invented station,
        // nothing asked of QRZ.com. Its own window, so a callsign pointed at meanwhile does not change it, and it
        // stands clear of the decoder window: the wizard's bubble is in there.
        static QrzCallsignWindow _sample;

        internal static void ShowSample(Window owner)
        {
            CloseSample();
            var card = new QrzCallsignWindow { ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
            _sample = card;
            card.Closing += (s, a) => { if (_sample == card) _sample = null; };
            card.Owner = owner;
            card.ReadScale(owner);
            card._call = "DL7HOLY";
            card.Title = "QRZ.com - example";
            card._callText.Text = "DL7HOLY";
            card._fullPage.Visibility = Visibility.Collapsed;   // there is no such page
            card.FindEntity("DL7HOLY");
            card.ShowWhy("Germany is not confirmed in CW," + Environment.NewLine + "needed for DXCC CW." + Environment.NewLine + "Uses LoTW.");
            card.ShowRecord(new XElement("Callsign", new XElement("call", "DL7HOLY"), new XElement("fname", "Hans"),
                new XElement("name", "Example"), new XElement("addr2", "Berlin"), new XElement("country", "Germany"), new XElement("grid", "JO62QM")));

            Rect pixels = new Rect(owner.PointToScreen(new Point(0, 0)), owner.PointToScreen(new Point(owner.ActualWidth, owner.ActualHeight)));
            var area = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(
                (int)(pixels.Left + pixels.Width / 2), (int)(pixels.Top + pixels.Height / 2))).WorkingArea;
            Rect decoder = card.InUnits(pixels), screen = card.InUnits(new Rect(area.Left, area.Top, area.Width, area.Height));
            Action<double> place = height =>
            {
                Point at = ClearOfWindow(new Size(card.Width, height), decoder, screen);
                card.Left = at.X;
                card.Top = at.Y;
            };
            place(480);
            card.Loaded += (s, a) => place(card.ActualHeight);
            card.Show();
        }

        internal static void CloseSample()
        {
            if (_sample != null) _sample.Close();
        }

        // Below the window, else above it, else on its right, else on its left; with no room anywhere, at the
        // screen's left bottom corner: the bubble is at the window's right.
        internal static Point ClearOfWindow(Size card, Rect window, Rect screen)
        {
            double left = Math.Max(screen.Left, Math.Min(window.Left, screen.Right - card.Width));
            double top = Math.Max(screen.Top, Math.Min(window.Top, screen.Bottom - card.Height));
            if (window.Bottom + card.Height <= screen.Bottom) return new Point(left, window.Bottom);
            if (window.Top - card.Height >= screen.Top) return new Point(left, window.Top - card.Height);
            if (window.Right + card.Width <= screen.Right) return new Point(window.Right, top);
            if (window.Left - card.Width >= screen.Left) return new Point(window.Left - card.Width, top);
            return new Point(screen.Left, Math.Max(screen.Top, screen.Bottom - card.Height));
        }

        // HE TOOK THE CALLSIGN with a double-click: the card has done its work and goes at once (his request,
        // 2026-12-14), however it was opened. It does not come back while the mouse stays on that callsign -
        // CwCallsignHover opens it once per visit.
        public static void CloseNow()
        {
            if (_open != null) _open.Close();
        }

        // THE MOUSE LEFT THE CALLSIGN: a card the mouse opened goes away again (his request,
        // 2026-12-11), AT ONCE: it waited 0.1 second, and he had that taken out (2026-12-14). A card opened by a
        // right-click stays until he closes it.
        //
        // Not while the mouse is on the card itself. The card may lie over the callsign it was opened
        // from; the mouse is then "off the text" the moment the card appears, and closing it would
        // open it again, and so on for ever.
        public static void CloseIfOpenedByMouse()
        {
            QrzCallsignWindow card = _open;
            if (card != null && card._byHover && !card.MouseIsOnCard()) card.Close();
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct ScreenPoint { public int X, Y; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct ScreenRect { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetCursorPos(out ScreenPoint point);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr window, out ScreenRect rect);

        // The whole window, title bar included - he may be on his way to drag it. Both numbers come
        // from Windows in screen pixels, so no scaling is involved.
        bool MouseIsOnCard()
        {
            try
            {
                IntPtr handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                ScreenPoint at;
                ScreenRect card;
                if (handle == IntPtr.Zero || !GetCursorPos(out at) || !GetWindowRect(handle, out card)) return false;
                return at.X >= card.Left && at.X < card.Right && at.Y >= card.Top && at.Y < card.Bottom;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        static void OpenWebPage(string call)
        {
            try { System.Diagnostics.Process.Start("https://www.qrz.com/db/" + call); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE SMALL CARD (compact; his request, 2026-12-16, for the cluster list): no title bar and no buttons - it
        // opens and goes with the mouse, and a click on the callsign still opens the QRZ.com page - a smaller
        // callsign, every fact on one line with its name in front, the photo small on the right. Nothing is
        // smaller than 16.
        QrzCallsignWindow(bool compact = false)
        {
            _compact = compact;
            Title = "QRZ.com";
            // The small card is only as wide as what it says (his word, 2026-12-16: "too wide"), never wider than
            // 340; a long name wraps there.
            if (compact)
            {
                MaxWidth = 340;
                SizeToContent = SizeToContent.WidthAndHeight;
            }
            else
            {
                Width = 460;
                SizeToContent = SizeToContent.Height;
            }
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Background = Brushes.White;
            FontSize = 16;
            if (compact)
            {
                WindowStyle = WindowStyle.None;
                BorderBrush = HeaderPatch;
                BorderThickness = new Thickness(1);
            }

            _callText = new TextBlock
            {
                FontSize = compact ? 20 : 28,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                FontFamily = new FontFamily("Consolas")
            };
            var header = new Border
            {
                Background = HeaderPatch,
                Padding = compact ? new Thickness(10, 3, 10, 3) : new Thickness(16, 10, 16, 10),
                Child = _callText
            };
            if (compact)
            {
                // The flag pictures are 20 x 13: at one and a half times, with a thin white edge on the blue.
                _headerFlag = new Image { Width = 30, Height = 20, Stretch = Stretch.Fill };
                RenderOptions.SetBitmapScalingMode(_headerFlag, BitmapScalingMode.HighQuality);
                var flagFrame = new Border
                {
                    BorderBrush = Brushes.White,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = _headerFlag
                };
                flagFrame.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding("Source")
                {
                    Source = _headerFlag,
                    Converter = new FuncConverter(v => v == null ? Visibility.Collapsed : Visibility.Visible)
                });
                header.Child = null;   // the callsign moves into the line with the flag
                // THE FLAG IN THE MIDDLE OF THE CARD (his request, 2026-12-16), the callsign on the left. Two equal
                // columns on either side of the flag keep it in the middle, and the callsign never runs under it.
                var line = new Grid();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                _callText.VerticalAlignment = VerticalAlignment.Center;
                _callText.TextTrimming = TextTrimming.CharacterEllipsis;
                flagFrame.Margin = new Thickness(8, 0, 8, 0);
                Grid.SetColumn(flagFrame, 1);
                line.Children.Add(_callText);
                line.Children.Add(flagFrame);
                header.Child = line;
            }

            _status = new TextBlock
            {
                FontSize = compact ? 16 : 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = compact ? new Thickness(10, 6, 10, 2) : new Thickness(16, 12, 16, 4)
            };

            _why = new TextBlock { FontSize = 16, Foreground = ValueInk, TextWrapping = TextWrapping.Wrap };
            _whyFrame = new Border
            {
                Background = WhyPatch,
                Padding = compact ? new Thickness(8, 3, 8, 3) : new Thickness(10, 6, 10, 6),
                Margin = compact ? new Thickness(10, 6, 10, 0) : new Thickness(16, 12, 16, 2),
                Child = _why,
                Visibility = Visibility.Collapsed
            };

            _photo = new Image { Stretch = Stretch.Uniform, MaxWidth = compact ? 72 : 130, MaxHeight = compact ? 90 : 160 };
            _photoFrame = new Border
            {
                BorderBrush = PhotoFrame,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(compact ? 2 : 3),
                Margin = compact ? new Thickness(8, 0, 0, 0) : new Thickness(0, 0, 14, 0),
                VerticalAlignment = VerticalAlignment.Top,
                Child = _photo,
                Visibility = Visibility.Collapsed
            };

            _details = new StackPanel();

            var body = new DockPanel { Margin = compact ? new Thickness(10, 6, 10, 8) : new Thickness(16, 8, 16, 8) };
            DockPanel.SetDock(_photoFrame, compact ? Dock.Right : Dock.Left);
            body.Children.Add(_photoFrame);
            body.Children.Add(_details);

            var fullPage = new Button
            {
                Content = "Full QRZ.com page",
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(0, 0, 8, 0)
            };
            fullPage.Click += (s, a) => OpenWebPage(_call);
            _fullPage = fullPage;

            var close = new Button { Content = "Close", Padding = new Thickness(18, 4, 18, 4), IsCancel = true };
            close.Click += (s, a) => Close();

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(16, 8, 16, 14)
            };
            buttons.Children.Add(fullPage);
            buttons.Children.Add(close);

            var page = new StackPanel();
            page.Children.Add(header);
            page.Children.Add(_status);
            page.Children.Add(_whyFrame);
            page.Children.Add(body);
            if (!compact) page.Children.Add(buttons);
            Content = page;
            if (compact) PreviewKeyDown += (s, a) => { if (a.Key == System.Windows.Input.Key.Escape) Close(); };

            // The mouse went from the callsign onto the card and now leaves it: gone, as if it had
            // left the callsign. (Onto the title bar is still on the card.)
            MouseLeave += (s, a) => CloseIfOpenedByMouse();
        }

        // colour: the colour of the spot's mark, so the reason is seen at a glance (his request, 2026-12-16: the grey
        // box "can not be caught fast by the eye"). A mark that is a FRAME round the callsign in the list (purple
        // Alerts, green certificate, yellow DXpedition) is the same kind of frame round the reason (his word,
        // 2026-12-16: "the same kind of green frame"); a mark that is the callsign's colour (red new entity, amber
        // not confirmed) colours the reason's letters. Bold either way. Null: the quiet grey box.
        void ShowWhy(string why, Brush colour = null)
        {
            _why.Text = why ?? string.Empty;
            _whyFrame.Visibility = string.IsNullOrEmpty(why) ? Visibility.Collapsed : Visibility.Visible;
            bool frame = ReferenceEquals(colour, CallsignLook.AlertFrame) || ReferenceEquals(colour, CallsignLook.CertificateFrame)
                         || ReferenceEquals(colour, CallsignLook.DxpeditionFrame);
            _whyFrame.Background = frame ? Brushes.White : WhyPatch;
            _whyFrame.BorderBrush = frame ? colour : null;
            _whyFrame.BorderThickness = new Thickness(frame ? 2 * CallsignLook.FrameWidth : 0);
            _whyFrame.CornerRadius = new CornerRadius(frame ? CallsignLook.FrameCorner : 0);
            _why.Foreground = colour == null || frame ? ValueInk : colour;
            _why.FontWeight = colour == null ? FontWeights.Normal : FontWeights.SemiBold;
        }

        async void Lookup(string call)
        {
            int revision = ++_revision;
            _call = call;
            Title = "QRZ.com - " + call;
            _callText.Text = call;
            _status.Visibility = Visibility.Visible;
            _status.Text = "Looking up on QRZ.com...";
            _status.Foreground = LabelInk;
            _details.Children.Clear();
            _photo.Source = null;
            _photoFrame.Visibility = Visibility.Collapsed;
            _fullPage.Visibility = Visibility.Visible;
            FindEntity(call);
            if (_headerFlag != null) _headerFlag.Source = _flagPicture;

            try
            {
                QrzResult result = await QrzLookup.CheckAsync(call);
                if (revision != _revision) return;

                if (result.Answer == QrzAnswer.CouldNotAsk)
                {
                    _status.Text = "QRZ.com could not be reached.";
                    _status.Foreground = LabelInk;
                    return;
                }

                if (result.Answer == QrzAnswer.NotRegistered)
                {
                    _status.Text = "Not a QRZ.COM registered callsign";
                    _status.Foreground = NotFoundInk;
                    _fullPage.Visibility = Visibility.Collapsed;
                    return;
                }

                ShowRecord(result.Record);
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                if (revision != _revision) return;
                _status.Text = "QRZ.com could not be reached.";
                _status.Foreground = LabelInk;
            }
        }

        void ShowRecord(XElement record)
        {
            XNamespace ns = record.Name.Namespace;
            Func<string, string> field = tag => ((string)record.Element(ns + tag) ?? string.Empty).Trim();

            string found = field("call").ToUpperInvariant();
            if (found.Length > 0 && !string.Equals(found, _call, StringComparison.OrdinalIgnoreCase))
                _callText.Text = _call + "  (" + found + ")";

            // Nothing said about being registered (his word, 2026-12-14): the callsign has its look in the text
            // because QRZ.com knows it, and the name and photo show it.
            _status.Visibility = Visibility.Collapsed;

            string name = (field("fname") + " " + field("name")).Trim();
            string nickname = field("nickname");
            if (nickname.Length > 0 && name.IndexOf(nickname, StringComparison.OrdinalIgnoreCase) < 0)
                name += " \"" + nickname + "\"";

            AddRow("Name", name);
            if (_compact)
            {
                string town = field("addr2"), state = field("state");
                AddRow("Town", town.Length > 0 && state.Length > 0 ? town + ", " + state : town + state);
            }
            else
            {
                AddRow("Town", field("addr2"));
                AddRow("State", field("state"));
            }
            // QRZ's "country" is the postal address and is often empty (SM1IUX: a town, no country).
            // Then QRZ's own entity name ("land"), and last the entity the callsign itself belongs to -
            // the one the flag was taken from - so the card always names the country.
            string country = field("country");
            if (country.Length == 0) country = field("land");
            if (country.Length == 0) country = _entity ?? string.Empty;
            AddRow("Country", country, _compact ? null : _flagPicture);
            if (_compact) AddRow("Zones", ZonesText(field("cqzone"), field("ituzone")));
            string azimuth = AzimuthText(HomeGrid(), field("grid"), _call, found);
            if (_compact)
            {
                string grid = field("grid").ToUpperInvariant();
                AddRow("Grid", grid.Length > 0 && azimuth != null ? grid + "   Azimuth " + azimuth
                             : azimuth != null ? "Azimuth " + azimuth : grid);
            }
            else
            {
                AddRow("Grid", field("grid").ToUpperInvariant());
                AddRow("Azimuth", azimuth);
            }

            string image = field("image");
            if (image.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var bitmap = new System.Windows.Media.Imaging.BitmapImage();
                    bitmap.BeginInit();
                    bitmap.UriSource = new Uri(image);
                    bitmap.DecodePixelWidth = _compact ? 144 : 260;
                    bitmap.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bitmap.EndInit();
                    bitmap.DownloadFailed += (s, a) => _photoFrame.Visibility = Visibility.Collapsed;
                    _photo.Source = bitmap;
                    _photoFrame.Visibility = Visibility.Visible;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // CQ AND ITU ZONE on the small card (his request, 2026-12-16): the ones on the station's QRZ page, which
        // know where it lives; if QRZ gives none, the ones of its callsign's entity, as the log would take them.
        string ZonesText(string qrzCq, string qrzItu)
        {
            int cq, itu;
            if (!int.TryParse(qrzCq, out cq)) cq = 0;
            if (!int.TryParse(qrzItu, out itu)) itu = 0;
            if (cq <= 0 || itu <= 0)
            {
                try
                {
                    DXCCManager.DXCC entity = DXCCManager.CountryLookup.Shared.Resolve(_call);
                    if (entity != null)
                    {
                        if (cq <= 0) cq = entity.CqZone;
                        if (itu <= 0) itu = entity.ItuZone;
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            string text = (cq > 0 ? "CQ " + cq : "") + (cq > 0 && itu > 0 ? "   " : "") + (itu > 0 ? "ITU " + itu : "");
            return text.Length == 0 ? null : text;
        }

        // My Locator, as the main window shows it. Set by the main window.
        internal static Func<string> HomeGrid = () => string.Empty;

        // WHERE TO TURN THE ANTENNA (his request, 2026-12-14): from My Locator to the station's grid on QRZ.com,
        // the main window's own calculation (SetAzimuth). With no usable grid, to the middle of its entity, and
        // then it says "About". So too for a station abroad: the record found for 3B8/DL1ABC is DL1ABC's, and its
        // grid is at home in Germany. Null when My Locator is not filled in.
        internal static string AzimuthText(string home, string grid, string call, string found)
        {
            try
            {
                home = (home ?? string.Empty).Trim();
                grid = (grid ?? string.Empty).Trim();
                if (!IsPlace(home)) return null;

                DXCCManager.DXCC entity = DXCCManager.CountryLookup.Shared.Resolve(call);
                bool abroad = false;
                if (!string.IsNullOrEmpty(found) && !string.Equals(found, call, StringComparison.OrdinalIgnoreCase))
                {
                    DXCCManager.DXCC homeEntity = DXCCManager.CountryLookup.Shared.Resolve(found);
                    abroad = entity != null && homeEntity != null && entity.Name != homeEntity.Name;
                }

                bool about = abroad || !IsPlace(grid);
                string to = about ? (entity == null ? null : entity.Locator) : grid;
                if (!IsPlace(to) || string.Equals(to, home, StringComparison.OrdinalIgnoreCase)) return null;
                int degrees = (int)Math.Round(HolyParser.MaidenheadLocator.Azimuth(home, to)) % 360;
                return (about ? "About " : string.Empty) + degrees + "\u00B0";
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // AA00 is what programs write for "no locator": never a real place.
        static bool IsPlace(string grid)
        {
            return !string.IsNullOrWhiteSpace(grid) && grid.Trim().Length >= 4
                && !grid.Trim().StartsWith("AA00", StringComparison.OrdinalIgnoreCase)
                && HolyParser.MaidenheadLocator.IsValidLocator(grid.Trim());
        }

        // The entity the callsign itself belongs to, and its flag - the same answer the cluster gives
        // for this callsign. Not taken from the address QRZ holds.
        void FindEntity(string call)
        {
            _entity = null;
            _flagPicture = null;
            try
            {
                string country, flagPath;
                MainWindow.ResolveCallsignCountry(call, out country, out flagPath);
                _entity = string.IsNullOrWhiteSpace(country) ? null : country;
                if (!string.IsNullOrEmpty(flagPath))
                    _flagPicture = new System.Windows.Media.Imaging.BitmapImage(new Uri(flagPath));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // flag: drawn to the right of the value (the Country row - his request, 2026-12-11).
        void AddRow(string label, string value, ImageSource flag = null)
        {
            if (string.IsNullOrWhiteSpace(value)) return;

            // Compact: the name in front of the fact, on one line.
            Panel row = _compact ? (Panel)new DockPanel { Margin = new Thickness(0, 0, 0, 2) }
                                 : new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            var name = new TextBlock { Text = label, Foreground = LabelInk, FontSize = 16 };
            if (_compact)
            {
                name.Width = 64;
                DockPanel.SetDock(name, Dock.Left);
            }
            row.Children.Add(name);
            var text = new TextBlock
            {
                Text = value,
                Foreground = ValueInk,
                FontSize = _compact ? 16 : 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (flag == null)
                row.Children.Add(text);
            else
            {
                // The flag pictures are 20 x 13: shown at exactly twice that, so they stay sharp. A
                // thin grey edge keeps a white flag off the white card.
                var picture = _compact ? new Image { Width = 30, Height = 20, Stretch = Stretch.Fill, Source = flag }
                                       : new Image { Width = 40, Height = 26, Stretch = Stretch.Fill, Source = flag };
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                var frame = new Border
                {
                    BorderBrush = PhotoFrame,
                    BorderThickness = new Thickness(1),
                    Margin = new Thickness(_compact ? 8 : 12, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = picture
                };
                var line = new DockPanel { LastChildFill = false };
                // The flag is docked first so a long, wrapping country name cannot push it out.
                DockPanel.SetDock(frame, Dock.Right);
                line.HorizontalAlignment = HorizontalAlignment.Left;
                line.Children.Add(frame);
                line.Children.Add(text);
                row.Children.Add(line);
            }
            _details.Children.Add(row);
        }
    }

    // THE MOUSE COMES ONTO A CONFIRMED CALLSIGN: its QRZ card opens by itself, and closes again when the
    // mouse leaves the callsign (his requests, 2026-12-11).
    //
    // The word under the mouse is found the way the double-click and the right-click find it - by
    // asking the box what stands at that point. The first try hooked the word's own tooltip question
    // (ToolTipOpening) and nothing happened: in this box the words never get the mouse, the box
    // does, so they are never asked. (Their tooltips have never shown either.)
    //
    // AT ONCE, with no wait. A half-second "rest" was tried first and he found it slow. The answer
    // is already here (the word is confirmed because QRZ was asked), and there is one card that changes
    // what it shows, so passing over several callsigns costs nothing.
    //
    // The callsign is remembered, not the word: the decoder rewrites its words while it prints, and
    // the confirmed word under the mouse may be a new one saying the same thing. So the card opens once
    // per visit to a callsign - closing it and staying on the word does not bring it straight back.
    internal sealed class CwCallsignHover
    {
        readonly RichTextBox _box;
        string _over;   // the confirmed callsign the mouse is on, or null

        public static void Attach(RichTextBox box)
        {
            new CwCallsignHover(box);
        }

        CwCallsignHover(RichTextBox box)
        {
            _box = box;
            // Preview: the box's own text handling may keep the plain MouseMove to itself.
            box.PreviewMouseMove += OnMouseMove;
            box.MouseLeave += (s, e) => { _over = null; QrzCallsignWindow.CloseIfOpenedByMouse(); };
        }

        void OnMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            try
            {
                Run run = RunAt(_box, e.GetPosition(_box));
                string call = CwDecodedText.ConfirmedCallsignOf(run);
                if (call == _over) return;

                _over = call;
                if (call != null) QrzCallsignWindow.Open(call, Window.GetWindow(_box), true, CallsignMarks.WhyOf(run), CallsignMarks.OnScreen(_box, run));
                else QrzCallsignWindow.CloseIfOpenedByMouse();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The piece of text drawn at this point of the box, or null.
        static Run RunAt(RichTextBox box, Point at)
        {
            var position = box.GetPositionFromPoint(at, false);
            return position == null ? null : position.Parent as Run;
        }
    }

    // THE CONFIRMED CALLSIGNS OF ONE BOX OF DECODED TEXT, each with the look it would have in the cluster
    // (CallsignLook; his rule, 2026-12-14). The colours go on the letters themselves. The frames and the red star
    // are drawn OVER the box: a word of running text has no border of its own, and a star put into the text would
    // be a letter nobody sent - in the saved file too.
    //
    // A word stays confirmed for as long as it is shown as that callsign: painted again as anything else
    // (the decoder rewrites its words while it prints) it is not, without being told - see Stands.
    //
    // WHERE THE FRAMES STAND is worked out only after the text has been laid out (LayoutUpdated), never by
    // asking for a layout: that made rows blink (see ScrollToEndInFrame). And only for the rows in sight.
    internal sealed class CallsignMarks
    {
        sealed class Mark
        {
            public Run[] Runs;
            public bool[] Doubted;     // letters the decoder is not sure of: kept paler than the rest
            public string Call, Band;
            public CallsignAppearance Look;
        }

        sealed class Drawn
        {
            public Rect Word;
            public string Call;
            public bool Piece;         // a part of a callsign sent with pauses in it: HB9 D NP
            public CallsignAppearance Look;
        }

        static readonly DependencyProperty MarkProperty =
            DependencyProperty.RegisterAttached("CallsignMark", typeof(object), typeof(CallsignMarks));

        static readonly Brush DoubtInk = Brushes.Gray;
        static readonly Brush DoubtOnPatch = Frozen(Color.FromRgb(0x8A, 0x55, 0x00));   // on the LoTW yellow

        static Brush Frozen(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        readonly RichTextBox _box;
        readonly Func<string> _mode;
        readonly List<Mark> _marks = new List<Mark>();
        List<Drawn> _drawn = new List<Drawn>();
        Overlay _overlay;
        bool _dirty, _listening, _refreshWaits;

        public CallsignMarks(RichTextBox box, Func<string> mode)
        {
            _box = box;
            _mode = mode;
            _box.TextChanged += (s, e) => _dirty = true;
            _box.SizeChanged += (s, e) => _dirty = true;
            _box.IsVisibleChanged += (s, e) => _dirty = true;
            _box.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) => _dirty = true));
            _box.LayoutUpdated += (s, e) => { if (_dirty) PlaceFrames(); };
            // The events are static: listened to only while the box is in an open window, or it would never be freed.
            _box.Loaded += (s, e) => Listen(true);
            _box.Unloaded += (s, e) => Listen(false);
        }

        void Listen(bool on)
        {
            if (_listening == on) return;
            _listening = on;
            if (on)
            {
                CallsignLook.Changed += RefreshSoon;
                CertificateWatch.Changed += RefreshSoon;
                CertificateWatch.LookedUp += OnLookedUp;
                var layer = AdornerLayer.GetAdornerLayer(_box);
                if (layer != null) layer.Add(_overlay = new Overlay(_box, this));
                _dirty = true;
                RefreshSoon();
            }
            else
            {
                CallsignLook.Changed -= RefreshSoon;
                CertificateWatch.Changed -= RefreshSoon;
                CertificateWatch.LookedUp -= OnLookedUp;
                if (_overlay != null)
                {
                    var layer = VisualTreeHelper.GetParent(_overlay) as AdornerLayer;
                    if (layer != null) layer.Remove(_overlay);
                    _overlay = null;
                }
            }
        }

        // The station's QRZ record came: its state may be on his Alerts list. On any thread.
        void OnLookedUp(string call) { RefreshSoon(); }

        /// <summary>QRZ.com knows the callsign these letters show: they get its look.</summary>
        public void Confirm(Run[] runs, bool[] doubted, string call, string band)
        {
            if (runs.Length == 0) return;
            var mark = new Mark { Runs = runs, Doubted = doubted, Call = call, Band = band };
            mark.Look = CallsignLook.Ask(call, band, _mode());
            foreach (Run r in runs) r.SetValue(MarkProperty, mark);
            Paint(mark);
            _marks.Add(mark);
            if (_marks.Count > 600) _marks.RemoveAll(m => !Stands(m));
            _dirty = true;
        }

        // A CONFIRMED CALLSIGN IS A LITTLE BIGGER than the text's 18 (his request, 2026-12-14): its colour alone did
        // not stand out enough. It must still fit the row, CwStripes.LineHeight. In the decoded text only: every
        // callsign in the cluster is one, so there it would mark nothing.
        const double ConfirmedSize = 21;

        static void Paint(Mark mark)
        {
            for (int i = 0; i < mark.Runs.Length; i++)
            {
                Run r = mark.Runs[i];
                r.FontSize = ConfirmedSize;
                if (mark.Look.Patch == null) r.ClearValue(TextElement.BackgroundProperty);
                else r.Background = mark.Look.Patch;
                r.Foreground = !mark.Doubted[i] ? mark.Look.Ink : mark.Look.Patch == null ? DoubtInk : DoubtOnPatch;
            }
        }

        static bool Stands(Mark mark)
        {
            foreach (Run r in mark.Runs)
                if (r.Parent == null || !ReferenceEquals(r.GetValue(MarkProperty), mark) || LookOf(r) == null) return false;
            return true;
        }

        /// <summary>The look of a confirmed callsign's word, or null when the word is not one.</summary>
        internal static CallsignAppearance LookOf(Run run)
        {
            if (run == null || run.Tag == null) return null;
            var mark = run.GetValue(MarkProperty) as Mark;
            return mark != null && run.Tag.ToString() == mark.Call && ReferenceEquals(run.Background, mark.Look.Patch)
                   ? mark.Look : null;
        }

        /// <summary>Where the callsign this word is part of stands on the screen, in screen pixels and a whole
        /// row high; no size when it cannot be told.</summary>
        internal static Rect OnScreen(RichTextBox box, Run run)
        {
            try
            {
                Rect word = PlaceOf(run);
                // NOT READABLE WHILE LETTERS ARE BEING WRITTEN: the box's layout is being redone, and the card used
                // to fall back on where he last dragged it - once that was right over the callsign (his report,
                // 2026-12-18). The mouse is on the callsign, so its row is where the callsign stands.
                if (word.IsEmpty) return AtMouse(box);
                // Plain prints a word as one Run, Hybrid each letter as its own.
                string call = run.Tag == null ? null : run.Tag.ToString();
                for (int way = 0; way < 2 && call != null; way++)
                    for (Run r = (way == 0 ? run.PreviousInline : run.NextInline) as Run;
                         r != null && r.Tag != null && r.Tag.ToString() == call;
                         r = (way == 0 ? r.PreviousInline : r.NextInline) as Run)
                    {
                        Rect more = PlaceOf(r);
                        if (more.IsEmpty) continue;
                        if (Math.Abs(more.Top - word.Top) > 4) break;       // the rest of it is on another row
                        word.Union(more);
                    }
                double middle = word.Top + word.Height / 2;
                return new Rect(box.PointToScreen(new Point(word.Left, middle - CwStripes.LineHeight / 2)),
                                box.PointToScreen(new Point(word.Right, middle + CwStripes.LineHeight / 2)));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return AtMouse(box); }
        }

        // A row high, a point wide, where the mouse is on the box, in screen pixels; no size when it cannot be told.
        static Rect AtMouse(RichTextBox box)
        {
            try
            {
                Point mouse = System.Windows.Input.Mouse.GetPosition(box);
                return new Rect(box.PointToScreen(new Point(mouse.X, mouse.Y - CwStripes.LineHeight / 2)),
                                box.PointToScreen(new Point(mouse.X + 1, mouse.Y + CwStripes.LineHeight / 2)));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return default(Rect); }
        }

        static Rect PlaceOf(Run run)
        {
            if (run == null || run.Text.Length == 0) return Rect.Empty;
            Rect a = run.ContentStart.GetCharacterRect(LogicalDirection.Forward);
            Rect b = run.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
            if (a.IsEmpty || b.IsEmpty) return Rect.Empty;
            a.Union(b);
            return a;
        }

        /// <summary>The reason for the look, for the card; null when there is none.</summary>
        internal static string WhyOf(Run run)
        {
            CallsignAppearance look = LookOf(run);
            return look == null ? null : look.Why;
        }

        // The log, the Alerts list or the colours changed: every callsign in the text is asked again, as the
        // cluster's spots are. Once for a burst of changes, and never in the middle of what caused them.
        void RefreshSoon()
        {
            if (_refreshWaits) return;
            _refreshWaits = true;
            _box.Dispatcher.BeginInvoke(new Action(() =>
            {
                _refreshWaits = false;
                try { Refresh(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        void Refresh()
        {
            _marks.RemoveAll(m => !Stands(m));
            var looks = new Dictionary<string, CallsignAppearance>();
            string mode = _mode();
            foreach (Mark mark in _marks)
            {
                string key = mark.Call + "|" + mark.Band;
                CallsignAppearance look;
                if (!looks.TryGetValue(key, out look)) looks[key] = look = CallsignLook.Ask(mark.Call, mark.Band, mode);
                if (look.SameAs(mark.Look)) continue;
                mark.Look = look;
                Paint(mark);
                _dirty = true;
            }
        }

        // The places of the frames and stars in sight, newest first; stops well above the top of the box.
        void PlaceFrames()
        {
            _dirty = false;
            try
            {
                var fresh = new List<Drawn>();
                if (_overlay != null && _box.IsVisible)
                    for (int i = _marks.Count - 1; i >= 0; i--)
                    {
                        Mark mark = _marks[i];
                        if (!mark.Look.HasMarks || !Stands(mark)) continue;
                        Rect word = Rect.Empty;
                        var lines = new List<Rect>();            // a word broken over two lines gets a frame on each
                        foreach (Run r in mark.Runs)
                        {
                            if (r.Text.Length == 0) continue;    // a doubted letter, hidden
                            Rect a = r.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                            Rect b = r.ContentEnd.GetCharacterRect(LogicalDirection.Backward);
                            if (a.IsEmpty || b.IsEmpty) continue;
                            a.Union(b);
                            if (!word.IsEmpty && Math.Abs(word.Top - a.Top) > 4) { lines.Add(word); word = a; }
                            else word.Union(a);
                        }
                        if (word.IsEmpty) continue;
                        lines.Add(word);
                        if (word.Bottom < -10 * CwStripes.LineHeight) break;
                        foreach (Rect line in lines)
                            if (line.Bottom > 0 && line.Top < _box.ActualHeight)
                                fresh.Add(new Drawn
                                {
                                    Word = line, Call = mark.Call, Look = mark.Look,
                                    Piece = mark.Runs.Length == 1 && mark.Runs[0].Text.Trim().Length < mark.Call.Length
                                });
                    }
                JoinPieces(fresh);
                if (fresh.Count == 0 && _drawn.Count == 0) return;
                _drawn = fresh;
                if (_overlay != null) _overlay.InvalidateVisual();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // "HB9 D NP" is one callsign: one frame round the three pieces.
        static void JoinPieces(List<Drawn> drawn)
        {
            for (int i = 0; i < drawn.Count; i++)
                for (int j = i + 1; j < drawn.Count; j++)
                {
                    Drawn a = drawn[i], b = drawn[j];
                    if (!a.Piece || !b.Piece || a.Call != b.Call || Math.Abs(a.Word.Top - b.Word.Top) > 4) continue;
                    if (Math.Max(a.Word.Left, b.Word.Left) - Math.Min(a.Word.Right, b.Word.Right) > 14) continue;
                    a.Word = Rect.Union(a.Word, b.Word);
                    drawn.RemoveAt(j);
                    j = i;
                }
        }

        sealed class Overlay : Adorner
        {
            readonly CallsignMarks _of;

            public Overlay(RichTextBox box, CallsignMarks of) : base(box)
            {
                _of = of;
                IsHitTestVisible = false;
                SnapsToDevicePixels = true;
            }

            protected override void OnRender(DrawingContext dc)
            {
                if (_of._drawn.Count == 0) return;
                var box = _of._box;
                double width = box.ViewportWidth > 0 ? Math.Min(box.ActualWidth, box.ViewportWidth) : box.ActualWidth;
                dc.PushClip(new RectangleGeometry(new Rect(0, 0, width, box.ActualHeight)));
                foreach (Drawn d in _of._drawn)
                {
                    // Exactly one line of the text high, so a frame never lies over the rows above and below.
                    double middle = d.Word.Top + d.Word.Height / 2;
                    var word = new Rect(d.Word.Left, middle - CwStripes.LineHeight / 2, d.Word.Width, CwStripes.LineHeight);
                    if (d.Look.Star)
                    {
                        var star = new FormattedText("*", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                            new Typeface(box.FontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                            box.FontSize, Brushes.Red, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                        dc.DrawText(star, new Point(word.Right - 1, middle - star.Height / 2));
                        word.Width += 7;
                    }
                    double w = CallsignLook.FrameWidth;
                    if (d.Look.AlertFrame != null)
                        Frame(dc, d.Look.AlertFrame, Grown(word, d.Look.Frame != null ? 2 * w : w, 0));
                    if (d.Look.Frame != null)
                        Frame(dc, d.Look.Frame, Grown(word, w, d.Look.AlertFrame != null ? -w : 0));
                }
                dc.Pop();
            }

            static Rect Grown(Rect r, double across, double down)
            {
                r.Inflate(across, down);
                return r;
            }

            // The frame's line lies inside the rectangle given.
            static void Frame(DrawingContext dc, Brush brush, Rect r)
            {
                double w = CallsignLook.FrameWidth;
                r.Inflate(-w / 2, -w / 2);
                dc.DrawRoundedRectangle(null, new Pen(brush, w), r, CallsignLook.FrameCorner, CallsignLook.FrameCorner);
            }
        }
    }

    // THE REPORT IN THE DECODED TEXT (his request, 2026-12-12): 5NN, 599, 57N, 579 ... is shown in purple, and
    // a double-click puts it in the RST-R box. It is never put there by itself (agreed with him the same day): the
    // box already says 599, and a misread 549 would go into the log unseen.
    internal static class CwReport
    {
        // What counts as a report: three places, N standing for 9, readability 3 to 5, and a tone of 9.
        // Tones below 9 are left out on purpose: 345 or 567 in a contest is a serial number far more often.
        /// <summary>The word as a report in digits ("5NN" is 599), or null. Sent twice with no gap heard
        /// ("5NN5NN") it is still one report.</summary>
        internal static string Of(string word)
        {
            if (word == null) return null;
            if (word.Length == 6 && word.Substring(0, 3) == word.Substring(3)) word = word.Substring(0, 3);
            if (word.Length != 3) return null;
            string digits = ContestFields.RstNineForN(word);
            if (digits[0] < '3' || digits[0] > '5' || digits[1] < '1' || digits[1] > '9' || digits[2] != '9') return null;
            return digits;
        }

        /// <summary>The report `word` is, after the words already heard in the same over; null if none. A number
        /// that follows a different report is the contest's serial number ("5NN 459"), not a second report.</summary>
        internal static string InOver(List<string> before, string word)
        {
            string report = Of(word);
            if (report == null) return null;
            foreach (string w in before)
            {
                string earlier = Of(w);
                if (earlier != null) return earlier == report ? report : null;
            }
            return report;
        }
    }

    public enum QrzAnswer { Registered, NotRegistered, CouldNotAsk }

    public sealed class QrzResult
    {
        public QrzAnswer Answer;
        public XElement Record;         // the QRZ record when Registered, otherwise null
    }

    // DOES QRZ.COM KNOW THIS CALLSIGN? Asked ONCE per callsign per session, and the one answer is
    // shared by the confirmed callsigns in the decoded text and the card behind the right-click.
    //
    // ONCE, because the decoder offers the same callsign over and over - he sends it at the start of
    // every over and the other station reads it back - and each of those must not be a trip to QRZ.
    // The card then opens instantly, because the answer is already here.
    //
    // "COULD NOT ASK" IS NEVER REMEMBERED. No network for a minute must not leave a callsign blue for
    // the rest of the evening; the next time it is decoded it is asked again. Only QRZ's real
    // answers - registered, or not - are kept.
    public static class QrzLookup
    {
        static readonly System.Net.Http.HttpClient Http =
            new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(15) };

        // AN ANSWER IS KEPT ONLY WHILE ITS CALLSIGN IS STILL IN THE DECODED TEXT. The operator's idea,
        // and better than any fixed limit: the window already throws its oldest text away once it
        // grows long, and a callsign gone from the window can no longer be right-clicked, so there is
        // nothing left to remember it for. See Forget, called as the window trims and clears. The
        // list can therefore never hold more callsigns than the window can show, however long the
        // decoder runs. Text that has merely scrolled out of sight is still in the window - he can
        // scroll back and right-click it - so it is kept.
        static readonly object Gate = new object();
        static readonly System.Collections.Generic.Dictionary<string, Task<QrzResult>> Asked =
            new System.Collections.Generic.Dictionary<string, Task<QrzResult>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The callsign has left the decoded text; its answer is no longer needed.</summary>
        public static void Forget(string call)
        {
            if (string.IsNullOrWhiteSpace(call)) return;
            lock (Gate) Asked.Remove(call.Trim().ToUpperInvariant());
            VoiceAlerts.ForgetSaid(call);
        }

        /// <summary>The decoded text was cleared; nothing in it needs an answer any more.</summary>
        public static void ForgetAll()
        {
            lock (Gate) Asked.Clear();
            VoiceAlerts.ForgetAllSaid();
        }

        // One login for the whole session, shared by every lookup running at once. QRZ keys last
        // hours; when one expires the lookup is asked again once with a fresh key.
        static string _sessionKey;
        static Task<string> _loggingIn;

        /// <summary>Is there a QRZ login in Options to ask with? Without one nothing can be checked.</summary>
        public static bool HasLogin
        {
            get
            {
                return !string.IsNullOrWhiteSpace(Properties.Settings.Default.qrz_username)
                       && !string.IsNullOrWhiteSpace(Properties.Settings.Default.qrz_password);
            }
        }

        public static Task<QrzResult> CheckAsync(string call)
        {
            call = (call ?? string.Empty).Trim().ToUpperInvariant();
            lock (Gate)
            {
                Task<QrzResult> asked;
                if (Asked.TryGetValue(call, out asked)) return asked;
                asked = AskAsync(call);
                Asked[call] = asked;
                return asked;
            }
        }

        static async Task<QrzResult> AskAsync(string call)
        {
            QrzResult result;
            try
            {
                result = await FindAsync(call);

                // A stroke call often has no record of its own - BW/JA1APE is filed under JA1APE.
                string bare = HolyParser.Services.getBareCallsign(call);
                if (result.Answer == QrzAnswer.NotRegistered
                    && !string.IsNullOrEmpty(bare)
                    && !string.Equals(bare, call, StringComparison.OrdinalIgnoreCase))
                    result = await FindAsync(bare);
            }
            catch (Exception swallowed)
            {
                Log.Swallow(swallowed);
                result = new QrzResult { Answer = QrzAnswer.CouldNotAsk };
            }

            if (result.Answer == QrzAnswer.CouldNotAsk)
                lock (Gate) Asked.Remove(call);

            return result;
        }

        static async Task<string> SessionKeyAsync()
        {
            Task<string> login;
            lock (Gate)
            {
                if (!string.IsNullOrEmpty(_sessionKey)) return _sessionKey;
                if (_loggingIn == null) _loggingIn = Helper.LoginToQRZAsync();
                login = _loggingIn;
            }

            string key = await login;
            lock (Gate)
            {
                if (ReferenceEquals(_loggingIn, login)) _loggingIn = null;   // a failed login is tried again next time
                if (!string.IsNullOrEmpty(key)) _sessionKey = key;
            }
            return key;
        }

        static async Task<QrzResult> FindAsync(string call)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                string key = await SessionKeyAsync();
                if (string.IsNullOrEmpty(key)) return new QrzResult { Answer = QrzAnswer.CouldNotAsk };

                string url = "https://xmldata.qrz.com/xml/current/?s=" + key
                             + ";callsign=" + Uri.EscapeDataString(call);
                string xml = await Task.Run(() => Http.GetStringAsync(url));

                XDocument doc = XDocument.Parse(xml);
                XNamespace ns = doc.Root.GetDefaultNamespace();

                XElement record = doc.Root.Element(ns + "Callsign");
                if (record != null) return new QrzResult { Answer = QrzAnswer.Registered, Record = record };

                XElement session = doc.Root.Element(ns + "Session");
                string error = session == null ? null : (string)session.Element(ns + "Error");
                bool keyGone = session == null || session.Element(ns + "Key") == null;

                if (!string.IsNullOrEmpty(error) && error.StartsWith("Not found", StringComparison.OrdinalIgnoreCase))
                    return new QrzResult { Answer = QrzAnswer.NotRegistered };

                // An expired or refused key: log in again and ask once more.
                if (keyGone && attempt == 0)
                {
                    lock (Gate) { if (_sessionKey == key) _sessionKey = null; }
                    continue;
                }

                return new QrzResult { Answer = QrzAnswer.CouldNotAsk };
            }

            return new QrzResult { Answer = QrzAnswer.CouldNotAsk };
        }
    }

    // A one-line value converter, for a binding that only needs a small rule (the small QRZ card's flag frame).
    internal sealed class FuncConverter : System.Windows.Data.IValueConverter
    {
        readonly Func<object, object> _f;
        public FuncConverter(Func<object, object> f) { _f = f; }
        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => _f(value);
        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
