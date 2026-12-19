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
    // The list of suggested callsigns under the DX callsign box.
    public partial class MainWindow
    {
        private void ToggleCallsignSuggestionsEnabled()
        {
            ApplyCallsignSuggestionsEnabled(!Properties.Settings.Default.CallsignSuggestionsEnabled);
        }

        // Single entry point for setting the suggestions on/off state, used by F4, the Suggest
        // toggle button, and the plain checkbox beside it - two ways to turn on the same thing, so
        // this is the one place that owns what "on" means. Persists the state, keeps both controls'
        // look in sync, and applies it immediately: closing the dropdown when off, or re-showing it
        // for the current callsign text when turning back on.
        private void ApplyCallsignSuggestionsEnabled(bool enabled)
        {
            Properties.Settings.Default.CallsignSuggestionsEnabled = enabled;
            Properties.Settings.Default.Save();

            // Reflect on both controls (no-op / no recursion: Click isn't raised by code, so setting
            // IsChecked here does not loop back into either control's own Click handler).
            if (BtnSuggestToggle != null && (BtnSuggestToggle.IsChecked == true) != enabled)
                BtnSuggestToggle.IsChecked = enabled;
            if (CB_SuggestToggle != null && (CB_SuggestToggle.IsChecked == true) != enabled)
                CB_SuggestToggle.IsChecked = enabled;

            if (!enabled)
            {
                if (CallsignSuggestionsPopup != null)
                    CallsignSuggestionsPopup.IsOpen = false;
                if (LB_DXCallsignSuggestions != null)
                    LB_DXCallsignSuggestions.ItemsSource = null;
            }
            else if (TB_DXCallsign != null && TB_DXCallsign.IsKeyboardFocusWithin
                     && !string.IsNullOrWhiteSpace(TB_DXCallsign.Text))
            {
                UpdateCallsignSuggestions();
            }

            Status = enabled ? "Callsign suggestions: On (F4)" : "Callsign suggestions: Off (F4)";
        }

        // THE LIST NEVER TAKES THE CLICK (4Z1KD, 2026-12-13: the X of the QRZ photo closed it only at the
        // second press). It used to be StaysOpen="False": WPF then holds the mouse while the list is open,
        // so the first click anywhere in HolyLogger - another window's X too - only closed the list. Now it
        // holds nothing, and these close it, with the click going on to what was clicked.
        private void CloseCallsignSuggestionsOnClickElsewhere()
        {
            PreviewMouseDown += (s, e) =>
            {
                if (CallsignSuggestionsPopup.IsOpen && !LB_DXCallsignSuggestions.IsMouseOver)
                    CallsignSuggestionsPopup.IsOpen = false;
            };
            Deactivated += (s, e) => CallsignSuggestionsPopup.IsOpen = false;
            LocationChanged += (s, e) => CallsignSuggestionsPopup.IsOpen = false;
            SizeChanged += (s, e) => CallsignSuggestionsPopup.IsOpen = false;
        }

        private void BtnSuggestToggle_Click(object sender, RoutedEventArgs e)
        {
            // The ToggleButton has already flipped IsChecked by the time Click fires.
            ApplyCallsignSuggestionsEnabled(BtnSuggestToggle.IsChecked == true);
        }

        private void CB_SuggestToggle_Click(object sender, RoutedEventArgs e)
        {
            // Same idea, the other control: the CheckBox has already flipped IsChecked by the time
            // Click fires.
            ApplyCallsignSuggestionsEnabled(CB_SuggestToggle.IsChecked == true);
        }

        private void UpdateCallsignSuggestions()
        {
            // The user can switch the suggestions dropdown off/on with F4 (state persists). When it's
            // off, keep the popup closed regardless of typing.
            if (!Properties.Settings.Default.CallsignSuggestionsEnabled)
            {
                CallsignSuggestionsPopup.IsOpen = false;
                LB_DXCallsignSuggestions.ItemsSource = null;
                return;
            }

            string pattern = (TB_DXCallsign.Text ?? string.Empty).Trim().ToUpperInvariant();

            // Rule: no search until at least 2 characters are typed.
            if (pattern.Length < 2)
            {
                CallsignSuggestionsPopup.IsOpen = false;
                LB_DXCallsignSuggestions.ItemsSource = null;
                TB_DXCallsign.ToolTip = null;
                return;
            }

            var matches = new List<CallsignSuggestionItem>(maxCallsignSuggestions);
            var slashMatches = new List<CallsignSuggestionItem>();

            // '?' is a single-character wildcard that must match exactly one character at that position.
            // Literal characters must match the same position. Anything after the pattern is allowed.
            // With no '?' the pattern behaves as a plain prefix search.
            //
            // EXCEPT ONE '?' AT THE START: that one stands for any number of characters, so ?SL finds 4Z5SL
            // (his wish, 2026-12-19). Two or more at the start still count one each: ???SL.
            int firstWildcard = pattern.IndexOf('?');
            bool hasWildcard = firstWildcard >= 0;

            // Use the literal prefix (characters before the first '?') to jump into the sorted index quickly.
            string literalPrefix = hasWildcard ? pattern.Substring(0, firstWildcard) : pattern;

            bool anyStart = pattern[0] == '?' && pattern[1] != '?';
            if (anyStart)
            {
                string part = pattern.Substring(1);
                foreach (string call in callsignIndex.WithPartInside(part, maxCallsignSuggestions))
                    matches.Add(BuildAnyStartSuggestionItem(call, part));
            }

            int start = anyStart ? callsignIndex.Count : 0;   // the list is full already: no second search
            if (literalPrefix.Length > 0)
            {
                int index = callsignIndex.BinarySearch(literalPrefix);
                if (index < 0) index = ~index;
                start = index;
            }

            for (int i = start; i < callsignIndex.Count; i++)
            {
                string call = callsignIndex[i];

                if (literalPrefix.Length > 0)
                {
                    // Past the literal-prefix block: nothing else can match.
                    if (!call.StartsWith(literalPrefix, StringComparison.Ordinal)) break;
                }
                else if (matches.Count >= maxCallsignSuggestions && slashMatches.Count >= maxCallsignSuggestions)
                {
                    // No literal prefix to bound the scan (e.g. "?E"): stop once both lists are full.
                    break;
                }

                if (hasWildcard && !MatchesPositionalPattern(call, pattern)) continue;

                int matchLength = hasWildcard ? pattern.Length : literalPrefix.Length;
                if (call.Contains('/'))
                {
                    if (slashMatches.Count < maxCallsignSuggestions)
                        slashMatches.Add(BuildSuggestionItem(call, pattern, hasWildcard, matchLength));
                }
                else if (matches.Count < maxCallsignSuggestions)
                    matches.Add(BuildSuggestionItem(call, pattern, hasWildcard, matchLength));

                // Early exit if we have enough matches
                if (literalPrefix.Length > 0 && matches.Count >= maxCallsignSuggestions)
                    break;
            }

            // Fill remaining slots with slash matches (non-slash callsigns are shown first).
            int remaining = maxCallsignSuggestions - matches.Count;
            if (remaining > 0)
                matches.AddRange(slashMatches.Take(remaining));

            // Show suggestions to the right of the DX callsign textbox, same vertical level.
            Point dxCallPosition = TB_DXCallsign.TranslatePoint(new Point(0, 0), this);
            CallsignSuggestionsPopup.PlacementTarget = this;
            CallsignSuggestionsPopup.Placement = PlacementMode.Relative;
            CallsignSuggestionsPopup.HorizontalOffset = dxCallPosition.X + TB_DXCallsign.ActualWidth - 8;
            CallsignSuggestionsPopup.VerticalOffset = dxCallPosition.Y;

            LB_DXCallsignSuggestions.ItemsSource = matches;
            LB_DXCallsignSuggestions.SelectedIndex = matches.Count > 0 ? 0 : -1;
            _suggestionPickedByUser = false;   // the first line is lit, but he has not chosen it

            // ONE SWITCH FOR THE DROPDOWN, and it is the Suggest button on the main window. There used
            // to be a second in Options doing the same job, so a man could turn it on at the button and
            // have nothing happen because the other one was off.
            //
            // Not while another window has the keyboard: nothing would close it again.
            CallsignSuggestionsPopup.IsOpen = matches.Count > 0 && IsActive && Properties.Settings.Default.CallsignSuggestionsEnabled;

            if (!Properties.Settings.Default.CallsignSuggestionsEnabled && hasWildcard)
            {
                var tt = new ToolTip
                {
                    Content = "Autocomplete dropdown is disabled.\nEnable it in Tools ? Options ? User Interface\n? \"Show callsign autocomplete dropdown\"",
                    PlacementTarget = TB_DXCallsign,
                    Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                    IsOpen = true,
                    StaysOpen = false
                };
                TB_DXCallsign.ToolTip = tt;
            }
            else
            {
                TB_DXCallsign.ToolTip = null;
            }
        }

        // Positional match: each '?' matches any single character, every other character must match the
        // same position in the callsign, and anything after the pattern is allowed.
        private static bool MatchesPositionalPattern(string call, string pattern)
        {
            if (call.Length < pattern.Length) return false;
            for (int j = 0; j < pattern.Length; j++)
            {
                char pc = pattern[j];
                if (pc != '?' && pc != call[j]) return false;
            }
            return true;
        }

        // Has he moved to a line of the list himself (arrow keys, the mouse)? Only then does Enter take
        // that line. The first line is lit on its own as the list fills, and Enter used to take it
        // too: after a whole callsign was typed the first Enter only closed the list (or swapped the
        // call for the first line) and a second Enter was needed to log (his report, 2026-12-07).
        private bool _suggestionPickedByUser;

        private bool SelectedSuggestionIsAlreadyTyped()
        {
            string selected = (LB_DXCallsignSuggestions.SelectedItem as CallsignSuggestionItem)?.FullCallsign;
            return string.Equals((selected ?? string.Empty).Trim(), (TB_DXCallsign.Text ?? string.Empty).Trim(),
                                 StringComparison.OrdinalIgnoreCase);
        }

        private void ApplySelectedCallsignSuggestion()
        {
            string selected = (LB_DXCallsignSuggestions.SelectedItem as CallsignSuggestionItem)?.FullCallsign;
            if (string.IsNullOrWhiteSpace(selected)) return;

            isApplyingSuggestion = true;
            TB_DXCallsign.Text = selected;
            TB_DXCallsign.CaretIndex = TB_DXCallsign.Text.Length;
            isApplyingSuggestion = false;
            CallsignSuggestionsPopup.IsOpen = false;
        }

        private void LB_DXCallsignSuggestions_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            var item = ItemsControl.ContainerFromElement(LB_DXCallsignSuggestions, source) as ListBoxItem;
            if (item?.DataContext is CallsignSuggestionItem clicked)
            {
                LB_DXCallsignSuggestions.SelectedItem = clicked;
                ApplySelectedCallsignSuggestion();
                e.Handled = true;
            }
        }

        private void LB_DXCallsignSuggestions_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            // WPF raises synthetic MouseMove events when the item under a stationary cursor changes
            // (e.g. the list re-populates after deleting '?', or the keyboard scrolls the list).
            // Only let the mouse take control when the cursor physically moved.
            Point pos = e.GetPosition(LB_DXCallsignSuggestions);
            // The first event only notes where the mouse is: a list that opens under a resting mouse
            // raises one too, and that is not him choosing a line.
            bool moved = lastCallsignSuggestionMousePos.HasValue && lastCallsignSuggestionMousePos.Value != pos;
            lastCallsignSuggestionMousePos = pos;
            if (!moved) return;

            var source = e.OriginalSource as DependencyObject;
            var item = ItemsControl.ContainerFromElement(LB_DXCallsignSuggestions, source) as ListBoxItem;
            if (item?.DataContext is CallsignSuggestionItem hovered)
            {
                // Mouse hover only highlights; do not auto-fill the textbox
                if (!Equals(LB_DXCallsignSuggestions.SelectedItem, hovered))
                    LB_DXCallsignSuggestions.SelectedItem = hovered;

                // Outside the test above: the first line is already lit when the list opens, so the
                // mouse on it changes nothing - and Enter then logged the text as typed, '?' and all
                // (his report, 2026-12-19).
                _suggestionPickedByUser = true;
            }
        }

        private void LB_DXCallsignSuggestions_MouseLeave(object sender, MouseEventArgs e)
        {
            // Keep the last highlighted row selected.
            lastCallsignSuggestionMousePos = null;
        }

        private void LB_DXCallsignSuggestions_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ApplySelectedCallsignSuggestion();
        }

        private class CallsignSuggestionItem
        {
            // Legacy properties for backward compatibility with non-wildcard searches
            public string Before { get; set; }
            public string Match { get; set; }
            public string After { get; set; }

            // New properties for wildcard-aware display
            public List<CallsignSegment> Segments { get; set; }
            public string FullCallsign => Before + Match + After;
        }

        private class CallsignSegment
        {
            public string Text { get; set; }
            public string Color { get; set; }  // "Normal", "Green", "Red"
            public bool IsBold { get; set; }
        }

        // "?SL": what the '?' stood for is red, the part he typed is green, the rest is plain - the same
        // colours as below.
        private CallsignSuggestionItem BuildAnyStartSuggestionItem(string callsign, string part)
        {
            int at = Math.Max(0, CallsignIndex.PartPosition(callsign, part));
            var item = new CallsignSuggestionItem
            {
                Before = callsign.Substring(0, at),
                Match = callsign.Substring(at, part.Length),
                After = callsign.Substring(at + part.Length),
                Segments = new List<CallsignSegment>()
            };

            item.Segments.Add(new CallsignSegment { Text = item.Before, Color = "Red", IsBold = true });
            for (int i = 0; i < part.Length; i++)
                item.Segments.Add(new CallsignSegment
                {
                    Text = item.Match[i].ToString(), Color = part[i] == '?' ? "Red" : "Green", IsBold = true
                });
            if (item.After.Length > 0)
                item.Segments.Add(new CallsignSegment { Text = item.After, Color = "Normal", IsBold = false });
            return item;
        }

        private CallsignSuggestionItem BuildSuggestionItem(string callsign, string pattern, bool hasWildcard, int matchLength)
        {
            var item = new CallsignSuggestionItem
            {
                Before = string.Empty,
                Match = callsign.Length >= matchLength ? callsign.Substring(0, matchLength) : callsign,
                After = callsign.Length > matchLength ? callsign.Substring(matchLength) : string.Empty,
                Segments = new List<CallsignSegment>()
            };

            if (!hasWildcard)
            {
                // No wildcards: simple green prefix match
                item.Segments.Add(new CallsignSegment { Text = item.Match, Color = "Green", IsBold = true });
                if (!string.IsNullOrEmpty(item.After))
                    item.Segments.Add(new CallsignSegment { Text = item.After, Color = "Normal", IsBold = false });
            }
            else
            {
                // Wildcards: color wildcard positions red, literal matches green
                for (int i = 0; i < pattern.Length && i < callsign.Length; i++)
                {
                    char patternChar = pattern[i];
                    char callsignChar = callsign[i];

                    if (patternChar == '?')
                    {
                        // Wildcard position: red
                        item.Segments.Add(new CallsignSegment 
                        { 
                            Text = callsignChar.ToString(), 
                            Color = "Red", 
                            IsBold = true 
                        });
                    }
                    else
                    {
                        // Literal match: green
                        item.Segments.Add(new CallsignSegment 
                        { 
                            Text = callsignChar.ToString(), 
                            Color = "Green", 
                            IsBold = true 
                        });
                    }
                }

                // Add remainder (after pattern) in normal color
                if (callsign.Length > pattern.Length)
                {
                    item.Segments.Add(new CallsignSegment 
                    { 
                        Text = callsign.Substring(pattern.Length), 
                        Color = "Normal", 
                        IsBold = false 
                    });
                }
            }

            return item;
        }


        private int NormalizeCallsignSuggestionRows(int rows)
        {
            if (rows <= 0) return DefaultCallsignSuggestionRows;
            return Math.Max(MinCallsignSuggestionRows, Math.Min(MaxCallsignSuggestionRows, rows));
        }

        private void ApplyCallsignSuggestionRowsSetting()
        {
            int rows = NormalizeCallsignSuggestionRows(Properties.Settings.Default.CallsignSuggestionRows);

            // The setting controls only how many rows are visible at once. The result list itself
            // always collects up to MaxCallsignSuggestionResults so the user can scroll the full list.
            maxCallsignSuggestions = MaxCallsignSuggestionResults;
            LB_DXCallsignSuggestions.MaxHeight = rows * CallsignSuggestionRowHeight;
        }
    }
}
