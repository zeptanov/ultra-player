using System;
using System.Drawing;
using System.Windows.Forms;
using Ultra.Controls;
using Ultra.Core;
using Ultra.UI;

namespace Ultra.Screens
{
    /// <summary>Empty state: primary actions, recent items and no marketing filler.</summary>
    internal sealed class HomeScreen : Control
    {
        private readonly MainForm _main;
        public readonly ButtonEx BtnOpen, BtnFolder, BtnUrl;
        public readonly LinkEx BtnRecentHeader;
        public readonly IconButton BtnSettings;
        private RectangleF _recentsArea;
        private int _recentHover = -1;
        private bool _recentRemoveHot;
        private int _recentCount;
        public bool DropHighlight;
        public RecentEntry[] RecentItems;
        public event Action<RecentEntry> RecentClicked;
        private const int MaxRecent = 6;

        public HomeScreen(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current?.Bg ?? Color.FromArgb(0x11, 0x12, 0x15);
            BtnOpen = new ButtonEx { Text = "Открыть файл", Glyph = Ico.FolderOpen, Primary = true, AutoSizeButton = true };
            BtnFolder = new ButtonEx { Text = "Открыть папку", Glyph = Ico.Folder };
            BtnUrl = new ButtonEx { Text = "Открыть ссылку", Glyph = Ico.Link };
            BtnOpen.Click += (s, e) => _main.ActOpenFiles();
            BtnFolder.Click += (s, e) => _main.ActOpenFolder();
            BtnUrl.Click += (s, e) => _main.ActOpenUrlDialog();
            Controls.Add(BtnOpen); Controls.Add(BtnFolder); Controls.Add(BtnUrl);
            BtnRecentHeader = new LinkEx { Text = "Очистить" };
            BtnRecentHeader.Click += (s, e) => _main.ActClearRecent();
            Controls.Add(BtnRecentHeader);
            BtnSettings = new IconButton { Glyph = Ico.Settings, GlyphSize = 19f, Tooltip = "Настройки", ShowThemeAccent = true, TabStop = true };
            BtnSettings.Click += (s, e) => _main.ToggleSettings();
            BtnSettings.MouseEnter += (s, e) => TipWindow.ShowAt("Настройки (Ctrl+,)", BtnSettings.RectangleToScreen(BtnSettings.ClientRectangle));
            BtnSettings.MouseLeave += (s, e) => TipWindow.HideTip();
            Controls.Add(BtnSettings);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Current.Bg;
            Invalidate();
        }

