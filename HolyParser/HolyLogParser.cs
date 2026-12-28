using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using MoreLinq;
using DXCCManager;
using System.Globalization;
using ModeManager;
using System;

namespace HolyParser
{
    public class HolyLogParser
    {
        private int _result;
        public int Result { get { return _result; } }

        private int _mults;
        public int Mults { get { return _mults; } }

        private int _workedSquers;
        public int WorkedSquers { get { return _workedSquers; } }

        private int _validQsos;
        public int ValidQsos { get { return _validQsos; } }

        private int _points;
        public int Points { get { return _points; } }

        private string _description;
        public string Description { get { return _description; } }

        private bool _isParseDuplicates = true;
        public bool IsParseDuplicates { get { return _isParseDuplicates; } set { _isParseDuplicates = value; } }

        private bool _isParseWARC = true;
        public bool IsParseWARC { get { return _isParseWARC; } set { _isParseWARC = value; } }

        public Operator LogType { get; set; }

        public static List<string> validSquares = new List<string>() { "H-03-AK", "H-04-AK", "H-05-AK", "H-06-AK", "J-03-AK", "J-04-AK", "J-05-AK", "J-06-AK", "J-07-AK", "K-03-AK", "K-04-AK", "K-05-AK", "K-06-AK", "L-03-AK", "L-04-AK", "L-05-AK", "M-04-AK", "B-21-AS", "C-18-AS", "C-19-AS", "C-20-AS", "C-21-AS", "D-16-AS", "D-17-AS", "D-18-AS", "D-19-AS", "D-20-AS", "D-21-AS", "E-16-AS", "E-17-AS", "E-18-AS", "E-19-AS", "E-20-AS", "E-21-AS", "F-17-AS", "F-18-AS", "F-19-AS", "F-20-AS", "F-21-AS", "G-19-AS", "G-20-AS", "G-21-AS", "A-21-AZ", "A-22-AZ", "A-23-AZ", "B-20-AZ", "B-21-AZ", "B-22-AZ", "B-23-AZ", "C-19-AZ", "C-20-AZ", "C-21-AZ", "Z-22-AZ", "Z-23-AZ", "H-18-BL", "H-19-BL", "J-18-BL", "J-19-BL", "K-17-BL", "K-18-BL", "K-19-BL", "K-20-BL", "K-21-BL", "L-17-BL", "L-18-BL", "L-19-BL", "L-20-BL", "L-21-BL", "M-17-BL", "M-18-BL", "A-22-BS", "A-23-BS", "A-24-BS", "A-25-BS", "A-26-BS", "A-27-BS", "B-21-BS", "B-22-BS", "B-23-BS", "B-24-BS", "B-25-BS", "B-26-BS", "B-27-BS", "B-28-BS", "B-29-BS", "C-21-BS", "C-22-BS", "C-23-BS", "C-24-BS", "C-25-BS", "C-26-BS", "C-27-BS", "C-28-BS", "C-29-BS", "C-30-BS", "C-31-BS", "C-32-BS", "C-33-BS", "D-20-BS", "D-21-BS", "D-22-BS", "D-23-BS", "D-24-BS", "D-25-BS", "D-26-BS", "D-27-BS", "D-28-BS", "D-29-BS", "D-30-BS", "D-31-BS", "D-32-BS", "D-33-BS", "D-34-BS", "D-35-BS", "E-21-BS", "E-22-BS", "E-23-BS", "E-24-BS", "E-25-BS", "E-26-BS", "E-27-BS", "E-28-BS", "E-29-BS", "E-30-BS", "E-31-BS", "E-32-BS", "E-33-BS", "E-34-BS", "E-35-BS", "E-36-BS", "E-37-BS", "E-38-BS", "F-21-BS", "F-22-BS", "F-23-BS", "F-24-BS", "F-25-BS", "F-26-BS", "F-27-BS", "F-28-BS", "F-29-BS", "F-30-BS", "F-31-BS", "F-32-BS", "F-33-BS", "F-34-BS", "F-35-BS", "F-36-BS", "F-37-BS", "F-38-BS", "F-39-BS", "F-40-BS", "F-41-BS", "F-42-BS", "F-43-BS", "G-22-BS", "G-23-BS", "G-24-BS", "G-25-BS", "G-26-BS", "G-27-BS", "G-28-BS", "G-29-BS", "G-30-BS", "G-31-BS", "G-32-BS", "G-33-BS", "G-34-BS", "G-35-BS", "G-36-BS", "G-37-BS", "G-38-BS", "G-39-BS", "G-40-BS", "G-41-BS", "G-42-BS", "G-43-BS", "H-22-BS", "H-23-BS", "H-24-BS", "H-25-BS", "H-26-BS", "H-27-BS", "H-28-BS", "H-29-BS", "H-30-BS", "H-31-BS", "H-32-BS", "H-33-BS", "H-34-BS", "H-35-BS", "H-36-BS", "H-37-BS", "H-38-BS", "H-39-BS", "H-40-BS", "H-41-BS", "J-22-BS", "J-23-BS", "J-24-BS", "J-25-BS", "J-26-BS", "J-27-BS", "J-28-BS", "J-29-BS", "J-30-BS", "J-31-BS", "J-32-BS", "J-33-BS", "J-34-BS", "J-35-BS", "J-36-BS", "J-37-BS", "K-21-BS", "K-22-BS", "K-23-BS", "K-24-BS", "K-25-BS", "K-26-BS", "K-27-BS", "K-28-BS", "K-29-BS", "K-30-BS", "L-20-BS", "L-21-BS", "L-22-BS", "L-23-BS", "L-24-BS", "L-25-BS", "L-26-BS", "L-27-BS", "L-28-BS", "M-25-BS", "M-26-BS", "F-21-HB", "F-22-HB", "G-19-HB", "G-20-HB", "G-21-HB", "G-22-HB", "H-18-HB", "H-19-HB", "H-20-HB", "H-21-HB", "H-22-HB", "J-19-HB", "J-20-HB", "J-21-HB", "J-22-HB", "K-19-HB", "K-20-HB", "K-21-HB", "K-22-HB", "L-21-HB", "F-09-HD", "F-10-HD", "G-06-HD", "G-07-HD", "G-08-HD", "G-09-HD", "G-10-HD", "H-07-HD", "H-08-HD", "H-09-HD", "H-10-HD", "H-11-HD", "J-09-HD", "J-10-HD", "G-06-HF", "G-07-HF", "H-05-HF", "H-06-HF", "H-07-HF", "H-08-HF", "J-05-HF", "J-06-HF", "J-07-HF", "N-01-HG", "N-03-HG", "N-04-HG", "N-05-HG", "O-00-HG", "O-01-HG", "O-02-HG", "O-03-HG", "O-04-HG", "O-05-HG", "O-06-HG", "O-07-HG", "P-00-HG", "P-01-HG", "P-02-HG", "P-03-HG", "P-04-HG", "P-05-HG", "P-06-HG", "P-07-HG", "Q-03-HG", "Q-04-HG", "Q-05-HG", "F-10-HS", "F-11-HS", "F-12-HS", "F-13-HS", "G-10-HS", "G-11-HS", "G-12-HS", "H-11-HS", "H-12-HS", "H-10-JN", "J-09-JN", "J-10-JN", "J-11-JN", "K-09-JN", "K-10-JN", "K-11-JN", "L-09-JN", "L-10-JN", "L-11-JN", "L-12-JN", "M-10-JN", "M-11-JN", "M-12-JN", "F-17-JS", "F-18-JS", "F-19-JS", "G-16-JS", "G-17-JS", "G-18-JS", "G-19-JS", "H-16-JS", "H-17-JS", "H-18-JS", "H-19-JS", "J-16-JS", "J-17-JS", "J-18-JS", "K-16-JS", "K-17-JS", "K-18-JS", "L-05-KT", "L-06-KT", "L-07-KT", "M-05-KT", "M-06-KT", "M-07-KT", "M-08-KT", "N-04-KT", "N-05-KT", "N-06-KT", "N-07-KT", "N-08-KT", "O-05-KT", "O-06-KT", "O-07-KT", "F-12-PT", "F-13-PT", "F-14-PT", "F-15-PT", "G-12-PT", "G-13-PT", "G-14-PT", "G-15-PT", "H-12-PT", "H-14-PT", "H-15-PT", "G-15-RA", "G-16-RA", "G-17-RA", "H-14-RA", "H-15-RA", "H-16-RA", "H-17-RA", "J-14-RA", "J-15-RA", "J-16-RA", "J-17-RA", "K-14-RA", "K-15-RA", "K-16-RA", "K-17-RA", "L-14-RA", "L-15-RA", "L-16-RA", "L-17-RA", "D-16-RH", "D-17-RH", "E-15-RH", "E-16-RH", "E-17-RH", "E-18-RH", "F-15-RH", "F-16-RH", "F-17-RH", "F-18-RH", "F-15-RM", "F-16-RM", "F-17-RM", "G-15-RM", "G-16-RM", "G-17-RM", "H-15-RM", "H-16-RM", "J-11-SM", "J-12-SM", "J-13-SM", "K-11-SM", "K-12-SM", "K-13-SM", "K-14-SM", "L-12-SM", "L-13-SM", "L-14-SM", "E-13-TA", "E-14-TA", "E-15-TA", "F-13-TA", "F-14-TA", "F-15-TA", "G-12-TK", "G-13-TK", "G-14-TK", "H-10-TK", "H-11-TK", "H-12-TK", "H-13-TK", "H-14-TK", "J-10-TK", "J-11-TK", "J-12-TK", "J-13-TK", "J-14-TK", "K-13-TK", "K-14-TK", "L-11-YN", "L-12-YN", "L-13-YN", "L-14-YN", "L-15-YN", "L-16-YN", "L-17-YN", "L-19-YN", "L-20-YN", "L-21-YN", "M-10-YN", "M-11-YN", "M-12-YN", "M-13-YN", "M-14-YN", "M-15-YN", "M-16-YN", "M-17-YN", "M-18-YN", "M-19-YN", "N-11-YN", "N-12-YN", "N-13-YN", "N-14-YN", "N-15-YN", "N-16-YN", "N-17-YN", "N-18-YN", "H-07-YZ", "H-08-YZ", "H-09-YZ", "J-06-YZ", "J-07-YZ", "J-08-YZ", "J-09-YZ", "K-06-YZ", "K-07-YZ", "K-08-YZ", "K-09-YZ", "L-06-YZ", "L-07-YZ", "L-08-YZ", "L-09-YZ", "L-10-YZ", "M-08-YZ", "M-09-YZ", "M-10-YZ", "M-11-YZ", "N-08-YZ", "N-09-YZ", "N-10-YZ", "N-11-YZ", "L-03-ZF", "L-04-ZF", "L-05-ZF", "M-02-ZF", "M-03-ZF", "M-04-ZF", "M-05-ZF", "N-01-ZF", "N-02-ZF", "N-03-ZF", "N-04-ZF", "N-05-ZF", "O-01-ZF", "O-02-ZF", "O-03-ZF" };

        private string m_fileText;
        private List<QSO> m_qsoList;

        private DXCC ER_Dxcc;
        private ModeResolver mr = new ModeResolver();
        private EntityResolver rem;

        private int _qso160;
        private int _qso80;
        private int _qso40;
        private int _qso30;
        private int _qso20;
        private int _qso17;
        private int _qso15;
        private int _qso12;
        private int _qso10;
        private int _qsoCW;
        private int _qsoSSB;

        public int qso160 { get { return _qso160; } }
        public int qso80 { get { return _qso80; } }
        public int qso40 { get { return _qso40; } }
        public int qso30 { get { return _qso30; } }
        public int qso20 { get { return _qso20; } }
        public int qso17 { get { return _qso17; } }
        public int qso15 { get { return _qso15; } }
        public int qso12 { get { return _qso12; } }
        public int qso10 { get { return _qso10; } }

