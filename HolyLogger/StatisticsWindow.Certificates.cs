using DXCCManager;
using HolyParser;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // THE POTENTIAL CERTIFICATES FOLDER (his plan, 2026-12-05): a folder per certificate provider - the
    // ARRL now, eQSL and others later - each listing ALL of that provider's certificates. Pointing at one
    // shows a report from this log: does it qualify, what is still missing, and what was left out and why.
    // The rules themselves are in ArrlCertificates.cs.
    public partial class StatisticsWindow
    {
        private List<CertResult> _certResults;     // null = count again (see InvalidateSourceStats)
        private CertResult _certShown;
        private bool _certProvidersBuilt;

        private static readonly Brush CertGreen = HexBrushStatic("#2E9E4F");

        private static Brush HexBrushStatic(string hex)
        {
            var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            b.Freeze();
            return b;
        }

        // Called whenever the folder is opened or the page is recounted.
        private void RefreshCertificates()
        {
            try
            {
                if (!_certProvidersBuilt)
                {
                    _certProvidersBuilt = true;
                    LB_CertProvider.Items.Clear();
                    LB_CertProvider.Items.Add(new ListBoxItem { Content = "ARRL", Tag = "ARRL" });
                    LB_CertProvider.SelectedIndex = 0;   // fires LB_CertProvider_SelectionChanged
                    return;
                }
                FillCertificateList();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void LB_CertProvider_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            try { FillCertificateList(); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void FillCertificateList()
        {
            if (_certResults == null) _certResults = ArrlCertificates.Evaluate(CertQsos(out string home), home);

            string keep = _certShown != null ? _certShown.Id : null;
            LB_Certificates.SelectionChanged -= LB_Certificates_SelectionChanged;
            LB_Certificates.Items.Clear();
            foreach (var r in _certResults)
            {
                var row = new DockPanel { LastChildFill = true };
                var status = new TextBlock
                {
                    Text = r.ShortStatus,
                    FontWeight = FontWeights.Bold,
                    Foreground = r.Qualifies ? CertGreen : (Brush)FindResource("MutedTextBrush"),
                    Margin = new Thickness(8, 0, 0, 0),
                };
                DockPanel.SetDock(status, Dock.Right);
                row.Children.Add(status);
                row.Children.Add(new TextBlock { Text = r.Name, TextTrimming = TextTrimming.CharacterEllipsis });

                var item = new ListBoxItem { Content = row, Tag = r, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                item.MouseEnter += (s, e) => ShowCertReport((CertResult)((ListBoxItem)s).Tag);
                LB_Certificates.Items.Add(item);
                if (r.Id == keep) LB_Certificates.SelectedItem = item;
            }
            if (LB_Certificates.SelectedIndex < 0 && LB_Certificates.Items.Count > 0) LB_Certificates.SelectedIndex = 0;
            LB_Certificates.SelectionChanged += LB_Certificates_SelectionChanged;
            ShowSelectedCert();
        }

        private void LB_Certificates_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelectedCert();

        // The mouse has left the list: back to the certificate that was clicked.
        private void LB_Certificates_MouseLeave(object sender, MouseEventArgs e) => ShowSelectedCert();

        private void ShowSelectedCert()
        {
            if (LB_Certificates.SelectedItem is ListBoxItem item && item.Tag is CertResult r) ShowCertReport(r);
        }

        // What the rules need from each QSO of the open list. home = the log's own country's name.
        private List<CertQso> CertQsos(out string home)
        {
            var list = new List<CertQso>();
            home = null;
            if (_allQsos == null) return list;

            // THE LOG'S OWN COUNTRY (Rule 9a: every QSO of one award from the same country). The log's
            // callsign says it; a log with none set takes the country most of its QSOs were made from.
            int homeCode = 0;
            DXCC homeDxcc = Resolve(ActiveLogCallsign());
            if (homeDxcc != null && homeDxcc.IsDxccEntity) homeCode = CodeOfDxcc(homeDxcc);
            var myCode = new Dictionary<QSO, int>();
            foreach (QSO q in _allQsos)
            {
                if (q == null || string.IsNullOrWhiteSpace(q.MyCall)) continue;
                DXCC d = Resolve(q.MyCall, q.Date);
                myCode[q] = d != null && d.IsDxccEntity ? CodeOfDxcc(d) : 0;
            }
            if (homeCode == 0 && myCode.Count > 0)
                homeCode = myCode.Values.Where(c => c != 0).GroupBy(c => c)
                                 .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
            if (homeCode != 0) home = EntityNameOf(homeCode);

            foreach (QSO q in _allQsos)
            {
                if (q == null) continue;
                int code = EntityCodeOf(q);
                if (code == 0) continue;
                int from;
                bool fromHome = homeCode == 0 || !myCode.TryGetValue(q, out from) || from == 0 || from == homeCode;
                list.Add(new CertQso
                {
                    Entity = code,
                    DeletedEntity = IsDeletedEntityCode(code),
                    Band = NormalizeBand(q.Band),
                    Mode = q.Mode,
                    Date = q.Date,
                    Satellite = string.Equals((q.PROP_MODE ?? "").Trim(), "SAT", StringComparison.OrdinalIgnoreCase)
                                || !string.IsNullOrWhiteSpace(q.SAT_NAME),
                    Lotw = q.LotwQslRcvd == 1,
                    Paper = q.PaperQslRcvd == 1,
                    Granted = ArrlCertificates.HasDxccCredit(q.CreditGranted),
                    FromHome = fromHome,
                });
            }
            return list;
        }

        private static int CodeOfDxcc(DXCC d)
        {
            if (d == null) return 0;
            if (d.DxccCode > 0) return d.DxccCode;
            try { return CountryLookup.Shared.EntityCodeForCountry(d.Name); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // ---- the report --------------------------------------------------------------------------------

        private void ShowCertReport(CertResult r)
        {
            if (r == null || ReferenceEquals(r, _certShown) && CertReportPanel.Children.Count > 0) return;
            _certShown = r;
            var p = CertReportPanel;
            p.Children.Clear();
            Brush muted = (Brush)FindResource("MutedTextBrush");
            Brush danger = (Brush)FindResource("Danger");
            Brush accent = (Brush)FindResource("AccentBrush");

            p.Children.Add(new TextBlock { Text = r.Name, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = accent });
            p.Children.Add(Para(r.Rule, muted, 2));

            // THE ANSWER, in one line.
            string answer;
            if (r.IsPoints)
                answer = r.Qualifies ? "You qualify: " + r.Points.ToString("N0") + " points."
                                     : "Not yet: " + r.Points.ToString("N0") + " of " + r.PointsNeeded.ToString("N0")
                                       + " points, " + (r.PointsNeeded - r.Points).ToString("N0") + " more needed.";
            else if (r.Parts.Count == 1)
            {
                var one = r.Parts[0];
                answer = r.Qualifies ? "You qualify: " + one.Confirmed.Count + " countries confirmed."
                                     : "Not yet: " + one.Confirmed.Count + " of " + one.Needed + " countries confirmed, "
                                       + (one.Needed - one.Confirmed.Count) + " more needed.";
            }
            else
            {
                int done = r.Parts.Count(x => x.Done);
                string what = r.Parts[0].Label.EndsWith("m") ? "bands" : "modes";
                answer = r.Qualifies ? "You qualify on all " + r.Parts.Count + " " + what + "."
                                     : "Not yet: " + done + " of " + r.Parts.Count + " " + what + " done.";
            }
            var status = Para(answer, r.Qualifies ? CertGreen : danger, 12);
            status.FontSize = 18;
            status.FontWeight = FontWeights.Bold;
            p.Children.Add(status);

            // How far a few more QSLs would take it.
            if (!r.Qualifies && r.Parts.Count == 1 && !r.IsPoints)
            {
                var one = r.Parts[0];
                int need = one.Needed - one.Confirmed.Count;
                int wait = one.WorkedNotConfirmed.Count;
                p.Children.Add(Para(wait == 0
                        ? "No worked country is waiting for a confirmation here."
                        : wait >= need
                            ? wait + " worked countries are not confirmed yet - confirming " + need + " of them is enough."
                            : wait + " worked countries are not confirmed yet. Even with all of them you need "
                              + (need - wait) + " new countries.",
                    null, 6));
            }

            if (r.Parts.Count > 1) p.Children.Add(PartsTable(r, muted));

            // The countries to ask a QSL from.
            foreach (var part in r.Parts)
            {
                if (part.WorkedNotConfirmed.Count == 0) continue;
                if (part.Done && !r.IsPoints && r.Parts.Count > 1) continue;
                string where = r.Parts.Count > 1 ? " on " + part.Label : "";
                p.Children.Add(Heading("Worked" + where + ", not confirmed yet (" + part.WorkedNotConfirmed.Count + ")"));
                p.Children.Add(Para(Names(part.WorkedNotConfirmed), null, 0));
            }

            foreach (string note in r.Notes)
                p.Children.Add(Para("• " + note, muted, 6));

            // The confirmed countries, folded away: long, and the count above already says it.
            foreach (var part in r.Parts)
            {
                if (part.Confirmed.Count == 0) continue;
                string where = r.Parts.Count > 1 ? " on " + part.Label : "";
                p.Children.Add(new Expander
                {
                    Header = "Confirmed" + where + " (" + part.Confirmed.Count + ")",
                    FontSize = 16,
                    Margin = new Thickness(0, 10, 0, 0),
                    Foreground = (Brush)FindResource("TextBrush"),
                    Content = Para(Names(part.Confirmed), null, 4),
                });
            }

            SV_CertReport.ScrollToTop();
        }

        private Grid PartsTable(CertResult r, Brush muted)
        {
            var g = new Grid { Margin = new Thickness(0, 10, 0, 4), HorizontalAlignment = HorizontalAlignment.Left };
            string[] head = r.IsPoints
                ? new[] { r.Parts[0].Label.EndsWith("m") ? "Band" : "Mode", "Confirmed", "Worked, not confirmed" }
                : new[] { r.Parts[0].Label.EndsWith("m") ? "Band" : "Mode", "Confirmed", "Needed", "Worked, not confirmed" };
            for (int c = 0; c < head.Length; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i <= r.Parts.Count; i++) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (int c = 0; c < head.Length; c++)
                Cell(g, 0, c, head[c], muted, FontWeights.Bold);
            for (int i = 0; i < r.Parts.Count; i++)
            {
                var part = r.Parts[i];
                Brush b = r.IsPoints ? null : (part.Done ? CertGreen : (Brush)FindResource("Danger"));
                int c = 0;
                Cell(g, i + 1, c++, part.Label, null, FontWeights.Bold);
                Cell(g, i + 1, c++, part.Confirmed.Count.ToString(), b, FontWeights.Bold);
                if (!r.IsPoints) Cell(g, i + 1, c++, part.Needed.ToString(), null, FontWeights.Normal);
                Cell(g, i + 1, c++, part.WorkedNotConfirmed.Count > 0 ? part.WorkedNotConfirmed.Count.ToString() : "", null, FontWeights.Normal);
            }
            return g;
        }

        private static void Cell(Grid g, int row, int col, string text, Brush fg, FontWeight weight)
        {
            var tb = new TextBlock
            {
                Text = text,
                FontWeight = weight,
                Margin = new Thickness(0, 1, 22, 1),
                HorizontalAlignment = col == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
            };
            if (fg != null) tb.Foreground = fg;
            Grid.SetRow(tb, row);
            Grid.SetColumn(tb, col);
            g.Children.Add(tb);
        }

        private TextBlock Heading(string text)
            => new TextBlock { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 12, 0, 2), TextWrapping = TextWrapping.Wrap };

        private static TextBlock Para(string text, Brush fg, double top)
        {
            var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            if (fg != null) tb.Foreground = fg;
            return tb;
        }

        private string Names(IEnumerable<int> codes)
            => string.Join(", ", codes.Select(EntityNameOf).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
    }
}
