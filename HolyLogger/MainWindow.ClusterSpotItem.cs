using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Collections.ObjectModel;
using System.ComponentModel;
using Microsoft.Win32;
using System.Collections.Specialized;
using System.Threading;
using System.Net;
using System.Xml.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using DXCCManager;
using HolyParser;
using System.Diagnostics;
using System.Net.Cache;
using System.Globalization;
using Blue.Windows;
using System.Windows.Media.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using System.Windows.Documents;
using System.Net.NetworkInformation;
using System.Windows.Media;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Windows.Controls.Primitives;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Text.RegularExpressions;
using System.Data.SQLite;

namespace HolyLogger
{
    // One row of the cluster list, and the blink of the new-country counter.
    public partial class MainWindow
    {
        private sealed class ClusterSpotViewItem : INotifyPropertyChanged
        {
            public long UnixTime { get; set; }
            public string TimeUtc { get; set; }

            // The parsed MHz value is cached when FreqText is set: FreqMhz is the Live Scale sort key
            // AND is read per row on every scroll tick, so parsing the string on each access burned
            // CPU exactly where smooth knob-tracking needs it most.
            private string _freqText;
            private double _freqMhz;
            public string FreqText
            {
                get => _freqText;
                set
                {
                    _freqText = value;
                    if (double.TryParse((value ?? string.Empty).Trim(),
                                        System.Globalization.NumberStyles.Float,
                                        System.Globalization.CultureInfo.InvariantCulture, out double v) && v > 0)
                        _freqMhz = v >= 1000 ? v / 1000.0 : v;
                    else
                        _freqMhz = 0;
                }
            }
            public string FreqDisplayText { get; set; }
            public string BandText { get; set; }
            public string Mode { get; set; }
            public string DXCallsign { get; set; }
            public string SpotterCallsign { get; set; }
            public string Comment { get; set; }
            // "telnet" | "pota" | "sota" | "wwff" - see the Spot Source frame in Cluster Settings.
            public string SpotSource { get; set; }
            public string Locator { get; set; }
            public double? DxLat { get; set; }
            public double? DxLon { get; set; }
            public double? SpotterLat { get; set; }
            public double? SpotterLon { get; set; }
            public string Country { get; set; }
            // The ARRL entity number, 0 when the callsign belongs to no entity.
            public int DxccCode { get; set; }
            // WHY THIS SPOT IS AN ALERT (user, 2026-12-13): one line per reason, as ClusterAlertReason
            // words them, and the certificates that need it. Null when it is no alert. Shown when the
            // entity name is pointed at.
            private string _entityAlertTip;
            public string EntityAlertTip
            {
                get => _neededFor == null ? _entityAlertTip
                     : _entityAlertTip == null ? NeededForTip
                     : _entityAlertTip + Environment.NewLine + NeededForTip;
                set
                {
                    if (_entityAlertTip == value) return;
                    _entityAlertTip = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EntityAlertTip)));
                }
            }
            public string FlagPath { get; set; }
            // Both say so when they change, so a saved QSO repaints only its own station's rows and the
            // table can stay as it is (user, 2026-12-13).
            private bool _isInLog;
            public bool IsInLog
            {
                get => _isInLog;
                set
                {
                    if (_isInLog == value) return;
                    _isInLog = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsInLog)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXForeground)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXStarVisibility)));
                }
            }
            // In the log, but never on this spot's band or never in its mode: a small red star after
            // the callsign, like the mark on a must-fill field (his idea, 2026-12-11).
            private bool _isNewBandOrMode;
            public bool IsNewBandOrMode
            {
                get => _isNewBandOrMode;
                set
                {
                    if (_isNewBandOrMode == value) return;
                    _isNewBandOrMode = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNewBandOrMode)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXStarVisibility)));
                }
            }
            public Visibility DXStarVisibility => IsInLog && IsNewBandOrMode ? Visibility.Visible : Visibility.Collapsed;
            public string SpotKey { get; set; }

            // The USA state, "TX", written after the callsign as "K5ABC (TX)" (his request, 2026-12-14).
            // Empty for any other entity, and until QRZ.com has answered. DXCallsign stays the bare callsign:
            // the log, the radio and the sorting use it.
            private string _usaState = string.Empty;
            public string UsaState
            {
                get => _usaState;
                set
                {
                    value = value ?? string.Empty;
                    if (_usaState == value) return;
                    _usaState = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsaState)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UsaStateText)));
                }
            }
            public string UsaStateText => _usaState.Length == 0 ? string.Empty : " (" + _usaState + ")";

            public Brush ModeForeground
            {
                get
                {
                    string mode = (Mode ?? string.Empty).Trim().ToUpperInvariant();
                    if (mode == "CW")
                    {
                        return Brushes.Red;
                    }

                    if (mode == "SSB")
                    {
                        return ThemeManager.Brush("AccentBrush"); // readable blue in both themes
                    }

                    return ThemeManager.Brush("TextBrush");
                }
            }

            public FontWeight ModeFontWeight
            {
                get
                {
                    string mode = (Mode ?? string.Empty).Trim().ToUpperInvariant();
                    if (mode == "CW" || mode == "SSB")
                    {
                        return FontWeights.Bold;
                    }

                    return FontWeights.Normal;
                }
            }

            public Brush FreqForeground
            {
                get
                {
                    try
                    {
                        string bandText = (BandText ?? string.Empty).Trim();
                        if (string.IsNullOrWhiteSpace(bandText))
                            return ThemeManager.Brush("TextBrush");

                        // Resolve through the same band-color source as the band checkboxes and the
                        // map spot dots (defaults + user customizations, normalized band key) so the
                        // Freq color always matches the band selection checkbox exactly.
                        return GetBandBrush(bandText);
                    }
                    catch
                    {
                        return ThemeManager.Brush("TextBrush");
                    }
                }
            }

            private bool _isNeededCountry;
            public bool IsNeededCountry
            {
                get => _isNeededCountry;
                set
                {
                    if (_isNeededCountry != value)
                    {
                        _isNeededCountry = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNeededCountry)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXFontWeight)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXForeground)));
                    }
                }
            }

            // Worked, but not yet confirmed on LoTW — drives the cluster's "Unconfirmed" legend counter.
            public bool IsUnconfirmedCountry { get; set; }

            private bool _isAlertCallsign;
            // On the Alerts watch list (the bell under "Latest"): a callsign the operator typed in
            // himself, or a mode he ticked under "Mode alert". Such a spot is sorted to the top of the table, framed in purple, and rings on
            // arrival — and it is shown even on a band or mode the table is filtering out.
            public bool IsAlertCallsign
            {
                get => _isAlertCallsign;
                set
                {
                    if (_isAlertCallsign != value)
                    {
                        _isAlertCallsign = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAlertCallsign)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBorderBrush)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBorderThickness)));
                    }
                }
            }

            // The frame around a watch-list row: a vivid purple, the same in every scheme like the blue
            // table frame - it is a mark on the spot, not part of the colour scheme. The row itself is
            // NOT tinted (user, 2026-09-03): the frame alone does the marking.
            static readonly Brush AlertRowBorderBrush = MakeFrozenBrush(Color.FromRgb(0xAA, 0x00, 0xFF));

            static Brush MakeFrozenBrush(Color c)
            {
                var b = new SolidColorBrush(c);
                b.Freeze();
                return b;
            }

            public Brush RowBorderBrush => IsAlertCallsign ? AlertRowBorderBrush : Brushes.Transparent;
            public Thickness RowBorderThickness => IsAlertCallsign ? new Thickness(2) : new Thickness(0);

            // A DXPEDITION, as the feed itself says (its "is_dxpedition" flag). HolyCluster puts a
            // yellow frame round the callsign of such a spot and so do we - it is a fact about the
            // station, shown whether or not DXpeditions are being alerted on.
            public bool IsDxpedition { get; set; }

            static readonly Brush DxpeditionBorderBrush = MakeFrozenBrush(Color.FromRgb(0xFF, 0xC1, 0x07));

            // NEEDED FOR A CERTIFICATE the operator ticked "Alert me in the cluster" on (his idea,
            // 2026-12-08): the certificates' names, or null. A GREEN frame round the callsign - the
            // cluster window is often too narrow to show a comment - and the names when pointed at.
            // It wins the frame over the DXpedition yellow: it is about HIS awards.
            private string _neededFor;
            public string NeededFor
            {
                get => _neededFor;
                set
                {
                    if (_neededFor == value) return;
                    _neededFor = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NeededFor)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NeededForTip)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EntityAlertTip)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DxpeditionBrush)));
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DxpeditionThickness)));
                }
            }
            public string NeededForTip => _neededFor == null ? null : "Needed for " + _neededFor;

            static readonly Brush NeededForBorderBrush = MakeFrozenBrush(Color.FromRgb(0x1E, 0xB0, 0x3C));

            // The frame round the callsign: green when a ticked certificate needs it, else yellow for a
            // DXpedition. (The names stay as they were: the cell binds to them.)
            public Brush DxpeditionBrush => _neededFor != null ? NeededForBorderBrush : IsDxpedition ? DxpeditionBorderBrush : Brushes.Transparent;
            public Thickness DxpeditionThickness => _neededFor != null || IsDxpedition ? new Thickness(2) : new Thickness(0);

            private bool _isOnFrequency;
            public bool IsOnFrequency
            {
                get => _isOnFrequency;
                set
                {
                    if (_isOnFrequency != value)
                    {
                        _isOnFrequency = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOnFrequency)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBackground)));
                    }
                }
            }

            private bool _isMyCallsign;
            public bool IsMyCallsign
            {
                get => _isMyCallsign;
                set
                {
                    if (_isMyCallsign != value)
                    {
                        _isMyCallsign = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMyCallsign)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXForeground)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXBackground)));
                    }
                }
            }

            public FontWeight DXFontWeight => FontWeights.Bold;
            public Brush DXForeground
            {
                get
                {
                    if (IsMyCallsign)
                        return Brushes.White;
                    if (IsNeededCountry)
                        return Brushes.Red;
                    if (IsUnconfirmedCountry)
                        return new SolidColorBrush(Color.FromRgb(0xFF, 0x8C, 0x00)); // amber: worked, not confirmed on LoTW
                    if (IsInLog)
                        return new SolidColorBrush(Color.FromRgb(0x00, 0x7A, 0xCC)); // Bold blue (not too dark)
                    return ThemeManager.Brush("TextBrush"); // normal: theme text (black light / light dark)
                }
            }

            public Brush DXBackground
            {
                get
                {
                    if (IsMyCallsign)
                    {
                        return new SolidColorBrush(Color.FromRgb(0x00, 0x33, 0x99));
                    }
                    if (IsLotwUser && Properties.Settings.Default.ClusterShowLotw)
                    {
                        return ThemeManager.Brush("RowLotwBg"); // LoTW user: mark only the callsign cell (yellow)
                    }

                    return Brushes.Transparent;
                }
            }

            private bool _isMapHovered;
            // Set true while the user hovers this station's dot on the map, so the row is shown
            // with a blue background.
            public bool IsMapHovered
            {
                get => _isMapHovered;
                set
                {
                    if (_isMapHovered != value)
                    {
                        _isMapHovered = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsMapHovered)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBackground)));
                    }
                }
            }

            private bool _isLotwUser;
            // True when this spot's DX callsign is a Logbook of The World (LoTW) uploader, so the DX
            // callsign cell gets a yellow background. Set once when the spot is built (see the spot list).
            public bool IsLotwUser
            {
                get => _isLotwUser;
                set
                {
                    if (_isLotwUser != value)
                    {
                        _isLotwUser = value;
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsLotwUser)));
                        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DXBackground)));
                    }
                }
            }

            public Brush RowBackground
            {
                get
                {
                    if (IsMapHovered)
                    {
                        return ThemeManager.Brush("RowHoverBg"); // blue highlight (map hover), theme-aware
                    }
                    if (IsOnFrequency)
                    {
                        return ThemeManager.Brush("RowOnFreqBg"); // on-frequency green, theme-aware
                    }
                    return Brushes.Transparent; // normal: shows the grid's themed background
                }
            }

            // Numeric frequency in MHz, parsed from FreqText (the cluster sends kHz when the value is
            // >= 1000, otherwise MHz). Used by the Live Scale feature to sort the list and to position the
            // current-frequency scale. 0 when FreqText can't be parsed.
            public double FreqMhz => _freqMhz;   // cached by the FreqText setter

            public event PropertyChangedEventHandler PropertyChanged;
        }

        private void StartNewCountryBlink()
        {
            if (_clusterNewCountryBlinkTimer == null)
            {
                _clusterNewCountryBlinkTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _clusterNewCountryBlinkTimer.Tick += (s, e) =>
                {
                    if (clusterNewCountryCountText == null || DateTime.UtcNow >= _clusterNewCountryBlinkStopTime)
                    {
                        _clusterNewCountryBlinkTimer.Stop();
                        if (clusterNewCountryCountText != null)
                            clusterNewCountryCountText.Opacity = 1.0;
                        return;
                    }
                    _clusterNewCountryBlinkOn = !_clusterNewCountryBlinkOn;
                    clusterNewCountryCountText.Opacity = _clusterNewCountryBlinkOn ? 1.0 : 0.0;
                };
            }
            _clusterNewCountryBlinkStopTime = DateTime.UtcNow.AddSeconds(10);
            _clusterNewCountryBlinkOn = true;
            if (clusterNewCountryCountText != null)
                clusterNewCountryCountText.Opacity = 1.0;
            _clusterNewCountryBlinkTimer.Stop();
            _clusterNewCountryBlinkTimer.Start();
        }
    }
}
