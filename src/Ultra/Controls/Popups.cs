using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.UI;

namespace Ultra.Controls
{
    internal sealed class MenuEntry
    {
        public string Text = "";
        public string Shortcut;
        public string Glyph;
        public bool Checked;
        public bool Enabled = true;
        public bool Separator;
        public bool Header;
        public Color? Tint;
        public Action Click;
    }

    /// <summary>Owner-drawn popup context menu that follows the app design system.</summary>
    internal sealed class MenuPopup : Form
    {
        private readonly List<MenuEntry> _items;
        private readonly int _itemH, _sepH, _headH, _padV;
        private readonly Font _font, _fontBold, _fontSmall, _fontGlyph, _fontGlyphSmall;
        private readonly int _checkCol, _padX, _gapIconText;
        private int _sel = -1;
        private int _hot = -1;

        private MenuPopup(List<MenuEntry> items, Point screenPt, bool alignRight)
        {
            _items = items;
            var t = Theme.Current;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = t.Dark ? Color.FromArgb(0x23, 0x26, 0x2C) : Color.White;
            TopMost = true;
            KeyPreview = true;
            _font = Ui.Font(13.5f);
            _fontBold = Ui.Font(13.5f, FontStyle.Bold);
            _fontSmall = Ui.Font(11.5f, FontStyle.Bold);
            _fontGlyph = Ico.Get(18f);
            _fontGlyphSmall = Ico.Get(16f);
            _itemH = Ui.P(36);
            _sepH = Ui.P(9);
            _headH = Ui.P(30);
            _padV = Ui.P(6);
            _padX = Ui.P(8);
            _gapIconText = Ui.P(8);
            _checkCol = Ui.P(26);

            bool anyCheck = false, anyGlyph = false;
            foreach (var it in items) { if (it.Checked) anyCheck = true; if (!string.IsNullOrEmpty(it.Glyph) && !it.Separator && !it.Header) anyGlyph = true; }
            int checkW = anyCheck ? _checkCol : 0;
            int glyphW = anyGlyph ? Ui.P(24) : 0;

            using (var g = CreateGraphics())
            {
                float maxText = 0, maxShortcut = 0;
                foreach (var it in items)
                {
                    if (it.Separator || it.Header) continue;
                    var sz = g.MeasureString(it.Text, it.Enabled ? _font : _font, 2000, Ui.SfLeft);
                    if (sz.Width > maxText) maxText = sz.Width;
                    if (!string.IsNullOrEmpty(it.Shortcut))
                    {
                        var ss = g.MeasureString(it.Shortcut, _fontSmall, 400, Ui.SfLeft);
                        if (ss.Width > maxShortcut) maxShortcut = ss.Width;
                    }
                }
                float glyphArea = anyGlyph ? Ui.P(24) + _gapIconText : 0;
                float w = _padX * 2 + checkW + glyphArea + maxText + (maxShortcut > 0 ? maxShortcut + Ui.P(26) : 0) + Ui.P(10);
                w = Math.Max(w, Ui.P(196));
                w = Math.Min(w, Ui.P(460));
                float h = _padV * 2;
                foreach (var it in items) h += it.Separator ? _sepH : it.Header ? _headH : _itemH;
                var scr = Screen.FromPoint(screenPt).WorkingArea;
                int wi = (int)Math.Ceiling(w), hi = (int)Math.Ceiling(h);
                int x = alignRight ? screenPt.X - wi : screenPt.X;
                int y = screenPt.Y;
                if (x + wi > scr.Right) x = scr.Right - wi;
                if (x < scr.Left) x = scr.Left;
                if (y + hi > scr.Bottom) y = screenPt.Y - hi; // flip above anchor
                if (y < scr.Top) y = scr.Top;
                Bounds = new Rectangle(x, y, wi, hi);
            }
            BuildRegion();
            Deactivate += (s, e) => { if (!IsDisposed) Close(); };
        }

