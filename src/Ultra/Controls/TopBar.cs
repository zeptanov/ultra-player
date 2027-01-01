using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Ultra.Native;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Top bar: brand + current title (drag region) and window caption buttons.
    /// In the «Строфы» style it becomes a minimal title bar: theme switch (sun/moon) on the left,
    /// centered caption, traffic-light window buttons on the right.</summary>
    internal sealed class TopBar : Control
    {
        private readonly MainForm _main;
        private RectangleF _minR, _maxR, _closeR, _titleR;
        private RectangleF _swLightR, _swDarkR;
        private RectangleF _homeR, _gearR, _pinR;
        private int _hot = -1; // 1 min, 2 max, 3 close, 4 light theme, 5 dark theme, 6 home, 7 pin (always on top), 8 settings

        // Theme capsule thumb animation: slides the selected pill between sun and moon.
        // Only the tiny capsule rect is invalidated for ~170 ms, and LiteMode skips it entirely.
        private readonly System.Windows.Forms.Timer _themeAnim;
        private DateTime _themeAnimStart;
        private float _themeAnimFrom, _themeAnimPos, _themeTarget;
        private const int ThemeAnimMs = 170;

        private bool HomeVisible => _main != null && _main.ShowHomeButton;

        public TopBar(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            _themeAnimPos = _themeTarget = Theme.Current != null && Theme.Current.Dark ? 1f : 0f;
            _themeAnim = new System.Windows.Forms.Timer { Interval = 15 };
            _themeAnim.Tick += (s, e) => TickThemeAnim();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                try { _themeAnim.Stop(); _themeAnim.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        /// <summary>Starts (or redirects) the slide animation of the theme capsule thumb.</summary>
        public void AnimateTheme(bool dark)
        {
            if (_themeAnim == null) return;
            if (!_themeAnim.Enabled) _themeAnimPos = Theme.Current != null && Theme.Current.Dark ? 1f : 0f;
            StartThemeAnim(dark);
        }

        private void StartThemeAnim(bool dark)
        {
            float target = dark ? 1f : 0f;
            _themeAnimFrom = _themeAnimPos;
            _themeTarget = target;
            _themeAnimStart = DateTime.UtcNow;
            if (_main.AnimationsEnabled && Math.Abs(_themeAnimFrom - target) > 0.01f)
            {
                if (!_themeAnim.Enabled) _themeAnim.Start();
            }
            else
            {
                _themeAnim.Stop();
                _themeAnimPos = target;
            }
            InvalidateThemeSwitch();
        }

        private void TickThemeAnim()
        {
            if (_main == null || !_main.AnimationsEnabled || !IsHandleCreated || !Visible)
            {
                _themeAnim.Stop();
                _themeAnimPos = _themeTarget;
                InvalidateThemeSwitch();
                return;
            }
            double p = (DateTime.UtcNow - _themeAnimStart).TotalMilliseconds / ThemeAnimMs;
            if (p >= 1.0)
            {
                _themeAnim.Stop();
                _themeAnimPos = _themeTarget;
            }
            else
            {
                p = Math.Max(0.0, p);
                double eased = p * p * (3.0 - 2.0 * p);
                _themeAnimPos = _themeAnimFrom + (_themeTarget - _themeAnimFrom) * (float)eased;
            }
            InvalidateThemeSwitch();
        }

        private void InvalidateThemeSwitch()
        {
            if (!IsHandleCreated || Width <= 0) return;
            float x = _swLightR.Width > 0 ? _swLightR.X - Ui.Pf(4) : 0f;
            float w = _swLightR.Width > 0 ? (_swDarkR.Right - _swLightR.X) + Ui.Pf(8) : Ui.Pf(76);
            float h = _swLightR.Height > 0 ? _swLightR.Height + Ui.Pf(8) : Height;
            float y = _swLightR.Height > 0 ? _swLightR.Y - Ui.Pf(4) : 0f;
            Invalidate(Rectangle.Round(new RectangleF(x, y, w, h)));
        }

        private new void Layout()
        {
            var t = Theme.Current;
            if (t != null && t.Strofy)
            {
                // Theme switch capsule (sun / moon): two 30x26 items inside a 2px-padded pill.
                float swX = Ui.Pf(12);
                float swW = Ui.Pf(30) * 2 + Ui.Pf(4), swH = Ui.Pf(26) + Ui.Pf(4);
                float swY = (Height - swH) / 2f;
                _swLightR = new RectangleF(swX + Ui.Pf(2), swY + Ui.Pf(2), Ui.Pf(30), Ui.Pf(26));
                _swDarkR = new RectangleF(_swLightR.Right, swY + Ui.Pf(2), Ui.Pf(30), Ui.Pf(26));
                // Home right after the theme capsule, then the settings gear, then the pin.
                _homeR = new RectangleF(swX + swW + Ui.Pf(8), swY + Ui.Pf(2), Ui.Pf(30), Ui.Pf(26));
                _gearR = new RectangleF(_homeR.Right + Ui.Pf(4), swY + Ui.Pf(2), Ui.Pf(30), Ui.Pf(26));
                _pinR = new RectangleF(_gearR.Right + Ui.Pf(4), swY + Ui.Pf(2), Ui.Pf(30), Ui.Pf(26));
                _titleR = new RectangleF(Ui.Pf(156), 0, Math.Max(0, Width - Ui.Pf(312)), Height);

                // Traffic lights, right to left: red (close), green (maximize/restore), yellow (minimize).
                // Green sits next to red, yellow is the leftmost button.
                float hit = Ui.Pf(34), cy = Height / 2f;
                float right = Width - Ui.Pf(12);
                _closeR = new RectangleF(right - hit, cy - hit / 2f, hit, hit);
                _maxR = new RectangleF(_closeR.X - hit - Ui.Pf(2), cy - hit / 2f, hit, hit);
                _minR = new RectangleF(_maxR.X - hit - Ui.Pf(2), cy - hit / 2f, hit, hit);
                return;
            }
            _swLightR = _swDarkR = RectangleF.Empty;
            float bw = Ui.Pf(44), bh = Ui.Pf(30);
            float rr = Width - Ui.Pf(6);
            float cyc = Height / 2f;
            _closeR = new RectangleF(rr - bw, cyc - bh / 2, bw, bh);
            _maxR = new RectangleF(_closeR.X - bw - Ui.Pf(2), cyc - bh / 2, bw, bh);
            _minR = new RectangleF(_maxR.X - bw - Ui.Pf(2), cyc - bh / 2, bw, bh);
            float brandW = Ui.Pf(24 + 34 + 10);
            float homeX = Ui.Pf(12) + brandW;
            _homeR = new RectangleF(homeX, (Height - Ui.Pf(26)) / 2f, Ui.Pf(30), Ui.Pf(26));
            _gearR = new RectangleF(_homeR.Right + Ui.Pf(4), (Height - Ui.Pf(26)) / 2f, Ui.Pf(30), Ui.Pf(26));
            _pinR = new RectangleF(_gearR.Right + Ui.Pf(4), (Height - Ui.Pf(26)) / 2f, Ui.Pf(30), Ui.Pf(26));
            float titleX = _pinR.Right + Ui.Pf(8);
            _titleR = new RectangleF(titleX, 0, Math.Max(0, _minR.X - Ui.Pf(16) - titleX), Height);
        }

        private int Hit(Point p)
        {
            var t = Theme.Current;
            if (_homeR.Contains(p)) return 6;
            if (_gearR.Contains(p)) return 8;
            if (_pinR.Contains(p)) return 7;
            if (t != null && t.Strofy)
            {
                if (_swLightR.Contains(p)) return 4;
                if (_swDarkR.Contains(p)) return 5;
            }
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
                var t = Theme.Current;
                bool strofy = t != null && t.Strofy;
                bool dark = t != null && t.Dark;
                if (h == 1) TipWindow.ShowAt("Свернуть", RectangleToScreen(Rectangle.Round(_minR)), false);
                else if (h == 2) TipWindow.ShowAt(_main.WindowState == FormWindowState.Maximized ? "Восстановить" : "Развернуть", RectangleToScreen(Rectangle.Round(_maxR)), false);
                else if (h == 3) TipWindow.ShowAt("Закрыть", RectangleToScreen(Rectangle.Round(_closeR)), false);
                else if (h == 4 || h == 5) TipWindow.ShowAt(dark ? "Переключить на светлую" : "Переключить на тёмную", RectangleToScreen(Rectangle.Round(h == 4 ? _swLightR : _swDarkR)), false);
                else if (h == 6) TipWindow.ShowAt(_main.IsHomeActive ? "Вы на главной" : "На главную", RectangleToScreen(Rectangle.Round(_homeR)), false);
                else if (h == 8) TipWindow.ShowAt(_main.SettingsVisible ? "Вы в настройках" : "Настройки (Ctrl+,)", RectangleToScreen(Rectangle.Round(_gearR)), false);
                else if (h == 7) TipWindow.ShowAt(_main.AlwaysOnTop ? "Открепить окно" : "Закрепить поверх всех окон", RectangleToScreen(Rectangle.Round(_pinR)), false);
                Cursor = ((h == 6 && !_main.IsHomeActive) || (h == 8 && !_main.SettingsVisible) || h == 7 || (strofy && h >= 4 && h <= 5)) ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = -1; TipWindow.HideTip(); Cursor = Cursors.Default; Invalidate(); base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int h = Hit(e.Location);
                if (h == 4 || h == 5)
                {
                    // Any click on the sun/moon capsule toggles: clicking the already active
                    // side switches to the other theme instead of doing nothing.
                    _main.SwitchTheme(!(Theme.Current != null && Theme.Current.Dark));
                    return;
                }
                if (h == 6)
                {
                    TipWindow.HideTip();
                    if (_main.IsHomeActive)
                    {
                        if (_main.PlaylistVisible) _main.TogglePlaylist(false);
                    }
                    else if (_main.IsHomeStage)
                    {
                        // Home is underneath the settings overlay: closing settings activates home.
                        if (_main.SettingsVisible) _main.ToggleSettings(false);
                        if (_main.PlaylistVisible) _main.TogglePlaylist(false);
                    }
                    else _main.GoHome();
                    return;
                }
                if (h == 8) { TipWindow.HideTip(); _main.ToggleSettings(); return; }
                if (h == 7) { TipWindow.HideTip(); _main.ToggleAlwaysOnTop(); return; }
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
            if (t.Strofy)
            {
                PaintStrofy(g, t);
                return;
            }
            using (var b = new SolidBrush(t.TitleBar)) g.FillRectangle(b, ClientRectangle);
            using (var pen = new Pen(t.Border, 1f)) g.DrawLine(pen, 0, Height - 0.5f, Width, Height - 0.5f);

            // Brand mark
            float cy = Height / 2f;
            float markSize = Ui.Pf(22);
            var mark = new RectangleF(Ui.Pf(14), cy - markSize / 2, markSize, markSize);
            Ui.FillRound(g, t.Accent, mark, Ui.Pf(6));
            Ico.Draw(g, Ico.Play, t.OnAccent, mark.X + mark.Width / 2f + Ui.Pf(0.5f), mark.Y + mark.Height / 2f, Ui.Pf(15));
            var fb = Ui.Font(12.5f, FontStyle.Bold);
            Ui.DrawText(g, "Ultra", fb, t.TitleBarText, new RectangleF(mark.Right + Ui.Pf(8), 0, Ui.Pf(60), Height), Ui.SfLeft);

            // Home / settings / pin buttons
            DrawHomeButton(g, _homeR, t, false);
            DrawSettingsButton(g, _gearR, t, false);
            DrawPinButton(g, _pinR, t, false);

            // Current title
            string title = _main.WindowTitleText;
            if (!string.IsNullOrEmpty(title))
            {
                var f = Ui.Font(12.5f);
                Ui.DrawText(g, title, f, t.TitleBarText2, _titleR, Ui.SfLeft);
            }

            // Caption buttons
            bool max = _main.WindowState == FormWindowState.Maximized;
            DrawCaptionButton(g, _minR, 1, t, "min", false);
            DrawCaptionButton(g, _maxR, 2, t, max ? "restore" : "max", false);
            DrawCaptionButton(g, _closeR, 3, t, "close", false);
        }

        /// <summary>Minimal monochrome title bar:「Строфы」— theme capsule left, caption centered, traffic lights right.</summary>
        private void PaintStrofy(Graphics g, Theme t)
        {
            using (var b = new SolidBrush(t.TitleBar)) g.FillRectangle(b, ClientRectangle);

            // Sun / moon capsule
            float cx0 = _swLightR.X - Ui.Pf(2), cy0 = _swLightR.Y - Ui.Pf(2);
            float cw = _swDarkR.Right - _swLightR.X + Ui.Pf(4), ch = _swLightR.Height + Ui.Pf(4);
            var outer = new RectangleF(cx0, cy0, cw, ch);
            Ui.StrokeRound(g, t.Border, outer, ch / 2f, 1f);
            // Animated two-state switch: a single accent thumb slides between sun and moon.
            float pos = Math.Max(0f, Math.Min(1f, _themeAnimPos));
            float thumbX = _swLightR.X + (_swDarkR.X - _swLightR.X) * pos;
            var thumb = new RectangleF(thumbX, _swLightR.Y, _swLightR.Width, _swLightR.Height);
            Ui.FillRound(g, t.Accent, thumb, thumb.Height / 2f);
            float lightCov = Math.Max(0f, 1f - pos * 2f);
            float darkCov = Math.Max(0f, 1f - (1f - pos) * 2f);
            Color lightBase = _hot == 4 ? t.Text2 : t.Text3;
            Color darkBase = _hot == 5 ? t.Text2 : t.Text3;
            Ico.Draw(g, Ico.LightMode, MixColor(lightBase, t.OnAccent, lightCov), _swLightR.X + _swLightR.Width / 2f, _swLightR.Y + _swLightR.Height / 2f, Ui.Pf(14));
            Ico.Draw(g, Ico.DarkMode, MixColor(darkBase, t.OnAccent, darkCov), _swDarkR.X + _swDarkR.Width / 2f, _swDarkR.Y + _swDarkR.Height / 2f, Ui.Pf(14));

            // Home right after the theme capsule, settings gear next to it, pin after the gear
            DrawHomeButton(g, _homeR, t, true);
            DrawSettingsButton(g, _gearR, t, true);
            DrawPinButton(g, _pinR, t, true);

            // Center caption (does not steal mouse)
            string title = _main.WindowTitleText;
            if (string.IsNullOrEmpty(title)) title = "Ultra";
            Ui.DrawText(g, title, Ui.Font(12.5f), t.TitleBarText2, _titleR, Ui.SfCenter);

            // Traffic lights
            bool max = _main.WindowState == FormWindowState.Maximized;
            DrawTraffic(g, _maxR, 2, Color.FromArgb(0x28, 0xC8, 0x40), Color.FromArgb(0x1A, 0xAB, 0x29), Color.FromArgb(0xCC, 0x0B, 0x4A, 0x12), max ? Ico.Restore : Ico.OpenInFull);
            DrawTraffic(g, _minR, 1, Color.FromArgb(0xFE, 0xBC, 0x2E), Color.FromArgb(0xDE, 0xA1, 0x23), Color.FromArgb(0xCC, 0x5A, 0x3E, 0x00), Ico.Remove);
            DrawTraffic(g, _closeR, 3, Color.FromArgb(0xFF, 0x5F, 0x57), Color.FromArgb(0xE0, 0x44, 0x3E), Color.FromArgb(0xCC, 0x4A, 0x0F, 0x0C), Ico.Close);
        }

        private static Color MixColor(Color a, Color b, float k)
        {
            k = Math.Max(0f, Math.Min(1f, k));
            return Color.FromArgb(
                (int)(a.A + (b.A - a.A) * k),
                (int)(a.R + (b.R - a.R) * k),
                (int)(a.G + (b.G - a.G) * k),
                (int)(a.B + (b.B - a.B) * k));
        }

        /// <summary>«Домой» — always visible; highlighted (inactive) while the home screen is active.</summary>
        private void DrawHomeButton(Graphics g, RectangleF r, Theme t, bool strofy)
        {
            bool active = _main != null && _main.IsHomeActive;
            bool hot = _hot == 6 && !active;
            float rad = strofy ? Ui.Pf(8) : r.Height / 2f;
            if (active) Ui.FillRound(g, t.Accent, r, rad);
            else if (hot) Ui.FillRound(g, strofy ? t.SurfaceHi : t.ControlBtnHover, r, rad);
            Color fg = active ? t.OnAccent : (hot ? (strofy ? t.Text : t.TitleBarText) : (strofy ? t.Text2 : t.TitleBarText2));
            Ico.Draw(g, Ico.Home, fg, r.X + r.Width / 2f, r.Y + r.Height / 2f, Ui.Pf(16));
        }

        /// <summary>Settings gear next to the home button (always visible, in the player and on home).</summary>
        private void DrawSettingsButton(Graphics g, RectangleF r, Theme t, bool strofy)
        {
            bool active = _main != null && _main.SettingsVisible;
            bool hot = _hot == 8 && !active;
            float rad = strofy ? Ui.Pf(8) : r.Height / 2f;
            if (active) Ui.FillRound(g, t.Accent, r, rad);
            else if (hot) Ui.FillRound(g, strofy ? t.SurfaceHi : t.ControlBtnHover, r, rad);
            Color fg = active ? t.OnAccent : (hot ? (strofy ? t.Text : t.TitleBarText) : (strofy ? t.Text2 : t.TitleBarText2));
            Ico.Draw(g, Ico.Settings, fg, r.X + r.Width / 2f, r.Y + r.Height / 2f, Ui.Pf(16));
        }

        /// <summary>Закрепление окна поверх всех окон — кнопка с меняющейся иконкой: наклонённая булавка,
        /// когда не закреплено, и залитая акцентом прямая булавка, когда закреплено.</summary>
        private void DrawPinButton(Graphics g, RectangleF r, Theme t, bool strofy)
        {
            bool pinned = _main != null && _main.AlwaysOnTop;
            bool hot = _hot == 7;
            float rad = strofy ? Ui.Pf(8) : r.Height / 2f;
            if (pinned) Ui.FillRound(g, hot ? t.AccentHover : t.Accent, r, rad);
            else if (hot) Ui.FillRound(g, strofy ? t.SurfaceHi : t.ControlBtnHover, r, rad);
            Color fg = pinned ? t.OnAccent : (hot ? (strofy ? t.Text : t.TitleBarText) : (strofy ? t.Text2 : t.TitleBarText2));
            var st = g.Save();
            g.TranslateTransform(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            if (!pinned) g.RotateTransform(45f);
            Ico.Draw(g, Ico.PushPin, fg, 0f, 0f, Ui.Pf(16));
            g.Restore(st);
        }

        private void DrawTraffic(Graphics g, RectangleF hit, int id, Color tone, Color edgeTone, Color glyphTone, string glyph)
        {
            bool hot = _hot == id;
            float cx = hit.X + hit.Width / 2f, cy = hit.Y + hit.Height / 2f;
            float radius = Ui.Pf(9);
            if (hot)
            {
                // soft glow on hover
                using (var b = new SolidBrush(Ui.WithAlpha(tone, 70))) g.FillEllipse(b, cx - radius - Ui.Pf(3), cy - radius - Ui.Pf(3), (radius + Ui.Pf(3)) * 2, (radius + Ui.Pf(3)) * 2);
            }
            g.FillEllipse(Ui.Brush(tone), cx - radius, cy - radius, radius * 2, radius * 2);
            using (var pen = new Pen(edgeTone, Math.Max(0.8f, Ui.Pf(0.8f))))
                g.DrawEllipse(pen, cx - radius, cy - radius, radius * 2, radius * 2);
            if (hot) Ico.Draw(g, glyph, glyphTone, cx, cy + Ui.Pf(0.5f), Ui.Pf(11));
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
