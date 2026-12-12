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
    // Undo of a delete or an edit.
    public partial class MainWindow
    {
        // ── ONE UNDO STACK FOR THE MAIN WINDOW ───────────────────────────────────────────────────
        //
        // Edits and deletions go on the SAME stack, so Undo always takes back the last thing done -
        // whichever it was. Two separate one-shot slots would have to decide between themselves which
        // to offer, and would get it wrong the moment an operator deleted a row and then edited
        // another.
        //
        // A stack, not a single step, because the Log Workshop has had one all along and the two
        // windows edit the same log: "do like we do in the workshop. keeps a stack".
        //
        // Deep in the stack the promise weakens by itself - an older edit undone after a newer one to
        // the same contact would put back the older values - so the bar names only the top step and
        // says how many are behind it.
        private class UndoStep
        {
            public string Label;

            // An edit: the live QSO object the grid is showing, and a copy of it as it was.
            public QSO EditTarget;
            public QSO EditBefore;

            // A deletion: the contacts, and the log each came out of.
            public List<QSO> Deleted;
            public List<long> DeletedLogIds;

            public bool IsEdit { get { return EditTarget != null && EditBefore != null; } }
        }

        private readonly Stack<UndoStep> _mainUndo = new Stack<UndoStep>();

        // How deep it is allowed to go. Every step holds a copy of one QSO (or a list of deleted
        // ones), so this is small - but it is not nothing, and an operator editing all afternoon
        // should not be paying for a step he took four hours ago.
        private const int MaxUndoSteps = 50;

        private QSO _editUndoBefore;
        private QSO _editUndoTarget;

        private void PushUndo(UndoStep step)
        {
            if (step == null) return;
            _mainUndo.Push(step);

            // Stack<T> has no way to drop from the bottom, so it is rebuilt on the rare occasion it
            // grows past the limit - newest kept, oldest let go.
            if (_mainUndo.Count > MaxUndoSteps)
            {
                var keep = _mainUndo.ToArray();                    // top first
                _mainUndo.Clear();
                for (int i = MaxUndoSteps - 1; i >= 0; i--) _mainUndo.Push(keep[i]);
            }

            ShowUndoBar();
        }

        // ONE CONTROL, NOT TWO. There was a floating red bar as well, and after an edit both appeared
        // at once saying the same thing - the bar over the log table and the button on the form. The
        // bar is gone; this is the whole of it. What it would undo is in the tooltip, which is where a
        // detail belongs when the button itself has to be small.
        private void ShowUndoBar()
        {
            if (Btn_UndoMain == null) return;

            if (_mainUndo.Count == 0)
            {
                Btn_UndoMain.Visibility = Visibility.Collapsed;
                UpdateActivityHintWidth();   // the hint beside it takes the room back
                return;
            }

            UndoStep top = _mainUndo.Peek();
            Btn_UndoMain.ToolTip = "Undo: " + top.Label
                + (_mainUndo.Count > 1 ? string.Format("   ({0} more can be undone)", _mainUndo.Count - 1) : "")
                + "\nRight-click to remove this button";
            Btn_UndoMain.Visibility = Visibility.Visible;
            UpdateActivityHintWidth();       // the hint beside it gives the room up
        }

        private void ClearUndo()
        {
            _mainUndo.Clear();
            _editUndoBefore = null;
            _editUndoTarget = null;
            if (Btn_UndoMain != null) Btn_UndoMain.Visibility = Visibility.Collapsed;
            UpdateActivityHintWidth();
        }

        // Every readable-and-writable property, copied. Written by reflection rather than by hand
        // because a QSO has some seventy fields and a list typed out here would be missing one within
        // a release - and the field it was missing is the field somebody would want back.
        private static QSO CopyOfQso(QSO source)
        {
            if (source == null) return null;
            var copy = new QSO();
            foreach (var p in typeof(QSO).GetProperties())
            {
                if (!p.CanRead || !p.CanWrite) continue;
                try { p.SetValue(copy, p.GetValue(source)); }
                catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            return copy;
        }

        private void ShowEditUndoBar()
        {
            if (_editUndoBefore == null || _editUndoTarget == null) return;

            string call = (_editUndoBefore.DXCall ?? string.Empty).Trim();
            PushUndo(new UndoStep
            {
                EditTarget = _editUndoTarget,
                EditBefore = _editUndoBefore,
                Label = "Edited " + (call.Length > 0 ? call : "a QSO"),
            });

            _editUndoBefore = null;
            _editUndoTarget = null;
        }

        private void UndoTheEdit(QSO live, QSO before)
        {
            if (before == null || live == null) return;

            try
            {
                // Back onto the SAME object the grid is showing, so the row changes under the operator
                // rather than after a reload - and the id is kept, because it is the row's identity and
                // the copy's id is only a copy of it.
                int id = live.id;
                foreach (var p in typeof(QSO).GetProperties())
                {
                    if (!p.CanRead || !p.CanWrite) continue;
                    try { p.SetValue(live, p.GetValue(before)); }
                    catch (Exception swallowed) { Log.Swallow(swallowed); }
                }
                live.id = id;

                DataAccess.GetInstance()?.Update(live);
                QSODataGrid.Items.Refresh();
                RebuildWorkedCountriesAndRefreshCluster();
                UpdateNumOfQSOs();

                HolyMessageBox.ShowSuccess(
                    "The edit was undone — " + ((before.DXCall ?? "").Trim().Length > 0 ? before.DXCall.Trim() : "the QSO")
                    + " is back as it was.", "Undo", this);
            }
            catch (Exception ex)
            {
                Log.Warn("Undoing an edit failed: " + ex.Message);
                HolyMessageBox.ShowError(
                    "The edit could not be undone.\n\n"
                    + ex.Message + "\n\n"
                    + "The QSO still carries your edit. Double-click it in the log and put the old "
                    + "value back by hand.\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Undo", this);
            }
        }

        private void Btn_DeleteUndo_Click(object sender, RoutedEventArgs e)
        {
            // ONE STEP OFF THE TOP. The button goes on offering the next one down, so several undos in
            // a row walk back through what was done - the same way the Log Workshop's does.
            if (_mainUndo.Count == 0) { ShowUndoBar(); return; }

            UndoStep step = _mainUndo.Pop();
            ShowUndoBar();

            if (step.IsEdit) { UndoTheEdit(step.EditTarget, step.EditBefore); return; }
            if (step.Deleted == null || step.Deleted.Count == 0) return;

            // ALL OF THEM BACK, OR NONE (DataAccess.RestoreQsos). They used to go back one at a time, each
            // failure swallowed: a delete of 300 could come back as 120, say "120 QSOs restored" as if
            // that were the job, and the other 180 were gone with the step.
            var dal = DataAccess.GetInstance();
            int[] newIds;
            try
            {
                if (dal == null) throw new InvalidOperationException("The database is not open.");
                newIds = dal.RestoreQsos(step.Deleted, step.DeletedLogIds);
            }
            catch (Exception ex)
            {
                // Nothing was written, so the step goes back where it was: Undo can be pressed again.
                Log.Warn("Undoing a delete failed, nothing was put back: " + ex.Message);
                _mainUndo.Push(step);
                ShowUndoBar();
                HolyMessageBox.ShowError(
                    "The delete could not be undone.\n\n"
                    + ex.Message + "\n\n"
                    + "Nothing was changed. Undo still holds these QSOs.\n"
                    + HolyMessageBox.WhatToDo(ex.Message, null),
                    "Undo", this);
                return;
            }
            for (int i = 0; i < newIds.Length; i++) step.Deleted[i].id = newIds[i];
            int restored = newIds.Length;

            // RELOADED, not added back one by one. A plain Add leaves them at the end, unsorted and
            // probably off-screen, which reads as "nothing came back".
            try
            {
                if (dal != null) ShowLogOnScreen(dal.GetQSOsForLog(dal.ActiveLogId));
            }
            catch (Exception ex) { Log.Warn("Reloading the log after Undo failed: " + ex.Message); }

            UpdateNumOfQSOs();
            RebuildWorkedCountriesAndRefreshCluster();

            HolyMessageBox.ShowSuccess(
                string.Format("{0:N0} QSO{1} restored.", restored, restored == 1 ? "" : "s"),
                "Undo", this);
        }

        // Right-click on Undo > Remove Undo (his request, 2026-12-12): he is happy with the change and
        // wants the screen back. Every step goes, not only the top one, or the button would stay. The
        // log is not touched. An edit still being typed keeps its own "before", so finishing it offers
        // Undo again - which is why this is not ClearUndo.
        private void RemoveUndoMenuItem_Click(object sender, RoutedEventArgs e)
        {
            _mainUndo.Clear();
            ShowUndoBar();
        }

        // Kept only because the XAML that used it has gone and something may still reference it; it
        // dismisses nothing now, because there is nothing to dismiss.
        private void Btn_DeleteUndoDismiss_Click(object sender, RoutedEventArgs e)
        {
        }

        // Long-press support for the undo icon: holding the button for ~700 ms clears the whole undo
        // stack at once, instead of stepping back one entry per click.
        private System.Windows.Threading.DispatcherTimer _undoResetTimer;
        private bool _undoResetFired;

        private void MainUndoButton_PreviewMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _undoResetFired = false;
            if (logRadioUndoStates.Count == 0) return;

            if (_undoResetTimer == null)
            {
                _undoResetTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(700)
                };
                _undoResetTimer.Tick += (s, ev) =>
                {
                    _undoResetTimer.Stop();
                    _undoResetFired = true;   // suppress the upcoming Click (single undo)
                    ResetLogRadioUndo();
                };
            }
            _undoResetTimer.Start();
        }

        private void MainUndoButton_PreviewMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            _undoResetTimer?.Stop();
        }

        private void MainUndoButton_MouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        {
            // Moved off the button before the hold completed - cancel the reset.
            _undoResetTimer?.Stop();
        }
    }
}
