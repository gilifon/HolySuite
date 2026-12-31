using DXCCManager;
using HolyParser;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Mail;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace HolyParser
{
    public static class Services
    {        
        public static HamQTH getHamQth(string callsign)
        {
            HamQTH hqth = new HamQTH();
            if (!string.IsNullOrWhiteSpace(callsign))
            {
                try
                {
                    string baseRequest = "http://www.hamqth.com/dxcc.php?callsign=";
                    WebRequest request = WebRequest.Create(baseRequest + callsign);
                    WebResponse response = request.GetResponse();
                    string status = ((HttpWebResponse)response).StatusDescription;
                    Stream dataStream = response.GetResponseStream();
                    StreamReader reader = new StreamReader(dataStream);
                    string responseFromServer = reader.ReadToEnd();
                    XDocument xDoc = XDocument.Parse(responseFromServer);
                    IEnumerable<XElement> property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "callsign");
                    if (property.Count() > 0)
                        hqth.Callsign = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "name");
                    if (property.Count() > 0)
                        hqth.Name = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "details");
                    if (property.Count() > 0)
                        hqth.Details = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "continent");
                    if (property.Count() > 0)
                        hqth.Continent = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "utc");
                    if (property.Count() > 0)
                        hqth.Utc = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "waz");
                    if (property.Count() > 0)
                        hqth.Waz = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "itu");
                    if (property.Count() > 0)
                        hqth.Itu = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "lat");
                    if (property.Count() > 0)
                        hqth.Lat = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "lng");
                    if (property.Count() > 0)
                        hqth.Lng = property.FirstOrDefault().Value;

                    property = xDoc.Root.Descendants(xDoc.Root.GetDefaultNamespace‌​() + "adif");
                    if (property.Count() > 0)
                        hqth.Adif = property.FirstOrDefault().Value;

                    return hqth;
                }
                catch (Exception)
                {
                    return hqth;
                }
            }
            else
            {
                return hqth;
            }
        }

        // The ADIF version named in the files written for the operator: the newest one (adif.org, 2026-10-12).
        // They can carry fields and modes of any version, from the program the log came from. Shown after
        // every export (4X1ZQ asked, 2026-12-31). What goes to LoTW, eQSL, QRZ and Club Log keeps the 3.1.4
        // they have always been sent.
        public const string AdifFileVersion = "3.1.8";
        private const string AdifUploadVersion = "3.1.4";

        // contestId (optional) tags every exported QSO with <contest_id:…>. Defaults to null so all
        // existing callers produce byte-identical output; only the contest-log file exports pass it.
        //
        // includeImportedFields writes back the fields an imported QSO carried that HolyLogger has no
        // column for (QSO.ExtraAdif), so a log that came in from another program leaves again intact.
        // OFF by default, and deliberately so: this same method builds the payload UPLOADED to LoTW,
        // eQSL, QRZ and Club Log, and those services must be sent the fields they expect and nothing
        // else - TQSL in particular rejects records carrying fields it does not know. Only the exports
        // that write a FILE for the operator turn it on.
        public static string GenerateAdif(IEnumerable<QSO> qso_list, string contestId = null,
                                          bool includeImportedFields = false)
        {
            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();

            StringBuilder adif = new StringBuilder(200);
            // The official rules (ADIF 3.1.8, IV.A.3): a file whose first character is "<" has no header. So a
            // file for the operator starts with a line of plain text.
            if (includeImportedFields) adif.AppendLine("HolyLogger ADIF export");
            string adifVersion = includeImportedFields ? AdifFileVersion : AdifUploadVersion;
            adif.AppendFormat("<adif_ver:{0}>{1}", adifVersion.Length, adifVersion).AppendLine();
            adif.AppendLine("<programid:10>HolyLogger");
            adif.AppendFormat("<programversion:{0}>{1}", version.Length, version);
            adif.AppendLine();
            adif.AppendLine("<eoh>");
            adif.AppendLine();

            foreach (QSO qso in qso_list)
            {
                // The imported fields this QSO carries, and where its record starts in the buffer - the
                // de-duplication below compares the two so no field can be written twice.
                string imported = includeImportedFields ? qso.ExtraAdif : null;
                if (string.IsNullOrWhiteSpace(imported)) imported = null;
                int recordStart = adif.Length;

                string[] datetime = string.IsNullOrWhiteSpace(qso.Date) ? new string[] { "", "" } : qso.Date.Split(new char[] { ' ' });
                if (datetime.Length > 1)
                {
                    qso.Date = datetime[0];
                    qso.Time = datetime[1];
                }

                if (!string.IsNullOrWhiteSpace(qso.MyCall)) adif.AppendFormat("<station_callsign:{0}>{1}", qso.MyCall.Length, qso.MyCall);
                if (!string.IsNullOrWhiteSpace(qso.DXCall)) adif.AppendFormat("<call:{0}>{1}", qso.DXCall.Length, qso.DXCall);
                if (!string.IsNullOrWhiteSpace(qso.Name)) adif.AppendFormat("<name:{0}>{1}", qso.Name.Length, qso.Name);
                if (!string.IsNullOrWhiteSpace(qso.Country)) adif.AppendFormat("<country:{0}>{1}", qso.Country.Length, qso.Country);
                // ADIF <dxcc> is the ARRL entity NUMBER - what award programs actually match on; the
                // country name beside it is only for people to read.
                //
                // THE NUMBER THE LOG STORES COMES FIRST. Every QSO now carries its own entity code, taken
                // from the imported file's own <DXCC> where it had one, and it is what the statistics
                // count. Exporting a number worked out afresh from the country NAME would let a file
                // leave with a different entity than the one the log counts it as - and it did, for
                // every contact whose stored code came from the operator's file rather than from us.
                //
                // Deriving from the name stays as the fallback, for QSOs logged before the column
                // existed and not yet filled in. It is judged against the QSO's own date, so a wording
                // that belongs to a country which had already ceased to exist cannot be attached to a
                // modern contact, and it writes nothing at all when no database recognises the wording
                // rather than guessing a number for it.
                int dxccCode = qso.DxccCode;
                if (dxccCode <= 0)
                {
                    try { dxccCode = CountryLookup.Shared.EntityCodeForCountry(qso.Country, CountryLookup.QsoDate(qso.Date, qso.Time)); }
                    catch (Exception) { dxccCode = 0; }
                }
                if (dxccCode > 0)
                {
                    string code = dxccCode.ToString();
                    adif.AppendFormat("<dxcc:{0}>{1}", code.Length, code);
                }
                if (!string.IsNullOrWhiteSpace(qso.CQZone)) adif.AppendFormat("<cqz:{0}>{1}", qso.CQZone.Length, qso.CQZone);
                if (!string.IsNullOrWhiteSpace(qso.ITUZone)) adif.AppendFormat("<ituz:{0}>{1}", qso.ITUZone.Length, qso.ITUZone);
                // ADIF STATE: the worked station's primary administrative subdivision (e.g. "CA").
                if (!string.IsNullOrWhiteSpace(qso.State)) adif.AppendFormat("<state:{0}>{1}", qso.State.Length, qso.State);
                // ADIF QTH: the worked station's town.
                if (!string.IsNullOrWhiteSpace(qso.Qth))
                {
                    string qth = qso.Qth.Trim();
                    adif.AppendFormat("<qth:{0}>{1}", qth.Length, qth);
                }
                // ADIF DISTANCE: km between the two stations, measured from the grids when saved.
                if (qso.Distance.HasValue)
                {
                    string km = qso.Distance.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    adif.AppendFormat("<distance:{0}>{1}", km.Length, km);
                }
                // ADIF <freq> is MHz. Fall back to the stored text if it cannot be parsed at all, so a
                // value we simply don't understand is passed through rather than silently dropped.
                string freqMhz = HolyLogParser.NormalizeFreqToMhz(qso.Freq) ?? qso.Freq;
                if (!string.IsNullOrWhiteSpace(freqMhz)) adif.AppendFormat("<freq:{0}>{1}", freqMhz.Length, freqMhz);
                if (!string.IsNullOrWhiteSpace(qso.Band)) adif.AppendFormat("<band:{0}>{1}", qso.Band.Length, qso.Band);
                if (!string.IsNullOrWhiteSpace(qso.Mode)) adif.AppendFormat("<mode:{0}>{1}", qso.Mode.Length, qso.Mode);
                if (!string.IsNullOrWhiteSpace(qso.SUBMode)) adif.AppendFormat("<submode:{0}>{1}", qso.SUBMode.Length, qso.SUBMode);
                if (!string.IsNullOrWhiteSpace(qso.RST_RCVD)) adif.AppendFormat("<rst_rcvd:{0}>{1}", qso.RST_RCVD.Length, qso.RST_RCVD);
                if (!string.IsNullOrWhiteSpace(qso.RST_SENT)) adif.AppendFormat("<rst_sent:{0}>{1}", qso.RST_SENT.Length, qso.RST_SENT);
                if (!string.IsNullOrWhiteSpace(qso.Date)) adif.AppendFormat("<qso_date:{0}>{1}", qso.Date.Length, qso.Date);
                if (!string.IsNullOrWhiteSpace(qso.Time)) adif.AppendFormat("<time_on:{0}>{1}", qso.Time.Length, qso.Time);
                // <time_off>: the real end time when the QSO was imported with one, otherwise a copy of
                // time_on - HolyLogger does not record an end time of its own, and the field has always
                // gone out. An imported truth always beats our copy.
                string timeOff = !string.IsNullOrWhiteSpace(qso.TimeOff) ? qso.TimeOff.Trim() : qso.Time;
                if (!string.IsNullOrWhiteSpace(timeOff) && !CarriesField(imported, "time_off"))
                    adif.AppendFormat("<time_off:{0}>{1}", timeOff.Length, timeOff);
                if (!string.IsNullOrWhiteSpace(qso.DateOff))
                    adif.AppendFormat("<qso_date_off:{0}>{1}", qso.DateOff.Trim().Length, qso.DateOff.Trim());
                if (!string.IsNullOrWhiteSpace(qso.Comment)) adif.AppendFormat("<comment:{0}>{1}", qso.Comment.Length, qso.Comment);
                if (!string.IsNullOrWhiteSpace(qso.MyLocator)) adif.AppendFormat("<my_gridsquare:{0}>{1}", qso.MyLocator.Length, qso.MyLocator);
                if (!string.IsNullOrWhiteSpace(qso.DXLocator)) adif.AppendFormat("<gridsquare:{0}>{1}", qso.DXLocator.Length, qso.DXLocator);
                if (!string.IsNullOrWhiteSpace(qso.Operator)) adif.AppendFormat("<operator:{0}>{1}", qso.Operator.Length, qso.Operator);
                if (!string.IsNullOrWhiteSpace(qso.SRX)) adif.AppendFormat("<srx_string:{0}>{1}", qso.SRX.Length, qso.SRX);
                if (!string.IsNullOrWhiteSpace(qso.STX)) adif.AppendFormat("<stx_string:{0}>{1}", qso.STX.Length, qso.STX);
                // The serial number also goes out as a NUMBER (<srx>/<stx>), where N1MM puts it and where a
                // program that reads only those fields looks. Files only: the uploads stay as they were.
                if (includeImportedFields)
                {
                    string contest = string.IsNullOrWhiteSpace(contestId) ? qso.ContestId : contestId;
                    AppendSentField(adif, "srx", SerialNumber(qso.SRX, contest));
                    AppendSentField(adif, "stx", SerialNumber(qso.STX, contest));
                }
                // ACTIVITY PROGRAM REFERENCES, in the fields ADIF names for them.
                if (!string.IsNullOrWhiteSpace(qso.Iota)) adif.AppendFormat("<iota:{0}>{1}", qso.Iota.Trim().Length, qso.Iota.Trim());
                if (!string.IsNullOrWhiteSpace(qso.SotaRef)) adif.AppendFormat("<sota_ref:{0}>{1}", qso.SotaRef.Trim().Length, qso.SotaRef.Trim());
                if (!string.IsNullOrWhiteSpace(qso.PotaRef)) adif.AppendFormat("<pota_ref:{0}>{1}", qso.PotaRef.Trim().Length, qso.PotaRef.Trim());
                if (!string.IsNullOrWhiteSpace(qso.WwffRef)) adif.AppendFormat("<wwff_ref:{0}>{1}", qso.WwffRef.Trim().Length, qso.WwffRef.Trim());
                if (!string.IsNullOrWhiteSpace(qso.MyWwffRef)) adif.AppendFormat("<my_wwff_ref:{0}>{1}", qso.MyWwffRef.Trim().Length, qso.MyWwffRef.Trim());
                if (!string.IsNullOrWhiteSpace(qso.MyPotaRef)) adif.AppendFormat("<my_pota_ref:{0}>{1}", qso.MyPotaRef.Trim().Length, qso.MyPotaRef.Trim());

                // <sig> can only be written once, and two things want it: the activity program the
                // operator entered (which is what the field is FOR - "the contacted station's special
                // activity or interest group") and the long-standing lines below, which put the contest
                // exchange there instead. The program wins when there is one; with no program
                // entered - every QSO logged before this existed, and every contest QSO - the file comes
                // out byte for byte as it always did.
                // THE ACTIVITY ROW IS MY OWN ACTIVATION (GMA, castles, mills, lighthouses...), so it goes
                // out as MY_SIG / MY_SIG_INFO - his rule, 2026-12-22, as WWFF and POTA go out as
                // MY_WWFF_REF and MY_POTA_REF. It used to go out as SIG / SIG_INFO, ADIF's fields for
                // the OTHER station. my_sig can be written once, so the program wins over the old line
                // that put the contest exchange there; a contest QSO has no program and is unchanged.
                //
                // PARKS TOO, IN A FILE (his rule, 2026-12-28): the WWFF and POTA log readers look for the
                // park in MY_SIG / MY_SIG_INFO (the other station's in SIG / SIG_INFO), not in
                // MY_WWFF_REF / MY_POTA_REF. Both are written. There is room for one program per contact:
                // WWFF comes first, because it ignores every other field, while the POTA page asks for
                // the park when the file does not name it. Uploads are not changed.
                bool parkInMySig = includeImportedFields && string.IsNullOrWhiteSpace(qso.Sig)
                                   && AppendParkAsSig(adif, "my_sig", qso.MyWwffRef, qso.MyPotaRef);
                bool parkInSig = includeImportedFields && AppendParkAsSig(adif, "sig", qso.WwffRef, qso.PotaRef);
                bool mySigTakenByActivity = parkInMySig || !string.IsNullOrWhiteSpace(qso.Sig);
                if (!string.IsNullOrWhiteSpace(qso.Sig))
                {
                    string sig = qso.Sig.Trim();
                    adif.AppendFormat("<my_sig:{0}>{1}", sig.Length, sig);
                    if (!string.IsNullOrWhiteSpace(qso.SigInfo))
                    {
                        string info = qso.SigInfo.Trim();
                        adif.AppendFormat("<my_sig_info:{0}>{1}", info.Length, info);
                    }
                }
                if (!parkInSig && !string.IsNullOrWhiteSpace(qso.SRX)) adif.AppendFormat("<sig:{0}>{1}", qso.SRX.Length, qso.SRX);
                if (!mySigTakenByActivity && !string.IsNullOrWhiteSpace(qso.STX)) adif.AppendFormat("<my_sig:{0}>{1}", qso.STX.Length, qso.STX);

                // ===== PROPOSED contest_id tag — pending Holyland score-processor approval (2026-06) =====
                // Additive only: identifies which contest this log is for, e.g. <contest_id:8>HOLYLAND.
                // Every other field above is unchanged, so existing parsers are unaffected. The value
                // comes from the active contest's Cabrillo name and is passed in only by the full-log
                // file exports. TO REVERT IF NOT APPROVED: delete this block and the `contestId`
                // parameter, and drop the argument at the call sites (search "PROPOSED contest_id").
                if (!string.IsNullOrWhiteSpace(contestId))
                    adif.AppendFormat("<contest_id:{0}>{1}", contestId.Length, contestId);
                // ===== end PROPOSED contest_id tag =====
                if (!string.IsNullOrWhiteSpace(qso.PROP_MODE)) adif.AppendFormat("<prop_mode:{0}>{1}", qso.PROP_MODE.Length, qso.PROP_MODE);
                else if (qso.Band == "13CM") adif.AppendFormat("<prop_mode:{0}>{1}", 3, "SAT");
                if (!string.IsNullOrWhiteSpace(qso.SAT_NAME)) adif.AppendFormat("<sat_name:{0}>{1}", qso.SAT_NAME.Length, qso.SAT_NAME);
                else if (qso.Band == "13CM") adif.AppendFormat("<sat_name:{0}>{1}", 6, "QO-100");
                // Only a real soapbox goes out. Older QSOs hold a generated "<GUID> <ticks>" ID in this
                // field, and it was being uploaded to LoTW / eQSL / QRZ / Club Log as if it were the
                // operator's own commentary.
                string soapbox = QSO.SoapboxText(qso.SOAPBOX);
                if (!string.IsNullOrWhiteSpace(soapbox)) adif.AppendFormat("<soapbox:{0}>{1}", soapbox.Length, soapbox);
                // UPLOAD STATUS FOR ALL FOUR SERVICES, in their official ADIF fields, so another program -
                // or HolyLogger itself on re-import - can tell what was sent where. Written only into a
                // file for the operator (includeImportedFields); a service upload keeps its one old LoTW
                // field as before. Written here, before the carried fields, so HolyLogger's own record
                // wins over a stale value the QSO arrived with (AppendImportedFields skips repeats).
                //
                //   LOTW_QSL_SENT / EQSL_QSL_SENT:  1 sent -> Y,  0 waiting -> Q (queued),  2 -> I
                //   QRZCOM_ / CLUBLOG_QSO_UPLOAD_STATUS (only Y, N, M exist):
                //                                   1 sent -> Y,  2 -> N (do not upload),  0 -> left out
                // The import reads Y, Q and I back the same way (HolyLogParser.SentStatusFromFile).
                if (includeImportedFields)
                {
                    AppendSentField(adif, "lotw_qsl_sent", qso.LotwStatus == 1 ? "Y" : qso.LotwStatus == 0 ? "Q" : "I");
                    AppendSentField(adif, "eqsl_qsl_sent", qso.EqslStatus == 1 ? "Y" : qso.EqslStatus == 0 ? "Q" : "I");
                    AppendSentField(adif, "qrzcom_qso_upload_status", qso.QrzStatus == 1 ? "Y" : qso.QrzStatus == 2 ? "N" : null);
                    AppendSentField(adif, "clublog_qso_upload_status", qso.ClublogStatus == 1 ? "Y" : qso.ClublogStatus == 2 ? "N" : null);
                }
                else
                    // LoTW sent status, so the upload queue survives an export/re-import round trip.
                    adif.AppendFormat("<lotw_qsl_sent:1>{0}", qso.LotwStatus == 1 ? "Y" : "N");

                // Confirmation status, using ONLY official ADIF fields so any logger reads the file and it
                // stays standards-compliant (no HolyLogger-private APP_ fields). ADIF defines received-
                // confirmation fields for exactly three sources - paper (QSL_RCVD), eQSL (EQSL_QSL_RCVD)
                // and LoTW (LOTW_QSL_RCVD). It has NO field for QRZ.com or Club Log confirmations, so those
                // are intentionally NOT written here: they live in the database and are restored by re-
                // downloading from those services. Deleted-entity flags are DERIVED (from the DXCC entity),
                // so they are not written either - the app recomputes them from the entity when needed.
                if (qso.LotwQslRcvd == 1)
                {
                    adif.Append("<lotw_qsl_rcvd:1>Y");
                    if (!string.IsNullOrWhiteSpace(qso.LotwQslRDate))
                        adif.AppendFormat("<lotw_qslrdate:{0}>{1}", qso.LotwQslRDate.Length, qso.LotwQslRDate);
                }
                if (qso.EqslQslRcvd == 1)
                {
                    adif.Append("<eqsl_qsl_rcvd:1>Y");
                    if (!string.IsNullOrWhiteSpace(qso.EqslQslRDate))
                        adif.AppendFormat("<eqsl_qslrdate:{0}>{1}", qso.EqslQslRDate.Length, qso.EqslQslRDate);
                }
                if (qso.PaperQslRcvd == 1)
                {
                    // A received paper / bureau card is exactly what the standard QSL_RCVD field means.
                    adif.Append("<qsl_rcvd:1>Y");
                }

                // THE OPERATOR'S AWARD AND QSL RECORD, in the official ADIF fields ADIF defines for them.
                // CREDIT_GRANTED especially: it is the ARRL's own record of what has been awarded for this
                // contact, it cannot be recovered from anywhere else once lost, and it belongs in every
                // file the operator takes out of here.
                if (!string.IsNullOrWhiteSpace(qso.CreditGranted))
                {
                    string cg = qso.CreditGranted.Trim();
                    adif.AppendFormat("<credit_granted:{0}>{1}", cg.Length, cg);
                }
                if (!string.IsNullOrWhiteSpace(qso.Cnty))
                {
                    string cnty = qso.Cnty.Trim();
                    adif.AppendFormat("<cnty:{0}>{1}", cnty.Length, cnty);
                }
                if (!string.IsNullOrWhiteSpace(qso.QslVia))
                {
                    string via = qso.QslVia.Trim();
                    adif.AppendFormat("<qsl_via:{0}>{1}", via.Length, via);
                }
                if (!string.IsNullOrWhiteSpace(qso.QslRDate))
                {
                    string qrd = qso.QslRDate.Trim();
                    adif.AppendFormat("<qslrdate:{0}>{1}", qrd.Length, qrd);
                }
                if (!string.IsNullOrWhiteSpace(qso.QslSent))
                {
                    string qs = qso.QslSent.Trim();
                    adif.AppendFormat("<qsl_sent:{0}>{1}", qs.Length, qs);
                }
                // The contest this QSO belongs to. An ACTIVE contest names the file being exported (the
                // contestId argument above), so it wins; otherwise the QSO's own imported contest stands.
                if (string.IsNullOrWhiteSpace(contestId) && !string.IsNullOrWhiteSpace(qso.ContestId))
                {
                    string cid = qso.ContestId.Trim();
                    adif.AppendFormat("<contest_id:{0}>{1}", cid.Length, cid);
                }
                if (!string.IsNullOrWhiteSpace(qso.Notes))
                {
                    string notes = qso.Notes.Trim();
                    adif.AppendFormat("<notes:{0}>{1}", notes.Length, notes);
                }

                // Last in the record: everything this QSO arrived with that HolyLogger has no column for.
                AppendImportedFields(adif, recordStart, imported);

                adif.AppendLine("<eor>");
            }

            return adif.ToString();
        }

        // True when the carried text holds that field, so the exporter can stand aside and let the
        // operator's own imported value be the one that goes out.
        private static bool CarriesField(string imported, string field)
        {
            if (string.IsNullOrEmpty(imported)) return false;
            foreach (System.Text.RegularExpressions.Match m in HolyLogParser.AdifTagPattern.Matches(imported))
                if (string.Equals(m.Groups[1].Value, field, StringComparison.OrdinalIgnoreCase))
                    return true;
            return false;
        }

        // Contests whose exchange is a number that is NOT a serial: a zone, an age, a power, a prefecture.
        // Compared without dashes, because N1MM writes CQWWSSB where Cabrillo has CQ-WW-SSB.
        private static readonly string[] NumberIsNotASerial =
            { "CQWW", "CQ160", "IARU", "JIDX", "AADX", "ALLASIAN", "ARRLDX", "LZDX", "WWSAC" };

        // The serial number in a contest exchange, without its leading zeros, or null when there is none.
        // In every contest with a serial it comes first ("001 EU-005"). With no contest known, only an
        // exchange that is nothing but digits is taken for one.
        internal static string SerialNumber(string exchange, string contest)
        {
            string text = (exchange ?? string.Empty).Trim();
            string id = (contest ?? string.Empty).Replace("-", string.Empty).Replace(" ", string.Empty);
            if (NumberIsNotASerial.Any(c => id.StartsWith(c, StringComparison.OrdinalIgnoreCase))) return null;

            string first = id.Length > 0 ? text.Split(' ')[0] : text;
            if (first.Length == 0 || first.Length > 6 || !first.All(c => c >= '0' && c <= '9')) return null;
            string number = first.TrimStart('0');
            return number.Length == 0 ? "0" : number;
        }

        // The park as <sig>WWFF<sig_info>ref (or my_sig / my_sig_info). False when there is no park.
        private static bool AppendParkAsSig(StringBuilder adif, string field, string wwff, string pota)
        {
            bool isWwff = !string.IsNullOrWhiteSpace(wwff);
            string park = (isWwff ? wwff : pota ?? string.Empty).Trim();
            if (park.Length == 0) return false;
            AppendSentField(adif, field, isWwff ? "WWFF" : "POTA");
            AppendSentField(adif, field + "_info", park);
            return true;
        }

        // One upload-status field; nothing at all when value is null.
        private static void AppendSentField(StringBuilder adif, string field, string value)
        {
            if (value == null) return;
            adif.AppendFormat("<{0}:{1}>{2}", field, value.Length, value);
        }

        // Writes the imported-but-unmodelled fields into the record just built, skipping any field the
        // record ALREADY carries.
        //
        // The skip list is read from the record itself rather than kept as a hand-maintained list of what
        // this method writes: the two can then never drift apart, and a field is suppressed only when a
        // real value for it was actually written (my_sig, for instance, is only written for a QSO that
        // has a contest exchange - so an imported my_sig still goes out on every QSO that has none).
        private static void AppendImportedFields(StringBuilder adif, int recordStart, string imported)
        {
            if (string.IsNullOrEmpty(imported)) return;

            string written = adif.ToString(recordStart, adif.Length - recordStart);
            var already = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Text.RegularExpressions.Match m in HolyLogParser.AdifTagPattern.Matches(written))
                already.Add(m.Groups[1].Value);

            foreach (System.Text.RegularExpressions.Match m in HolyLogParser.AdifTagPattern.Matches(imported))
            {
                if (already.Contains(m.Groups[1].Value)) continue;

                int len;
                if (!int.TryParse(m.Groups[2].Value, out len) || len < 0) continue;
                int start = m.Index + m.Length;
                if (start + len > imported.Length) continue;   // stored text is already normalised

                adif.Append(imported, m.Index, m.Length + len);
            }
        }

        public static string GenerateCabrillo(IEnumerable<QSO> qso_list, Contester participant)
        {
            string _convert_mode(string mode)
            {
                if (mode.Trim().ToLower() == "ssb")
                    return "ph";
                return mode;
            }

            // A Cabrillo 3.0 QSO line carries the time as FOUR digits (HHMM). The log stores HHmmss,
            // so the seconds are dropped here and only here: a contest robot reads the QSO line by
            // column, and a six-digit time shifts every field after it. ADIF keeps the full seconds.
            // A time we do not recognise is passed through untouched rather than cut blind.
            string _cabrillo_time(string time)
            {
                string t = (time ?? string.Empty).Trim().Replace(":", "");
                return t.Length >= 4 ? t.Substring(0, 4) : t;
            }

            // Cabrillo wants the QSO date as yyyy-mm-dd; the log stores it as yyyyMMdd (ADIF's
            // QSO_DATE form, no separators - see MainWindow.xaml.cs where it's built). Insert the
            // dashes; a date we don't recognise is passed through untouched rather than guessed at.
            string _cabrillo_date(string date)
            {
                string d = (date ?? string.Empty).Trim();
                if (d.Length >= 8 && d.Substring(0, 8).All(char.IsDigit))
                    return d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6, 2);
                return d;
            }

            // Cabrillo wants frequency in kHz; the log stores QSO.Freq in MHz (ADIF's own unit -
            // see HolyLogParser.NormalizeFreqToMhz). A value that isn't a plain number is passed
            // through untouched rather than guessed at.
            string _cabrillo_freq(string freqMhz)
            {
                double mhz;
                if (!double.TryParse((freqMhz ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out mhz))
                    return freqMhz;
                return Math.Round(mhz * 1000.0).ToString("0", CultureInfo.InvariantCulture);
            }

            string version = Assembly.GetExecutingAssembly().GetName().Version.ToString();

            StringBuilder cbr = new StringBuilder(200);
            cbr.AppendLine("START-OF-LOG: 3.0");
            cbr.AppendLine("CREATED-BY: HolyLogger " + version);
            if (!string.IsNullOrEmpty(participant.Contest)) { cbr.AppendFormat("CONTEST: {0}", participant.Contest); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Callsign)) {cbr.AppendFormat("CALLSIGN: {0}", participant.Callsign); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Email)) { cbr.AppendFormat("EMAIL: {0}", participant.Email); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Location)) {cbr.AppendFormat("LOCATION: {0}", participant.Location); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Operator)) {cbr.AppendFormat("CATEGORY-OPERATOR: {0}", participant.Category_Operator); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Assisted)) {cbr.AppendFormat("CATEGORY-ASSISTED: {0}", participant.Category_Assisted); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Band)) {cbr.AppendFormat("CATEGORY-BAND: {0}", participant.Category_Band); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Power)) {cbr.AppendFormat("CATEGORY-POWER: {0}", participant.Category_Power); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Mode)) {cbr.AppendFormat("CATEGORY-MODE: {0}", participant.Category_Mode); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Transmitter)) { cbr.AppendFormat("CATEGORY-TRANSMITTER: {0}", participant.Category_Transmitter); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Station)) { cbr.AppendFormat("CATEGORY-STATION: {0}", participant.Category_Station); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Time)) { cbr.AppendFormat("CATEGORY-TIME: {0}", participant.Category_Time); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Category_Overlay)) { cbr.AppendFormat("CATEGORY-OVERLAY: {0}", participant.Category_Overlay); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Certificate)) { cbr.AppendFormat("CERTIFICATE: {0}", participant.Certificate); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Grid)) {cbr.AppendFormat("GRID-LOCATOR: {0}", participant.Grid); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Score)) {cbr.AppendFormat("CLAIMED-SCORE: {0}", participant.Score); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Club)) {cbr.AppendFormat("CLUB: {0}", participant.Club); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Name)) {cbr.AppendFormat("NAME: {0}", participant.Name); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Address)) {cbr.AppendFormat("ADDRESS: {0}", participant.Address); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.City)) {cbr.AppendFormat("ADDRESS-CITY: {0}", participant.City); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.StateProvince)) {cbr.AppendFormat("ADDRESS-STATE-PROVINCE: {0}", participant.StateProvince); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.PostalCode)) {cbr.AppendFormat("ADDRESS-POSTALCODE: {0}", participant.PostalCode); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Country)) {cbr.AppendFormat("ADDRESS-COUNTRY: {0}", participant.Country); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Operators)) {cbr.AppendFormat("OPERATORS: {0}", participant.Operators); cbr.AppendLine(); }
            if (!string.IsNullOrEmpty(participant.Soapbox)) {cbr.AppendFormat("SOAPBOX: {0}", participant.Soapbox); cbr.AppendLine(); }

            foreach (QSO qso in qso_list)
            {
                string[] datetime = string.IsNullOrWhiteSpace(qso.Date) ? new string[] { "", "" } : qso.Date.Split(new char[] { ' ' });
                if (datetime.Length > 1)
                {
                    qso.Date = datetime[0];
                    qso.Time = datetime[1];
                }

                // Every field below is written in its fixed position even when blank - the QSO:
                // line has ten columns (freq mode date time mycall RST-sent exch-sent hiscall
                // RST-rcvd exch-rcvd) and skipping a blank one shifts every column after it left,
                // which is what put the received exchange (e.g. a serial number) one column early.
                cbr.Append("QSO: ");
                cbr.AppendFormat("{0} ", _cabrillo_freq(qso.Freq));
                cbr.AppendFormat("{0} ", _convert_mode(qso.Mode ?? string.Empty));
                cbr.AppendFormat("{0} ", _cabrillo_date(qso.Date));
                cbr.AppendFormat("{0} ", _cabrillo_time(qso.Time));
                cbr.AppendFormat("{0} ", qso.MyCall ?? string.Empty);
                cbr.AppendFormat("{0} ", qso.RST_SENT ?? string.Empty);
                cbr.AppendFormat("{0} ", qso.STX ?? string.Empty);
                cbr.AppendFormat("{0} ", qso.DXCall ?? string.Empty);
                cbr.AppendFormat("{0} ", qso.RST_RCVD ?? string.Empty);
                cbr.AppendFormat("{0} ", qso.SRX ?? string.Empty);
                cbr.AppendLine();
            }
            cbr.AppendLine("END-OF-LOG:");
            return cbr.ToString();
        }
        public static string GenerateCSV(IEnumerable<QSO> qso_list)
        {
            StringBuilder csv = new StringBuilder(200);

            int index = 1;

            csv.AppendFormat("{0},", "No");
            csv.AppendFormat("{0},", "Station Callsign");
            csv.AppendFormat("{0},", "Operator");
            csv.AppendFormat("{0},", "DX Callsign");
            csv.AppendFormat("{0},", "Band");
            csv.AppendFormat("{0},", "Mode");
            csv.AppendFormat("{0},", "Date");
            csv.AppendFormat("{0},", "UTC");                        
            csv.AppendFormat("{0},", "RST Rcvd");
            csv.AppendFormat("{0},", "RST Sent");
            csv.AppendFormat("{0},", "Country");
            csv.AppendFormat("{0},", "Name");
            csv.AppendFormat("{0},", "QTH");
            csv.AppendFormat("{0}\r\n", "Exchange");

            foreach (QSO qso in qso_list)
            {
                string date = qso.Date;
                string time = qso.Time;

                csv.AppendFormat("{0},", index++);
                csv.AppendFormat("{0},", qso.MyCall);
                csv.AppendFormat("{0},", qso.Operator);
                csv.AppendFormat("{0},", qso.DXCall);
                csv.AppendFormat("{0},", qso.Band);
                csv.AppendFormat("{0},", qso.Mode);
                csv.AppendFormat("{0},", date);
                csv.AppendFormat("{0},", time);
                csv.AppendFormat("{0},", qso.RST_RCVD);
                csv.AppendFormat("{0},", qso.RST_SENT);
                // THE COUNTRY THE LOG HOLDS, not the one this code would work out. Exporting a resolved
                // country was this file quietly overruling the operator: a CSV of his own log came back
                // naming countries he had never written, with no way to tell which had been changed.
                // Whether the stored country is RIGHT is the Log Fixer's question, and it answers it in
                // the log itself - where a correction can be seen, checked and undone. An export copies
                // what is there.
                csv.AppendFormat("{0},", qso.Country);
                csv.AppendFormat("{0},", qso.Name);
                csv.AppendFormat("{0},", "");
                csv.AppendFormat("{0}\r\n", qso.SRX);
            }
            return csv.ToString();
        }

        public static string getBareCallsign(string callsign)
        {
            string[] callParts = callsign.Trim().Split('/');
            if (callParts.Length == 1) return callsign;
            if (callParts.Length > 2) return callParts[1];
            if (callParts.Length == 2)
            {
                if (callParts[0].Length > callParts[1].Length) return callParts[0];
                return callParts[1].Trim();
            }
            return callsign;
        }

    }

    public class HamQTH
    {
        public string Callsign { get; set; }
        public string Name { get; set; }
        public string Details { get; set; }
        public string Continent { get; set; }
        public string Utc { get; set; }
        public string Waz { get; set; }
        public string Itu { get; set; }
        public string Lat { get; set; }
        public string Lng { get; set; }
        public string Adif { get; set; }
    }

    
}
