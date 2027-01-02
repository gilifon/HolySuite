using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HolyParser;

namespace HolyLogger
{
    // ONE DUPLICATE GROUP: the same contact, logged more than once. The first member is the one that
    // stays and every other is a copy.
    public sealed class DupGroup
    {
        public List<QSO> Members = new List<QSO>();

        public QSO Keep { get { return Members[0]; } }
        public IEnumerable<QSO> Extras { get { return Members.Skip(1); } }

        // THE COMMENTS THAT ARE ACTUALLY DIFFERENT, in the order they appear. Blanks are not comments
        // and never count as a difference: a copy with nothing to say disagrees with nobody.
        public List<string> Comments = new List<string>();

        // The other details they do not agree on (RST, submode ...). Filled by DuplicateScan only: an import
        // adds nothing and deletes nothing, so there it is only about the comments.
        internal List<DuplicateJoin.Field> Differ = new List<DuplicateJoin.Field>();

        // Two or more different things written on the same contact. Nobody but the operator can say
        // which is right, so a group like this is never removed without asking - it goes to the second
        // step, where the QSOs are shown one above the other.
        public bool NeedsChoice { get { return Comments.Count > 1 || Differ.Count > 0; } }

        // The operator's own choice of the QSO that stays.
        public void KeepThis(QSO q)
        {
            if (Members.Remove(q)) Members.Insert(0, q);
        }

        // The comment to give the contact that stays. Filled by the second step from what the operator
        // ticked; for a group that needs no choice it is simply the one comment the group had, which
        // moves across when the contact that stays has none of its own.
        public string ChosenComment;

        // The operator ticked nothing for this group, so it is left exactly as it is - both contacts
        // stay in the log rather than one being removed on a guess.
        public bool Skipped;

        // A group built from members already in the order they should be shown - the import puts the
        // contact already in the log first. Fills Comments and ChosenComment the same way the scan does.
        public static DupGroup Of(IEnumerable<QSO> members)
        {
            var g = new DupGroup();
            g.Members.AddRange(members.Where(q => q != null));
            g.CollectComments();
            return g;
        }

        internal void CollectComments()
        {
            Comments.Clear();
            foreach (QSO q in Members)
            {
                string c = (q.Comment ?? string.Empty).Trim();
                if (c.Length == 0) continue;
                if (!Comments.Any(x => string.Equals(x, c, StringComparison.OrdinalIgnoreCase)))
                    Comments.Add(c);
            }

            // One comment in the whole group: nothing to choose between. If the contact that stays
            // is the one without it, it takes it over - otherwise removing a copy would throw away
            // the only note anybody wrote about that contact.
            if (Comments.Count == 1) ChosenComment = Comments[0];
        }
    }

    // JOINING COMMENTS, the one way the whole program does it: "first / second". Used when the operator
    // ticks several comments, presses Merge all, or when a contact arrives over UDP or from a monitored
    // file that the log already has but with something new written on it.
    public static class CommentMerge
    {
        public const string Separator = " / ";

        // The existing comment with the incoming one added on the end - unless it says nothing, or the
        // existing comment already holds exactly that text (on its own, or as one of its joined parts),
        // so the same contact arriving twice does not write the same note twice.
        public static string Add(string existing, string incoming)
        {
            string have = (existing ?? string.Empty).Trim();
            string add = (incoming ?? string.Empty).Trim();
            if (add.Length == 0) return have;
            if (have.Length == 0) return add;

            if (string.Equals(have, add, StringComparison.OrdinalIgnoreCase)) return have;
            foreach (string part in have.Split(new[] { Separator }, StringSplitOptions.None))
                if (string.Equals(part.Trim(), add, StringComparison.OrdinalIgnoreCase)) return have;

            return have + Separator + add;
        }

        public static string Join(IEnumerable<string> comments)
        {
            string all = string.Empty;
            if (comments != null)
                foreach (string c in comments) all = Add(all, c);
            return all;
        }
    }