        public int qsoCW { get { return _qsoCW; } }
        public int qsoSSB { get { return _qsoSSB; } }
        
        //patterns
        private string mycall_pattern = @"<station_callsign:(\d{1,4})(?::[a-z]{1})?>";
        private string operator_call_pattern = @"<operator:(\d{1,4})(?::[a-z]{1})?>";
        private string rst_rcvd_pattern = @"<rst_rcvd:(\d{1,4})(?::[a-z]{1})?>";
        private string rst_sent_pattern = @"<rst_sent:(\d{1,4})(?::[a-z]{1})?>";
        private string dxcall_pattern = @"<call:(\d{1,4})(?::[a-z]{1})?>";
        private string date_pattern = @"<qso_date:(\d{1,4})(?::[a-z]{1})?>";
        private string time_pattern = @"<time_on:(\d{1,4})(?::[a-z]{1})?>";
        private string band_pattern = @"<band:(\d{1,4})(?::[a-z]{1})?>";
        private string mode_pattern = @"<mode:(\d{1,4})(?::[a-z]{1})?>";
        private string submode_pattern = @"<submode:(\d{1,4})(?::[a-z]{1})?>";
        private string commant_pattern = @"<comment:(\d{1,4})(?::[a-z]{1})?>";
        private string dxcc_pattern = @"<dxcc:(\d{1,4})(?::[a-z]{1})?>";
        private string freq_pattern = @"<freq:(\d{1,4})(?::[a-z]{1})?>";
        private string srx_pattern = @"<srx_string:(\d{1,4})(?::[a-z]{1})?>";
        private string stx_pattern = @"<stx_string:(\d{1,4})(?::[a-z]{1})?>";
        private string srx_short_pattern = @"<srx:(\d{1,4})(?::[a-z]{1})?>";
        private string stx_short_pattern = @"<stx:(\d{1,4})(?::[a-z]{1})?>";
        private string name_pattern = @"<name:(\d{1,4})(?::[a-z]{1})?>";
        private string country_pattern = @"<country:(\d{1,4})(?::[a-z]{1})?>";
        private string dxlocator_pattern = @"<gridsquare:(\d{1,4})(?::[a-z]{1})?>";
        private string mylocator_pattern = @"<my_gridsquare:(\d{1,4})(?::[a-z]{1})?>";
        private string prop_mode_pattern = @"<prop_mode:(\d{1,4})(?::[a-z]{1})?>";
        private string sat_name_pattern = @"<sat_name:(\d{1,4})(?::[a-z]{1})?>";
        private string soapbox_pattern = @"<soapbox:(\d{1,4})(?::[a-z]{1})?>";
        private string lotw_qsl_sent_pattern = @"<lotw_qsl_sent:(\d{1,4})(?::[a-z]{1})?>";
        private string continent_pattern = @"<cont:(\d{1,4})(?::[a-z]{1})?>";
        private string cqz_pattern = @"<cqz:(\d{1,4})(?::[a-z]{1})?>";
        private string ituz_pattern = @"<ituz:(\d{1,4})(?::[a-z]{1})?>";
        // The activity-program fields are read by name through AdifValue below, so they need no
        // patterns of their own here.

        // The six activity-program fields off one record. Four programs have a field of their own
        // in ADIF; every other program travels in the generic sig / sig_info pair. Before this
        // existed, an imported park or island reference was simply dropped on the floor.
        private static void ReadActivityFields(string row, QSO qso_row)
        {
            qso_row.Iota = Trimmed(AdifValue(row, "iota"));
            qso_row.SotaRef = Trimmed(AdifValue(row, "sota_ref"));
            qso_row.PotaRef = Trimmed(AdifValue(row, "pota_ref"));
            qso_row.WwffRef = Trimmed(AdifValue(row, "wwff_ref"));
            qso_row.MyWwffRef = Trimmed(AdifValue(row, "my_wwff_ref"));
            qso_row.MyPotaRef = Trimmed(AdifValue(row, "my_pota_ref"));
            qso_row.SigInfo = Trimmed(AdifValue(row, "sig_info"));

            // <sig> needs one guard. HolyLogger itself used to export the CONTEST exchange in this
            // field, so re-importing one of its own older files would otherwise show every Holyland
            // square as if it were an activity program. A sig that merely repeats the exchange is
            // that old usage, not a program, and is left where it belongs.
            string sig = Trimmed(AdifValue(row, "sig"));
            if (!string.IsNullOrWhiteSpace(sig)
                && !string.IsNullOrWhiteSpace(qso_row.SRX)
                && string.Equals(sig, qso_row.SRX.Trim(), StringComparison.OrdinalIgnoreCase)
                && string.IsNullOrWhiteSpace(qso_row.SigInfo))
            {
                sig = null;
            }
            qso_row.Sig = sig;

            // A park named in SIG goes to its own column, or his park would be taken for my activation.
            if (IsParkProgram(sig, "WWFF") && !string.IsNullOrWhiteSpace(qso_row.SigInfo))
            {
                if (string.IsNullOrWhiteSpace(qso_row.WwffRef)) qso_row.WwffRef = qso_row.SigInfo;
                qso_row.Sig = qso_row.SigInfo = null;
            }
            else if (IsParkProgram(sig, "POTA") && !string.IsNullOrWhiteSpace(qso_row.SigInfo))
            {
                if (string.IsNullOrWhiteSpace(qso_row.PotaRef)) qso_row.PotaRef = qso_row.SigInfo;
                qso_row.Sig = qso_row.SigInfo = null;
            }

            // MY OWN ACTIVATION: my_sig with my_sig_info, as HolyLogger writes it now (and other loggers
            // do). It wins over sig, which is the other station's. my_sig with no my_sig_info is the
            // contest exchange older HolyLogger files put there, not a program, and is left alone.
            string mySig = Trimmed(AdifValue(row, "my_sig"));
            string mySigInfo = Trimmed(AdifValue(row, "my_sig_info"));
            if (!string.IsNullOrWhiteSpace(mySig) && !string.IsNullOrWhiteSpace(mySigInfo))
            {
                // My park has a column of its own, as in the Activity row.
                if (IsParkProgram(mySig, "WWFF"))
                {
                    if (string.IsNullOrWhiteSpace(qso_row.MyWwffRef)) qso_row.MyWwffRef = mySigInfo;
                }
                else if (IsParkProgram(mySig, "POTA"))
                {
                    if (string.IsNullOrWhiteSpace(qso_row.MyPotaRef)) qso_row.MyPotaRef = mySigInfo;
                }
                else
                {
                    qso_row.Sig = mySig;
                    qso_row.SigInfo = mySigInfo;
                }
            }
        }

        private static bool IsParkProgram(string sig, string program)
            => string.Equals((sig ?? string.Empty).Trim(), program, StringComparison.OrdinalIgnoreCase);

        // ── What the file held but the log could not take ────────────────────────────────────────
        //
        // A record that cannot become a QSO used to disappear: either the INSERT failed on a NOT NULL
        // column and only a count reached the operator, or the parse threw and a counter nobody reads
        // was incremented. Either way the contact was in their file and gone from their log, with no
        // way to find out which one. Every such record is now kept here WITH ITS OWN TEXT, so it can be
        // named, explained, and handed back in a file the operator can correct and import again.
        //
        // Only failing records hold their text. This parser walks a file that can be 70 MB in a 32-bit
        // process, and keeping every record's raw string would undo the memory work above.
        public class RejectedRecord
        {
            public int Number { get; set; }        // 1-based position of the record in the file
            public string Reason { get; set; }     // in plain words, e.g. "no MODE"
            public string Raw { get; set; }        // the record exactly as the file had it
            public string Call { get; set; }       // whatever could be read, to identify it by
            public string Date { get; set; }
            public string Time { get; set; }
            public string Band { get; set; }
            public string Mode { get; set; }
        }

        // A field that was EMPTY in the record and worked out from something else in it. Reported
        // beside the rejections rather than filled in behind the operator's back.
        public class FilledField
        {
            public int Number { get; set; }
            public string Call { get; set; }
            public string Field { get; set; }
            public string Value { get; set; }
            public string From { get; set; }
        }

        // WHAT THE PARSER NO LONGER KEEPS: CountryChange and EntityNote.
        //
        // Both were judgements about whether a QSO's country is right, made while reading the file -
        // and the Log Fixer makes the same judgements about the log a moment later, from its own code.
        // Two authorities on one question is how they came to disagree: the same T9/VE6PR was accepted
        // by the Fixer and proposed for correction by this parser, in two reports read side by side.
        // The Fixer is the authority now and opens by itself after every import. What this class keeps
        // is only what it alone can know - what could not be stored, and what had to be worked out.

        private readonly List<RejectedRecord> m_rejected = new List<RejectedRecord>();
        private readonly List<FilledField> m_filled = new List<FilledField>();

        // THE RECORDS THE "Import Duplicates" OPTION THREW AWAY. With that option off, a repeat of a
        // contact already in the same file is dropped here, before the importer ever sees it - so the
        // file held 100 records, 95 reached the log, and nothing anywhere accounted for the other five.
        // They are kept so the import report can name them: a record that left no trace is one the
        // operator cannot tell from a record that was never read.
        private readonly List<QSO> m_droppedDuplicates = new List<QSO>();

        // ABOVE THIS MANY, THEY ARE COUNTED AND NOT KEPT.
        //
        // Each one held here is a whole QSO the parser has already decided to throw away, and this is a
        // 32-bit program with about 3 GB to live in - which is already holding the parsed file and the
        // log it is importing into. A messy file with 200,000 repeats would have this list carrying
        // 200,000 contacts that exist only to be listed, and that is how an import dies half way
        // through with "out of memory".
        //
        // 10,000 because that is what the report prints; past it the report says "and N more, not
        // listed one by one" and never looks at them. The COUNT is never capped - DroppedDuplicateCount
        // is the true figure, and it is what the report's heading and summary use.
        private const int MaxDroppedKept = 10000;

        private int m_droppedDuplicateCount;

        // Which record is being parsed, so a finding can name it. ParseRawQSO does not take the number.
        private int m_recordBeingParsed;

        // The <COUNTRY> the current record carried - now the value that is KEPT, and the one our own
        // answer is compared against for the report.
        private string m_countryFromFile;

        // Our own dated answer for the current record, kept whether or not it was used, so a
        // disagreement can be reported without being imposed.
        private DXCC m_datedAnswer;

        // The ADIF entity NUMBER the record carried in <DXCC>, when it carried one. The best evidence
        // available for telling a spelling difference from a different country.
        private int m_dxccFromFile;

        // How many records the file actually held. Reported so the operator can see that every one of
        // them was looked at - "none was turned away" means nothing unless it also says out of how many.
        private int m_recordsRead;
        public int RecordsRead { get { return m_recordsRead; } }

        public List<RejectedRecord> GetRejected() { return m_rejected; }
        public List<FilledField> GetFilled() { return m_filled; }

        // ASKED BEFORE EACH RECORD: has the operator pressed Stop? Reading a 77 MB file takes minutes,
        // and until now there was no way out of it. A Func rather than a flag because the answer lives
        // in the importer's BackgroundWorker, which this project knows nothing about.
        //
        // Stopping HERE is the cheapest place to stop: nothing has been written to the log yet, so what
        // it costs is the reading, not the log. Whatever was read before the press is kept and can be
        // stored - the caller decides - and Stopped says which happened.
        public Func<bool> StopRequested { get; set; }

        private bool m_stopped;
        public bool Stopped { get { return m_stopped; } }

        // Empty unless the operator has turned "Import Duplicates" off - with it on, nothing is dropped.
        // The ones it could keep - at most MaxDroppedKept of them. Use DroppedDuplicateCount for how
        // many there really were.
        public List<QSO> GetDroppedDuplicates() { return m_droppedDuplicates; }

        // How many records the option threw away, all told, kept or not.
        public int DroppedDuplicateCount { get { return m_droppedDuplicateCount; } }

