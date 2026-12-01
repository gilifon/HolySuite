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

    public enum ContestSettingInput { Text, Number, Choice, CheckBox }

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

        public ContestSettingField(string key, string label, ContestSettingInput input,
            string defaultValue = "", IEnumerable<string> choices = null, string hint = null,
            Func<Contest, bool> appliesTo = null, string group = null)
        {
            Group = group;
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

        public static readonly IReadOnlyList<ContestSettingField> Fields = new List<ContestSettingField>
        {
            new ContestSettingField(WinCluster,     "Cluster",             ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinRadioPanel,  "Radio Control Panel", ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinCwKeyer,     "CW Keyer",            ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinCwDecoder,   "CW Decoder",          ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinRttyDecoder, "RTTY Decoder",        ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinMap,         "Map",                 ContestSettingInput.CheckBox, "false", group: WindowsGroup),
            new ContestSettingField(WinMatrix,      "Matrix",              ContestSettingInput.CheckBox, "false", group: WindowsGroup),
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