    // FINDING THE GROUPS, in the one place both Tools > Remove Duplicates and the Log Fixer ask.
    // "The same contact" is DataAccess.MatchKey, QSO.SameStation and QSO.SameSubmode and nothing else, so the two windows can never come to
    // different answers about the same log.
    public static class DuplicateScan
    {
        public static List<DupGroup> Find(IEnumerable<QSO> qsos)
        {
            var groups = new List<DupGroup>();
            if (qsos == null) return groups;

            var byKey = new Dictionary<string, List<QSO>>(StringComparer.Ordinal);
            var order = new List<List<QSO>>();

            foreach (QSO q in qsos)
            {
                if (q == null) continue;
                string key = DataAccess.MatchKey(q);
                if (key == null) continue;      // too incomplete to identify: never grouped with anything

                List<QSO> same;
                if (!byKey.TryGetValue(key, out same))
                {
                    byKey[key] = same = new List<QSO>(1);
                    order.Add(same);
                }
                same.Add(q);
            }

            foreach (List<QSO> members in order.Where(l => l.Count > 1).SelectMany(l => Apart(l, QSO.OwnStation)).SelectMany(l => Apart(l, QSO.OwnSubmode)))
            {
                if (members.Count < 2) continue;
                var g = new DupGroup();
                g.Members = members;

                // The one that holds the most stays (4Z1TL, 2026-12-31). Then the earliest: every member
                // already shares the minute, so this is the seconds and then the order they were written -
                // enough to be the same answer every time it runs.
                g.Members = g.Members
                    .OrderByDescending(DuplicateJoin.Holds)
                    .ThenBy(q => (q.Time ?? string.Empty).Trim())
                    .ThenBy(q => q.id)
                    .ToList();

                g.CollectComments();
                g.Differ = DuplicateJoin.Differ(g.Members);
                groups.Add(g);
            }

            return groups;
        }

        // Made under another own callsign, or in another submode: another contact. One that does not say it belongs
        // to the others, unless they have two or more: then nobody knows which it repeats.
        private static IEnumerable<List<QSO>> Apart(List<QSO> same, Func<QSO, string> by)
        {
            var parts = same.GroupBy(by).ToList();
            return parts.Count(p => p.Key.Length > 0) < 2 ? new List<List<QSO>> { same } : parts.Select(p => p.ToList());
        }
    }

    // Review window for Tools > Remove Duplicates: shows every duplicate group found in the
    // active log (rows of the same group share a background color; adjacent groups alternate),
    // states exactly what will happen (first of each group is KEPT, the rest DELETED), and lets
    // the operator confirm or back out. No data is touched until the delete button is pressed --
    // the caller performs the actual deletion when ShowDialog returns true.
    public partial class DuplicatesWindow : Window
    {
        // One grid row.
        public class Row
        {
            public int GroupNo { get; set; }
            public string Action { get; set; }        // "KEEP" / "DELETE"
            public Brush ActionBrush { get; set; }
            public Brush RowBackground { get; set; }
            public string Date { get; set; }
            public string Time { get; set; }
            public string DXCall { get; set; }
            public int DxccCode { get; set; }          // for the deleted-country mark
            public string Country { get; set; }
            public string MyCall { get; set; }
            public string Operator { get; set; }
            public string Freq { get; set; }
            public string Band { get; set; }
            public string Mode { get; set; }
        }

