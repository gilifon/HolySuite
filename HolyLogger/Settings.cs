using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Configuration;
using System.IO;
using System.Linq;
using System.Xml;
using Newtonsoft.Json;

namespace HolyLogger.Properties {


    // This class allows you to handle specific events on the settings class:
    //  The SettingChanging event is raised before a setting's value is changed.
    //  The PropertyChanged event is raised after a setting's value is changed.
    //  The SettingsLoaded event is raised after the setting values are loaded.
    //  The SettingsSaving event is raised before the setting values are saved.
    //
    // ONE SETTINGS FILE FOR EVERY COPY OF HOLYLOGGER - see SharedSettingsProvider below.
    [SettingsProvider(typeof(HolyLogger.SharedSettingsProvider))]
    public sealed partial class Settings {
        
        public Settings() {
            // // To add event handlers for saving and changing settings, uncomment the lines below:
            //
            // this.SettingChanging += this.SettingChangingEventHandler;
            //
            // this.SettingsSaving += this.SettingsSavingEventHandler;
            //
        }
        
        private void SettingChangingEventHandler(object sender, System.Configuration.SettingChangingEventArgs e) {
            // Add code to handle the SettingChangingEvent event here.
        }
        
        private void SettingsSavingEventHandler(object sender, System.ComponentModel.CancelEventArgs e) {
            // Add code to handle the SettingsSaving event here.
        }
    }
}

namespace HolyLogger
{
    // ── ONE SETTINGS FILE FOR EVERY COPY OF HOLYLOGGER (his request, 2026-12-05) ───────────────────────
    //
    // .NET keeps settings in a user.config per program LOCATION and per VERSION. So the copy Visual Studio
    // builds and the installed copy each had their own settings: he switched two cluster sounds off in one,
    // the other still had them on, and after the upgrade it rang - it looked as if the upgrade had ignored
    // his settings. Every copy now reads and writes ONE file, settings.json, beside the log
    // (%LOCALAPPDATA%\4Z1KD\HolyLogger). It is not tied to a version either, so an upgrade has nothing to
    // carry over.
    //
    // THE FIRST START with no settings.json yet fills it from the NEWEST user.config any HolyLogger copy has
    // left - the settings the operator used last - so nothing he set is lost.
    //
    // NOT SHARED: UpdateSettings, the once-per-new-version flag that drives Settings.Upgrade and the
    // settings forced back to default on a new version. It is kept per program location and version, inside
    // the same file, so that still happens once for each new version, as before.
    //
    // Anything that is not HolyLogger.exe itself (the automated tests, the UI sim, tools) keeps the stock
    // per-program user.config, exactly as before, so a test can never touch the operator's real settings.
    public sealed class SharedSettingsProvider : SettingsProvider, IApplicationSettingsProvider
    {
        public static readonly bool IsShared = IsHolyLoggerItself();

        private const string PerCopyFlag = "UpdateSettings";
        private static readonly object Gate = new object();
        private readonly LocalFileSettingsProvider _stock = new LocalFileSettingsProvider();
        private string _appName;

        public override string ApplicationName
        {
            get { return _appName; }
            set { _appName = value; _stock.ApplicationName = value; }
        }

        public override void Initialize(string name, NameValueCollection config)
        {
            base.Initialize(string.IsNullOrEmpty(name) ? "SharedSettingsProvider" : name, config);
            _stock.Initialize(null, config);
        }

