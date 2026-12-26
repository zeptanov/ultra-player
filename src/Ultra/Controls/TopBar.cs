using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Ultra.Native;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Top bar: brand + current title (drag region) and window caption buttons.</summary>
    internal sealed class TopBar : Control
    {
        private readonly MainForm _main;
        private RectangleF _minR, _maxR, _closeR, _titleR;
        private int _hot = -1; // 1 min, 2 max, 3 close
        private bool _showCloseTip;

        public TopBar(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }

        private new void Layout()
        {
            float bw = Ui.Pf(44), bh = Ui.Pf(30);
            float right = Width - Ui.Pf(6);
            float cy = Height / 2f;
            _closeR = new RectangleF(right - bw, cy - bh / 2, bw, bh);
            _maxR = new RectangleF(_closeR.X - bw - Ui.Pf(2), cy - bh / 2, bw, bh);
            _minR = new RectangleF(_maxR.X - bw - Ui.Pf(2), cy - bh / 2, bw, bh);
            float brandW = Ui.Pf(24 + 34 + 10);
            _titleR = new RectangleF(Ui.Pf(12) + brandW, 0, Math.Max(0, _minR.X - Ui.Pf(16) - (Ui.Pf(12) + brandW)), Height);
        }

        private int Hit(Point p)
        {
            if (_closeR.Contains(p)) return 3;
            if (_maxR.Contains(p)) return 2;
            if (_minR.Contains(p)) return 1;
            return 0;
        }

        protected override void OnResize(EventArgs e) { Layout(); base.OnResize(e); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h != _hot)
            {
                _hot = h;
                TipWindow.HideTip();
                if (h == 1) TipWindow.ShowAt("Свернуть", RectangleToScreen(Rectangle.Round(_minR)), false);
                else if (h == 2) TipWindow.ShowAt(_main.WindowState == FormWindowState.Maximized ? "Восстановить" : "Развернуть", RectangleToScreen(Rectangle.Round(_maxR)), false);
                else if (h == 3) TipWindow.ShowAt("Закрыть", RectangleToScreen(Rectangle.Round(_closeR)), false);
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = -1; TipWindow.HideTip(); Invalidate(); base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int h = Hit(e.Location);
                if (h == 1) { _main.WindowState = FormWindowState.Minimized; return; }
                if (h == 2) { _main.ToggleMaximize(); return; }
                if (h == 3) { _main.Close(); return; }
                if (e.Clicks >= 2) { _main.ToggleMaximize(); return; }
                TipWindow.HideTip();
                _main.BeginWindowDrag();
            }
            else if (e.Button == MouseButtons.Right)
            {
                _main.BeginWindowDrag();
            }
            base.OnMouseDown(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            base.WndProc(ref m);
        }

        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Layout();
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            using (var b = new SolidBrush(t.TitleBar)) g.FillRectangle(b, ClientRectangle);
            using (var pen = new Pen(t.Border, 1f)) g.DrawLine(pen, 0, Height - 0.5f, Width, Height - 0.5f);

            // Brand mark
            float cy = Height / 2f;
            float markSize = Ui.Pf(22);
            var mark = new RectangleF(Ui.Pf(14), cy - markSize / 2, markSize, markSize);
            Ui.FillRound(g, t.Accent, mark, Ui.Pf(6));
            Ico.Draw(g, Ico.Play, t.OnAccent, mark.X + mark.Width / 2f + Ui.Pf(0.5f), mark.Y + mark.Height / 2f, Ui.Pf(15));
            using (var fb = Ui.Font(12.5f, FontStyle.Bold))
                Ui.DrawText(g, "Ultra", fb, t.TitleBarText, new RectangleF(mark.Right + Ui.Pf(8), 0, Ui.Pf(60), Height), Ui.SfLeft);

            // Current title
            string title = _main.WindowTitleText;
            if (!string.IsNullOrEmpty(title))
            {
                using (var f = Ui.Font(12.5f))
                    Ui.DrawText(g, title, f, t.TitleBarText2, _titleR, Ui.SfLeft);
            }

            // Caption buttons
            bool max = _main.WindowState == FormWindowState.Maximized;
            DrawCaptionButton(g, _minR, 1, t, "min", false);
            DrawCaptionButton(g, _maxR, 2, t, max ? "restore" : "max", false);
            DrawCaptionButton(g, _closeR, 3, t, "close", false);
        }

        private void DrawCaptionButton(Graphics g, RectangleF r, int id, Theme t, string kind, bool unused)
        {
            bool hot = _hot == id;
            if (hot)
            {
                Color bg = id == 3 ? Color.FromArgb(0xC4, 0x2B, 0x1C) : t.ControlBtnHover;
                Ui.FillRound(g, bg, r, Ui.Pf(6));
            }
            Color fg = (id == 3 && hot) ? Color.White : t.TitleBarText;
            float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            float s = Ui.Pf(4.5f);
            using (var pen = new Pen(fg, Math.Max(1f, Ui.Pf(1.1f))))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                if (kind == "min") g.DrawLine(pen, cx - s, cy, cx + s, cy);
                else if (kind == "max")
                {
                    using (var p = Ui.Round(new RectangleF(cx - s, cy - s, s * 2, s * 2), Ui.Pf(1.2f))) g.DrawPath(pen, p);
                }
                else if (kind == "restore")
                {
                    using (var p = Ui.Round(new RectangleF(cx - s, cy - s + Ui.Pf(1.6f), s * 2 - Ui.Pf(1.4f), s * 2 - Ui.Pf(1.6f)), Ui.Pf(1.2f))) g.DrawPath(pen, p);
                    g.DrawLines(pen, new[]
                    {
                        new PointF(cx - s + Ui.Pf(1.8f), cy - s + Ui.Pf(1.4f)),
                        new PointF(cx - s + Ui.Pf(1.8f), cy - s),
                        new PointF(cx + s, cy - s),
                        new PointF(cx + s, cy + s - Ui.Pf(2f)),
                        new PointF(cx + s - Ui.Pf(1.6f), cy + s - Ui.Pf(2f)),
                    });
                }
                else
                {
                    g.DrawLine(pen, cx - s, cy - s, cx + s, cy + s);
                    g.DrawLine(pen, cx + s, cy - s, cx - s, cy + s);
                }
            }
        }
    }
}