        public DuplicatesWindow(List<List<QSO>> groups)
        {
            InitializeComponent();
            WindowBounds.Attach(this, "Duplicates");   // remember position + size
            DateTimeSort.Attach(DupsGrid, "Date", "Time");   // date + time sort together
            DateTimeSort.Attach(CommentsGrid, "Date", "Time");
            ValueSort.Attach(DupsGrid, "Band", "Freq");
            ValueSort.Attach(CommentsGrid, "Band");
            MaxWidth = SystemParameters.WorkArea.Width;
            DupsGrid.ColumnHeaderStyle = MainWindow.BuildLogTableHeaderStyle();

            // Strongly-contrasting alternating group backgrounds: near-black vs a bright blue, so
            // adjacent duplicate groups are unmistakable. Light schemes use white vs light-blue.
            bool dark = ThemeManager.IsDark;
            Brush bgEven = Frozen(dark ? "#0C0E12" : "#FFFFFF");   // near-black / white
            Brush bgOdd  = Frozen(dark ? "#1E64C8" : "#BBD6F7");   // bright blue / light blue
            // Bright green so KEEP stays readable on both the black and the bright-blue rows.
            var keepBrush   = Frozen("#54D66A");
            var deleteBrush = Frozen(dark ? "#FF6B6B" : "#C62828");

            int extras = 0;
            var rows = new List<Row>();
            for (int g = 0; g < groups.Count; g++)
            {
                Brush bg = (g % 2 == 0) ? bgEven : bgOdd;
                for (int i = 0; i < groups[g].Count; i++)
                {
                    QSO q = groups[g][i];
                    bool keep = i == 0;
                    if (!keep) extras++;
                    rows.Add(new Row
                    {
                        GroupNo = g + 1,
                        Action = keep ? "KEEP" : "DELETE",
                        ActionBrush = keep ? keepBrush : deleteBrush,
                        RowBackground = bg,
                        Date = FormatDate(q.Date),
                        Time = FormatTime(q.Time),
                        DXCall = q.DXCall,
                        DxccCode = q.DxccCode,
                        Country = q.Country,
                        MyCall = q.MyCall,
                        Operator = q.Operator,
                        Freq = q.Freq,
                        Band = q.Band,
                        Mode = q.Mode,
                    });
                }
            }
            DeletedCountryMark.Apply(Col_DupCall);
            DupsGrid.ItemsSource = rows;

            TB_Header.Text = $"Found {extras:N0} duplicate QSO(s) in {groups.Count:N0} group(s)";
            TB_Summary.Text = $"{rows.Count:N0} QSOs shown — {groups.Count:N0} will be kept, {extras:N0} deleted.";
            Btn_Delete.Content = $"Delete {extras:N0} Duplicate(s)";
        }

        // ── STEP TWO: the copies that disagree ──────────────────────────────────────────────────
        //
        // One row per contact in each group, one above the other, so the operator sees WHOSE comment each
        // one is before choosing. Stays and Keep are all he can change; everything else is the contact itself.
        public class CommentRow : INotifyPropertyChanged
        {
            public DupGroup Group;
            public QSO Qso;

            // The other rows of the same group, so this one can tell whether it is the last comment
            // standing.
            public List<CommentRow> Siblings;

            public int GroupNo { get; set; }
            public Brush RowBackground { get; set; }
            public string Date { get; set; }
            public string Time { get; set; }
            public string DXCall { get; set; }
            public int DxccCode => Qso?.DxccCode ?? 0;   // for the deleted-country mark
            public string Country => Qso?.Country;
            public string Band { get; set; }
            public string Mode { get; set; }
            public string Comment { get; set; }

            // The details of this QSO by name, and how each compares with the others: "yellow" says another
            // thing, "green" is missing or shorter in another one (4Z1TL, 2027-01-01), "" is the same.
            public Dictionary<string, string> Values { get; } = new Dictionary<string, string>();
            public Dictionary<string, string> Mark { get; } = new Dictionary<string, string>();

            // This is the QSO that stays. Always exactly one in a group.
            private bool stays;
            public bool Stays
            {
                get { return stays; }
                set
                {
                    if (stays == value || (!value && Siblings != null)) return;
                    if (Siblings != null)
                        foreach (CommentRow r in Siblings)
                            if (r.stays) { r.stays = false; r.Raise("Stays"); }
                    stays = value;
                    Raise("Stays");
                }
            }

