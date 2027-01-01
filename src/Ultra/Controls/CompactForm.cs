using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Native;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Compact always-on-top audio window ("поверх других окон"): cover thumb, title, artist, mini controls.</summary>
    internal sealed class CompactForm : Form
    {
        private readonly MainForm _main;
        private readonly Timer _tick;
        private RectangleF _prevR, _playR, _nextR, _restoreR, _trackR;
        private int _hot = -1; // 0 prev, 1 play, 2 next, 3 restore
        private bool _downPlay;

        public CompactForm(MainForm main)
        {
            _main = main;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = true;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current.Surface;
            Text = "Ultra";
            Icon = main.Icon;
            _tick = new Timer { Interval = 150 };
            _tick.Tick += (s, e) => { if (Visible) Invalidate(); };
        }

        public void ShowCompact(Rectangle bounds)
        {
            Ui.SetDpi(Math.Max(1f, GetDpi() / 96f));
            Bounds = bounds;
            _tick.Start();
            Show();
            BringToFront();
            Activate();
            Invalidate();
        }

        public void HideCompact()
        {
            _tick.Stop();
            Hide();
        }

        private float GetDpi()
        {
            try { if (IsHandleCreated) return NativeMethods.GetDpiForWindow(Handle); } catch { }
            return 96f;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ClassStyle |= 0x20000;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int pref = 2; NativeMethods.DwmSetWindowAttribute(Handle, 33, ref pref, 4); } catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width > 0 && Height > 0)
            {
                try { using (var p = Ui.Round(new RectangleF(0, 0, Width, Height), Ui.Pf(StrofyRadius()))) Region = new Region(p); } catch { }
            }
            LayoutRects();
        }

        private static float StrofyRadius() => Theme.Current != null && Theme.Current.Strofy ? 10f : 16f;

        private void LayoutRects()
        {
            int W = Width, H = Height;
            int cy = H - Ui.P(26);
            int s = Ui.P(32);
            float x = Ui.P(98);
            _prevR = new RectangleF(x, cy - s / 2f, s, s); x += s + Ui.P(2);
            int ps = Ui.P(36);
            _playR = new RectangleF(x, cy - ps / 2f, ps, ps); x += ps + Ui.P(2);
            _nextR = new RectangleF(x, cy - s / 2f, s, s);
            _restoreR = new RectangleF(W - Ui.P(40), cy - Ui.P(16), Ui.P(32), Ui.P(32));
            _trackR = new RectangleF(Ui.P(98), Ui.P(70), Math.Max(10, W - Ui.P(98) - Ui.P(18)), Ui.P(16));
        }

        private int Hit(Point p)
        {
            if (_prevR.Contains(p)) return 0;
            if (_playR.Contains(p)) return 1;
            if (_nextR.Contains(p)) return 2;
            if (_restoreR.Contains(p)) return 3;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h != _hot)
            {
                _hot = h;
                Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
                if (h == 3) TipWindow.ShowAt("Вернуть окно", RectangleToScreen(Rectangle.Round(_restoreR))); else TipWindow.HideTip();
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hot = -1; TipWindow.HideTip(); Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int h = Hit(e.Location);
                if (h == 3) { _main.ActCompactToggle(); return; }
                if (h == 0) { _main.ActPrev(); return; }
                if (h == 2) { _main.ActNext(); return; }
                if (h == 1) { _downPlay = true; Invalidate(); return; }
                if (_trackR.Contains(e.Location))
                {
                    var p = _main.Player;
                    if (p.Duration > 0)
                    {
                        float pad = Ui.Pf(7);
                        float f = Math.Max(0, Math.Min(1, (e.X - (_trackR.X + pad)) / Math.Max(1, _trackR.Width - pad * 2)));
                        p.Seek(p.Duration * f);
                        Invalidate();
                    }
                    return;
                }
                if (e.Clicks >= 2) { _main.ActCompactToggle(); return; }
                TipWindow.HideTip();
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_downPlay && e.Button == MouseButtons.Left)
            {
                _downPlay = false;
                if (_playR.Contains(e.Location)) _main.TogglePlayPause();
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            _main.ActVolumeStep(e.Delta > 0 ? 5 : -5, false);
            base.OnMouseWheel(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeMethods.WM_APPCOMMAND && _main != null)
            {
                int appCmd = (int)(((long)m.LParam >> 16) & 0x0FFF);
                if (_main.HandleAppCommand(appCmd)) { m.Result = (IntPtr)1; return; }
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var key = keyData & Keys.KeyCode;
            if (key == Keys.Escape) { _main.ActCompactToggle(); return true; }
            if (key == Keys.Space || key == Keys.K) { _main.TogglePlayPause(); return true; }
            if (key == Keys.MediaPlayPause || key == Keys.Pause) { _main.HandleAppCommand(NativeMethods.APPCOMMAND_MEDIA_PLAY_PAUSE); return true; }
            if (key == Keys.MediaStop) { _main.HandleAppCommand(NativeMethods.APPCOMMAND_MEDIA_STOP); return true; }
            if (key == Keys.MediaNextTrack) { _main.HandleAppCommand(NativeMethods.APPCOMMAND_MEDIA_NEXTTRACK); return true; }
            if (key == Keys.MediaPreviousTrack) { _main.HandleAppCommand(NativeMethods.APPCOMMAND_MEDIA_PREVIOUSTRACK); return true; }
            if (key == Keys.Left) { _main.ActSeekRel(-(_main.S != null ? _main.S.SeekStepBack : 10)); return true; }
            if (key == Keys.Right) { _main.ActSeekRel(_main.S != null ? _main.S.SeekStepFwd : 10); return true; }
            if (key == Keys.Up) { _main.ActVolumeStep(5, false); return true; }
            if (key == Keys.Down) { _main.ActVolumeStep(-5, false); return true; }
            if (key == Keys.M) { _main.ActToggleMute(); return true; }
            if (key == Keys.P) { _main.ActPrev(); return true; }
            if (key == Keys.N) { _main.ActNext(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                _main.ActCompactToggle();
                return;
            }
            base.OnFormClosing(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            var p = _main.Player;
            g.Clear(t.Surface);
            using (var pen = new Pen(t.Strofy ? t.Border : t.BorderStrong, 1f))
            using (var path = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(StrofyRadius())))
                g.DrawPath(pen, path);

            LayoutRects();
            int W = Width, H = Height;

            // Cover thumb
            var coverRect = new RectangleF(Ui.P(16), Ui.P(18), Ui.P(70), Ui.P(70));
            Ultra.Screens.AudioScreen.DrawCover(g, t, coverRect, Ui.Pf(10), _main.AudioCoverBitmap, _main.CompactTitle, true);

            // Texts
            float tx = Ui.P(98);
            float tw = W - tx - Ui.P(16);
            var fTitle = Ui.Font(13.5f, FontStyle.Bold);
            Ui.DrawText(g, _main.CompactTitle ?? "Нет трека", fTitle, t.Text, new RectangleF(tx, Ui.P(16), tw, Ui.P(22)), Ui.SfLeft);
            var fArtist = Ui.Font(12.5f);
            Ui.DrawText(g, _main.CompactArtist ?? "", fArtist, t.Text2, new RectangleF(tx, Ui.P(38), tw, Ui.P(20)), Ui.SfLeft);
            string tt = Fmt.Time(p != null ? p.Time : 0) + " / " + (p != null && p.Duration > 0 ? Fmt.Time(p.Duration) : "--:--");
            Ui.DrawText(g, tt, Ui.Font(11.5f), t.Text3, new RectangleF(tx, Ui.P(80), tw, Ui.P(16)), Ui.SfLeft);

            // Progress
            float padT = Ui.Pf(7);
            float x0 = _trackR.X + padT, x1 = _trackR.Right - padT, ty = _trackR.Y + _trackR.Height / 2f;
            Ui.FillRound(g, t.Track, new RectangleF(x0, ty - Ui.Pf(2), x1 - x0, Ui.Pf(4)), Ui.Pf(2));
            double dur = p != null ? p.Duration : 0, cur = p != null ? p.Time : 0;
            float frac = dur > 0 ? (float)Math.Max(0, Math.Min(1, cur / dur)) : 0;
            if (frac > 0) Ui.FillRound(g, t.Accent, new RectangleF(x0, ty - Ui.Pf(2), (x1 - x0) * frac, Ui.Pf(4)), Ui.Pf(2));
            using (var b = new SolidBrush(t.Dark ? Color.White : t.Accent)) g.FillEllipse(b, x0 + (x1 - x0) * frac - Ui.Pf(5.5f), ty - Ui.Pf(5.5f), Ui.Pf(11), Ui.Pf(11));

            // Buttons
            bool paused = p == null || p.Paused;
            bool ended = p != null && p.Ended;
            Color fg = t.Text;
            // prev
            if (_hot == 0) Ui.FillRound(g, Ui.WithAlpha(t.Text, t.Dark ? 24 : 16), _prevR, Ui.Pf(8));
            Ico.Draw(g, Ico.Prev, fg, _prevR.X + _prevR.Width / 2f, _prevR.Y + _prevR.Height / 2f, Ui.Pf(22));
            // play circle
            var pc = _hot == 1 ? t.AccentHover : t.Accent;
            using (var b = new SolidBrush(pc)) g.FillEllipse(b, _playR);
            Ico.Draw(g, ended ? Ico.Replay : paused ? Ico.Play : Ico.Pause, t.OnAccent, _playR.X + _playR.Width / 2f + (_downPlay ? 0 : (paused && !ended ? Ui.Pf(1) : 0)), _playR.Y + _playR.Height / 2f, Ui.Pf(22));
            // next
            if (_hot == 2) Ui.FillRound(g, Ui.WithAlpha(t.Text, t.Dark ? 24 : 16), _nextR, Ui.Pf(8));
            Ico.Draw(g, Ico.Next, fg, _nextR.X + _nextR.Width / 2f, _nextR.Y + _nextR.Height / 2f, Ui.Pf(22));
            // restore
            if (_hot == 3) Ui.FillRound(g, Ui.WithAlpha(t.Text, t.Dark ? 24 : 16), _restoreR, Ui.Pf(8));
            Ico.Draw(g, Ico.OpenInFull, _hot == 3 ? t.Text : t.Text2, _restoreR.X + _restoreR.Width / 2f, _restoreR.Y + _restoreR.Height / 2f, Ui.Pf(19));
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) TipWindow.HideTip();
        }
    }
}
