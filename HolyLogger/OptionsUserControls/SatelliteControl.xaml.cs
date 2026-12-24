using System;
using System.Collections.Generic;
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
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace HolyLogger.OptionsUserControls
{
    /// <summary>
    /// Interaction logic for QRZServiceControl.xaml
    /// </summary>
    public partial class SatelliteControl : UserControl
    {
        public bool HasChanged{ get; set; }

        public SatelliteControl()
        {
            InitializeComponent();
            HasChanged = false;
        }
        
        private void HasChanged_Click(object sender, RoutedEventArgs e)
        {
            HasChanged = true;
        }

        // Typed by him, not filled in from the settings: the main window then works the frequency out again.
        private void Shift_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (((TextBox)sender).IsKeyboardFocusWithin) HasChanged = true;
        }

        // A box gives its value over only when the focus leaves it, and closing the window does not
        // take the focus away - so a shift typed last would be lost. OptionsWindow calls this on close.
        public void SaveAll()
        {
            foreach (TextBox box in new[] { TB_SatelliteName, TB_SatelliteShift, TB_SatelliteRxShift })
            {
                BindingExpression bound = box.GetBindingExpression(TextBox.TextProperty);
                if (bound != null && bound.IsDirty) { bound.UpdateSource(); HasChanged = true; }
            }
        }
    }
}
