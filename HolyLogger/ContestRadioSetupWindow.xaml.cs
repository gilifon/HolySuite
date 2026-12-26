using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using HolyLogger.Contests;

namespace HolyLogger
{
    // Radio Commands (Contest Settings > Radio Setup; Options > General until 2026-12-03): one row per
    // radio, holding the commands that put it in VFO mode, simplex, no tone and no TSQL. Which contests
    // send them is each contest's own tick in Contest Settings, so the old Contest box is gone; the
    // contest it had picked is kept in the file, as the starting tick for a contest never saved.
    // Opening such a log sends the row of the radio on CAT - see MainWindow.ApplyContestRadioSetup.
    // Saved when the window closes.
    public partial class ContestRadioSetupWindow : Window
    {
        private readonly ObservableCollection<RadioCommandSet> _sets = new ObservableCollection<RadioCommandSet>();
        private readonly Func<RadioCommandSet, List<string>, string> _sendNow;
        private readonly string _contestId;   // kept as it was in the file (see above)

        // THE CONTEST the window was opened for, and its ticks: "RADIO|KEY" for every command it sends
        // (ContestRadioCommands.SelectionKey). Saved for that contest when the window closes.
        private readonly Contest _contest;
        private readonly HashSet<string> _send;
        private bool _loadingTicks;
        private readonly bool _vhf;   // a 2m/70cm contest: the six FM commands are shown

        // Offered in the Radio box: for a 2m/70cm contest, radios that work on 2m and/or 70cm
        // (ContestRadioCommands.VhfUhfRadios); for any other contest, every radio OmniRig has a file for.
        // Read fresh each time the window opens. The ones set up as RIG1/RIG2 come first.
        public List<string> RigNames { get; }