        // THE DROPPED COPIES THAT CARRIED A DIFFERENT COMMENT, one list per contact: the record that
        // stays first, then the copies. Keyed by QSO.MatchKey. Empty when nothing was dropped.
        private readonly Dictionary<string, List<QSO>> m_commentCopies = new Dictionary<string, List<QSO>>();
        public Dictionary<string, List<QSO>> GetDroppedCommentCopies() { return m_commentCopies; }

        // The station callsign to fall back on when a record names neither STATION_CALLSIGN nor
        // OPERATOR. Set by the importer to the log's own identity; left empty, such a record is
        // rejected rather than guessed at.
        public string DefaultStationCall { get; set; }

        public HolyLogParser() : this("", Operator.Israeli)
        {

        }

        public HolyLogParser(string rawData, Operator logType, bool isParseDuplicates = true, bool isParseWarc = true)
        {
            m_fileText = rawData;
            LogType = logType;
            IsParseDuplicates = isParseDuplicates;
            IsParseWARC = isParseWarc;

            rem = new EntityResolver();
            m_qsoList = new List<QSO>();
        }

        public void Parse(Action<int> progressCallback = null)
        {
            progressCallback?.Invoke(0);
            PopulateQSOList(progress =>
            {
                int mapped = (int)Math.Floor(progress * 0.9);
                progressCallback?.Invoke(mapped);
            });
            progressCallback?.Invoke(95);
            CalculateResult();
            progressCallback?.Invoke(100);
        }

        private void PopulateQSOList(Action<int> progressCallback = null)
        {
            m_qsoList.Clear();

            // Split into records WITHOUT first building a newline-stripped copy of the ENTIRE file. The
            // old code made three full-file copies (to strip \r\n, \r, \n) plus the header/body/rows
            // copies -- that multiplied peak memory and OutOfMemory'd on large files in this 32-bit
            // process (giant strings also fragment the Large Object Heap). Newlines are stripped per
            // record instead, which yields identical records because ADIF tags (<EOH>/<EOR>/<FIELD:len>)
            // never contain line breaks. Also tolerates a missing <EOH> (headerless ADIF) instead of
            // throwing IndexOutOfRange as the old spliteHeader[1] did.
            // Walk the records IN PLACE rather than cutting the file into pieces first. The old code
            // took a Substring for the body (a second full-size copy) and then Regex.Split'ed that into
            // an array holding a third copy, one string per record - so a 70 MB log needed ~3x its own
            // size in strings all alive at once, in a process with a 2 GB ceiling, and the huge arrays
            // shredded the Large Object Heap. Indexing into the original text costs nothing extra and
            // materialises exactly ONE record at a time.
            const string eohTag = "<EOH>";
            const string eorTag = "<EOR>";
            int eohIndex = m_fileText.IndexOf(eohTag, StringComparison.OrdinalIgnoreCase);
            int pos = eohIndex >= 0 ? eohIndex + eohTag.Length : 0;
            int total = m_fileText.Length;

            int recordNumber = 0;
            int lastReportedProgress = -1;

            // Progress is measured by position in the file instead of by record count, which also drops
            // the extra full pass the old code made just to count the rows up front.
            while (pos < total)
            {
                int eor = m_fileText.IndexOf(eorTag, pos, StringComparison.OrdinalIgnoreCase);
                int end = eor >= 0 ? eor : total;

                if (end > pos)
                {
                    string row = m_fileText.Substring(pos, end - pos);
                    if (!string.IsNullOrWhiteSpace(row))
                    {
                        recordNumber++;
                        m_recordBeingParsed = recordNumber;
                        try
                        {
                            // Strip line breaks from THIS record (the old code stripped them from the
                            // whole file up front). Only touched when the record actually has breaks.
                            string cleanRow = (row.IndexOf('\n') >= 0 || row.IndexOf('\r') >= 0)
                                ? row.Replace("\r", string.Empty).Replace("\n", string.Empty)
                                : row;
                            QSO qso_row = ParseRawQSO(cleanRow);

                            // A record only joins the list once it CAN be stored. What cannot is set
                            // aside with its text and its reason instead of being dropped in silence.
                            if (qso_row == null)
                            {
                                Reject(recordNumber, cleanRow, null, "the record held no fields this program could read");
                            }
                            else
                            {
                                string whatIsMissing = CompleteRequiredFields(qso_row, recordNumber, cleanRow);
                                if (whatIsMissing != null)
                                    Reject(recordNumber, cleanRow, qso_row, whatIsMissing);
                                else
                                    m_qsoList.Add(qso_row);
                            }
                        }
                        catch (Exception ex)
                        {
                            Reject(recordNumber, row, null, "the record could not be read (" + ex.Message + ")");
                        }
                    }
                }

                if (eor < 0) break;
                pos = eor + eorTag.Length;

                int progress = (int)Math.Floor((double)pos * 100 / total);
                if (progress > lastReportedProgress)
                {
                    lastReportedProgress = progress;
                    progressCallback?.Invoke(progress);

                    // Asked once per per-cent of the file rather than once per record: a record is a
                    // few microseconds' work and a hundred thousand delegate calls to answer "no" is a
                    // measurable cost on the one path that must not get slower.
                    if (StopRequested != null && StopRequested())
                    {
                        m_stopped = true;
                        break;
                    }
                }
            }

            // Done with the raw text; the caller may still hold its own reference to it.
            m_recordsRead = recordNumber;
            m_fileText = null;
            if (!IsParseDuplicates)
            {
                // BY THE PROGRAM'S ONE RULE - QSO.MatchKey, the same rule the Log Fixer, the import's
                // merge and Tools > Remove Duplicates all use: callsign, date, band, mode and MINUTE.
                //
                // It used to use HASH, which has no time in it at all, so two contacts with the same
                // station on one band and one mode on one day were one - however many hours apart - and
                // the second was thrown away while the Log Fixer, looking at the very same pair, called
                // them two proper contacts.
                //
                // A record too incomplete to identify (no callsign or no date) has no key, and is KEPT:
                // it cannot be shown to be a repeat of anything, and losing a contact is the failure
                // that matters.
                var kept = new List<QSO>(m_qsoList.Count);
                var firstByKey = new Dictionary<string, QSO>();
                foreach (var q in m_qsoList)
                {
                    string key = QSO.MatchKey(q);
                    QSO first;
                    if (key == null || !firstByKey.TryGetValue(key, out first))
                    {
                        if (key != null) firstByKey[key] = q;
                        kept.Add(q);
                    }
                    else
                    {
                        m_droppedDuplicateCount++;
                        if (m_droppedDuplicates.Count < MaxDroppedKept) m_droppedDuplicates.Add(q);

                        // A COPY WITH A COMMENT OF ITS OWN is not thrown away with its comment. It is
                        // kept beside the record that stays, so the importer can ask which comment the
                        // contact keeps. Only the ones that say something different - a copy repeating
                        // the same words has nothing to add.
                        string c = (q.Comment ?? string.Empty).Trim();
                        if (c.Length > 0 && !string.Equals(c, (first.Comment ?? string.Empty).Trim(),
                                                           StringComparison.OrdinalIgnoreCase))
                        {
                            List<QSO> group;
                            if (!m_commentCopies.TryGetValue(key, out group))
                                m_commentCopies[key] = group = new List<QSO> { first };
                            group.Add(q);
                        }
                    }
                }
                m_qsoList = kept;
            }
            m_qsoList = m_qsoList.OrderBy(p => p.Date).ThenBy(p => p.Time).ToList();
        }

        private void Reject(int number, string raw, QSO partial, string reason)
        {
            m_rejected.Add(new RejectedRecord
            {
                Number = number,
                Reason = reason,
                Raw    = raw,
                Call   = partial != null ? partial.DXCall : null,
                Date   = partial != null ? partial.Date : null,
                Time   = partial != null ? partial.Time : null,
                Band   = partial != null ? partial.Band : null,
                Mode   = partial != null ? partial.Mode : null,
            });
        }

        // The six fields a QSO cannot be stored without - the log's NOT NULL columns. Anything that can
        // be WORKED OUT from the rest of the record is filled in first (and reported); only what is
        // genuinely absent is named, so a file is never rejected over something the record already
        // says in another way.
        //
        // Returns null when the record is complete, otherwise the reason it is not.
        private string CompleteRequiredFields(QSO q, int recordNumber, string row)
        {
            // BAND from FREQ, by the same conversion the QSO editor uses. A file that carries the
            // frequency but not the band - which ADIF fully allows - used to lose EVERY record it had.
            //
            // Whether it is filled in HERE depends on the record: QSO.IsValidBand() already does this
            // for a QSO it validates, so by now it is usually done. What must not depend on that is the
            // REPORT - a band the operator never wrote is a band worked out for them either way, and
            // only the record itself can say which it was.
            bool fileHadBand = !string.IsNullOrWhiteSpace(AdifValue(row, "band"))
                               || row.IndexOf("<band>", StringComparison.OrdinalIgnoreCase) >= 0;  // N1MM
            if (string.IsNullOrWhiteSpace(q.Band) && !string.IsNullOrWhiteSpace(q.Freq))
            {
                string band = convertFreqToBand(NormalizeFreqToMhz(q.Freq) ?? q.Freq);
                if (!string.IsNullOrWhiteSpace(band)) q.Band = band;
            }
            if (!fileHadBand && !string.IsNullOrWhiteSpace(q.Band) && !string.IsNullOrWhiteSpace(q.Freq))
                m_filled.Add(new FilledField
                {
                    Number = recordNumber, Call = q.DXCall,
                    Field = "BAND", Value = q.Band, From = "FREQ " + q.Freq.Trim(),
                });

            // STATION_CALLSIGN from the log's own identity. The record naming neither a station
            // callsign nor an operator is normal in files exported per-station; the log knows whose
            // it is. With no identity to fall back on this stays empty and the record is rejected -
            // the callsign a QSO was made under is not something to invent.
            if (string.IsNullOrWhiteSpace(q.MyCall) && !string.IsNullOrWhiteSpace(DefaultStationCall))
            {
                q.MyCall = DefaultStationCall.Trim().ToUpper();
                m_filled.Add(new FilledField
                {
                    Number = recordNumber, Call = q.DXCall,
                    Field = "STATION_CALLSIGN", Value = q.MyCall, From = "this log's callsign",
                });
            }

            var missing = new List<string>();
            if (string.IsNullOrWhiteSpace(q.DXCall)) missing.Add("CALL (the station worked)");
            if (string.IsNullOrWhiteSpace(q.Date))   missing.Add("QSO_DATE");
            if (string.IsNullOrWhiteSpace(q.Time))   missing.Add("TIME_ON");
            if (string.IsNullOrWhiteSpace(q.Mode))   missing.Add("MODE");
            if (string.IsNullOrWhiteSpace(q.Band))
                missing.Add(string.IsNullOrWhiteSpace(q.Freq)
                    ? "BAND (and no FREQ to work it out from)"
                    : "BAND (FREQ " + q.Freq.Trim() + " is not on a band this program knows)");
            if (string.IsNullOrWhiteSpace(q.MyCall))
                missing.Add("STATION_CALLSIGN (and no OPERATOR, and this log has no callsign of its own)");

            if (missing.Count == 0) return null;
            return "no " + string.Join(", no ", missing);
        }

        public QSO ParseRawQSO(string row)
        {
            if (string.IsNullOrWhiteSpace(row)) return null;

            if (isN1MM(row))
                return ParseN1MMRawQSO(row);

            row = LengthsInLetters(row);

            QSO qso_row = new QSO();
            // Cleared per record, or a record carrying no <COUNTRY> would inherit the one before it.
            m_countryFromFile = null;
            m_datedAnswer = null;
            m_dxccFromFile = 0;
            qso_row.IsAllowWARC = IsParseWARC;
            qso_row.Continent = "";
            qso_row.Operator = "";
            qso_row.Comment = "";
            qso_row.MyLocator = "";
            qso_row.PROP_MODE = "";
            qso_row.SAT_NAME = "";
            qso_row.SRX = "";
            qso_row.STX = "";
            qso_row.Name = "";

            Regex regex = new Regex(band_pattern, RegexOptions.IgnoreCase);
            Match match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Band = Regex.Split(row, band_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).Trim().ToUpper();
            }

