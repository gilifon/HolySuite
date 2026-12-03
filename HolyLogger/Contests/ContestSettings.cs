using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace HolyLogger.Contests
{
    // PER-CONTEST SETTINGS - the second set of answers a contest log is made with, beside the Cabrillo
    // header (ContestHeaderStore). They belong to the CONTEST, not to one log: they are saved under the
    // contest's id, so the next log opened for the exact same contest starts from them and the
    // operator only approves them or changes what is different this year.
    //
    // HOW TO ADD A SETTING: one line in ContestSettingsCatalog.Fields below. The window
    // (ContestSettingsWindow) builds itself from that list, the store saves whatever the window
    // returns, and the code that uses a setting reads it with ContestSettingsStore.Get / GetBool /
    // GetInt for the active contest. Nothing else needs to change.

    // Button: no value of its own - opens a window given by the caller (see ContestSettingsWindow's actions).
    public enum ContestSettingInput { Text, Number, Choice, CheckBox, Button }

    public sealed class ContestSettingField
    {
        public string Key { get; }                        // stored name, never shown; keep it stable
        public string Label { get; }                      // shown beside the box
        public ContestSettingInput Input { get; }
        public IReadOnlyList<string> Choices { get; }     // for Choice input
        public string Default { get; }                    // used until the operator saves a value
        public string Hint { get; }                       // optional short line under the box
        public Func<Contest, bool> AppliesTo { get; }     // null = every contest
        public string Group { get; }                      // heading shown above the first field of a group
        public int Column { get; }                        // 0 = left column of the window, 1 = right
        // Button only: a tick box shown to the LEFT of the button, saved under this key ("true"/"false").
        public string CheckKey { get; }

        public ContestSettingField(string key, string label, ContestSettingInput input,
            string defaultValue = "", IEnumerable<string> choices = null, string hint = null,
            Func<Contest, bool> appliesTo = null, string group = null, int column = 0, string checkKey = null)
        {
            Group = group;
            Column = column;
            CheckKey = checkKey;
            Key = key;
            Label = label;
            Input = input;
            Default = defaultValue ?? string.Empty;
            Choices = choices?.ToList() ?? new List<string>();
            Hint = hint;
            AppliesTo = appliesTo;
        }
    }

    public static class ContestSettingsCatalog
    {
        // Settings are added one by one, each a line in Fields below. Examples of other kinds:
        //   new ContestSettingField("SERIAL-START", "First serial number", ContestSettingInput.Number, "1"),
        //   new ContestSettingField("DUP-ACROSS-BANDS", "Same call on another band is a dupe", ContestSettingInput.CheckBox, "false"),
        //   new ContestSettingField("MY-ZONE", "My zone", ContestSettingInput.Text, appliesTo: c => c.Id == "CQWW"),
        // WHICH WINDOWS ARE OPEN WHEN A LOG FOR THIS CONTEST IS OPENED (his request, 2026-12-01): the
        // ticked ones open, the others close (MainWindow.ApplyContestWindows). The first time, the boxes
        // start as the windows are open right now.
        public const string WindowsGroup = "Windows to open";
        public const string WinCluster = "WINDOW-CLUSTER";
        public const string WinRadioPanel = "WINDOW-RADIO-PANEL";
        public const string WinCwKeyer = "WINDOW-CW-KEYER";
        public const string WinCwDecoder = "WINDOW-CW-DECODER";
        public const string WinRttyDecoder = "WINDOW-RTTY-DECODER";
        public const string WinMap = "WINDOW-MAP";
        public const string WinMatrix = "WINDOW-MATRIX";
        public static readonly string[] WindowKeys =
            { WinCluster, WinRadioPanel, WinCwKeyer, WinCwDecoder, WinRttyDecoder, WinMap, WinMatrix };

        // LOGGING SERVICE (his request, 2026-12-02): while this contest's log is open, these decide the
        // automatic uploads instead of Options (ContestUploads). The first time, they start as Options has them.
        public const string ServiceGroup = "Logging Service";
        public const string UpEqsl = "UPLOAD-EQSL";
        public const string UpQrz = "UPLOAD-QRZ";
        public const string UpClublog = "UPLOAD-CLUBLOG";
        public const string UpLotwOnExit = "UPLOAD-LOTW-ON-EXIT";
        // In the order of Options > LoTW "upload on exit" (0, 1, 2).
        public static readonly string[] LotwOnExitChoices = { "Do not upload", "Ask me first", "Always upload" };

        // COPY QSO (his request, 2026-12-02): which regular log this contest's log copies its new QSOs
        // into - the Log Manager's "Copy QSO to..." choice, kept with the contest so the next log for it
        // starts from the same answer. Stored as the target log's id ("0" = don't copy); its list of logs
        // is built when the window opens (MainWindow.ShowContestSettings), not here.
        public const string CopyGroup = "Copy QSO";
        public const string CopyTarget = "COPY-TARGET-LOG";

        // RADIO SETUP (his request, 2026-12-03, moved here from Options > General): the commands opening
        // this contest's log sends the radio on CAT (MainWindow.ApplyContestRadioSetup). The commands are
        // the radio's - the six FM ones and his own - kept once (ContestRadioCommands); WHICH of them this
        // contest sends is ticked in Radio Commands, opened from here. For every contest. Never ticked for
        // a contest = the old rule: the six for the one contest the old Options window had picked (Sukkot).
        // RadioSetup: the on/off tick beside the Radio Commands button (CheckKey).
        // BAND and MODE (his request, 2026-12-03), for every contest: the band the radio goes to when the
        // log opens - picked from the contest's own bands, never typed ("he may mistype it") - and the
        // mode. The frequency is the band's own in Options > Radio Control Panel (the band plan), for
        // that mode. One band: it is offered at once; several: a list, "Leave as is" first. Mode starts
        // on SSB when the contest has it. Both lists are built per contest when the window opens
        // (MainWindow.ShowContestSettings). Never saved = the old rule: band untouched, the contest's mode.
        public const string RadioGroup = "Radio Setup";
        public const string RadioBand = "RADIO-BAND";
        public const string RadioMode = "RADIO-MODE";
        public const string ModeAuto = "AUTO";
        public const string ModeLeave = "LEAVE";
        public const string RadioSetup = "RADIO-SETUP";
        public const string RadioCommands = "RADIO-COMMANDS";

        public static readonly IReadOnlyList<ContestSettingField> Fields = new List<ContestSettingField>
        {
            new ContestSettingField(WinCluster,    "Cluster",             ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinRadioPanel,  "Radio Control Panel", ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinCwKeyer,     "CW Keyer",            ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinCwDecoder,   "CW Decoder",          ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinRttyDecoder, "RTTY Decoder",        ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinMap,         "Map",                 ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinMatrix,      "Matrix",              ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(UpEqsl,       "Upload each QSO to eQSL",     ContestSettingInput.CheckBox, "false", group: ServiceGroup),
            new ContestSettingField(UpQrz,        "Upload each QSO to QRZ",      ContestSettingInput.CheckBox, "false", group: ServiceGroup),
            new ContestSettingField(UpClublog,    "Upload each QSO to Club Log", ContestSettingInput.CheckBox, "false", group: ServiceGroup),
            new ContestSettingField(UpLotwOnExit, "LoTW, when HolyLogger closes", ContestSettingInput.Choice, LotwOnExitChoices[0],
                choices: LotwOnExitChoices, group: ServiceGroup),
            new ContestSettingField(CopyTarget, "Copy new QSOs into", ContestSettingInput.Choice, "0", group: CopyGroup),
            new ContestSettingField(RadioBand, "Band", ContestSettingInput.Choice, ModeLeave, group: RadioGroup, column: 1),
            new ContestSettingField(RadioMode, "Mode", ContestSettingInput.Choice, ModeAuto, group: RadioGroup, column: 1),
            // The on/off tick sits to the left of the button (his call, 2026-12-03): ticked, the commands
            // ticked in Radio Commands go to the radio when the log opens; unticked, none do (their
            // ticks are kept).
            new ContestSettingField(RadioCommands, "Special radio commands", ContestSettingInput.Button, "Choose…",
                hint: "When ticked, the chosen commands go to the radio when the log opens.",
                group: RadioGroup, column: 1, checkKey: RadioSetup),
        };

        // The settings this contest uses (an empty list means the window is not shown at all).
        public static List<ContestSettingField> For(Contest contest)
        {
            var list = new List<ContestSettingField>();
            foreach (var f in Fields)
            {
                bool applies = true;
                try { applies = f.AppliesTo == null || f.AppliesTo(contest); }
                catch (Exception swallowed) { Log.Swallow(swallowed); applies = false; }
                if (applies) list.Add(f);
            }
            return list;
        }

        public static ContestSettingField Find(string key) =>
            Fields.FirstOrDefault(f => string.Equals(f.Key, key, StringComparison.OrdinalIgnoreCase));
    }

    // Saved in one setting (Settings.ContestSettingsStore) as JSON: { contestId: { key: value } }.
    // Values are strings; a CheckBox is "true"/"false".
    public static class ContestSettingsStore
    {
        private static Dictionary<string, Dictionary<string, string>> ReadAll()
        {
            try
            {
                string json = Properties.Settings.Default.ContestSettingsStore;
                if (!string.IsNullOrWhiteSpace(json))
                    return JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(json)
                           ?? new Dictionary<string, Dictionary<string, string>>();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }   // corrupt blob -> start fresh
            return new Dictionary<string, Dictionary<string, string>>();
        }

        // True once settings were saved for this contest - the window then says "last time's settings".
        public static bool HasSaved(string contestId)
        {
            if (string.IsNullOrWhiteSpace(contestId)) return false;
            return ReadAll().TryGetValue(contestId, out var vals) && vals != null && vals.Count > 0;
        }

        // The contest's values: each catalog field's default, then whatever was saved for it.
        public static Dictionary<string, string> Load(string contestId)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in ContestSettingsCatalog.Fields) result[f.Key] = f.Default;
            if (!string.IsNullOrWhiteSpace(contestId) && ReadAll().TryGetValue(contestId, out var saved) && saved != null)
                foreach (var kv in saved) result[kv.Key] = kv.Value ?? string.Empty;
            return result;
        }

        // Saves the given values for the contest. Keys not given are kept as they were, so a setting
        // that applies to only some contests is never wiped by a window that did not show it.
        public static void Save(string contestId, IDictionary<string, string> values)
        {
            if (string.IsNullOrWhiteSpace(contestId) || values == null) return;
            var all = ReadAll();
            if (!all.TryGetValue(contestId, out var vals) || vals == null)
            {
                vals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                all[contestId] = vals;
            }
            foreach (var kv in values) vals[kv.Key] = (kv.Value ?? string.Empty).Trim();

            Properties.Settings.Default.ContestSettingsStore = JsonConvert.SerializeObject(all);
            try { Properties.Settings.Default.Save(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // Only what was SAVED for the contest - no default. False when the contest never saved this key
        // (e.g. its settings were saved before the key existed).
        public static bool TryGetSaved(string contestId, string key, out string value)
        {
            value = null;
            if (string.IsNullOrWhiteSpace(contestId) || string.IsNullOrEmpty(key)) return false;
            if (!ReadAll().TryGetValue(contestId, out var saved) || saved == null) return false;
            foreach (var kv in saved)
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) { value = kv.Value ?? string.Empty; return true; }
            return false;
        }

        // READING A SETTING. contestId null = the active contest.
        public static string Get(string key, string contestId = null)
        {
            string id = contestId ?? ContestService.Active?.Id;
            Load(id).TryGetValue(key ?? string.Empty, out string v);
            return v ?? string.Empty;
        }

        public static bool GetBool(string key, string contestId = null) =>
            string.Equals(Get(key, contestId), "true", StringComparison.OrdinalIgnoreCase);

        public static int GetInt(string key, int fallback = 0, string contestId = null) =>
            int.TryParse(Get(key, contestId), out int n) ? n : fallback;
    }
}

namespace HolyLogger.Contests
{
    // THE AUTOMATIC UPLOADS, as they stand NOW: the open contest log's Logging Service choices when it
    // has them, Options when not (a regular log, a contest whose settings were never saved, or saved
    // before these choices existed). Only the on/off switch is decided here - a service still needs its
    // account set up in Options to send anything.
    public static class ContestUploads
    {
        private static bool TryContest(string key, out string value)
        {
            value = null;
            var c = ContestService.Active;
            return c != null && ContestSettingsStore.TryGetSaved(c.Id, key, out value) && !string.IsNullOrWhiteSpace(value);
        }

        private static bool Bool(string key, bool options) =>
            TryContest(key, out string v) ? string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) : options;

        public static bool EqslAuto => Bool(ContestSettingsCatalog.UpEqsl, Properties.Settings.Default.EqslAutoUpload);
        public static bool QrzAuto => Bool(ContestSettingsCatalog.UpQrz, Properties.Settings.Default.qrz_logbook_auto_push);
        public static bool ClublogAuto => Bool(ContestSettingsCatalog.UpClublog, Properties.Settings.Default.ClublogAutoUpload);

        // 0 = do not upload, 1 = ask, 2 = always - as Options > LoTW.
        public static int LotwOnExitMode
        {
            get
            {
                if (TryContest(ContestSettingsCatalog.UpLotwOnExit, out string v))
                {
                    int i = Array.IndexOf(ContestSettingsCatalog.LotwOnExitChoices, v.Trim());
                    if (i >= 0) return i;
                }
                return Properties.Settings.Default.LotwUploadOnExitMode;
            }
        }

        // What Options has now, as the window's values - the starting point the first time.
        public static string OptionsValue(string key)
        {
            var s = Properties.Settings.Default;
            switch (key)
            {
                case ContestSettingsCatalog.UpEqsl:    return s.EqslAutoUpload ? "true" : "false";
                case ContestSettingsCatalog.UpQrz:     return s.qrz_logbook_auto_push ? "true" : "false";
                case ContestSettingsCatalog.UpClublog: return s.ClublogAutoUpload ? "true" : "false";
                case ContestSettingsCatalog.UpLotwOnExit:
                    int m = s.LotwUploadOnExitMode;
                    return m >= 0 && m < ContestSettingsCatalog.LotwOnExitChoices.Length
                        ? ContestSettingsCatalog.LotwOnExitChoices[m] : ContestSettingsCatalog.LotwOnExitChoices[0];
            }
            return null;
        }

        public static readonly string[] Keys =
        {
            ContestSettingsCatalog.UpEqsl, ContestSettingsCatalog.UpQrz,
            ContestSettingsCatalog.UpClublog, ContestSettingsCatalog.UpLotwOnExit
        };
    }
}