            private bool keep;
            public bool Keep
            {
                get { return keep; }
                set
                {
                    if (keep == value) return;

                    // A GROUP CAN NEVER END UP WITH NO COMMENT AT ALL. Emptying the last tick would
                    // delete the only thing anybody ever wrote about this contact, and would do it
                    // silently - so the last one standing refuses to come off. The tick is put back
                    // through the dispatcher because the binding is in the middle of pushing this
                    // value down; telling it "no" while it is mid-write leaves the box drawn unticked.
                    if (!value && IsLastTicked())
                    {
                        var d = Application.Current == null ? null : Application.Current.Dispatcher;
                        if (d != null) d.BeginInvoke(new Action(() => Raise("Keep")));
                        return;
                    }

                    keep = value;
                    Raise("Keep");
                }
            }

            private bool IsLastTicked()
            {
                if (Siblings == null) return false;
                int ticked = 0;
                foreach (CommentRow r in Siblings)
                    if (r.keep && r.Comment.Length > 0) ticked++;
                return ticked <= 1;
            }

            // No comment, no box: there is nothing on this row to keep or throw away.
            public Visibility BoxVisibility { get; set; }

            public event PropertyChangedEventHandler PropertyChanged;
            private void Raise(string name)
            {
                if (PropertyChanged != null) PropertyChanged(this, new PropertyChangedEventArgs(name));
            }
        }

        private List<DupGroup> _commentGroups;
        private List<CommentRow> _commentRows;

        // The groups as the operator left them: ChosenComment filled from what he ticked, and Skipped
        // set on any group he ticked nothing in. The caller does the removing, exactly as in step one.
        public List<DupGroup> Resolved { get { return _commentGroups; } }

        // fromImport: the same question asked by an import, where nothing is removed - the file's copy
        // is simply not added again - so the words on screen say that instead.
        public DuplicatesWindow(List<DupGroup> conflicts, bool fromImport = false)
        {
            InitializeComponent();
            WindowBounds.Attach(this, "DuplicateComments");
            DateTimeSort.Attach(DupsGrid, "Date", "Time");   // date + time sort together
            DateTimeSort.Attach(CommentsGrid, "Date", "Time");
            ValueSort.Attach(DupsGrid, "Band", "Freq");
            ValueSort.Attach(CommentsGrid, "Band");
            MaxWidth = SystemParameters.WorkArea.Width;
            Title = fromImport ? "Import — which comment to keep" : "Duplicate QSOs — which one to keep";
            if (fromImport)
                TB_Explain2.Text = "The file holds contacts you already have, or holds one contact twice, "
                                 + "with a different comment. Tick the comment to keep, or tick several to "
                                 + "join them. Merge all joins every comment. Cancel leaves the comments as they are.";

            G_Stage1.Visibility = Visibility.Collapsed;
            G_Stage2.Visibility = Visibility.Visible;
            CommentsGrid.ColumnHeaderStyle = MainWindow.BuildLogTableHeaderStyle();

            _commentGroups = conflicts ?? new List<DupGroup>();
            List<DuplicateJoin.Field> shown = DuplicateJoin.Fields
                .Where(f => f.Ask && !fromImport && _commentGroups.Any(g => g.Members
                    .Select(q => DuplicateJoin.Value(f, q)).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1)).ToList();
            bool askComments = _commentGroups.Any(g => g.Comments.Count > 1);
            if (!fromImport) AddDetailColumns(shown, askComments);

            bool dark = ThemeManager.IsDark;
            Brush bgEven = Frozen(dark ? "#0C0E12" : "#FFFFFF");
            Brush bgOdd = Frozen(dark ? "#1E64C8" : "#BBD6F7");

            int extras = 0;
            _commentRows = new List<CommentRow>();
            for (int g = 0; g < _commentGroups.Count; g++)
            {
                DupGroup group = _commentGroups[g];
                Brush bg = (g % 2 == 0) ? bgEven : bgOdd;

                var inThisGroup = new List<CommentRow>();
                for (int i = 0; i < group.Members.Count; i++)
                {
                    QSO q = group.Members[i];
                    if (i > 0) extras++;

                    string comment = (q.Comment ?? string.Empty).Trim();
                    var row = new CommentRow
                    {
                        Group = group,
                        Qso = q,
                        GroupNo = g + 1,
                        RowBackground = bg,
                        Date = FormatDate(q.Date),
                        Time = FormatTime(q.Time),
                        DXCall = q.DXCall,
                        Band = q.Band,
                        Mode = q.Mode,
                        Comment = comment,
                        BoxVisibility = comment.Length > 0 ? Visibility.Visible : Visibility.Collapsed,
                        Stays = i == 0
                    };
                    foreach (DuplicateJoin.Field f in shown)
                    {
                        row.Values[f.Name] = DuplicateJoin.Value(f, q);
                        row.Mark[f.Name] = MarkOf(row.Values[f.Name], group.Members.Select(m => DuplicateJoin.Value(f, m)),
                                                  DuplicateJoin.Joined(f, group.Members));
                    }
                    row.Mark["Comment"] = MarkOf(comment, group.Members.Select(m => (m.Comment ?? string.Empty).Trim()),
                                                 group.Comments.Count > 1 ? null : comment);
                    row.Values["Confirmed"] = DuplicateJoin.Confirmed(q);
                    row.Mark["Confirmed"] = MarkOf(row.Values["Confirmed"], group.Members.Select(DuplicateJoin.Confirmed), row.Values["Confirmed"]);
                    inThisGroup.Add(row);
                }

                // THE FIRST COMMENT IS TICKED, so pressing OK without touching anything keeps the
                // oldest of them - a defensible answer rather than none at all. Set before the rows
                // know about each other, so the rule that refuses to untick the last one cannot
                // interfere with setting up the first.
                foreach (CommentRow r in inThisGroup)
                    if (r.Comment.Length > 0) { r.Keep = true; break; }

                foreach (CommentRow r in inThisGroup) r.Siblings = inThisGroup;
                _commentRows.AddRange(inThisGroup);
            }

            DeletedCountryMark.Apply(Col_CommentCall);
            CommentsGrid.ItemsSource = _commentRows;

            TB_Header2.Text = string.Format("{0:N0} duplicate{1} in {2:N0} group{3} where {4}",
                extras, extras == 1 ? "" : "s", _commentGroups.Count, _commentGroups.Count == 1 ? "" : "s",
                fromImport ? "the comments differ" : "the QSOs are not the same");
            if (!fromImport && !_commentGroups.Any(g => g.NeedsChoice))
                TB_Header2.Text = TB_Header2.Text.Substring(0, TB_Header2.Text.LastIndexOf(" where ", StringComparison.Ordinal));
            TB_Summary2.Text = askComments ? "One comment in each group must stay ticked." : "";
        }

