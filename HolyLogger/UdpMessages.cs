using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using HolyParser;
using System.Net;
using System.Windows;
using System.Collections.ObjectModel;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HolyLogger
{
    // The messages HolyLogger sends to and reads from other programs over UDP (WSJT-X, N1MM and plain
    // ADIF): building them and taking them apart. No sockets here - only the bytes and the text.
    internal static class UdpMessages
    {
        // ── THE FORMATS ─────────────────────────────────────────────────────────────────────────

        // The program's own ADIF writer, for this one contact. Header and all: a receiver that reads
        // ADIF handles the header, and the program's own reader skips past <eoh>.
        internal static string BuildAdifRecord(QSO qso)
        {
            try { return Services.GenerateAdif(new List<QSO> { qso }); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        // WSJT-X "Logged ADIF" (type 12): magic, schema, type, who is sending, then the ADIF text.
        internal static byte[] BuildWsjtxLoggedAdif(string adif)
        {
            var body = new List<byte>(adif.Length + 64);
            WriteUInt32BE(body, 0xADBCCBDA);
            WriteUInt32BE(body, 2);            // schema
            WriteUInt32BE(body, 12);           // Logged ADIF
            WriteUtf8(body, "HolyLogger");     // Id - who is sending
            WriteUtf8(body, adif);
            return body.ToArray();
        }

        // N1MM+'s <contactinfo>. The tag names are the ones HolyLogParser.ParseN1MMRawQSO reads, so a
        // second copy of HolyLogger listening on that port stores exactly this contact.
        internal static string BuildN1mmContactInfo(QSO qso)
        {
            var xml = new StringBuilder(400);
            xml.Append("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
            xml.Append("<contactinfo>");
            xml.Append("<app>N1MM</app>");
            xml.Append("<timestamp>").Append(Xml(N1mmTimestamp(qso))).Append("</timestamp>");
            xml.Append("<mycall>").Append(Xml(qso.MyCall)).Append("</mycall>");
            xml.Append("<operator>").Append(Xml(string.IsNullOrWhiteSpace(qso.Operator) ? qso.MyCall : qso.Operator)).Append("</operator>");
            xml.Append("<call>").Append(Xml(qso.DXCall)).Append("</call>");
            xml.Append("<band>").Append(Xml(qso.Band)).Append("</band>");
            xml.Append("<mode>").Append(Xml(qso.Mode)).Append("</mode>");
            xml.Append("<snt>").Append(Xml(qso.RST_SENT)).Append("</snt>");
            xml.Append("<rcv>").Append(Xml(qso.RST_RCVD)).Append("</rcv>");
            if (!string.IsNullOrWhiteSpace(qso.DXLocator))
                xml.Append("<gridsquare>").Append(Xml(qso.DXLocator)).Append("</gridsquare>");
            if (!string.IsNullOrWhiteSpace(qso.Name))
                xml.Append("<name>").Append(Xml(qso.Name)).Append("</name>");
            if (!string.IsNullOrWhiteSpace(qso.Comment))
                xml.Append("<comment>").Append(Xml(qso.Comment)).Append("</comment>");
            xml.Append("</contactinfo>");
            return xml.ToString();
        }

        // "yyyy-MM-dd HH:mm:ss" - the shape ParseN1MMRawQSO splits on a space and strips the dashes
        // and colons from. The log's own date and time are used when they can be read; otherwise now.
        internal static string N1mmTimestamp(QSO qso)
        {
            string date = Digits(qso.Date);
            string time = Digits(qso.Time);
            if (date.Length >= 8)
            {
                if (time.Length < 6) time = (time + "000000").Substring(0, 6);
                return date.Substring(0, 4) + "-" + date.Substring(4, 2) + "-" + date.Substring(6, 2)
                     + " " + time.Substring(0, 2) + ":" + time.Substring(2, 2) + ":" + time.Substring(4, 2);
            }
            return DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        internal static string Digits(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            var sb = new StringBuilder(text.Length);
            foreach (char c in text) if (char.IsDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        internal static string Xml(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }

        // ── QDataStream, the way WSJT-X writes it: big-endian, and a string is its byte count then
        //    its UTF-8 bytes. These are the mirror of the readers in MainWindow.HolyClusterUdp.cs.

        internal static void WriteUInt32BE(List<byte> to, uint value)
        {
            to.Add((byte)(value >> 24));
            to.Add((byte)(value >> 16));
            to.Add((byte)(value >> 8));
            to.Add((byte)value);
        }

        internal static void WriteUInt64BE(List<byte> to, ulong value)
        {
            WriteUInt32BE(to, (uint)(value >> 32));
            WriteUInt32BE(to, (uint)value);
        }

        internal static void WriteUtf8(List<byte> to, string text)
        {
            if (text == null) { WriteUInt32BE(to, 0xFFFFFFFF); return; }   // QDataStream's null string
            byte[] bytes = Encoding.UTF8.GetBytes(text);
            WriteUInt32BE(to, (uint)bytes.Length);
            to.AddRange(bytes);
        }

        // Parses a WSJT-X Status datagram, extracting the DX callsign and dial frequency (as MHz).
        // Returns false for anything that isn't a Status message with a callsign.
        internal static bool TryParseWsjtxStatus(byte[] data, out string dxCall, out double freqMhz)
        {
            dxCall = null;
            freqMhz = 0;
            if (data == null || data.Length < 12) return false;

            int pos = 0;
            uint magic = ReadUInt32BE(data, ref pos);
            if (magic != WsjtxMagic) return false;
            ReadUInt32BE(data, ref pos);                 // schema version - accept any
            uint type = ReadUInt32BE(data, ref pos);
            if (type != WsjtxStatusType) return false;   // only the Status message carries the highlighted spot

            ReadUtf8String(data, ref pos);               // Id (e.g. "WSJT-X") - skip
            ulong dialHz = ReadUInt64BE(data, ref pos);  // Dial Frequency (Hz)
            ReadUtf8String(data, ref pos);               // Mode - skip (we leave the logger's mode alone)
            dxCall = ReadUtf8String(data, ref pos);      // DX call - what we want

            freqMhz = dialHz / 1000000.0;
            return !string.IsNullOrWhiteSpace(dxCall);
        }

        internal static uint ReadUInt32BE(byte[] d, ref int p)
        {
            if (p + 4 > d.Length) throw new FormatException("WSJT-X datagram truncated (u32).");
            uint v = ((uint)d[p] << 24) | ((uint)d[p + 1] << 16) | ((uint)d[p + 2] << 8) | d[p + 3];
            p += 4;
            return v;
        }

        internal static ulong ReadUInt64BE(byte[] d, ref int p)
        {
            ulong hi = ReadUInt32BE(d, ref p);
            ulong lo = ReadUInt32BE(d, ref p);
            return (hi << 32) | lo;
        }

        internal static string ReadUtf8String(byte[] d, ref int p)
        {
            uint size = ReadUInt32BE(d, ref p);
            if (size == 0xFFFFFFFF) return string.Empty;   // QDataStream null string
            if (size > (uint)(d.Length - p)) throw new FormatException("WSJT-X string length overruns datagram.");
            string s = Encoding.UTF8.GetString(d, p, (int)size);
            p += (int)size;
            return s;
        }

        // Did the reader find a contact in the message? It gives back an empty QSO for a message that
        // holds none, so the callsign is what tells the two apart.
        internal static bool HoldsContact(QSO qso)
        {
            return qso != null && !string.IsNullOrWhiteSpace(qso.DXCall);
        }

        internal static string ExtractAdifRecord(string data)
        {
            if (string.IsNullOrEmpty(data)) return null;

            int start = 0;
            int eoh = data.IndexOf("<eoh>", StringComparison.OrdinalIgnoreCase);
            if (eoh >= 0) start = eoh + 5;

            int eor = data.IndexOf("<eor>", start, StringComparison.OrdinalIgnoreCase);
            if (eor < 0) return null;

            Match first = AdifRecordStartRegex.Match(data, start);
            if (!first.Success || first.Index >= eor) return null;

            // Without the <eor> itself, exactly as the file reader hands a record over, and with the
            // line breaks taken out so a record written over several lines reads the same.
            string record = data.Substring(first.Index, eor - first.Index);
            return record.Replace("\r", string.Empty).Replace("\n", string.Empty);
        }

        internal const uint WsjtxMagic = 0xADBCCBDA;
        internal const uint WsjtxStatusType = 1;

        // Cuts a single ADIF record out of a datagram: everything after an <eoh> header if there is one,
        // starting at the first real ADIF field (a tag with a length, e.g. "<call:5>"), up to the <eor>.
        // Returns null when the datagram holds no ADIF record at all, which is how the status, decode
        // and heartbeat datagrams of WSJT-X are passed over.
        internal static readonly Regex AdifRecordStartRegex = new Regex(@"<[A-Za-z_][A-Za-z0-9_]*:\d", RegexOptions.Compiled);
    }
}
