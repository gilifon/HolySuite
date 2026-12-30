using System.Xml.Linq;

namespace HolyLogger.Tests
{
    // The DX Locator box takes only the station's own grid, never the country's center (4Z1TL, 2026-12-30).
    public static class QrzNoGridTests
    {
        static XDocument Answer(string more)
            => XDocument.Parse("<QRZDatabase xmlns=\"http://xmldata.qrz.com\"><Callsign><call>4X1ZQ</call>" + more + "</Callsign></QRZDatabase>");

        [Test] public static void Only_a_grid_that_QRZ_sent_counts()
        {
            Check.True(MainWindow.GridInQrzAnswer(Answer("")) == null, "a free account gets none");
            Check.True(MainWindow.GridInQrzAnswer(Answer("<grid> </grid>")) == null, "an empty one is none");
            Check.Equal("KM72KC", MainWindow.GridInQrzAnswer(Answer("<grid>KM72kc</grid>")), "the station's own");
        }
    }
}
