using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.UI;

namespace Ultra.Controls
{
    internal sealed partial class MainForm
    {
        // ================= Aspect-ratio lock & top anchoring =================
        private bool _aspectAdjusting;

        /// <summary>Aspect ratio (w/h) to lock the window to, or 0 when the lock does not apply
        /// (off, fullscreen, compact, maximized, no active video).</summary>
        private double EffectiveVideoAspect()
        {
            if (S == null || !S.AspectLock) return 0;
            if (_fullscreen || _compactMode || WindowState != FormWindowState.Normal) return 0;
            var p = Player;
            if (!_ready || p == null || _current == null || _showHome) return 0;
            if (!VideoStageVisible) return 0;
            double a = p.Aspect;
            return a >= 0.1 && a <= 20 ? a : 0;
        }

        /// <summary>Height of the custom top bar that sits above the video area.</summary>
        private int TopHeightForAspect() => _fullscreen || _compactMode ? 0 : Ui.TitleH;

        /// <summary>Resizes the window so the video area matches the picture's exact aspect ratio
        /// (current width is kept where possible; the window stays horizontally centred and on screen).</summary>
        private void ApplyAspectLockToWindow()
        {
            if (_aspectAdjusting) return;
            double a = EffectiveVideoAspect();
            if (a < 0.1) return;
            var b = Bounds;
            int topH = TopHeightForAspect();
            int w = b.Width;
            int h = (int)Math.Round(w / a) + topH;
            var wa = Screen.FromRectangle(b).WorkingArea;
            int minW = MinimumSize.Width, minH = Math.Max(MinimumSize.Height, topH + Ui.P(120));
            if (h > wa.Height) { h = wa.Height; w = (int)Math.Round((h - topH) * a); }
            if (w > wa.Width) { w = wa.Width; h = (int)Math.Round(w / a) + topH; }
            if (w < minW) { w = minW; h = (int)Math.Round(w / a) + topH; }
            if (h < minH) { h = minH; w = (int)Math.Round((h - topH) * a); }
            if (w == b.Width && h == b.Height) return;
            int nx = b.Left + (b.Width - w) / 2;
            int ny = b.Top;
            if (ny + h > wa.Bottom) ny = Math.Max(wa.Top, wa.Bottom - h);
            if (nx < wa.Left) nx = wa.Left;
            if (nx + w > wa.Right) nx = wa.Right - w;
            _aspectAdjusting = true;
            try { Bounds = new Rectangle(nx, ny, w, h); }
            finally { _aspectAdjusting = false; }
        }

        /// <summary>WM_SIZING handler: keeps the video area at the video's aspect ratio while the user
        /// drags a window edge/corner. Returns true when the rect was adjusted.</summary>
        private bool HandleAspectSizing(Message m)
        {
            double a = EffectiveVideoAspect();
            if (a < 0.1) return false;
            try
            {
                var rc = Marshal.PtrToStructure<RECT>(m.LParam);
                int edge = (int)m.WParam; // WMSZ_LEFT..WMSZ_BOTTOMRIGHT (1..8)
                int topH = TopHeightForAspect();
                int w = rc.Right - rc.Left;
                int h = rc.Bottom - rc.Top;
                int minW = MinimumSize.Width, minH = Math.Max(MinimumSize.Height, topH + Ui.P(120));
                // Horizontal edges and corners: width leads, height follows. Top/bottom edges: height leads.
                bool widthLeads = edge == 1 || edge == 2 || edge == 4 || edge == 5 || edge == 7 || edge == 8;
                if (widthLeads)
                {
                    if (w < minW) w = minW;
                    h = (int)Math.Round(w / a) + topH;
                    if (h < minH) { h = minH; w = (int)Math.Round((h - topH) * a); }
                }
                else
                {
                    if (h < minH) h = minH;
                    w = (int)Math.Round((h - topH) * a);
                    if (w < minW) { w = minW; h = (int)Math.Round(w / a) + topH; }
                }
                switch (edge)
                {
                    case 1: rc.Left = rc.Right - w; rc.Bottom = rc.Top + h; break;          // left: right + top fixed
                    case 3: rc.Top = rc.Bottom - h; rc.Right = rc.Left + w; break;          // top: bottom + left fixed
                    case 4: rc.Left = rc.Right - w; rc.Top = rc.Bottom - h; break;          // top-left: right + bottom fixed
                    case 5: rc.Right = rc.Left + w; rc.Top = rc.Bottom - h; break;          // top-right: left + bottom fixed
                    case 6: rc.Bottom = rc.Top + h; rc.Right = rc.Left + w; break;          // bottom: top + left fixed
                    case 7: rc.Left = rc.Right - w; rc.Bottom = rc.Top + h; break;          // bottom-left: right + top fixed
                    default: rc.Right = rc.Left + w; rc.Bottom = rc.Top + h; break;         // right / bottom-right: left + top fixed
                }
                Marshal.StructureToPtr(rc, m.LParam, false);
                return true;
            }
            catch { return false; }
        }

        /// <summary>With the aspect lock off, the picture is anchored to the top only while the bottom
        /// control bar is visible (the bar then covers the black letterbox); when the bar hides the
        /// picture centres again. With the lock on, the video fills the window, so it stays centred.</summary>
        public void UpdateVideoAlign()
        {
            try
            {
                var p = Player;
                if (!_ready || p == null) return;
                bool top = S != null && !S.AspectLock && _overlayVisible && VideoStageVisible;
                p.SetVideoAlignTop(top);
            }
            catch { }
        }
    }
}
