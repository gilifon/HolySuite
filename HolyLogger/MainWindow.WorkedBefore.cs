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
    // Worked-before matrix and the duplicate warning.
    public partial class MainWindow
    {
        // Options > User Interface > Matrix: the ticked modes, or only the one in the Mode box.
        private void ApplyMatrixModes()
        {
            if (!isInitializeComponentsComplete) return;
            var s = Properties.Settings.Default;
            var modes = s.MatrixCurrentModeOnly ? new List<HolyLogger.Mode> { MatrixModeOf(CB_Mode.Text) }
                                                : ChosenModes(s.MatrixShowSsb, s.MatrixShowCw, s.MatrixShowDigi);
            MatrixC.ShowOnly(modes);
            matrix?.ShowOnly(modes);
        }

        internal static List<HolyLogger.Mode> ChosenModes(bool ssb, bool cw, bool digi)
        {
            bool all = !ssb && !cw && !digi;   // an empty matrix says nothing; Options never leaves all three out
            var modes = new List<HolyLogger.Mode>();
            if (ssb || all) modes.Add(HolyLogger.Mode.SSB);
            if (cw || all) modes.Add(HolyLogger.Mode.CW);
            if (digi || all) modes.Add(HolyLogger.Mode.DIGI);
            return modes;
        }

        // Worked is a green tick; confirmed as well puts yellow behind it (his design, 2026-12-30). Only
        // the services ticked in Options > User Interface > Matrix count; one of them is enough. A paper card
        // is not one of the four: it has its own tick and its own look, white with a black frame.
        internal static bool IsConfirmed(QSO qso)
        {
            var s = Properties.Settings.Default;
            return IsConfirmed(qso, s.MatrixConfirmLotw, s.MatrixConfirmEqsl, s.MatrixConfirmQrz, s.MatrixConfirmClublog);
        }

        internal static bool IsConfirmed(QSO qso, bool lotw, bool eqsl, bool qrz, bool clublog)
        {
            return (lotw && qso.LotwQslRcvd == 1) || (eqsl && qso.EqslQslRcvd == 1)
                   || (qrz && qso.QrzQslRcvd == 1) || (clublog && qso.ClublogQslRcvd == 1);
        }

        internal static bool HasPaperCard(QSO qso)
        {
            return Properties.Settings.Default.MatrixConfirmPaper && qso.PaperQslRcvd == 1;
        }

        private void UpdateMatrix()
        {
            if (!isInitializeComponentsComplete) return;
            ClearMatrix();

            if (Qsos == null) return;

            // Optimize: materialize the filtered list once with ToList() to avoid multiple enumerations
            string myCall = TB_MyCallsign.Text;
            string dxCall = TB_DXCallsign.Text;
            var qso_list = Qsos.Where(qso => qso.MyCall == myCall && qso.DXCall == dxCall).ToList();
            HolyLogger.Mode qsoMode;

            foreach (var item in qso_list)
            {
                try
                {
                    qsoMode = MatrixModeOf(item.Mode);
                    MatrixC.SetMatrix(qsoMode, MatrixControl.PlaceOf(item.Band, item.PROP_MODE, item.SAT_NAME), IsConfirmed(item), HasPaperCard(item));
                    if (matrix != null)
                    {
                        matrix.SetMatrix(qsoMode, item.Band, IsConfirmed(item), HasPaperCard(item));
                    }
                }
                catch (Exception)
                {

                }
            }

            // qso_list is exactly the per-station filter UpdateDup would rebuild; reuse it so a
            // keystroke costs one scan of the log instead of two.
            UpdateDupCore(qso_list);
        }

        private void UpdateMatrixWithData(List<QSO> qso_list, bool skipDupUpdate = false)
        {
            if (!isInitializeComponentsComplete) return;
            ClearMatrix();

            if (qso_list == null || qso_list.Count == 0) return;

            HolyLogger.Mode qsoMode;

            foreach (var item in qso_list)
            {
                try
                {
                    qsoMode = MatrixModeOf(item.Mode);
                    MatrixC.SetMatrix(qsoMode, MatrixControl.PlaceOf(item.Band, item.PROP_MODE, item.SAT_NAME), IsConfirmed(item), HasPaperCard(item));
                    if (matrix != null)
                    {
                        matrix.SetMatrix(qsoMode, item.Band, IsConfirmed(item), HasPaperCard(item));
                    }
                }
                catch (Exception)
                {

                }
            }

            if (!skipDupUpdate)
                UpdateDup();
        }

        // Shows the green "Legal ... QSO(s) Before" indicator with the count of prior QSOs with this
        // DX station. The count is drawn in black; the word is "QSO" for 1 and "QSOs" for more.
        private void ShowLegalQsoBefore(int count)
        {
            L_LegalCount.Text = count.ToString(CultureInfo.InvariantCulture);
            L_LegalSuffix.Text = count == 1 ? " QSO Before" : " QSOs Before";
            L_Legal.Visibility = Visibility.Visible;
        }

        private void UpdateDup()
        {
            // The QSOs with this station, found in one lookup rather than by walking the log.
            //
            // This runs on every character typed into the callsign box. The walk it replaces measured
            // 0.97 ms per keystroke on a 28,454-QSO log here, and several times that on a slow machine
            // - paid again for every letter, in the middle of a contest.
            //
            // The comment that used to stand here refused a cache because a QSO edit changes the object
            // in place and raises no collection event, so the cache could report a wrong Duplicate
            // verdict. That danger is answered in EnsureLogLookups, not ignored: the index is thrown
            // away the moment anything is written that could move a callsign, and every edit in the
            // program goes through that one door.
            if (Qsos == null) return;
            string myCall = TB_MyCallsign.Text;
            string dxCall = TB_DXCallsign.Text;

            EnsureLogLookups();
            List<QSO> perStation;
            if (!_qsosByStation.TryGetValue(myCall + StationKeySeparator + dxCall, out perStation))
                perStation = _noQsosWithStation;

            UpdateDupCore(perStation);
        }

        // Evaluates the Duplicate / "Legal N QSOs Before" indicators from an already-filtered
        // list of QSOs with the current station (same MyCall + DXCall). Lets UpdateMatrix reuse
        // its own filtered list instead of rescanning the whole log.
        private void UpdateDupCore(List<QSO> perStation)
        {
            string band = TB_Band.Text;
            string mode = CB_Mode.Text;

            bool hasDup = false;
            foreach (var qso in perStation)
            {
                if (qso.Band == band && AdifModes.SameMode(qso.Mode, qso.SUBMode, mode, null)
                    && (state != State.Edit || qso.id != QsoToUpdate.id))
                {
                    hasDup = true;
                    break;
                }
            }

            // "Duplicate" is only meaningful in Contest Mode. Outside a contest we never report a
            // duplicate; we just show how many times the station was worked before.
            if (Properties.Settings.Default.ContestMode && hasDup)
            {
                L_Duplicate.Visibility = Visibility.Visible;
                L_Legal.Visibility = Visibility.Hidden;
                if (matrix != null)
                {
                    matrix.SetDup();
                }
            }
            else
            {
                L_Duplicate.Visibility = Visibility.Hidden;
                int legalCount = perStation.Count;
                if (legalCount > 0)
                {
                    ShowLegalQsoBefore(legalCount);
                }
                else
                {
                    L_Legal.Visibility = Visibility.Hidden;
                }
                if (matrix != null)
                {
                    matrix.ClearDup();
                }
            }
        }
    }
}
