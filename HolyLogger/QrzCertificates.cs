using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace HolyLogger
{
    // THE QRZ OPERATING AWARDS, AS RULES A LOG CAN BE CHECKED AGAINST (his request, 2026-12-08: "make
    // sure to have their rules as a must").
    //
    // EVERY RULE HERE IS FROM QRZ's OWN RULES PAGE, qrz.com/page/qrz-operating-awards ("QRZ Operating
    // Awards Rules & Criteria"), read 2026-12-08, and the award list on qrz.com/awards.
    // - Proof of contact: confirmed by the QRZ Logbook. "Paper QSL cards ... will not be accepted."
    // - "Transmissions that use a relay or repeater or an Internet link may not be used" - so no
    //   repeater, no Internet, and (his rule, 2026-12-08: where a rule is unclear, the stricter reading)
    //   no satellite: a satellite is a relay, and no QRZ award allows one.
    // - Contacts "commencing after November 15, 1945".
    // - Land stations only: not from aircraft; from ships only within 12 miles of shore, which a log
    //   cannot tell - so (stricter) no /MM or /AM.
    // - Where the QSOs are made from: DX World and Master of Radio Communications "must be made from
    //   within a single country"; World Continents "within a single continent" and the United States
    //   award "within a single US state" - read (stricter) as one country, as is the Counties award
    //   ("should preferably originate within a 50 mile radius" asks nothing for sure). Grid Squared:
    //   "must be made from within a single grid square and originate within a 50 mile radius" - the
    //   same check as ARRL WAS rule 4 (35 km round the most used My Locator), and in that square.
    // - DX World: 100 DXCC countries; the page does not say deleted ones count (Master of Radio
    //   Communications says they do) - so (stricter) they do not.
    // - Master of Radio Communications: credits, one per country per band, of one continent: Africa 76,
    //   Asia 54, Europe 66, North America 49, Oceania 60, South America 30. Deleted countries count.
    //   The UN and ITU "bonus" is named but its size is not - it is not counted.
    // - Continents are the ARRL's WAC_Continents.txt (arrl.org/files/file/DXCC/WAC_Continents.txt,
    //   read 2026-12-08, 401 entities). It gives the Maldives AS/AF and Turkey EU/AS, and has no Kosovo
    //   (it is from before 2018): those count for no continent award (stricter).
    // - United States: all 50 states; DC counts as Maryland. Counties: 100, then 250 ... 3000; a parish
    //   or borough is a county. 250th Anniversary: 250 US stations in 2026 (00:00 UTC 1 January to
    //   00:00 UTC 31 December), a station once per band, DXCC 291, 6, 110, 9, 103, 202 and 285.
    // - World Radio Friendship 25 QSOs, 30 Years of QRZ 30 QSOs, any confirmed QSOs.
    // - 12 Days of QRZ: a confirmed QSO on 12 different days of one winter, the editions the page
    //   dates (2022 to 2025). The 2026 one is listed but has no dates yet, so it is left out.
    //
    // Pure logic, like ArrlCertificates: the Statistics window fills the CertQso list.
    public static class QrzCertificates
    {
        public const string Provider = "QRZ";
        private const string After = "19451115";

        // ---- the ARRL's continents (WAC_Continents.txt) ----

        private const string ContinentText = ""
            + "1:NA,2:AS,3:AS,4:AF,5:EU,6:NA,7:EU,8:AF,9:OC,10:AF,11:AS,12:NA,13:AN,14:AS,15:AS,16:OC,17:NA,18:AS,"
            + "19:NA,20:OC,21:EU,22:OC,23:AF,24:AF,25:OC,26:AF,27:EU,28:NA,29:AF,30:OC,31:OC,32:AF,33:AF,34:OC,"
            + "35:OC,36:NA,37:NA,38:OC,39:AF,40:EU,41:AF,42:AS,43:NA,44:AF,45:EU,46:OC,47:SA,48:OC,49:AF,50:NA,"
            + "51:AF,52:EU,53:AF,54:EU,55:AF,56:SA,57:AF,58:AS,59:AF,60:NA,61:EU,62:NA,63:SA,64:NA,65:NA,66:NA,"
            + "67:AS,68:AS,69:NA,70:NA,71:SA,72:NA,74:NA,75:AS,76:NA,77:NA,78:NA,79:NA,80:NA,81:EU,82:NA,84:NA,"
            + "85:SA,86:NA,88:NA,89:NA,90:SA,91:SA,93:AF,94:NA,95:NA,96:NA,97:NA,98:NA,99:AF,100:SA,101:AS,102:AF,"
            + "103:OC,104:SA,105:NA,106:EU,107:AF,108:SA,109:AF,110:OC,111:AF,112:SA,113:AF,114:EU,115:AF,116:SA,"
            + "117:EU,118:EU,119:OC,120:SA,122:EU,123:OC,124:AF,125:SA,126:EU,127:AS,128:EU,129:SA,130:AS,131:AF,"
            + "132:SA,133:OC,134:OC,135:AS,136:SA,137:AS,138:OC,139:AS,140:SA,141:SA,142:AS,143:AS,144:SA,145:EU,"
            + "146:EU,147:OC,148:SA,149:EU,150:OC,151:EU,152:AS,153:OC,154:AS,155:AS,157:OC,158:OC,159:AS/AF,"
            + "160:OC,161:SA,162:OC,163:OC,164:AS,165:AF,166:OC,167:EU,168:OC,169:AF,170:OC,171:OC,172:OC,173:OC,"
            + "174:OC,175:OC,176:OC,177:OC,178:OC,179:EU,180:EU,181:AF,182:NA,183:OC,184:OC,185:OC,186:NA,187:AF,"
            + "188:OC,189:OC,190:OC,191:OC,192:AS,193:AS,194:AS,195:AF,196:AS,197:OC,198:OC,199:AN,200:OC,201:AF,"
            + "202:NA,203:EU,204:NA,205:AF,206:EU,207:AF,208:AF,209:EU,210:EU,211:NA,212:EU,213:NA,214:EU,215:AS,"
            + "216:NA,217:SA,218:EU,219:AF,220:OC,221:EU,222:EU,223:EU,224:EU,225:EU,226:AS,227:EU,228:NA,229:EU,"
            + "230:EU,231:AS,232:AF,233:EU,234:OC,235:SA,236:EU,237:NA,238:SA,239:EU,240:SA,241:SA,242:EU,243:AS,"
            + "244:AF,245:EU,246:EU,247:AS,248:EU,249:NA,250:AF,251:EU,252:NA,253:SA,254:EU,255:NA,256:AF,257:EU,"
            + "258:OC,259:EU,260:EU,261:NA,262:AS,263:EU,264:AF,265:EU,266:EU,267:OC,268:AS,269:EU,270:OC,271:EU,"
            + "272:EU,273:SA,274:AF,275:EU,276:AF,277:NA,278:EU,279:EU,280:AS,281:EU,282:OC,283:AS,284:EU,285:NA,"
            + "286:AF,287:EU,288:EU,289:NA,291:NA,292:AS,293:AS,294:EU,295:EU,296:EU,297:OC,298:OC,299:AS,301:OC,"
            + "302:AF,303:OC,304:AS,305:AS,306:AS,307:AF,308:NA,309:AS,312:AS,315:AS,318:AS,321:AS,324:AS,327:OC,"
            + "330:AS,333:AS,336:AS,339:AS,342:AS,344:AS,345:OC,348:AS,354:AS,363:AS,369:AS,370:AS,372:AS,375:OC,"
            + "376:AS,378:AS,379:AF,381:AS,382:AF,384:AS,386:AS,387:AS,390:EU/AS,391:AS,400:AF,401:AF,402:AF,"
            + "404:AF,406:AF,408:AF,409:AF,410:AF,411:AF,412:AF,414:AF,416:AF,420:AF,422:AF,424:AF,428:AF,430:AF,"
            + "432:AF,434:AF,436:AF,438:AF,440:AF,442:AF,444:AF,446:AF,450:AF,452:AF,453:AF,454:AF,456:AF,458:AF,"
            + "460:OC,462:AF,464:AF,466:AF,468:AF,470:AF,474:AF,478:AF,480:AF,482:AF,483:AF,488:AF,489:OC,490:OC,"
            + "492:AS,493:AF,497:EU,499:EU,501:EU,502:EU,503:EU,504:EU,505:AS,506:AS,507:OC,508:OC,509:OC,510:AS,"
            + "511:OC,512:OC,513:OC,514:EU,515:OC,516:NA,517:SA,518:NA,519:NA,520:SA,521:AF";

        private static Dictionary<int, string> _continents;

        // The continent the ARRL list gives a DXCC country: AF AS EU NA OC SA AN. Null when the list
        // gives two (the Maldives, Turkey) or does not have it (Kosovo).
        public static string ArrlContinent(int entity)
        {
            if (_continents == null)
            {
                var d = new Dictionary<int, string>();
                foreach (string pair in ContinentText.Split(','))
                {
                    string[] kv = pair.Split(':');
                    if (kv.Length == 2 && int.TryParse(kv[0], out int code)) d[code] = kv[1];
                }
                _continents = d;
            }
            return _continents.TryGetValue(entity, out string c) && c.Length == 2 ? c : null;
        }

        // ---- the certificate list ----

        private enum Kind { Countries, Credits, Continents, States, Counties, UsStations, Grids, Qsos, Days }
        private enum From { Anywhere, Country, GridSquare }

        private sealed class Spec
        {
            public string Id, Name, ListName, Family, FamilyTitle, Rule;
            public Kind Kind;
            public From From;
            public int Needed;
            public string Continent;        // Credits: AF AS EU NA OC SA
            public string Start, End;       // yyyyMMdd, End not included; null = any date
        }

        private const string Proof = " Confirmed in the QRZ Logbook; paper QSLs do not count. No repeater, Internet or satellite QSOs.";
        public const string ApplyNote = "To apply: QRZ Logbook, Awards, Apply Now. You must be a QRZ member (free).";

        // The bands a credit award gets a column for, and any other band its QSOs are on.
        private static readonly string[] CreditBands = { "160", "80", "60", "40", "30", "20", "17", "15", "12", "10", "6", "4", "2", "70cm" };

        private static List<Spec> Specs()
        {
            const string oneCountry = " All QSOs made from one country.";
            var list = new List<Spec>
            {
                new Spec { Id = "QRZ-DXWA", Name = "DX World Award", Family = "DXWA", FamilyTitle = "DX World Award",
                           Kind = Kind.Countries, From = From.Country, Needed = 100,
                           Rule = "100 countries confirmed. Deleted countries do not count." + oneCountry + Proof },
            };
            foreach (var (code, name, needed) in new[] { ("AF", "Africa", 76), ("AS", "Asia", 54), ("EU", "Europe", 66),
                                                         ("NA", "North America", 49), ("OC", "Oceania", 60), ("SA", "South America", 30) })
                list.Add(new Spec
                {
                    Id = "QRZ-MRC" + code, Name = "Master of Radio Communications: " + name, ListName = name,
                    Family = "MRC", FamilyTitle = "Master of Radio Communications", Kind = Kind.Credits, From = From.Country,
                    Needed = needed, Continent = code,
                    Rule = needed + " credits: one for each country of " + name + " on each band. Deleted countries count." + oneCountry + Proof,
                });
            list.Add(new Spec { Id = "QRZ-WCA", Name = "World Continents Award", Family = "WCA", FamilyTitle = "World Continents Award",
                                Kind = Kind.Continents, From = From.Country, Needed = 6,
                                Rule = "All 6 continents confirmed: Africa, Asia, Europe, North America, Oceania, South America." + oneCountry + Proof });
            list.Add(new Spec { Id = "QRZ-USA", Name = "United States Award", ListName = "All 50 states", Family = "USA", FamilyTitle = "United States",
                                Kind = Kind.States, From = From.Country, Needed = 50,
                                Rule = "All 50 states confirmed. DC counts as Maryland." + oneCountry + Proof });
            list.Add(new Spec { Id = "QRZ-USCA", Name = "United States Counties Award", ListName = "100 counties", Family = "USA", FamilyTitle = "United States",
                                Kind = Kind.Counties, From = From.Country, Needed = 100,
                                Rule = "100 US counties confirmed, then more at 250, 500, 1000, 1500, 2000, 2500 and 3000. A parish or borough counts as a county." + oneCountry + Proof });
            list.Add(new Spec { Id = "QRZ-USA250", Name = "250th Anniversary of the USA", ListName = "250 US stations in 2026", Family = "USA", FamilyTitle = "United States",
                                Kind = Kind.UsStations, From = From.Anywhere, Needed = 250, Start = "20260101", End = "20261231",
                                Rule = "250 US stations confirmed, worked from 1 January to 30 December 2026 (UTC). A station counts once per band." + Proof });
            list.Add(new Spec { Id = "QRZ-GSA", Name = "Grid Squared Award", Family = "GSA", FamilyTitle = "Grid Squared Award",
                                Kind = Kind.Grids, From = From.GridSquare, Needed = 100,
                                Rule = "100 grid squares (like KM72) confirmed. All QSOs made from one grid square, within 50 miles (80 km) of each other." + Proof });
            list.Add(new Spec { Id = "QRZ-WRFA", Name = "World Radio Friendship Award", ListName = "World Radio Friendship (25)", Family = "QSOs", FamilyTitle = "QSO count awards",
                                Kind = Kind.Qsos, From = From.Anywhere, Needed = 25, Rule = "25 QSOs confirmed." + Proof });
            list.Add(new Spec { Id = "QRZ-QRZ30", Name = "30 Years of QRZ", ListName = "30 Years of QRZ (30)", Family = "QSOs", FamilyTitle = "QSO count awards",
                                Kind = Kind.Qsos, From = From.Anywhere, Needed = 30, Rule = "30 QSOs confirmed." + Proof });
            foreach (int y in new[] { 2022, 2023, 2024, 2025 })
            {
                int end = DateTime.IsLeapYear(y + 1) ? 29 : 28;
                list.Add(new Spec
                {
                    Id = "QRZ-12DQ" + (y % 100), Name = "12 Days of QRZ " + y, ListName = y + " - " + (y + 1),
                    Family = "12DQ", FamilyTitle = "12 Days of QRZ", Kind = Kind.Days, From = From.Anywhere, Needed = 12,
                    Start = y + "1201", End = (y + 1) + "0301",
                    Rule = "A confirmed QSO on 12 different days, 1 December " + y + " to " + end + " February " + (y + 1) + " (UTC)." + Proof,
                });
            }
            return list;
        }

        // currentCountries: every current DXCC number (for the rows of the continent's countries).
        public static List<CertResult> Evaluate(IEnumerable<CertQso> qsos, string homeName, IEnumerable<int> currentCountries)
        {
            var all = (qsos ?? Enumerable.Empty<CertQso>()).Where(q => q != null).ToList();
            var current = (currentCountries ?? Enumerable.Empty<int>()).ToList();
            var place = ArrlCertificates.WasPlaces(all, out string main);
            return Specs().Select(s => Evaluate(s, all, homeName, current, place, main)).ToList();
        }

        private static CertResult Evaluate(Spec s, List<CertQso> qsos, string homeName, List<int> current,
                                           Dictionary<CertQso, ArrlCertificates.Place> place, string main)
        {
            var r = new CertResult
            {
                Id = s.Id, Name = s.Name, ListName = s.ListName ?? s.Name, Rule = s.Rule, Family = s.Family, FamilyTitle = s.FamilyTitle,
                Provider = Provider, ApplyNote = ApplyNote, TakesDeleted = s.Kind == Kind.Credits,
                WindowStart = s.Start, WindowEnd = s.End,
            };
            switch (s.Kind)
            {
                case Kind.Countries: case Kind.Credits: r.Unit = CertUnit.Country; break;
                case Kind.Continents: r.Unit = CertUnit.Continent; break;
                case Kind.States: r.Unit = CertUnit.State; break;
                case Kind.Counties: r.Unit = CertUnit.County; break;
                case Kind.UsStations: r.Unit = CertUnit.Station; break;
                case Kind.Grids: r.Unit = CertUnit.Grid; break;
                case Kind.Qsos: r.Unit = CertUnit.Qso; break;
                default: r.Unit = CertUnit.Day; break;
            }
            // Rows and names of their own: counties, stations, grid squares, QSOs, days.
            if (r.Unit != CertUnit.Country && r.Unit != CertUnit.Continent && r.Unit != CertUnit.State)
            {
                r.UnitKeys = new Dictionary<CertQso, int>();
                r.UnitNames = new Dictionary<int, string>();
            }
            var keyOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (s.Kind == Kind.Continents)
                r.AllowedUnits = new HashSet<int>(new[] { "AF", "AS", "EU", "NA", "OC", "SA" }.Select(EqslCertificates.ContinentIndexOf));
            if (s.Kind == Kind.Credits)
                r.AllowedUnits = new HashSet<int>(current.Where(c => ArrlContinent(c) == s.Continent));

            // One part, or one per band for the credit awards.
            var parts = new Dictionary<string, CertPart>();
            CertPart PartFor(string band)
            {
                string key = s.Kind == Kind.Credits ? band : "";
                if (!parts.TryGetValue(key, out var p))
                {
                    p = s.Kind == Kind.Credits
                        ? new CertPart { Label = band.EndsWith("cm") ? band.Replace("cm", " cm") : band + " m", Band = band, Needed = 0, SixtyCounts = true }
                        : new CertPart { Label = s.Name, Needed = s.Needed, SixtyCounts = true };
                    parts[key] = p;
                }
                return p;
            }
            if (s.Kind == Kind.Credits) { r.PointsNeeded = s.Needed; r.PointsWord = "credits"; foreach (string b in CreditBands) PartFor(b); }
            else PartFor("");

            int placeholder = 0, early = 0, internet = 0, repeater = 0, satellite = 0, shipAir = 0, abroad = 0, far = 0, noPlace = 0, deleted = 0, noContinent = 0;
            var noContinentNames = new SortedSet<string>();
            int index = 0;
            foreach (var q in qsos)
            {
                index++;
                if (q.CountryGone) continue;
                if (q.Band == null && !q.Satellite) continue;   // no band at all
                string date = (q.Date ?? "").Trim();
                if (s.Start != null && (date.Length < 8 || string.CompareOrdinal(date, s.Start) < 0 || string.CompareOrdinal(date, s.End) >= 0)) continue;

                // What the QSO counts as here; 0 = nothing (not this award's kind of QSO).
                int unit = 0;
                string name = null;
                switch (s.Kind)
                {
                    case Kind.Countries:
                        unit = q.Entity;
                        if (unit != 0 && q.DeletedEntity) { deleted++; continue; }
                        break;
                    case Kind.Credits:
                    {
                        string c = ArrlContinent(q.Entity);
                        if (c == null)
                        {
                            // Said only where the country could count: under the continents the list gives it,
                            // or - not on the list at all (Kosovo) - under the one the log gives it.
                            bool here = _continents.ContainsKey(q.Entity) ? ContinentsOf(q.Entity).Contains(s.Continent)
                                                                         : string.Equals((q.Continent ?? "").Trim(), s.Continent, StringComparison.OrdinalIgnoreCase);
                            if (q.Entity != 0 && here)
                            { noContinent++; noContinentNames.Add(q.CountryName ?? ""); }
                            continue;
                        }
                        if (c == s.Continent) unit = q.Entity;
                        break;
                    }
                    case Kind.Continents:
                    {
                        string c = ArrlContinent(q.Entity);
                        if (c == null) { if (q.Entity != 0) { noContinent++; noContinentNames.Add(q.CountryName ?? ""); } continue; }
                        if (c != "AN") unit = EqslCertificates.ContinentIndexOf(c);
                        break;
                    }
                    case Kind.States:
                        unit = ArrlCertificates.StateIndex(q);
                        break;
                    case Kind.Counties:
                        name = CountyName(q);
                        break;
                    case Kind.UsStations:
                        if (UsaEntities.Contains(q.UsEntity > 0 ? q.UsEntity : q.Entity) || UsaEntities.Contains(q.Entity))
                            name = StationKey(q.Call, q.Band);
                        break;
                    case Kind.Grids:
                    {
                        string g = (q.Grid ?? "").Trim().ToUpperInvariant();
                        // AA00 - the corner of the map at the South Pole - is what programs write when
                        // they have no locator (271 QSOs of his log, 2026-12-08): not counted (stricter).
                        if (g.StartsWith("AA00")) { placeholder++; continue; }
                        if (g.Length >= 4 && HolyParser.MaidenheadLocator.IsValidLocator(g.Substring(0, 4))) name = g.Substring(0, 4);
                        break;
                    }
                    case Kind.Qsos:
                        name = QsoName(q) + "#" + index;
                        break;
                    case Kind.Days:
                        if (date.Length >= 8) { int.TryParse(date.Substring(0, 8), out unit); name = null; }
                        break;
                }
                if (name != null)
                {
                    if (!keyOf.TryGetValue(name, out unit)) { unit = keyOf.Count + 1; keyOf[name] = unit; r.UnitNames[unit] = name.Split('#')[0]; }
                }
                else if (s.Kind == Kind.Days && unit != 0) r.UnitNames[unit] = DayName(unit);
                if (unit == 0) continue;

                // The rules every QRZ award has.
                if (string.CompareOrdinal(date, After) <= 0) { early++; continue; }
                if (q.Internet) { internet++; continue; }
                if (q.Repeater) { repeater++; continue; }
                if (q.Satellite) { satellite++; continue; }
                if (q.ShipOrAir) { shipAir++; continue; }
                // Where it was made from.
                if (s.From == From.Country && !q.FromHome) { abroad++; continue; }
                if (s.From == From.GridSquare)
                {
                    var at = place.TryGetValue(q, out var pl) ? pl : ArrlCertificates.Place.NotKnown;
                    if (at == ArrlCertificates.Place.Far
                        || at == ArrlCertificates.Place.Near && !SameSquare(q.MyLocator, main)) { far++; continue; }
                    if (at == ArrlCertificates.Place.NotKnown)
                    {
                        if (!q.FromHome) { abroad++; continue; }
                        noPlace++;
                    }
                }

                if (r.UnitKeys != null) r.UnitKeys[q] = unit;
                var part = PartFor(s.Kind == Kind.Credits ? q.Band : "");
                part.Qsos[unit] = part.QsosOf(unit) + 1;
                part.CountedList.Add(q);
                if (q.Qrz)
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

            // The parts in band order; a credit award's extra bands after the usual ones.
            foreach (var p in parts.Values.OrderBy(p => s.Kind == Kind.Credits ? BandOrder(p.Band) : 0))
            {
                p.WorkedNotConfirmed.ExceptWith(p.Confirmed);
                // A band column with nothing in it, other than the usual bands, is not shown.
                if (s.Kind == Kind.Credits && p.Qsos.Count == 0 && Array.IndexOf(CreditBands, p.Band) < 0) continue;
                r.Parts.Add(p);
            }
            if (s.Kind == Kind.Credits)
            {
                r.Qualifies = r.Points >= r.PointsNeeded;
                r.DeletedConfirmed = 0;
            }
            else r.Qualifies = r.Parts[0].Done;

            if (placeholder > 0) r.Notes.Add(Qsos(placeholder) + " with grid AA00 " + DoNot(placeholder) + " count: programs write AA00 when there is no locator.");
            if (early > 0) r.Notes.Add(Qsos(early) + " made before 16 November 1945 " + DoNot(early) + " count.");
            if (internet > 0) r.Notes.Add(Qsos(internet) + " over the Internet " + DoNot(internet) + " count.");
            if (repeater > 0) r.Notes.Add(Qsos(repeater) + " through a repeater " + DoNot(repeater) + " count.");
            if (satellite > 0) r.Notes.Add(Qsos(satellite) + " through a satellite " + DoNot(satellite) + " count.");
            if (shipAir > 0) r.Notes.Add(Qsos(shipAir) + " with a ship or an aircraft (/MM, /AM) " + DoNot(shipAir) + " count.");
            if (deleted > 0) r.Notes.Add(Qsos(deleted) + " with deleted countries " + DoNot(deleted) + " count.");
            if (noContinent > 0)
                r.Notes.Add(Qsos(noContinent) + " with " + string.Join(", ", noContinentNames.Where(n => n.Length > 0))
                            + " " + DoNot(noContinent) + " count: the ARRL's continent list gives " + (noContinent == 1 ? "it" : "them") + " two continents, or none.");
            if (abroad > 0)
                r.Notes.Add(Qsos(abroad) + " made from another country " + DoNot(abroad) + " count. All QSOs must be made from "
                            + (string.IsNullOrEmpty(homeName) ? "one country" : homeName) + ".");
            if (far > 0)
                r.Notes.Add(Qsos(far) + " made outside grid square " + (main ?? "").Substring(0, Math.Min(4, (main ?? "").Length))
                            + " or more than " + ArrlCertificates.WasRadiusKm.ToString("0") + " km from " + main + " " + DoNot(far) + " count.");
            if (noPlace > 0)
                r.Notes.Add(Qsos(noPlace) + " with no My Locator " + (noPlace == 1 ? "was" : "were")
                            + " counted, but where " + (noPlace == 1 ? "it was" : "they were") + " made from could not be checked.");
            return r;
        }

        // The DXCC numbers of the 250th Anniversary award: USA, Alaska, Hawaii, American Samoa, Guam,
        // Puerto Rico, US Virgin Islands.
        private static readonly HashSet<int> UsaEntities = new HashSet<int> { 291, 6, 110, 9, 103, 202, 285 };

        private static IEnumerable<string> ContinentsOf(int entity)
        {
            ArrlContinent(entity);
            return _continents.TryGetValue(entity, out string c) ? c.Split('/') : new string[0];
        }

        private static bool SameSquare(string a, string b)
        {
            string x = (a ?? "").Trim().ToUpperInvariant(), y = (b ?? "").Trim().ToUpperInvariant();
            return x.Length >= 4 && y.Length >= 4 && x.Substring(0, 4) == y.Substring(0, 4);
        }

        // A county as "ST, Name" (ADIF CNTY is "ST,Name"), only of one of the 50 states.
        private static string CountyName(CertQso q)
        {
            string c = (q.County ?? "").Trim();
            int comma = c.IndexOf(',');
            if (comma < 1 || comma >= c.Length - 1) return null;
            return CountyKey(c.Substring(0, comma), c.Substring(comma + 1));
        }

        // The one way a county is written, from its state and name: "CA, Los Angeles". Null = not a
        // county of one of the 50 states. The cluster alert writes a QRZ record's county the same way.
        public static string CountyKey(string state, string county)
        {
            string st = (state ?? "").Trim().ToUpperInvariant();
            string name = string.Join(" ", (county ?? "").Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            if (name.Length == 0 || st == "DC" || ArrlCertificates.StateIndexOf(st) == 0) return null;
            return st + ", " + CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant());
        }

        // "W1AW on 20 m": the 250th Anniversary's row for a station and band. The cluster alert too.
        public static string StationKey(string callsign, string band)
        {
            string call = CallsignIdentity.Base((callsign ?? "").Trim().ToUpperInvariant());
            if (call.Length == 0 || string.IsNullOrEmpty(band)) return null;
            return call + " on " + (band.EndsWith("cm") ? band.Replace("cm", " cm") : band + " m");
        }

        public static bool IsUsa250Entity(int entity) => UsaEntities.Contains(entity);

        private static string QsoName(CertQso q)
        {
            string d = (q.Date ?? "").Trim();
            string date = d.Length >= 8 ? d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6, 2) : d;
            string band = q.Band == null ? "" : q.Band.EndsWith("cm") ? q.Band.Replace("cm", " cm") : q.Band + " m";
            return ((q.Call ?? "").Trim().ToUpperInvariant() + "  " + date + "  " + band).Trim();
        }

        private static string DayName(int yyyymmdd)
        {
            string d = yyyymmdd.ToString();
            return d.Length == 8 ? d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6, 2) : d;
        }

        private static int BandOrder(string band)
        {
            int i = Array.IndexOf(CreditBands, band);
            return i >= 0 ? i : CreditBands.Length;
        }

        private static string Qsos(int n) => n == 1 ? "1 QSO" : n.ToString("N0") + " QSOs";
        private static string DoNot(int n) => n == 1 ? "does not" : "do not";
    }
}
