using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HolyLogger
{
    // ONE PROGRAM A MACRO CAN START, by its short name (his request, 2026-12-04).
    internal class MacroProgram
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Arguments { get; set; }
    }

    // {RUN:name} - A MACRO THAT STARTS A PROGRAM ON THIS COMPUTER (his request, 2026-12-04).
    //
    // WHY A NAME AND NOT THE PATH ITSELF. A macro box takes only what a keyer can send, in capitals,
    // up to 120 letters - no \ " _ ( ), and a program's arguments may need small letters. So the path
    // and the arguments live here, in their own file, typed and spelt exactly as he wants them, and the
    // macro carries only {RUN:NAME}, the same way {MACROSET:name} carries a set's name. He chose this
    // over "path inside the macro" when the limits were put to him.
    //
    // THE ARGUMENTS TAKE THE SAME SHORTCUTS AS A MACRO, in their long form only: {CALL}, {MYCALL},
    // {GRID}... The short signs * ! # $ are left as they are, because a command line may need them
    // for itself. A shortcut with nothing behind it stops the macro before anything goes out, as it
    // does in the text (see DescribeCwMacroProblem).
    //
    // WHEN. With the macro's other actions, as the key is pressed - before {LOG} empties the form, so
    // {CALL} in the arguments is still the callsign that was being worked. HolyLogger does not wait
    // for the program to finish.
    internal static class MacroPrograms
    {
        private static readonly Regex RunMark = new Regex(@"\{RUN:([^}]*)\}", RegexOptions.IgnoreCase);

        // The shortcuts the arguments may hold - the long forms of what a macro text takes.
        internal static readonly string[] ArgumentShortcuts =
        {
            "{MYCALL}", "{CALL}", "{EXCHANGE#}", "{EXCH}", "{ZONE}", "{SENTRST}", "{SENTRSTCUT}",
            "{GRID}", "{GRIDSQUARE}", "{NAME}", "{LASTCALL}"
        };

        private static readonly Regex ArgumentMark = new Regex(@"\{[A-Za-z]+#?\}");

        // -- THE MARKS IN A MACRO TEXT -----------------------------------------------------------

        // Every {RUN:name} in the text, in order. Empty names are left out.
        internal static List<string> NamesIn(string text)
        {
            var names = new List<string>();
            if (string.IsNullOrEmpty(text)) return names;
            foreach (Match m in RunMark.Matches(text))
            {
                string name = m.Groups[1].Value.Trim();
                if (name.Length > 0) names.Add(name);
            }
            return names;
        }

        internal static string WithoutRunMarks(string text)
        {
            return string.IsNullOrEmpty(text) ? text : RunMark.Replace(text, string.Empty);
        }

        // Each mark said in words, for the line that shows what a macro will do.
        internal static string RunMarksSaid(string text)
        {
            return string.IsNullOrEmpty(text) ? text : RunMark.Replace(text, m => "[starts " + m.Groups[1].Value.Trim() + "]");
        }

        // -- THE ARGUMENTS ------------------------------------------------------------------------

        // The shortcuts in the arguments, each once, in the order they first appear.
        internal static List<string> ShortcutsIn(string arguments)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(arguments)) return found;
            foreach (Match m in ArgumentMark.Matches(arguments))
            {
                string known = Known(m.Value);
                if (known != null && !found.Contains(known)) found.Add(known);
            }
            return found;
        }

        // The arguments with every shortcut replaced by `value` of it. Anything else in braces is
        // left as it was written.
        internal static string FillArguments(string arguments, Func<string, string> value)
        {
            if (string.IsNullOrEmpty(arguments)) return string.Empty;
            return ArgumentMark.Replace(arguments, m =>
            {
                string known = Known(m.Value);
                if (known == null) return m.Value;
                return value != null ? (value(known) ?? string.Empty) : string.Empty;
            });
        }

        // The shortcut as it is spelt in the list, whatever the letter case it was typed in; null
        // when it is not one of them.
        private static string Known(string mark)
        {
            foreach (string s in ArgumentShortcuts)
                if (string.Equals(s, mark, StringComparison.OrdinalIgnoreCase)) return s;
            return null;
        }

        // -- WHAT MAY STOP A MACRO, said before anything goes out -----------------------------------

        // Null when every {RUN:name} in the text can be started. `shortcutProblem` says why one
        // shortcut has nothing behind it (DescribeCwMacroProblem, asked one shortcut at a time).
        internal static string ProblemWith(string text, Func<string, string> shortcutProblem)
        {
            var names = NamesIn(text);
            if (names.Count == 0) return null;

            List<MacroProgram> all = Load();
            foreach (string name in names)
            {
                MacroProgram p = Find(all, name);
                if (p == null) return "there is no program called \"" + name + "\"";

                string path = (p.Path ?? string.Empty).Trim();
                if (path.Length == 0) return "the program \"" + p.Name + "\" has no file chosen";
                if (System.IO.Path.IsPathRooted(path) && !System.IO.File.Exists(path))
                    return "the program \"" + p.Name + "\" is not found: " + path;

                if (shortcutProblem != null)
                    foreach (string s in ShortcutsIn(p.Arguments))
                    {
                        string why = shortcutProblem(s);
                        if (why != null) return why;
                    }
            }
            return null;
        }

        // -- STARTING ONE --------------------------------------------------------------------------

        // Null when it started; otherwise why not, in words for a message.
        internal static string Start(MacroProgram p, string arguments)
        {
            if (p == null) return "There is no such program.";
            string path = (p.Path ?? string.Empty).Trim();
            try
            {
                var psi = new ProcessStartInfo(path, arguments ?? string.Empty) { UseShellExecute = true };
                if (System.IO.Path.IsPathRooted(path))
                {
                    string dir = System.IO.Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir)) psi.WorkingDirectory = dir;
                }
                using (Process.Start(psi)) { }
                Log.Warn("Macro {RUN:" + p.Name + "} started: " + path + " " + (arguments ?? string.Empty));
                return null;
            }
            catch (Exception ex)
            {
                Log.Warn("Macro {RUN:" + p.Name + "} could not start " + path + ": " + ex.Message);
                return "Could not start the program \"" + p.Name + "\".\n\n" + path + "\n\n" + ex.Message;
            }
        }

        // -- THE LIST, KEPT IN ITS OWN FILE ----------------------------------------------------------

        private static string FilePath
        {
            get
            {
                var fvi = FileVersionInfo.GetVersionInfo(System.Reflection.Assembly.GetExecutingAssembly().Location);
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                                    fvi.CompanyName ?? "4Z1KD", fvi.ProductName ?? "HolyLogger");
                System.IO.Directory.CreateDirectory(dir);
                return System.IO.Path.Combine(dir, "macro_programs.json");
            }
        }

        // For the tests: a file of their own, never his.
        internal static string FileOverride;

        private static string ListFile { get { return FileOverride ?? FilePath; } }

        internal static List<MacroProgram> Load()
        {
            try
            {
                string path = ListFile;
                if (!System.IO.File.Exists(path)) return new List<MacroProgram>();
                var list = Newtonsoft.Json.JsonConvert.DeserializeObject<List<MacroProgram>>(
                               System.IO.File.ReadAllText(path, Encoding.UTF8));
                return list != null ? list.Where(p => p != null && !string.IsNullOrWhiteSpace(p.Name)).ToList()
                                    : new List<MacroProgram>();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return new List<MacroProgram>(); }
        }

        internal static void Save(List<MacroProgram> list)
        {
            string path = ListFile;
            string temp = path + ".new";
            System.IO.File.WriteAllText(temp, Newtonsoft.Json.JsonConvert.SerializeObject(list ?? new List<MacroProgram>(),
                                                                                         Newtonsoft.Json.Formatting.Indented), Encoding.UTF8);
            if (System.IO.File.Exists(path)) System.IO.File.Replace(temp, path, null);
            else System.IO.File.Move(temp, path);
        }

        internal static MacroProgram Find(List<MacroProgram> list, string name)
        {
            if (list == null || string.IsNullOrWhiteSpace(name)) return null;
            string n = name.Trim();
            return list.FirstOrDefault(p => string.Equals((p.Name ?? string.Empty).Trim(), n, StringComparison.OrdinalIgnoreCase));
        }

        // -- {RUN:name} CLICKED IN THE SHORTCUTS: a list of his programs, and a way to add one -------

        internal static void ShowChoice(FrameworkElement under, Action<string> insert)
        {
            var menu = new ContextMenu
            {
                PlacementTarget = under,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                FontSize = 16
            };

            var all = Load();
            foreach (var p in all)
            {
                string name = p.Name.Trim();
                var item = new MenuItem { Header = name + "   (" + System.IO.Path.GetFileName((p.Path ?? string.Empty).Trim()) + ")", FontSize = 16 };
                item.Click += (s, e) => insert("{RUN:" + name + "}");
                menu.Items.Add(item);
            }
            if (all.Count > 0) menu.Items.Add(new Separator());

            Window owner = Window.GetWindow(under);
            var add = new MenuItem { Header = "New program...", FontSize = 16 };
            add.Click += (s, e) =>
            {
                string saved = Edit(owner, null);
                if (saved != null) insert("{RUN:" + saved + "}");
            };
            menu.Items.Add(add);

            if (all.Count > 0)
            {
                var change = new MenuItem { Header = "Change a program", FontSize = 16 };
                foreach (var p in all)
                {
                    var one = p;
                    var item = new MenuItem { Header = one.Name.Trim(), FontSize = 16 };
                    item.Click += (s, e) => Edit(owner, one);
                    change.Items.Add(item);
                }
                menu.Items.Add(change);
            }

            menu.IsOpen = true;
        }

        // -- THE WINDOW FOR ONE PROGRAM ------------------------------------------------------------
        //
        // A name, the program (Browse), its arguments with the shortcuts as keys to click. Returns the
        // name it was saved under, or null when cancelled or deleted. An existing program keeps its
        // name: the macros that use it are written with that name.
        internal static string Edit(Window owner, MacroProgram existing)
        {
            bool isNew = existing == null;

            var dialog = new Window
            {
                Title = isNew ? "New program for {RUN}" : "Program " + existing.Name.Trim(),
                Width = 680,
                MinWidth = 680,
                SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.CanResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ShowInTaskbar = false,
                Owner = owner,
                FontSize = 16
            };
            if (owner != null) dialog.Icon = owner.Icon;
            WindowBounds.Attach(dialog, "MacroProgram");

            var grid = new Grid { Margin = new Thickness(12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            for (int i = 0; i < 6; i++) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Func<string, int, TextBlock> label = (text, row) =>
            {
                var t = new TextBlock { Text = text, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
                Grid.SetRow(t, row);
                Grid.SetColumn(t, 0);
                grid.Children.Add(t);
                return t;
            };
            Func<int, TextBox> box = row =>
            {
                var b = new TextBox
                {
                    FontSize = 16,
                    Height = 30,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 0, 4, 0),
                    Margin = new Thickness(0, 4, 0, 4)
                };
                Grid.SetRow(b, row);
                Grid.SetColumn(b, 2);
                grid.Children.Add(b);
                return b;
            };

            // NAME - typed into macros, so held to what a macro set's name may hold.
            label("Name", 0);
            var nameBox = box(0);
            nameBox.CharacterCasing = CharacterCasing.Upper;
            nameBox.MaxLength = MacroFolders.NameMaxLength;
            nameBox.HorizontalAlignment = HorizontalAlignment.Left;
            nameBox.Width = 160;
            nameBox.PreviewTextInput += (s, e) =>
            {
                foreach (char c in e.Text)
                    if (!MacroFolders.NameCharOk(c)) { e.Handled = true; MainWindow.BeepRefusedKey(); return; }
            };
            DataObject.AddPastingHandler(nameBox, (s, e) =>
            {
                string text = e.DataObject.GetDataPresent(DataFormats.UnicodeText) ? e.DataObject.GetData(DataFormats.UnicodeText) as string : null;
                if (text == null) { e.CancelCommand(); return; }
                var kept = new string(text.Where(MacroFolders.NameCharOk).ToArray());
                if (kept.Length == text.Length) return;
                var wrapped = new DataObject();
                wrapped.SetData(DataFormats.UnicodeText, kept);
                e.DataObject = wrapped;
            });
            var nameNote = new TextBlock { FontSize = 16, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(176, 4, 0, 4) };
            Grid.SetRow(nameNote, 0);
            Grid.SetColumn(nameNote, 2);
            Grid.SetColumnSpan(nameNote, 2);
            grid.Children.Add(nameNote);
            Action showNote = () =>
            {
                string n = (nameBox.Text ?? string.Empty).Trim();
                nameNote.Text = "In a macro: {RUN:" + (n.Length > 0 ? n : "NAME") + "}";
            };
            nameBox.TextChanged += (s, e) => showNote();

            // PROGRAM - picked with Browse; can be typed too.
            label("Program", 1);
            var pathBox = box(1);
            var browse = new Button { Content = "Browse...", FontSize = 16, Width = 100, Height = 30, Margin = new Thickness(8, 4, 0, 4) };
            Grid.SetRow(browse, 1);
            Grid.SetColumn(browse, 3);
            grid.Children.Add(browse);
            browse.Click += (s, e) =>
            {
                var pick = new Microsoft.Win32.OpenFileDialog
                {
                    Title = "Choose the program",
                    Filter = "Programs (*.exe, *.bat, *.cmd)|*.exe;*.bat;*.cmd|All files (*.*)|*.*",
                    CheckFileExists = true
                };
                try
                {
                    string now = (pathBox.Text ?? string.Empty).Trim();
                    if (System.IO.Path.IsPathRooted(now))
                    {
                        string dir = System.IO.Path.GetDirectoryName(now);
                        if (System.IO.Directory.Exists(dir)) pick.InitialDirectory = dir;
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                if (pick.ShowDialog(dialog) == true) pathBox.Text = pick.FileName;
            };

            // ARGUMENTS - free text, in any letter case, with the shortcuts as keys to click.
            label("Arguments", 2);
            var argsBox = box(2);
            Grid.SetColumnSpan(argsBox, 2);

            var keys = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
            foreach (string shortcut in ArgumentShortcuts)
            {
                string token = shortcut;
                var key = new Border
                {
                    Child = new TextBlock { Text = token, FontSize = 16, FontWeight = FontWeights.Bold, FontFamily = new FontFamily("Consolas") },
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0x6F, 0x9F, 0xD8)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(3, 0, 3, 0),
                    Margin = new Thickness(0, 2, 6, 2),
                    Cursor = Cursors.Hand,
                    ToolTip = "Click to put " + token + " in the arguments"
                };
                var hover = new SolidColorBrush(Color.FromRgb(0xFF, 0xF3, 0x9E));
                key.MouseEnter += (s, e) => key.Background = hover;
                key.MouseLeave += (s, e) => key.Background = Brushes.White;
                key.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    string text = argsBox.Text ?? string.Empty;
                    int at = Math.Min(Math.Max(0, argsBox.SelectionStart), text.Length);
                    int len = Math.Min(argsBox.SelectionLength, text.Length - at);
                    argsBox.Text = text.Remove(at, len).Insert(at, token);
                    argsBox.SelectionStart = at + token.Length;
                    argsBox.SelectionLength = 0;
                    argsBox.Focus();
                };
                keys.Children.Add(key);
            }
            Grid.SetRow(keys, 3);
            Grid.SetColumn(keys, 2);
            Grid.SetColumnSpan(keys, 2);
            grid.Children.Add(keys);

            var hint = new TextBlock
            {
                Text = "Click a shortcut to add it. Put quotes around one that can hold spaces, like \"{NAME}\".",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 4)
            };
            Grid.SetRow(hint, 4);
            Grid.SetColumn(hint, 2);
            Grid.SetColumnSpan(hint, 2);
            grid.Children.Add(hint);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            var save = new Button { Content = "Save", FontSize = 16, Width = 100, Height = 32, Margin = new Thickness(0, 0, 10, 0), IsDefault = true };
            var delete = new Button { Content = "Delete", FontSize = 16, Width = 100, Height = 32, Margin = new Thickness(0, 0, 10, 0) };
            var cancel = new Button { Content = "Cancel", FontSize = 16, Width = 100, Height = 32, IsCancel = true };
            buttons.Children.Add(save);
            if (!isNew) buttons.Children.Add(delete);
            buttons.Children.Add(cancel);
            Grid.SetRow(buttons, 5);
            Grid.SetColumnSpan(buttons, 4);
            grid.Children.Add(buttons);

            if (!isNew)
            {
                nameBox.Text = existing.Name.Trim();
                nameBox.IsReadOnly = true;
                nameBox.Background = SystemColors.ControlBrush;
                pathBox.Text = existing.Path ?? string.Empty;
                argsBox.Text = existing.Arguments ?? string.Empty;
            }
            showNote();

            string result = null;

            save.Click += (s, e) =>
            {
                string name = (nameBox.Text ?? string.Empty).Trim().ToUpperInvariant();
                string path = (pathBox.Text ?? string.Empty).Trim().Trim('"');
                var all = Load();

                if (name.Length == 0) { HolyMessageBox.ShowWarning("Give the program a name.", "Program", dialog); nameBox.Focus(); return; }
                if (isNew && Find(all, name) != null)
                {
                    HolyMessageBox.ShowWarning("There is already a program called " + name + ".", "Program", dialog);
                    nameBox.Focus();
                    return;
                }
                if (path.Length == 0) { HolyMessageBox.ShowWarning("Choose the program with Browse.", "Program", dialog); return; }
                if (System.IO.Path.IsPathRooted(path) && !System.IO.File.Exists(path))
                {
                    HolyMessageBox.ShowWarning("This file is not there:\n\n" + path, "Program", dialog);
                    return;
                }

                var p = isNew ? new MacroProgram() : (Find(all, existing.Name) ?? new MacroProgram());
                if (!all.Contains(p)) all.Add(p);
                p.Name = name;
                p.Path = path;
                p.Arguments = (argsBox.Text ?? string.Empty).Trim();
                try { Save(all); }
                catch (Exception ex)
                {
                    Log.Swallow(ex);
                    HolyMessageBox.ShowWarning("Could not save the program.\n\n" + ex.Message, "Program", dialog);
                    return;
                }
                result = name;
                dialog.DialogResult = true;
            };

            delete.Click += (s, e) =>
            {
                string name = existing.Name.Trim();
                if (!HolyMessageBox.ShowConfirm("Delete the program " + name + "?\n\nMacros with {RUN:" + name + "} will stop working.", "Program", HolyMsgType.Warning, dialog))
                    return;
                var all = Load();
                var p = Find(all, name);
                if (p != null) all.Remove(p);
                try { Save(all); }
                catch (Exception ex)
                {
                    Log.Swallow(ex);
                    HolyMessageBox.ShowWarning("Could not delete the program.\n\n" + ex.Message, "Program", dialog);
                    return;
                }
                dialog.DialogResult = false;
            };

            dialog.Content = grid;
            dialog.Loaded += (s, e) => { if (isNew) nameBox.Focus(); else argsBox.Focus(); };
            dialog.ShowDialog();
            return result;
        }
    }
}
