using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Round icon button drawn on the host surface. Variants: flat (subtle), solid (accent), bare (transparent).</summary>
    internal sealed class IconButton : Control
    {
        public string Glyph;
        public string Tooltip;
        public float GlyphSize = 22f;
        public bool Active;           // toggled state (accent tinted)
        public bool Primary;          // accent filled circle
        public bool Large;            // bigger circular hit area
        public bool Danger;           // hover red
        public bool EnabledVisual = true;
        public bool ShowThemeAccent;   // use theme accent for active state & primary fill (audio bar) instead of white-on-video
        public Color? TintOverride;    // explicit glyph tint override
        public Color? ForeColorOverride;
        public new string Text;       // optional label beside glyph
        public bool ShowBg = true;
        private bool _hover, _down;
        private float _anim;          // 0..1 hover/press fill

        public IconButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            Margin = new Padding(Ui.Gap / 2);
        }

        public void SetGlyph(string glyph, string tooltip = null)
        {
            Glyph = glyph;
            if (tooltip != null) Tooltip = tooltip;
            Invalidate();
        }

        public void SetActive(bool v) { if (Active != v) { Active = v; Invalidate(); } }
        public void SetPrimary(bool v) { if (Primary != v) { Primary = v; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Focus(); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Space || keyData == Keys.Enter) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            int w = Width, h = Height;
            bool enabled = Enabled && EnabledVisual;
            Color baseFg = ForeColorOverride ?? (ShowThemeAccent ? t.Text : Color.FromArgb(0xE6, 0xEA, 0xF0));
            Color fg = TintOverride ?? (Primary ? t.OnAccent : (Active && !ShowThemeAccent ? Color.FromArgb(0xFF, 0xFF, 0xFF) : (Active ? t.Accent : baseFg)));
            if (!enabled) fg = Ui.WithAlpha(ShowThemeAccent ? t.Text3 : Color.FromArgb(0xE6, 0xEA, 0xF0), ShowThemeAccent ? 255 : 90);
            var rect = new RectangleF(0, 0, w, h);

            float pill = h / 2f;
            if (Primary && ShowBg)
            {
                var c = enabled ? t.Accent : (ShowThemeAccent ? t.SurfaceHi2 : Color.FromArgb(0x3A, 0x3E, 0x47));
                if (_hover && enabled) c = t.AccentHover;
                if (_down && enabled) c = Ui.Blend(c, Color.Black, 0.12f);
                Ui.FillRound(g, c, new RectangleF(0, 0, w, h), pill);
                fg = enabled ? t.OnAccent : (ShowThemeAccent ? t.Text3 : Color.FromArgb(0x9A, 0x9F, 0xA8));
            }
            else if (ShowBg)
            {
                Color hoverBg = ShowThemeAccent ? Ui.WithAlpha(t.Text, t.Dark ? 24 : 18) : Color.FromArgb(34, 255, 255, 255);
                Color activeBg = ShowThemeAccent ? Ui.WithAlpha(t.Accent, t.Dark ? 66 : 36) : Ui.WithAlpha(t.Accent, 110);
                if (Active) Ui.FillRound(g, activeBg, new RectangleF(0, 0, w, h), pill);
                if (_hover && enabled && !Active) Ui.FillRound(g, hoverBg, new RectangleF(0, 0, w, h), pill);
                else if (_hover && enabled && Active) Ui.FillRound(g, ShowThemeAccent ? Ui.WithAlpha(t.Accent, t.Dark ? 90 : 54) : Color.FromArgb(56, 255, 255, 255), new RectangleF(0, 0, w, h), pill);
                if (_down && enabled && !Active) Ui.FillRound(g, ShowThemeAccent ? Ui.WithAlpha(t.Text, 34) : Color.FromArgb(50, 255, 255, 255), new RectangleF(0, 0, w, h), pill);
            }
            else if (_hover && enabled)
            {
                Ui.FillRound(g, ShowThemeAccent ? Ui.WithAlpha(t.Text, 18) : Color.FromArgb(30, 255, 255, 255), new RectangleF(0, 0, w, h), pill);
            }

            // Focus ring (keyboard navigation)
            if (Focused && ShowFocusCues)
            {
                Color ring = ShowThemeAccent ? t.Accent : Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF);
                Ui.StrokeRound(g, ring, new RectangleF(1, 1, w - 2, h - 2), pill, (float)Math.Max(1.5f, Ui.Pf(1.6f)));
            }

            if (!string.IsNullOrEmpty(Text))
            {
                using (var f = Ui.Font(13f, FontStyle.Regular))
                {
                    var textRect = new RectangleF(Ui.Pf(8), 0, w - Ui.Pf(12), h);
                    var sf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    if (!string.IsNullOrEmpty(Glyph))
                    {
                        Ico.Draw(g, Glyph, fg, Ui.Pf(10) + Ui.Pf(GlyphSize) / 2f, h / 2f, GlyphSize);
                        textRect.X += Ui.Pf(GlyphSize) + Ui.Pf(10);
                        textRect.Width -= Ui.Pf(GlyphSize) + Ui.Pf(10);
                    }
                    using (var b = new SolidBrush(fg)) g.DrawString(Text, f, b, textRect, sf);
                }
            }
            else
            {
                Ico.Draw(g, Glyph ?? "", fg, w / 2f, h / 2f + 0.5f, GlyphSize);
            }
        }
    }

    /// <summary>Horizontal slider (seek bar / volume / speed). Supports drag, hover, wheel and keyboard.</summary>
    internal sealed class Slider : Control
    {
        public double Value;            // 0..Max
        public double Max = 100;
        public double Secondary;        // buffered/cached position (0..Max)
        public string TooltipText;
        public double HoverFraction = -1;
        public bool ShowThumb = true;
        public float TrackHeight = 4f;
        public float ThumbRadius = 6f;
        public bool Big;                // seek bar: bigger hit area
        public Color? AccentOverride;
        public bool DarkSurface;        // drawn over dark video overlay → always light colors
        public event Action<double> ValueChangedWhileDragging;
        public event Action<double> ValueCommitted;
        public event Action<double> HoverChanged;
        private bool _dragging;
        private bool _hover;
        private bool _kbActive;

        public Slider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            Height = Ui.P(28);
            Cursor = Cursors.Hand;
        }

        public double Fraction => Max > 0 ? Math.Max(0, Math.Min(1, Value / Max)) : 0;
        public bool Dragging => _dragging;

        public void SetValue(double v, bool fromUserDrag = false)
        {
            v = Math.Max(0, Math.Min(Max, v));
            if (_dragging && !fromUserDrag) return;
            if (Math.Abs(v - Value) > 0.0001) { Value = v; Invalidate(); }
        }

        private double PosToValue(int x)
        {
            float pad = ThumbRadius + 2;
            float w = Math.Max(1, Width - pad * 2);
            double f = Math.Max(0, Math.Min(1, (x - pad) / w));
            return f * Max;
        }

        private float ValueToX(double v)
        {
            float pad = ThumbRadius + 2;
            float w = Math.Max(1, Width - pad * 2);
            float f = Max > 0 ? (float)(Math.Max(0, Math.Min(Max, v)) / Max) : 0;
            return pad + f * w;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true; _kbActive = false;
                Focus();
                double v = PosToValue(e.X);
                Value = v;
                ValueChangedWhileDragging?.Invoke(v);
                Invalidate();
                Capture = true;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            _hover = true;
            float pad = ThumbRadius + 2;
            float w = Math.Max(1, Width - pad * 2);
            HoverFraction = Math.Max(0, Math.Min(1, (e.X - pad) / w));
            if (_dragging)
            {
                double v = PosToValue(e.X);
                Value = v;
                ValueChangedWhileDragging?.Invoke(v);
                Invalidate();
            }
            HoverChanged?.Invoke(HoverFraction);
            Invalidate();
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            if (!_dragging) { HoverFraction = -1; HoverChanged?.Invoke(-1); }
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging && e.Button == MouseButtons.Left)
            {
                _dragging = false;
                Capture = false;
                ValueCommitted?.Invoke(Value);
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            double step = Max > 0 ? Max / 100 : 1;
            double v = Math.Max(0, Math.Min(Max, Value + Math.Sign(e.Delta) * step * 2));
            Value = v;
            ValueCommitted?.Invoke(v);
            Invalidate();
            base.OnMouseWheel(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _kbActive = false; Invalidate(); base.OnLostFocus(e); }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            double step = Max > 0 ? Max * (e.Shift ? 0.1 : 0.02) : 1;
            if (Max >= 50 && Max <= 130 && !Big) step = 5; // volume
            double v = Value;
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Down: v -= step; break;
                case Keys.Right: case Keys.Up: v += step; break;
                case Keys.Home: v = 0; break;
                case Keys.End: v = Max; break;
                default: base.OnKeyDown(e); return;
            }
            if (!Big) step = 5;
            v = Math.Max(0, Math.Min(Max, v));
            Value = v;
            _kbActive = true;
            ValueChangedWhileDragging?.Invoke(v);
            ValueCommitted?.Invoke(v);
            Invalidate();
            e.Handled = true;
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            float cy = Height / 2f;
            float pad = ThumbRadius + 2;
            float w = Math.Max(1, Width - pad * 2);
            float x0 = pad, x1 = pad + w;
            float th = TrackHeight * (Big ? 1f : 1f);
            if (Big && (_hover || _dragging)) th += 1.5f;

            Color track = DarkSurface ? Color.FromArgb(70, 255, 255, 255) : t.Track;
            Color accent = AccentOverride ?? (DarkSurface ? Color.White : t.Accent);
            if (DarkSurface && _hover && !_dragging) track = Color.FromArgb(95, 255, 255, 255);

            // Base track
            Ui.FillRound(g, track, new RectangleF(x0, cy - th / 2, w, th), th / 2);

            // Buffer (secondary)
            if (Secondary > 0 && Max > 0)
            {
                float sx = ValueToX(Secondary);
                if (sx > x1) sx = x1;
                Ui.FillRound(g, Ui.WithAlpha(accent, 70), new RectangleF(x0, cy - th / 2, Math.Max(0, sx - x0), th), th / 2);
            }

            // Hover preview fill
            if (_hover && HoverFraction >= 0 && !_dragging)
            {
                float hx = x0 + (float)HoverFraction * w;
                if (hx > ValueToX(Value))
                    Ui.FillRound(g, Ui.WithAlpha(accent, DarkSurface ? 60 : 55), new RectangleF(x0, cy - th / 2, hx - x0, th), th / 2);
            }

            // Active
            float vx = ValueToX(Value);
            if (vx > x0) Ui.FillRound(g, accent, new RectangleF(x0, cy - th / 2, vx - x0, th), th / 2);

            // Thumb
            if (ShowThumb && (Big ? (true) : true))
            {
                float r = ThumbRadius;
                if (Big && !_hover && !_dragging && !_kbActive) r = ThumbRadius * 0.85f;
                if (_hover || _dragging || _kbActive) r = ThumbRadius + 1.5f;
                Color thumbFill = DarkSurface ? Color.White : (Primary ? accent : accent);
                using (var sb = new SolidBrush(DarkSurface ? Color.FromArgb(0, 0, 0, 0) : thumbFill)) { }
                using (var b = new SolidBrush(thumbFill)) g.FillEllipse(b, vx - r, cy - r, r * 2, r * 2);
                if (DarkSurface && _hover) { using (var b = new SolidBrush(Color.FromArgb(60, 255, 255, 255))) g.FillEllipse(b, vx - r - 4, cy - r - 4, r * 2 + 8, r * 2 + 8); }
            }

            if (Focused && ShowFocusCues)
            {
                Ui.StrokeRound(g, t.Accent, new RectangleF(0.5f, 1, Width - 1, Height - 2), Ui.Pf(4), 1.5f);
            }
        }

        public bool Primary;
    }

    /// <summary>Small check-box toggle drawn to match the design system.</summary>
    internal sealed class CheckBoxEx : Control
    {
        public bool Checked;
        public new string Text = "";
        public event Action<bool> CheckedChanged;
        private bool _hover;

        public CheckBoxEx()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            Cursor = Cursors.Hand;
            Height = Ui.P(32);
        }

        public void SetChecked(bool v, bool raise = false)
        {
            if (Checked == v) return;
            Checked = v;
            Invalidate();
            if (raise) CheckedChanged?.Invoke(v);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { if (k == Keys.Space) return true; return base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space) { Toggle(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnClick(EventArgs e) { Toggle(); base.OnClick(e); }
        private void Toggle() { Checked = !Checked; Invalidate(); CheckedChanged?.Invoke(Checked); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            float box = Ui.Pf(20);
            float y = (Height - box) / 2f;
            var r = new RectangleF(Ui.Pf(2), y, box, box);
            if (Checked)
            {
                Ui.FillRound(g, t.Accent, r, Ui.Pf(6));
                Ico.Draw(g, Ico.Check, t.OnAccent, r.X + box / 2, r.Y + box / 2 + 0.5f, Ui.Pf(16));
            }
            else
            {
                Ui.FillRound(g, _hover ? t.SurfaceHi : t.Surface, r, Ui.Pf(6));
                Ui.StrokeRound(g, _hover ? t.BorderStrong : t.Border, r, Ui.Pf(6), 1.5f);
            }
            if (Focused && ShowFocusCues) Ui.StrokeRound(g, t.Accent, new RectangleF(0, 0, Width - 1, Height - 1), Ui.Pf(8), 1.5f);
            if (!string.IsNullOrEmpty(Text))
            {
                using (var f = Ui.Font(13.5f))
                    Ui.DrawText(g, Text, f, Enabled ? t.Text : t.Text3, new RectangleF(r.Right + Ui.Pf(10), 0, Width - r.Right - Ui.Pf(10), Height), Ui.SfLeft);
            }
        }
    }

    /// <summary>Segmented option selector (e.g. theme / hwdec / sub-size).</summary>
    internal sealed class SegmentedControl : Control
    {
        public string[] Items = new string[0];
        public int SelectedIndex;
        public event Action<int> SelectionChanged;
        public bool FullWidth;
        private int _hover = -1;
        public float ItemMinWidth = 0;

        public SegmentedControl()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = Ui.P(32);
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public void SetItems(string[] items, int selected, bool raise = false)
        {
            Items = items ?? new string[0];
            if (selected != SelectedIndex) { SelectedIndex = selected; if (raise) SelectionChanged?.Invoke(selected); }
            Invalidate();
        }

        private int Hit(int x)
        {
            if (Items.Length == 0) return -1;
            float w = (float)Width / Items.Length;
            int i = (int)(x / w);
            return Math.Max(0, Math.Min(Items.Length - 1, i));
        }

        protected override void OnMouseMove(MouseEventArgs e) { int h = Hit(e.X); if (h != _hover) { _hover = h; Invalidate(); } base.OnMouseMove(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { if (k == Keys.Left || k == Keys.Right) return true; return base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Items.Length == 0) return;
            if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right)
            {
                SelectedIndex = (SelectedIndex + (e.KeyCode == Keys.Right ? 1 : Items.Length - 1)) % Items.Length;
                SelectionChanged?.Invoke(SelectedIndex);
                Invalidate(); e.Handled = true;
            }
            base.OnKeyDown(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button == MouseButtons.Left)
            {
                int i = Hit(e.X);
                if (i >= 0 && i != SelectedIndex) { SelectedIndex = i; SelectionChanged?.Invoke(i); Invalidate(); }
            }
            base.OnMouseDown(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            float outer = Height / 2f;
            Ui.FillRound(g, t.Dark ? Color.FromArgb(28, 30, 36) : Color.FromArgb(0xEE, 0xEF, 0xF2), new RectangleF(0, 0, Width, Height), outer);
            Ui.StrokeRound(g, t.Dark ? Color.FromArgb(46, 50, 58) : t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), outer, 1f);
            if (Items.Length == 0) return;
            float iw = (float)Width / Items.Length;
            float inner = (Height - Ui.Pf(6)) / 2f;
            using (var f = Ui.Font(12.5f, FontStyle.Regular))
            using (var fb = Ui.Font(12.5f, FontStyle.Bold))
            {
                for (int i = 0; i < Items.Length; i++)
                {
                    var r = new RectangleF(i * iw + Ui.Pf(3), Ui.Pf(3), iw - Ui.Pf(6), Height - Ui.Pf(6));
                    bool sel = i == SelectedIndex;
                    if (sel) Ui.FillRound(g, t.Accent, r, inner);
                    else if (i == _hover && Enabled) Ui.FillRound(g, Ui.WithAlpha(t.Text, 16), r, inner);
                    var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    using (var b = new SolidBrush(sel ? t.OnAccent : t.Text))
                        g.DrawString(Items[i], sel ? fb : f, b, r, sf);
                }
            }
            if (Focused && ShowFocusCues) Ui.StrokeRound(g, t.Accent, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), outer, 1.5f);
        }
    }

    /// <summary>Generic rounded panel container with optional header.</summary>
    internal sealed class SurfacePanel : Panel
    {
        public bool DrawSurface = true;
        public bool DrawBorder = true;
        public int Radius = 10;
        public Color? SurfaceColor;
        public SurfacePanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
            if (!DrawSurface) return;
            var t = Theme.Current;
            Ui.HighQuality(e.Graphics);
            var r = new RectangleF(0, 0, Width, Height);
            Ui.FillRound(e.Graphics, SurfaceColor ?? t.Surface, r, Radius);
            if (DrawBorder) Ui.StrokeRound(e.Graphics, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Radius, 1f);
        }
    }

    /// <summary>Flicker-free scrollable vertical list panel.</summary>
    internal sealed class ScrollPanel : ScrollableControl
    {
        public ScrollPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            AutoScroll = true;
            BackColor = Color.Transparent;
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            int delta = -Math.Sign(e.Delta) * Ui.P(60);
            int y = Math.Max(0, Math.Min(Math.Max(0, (int)AutoScrollMinSize.Height - ClientSize.Height), -AutoScrollPosition.Y + delta));
            AutoScrollPosition = new Point(0, y);
            base.OnMouseWheel(e);
        }
    }

    /// <summary>A modern tooltip / small floating label drawn by the app (no native balloon).</summary>
    internal sealed class TipWindow : Form
    {
        private static TipWindow _instance;
        public string TipText = "";
        private Timer _hideTimer;
        private bool _smallPill;
        private TipWindow()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
            _hideTimer = new Timer { Interval = 6000 };
            _hideTimer.Tick += (s, e) => { _hideTimer.Stop(); Hide(); };
        }
        /// <summary>Shows tooltip above (or below) the screen-space anchor rectangle. Click-through and non-activating.</summary>
        public static void ShowAt(string text, Rectangle screenAnchor, bool belowIfNoSpace = true)
        {
            if (string.IsNullOrEmpty(text)) { HideTip(); return; }
            if (_instance == null || _instance.IsDisposed) _instance = new TipWindow();
            var tip = _instance;
            if (tip.TipText == text && tip.Visible && tip._smallPill) { tip.Invalidate(); return; }
            tip.TipText = text;
            tip._smallPill = true;
            using (var f = Ui.Font(12f))
            using (var bmp = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
                var sz = g.MeasureString(text, f, 1000, Ui.SfLeft);
                int w = (int)Math.Ceiling(sz.Width) + Ui.P(18), h = Ui.P(26);
                var scr = Screen.FromRectangle(screenAnchor).WorkingArea;
                int x = screenAnchor.Left + screenAnchor.Width / 2 - w / 2;
                int y = screenAnchor.Top - h - Ui.P(8);
                if (y < scr.Top && belowIfNoSpace) y = screenAnchor.Bottom + Ui.P(8);
                x = Math.Max(scr.Left + 4, Math.Min(scr.Right - w - 4, x));
                y = Math.Max(scr.Top + 4, Math.Min(scr.Bottom - h - 4, y));
                tip.Bounds = new Rectangle(x, y, w, h);
            }
            using (var p = Ui.Round(new RectangleF(0, 0, tip.Width, tip.Height), tip.Height / 2f)) tip.Region = new Region(p);
            tip.Invalidate();
            if (!tip.Visible) tip.Show();
            tip.BringToFront();
            tip._hideTimer.Stop(); tip._hideTimer.Start();
        }
        public static void HideTip() { try { if (_instance != null && !_instance.IsDisposed) { _instance._hideTimer?.Stop(); _instance.Hide(); _instance._smallPill = false; } } catch { } }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000 | 0x20; cp.ClassStyle |= 0x20000; return cp; } // toolwindow | noactivate | transparent | dropshadow
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            Ui.FillRound(g, Color.FromArgb(0xF2, 0x24, 0x27, 0x2F), new RectangleF(0, 0, Width, Height), Height / 2f);
            Ui.StrokeRound(g, Color.FromArgb(0x40, 0x44, 0x4D), new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Height / 2f, 1f);
            using (var f = Ui.Font(12f))
            using (var b = new SolidBrush(Color.FromArgb(0xF0, 0xF1, 0xF4)))
                g.DrawString(TipText, f, b, new RectangleF(Ui.Pf(9), 0, Width - Ui.Pf(18), Height), Ui.SfCenter);
        }
    }
}
