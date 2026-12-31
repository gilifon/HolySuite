using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows.Controls;

namespace HolyLogger
{
    /// <summary>
    /// The worked-before line of the main window: every band in SSB, CW and DIGI, ticked when this
    /// station was worked there.
    /// </summary>
    public partial class MatrixControl : UserControl
    {
        /// <summary>One band of one mode.</summary>
        public sealed class Cell : INotifyPropertyChanged
        {
            private bool _worked, _confirmed, _paper;

            public string Band { get; set; }
            public bool IsSatellite { get { return Band == Satellite; } }

            // "40M" -> "40", but "70CM" -> "70cm": without its unit it would read as 70 meters.
            public string Label
            {
                get { return Band.EndsWith("CM", StringComparison.Ordinal) ? Band.ToLowerInvariant() : Band.TrimEnd('M'); }
            }

            public bool Worked
            {
                get { return _worked; }
                set
                {
                    if (_worked == value) return;
                    _worked = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Worked"));
                }
            }

            /// <summary>Worked, and at least one of the QSOs there is confirmed: yellow behind the tick.</summary>
            public bool Confirmed
            {
                get { return _confirmed; }
                set
                {
                    if (_confirmed == value) return;
                    _confirmed = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Confirmed"));
                }
            }

            /// <summary>Worked, and there is a paper card: white with a black frame, like a card (his design, 2026-12-31).</summary>
            public bool Paper
            {
                get { return _paper; }
                set
                {
                    if (_paper == value) return;
                    _paper = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Paper"));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;
        }

        /// <summary>One mode on the line, with its bands.</summary>
        public sealed class ModeSection : INotifyPropertyChanged
        {
            private System.Windows.Visibility _visibility;

            /// <summary>Hidden when only the current mode is shown and this is not it.</summary>
            public System.Windows.Visibility Visibility
            {
                get { return _visibility; }
                set
                {
                    if (_visibility == value) return;
                    _visibility = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Visibility"));
                }
            }

            public event PropertyChangedEventHandler PropertyChanged;

            public Mode Mode { get; set; }
            public string Name { get { return Mode.ToString(); } }
            public List<Cell> Cells { get; set; }

            /// <summary>The mode's colour, as in the cluster and the log.</summary>
            public System.Windows.Media.Brush Frame { get { return MainWindow.ModeBrushOf(Name); } }
        }

        /// <summary>Stands in the place of a band for a QSO through a satellite; drawn as the dish.</summary>
        internal const string Satellite = "SAT";

        internal static readonly string[] Bands =
            { Satellite, "70CM", "2M", "4M", "6M", "10M", "12M", "15M", "17M", "20M", "30M", "40M", "60M", "80M", "160M" };

        private readonly List<ModeSection> _sections = NewSections();

        public MatrixControl()
        {
            InitializeComponent();
            IC_Modes.ItemsSource = _sections;

            // The frames follow the colour scheme. Only while on screen: ThemeChanged is static and would
            // keep a closed window alive.
            Action recolour = () => IC_Modes.Items.Refresh();
            Loaded += (s, e) => { ThemeManager.ThemeChanged -= recolour; ThemeManager.ThemeChanged += recolour; };
            Unloaded += (s, e) => ThemeManager.ThemeChanged -= recolour;
        }

        internal static List<ModeSection> NewSections()
        {
            return new[] { Mode.SSB, Mode.CW, Mode.DIGI }
                .Select(m => new ModeSection { Mode = m, Cells = Bands.Select(b => new Cell { Band = b }).ToList() })
                .ToList();
        }

        /// <summary>
        /// Where this QSO goes on the line: its band, or the dish when it went through a satellite. A 13 cm
        /// QSO with no propagation mode is QO-100, exactly as the ADIF upload says it (Services).
        /// </summary>
        internal static string PlaceOf(string band, string propMode, string satName)
        {
            string prop = (propMode ?? "").Trim();
            if (prop.Length > 0) return prop.Equals("SAT", StringComparison.OrdinalIgnoreCase) ? Satellite : band;
            bool satellite = !string.IsNullOrWhiteSpace(satName)
                             || string.Equals((band ?? "").Trim(), "13CM", StringComparison.OrdinalIgnoreCase);
            return satellite ? Satellite : band;
        }

        public void ClearMatrix()
        {
            foreach (var section in _sections)
                foreach (var cell in section.Cells) cell.Worked = cell.Confirmed = cell.Paper = false;
        }

        /// <summary>Shows one mode only, or all of them with null. The ticks of a hidden mode are kept.</summary>
        public void ShowOnly(Mode? mode)
        {
            ShowOnly(_sections, mode);
        }

        internal static void ShowOnly(List<ModeSection> sections, Mode? mode)
        {
            foreach (var section in sections)
                section.Visibility = mode == null || section.Mode == mode.Value
                    ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        }

        public void SetMatrix(Mode mode, string band, bool confirmed, bool paper = false)
        {
            Tick(_sections, mode, band, confirmed, paper);
        }

        // A band that is not on the line (23 cm, 630 m) has no cell to tick, and is passed over.
        internal static void Tick(List<ModeSection> sections, Mode mode, string band, bool confirmed = false, bool paper = false)
        {
            string b = (band ?? "").Trim();
            var cell = sections.First(s => s.Mode == mode).Cells
                .FirstOrDefault(c => string.Equals(c.Band, b, StringComparison.OrdinalIgnoreCase));
            if (cell == null) return;
            cell.Worked = true;
            if (confirmed) cell.Confirmed = true;   // never taken back by an unconfirmed QSO after it
            if (paper) cell.Paper = true;
        }
    }
}
