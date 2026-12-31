using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace HolyLogger
{
    // Log Manager > Extract Database to ADIF: the open database or one of the backups, every log in it
    // to a file of its own. The work itself is in DatabaseToAdif.
    public partial class ExtractDatabaseWindow : Window
    {
        private const string Caption = "Extract Database to ADIF";
        private readonly DataAccess _dal;
        private CancellationTokenSource _running;   // null = nothing is being extracted
        private int _list;                          // goes up when the list is replaced: older reading stops

        // One place backups are in. Folder null = this computer's own.
        internal class Place
        {
            public string Name { get; set; }
            public string Folder;
        }
        private readonly ObservableCollection<Place> _places = new ObservableCollection<Place>();

        public ExtractDatabaseWindow(DataAccess dal)
        {
            InitializeComponent();
            WindowBounds.Attach(this, "ExtractDatabase");
            _dal = dal;
            TB_Folder.Text = StartFolder();

            CB_Place.ItemsSource = _places;
            _places.Add(new Place { Name = "This computer" });
            foreach (string f in new[] { Properties.Settings.Default.ExtraBackupFolder, Properties.Settings.Default.ExtraBackupFolder2 })
                if (!string.IsNullOrWhiteSpace(f)) _places.Add(new Place { Name = f.Trim(), Folder = f.Trim() });
            CB_Place.SelectedIndex = 0;      // fills the list

            Closing += Window_Closing;
            Closed += (s, e) => _list++;
        }

        private static long SizeOf(string path)
        {
            try { return new FileInfo(path).Length; } catch (Exception ex) { Log.Swallow(ex); return 0; }
        }

        private static string StartFolder()
        {
            string last = Properties.Settings.Default.LastDatabaseAdifFolder;
            return !string.IsNullOrWhiteSpace(last) && Directory.Exists(last) ? last : ExportedLogsFolder.Current;
        }

        private async void CB_Place_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var place = CB_Place.SelectedItem as Place;
            if (place == null) return;
            int list = ++_list;

            // Path null = the open database, always the first line.
            var items = new List<BackupRestoreWindow.BackupItem>
            {
                new BackupRestoreWindow.BackupItem { FileName = "The open database", SizeBytes = SizeOf(_dal.DbPath) }
            };
            string own = _dal.BackupsFolder, db = _dal.DbPath;
            if (place.Folder == null) items.AddRange(BackupRestoreWindow.ListBackups(own, db, null));
            else
            {
                // Not on the window's thread: a drive that is away can take many seconds to say so.
                LB_Databases.ItemsSource = null;
                TB_Progress.Text = "Looking for backups…";
                items.AddRange(await Task.Run(() => BackupRestoreWindow.ListBackups(own, db, place.Folder)));
                if (list != _list) return;
            }
            TB_Progress.Text = place.Folder != null && items.Count == 1 ? "No backups were found in this folder." : "";

            LB_Databases.ItemsSource = items;
            LB_Databases.SelectedIndex = place.Folder != null && items.Count > 1 ? 1 : 0;   // he went there for a backup
            ReadContents(items, list);
        }

        private void Btn_OtherFolder_Click(object sender, RoutedEventArgs e)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog { Description = "Choose the folder your backups are in", ShowNewFolderButton = false })
                if (dlg.ShowDialog() == System.Windows.Forms.DialogResult.OK) ShowPlace(dlg.SelectedPath);
        }

        internal void ShowPlace(string folder)
        {
            Place place = _places.FirstOrDefault(p => string.Equals(p.Folder, folder, StringComparison.OrdinalIgnoreCase));
            if (place == null) _places.Add(place = new Place { Name = folder, Folder = folder });
            CB_Place.SelectedItem = place;
        }

        // How many QSOs and logs each one holds, one after another, so the list is there at once.
        private async void ReadContents(List<BackupRestoreWindow.BackupItem> items, int list)
        {
            foreach (var item in items)
            {
                if (list != _list) return;
                string path = item.Path ?? _dal.DbPath;
                try { item.Contents = await Task.Run(() => OnlyInTheCloud(path) ? "in the cloud, not on this computer yet" : BackupRestoreWindow.ContentsLine(path)); }
                catch (Exception ex) { Log.Swallow(ex); item.Contents = "could not be read"; }
            }
        }

        // Dropbox, OneDrive and Google Drive can show a file that is not on the disk. Opening it brings it
        // down, and a list of big backups must not do that by itself; Extract does, for the one he chose.
        private static bool OnlyInTheCloud(string path)
        {
            const int RecallOnOpen = 0x40000, RecallOnDataAccess = 0x400000;
            return ((int)File.GetAttributes(path) & ((int)FileAttributes.Offline | RecallOnOpen | RecallOnDataAccess)) != 0;
        }

        private void LB_Databases_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            Btn_Extract.IsEnabled = LB_Databases.SelectedItem != null;
        }

        private void Btn_Folder_Click(object sender, RoutedEventArgs e)
        {
            if (BackupRestoreWindow.TryPickWritableFolder(this, TB_Folder.Text, out string chosen,
                    "Choose the folder for the ADIF files", Caption))
                TB_Folder.Text = chosen;
        }

        private async void Btn_Extract_Click(object sender, RoutedEventArgs e)
        {
            var item = LB_Databases.SelectedItem as BackupRestoreWindow.BackupItem;
            if (item == null || _running != null) return;

            string parent = TB_Folder.Text;
            string from = item.Path;
            Action<string> copyTo;
            if (from == null) copyTo = _dal.CopyDatabaseTo;   // in use: SQLite's own copy
            else copyTo = to => File.Copy(from, to, true);

            var running = _running = new CancellationTokenSource();
            Busy(true);
            var progress = new Progress<string>(text => { if (_running == running) TB_Progress.Text = text; });
            Action<string> say = ((IProgress<string>)progress).Report;
            DatabaseToAdif.Result r = await Task.Run(
                () => DatabaseToAdif.Run(copyTo, parent, FolderName(item), say, running.Token));
            _running = null;
            running.Dispose();
            Busy(false);

            if (r.Cancelled) { TB_Progress.Text = "Stopped. No files were saved."; return; }
            if (r.Error != null)
            {
                HolyMessageBox.ShowError(
                    "The files were not saved:\n" + r.Error + "\n\n"
                    + "The database is not changed. Try another folder"
                    + (from == null ? "." : ", or choose another backup."),
                    Caption, this);
                return;
            }
            if (r.Folder == null)
            {
                HolyMessageBox.Show("There are no QSOs in this database, so no files were saved.", Caption, HolyMsgType.Info, this);
                return;
            }

            Properties.Settings.Default.LastDatabaseAdifFolder = parent;
            SettingsFlush.RequestSave();

            string message = r.Files.ToString("N0") + (r.Files == 1 ? " log was" : " logs were") + " saved, with "
                + r.Qsos.ToString("N0") + " QSOs, in:\n" + r.Folder
                + (r.EmptyLogs == 0 ? "" : "\n\nEmpty logs, with no file: " + r.EmptyLogs.ToString("N0"));
            if (HolyMessageBox.ShowConfirm(message, Caption, HolyMsgType.Success, this, out bool _, "Open Folder", "Close"))
                try { System.Diagnostics.Process.Start("explorer.exe", "\"" + r.Folder + "\""); }
                catch (Exception ex) { Log.Swallow(ex); }
        }

        // The day of the database is in the name: today for the open one, its own day for a backup.
        private static string FolderName(BackupRestoreWindow.BackupItem item)
        {
            if (item.Path == null) return "HolyLogger logs " + DateTime.Now.ToString("yyyy-MM-dd HHmm");
            return "HolyLogger backup " + (item.Date.HasValue
                ? item.Date.Value.ToString(string.IsNullOrEmpty(item.Kind) ? "yyyy-MM-dd" : "yyyy-MM-dd HHmm")
                : Path.GetFileNameWithoutExtension(item.FileName));
        }

        private void Busy(bool on)
        {
            LB_Databases.IsEnabled = FolderRow.IsEnabled = PlaceRow.IsEnabled = !on;
            Btn_Extract.IsEnabled = !on;
            Btn_Close.IsEnabled = true;
            Btn_Close.Content = on ? "Stop" : "Close";
            TB_Progress.Text = "";
        }

        private void Btn_Close_Click(object sender, RoutedEventArgs e) => Close();

        // Closing in the middle stops the work first; the window stays to say so.
        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (_running == null) return;
            e.Cancel = true;
            _running.Cancel();
            Btn_Close.IsEnabled = false;
            TB_Progress.Text = "Stopping…";
        }
    }
}
