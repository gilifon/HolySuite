using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HolyParser;

namespace HolyLogger
{
    // EDIT MANY QSOs AT ONCE (his request, 2026-12-17). Opened from the Log Workshop's menu for a
    // selection of rows. Offered: the station's own side of the QSO, the contest, and (his list,
    // 2026-12-17) frequency, band, Holyland square, comment and notes. The other station's callsign,
    // date, time, mode and reports are one-per-contact and are never offered here.
    //
    // Frequency and band are kept honest together, as in a single-cell edit: a new frequency decides
    // the band; a new band alone is refused for QSOs whose frequency is in another band.
    //
    // This window only collects the answer. The caller (SearchWindow.GroupEdit) confirms, writes,
    // and puts one step on the Undo stack.
    internal class GroupEditWindow : Window
    {
        // One editable field: the QSO property, the label he sees, and how a typed value is cleaned.
        internal class Field
        {
            public string Prop;
            public string Label;
            public bool Upper = true;
            public bool AllowEmpty = true;
            public List<string> Current;     // the different values the selected QSOs hold now
            public bool Keep;                // "Update to" still shows "(stay as in current)"
            public TextBox Box;
        }

        private const string KeepText = "(stay as in current)";

        private readonly List<Field> _fields = new List<Field>
        {
            new Field { Prop = "MyCall",    Label = "My station callsign", AllowEmpty = false },
            new Field { Prop = "Operator",  Label = "Operator" },
            new Field { Prop = "MyLocator", Label = "My grid locator" },
            new Field { Prop = "STX",       Label = "My Holyland\nsquare" },
            new Field { Prop = "MyWwffRef", Label = "My WWFF park" },
            new Field { Prop = "ContestId", Label = "Contest" },
            new Field { Prop = "Freq",      Label = "Frequency MHz", AllowEmpty = false },
            new Field { Prop = "Band",      Label = "Band", AllowEmpty = false },
            new Field { Prop = "Comment",   Label = "Comment", Upper = false },
            new Field { Prop = "Notes",     Label = "Notes", Upper = false },
        };

        // What he chose: property -> new value. Filled only when he presses Change.
        public Dictionary<string, string> Result { get; private set; }

        private readonly List<QSO> _qsos;

