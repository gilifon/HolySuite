using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;

namespace HolyLogger
{
    // THE eQSL eAWARDS, AS RULES A LOG CAN BE CHECKED AGAINST (his request, 2026-12-08: "build a eQSL
    // folder and do it exactly in the same layout that you did for lotw").
    //
    // EVERY RULE HERE IS FROM eqsl.cc's OWN RULE PAGES (his rule, 2026-12-08: "every single certificate
    // shall be backed up with rules that were checked in official publication"), read 2026-12-08:
    // eDX100Rules.cfm, eDXRules.cfm, eWASRules.cfm, eWACRules.cfm, eWAZRules.cfm (the eZ40 award).
    // - Proof of contact is an eQSL RECEIVED from a station with Authenticity Guaranteed (AG). An eQSL
    //   from a station without AG does not count. The AG stations are eQSL's public list
    //   (DownloadedFiles/AGMemberList.txt, see EqslAgList).
    // - Who can apply: eDX100, eDX, eWAS, eWAC - Bronze or Silver members with AG, or Platinum or Gold
    //   members. eZ40 (the eWAZ page) - Bronze or Silver with AG, or Gold. The log cannot tell, so the
    //   report says it in one line.
    // - Any date. No Internet-linked QSOs (EchoLink, IRLP...). Satellites and repeaters are allowed.
    //   eDX also leaves out WSPR ("it is not possible to determine whether ... WSPR is a one-way beacon").
    // - eDX100: 100 countries, more certificates every 25. eDX: 25 to 100, every 25.
    // - eWAS: all 50 states; MD or DC, not both. eWAC: any 6 continents, and an extra certificate for
    //   all 7; Italy is always Europe, the Maldives always Asia, Turkey Europe for TA1 and Asia for the
    //   rest. eZ40: all 40 CQ zones.
    // - THE ENDORSEMENTS (eDX100 CW, eWAS 20m ...) are NOT listed: the pages name them but never say what
    //   one takes (his decision, 2026-12-08: no certificate without a published rule).
    // - Nothing on these pages shuts out 60 m, so it counts.
    //
    // Pure logic, like ArrlCertificates: the Statistics window fills the CertQso list.
    public static class EqslCertificates
    {
        public const string Provider = "eQSL";

        // ---- continents and zones ----

        private static readonly string[] ContinentCodes = { "AF", "AN", "AS", "EU", "NA", "OC", "SA" };
        private static readonly string[] ContinentNames = { "Africa", "Antarctica", "Asia", "Europe", "North America", "Oceania", "South America" };
        public const int ContinentCount = 7;
        public const int ZoneCount = 40;

        public static int ContinentIndexOf(string code)
        {
            string c = (code ?? "").Trim().ToUpperInvariant();
            int i = Array.IndexOf(ContinentCodes, c);
            return i < 0 ? 0 : i + 1;
        }

        public static string ContinentCode(int index) => index >= 1 && index <= ContinentCodes.Length ? ContinentCodes[index - 1] : "";
        public static string ContinentName(int index) => index >= 1 && index <= ContinentCodes.Length ? ContinentNames[index - 1] : "";
        public static string ZoneName(int zone) => "Zone " + zone;

        // The continent eWAC counts a QSO for: the log's own, with eQSL's three fixed cases (eWAC rule 16).
        public static string WacContinent(string logged, string countryName, string call)
        {
            string n = (countryName ?? "").Trim();
            if (n.Equals("Italy", StringComparison.OrdinalIgnoreCase)) return "EU";
            if (n.Equals("Maldives", StringComparison.OrdinalIgnoreCase)) return "AS";
            if (n.IndexOf("Turkey", StringComparison.OrdinalIgnoreCase) >= 0)
                return (call ?? "").Trim().StartsWith("TA1", StringComparison.OrdinalIgnoreCase) ? "EU" : "AS";
            return (logged ?? "").Trim().ToUpperInvariant();
        }

        // ---- the certificate list ----

        private sealed class Spec
        {
            public string Id, Name, ListName, Family, FamilyTitle, Rule, ApplyNote;
            public CertUnit Unit;
            public int Needed;
            public bool NoWspr;
        }

        private const string Proof = " Confirmed by eQSL, from stations with Authenticity Guaranteed. Any date.";
        private const string ApplyMost = "To apply you need eQSL Bronze or Silver with Authenticity Guaranteed, or eQSL Platinum or Gold.";
        private const string ApplyZ40 = "To apply you need eQSL Bronze or Silver with Authenticity Guaranteed, or eQSL Gold.";

