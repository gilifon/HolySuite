using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HolyLogger
{
    // The Windows color window, with two things it lacks (his requests, 2026-12-20).
    //
    // 1. THE COLOR SCALE WORKS AT THE FIRST CLICK. The scale sets only the hue and the strength of a
    //    color and leaves its brightness alone. Opened on black the brightness is 0, so every point of the
    //    scale was still black (and on white, still white) until a ready color was pressed. So for those two
    //    it opens at middle brightness. OK with nothing touched then counts as Cancel: the color stays as it was.
    //
    // 2. ColorMoved tells of every color pointed at while the window is open. Windows has no event for it,
    //    so the window's own Red, Green and Blue boxes are read a few times a second.
    internal sealed class LiveColorDialog : ColorDialog
    {
        private const int WM_INITDIALOG = 0x0110;
        private const int LumBox = 705, RedBox = 706, GreenBox = 707, BlueBox = 708;   // color.dlg ids
        private const int BrightnessMax = 240, BrightnessMiddle = 120;

        [DllImport("user32.dll")]
        private static extern uint GetDlgItemInt(IntPtr dialog, int id, out bool ok, bool signed);
        [DllImport("user32.dll")]
        private static extern bool SetDlgItemInt(IntPtr dialog, int id, uint value, bool signed);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;

        // The map's window while it is on the screen, zero when it is not - set by MainWindow.
        public static Func<IntPtr> MapWindowHandle;

        // The window this one must not cover (zero: none).
        public IntPtr KeepClearOf;

        private readonly Timer _watch = new Timer { Interval = 40 };
        private IntPtr _dialog;
        private Color? _last;
        private bool _moved, _brightened;

        public event Action<Color> ColorMoved;

        public LiveColorDialog()
        {
            FullOpen = true;
            _watch.Tick += (s, e) => Look();
        }

        protected override bool RunDialog(IntPtr owner)
        {
            _last = null;
            _moved = _brightened = false;
            bool ok;
            try { ok = base.RunDialog(owner); }
            finally { _watch.Stop(); _dialog = IntPtr.Zero; }
            return ok && (_moved || !_brightened);
        }

        protected override IntPtr HookProc(IntPtr hWnd, int msg, IntPtr wparam, IntPtr lparam)
        {
            IntPtr result = base.HookProc(hWnd, msg, wparam, lparam);
            if (msg == WM_INITDIALOG)
            {
                _dialog = hWnd;
                uint brightness = GetDlgItemInt(hWnd, LumBox, out bool ok, false);
                if (ok && (brightness == 0 || brightness >= BrightnessMax))
                    _brightened = SetDlgItemInt(hWnd, LumBox, BrightnessMiddle, false);
                _last = Read();
                _watch.Start();
                try { MoveClear(); } catch (Exception swallowed) { Log.Swallow(swallowed); }
            }
            // OK pressed before the next look: what it was pressed on still counts as chosen.
            else if (msg == 0x0111 /* WM_COMMAND */ && ((long)wparam & 0xFFFF) == 1 /* OK */) Look();
            return result;
        }

        // BESIDE THE MAP, NEVER ON IT (his screenshot, 2026-12-20): Windows opens the color window in the
        // middle of the screen, and there it hid half of the map whose color was being chosen.
        private void MoveClear()
        {
            if (KeepClearOf == IntPtr.Zero
                || !GetWindowRect(KeepClearOf, out RECT k) || !GetWindowRect(_dialog, out RECT d)) return;
            var keep = Rectangle.FromLTRB(k.Left, k.Top, k.Right, k.Bottom);
            var areas = new System.Collections.Generic.List<Rectangle> { Screen.FromRectangle(keep).WorkingArea };
            foreach (var screen in Screen.AllScreens)
                if (!areas.Contains(screen.WorkingArea)) areas.Add(screen.WorkingArea);
            Point at = PlaceBeside(keep, new Size(d.Right - d.Left, d.Bottom - d.Top), areas);
            SetWindowPos(_dialog, IntPtr.Zero, at.X, at.Y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        }

        // Left of it, right, above, below - on its own monitor first, then on the others. With no free
        // place anywhere (a map that fills the screen), the place that covers the least of it.
        internal static Point PlaceBeside(Rectangle keep, Size size, System.Collections.Generic.IList<Rectangle> areas)
        {
            const int gap = 8;
            Point best = Point.Empty;
            long least = long.MaxValue;
            foreach (var area in areas)
            {
                foreach (var wanted in new[]
                {
                    new Point(keep.Left - gap - size.Width, keep.Top),
                    new Point(keep.Right + gap, keep.Top),
                    new Point(keep.Left, keep.Top - gap - size.Height),
                    new Point(keep.Left, keep.Bottom + gap)
                })
                {
                    // Always whole on the screen.
                    var at = new Point(Math.Max(area.Left, Math.Min(wanted.X, area.Right - size.Width)),
                                       Math.Max(area.Top, Math.Min(wanted.Y, area.Bottom - size.Height)));
                    var over = Rectangle.Intersect(keep, new Rectangle(at, size));
                    long covered = (long)over.Width * over.Height;
                    if (covered == 0) return at;
                    if (covered < least) { least = covered; best = at; }
                }
            }
            return best;
        }

        private Color? Read()
        {
            uint r = GetDlgItemInt(_dialog, RedBox, out bool okR, false);
            uint g = GetDlgItemInt(_dialog, GreenBox, out bool okG, false);
            uint b = GetDlgItemInt(_dialog, BlueBox, out bool okB, false);
            if (!okR || !okG || !okB || r > 255 || g > 255 || b > 255) return null;   // a box being typed in
            return Color.FromArgb((int)r, (int)g, (int)b);
        }

        private void Look()
        {
            if (_dialog == IntPtr.Zero) return;
            Color? now = Read();
            if (now == null || now == _last) return;
            _last = now;
            _moved = true;
            try { ColorMoved?.Invoke(now.Value); } catch (Exception swallowed) { Log.Swallow(swallowed); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _watch.Dispose();
            base.Dispose(disposing);
        }

        // Choose the color of one theme token, seen on the program itself while it is being chosen.
        // Null: cancelled, and the program is back in the color it had.
        public static string PickForToken(string token, System.Windows.Media.Color current)
        {
            string before = Hex(Color.FromArgb(current.R, current.G, current.B));
            using (var dlg = new LiveColorDialog { Color = Color.FromArgb(current.R, current.G, current.B) })
            {
                if (token == "MapBg" && MapWindowHandle != null) dlg.KeepClearOf = MapWindowHandle();
                dlg.ColorMoved += c => ThemeManager.Preview(token, Hex(c));
                if (dlg.ShowDialog() == DialogResult.OK) return Hex(dlg.Color);
                if (dlg._moved) ThemeManager.Preview(token, before);
                return null;
            }
        }

        private static string Hex(Color c) => string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
    }
}
