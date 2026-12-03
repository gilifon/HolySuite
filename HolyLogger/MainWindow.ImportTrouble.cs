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
    // When an import fails: how much memory there was, the text that explains the failure, and showing it.
    public partial class MainWindow
    {
        // ── What the import was doing when it went wrong ──────────────────────────────────────────
        //
        // An import that fails with "Error: Exception of type 'System.OutOfMemoryException' was thrown"
        // tells the operator nothing they can act on and tells whoever has to fix it even less: not
        // which file, not how big, not how far it got, not what else was in the way. Reconstructing one
        // real report from a photograph of that dialog took an afternoon. So the failure now carries
        // its own context - the phase it died in, the file, the log it was importing into, and the
        // memory figures - on screen and in holylogger.log.

        // The phase the ADIF worker is in, in words fit to be shown to an operator. Read by the
        // failure report and by RunWorkerCompleted, which catches whatever escapes the per-file try.
        private volatile string _importPhase = "getting ready";

        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        private static string Mb(double bytes)
        {
            if (bytes >= 1024d * 1024d * 1024d) return (bytes / (1024d * 1024d * 1024d)).ToString("0.00") + " GB";
            if (bytes >= 1024d * 1024d) return (bytes / (1024d * 1024d)).ToString("0.0") + " MB";
            return (bytes / 1024d).ToString("0") + " KB";
        }

        // The numbers that actually explain an out-of-memory in this program. ADDRESS SPACE is the one
        // that matters and the one nobody thinks to look at: a 32-bit program is given a limited range
        // of memory addresses no matter how much RAM the machine has, and it is that range, not the
        // RAM, that runs out first. Printing both side by side stops the next report being "but my PC
        // has 16 GB free".
        private static string MemoryReport()
        {
            var sb = new StringBuilder();
            try
            {
                var st = new MEMORYSTATUSEX();
                st.dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
                if (GlobalMemoryStatusEx(ref st))
                {
                    double usedVirtual = st.ullTotalVirtual - st.ullAvailVirtual;
                    sb.AppendLine($"    Address space this program may use:  {Mb(st.ullTotalVirtual)}"
                                + $"   ({Mb(usedVirtual)} of it in use, {Mb(st.ullAvailVirtual)} free)");
                    sb.AppendLine($"    RAM in this PC:                      {Mb(st.ullTotalPhys)}"
                                + $"   ({Mb(st.ullAvailPhys)} free)");
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            try
            {
                using (var me = Process.GetCurrentProcess())
                    sb.AppendLine($"    HolyLogger is using:                 {Mb(me.PrivateMemorySize64)}"
                                + $"   ({Mb(GC.GetTotalMemory(false))} of that is log data)");
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            sb.Append($"    Program build:                       {(Environment.Is64BitProcess ? "64-bit" : "32-bit")}"
                    + $" on {(Environment.Is64BitOperatingSystem ? "64-bit" : "32-bit")} Windows");
            return sb.ToString();
        }

        // The whole story of a failed import, in the order a reader needs it: what failed, where it
        // was, what it was working on, why, and what to do about it.
        private string ImportFailureText(Exception ex, string filename, long fileBytes, string logName, int qsosAlreadyInLog)
        {
            var sb = new StringBuilder();
            sb.AppendLine("The import could not be finished.");
            sb.AppendLine();

            sb.AppendLine("WHAT IT WAS DOING");
            if (!string.IsNullOrEmpty(filename))
            {
                sb.AppendLine($"    File:      {System.IO.Path.GetFileName(filename)}"
                            + (fileBytes > 0 ? $"   ({Mb(fileBytes)})" : ""));
                sb.AppendLine($"    Folder:    {System.IO.Path.GetDirectoryName(filename)}");
            }
            sb.AppendLine($"    Stopped:   while {_importPhase}");
            if (!string.IsNullOrEmpty(logName))
                sb.AppendLine($"    Into log:  {logName}"
                            + (qsosAlreadyInLog >= 0 ? $"   ({qsosAlreadyInLog:N0} QSOs already in it)" : ""));
            sb.AppendLine();

            if (ex is OutOfMemoryException)
            {
                sb.AppendLine("WHY IT STOPPED");
                sb.AppendLine("    HolyLogger ran out of room to hold the import.");
                sb.AppendLine();
                sb.AppendLine("    This is almost never about how much RAM the PC has. HolyLogger is a");
                sb.AppendLine("    32-bit program, so Windows allows it only a limited RANGE OF MEMORY");
                sb.AppendLine("    ADDRESSES, and that range is what filled up. An import needs the whole");
                sb.AppendLine("    file held at once, every record read out of it, and every QSO already in");
                sb.AppendLine("    the log it is importing into - all at the same moment.");
                sb.AppendLine();
                sb.AppendLine(MemoryReport());
                sb.AppendLine();
                sb.AppendLine("WHAT TO TRY, best first");
                sb.AppendLine("    1. Close the Cluster, Statistics and Map windows, restart HolyLogger,");
                sb.AppendLine("       and import before doing anything else. A freshly started program has");
                sb.AppendLine("       its memory in one unbroken piece, which is what a big file needs.");
                sb.AppendLine("    2. Split the ADIF into two or three smaller files and import them one");
                sb.AppendLine("       after the other. Nothing is lost by importing in parts - a record");
                sb.AppendLine("       already in the log fills that QSO in rather than being added twice.");
                sb.AppendLine("    3. Import into a new, empty log. Matching against a log that already");
                sb.AppendLine("       holds tens of thousands of QSOs is the most expensive part of all.");
            }
            else
            {
                sb.AppendLine("WHY IT STOPPED");
                sb.AppendLine("    " + ex.Message);
                if (ex.InnerException != null)
                    sb.AppendLine("    " + ex.InnerException.Message);

                // Out of memory has its own list above. Every OTHER fault used to go straight
                // from what went wrong to who should be told about it, leaving the operator
                // holding a half-imported log and nothing to do about it.
                sb.AppendLine();
                sb.AppendLine("WHAT TO TRY, best first");
                sb.AppendLine("    1. Your log is unchanged unless the lines above say QSOs went in.");
                sb.AppendLine("    2. Close HolyLogger and open it again, then import before anything");
                sb.AppendLine("       else.");
                sb.AppendLine("    3. If it stops at the same place every time, the file is the problem -");
                sb.AppendLine("       open it in Notepad and look at the record the report names.");
            }

            sb.AppendLine();
            sb.AppendLine("FOR WHOEVER FIXES IT");
            sb.AppendLine($"    {ex.GetType().FullName}   (HolyLogger {AppVersionText()})");
            sb.AppendLine("    The full details, with the stack trace, are in the log file below. Sending");
            sb.AppendLine("    that file is the fastest way to get this looked at.");

            return sb.ToString();
        }

        private static string AppVersionText()
        {
            try
            {
                return System.Reflection.Assembly.GetExecutingAssembly().GetName().Version.ToString();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return "version unknown"; }
        }

        // Shown with the log file as a link at the bottom, so "the details are in the log" is one
        // click rather than a hunt through AppData.
        private void ShowImportFailure(string text)
        {
            var links = new List<KeyValuePair<string, string>>();
            string logPath = Log.FilePath;
            if (!string.IsNullOrEmpty(logPath))
                links.Add(new KeyValuePair<string, string>("Log file", logPath));

            if (links.Count > 0)
                HolyMessageBox.ShowWithLinks(text, "Import Error", HolyMsgType.Error, this, links, OpenPath, 760);
            else
                HolyMessageBox.ShowError(text, "Import Error", this, 760);
        }
    }
}
