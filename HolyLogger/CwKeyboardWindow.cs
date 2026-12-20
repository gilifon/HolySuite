using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Newtonsoft.Json;

namespace HolyLogger
{
    /// <summary>
    /// THE CW KEYER: what is typed here goes out of the radio as it is typed.
    ///
    /// Its own window, and not the main one, for the same reason every contest logger does it that
    /// way: the entry form already owns every keystroke, and a keyboard that stole them would break
    /// logging.
    ///
    /// TWO ROWS, AND THE TEXT FALLS FROM ONE TO THE OTHER. The top row is what has NOT gone out yet;
    /// the row below is what HAS. A character is not copied down, it MOVES down - and it moves when
    /// the radio has KEYED it, not when the radio was handed it. Those are seconds apart: a CAT
    /// command carrying a dozen characters is accepted at once and then takes several seconds to go
    /// on air. Moving on the handover emptied the top row before a single dit had been sent, so the
    /// operator never saw what he had just pressed.
    ///
    /// So a chunk given to the radio waits in the top row until its keying time is up, and only then
    /// drops to the row below. The top row therefore reads as what is still to come - some of it in
    /// the radio's hands, the rest still only typed - which is why Backspace has to be held back from
    /// the part already handed over: see _handedUpTo.
    ///
    /// HOW THE TEXT GETS OUT. The radio is keyed by CAT, and a CAT command carries a handful of
    /// characters at a time (Icom takes thirty, the KY radios about two dozen). So the typing is not
    /// sent letter by letter - that would flood the radio with commands - but in short chunks, PACED:
    /// after each chunk the window works out how long the radio will be busy keying it (the same
    /// PARIS timing the sending monitor uses, at the same self-learned speed) and holds the next one
    /// back until the radio is nearly done. The radio therefore always has a little in hand and never
    /// a backlog, which is what makes Escape stop the sending NOW instead of a paragraph from now.
    ///
    /// ONE TRANSMISSION, ONE LINE. What has gone does not run on for ever in a single blue line: a
    /// few seconds after the radio falls silent that line is finished with, and the next thing sent
    /// starts a new line at the top - which pushes the finished one, and everything under it, down.
    /// So the rows below the typing row read like the last few things said, newest first. How long
    /// the silence has to be before a line is finished is set at the gear; nought never finishes one,
    /// and everything stays on the single line it used to.
    ///
    /// Escape stops the radio and throws away the backlog - what has already gone stays in the row
    /// below, because it has gone. Enter does NOT close the window: the operator carries on typing
    /// the next thing. The window closes on the X, on Ctrl+K, or when the radio leaves CW.
    ///
    /// EIGHT BUTTONS ALONG THE BOTTOM, for the things said over and over. Mouse only - no F-keys,
    /// because those already belong to the four Msg buttons on the main window and a key that means
    /// two things depending on which window has the focus is a key nobody trusts. A left-click drops
    /// the text into the typing row, so it goes out through the same paced sending as everything else
    /// and lands in the same record; a right-click opens the same editor the Msg buttons use.
    ///
    /// THE FIRST FOUR ARE THE MSG BUTTONS. Not copies of them - the same four texts, shown in a second
    /// place. Edit either and both change, because both read CwMsgText1..4. That is what makes it safe
    /// to take the four Msg buttons off the main window one day: their texts do not live there.
    ///
    /// N1MM closes its window on Enter and opens a fresh empty one next time, so it needs no history
    /// and nothing to tidy. This one stays open, so the sent text has somewhere to go.
    /// </summary>
    public class CwKeyboardWindow : Window
    {
        // Hands one chunk of text to the radio. True when the CAT command went out.
        private readonly Func<string, bool> _sendChunk;

        // WHAT THE BUTTON IS CALLED, carried into the editor and back out of it. The name used to be
        // reachable only through the macro editor behind the gear, while the text on the same button
        // was a right-click away - two windows for the two halves of one keycap. The editor now holds
        // both, and this is what it is handed: the name as it stands, and how wide the box for it
        // should be, which is the width of the button he pressed.
        public class ButtonName
        {
            public string Label;
            public double BoxWidth;

            // WHAT THE KEYCAP ITSELF WEARS, so the editor can work out what will really fit on it. A
            // name is measured on the button, not in the box that types it: these twelve write at 16
            // in Consolas, the main window's four at 11 in the system font, and the same six letters
            // take quite different room in the two.
            public double FaceFontSize;
            public string FaceFontFamily;

            // THE MAIN WINDOW'S FOUR WRITE IN BOLD, and have the key's width less 10 to write in (its
            // 1 + 1 border and 4 + 4 margin). Measured in normal weight against width less 8, "My call"
            // was let through and then cut off on the key (his screenshot, 2026-11-18).
            public bool FaceBold;
            public double FaceRoom;

            // THE WAY INTO THE CW MACROS WINDOW from the main window's four (his request, 2026-11-19):
            // it used to open only from the keyer. Offers asks the editor for the button; Wants is
            // set when he presses it, and the editor then closes as Cancel.
            public bool OffersMacroEditor;
            public bool WantsMacroEditor;
        }

        // Aborts whatever the radio is keying.
        private readonly Action _stopSending;

        // The keying speed as the program currently understands it - learned from real transmissions,
        // so it improves the more the radio is used.
        private readonly Func<double> _currentWpm;

        // Whether that speed has ever been measured. Until it has, the number above is only the figure
        // the program started with, and a guess shown as a reading is worse than no reading.
        private readonly Func<bool> _wpmMeasured;

        // How much a single CAT command may carry. The radio's own buffer, not a guess.
        private readonly int _maxChunk;

        // ONE CHUNK AT A TIME, FOR A RADIO THAT HAS NO BUFFER.
        //
        // An Icom or a Kenwood takes the next characters into a buffer while it is still keying the
        // last ones, so the keyer hands them over EARLY and the keying never runs dry. A Yaesu has no
        // buffer to hand them to: the text is written into a memory and that memory is played, and
        // writing the next lot while the last is still playing writes over what is being sent.
        //
        // So for those radios the keyer holds back until the radio has stopped transmitting. It costs
        // a pause between chunks - which is why a Yaesu is given the whole 50 characters its memory
        // holds, rather than the 12 an Icom's buffer likes, so the pause comes four times less often.
        private readonly bool _waitForTxIdle;

        // What speeds this radio will accept. Null when the program knows nothing about it - then
        // the readout is not built at all.
        private readonly SpeedRange _speedRange;

        // Asks the radio what speed it is keying at; the answer comes back later, through ShowSpeed.
        // SET AFTER THE WINDOW IS BUILT rather than passed in with the rest: the constructor already
        // takes fourteen of these, and one more in the row would be one more thing to miscount.
        internal Action AskSpeed { set { _askSpeed = value; } }
        private Action _askSpeed;

        // The key icon in the title bar pressed and let go with the mouse - see MakeHandKey.
        internal Func<bool> HandKeyDown { set { _handKeyDown = value; } }
        private Func<bool> _handKeyDown;
        internal Action HandKeyUp { set { _handKeyUp = value; } }
        private Action _handKeyUp;

        // The BK-IN button in the title bar: pressed, and what the radio says - see BreakInButton.
        internal Action BreakInPress { set { _breakInPress = value; } }
        private Action _breakInPress;
        private BreakInButton _breakIn;
        internal void ShowBreakIn(int state) { if (_breakIn != null) _breakIn.Show(state); }

        // {MACROSET:name} in a button's text - the main window makes that macro folder active.
        internal Action<string> SwitchFolder { set { _switchFolder = value; } }
        private Action<string> _switchFolder;

        // {RUN:name} in a button's text - the main window starts that program (see MacroPrograms).
        // Given the STORED text, so it can read the marks before the expansion takes them out.
        internal Action<string> RunPrograms { set { _runPrograms = value; } }
        private Action<string> _runPrograms;

        // THE ACTIVE MACRO FOLDER'S NAME ON THE BAR (his request, 2026-12-01), so it is always plain
        // which set of macros the keys are sending.
        private TextBlock _folderText;

        internal void RefreshFolderName()
        {
            if (_folderText == null) return;
            _folderText.Text = MacroFolders.ActiveName;

            // In the folder's own colour (his request, 2026-12-01), as its tab in CW Macros.
            var tag = _folderText.Parent as Border;
            if (tag != null) tag.Background = MacroFolders.ActiveBrush;

            // A longer set name needs more bar - measure the floor again (see LockMinimumWidth).
            if (IsLoaded) LockMinimumWidth();
        }

        // Puts a speed ON the radio - the wheel over the readout, and nothing else. Set after the
        // window is built, like AskSpeed above.
        internal Action<int> SetSpeed { set { _setSpeed = value; } }
        private Action<int> _setSpeed;

        // ENTER, WHEN THE ROW HAS NOTHING WAITING IN IT. The key then belongs to the contact - it
        // calls, sends the exchange, sends TU - and that walk lives on the main window, so this window
        // asks for it rather than doing it. True when ESM had something to send.
        internal Func<bool> EsmEnter { set { _esmEnter = value; } }
        private Func<bool> _esmEnter;

        // Where the radio is listening, in Hz. Null on a radio that cannot be asked, and then the QRL
        // rule below simply never applies.
        internal Func<double> RadioFrequencyHz { set { _rxFrequencyHz = value; } }
        private Func<double> _rxFrequencyHz;

        // Writes one of the main window's four Msg texts. Only the macro editor uses it - the keyer's
        // own twelve stopped being those four when the two sets were separated.
        internal Action<int, string> SetMsgText { set { _setSharedText = value; } }
        private Action<int, string> _setSharedText;

        // -- ASK BEFORE YOU CLAIM A FREQUENCY -----------------------------------------------------
        //
        // A CQ on top of a QSO already in progress is the rudest thing a man can do on a band, and it
        // is almost always an accident: he tunes away, comes back to something that looks empty, and
        // presses the CQ button out of habit. So the first press after the radio has MOVED does not
        // call CQ - it asks QRL?, which is the question every operator knows the answer to.
        //
        // MOVED means more than this far from where button 1 last went out. A hundred and fifty hertz
        // is inside one CW signal's own width, so nudging the dial to zero-beat somebody is not a move;
        // anything wider is a different frequency and wants asking about.
        //
        // THE SECOND PRESS CALLS CQ. Asking moves the mark to where he asked, so once he has listened
        // and pressed again the button does what it says. Nothing is remembered between sessions - a
        // keyer that has just opened has not asked anybody anything.
        // AND TIME COUNTS TOO, not only the dial. A frequency is only yours while you are using it: go
        // away for a quarter of an hour and somebody else has every right to have taken it, and a CQ
        // over the top of them is the same rudeness whether the dial moved or not. So a CQ button that
        // has not been used for longer than the operator's own number asks QRL? as well. His number,
        // because how long is too long is a matter of how busy the band is; nought never asks on time.
        private const double QsyGuardHz = 150.0;

        // WHAT IT ASKS WITH IS HIS. QRL? is the question, and it is what this arrives set to - but a
        // busy operator on a crowded band sends a bare ? and everybody knows what he means, so the
        // words are not ours to fix. Empty falls back to QRL? rather than asking with nothing at all.
        private const string QrlDefaultText = "QRL?";

        internal static string QrlText()
        {
            try
            {
                string text = Properties.Settings.Default.CwKeyerQrlText;
                return string.IsNullOrWhiteSpace(text) ? QrlDefaultText : text.Trim();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return QrlDefaultText; }
        }

        // ON OR OFF, A TICK IN THE CW MACROS WINDOW (his request, 2026-11-19) - turning the question
        // off should not mean typing anything, or emptying a box. On unless he has ticked it off.
        internal static bool QrlOn
        {
            get
            {
                try { return Properties.Settings.Default.CwKeyerQrlOn; }
                catch (Exception swallowed) { Log.Swallow(swallowed); return true; }
            }
        }
        // AND WHAT THE KEYCAP IS CALLED WHILE IT ASKS. A button that says CQ and sends QRL? is a
        // button telling the operator something untrue at the one moment it matters, and the red face
        // alone does not say WHAT it will send instead. So the question may carry a name of its own -
        // QRL?, or ? , or whatever he calls it - and the keycap wears that name for as long as the
        // next press would ask.
        //
        // ONE SETTING FOR THE WHOLE PROGRAM, like the question's own words: it is the same CQ button
        // whether it is pressed in this window or on the main one.
        //
        // EMPTY IS THE ORDINARY ANSWER, and then nothing changes: the button keeps the name it wears
        // the rest of the time, which is what it did before this existed.
        internal static string QrlLabel()
        {
            try
            {
                string text = Properties.Settings.Default.CwKeyerQrlLabel;
                return string.IsNullOrWhiteSpace(text) ? string.Empty : text.Trim();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
        }

        internal static void SaveQrlLabel(string label)
        {
            try
            {
                Properties.Settings.Default.CwKeyerQrlLabel = (label ?? string.Empty).Trim();
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ONE MARK FOR THE WHOLE PROGRAM, not one per window. The CQ can now be sent from two places -
        // this window's first button and the main window's first Msg button - and they are the same
        // CQ on the same radio. Kept apart, a CQ called from one of them left the other still
        // believing the frequency had never been called on, and it asked QRL? over a frequency its
        // owner had been calling on for the last ten minutes.
        //
        // Static, and nothing is written to disk: a program that has just started has not asked
        // anybody anything.
        private static double _cqFreqHz;
        private static DateTime _cqSentUtc = DateTime.MinValue;

        private bool ShouldAskQrl()
        {
            if (_rxFrequencyHz == null) return false;

            double now;
            try { now = _rxFrequencyHz(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }

            return ShouldAskQrl(now);
        }

        // The same rule, asked by the main window about its own first Msg button - it has the
        // frequency to hand and needs no callback to fetch it.
        internal static bool ShouldAskQrl(double now)
        {
            if (!QrlOn) return false;   // ticked off in the CW Macros window: never ask
            if (now <= 0) return false;

            // Never called from here at all.
            if (_cqFreqHz <= 0 || _cqSentUtc == DateTime.MinValue) return true;

            // The dial has moved off it. (Asking again after some minutes on the same frequency was
            // removed at his request, 2026-12-01 - only a move of the dial asks now.)
            return Math.Abs(now - _cqFreqHz) > QsyGuardHz;
        }

        private void RememberCqFrequency()
        {
            if (_rxFrequencyHz == null) { RememberCq(0); return; }

            double hz = 0;
            try { hz = _rxFrequencyHz(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            RememberCq(hz);
        }

        // CALLED WHERE SOMETHING REALLY WENT OUT, from either place the CQ can be sent. A frequency of
        // nought still counts as having called: the time is what stops the question being asked twice
        // in a row on a radio whose frequency cannot be read.
        internal static void RememberCq(double hz)
        {
            _cqSentUtc = DateTime.UtcNow;
            if (hz > 0) _cqFreqHz = hz;
        }

        public delegate void SpeedRange(out int low, out int high);

        // The ordinary editor: a title, the text, and the button's name to be edited beside it.
        public delegate string TextEditor(string title, string text, ButtonName name, KeyerKeyEdit keys);

        // Turns * and ! into callsigns. The stored text keeps the macro; only what goes on air is
        // expanded, so a button reads the same next year when the callsign in the form is different.
        private readonly Func<string, string> _expandMacros;

        // Logs the QSO, for a button whose text carries {LOG}. The keyer does not know what logging
        // is - it hands the job back to the main window, which is where Add lives.
        private readonly Action _logQso;
        private readonly Action _wipeForm;

        // Hands back a speed measured from a real transmission, so the program's idea of how fast the
        // radio keys improves every time this window is used - not only when a Msg button is pressed.
        private readonly Action<double> _learnWpm;

        // Names the macro in a text that has nothing to fill it, or null when the text can be sent.
        private readonly Func<string, string> _macroProblem;

        // Opens the shared CW text editor (title, current text) and gives back the new text, or null
        // when the operator cancelled.
        private readonly TextEditor _editText;

        // Reads and writes the four texts the Msg buttons own. Kept as callbacks rather than reading
        // the settings here, so the main window can redraw its own four faces when one is edited from
        // this side.
        private readonly Func<int, string> _getSharedText;

        // TWELVE, THE WAY A CONTESTER KNOWS THEM. They were eight, and the first four were the
        // main window's Msg buttons shown a second time. That link is gone: the four on the main
        // window are for ordinary working now, and everything a contest needs lives in here - twelve
        // texts of this window's own, on F1 to F12, which is the set N1MM has taught everybody.
        internal const int ButtonCount = 12;   // the macro editor builds its table from this one

        // The four ESM steps, and the order it expects them in: 1 the CQ, 2 the exchange, 3 the TU,
        // 4 his own call for Search and Pounce. The other eight are the operator's to fill.
        private const int EsmButtons = 4;
        private readonly Button[] _buttons = new Button[ButtonCount];

        // The window's stack, kept so the "this radio cannot be keyed" line can be put into it after
        // the window is built - see CannotKey.
        private DockPanel _body;

        // TRUE WHEN THE RADIO IN FRONT OF HIM CANNOT BE KEYED AT ALL. The window still opens: its
        // twelve buttons are where his macros live, and writing them is worth doing with no radio on
        // the desk, let alone with the wrong one. What it will not do is pretend to send.
        private bool _cannotKey;
        private readonly string[] _buttonTexts;

        // Is the radio keying THIS INSTANT? Null when nothing can be asked. The line below is
        // finished a few seconds after this goes false, and not before.
        private readonly Func<bool> _isTransmitting;

        // Has the radio been seen KEYING since the last chunk was handed to it, and when did it stop.
        //
        // THE FLAG IS PER SEND, not per session, and that is the whole point of it. A radio takes a
        // moment to key up after the CAT command lands, and during that moment it answers "not
        // transmitting" - which is indistinguishable from "finished" unless you insist on having seen
        // it transmitting first. Without that insistence every message was declared sent the instant
        // it was handed over, and the text left the typing row before a dit had been keyed.
        private bool _txSeenThisSend;
        private DateTime _txStoppedUtc = DateTime.MaxValue;

        // Asking the radio costs a CAT call, so it is asked no oftener than this - and only while
        // something is actually on air or a line is waiting to be finished, never idly.
        private DateTime _txAskedUtc = DateTime.MinValue;
        private static readonly TimeSpan TxAskEvery = TimeSpan.FromMilliseconds(100);

        // NOBODY KEYS SLOWER THAN THIS. Working the message out at five words a minute gives a time
        // that CANNOT be beaten by any real station, so once it has passed the message is finished -
        // whatever the radio does or does not say about its transmit state.
        //
        // It is deliberately not the learned speed. That is a guess, and a guess that runs SHORT
        // takes the text off the screen early; this one only ever runs long, and it is only ever
        // reached when the radio has told us nothing.
        private const double SlowestPlausibleWpm = 5.0;

        // AND NOBODY KEYS FASTER THAN THIS. Worked out at sixty words a minute it gives the EARLIEST
        // the message could possibly have finished. Before that moment the radio saying "receive" is
        // not the end of the message - it is the radio not having started yet - so it is ignored.
        private const double FastestPlausibleWpm = 60.0;



        // The earliest everything handed over could possibly be finished.
        private DateTime _earliestDoneUtc = DateTime.MinValue;

        // What is needed to MEASURE the speed rather than guess at it: how much Morse was handed over
        // for this transmission, and when the radio actually started keying it. Time divided by units
        // is the speed, and that is the same sum the sending monitor does for the canned messages.
        // The title bar says what speed the program believes the radio is keying at, so the operator
        // can see it settle on the truth instead of taking it on faith. Redrawn only when the whole
        // number changes, not on every tick.
        // Draws the send line in its two colours; see where it is built for why the box itself does
        // not draw at all.
        private TextBlock _sendOverlay;
        private string _paintedText;        // what the send line was last drawn from - see RepaintSendLine
        private int _paintedKeyed = -1;

        private TextBlock _titleText;
        private int _shownWpm = -1;

        // Working out whether every button can be sent means reading the entry form twelve times over.
        // Four times a second is far oftener than a callsign is typed and far seldomer than the pump.
        private DateTime _availabilityAskedUtc = DateTime.MinValue;
        private static readonly TimeSpan AvailabilityEvery = TimeSpan.FromMilliseconds(250);

        private double _unitsThisSend;
        private DateTime _txStartedUtc = DateTime.MinValue;

        // When the radio must have finished everything handed to it, worked out at that speed.
        private DateTime _worstCaseDoneUtc = DateTime.MinValue;

        // The backlog being typed, and below it the record of what has gone.
        private readonly TextBox _box;
        private readonly TextBox _history;

        private readonly DispatcherTimer _pump;

        // When the radio is expected to finish what it has been given. The next chunk goes out
        // shortly before this, so the keying never stops in the middle of a word.
        private DateTime _radioBusyUntil = DateTime.MinValue;

        // How much work to keep in the radio's hands. Long enough to cover the gap between two
        // pumps, short enough that Escape still means "now".
        private static readonly TimeSpan Lead = TimeSpan.FromSeconds(0.6);

        // The line being added to now - what the radio is sending, or has just sent - and the finished
        // ones under it, newest first. They are held as text rather than read back off the screen so
        // that the row count can change without the record changing with it.
        // How many characters at the FRONT of the typing row have already been given to the radio.
        // They are still on screen - the radio has not keyed them yet - but they cannot be taken back.
        private int _handedUpTo;

        // Each chunk handed over, with the moment the radio should have finished keying it. That is
        // when it leaves the typing row and joins the record below.
        // Each chunk handed to the radio, and whether the radio had ALREADY RUN DRY before it went.
        // That second half is what the listener heard as a gap, and it is written into the record.
        private readonly Queue<KeyValuePair<string, bool>> _inFlight = new Queue<KeyValuePair<string, bool>>();

        private string _openLine = string.Empty;
        private readonly List<string> _finishedLines = new List<string>();

        // Further back than any row count can show, so raising the rows at the gear reveals lines that
        // were already there instead of empty space. A session that runs all weekend still stops here.
        private const int MaxFinishedLines = 60;

        // The blue of a character that has left. Fixed rather than themed: it has to mean the same
        // thing in every colour scheme, and it is legible on all of them.
        private static readonly Brush SentBrush = MakeSentBrush();

        // The face colour of a CW message button. Fixed, like the buttons themselves - it is what
        // marks CW out from everything else on the screen, in any colour scheme.
        private static readonly Brush CwKeyBrush = MakeCwKeyBrush();

        private static Brush MakeCwKeyBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0x7F, 0xFE, 0xFF));
            brush.Freeze();
            return brush;
        }

        private static Brush MakeSentBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0x1E, 0x90, 0xFF));
            brush.Freeze();
            return brush;
        }

        // The yellow a number wears while the pointer is on it - the same mark the frequency displays
        // carry where the wheel does something. Fixed like the bar it sits on: that bar is one colour
        // in every scheme, and the black number has to stay readable on it.
        private static readonly Brush WheelZoneBrush = MakeWheelZoneBrush();

