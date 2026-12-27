using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace HolyLogger
{
    // WHICH COLUMNS THE LOG TABLE SHOWS (his request, 2026-12-27): he ticks what he wants to see. Nothing
    // else hangs on it - a hidden field is still stored, searched, edited and exported.
    //
    // Two kinds of columns: the ones the table always had (in MainWindow.xaml, shown unless he hides them),
    // and fields that are stored with every QSO but had no column (Extra below, hidden until he asks).
    //
    // Date, Time and Callsign cannot be hidden (his word: a log line with no date is no log line), and the
    // six confirmation columns are ONE choice, never divided.
    //
    // ONE LIST FOR BOTH TABLES (his word, 2026-12-27): the main window's and the Log Workshop's. All() is the only
    // place a column is written, so the two can never offer different ones. Main and Workshop differ only in what
    // each shows before he chooses, and each keeps its own choice. The names are the Edit QSO window's. A name changed
    // goes into Renamed: the saved choice, order and widths are filed under the names.
    internal sealed class LogTableColumns
    {
        public const string Confirmations = "Received Confirmation";

        private static readonly Dictionary<string, string> Renamed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Grid", "DX Locator" }, { "Satellite", "Sat Name" }, { "My WWFF", "My Fauna" },   // the main window's
            { "My Grid", "My Locator" }, { "My Square", "Sent Exchange" },                      // the Log Workshop's
        };

        /// <summary>The name a column has today, for one that was saved under its old name.</summary>
        public static string NameNow(string saved) => saved != null && Renamed.TryGetValue(saved, out string now) ? now : saved;

        internal sealed class Choice
        {
            public string Key;        // the column's Header - what the layout remembers it by too
            public string Label;      // what the tick says, when it is not the header itself
            public string Path;       // the QSO property, for a table that has no such column of its own: AddTo makes it
            public string Tip;
            public bool Extra;        // hidden until he asks for it
            public bool Locked;       // always shown
            public IValueConverter Converter;
            public string Text => Label ?? Key;
        }

        internal sealed class Group
        {
            public string Name;
            public int Column;        // where the frame stands in the Choose Columns window
            public Choice[] Choices;
        }

        private static Choice Std(string key, string label = null, string tip = null, bool locked = false) =>
            new Choice { Key = key, Label = label, Tip = tip, Locked = locked };

        private static Choice Ext(string key, string path, string tip = null, IValueConverter converter = null, string label = null) =>
            new Choice { Key = key, Label = label, Path = path, Tip = tip, Converter = converter };

        // The same words as in the Workshop's own column.
        private static readonly IValueConverter Upload = new FuncConverter(v => SearchWindow.UploadText((int)v));

        // The order here is the order of the ticks, and the order the extra columns join the table in.
        private static Group[] All() => new[]
        {
            new Group { Name = "QSO", Column = 0, Choices = new[]
            {
                Std("Date", tip: "Always shown", locked: true),
                Std("Time", tip: "Always shown", locked: true),
                Std("Callsign", tip: "Always shown", locked: true),
                Std("Frequency"), Std("Band"), Std("Mode"),
                Ext("Submode", "SUBMode", "For example USB, LSB or FT4"),
                Std("RST-R", "RST received"), Std("RST-S", "RST sent"),
                Std("Exchange", "Exchange received"),
                Ext("Sent Exchange", "STX", "The exchange you sent", label: "Exchange sent"),
                Std("Comment"), Std("Notes"),
                Ext("Soapbox", "SOAPBOX"),
                Ext("End Time", "TimeOff", "When the QSO ended", new QsoTimeDisplayConverter()),
            } },
            new Group { Name = "The other station", Column = 1, Choices = new[]
            {
                Std("Name"), Std("Country"), Std("Country Code", tip: "The ARRL number of the country"), Std("QTH"),
                Ext("State", "State"),
                Ext("County", "Cnty"),
                Ext("DX Locator", "DXLocator", "The other station's grid locator"),
                Ext("Continent", "Continent"),
                Ext("CQ Zone", "CQZone"),
                Ext("ITU Zone", "ITUZone"),
                Ext("Km", "Distance", "The distance between the two stations"),
            } },
            new Group { Name = "Activities", Column = 2, Choices = new[]
            {
                Ext("IOTA", "Iota", "Islands"),
                Ext("SOTA", "SotaRef", "Summits"),
                Ext("POTA", "PotaRef", "Parks"),
                Ext("WWFF", "WwffRef", "Nature parks"),
                Ext("Activity", "ActivitySummary", "All the activities in one column"),
            } },
            new Group { Name = "My station", Column = 2, Choices = new[]
            {
                Ext("My Callsign", "MyCall"),
                Ext("Operator", "Operator"),
                Ext("My Locator", "MyLocator", "Your grid locator"),
                Ext("My Fauna", "MyWwffRef", "The WWFF nature park you were in"),
                Ext("My POTA", "MyPotaRef", "The park you were in"),
            } },
            new Group { Name = "Confirmations", Column = 3, Choices = new[]
            {
                Std(Confirmations, tip: "LoTW, QRZ, eQSL, Club, Paper and Grant, together"),
                Std("Paper Sent", tip: "You sent a paper card"),
                Ext("QSL Via", "QslVia", "Where to send the paper card"),
            } },
            new Group { Name = "Uploads and Log Fixer", Column = 3, Choices = new[]
            {
                Ext("LoTW Upload", "LotwStatus", "Uploaded, waiting or not sent", Upload),
                Ext("QRZ Upload", "QrzStatus", "Uploaded, waiting or not sent", Upload),
                Ext("eQSL Upload", "EqslStatus", "Uploaded, waiting or not sent", Upload),
                Ext("Club Log Upload", "ClublogStatus", "Uploaded, waiting or not sent", Upload),
                Ext("Fixed", "ReviewState", "What the Log Fixer did with this QSO", new FuncConverter(v => SearchWindow.ReviewText((int)v))),
            } },
            new Group { Name = "Contest and satellite", Column = 3, Choices = new[]
            {
                Ext("Contest", "ContestId"),
                Ext("Sat Name", "SAT_NAME"),
                Ext("Prop Mode", "PROP_MODE", "Propagation: SAT is a satellite QSO"),
            } },
        };

        // What a table shows before he chooses: these in both, and what each table always had besides.
        private static readonly string[] Normal =
        {
            "Date", "Time", "Callsign", "Frequency", "Band", "Mode", "RST-R", "RST-S", "Exchange", "Comment", "Notes",
            "Name", "Country", "Country Code", "QTH", Confirmations, "Paper Sent"
        };

        public static readonly LogTableColumns Main = new LogTableColumns("Km");
        public static readonly LogTableColumns Workshop = new LogTableColumns("County", "Activity", "My Fauna", "QSL Via", "Contest");

        public readonly Group[] Groups;
        private readonly Dictionary<string, Choice> ByKey;

        private LogTableColumns(params string[] alsoNormal)
        {
            Groups = All();
            foreach (var c in Groups.SelectMany(g => g.Choices)) c.Extra = !Normal.Contains(c.Key) && !alsoNormal.Contains(c.Key);
            ByKey = Groups.SelectMany(g => g.Choices).ToDictionary(c => c.Key, StringComparer.Ordinal);
        }

        // Adds the columns the table does not have yet, after its last one and hidden. Built here and not in the
        // XAML: they are all alike, a line of text from one property.
        public void AddTo(DataGrid grid)
        {
            var there = new HashSet<string>(grid.Columns.Select(GridColumnLayout.BaseHeader).Where(h => h != null), StringComparer.Ordinal);
            foreach (var c in Groups.SelectMany(g => g.Choices).Where(c => c.Path != null && !there.Contains(c.Key)))
            {
                var text = new FrameworkElementFactory(typeof(TextBlock));
                text.SetBinding(TextBlock.TextProperty, new Binding(c.Path) { Mode = BindingMode.OneWay, Converter = c.Converter });
                text.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
                text.SetValue(TextBlock.PaddingProperty, new Thickness(5, 0, 5, 0));
                grid.Columns.Add(new DataGridTemplateColumn
                {
                    Header = c.Key,
                    IsReadOnly = true,
                    SortMemberPath = c.Path,
                    Width = DataGridLength.Auto,
                    Visibility = Visibility.Collapsed,
                    CellTemplate = new DataTemplate { VisualTree = text }
                });
            }
        }

        // -- THE CHOICE, AS KEPT IN THE SETTING ------------------------------------------------------------
        //
        // Only what differs from the normal table: "-Km|+State". So a new installation has nothing saved,
        // and a column added by a later version comes up as that version wants it.
        public HashSet<string> Parse(string choice)
        {
            var shown = new HashSet<string>(ByKey.Values.Where(c => !c.Extra).Select(c => c.Key), StringComparer.Ordinal);
            foreach (string part in (choice ?? string.Empty).Split('|'))
            {
                if (part.Length < 2 || !ByKey.TryGetValue(NameNow(part.Substring(1)), out Choice c) || c.Locked) continue;
                if (part[0] == '+') shown.Add(c.Key);
                else if (part[0] == '-') shown.Remove(c.Key);
            }
            return shown;
        }

        public string ToValue(ICollection<string> shown) =>
            string.Join("|", ByKey.Values.Where(c => !c.Locked && shown.Contains(c.Key) != !c.Extra)
                                         .Select(c => (c.Extra ? "+" : "-") + c.Key));

        public bool IsExtra(string header) => header != null && ByKey.TryGetValue(header, out Choice c) && c.Extra;

        // The choice a column belongs to: its own, or the confirmation group's.
        private string ChoiceOf(DataGridColumn col)
        {
            if (ConfirmationColumnGroup.IsMember(col)) return Confirmations;
            string header = GridColumnLayout.BaseHeader(col);
            return header != null && ByKey.ContainsKey(header) ? header : null;
        }

        // Is this column shown in his regular table? (While a contest has a table of its own, what is on the
        // screen says nothing about that.) A column this list does not know is left to show.
        public bool IsShown(DataGridColumn col, HashSet<string> shown)
        {
            string key = ChoiceOf(col);
            return key == null || shown.Contains(key);
        }

        // Puts the choice on the table. Returns the first column that was hidden until now, or null.
        // alsoShown: columns that show whatever he chose (the Workshop's, while a search uses them).
        public DataGridColumn Apply(DataGrid grid, string choice, Func<DataGridColumn, bool> alsoShown = null)
        {
            if (grid == null) return null;
            var shown = Parse(choice);
            DataGridColumn first = null;

            // A column that stretches over the free space (the Workshop's Comment, until a layout is saved) takes
            // its room from ALL the others when one joins: every column came out 28 narrower, for good. So it
            // keeps the width it has now.
            if (grid.IsLoaded)
                foreach (var col in grid.Columns.Where(c => c.Width.IsStar && c.ActualWidth > 0).ToList())
                    col.Width = new DataGridLength(col.ActualWidth);

            foreach (var col in grid.Columns)
            {
                if (GridColumnLayout.BaseHeader(col) == "Id") continue;   // the hidden row number, never shown
                var want = IsShown(col, shown) || (alsoShown != null && alsoShown(col)) ? Visibility.Visible : Visibility.Collapsed;
                if (col.Visibility == want) continue;
                col.Visibility = want;
                if (want == Visibility.Visible && first == null) first = col;
            }
            return first;
        }

        // A column just ticked usually joins at the far right, out of sight on a narrow window: the table
        // scrolls sideways to it, so a tick is seen to do something.
        public static void ScrollTo(DataGrid grid, DataGridColumn col)
        {
            if (grid == null || col == null) return;
            grid.Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var scroller = FindScroller(grid);
                    if (scroller == null || col.Visibility != Visibility.Visible) return;
                    double left = grid.Columns.Where(c => c.Visibility == Visibility.Visible && c.DisplayIndex < col.DisplayIndex)
                                              .Sum(c => c.ActualWidth);
                    double right = left + col.ActualWidth;
                    if (right > scroller.HorizontalOffset + scroller.ViewportWidth)
                        // The row header's width too, so the last column is not left half cut.
                        scroller.ScrollToHorizontalOffset(right + grid.RowHeaderActualWidth - scroller.ViewportWidth);
                    else if (left < scroller.HorizontalOffset)
                        scroller.ScrollToHorizontalOffset(left);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.ContextIdle);
        }

        private static ScrollViewer FindScroller(DependencyObject d)
        {
            if (d == null) return null;
            if (d is ScrollViewer sv) return sv;
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++)
            {
                var found = FindScroller(System.Windows.Media.VisualTreeHelper.GetChild(d, i));
                if (found != null) return found;
            }
            return null;
        }
    }
}