        private static List<Spec> Specs()
        {
            const string noDeleted = " Deleted countries do not count.";
            return new List<Spec>
            {
                new Spec { Id = "EQSL-EDX100", Name = "eDX100", Family = "eDX100", FamilyTitle = "eDX100 - 100 countries",
                           Unit = CertUnit.Country, Needed = 100, ApplyNote = ApplyMost,
                           Rule = "100 countries confirmed, any mode, then a new certificate every 25 more." + noDeleted + Proof },
                new Spec { Id = "EQSL-EDX", Name = "eDX", ListName = "eDX (25 countries)", Family = "eDX", FamilyTitle = "eDX - 25 to 100",
                           Unit = CertUnit.Country, Needed = 25, NoWspr = true, ApplyNote = ApplyMost,
                           Rule = "25 countries confirmed, any mode, then a new certificate every 25 up to 100. No WSPR." + noDeleted + Proof },
                new Spec { Id = "EQSL-EWAS", Name = "eWAS", Family = "eWAS", FamilyTitle = "eWAS - All 50 States",
                           Unit = CertUnit.State, Needed = 50, ApplyNote = ApplyMost,
                           Rule = "All 50 states confirmed, any mode. MD or DC counts, not both." + Proof },
                new Spec { Id = "EQSL-EWAC", Name = "eWAC", ListName = "eWAC (6 continents)", Family = "eWAC", FamilyTitle = "eWAC - All Continents",
                           Unit = CertUnit.Continent, Needed = 6, ApplyNote = ApplyMost,
                           Rule = "Any 6 continents confirmed, any mode." + Proof },
                new Spec { Id = "EQSL-EWAC-ALL7", Name = "eWAC all 7 continents", ListName = "All 7, with Antarctica", Family = "eWAC",
                           FamilyTitle = "eWAC - All Continents", Unit = CertUnit.Continent, Needed = 7, ApplyNote = ApplyMost,
                           Rule = "All 7 continents confirmed, Antarctica too, any mode." + Proof },
                new Spec { Id = "EQSL-EZ40", Name = "eZ40", Family = "eZ40", FamilyTitle = "eZ40 - 40 CQ Zones",
                           Unit = CertUnit.Zone, Needed = 40, ApplyNote = ApplyZ40,
                           Rule = "All 40 CQ zones confirmed, any mode." + Proof },
            };
        }

        // agKnown: false when eQSL's AG list has never been downloaded - every eQSL then counts, and
        // the report says so.
        public static List<CertResult> Evaluate(IEnumerable<CertQso> qsos, string homeName, bool agKnown)
        {
            var all = (qsos ?? Enumerable.Empty<CertQso>()).Where(q => q != null).ToList();
            return Specs().Select(s => Evaluate(s, all, homeName, agKnown)).ToList();
        }

