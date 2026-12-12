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
    // Sending the log to the IARC server.
    public partial class MainWindow
    {
        private async void L_SendLog(object sender, EventArgs e)
        {
            LogUploadWindow w = (LogUploadWindow)sender;
            if (Qsos.Count == 0)
            {
                HolyMessageBox.ShowWarning(
                    "There is nothing in this log to upload.\n\n"
                    + "Log some QSOs into it first, or switch to another log in File → Log Manager.",
                    "Log Upload", this);
                w.Close();
                return;
            }
            
            string bareCallsign = Properties.Settings.Default.PersonalInfoCallsign;
            string country = Services.getHamQth(bareCallsign).Name;

            var progressIndicator = new Progress<int>();           

            // Send exactly what the operator has open — the ACTIVE log. This used to read every QSO in
            // the database (an imported friend's log, an old contest), so the file that reached the
            // organisers was not the log shown on screen.
            var logToSend = dal.GetQSOsForLog(dal.ActiveLogId);

            if (w.selectedRadioEvent.Name.ToLower() == "holyland")
            {
                string UploadCabrilloToIARC_result = await UploadCabrilloToIARC(bareCallsign, w.selectedOperator.Name, w.selectedMode.Name, w.selectedBand.Name, w.selectedPower.Name, w.selectedOverlay.Name, Properties.Settings.Default.PersonalInfoEmail, Properties.Settings.Default.PersonalInfoName, country, logToSend);
                w.Close();
                HolyMessageBox.Show(UploadCabrilloToIARC_result, "Log Upload", HolyMsgType.Info, this);
            }
            else
            {
                string AddParticipant_result = await AddParticipant(bareCallsign, w.selectedOperator.Name, w.selectedMode.Name, w.selectedPower.Name, Properties.Settings.Default.PersonalInfoEmail, Properties.Settings.Default.PersonalInfoName, country);
                string UploadLogToIARC_result = await UploadLogToIARC(new Progress<int>(percent => w.UploadProgress = percent), logToSend);
                w.Close();
                // A Sukkot log that arrived: IARC's page listing every uploaded Sukkot log is offered
                // as a link, so he can see his own there before closing the message.
                if (w.selectedRadioEvent.Name.ToLower() == "sukot" && UploadLogToIARC_result == LogSentOk)
                    HolyMessageBox.ShowWithLinks(UploadLogToIARC_result, "Log Upload", HolyMsgType.Info, this,
                        new List<KeyValuePair<string, string>>
                        {
                            new KeyValuePair<string, string>("All uploaded Sukkot logs:", SukkotLogsUrl)
                        },
                        OpenInBrowser, linkToolTip: "Click to open this page");
                else
                    HolyMessageBox.Show(UploadLogToIARC_result, "Log Upload", HolyMsgType.Info, this);
            }
            
        }
        
        private async Task<string> AddParticipant(string callsign, string category_op, string category_mode, string category_power, string email, string name, string country)
        {
            Participant participant = new Participant();
            participant.Callsign = callsign;
            participant.CategoryOp = category_op;
            participant.CategoryMode = category_mode;
            participant.CategoryPower = category_power;
            participant.Email = email;
            participant.Name = name;
            participant.Country = country;
            participant.Year = DateTime.UtcNow.Year;
            participant.QSOs = Qsos.Count;
            participant.Points = Score;

           string participantJSON = JsonConvert.SerializeObject(participant);

            //************************************************** ASYNC ********************************************//
            var values = new Dictionary<string, string>
                {
                    { "data", participantJSON }
                };
            var content = FormBody(values);
            try
            {
                // Started off the UI thread: on .NET Framework the proxy for a request is resolved on
                // whichever thread starts it, and this is called from the form.
                var response = await Task.Run(() => _sharedHttpClient.PostAsync("https://tools.iarc.org/Holyland/Server/AddParticipant.php", content));
                var responseString = await response.Content.ReadAsStringAsync();
                return responseString;
            }
            catch (Exception ex)
            {
                return ex.Message + " Connection with server failed! Check your internet connection";
            }
        }

        // The body of a form post (name=value&name=value), the same thing FormUrlEncodedContent makes
        // and the server reads the same way. FormUrlEncodedContent is not used because on .NET
        // Framework it escapes each value with Uri.EscapeDataString, which throws "Invalid URI: The
        // Uri string is too long" for any value over 65,520 characters - and a group of 50 QSOs as
        // JSON is longer than that, so the log could not be sent at all. WebUtility.UrlEncode has no
        // length limit.
        internal static HttpContent FormBody(IEnumerable<KeyValuePair<string, string>> values)
        {
            var body = new StringBuilder();
            foreach (var pair in values)
            {
                if (body.Length > 0) body.Append('&');
                body.Append(WebUtility.UrlEncode(pair.Key ?? string.Empty));
                body.Append('=');
                body.Append(WebUtility.UrlEncode(pair.Value ?? string.Empty));
            }
            var content = new ByteArrayContent(Encoding.ASCII.GetBytes(body.ToString()));
            content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/x-www-form-urlencoded");
            return content;
        }

        // The only QSO fields IARC's AddQSO.php reads - confirmed by the IARC server admin, 2026-12-11.
        // The whole QSO record used to be sent (62 fields: confirmations, QSL, notes...), five times
        // the size, none of it used there. A field added to QSO later is NOT sent unless it is added
        // here, and it is added here only when the server reads it.
        internal static readonly string[] IarcQsoFields =
        {
            "my_callsign", "operator", "my_square", "my_locator", "dx_locator", "frequency", "band",
            "dx_callsign", "rst_rcvd", "rst_sent", "date", "time", "mode", "exchange", "comment",
            "name", "country", "continent", "prop_mode", "sat_name", "soapbox",
        };

        // A group of QSOs as the JSON sent to AddQSO.php. Each QSO is first written the way it always
        // was (same names, same values), then only the fields above are kept.
        internal static string IarcQsoJson(IEnumerable<QSO> qsos)
        {
            var group = new JArray();
            foreach (QSO qso in qsos)
            {
                JObject whole = JObject.FromObject(qso);
                var kept = new JObject();
                foreach (string field in IarcQsoFields)
                    kept[field] = whole[field] ?? JValue.CreateNull();
                group.Add(kept);
            }
            return group.ToString(Formatting.None).Replace("'", "");
        }

        private const string LogSentOk = "Log sent successfully, 73!";

        // One QSO just logged, sent to IARC during a special event. SILENT ON SCREEN (his wish,
        // 2026-12-12): the main window's progress spinner used to turn for two seconds after every
        // saved QSO, which read as a slow save. A failure is written in holylogger.log.
        private async Task LiveUploadToIarc(QSO qso)
        {
            try
            {
                string result = await UploadLogToIARC(new Progress<int>(), new ObservableCollection<QSO> { qso });
                if (result != LogSentOk)
                    Log.Warn("IARC live upload of " + (qso.DXCall ?? "?") + " failed: " + result);
            }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        private async Task<string> UploadLogToIARC(IProgress<int> progress, ObservableCollection<QSO> QSOList)
        {
            bool allSuccessfullyDone = true;
            StringBuilder errorLog = new StringBuilder();
            List<List<QSO>> ChunkedQSOs = SplitQSOList(QSOList);
            int c = 1;
            foreach (var chunk in ChunkedQSOs)
            {
                string chunkJSON = IarcQsoJson(chunk);

                var values = new Dictionary<string, string>
                {
                    { "data", chunkJSON }
                };
                var content = FormBody(values);
                try
                {
                    var response = await Task.Run(() => _sharedHttpClient.PostAsync("https://tools.iarc.org/Holyland/Server/AddQSO.php", content));
                    //var response = await _sharedHttpClient.PostAsync(Properties.Settings.Default.baseURL + "/Holyland/Server/AddLog.php", content);
                    var responseString = await response.Content.ReadAsStringAsync();
                    errorLog.AppendLine("Chunk #" + c + ":");
                    errorLog.AppendLine(responseString);
                    if (responseString != "Done!") allSuccessfullyDone = false;
                    progress.Report(c++ * 100 / ChunkedQSOs.Count);
                }
                catch (Exception)
                {
                    return "Connection with server failed! Check your internet connection";
                }
            }
            if (!allSuccessfullyDone)
            {
                using (System.IO.StreamWriter file = new System.IO.StreamWriter(AppDomain.CurrentDomain.BaseDirectory + "\\UploadReport_" + DateTime.Now.Ticks.ToString() + ".txt"))
                {
                    file.Write(errorLog.ToString());
                    file.Close();
                }
            }
            return allSuccessfullyDone ? LogSentOk : "Done with some errors.\r\nPlease contact support.";// "Some of the QSOs had error";
        }

        private List<List<QSO>> SplitQSOList(ObservableCollection<QSO> QSOList)
        {
            int numOfQSO = QSOList.Count;
            int iterations = numOfQSO / SEND_CHUNK_SIZE;
            int reminter = numOfQSO % SEND_CHUNK_SIZE;
            if (reminter > 0) iterations++;

            List<List<QSO>> SplittedQSO = new List<List<QSO>>(iterations);

            for (int i = 0; i < iterations; i++)
            {
                SplittedQSO.Add(QSOList.Skip(i * SEND_CHUNK_SIZE).Take(SEND_CHUNK_SIZE).ToList());
            }

            return SplittedQSO;
        }
    }
}
