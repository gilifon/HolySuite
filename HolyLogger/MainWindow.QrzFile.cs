using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using HolyParser;

namespace HolyLogger
{
    // QSOS INTO QRZ FOR A MEMBER WHO DOES NOT PAY FOR A QRZ SUBSCRIPTION (his wish, 2026-12-06).
    //
    // QRZ lets a logging program send QSOs only to paying members: its Logbook API guide marks INSERT
    // "subscription required" (qrz.com/docs/logbook/QRZLogbookAPI.html). But every member, paying or
    // not, may load an ADIF file into their logbook on the QRZ website (qrz.com/docs/logbook30/
    // adif-import; import is not on the "Subscriber Benefits" list). So when HolyLogger cannot send -
    // no key, or QRZ answers that the account has no subscription - it offers to do the rest of the
    // work: save the waiting QSOs in one file, copy the file's name, open the member's QRZ logbook,
    // and say step by step what to click there. HolyLogger cannot see whether QRZ took the file, so
    // the member says so, and only then are the QSOs taken out of the QRZ queue. Loading the same
    // file twice does no harm: QRZ replaces a QSO it already has ("Imported duplicates will replace
    // existing records"), and leaves a confirmed one alone.
    public partial class MainWindow
    {
        private void OfferQrzFileUpload(bool noKey)
        {
            try
            {
                if (dal == null) return;
                List<QSO> pending = dal.GetPendingQrzQsos();
                if (pending.Count == 0) return;
                string n = pending.Count == 1 ? "1 QSO" : pending.Count.ToString("N0") + " QSOs";

                // 1. Why HolyLogger cannot send, and what it offers instead.
                if (noKey)
                {
                    int choice = HolyMessageBox.ShowChoice(
                        "HolyLogger cannot send your QSOs to QRZ by itself: no QRZ Logbook API key is set.\n\n"
                        + "If you pay for a QRZ subscription: press \"Enter my API key\" and paste the key "
                        + "from your QRZ logbook settings.\n\n"
                        + "If you do not pay for QRZ: you can still put your " + n + " into your QRZ logbook, "
                        + "free, on the QRZ website. Press \"Make a file for QRZ\". HolyLogger saves the file, "
                        + "opens QRZ and shows you what to click.",
                        "QRZ Logbook", HolyMsgType.Info, this,
                        "Make a file for QRZ", "Enter my API key", "Close",
                        yesBackground: "#2E7D32", yesForeground: "#FFFFFF", yesBorder: "#1B5E20");
                    if (choice == 2) { OpenQrzOptionsPage(); return; }
                    if (choice != 1) return;
                }
                else if (!HolyMessageBox.ShowConfirm(
                        "QRZ did not take your QSOs.\n\n"
                        + "QRZ lets a logging program send QSOs only for members who pay for a QRZ subscription, "
                        + "and your QRZ account does not have one.\n\n"
                        + "You can still put your " + n + " into your QRZ logbook, free, on the QRZ website. "
                        + "HolyLogger saves them in one file, opens QRZ and shows you what to click.",
                        "QRZ Logbook", HolyMsgType.Info, this,
                        yesText: "Make a file for QRZ", noText: "Not now",
                        yesBackground: "#2E7D32", yesForeground: "#FFFFFF", yesBorder: "#1B5E20"))
                    return;

                // 2. The file.
                var save = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "ADIF File|*.adi",
                    DefaultExt = "adi",
                    Title = "Save the file for the QRZ website",
                    FileName = "QRZ " + DateTime.Now.ToString("yyyy-MM-dd HHmm") + ".adi",
                    InitialDirectory = ExportedLogsFolder.Current,
                };
                if (save.ShowDialog(this) != true) return;
                // The same records the API would have been sent (GenerateAdif without the carried
                // fields - what every service upload sends), only all of them in one file.
                File.WriteAllText(save.FileName, Services.GenerateAdif(pending));
                ExportedLogsFolder.Remember(save.FileName);

                // 3. The file's name ready to paste, and the member's QRZ logbook in the browser.
                bool copied = false;
                try { Clipboard.SetText(save.FileName); copied = true; }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                try { System.Diagnostics.Process.Start(QrzLogbookService.LogbookPageUrl); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }

                // 4. What to click there, and "did it work?".
                string pickFile = copied
                    ? "2.  Click \"Choose File\" (some browsers say \"Browse\"). In the window that opens, "
                      + "click in the box \"File name\", press Ctrl+V and then Enter. "
                      + "(HolyLogger has copied the file's name for you.)\n"
                    : "2.  Click \"Choose File\" (some browsers say \"Browse\") and pick the file below.\n";
                bool tookIt = HolyMessageBox.ShowConfirm(
                    "Your QRZ logbook is opening in your web browser. If QRZ asks, log in.\n\n"
                    + "On the QRZ page:\n"
                    + "1.  Click \"Import/Export Tools\" (top right), then \"Import from ADI File\".\n"
                    + pickFile
                    + "3.  Click \"Import ADI File\" and wait until QRZ says it is done.\n\n"
                    + "The file:\n" + save.FileName + "\n\n"
                    + "When QRZ has taken the file, come back here and click \"QRZ took the file\". "
                    + "HolyLogger then marks these " + n + " as sent to QRZ.\n\n"
                    + "Click \"Not yet\" if it did not work: the QSOs stay waiting, and you can do it again.",
                    "QRZ Logbook - load the file on the QRZ website", HolyMsgType.Info, this,
                    yesText: "QRZ took the file", noText: "Not yet",
                    yesBackground: "#2E7D32", yesForeground: "#FFFFFF", yesBorder: "#1B5E20",
                    enterSaysNo: true);
                if (!tookIt) return;

                // 5. Out of the queue - exactly the QSOs that went into the file.
                dal.RunInTransaction(() => { foreach (QSO q in pending) dal.SetQrzStatus(q.id, 1); });
                UpdateQrzMenuCount();
                HolyMessageBox.ShowSuccess(n + (pending.Count == 1 ? " is" : " are") + " marked as sent to QRZ.",
                                           "QRZ Logbook", this);
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError("The file for QRZ could not be made.\n\n" + ex.Message + "\n\n"
                    + "If the file is open in another program, close it and try again. "
                    + "Your QSOs are still waiting for QRZ.",
                    "QRZ Logbook", this);
            }
        }

        // Options, on the QRZ Logbook page, where the API key goes.
        private void OpenQrzOptionsPage()
        {
            try
            {
                OptionsMenuItemMenuItem_Click(null, null);
                if (options != null)
                {
                    if (options.QRZItem != null) options.QRZItem.IsSelected = true;
                    options.Activate();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }
}