        public void SetRecents(RecentEntry[] items)
        {
            RecentItems = items;
            _recentCount = items != null ? Math.Min(MaxRecent, items.Length) : 0;
            LayoutAll();
            Invalidate();
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutAll(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            base.WndProc(ref m);
        }

        private int ContentWidth => Math.Min(Width - Ui.P(48), Ui.P(720));
        private int ContentX => Math.Max(Ui.P(24), (Width - ContentWidth) / 2);

        private int _buttonsTop = Ui.P(64);
        private int _buttonsBottom;

        private int RecentRowH => Ui.P(46);
        private int RecentsHeight => _recentCount <= 0 ? 0 : Ui.P(28) + Ui.P(24) + _recentCount * RecentRowH;
        private int HeadHeight => Ui.Strofy ? Ui.P(108) : 0;
        private int BlockHeight => HeadHeight + Ui.P(40) + (RecentsHeight > 0 ? Ui.P(22) + RecentsHeight : Ui.P(8));

        public void LayoutAll()
        {
            if (Width <= 0 || Height <= 0) return;
            int cw = ContentWidth, cx = ContentX;
            int gs = Ui.P(36);
            BtnSettings.SetBounds(Width - gs - Ui.P(14), Ui.P(10), gs, gs);
            int btnH = Ui.P(40);
            int totalW = Ui.P(168) + Ui.P(8) + Ui.P(168) + Ui.P(8) + Ui.P(168);
            int blockH = BlockHeight;
            // vertically centred block (slightly above geometric centre for optical balance)
            int top = Math.Max(Ui.P(24), (Height - blockH) / 2 - Ui.P(20));
            _buttonsTop = top + HeadHeight;
            if (totalW > cw)
            {
                int by = _buttonsTop;
                BtnOpen.SetBounds(cx, by, cw, btnH); by += btnH + Ui.P(8);
                BtnFolder.SetBounds(cx, by, cw, btnH); by += btnH + Ui.P(8);
                BtnUrl.SetBounds(cx, by, cw, btnH);
                _buttonsBottom = by + btnH + Ui.P(28);
            }
            else
            {
                int x = cx + (cw - totalW) / 2;
                BtnOpen.SetBounds(x, _buttonsTop, Ui.P(168), btnH);
                BtnFolder.SetBounds(x + Ui.P(176), _buttonsTop, Ui.P(168), btnH);
                BtnUrl.SetBounds(x + Ui.P(352), _buttonsTop, Ui.P(168), btnH);
                _buttonsBottom = _buttonsTop + btnH + Ui.P(28);
            }
        }

        private string ReasonText => _main.LastError != null ? _main.LastError : "Перетащите файлы сюда или вставьте ссылку (Ctrl+V)";

        private int RecentsTop => _buttonsBottom + Ui.P(22);

        public void UpdateLayout()
        {
            int cw = ContentWidth, cx = ContentX;
            BtnRecentHeader.Visible = _recentCount > 0;
            if (_recentCount > 0) BtnRecentHeader.Bounds = new Rectangle(cx + cw - Ui.P(84), RecentsTop, Ui.P(84), Ui.P(28));
            BtnOpen.TabStop = true; BtnFolder.TabStop = true; BtnUrl.TabStop = true; BtnSettings.TabStop = true;
        }

        private RectangleF RecentRemoveRect(int rowIndex)
        {
            int y = RecentsTop + Ui.P(28) + rowIndex * RecentRowH;
            return new RectangleF(ContentX + ContentWidth - Ui.P(36), y + Ui.P(8), Ui.P(30), Ui.P(30));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            g.Clear(t.Bg);
            int cw = ContentWidth, cx = ContentX;

            if (DropHighlight)
            {
                using (var pen = new Pen(t.Accent, Ui.Pf(2f)))
                {
                    float m = Ui.Pf(10);
                    using (var path = Ui.Round(new RectangleF(m, m, Width - 2 * m, Height - 2 * m), Ui.Pf(12))) g.DrawPath(pen, path);
                }
                var fDrop = Ui.Font(13f, FontStyle.Bold);
                Ui.DrawText(g, "Отпустите, чтобы открыть", fDrop, t.Accent, new RectangleF(cx, Ui.P(18), cw, Ui.P(24)), Ui.SfCenter);
            }

            // «Строфы» landing header: small mono eyebrow + large centered title (as in HolychordsParser).
            if (t.Strofy)
            {
                float hy = _buttonsTop - Ui.P(106);
                Ui.DrawText(g, "ultra → libmpv", Ui.Mono(11f), t.Text3, new RectangleF(cx, hy, cw, Ui.P(18)), Ui.SfCenter);
                Ui.DrawText(g, "Файл или ссылка", Ui.Font(30f, FontStyle.Bold), t.Text, new RectangleF(cx, hy + Ui.P(24), cw, Ui.P(46)), Ui.SfCenter);
            }

            // Hint under buttons (or error)
            var fHint = Ui.Font(t.Strofy ? 12f : 12.5f);
            Ui.DrawText(g, ReasonText, fHint, _main.LastError != null ? t.Error : t.Text3, new RectangleF(cx, _buttonsBottom, cw, Ui.P(22)), Ui.SfCenter);

            int y = RecentsTop;
            if (_recentCount > 0)
            {
                if (t.Strofy)
                {
                    Ui.DrawText(g, "НЕДАВНЕЕ", Ui.Mono(10f, FontStyle.Bold), t.Text3, new RectangleF(cx, y, cw, Ui.P(28)), Ui.SfCenter);
                }
                else
                {
                    var fHead = Ui.Font(12f, FontStyle.Bold);
                    Ui.DrawText(g, "Недавнее", fHead, t.Text2, new RectangleF(cx, y, Ui.P(120), Ui.P(28)), Ui.SfLeft);
                }
                y += Ui.P(28);

                int rx = cx, rw = cw;
                var clip = g.Clip;
                g.SetClip(new RectangleF(0, _buttonsBottom + Ui.P(22), Width, Math.Max(0, Height - _buttonsBottom - Ui.P(10))));
                for (int i = 0; i < _recentCount; i++)
                {
                    var it = RecentItems[i];
                    var row = new RectangleF(rx, y, rw, RecentRowH);
                    bool hover = i == _recentHover;
                    if (hover) Ui.FillRound(g, t.SurfaceHi, row, Ui.Pf(8));
                    string glyph = it.IsOnline ? Ico.Link : (it.IsVideo ? Ico.Movie : Ico.MusicNote);
                    Ico.Draw(g, glyph, hover ? t.Accent : t.Text2, rx + Ui.P(12) + Ui.Pf(10), y + Ui.P(22), Ui.Pf(18));
                    var ft = Ui.Font(13.5f);
                        Ui.DrawText(g, it.Title ?? it.Source, ft, t.Text, new RectangleF(rx + Ui.P(44), y + Ui.P(4), Math.Max(10, rw - Ui.P(130)), Ui.P(20)), Ui.SfLeft);
                    var fs = Ui.Font(11.5f);
                        Ui.DrawText(g, Fmt.Ago(it.Timestamp) + "  ·  " + (it.IsOnline ? HostOf(it.Source) : it.Source), fs, t.Text3, new RectangleF(rx + Ui.P(44), y + Ui.P(22), Math.Max(10, rw - Ui.P(80)), Ui.P(16)), Ui.SfLeft);
                    // Watched progress bar: track across the row, filled part = watched share.
                    double wpos = Store.GetPosition(it.Source);
                    double wdur = Store.GetDuration(it.Source);
                    if (wpos > 0 && wdur > 0)
                    {
                        float frac = (float)Math.Max(0.0, Math.Min(1.0, wpos / wdur));
                        float bx = rx + Ui.Pf(44), bw = Math.Max(Ui.Pf(24), rw - Ui.Pf(44) - Ui.Pf(16));
                        float bh = Ui.Pf(3f), by = y + Ui.Pf(39f);
                        Ui.FillRound(g, Ui.WithAlpha(t.Text3, t.Dark ? 95 : 70), new RectangleF(bx, by, bw, bh), bh / 2f);
                        if (frac > 0.003f)
                        {
                            Color fc = hover ? t.Accent : Ui.WithAlpha(t.Accent, 220);
                            Ui.FillRound(g, fc, new RectangleF(bx, by, Math.Max(bh, bw * frac), bh), bh / 2f);
                        }
                    }
                    if (hover)
                    {
                        // Remove button is painted in place (no child windows toggled on hover → no flicker/lag).
                        var rr = RecentRemoveRect(i);
                        bool rh = _recentRemoveHot;
                        if (rh) Ui.FillRound(g, Ui.WithAlpha(t.Text, t.Dark ? 26 : 18), rr, Ui.Pf(8));
                        Ico.Draw(g, Ico.Close, rh ? t.Error : t.Text2, rr.X + rr.Width / 2f, rr.Y + rr.Height / 2f, Ui.Pf(16));
                    }
                    y += RecentRowH;
                }
                g.Clip = clip;
                _recentsArea = new RectangleF(cx, RecentsTop + Ui.P(28), cw, _recentCount * RecentRowH);
            }
        }

        private static string HostOf(string url)
        {
            try { return new Uri(url).Host.Replace("www.", ""); } catch { return ""; }
        }

        private int HitRecent(Point p)
        {
            int y = RecentsTop + Ui.P(28);
            if (p.X < ContentX || p.X > ContentX + ContentWidth) return -1;
            if (p.Y < y) return -1;
            int i = (p.Y - y) / RecentRowH;
            return i >= 0 && i < _recentCount && p.Y < y + _recentCount * RecentRowH ? i : -1;
        }

        private void SetRecentHover(int h)
        {
            if (h == _recentHover) return;
            int old = _recentHover;
            _recentHover = h;
            InvalidateRecentRow(old);
            InvalidateRecentRow(h);
        }

        private void InvalidateRecentRow(int i)
        {
            if (i < 0 || i >= _recentCount) return;
            int y = RecentsTop + Ui.P(28) + i * RecentRowH;
            Invalidate(new Rectangle(0, y - Ui.P(4), Width, RecentRowH + Ui.P(8)));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitRecent(e.Location);
            if (h != _recentHover) SetRecentHover(h);
            bool remHot = h >= 0 && RecentRemoveRect(h).Contains(e.Location);
            if (remHot != _recentRemoveHot)
            {
                _recentRemoveHot = remHot;
                InvalidateRecentRow(h);
            }
            var cur = h >= 0 ? Cursors.Hand : Cursors.Default;
            if (Cursor != cur) Cursor = cur;
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            if (_recentRemoveHot) { _recentRemoveHot = false; InvalidateRecentRow(_recentHover); }
            SetRecentHover(-1);
            base.OnMouseLeave(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int h = HitRecent(e.Location);
                if (h >= 0 && RecentItems != null && h < RecentItems.Length)
                {
                    if (RecentRemoveRect(h).Contains(e.Location)) { _main.ActRemoveRecent(RecentItems[h]); return; }
                    RecentClicked?.Invoke(RecentItems[h]);
                    return;
                }
            }
            else if (e.Button == MouseButtons.Right)
            {
                int h = HitRecent(e.Location);
                if (h >= 0) _main.ShowRecentItemMenu(h, PointToScreen(e.Location));
            }
            base.OnMouseUp(e);
        }

        protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); }
    }

    /// <summary>Primary/secondary text+icon button.</summary>
    internal sealed class ButtonEx : Control
    {
        public new string Text = "";
        public string Glyph;
        public bool Primary;
        public bool AutoSizeButton;
        public float TextSize = 13.5f;
        private bool _hover, _down;
        private const int PadH = 14;
        private const int IconGap = 8;

        public ButtonEx()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TabStop = true;
            Cursor = Cursors.Hand;
            // Windows Forms: use the built-in InputCursor so keyboard users see it via default Tab logic
            AccessibleName = null;
        }

        public void SetText(string s) { if (Text == s) return; Text = s; Invalidate(); }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Focus(); Invalidate(); } base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { if (k == Keys.Space || k == Keys.Enter) return true; return base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            bool en = Enabled;
            if (t.Strofy)
            {
                // «Строфы»: 8px-radius inverted-ink primary button, transparent outlined secondary.
                var sr = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
                float rad = Ui.Pf(8);
                if (Primary)
                {
                    Color pg = en ? (_hover ? t.AccentHover : t.Accent) : t.SurfaceHi2;
                    if (_down && en) pg = Ui.Blend(t.AccentHover, t.Bg, 0.2f);
                    Ui.FillRound(g, pg, sr, rad);
                }
                else
                {
                    if (_hover || _down) Ui.FillRound(g, _down ? t.SurfaceHi2 : t.SurfaceHi, sr, rad);
                    Ui.StrokeRound(g, _hover ? t.Text2 : t.Border, sr, rad, 1f);
                }
                if (Focused && ShowFocusCues) Ui.StrokeRound(g, t.Text, new RectangleF(1.5f, 1.5f, Width - 3, Height - 3), rad, 1.5f);
                Color sfg = Primary ? (en ? t.OnAccent : t.Text3) : (en ? t.Text : t.Text3);
                float scx = Width / 2f, scy = Height / 2f;
                var sf = Ui.Font(TextSize, FontStyle.Bold);
                float stw = 0;
                if (!string.IsNullOrEmpty(Text)) stw = g.MeasureString(Text, sf, 1000, StringFormat.GenericTypographic).Width;
                float sgw = string.IsNullOrEmpty(Glyph) ? 0 : Ui.Pf(17);
                float stotal = stw + (sgw > 0 ? sgw + (string.IsNullOrEmpty(Text) ? 0 : Ui.Pf(7)) : 0);
                float sx = scx - stotal / 2f;
                if (sgw > 0)
                {
                    Ico.Draw(g, Glyph, sfg, sx + sgw / 2f, scy, Ui.Pf(17));
                    sx += sgw + Ui.Pf(7);
                }
                if (!string.IsNullOrEmpty(Text))
                    g.DrawString(Text, sf, Ui.Brush(sfg), new RectangleF(sx, 0, Math.Max(10, Width - sx), Height), Ui.SfLeft);
                return;
            }
            Color bg = Primary ? (en ? (_hover ? t.AccentHover : t.Accent) : t.SurfaceHi2) : (_hover ? t.SurfaceHi : t.SurfaceHi);
            if (!Primary && _down) bg = t.SurfaceHi2;
            if (Primary && _down && en) bg = Ui.Blend(t.AccentHover, Color.Black, 0.12f);
            var r = new RectangleF(0.5f, 0.5f, Width - 1, Height - 1);
            float pill = Height / 2f;
            Ui.FillRound(g, bg, r, pill);
            if (!Primary) Ui.StrokeRound(g, _hover ? t.BorderStrong : t.Border, r, pill, 1f);
            if (Focused && ShowFocusCues) Ui.StrokeRound(g, Primary ? t.AccentHover : t.Accent, new RectangleF(1, 1, Width - 2, Height - 2), pill, 2f);
            Color fg = Primary ? t.OnAccent : t.Text;
            if (!en) fg = t.Text3;

            float cx = Width / 2f, cy = Height / 2f;
            var f = Ui.Font(TextSize, Primary ? FontStyle.Bold : FontStyle.Regular);
            float tw = 0;
            if (!string.IsNullOrEmpty(Text)) tw = g.MeasureString(Text, f, 1000, StringFormat.GenericTypographic).Width;
            float gw = string.IsNullOrEmpty(Glyph) ? 0 : Ui.Pf(18);
            float total = tw + (gw > 0 ? gw + (string.IsNullOrEmpty(Text) ? 0 : Ui.Pf(IconGap)) : 0);
            float x = cx - total / 2f;
            if (gw > 0)
            {
                Ico.Draw(g, Glyph, fg, x + gw / 2f, cy, Ui.Pf(18));
                x += gw + Ui.Pf(IconGap);
            }
            if (!string.IsNullOrEmpty(Text))
                g.DrawString(Text, f, Ui.Brush(fg), new RectangleF(x, 0, Math.Max(10, Width - x), Height), Ui.SfLeft);
        }
    }

    /// <summary>Text link button.</summary>
    internal sealed class LinkEx : Control
    {
        public new string Text = "";
        private bool _hover;
        public LinkEx()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; TabStop = true; Cursor = Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override bool IsInputKey(Keys k) { if (k == Keys.Space || k == Keys.Enter) return true; return base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; } base.OnKeyDown(e); }
        private static readonly StringFormat SfFar = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            var f = Ui.Font(12.5f, t.Strofy ? FontStyle.Bold : FontStyle.Regular);
            Color col = t.Strofy ? (_hover ? t.Text : t.Text2) : (_hover ? t.Accent : t.Text2);
            g.DrawString(Text, f, Ui.Brush(col), new RectangleF(0, 0, Width, Height), SfFar);
            if ((_hover || Focused) && !t.Strofy)
                g.FillRectangle(Ui.Brush(Focused ? t.Accent : t.Text2), Width - Ui.Pf(48), Height - Ui.Pf(3), Ui.Pf(48), Ui.Pf(1));
        }
    }
}