        public ContestRadioSetupWindow(Window owner, Contest contest, IEnumerable<string> omniRigRigs,
                                       Func<RadioCommandSet, List<string>, string> sendNow, string radioOnCat = null)
        {
            _contest = contest;
            bool vhfOnly = contest != null && ContestRadioCommands.VhfUhfContests().Contains(contest);
            var omniRigFiles = ContestRadioCommands.OmniRigRigFiles();
            NotInOmniRigBrushConverter.OmniRigFiles = omniRigFiles;
            RigNames = BuildRigNames(omniRigRigs, omniRigFiles, vhfOnly);
            InitializeComponent();
            Owner = owner;
            if (Hamlib.InUse) { TB_RadioHead.Text = "Radio"; BtnAdd.ToolTip = "Set up a radio that is not in the list"; }
            _sendNow = sendNow;
            _vhf = vhfOnly;
            // The six are FM things (FM wide, simplex, tone...): hidden for any other contest, where they
            // mean nothing (his call, 2026-12-03). Its commands come from Add Command.
            if (!vhfOnly)
                foreach (UIElement el in CommandsPanel.Children) el.Visibility = Visibility.Collapsed;
            if (contest != null)
            {
                Title = "Special Radio Commands — " + contest.Name;
                RunHintContest.Text = "Tick the commands the " + contest.Name + " sends to the radio on CAT when its log opens.";
            }

            var setup = ContestRadioCommands.Load();
            _contestId = setup.ContestId;

            // This contest's ticks; never saved: the six for a 2m/70cm contest (as Sukkot always sent
            // them), nothing for any other - the same rule the sending uses (PickedFor).
            HashSet<string> saved;
            _send = contest != null && ContestRadioCommands.TryLoadSelection(contest.Id, out saved)
                ? saved : null;
            if (_send == null)
            {
                _send = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (vhfOnly)
                    foreach (var s in setup.Radios.Concat(ContestRadioCommands.VhfUhfRadios
                                 .Select(ContestRadioCommands.DefaultFor).Where(d => d != null)))
                        foreach (string k in FixedKeys)
                            _send.Add(ContestRadioCommands.SelectionKey(s.Radio, k));
            }
            foreach (var cb in SendTicks)
            {
                cb.Checked += (s, e) => TickChanged((CheckBox)s);
                cb.Unchecked += (s, e) => TickChanged((CheckBox)s);
            }

            foreach (var s in setup.Radios) _sets.Add(s);

            // The radios already set up come first in the box, so the operator's own are at hand.
            FillRadioBox();
            // Opens on the radio he was last looking at - saved on Closing - and only falls back to the
            // first radio with commands (or the first offered at all) the very first time the window
            // is opened, before anything has been looked at yet.
            //
            // The radio on CAT now comes before all that, when it is in the list: it is the one Send now
            // can reach, so a suspected CAT problem can be tried at once without hunting for it.
            string onCat = (radioOnCat ?? "").Trim();
            bool onCatListed = onCat.Length > 0 && (RadioBox.ItemsSource as IEnumerable<string> ?? Enumerable.Empty<string>())
                                   .Contains(onCat, StringComparer.OrdinalIgnoreCase);
            // The last radio only when it belongs to THIS contest's list or has commands. Since HF contests
            // offer every OmniRig radio (2026-12-03), the last one can be a radio from another contest's
            // list: the Sukkot window then opened on an empty IC-5100A instead of his ID-5100A (his
            // report, 2026-12-03 - "this is a bug").
            string last = (setup.LastRadio ?? "").Trim();
            bool lastFits = last.Length > 0
                            && (RigNames.Contains(last, StringComparer.OrdinalIgnoreCase)
                                || _sets.Any(s => string.Equals((s.Radio ?? "").Trim(), last, StringComparison.OrdinalIgnoreCase)
                                                  && (s.CommandsToSend().Count > 0 || s.HasOwn)));
            string first = onCatListed ? onCat : lastFits ? last : string.Empty;
            if (first.Length == 0)
                first = _sets.Select(s => (s.Radio ?? "").Trim()).FirstOrDefault(n => n.Length > 0)
                        ?? RigNames.FirstOrDefault() ?? string.Empty;
            ShowRadio(first);
            SelectInBox(first);
            // The full list is for the one pick that follows Add Radio; DropDownClosed below puts the
            // box back on the 2m/70cm list once it shuts, however that happens. The radio just added
            // stays in that list, since every radio set up here is listed whatever its bands.
            RadioBox.SelectionChanged += (s, e) => ShowRadio(RadioBox.SelectedItem as string);
            // The list is built again each time it drops, so a radio that has just been given its
            // commands (or had them deleted) shows the right mark.
            //
            // AND OPENED AT THE TOP. The starred (has-commands) radios sort first, but WPF scrolls a
            // freshly-opened ComboBox to keep the SELECTED item in view - so once the selected radio
            // was not near the top, opening the list hid the very stars it exists to show at a glance.
            // Overridden here, after that automatic scroll has happened (Background priority; Loaded
            // is too early - the scroll into view has not run yet).
            RadioBox.DropDownOpened += (s, e) =>
            {
                FillRadioBox();
                Dispatcher.BeginInvoke(new Action(() => ScrollToTop(RadioBox)),
                                       System.Windows.Threading.DispatcherPriority.Background);
            };
            // The list resets to the 2m/70cm one however it was closed - picking a radio, clicking away,
            // or Escape - not only when a pick fired SelectionChanged. Left as it was, closing the full
            // list any other way kept it showing on the very next drop. The Add Radio line's job is
            // done either way too.
            RadioBox.DropDownClosed += (s, e) => { _showingAllFiles = false; ShowAddHint(false); };

            // ── ONLY WHAT A COMMAND CAN BE MADE OF ──────────────────────────────────────────────
            //
            // A command is either hex bytes for Icom ("FE FE 88 E0 07 FD") or plain text for the
            // others ("MD04;", "EX0840;"), so letters, digits, spaces and ';' are all it can hold. A
            // radio name is an OmniRig file name: letters, digits, space and - _ . ( ) /.
            // Anything else is refused as it is typed or pasted, rather than found later by the radio.
            foreach (var box in CommandsPanel.Children.OfType<TextBox>())
                LimitTyping(box, IsCommandChar);

            Closing += Window_Closing;
        }

        // ── THE SEND TICKS (his request, 2026-12-03) ─────────────────────────────────────────────────
        private static readonly string[] FixedKeys =
        {
            RadioCommandSet.KeyVfo, RadioCommandSet.KeyFmWide, RadioCommandSet.KeyNoAutoRepeater,
            RadioCommandSet.KeySimplex, RadioCommandSet.KeyNoTone, RadioCommandSet.KeyNoTsql
        };

