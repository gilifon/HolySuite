using DXCCManager;
using HolyParser;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace HolyLogger
{
    // THE ACHIEVEMENTS SUMMARY FOLDER (his request, 2026-12-08): a very short look at what this log has
    // achieved. Nothing here is new - every number is the one another folder already shows:
    //   Worked       - the Worked folder's QSOs, active countries, CQ and ITU zones.
    //   Confirmed    - each service folder's "Confirmed Active Countries" (ARRL: granted).
    //   Certificates - the Potential Certificates results: the ones earned, and the three nearest.
    // To look deeper the operator opens those folders; this page only sums them up.
    public partial class StatisticsWindow
    {
        private bool _summaryPage;

        // The spinner over the summary page, made the first time it is needed.
        private BusySpinner _summaryBusy;
        private BusySpinner SummaryBusy
        {
            get
            {
                if (_summaryBusy == null)
                {
                    _summaryBusy = new BusySpinner { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    Panel.SetZIndex(_summaryBusy, 5);
                    SummaryPanel.Children.Add(_summaryBusy);
                }
                return _summaryBusy;
            }
        }

        // Runs after RefreshForSource has counted the log as on the Worked folder (_source is Worked
        // while this folder is open), so the worked figures below are that folder's own.
        private void RefreshSummary()
        {
            if (SummaryContent == null) return;
            SummaryContent.Children.Clear();
            Grid.SetIsSharedSizeScope(SummaryContent, true);   // the certificate tables line up (CertRows)
            try
            {
                AddWorkedSummary();
                AddConfirmedSummary();
                AddCertificateSummary();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            // One row per card; the last card (the certificates) takes all the height that is left, so
            // the page itself never scrolls.
            SummaryContent.RowDefinitions.Clear();
            for (int i = 0; i < SummaryContent.Children.Count; i++)
            {
                bool last = i == SummaryContent.Children.Count - 1;
                SummaryContent.RowDefinitions.Add(new RowDefinition { Height = last ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
                // The last card reaches down to the folder's bottom edge (his wish, 2026-12-09).
                if (last && SummaryContent.Children[i] is FrameworkElement card) card.Margin = new Thickness(0);
                Grid.SetRow(SummaryContent.Children[i], i);
            }
        }

        // ---- Worked ----

        private void AddWorkedSummary()
        {
            SourceStats st = StatsForCurrentSource();   // the Worked folder's own counts
            // The four tiles, and to their right the headline (his wish, 2026-12-08: one row, so the
            // page has more height for the rest). The headline is added by AddCertificateSummary,
            // which counts the certificates it speaks of.
            var tiles = new StackPanel { Orientation = Orientation.Horizontal };
            var row = tiles;
            row.Children.Add(SummaryTile("QSOs", st.QsoCount.ToString("N0"), "#2563EB", "#3B82F6"));
            row.Children.Add(SummaryTile("Active Entities", WorkedActiveCount() + " / " + ActiveEntityCount(), "#059669", "#10B981"));
            row.Children.Add(SummaryTile("CQ Zones", st.CqZones.Count + " / 40", "#7C3AED", "#8B5CF6"));
            row.Children.Add(SummaryTile("ITU Zones", st.ItuZones.Count + " / 90", "#EA580C", "#F97316"));
            _summaryWorkedRow = new DockPanel();
            DockPanel.SetDock(tiles, Dock.Left);
            _summaryWorkedRow.Children.Add(tiles);
            // THE LOG'S NAME (his request, 2026-12-09): in the middle of the Worked card's title line, written
            // as at the window's top left ("Log file:" in grey, the name in blue; "Filtered list:" there).
            var logLine = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            logLine.Children.Add(new TextBlock { Text = TB_LogLabel.Text, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 7, 0),
                                                 VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("MutedTextBrush") });
            logLine.Children.Add(new TextBlock { Text = TB_LogName.Text, FontSize = 16, FontWeight = FontWeights.Bold, MaxWidth = 420,
                                                 TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = TB_LogName.ToolTip ?? TB_LogName.Text,
                                                 VerticalAlignment = VerticalAlignment.Center, Foreground = (Brush)FindResource("AccentBrush") });
            SummaryContent.Children.Add(SummarySection("Worked", _summaryWorkedRow, "#2563EB", logLine));
        }

        private DockPanel _summaryWorkedRow;   // the tiles' row; the headline goes at its right

        // MORE LIFE (his wish, 2026-12-08: "the livelier it looks, the happier they will be"): each
        // number on its own colour, white on a soft gradient. The colours are fixed, not the theme's,
        // so the white text reads the same in every scheme.
        private FrameworkElement SummaryTile(string label, string value, string from, string to)
        {
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = label, FontSize = 16, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = Brushes.White, Opacity = 0.9,
            });
            panel.Children.Add(new TextBlock
            {
                Text = value, FontSize = 26, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
                Foreground = Brushes.White,
            });
            return new Border
            {
                Child = panel, Width = SummaryTileWidth, Padding = new Thickness(8, 3, 8, 5), Margin = new Thickness(0, 0, SummaryTileGap, 4),
                CornerRadius = new CornerRadius(10), Background = SummaryGradient(from, to, 45),
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 2, Opacity = 0.25 },
            };
        }

        // The four tiles have one width (his wish, 2026-12-08: a little narrower).
        private const double SummaryTileWidth = 150, SummaryTileGap = 12;

        private static Brush SummaryGradient(string from, string to, double angle)
        {
            var b = new LinearGradientBrush((Color)ColorConverter.ConvertFromString(from), (Color)ColorConverter.ConvertFromString(to), angle);
            b.Freeze();
            return b;
        }

        // The confirmed bars in a stronger version of each folder's colour (the folder tints are too
        // pale to read as a bar).
        private static Brush SummaryServiceColor(ConfSource s)
        {
            switch (s)
            {
                case ConfSource.Lotw: return HexBrushStatic("#EAB308");
                case ConfSource.Qrz: return HexBrushStatic("#3B82F6");
                case ConfSource.Eqsl: return HexBrushStatic("#A855F7");
                case ConfSource.Clublog: return HexBrushStatic("#B7791F");
                case ConfSource.Paper: return HexBrushStatic("#94A3B8");
                default: return HexBrushStatic("#F97316");   // ARRL Granted
            }
        }

        // ---- Confirmed, per service ----

        // The folders whose confirmed countries are listed, in the strip's own default order.
        private static readonly ConfSource[] SummaryServices =
            { ConfSource.Lotw, ConfSource.Qrz, ConfSource.Eqsl, ConfSource.Clublog, ConfSource.Paper, ConfSource.Award };

        private void AddConfirmedSummary()
        {
            EnsureEntityTable();
            int total = ActiveEntityCount();

            // One pass over the log for all six services. A service's number is counted exactly as its
            // own folder counts it (LoadConfirmedCache and the Missing list): the entity numbers of the
            // QSOs that service confirmed, plus - for the ARRL - the granted countries whose QSO is not
            // in this log, kept to the entities that exist today.
            var codes = SummaryServices.ToDictionary(s => s, s => new HashSet<int>());
            if (_allQsos != null)
                foreach (QSO q in _allQsos)
                {
                    if (q == null) continue;
                    int code = -1;   // worked out only when some service confirms this QSO
                    foreach (ConfSource s in SummaryServices)
                    {
                        if (!IsAchievedFor(s, q)) continue;
                        if (code < 0) code = EntityCodeOf(q);
                        if (code != 0) codes[s].Add(code);
                    }
                }
            var granted = ReadArrlGranted();
            if (granted?.Codes != null)
                foreach (int code in granted.Codes)
                    if (code > 0) codes[ConfSource.Award].Add(code);

            // TWO COLUMNS (his idea, 2026-12-08): Paper QSL and ARRL Granted on the right, so the page
            // is shorter and needs no scroll bar on an ordinary screen.
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SummaryServiceName" });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var right = new Grid();
            right.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "SummaryServiceName" });
            right.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            right.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            AddToGrid(columns, 0, 0, grid);
            AddToGrid(columns, 0, 2, right);
            int r = 0;
            foreach (ConfSource s in SummaryServices)
            {
                int have = codes[s].Count(c => _activeCodes.Contains(c));
                if (s == ConfSource.Paper) { grid = right; r = 0; }
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                AddToGrid(grid, r, 0, new TextBlock
                {
                    Text = s == ConfSource.Award ? "ARRL Granted" : SourceTitleShort(s), FontSize = 16,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 14, 3),
                    Foreground = (Brush)FindResource("TextBrush"),
                });
                AddToGrid(grid, r, 1, SummaryBar(total > 0 ? (double)have / total : 0, SummaryServiceColor(s), 200));
                AddToGrid(grid, r, 2, new TextBlock
                {
                    Text = have + " / " + total, FontSize = 16, FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 3, 0, 3),
                    Foreground = have > 0 ? CertGreen : (Brush)FindResource("MutedTextBrush"),
                });
                r++;
            }
            SummaryContent.Children.Add(SummarySection("Confirmed Active Entities", columns, "#059669"));
        }

        private static string SourceTitleShort(ConfSource s)
        {
            switch (s)
            {
                case ConfSource.Lotw: return "LoTW";
                case ConfSource.Qrz: return "QRZ";
                case ConfSource.Eqsl: return "eQSL";
                case ConfSource.Clublog: return "Club Log";
                case ConfSource.Paper: return "Paper QSL";
                default: return s.ToString();
            }
        }

        private static void AddToGrid(Grid grid, int row, int col, UIElement e)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, col);
            grid.Children.Add(e);
        }

        // A rounded bar on a grey track: the filled part in the given colour.
        private FrameworkElement SummaryBar(double fraction, Brush fill, double width = 260)
        {
            const double height = 18;
            fraction = Math.Max(0, Math.Min(1, fraction));
            double filled = width * fraction;
            return new Border
            {
                Width = width, Height = height, VerticalAlignment = VerticalAlignment.Center,
                CornerRadius = new CornerRadius(height / 2), Background = HexBrushStatic("#E2E8F0"),
                Child = new Border
                {
                    // A sliver narrower than the rounding would draw as a blob: keep it at least round.
                    Width = fraction > 0 ? Math.Max(height, filled) : 0,
                    CornerRadius = new CornerRadius(height / 2), Background = fill, HorizontalAlignment = HorizontalAlignment.Left,
                },
            };
        }

        // ---- Certificates ----

        private void AddCertificateSummary()
        {
            EnsureCertResults();
            var results = _certResults ?? new List<CertResult>();
            // NO SCROLL BAR FOR THE PAGE (his rule, 2026-12-08): this card takes the height that is left,
            // and the two lists in it that can grow - the certificates to apply to, and the columns
            // under them - scroll on their own.
            var body = new Grid();
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var panel = new StackPanel();   // the badges

            // EARNED: by provider, in the Potential Certificates folder's order.
            var earned = results.Where(c => c.Qualifies).ToList();
            AddToGrid(body, 0, 0, SummaryHeading("You can apply to: " + earned.Count + (earned.Count == 1 ? " certificate" : " certificates"), "#B45309"));   // his words, 2026-12-08
            // About five lines of badges, then the badges scroll.
            if (earned.Count == 0)
                panel.Children.Add(SummaryMuted("None yet."));
            foreach (var group in earned.GroupBy(c => c.Provider))
            {
                // The provider in its own column, so a second line of certificates starts under the
                // first one and not under the provider's name.
                var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var who = new TextBlock
                {
                    Text = ProviderTitle(group.Key) + ":", FontSize = 16, FontWeight = FontWeights.SemiBold,
                    Width = 60, Margin = new Thickness(0, 3, 6, 0), Foreground = (Brush)FindResource("TextBrush"),
                };
                DockPanel.SetDock(who, Dock.Left);
                line.Children.Add(who);
                var wrap = new WrapPanel();
                line.Children.Add(wrap);
                foreach (var c in group)
                    // A light blue badge for each one (his colour, 2026-12-08).
                    wrap.Children.Add(new Border
                    {
                        Child = new TextBlock { Text = "★ " + c.Name, FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = HexBrushStatic("#075985") },
                        Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 3, 6, 3),
                        BorderThickness = new Thickness(1), BorderBrush = HexBrushStatic("#38BDF8"), CornerRadius = new CornerRadius(12),
                        Background = SummaryGradient("#F0F9FF", "#BAE6FD", 90),
                    });
                panel.Children.Add(line);
            }

            // VERY CLOSE: up to three not yet earned with the most of their goal done - and at least 70%
            // of it (his rule, 2026-12-08: below that it is not "very close", so it is not shown). A
            // certificate whose time window is over (some QRZ awards count one year's QSOs) cannot be
            // earned any more.
            string today = DateTime.UtcNow.ToString("yyyyMMdd");
            // ALL of them, now that the list scrolls on its own (it used to stop at three) - except the
            // popular ones, which have their own list beside it: one certificate is shown once (his
            // rule, 2026-12-09).
            var popularIds = new HashSet<string>(PopularCertIds.SelectMany(g => g.Value));
            var nearest = results
                .Select((c, i) => new { c, i, p = CertProgress(c) })
                .Where(x => !x.c.Qualifies && x.p >= VeryClose && !popularIds.Contains(x.c.Id)
                            // Not one counted in parts (Trident, 5-Band, Triple Play...): "2/5 parts" is
                            // not "very close" however full each part is (his rule, 2026-12-09).
                            && (x.c.IsPoints || x.c.Parts.Count <= 1)
                            && (string.IsNullOrEmpty(x.c.WindowEnd) || string.CompareOrdinal(today, x.c.WindowEnd) < 0))
                .OrderByDescending(x => x.p).ThenBy(x => x.i)
                .ToList();
            // NEAREST AND POPULAR SIDE BY SIDE (his idea, 2026-12-08): two columns take less height.
            // Popular on the left, "very close" on the right; with nothing at 70% the right column
            // stays empty, heading and all (his wish, 2026-12-08).
            var near = new StackPanel();
            if (nearest.Count > 0)
            {
                near.Children.Add(SummaryHeading("You are very close to achieving these certificates", "#EA580C"));   // his words, 2026-12-08
                near.Children.Add(CertRows(nearest.Select(x => x.c), true, "SummaryNearName", HexBrushStatic("#F97316"), true));
            }

            // THE POPULAR ONES (his request, 2026-12-08): each provider's five most popular certificates,
            // with how far this log is. One you can already apply to is not shown again; one that is
            // also "very close" stays here too, so the popular list is always whole (his wish).
            var shown = new HashSet<string>(earned.Select(c => c.Id));
            var popular = new StackPanel();
            foreach (var group in PopularCertIds)
            {
                var rows = group.Value.Select(id => results.FirstOrDefault(c => c.Id == id))
                                      .Where(c => c != null && !shown.Contains(c.Id)).ToList();
                if (rows.Count == 0) continue;
                popular.Children.Add(SummaryHeading("Popular " + group.Key + " certificates", "#2563EB"));
                popular.Children.Add(CertRows(rows, false, "SummaryPopularName", CertGreen, false));
            }
            if (popular.Children.Count == 0)
            {
                popular.Children.Add(SummaryHeading("Popular certificates", "#2563EB"));
                popular.Children.Add(SummaryMuted("All of them are listed above."));
            }

            // The "very close" column only as wide as it needs, at the right edge (his wish); the
            // popular one takes the rest.
            var columns = new Grid { Margin = new Thickness(0, 22, 0, 0) };   // a clear gap under the badges (his wish, 2026-12-09)
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(24) });
            columns.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // The popular list is a fixed set, so it does not scroll (his rule, 2026-12-08); only the
            // "very close" list, which can be long, does.
            AddToGrid(columns, 0, 0, popular);
            AddToGrid(columns, 0, 2, SummaryScroll(near));
            var badges = new ScrollViewer
            {
                Content = panel, MaxHeight = 165, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            };
            // Up to about five lines of badges - but never more than half the card, so on a short
            // window the lists under them still show.
            body.SizeChanged += (s, e) => badges.MaxHeight = Math.Max(36, Math.Min(165, (e.NewSize.Height - 30) / 2));
            AddToGrid(body, 1, 0, badges);
            AddToGrid(body, 2, 0, columns);
            SummaryContent.Children.Add(SummarySection("Certificates you can get", body, "#D97706"));   // his words, 2026-12-08

            // THE HEADLINE, at the very top: the one sentence most operators open this folder for.
            // THE HEADLINE, beside the tiles: the one sentence most operators open this folder for.
            _summaryWorkedRow?.Children.Add(SummaryHero(earned.Count, nearest.Count));
        }

        private static ScrollViewer SummaryScroll(UIElement content) => new ScrollViewer
        {
            Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        };

        private FrameworkElement SummaryHero(int canApply, int veryClose)
        {
            var row = new DockPanel();
            // A gold medal: a circle with a star.
            var medal = new Grid { Width = 46, Height = 46, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
            medal.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Fill = SummaryGradient("#FDE68A", "#F59E0B", 90), Stroke = Brushes.White, StrokeThickness = 3,
            });
            medal.Children.Add(new TextBlock
            {
                Text = "★", FontSize = 26, Foreground = Brushes.White, FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4),
            });

            // Two lines like the tiles beside it: the words small on top, the number big under them.
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock
            {
                Text = canApply > 0 ? "You can apply to" : "Your first certificate",
                FontSize = 16, Foreground = Brushes.White, Opacity = 0.9,
            });
            words.Children.Add(new TextBlock
            {
                Text = canApply > 0 ? canApply + (canApply == 1 ? " certificate!" : " certificates!") : "is waiting for you!",
                FontSize = 24, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            if (veryClose > 0)
                row.ToolTip = "And you are very close to " + veryClose + " more.";

            DockPanel.SetDock(medal, Dock.Left);
            row.Children.Add(medal);
            row.Children.Add(words);
            return new Border
            {
                // Beside the ITU Zones tile, as tall as the tiles, to the card's right edge.
                Child = row, Padding = new Thickness(12, 3, 12, 5), Margin = new Thickness(0, 0, 0, 4),
                CornerRadius = new CornerRadius(12), Background = SummaryGradient("#0F766E", "#1D4ED8", 0),
                Effect = new DropShadowEffect { BlurRadius = 8, ShadowDepth = 2, Opacity = 0.3 },
            };
        }

        private const double VeryClose = 0.70;

        // EACH PROVIDER'S FIVE MOST POPULAR (his choice, 2026-12-08, after a search):
        //   QRZ  - the five QRZ has issued most of, from the counts on qrz.com/awards (8 Dec 2026):
        //          World Radio Friendship 111,174, Grid Squared 95,053, World Continents 90,277,
        //          30 Years of QRZ 80,985, Master of Radio Communications: Europe 62,891.
        //   ARRL - publishes no counts; DXCC and WAS are the ones named most popular (arrl.org/awards,
        //          Wikipedia "Amateur radio operating award"), then DXCC Phone, CW and Digital;
        //          5-Band DXCC added at his request (2026-12-09).
        //   eQSL - publishes no counts: eDX100, eWAS, eWAC, eZ40 and eDX.
        private static readonly KeyValuePair<string, string[]>[] PopularCertIds =
        {
            new KeyValuePair<string, string[]>("ARRL", new[] { "DXCC-MIXED", "WAS-MIXED", "DXCC-PHONE", "DXCC-CW", "DXCC-DIGITAL", "DXCC-5B" }),
            new KeyValuePair<string, string[]>("eQSL", new[] { "EQSL-EDX100", "EQSL-EWAS", "EQSL-EWAC", "EQSL-EZ40", "EQSL-EDX" }),
            new KeyValuePair<string, string[]>("QRZ", new[] { "QRZ-WRFA", "QRZ-GSA", "QRZ-WCA", "QRZ-QRZ30", "QRZ-MRCEU" }),
        };

        // Name, bar and "38/40" for each certificate, sized for half the page. The tables in one column
        // share their name width (SharedSizeGroup), so all their bars start at the same place.
        private FrameworkElement CertRows(IEnumerable<CertResult> certs, bool withProvider, string sizeGroup, Brush barFill, bool toGo)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = sizeGroup });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            int r = 0;
            foreach (var c in certs)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                AddToGrid(grid, r, 0, new TextBlock
                {
                    Text = (withProvider ? ProviderTitle(c.Provider) + " " : "") + c.Name, FontSize = 16, MaxWidth = 200,
                    TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = c.Name + " - " + c.Rule,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 10, 1),
                    Foreground = (Brush)FindResource("TextBrush"),
                });
                AddToGrid(grid, r, 1, SummaryBar(CertProgress(c), barFill, 110));
                var status = new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 1, 0, 1),
                    FontSize = 16, Foreground = (Brush)FindResource("TextBrush"),
                };
                status.Inlines.Add(new System.Windows.Documents.Run(c.ShortStatus + (c.Parts.Count == 1 || c.IsPoints ? "" : " parts")) { FontWeight = FontWeights.Bold });
                // "2 to go!" - how many more it takes, where that is one number.
                int left = c.IsPoints ? c.PointsNeeded - c.Points : c.Parts.Count == 1 ? c.Parts[0].Needed - c.Parts[0].Confirmed.Count : 0;
                if (toGo && left > 0)
                    status.Inlines.Add(new System.Windows.Documents.Run("  " + left + " to go!") { Foreground = HexBrushStatic("#EA580C"), FontWeight = FontWeights.SemiBold });
                AddToGrid(grid, r, 2, status);
                r++;
            }
            return grid;
        }

        // How much of a certificate's goal is done, 0..1: its points, or its units over all its parts
        // (each part counted only up to what it needs, so a full band does not make up for an empty one).
        internal static double CertProgress(CertResult c)
        {
            if (c == null) return 0;
            if (c.IsPoints) return c.PointsNeeded > 0 ? Math.Min(1.0, (double)c.Points / c.PointsNeeded) : 0;
            int need = c.Parts.Sum(p => Math.Max(0, p.Needed));
            if (need <= 0) return 0;
            int have = c.Parts.Sum(p => Math.Min(p.Confirmed.Count, Math.Max(0, p.Needed)));
            return (double)have / need;
        }

        private static string ProviderTitle(string provider)
            => provider == EqslCertificates.Provider ? "eQSL" : provider == QrzCertificates.Provider ? "QRZ" : provider == WazCertificates.Provider ? "CQ" : "ARRL";

        // ---- building blocks ----

        // A card: rounded, a soft shadow, and its title beside a short bar in the section's own colour.
        // centre: shown in the middle of the title line (the Worked card's log name).
        private FrameworkElement SummarySection(string title, UIElement body, string color, UIElement centre = null)
        {
            var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
            titleRow.Children.Add(new Border { Width = 6, Height = 24, CornerRadius = new CornerRadius(3), Background = HexBrushStatic(color), Margin = new Thickness(0, 0, 8, 0) });
            titleRow.Children.Add(new TextBlock
            {
                Text = title, FontSize = 20, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center,
                Foreground = HexBrushStatic(color),
            });
            var head = new Grid { Margin = new Thickness(0, 0, 0, 8) };   // one cell: the title left, the centre piece over the middle
            head.Children.Add(titleRow);
            if (centre != null) head.Children.Add(centre);
            var panel = new DockPanel();   // the body takes the rest of the card's height
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            panel.Children.Add(body);
            return new Border
            {
                Child = panel, Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 0, 0, 12),
                CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1),
                BorderBrush = (Brush)FindResource("ThemeBorderBrush"), Background = (Brush)FindResource("PanelBg"),
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1, Opacity = 0.15 },
            };
        }

        private TextBlock SummaryHeading(string text, string color = null) => new TextBlock
        {
            Text = text, FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 1), TextWrapping = TextWrapping.Wrap,
            Foreground = color != null ? HexBrushStatic(color) : (Brush)FindResource("TextBrush"),
        };

        private TextBlock SummaryMuted(string text) => new TextBlock
        {
            Text = text, FontSize = 16, Margin = new Thickness(0, 0, 0, 4),
            Foreground = (Brush)FindResource("MutedTextBrush"),
        };
    }
}
