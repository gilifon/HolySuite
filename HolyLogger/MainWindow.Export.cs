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
    // Writing the log out: ADIF, CSV and Cabrillo files, the Export menu items, and sending a Cabrillo
    // file to IARC.
    public partial class MainWindow
    {
        // Reusable ADIF export of a given QSO list (used by the File menu and by View Logs per-log).
        public void ExportQsosToAdif(System.Collections.ObjectModel.ObservableCollection<QSO> qsos, Window owner, string logName = null)
        {
            LogVerifierWindow fixer;
            if (!AdifNotice.GoOn(qsos, logName ?? SafeActiveLogName(), owner, out fixer)) return;

            // A file written FOR THE OPERATOR carries everything their QSOs arrived with, including the
            // fields HolyLogger has no column for - an export they can re-import anywhere and still have
            // the log they started with. (Service uploads deliberately do not; see GenerateAdif.)
            //
            // Those carried fields are NOT loaded with the log - they are 93% of its weight and nothing
            // on screen uses them - so they are fetched here, for these QSOs, just before writing.
            try { dal?.FillCarriedAdif(qsos); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            string adif = Services.GenerateAdif(qsos, Contests.ContestService.Active?.CabrilloName,
                                                includeImportedFields: true);
            var save = new SaveFileDialog
            {
                Filter = "ADIF File|*.adi",
                Title = "Export ADIF",
                InitialDirectory = ExportedLogsFolder.Current
            };
            if (save.ShowDialog() != true) return;
            try
            {
                System.IO.File.WriteAllText(save.FileName, adif);
                ExportedLogsFolder.Remember(save.FileName);
                HolyMessageBox.ShowSuccess("File created successfully!" + "\n\nADIF version: " + Services.AdifFileVersion, "Export ADIF", owner);
            }
            catch (Exception ex) { HolyMessageBox.ShowError(
                "Export failed.\n\n" + ex.Message + "\n\n"
                + "Nothing was written — your log is untouched.\n"
                + "If the file is already open in another program, close it and export again.\n"
                + "If it is on a memory stick or a network drive, check the drive is still there.",
                "Export ADIF", owner); }
        }

        public void ExportQsosToCsv(System.Collections.ObjectModel.ObservableCollection<QSO> qsos, Window owner)
        {
            string csv = Services.GenerateCSV(qsos);
            var save = new SaveFileDialog
            {
                Filter = "CSV File|*.csv",
                Title = "Export CSV",
                InitialDirectory = ExportedLogsFolder.Current
            };
            if (save.ShowDialog() != true) return;
            try
            {
                System.IO.File.WriteAllText(save.FileName, csv);
                ExportedLogsFolder.Remember(save.FileName);
                HolyMessageBox.ShowSuccess("File created successfully!", "Export CSV", owner);
            }
            catch (Exception ex) { HolyMessageBox.ShowError(
                "Export failed.\n\n" + ex.Message + "\n\n"
                + "Nothing was written — your log is untouched.\n"
                + "If the file is already open in another program, close it and export again.\n"
                + "If it is on a memory stick or a network drive, check the drive is still there.",
                "Export CSV", owner); }
        }

        // Reusable Cabrillo export of one log's QSOs. The CONTEST: header MUST name the contest that
        // THIS log was collected under — its official Cabrillo name — not a global/last-used setting.
        // logId identifies the log so its stored contest (event_type) can be resolved; a regular
        // (non-contest) log or an unknown event type leaves CONTEST blank rather than claiming one.
        public void ExportQsosToCabrillo(System.Collections.ObjectModel.ObservableCollection<QSO> qsos, long logId, Window owner)
        {
            string eventType = null;
            try { eventType = dal.GetLogEventType(logId); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            Contests.Contest logContest = Contests.ContestService.FindById(eventType);

            // Gather the Cabrillo header fields. For a real contest, the required fields MUST be filled
            // or the file is non-standard: if anything is missing, force the info window (no skip) and
            // abort the export if the operator cancels. For a non-contest log we don't enforce.
            // Storage key for this log's header values: the recognized contest id, else the raw log
            // event type (so a legacy / unrecognized contest still persists what the operator enters),
            // else null (in-memory only for this one export).
            string storeKey = !string.IsNullOrWhiteSpace(logContest?.Id) ? logContest.Id
                            : (!string.IsNullOrWhiteSpace(eventType) ? eventType : null);

            var values = Contests.ContestHeaderStore.Load(storeKey);

            // The station callsign is read-only in the info window (it comes from the main-window
            // Station callsign box) and is always required for a valid Cabrillo file, so it can only be
            // fixed there — check it up front before opening the window.
            values.TryGetValue("CALLSIGN", out var stationCall);
            if (string.IsNullOrWhiteSpace(stationCall))
            {
                HolyMessageBox.ShowWarning(
                    "Set your station callsign in the main window's \"Station callsign\" box before exporting a Cabrillo file.",
                    "Station callsign", owner ?? this);
                return;
            }

            // ALWAYS open the info window so the operator can review, edit and verify every header field
            // before the file is written — even when the fields are already complete, and even when the
            // log's contest can't be identified (a null contest falls back to the generic default field
            // set). Cancelling aborts the export, so no unreviewed file is ever produced.
            var info = new ContestInfoWindow(logContest, values, exportMode: true) { Owner = owner ?? this };
            info.ShowDialog();
            if (!info.Completed) return;
            Contests.ContestHeaderStore.Save(storeKey, info.Values);
            values = info.Values;   // export exactly what the operator just reviewed

            Contester c = new Contester { Contest = logContest?.CabrilloName ?? string.Empty };
            Contests.ContestHeaderStore.PopulateContester(c, values);
            string cabrillo = Services.GenerateCabrillo(qsos, c);
            var save = new SaveFileDialog
            {
                Filter = "Cabrillo File (*.cbr)|*.cbr|Cabrillo Log (*.log)|*.log|Text File (*.txt)|*.txt",
                DefaultExt = "cbr",
                Title = "Export Cabrillo",
                InitialDirectory = ExportedLogsFolder.Current
            };
            if (save.ShowDialog() != true) return;
            try
            {
                System.IO.File.WriteAllText(save.FileName, cabrillo);
                ExportedLogsFolder.Remember(save.FileName);
                HolyMessageBox.ShowSuccess("File created successfully!", "Export Cabrillo", owner);
            }
            catch (Exception ex) { HolyMessageBox.ShowError(
                "Export failed.\n\n" + ex.Message + "\n\n"
                + "Nothing was written — your log is untouched.\n"
                + "If the file is already open in another program, close it and export again.\n"
                + "If it is on a memory stick or a network drive, check the drive is still there.",
                "Export Cabrillo", owner); }
        }

        // ---- QRZ.com Logbook real-time upload --------------------------------------------------------

        // Serializes one QSO Plus terminates it with a single <EOR>. Reuses the app's canonical ADIF
        // generator and strips the file header (<adif_ver>...<eoh>) so only the record block remains,
        // which is what the QRZ Logbook API's ADIF parameter expects.
        private static string BuildQrzAdif(QSO qso)
        {
            string adif = Services.GenerateAdif(new System.Collections.Generic.List<QSO> { qso });
            int idx = adif.IndexOf("<eoh>", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0) adif = adif.Substring(idx + "<eoh>".Length);
            return adif.Trim();
        }

        private void ExportMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireActiveLog("export")) return;
            // Export the ACTIVE log only (the "(Active Log)" menu label). Uses the same helper /
            // save dialog as the View Logs window's Export ADIF button, so behaviour is identical.
            ExportQsosToAdif(dal.GetQSOsForLog(dal.ActiveLogId), this);
        }

        private void FileMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            bool contest = true;
            try { contest = !string.IsNullOrEmpty(dal.GetLogEventType(dal.ActiveLogId)); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            GrayCabrillo(ExportCabrilloMenuItem, contest, "Export the active log to a Cabrillo file");
        }

        // Cabrillo is the file of a contest: gray for a normal log, in the File menu and in the Log Manager (4Z1TL, 2027-01-01).
        internal static void GrayCabrillo(FrameworkElement export, bool contest, string tip)
        {
            export.IsEnabled = contest;
            export.ToolTip = contest ? tip : "Cabrillo is only for a contest log.\nFor this log, use Export ADIF.";
        }

        private void ExportCabrilloMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireActiveLog("export")) return;
            // Export the ACTIVE log only (the "(Active Log)" menu label). Uses the same helper /
            // save dialog as the View Logs window's Export Cabrillo button.
            ExportQsosToCabrillo(dal.GetQSOsForLog(dal.ActiveLogId), dal.ActiveLogId, this);
        }

        private async Task<string> UploadCabrilloToIARC(string callsign, string op, string mode, string band, string power, string overlay, string email, string name, string country, ObservableCollection<QSO> QSOList)
        {
            try
            {
                //prepare the header data
                Contester c = new Contester();
                c.Callsign = callsign.Trim();
                c.Category_Band = band.Trim();
                c.Category_Operator = op.Trim();
                c.Category_Mode = mode.Trim();
                c.Category_Power = power.Trim();
                c.Category_Overlay = overlay.Trim();
                c.Contest = "HOLYLAND";
                c.Email = email;
                c.Grid = TB_MyLocator.Text.Trim();
                c.Name = name.Trim();
                c.Country = country.Trim();

                //generate cabrillo from the QSOs the caller handed us (the active log), NOT every log in
                //the database - the caller decides which log is being sent.
                string cabrillo = Services.GenerateCabrillo(QSOList, c);

                //set multipart
                var formData = new MultipartFormDataContent();
                var filename = callsign + "_" + DateTime.UtcNow.ToString("yyyyMMdd") + ".txt";
                formData.Add(new StringContent(cabrillo), "file", filename);

                c.filename = filename;
                c.timestamp = DateTime.UtcNow.Ticks.ToString();

                //post file
                // Started off the UI thread - on .NET Framework the proxy is resolved on the thread
                // that starts a request, and this runs from the contest-upload button.
                var response = await Task.Run(() => _sharedHttpClient.PostAsync("https://tools.iarc.org/iarc/Server/ftp.php", formData));

                if (response.IsSuccessStatusCode)
                {
                    // Create a StringContent object with your JSON data
                    //set multipart
                    formData = new MultipartFormDataContent();
                    formData.Add(new StringContent(JsonConvert.SerializeObject(c).Replace("'", "")), "info");

                    try
                    {
                        // Send a POST request to the URL with the JSON data
                        //upload_log.php
                        response = await Task.Run(() => _sharedHttpClient.PostAsync("https://tools.iarc.org/iarc/Server/upload_log.php", formData));

                        // Check if the request was successful
                        if (response.IsSuccessStatusCode)
                        {
                            // Read and display the response from the PHP file
                            string responseContent = await response.Content.ReadAsStringAsync();
                            try
                            {
                                ServerResponse serverResponse = JsonConvert.DeserializeObject<ServerResponse>(responseContent);
                                if (serverResponse.Success)
                                {
                                    return "File uploaded successfully.";
                                }
                                else
                                {
                                    return serverResponse.Msg;
                                }
                            }
                            catch
                            {
                                return "Failed to send log. Please export cabrillo and send via the website";
                            }
                        }
                        else
                        {
                            return $"Error uploading file. Status code: {response.StatusCode}";
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Swallow(ex);
                        return $"Error uploading file";
                    }
                }
                else
                {
                    return $"Error uploading file. Status code: {response.StatusCode}";
                }
            }
            catch (Exception ex)
            {
                return $"Error uploading file: {ex.Message}";
            }
        }
    }
}