        private IEnumerable<CheckBox> SendTicks => new[] { CB_SendVfo, CB_SendFmWide, CB_SendNoAutoRepeater,
                                                           CB_SendSimplex, CB_SendNoTone, CB_SendNoTsql };

        private string ShownRadio => (_shown?.Radio ?? "").Trim();

        private void TickChanged(CheckBox cb)
        {
            if (_loadingTicks || _shown == null) return;
            string key = ContestRadioCommands.SelectionKey(ShownRadio, cb.Tag as string);
            if (cb.IsChecked == true) _send.Add(key); else _send.Remove(key);
        }

        // The ticks and his own commands, for the radio now shown.
        private void LoadTicksAndOwn()
        {
            _loadingTicks = true;
            foreach (var cb in SendTicks)
            {
                cb.IsEnabled = _shown != null;
                cb.IsChecked = _shown != null && _send.Contains(ContestRadioCommands.SelectionKey(ShownRadio, cb.Tag as string));
            }
            _loadingTicks = false;
            BuildOwnRows();
        }

        // One row per own command: name, command, Send tick, delete. The tick is kept under the name, so
        // renaming the command carries its tick to the new name.
        private void BuildOwnRows()
        {
            OwnPanel.Children.Clear();
            BtnAddCommand.IsEnabled = _shown != null;
            if (_shown == null) return;
            if (_shown.Own == null) _shown.Own = new List<RadioOwnCommand>();
            foreach (var own in _shown.Own.ToList())
            {
                var o = own;
                var row = new Grid();
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "CmdName" });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "CmdSend" });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "CmdDel" });

                var name = new TextBox
                {
                    Text = o.Name ?? "", FontSize = 16, Height = 28, Margin = new Thickness(0, 0, 12, 6),
                    VerticalContentAlignment = VerticalAlignment.Center, MinWidth = 150,
                    ToolTip = "Your name for this command"
                };
                LimitTyping(name, IsOwnNameChar);
                var cmd = new TextBox { Text = o.Command ?? "", Style = (Style)FindResource("CommandBox") };
                LimitTyping(cmd, IsCommandChar);
                var tick = new CheckBox { Style = (Style)FindResource("SendTick") };
                tick.IsChecked = _send.Contains(ContestRadioCommands.SelectionKey(ShownRadio, RadioCommandSet.OwnKey(o.Name)));
                var del = new Button
                {
                    // A word, not an icon (his point, 2026-12-03: the small ✕ showed as ":" and did not
                    // say "delete").
                    Content = "Delete", FontSize = 16, Height = 28, Padding = new Thickness(10, 0, 10, 0),
                    Margin = new Thickness(8, 0, 0, 6),
                    VerticalAlignment = VerticalAlignment.Top, ToolTip = "Delete this command"
                };

                name.TextChanged += (s, e) =>
                {
                    string oldKey = ContestRadioCommands.SelectionKey(ShownRadio, RadioCommandSet.OwnKey(o.Name));
                    bool was = _send.Remove(oldKey);
                    o.Name = name.Text;
                    if (was) _send.Add(ContestRadioCommands.SelectionKey(ShownRadio, RadioCommandSet.OwnKey(o.Name)));
                };
                cmd.TextChanged += (s, e) => o.Command = cmd.Text;
                RoutedEventHandler onTick = (s, e) =>
                {
                    string key = ContestRadioCommands.SelectionKey(ShownRadio, RadioCommandSet.OwnKey(o.Name));
                    if (tick.IsChecked == true) _send.Add(key); else _send.Remove(key);
                };
                tick.Checked += onTick;
                tick.Unchecked += onTick;
                del.Click += (s, e) =>
                {
                    _send.Remove(ContestRadioCommands.SelectionKey(ShownRadio, RadioCommandSet.OwnKey(o.Name)));
                    _shown.Own.Remove(o);
                    BuildOwnRows();
                };

                Grid.SetColumn(cmd, 1); Grid.SetColumn(tick, 2); Grid.SetColumn(del, 3);
                row.Children.Add(name); row.Children.Add(cmd); row.Children.Add(tick); row.Children.Add(del);
                OwnPanel.Children.Add(row);
            }
        }

        // ADD COMMAND OFFERS A LIST (his request, 2026-12-03: "most users will not be able to write a
        // command"): the ready-made commands for the radio shown (RadioCommandLibrary), then "Type my
        // own command…" for the experts. A picked one comes in with its name and command filled in and
        // its Send tick on. One already added is shown greyed.
        private void BtnAddCommand_Click(object sender, RoutedEventArgs e)
        {
            if (_shown == null) return;
            var menu = new ContextMenu { PlacementTarget = BtnAddCommand,
                                         Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            var have = new HashSet<string>((_shown.Own ?? new List<RadioOwnCommand>()).Select(o => (o.Name ?? "").Trim()),
                                           StringComparer.OrdinalIgnoreCase);
            // One sub-list per subject (Preamp, Attenuator, AGC…): the maker commands make the list too
            // long to show flat. The sub-list's name says where its commands come from.
            foreach (var g in RadioCommandLibrary.For(ShownRadio).GroupBy(l => l.Group ?? ""))
            {
                ItemsControl parent = menu;
                if (g.Key.Length > 0)
                {
                    var sources = g.Select(l => l.Source).Distinct().ToList();
                    var sub = new MenuItem
                    {
                        Header = g.Key + (sources.Count == 1 ? "   (" + sources[0] + ")" : ""),
                        FontSize = 16
                    };
                    menu.Items.Add(sub);
                    parent = sub;
                }
                foreach (var lib in g)
                {
                    var l = lib;
                    bool sourceOnParent = parent != menu && g.Select(x => x.Source).Distinct().Count() == 1;
                    var item = new MenuItem
                    {
                        Header = sourceOnParent ? l.Name : l.Name + "   (" + l.Source + ")",
                        FontSize = 16,
                        IsEnabled = !have.Contains(l.Name),
                        ToolTip = l.Command
                    };
                    item.Click += (s, a) => AddOwn(l.Name, l.Command, tick: true);
                    parent.Items.Add(item);
                }
            }
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            var mine = new MenuItem { Header = "Type my own command…", FontSize = 16 };
            mine.Click += (s, a) => AddOwn("", "", tick: false);
            menu.Items.Add(mine);
            menu.IsOpen = true;
        }

        private void AddOwn(string name, string command, bool tick)
        {
            if (_shown == null) return;
            if (_shown.Own == null) _shown.Own = new List<RadioOwnCommand>();
            _shown.Own.Add(new RadioOwnCommand { Name = name, Command = command });
            if (tick) _send.Add(ContestRadioCommands.SelectionKey(ShownRadio, RadioCommandSet.OwnKey(name)));
            BuildOwnRows();
            // A command of his own: straight into its name box.
            if (name.Length == 0)
            {
                var last = OwnPanel.Children.OfType<Grid>().LastOrDefault();
                var box = last?.Children.OfType<TextBox>().FirstOrDefault();
                if (box != null) Dispatcher.BeginInvoke(new Action(() => box.Focus()), System.Windows.Threading.DispatcherPriority.Input);
            }
        }

        // His name for a command: letters, digits, space and - _ . ( ) / + - not '|', which the ticks use.
        private static bool IsOwnNameChar(char c)
            => char.IsLetterOrDigit(c) || c == ' ' || c == '-' || c == '_' || c == '.' || c == '(' || c == ')' || c == '/' || c == '+';

        // The commands shown at the moment; created for a radio that has none yet. An untouched one is
        // dropped on save (Save leaves out the empty sets), so picking a radio costs nothing.
        private RadioCommandSet _shown;

        // A radio that already has commands - kept in the file, or shipped with HolyLogger - is marked
        // with a star in the list, so it can be seen at a glance which ones are ready.
        private const string Star = "★ ";

        private bool HasCommands(string name)
        {
            var s = _sets.FirstOrDefault(x => string.Equals((x.Radio ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            if (s != null) return s.CommandsToSend().Count > 0 || s.HasOwn;
            return ContestRadioCommands.DefaultFor(name) != null;
        }

        // Add Radio: the list becomes every radio OmniRig has a file for, so a radio HolyLogger does not
        // know by name - a new model, or a file renamed in OmniRig - can still be set up. It is the
        // operator's business then that the one he picks is a 2m/70cm radio.
        private bool _showingAllFiles;

        private void ShowAddHint(bool on)
        {
            TB_AddHint.Inlines.Clear();
            if (on && Hamlib.InUse) TB_AddHint.Inlines.Add(new Run("Click your radio in the list."));
            else if (on)
            {
                // The real path when it can be found, so there is nowhere else to look - rather than
                // the generic "OmniRig's Rigs folder", which leaves the operator to go hunting for it.
                // On its own line and in black, so the path stands out from the sentence around it.
                string folder = ContestRadioCommands.OmniRigRigsFolder();
                TB_AddHint.Inlines.Add(new Run("Click your radio in the list. If it is not there, put "
                    + "its OmniRig file (.ini) in:"));
                TB_AddHint.Inlines.Add(new LineBreak());
                TB_AddHint.Inlines.Add(new Run(folder ?? "OmniRig's Rigs folder")
                    { Foreground = Brushes.Black });
                TB_AddHint.Inlines.Add(new Run(", then press Add Radio again."));
            }
            Border_AddHint.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            TB_Hint.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }

        private void BtnAdd_Click(object sender, RoutedEventArgs e)
        {
            _showingAllFiles = true;
            FillRadioBox();

            // Said beside the open list, not in a message box: a box takes the focus, which shuts the
            // list, and the operator has to press OK before he can pick anyway. This goes as soon as
            // he picks a radio or clicks away from the list.
            //
            // AFTER FillRadioBox, never before: filling the list puts the box back on its radio, and
            // that fires SelectionChanged, which clears this line - so it vanished the instant it was
            // set. It stands in the place of the window's own hint, which it hides while it is up.
            ShowAddHint(true);
            RadioBox.IsDropDownOpen = true;
        }

        private void FillRadioBox()
        {
            string keep = (_shown?.Radio ?? "").Trim();
            // The radios already set up, and the 2m/70cm radios OmniRig has a file for (RigNames) -
            // or every file it has, once "Other radio..." has been picked.
            var names = _sets.Select(s => (s.Radio ?? "").Trim()).Where(n => n.Length > 0).ToList();
            names.AddRange(_showingAllFiles
                               ? (IEnumerable<string>)(ContestRadioCommands.OmniRigRigFiles() ?? new HashSet<string>())
                               : RigNames);
            // By name only, with no star: since 2026-09-29 every radio on the 2m/70cm list has its
            // maker's commands shipped with HolyLogger, so a "has commands" mark said nothing (his call).
            var items = names.Distinct(StringComparer.OrdinalIgnoreCase)
                             .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)
                             .ToList();
            RadioBox.ItemsSource = items;
            SelectInBox(keep);
        }

        // Puts the box on a radio by its bare name, whether the item carries a star or not.
        private void SelectInBox(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) { RadioBox.SelectedItem = null; return; }
            RadioBox.SelectedItem = (RadioBox.ItemsSource as IEnumerable<string>)?
                .FirstOrDefault(i => string.Equals(i.StartsWith(Star.Trim(), StringComparison.Ordinal)
                                                       ? i.Substring(1).Trim() : i,
                                                   name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private void ShowRadio(string radioName)
        {
            string name = (radioName ?? "").Trim();
            if (name.StartsWith(Star.Trim(), StringComparison.Ordinal))   // picked from the list
                name = name.Substring(1).Trim();
            if (_shown != null && string.Equals((_shown.Radio ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase))
                return;

            if (name.Length == 0) { _shown = null; CommandsPanel.DataContext = null; TB_RadioNote.Text = ""; LoadTicksAndOwn(); return; }

            _shown = _sets.FirstOrDefault(s => string.Equals((s.Radio ?? "").Trim(), name, StringComparison.OrdinalIgnoreCase));
            bool isNew = _shown == null;
            bool fromList = false;
            if (isNew)
            {
                // HolyLogger ships commands for some radios; a radio picked for the first time starts
                // from those rather than from six empty boxes.
                _shown = ContestRadioCommands.DefaultFor(name) ?? new RadioCommandSet { Radio = name };
                fromList = _shown.CommandsToSend().Count > 0;
                _sets.Add(_shown);
            }
            CommandsPanel.DataContext = _shown;
            TB_RadioNote.Text = !_vhf ? "Press Add Command to pick from this radio's commands."
                : !isNew ? ""
                : fromList ? "Filled in from HolyLogger's own list for this radio. Check them with Send now."
                : "No commands kept for this radio yet. Type them here; empty ones are not sent.";
            LoadTicksAndOwn();
        }

        // Hex bytes for Icom, plain text ending in ';' for the others.
        private static bool IsCommandChar(char c)
            => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == ' ' || c == ';';

        // An OmniRig file name: "IC-7100-DATA-FIL1", "IC- 820", "FT-100 D".
        private static bool IsRadioNameChar(char c)
            => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9')
               || c == ' ' || c == '-' || c == '_' || c == '.' || c == '(' || c == ')' || c == '/';

        // Refuses a character as it is typed, and a paste that carries one. Keeping the box clean is
        // kinder than letting a command through that the radio will never understand.
        private static void LimitTyping(UIElement box, Func<char, bool> allowed)
        {
            if (box == null) return;
            box.PreviewTextInput += (s, e) =>
            {
                if (!(e.Text ?? "").All(allowed)) { e.Handled = true; MainWindow.BeepRefusedKey(); }
            };
            DataObject.AddPastingHandler(box, (s, e) =>
            {
                string text = (e.DataObject.GetData(DataFormats.UnicodeText)
                               ?? e.DataObject.GetData(DataFormats.Text)) as string;
                if (text == null || !text.All(allowed)) { e.CancelCommand(); MainWindow.BeepRefusedKey(); }
            });
        }

        // Scrolls a ComboBox's open drop-down back to its first item, so the starred radios - sorted to
        // the top - are what the operator sees the instant it opens. Without this the list opens on the
        // SELECTED radio: with ID-5100A tenth in the list, the nine starred ones above it were off the
        // top of the list and nothing said they were there.
        //
        // THE LIST IS IN A POPUP, which has a visual tree of its own - it is NOT among the ComboBox's
        // own children, so looking for the ScrollViewer under the ComboBox found nothing every time
        // (measured in a test harness: null, both right after opening and after the queue drained).
        // It is reached through the template's PART_Popup instead.
        internal static void ScrollToTop(ComboBox box)
        {
            var popup = box.Template == null ? null
                        : box.Template.FindName("PART_Popup", box) as System.Windows.Controls.Primitives.Popup;
            var sv = popup == null || popup.Child == null ? null : FindVisualChild<ScrollViewer>(popup.Child);
            if (sv != null) { sv.ScrollToHome(); return; }

            // No ScrollViewer yet (the popup may not have been built): ask the first row to show itself.
            var first = box.ItemContainerGenerator.ContainerFromIndex(0) as FrameworkElement;
            if (first != null) first.BringIntoView();
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) return match;
                var found = FindVisualChild<T>(child);
                if (found != null) return found;
            }
            return null;
        }

        private static List<string> BuildRigNames(IEnumerable<string> omniRigRigs, HashSet<string> omniRigFiles, bool vhfOnly)
        {
            // No OmniRig folder found: nothing to check against, so the whole list is offered.
            // Not a 2m/70cm contest: every radio OmniRig has a file for (an HF contest's radio is any radio).
            var offered = vhfOnly || omniRigFiles == null
                ? ContestRadioCommands.VhfUhfRadios.Where(n => omniRigFiles == null || omniRigFiles.Contains(n)).ToList()
                : omniRigFiles.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
            var names = new List<string>();
            foreach (string r in omniRigRigs ?? Enumerable.Empty<string>())
                if (!string.IsNullOrWhiteSpace(r) && offered.Contains(r.Trim(), StringComparer.OrdinalIgnoreCase))
                    names.Add(r.Trim());
            names.AddRange(offered);
            return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private void BtnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_shown == null) return;
            string name = string.IsNullOrWhiteSpace(_shown.Radio) ? "this radio" : "the " + _shown.Radio.Trim();
            if (!HolyMessageBox.ShowConfirm("Delete the commands for " + name + "?", "Special Radio Commands",
                                            HolyMsgType.Warning, this))
                return;
            _sets.Remove(_shown);
            string prefix = ContestRadioCommands.SelectionKey(_shown.Radio, "");
            _send.RemoveWhere(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
            _shown = null;
            CommandsPanel.DataContext = null;
            TB_RadioNote.Text = string.Empty;
            LoadTicksAndOwn();
            FillRadioBox();          // the radio loses its star
            RadioBox.SelectedItem = null;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();

        private void BtnSendNow_Click(object sender, RoutedEventArgs e)
        {
            var s = _shown;
            if (s == null) return;
            if (!CheckCommands(new[] { s })) return;
            // The ticked ones, as the contest will send them.
            string radio = ShownRadio;
            var ticked = s.CommandsToSend(k => _send.Contains(ContestRadioCommands.SelectionKey(radio, k)));
            string result = _sendNow?.Invoke(s, ticked);
            if (!string.IsNullOrEmpty(result))
                HolyMessageBox.Show(result, "Special Radio Commands", HolyMsgType.Info, this);
        }

        private void Window_Closing(object sender, CancelEventArgs e)
        {
            if (!CheckCommands(_sets)) { e.Cancel = true; return; }
            // Own commands left with neither name nor command are dropped, and so are their ticks.
            foreach (var s in _sets)
                s.Own?.RemoveAll(o => o == null || (string.IsNullOrWhiteSpace(o.Name) && string.IsNullOrWhiteSpace(o.Command)));
            ContestRadioCommands.Save(_contestId, _shown?.Radio, _sets);
            if (_contest != null) ContestRadioCommands.SaveSelection(_contest.Id, _send);
        }

        // Stops a byte typed with one digit ("07 0 FD") from being sent as text.
        private bool CheckCommands(IEnumerable<RadioCommandSet> sets)
        {
            foreach (var s in sets)
            {
                var cells = new[] { ("VFO", s.Vfo), ("FM wide", s.FmWide), ("No Auto Repeater", s.NoAutoRepeater),
                                    ("Simplex", s.Simplex), ("No Tone", s.NoTone), ("No TSQL", s.NoTsql) };
                foreach (var (label, command) in cells)
                {
                    if (ContestRadioCommands.LooksValid(command)) continue;
                    string radio = string.IsNullOrWhiteSpace(s.Radio) ? "a radio" : "the " + s.Radio.Trim();
                    ShowRadio((s.Radio ?? "").Trim());
                    SelectInBox((s.Radio ?? "").Trim());
                    HolyMessageBox.ShowError("The " + label + " command for " + radio + " is not right.\n\n"
                                             + "Each byte needs two digits, with a space between: FE FE 8C E0 07 00 FD",
                                             "Special Radio Commands", this);
                    return false;
                }

                // His own: each needs a name, one name once per radio, and a command written right.
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var o in s.Own ?? new List<RadioOwnCommand>())
                {
                    if (o == null) continue;
                    string n = (o.Name ?? "").Trim(), c = (o.Command ?? "").Trim();
                    if (n.Length == 0 && c.Length == 0) continue;
                    string problem = n.Length == 0 ? "A command of yours has no name. Give it one."
                                   : !seen.Add(n) ? "Two of your commands are both called \"" + n + "\". Give one another name."
                                   : c.Length == 0 ? "Your command \"" + n + "\" is empty. Type the command, or delete it."
                                   : !ContestRadioCommands.LooksValid(c)
                                       ? "Your command \"" + n + "\" is not right.\n\nEach byte needs two digits, with a space between: FE FE 8C E0 07 00 FD"
                                   : null;
                    if (problem == null) continue;
                    ShowRadio((s.Radio ?? "").Trim());
                    SelectInBox((s.Radio ?? "").Trim());
                    HolyMessageBox.ShowError(problem, "Special Radio Commands", this);
                    return false;
                }
            }
            return true;
        }
    }

    // A radio name with no file in OmniRig - renamed or deleted there since the row was saved - is
    // shown in red, so the operator knows to fix or delete the row. Bound to the box's own text, so it
    // follows each keystroke.
    public class NotInOmniRigBrushConverter : IValueConverter
    {
        internal static HashSet<string> OmniRigFiles;
        private static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xC6, 0x28, 0x28));

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string name = (value as string ?? "").Trim();
            if (name.StartsWith("★", StringComparison.Ordinal))   // the list's mark, not part of the name
                name = name.Substring(1).Trim();
            if (OmniRigFiles == null || name.Length == 0 || OmniRigFiles.Contains(name))
                return DependencyProperty.UnsetValue;
            return Red;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