        // joined: the fullest value of them all, null where they contradict each other.
        internal static string MarkOf(string value, IEnumerable<string> all, string joined)
        {
            if (value.Length == 0 || all.All(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase))) return "";
            if (joined == null) return "yellow";
            return string.Equals(value, joined, StringComparison.OrdinalIgnoreCase) ? "green" : "";
        }

        private static Style Marked(string name)
        {
            var style = new Style(typeof(DataGridCell));
            foreach (string mark in new[] { "yellow", "green" })
            {
                var when = new DataTrigger { Binding = new System.Windows.Data.Binding("Mark[" + name + "]"), Value = mark };
                when.Setters.Add(new Setter(BackgroundProperty, Frozen(mark == "yellow" ? "#FFF176" : "#A5E6A8")));
                when.Setters.Add(new Setter(ForegroundProperty, Brushes.Black));
                style.Triggers.Add(when);
            }
            return style;
        }

        // The Keep mark at the left, and a column for every detail that is not the same somewhere, also when
        // only one of them has it. Where they contradict each other it is yellow, so it is seen at once.
        private void AddDetailColumns(List<DuplicateJoin.Field> shown, bool askComments)
        {
            TB_Explain2.Text = "Each group is one QSO that is in the log twice. Choose in Keep which one stays. The other one is deleted.\n"
                             + "Yellow: the two say different things. Green: missing or shorter in the other QSO. The one that stays gets it."
                             + (askComments ? " Comments: tick the one to keep, or tick several to join them." : "")
                             + "\nCancel leaves all these QSOs in the log.";

            var mark = new FrameworkElementFactory(typeof(RadioButton));
            mark.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
                new System.Windows.Data.Binding("Stays") { Mode = System.Windows.Data.BindingMode.TwoWay,
                                                           UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.PropertyChanged });
            mark.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            mark.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            CommentsGrid.Columns.Insert(1, new DataGridTemplateColumn
            {
                Header = "Keep", Width = 62, MinWidth = 62, CellTemplate = new DataTemplate { VisualTree = mark }
            });

