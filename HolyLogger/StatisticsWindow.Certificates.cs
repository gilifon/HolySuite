using DXCCManager;
using HolyParser;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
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
        private int _certUsaNoState;               // LoTW-confirmed USA QSOs with no state, of the same count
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
            if (_certResults == null)
            {
                List<CertQso> qsos = CertQsos(out string home);
                _certResults = ArrlCertificates.Evaluate(qsos, home);
                _certHome = HomeLatLng(home);
                _certUsaNoState = ArrlCertificates.ConfirmedUsaWithoutState(qsos);
            }

            string keep = _certShown != null ? _certShown.Id : null;
            LB_Certificates.SelectionChanged -= LB_Certificates_SelectionChanged;
            LB_Certificates.Items.Clear();
            string family = null;
            foreach (var r in _certResults)
            {
                // A heading over each family of certificates. It cannot be clicked or selected.
                if (r.Family != family)
                {
                    family = r.Family;
                    LB_Certificates.Items.Add(new ListBoxItem
                    {
                        Content = new TextBlock
                        {
                            Text = family == "WAS" ? "WAS - Worked All States" : family,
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
                row.Children.Add(new TextBlock { Text = r.Name, TextTrimming = TextTrimming.CharacterEllipsis });

                var item = new ListBoxItem { Content = row, Tag = r, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                LB_Certificates.Items.Add(item);
                if (r.Id == keep) LB_Certificates.SelectedItem = item;
            }
            if (LB_Certificates.SelectedIndex < 0)
                LB_Certificates.SelectedItem = LB_Certificates.Items.Cast<ListBoxItem>().FirstOrDefault(i => i.Tag is CertResult);
            LB_Certificates.SelectionChanged += LB_Certificates_SelectionChanged;
            ShowSelectedCert();
        }

        private void LB_Certificates_SelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelectedCert();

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
                    State = q.State,
                    UsEntity = ArrlCertificates.UsEntityOf(code, EntityNameOf(code)),
                    Date = q.Date,
                    Satellite = string.Equals((q.PROP_MODE ?? "").Trim(), "SAT", StringComparison.OrdinalIgnoreCase)
                                || !string.IsNullOrWhiteSpace(q.SAT_NAME),
                    Lotw = q.LotwQslRcvd == 1,
                    Paper = q.PaperQslRcvd == 1,
                    Granted = ArrlCertificates.HasDxccCredit(q.CreditGranted),
                    FromHome = fromHome,
                    Source = q,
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
        private bool _certShowAll;

        // One cell of the table: the mark, its colour, and a number beside it.
        public sealed class CertCell
        {
            public string Glyph { get; set; }
            public FontFamily Font { get; set; } = IconFont;   // the W is a letter, the others icons
            public Brush Fg { get; set; }
            public string Num { get; set; }
            public int Rank { get; set; }      // 0 confirmed, 1 worked (W), 2 not worked - the sort order
            public string Tip { get; set; }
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
            public FontWeight PaperWeight { get; set; } = FontWeights.Normal;
            public string PaperTip { get; set; }
            public CertCell[] Cells { get; set; }
            public int Gaps { get; set; }
            public string GapsText => Gaps > 0 ? Gaps.ToString() : "";
            public int Crosses { get; set; }
            public int Code { get; set; }
        }

        private void ShowCertReport(CertResult r)
        {
            if (r == null || ReferenceEquals(r, _certShown) && CertReportHead.Children.Count > 0) return;
            _certShown = r;
            var head = CertReportHead;
            head.Children.Clear();
            Brush muted = (Brush)FindResource("MutedTextBrush");
            Brush accent = (Brush)FindResource("AccentBrush");

            head.Children.Add(new TextBlock { Text = r.Name, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = accent });
            head.Children.Add(Para(r.Rule, muted, 2));

            // THE STATES MAY NOT HAVE BEEN READ YET (his idea, 2026-12-06). The LoTW check saves each
            // confirmation's state only since the WAS certificates were added; a log last checked in
            // full before that has confirmed USA QSOs with no state, and the report would show far
            // too few states without a word of why. So the day of the last full check is kept
            // ("LotwStatesRead", written by Get All LoTW Confirmations), and until there is one - and
            // while such QSOs exist - a WAS report says what to press.
            if (r.States && _certUsaNoState > 0 && LogState("LotwStatesRead").Length == 0)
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
                answer = r.Qualifies ? "You qualify: " + r.Points.ToString("N0") + " points."
                                     : "Not yet: " + r.Points.ToString("N0") + " of " + r.PointsNeeded.ToString("N0")
                                       + " points, " + (r.PointsNeeded - r.Points).ToString("N0") + " more needed.";
            else if (single)
            {
                var one = r.Parts[0];
                answer = r.Qualifies ? "You qualify: " + one.Confirmed.Count + " " + r.Units + " confirmed."
                                     : "Not yet: " + one.Confirmed.Count + " of " + one.Needed + " " + r.Units + " confirmed, "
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

            // THE BAR: green confirmed, amber waiting for a QSL, red still to work.
            if (single)
            {
                var one = r.Parts[0];
                head.Children.Add(Bar(one.Confirmed.Count, one.WorkedNotConfirmed.Count, one.Needed, r.Units,
                                      () => OpenConfirmedInWorkshop(one.ConfirmedList, r.Name + ", confirmed")));

                // The paper cards that still have to reach the ARRL (his idea, 2026-12-06). A click opens
                // them in Log Workshop - one QSO per country - so the cards can be found.
                int cards = one.CardsToSend.Count;
                if (cards > 0)
                {
                    string unitOne = r.States ? "state" : "country";
                    var send = Para(cards == 1
                                        ? "Send 1 paper card to the ARRL: 1 " + unitOne + " is confirmed by a paper card only."
                                        : "Send " + cards + " paper cards to the ARRL: " + cards + " " + r.Units + " are confirmed by a paper card only.",
                                    accent, 6);
                    send.FontWeight = FontWeights.Bold;
                    send.Cursor = Cursors.Hand;
                    send.TextDecorations = TextDecorations.Underline;
                    send.HorizontalAlignment = HorizontalAlignment.Left;
                    send.ToolTip = "Open these QSOs in Log Workshop";
                    send.MouseLeftButtonUp += (s, e) => OpenConfirmedInWorkshop(one.CardsToSend, r.Name + ", paper cards to send");
                    head.Children.Add(send);
                }
            }
            else if (r.IsPoints)
                head.Children.Add(Bar(r.Points, r.Parts.Sum(x => x.WorkedNotConfirmed.Count), r.PointsNeeded, "points",
                                      () => OpenConfirmedInWorkshop(r.Parts.SelectMany(x => x.ConfirmedList), r.Name + ", confirmed")));

            // What the marks mean, and for a many-column table the switch for complete rows.
            var legend = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            legend.Children.Add(LegendItem("Number", WordFont, CertGreen, "Confirmed QSOs"));
            legend.Children.Add(LegendItem(MarkWorked, WordFont, CertAmber, "Worked, waiting for a QSL"));
            legend.Children.Add(LegendItem(GlyphCross, IconFont, CertRed, "Not worked"));
            if (single && r.Parts[0].CardsToSend.Count > 0)
                legend.Children.Add(LegendItem("Number", WordFont, accent, "Paper card to send"));
            if (!single)
            {
                var all = new CheckBox
                {
                    Content = "Show complete " + r.Units + " too",
                    IsChecked = _certShowAll,
                    FontSize = 16,
                    VerticalAlignment = VerticalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(10, 0, 0, 0),
                };
                all.Click += (s, e) =>
                {
                    _certShowAll = all.IsChecked == true;
                    var shown = _certShown;
                    _certShown = null;
                    ShowCertReport(shown);
                };
                legend.Children.Add(all);
            }
            head.Children.Add(legend);

            // Only the QSOs that can credit the user are shown. What the certificate cannot count
            // (satellite, 60 m, other modes...) is left out without a word - his decision, 2026-12-05:
            // the report is about what counts. r.Notes still says it, for the tests.
            FillCertTable(r, single);
            ShowCertMap(r);
        }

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
            { "160", "80", "60", "40", "30", "20", "17", "15", "12", "10", "6", "2", "1.25", "70cm", "23cm", "13cm", "3cm" };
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
                        int unit = r.UnitOf(c);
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
            Word(needed.ToString("N0") + " " + unit + " needed", (Brush)FindResource("MutedTextBrush"));

            var sp = new StackPanel();
            sp.Children.Add(frame);
            sp.Children.Add(words);
            return sp;
        }

        private static FrameworkElement LegendItem(string glyph, FontFamily font, Brush fg, string text)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(new TextBlock { Text = glyph, FontFamily = font, FontWeight = FontWeights.Bold, Foreground = fg, FontSize = 16, VerticalAlignment = VerticalAlignment.Center });
            sp.Children.Add(new TextBlock { Text = " - " + text, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            return sp;
        }

        // ---- the table ----

        private void FillCertTable(CertResult r, bool single)
        {
            EnsureEntityTable();
            // Every current country, plus any other country this certificate's QSOs reached (a deleted
            // one, where the certificate counts those). For Worked All States: the 50 states.
            var codes = r.States ? new HashSet<int>(Enumerable.Range(1, ArrlCertificates.StateCount))
                                 : new HashSet<int>(_activeCodes);
            foreach (var p in r.Parts) codes.UnionWith(p.Qsos.Keys);

            var rows = new List<CertRow>();
            var toSend = single ? new HashSet<int>(r.Parts[0].CardsToSend.Select(r.UnitOf)) : new HashSet<int>();
            Brush accent = (Brush)FindResource("AccentBrush");
            foreach (int code in codes)
            {
                var cells = new CertCell[r.Parts.Count];
                int gaps = 0, qsos = 0, paper = 0;
                for (int i = 0; i < r.Parts.Count; i++)
                {
                    var p = r.Parts[i];
                    int n = p.QsosOf(code), c = p.ConfirmedQsosOf(code);
                    qsos += n;
                    paper += p.PaperQsosOf(code);
                    if (p.Confirmed.Contains(code))
                        // The green number of confirmed QSOs is itself the proof, so no tick beside
                        // it (his point, 2026-12-05) - in every table, the many-band ones too, for consistency.
                        cells[i] = new CertCell { Glyph = "", Fg = CertGreen, Rank = 0, Num = c.ToString(),
                                                  Tip = n + " QSOs, " + c + " confirmed" };
                    else if (n > 0)
                    {
                        gaps++;
                        cells[i] = new CertCell { Glyph = MarkWorked, Font = WordFont, Fg = CertAmber, Rank = 1, Num = "",
                                                  Tip = "Worked: " + n + (n == 1 ? " QSO" : " QSOs") + ", none confirmed yet" };
                    }
                    else
                    {
                        gaps++;
                        cells[i] = new CertCell { Glyph = GlyphCross, Fg = CertRed, Rank = 2, Num = "", Tip = "Not worked" };
                    }
                }
                if (!single && gaps == 0 && !_certShowAll) continue;
                string name = r.States ? ArrlCertificates.StateName(code) : EntityNameOf(code);
                bool send = toSend.Contains(code);
                rows.Add(new CertRow { Country = name, Qsos = qsos, Paper = paper, Cells = cells, Gaps = gaps, Flag = r.States ? null : FlagOrNull(name),
                                       Crosses = cells.Count(c => c.Rank == 2), Code = code,
                                       // Green like the other confirmation folders (his wish); blue where the card must be sent.
                                       PaperFg = send ? accent : CertGreen,
                                       PaperWeight = FontWeights.Bold,
                                       PaperTip = paper == 0 ? "No paper card"
                                                : (send ? "No LoTW confirmation: send one of these cards to the ARRL."
                                                        : paper + (paper == 1 ? " QSO has" : " QSOs have") + " a paper card.")
                                                  + "\nClick to open " + (paper == 1 ? "it" : "them") + " in Log Workshop." });
            }

            CertTable.ItemsSource = null;
            CertTable.Columns.Clear();
            // Every column sorts on a click, but not the flags: a flag is no order (his point, 2026-12-05).
            // A state has no flag: no flag column there.
            if (!r.States)
                CertTable.Columns.Add(new DataGridTemplateColumn { Header = "", CellTemplate = FlagTemplate(), CanUserSort = false, Width = 34 });
            CertTable.Columns.Add(new DataGridTextColumn { Header = r.States ? "State" : "Country", Binding = new System.Windows.Data.Binding("Country"), MinWidth = 150 });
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
                    Header = "Confirmed", CellTemplate = CellTemplate(0), SortMemberPath = "Cells[0].Rank", MinWidth = 100,
                };
                CertTable.Columns.Add(firstSort);
                // The QSOs with a paper card (his wish, 2026-12-06): "Confirmed" counts LoTW and paper
                // together, so this shows where the cards are - the ones to send to the ARRL.
                CertTable.Columns.Add(new DataGridTemplateColumn
                {
                    Header = "Paper QSL", CellTemplate = PaperTemplate(), SortMemberPath = "Paper",
                });
            }
            else
            {
                // How many bands (or modes) each country still lacks - fewest first, the nearest to helping.
                firstSort = new DataGridTextColumn
                {
                    Header = "Missing", Binding = new System.Windows.Data.Binding("GapsText"), SortMemberPath = "Gaps",
                    ElementStyle = RightAligned(CertRed),
                };
                CertTable.Columns.Add(firstSort);
                for (int i = 0; i < r.Parts.Count; i++)
                {
                    var p = r.Parts[i];
                    var hdr = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
                    // Ten band columns must fit beside the country names: there the "m" goes (the
                    // tooltip still says it), the columns a little narrower.
                    bool many = r.Parts.Count > 6;
                    string label = many && p.Label.EndsWith(" m") ? p.Label.Substring(0, p.Label.Length - 2) : p.Label;
                    hdr.Children.Add(new TextBlock { Text = label, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
                                                     ToolTip = p.Label });
                    hdr.Children.Add(new TextBlock
                    {
                        Text = p.Confirmed.Count.ToString(),
                        FontWeight = FontWeights.Bold,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Foreground = r.IsPoints ? (Brush)FindResource("AccentBrush") : (p.Done ? CertGreen : CertRed),
                        ToolTip = p.Confirmed.Count + " " + r.Units + " confirmed" + (r.IsPoints ? "" : " of " + p.Needed + " needed"),
                    });
                    CertTable.Columns.Add(new DataGridTemplateColumn
                    {
                        Header = hdr, CellTemplate = CellTemplate(i), SortMemberPath = "Cells[" + i + "].Rank",
                        // Wide enough for the largest confirmed number of this band.
                        Width = Math.Max(many ? 44 : 60, 18 + 10 * p.ConfirmedQsos.Values.DefaultIfEmpty(0).Max().ToString().Length),
                    });
                }
            }
            CertTable.ItemsSource = rows;
            // First order: one column - confirmed first (his choice, 2026-12-05), then worked (W), then
            // not worked; several columns - the countries missing the fewest first. Its triangle shows it.
            SortCertTable(firstSort, ListSortDirection.Ascending);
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

        // The mark of part i, centred: the number of confirmed QSOs (a link), a W or a cross.
        private DataTemplate CellTemplate(int i)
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
                OpenConfirmedInWorkshop(part.ConfirmedList.Where(q => shown.UnitOf(q) == row.Code),
                                        row.Country + ", " + _certShown.Name + ", confirmed");
                e.Handled = true;
            }));
            sp.AppendChild(num);

            return new DataTemplate { VisualTree = sp };
        }

        private static TextBlock Para(string text, Brush fg, double top)
        {
            var tb = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            if (fg != null) tb.Foreground = fg;
            return tb;
        }
    }
}
