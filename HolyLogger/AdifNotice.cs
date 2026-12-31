using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using HolyParser;

namespace HolyLogger
{
    // BEFORE AN EXPORT: ARE THE MODE NAMES OFFICIAL? (his design, 2026-12-31) The export writes exactly what is
    // in the log. So when a name is not in the ADIF rules he is told first, and can put it right in the log with
    // the Log Fixer. Nothing is said when all is well, nor of a QSO he marked "Do not change".
    internal static class AdifNotice
    {
        internal static List<LogVerifierWindow.Finding> NotOfficial(IEnumerable<QSO> qsos)
        {
            return (qsos ?? Enumerable.Empty<QSO>()).Where(q => q != null)
                .Select(LogVerifierWindow.CheckMode)
                .Where(f => f != null && !LogVerifierWindow.IsSettled(f.Qso, f.Problem)).ToList();
        }

        internal static string Text(int wrong)
        {
            return wrong.ToString("N0") + (wrong == 1 ? " QSO has a mode name that is" : " QSOs have mode names that are")
                 + " not official in the ADIF rules. Other programs may refuse " + (wrong == 1 ? "it" : "them") + "."
                 + "\n\nThe export writes exactly what is in your log. You can put the names right first, with the Log Fixer, and then export again.";
        }

        // True: go on with the export. False: he chose the Log Fixer or Cancel. fixer is the window he worked
        // in, when it is closed again; null when there is none, or when it stays open beside the main window.
        internal static bool GoOn(IList<QSO> qsos, string logName, Window owner, out LogVerifierWindow fixer)
        {
            fixer = null;
            List<LogVerifierWindow.Finding> wrong = NotOfficial(qsos);
            if (wrong.Count == 0) return true;

            int answer = HolyMessageBox.ShowChoice(Text(wrong.Count), "Export ADIF", HolyMsgType.Warning, owner,
                                                   "Open Log Fixer", "Export anyway", "Cancel");
            if (answer == 2) return true;
            if (answer != 1) return false;

            try
            {
                var win = new LogVerifierWindow(qsos, logName);
                win.StartWith(wrong[0].Problem);
                // The main window goes on working beside the Log Fixer; the others wait, as they do for their own button.
                if (owner == null || owner is MainWindow) { win.Show(); return false; }
                win.Owner = owner;
                win.ShowDialog();
                fixer = win;
            }
            catch (Exception ex)
            {
                Log.Swallow(ex);
                HolyMessageBox.ShowError("The Log Fixer could not be opened.\n\n" + ex.Message, "Export ADIF", owner);
            }
            return false;
        }
    }
}