        private static Brush MakeWheelZoneBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0x00));
            brush.Freeze();
            return brush;
        }

        public CwKeyboardWindow(Func<string, bool> sendChunk, Action stopSending, Func<double> currentWpm,
                                Func<bool> wpmMeasured, int maxChunk, Func<bool> isTransmitting,
                                Func<string, string> expandMacros, Func<string, string> macroProblem,
                                Action<double> learnWpm, TextEditor editText,
                                Func<int, string> getSharedText,
                                bool waitForTxIdle = false,
                                SpeedRange speedRange = null,
                                Action logQso = null, Action wipeForm = null)
        {
            _waitForTxIdle = waitForTxIdle;
            _speedRange = speedRange;
            _sendChunk = sendChunk;
            _stopSending = stopSending;
            _currentWpm = currentWpm;
            _wpmMeasured = wpmMeasured;
            _maxChunk = maxChunk < 4 ? 4 : maxChunk;
            _isTransmitting = isTransmitting;
            _expandMacros = expandMacros;
            _macroProblem = macroProblem;
            _logQso = logQso;
            _wipeForm = wipeForm;
            _learnWpm = learnWpm;
            _editText = editText;
            _getSharedText = getSharedText;
            _buttonTexts = LoadButtonTexts();

            Title = "CW Keyer";

            // The window is as tall as its two rows, whatever the operator has set the history to -
            // change the number of history rows at the gear and the window grows or shrinks with it.
            SizeToContent = SizeToContent.Height;

            // THE WIDTH IS THE OPERATOR'S, the height is not. Dragging the sides makes the line longer
            // or shorter and WindowBounds remembers it; the height is worked out from the rows.
            Width = 560;

            // Four buttons across, each wide enough for eight characters of the face font, is what
            // sets the floor now - narrower than this and the faces start losing characters.
            MinWidth = 420;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            // THE OS CAPTION IS REPLACED BY OUR OWN, only so the gear can sit in it - Windows will not
            // let anything of ours into its title bar. Same WindowChrome setup as the Cluster window:
            // CaptionHeight matches the bar built below, so dragging the bar still moves the window.
            WindowStyle = WindowStyle.None;
            SetResourceReference(BackgroundProperty, "WindowBg");
            System.Windows.Shell.WindowChrome.SetWindowChrome(this, new System.Windows.Shell.WindowChrome
            {
                CaptionHeight = TitleBarHeight,
                CornerRadius = new CornerRadius(0),
                GlassFrameThickness = new Thickness(0),
                ResizeBorderThickness = new Thickness(6),
                UseAeroCaptionButtons = false
            });

            // A DOUBLE-CLICK ON THE BAR DOES NOTHING (his rule, 2026-11-26). Windows maximises a window
            // on a double-click on its caption, and quick presses on the key there did exactly that.
            // The message is swallowed before Windows acts on it; dragging the bar still moves the window.
            SourceInitialized += (s, e) =>
            {
                try
                {
                    var source = System.Windows.Interop.HwndSource.FromHwnd(
                        new System.Windows.Interop.WindowInteropHelper(this).Handle);
                    if (source == null) return;
                    source.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                    {
                        const int WM_NCLBUTTONDBLCLK = 0x00A3;
                        if (msg == WM_NCLBUTTONDBLCLK) handled = true;
                        return IntPtr.Zero;
                    });
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };

            var typeface = new FontFamily("Consolas");

            _box = new TextBox
            {
                FontSize = 20,
                FontFamily = CwRadio.WideSignsFont,   // the signs as wide as the <AR> drawn for them
                CharacterCasing = CharacterCasing.Upper,
                Margin = new Thickness(10, 10, 10, 0),
                Padding = new Thickness(4, 2, 4, 2),
                AcceptsReturn = false,
                TextWrapping = TextWrapping.NoWrap
            };
            _box.PreviewKeyDown += Box_PreviewKeyDown;

            // F1 TO F12 PRESS THE TWELVE BUTTONS, wherever the caret happens to be in this window.
            // On the window rather than on the typing row so a button, the gear or the send line can
            // hold the focus without the keys going quiet. Auto-repeat is ignored: a held F1 must not
            // queue the CQ twenty times over.
            PreviewKeyDown += (s2, e2) =>
            {
                // Ctrl+D: the CW decoder, opened or put away from anywhere in this window - not only
                // from the typing row, where it was first put and where the cursor often is not.
                if (e2.Key == Key.D && Keyboard.Modifiers == ModifierKeys.Control)
                {
                    foreach (Window w in Application.Current.Windows)
                    {
                        var main = w as MainWindow;
                        if (main != null) { main.ToggleCwDecodeWindow(); break; }
                    }
                    e2.Handled = true;
                    return;
                }

                // ESC STOPS THE SENDING FROM ANYWHERE IN THE WINDOW. It used to be heard only by the
                // typing row, so with the focus on a button, the gear or the record below - one click
                // away, and invisible - the most urgent key in the window did nothing while the radio
                // went on transmitting. Stopping cannot wait for him to find where the focus is.
                if (e2.Key == Key.Escape)
                {
                    StopEverything();
                    e2.Handled = true;
                    return;
                }

                if (e2.Key == Key.Space && SpaceTakenByRepeat != null && SpaceTakenByRepeat(e2.IsRepeat))
                {
                    e2.Handled = true;
                    return;
                }

                if (e2.IsRepeat) return;

                // ; AND ' SEND THEIR OWN MACROS - see PressExtraKey. Neither is a mark a keyer can send,
                // so nothing typed into the row is lost to them.
                if ((e2.Key == Key.OemSemicolon || e2.Key == Key.OemQuotes) && Keyboard.Modifiers == ModifierKeys.None)
                {
                    PressExtraKey(e2.Key == Key.OemSemicolon ? 0 : 1);
                    e2.Handled = true;
                    return;
                }

                if (e2.Key < Key.F1 || e2.Key > Key.F12) return;

                // Through the main window, which watches for the key being held - see MainWindow.MsgRepeat.
                if (FKeyPressed != null) FKeyPressed(e2.Key);
                else PressButton(e2.Key - Key.F1);
                e2.Handled = true;
            };
            _box.PreviewTextInput += Box_PreviewTextInput;

            // AND THE SAME RULE FOR PASTE. PreviewTextInput fires for typing and for nothing else, so
            // Ctrl+V put straight into the box whatever the clipboard held - and what a keyer cannot
            // send is dropped later, silently, on the way to the radio. Cleaned rather than refused:
            // what can be keyed goes in, the rest is left out.
            DataObject.AddPastingHandler(_box, (s2, e2) =>
            {
                try
                {
                    string pasted = e2.DataObject.GetDataPresent(DataFormats.UnicodeText)
                                  ? e2.DataObject.GetData(DataFormats.UnicodeText) as string
                                  : null;
                    if (pasted == null) { e2.CancelCommand(); return; }

                    string clean = new string(pasted.Where(IsSendable).ToArray());
                    if (clean.Length == pasted.Length) return;

                    var wrapped = new DataObject();
                    wrapped.SetData(DataFormats.UnicodeText, clean);
                    e2.DataObject = wrapped;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); e2.CancelCommand(); }
            });

            // A TextBox paints all its text in one colour, so it paints none of it: what the operator
            // sees comes from this TextBlock sitting exactly under the box, in two runs - blue for the
            // characters the radio has already keyed, ordinary for the rest. The box keeps the caret,
            // the typing and the selection; it just does not draw.
            _sendOverlay = new TextBlock
            {
                FontSize = 20,
                FontFamily = typeface,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };

            var overlayShift = new TranslateTransform();
            _overlayShift = overlayShift;
            _sendOverlay.RenderTransform = overlayShift;
            _box.AddHandler(ScrollViewer.ScrollChangedEvent,
                new ScrollChangedEventHandler((s2, e2) => { if (!_following) overlayShift.X = -_box.HorizontalOffset; }));

            _box.Background = Brushes.Transparent;
            _box.Foreground = Brushes.Transparent;
            _box.BorderThickness = new Thickness(0);
            _box.Padding = new Thickness(0);
            _box.Margin = new Thickness(0);
            _box.VerticalContentAlignment = VerticalAlignment.Center;
            _box.SelectionOpacity = 0.35;
            _box.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "TextBrush");

            // THE DRAWN TEXT SITS ON A CANVAS, which never cuts a child down to its own size. In the
            // grid it was measured to the width of the row and clipped THERE, before it was slid left
            // - so when the row glided along a long text, everything past the right edge had never
            // been drawn and the row emptied from the right until the next piece dropped off the
            // front. Now the whole text is drawn and only the frame (ClipToBounds on the grid) cuts it.
            var overlayHost = new Canvas { IsHitTestVisible = false };
            overlayHost.Children.Add(_sendOverlay);
            SizeChangedEventHandler centre = (s2, e2) =>
                Canvas.SetTop(_sendOverlay, Math.Max(0, (overlayHost.ActualHeight - _sendOverlay.ActualHeight) / 2));
            overlayHost.SizeChanged += centre;
            _sendOverlay.SizeChanged += centre;

            var sendLayers = new Grid { ClipToBounds = true };
            sendLayers.Children.Add(overlayHost);
            sendLayers.Children.Add(_box);

            var sendFrame = new Border
            {
                BorderThickness = new Thickness(1),
                Margin = new Thickness(10, 10, 10, 0),
                Padding = new Thickness(4, 2, 4, 2),
                Child = sendLayers
            };
            sendFrame.SetResourceReference(Border.BorderBrushProperty, "MutedTextBrush");

            // WHAT HAS GONE, in blue and a size smaller. Read-only rather than merely disabled, so the
            // operator can still select a line of it and copy it out; never reached by Tab, because the
            // only thing in this window worth having the focus is the row being typed into.
            _history = new TextBox
            {
                FontSize = 16,
                FontFamily = typeface,
                Foreground = SentBrush,
                IsReadOnly = true,
                IsTabStop = false,

                // Real lines, so one transmission sits on one row and the rest are under it. Without
                // AcceptsReturn a read-only box shows the whole record run together on a single line.
                AcceptsReturn = true,

                // AND IT WRAPS. A transmission can now be as long as the operator keeps feeding it, and
                // a record that does not wrap simply hides everything past the right-hand edge. Wrapped,
                // a long one uses two or three of the rows set at the gear and every character of it can
                // be read. WPF does the measuring, so it fits the width whatever the window is dragged to.
                TextWrapping = TextWrapping.Wrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                Margin = new Thickness(10, 6, 10, 10),
                Padding = new Thickness(4, 2, 4, 2)
            };
            ApplyHistoryRows();

            // THE SEND LINE IS A BOX LIKE THE ONE BELOW IT. Its own TextBox paints nothing - that is
            // how the two colours of the text are drawn - so without this the window's grey showed
            // through and the top row looked disabled beside the white record under it. Bound rather
            // than set, so the two stay the same colour through a change of scheme.
            sendFrame.SetBinding(Border.BackgroundProperty,
                new System.Windows.Data.Binding("Background") { Source = _history });

            _body = new DockPanel { LastChildFill = false };

            var titleBar = BuildTitleBar();
            WindowFit.SetIsTitleBar(titleBar, true);
            DockPanel.SetDock(titleBar, Dock.Top);
            DockPanel.SetDock(sendFrame, Dock.Top);
            DockPanel.SetDock(_history, Dock.Top);

            var buttonGrid = BuildButtons(typeface);
            WizButtons = buttonGrid;
            WizSendLine = sendFrame;
            DockPanel.SetDock(buttonGrid, Dock.Top);

            _body.Children.Add(titleBar);
            _body.Children.Add(sendFrame);
            _body.Children.Add(_history);
            _body.Children.Add(buttonGrid);

            // WindowStyle.None takes the OS frame with it, so this border IS the window's visible edge.
            var frame = new Border { BorderThickness = new Thickness(1), Child = _body };
            frame.SetResourceReference(Border.BorderBrushProperty, "TextBrush");

            Content = frame;
            Loaded += (s, e) => { _box.Focus(); LockMinimumHeight(); LockMinimumWidth(); };

            _pump = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            UseBigTooltips(this);

            _pump.Tick += Pump_Tick;
            _pump.Start();

            // Where the operator put it is where it comes back. WindowBounds is the one that knows how
            // to bring a corner saved on a second screen back onto a screen that is still there.
            WindowBounds.Attach(this, "CwKeyboard");

            // CLOSING IT STOPS THE RADIO, exactly as Escape does. The window going away used to leave
            // the radio keying whatever it had already been handed, with nothing left on the screen
            // saying so and no Escape to press. This catches every way out - the X, Ctrl+K, and the
            // program closing it itself when the radio leaves CW.
            Closing += (s2, e2) => { StopEverything(); StopGliding(); };
        }

        // ── A KEYER IN FRONT OF A RADIO IT CANNOT KEY ───────────────────────────────────────────
        //
        // The window used to refuse to open at all on such a radio, which took his twelve macros away
        // with it: the only place they can be written is here, and there is no reason a man should
        // need a keyable radio switched on to write "CQ CQ DE ...". So it opens, and says plainly
        // why nothing will go out - a window that merely looked dead would read as a fault.
        //
        // WHAT IS TAKEN AWAY IS SENDING, AND ONLY SENDING. The typing line goes read-only and the
        // buttons are dimmed and refuse a left-click; right-click still opens the editor, which is
        // the whole point of letting the window open.
        private string _cannotKeyReason = string.Empty;

        // TWO REASONS SENDING CAN BE OFF, AND THEY BEHAVE DIFFERENTLY. The radio being unkeyable by
        // CAT is settled the moment the window opens and never lifts while it is up. The radio not
        // being in CW lifts and returns as often as the operator turns the mode knob. Held apart so
        // the second cannot clear the first: on an unkeyable radio going to CW and back must not end
        // up looking as though the keyer had come alive.
        private string _blockedBecauseRadio;   // permanent for this window
        private string _blockedBecauseMode;    // comes and goes with the mode knob

        private Border _blockBanner;
        private TextBlock _blockBannerLine;

        // NULL MEANS THERE IS NOTHING WRONG, and it has to stay null.
        //
        // This read "reason ?? string.Empty", and an empty string is not null - so a caller saying
        // "nothing is wrong" was recorded as "blocked, and the reason is nothing". ApplySendingBlock
        // asks `reason != null`, so the keyer sat there permanently blocked on a radio that was
        // online and in CW: twelve dimmed buttons, a read-only typing row, and an F-key answering
        // with a warning box that had no words in it.
        internal void CannotKey(string reason)
        {
            _blockedBecauseRadio = string.IsNullOrEmpty(reason) ? null : reason;
            ApplySendingBlock();
        }

        // THE KEYER IS NO LONGER FOR CW ONLY. It opens on any mode, because the twelve macros, the
        // banks, the labels, the speed and the whole gear window are settings - and a man sets them
        // when he has a minute, which is not usually the minute he is calling CQ. What a mode other
        // than CW takes away is sending, and only sending, exactly as an unkeyable radio does.
        internal void SetCwMode(bool inCw)
        {
            _blockedBecauseMode = inCw
                ? null
                : "The radio is not in CW, so nothing typed or pressed here will go out. Everything "
                + "else works: right-click a button to write its macro, and the gear holds the rest.";
            ApplySendingBlock();
        }

        private void ApplySendingBlock()
        {
            // The radio's own inability wins the wording when both apply - it is the one that will
            // still be true after the mode knob has been turned back.
            string reason = _blockedBecauseRadio ?? _blockedBecauseMode;

            bool wasBlocked = _cannotKey;
            _cannotKey = reason != null;
            _cannotKeyReason = reason ?? string.Empty;

            // READ-ONLY, NOT DISABLED. A disabled box is skipped by the caret and by selection, and
            // the operator cannot even mark what he had already typed to copy it somewhere useful.
            _box.IsReadOnly = _cannotKey;
            _box.IsTabStop = !_cannotKey;

            if (_cannotKey) ShowBlockBanner(_cannotKeyReason);
            else if (_blockBanner != null) _blockBanner.Visibility = Visibility.Collapsed;

            // EVERYTHING BELOW ONLY WHEN IT ACTUALLY CHANGED. This is asked on every ParamsChange the
            // radio reports, and re-reading twelve macros and re-measuring the window at that rate,
            // to arrive at the answer already showing, is work for nothing.
            if (wasBlocked == _cannotKey) return;

            // Left to RefreshButtonAvailability, which is the one that owns button opacity - it also
            // dims a button whose macro cannot be sent, and two hands on the same property fight.
            // Its own throttle is stood down for this one pass, which is a state change rather than
            // the periodic look it was written for.
            _availabilityAskedUtc = DateTime.MinValue;
            RefreshButtonAvailability();

            // The banner is a row appearing or disappearing after the window has already been sized,
            // so the height it locked to is now the wrong one - LockMinimumHeight re-measures and
            // re-locks. Before Loaded there is nothing to re-measure and the constructor's own pass
            // does it, which is why the first call (from OpenCwKeyboard, before Show) can skip this.
            if (IsLoaded) LockMinimumHeight();
        }

        private void ShowBlockBanner(string reason)
        {
            if (_blockBanner == null)
            {
                _blockBannerLine = new TextBlock
                {
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(10, 8, 10, 0)
                };
                _blockBannerLine.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");

                _blockBanner = new Border
                {
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(6, 2, 6, 6),
                    Margin = new Thickness(10, 8, 10, 0),
                    Child = _blockBannerLine
                };
                _blockBanner.SetResourceReference(Border.BorderBrushProperty, "MutedTextBrush");

                DockPanel.SetDock(_blockBanner, Dock.Top);

                // Under the title bar and above the typing line, where it is read before anything is
                // typed rather than after.
                if (_body != null && _body.Children.Count > 0) _body.Children.Insert(1, _blockBanner);
            }

            _blockBannerLine.Text = reason;
            _blockBanner.Visibility = Visibility.Visible;
        }

        // Only the characters a keyer can actually send. Anything else would be dropped by the radio
        // anyway, and dropping it here keeps the screen honest about what is going out.
        private static bool IsSendable(char c)
        {
            if (c == ' ') return true;
            if (c >= 'A' && c <= 'Z') return true;
            if (c >= 'a' && c <= 'z') return true;
            if (c >= '0' && c <= '9') return true;
            return ".,?/@=+-[]^".IndexOf(c) >= 0;
        }

        // AND IT SAYS SO. A character a keyer cannot send used to be swallowed without a sound, which
        // on a row that shows what is going on air looks like the window has stopped taking input.
        // The same beep the callsign box makes for a keyboard left in the wrong language.
        // Whether the radio can send ] (SK) and [ (AS) - see CwRadio.CanSendSkAndAs.
        internal Func<bool> CanSendSkAndAs;

        private void Box_PreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            _lastTypedUtc = DateTime.UtcNow;       // his caret leads the row for a while - see KeepKeyingInSight
            if (TypedInRow != null) TypedInRow();  // a repeating CQ must not go out over what he is writing

            foreach (char c in e.Text)
            {
                bool bracket = c == '[' || c == ']';
                if (IsSendable(c) && (!bracket || CanSendSkAndAs == null || CanSendSkAndAs())) continue;

                e.Handled = true;
                MainWindow.BeepRefusedKey();
                return;
            }
        }

        // -- TYPE, OR WRITE IT FIRST AND SEND IT ON ENTER -----------------------------------------
        //
        // The keyer has always sent each character the moment it was typed, which is what a keyboard on
        // the air is for. But a long message cannot be written that way: the first half is on the air
        // before the second is thought of, and a mistake has gone out before the finger has left the
        // key. So the operator can hold the line back instead - write it, fix it, put macros into it,
        // and send the lot with Enter.
        //
        // ONE INDEX DOES IT. Nothing past _releasedUpTo is ever handed to the radio, and Enter moves it
        // to the end of what he has written. Typing straight onto the air ignores it altogether.
        // Everything else in this window - the chunking, the colouring, Escape, the record below - works
        // the same in both, because once text has been handed over the two are indistinguishable.
        private int _releasedUpTo;

        // A button pressed while holding puts its text in the line rather than sending it, so whatever
        // that text asked for - log the QSO, clear the form - has to wait for the line to go out too.
        private bool _heldLogQso;
        private bool _heldWipeForm;

        private bool HoldForEnter
        {
            get
            {
                try { return Properties.Settings.Default.CwKeyerHoldForEnter; }
                catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
            }
        }

        private void ReleaseTypedText()
        {
            EndOpenSign();
            _releasedUpTo = (_box.Text ?? string.Empty).Length;

            bool log = _heldLogQso, wipe = _heldWipeForm;
            _heldLogQso = false;
            _heldWipeForm = false;

            // Log wins over wipe - the same rule as a button pressed straight onto the air.
            if (log && _logQso != null) _logQso();
            else if (wipe && _wipeForm != null) _wipeForm();
        }

        private void Box_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Editing or moving the caret means he is looking at the caret, not at the keying. A Ctrl
            // key (Ctrl+V above all) does not: a pasted text should be followed as it goes out.
            if ((Keyboard.Modifiers & ModifierKeys.Control) == 0
                && (e.Key == Key.Back || e.Key == Key.Delete || e.Key == Key.Left || e.Key == Key.Right
                    || e.Key == Key.Home || e.Key == Key.End))
                _lastTypedUtc = DateTime.UtcNow;

            // Ctrl+K again puts the window away - the key that opened it. The X in the corner does the
            // same thing; this is only so the operator's hands need not leave the keyboard.
            if (e.Key == Key.K && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                Close();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Escape)
            {
                StopEverything();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Enter)
            {
                // ONE KEY, AND WHAT IS IN THE ROW DECIDES WHOSE IT IS.
                //
                // Something written and not yet released: THIS IS THE MOMENT. Everything so far goes to
                // the radio; anything typed after it waits for the next Enter.
                //
                // Nothing waiting: the key belongs to the contact, and Run or S&P walks it from here
                // exactly as it does from the main window - call, exchange, TU. That used to be
                // impossible: choosing Run or S&P forced this window back to Type, because one key
                // doing two jobs with no rule to tell them apart is a trap. The rule is the row.
                //
                // Either way the key is ours: it must never reach the button behind it and close the
                // window while he is typing.
                e.Handled = true;

                string row = _box.Text ?? string.Empty;

                if (HoldForEnter && row.Length > Math.Max(0, Math.Min(_releasedUpTo, row.Length)))
                {
                    ReleaseTypedText();
                    return;
                }
                if (EndOpenSign()) return;      // typing straight onto the air: ^VE and Enter

                try { if (_esmEnter != null) _esmEnter(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                return;
            }

            // WHAT HAS GONE IS GONE. The front of this row is in the radio's hands even though it is
            // still on the screen, so Backspace and Delete are not allowed to reach into it.
            //
            // BACKSPACE DELETES THE LETTER BEFORE THE CARET, which is why "before the mark" is not the
            // test for it. With the caret sitting exactly ON the mark, the letter it takes is the LAST
            // ONE HANDED OVER, and the old test let that through. An operator sent TU, pressed
            // Backspace while it was still on the screen, and took the U back off a row the radio had
            // already been given: the marks then stood past the end of the text, and the next thing
            // he typed was believed to be already sent - Enter did nothing at all, for the rest of
            // the session.
            //
            // A SELECTION IS DIFFERENT: it takes what it covers and nothing in front of it, so one
            // starting at the mark touches only text the radio has not seen.
            int firstTouched = _box.SelectionLength > 0 || e.Key == Key.Delete
                             ? _box.SelectionStart
                             : _box.SelectionStart - 1;

            if ((e.Key == Key.Back || e.Key == Key.Delete) && firstTouched < _handedUpTo)
            {
                e.Handled = true;
            }
        }

        // WHAT MAY GO OUT NOW, with ^ signs in mind (his question, 2026-12-12: "what if the user types slower than
        // the radio transmits?"). A sign still being written at the end is held back whole until something after
        // its letters closes it - a space, or Enter - so it is never keyed in pieces. One the radio cannot send
        // is taken out of the line and said in words. Returns how far the text may be handed over.
        private int ReadyToSend(int released)
        {
            string text = _box.Text ?? string.Empty;
            released = Math.Min(released, text.Length);
            if (released <= _handedUpTo) return released;

            int open = CwRadio.OpenSignAt(text.Substring(0, released));
            if (open >= _handedUpTo) released = open;
            if (released <= _handedUpTo) return released;

            int at = 0, length = 0;
            string why = SignTrouble == null ? null
                       : SignTrouble(text.Substring(_handedUpTo, released - _handedUpTo), out at, out length);
            if (why == null) return released;

            at += _handedUpTo;
            int caret = _box.CaretIndex;
            _box.Text = text.Remove(at, length);
            _box.CaretIndex = caret >= at + length ? caret - length : Math.Min(caret, at);
            if (_releasedUpTo > at) _releasedUpTo = Math.Max(at, _releasedUpTo - length);
            // Said after this tick, not inside it: the timer stands still until its tick returns, and the rest of
            // the line would wait for the message to be closed.
            Dispatcher.BeginInvoke(new Action(() =>
                HolyMessageBox.ShowWarning("Not sent: " + why + ".", "CW Keyer", this)));
            return _handedUpTo;                  // the line has changed: looked at again on the next tick
        }

        // Enter on a ^ sign still being written ends it. False when there is none.
        private bool EndOpenSign()
        {
            string text = _box.Text ?? string.Empty;
            int open = CwRadio.OpenSignAt(text);
            if (open < 0 || open < _handedUpTo) return false;
            _box.Text = text + " ";
            _box.CaretIndex = _box.Text.Length;
            return true;
        }

        // > AND < IN A MACRO'S TEXT (CwRadio.SpeedMarks). The marks stand in the row like the letters and are
        // handed over like them - but over CAT a mark is the radio's speed command, sent by ChangeSpeed (so many
        // WPM off his own speed, 0 = back to it) when the radio has finished what stands before it.
        internal Action<int> ChangeSpeed;
        internal Func<bool> KeysSpeedMarksItself;       // a COM port: the marks go with the text
        private int _frontOffset;                       // the marks that have left the row in front
        private bool _speedMarksSent;                   // since the last speed measured: a mixed speed teaches nothing

        private int SpeedOffsetAt(string text, int index)
        {
            return _frontOffset + CwRadio.SpeedOffset(text.Substring(0, Math.Min(index, text.Length)));
        }

        private bool MarksGoWithTheText()
        {
            try { return KeysSpeedMarksItself != null && KeysSpeedMarksItself(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private void TellSpeed(int offset)
        {
            try { if (ChangeSpeed != null) ChangeSpeed(offset); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The marks at the front of what is waiting, over CAT. False while the radio is still sending what stands
        // before them.
        private bool TakeSpeedMarks(string text, int released)
        {
            int end = _handedUpTo;
            while (end < released && CwRadio.IsSpeedMark(text[end])) end++;

            double wpm = KeyingWpm() + SpeedOffsetAt(text, _handedUpTo);
            string before = text.Substring(0, _handedUpTo).TrimEnd('<', '>');
            if (DateTime.UtcNow < _radioBusyUntil + CwRadio.SpeedChangeAfter(before, end < released, wpm)) return false;
            if (_waitForTxIdle && _isTransmitting != null && _isTransmitting()) return false;

            TellSpeed(SpeedOffsetAt(text, end));
            _speedMarksSent = true;
            _inFlight.Enqueue(new KeyValuePair<string, bool>(text.Substring(_handedUpTo, end - _handedUpTo), false));
            _handedUpTo = end;
            return true;
        }

        // Why a text cannot be sent by the radio there is now, and where in it - see CwRadio.SignTrouble.
        internal delegate string SignTroubleFinder(string text, out int at, out int length);
        internal SignTroubleFinder SignTrouble;

        private void Pump_Tick(object sender, EventArgs e)
        {
            KeepMarksInsideTheRow();
            AskRadioItsSpeed();
            RefreshSpeedText();
            AdvanceKeyingClock();

            // Whatever the radio has finished keying leaves the typing row first, so the row always
            // shows what is still to come rather than what has just gone.
            RefreshTitle();
            RefreshButtonAvailability();
            RepaintSendLine();
            DropWhatTheRadioHasKeyed();
            TrimRowToWidth();
            KeepKeyingInSight();

            string text = _box.Text ?? string.Empty;

            // HOW MUCH OF THE ROW MAY GO OUT. Typing straight onto the air, it is all of it. Holding
            // for Enter, it is only what Enter has released - the rest is still being written.
            int released = HoldForEnter ? Math.Min(_releasedUpTo, text.Length) : text.Length;
            released = ReadyToSend(released);
            text = _box.Text ?? string.Empty;

            // Everything released is already in the radio's hands; there is nothing new to hand it.
            if (released <= _handedUpTo)
            {
                if (text.Length == 0)
                {
                    // The row is empty and a mark never came: he took it out with Backspace.
                    if (_frontOffset != 0) { _frontOffset = 0; TellSpeed(0); }
                    FinishLineIfSilent();
                }
                return;
            }

            bool marksWithText = MarksGoWithTheText();
            if (!marksWithText && CwRadio.IsSpeedMark(text[_handedUpTo]))
            {
                // What comes after the marks goes straight behind them: the pause is already counted.
                if (!TakeSpeedMarks(text, released) || released <= _handedUpTo) return;
            }
            // The radio still has enough to be going on with.
            else if (DateTime.UtcNow + Lead < _radioBusyUntil) return;

            // A radio with no buffer gets nothing until it has stopped sending the last lot.
            if (_waitForTxIdle && _isTransmitting != null && _isTransmitting()) return;

            int waiting = released - _handedUpTo;
            int take = Math.Min(_maxChunk, waiting);

            // CUT AT A SPACE, not at the twelfth character. If the radio ever runs dry at a chunk
            // boundary the gap is heard, and a gap in the middle of a word breaks the word in two.
            // At a space the gap is expected anyway, so it costs nothing. Only when the chunk is
            // full and more text follows - a short tail being typed is sent as it stands.
            if (take == _maxChunk && take < waiting)
            {
                int lastSpace = text.LastIndexOf(' ', _handedUpTo + take - 1, take);
                if (lastSpace > _handedUpTo) take = lastSpace - _handedUpTo + 1;
            }
            take = CwRadio.CutOutsideSigns(text, _handedUpTo, _handedUpTo + take) - _handedUpTo;

            // And never across a speed mark, unless the marks go with the text.
            int mark = marksWithText ? -1 : text.IndexOfAny(new[] { '<', '>' }, _handedUpTo, take);
            if (mark >= 0) take = mark - _handedUpTo;

            string chunk = text.Substring(_handedUpTo, take);
            if (CwRadio.HasSpeedMarks(chunk)) _speedMarksSent = true;

            // TYPED TOO SLOWLY TO KEEP THE RADIO FED. The radio had finished everything it was given
            // before this arrived, so it stopped keying - and a stop in the middle of a word is heard
            // as the end of one word and the start of another. "GOODBYE" typed haltingly goes out as
            // "GOO D BY E", and the operator has no way of knowing unless he is told.
            //
            // So the record shows what was HEARD, not what was typed: a space is written in wherever
            // the keying actually stopped. Nothing extra is sent to the radio - the gap is already on
            // air, this only makes it visible.
            // HOW LONG IS TOO LONG IS NOT A GUESS. Morse puts three units between the letters of a
            // word and seven between words, so four units of silence ON TOP of the normal letter gap
            // is the moment one word becomes two in the listener's ear. At the speed the radio has
            // been measured keying, that is a real number of seconds - and only a pause longer than
            // it is written into the record. A few milliseconds of overrun is not a word break.
            // The radio's own speed where it gives one, and only otherwise the timed estimate this
            // paragraph was written for - see KeyingWpm.
            double gapWpm = KeyingWpm();

            double heardAsWordGap =
                (CwSendMonitorWindow.WordGapUnits - CwSendMonitorWindow.LetterGapUnits) * 1.2 / gapWpm;

            // Measured against WHAT HAS BEEN HANDED TO THE RADIO, not against the record below. The
            // record fills only when the send line is cleared, which is seconds later - so while the
            // first word was still sitting on the screen the record was empty, the test failed, and
            // no gap was ever marked. What the radio has been given is the thing that went on air.
            string handed = text.Substring(0, _handedUpTo).TrimEnd('<', '>');

            bool ranDry = _handedUpTo > 0
                       && DateTime.UtcNow >= _radioBusyUntil.AddSeconds(heardAsWordGap)
                       && !handed.EndsWith(" ", StringComparison.Ordinal)
                       && !chunk.StartsWith(" ", StringComparison.Ordinal);

            bool ok;
            try { ok = _sendChunk != null && _sendChunk(chunk); }
            catch (Exception swallowed) { Log.Swallow(swallowed); ok = false; }

            // A command that did not go out is not moved down: the same characters are offered again
            // on the next tick rather than being silently lost.
            if (!ok) return;

            // THE GAP IS WRITTEN INTO THE LINE THE OPERATOR IS LOOKING AT, straight away, so he sees
            // his own hesitation as he makes it rather than afterwards. It goes in AFTER the handed
            // mark, where the radio can never reach it - the silence is already on air, and sending a
            // space as well would put a second word gap there.
            if (ranDry)
            {
                string before = _box.Text ?? string.Empty;
                int at = _handedUpTo;
                int caret = _box.CaretIndex;

                _box.Text = before.Substring(0, at) + " " + before.Substring(at);
                _box.CaretIndex = caret >= at ? caret + 1 : caret;
                _handedUpTo = at + 1;
            }

            _handedUpTo += take;

            // How long this chunk will take the radio, at the speed the radio itself reports - and
            // only at the timed estimate where it reports none.
            double wpm = KeyingWpm() + SpeedOffsetAt(_box.Text ?? string.Empty, _handedUpTo - take);

            double seconds = CwRadio.KeyingSeconds(chunk, wpm);
            DateTime from = _radioBusyUntil > DateTime.UtcNow ? _radioBusyUntil : DateTime.UtcNow;
            _radioBusyUntil = from.AddSeconds(seconds);

            // It comes off the screen when the radio is done with it, not now.
            _inFlight.Enqueue(new KeyValuePair<string, bool>(chunk, ranDry));

            // The time by which even a five-words-a-minute station would have finished this chunk,
            // chained onto whatever is already queued ahead of it.
            double worstSeconds = CwSendMonitorWindow.ComputeTotalUnits(chunk) * 1.2 / SlowestPlausibleWpm;
            DateTime worstFrom = _worstCaseDoneUtc > DateTime.UtcNow ? _worstCaseDoneUtc : DateTime.UtcNow;
            _worstCaseDoneUtc = worstFrom.AddSeconds(worstSeconds);

            _unitsThisSend += CwSendMonitorWindow.ComputeTotalUnits(chunk);

            double bestSeconds = CwSendMonitorWindow.ComputeTotalUnits(chunk) * 1.2 / FastestPlausibleWpm;
            DateTime bestFrom = _earliestDoneUtc > DateTime.UtcNow ? _earliestDoneUtc : DateTime.UtcNow;
            _earliestDoneUtc = bestFrom.AddSeconds(bestSeconds);

            // THE WATCH STARTS AGAIN HERE. Without this, the moment the radio last went back to
            // receive - from the PREVIOUS transmission - still counted as "back in receive", and the
            // text dropped off the screen the instant it was handed over, before a dit was keyed.
            // A radio takes a moment to key up after a CAT command; until it does, and until it has
            // come back down again, nothing has been sent as far as this window is concerned.
            // ONLY IF THE RADIO IS NOT ALREADY ON AIR. A long message goes over in several chunks, and
            // they are one transmission, not several: resetting here restarted the clock the colouring
            // measures from while the character count went on running from the first letter, so the
            // tail of a message was never reached and never turned blue.
            if (!_txSeenThisSend || _txStoppedUtc != DateTime.MaxValue)
            {
                _txSeenThisSend = false;
                _txStoppedUtc = DateTime.MaxValue;
            }
        }

        // Every chunk whose keying time is up leaves the typing row and joins the record below it.
        // The caret comes back the same number of characters, so text taken from in front of it does
        // not move the cursor out from under the operator's fingers mid-word.
        // THE MARKS CANNOT STAND PAST THE END OF THE TEXT. Everything in this window is worked out
        // from how much of the row has been handed over and how much released, and a row that grows
        // shorter than either of them leaves both pointing at nothing: the pump then sees the new
        // text as already sent and never hands it to the radio. Called wherever the row changes
        // under them - one line, and it makes the whole arrangement safe against the next way
        // somebody finds to shorten it.
        private void KeepMarksInsideTheRow()
        {
            int length = (_box.Text ?? string.Empty).Length;

            if (_handedUpTo > length) _handedUpTo = length;
            if (_releasedUpTo > length) _releasedUpTo = length;
            if (_handedUpTo < 0) _handedUpTo = 0;
            if (_releasedUpTo < 0) _releasedUpTo = 0;
        }

        private void DropWhatTheRadioHasKeyed()
        {
            if (_inFlight.Count == 0) return;

            // NOT WHILE THERE IS MORE TO COME. Text sitting in the row that the radio has not been
            // given yet means the operator has added to this transmission - a macro pressed or a word
            // typed - and the quiet seconds that empty the row start again from the end of THAT.
            // Without this the check below could beat the next hand-over by one tick and empty the row
            // with the new text still standing on it.
            if ((_box.Text ?? string.Empty).Length > _handedUpTo) return;

            WatchTransmitState();

            // THE RADIO SAYS WHEN IT HAS FINISHED - it is asked whether it is back in receive, and
            // until it says so nothing moves, however long this program's own arithmetic thought the
            // keying would take. The arithmetic is a guess at a speed; this is the radio itself.
            // TOO SOON TO BE OVER. Not even a sixty-words-a-minute station could have finished this
            // yet, so whatever the radio says about being in receive, it has not sent the message.
            if (DateTime.UtcNow < _earliestDoneUtc) return;

            bool backInReceive = _txStoppedUtc != DateTime.MaxValue;

            // A radio that reports going ON air but never reports coming OFF it would hold the text
            // on screen for ever. So there is a ceiling: the time the message would take at five
            // words a minute. Nothing real is slower, so once that has passed it is over.
            if (!backInReceive && DateTime.UtcNow < _worstCaseDoneUtc) return;

            // AND THEN THE OPERATOR'S OWN SECONDS. Sending has ended; the text stays where it was
            // typed for as long as he asked for, so he can read back what just went out, and only
            // then drops to the record. That is what "Clear send line after sending ended" means.
            DateTime endedAt = backInReceive ? _txStoppedUtc : _worstCaseDoneUtc;
            if (DateTime.UtcNow < endedAt.AddSeconds(BreakSeconds())) return;

            bool moved = false;

            while (_inFlight.Count > 0)
            {
                var sent = _inFlight.Dequeue();
                string chunk = sent.Key;

                string text = _box.Text ?? string.Empty;

                // The space written in for a heard gap sits in front of the chunk and comes off with
                // it, though the radio was never given it.
                int drop = Math.Min(chunk.Length + (sent.Value ? 1 : 0), text.Length);

                int caret = _box.CaretIndex;
                _box.Text = text.Substring(drop);
                _droppedFromFront += CwRadio.ShownCells(text.Substring(0, drop));
                _frontOffset += CwRadio.SpeedOffset(text.Substring(0, drop));
                _box.CaretIndex = Math.Max(0, caret - drop);
                _handedUpTo = Math.Max(0, _handedUpTo - drop);
                _releasedUpTo = Math.Max(0, _releasedUpTo - drop);

                // The units of what just left go with it, or the sum would be measuring a row that is
                // no longer there and everything still on screen would come up already keyed.
                _unitsKeyed = Math.Max(0, _unitsKeyed - CwSendMonitorWindow.ComputeTotalUnits(text.Substring(0, drop)));

                if (sent.Value) _openLine += " ";
                _openLine += CwRadio.WithoutSpeedMarks(chunk);
                moved = true;
            }

            if (moved) RenderHistory();
        }

        // -- THE ROW NEVER RUNS OFF THE SIDE ------------------------------------------------------
        //
        // A row can now hold as many presses as the operator makes, and a single line that grows past
        // its box scrolls: what is being keyed slides left out of sight and he is left reading the
        // middle of his own transmission. So when it no longer fits, the row hands its OLDEST piece
        // down to the record and goes on doing that until it fits again. The text moves DOWNWARDS
        // instead of sideways, and what stays in front of him is what is going out now and what is
        // still to come.
        //
        // ONLY PIECES THE RADIO HAS FINISHED WITH. Nothing that has not been keyed ever leaves the row
        // - that is the whole rule this window works by - so a burst of presses that fills the row with
        // text still waiting to go out will scroll until the front of it has been sent. There is no way
        // round that: the alternative is throwing away something the operator asked to send.
        private void TrimRowToWidth()
        {
            if (_box == null || _box.ViewportWidth <= 0) return;

            bool moved = false;

            while (_box.ExtentWidth > _box.ViewportWidth && _inFlight.Count > 0)
            {
                string text = _box.Text ?? string.Empty;
                var sent = _inFlight.Peek();

                int drop = Math.Min(sent.Key.Length + (sent.Value ? 1 : 0), text.Length);
                if (drop <= 0) break;
                if (KeyedSoFar(text) < drop) break;   // still being sent: it stays where he can see it

                // WHILE THE ROW IS GLIDING, a piece leaves only once it has slid out of sight on the left.
                // Handing it down the moment it was keyed took two dozen letters off the front at once -
                // the whole line jumped, which was the very thing the glide is there to stop, and the
                // keying never got far enough along to reach the middle and start the glide at all.
                // Counting what has already gone this tick too: the glide takes those letters off its
                // offset only on the next frame, and without them a second piece still on the screen
                // was judged off it - two dozen letters vanished mid-row, found in the test window.
                if (_following && _charWidth > 0
                    && (_droppedFromFront + CwRadio.ShownCells(text.Substring(0, drop))) * _charWidth > _followOffset + 0.5) break;

                _inFlight.Dequeue();

                int caret = _box.CaretIndex;
                _box.Text = text.Substring(drop);
                _droppedFromFront += CwRadio.ShownCells(text.Substring(0, drop));
                _frontOffset += CwRadio.SpeedOffset(text.Substring(0, drop));
                _box.CaretIndex = Math.Max(0, caret - drop);
                _handedUpTo = Math.Max(0, _handedUpTo - drop);
                _releasedUpTo = Math.Max(0, _releasedUpTo - drop);
                _unitsKeyed = Math.Max(0, _unitsKeyed - CwSendMonitorWindow.ComputeTotalUnits(text.Substring(0, drop)));

                if (sent.Value) _openLine += " ";
                _openLine += CwRadio.WithoutSpeedMarks(sent.Key);
                moved = true;

                // The box has to be re-measured before the loop asks again whether it still overflows.
                _box.UpdateLayout();
            }

            if (!moved) return;

            // THE PICTURE AND THE SHIFT CHANGE TOGETHER, IN THIS SAME TICK. The drawn row used to be
            // repainted only on the next tick, 50 ms later, while the glide moved it at the very next
            // frame - so for a moment the old picture, still holding the piece just handed down, stood
            // shifted by that piece's width, and the whole row flicked left and back each time a piece
            // went into the record below. He saw it as a jump.
            RepaintSendLine();
            if (_following && _droppedFromFront > 0 && _charWidth > 0)
            {
                _followOffset = Math.Max(0, _followOffset - _droppedFromFront * _charWidth);
                _droppedFromFront = 0;
                _overlayShift.X = -_followOffset;
            }

            RenderHistory();
        }

        // -- AND WHAT IS GOING OUT STAYS IN SIGHT, GLIDING ----------------------------------------
        //
        // TrimRowToWidth cannot help a row that is too long with text NOT YET KEYED - it only hands
        // down what has gone. A long text pasted in is exactly that, and the box, being one line, then
        // scrolls to wherever the caret is: the END of the paste, a minute or more ahead of the radio.
        // What was being keyed sat off to the left, out of sight, and the row looked frozen - words
        // went out and nothing on it moved until the rest was short enough to fit. Found on the air,
        // sending the practice text for the decoder.
        //
        // So while text is going out and he is not typing, the row follows the keying. The colouring
        // walks along from the left as it always did; once it reaches the MIDDLE of the row, the row
        // starts to slide left under it, so the letter going out stays in the middle with what has
        // just gone on its left and what is coming on its right.
        //
        // SLIDING, NOT JUMPING. The first version moved half a row at a time, and he saw the line
        // vanish for a moment and come back somewhere else - "not very elegant". So the position is
        // worked out to a fraction of a letter from the keying clock, and on every frame the screen
        // draws, the row eases a little towards it. The drawn text is moved directly, in the same
        // frame, rather than waiting for the box to report that it has scrolled.
        //
        // The moment he types, the box goes back to following his caret; a few seconds after he stops,
        // it follows the keying again.
        private static readonly TimeSpan FollowKeyingAfterTyping = TimeSpan.FromSeconds(3);
        private const double GlideSeconds = 0.15;       // how quickly the row catches up: smooth, not lagging
        private DateTime _lastTypedUtc = DateTime.MinValue;
        private TranslateTransform _overlayShift;
        private bool _following;
        private bool _glideHooked;
        private double _followOffset;
        private double _charWidth;
        private int _droppedFromFront;                  // letters' widths taken off the front since the last frame
        private TimeSpan _lastFrame = TimeSpan.Zero;

        private bool ShouldFollowKeying()
        {
            if (_box == null || _box.ViewportWidth <= 0) return false;
            if (_inFlight.Count == 0) return false;                                 // nothing going out
            if (DateTime.UtcNow - _lastTypedUtc < FollowKeyingAfterTyping) return false;

            string text = _box.Text ?? string.Empty;
            bool overflowing = CwRadio.ShownCells(text) * CharWidth(text) > _box.ViewportWidth + 1;

            // ONCE GLIDING, IT GLIDES TO THE END. When the last pieces go down to the record, what is
            // left can suddenly fit the row - and stopping then let the box snap back to its own start,
            // a jump of half a row just as the transmission finished. Found by him on a window wider
            // than the one it was tested in. So a row that has slid along stays slid, and keeps the
            // letter going out in the middle until the row is emptied into the record.
            return overflowing || _following;
        }

        // Called on every tick of the pump. The glide is hooked to the screen's frames only while
        // there is something to follow, so an idle keyer costs nothing.
        private void KeepKeyingInSight()
        {
            bool follow = ShouldFollowKeying();
            if (follow && !_glideHooked)
            {
                _lastFrame = TimeSpan.Zero;
                CompositionTarget.Rendering += GlideWithTheKeying;
                _glideHooked = true;
            }
            else if (!follow && _glideHooked)
            {
                StopGliding();
            }
        }

        private void StopGliding()
        {
            if (_glideHooked) CompositionTarget.Rendering -= GlideWithTheKeying;
            _glideHooked = false;
            _following = false;
            _droppedFromFront = 0;
            if (_overlayShift != null && _box != null) _overlayShift.X = -_box.HorizontalOffset;
            if (_box != null)
                _box.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "TextBrush");
        }

        private void GlideWithTheKeying(object sender, EventArgs e)
        {
            try
            {
                // Rendering can be raised more than once for one frame; only a new frame moves the row.
                var frame = e as RenderingEventArgs;
                double seconds = 1.0 / 60;
                if (frame != null)
                {
                    if (frame.RenderingTime == _lastFrame) return;
                    if (_lastFrame != TimeSpan.Zero) seconds = (frame.RenderingTime - _lastFrame).TotalSeconds;
                    _lastFrame = frame.RenderingTime;
                }

                if (!ShouldFollowKeying()) { StopGliding(); return; }

                string text = _box.Text ?? string.Empty;
                double width = CharWidth(text);
                if (width <= 0) return;

                bool starting = !_following;
                if (starting)
                {
                    _following = true;
                    _followOffset = _box.HorizontalOffset;
                    _droppedFromFront = 0;

                    // The box cannot scroll as far as the drawn text now goes, so its caret would stand
                    // a little off from the letters; it is hidden while the row glides.
                    _box.CaretBrush = Brushes.Transparent;
                }

                // Letters handed down to the record have come off the front of the row: move by the
                // same amount, so everything still on it stays exactly where it was on the screen.
                if (_droppedFromFront > 0)
                {
                    _followOffset -= _droppedFromFront * width;
                    _droppedFromFront = 0;
                }

                // As far as the LAST letter reaching the middle, not the last letter reaching the right
                // edge: near the end the row empties from the right like a prompter, instead of the
                // letter going out drifting from the middle to the far end.
                double furthest = Math.Max(0, CwRadio.ShownCells(text) * width - _box.ViewportWidth / 2);
                double wanted = KeyedPosition(text) * width - _box.ViewportWidth / 2;
                wanted = Math.Max(0, Math.Min(furthest, wanted));

                // Far away - just after a paste the box sits at the end - go straight there. Close by,
                // ease towards it.
                // Starting - just after a paste, with the box sitting at the far end - it goes straight
                // to where it belongs rather than sliding across the whole text to get there.
                if (starting || Math.Abs(wanted - _followOffset) > _box.ViewportWidth) _followOffset = wanted;
                else _followOffset += (wanted - _followOffset) * (1 - Math.Exp(-Math.Max(0, seconds) / GlideSeconds));
                if (_followOffset < 0) _followOffset = 0;

                _overlayShift.X = -_followOffset;
                if (Math.Abs(_box.HorizontalOffset - _followOffset) > 0.5) _box.ScrollToHorizontalOffset(_followOffset);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); StopGliding(); }
        }

        // Consolas: every letter is the same width (a sign counts as four, see CwRadio.ShownCells), so it is measured once.
        private double CharWidth(string text)
        {
            if (_charWidth > 0 || _box == null || text.Length == 0) return _charWidth;

            Rect first = _box.GetRectFromCharacterIndex(0);
            Rect last = _box.GetRectFromCharacterIndex(text.Length);
            if (first.IsEmpty || last.IsEmpty) return 0;

            double w = (last.X - first.X) / CwRadio.ShownCells(text);
            if (w > 0) _charWidth = w;
            return _charWidth;
        }

        // Where the keying has got to, in letters' widths, WITH the fraction of the letter going out now - the
        // same running total KeyedSoFar counts whole letters from. The fraction is what lets it glide.
        private double KeyedPosition(string text)
        {
            if (text.Length == 0 || _handedUpTo <= 0) return 0;

            int limit = Math.Min(_handedUpTo, text.Length);
            var cumulative = CwSendMonitorWindow.CumulativeUnits(text.Substring(0, limit));

            int cells = 0;
            for (int i = 0; i < limit; i++)
            {
                double startsAt = i == 0 ? 0 : cumulative[i - 1];
                double endsAt = cumulative[i];
                int wide = CwRadio.ShownCells(text[i]);
                if (_unitsKeyed < endsAt)
                    return cells + wide * (endsAt > startsAt ? Math.Max(0, (_unitsKeyed - startsAt) / (endsAt - startsAt)) : 0);
                cells += wide;
            }

            return cells;
        }

        // The radio has stopped and stayed stopped for as long as the operator asked for. The line
        // being added to is finished with: it drops into the list of finished ones at the top, which
        // pushes everything already there one row further down, and the next thing sent starts fresh.
        private void FinishLineIfSilent()
        {
            if (_openLine.Length == 0) return;

            int seconds = BreakSeconds();
            if (seconds <= 0) return;                       // nought: the line runs on for ever

            WatchTransmitState();

            // THE COUNT STARTS WHEN THE RADIO ACTUALLY STOPS KEYING, which is a thing the radio can
            // be asked. It used to start from _radioBusyUntil - the program's ESTIMATE of when the
            // keying would end - and that estimate runs long: the speed behind it defaults to 20 wpm
            // and is only ever corrected by the canned F-key messages, never by this window, so a
            // radio keying at 25 or 30 left the estimate seconds adrift and three seconds became six.
            // The estimate is still the fallback, for a radio that will not say whether it is keying.
            DateTime silentSince;

            if (_txStoppedUtc != DateTime.MaxValue && _txSeenThisSend)
            {
                // The radio said so itself: this is the moment it stopped keying.
                silentSince = _txStoppedUtc;
            }
            else if (_txSeenThisSend && DateTime.UtcNow < _worstCaseDoneUtc)
            {
                // It says it is still keying and even the slowest possible station would not have
                // finished yet, so it is taken at its word.
                return;
            }
            else
            {
                // NO USABLE READING, so the ORDINARY estimate decides - the one worked out at the
                // speed the radio is believed to be keying at.
                //
                // NOT the five-words-a-minute ceiling. That ceiling exists so text is never taken off
                // the screen early, and being generous costs nothing there. Here it would be added to
                // the operator's own three seconds and make the wait thirteen - which is why every
                // message ran on into the same blue line instead of pushing it down.
                silentSince = _radioBusyUntil;
            }

            if (DateTime.UtcNow < silentSince.AddSeconds(seconds)) return;

            FinishLineNow();
        }

        // Reads the radio's transmit state, no oftener than TxAskEvery, and remembers the moment it
        // last went from keying to not. MaxValue means "keying now, or never seen keying" - either
        // way the count above has not started.
        private void WatchTransmitState()
        {
            if (_isTransmitting == null) return;
            if (DateTime.UtcNow - _txAskedUtc < TxAskEvery) return;
            _txAskedUtc = DateTime.UtcNow;

            bool keying;
            try { keying = _isTransmitting(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return; }

            if (keying)
            {
                if (!_txSeenThisSend) _txStartedUtc = DateTime.UtcNow;
                _txSeenThisSend = true;
                _txStoppedUtc = DateTime.MaxValue;
            }
            else if (_txSeenThisSend && _txStoppedUtc == DateTime.MaxValue)
            {
                // Seen on air, and now off it: THIS is the moment the message ended.
                _txStoppedUtc = DateTime.UtcNow;
                LearnSpeedFromThisSend();

                // AND THE SPEED IS ASKED FOR HERE, at the end of the transmission rather than at the
                // end of the tidying that follows it. The knob can be turned while a message is going
                // out - the readout cannot follow it then, because the question would be competing
                // with the text for the same wire - so the first thing done once the wire is free is
                // to ask. Waiting for the row to empty and the line to drop into the record below
                // would have left the number stale for seconds after the radio was already back in
                // receive.
                _askSpeedNow = true;
            }
        }

        // THE SEND LINE HOLDS THE NEWEST MESSAGE AND NOTHING ELSE. When a new one is pressed while
        // the last is still sitting there waiting out its few seconds, the old one does not wait any
        // longer: it goes down to the record at once, so the line the operator is looking at is
        // always the thing he has just sent.
        private void FlushHandedText()
        {
            bool moved = false;

            while (_inFlight.Count > 0)
            {
                var sent = _inFlight.Dequeue();
                string chunk = sent.Key;

                string text = _box.Text ?? string.Empty;
                int drop = Math.Min(chunk.Length + (sent.Value ? 1 : 0), text.Length);

                _box.Text = text.Substring(drop);
                _droppedFromFront += CwRadio.ShownCells(text.Substring(0, drop));
                _frontOffset += CwRadio.SpeedOffset(text.Substring(0, drop));
                _handedUpTo = Math.Max(0, _handedUpTo - drop);
                _releasedUpTo = Math.Max(0, _releasedUpTo - drop);

                // The units of what just left go with it, or the sum would be measuring a row that is
                // no longer there and everything still on screen would come up already keyed.
                _unitsKeyed = Math.Max(0, _unitsKeyed - CwSendMonitorWindow.ComputeTotalUnits(text.Substring(0, drop)));

                if (sent.Value) _openLine += " ";
                _openLine += CwRadio.WithoutSpeedMarks(chunk);
                moved = true;
            }

            if (moved) RenderHistory();
        }

        // HOW FAST THE RADIO REALLY KEYS, worked out from what just happened rather than assumed.
        // The message is a known number of Morse units and the radio was on air for a known number of
        // seconds; one divided by the other is the speed. The keyer used to take no part in this - only
        // the canned Msg buttons did - so a station that never pressed one was timed at the default
        // twenty for ever, and every judgement resting on that ran wrong in the same direction.
        private void LearnSpeedFromThisSend()
        {
            double units = _unitsThisSend;
            _unitsThisSend = 0;

            bool mixed = _speedMarksSent;
            _speedMarksSent = false;
            if (mixed || _learnWpm == null || units <= 0) return;
            if (_txStartedUtc == DateTime.MinValue || _txStoppedUtc == DateTime.MaxValue) return;

            double seconds = (_txStoppedUtc - _txStartedUtc).TotalSeconds;
            // A SHORT TRANSMISSION MEASURES NOTHING USEFUL. The transmit state is polled a few times
            // a second, so a two-tenths error sits on every reading; on a message lasting half a
            // second that is a fifth of the answer, and the speed on screen jumped about even though
            // the radio had not been touched. Below a second, the reading is thrown away.
            if (seconds < 1.0) return;

            try { _learnWpm(units * 1.2 / seconds); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE MESSAGE GOES BLUE AS IT IS KEYED, a character at a time, the same way the sending
        // monitor walks the canned messages. The radio cannot be asked which character it is on, so it
        // is worked out from the clock: how long it has been transmitting, at the speed it has been
        // measured keying, in Morse units - and units are what the timing is built on throughout.
        //
        // Only once that speed has actually been MEASURED. Running this off the default twenty would
        // paint the line at a speed the radio is not sending at, and a cursor that is confidently in
        // the wrong place is worse than no cursor.
        private void RepaintSendLine()
        {
            if (_sendOverlay == null) return;

            string text = _box.Text ?? string.Empty;
            int keyed = KeyedSoFar(text);

            // NOTHING HAS MOVED, SO NOTHING IS REDRAWN. This ran twenty times a second for as long as
            // the window was open - clearing the line and building its words again with nothing typed
            // and nothing being keyed - and every one of those made WPF measure and paint the whole
            // window. The two things the line is made of are the text and how much of it has been
            // keyed; while both stand still, so does the line.
            //
            // A colour change does not need us: the unsent half holds a DynamicResource, so it follows
            // the theme wherever the paint below happened to leave it.
            if (text == _paintedText && keyed == _paintedKeyed) return;
            _paintedText = text;
            _paintedKeyed = keyed;

            _sendOverlay.Inlines.Clear();

            if (keyed > 0)
            {
                _sendOverlay.Inlines.Add(new Run(CwRadio.ShownInBox(text.Substring(0, keyed))) { Foreground = SentBrush });
            }

            if (keyed < text.Length)
            {
                var pending = new Run(CwRadio.ShownInBox(text.Substring(keyed)));
                pending.SetResourceReference(TextElement.ForegroundProperty, "TextBrush");
                _sendOverlay.Inlines.Add(pending);
            }
        }

        // -- HOW MUCH OF THE ROW HAS BEEN KEYED --------------------------------------------------
        //
        // WRITTEN FRESH on a fact this program did not have until today: the radio's OWN keying speed,
        // asked of it rather than timed and guessed at (see the WPM readout on the bar). With the speed
        // known exactly, how far the keying has got is a running sum - so many units of Morse per
        // second - and the only thing that has to be right is WHEN to count.
        //
        // THE SUM ONLY RUNS WHILE THE RADIO IS ON AIR. That is the whole idea, and it is the one thing
        // every earlier version got wrong. They measured from the moment a transmission began and
        // divided the elapsed time by the speed, which counted every silence as keying - the gap between
        // one chunk and the next, the gap between one button and the next - so the colour ran ahead of
        // the radio and had to be patched wherever it showed. Silence adds nothing here, so there is
        // nothing to patch.
        //
        // AND NEVER PAST WHAT THE RADIO HAS BEEN GIVEN. The sum is capped at the units of the text
        // actually handed over, so a radio slower than it claims cannot colour in what it has not yet
        // been sent.
        private double _unitsKeyed;
        private DateTime _keyClockUtc = DateTime.MinValue;
        private bool _onAir;
        private DateTime _onAirAskedUtc = DateTime.MinValue;

        private void AdvanceKeyingClock()
        {
            DateTime now = DateTime.UtcNow;
            DateTime since = _keyClockUtc == DateTime.MinValue ? now : _keyClockUtc;
            _keyClockUtc = now;

            if (_isTransmitting != null && now - _onAirAskedUtc >= TxAskEvery)
            {
                _onAirAskedUtc = now;
                try { _onAir = _isTransmitting(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); _onAir = false; }
            }

            if (!_onAir) return;

            double seconds = (now - since).TotalSeconds;
            if (seconds <= 0) return;

            string row = _box.Text ?? string.Empty;
            _unitsKeyed += seconds * Math.Max(5, KeyingWpm() + SpeedOffsetAt(row, KeyedSoFar(row))) / 1.2;

            double handed = CwSendMonitorWindow.ComputeTotalUnits(HandedText());
            if (_unitsKeyed > handed) _unitsKeyed = handed;
        }

        // The radio's own number where it will give one - the readout on this bar IS its answer - and
        // the timed estimate only for a radio that will not say.
        private double KeyingWpm()
        {
            if (_wpm > 0) return _wpm;

            double wpm = 20.0;
            try { if (_currentWpm != null) wpm = _currentWpm(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return wpm < 5 ? 5 : wpm;
        }

        // What of the row the radio has actually been handed. Everything after this is still ours.
        private string HandedText()
        {
            string text = _box.Text ?? string.Empty;
            int limit = Math.Min(_handedUpTo, text.Length);

            return limit <= 0 ? string.Empty : text.Substring(0, limit);
        }

        // The units already keyed, read back as a number of characters. The same running total the
        // sending monitor walks, so the two agree character for character - and it counts the gaps
        // BETWEEN letters rather than charging one to each.
        private int KeyedSoFar(string text)
        {
            if (text.Length == 0 || _handedUpTo <= 0) return 0;

            int limit = Math.Min(_handedUpTo, text.Length);
            var cumulative = CwSendMonitorWindow.CumulativeUnits(text.Substring(0, limit));

            // AS EACH CHARACTER STARTS, not when it has finished. Comparing against the END of a
            // character meant the operator heard it go out and only then saw it turn blue - a whole
            // character behind the radio, every character. What is measured now is the point the
            // keying has REACHED, so the colour arrives with the sound instead of after it.
            for (int i = 0; i < limit; i++)
            {
                double startsAt = i == 0 ? 0 : cumulative[i - 1];
                if (startsAt > _unitsKeyed) return i;
            }

            return limit;
        }

        // A BUTTON THAT CANNOT BE SENT IS DIMMED. Its text asks for something that is not there - most
        // often ! with no callsign yet in the entry form - and dimming says so before it is pressed
        // rather than after.
        //
        // DIMMED, NOT DISABLED. A disabled button in WPF receives no mouse at all, so it could not be
        // right-clicked to edit either, and a button that cannot be used OR changed is a dead end.
        // The Msg buttons on the main window are dimmed for the same reason.
        // A STRAIGHT KEY, SIDE ON: base, upright, lever arm, contact post, knob. The same drawing as
        // the one on the View menu item, so the window and the way in to it are plainly the same
        // thing. Drawn rather than fetched - five shapes, and no licence to carry.
        private static UIElement BuildStraightKeyIcon()
        {
            // 2 from the keep-on-top arrow, not 10 (his request, 2026-12-03): the key and the name beside it
            // move left with it, so the name is not cut off by the Gen / Run / S&P switch.
            return BuildStraightKeyIcon(false, new Thickness(2, 0, 0, 0));
        }

        // THE SAME KEY IN TWO PLACES: this window's title bar and the lite keyer on the main window's
        // menu row. Black on the cyan title bar, which is one colour in every scheme; on the menu row
        // there is no such promise, so it takes the theme's own text colour and stays visible in both.
        internal static UIElement BuildStraightKeyIcon(bool themed, Thickness margin)
        {
            // Transparent rather than empty, so the whole square takes the mouse and not only the shapes.
            var canvas = new Canvas { Width = 24, Height = 24, Background = Brushes.Transparent };

            canvas.Children.Add(Piece(2, 18.5, 20, 3, 1.2, themed));      // base
            canvas.Children.Add(Piece(15.2, 11, 2.6, 7.5, 0, themed));    // upright at the back
            canvas.Children.Add(Piece(6.6, 12.8, 1.8, 5.7, 0, themed));   // contact post under the knob

            // THE LEVER AND KNOB MOVE TOGETHER: pressed, they tip down about the upright, as a real key does.
            var lever = new Canvas { Width = 24, Height = 24 };
            lever.Children.Add(Piece(4.5, 10.4, 14, 2.4, 1.2, themed));   // lever arm

            var knob = new System.Windows.Shapes.Ellipse
            {
                Width = 7.8,
                Height = 5,
                Fill = Brushes.Black
            };
            if (themed) knob.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextBrush");
            Canvas.SetLeft(knob, 3.6);
            Canvas.SetTop(knob, 6.2);
            lever.Children.Add(knob);

            var tip = new RotateTransform(0, 16.5, 11.6);
            lever.RenderTransform = tip;
            canvas.Children.Add(lever);

            // 23: in its box (edge 1 + padding 2 each side) the key is 29 high, the height of the
            // CQ / ANS pill beside it on the bar - 16-point text 21.3 + padding 3 + 3 + edge 1 + 1
            // (his request, 2026-11-26). The same size in the keyer window's bar (TitleBarHeight).
            return new Viewbox
            {
                Width = HandKeyDrawing,
                Height = HandKeyDrawing,
                Margin = margin,
                VerticalAlignment = VerticalAlignment.Center,
                Child = canvas,
                Tag = tip
            };
        }

        // THE ICON IS A KEY (his request, 2026-11-26): left button down on it keys the radio, up lets
        // it go - his straight key, under the mouse. Both answers are asked at the moment of the press,
        // so a change of radio or of "CW via" is seen at once. down() says whether the line really went
        // down; when it did not, nothing moves and nothing is held.
        //
        // AND IT LOOKS LIKE A KEY TO PRESS (his request, 2026-11-26): the drawing sits in a small
        // rounded box with a light red face, darker red while held - red because it transmits. The
        // colours are fixed, not the theme's, so the black drawing reads on it in every scheme.
        // The icon's own margin moves out onto the box. Returns the box: that is what goes on the bar.
        private static readonly Brush HandKeyFace = FrozenBrush(Color.FromRgb(0xFF, 0xCC, 0xCC));
        private static readonly Brush HandKeyFaceDown = FrozenBrush(Color.FromRgb(0xF0, 0x80, 0x80));
        private static readonly Brush HandKeyEdge = FrozenBrush(Color.FromRgb(0xA0, 0x30, 0x30));

        private static Brush FrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        // The keyer window's own title bar - see BuildTitleBar.
        private const double TitleBarHeight = 40;

        // Box edge 1 + padding 2 on each side of the drawing.
        internal const double HandKeyDrawing = 23;
        internal const double HandKeyWidth = 1 + 2 + HandKeyDrawing + 2 + 1;

        internal static FrameworkElement MakeHandKey(FrameworkElement icon, Func<bool> down, Action up)
        {
            var tip = icon.Tag as RotateTransform;
            bool held = false;

            var box = new Border
            {
                Background = HandKeyFace,
                BorderBrush = HandKeyEdge,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(2),
                Margin = icon.Margin,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = icon.ToolTip
            };
            icon.Margin = new Thickness(0);
            icon.ClearValue(FrameworkElement.ToolTipProperty);
            box.Child = icon;

            Action letGo = () =>
            {
                if (!held) return;
                held = false;
                if (tip != null) tip.Angle = 0;
                box.Background = HandKeyFace;
                try { up(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            };

            icon = box;
            icon.Cursor = Cursors.Hand;

            icon.MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;       // not a drag of the bar, not a click through to it
                if (held) return;
                bool keyed = false;
                try { keyed = down(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                if (!keyed) return;
                held = true;
                if (tip != null) tip.Angle = -7;
                box.Background = HandKeyFaceDown;
                icon.CaptureMouse();    // up anywhere - even off the icon - still lets go
            };

            icon.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                letGo();
                if (icon.IsMouseCaptured) icon.ReleaseMouseCapture();
            };

            // The capture lost any other way - Alt+Tab, a window coming up over it - lets go too.
            icon.LostMouseCapture += (s, e) => letGo();
            return box;
        }

        private static System.Windows.Shapes.Rectangle Piece(double left, double top, double width, double height, double radius, bool themed = false)
        {
            var piece = new System.Windows.Shapes.Rectangle
            {
                Width = width,
                Height = height,
                RadiusX = radius,
                RadiusY = radius,
                Fill = Brushes.Black
            };
            if (themed) piece.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextBrush");
            Canvas.SetLeft(piece, left);
            Canvas.SetTop(piece, top);
            return piece;
        }

        private void RefreshButtonAvailability()
        {
            if (DateTime.UtcNow - _availabilityAskedUtc < AvailabilityEvery) return;
            _availabilityAskedUtc = DateTime.UtcNow;

            for (int i = 0; i < ButtonCount; i++)
            {
                var button = _buttons[i];
                if (button == null) continue;

                string text = _buttonTexts[i] ?? string.Empty;
                bool usable = true;

                // The missing-macro-checker used to turn this whole method back at the door, which
                // would now take the block's dimming with it - so it is asked here, where only its
                // own question depends on it.
                if (_macroProblem != null && text.Trim().Length > 0)
                {
                    try { usable = _macroProblem(text) == null; }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }

                // Dimmed for either reason - the macro cannot be sent, or nothing can be sent at all
                // (no keyable radio, or the radio is not in CW). One hand on this property: an
                // earlier version had the block dim them and this line brighten them straight back.
                double wanted = usable && !_cannotKey ? 1.0 : 0.5;
                if (button.Opacity != wanted) button.Opacity = wanted;
            }

            PaintCqButton();
        }

        // THE CQ BUTTON GOES RED WHEN IT WILL NOT CALL. Pressing it on a frequency it has not called on
        // asks the question instead, and a button that does something other than what it says has to
        // say so BEFORE it is pressed - after is too late, the question is already going out. Red beats
        // the green ESM light on the same button: what the button will do matters more than whose turn
        // it is, and the two never disagree for long anyway.
        //
        // ASKED ONCE A SECOND, not on every tick: it is a question that leaves the program for the
        // radio's frequency, and the answer cannot change faster than a hand can turn the dial.
        internal static readonly Brush QrlWarningBrush = MakeQrlWarningBrush();   // also the CW Macros window's QRL? box

        // The name the first keycap is wearing at this moment, so PaintCqButton can tell whether the
        // face still says what it should. Empty means it is wearing its ordinary name.
        private string _qrlNameShown = string.Empty;
        private bool? _qrlTipFor;   // the red state the CQ key's tip was last put on for - see PaintCqButton
        private DateTime _qrlCheckedUtc = DateTime.MinValue;
        private bool _qrlNext;

        private static Brush MakeQrlWarningBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xFF, 0x6E, 0x6E));
            brush.Freeze();
            return brush;
        }

        // THE FRESHEST ANSWER THE ONCE-A-SECOND RULE ALLOWS, and BOTH painters ask through here.
        // ShowEsmNext used to read _qrlNext without ever having caused it to be worked out, and on a
        // window that has only just opened that flag is still at its default false - so ESM lit the CQ
        // green, and the first pump tick a moment later turned it red. The button changed colour by
        // itself while the operator watched the window come up. Now whoever asks first settles it.
        private void RefreshQrlNext()
        {
            if (DateTime.UtcNow - _qrlCheckedUtc < TimeSpan.FromSeconds(1)) return;
            _qrlCheckedUtc = DateTime.UtcNow;
            _qrlNext = ShouldAskQrl();
        }

        private void PaintCqButton()
        {
            var button = _buttons.Length > 0 ? _buttons[0] : null;
            if (button == null) return;

            RefreshQrlNext();

            // THE FACE IS DRAWN AGAIN WHEN THE NAME IT SHOULD WEAR HAS CHANGED - which is not the same
            // as when the STATE has changed, and that was the fault: the name was edited on the main
            // window's own CQ button while this one was already red, so the state never turned over
            // and this window went on wearing the old name until something else redrew it.
            //
            // Comparing the name itself covers every way it can change: the state turning over, the
            // words edited in either window, or the name taken away again. And it costs nothing while
            // nothing has changed, which matters - this runs once a second for as long as the window
            // is open.
            string wantedName = _qrlNext ? QrlLabel() : string.Empty;

            if (!string.Equals(wantedName, _qrlNameShown, StringComparison.Ordinal))
            {
                _qrlNameShown = wantedName;
                RefreshButtonFace(0);
            }

            // THE TIP IS NEVER CLEARED (his screenshot, 2026-12-01: the CQ key alone had no tip). It is
            // built again as it opens (ToolTipOpening, where the buttons are made), but WPF only raises that
            // for a button that HAS a tip - cleared once the red state ended, it never opened again. The
            // same builder says "Sends QRL? ..." first while the next press would ask.
            // Only when it has none or the red state turned over - this runs once a second, and putting a
            // new tip on a button whose tip is open would shut it under the mouse.
            if (button.ToolTip == null || _qrlTipFor != _qrlNext)
            {
                _qrlTipFor = _qrlNext;
                button.ToolTip = BuildButtonTooltip(0);
            }

            if (_repeatingKey == 0) return;   // orange while it repeats

            if (_qrlNext)
            {
                button.Background = QrlWarningBrush;
                PaintKeyWriting(0);
                return;
            }

            // Back to what it wore before the red - ONLY when it was red. This runs once a second, and clearing
            // every time took away the key's own colour (MacroColors) and the set colour a second after they
            // were put on (2026-12-03). Its own / set colour back on, then the writing to match.
            if (ReferenceEquals(button.Background, QrlWarningBrush))
            {
                button.ClearValue(BackgroundProperty);
                PaintSetKey(0);
            }
        }

        private void RefreshTitle()
        {
            if (_titleText == null || _currentWpm == null) return;

            // ONE SPEED ON THIS BAR, NOT TWO. The measured figure was shown on the left while the one
            // the operator sets sat on the right, and they disagreed - he set 30 and the left still
            // read 23, which reads as the program contradicting itself. Where the speed can be
            // COMMANDED the commanded number is the truth and the measurement has nothing to add, so
            // the title stays plain and the number lives in the readout he turns.
            if (_wpmText != null)
            {
                if (_shownWpm == -1) return;
                _shownWpm = -1;
                _titleText.Inlines.Clear();
                _titleText.Inlines.Add(new Run("CW Keyer") { Foreground = Brushes.Black });
                return;
            }

            // NOTHING UNTIL THERE IS SOMETHING TO SAY. At startup the speed is the default the program
            // was built with, not the radio's - so the title carries no number at all until a real
            // transmission has been timed.
            bool measured = false;
            try { measured = _wpmMeasured == null || _wpmMeasured(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            if (!measured)
            {
                if (_shownWpm == -1) return;
                _shownWpm = -1;
                _titleText.Inlines.Clear();
                _titleText.Inlines.Add(new Run("CW Keyer") { Foreground = Brushes.Black });
                return;
            }

            double wpm;
            try { wpm = _currentWpm(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return; }

            int shown = (int)Math.Round(wpm);
            if (shown == _shownWpm) return;

            _shownWpm = shown;

            // Bigger than the title beside it and in the same blue as the sent text, because it is a
            // reading the operator glances at mid-QSO - not a caption.
            _titleText.Inlines.Clear();
            _titleText.Inlines.Add(new Run("CW Keyer      ") { Foreground = Brushes.Black });
            _titleText.Inlines.Add(new Run(shown + " WPM") { FontSize = 20, Foreground = SentBrush });
        }

        // Puts the line being added to at the top of the finished ones and starts a new one, with no
        // reference to the clock. FinishLineIfSilent is this, once the radio has been quiet long
        // enough; a button press calls it outright.
        private void FinishLineNow()
        {
            if (_openLine.Length == 0) return;

            _finishedLines.Insert(0, _openLine);
            if (_finishedLines.Count > MaxFinishedLines) _finishedLines.RemoveRange(MaxFinishedLines, _finishedLines.Count - MaxFinishedLines);

            _openLine = string.Empty;
            RenderHistory();
        }

        // The open line on top, the finished ones under it, newest first. Redrawn whole rather than
        // appended to, because a line being finished moves every row on the screen.
        private void RenderHistory()
        {
            var text = new StringBuilder();

            // NOTHING IS WRITTEN FOR A LINE THAT HAS NOT STARTED. Between one transmission and the
            // next the open line is empty, and writing it anyway left a blank row at the top of the
            // list, pushing everything down a row before there was anything to push it for. The row
            // appears when there is something to put in it.
            if (_openLine.Length > 0) text.Append(_openLine);

            foreach (string line in _finishedLines)
            {
                if (text.Length > 0) text.Append('\n');
                text.Append(line);
            }

            _history.Text = CwRadio.ShownSigns(text.ToString());

            // Home, not End: the newest line is the top one, and that is the one to keep in view.
            _history.ScrollToHome();
        }

        // Escape: the radio stops and the backlog is thrown away. WHAT HAS ALREADY GONE STAYS in the
        // row below - it was sent, and a record that quietly loses the last thing it sent is worse
        // than no record at all.
        // Something handed to the radio (or the port) and not yet over - for Esc in the main window, which
        // stops this window's sending too (2026-12-03).
        internal bool IsSending
        {
            get
            {
                DateTime now = DateTime.UtcNow;
                return _inFlight.Count > 0 || now < _radioBusyUntil || now < _worstCaseDoneUtc;
            }
        }

        // STILL BEING KEYED, judged as tightly as the radio allows - for a CQ that repeats (2026-12-20).
        // IsSending above errs long: it goes by five words a minute and by the seconds the row stays on show.
        internal bool StillKeying
        {
            get
            {
                string row = _box.Text ?? string.Empty;
                int released = HoldForEnter ? Math.Min(_releasedUpTo, row.Length) : row.Length;
                if (released > _handedUpTo) return true;               // not all given to the radio yet

                WatchTransmitState();
                DateTime now = DateTime.UtcNow;
                if (now < _earliestDoneUtc) return true;
                if (_txStoppedUtc == DateTime.MaxValue) return now < _worstCaseDoneUtc;

                // Break-in drops the transmit flag between words too: the silence has to be longer than that,
                // and while the count says there is more to come, longer still.
                double silent = (now - _txStoppedUtc).TotalSeconds;
                double wordGap = CwSendMonitorWindow.WordGapUnits * 1.2 / Math.Max(5, KeyingWpm());
                return silent < wordGap * 1.5 || (now < _radioBusyUntil && silent < 2);
            }
        }

        /// <summary>The radio has said it was transmitting since the last text was handed to it.</summary>
        internal bool SawTransmit { get { return _txSeenThisSend; } }

        internal void StopSendingNow()
        {
            StopEverything();
        }

        private void StopEverything()
        {
            try { if (_stopSending != null) _stopSending(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            _radioBusyUntil = DateTime.MinValue;
            _worstCaseDoneUtc = DateTime.MinValue;
            _earliestDoneUtc = DateTime.MinValue;
            _unitsThisSend = 0;
            _inFlight.Clear();
            _handedUpTo = 0;
            _releasedUpTo = 0;
            _unitsKeyed = 0;
            _frontOffset = 0;
            _speedMarksSent = false;
            TellSpeed(0);
            _box.Text = string.Empty;

            // AND THE TRANSMIT CLOCK, which used to be left standing. Stopping mid-message leaves the
            // radio recorded as still keying, and nothing polls it again while the keyer sits idle
            // (FinishLineIfSilent gives up before the poll when there is no open line). So the NEXT
            // message was timed from the moment the ABANDONED one started - its own units over
            // seconds that included all the dead time between - and the speed came out too slow.
            // Above five words a minute that wrong answer is accepted, and it drags the learned speed
            // down and marks it as measured.
            _txSeenThisSend = false;
            _txStoppedUtc = DateTime.MaxValue;
            _txStartedUtc = DateTime.MinValue;
        }

        // How many rows of sent text are on show. Read from the setting every time rather than kept in
        // a field, so a change at the gear takes hold at once.
        // How long the radio must stay silent before the line being added to is finished with.
        private static int BreakSeconds()
        {
            try
            {
                int seconds = Properties.Settings.Default.CwKeyboardBreakSeconds;
                return seconds < 0 ? 0 : seconds;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 3; }
        }

        private static int HistoryRows()
        {
            try
            {
                int rows = Properties.Settings.Default.CwKeyboardHistoryRows;
                if (rows < 1) rows = 1;
                if (rows > 5) rows = 5;
                return rows;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 3; }
        }

        // MinLines and MaxLines together fix the row to exactly that many lines of its own font, which
        // is the one measurement that stays right when the font or the theme changes under it.
        private void ApplyHistoryRows()
        {
            int rows = HistoryRows();
            _history.MinLines = rows;
            _history.MaxLines = rows;
            _history.ScrollToHome();

            LockMinimumHeight();
        }

        // THE WINDOW CANNOT BE SHRUNK PAST ITS OWN CONTENTS. Dragging the bottom edge up hid the eight
        // buttons entirely - the window still had them, there was simply nowhere for them to be drawn.
        // The floor is whatever the rows currently need, so it rises and falls with the history row
        // count set at the gear instead of being a number written down once.
        // AS NARROW AS THE BAR, AND NO NARROWER. The width is the operator's to drag, but the bar now
        // carries the name, the three ESM choices, the two send choices, the speed, the gear and the X -
        // and dragged past what those need they start losing their words. It is MEASURED rather than
        // written down: another item on the bar one day, or a wider system font, moves this by itself.
        private Border _titleBar;

        private void LockMinimumWidth()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (_titleBar == null) return;

                    _titleBar.Measure(new Size(double.PositiveInfinity, _titleBar.Height));
                    double wanted = _titleBar.DesiredSize.Width;
                    if (wanted <= 0) return;

                    // The window's frame is a few pixels wider than what it holds.
                    MinWidth = wanted + 16;
                    if (Width < MinWidth) Width = MinWidth;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private void LockMinimumHeight()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    MinHeight = 0;
                    SizeToContent = SizeToContent.Height;
                    UpdateLayout();
                    if (ActualHeight > 0) MinHeight = ActualHeight;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // Two rows of four. One row of eight would need close to eight hundred pixels to show eight
        // characters a button, which is half again as wide as this window wants to be.
        private UniformGrid BuildButtons(FontFamily typeface)
        {
            var grid = new UniformGrid
            {
                // TWO ROWS OF SIX. The window keeps the height it always had; what it costs is face
                // width - six across the same 560 is about 85 pixels a button instead of 125, so a
                // longer text runs into its ellipsis sooner. The tooltip still shows the whole thing.
                Rows = 2,
                Columns = 6,
                Margin = new Thickness(7, 0, 7, 7)
            };

            for (int i = 0; i < ButtonCount; i++)
            {
                int number = i;

                var button = new Button
                {
                    // The same cyan keycap the CW message buttons wear, so the two sets of CW
                    // buttons in front of the operator look like the same kind of thing. Its own
                    // font size is 11, which is far too small here, so that one setter is overridden.
                    Style = Application.Current.Resources["MsgButtonCwStyle"] as Style,
                    FontSize = 16,
                    FontFamily = typeface,
                    Height = 35,
                    Margin = new Thickness(3),
                    Padding = new Thickness(2, 0, 2, 0),

                    // Stretch, not centre: the text block has to be handed the whole width before it
                    // can work out how much of the message fits and where to put the ellipsis.
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                };

                button.Click += (s, e) => SendButton(number);

                // Right-click edits, exactly as it does on the four Msg buttons. Handled here so the
                // click does not also go looking for a context menu that does not exist.
                // SINCE 2026-12-01 IT OPENS THE MACROS EDITOR (his request), with this key's macro in the
                // set the bar is on framed in red.
                RightClickHint.Mark(button);   // the menu pointer: right-click opens the macros editor
                button.PreviewMouseRightButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    var bank = ShowingBank;
                    ShowMacroEditor(bank == Bank.Run ? CwMacroEditorWindow.Spot.KeyerRun
                                    : bank == Bank.Sp ? CwMacroEditorWindow.Spot.KeyerSp
                                    : CwMacroEditorWindow.Spot.KeyerGen, number);
                };

                // Built as the tooltip opens, not when the face was drawn: what a macro comes out as
                // changes with every callsign typed into the entry form, and a tooltip written half
                // an hour ago would be telling the operator about the station before last.
                button.ToolTipOpening += (s, e) => button.ToolTip = BuildButtonTooltip(number);

                _buttons[i] = button;
                grid.Children.Add(button);
                RefreshButtonFace(i);
            }

            return grid;
        }

        // The first few characters of what the button holds, or just its number when it holds nothing
        // - an empty button that looked like a full one would be pressed once and never again.
        // THE ONE ESM WILL SEND NEXT, in the same green the Msg row uses on the main window - these
        // are the same four texts shown twice, so they light up together. 0 clears them all, which is
        // what arrives when ESM is off or has nothing to send.
        //
        // Only the first four: buttons 5-12 are the operator's own, and ESM knows nothing about them.
        internal void ShowEsmNext(int messageNumber)
        {
            // Before the loop, because the guard below depends on the answer and this may well be the
            // first thing to ask for it - see RefreshQrlNext.
            RefreshQrlNext();

            for (int i = 0; i < EsmButtons && i < _buttons.Length; i++)
            {
                var button = _buttons[i];
                if (button == null) continue;

                // NOT THE CQ BUTTON WHILE IT IS WARNING. This is called on every frequency change the
                // radio reports, so while the dial was being turned it and PaintCqButton took turns
                // painting the same button and it flickered red and blue in the operator's hand. The
                // red is the one that matters: it says the button will ask rather than call.
                if (i == 0 && _qrlNext) continue;
                if (i == _repeatingKey) continue;

                if (i + 1 == messageNumber) { button.Background = EsmNextBrush; PaintKeyWriting(i); }
                else { button.ClearValue(BackgroundProperty); PaintSetKey(i); }
            }
        }

        // His colour for the macro, else the colour of the set a key switches to, else the keycap's own. Leaves
        // the CQ key alone while it is red for QRL?, and a key ESM has marked green - those say more.
        private void PaintSetKey(int index)
        {
            var button = _buttons[index];
            if (button == null) return;
            if (index == 0 && _qrlNext) return;
            if (index == _repeatingKey) return;
            if (ReferenceEquals(button.Background, EsmNextBrush)) return;

            // His own colour for this macro on this bar first (MacroColors, 2026-12-03), then the set's.
            Brush set = MacroColors.BrushFor(MacroColors.IdFor(ShowingBank, index))
                        ?? MacroFolders.TargetBrush(_buttonTexts[index]);
            if (set != null) { button.Background = set; button.Tag = "set"; }
            else if ("set".Equals(button.Tag)) { button.ClearValue(BackgroundProperty); button.Tag = null; }
            PaintKeyWriting(index);
        }

        // WHITE WRITING ON A DARK KEY (his request, 2026-12-03), the theme's own otherwise. Called after every
        // change of a key's colour - its own colour, the ESM green, the QRL? red - and after its face is drawn.
        private void PaintKeyWriting(int index)
        {
            var button = _buttons[index];
            if (button == null) return;
            var local = button.ReadLocalValue(BackgroundProperty) as Brush;
            bool dark = local != null && MacroColors.IsDark(local);
            var face = button.Content as StackPanel;

            if (dark) button.Foreground = Brushes.White;
            else button.SetResourceReference(ForegroundProperty,
                                             string.IsNullOrEmpty(_buttonTexts[index]) ? "MutedTextBrush" : "TextBrush");
            if (face != null && face.Children.Count > 0 && face.Children[face.Children.Count - 1] is TextBlock keyLine)
                keyLine.Foreground = dark ? MacroColors.LightKeyLine : FKeyBrush;
        }

        private static readonly Brush EsmNextBrush = MakeEsmNextBrush();

        private static Brush MakeEsmNextBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0x9E, 0xE4, 0x93));
            brush.Freeze();
            return brush;
        }

        // -- WHAT IS WRITTEN ON THE KEYCAP ---------------------------------------------------------
        //
        // The face used to be the first characters of the macro itself, which on a button this wide is
        // "CQ CQ D..." - the operator recognises it, but only because he wrote it. So each button can
        // carry a NAME of his own instead: CQ, TU, MY CALL, whatever he calls it in his head.
        //
        // ONE NAME FOR BOTH BANKS. The Run and S&P texts on a key are two versions of the same job -
        // his exchange, his call - and a key whose name changed with the bank would be a key he had to
        // read twice. Anyone who wants the macro on the face can simply type the macro as the name.
        //
        // NO NAME KEEPS THE OLD BEHAVIOUR: the macro, trimmed with an ellipsis, or the button's number
        // when it is empty.
        internal static string[] ReadLabels(string settingName, int count)
        {
            var labels = new string[count];
            for (int i = 0; i < count; i++) labels[i] = string.Empty;

            try
            {
                string json = (string)Properties.Settings.Default[settingName];
                if (string.IsNullOrWhiteSpace(json))
                {
                    // A KEYCAP NAME ONLY FITS THE MACRO UNDER IT. The standard names are handed out on a
                    // fresh installation - where the macros are the standard ones too - and never over an
                    // operator's own texts, which would put "Exch" on a button that says something else.
                    if (settingName == KeyerLabelsSetting && string.IsNullOrWhiteSpace(ReadBankJson(Bank.Run)))
                        for (int i = 0; i < count && i < StandardLabels.Length; i++) labels[i] = StandardLabels[i];

                    // THE FOUR MSG BUTTONS ARRIVE NAMED. A new operator used to meet four keycaps
                    // saying F5 to F8 and nothing else - the key he could already see on his keyboard -
                    // with no sign that a button HAS a name, let alone that it is his to change. They
                    // come named now, and the key still shows under the name.
                    //
                    // CW's names are only handed out over the CW text this program shipped, one button
                    // at a time: a man who has rewritten button 2 is not told it says Exch.
                    else if (settingName == MsgLabelsSetting)
                    {
                        for (int b = 0; b < count && b < StandardMsgLabels.Length; b++)
                            if (IsShippedMsgText(b + 1)) labels[b] = StandardMsgLabels[b];
                    }

                    // THE ANSWER SET, BY THE SAME RULE: its standard name only over its standard text.
                    else if (settingName == AnsMsgLabelsSetting)
                    {
                        string[] texts = LoadAnsMsgTexts();
                        for (int b = 0; b < count && b < StandardAnsMsgLabels.Length; b++)
                            if (string.Equals(texts[b].Trim(), StandardAnsMsgTexts[b], StringComparison.OrdinalIgnoreCase))
                                labels[b] = StandardAnsMsgLabels[b];
                    }

                    // Voice needs no such test. What a voice button plays is the radio's own memory of
                    // that number, whatever the operator recorded into it, so naming it after that
                    // memory is true on every radio and cannot go stale.
                    else if (settingName == VoiceMsgLabelsSetting)
                    {
                        for (int b = 0; b < count && b < StandardVoiceMsgLabels.Length; b++)
                            labels[b] = StandardVoiceMsgLabels[b];
                    }

                    return labels;
                }

                var saved = JsonConvert.DeserializeObject<string[]>(json);
                if (saved == null) return labels;

                for (int i = 0; i < count && i < saved.Length; i++) labels[i] = saved[i] ?? string.Empty;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return labels;
        }

        internal static void SaveLabels(string settingName, string[] labels, int count)
        {
            var own = new string[count];
            for (int i = 0; i < count; i++)
                own[i] = labels != null && i < labels.Length ? (labels[i] ?? string.Empty) : string.Empty;

            try
            {
                Properties.Settings.Default[settingName] = JsonConvert.SerializeObject(own);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal const string KeyerLabelsSetting = "CwKeyerLabelsJson";
        internal const string MsgLabelsSetting = "CwMsgLabelsJson";

        // A name given to a Msg button while the radio is on SSB used to land in the setting above -
        // the same one the CW side reads - so naming a button in voice mode silently renamed it in CW
        // mode too. Voice keeps its own file now: the four buttons are one keycap each, but what each
        // is CALLED is a separate choice per mode, same as the text under it always was.
        internal const string VoiceMsgLabelsSetting = "VoiceMsgLabelsJson";

        // THE NAMES THE FOUR MSG BUTTONS ARRIVE WITH - see ReadLabels, which hands them out on a fresh
        // installation and never over a name the operator has saved. They are the operator's own words
        // for the four texts CwMsgText1..4 ship with: the CQ, the report, the TU, and PSE AGN. Since
        // 2026-11-19 they are the CQ side of the Answer set's exchange - each one is what he sends
        // between the other station's Answer-set messages (his request).
        //
        // ALL FOUR ARE MEASURED, not judged by eye. These keycaps are 48 wide (44 until 2026-11-18) and
        // write BOLD at 11 in the system font, which leaves 38 for the word; the longest of these, AGN,
        // takes 32.2 bold (RST 26.4; "My call" 36.9). Anything longer wants measuring the same way before it goes here.
        internal static readonly string[] StandardMsgLabels = { "CQ", "RST", "TU", "AGN" };

        // Voice keeps the name these four buttons have always worn - it is what the keycaps said before
        // any of them could be named at all, and it fits: the XAML shipped "Msg1" on a 44-wide face.
        internal static readonly string[] StandardVoiceMsgLabels = { "Msg1", "Msg2", "Msg3", "Msg4" };

        // -- THE FOUR MSG BUTTONS HAVE TWO SETS IN CW (his request, 2026-11-18) -----------------
        //
        // One for when he calls CQ (CwMsgText1..4 and CwMsgLabelsJson - the set that was always
        // there) and one for when he has found somebody else calling CQ and answers him. The CQ / ANS
        // button on the top bar says which set the four send. Only CW: voice plays the radio's own
        // memories and RTTY has texts of its own.
        //
        // In the Answer set button 1 is NOT the CQ, so the QRL? question never takes it over.
        internal const string AnsMsgLabelsSetting = "CwMsgAnsLabelsJson";

        internal static readonly string[] StandardAnsMsgTexts =
        {
            "{CALL} DE {MYCALL} {MYCALL} K",
            "{CALL} DE {MYCALL} R TNX UR {SENTRST} {SENTRST} BK",
            "TU 73 {CALL} DE {MYCALL} SK {LOG}",
            "PSE AGN"
        };

        // Measured like the CQ set's names: each is shorter than "Mycall", which fits the 36 the
        // keycap leaves at eleven point.
        internal static readonly string[] StandardAnsMsgLabels = { "Call", "RST", "TU", "AGN" };

        internal static bool MsgAnswerSetOn
        {
            get
            {
                try { return Properties.Settings.Default.CwMsgAnswerSet; }
                catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
            }
            set
            {
                try
                {
                    Properties.Settings.Default.CwMsgAnswerSet = value;
                    Properties.Settings.Default.Save();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        internal static string MsgLabelsSettingFor(bool answerSet)
        {
            return answerSet ? AnsMsgLabelsSetting : MsgLabelsSetting;
        }

        // The Answer set's four texts. Nothing saved yet means the standard four.
        internal static string[] LoadAnsMsgTexts()
        {
            var texts = new string[4];
            for (int i = 0; i < 4; i++) texts[i] = StandardAnsMsgTexts[i];

            try
            {
                string json = Properties.Settings.Default.CwMsgAnsTextsJson;
                if (string.IsNullOrWhiteSpace(json)) return texts;

                var saved = JsonConvert.DeserializeObject<string[]>(json);
                if (saved == null) return texts;

                for (int i = 0; i < 4; i++) texts[i] = i < saved.Length ? (saved[i] ?? string.Empty) : string.Empty;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return texts;
        }

        internal static void SaveAnsMsgTexts(string[] texts)
        {
            var own = new string[4];
            for (int i = 0; i < 4; i++)
                own[i] = texts != null && i < texts.Length ? (texts[i] ?? string.Empty).Trim() : string.Empty;

            try
            {
                Properties.Settings.Default.CwMsgAnsTextsJson = JsonConvert.SerializeObject(own);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Is this Msg button's CW text still the one the program shipped? A keycap name only fits the
        // macro under it, so a standard name goes out only where the standard text is still there.
        private static bool IsShippedMsgText(int messageNumber)
        {
            try
            {
                string setting = "CwMsgText" + messageNumber;
                string now = Properties.Settings.Default[setting] as string;
                string shipped = Properties.Settings.Default.Properties[setting].DefaultValue as string;

                return string.Equals((now ?? string.Empty).Trim(), (shipped ?? string.Empty).Trim(),
                                     StringComparison.OrdinalIgnoreCase);
            }
            // An unreadable setting means the text cannot be vouched for, so no name is put on it.
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        // Everything the editor needs to know about the keycap being named: what it is called now, how
        // wide it is, and what it writes in - see RefreshButtonFace, which is where that 16 comes from.
        private ButtonName NameOf(int index)
        {
            return new ButtonName
            {
                Label = ButtonLabel(index),
                BoxWidth = ButtonWidth(index),
                FaceFontSize = 16,
                FaceFontFamily = "Consolas"
            };
        }

        // The width of the keycap he pressed, so the name box in the editor is the size of the thing
        // it names. The keyer's twelve are wider than the main window's four, and a box that ignored
        // that would say nothing about how much of a name will actually fit.
        private double ButtonWidth(int index)
        {
            var button = index >= 0 && index < _buttons.Length ? _buttons[index] : null;

            return button != null ? button.ActualWidth : 0;
        }

        // ONE KEY'S WHOLE ROW: what it holds in each of the three sets, and the two names that go
        // with them. The set now showing is named so the editor can put that one in front.
        private KeyerKeyEdit KeyRow(int index, ButtonName showingName)
        {
            var gen = LoadBank(Bank.Off);
            var run = LoadBank(Bank.Run);
            var sp = LoadBank(Bank.Sp);

            var genLabels = LoadBankLabels(Bank.Off);
            var contestLabels = LoadBankLabels(Bank.Run);

            return new KeyerKeyEdit
            {
                Showing = ShowingBank,
                GenText = index < gen.Length ? gen[index] : string.Empty,
                RunText = index < run.Length ? run[index] : string.Empty,
                SpText = index < sp.Length ? sp[index] : string.Empty,

                GenName = new ButtonName
                {
                    Label = index < genLabels.Length ? genLabels[index] : string.Empty,
                    BoxWidth = showingName.BoxWidth,
                    FaceFontSize = showingName.FaceFontSize,
                    FaceFontFamily = showingName.FaceFontFamily
                },

                ContestName = new ButtonName
                {
                    Label = index < contestLabels.Length ? contestLabels[index] : string.Empty,
                    BoxWidth = showingName.BoxWidth,
                    FaceFontSize = showingName.FaceFontSize,
                    FaceFontFamily = showingName.FaceFontFamily
                }
            };
        }

        // AND BACK AGAIN, all three sets at once. Only this key's cell in each is touched; the other
        // eleven are read and written back as they stand.
        private void SaveKeyRow(int index, KeyerKeyEdit keys)
        {
            if (keys == null || index < 0 || index >= ButtonCount) return;

            WriteOne(Bank.Off, index, keys.GenText);
            WriteOne(Bank.Run, index, keys.RunText);
            WriteOne(Bank.Sp, index, keys.SpText);

            var genLabels = LoadBankLabels(Bank.Off);
            genLabels[index] = (keys.GenName != null ? keys.GenName.Label : string.Empty) ?? string.Empty;
            SaveLabels(LabelsSettingName(Bank.Off), genLabels, ButtonCount);

            var contestLabels = LoadBankLabels(Bank.Run);
            contestLabels[index] = (keys.ContestName != null ? keys.ContestName.Label : string.Empty) ?? string.Empty;
            SaveLabels(LabelsSettingName(Bank.Run), contestLabels, ButtonCount);

            // What this window is holding has to follow, or the face would be redrawn from the array
            // it was opened with.
            string mine = ShowingBank == Bank.Off ? keys.GenText
                        : ShowingBank == Bank.Sp ? keys.SpText
                        : keys.RunText;

            if (index < _buttonTexts.Length) _buttonTexts[index] = mine ?? string.Empty;
        }

        private static void WriteOne(Bank bank, int index, string text)
        {
            var texts = LoadBank(bank);
            if (index >= texts.Length) return;

            texts[index] = (text ?? string.Empty).Trim();
            SaveBank(texts, bank);
        }

        // The name of ONE button, written back into the bank's own list without touching the other
        // eleven - which is what SaveLabels wants, so the list is read, changed and put back.
        private void SaveButtonLabel(int index, string label)
        {
            if (index < 0 || index >= ButtonCount) return;

            var labels = LoadBankLabels(ShowingBank);
            labels[index] = (label ?? string.Empty).Trim();
            SaveLabels(LabelsSettingName(ShowingBank), labels, ButtonCount);
        }

        private string ButtonLabel(int index)
        {
            var labels = LoadBankLabels(ShowingBank);

            return index >= 0 && index < labels.Length ? (labels[index] ?? string.Empty).Trim() : string.Empty;
        }

        // TWO LINES ON EVERY KEYCAP: what it holds, and the key that presses it.
        //
        // The F-key was nowhere on the face. It was in the help page and in the tooltip, which is to
        // say it was learnt once and then guessed at - and a man reaching for the CQ mid-QSO should
        // not be counting along the row to work out whether it is F5 or F6. It goes UNDER the name,
        // smaller and greyer: the name is what he reads, the key is what he checks.
        //
        // SMALLER THAN SIXTEEN, and deliberately - it is a caption on a key, not text to read, and the
        // thing above it is the sixteen. Making both sixteen would need a keycap half as tall again
        // and there are twelve of them.
        private void RefreshButtonFace(int index)
        {
            var button = _buttons[index];
            if (button == null) return;

            string text = _buttonTexts[index] ?? string.Empty;
            string label = ButtonLabel(index);

            // THE CQ BUTTON HAS A SECOND NAME while the next press would ask QRL? rather than call -
            // see QrlLabel. Only when he has given it one; otherwise the button reads as it always did.
            if (index == 0 && _qrlNext)
            {
                string asking = QrlLabel();
                if (asking.Length > 0) label = asking;
            }

            // His own name for the key where he has given one; otherwise as much of the macro as the
            // button can hold, with an ellipsis where it runs out. Nothing at all when the key is empty:
            // the F-key underneath already says which one it is, so a number here would be it twice.
            string top = label.Length > 0 ? label : text;

            // A KEY THAT SWITCHES MACRO SET: an arrow before its name, and the colour of the set it goes
            // to (his request, 2026-12-01). The ellipsis below still trims a name the arrow pushes over.
            // No name of its own: the SET's name, not the macro code (his "????", 2026-12-01).
            string switchesTo = MacroFolders.FolderIn(text);
            if (switchesTo != null && !(index == 0 && _qrlNext))
                top = MacroFolders.SwitchArrow + (label.Length > 0 ? label : switchesTo);
            PaintSetKey(index);

            var face = new StackPanel
            {
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };

            if (top.Length > 0)
            {
                face.Children.Add(new TextBlock
                {
                    Text = top,
                    FontSize = 16,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    TextAlignment = TextAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,

                    // The two lines sit closer than their line heights put them: up two here, down one
                    // on the key below, so they read as one label with its key under it.
                    Margin = new Thickness(0, -3, 0, 0)
                });
            }

            var key = new TextBlock
            {
                Text = "F" + (index + 1),
                FontSize = 13,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, -3, 0, 0),
                Foreground = FKeyBrush
            };
            face.Children.Add(key);

            button.Content = face;
            PaintKeyWriting(index);   // white on a dark key colour, the theme's writing otherwise

            // Something has to be here for ToolTipOpening to fire at all; the real one is built there.
            button.ToolTip = BuildButtonTooltip(index);

            // GREYED OUT when it switches to a macro set this contest does not use (Contest Settings > Macros,
            // his request 2026-12-03); the tooltip says why.
            button.IsEnabled = switchesTo == null || Contests.ContestMacroSets.IsAllowed(switchesTo);
            ToolTipService.SetShowOnDisabled(button, true);
        }

        // Grey enough to sit under the name without competing with it, dark enough to be read on the
        // cyan keycap. Fixed like the keycap itself, which is one colour in every scheme.
        private static readonly Brush FKeyBrush = MakeFKeyBrush();

        private static Brush MakeFKeyBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44));
            brush.Freeze();
            return brush;
        }

        // WHAT IT HOLDS, AND WHAT THAT WOULD SEND. The two are the same line for a plain message and
        // two different lines for one with a macro in it, which is the whole point of showing both.
        // WHAT THE KEY WILL SEND, NOT ITS RECIPE (his request, 2026-12-01): the text as it goes out if pressed
        // now, in bold blue, with any shortcut that has no value yet left as the shortcut in plain black - see
        // MainWindow.AddCwMacroSends. The QRL? warning on top while the CQ key is red, and why it cannot send
        // when it cannot.
        private object BuildButtonTooltip(int index)
        {
            string text = _buttonTexts[index] ?? string.Empty;

            if (text.Length == 0) return "Empty - right-click to give it some text";

            var tip = new TextBlock { FontSize = 16, Foreground = Brushes.Black };
            if (index == 0 && _qrlNext)
                tip.Inlines.Add(new System.Windows.Documents.Run("Sends " + QrlText()
                    + " first - this frequency has not been called on yet." + Environment.NewLine));
            MainWindow.AddCwMacroSends(tip.Inlines, text.Trim(), _expandMacros);
            string cannot = _macroProblem != null ? _macroProblem(text) : null;
            if (cannot != null)
                tip.Inlines.Add(new System.Windows.Documents.Run(Environment.NewLine + "Cannot send: " + cannot));
            return tip;
        }

        // A left-click puts the text in the typing row rather than firing it at the radio itself. One
        // sending path, one record, and Escape still stops it half way like anything else typed.
        // THE ; AND ' KEYS (his request, 2026-12-01, after N1MM): each sends a macro of its own, from the
        // set the bar is on - written in the CW Macros window, "Keyboard keys". Sent exactly as a button
        // is, macros, {LOG} and all; index -1 tells SendButton it is not one of the twelve.
        internal void PressExtraKey(int which)
        {
            string[] texts = LoadExtraKeys(ShowingBank);
            if (which < 0 || which >= texts.Length) return;
            SendButton(-1, texts[which], ExtraKeyNames[which] + " key");
        }

        private void SendButton(int index, string extraText = null, string extraName = null)
        {
            if (!_sentByRepeat && PressTakenByRepeat != null && PressTakenByRepeat(index)) return;

            // NOT A SILENT REFUSAL. The line across the top already says the radio cannot be keyed,
            // but a button that is still there to be right-clicked will be left-clicked sooner or
            // later, and a press that does nothing at all is the fault this window was opened to
            // stop being.
            if (_cannotKey)
            {
                HolyMessageBox.ShowWarning(_cannotKeyReason, "CW Keyer", this);
                return;
            }

            bool extra = index < 0;
            string what = extra ? "The " + extraName : "Button " + (index + 1);
            string stored = extra ? (extraText ?? string.Empty) : (_buttonTexts[index] ?? string.Empty);

            // BUTTON 1 IS THE CQ, and on a frequency it has not called on yet it asks first. Everything
            // below - the macros, the sending, the record - treats QRL? as any other text.
            bool isCqButton = index == 0;
            bool askingQrl = isCqButton && ShouldAskQrl();
            if (askingQrl) stored = QrlText();

            if (stored.Trim().Length == 0)
            {
                HolyMessageBox.ShowWarning(extra
                                               ? what + " is empty. Write its macro in CW Macros, under Keyboard keys."
                                               : what + " is empty. Right-click it to give it some text.",
                                           "CW Keyer", this);
                return;
            }

            // A macro with nothing behind it stops the send and says which one, rather than keying a
            // hole where the number or the callsign should have been.
            if (_macroProblem != null)
            {
                string problem = _macroProblem(stored);
                if (problem != null)
                {
                    HolyMessageBox.ShowWarning(what + " cannot be sent: " + problem + ".",
                                               "CW Keyer", this);
                    return;
                }
            }

            bool logsQso = _logQso != null && CwMacroMarks.CwMacroLogsQso(stored);
            bool wipesForm = _wipeForm != null && CwMacroMarks.CwMacroWipesForm(stored);

            // {MACROSET:name}: made active AFTER this text is on its way - queued behind this press, so the
            // buttons are redrawn from the new folder once this one has finished with them.
            string folder = MacroFolders.FolderIn(stored);
            if (folder != null && _switchFolder != null)
            {
                var switchTo = _switchFolder;
                Dispatcher.BeginInvoke(new Action(() => switchTo(folder)), DispatcherPriority.Background);
            }

            // {RUN:name}: the program starts now, with the press - before {LOG} below empties the
            // form its arguments are filled from. The checks above have already passed.
            bool runs = MacroPrograms.NamesIn(stored).Count > 0;
            if (runs && _runPrograms != null) _runPrograms(stored);

            string text = _expandMacros != null ? _expandMacros(stored) : stored;
            text = (text ?? string.Empty).ToUpperInvariant();

            // Whatever a macro brought in is held to the same rule as typing: only what a keyer can
            // actually send gets through.
            // And > and <, the speed marks, which only a macro may hold.
            text = CwRadio.CloseSign(new string(text.Where(c => IsSendable(c) || CwRadio.IsSpeedMark(c)).ToArray()).Trim());

            if (text.Length == 0)
            {
                // A button holding nothing but {LOG} sends nothing and logs, which is a button
                // working, not a button empty.
                if (logsQso) { _logQso(); return; }
                if (wipesForm) { _wipeForm(); return; }
                if (folder != null) return;     // only a folder change: switched above, nothing to key
                if (runs) return;               // only a program: started above, nothing to key

                // NOT ABOUT A CALLSIGN. It used to say the callsign was empty, and by this point
                // that has already been ruled out - a missing callsign, serial or exchange is
                // caught above, by name. What is left is a button whose text holds nothing a keyer
                // can send. Typing and pasting are both filtered now, so this is a last resort for
                // a text saved by an older build.
                HolyMessageBox.ShowWarning(
                    "Nothing to send.\n\n"
                    + what + " holds nothing a CW keyer can send. Only letters, "
                    + "digits and  . , ? / @ = + - [ ] ^  go out over the air.\n\n"
                    + (extra ? "Change its macro in CW Macros, under Keyboard keys." : "Right-click the button to change its text."),
                    "CW Keyer", this);
                return;
            }

            // A PRESS IS A LINE. The timer decides where typing breaks, because typing has no edges
            // the program can see; a button press has one, so it does not need guessing at. Pressing
            // three buttons gives three rows, newest at the top, however fast they are pressed.
            //
            // Unless the radio is still working through the last one: then this is the tail of the
            // same transmission and belongs on the same row.
            // NOTHING LEAVES THIS ROW BEFORE IT HAS BEEN SENT. Flushing on every press was the fault:
            // press a second button while the first was still going and the first went straight down
            // into the record, filed as finished while the operator was still listening to it.
            //
            // Still busy means any of these: the radio is on air, it holds text it has not worked
            // through yet, or the row still has text waiting to be handed over. In any of them this
            // press is the tail of what is going out and joins the same row - which is also what puts
            // the word gap in, above. When the radio has really finished, the press starts a row of
            // its own as before.
            //
            // THIS COST THE COLOURING ONCE, and it is worth saying why it does not now. The old
            // painter measured one burst from the moment the radio went on air, and the hand-off
            // resets that watch whenever the radio drops between bursts - so a row left on screen
            // across two bursts lost its colour entirely. The painter has since been rewritten to
            // count units only while the radio is keying (see AdvanceKeyingClock); it never asks when
            // the burst began, so a row may now span as many presses as the operator likes.
            // ONLY NOW, WITH SOMETHING REALLY GOING OUT. This used to run at the top, before the
            // checks below it - so a CQ button that was empty, or whose macro could not be filled in,
            // still marked the frequency as called on, and the QRL? was then skipped on a frequency
            // he had never called on.
            if (isCqButton) RememberCqFrequency();

            // A repeat comes only after the last one is known to be over: a row of its own each time.
            bool stillSending = !_sentByRepeat
                             && (_inFlight.Count > 0
                             || (_box.Text ?? string.Empty).Length > 0
                             || DateTime.UtcNow < _radioBusyUntil
                             || _onAir);

            if (!stillSending)
            {
                FlushHandedText();
                FinishLineNow();
            }

            // A WORD GAP BETWEEN ONE PRESS AND THE NEXT. The macro's own text is trimmed, so pressing
            // the button twice while the radio is still keying the first one ran the two together, and
            // "TU 73" followed by "CQ" went out as "TU 73CQ". The space goes IN FRONT of the new text
            // rather than at the end of every macro: with nothing waiting there is nothing to separate,
            // so a press on an idle keyer starts as immediately as it always did, and no transmission
            // ends by keying a gap nobody is waiting for.
            // HOLDING FOR ENTER, A BUTTON STILL SENDS AT ONCE.
            //
            // It used to write into the row like typing and wait there for Enter, which put the two
            // things an operator does with this window into one queue: the message he is composing
            // letter by letter, and the button he presses to send something NOW. Pressing TU while
            // half a callsign stood in the row sent the half callsign with it, or made him finish a
            // line he was not ready to finish.
            //
            // THE MACRO GOES IN FRONT OF WHAT IS WAITING, not on the end of it. The row is one line
            // and what has been released is its front, so the button's text is put at the end of the
            // released part and released with it. Everything already on its way keeps its place, the
            // button follows it immediately, and what he has typed stays where it is - unsent, and
            // his to finish - until Enter releases it in its turn.
            if (HoldForEnter)
            {
                string row = _box.Text ?? string.Empty;
                int at = Math.Max(0, Math.Min(_releasedUpTo, row.Length));

                string ahead = row.Substring(0, at);
                string waiting = row.Substring(at);

                // A WORD GAP EITHER SIDE. In front, so a press landing on a message still going out
                // does not run into it; behind, so what he types is a word of its own when Enter
                // finally lets it go. The gap behind belongs to the WAITING text, not to this press,
                // or the radio would key a space nobody is waiting for at the end of the macro.
                if (ahead.Length > 0 && !ahead.EndsWith(" ", StringComparison.Ordinal)) ahead += " ";
                if (waiting.Length > 0 && !waiting.StartsWith(" ", StringComparison.Ordinal)) waiting = " " + waiting;

                _box.Text = ahead + text + waiting;
                _releasedUpTo = ahead.Length + text.Length;

                // The caret goes back to the end, which is where the next letter he types belongs.
                _box.CaretIndex = _box.Text.Length;
                if (!_sentByRepeat) _box.Focus();

                // AND WHAT THE BUTTON'S TEXT ASKED FOR HAPPENS NOW, because the text is going now.
                // It used to be held until Enter, which was right while the press only wrote into the
                // row and is wrong the moment the press sends.
                if (logsQso) _logQso();
                else if (wipesForm) _wipeForm();
                TellMacroPressed();
                return;
            }

            string pending = _box.Text ?? string.Empty;
            if (pending.Length > 0 && !pending.EndsWith(" ", StringComparison.Ordinal)) pending += " ";

            _box.Text = pending + text;
            _box.CaretIndex = _box.Text.Length;
            if (!_sentByRepeat) _box.Focus();

            // AFTER the text is on its way, and without waiting for the radio to finish keying it -
            // the whole point of putting {LOG} on the TU button is that the next callsign can be
            // typed while the TU is still going out.
            // Log wins over wipe - see RunCwMacroActions on the main window for why they are not
            // both run.
            if (logsQso) _logQso();
            else if (wipesForm) _wipeForm();
            TellMacroPressed();
        }

        /// <summary>The main window: a button's text has just been sent from here. It puts the cursor
        /// in the DX Callsign box (his request, 2026-12-11).</summary>
        public Action MacroPressed;

        void TellMacroPressed()
        {
            var told = MacroPressed;
            if (told == null) return;
            try { told(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void EditButton(int index)
        {
            // THE CQ BUTTON HAS TWO TEXTS AND IS EDITED AS TWO. Every other key sends the one thing it
            // holds; this one sends the question instead whenever the frequency has not been called on,
            // and the operator meets that far less often than he meets the CQ itself. A single box
            // showing only the CQ told him nothing about the other half of his own button.
            if (index == 0)
            {
                EditCqButton();
                return;
            }

            if (_editText == null) return;

            // Named by the key that presses it, because that is how the operator thinks of it - AND BY
            // THE SET IT BELONGS TO. There are three sets behind these twelve keys now, and the window
            // that opens looks the same whichever one is showing: an operator editing his Run text
            // could not tell it from his everyday one, and would find the wrong button changed.
            string title = "Edit CW Keyer Text " + (index + 1) + " (F" + (index + 1) + ")  -  "
                         + BankName(ShowingBank);

            var name = NameOf(index);
            var keys = KeyRow(index, name);

            string updated = _editText(title, _buttonTexts[index] ?? string.Empty, name, keys);
            if (updated == null) return;

            _buttonTexts[index] = updated;
            SaveButtonText(index, updated);
            SaveKeyRow(index, keys);
            RefreshButtonFace(index);
        }

        // Both of the CQ button's texts, in the order it uses them: the question first, because that
        // is what the next press sends whenever the button is red, and the call under it.
        //
        // IN THE ORDINARY EDITOR, not a window of its own. That window carries the preview of what a
        // text would put on air and the whole list of macro marks, and a man writing his CQ wants
        // those whichever of the two boxes he is in. A second window with neither would have been a
        // poorer place to write a message than the one every other button opens.
        private void EditCqButton()
        {
            if (_editTwoTexts == null)
            {
                // No way to show two: fall back to the one that matters most often.
                if (_editText == null) return;

                var onlyName = NameOf(0);
                var onlyKeys = KeyRow(0, onlyName);
                string only = _editText("Edit CW Keyer Text 1 (F1)  -  " + BankName(ShowingBank),
                                        _buttonTexts[0] ?? string.Empty, onlyName, onlyKeys);
                if (only == null) return;

                _buttonTexts[0] = only;
                SaveButtonText(0, only);
                SaveKeyRow(0, onlyKeys);
                RefreshButtonFace(0);
                return;
            }

            string qrl = QrlText();
            var cqName = NameOf(0);

            var askingName = NameOf(0);
            askingName.Label = QrlLabel();

            var cqKeys = KeyRow(0, cqName);

            string cq = _editTwoTexts("Edit CW Keyer Text 1 (F1)  -  " + BankName(ShowingBank),
                                      _buttonTexts[0] ?? string.Empty, ref qrl, cqName, askingName, cqKeys);
            if (cq == null) return;

            // The question is one setting for the whole program; the call belongs to the bank showing.
            try
            {
                Properties.Settings.Default.CwKeyerQrlText = (qrl ?? string.Empty).Trim();
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // The name it wears while asking is one setting too - see QrlLabel.
            SaveQrlLabel(askingName.Label);

            _buttonTexts[0] = cq;
            SaveButtonText(0, cq);
            SaveKeyRow(0, cqKeys);
            RefreshButtonFace(0);
        }

        internal delegate string TwoTextEditor(string title, string mainText, ref string extraText,
                                              ButtonName name, ButtonName askingName, KeyerKeyEdit keys);

        internal TwoTextEditor EditTwoTexts { set { _editTwoTexts = value; } }
        private TwoTextEditor _editTwoTexts;

        // All twelve in ONE setting, the way WindowBoundsJson holds every window's placement: a
        // thirteenth button later costs nothing, and a profile that snapshots the settings takes them
        // all along. A file written by an older build holds only eight, and the four it does not hold
        // are filled in below.
        // -- TWO BANKS OF TWELVE, RUN AND SEARCH AND POUNCE ---------------------------------------
        //
        // N1MM keeps two sets of texts and swaps them with the mode, because the two ways of operating
        // want different things on the same keys: running, button 1 is your CQ; searching, there is no
        // CQ to send at all and the key is better spent on something else. So the twelve faces change
        // with the bar - click S&P and all twelve are his other set - and ESM reads whichever bank is
        // showing.
        //
        // OFF KEEPS THE LAST ONE. The bar's Off is about the Enter key, not about which texts he wants
        // in front of him, so switching ESM off leaves the bank where it was. A keyer that has never
        // been switched shows Run.
        // THREE SETS OF TWELVE, ONE FOR EACH WAY OF WORKING. Run and S&P were always two versions of
        // the same contest job and share their keycap names. OFF IS A THIRD, and it is not contest
        // working at all: it is the everyday keyer, and the man using it wants his own twelve texts
        // AND his own names on them - a rag-chew set has nothing to do with a contest exchange.
        //
        // WHICH ONE IS SHOWING IS NOT A SETTING OF ITS OWN ANY MORE. It follows the Off / Run / S&P
        // choice on the bar, because that choice IS the question "which way am I working now". The
        // old CwKeyerBankSp is left where it is rather than removed, so a build going back does not
        // find it missing.
        // -- WHAT A KEYCAP CAN SHOW ---------------------------------------------------------------
        //
        // A name is worth only what the key can show, so the typing stops where the key does. Measured
        // rather than counted: letters are not the same width, and a count is either mean (measured in
        // the widest letter) or a lie (measured in an average one).
        //
        // ABOUT EIGHTY POINTS. The keyer is 560 wide, six buttons to a row, and each keeps a little
        // for its margins and its padding - so this is what is left for the writing on the face.
        internal const double KeycapRoom = 77;

        internal static double TextWidth(string word, string family, double size, Visual dpiFrom, bool bold = false)
        {
            if (string.IsNullOrEmpty(word)) return 0;

            try
            {
                var typeface = new Typeface(
                    string.IsNullOrEmpty(family) ? SystemFonts.MessageFontFamily : new FontFamily(family),
                    FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);

                return new FormattedText(word, System.Globalization.CultureInfo.CurrentCulture,
                                         FlowDirection.LeftToRight, typeface, size, Brushes.Black,
                                         VisualTreeHelper.GetDpi(dpiFrom).PixelsPerDip).Width;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // REFUSED, NOT TRIMMED AFTERWARDS. The last thing that fitted is put back and the caret with
        // it, so a letter too many simply does not appear.
        internal static void HoldToKeycap(TextBox box, double room, string family, double size, Visual dpiFrom,
                                          bool bold = false)
        {
            if (box == null) return;

            string lastThatFits = box.Text ?? string.Empty;
            bool restoring = false;

            box.TextChanged += (s, e) =>
            {
                if (restoring) return;

                if (TextWidth(box.Text ?? string.Empty, family, size, dpiFrom, bold) <= room)
                {
                    lastThatFits = box.Text;
                    return;
                }

                restoring = true;
                int caret = box.CaretIndex;
                box.Text = lastThatFits;
                box.CaretIndex = Math.Min(Math.Max(0, caret - 1), box.Text.Length);
                restoring = false;
                MainWindow.BeepRefusedKey();
            };
        }

        public enum Bank { Off, Run, Sp }

        // ONE KEY, ALL THREE OF ITS TEXTS. A right-click used to open the set that happened to be
        // showing, and nothing else - so a man who wanted his Run text and his everyday text to say
        // the same thing had to switch the bar, right-click again, and remember what he had written.
        // The window carries the key's whole row now, and this is what goes in and comes back.
        public class KeyerKeyEdit
        {
            public Bank Showing;

            public string GenText;
            public string RunText;
            public string SpText;

            public ButtonName GenName;        // the everyday set has its own name
            public ButtonName ContestName;    // Run and S&P share one
        }

        // The set's name as it is written on the bar, so the editor's title says the same word the
        // operator clicked to get there.
        internal static string BankName(Bank bank)
        {
            switch (bank)
            {
                case Bank.Sp:  return "S&P";
                case Bank.Run: return "Run";
                default:       return "Gen";
            }
        }

        internal static Bank ShowingBank
        {
            get
            {
                try
                {
                    if (!Properties.Settings.Default.EsmEnabled) return Bank.Off;

                    return Properties.Settings.Default.EsmSearchAndPounce ? Bank.Sp : Bank.Run;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); return Bank.Off; }
            }
        }

        internal static bool ShowingSpBank
        {
            get { return ShowingBank == Bank.Sp; }
        }

        internal static string BankSettingName(Bank bank)
        {
            switch (bank)
            {
                case Bank.Sp:  return "CwKeyerButtonsSpJson";
                case Bank.Off: return "CwKeyerButtonsOffJson";
                default:       return "CwKeyerButtonsJson";
            }
        }

        // The names on the keycaps. Run and S&P share one set - the same key doing the same job in
        // two versions - and Off has its own, because its twelve are a different set of texts.
        internal static string LabelsSettingName(Bank bank)
        {
            return bank == Bank.Off ? "CwKeyerLabelsOffJson" : KeyerLabelsSetting;
        }

        // WHAT THE BUTTONS HOLD BEFORE ANYBODY HAS WRITTEN ANYTHING. A new installation opens on the
        // standard contest set instead of twelve empty buttons - the same texts the macro editor's
        // button writes. NOTHING IS EVER OVERWRITTEN BY THIS: it applies only where the operator has
        // saved nothing at all, so an upgrade keeps every text he wrote. Emptying a button and saving
        // is a saved bank like any other, and it stays empty.
        // -- TOOLTIPS AT SIXTEEN, LIKE EVERYTHING ELSE --------------------------------------------
        //
        // Nothing in this program is written smaller than sixteen, and a tooltip is not an exception -
        // it is the one piece of text an operator reads because he could not work something out, which
        // is the worst moment to make him squint. WPF gives a tooltip the system's own size, about
        // eleven, so every window that wants ours has to say so.
        //
        // A STYLE ON THE WINDOW, not a setting on each one: the tooltips here are plain strings, and a
        // string has nowhere to carry a font size. This catches them all, including the ones added
        // later by somebody who never read this.
        internal static void UseBigTooltips(FrameworkElement target)
        {
            if (target == null) return;

            try
            {
                var style = new Style(typeof(ToolTip));
                style.Setters.Add(new Setter(Control.FontSizeProperty, 16.0));
                style.Setters.Add(new Setter(FrameworkElement.MaxWidthProperty, 460.0));
                style.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("TooltipBg")));
                style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(8, 5, 8, 5)));

                // AND IT WRAPS, like the app-wide style in Themes/Controls.xaml: a MaxWidth on its own
                // only CUTS a long tooltip off at 460 instead of folding it onto a second line.
                var wrap = new DataTemplate();
                var wrapText = new FrameworkElementFactory(typeof(TextBlock));
                wrapText.SetBinding(TextBlock.TextProperty,
                                    new System.Windows.Data.Binding { Converter = new ToolTipEightWordsConverter() });
                wrapText.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
                wrap.VisualTree = wrapText;
                style.Setters.Add(new Setter(ContentControl.ContentTemplateSelectorProperty,
                                             new ToolTipTextTemplateSelector { TextTemplate = wrap }));

                // THE PALETTE'S TOOLTIP COLOURS, the same two the app-wide style uses: pale yellow
                // behind black text, changeable in View > Color Scheme > Customize Colors. It used to
                // be nailed to black here because the panel behind a tooltip was the system's own
                // colour; now the panel is ours too, so both come from the same place.
                style.Setters.Add(new Setter(Control.ForegroundProperty, new DynamicResourceExtension("TooltipText")));

                target.Resources[typeof(ToolTip)] = style;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal static string[] LoadBank(Bank bank)
        {
            var texts = new string[ButtonCount];
            for (int i = 0; i < ButtonCount; i++) texts[i] = string.Empty;

            try
            {
                string json = ReadBankJson(bank);
                if (string.IsNullOrWhiteSpace(json))
                {
                    // NOTHING SAVED FOR OFF MEANS THE RUN SET, not the standard one. The everyday
                    // keyer starts as a copy of what he already works with rather than as twelve
                    // buttons he has never seen; from the first save the two go their own ways.
                    if (bank == Bank.Off) return LoadBank(Bank.Run);

                    string[] standard = bank == Bank.Sp ? StandardSpTexts : StandardTexts;
                    for (int i = 0; i < ButtonCount && i < standard.Length; i++) texts[i] = standard[i];
                    return texts;
                }

                var saved = JsonConvert.DeserializeObject<string[]>(json);
                if (saved == null) return texts;

                for (int i = 0; i < ButtonCount && i < saved.Length; i++) texts[i] = saved[i] ?? string.Empty;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            return texts;
        }

        internal static string ReadBankJson(Bank bank)
        {
            try { return (string)Properties.Settings.Default[BankSettingName(bank)]; }
            catch (Exception swallowed) { Log.Swallow(swallowed); return string.Empty; }
        }

        // The names for one bank, with the same rule as its texts: an Off bank nobody has written
        // yet wears the names the Run buttons wear.
        internal static string[] LoadBankLabels(Bank bank)
        {
            if (bank == Bank.Off)
            {
                string saved = string.Empty;
                try { saved = (string)Properties.Settings.Default[LabelsSettingName(Bank.Off)]; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                if (string.IsNullOrWhiteSpace(saved)) return ReadLabels(KeyerLabelsSetting, ButtonCount);
            }

            return ReadLabels(LabelsSettingName(bank), ButtonCount);
        }

        private string[] LoadButtonTexts()
        {
            bool nothingSaved = string.IsNullOrWhiteSpace(ReadBankJson(ShowingBank));
            string[] texts = LoadBank(ShowingBank);         // his own, or the set it starts from

            // ONCE, AND ONLY WHERE HE HAS SAVED NOTHING. Until now the first four of these buttons WERE
            // the main window's four Msg texts, and the keyer's own setting kept those four slots blank.
            // Now that the two sets are apart, a keyer that opened without them would look as though it
            // had thrown his CQ and his exchange away - so the first time it finds nothing saved it takes
            // a copy of what the Msg buttons hold, and HIS four win over the standard four. Copy, not
            // move: the four on the main window are untouched, and from here the two sets go their own
            // ways.
            if (nothingSaved && ShowingBank == Bank.Run && _getSharedText != null)
            {
                var his = new string[EsmButtons];
                bool copied = false;
                for (int i = 0; i < EsmButtons; i++)
                {
                    try
                    {
                        his[i] = _getSharedText(i + 1) ?? string.Empty;
                        if (his[i].Length > 0) copied = true;
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); his[i] = string.Empty; }
                }

                if (copied)
                {
                    for (int i = 0; i < EsmButtons && i < texts.Length; i++) texts[i] = his[i];
                    SaveAllButtonTexts(texts);
                }
            }

            return texts;
        }

        // All twelve are this window's own now - nothing here is written back to the Msg buttons.
        private void SaveButtonText(int index, string text)
        {
            SaveAllButtonTexts(_buttonTexts);
        }

        private static void SaveAllButtonTexts(string[] texts)
        {
            SaveBank(texts, ShowingBank);
        }

        // -- THE ; AND ' KEYS ------------------------------------------------------------------------
        //
        // Two more macros per set, sent by the ; and ' keys while the keyer is open (N1MM's keys, his
        // request 2026-12-01; ; because many keyboards have no Insert). One setting holds all three
        // sets: { "Off": [";", "'"], "Run": [...], "Sp": [...] }.
        //
        // NOTHING SAVED YET: ; starts as that set's F5 then F2 (his call and the exchange) and ' as its
        // F3 with {LOG} (TU and log) - what N1MM's two keys do. From the first save they are his own.
        internal static readonly string[] ExtraKeyNames = { ";", "'" };

        internal static string[] LoadExtraKeys(Bank bank)
        {
            try
            {
                string json = Properties.Settings.Default.CwKeyerExtraKeysJson;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var all = JsonConvert.DeserializeObject<Dictionary<string, string[]>>(json);
                    string[] saved;
                    if (all != null && all.TryGetValue(bank.ToString(), out saved) && saved != null)
                    {
                        var texts = new string[ExtraKeyNames.Length];
                        for (int i = 0; i < texts.Length; i++) texts[i] = i < saved.Length ? (saved[i] ?? string.Empty) : string.Empty;
                        return texts;
                    }
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            string[] keys = LoadBank(bank);
            string f2 = (keys[1] ?? string.Empty).Trim();
            string f3 = (keys[2] ?? string.Empty).Trim();
            string f5 = (keys[4] ?? string.Empty).Trim();

            string semicolon = (f5 + " " + f2).Trim();
            string apostrophe = f3;
            if (!CwMacroMarks.CwMacroLogsQso(apostrophe)) apostrophe = (apostrophe + " {LOG}").Trim();
            return new[] { semicolon, apostrophe };
        }

        internal static void SaveExtraKeys(Dictionary<Bank, string[]> sets)
        {
            try
            {
                var all = new Dictionary<string, string[]>();
                string json = Properties.Settings.Default.CwKeyerExtraKeysJson;
                if (!string.IsNullOrWhiteSpace(json))
                {
                    var old = JsonConvert.DeserializeObject<Dictionary<string, string[]>>(json);
                    if (old != null) all = old;
                }

                foreach (var pair in sets)
                {
                    var texts = new string[ExtraKeyNames.Length];
                    for (int i = 0; i < texts.Length; i++)
                        texts[i] = pair.Value != null && i < pair.Value.Length ? (pair.Value[i] ?? string.Empty) : string.Empty;
                    all[pair.Key.ToString()] = texts;
                }

                Properties.Settings.Default.CwKeyerExtraKeysJson = JsonConvert.SerializeObject(all);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        internal static void SaveBank(string[] texts, Bank bank)
        {
            var own = new string[ButtonCount];
            for (int i = 0; i < ButtonCount; i++)
            {
                own[i] = texts != null && i < texts.Length ? (texts[i] ?? string.Empty) : string.Empty;
            }

            try
            {
                Properties.Settings.Default[BankSettingName(bank)] = JsonConvert.SerializeObject(own);
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // PRESSED BY ITS F-KEY. F1 to F12 while this window is the one in front, and forwarded here
        // from the main window while the keyer is open - see HandleGlobalFunctionKey. Nothing about
        // the send is different from a mouse click on the same button.
        internal void PressButton(int index)
        {
            if (index < 0 || index >= ButtonCount) return;
            SendButton(index);
        }

        // -- A CQ THAT REPEATS WHILE ITS KEY WAS HELD (his request, 2026-12-20) - see MainWindow.MsgRepeat --

        internal Action<Key> FKeyPressed;             // an F-key pressed in this window
        internal Func<int, bool> PressTakenByRepeat;  // a press while one repeats; true when it only stops it
        internal Action TypedInRow;

        // Space while a message counts down to its next send: it stops that, and is not typed. See
        // MainWindow.SpaceStopsRepeat.
        internal Func<bool, bool> SpaceTakenByRepeat;
        private bool _sentByRepeat;
        private int _repeatingKey = -1;

        internal Button KeyButton(int index)
        {
            return index >= 0 && index < ButtonCount ? _buttons[index] : null;
        }

        internal string ButtonText(int index)
        {
            return index >= 0 && index < ButtonCount ? _buttonTexts[index] ?? string.Empty : string.Empty;
        }

        // Sent again by the program: nobody pressed, so the keyboard stays where he is typing.
        internal void SendAgain(int index)
        {
            _sentByRepeat = true;
            try { PressButton(index); }
            finally { _sentByRepeat = false; }
        }

        // Orange for as long as it repeats, the silences included, like the Msg buttons. -1: none.
        internal void ShowRepeating(int index)
        {
            int before = _repeatingKey;
            if (before == index) return;
            _repeatingKey = index;

            if (before >= 0 && _buttons[before] != null)
            {
                _buttons[before].ClearValue(BackgroundProperty);
                PaintSetKey(before);
                PaintCqButton();
            }
            if (index >= 0 && _buttons[index] != null)
            {
                _buttons[index].Background = RepeatingBrush;
                PaintKeyWriting(index);
            }
        }

        private static readonly Brush RepeatingBrush = MakeRepeatingBrush();

        private static Brush MakeRepeatingBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC9, 0x57));
            brush.Freeze();
            return brush;
        }

        // -- OFF / RUN / S&P, ON THE BAR -----------------------------------------------------------
        //
        // It was three radio buttons behind the gear, which is three clicks and a dialog away - and a
        // man switches between running and searching many times in an evening, mid-QSO, with one hand
        // on the paddle. It belongs where he can see which of the three he is in and change it in one
        // press, and that is the bar he is already looking at for the speed.
        //
        // THE LIT ONE IS THE ONE HE IS IN, in the same green that lights the button Enter will press,
        // so the bar and the buttons under it say the same thing in the same colour.
        private Button _esmOffBtn;
        private Button _esmRunBtn;
        private Button _esmSpBtn;

        private UIElement BuildEsmSelector()
        {
            // GEN, NOT OFF. The word was about the Enter key alone, and this choice now carries a
            // whole set of twelve with it - the everyday macros, as against the contest pair beside
            // it. "General" is what that set is; "Off" said only what it was not.
            _esmOffBtn = EsmChoiceButton("Gen",
                "Your everyday twelve macros, and Enter does what it always did.");
            _esmRunBtn = EsmChoiceButton("Run",
                "You are calling CQ. Enter sends button 1 (CQ); with a callsign in the form, button 2 "
                + "(his call and your exchange); then button 3 (TU), which logs the QSO.");
            _esmSpBtn = EsmChoiceButton("S&P",
                "You are answering others. With his callsign typed in, Enter sends button 4 (your own "
                + "callsign), then button 2 (your exchange), then button 3 (TU), which logs the QSO.");

            _esmOffBtn.Click += (s2, e2) => SetEsm(false, false);
            _esmRunBtn.Click += (s2, e2) => SetEsm(true, false);
            _esmSpBtn.Click += (s2, e2) => SetEsm(true, true);

            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            panel.Children.Add(_esmOffBtn);
            panel.Children.Add(_esmRunBtn);
            panel.Children.Add(_esmSpBtn);

            RefreshEsmChoice();
            // 6 to the next frame, not 12 (his request, 2026-12-03): this frame sits further right, which also
            // leaves the "CW Keyer" name more room.
            var frame = (FrameworkElement)GroupFrame(panel);
            frame.Margin = new Thickness(0, 0, 6, 0);
            return frame;
        }

        // TWO QUESTIONS, TWO FRAMES. Five words in a row on one bar read as five separate switches;
        // rounded off in pairs they read as what they are - what ENTER does, and WHEN the text goes out.
        // A thin line of the bar's own colour darkened, so it groups without shouting.
        private static UIElement GroupFrame(UIElement inner)
        {
            var frame = new Border
            {
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                BorderBrush = GroupEdgeBrush,
                Padding = new Thickness(3, 1, 3, 1),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = inner
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(frame, true);

            return frame;
        }

        private static readonly Brush GroupEdgeBrush = MakeGroupEdgeBrush();

        private static Brush MakeGroupEdgeBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0x06, 0x2A, 0x2C));
            brush.Freeze();
            return brush;
        }

        private Button EsmChoiceButton(string text, string tip)
        {
            return new Button
            {
                Content = text,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(7, 0, 7, 0),
                Margin = new Thickness(2, 0, 0, 0),
                Height = 24,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = tip
            };
        }

        // Written straight into the settings. The main window watches these two and moves its own green
        // hint the moment they change, so there is nothing to tell it.
        private void SetEsm(bool on, bool searchAndPounce)
        {
            try
            {
                Properties.Settings.Default.EsmEnabled = on;
                Properties.Settings.Default.EsmSearchAndPounce = searchAndPounce;
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // AND THE TWELVE FACES ARE THE SET THAT GOES WITH IT. Off used to leave the bank alone,
            // because it was only about the Enter key; it has a set of its own now, so all three
            // choices bring their own twelve up.
            ShowBank(ShowingBank);

            // RUN AND S&P NO LONGER TAKE THE CHOICE AWAY. They used to put this window back on Type,
            // because Enter cannot be in two places at once - and now it need not be: with something
            // written in the row Enter sends the row, and with the row empty Enter walks the contact.
            // See Box_PreviewKeyDown, where that rule lives.

            RefreshEsmChoice();
            _box.Focus();
        }

        // Which of the three this window has drawn. The bank itself is not a setting - it follows the
        // Off / Run / S&P choice - so what is remembered here is only what is on the screen, to save
        // reloading twelve buttons that have not changed.
        private Bank _bankShown = Bank.Run;

        internal void ShowBank(Bank bank)
        {
            if (_bankShown == bank) return;
            _bankShown = bank;

            ReloadButtonTexts();
        }

        // The faces come back from the setting - after a bank change, and after the editor has written
        // to it.
        internal void ReloadButtonTexts()
        {
            var texts = LoadButtonTexts();
            for (int i = 0; i < ButtonCount && i < texts.Length; i++)
            {
                _buttonTexts[i] = texts[i];
                RefreshButtonFace(i);
            }
        }

        // Also called from the main window: Ctrl+M switches ESM off and on from over there, and this bar
        // must not go on showing the one he has just left.
        internal void RefreshEsmChoice()
        {
            if (_esmOffBtn == null) return;

            bool on = false, sp = false;
            try
            {
                on = Properties.Settings.Default.EsmEnabled;
                sp = Properties.Settings.Default.EsmSearchAndPounce;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            PaintEsmChoice(_esmOffBtn, !on);
            PaintEsmChoice(_esmRunBtn, on && !sp);
            PaintEsmChoice(_esmSpBtn, on && sp);

            // Ctrl+M reaches here too, so the pair beside it has to be told as well.
            RefreshSendMode();
        }

        // THE YELLOW THE FREQUENCY WEARS. EditFieldBg is the token behind that mark, and its light-scheme
        // value is this - taken as a fixed colour rather than through the theme because this bar is one
        // colour in every scheme and its text is always black: the dark schemes turn that token into a
        // brown nobody could read black on.
        private static readonly Brush ChosenBrush = MakeChosenBrush();

        private static Brush MakeChosenBrush()
        {
            var brush = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0x00));
            brush.Freeze();
            return brush;
        }

        private static void PaintEsmChoice(Button button, bool chosen)
        {
            if (button == null) return;

            if (chosen) button.Background = ChosenBrush;
            else button.Background = Brushes.Transparent;
        }

        // -- TYPE / ENTER, ON THE BAR -------------------------------------------------------------
        //
        // Beside the ESM trio, and read the same way: the lit one is the one he is in. The two pairs
        // answer two different questions and both belong in front of him - what ENTER does, and WHEN
        // the text goes out.
        private Button _sendNowBtn;
        private Button _sendOnEnterBtn;

        private UIElement BuildSendModeSelector()
        {
            _sendNowBtn = EsmChoiceButton("Type",
                "Each character goes to the radio the moment you type it.");
            _sendOnEnterBtn = EsmChoiceButton("Enter",
                "Nothing goes out while you write. Type it, put macros in it, correct it - and the whole "
                + "line goes when you press Enter.");

            _sendNowBtn.Click += (s2, e2) => SetHoldForEnter(false);
            _sendOnEnterBtn.Click += (s2, e2) => SetHoldForEnter(true);

            var panel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            panel.Children.Add(_sendNowBtn);
            panel.Children.Add(_sendOnEnterBtn);

            RefreshSendMode();
            return GroupFrame(panel);
        }

        private void SetHoldForEnter(bool hold)
        {
            try
            {
                Properties.Settings.Default.CwKeyerHoldForEnter = hold;
                Properties.Settings.Default.Save();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // TURNING IT OFF SENDS WHAT IS ALREADY WRITTEN. Anything else would leave a line sitting
            // there that nothing will ever release - Enter no longer does, and he would have to clear it
            // by hand and wonder why.
            if (!hold) ReleaseTypedText();

            RefreshSendMode();
            _box.Focus();
        }

        private void RefreshSendMode()
        {
            if (_sendNowBtn == null) return;

            bool hold = HoldForEnter;
            PaintEsmChoice(_sendNowBtn, !hold);
            PaintEsmChoice(_sendOnEnterBtn, hold);

            // ENTER IS ON OFFER IN EVERY MODE NOW. It was refused while Run or S&P was on, because
            // the Enter key there walks the contact and a row waiting for it would never be released.
            // What decides is no longer the mode but the row: something written in it goes when Enter
            // is pressed, and with the row empty the same key walks the contact as before.
            _sendOnEnterBtn.IsEnabled = true;
            _sendOnEnterBtn.Opacity = 1.0;
            _sendOnEnterBtn.ToolTip = "Nothing goes out while you write. Type it, put macros in it, "
                                    + "correct it - and the whole line goes when you press Enter."
                                    + Environment.NewLine + Environment.NewLine
                                    + "With Run or S&P on and nothing written, Enter walks the contact "
                                    + "as it always does.";
        }

        // Our own caption: the title, then the gear, then the X. The gear is the way in to anything
        // this window ever needs asking about - today the history rows, tomorrow whatever else.
        // THE SETUP WIZARD'S TOUR of this window (MainWindow.TourCwKeyer) lights these.
        internal FrameworkElement WizSendLine, WizButtons, WizSpeed, WizFolder, WizGear, WizHandKey, WizOnTop;
        internal FrameworkElement WizBreakIn => _breakIn;
        internal FrameworkElement WizHistory => _history;
        internal FrameworkElement WizEsm => _esmOffBtn?.Parent as FrameworkElement;
        internal FrameworkElement WizSendMode => _sendNowBtn?.Parent as FrameworkElement;

        private Border BuildTitleBar()
        {
            var gearBtn = new Button
            {
                Content = "",
                FontSize = 16,

                // NARROWER THAN THE SHARED CAPTION WIDTH. That style is 42 wide for the main window's
                // own buttons, and 42 around a small gear glyph left a hole between it and the X.
                // Overridden here rather than in the style, which the main window's caption also wears.
                Width = 28,
                Style = Application.Current.Resources["CaptionButtonStyle"] as Style,
                Foreground = Brushes.Black,
                ToolTip = "CW keyer settings"
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(gearBtn, true);
            gearBtn.Click += (s, e) => ShowSettings(); WizGear = gearBtn;

            var closeBtn = new Button
            {
                Content = "",
                // Narrowed like the gear beside it: the shared 42 centres a small glyph, and the space
                // it leaves on the side facing the gear reads as a gap between the two.
                Width = 32,
                Style = Application.Current.Resources["CaptionCloseButtonStyle"] as Style,
                Foreground = Brushes.Black,
                ToolTip = "Close"
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(closeBtn, true);
            closeBtn.Click += (s, e) => Close();

            var right = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(right, Dock.Right);
            right.Children.Add(BuildEsmSelector());
            right.Children.Add(BuildSendModeSelector());

            // The radio's break-in, beside the speed - see BreakInButton.
            _breakIn = new BreakInButton { Pressed = () => { if (_breakInPress != null) _breakInPress(); } };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_breakIn, true);
            right.Children.Add(_breakIn);

            right.Children.Add(BuildSpeedReadout());
            WizSpeed = right.Children[right.Children.Count - 1] as FrameworkElement;
            right.Children.Add(gearBtn);
            right.Children.Add(closeBtn);

            // THE FLOOR FOLLOWS THE BAR (his screen, 2026-12-03): it was measured once as the window
            // opened, before the radio answered - BK-IN then appeared, and at the narrowest width it
            // covered "CW Keyer". Whenever these grow or shrink, the floor is measured again.
            right.SizeChanged += (s, e) => { if (e.WidthChanged) LockMinimumWidth(); };

            _titleText = new TextBlock
            {
                Text = "CW Keyer",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,

                // Close to the key beside it: the icon and the name are one label, and the bar has
                // four more things on it that want the room.
                Margin = new Thickness(5, 0, 0, 0),

                // EVERY THING ON THIS BAR SAYS WHAT IT IS. There are five of them now and none is more
                // than a word, so the bar has to answer for itself when the pointer rests on it.
                ToolTip = "Type here and the radio sends it. Ctrl+K closes this window."
            };
            _titleText.Foreground = Brushes.Black;
            var drawnKey = BuildStraightKeyIcon();
            ToolTipService.SetToolTip(drawnKey, "The CW keyer." + Environment.NewLine
                + "Hold the mouse down on this key to send, like a straight key (CW via COM port).");
            var keyIcon = MakeHandKey((FrameworkElement)drawnKey,
                                      () => _handKeyDown != null && _handKeyDown(),
                                      () => { if (_handKeyUp != null) _handKeyUp(); });

            // THE BAR IS THE WINDOW'S CAPTION (WindowChrome), and Windows takes every press on it for
            // itself: the key never heard the mouse, and a quick second press was a double-click on the
            // caption - the window maximised (he found it, 2026-11-26). The key takes its own presses,
            // as the gear and the close button do.
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(keyIcon, true);
            DockPanel.SetDock(keyIcon, Dock.Left);
            DockPanel.SetDock(_titleText, Dock.Left);
            RefreshTitle();

            // Keep on top: Log4OM's up arrow at the top-left (KeepOnTopButton, WindowBounds.cs) - the same
            // switch as Options > User Interface > Always on top. Black like everything else on this
            // pale bar. LockMinimumWidth measures the bar, so the window's floor grows by it on its own.
            var keepOnTop = new KeepOnTopButton
            {
                SettingName = "TopmostCwKeyer",
                Foreground = Brushes.Black,
                Margin = new Thickness(4, 0, 2, 0)
            };
            DockPanel.SetDock(keepOnTop, Dock.Left);
            WizHandKey = keyIcon;
            WizOnTop = keepOnTop;

            var bar = new DockPanel { LastChildFill = false };
            bar.Children.Add(right);
            bar.Children.Add(keepOnTop);
            bar.Children.Add(keyIcon);
            bar.Children.Add(_titleText);

            // The active macro folder, in a small frame after the title - see RefreshFolderName.
            _folderText = new TextBlock { FontSize = 16, FontWeight = FontWeights.Bold, Foreground = Brushes.Black };
            var folderTag = new Border
            {
                Child = _folderText,
                BorderBrush = GroupEdgeBrush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(6, 0, 6, 1),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "The macro set the keys send from. Change it in the Macros Editor, or with {MACROSET:name} in a macro."
            };
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(folderTag, true);
            DockPanel.SetDock(folderTag, Dock.Left);
            WizFolder = folderTag;
            RefreshFolderName();
            // FOLLOWS EVERY SAVE (his screen, 2026-12-01): it said Holyland while the title bar - and the
            // settings - said Main, because Save in CW Macros opened from the main window never told this
            // bar. Now any save of the sets redraws the name and the keys, as it does the title bar.
            Action onSetsSaved = () => Dispatcher.BeginInvoke(new Action(() => { ReloadButtonTexts(); RefreshFolderName(); }));
            MacroFolders.Saved += onSetsSaved;
            Closed += (s, e) => MacroFolders.Saved -= onSetsSaved;
            // A CLICK LISTS ALL THE SETS to pick the active one from (his request, 2026-12-01).
            folderTag.Cursor = System.Windows.Input.Cursors.Hand;
            RightClickHint.Mark(folderTag);   // the menu pointer: right-click opens the macros editor
            folderTag.ToolTip = "The macro set the keys send from. Click to pick another, right-click to edit the macros.";
            // Right-click opens CW Macros, as it does on the keys (his request, 2026-12-01).
            folderTag.PreviewMouseRightButtonUp += (s, e) => { e.Handled = true; ShowMacroEditor(); };
            folderTag.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                if (_switchFolder != null) MacroFolders.ShowPickList(folderTag, _switchFolder);
            };
            bar.Children.Add(folderTag);

            // The pale cyan of the CW keycaps, so the window is plainly part of the same set.
            // 40 high (was 32), so the 29-high key has the same room above it as below (his request,
            // 2026-11-26). CaptionHeight in the constructor matches it, so the whole bar still drags.
            var border = new Border { Height = TitleBarHeight, Child = bar, Background = CwKeyBrush };
            _titleBar = border;
            return border;
        }

        // WHAT THE GEAR OPENS. One question today. It is a window rather than a prompt box because
        // the next thing this keyboard needs asking about goes in here beside it, and a settings
        // window that already exists is easier to add a line to than one that has to be invented.
        private void ShowSettings()
        {
            var rowsBox = new TextBox
            {
                Text = HistoryRows().ToString(),
                FontSize = 16,
                Width = 70,
                Padding = new Thickness(4, 2, 4, 2),
                VerticalContentAlignment = VerticalAlignment.Center
            };

            var label = new TextBlock
            {
                Text = "Rows of sent text to show:",
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            
            // Second on the page now, under the clear-line setting, so it carries the gap between them.
            var row = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 18, 0, 0) };
            DockPanel.SetDock(label, Dock.Left);
            DockPanel.SetDock(rowsBox, Dock.Left);
            row.Children.Add(label);
            row.Children.Add(rowsBox);

            var secondsBox = new TextBox
            {
                Text = BreakSeconds().ToString(),
                FontSize = 16,
                Width = 70,
                Padding = new Thickness(4, 2, 4, 2),
                // Its own height, not the row's - the row was as tall as the button and link at its
                // right, and the box stretched to match (his screenshot, 2026-11-19).
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };

            var secondsLabel = new TextBlock
            {
                Text = "Clear send line after sending ended",
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            secondsLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            var secondsHint = new TextBlock
            {
                Text = "0 never clears it - everything sent stays on the one line.",
                FontSize = 16,
                Margin = new Thickness(0, 10, 0, 0)
            };
            secondsHint.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");

            var secondsRow = new DockPanel { LastChildFill = false };
            DockPanel.SetDock(secondsLabel, Dock.Left);
            DockPanel.SetDock(secondsBox, Dock.Left);
            // The unit sits after the number, where it is read: "... ended [3] Seconds".
            var secondsUnit = new TextBlock
            {
                Text = "Seconds",
                FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            secondsUnit.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            DockPanel.SetDock(secondsUnit, Dock.Left);

            secondsRow.Children.Add(secondsLabel);
            secondsRow.Children.Add(secondsBox);
            secondsRow.Children.Add(secondsUnit);

            // THE TWO WAYS OUT OF THIS WINDOW, ON THE FIRST LINE AND HARD RIGHT: the macros, and the
            // list of radios that can be keyed. Both are reasons a man opens this window, and at the
            // bottom - under a page of help - they were the last things he found.
            var topRight = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(20, 0, 24, 0)
            };
            // The link, and under it the Macros Editor button (added below).
            topRight.Children.Add(BuildRadioLink());
            topRight.VerticalAlignment = VerticalAlignment.Top;

            var okBtn = new Button { Content = "OK", FontSize = 16, Width = 90, Height = 32, IsDefault = true };
            var cancelBtn = new Button { Content = "Cancel", FontSize = 16, Width = 90, Height = 32, IsCancel = true, Margin = new Thickness(10, 0, 0, 0) };

            // In the MIDDLE, under the settings they close - the same as the macro editor's pair.
            var pair = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            pair.Children.Add(okBtn);
            pair.Children.Add(cancelBtn);

            // AND THE MACROS EDITOR BACK UP TOP, under the link (his hint, 2026-12-01): that corner stood
            // empty while the button sat alone at the bottom-left.
            var macrosBtn = (FrameworkElement)BuildMacroEditorButton();
            // Its left edge under the link's left edge (his arrow, 2026-12-01), not right-aligned.
            macrosBtn.HorizontalAlignment = HorizontalAlignment.Left;
            macrosBtn.Margin = new Thickness(0, 12, 0, 0);
            topRight.Children.Add(macrosBtn);

            var buttons = new Grid { Margin = new Thickness(0, 18, 0, 0) };
            buttons.Children.Add(pair);

            // THE LINK AND THE BUTTON STAND BESIDE THE THREE SETTINGS ROWS, not inside the first one:
            // in it, the two of them would make that row as tall as both and push the rest down.
            var settingsRows = new StackPanel();
            settingsRows.Children.Add(secondsRow);
            settingsRows.Children.Add(secondsHint);
            settingsRows.Children.Add(row);
            var top = new Grid();
            top.Children.Add(settingsRows);
            top.Children.Add(topRight);

            var stack = new StackPanel { Margin = new Thickness(16) };
            stack.Children.Add(top);
            stack.Children.Add(BuildHelp());
            stack.Children.Add(buttons);

            var dialog = new Window
            {
                Title = "CW Keyer Settings",

                // A fixed width and a height that follows the content: the help below wraps its
                // second column, and a column that may wrap has to be told how wide it is. WIDER
                // SINCE THE HELP WENT INTO TWO COLUMNS - the keys on the left, everything that may go
                // in a text on the right - which is what the width has to carry now.
                Width = 1000,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,

                // GROWS TO ITS CONTENT, BUT NOT PAST THE SCREEN. The list of radios made this dialog
                // half as tall again, and SizeToContent has nothing to stop it at the bottom of the
                // monitor - what goes over the edge is the OK button. Capped, with the scroller taking
                // over from there, exactly as the message boxes do it.
                Content = new ScrollViewer
                {
                    Content = stack,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                    MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 120)
                }
            };
            dialog.SetResourceReference(BackgroundProperty, "WindowBg");
            UseBigTooltips(dialog);

            okBtn.Click += (s, e) =>
            {
                // A number in range or nothing at all. Anything else leaves the setting as it was
                // rather than quietly picking a row count the operator did not ask for.
                if (!int.TryParse((rowsBox.Text ?? string.Empty).Trim(), out int rows) || rows < 1 || rows > 5)
                {
                    HolyMessageBox.ShowWarning("Type a whole number of rows, from 1 to 5.",
                                               "CW Keyer Settings", dialog);
                    return;
                }

                if (!int.TryParse((secondsBox.Text ?? string.Empty).Trim(), out int seconds) || seconds < 0)
                {
                    HolyMessageBox.ShowWarning("Type a whole number of seconds, or 0 to never start a new line.",
                                               "CW Keyer Settings", dialog);
                    return;
                }

                Properties.Settings.Default.CwKeyboardHistoryRows = rows;
                Properties.Settings.Default.CwKeyboardBreakSeconds = seconds;
                try { Properties.Settings.Default.Save(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                ApplyHistoryRows();
                dialog.DialogResult = true;
            };

            // WHERE HE LEFT IT, like every other window in the program. It opened centred on the
            // keyer every time, which on a two-monitor desk means dragging it off the keyer again
            // on every visit. CenterOwner still decides the FIRST one, before there is anything
            // remembered.
            WindowBounds.Attach(dialog, "CwKeyerSettings");

            dialog.ShowDialog();
            _box.Focus();
        }

        // THE STANDARD SET. The eight texts most CW contesters use, written with the macros so they
        // fill themselves in - and in the order ESM expects: 1 is the CQ, 2 the exchange, 3 the TU,
        // 4 your own callsign. A new installation starts with the first four already set to these;
        // they are here for everybody else, whose buttons were filled in long before the macros
        // existed. The button that writes them is in the macro editor, where the macros are.
        internal static readonly string[] StandardTexts =
        {
            "CQ TEST {MYCALL} {MYCALL} TEST",
            "{CALL} {SENTRST} {EXCH}",
            "TU {MYCALL} TEST {LOG}",
            "{MYCALL}",
            "{CALL}",
            "AGN?",
            "NR?",
            "QSO B4"
        };

        // THE SAME SET, SEARCH-AND-POUNCE. One key is different and it is the first: in Run, F1 calls
        // CQ; hunting, he has found somebody else calling and what he sends is his own callsign. The
        // rest is what he says once the other man comes back, which is the same either way.
        internal static readonly string[] StandardSpTexts =
        {
            "{MYCALL}",
            "{SENTRST} {EXCH}",
            "TU {MYCALL} {LOG}",
            "{MYCALL}",
            "{CALL}",
            "AGN?",
            "NR?",
            "QSO B4"
        };

        // WHAT IS WRITTEN ON THE KEYCAP. Without these the button face shows the macro itself - which
        // is honest, but "CQ TEST {MYCALL} {MYCALL} TEST" in a small button is a wall of text, and in a
        // contest the eye wants one word.
        internal static readonly string[] StandardLabels =
        {
            "CQ",
            "Exch",
            "TU",
            "My Call",
            "His Call",
            "AGN?",
            "NR?",
            "QSO B4"
        };

        // THE WAY TO ALL TWENTY-EIGHT. Right-clicking a button still edits that one text, which is what
        // a man does mid-contest; this is for sitting down with the whole set. Loud on purpose - white
        // on the blue the Log Fixer uses for the thing a window is FOR - because it is the reason most
        // operators open this window at all.
        private UIElement BuildMacroEditorButton()
        {
            var button = NewMacroEditorButton();
            button.HorizontalAlignment = HorizontalAlignment.Right;
            button.Click += (s, e) => ShowMacroEditor();

            return button;
        }

        // THE ONE LOOK FOR THIS BUTTON, wherever it is: here, and in the main window's Msg editor
        // (he asked for the same size and colour there, 2026-11-19).
        internal static Button NewMacroEditorButton()
        {
            return new Button
            {
                Content = "Macros Editor",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x0D, 0x47, 0xA1)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(16, 6, 16, 6),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "The twelve keyer buttons in both banks, and the four Msg buttons, in one table."
            };
        }

        private void ShowMacroEditor()
        {
            ShowMacroEditor(null, -1);
        }

        // With a key to frame in red - see CwMacroEditorWindow.ShowSpot.
        private void ShowMacroEditor(CwMacroEditorWindow.Spot? spot, int index)
        {
            if (_getSharedText == null || _setSharedText == null) return;

            var editor = new CwMacroEditorWindow(this, _getSharedText, _setSharedText);
            if (spot.HasValue) editor.ShowSpot(spot.Value, index);
            if (editor.ShowDialog() != true) return;

            // The faces follow what he wrote, whichever bank is showing.
            ReloadButtonTexts();
        }

        // ── THE WAY TO THE LIST, NOT THE LIST ───────────────────────────────────
        //
        // Which radios can be keyed is a REFERENCE: nothing on it is chosen or changed, and a page of
        // it in the middle of a settings dialog is a page standing between a man and the two boxes he
        // came to alter. It lives under Help now, and this is the door to it - here, because this is
        // where he is standing when the question occurs to him.
        private UIElement BuildRadioLink()
        {
            var line = new TextBlock
            {
                Margin = new Thickness(0, 8, 0, 0),
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            var hyper = new System.Windows.Documents.Hyperlink(
                            new System.Windows.Documents.Run("Which radios can send CW"));
            hyper.Click += (s, e) => CwRadiosWindow.Show(this);
            line.Inlines.Add(hyper);
            line.Inlines.Add(new System.Windows.Documents.Run("   — also under Help."));
            line.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");

            return line;
        }

        // -- WPM ##, READ FROM THE RADIO AND TURNED BY THE WHEEL --------------------------------
        //
        // BOTH WAYS ROUND. The radio is asked once a second and the number is whatever it answers, so
        // the speed knob on the radio moves it; and a notch of the wheel over the number is one word
        // a minute the other way, sent to the radio.
        //
        // THE WHEEL WAS TAKEN OFF ONCE, and the asking is what lets it come back. Setting the speed
        // always worked - the radio keyed at what it was sent - but the knob resumes from ITS own
        // last number, so one nudge of it threw the sent speed away while the readout went on showing
        // the number the program had sent. Two controls for one setting and no way to tell which had
        // spoken last. Now whichever of them speaks, the bar is telling the truth again within a
        // second.
        //
        // TURNED, NOT TYPED. A little faster, a little slower, is how an operator thinks about it -
        // no Enter to press and no half-typed number to undo.
        //
        // IN THE TITLE BAR, because it is changed and glanced at in the middle of a QSO. Behind the
        // gear it would be three clicks and a dialog, which is not a thing anybody does while sending.

        private TextBlock _wpmText;
        private Border _wpmNumberBox;
        private int _wpm;

        private UIElement BuildSpeedReadout()
        {
            var holder = new Border
            {
                Margin = new Thickness(0, 0, 10, 0),

                // FIVE PIXELS FURTHER RIGHT than it sat, and the same five taken off the other side
                // so the patch is no wider: the word, the number and the arrows move, the gear beside
                // them and everything to the left of them stay where they are.
                Padding = new Thickness(11, 0, 1, 0),
                Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center
            };

            // Nothing to show on a radio this program cannot ask.
            if (_speedRange == null) return holder;

            int low, high;
            Limits(out low, out high);
            if (high == 0) return holder;

            // TWO DASHES UNTIL THE RADIO HAS ANSWERED, which is a moment - the question goes out as
            // the window opens. It used to start at a remembered number, and a remembered number is
            // exactly the thing this readout exists to stop showing: it read 22 while the radio keyed
            // at 10 and looked no different from the truth.
            _wpm = 0;

            var wpmLabel = new TextBlock
            {
                Text = "WPM",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black,
                VerticalAlignment = VerticalAlignment.Center
            };

            _wpmText = new TextBlock
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.Black,
                VerticalAlignment = VerticalAlignment.Center
            };
            RefreshSpeedText();

            // THE WORD AND THE NUMBER ARE TWO PIECES only so the number can be redrawn on its own as
            // the speed changes. The margin keeps the two together: "WPM 26" reads as one thing, not
            // as a caption and a number that happen to be near each other.
            _wpmNumberBox = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(3, 0, 3, 0),
                Margin = new Thickness(3, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _wpmText
            };

            // THE ARROWS ARE THE WHOLE POINT OF SHOWING IT AS A NUMBER. A wheel over a piece of text
            // is not something anybody expects, so it is said rather than left to be discovered - and
            // said beside the number, which is the only place the wheel does anything.
            var hint = new TextBlock
            {
                Text = "⇅",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.DimGray,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 0, 0)
            };

            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(wpmLabel);
            line.Children.Add(_wpmNumberBox);
            line.Children.Add(hint);

            // ScrollNS, the same cursor the frequency readouts and the cluster's Live Scale list
            // wear: everywhere in this program that the wheel moves a number, the pointer says so the
            // same way.
            holder.Cursor = System.Windows.Input.Cursors.ScrollNS;
            holder.ToolTip = "The radio's keyer speed, as the radio itself reports it."
                           + Environment.NewLine + Environment.NewLine
                           + "Roll the wheel over it to change it: " + low + " to " + high
                           + " words a minute."
                           + Environment.NewLine + Environment.NewLine
                           + "The speed knob on the radio does the same job. Whichever you turn last "
                           + "wins, and this number follows both.";

            holder.Child = line;
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(holder, true);

            // On the whole patch, so it answers wherever the pointer is when the question occurs to
            // him.
            holder.MouseWheel += (s2, e2) =>
            {
                Nudge(e2.Delta > 0 ? 1 : -1);
                e2.Handled = true;
            };

            // AND IT SAYS SO BEFORE THE WHEEL IS ROLLED. The yellow marks the number, because the
            // number is what changes; the pointer marks the whole patch, because anywhere on it - the
            // word, the number, the arrows - answers the wheel. Nobody has to aim at the digits.
            holder.MouseEnter += (s2, e2) => _wpmNumberBox.Background = WheelZoneBrush;
            holder.MouseLeave += (s2, e2) => _wpmNumberBox.Background = Brushes.Transparent;

            // ASKED THE MOMENT THE WINDOW IS UP, not on the first tick a second later: the operator
            // opens this window and looks straight at the number.
            Dispatcher.BeginInvoke(new Action(AskRadioItsSpeed), DispatcherPriority.Loaded);

            return holder;
        }

        // What the radio itself will accept - an Elecraft starts at 8, an Icom stops at 48. A number
        // outside it is a number that was misread, and is dropped rather than shown.
        private void Limits(out int low, out int high)
        {
            _speedRange(out low, out high);
        }

        // His speed in, the speed being sent out: a macro with > or < in it changes it for a while.
        internal Func<int, int> SpeedShown;

        private void RefreshSpeedText()
        {
            int shown = _wpm > 0 && SpeedShown != null ? SpeedShown(_wpm) : _wpm;
            if (_wpmText != null)
                _wpmText.Text = shown > 0 ? shown.ToString(CultureInfo.InvariantCulture) : "--";
        }

        // -- ONE NOTCH, ONE WORD A MINUTE --------------------------------------------------------
        //
        // NOTHING UNTIL THE RADIO HAS SAID WHERE IT IS. A notch has to move a number by one, and
        // there is no moving a number that reads --. So the wheel does nothing while the readout is
        // still waiting for its first answer: sending a speed of our own choosing at that moment is
        // exactly the guess this readout was rebuilt to stop making.
        //
        // AND IT STOPS AT WHAT THE RADIO ACCEPTS - an Elecraft starts at 8, an Icom stops at 48 -
        // because a speed outside the maker's own range is a speed the radio may do anything with.
        private void Nudge(int by)
        {
            if (_setSpeed == null || _wpm <= 0) return;

            int low, high;
            Limits(out low, out high);
            if (high == 0) return;

            int wanted = _wpm + by;
            if (wanted < low) wanted = low;
            if (wanted > high) wanted = high;
            if (wanted == _wpm) return;

            _wpm = wanted;
            RefreshSpeedText();

            // THE NUMBER MOVES FIRST, THEN THE RADIO IS TOLD. A notch that waited for the radio to
            // answer before it showed anything would feel like a wheel with a stone in it.
            _setUtc = DateTime.UtcNow;
            try { _setSpeed(_wpm); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // AND A MOMENT'S QUIET AFTER SENDING. A question can already be on the wire when the wheel is
        // turned, and its answer is the OLD speed - so without this the number would jump back for a
        // second and then forward again. After that the radio's word is the truth once more, wheel or
        // knob, whichever spoke last.
        private static readonly TimeSpan SettleAfterSet = TimeSpan.FromSeconds(2);
        private DateTime _setUtc = DateTime.MinValue;

        // -- THE NUMBER FOLLOWS THE RADIO ------------------------------------------------------
        //
        // The radio is ASKED, over and over, and what it answers is what stands in the readout. Turn
        // the speed knob on the radio and the number here follows within a second.
        //
        // AND THE PROGRAM NEVER SETS IT, which is why asking is enough. Setting it from here did work
        // - the radio keyed at the speed it was sent - but the number BEHIND THE KNOB stayed where it
        // was, so the first nudge of the knob threw the sent speed away and went back to the radio's
        // own. One control that the other silently undoes is worse than one control; so the knob is
        // the control, and this window reports it.
        //
        // ONCE A SECOND, AND NOT WHILE ANYTHING IS BEING SENT. A question on the wire in the middle
        // of a message is a question competing with the text for the same wire, and the text is the
        // thing that must not stutter.
        //
        // AND IT STOPS ASKING A RADIO THAT WILL NOT ANSWER. Not every radio the program keys can
        // be asked its speed - a maker that publishes no command for it has none, and there is no
        // arguing with that. Those radios are keyed exactly as before and the readout simply stays
        // at --, which is honest. What must not happen is a question every second for the whole
        // evening on a wire the CW itself is using, so after ten unanswered tries it gives up.
        private static readonly TimeSpan AskSpeedEvery = TimeSpan.FromSeconds(1);
        private const int AskSpeedGiveUpAfter = 10;
        private DateTime _speedAskedUtc = DateTime.MinValue;
        private int _speedAsksUnanswered;

        // Set at the moment the radio comes off air - see WatchTransmitState. It lets one question
        // past the two guards below, both of which are about a wire that is busy: the wire is not
        // busy any more, whatever the row on the screen still shows.
        private bool _askSpeedNow;

        private void AskRadioItsSpeed()
        {
            if (_askSpeed == null || _wpmText == null) return;

            if (!_askSpeedNow)
            {
                if ((_box.Text ?? string.Empty).Length > 0 || _inFlight.Count > 0) return;
                if (DateTime.UtcNow < _radioBusyUntil) return;
                if (DateTime.UtcNow - _speedAskedUtc < AskSpeedEvery) return;
            }

            if (_speedAsksUnanswered >= AskSpeedGiveUpAfter) { _askSpeedNow = false; return; }

            _askSpeedNow = false;

            _speedAskedUtc = DateTime.UtcNow;
            _speedAsksUnanswered++;

            try { _askSpeed(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The speed the radio is really at, shown without being sent back to it.
        internal void ShowSpeed(int wpm)
        {
            if (_wpmText == null || wpm <= 0) return;

            // AN ANSWER OF ANY KIND MEANS THE RADIO IS TALKING, even one that says what the readout
            // already shows - so the tries start counting from nothing again and the asking goes on.
            _speedAsksUnanswered = 0;
            if (wpm == _wpm) return;

            // See SettleAfterSet: an answer to a question asked before the wheel was turned says
            // where the radio WAS, and would pull the readout back off the notch just made.
            if (DateTime.UtcNow - _setUtc < SettleAfterSet) return;

            int low, high;
            Limits(out low, out high);
            if (wpm < low || wpm > high) return;

            _wpm = wpm;
            RefreshSpeedText();
        }

        // WHAT THE KEYS DO, AND WHAT MAY GO IN A TEXT: the one place the operator already opens to
        // change how this window behaves. Every line is something the window does that nothing on its
        // face announces - a key with no button, a button whose second meaning is on the right mouse
        // button, or a macro that shows itself only once it has been typed into a text.
        //
        // TWO COLUMNS SIDE BY SIDE, because the macro list has outgrown the keys. One under the other
        // they had become a page to scroll through; the gear window is widened to carry them abreast.
        private UIElement BuildHelp()
        {
            var keys = new[]
            {
                new[] { "F1 to F12",    "Press the twelve buttons, 1 to 12, while this window is open - even when you are typing in the main window." },
                new[] { ";  and  '",    "Each sends its own macro, from Gen, Run or S&P as the bar shows. Write them in the Macros Editor, under F12." },
                new[] { "Ctrl+K",       "Closes this window. On the main window it opens it." },
                new[] { "Ctrl+M",       "Turns Enter Sends Message off and on - the Gen / Run / S&P choice on this window's bar. It comes back on the side it was last used on." },
                new[] { "Escape",       "Stops the radio now and drops whatever has not gone out. What has already gone stays in the record." },
                new[] { "Backspace",    "Takes back only what has not gone out yet." },
                // "Mouse click" alone left the operator asking "click on what?" - the row named no
                // target at all. The buttons are named in the right-hand cell rather than the left,
                // which is shared with every other row and would be squeezed to fit the longest label.
                new[] { "Mouse click",  "On one of the keyer's macro buttons: puts its text into the typing row, and it goes out from there." },
                new[] { "Right-click",  "On one of the keyer's macro buttons: edits its text." }
            };

            // BOTH SPELLINGS OF EACH, because until now only the single character was shown and the
            // long form was written down nowhere but in the source. A man who writes his messages in
            // N1MM types {MYCALL} and {EXCH}; HolyLogger has always understood them, and had no way of
            // telling him so. {ZONE} is ours - N1MM keeps the zone inside {EXCH} and has no macro of
            // its own for it - and it is the one that still works with no contest selected.
            var macros = new[]
            {
                new[] { "*  or  {MYCALL}", "Your Station Callsign." },
                new[] { "!  or  {CALL}",   "The DX Callsign." },
                new[] { "#  or  {EXCHANGE#}", "The serial number you are sending. Needs contest mode." },
                new[] { "$  or  {EXCH}",   "The rest of your sent exchange. Needs contest mode." },
                new[] { "{ZONE}",          "Your CQ zone. Works with or without contest mode." },
                new[] { "{SENTRST}",       "The RST you are sending." },
                new[] { "{SENTRSTCUT}",    "The same, always with 9 sent as N (599 = 5NN), even when Short numbers is off." },
                new[] { "{GRID}",          "Your My Locator." },
                new[] { "{GRIDSQUARE}",    "His DX Locator." },
                new[] { "{NAME}",          "His Name." },
                new[] { "{LASTCALL}",      "The callsign of the last QSO logged." },
                // The four joined signs, as N1MM writes them (his request, 2026-12-12).
                new[] { "+  or  {AR}",     "Sends <AR>: end of message." },
                new[] { "=  or  {BT}",     "Sends <BT>: a pause between parts." },
                new[] { "]  or  {SK}",     "Sends <SK>: end of contact." },
                new[] { "[  or  {AS}",     "Sends <AS>: please wait." },
                new[] { ">  or  <",        "In a macro only: > is 1 WPM faster from there on, < is 1 WPM slower. 5NN >>>5NN<<< sends the second 5NN 3 WPM faster. The closing signs are written for you." },
                new[] { "^",               "Joins the letters after it into one sign: ^VE sends <VE>. In the typing line it goes out after the next space." },
                new[] { "{LOG}",           "Logs the QSO, the same as pressing Add. It keys nothing itself, so TU {LOG} sends TU and logs. A text that is only {LOG} logs without transmitting." },
                new[] { "{WIPE}",          "Clears the entry form, the same as pressing Clear. It keys nothing either." },
                new[] { "{MACROSET:name}",      "After the text has gone out, makes that macro set active - e.g. {MACROSET:CONTEST}. Keys nothing." },
                new[] { "{RUN:name}",           "Starts a program on this computer, with shortcuts like {CALL} filled in. Click {RUN:name} in CW Macros to choose the program. Keys nothing." }
            };

            // ONE RUN OF ROWS, NOT TWO LISTS SIDE BY SIDE. Keys left and macros right left the left
            // column ending half way down the window while the right ran on past the bottom of it.
            // The rows now flow: the left column is filled first, and what will not fit continues in
            // the right, headings included - so both columns end at about the same depth.
            var rows = new List<HelpRow>();
            rows.Add(HelpRow.Heading("What the keys do"));
            foreach (string[] k in keys) rows.Add(HelpRow.Pair(k[0], k[1]));
            rows.Add(HelpRow.Heading("What you can put in a text"));
            foreach (string[] m in macros) rows.Add(HelpRow.Pair(m[0], m[1]));

            int split = HelpSplitPoint(rows);
            var leftRows = rows.Take(split).ToList();
            var rightRows = rows.Skip(split).ToList();

            // The break can fall in the middle of a section. A column that opens with rows standing
            // under no heading at all says nothing about what they are, so the heading comes across
            // with them.
            if (rightRows.Count > 0 && !rightRows[0].IsHeading)
            {
                string section = leftRows.Where(r => r.IsHeading).Select(r => r.Label).LastOrDefault();
                if (!string.IsNullOrEmpty(section))
                {
                    rightRows.Insert(0, HelpRow.Heading(section + " (continued)"));
                }
            }

            Grid leftTable = BuildHelpTable(leftRows);
            Grid rightTable = BuildHelpTable(rightRows);
            AddHelpExample(rightTable, rightTable.RowDefinitions.Count);   // last of the flow

            var both = new Grid();
            both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            both.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Grid.SetColumn(leftTable, 0);
            both.Children.Add(leftTable);
            Grid.SetColumn(rightTable, 2);
            both.Children.Add(rightTable);

            var separated = new Border
            {
                BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = new Thickness(0, 18, 0, 0),
                Padding = new Thickness(0, 14, 0, 0),
                Child = both
            };
            separated.SetResourceReference(Border.BorderBrushProperty, "MutedTextBrush");
            return separated;
        }

        // A row of the help: either a heading, or a label and what it means.
        private sealed class HelpRow
        {
            public string Label;
            public string Meaning;
            public bool IsHeading;

            public static HelpRow Heading(string text)
            {
                return new HelpRow { Label = text, IsHeading = true };
            }

            public static HelpRow Pair(string label, string meaning)
            {
                return new HelpRow { Label = label, Meaning = meaning };
            }
        }

        // WHERE THE LEFT COLUMN ENDS. Counting rows would not do it - one row of the list is a single
        // short line and another wraps to three - so each row is weighed by how many lines it is
        // likely to take at this column width, and the break comes as soon as the left half is full.
        // A row added or reworded later moves the break by itself, with nothing to remember here.
        private static int HelpSplitPoint(List<HelpRow> rows)
        {
            const double CharsPerLine = 44;   // the meaning column at half of a 1000-wide window

            var weights = new double[rows.Count];
            double total = 0;

            for (int i = 0; i < rows.Count; i++)
            {
                double lines = rows[i].IsHeading
                    ? 1.6                                    // a heading plus the space under it
                    : Math.Max(1, Math.Ceiling((rows[i].Meaning ?? string.Empty).Length / CharsPerLine));
                weights[i] = lines;
                total += lines;
            }

            double running = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                running += weights[i];

                // Never break just after a heading: a heading at the foot of a column with its first
                // row over in the other one reads as a heading over nothing.
                if (running >= total / 2 && !rows[i].IsHeading) return i + 1;
            }

            return rows.Count;
        }

        private static TextBlock HelpHeading(string text)
        {
            var heading = new TextBlock
            {
                Text = text,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 0, 0, 8)
            };
            heading.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return heading;
        }

        // One column of the help: bold label, a gap, and the wrapping meaning; a heading spans the lot.
        private static Grid BuildHelpTable(IEnumerable<HelpRow> rows)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            int i = 0;
            foreach (HelpRow row in rows)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                if (row.IsHeading)
                {
                    TextBlock heading = HelpHeading(row.Label);

                    // Space above it, unless it is the first thing in the column - there the rule
                    // above the whole block is the separation.
                    heading.Margin = new Thickness(0, i == 0 ? 0 : 14, 0, 8);
                    Grid.SetRow(heading, i);
                    Grid.SetColumn(heading, 0);
                    Grid.SetColumnSpan(heading, 3);
                    grid.Children.Add(heading);
                    i++;
                    continue;
                }

                var key = new TextBlock
                {
                    Text = row.Label,
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 3, 0, 3)
                };
                key.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                Grid.SetRow(key, i);
                Grid.SetColumn(key, 0);
                grid.Children.Add(key);

                var meaning = new TextBlock
                {
                    Text = row.Meaning,
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 3, 0, 3)
                };
                meaning.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                Grid.SetRow(meaning, i);
                Grid.SetColumn(meaning, 2);
                grid.Children.Add(meaning);
                i++;
            }

            return grid;
        }

        // ONE LINE OF IT ACTUALLY DONE, with this station's own callsign in it rather than a made-up
        // one - the macros are far easier to believe when the answer on the right is the operator's
        // own call. A station callsign that is not filled in yet leaves the example unexpanded.
        private void AddHelpExample(Grid grid, int row)
        {
            const string before = "CQ CQ DE ";
            const string after = " K";

            string mine = _expandMacros != null ? (_expandMacros("*") ?? string.Empty).Trim() : string.Empty;
            if (mine.Length == 0) return;   // no Station Callsign yet - an example with a hole in it teaches nothing

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var label = new TextBlock
            {
                Text = "Example",
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 10, 0, 3)
            };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            Grid.SetRow(label, row);
            Grid.SetColumn(label, 0);
            grid.Children.Add(label);

            var line = new TextBlock
            {
                FontSize = 16,
                FontFamily = new FontFamily("Consolas"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 3)
            };
            line.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");

            // The * on the left and the callsign it turned into on the right are both in the same
            // blue, so the eye pairs them without a word of explanation.
            line.Inlines.Add(new Run(before));
            line.Inlines.Add(new Run("*") { Foreground = SentBrush });
            line.Inlines.Add(new Run(after + "  =  " + before));
            line.Inlines.Add(new Run(mine) { Foreground = SentBrush });
            line.Inlines.Add(new Run(after));
            Grid.SetRow(line, row);
            Grid.SetColumn(line, 2);
            grid.Children.Add(line);
        }

        protected override void OnClosed(EventArgs e)
        {
            _pump.Stop();
            base.OnClosed(e);
        }
    }

    // ── WHICH RADIOS CAN SEND CW, AS A PAGE OF ITS OWN ──────────────────────────────
    //
    // Reached from Help, and from a link in the CW Keyer's settings. It sat inside those settings at
    // first, which put a page of reading between the operator and the two boxes he had opened the
    // dialog to change.
    //
    // HIS OWN RADIO COMES FIRST and in the accent colour, because it is the only line he is really
    // asking about. The four makers follow, for the day he is choosing a radio or helping somebody
    // else with one.
    // ONE PAGE, TWO QUESTIONS. "Can my radio send CW" and "can my radio play a recorded voice
    // message" are the same question asked about a different command, and they want the same page:
    // his own radio first, the makers under it, and a line saying where the list came from. Written
    // once and told what to say, rather than copied and left to drift apart.
    internal sealed class CwRadiosWindow : Window
    {
        internal static void Show(Window owner)
        {
            new CwRadiosWindow(
                "Which radios can send CW",
                main => main.CwKeyingForThisRadio(),
                new[]
                {
                    new[] { "Icom",     "IC-705, IC-7300, IC-7300MK2, IC-7610, IC-9700" },
                    new[] { "Kenwood",  "TS-480, TS-590S, TS-590SG, TS-890S, TS-990S" },
                    new[] { "Elecraft", "K3, K3S, K4, KX2, KX3" },
                    new[] { "Yaesu",    "FT-891, FT-991, FT-991A, FTDX10, FTDX101D, FTDX101MP, FT-710" }
                })
            { Owner = owner }.ShowDialog();
        }

        // ── WHICH RADIOS CAN PLAY A RECORDED VOICE MESSAGE ──────────────────────────────────────
        //
        // The four Msg buttons do not record anything and send no audio: they tell the radio to play
        // a message its owner recorded into the radio itself. Every model below was read out of its
        // maker's own command document - Icom's CI-V Reference Guides and the IC-7300 Full Manual
        // (command 28 00, "Transmits the Voice TX memory content"), Yaesu's CAT Operation Reference
        // Manuals ("PB PLAY BACK"), Kenwood's PC Control Command Reference Guides ("PB", voice and
        // CW message playback) and Elecraft's Programmer's References.
        //
        // NOT EVERY RADIO OF A MAKE. An IC-7100 records voice messages and plays them from its own
        // keys, but its CI-V guide has no command for it, so it is not here.
        internal static void ShowVoice(Window owner)
        {
            new CwRadiosWindow(
                "Which radios can play a voice message",
                main => main.VoiceMessageForThisRadio(),
                new[]
                {
                    new[] { "Icom",     "IC-705, IC-7300, IC-7300MK2, IC-7610, IC-7760, IC-9700" },
                    new[] { "Kenwood",  "TS-590S, TS-590SG, TS-480 (three messages, not four)" },
                    new[] { "Elecraft", "K3, K3S, K4" },
                    new[] { "Yaesu",    "FT-891, FT-991, FT-991A, FTDX10, FTDX101D, FTDX101MP, "
                                        + "FT-710, FTDX3000" }
                })
            { Owner = owner }.ShowDialog();
        }

        private readonly Func<MainWindow, string> _answerForThisRadio;
        private readonly string[][] _makers;

        private CwRadiosWindow(string title, Func<MainWindow, string> answerForThisRadio, string[][] makers)
        {
            _answerForThisRadio = answerForThisRadio;
            _makers = makers;

            Title = title;
            Width = 620;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            SetResourceReference(BackgroundProperty, "WindowBg");

            var stack = new StackPanel { Margin = new Thickness(18, 16, 18, 16) };
            stack.Children.Add(Body());

            var close = new Button
            {
                Content = "Close",
                FontSize = 16,
                Height = 34,
                MinWidth = 110,
                Margin = new Thickness(0, 16, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center,
                IsDefault = true,
                IsCancel = true
            };
            close.Click += (s, e) => Close();
            stack.Children.Add(close);

            // Grows to its content, but never past the screen: what goes over the bottom edge of a
            // monitor is the Close button.
            Content = new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                MaxHeight = Math.Max(300, SystemParameters.WorkArea.Height - 120)
            };
        }

        private UIElement Body()
        {
            var box = new StackPanel();

            // Asked of the main window, the only place that knows what OmniRig is running. Reached
            // through the owner where there is one, and by looking for it where there is not - this
            // window opens both from Help and from the keyer, which is itself owned by the main window.
            string rigName = null, mine = null;
            try
            {
                MainWindow main = Owner as MainWindow;
                if (main == null && Owner != null) main = Owner.Owner as MainWindow;
                if (main == null && Application.Current != null)
                    main = Application.Current.Windows.OfType<MainWindow>().FirstOrDefault();
                if (main != null)
                {
                    rigName = main.ConnectedRigName();
                    mine = _answerForThisRadio(main);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // TWO LINES, NOT ONE. The radio's name and the answer about it were run together, and the
            // name - the thing he is looking for - was buried in the middle of a sentence. The name
            // stands on its own line and the answer sits under it.
            if (!string.IsNullOrEmpty(rigName))
            {
                var yours = new TextBlock
                {
                    Text = "Your radio: " + rigName,
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 2)
                };
                yours.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                box.Children.Add(yours);
            }

            if (!string.IsNullOrEmpty(mine))
            {
                var answer = new TextBlock
                {
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 14)
                };

                // THE ANSWER IS THE FIRST WORD, so it is the word carrying the weight. He came here
                // to learn yes or no, and the rest is why - which he reads afterwards, or not at all.
                //
                // Matched on "Yes" or "No" followed by a stop or a comma, and no further: "No radio
                // is connected" opens with the same two letters and is not an answer about a radio's
                // commands at all, so bolding its "No" would be answering a question nobody asked.
                var opening = System.Text.RegularExpressions.Regex.Match(mine, @"^(Yes|No)[.,]");
                if (opening.Success)
                {
                    answer.Inlines.Add(new System.Windows.Documents.Run(opening.Value)
                    {
                        FontWeight = FontWeights.Bold
                    });
                    answer.Inlines.Add(new System.Windows.Documents.Run(mine.Substring(opening.Length)));
                }
                else
                {
                    answer.Inlines.Add(new System.Windows.Documents.Run(mine));
                }

                answer.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                box.Children.Add(answer);
            }

            // ── THE MODELS, EACH ONE READ OUT OF ITS MAKER'S OWN DOCUMENT ────────────────────────
            //
            // Not from memory and not from what a forum says. Every model here was checked against the
            // manufacturer's published command reference:
            //
            //   Icom      CI-V Reference Guides (IC-705, IC-7610, IC-9700, IC-7300MK2) and the IC-7300
            //             Full Manual: command 17, "Send CW messages", up to 30 characters.
            //   Kenwood   PC Control Command References (TS-480, TS-590S/SG, TS-890S, TS-990S):
            //             "KY - Converts the entered characters into morse code while keying."
            //   Elecraft  Programmer's References (K3S/K3/KX3/KX2 rev. G5, K4 rev. D5):
            //             "KY*[text];" - 24 characters on the K3 family, 60 on the K4.
            //   Yaesu     CAT References (FT-991, FT-991A, FT-891, FTDX101): KY plays back a memory
            //             and takes a digit. There is no command that keys typed text.
            //
            // A SHORT LIST ON PURPOSE. It is the popular radios, not every model ever made: a list that
            // tries to be complete from memory is a list with mistakes in it, and a mistake here tells
            // a man his radio cannot do something it can.
            var makers = _makers;

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            for (int i = 0; i < makers.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var maker = new TextBlock
                {
                    Text = makers[i][0],
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 4, 0, 4)
                };
                maker.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                Grid.SetRow(maker, i);
                Grid.SetColumn(maker, 0);
                grid.Children.Add(maker);

                var what = new TextBlock
                {
                    Text = makers[i][1],
                    FontSize = 16,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 4, 0, 4)
                };
                what.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                Grid.SetRow(what, i);
                Grid.SetColumn(what, 2);
                grid.Children.Add(what);
            }

            box.Children.Add(grid);

            var note = new TextBlock
            {
                Text = "Every model above was checked in its own maker's command manual. The list is the "
                     + "popular radios rather than every model ever made - if yours is missing, ask for "
                     + "it with Help \u2192 Support and it can be checked and added.",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 14, 0, 0)
            };
            note.SetResourceReference(TextBlock.ForegroundProperty, "MutedTextBrush");
            box.Children.Add(note);

            return box;
        }
    }

    /// <summary>
    /// THE RADIO'S BREAK-IN, SHOWN AND CHANGED (his request, 2026-11-27). Green with the setting when
    /// break-in is on, red and slowly blinking when it is off - then CW sent from here makes only a
    /// sidetone and nothing goes out. Each press asks the main window for the radio's next setting.
    /// Hidden while the radio has not said (a radio whose CAT cannot tell, or one not answering).
    /// One class for the CW Keyer window's bar and the lite keyer on the main bar.
    /// </summary>
    internal sealed class BreakInButton : Border
    {
        // What the main window tells it: -1 unknown (hidden), 0 off, 1 semi, 2 full, 3 on (a radio
        // that has only on and off).
        internal const int Unknown = -1, Off = 0, Semi = 1, Full = 2, On = 3;

        private static readonly Brush OnBrush = FrozenBrush(Color.FromRgb(0x2E, 0x7D, 0x32));
        private static readonly Brush OffBrush = FrozenBrush(Color.FromRgb(0xC6, 0x28, 0x28));

        private static Brush FrozenBrush(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }

        private readonly TextBlock _text;
        private readonly DispatcherTimer _blink;
        private int _state = Unknown;

        internal Action Pressed;

        internal BreakInButton()
        {
            _text = new TextBlock
            {
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Child = _text;
            CornerRadius = new CornerRadius(4);
            Padding = new Thickness(6, 0, 6, 0);
            Height = CwKeyboardWindow.HandKeyWidth;      // as high as the red key
            Margin = new Thickness(0, 0, 10, 0);
            VerticalAlignment = VerticalAlignment.Center;
            Cursor = Cursors.Hand;
            Visibility = Visibility.Collapsed;
            ToolTip = "The radio's break-in. Click for the next setting." + Environment.NewLine
                    + "With break-in off, CW sent from here does not go on the air.";

            // SLOW: a second on, a second dimmed - noticed without being a nuisance.
            _blink = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1000) };
            _blink.Tick += (s, e) => Opacity = Opacity > 0.5 ? 0.25 : 1.0;

            MouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;       // on the keyer's bar: not a drag of the window
                try { if (Pressed != null) Pressed(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };

            Unloaded += (s, e) => _blink.Stop();
            Loaded += (s, e) => { if (_state == Off) _blink.Start(); };
        }

        internal void Show(int state)
        {
            if (state == _state) return;
            _state = state;

            if (state == Unknown)
            {
                _blink.Stop();
                Opacity = 1.0;
                Visibility = Visibility.Collapsed;
                return;
            }

            _text.Text = state == Off ? "BK-IN OFF" : state == Semi ? "BK-IN SEMI" : state == Full ? "BK-IN FULL" : "BK-IN ON";
            Background = state == Off ? OffBrush : OnBrush;
            Visibility = Visibility.Visible;

            if (state == Off) _blink.Start();
            else { _blink.Stop(); Opacity = 1.0; }
        }
    }
}