            CommentsGrid.Columns[0].MinWidth = 72;
            Col_KeepComment.MinWidth = 140;

            int at = CommentsGrid.Columns.IndexOf(Col_KeepComment);
            foreach (DuplicateJoin.Field f in shown)
            {
                CommentsGrid.Columns.Insert(at++, new DataGridTextColumn
                {
                    Header = f.Name, IsReadOnly = true, CellStyle = Marked(f.Name), MaxWidth = 260,
                    Binding = new System.Windows.Data.Binding("Values[" + f.Name + "]") { Mode = System.Windows.Data.BindingMode.OneWay }
                });
            }

            if (_commentGroups.Any(g => g.Members.Any(q => DuplicateJoin.Confirmed(q).Length > 0)))
                CommentsGrid.Columns.Insert(at, new DataGridTextColumn
                {
                    Header = "Confirmed", IsReadOnly = true, CellStyle = Marked("Confirmed"),
                    Binding = new System.Windows.Data.Binding("Values[Confirmed]") { Mode = System.Windows.Data.BindingMode.OneWay }
                });
            CommentsGrid.Columns[CommentsGrid.Columns.Count - 1].MinWidth = 220;
            CommentsGrid.Columns[CommentsGrid.Columns.Count - 1].CellStyle = Marked("Comment");

