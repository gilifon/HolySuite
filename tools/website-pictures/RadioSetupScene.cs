using System;
using System.Collections.Generic;
using static HolyLogger.Pictures.Stage;

namespace HolyLogger.Pictures
{
    // Tools > Radio Setup, connected to the pretend IC-7610 of the tests.
    static class RadioSetupScene
    {
        public static void Show()
        {
            var link = new HolyLogger.Tests.RadioSetupTests.PretendRadio("IC-7610").Link(); link.GapMs = 5;
            var host = new RadioFinderHost { Ports = () => new List<CatPortInfo>(), Now = () => Tuple.Create("COM9", 19200) };
            var w = new RadioSetupWindow(link, () => { }, host); w.Show();
            var run = link.Run(); Rest(9000);   // until it has read every setting
            Save(w, "radio-setup");
        }
    }
}
