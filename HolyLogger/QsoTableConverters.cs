using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // How the log table shows a QSO: date, time, band color and the LoTW mark.
    // (These small classes are used from the XAML of the main window, the QSO editor and the Log Workshop.)

    // THE LOG TABLE'S DATE WITH A TWO-DIGIT YEAR (his request, 2026-12-03): 03-12-26, to narrow the column.
    // DISPLAY ONLY, and only in the main log table. The QSO keeps yyyyMMdd; export, uploads and Ctrl+C (the
    // column's ClipboardContentBinding is the raw Date) are untouched; and QsoDateDisplayConverter, which the
    // QSO editor and the Log Workshop also use to READ BACK an edited date, keeps the full year.
    public class QsoShortDateDisplayConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length == 8 && DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("dd-MM-yy", CultureInfo.InvariantCulture);
            return value;
        }

        // Never edited: the log table is read-only.
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }

    public class QsoDateDisplayConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length == 8 && DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
            {
                return dt.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
            }

            return value;
        }

        // Used when a Date cell is edited (the log grid is read-only, so this never runs there).
        // Anything that is not a date we recognise is REJECTED - DoNothing leaves the stored value
        // alone rather than writing a typo into the log.
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string typed = (value as string)?.Trim();
            if (string.IsNullOrWhiteSpace(typed)) return System.Windows.Data.Binding.DoNothing;

            string[] accepted = { "dd-MM-yyyy", "dd/MM/yyyy", "dd.MM.yyyy", "yyyyMMdd", "yyyy-MM-dd" };
            if (DateTime.TryParseExact(typed, accepted, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

            return System.Windows.Data.Binding.DoNothing;
        }
    }

    // The QSO time as the log shows it: HH:mm:ss.
    //
    // The seconds have always been stored - the entry clock writes HHmmss - and they were only ever
    // dropped on the way to the screen. They are shown now, because a contact is identified by its
    // second as well as its minute.
    //
    // An imported file that logged only to the minute leaves a 4-character HHmm in the database
    // (Log4OM writes those). That is shown as HH:mm:00 rather than left as bare digits, so a column
    // of times still reads as one column.
    public class QsoTimeDisplayConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                if (raw.Length == 6 && DateTime.TryParseExact(raw, "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                    return dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);

                if (raw.Length == 4 && DateTime.TryParseExact(raw, "HHmm", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime hm))
                    return hm.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            }

            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }

    // Time for EDITING, as opposed to the display converter above.
    //
    // The display drops the seconds ("08:54"), which is right for reading a log and wrong for editing
    // one: committing that back would store 08:54:00 and quietly destroy the logged seconds. This
    // shows the full HH:mm:ss so nothing is lost by opening the cell.
    public class QsoTimeEditConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string raw = value as string;
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length == 6 &&
                DateTime.TryParseExact(raw, "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            return value;
        }

        // Anything that is not a time we recognise is REJECTED (DoNothing keeps the stored value)
        // rather than written through - a log is worth more than a typo.
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string typed = (value as string)?.Trim();
            if (string.IsNullOrWhiteSpace(typed)) return System.Windows.Data.Binding.DoNothing;

            string[] accepted = { "HH:mm:ss", "HH:mm", "HHmmss", "HHmm" };
            if (DateTime.TryParseExact(typed, accepted, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime dt))
                return dt.ToString("HHmmss", CultureInfo.InvariantCulture);

            return System.Windows.Data.Binding.DoNothing;
        }
    }

    // True when this callsign is a known LoTW uploader, so the log table can flag it the way the
    // cluster already flags a spotted station.
    //
    // Returns a BOOL rather than a brush on purpose: the caller turns it into a colour through a
    // DynamicResource, so the marking follows a theme change. A brush handed back from here would be
    // resolved once and then stay whatever colour was current when the row was drawn.
    //
    // LotwUserService keeps the ARRL list in a HashSet, so this is an O(1) lookup per row - and it
    // answers false until a list has been downloaded, which simply means nothing is marked yet.
    public class LotwUserConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => Properties.Settings.Default.MarkLotwUsersInLog && LotwUserService.IsLotwUser(value as string);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => System.Windows.Data.Binding.DoNothing;
    }

    // Colors the Band/Frequency cells in the QSO log grid using the exact same per-band colors as
    // the cluster band-filter buttons and spot dots (MainWindow.GetBandColor is the single source of
    // truth for all three).
    public class BandColorConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string band = value as string;
            if (string.IsNullOrWhiteSpace(band)) return ThemeManager.Brush("TextBrush");
            try { return MainWindow.GetBandBrush(band); }
            catch { return ThemeManager.Brush("TextBrush"); }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }

    public class BoolToFontWeightConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isBold && isBold)
            {
                return System.Windows.FontWeights.Bold;
            }
            return System.Windows.FontWeights.Normal;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return System.Windows.Data.Binding.DoNothing;
        }
    }
}