            if (askComments) return;
            Col_KeepComment.Visibility = Visibility.Collapsed;
            Btn_MergeAll.Visibility = Visibility.Collapsed;
        }

        // What the operator ticked, written back onto the groups. A group with no tick is marked
        // Skipped and the caller removes nothing from it; a group with several is given them joined,
        // in the order they appear on screen, so nothing anybody wrote is thrown away.
        private bool HarvestComments()
        {
            int willRemove = 0;
            // The rows are put by their groups once: looking through all of them for every group took seconds
            // in a log with thousands of duplicates (2027-01-01).
            ILookup<DupGroup, CommentRow> rowsOf = _commentRows.ToLookup(r => r.Group);
            foreach (DupGroup g in _commentGroups)
            {
                var ticked = rowsOf[g]
                    .Where(r => r.Keep && r.Comment.Length > 0)
                    .Select(r => r.Comment)
                    .ToList();

                CommentRow stays = rowsOf[g].FirstOrDefault(r => r.Stays);
                if (stays != null) g.KeepThis(stays.Qso);

                if (ticked.Count == 0 && g.Comments.Count == 0) { willRemove += g.Members.Count - 1; continue; }
                if (ticked.Count == 0)
                {
                    g.Skipped = true;
                    g.ChosenComment = null;
                    continue;
                }

                g.Skipped = false;
                g.ChosenComment = CommentMerge.Join(ticked);
                willRemove += g.Members.Count - 1;
            }

            if (willRemove == 0)
            {
                HolyMessageBox.Show("Nothing is ticked, so nothing would be removed.\n\n"
                    + "Tick the comment you want to keep in a group, then press the button again — "
                    + "or press Cancel to leave all of them alone.",
                    "Remove Duplicates", HolyMsgType.Info, this);
                return false;
            }

            return true;
        }

        private static Brush Frozen(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        // Once the auto-width columns have measured against their content, shrink the window to the
        // table's real width (plus borders/scrollbar/margins) so it hugs the table instead of being
        // driven wide by the wrapping description line. Capped to the screen work area.
        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Step two has a Comment column that takes whatever room is left, so hugging the columns
            // would squeeze the very thing the operator opened the window to read. What it must do
            // instead is open wide enough that the line along the foot is READABLE: the window
            // remembers its size, and a width inherited from somewhere else trimmed that line to
            // "Untouched groups ar..." - a hint that explains nothing is worse than no hint.
            if (_commentGroups != null)
            {
                TB_Summary2.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double footer = TB_Summary2.DesiredSize.Width
                                + Btn_MergeAll.Width + Btn_Delete2.Width + Btn_Cancel2.Width
                                + 20          // gaps between the three buttons
                                + 28          // the grid's left and right margins
                                + 24;         // window frame, and air after the text

                // AND THE COMMENT ITSELF, which is the entire point of this screen. It is the column
                // that takes whatever is left over, so a window opened at someone else's remembered
                // width squeezed it to about forty pixels and stood the comment on end, one letter to
                // a line. The eight columns before it are measured and a readable width demanded for
                // the ninth, rather than a total guessed at.
                double before = 0;
                for (int i = 0; i < CommentsGrid.Columns.Count - 1; i++)
                    if (CommentsGrid.Columns[i].Visibility == Visibility.Visible)
                    {
                        // What the column wants, not what it got: in a narrow window it was squeezed.
                        double wants = CommentsGrid.Columns[i].Width.DesiredValue;
                        before += Math.Max(CommentsGrid.Columns[i].ActualWidth, double.IsNaN(wants) ? 0 : wants);
                    }

                double table = before
                               + 420         // room for a comment worth reading
                               + 22          // the vertical scrollbar
                               + 2           // the grid's own border
                               + 28          // the grid's left and right margins
                               + 8;          // window frame

                double need = Math.Min(Math.Max(footer, table), SystemParameters.WorkArea.Width);
                if (Width < need) Width = need;
                if (WindowFit.DesignMinWidth(this) < need) MinWidth = need;
                return;
            }

            double columns = 0;
            foreach (var c in DupsGrid.Columns) columns += c.ActualWidth;
            if (columns <= 0) return;

            // grid border (2) + vertical scrollbar (~20) + window margins (28) + frame (~4).
            double target = columns + 54;
            double max = SystemParameters.WorkArea.Width;
            Width = System.Math.Max(WindowFit.DesignMinWidth(this), System.Math.Min(target, max));
        }

        // yyyyMMdd -> dd-MM-yyyy; unexpected values shown as-is.
        private static string FormatDate(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length == 8 &&
                DateTime.TryParseExact(raw, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d))
                return d.ToString("dd-MM-yyyy", CultureInfo.InvariantCulture);
            return raw;
        }

        // HHmmss -> HH:mm (time is matched to the minute, so seconds aren't shown).
        private static string FormatTime(string raw)
        {
            if (!string.IsNullOrWhiteSpace(raw) && raw.Length >= 4 &&
                DateTime.TryParseExact(raw.Substring(0, Math.Min(6, raw.Length)).PadRight(6, '0'),
                    "HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t))
                return t.ToString("HH:mm", CultureInfo.InvariantCulture);
            return raw;
        }

        private void Btn_Delete_Click(object sender, RoutedEventArgs e)
        {
            // The grid may still be holding an edit that has not been pushed back to the row.
            try { CommentsGrid.CommitEdit(DataGridEditingUnit.Row, true); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            if (_commentGroups != null && !HarvestComments()) return;
            DialogResult = true;
        }

        // MERGE ALL: every comment in every group is kept, joined into one. The same as ticking every
        // box and pressing OK.
        private void Btn_MergeAll_Click(object sender, RoutedEventArgs e)
        {
            if (_commentRows == null) return;
            try { CommentsGrid.CommitEdit(DataGridEditingUnit.Row, true); }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            foreach (CommentRow r in _commentRows)
                if (r.Comment.Length > 0) r.Keep = true;

            if (!HarvestComments()) return;
            DialogResult = true;
        }

        private void Btn_Cancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
        }
    }
}
