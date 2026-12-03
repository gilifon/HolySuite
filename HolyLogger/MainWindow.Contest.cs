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
    // Contest mode: enter/exit via logs, exchange UI rebuild, serial, layout shift, colors, Cabrillo-adjacent UI.
    // Move-only split from MainWindow.xaml.cs; no behavior change.
    public partial class MainWindow
    {

        // Contest Mode follows the active log: a normal (day-by-day) log turns it off; a contest log
        // re-activates that contest without resetting its serial (event_type stores the contest Id).
        //
        // ANY TRACE OF A CONTEST IS CLEARED, not only the ContestMode flag. The flag, the saved
        // contest id and the live ContestService can disagree, and a regular log must never be
        // logged into as a contest, whichever of the three still remembers one.
        private void ApplyContestModeForActiveLog()
        {
            bool startup = !_contestMacroSetsSeen;   // the first log of this run: its macro set stays as he left it
            _contestMacroSetsSeen = true;
            string eventType = null;
            try { eventType = dal.GetLogEventType(dal.ActiveLogId); } catch (System.Exception swallowed) { Log.Swallow(swallowed); }

            if (string.IsNullOrWhiteSpace(eventType))
            {
                if (AnyContestRemembered()) ExitContest();
                return;
            }

            var contest = Contests.ContestService.FindById(eventType);
            if (contest != null)
            {
                Contests.ContestService.Activate(contest);
                Properties.Settings.Default.ContestMode = true;
                Properties.Settings.Default.ActiveContestId = contest.Id;
                Properties.Settings.Default.Save();
                UpdateContestIndicator();
                ApplyContestExchangeUI();
                ApplySukkotMap();
                PrepareStationForContest(contest);
                ResetRstForMode();   // an RTTY/CW-only contest reports 599 whatever the mode box says
                UpdateDup();
                ApplyContestMacroSets(contest, onlyIfNotAllowed: startup);
                ApplyContestLogTable(contest);
            }
            else if (AnyContestRemembered())
            {
                ExitContest();
            }
        }

        // -- MACRO SETS PER CONTEST (his request, 2026-12-03) - see Contests.ContestMacroSets --------------------
        //
        // A contest log opens: its start set becomes active, and the set active before is remembered so it comes
        // back when a regular log is opened again. onlyIfNotAllowed: leave the active set alone when the contest
        // may use it - at start-up (it comes back as he left it) and after its settings are changed. Every key
        // is redrawn either way, since which of them may send has changed.
        private bool _contestMacroSetsSeen;

        private void ApplyContestMacroSets(Contests.Contest c, bool onlyIfNotAllowed)
        {
            try
            {
                var book = MacroFolders.Load();
                string start = c == null ? null
                    : Contests.ContestMacroSets.StartSetFor(c.Id, book.Folders.Select(f => f.Name).ToList());
                if (start != null)
                {
                    if (Contests.ContestMacroSets.Before == null) Contests.ContestMacroSets.Before = book.Active;
                    bool keep = onlyIfNotAllowed && Contests.ContestMacroSets.IsAllowed(book.Active);
                    if (!keep && !string.Equals(start, book.Active, StringComparison.OrdinalIgnoreCase))
                    {
                        ActivateMacroFolder(start);
                        return;   // it redraws every key itself
                    }
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
            RefreshMacroKeys();
        }

        // Back to a regular log: the set that was active before the contest, if it is still there.
        private void RestoreMacroSetAfterContest()
        {
            try
            {
                string before = Contests.ContestMacroSets.Before;
                if (before != null)
                {
                    Contests.ContestMacroSets.Before = null;
                    var book = MacroFolders.Load();
                    if (book.Find(before) != null && !string.Equals(before, book.Active, StringComparison.OrdinalIgnoreCase))
                    {
                        ActivateMacroFolder(before);
                        return;
                    }
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
            RefreshMacroKeys();
        }

        private void RefreshMacroKeys()
        {
            try
            {
                UpdateMessageButtonLabels();
                if (cwKeyboard != null) { cwKeyboard.ReloadButtonTexts(); cwKeyboard.RefreshFolderName(); }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // =====================================================================================
        // STATION SET-UP FOR A CONTEST
        //
        // Everything a contest asks of the station, kept together here. Each step is switched on by
        // the contest's own entry in contests.json, so a contest that does not ask for it is left
        // alone. Today only Sukkot asks for any of them:
        //
        //   on opening the log (PrepareStationForContest), in this order:
        //     1. "no_satellite": true   -> Satellite Mode off         (EndSatelliteModeForContest)
        //     2. "channels": [...]      -> back to CAT if CAT is on   (ResumeCatForChannelContest)
        //     3. ticked in the contest's Contest Settings > Radio Setup (not in contests.json)
        //                               -> radio to VFO, simplex, no tone, no TSQL
        //                                  (ApplyContestRadioSetup; also when the radio comes on CAT later)
        //     4. "modes": [...]         -> radio to Radio Setup's frequency, if any, then logger and
        //                                  radio to a contest mode, or Radio Setup's (ApplyContestMode)
        //     5. "modes" without "CW"   -> the CW keyer closes        (CloseCwKeyerForContest)
        //     Satellite goes first, so nothing after it is read or tuned with the transverter shift.
        //     The radio leaves memory mode before FM is set, so FM lands on the VFO.
        //
        //   while logging:
        //     6. "channels": [...]      -> Channel drop-down in the send bar (AddContestChannelCell,
        //                                  built with the exchange cells); picking a channel fills
        //                                  the frequency, tries CAT, and falls back to Manual
        //                                  (TuneToContestChannelAsync)
        // =====================================================================================

        private void PrepareStationForContest(Contests.Contest c)
        {
            EndSatelliteModeForContest(c);
            ResumeCatForChannelContest(c);
            _contestRadioSetupDoneFor = null;   // a log just opened: the radio gets set again
            ApplyContestRadioSetup();
            ApplyContestMode(c);
            CloseCwKeyerForContest(c);
        }

        // 5. A contest that is not worked in CW closes the CW keyer. Leaving CW closes it only when it
        // opened by itself - one he opened by hand stays, by design - so after working CW and then
        // opening the Sukkot log the keyer sat over the FM contest saying the radio was not in CW.
        // The next time the radio comes into CW it opens again as usual.
        private void CloseCwKeyerForContest(Contests.Contest c)
        {
            if (c?.Modes == null || c.Modes.Count == 0) return;
            foreach (string mode in c.Modes)
                if (string.Equals(mode, "CW", StringComparison.OrdinalIgnoreCase)) return;
            CloseCwKeyboardByProgram();
            _cwKeyboardWasWanted = false;
        }

        // 1. A contest not worked through satellites turns Satellite Mode off. Left on, every QSO would
        // be saved as a satellite contact, and with CAT the transverter shift would be added to the
        // frequency. The same refreshes as turning it off in Options.
        private void EndSatelliteModeForContest(Contests.Contest c)
        {
            if (c == null || !c.NoSatellite || !Properties.Settings.Default.IsSatelliteMode) return;
            Properties.Settings.Default.IsSatelliteMode = false;
            try { Properties.Settings.Default.Save(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            ShowRigParams();
            UpdateSatelliteModeIcon();      // the dish by the clock goes
            ReloadRadioPanelPresets();      // and the panel gets its HF buttons back
        }

        // 2. A channel contest starts on CAT whenever CAT is switched on, so the frequency box shows the
        // radio's real frequency. Manual is saved with the settings, so without this a Manual left from
        // the last session (e.g. a channel the CAT radio could not reach) would reopen the log showing
        // a stale frequency. Manual comes back only when a picked channel is out of the radio's reach.
        private void ResumeCatForChannelContest(Contests.Contest c)
        {
            if (c?.Channels == null || c.Channels.Count == 0) return;
            if (!Properties.Settings.Default.EnableOmniRigCAT || !Properties.Settings.Default.isManualMode) return;
            ToggleManualMode();     // -> CAT; it re-reads the radio when the radio is online
        }

        // 4. THE CONTEST'S MODE (his rule, 2026-12-02; it used to be done for FM-only contests alone).
        // Opening the log puts the logger, and the radio when CAT is live, in a mode the contest is
        // worked in:
        //   - one mode (RTTY, CW, SSB, FM)  -> that mode;
        //   - several modes                 -> left alone if already in one of them, otherwise SSB if
        //                                      the contest has SSB, else CW, else its first mode;
        //   - "All" (POTA / SOTA)           -> any mode is right, nothing changes.
        // "Mixed" is a category, not a mode, so it is not counted. "Digital" is any data mode, RTTY too.
        // The radio is set as the Radio Control Panel's mode buttons set it, so RTTY over AFSK is LSB
        // with the RTTY window open, and over FSK the radio's RTTY mode. The frequency is not touched,
        // unless the contest's Radio Setup gives one (below).
        //
        // RADIO SETUP (his request, 2026-12-03) can change that, per contest, in Contest Settings:
        //   - Mode: a chosen mode, or "Leave as is"; never saved: the rule above;
        //   - Band: the radio (CAT only) goes to that band's band-plan frequency for the mode it ends up
        //     in, and the mode is then set for THAT frequency (SSB on the right sideband).
        private void ApplyContestMode(Contests.Contest c)
        {
            if (c == null) return;
            bool cat = !Properties.Settings.Default.isManualMode && IsCatLive();
            string now = CurrentWorkingMode(cat);

            // The mode wanted: null = the mode stays as it is.
            string target = null;
            string choice = Contests.ContestSettingsStore.Get(Contests.ContestSettingsCatalog.RadioMode, c.Id).Trim().ToUpperInvariant();
            if (choice == Contests.ContestSettingsCatalog.ModeLeave) target = null;
            else if (choice.Length > 0 && choice != Contests.ContestSettingsCatalog.ModeAuto)
                target = ContestModeMatches(choice, now) ? null : choice;
            else
            {
                var modes = ContestModeList(c);
                if (modes.Count > 0 && !(c.Modes ?? new List<string>()).Any(m => string.Equals((m ?? "").Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
                    && !modes.Any(m => ContestModeMatches(m, now)))
                    target = modes.Count == 1 ? modes[0]
                           : modes.Contains("SSB") ? "SSB"
                           : modes.Contains("CW") ? "CW"
                           : modes[0];
            }

            // The band: its band-plan frequency for the mode the radio will be in.
            int startKhz = cat ? ContestBandKhz(c, target ?? (choice != Contests.ContestSettingsCatalog.ModeLeave
                                                                 && choice != Contests.ContestSettingsCatalog.ModeAuto
                                                                 && choice.Length > 0 ? choice : now)) : 0;
            if (startKhz > 0)
            {
                Log.Warn("Contest " + c.Name + ": radio to " + startKhz + " kHz (Radio Setup band)");
                TuneRadioToKhz(startKhz, null);
            }
            if (target == null) return;
            if (target == "DIGITAL") target = "DIGI";
            Log.Warn("Contest " + c.Name + ": mode " + (now ?? "?") + " -> " + target + (cat ? " (radio too)" : " (logger only)"));

            SelectLoggerMode(target);
            if (!cat) return;

            // Opening or closing the RTTY window must wait until the main window is on screen
            // (see feedback: a window owned by one not yet shown can stop HolyLogger starting).
            Action setRadio = () =>
            {
                try
                {
                    TurnSplitOffIfOn();
                    // SSB: LSB below 10 MHz, USB above - for the frequency Radio Setup just sent it to,
                    // which the radio may not have reported back yet.
                    double mhz = startKhz > 0 ? startKhz / 1000.0 : Rig.GetRxFrequency() / 1000000.0;
                    if (mhz <= 0) mhz = lastRealRigKhz / 1000.0;
                    OmniRig.RigParamX rigMode;
                    string widthColumn = null;
                    if (target == "RTTY" && RttyByAfsk())
                    {
                        rigMode = (OmniRig.RigParamX)PM_SSB_L;   // AFSK: tones from the sound card on LSB
                        widthColumn = "RTTY";
                    }
                    else
                    {
                        int? m = MapClusterModeToRigMode(target, mhz);
                        if (m == null) return;
                        rigMode = (OmniRig.RigParamX)m.Value;
                    }
                    FollowPanelMode(target);   // RTTY opens the RTTY window, any other mode closes it
                    SetRigMode(rigMode);
                    SendSpectrumWidthForMode(rigMode, widthColumn);
                    UpdateRadioPanel();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            };
            if (IsLoaded && IsVisible) { setRadio(); return; }
            EventHandler whenShown = null;
            whenShown = (s, e) => { ContentRendered -= whenShown; setRadio(); };
            ContentRendered += whenShown;
        }

        // The modes the contest is worked in ("All" - POTA, SOTA - means the usual four).
        private static List<string> ContestModeList(Contests.Contest c)
        {
            var modes = (c?.Modes ?? new List<string>()).Select(m => (m ?? string.Empty).Trim().ToUpperInvariant())
                                                       .Where(m => m.Length > 0 && m != "MIXED").Distinct().ToList();
            if (modes.Contains("ALL")) modes = new List<string> { "SSB", "CW", "FM", "RTTY" };
            return modes;
        }

        // Radio Setup's Mode list: the contest's modes, SSB first when it has it, then "Leave as is".
        private static List<KeyValuePair<string, string>> ContestModeChoices(Contests.Contest c)
        {
            var modes = ContestModeList(c).OrderBy(m => m == "SSB" ? 0 : 1).ToList();
            var list = modes.Select(m => new KeyValuePair<string, string>(m, m)).ToList();
            list.Add(new KeyValuePair<string, string>(Contests.ContestSettingsCatalog.ModeLeave, "Leave as is"));
            return list;
        }

        // Radio Setup's Band list: "Leave as is", then each of the contest's bands that the band plan
        // (Options > Radio Control Panel) has a frequency for, shown with that frequency.
        private static List<KeyValuePair<string, string>> ContestBandChoices(Contests.Contest c)
        {
            var list = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>(Contests.ContestSettingsCatalog.ModeLeave, "Leave as is")
            };
            var plan = RadioPanelPresets.Load();
            foreach (string b in c?.Bands ?? new List<string>())
            {
                var p = plan.FirstOrDefault(x => string.Equals(x.Name, (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase));
                if (p != null) list.Add(new KeyValuePair<string, string>(p.Name, p.Name));
            }
            return list;
        }

        // The frequency (kHz) Radio Setup's band sends the radio to, in this mode; 0 = none. FM has no
        // frequency in the band plan, so an FM contest keeps the radio where it is (Sukkot has channels).
        private static int ContestBandKhz(Contests.Contest c, string mode)
        {
            string band = Contests.ContestSettingsStore.Get(Contests.ContestSettingsCatalog.RadioBand, c?.Id).Trim();
            if (band.Length == 0 || band == Contests.ContestSettingsCatalog.ModeLeave) return 0;
            mode = (mode ?? "").Trim().ToUpperInvariant();
            if (mode == "LSB" || mode == "USB") mode = "SSB";
            if (mode == "FM") return 0;
            if (mode == "DIGITAL" || mode == "DIGI") mode = "RTTY";
            var p = RadioPanelPresets.Load().FirstOrDefault(x => string.Equals(x.Name, band, StringComparison.OrdinalIgnoreCase));
            return p == null ? 0 : p.FrequencyFor(mode);
        }

        // The mode being worked right now: the radio's when CAT is live (RTTY when the radio is on
        // its RTTY mode, or on SSB with AFSK and the RTTY window open), otherwise the Mode box.
        private string CurrentWorkingMode(bool cat)
        {
            try
            {
                if (cat)
                {
                    if (IsRttyRigMode((int)Rig.Mode, rttyDecodeWindow != null)) return "RTTY";
                    return GetNormalizedRigMode();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return (CB_Mode?.Text ?? string.Empty).Trim().ToUpperInvariant();
        }

        private static bool ContestModeMatches(string contestMode, string now)
        {
            now = (now ?? string.Empty).Trim().ToUpperInvariant();
            if (now.Length == 0) return false;
            if (contestMode == "DIGITAL")
                return now != "SSB" && now != "CW" && now != "FM" && now != "AM";
            if (contestMode == "SSB") return now == "SSB" || now == "USB" || now == "LSB";
            return contestMode == now;
        }

        // -- THE LOG TABLE PER CONTEST (his design, 2026-12-03) - see Contests.ContestLogTable -------------------
        //
        // A contest with its own table: only its columns show, in its order. The regular layout is saved first
        // and is not touched while the contest's is on - a drag in the table then changes the CONTEST's order
        // (SaveLogColumnLayout). A regular log, or a contest without a choice, gets the regular layout back.
        private bool _contestLogTableOn;

        private void ApplyContestLogTable(Contests.Contest c)
        {
            var chosen = c == null ? null : Contests.ContestLogTable.Chosen(c.Id);
            var shown = chosen == null || QSODataGrid == null ? new List<DataGridColumn>()
                : chosen.Select(k => QSODataGrid.Columns.FirstOrDefault(col => GridColumnLayout.BaseHeader(col) == k))
                        .Where(col => col != null && !IsIdColumn(col)).Distinct().ToList();
            if (shown.Count == 0) { RestoreLogTable(); return; }
            try
            {
                if (!_contestLogTableOn) SaveLogColumnLayout();   // the regular layout, to come back to
                _contestLogTableOn = true;
                _applyingLogColumnLayout = true;
                var order = shown.Concat(QSODataGrid.Columns.Except(shown).OrderBy(col => col.DisplayIndex)).ToList();
                for (int i = 0; i < order.Count; i++) order[i].DisplayIndex = i;
                foreach (var col in QSODataGrid.Columns)
                    if (!IsIdColumn(col)) col.Visibility = shown.Contains(col) ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { Log.Swallow(ex); }
            finally { _applyingLogColumnLayout = false; }
        }

        private void RestoreLogTable()
        {
            if (!_contestLogTableOn || QSODataGrid == null) return;
            _contestLogTableOn = false;
            try
            {
                foreach (var col in QSODataGrid.Columns)
                    if (!IsIdColumn(col)) col.Visibility = Visibility.Visible;
            }
            catch (Exception ex) { Log.Swallow(ex); }
            ApplyLogColumnLayout();
        }

        private static bool IsIdColumn(DataGridColumn col) => GridColumnLayout.BaseHeader(col) == "Id";

        // While a contest's own table is on, a column dragged in the log table moves it in the contest's order.
        private void SaveContestLogTableOrder()
        {
            var c = Contests.ContestService.Active;
            if (c == null || QSODataGrid == null) return;
            var keys = QSODataGrid.Columns.Where(col => col.Visibility == Visibility.Visible && !IsIdColumn(col))
                                          .OrderBy(col => col.DisplayIndex)
                                          .Select(col => GridColumnLayout.BaseHeader(col)).ToList();
            if (keys.Count > 0)
                Contests.ContestSettingsStore.Save(c.Id, new Dictionary<string, string> { { Contests.ContestLogTable.Key, Contests.ContestLogTable.ToValue(keys) } });
        }

        // Contest Settings > Log Table > Customize: the two tables. What he picks is saved with the rest on Save.
        private void OpenContestLogTable(Window owner, Contests.Contest c)
        {
            var settings = owner as ContestSettingsWindow;
            string pending = settings?.Pending(Contests.ContestLogTable.Key);
            var chosen = pending != null ? Contests.ContestLogTable.Parse(pending) : Contests.ContestLogTable.Chosen(c.Id);
            var rows = QSODataGrid == null ? new List<object>()
                : QSODataGrid.Items.Cast<object>().Where(i => i != System.Windows.Data.CollectionView.NewItemPlaceholder).Take(40).ToList();
            var win = new ContestLogTableWindow(c, QSODataGrid, rows, chosen) { Owner = owner ?? this };
            if (win.ShowDialog() == true && win.Result != null && settings != null)
                settings.SetPending(Contests.ContestLogTable.Key, Contests.ContestLogTable.ToValue(win.Result));
        }

        // 3. A contest whose Radio Setup has "Radio commands" ticked sends the radio on CAT the commands
        // ticked for it in Radio Commands (the Choose… button beside that tick): VFO, simplex, no tone... and the operator's own. OmniRig has no
        // way to say any of that for every radio, so these are the radio's own CAT commands, one set per
        // radio model. Any other contest leaves the radio alone.
        //
        // SENT ONCE, when both are true: the log is open AND a radio is on CAT. Whichever comes second
        // sends it - opening the log with the radio already on, or switching the radio on (or picking
        // RIG1/RIG2) after the log is open. After that it is not sent again for the same radio, so the
        // operator can still change the radio by hand during the contest. Opening the log again, or a
        // different radio coming on CAT, sends it again.
        private string _contestRadioSetupDoneFor;

        private void ApplyContestRadioSetup()
        {
            var c = Contests.ContestService.Active;
            if (c == null || !IsCatLive()) return;
            if (!ContestRadioSetupOn(c)) return;
            var setup = Contests.ContestRadioCommands.Load();

            string rigType = NormalizeRigType(Rig.RigType);
            string key = (Properties.Settings.Default.SelectedOmniRig2 ? "RIG2|" : "RIG1|") + rigType;
            if (key == _contestRadioSetupDoneFor) return;
            _contestRadioSetupDoneFor = key;

            // Only the commands ticked for this contest (Radio Commands, opened from its Contest Settings).
            // The six FM ones go now, before the band and mode are set (the radio leaves memory mode
            // first). His own go a moment later, after the band move: a radio keeps things like the
            // preamp per band, so one sent before the move would be lost on the new band.
            var set = Contests.ContestRadioCommands.FindFor(setup, rigType);
            var picked = Contests.ContestRadioCommands.PickedFor(c, rigType);
            Func<string, bool> isOwn = k => k.StartsWith(Contests.RadioCommandSet.OwnPrefix, StringComparison.OrdinalIgnoreCase);
            List<string> first = set?.CommandsToSend(k => !isOwn(k) && picked(k)) ?? new List<string>();
            List<string> later = set?.CommandsToSend(k => isOwn(k) && picked(k)) ?? new List<string>();

            string radio = string.IsNullOrEmpty(rigType) ? "radio on CAT" : rigType;
            string problem = null;
            if (first.Count == 0 && later.Count == 0)
                problem = "No special radio commands are ticked for the " + radio + " in the " + c.Name + ".\n\n"
                        + "Tick them in the Log Manager: right-click the log, Edit Contest Settings, then Choose… beside Special radio commands.";
            else if (first.Count > 0 && !SendRadioSetupCommands(rigType, first))
                problem = "HolyLogger could not send the " + c.Name + " commands to the " + radio + ".";
            ShowRadioSetupProblem(problem);

            if (later.Count > 0)
                System.Threading.Tasks.Task.Delay(1500).ContinueWith(t => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!IsCatLive() || !string.Equals(NormalizeRigType(Rig.RigType), rigType, StringComparison.OrdinalIgnoreCase)) return;
                    if (!SendRadioSetupCommands(rigType, later))
                        ShowRadioSetupProblem("HolyLogger could not send your own " + c.Name + " commands to the " + radio + ".");
                })));
        }

        // Shown after the log has finished opening, not in the middle of it.
        private void ShowRadioSetupProblem(string problem)
        {
            if (problem == null) return;
            Dispatcher.BeginInvoke(new Action(() =>
                HolyMessageBox.Show(problem, "Special Radio Commands", HolyMsgType.Info, this)),
                DispatcherPriority.Background);
        }

        // Whether opening this contest's log sends radio commands at all: the tick beside the Radio
        // Commands button (his call, 2026-12-03) once saved; before that, the old rule - on for the one
        // contest the Options window had picked (Sukkot by default).
        private static bool ContestRadioSetupOn(Contests.Contest c)
        {
            if (c == null) return false;
            if (Contests.ContestSettingsStore.TryGetSaved(c.Id, Contests.ContestSettingsCatalog.RadioSetup, out string v)
                && !string.IsNullOrWhiteSpace(v))
                return string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
            return string.Equals(c.Id, Contests.ContestRadioCommands.Load().ContestId, StringComparison.OrdinalIgnoreCase);
        }

        // Rig events arrive while other work is going on; the check runs once that has settled.
        private void QueueContestRadioSetup()
            => Dispatcher.BeginInvoke(new Action(ApplyContestRadioSetup), DispatcherPriority.Background);

        private bool SendRadioSetupCommands(string rigType, List<string> commands)
        {
            bool allSent = true;
            foreach (string command in commands)
            {
                bool sent = TrySendOmniRigCustomCommand(command);
                allSent &= sent;
                Log.Warn("Contest radio setup -> " + rigType + ": " + command + (sent ? "" : "  (NOT SENT)"));
            }
            return allSent;
        }

        // The "Send now" button in Radio Commands: sends the shown radio's TICKED commands, to try them
        // out. Only to that radio - its commands mean nothing to another model.
        private string SendContestRadioSetupNow(Contests.RadioCommandSet set, List<string> commands)
        {
            if (!IsCatLive()) return "No radio is on CAT now.";
            string rigType = NormalizeRigType(Rig.RigType);
            if (!string.Equals(rigType, (set.Radio ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                return "The radio on CAT now is the " + rigType + ", not the " + (set.Radio ?? "").Trim() + ".";
            if (commands == null || commands.Count == 0) return "No command is ticked.";
            return SendRadioSetupCommands(rigType, commands)
                ? "Sent to the " + rigType + "."
                : "Could not send the commands to the " + rigType + ".";
        }

        // Opened from Contest Settings > Radio Setup > Radio Commands (was Options > General until
        // 2026-12-03), for that contest: its ticks say which commands the contest sends.
        internal void OpenContestRadioSetup(Window owner, Contests.Contest contest)
        {
            // The radio on CAT now, so the window opens on it and Send now can be pressed at once.
            string onCat = IsCatLive() ? NormalizeRigType(Rig.RigType) : null;
            new ContestRadioSetupWindow(owner ?? this, contest, new[] { Rig1, Rig2 }, SendContestRadioSetupNow, onCat).ShowDialog();
        }

        // 5. Contest channels. Most radios on the Sukkot channels (2m / 70cm FM) have no CAT, so the
        // frequency cannot come from the radio. The Channel drop-down fills it in instead: pick S16
        // and the frequency becomes 145.400 (and the band follows). It also follows the frequency
        // back, so it always names the channel you are on, or nothing when you are off every channel.

        private ComboBox _contestChannelBox;
        private bool _syncingContestChannel;

        private void AddContestChannelCell(List<Contests.ContestChannel> channels)
        {
            const double comboWidth = 175;   // "U-S414  439.000 MHz" measures 153 at 16px, + 15 for chevron and border

            // Set apart from the exchange cells (the channel is not part of what you send), and its right
            // edge lined up with the Date box's right edge below it. The gap is whatever is left between
            // the cells already in the bar and that edge - measured, since a label can be wider than
            // its box.
            double used = 0;
            foreach (UIElement cell in ContestTxPanel.Children)
            {
                cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                used += cell.DesiredSize.Width;     // includes the cell's own right margin
            }
            double dateRight = TP_Date.Margin.Left + TP_Date.Width;
            double gap = Math.Max(10, dateRight - ContestTxPanel.Margin.Left - used - comboWidth);

            var col = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(gap, 0, 10, 0) };
            _contestChannelLeft = ContestTxPanel.Margin.Left + used + gap;
            col.Children.Add(ContestCellLabel("Channel"));
            var combo = new ComboBox
            {
                Width = comboWidth,
                Height = 26,
                Margin = new Thickness(0, 1, 0, 0),
                FontSize = 16,
                IsTabStop = false,
                // The whole list opens at once, no scrollbar - a channel hidden below the fold gets missed.
                MaxDropDownHeight = double.PositiveInfinity,
                VerticalContentAlignment = VerticalAlignment.Center,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xAB, 0xAD, 0xB3)),
                ToolTip = "Pick the channel - the frequency is filled in for you"
            };
            combo.SetResourceReference(Control.BackgroundProperty, "ControlBg");
            combo.SetResourceReference(Control.ForegroundProperty, "TextBrush");
            if (TryFindResource("FlatComboTemplate") is ControlTemplate flat) combo.Template = flat;
            foreach (var ch in channels)
                combo.Items.Add(new ComboBoxItem
                {
                    Content = ch.Name + "  " + ch.Mhz.ToString("0.000", CultureInfo.InvariantCulture) + " MHz",
                    Tag = ch,
                    // VHF (2m) light blue, UHF (70cm) light red. Black text so it reads in the dark scheme too.
                    Background = new SolidColorBrush(ch.Mhz < 300 ? Color.FromRgb(0xCF, 0xE5, 0xFF) : Color.FromRgb(0xFF, 0xD3, 0xD3)),
                    Foreground = Brushes.Black
                });
            _contestChannelBox = combo;
            // A red "Select" sits over the box while no channel is picked, so nobody misses that it is a
            // drop-down. Not hit-testable: a click on it goes straight through to the combo.
            _contestChannelHint = new TextBlock
            {
                Text = "Press to select",
                Foreground = Brushes.Red,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(6, 1, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Left,
                IsHitTestVisible = false
            };
            SyncContestChannelPick();
            combo.SelectionChanged += ContestChannel_SelectionChanged;
            var comboHost = new Grid();
            comboHost.Children.Add(combo);
            comboHost.Children.Add(_contestChannelHint);
            col.Children.Add(comboHost);
            ContestTxPanel.Children.Add(col);
        }

        private async void ContestChannel_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateContestChannelHint();
            if (_syncingContestChannel) return;
            var ch = (_contestChannelBox?.SelectedItem as ComboBoxItem)?.Tag as Contests.ContestChannel;
            if (ch == null) return;
            await TuneToContestChannelAsync(ch.Mhz);
        }

        // Shows the channel the frequency box is on (or none). Called whenever the frequency changes.
        private void SyncContestChannelPick()
        {
            if (_contestChannelBox == null) return;
            double.TryParse((TB_Frequency.Text ?? string.Empty).Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double mhz);
            // WITHIN 100 Hz. It used to allow 500 Hz either side, so a radio tuned by hand to 145.249530
            // still showed "S10 145.250" (4Z1ZV, 8.9.14). 100 Hz off or more, the box is empty.
            long hz = (long)Math.Round(mhz * 1000000.0);
            object match = _contestChannelBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => i.Tag is Contests.ContestChannel ch && Math.Abs((long)Math.Round(ch.Mhz * 1000000.0) - hz) < 100);
            if (_contestChannelBox.SelectedItem == match) { UpdateContestChannelHint(); return; }
            _syncingContestChannel = true;
            try { _contestChannelBox.SelectedItem = match; }
            finally { _syncingContestChannel = false; }
            UpdateContestChannelHint();
        }

        private TextBlock _contestChannelHint;

        private void UpdateContestChannelHint()
        {
            if (_contestChannelHint == null || _contestChannelBox == null) return;
            _contestChannelHint.Visibility = _contestChannelBox.SelectedItem == null ? Visibility.Visible : Visibility.Collapsed;
        }

        // The frequency box gets the channel first, so the QSO is logged on the channel whatever the
        // radio does. With CAT live the radio is then asked to go there too. If it does not get there -
        // the CAT radio has no 2m/70cm, or it is simply not the radio the contest is being worked on
        // (IC-7610 on CAT, contest on an IC-5100 with no CAT) - the program switches to Manual, so the
        // CAT radio's own frequency can no longer overwrite the channel.
        private async Task TuneToContestChannelAsync(double freqMhz)
        {
            string freqText = freqMhz.ToString("0.0###", CultureInfo.InvariantCulture);
            TB_Frequency.Text = freqText;
            SelectLoggerMode("FM");

            if (Properties.Settings.Default.isManualMode || !IsCatLive()) return;

            int freqHz = (int)Math.Round(freqMhz * 1000000.0, MidpointRounding.AwayFromZero);
            await TryTuneRigFrequencyAsync(freqHz, (OmniRig.RigParamX)PM_FM);
            if (await TryGetRigReadbackAsync(freqHz)) return;

            if (!Properties.Settings.Default.isManualMode) ToggleManualMode();
            // While we waited, the CAT poll may have put the radio's own frequency back in the box.
            TB_Frequency.Text = freqText;
            SelectLoggerMode("FM");
        }

        // =====================================================================================

        private static bool AnyContestRemembered()
        {
            return Properties.Settings.Default.ContestMode
                   || !string.IsNullOrWhiteSpace(Properties.Settings.Default.ActiveContestId)
                   || Contests.ContestService.Active != null;
        }

        // Contest Mode follows the active log, and the ONLY place to enter or leave it is
        // File > Log Manager (open/create a contest log to enter; open/create a regular log to
        // leave). The status-bar trophy is a passive indicator (see UpdateContestIndicator);
        // there is no Tools-menu item and no standalone "exit contest" action.

        // Lets the operator pick a contest and name a brand-new log for it. Used by the "Create New
        // Contest Log" button in ViewLogsWindow. Returns the new log's id, or 0 if he cancelled.
        // The log is made but NOT opened (his request, 2026-12-02): he goes back to the Log Manager
        // and sees it in the list, as with a new regular log.
        public long CreateNewContestLog(Window owner)
        {
            var picker = new ContestPickerWindow(Contests.ContestService.Active) { Owner = owner };
            if (picker.ShowDialog() != true || picker.SelectedContest == null) return 0;

            // A log for this contest already there? Say so, and let him stop (his request, 2026-12-03):
            // a second log is allowed (next year's, another callsign) but often a mistake.
            if (!AnotherContestLogWanted(picker.SelectedContest, owner)) return 0;

            // Offer to check the contest's rules page first (Skip goes straight on). Never blocks.
            if (Contests.RulesCheck.HasRulesPage(picker.SelectedContest.RulesUrl))
            {
                try { new ContestRulesCheckWindow(picker.SelectedContest) { Owner = owner }.ShowDialog(); }
                catch (Exception ex) { Log.Swallow(ex); }
            }
            return MakeContestLog(picker.SelectedContest, owner);
        }

        // True when there is no log for this contest yet, or there is and he still wants a new one.
        // A log's Event Type holds the contest's id (older logs may hold its name): both are matched.
        private bool AnotherContestLogWanted(Contests.Contest c, Window owner)
        {
            List<LogInfo> same;
            try
            {
                same = dal.GetLogs()
                    .Where(l => string.Equals(l.EventType, c.Id, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(l.EventType, c.Name, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(l => l.Id)
                    .ToList();
            }
            catch (Exception ex) { Log.Swallow(ex); return true; }
            if (same.Count == 0) return true;

            var sb = new System.Text.StringBuilder();
            sb.Append(same.Count == 1 ? "You already have a log for this contest:" : "You already have " + same.Count + " logs for this contest:");
            foreach (var l in same.Take(5))
                sb.Append("\n   " + l.Name + "  (" + l.QsoCount.ToString("N0") + (l.QsoCount == 1 ? " QSO)" : " QSOs)"));
            if (same.Count > 5) sb.Append("\n   and " + (same.Count - 5) + " more");
            sb.Append("\n\nMake another one?");

            return HolyMessageBox.ShowConfirm(sb.ToString(), "Contest Log Exists", HolyMsgType.Warning, owner ?? this,
                yesText: "Make Another Log", noText: "Cancel", heading: c.Name, fitLongestLine: true);
        }

        /// <summary>
        /// Log Manager > Edit Contest Info: the same contest information window the contest log was
        /// made with, open again for that log's contest - stored under the same key the Cabrillo
        /// export reads, so what is changed here is what the next export starts from.
        /// </summary>
        internal void EditContestInfo(long logId, Window owner)
        {
            try
            {
                string eventType = dal.GetLogEventType(logId);
                if (string.IsNullOrWhiteSpace(eventType)) return;
                Contests.Contest contest = Contests.ContestService.FindById(eventType);
                string storeKey = !string.IsNullOrWhiteSpace(contest?.Id) ? contest.Id : eventType;

                var values = Contests.ContestHeaderStore.Load(storeKey);
                var info = new ContestInfoWindow(contest, values, exportMode: false) { Owner = owner ?? this };
                info.ShowDialog();
                // Closed with the X: nothing to save. Save or Skip: what is in the boxes is kept.
                if (info.Values != null) Contests.ContestHeaderStore.Save(storeKey, info.Values);

                // Then the contest's own settings, as when the log was made. Changed for the log that is
                // open now: its windows follow at once (the uploads read the settings as they go).
                if (ShowContestSettings(contest, owner, logId, newLog: false) && dal != null && dal.ActiveLogId == logId)
                {
                    ApplyContestWindows(contest);
                    ApplyContestMacroSets(contest, onlyIfNotAllowed: true);
                    ApplyContestLogTable(contest);
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // Makes a brand-new log for the contest: the user must give it a (unique) name. The log's Event
        // Type is the contest, so contest mode and Cabrillo export follow the log once it is opened.
        // The log is NOT opened here: the log that is open stays open, and the new one starts clean
        // (serial 001) the first time it is opened (SwitchActiveLog). Returns its id, or 0 if cancelled.
        private long MakeContestLog(Contests.Contest c, Window owner)
        {
            owner = owner ?? this;
            string suggested = UniqueLogName(c.Name + " " + DateTime.UtcNow.ToString("yyyy-MM-dd"));
            var dlg = new NewLogWindow(dal,
                "Name the log for the contest \"" + c.Name + "\":", suggested, 0,
                showCopyOptions: true, defaultCallsign: CurrentStationCallsign,
                showCopyTarget: false) { Owner = owner };   // "Copy new QSOs into" is asked in Contest Settings
            if (dlg.ShowDialog() != true) return 0;   // cancelled -> no log

            long id = dal.CreateLog(dlg.LogName, c.Id, dlg.LogCallsign, dlg.CopyTargetLogId);

            // Offer to fill this contest's Cabrillo header fields now (skippable). Whatever is entered
            // is kept; anything still missing is enforced later at Cabrillo export.
            try
            {
                var values = Contests.ContestHeaderStore.Load(c.Id);
                var info = new ContestInfoWindow(c, values, exportMode: false) { Owner = owner };
                info.ShowDialog();
                if (info.Values != null) Contests.ContestHeaderStore.Save(c.Id, info.Values);
            }
            catch (Exception ex) { Log.Swallow(ex); }

            // Then the contest's own settings, filled from the last log made for this same contest.
            // Its windows open and close when the log is opened from the Log Manager, not now.
            ShowContestSettings(c, owner, id, newLog: true);

            return id;
        }

        // -- WINDOWS PER CONTEST (his request, 2026-12-01) ----------------------------------------------------
        // A contest's settings say which windows are open while its log is: the ticked ones open, the
        // others close. Applied when a contest log is made or opened from the Log Manager - not at start-up,
        // where the windows come back as he left them. Opening is what the View menu does; closing is what
        // the window's own X does (the RTTY decoder excepted: closed by the program, so the radio's mode is
        // not changed).

        bool IsContestWindowOpen(string key)
        {
            try
            {
                var open = Application.Current.Windows.Cast<Window>().ToList();
                switch (key)
                {
                    case Contests.ContestSettingsCatalog.WinCluster:     return clusterWindow != null && open.Contains(clusterWindow);
                    case Contests.ContestSettingsCatalog.WinRadioPanel:  return radioPanel != null;
                    case Contests.ContestSettingsCatalog.WinCwKeyer:     return cwKeyboard != null;
                    case Contests.ContestSettingsCatalog.WinCwDecoder:   return cwDecodeWindow != null;
                    case Contests.ContestSettingsCatalog.WinRttyDecoder: return rttyDecodeWindow != null;
                    case Contests.ContestSettingsCatalog.WinMap:         return _mapWindow != null && _mapWindow.IsVisible;
                    case Contests.ContestSettingsCatalog.WinMatrix:      return matrix != null && open.Contains(matrix);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return false;
        }

        void SetContestWindowOpen(string key, bool wanted)
        {
            if (IsContestWindowOpen(key) == wanted) return;
            try
            {
                switch (key)
                {
                    case Contests.ContestSettingsCatalog.WinCluster:
                        if (wanted) ClusterMenuItem_Click(null, null); else clusterWindow?.Close();
                        break;
                    case Contests.ContestSettingsCatalog.WinRadioPanel:
                        if (wanted) RadioControlPanelMenuItem_Click(null, null); else radioPanel?.Close();
                        break;
                    case Contests.ContestSettingsCatalog.WinCwKeyer:
                        if (wanted) OpenCwKeyboard(); else CloseCwKeyboard();
                        break;
                    case Contests.ContestSettingsCatalog.WinCwDecoder:
                        if (wanted) OpenCwDecodeWindow(); else cwDecodeWindow?.Close();
                        break;
                    case Contests.ContestSettingsCatalog.WinRttyDecoder:
                        if (wanted) OpenRttyDecodeWindow(); else CloseRttyByProgram();
                        break;
                    case Contests.ContestSettingsCatalog.WinMap:
                        if (wanted) ShowMapWindow();
                        else { _mapWindow?.HideMap(); MapMenuItem.IsChecked = false; }
                        break;
                    case Contests.ContestSettingsCatalog.WinMatrix:
                        if (wanted) MatrixMenuItem_Click(null, null); else matrix?.Close();
                        break;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        /// <summary>
        /// Opens and closes the windows as this contest's settings say. Nothing happens for a contest
        /// whose settings were never saved - there is no answer yet to follow.
        /// </summary>
        internal void ApplyContestWindows(Contests.Contest c)
        {
            try
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Id) || !Contests.ContestSettingsStore.HasSaved(c.Id)) return;
                var values = Contests.ContestSettingsStore.Load(c.Id);
                foreach (var key in Contests.ContestSettingsCatalog.WindowKeys)
                {
                    if (!values.TryGetValue(key, out string v)) continue;
                    SetContestWindowOpen(key, string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));
                }
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        /// <summary>
        /// The per-contest settings window (ContestSettingsCatalog), saved under the contest's id so
        /// the next log for the same contest starts from them. Not shown when the contest has none.
        /// Returns true when the operator pressed Save.
        /// </summary>
        // logId: the log the settings are for - its copy-target is set from them on Save. newLog: a log just
        // made, which starts from the contest's remembered copy-target; an existing one shows its own.
        internal bool ShowContestSettings(Contests.Contest c, Window owner, long logId = 0, bool newLog = false)
        {
            try
            {
                if (c == null || string.IsNullOrWhiteSpace(c.Id)) return false;
                var fields = Contests.ContestSettingsCatalog.For(c);
                if (fields.Count == 0) return false;

                bool savedBefore = Contests.ContestSettingsStore.HasSaved(c.Id);
                var current = Contests.ContestSettingsStore.Load(c.Id);
                // THE FIRST TIME: the main window (always open), the Radio Control Panel, the Cluster and the Map -
                // his standard set for a contest (2026-12-03). It used to start as the windows happened to be open.
                if (!savedBefore)
                    foreach (var key in Contests.ContestSettingsCatalog.WindowKeys)
                        current[key] = key == Contests.ContestSettingsCatalog.WinRadioPanel
                                       || key == Contests.ContestSettingsCatalog.WinCluster
                                       || key == Contests.ContestSettingsCatalog.WinMap ? "true" : "false";
                // Logging Service never saved for this contest: start from what Options has now.
                foreach (var key in Contests.ContestUploads.Keys)
                    if (!Contests.ContestSettingsStore.TryGetSaved(c.Id, key, out _))
                        current[key] = Contests.ContestUploads.OptionsValue(key);

                // COPY QSO: the regular logs it may copy into (a contest log's QSOs never go into another
                // contest log - the Log Manager's Copy QSO list follows the same rule), and where it stands.
                string copyKey = Contests.ContestSettingsCatalog.CopyTarget;
                var copyItems = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("0", "(don't copy)") };
                foreach (var l in dal.GetLogs())
                    if (l.Id != logId && string.IsNullOrEmpty(l.EventType))
                        copyItems.Add(new KeyValuePair<string, string>(l.Id.ToString(), l.Name));
                string copyNow = "0";
                if (newLog) { if (Contests.ContestSettingsStore.TryGetSaved(c.Id, copyKey, out string saved)) copyNow = saved; }
                else if (logId > 0) { long? t = dal.GetCopyTargetLogId(logId); copyNow = t.HasValue ? t.Value.ToString() : "0"; }
                if (!copyItems.Any(k => k.Key == copyNow)) copyNow = "0";   // that log was deleted since
                current[copyKey] = copyNow;
                var choiceItems = new Dictionary<string, IList<KeyValuePair<string, string>>>
                {
                    { copyKey, copyItems },
                    { Contests.ContestSettingsCatalog.RadioMode, ContestModeChoices(c) },
                    { Contests.ContestSettingsCatalog.RadioBand, ContestBandChoices(c) }
                };
                // Never saved: a one-band contest starts on its band, a contest with SSB on SSB (his rule).
                var bandChoices = choiceItems[Contests.ContestSettingsCatalog.RadioBand];
                if (!Contests.ContestSettingsStore.TryGetSaved(c.Id, Contests.ContestSettingsCatalog.RadioBand, out _))
                    current[Contests.ContestSettingsCatalog.RadioBand] = bandChoices.Count == 2
                        ? bandChoices[1].Key : Contests.ContestSettingsCatalog.ModeLeave;
                if (!Contests.ContestSettingsStore.TryGetSaved(c.Id, Contests.ContestSettingsCatalog.RadioMode, out string savedMode)
                    || savedMode == Contests.ContestSettingsCatalog.ModeAuto)
                    current[Contests.ContestSettingsCatalog.RadioMode] = ContestModeChoices(c)[0].Key;

                // RADIO SETUP: the on/off tick as it works now, then the radios' commands, and this
                // contest's ticks, one press away.
                current[Contests.ContestSettingsCatalog.RadioSetup] = ContestRadioSetupOn(c) ? "true" : "false";
                var actions = new Dictionary<string, Action<Window>>
                {
                    { Contests.ContestSettingsCatalog.RadioCommands, w => OpenContestRadioSetup(w, c) },
                    { Contests.ContestLogTable.Key, w => OpenContestLogTable(w, c) }
                };
                // MACROS (his request, 2026-12-03): a scrolling list with a tick per CW macro set there is now,
                // then the one the log starts with. Never chosen for this contest: all ticked, starting with the
                // active set.
                var macroBook = MacroFolders.Load();
                var setNames = macroBook.Folders.Select(f => f.Name).ToList();
                var ticked = Contests.ContestMacroSets.Chosen(c.Id);
                fields.Add(new Contests.ContestSettingField(Contests.ContestMacroSets.SetsKey, "Macro sets",
                    Contests.ContestSettingInput.CheckList, "", choices: setNames,
                    hint: "Only the ticked macro sets can be used in this contest.",
                    group: Contests.ContestMacroSets.Group, column: 1));
                current[Contests.ContestMacroSets.SetsKey] = JsonConvert.SerializeObject(ticked ?? setNames);
                var startItems = setNames.Select(n => new KeyValuePair<string, string>(n, n)).ToList();
                fields.Add(new Contests.ContestSettingField(Contests.ContestMacroSets.StartKey, "Start with",
                    Contests.ContestSettingInput.Choice, macroBook.Active,
                    group: Contests.ContestMacroSets.Group, column: 1));
                choiceItems[Contests.ContestMacroSets.StartKey] = startItems;
                current[Contests.ContestMacroSets.StartKey] =
                    Contests.ContestMacroSets.StartSetFor(c.Id, macroBook.Folders.Select(f => f.Name).ToList()) ?? macroBook.Active;

                // LOG TABLE (his design, 2026-12-03): which columns this contest's log shows, and where. In the right
                // column under Macros (his placing, 2026-12-03), so the left column is not made longer.
                fields.Add(new Contests.ContestSettingField(Contests.ContestLogTable.Key, "Customize Log Table",
                    Contests.ContestSettingInput.Button, "Customize", group: Contests.ContestLogTable.Group, column: 1));

                var win = new ContestSettingsWindow(c, fields, current, savedBefore, choiceItems, actions) { Owner = owner ?? this };
                win.ShowDialog();
                if (win.Values == null) return false;   // Skip: nothing changes
                Contests.ContestSettingsStore.Save(c.Id, win.Values);

                if (logId > 0 && win.Values.TryGetValue(copyKey, out string chosen))
                {
                    long tid;
                    long.TryParse(chosen, out tid);
                    dal.SetCopyTarget(logId, tid > 0 ? (long?)tid : null);
                    RefreshCopyIndicator();   // the red "copying is live" dot, if it is the open log
                }
                return true;
            }
            catch (Exception ex) { Log.Swallow(ex); return false; }
        }

        private void ExitContest()
        {
            Contests.ContestService.Deactivate();
            Properties.Settings.Default.ContestMode = false;
            Properties.Settings.Default.ActiveContestId = "";
            Properties.Settings.Default.Save();
            UpdateContestIndicator();
            ApplyContestExchangeUI();
            ApplySukkotMap();
            UpdateDup();
            BackToSsbAfterContest();
            ResetRstForMode();   // the contest's 599 rule no longer applies
            RestoreMacroSetAfterContest();
            RestoreLogTable();
        }

        // BACK TO SSB. A contest log can put the radio in FM (Sukkot, ApplyContestMode), and nothing
        // took it out again: back in his main log the radio - and the Mode box - still said FM (his
        // report, 2026-09-30). A regular log now always starts in SSB, the mode used most, at whatever
        // frequency the radio is on: LSB below 10 MHz, USB from there up, as the rest of the program
        // picks the sideband.
        private void BackToSsbAfterContest()
        {
            SelectLoggerMode("SSB");
            if (Properties.Settings.Default.isManualMode || !IsCatLive()) return;
            try
            {
                double mhz = lastRealRigKhz / 1000.0;
                Rig.Mode = (OmniRig.RigParamX)(mhz > 0 && mhz < 10.0 ? PM_SSB_L : PM_SSB_U);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The contest received-exchange boxes currently shown in the Exchange row.
        private readonly List<TextBox> _contestRxBoxes = new List<TextBox>();

        // Status-bar contest indicator: PASSIVE, display-only. Shown (gold trophy on a blue tile +
        // contest name) only while a contest log is active; completely hidden otherwise -- so its
        // mere presence answers "am I in a contest, and which one?". Entering/leaving contest mode
        // happens in exactly one place: File > Log Manager.
        private void UpdateContestIndicator()
        {
            bool on = Properties.Settings.Default.ContestMode && Contests.ContestService.Active != null;

            if (ContestIndicatorPanel != null)
                ContestIndicatorPanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            if (!on) return;

            if (ContestIndicatorPath != null)
                ContestIndicatorPath.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xC1, 0x07));   // gold
            if (ContestIndicator != null)
            {
                ContestIndicator.Background = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)); // blue tile
                ContestIndicator.ToolTip = "In contest — duplicates are flagged.\nTo leave, open a regular log in File > Log Manager.";
            }
            if (L_ContestName != null)
                L_ContestName.Text = Contests.ContestService.Active.Name + " — Active";
        }

        // THE SUKKOT LOG OPENS THE 4X MAP, or the operator may never learn it exists. Entering Sukkot
        // (from the Log Manager, or starting with a Sukkot log) opens the map window and shows 4X;
        // leaving it for another log puts back the map he had before. That map is kept in the
        // settings (MapBeforeSukkot, -1 = none), so it comes back even after a restart in between.
        // Inside Sukkot he may still change maps with the corner button.
        private void ApplySukkotMap()
        {
            bool sukkot = Properties.Settings.Default.ContestMode && Contests.ContestService.Active != null
                          && string.Equals(Contests.ContestService.Active.Id, "SUKKOT", StringComparison.OrdinalIgnoreCase);
            int before = Properties.Settings.Default.MapBeforeSukkot;
            var map = _mapWindow != null ? _mapWindow.Map : null;
            int now = map != null ? map.Projection
                    : Properties.Settings.Default.MapUse4X ? 2 : Properties.Settings.Default.MapUsePolar ? 1 : 0;

            if (sukkot)
            {
                // Every time the Sukkot log is opened it starts on 4X; the map from before Sukkot is
                // remembered only the first time, so a map chosen inside Sukkot never replaces it.
                if (before < 0)
                {
                    Properties.Settings.Default.MapBeforeSukkot = now;
                    Properties.Settings.Default.Save();
                }
                SetMapProjection(2);
                // After the window is up (at startup this runs before the main window is shown).
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { ShowMapWindow(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            else if (!sukkot && before >= 0)
            {
                Properties.Settings.Default.MapBeforeSukkot = -1;
                Properties.Settings.Default.Save();
                SetMapProjection(before);
            }
        }

        private void SetMapProjection(int projection)
        {
            if (_mapWindow != null) { _mapWindow.Map.SetProjection(projection); return; }
            Properties.Settings.Default.MapUsePolar = projection == 1;
            Properties.Settings.Default.MapUse4X = projection == 2;
            Properties.Settings.Default.Save();
        }

        // The contest labels sit ON the user-editable frames WHILE contesting; outside a contest
        // the received-exchange label sits on the plain (themed) form instead. So its color must
        // follow where it actually is: contrast against the frame in contest, the theme text color
        // otherwise. The send label only ever shows in contest, always on its frame.
        // Called at startup and on every theme/scheme/color change (OnThemeChanged).
        // ── THE SCORE FRAME ────────────────────────────────────────────────────────────────────────
        //
        // For a contest whose contests.json entry names a "score" kind (Sukkot: DISTANCE_SUM). The send
        // band is shrunk to end just after its last cell, and the Score frame fills the space from there
        // to the left edge of the Spot button, at the band's height, in a fixed light orange. A contest with no score keeps the full-width band.
        //
        // The total is read from the database, never added up on the screen, so a QSO deleted or edited
        // in the Log Workshop counts too: a short timer re-reads it whenever DataAccess.ContentVersion
        // moves. A plain Add does not move that counter, so Add refreshes it directly.
        private const double ContestBandFullWidth = 556;   // as drawn in the XAML
        private const double ContestScoreRight = 580;      // the left edge of the Spot button above it
        private System.Windows.Threading.DispatcherTimer _contestScoreTimer;
        private long _contestScoreSeenVersion = -1;
        private long _contestScoreSeenLog = -1;

        private static bool ContestHasScore(Contests.Contest c)
            => c != null && string.Equals(c.Score, "DISTANCE_SUM", StringComparison.OrdinalIgnoreCase);

        private void LayoutContestScore(Contests.Contest contest)
        {
            if (ContestScoreFrame == null || ContestSendBand == null) return;
            if (!ContestHasScore(contest))
            {
                ContestSendBand.Width = ContestBandFullWidth;
                ContestScoreFrame.Visibility = Visibility.Collapsed;
                _contestScoreTimer?.Stop();
                return;
            }

            // Where the last send cell ends: each cell's DesiredSize includes its own right margin
            // (10 on the Channel cell), which is the gap the band keeps after it.
            double used = 0;
            foreach (UIElement cell in ContestTxPanel.Children)
            {
                cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                used += cell.DesiredSize.Width;
            }
            double bandLeft = ContestSendBand.Margin.Left;
            double bandRight = Math.Min(ContestScoreRight - 80, ContestTxPanel.Margin.Left + used - 4);
            ContestSendBand.Width = bandRight - bandLeft;

            double scoreLeft = bandRight + 6;
            Thickness m = ContestScoreFrame.Margin;
            ContestScoreFrame.Margin = new Thickness(scoreLeft, m.Top, 0, 0);
            ContestScoreFrame.Width = ContestScoreRight - scoreLeft;
            ContestScoreFrame.Visibility = Visibility.Visible;

            _contestScoreSeenVersion = -1;   // force a fresh read
            RefreshContestScore();
            if (_contestScoreTimer == null)
            {
                _contestScoreTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _contestScoreTimer.Tick += (s, e) => RefreshContestScore(onlyIfChanged: true);
            }
            _contestScoreTimer.Start();
        }

        private void RefreshContestScore(bool onlyIfChanged = false)
        {
            if (ContestScoreText == null || !ContestHasScore(Contests.ContestService.Active)) return;
            long version = DataAccess.ContentVersion;
            long logId = dal != null ? dal.ActiveLogId : 0;
            if (onlyIfChanged && version == _contestScoreSeenVersion && logId == _contestScoreSeenLog) return;
            _contestScoreSeenVersion = version;
            _contestScoreSeenLog = logId;
            try
            {
                long km = logId > 0 ? dal.ContestDistanceScore(logId) : 0;
                ContestScoreText.Text = km.ToString("N0", CultureInfo.InvariantCulture) + " km";
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        internal void UpdateContestLabelContrast()
        {
            bool inContest = Contests.ContestService.Active != null;
            if (L_ExchangeLabel != null)
            {
                if (inContest)
                    L_ExchangeLabel.Foreground = ContrastTextFor("ContestRxBg");
                else
                    // Re-establish the live theme binding (not a frozen snapshot) so the label keeps
                    // following scheme changes while outside a contest.
                    L_ExchangeLabel.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TextBrush");
            }
            if (L_SendLabel != null)
                L_SendLabel.Foreground = ContrastTextFor("ContestTxBg");
        }

        private static Brush ContrastTextFor(string token)
        {
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(ThemeManager.CurrentHex(token));
                double luminance = (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255.0;
                return luminance > 0.5 ? Brushes.Black : Brushes.White;
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                return Brushes.Black;
            }
        }

        private static void PickCustomTokenColor(string token)
        {
            Color current;
            try { current = (Color)ColorConverter.ConvertFromString(ThemeManager.CurrentHex(token)); }
            catch { current = Colors.Gray; }

            using (var dlg = new System.Windows.Forms.ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = System.Drawing.Color.FromArgb(current.R, current.G, current.B);
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                {
                    ThemeManager.SetOverride(token,
                        string.Format("#{0:X2}{1:X2}{2:X2}", dlg.Color.R, dlg.Color.G, dlg.Color.B));
                }
            }
        }
    }
}