        public static string FolderPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                    "4Z1KD", "HolyLogger");
            }
        }

        public static string FilePath { get { return Path.Combine(FolderPath, "settings.json"); } }

        private static bool IsHolyLoggerItself()
        {
            try
            {
                var entry = System.Reflection.Assembly.GetEntryAssembly();
                return entry != null && entry == typeof(SharedSettingsProvider).Assembly;
            }
            catch { return false; }
        }

        // A SETTING NOT IN THE FILE YET GETS ITS DEFAULT AS TEXT, as the stock provider gives it.
        //
        // It was left with no text at all. The value still read as the default, but a bool, number or
        // date that was never changed then had NO text form - so the next save wrote "" into
        // settings.json, and a profile saved from it held "" too: at every start "my regular" hit
        // "is not a valid value for Boolean" ten times and skipped those settings (2026-12-07:
        // TopmostCwDecoder, the Split ranges, ClusterAlertDxpedition...). A "" already stored for a
        // setting that is not text is read as "not there", so those files mend themselves.
        internal static string StoredOrDefault(SettingsProperty prop, string stored)
        {
            if (stored != null && (stored.Length > 0 || prop.PropertyType == typeof(string))) return stored;
            return prop.DefaultValue as string ?? string.Empty;
        }

        // The text a value is saved as. Never "" for a setting that is not text: the value itself is
        // turned into text instead (see StoredOrDefault).
        internal static string SerializedText(SettingsPropertyValue value)
        {
            object serialized = value.SerializedValue;
            string text = serialized == null ? string.Empty : serialized.ToString();
            if (text.Length > 0 || value.Property.PropertyType == typeof(string)) return text;
            try
            {
                object v = value.PropertyValue;
                var conv = System.ComponentModel.TypeDescriptor.GetConverter(value.Property.PropertyType);
                if (v != null && conv.CanConvertFrom(typeof(string)))   // bool, int, double, DateTime...
                    return conv.ConvertToInvariantString(v) ?? string.Empty;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return value.Property.DefaultValue as string ?? string.Empty;
        }

        // The per-copy flag is stored under a name that carries this copy's location and version.
        private static string KeyFor(string name)
        {
            if (!string.Equals(name, PerCopyFlag, StringComparison.Ordinal)) return name;
            string where = "";
            try { where = typeof(SharedSettingsProvider).Assembly.Location.ToLowerInvariant(); } catch { }
            string version = typeof(SharedSettingsProvider).Assembly.GetName().Version.ToString();
            return PerCopyFlag + "|" + where + "|" + version;
        }

        public override SettingsPropertyValueCollection GetPropertyValues(SettingsContext context, SettingsPropertyCollection collection)
        {
            if (!IsShared) return _stock.GetPropertyValues(context, collection);

            Dictionary<string, string> stored;
            lock (Gate) stored = ReadFile();

            var result = new SettingsPropertyValueCollection();
            foreach (SettingsProperty prop in collection)
            {
                var value = new SettingsPropertyValue(prop);
                string text;
                stored.TryGetValue(KeyFor(prop.Name), out text);
                value.SerializedValue = StoredOrDefault(prop, text);
                value.IsDirty = false;
                result.Add(value);
            }
            return result;
        }

        public override void SetPropertyValues(SettingsContext context, SettingsPropertyValueCollection collection)
        {
            if (!IsShared) { _stock.SetPropertyValues(context, collection); return; }

            lock (Gate)
            {
                // Read first and only overwrite what this copy knows: a newer copy may have settings this
                // one has never heard of, and they must survive a save made by the older one.
                var stored = ReadFile();
                foreach (SettingsPropertyValue value in collection)
                {
                    stored[KeyFor(value.Name)] = SerializedText(value);
                    value.IsDirty = false;
                }
                WriteFile(stored);
            }
        }

        // The file has no versions, so there is nothing to bring forward.
        public void Upgrade(SettingsContext context, SettingsPropertyCollection properties)
        {
            if (!IsShared) _stock.Upgrade(context, properties);
        }

        public void Reset(SettingsContext context)
        {
            if (!IsShared) { _stock.Reset(context); return; }
            lock (Gate)
            {
                var stored = ReadFile();
                var keep = stored.Where(p => p.Key.StartsWith(PerCopyFlag + "|", StringComparison.Ordinal))
                                 .ToDictionary(p => p.Key, p => p.Value);
                WriteFile(keep);
            }
        }

        public SettingsPropertyValue GetPreviousVersion(SettingsContext context, SettingsProperty property)
        {
            if (!IsShared) return _stock.GetPreviousVersion(context, property);
            var value = new SettingsPropertyValue(property);
            lock (Gate)
            {
                string text;
                if (ReadFile().TryGetValue(KeyFor(property.Name), out text)) value.SerializedValue = text;
            }
            value.IsDirty = false;
            return value;
        }

        // ── the file ──────────────────────────────────────────────────────────────────────────────

        private static Dictionary<string, string> ReadFile()
        {
            var fromFile = TryRead(FilePath) ?? TryRead(FilePath + ".bak");
            if (fromFile != null) return fromFile;
            return SeedFromNewestUserConfig();
        }

        private static Dictionary<string, string> TryRead(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var map = JsonConvert.DeserializeObject<Dictionary<string, string>>(File.ReadAllText(path));
                return map == null ? null : new Dictionary<string, string>(map, StringComparer.Ordinal);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Written beside, then swapped in, with the previous file kept as settings.json.bak - a crash in the
        // middle of a save never leaves a half-written settings file.
        private static void WriteFile(Dictionary<string, string> map)
        {
            try
            {
                Directory.CreateDirectory(FolderPath);
                string tmp = FilePath + ".tmp";
                var sorted = new SortedDictionary<string, string>(map, StringComparer.Ordinal);
                File.WriteAllText(tmp, JsonConvert.SerializeObject(sorted, Newtonsoft.Json.Formatting.Indented));
                if (File.Exists(FilePath))
                {
                    try { File.Replace(tmp, FilePath, FilePath + ".bak"); }
                    catch (IOException)
                    {
                        File.Copy(FilePath, FilePath + ".bak", true);
                        File.Copy(tmp, FilePath, true);
                        File.Delete(tmp);
                    }
                }
                else File.Move(tmp, FilePath);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The newest user.config of any HolyLogger copy (every location, every version) - what the operator
        // used last. Only HolyLogger.exe_* folders: test hosts and tools keep theirs elsewhere.
        private static Dictionary<string, string> SeedFromNewestUserConfig()
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                string company = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "4Z1KD");
                if (!Directory.Exists(company)) return map;

                FileInfo newest = null;
                foreach (string dir in Directory.GetDirectories(company, "HolyLogger.exe_*"))
                {
                    foreach (string file in Directory.GetFiles(dir, "user.config", SearchOption.AllDirectories))
                    {
                        var info = new FileInfo(file);
                        if (newest == null || info.LastWriteTimeUtc > newest.LastWriteTimeUtc) newest = info;
                    }
                }
                if (newest == null) return map;

                var doc = new XmlDocument();
                doc.Load(newest.FullName);
                var nodes = doc.SelectNodes("/configuration/userSettings/HolyLogger.Properties.Settings/setting");
                if (nodes == null) return map;
                foreach (XmlElement setting in nodes.OfType<XmlElement>())
                {
                    string name = setting.GetAttribute("name");
                    if (string.IsNullOrEmpty(name) || name == PerCopyFlag) continue;
                    var valueNode = setting["value"];
                    if (valueNode == null) continue;
                    map[name] = string.Equals(setting.GetAttribute("serializeAs"), "Xml", StringComparison.OrdinalIgnoreCase)
                        ? valueNode.InnerXml
                        : valueNode.InnerText;
                }
                Log.Warn("SETTINGS: settings.json started from " + newest.FullName + " (" + map.Count + " settings)");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return map;
        }
    }
}
