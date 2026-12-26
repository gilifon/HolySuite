using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace HolyLogger.Tests
{
    // RULES ABOUT HOW THE PROGRAM IS WRITTEN, checked by reading its source files.
    //
    // Some faults cannot be caught by running anything: they are a second copy of something that
    // must exist once. These tests read HolyLogger's .cs files and fail when such a copy appears.
    // tools/run-tests.ps1 says where the files are (HOLY_SRC); without it these tests do nothing.
    public static class SourceRuleTests
    {
        static string SourceFolder()
        {
            string dir = Environment.GetEnvironmentVariable("HOLY_SRC");
            return !string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir) ? dir : null;
        }

        // Every line of code (comments left out) in the main window's files, with where it is.
        static IEnumerable<KeyValuePair<string, string>> MainWindowCodeLines(string dir)
        {
            foreach (string file in Directory.GetFiles(dir, "MainWindow*.cs"))
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length; i++)
                {
                    string code = lines[i];
                    int comment = code.IndexOf("//", StringComparison.Ordinal);
                    if (comment >= 0) code = code.Substring(0, comment);
                    if (code.Trim().Length == 0) continue;
                    yield return new KeyValuePair<string, string>(Path.GetFileName(file) + ":" + (i + 1), code);
                }
            }
        }

        // ShowLogOnScreen is the one way a list of QSOs is put on screen. There used to be seven
        // copies of those steps and no two were the same - one of them left the table showing the
        // old list. A new "Qsos = ..." anywhere else is the eighth copy.
        [Test] public static void The_log_is_put_on_screen_in_one_place_only()
        {
            string dir = SourceFolder();
            if (dir == null) { Console.WriteLine("      (skipped: HOLY_SRC is not set)"); return; }

            var assign = new Regex(@"(?<![\w.])Qsos\s*=(?!=)");
            var found = MainWindowCodeLines(dir).Where(l => assign.IsMatch(l.Value)).ToList();

            var allowed = found.Where(l =>
                l.Value.Contains("Qsos = new ObservableCollection<QSO>();")      // the empty list the window starts with
                || l.Value.Contains("Qsos = fresh ??")).ToList();                // inside ShowLogOnScreen

            var extra = found.Except(allowed).Select(l => l.Key + "  " + l.Value.Trim()).ToList();
            Check.True(extra.Count == 0,
                "Qsos is set outside ShowLogOnScreen - call ShowLogOnScreen instead: " + string.Join(" | ", extra));
            Check.Equal(2, allowed.Count, "places where Qsos is set (the start of the window, and ShowLogOnScreen)");

            var cleared = MainWindowCodeLines(dir).Where(l => Regex.IsMatch(l.Value, @"(?<![\w.])Qsos\.Clear\(\)"))
                                                  .Select(l => l.Key).ToList();
            Check.True(cleared.Count == 0,
                "Qsos.Clear() empties the list on screen row by row - call ShowLogOnScreen instead: " + string.Join(", ", cleared));
        }

        [Test] public static void ShowLogOnScreen_still_does_every_step()
        {
            string dir = SourceFolder();
            if (dir == null) { Console.WriteLine("      (skipped: HOLY_SRC is not set)"); return; }

            // The main window is many files (MainWindow.*.cs); the function is in one of them.
            string text = Directory.GetFiles(dir, "MainWindow*.cs").Select(File.ReadAllText)
                .FirstOrDefault(t => t.Contains("private void ShowLogOnScreen(")) ?? "";
            int start = text.IndexOf("private void ShowLogOnScreen(", StringComparison.Ordinal);
            Check.True(start >= 0, "ShowLogOnScreen exists in one of the MainWindow files");
            int end = text.IndexOf("public void ReloadActiveLogQsos()", start, StringComparison.Ordinal);
            Check.True(end > start, "ReloadActiveLogQsos comes after it");
            string body = text.Substring(start, end - start);

            foreach (string step in new[]
            {
                "Qsos.CollectionChanged -= Qsos_CollectionChanged",
                "Qsos.CollectionChanged += Qsos_CollectionChanged",
                "FilteredQsos = null",
                "_foreignFilterRows = null",
                "DataContext = Qsos",
                "LastQSO = Qsos.FirstOrDefault()",
                "searchWindow.ReplaceSource(Qsos)",
                "statisticsWindow.ReplaceSource(Qsos)"
            })
                Check.True(body.Contains(step), "ShowLogOnScreen has the step: " + step);
        }

        // A contact from JTDX was stored and never uploaded, because the uploads stood in the form's Add
        // alone. Both ways in must call the one function, and that function must reach all three services.
        [Test] public static void Typed_and_received_QSOs_are_uploaded_the_same_way()
        {
            string dir = SourceFolder();
            if (dir == null) { Console.WriteLine("      (skipped: HOLY_SRC is not set)"); return; }

            var lines = MainWindowCodeLines(dir).ToList();
            Func<string, string, bool> has = (file, text) =>
                lines.Any(l => l.Key.StartsWith(file + ":", StringComparison.Ordinal) && l.Value.Contains(text));

            Check.True(has("MainWindow.QsoForm.cs", "UploadLoggedQso(qso)"), "a typed QSO is uploaded");
            Check.True(has("MainWindow.Udp.cs", "UploadLoggedQso(stored)"), "a QSO from another program is uploaded");
            foreach (string service in new[] { "Eqsl", "Qrz", "Clublog" })
            {
                var calls = lines.Where(l => l.Value.Contains("_ = SendOneQsoTo" + service + "(")).Select(l => l.Key).ToList();
                Check.True(calls.Count == 1 && calls[0].StartsWith("MainWindow.QsoPush.cs:", StringComparison.Ordinal),
                    service + " is called from UploadLoggedQso only: " + string.Join(", ", calls));
            }
        }
    }
}
