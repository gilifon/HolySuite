using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HolyParser;

namespace HolyLogger
{
    // ACTIVITY PROGRAM REFERENCES on the main form.
    //
    // Four programs have a box each because ADIF gives them a field each; every other program -
    // castles, mills, lighthouses, and whatever is founded next year - goes through the Other button
    // into the standard SIG / SIG_INFO pair. That split is the whole design: the list of programs
    // has no end, so only the four the standard names are allowed to take up screen space.
    public partial class MainWindow
    {
        // What each program's reference has to look like, straight out of the ADIF data types.
        // Anchored and upper-case only: every box on the row is CharacterCasing="Upper".
        private static readonly Regex IotaPattern = new Regex(@"^(AF|AN|AS|EU|NA|OC|SA)-\d{3}$", RegexOptions.Compiled);
        private static readonly Regex SotaPattern = new Regex(@"^[A-Z0-9]{1,8}/[A-Z]{2}-\d{3}$", RegexOptions.Compiled);
        private static readonly Regex PotaPattern = new Regex(@"^[A-Z0-9]{1,4}-\d{4,5}(@[A-Z0-9\-]{1,6})?$", RegexOptions.Compiled);
        private static readonly Regex WwffPattern = new Regex(@"^[A-Z0-9]{1,4}FF-\d{4}$", RegexOptions.Compiled);

