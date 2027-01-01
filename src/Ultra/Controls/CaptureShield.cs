using System;
using System.Windows.Forms;
using Ultra.Native;

namespace Ultra.Controls
{
    /// <summary>
    /// Invisible, click-through child window covering the whole Ultra client area and kept topmost
    /// in the Z-order. Region-capture tools such as ShareX with "detect controls/windows" enabled
    /// enumerate child windows in Z-order and drop any control rect contained in an earlier entry;
    /// without this shield the title bar and video surface showed up as separate capture regions
    /// (the window got split into a 48px top strip plus the body). With it every other child and
    /// the inner mpv window are contained in one rect matching the whole window.
    /// </summary>
    internal sealed class CaptureShield : Control
    {
        private const int WS_EX_TRANSPARENT = 0x00000020;
        private const int WS_EX_LAYERED = 0x00080000;
        private const int LWA_ALPHA = 0x00000002;
        private const int WM_NCHITTEST = 0x0084;
        private const int HTTRANSPARENT = -1;

        public CaptureShield()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque | ControlStyles.Selectable, true);
            TabStop = false;
            BackColor = System.Drawing.Color.Black;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WS_EX_LAYERED | WS_EX_TRANSPARENT;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Fully transparent layered window: ShareX still sees its rectangle, the user sees nothing.
            try { NativeMethods.SetLayeredWindowAttributes(Handle, 0, 0, LWA_ALPHA); } catch { }
        }

        protected override void OnPaint(PaintEventArgs e) { }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCHITTEST) { m.Result = (IntPtr)HTTRANSPARENT; return; }
            base.WndProc(ref m);
        }
    }
}