        private static CertResult Evaluate(Spec s, List<CertQso> qsos, string homeName, bool agKnown)
        {
            var r = new CertResult
            {
                Id = s.Id, Name = s.Name, ListName = s.ListName ?? s.Name, Rule = s.Rule, Family = s.Family, FamilyTitle = s.FamilyTitle,
                Provider = Provider, Unit = s.Unit, AgKnown = agKnown, ApplyNote = s.ApplyNote,
                TakesDeleted = false,
            };
            var part = new CertPart
            {
                Label = s.Name, Needed = s.Needed, SixtyCounts = true,
            };
            r.Parts.Add(part);
            int abroad = 0, internet = 0, wspr = 0, notAg = 0;
            var notAgUnits = new HashSet<int>();

            foreach (var q in qsos)
            {
                int unit = r.UnitOf(q);
                if (unit == 0) continue;
                if (q.CountryGone) continue;
                if (s.Unit == CertUnit.Country && q.DeletedEntity) continue;   // a country no longer on the list
                if (q.Band == null && !q.Satellite) continue;   // no band at all
                if (q.Internet) { internet++; continue; }
                if (s.NoWspr && string.Equals((q.Mode ?? "").Trim(), "WSPR", StringComparison.OrdinalIgnoreCase)) { wspr++; continue; }
                if (!q.FromHome) { abroad++; continue; }

                bool confirmed = q.Eqsl && q.Ag;
                if (q.Eqsl && !q.Ag) { notAg++; notAgUnits.Add(unit); }
                part.Qsos[unit] = part.QsosOf(unit) + 1;
                part.CountedList.Add(q);
                if (confirmed)
                {
                    part.ConfirmedQsos[unit] = part.ConfirmedQsosOf(unit) + 1;
                    // The report's confirmed column reads these (named for LoTW, the first provider).
                    part.ByLotwOrArrl.Add(unit);
                    part.LotwQsos[unit] = part.LotwQsosOf(unit) + 1;
                    part.LotwList.Add(q);
                    part.Confirmed.Add(unit);
                    part.ConfirmedList.Add(q);
                }
                else part.WorkedNotConfirmed.Add(unit);
            }
            part.WorkedNotConfirmed.ExceptWith(part.Confirmed);
            notAgUnits.ExceptWith(part.Confirmed);
            r.NotAgUnits = notAgUnits.Count;
            r.Qualifies = part.Done;

            string place = s.Unit == CertUnit.State ? "one state" : string.IsNullOrEmpty(homeName) ? "one country" : homeName;
            if (abroad > 0) r.Notes.Add(Qsos(abroad) + " made from another country " + DoNot(abroad) + " count. All QSOs must be made from " + place + ".");
            if (internet > 0) r.Notes.Add(Qsos(internet) + " over the Internet " + DoNot(internet) + " count.");
            if (wspr > 0) r.Notes.Add(Qsos(wspr) + " in WSPR " + DoNot(wspr) + " count.");
            if (notAg > 0) r.Notes.Add(Qsos(notAg) + " confirmed on eQSL by stations without Authenticity Guaranteed " + DoNot(notAg) + " count.");
            return r;
        }

        private static string Qsos(int n) => n == 1 ? "1 QSO" : n.ToString("N0") + " QSOs";
        private static string DoNot(int n) => n == 1 ? "does not" : "do not";
    }

    // eQSL'S LIST OF STATIONS WITH AUTHENTICITY GUARANTEED. A public file, one callsign a line (about
    // 200,000 lines, 1.6 MB), kept beside the settings and fetched again when a week old. Nothing about
    // the user is sent: it is a plain download of a public file.
    public static class EqslAgList
    {
        private const string Url = "https://www.eqsl.cc/qslcard/DownloadedFiles/AGMemberList.txt";
        private const int OldDays = 7;
        private static readonly object Gate = new object();
        private static HashSet<string> _calls;
        private static DateTime _loadedStamp;

        private static string FilePath
            => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "4Z1KD", "HolyLogger", "eqsl_ag_members.txt");

        public static bool IsOld
        {
            get
            {
                try { var f = new FileInfo(FilePath); return !f.Exists || (DateTime.UtcNow - f.LastWriteTimeUtc).TotalDays > OldDays; }
                catch (Exception swallowed) { Log.Swallow(swallowed); return true; }
            }
        }

        // The list, or null when it was never downloaded.
        public static HashSet<string> Load()
        {
            try
            {
                var f = new FileInfo(FilePath);
                if (!f.Exists) return null;
                lock (Gate)
                {
                    if (_calls != null && _loadedStamp == f.LastWriteTimeUtc) return _calls;
                    var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool first = true;
                    foreach (string line in File.ReadLines(f.FullName))
                    {
                        if (first) { first = false; if (line.StartsWith("List of AG", StringComparison.OrdinalIgnoreCase)) continue; }
                        string c = line.Trim();
                        if (c.Length > 0) set.Add(c);
                    }
                    if (set.Count == 0) return null;
                    _calls = set;
                    _loadedStamp = f.LastWriteTimeUtc;
                    return set;
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // Downloads the list (off the UI thread). True when a new list was saved.
        public static Task<bool> RefreshAsync()
        {
            return Task.Run(() =>
            {
                try
                {
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                    string text;
                    using (var web = new WebClient()) text = web.DownloadString(Url);
                    // A real list starts with its title line and holds many thousands of calls; an
                    // error page does not, and must not replace a good list.
                    if (text == null || !text.StartsWith("List of AG", StringComparison.OrdinalIgnoreCase) || text.Length < 100000) return false;
                    string path = FilePath;
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    string tmp = path + ".tmp";
                    File.WriteAllText(tmp, text);
                    if (File.Exists(path)) File.Delete(path);
                    File.Move(tmp, path);
                    return true;
                }
                catch (Exception ex) { Log.Warn("eQSL AG list: download failed: " + ex.Message); return false; }
            });
        }
    }
}
