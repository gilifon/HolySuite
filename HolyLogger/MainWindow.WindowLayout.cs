using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace HolyLogger
{
    public partial class MainWindow
    {
        // VIEW > RESET WINDOW LAYOUT. The three windows an operator lives in, side by side on the screen
        // the log is on: the Radio Control Panel at the left, the log in the middle at its narrowest,
        // the Cluster at the right - one top line, a few pixels apart, standing on the bottom of the
        // screen (his word, 2026-12-06: "sit on the lower edge"). His own arrangement: panel 248, log
        // 1031 x 839 on a 1920 x 1080 screen, gaps of 5-6.
        //
        // HEIGHT: tall enough for the log table to show the number of QSO rows set in Options > User
        // Interface (LogTableRows, his choice 12). Measured on the open window: the rows area now, the
        // height of one row, and the window grows or shrinks by the difference. Never taller than the
        // screen (his words: "can not give a number that will push the main window to the sky"), never
        // lower than the log's MinHeight. When it cannot be measured (no row in the table yet) it is
        // 81% of the screen, his 839 of a 1040 work area. The space left over is at the top.
        //
        // THE CLUSTER ENDS JUST PAST THE SPACE-WEATHER BOX (A, K, SFI from NOAA) at the right of its
        // header: everything the header holds is then in view, and nothing wider is wasted.
        //
        // This is the one place a window is moved on purpose: he asked for it, from a menu. It never
        // changes monitor - everything goes on the screen the log window is on, measured by
        // WorkAreaContaining (the real monitor, never SystemParameters.WorkArea - he has two).
        private const double LayoutGap = 3;
        private const double LayoutBottomGap = 10;   // under the windows: "a few more px up" (2026-12-06)
        private const double LayoutHeightShare = 0.81;

        private void ResetWindowLayoutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try { FactoryLayout(); LayoutChosen("Factory"); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // THE START FOLLOWS THE LAYOUT WITH THE GREEN LIGHT (his report, 2026-12-28: My Favorite Channels was
        // in his saved layout and did not come back at the start). Once the log and the windows that open
        // with it are drawn. The windows that go with a mode (CW keyer, CW decoder, RTTY decoder) are not
        // closed here: they have just come up with the radio's mode, by their own rule.
        // "Factory", "Mine", "Mine2", or null: no layout decides which windows open at the start.
        private string LayoutToFollowAtStart()
        {
            if (_firstStartLayout) return null;      // it sets its own places
            string chosen = Properties.Settings.Default.WindowLayoutChosen;
            if (chosen == "Factory") return chosen;
            // A layout saved before it held every window has only places, and those come back by themselves.
            return IsMyLayout(chosen) && HasAllWindows(MyLayoutText(NumberOf(chosen))) ? chosen : null;
        }

        private void FollowLayoutAtStart()
        {
            EventHandler once = null;
            once = (s, e) =>
            {
                ContentRendered -= once;
                // AT ONCE, in the same go as the panel, the cluster and the map (his report, 2026-12-28).
                // Left for a quiet moment it ran 6 seconds after the log was painted, behind the cluster's
                // spots and the lists read at the start, and My Favorite Channels came up long after the rest.
                try
                {
                    string chosen = LayoutToFollowAtStart();
                    if (chosen == null) return;
                    Log.Step("painted: window layout - starting (" + chosen + ")");
                    if (IsMyLayout(chosen)) ApplyMyLayout(NumberOf(chosen), atStart: true); else FactoryLayout(atStart: true);
                    Log.Step("painted: window layout - done");
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
            ContentRendered += once;
        }

        // FACTORY LAYOUT SHOWS ALL THREE WINDOWS (his word, 2026-12-27): the Radio Control Panel and the
        // Cluster open when he had closed them. My Layout is the one that keeps a window closed.
        // AND ONLY THOSE (his report, 2026-12-28: My Favorite Channels stayed open): every window beside
        // the log closes, and the CW decoder is there in CW and not outside it. A floating map goes back
        // onto the log, its factory place.
        // The places are saved first, so a window that opens here opens in its place. Once it is drawn
        // the layout is worked out again: only an open window can be measured.
        private void FactoryLayout(bool atStart = false)
        {
            var closed = new List<string>();
            foreach (var side in SideWindows())
            {
                if (!IsOpenNow(side.Window())) continue;
                if (side.Key == "Map" && _mapWindow.IsPinned) continue;     // a part of the log
                if (atStart && side.GoesWithMode) continue;
                try
                {
                    if (side.Key == "Map") _mapWindow.SetPinned(true); else side.Close();
                    closed.Add(side.Key);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            bool inCw = IsCwModeActive();
            if (!inCw && !atStart) CloseCwDecodeByProgram("Factory Layout, not in CW");

            bool openPanel = radioPanel == null, openCluster = clusterWindow == null, openCw = inCw && cwDecodeWindow == null;
            ResetWindowLayout();
            Log.Warn("WINDOW LAYOUT closed: " + string.Join(" ", closed));

            if (openPanel) RadioControlPanelMenuItem_Click(null, null);
            if (openCluster) ClusterMenuItem_Click(null, null);
            if (openCw) OpenCwDecodeWindow();
            // Closed by hand earlier, the decoder would stay away in CW too; the factory layout has it there.
            RememberCwDecodeOpen(true);
            if (!openPanel && !openCluster && !openCw && closed.Count == 0) return;
            Log.Warn("WINDOW LAYOUT opened:" + (openPanel ? " Radio Control Panel" : "") + (openCluster ? " Cluster" : "") + (openCw ? " CW decoder" : ""));

            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { ResetWindowLayout(); Activate(); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        // ── THE WINDOWS BESIDE THE LOG ───────────────────────────────────────────────────────────
        //
        // Every window that can stand open while he works, but for the four that have a place in the
        // layouts by themselves (panel, log, cluster, CW decoder). Factory Layout closes them; Save My
        // Layout remembers the open ones and My Layout brings them back (his word, 2026-12-28: "respect
        // everything that is opened at its location and its size"). A NEW WINDOW OF THIS KIND GOES HERE.
        // Open == null: closed by Factory Layout, but My Layout does not open it - it shows one station or
        // one list, which is gone. Not here at all: windows in the middle of a job (an upload, the Log
        // Fixer with its ticks, Options, the wizard) - no layout may take those away.
        private sealed class SideWindow
        {
            public string Key;
            public Func<Window> Window;
            public Action Open, Close;
            public bool GoesWithMode => Key == "CwKeyer" || Key == "Rtty";
        }

        private IEnumerable<SideWindow> SideWindows()
        {
            SideWindow Side(string key, Func<Window> window, Action open, Action close = null) =>
                new SideWindow { Key = key, Window = window, Open = open, Close = close ?? (() => window()?.Close()) };

            yield return Side("CwKeyer", () => cwKeyboard, () => OpenCwKeyboard(), () => CloseCwKeyboardByProgram("the window layout"));
            yield return Side("Rtty", () => rttyDecodeWindow, OpenRttyDecodeWindow, CloseRttyByProgram);
            yield return Side("Map", () => _mapWindow, () => { ShowMapWindow(); RememberMapShown(true); },
                                                       () => { _mapWindow.HideMap(); RememberMapShown(false); });
            yield return Side("Signboard", () => signboard, GenerateNewSignboardWindow);
            yield return Side("Timer", () => timerscreen, GenerateNewTimerWindow);
            yield return Side("Matrix", () => matrix, GenerateNewMatrixWindow);
            yield return Side("Spotted", () => _spottedWindow, OpenSpottedWindow);
            yield return Side("Channels", () => _channelsWindow, ShowChannelsWindow);
            yield return Side("TryAgain", () => _tryAgainWindow, () => Btn_TryAgain_Click(null, null));
            yield return Side("QsoRate", () => qsoRateWindow, () => QsoRateBtn_Click(null, null));
            yield return Side("Alerts", () => clusterAlertsWindow, OpenClusterAlertsWindow);
            yield return Side("AudioMessages", () => _audioMessagesWindow, () => OpenAudioMessagesWindow(0));
            yield return Side("Manual", () => _userManualWindow, () => UserManualMenuItem_Click(null, null));
            yield return Side("QrzPhoto", () => qrzPhotoWindow, null);
            yield return Side("WorkshopPart", () => subsetWorkshop, null);
            yield return Side("StatisticsPart", () => filteredStatisticsWindow, null);
            yield return Side("Statistics", () => statisticsWindow, () => StatisticsMenuItem_Click(null, null));
            yield return Side("Workshop", () => searchWindow, () => SearchMenuItem_Click(null, null));
        }

        // Some of the fields above keep a window after it closed; a closed one is never visible.
        private static bool IsOpenNow(Window w) => w != null && w.IsVisible;

        // HE KNOWS THE TWO LAYOUTS (his request, 2026-12-14: "make sure the user ... be aware of My
        // Layout"). "Factory", "Mine" or "Mine2", the one he chose last; "Seen" when the menu tour showed them.
        // Empty: Check My Settings says so. The Factory Layout a new install gets by itself is not a choice.
        private void LayoutChosen(string what)
        {
            var s = Properties.Settings.Default;
            if (what == "Seen" && !string.IsNullOrEmpty(s.WindowLayoutChosen)) return;
            if (s.WindowLayoutChosen == what) return;
            s.WindowLayoutChosen = what;
            s.Save();
            RefreshSetupFlag(true);
        }

        // Check My Settings > Window layout > Set. The X changes nothing.
        private void AskWindowLayout()
        {
            int keepAs = NumberOf(Properties.Settings.Default.WindowLayoutChosen);   // the one in use; 1 when none is
            bool factory = HolyMessageBox.ShowConfirm(LayoutQuestion(keepAs), "Window Layout", HolyMsgType.Info,
                (Window)_checkSettings ?? this, out bool dismissed, LayoutFactoryWord, LayoutKeepWord);
            if (dismissed) return;
            if (factory) ResetWindowLayoutMenuItem_Click(null, null);
            else SaveMyLayout(keepAs);
        }

        internal const string LayoutFactoryWord = "Use Factory Layout", LayoutKeepWord = "Keep my windows as they are";
        internal static string LayoutQuestion(int keepAs) =>
            "Factory Layout: the Radio Control Panel, the log and the Cluster stand side by side. In CW, the CW Decoder too. Other windows close.\n\n" +
            "Keep: your own places. Your windows stay where they are now, and HolyLogger remembers them as My Layout " + keepAs + ".\n\n" +
            "You can change this at any time in View > Window Layout. You can have two layouts of your own there: My Layout 1 and My Layout 2.";

        // ── MY LAYOUT ────────────────────────────────────────────────────────────────────────────
        //
        // His own arrangement beside the factory one (his word, 2026-12-07): View > Window Layout >
        // Save My Layout remembers where the Radio Control Panel, the log, the Cluster and the CW
        // decoder are now and their sizes; My Layout puts them back. One setting, MyWindowLayout,
        // kept out of profiles like every other window place - it belongs to this computer's screens.
        // A window whose saved place is on no screen now (a monitor taken away) is left where it is.
        //
        // AND WHICH OF THEM WERE OPEN (his word, 2026-12-27): "only those windows will pop up". My Layout
        // opens the ones that were open at Save My Layout and closes the ones that were closed. The list
        // is one more part, "Open=Panel,Cluster"; ParseMyLayout passes over it, and so does an older
        // version. A layout saved before this has no list: it opens and closes nothing.
        //
        // ALL THE OTHER OPEN WINDOWS TOO, since 2026-12-28 (SideWindows). "All=1" says that the list covers
        // them; without it - a layout saved before - they are left as they are. A pinned map has no place of
        // its own: open, but with no place, means pinned.
        //
        // TWO OF THEM, My Layout 1 and My Layout 2, each with its own Save (his word, 2026-12-28: "it's only a
        // matter of time until users will ask for more than one"). Two saves and not one: with one he would
        // have to remember which layout he is in, and a mistake writes over the good one. The layout saved
        // before there were two is number 1: its setting (MyWindowLayout) and its mark ("Mine") are as they were.
        internal static bool IsMyLayout(string chosen) => chosen == "Mine" || chosen == "Mine2";
        internal static int NumberOf(string chosen) => chosen == "Mine2" ? 2 : 1;
        internal static string MarkOf(int number) => number == 2 ? "Mine2" : "Mine";
        private static string MyLayoutText(int number) =>
            number == 2 ? Properties.Settings.Default.MyWindowLayout2 : Properties.Settings.Default.MyWindowLayout;

        private const string MyLayoutAllMark = "All=1";
        private const string MyLayoutOpenKey = "Open=";

        // AND WHICH OF THEM FILLED THE SCREEN (4X1ZQ, 2026-12-28: "does not save my layout"). A maximized
        // window has the place it goes back to written like any other, so without this it came back small.
        // A layout saved before has no such part: nothing is maximized, as it was.
        private const string MyLayoutMaxKey = "Max=";

        internal static string FormatMyLayoutOpen(IEnumerable<string> open) => MyLayoutOpenKey + string.Join(",", open);

        internal static string FormatMyLayoutMax(IEnumerable<string> maximized) => MyLayoutMaxKey + string.Join(",", maximized);

        // The windows that were open, or null when the layout does not say.
        internal static HashSet<string> ParseMyLayoutOpen(string text) => ParseMyLayoutList(text, MyLayoutOpenKey);

        internal static HashSet<string> ParseMyLayoutMax(string text) =>
            ParseMyLayoutList(text, MyLayoutMaxKey) ?? new HashSet<string>(StringComparer.Ordinal);

        private static HashSet<string> ParseMyLayoutList(string text, string key)
        {
            foreach (string part in (text ?? "").Split(';'))
                if (part.StartsWith(key, StringComparison.Ordinal))
                    return new HashSet<string>(part.Substring(key.Length)
                        .Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            return null;
        }

        // Every window that can be in the layout and is open now, by its name there.
        private IEnumerable<KeyValuePair<string, Window>> LayoutWindowsNow()
        {
            yield return new KeyValuePair<string, Window>("Main", this);
            if (radioPanel != null) yield return new KeyValuePair<string, Window>("Panel", radioPanel);
            if (clusterWindow != null) yield return new KeyValuePair<string, Window>("Cluster", clusterWindow);
            if (cwDecodeWindow != null) yield return new KeyValuePair<string, Window>("CwDecode", cwDecodeWindow);
            foreach (var side in SideWindows())
                if (side.Open != null && IsOpenNow(side.Window())) yield return new KeyValuePair<string, Window>(side.Key, side.Window());
        }

        internal static string FormatMyLayout(IDictionary<string, Rect> places)
        {
            var parts = new List<string>();
            foreach (string key in places.Keys)
            {
                Rect r = places[key];
                if (r.IsEmpty || !IsReal(r.Left) || !IsReal(r.Top)) continue;
                parts.Add(key + "=" + string.Join(",", new[] { r.Left, r.Top, r.Width, r.Height }
                    .Select(v => Math.Round(v).ToString(CultureInfo.InvariantCulture))));
            }
            return string.Join(";", parts);
        }

        internal static Dictionary<string, Rect> ParseMyLayout(string text)
        {
            var places = new Dictionary<string, Rect>(StringComparer.Ordinal);
            if (string.IsNullOrWhiteSpace(text)) return places;
            foreach (string part in text.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq <= 0) continue;
                string[] n = part.Substring(eq + 1).Split(',');
                if (n.Length != 4) continue;
                var v = new double[4];
                bool ok = true;
                for (int i = 0; i < 4; i++)
                    ok &= double.TryParse(n[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) && IsReal(v[i]);
                if (!ok || v[2] < 0 || v[3] < 0) continue;
                places[part.Substring(0, eq)] = new Rect(v[0], v[1], v[2], v[3]);
            }
            return places;
        }

        private static bool IsReal(double d) => !double.IsNaN(d) && !double.IsInfinity(d);

        private static Rect PlaceOf(Window w)
        {
            if (w == null) return Rect.Empty;
            return w.WindowState == WindowState.Normal
                ? new Rect(w.Left, w.Top, w.ActualWidth, w.ActualHeight)
                : w.RestoreBounds;
        }

        private void SaveMyLayoutMenuItem_Click(object sender, RoutedEventArgs e) => SaveMyLayout(sender == SaveMyLayout2MenuItem ? 2 : 1);

        private void SaveMyLayout(int number)
        {
            try
            {
                var s = Properties.Settings.Default;
                var places = new Dictionary<string, Rect>(StringComparer.Ordinal)
                {
                    ["Main"] = PlaceOf(this),
                    ["Panel"] = radioPanel != null ? PlaceOf(radioPanel) : new Rect(s.RadioPanelWindowLeft, s.RadioPanelWindowTop, 0, 0),
                    ["Cluster"] = clusterWindow != null ? PlaceOf(clusterWindow)
                                  : new Rect(s.ClusterWindowLeft, s.ClusterWindowTop, Math.Max(0, s.ClusterWindowWidth), Math.Max(0, s.ClusterWindowHeight)),
                };
                if (cwDecodeWindow != null) places["CwDecode"] = PlaceOf(cwDecodeWindow);
                else if (WindowBounds.TryGetSaved("CwDecode", out Rect cw)) places["CwDecode"] = cw;

                var open = new List<string>();
                if (radioPanel != null) open.Add("Panel");
                if (clusterWindow != null) open.Add("Cluster");
                if (cwDecodeWindow != null) open.Add("CwDecode");

                foreach (var side in SideWindows())
                {
                    if (side.Open == null || !IsOpenNow(side.Window())) continue;
                    open.Add(side.Key);
                    if (side.Key != "Map" || !_mapWindow.IsPinned) places[side.Key] = PlaceOf(side.Window());
                }

                string text = FormatMyLayout(places) + ";" + FormatMyLayoutOpen(open) + ";" + MyLayoutAllMark;
                var maximized = LayoutWindowsNow().Where(w => w.Value.WindowState == WindowState.Maximized).Select(w => w.Key).ToList();
                if (maximized.Count > 0) text += ";" + FormatMyLayoutMax(maximized);
                if (number == 2) s.MyWindowLayout2 = text; else s.MyWindowLayout = text;
                s.Save();
                Log.Warn("MY LAYOUT " + number + " saved: " + text);
                LayoutChosen(MarkOf(number));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void MyLayoutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            int number = sender == MyLayout2MenuItem ? 2 : 1;
            try { ApplyMyLayout(number); LayoutChosen(MarkOf(number)); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // "My Layout 1" and "2" can each only be chosen once it is saved.
        private void WindowLayoutMenuItem_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            try
            {
                MyLayoutMenuItem.IsEnabled = ParseMyLayout(MyLayoutText(1)).Count > 0;
                MyLayout2MenuItem.IsEnabled = ParseMyLayout(MyLayoutText(2)).Count > 0;
                // The green light: the layout chosen last (his request, 2026-12-28).
                string chosen = Properties.Settings.Default.WindowLayoutChosen;
                ResetWindowLayoutMenuItem.Tag = chosen == "Factory" ? "WindowOpen" : null;
                MyLayoutMenuItem.Tag = chosen == "Mine" ? "WindowOpen" : null;
                MyLayout2MenuItem.Tag = chosen == "Mine2" ? "WindowOpen" : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ApplyMyLayout(int number, bool atStart = false)
        {
            var s = Properties.Settings.Default;
            string text = MyLayoutText(number);
            var places = ParseMyLayout(text);
            var skipped = new List<string>();   // by the names of LayoutWindowsNow: these do not fill a screen either (2027-01-01)
            Rect r;

            if (places.TryGetValue("Main", out r))
            {
                if (!IsPositionOnScreen(r.Left, r.Top)) skipped.Add("Main");
                else
                {
                    if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
                    Left = r.Left; Top = r.Top;
                    if (r.Width > 0) Width = Math.Max(r.Width, MinWidth);
                    if (r.Height > 0) Height = Math.Max(r.Height, MinHeight);
                    s.MainWindowLeft = Left; s.MainWindowTop = Top; s.MainWindowWidth = Width; s.MainWindowHeight = Height;
                }
            }

            // The panel sizes itself to its buttons: only its place.
            if (places.TryGetValue("Panel", out r))
            {
                if (!IsPositionOnScreen(r.Left, r.Top)) skipped.Add("Panel");
                else
                {
                    s.RadioPanelWindowLeft = r.Left; s.RadioPanelWindowTop = r.Top;
                    if (radioPanel != null)
                    {
                        if (radioPanel.WindowState != WindowState.Normal) radioPanel.WindowState = WindowState.Normal;
                        radioPanel.Left = r.Left; radioPanel.Top = r.Top;
                    }
                }
            }

            if (places.TryGetValue("Cluster", out r))
            {
                if (!IsPositionOnScreen(r.Left, r.Top)) skipped.Add("Cluster");
                else
                {
                    s.ClusterWindowLeft = r.Left; s.ClusterWindowTop = r.Top;
                    if (r.Width > 0) s.ClusterWindowWidth = r.Width;
                    if (r.Height > 0) s.ClusterWindowHeight = r.Height;
                    if (clusterWindow != null)
                    {
                        if (clusterWindow.WindowState != WindowState.Normal) clusterWindow.WindowState = WindowState.Normal;
                        clusterWindow.Left = r.Left; clusterWindow.Top = r.Top;
                        if (r.Width > 0) clusterWindow.Width = Math.Max(r.Width, clusterWindow.MinWidth);
                        if (r.Height > 0) clusterWindow.Height = Math.Max(r.Height, clusterWindow.MinHeight);
                    }
                }
            }

            // Shut, the CW decoder opens there next time.
            if (places.TryGetValue("CwDecode", out r) && r.Width > 0 && r.Height > 0)
            {
                if (!IsPositionOnScreen(r.Left, r.Top)) skipped.Add("CwDecode");
                else
                {
                    if (cwDecodeWindow != null)
                    {
                        if (cwDecodeWindow.WindowState != WindowState.Normal) cwDecodeWindow.WindowState = WindowState.Normal;
                        cwDecodeWindow.Left = r.Left; cwDecodeWindow.Top = r.Top;
                        cwDecodeWindow.Width = Math.Max(r.Width, cwDecodeWindow.MinWidth);
                        cwDecodeWindow.Height = Math.Max(r.Height, cwDecodeWindow.MinHeight);
                    }
                    WindowBounds.SaveRect("CwDecode", r);
                }
            }

            s.Save();

            // After the places: a window that opens here opens in the place just written.
            HashSet<string> open = ParseMyLayoutOpen(text);
            if (open != null)
            {
                if (HasAllWindows(text)) PutSideWindowsBack(open, places, skipped, atStart);
                OpenAndCloseLikeMyLayout(open, atStart);
            }

            // Last, when every window has its place: that place is where it goes when he makes it small again,
            // and the screen it is on is the one it fills.
            HashSet<string> full = ParseMyLayoutMax(text);
            foreach (var w in LayoutWindowsNow().Where(w => full.Contains(w.Key) && !skipped.Contains(w.Key)).ToList())
            {
                try { w.Value.WindowState = WindowState.Maximized; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }

            Log.Warn("MY LAYOUT " + number + " put back: " + text
                     + (skipped.Count > 0 ? "; left alone, on no screen now: " + string.Join(", ", skipped) : ""));
        }

        internal static bool HasAllWindows(string text) => (text ?? "").Split(';').Contains(MyLayoutAllMark);

        private void PutSideWindowsBack(HashSet<string> open, Dictionary<string, Rect> places, List<string> skipped, bool atStart)
        {
            bool opened = false;
            foreach (var side in SideWindows())
            {
                try
                {
                    if (!open.Contains(side.Key))
                    {
                        if (IsOpenNow(side.Window()) && !(atStart && side.GoesWithMode)) side.Close();
                        continue;
                    }
                    if (side.Open == null) continue;
                    if (!IsOpenNow(side.Window())) { side.Open(); opened = true; }
                    Window w = side.Window();
                    if (!IsOpenNow(w)) { skipped.Add(side.Key); continue; }

                    bool hasPlace = places.TryGetValue(side.Key, out Rect r);
                    if (side.Key == "Map") _mapWindow.SetPinned(!hasPlace);
                    if (!hasPlace) continue;
                    if (!IsPositionOnScreen(r.Left, r.Top)) { skipped.Add(side.Key); continue; }

                    if (w.WindowState != WindowState.Normal) w.WindowState = WindowState.Normal;
                    w.Left = r.Left; w.Top = r.Top;
                    // A window that sizes itself to what is in it keeps doing so.
                    bool ownWidth = w.SizeToContent == SizeToContent.Width || w.SizeToContent == SizeToContent.WidthAndHeight;
                    bool ownHeight = w.SizeToContent == SizeToContent.Height || w.SizeToContent == SizeToContent.WidthAndHeight;
                    if (r.Width > 0 && !ownWidth) w.Width = Math.Max(r.Width, w.MinWidth);
                    if (r.Height > 0 && !ownHeight) w.Height = Math.Max(r.Height, w.MinHeight);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            if (opened) Activate();
        }

        private void OpenAndCloseLikeMyLayout(HashSet<string> open, bool atStart)
        {
            bool opened = false;

            if (!open.Contains("Panel")) radioPanel?.Close();
            else if (radioPanel == null) { RadioControlPanelMenuItem_Click(null, null); opened = true; }

            if (!open.Contains("Cluster")) clusterWindow?.Close();
            else if (clusterWindow == null) { ClusterMenuItem_Click(null, null); opened = true; }

            // Closed by the program, not by him: it still opens when the radio comes into CW.
            if (!open.Contains("CwDecode")) { if (!atStart) CloseCwDecodeByProgram("My Layout was saved with it closed"); }
            else if (cwDecodeWindow == null) { OpenCwDecodeWindow(); opened = true; }

            if (opened) Activate();
        }

        internal sealed class WindowLayoutPlan
        {
            public double Top, Height, PanelLeft, MainLeft, ClusterLeft, ClusterWidth;
        }

        // The arithmetic alone, so it can be checked without a screen (WindowLayoutTests).
        internal static WindowLayoutPlan PlanWindowLayout(Rect wa, double panelW, double mainW,
                                                          double clusterW, double clusterMin, double mainMinHeight,
                                                          double wantedHeight = double.NaN)
        {
            var p = new WindowLayoutPlan();

            double room = wa.Width - panelW - mainW - 2 * LayoutGap;
            if (clusterW > room) clusterW = Math.Max(clusterMin, room);
            p.ClusterWidth = clusterW;

            double height = double.IsNaN(wantedHeight) || wantedHeight <= 0
                ? Math.Round(wa.Height * LayoutHeightShare) : Math.Ceiling(wantedHeight);
            // A gap under the windows too, a little more than between them, so the bottom edge of the
            // log is plainly in view above the taskbar (his word, 2026-12-06).
            double room_h = wa.Height - LayoutBottomGap;
            height = Math.Max(height, Math.Min(mainMinHeight, room_h));
            p.Height = Math.Min(height, room_h);
            p.Top = wa.Bottom - LayoutBottomGap - p.Height;   // on the bottom of the screen

            // Centred across the screen when there is room; from its left edge when there is not.
            double total = panelW + mainW + clusterW + 2 * LayoutGap;
            double x = wa.Left + Math.Max(0, Math.Floor((wa.Width - total) / 2));
            p.PanelLeft = x;
            p.MainLeft = x + panelW + LayoutGap;
            p.ClusterLeft = p.MainLeft + mainW + LayoutGap;
            // A screen too narrow for all three: the cluster keeps its whole width at the right edge,
            // over the end of the log, so every title bar can still be grabbed.
            if (p.ClusterLeft + clusterW > wa.Right) p.ClusterLeft = Math.Max(wa.Left, wa.Right - clusterW);
            return p;
        }

        // The cluster width whose right edge is LayoutGap past the right edge of the A/K/SFI box.
        //
        // Measured on the open window when the box shows all three bars: the box stands at a fixed place
        // from the window's left (ClusterPropagationBarsLeft), so the width is the window as it is now,
        // less the room it has to the right of the box, plus the gap. When the box cannot be measured
        // (cluster shut, or so narrow that bars are hidden) it is worked out from the same constants the
        // header is built from. Never so narrow that a bar would be given up (UpdatePropagationBarsVisibility).
        private double ClusterWidthToSpaceWeatherBox()
        {
            double perBar = PropBarBoxWidth + 4;   // a column and its 2 + 2 margin
            double width = 0;

            try
            {
                var client = clusterWindow?.Content as FrameworkElement;
                var box = (FrameworkElement)_propagationFrame ?? _propagationPanel;
                bool allBars = _propColumnsByDropOrder.Count > 0
                               && _propColumnsByDropOrder.TrueForAll(c => c.Visibility == Visibility.Visible && c.ActualWidth > 0);
                if (client != null && box != null && allBars && box.IsVisible && client.ActualWidth > 0
                    && clusterWindow.ActualWidth > 0 && box.IsDescendantOf(client))
                {
                    perBar = _propColumnsByDropOrder[_propColumnsByDropOrder.Count - 1].ActualWidth + 4;
                    double boxRight = box.TransformToAncestor(client).Transform(new Point(box.ActualWidth, 0)).X;
                    width = clusterWindow.ActualWidth - (client.ActualWidth - boxRight) + LayoutGap;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            if (width <= 0)
            {
                // Box: three columns and its 2-pixel frame on both sides. Window: about 16 of frame.
                double chrome = clusterWindow != null && clusterWindow.Content is FrameworkElement c && c.ActualWidth > 0
                    ? clusterWindow.ActualWidth - c.ActualWidth : 16;
                width = ClusterPropagationBarsLeft + 3 * perBar + 4 + chrome + LayoutGap;
            }

            double keepsAllBars = PropagationOneBarNeedsWidth + 2 * perBar + 1;
            return Math.Ceiling(Math.Max(width, keepsAllBars));
        }

        internal const int MinLogTableRows = 5, MaxLogTableRows = 30, DefaultLogTableRows = 12;

        internal static int NormalizeLogTableRows(int rows)
        {
            if (rows <= 0) return DefaultLogTableRows;
            return Math.Max(MinLogTableRows, Math.Min(MaxLogTableRows, rows));
        }

        // The main window height at which the log table shows exactly this many rows, or NaN when it
        // cannot be measured. The rows area is the table's ScrollContentPresenter (in pixels - the
        // ScrollViewer's own viewport counts items, the table scrolls by row); one row is the first row
        // on screen. The window is not resized here: the caller caps the answer to the screen first.
        private double HeightForLogRows(int rows)
        {
            try
            {
                if (QSODataGrid == null || !QSODataGrid.IsVisible || ActualHeight <= 0) return double.NaN;
                var presenter = FindVisualChild<ScrollContentPresenter>(QSODataGrid);
                if (presenter == null || presenter.ActualHeight <= 0) return double.NaN;

                double rowH = double.NaN;
                for (int i = 0; i < QSODataGrid.Items.Count && i < 50; i++)
                {
                    if (QSODataGrid.ItemContainerGenerator.ContainerFromIndex(i) is DataGridRow r && r.ActualHeight > 0)
                    { rowH = r.ActualHeight; break; }
                }
                if (double.IsNaN(rowH) && !double.IsNaN(QSODataGrid.RowHeight) && QSODataGrid.RowHeight > 0)
                    rowH = QSODataGrid.RowHeight;
                if (double.IsNaN(rowH)) return double.NaN;

                return ActualHeight + rows * rowH - presenter.ActualHeight;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return double.NaN; }
        }

        // THE CW DECODER goes ABOVE THE LOG (his word, 2026-12-06): as wide as the log and at the same
        // left, from 10 pixels below the top of the screen down to the log's top, less the gap. Open, it
        // moves at once; shut, its saved place is written so it opens there next time (in CW it opens
        // by itself). A screen with too little room above the log: never shorter than its minimum - it
        // climbs to the top of the screen first, and only then reaches down over the log.
        private const double CwDecodeTopGap = 10;

        internal static Rect PlanCwDecodeRect(Rect wa, double mainLeft, double mainTop, double mainW, double minHeight)
        {
            double bottom = mainTop - LayoutGap;
            double top = wa.Top + CwDecodeTopGap;
            if (bottom - top < minHeight) top = Math.Max(wa.Top, bottom - minHeight);
            double height = Math.Max(minHeight, bottom - top);
            return new Rect(mainLeft, top, mainW, height);
        }

        // Where the decoder goes now, against the log window as it stands.
        private Rect CwDecodeRectAboveLog()
        {
            Rect wa = WorkAreaContaining(Left + Math.Max(0, ActualWidth) / 2, Top + 10);
            double w = ActualWidth > 0 ? ActualWidth : Width;
            double minH = cwDecodeWindow != null && WindowFit.DesignMinHeight(cwDecodeWindow) > 0 ? WindowFit.DesignMinHeight(cwDecodeWindow) : 150;
            return PlanCwDecodeRect(wa, Left, Top, w, minH);
        }

        private void PlaceCwDecodeAboveLog(double mainLeft, double mainTop, double mainW, Rect wa)
        {
            double minH = cwDecodeWindow != null && WindowFit.DesignMinHeight(cwDecodeWindow) > 0 ? WindowFit.DesignMinHeight(cwDecodeWindow) : 150;
            Rect r = PlanCwDecodeRect(wa, mainLeft, mainTop, mainW, minH);
            if (cwDecodeWindow != null)
            {
                if (cwDecodeWindow.WindowState != WindowState.Normal) cwDecodeWindow.WindowState = WindowState.Normal;
                cwDecodeWindow.Left = r.Left;
                cwDecodeWindow.Top = r.Top;
                cwDecodeWindow.Width = Math.Max(r.Width, cwDecodeWindow.MinWidth);
                cwDecodeWindow.Height = r.Height;
            }
            WindowBounds.SaveRect("CwDecode", r);
            Log.Warn($"WINDOW LAYOUT CW decoder {r.Left},{r.Top} {r.Width}x{r.Height} (open: {cwDecodeWindow != null}).");
        }

        private void ResetWindowLayout()
        {
            if (WindowState != WindowState.Normal) WindowState = WindowState.Normal;
            Rect wa = WorkAreaContaining(Left + Math.Max(0, ActualWidth) / 2, Top + 10);

            // Widths. The log at its own minimum (it follows the pinned map, so it is read live), the
            // panel at its fixed width, the cluster as it is now - narrowed only if the screen needs it.
            double panelW = radioPanel != null && radioPanel.ActualWidth > 0 ? radioPanel.ActualWidth : 248;
            double mainW = Math.Max(WindowFit.DesignMinWidth(this), 400);
            double clusterW = ClusterWidthToSpaceWeatherBox();
            double clusterMin = clusterWindow != null && WindowFit.DesignMinWidth(clusterWindow) > 0 ? WindowFit.DesignMinWidth(clusterWindow) : 391;

            int rows = NormalizeLogTableRows(Properties.Settings.Default.LogTableRows);
            double wanted = HeightForLogRows(rows);
            WindowLayoutPlan plan = PlanWindowLayout(wa, panelW, mainW, clusterW, clusterMin, WindowFit.DesignMinHeight(this), wanted);

            // THE LOG'S NARROWEST WIDTH FOLLOWS ITS HEIGHT: the pinned map is kept square
            // (EnforceMapSquareMinWidth), so a new height gives a new MinWidth. Read at the OLD height it
            // was 1031, the window came back 1045 at the next start and ran 14 px under the cluster
            // (2026-12-06). So the height goes on first, the map's minimum is worked out for it, and
            // the places are planned again with that width.
            if (Math.Abs(Height - plan.Height) > 0.5)
            {
                Height = plan.Height;
                UpdateLayout();
                EnforceMapSquareMinWidth();
                double newMainW = Math.Max(WindowFit.DesignMinWidth(this), 400);
                if (Math.Abs(newMainW - mainW) > 0.5)
                {
                    mainW = newMainW;
                    plan = PlanWindowLayout(wa, panelW, mainW, clusterW, clusterMin, WindowFit.DesignMinHeight(this), wanted);
                }
            }
            double top = plan.Top, height = plan.Height;
            double panelLeft = plan.PanelLeft, mainLeft = plan.MainLeft, clusterLeft = plan.ClusterLeft;
            clusterW = plan.ClusterWidth;
            // On a small screen the log is kept wholly on it: over the panel's edge before it is made narrower.
            mainW = Math.Min(mainW, wa.Width);
            mainLeft = Math.Min(mainLeft, wa.Right - mainW);

            var s = Properties.Settings.Default;

            Left = mainLeft; Top = top; Width = mainW; Height = height;
            s.MainWindowLeft = mainLeft; s.MainWindowTop = top; s.MainWindowWidth = mainW; s.MainWindowHeight = height;

            // The panel sizes its own height to its buttons; only its place is set.
            s.RadioPanelWindowLeft = panelLeft;
            s.RadioPanelWindowTop = top;
            if (radioPanel != null)
            {
                if (radioPanel.WindowState != WindowState.Normal) radioPanel.WindowState = WindowState.Normal;
                radioPanel.Left = panelLeft;
                radioPanel.Top = top;
            }

            s.ClusterWindowLeft = clusterLeft; s.ClusterWindowTop = top;
            s.ClusterWindowWidth = clusterW; s.ClusterWindowHeight = height;
            if (clusterWindow != null)
            {
                if (clusterWindow.WindowState != WindowState.Normal) clusterWindow.WindowState = WindowState.Normal;
                clusterWindow.Left = clusterLeft;
                clusterWindow.Top = top;
                clusterWindow.Width = clusterW;
                clusterWindow.Height = height;
            }

            try { PlaceCwDecodeAboveLog(mainLeft, top, mainW, wa); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            s.Save();
            Log.Warn($"WINDOW LAYOUT reset on screen {wa} for {rows} log rows (wanted height {wanted}): panel {panelLeft},{top} w{panelW}; "
                     + $"log {mainLeft},{top} {mainW}x{height}; cluster {clusterLeft},{top} {clusterW}x{height}.");
        }
    }
}
