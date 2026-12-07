using HolyParser;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace HolyLogger
{
    // A delegate type for hooking up change notifications.
    public delegate void SendLogEventHandler(object sender, EventArgs e);

    /// <summary>
    /// Interaction logic for LogUploadWindow.xaml
    /// </summary>
    public partial class LogUploadWindow : Window, INotifyPropertyChanged
    {
        #region INotifyProprtyChanged
        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged(string propertyName)
        {
            if (PropertyChanged != null)
            {
                PropertyChanged(this, new PropertyChangedEventArgs(propertyName));
            }
        }
        #endregion

        public event SendLogEventHandler SendLog;

        public int _UploadProgress = 0;
        public int UploadProgress
        {
            get { return _UploadProgress; }
            set
            {
                _UploadProgress = value;
                OnPropertyChanged("UploadProgress");
            }
        }

        DataAccess dal;
        public ObservableCollection<RadioEvent> RadioEvents { get; set; }
        public ObservableCollection<GenericItem> Modes { get; set; }
        public ObservableCollection<GenericItem> Operators { get; set; }
        public ObservableCollection<GenericItem> Bands { get; set; }
        public ObservableCollection<GenericItem> Power { get; set; }
        public ObservableCollection<GenericItem> Overlay { get; set; }

        public GenericItem selectedMode{ get; set; }
        public RadioEvent selectedRadioEvent { get; set; }
        public GenericItem selectedOperator{ get; set; }
        public GenericItem selectedBand { get; set; }
        public GenericItem selectedPower { get; set; }
        public GenericItem selectedOverlay{ get; set; }


        public LogUploadWindow()
        {
            // The Operator Callsign box starts from the main window's Operator box (then the owner's
            // callsign in Options > Personal Info, then the station callsign) every time. It used to show
            // whatever was last typed here, and that value rides along in the settings mirror
            // (CredentialStore) into new installs - an operator installing on a PC someone else had used
            // was offered that person's callsign. He can still type another callsign before sending.
            // Name and Email are the station owner's, as typed in Options > Personal Info; a log that is
            // loaded does not change them.
            var st = Properties.Settings.Default;
            string op = (st.Operator ?? string.Empty).Trim();
            if (op.Length == 0) op = Contests.ContestHeaderStore.OwnerCallsign();   // Options > Personal Info
            if (op.Length == 0) op = (st.my_callsign ?? string.Empty).Trim();
            if (op.Length > 0)
                st.PersonalInfoCallsign = op.ToUpperInvariant();

            InitializeComponent();
            try
            {
                dal = DataAccess.GetInstance();
            }
            catch (Exception e)
            {
                HolyMessageBox.ShowError(
                    "The log database could not be opened.\n\n" + e.Message + "\n\n"
                    + "Close HolyLogger and open it again.",
                    "HolyLogger");
                throw;
            }

            RadioEvents = dal.GetRadioEvents();
            CB_Events.SelectionChanged += CB_Events_SelectionChanged;
            CB_Events.DisplayMemberPath = "Description";
            CB_Events.SelectedValuePath = "id";
            CB_Events.ItemsSource = RadioEvents;

            Operators = dal.GetTableData("operators");
            CB_Operator.SelectionChanged += CB_Operator_SelectionChanged;
            CB_Operator.DisplayMemberPath = "Description";
            CB_Operator.SelectedValuePath = "id";
            CB_Operator.ItemsSource = Operators;

            Bands = dal.GetTableData("bands");
            CB_Band.SelectionChanged += CB_Band_SelectionChanged;
            CB_Band.DisplayMemberPath = "Description";
            CB_Band.SelectedValuePath = "id";
            CB_Band.ItemsSource = Bands;

            Power = dal.GetTableData("power");
            // Shown with the same words as Contest Information ("LOW (Not more than 100W)"); what is
            // sent is the item's Name (HIGH / LOW / QRP), which does not change.
            foreach (var p in Power)
                p.Description = Contests.CabrilloHeader.ChoiceLabel("CATEGORY-POWER", p.Name);
            CB_Power.SelectionChanged += CB_Power_SelectionChanged;
            CB_Power.DisplayMemberPath = "Description";
            CB_Power.SelectedValuePath = "id";
            CB_Power.ItemsSource = Power;

            Overlay = dal.GetTableData("categories");
            CB_Overlay.SelectionChanged += CB_Overlay_SelectionChanged;
            CB_Overlay.DisplayMemberPath = "Description";
            CB_Overlay.SelectedValuePath = "id";
            CB_Overlay.ItemsSource = Overlay;

            // EVERY BOX STARTS EMPTY and is filled only from the log being sent. They used to open on
            // what was chosen at the last upload, so sending the main log after a Sukkot one came up
            // as "Sukot, VHF/UHF" - another log's details on this log.
            try { PrefillFromOpenLog(); }
            catch (Exception ex) { Log.Swallow(ex); }
        }

        // ── STARTS FROM THE LOG THAT IS OPEN ────────────────────────────────────────────────────
        //
        // The event follows the open log's contest, and the boxes follow what was chosen in that log's
        // Contest Information. Only a value IARC's list actually has is picked; any other box stays
        // empty for him to choose. A log that is not a Sukkot or Holyland log (an activation, the main
        // log) is an "IARC Event".
        // The open log's kind, as IARC's event name: "sukot", "holyland", or "iarc" for any other log.
        private string _openLogEventType = "";
        private string _openLogEventName = "iarc";

        private void PrefillFromOpenLog()
        {
            string logName = dal.GetLogName(dal.ActiveLogId) ?? "";
            TB_LogName.Text = logName;
            TB_LogName.ToolTip = logName.Length > 0 ? logName : null;

            _openLogEventType = dal.GetLogEventType(dal.ActiveLogId) ?? "";
            _openLogEventName = string.Equals(_openLogEventType, "SUKKOT", StringComparison.OrdinalIgnoreCase) ? "sukot"
                              : string.Equals(_openLogEventType, "HOLYLAND", StringComparison.OrdinalIgnoreCase) ? "holyland"
                              : "iarc";

            var ev = RadioEvents.FirstOrDefault(r => string.Equals(r.Name, _openLogEventName, StringComparison.OrdinalIgnoreCase));
            if (ev == null) return;
            CB_Events.SelectedItem = ev;     // CB_Events_SelectionChanged shows and fills the boxes
        }

        // ── THE EVENT DECIDES THE BOXES ─────────────────────────────────────────────────────────
        //
        // IARC Event (a regular log): IARC does not use Operator, Mode, Band, Power or Overlay, so the
        // five boxes are hidden and hold fixed values - SINGLE-OP, MIX, ALL, LOW, NONE - the operator
        // fills only Personal Info. A contest event (Sukot, Holyland): the boxes are shown. They start
        // from the open log's Contest Information when the log is that contest; otherwise they start
        // empty for him to choose, never another log's details.
        private void ApplyEventToBoxes()
        {
            string name = selectedRadioEvent?.Name ?? "";
            bool isIarc = string.Equals(name, "iarc", StringComparison.OrdinalIgnoreCase);

            CB_Operator.SelectedItem = null;
            CB_Band.SelectedItem = null;
            CB_Power.SelectedItem = null;
            CB_Overlay.SelectedItem = null;     // Mode was just reloaded for this event and is empty

            IarcPanel.Visibility = isIarc ? Visibility.Visible : Visibility.Collapsed;
            if (isIarc)
            {
                ContestFields.Visibility = Visibility.Collapsed;
                Pick(CB_Operator, Operators, "SINGLE-OP");
                Pick(CB_Mode, Modes, "MIX");
                Pick(CB_Band, Bands, "ALL");
                Pick(CB_Power, Power, "LOW");
                Pick(CB_Overlay, Overlay, "NONE");
                return;
            }

            ContestFields.Visibility = Visibility.Visible;
            if (string.Equals(name, _openLogEventName, StringComparison.OrdinalIgnoreCase))
            {
                try { FillFromContestInfo(_openLogEventName); }
                catch (Exception ex) { Log.Swallow(ex); }
            }
        }

        private void FillFromContestInfo(string eventName)
        {
            var info = Contests.ContestHeaderStore.Load(_openLogEventType.ToUpperInvariant());
            string V(string tag) => info != null && info.TryGetValue(tag, out string v) ? (v ?? "").Trim() : "";

            Pick(CB_Operator, Operators, V("CATEGORY-OPERATOR"));
            Pick(CB_Power, Power, V("CATEGORY-POWER"));

            string band = V("CATEGORY-BAND");
            if (eventName == "sukot")
            {
                // Sukot's "Mode" box holds its categories, chosen by band.
                string category = band == "2M & 70CM" ? "VHF/UHF" : band == "2M" ? "VHF" : band == "70CM" ? "UHF" : "";
                Pick(CB_Mode, Modes, category);
            }
            else
            {
                string mode = V("CATEGORY-MODE");
                Pick(CB_Mode, Modes, mode == "MIXED" ? "MIX" : mode);
                Pick(CB_Band, Bands, band);
            }
        }

        // Selects the item whose name or shown text is the value; does nothing when there is none.
        private static void Pick(ComboBox box, IEnumerable<GenericItem> items, string value)
        {
            if (string.IsNullOrEmpty(value) || items == null) return;
            var hit = items.FirstOrDefault(i => string.Equals(i.Name, value, StringComparison.OrdinalIgnoreCase)
                                             || string.Equals(i.Description, value, StringComparison.OrdinalIgnoreCase));
            if (hit != null) box.SelectedItem = hit;
        }

        private void CB_Events_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            selectedRadioEvent = (RadioEvent)CB_Events.SelectedItem;
            if (selectedRadioEvent == null) return;
            int eid = selectedRadioEvent.id;

            init_mode_list(eid);
            ApplyEventToBoxes();
        }

        private void init_mode_list(int eid)
        {
            Modes = dal.GetTableData("modes", eid);
            CB_Mode.SelectionChanged += CB_Mode_SelectionChanged;
            CB_Mode.DisplayMemberPath = "Description";
            CB_Mode.SelectedValuePath = "id";
            CB_Mode.ItemsSource = Modes;   // empty until chosen - a new event's modes are not the old one's
        }

        private void CB_Mode_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            selectedMode = (GenericItem)CB_Mode.SelectedItem;
        }
        private void CB_Operator_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            selectedOperator = (GenericItem)CB_Operator.SelectedItem;
        }
        private void CB_Band_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            selectedBand = (GenericItem)CB_Band.SelectedItem;
        }
        private void CB_Power_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            selectedPower = (GenericItem)CB_Power.SelectedItem;
        }
        private void CB_Overlay_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            selectedOverlay = (GenericItem)CB_Overlay.SelectedItem;
        }

        private void SendLogBtn_Click(object sender, RoutedEventArgs e)
        {
            if (CB_Events.SelectedItem != null &&
                CB_Mode.SelectedItem != null &&
                CB_Band.SelectedItem != null &&
                CB_Operator.SelectedItem != null &&
                CB_Power.SelectedItem != null &&
                CB_Overlay.SelectedItem != null &&
                !string.IsNullOrWhiteSpace(Properties.Settings.Default.PersonalInfoEmail) &&
                !string.IsNullOrWhiteSpace(Properties.Settings.Default.PersonalInfoName) && 
                !string.IsNullOrWhiteSpace(Properties.Settings.Default.PersonalInfoCallsign))
            {
                if (Properties.Settings.Default.PersonalInfoEmail == Properties.Settings.Default.PersonalInfoEmailConf)
                {
                    if (SendLog != null)
                    {
                        SendLog(this, e);
                        Spinner.Visibility = Visibility.Visible;
                        L_Progress.Visibility = Visibility.Visible;
                        this.IsEnabled = false;
                    }
                }
                else
                {
                    HolyMessageBox.ShowWarning("Please confirm your Email address.", "Log Upload", this);
                }
            }
            else
            {
                HolyMessageBox.ShowWarning("Please fill in the form. All fields are required.", "Log Upload", this);
            }
            
        }

        private void CancelBtn_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) this.Close();
        }

        private void Window_LocationChanged(object sender, EventArgs e)
        {
            if (this.Left >= 0)
                Properties.Settings.Default.LogUploadWindowLeft = this.Left;
            if (this.Top >= 0)
                Properties.Settings.Default.LogUploadWindowTop = this.Top;
        }
    }
}