        // The pale red a box wears while what is in it is not a valid reference. Not the theme's Danger
        // brush: that one is for text, and behind 16pt characters it is far too dark to read through.
        private static readonly Brush BadReferenceBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xE1, 0xE1));

        // My Fauna's own, stronger red, asked for by eye: the pale one above was too easy to miss on
        // the box that must be filled before an activation starts. Still light enough for black text.
        private static readonly Brush MyWwffMissingBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x9E, 0x9E));


        // What an activity box should look like when it has nothing to complain about: the form's
        // ordinary input colour, or the edit-mode yellow while a logged QSO is open for editing.
        // Kept here because these boxes have a second background of their own (the pale red below) and
        // the two have to agree on which one wins.
        private Brush activityNormalBg;

        private void SetActivityNormalBackground(Brush background)
        {
            activityNormalBg = background;
            foreach (TextBox box in ActivityBoxes()) ApplyActivityBoxColour(box);
            ApplyMyWwffColour();
        }

        private IEnumerable<TextBox> ActivityBoxes()
        {
            yield return TB_Iota;
            yield return TB_SotaRef;
            yield return TB_PotaRef;
            yield return TB_WwffRef;
        }

        public static bool IsValidIota(string s) { return IotaPattern.IsMatch((s ?? "").Trim()); }
        public static bool IsValidSota(string s) { return SotaPattern.IsMatch((s ?? "").Trim()); }
        public static bool IsValidWwff(string s) { return WwffPattern.IsMatch((s ?? "").Trim()); }

        // POTA is the one that can hold a LIST: "K-0001,US-4578" is one QSO inside two parks, which the
        // standard allows and which really happens where parks overlap. Every item has to be a park.
        public static bool IsValidPota(string s)
        {
            string t = (s ?? "").Trim();
            if (t.Length == 0) return false;
            foreach (string part in t.Split(','))
            {
                if (!PotaPattern.IsMatch(part.Trim())) return false;
            }
            return true;
        }

        // Which program a lone reference belongs to, or null when it is not a reference at all. The
        // four formats cannot be confused with each other, which is what lets the Verify Log tool offer
        // to move a reference out of a comment without having to ask the operator which program it is.
        public static string ProgramOf(string reference)
        {
            string t = (reference ?? "").Trim().ToUpperInvariant();
            if (t.Length == 0) return null;
            if (IsValidIota(t)) return "IOTA";
            if (IsValidSota(t)) return "SOTA";
            if (IsValidWwff(t)) return "WWFF";
            if (IsValidPota(t)) return "POTA";
            return null;
        }

        // Live checking as the operator types: a box holding something that is not a reference goes
        // pale red. Nothing is blocked here - the complaint, if any, comes once at Add time.
        private void ActivityBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyActivityBoxColour(sender as TextBox);
            if (sender == TB_WwffRef) UpdateParkSuggestions(TB_WwffRef);
        }

        // ── A PARK TYPED IN EXCHANGE, IN A WWFF ACTIVATION ────────────────────────────────────────
        //
        // In WWFF the exchange that matters is the other station's park, and it is natural to type it
        // in Exchange. At Add it is moved to the WWFF box - corrected when it is a near miss (4XFF16 ->
        // 4XFF-0016) - so it is saved as WWFF_REF and not as a loose SRX_STRING. Anything that is not a
        // park stays in Exchange exactly as before. Nothing is moved when the WWFF box already holds a
        // different park: which one is right is the operator's call, not the program's.
        //
        // LIVE, TOO: while it is typed, Exchange is copied into the WWFF box on every keystroke, so the
        // operator SEES where it is going. The WWFF box can still be typed in directly.
        private bool WwffExchangeOn
        {
            get { return IsWwffActivity && ActivityRow != null && ActivityRow.Visibility == Visibility.Visible; }
        }

        private void Exchange_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Only the operator's own typing is copied. Exchange is also written by the program - emptied
            // by Clear and by the move at Add, filled when a QSO is opened for editing - and none of
            // those may overwrite the WWFF box.
            if (movingExchange || !WwffExchangeOn || !TB_Exchange.IsKeyboardFocusWithin) return;
            string ex = (TB_Exchange.Text ?? "").Trim();
            if (!string.Equals(TB_WwffRef.Text, ex, StringComparison.Ordinal)) TB_WwffRef.Text = ex;

            // "Worked before" sits under the callsign and covers part of Exchange; once a park is
            // being typed there it has been read, and it is in the way.
            if (L_Legal != null) L_Legal.Visibility = Visibility.Hidden;
            UpdateParkSuggestions(TB_Exchange);
        }

        private void MoveExchangeParkToWwff()
        {
            if (!WwffExchangeOn) return;
            string ex = (TB_Exchange.Text ?? "").Trim().ToUpperInvariant();
            if (ex.Length == 0) return;
            string have = (TB_WwffRef.Text ?? "").Trim();
            // Typed over in the WWFF box after Exchange: that box wins, Exchange is left alone.
            if (have.Length > 0 && !string.Equals(have, ex, StringComparison.OrdinalIgnoreCase)) return;
            // A near miss is corrected; anything else goes as typed, and the WWFF box's own check
            // (pale red, and the "how to fix" question at Add) speaks for it.
            string park = IsValidWwff(ex) ? ex : GuessWwff(ex);
            TB_WwffRef.Text = park ?? ex;
            // F1 can be pressed with the cursor still in Exchange, so the live copy must not answer
            // this emptying by emptying the WWFF box as well.
            movingExchange = true;
            try { TB_Exchange.Text = ""; }
            finally { movingExchange = false; }
        }

        private bool movingExchange;

        // Pale red while the box holds something that is not a reference; otherwise back to whatever
        // the rest of the form's editable boxes are wearing - white normally, yellow in edit mode.
        private void ApplyActivityBoxColour(TextBox box)
        {
            if (box == null) return;
            string text = (box.Text ?? "").Trim();
            bool ok = text.Length == 0 || IsValidActivityBox(box, text);
            if (box == TB_WwffRef)
            {
                // The park's NAME on hover once it is on the list; orange and a warning when the
                // format is right but no such park exists.
                WwffDirectory.Park park = ok && text.Length > 0 ? WwffDirectory.Find(text) : null;
                bool unknown = ok && text.Length > 0 && WwffDirectory.IsKnown(text) == false;
                box.ToolTip = park != null ? park.Ref + " - " + park.Name
                    : unknown ? ParkNotListedTip(text)
                    : WwffBoxTip;
                if (unknown) { box.Background = UnknownParkBrush; return; }
            }
            if (!ok) { box.Background = BadReferenceBrush; return; }
            if (activityNormalBg != null) box.Background = activityNormalBg;
            else box.ClearValue(Control.BackgroundProperty);
        }

        private const string WwffBoxTip = "World Wide Flora and Fauna: the nature-reserve reference - 4XFF-0016";

        private bool IsValidActivityBox(TextBox box, string text)
        {
            if (box == TB_Iota) return IsValidIota(text);
            if (box == TB_SotaRef) return IsValidSota(text);
            if (box == TB_PotaRef) return IsValidPota(text);
            if (box == TB_WwffRef) return IsValidWwff(text);
            return true;
        }

        // Everything on the row that is filled in but malformed, said in the operator's words. Empty
        // when the row is fine, which is the normal case.
        private List<string> ActivityComplaints()
        {
            var bad = new List<string>();
            if (!string.IsNullOrWhiteSpace(TB_Iota.Text) && !IsValidIota(TB_Iota.Text))
                bad.Add("IOTA \"" + TB_Iota.Text.Trim() + "\" - an island reference looks like EU-005: two letters for the continent, then three digits.");
            if (!string.IsNullOrWhiteSpace(TB_SotaRef.Text) && !IsValidSota(TB_SotaRef.Text))
                bad.Add("SOTA \"" + TB_SotaRef.Text.Trim() + "\" - a summit reference looks like W2/WE-003.");
            if (!string.IsNullOrWhiteSpace(TB_PotaRef.Text) && !IsValidPota(TB_PotaRef.Text))
                bad.Add("POTA \"" + TB_PotaRef.Text.Trim() + "\" - a park reference looks like K-0001. Two parks at once are written K-0001,US-4578.");
            if (!string.IsNullOrWhiteSpace(TB_WwffRef.Text) && !IsValidWwff(TB_WwffRef.Text))
                bad.Add(WwffHowToFix("WWFF", TB_WwffRef.Text));
            if (IsWwffActivity && !string.IsNullOrWhiteSpace(TB_ActivitySigInfo.Text) && !IsValidWwff(TB_ActivitySigInfo.Text))
                bad.Add(WwffHowToFix("My Fauna", TB_ActivitySigInfo.Text));
            return bad;
        }

        // HOW TO FIX A WWFF PARK, not just "wrong". Says how one is written, and when the mistake is a
        // usual one - no dash, the zeros left out, one F, a space - gives the number it was surely
        // meant to be: "4XFF16" -> 4XFF-0016.
        private static string WwffHowToFix(string boxName, string typed)
        {
            string t = (typed ?? "").Trim();
            string text = boxName + " \"" + t + "\" is not a park number."
                + Environment.NewLine + "Write it as: country, FF, a dash, four digits - 4XFF-0016.";
            string guess = GuessWwff(t);
            // A statement, not "did you mean ...?": the dialog ends with its own yes/no question, and a
            // second question above it would leave "Yes" answering the wrong one.
            if (guess != null) text += Environment.NewLine + "It is probably " + guess + ".";
            return text;
        }

        private static readonly Regex WwffLoosePattern =
            new Regex(@"^([A-Z0-9]{1,4}?)F{1,2}[\s\-_/.]*(\d{1,4})$", RegexOptions.Compiled);

        // The park a mistyped reference was meant to be, or null when there is no safe guess.
        public static string GuessWwff(string typed)
        {
            string t = (typed ?? "").Trim().ToUpperInvariant();
            Match m = WwffLoosePattern.Match(t);
            if (!m.Success) return null;
            string guess = m.Groups[1].Value + "FF-" + m.Groups[2].Value.PadLeft(4, '0');
            return IsValidWwff(guess) && guess != t ? guess : null;
        }

        // Called just before a QSO is saved. Returns false only when the operator chooses to go back and
        // fix a malformed reference; saying "log it anyway" keeps their typing rather than dropping it.
        private bool ConfirmActivityBeforeSave()
        {
            MoveExchangeParkToWwff();

            // MY PARK MISSING. Asked, never blocked: the operator may still be setting up when the
            // contact of the day calls, and that contact must be loggable - the park can be added
            // later in the QSO editor.
            if (IsWwffActivity && string.IsNullOrWhiteSpace(TB_ActivitySigInfo.Text))
            {
                bool logAnyway = HolyMessageBox.ShowConfirm(
                    "Your park is not typed in My Fauna."
                    + Environment.NewLine + Environment.NewLine
                    + "Type it there, e.g. 4XFF-0016, so this QSO counts for your activation.",
                    "My Fauna is empty", HolyMsgType.Warning, this, 0,
                    "Log anyway", "Type my park");
                if (!logAnyway)
                {
                    TB_ActivitySigInfo.Focus();
                    return false;
                }
            }

            // THE SAME FOR MY CASTLE in a COTA activation.
            if (IsCotaActivity && string.IsNullOrWhiteSpace(TB_ActivitySigInfo.Text))
            {
                bool logAnyway = HolyMessageBox.ShowConfirm(
                    "Your castle is not typed in My Castle."
                    + Environment.NewLine + Environment.NewLine
                    + "Type it there, e.g. DL-00001, so this QSO counts for your activation.",
                    "My Castle is empty", HolyMsgType.Warning, this, 0,
                    "Log anyway", "Type my castle");
                if (!logAnyway)
                {
                    TB_ActivitySigInfo.Focus();
                    return false;
                }
            }

            List<string> bad = ActivityComplaints();
            if (bad.Count == 0) return true;
            string message = (bad.Count == 1 ? "This reference is not in the standard form:" : "These references are not in the standard form:")
                + Environment.NewLine + Environment.NewLine
                + string.Join(Environment.NewLine + Environment.NewLine, bad.ToArray())
                + Environment.NewLine + Environment.NewLine
                + "Log the QSO with it as typed anyway?";
            // fitLongestLine: the WWFF lines end on the example park, and a wrap there left "4XFF-0016"
            // alone on a line of its own (measured).
            return HolyMessageBox.ShowConfirm(message, "Check the reference", HolyMsgType.Warning, this,
                fitLongestLine: true);
        }

        private void ActivityToQso(QSO qso)
        {
            if (qso == null) return;
            qso.Iota = TB_Iota.Text.Trim();
            qso.SotaRef = TB_SotaRef.Text.Trim();
            qso.PotaRef = TB_PotaRef.Text.Trim();
            qso.WwffRef = TB_WwffRef.Text.Trim();
            // Straight off the form now, like the four above. They used to be held in two variables that
            // only the Other window ever wrote.
            qso.Sig = (CB_ActivitySig.Text ?? "").Trim();
            qso.SigInfo = (TB_ActivitySigInfo.Text ?? "").Trim();

            // WWFF HAS ITS OWN ADIF FIELDS, so it is never written as SIG: the box beside it is MY park,
            // MY_WWFF_REF. The other station's park stays in the WWFF box above (WWFF_REF).
            qso.MyWwffRef = "";
            if (IsWwffActivity)
            {
                qso.MyWwffRef = (TB_ActivitySigInfo.Text ?? "").Trim();
                qso.Sig = "";
                qso.SigInfo = "";
            }
        }

        private void ActivityFromQso(QSO qso)
        {
            if (qso == null) { ClearActivityRow(); return; }
            TB_Iota.Text = qso.Iota ?? "";
            TB_SotaRef.Text = qso.SotaRef ?? "";
            TB_PotaRef.Text = qso.PotaRef ?? "";
            TB_WwffRef.Text = qso.WwffRef ?? "";
            // Text alone would leave the list's old line selected, and picking that line again later
            // would then do nothing (measured - see SetActivityRowVisible).
            CB_ActivitySig.SelectedIndex = -1;
            if (!string.IsNullOrWhiteSpace(qso.MyWwffRef))
            {
                myWwffRef = qso.MyWwffRef.Trim();
                CB_ActivitySig.Text = WwffListEntry;
                TB_ActivitySigInfo.Text = myWwffRef;
            }
            else
            {
                // A castle QSO opened for editing: the box must show its castle, not be put back to
                // the remembered one by the COTA layout.
                if (string.Equals((qso.Sig ?? "").Trim(), CotaListEntry, StringComparison.OrdinalIgnoreCase)
                    && !string.IsNullOrWhiteSpace(qso.SigInfo))
                    myCastleRef = qso.SigInfo.Trim();
                CB_ActivitySig.Text = qso.Sig ?? "";
                TB_ActivitySigInfo.Text = qso.SigInfo ?? "";
            }
            ShowActivitySigMeaning();
        }

        // ── MY FAUNA ──────────────────────────────────────────────────────────────────────────────
        //
        // While Activity is WWFF the box beside the list is MY park. It is kept apart from what the box
        // holds for any other program - switching to castles must not log my park as a castle - and it
        // survives Clear and a restart, because it stays the same for the whole activation.
        private string myWwffRef = (Properties.Settings.Default.LastMyWwffRef ?? "").Trim();
        // ── MY CASTLE: the same, for Activity = COTA ("My Castle", LastMyCastleRef). It is saved the way
        // the box always was for a program that is not WWFF - SIG = COTA, SIG_INFO = the number.
        private string myCastleRef = (Properties.Settings.Default.LastMyCastleRef ?? "").Trim();
        private static readonly Regex CastlePattern = new Regex(@"^[A-Z0-9]{1,4}-\d{5}$", RegexOptions.Compiled);
        public static bool IsValidCastle(string s) { return CastlePattern.IsMatch((s ?? "").Trim()); }

        // Which of the two "my reference" layouts the row is showing: "WWFF", "COTA" or null.
        private string myModeShown;

        private void ApplyWwffMode()
        {
            if (TB_ActivitySigInfo == null || TB_MyWwffLabel == null) return;
            bool wwff = IsWwffActivity;
            string mode = wwff ? RadioPanelPresets.Wwff : IsCotaActivity ? RadioPanelPresets.Cota : null;
            if (mode == myModeShown) { ApplyMyWwffColour(); return; }   // COTA's castle colour follows the activity too
            myModeShown = mode;
            if (L_WwffRef != null) L_WwffRef.FontWeight = wwff ? FontWeights.Bold : FontWeights.Normal;
            if (wwff) WwffDirectory.EnsureLoaded(this, RefreshWwffColours);
            if (mode == RadioPanelPresets.Cota) WcaDirectory.EnsureLoaded(this, ApplyMyWwffColour);

            if (mode != null)
            {
                bool cota = mode == RadioPanelPresets.Cota;
                // Label, box and hint all 8px further right than the plain row, asked for by eye so
                // "My Fauna" does not crowd the list's chevron. "Castle" is a little wider than
                // "Fauna", so its box and hint start 5px further right.
                TB_MyWwffLabel.Inlines.Clear();
                TB_MyWwffLabel.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run("My")));
                TB_MyWwffLabel.Inlines.Add(new System.Windows.Documents.LineBreak());
                TB_MyWwffLabel.Inlines.Add(new System.Windows.Documents.Run(cota ? "Castle" : "Fauna"));
                TB_MyWwffLabel.ToolTip = cota ? "Your own castle, e.g. DL-00001" : "Your own WWFF park, e.g. 4XFF-0016";
                TB_MyWwffLabel.Visibility = Visibility.Visible;
                System.Windows.Controls.Canvas.SetLeft(TB_MyWwffLabel, 185);
                System.Windows.Controls.Canvas.SetLeft(TB_ActivitySigInfo, cota ? 238 : 233);
                System.Windows.Controls.Canvas.SetLeft(TB_ActivitySigHint, cota ? 348 : 343);
                TB_ActivitySigInfo.Width = 102;
                TB_ActivitySigInfo.MaxLength = 20;
                TB_ActivitySigInfo.ToolTip = cota ? "Your own castle, e.g. DL-00001" : "Your own WWFF park, e.g. 4XFF-0016";
                TB_ActivitySigInfo.Text = cota ? myCastleRef : myWwffRef;

                // None yet: the cursor goes straight to where it is typed. After the list has
                // closed, or the list takes the focus back.
                if ((cota ? myCastleRef : myWwffRef).Length == 0)
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { if (myModeShown != null) TB_ActivitySigInfo.Focus(); }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }), System.Windows.Threading.DispatcherPriority.Input);
            }
            else
            {
                TB_MyWwffLabel.Visibility = Visibility.Collapsed;
                System.Windows.Controls.Canvas.SetLeft(TB_ActivitySigInfo, 177);
                System.Windows.Controls.Canvas.SetLeft(TB_ActivitySigHint, 335);
                TB_ActivitySigInfo.Width = 150;
                TB_ActivitySigInfo.MaxLength = 60;
                TB_ActivitySigInfo.ToolTip = "The reference within that activity, e.g. OK-00234";
                TB_ActivitySigInfo.Text = "";
            }
            ApplyMyWwffColour();
        }

        private void ActivitySigInfo_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (IsWwffActivity && myModeShown == RadioPanelPresets.Wwff)
            {
                myWwffRef = (TB_ActivitySigInfo.Text ?? "").Trim();
                try
                {
                    if (!string.Equals(Properties.Settings.Default.LastMyWwffRef, myWwffRef, StringComparison.Ordinal))
                    {
                        Properties.Settings.Default.LastMyWwffRef = myWwffRef;
                        SettingsFlush.RequestSave();
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            else if (IsCotaActivity && myModeShown == RadioPanelPresets.Cota)
            {
                myCastleRef = (TB_ActivitySigInfo.Text ?? "").Trim();
                try
                {
                    if (!string.Equals(Properties.Settings.Default.LastMyCastleRef, myCastleRef, StringComparison.Ordinal))
                    {
                        Properties.Settings.Default.LastMyCastleRef = myCastleRef;
                        SettingsFlush.RequestSave();
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            ApplyMyWwffColour();
            UpdateParkSuggestions(TB_ActivitySigInfo);
        }

        // Pale red while My Fauna holds something that is not a WWFF park, like the other boxes on the row.
        private void ApplyMyWwffColour()
        {
            if (TB_ActivitySigInfo == null) return;
            string text = (TB_ActivitySigInfo.Text ?? "").Trim();
            // EMPTY IS RED TOO: an activation without my park is not an activation - the WWFF log needs
            // it on every QSO - so the empty box says "type me" until it is filled.
            bool bad = IsWwffActivity && (text.Length == 0 || !IsValidWwff(text));
            if (IsWwffActivity)
            {
                // The red box explains itself on hover, with the corrected number when there is one.
                string guess = bad && text.Length > 0 ? GuessWwff(text) : null;
                TB_ActivitySigInfo.ToolTip = !bad
                    ? "Your own WWFF park, e.g. 4XFF-0016"
                    : text.Length == 0
                        ? "Type your own WWFF park here, e.g. 4XFF-0016"
                        : "Write it as: country, FF, a dash, four digits - 4XFF-0016"
                          + (guess != null ? Environment.NewLine + "It is probably " + guess : "");
            }
            if (bad) { TB_ActivitySigInfo.Background = MyWwffMissingBrush; return; }
            if (IsCotaActivity)
            {
                // MY castle, like My Fauna: the strong red while it is empty or not a castle number,
                // its name on hover, orange when it is not on the WCA list (a typo, or a castle added
                // since this release's list).
                WcaDirectory.EnsureLoaded(this, ApplyMyWwffColour);
                if (text.Length == 0 || !IsValidCastle(text))
                {
                    TB_ActivitySigInfo.ToolTip = text.Length == 0
                        ? "Type your own castle here, e.g. DL-00001"
                        : "Write it as: country prefix, a dash, five digits - DL-00001";
                    TB_ActivitySigInfo.Background = MyWwffMissingBrush;
                    return;
                }
                WwffDirectory.Park castle = WcaDirectory.Find(text);
                TB_ActivitySigInfo.ToolTip = castle != null ? "Your castle: " + castle.Ref + " - " + castle.Name
                    : "Your own castle, e.g. DL-00001";
                if (text.Length > 0 && castle == null && WcaDirectory.IsKnown(text) == false)
                {
                    TB_ActivitySigInfo.ToolTip = text + " is not on the World Castles Award list. Check the number.";
                    TB_ActivitySigInfo.Background = UnknownParkBrush;
                    return;
                }
            }
            if (IsWwffActivity)
            {
                WwffDirectory.Park park = WwffDirectory.Find(text);
                if (park != null) TB_ActivitySigInfo.ToolTip = "Your park: " + park.Ref + " - " + park.Name;
                else if (WwffDirectory.IsKnown(text) == false)
                {
                    TB_ActivitySigInfo.ToolTip = ParkNotListedTip(text);
                    TB_ActivitySigInfo.Background = UnknownParkBrush;
                    return;
                }
            }
            if (activityNormalBg != null) TB_ActivitySigInfo.Background = activityNormalBg;
            else TB_ActivitySigInfo.ClearValue(Control.BackgroundProperty);
        }

        // THE PROGRAM SURVIVES A CLEAR. Everything else on this row belongs to the contact just logged
        // and goes; the program is what the OPERATOR is doing - working a castle, a lighthouse - and it
        // stays true until they say otherwise. Clearing it after every QSO would mean choosing it again
        // for every QSO of the same activation. Clear it by picking the blank at the top of the list, or
        // by selecting a different program.
        private void ClearActivityRow()
        {
            TB_Iota.Clear();
            TB_SotaRef.Clear();
            TB_PotaRef.Clear();
            TB_WwffRef.Clear();
            // My Fauna is MY park for the whole activation, so it stays, like the program itself.
            if (!IsWwffActivity && !IsCotaActivity) TB_ActivitySigInfo.Clear();
            ShowActivitySigMeaning();
        }

        // The program list, filled once, from the same place the Other window and the QSO editor use,
        // with the last program used put back into the box - the same activation usually goes on across
        // sessions, so the answer given yesterday is still the right one this morning.
        private void FillActivitySigList()
        {
            if (CB_ActivitySig == null) return;

            // A blank line at the top, because the box now keeps what it holds: without a way to choose
            // NOTHING, the only way back out of a program would be to select all of it and delete it.
            // CONTEST IS ON THE LIST, AND IT IS NOT AN ACTIVITY.
            // Second line, under the blank: the blank is the way OUT of a programme and is used far
            // more often, so it keeps the top.
            // Operators read "Activity" as "the thing I am taking part in", saw no contest on the list,
            // and logged a contest without ever making a contest log - so the exchange had nowhere to
            // go. The word they were looking for is now where they look for it, and choosing it says
            // where a contest really starts. Nothing is ever logged from this line: the box goes
            // straight back to what it held before (ActivitySig_SelectionChanged).
            var list = new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("", "No Activity was selected"),
                new KeyValuePair<string, string>(ContestListEntry, "in a contest? read this"),
                // Right under Contest. Picking it says "I am activating a WWFF park": the Radio
                // Control Panel's band buttons then go to the WWFF frequencies (IsWwffActivity).
                new KeyValuePair<string, string>(WwffListEntry, "World Wide Flora and Fauna activation")
            };
            list.AddRange(OtherActivityWindow.Known);
            CB_ActivitySig.ItemsSource = list;
            CB_ActivitySig.Text = (Properties.Settings.Default.LastActivityProgram ?? "").Trim();

            // Wired AFTER the text above is put in, so filling the box is not mistaken for the operator
            // choosing something.
            CB_ActivitySig.DropDownOpened += ActivitySig_DropDownOpened;
            CB_ActivitySig.SelectionChanged += ActivitySig_SelectionChanged;
            TB_Exchange.TextChanged += Exchange_TextChanged;
            // Once more when the box has its template: before that there is no inner text box to make
            // bold, and a program remembered from last time would start in plain type.
            CB_ActivitySig.Loaded += (s, e) => ShowActivitySigMeaning();

            // THE PARK LIST IS KEPT FRESH FOR EVERYBODY, not only for whoever has used WWFF (his call,
            // 2026-09-29): checked at every start and downloaded again once it is 30 days old. Half a
            // minute in, in the background, so it never competes with the program opening.
            var parkListTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
            parkListTimer.Tick += delegate
            {
                parkListTimer.Stop();
                WwffDirectory.EnsureLoaded(this, RefreshWwffColours);
            };
            parkListTimer.Start();

            WireParkSuggest(TB_WwffRef);
            WireParkSuggest(TB_ActivitySigInfo);
            WireParkSuggest(TB_Exchange);

            ShowActivitySigMeaning();
        }

        // Remembered as it changes, so the box comes back filled next time the program starts.
        private void RememberActivityProgram()
        {
            try
            {
                string now = (CB_ActivitySig.Text ?? "").Trim();
                // The Contest line is a signpost, not a program. It sits in the box for the instant it
                // takes to put the old value back, and remembering it would bring it back at the next
                // start as though it had been chosen.
                if (string.Equals(now, ContestListEntry, StringComparison.OrdinalIgnoreCase)) return;
                if (string.Equals(Properties.Settings.Default.LastActivityProgram, now, StringComparison.Ordinal)) return;
                Properties.Settings.Default.LastActivityProgram = now;
                SettingsFlush.RequestSave();
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // WHAT THE SHORT NAME MEANS, beside the box. "ARLHS" is not something to have to remember, and
        // three of the eight names on the list are lighthouses. The drop-down spells each one out while
        // it is open; this keeps the answer on screen after it has closed. Silent for a name nothing
        // recognises - a program founded next year is perfectly allowed here, and saying nothing is the
        // truthful response to one we have never heard of.
        private void ShowActivitySigMeaning()
        {
            string typed = (CB_ActivitySig == null ? "" : CB_ActivitySig.Text ?? "").Trim();

            if (TB_ActivitySigHint != null)
                TB_ActivitySigHint.Text = string.Equals(typed, WwffListEntry, StringComparison.OrdinalIgnoreCase)
                    ? "WWFF activation"
                    : OtherActivityWindow.DescriptionOf(typed);

            // The word "Program" shows only while the box is empty - it is a label, not a value.
            if (TB_ActivitySigPlaceholder != null)
                TB_ActivitySigPlaceholder.Visibility = typed.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            // AN ACTIVE PROGRAM IS BOLD (his request, 2026-09-30): WWFF, WCA, whatever is in the box.
            // Only the box's own text - on the ComboBox itself it would turn every line of the open
            // list bold as well.
            try
            {
                var editBox = CB_ActivitySig == null ? null
                    : CB_ActivitySig.Template?.FindName("PART_EditableTextBox", CB_ActivitySig) as TextBox;
                if (editBox != null) editBox.FontWeight = typed.Length > 0 ? FontWeights.Bold : FontWeights.Normal;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            ApplyWwffMode();

            UpdateActivityHintWidth();
        }

        // AS MUCH ROOM AS THE ROW HAS SPARE. The hint shares its line with Try Again and Undo, and both
        // of those are Collapsed in normal use - so a fixed limit that always left space for them meant
        // "World Castles Award" was cut to "World Castl..." on a row that was two thirds empty.
        // The limit now follows whichever button is actually showing:
        //   Try Again visible -> stop at its left edge, 436
        //   only Undo visible -> stop at its left edge, 542
        //   neither           -> the row's own right edge, 638 (the right edge of the WWFF box above)
        // less a 6px gap in each case, so the words never touch a key. Anything still too long keeps the
        // ellipsis it always had, and the drop-down spells every name out in full.
        private void UpdateActivityHintWidth()
        {
            if (TB_ActivitySigHint == null) return;

            const double gap = 6;
            // 335 normally, 343 while My Fauna is showing (ApplyWwffMode moves it).
            double hintLeft = System.Windows.Controls.Canvas.GetLeft(TB_ActivitySigHint);
            if (double.IsNaN(hintLeft)) hintLeft = 335;
            double stopAt = 638;
            if (Btn_TryAgain != null && Btn_TryAgain.Visibility == Visibility.Visible)
            {
                // ITS REAL LEFT EDGE, NOT THE 436 IT WAS DRAWN AT. The key now carries the number of
                // stations waiting and is made wider for it, growing leftwards (SizeTryAgainKey), so
                // a fixed 436 here would let the hint run under a key that had moved.
                double keyLeft = System.Windows.Controls.Canvas.GetLeft(Btn_TryAgain);
                stopAt = double.IsNaN(keyLeft) ? 436 : keyLeft;
            }
            else if (Btn_UndoMain != null && Btn_UndoMain.Visibility == Visibility.Visible) stopAt = 542;

            TB_ActivitySigHint.MaxWidth = Math.Max(0, stopAt - hintLeft - gap);
        }

        // THE ONE LINE ON THE LIST THAT IS NOT A PROGRAM.
        private const string ContestListEntry = "Contest";

        private const string WwffListEntry = "WWFF";

        /// <summary>True while Activity is WWFF - the Radio Control Panel then uses the WWFF frequencies.</summary>
        internal bool IsWwffActivity
        {
            get
            {
                // A CONTEST TURNS WWFF OFF. The contest log hides the Activity row, and a WWFF choice
                // left behind it must not keep the Radio Control Panel on WWFF frequencies (his bug
                // report, 2026-09-29). SetActivityRowVisible also clears the choice and My Fauna.
                // A WWFF contest, if one is ever added, will be dealt with on its own.
                if (Properties.Settings.Default.ContestMode) return false;
                string now = CB_ActivitySig == null ? "" : (CB_ActivitySig.Text ?? "").Trim();
                return string.Equals(now, WwffListEntry, StringComparison.OrdinalIgnoreCase);
            }
        }

        private const string CotaListEntry = "COTA";

        /// <summary>True while Activity is COTA (Castles on the Air) - the panel then uses the COTA frequencies.</summary>
        internal bool IsCotaActivity
        {
            get
            {
                if (Properties.Settings.Default.ContestMode) return false;
                string now = CB_ActivitySig == null ? "" : (CB_ActivitySig.Text ?? "").Trim();
                return string.Equals(now, CotaListEntry, StringComparison.OrdinalIgnoreCase);
            }
        }

        /// <summary>
        /// The activity whose own frequencies the Radio Control Panel uses right now
        /// (RadioPanelPresets.Wwff or .Cota), or null for the Regular ones.
        /// </summary>
        internal string ActivityFrequencySet
        {
            get { return IsWwffActivity ? RadioPanelPresets.Wwff : IsCotaActivity ? RadioPanelPresets.Cota : null; }
        }

        // What the box held before the list was opened, so choosing Contest can put it back. Taken when
        // the list opens rather than from the selection's RemovedItems: the box is editable, and a typed
        // value has no item to be removed.
        private string activitySigBeforeDropDown = "";

        // Set while the old value is being put back, so that put-back is not read as a fresh choice.
        private bool explainingContest;

        // CHOOSING WWFF MAKES THE STATION READY (his request, 2026-09-30): the radio goes to the WWFF
        // frequency of the band it is on, in SSB or CW - any other mode (FM, AM, RTTY...) becomes SSB.
        // If that band has no WWFF frequency in that mode, or is unticked in the WWFF folder, the radio
        // goes to the NEAREST band that has one (2m and 6m -> 10m, 160m -> 80m), and he takes it from
        // there. 30m has CW only, so SSB there moves to the nearest band with a WWFF SSB frequency.
        // Nothing happens with no radio.
        // Done the same way for COTA, with the COTA folder's frequencies (ActivityFrequencySet).
        private void TuneToWwffFrequency()
        {
            try
            {
                string set = ActivityFrequencySet;
                if (set == null) return;
                double khz = lastRealRigKhz;
                if (khz <= 0) return;

                string mode = (CB_Mode.Text ?? "").Trim().ToUpperInvariant();
                if (mode == "LSB" || mode == "USB") mode = "SSB";
                if (mode != "SSB" && mode != "CW") mode = "SSB";

                RadioBandPreset best = null;
                double bestDistance = double.MaxValue;
                foreach (RadioBandPreset b in RadioPanelPresets.Load())
                {
                    int f = b.ActivityKhz(set, mode);
                    if (f <= 0 || !b.IsOffered(set)) continue;
                    // The band the radio is on wins outright; otherwise the closest WWFF frequency.
                    double distance = b.Contains(khz) ? -1 : Math.Abs(f - khz);
                    if (distance < bestDistance) { bestDistance = distance; best = b; }
                }
                if (best == null) return;

                TuneRadioToKhz(best.ActivityKhz(set, mode), mode);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // The band's REGULAR frequency (Options > Radio Control Panel > Regular), in the radio's mode:
        // SSB, CW or RTTY; on 160m-10m FM and AM become SSB, as on the panel's band buttons; 30m is CW.
        private void TuneToRegularFrequency()
        {
            try
            {
                if (ActivityFrequencySet != null) return;
                double khz = lastRealRigKhz;
                if (khz <= 0) return;

                RadioBandPreset band = null;
                foreach (RadioBandPreset b in RadioPanelPresets.Load())
                    if (b.Contains(khz)) { band = b; break; }
                if (band == null) return;

                string mode = (CB_Mode.Text ?? "").Trim().ToUpperInvariant();
                if (mode == "LSB" || mode == "USB") mode = "SSB";
                if (string.Equals(band.Name, "30m", StringComparison.OrdinalIgnoreCase)) mode = "CW";
                else if (mode != "SSB" && mode != "CW" && mode != "RTTY" && band.HighKhz <= 30000) mode = "SSB";

                int target = band.FrequencyFor(mode);
                if (target <= 0) return;
                TuneRadioToKhz(target, mode);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        private void ActivitySig_DropDownOpened(object sender, EventArgs e)
        {
            activitySigBeforeDropDown = (CB_ActivitySig.Text ?? "").Trim();

            // THE BLANK LINE STAYS IN SIGHT. WPF opens the list scrolled to the chosen program, and with
            // WWFF chosen that pushed the blank "No Activity" line - the way out of a program - one row
            // off the top. The list goes back to its first line; a program further down is then brought
            // into view, which scrolls only when it would otherwise be hidden.
            Dispatcher.BeginInvoke(new Action(delegate
            {
                ContestRadioSetupWindow.ScrollToTop(CB_ActivitySig);
                int index = CB_ActivitySig.SelectedIndex;
                var chosen = index < 0 ? null
                             : CB_ActivitySig.ItemContainerGenerator.ContainerFromIndex(index) as FrameworkElement;
                if (chosen != null) chosen.BringIntoView();
            }), System.Windows.Threading.DispatcherPriority.Background);
        }

        // Choosing Contest EXPLAINS; it does not select. The word is on the list because that is where
        // people look for it, and what it does is send them to the one place a contest actually starts.
        private void ActivitySig_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (explainingContest) return;

            // THE ITEM THAT WAS JUST PICKED, not the box's text. On an editable ComboBox the text is
            // still the OLD value while SelectionChanged is being raised - the box is written a moment
            // later - so asking the box what it holds here answers about the value being replaced.
            if (e == null || e.AddedItems == null || e.AddedItems.Count == 0) return;
            if (!(e.AddedItems[0] is KeyValuePair<string, string>)) return;
            var picked = (KeyValuePair<string, string>)e.AddedItems[0];
            // WWFF PICKED: the radio goes to the WWFF frequency at once (his request, 2026-09-30) -
            // before, it stayed where it was until a band button was pressed. After the box has
            // taken the new text, so IsWwffActivity already says yes.
            if (string.Equals(picked.Key, WwffListEntry, StringComparison.OrdinalIgnoreCase)
                || string.Equals(picked.Key, CotaListEntry, StringComparison.OrdinalIgnoreCase))
            {
                Dispatcher.BeginInvoke(new Action(TuneToWwffFrequency), System.Windows.Threading.DispatcherPriority.Input);
                return;
            }

            // LEAVING WWFF: back to the band's regular frequency (his request, 2026-09-30). Not for the
            // Contest line - that one puts WWFF straight back (ExplainContestLog) - and not when a
            // contest log empties the box: that is done by code, with no line picked, and the contest
            // sets the radio up itself.
            if ((string.Equals(activitySigBeforeDropDown, WwffListEntry, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(activitySigBeforeDropDown, CotaListEntry, StringComparison.OrdinalIgnoreCase))
                && !string.Equals(picked.Key, ContestListEntry, StringComparison.OrdinalIgnoreCase))
                Dispatcher.BeginInvoke(new Action(TuneToRegularFrequency), System.Windows.Threading.DispatcherPriority.Input);

            if (!string.Equals(picked.Key, ContestListEntry, StringComparison.OrdinalIgnoreCase)) return;

            explainingContest = true;
            string putBack = activitySigBeforeDropDown;

            // AFTER the drop-down has finished closing itself. Putting the old text back from inside the
            // selection that is still being raised leaves the ComboBox arguing with itself over which
            // value is current, and the window would open with the list still on screen over it.
            Dispatcher.BeginInvoke(new Action(delegate
            {
                try
                {
                    CB_ActivitySig.SelectedItem = null;
                    CB_ActivitySig.Text = putBack;
                    ShowActivitySigMeaning();
                    ExplainContestLog();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally { explainingContest = false; }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        // Where a contest really starts - and the two buttons that start it, not a description of one.
        // The yellow key is the Log Manager's own "Create New Contest Log", the same colours and the
        // same job. Beside it, in green, the answer for somebody who made that log yesterday: opening
        // the Log Manager on the list of logs he already has. Without it the window spoke only to
        // operators with no contest log at all, and everybody else was left looking for a menu.
        private void ExplainContestLog()
        {
            int answer = HolyMessageBox.ShowChoice(
                "This list is for activity programs - castles, mills, lighthouses. A contest is not one of them."
                + Environment.NewLine + Environment.NewLine
                + "A contest needs a log of its own. Make a new one with the yellow button, or open a contest log you already have with the green one."
                + Environment.NewLine + Environment.NewLine
                + "The contest name then shows at the top of this window, and the exchange boxes appear.",
                "Working a contest?", HolyMsgType.Info, this,
                "Create New Contest Log", "Select existing Log", "Not now",
                // The Log Manager button's own three colours (ViewLogsWindow.xaml).
                "#FFC107", "#1A1A1A", "#1565C0",
                // The dark green the word "Contest" wears in the list this window was opened from.
                "#1B5E20", "#FFFFFF", "#1565C0");

            // A new contest log is made but not opened: the Log Manager then shows it in the list.
            if (answer == 1) { long id = CreateNewContestLog(this); if (id > 0) OpenLogManager(null, true, id); }
            else if (answer == 2) OpenExistingContestLog();
        }

        // "I already have one" - so show him HIS CONTEST LOGS and nothing else. And if there are none,
        // say so rather than opening a window filtered down to an empty table, which reads as a fault
        // in the program. The offer to make one is repeated there because it is the only thing left to
        // do: a message that says "you have none" and stops is a dead end.
        private void OpenExistingContestLog()
        {
            int contestLogs = 0;
            try
            {
                foreach (var log in dal.GetLogs())
                    if (!string.IsNullOrEmpty(log.EventType)) contestLogs++;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            if (contestLogs > 0) { OpenLogManager(null, true); return; }

            bool make = HolyMessageBox.ShowConfirm(
                "There is no contest log here yet - every log you have is a general one."
                + Environment.NewLine + Environment.NewLine
                + "Make one now and pick your contest?",
                "No contest log", HolyMsgType.Info, this, 0,
                "Create New Contest Log", "Not now",
                "#FFC107", "#1A1A1A", "#1565C0");

            if (make) { long id = CreateNewContestLog(this); if (id > 0) OpenLogManager(null, true, id); }
        }

        private string activityLogged;

        private void ActivitySig_TextChanged(object sender, TextChangedEventArgs e)
        {
            // Into the error log, once per change: "I cannot set WWFF" (2026-09-30) could not be
            // answered from the log, because nothing about the Activity box was ever written there.
            try
            {
                string now = (CB_ActivitySig.Text ?? "").Trim();
                if (!string.Equals(now, activityLogged, StringComparison.Ordinal))
                {
                    activityLogged = now;
                    Log.Warn("Activity box: '" + now + "' | contest mode=" + Properties.Settings.Default.ContestMode
                        + " | row visible=" + (ActivityRow != null && ActivityRow.Visibility == Visibility.Visible)
                        + " | WWFF on=" + IsWwffActivity);
                }
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            ShowActivitySigMeaning();
            RememberActivityProgram();
            try { radioPanel?.ShowWwffHint(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        // ESC MUST NOT THROW THE PROGRAM AWAY. A WPF ComboBox treats Escape as "undo what I typed" and
        // puts back whatever was selected before - and the main window treats it as "clear the entry" -
        // so a chosen programme could vanish from a key pressed for something else entirely. Here Escape
        // does one thing only: close the list if it is open. The value stays either way, and the box is
        // cleared the way everything else on the form is cleared, by Clear (F9).
        private void ActivitySig_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;

            ComboBox box = sender as ComboBox;
            if (box != null && box.IsDropDownOpen) box.IsDropDownOpen = false;
            e.Handled = true;
        }

        // A click anywhere on the box opens the list, not only on the 10px chevron - the same rule the
        // RST boxes follow, and for the same reason. On the way UP, because opening it on the way down
        // is undone by the ComboBox's own handling of the release (measured; see RST_PreviewMouseLeftButtonUp).
        private void ActivitySig_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            ComboBox box = sender as ComboBox;
            if (box == null || box.Items.Count == 0) return;

            Point p = e.GetPosition(box);
            if (p.X < 0 || p.Y < 0 || p.X > box.ActualWidth || p.Y > box.ActualHeight) return;

            box.IsDropDownOpen = !box.IsDropDownOpen;
            e.Handled = true;
        }

        // Contest mode has no room for this row - the contest layout already reaches the bottom of the
        // form - and no use for it either: in a contest the exchange is the contest's own. Hiding it
        // leaves every contest position exactly as it was before the row existed.
        // ── PARK SUGGESTIONS ─────────────────────────────────────────────────────────────────────────
        //
        // The DX callsign's Suggest, for parks: typing in WWFF, in My Fauna, or in Exchange during a
        // WWFF activation opens a list of matching parks with their names under the box. Up/Down
        // move, Enter or Tab or a click takes one, Esc closes. The list is built in code, one popup
        // shared by the three boxes.
        private System.Windows.Controls.Primitives.Popup parkPopup;
        private ListBox parkList;
        private Border parkFrame;
        private static readonly Brush ParkListTypingBrush = new SolidColorBrush(Color.FromRgb(0xE3, 0xF2, 0xFD));
        private TextBox parkTarget;
        private bool fillingPark;
        private const int MaxParkSuggestions = 30;

        private void WireParkSuggest(TextBox box)
        {
            box.PreviewKeyDown += ParkBox_PreviewKeyDown;
            box.LostKeyboardFocus += (s, e) => { if (parkTarget == box) CloseParkSuggestions(); };
        }

        private bool ParkSuggestApplies(TextBox box)
        {
            if (box == TB_WwffRef) return true;
            if (CastleBox(box)) return true;
            // My Fauna and Exchange are parks only while the activity is WWFF.
            return WwffExchangeOn && (box == TB_ActivitySigInfo || box == TB_Exchange);
        }

        // The box beside the Activity list is a castle number while Activity is COTA.
        private bool CastleBox(TextBox box)
        {
            return box == TB_ActivitySigInfo && IsCotaActivity && ActivityRow != null
                && ActivityRow.Visibility == Visibility.Visible;
        }

        private void UpdateParkSuggestions(TextBox box)
        {
            if (fillingPark || box == null) return;
            if (!box.IsKeyboardFocusWithin || !ParkSuggestApplies(box)) { if (parkTarget == box) CloseParkSuggestions(); return; }

            bool castles = CastleBox(box);
            if (castles ? !WcaDirectory.Loaded : !WwffDirectory.Loaded)
            {
                // First use: fetch the list, and answer this same typing once it is here.
                if (castles) WcaDirectory.EnsureLoaded(this, delegate { ApplyMyWwffColour(); UpdateParkSuggestions(box); });
                else WwffDirectory.EnsureLoaded(this, delegate { RefreshWwffColours(); UpdateParkSuggestions(box); });
                return;
            }
            if (!castles) WwffDirectory.EnsureLoaded(this, RefreshWwffColours);   // a no-op unless the list is old

            string typed = (box.Text ?? "").Trim();
            List<WwffDirectory.Park> matches = castles
                ? WcaDirectory.Suggest(typed, MaxParkSuggestions)
                : WwffDirectory.Suggest(typed, MaxParkSuggestions);
            // Nothing to offer, or the box already holds exactly the one park: no list.
            if (matches.Count == 0 || (matches.Count == 1 && string.Equals(matches[0].Ref, typed, StringComparison.OrdinalIgnoreCase)))
            {
                CloseParkSuggestions();
                return;
            }

            EnsureParkPopup();
            parkTarget = box;
            parkPopup.PlacementTarget = box;
            parkList.ItemsSource = matches;
            // Very light blue while what is typed is not yet a whole park, white once it is. Light
            // blue, not the box's pale red (tried, and he did not like it) - and lighter than the
            // #7FBFFF highlight, so the row Up/Down is on still stands out.
            bool whole = castles ? WcaDirectory.IsKnown(typed) == true
                                 : IsValidWwff(typed) && WwffDirectory.IsKnown(typed) != false;
            parkFrame.Background = whole ? Brushes.White : ParkListTypingBrush;
            parkList.SelectedIndex = 0;
            parkList.ScrollIntoView(parkList.SelectedItem);
            parkPopup.IsOpen = true;
        }

        private void EnsureParkPopup()
        {
            if (parkPopup != null) return;

            // Not focusable, list or rows: the cursor has to stay in the box being typed in.
            // ITS OWN HIGHLIGHT, the callsign list's blue. A list that never has the focus paints its
            // selected row in the "inactive" colour, and that was measured at #F2F2F2 - white on
            // white - so Up/Down moved the selection and nobody could see it move. #7FBFFF: a shade darker than
            // the callsign list's #A9D4FF, asked for by eye.
            var rowStyle = (Style)System.Windows.Markup.XamlReader.Parse(
                "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'" +
                " xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ListBoxItem'>" +
                "<Setter Property='Focusable' Value='False'/>" +
                "<Setter Property='Foreground' Value='Black'/>" +
                "<Setter Property='Template'><Setter.Value>" +
                "<ControlTemplate TargetType='ListBoxItem'>" +
                "<Border x:Name='Bd' Background='Transparent' Padding='4,2,8,2'><ContentPresenter/></Border>" +
                "<ControlTemplate.Triggers>" +
                "<Trigger Property='IsSelected' Value='True'><Setter TargetName='Bd' Property='Background' Value='#7FBFFF'/></Trigger>" +
                "</ControlTemplate.Triggers>" +
                "</ControlTemplate></Setter.Value></Setter></Style>");

            parkList = new ListBox
            {
                FontSize = 16,
                MaxHeight = 330,
                MinWidth = 260,
                MaxWidth = 560,
                Focusable = false,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                ItemContainerStyle = rowStyle
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(parkList, ScrollBarVisibility.Disabled);
            parkList.PreviewMouseLeftButtonUp += (s, e) =>
            {
                var item = ItemsControl.ContainerFromElement(parkList, e.OriginalSource as DependencyObject) as ListBoxItem;
                if (item == null) return;
                TakePark(item.DataContext as WwffDirectory.Park);
                e.Handled = true;
            };

            parkPopup = new System.Windows.Controls.Primitives.Popup
            {
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = true,
                AllowsTransparency = true,
                Child = parkFrame = new Border
                {
                    BorderBrush = Brushes.Gray,
                    BorderThickness = new Thickness(1),
                    Background = Brushes.White,
                    Child = parkList
                }
            };
        }

        private void CloseParkSuggestions()
        {
            if (parkPopup != null) parkPopup.IsOpen = false;
            parkTarget = null;
        }

        private void ParkBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (parkPopup == null || !parkPopup.IsOpen || parkTarget != sender || parkList.Items.Count == 0) return;
            switch (e.Key)
            {
                case System.Windows.Input.Key.Down:
                    parkList.SelectedIndex = Math.Min(parkList.SelectedIndex + 1, parkList.Items.Count - 1);
                    parkList.ScrollIntoView(parkList.SelectedItem);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Up:
                    parkList.SelectedIndex = Math.Max(parkList.SelectedIndex - 1, 0);
                    parkList.ScrollIntoView(parkList.SelectedItem);
                    e.Handled = true;
                    break;
                case System.Windows.Input.Key.Enter:
                case System.Windows.Input.Key.Tab:
                    TakePark(parkList.SelectedItem as WwffDirectory.Park);
                    // Enter is taken by the list; Tab still moves on to the next box as usual.
                    if (e.Key == System.Windows.Input.Key.Enter) e.Handled = true;
                    break;
                case System.Windows.Input.Key.Escape:
                    CloseParkSuggestions();
                    e.Handled = true;
                    break;
            }
        }

        private void TakePark(WwffDirectory.Park park)
        {
            TextBox box = parkTarget;
            CloseParkSuggestions();
            if (park == null || box == null) return;
            fillingPark = true;
            try
            {
                box.Text = park.Ref;
                box.CaretIndex = box.Text.Length;
            }
            finally { fillingPark = false; }
        }

        // ── A PARK THAT IS NOT ON THE LIST ───────────────────────────────────────────────────────────
        //
        // Right format, but no such park (or a deleted one) - a typo the format check cannot see,
        // like GIFF-1001 for GIFF-0101. Orange, not red: the list is refreshed monthly, and a park
        // added last week may truly exist; the tooltip says which list it was checked against.
        private static readonly Brush UnknownParkBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0xCC, 0x80));

        private static string ParkNotListedTip(string reference)
        {
            return reference + " is not on the WWFF park list. Check the number.";
        }

        private void RefreshWwffColours()
        {
            ApplyActivityBoxColour(TB_WwffRef);
            ApplyMyWwffColour();
        }

        private void SetActivityRowVisible(bool visible)
        {
            if (ActivityRow == null) return;
            ActivityRow.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

            // A CONTEST ENDS THE ACTIVATION. Somebody who opens a contest log is home again, not in the
            // park (his call, 2026-09-29), so WWFF and My Fauna are forgotten, not kept for later:
            // after the contest the row is empty, and a new activation starts from scratch.
            if (!visible && CB_ActivitySig != null
                && string.Equals((CB_ActivitySig.Text ?? "").Trim(), WwffListEntry, StringComparison.OrdinalIgnoreCase))
            {
                myWwffRef = "";
                try
                {
                    Properties.Settings.Default.LastMyWwffRef = "";
                    SettingsFlush.RequestSave();
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                // THE SELECTION TOO, not only the text. An editable ComboBox with text search off keeps
                // its selected line when only the text is emptied - measured: the list still held WWFF,
                // so picking WWFF again after the contest was "no change" and did nothing (his bug,
                // 2026-09-30: "the program refuses").
                CB_ActivitySig.SelectedIndex = -1;
                CB_ActivitySig.Text = "";   // saved as the remembered program by ActivitySig_TextChanged
            }

            // Called as a contest starts and as it ends: the panel's WWFF frequencies, its red WWFF
            // and the My Fauna layout all follow at once, not at the next radio report.
            ApplyWwffMode();
            try { radioPanel?.ShowWwffHint(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }
    }

    // ── THE WWFF PARK LIST, AND SUGGESTIONS FROM IT ─────────────────────────────────────────────────
    //
    // The official directory (wwff.co/wwff-data/wwff_directory.csv, read 2026-09-29: 68,861 rows -
    // 67,453 active, 1,374 deleted, 33 "national"; every real reference matches WwffPattern). It is
    // 24 MB, of which only the reference, the name and the locator are wanted, so it is boiled down
    // to a ~3 MB text file beside the log database and read from there. Refreshed when older than
    // RefreshDays, in the background - checked at every start (FillActivitySigList), for everybody.
    internal static class WwffDirectory
    {
        private const string Url = "https://wwff.co/wwff-data/wwff_directory.csv";
        private const int RefreshDays = 30;

        internal sealed class Park
        {
            public string Ref;
            public string Name;
            public string Locator;
            public override string ToString() { return Ref + "   " + Name; }
        }

        private static List<Park> _parks;                   // sorted by Ref, ordinal
        private static Dictionary<string, Park> _byRef;
        private static int _busy;                            // 1 while a load/download runs
        private static readonly List<Action> _waiting = new List<Action>();

        public static bool Loaded { get { return _parks != null; } }

        /// <summary>The list as it stands on disk, for Help > About: the number of parks and the day
        /// it was downloaded. False when it has never been downloaded.</summary>
        public static bool OnDisk(out int parks, out DateTime updated)
        {
            parks = 0;
            updated = DateTime.MinValue;
            try
            {
                string path = LocalPath;
                if (!System.IO.File.Exists(path)) return false;
                updated = System.IO.File.GetLastWriteTime(path);
                List<Park> loaded = _parks;
                if (loaded != null) parks = loaded.Count;
                else foreach (string line in System.IO.File.ReadLines(path)) if (line.Length > 0) parks++;
                return parks > 0;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private static string LocalPath
        {
            get
            {
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location);
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return System.IO.Path.Combine(appData, fvi.CompanyName, fvi.ProductName, "wwff_parks.txt");
            }
        }

        /// <summary>Loads the list (and downloads it when missing or old) off the UI thread; onReady
        /// runs on the window's thread once it is there. Safe to call as often as you like.</summary>
        public static void EnsureLoaded(Window owner, Action onReady)
        {
            string path = LocalPath;
            bool fresh = false;
            try { fresh = System.IO.File.Exists(path) && (DateTime.Now - System.IO.File.GetLastWriteTime(path)).TotalDays < RefreshDays; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (Loaded && (fresh || _triedDownload)) return;

            if (onReady != null) lock (_waiting) _waiting.Add(onReady);
            if (System.Threading.Interlocked.Exchange(ref _busy, 1) == 1) return;

            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    // What is on disk first, so suggestions work at once - and offline.
                    if (!Loaded && System.IO.File.Exists(path)) Use(ReadLocal(path));
                    if (!fresh && !_triedDownload)
                    {
                        // Once per run: a failed download is not retried on every keystroke.
                        _triedDownload = true;
                        List<Park> downloaded = Download();
                        // A short answer is a moved or broken link, never the real list.
                        if (downloaded != null && downloaded.Count > 10000)
                        {
                            WriteLocal(path, downloaded);
                            Use(downloaded);
                        }
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally { System.Threading.Interlocked.Exchange(ref _busy, 0); }

                Action[] calls;
                lock (_waiting) { calls = _waiting.ToArray(); _waiting.Clear(); }
                if (owner != null && calls.Length > 0)
                    owner.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        foreach (Action a in calls)
                            try { a(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }));
            });
        }

        private static bool _triedDownload;

        private static void Use(List<Park> parks)
        {
            parks.Sort((a, b) => string.CompareOrdinal(a.Ref, b.Ref));
            var byRef = new Dictionary<string, Park>(StringComparer.OrdinalIgnoreCase);
            foreach (Park p in parks) byRef[p.Ref] = p;
            _byRef = byRef;
            _parks = parks;
        }

        private static List<Park> ReadLocal(string path)
        {
            var list = new List<Park>();
            foreach (string line in System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8))
            {
                string[] f = line.Split('\t');
                if (f.Length < 2) continue;
                list.Add(new Park { Ref = f[0], Name = f[1], Locator = f.Length > 2 ? f[2] : "" });
            }
            return list;
        }

        private static void WriteLocal(string path, List<Park> parks)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            var sb = new System.Text.StringBuilder(parks.Count * 48);
            foreach (Park p in parks)
                sb.Append(p.Ref).Append('\t').Append(p.Name).Append('\t').Append(p.Locator).Append('\n');
            string tmp = path + ".new";
            System.IO.File.WriteAllText(tmp, sb.ToString(), System.Text.Encoding.UTF8);
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            System.IO.File.Move(tmp, path);
        }

        // Only the parks one can still work: "active", and the 33 "national" ones. Deleted parks and
        // the few junk rows ("Select-0001") are dropped.
        private static List<Park> Download()
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(3) })
            using (var stream = http.GetStreamAsync(Url).GetAwaiter().GetResult())
            using (var reader = new System.IO.StreamReader(stream, System.Text.Encoding.UTF8))
            {
                var list = new List<Park>();
                List<string> header = ReadCsvRow(reader);
                if (header == null) return null;
                int iRef = header.IndexOf("reference"), iStatus = header.IndexOf("status"),
                    iName = header.IndexOf("name"), iLoc = header.IndexOf("iaruLocator");
                if (iRef < 0 || iStatus < 0 || iName < 0) return null;

                List<string> row;
                while ((row = ReadCsvRow(reader)) != null)
                {
                    if (row.Count <= Math.Max(iRef, Math.Max(iStatus, iName))) continue;
                    string status = row[iStatus].Trim();
                    if (status != "active" && status != "national") continue;
                    string reference = row[iRef].Trim().ToUpperInvariant();
                    if (!MainWindow.IsValidWwff(reference)) continue;
                    string loc = iLoc >= 0 && iLoc < row.Count ? row[iLoc].Trim() : "";
                    if (loc == "-") loc = "";
                    list.Add(new Park
                    {
                        Ref = reference,
                        Name = row[iName].Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(),
                        Locator = loc
                    });
                }
                return list;
            }
        }

        // One CSV record: commas between fields, a field in double quotes may hold commas, line
        // breaks and "" for a quote. Null at the end of the file.
        private static List<string> ReadCsvRow(System.IO.TextReader r)
        {
            int c = r.Peek();
            if (c < 0) return null;
            var fields = new List<string>();
            var field = new System.Text.StringBuilder();
            bool quoted = false;
            while (true)
            {
                c = r.Read();
                if (c < 0) { fields.Add(field.ToString()); return fields; }
                char ch = (char)c;
                if (quoted)
                {
                    if (ch == '"')
                    {
                        if (r.Peek() == '"') { r.Read(); field.Append('"'); }
                        else quoted = false;
                    }
                    else field.Append(ch);
                }
                else if (ch == '"') quoted = true;
                else if (ch == ',') { fields.Add(field.ToString()); field.Clear(); }
                else if (ch == '\n') { fields.Add(field.ToString().TrimEnd('\r')); return fields; }
                else field.Append(ch);
            }
        }

        /// <summary>True/false once the list is loaded; null before, when nothing can be said.</summary>
        public static bool? IsKnown(string reference)
        {
            Dictionary<string, Park> byRef = _byRef;
            if (byRef == null) return null;
            return byRef.ContainsKey((reference ?? "").Trim());
        }

        public static Park Find(string reference)
        {
            Dictionary<string, Park> byRef = _byRef;
            Park p;
            return byRef != null && byRef.TryGetValue((reference ?? "").Trim(), out p) ? p : null;
        }

        /// <summary>Parks whose reference starts with what was typed; when that finds few and the
        /// typing has letters, parks whose NAME holds it as well ("HULA").</summary>
        public static List<Park> Suggest(string typed, int max)
        {
            var result = new List<Park>();
            List<Park> parks = _parks;
            string t = (typed ?? "").Trim().ToUpperInvariant();
            if (parks == null || t.Length == 0) return result;

            int lo = 0, hi = parks.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (string.CompareOrdinal(parks[mid].Ref, t) < 0) lo = mid + 1; else hi = mid;
            }
            for (int i = lo; i < parks.Count && result.Count < max; i++)
            {
                if (!parks[i].Ref.StartsWith(t, StringComparison.Ordinal)) break;
                result.Add(parks[i]);
            }

            bool hasLetters = false;
            foreach (char ch in t) if (char.IsLetter(ch)) { hasLetters = true; break; }
            if (result.Count < max && t.Length >= 3 && hasLetters)
            {
                foreach (Park p in parks)
                {
                    if (result.Count >= max) break;
                    if (p.Name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0 && !result.Contains(p))
                        result.Add(p);
                }
            }
            return result;
        }
    }

    // ── THE WCA CASTLE LIST (Activity = COTA) ───────────────────────────────────────────────────────
    //
    // The World Castles Award's own list (www.wcagroup.org/FORMS/WCALIST.xls, read 2026-10-14: 71,380
    // castles, one sheet per country, columns WCA number / national number / prefix / name /
    // location). An .xls cannot be read without a library, so it was boiled down once, at release
    // time, to Data\wca_castles.txt beside the program: "DL-00001<tab>name<tab>location". Updating it
    // means a new file in a new release. Suggestions reuse WwffDirectory.Park, so the same popup
    // serves both lists (Name = "castle, location").
    internal static class WcaDirectory
    {
        private static List<WwffDirectory.Park> _castles;     // sorted by Ref, ordinal
        private static Dictionary<string, WwffDirectory.Park> _byRef;
        private static int _busy;
        private static readonly List<Action> _waiting = new List<Action>();

        public static bool Loaded { get { return _castles != null; } }

        private static string FilePath
        {
            // Data\ beside the program (the 32-bit installer); the x64 installer has no Data folder
            // and puts it next to the program itself.
            get
            {
                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string inData = System.IO.Path.Combine(dir, "Data", "wca_castles.txt");
                return System.IO.File.Exists(inData) ? inData : System.IO.Path.Combine(dir, "wca_castles.txt");
            }
        }

        /// <summary>Reads the file off the UI thread; onReady runs on the window's thread once it is in.
        /// Safe to call as often as you like. A missing file simply leaves the list empty.</summary>
        public static void EnsureLoaded(Window owner, Action onReady)
        {
            if (Loaded) return;
            if (onReady != null) lock (_waiting) _waiting.Add(onReady);
            if (System.Threading.Interlocked.Exchange(ref _busy, 1) == 1) return;

            System.Threading.Tasks.Task.Run(delegate
            {
                try
                {
                    var list = new List<WwffDirectory.Park>(72000);
                    if (System.IO.File.Exists(FilePath))
                        foreach (string line in System.IO.File.ReadLines(FilePath, System.Text.Encoding.UTF8))
                        {
                            string[] f = line.Split('\t');
                            if (f.Length < 2) continue;
                            string where = f.Length > 2 ? f[2] : "";
                            list.Add(new WwffDirectory.Park
                            {
                                Ref = f[0],
                                Name = where.Length > 0 ? f[1] + ", " + where : f[1],
                                Locator = ""
                            });
                        }
                    list.Sort((a, b) => string.CompareOrdinal(a.Ref, b.Ref));
                    var byRef = new Dictionary<string, WwffDirectory.Park>(StringComparer.OrdinalIgnoreCase);
                    foreach (var c in list) byRef[c.Ref] = c;
                    _byRef = byRef;
                    _castles = list;
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally { System.Threading.Interlocked.Exchange(ref _busy, 0); }

                Action[] calls;
                lock (_waiting) { calls = _waiting.ToArray(); _waiting.Clear(); }
                if (owner != null && calls.Length > 0)
                    owner.Dispatcher.BeginInvoke(new Action(delegate
                    {
                        foreach (Action a in calls)
                            try { a(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }));
            });
        }

        /// <summary>The castle, or null when it is not on the list (or the list is not loaded).</summary>
        public static WwffDirectory.Park Find(string reference)
        {
            var byRef = _byRef;
            WwffDirectory.Park c;
            return byRef != null && byRef.TryGetValue((reference ?? "").Trim(), out c) ? c : null;
        }

        /// <summary>True/false once loaded and non-empty; null when nothing can be said.</summary>
        public static bool? IsKnown(string reference)
        {
            var byRef = _byRef;
            if (byRef == null || byRef.Count == 0) return null;
            return byRef.ContainsKey((reference ?? "").Trim());
        }

        /// <summary>Castles whose number starts with what was typed; with three or more characters
        /// holding a letter, castles whose NAME or place holds it as well.</summary>
        public static List<WwffDirectory.Park> Suggest(string typed, int max)
        {
            var result = new List<WwffDirectory.Park>();
            var castles = _castles;
            string t = (typed ?? "").Trim().ToUpperInvariant();
            if (castles == null || t.Length == 0) return result;

            int lo = 0, hi = castles.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (string.CompareOrdinal(castles[mid].Ref, t) < 0) lo = mid + 1; else hi = mid;
            }
            for (int i = lo; i < castles.Count && result.Count < max; i++)
            {
                if (!castles[i].Ref.StartsWith(t, StringComparison.Ordinal)) break;
                result.Add(castles[i]);
            }

            bool hasLetters = false;
            foreach (char ch in t) if (char.IsLetter(ch)) { hasLetters = true; break; }
            if (result.Count < max && t.Length >= 3 && hasLetters)
            {
                foreach (var c in castles)
                {
                    if (result.Count >= max) break;
                    if (c.Name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0 && !result.Contains(c))
                        result.Add(c);
                }
            }
            return result;
        }
    }
}
