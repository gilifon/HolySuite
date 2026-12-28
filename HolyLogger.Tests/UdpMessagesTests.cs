using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HolyParser;

namespace HolyLogger.Tests
{
    // THE MESSAGES SENT TO AND READ FROM OTHER PROGRAMS OVER UDP: the WSJT-X format (numbers with
    // the high byte first, texts with their length in front), N1MM's contact text, and the one
    // ADIF record cut out of what another program sends.
    public static class UdpMessagesTests
    {
        static string Hex(IEnumerable<byte> bytes) { return string.Join(" ", bytes.Select(b => b.ToString("X2"))); }

        static QSO SampleQso()
        {
            return new QSO
            {
                MyCall = "4X1AA", DXCall = "K1ABC", Date = "20261204", Time = "123456",
                Band = "20M", Mode = "CW", RST_SENT = "599", RST_RCVD = "579"
            };
        }

        [Test] public static void The_example_send_lines_are_complete_and_switched_off()
        {
            var lines = UdpBroadcastStore.Examples();
            Check.Equal(4, lines.Count);
            Check.Equal(4, lines.Select(l => l.Port).Distinct().Count());   // one number on every line looks like a rule
            foreach (var line in lines)
            {
                Check.Equal(false, line.IsOn);
                Check.Equal(true, line.PortNumber > 0);
                System.Net.IPAddress address;
                Check.Equal(true, System.Net.IPAddress.TryParse(line.Address, out address));
            }
        }

        [Test] public static void Numbers_are_written_high_byte_first_and_read_back_the_same()
        {
            var bytes = new List<byte>();
            UdpMessages.WriteUInt32BE(bytes, 0x01020304);
            UdpMessages.WriteUInt64BE(bytes, 0x1122334455667788UL);
            Check.Equal("01 02 03 04 11 22 33 44 55 66 77 88", Hex(bytes));

            int pos = 0;
            byte[] data = bytes.ToArray();
            Check.Equal(0x01020304u, UdpMessages.ReadUInt32BE(data, ref pos));
            Check.Equal(4, pos);
            Check.Equal(0x1122334455667788UL, UdpMessages.ReadUInt64BE(data, ref pos));
            Check.Equal(12, pos);
        }

        [Test] public static void A_text_is_written_with_its_length_in_front_and_read_back_the_same()
        {
            var bytes = new List<byte>();
            UdpMessages.WriteUtf8(bytes, "CQ");
            UdpMessages.WriteUtf8(bytes, "");
            UdpMessages.WriteUtf8(bytes, null);
            UdpMessages.WriteUtf8(bytes, "ש");          // one Hebrew letter = two bytes
            Check.Equal("00 00 00 02 43 51 00 00 00 00 FF FF FF FF 00 00 00 02 D7 A9", Hex(bytes));

            int pos = 0;
            byte[] data = bytes.ToArray();
            Check.Equal("CQ", UdpMessages.ReadUtf8String(data, ref pos));
            Check.Equal("", UdpMessages.ReadUtf8String(data, ref pos));
            Check.Equal("", UdpMessages.ReadUtf8String(data, ref pos), "a missing text reads as empty");
            Check.Equal("ש", UdpMessages.ReadUtf8String(data, ref pos));
            Check.Equal(data.Length, pos);
        }

        [Test] public static void Messages_without_a_contact_are_not_taken_for_one()
        {
            // Heartbeat, status with no DX call, and decode, as JTDX sends them all the time.
            foreach (uint type in new uint[] { 0, 1, 2 })
            {
                var bytes = new List<byte>();
                UdpMessages.WriteUInt32BE(bytes, 0xADBCCBDA);
                UdpMessages.WriteUInt32BE(bytes, 2);
                UdpMessages.WriteUInt32BE(bytes, type);
                UdpMessages.WriteUtf8(bytes, "JTDX");
                UdpMessages.WriteUInt64BE(bytes, 21074000);
                UdpMessages.WriteUtf8(bytes, "FT8");
                UdpMessages.WriteUtf8(bytes, "");
                QSO none = new HolyLogParser().ParseRawQSO(Encoding.UTF8.GetString(bytes.ToArray()));
                Check.Equal(false, UdpMessages.HoldsContact(none), "message type " + type);
            }

            // A real logged contact still counts.
            byte[] logged = UdpMessages.BuildWsjtxLoggedAdif("<call:5>K1ABC<band:3>20M<mode:3>FT8<eor>");
            string record = UdpMessages.ExtractAdifRecord(Encoding.UTF8.GetString(logged));
            Check.Equal(true, UdpMessages.HoldsContact(new HolyLogParser().ParseRawQSO(record)));
        }