            //if the file contains country, let it be the default
            regex = new Regex(country_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Country = Regex.Split(row, country_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                // KEPT SEPARATELY, because qso_row.Country does not survive: the callsign's own prefix
                // answer overwrites it a few lines below, and the dated answer overwrites that at the end.
                // Comparing what we finally stored against qso_row.Country would be comparing our answer
                // with our answer, which is what the first version of this did - and it duly reported
                // that a file naming Russia for a station we stored as European Russia agreed with us.
                m_countryFromFile = qso_row.Country;
            }

            regex = new Regex(dxcall_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.DXCall = Regex.Split(row, dxcall_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).ToUpper();

                //use the callsign to resolve the entity info
                ER_Dxcc = rem.GetDXCC(qso_row.DXCall);

                // THE FILE'S OWN ANSWER STANDS. Ours only fills what the file left empty.
                //
                // This used to overwrite the country the file stated, and the operator was never told.
                // It is their log: a country they recorded is a fact about their contact, and replacing
                // it silently - however good our reason - loses the only copy of what they believed.
                // Where we disagree, nothing is said HERE: the Log Fixer opens after the import and is
                // the one place that judges whether a stored country is right.
                if (string.IsNullOrWhiteSpace(m_countryFromFile) && ER_Dxcc.Name != "Unknown")
                    qso_row.Country = ER_Dxcc.Name;
                qso_row.DXCC = ER_Dxcc.Entity;              // the file's own <dxcc> overrides below
                qso_row.Continent = ER_Dxcc.Continent;      // the file's own <cont> overrides below
                // Default the zones from cty.dat; an explicit <cqz>/<ituz> in the file overrides below.
                if (ER_Dxcc.CqZone > 0) qso_row.CQZone = ER_Dxcc.CqZone.ToString();
                if (ER_Dxcc.ItuZone > 0) qso_row.ITUZone = ER_Dxcc.ItuZone.ToString();
            }

            // If the file contains explicit zones, prefer them over the cty.dat defaults.
            regex = new Regex(cqz_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
                qso_row.CQZone = Regex.Split(row, cqz_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).Trim();

            regex = new Regex(ituz_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
                qso_row.ITUZone = Regex.Split(row, ituz_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).Trim();

            //if the file contains dxcc, prefer it over the EntityResolver
            regex = new Regex(dxcc_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.DXCC = Regex.Split(row, dxcc_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                int fromFileCode;
                if (int.TryParse((qso_row.DXCC ?? string.Empty).Trim(), out fromFileCode) && fromFileCode > 0)
                    m_dxccFromFile = fromFileCode;
            }

            // The file's own CONTINENT, which was not read at all before - the resolver's answer was
            // simply written in. A file that states one is stating it about the operator's contact.
            regex = new Regex(continent_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                string cont = Regex.Split(row, continent_pattern, RegexOptions.IgnoreCase)[2]
                                   .Substring(0, int.Parse(match.Groups[1].Value)).Trim();
                if (cont.Length > 0) qso_row.Continent = cont.ToUpperInvariant();
            }

            

            regex = new Regex(mycall_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.MyCall = Regex.Split(row, mycall_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).ToUpper();
            }
            else
            {
                regex = new Regex(operator_call_pattern, RegexOptions.IgnoreCase);
                match = regex.Match(row);
                if (match.Success)
                {
                    qso_row.MyCall = Regex.Split(row, operator_call_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).ToUpper();
                }
            }

            regex = new Regex(operator_call_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Operator = Regex.Split(row, operator_call_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).ToUpper();
            }

            regex = new Regex(rst_rcvd_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.RST_RCVD = Regex.Split(row, rst_rcvd_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            regex = new Regex(rst_sent_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.RST_SENT = Regex.Split(row, rst_sent_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }
            if (string.IsNullOrWhiteSpace(qso_row.RST_RCVD) && !string.IsNullOrWhiteSpace(qso_row.RST_SENT)) qso_row.RST_RCVD = qso_row.RST_SENT;
            if (string.IsNullOrWhiteSpace(qso_row.RST_SENT) && !string.IsNullOrWhiteSpace(qso_row.RST_RCVD)) qso_row.RST_SENT = qso_row.RST_RCVD;


            regex = new Regex(date_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Date = Regex.Split(row, date_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            // MODE and SUBMODE. GetValidMode answers "which MODE does this value belong to", so PSK31
            // comes back as PSK and USB as SSB. That is exactly right for the mode field - ADIF says MODE
            // must hold a mode, and a file that writes MODE=PSK31 is naming a submode there.
            //
            // It was being applied to the SUBMODE field as well, which destroyed it: every submode was
            // replaced by its own parent, so a log imported with SUBMODE=PSK31, USB or JT65B ended up
            // holding PSK, SSB and JT65 - the mode over again, telling the operator nothing. That is what
            // put "PSK, RTTY, SSB" in the Log Workshop's Submode list, a list of modes with no submode in
            // it. A submode is now stored exactly as the file wrote it.
            string rawMode = null;
            regex = new Regex(mode_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                try
                {
                    rawMode = Regex.Split(row, mode_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).Trim();
                    qso_row.Mode = mr.GetValidMode(rawMode);
                }
                catch
                {

                }
            }

            regex = new Regex(submode_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                try
                {
                    qso_row.SUBMode = Regex.Split(row, submode_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value)).Trim();
                }
                catch
                {

                }
            }

            // A file that named a submode in the MODE field and wrote no SUBMODE of its own: the detail is
            // in rawMode and nowhere else, and dropping it loses the difference between a PSK31 contact and
            // a PSK125 one. Kept only when the record has no submode already, and only when the value
            // really is a submode - which is precisely when GetValidMode returned something else.
            if (string.IsNullOrWhiteSpace(qso_row.SUBMode) && !string.IsNullOrWhiteSpace(rawMode)
                && !string.Equals(rawMode, qso_row.Mode, StringComparison.OrdinalIgnoreCase))
                qso_row.SUBMode = rawMode;


            regex = new Regex(time_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Time = Regex.Split(row, time_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            regex = new Regex(commant_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                try
                {
                    qso_row.Comment = Regex.Split(row, commant_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                }
                catch
                {

                }
            }

            regex = new Regex(dxlocator_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.DXLocator = Regex.Split(row, dxlocator_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            regex = new Regex(mylocator_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.MyLocator = Regex.Split(row, mylocator_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            regex = new Regex(prop_mode_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.PROP_MODE = Regex.Split(row, prop_mode_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            regex = new Regex(sat_name_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.SAT_NAME = Regex.Split(row, sat_name_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            regex = new Regex(srx_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.SRX = Regex.Split(row, srx_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                if (string.IsNullOrWhiteSpace(qso_row.SRX)) qso_row.SRX = "";
            }
            else
            {
                regex = new Regex(srx_short_pattern, RegexOptions.IgnoreCase);
                match = regex.Match(row);
                if (match.Success)
                {
                    qso_row.SRX = Regex.Split(row, srx_short_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                    if (string.IsNullOrWhiteSpace(qso_row.SRX)) qso_row.SRX = "";
                }
            }

            // After SRX: the <sig> guard below has to be able to compare the two.
            ReadActivityFields(row, qso_row);

            regex = new Regex(stx_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.STX = Regex.Split(row, stx_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }
            else
            {
                regex = new Regex(stx_short_pattern, RegexOptions.IgnoreCase);
                match = regex.Match(row);
                if (match.Success)
                {
                    qso_row.STX = Regex.Split(row, stx_short_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                }
            }

            regex = new Regex(freq_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Freq = Regex.Split(row, freq_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
            }

            regex = new Regex(soapbox_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                string sb = Regex.Split(row, soapbox_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                qso_row.SOAPBOX = string.IsNullOrWhiteSpace(sb) ? qso_row.SOAPBOX : sb;
            }

            regex = new Regex(name_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                try
                {
                    qso_row.Name = Regex.Split(row, name_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                }
                catch
                {

                }
            }

            // LoTW sent status. Default to "already sent" (1) so that importing a log from
            // another program (which lacks this field) does not flood the upload queue.
            // When the field IS present (e.g. a HolyLogger export), honour it: Y = sent, N = pending.
            qso_row.LotwStatus = 1;
            regex = new Regex(lotw_qsl_sent_pattern, RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                string val = Regex.Split(row, lotw_qsl_sent_pattern, RegexOptions.IgnoreCase)[2].Substring(0, int.Parse(match.Groups[1].Value));
                qso_row.LotwStatus = val.Trim().Equals("Y", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            }

            // What the file says about each upload service, for the import's question (see QSO.FileLotwSent).
            qso_row.FileLotwSent    = SentStatusFromFile(AdifValue(row, "lotw_qsl_sent"));
            qso_row.FileEqslSent    = SentStatusFromFile(AdifValue(row, "eqsl_qsl_sent"));
            qso_row.FileQrzSent     = SentStatusFromFile(AdifValue(row, "qrzcom_qso_upload_status"));
            qso_row.FileClublogSent = SentStatusFromFile(AdifValue(row, "clublog_qso_upload_status"));

            // Confirmation status from a HolyLogger export, so a re-import (even on another computer)
            // restores every tick. LoTW uses the standard ADIF fields; QRZ uses app fields. Absent on
            // logs from other programs, so these simply stay 0 there.
            // Confirmation status - ONLY official ADIF fields (no private APP_ fields). QRZ.com and Club
            // Log have no standard confirmation field, so they are not read from ADIF (they are restored by
            // re-downloading from those services). Deleted-entity flags are derived and recomputed by the
            // app from the DXCC entity, so they are not read here either.
            qso_row.LotwQslRcvd = AdifYesNo(row, "lotw_qsl_rcvd");
            string lrd = AdifValue(row, "lotw_qslrdate");
            if (!string.IsNullOrWhiteSpace(lrd)) qso_row.LotwQslRDate = lrd.Trim();

            qso_row.EqslQslRcvd = AdifYesNo(row, "eqsl_qsl_rcvd");
            string erd = AdifValue(row, "eqsl_qslrdate");
            if (!string.IsNullOrWhiteSpace(erd)) qso_row.EqslQslRDate = erd.Trim();

            // A received paper / bureau card = the standard QSL_RCVD field.
            qso_row.PaperQslRcvd = AdifYesNo(row, "qsl_rcvd");

            // ADIF STATE: the worked station's primary administrative subdivision (e.g. "CA").
            string st = AdifValue(row, "state");
            if (!string.IsNullOrWhiteSpace(st)) qso_row.State = st.Trim();

            // ADIF QTH: the worked station's town.
            qso_row.Qth = Trimmed(AdifValue(row, "qth"));

            // The award and QSL record the operator built up in whatever program they used before. These
            // used to be dropped: CREDIT_GRANTED is the ARRL's own verdict on what has been awarded, and
            // CNTY is the whole basis of USA-CA. See the QSO properties for what each one means.
            qso_row.CreditGranted = Trimmed(AdifValue(row, "credit_granted"));
            qso_row.Cnty          = Trimmed(AdifValue(row, "cnty"));
            qso_row.QslVia        = Trimmed(AdifValue(row, "qsl_via"));
            qso_row.QslRDate      = Trimmed(AdifValue(row, "qslrdate"));
            qso_row.QslSent       = Trimmed(AdifValue(row, "qsl_sent"));
            qso_row.ContestId     = Trimmed(AdifValue(row, "contest_id"));
            qso_row.TimeOff       = Trimmed(AdifValue(row, "time_off"));
            qso_row.DateOff       = Trimmed(AdifValue(row, "qso_date_off"));
            qso_row.Notes         = Trimmed(AdifValue(row, "notes"));

            // Everything else in the record - every field HolyLogger has no column for - kept verbatim so
            // the operator's log survives the import intact. See QSO.ExtraAdif.
            qso_row.ExtraAdif = ExtraAdifFields(row);

            ResolveCountryForDate(qso_row);
            SetEntityCode(qso_row);

            // THE PARSER NO LONGER JUDGES THE COUNTRY. It used to compare the file's country against
            // its own answer here and report the difference, which made the import a second opinion
            // alongside the Log Fixer - and the two disagreed, because their rules were written twice.
            // One QSO now gets one verdict, from the one tool whose job that is; the Fixer opens by
            // itself the moment an import finishes. What is left in this class is what only IT can
            // know: what the file held, what had to be worked out, and what could not be stored.

            qso_row.StandartizeQSO();
            return qso_row;
        }

        // Country, entity and continent as they stood ON THE DATE OF THE QSO. Run once the whole record
        // is parsed, because the date can appear after the callsign in it.
        //
        // cty.dat has already filled these in above from today's prefix list, which is wrong for an old
        // QSO whose prefix no longer exists (4N1DV was Serbia; the 2012 Olympic prefix 2O12L was
        // England) and for the thousands of callsigns that were somewhere other than their prefix
        // suggests. Club Log knows both, by date - see CountryLookup. When it has nothing to say, or the
        // record carries no usable date, whatever cty.dat decided stands.
        //
        // Zones are deliberately left alone: an imported file's own <cqz>/<ituz> are the operator's
        // record of the contact and are not second-guessed here.
        private void ResolveCountryForDate(QSO qso_row)
        {
            if (qso_row == null || string.IsNullOrWhiteSpace(qso_row.DXCall)) return;

            DateTime when;
            if (!DateTime.TryParseExact((qso_row.Date ?? string.Empty).Trim(), "yyyyMMdd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when))
                return;

            DXCC dated;
            try { dated = CountryLookup.Shared.Resolve(qso_row.DXCall, when); }
            catch { return; }
            if (dated == null || dated.Name == "Unknown") return;

            // KEPT whatever happens: SetEntityCode falls back to it when the file carried no <DXCC>.
            m_datedAnswer = dated;

            // A country the FILE stated is left exactly as it is. The dated answer only fills a gap.
            // It is the better answer more often than not - it knows the date, which a prefix does not -
            // but "better" is not the same as "ours to impose", and the operator is shown both.
            if (!string.IsNullOrWhiteSpace(m_countryFromFile)) return;

            qso_row.Country = dated.Name;
            qso_row.DXCC = dated.Entity;
            if (!string.IsNullOrEmpty(dated.Continent) && dated.Continent != "XX")
                qso_row.Continent = dated.Continent;
        }


        // THE ENTITY NUMBER FOR THE QSO - the country's identity, stored with the contact.
        //
        // THE FILE'S OWN <DXCC> WINS, and it settles arguments nothing else can. A callsign with a
        // stroke has two sides and only one of them says where the station was: W1AW/KP4 is Puerto Rico
        // and 9H5G/C6A is the Bahamas, but FR/TU5KG is Reunion while Club Log registers FR/T for
        // Tromelin - the same shape, opposite answers. When the operator's file already carries the
        // number, none of that has to be reasoned about at all.
        //
        // Failing that, whatever the resolver worked out. 0 means unknown, or a contact that belongs to
        // no entity - a station at sea counts for nobody, and ADIF writes that as 0 too.
        private void SetEntityCode(QSO qso_row)
        {
            if (m_dxccFromFile > 0) { qso_row.DxccCode = m_dxccFromFile; return; }

            DXCC answer = m_datedAnswer ?? ER_Dxcc;
            if (answer == null || !answer.IsDxccEntity) return;
            if (answer.DxccCode > 0) { qso_row.DxccCode = answer.DxccCode; return; }

            try { qso_row.DxccCode = CountryLookup.Shared.EntityCodeForCountry(answer.Name); }
            catch { /* a number is a bonus here, never a reason to lose the QSO */ }
        }

        // An ADIF value with its surrounding blanks gone, and null rather than an empty string, so an
        // absent field and a field written as nothing land in the database the same way.
        private static string Trimmed(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        // Reads one ADIF field's value from a record row (length-prefixed <field:len[:type]>value), or
        // null when the field is absent. Used for the confirmation fields on import.
        private static string AdifValue(string row, string field)
        {
            var m = Regex.Match(row, "<" + field + @":(\d{1,5})(?::[a-zA-Z])?>", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            int len = int.Parse(m.Groups[1].Value);
            int start = m.Index + m.Length;
            if (start >= row.Length) return string.Empty;
            if (start + len > row.Length) len = row.Length - start;
            return row.Substring(start, len);
        }

        // An official ADIF sent / upload-status value as an upload state: Y = 1 (uploaded), Q or R = 0
        // (waiting), I = 2 (ignore). N, M or no field = null: the file does not clearly say, so the
        // import asks. See QSO.FileLotwSent for why N is not taken at its word.
        private static int? SentStatusFromFile(string v)
        {
            if (v == null) return null;
            v = v.Trim();
            if (v.Length == 0) return null;
            switch (char.ToUpperInvariant(v[0]))
            {
                case 'Y': return 1;
                case 'Q':
                case 'R': return 0;
                case 'I': return 2;
                default:  return null;
            }
        }

        // 1 when the ADIF field is present and its value starts with Y, else 0.
        private static int AdifYesNo(string row, string field)
        {
            string v = AdifValue(row, field);
            return v != null && v.Trim().StartsWith("Y", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        }

        // ── lossless import: the fields we do NOT understand ──────────────
        //
        // Every ADIF field this parser maps onto a QSO property - the patterns declared at the top of the
        // class, plus the ones read by name through AdifValue. Anything NOT in here is a field HolyLogger
        // has no column for, and is carried verbatim instead of being dropped (see QSO.ExtraAdif).
        //
        // Keep this list in step with the patterns above: a field added to the parser but forgotten here
        // would be stored twice - once in its own column and once in the carried text - and would then be
        // written out twice on export. (The export side de-duplicates as a second guard.)
        private static readonly HashSet<string> KnownFields = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "station_callsign", "operator", "rst_rcvd", "rst_sent", "call", "qso_date", "time_on",
            "band", "mode", "submode", "comment", "dxcc", "freq", "srx_string", "stx_string",
            "srx", "stx", "name", "country", "gridsquare", "my_gridsquare", "prop_mode",
            "sat_name", "soapbox", "lotw_qsl_sent", "cqz", "ituz",
            "iota", "sota_ref", "pota_ref", "wwff_ref", "my_wwff_ref", "my_pota_ref", "sig", "sig_info", "my_sig", "my_sig_info",
            "lotw_qsl_rcvd", "lotw_qslrdate", "eqsl_qsl_rcvd", "eqsl_qslrdate", "qsl_rcvd", "state",
            "qth",
            // The award / QSL record, each in a column of its own since 8.8.4.
            "credit_granted", "cnty", "qsl_via", "qslrdate", "qsl_sent", "contest_id",
            "time_off", "qso_date_off", "notes",
            // Header fields. They belong to the FILE, not to a QSO, so they are never carried onto one -
            // a record picked up from a file with no <eoh> would otherwise drag the header along with it.
            "adif_ver", "programid", "programversion",
        };

        // One ADIF tag: <field:length> or <field:length:type>. Compiled - it runs over every record of a
        // file that can hold tens of thousands of them. Shared with the exporter (Services.GenerateAdif),
        // which scans records with the same pattern to make sure a carried field is not written twice.
        internal static readonly Regex AdifTagPattern =
            new Regex(@"<([A-Za-z0-9_]+):(\d{1,7})(:[a-zA-Z])?>", RegexOptions.Compiled);

        // SOME PROGRAMS COUNT BYTES, NOT LETTERS (2026-12-27). They write <name:5>Jose with an accent - four
        // letters, five bytes - and the name was read with a piece of the next field, or, at the end of a
        // record, not read at all; a country there even rejected the whole QSO. A length is put right only
        // when, counted in letters, the value would run into the next tag or past the end, and counted in
        // bytes it ends exactly where the value does. A record of plain letters is not touched.
        public static string LengthsInLetters(string row)
        {
            bool plain = true;
            foreach (char c in row) if (c > 127) { plain = false; break; }
            if (plain) return row;

            StringBuilder sb = null;
            int copied = 0, pos = 0;
            while (true)
            {
                Match m = AdifTagPattern.Match(row, pos);
                if (!m.Success) break;
                int start = m.Index + m.Length, len;
                if (!int.TryParse(m.Groups[2].Value, out len)) { pos = start; continue; }
                int right = LettersOf(row, start, len);
                if (right != len)
                {
                    if (sb == null) sb = new StringBuilder(row.Length);
                    sb.Append(row, copied, m.Groups[2].Index - copied).Append(right);
                    copied = m.Groups[2].Index + m.Groups[2].Length;
                }
                pos = Math.Min(row.Length, start + right);
            }
            return sb == null ? row : sb.Append(row, copied, row.Length - copied).ToString();
        }

        private static int LettersOf(string row, int start, int len)
        {
            if (ValueEndsAt(row, start, (long)start + len)) return len;
            int bytes = 0, i = start;
            while (i < row.Length && bytes < len)
            {
                char c = row[i];
                if (char.IsHighSurrogate(c) && i + 1 < row.Length && char.IsLowSurrogate(row[i + 1])) { bytes += 4; i += 2; continue; }
                bytes += c < 0x80 ? 1 : c < 0x800 ? 2 : 3;
                i++;
            }
            return bytes == len && ValueEndsAt(row, start, i) ? i - start : len;
        }

        // Is there no tag inside the value, and after it only spaces up to the next tag or the end?
        private static bool ValueEndsAt(string row, int start, long end)
        {
            if (end > row.Length) return false;
            int i = (int)end;
            while (i < row.Length && char.IsWhiteSpace(row[i])) i++;
            if (i < row.Length && row[i] != '<') return false;
            Match tag = AdifTagPattern.Match(row, start);
            return !tag.Success || tag.Index >= end;
        }

        // The part of an imported record HolyLogger has no column for, returned as raw ADIF text ready to
        // be written straight back out, or null when the record holds nothing beyond what we understand.
        //
        // Each tag is copied out EXACTLY as it arrived, type indicator and all, in its original order - no
        // trimming, no case folding, no re-encoding. A field we do not model is a field we cannot safely
        // tidy, so we do not touch it.
        public static string ExtraAdifFields(string row)
        {
            if (string.IsNullOrEmpty(row)) return null;

            StringBuilder kept = null;
            foreach (Match m in AdifTagPattern.Matches(row))
            {
                if (KnownFields.Contains(m.Groups[1].Value)) continue;

                int len;
                if (!int.TryParse(m.Groups[2].Value, out len) || len < 0) continue;
                int start = m.Index + m.Length;
                if (start > row.Length) continue;

                if (kept == null) kept = new StringBuilder(256);
                if (start + len <= row.Length)
                {
                    // The normal case: tag and value copied byte for byte.
                    kept.Append(row, m.Index, m.Length + len);
                }
                else
                {
                    // A length that runs off the end of the record - a truncated or malformed file. Keep
                    // what is actually there and correct the length, so what we write back stays readable
                    // ADIF rather than a second copy of the same corruption.
                    int actual = row.Length - start;
                    kept.Append('<').Append(m.Groups[1].Value).Append(':').Append(actual)
                        .Append(m.Groups[3].Value).Append('>').Append(row, start, actual);
                }
            }
            return kept == null ? null : kept.ToString();
        }

        public QSO ParseN1MMRawQSO(string row)
        {
            if (string.IsNullOrWhiteSpace(row)) return null;

            QSO qso_row = new QSO();
            qso_row.IsAllowWARC = IsParseWARC;
            qso_row.Continent = "";
            qso_row.Operator = "";
            qso_row.Comment = "";
            qso_row.MyLocator = "";
            qso_row.PROP_MODE = "";
            qso_row.SAT_NAME = "";
            qso_row.SRX = "";
            qso_row.STX = "";
            qso_row.Name = "";

            Regex regex = new Regex(@"<band>(.*)?<", RegexOptions.IgnoreCase);
            Match match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Band = Regex.Split(row, @"<band>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }

            regex = new Regex(@"<call>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.DXCall = Regex.Split(row, @"<call>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();

                //use the callsign to resolve the entity info
                ER_Dxcc = rem.GetDXCC(qso_row.DXCall);

                qso_row.Country = ER_Dxcc.Name != "Unknown" ? ER_Dxcc.Name : qso_row.Country;
                qso_row.DXCC = ER_Dxcc.Entity;
                qso_row.Continent = ER_Dxcc.Continent;

            }

            regex = new Regex(@"<mycall>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.MyCall = Regex.Split(row, @"<mycall>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }
            else
            {
                regex = new Regex(@"<operator>(.*)?<", RegexOptions.IgnoreCase);
                match = regex.Match(row);
                if (match.Success)
                {
                    qso_row.MyCall = Regex.Split(row, @"<operator>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
                }
            }

            regex = new Regex(@"<operator>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Operator = Regex.Split(row, @"<operator>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }

            regex = new Regex(@"<rcv>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.RST_RCVD = Regex.Split(row, @"<rcv>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }

            regex = new Regex(@"<snt>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.RST_SENT = Regex.Split(row, @"<snt>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }
            if (string.IsNullOrWhiteSpace(qso_row.RST_RCVD) && !string.IsNullOrWhiteSpace(qso_row.RST_SENT)) qso_row.RST_RCVD = qso_row.RST_SENT;
            if (string.IsNullOrWhiteSpace(qso_row.RST_SENT) && !string.IsNullOrWhiteSpace(qso_row.RST_RCVD)) qso_row.RST_SENT = qso_row.RST_RCVD;


            regex = new Regex(@"<timestamp>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Date = Regex.Split(Regex.Split(row, @"<timestamp>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper(), " ")[0].Replace("-","");
            }

            regex = new Regex(@"<mode>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                try
                {
                    qso_row.Mode = mr.GetValidMode(Regex.Split(row, @"<mode>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper());
                }
                catch
                {

                }
            }

            regex = new Regex(@"<timestamp>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Time = Regex.Split(Regex.Split(row, @"<timestamp>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper(), " ")[1].Replace(":", "");
            }

            regex = new Regex(@"<comment>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                try
                {
                    qso_row.Comment = Regex.Split(row, @"<comment>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
                }
                catch
                {

                }
            }

            regex = new Regex(@"<gridsquare>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.DXLocator = Regex.Split(row, @"<gridsquare>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }

            regex = new Regex(@"<rcvnr>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.SRX = Regex.Split(row, @"<rcvnr>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
                if (string.IsNullOrWhiteSpace(qso_row.SRX)) qso_row.SRX = "";
            }
            
            regex = new Regex(@"<exchangel>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.STX = Regex.Split(row, @"<exchangel>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }
            else
            {
                regex = new Regex(@"<sntnr>(.*)?<", RegexOptions.IgnoreCase);
                match = regex.Match(row);
                if (match.Success)
                {
                    qso_row.STX = Regex.Split(row, @"<sntnr>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
                }
            }

            regex = new Regex(@"<txfreq>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                qso_row.Freq = Regex.Split(row, @"<txfreq>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
            }

            regex = new Regex(@"<name>(.*)?<", RegexOptions.IgnoreCase);
            match = regex.Match(row);
            if (match.Success)
            {
                try
                {
                    qso_row.Name = Regex.Split(row, @"<name>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper();
                }
                catch
                {

                }
            }
            ResolveCountryForDate(qso_row);
            qso_row.StandartizeQSO();
            return qso_row;
        }

        private bool isN1MM(string row)
        {
            Regex regex = new Regex(@"<app>(.*)?<", RegexOptions.IgnoreCase);
            Match match = regex.Match(row);
            if (match.Success)
            {
                return Regex.Split(row, @"<app>(.*)?<", RegexOptions.IgnoreCase)[1].Trim().ToUpper() == "N1MM";
            }
            return false;
        }

        private void CalculateResult()
        {
            StringBuilder log = new StringBuilder();
            IEnumerable<QSO> validQSOs = null;
            if (LogType == Operator.Foreign)
            {
                //validQSOs = m_qsoList.Where(p => p.IsValid && p.IsIsraeli).DistinctBy(p => p.HASH);
                validQSOs = m_qsoList.Where(p => p.IsValid).DistinctBy(p => p.HASH);
            }
            else if (LogType == Operator.Israeli)
            {
                validQSOs = m_qsoList.Where(p => p.IsValid).DistinctBy(p => p.HASH);
            }
            _validQsos = validQSOs.Count();

            log.Append("You sent a total of "); log.Append(m_qsoList.Count()); log.Append(" QSO's, "); log.Append(validQSOs.Count()); log.Append(" are valid\r\n");
            log.Append("-----------------------------------------------------------------------------------------------------------\r\n");

            int single_point = validQSOs.Count(p => p.Band.Contains("10") || p.Band.Contains("15") || p.Band.Contains("20"));
            int double_point = validQSOs.Count(p => p.Band.Contains("40") || p.Band.Contains("80") || p.Band.Contains("160"));

            int extra_points = 0;

            DateTime dt;

            foreach (var qso in validQSOs)
            {
                if (DateTime.TryParseExact(qso.Time, "HHmmss", CultureInfo.CurrentCulture, DateTimeStyles.None, out dt))
                {
                    if (dt.TimeOfDay > new TimeSpan(17, 0, 0) && dt.TimeOfDay < new TimeSpan(21, 0, 0))
                    {
                        if (qso.Band.Contains("10") || qso.Band.Contains("15") || qso.Band.Contains("20"))
                        {
                            extra_points += 1;
                        }
                        else if (qso.Band.Contains("40") || qso.Band.Contains("80") || qso.Band.Contains("160"))
                        {
                            extra_points += 2;
                        }
                    }
                }
            }

            int total_points = extra_points + single_point + double_point * 2;
            _points = total_points;

            _qso160 = validQSOs.Count(p => p.Band.Contains("160"));
            _qso80 = validQSOs.Count(p => p.Band.Contains("80"));
            _qso40 = validQSOs.Count(p => p.Band.Contains("40"));
            _qso30 = validQSOs.Count(p => p.Band.Contains("30"));
            _qso20 = validQSOs.Count(p => p.Band.Contains("20"));
            _qso17 = validQSOs.Count(p => p.Band.Contains("17"));
            _qso15 = validQSOs.Count(p => p.Band.Contains("15"));
            _qso12 = validQSOs.Count(p => p.Band.Contains("12"));
            _qso10 = validQSOs.Count(p => p.Band.Contains("10"));

            _qsoCW = validQSOs.Count(p => p.Mode.Contains("CW"));
            _qsoSSB = validQSOs.Count(p => p.Mode.Contains("SSB"));


            log.Append("You get a score of: "); log.Append(total_points); log.Append(" points\r\n");
            log.Append("-----------------------------------------------------------------------------------------------------------\r\n");

            //var DistinctContacts10 = validQSOs.Where(p => p.Band.Contains("10")).DistinctBy(p => p.HASH);
            //log.Append(DistinctContacts10.Count()); log.Append(" distinct Contacts on 10m\r\n");
            //var DistinctContacts15 = validQSOs.Where(p => p.Band.Contains("15")).DistinctBy(p => p.HASH);
            //log.Append(DistinctContacts15.Count()); log.Append(" distinct Contacts on 15m\r\n");
            //var DistinctContacts20 = validQSOs.Where(p => p.Band.Contains("20")).DistinctBy(p => p.HASH);
            //log.Append(DistinctContacts20.Count()); log.Append(" distinct Contacts on 20m\r\n");
            //var DistinctContacts40 = validQSOs.Where(p => p.Band.Contains("40")).DistinctBy(p => p.HASH);
            //log.Append(DistinctContacts40.Count()); log.Append(" distinct Contacts on 40m\r\n");
            //var DistinctContacts80 = validQSOs.Where(p => p.Band.Contains("80")).DistinctBy(p => p.HASH);
            //log.Append(DistinctContacts80.Count()); log.Append(" distinct Contacts on 80m\r\n");
            //var DistinctContacts160 = validQSOs.Where(p => p.Band.Contains("160")).DistinctBy(p => p.HASH);
            //log.Append(DistinctContacts160.Count()); log.Append(" distinct Contacts on 160m\r\n");
            //int AllBandContacts = DistinctContacts10.Count() + DistinctContacts15.Count() + DistinctContacts20.Count() + DistinctContacts40.Count() + DistinctContacts80.Count() + DistinctContacts160.Count();
            //log.Append("-----------------------------------------------------------------------------------------------------------\r\n");

            var DistinctSquares10 = validQSOs.Where(p => p.Band.Contains("10") && p.IsIsraeli).DistinctBy(p => p.SRX.ToLower());
            log.Append(DistinctSquares10.Count()); log.Append(" distinct squares on 10m\r\n");
            var DistinctSquares15 = validQSOs.Where(p => p.Band.Contains("15") && p.IsIsraeli).DistinctBy(p => p.SRX.ToLower());
            log.Append(DistinctSquares15.Count()); log.Append(" distinct squares on 15m\r\n");
            var DistinctSquares20 = validQSOs.Where(p => p.Band.Contains("20") && p.IsIsraeli).DistinctBy(p => p.SRX.ToLower());
            log.Append(DistinctSquares20.Count()); log.Append(" distinct squares on 20m\r\n");
            var DistinctSquares40 = validQSOs.Where(p => p.Band.Contains("40") && p.IsIsraeli).DistinctBy(p => p.SRX.ToLower());
            log.Append(DistinctSquares40.Count()); log.Append(" distinct squares on 40m\r\n");
            var DistinctSquares80 = validQSOs.Where(p => p.Band.Contains("80") && p.IsIsraeli).DistinctBy(p => p.SRX.ToLower());
            log.Append(DistinctSquares80.Count()); log.Append(" distinct squares on 80m\r\n");
            var DistinctSquares160 = validQSOs.Where(p => p.Band.Contains("160") && p.IsIsraeli).DistinctBy(p => p.SRX.ToLower());
            log.Append(DistinctSquares160.Count()); log.Append(" distinct squares on 160m\r\n");
            int AllBandSquares = DistinctSquares10.Count() + DistinctSquares15.Count() + DistinctSquares20.Count() + DistinctSquares40.Count() + DistinctSquares80.Count() + DistinctSquares160.Count();
            _workedSquers = AllBandSquares;

            //log.Append(AllBandSquares); log.Append(" squares in all bands\r\n");
            log.Append("-----------------------------------------------------------------------------------------------------------\r\n");
            int IsraeliOn10 = DistinctSquares10.Count() > 0 ? 1 : 0;
            int IsraeliOn15 = DistinctSquares15.Count() > 0 ? 1 : 0;
            int IsraeliOn20 = DistinctSquares20.Count() > 0 ? 1 : 0;
            int IsraeliOn40 = DistinctSquares40.Count() > 0 ? 1 : 0;
            int IsraeliOn80 = DistinctSquares80.Count() > 0 ? 1 : 0;
            int IsraeliOn160 = DistinctSquares160.Count() > 0 ? 1 : 0;
            int AllBandIsraeliStations = IsraeliOn10 + IsraeliOn15 + IsraeliOn20 + IsraeliOn40 + IsraeliOn80 + IsraeliOn160;
            //log.Append("You have contacted Israeli stations on "); log.Append(AllBandIsraeliStations); log.Append(" bands\r\n");

            var DistinctDXCC10 = validQSOs.Where(p => p.Band.Contains("10") && !p.IsIsraeli).DistinctBy(p => p.DXCC.ToLower());
            log.Append(DistinctDXCC10.Count()); log.Append(" distinct DXCC on 10m\r\n");
            var DistinctDXCC15 = validQSOs.Where(p => p.Band.Contains("15") && !p.IsIsraeli).DistinctBy(p => p.DXCC.ToLower());
            log.Append(DistinctDXCC15.Count()); log.Append(" distinct DXCC on 15m\r\n");
            var DistinctDXCC20 = validQSOs.Where(p => p.Band.Contains("20") && !p.IsIsraeli).DistinctBy(p => p.DXCC.ToLower());
            log.Append(DistinctDXCC20.Count()); log.Append(" distinct DXCC on 20m\r\n");
            var DistinctDXCC40 = validQSOs.Where(p => p.Band.Contains("40") && !p.IsIsraeli).DistinctBy(p => p.DXCC.ToLower());
            log.Append(DistinctDXCC40.Count()); log.Append(" distinct DXCC on 40m\r\n");
            var DistinctDXCC80 = validQSOs.Where(p => p.Band.Contains("80") && !p.IsIsraeli).DistinctBy(p => p.DXCC.ToLower());
            log.Append(DistinctDXCC80.Count()); log.Append(" distinct DXCC on 80m\r\n");
            var DistinctDXCC160 = validQSOs.Where(p => p.Band.Contains("160") && !p.IsIsraeli).DistinctBy(p => p.DXCC.ToLower());
            log.Append(DistinctDXCC160.Count()); log.Append(" distinct DXCC on 160m\r\n");
            int AllBandDXCC = DistinctDXCC10.Count() + DistinctDXCC15.Count() + DistinctDXCC20.Count() + DistinctDXCC40.Count() + DistinctDXCC80.Count() + DistinctDXCC160.Count();
            //log.Append(AllBandDXCC); log.Append(" DXCC in all bands\r\n");
            log.Append("-----------------------------------------------------------------------------------------------------------\r\n");

            if (LogType == Operator.Foreign)
            {
                log.Append(AllBandSquares); log.Append(" squares in all bands\r\n");
                log.Append("You have contacted Israeli stations on "); log.Append(AllBandIsraeliStations); log.Append(" bands\r\n");
                log.Append("-----------------------------------------------------------------------------------------------------------\r\n");
                _result = total_points * (AllBandSquares + AllBandDXCC);// + AllBandIsraeliStations);
                //_mults = AllBandSquares;// + AllBandIsraeliStations;
                _mults = AllBandSquares + AllBandDXCC;// + AllBandIsraeliStations;
            }
            else if (LogType == Operator.Israeli)
            {
                log.Append(AllBandSquares); log.Append(" squares in all bands\r\n");
                log.Append(AllBandDXCC); log.Append(" DXCC entities in all bands\r\n");
                log.Append("You have contacted Israeli stations on "); log.Append(AllBandIsraeliStations); log.Append(" bands\r\n");
                log.Append("-----------------------------------------------------------------------------------------------------------\r\n");
                _result = total_points * (AllBandSquares + AllBandIsraeliStations + AllBandDXCC);
                _mults = AllBandSquares + AllBandIsraeliStations + AllBandDXCC;
            }
            log.Append("Your total score is "); log.Append(_result); log.Append("\r\n");
            log.Append("\r\n"); log.Append("\r\n"); log.Append("Thank you for sending the log. Good luck in the contest");
            _description = log.ToString();
        }
        
        public List<QSO> GetRawQSO()
        {
            return m_qsoList;
        }

        public string getErrors()
        {
            var invalidQSOs = m_qsoList.Where(p => !p.IsValid);
            StringBuilder s = new StringBuilder();
            foreach (QSO qso in invalidQSOs)
            {
                s.Append(qso.ERROR);
                s.Append("\r\n");
            }
            return s.ToString();
        }

        // THE FREQUENCY IS MEGAHERTZ AND NOTHING ELSE. convertFreqToBand below has to guess whether a
        // number is MHz, kHz or Hz, because it reads ADIF written by a dozen other programs - and that
        // guess is wrong for the main window, whose frequency box is always MHz. A radio on 7.036 MHz
        // with the satellite shift added showed 1975.036, which that function read as 1975 kHz and
        // called 160M. There is no amateur band at 1975 MHz (the allocations jump from 23cm to 13cm),
        // so the honest answer is no band at all, and an empty Band box says exactly that.
        //
        // One behaviour goes with the strict reading: "2.4" in the box is 2.4 MHz, which is no band,
        // where the guessing version read it as 2.4 GHz and answered 13CM. A box in MHz cannot have it
        // both ways, and 2400.2 - what a 13cm operator's box actually holds - is answered below.
        public static string convertMhzToBand(string freqMhz)
        {
            double mhz;
            if (!double.TryParse((freqMhz ?? string.Empty).Trim(), NumberStyles.Float,
                                 CultureInfo.InvariantCulture, out mhz) || mhz <= 0) return string.Empty;

            foreach (var edge in BandEdgesMhz)
                if (mhz >= edge.Low && mhz <= edge.High) return edge.Band;
            return string.Empty;   // between the bands: say so rather than name the nearest one
        }

        /// <summary>One amateur band and its edges in MHz, both edges inside the band.</summary>
        public sealed class BandEdge
        {
            public string Band { get; }
            public double Low { get; }
            public double High { get; }
            public BandEdge(string band, double low, double high) { Band = band; Low = low; High = high; }
        }

        // The bands convertMhzToBand knows, lowest first. Kept as a table so the frequency box can also
        // name the NEAREST band when a typed frequency falls between them.
        // The satellite bands are in the units a transverter operator's box holds them: 2400.2 up and
        // 10489.7 down are QO-100's own frequencies, not a mis-scaled HF number.
        public static readonly BandEdge[] BandEdgesMhz =
        {
            new BandEdge("160M", 1.8, 2),
            new BandEdge("80M", 3.5, 4),
            new BandEdge("60M", 5, 5.4),
            new BandEdge("40M", 7, 7.3),
            new BandEdge("30M", 10, 10.15),
            new BandEdge("20M", 14, 14.35),
            new BandEdge("17M", 18, 18.168),
            new BandEdge("15M", 21, 21.45),
            new BandEdge("12M", 24.89, 24.99),
            new BandEdge("10M", 28, 29.7),
            new BandEdge("6M", 50, 54),
            new BandEdge("4M", 70, 71),
            new BandEdge("2M", 144, 148),
            new BandEdge("1.25M", 222, 225),
            new BandEdge("70CM", 420, 450),
            new BandEdge("33CM", 902, 928),
            new BandEdge("23CM", 1240, 1300),
            new BandEdge("13CM", 2300, 2450),
            new BandEdge("9CM", 3300, 3500),
            new BandEdge("6CM", 5650, 5925),
            new BandEdge("3CM", 10000, 10500),
            new BandEdge("1.2CM", 24000, 24250),
        };

        public static string convertFreqToBand(string freq)
        {
            double parsedFreq;
            CultureInfo provider = CultureInfo.InvariantCulture;

            //if (freq.IndexOf(".") > 0)
            //    freq = freq.Substring(0, freq.IndexOf("."));
            //if (freq.IndexOf(",") > 0)
            //    freq = freq.Substring(0, freq.IndexOf(","));

            if (!double.TryParse(freq, NumberStyles.Number, provider, out parsedFreq)) return string.Empty;
            if (parsedFreq < 1000)
            {
                if (parsedFreq >= 1.8 && parsedFreq <= 2) return "160M";
                if (parsedFreq >= 2.4 && parsedFreq <= 2.5) return "13CM";
                if (parsedFreq >= 3.5 && parsedFreq <= 4) return "80M";
                if (parsedFreq >= 5 && parsedFreq <= 5.4) return "60M";
                if (parsedFreq >= 7 && parsedFreq <= 7.3) return "40M";
                if (parsedFreq >= 10 && parsedFreq <= 10.15) return "30M";
                if (parsedFreq >= 14 && parsedFreq <= 14.35) return "20M";
                if (parsedFreq >= 18 && parsedFreq <= 18.168) return "17M";
                if (parsedFreq >= 21 && parsedFreq <= 21.45) return "15M";
                if (parsedFreq >= 24.89 && parsedFreq <= 24.99) return "12M";
                if (parsedFreq >= 28 && parsedFreq <= 29.7) return "10M";
                if (parsedFreq >= 50 && parsedFreq <= 54) return "6M";
                if (parsedFreq >= 70 && parsedFreq <= 71) return "4M";
                if (parsedFreq >= 144 && parsedFreq <= 148) return "2M";
                if (parsedFreq >= 222 && parsedFreq <= 225) return "1.25M";
                if (parsedFreq >= 420 && parsedFreq <= 450) return "70CM";
                if (parsedFreq >= 902 && parsedFreq <= 928) return "33CM";
            }
            else if (parsedFreq < 1000000)
            {
                // 23cm read as MHz. It cannot go in the branch above (1296 is not under 1000) and it is
                // not really kHz either - but 1240..1300 kHz is longwave broadcast, no amateur band, so
                // the only reading of a number like 1296 that means anything here is megahertz. Exactly
                // the same trick the 2400..2500 line below has always used for 13cm.
                if (parsedFreq >= 1240 && parsedFreq <= 1300) return "23CM";
                if (parsedFreq >= 1800 && parsedFreq <= 2000) return "160M";
                if (parsedFreq >= 2400 && parsedFreq <= 2500) return "13CM";
                if (parsedFreq >= 3500 && parsedFreq <= 4000) return "80M";
                if (parsedFreq >= 5000 && parsedFreq <= 5400) return "60M";
                if (parsedFreq >= 7000 && parsedFreq <= 7300) return "40M";
                if (parsedFreq >= 10000 && parsedFreq <= 10150) return "30M";
                if (parsedFreq >= 14000 && parsedFreq <= 14350) return "20M";
                if (parsedFreq >= 18000 && parsedFreq <= 18168) return "17M";
                if (parsedFreq >= 21000 && parsedFreq <= 21450) return "15M";
                if (parsedFreq >= 24890 && parsedFreq <= 24990) return "12M";
                if (parsedFreq >= 28000 && parsedFreq <= 29700) return "10M";
                if (parsedFreq >= 50000 && parsedFreq <= 54000) return "6M";
                if (parsedFreq >= 70000 && parsedFreq <= 71000) return "4M";
                if (parsedFreq >= 144000 && parsedFreq <= 148000) return "2M";
                if (parsedFreq >= 222000 && parsedFreq <= 225000) return "1.25M";
                if (parsedFreq >= 420000 && parsedFreq <= 450000) return "70CM";
                if (parsedFreq >= 902000 && parsedFreq <= 928000) return "33CM";

                if (parsedFreq >= 18000 && parsedFreq <= 20000) return "160M";
                if (parsedFreq >= 24000 && parsedFreq <= 25000) return "13CM";
                if (parsedFreq >= 35000 && parsedFreq <= 40000) return "80M";
                if (parsedFreq >= 50000 && parsedFreq <= 54000) return "60M";
                if (parsedFreq >= 70000 && parsedFreq <= 73000) return "40M";
                if (parsedFreq >= 100000 && parsedFreq <= 101500) return "30M";
                if (parsedFreq >= 140000 && parsedFreq <= 143500) return "20M";
                if (parsedFreq >= 180000 && parsedFreq <= 181680) return "17M";
                if (parsedFreq >= 210000 && parsedFreq <= 214500) return "15M";
                if (parsedFreq >= 248900 && parsedFreq <= 249900) return "12M";
                if (parsedFreq >= 280000 && parsedFreq <= 297000) return "10M";
                if (parsedFreq >= 500000 && parsedFreq <= 540000) return "6M";
                if (parsedFreq >= 700000 && parsedFreq <= 710000) return "4M";
            }
            else if (parsedFreq < 10000000)
            {
                if (parsedFreq >= 18000 && parsedFreq <= 20000) return "160M";
                if (parsedFreq >= 24000 && parsedFreq <= 25000) return "13CM";
                if (parsedFreq >= 35000 && parsedFreq <= 40000) return "80M";
                if (parsedFreq >= 50000 && parsedFreq <= 54000) return "60M";
                if (parsedFreq >= 70000 && parsedFreq <= 73000) return "40M";
                if (parsedFreq >= 100000 && parsedFreq <= 101500) return "30M";
                if (parsedFreq >= 140000 && parsedFreq <= 143500) return "20M";
                if (parsedFreq >= 180000 && parsedFreq <= 181680) return "17M";
                if (parsedFreq >= 210000 && parsedFreq <= 214500) return "15M";
                if (parsedFreq >= 248900 && parsedFreq <= 249900) return "12M";
                if (parsedFreq >= 280000 && parsedFreq <= 297000) return "10M";
                if (parsedFreq >= 500000 && parsedFreq <= 540000) return "6M";
                if (parsedFreq >= 700000 && parsedFreq <= 710000) return "4M";
                if (parsedFreq >= 1440000 && parsedFreq <= 1480000) return "2M";
                if (parsedFreq >= 4200000 && parsedFreq <= 4500000) return "70CM";
            }
            else if (parsedFreq < 1000000000)
            {
                if (parsedFreq >= 1800000 && parsedFreq <= 2000000) return "160M";
                if (parsedFreq >= 2400000 && parsedFreq <= 2500000) return "13CM";
                if (parsedFreq >= 3500000 && parsedFreq <= 4000000) return "80M";
                if (parsedFreq >= 5000000 && parsedFreq <= 5400000) return "60M";
                if (parsedFreq >= 7000000 && parsedFreq <= 7300000) return "40M";
                if (parsedFreq >= 10000000 && parsedFreq <= 10150000) return "30M";
                if (parsedFreq >= 14000000 && parsedFreq <= 14350000) return "20M";
                if (parsedFreq >= 18000000 && parsedFreq <= 18168000) return "17M";
                if (parsedFreq >= 21000000 && parsedFreq <= 21450000) return "15M";
                if (parsedFreq >= 24890000 && parsedFreq <= 24990000) return "12M";
                if (parsedFreq >= 28000000 && parsedFreq <= 29700000) return "10M";
                if (parsedFreq >= 50000000 && parsedFreq <= 54000000) return "6M";
                if (parsedFreq >= 70000000 && parsedFreq <= 71000000) return "4M";
                if (parsedFreq >= 144000000 && parsedFreq <= 148000000) return "2M";
                if (parsedFreq >= 222000000 && parsedFreq <= 225000000) return "1.25M";
                if (parsedFreq >= 420000000 && parsedFreq <= 450000000) return "70CM";
                if (parsedFreq >= 902000000 && parsedFreq <= 928000000) return "33CM";
            }
            if (parsedFreq < 100000000) //n1mm
            {
                if (parsedFreq >= 180000 && parsedFreq <= 200000) return "160M";
                if (parsedFreq >= 240000 && parsedFreq <= 250000) return "13CM";
                if (parsedFreq >= 350000 && parsedFreq <= 400000) return "80M";
                if (parsedFreq >= 500000 && parsedFreq <= 540000) return "60M";
                if (parsedFreq >= 700000 && parsedFreq <= 730000) return "40M";
                if (parsedFreq >= 1000000 && parsedFreq <= 1015000) return "30M";
                if (parsedFreq >= 1400000 && parsedFreq <= 1435000) return "20M";
                if (parsedFreq >= 1800000 && parsedFreq <= 1816800) return "17M";
                if (parsedFreq >= 2100000 && parsedFreq <= 2145000) return "15M";
                if (parsedFreq >= 2489000 && parsedFreq <= 2499000) return "12M";
                if (parsedFreq >= 2800000 && parsedFreq <= 2970000) return "10M";
                if (parsedFreq >= 5000000 && parsedFreq <= 5400000) return "6M";
                if (parsedFreq >= 7000000 && parsedFreq <= 7100000) return "4M";
                if (parsedFreq >= 14400000 && parsedFreq <= 14800000) return "2M";
                if (parsedFreq >= 42000000 && parsedFreq <= 45000000) return "70CM";
            }
            return string.Empty;
        }

        // Every band the program works, in the order an operator thinks of them: longest wavelength
        // first, HF then VHF/UHF/microwave. This is the vocabulary offered wherever a band is CHOSEN
        // rather than derived from a frequency - the Bad-QSO editor, and the main window's Band box
        // when there is no frequency to derive it from - so the two cannot offer different bands.
        public static readonly string[] KnownBands =
            { "160M", "80M", "60M", "40M", "30M", "20M", "17M", "15M", "12M", "10M",
              "6M", "4M", "2M", "1.25M", "70CM", "33CM", "23CM", "13CM" };

        // A representative frequency for a band, in MHz.
        //
        // These used to be returned in kHz ("14200" for 20M) while the rest of the program - the CAT
        // and cluster setters, TB_Frequency, convertFreqToBand - all speak MHz. Since this fills in
        // QSO.Freq whenever a QSO has a band but no frequency, every such QSO was stored a thousand
        // times too high, and was then written into ADIF uploads as if it were MHz.
        // Where the operators are on each band, per mode: {CW/data, phone}. An empty phone entry means
        // the band has no phone segment at all (30m is CW and data only), and the CW figure is used.
        //
        // These are the frequencies a QSO logged by band+mode alone is credited to. They are an
        // estimate of where the contact was, never a measurement - see BandModeToFreq.
        private static readonly Dictionary<string, string[]> BandSpotFreqs =
            new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "160M",  new[] { "1.81",     "1.85"     } },
            { "80M",   new[] { "3.55",     "3.75"     } },
            { "60M",   new[] { "5.332",    "5.3585"   } },
            { "40M",   new[] { "7.03",     "7.185"    } },
            { "30M",   new[] { "10.116",   ""         } },   // no phone on 30m
            { "20M",   new[] { "14.035",   "14.225"   } },
            { "17M",   new[] { "18.08",    "18.13"    } },
            { "15M",   new[] { "21.035",   "21.275"   } },
            { "12M",   new[] { "24.905",   "24.95"    } },
            { "10M",   new[] { "28.035",   "28.385"   } },
            { "6M",    new[] { "50.09",    "50.125"   } },
            { "2M",    new[] { "144.05",   "144.2"    } },
            { "1.25M", new[] { "222.05",   "222.1"    } },
            { "70CM",  new[] { "432.05",   "432.1"    } },
            { "33CM",  new[] { "902.05",   "902.1"    } },
            { "23CM",  new[] { "1296.05",  "1296.1"   } },
        };

        // The modes worked in the phone part of a band. Everything else - CW, and every digital mode -
        // sits in the CW/data segment, so it takes the CW figure. That is an approximation for digital
        // (FT8 on 20m is 14.074, not 14.035) but it puts the QSO in the right segment of the right band,
        // which is what a frequency guessed from a band can honestly claim.
        private static bool IsPhoneMode(string mode)
        {
            if (string.IsNullOrWhiteSpace(mode)) return false;
            switch (mode.Trim().ToUpperInvariant())
            {
                case "SSB": case "USB": case "LSB": case "FM": case "AM": case "PH": case "PHONE":
                    return true;
                default:
                    return false;
            }
        }

        // A frequency to stand in for a QSO that has a band and a mode but no frequency of its own.
        // Falls back to the band's single representative frequency for bands with no per-mode figure
        // (4m and 13cm), and to nothing at all for a band it does not know.
        public static string BandModeToFreq(string band, string mode)
        {
            if (string.IsNullOrWhiteSpace(band)) return string.Empty;

            string[] pair;
            if (!BandSpotFreqs.TryGetValue(band.Trim(), out pair))
                return convertBandToFreq(band);

            bool phone = IsPhoneMode(mode);
            string wanted = phone ? pair[1] : pair[0];
            return !string.IsNullOrEmpty(wanted) ? wanted : (phone ? pair[0] : pair[1]);
        }

        // On VHF and up these are the band's CALLING frequency, where the operators actually are, rather
        // than a round number near the edge: 2m gave 145 (the FM repeater segment) and 70cm gave 433,
        // when a QSO logged by band alone is far more likely to have been an SSB/CW contact around
        // 144.200 / 432.100. HF is left as it always was.
        public static string convertBandToFreq(string band)
        {
            if (band == null) return string.Empty;

            if (band.ToLower() == "160m") return "1.8";
            if (band.ToLower() == "80m") return "3.6";
            if (band.ToLower() == "60m") return "5.36";
            if (band.ToLower() == "40m") return "7.1";
            if (band.ToLower() == "30m") return "10.1";
            if (band.ToLower() == "20m") return "14.2";
            if (band.ToLower() == "17m") return "18.1";
            if (band.ToLower() == "15m") return "21.3";
            if (band.ToLower() == "12m") return "24.9";
            if (band.ToLower() == "10m") return "28.4";
            if (band.ToLower() == "6m") return "50.11";      // DX calling (50.125 is the USA one)
            // Was "7m" - a band that does not exist and that nothing could ever ask for, so 4m QSOs
            // logged by band alone came back with no frequency at all.
            if (band.ToLower() == "4m") return "70.2";
            if (band.ToLower() == "2m") return "144.2";
            if (band.ToLower() == "1.25m") return "222.1";
            if (band.ToLower() == "70cm") return "432.1";
            if (band.ToLower() == "33cm") return "902.1";
            if (band.ToLower() == "23cm") return "1296.1";
            if (band.ToLower() == "13cm") return "2400";     // no calling frequency given for 13cm
            return string.Empty;
        }

        // A frequency string as ADIF wants it: MHz, plain decimal, invariant culture.
        //
        // Every upload path (eQSL, QRZ, Club Log, LoTW) and the ADIF export ultimately write QSO.Freq
        // into a <freq:> tag, which the spec defines as MHz. Logs imported from other programs - and
        // QSOs stored back when convertBandToFreq above returned kHz - can carry values like "14200",
        // which as MHz puts the contact thousands of MHz outside its own band. Those are scaled down.
        // Returns null when the text is not a usable number, so the caller can decide what to do.
        public static string NormalizeFreqToMhz(string freq)
        {
            if (string.IsNullOrWhiteSpace(freq)) return null;

            double mhz;
            if (!double.TryParse(freq.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out mhz))
                return null;
            if (mhz <= 0) return null;
            if (mhz >= 1000 && !IsMicrowaveMhz(mhz)) mhz /= 1000.0;     // kHz -> MHz
            if (mhz >= 1000 && !IsMicrowaveMhz(mhz)) return null;       // Hz, or nonsense - do not guess

            return mhz.ToString("0.######", CultureInfo.InvariantCulture);
        }

        // "1000 or more means kHz" holds right up to 23cm, where the MHz figure is itself four digits:
        // 1296.1 MHz is a real frequency on a real band, and dividing it put the QSO on 1.2961 MHz -
        // longwave, where no amateur has ever worked anybody. Only these two windows are exempt, so a
        // stray "14200" from an import is still read as 14.2 MHz exactly as before.
        private static bool IsMicrowaveMhz(double mhz)
        {
            return (mhz >= 1240 && mhz <= 1300)      // 23cm
                || (mhz >= 2300 && mhz <= 2500);     // 13cm
        }

        public static bool IsIsraeliStation(string callsign)
        {
            return !string.IsNullOrWhiteSpace(callsign) && (callsign.StartsWith("4X", true, System.Globalization.CultureInfo.CurrentCulture) || callsign.StartsWith("4Z", true, System.Globalization.CultureInfo.CurrentCulture));
        }

        

        public enum Operator
        {
            Israeli = 0, Foreign
        }
    }
}
