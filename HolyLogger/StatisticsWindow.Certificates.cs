using DXCCManager;
using HolyParser;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // THE POTENTIAL CERTIFICATES FOLDER (his plan, 2026-12-05): a folder per certificate provider - the
    // ARRL now, eQSL and others later - each listing ALL of that provider's certificates. Clicking one
    // shows a report from this log: does it qualify, and what is still missing.
    // The rules themselves are in ArrlCertificates.cs.
    public partial class StatisticsWindow
    {
        private List<CertResult> _certResults;     // null = count again (see InvalidateSourceStats)
        private List<CertQso> _certQsoList;        // the QSOs the certificates were counted from
        private int _certUsaNoState;               // LoTW-confirmed USA QSOs with no state, of the same count
        private CertResult _certShown;
        private bool _certProvidersBuilt;
        private bool _certAgKnown;                 // eQSL's AG list was there when the certificates were counted
        private bool _agRefreshing;

        // eQSL's AG list, fetched once when missing or a week old. A new list counts the certificates again.
        private async void RefreshAgListIfOld()
        {
            if (_agRefreshing || !EqslAgList.IsOld) return;
            _agRefreshing = true;
            try
            {
                if (await EqslAgList.RefreshAsync())
                {
                    _certResults = null;
                    if (_potentialPage) FillCertificateList();
                    if (_summaryPage) RefreshSummary();
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            // Left set: one try a window is enough, a failed one is not repeated on every click.
        }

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
                    // eQSL's eAwards (his request, 2026-12-08), in the same layout as the ARRL's.
                    LB_CertProvider.Items.Add(new ListBoxItem { Content = "eQSL", Tag = EqslCertificates.Provider });
                    // QRZ's Operating Awards (his request, 2026-12-08), the same way.
                    LB_CertProvider.Items.Add(new ListBoxItem { Content = "QRZ", Tag = QrzCertificates.Provider });
                    // CQ's WAZ (4X1ZQ's wish, 2027-01-01).
                    LB_CertProvider.Items.Add(new ListBoxItem { Content = "CQ WAZ", Tag = WazCertificates.Provider });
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
            EnsureCertResults();
            FillCertificateListFromResults();
        }

        // Counts every provider's certificates once; null _certResults means count again. The
        // Achievements Summary reads the same results.
        private void EnsureCertResults()
        {
            if (_certResults == null)
            {
                List<CertQso> qsos = CertQsos(out string home);
                _certQsoList = qsos;
                // The Honor Roll needs the current DXCC list less 9 - counted from the same list as every "/ 340" here.
                _certResults = ArrlCertificates.Evaluate(qsos, home, ActiveEntityCount());
                // VUCC, in the ARRL's list after WAS (his request, 2026-12-08).
                _certResults.AddRange(VuccCertificates.Evaluate(qsos));
                // eQSL's are counted with them, though shown on their own tab: the cluster watch is
                // saved from all of them at once.
                _certResults.AddRange(EqslCertificates.Evaluate(qsos, home, _certAgKnown));
                EnsureEntityTable();
                _certResults.AddRange(QrzCertificates.Evaluate(qsos, home, _activeCodes));
                _certResults.AddRange(WazCertificates.Evaluate(qsos, home));
                SaveClusterWatch();
                _certHome = HomeLatLng(home);
                _certUsaNoState = ArrlCertificates.ConfirmedUsaWithoutState(qsos);
            }
        }

        private void FillCertificateListFromResults()
        {
            string provider = (LB_CertProvider.SelectedItem as ListBoxItem)?.Tag as string ?? "ARRL";
            // eQSL's list of AG stations, fetched in the background when missing or a week old; the
            // certificates are counted again when it comes.
            if (provider == EqslCertificates.Provider) RefreshAgListIfOld();
            string keep = _certShown != null ? _certShown.Id : null;
            LB_Certificates.SelectionChanged -= LB_Certificates_SelectionChanged;
            LB_Certificates.Items.Clear();
            string family = null;
            foreach (var r in _certResults.Where(x => x.Provider == provider))
            {
                // A heading over each family of certificates. It cannot be clicked or selected.
                if (r.Family != family)
                {
                    family = r.Family;
                    LB_Certificates.Items.Add(new ListBoxItem
                    {
                        Content = new TextBlock
                        {
                            Text = r.FamilyTitle ?? (family == "WAS" ? "WAS - Worked All States" : family),
                            FontWeight = FontWeights.Bold,
                            Foreground = (Brush)FindResource("AccentBrush"),
                        },
                        IsHitTestVisible = false,
                        Focusable = false,
                        Margin = new Thickness(0, LB_Certificates.Items.Count == 0 ? 0 : 10, 0, 0),
                    });
                }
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
                // The list is narrow (his wish, 2026-12-06): a name that does not fit ends in "..." and
                // shows whole when pointed at.
                row.Children.Add(new TextBlock { Text = r.ListName ?? r.Name, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = r.Name });

                var item = new ListBoxItem { Content = row, Tag = r, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                LB_Certificates.Items.Add(item);
                if (r.Id == keep) LB_Certificates.SelectedItem = item;
            }
            if (LB_Certificates.SelectedIndex < 0)
                LB_Certificates.SelectedItem = LB_Certificates.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag is CertResult);
            LB_Certificates.SelectionChanged += LB_Certificates_SelectionChanged;
            ShowSelectedCert();
        }

        // A big report (5-Band, 10-Band, the Challenge) takes about half a second to build: the spinner
        // shows while it does (his wish, 2026-12-06). The window paints the spinner first, then builds.
        private void LB_Certificates_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!(LB_Certificates.SelectedItem is ListBoxItem item) || !(item.Tag is CertResult r)) return;
            CertBusy.Show("Opening " + r.Name + "...");
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try { ShowSelectedCert(); }
                finally { CertBusy.Hide(); }
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        // The spinner over the certificates page, made the first time it is needed.
        private BusySpinner _certBusy;
        private BusySpinner CertBusy
        {
            get
            {
                if (_certBusy == null)
                {
                    _certBusy = new BusySpinner { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    Grid.SetRow(_certBusy, 1);
                    Panel.SetZIndex(_certBusy, 5);
                    PotentialPanel.Children.Add(_certBusy);
                }
                return _certBusy;
            }
        }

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

            // eQSL counts a card only from a station with Authenticity Guaranteed (EqslCertificates).
            HashSet<string> ag = EqslAgList.Load();
            _certAgKnown = ag != null;

            foreach (QSO q in _allQsos)
            {
                if (q == null) continue;
                int code = EntityCodeOf(q);
                if (code == 0) continue;
                int from;
                bool fromHome = homeCode == 0 || !myCode.TryGetValue(q, out from) || from == 0 || from == homeCode;
                string call = (q.DXCall ?? "").Trim();
                string prop = (q.PROP_MODE ?? "").Trim().ToUpperInvariant();
                // The continent and CQ zone as logged; a QSO logged without them takes its callsign's.
                string continent = q.Continent;
                int.TryParse((q.CQZone ?? "").Trim(), out int zone);
                if (string.IsNullOrWhiteSpace(continent) || zone == 0)
                {
                    DXCC d = Resolve(call, q.Date);
                    if (string.IsNullOrWhiteSpace(continent)) continent = d?.Continent;
                    if (zone == 0 && d != null) zone = d.CqZone;
                }
                list.Add(new CertQso
                {
                    Eqsl = q.EqslQslRcvd == 1,
                    Ag = ag == null || ag.Contains(call),
                    Continent = EqslCertificates.WacContinent(continent, EntityNameOf(code), call),
                    CqZone = zone,
                    Eme = prop == "EME",
                    Internet = prop == "INTERNET" || prop == "ECH" || prop == "IRL",
                    MyLocator = q.MyLocator,
                    Qrz = q.QrzQslRcvd == 1,
                    Grid = q.DXLocator,
                    County = q.Cnty,
                    Call = call,
                    CountryName = EntityNameOf(code),
                    Repeater = prop == "RPT",
                    ShipOrAir = ArrlCertificates.IsShipOrAircraft(call),
                    Entity = code,
                    DeletedEntity = IsDeletedEntityCode(code),
                    CountryGone = IsDeletedEntityCode(code) && CountryEndedBefore(code, q.Date),
                    Band = NormalizeBand(q.Band),
                    Mode = q.Mode,
                    State = q.State,
                    UsEntity = ArrlCertificates.UsEntityOf(code, EntityNameOf(code)),
                    Date = q.Date,
                    Satellite = string.Equals((q.PROP_MODE ?? "").Trim(), "SAT", StringComparison.OrdinalIgnoreCase)
                                || !string.IsNullOrWhiteSpace(q.SAT_NAME),
                    Lotw = q.LotwQslRcvd == 1,
                    Paper = q.PaperQslRcvd == 1,
                    Granted = ArrlCertificates.HasDxccCredit(q.CreditGranted),
                    VuccGranted = ArrlCertificates.HasCredit(q.CreditGranted, "VUCC"),
                    FromHome = fromHome,
                    Source = q,
                });
            }
            return list;
        }

        // True when a deleted country had already ended on the QSO's date (Club Log keeps the day each
        // deleted country ended). A QSO with no date cannot be judged, so it is not held against.
        private static bool CountryEndedBefore(int code, string adifDate)
        {
            if (string.IsNullOrWhiteSpace(adifDate) || adifDate.Trim().Length < 8) return false;
            // ...or a country the ARRL did not count yet on that date (ArrlDates, his rule 2026-12-16).
            try
            {
                DateTime when = CountryLookup.QsoDate(adifDate);
                return CountryLookup.Shared.EntityHadCeasedBy(code, when) || ArrlDates.NotCounting(code, when);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private static int CodeOfDxcc(DXCC d)
        {
            if (d == null) return 0;
            if (d.DxccCode > 0) return d.DxccCode;
            try { return CountryLookup.Shared.EntityCodeForCountry(d.Name); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return 0; }
        }

        // ---- the report --------------------------------------------------------------------------------
        //
        // TO BE SEEN, NOT READ (his words, 2026-12-05: "users don't want to read, they want to view").
        // The answer in one line, a coloured bar, then a table of countries with a green number (confirmed QSOs), an orange
        // W (Worked, waiting for a QSL - his choice over a clock, 2026-12-05) or a red cross (not worked). A certificate of several bands or
        // modes gets one column each, and lists only the countries with a gap unless "Show all" is ticked.

        // The cross is the heavy one of Segoe UI Symbol: the Segoe MDL2 icon is one thin line and does not
        // get bold (his wish, 2026-12-06: every cross bold, in every column).
        private static readonly FontFamily IconFont = new FontFamily("Segoe UI Symbol");
        private static readonly FontFamily WordFont = new FontFamily("Segoe UI");
        private const string GlyphCross = "✖", MarkWorked = "W";
        private static readonly Brush CertAmber = HexBrushStatic("#C98000");
        private static readonly Brush CertRed = HexBrushStatic("#D13438");
        private static readonly Brush CertBarAmber = HexBrushStatic("#F2B544");
        private static readonly Brush CertBarRed = HexBrushStatic("#F4B6B6");
        private static readonly Brush CertBarGreen = HexBrushStatic("#5FAE2E");
        // Behind the number of a paper card that still has to reach the ARRL (his wish, 2026-12-06).
        private static readonly Brush CertCyan = HexBrushStatic("#8CF2FF");

        // One cell of the table: the mark, its colour, and a number beside it.
        public sealed class CertCell
        {
            public string Glyph { get; set; }
            public FontFamily Font { get; set; } = IconFont;   // the W is a letter, the others icons
            public Brush Fg { get; set; }
            public string Num { get; set; }
            public int Rank { get; set; }      // 0 confirmed, 1 worked (W), 2 not worked - the sort order
            public string Tip { get; set; }
            // The band's paper half (his wish, 2026-12-06: two columns per band, Conf and Paper).
            public int Paper { get; set; }
            public string PaperNum => Paper > 0 ? Paper.ToString() : "";
            public string PaperCross => Paper > 0 ? "" : GlyphCross;
            public Brush PaperFg { get; set; }
            public Brush PaperBg { get; set; }
            public string PaperTip { get; set; }
            // The band's Granted part: G or a minus.
            public bool Granted { get; set; }
            public string GrantedMark => Granted ? "G" : "−";
            public Brush GrantedFg => Granted ? CountryItem.GrantedGold : ThemeManager.Brush("MutedTextBrush");
            public string GrantedTip => Granted ? "Granted by the ARRL for DXCC" : "Not granted by the ARRL";
            public int GrantedRank => Granted ? 0 : 1;
        }

        public sealed class CertRow
        {
            public ImageSource Flag { get; set; }
            public string Country { get; set; }
            public int Qsos { get; set; }
            public string QsosText => Qsos > 0 ? Qsos.ToString() : "";
            public int Paper { get; set; }
            public string PaperText => Paper > 0 ? Paper.ToString() : "";
            public string PaperCross => Paper > 0 ? "" : GlyphCross;     // no card: a red cross (his wish)
            public Brush PaperFg { get; set; }
            public Brush PaperBg { get; set; }
            public FontWeight PaperWeight { get; set; } = FontWeights.Normal;
            public string PaperTip { get; set; }
            public CertCell[] Cells { get; set; }
            public int Gaps { get; set; }
            public string GapsText => Gaps > 0 ? Gaps.ToString() : "";
            public int Crosses { get; set; }
            public int Code { get; set; }
            public string CodeText { get; set; }
        }

        private void ShowCertReport(CertResult r)
        {
            if (r == null || ReferenceEquals(r, _certShown) && CertReportHead.Children.Count > 0) return;
            _certShown = r;
            CertScroll.ScrollToTop();
            var head = CertReportHead;
            head.Children.Clear();
            Brush muted = (Brush)FindResource("MutedTextBrush");
            Brush accent = (Brush)FindResource("AccentBrush");

            // The name, and at the right end of the same line how old the LoTW confirmations are (his
            // wish, 2026-12-08: there is room up there).
            // THE LoTW CHECK BUTTON sits at the far right of this line, so it is in the same place in
            // every report (his wish, 2026-12-08: it used to move with the bar or the answer line).
            // The button always has its room, whatever the name: a long name wraps onto a second line,
            // and the LoTW line is held to two short lines (his note, 2026-12-08: names can be long).
            var titleRow = new Grid();
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            titleRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var name = new TextBlock { Text = r.Name, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = accent,
                                       VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var age = r.IsEqsl ? EqslAge(muted) : r.IsQrz ? QrzAge(muted) : LotwAge(accent, muted);
            age.VerticalAlignment = VerticalAlignment.Center;
            age.TextWrapping = TextWrapping.Wrap;
            age.Margin = new Thickness(16, 0, 0, 0);
            var check = r.IsEqsl ? EqslCheckButton() : r.IsQrz ? QrzCheckButton() : LotwCheckButton();
            check.Margin = new Thickness(12, 0, 0, 0);
            check.VerticalAlignment = VerticalAlignment.Center;
            titleRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            titleRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(age, 1);
            Grid.SetColumn(check, 2);
            titleRow.Children.Add(name);
            titleRow.Children.Add(age);
            titleRow.Children.Add(check);
            // Where the LoTW line goes, by the room there is: on one line between the name and the button;
            // else on two short lines there; else on its own line under the name, at the right.
            double placedFor = -1;
            titleRow.SizeChanged += (s, e) =>
            {
                double width = titleRow.ActualWidth;
                if (width <= 0 || Math.Abs(width - placedFor) < 1) return;
                placedFor = width;
                var inf = new Size(double.PositiveInfinity, double.PositiveInfinity);
                name.Measure(inf); check.Measure(inf);
                age.MaxWidth = double.PositiveInfinity; age.Measure(inf);
                double room = width - name.DesiredSize.Width - check.DesiredSize.Width;
                bool below;
                if (age.DesiredSize.Width <= room) below = false;
                else if (AgeTwoLines + 16 <= room) { age.MaxWidth = AgeTwoLines; below = false; }
                else below = true;
                Grid.SetRow(age, below ? 1 : 0);
                Grid.SetColumn(age, below ? 0 : 1);
                Grid.SetColumnSpan(age, below ? 3 : 1);
                age.HorizontalAlignment = below ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
                age.Margin = below ? new Thickness(0, 2, 0, 0) : new Thickness(16, 0, 0, 0);
            };
            head.Children.Add(titleRow);
            head.Children.Add(Para(r.Rule, muted, 2));
            // Who can apply: the log cannot tell, so it is said (eQSL's rule 2, QRZ's membership).
            if (!string.IsNullOrEmpty(r.ApplyNote)) head.Children.Add(Para(r.ApplyNote, muted, 2));
            if (r.IsEqsl)
            {
                if (!r.AgKnown)
                {
                    var agNote = Para("eQSL's list of stations with Authenticity Guaranteed is not downloaded yet, so every eQSL is counted here. "
                                      + "Press \"Check eQSL Updates\" to get it.", CertAmber, 6);
                    agNote.FontWeight = FontWeights.Bold;
                    head.Children.Add(agNote);
                }
            }

            // THE STATES MAY NOT HAVE BEEN READ YET (his idea, 2026-12-06). The LoTW check saves each
            // confirmation's state only since the WAS certificates were added; a log last checked in
            // full before that has confirmed USA QSOs with no state, and the report would show far
            // too few states without a word of why. So the day of the last full check is kept
            // ("LotwStatesRead", written by Get All LoTW Confirmations), and until there is one - and
            // while such QSOs exist - a WAS report says what to press.
            if (r.States && !r.IsEqsl && _certUsaNoState > 0 && LogState("LotwStatesRead").Length == 0)
            {
                var note = Para((_certUsaNoState == 1 ? "1 confirmed USA QSO has" : _certUsaNoState.ToString("N0") + " confirmed USA QSOs have")
                                + " no state yet. Press \"Get All LoTW Confirmations\" in the LoTW folder to fill the states in.",
                                CertAmber, 6);
                note.FontWeight = FontWeights.Bold;
                head.Children.Add(note);
                var open = new TextBlock
                {
                    Text = "Open the LoTW folder", Foreground = accent, Cursor = Cursors.Hand,
                    TextDecorations = TextDecorations.Underline, HorizontalAlignment = HorizontalAlignment.Left,
                    Margin = new Thickness(0, 2, 0, 0),
                };
                open.MouseLeftButtonUp += (s, e) =>
                {
                    var lotw = LB_Source.Items.Cast<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, ConfSource.Lotw));
                    if (lotw != null) LB_Source.SelectedItem = lotw;
                };
                head.Children.Add(open);
            }

            // THE ANSWER, in one line.
            bool single = r.Parts.Count == 1 && !r.IsPoints;
            string answer;
            if (r.IsPoints)
                answer = r.Qualifies ? "You qualify: " + r.Points.ToString("N0") + " " + r.PointsWord + "."
                                     : "Not yet: " + r.Points.ToString("N0") + " of " + r.PointsNeeded.ToString("N0")
                                       + " " + r.PointsWord + ", " + (r.PointsNeeded - r.Points).ToString("N0") + " more needed.";
            else if (single)
            {
                var one = r.Parts[0];
                // "331 countries confirmed, 5 of them deleted" (his rule, 2026-12-06).
                string ofDeleted = r.TakesDeleted && r.DeletedConfirmed > 0
                    ? " (" + r.DeletedConfirmed + " of them deleted)" : "";
                answer = r.Qualifies ? "You qualify: " + one.Confirmed.Count + " " + r.Units + " confirmed" + ofDeleted + "."
                                     : "Not yet: " + one.Confirmed.Count + " of " + one.Needed + " " + r.Units + " confirmed" + ofDeleted + ", "
                                       + (one.Needed - one.Confirmed.Count) + " more needed.";
            }
            else
            {
                int done = r.Parts.Count(x => x.Done);
                string what = r.Parts[0].Label.EndsWith("m") ? "bands" : "modes";
                answer = r.Qualifies ? "You qualify on all " + r.Parts.Count + " " + what + "."
                                     : "Not yet: " + done + " of " + r.Parts.Count + " " + what + " done.";
            }
            var status = Para(answer, r.Qualifies ? CertGreen : CertRed, 8);
            status.FontSize = 18;
            status.FontWeight = FontWeights.Bold;
            head.Children.Add(status);

            // DELETED COUNTRIES (his rule, 2026-12-06): an award that does not take them says so; one with
            // several bands that does take them says how many are in its band counts. (A one-column award
            // says it in the line above.) WAS counts states: nothing to say.
            if (r.Unit == CertUnit.Country)
            {
                string deletedLine = !r.TakesDeleted ? "No deleted " + r.Units + " are counted for this award."
                                   : !single && r.DeletedConfirmed > 0
                                       ? "The band counts include " + (r.DeletedConfirmed == 1 ? "1 deleted " + r.UnitOne + "." : r.DeletedConfirmed + " deleted " + r.Units + ".")
                                       : null;
                if (deletedLine != null) head.Children.Add(Para(deletedLine, muted, 2));
            }

            // THE BAR: green confirmed, amber waiting for a QSL, red still to work.
            FrameworkElement bar = null;
            if (single)
            {
                var one = r.Parts[0];
                bar = Bar(one.Confirmed.Count, one.WorkedNotConfirmed.Count, one.Needed, r.Units,
                          () => OpenConfirmedInWorkshop(one.ConfirmedList, r.Name + ", confirmed"));
            }
            else if (r.IsPoints)
                bar = Bar(r.Points, r.Parts.Sum(x => x.WorkedNotConfirmed.Count), r.PointsNeeded, r.PointsWord,
                          () => OpenConfirmedInWorkshop(r.Parts.SelectMany(x => x.ConfirmedList), r.Name + ", confirmed"));

            if (bar != null) head.Children.Add(bar);

            // WHAT TO DO NEXT (his idea, 2026-12-08): the report ends its top part with the steps that
            // bring the certificate closer - send the paper cards, get the worked ones confirmed, work the
            // rest - each with its list. It took over the paper-card sentence of 2026-12-06.
            head.Children.Add(WhatToDo(r, single));

            FrameworkElement bandsAndModes = BandModeTable(r);
            if (bandsAndModes != null) head.Children.Add(bandsAndModes);
            if (ArrlCertificates.HasUnitsByBand(r))
            {
                var byBand = new Button { Content = "Show the " + (r.States ? "50 states" : r.Units) + " by band", FontSize = 16, Height = 36, Padding = new Thickness(14, 0, 14, 0),
                                          Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
                byBand.Click += (s, e) =>
                {
                    try { new UnitsByBandWindow(r, AllUnits(r), u => UnitName(r, u), u => EntityCodeText(r, u), (qsos, what) => OpenConfirmedInWorkshop(qsos, what), GrantedAnyhow(r, single)) { Owner = this }.Show(); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                };
                head.Children.Add(byBand);
            }

            // What the marks mean, and for a many-column table the switch for complete rows.
            var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            legend.Children.Add(LegendItem("Number", WordFont, CertGreen, "Confirmed by " + r.Confirmer));
            legend.Children.Add(LegendItem(MarkWorked, WordFont, CertAmber, "Worked, waiting for a QSL"));
            legend.Children.Add(LegendItem(GlyphCross, IconFont, CertRed, r.ShowsPaper ? "Not confirmed" : "Not worked"));
            if (r.ShowsGranted) legend.Children.Add(LegendItem("G", WordFont, CountryItem.GrantedGold, "Granted by the ARRL"));
            if (r.Parts.Any(x => x.CardsToSend.Count > 0))
                legend.Children.Add(LegendItem("Number", WordFont, accent, "Paper card to send", CertCyan));
            // No "Show complete countries too" box any more (his decision, 2026-12-06: "list all
            // countries"): every table lists every country.
            head.Children.Add(legend);

            // Only the QSOs that can credit the user are shown. What the certificate cannot count
            // (satellite, 60 m, other modes...) is left out without a word - his decision, 2026-12-05:
            // the report is about what counts. r.Notes still says it, for the tests.
            FillCertTable(r, single);
            ShowCertMap(r);
        }

        // A low window: the report keeps at least this much table under it, and the page scrolls. The height
        // is set, not left free: a free height would make the DataGrid build all its 340 rows.
        private const double CertTableLeast = 220;

        private void CertReport_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            CertReport.Height = Math.Max(CertScroll.ActualHeight, CertReportHead.ActualHeight + CertTableLeast);
        }

        // THE CONFIRMED ONES BY BAND AND MODE (4X1ZQ's wish, 2026-12-29). Bands across: that is three or four
        // low rows, where bands down would push the country table out of the window. Null when there is
        // only one band and one mode: the line above says it already.
        private FrameworkElement BandModeTable(CertResult r)
        {
            CertGrid t = ArrlCertificates.BandModeGrid(r);
            int rows = t.Modes.Count, cols = t.Bands.Count;
            if (rows * cols <= 1) return null;

            // One mode needs no "All" row, one band no "All" column.
            int lastRow = rows == 1 ? 1 : rows + 1, lastCol = cols == 1 ? 1 : cols + 1;
            var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            for (int c = 0; c < lastCol; c++) g.ColumnDefinitions.Add(new ColumnDefinition());
            for (int y = 0; y <= lastRow; y++) g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });

            Brush text = (Brush)FindResource("TextBrush"), muted = (Brush)FindResource("MutedTextBrush"),
                  lines = (Brush)FindResource("ThemeBorderBrush");
            Func<int, int, string, Brush, bool, TextBlock> put = (row, col, words, colour, bold) =>
            {
                var word = new TextBlock { Text = words, FontSize = 16, Foreground = colour,
                                           FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                                           HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                var cell = new Border { BorderBrush = lines, BorderThickness = new Thickness(col == 0 ? 1 : 0, row == 0 ? 1 : 0, 1, 1),
                                        Background = row == 0 ? BandHeadBrush : null, Child = word };
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, col);
                g.Children.Add(cell);
                return word;
            };

            put(0, 0, "Band", Brushes.Black, false);
            for (int c = 0; c < lastCol; c++)
                put(0, c + 1, c == cols ? "All" : t.Bands[c].EndsWith("m") ? t.Bands[c] : t.Bands[c] + "m", Brushes.Black, c == cols);
            for (int y = 0; y < lastRow; y++)
            {
                string mode = y == rows ? "All" : t.Modes[y] == CertModeGroup.Cw ? "CW" : t.Modes[y].ToString();
                put(y + 1, 0, mode, text, y == rows);
                for (int c = 0; c < lastCol; c++)
                {
                    int n = t.Units[y, c];
                    TextBlock num = put(y + 1, c + 1, n == 0 ? "-" : n.ToString(), n == 0 ? muted : CertGreen, n > 0);
                    if (n == 0) continue;
                    List<CertQso> these = t.Qsos[y, c];
                    string band = c == cols ? "all bands" : t.Bands[c].EndsWith("m") ? t.Bands[c] : t.Bands[c] + "m";
                    num.TextDecorations = TextDecorations.Underline;
                    num.Cursor = Cursors.Hand;
                    num.ToolTip = "Open these QSOs in Log Workshop";
                    num.MouseLeftButtonUp += (s, e) =>
                        OpenConfirmedInWorkshop(these, r.Name + ", confirmed, " + band + (mode == "All" ? "" : " " + mode));
                }
            }
            // The columns are 50 wide where there is room and shrink to 41 ("160m" still fits) in a narrow
            // window; a log with very many bands scrolls sideways instead of being cut.
            var view = new ScrollViewer { Content = g, Margin = new Thickness(0, 10, 0, 0),
                                          HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                                          VerticalScrollBarVisibility = ScrollBarVisibility.Disabled };
            view.SizeChanged += (s, e) => g.Width = Math.Max(64 + 41 * lastCol, Math.Min(64 + 50 * lastCol, view.ActualWidth));
            return view;
        }

        private static readonly Brush BandHeadBrush = HexBrushStatic("#DEB887");   // the heading brown of the other tables

        // ---- the map ----
        //
        // WHERE THE CERTIFICATE'S QSOs ARE (his idea, 2026-12-05): a polar map in the place the left
        // folders leave, the station in the middle, and a dot IN THE BAND'S COLOUR for every confirmed
        // QSO that counts for the clicked certificate. A QSO with a grid locator is at its locator (one
        // dot per 4-character square and band); a QSO without one is at the centre of its country, and
        // there the bands of one country sit in a small ring so that none hides another.

        private LatLng? _certHome;                       // the middle of the map
        private readonly Dictionary<int, LatLng?> _entityCentres = new Dictionary<int, LatLng?>();
        private static readonly string[] MapBandOrder =
            { "160", "80", "60", "40", "30", "20", "17", "15", "12", "10", "6", "4", "2", "1.25", "70cm", "23cm", "13cm", "3cm" };
        private static readonly Pen MapRimPen = FrozenPen("#2A607A", 1.5);
        private static readonly Pen MapDotPen = FrozenPen("#202020", 0.6);
        private static readonly Pen MapHomePen = FrozenPen("#000000", 2);

        private static Pen FrozenPen(string hex, double thickness)
        {
            var pen = new Pen(HexBrushStatic(hex), thickness);
            pen.Freeze();
            return pen;
        }

        // The station: the locator most of the log's QSOs were made from; a log with none uses the
        // centre of its own country.
        private LatLng? HomeLatLng(string homeName)
        {
            try
            {
                string best = _allQsos?.Where(q => q != null && MaidenheadLocator.IsValidLocator(q.MyLocator))
                                       .GroupBy(q => q.MyLocator.Trim().ToUpperInvariant())
                                       .OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();
                if (best != null) return MaidenheadLocator.LocatorToLatLng(best);
                EnsureEntityTable();
                if (homeName != null && _codeByName.TryGetValue(homeName, out int code)) return EntityCentre(code);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            return null;
        }

        private LatLng? EntityCentre(int code)
        {
            if (_entityCentres.TryGetValue(code, out LatLng? known)) return known;
            LatLng? centre = null;
            try
            {
                string loc = DXCCManager.CountryLookup.Shared.EntityDetails(code)?.Locator;
                if (MaidenheadLocator.IsValidLocator(loc)) centre = MaidenheadLocator.LocatorToLatLng(loc);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            _entityCentres[code] = centre;
            return centre;
        }

        private void ShowCertMap(CertResult r)
        {
            if (CertMapImage == null || r == null) return;
            const double size = 480;                     // drawn at twice this, shown smooth
            LatLng station = _certHome ?? new LatLng { Lat = 0, Long = 0 };
            // WORKED ALL STATES gets a closer look: seen from most stations the whole USA is a
            // thumbnail on a map of the world, and 50 states cannot be told apart in it. So the map is
            // of North America - its middle and reach chosen so that Alaska, Hawaii, Maine and Florida
            // are all inside - and the station is marked only if it happens to be on it.
            LatLng home = r.States ? new LatLng { Lat = 45, Long = -115 } : station;
            double rim = r.States ? 45 : 180;

            // What to mark: band by band at each country's centre, and each locator square with a band.
            var atCentre = new Dictionary<int, List<string>>();
            var atLocator = new HashSet<string>();
            var bands = new HashSet<string>();
            foreach (var part in r.Parts)
                foreach (var c in part.ConfirmedList)
                {
                    string band = c.Band ?? "";
                    bands.Add(band);
                    string loc = (c.Source as QSO)?.DXLocator;
                    if (MaidenheadLocator.IsValidLocator(loc))
                        atLocator.Add(loc.Trim().Substring(0, 4).ToUpperInvariant() + "|" + band);
                    else
                    {
                        // A continent or a zone has no one place: its QSO's country is the dot's place.
                        int unit = r.States ? r.UnitOf(c) : c.Entity;
                        if (!atCentre.TryGetValue(unit, out var list)) atCentre[unit] = list = new List<string>();
                        if (!list.Contains(band)) list.Add(band);
                    }
                }
            int Order(string band) { int i = Array.IndexOf(MapBandOrder, band); return i < 0 ? MapBandOrder.Length : i; }
            // The band's own colour, as the cluster and the log show it. A bare number is said with its
            // "m": the colour table knows 2 m only by that name.
            Brush BandBrush(string band) => MainWindow.GetBandBrush(band.Length > 0 && char.IsDigit(band[band.Length - 1]) ? band + "m" : band);

            bool stationShown;
            var drawing = new DrawingGroup();
            using (DrawingContext dc = drawing.Open())
            {
                try { dc.DrawImage(PolarMapPainter.Map(home.Lat, home.Long, (int)size * 2, rim), new Rect(0, 0, size, size)); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                dc.DrawEllipse(null, MapRimPen, new Point(size / 2, size / 2), size / 2 - 0.75, size / 2 - 0.75);

                foreach (var kv in atCentre)
                {
                    LatLng? centre;
                    if (r.States)
                    {
                        ArrlCertificates.StateCentre(kv.Key, out double sLat, out double sLon);
                        centre = new LatLng { Lat = sLat, Long = sLon };
                    }
                    else centre = EntityCentre(kv.Key);
                    if (centre == null) continue;
                    Point p = PolarMapPainter.Project(centre.Value.Lat, centre.Value.Long, home.Lat, home.Long, size, rim);
                    if (!PolarMapPainter.Inside(p, size)) continue;
                    var list = kv.Value.OrderBy(Order).ToList();
                    for (int i = 0; i < list.Count; i++)
                    {
                        Point at = p;
                        if (list.Count > 1)
                        {
                            double a = 2 * Math.PI * i / list.Count, ring = list.Count <= 4 ? 3.5 : 5.5;
                            at = new Point(p.X + ring * Math.Sin(a), p.Y - ring * Math.Cos(a));
                        }
                        dc.DrawEllipse(BandBrush(list[i]), MapDotPen, at, 3, 3);
                    }
                }
                foreach (string key in atLocator.OrderBy(k => Order(k.Substring(5))))
                {
                    LatLng ll = MaidenheadLocator.LocatorToLatLng(key.Substring(0, 4));
                    Point p = PolarMapPainter.Project(ll.Lat, ll.Long, home.Lat, home.Long, size, rim);
                    if (!PolarMapPainter.Inside(p, size)) continue;
                    dc.DrawEllipse(BandBrush(key.Substring(5)), MapDotPen, p, 2.5, 2.5);
                }

                // The station itself: a cross - in the middle of the world map; on the closer map only
                // if the station is inside it.
                Point me = PolarMapPainter.Project(station.Lat, station.Long, home.Lat, home.Long, size, rim);
                stationShown = PolarMapPainter.Inside(me, size);
                if (stationShown)
                {
                    dc.DrawLine(MapHomePen, new Point(me.X - 6, me.Y), new Point(me.X + 6, me.Y));
                    dc.DrawLine(MapHomePen, new Point(me.X, me.Y - 6), new Point(me.X, me.Y + 6));
                }
            }
            drawing.Freeze();
            CertMapImage.Source = new DrawingImage(drawing);
            CertMapTitle.Text = r.Name + ": where the confirmed QSOs are";

            // The key: the colour of each band on the map, and the cross.
            CertMapLegend.Children.Clear();
            foreach (string band in bands.OrderBy(Order))
            {
                var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 2) };
                item.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 12, Height = 12, Fill = BandBrush(band), Stroke = MapDotPen.Brush, StrokeThickness = 0.6,
                    VerticalAlignment = VerticalAlignment.Center,
                });
                item.Children.Add(new TextBlock
                {
                    Text = band.EndsWith("cm") ? band.Replace("cm", " cm") : band + " m",
                    Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                });
                CertMapLegend.Children.Add(item);
            }
            if (stationShown)
            {
                var you = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 2) };
                you.Children.Add(new TextBlock { Text = "+", FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
                you.Children.Add(new TextBlock { Text = "Your station", Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
                CertMapLegend.Children.Add(you);
            }
        }

        // A bar of three parts. Grows past "needed" when more than that is confirmed or waiting.
        private FrameworkElement Bar(int confirmed, int waiting, int needed, string unit, Action openConfirmed)
        {
            int toWork = Math.Max(0, needed - confirmed - waiting);
            var g = new Grid { Height = 24, Margin = new Thickness(0, 10, 0, 0) };
            void Seg(int n, Brush b)
            {
                if (n <= 0) return;
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(n, GridUnitType.Star) });
                var cell = new Border { Background = b };
                Grid.SetColumn(cell, g.ColumnDefinitions.Count - 1);
                g.Children.Add(cell);
            }
            Seg(confirmed, CertBarGreen);
            Seg(waiting, CertBarAmber);
            Seg(toWork, CertBarRed);
            var frame = new Border
            {
                Child = g,
                BorderBrush = (Brush)FindResource("ThemeBorderBrush"),
                BorderThickness = new Thickness(1),
                MaxWidth = 560,
                HorizontalAlignment = HorizontalAlignment.Left,
                Width = 560,
            };

            var words = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            void Word(string text, Brush b)
            {
                words.Children.Add(new TextBlock { Text = text, Foreground = b, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 18, 0) });
            }
            Word(confirmed.ToString("N0") + " confirmed", CertGreen);
            // The confirmed number is a link: a click opens those QSOs in Log Workshop (his request).
            if (confirmed > 0)
            {
                var link = (TextBlock)words.Children[words.Children.Count - 1];
                link.Cursor = Cursors.Hand;
                link.TextDecorations = TextDecorations.Underline;
                link.ToolTip = "Open these QSOs in Log Workshop";
                link.MouseLeftButtonUp += (s, e) => openConfirmed();
            }
            if (waiting > 0) Word(waiting.ToString("N0") + " waiting for a QSL", CertAmber);
            if (toWork > 0) Word(toWork.ToString("N0") + " still to work", CertRed);
            // No "100 countries needed" here (his point, 2026-12-06): the rule line and the answer above
            // already say how many are needed.

            var sp = new StackPanel();
            sp.Children.Add(frame);
            sp.Children.Add(words);
            return sp;
        }

        private static FrameworkElement LegendItem(string glyph, FontFamily font, Brush fg, string text, Brush bg = null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = font, FontWeight = FontWeights.Bold, Foreground = fg, FontSize = 16, VerticalAlignment = VerticalAlignment.Center,
                                            Background = bg, Padding = bg == null ? new Thickness(0) : new Thickness(4, 0, 4, 0) });
            sp.Children.Add(new TextBlock { Text = " - " + text, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        // ---- the table ----

        private void FillCertTable(CertResult r, bool single)
        {
            EnsureEntityTable();
            // Every current country, plus any other country this certificate's QSOs reached (a deleted
            // one, where the certificate counts those). For Worked All States: the 50 states.
            var codes = new HashSet<int>(AllUnits(r));
            foreach (var p in r.Parts) codes.UnionWith(p.Qsos.Keys);

            var rows = new List<CertRow>();
            var toSend = single ? new HashSet<int>(r.Parts[0].CardsToSend.Select(r.UnitOf)) : new HashSet<int>();
            Brush accent = (Brush)FindResource("AccentBrush");
            var sendByPart = r.Parts.Select(x => new HashSet<int>(x.CardsToSend.Select(r.UnitOf))).ToList();
            var grantedAnyhow = GrantedAnyhow(r, single);
            foreach (int code in codes)
            {
                var cells = new CertCell[r.Parts.Count];
                int gaps = 0, qsos = 0, paper = 0;
                for (int i = 0; i < r.Parts.Count; i++)
                {
                    var p = r.Parts[i];
                    // The table's confirmation is LoTW's (or the ARRL's credit) alone - a paper card is not
                    // a confirmation here, it has its own Paper column (his rule, 2026-12-06).
                    int n = p.QsosOf(code), c = p.LotwQsosOf(code);
                    qsos += n;
                    paper += p.PaperQsosOf(code);
                    if (p.ByLotwOrArrl.Contains(code))
                        // The green number of confirmed QSOs is itself the proof, so no tick beside
                        // it (his point, 2026-12-05) - in every table, the many-band ones too, for consistency.
                        cells[i] = new CertCell { Glyph = "", Fg = CertGreen, Rank = 0, Num = c.ToString(),
                                                  Tip = n + " QSOs, " + c + " confirmed by " + r.Confirmer };
                    else if (n > 0)
                    {
                        gaps++;
                        cells[i] = new CertCell { Glyph = MarkWorked, Font = WordFont, Fg = CertAmber, Rank = 1, Num = "",
                                                  Tip = "Worked: " + n + (n == 1 ? " QSO" : " QSOs") + ", none confirmed by " + r.Confirmer + " yet"
                                                        + (r.IsEqsl && r.NotAgUnits > 0 ? " (an eQSL from a station without Authenticity Guaranteed does not count)" : "") };
                    }
                    else
                    {
                        gaps++;
                        cells[i] = new CertCell { Glyph = GlyphCross, Fg = CertRed, Rank = 2, Num = "", Tip = "Not worked" };
                    }
                    int pp = p.PaperQsosOf(code);
                    bool sendHere = sendByPart[i].Contains(code);
                    cells[i].Granted = p.GrantedUnits.Contains(code) || grantedAnyhow.Contains(code);
                    cells[i].Paper = pp;
                    cells[i].PaperFg = sendHere ? accent : CertGreen;
                    cells[i].PaperBg = sendHere ? CertCyan : null;
                    cells[i].PaperTip = pp == 0 ? "Not confirmed by paper QSL on " + p.Label
                        : (sendHere ? "No LoTW confirmation on " + p.Label + ": send one of these cards to " + r.CardsTo + "."
                                    : pp + (pp == 1 ? " QSO" : " QSOs") + " on " + p.Label + (pp == 1 ? " has" : " have") + " a paper card.")
                          + "\nClick to open " + (pp == 1 ? "it" : "them") + " in Log Workshop.";
                }
                string name = UnitName(r, code);
                bool send = toSend.Contains(code);
                rows.Add(new CertRow { Country = name, Qsos = qsos, Paper = paper, Cells = cells, Gaps = gaps, Flag = r.Unit == CertUnit.Country ? FlagOrNull(name) : null,
                                       Crosses = cells.Count(c => c.Rank == 2), Code = code, CodeText = EntityCodeText(r, code),
                                       // Green like the other confirmation folders (his wish); blue where the card must be sent.
                                       PaperFg = send ? accent : CertGreen,
                                       PaperBg = send ? CertCyan : null,
                                       PaperWeight = FontWeights.Bold,
                                       PaperTip = paper == 0 ? "Not confirmed by paper QSL"
                                                : (send ? "No LoTW confirmation: send one of these cards to " + r.CardsTo + "."
                                                        : paper + (paper == 1 ? " QSO has" : " QSOs have") + " a paper card.")
                                                  + "\nClick to open " + (paper == 1 ? "it" : "them") + " in Log Workshop." });
            }

            CertTable.ItemsSource = null;
            CertTable.Columns.Clear();
            // Every column sorts on a click, but not the flags: a flag is no order (his point, 2026-12-05).
            // A state has no flag: no flag column there.
            if (r.Unit == CertUnit.Country)
                CertTable.Columns.Add(new DataGridTemplateColumn { Header = "", CellTemplate = FlagTemplate(), CanUserSort = false, Width = 34 });
            // Zones go by number, 1 to 40, not by their names' letters.
            string nameSort = r.Unit == CertUnit.Zone || r.Unit == CertUnit.Day ? "Code" : "Country";
            DataGridColumn nameCol;
            if (single)
                CertTable.Columns.Add(nameCol = new DataGridTextColumn { Header = r.UnitHeader, Binding = new System.Windows.Data.Binding("Country"),
                                                                         SortMemberPath = nameSort, MinWidth = 150 });
            else
            {
                // Narrower beside the band columns (his wish, 2026-12-06): a long name ends in "..." and
                // shows whole when pointed at.
                var nameStyle = new Style(typeof(TextBlock));
                nameStyle.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
                nameStyle.Setters.Add(new Setter(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("Country")));
                CertTable.Columns.Add(nameCol = new DataGridTextColumn { Header = r.UnitHeader, Binding = new System.Windows.Data.Binding("Country"),
                                                                         SortMemberPath = nameSort, Width = 150, ElementStyle = nameStyle });
            }
            // THE ENTITY'S NUMBER BESIDE ITS NAME, as in the Worked and Missing tables, and a state's two letters
            // (4X1ZQ, 2026-12-31).
            if (r.Unit == CertUnit.Country || r.States)
                CertTable.Columns.Add(new DataGridTextColumn
                {
                    Header = new TextBlock { Text = r.UnitHeader + "\nCode", TextAlignment = TextAlignment.Center },
                    Binding = new System.Windows.Data.Binding("CodeText"), SortMemberPath = r.States ? "CodeText" : "Code", Width = 76, ElementStyle = CentredCell(),
                });
            DataGridColumn firstSort;
            if (single)
            {
                CertTable.Columns.Add(new DataGridTextColumn
                {
                    Header = "QSOs", Binding = new System.Windows.Data.Binding("QsosText"), SortMemberPath = "Qsos",
                    ElementStyle = RightAligned(),
                });
                firstSort = new DataGridTemplateColumn
                {
                    // "LoTW" over "Conf" (his wish, 2026-12-06).
                    Header = new TextBlock { Text = r.Confirmer + "\nConf", TextAlignment = TextAlignment.Center },
                    CellTemplate = CellTemplate(0), SortMemberPath = "Cells[0].Rank", MinWidth = 90,
                };
                CertTable.Columns.Add(firstSort);
                // eQSL takes no paper card: no paper column there.
                if (r.ShowsPaper)
                // The QSOs with a paper card (his wish, 2026-12-06), beside the LoTW confirmations: where the
                // cards are, and in cyan the ones to send to the ARRL.
                CertTable.Columns.Add(new DataGridTemplateColumn
                {
                    // "Conf" under it, as under LoTW (his wish, 2027-01-02).
                    Header = new TextBlock { Text = "Paper QSL\nConf", TextAlignment = TextAlignment.Center },
                    CellTemplate = PaperTemplate(), SortMemberPath = "Paper", Width = 90,
                });
                if (r.ShowsGranted)
                    CertTable.Columns.Add(new DataGridTemplateColumn
                    {
                        Header = "Granted", CellTemplate = new DataTemplate { VisualTree = GrantedMarkOf(0) },
                        SortMemberPath = "Cells[0].GrantedRank", Width = 80,
                    });
            }
            else
            {
                // How many bands (or modes) each country still lacks - fewest first, the nearest to helping.
                // "Miss", narrow: it holds one digit (his wish, 2026-12-06).
                var missStyle = new Style(typeof(TextBlock));
                missStyle.Setters.Add(new Setter(TextBlock.ForegroundProperty, CertRed));
                missStyle.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
                missStyle.Setters.Add(new Setter(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center));
                firstSort = new DataGridTextColumn
                {
                    Header = "Miss", Binding = new System.Windows.Data.Binding("GapsText"), SortMemberPath = "Gaps",
                    ElementStyle = missStyle, Width = 54,
                };
                CertTable.Columns.Add(firstSort);
                for (int i = 0; i < r.Parts.Count; i++)
                {
                    var p = r.Parts[i];
                    var hdr = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                    // The band's name always with its "m" (his wish, 2026-12-06), even where ten bands
                    // make the table scroll sideways.
                    hdr.Children.Add(new TextBlock { Text = p.Label, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
                                                     ToolTip = p.Label });
                    // The number with its word, "50 countries" (his wish, 2026-12-06: a bare number did not
                    // say what it was), centred; it may use the header's side padding to fit. The number keeps
                    // its colour and bold, the word is plain black text (his wish).
                    var count = new TextBlock
                    {
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextAlignment = TextAlignment.Center,
                        Margin = new Thickness(-6, 0, -6, 0),
                        ToolTip = p.ByLotwOrArrl.Count + " " + r.Units + " confirmed by " + r.Confirmer + (r.IsPoints ? "" : " of " + p.Needed + " needed"),
                    };
                    count.Inlines.Add(new System.Windows.Documents.Run(p.ByLotwOrArrl.Count.ToString())
                    {
                        FontWeight = FontWeights.Bold,
                        Foreground = r.IsPoints ? (Brush)FindResource("AccentBrush") : (p.ByLotwOrArrl.Count >= p.Needed ? CertGreen : CertRed),
                    });
                    // A one-column band (10-Band: LoTW only, no Paper half) is too narrow for both on one
                    // line: the word goes under the number there, rather than widening ten columns.
                    if (!r.ShowsPaper) count.Inlines.Add(new System.Windows.Documents.LineBreak());
                    var word = new System.Windows.Documents.Run((r.ShowsPaper ? " " : "") + (p.ByLotwOrArrl.Count == 1 ? r.UnitOne : r.Units))
                    { FontWeight = FontWeights.Normal };
                    word.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextBrush");
                    count.Inlines.Add(word);
                    hdr.Children.Add(count);
                    // Wide enough for the largest confirmed number of this band.
                    double conW = Math.Max(80, 18 + 10 * p.LotwQsos.Values.DefaultIfEmpty(0).Max().ToString().Length);
                    if (!r.ShowsPaper && !r.ShowsGranted)
                    {
                        // Paper cards do not count for this award: no paper half.
                        CertTable.Columns.Add(new DataGridTemplateColumn
                        {
                            Header = hdr, CellTemplate = CellTemplate(i), SortMemberPath = "Cells[" + i + "].Rank", Width = conW,
                        });
                        continue;
                    }
                    // TWO COLUMNS PER BAND (his wish, 2026-12-06): Conf, the confirmed QSOs, and Paper, the
                    // QSOs with a paper card - one table column cut in two, so the band's name sits over both.
                    // "LoTW" over "Conf" (his wish, 2026-12-06): two short lines, a narrow column.
                    conW = Math.Max(54, 14 + 10 * p.LotwQsos.Values.DefaultIfEmpty(0).Max().ToString().Length);
                    double papW = r.ShowsPaper ? 56 : 0, graW = r.ShowsGranted ? 64 : 0;
                    var sub = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-6, 2, -6, 0) };
                    sub.Children.Add(new TextBlock { Text = "LoTW\nConf", Width = conW, TextAlignment = TextAlignment.Center, ToolTip = "QSOs confirmed by LoTW" });
                    if (papW > 0) sub.Children.Add(new Border
                    {
                        Width = papW, BorderThickness = new Thickness(1, 0, 0, 0), BorderBrush = (Brush)FindResource("ThemeBorderBrush"),
                        Child = new TextBlock { Text = "Paper\nConf", TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = "QSOs with a paper card" },
                    });
                    if (graW > 0) sub.Children.Add(new Border
                    {
                        Width = graW, BorderThickness = new Thickness(1, 0, 0, 0), BorderBrush = (Brush)FindResource("ThemeBorderBrush"),
                        Child = new TextBlock { Text = "Granted", TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, ToolTip = "G = granted by the ARRL for DXCC" },
                    });
                    hdr.Children.Add(sub);
                    CertTable.Columns.Add(new DataGridTemplateColumn
                    {
                        Header = hdr, CellTemplate = CellTemplate(i, conW, papW, graW), SortMemberPath = "Cells[" + i + "].Rank",
                        Width = conW + papW + graW + 2,
                    });
                }
            }
            CertTable.ItemsSource = rows;
            // Every report opens in name order, A to Z (his wish, 2026-12-06; before, it opened confirmed
            // first or fewest missing first). A header click still sorts by any other column.
            SortCertTable(nameCol, ListSortDirection.Ascending);
            if (CertTable.Items.Count > 0) CertTable.ScrollIntoView(CertTable.Items[0]);
        }

        // A click on a header: this column, the other way round if it was already sorted. Equal rows
        // stay in country order (and on "Missing", those with fewer not-worked bands first).
        private void CertTable_Sorting(object sender, DataGridSortingEventArgs e)
        {
            e.Handled = true;
            SortCertTable(e.Column, e.Column.SortDirection == ListSortDirection.Ascending
                                    ? ListSortDirection.Descending : ListSortDirection.Ascending);
        }

        private void SortCertTable(DataGridColumn col, ListSortDirection dir)
        {
            if (col == null || CertTable.ItemsSource == null || string.IsNullOrEmpty(col.SortMemberPath)) return;
            foreach (var c in CertTable.Columns) c.SortDirection = null;
            col.SortDirection = dir;
            var view = System.Windows.Data.CollectionViewSource.GetDefaultView(CertTable.ItemsSource);
            using (view.DeferRefresh())
            {
                view.SortDescriptions.Clear();
                view.SortDescriptions.Add(new SortDescription(col.SortMemberPath, dir));
                if (col.SortMemberPath == "Gaps") view.SortDescriptions.Add(new SortDescription("Crosses", dir));
                if (col.SortMemberPath != "Country") view.SortDescriptions.Add(new SortDescription("Country", ListSortDirection.Ascending));
            }
        }

        // The confirmed QSOs that count for the certificate, in Log Workshop.
        private void OpenConfirmedInWorkshop(IEnumerable<CertQso> confirmed, string title)
        {
            var qsos = new System.Collections.ObjectModel.ObservableCollection<QSO>();
            var seen = new HashSet<QSO>();
            foreach (var c in confirmed)
                if (c.Source is QSO q && seen.Add(q)) qsos.Add(q);
            if (qsos.Count > 0) QsoSubsetRequested?.Invoke(qsos, title);
        }

        private static ImageSource FlagOrNull(string name)
        {
            try { return GetFlagImage(name); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return null; }
        }

        private static Style RightAligned(Brush fg = null)
        {
            var st = new Style(typeof(TextBlock));
            if (fg != null)
            {
                st.Setters.Add(new Setter(TextBlock.ForegroundProperty, fg));
                st.Setters.Add(new Setter(TextBlock.FontWeightProperty, FontWeights.Bold));
            }
            st.Setters.Add(new Setter(TextBlock.HorizontalAlignmentProperty, HorizontalAlignment.Right));
            st.Setters.Add(new Setter(TextBlock.MarginProperty, new Thickness(6, 0, 10, 0)));
            return st;
        }

        // The paper number: bold blue where the card still has to reach the ARRL.
        private DataTemplate PaperTemplate()
        {
            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("PaperText"));
            tb.SetBinding(TextBlock.FontWeightProperty, new System.Windows.Data.Binding("PaperWeight"));
            tb.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("PaperFg"));
            tb.SetBinding(TextBlock.BackgroundProperty, new System.Windows.Data.Binding("PaperBg"));
            tb.SetValue(TextBlock.PaddingProperty, new Thickness(4, 0, 4, 0));
            tb.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            // A link, like the Confirmed number: a click opens this country's QSOs with a card (his wish).
            tb.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
            tb.SetValue(TextBlock.TextDecorationsProperty, TextDecorations.Underline);
            tb.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
            {
                if (!((s as FrameworkElement)?.DataContext is CertRow row) || row.Paper == 0
                    || _certShown == null || _certShown.Parts.Count == 0) return;
                var shown = _certShown;
                OpenConfirmedInWorkshop(shown.Parts[0].PaperList.Where(q => shown.UnitOf(q) == row.Code),
                                        row.Country + ", " + shown.Name + ", paper QSL");
                e.Handled = true;
            }));

            // No card at all: a cross, red like the Confirmed column's (his choice, 2026-12-06).
            var cross = new FrameworkElementFactory(typeof(TextBlock));
            cross.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("PaperCross"));
            cross.SetValue(TextBlock.FontFamilyProperty, IconFont);
            cross.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            cross.SetValue(TextBlock.FontSizeProperty, 18.0);
            cross.SetValue(TextBlock.ForegroundProperty, CertRed);
            cross.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cross.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);

            var g = new FrameworkElementFactory(typeof(Grid));
            g.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            g.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("PaperTip"));
            g.AppendChild(tb);
            g.AppendChild(cross);
            return new DataTemplate { VisualTree = g };
        }

        private static DataTemplate FlagTemplate()
        {
            var img = new FrameworkElementFactory(typeof(Image));
            img.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Flag"));
            img.SetValue(Image.WidthProperty, 24.0);
            img.SetValue(Image.HeightProperty, 16.0);
            img.SetValue(Image.MarginProperty, new Thickness(4, 2, 4, 2));
            return new DataTemplate { VisualTree = img };
        }

        // The mark of part i, centred: the number of confirmed QSOs (a link), a W or a cross. Given the
        // widths, the band's Paper part beside it: the QSOs with a card (a link) or a cross. Then its
        // Granted part.
        private DataTemplate CellTemplate(int i, double conW = 0, double papW = 0, double graW = 0)
        {
            string at = "Cells[" + i + "].";
            var sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            sp.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            sp.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            sp.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding(at + "Tip"));

            var glyph = new FrameworkElementFactory(typeof(TextBlock));
            glyph.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(at + "Glyph"));
            glyph.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(at + "Fg"));
            glyph.SetBinding(TextBlock.FontFamilyProperty, new System.Windows.Data.Binding(at + "Font"));
            glyph.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            glyph.SetValue(TextBlock.FontSizeProperty, 18.0);
            glyph.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            sp.AppendChild(glyph);

            var num = new FrameworkElementFactory(typeof(TextBlock));
            num.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(at + "Num"));
            num.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(at + "Fg"));
            num.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            num.SetValue(FrameworkElement.MarginProperty, new Thickness(2, 0, 2, 0));
            num.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            // The country's confirmed number is a link too: a click opens those QSOs in Log Workshop.
            num.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
            num.SetValue(TextBlock.TextDecorationsProperty, TextDecorations.Underline);
            num.SetValue(FrameworkElement.ToolTipProperty, "Open these QSOs in Log Workshop");
            num.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
            {
                if (!((s as FrameworkElement)?.DataContext is CertRow row) || _certShown == null || i >= _certShown.Parts.Count) return;
                var part = _certShown.Parts[i];
                var shown = _certShown;
                OpenConfirmedInWorkshop(part.LotwList.Where(q => shown.UnitOf(q) == row.Code),
                                        row.Country + ", " + _certShown.Name + ", confirmed");
                e.Handled = true;
            }));
            sp.AppendChild(num);
            if (papW <= 0 && graW <= 0) return new DataTemplate { VisualTree = sp };

            var conBox = new FrameworkElementFactory(typeof(Border));
            conBox.SetValue(FrameworkElement.WidthProperty, conW);
            conBox.AppendChild(sp);
            var both = new FrameworkElementFactory(typeof(StackPanel));
            both.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            both.AppendChild(conBox);
            if (papW > 0) both.AppendChild(PaperPartOf(i, papW));
            if (graW > 0)
            {
                var graBox = new FrameworkElementFactory(typeof(Border));
                graBox.SetValue(FrameworkElement.WidthProperty, graW);
                graBox.SetValue(Border.BorderThicknessProperty, new Thickness(1, 0, 0, 0));
                graBox.SetResourceReference(Border.BorderBrushProperty, "GridLine");
                graBox.AppendChild(GrantedMarkOf(i));
                both.AppendChild(graBox);
            }
            return new DataTemplate { VisualTree = both };
        }

        // The gold G, or a minus, of part i.
        private static FrameworkElementFactory GrantedMarkOf(int i)
        {
            string at = "Cells[" + i + "].";
            var g = new FrameworkElementFactory(typeof(TextBlock));
            g.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(at + "GrantedMark"));
            g.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(at + "GrantedFg"));
            g.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding(at + "GrantedTip"));
            g.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            g.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            g.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            return g;
        }

        private FrameworkElementFactory PaperPartOf(int i, double papW)
        {
            string at = "Cells[" + i + "].";
            var pnum = new FrameworkElementFactory(typeof(TextBlock));
            pnum.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(at + "PaperNum"));
            pnum.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding(at + "PaperFg"));
            pnum.SetBinding(TextBlock.BackgroundProperty, new System.Windows.Data.Binding(at + "PaperBg"));
            pnum.SetValue(TextBlock.PaddingProperty, new Thickness(4, 0, 4, 0));
            pnum.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            pnum.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            pnum.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            pnum.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
            pnum.SetValue(TextBlock.TextDecorationsProperty, TextDecorations.Underline);
            pnum.AddHandler(UIElement.MouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) =>
            {
                if (!((s as FrameworkElement)?.DataContext is CertRow row) || _certShown == null || i >= _certShown.Parts.Count) return;
                if (row.Cells[i].Paper == 0) return;
                var part = _certShown.Parts[i];
                var shown = _certShown;
                OpenConfirmedInWorkshop(part.PaperList.Where(q => shown.UnitOf(q) == row.Code),
                                        row.Country + ", " + shown.Name + ", " + part.Label + ", paper QSL");
                e.Handled = true;
            }));
            var pcross = new FrameworkElementFactory(typeof(TextBlock));
            pcross.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(at + "PaperCross"));
            pcross.SetValue(TextBlock.FontFamilyProperty, IconFont);
            pcross.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            pcross.SetValue(TextBlock.FontSizeProperty, 18.0);
            pcross.SetValue(TextBlock.ForegroundProperty, CertRed);
            pcross.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            pcross.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var pgrid = new FrameworkElementFactory(typeof(Grid));
            pgrid.SetValue(Panel.BackgroundProperty, Brushes.Transparent);
            pgrid.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding(at + "PaperTip"));
            pgrid.AppendChild(pnum);
            pgrid.AppendChild(pcross);
            var papBox = new FrameworkElementFactory(typeof(Border));
            papBox.SetValue(FrameworkElement.WidthProperty, papW);
            papBox.SetValue(Border.BorderThicknessProperty, new Thickness(1, 0, 0, 0));
            papBox.SetResourceReference(Border.BorderBrushProperty, "GridLine");
            papBox.AppendChild(pgrid);
            return papBox;
        }

        // ---- the cluster watch ----

        // What the ticked certificates still need, for the cluster (see CertificateWatch).
        private void SaveClusterWatch()
        {
            try
            {
                if (_certResults == null) return;
                EnsureEntityTable();
                CertificateWatch.Save(StateLogId, _certResults, _activeCodes,
                                      code => CertificateWatch.KeyOf(code, EntityNameOf(code)));
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ---- how old the LoTW confirmations are ----

        // Older than this, a report asks for a new LoTW download.
        private const int LotwOldDays = 30;

        // HOW OLD ARE THE CONFIRMATIONS (his point, 2026-12-08: "if he did not update his confirmation
        // status for a long time, he may have confirmations that are not yet stored in his log"). The
        // day of the last LoTW download ("LotwLastDownload", saved by every check since 2026-12-08). A
        // log checked only before that has the day of its newest LoTW QSL instead ("LotwLastQsl") - the
        // check was on that day or later, so the age shown is never too young. Over 30 days, or never: the
        // line turns orange. The "Check LoTW Updates" button beside the bar is there either way.
        private const double AgeTwoLines = 340;   // the LoTW line's width when it takes two lines beside the name

        private TextBlock LotwAge(Brush accent, Brush muted)
        {
            string day = LogState("LotwLastDownload");
            if (day.Length == 0) day = LogState("LotwLastQsl");
            DateTime when = DateTime.MinValue;
            bool known = System.Text.RegularExpressions.Regex.IsMatch(day, @"^\d{4}-\d{2}-\d{2}")
                         && DateTime.TryParseExact(day.Substring(0, 10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                                                   System.Globalization.DateTimeStyles.None, out when);
            int days = known ? Math.Max(0, (int)(DateTime.UtcNow.Date - when.Date).TotalDays) : -1;
            bool old = !known || days > LotwOldDays;

            string text = !known ? "Your LoTW confirmations were never downloaded into this log."
                        : "LoTW confirmations last downloaded " + (days == 0 ? "today" : days == 1 ? "yesterday" : days + " days ago")
                          + " (" + when.ToString("yyyy-MM-dd") + ").";   // orange and the button say the rest
            var line = Para(text, old ? CertAmber : muted, 0);
            line.TextAlignment = TextAlignment.Right;
            line.Margin = new Thickness(16, 6, 0, 0);
            if (old) line.FontWeight = FontWeights.Bold;
            return line;
        }

        // The LoTW folder's own "Check LoTW Updates", in every report: it opens the LoTW folder and
        // starts the check there.
        private Button LotwCheckButton()
        {
            var get = new Button
            {
                Content = "Check LoTW Updates", FontSize = 16, Height = 36, Padding = new Thickness(14, 0, 14, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                // White on green (his wish, 2026-12-08).
                Foreground = Brushes.White, Background = CertGreen, BorderBrush = CertGreen,
                ToolTip = "Opens the LoTW folder and downloads your new confirmations",
            };
            get.Click += (s, e) =>
            {
                var lotw = LB_Source.Items.Cast<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, ConfSource.Lotw));
                if (lotw == null) return;
                LB_Source.SelectedItem = lotw;
                // The check starts once the LoTW folder is up, as if its own button were pressed, and
                // comes back to this certificate when it has finished.
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _lotwCheckFromCertificate = true;
                    BTN_CheckLotw_Click(BTN_CheckLotw, new RoutedEventArgs());
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };
            return get;
        }

        // ---- the same two for eQSL ----

        // How old the eQSL confirmations are: the day of the last eQSL check ("EqslLastCheck", saved by
        // every check as yyyyMMddHHmm). Orange when older than 30 days, or never.
        private TextBlock EqslAge(Brush muted)
        {
            string stamp = LogState("EqslLastCheck");
            DateTime when = DateTime.MinValue;
            bool known = stamp.Length >= 8
                         && DateTime.TryParseExact(stamp.Substring(0, 8), "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                                                   System.Globalization.DateTimeStyles.None, out when);
            int days = known ? Math.Max(0, (int)(DateTime.UtcNow.Date - when.Date).TotalDays) : -1;
            bool old = !known || days > LotwOldDays;
            string text = !known ? "Your eQSL confirmations were never downloaded into this log."
                        : "eQSL confirmations last downloaded " + (days == 0 ? "today" : days == 1 ? "yesterday" : days + " days ago")
                          + " (" + when.ToString("yyyy-MM-dd") + ").";
            var line = Para(text, old ? CertAmber : muted, 0);
            line.TextAlignment = TextAlignment.Right;
            if (old) line.FontWeight = FontWeights.Bold;
            return line;
        }

        // The eQSL folder's own check, in every eQSL report: it opens the eQSL folder, checks for new
        // cards there (and the AG list when it is old), and comes back to the report when done.
        private Button EqslCheckButton()
        {
            var get = new Button
            {
                Content = "Check eQSL Updates", FontSize = 16, Height = 36, Padding = new Thickness(14, 0, 14, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Foreground = Brushes.White, Background = CertGreen, BorderBrush = CertGreen,
                ToolTip = "Opens the eQSL folder and downloads your new eQSL cards",
            };
            get.Click += (s, e) =>
            {
                var eqsl = LB_Source.Items.Cast<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, ConfSource.Eqsl));
                if (eqsl == null) return;
                LB_Source.SelectedItem = eqsl;
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    bool done = false;
                    try { done = await RunEqslCheck(incremental: true); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                    if (!done) return;   // a stopped or failed check stays in the eQSL folder, where its message is
                    var potential = LB_Source.Items.Cast<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, ConfSource.Potential));
                    if (potential != null) LB_Source.SelectedItem = potential;
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };
            return get;
        }

        // ---- the same two for QRZ ----

        // How old the QRZ confirmations are: the day of the last QRZ check ("QrzLastCheck", yyyy-MM-dd).
        private TextBlock QrzAge(Brush muted)
        {
            string stamp = LogState("QrzLastCheck");
            DateTime when = DateTime.MinValue;
            bool known = stamp.Length >= 10
                         && DateTime.TryParseExact(stamp.Substring(0, 10), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                                                   System.Globalization.DateTimeStyles.None, out when);
            int days = known ? Math.Max(0, (int)(DateTime.UtcNow.Date - when.Date).TotalDays) : -1;
            bool old = !known || days > LotwOldDays;
            string text = !known ? "Your QRZ confirmations were never downloaded into this log."
                        : "QRZ confirmations last downloaded " + (days == 0 ? "today" : days == 1 ? "yesterday" : days + " days ago")
                          + " (" + when.ToString("yyyy-MM-dd") + ").";
            var line = Para(text, old ? CertAmber : muted, 0);
            line.TextAlignment = TextAlignment.Right;
            if (old) line.FontWeight = FontWeights.Bold;
            return line;
        }

        // The QRZ folder's own check, in every QRZ report: it opens the QRZ folder, downloads the QRZ
        // confirmations there, and comes back to the report when done.
        private Button QrzCheckButton()
        {
            var get = new Button
            {
                Content = "Check QRZ Updates", FontSize = 16, Height = 36, Padding = new Thickness(14, 0, 14, 0),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Foreground = Brushes.White, Background = CertGreen, BorderBrush = CertGreen,
                ToolTip = "Opens the QRZ folder and downloads your QRZ confirmations",
            };
            get.Click += (s, e) =>
            {
                var qrz = LB_Source.Items.Cast<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, ConfSource.Qrz));
                if (qrz == null) return;
                LB_Source.SelectedItem = qrz;
                Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try { await RunQrzCheck(incremental: false); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); return; }
                    if (!_qrzCheckOk) return;   // a stopped or failed check stays in the QRZ folder, where its message is
                    var potential = LB_Source.Items.Cast<ListBoxItem>().FirstOrDefault(i => Equals(i.Tag, ConfSource.Potential));
                    if (potential != null) LB_Source.SelectedItem = potential;
                }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };
            return get;
        }

        // ---- the rows: countries, states, continents or zones ----

        private IEnumerable<int> AllUnits(CertResult r)
        {
            if (r.AllowedUnits != null) return r.AllowedUnits;
            // Counties, stations, grid squares, QSOs and days have no list of all: only the worked ones.
            if (r.UnitNames != null) return Enumerable.Empty<int>();
            switch (r.Unit)
            {
                case CertUnit.State: return Enumerable.Range(1, ArrlCertificates.StateCount);
                case CertUnit.Continent: return Enumerable.Range(1, EqslCertificates.ContinentCount);
                case CertUnit.Zone: return Enumerable.Range(1, EqslCertificates.ZoneCount);
                default: return _activeCodes;
            }
        }

        // The entity's number or the state's two letters for a list, "" when the certificate counts other things.
        private static string EntityCodeText(CertResult r, int unit)
        {
            if (r.States && r.UnitNames == null) return ArrlCertificates.StateCode(unit);
            return r.Unit == CertUnit.Country && r.UnitNames == null && unit > 0 ? unit.ToString() : "";
        }

        private string UnitName(CertResult r, int unit)
        {
            if (r.UnitNames != null) return r.UnitNames.TryGetValue(unit, out string own) ? own : "";
            switch (r.Unit)
            {
                case CertUnit.State: return ArrlCertificates.StateName(unit);
                case CertUnit.Continent: return EqslCertificates.ContinentName(unit);
                case CertUnit.Zone: return EqslCertificates.ZoneName(unit);
                default: return EntityNameOf(unit);
            }
        }

        // ---- what to do next ----

        // One step of the "What to do next" box: the words, and a button that opens its list (or none).
        private sealed class CertStep
        {
            public string Text;
            public string Button;
            public string Tip;      // the button's; null = it opens a table
            public Action Click;
        }

        // The Mixed ones take any QSO, so an entity granted on a QSO that is not in this log is granted
        // there too, as in the LoTW and ARRL folders. For one mode or band only the QSOs can tell.
        private HashSet<int> GrantedAnyhow(CertResult r, bool single)
            => r.ShowsGranted && single && (r.Id ?? "").EndsWith("-MIXED", StringComparison.Ordinal)
                ? GrantedEntityCodes() : new HashSet<int>();

        // Enough is confirmed - but what has the ARRL already granted? "Apply for this award" is wrong advice
        // to a station that has it (2026-12-31: DXCC Mixed, 102 granted). Null = nothing granted here, so the
        // plain advice to apply.
        private string GrantedAdvice(CertResult r, bool single)
        {
            if (!single)
            {
                bool all = r.IsPoints ? r.Parts.Sum(p => p.GrantedUnits.Count) >= r.PointsNeeded
                                      : r.Parts.All(p => p.GrantedUnits.Count >= p.Needed);
                return all ? "The ARRL has already granted you enough for this award." : null;
            }
            var part = r.Parts[0];
            // The same entities that have a G in the table above (2027-01-01): it said "not granted yet, apply"
            // about an entity with a G, when the ARRL had granted it on a QSO that is not counted here.
            var anyhow = GrantedAnyhow(r, single);
            int have = part.Qsos.Keys.Count(u => part.GrantedUnits.Contains(u) || anyhow.Contains(u));
            int wait = part.Confirmed.Count(u => !part.GrantedUnits.Contains(u) && !anyhow.Contains(u));
            if (have == 0) return null;
            string Of(int n) => n + " " + (n == 1 ? r.UnitOne : r.Units);
            if (have < part.Needed)
                return "You have all you need. Apply to the ARRL for this award: " + Of(have) + (have == 1 ? " is" : " are")
                       + " already granted, and " + wait + " more " + (wait == 1 ? "is" : "are") + " confirmed.";
            return "The ARRL has already granted you " + Of(have) + ", enough for this award."
                   + (wait == 0 ? "" : " " + wait + " more " + (wait == 1 ? "is" : "are") + " confirmed but not granted yet: apply to the ARRL to add "
                                       + (wait == 1 ? "it." : "them."));
        }

        // Asking a station to confirm is no use while the QSO itself was not sent there.
        private static string NotSentYet(CertResult r, List<CertQso> waiting)
        {
            int n = waiting.Count(c => c.Source is QSO q && (r.IsEqsl ? q.EqslStatus : r.IsQrz ? q.QrzStatus : q.LotwStatus) == 0);
            return n == 0 ? "" : " " + (n == 1 ? "1 QSO was" : n + " QSOs were") + " not sent to " + r.Confirmer + " yet: upload " + (n == 1 ? "it" : "them") + " first.";
        }

        // The QSOs with the USA that this certificate could count, if the log had their state (or county).
        private List<CertQso> UsaWithoutPlace(CertResult r, List<CertPart> open)
        {
            bool county = r.Unit == CertUnit.County;
            if (!county && !r.States || _certQsoList == null) return new List<CertQso>();
            return _certQsoList.Where(q =>
                (q.UsEntity == ArrlCertificates.UsaEntity || q.UsEntity == 0 && q.Entity == ArrlCertificates.UsaEntity)
                && string.IsNullOrWhiteSpace(county ? q.County : q.State)
                && q.FromHome && !q.Internet && !q.Repeater && !(q.ShipOrAir && !r.IsEqsl)
                && (r.IsEqsl || q.Satellite == r.Satellite)
                && (string.IsNullOrEmpty(r.FirstDay) || string.CompareOrdinal(q.Date ?? "", r.FirstDay) >= 0)
                && (r.Satellite || open.Any(p => p.Takes(q.Band, q.Mode)))).ToList();
        }

        // WHAT TO DO NEXT (his idea, 2026-12-08: "give a summary of recommendation what he shall do").
        // Only the steps that apply, the quickest first:
        //   - qualified: apply to the ARRL;
        //   - paper cards that are a must: send them to the ARRL (the old paper-card sentence);
        //   - worked but not confirmed on LoTW: ask those stations to confirm;
        //   - how many confirmed ones are still needed, and the list of those not worked yet. The whole
        //     number, the needed less the confirmed (his decision, 2026-12-31): it used to take off the ones
        //     waiting for a confirmation too, and "1 on 40 m" beside 81 of 100 looked like a mistake.
        // Each step counts in the same numbers as the bar above it, and only on the bands (or modes)
        // still short - a band that is done needs nothing more.
        private FrameworkElement WhatToDo(CertResult r, bool single)
        {
            Brush accent = (Brush)FindResource("AccentBrush");
            var steps = new List<CertStep>();
            string unitOne = r.UnitOne;
            string conf = r.Confirmer;
            // eQSL counts a card only from a station with Authenticity Guaranteed.
            string countsHere = r.IsEqsl ? " that counts" : "";
            bool over = !r.Qualifies && r.WindowOver(DateTime.UtcNow);
            string granted = r.Qualifies && r.ShowsGranted ? GrantedAdvice(r, single) : null;
            if (granted != null)
                steps.Add(new CertStep { Text = granted });
            else if (r.OutOfReach(DateTime.UtcNow))
                steps.Add(new CertStep { Text = "Nothing: the days of this award are over, and you do not have enough QSOs from those days." });
            else if (r.Qualifies)
                steps.Add(new CertStep { Text = r.IsEqsl ? "You have all you need. Apply for this award on eQSL, under My Awards."
                                              : r.IsQrz ? "You have all you need. Apply for this award in your QRZ Logbook, under Awards."
                                              : r.IsCq ? "You have all you need. Apply for this award in LoTW, under Awards, and write the award's name in the notes there."
                                                         : "You have all you need. Apply to the ARRL for this award." });
            else
            {
                // The parts still short. The Challenge counts points over all its bands, so all of them.
                var open = r.IsPoints ? r.Parts : r.Parts.Where(p => !p.Done).ToList();

                // 1. The paper cards that are a must.
                var cards = r.Parts.SelectMany(x => x.CardsToSend).ToList();
                if (cards.Count > 0)
                    steps.Add(new CertStep
                    {
                        Text = (cards.Count == 1 ? "Send your paper QSL" : "Send your " + cards.Count + " paper QSLs") + " to " + r.CardsTo + ". "
                               + (cards.Count == 1 ? "It is from a " + unitOne + " that has" : "They are from " + r.Units + " that have")
                               + " no LoTW confirmation" + r.OrGrant + " yet.",
                        Button = cards.Count == 1 ? "Show this QSL" : "Show these " + cards.Count + " QSLs",
                        Click = () => ShowCardsToSend(r, cards),
                    });

                // 2. Worked, but no confirmation yet - and no paper card to send for it.
                var waitQsos = new List<CertQso>();
                int waitUnits = 0;
                var waitPer = new List<string>();
                foreach (var p in open)
                {
                    var carded = new HashSet<int>(p.CardsToSend.Select(r.UnitOf));
                    var units = new HashSet<int>(p.WorkedNotConfirmed.Where(u => !carded.Contains(u)));
                    waitUnits += units.Count;
                    if (units.Count > 0) waitPer.Add(units.Count + (waitPer.Count == 0 ? " " + (units.Count == 1 ? unitOne : r.Units) : "") + " on " + p.Label);
                    waitQsos.AddRange(p.CountedList.Where(q => units.Contains(r.UnitOf(q))));
                }
                if (waitUnits > 0)
                    steps.Add(new CertStep
                    {
                        // Band by band, or mode by mode: the same entity can wait on several, and one number
                        // for all of them was not a number of entities (2026-12-31).
                        Text = (single ? "You worked " + (waitUnits == 1 ? "1 " + unitOne : waitUnits + " " + r.Units)
                                             + " with no " + conf + " confirmation" + countsHere + " yet."
                                : r.IsPoints ? waitUnits + " more " + (waitUnits == 1 ? r.PointsWord.TrimEnd('s') : r.PointsWord) + " can come from QSOs with no " + conf + " confirmation yet."
                                : "You worked, with no " + conf + " confirmation yet: " + string.Join(", ", waitPer) + ".")
                               + NotSentYet(r, waitQsos) + " Ask "
                               + (waitQsos.Count == 1 ? "that station" : "those stations") + " to confirm on " + conf + "."
                               + (r.IsEqsl && r.NotAgUnits > 0
                                  ? " " + (r.NotAgUnits == 1 ? "1 " + unitOne + " has" : r.NotAgUnits + " " + r.Units + " have")
                                    + " an eQSL only from stations without Authenticity Guaranteed, which does not count."
                                  : ""),
                        Button = waitQsos.Count == 1 ? "Show this QSO" : "Show these " + waitQsos.Count + " QSOs",
                        Click = () => ShowCertList(r, "Waiting for a confirmation", CardRows(r, waitQsos),
                                                   (waitQsos.Count == 1 ? "1 QSO" : waitQsos.Count + " QSOs") + " waiting for a confirmation",
                                                   "Worked, but no " + conf + " confirmation" + countsHere + " yet. Ask these stations to confirm on " + conf + ".",
                                                   "QSOs waiting for a confirmation", waitQsos.Count == 1 ? "1 QSO." : waitQsos.Count + " QSOs.",
                                                   waitQsos),
                    });

                // A QSO with the USA counts for its state only when the log has the state (the county, for the counties).
                var noPlaceQsos = UsaWithoutPlace(r, open);
                if (noPlaceQsos.Count > 0)
                {
                    string missing = r.Unit == CertUnit.County ? "county" : "state";
                    int n = noPlaceQsos.Count;
                    steps.Add(new CertStep
                    {
                        Text = (n == 1 ? "1 QSO with the USA has no " + missing + " in your log, so it is"
                                       : n.ToString("N0") + " QSOs with the USA have no " + missing + " in your log, so they are")
                               + " not counted. Fill in the " + missing + ": it may be one you need.",
                        Button = n == 1 ? "Show this QSO" : "Show these " + n + " QSOs",
                        Tip = "Opens them in Log Workshop",
                        Click = () => OpenConfirmedInWorkshop(noPlaceQsos, r.Name + ", no " + missing),
                    });
                }

                // 3. How many are still needed.
                var notWorked = new List<PaperCardRow>();
                IEnumerable<int> all = AllUnits(r);
                string Place(int unit) => UnitName(r, unit) ?? "";
                if (r.IsPoints)
                {
                    int needed = r.PointsNeeded - r.Points;
                    if (needed > 0) steps.Add(new CertStep { Text = "You still need " + needed + " more confirmed " + (needed == 1 ? r.PointsWord.TrimEnd('s') : r.PointsWord) + "." });
                }
                else
                {
                    var perPart = new List<string>();
                    foreach (var p in open)
                    {
                        int needed = p.Needed - p.Confirmed.Count;
                        if (needed <= 0) continue;
                        perPart.Add(needed + " on " + p.Label);
                        foreach (int unit in all.Where(u => !p.Qsos.ContainsKey(u)))
                            notWorked.Add(new PaperCardRow { Place = Place(unit), EntityCode = EntityCodeText(r, unit), Band = single ? "" : p.Label });
                    }
                    if (perPart.Count > 0 && over)
                    {
                        int left = open.Sum(p => Math.Max(0, p.Needed - p.Confirmed.Count));
                        steps.Add(new CertStep { Text = "You still need " + left + " more confirmed " + (left == 1 ? unitOne : r.Units)
                                                        + ". The days of this award are over, so only confirmations can help, not new QSOs." });
                    }
                    else if (perPart.Count > 0)
                    {
                        int total = open.Sum(p => Math.Max(0, p.Needed - p.Confirmed.Count));
                        if (r.Unit != CertUnit.Zone)   // zones stay in number order
                            notWorked = notWorked.OrderBy(x => x.Place).ToList();   // stable: the bands stay in order
                        string listOf = single ? (notWorked.Count == 1 ? "1 " + unitOne : notWorked.Count + " " + r.Units)
                                               : notWorked.Count + " " + r.Units + " and bands";
                        steps.Add(new CertStep
                        {
                            Text = single ? "You still need " + total + " more confirmed " + (total == 1 ? unitOne : r.Units) + "."
                                          : "You still need: " + string.Join(", ", perPart) + ".",
                            // Grid squares, counties, QSOs ... have no list of the ones not worked.
                            Button = notWorked.Count == 0 ? null : "Show the " + notWorked.Count + " not worked",
                            Click = () => ShowCertList(r, "Not worked yet", notWorked, listOf + " not worked yet",
                                                       "You have no QSO that counts here with these yet.",
                                                       "not worked yet", notWorked.Count + (notWorked.Count == 1 ? " line." : " lines."), null),
                        });
                    }
                }
            }

            var box = new Grid();
            box.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            box.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            box.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            box.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var title = new TextBlock { Text = "What to do next", FontSize = 18, FontWeight = FontWeights.Bold, Foreground = accent };
            Grid.SetColumnSpan(title, 2);
            box.Children.Add(title);
            // THE CLUSTER TICK (his idea, 2026-12-08): the countries this certificate still needs get a
            // green frame in the cluster. Not for WAS (a spot has no state) or Satellite.
            if (CertificateWatch.CanWatch(r) && !r.Qualifies && !over)
            {
                // A green box that catches the eye (his wish, 2026-12-08), not a small tick: green
                // frame and green words while off, white on green while on.
                bool on = CertificateWatch.Ticked(StateLogId).Contains(r.Id);
                var words = new TextBlock { FontSize = 16, FontWeight = FontWeights.Bold };
                var watch = new Border
                {
                    Child = words, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(2),
                    BorderBrush = CertGreen, Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand,
                    VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = CertificateWatch.Tip(r),
                };
                Action paint = () =>
                {
                    words.Text = on ? "🔔 Cluster alert ON ✓" : "🔔 Alert me in the cluster";
                    words.Foreground = on ? Brushes.White : CertGreen;
                    watch.Background = on ? CertGreen : Brushes.Transparent;
                };
                paint();
                watch.MouseLeftButtonUp += (s, e) =>
                {
                    on = !on;
                    CertificateWatch.SetTicked(StateLogId, r.Id, on);
                    SaveClusterWatch();
                    paint();
                };
                Grid.SetColumn(watch, 2);
                box.Children.Add(watch);
            }
            else if (!r.Qualifies && !over)
            {
                // EVERY CERTIFICATE SAYS IT (his rule, 2026-12-08): where a spot cannot tell, why there is
                // no alert, in the button's place.
                var why = new TextBlock { Text = CertificateWatch.WhyNot(r), Foreground = (Brush)FindResource("MutedTextBrush"),
                                          TextWrapping = TextWrapping.Wrap, MaxWidth = 300, VerticalAlignment = VerticalAlignment.Center,
                                          Margin = new Thickness(12, 0, 0, 0) };
                Grid.SetColumn(why, 2);
                box.Children.Add(why);
            }
            for (int i = 0; i < steps.Count; i++)
            {
                box.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                int row = i + 1;
                var num = new TextBlock { Text = (i + 1) + ".", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 8, 0) };
                var text = new TextBlock { Text = steps[i].Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 12, 0),
                                           VerticalAlignment = VerticalAlignment.Center };
                Grid.SetRow(num, row); Grid.SetRow(text, row); Grid.SetColumn(text, 1);
                box.Children.Add(num); box.Children.Add(text);
                if (steps[i].Button != null)
                {
                    var b = new Button
                    {
                        Content = steps[i].Button, FontSize = 16, Height = 36, Padding = new Thickness(14, 0, 14, 0),
                        Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = steps[i].Tip ?? "A table you can save to a file",
                    };
                    Action click = steps[i].Click;
                    b.Click += (s, e) => click();
                    Grid.SetRow(b, row); Grid.SetColumn(b, 2);
                    box.Children.Add(b);
                }
            }
            return new Border
            {
                Child = box, BorderBrush = accent, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 8, 12, 10), Margin = new Thickness(0, 10, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 900,
            };
        }

        // THE CARDS TO SEND, IN A TABLE (his wish, 2026-12-06), with Save and Log Workshop there.
        private void ShowCardsToSend(CertResult r, List<CertQso> cards)
        {
            List<PaperCardRow> rows = CardRows(r, cards);
            ShowCertList(r, "Paper cards to send", rows,
                         (rows.Count == 1 ? "1 paper card" : rows.Count + " paper cards") + " to send to " + r.CardsTo,
                         "No LoTW confirmation" + r.OrGrant + " yet, and " + r.Name + " needs them. One card for each line.",
                         "paper cards to send", rows.Count == 1 ? "1 card." : rows.Count + " cards.", cards);
        }

        // One table window for every list of the report: the paper cards to send, the QSOs waiting for a
        // confirmation, the countries not worked yet. Save writes it as a text file; "Show them in Log
        // Workshop" is there when the lines are QSOs.
        private void ShowCertList(CertResult r, string what, List<PaperCardRow> rows, string heading, string explain,
                                  string fileWhat, string countLine, List<CertQso> qsos)
        {
            try
            {
                PaperCardsWindow win = null;
                win = new PaperCardsWindow(what + " - " + r.Name, r.Name + ": " + heading, explain, r.UnitHeader, rows,
                                           () => SaveCertList(r, rows, win, what, fileWhat, explain, countLine),
                                           qsos == null ? (Action)null : () => OpenConfirmedInWorkshop(qsos, r.Name + ", " + fileWhat))
                      { Owner = this };
                win.Show();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // One line per QSO - the country, the band and mode, the date and time and the call - so the
        // cards can be found in the box. Sorted by country, then date.
        private List<PaperCardRow> CardRows(CertResult r, List<CertQso> cards)
        {
            string Digits(string s) => new string((s ?? "").Where(char.IsDigit).ToArray());
            string DateText(string d) { d = Digits(d); return d.Length >= 8 ? d.Substring(0, 4) + "-" + d.Substring(4, 2) + "-" + d.Substring(6, 2) : d; }
            string TimeText(string t) { t = Digits(t); return t.Length >= 4 ? t.Substring(0, 2) + ":" + t.Substring(2, 2) : t; }
            string BandText(string b) => string.IsNullOrEmpty(b) ? "" : char.IsDigit(b[b.Length - 1]) ? b + " m" : b;
            string Place(CertQso c) => UnitName(r, r.UnitOf(c));
            return cards.Select(c => new PaperCardRow
            {
                Place = Place(c) ?? "",
                EntityCode = EntityCodeText(r, r.UnitOf(c)),
                Band = BandText(c.Band),
                Mode = (c.Mode ?? "").Trim(),
                Date = DateText(c.Date),
                Time = TimeText((c.Source as QSO)?.Time),
                Call = ((c.Source as QSO)?.DXCall ?? "").Trim(),
                DxccCode = (c.Source as QSO)?.DxccCode ?? 0,
                Country = (c.Source as QSO)?.Country,
            }).OrderBy(x => x.Place).ThenBy(x => x.Date).ThenBy(x => x.Time).ToList();
        }

        // A LIST AS A TEXT FILE: to keep, print or take to the card box.
        private void SaveCertList(CertResult r, List<PaperCardRow> rows, Window owner, string what, string fileWhat,
                                  string explain, string countLine)
        {
            owner = owner ?? this;
            try
            {
                string safe = string.Concat(r.Name.Select(c => System.IO.Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
                var save = new Microsoft.Win32.SaveFileDialog
                {
                    Filter = "Text file|*.txt",
                    DefaultExt = "txt",
                    Title = "Save the list",
                    FileName = safe + " - " + fileWhat + ".txt",
                    InitialDirectory = ExportedLogsFolder.Current,
                };
                if (save.ShowDialog(owner) != true) return;
                System.IO.File.WriteAllText(save.FileName, CertListText(r, rows, fileWhat, explain, countLine), Encoding.UTF8);
                ExportedLogsFolder.Remember(save.FileName);

                if (HolyMessageBox.ShowConfirm("The list is saved:\n" + save.FileName, what, HolyMsgType.Info, owner,
                                               yesText: "Open the list", noText: "Close"))
                    System.Diagnostics.Process.Start(save.FileName);
            }
            catch (Exception ex)
            {
                HolyMessageBox.ShowError("The list could not be saved.\n\n" + ex.Message
                                         + "\n\nIf the file is open in another program, close it and try again.",
                                         what, owner);
            }
        }

        // The text file: only the columns the list has (a "not worked" list has no dates or calls).
        private string CertListText(CertResult r, List<PaperCardRow> rows, string fileWhat, string explain, string countLine)
        {
            var cols = new List<(string head, Func<PaperCardRow, string> get)>
            {
                (r.UnitHeader, x => x.Place), ("Code", x => x.EntityCode), ("Band", x => x.Band), ("Mode", x => x.Mode),
                ("Date", x => x.Date), ("UTC", x => x.Time), ("Call", x => x.Call),
            };
            cols = cols.Where((c, i) => i == 0 || rows.Any(x => !string.IsNullOrEmpty(c.get(x)))).ToList();
            var widths = cols.Select(c => Math.Max(c.head.Length, rows.Select(x => (c.get(x) ?? "").Length).DefaultIfEmpty(0).Max()) + 2).ToList();
            string Line(Func<int, string> cell) => string.Concat(cols.Select((c, i) => (cell(i) ?? "").PadRight(widths[i]))).TrimEnd();

            var sb = new StringBuilder();
            sb.AppendLine(r.Name + " - " + fileWhat);
            sb.AppendLine("Log: " + (TB_LogName?.Text ?? "") + "    Made: " + DateTime.Now.ToString("yyyy-MM-dd"));
            sb.AppendLine(explain);
            sb.AppendLine();
            sb.AppendLine(Line(i => cols[i].head));
            sb.AppendLine(new string('-', widths.Sum()));
            foreach (var x in rows) sb.AppendLine(Line(i => cols[i].get(x)));
            sb.AppendLine();
            sb.AppendLine(countLine);
            return sb.ToString();
        }

        private static TextBlock Para(string text, Brush fg, double top)
        {
            var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            if (fg != null) tb.Foreground = fg;
            return tb;
        }
    }
}