        private void BuildRegion()
        {
            using (var p = Ui.Round(new RectangleF(0, 0, Width, Height), Ui.Pf(13)))
                Region = new Region(p);
        }

        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; cp.ClassStyle |= 0x20000; return cp; }
        }

        protected override bool ShowWithoutActivation => false;

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try
            {
                int ver = Environment.OSVersion.Version.Build;
                if (ver >= 22000) { int pref = 2; Native.NativeMethods.DwmSetWindowAttribute(Handle, 33, ref pref, 4); }
            }
            catch { }
        }

        public static void Show(Control owner, IEnumerable<MenuEntry> entries, Point screenPt, bool alignRight = false)
        {
            var list = new List<MenuEntry>();
            foreach (var e in entries) list.Add(e);
            if (list.Count == 0) return;
            TipWindow.HideTip();
            var form = owner.FindForm();
            var popup = new MenuPopup(list, screenPt, alignRight);
            if (form != null && form.Visible) popup.Show(form); else popup.Show();
            popup.Activate();
        }

        private List<int> Selectable()
        {
            var res = new List<int>();
            for (int i = 0; i < _items.Count; i++) if (!_items[i].Separator && !_items[i].Header && _items[i].Enabled) res.Add(i);
            return res;
        }

        private int HitTest(Point p)
        {
            if (p.X < 0 || p.X >= Width) return -1;
            int y = _padV;
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                int h = it.Separator ? _sepH : it.Header ? _headH : _itemH;
                if (p.Y >= y && p.Y < y + h) return (it.Separator || it.Header || !it.Enabled) ? -1 : i;
                y += h;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTest(e.Location);
            if (h != _hot) { _hot = h; _sel = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { _hot = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int h = HitTest(e.Location);
                if (h >= 0) Activate(h);
            }
            else if (e.Button == MouseButtons.Right) Close();
            base.OnMouseDown(e);
        }

        private void Activate(int index)
        {
            if (index < 0 || index >= _items.Count) return;
            var it = _items[index];
            if (!it.Enabled || it.Separator || it.Header) return;
            var action = it.Click;
            Close();
            action?.Invoke();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            var sel = Selectable();
            if (keyData == Keys.Escape) { Close(); return true; }
            if (keyData == Keys.Down || keyData == Keys.Up)
            {
                if (sel.Count > 0)
                {
                    int pos = sel.IndexOf(_sel);
                    if (keyData == Keys.Down) pos = (pos + 1) % sel.Count;
                    else pos = pos <= 0 ? sel.Count - 1 : pos - 1;
                    _sel = sel[pos]; _hot = -1; Invalidate();
                }
                return true;
            }
            if (keyData == Keys.Enter || keyData == Keys.Space)
            {
                if (_sel >= 0) Activate(_sel);
                return true;
            }
            if (keyData == Keys.Home || keyData == Keys.End)
            {
                if (sel.Count > 0) { _sel = keyData == Keys.Home ? sel[0] : sel[sel.Count - 1]; Invalidate(); }
                return true;
            }
            if (keyData == Keys.Tab) { Close(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            if (t.Strofy)
            {
                float rad = Ui.Pf(10);
                Ui.FillRound(g, t.Surface, new RectangleF(0, 0, Width, Height), rad);
                Ui.StrokeRound(g, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), rad, 1f);
            }
            else
            {
                Color bg = t.Dark ? Color.FromArgb(0xF6, 0x20, 0x23, 0x29) : Color.FromArgb(0xFC, 0xFF, 0xFF, 0xFF);
                Color border = t.Dark ? Color.FromArgb(0x40, 0x44, 0x4D) : Color.FromArgb(0xDD, 0xE0, 0xE4);
                Ui.FillRound(g, bg, new RectangleF(0, 0, Width, Height), Ui.Pf(13));
                Ui.StrokeRound(g, border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(13), 1f);
            }

            bool strofy = t.Strofy;
            if (strofy)
            {
                // «Строфы»: flat surface menu with 1px line border and ink hover rows (10px radius).
                Ui.FillRound(g, t.Surface, new RectangleF(0, 0, Width, Height), Ui.Pf(10));
                Ui.StrokeRound(g, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(10), 1f);
            }
            bool anyCheck = false, anyGlyph = false;
            foreach (var it in _items) { if (it.Checked) anyCheck = true; if (!string.IsNullOrEmpty(it.Glyph) && !it.Separator && !it.Header) anyGlyph = true; }
            int checkW = anyCheck ? _checkCol : 0;
            int glyphW = anyGlyph ? Ui.P(24) : 0;

            int y = _padV;
            for (int i = 0; i < _items.Count; i++)
            {
                var it = _items[i];
                if (it.Separator)
                {
                    Color sep = strofy ? t.Border : (t.Dark ? Color.FromArgb(0x33, 0x37, 0x40) : Color.FromArgb(0xE2, 0xE5, 0xE9));
                    g.DrawLine(Ui.Pen(sep, 1f), Ui.Pf(12), y + _sepH / 2f, Width - Ui.Pf(12), y + _sepH / 2f);
                    y += _sepH; continue;
                }
                if (it.Header)
                {
                    g.DrawString(it.Text, _fontSmall, Ui.Brush(t.Text3), new RectangleF(Ui.Pf(12), y, Width - Ui.Pf(24), _headH), Ui.SfLeftTop);
                    y += _headH; continue;
                }
                var row = new RectangleF(_padX, y + Ui.Pf(1), Width - 2 * _padX, _itemH - Ui.Pf(2));
                bool hl = i == _sel || i == _hot;
                Color hlCol = strofy ? t.SurfaceHi : (t.Dark ? Color.FromArgb(0x34, 0x38, 0x41) : Color.FromArgb(0xEE, 0xEF, 0xF2));
                if (hl && it.Enabled) Ui.FillRound(g, hlCol, row, Ui.Pf(strofy ? 6 : 9));

                float x = _padX + Ui.Pf(2);
                Color fg = !it.Enabled ? t.Text3 : (it.Tint ?? t.Text);
                if (anyCheck)
                {
                    if (it.Checked) Ico.Draw(g, Ico.Check, t.Accent, x + _checkCol / 2f - Ui.Pf(2), y + _itemH / 2f, Ui.Pf(17));
                    x += _checkCol;
                }
                if (anyGlyph)
                {
                    if (!string.IsNullOrEmpty(it.Glyph)) Ico.Draw(g, it.Glyph, fg, x + glyphW / 2f - Ui.Pf(2), y + _itemH / 2f, Ui.Pf(18));
                    x += glyphW + _gapIconText;
                }
                float right = Width - Ui.Pf(12);
                if (!string.IsNullOrEmpty(it.Shortcut))
                {
                    g.DrawString(it.Shortcut, _fontSmall, Ui.Brush(t.Text3), new RectangleF(Width - Ui.Pf(140), y, Ui.Pf(128), _itemH), Ui.SfRight);
                    right -= Ui.Pf(64);
                }
                g.DrawString(it.Text, (it.Checked || (hl && it.Enabled)) ? _font : _font, Ui.Brush(fg), new RectangleF(x, y, Math.Max(10, right - x), _itemH), Ui.SfLeft);
                y += _itemH;
            }
        }
    }

    /// <summary>Non-activating toast pill shown above the control bar.</summary>
    internal sealed class Toast : Form
    {
        private static Toast _inst;
        private readonly Timer _timer = new Timer();
        private string _text = "";
        private Toast()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            _timer.Tick += (s, e) => { _timer.Stop(); Hide(); };
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000 | 0x20; return cp; } // toolwindow | noactivate | transparent
        }
        public static void Show(Form owner, string text, int ms = 2300)
        {
            if (owner == null || string.IsNullOrEmpty(text)) return;
            if (_inst == null || _inst.IsDisposed) _inst = new Toast();
            var toast = _inst;
            toast._text = text;
            var f = Ui.Font(13f);
            int w, h;
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                var sz = g.MeasureString(text, f, Ui.P(520), Ui.SfLeft);
                w = (int)Math.Ceiling(sz.Width) + Ui.P(36); h = Ui.P(38);
            }
            if (w > Ui.P(560)) w = Ui.P(560);
            var area = owner.RectangleToScreen(owner.ClientRectangle);
            int x2 = area.Left + (area.Width - w) / 2;
            int y2 = area.Bottom - Ui.P(126) - h;
            if (y2 < area.Top + Ui.P(50)) y2 = area.Top + Ui.P(50);
            var nb = new Rectangle(x2, y2, w, h);
            if (toast.Bounds != nb) toast.Bounds = nb;
            float regionRad = Theme.Current != null && Theme.Current.Strofy ? Ui.Pf(8) : Ui.Pf(19);
            using (var p = Ui.Round(new RectangleF(0, 0, toast.Width, toast.Height), regionRad)) toast.Region = new Region(p);
            toast.Invalidate();
            if (!toast.Visible) toast.Show(owner);
            toast.BringToFront();
            toast._timer.Stop(); toast._timer.Interval = ms; toast._timer.Start();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            var full = new RectangleF(0, 0, Width, Height);
            if (t.Strofy)
            {
                // «Строфы」 toast: ink pill with onInk text, 8px corners.
                Ui.FillRound(g, t.Text, full, Ui.Pf(8));
                g.DrawString(_text, Ui.Font(12.5f, FontStyle.Bold), Ui.Brush(t.OnAccent), ClientRectangle, Ui.SfCenter);
                return;
            }
            Ui.FillRound(g, t.Dark ? Color.FromArgb(0xF2, 0x24, 0x27, 0x2F) : Color.FromArgb(0xF2, 0x1F, 0x22, 0x28), full, Height / 2f);
            Ui.StrokeRound(g, t.Dark ? Color.FromArgb(0x44, 0x49, 0x54) : Color.FromArgb(0x30, 0x33, 0x3A), new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Height / 2f, 1f);
            g.DrawString(_text, Ui.Font(13f), Ui.Brush(Color.FromArgb(0xF2, 0xF3, 0xF5)), ClientRectangle, Ui.SfCenter);
        }
    }
}