        // TWO COLUMNS (his design, 2026-12-17): "Current" shows what the selected QSOs hold now,
        // "Update to" is what they will hold.
        //   * one value now   -> "Update to" starts with that value; change it to change all of them.
        //   * nothing now     -> "Update to" starts empty; type to fill all of them.
        //   * several values  -> "Update to" says (stay as in current) in grey. Clicking into it clears
        //     the words so he can type; leaving it empty brings the words back (nothing changes).
        // A field whose "Update to" still equals "Current" is not touched.
        public GroupEditWindow(List<QSO> qsos)
        {
            _qsos = qsos;
            int n = qsos.Count;

            Title = $"Edit {n:N0} QSOs";
            Width = 820;
            SizeToContent = SizeToContent.Height;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            SetResourceReference(BackgroundProperty, "WindowBg");
            WindowBounds.Attach(this, "GroupEdit");

            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            root.Children.Add(new TextBlock
            {
                Text = $"Type in \"Update to\" what all {n:N0} QSOs should have. A field you do not change stays as it is.",
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap
            });

            var grid = new Grid { Margin = new Thickness(0, 14, 0, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddHeader(grid, "Current", 1);
            AddHeader(grid, "Update to", 2);

            var prop = typeof(QSO);
            for (int i = 0; i < _fields.Count; i++)
            {
                var f = _fields[i];
                int row = i + 1;
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                var label = new TextBlock
                {
                    Text = f.Label,
                    FontSize = 16,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 4, 14, 4)
                };
                Grid.SetRow(label, row);
                Grid.SetColumn(label, 0);
                grid.Children.Add(label);

                f.Current = qsos.Select(q => ((prop.GetProperty(f.Prop).GetValue(q) as string) ?? string.Empty).Trim())
                                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                var current = new TextBox
                {
                    FontSize = 16,
                    Padding = new Thickness(4, 3, 4, 3),
                    Margin = new Thickness(0, 4, 10, 4),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    IsReadOnly = true,
                    IsTabStop = false,
                    Background = new SolidColorBrush(Color.FromRgb(0xEE, 0xEE, 0xEE)),
                    Text = f.Current.Count == 1 ? f.Current[0] : Sample(f.Current),
                    ToolTip = f.Current.Count == 1 ? null : Sample(f.Current, 30)
                };
                Grid.SetRow(current, row);
                Grid.SetColumn(current, 1);
                grid.Children.Add(current);

                f.Box = new TextBox
                {
                    FontSize = 16,
                    Padding = new Thickness(4, 3, 4, 3),
                    Margin = new Thickness(0, 4, 0, 4),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    CharacterCasing = f.Upper ? CharacterCasing.Upper : CharacterCasing.Normal
                };
                if (f.Current.Count == 1) f.Box.Text = f.Current[0];
                else SetKeep(f, true);

                var field = f;
                f.Box.TextChanged += (s, e) => ShowCheck(field);
                ShowCheck(field);   // a wrong value already in the log shows red from the start
                f.Box.GotKeyboardFocus += (s, e) => { if (field.Keep) SetKeep(field, false); };
                f.Box.LostKeyboardFocus += (s, e) =>
                {
                    if (field.Current.Count > 1 && string.IsNullOrWhiteSpace(field.Box.Text)) SetKeep(field, true);
                };
                Grid.SetRow(f.Box, row);
                Grid.SetColumn(f.Box, 2);
                grid.Children.Add(f.Box);
            }
            root.Children.Add(grid);

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 18, 0, 0)
            };
            // 36 high: at 32 the bottom of the "g" in Change was cut off.
            // White on green, the same green as Add (F1) and Send in the Spot window.
            var btnOk = new Button
            {
                Content = "Change", FontSize = 16, FontWeight = FontWeights.Bold, Height = 36, Width = 100, IsDefault = true,
                Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)),
                Foreground = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x1B, 0x5E, 0x20))
            };
            btnOk.Click += Ok_Click;
            var btnCancel = new Button { Content = "Cancel", FontSize = 16, Height = 36, Width = 100, IsCancel = true, Margin = new Thickness(10, 0, 0, 0) };
            buttons.Children.Add(btnOk);
            buttons.Children.Add(btnCancel);
            root.Children.Add(buttons);

            Content = root;
            Loaded += (s, e) => btnCancel.Focus();   // no box grabs focus, so no grey words vanish on open
        }

        private static void AddHeader(Grid grid, string text, int column)
        {
            var t = new TextBlock { Text = text, FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 2) };
            Grid.SetRow(t, 0);
            Grid.SetColumn(t, column);
            grid.Children.Add(t);
        }

        // LIVE CHECK while he types: a box that holds something wrong turns light red, and the tip says
        // why. Only for the fields with a fixed form: grid locator, Holyland square, frequency, band.
        private static readonly Brush BadBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xCD, 0xD2));

        private static void ShowCheck(Field f)
        {
            if (f.Box == null) return;
            string v = (f.Box.Text ?? string.Empty).Trim();
            string problem = (f.Keep || v.Length == 0) ? null : Problem(f.Prop, v.ToUpperInvariant());
            if (problem == null)
            {
                f.Box.ClearValue(Control.BackgroundProperty);
                f.Box.ToolTip = null;
            }
            else
            {
                f.Box.Background = BadBrush;
                f.Box.ToolTip = problem;
            }
        }

        // What is wrong with a value, in his words, or null when it is fine.
        private static string Problem(string prop, string v)
        {
            switch (prop)
            {
                case "MyLocator":
                    return MaidenheadLocator.IsValidLocator(v) ? null : "Not a grid locator. Example: KM72JB.";
                case "STX":
                    return MainWindow.IsHolylandSquare(v.Replace("-", string.Empty).Replace(" ", string.Empty))
                        ? null : "Not a Holyland square. Example: K07YZ.";
                case "Freq":
                {
                    string mhz = HolyLogParser.NormalizeFreqToMhz(v);
                    string band = mhz == null ? null : HolyLogParser.convertFreqToBand(mhz);
                    return string.IsNullOrWhiteSpace(band) ? "Not in a ham band. Type it in MHz, for example 7.025." : null;
                }
                case "Band":
                    return HolyLogParser.BandEdgesMhz.Any(b => string.Equals(b.Band, v, StringComparison.OrdinalIgnoreCase)
                                                            || string.Equals(b.Band, v + "M", StringComparison.OrdinalIgnoreCase))
                        ? null : "Not a band. Examples: 40M, 2M, 70CM.";
                default:
                    return null;
            }
        }

        private static void SetKeep(Field f, bool keep)
        {
            f.Keep = keep;
            f.Box.Text = keep ? KeepText : string.Empty;
            f.Box.FontStyle = keep ? FontStyles.Italic : FontStyles.Normal;
            if (keep) f.Box.Foreground = Brushes.Gray;
            else f.Box.ClearValue(Control.ForegroundProperty);
        }

        private static string Sample(List<string> values, int max = 5)
        {
            var shown = values.Select(v => v.Length == 0 ? "(empty)" : v).Take(max).ToList();
            string s = string.Join(", ", shown);
            if (values.Count > max) s += ", …";
            return s;
        }

        private void Ok_Click(object sender, RoutedEventArgs e)
        {
            var chosen = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in _fields)
            {
                if (f.Keep) continue;
                string v = (f.Box.Text ?? string.Empty).Trim();
                if (f.Upper) v = v.ToUpperInvariant();
                // Same as now: nothing to change.
                if (f.Current.Count == 1 && string.Equals(v, f.Current[0], StringComparison.OrdinalIgnoreCase)) continue;

                if (v.Length == 0 && !f.AllowEmpty)
                {
                    HolyMessageBox.ShowWarning(f.Label + " cannot be empty.", Title, this);
                    f.Box.Focus();
                    return;
                }

                if (f.Prop == "MyCall")
                {
                    // Kept as typed, /P and /M included: the stroke is real data on those QSOs.
                    if (!CallsignIdentity.LooksLikeCallsign(v)
                        && !HolyMessageBox.ShowConfirm("\"" + v + "\" is not shaped like a callsign.\n\nUse it anyway?",
                                                       Title, HolyMsgType.Warning, this))
                    {
                        f.Box.Focus();
                        return;
                    }
                }
                else if (f.Prop == "Operator" && v.Length > 0)
                {
                    if (!CallsignIdentity.LooksLikeCallsign(v)
                        && !HolyMessageBox.ShowConfirm("\"" + v + "\" is not shaped like a callsign.\n\nUse it anyway?",
                                                       Title, HolyMsgType.Warning, this))
                    {
                        f.Box.Focus();
                        return;
                    }
                }
                else if (f.Prop == "MyLocator" && v.Length > 0 && !MaidenheadLocator.IsValidLocator(v))
                {
                    HolyMessageBox.ShowWarning("\"" + v + "\" is not a locator. Example: KM72JB.", Title, this);
                    f.Box.Focus();
                    return;
                }

                else if (f.Prop == "STX" && v.Length > 0)
                {
                    v = v.Replace("-", string.Empty).Replace(" ", string.Empty);
                    if (!MainWindow.IsHolylandSquare(v))
                    {
                        HolyMessageBox.ShowWarning("\"" + v + "\" is not a Holyland square.\n\nMost likely a typing mistake. Example: K07YZ.", Title, this);
                        f.Box.Focus();
                        return;
                    }
                }
                else if (f.Prop == "Freq")
                {
                    string mhz = HolyLogParser.NormalizeFreqToMhz(v);
                    string band = mhz == null ? null : HolyLogParser.convertFreqToBand(mhz);
                    if (string.IsNullOrWhiteSpace(band))
                    {
                        HolyMessageBox.ShowWarning("\"" + v + "\" is not in a ham band.\n\nMost likely a typing mistake. Type it in MHz, for example 14.025.", Title, this);
                        f.Box.Focus();
                        return;
                    }
                    v = mhz;
                }
                else if (f.Prop == "Band")
                {
                    string known = HolyLogParser.BandEdgesMhz.Select(b => b.Band)
                                       .FirstOrDefault(b => string.Equals(b, v, StringComparison.OrdinalIgnoreCase)
                                                         || string.Equals(b, v + "M", StringComparison.OrdinalIgnoreCase));
                    if (known == null)
                    {
                        HolyMessageBox.ShowWarning("\"" + v + "\" is not a band.\n\nMost likely a typing mistake. Examples: 20M, 2M, 70CM.", Title, this);
                        f.Box.Focus();
                        return;
                    }
                    v = known;
                }

                chosen[f.Prop] = v;
            }

            // FREQUENCY AND BAND GO TOGETHER. TQSL refuses a QSO where they disagree.
            if (chosen.TryGetValue("Freq", out string newFreq))
            {
                string fromFreq = HolyLogParser.convertFreqToBand(newFreq);
                if (chosen.TryGetValue("Band", out string newBand)
                    && !string.Equals(newBand, fromFreq, StringComparison.OrdinalIgnoreCase))
                {
                    HolyMessageBox.ShowWarning(newFreq + " MHz is on " + fromFreq + ", not " + newBand + ".\n\n"
                        + "Most likely fix: untick Band. The frequency sets the band by itself.", Title, this);
                    return;
                }
                chosen["Band"] = fromFreq;   // the frequency decides the band
            }
            else if (chosen.TryGetValue("Band", out string onlyBand))
            {
                int clash = _qsos.Count(q =>
                {
                    string mhz = HolyLogParser.NormalizeFreqToMhz(q.Freq);
                    if (mhz == null) return false;   // no frequency: nothing to disagree with
                    string b = HolyLogParser.convertFreqToBand(mhz);
                    return !string.IsNullOrWhiteSpace(b) && !string.Equals(b, onlyBand, StringComparison.OrdinalIgnoreCase);
                });
                if (clash > 0)
                {
                    HolyMessageBox.ShowWarning($"{clash:N0} of these QSOs have a frequency on another band.\n\n"
                        + "Most likely fix: tick Frequency too and type the right frequency. The band then follows it.", Title, this);
                    return;
                }
            }

            if (chosen.Count == 0)
            {
                HolyMessageBox.ShowWarning("Nothing to change.\n\nMost likely fix: type a new value in \"Update to\".", Title, this);
                return;
            }

            Result = chosen;
            DialogResult = true;
        }

        internal static string LabelOf(string prop)
        {
            switch (prop)
            {
                case "MyCall":    return "My station callsign";
                case "Operator":  return "Operator";
                case "MyLocator": return "My grid locator";
                case "STX":       return "My Holyland square";
                case "Freq":      return "Frequency MHz";
                case "Band":      return "Band";
                case "Comment":   return "Comment";
                case "Notes":     return "Notes";
                case "MyWwffRef": return "My WWFF park";
                case "ContestId": return "Contest";
                default:          return prop;
            }
        }
    }
}
