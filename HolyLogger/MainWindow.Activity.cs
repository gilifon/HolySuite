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

        // Live checking as the operator types: a box holding something that is not a reference goes
        // pale red. Nothing is blocked here - the complaint, if any, comes once at Add time.
        private void ActivityBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            ApplyActivityBoxColour(sender as TextBox);
            if (sender == TB_WwffRef) UpdateParkSuggestions(TB_WwffRef);
            if (sender == TB_PotaRef) UpdateParkSuggestions(TB_PotaRef);
            if (sender == TB_SotaRef) UpdateParkSuggestions(TB_SotaRef);
            if (sender == TB_Iota) UpdateParkSuggestions(TB_Iota);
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
            string park = ActivityReference.IsValidWwff(ex) ? ex : ActivityReference.GuessWwff(ex);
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
                    : unknown ? ActivityReference.ParkNotListedTip(text)
                    : WwffBoxTip;
                if (unknown) { box.Background = UnknownParkBrush; return; }
            }
            if (box == TB_PotaRef)
            {
                string unknownPark = ok ? FirstUnlistedPota(text) : null;
                box.ToolTip = unknownPark != null ? unknownPark + " is not on the POTA park list. Check the number."
                    : ok && text.Length > 0 ? PotaNames(text) ?? PotaBoxTip
                    : PotaBoxTip;
                if (unknownPark != null) { box.Background = UnknownParkBrush; return; }
            }
            if (box == TB_SotaRef || box == TB_Iota)
            {
                bool sota = box == TB_SotaRef;
                ParkDirectory list = sota ? SotaDirectory.List : IotaDirectory.List;
                WwffDirectory.Park found = ok && text.Length > 0 ? list.Find(text) : null;
                bool unknown = ok && text.Length > 0 && list.IsKnown(text) == false;
                box.ToolTip = found != null ? found.Ref + " - " + found.Name
                    : unknown ? text + (sota ? " is not on the SOTA summit list." : " is not on the IOTA island list.") + " Check the number."
                    : sota ? SotaBoxTip : IotaBoxTip;
                if (unknown) { box.Background = UnknownParkBrush; return; }
            }
            if (!ok) { box.Background = BadReferenceBrush; return; }
            if (activityNormalBg != null) box.Background = activityNormalBg;
            else box.ClearValue(Control.BackgroundProperty);
        }

        private const string SotaBoxTip = "Summits on the Air: the summit reference - W2/WE-003, G/LD-003";
        private const string IotaBoxTip = "Islands on the Air: two letters for the continent, then three digits - EU-005";

        private const string PotaBoxTip = "Parks on the Air: the park reference - K-0001. Two parks at once are written K-0001,US-4578";

        // The first park of a POTA box (one park, or two at once with a comma) that is NOT on the POTA
        // list, or null when all are on it or the list is not loaded yet.
        private static string FirstUnlistedPota(string text)
        {
            foreach (string part in (text ?? "").Split(','))
            {
                string r = part.Trim();
                int at = r.IndexOf('@');            // US-0001@US-ME: the park is the part before @
                if (at > 0) r = r.Substring(0, at);
                if (r.Length > 0 && PotaDirectory.IsKnown(r) == false) return r;
            }
            return null;
        }

        // "US-0001 - Acadia National Park, US-ME", one line per park; null when none is on the list.
        private static string PotaNames(string text)
        {
            var lines = new List<string>();
            foreach (string part in (text ?? "").Split(','))
            {
                string r = part.Trim();
                int at = r.IndexOf('@');
                WwffDirectory.Park park = PotaDirectory.Find(at > 0 ? r.Substring(0, at) : r);
                if (park != null) lines.Add(park.Ref + " - " + park.Name);
            }
            return lines.Count > 0 ? string.Join(Environment.NewLine, lines.ToArray()) : null;
        }

        private const string WwffBoxTip = "World Wide Flora and Fauna: the nature-reserve reference - 4XFF-0016";

        private bool IsValidActivityBox(TextBox box, string text)
        {
            if (box == TB_Iota) return ActivityReference.IsValidIota(text);
            if (box == TB_SotaRef) return ActivityReference.IsValidSota(text);
            if (box == TB_PotaRef) return ActivityReference.IsValidPota(text);
            if (box == TB_WwffRef) return ActivityReference.IsValidWwff(text);
            return true;
        }

        // Everything on the row that is filled in but malformed, said in the operator's words. Empty
        // when the row is fine, which is the normal case.
        private List<string> ActivityComplaints()
        {
            var bad = new List<string>();
            if (!string.IsNullOrWhiteSpace(TB_Iota.Text) && !ActivityReference.IsValidIota(TB_Iota.Text))
                bad.Add("IOTA \"" + TB_Iota.Text.Trim() + "\" - an island reference looks like EU-005: two letters for the continent, then three digits.");
            if (!string.IsNullOrWhiteSpace(TB_SotaRef.Text) && !ActivityReference.IsValidSota(TB_SotaRef.Text))
                bad.Add("SOTA \"" + TB_SotaRef.Text.Trim() + "\" - a summit reference looks like W2/WE-003.");
            if (!string.IsNullOrWhiteSpace(TB_PotaRef.Text) && !ActivityReference.IsValidPota(TB_PotaRef.Text))
                bad.Add("POTA \"" + TB_PotaRef.Text.Trim() + "\" - a park reference looks like K-0001. Two parks at once are written K-0001,US-4578.");
            if (!string.IsNullOrWhiteSpace(TB_WwffRef.Text) && !ActivityReference.IsValidWwff(TB_WwffRef.Text))
                bad.Add(ActivityReference.WwffHowToFix("WWFF", TB_WwffRef.Text));
            if (IsWwffActivity && !string.IsNullOrWhiteSpace(TB_ActivitySigInfo.Text) && !ActivityReference.IsValidWwff(TB_ActivitySigInfo.Text))
                bad.Add(ActivityReference.WwffHowToFix("My Fauna", TB_ActivitySigInfo.Text));
            if (IsPotaActivity && !string.IsNullOrWhiteSpace(TB_ActivitySigInfo.Text) && !ActivityReference.IsValidPota(TB_ActivitySigInfo.Text))
                bad.Add("My Park \"" + TB_ActivitySigInfo.Text.Trim() + "\" - a park reference looks like US-0001. Two parks at once are written US-0001,US-0002.");
            return bad;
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

            // THE SAME FOR MY PARK in a POTA activation.
            if (IsPotaActivity && string.IsNullOrWhiteSpace(TB_ActivitySigInfo.Text))
            {
                bool logAnyway = HolyMessageBox.ShowConfirm(
                    "Your park is not typed in My Park."
                    + Environment.NewLine + Environment.NewLine
                    + "Type it there, e.g. US-0001, so this QSO counts for your activation.",
                    "My Park is empty", HolyMsgType.Warning, this, 0,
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
            // POTA HAS ITS OWN ADIF FIELDS TOO: the box is MY park, MY_POTA_REF. The other station's
            // park stays in the POTA box above (POTA_REF).
            qso.MyPotaRef = "";
            if (IsPotaActivity)
            {
                qso.MyPotaRef = (TB_ActivitySigInfo.Text ?? "").Trim();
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
            else if (!string.IsNullOrWhiteSpace(qso.MyPotaRef))
            {
                myPotaRef = qso.MyPotaRef.Trim();
                CB_ActivitySig.Text = PotaListEntry;
                TB_ActivitySigInfo.Text = myPotaRef;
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

        // ── MY PARK: the same, for Activity = POTA (LastMyPotaRef). Saved as ADIF MY_POTA_REF.
        private string myPotaRef = (Properties.Settings.Default.LastMyPotaRef ?? "").Trim();

        // Which of the "my reference" layouts the row is showing: "WWFF", "COTA", "POTA" or null.
        private string myModeShown;

        private void ApplyWwffMode()
        {
            if (TB_ActivitySigInfo == null || TB_MyWwffLabel == null) return;
            bool wwff = IsWwffActivity;
            string mode = wwff ? RadioPanelPresets.Wwff : IsCotaActivity ? RadioPanelPresets.Cota
                        : IsPotaActivity ? PotaListEntry : null;
            if (mode == myModeShown) { ApplyMyWwffColour(); return; }   // COTA's castle colour follows the activity too
            myModeShown = mode;
            if (L_WwffRef != null) L_WwffRef.FontWeight = wwff ? FontWeights.Bold : FontWeights.Normal;
            if (wwff) WwffDirectory.EnsureLoaded(this, RefreshWwffColours);
            if (mode == PotaListEntry) PotaDirectory.EnsureLoaded(this, RefreshWwffColours);
            if (mode == RadioPanelPresets.Cota) WcaDirectory.EnsureLoaded(this, ApplyMyWwffColour);

            if (mode != null)
            {
                bool cota = mode == RadioPanelPresets.Cota;
                bool pota = mode == PotaListEntry;
                string myTip = cota ? "Your own castle, e.g. DL-00001"
                             : pota ? "Your own POTA park, e.g. US-0001"
                             : "Your own WWFF park, e.g. 4XFF-0016";
                string myRef = cota ? myCastleRef : pota ? myPotaRef : myWwffRef;
                // Label, box and hint all 8px further right than the plain row, asked for by eye so
                // "My Fauna" does not crowd the list's chevron. "Castle" is a little wider than
                // "Fauna", so its box and hint start 5px further right.
                TB_MyWwffLabel.Inlines.Clear();
                TB_MyWwffLabel.Inlines.Add(new System.Windows.Documents.Bold(new System.Windows.Documents.Run("My")));
                TB_MyWwffLabel.Inlines.Add(new System.Windows.Documents.LineBreak());
                TB_MyWwffLabel.Inlines.Add(new System.Windows.Documents.Run(cota ? "Castle" : pota ? "Park" : "Fauna"));
                TB_MyWwffLabel.ToolTip = myTip;
                TB_MyWwffLabel.Visibility = Visibility.Visible;
                System.Windows.Controls.Canvas.SetLeft(TB_MyWwffLabel, 185);
                System.Windows.Controls.Canvas.SetLeft(TB_ActivitySigInfo, cota ? 238 : 233);
                System.Windows.Controls.Canvas.SetLeft(TB_ActivitySigHint, cota ? 348 : 343);
                TB_ActivitySigInfo.Width = 102;
                // POTA: room for a two-fer, US-0001,US-0002.
                TB_ActivitySigInfo.MaxLength = pota ? 60 : 20;
                TB_ActivitySigInfo.ToolTip = myTip;
                TB_ActivitySigInfo.Text = myRef;

                // The list's arrow inside the box's right end, for all three lists (castles too, his
                // wish 2026-12-22). The text stops short of it.
                bool parkList = true;
                if (Btn_MyParkList != null)
                {
                    Btn_MyParkList.Visibility = parkList ? Visibility.Visible : Visibility.Collapsed;
                    System.Windows.Controls.Canvas.SetLeft(Btn_MyParkList, (cota ? 238 : 233) + 102 - 17);
                }
                TB_ActivitySigInfo.Padding = parkList ? new Thickness(0, 0, 14, 0) : new Thickness(0);

                // None yet: the cursor goes straight to where it is typed. After the list has
                // closed, or the list takes the focus back.
                if (myRef.Length == 0)
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        try { if (myModeShown != null) TB_ActivitySigInfo.Focus(); }
                        catch (Exception swallowed) { Log.Swallow(swallowed); }
                    }), System.Windows.Threading.DispatcherPriority.Input);
            }
            else
            {
                TB_MyWwffLabel.Visibility = Visibility.Collapsed;
                if (Btn_MyParkList != null) Btn_MyParkList.Visibility = Visibility.Collapsed;
                TB_ActivitySigInfo.Padding = new Thickness(0);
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
            else if (IsPotaActivity && myModeShown == PotaListEntry)
            {
                myPotaRef = (TB_ActivitySigInfo.Text ?? "").Trim();
                try
                {
                    if (!string.Equals(Properties.Settings.Default.LastMyPotaRef, myPotaRef, StringComparison.Ordinal))
                    {
                        Properties.Settings.Default.LastMyPotaRef = myPotaRef;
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

        // THE WORDS BESIDE THE BOX: the NAME of my park (or castle) once it is on the list - "Acadia
        // National Park" says more than "POTA activation" (his idea, 2026-12-22). Two parks at once:
        // both names. Until then, what the program is. The whole name on hover when it is cut short.
        private void UpdateMyParkHint()
        {
            if (TB_ActivitySigHint == null) return;
            string typed = (CB_ActivitySig == null ? "" : CB_ActivitySig.Text ?? "").Trim();
            string text = TB_ActivitySigInfo == null ? "" : (TB_ActivitySigInfo.Text ?? "").Trim();
            string name = null;
            if (text.Length > 0)
            {
                if (IsWwffActivity)
                {
                    WwffDirectory.Park park = WwffDirectory.Find(text);
                    if (park != null) name = park.Name;
                }
                else if (IsPotaActivity)
                {
                    var names = new List<string>();
                    foreach (string part in text.Split(','))
                    {
                        string r = part.Trim();
                        int at = r.IndexOf('@');
                        WwffDirectory.Park park = PotaDirectory.Find(at > 0 ? r.Substring(0, at) : r);
                        if (park != null) names.Add(park.Name);
                    }
                    if (names.Count > 0) name = string.Join(" + ", names.ToArray());
                }
                else if (IsCotaActivity)
                {
                    WwffDirectory.Park castle = WcaDirectory.Find(text);
                    if (castle != null) name = castle.Name;
                }
                else if (SigList() != null)
                {
                    WwffDirectory.Park place = SigList().Find(text);
                    if (place != null) name = place.Name;
                }
            }
            if (name != null)
            {
                TB_ActivitySigHint.Text = name;
                TB_ActivitySigHint.ToolTip = name;
                return;
            }
            TB_ActivitySigHint.ToolTip = null;
            TB_ActivitySigHint.Text = string.Equals(typed, WwffListEntry, StringComparison.OrdinalIgnoreCase)
                ? "WWFF activation"
                : string.Equals(typed, PotaListEntry, StringComparison.OrdinalIgnoreCase)
                    ? "POTA activation"
                    : OtherActivityWindow.DescriptionOf(typed);
        }

        // Pale red while My Fauna holds something that is not a WWFF park, like the other boxes on the row.
        private void ApplyMyWwffColour()
        {
            if (TB_ActivitySigInfo == null) return;
            // The name beside the box follows every change of the box and of the lists.
            UpdateMyParkHint();
            string text = (TB_ActivitySigInfo.Text ?? "").Trim();
            // EMPTY IS RED TOO: an activation without my park is not an activation - the WWFF log needs
            // it on every QSO - so the empty box says "type me" until it is filled.
            bool bad = IsWwffActivity && (text.Length == 0 || !ActivityReference.IsValidWwff(text));
            if (IsWwffActivity)
            {
                // The red box explains itself on hover, with the corrected number when there is one.
                string guess = bad && text.Length > 0 ? ActivityReference.GuessWwff(text) : null;
                TB_ActivitySigInfo.ToolTip = !bad
                    ? "Your own WWFF park, e.g. 4XFF-0016"
                    : text.Length == 0
                        ? "Type your own WWFF park here, e.g. 4XFF-0016"
                        : "Write it as: country, FF, a dash, four digits - 4XFF-0016"
                          + (guess != null ? Environment.NewLine + "It is probably " + guess : "");
            }
            if (bad) { TB_ActivitySigInfo.Background = MyWwffMissingBrush; return; }
            // MY PARK in POTA: the same strong red while it is empty or not a park reference.
            if (IsPotaActivity)
            {
                if (text.Length == 0 || !ActivityReference.IsValidPota(text))
                {
                    TB_ActivitySigInfo.ToolTip = text.Length == 0
                        ? "Type your own POTA park here, e.g. US-0001"
                        : "Write it as: country, a dash, four or five digits - US-0001";
                    TB_ActivitySigInfo.Background = MyWwffMissingBrush;
                    return;
                }
                string unlisted = FirstUnlistedPota(text);
                if (unlisted != null)
                {
                    TB_ActivitySigInfo.ToolTip = unlisted + " is not on the POTA park list. Check the number.";
                    TB_ActivitySigInfo.Background = UnknownParkBrush;
                    return;
                }
                string names = PotaNames(text);
                TB_ActivitySigInfo.ToolTip = names != null ? "Your park: " + names : "Your own POTA park, e.g. US-0001";
            }
            if (IsCotaActivity)
            {
                // MY castle, like My Fauna: the strong red while it is empty or not a castle number,
                // its name on hover, orange when it is not on the WCA list (a typo, or a castle added
                // since this release's list).
                WcaDirectory.EnsureLoaded(this, ApplyMyWwffColour);
                if (text.Length == 0 || !ActivityReference.IsValidCastle(text))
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
                    TB_ActivitySigInfo.ToolTip = ActivityReference.ParkNotListedTip(text);
                    TB_ActivitySigInfo.Background = UnknownParkBrush;
                    return;
                }
            }

            // GMA, MOTA, LIGHTHOUSES: the list's arrow in the box, the name on hover, orange when the
            // number is not on the list. The list is fetched the first time the program is chosen.
            ParkDirectory sigList = SigList();
            if (myModeShown == null && Btn_MyParkList != null)
            {
                Btn_MyParkList.Visibility = sigList != null ? Visibility.Visible : Visibility.Collapsed;
                System.Windows.Controls.Canvas.SetLeft(Btn_MyParkList, 177 + 150 - 17);
                TB_ActivitySigInfo.Padding = sigList != null ? new Thickness(0, 0, 14, 0) : new Thickness(0);
            }
            if (sigList != null)
            {
                if (!sigList.Loaded) sigList.EnsureLoaded(this, ApplyMyWwffColour);
                WwffDirectory.Park place = text.Length > 0 ? sigList.Find(text) : null;
                if (place != null) TB_ActivitySigInfo.ToolTip = place.Ref + " - " + place.Name;
                else if (text.Length > 0 && sigList.IsKnown(text) == false)
                {
                    TB_ActivitySigInfo.ToolTip = text + " is not on the " + (CB_ActivitySig.Text ?? "").Trim().ToUpperInvariant() + " list. Check the number.";
                    TB_ActivitySigInfo.Background = UnknownParkBrush;
                    return;
                }
                else TB_ActivitySigInfo.ToolTip = "The reference within that activity - pick it from the list";
            }

            // MY PARK FAR FROM MY LOCATOR: the same red, for as long as they do not match, and a
            // message once (his rule, 2026-12-22).
            string far = FarParkMessage(text);
            if (far != null)
            {
                TB_ActivitySigInfo.ToolTip = far;
                TB_ActivitySigInfo.Background = MyWwffMissingBrush;
                WarnFarParkOnce(text, far);
                return;
            }
            if (activityNormalBg != null) TB_ActivitySigInfo.Background = activityNormalBg;
            else TB_ActivitySigInfo.ClearValue(Control.BackgroundProperty);
        }

        // What to tell the operator when my park (WWFF or POTA; every park of a POTA two-fer) is more
        // than 50 km from my own locator - or null when they match, or nothing can be said (no
        // locator, park not on the list, a castle - the castle list has no places).
        private string FarParkMessage(string text)
        {
            if (text.Length == 0) return null;
            string myLoc = MyLocatorNow();
            var refs = new List<string>();
            if (IsWwffActivity) refs.Add(text);
            else if (IsPotaActivity)
                foreach (string part in text.Split(','))
                {
                    string r = part.Trim();
                    int at = r.IndexOf('@');
                    refs.Add(at > 0 ? r.Substring(0, at) : r);
                }
            foreach (string r in refs)
            {
                WwffDirectory.Park park = IsWwffActivity ? WwffDirectory.Find(r) : PotaDirectory.Find(r);
                int km;
                if (park != null && ActivityReference.IsFarFromPark(myLoc, park.Locator, out km))
                    return park.Ref + " is " + km.ToString("N0") + " km from your locator " + myLoc.ToUpperInvariant() + "."
                        + Environment.NewLine + "Check your locator or your park.";
            }
            return null;
        }

        // The message once for each park and locator pair, and never while either box is being typed
        // in - half a park number, or half a locator, is not a mistake yet.
        private string farParkWarned;

        private void WarnFarParkOnce(string park, string message)
        {
            string key = park.ToUpperInvariant() + "|" + MyLocatorNow().ToUpperInvariant();
            if (key == farParkWarned || !IsLoaded) return;
            if (TB_ActivitySigInfo.IsKeyboardFocusWithin || (TB_MyLocator != null && TB_MyLocator.IsKeyboardFocusWithin)) return;
            farParkWarned = key;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                try
                {
                    // Still true when it is shown: the box may have changed in between.
                    if (FarParkMessage((TB_ActivitySigInfo.Text ?? "").Trim()) == null) return;
                    HolyMessageBox.ShowWarning(message, "Park and locator do not match", this, fitLongestLine: true);
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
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
            if (!IsWwffActivity && !IsCotaActivity && !IsPotaActivity) TB_ActivitySigInfo.Clear();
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
                new KeyValuePair<string, string>(WwffListEntry, "World Wide Flora and Fauna activation"),
                // Under WWFF. Picking it says "I am activating a POTA park": the box beside the list
                // becomes My Park (ADIF MY_POTA_REF).
                new KeyValuePair<string, string>(PotaListEntry, "Parks on the Air activation")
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
                // The POTA list the same way.
                PotaDirectory.EnsureLoaded(this, RefreshWwffColours);
            };
            parkListTimer.Start();

            WireParkSuggest(TB_WwffRef);
            WireParkSuggest(TB_PotaRef);
            WireParkSuggest(TB_SotaRef);
            WireParkSuggest(TB_Iota);

            // THE LIST'S ARROW in the four boxes for the other station's reference too (his wish,
            // 2026-12-22: an arrow wherever there is a list). Only while the box is EMPTY: the
            // boxes are just wide enough for a reference, and an arrow over one would hide its end.
            // Once something is typed, the list follows the typing anyway.
            AddListArrow(TB_Iota, IotaDirectory.List);
            AddListArrow(TB_SotaRef, SotaDirectory.List);
            AddListArrow(TB_PotaRef, PotaDirectory.List);
            AddListArrow(TB_WwffRef, WwffDirectory.List);
            WireParkSuggest(TB_ActivitySigInfo);
            // Park and locator are compared again as either one changes, and the message comes when
            // the operator leaves the box.
            TB_ActivitySigInfo.LostKeyboardFocus += (s, e) => ApplyMyWwffColour();
            if (TB_MyLocator != null)
            {
                TB_MyLocator.TextChanged += (s, e) => ApplyMyWwffColour();
                TB_MyLocator.LostKeyboardFocus += (s, e) => ApplyMyWwffColour();
            }
            // A CLICK into an empty My Park or My Fauna: the parks near me show, before any typing.
            // A click only, not the focus: the program itself puts the cursor in the empty box at
            // start, and the list must not be open when HolyLogger opens (his bug, 2026-12-22).
            TB_ActivitySigInfo.PreviewMouseLeftButtonUp += (s, e) =>
            {
                if ((TB_ActivitySigInfo.Text ?? "").Trim().Length == 0
                    && !(parkPopup != null && parkPopup.IsOpen && parkTarget == TB_ActivitySigInfo))
                    UpdateParkSuggestions(TB_ActivitySigInfo, true);
            };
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

            UpdateMyParkHint();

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

        private const string PotaListEntry = "POTA";

        /// <summary>True while Activity is POTA (Parks on the Air) - the box beside the list is then My Park.</summary>
        internal bool IsPotaActivity
        {
            get
            {
                // A contest turns it off, as it does WWFF.
                if (Properties.Settings.Default.ContestMode) return false;
                string now = CB_ActivitySig == null ? "" : (CB_ActivitySig.Text ?? "").Trim();
                return string.Equals(now, PotaListEntry, StringComparison.OrdinalIgnoreCase);
            }
        }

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
        // The places NEAREST me, shown in an empty box: the first 30 are plenty.
        private const int MaxParkSuggestions = 30;
        // What I TYPE shows every match, with the list's scroll bar - he asked for all of them
        // (30 hid most of Germany's 7,141 GMA summits behind "DA").
        private const int AllParkMatches = int.MaxValue;

        private void WireParkSuggest(TextBox box)
        {
            box.PreviewKeyDown += ParkBox_PreviewKeyDown;
            box.LostKeyboardFocus += (s, e) => { if (parkTarget == box) CloseParkSuggestions(); };
        }

        private bool ParkSuggestApplies(TextBox box)
        {
            if (box == TB_WwffRef) return true;
            if (CastleBox(box)) return true;
            if (PotaBox(box)) return true;
            if (box == TB_SotaRef || box == TB_Iota) return true;
            if (box == TB_ActivitySigInfo && SigList() != null) return true;
            // My Fauna and Exchange are parks only while the activity is WWFF.
            return WwffExchangeOn && (box == TB_ActivitySigInfo || box == TB_Exchange);
        }

        // The list of the program chosen in Activity, for the box beside it (GMA, MOTA, the lighthouses),
        // or null. Not for WWFF, POTA and COTA: those boxes are MY reference and have their own lists.
        private ParkDirectory SigList()
        {
            if (IsWwffActivity || IsPotaActivity || IsCotaActivity || Properties.Settings.Default.ContestMode) return null;
            if (ActivityRow == null || ActivityRow.Visibility != Visibility.Visible) return null;
            return OtherActivityLists.For(CB_ActivitySig == null ? "" : CB_ActivitySig.Text);
        }

        // The box beside the Activity list is a castle number while Activity is COTA.
        private bool CastleBox(TextBox box)
        {
            return box == TB_ActivitySigInfo && IsCotaActivity && ActivityRow != null
                && ActivityRow.Visibility == Visibility.Visible;
        }

        // The POTA box, and the box beside the Activity list while Activity is POTA (My Park).
        private bool PotaBox(TextBox box)
        {
            if (box == TB_PotaRef) return true;
            return box == TB_ActivitySigInfo && IsPotaActivity && ActivityRow != null
                && ActivityRow.Visibility == Visibility.Visible;
        }

        // In a POTA box only the LAST park is being typed: "US-0001,US-00" asks about "US-00".
        private static string LastPotaPart(string text)
        {
            string t = text ?? "";
            int comma = t.LastIndexOf(',');
            return (comma >= 0 ? t.Substring(comma + 1) : t).Trim();
        }

        // showNearest: an empty My Park / My Fauna shows the parks near me. Only when the operator
        // asked - a click in the box or on its arrow - never because the box was filled or focused
        // by the program (the list was open when HolyLogger started, his bug 2026-12-22).
        private void UpdateParkSuggestions(TextBox box, bool showNearest = false)
        {
            if (fillingPark || box == null) return;
            if (!box.IsKeyboardFocusWithin || !ParkSuggestApplies(box)) { if (parkTarget == box) CloseParkSuggestions(); return; }

            // POTA, SOTA and IOTA: one way for all three lists.
            ParkDirectory dir = PotaBox(box) ? PotaDirectory.List
                              : box == TB_SotaRef ? SotaDirectory.List
                              : box == TB_Iota ? IotaDirectory.List
                              : box == TB_ActivitySigInfo ? SigList() : null;
            if (dir != null)
            {
                if (!dir.Loaded)
                {
                    dir.EnsureLoaded(this, delegate { RefreshWwffColours(); UpdateParkSuggestions(box, showNearest); });
                    return;
                }
                dir.EnsureLoaded(this, RefreshWwffColours);   // a no-op unless the list is old
                string part = LastPotaPart(box.Text);
                // MY PARK EMPTY: the parks closest to my own locator, so it is plain there is a
                // ready list to pick from (his idea, 2026-12-22). Typing goes on as before.
                if (box == TB_ActivitySigInfo && part.Length == 0)
                {
                    if (showNearest && !PotaBox(box)) ShowNearestFor(box, dir);
                    else if (showNearest) ShowNearestParks(box, PotaDirectory.Nearest(MyLocatorNow(), MaxParkSuggestions));
                    else CloseParkSuggestions();
                    return;
                }
                List<WwffDirectory.Park> found = dir.Suggest(part, AllParkMatches);
                if (found.Count == 0 || (found.Count == 1 && string.Equals(found[0].Ref, part, StringComparison.OrdinalIgnoreCase)))
                {
                    CloseParkSuggestions();
                    return;
                }
                ShowParkSuggestions(box, found, dir.IsKnown(part) == true);
                return;
            }

            bool castles = CastleBox(box);
            if (castles ? !WcaDirectory.Loaded : !WwffDirectory.Loaded)
            {
                // First use: fetch the list, and answer this same typing once it is here.
                if (castles) WcaDirectory.EnsureLoaded(this, delegate { ApplyMyWwffColour(); UpdateParkSuggestions(box); });
                else WwffDirectory.EnsureLoaded(this, delegate { RefreshWwffColours(); UpdateParkSuggestions(box, showNearest); });
                return;
            }
            if (!castles) WwffDirectory.EnsureLoaded(this, RefreshWwffColours);   // a no-op unless the list is old

            string typed = (box.Text ?? "").Trim();
            // MY FAUNA EMPTY: the parks closest to my own locator, as for My Park.
            if (!castles && box == TB_ActivitySigInfo && typed.Length == 0)
            {
                if (showNearest) ShowNearestParks(box, WwffDirectory.Nearest(MyLocatorNow(), MaxParkSuggestions));
                else CloseParkSuggestions();
                return;
            }
            List<WwffDirectory.Park> matches = castles
                ? WcaDirectory.Suggest(typed, AllParkMatches)
                : WwffDirectory.Suggest(typed, AllParkMatches);
            // Nothing to offer, or the box already holds exactly the one park: no list.
            if (matches.Count == 0 || (matches.Count == 1 && string.Equals(matches[0].Ref, typed, StringComparison.OrdinalIgnoreCase)))
            {
                CloseParkSuggestions();
                return;
            }

            bool whole = castles ? WcaDirectory.IsKnown(typed) == true
                                 : ActivityReference.IsValidWwff(typed) && WwffDirectory.IsKnown(typed) != false;
            ShowParkSuggestions(box, matches, whole);
        }

        // THE ARROW IN MY FAUNA / MY PARK: opens the park list, or closes it when it is open. An empty
        // box shows the parks nearest my locator; a filled one shows them too, so the park can be
        // changed from the list. Typing still narrows it as before.
        private void MyParkList_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            e.Handled = true;
            bool wasOpen = parkPopup != null && parkPopup.IsOpen && parkTarget == TB_ActivitySigInfo;
            if (wasOpen) { CloseParkSuggestions(); return; }
            TB_ActivitySigInfo.Focus();
            if (!ParkSuggestApplies(TB_ActivitySigInfo)) return;
            // GMA, MOTA, lighthouses: the places nearest the other station, or me.
            ParkDirectory sig = SigList();
            if (sig != null)
            {
                if (!sig.Loaded) { sig.EnsureLoaded(this, delegate { ApplyMyWwffColour(); ShowNearestFor(TB_ActivitySigInfo, sig); }); return; }
                ShowNearestFor(TB_ActivitySigInfo, sig);
                return;
            }
            // MY CASTLE: the castle list has no places, so the castles of my own country instead.
            if (CastleBox(TB_ActivitySigInfo))
            {
                string myCall = TB_MyCallsign == null ? "" : (TB_MyCallsign.Text ?? "").Trim();
                if (!WcaDirectory.Loaded)
                {
                    WcaDirectory.EnsureLoaded(this, delegate
                    {
                        if (TB_ActivitySigInfo.IsKeyboardFocusWithin)
                            ShowNearestParks(TB_ActivitySigInfo, WcaDirectory.OfCountry(myCall, MaxParkSuggestions));
                    });
                    return;
                }
                ShowNearestParks(TB_ActivitySigInfo, WcaDirectory.OfCountry(myCall, MaxParkSuggestions));
                return;
            }
            bool pota = PotaBox(TB_ActivitySigInfo);
            if (pota ? !PotaDirectory.Loaded : !WwffDirectory.Loaded)
            {
                UpdateParkSuggestions(TB_ActivitySigInfo, true);    // loads the list first
                return;
            }
            ShowNearestParks(TB_ActivitySigInfo, pota ? PotaDirectory.Nearest(MyLocatorNow(), MaxParkSuggestions)
                                                      : WwffDirectory.Nearest(MyLocatorNow(), MaxParkSuggestions));
        }

        // An arrow inside the right end of an empty box. A click shows the places nearest the other
        // station's locator, or mine when his is not known.
        private void AddListArrow(TextBox box, ParkDirectory list)
        {
            var canvas = box == null ? null : box.Parent as System.Windows.Controls.Canvas;
            if (canvas == null) return;
            var arrow = new Border
            {
                Width = 16, Height = box.Height - 2, Background = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand,
                ToolTip = "Pick from the list",
                Child = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 0,0 L 8,0 L 4,4.5 Z"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    SnapsToDevicePixels = true
                }
            };
            ((System.Windows.Shapes.Path)arrow.Child).SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "TextBrush");
            System.Windows.Controls.Canvas.SetLeft(arrow, System.Windows.Controls.Canvas.GetLeft(box) + box.Width - 17);
            System.Windows.Controls.Canvas.SetTop(arrow, System.Windows.Controls.Canvas.GetTop(box) + 1);
            Panel.SetZIndex(arrow, Panel.GetZIndex(box) + 1);
            canvas.Children.Add(arrow);

            Action follow = () => arrow.Visibility = (box.Text ?? "").Trim().Length == 0 && box.IsVisible
                ? Visibility.Visible : Visibility.Collapsed;
            box.TextChanged += (s, e) => follow();
            box.IsVisibleChanged += (s, e) => follow();
            follow();

            arrow.PreviewMouseLeftButtonDown += (s, e) =>
            {
                e.Handled = true;
                if (parkPopup != null && parkPopup.IsOpen && parkTarget == box) { CloseParkSuggestions(); return; }
                box.Focus();
                if (!list.Loaded)
                {
                    list.EnsureLoaded(this, delegate { RefreshWwffColours(); ShowNearestFor(box, list); });
                    return;
                }
                ShowNearestFor(box, list);
            };
        }

        private void ShowNearestFor(TextBox box, ParkDirectory list)
        {
            if (!box.IsKeyboardFocusWithin) return;
            string his = TB_DXLocator == null ? "" : (TB_DXLocator.Text ?? "").Trim();
            string from = HolyParser.MaidenheadLocator.IsValidLocator(his) ? his : MyLocatorNow();
            ShowNearestParks(box, list.Nearest(from, MaxParkSuggestions));
        }

        // My own locator, as typed in the station boxes.
        private string MyLocatorNow()
        {
            return TB_MyLocator == null ? "" : (TB_MyLocator.Text ?? "").Trim();
        }

        private void ShowNearestParks(TextBox box, List<WwffDirectory.Park> near)
        {
            if (near.Count == 0) { CloseParkSuggestions(); return; }
            ShowParkSuggestions(box, near, false);
            // NO ROW CHOSEN: Tab out of the empty box must not put a park in it. Down picks the first.
            parkList.SelectedIndex = -1;
        }

        private void ShowParkSuggestions(TextBox box, List<WwffDirectory.Park> matches, bool whole)
        {
            EnsureParkPopup();
            parkTarget = box;
            parkPopup.PlacementTarget = box;
            parkList.ItemsSource = matches;
            // Very light blue while what is typed is not yet a whole park, white once it is. Light
            // blue, not the box's pale red (tried, and he did not like it) - and lighter than the
            // #7FBFFF highlight, so the row Up/Down is on still stands out.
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
            // Every match can be tens of thousands of rows: build only the rows on screen.
            ScrollViewer.SetVerticalScrollBarVisibility(parkList, ScrollBarVisibility.Auto);
            ScrollViewer.SetCanContentScroll(parkList, true);
            VirtualizingPanel.SetIsVirtualizing(parkList, true);
            VirtualizingPanel.SetVirtualizationMode(parkList, VirtualizationMode.Recycling);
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
                // POTA: only the last park is replaced, so a two-fer keeps its first park.
                string text = box.Text ?? "";
                int comma = text.LastIndexOf(',');
                box.Text = PotaBox(box) && comma >= 0 ? text.Substring(0, comma + 1) + park.Ref : park.Ref;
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

        private void RefreshWwffColours()
        {
            ApplyActivityBoxColour(TB_WwffRef);
            ApplyActivityBoxColour(TB_PotaRef);
            ApplyActivityBoxColour(TB_SotaRef);
            ApplyActivityBoxColour(TB_Iota);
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
                && (string.Equals((CB_ActivitySig.Text ?? "").Trim(), WwffListEntry, StringComparison.OrdinalIgnoreCase)
                    || string.Equals((CB_ActivitySig.Text ?? "").Trim(), PotaListEntry, StringComparison.OrdinalIgnoreCase)))
            {
                // POTA the same way: a contest ends the park activation.
                bool wasPota = string.Equals((CB_ActivitySig.Text ?? "").Trim(), PotaListEntry, StringComparison.OrdinalIgnoreCase);
                if (wasPota) myPotaRef = ""; else myWwffRef = "";
                try
                {
                    if (wasPota) Properties.Settings.Default.LastMyPotaRef = "";
                    else Properties.Settings.Default.LastMyWwffRef = "";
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
        internal sealed class Park
        {
            public string Ref;
            public string Name;
            public string Locator;
            public override string ToString() { return Ref + "   " + Name; }
        }

        // Only the parks one can still work: "active", and the 33 "national" ones. Deleted parks and
        // the few junk rows ("Select-0001") are dropped.
        internal static readonly ParkDirectory List = ParkDirectory.FromCsv(
            "https://wwff.co/wwff-data/wwff_directory.csv", "wwff_parks.txt", 10000, 0,
            delegate (List<string> header, List<string> row)
            {
                int iRef = header.IndexOf("reference"), iStatus = header.IndexOf("status"),
                    iName = header.IndexOf("name"), iLoc = header.IndexOf("iaruLocator");
                if (iRef < 0 || iStatus < 0 || iName < 0) return null;
                if (row.Count <= Math.Max(iRef, Math.Max(iStatus, iName))) return null;
                string status = row[iStatus].Trim();
                if (status != "active" && status != "national") return null;
                string reference = row[iRef].Trim().ToUpperInvariant();
                if (!ActivityReference.IsValidWwff(reference)) return null;
                string loc = iLoc >= 0 && iLoc < row.Count ? row[iLoc].Trim() : "";
                if (loc == "-") loc = "";
                return new Park { Ref = reference, Name = ParkDirectory.OneLine(row[iName]), Locator = loc };
            });

        public static bool Loaded { get { return List.Loaded; } }
        public static bool OnDisk(out int parks, out DateTime updated) { return List.OnDisk(out parks, out updated); }
        public static void EnsureLoaded(Window owner, Action onReady) { List.EnsureLoaded(owner, onReady); }
        public static bool? IsKnown(string reference) { return List.IsKnown(reference); }
        public static Park Find(string reference) { return List.Find(reference); }
        public static List<Park> Suggest(string typed, int max) { return List.Suggest(typed, max); }
        public static List<Park> Nearest(string myLocator, int max) { return List.Nearest(myLocator, max); }
    }

    // ── THE POTA PARK LIST (Activity = POTA, and the POTA box) ──────────────────────────────────────
    //
    // POTA's own list of every park (pota.app/all_parks_ext.csv, read 2026-12-22: 10.6 MB, columns
    // reference, name, active, entityId, locationDesc, latitude, longitude, grid). Kept and refreshed
    // exactly like the WWFF list. The name shown is the park's name and where it is ("US-ME").
    internal static class PotaDirectory
    {
        internal static readonly ParkDirectory List = ParkDirectory.FromCsv(
            "https://pota.app/all_parks_ext.csv", "pota_parks.txt", 10000, 0,
            delegate (List<string> header, List<string> row)
            {
                int iRef = header.IndexOf("reference"), iActive = header.IndexOf("active"),
                    iName = header.IndexOf("name"), iWhere = header.IndexOf("locationDesc"),
                    iGrid = header.IndexOf("grid");
                if (iRef < 0 || iName < 0) return null;
                if (row.Count <= Math.Max(iRef, iName)) return null;
                // Parks that are no longer active cannot be worked.
                if (iActive >= 0 && iActive < row.Count && row[iActive].Trim() == "0") return null;
                string reference = row[iRef].Trim().ToUpperInvariant();
                if (!ActivityReference.PotaPattern.IsMatch(reference)) return null;
                string where = iWhere >= 0 && iWhere < row.Count ? ParkDirectory.OneLine(row[iWhere]) : "";
                string name = ParkDirectory.OneLine(row[iName]);
                return new WwffDirectory.Park
                {
                    Ref = reference,
                    Name = where.Length > 0 ? name + ", " + where : name,
                    Locator = iGrid >= 0 && iGrid < row.Count ? row[iGrid].Trim() : ""
                };
            });

        public static bool Loaded { get { return List.Loaded; } }
        public static bool OnDisk(out int parks, out DateTime updated) { return List.OnDisk(out parks, out updated); }
        public static void EnsureLoaded(Window owner, Action onReady) { List.EnsureLoaded(owner, onReady); }
        public static bool? IsKnown(string reference) { return List.IsKnown(reference); }
        public static WwffDirectory.Park Find(string reference) { return List.Find(reference); }
        public static List<WwffDirectory.Park> Suggest(string typed, int max) { return List.Suggest(typed, max); }
        public static List<WwffDirectory.Park> Nearest(string myLocator, int max) { return List.Nearest(myLocator, max); }
        // For tests: the list from a CSV text, as the download gives it.
        internal static void UseCsv(System.IO.TextReader csv) { List.UseCsv(csv); }
    }

    // ── THE SOTA SUMMIT LIST (the SOTA box) ─────────────────────────────────────────────────────────
    //
    // SOTA's own list of every summit (storage.sota.org.uk/summitslist.csv, read 2026-12-22: 25 MB).
    // Its first line is a title ("SOTA Summits List (Date=...)"), then the header: SummitCode,
    // AssociationName, RegionName, SummitName, AltM, ..., Longitude, Latitude, ..., ValidFrom, ValidTo.
    // A summit whose ValidTo has passed is no longer in the program and is left out. Downloaded only
    // when the SOTA box is first typed in - most operators never use it.
    internal static class SotaDirectory
    {
        internal static readonly ParkDirectory List = ParkDirectory.FromCsv(
            "https://storage.sota.org.uk/summitslist.csv", "sota_summits.txt", 10000, 1,
            delegate (List<string> header, List<string> row)
            {
                int iRef = header.IndexOf("SummitCode"), iName = header.IndexOf("SummitName"),
                    iRegion = header.IndexOf("RegionName"), iAlt = header.IndexOf("AltM"),
                    iLon = header.IndexOf("Longitude"), iLat = header.IndexOf("Latitude"),
                    iTo = header.IndexOf("ValidTo");
                if (iRef < 0 || iName < 0) return null;
                if (row.Count <= Math.Max(iRef, iName)) return null;
                string reference = row[iRef].Trim().ToUpperInvariant();
                if (!ActivityReference.IsValidSota(reference)) return null;
                DateTime until;
                if (iTo >= 0 && iTo < row.Count
                    && DateTime.TryParseExact(row[iTo].Trim(), "dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture,
                                              System.Globalization.DateTimeStyles.None, out until)
                    && until < DateTime.Today) return null;
                string name = ParkDirectory.OneLine(row[iName]);
                string alt = iAlt >= 0 && iAlt < row.Count ? row[iAlt].Trim() : "";
                string region = iRegion >= 0 && iRegion < row.Count ? ParkDirectory.OneLine(row[iRegion]) : "";
                if (alt.Length > 0) name += " " + alt + " m";
                if (region.Length > 0) name += ", " + region;
                return new WwffDirectory.Park
                {
                    Ref = reference,
                    Name = name,
                    Locator = ParkDirectory.LocatorOf(iLat >= 0 && iLat < row.Count ? row[iLat] : null,
                                                      iLon >= 0 && iLon < row.Count ? row[iLon] : null)
                };
            });
    }

    // ── THE IOTA ISLAND LIST (the IOTA box) ─────────────────────────────────────────────────────────
    //
    // IOTA's own list of every island group (iota-world.org, fulllist.json, read 2026-12-22: 1,178
    // groups, 1.4 MB). JSON, not CSV: refno ("AF-001"), name, and the group's box of latitude and
    // longitude, whose middle is used for "nearest". Downloaded only when the IOTA box is first typed in.
    internal static class IotaDirectory
    {
        internal static readonly ParkDirectory List = new ParkDirectory(
            "https://www.iota-world.org/islands-on-the-air/downloads/download-file.html?path=fulllist.json",
            "iota_islands.txt", 1000, ParseJson);

        internal static List<WwffDirectory.Park> ParseJson(System.IO.TextReader reader)
        {
            var list = new List<WwffDirectory.Park>();
            var groups = Newtonsoft.Json.Linq.JArray.Parse(reader.ReadToEnd());
            foreach (Newtonsoft.Json.Linq.JToken g in groups)
            {
                string reference = ((string)g["refno"] ?? "").Trim().ToUpperInvariant();
                if (!ActivityReference.IsValidIota(reference)) continue;
                double a, b, c, d;
                string loc = "";
                if (double.TryParse((string)g["latitude_min"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a)
                    && double.TryParse((string)g["latitude_max"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out b)
                    && double.TryParse((string)g["longitude_min"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out c)
                    && double.TryParse((string)g["longitude_max"], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
                    loc = ParkDirectory.LocatorOf(((a + b) / 2).ToString(System.Globalization.CultureInfo.InvariantCulture),
                                                  ((c + d) / 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
                list.Add(new WwffDirectory.Park { Ref = reference, Name = ParkDirectory.OneLine((string)g["name"]), Locator = loc });
            }
            return list;
        }
    }

    // ── THE OTHER PROGRAMS THAT HAVE A LIST (Activity = GMA, MOTA, ARLHS, WLOTA, ILLW) ────────────────
    //
    // Searched 2026-12-22 for every program on the Activity list. GMA keeps its own lists, free and
    // rebuilt daily, in www.gma.rocks/download/: summits.csv (GMA summits), mills.csv (MOTA - Mills
    // on the Air is run by GMA) and lighthouse.csv. ARLHS, WLOTA and ILLW publish no list that can be
    // read (ARLHS: web pages only; WLOTA: PDF; ILLW: names without places), so their numbers come
    // from the ARLHS, WLOTA and ILLW columns of GMA's lighthouse list. BOTA's list needs a login and
    // is not used. Each file starts with a "created:" line before its header. Loaded only when that
    // program is chosen.
    internal static class OtherActivityLists
    {
        private const string Gma = "https://www.gma.rocks/download/";

        private static string Cell(List<string> header, List<string> row, string column)
        {
            int i = header.IndexOf(column);
            return i >= 0 && i < row.Count ? row[i].Trim() : "";
        }

        // GMA's locator, or "" for the 0,0 rows ("JJ00AA") that have no real place.
        private static string Loc(List<string> header, List<string> row)
        {
            string loc = Cell(header, row, "Maidenhead Locator");
            return loc.StartsWith("JJ00", StringComparison.OrdinalIgnoreCase) ? "" : loc;
        }

        private static bool Expired(string yyyymmdd)
        {
            DateTime until;
            return DateTime.TryParseExact(yyyymmdd, "yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture,
                                          System.Globalization.DateTimeStyles.None, out until) && until < DateTime.Today;
        }

        internal static readonly ParkDirectory GmaList = ParkDirectory.FromCsv(Gma + "summits.csv", "gma_summits.txt", 10000, 1,
            delegate (List<string> h, List<string> r)
            {
                string reference = Cell(h, r, "Reference").ToUpperInvariant();
                if (reference.Length == 0 || reference.Contains(" ")) return null;
                if (Cell(h, r, "deleted") == "1" || Expired(Cell(h, r, "valid to"))) return null;
                string name = ParkDirectory.OneLine(Cell(h, r, "Name"));
                string height = Cell(h, r, "Height (m)");
                if (height.Length > 0 && height != "0") name += " " + height + " m";
                return new WwffDirectory.Park { Ref = reference, Name = name, Locator = Loc(h, r) };
            });

        internal static readonly ParkDirectory MotaList = ParkDirectory.FromCsv(Gma + "mills.csv", "mota_mills.txt", 10000, 1,
            delegate (List<string> h, List<string> r)
            {
                string reference = Cell(h, r, "Reference").ToUpperInvariant();
                if (reference.Length == 0 || reference.Contains(" ") || Expired(Cell(h, r, "valid to"))) return null;
                string name = ParkDirectory.OneLine(Cell(h, r, "Name"));
                string city = ParkDirectory.OneLine(Cell(h, r, "City"));
                if (city.Length > 0) name += ", " + city;
                return new WwffDirectory.Park { Ref = reference, Name = name, Locator = Loc(h, r) };
            });

        // One lighthouse list, read once per program from its own column: "AUT 003" is written AUT-003
        // the way ARLHS writes it, ILLW's "BE-0005" as BE0005, and a WLOTA number as LH-0471.
        private static ParkDirectory Lights(string column, string fileName, int minCount, Func<string, string> normal)
        {
            return ParkDirectory.FromCsv(Gma + "lighthouse.csv", fileName, minCount, 1,
                delegate (List<string> h, List<string> r)
                {
                    string reference = normal(Cell(h, r, column).TrimEnd(',').Trim().ToUpperInvariant());
                    if (reference == null || reference.Length == 0) return null;
                    return new WwffDirectory.Park { Ref = reference, Name = ParkDirectory.OneLine(Cell(h, r, "Name")), Locator = Loc(h, r) };
                });
        }

        internal static readonly ParkDirectory ArlhsList = Lights("ARLHS", "arlhs_lights.txt", 10000,
            v => System.Text.RegularExpressions.Regex.IsMatch(v, @"^[A-Z]{3}[ \-]?\d{3,4}[A-Z]?$")
                 ? v.Substring(0, 3) + "-" + v.Substring(3).TrimStart(' ', '-') : null);

        internal static readonly ParkDirectory IllwList = Lights("ILLW", "illw_lights.txt", 1000,
            v => System.Text.RegularExpressions.Regex.IsMatch(v, @"^[A-Z]{2}-?\d{4}$") ? v.Replace("-", "") : null);

        internal static readonly ParkDirectory WlotaList = Lights("WLOTA", "wlota_lights.txt", 1000,
            v => System.Text.RegularExpressions.Regex.IsMatch(v, @"^\d{1,4}$") ? "LH-" + v.PadLeft(4, '0') : null);

        /// <summary>The list for a program on the Activity list, or null when it has none.</summary>
        public static ParkDirectory For(string program)
        {
            switch ((program ?? "").Trim().ToUpperInvariant())
            {
                case "GMA": return GmaList;
                case "MOTA": return MotaList;
                case "ARLHS": return ArlhsList;
                case "ILLW": return IllwList;
                case "WLOTA": return WlotaList;
                default: return null;
            }
        }
    }

    // ── ONE DOWNLOADED LIST: the work the WWFF, POTA, SOTA and IOTA lists share ─────────────────────
    //
    // The CSV is boiled down to "ref<tab>name<tab>locator" in a text file beside the log database and
    // read from there, so suggestions work at once and offline. Refreshed when older than RefreshDays,
    // in the background.
    internal sealed class ParkDirectory
    {
        private const int RefreshDays = 30;

        private readonly string _url;
        private readonly string _fileName;
        // The whole downloaded file -> the parks.
        private readonly Func<System.IO.TextReader, List<WwffDirectory.Park>> _parse;
        // A shorter answer than this is a moved or broken link, never the real list.
        private readonly int _minCount;

        private List<WwffDirectory.Park> _parks;            // sorted by Ref, ordinal
        private Dictionary<string, WwffDirectory.Park> _byRef;
        private int _busy;                                   // 1 while a load/download runs
        private readonly List<Action> _waiting = new List<Action>();
        private bool _triedDownload;
        // True once a load has run this time the program runs: a list that could not be read or
        // downloaded is not tried again, or each try's "ready" call would start the next one
        // and the window would freeze (it did, with GMA).
        private bool _triedLoad;
        private string _localPath;

        public ParkDirectory(string url, string fileName, int minCount, Func<System.IO.TextReader, List<WwffDirectory.Park>> parse)
        {
            _url = url;
            _fileName = fileName;
            _minCount = minCount;
            _parse = parse;
        }

        /// <summary>A list from a CSV file: skipLines lines before the header, then one row per park.
        /// The row function gets the header too, and gives a park or null to leave the row out.</summary>
        public static ParkDirectory FromCsv(string url, string fileName, int minCount, int skipLines,
                                            Func<List<string>, List<string>, WwffDirectory.Park> row)
        {
            return new ParkDirectory(url, fileName, minCount, delegate (System.IO.TextReader reader)
            {
                for (int i = 0; i < skipLines; i++) if (reader.ReadLine() == null) return null;
                List<string> header = ReadCsvRow(reader);
                if (header == null) return null;
                for (int i = 0; i < header.Count; i++) header[i] = header[i].Trim().TrimStart('\uFEFF');
                var list = new List<WwffDirectory.Park>();
                List<string> r;
                while ((r = ReadCsvRow(reader)) != null)
                {
                    WwffDirectory.Park park = row(header, r);
                    if (park != null) list.Add(park);
                }
                return list;
            });
        }

        /// <summary>The 6-character locator of a latitude and longitude written as text, or "".</summary>
        internal static string LocatorOf(string latitude, string longitude)
        {
            double lat, lon;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (!double.TryParse((latitude ?? "").Trim(), System.Globalization.NumberStyles.Float, inv, out lat)
                || !double.TryParse((longitude ?? "").Trim(), System.Globalization.NumberStyles.Float, inv, out lon)) return "";
            if (lat < -90 || lat >= 90 || lon < -180 || lon >= 180) return "";
            try { return HolyParser.MaidenheadLocator.LatLngToLocator(lat, lon); }
            catch (Exception swallowed) { Log.Swallow(swallowed); return ""; }
        }

        public bool Loaded { get { return _parks != null; } }

        /// <summary>The list as it stands on disk, for Help > About: the number of parks and the day
        /// it was downloaded. False when it has never been downloaded.</summary>
        public bool OnDisk(out int parks, out DateTime updated)
        {
            parks = 0;
            updated = DateTime.MinValue;
            try
            {
                string path = LocalPath;
                if (!System.IO.File.Exists(path)) return false;
                updated = System.IO.File.GetLastWriteTime(path);
                List<WwffDirectory.Park> loaded = _parks;
                if (loaded != null) parks = loaded.Count;
                else foreach (string line in System.IO.File.ReadLines(path)) if (line.Length > 0) parks++;
                return parks > 0;
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return false; }
        }

        private string LocalPath
        {
            get
            {
                // Asked on every colour check, so it is worked out only once.
                if (_localPath != null) return _localPath;
                var asm = System.Reflection.Assembly.GetExecutingAssembly();
                var fvi = System.Diagnostics.FileVersionInfo.GetVersionInfo(asm.Location);
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return _localPath = System.IO.Path.Combine(appData, fvi.CompanyName, fvi.ProductName, _fileName);
            }
        }

        /// <summary>Loads the list (and downloads it when missing or old) off the UI thread; onReady
        /// runs on the window's thread once it is there. Safe to call as often as you like.</summary>
        public void EnsureLoaded(Window owner, Action onReady)
        {
            string path = LocalPath;
            bool fresh = false;
            try { fresh = System.IO.File.Exists(path) && (DateTime.Now - System.IO.File.GetLastWriteTime(path)).TotalDays < RefreshDays; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }
            if (Loaded && (fresh || _triedDownload)) return;
            // Tried already and still nothing: wait for the next run of the program.
            if (_triedLoad && !Loaded) return;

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
                        List<WwffDirectory.Park> downloaded = Download();
                        // A short answer is a moved or broken link, never the real list.
                        if (downloaded != null && downloaded.Count > _minCount)
                        {
                            WriteLocal(path, downloaded);
                            Use(downloaded);
                        }
                    }
                }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
                finally { _triedLoad = true; System.Threading.Interlocked.Exchange(ref _busy, 0); }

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

        // For tests: the list from a CSV text, as a download would give it.
        internal void UseCsv(System.IO.TextReader csv) { Use(_parse(csv)); }

        private void Use(List<WwffDirectory.Park> parks)
        {
            parks.Sort((a, b) => string.CompareOrdinal(a.Ref, b.Ref));
            var byRef = new Dictionary<string, WwffDirectory.Park>(StringComparer.OrdinalIgnoreCase);
            foreach (WwffDirectory.Park p in parks) byRef[p.Ref] = p;
            _byRef = byRef;
            _places = null;
            _parks = parks;
        }

        // Where each park is, worked out once from its locator: NaN for a park with no locator.
        private double[][] _places;

        /// <summary>The parks closest to my own locator, nearest first. Empty when my locator is not
        /// a real one or the list is not loaded.</summary>
        public List<WwffDirectory.Park> Nearest(string myLocator, int max)
        {
            var result = new List<WwffDirectory.Park>();
            List<WwffDirectory.Park> parks = _parks;
            if (parks == null || !HolyParser.MaidenheadLocator.IsValidLocator(myLocator)) return result;
            HolyParser.LatLng me = HolyParser.MaidenheadLocator.LocatorToLatLng(myLocator);

            double[][] places = _places;
            if (places == null || places[0].Length != parks.Count)
            {
                var lat = new double[parks.Count];
                var lon = new double[parks.Count];
                for (int i = 0; i < parks.Count; i++)
                {
                    lat[i] = lon[i] = double.NaN;
                    string loc = parks[i].Locator;
                    try
                    {
                        if (HolyParser.MaidenheadLocator.IsValidLocator(loc))
                        {
                            HolyParser.LatLng ll = HolyParser.MaidenheadLocator.LocatorToLatLng(loc);
                            lat[i] = ll.Lat;
                            lon[i] = ll.Long;
                        }
                    }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
                _places = places = new[] { lat, lon };
            }

            // A plain flat-map distance is enough to put the closest first: only the order is used.
            double cosLat = Math.Cos(me.Lat * Math.PI / 180);
            var best = new List<KeyValuePair<double, int>>();
            for (int i = 0; i < parks.Count; i++)
            {
                if (double.IsNaN(places[0][i])) continue;
                double dLat = places[0][i] - me.Lat;
                double dLon = places[1][i] - me.Long;
                if (dLon > 180) dLon -= 360; else if (dLon < -180) dLon += 360;
                dLon *= cosLat;
                best.Add(new KeyValuePair<double, int>(dLat * dLat + dLon * dLon, i));
            }
            best.Sort((a, b) => a.Key.CompareTo(b.Key));
            for (int i = 0; i < best.Count && result.Count < max; i++) result.Add(parks[best[i].Value]);
            return result;
        }

        private static List<WwffDirectory.Park> ReadLocal(string path)
        {
            var list = new List<WwffDirectory.Park>();
            foreach (string line in System.IO.File.ReadAllLines(path, System.Text.Encoding.UTF8))
            {
                string[] f = line.Split('\t');
                if (f.Length < 2) continue;
                list.Add(new WwffDirectory.Park { Ref = f[0], Name = f[1], Locator = f.Length > 2 ? f[2] : "" });
            }
            return list;
        }

        private static void WriteLocal(string path, List<WwffDirectory.Park> parks)
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            var sb = new System.Text.StringBuilder(parks.Count * 48);
            foreach (WwffDirectory.Park p in parks)
                sb.Append(p.Ref).Append('\t').Append(p.Name).Append('\t').Append(p.Locator).Append('\n');
            string tmp = path + ".new";
            System.IO.File.WriteAllText(tmp, sb.ToString(), System.Text.Encoding.UTF8);
            if (System.IO.File.Exists(path)) System.IO.File.Delete(path);
            System.IO.File.Move(tmp, path);
        }

        private List<WwffDirectory.Park> Download()
        {
            try { System.Net.ServicePointManager.SecurityProtocol |= System.Net.SecurityProtocolType.Tls12; }
            catch (Exception swallowed) { Log.Swallow(swallowed); }

            // The whole file first, then read it. Reading straight from the network stopped early:
            // the CSV reader asks "is there more?" (Peek), and a network stream says "no" whenever
            // the next piece has not arrived yet - GMA's list came in at 6,493 of 32,100 summits.
            byte[] bytes;
            using (var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(3) })
                bytes = http.GetByteArrayAsync(_url).GetAwaiter().GetResult();
            using (var reader = new System.IO.StreamReader(new System.IO.MemoryStream(bytes), System.Text.Encoding.UTF8))
                return _parse(reader);
        }

        // A name on one line, with no tab: the local file is one park per line, tab between fields.
        internal static string OneLine(string s)
        {
            return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim();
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
        public bool? IsKnown(string reference)
        {
            Dictionary<string, WwffDirectory.Park> byRef = _byRef;
            if (byRef == null) return null;
            return byRef.ContainsKey((reference ?? "").Trim());
        }

        public WwffDirectory.Park Find(string reference)
        {
            Dictionary<string, WwffDirectory.Park> byRef = _byRef;
            WwffDirectory.Park p;
            return byRef != null && byRef.TryGetValue((reference ?? "").Trim(), out p) ? p : null;
        }

        /// <summary>The parks whose reference ends with this ("FF-0041"), of every country.</summary>
        public List<WwffDirectory.Park> EndingWith(string end)
        {
            List<WwffDirectory.Park> parks = _parks;
            return parks == null ? new List<WwffDirectory.Park>() : parks.FindAll(p => p.Ref.EndsWith(end, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Parks whose reference starts with what was typed; when that finds few and the
        /// typing has letters, parks whose NAME holds it as well ("HULA").</summary>
        public List<WwffDirectory.Park> Suggest(string typed, int max)
        {
            var result = new List<WwffDirectory.Park>();
            var inResult = new HashSet<WwffDirectory.Park>();   // with every match, List.Contains was too slow
            List<WwffDirectory.Park> parks = _parks;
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
                inResult.Add(parks[i]);
            }

            bool hasLetters = false;
            foreach (char ch in t) if (char.IsLetter(ch)) { hasLetters = true; break; }
            if (result.Count < max && t.Length >= 3 && hasLetters)
            {
                foreach (WwffDirectory.Park p in parks)
                {
                    if (result.Count >= max) break;
                    if (p.Name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0 && inResult.Add(p))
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
        private static volatile bool _triedLoad;   // a list that cannot be read is not tried again (see ParkDirectory)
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
            if (Loaded || _triedLoad) return;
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
                finally { _triedLoad = true; System.Threading.Interlocked.Exchange(ref _busy, 0); }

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

        /// <summary>The castles of the country a callsign belongs to - the list's numbers start with
        /// that country's main prefix (DL-, 4X-, I-). Which prefix is found by asking the country
        /// lookup about each prefix on the list, so 4Z1KD finds 4X like 4X1KD does.</summary>
        public static List<WwffDirectory.Park> OfCountry(string callsign, int max)
        {
            var result = new List<WwffDirectory.Park>();
            var castles = _castles;
            string call = (callsign ?? "").Trim().ToUpperInvariant();
            if (castles == null || castles.Count == 0 || call.Length == 0) return result;
            try
            {
                DXCCManager.DXCC mine = DXCCManager.CountryLookup.Shared.Resolve(call);
                if (mine == null || mine.DxccCode <= 0) return result;
                if (_prefixOf == null)
                {
                    var map = new Dictionary<int, string>();
                    string last = null;
                    foreach (var c in castles)
                    {
                        int dash = c.Ref.IndexOf('-');
                        if (dash <= 0) continue;
                        string prefix = c.Ref.Substring(0, dash);
                        if (prefix == last) continue;
                        last = prefix;
                        DXCCManager.DXCC d = DXCCManager.CountryLookup.Shared.Resolve(prefix + "1AA");
                        if (d != null && d.DxccCode > 0 && !map.ContainsKey(d.DxccCode)) map[d.DxccCode] = prefix;
                    }
                    _prefixOf = map;
                }
                string mineP;
                if (!_prefixOf.TryGetValue(mine.DxccCode, out mineP)) return result;
                return Suggest(mineP + "-", max);
            }
            catch (Exception swallowed) { Log.Swallow(swallowed); return result; }
        }

        private static Dictionary<int, string> _prefixOf;   // country code -> its prefix on the list

        /// <summary>Castles whose number starts with what was typed; with three or more characters
        /// holding a letter, castles whose NAME or place holds it as well.</summary>
        public static List<WwffDirectory.Park> Suggest(string typed, int max)
        {
            var result = new List<WwffDirectory.Park>();
            var inResult = new HashSet<WwffDirectory.Park>();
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
                inResult.Add(castles[i]);
            }

            bool hasLetters = false;
            foreach (char ch in t) if (char.IsLetter(ch)) { hasLetters = true; break; }
            if (result.Count < max && t.Length >= 3 && hasLetters)
            {
                foreach (var c in castles)
                {
                    if (result.Count >= max) break;
                    if (c.Name.IndexOf(t, StringComparison.OrdinalIgnoreCase) >= 0 && inResult.Add(c))
                        result.Add(c);
                }
            }
            return result;
        }
    }
}