        [Test] public static void A_cut_off_message_is_refused_and_not_read_past_its_end()
        {
            int pos = 0;
            bool threw = false;
            try { UdpMessages.ReadUInt32BE(new byte[] { 1, 2, 3 }, ref pos); } catch (FormatException) { threw = true; }
            Check.True(threw, "three bytes are not a number");

            pos = 0; threw = false;
            try { UdpMessages.ReadUtf8String(new byte[] { 0, 0, 0, 9, 65, 66 }, ref pos); } catch (FormatException) { threw = true; }
            Check.True(threw, "a text longer than the message");
        }

        [Test] public static void The_logged_QSO_message_for_WSJTX_listeners()
        {
            byte[] msg = UdpMessages.BuildWsjtxLoggedAdif("<call:5>K1ABC<eor>");
            string head = "AD BC CB DA 00 00 00 02 00 00 00 0C 00 00 00 0A " + Hex(Encoding.ASCII.GetBytes("HolyLogger")) + " 00 00 00 12 ";
            Check.Equal(head + Hex(Encoding.ASCII.GetBytes("<call:5>K1ABC<eor>")), Hex(msg));
        }

        static byte[] Status(uint magic, uint type, string id, ulong dialHz, string mode, string dxCall)
        {
            var b = new List<byte>();
            UdpMessages.WriteUInt32BE(b, magic);
            UdpMessages.WriteUInt32BE(b, 2);
            UdpMessages.WriteUInt32BE(b, type);
            UdpMessages.WriteUtf8(b, id);
            UdpMessages.WriteUInt64BE(b, dialHz);
            UdpMessages.WriteUtf8(b, mode);
            UdpMessages.WriteUtf8(b, dxCall);
            return b.ToArray();
        }

        [Test] public static void The_WSJTX_status_message_gives_the_DX_call_and_the_frequency()
        {
            string call; double mhz;
            Check.True(UdpMessages.TryParseWsjtxStatus(Status(0xADBCCBDA, 1, "WSJT-X", 14074000, "FT8", "K1ABC"), out call, out mhz), "a good status");
            Check.Equal("K1ABC", call);
            Check.Near(14.074, mhz, 1e-9);

            Check.True(UdpMessages.TryParseWsjtxStatus(Status(0xADBCCBDA, 1, null, 50313000, "FT8", "4X1AA"), out call, out mhz), "a status with no program name");
            Check.Equal("4X1AA", call);
            Check.Near(50.313, mhz, 1e-9);

            Check.False(UdpMessages.TryParseWsjtxStatus(Status(0xADBCCBDA, 1, "WSJT-X", 14074000, "FT8", ""), out call, out mhz), "no DX call chosen");
            Check.False(UdpMessages.TryParseWsjtxStatus(Status(0xADBCCBDA, 2, "WSJT-X", 14074000, "FT8", "K1ABC"), out call, out mhz), "another kind of message");
            Check.False(UdpMessages.TryParseWsjtxStatus(Status(0x12345678, 1, "WSJT-X", 14074000, "FT8", "K1ABC"), out call, out mhz), "not a WSJT-X message");
            Check.False(UdpMessages.TryParseWsjtxStatus(null, out call, out mhz), "nothing");
            Check.False(UdpMessages.TryParseWsjtxStatus(new byte[11], out call, out mhz), "too short");
        }

        [Test] public static void N1MM_time_is_written_with_dashes_and_colons()
        {
            Check.Equal("2026-12-04 12:34:56", UdpMessages.N1mmTimestamp(new QSO { Date = "20261204", Time = "123456" }));
            Check.Equal("2026-12-04 12:34:00", UdpMessages.N1mmTimestamp(new QSO { Date = "20261204", Time = "1234" }));
            Check.Equal("2026-12-04 12:34:56", UdpMessages.N1mmTimestamp(new QSO { Date = "2026-12-04", Time = "12:34:56" }));
            Check.Equal("2026-12-04 00:00:00", UdpMessages.N1mmTimestamp(new QSO { Date = "20261204", Time = null }));

            // With no date the time of now is used: it must still have the same shape.
            string now = UdpMessages.N1mmTimestamp(new QSO());
            DateTime parsed;
            Check.True(DateTime.TryParseExact(now, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture,
                                              System.Globalization.DateTimeStyles.None, out parsed), "shape of the time of now: " + now);
        }

