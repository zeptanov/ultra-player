using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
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
        public string Caption;        // text drawn instead of the glyph (e.g. "×1.5" on the speed button)
        public float CaptionSize = 11.5f;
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

        /// <summary>Shows a short text (e.g. "×1.5") in place of the glyph.</summary>
        public void SetCaption(string caption, string tooltip = null)
        {
            bool changed = Caption != caption;
            Caption = caption;
            if (tooltip != null && Tooltip != tooltip) { Tooltip = tooltip; changed = true; }
            if (changed) Invalidate();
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
            bool strofy = t.Strofy;
            Color baseFg = ForeColorOverride ?? (ShowThemeAccent ? (strofy ? t.Text2 : t.Text) : Color.FromArgb(0xE6, 0xEA, 0xF0));
            Color fg = TintOverride ?? (Primary ? t.OnAccent : (Active && !ShowThemeAccent ? Color.FromArgb(0xFF, 0xFF, 0xFF) : (Active ? (strofy && ShowThemeAccent ? t.Text : t.Accent) : baseFg)));
            if (!enabled) fg = Ui.WithAlpha(ShowThemeAccent ? t.Text3 : Color.FromArgb(0xE6, 0xEA, 0xF0), ShowThemeAccent ? 255 : 90);
            var rect = new RectangleF(0, 0, w, h);

            // Ultra: full pill/round buttons. Строфы: minimal rounded-8 squares, monochrome ink active state.
            float pill = (strofy && !(Primary && ShowBg && ShowThemeAccent)) ? Ui.Pf(8) : h / 2f;
            if (Primary && ShowBg)
            {
                var c = enabled ? t.Accent : (ShowThemeAccent ? t.SurfaceHi2 : Color.FromArgb(0x3A, 0x3E, 0x47));
                if (_hover && enabled) c = t.AccentHover;
                if (_down && enabled) c = Ui.Blend(c, Color.Black, 0.12f);
                Ui.FillRound(g, c, new RectangleF(0, 0, w, h), pill);
                fg = enabled ? t.OnAccent : (ShowThemeAccent ? t.Text3 : Color.FromArgb(0x9A, 0x9F, 0xA8));
            }
            else if (strofy && ShowBg)
            {
                Color hoverBg = ShowThemeAccent ? t.SurfaceHi : Color.FromArgb(34, 255, 255, 255);
                Color activeBg = ShowThemeAccent ? t.SurfaceHi : Color.FromArgb(46, 255, 255, 255);
                if (Active) Ui.FillRound(g, activeBg, rect, pill);
                if (_hover && enabled) Ui.FillRound(g, hoverBg, rect, pill);
                else if (_down && enabled) Ui.FillRound(g, ShowThemeAccent ? t.SurfaceHi2 : Color.FromArgb(50, 255, 255, 255), rect, pill);
            }
            else if (ShowBg)
            {
                Color hoverBg = ShowThemeAccent ? Ui.WithAlpha(t.Text, t.Dark ? 24 : 18) : Color.FromArgb(34, 255, 255, 255);
                Color activeBg = ShowThemeAccent ? Ui.WithAlpha(t.Accent, t.Dark ? 66 : 36) : Ui.WithAlpha(t.Accent, 110);
                if (Active) Ui.FillRound(g, activeBg, rect, pill);
                if (_hover && enabled && !Active) Ui.FillRound(g, hoverBg, rect, pill);
                else if (_hover && enabled && Active) Ui.FillRound(g, ShowThemeAccent ? Ui.WithAlpha(t.Accent, t.Dark ? 90 : 54) : Color.FromArgb(56, 255, 255, 255), rect, pill);
                if (_down && enabled && !Active) Ui.FillRound(g, ShowThemeAccent ? Ui.WithAlpha(t.Text, 34) : Color.FromArgb(50, 255, 255, 255), rect, pill);
            }
            else if (_hover && enabled)
            {
                Ui.FillRound(g, ShowThemeAccent ? (strofy ? t.SurfaceHi : Ui.WithAlpha(t.Text, 18)) : Color.FromArgb(30, 255, 255, 255), rect, pill);
            }

            // Focus ring (keyboard navigation)
            if (Focused && ShowFocusCues)
            {
                Color ring = ShowThemeAccent ? (strofy ? t.Text : t.Accent) : Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF);
                Ui.StrokeRound(g, ring, new RectangleF(1, 1, w - 2, h - 2), pill, (float)Math.Max(1.5f, Ui.Pf(1.6f)));
            }

            if (!string.IsNullOrEmpty(Text))
            {
                var f = Ui.Font(13f, FontStyle.Regular);
                var textRect = new RectangleF(Ui.Pf(8), 0, w - Ui.Pf(12), h);
                if (!string.IsNullOrEmpty(Glyph))
                {
                    Ico.Draw(g, Glyph, fg, Ui.Pf(10) + Ui.Pf(GlyphSize) / 2f, h / 2f, GlyphSize);
                    textRect.X += Ui.Pf(GlyphSize) + Ui.Pf(10);
                    textRect.Width -= Ui.Pf(GlyphSize) + Ui.Pf(10);
                }
                g.DrawString(Text, f, Ui.Brush(fg), textRect, Ui.SfLeft);
            }
            else if (!string.IsNullOrEmpty(Caption))
            {
                var cf = Ui.Font(CaptionSize, FontStyle.Bold);
                Ui.DrawText(g, Caption, cf, fg, new RectangleF(0, 0, w, h), Ui.SfCenter);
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
        public float TopPad;            // reserved area at the top (e.g. for the hover time bubble)
        public bool ShowTimeBubble;     // render the hover preview pill inside this control (on top of the track)
        public Func<double, string> BubbleText; // fraction (0..1) → label; default is time in seconds
        public Color? OpaqueBack;       // when set, paints this colour itself instead of transparent parent cascade
        /// <summary>Non-linear position↔value mapping (logarithmic volume taper). When set, the
        /// track position is the mapped fraction of Max and wheel/arrow steps move in position space.</summary>
        public Func<double, double> PosToValueFunc;   // fraction 0..1 → Value
        public Func<double, double> ValueToPosFunc;   // Value → fraction 0..1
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

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (OpaqueBack.HasValue) { e.Graphics.Clear(OpaqueBack.Value); return; }
            base.OnPaintBackground(e);
        }

        public void SetValue(double v, bool fromUserDrag = false)
        {
            v = Math.Max(0, Math.Min(Max, v));
            if (_dragging && !fromUserDrag) return;
            if (Math.Abs(v - Value) > 0.0001) { Value = v; Invalidate(); }
        }

        private double FractionOf(double v) => ValueToPosFunc != null ? Math.Max(0, Math.Min(1, ValueToPosFunc(Math.Max(0, Math.Min(Max, v))))) : (Max > 0 ? Math.Max(0, Math.Min(Max, v)) / Max : 0);

        private double PosToValue(int x)
        {
            float pad = ThumbRadius + 2;
            float w = Math.Max(1, Width - pad * 2);
            double f = Math.Max(0, Math.Min(1, (x - pad) / w));
            if (PosToValueFunc != null) return Math.Max(0, Math.Min(Max, PosToValueFunc(f)));
            return f * Max;
        }

        private float ValueToX(double v)
        {
            float pad = ThumbRadius + 2;
            float w = Math.Max(1, Width - pad * 2);
            float f = (float)FractionOf(v);
            return pad + f * w;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true; _kbActive = false;
                Focus();
                double v = PosToValue(e.X);
                float pad0 = ThumbRadius + 2;
                HoverFraction = Math.Max(0, Math.Min(1, (e.X - pad0) / Math.Max(1, Width - pad0 * 2)));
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
            float nf = Math.Max(0, Math.Min(1, (e.X - pad) / w));
            bool fracChanged = Math.Abs(nf - HoverFraction) > 0.0005f;
            if (fracChanged) HoverFraction = nf;
            if (_dragging)
            {
                double v = PosToValue(e.X);
                if (Math.Abs(v - Value) > 0.00001) { Value = v; ValueChangedWhileDragging?.Invoke(v); }
                Invalidate();
            }
            else if (fracChanged)
            {
                HoverChanged?.Invoke(HoverFraction);
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false;
            if (!_dragging && HoverFraction >= 0) { HoverFraction = -1; HoverChanged?.Invoke(-1); }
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
            double v;
            if (PosToValueFunc != null)
            {
                // Curved sliders (volume): the wheel moves the track position by the same
                // fraction as the flat mode (2 %), then maps back to a value.
                double pos = FractionOf(Value) + Math.Sign(e.Delta) * 0.02;
                v = PosToValueFunc(Math.Max(0, Math.Min(1, pos)));
                v = Math.Max(0, Math.Min(Max, v));
            }
            else
            {
                double step = Max > 0 ? Max / 100 : 1;
                v = Math.Max(0, Math.Min(Max, Value + Math.Sign(e.Delta) * step * 2));
            }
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
            double v = Value;
            if (e.KeyCode == Keys.Home) v = 0;
            else if (e.KeyCode == Keys.End) v = Max;
            else if (PosToValueFunc != null && (e.KeyCode == Keys.Left || e.KeyCode == Keys.Right || e.KeyCode == Keys.Up || e.KeyCode == Keys.Down))
            {
                double dir = (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) ? 1 : -1;
                // Volume-like sliders step by 5/130 of the track (matches the flat-volume step).
                double posStep = (Max >= 50 && Max <= 130 && !Big) ? 5.0 / Max : 0.02;
                double pos = FractionOf(Value) + dir * posStep;
                v = PosToValueFunc(Math.Max(0, Math.Min(1, pos)));
            }
            else
            {
                double step = Max > 0 ? Max * (e.Shift ? 0.1 : 0.02) : 1;
                if (Max >= 50 && Max <= 130 && !Big) step = 5; // flat volume
                switch (e.KeyCode)
                {
                    case Keys.Left: case Keys.Down: v -= step; break;
                    case Keys.Right: case Keys.Up: v += step; break;
                    default: base.OnKeyDown(e); return;
                }
                if (!Big) step = 5;
            }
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
            float cy = TopPad + (Height - TopPad) / 2f;
            float pad = ThumbRadius + 2;
            float w = Math.Max(1, Width - pad * 2);
            float x0 = pad, x1 = pad + w;
            float th = TrackHeight;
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
                if (sx > x0 + 0.5f)
                    Ui.FillRound(g, Ui.WithAlpha(accent, 70), new RectangleF(x0, cy - th / 2, Math.Max(0, sx - x0), th), th / 2);
            }

            float vx = ValueToX(Value);

            // Hover preview fill
            if (_hover && HoverFraction >= 0 && !_dragging)
            {
                float hx = x0 + (float)HoverFraction * w;
                if (hx > vx)
                    Ui.FillRound(g, Ui.WithAlpha(accent, DarkSurface ? 60 : 55), new RectangleF(x0, cy - th / 2, hx - x0, th), th / 2);
            }

            // Active
            if (vx > x0 + 0.5f) Ui.FillRound(g, accent, new RectangleF(x0, cy - th / 2, vx - x0, th), th / 2);

            // Thumb
            if (ShowThumb)
            {
                float r = ThumbRadius;
                if (Big && !_hover && !_dragging && !_kbActive) r = ThumbRadius * 0.85f;
                if (_hover || _dragging || _kbActive) r = ThumbRadius + 1.5f;
                Color thumbFill = DarkSurface ? Color.White : accent;
                if (DarkSurface && _hover)
                    g.FillEllipse(Ui.Brush(Color.FromArgb(60, 255, 255, 255)), vx - r - 4, cy - r - 4, r * 2 + 8, r * 2 + 8);
                g.FillEllipse(Ui.Brush(thumbFill), vx - r, cy - r, r * 2, r * 2);
            }

            // Hover / drag time bubble, drawn inside the slider's own top padding so that
            // it can never be covered by neighbouring controls or painted behind siblings.
            if (ShowTimeBubble && (_hover || _dragging) && HoverFraction >= 0)
            {
                float frac = (float)HoverFraction;
                string txt = BubbleText != null ? BubbleText(frac) : ((int)Math.Round(frac * Max)).ToString();
                if (!string.IsNullOrEmpty(txt))
                {
                    var fnt = Ui.Font(11.5f, FontStyle.Bold);
                    float tw = g.MeasureString(txt, fnt).Width + Ui.P(14);
                    float hx = x0 + frac * w;
                    float bx = Math.Max(2, Math.Min(Width - tw - 2, hx - tw / 2f));
                    var br = new RectangleF(bx, 0, tw, Ui.P(20));
                    Ui.FillRound(g, DarkSurface ? Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF) : t.Accent, br, br.Height / 2f);
                    Ui.DrawText(g, txt, fnt, DarkSurface ? Color.FromArgb(0x16, 0x18, 0x1C) : t.OnAccent, br, Ui.SfCenter);
                }
            }

            if (Focused && ShowFocusCues)
            {
                Ui.StrokeRound(g, t.Accent, new RectangleF(0.5f, TopPad, Width - 1, Height - TopPad - 1), Ui.Pf(4), 1.5f);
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

        /// <summary>Thick rounded tick drawn as a polyline: the thin Segoe glyph was barely visible in
        /// the 16 px monochrome box.</summary>
        private static void DrawCheck(Graphics g, Color color, RectangleF box)
        {
            float w = Math.Max(2.2f, box.Width * 0.165f);
            using (var pen = new Pen(color, w) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            {
                var pts = new[]
                {
                    new PointF(box.X + box.Width * 0.22f, box.Y + box.Height * 0.52f),
                    new PointF(box.X + box.Width * 0.42f, box.Y + box.Height * 0.72f),
                    new PointF(box.X + box.Width * 0.78f, box.Y + box.Height * 0.29f),
                };
                g.DrawLines(pen, pts);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            if (t.Strofy)
            {
                // «Строфы»: compact square, 3px radius, ink fill with onInk check mark.
                float box = Ui.Pf(18);
                float y = (Height - box) / 2f;
                var r = new RectangleF(Ui.Pf(2), y, box, box);
                if (_hover && Enabled) Ui.FillRound(g, t.SurfaceHi, new RectangleF(r.X - Ui.Pf(4), y - Ui.Pf(4), box + Ui.Pf(8), box + Ui.Pf(8)), Ui.Pf(6));
                if (Checked)
                {
                    Ui.FillRound(g, t.Accent, r, Ui.Pf(3.5f));
                    DrawCheck(g, t.OnAccent, r);
                }
                else
                {
                    Ui.StrokeRound(g, _hover ? t.Text2 : t.Text3, r, Ui.Pf(3.5f), Math.Max(1.2f, Ui.Pf(1.5f)));
                }
                if (Focused && ShowFocusCues) Ui.StrokeRound(g, t.Text, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(6), 1.5f);
                if (!string.IsNullOrEmpty(Text))
                    Ui.DrawText(g, Text, Ui.Font(13f), Enabled ? t.Text : t.Text3, new RectangleF(r.Right + Ui.Pf(10), 0, Width - r.Right - Ui.Pf(10), Height), Ui.SfLeft);
                return;
            }
            float bx = Ui.Pf(22);
            float by = (Height - bx) / 2f;
            var rr = new RectangleF(Ui.Pf(2), by, bx, bx);
            if (Checked)
            {
                Ui.FillRound(g, t.Accent, rr, Ui.Pf(6));
                DrawCheck(g, t.OnAccent, rr);
            }
            else
            {
                Ui.FillRound(g, _hover ? t.SurfaceHi : t.Surface, rr, Ui.Pf(6));
                Ui.StrokeRound(g, _hover ? t.BorderStrong : t.Border, rr, Ui.Pf(6), 1.5f);
            }
            if (Focused && ShowFocusCues) Ui.StrokeRound(g, t.Accent, new RectangleF(0, 0, Width - 1, Height - 1), Ui.Pf(8), 1.5f);
            if (!string.IsNullOrEmpty(Text))
            {
                var f = Ui.Font(13.5f);
                Ui.DrawText(g, Text, f, Enabled ? t.Text : t.Text3, new RectangleF(rr.Right + Ui.Pf(10), 0, Width - rr.Right - Ui.Pf(10), Height), Ui.SfLeft);
            }
        }
    }

    /// <summary>Compact pill switch with a leading function icon and an optional caption, used in the control bar
    /// (autoplay next, aspect-ratio lock). Toggling animates the knob with a spring overshoot, pops/rotates the
    /// icon and sends a ripple ring out of the track. With IconOnly the caption is dropped (tooltip still explains
    /// the switch), so the toggles stay visible on narrow windows instead of disappearing.</summary>
    internal sealed class ToggleChip : Control
    {
        private bool _on;
        private bool _hover;
        private float _pos;          // animated knob position: 0 = off, 1 = on (briefly overshoots)
        private float _fromPos;      // knob position when the current slide started
        private double _knobStart = -1, _popStart = -1, _ripStart = -1;   // seconds on _clock; < 0 = idle
        private bool _popOn;         // direction of the running icon pop
        private float _hoverT;       // smoothed hover wash 0..1
        private System.Windows.Forms.Timer _anim;
        private readonly System.Diagnostics.Stopwatch _clock = new System.Diagnostics.Stopwatch();

        public string Caption = "";
        public string Glyph = "";    // Material icon shown left of the switch (function hint)
        public bool IconOnly;        // draw the icon + switch only, without the caption
        public event Action<bool> Changed;

        public ToggleChip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        public bool On => _on;

        public void SetOn(bool v, bool raise = false)
        {
            if (_on == v) return;
            _on = v;
            StartSlide();
            Invalidate();
            if (raise) Changed?.Invoke(v);
        }

        private string _measCaption;
        private bool _measStrofy;
        private float _measScale = -1f;
        private int _measWidth = -1;

        // Measure with the same GDI+ engine that DrawString uses: TextRenderer (GDI) under-reports the
        // width of the mono font (Строфы), and the caption ended up with an ellipsis.
        private int MeasureCaption()
        {
            var t = Theme.Current;
            if (_measWidth >= 0 && _measCaption == Caption && _measStrofy == t.Strofy && _measScale == Ui.Scale) return _measWidth;
            _measCaption = Caption ?? "";
            _measStrofy = t.Strofy;
            _measScale = Ui.Scale;
            int w = 0;
            if (!string.IsNullOrEmpty(Caption))
            {
                var f = t.Strofy ? Ui.Mono(11.5f) : Ui.Font(12f);
                using (var bmp = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(bmp))
                {
                    // Default StringFormat (not GenericTypographic): DrawString's fit check uses this width,
                    // and the typographic variant under-reports it by ~10 px for the mono font.
                    var sz = g.MeasureString(Caption, f);
                    w = (int)Math.Ceiling(sz.Width) + Ui.P(6);
                }
            }
            _measWidth = w;
            return w;
        }

        /// <summary>Width of the chip: icon + switch + caption (or without the caption when iconOnly).</summary>
        public int PreferredWidth(bool iconOnly = false)
        {
            int left = Ui.P(6) + (string.IsNullOrEmpty(Glyph) ? 0 : Ui.P(16) + Ui.P(5));
            int track = Ui.P(32);
            int tw = iconOnly ? 0 : MeasureCaption();
            return left + track + (tw > 0 ? Ui.P(8) + tw + Ui.P(8) : Ui.P(5));
        }

        // ---------------- animation ----------------
        private void EnsureTimer()
        {
            if (!_clock.IsRunning) _clock.Start();
            if (_anim == null)
            {
                _anim = new System.Windows.Forms.Timer { Interval = 15 };
                _anim.Tick += (s, e) => AnimTick();
            }
            if (!_anim.Enabled) _anim.Start();
        }

        private void StartSlide()
        {
            EnsureTimer();
            _fromPos = _pos;
            _popOn = _on;
            double now = _clock.Elapsed.TotalSeconds;
            _knobStart = now; _popStart = now; _ripStart = now;
        }

        private void Toggle()
        {
            _on = !_on;
            StartSlide();
            Invalidate();
            Changed?.Invoke(_on);
        }

        private static float EaseOutBack(float x)
        {
            const float c1 = 1.70158f, c3 = c1 + 1f;
            float y = x - 1f;
            return 1f + c3 * y * y * y + c1 * y * y;
        }

        private void AnimTick()
        {
            double now = _clock.Elapsed.TotalSeconds;
            float target = _on ? 1f : 0f;
            if (_knobStart >= 0)
            {
                float t = (float)((now - _knobStart) / 0.26);
                if (t >= 1f) { _pos = target; _knobStart = -1; }
                else _pos = _fromPos + (target - _fromPos) * EaseOutBack(t);
            }
            if (_popStart >= 0 && now - _popStart >= 0.36) _popStart = -1;
            if (_ripStart >= 0 && now - _ripStart >= 0.46) _ripStart = -1;
            float ht = _hover ? 1f : 0f;
            _hoverT += (ht - _hoverT) * 0.35f;
            if (Math.Abs(ht - _hoverT) < 0.02f) _hoverT = ht;
            bool active = _knobStart >= 0 || _popStart >= 0 || _ripStart >= 0 || _hoverT != ht;
            if (!active)
            {
                try { _anim.Stop(); } catch { }
            }
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { try { _anim?.Dispose(); } catch { } _anim = null; }
            base.Dispose(disposing);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; EnsureTimer(); Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; EnsureTimer(); Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { if (k == Keys.Space || k == Keys.Enter) return true; return base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Toggle(); e.Handled = true; }
            base.OnKeyDown(e);
        }
        protected override void OnClick(EventArgs e) { Toggle(); base.OnClick(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            int w = Width, h = Height;
            float cy = h / 2f;
            Color fg = Enabled ? ForeColor : Color.FromArgb(120, ForeColor);
            float pos = Math.Max(0f, Math.Min(1f, _pos));
            float posRaw = _pos;
            float hov = _hoverT;

            // hover wash
            if (hov > 0.01f)
                Ui.FillRound(g, Color.FromArgb((int)(20 * hov), fg.R, fg.G, fg.B), new RectangleF(0, 0, w, h), Ui.Pf(7));

            float padL = Ui.Pf(6);
            bool hasGlyph = !string.IsNullOrEmpty(Glyph);
            float glyphBox = Ui.Pf(16), glyphGap = Ui.Pf(5);
            float trackW = Ui.Pf(32), trackH = Ui.Pf(18);
            float trackX = padL + (hasGlyph ? glyphBox + glyphGap : 0f);
            var track = new RectangleF(trackX, cy - trackH / 2f, trackW, trackH);

            // ripple ring expanding from the switch after a toggle
            if (_ripStart >= 0)
            {
                float rt = (float)((_clock.Elapsed.TotalSeconds - _ripStart) / 0.46);
                if (rt < 1f)
                {
                    float grow = Ui.Pf(5) * rt;
                    int a = (int)(115 * (1f - rt) * (1f - rt));
                    if (a > 2)
                        Ui.StrokeRound(g, Color.FromArgb(a, fg.R, fg.G, fg.B), new RectangleF(track.X - grow, track.Y - grow, track.Width + grow * 2, track.Height + grow * 2), (trackH + grow * 2) / 2f, Math.Max(1f, Ui.Pf(1.4f)));
                }
            }

            Color surface = Parent != null && Parent.BackColor.A > 200 ? Parent.BackColor : t.Bg;

            // track: outlined when off, ink-filled when on
            Color offFill = Color.FromArgb((int)(24 + 24 * hov), fg.R, fg.G, fg.B);
            Color offStroke = Color.FromArgb((int)(105 + 60 * hov), fg.R, fg.G, fg.B);
            Color trackFill = Ui.Blend(offFill, Color.FromArgb(255, fg.R, fg.G, fg.B), pos);
            Color trackStroke = Ui.Blend(offStroke, Color.FromArgb(255, fg.R, fg.G, fg.B), pos);
            Ui.FillRound(g, trackFill, track, trackH / 2f);
            Ui.StrokeRound(g, trackStroke, track, trackH / 2f, Math.Max(1.2f, Ui.Pf(1.3f)));

            // knob: slides with a spring; cut-out surface colour when on
            float kd = trackH - Ui.Pf(4);
            float travel = trackW - Ui.Pf(4) - kd;
            float kx = track.X + Ui.Pf(2) + travel * posRaw;
            kx = Math.Max(track.X + Ui.Pf(1.5f), Math.Min(track.Right - Ui.Pf(1.5f) - kd, kx));
            var knob = new RectangleF(kx, cy - kd / 2f, kd, kd);
            Color knobOff = Color.FromArgb((int)(150 + 60 * hov), fg.R, fg.G, fg.B);
            Color knobColor = Ui.Blend(knobOff, surface, pos);
            Ui.FillRound(g, knobColor, knob, kd / 2f);

            // leading function icon: muted when off, full ink when on; pops + tilts on toggle
            if (hasGlyph)
            {
                float pop = _popStart >= 0 ? (float)((_clock.Elapsed.TotalSeconds - _popStart) / 0.36) : 1f;
                if (pop > 1f) pop = 1f;
                float bump = pop < 1f ? (float)Math.Sin(Math.PI * pop) : 0f;
                float scale = 1f + (_popOn ? 0.30f : -0.20f) * bump;
                float rot = pop < 1f ? (_popOn ? -18f : 14f) * (1f - pop) : 0f;
                Color iconOff = Color.FromArgb(170, fg.R, fg.G, fg.B);
                Color iconColor = Ui.Blend(iconOff, Color.FromArgb(255, fg.R, fg.G, fg.B), pos);
                if (!Enabled) iconColor = Color.FromArgb(105, fg.R, fg.G, fg.B);
                var st = g.Save();
                g.TranslateTransform(padL + glyphBox / 2f, cy);
                if (rot != 0f) g.RotateTransform(rot);
                if (scale != 1f) g.ScaleTransform(scale, scale);
                Ico.Draw(g, Glyph, iconColor, 0f, 0f, glyphBox);
                g.Restore(st);
            }

            if (!IconOnly && !string.IsNullOrEmpty(Caption))
            {
                var f = t.Strofy ? Ui.Mono(11.5f) : Ui.Font(12f);
                Color capColor = Enabled
                    ? Ui.Blend(Color.FromArgb(190, fg.R, fg.G, fg.B), Color.FromArgb(255, fg.R, fg.G, fg.B), pos)
                    : Color.FromArgb(110, fg.R, fg.G, fg.B);
                float capX = track.Right + Ui.Pf(8);
                Ui.DrawText(g, Caption, f, capColor, new RectangleF(capX, 0, Width - capX - Ui.Pf(6), Height), Ui.SfLeft);
            }

            if (Focused && ShowFocusCues)
                Ui.StrokeRound(g, fg, new RectangleF(0.5f, 0.5f, w - 1, h - 1), Ui.Pf(6), 1.2f);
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
            if (Items.Length == 0) { if (t.Strofy) Ui.StrokeRound(g, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(8), 1f); return; }
            if (t.Strofy)
            {
                // «Строфы»: outlined capsule (8px radius), monochrome ink active segment, muted inactive labels.
                float or = Ui.Pf(8), ir = Ui.Pf(6);
                Ui.StrokeRound(g, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), or, 1f);
                float iw = (float)Width / Items.Length;
                var f = Ui.Font(12.5f);
                var fb = Ui.Font(12.5f, FontStyle.Bold);
                for (int i = 0; i < Items.Length; i++)
                {
                    var r = new RectangleF(i * iw + Ui.Pf(2), Ui.Pf(2), iw - Ui.Pf(4), Height - Ui.Pf(4));
                    bool sel = i == SelectedIndex;
                    if (sel) Ui.FillRound(g, t.Accent, r, ir);
                    else if (i == _hover && Enabled) Ui.FillRound(g, t.SurfaceHi, r, ir);
                    g.DrawString(Items[i], sel ? fb : f, Ui.Brush(sel ? t.OnAccent : (_hover == i && Enabled ? t.Text : t.Text3)), r, Ui.SfCenter);
                }
                if (Focused && ShowFocusCues) Ui.StrokeRound(g, t.Text, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), or, 1.5f);
                return;
            }
            float outer = Height / 2f;
            Ui.FillRound(g, t.Dark ? Color.FromArgb(28, 30, 36) : Color.FromArgb(0xEE, 0xEF, 0xF2), new RectangleF(0, 0, Width, Height), outer);
            Ui.StrokeRound(g, t.Dark ? Color.FromArgb(46, 50, 58) : t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), outer, 1f);
            float iw2 = (float)Width / Items.Length;
            float inner = (Height - Ui.Pf(6)) / 2f;
            var f2 = Ui.Font(12.5f, FontStyle.Regular);
            var fb2 = Ui.Font(12.5f, FontStyle.Bold);
            {
                for (int i = 0; i < Items.Length; i++)
                {
                    var r = new RectangleF(i * iw2 + Ui.Pf(3), Ui.Pf(3), iw2 - Ui.Pf(6), Height - Ui.Pf(6));
                    bool sel = i == SelectedIndex;
                    if (sel) Ui.FillRound(g, t.Accent, r, inner);
                    else if (i == _hover && Enabled) Ui.FillRound(g, Ui.WithAlpha(t.Text, 16), r, inner);
                    g.DrawString(Items[i], sel ? fb2 : f2, Ui.Brush(sel ? t.OnAccent : t.Text), r, Ui.SfCenter);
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

    /// <summary>Custom scroll viewport: a single inner content panel moved natively on scroll (no
    /// WinForms AutoScroll blitting → no ghosting, no lag) and a slim themed scrollbar painted in
    /// the right gutter and draggable with the mouse.</summary>
    internal sealed class ScrollPanel : Control
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);
        private const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010;

        private sealed class ContentPanel : Panel
        {
            public Action<Graphics> PaintBackgroundCallback;
            public ContentPanel()
            {
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                PaintBackgroundCallback?.Invoke(e.Graphics);
            }
        }

        /// <summary>Optional decorative painter invoked after the content panel clears its background
        /// (group cards, dividers). Children still paint on top of it.</summary>
        public Action<Graphics> PaintContentBackground;

        /// <summary>Container for the panel's controls. Add controls here, not to the ScrollPanel itself.</summary>
        public readonly Panel Content;
        private int _contentHeight;
        private int _scroll;
        private double _wheelAcc;
        private bool _thumbHot, _dragging;
        private float _grabOffset;
        private int _dragThumbH;

        public int Gutter => Ui.P(12);
        public int ViewportWidth => Math.Max(0, ClientSize.Width - Gutter);
        public int ScrollOffset => _scroll;
        public int MaxScroll => Math.Max(0, _contentHeight - ClientSize.Height);
        /// <summary>Fill used for the scrolling content area (null → same as the viewport BackColor).</summary>
        public Color? ContentBackColor;

        public ScrollPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Theme.Current != null ? Theme.Current.Surface : SystemColors.Control;
            TabStop = false;
            var content = new ContentPanel { Location = new Point(0, 0), BackColor = BackColor };
            content.PaintBackgroundCallback = g => PaintContentBackground?.Invoke(g);
            Content = content;
            Controls.Add(Content);
        }

        /// <summary>Sets the fill of the scrolling content area independently of the viewport.</summary>
        public void SetContentBackColor(Color c)
        {
            ContentBackColor = c;
            if (Content != null && Content.BackColor != c) Content.BackColor = c;
            Invalidate();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_EX_COMPOSITED: Windows paints the viewport, the content panel and every child
                // control bottom-up into ONE off-screen buffer and blits it as a single frame.
                // Without it a fast wheel burst moved Content several times faster than the
                // individual labels could repaint, so stale rows showed on top of each other
                // ("smearing" / "elements loading in").
                cp.ExStyle |= 0x02000000;
                return cp;
            }
        }

        protected override void OnBackColorChanged(EventArgs e)
        {
            base.OnBackColorChanged(e);
            var c = ContentBackColor ?? BackColor;
            if (Content != null && Content.BackColor != c) Content.BackColor = c;
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x000F /*WM_PAINT*/ && Ultra.Core.Perf.Enabled)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                base.WndProc(ref m);
                Ultra.Core.Perf.Mark($"sp paint {sw.Elapsed.TotalMilliseconds:0.0}ms");
                return;
            }
            base.WndProc(ref m);
        }

        /// <summary>Sets the total content height (in pixels) and clamps the scroll position.</summary>
        public void SetContentHeight(int h)
        {
            _contentHeight = Math.Max(0, h);
            if (_scroll > MaxScroll) _scroll = MaxScroll;
            ApplyLayout();
            InvalidateBar();
        }

        public void ScrollTo(int y)
        {
            int ns = Math.Max(0, Math.Min(MaxScroll, y));
            if (ns == _scroll) return;
            _scroll = ns;
            ApplyLayout();
            InvalidateBar();
        }

        public void ScrollBy(int dy) => ScrollTo(_scroll + dy);

        private int _lastLayoutW = -1, _lastLayoutH = -1;

        private void ApplyLayout()
        {
            if (Content == null || IsDisposed) return;
            int w = Math.Max(1, ViewportWidth), h = Math.Max(1, Math.Max(_contentHeight, ClientSize.Height));
            if (Content.IsHandleCreated && IsHandleCreated)
            {
                // Only the Y offset changes while scrolling: drop SWP_NOSIZE when the size is unchanged
                // so a wheel step does not look like a resize to the composited subtree.
                uint flags = SWP_NOZORDER | SWP_NOACTIVATE;
                if (w == _lastLayoutW && h == _lastLayoutH) flags |= SWP_NOSIZE;
                else { _lastLayoutW = w; _lastLayoutH = h; }
                SetWindowPos(Content.Handle, IntPtr.Zero, 0, -_scroll, w, h, flags);
            }
            else
            {
                _lastLayoutW = w; _lastLayoutH = h;
                Content.SetBounds(0, -_scroll, w, h);
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyLayout();
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var t = Theme.Current;
            var c = BackColor.A < 255 && t != null ? t.Surface : BackColor;
            e.Graphics.Clear(c);
        }

        private void InvalidateBar() => Invalidate(new Rectangle(Math.Max(0, Width - Gutter), 0, Gutter, Height));

        private void ScrollbarMetrics(out float trackX, out float trackY, out float trackW, out float trackH, out float thumbY, out float thumbH)
        {
            trackX = Width - Ui.P(8);
            trackY = Ui.P(6);
            trackW = Ui.P(4);
            trackH = Math.Max(1, Height - Ui.P(12));
            int max = MaxScroll;
            thumbH = max <= 0 ? 0 : Math.Max(Ui.P(36), trackH * Math.Min(1f, (float)ClientSize.Height / Math.Max(1, _contentHeight)));
            if (thumbH > trackH) thumbH = trackH;
            thumbY = max <= 0 ? 0 : trackY + (trackH - thumbH) * (_scroll / (float)max);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (MaxScroll <= 0) return;
            var t = Theme.Current;
            if (t == null) return;
            var g = e.Graphics;
            Ui.HighQuality(g);
            ScrollbarMetrics(out float x, out _, out float w, out _, out float ty, out float th);
            int alpha = _dragging ? 200 : (_thumbHot ? 150 : 85);
            Ui.FillRound(g, Ui.WithAlpha(t.Text2, alpha), new RectangleF(x, ty, w, th), w / 2f);
        }

        private bool InGutter(Point p) => p.X >= Width - Gutter;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                float rel = (e.Y - _grabOffset - Ui.P(6)) / Math.Max(1f, (Height - Ui.P(12)) - _dragThumbH);
                ScrollTo((int)Math.Round(rel * MaxScroll));
                return;
            }
            bool hot = false;
            if (MaxScroll > 0 && InGutter(e.Location))
            {
                ScrollbarMetrics(out _, out _, out _, out _, out float ty, out float th);
                hot = e.Y >= ty - Ui.P(2) && e.Y <= ty + th + Ui.P(2);
            }
            if (hot != _thumbHot)
            {
                _thumbHot = hot;
                Cursor = hot ? Cursors.Hand : Cursors.Default;
                InvalidateBar();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (!_dragging && _thumbHot) { _thumbHot = false; Cursor = Cursors.Default; InvalidateBar(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && MaxScroll > 0 && InGutter(e.Location))
            {
                ScrollbarMetrics(out _, out _, out _, out float trackH, out float ty, out float th);
                if (e.Y >= ty && e.Y <= ty + th)
                {
                    _grabOffset = e.Y - ty;
                }
                else
                {
                    float rel = (e.Y - Ui.P(6) - th / 2f) / Math.Max(1f, trackH - th);
                    ScrollTo((int)Math.Round(rel * MaxScroll));
                    _grabOffset = th / 2f;
                }
                _dragging = true; _dragThumbH = (int)th;
                Capture = true;
                InvalidateBar();
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging && e.Button == MouseButtons.Left)
            {
                _dragging = false; Capture = false; InvalidateBar();
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandleWheelDelta(e.Delta);
            var h = e as HandledMouseEventArgs;
            if (h != null) h.Handled = true;
        }

        /// <summary>Applies a raw WM_MOUSEWHEEL delta (120 units = one notch; fractional for precision wheels).
        /// Rapid deltas are coalesced: the scroll position is applied once per message-loop turn (via a
        /// posted callback) instead of moving the composited subtree for every single wheel message.</summary>
        public void HandleWheelDelta(int delta)
        {
            if (delta == 0 || MaxScroll <= 0) return;
            _wheelAcc += delta / 120.0 * Ui.P(72);
            int d = (int)Math.Truncate(_wheelAcc);
            if (d == 0) return;
            _wheelAcc -= d;
            int basis = _pendingScroll >= 0 ? _pendingScroll : _scroll;
            Ultra.Core.Perf.Mark($"wheel d={d} basis={basis}");
            QueueScrollTo(basis - d);
        }

        private int _pendingScroll = -1;
        private bool _applyPosted;

        /// <summary>Target scroll position that is applied once the current message burst is drained.</summary>
        private void QueueScrollTo(int y)
        {
            _pendingScroll = Math.Max(0, Math.Min(MaxScroll, y));
            if (_applyPosted) return;
            _applyPosted = true;
            if (IsHandleCreated)
            {
                try { BeginInvoke((Action)ApplyPendingScroll); return; }
                catch { }
            }
            ApplyPendingScroll();
        }

        private void ApplyPendingScroll()
        {
            _applyPosted = false;
            int y = _pendingScroll;
            _pendingScroll = -1;
            if (y >= 0)
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                ScrollTo(y);
                Ultra.Core.Perf.Mark($"apply scroll={_scroll} call={sw.Elapsed.TotalMilliseconds:0.0}ms");
            }
        }
    }

    /// <summary>Read-only monospace text block (e.g. a copyable MCP config snippet) with a rounded backdrop.</summary>
    internal sealed class CodeBlock : Control
    {
        public new string Text = "";
        public Color BoxBack, BoxBorder, TextColor;
        public CodeBlock()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Ui.FillRound(g, BoxBack, r, Ui.Pf(8));
            Ui.StrokeRound(g, BoxBorder, r, Ui.Pf(8), 1f);
            var f = Ui.Mono(11f);
            TextRenderer.DrawText(g, Text ?? "", f,
                new Rectangle(Ui.P(12), Ui.P(10), Math.Max(1, Width - Ui.P(24)), Math.Max(1, Height - Ui.P(20))),
                TextColor, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>A modern tooltip / small floating label drawn by the app (no native balloon).</summary>
    /// Shown after a short hover delay so sweeping across buttons creates no window churn.</summary>
    internal sealed class TipWindow : Form
    {
        private const int ShowDelayMs = 320;
        private static TipWindow _instance;
        private static readonly Timer ShowTimer = new Timer { Interval = ShowDelayMs };
        private static string _pendingText;
        private static Rectangle _pendingAnchor;
        private static bool _pendingBelow;
        private static Graphics _measure;
        static TipWindow()
        {
            ShowTimer.Tick += (s, e) =>
            {
                ShowTimer.Stop();
                if (_pendingText != null) ShowNow(_pendingText, _pendingAnchor, _pendingBelow);
            };
        }
        public string TipText = "";
        private Timer _hideTimer;
        private bool _smallPill;
        private string _measuredText;
        private int _measuredW, _measuredH;
        private float _regionRad = -1f;
        private int _regionW, _regionH;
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
        private static int MeasureW(string text)
        {
            if (_measure == null)
            {
                var bmp = new Bitmap(1, 1);
                _measure = Graphics.FromImage(bmp);
            }
            var sz = _measure.MeasureString(text, Ui.Font(12f), 1000, Ui.SfLeft);
            return (int)Math.Ceiling(sz.Width) + Ui.P(18);
        }
        /// <summary>Schedules a tooltip above (or below) the screen-space anchor rectangle. Click-through and non-activating.</summary>
        public static void ShowAt(string text, Rectangle screenAnchor, bool belowIfNoSpace = true)
        {
            if (string.IsNullOrEmpty(text)) { HideTip(); return; }
            if (_instance != null && !_instance.IsDisposed && _instance.Visible && _instance.TipText == text && _instance._smallPill) return;
            _pendingText = text; _pendingAnchor = screenAnchor; _pendingBelow = belowIfNoSpace;
            ShowTimer.Stop(); ShowTimer.Start();
        }
        private static void ShowNow(string text, Rectangle screenAnchor, bool belowIfNoSpace)
        {
            _pendingText = null;
            if (string.IsNullOrEmpty(text)) return;
            if (_instance == null || _instance.IsDisposed) _instance = new TipWindow();
            var tip = _instance;
            if (tip.TipText == text && tip.Visible && tip._smallPill) return;
            tip.TipText = text;
            tip._smallPill = true;
            if (tip._measuredText != text)
            {
                tip._measuredText = text;
                tip._measuredW = MeasureW(text);
                tip._measuredH = Ui.P(26);
            }
            int w = tip._measuredW, h = tip._measuredH;
            var scr = Screen.FromRectangle(screenAnchor).WorkingArea;
            int x = screenAnchor.Left + screenAnchor.Width / 2 - w / 2;
            int y = screenAnchor.Top - h - Ui.P(8);
            if (y < scr.Top && belowIfNoSpace) y = screenAnchor.Bottom + Ui.P(8);
            x = Math.Max(scr.Left + 4, Math.Min(scr.Right - w - 4, x));
            y = Math.Max(scr.Top + 4, Math.Min(scr.Bottom - h - 4, y));
            var nb = new Rectangle(x, y, w, h);
            if (tip.Bounds != nb) tip.Bounds = nb;
            float regionRad = Theme.Current != null && Theme.Current.Strofy ? Ui.Pf(8) : tip.Height / 2f;
            if (tip._regionRad != regionRad || tip._regionW != tip.Width || tip._regionH != tip.Height)
            {
                using (var p = Ui.Round(new RectangleF(0, 0, tip.Width, tip.Height), regionRad))
                {
                    var old = tip.Region;
                    tip.Region = new Region(p);
                    old?.Dispose();
                }
                tip._regionRad = regionRad; tip._regionW = tip.Width; tip._regionH = tip.Height;
            }
            tip.Invalidate();
            bool was = tip.Visible;
            if (!was) tip.Show();
            if (!was) tip.BringToFront();
            tip._hideTimer.Stop(); tip._hideTimer.Start();
        }
        public static void HideTip()
        {
            _pendingText = null;
            try { ShowTimer.Stop(); } catch { }
            try { if (_instance != null && !_instance.IsDisposed) { _instance._hideTimer?.Stop(); if (_instance.Visible) _instance.Hide(); _instance._smallPill = false; } } catch { }
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80 | 0x08000000 | 0x20; cp.ClassStyle |= 0x20000; return cp; } // toolwindow | noactivate | transparent | dropshadow
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            if (t.Strofy)
            {
                // «Строфы»: inverted ink pill with onInk label, 8px corners (like Material tooltip inverseSurface).
                float rad = Ui.Pf(8);
                Ui.FillRound(g, t.Text, new RectangleF(0, 0, Width, Height), rad);
                g.DrawString(TipText, Ui.Font(12f), Ui.Brush(t.OnAccent), new RectangleF(Ui.Pf(9), 0, Width - Ui.Pf(18), Height), Ui.SfCenter);
                return;
            }
            Ui.FillRound(g, Color.FromArgb(0xF2, 0x24, 0x27, 0x2F), new RectangleF(0, 0, Width, Height), Height / 2f);
            Ui.StrokeRound(g, Color.FromArgb(0x40, 0x44, 0x4D), new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Height / 2f, 1f);
            g.DrawString(TipText, Ui.Font(12f), Ui.Brush(Color.FromArgb(0xF0, 0xF1, 0xF4)), new RectangleF(Ui.Pf(9), 0, Width - Ui.Pf(18), Height), Ui.SfCenter);
        }
    }
}
