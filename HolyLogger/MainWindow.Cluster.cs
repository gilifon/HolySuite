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
    // Cluster window: spot feed (WebSocket), spots grid, band filters, legend, map linkage, undo, spotting.
    // Move-only split from MainWindow.xaml.cs; no behavior change.
    public partial class MainWindow
    {
        Window clusterWindow = null;
        Button clusterMaxRestoreBtn = null;  // custom title bar maximize/restore glyph, kept in sync by ClusterWindow_StateChanged
        DataGrid clusterSpotsGrid = null;   // cluster spots table, kept for live re-theming
        Window clusterSettingsWindow = null;
        ClientWebSocket clusterWebSocket = null;
        CancellationTokenSource clusterWebSocketCts = null;
        long clusterLastSpotTime = 0;
        static readonly string ClusterLogPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "HolyLogger", "cluster_connection.log");
        HashSet<string> clusterSpotKeys = new HashSet<string>(StringComparer.Ordinal);
        List<ClusterSpotViewItem> clusterAllSpots = new List<ClusterSpotViewItem>();
        // Per-band spot-count label shown under each band checkbox, keyed by band name.
        Dictionary<string, TextBlock> clusterBandSpotCountTexts = new Dictionary<string, TextBlock>(StringComparer.OrdinalIgnoreCase);
        BulkObservableCollection<ClusterSpotViewItem> clusterVisibleSpots = null;

        // ObservableCollection whose ReplaceAll swaps the whole content with ONE Reset notification.
        // The spot list is rebuilt on every arrival batch; Clear()+Add() per item fired hundreds of
        // CollectionChanged events into the live-sorted DataGrid per refresh — this makes it one.
        internal sealed class BulkObservableCollection<T> : ObservableCollection<T>
        {
            public void ReplaceAll(IEnumerable<T> items)
            {
                CheckReentrancy();
                Items.Clear();
                if (items != null)
                    foreach (T item in items) Items.Add(item);
                OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Count"));
                OnPropertyChanged(new System.ComponentModel.PropertyChangedEventArgs("Item[]"));
                OnCollectionChanged(new System.Collections.Specialized.NotifyCollectionChangedEventArgs(
                    System.Collections.Specialized.NotifyCollectionChangedAction.Reset));
            }

            // Makes the content equal to `target` (same items, same order) by removing, moving and
            // inserting only the rows that differ, so the rows already on screen stay where they are.
            // A Reset empties the table and draws every row again - on a busy band that is several
            // times a second (user, 2026-11-22). Returns false, changing nothing, when more than
            // maxChanges rows come or go: then one Reset is cheaper than that many single events.
            public bool SyncTo(IList<T> target, int maxChanges)
            {
                var wanted = new HashSet<T>(target);
                var present = new HashSet<T>(Items);
                int changes = Items.Count(x => !wanted.Contains(x)) + target.Count(x => !present.Contains(x));
                if (changes > maxChanges) return false;
                if (changes == 0 && Items.SequenceEqual(target)) return true;

                for (int i = Count - 1; i >= 0; i--)
                    if (!wanted.Contains(this[i])) RemoveAt(i);

                for (int i = 0; i < target.Count; i++)
                {
                    if (i < Count && ReferenceEquals(this[i], target[i])) continue;
                    int j = IndexOf(target[i]);
                    if (j >= 0) Move(j, i);
                    else Insert(i, target[i]);
                }
                while (Count > target.Count) RemoveAt(Count - 1);
                return true;
            }
        }

        // Set only while new spots from the feed, or a saved or deleted QSO, are being shown: the rows
        // already in the table are then kept and only the new and leaving ones change (see
        // RefreshClusterVisibleSpots).
        bool _clusterRefreshKeepRows = false;

        private void RefreshClusterVisibleSpotsKeepingRows()
        {
            _clusterRefreshKeepRows = true;
            try { RefreshClusterVisibleSpots(); }
            finally { _clusterRefreshKeepRows = false; }
        }
        // While the mouse hovers a band checkbox, the cluster temporarily shows ONLY that band's
        // spots (table + map), as if it were the active band; cleared when the mouse leaves.
        string _clusterHoverBandOverride = null;

        // While hovering a band checkbox, the DX GUI is hidden so the map/table preview that band
        // instead of the filled station's path. True for the whole time the mouse is over any band
        // checkbox; while true the on-frequency auto-fill/clear leave the DX box alone. The station that
        // was showing before the hover is snapshotted here and restored when the mouse leaves.
        bool _clusterBandHoverActive = false;
        string _clusterBandHoverSavedCall = null;
        // The band-checkbox row + a watchdog that ends the preview if its MouseLeave is ever missed
        // (otherwise the preview sticks and silently kills the on-frequency auto-fill).
        StackPanel clusterBandRowPanel = null;
        System.Windows.Threading.DispatcherTimer _clusterBandHoverWatchdog = null;
        HashSet<string> clusterWorkedCountries = null;
        TextBlock clusterActiveBandIndicatorText = null;
        Button clusterBandFilterAllBtn = null;
        Button clusterBandFilterPreSelectedBtn = null;
        Button clusterBandFilterActiveBtn = null;
        StackPanel clusterShowBandsPanel = null;
        TextBlock clusterNewCountryLegendText = null;
        TextBlock clusterNewCountryCountText = null;
        TextBlock clusterUnconfirmedCountText = null;   // counter for the "Unconfirmed" legend line
        DispatcherTimer _clusterNewCountryBlinkTimer = null;
        DateTime _clusterNewCountryBlinkStopTime;
        bool _clusterNewCountryBlinkOn = true;
        int _lastNewCountryCount = 0;
        DateTime _lastNewCountryAlertUtc = DateTime.MinValue;   // throttles the new-country alert sound
        DateTime _lastUnconfirmedAlertUtc = DateTime.MinValue;  // throttles the unconfirmed-spot alert sound
        // When the current cluster connection was made. Spots older than this are the BACKLOG the server
        // replays on connect ({"initial":true} / "everything since last_time"), not news: they were on
        // the air before the program was even started. See the alert tests below.
        long _clusterConnectedUnix;
        StackPanel clusterOnMyFreqLegendItem = null;
        FrameworkElement clusterLegendPanel = null;
        Canvas clusterHeaderCanvas = null;
        DataGridColumn clusterDxColumn = null;
        DataGridColumn clusterSpotterColumn = null;
        DataGridColumn clusterFreqColumn = null;
        DataGridColumn clusterUtcColumn = null;
        DataGrid clusterSpotsDataGrid = null;
        // Stable key per cluster table column, used to persist/restore the column ORDER.
        Dictionary<DataGridColumn, string> clusterColumnKeys = new Dictionary<DataGridColumn, string>();
        ScrollViewer clusterSpotsScrollViewer = null;
        FrameworkElement clusterSpotsRowsArea = null;               // the rows viewport; carries the list's mouse pointer

        // ── Live Scale (real-time frequency scale) ─────────────────────────────────────────────────
        // When on, the spot list is sorted by frequency (highest at top), the grid auto-scrolls so the
        // current radio frequency sits on a fixed center line, and manual scroll/sort are locked.
        bool clusterLiveScaleOn = false;
        Button clusterLiveScaleBtn = null;

        // "Latest report" toggle: when on, the list keeps only the newest spot per callsign+band
        // (collapsing repeated spots of the same station); off shows every spot in the time window.
        bool clusterLatestPerCallsignOn = Properties.Settings.Default.ClusterLatestPerCallsign;
        Button clusterLatestBtn = null;
        // "Only", under the bell: the table shows nothing but the spots the Alerts list asks for.
        bool clusterOnlyAlertsOn = Properties.Settings.Default.ClusterOnlyAlerts;
        Button clusterOnlyAlertsBtn = null;
        // A right-click on the bell turns every alert off for a while; the Alerts list is kept.
        bool clusterAlertsOn = Properties.Settings.Default.ClusterAlertsOn;
        FrameworkElement clusterAlertsFrame = null;                 // the frame round the bell and "Only"

        // ── Alerts: the watch list ────────────────────────────────────────────────────────────────
        // Callsigns the operator typed into the Alerts window (the bell under "Latest"). A spot for one
        // of them rings, goes to the top row, and is framed in purple - and it reaches the table even
        // when its band or mode is filtered out, because a watch that only works on the band you are
        // already showing is no watch at all.
        HashSet<string> _clusterAlertCalls = null;                 // identity bases, upper case; built on demand
        Dictionary<int, string> _clusterAlertEntities = null;      // entity number -> mode (null: any); built on demand
        Dictionary<string, string> _clusterAlertStates = null;     // USA state -> mode (null: any); built on demand
        HashSet<string> _clusterAlertBands = null;                 // the band alert boxes ticked; built on demand
        HashSet<string> _clusterAlertModes = null;                 // the Mode alert boxes ticked; built on demand
        List<ClusterSpotViewItem> clusterHiddenAlertCandidates = null; // alert spots the table's filters leave out (all of them)
        List<ClusterSpotViewItem> clusterHiddenAlertSpots = null;   // ...of those, the ones pinned above the table
        string _clusterAlertsInFrameSig = string.Empty;             // which of them the radio is on (see RefreshClusterVisibleSpots)
        List<ClusterSpotViewItem> clusterAlertStripSpots = null;    // the spots on the pinned lines right now
        StackPanel clusterAlertStrip = null;                        // pinned lines above the table (see BuildClusterAlertStrip)
        ScrollViewer clusterAlertStripScroller = null;              // holds the pinned lines; scrolls when they do not fit
        bool _clusterAlertStripUpdatePending;
        Button clusterAlertsBtn = null;                            // the bell button on the header canvas
        TextBlock clusterAlertsCountText = null;                   // how many callsigns and modes are being watched
        ClusterAlertsWindow clusterAlertsWindow = null;            // single instance
        DateTime _lastAlertCallsignAlertUtc = DateTime.MinValue;   // throttles the watch-list alert sound
        FrameworkElement clusterCenterLine = null;    // overlay that hosts the reference line (fills the table area)
        Grid clusterCenterLineBand = null;            // the movable strip (line + readout) positioned at the rows-area center
        TextBlock clusterCenterLineFreqText = null;   // live VFO frequency shown on the line
        System.Windows.Controls.Primitives.DataGridRowsPresenter clusterLiveScaleRowsHost = null;  // rows panel; Live Scale shifts it past the ends (see ClusterScaleOffset)
        int clusterLiveScaleAlignRetries = 0;         // guards the layout-not-ready retry loop of the scroll engine

        // Dragging the scale by hand (see ClusterDragTo): armed on the button press, live once the
        // pointer has moved far enough to mean it.
        bool _clusterDragArmed = false;
        bool _clusterDragging = false;
        Point _clusterDragFrom;
        double _clusterDragFromOffset = 0;
        int _clusterDragLastIndex = -1;               // last row sent to the radio, so one send per row
        System.Windows.Threading.DispatcherTimer _centerLineRevealTimer = null;  // debounces revealing the Live Scale readout band until the table layout settles
        bool _centerLineRevealed = false;             // the band is shown only after its centered position has stabilized (no startup flash)
        string clusterPreLiveScaleBandFilterMode = null;  // band-filter mode to restore when Live Scale is turned off
        string clusterPreLiveScaleSortMember = "UnixTime";
        System.ComponentModel.ListSortDirection clusterPreLiveScaleSortDir = System.ComponentModel.ListSortDirection.Descending;

        StackPanel clusterLastMinutesFilterPanel = null;
        StackPanel clusterBandSelectorPanel = null;
        StackPanel clusterModeSelectorPanel = null;
        ComboBox clusterLastMinutesComboBox = null;
        int clusterLastMinutesFilterValue = 60;
        DispatcherTimer clusterSingleClickOpenQrzTimer = null;
        string clusterPendingQrzCallsign = null;
        // DX callsign of the cluster-list row currently hovered, whose map dot is enlarged.
        string _lastHoveredSpotCall = null;
        Button clusterUndoButton = null;
        TextBlock clusterUndoCountText = null;
        TextBlock clusterSpotCountText = null;
        Border clusterSpotCountBadge = null;
        // ONE shared radio-undo history. Selecting a station in the cluster OR in the log table pushes
        // to this single stack, and both undo controls act on it: the cluster title-bar button and the
        // main-GUI icon. The main icon is shown only while the list is non-empty.
        Stack<(string FrequencyText, string ModeText, string DxCallsignText)> logRadioUndoStates = new Stack<(string FrequencyText, string ModeText, string DxCallsignText)>();
        // Alias so the existing cluster-undo code drives the same shared list (never a separate stack).
        Stack<(string FrequencyText, string ModeText, string DxCallsignText)> clusterUndoStates => logRadioUndoStates;
        bool clusterHeaderAlignmentRefreshPending = false;
        Action _clusterWidthHandlerCleanup = null;

        // Layout constants for the cluster window floating overlay panels
        const double ClusterOffScreenPosition = -400;
        const double ClusterHeaderCanvasHeight = 92;
        const double ClusterAlertsBellGap = 6;   // gap between the "Latest" toggle and the frame of the bell below it

        // What the 4 m box added to the band row (2026-12-14): one 19-pixel box and its 1 + 1 margin.
        // Everything to the right of the row, and every width worked out from it, moved by this much.
        const double ClusterFourMetersWidth = 21;

        // Where the A / K / SFI bars stand, measured from the header's left edge - which is the window's
        // corner plus its own inset. Two numbers, changed here and nowhere else.
        const double ClusterPropagationBarsLeft = 346 + ClusterFourMetersWidth;   // 346 settled by eye, before 4 m joined the band row
        const double ClusterPropagationBarsTop = 26;
        const double ClusterTableTopGap = 10;
        const double ClusterShowBandsPanelWidth = 115;
        // Fixed half-width used to center the active-band indicator under the Freq column.
        // Using a constant (instead of the indicator's live ActualWidth) keeps the Selected/
        // All Bands buttons at the same horizontal position whether the band is legal, illegal,
        // or a different band name (which would otherwise have a different text width).
        const double ClusterBandIndicatorHalfWidth = 15.0;
        // Gap between the legend's right edge and the Selected/Active band-filter group, and
        // between that group and the floating spot-count badge. These anchor the band group to
        // the legend (left) instead of to the Freq column, so resizing columns no longer moves it.
        const double ClusterLegendToBandGroupGap = 6.0;
        const double ClusterBandGroupToCounterGap = 10.0;
        // The counter badge and the Last/dropdown both sit this many px above the table top
        // (the table top is at canvas-Y == ClusterTableTopGap).
        const double ClusterControlsToTableGap = 2.0;
        const double ClusterBaseSharedVerticalShift = -45.0;
        const double ClusterLastMinutesDropdownTop = -45.0;
        const double ClusterLastMinutesDropdownWidth = 44;

        // Extra column references needed for width persistence on close
        DataGridColumn clusterCountryColumn = null;
        DataGridColumn clusterModeColumn = null;
        DataGridColumn clusterCommentColumn = null;
        DispatcherTimer _mapUpdateDebounceTimer = null;
        bool _dxQsoInProgress = false;
        // Spotter of the cluster spot the user last selected, so the map's DE button can center on
        // it. Kept with the DX callsign it belongs to, so a hand-typed DX doesn't reuse a stale spotter.
        double? _selectedSpotterLat, _selectedSpotterLon;
        string _selectedSpotterDxCall;
        AboutWindow about = null;
        OptionsWindow options = null;
        SearchWindow searchWindow = null;
        StatisticsWindow statisticsWindow = null;
        QRZPhotoWindow qrzPhotoWindow = null;
        double? qrzPhotoLeft = null;
        double? qrzPhotoTop = null;
        double? qrzPhotoWidth = null;
        double? qrzPhotoHeight = null;
        string currentQrzImageUrl = null; // Track current QRZ photo URL for graphics box display
        bool qrzPhotoClearQueued = false;

        BackgroundWorker AdifHandlerWorker;
        // volatile: the UDP receive callbacks read this on their own threads, to tell a real
        // datagram from the pending receive waking up because the socket was closed on the way out.
        private volatile bool _isShutdownCleanupDone = false;
        private bool _uploadOnExitHandled = false; // guards the single upload-on-exit pass in Window_Closing
        private bool _uploadInFlight = false; // true only while UploadAllAndCloseAsync's async work is actually running
        // UNUSED: BackgroundWorker for entire log QRZ processing was disabled.
        // Left commented for future reference if batch QRZ processing is needed:
        // BackgroundWorker EntireLogQrzWorker;

        private StickyWindow _stickyWindow;
        private State state = State.New;

        QSO QsoToUpdate;
        QSO QsoPreUpdate;
        QSO LastQSO;

        // Not a List<string> any more: 588,000 strings froze the program for seven seconds at every
        // start, in garbage collections. See CallsignIndex.
        private CallsignIndex callsignIndex = new CallsignIndex();
        private bool isApplyingSuggestion = false;
        // Set when a callsign is pulled from the cluster/map (not typed) so the suggestions dropdown stays closed.
        private bool suppressNextCallsignSuggestions = false;
        // Set while loading a logged QSO into the form for editing, so setting the DX callsign does not
        // trigger the lookup that would clear/overwrite the QSO's saved Name/Locator/Country/etc.
        private bool _suppressCallsignLookupForEdit = false;
        private const int DefaultCallsignSuggestionRows = 20;
        private const int MinCallsignSuggestionRows = 10;
        private const int MaxCallsignSuggestionRows = 30;
        private const double CallsignSuggestionRowHeight = 22;
        private const int CallsignLookupDebounceMs = 280;
        // How long the DX callsign must stay unchanged (after name/locator are shown) before the QRZ
        // photo is fetched. Quick typing/corrections bump callsignLookupRevision and skip the download.
        private const int QrzPhotoDelayMs = 0;
        // The visible-rows setting only controls how many rows are shown at once; the list can hold
        // up to this many matches so the user can scroll through the full set (often hundreds).
        private const int MaxCallsignSuggestionResults = 500;
        private int maxCallsignSuggestions = MaxCallsignSuggestionResults;
        // Last physical cursor position over the suggestion list. Used to ignore synthetic MouseMove
        // events WPF raises when the item under a stationary cursor changes (list re-populates after
        // deleting '?', or scrolls via the keyboard).
        private Point? lastCallsignSuggestionMousePos = null;
        private readonly PendingCallsigns _pendingCallsigns = new PendingCallsigns(CallsignDataFile("callsigns_new.txt"));
        private CallsignUploader _callsignUploader;
        private int callsignListVersion = 0;
        private int callsignLookupRevision = 0;

        DispatcherTimer UTCTimer = new DispatcherTimer();
        DispatcherTimer HeartbeatTimer = new DispatcherTimer();
        DispatcherTimer CallsignLookupDebounceTimer = new DispatcherTimer(DispatcherPriority.Background);
        DispatcherTimer VoiceMessageAvailabilityTimer = new DispatcherTimer();
        System.Windows.Forms.Timer NewDXCCTimer = new System.Windows.Forms.Timer();

        // High-Priority Stability Improvements
        private static readonly HttpClient _sharedHttpClient = new HttpClient(new WebRequestHandler { CachePolicy = new HttpRequestCachePolicy(HttpRequestCacheLevel.BypassCache) }) { Timeout = TimeSpan.FromSeconds(20) };
        // Serializes access to the shared database (inserts, batch import, full refresh) across the
        // UI thread and background threads (UDP loggers, ADIF import worker). Use this instead of
        // lock(this), which external code could also lock on and deadlock.
        private readonly object _syncLock = new object();

        private string title = "HolyLogger   V" + System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString(3) + "   ";
        private const int SEND_CHUNK_SIZE = 50;
        private const string SpotClusterHost = "dxc.ai9t.com";
        private const int SpotClusterPort = 7300;
        private const int SpotClusterConnectAttempts = 5;
        private const int SpotClusterConnectTimeoutMs = 3000;
        private const int SpotClusterReadTimeoutMs = 10000;
        private static string HolyClusterWebSocketUrl = "wss://holycluster.iarc.org/spots_ws";

        // How long one attempt to open the cluster connection may take before it is given up and
        // retried. Generous on purpose: a slow link that is going to succeed should be allowed to,
        // and failing early costs a full ten-second wait before the next try.
        private const int ClusterConnectTimeoutMs = 20000;

        // (The old ApplyClusterTableHeaderBackgroundFromSettings is gone: the header style's
        // Background is a DynamicResource on the LogHeaderBg token, so scheme switches and
        // Customize Colors edits repaint it without any re-apply.)
    }

    // ── NOT DESCRIBED TO ACCESSIBILITY PROGRAMS (2026-11-28) ─────────────────────────────────────────
    //
    // A friend's HolyLogger froze for 43-45 s, five times (holylogger-log-21/22, FREEZE lines). Every
    // stack was the same: Windows' text input (TextStore.GetTextExt) made WPF lay the window out, and
    // because some program on his PC was listening through UI Automation (the accessibility system),
    // WPF then walked the whole window's automation tree (AutomationPeer.UpdateSubtree) and told that
    // program about each change - waiting each time for the other program to answer
    // (UiaCore RawUiaHostProviderFromHwnd -> WaitForMultipleObjects). Which program it was is not known.
    //
    // HolyLogger needs nothing from such programs. So the main window and the cluster window - the two
    // big trees, with the log and the spot tables - hand out a window peer with NO children: the
    // window itself is still seen (its title, that it is there), but nothing inside it is walked or
    // reported, so there is nothing to wait for. The cost: a screen reader cannot read inside these two
    // windows. He decided to do it and see whether any user has a problem with that.
    internal sealed class NoInsideAutomationPeer : System.Windows.Automation.Peers.WindowAutomationPeer
    {
        public NoInsideAutomationPeer(Window owner) : base(owner) { }

        protected override List<System.Windows.Automation.Peers.AutomationPeer> GetChildrenCore() { return null; }
    }

    // The cluster window is made in code (GenerateNewClusterWindow), so it is this rather than a Window.
    internal sealed class NoInsideAutomationWindow : Window
    {
        protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer()
        {
            return new NoInsideAutomationPeer(this);
        }
    }
}

