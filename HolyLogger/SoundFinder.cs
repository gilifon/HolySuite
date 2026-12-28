using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace HolyLogger
{
    // FIND MY SOUNDS (his request, 2026-12-28): "I have no idea where do I have MP3 files on my computer".
    //
    // MP3 files are looked for on all the disks of the computer. WAV files only in Music, Documents, Desktop
    // and Downloads (his choice): programs and recorders leave WAV files by the thousand - his own computer had
    // 132 MP3 files and 56,000 WAV files. Windows, the installed programs and hidden folders are not looked
    // into: nobody keeps his sounds there, and they made the search take 4 minutes and not 17 seconds.
    internal static class SoundFinder
    {
        static readonly string[] NotHere = { "Windows", "Windows.old", "Program Files", "Program Files (x86)", "ProgramData" };

        /// <summary>The whole computer. found gets the files of one folder at a time, on the caller's thread.</summary>
        public static void Search(Func<bool> stop, Action<List<string>> found)
        {
            var disks = new List<string>();
            foreach (var d in DriveInfo.GetDrives())
                try { if (d.DriveType == DriveType.Fixed && d.IsReady) disks.Add(d.RootDirectory.FullName); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            Search(OwnFolders(), disks, stop, found);
        }

        internal static void Search(IEnumerable<string> own, IEnumerable<string> disks, Func<bool> stop, Action<List<string>> found)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // Documents is also on a disk: once is enough
            foreach (string folder in own) Walk(folder, true, false, seen, stop, found);
            foreach (string disk in disks) Walk(disk, false, true, seen, stop, found);
        }

        static void Walk(string top, bool wavToo, bool isDisk, HashSet<string> seen, Func<bool> stop, Action<List<string>> found)
        {
            if (string.IsNullOrWhiteSpace(top)) return;
            var todo = new Stack<string>();
            todo.Push(top);
            while (todo.Count > 0)
            {
                if (stop()) return;
                string folder = todo.Pop();
                if (!seen.Add(folder.TrimEnd('\\', '/'))) continue;
                try
                {
                    var here = new List<string>();
                    var below = new List<string>();
                    foreach (var item in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                    {
                        if (stop()) return;
                        if ((item.Attributes & FileAttributes.Hidden) != 0) continue;
                        if ((item.Attributes & FileAttributes.Directory) == 0)
                        {
                            if (Mp3File.IsMp3(item.Name) || (wavToo && SoundBrowserWindow.IsSound(item.Name))) here.Add(item.FullName);
                            continue;
                        }
                        if (isDisk && folder == top && NotHere.Contains(item.Name, StringComparer.OrdinalIgnoreCase)) continue;
                        if ((item.Attributes & FileAttributes.ReparsePoint) != 0 && IsLink(item.FullName)) continue;
                        below.Add(item.FullName);
                    }
                    if (here.Count > 0)
                    {
                        here.Sort(StringComparer.CurrentCultureIgnoreCase);
                        found(here);
                    }
                    foreach (string b in below.OrderByDescending(x => x, StringComparer.CurrentCultureIgnoreCase)) todo.Push(b);
                }
                catch (UnauthorizedAccessException) { }   // another user's folder: many of them, not worth a line in the log
                catch (IOException) { }                   // gone meanwhile, or a path too long
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
        }

        static List<string> OwnFolders()
        {
            var own = new List<string>
            {
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
            };
            string downloads = Downloads();
            if (downloads != null) own.Add(downloads);
            return own;
        }

        // .NET has no name for Downloads, and he may have moved it to another disk.
        static string Downloads()
        {
            IntPtr p = IntPtr.Zero;
            try
            {
                return SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out p) == 0
                    ? Marshal.PtrToStringUni(p) : null;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
            finally { Marshal.FreeCoTaskMem(p); }
        }

        // A folder that only points to another one would be searched twice, or in circles. A OneDrive folder has
        // the same mark (ReparsePoint) but is a real folder, so the kind is asked for.
        static bool IsLink(string folder)
        {
            const uint MountPoint = 0xA0000003, SymLink = 0xA000000C;
            WIN32_FIND_DATA data;
            IntPtr h = FindFirstFileW(folder, out data);
            if (h == new IntPtr(-1)) return true;
            FindClose(h);
            return data.dwReserved0 == MountPoint || data.dwReserved0 == SymLink;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct WIN32_FIND_DATA
        {
            public uint dwFileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME created, accessed, written;
            public uint nFileSizeHigh, nFileSizeLow, dwReserved0, dwReserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string cFileName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string cAlternate;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindFirstFileW(string name, out WIN32_FIND_DATA data);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);
        [DllImport("shell32.dll")] static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);
    }
}
