using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    internal struct LASTINPUTINFO
    {
        public uint cbSize;

        public uint dwTime;
    }
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        #region INotifyProprtyChanged
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string propertyName)
        {
            if (PropertyChanged != null)
            {
                PropertyChanged(this, new PropertyChangedEventArgs(propertyName));
            }
        }
        #endregion

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool SetForegroundWindow(IntPtr hWnd);

        DataAccess dal;
        EntityResolver rem;
        // Read-only overlay that renders the frequency as ##.### (3 decimals) when the field is
        // not being edited. The underlying TB_Frequency keeps the full-precision source value,
        // so logging, heartbeat, and ADIF are unaffected — only the on-screen display is shortened.
        TextBlock TB_FrequencyDisplay;

        // Tracks the last-applied bounds of the "Received Confirmation" overlay so
        // ConfirmationStripHelper can skip re-arranging it when layout is already stable.
        private Rect _confirmationStripLastRect = Rect.Empty;

        public ObservableCollection<QSO> Qsos;
        public ObservableCollection<QSO> FilteredQsos;

        // Rows in FilteredQsos that come from the ACTIVE log's copy-target (shown for reference, painted
        // light blue, never counted or editable). Tracked by object reference — QSO.Equals compares by
        // content-hash, so a copied contact would otherwise be mistaken for its original.
        private HashSet<QSO> _foreignFilterRows;
        private sealed class RefEq : IEqualityComparer<QSO>
        {
            public static readonly RefEq Instance = new RefEq();
            public bool Equals(QSO a, QSO b) => ReferenceEquals(a, b);
            public int GetHashCode(QSO o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
        }

        private string _NumOfQSOs;
        public string NumOfQSOs
        {
            get { return _NumOfQSOs; }
            set
            {
                _NumOfQSOs = value;
                OnPropertyChanged("NumOfQSOs");
            }
        }

        private string _NumOfGrids;
        public string NumOfGrids
        {
            get { return _NumOfGrids; }
            set
            {
                _NumOfGrids = value;
                OnPropertyChanged("NumOfGrids");
            }
        }

        private string _NumOfDXCCs;
        public string NumOfDXCCs
        {
            get { return _NumOfDXCCs; }
            set
            {
                _NumOfDXCCs = value;
                OnPropertyChanged("NumOfDXCCs");
            }
        }

        private string _Score;
        public string Score
        {
            get { return _Score; }
            set
            {
                _Score = value;
                OnPropertyChanged("Score");
            }
        }

        private string _UploadProgress;
        public string UploadProgress
        {
            get { return _UploadProgress; }
            set
            {
                _UploadProgress = value;
                OnPropertyChanged("UploadProgress");
            }
        }

        private string _UploadProgressTitle;
        public string UploadProgressTitle
        {
            get { return _UploadProgressTitle; }
            set
            {
                _UploadProgressTitle = value;
                OnPropertyChanged("UploadProgressTitle");
            }
        }

        // Cancellation sources for the long-running spinner operations that the user can Stop
        // (Remove Duplicates, Full-Log QRZ Service). Non-null only while the operation runs.
        private CancellationTokenSource _dedupCts;
        private CancellationTokenSource _qrzCts;

        private string _Version;
        public string Version
        {
            get { return _Version; }
            set
            {
                _Version = value;
                OnPropertyChanged("Version");
            }
        }

        private string _Country;
        public string Country
        {
            get { return _Country; }
            set
            {
                _Country = value;
                OnPropertyChanged("Country");
            }
        }

        private string _Continent;
        public string Continent
        {
            get { return _Continent; }
            set
            {
                _Continent = value;
                OnPropertyChanged("Continent");
            }
        }

        private string _Prefix;
        public string Prefix
        {
            get { return _Prefix; }
            set
            {
                _Prefix = value;
                OnPropertyChanged("Prefix");
            }
        }

        private string _FName;
        public string FName
        {
            get { return _FName; }
            set
            {
                _FName = value;
                OnPropertyChanged("FName");
            }
        }

        public string QRZLat { get; set; }
        public string QRZLon { get; set; }
        public string QRZGrid { get; set; }

        private string _SessionKey;
        public string SessionKey
        {
            get { return _SessionKey; }
            set
            {
                _SessionKey = value;
            }
        }

        private bool isRemoteServerLiveLog = false;
        private bool isInitializeComponentsComplete = false;
        private bool hasRestoredMainWindowBounds = false;

        public bool isNetworkAvailable { get; set; }

        HolyLogParser _holyLogParser;
        // UNUSED: Process field was declared but never used in the codebase.
        // If you need to launch QRZ processes in the future, uncomment this:
        // Process QRZProcess;

        LogUploadWindow logupload = null;
        SignboardWindow signboard = null;
        private bool _signboardLocatorWired;
        TimerWindow timerscreen = null;
        MatrixWindow matrix = null;

        // ── THE RADIOS THAT CAN PLAY A RECORDED VOICE MESSAGE BY CAT ────────────────────────────
        //
        // The four Msg buttons record nothing and send no audio. They tell the radio to play back a
        // message its owner recorded into the radio itself, which is why each one is a single short
        // command - and why it can only work on a radio whose maker provided such a command.
        //
        // EVERY LINE HERE WAS READ OUT OF THE MAKER'S OWN DOCUMENT. Not from a forum, not from
        // another logger's source, and not from memory:
        //
        //   Icom      IC-7300 Full Manual (p. 19-8) and the CI-V Reference Guides for the IC-705,
        //             IC-7300MK2, IC-9700 and IC-7760:
        //             "28 00 - Transmits the Voice TX memory content (01=T1 to 08=T8,
        //             0x00=Cancel TX)".
        //   Yaesu     CAT Operation Reference Manuals for the FTDX10, FTDX101MP/D, FT-891, FT-991,
        //             FT-991A, FT-710 and FTDX3000, which all carry the same command:
        //             "PB PLAY BACK - 0: DVS (Playback Stop), 1 to 5: DVS CH 1 to 5 Playback Start".
        //   Kenwood   PC Control Command Reference Guides for the TS-480 and TS-590S/SG:
        //             "PB - sets and reads the voice and CW message playback status", where 0 stops
        //             and 1 upwards plays a channel. Four channels on a TS-590, three on a TS-480.
        //   Elecraft  K4 Programmer's Reference rev. D5: "PB (DVR Message Playback) - PBn; where n
        //             is message number 1 to 8. PB0; will cancel any dvr action".
        //             K3S/K3/KX3/KX2 Programmer's Reference rev. G5, Table 7: the K3 has no message
        //             command at all. Its messages are played by pressing its own M1 to M4 keys,
        //             which from here means switch emulation - and there is no documented way to
        //             stop one once it is playing.
        //
        // WHY NOT EVERY RADIO OF A MAKE. The command belongs to the radio, not to the maker. An
        // IC-7100 records voice messages and plays them from its own keys, but its CI-V guide has
        // no command 28 and never did - so an IC-7100 is not on this list, and its owner is told so
        // rather than being left pressing a button that does nothing. Same for the older Icoms.
        //
        // WHAT THIS REPLACED. Nine lines typed in by hand with no document behind any of them. The
        // K3's five commands were five unrelated front-panel switches - VFO A/B, REV, A>B, PRE and
        // AGC - so pressing Msg1 on a K3 swapped his VFOs and stopping a message changed his AGC.
        // Three of the nine keys ("K3", "FTDX3000", "FT-891 - DATA") are not names OmniRig ever
        // reports, so those rows could never match a radio at all. Kenwood was missing entirely.

        // The Icom models whose own CI-V guide carries command 28. Compared against the name with
        // its punctuation taken out (see VoiceModelKey), and by the START of that name, because
        // OmniRig lists one radio several times - "IC-7610", "IC-7610-DATA", "IC-7610-DATA-FIL1"
        // are one transceiver, and "IC-7300MK2" is a radio in its own right that begins the same
        // way as the IC-7300 and carries the same command.
        private static readonly string[] IcomVoiceModels = { "IC705", "IC7300", "IC7610", "IC9700", "IC7760" };

        // The Yaesu models whose CAT manual carries the PB command. Matched the same way, which is
        // what lets "FT-891 - WA2FZW", "FTdx3000" and "FTDX-3000-DATA" - all names in OmniRig's own
        // rig list - reach the radio they name.
        private static readonly string[] YaesuVoiceModels = { "FT710", "FT891", "FT991", "FTDX10", "FTDX3000" };

        // OMNIRIG'S NAME, REDUCED TO THE MODEL. Its rig list carries an entry per way of using a
        // radio and per author who contributed a file: "IC-9700-SAT", "FT-891 - WA2FZW", "FTdx3000",
        // "Elecraft K3". Taking out the spaces, the dashes and the maker's name leaves the model,
        // and a table matched on that turns nobody away over a suffix.
        private static string VoiceModelKey(string rigType)
        {
            string name = (rigType ?? string.Empty).Trim().ToUpperInvariant();
            if (name.StartsWith("ELECRAFT", StringComparison.Ordinal))
                name = name.Substring("ELECRAFT".Length);

            var model = new StringBuilder(name.Length);
            foreach (char c in name)
                if (char.IsLetterOrDigit(c)) model.Append(c);

            return model.ToString();
        }

        private static RadioVoiceCommandProfile VoiceProfileFor(string rigType)
        {
            string key = VoiceModelKey(rigType);
            if (key.Length == 0) return null;

            // ICOM. One command for every model that has it, and only the address changes. The
            // address is asked of OmniRig's own rig file rather than kept in a table here, so it is
            // the same number OmniRig is obeying - including on a radio whose owner changed it in
            // the Set mode to run two Icoms at once.
            if (IcomVoiceModels.Any(m => key.StartsWith(m, StringComparison.Ordinal)))
            {
                string address = GetIcomCivAddress(rigType);
                if (address == null) return null;

                string head = "FE FE " + address + " E0 28 00 ";
                return new RadioVoiceCommandProfile(head + "01 FD", head + "02 FD", head + "03 FD",
                                                    head + "04 FD", head + "00 FD");
            }

            if (YaesuVoiceModels.Any(m => key.StartsWith(m, StringComparison.Ordinal)))
                return new RadioVoiceCommandProfile("PB01;", "PB02;", "PB03;", "PB04;", "PB00;");

            // KENWOOD. Four messages on a TS-590 and three on a TS-480, so on a TS-480 the fourth
            // button has nothing to play and is left empty - which it says for itself when pressed,
            // instead of sending the radio a channel it does not have.
            if (key.StartsWith("TS590", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("PB1;", "PB2;", "PB3;", "PB4;", "PB0;");
            if (key.StartsWith("TS480", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("PB1;", "PB2;", "PB3;", null, "PB0;");

            // ELECRAFT. K3 before K4 would match neither, so both are asked by name. The K3 line is
            // switch emulation - Table 7 of the Programmer's Reference - and carries no stop.
            if (key.StartsWith("K4", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("PB1;", "PB2;", "PB3;", "PB4;", "PB0;");
            if (key.StartsWith("K3", StringComparison.Ordinal))
                return new RadioVoiceCommandProfile("SWT21;", "SWT31;", "SWT35;", "SWT39;", null);

            return null;
        }

        private int? pendingVoiceMessageNumber;
        private int? activeVoiceMessageNumber;
        private DateTime pendingVoiceMessageDeadlineUtc;

        // THE END OF A MESSAGE IS LOOKED FOR FIVE TIMES A SECOND WHILE ONE IS GOING OUT (his report,
        // 2026-11-19: "I cannot send again this macro only after 5 seconds"). It was looked for only
        // when the radio reported a change, and the CW end needs a second look after the radio has
        // gone quiet - which nothing triggered, so it waited for the 5-second CAT tick. Until then the
        // button still counted as sending, and pressing it sent Stop. Stops itself once nothing is
        // going out, so an idle program asks the radio nothing extra.
        private System.Windows.Threading.DispatcherTimer _msgEndWatch;

        private void WatchMessageEnd()
        {
            if (_msgEndWatch == null)
            {
                _msgEndWatch = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(200)
                };
                _msgEndWatch.Tick += (s, e) =>
                {
                    if (!pendingVoiceMessageNumber.HasValue && !activeVoiceMessageNumber.HasValue)
                    {
                        _msgEndWatch.Stop();
                        return;
                    }
                    try { UpdateVoiceMessageState(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
            }
            if (!_msgEndWatch.IsEnabled) _msgEndWatch.Start();
        }
        private static readonly SolidColorBrush VoiceMessageDefaultBrush = new SolidColorBrush(Color.FromRgb(0xE6, 0xCC, 0xFF));
        private static readonly SolidColorBrush VoiceMessageActiveBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xC9, 0x57));

        // The one ESM will send if Enter is pressed now. GREEN, where the transmitting orange above is
        // orange: one says "this is what goes next", the other "this is going out". Told apart at a
        // glance is the whole point of showing either.
        private static readonly SolidColorBrush EsmNextBrush = new SolidColorBrush(Color.FromRgb(0x9E, 0xE4, 0x93));

        // CW sending monitor: visualises the keyed text with a blinking cursor advancing in sync
        // with the radio. The radio does not report keying progress, so the cursor is driven by a
        // self-calibrated WPM estimate (cwLearnedWpm), refined after each transmission from the real
        // elapsed TX time divided by the message's PARIS unit count.
        private CwSendMonitorWindow cwSendMonitor;
        private bool cwMonitorCursorStarted;
        private double cwMonitorTotalUnits;
        private DateTime cwMonitorStartUtc;
        private double cwLearnedWpm = 20.0;

        // Has that number ever been MEASURED, or is it still the figure it started life with? The
        // pacing is happy either way - it has to work from the first message - but nothing should be
        // SHOWN to the operator as the radio's speed until the radio has actually told us.
        private bool cwWpmMeasured;

        // The two states of the main-window QRZ icon: the normal blue globe when QRZ.com is
        // reachable/logged in, and the grayed globe when there is no connection to QRZ.com.
        // Swapped by SetQrzConnected().
        BitmapImage qrz_on_path = new BitmapImage(new Uri("Images/qrz.png", UriKind.Relative));
        BitmapImage qrz_off_path = new BitmapImage(new Uri("Images/qrz_off.png", UriKind.Relative));
        // Loaded as pack URIs (not filesystem-relative): these PNGs are compiled <Resource>s and are
        // NOT copied to bin\Images, so a relative Uri would throw when used as an OpacityMask brush.
        BitmapImage lock_path = new BitmapImage(new Uri("pack://application:,,,/Images/lock.png"));
        BitmapImage unlock_path = new BitmapImage(new Uri("pack://application:,,,/Images/unlock.png"));

        // Static compiled regex for N1MM+ UDP parsing (performance optimization)
        private static readonly Regex N1MMTxFreqRegex = new Regex(@"<TXFreq>(.*)?<", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex N1MMModeRegex = new Regex(@"<Mode>(.*)?<", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        string MachineName = "Default";

        public MainWindow()
        {
            Log.Warn("STARTUP " + Log.SinceLaunch() + "  main window: building");
            MachineName = Environment.MachineName;
            // Must run before ANYTHING reads the settings that used to be loose files (the QRZ photo
            // bounds right below, the cluster ones when the cluster is built later).
            MigrateLegacyFileSettings();
            LoadQrzPhotoWindowBoundsFromDisk();

            Qsos = new ObservableCollection<QSO>();
            // Point the resolver at the updatable cty.dat (seeded from the embedded copy on first
            // run) before any EntityResolver is created, so the whole app uses the same file.
            CtyDatService.Initialize();
            // And at Club Log's copy, so CountryLookup can consult it. Both must be pointed at their
            // files before the first lookup is built.
            ClublogCtyService.Initialize();
            rem = new EntityResolver();
            Log.Step("ctor: country files + entity resolver");
            InitializeComponent();
            Log.Step("ctor: XAML built");

            // Build the View > Color Scheme submenu from the palette's scheme registry, and
            // re-paint code-colored areas (QSO rows) whenever the theme changes.
            BuildColorSchemeMenu();
            ThemeManager.ThemeChanged += OnThemeChanged;

            // Overlay that shows the 3-decimal display while the box is not focused. Positioned to
            // sit exactly over TB_Frequency's text (its margin + border + left padding), at the same
            // font size, so switching between display and edit causes no visible jump.
            TB_FrequencyDisplay = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(222, 57, 0, 0),
                Width = 52,
                Height = 22,
                FontSize = 16,
                Foreground = System.Windows.Media.Brushes.Black,
                Background = System.Windows.Media.Brushes.Transparent,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            Grid.SetRow(TB_FrequencyDisplay, 1);
            AddLogGrid.Children.Add(TB_FrequencyDisplay);

            TB_Frequency.GotFocus += TB_Frequency_GotFocus;
            TB_Frequency.LostFocus += TB_Frequency_LostFocus;

            // Keep the "Received Confirmation" overlay tracking the LoTW..Paper QSL header group's
            // actual on-screen bounds — column widths change (Auto-sizing) and the window resizes.
            QSODataGrid.Loaded += (s, e) => UpdateConfirmationStripPosition();
            QSODataGrid.LayoutUpdated += (s, e) => UpdateConfirmationStripPosition();

            // The same five columns drag as one block and admit no column between them.
            ConfirmationColumnGroup.Attach(QSODataGrid);
            TB_DXCallsign.PreviewMouseLeftButtonDown += TB_DXCallsign_PreviewMouseLeftButtonDown;
            // Bindings populate after the constructor, so defer the first overlay refresh to Loaded
            // priority — by then the bound value is present and we can render its 3-decimal form.
            Dispatcher.BeginInvoke(new Action(UpdateFrequencyDisplay), System.Windows.Threading.DispatcherPriority.Loaded);
            Dispatcher.BeginInvoke(new Action(UpdateRigLabel), System.Windows.Threading.DispatcherPriority.Loaded);

            // The form background, contest frames etc. are DynamicResource-bound in XAML; only the
            // grid header style needs a one-time assignment (its background is dynamic from there).
            ApplyQsoTableHeaderBackgroundFromSettings();
            UpdateContestLabelContrast();

            // Restrict every text box in the app to English (ASCII) input only. Registered as a
            // class handler so it applies to all TextBoxes without wiring each one individually,
            // and blocks non-Latin scripts (e.g. Hebrew) whether typed or pasted.
            EventManager.RegisterClassHandler(typeof(TextBox), UIElement.PreviewTextInputEvent,
                new TextCompositionEventHandler(GlobalTextBox_EnglishOnly_PreviewTextInput));
            EventManager.RegisterClassHandler(typeof(TextBox), DataObject.PastingEvent,
                new DataObjectPastingEventHandler(GlobalTextBox_EnglishOnly_Pasting));

            isInitializeComponentsComplete = true;
            ApplyCallsignSuggestionRowsSetting();
            // The callsign index is NOT read here - see LoadCallsignIndexInBackground, started once
            // the window is up. It is 588,000 callsigns and nine seconds of disk.
            Log.Step("ctor: callsign index deferred");
            FetchCallsignListUpdateInfoFireAndForget();
            LoadNewCallsignsSet();
            Log.Step("ctor: new-callsigns set loaded");
            _callsignUploader = new CallsignUploader(AppDomain.CurrentDomain.BaseDirectory);
            _callsignUploader.TrySendFireAndForget();

            // Quietly check country-files.com for a newer cty.dat. A downloaded update lands on
            // disk and is picked up on the next launch; failures (offline etc.) are ignored.
            CheckCtyDatUpdateFireAndForget();

            // Same for Club Log's date-aware database, which is what lets an old QSO be named by the
            // entity that existed on its date. Needs an API key; without one this does nothing at all.
            CheckClublogCtyUpdateFireAndForget();

            // The cached LoTW user list is NOT read here - see LoadLotwUserListInBackground, started
            // once the window is up. It is a 6 MB file of 235,000 callsigns, it cost 310 ms of the
            // operator's wait, and nothing shows its yellow mark until the window is drawn.
            //
            // A worker started HERE was tried first and did not pay: it read its 6 MB while the
            // constructor carried on, and the very next step went from 74 ms to 303 ms - the same
            // lesson the callsign index taught. Out of the way, not merely off the thread.
            Log.Step("ctor: LoTW user list deferred");
            CheckLotwUpdateFireAndForget();
            // Its own mark: this call used to be counted inside the step below it, which is how the
            // UDP listeners looked more expensive than they were.
            Log.Step("ctor: LoTW update check started");

            // The program must not wait on the internet in order to appear. Windows' own answer - is any
            // adapter up - costs nothing and sends nothing, so it is what the program believes for the
            // first moment. The real probe then runs in the background and corrects the flag, the network
            // light and the QRZ icon when it replies. Being optimistic for that moment is the safe way
            // round: everything gated on this flag makes a network call that has its own timeout, whereas
            // starting out "offline" would have those features refuse to try on a machine that is online.
            isNetworkAvailable = NetworkInterface.GetIsNetworkAvailable();
            _ = Task.Run(async () =>
            {
                bool online = await Helper.CheckForInternetConnectionAsync().ConfigureAwait(false);
                await Dispatcher.InvokeAsync(() =>
                {
                    isNetworkAvailable = online;
                    if (NetworkFlag != null)
                        NetworkFlag.Fill = online ? new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x00))
                                                  : new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x00));
                    if (!online) SetQrzConnected(false);
                });
            });
            HeartbeatTimer.Tick += HeartbeatTimer_Tick;
            CallsignLookupDebounceTimer.Interval = TimeSpan.FromMilliseconds(CallsignLookupDebounceMs);
            CallsignLookupDebounceTimer.Tick += CallsignLookupDebounceTimer_Tick;
            // TWICE A SECOND, FOR EVER, ASKING THE RADIO A QUESTION IT WOULD HAVE ANSWERED BY ITSELF.
            //
            // This tick calls Rig.Status and Rig.RigType - COM calls into OmniRig - to decide whether to
            // dim one row of buttons, and then writes the same values back into the same properties. It
            // ran every 500 ms from the moment the program started until it closed, on mains and on
            // battery, whether or not a radio was connected.
            //
            // Everything it watches has an event: OmniRig raises StatusChange when the radio comes and
            // goes and ParamsChange when the mode changes, and this program already handles both. The
            // state is worked out THERE now (see OmniRigEngine_StatusChange / _ParamsChange).
            //
            // The timer stays as a safety net, at five seconds instead of half of one - a tenth of the
            // work - because the state also depends on the Mode box and on settings, and a stale dimmed
            // row that fixes itself within five seconds is a small price for not having to prove that
            // every one of those paths raises something.
            VoiceMessageAvailabilityTimer.Interval = TimeSpan.FromSeconds(5);
            VoiceMessageAvailabilityTimer.Tick += VoiceMessageAvailabilityTimer_Tick;
            VoiceMessageAvailabilityTimer.Start();
            _mapUpdateDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _mapUpdateDebounceTimer.Tick += (s, e) => { _mapUpdateDebounceTimer.Stop(); DoUpdateClusterSpotsOnMap(); };
            UpdateVoiceMessageAvailabilityState();
            checkForAutoUpload();

this.Title = title;
            TitlePrefix = title.TrimEnd();   // custom title bar shows this until UpdateActiveLogTitle runs
            // Macro Set's fixed place before the UTC clock follows the window's width and the names before it.
            TitleGrid.SizeChanged += (s2, e2) => PlaceTitleMacroSet();
            TitleLeftPanel.SizeChanged += (s2, e2) => PlaceTitleMacroSet();
            TitleMacroSetPanel.SizeChanged += (s2, e2) => PlaceTitleMacroSet();
            CopyLivePanel.SizeChanged += (s2, e2) => PlaceTitleMacroSet();
            CopyLivePanel.IsVisibleChanged += (s2, e2) => PlaceTitleMacroSet();
            UpdateTitleClock();
            // The active CW macro set is on the title bar - redrawn whenever the sets are saved, from
            // the CW Macros window, the keyer, or a {MACROSET:name} macro.
            MacroFolders.Saved += () => Dispatcher.BeginInvoke(new Action(() =>
            {
                UpdateProfileTitle();
                UpdateMessageButtonLabels();   // and the four keys' own colours (MacroColors), 2026-12-03
            }));

            NetworkFlagItem.Visibility = Properties.Settings.Default.ShowNetworkFlag ? Visibility.Visible : Visibility.Collapsed;
            UpdateShareIconVisibility();

            // Runs ONCE per newly-installed version: user.config lives in a per-version folder, so a new
            // build starts with UpdateSettings=true, pulls the previous settings forward, then clears it.
            // Remembered before the flag is cleared: the mirror below needs to know whether this is the
            // first start in a brand-new settings folder.
            bool firstRunOfThisIdentity = Properties.Settings.Default.UpdateSettings;

            if (Properties.Settings.Default.UpdateSettings)
            {
                Properties.Settings.Default.Upgrade();
                // AFTER Upgrade (which would otherwise carry the operator's old value forward): put the
                // settings listed below back to their defined defaults.
                ForceSettingsToDefault(SettingsForcedToDefaultOnUpgrade);
                Properties.Settings.Default.UpdateSettings = false;
                try
                {
                    Properties.Settings.Default.Save();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Failed to save settings after upgrade: {ex.Message}");
                }
            }

            // Settings.Upgrade() above only bridges versions WITHIN one install identity; when the
            // installed path/identity changes between releases it carries nothing, blanking the online-
            // service logins. Restore any that are missing from the identity-independent mirror, then
            // refresh the mirror so it always reflects the current logins. The credential half runs every
            // start, so the mirror recovers even a store that a bad upgrade left half-empty; the general
            // "every other setting" half runs only on the first start in a new settings folder, or it
            // undoes choices that happen to match a default (see CredentialStore.RestoreMissing).
            CredentialStore.RestoreMissing(firstRunOfThisIdentity);
            Log.Step("ctor: credentials restored");
            CredentialStore.Backup();
            // THE CW MACROS FROM THEIR SHARED FILE - the same in the VS build and the installed program
            // (his request, 2026-12-01). After the upgrade and the mirror above, so the file has the last word.
            MacroStore.Start();
            // 2026-11-25: the "LOG READ" mark below covered everything from here, ~2 s on 11,006 QSOs,
            // while the query itself takes 0.2-0.5 s. These marks split it so the log names the part.
            Log.Step("ctor: credentials backed up");

            // The owner's saved callsign / grid locator / Holyland square (Options > Personal Info) fill the main
            // window's boxes only where they are empty; see ContestHeaderStore.
            Contests.ContestHeaderStore.SeedPersonalFromMainWindowOnce();
            Contests.ContestHeaderStore.FillEmptyMainWindowFromPersonal();

            NormalizeEnterKeyBehaviorSettings();

            if (Properties.Settings.Default.isAutoCheckUpdates && isNetworkAvailable)
            {
                NotifyVersionUpToDate = false;
                // Defer the update check until after the main window is initialized and shown so any dialogs are
                // owned by the main window rather than the splash window (prevents them from being closed with the splash).
                Dispatcher.BeginInvoke(new Action(() => UpdatesMenuItem_Click(null, null)), DispatcherPriority.ApplicationIdle);
            }

            // THE FIRST RUN AFTER AN UPDATE SAYS WHAT CHANGED. Deferred like the update check above, so
            // the window it opens belongs to the main window and not to the splash - a dialog owned by
            // the splash is torn down with it. Runs whether or not automatic update checking is on:
            // this is about the version already installed, not about finding a newer one.
            // NOT WHILE DEVELOPING (user, 2026-09-05). The flag this reads is the moment the program
            // file was written, and every rebuild rewrites it - so a developer would be greeted as a
            // fresh install at every single build. The call is left out of Debug builds altogether;
            // Help > What's New opens the same window whenever it is wanted. An installed build is
            // unaffected: it shows once after an install, and never again until the next one.
#if !DEBUG
            Dispatcher.BeginInvoke(new Action(async () => await ShowWhatsNewIfVersionChanged()),
                                   DispatcherPriority.ApplicationIdle);
#endif

            this.Loaded += MainWindow_Loaded;
                Properties.Settings.Default.PropertyChanged += Settings_PropertyChanged;

            UpdateFreqModeRadios();
            UpdateTimeModeRadios();
            RefreshEsmHint();

            AdifHandlerWorker = new BackgroundWorker();
            AdifHandlerWorker.WorkerReportsProgress = true;
            // An import can be STOPPED. It reads, parses and saves in phases that each check
            // CancellationPending, so the Stop button on the progress spinner reaches it.
            AdifHandlerWorker.WorkerSupportsCancellation = true;
            AdifHandlerWorker.DoWork += AdifHandlerWorker_DoWork;
            AdifHandlerWorker.ProgressChanged += AdifHandlerWorker_ProgressChanged;
            AdifHandlerWorker.RunWorkerCompleted += AdifHandlerWorker_RunWorkerCompleted;
            
            TB_Exchange.IsEnabled = Properties.Settings.Default.validation_enabled;

            // Lock via IsReadOnly (not IsEnabled) so the field keeps full opacity — a disabled TextBox
            // dims to ~56%, which washed out the lock-blue background and greyed the text.
            ApplyStationBoxLock();
            setLockBtnState();

            TB_Comment.IsEnabled = !Properties.Settings.Default.isCommentLocked;
            setLockCommentBtnState();

            Log.Step("ctor: settings put into the boxes");
            try
            {
                dal = DataAccess.GetInstance();
            }
            catch (Exception e)
            {
                // WHAT TO DO ABOUT IT, not the database engine's own words. "attempt to write a
                // readonly database" is true and tells an operator nothing; it happened to one on the
                // first launch after installing, because the installer had not finished with the file.
                // The program waits and retries now, so reaching here means it really is stuck - and
                // then the two things worth saying are WHERE the file is and that closing everything
                // and starting again is the usual cure.
                HolyMessageBox.ShowError(
                    "HolyLogger cannot open your log database.\n\n"
                    + "If you have just installed or updated the program, give it a few seconds and "
                    + "start it again — the installer may not have finished with the file.\n\n"
                    + "The database is:\n"
                    + System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "4Z1KD", "HolyLogger", "logDB.db")
                    + "\n\nDetails: " + e.Message,
                    "Database Error", null, 620);
                System.Windows.Application.Current.Shutdown();
                return;
            }
            Log.Step("ctor: database opened");

            // A profile brought from another computer: its eQSL accounts go into the database now that
            // it is open (the rest of what it carried was applied at startup - see ProfileManager).
            ProfileManager.FinishMoveKit();

            // Resolve the active Log (first run forces creating the Main Log). Must happen before the
            // QSO list is loaded below, since the table shows only the active log's QSOs.
            if (!EnsureActiveLog())
            {
                System.Windows.Application.Current.Shutdown();
                return;
            }
            Log.Step("ctor: profile kit + active log chosen");

            bool item_found = false;
            foreach (ComboBoxItem item in CB_Mode.Items)
            {
                if ((string)item.Content == Properties.Settings.Default.Mode)
                {
                    CB_Mode.SelectedItem = item;
                    item_found = true;
                    break;
                }
            }
            if (!item_found)
            {
                CB_Mode.SelectedIndex = 0;
            }
            CB_Mode.Text = Properties.Settings.Default.Mode;

            // Initialize RST fields based on the selected mode
            ResetRstForMode();

            // The activity row's program list - the same eight names the Other window and the QSO
            // editor offer, from the one place that holds them.
            FillActivitySigList();

            TB_MyCallsign.Focus();

            // POSITION IS NOT SET HERE. It used to be, with a "< 0 ? 0" clamp - and that clamp is wrong
            // on any desk whose second monitor sits to the left of or above the primary one, where every
            // position is legitimately negative: it dragged HolyLogger onto the primary screen. The real
            // restore is in Window_SourceInitialized, which runs before the window is shown and checks
            // that the saved spot is still reachable instead of squashing it to zero.
            Width = Properties.Settings.Default.MainWindowWidth;
            Height = Properties.Settings.Default.MainWindowHeight;

            //WindowStartupLocation = System.Windows.WindowStartupLocation.CenterScreen;

            TP_Date.Value = DateTime.UtcNow;
            TP_Time.Value = DateTime.UtcNow;
            Log.Step("ctor: mode, RST, activity list, size, date");

            var logAtStart = dal.GetQSOsForLog(dal.ActiveLogId);
            Log.Step("ctor: LOG READ from the database");
            StartCountryDatabasesInBackground();
            ShowLogOnScreen(logAtStart);
            UpdateActiveLogTitle();
            UpdateLotwMenuCount();
            UpdateQrzMenuCount();
            ApplyDefaultLogSort();
            Log.Step("ctor: log sorted + bound to the table");

            UpdateNumOfQSOs(withCountryCount: false);   // the country count waits until the window is up
            TB_Frequency_TextChanged(null, null);
            Log.Step("ctor: counts + frequency box");
            // Log in to QRZ entirely on a background thread so NOTHING about the request — not even
            // the synchronous DNS/proxy resolution that GetResponseAsync does on the calling thread —
            // can stall the UI thread during startup. The key is stored when it arrives.
            if (isNetworkAvailable)
                _ = Task.Run(async () =>
                {
                    string key = await Helper.LoginToQRZAsync().ConfigureAwait(false);
                    if (!string.IsNullOrEmpty(key)) _SessionKey = key;
                    // Reflect QRZ.com connectivity on the main-window icon: gray it if QRZ.com could
                    // not be reached / logged in, normal blue if the session was established.
                    SetQrzConnected(!string.IsNullOrEmpty(key));
                });
            else
                SetQrzConnected(false); // no network at startup -> QRZ.com is unreachable

            Log.Step("ctor: QRZ login + extra windows");
            // THE MATRIX, THE SIGN BOARD AND THE TIMER ARE NOT OPENED HERE ANY MORE - see
            // ReopenTheWindowsThatWereLeftOpen, called from MainWindow_Loaded.
            //
            // All three set Owner = this, and WPF throws "Cannot set Owner property to a Window that
            // has not been shown previously" while the main window is still being built. It killed the
            // whole program before it ever appeared: the exception came out of the constructor, so
            // HolyLogger could not start AT ALL, at every attempt, for anyone who had closed it with
            // one of those windows open - the setting that remembers them brought it straight back.
            // Reported by 4X6OE's friend, whose log shows it on six starts in a row (2026-09-20), and
            // who could not get in to turn it off. My Favorite Channels was moved out for this same
            // reason long ago; these three were left behind.

            // Ctrl+C: tell every template column what it stands for, or the copy is headings only.
            GridCopy.Enable(QSODataGrid);
            EmptyGridScroll.Attach(QSODataGrid);   // the sideways scroll bar also with no QSOs yet
            FillerHeader.Hide(QSODataGrid);        // no empty "column" right of the last one

            // Say so whenever the program writes a report, wherever in the program it happens.
            Reports.Written += OnReportWritten;

            ApplyLogColumnLayout();
            ToggleMatrixControl();
            UpdateSatelliteModeIcon();
            ToggleAzimuthControl();
            NetworkFlag.Fill = isNetworkAvailable ? new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x00)) : new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x00));
            NetworkChange.NetworkAvailabilityChanged += NetworkChange_NetworkAvailabilityChanged;

            NewDXCCTimer.Interval = 2500;    // or whatever you need it to be
            NewDXCCTimer.Tick += NewDXCCTimer_Tick;

            // SSB messages from this PC: the keycap pictures follow the PC / radio switch.
            HookAudioMessages();

            // The real end of the constructor. The mark above it ("QRZ login + extra windows") is NOT
            // the last one - the timer window, the copy support, the column layout, the matrix and the
            // azimuth all run after it, and until now nothing timed them.
            Log.Step("ctor: END - the window is built");
        }

        // Between the constructor ending and Loaded firing, WPF creates the real window and lays it
        // out. This mark is the moment the native window exists, so that stretch is no longer one
        // unexplained lump.
        // Not described to accessibility programs - a friend's 45 s freezes (see NoInsideAutomationPeer).
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
        {
            return new NoInsideAutomationPeer(this);
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            Log.Step("window: the real window now exists (WPF)");
        }

        // The LoTW user list now lands a second or two AFTER the window is drawn, so whatever shows
        // its yellow mark was drawn without it and has to be told.
        private void OnLotwUserListReady()
        {
            if (!IsLoaded) return;

            RefreshClusterLotwMarks();

            // The log table paints its mark through a converter, and nothing tells a converter that the
            // list has arrived - so the rows are asked to draw again. Only when that mark is switched
            // on: otherwise there is nothing to redraw it for.
            if (Properties.Settings.Default.MarkLotwUsersInLog && QSODataGrid != null)
            {
                try { QSODataGrid.Items.Refresh(); }
                catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        // True once the main window has been painted for the first time. The cluster window waits for
        // it, so the program itself is on the screen before its small window is.
        private bool _mainWindowPainted;

        private void NormalizeEnterKeyBehaviorSettings()
        {
            bool addQsoWithEnter = Properties.Settings.Default.AddQSOWithEnter;
            bool doNothing = Properties.Settings.Default.DoNothing;

            // Keep the Enter behavior options mutually exclusive and never both unchecked.
            if (!addQsoWithEnter && !doNothing)
            {
                Properties.Settings.Default.DoNothing = true;
                try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
            else if (addQsoWithEnter && doNothing)
            {
                Properties.Settings.Default.DoNothing = false;
                try { Properties.Settings.Default.Save(); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        private async void NetworkChange_NetworkAvailabilityChanged(object sender, NetworkAvailabilityEventArgs e)
        {
            isNetworkAvailable = e.IsAvailable;
            // Update the bottom-bar network dot immediately and coordinate the QRZ icon with it: the
            // instant the dot goes red (no network) the QRZ icon drops to its disconnected "!" state,
            // without waiting for any QRZ round-trip.
            this.Dispatcher.Invoke(() =>
            {
                NetworkFlag.Fill = isNetworkAvailable ? new SolidColorBrush(Color.FromRgb(0x00, 0xFF, 0x00)) : new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0x00));
                UpdateShareIconVisibility();
                if (!isNetworkAvailable) SetQrzConnected(false);
            });

            // When the network is back, re-establish the QRZ session and light the icon if it works.
            if (isNetworkAvailable)
            {
                string key = await Helper.LoginToQRZAsync();
                _SessionKey = key;
                SetQrzConnected(!string.IsNullOrEmpty(key));
            }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Log.Warn("STARTUP " + Log.SinceLaunch() + "  main window: loaded, running its startup work");

            // A WATCH ON THE THREAD THAT DRAWS THE WINDOW.
            //
            // "The menu opens but its items do not answer for a few seconds" is a statement about ONE
            // thread being busy, and no amount of reading the code says which work is on it. This ticks
            // five times a second at the same priority as the operator's own clicks: when a tick comes
            // late, the thread was busy for exactly that long, and the line says when. It watches the
            // first half-minute and then stops - long enough to cover the start, short enough to cost
            // nothing afterwards.
            var lastTick = DateTime.UtcNow;
            var startedWatching = DateTime.UtcNow;
            bool _countryBuildLogged = false;

            // (Two more watches lived here while the long freeze was being hunted, and both are gone.
            // One suspended this thread to read its stack, which is not something to leave in a program
            // people use. The other timed every Windows message the window received - and it named the
            // wrong thing anyway: it can only report the last message to ARRIVE before the thread went
            // away, which was as often as not a harmless one. What actually answered the question was a
            // sampler run from OUTSIDE the program, which read the stuck thread's own stack and found
            // it in SQLite, in ReadFile, waiting on the disk. See FindKhzFrequencyFixes.)
            int lastGen0 = GC.CollectionCount(0), lastGen1 = GC.CollectionCount(1), lastGen2 = GC.CollectionCount(2);
            var uiWatch = new System.Windows.Threading.DispatcherTimer(DispatcherPriority.Input)
            {
                Interval = TimeSpan.FromMilliseconds(200)
            };
            uiWatch.Tick += (ws, we) =>
            {
                var now = DateTime.UtcNow;
                double late = (now - lastTick).TotalMilliseconds - 200;
                lastTick = now;

                int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);

                if (late > 300)
                {
                    // WAS IT THE COLLECTOR? A full (gen 2) collection stops every thread in the program
                    // while it runs, whatever their priority, and in a 32-bit process holding a large
                    // log it can take seconds. If the gen-2 count went up across a block this long, the
                    // answer is yes and the cure is to allocate less - not to move work to another
                    // thread, which is what was tried first and changed nothing.
                    Log.Warn("STARTUP  the window could not answer for " + late.ToString("0") + " ms  ("
                             + Log.SinceLaunch() + ")   collections since the last tick: gen0="
                             + (gen0 - lastGen0) + " gen1=" + (gen1 - lastGen1) + " gen2=" + (gen2 - lastGen2)
                             + ", memory now " + (GC.GetTotalMemory(false) / (1024 * 1024)) + " MB");
                }

                lastGen0 = gen0; lastGen1 = gen1; lastGen2 = gen2;

                // The country databases are built on first use, in another project that has no logger.
                // Whatever it found is carried across here, once.
                if (!_countryBuildLogged && DXCCManager.CountryLookup.WhenBuilt != null)
                {
                    _countryBuildLogged = true;
                    Log.Warn("STARTUP  country databases: " + DXCCManager.CountryLookup.WhenBuilt);
                }

                if ((now - startedWatching).TotalSeconds > 30) uiWatch.Stop();
            };
            uiWatch.Start();
            StartSlowWorkWatch();

            // Old QSOs have no entity number; this fills them in, once, quietly, in the background.
            StartEntityCodeBackfill();
            StartNotesBackfill();
            Log.Step("loaded: entity backfill started");

            // The diary of this computer's log changes (step 2 of one log on several computers):
            // written every minute from the database's own notes, off the UI thread.
            // A whole copy of the log from another computer, found by the diary reader (at its first read,
            // ten seconds after the start, and every minute): the operator is asked about it then.
            SyncDiary.CopyInDrive += () => Dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await OfferDriveSnapshot(() => this); }
                catch (Exception ex) { Log.Warn("Google Drive: the log in Drive was not offered - " + ex.Message); }
            }));
            SyncDiary.StatusChanged += () => Dispatcher.BeginInvoke(new Action(RefreshSyncCloud));
            SyncDiary.Start();
            RefreshSyncCloud();

            // Writes every freeze of the window, HolyLogger's own busy signs, and what ran (Log.cs).
            FreezeWatch.Start(Dispatcher);

            // The country count, skipped during the start, worked out now the window is up.
            var countries = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            countries.Tick += (sender2, args2) =>
            {
                countries.Stop();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                try { UpdateNumOfQSOs(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                Log.Warn("STARTUP  country count: worked out in " + sw.ElapsedMilliseconds + " ms, off the startup path");
            };
            countries.Start();

            // AND THE OFFER TO COMPACT THE LOG FILE, well clear of the start.
            //
            // Fifteen seconds, not three: this one puts a QUESTION on the screen, and a question that
            // arrives while the operator is still waiting for his log to appear is an interruption
            // rather than an offer. By then the window is up and in use, and it can be read properly.
            var compact = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
            compact.Tick += (sender3, args3) =>
            {
                compact.Stop();
                OfferToCompactDatabase();
            };
            compact.Start();

            // AND THE CALLSIGN INDEX, five seconds from now, for the same reason.
            //
            // Reading it on a worker was not enough: 588,000 callsigns is nine seconds of disk, and
            // run beside the startup it took the disk away from the log read, which doubled from 3.2 to
            // 7.1 seconds. The whole start got SLOWER for being made parallel. Work that nobody is
            // waiting for should not merely be moved off the thread - it should be moved out of the way.
            LoadCallsignIndexInBackground();

            // The LoTW user list goes the same way and for the same reason (310 ms of file for a mark
            // nobody can see yet). When it lands, OnLotwUserListReady puts the marks right.
            LoadLotwUserListInBackground();

            // The active profile's file was gone at startup, so factory defaults were loaded. Say so
            // once the main window exists (it owns the dialog) instead of letting the whole setup
            // change without explanation.
            if (!string.IsNullOrWhiteSpace(App.MissingProfileAtStartup))
            {
                string missing = App.MissingProfileAtStartup;
                Dispatcher.BeginInvoke(new Action(() =>
                    HolyMessageBox.ShowWarning(
                        $"The profile \"{missing}\" could not be found, so HolyLogger started with the " +
                        "factory default settings.\n\n" +
                        "Your logs and QSOs are not affected.",
                        "Profile not found", this)), DispatcherPriority.ApplicationIdle);
            }

            // Old logs can hold frequencies in kHz; offer to correct them. Deferred to idle so it lands
            // after the window is on screen rather than in the middle of the startup sequence.
            Dispatcher.BeginInvoke(new Action(OfferFrequencyRepair), DispatcherPriority.ApplicationIdle);

            // MY FAVORITE CHANNELS COMES BACK ONLY IF IT IS PINNED. Nothing else opens it - not "it was
            // open last time", which was tried and taken out again: it kept putting the window on screen
            // when it was not wanted, and a window that reappears after being closed is worse than one
            // that has to be fetched from the menu. The pin is the operator's own explicit "always bring
            // this back", and it is the whole rule.
            //
            // Done HERE rather than in the constructor because ChannelsWindow sets Owner = this, and WPF
            // throws "Cannot set Owner property to a Window that has not been shown previously" while the
            // main window is still being built.
            Log.Warn("My Favorite Channels at startup: pinned="
                     + Properties.Settings.Default.ChannelsWindowPinned);

            if (Properties.Settings.Default.ChannelsWindowPinned)
            {
                // ShowChannelsWindow, NOT the menu handler: the menu handler deliberately unpins, and
                // nothing about reopening it here is a request to change the pin.
                try { ShowChannelsWindow(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            // Matrix, Sign Board and Timer wait for the main window to be drawn, like the radio panel
            // below: opened from Loaded, the Sign Board was the first thing on the screen.
            EventHandler showLeftOpenWindows = null;
            showLeftOpenWindows = (sender2, args2) =>
            {
                ContentRendered -= showLeftOpenWindows;
                ReopenTheWindowsThatWereLeftOpen();
            };
            ContentRendered += showLeftOpenWindows;

            // The Radio Control Panel comes back if it was left switched on - but NOT before the log
            // itself is on the screen. Opened from Loaded it stood alone on the desktop for the length
            // of the start, with no main window behind it. ContentRendered is the moment the main
            // window has actually been drawn (it is what the splash screen waits for as well), so the
            // panel arrives with the program rather than ahead of it.
            EventHandler showRadioPanel = null;
            showRadioPanel = (sender2, args3) =>
            {
                ContentRendered -= showRadioPanel;
                Log.Step("painted: radio panel - starting");
                try { ApplyRadioControlPanelVisibility(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                Log.Step("painted: radio panel - done");
            };
            ContentRendered += showRadioPanel;

            // AND THE SAME MOMENT LETS THE CW KEYER THROUGH - once the cluster is out of the way.
            // The cluster window is shown from ApplyClusterWindowSetting below, and it calls
            // MarkStartupWindowsReady itself; that is the normal path. Here we cover the two cases it
            // cannot: the cluster is switched off (nothing else would ever open the gate), and the
            // cluster was meant to open but did not - a fifteen-second backstop, because a keyer that
            // never appears is a worse fault than one that appears late.
            EventHandler releaseCwKeyer = null;
            releaseCwKeyer = (sender3, args4) =>
            {
                ContentRendered -= releaseCwKeyer;

                bool clusterIsComing = Properties.Settings.Default.ClusterActive
                                       && Properties.Settings.Default.ShowClusterWindowOption;

                if (!clusterIsComing)
                {
                    MarkStartupWindowsReady();
                    return;
                }

                var backstop = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
                backstop.Tick += (s4, e4) => { backstop.Stop(); MarkStartupWindowsReady(); };
                backstop.Start();
            };
            ContentRendered += releaseCwKeyer;

            // Re-assert the log name in the title bar once the window is fully loaded. The constructor
            // already sets it, but if that early call hit a transient DB hiccup the title would be left
            // bare; doing it again here (dal + ActiveLogId are settled by now) makes it reliable.
            UpdateActiveLogTitle();
            Log.Step("loaded: log name in the title");

            // Show the red "copying is live" dot if the active log already copies its QSOs elsewhere.
            RefreshCopyIndicator();
            Log.Step("loaded: copy indicator");

            // A log that already has QSOs but no identity (legacy log) gets prompted now, at startup. An
            // empty log waits — its identity is set when you import into it or log the first QSO.
            EnsureActiveLogHasIdentity(promptIfEmpty: false);
            Log.Step("loaded: log identity checked");
            SyncCallsignToActiveLog();   // startup: box shows the active log's callsign (no stray lock)
            Log.Step("loaded: callsign synced");

            // The cluster's window waits for this (see HandleClusterActiveChanged).
            ContentRendered += (sPainted, ePainted) =>
            {
                _mainWindowPainted = true;
                Log.Step("painted: main window drawn (its first ContentRendered step)");
            };

            ApplyClusterWindowSetting();
            Log.Step("loaded: cluster connected (its window waits for the paint)");

            _stickyWindow = new StickyWindow(this);
            Log.Step("loaded: sticky window");
            _stickyWindow.StickToScreen = false;
            _stickyWindow.StickToOther = true;
            _stickyWindow.StickOnResize = true;
            _stickyWindow.StickOnMove = true;

            RestartHeartbeatTimer();

            // Always run the 1-second UTC timer: besides the optional title clock it now keeps
            // the QSO Date/Time pickers current (see UTCTimer_Elapsed).
            StartUTCTimer();

            // The map's own window: built here, shown once this window has been drawn (see
            // CreateMapWindow). ShowHomeMap below draws nothing until then; showing the window does.
            CreateMapWindow();
            ShowHomeMap();
            Log.Step("loaded: home map drawn");

            // Reflect the persisted suggestions on/off state on both controls that turn it on -
            // the toggle button, and the checkbox beside it.
            if (BtnSuggestToggle != null)
                BtnSuggestToggle.IsChecked = Properties.Settings.Default.CallsignSuggestionsEnabled;
            if (CB_SuggestToggle != null)
                CB_SuggestToggle.IsChecked = Properties.Settings.Default.CallsignSuggestionsEnabled;

            // CONTEST MODE AT STARTUP FOLLOWS THE LOG THAT OPENS, exactly as when a log is opened from
            // the Log Manager. It used to be restored from the saved contest id alone, never asking
            // the log: a regular log (Main_4Z5SL) opened with All Asian's exchange boxes on the form,
            // so its QSOs would have been logged as contest QSOs. A contest log still resumes its
            // contest, and its serial, through the same call.
            ApplyContestModeForActiveLog();
            UpdateContestIndicator();
            ApplyContestExchangeUI();
            ApplySukkotMap();   // a regular log after a Sukkot one gets its old map back

            // eQSL queue: show how many QSOs are waiting (only for callsigns the user added to the
            // eQSL table). Nothing is sent automatically here.
            UpdateEqslQueueIndicator();
            Log.Step("loaded: eQSL queue counted");

            // Try Again: the list survives between sessions, so the button has to know at startup
            // whether anybody is still waiting on it. It stays hidden when nobody is.
            RefreshTryAgain();

            // QRZ Logbook: show pending count and silently retry any QSOs that could not be pushed
            // earlier (e.g. logged while offline).
            UpdateQrzMenuCount();
            Log.Step("loaded: QRZ queue counted");
            _ = PumpQrzQueue();

            // Club Log: same idea — show the pending count and silently drain the queue if the service
            // is on and configured (e.g. QSOs logged while offline get pushed now).
            UpdateClublogMenuCount();
            Log.Step("loaded: Club Log queue counted");
            _ = PumpClublogQueue();

            // Initialize RST fields based on the selected mode after window is fully loaded
            ResetRstForMode();
            // Every UDP port the operator listed in Options > General > UDP Ports (see
            // MainWindow.Udp.cs). Opening the sockets costs ~170 ms (measured 2026-09-03) and it used
            // to be spent in the constructor, in front of the operator. Nothing can arrive on those
            // ports until his other program sends something, so they are opened at Background
            // priority - after the window has been drawn, not before.
            Dispatcher.BeginInvoke(new Action(ApplyUdpListeners),
                                   System.Windows.Threading.DispatcherPriority.Background);
            // The ADIF files other programs write (Options > General > ADIF Monitor Manager). The first
            // check adds the contacts made while HolyLogger was closed (MainWindow.AdifMonitor.cs).
            Dispatcher.BeginInvoke(new Action(ApplyAdifMonitors),
                                   System.Windows.Threading.DispatcherPriority.Background);

            // Options > User Interface > Always on top: the main window and whatever is already open.
            // Each window applies it again as it is built, so one opened later comes up the same way.
            ApplyAlwaysOnTop();

            Log.Step("loaded: END of the startup work");

            // The last second of the start is WPF measuring, arranging and drawing everything for the
            // first time. This mark lands when the layout pass is finished; "main window: painted"
            // lands when the picture is actually on the glass, so the two split that second in half.
            Dispatcher.BeginInvoke(new Action(() => Log.Step("after the work: everything laid out")),
                                   System.Windows.Threading.DispatcherPriority.Loaded);

            // One-time, skippable offer to set an off-machine backup folder. Deferred to ApplicationIdle
            // so it appears only after the startup splash has closed (the splash is Topmost and would
            // otherwise cover it) and never holds up the window finishing its load.
            Dispatcher.BeginInvoke(new Action(MaybePromptForExtraBackupFolder),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            // Restore window position and size before first show.
            if (Properties.Settings.Default.MainWindowWidth > 0)
                Width = Properties.Settings.Default.MainWindowWidth;
            if (Properties.Settings.Default.MainWindowHeight > 0)
                Height = Properties.Settings.Default.MainWindowHeight;

            double savedLeft = Properties.Settings.Default.MainWindowLeft;
            double savedTop  = Properties.Settings.Default.MainWindowTop;

            // Guard against a position saved off-screen: a minimized window reports
            // (-32000,-32000), and a monitor that's since been disconnected leaves a
            // position outside the virtual desktop. Either way the window would open
            // where the user can't see it ("program doesn't load"). Fall back to a
            // visible spot on the primary work area.
            if (!IsPositionOnScreen(savedLeft, savedTop))
            {
                savedLeft = SystemParameters.WorkArea.Left + 40;
                savedTop  = SystemParameters.WorkArea.Top + 40;
            }

            Left = savedLeft;
            Top  = savedTop;

            hasRestoredMainWindowBounds = true;
        }

        // The working area of the monitor that holds the given point - the primary one only if the
        // point really is there. Used to open a window on the screen HolyLogger is on rather than on
        // whichever monitor Windows calls primary, which is all SystemParameters.WorkArea can tell us.
        private static Rect WorkAreaContaining(double x, double y)
        {
            try
            {
                double scale;
                using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
                    scale = g.DpiX / 96.0;
                if (scale <= 0) scale = 1.0;

                foreach (var sc in System.Windows.Forms.Screen.AllScreens)
                {
                    var wa = sc.WorkingArea;
                    var inDips = new Rect(wa.Left / scale, wa.Top / scale, wa.Width / scale, wa.Height / scale);
                    if (inDips.Contains(x, y)) return inDips;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return SystemParameters.WorkArea;
        }

        // True when the given top-left corner falls inside the current virtual screen
        // (with a margin so at least a grabbable sliver of the title bar is reachable).
        private static bool IsPositionOnScreen(double left, double top)
        {
            if (double.IsNaN(left) || double.IsNaN(top) ||
                double.IsInfinity(left) || double.IsInfinity(top))
                return false;

            // The virtual screen is the BOUNDING BOX around every monitor, so on any arrangement that
            // is not a neat row it includes corners no monitor covers - and a saved position in one of
            // those passed this test and opened the window where it could not be seen or grabbed. Ask
            // the monitors themselves, and ask about the one spot that matters: a point on the title
            // bar, past the icon, which is what the mouse needs to drag the window anywhere else.
            double grabX = left + 60;
            double grabY = top + 12;

            try
            {
                double scale;
                using (var g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero))
                    scale = g.DpiX / 96.0;
                if (scale <= 0) scale = 1.0;

                foreach (var sc in System.Windows.Forms.Screen.AllScreens)
                {
                    var wa = sc.WorkingArea;
                    if (grabX >= wa.Left / scale && grabX <= wa.Right  / scale - 40 &&
                        grabY >= wa.Top  / scale && grabY <= wa.Bottom / scale - 40)
                        return true;
                }
                return false;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            double vsLeft   = SystemParameters.VirtualScreenLeft;
            double vsTop    = SystemParameters.VirtualScreenTop;
            double vsRight  = vsLeft + SystemParameters.VirtualScreenWidth;
            double vsBottom = vsTop  + SystemParameters.VirtualScreenHeight;

            return left >= vsLeft - 10 && top >= vsTop &&
                   left <= vsRight - 100 && top <= vsBottom - 60;
        }

        private void StartUTCTimer()
        {
            UTCTimer.Interval = new TimeSpan(0, 0, 1);
            UTCTimer.Tick += UTCTimer_Elapsed;
            UTCTimer.Start();
        }
        
        private void StopUTCTimer()
        {
            if (UTCTimer.IsEnabled)
                UTCTimer.Stop();
        }

        // Updates the big centered UTC clock in the menu row (HH:mm:ss UTC). The window title itself
        // no longer carries the clock. Honors the ShowTitleClock setting.
        private void UpdateTitleClock()
        {
            if (L_TitleClock == null) return;
            if (Properties.Settings.Default.ShowTitleClock)
            {
                L_TitleClock.Text = DateTime.UtcNow.Hour.ToString("D2") + ":" + DateTime.UtcNow.Minute.ToString("D2") + ":" + DateTime.UtcNow.Second.ToString("D2") + " UTC";
                L_TitleClock.Visibility = Visibility.Visible;
            }
            else
            {
                L_TitleClock.Visibility = Visibility.Collapsed;
            }
        }

        // The dish beside the clock: shown only while Satellite Mode is ticked. It is the only place on
        // the main window that says so - the mode changes what every saved QSO carries (PROP_MODE=SAT
        // and the satellite name), and it was possible to work a whole session without knowing it was
        // on. Independent of the clock's own setting: the clock can be off and this must still show.
        private void UpdateSatelliteModeIcon()
        {
            if (SatModeIcon == null) return;
            if (!Properties.Settings.Default.IsSatelliteMode)
            {
                SatModeIcon.Visibility = Visibility.Collapsed;
                return;
            }

            string name = (Properties.Settings.Default.SatelliteName ?? string.Empty).Trim();
            SatModeIcon.ToolTip = (name.Length > 0 ? "Satellite mode is on: " + name + "." : "Satellite mode is on.")
                                  + Environment.NewLine + "Every QSO you save is marked as a satellite contact."
                                  + Environment.NewLine + "Click to open the satellite settings.";
            SatModeIcon.Visibility = Visibility.Visible;
        }

        // The whole point of the dish is to be noticed and turned off, so it opens the page that holds
        // the switch rather than only explaining itself in a tooltip.
        private void SatModeIcon_MouseUp(object sender, MouseButtonEventArgs e)
        {
            OptionsMenuItemMenuItem_Click(null, null);
            if (options != null && options.SatelliteItem != null)
            {
                options.SatelliteItem.IsSelected = true;
                options.SatelliteItem.BringIntoView();
            }
        }

        // Clips the whole window content to the same rounded rectangle as the white frame (radius 8,
        // minus the 2px border => 6), so the top corners (title bar) follow the curve like the bottom
        // ones instead of showing square over the rounded border.
        private void AddLogGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            AddLogGrid.Clip = new System.Windows.Media.RectangleGeometry(
                new Rect(0, 0, AddLogGrid.ActualWidth, AddLogGrid.ActualHeight), 6, 6);
        }

        private void UTCTimer_Elapsed(object sender, EventArgs e)
        {
            this.Dispatcher.Invoke(() =>
            {
                UpdateTitleClock();
                PaintCqMessageButton();
                // Radio status out to any broadcast line asking for it - only when the radio moved.
                BroadcastRadioStatusIfChanged();
                // Keep the QSO Date/Time pickers ticking with UTC. Two things stop them: a QSO being
                // edited (state != New), which must not have the clock typed over it, and the status
                // bar's Time toggle set to Manual.
                //
                // The FREQUENCY toggle (CAT/Manual) deliberately has no say here any more: where the
                // frequency comes from and whether the clock runs are unrelated questions, and answering
                // one by answering the other surprised operators who had only meant to type a frequency.
                if (state == State.New && !Properties.Settings.Default.isTimeManual)
                {
                    TP_Date.Value = DateTime.UtcNow;
                    TP_Time.Value = DateTime.UtcNow;
                }
            });
        }

        private void RestartHeartbeatTimer()
        {
            if (HeartbeatTimer != null)
            {
                if (HeartbeatTimer.IsEnabled) 
                    HeartbeatTimer.Stop();
                HeartbeatTimer.Interval = new TimeSpan(0, 1, 0);
                HeartbeatTimer.Start();
            }
        }

        private void HeartbeatTimer_Tick(object sender, EventArgs e)
        {
            uint idle_t = Helper.GetIdleTime();
            if (isNetworkAvailable && idle_t < 1000 * 60 * 5)
            {
                Helper.SendHeartbeat(MachineName, TB_MyCallsign.Text.Trim(), TB_Operator.Text.Trim(), TB_Frequency.Text.Trim(), CB_Mode.Text.Trim(), Properties.Settings.Default.ShowOnTheAir); //1000->seconds 60->minute 5->minutes
            }

        }

public void Qsos_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == NotifyCollectionChangedAction.Remove)
            {
                foreach (QSO qso in e.OldItems)
                {
                    dal.Delete(qso.id);
                }
                UpdateNumOfQSOs();
                UpdateLotwMenuCount();
                UpdateQrzMenuCount();
                UpdateClublogMenuCount();

                // A deleted QSO is gone from the DB, so it drops out of the eQSL waiting list —
                // refresh the "!" badge / menu count (and any open queue window) right away. (A
                // single-QSO delete also removes its copy-to-log partner, which may free a queue slot
                // in another log — the refreshed counts pick that up too.)
                UpdateEqslQueueIndicator();

                // The deleted QSO may have been the last one; refresh LastQSO to the
                // current top of the log so the Spot button uses the correct QSO.
                LastQSO = Qsos.FirstOrDefault();

                // Rebuild worked countries list after deletion
                RebuildWorkedCountriesAndRefreshCluster();
            }
            else if (e.Action == NotifyCollectionChangedAction.Reset)
            {
                // The whole log table was cleared/replaced (e.g. "Clean log" or
                // Remove Duplicates). Rebuild the worked-countries cache so the
                // cluster spot colors (needed country = red) refresh immediately.
                LastQSO = Qsos.FirstOrDefault();
                RebuildWorkedCountriesAndRefreshCluster();
            }
            else if (e.Action == NotifyCollectionChangedAction.Add && e.NewItems != null)
            {
                // Keep the worked-countries cache in sync when QSOs are added in
                // bulk (e.g. re-add after Remove Duplicates). Uses the cheap
                // incremental update so normal single-QSO adds stay fast.
                foreach (QSO qso in e.NewItems)
                {
                    AddWorkedCountryAndRefreshCluster(qso.DXCall);
                }
                UpdateLotwMenuCount();
                UpdateQrzMenuCount();
            }

            if (clusterVisibleSpots != null)
            {
                Dispatcher.BeginInvoke(new Action(RefreshClusterVisibleSpots));
            }
        }

        // THE KEYER WAITS ITS TURN. A radio already sitting in CW at startup had its keyer opened on
        // the first OmniRig event, which arrives while the program is still building itself - so the
        // first window on the desktop was the CW keyer, ahead of the log and ahead of the cluster.
        // Nothing about the keyer is urgent (it is a convenience, and Ctrl+K opens it anyway), so it
        // now waits until the windows the operator expects first are on screen. MarkStartupWindowsReady
        // opens the gate, and asks once more, because the "came into CW" edge has long since passed by
        // then and the keyer would otherwise never appear for a radio that was in CW the whole time.
        private bool _startupWindowsReady = false;

        internal void MarkStartupWindowsReady()
        {
            if (_startupWindowsReady) return;
            _startupWindowsReady = true;

            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { UpdateVoiceMessageAvailabilityState(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                ReopenCwKeyerIfItWasOpen();
            }), DispatcherPriority.Background);
        }

        // Callsign -> DXCC entity name, resolved live from cty.dat and cached. Lets the status-bar DXCC
        // count be computed from the CURRENT country file (matching the Statistics window) instead of from
        // possibly-stale stored country strings, so the headline number is always fresh and never drifts.
        private readonly Dictionary<string, string> _dxccEntityCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // The entity a LOGGED callsign belongs to, answered for the day the QSO was made.
        //
        // It used to ask CountryLookup.Shared.Resolve(call) - the no-date overload, which means "as things
        // stand today". That is right for a call being typed or a cluster spot, and wrong for a QSO made
        // in 1990: prefixes are retired and reassigned, so an old contact was credited to an entity that
        // today's rules put somewhere else, or nowhere. The status bar therefore counted a different set
        // of entities from the Statistics window, which has always passed the QSO's date - and it showed:
        // "DXCCs (worked) 324" beside "Confirmed 325", a log confirmed for more entities than it had
        // worked, which cannot happen. Same call, same date, same answer, everywhere.
        private string ResolveEntityName(string call, string adifDate)
        {
            call = (call ?? string.Empty).Trim();
            if (call.Length == 0 || rem == null) return null;
            string key = call + "|" + (adifDate ?? string.Empty).Trim();
            if (!_dxccEntityCache.TryGetValue(key, out var name))
            {
                try { name = CountryLookup.Shared.Resolve(call, CountryLookup.QsoDate(adifDate))?.Name; }
                catch { name = null; }
                _dxccEntityCache[key] = name;
            }
            return name;
        }

        // THE COUNTRY COUNT IS THE EXPENSIVE THIRD OF THIS.
        //
        // The two counts above it are one SQL query each. The third resolves the DXCC entity of EVERY
        // QSO in the log - 28,000 of them at startup, a second of it, on the thread that is trying to
        // put the window on the screen. It cannot go on a worker: the cache it fills is a plain
        // Dictionary and CountryLookup is not written for two threads. So it is DEFERRED instead -
        // skipped while the program is coming up, and worked out a few seconds later when the operator
        // already has his log. Until then the box shows a dash rather than a wrong number.
        private void UpdateNumOfQSOs(bool withCountryCount = true)
        {
            //parseAdif();
            NumOfQSOs = dal.GetQsoCountForLog(dal.ActiveLogId).ToString();
            NumOfGrids = dal.GetGridCountForLog(dal.ActiveLogId).ToString();

            if (!withCountryCount)
            {
                NumOfDXCCs = "—";
                Score = "0";
                return;
            }
            // Count distinct DXCC entities resolved live from callsigns (always fresh, never from stale
            // stored strings). Only names that are in the OFFICIAL DXCC entity list are counted — the exact
            // same basis the Statistics window uses — so the two numbers always agree (a callsign that
            // resolves to a non-DXCC name must not inflate the count).
            var officialEntities = new HashSet<string>(
                rem != null ? rem.GetAllEntityNames() : Enumerable.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            NumOfDXCCs = (Qsos ?? new ObservableCollection<QSO>())
                .Select(q => ResolveEntityName(q.DXCall, q.Date))
                .Where(n => !string.IsNullOrEmpty(n) && officialEntities.Contains(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count().ToString();
            Score = "0";// _holyLogParser.Result.ToString();
        }

        private void ShareStatusButton_Click(object sender, RoutedEventArgs e)
        {
            Properties.Settings.Default.ShowOnTheAir = !Properties.Settings.Default.ShowOnTheAir;
            Properties.Settings.Default.Save();
            UpdateShareStatusButtonState();
        }

        private void UpdateShareStatusButtonState()
        {
            if (ShareStatusButton == null) return;
            bool on = Properties.Settings.Default.ShowOnTheAir;
            ShareStatusButton.Background = on
                ? new SolidColorBrush(Color.FromRgb(0x4C, 0xAF, 0x50))
                : new SolidColorBrush(Color.FromRgb(0x9E, 0x9E, 0x9E));
            ShareStatusButton.BorderBrush = on
                ? new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32))
                : new SolidColorBrush(Color.FromRgb(0x75, 0x75, 0x75));
        }

        private async void PropertiesWindow_Closed(object sender, EventArgs e)
        {
            if (String.IsNullOrWhiteSpace(SessionKey))
                if (isNetworkAvailable) _SessionKey = await Helper.LoginToQRZAsync();
        }

        private bool _startupCallsignChecked;

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            if (Properties.Settings.Default.EnableOmniRigCAT)
                StartOmniRig();
            UpdateStatus();
            UpdateShareStatusButtonState();

            // Also check the stored Station Callsign on startup: a wrong/uncovered callsign saved in a
            // previous session would otherwise give no clue that no upload service handles it. Deferred
            // so the main window paints before the alert (if any) appears, and run only once.
            if (!_startupCallsignChecked)
            {
                _startupCallsignChecked = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ShowStationCallsignServicesAlert(TB_MyCallsign.Text?.Trim(), isStartup: true);
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
            {
                return null;
            }

            int childrenCount = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < childrenCount; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                T typedChild = child as T;
                if (typedChild != null)
                {
                    return typedChild;
                }

                T descendant = FindVisualChild<T>(child);
                if (descendant != null)
                {
                    return descendant;
                }
            }

            return null;
        }

        private static T FindVisualParent<T>(DependencyObject child) where T : DependencyObject
        {
            while (child != null)
            {
                if (child is T parent)
                {
                    return parent;
                }

                if (child is ContentElement contentElement)
                {
                    child = ContentOperations.GetParent(contentElement)
                            ?? (contentElement as FrameworkContentElement)?.Parent;
                    continue;
                }

                if (child is Visual || child is System.Windows.Media.Media3D.Visual3D)
                {
                    child = VisualTreeHelper.GetParent(child);
                    continue;
                }

                child = LogicalTreeHelper.GetParent(child);
            }

            return null;
        }

        private string ExtractValidMaidenheadLocator(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            // The one place the pattern is spelled out a second time, and it has to be: this hunts a
            // locator inside a free-text cluster comment, so it needs \b at both ends rather than
            // MaidenheadLocator.Legal's ^ and $. Same pairs, same optional groups, same order - if
            // MaidenheadLocator.Legal ever changes, this changes with it, which is what the
            // IsValidLocator check below is here to catch.
            var match = Regex.Match(text.ToUpperInvariant(), "\\b([A-R]{2}\\d{2}(?:[A-X]{2}(?:\\d{2}(?:[A-X]{2})?)?)?)\\b");
            if (!match.Success)
            {
                return string.Empty;
            }

            string locator = match.Groups[1].Value;
            return MaidenheadLocator.IsValidLocator(locator) ? locator : string.Empty;
        }

        private string GetFlagPathFromCountryName(string countryName)
            => FlagPathFromCountryName(countryName);

        // The same lookup with no window behind it: nothing here reads anything but the static
        // name -> ISO map, so the Alerts list can ask it too.
        internal static string FlagPathFromCountryName(string countryName)
        {
            if (string.IsNullOrWhiteSpace(countryName))
            {
                return null;
            }
            if (DxccNameToIso.TryGetValue(countryName, out string isoCode))
            {
                return string.Format("pack://application:,,,/Images/flags/{0}.png", isoCode);
            }
            return null;
        }

        private void Window_LocationChanged(object sender, EventArgs e)
        {
            SaveMainWindowBounds();
        }

        private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            EnforceMapSquareMinWidth();
            SaveMainWindowBounds();
        }

        private void SaveMainWindowBounds()
        {
            if (!hasRestoredMainWindowBounds)
                return;

            Rect bounds = WindowState == WindowState.Normal
                ? new Rect(Left, Top, Width, Height)
                : RestoreBounds;

            if (bounds.Width > 0)
                Properties.Settings.Default.MainWindowWidth = bounds.Width;
            if (bounds.Height > 0)
                Properties.Settings.Default.MainWindowHeight = bounds.Height;

            // Never persist an off-screen top-left (e.g. -32000,-32000 while minimized,
            // or RestoreBounds = Empty). Otherwise the next launch opens invisibly.
            if (IsPositionOnScreen(bounds.Left, bounds.Top))
            {
                Properties.Settings.Default.MainWindowLeft = bounds.Left;
                Properties.Settings.Default.MainWindowTop = bounds.Top;
            }
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            // ESM is switched in the CW keyer's settings window, which writes these two directly.
            // Nothing calls back to say so, and nothing needs to: the hint follows the setting.
            if (e.PropertyName == nameof(Properties.Settings.Default.EsmEnabled)
                || e.PropertyName == nameof(Properties.Settings.Default.EsmSearchAndPounce))
            {
                Dispatcher.BeginInvoke(new Action(() => { _esmStage = EsmStage.Nothing; RefreshEsmHint(); }),
                                       DispatcherPriority.Background);
            }

            if (e.PropertyName == nameof(Properties.Settings.Default.ShowOnTheAir))
            {
                Dispatcher.BeginInvoke(new Action(UpdateShareIconVisibility), DispatcherPriority.Background);
            }

            if (e.PropertyName == nameof(Properties.Settings.Default.ShowClusterWindowOption))
            {
                Dispatcher.BeginInvoke(new Action(ApplyClusterWindowSetting), DispatcherPriority.Background);
            }

            // (The old MainFormBackgroundColor / QsoTableHeaderBackgroundColor / ContestExchangeColor /
            // ContestSendColor watchers are gone: those item colors are palette tokens now -- edited
            // in View > Color Scheme > Customize Colors and updated live via DynamicResource.)

            if (e.PropertyName == nameof(Properties.Settings.Default.ShowPhotoFromQRZ))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!Properties.Settings.Default.ShowPhotoFromQRZ)
                    {
                        ClearQrzPhoto();
                    }
                }), DispatcherPriority.Background);
            }

            if (e.PropertyName == nameof(Properties.Settings.Default.MapDistanceUnit))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (MapControl != null && MapControl.Visibility == Visibility.Visible)
                    {
                        SetAzimuth();
                    }
                }), DispatcherPriority.Background);
            }

            if (e.PropertyName == nameof(Properties.Settings.Default.ClusterMapEnabled))
            {
                if (!Properties.Settings.Default.ClusterMapEnabled)
                {
                    Dispatcher.BeginInvoke(new Action(ClearClusterSpotsFromMap), DispatcherPriority.Background);
                }
                else
                {
                    Dispatcher.BeginInvoke(new Action(UpdateClusterSpotsOnMap), DispatcherPriority.Background);
                }
            }

            if (e.PropertyName == nameof(Properties.Settings.Default.ClusterActive))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    HandleClusterActiveChanged(Properties.Settings.Default.ClusterActive);
                }), DispatcherPriority.Background);
            }
        }

        private void UpdateShareIconVisibility()
        {
            if (ShareStatusButton == null) return;
            ShareStatusButton.Visibility = Visibility.Visible;
            UpdateShareStatusButtonState();
        }

        // The one header look used by every log-style table (QSO grid, cluster spots, and the
        // Logs window's grid): the LogHeaderBg palette token (designer default burlywood in every
        // scheme; user-overridable via View > Color Scheme > Customize Colors) with black text.
        // Background is a DynamicResource setter, so scheme switches and Customize Colors edits
        // repaint the headers live -- no per-change re-apply needed. Static so other windows
        // (ViewLogsWindow) get the identical style from the same source of truth.
        internal static Style BuildLogTableHeaderStyle()
        {
            var headerStyle = new Style(typeof(DataGridColumnHeader));
            headerStyle.Setters.Add(new Setter(Control.BorderBrushProperty, (Brush)new BrushConverter().ConvertFromString("#1565C0")));
            headerStyle.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0, 0, 1, 3)));
            headerStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(5, 3, 5, 3)));
            headerStyle.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Center));
            headerStyle.Setters.Add(new Setter(Control.BackgroundProperty, new DynamicResourceExtension("LogHeaderBg")));
            headerStyle.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.Black));
            return headerStyle;
        }

        // Assigns the shared header style to the QSO grid (once; the style's DynamicResource
        // background keeps it current from then on).
        private void ApplyQsoTableHeaderBackgroundFromSettings()
        {
            if (QSODataGrid == null)
            {
                return;
            }

            QSODataGrid.ColumnHeaderStyle = BuildLogTableHeaderStyle();
        }

        private void StatusBar_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (Rig != null && Rig.Status != OmniRig.RigStatusX.ST_ONLINE)
            {
                Properties.Settings.Default.EnableOmniRigCAT = false;
                StopOmniRig();
            }
            ShowRigParams();
        }

        private async void checkForAutoUpload()
        {
            if (!isNetworkAvailable) return;
            WebRequestHandler _webRequestHandler = new WebRequestHandler() { CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.BypassCache) };
            using (var client = new HttpClient(_webRequestHandler))
            {
                try
                {
                    ServicePointManager.Expect100Continue = true;
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                    string baseRequest = "https://raw.githubusercontent.com/4Z1KD/HolyLogger/master/LiveLog?v=" + DateTime.Now.Ticks;
                    // Off the UI thread: this runs from the constructor, so the proxy resolution it
                    // would otherwise do there lands squarely in the startup the program just stopped
                    // making people wait through.
                    var response = await Task.Run(() => client.GetAsync(baseRequest));
                    var responseFromServer = await response.Content.ReadAsStringAsync();
                    isRemoteServerLiveLog = responseFromServer.ToLower().Trim() == "true";
                }
                catch(Exception e)
                {
                    Log.Swallow(e);
                    isRemoteServerLiveLog = false;
                }
            }
        }
        //-------------------------------------- OmniRig Section ---------------------------------------------//
        #region OmniRig

        #region Property

