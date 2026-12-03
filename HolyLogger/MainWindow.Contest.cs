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

        // Builds the received-exchange boxes for the active contest (one per non-RST received field;
        // RST keeps its own RST-R box), or restores the normal single Exchange box when not in a
        // contest. Each box's value is mirrored into TB_Exchange so the existing save/log path
        // captures the received exchange.
        private void ApplyContestExchangeUI()
        {
            if (ContestRxPanel == null) return;

            foreach (var b in _contestRxBoxes) b.TextChanged -= ContestRxBox_TextChanged;
            _contestRxBoxes.Clear();
            foreach (var cb in _contestCommentBoxes) cb.PreviewLostKeyboardFocus -= ContestCommentBox_PreviewLostKeyboardFocus;
            _contestCommentBoxes.Clear();
            if (_contestRxGridBox != null)
            {
                _contestRxGridBox.TextChanged -= ContestRxGridBox_TextChanged;
                _contestRxGridBox.PreviewLostKeyboardFocus -= ContestRxGridBox_PreviewLostKeyboardFocus;
            }
            _contestRxGridBox = null;
            ContestRxPanel.Children.Clear();
            if (ContestTxPanel != null) ContestTxPanel.Children.Clear();
            _contestChannelBox = null;
            _contestChannelHint = null;

            Contests.Contest contest = Contests.ContestService.Active;
            bool inContest = contest != null;

            // The original exchange-row controls show only when NOT in a contest; in a contest the
            // received row is rebuilt as ordered cells in ContestRxPanel and the sent row in ContestTxPanel.
            Visibility orig = inContest ? Visibility.Collapsed : Visibility.Visible;
            if (TB_Exchange != null) TB_Exchange.Visibility = orig;
            if (TB_RSTSent != null) TB_RSTSent.Visibility = orig;
            if (TB_RSTRcvd != null) TB_RSTRcvd.Visibility = orig;
            if (L_RstSLabel != null) L_RstSLabel.Visibility = orig;
            if (L_RstRLabel != null) L_RstRLabel.Visibility = orig;
            // QTH shares the exchange row: in a contest the coloured exchange frame covers this strip,
            // so the box would sit under it.
            if (TB_QTH != null) TB_QTH.Visibility = orig;
            if (L_QTHLabel != null) L_QTHLabel.Visibility = orig;
            // The received label is two lines in both modes: "Exchange / (received)" outside a contest,
            // so an operator who meets a contester knows the box is for what the DX station SENT, and
            // "Exchange / received" inside one.
            SetExchangeLabel(L_ExchangeLabel, "Exchange", inContest ? "received" : "(received)", true);

            if (!inContest)
            {
                ContestRxPanel.Visibility = Visibility.Collapsed;
                if (ContestTxPanel != null) ContestTxPanel.Visibility = Visibility.Collapsed;
                if (L_SendLabel != null) L_SendLabel.Visibility = Visibility.Collapsed;
                ApplyContestLayout(false);
                UpdateContestLabelContrast();   // label now on the plain form -> theme text color
                return;
            }

            string myCall = TB_MyCallsign != null ? TB_MyCallsign.Text : string.Empty;
            string dxCall = TB_DXCallsign != null ? TB_DXCallsign.Text : string.Empty;
            string myCont = ContinentOf(myCall);
            string dxCont = ContinentOf(dxCall);

            // RECEIVED: what the WORKED station sends (asymmetric contests switch on the DX callsign).
            var fields = Contests.ContestService.GetReceivedFields(contest, dxCall, dxCont)
                .Where(f => !IsRstField(f)).ToList();
            _contestRxSig = string.Join(",", fields);

            // RECEIVED frame: RST(R) first, then the contest items. Tab flows DX callsign -> items:
            // RST-R is skipped by Tab, because in a contest the report is always 59/599 and the
            // exchange is what the operator actually types (still editable with a click). The RST
            // you send lives in the SEND frame instead.
            int tab = 9;

            TextBox rstr = AddContestCell("RST R", 52, null, ContestRxPanel);
            // AddContestCell only gives tab-stop boxes the edit highlight; RST-R is received data too.
            if (state == State.Edit) rstr.Background = ThemeManager.Brush("EditFieldBg");
            _contestRstRcvdBox = rstr;
            rstr.Text = TB_RSTRcvd != null ? TB_RSTRcvd.Text : "59";
            // The same digit limit the hidden box behind it has - 2 on voice, 3 on CW - since whatever
            // is typed here is copied straight into it.
            rstr.MaxLength = _rstDigits;
            GuardContestField(rstr, "RST", contest);
            rstr.TextChanged += (s, e2) => { if (TB_RSTRcvd != null) TB_RSTRcvd.Text = rstr.Text; };

            foreach (string field in fields)
            {
                ContestFieldUi(field, out string label, out double width);
                TextBox box = AddContestCell(label, width, tab++, ContestRxPanel);
                box.Text = _contestRxBoxes.Count == 0 && TB_Exchange != null ? TB_Exchange.Text : string.Empty;
                box.TextChanged += ContestRxBox_TextChanged;
                if (IsSerialField(field)) AllowDigitsOnly(box);
                GuardContestField(box, field, contest);
                if (string.Equals(field, "GRID", StringComparison.OrdinalIgnoreCase))
                {
                    _contestRxGridBox = box;
                    box.TextChanged += ContestRxGridBox_TextChanged;
                    box.PreviewLostKeyboardFocus += ContestRxGridBox_PreviewLostKeyboardFocus;
                }
                _contestRxBoxes.Add(box);
            }

            // Boxes that are NOT the exchange (see Contest.CommentFields): after the exchange, in the
            // same row, but kept out of _contestRxBoxes so they never reach TB_Exchange / SRX.
            if (contest.CommentFields != null)
                foreach (string field in contest.CommentFields)
                {
                    ContestFieldUi(field, out string label, out double width);
                    TextBox box = AddContestCell(label, width, tab++, ContestRxPanel);
                    box.Tag = (field ?? string.Empty).ToUpperInvariant();
                    // As wide as its label, both starting at the same left edge (his layout).
                    if (box.Parent is StackPanel cell && cell.Children.Count > 0 && cell.Children[0] is TextBlock caption)
                    {
                        caption.HorizontalAlignment = HorizontalAlignment.Left;
                        box.HorizontalAlignment = HorizontalAlignment.Left;
                        caption.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        box.Width = Math.Max(width, Math.Ceiling(caption.DesiredSize.Width));
                    }
                    box.PreviewLostKeyboardFocus += ContestCommentBox_PreviewLostKeyboardFocus;
                    _contestCommentBoxes.Add(box);
                }

            // SEND frame: RST(S) first (aligned under RST-R), then EVERY field of the SENT exchange
            // (asymmetric contests switch on MY callsign). Each is auto-filled (serial/zone/area) or a
            // remembered editable value, and skipped by Tab — the operator types received data.
            _contestSendSerialBox = null;
            _contestSendGridBox = null;
            _contestSendUtcBox = null;
            _contestSendBoxes.Clear();
            if (ContestTxPanel != null)
            {
                TextBox rsts = AddContestCell("RST S", 52, null, ContestTxPanel);
                rsts.Text = TB_RSTSent != null ? TB_RSTSent.Text : "59";
                rsts.MaxLength = _rstDigits;
                GuardContestField(rsts, "RST", contest);
                _contestRstSentBox = rsts;
                rsts.TextChanged += (s, e2) => { if (TB_RSTSent != null) TB_RSTSent.Text = rsts.Text; };

                var sentFields = Contests.ContestService.GetSentFields(contest, myCall, myCont)
                    .Where(f => !IsRstField(f)).ToList();
                foreach (string sf in sentFields)
                {
                    ContestFieldUi(sf, out string slabel, out double swidth);
                    TextBox sbox = AddContestCell(slabel, swidth, null, ContestTxPanel);
                    sbox.IsTabStop = false;                 // auto-filled, but editable; skipped by Tab
                    if (string.Equals(sf, "GRID", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowAsCopyOfMyLocator(sbox);
                        _contestSendBoxes.Add(sbox);
                        continue;
                    }
                    if (string.Equals(sf, "UTC_TIME", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowAsCopyOfQsoTime(sbox);
                        _contestSendBoxes.Add(sbox);
                        continue;
                    }
                    sbox.Text = GetSendFieldValue(sf, myCall);   // set before wiring, so it isn't "an edit"
                    string fieldKey = (sf ?? string.Empty).ToUpperInvariant();
                    sbox.TextChanged += (s, e2) => SaveSendFieldEdit(fieldKey, sbox.Text);
                    if (IsSerialField(fieldKey)) AllowDigitsOnly(sbox);
                    GuardContestField(sbox, fieldKey, contest);
                    if (fieldKey == "SERIAL") _contestSendSerialBox = sbox;
                    _contestSendBoxes.Add(sbox);
                }
                _contestChannelLeft = double.NaN;
                if (contest.Channels != null && contest.Channels.Count > 0)
                    AddContestChannelCell(contest.Channels);
                AlignContestCommentCells();
                ContestTxPanel.Visibility = Visibility.Visible;
                LayoutContestScore(contest);   // shrinks the band and shows Score, for a scored contest
            }
            SetExchangeLabel(L_SendLabel, "Exchange", "send", true);
            if (L_SendLabel != null) L_SendLabel.Visibility = Visibility.Visible;

            ContestRxPanel.Visibility = Visibility.Visible;
            ApplyContestLayout(true);
            UpdateContestLabelContrast();   // labels now on the frames -> contrast per frame color
        }

        // Tracks the current received-field signature and the auto serial box so callsign changes can
        // rebuild the received frame, and Add can advance the serial, without a full re-render otherwise.
        private string _contestRxSig = string.Empty;
        private TextBox _contestRstRcvdBox;   // the RST-R cell in ContestRxPanel (edit-highlight follows the form)
        private TextBox _contestRstSentBox;   // the RST-S cell in ContestTxPanel

        // THE CONTEST RST CELLS FOLLOW THE MODE. They copied the report once, when the row was built,
        // so a contest opened on SSB and then switched to RTTY/CW kept sending 59 while the real
        // report boxes had already moved to 599. ResetRstForMode calls this after every mode change.
        private void ResetContestRstCells(string best)
        {
            foreach (TextBox cell in new[] { _contestRstRcvdBox, _contestRstSentBox })
            {
                if (cell == null) continue;
                cell.MaxLength = _rstDigits;
                cell.Text = best;
            }
        }
        private TextBox _contestSendSerialBox;
        private readonly List<TextBox> _contestSendBoxes = new List<TextBox>();

        // The sent-exchange string stored on a QSO (ADIF stx_string). In a contest it's the joined
        // send-box values (serial / zone / area / …); otherwise the Holyland square, as before. For
        // Holyland this resolves to the same square value, so existing logs are unchanged.
        private string ContestSendExchangeForLog()
        {
            if (Contests.ContestService.Active != null && _contestSendBoxes.Count > 0)
                return string.Join(" ", _contestSendBoxes
                    .Select(b => (b.Text ?? string.Empty).Trim())
                    .Where(s => s.Length > 0));
            return TB_MyHolyland.Text;
        }

        // After logging a QSO in a contest whose sent exchange is a serial number, bump the running
        // serial and refresh the (read-only) send box so the next QSO shows the new number.
        private void AdvanceContestSerial()
        {
            var c = Contests.ContestService.Active;
            if (c == null) return;
            string myCall = TB_MyCallsign != null ? TB_MyCallsign.Text : string.Empty;
            bool sendsSerial = Contests.ContestService.GetSentFields(c, myCall, ContinentOf(myCall))
                .Any(f => string.Equals(f, "SERIAL", StringComparison.OrdinalIgnoreCase));
            if (!sendsSerial) return;

            Properties.Settings.Default.ContestNextSerial++;
            Properties.Settings.Default.Save();
            if (_contestSendSerialBox != null)
                _contestSendSerialBox.Text = Properties.Settings.Default.ContestNextSerial.ToString("000");
        }

        // In an asymmetric contest the received field can change with the DX callsign (Holyland: Area
        // vs Serial). Rebuild the received/send frames only when that field set actually changes.
        private void RefreshContestRxForCallsign()
        {
            var c = Contests.ContestService.Active;
            if (c == null || !c.Asymmetric) return;
            string dxCall = TB_DXCallsign != null ? TB_DXCallsign.Text : string.Empty;
            var rf = Contests.ContestService.GetReceivedFields(c, dxCall, ContinentOf(dxCall))
                .Where(f => !IsRstField(f));
            if (string.Join(",", rf) != _contestRxSig)
                ApplyContestExchangeUI();
        }

        // Adds one [label-above, box] cell to a contest exchange panel and returns the box. A null
        // tabIndex makes the box skip the Tab order.
        private TextBox AddContestCell(string label, double width, int? tabIndex, StackPanel target)
        {
            var col = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 10, 0) };
            col.Children.Add(ContestCellLabel(label));
            var box = new TextBox
            {
                Width = width,
                Height = 26,
                Margin = new Thickness(0, 1, 0, 0),
                FontSize = 16,
                CharacterCasing = CharacterCasing.Upper,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            if (tabIndex.HasValue) box.TabIndex = tabIndex.Value; else box.IsTabStop = false;
            // Match the plain form: the received (tab-stop) exchange boxes highlight with the
            // "Field being edited" color (EditFieldBg token, editable in the Color Scheme editor)
            // while editing an existing QSO; otherwise the normal input surface. Send boxes are
            // auto-filled, so they keep the plain surface.
            box.Background = (state == State.Edit && tabIndex.HasValue)
                ? ThemeManager.Brush("EditFieldBg")
                : ThemeManager.Brush("ControlBg");
            col.Children.Add(box);
            target.Children.Add(col);
            return box;
        }

        // The blue label above a contest cell.
        private static TextBlock ContestCellLabel(string label)
        {
            // The cell has to fit inside the 48px coloured band (1px border, so 46px of room) with a
            // pixel clear at the top and bottom, and the band cannot grow - the divider line is right
            // under it. A natural 16px line is 21.3px, which with a 28px box made the cell 49.3 and
            // left the boxes hanging out of the band's lower edge.
            // So: LineHeight 17 (same tight-line idiom as L_RstSLabel/L_RstRLabel) + 1px of air + a
            // 26px box = 44. The 1px of air is not decoration: measured, a 'g'/'y'/'q' tail still
            // inks down to y=17 in a 17px line, so without it the box's top edge shaves the tail off
            // labels like "Age" and "Holyland Square".
            return new TextBlock
            {
                Text = label,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)),
                LineHeight = 17,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                HorizontalAlignment = HorizontalAlignment.Center
            };
        }

        // Switches the lower block (everything below the divider) between its normal positions and the
        // condensed contest positions: the divider drops 44px, the rows tighten and slide down so the
        // bottom row ends just above the band-button (X-icon) array, and the freed strip holds the
        // "You send" band. The X icons and the log table never move.
        private void ApplyContestLayout(bool contest)
        {
            Grid grid = AddLogGrid;
            if (grid == null) return;

            if (_rowOrigTop == null)
            {
                _rowOrigTop = new Dictionary<FrameworkElement, double>();
                foreach (FrameworkElement fe in grid.Children.OfType<FrameworkElement>())
                    if (Grid.GetRow(fe) == 1)
                        _rowOrigTop[fe] = fe.Margin.Top;
            }

            foreach (var kv in _rowOrigTop)
            {
                FrameworkElement fe = kv.Key;
                double baseTop = kv.Value;
                double off = contest ? RowShift(fe, baseTop) : 0;
                Thickness m = fe.Margin;
                fe.Margin = new Thickness(m.Left, baseTop + off, m.Right, m.Bottom);
            }

            if (ContestSendBand != null)
                ContestSendBand.Visibility = contest ? Visibility.Visible : Visibility.Collapsed;
            if (ContestExchangeFrame != null)
                ContestExchangeFrame.Visibility = contest ? Visibility.Visible : Visibility.Collapsed;
            // Leaving the contest takes the Score frame with it; entering one shows it again only for a
            // scored contest (LayoutContestScore, run when the send cells are built).
            if (ContestScoreFrame != null && !contest)
            {
                ContestScoreFrame.Visibility = Visibility.Collapsed;
                _contestScoreTimer?.Stop();
            }

            // The activity row (IOTA / SOTA / POTA / WWFF) has nowhere to go in contest mode: the
            // contest layout slides the lower rows down and already reaches the bottom of the form.
            // It is no loss - in a contest the exchange is the contest's own - and hiding it is what
            // keeps every contest position identical to what it was before the row existed.
            SetActivityRowVisible(!contest);

            // The log-row "Set Radio to Freq" undo icon: the generic row-shift above would drop it
            // onto the packed contest exchange row. In contest mode park it just under the Spot (F3)
            // button instead — horizontally centered to that button (button center x 619.5, icon
            // 26 wide) and vertically centered on the send-exchange band (band center y 97). In
            // normal (non-contest) mode leave it in its usual XAML spot.
            if (MainUndoIconGrid != null)
                MainUndoIconGrid.Margin = contest
                    ? new Thickness(607, 84, 0, 0)
                    : new Thickness(16, 144, 0, 0);
        }

        private void ContestRxBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (TB_Exchange != null)
                TB_Exchange.Text = string.Join(" ",
                    _contestRxBoxes.Select(b => b.Text).Where(t => !string.IsNullOrWhiteSpace(t)));
        }

        // THE GRID THE STATION SENDS IS WHERE IT IS. In a contest that asks for the grid (Sukkot), a
        // station often works from somewhere other than home - so the map places it ONLY by the grid
        // typed into this box, never by QRZ's grid or its country (see SetAzimuth). The map follows
        // as soon as the box holds a whole grid, and drops the line the moment it does not (KM72 ->
        // KM7 took the line away; before, it stayed on KM72 while the box said KM7).
        private TextBox _contestRxGridBox;
        private bool _contestGridOnMap;

        private void ContestRxGridBox_TextChanged(object sender, TextChangedEventArgs e)
            => AfterGridTypingPause(ContestRxGridSettled);

        private void ContestRxGridSettled()
        {
            string grid = (_contestRxGridBox != null ? _contestRxGridBox.Text ?? string.Empty : string.Empty).Trim();
            bool whole = MapGridOf(grid) != null;   // KM72O counts too: the map shows KM72
            if (!whole && !_contestGridOnMap) return;   // nothing on the map to take away
            _contestGridOnMap = whole;
            // No callsign: only the 4X map draws from the grid alone (see MapIs4X).
            if (string.IsNullOrWhiteSpace(TB_DXCallsign.Text) && !MapIs4X) return;
            if (whole) SetAzimuth(); else ClearAzimuth();
        }

        // THE RECEIVED GRID IS CHECKED like My Locator: on leaving the box, and again on Add (below) -
        // in a contest the operator often types the grid and presses F1 without leaving the box. Empty
        // is let through here; whether the exchange may be empty is Validate's question.
        private bool ContestRxGridIsWrong(out string grid)
        {
            grid = (_contestRxGridBox != null ? _contestRxGridBox.Text ?? string.Empty : string.Empty).Trim().ToUpperInvariant();
            return grid.Length > 0 && !MaidenheadLocator.IsValidLocator(grid);
        }

        // THE DX GRID A CONTEST QSO IS SAVED WITH. In a contest whose received exchange is a grid
        // (Sukkot), that grid is where the station really is - and the DX Locator box holds QRZ's grid,
        // its HOME, which for 4X/KC1USQ was Boston and scored 8,804 km. So the received grid replaces
        // it, and the distance (QSO.FillDistance) is measured to it. Anything else: the box as typed.
        private string DxLocatorForLog()
        {
            string typed = TB_DXLocator.Text;
            if (_contestRxGridBox == null) return typed;
            string grid = (_contestRxGridBox.Text ?? string.Empty).Trim().ToUpperInvariant();
            return MaidenheadLocator.IsValidLocator(grid) ? grid : typed;
        }

        private string ContestRxGridMessage(string grid)
            => "\"" + grid + "\" is not a grid locator.\n\nType " + MaidenheadLocator.ShortFormatHint + ".";

        private void ContestRxGridBox_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_fieldWarningOpen) return;
            // ONLY WHEN HE MOVES ON TO ANOTHER BOX IN THIS WINDOW. Clicking the window's close button,
            // a menu, the map or another program took the focus too - and the warning then pulled it
            // back into this box every time, so HolyLogger could not be closed. Add checks it anyway.
            var to = e.NewFocus as DependencyObject;
            if (!(to is TextBox || to is ComboBox) || Window.GetWindow(to) != this) return;
            if (!ContestRxGridIsWrong(out string grid)) return;
            e.Handled = true;
            WarnInvalidField(_contestRxGridBox, ContestRxGridMessage(grid), "Wrong Grid Locator");
        }

        // Called by Add: false (and the warning shown) when the received grid is not a grid locator -
        // or is EMPTY: in a contest that asks for the grid it is the exchange, and a QSO without it
        // was saved all the same (nothing else checks the contest boxes).
        // Not while HolyLogger is closing: pressing X always closes it. If he answered "save" to the
        // unsaved-QSO question on the way out, the QSO is saved as typed rather than lost - a wrong
        // grid can be put right later in the Log Workshop, a lost QSO cannot.
        private bool _closeInProgress;

        // THE GRID YOU SEND IS MY LOCATOR. There were two boxes for the station's own grid - My Locator
        // and the Grid Locator in the Exchange send row - and the log took one for ADIF MY_GRIDSQUARE and
        // the other for the sent exchange (STX, the Cabrillo QSO line), so changing one left the log
        // carrying two grids. His rule: the send-row grid is a copy of My Locator, shown as text that
        // cannot be typed in, and My Locator must be a good grid before a QSO is added.
        private TextBox _contestSendGridBox;
        private bool _myLocatorCopyWired;

        // THE SENT UTC (BARTG RTTY sends the QSO's time, HHMM) IS THE QSO TIME. It used to fall into
        // the "remembered last typed value" bucket, so it went out stale after the first QSO. Now it is
        // a read-only copy of the QSO Time box: that box ticks with the clock, stops when the operator
        // sets the time by hand (Time Manual) or edits a QSO, and is what the QSO is logged with -
        // so the sent time and the logged time can never disagree.
        private TextBox _contestSendUtcBox;
        private bool _qsoTimeCopyWired;

        private string QsoTimeForExchange()
        {
            return TP_Time != null && TP_Time.Value.HasValue
                ? TP_Time.Value.Value.ToString("HHmm", System.Globalization.CultureInfo.InvariantCulture)
                : DateTime.UtcNow.ToString("HHmm", System.Globalization.CultureInfo.InvariantCulture);
        }

        private void ShowAsCopyOfQsoTime(TextBox box)
        {
            _contestSendUtcBox = box;
            box.IsReadOnly = true;
            box.Focusable = false;
            box.IsTabStop = false;
            // Looks like the other send boxes (his choice), it just cannot be typed in.
            box.Cursor = System.Windows.Input.Cursors.Arrow;
            box.ToolTip = "The QSO time - change it there.";
            box.Text = QsoTimeForExchange();

            // One handler for the life of the window (the send row is rebuilt on every callsign change).
            if (_qsoTimeCopyWired || TP_Time == null) return;
            _qsoTimeCopyWired = true;
            TP_Time.ValueChanged += (s, e) =>
            {
                if (_contestSendUtcBox == null) return;
                string t = QsoTimeForExchange();
                if (_contestSendUtcBox.Text != t) _contestSendUtcBox.Text = t;
            };
        }

        private string MyLocatorForExchange()
            => TB_MyLocator != null ? (TB_MyLocator.Text ?? string.Empty).Trim().ToUpperInvariant() : string.Empty;

        private void ShowAsCopyOfMyLocator(TextBox box)
        {
            _contestSendGridBox = box;
            box.IsReadOnly = true;
            box.Focusable = false;
            box.IsTabStop = false;
            box.Background = System.Windows.Media.Brushes.Transparent;
            box.BorderThickness = new Thickness(0);
            box.FontWeight = FontWeights.Bold;
            box.Cursor = System.Windows.Input.Cursors.Arrow;
            box.ToolTip = "Copied from My Locator - change it there.";
            box.Text = MyLocatorForExchange();

            // One handler for the life of the window: the send row is rebuilt on every callsign change,
            // and a handler added per rebuild would pile up.
            if (_myLocatorCopyWired || TB_MyLocator == null) return;
            _myLocatorCopyWired = true;
            TB_MyLocator.TextChanged += (s, e) =>
            {
                if (_contestSendGridBox != null) _contestSendGridBox.Text = MyLocatorForExchange();
            };
        }

        // Called by Add in a contest that sends the grid: false (and the warning shown) when My Locator
        // is empty or not a grid square, since that is what goes out as the exchange.
        internal bool ContestMyGridOkBeforeSave()
        {
            if (_closeInProgress || _contestSendGridBox == null || _fieldWarningOpen) return true;
            string grid = MyLocatorForExchange();
            if (grid.Length > 0 && MaidenheadLocator.IsValidLocator(grid)) return true;

            string message = grid.Length == 0
                ? "My Locator is empty.\n\nThis contest sends your grid locator. Type it in My Locator."
                : "\"" + grid + "\" in My Locator is not a valid grid square.\n\n" + MaidenheadLocator.FormatHint;
            if (Properties.Settings.Default.isLocked)
                message += "\n\nThe station boxes are locked - press the lock to change it.";
            WarnInvalidField(TB_MyLocator, message, grid.Length == 0 ? "No My Locator" : "Invalid My Locator");
            return false;
        }

        internal bool ContestRxGridOkBeforeSave()
        {
            if (_closeInProgress || _contestRxGridBox == null) return true;
            if (string.IsNullOrWhiteSpace(_contestRxGridBox.Text))
            {
                if (!_fieldWarningOpen)
                    WarnInvalidField(_contestRxGridBox, "The Grid Locator is empty.\n\nType the grid the station gave you.", "No Grid Locator");
                return false;
            }
            if (!ContestRxGridIsWrong(out string grid)) return true;
            if (!_fieldWarningOpen)
                WarnInvalidField(_contestRxGridBox, ContestRxGridMessage(grid), "Wrong Grid Locator");
            return false;
        }

        // Empties the contest received-exchange cells beside RST-R. Called from the form Clear (F9/F1)
        // so those cells reset like every other QSO field; the RST-R cell is handled by the normal
        // RST reset. No-op outside contest mode (the list is empty).
        internal void ClearContestReceivedExchange()
        {
            foreach (var b in _contestRxBoxes)
                b.Text = string.Empty;
            foreach (var b in _contestCommentBoxes)
                b.Text = string.Empty;
        }

        // THE COMMENT BOXES (Contest.CommentFields - Sukkot's Holyland Square): not the exchange, not
        // Cabrillo; on Add what is typed in them is put after whatever he typed in the Comment, so it is
        // in every ADIF export. Only the value itself - "K07YZ", no label (his wording).
        private readonly List<TextBox> _contestCommentBoxes = new List<TextBox>();

        // Sukkot: the Holyland Square box starts exactly under the Channel box above it (his layout).
        // Where the Channel box starts is kept by AddContestChannelCell; the gap in front of the first
        // comment box is whatever takes it there. No Channel box (another contest): left as it is.
        private double _contestChannelLeft = double.NaN;

        private void AlignContestCommentCells()
        {
            if (double.IsNaN(_contestChannelLeft) || _contestCommentBoxes.Count == 0) return;
            if (!(_contestCommentBoxes[0].Parent is StackPanel first)) return;
            double used = 0;
            foreach (UIElement cell in ContestRxPanel.Children)
            {
                if (cell == first) break;
                cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                used += cell.DesiredSize.Width;     // includes the cell's own right margin
            }
            double gap = Math.Max(10, _contestChannelLeft - ContestRxPanel.Margin.Left - used);
            first.Margin = new Thickness(gap, first.Margin.Top, first.Margin.Right, first.Margin.Bottom);
        }

        internal string CommentWithContestNotes(string typedComment)
        {
            if (_contestCommentBoxes.Count == 0) return typedComment;   // not such a contest: unchanged
            string comment = (typedComment ?? string.Empty).Trim();
            foreach (var b in _contestCommentBoxes)
            {
                string value = ContestNoteValue(b);
                if (value.Length == 0) continue;
                comment = comment.Length == 0 ? value : comment + " " + value;
            }
            return comment;
        }

        // A square is stored the way it is typed on the form: no dashes, capitals (K07YZ).
        private static string ContestNoteValue(TextBox box)
            => (box.Text ?? string.Empty).Trim().Replace("-", string.Empty).Replace(" ", string.Empty).ToUpperInvariant();

        private bool ContestNoteIsWrong(TextBox box, out string value)
        {
            value = ContestNoteValue(box);
            return value.Length > 0 && string.Equals(box.Tag as string, "HOLYLAND_AREA") && !IsHolylandSquare(value);
        }

        private static string HolylandSquareMessage(string value)
            => "\"" + value + "\" is not a Holyland square.\n\nA square is a letter, 2 digits and 2 letters (e.g. K07YZ), and must be one of the official Holyland squares.";

        // Checked like the Grid Locator: on moving to another box, and again on Add. Empty is fine.
        private void ContestCommentBox_PreviewLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
        {
            if (_fieldWarningOpen) return;
            var box = sender as TextBox;
            var to = e.NewFocus as DependencyObject;
            if (box == null || !(to is TextBox || to is ComboBox) || Window.GetWindow(to) != this) return;
            if (!ContestNoteIsWrong(box, out string value)) return;
            e.Handled = true;
            WarnInvalidField(box, HolylandSquareMessage(value), "Wrong Holyland Square");
        }

        // AN EMPTY EXCHANGE BOX IS SAID ON ADD (his request, 2026-12-03). A contest QSO used to be saved
        // with empty exchange boxes and no word, and a QSO missing part of the exchange is one the
        // adjudicator throws out. It only asks: he may know better (a station that sent nothing for a
        // field, a contact logged now and fixed later). Read-only boxes (sent UTC, sent grid) are left
        // out - they fill themselves, and My Locator has its own check.
        internal bool ConfirmContestExchangeBeforeSave()
        {
            if (!Properties.Settings.Default.ContestMode || Contests.ContestService.Active == null) return true;

            var received = new List<TextBox>();
            if (_contestRstRcvdBox != null) received.Add(_contestRstRcvdBox);
            received.AddRange(_contestRxBoxes);
            var sent = new List<TextBox>();
            if (_contestRstSentBox != null) sent.Add(_contestRstSentBox);
            sent.AddRange(_contestSendBoxes);

            Func<TextBox, bool> empty = b => b != null && !b.IsReadOnly && b.IsVisible
                                             && string.IsNullOrWhiteSpace(b.Text);
            var emptyReceived = received.Where(empty).ToList();
            var emptySent = sent.Where(empty).ToList();
            if (emptyReceived.Count == 0 && emptySent.Count == 0) return true;

            Func<TextBox, string> name = b =>
                b.Parent is StackPanel cell && cell.Children.Count > 0 && cell.Children[0] is TextBlock caption
                    ? caption.Text : "?";
            var lines = new List<string>();
            if (emptyReceived.Count > 0) lines.Add("Received: **" + string.Join(", ", emptyReceived.Select(name)) + "**");
            if (emptySent.Count > 0) lines.Add("Send: **" + string.Join(", ", emptySent.Select(name)) + "**");

            bool logItAnyway = HolyMessageBox.ShowConfirm(
                "Empty exchange box:" + Environment.NewLine + string.Join(Environment.NewLine, lines)
                + Environment.NewLine + Environment.NewLine + "Log the QSO anyway?",
                "Check the exchange", HolyMsgType.Warning, this, 0, "Log it anyway", "Let me fill it");

            if (!logItAnyway)
            {
                TextBox first = emptyReceived.Concat(emptySent).First();
                try { first.Focus(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                return false;
            }

            // AND THE COPY-TARGET LOG? (his request, 2026-12-03). A QSO saved with part of its exchange
            // missing may be one he does not want in his other log too, so when this log copies its
            // QSOs, he is asked. Only asked here, after "Log it anyway" - a full QSO is copied as always.
            try
            {
                long? target = dal.GetCopyTargetLogId(dal.ActiveLogId);
                // Never asked about a contest log: QSOs are never copied into one (CopyQsoToTargetIfConfigured).
                if (target.HasValue && target.Value > 0 && target.Value != dal.ActiveLogId
                    && string.IsNullOrWhiteSpace(dal.GetLogEventType(target.Value)))
                {
                    string targetName = (dal.GetLogName(target.Value) ?? string.Empty).Trim();
                    bool copyToo = HolyMessageBox.ShowConfirm(
                        "Copy this QSO to the log **" + (targetName.Length > 0 ? targetName : "it copies to") + "** too?",
                        "Copy to the other log", HolyMsgType.Info, this, 0, "Copy it too", "Only this log");
                    _skipCopyForThisAdd = !copyToo;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return true;
        }

        // Set by the question above for the one Add that asked it; AddBtn_Click clears it each time.
        private bool _skipCopyForThisAdd;

        internal bool ContestNotesOkBeforeSave()
        {
            if (_closeInProgress) return true;   // X wins, as for the Grid Locator
            foreach (var b in _contestCommentBoxes)
                if (ContestNoteIsWrong(b, out string value))
                {
                    if (!_fieldWarningOpen) WarnInvalidField(b, HolylandSquareMessage(value), "Wrong Holyland Square");
                    return false;
                }
            return true;
        }

        // A RECEIVED UTC IS A TIME, HHMM. He typed "SDFG" into it and it was taken. Now only digits go
        // in, at most four, and only ones that can still make a real time: hour 00-23, minute 00-59.
        // Each keystroke (and a paste) is checked against what the box WOULD hold, so a half-typed
        // time like "1" or "23" is fine but "24" or "236" is refused on the spot.
        private static bool IsPartialUtcTime(string t)
        {
            if (t.Length > 4) return false;
            foreach (char c in t) if (c < '0' || c > '9') return false;
            if (t.Length >= 1 && t[0] > '2') return false;
            if (t.Length >= 2 && (t[0] - '0') * 10 + (t[1] - '0') > 23) return false;
            if (t.Length >= 3 && t[2] > '5') return false;
            return true;
        }

        // EVERY CONTEST BOX REFUSES RUBBISH (his request, 2026-12-02: "SDFG" in the UTC box, "SDAF" in
        // CQ Zone). Each field gets the characters its value is made of, and where the value has a fixed
        // form, only text that can still become that form. Each keystroke and each paste is checked
        // against what the box WOULD hold, so a half-typed value is fine but a wrong one never gets in.
        // Only rules that are certain from the contests' own definitions; GRID and HOLYLAND_AREA keep
        // their own checks, SERIAL keeps AllowDigitsOnly.
        private static readonly string[] Continents = { "AF", "AN", "AS", "EU", "NA", "OC", "SA" };

        private static Func<string, bool> ContestFieldRule(string field, Contests.Contest contest)
        {
            string f = (field ?? string.Empty).Trim().ToUpperInvariant();
            Func<string, bool> digits = t => t.All(c => c >= '0' && c <= '9');
            Func<string, bool> lettersDigits = t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z'));
            Func<int, int, Func<string, bool>> number = (maxLen, max) => t =>
                t.Length <= maxLen && digits(t)
                && (t.Length == 0 || int.Parse(t, System.Globalization.CultureInfo.InvariantCulture) <= max);
            // IARU HF: HQ stations send their society (ARRL, DARC...) where the others send a zone, and
            // the box cannot tell which is coming - so there a zone box takes letters too.
            bool hqContest = contest?.Exchange != null
                && contest.Exchange.Keys.Any(k => k.EndsWith("_HQ", StringComparison.OrdinalIgnoreCase));

            switch (f)
            {
                case "UTC_TIME":  return IsPartialUtcTime;                       // HHMM, 0000-2359
                case "CQ_ZONE":   return number(2, 40);
                case "ITU_ZONE":  return hqContest ? lettersDigits : number(2, 90);
                case "AGE":       return number(2, 99);                          // "00" = not told
                case "CHECK":     return number(2, 99);                          // last 2 digits of a year
                case "RST": case "RS": return t => t.Length <= 3 && digits(t);
                case "PRECEDENCE": return t => t.Length <= 1 && t.All(c => "ABMQSU".IndexOf(c) >= 0);
                case "CONTINENT": return t => t.Length <= 2 && Continents.Any(x => x.StartsWith(t, StringComparison.Ordinal));
                case "NAME":      return t => t.All(c => (c >= 'A' && c <= 'Z') || c == '-');
                case "AGE_GROUP": return t => t.All(c => (c >= 'A' && c <= 'Z') || c == ' ');   // OM / YL / YOUTH / YOUTH YL
                case "CALLSIGN":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '/');
                case "IOTA_REF":
                case "POTA_REF":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '-');
                case "SOTA_REF":  return t => t.All(c => (c >= '0' && c <= '9') || (c >= 'A' && c <= 'Z') || c == '-' || c == '/');
                case "GRID":
                case "HOLYLAND_AREA":
                case "SERIAL":    return null;                                   // checked elsewhere
                default:          return lettersDigits;   // states, provinces, districts, sections, classes, power, member numbers
            }
        }

        private static void GuardContestField(TextBox box, string field, Contests.Contest contest)
        {
            if (box == null) return;
            Func<string, bool> rule = ContestFieldRule(field, contest);
            if (rule == null) return;
            string f = (field ?? string.Empty).Trim().ToUpperInvariant();
            if (f == "UTC_TIME") box.MaxLength = 4;
            else if (f == "CQ_ZONE" || f == "AGE" || f == "CHECK" || f == "CONTINENT"
                     || (f == "ITU_ZONE" && !rule("A"))) box.MaxLength = 2;   // ITU: not in IARU HF
            bool spaceOk = rule("A A");

            Func<string, string> after = typed =>
            {
                string cur = box.Text ?? string.Empty;
                int start = Math.Min(box.SelectionStart, cur.Length);
                int len = Math.Min(box.SelectionLength, cur.Length - start);
                return cur.Remove(start, len).Insert(start, typed ?? string.Empty).ToUpperInvariant();
            };

            box.PreviewTextInput += (s, e) => { if (!rule(after(e.Text))) e.Handled = true; };
            // The space bar does not raise PreviewTextInput as printable text in a TextBox.
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Space && !(spaceOk && rule(after(" ")))) e.Handled = true; };
            DataObject.AddPastingHandler(box, (s, e) =>
            {
                string pasted = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                    ? (e.DataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty).Trim()
                    : string.Empty;
                if (!rule(after(pasted))) e.CancelCommand();
            });
        }

        private static bool IsSerialField(string field)
            => string.Equals((field ?? string.Empty).Trim(), "SERIAL", StringComparison.OrdinalIgnoreCase);

        // A SERIAL IS A NUMBER. Nothing else can be sent or received in that cell, and a contest log
        // carrying "FIX IT" where a serial belongs is a QSO the adjudicator throws out - so the letters
        // are refused as they are typed rather than found at Cabrillo time. Typing AND pasting: a paste
        // is the way a wrong value most often arrives, and blocking only the keyboard would leave the
        // rule half-enforced. (STATE_OR_SERIAL is deliberately not included: in those contests the cell
        // holds a state OR a serial, and letters are correct there.)
        private static void AllowDigitsOnly(TextBox box)
        {
            if (box == null) return;

            box.PreviewTextInput += (s, e) =>
            {
                foreach (char c in e.Text ?? string.Empty)
                    if (!char.IsDigit(c)) { e.Handled = true; return; }
            };

            // The space bar does not raise PreviewTextInput as printable text in a TextBox.
            box.PreviewKeyDown += (s, e) => { if (e.Key == Key.Space) e.Handled = true; };

            DataObject.AddPastingHandler(box, (s, e) =>
            {
                string pasted = e.DataObject.GetDataPresent(DataFormats.UnicodeText)
                    ? (e.DataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty)
                    : string.Empty;
                if (pasted.Length > 0 && pasted.All(char.IsDigit)) return;   // clean paste -> let it through
                e.CancelCommand();
            });
        }

        // Friendly label + box width for a contest exchange field name.
        private static void ContestFieldUi(string field, out string label, out double width)
        {
            switch ((field ?? string.Empty).ToUpperInvariant())
            {
                case "SERIAL": label = "Serial"; width = 60; break;
                case "CQ_ZONE": label = "CQ Zone"; width = 52; break;
                case "ITU_ZONE": label = "ITU"; width = 48; break;
                case "CONTINENT": label = "Cont"; width = 52; break;
                case "HOLYLAND_AREA": label = "Holyland Square"; width = 100; break;
                case "STATE": case "STATE_PROVINCE": case "PROVINCE": label = "State/Prov"; width = 72; break;
                case "NAME": label = "Name"; width = 90; break;
                case "AGE": label = "Age"; width = 44; break;
                case "POWER": label = "Power"; width = 52; break;
                case "ARRL_SECTION": case "FIELD_DAY_SECTION": label = "Section"; width = 60; break;
                case "IOTA_REF": label = "IOTA"; width = 64; break;
                case "PRECEDENCE": label = "Prec"; width = 44; break;
                case "CHECK": label = "Check"; width = 48; break;
                case "MEMBER_NR": label = "Member#"; width = 64; break;
                case "CALLSIGN": label = "Call"; width = 90; break;
                case "FIELD_DAY_CLASS": label = "Class"; width = 56; break;
                case "GRID": label = "Grid Locator"; width = 100; break;   // as wide as its label
                case "DXCC": label = "DXCC"; width = 56; break;
                case "STATE_PROVINCE_DXCC": label = "St/Pr/DX"; width = 72; break;
                case "STATE_OR_SERIAL": label = "St/Ser"; width = 64; break;
                case "UTC_TIME": label = "UTC"; width = 56; break;
                case "IARU_HQ_ABBREVIATION": label = "Zone/HQ"; width = 64; break;
                case "AGE_GROUP": label = "Age"; width = 48; break;
                case "DX": label = "Power"; width = 56; break;
                default: label = field; width = 70; break;
            }
        }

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

        // Right-click either contest frame to pick its colour in place. The frames are palette
        // tokens (ContestRxBg / ContestTxBg), so this shortcut writes the choice into the user's
        // Custom color scheme -- the exact same place View > Color Scheme > Customize Colors edits
        // it -- and DynamicResource repaints the frame instantly.
        private void ContestExchangeFrame_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            PickCustomTokenColor("ContestRxBg");
            e.Handled = true;
        }

        private void ContestSendBand_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            PickCustomTokenColor("ContestTxBg");
            e.Handled = true;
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