        [Test] public static void Digits_and_XML_marks()
        {
            Check.Equal("20261204", UdpMessages.Digits("2026-12-04"));
            Check.Equal("", UdpMessages.Digits(null));
            Check.Equal("", UdpMessages.Digits("abc"));
            Check.Equal("a &amp; b &lt;c&gt;", UdpMessages.Xml("a & b <c>"));
            Check.Equal("", UdpMessages.Xml(null));
        }

        [Test] public static void The_N1MM_contact_text()
        {
            QSO qso = SampleQso();
            Check.Equal(
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><contactinfo><app>N1MM</app>" +
                "<timestamp>2026-12-04 12:34:56</timestamp><mycall>4X1AA</mycall><operator>4X1AA</operator>" +
                "<call>K1ABC</call><band>20M</band><mode>CW</mode><snt>599</snt><rcv>579</rcv></contactinfo>",
                UdpMessages.BuildN1mmContactInfo(qso), "the short form, operator taken from my call");

            qso.Operator = "4Z5SL";
            qso.DXLocator = "FN42";
            qso.Name = "Tom & Jerry";
            qso.Comment = "<test>";
            Check.Equal(
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><contactinfo><app>N1MM</app>" +
                "<timestamp>2026-12-04 12:34:56</timestamp><mycall>4X1AA</mycall><operator>4Z5SL</operator>" +
                "<call>K1ABC</call><band>20M</band><mode>CW</mode><snt>599</snt><rcv>579</rcv>" +
                "<gridsquare>FN42</gridsquare><name>Tom &amp; Jerry</name><comment>&lt;test&gt;</comment></contactinfo>",
                UdpMessages.BuildN1mmContactInfo(qso), "the long form");
        }

        [Test] public static void One_ADIF_record_is_cut_out_of_what_another_program_sends()
        {
            Check.Equal("<call:5>K1ABC<band:3>20m",
                        UdpMessages.ExtractAdifRecord("<adif_ver:5>3.1.4\r\n<programid:6>WSJT-X\r\n<EOH>\r\n<call:5>K1ABC\r\n<band:3>20m <EOR>\r\n").TrimEnd(),
                        "with a header");
            Check.Equal("<call:5>K1ABC<band:3>20m", UdpMessages.ExtractAdifRecord("<call:5>K1ABC<band:3>20m<eor>"), "without a header");
            Check.Equal("<call:5>K1ABC", UdpMessages.ExtractAdifRecord("some words <call:5>K1ABC<eor><call:5>W2XYZ<eor>"), "only the first record");

            Check.Equal(null, UdpMessages.ExtractAdifRecord(null));
            Check.Equal(null, UdpMessages.ExtractAdifRecord(""));
            Check.Equal(null, UdpMessages.ExtractAdifRecord("<call:5>K1ABC"), "no end of record");
            Check.Equal(null, UdpMessages.ExtractAdifRecord("<eor><call:5>K1ABC"), "the end comes before any field");
            Check.Equal(null, UdpMessages.ExtractAdifRecord("<adif_ver:5>3.1.4<eoh>"), "a header alone");
        }

        [Test] public static void The_ADIF_text_of_one_QSO_holds_that_QSO()
        {
            string adif = UdpMessages.BuildAdifRecord(SampleQso());
            Check.True(adif != null, "there is a text");
            string record = UdpMessages.ExtractAdifRecord(adif);
            Check.True(record != null, "it holds one record");
            Check.True(record.Contains("<call:5>K1ABC"), "the callsign: " + record);
            Check.True(record.Contains("<station_callsign:5>4X1AA"), "my callsign: " + record);
            Check.True(record.Contains("<qso_date:8>20261204"), "the date: " + record);
            Check.True(record.Contains("<time_on:6>123456"), "the time: " + record);
        }
    }
}