/// <summary>
        /// RX
        /// </summary>
        public const string FLD_RX = "RX";

        /// <summary>
        /// RX
        /// </summary>
        private string mRX;

        /// <summary>
        /// RX
        /// </summary>
        public string RX
        {
            get
            {
                return mRX;
            }
            set
            {
                mRX = value;
                OnPropertyChanged(FLD_RX);
            }
        }

        /// <summary>
        /// TX
        /// </summary>
        public const string FLD_TX = "TX";

        /// <summary>
        /// TX
        /// </summary>
        private string mTX;

        /// <summary>
        /// TX
        /// </summary>
        public string TX
        {
            get
            {
                return mTX;
            }
            set
            {
                mTX = value;
                OnPropertyChanged(FLD_TX);
            }
        }
                
        /// <summary>
        /// Status
        /// </summary>
        public const string FLD_Status = "Status";

        /// <summary>
        /// Status
        /// </summary>
        private string mStatus;

        /// <summary>
        /// Status
        /// </summary>
        public string Status
        {
            get
            {
                return mStatus;
            }
            set
            {
                mStatus = value;
                OnPropertyChanged(FLD_Status);
            }
        }

        #endregion
        #region Constants
        // Constants for enum RigParamX
        private const int PM_UNKNOWN = 0x00000001;
        private const int PM_FREQ = 0x00000002;
        private const int PM_FREQA = 0x00000004;
        private const int PM_FREQB = 0x00000008;
        private const int PM_PITCH = 0x00000010;
        private const int PM_RITOFFSET = 0x00000020;
        private const int PM_RIT0 = 0x00000040;
        private const int PM_VFOAA = 0x00000080;
        private const int PM_VFOAB = 0x00000100;
        private const int PM_VFOBA = 0x00000200;
        private const int PM_VFOBB = 0x00000400;
        private const int PM_VFOA = 0x00000800;
        private const int PM_VFOB = 0x00001000;
        private const int PM_VFOEQUAL = 0x00002000;
        private const int PM_VFOSWAP = 0x00004000;
        private const int PM_SPLITON = 0x00008000;
        private const int PM_SPLITOFF = 0x00010000;
        private const int PM_RITON = 0x00020000;
        private const int PM_RITOFF = 0x00040000;
        private const int PM_XITON = 0x00080000;
        private const int PM_XITOFF = 0x00100000;
        private const int PM_RX = 0x00200000;
        private const int PM_TX = 0x00400000;
        private const int PM_CW_U = 0x00800000;
        private const int PM_CW_L = 0x01000000;
        private const int PM_SSB_U = 0x02000000;
        private const int PM_SSB_L = 0x04000000;
        private const int PM_DIG_U = 0x08000000;
        private const int PM_DIG_L = 0x10000000;
        private const int PM_AM = 0x20000000;
        private const int PM_FM = 0x40000000;

        // Constants for enum RigStatusX
        private const int ST_NOTCONFIGURED = 0x00000000;
        private const int ST_DISABLED = 0x00000001;
        private const int ST_PORTBUSY = 0x00000002;
        private const int ST_NOTRESPONDING = 0x00000003;
        private const int ST_ONLINE = 0x00000004;

        #endregion
        /// <summary>
        /// The events subscribed
        /// </summary>
        private bool EventsSubscribed = false;

        private void GetRigTypes()
        {
            if (OmniRigEngine == null) return;
            try
            {
                Rig1 = OmniRigEngine.Rig1.RigType;
                Rig2 = OmniRigEngine.Rig2.RigType;
            }
            catch
            {
                Rig1 = "";
                Rig2 = "";
            }
        }
        private void SubscribeToEvents()
        {
            if (!EventsSubscribed)
            {
                EventsSubscribed = true;
                OmniRigEngine.StatusChange += OmniRigEngine_StatusChange;
                OmniRigEngine.ParamsChange += OmniRigEngine_ParamsChange;
                OmniRigEngine.CustomReply += OmniRigEngine_CustomReply;
                OmniRigEngine.RigTypeChange += OmniRigEngine_RigTypeChange;
            }
        }
        private void UnsubscribeFromEvents()
        {
            if (EventsSubscribed)
            {
                EventsSubscribed = false;
                OmniRigEngine.StatusChange -= OmniRigEngine_StatusChange;
                OmniRigEngine.ParamsChange -= OmniRigEngine_ParamsChange;
                OmniRigEngine.CustomReply -= OmniRigEngine_CustomReply;
                OmniRigEngine.RigTypeChange -= OmniRigEngine_RigTypeChange;
            }
        }

        // A NEW RADIO TYPE CHOSEN IN OMNIRIG (his screen, 2026-11-15): Rig 1 was changed from IC-7610 to IC-765 and
        // OK pressed, and Options still said "1: IC-7610" - the names were read once, when CAT started. OmniRig says
        // so itself, so they are read again here, and an Options window that is open shows them at once.
        private void OmniRigEngine_RigTypeChange(int RigNumber)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    GetRigTypes();
                    ForgetWriteableParams();   // another radio, another set of writeable parameters
                    if (options != null)
                    {
                        options.GeneralSettingsControlControlInstance.Rig1 = Rig1;
                        options.GeneralSettingsControlControlInstance.Rig2 = Rig2;
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }));
        }

        // Shows "RIG1" or "RIG2" next to the LED, reflecting the rig chosen in Options → General.
        private void UpdateRigLabel()
        {
            if (RigLabel == null) return;
            RigLabel.Text = Properties.Settings.Default.SelectedOmniRig2 ? "RIG2" : "RIG1";
        }

        private void ShowRigStatus()
        {
            if (OmniRigEngine == null || Rig == null)
            {
            }
            else
            {
                this.Dispatcher.Invoke(() =>
                {
                    UpdateStatus();
                });
            }
        }

        private void UpdateStatus()
        {
            // CAT may have just come online or dropped; the Manual/CAT choice must reflect that.
            UpdateFreqModeRadios();

            TB_Frequency.BorderBrush = System.Windows.Media.Brushes.Gray;
            L_OmniRig.Foreground = ThemeManager.Brush("TextBrush");
            L_OmniRig.FontWeight = FontWeights.Normal;
            
            Status = "CAT Enabled";
            // Red border = the frequency is NOT being driven by the radio, so the operator owns it.
            // Manual Mode counts: CAT may be online, but the frequency is typed rather than read from
            // the rig, so it must look the same as CAT disabled/offline instead of implying it is live.
            if (!Properties.Settings.Default.EnableOmniRigCAT || Rig == null
                || Rig.Status != OmniRig.RigStatusX.ST_ONLINE
                || Properties.Settings.Default.isManualMode)
            {
                TB_Frequency.BorderBrush = System.Windows.Media.Brushes.Red;
                TB_Frequency.BorderThickness = new Thickness(2);
            }
            else // -> normal border
            {
                TB_Frequency.BorderBrush = System.Windows.Media.Brushes.Gray;
                TB_Frequency.BorderThickness = new Thickness(1);
            }
            
            if (Rig == null)
            {
                Status = "CAT Disabled";
                return;
            }
            Status = Rig.StatusStr;
            if (Rig.Status == OmniRig.RigStatusX.ST_ONLINE)//online
            {
                Status = string.IsNullOrWhiteSpace(Rig.RigType) ? "CAT Enabled" : Rig.RigType;
                L_OmniRig.Foreground = System.Windows.Media.Brushes.Green;
                L_OmniRig.FontWeight = FontWeights.Bold;
            }
            if (!Properties.Settings.Default.EnableOmniRigCAT)//disabled
            {
                Status = "CAT Disabled";
            }
            if (state == State.Edit)
            {
                Status = "Edit Mode";
            }
        }

        #endregion
    }

    // THE LOG TABLE'S DATE WITH A TWO-DIGIT YEAR (his request, 2026-12-03): 03-12-26, to narrow the column.
    // DISPLAY ONLY, and only in the main log table. The QSO keeps yyyyMMdd; export, uploads and Ctrl+C (the
    // column's ClipboardContentBinding is the raw Date) are untouched; and QsoDateDisplayConverter, which the
    // QSO editor and the Log Workshop also use to READ BACK an edited date, keeps the full year.
    public class QsoShortDateDisplayConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length == 8 && DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("dd-MM-yy", CultureInfo.InvariantCulture);
            return value;
        }

        // Never edited: the log table is read-only.
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }

    public class QsoDateDisplayConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length == 8 && DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
            {
                return dt.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
            }

            return value;
        }

        // Used when a Date cell is edited (the log grid is read-only, so this never runs there).
        // Anything that is not a date we recognise is REJECTED - DoNothing leaves the stored value
        // alone rather than writing a typo into the log.
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string typed = (value as string)?.Trim();
            if (string.IsNullOrWhiteSpace(typed)) return System.Windows.Data.Binding.DoNothing;

            string[] accepted = { "dd-MM-yyyy", "dd/MM/yyyy", "dd.MM.yyyy", "yyyyMMdd", "yyyy-MM-dd" };
            if (DateTime.TryParseExact(typed, accepted, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

            return System.Windows.Data.Binding.DoNothing;
        }
    }

    // The QSO time as the log shows it: HH:mm:ss.
    //
    // The seconds have always been stored - the entry clock writes HHmmss - and they were only ever
    // dropped on the way to the screen. They are shown now, because a contact is identified by its
    // second as well as its minute.
    //
    // An imported file that logged only to the minute leaves a 4-character HHmm in the database
    // (Log4OM writes those). That is shown as HH:mm:00 rather than left as bare digits, so a column
    // of times still reads as one column.
    public class QsoTimeDisplayConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                if (raw.Length == 6 && DateTime.TryParseExact(raw, "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                    return dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

                if (raw.Length == 4 && DateTime.TryParseExact(raw, "HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime hm))
                    return hm.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            }

            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }

    // Time for EDITING, as opposed to the display converter above.
    //
    // The display drops the seconds ("08:54"), which is right for reading a log and wrong for editing
    // one: committing that back would store 08:54:00 and quietly destroy the logged seconds. This
    // shows the full HH:mm:ss so nothing is lost by opening the cell.
    public class QsoTimeEditConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length == 6 &&
                DateTime.TryParseExact(raw, "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            return value;
        }

        // Anything that is not a time we recognise is REJECTED (DoNothing keeps the stored value)
        // rather than written through - a log is worth more than a typo.
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string typed = (value as string)?.Trim();
            if (string.IsNullOrWhiteSpace(typed)) return System.Windows.Data.Binding.DoNothing;

            string[] accepted = { "HH:mm:ss", "HH:mm", "HHmmss", "HHmm" };
            if (DateTime.TryParseExact(typed, accepted, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("HHmmss", CultureInfo.InvariantCulture);

            return System.Windows.Data.Binding.DoNothing;
        }
    }

    // True when this callsign is a known LoTW uploader, so the log table can flag it the way the
    // cluster already flags a spotted station.
    //
    // Returns a BOOL rather than a brush on purpose: the caller turns it into a colour through a
    // DynamicResource, so the marking follows a theme change. A brush handed back from here would be
    // resolved once and then stay whatever colour was current when the row was drawn.
    //
    // LotwUserService keeps the ARRL list in a HashSet, so this is an O(1) lookup per row - and it
    // answers false until a list has been downloaded, which simply means nothing is marked yet.
    public class LotwUserConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => Properties.Settings.Default.MarkLotwUsersInLog && LotwUserService.IsLotwUser(value as string);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => System.Windows.Data.Binding.DoNothing;
    }

    // Colors the Band/Frequency cells in the QSO log grid using the exact same per-band colors as
    // the cluster band-filter buttons and spot dots (MainWindow.GetBandColor is the single source of
    // truth for all three).
    public class BandColorConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string band = value as string;
            if (string.IsNullOrWhiteSpace(band)) return ThemeManager.Brush("TextBrush");
            try { return MainWindow.GetBandBrush(band); }
            catch { return ThemeManager.Brush("TextBrush"); }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }

    public class BoolToFontWeightConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isBold && isBold)
            {
                return System.Windows.FontWeights.Bold;
            }
            return System.Windows.FontWeights.Normal;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }
}






