using System;
using System.Drawing;
using System.Windows.Forms;
using Ultra.Native;

namespace Ultra.Controls
{
    /// <summary>Native child window where libmpv renders video (vo=gpu, wid=this.Handle).</summary>
    internal sealed class VideoSurface : Control
    {
        private readonly MainForm _main;
        private bool _hideCursor;
        private bool _dragOver;

        public VideoSurface(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Color.FromArgb(0x0A, 0x0A, 0x0C);
            TabStop = false;
            AllowDrop = true;
        }

        public bool HideCursor
        {
            get { return _hideCursor; }
            set { _hideCursor = value; if (!value) Invalidate(); }
        }

        public bool DropHighlight
        {
            get { return _dragOver; }
            set { if (_dragOver != value) { _dragOver = value; Invalidate(); } }
        }

        private const int WM_SETCURSOR = 0x0020;
        private const int HTCLIENT = 1;

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            if (m.Msg == WM_SETCURSOR && _hideCursor && ((int)m.LParam & 0xFFFF) == HTCLIENT)
            {
                NativeMethods.SetCursor(IntPtr.Zero);
                m.Result = (IntPtr)1;
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Ultra.Core.Perf.Mark($"video resize {Width}x{Height}");
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_dragOver)
            {
                var g = e.Graphics;
                using (var pen = new Pen(UI.Theme.Current.Accent, UI.Ui.Pf(2.5f)))
                {
                    float m = pen.Width / 2 + UI.Ui.Pf(4);
                    g.DrawRectangle(pen, m, m, Width - 2 * m, Height - 2 * m);
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _main.NotifyPointerMove(PointToScreen(e.Location));
            base.OnMouseMove(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            _main.NotifyActivity();
            if (e.Button == MouseButtons.Left)
            {
                if (e.Clicks >= 2) _main.ActFullscreenToggle();
                else _main.TogglePlayPause();
            }
            else if (e.Button == MouseButtons.Right)
            {
                _main.ShowContextMenu(this, PointToScreen(e.Location));
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            _main.NotifyActivity();
            _main.ActVolumeStep(e.Delta > 0 ? 5 : -5, true);
            base.OnMouseWheel(e);
        }
    }
}
