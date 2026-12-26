using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Ultra.Controls;
using Ultra.Core;
using Ultra.UI;

namespace Ultra.Screens
{
    /// <summary>Audio playback screen: cover art (or typographic placeholder), title, artist, album.</summary>
    internal sealed class AudioScreen : Control
    {
        private readonly MainForm _main;
        private string _title = "";
        private string _artist = "";
        private string _albumLine = "";
        private string _formatLine = "";
        private Bitmap _cover;
        private bool _coverWideSource;

        public AudioScreen(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current.Bg;
            TabStop = false;
        }

        public void ApplyTheme() { BackColor = Theme.Current.Bg; Invalidate(); }

        public void SetInfo(string title, string artist, string albumLine, string formatLine, Bitmap cover)
        {
            _title = title ?? "";
            _artist = artist ?? "";
            _albumLine = albumLine ?? "";
            _formatLine = formatLine ?? "";
            _cover = cover;
            _coverWideSource = cover != null && cover.Width > cover.Height * 1.15f;
            Invalidate();
        }

        public Bitmap Cover => _cover;

        public void Clear()
        {
            _title = ""; _artist = ""; _albumLine = ""; _formatLine = ""; _cover = null;
            Invalidate();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            base.WndProc(ref m);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            g.Clear(t.Bg);
            if (string.IsNullOrEmpty(_title) && _cover == null) return;

            int W = Width, H = Height;
            bool twoCol = W >= Ui.P(760) && H >= Ui.P(380);

            if (twoCol)
            {
                int margin = Ui.P(40);
                int coverSize = Math.Min(H - 2 * margin, (int)(W * 0.42f));
                coverSize = Math.Min(coverSize, Ui.P(440));
                if (coverSize < Ui.P(140)) coverSize = Math.Max(Ui.P(100), H - 2 * margin);
                var coverRect = new RectangleF(margin + (W * 0.44f - coverSize) / 2f, (H - coverSize) / 2f, coverSize, coverSize);
                DrawCover(g, t, coverRect, Ui.Pf(t.Strofy ? 10 : 14), _cover, _title, false);

                float tx = Math.Max(coverRect.Right + Ui.P(44), Ui.P(48) + Ui.P(24));
                float tw = W - tx - margin;
                float totalH = Ui.P(30) + Ui.P(40) + Ui.P(30) + Ui.P(26) + Ui.P(24);
                float y = H / 2f - totalH / 2f;

                if (t.Strofy)
                    Ui.DrawText(g, "СЕЙЧАС ИГРАЕТ", Ui.Mono(10.5f, FontStyle.Bold), t.Text3, new RectangleF(tx, y, tw, Ui.P(22)), Ui.SfLeft);
                else
                {
                    var fLabel = Ui.Font(11.5f, FontStyle.Bold);
                    Ui.DrawText(g, "Сейчас играет", fLabel, t.Accent, new RectangleF(tx, y, tw, Ui.P(22)), Ui.SfLeft);
                }
                y += Ui.P(28);

                var fTitle = Ui.Font(26f, FontStyle.Bold);
                using (var b = new SolidBrush(t.Text))
                using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    g.DrawString(_title, fTitle, b, new RectangleF(tx, y, tw, Ui.P(40)), sf);
                }
                y += Ui.P(46);

                if (!string.IsNullOrEmpty(_artist))
                {
                    var fArtist = Ui.Font(15.5f);
                    using (var sf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                        Ui.DrawText(g, _artist, fArtist, t.Text2, new RectangleF(tx, y, tw, Ui.P(28)), Ui.SfLeft);
                }
                y += Ui.P(34);

                if (!string.IsNullOrEmpty(_albumLine))
                {
                    var fAlbum = Ui.Font(13.5f);
                        Ui.DrawText(g, _albumLine, fAlbum, t.Text3, new RectangleF(tx, y, tw, Ui.P(22)), Ui.SfLeft);
                    y += Ui.P(28);
                }

                // Thin accent rule then meta
                using (var pen = new Pen(Ui.WithAlpha(t.Text3, 90), 1f)) g.DrawLine(pen, tx, y + Ui.P(8), tx + Ui.P(48), y + Ui.P(8));
                var fMeta = t.Strofy ? Ui.Mono(11f) : Ui.Font(12f);
                Ui.DrawText(g, _formatLine, fMeta, t.Text3, new RectangleF(tx, y + Ui.P(16), tw, Ui.P(20)), Ui.SfLeft);
            }
            else
            {
                int pad = Ui.P(24);
                int coverSize = Math.Min(W - 2 * pad, (int)(H * 0.42f));
                coverSize = Math.Min(coverSize, Ui.P(250));
                if (coverSize < Ui.P(80)) coverSize = Math.Max(Ui.P(64), H - Ui.P(150));
                var coverRect = new RectangleF((W - coverSize) / 2f, pad, coverSize, coverSize);
                DrawCover(g, t, coverRect, Ui.Pf(t.Strofy ? 10 : 12), _cover, _title, false);
                float y = coverRect.Bottom + Ui.P(18);
                var fTitle = Ui.Font(19f, FontStyle.Bold);
                    Ui.DrawText(g, _title, fTitle, t.Text, new RectangleF(pad, y, W - 2 * pad, Ui.P(30)), Ui.SfCenter);
                y += Ui.P(34);
                if (!string.IsNullOrEmpty(_artist))
                {
                    var fArtist = Ui.Font(14f);
                        Ui.DrawText(g, _artist, fArtist, t.Text2, new RectangleF(pad, y, W - 2 * pad, Ui.P(24)), Ui.SfCenter);
                }
                y += Ui.P(28);
                if (!string.IsNullOrEmpty(_albumLine))
                {
                    var fAlbum = Ui.Font(12.5f);
                        Ui.DrawText(g, _albumLine, fAlbum, t.Text3, new RectangleF(pad, y, W - 2 * pad, Ui.P(20)), Ui.SfCenter);
                }
            }
        }

        /// <summary>Rounded cover with placeholder when no artwork is available.</summary>
        public static void DrawCover(Graphics g, Theme t, RectangleF r, float radius, Bitmap cover, string title, bool small)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Ui.Round(r, radius))
            {
                g.SetClip(path, CombineMode.Intersect);
                if (cover != null)
                {
                    using (var ia = new ImageAttributes())
                    {
                        ia.SetWrapMode(WrapMode.TileFlipXY);
                        float scale = Math.Max(r.Width / cover.Width, r.Height / cover.Height);
                        float dw = cover.Width * scale, dh = cover.Height * scale;
                        var dest = new RectangleF(r.X + (r.Width - dw) / 2f, r.Y + (r.Height - dh) / 2f, dw, dh);
                        g.DrawImage(cover, Rectangle.Round(dest), 0, 0, cover.Width, cover.Height, GraphicsUnit.Pixel, ia);
                    }
                    // subtle bottom shade so that cover sits on the background
                    using (var pen = new Pen(Ui.WithAlpha(Color.Black, 46), 1f)) g.DrawRectangle(pen, r.X, r.Y, r.Width, r.Height);
                }
                else
                {
                    using (var b = new SolidBrush(t.SurfaceHi)) g.FillRectangle(b, r);
                    // typographic monogram placeholder
                    string letter = FirstLetter(title);
                    if (small && cover == null)
                    {
                        Ico.Draw(g, letter.Length > 0 ? Ico.MusicNote : Ico.MusicNote, t.Text3, r.X + r.Width / 2f, r.Y + r.Height / 2f, r.Height * 0.46f);
                    }
                    else
                    {
                        // concentric hairline + big letter
                        using (var pen = new Pen(Ui.WithAlpha(t.Border, 220), Math.Max(1f, Ui.Pf(1f))))
                            g.DrawEllipse(pen, r.X + r.Width * 0.16f, r.Y + r.Height * 0.16f, r.Width * 0.68f, r.Height * 0.68f);
                        if (letter.Length > 0)
                        {
                            var f = Ui.Font(r.Height * 0.34f / Ui.Scale, FontStyle.Bold);
                            g.DrawString(letter, f, Ui.Brush(Ui.Blend(t.Text2, t.SurfaceHi, 0.35f)), r.X + r.Width / 2f, r.Y + r.Height / 2f - r.Height * 0.01f, Ui.SfCenter);
                        }
                        else Ico.Draw(g, Ico.MusicNote, t.Text3, r.X + r.Width / 2f, r.Y + r.Height / 2f, r.Height * 0.34f);
                    }
                }
            }
            g.Restore(state);
            using (var pen = new Pen(Ui.WithAlpha(t.Dark ? Color.White : Color.Black, t.Dark ? 16 : 14), Math.Max(1f, Ui.Pf(1f))))
            using (var path = Ui.Round(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1), radius))
                g.DrawPath(pen, path);
        }

        private static string FirstLetter(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return "";
            foreach (char c in s.Trim()) if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
            return "";
        }
    }

    /// <summary>Loading and error states with clear actions.</summary>
    internal sealed class StatusScreen : Control
    {
        public enum Kind { None, Loading, Error }

        private readonly MainForm _main;
        public Kind Current { get; private set; }
        private string _title = "", _message = "", _hint = "";
        private bool _canCancel, _canRetry, _canDetails, _canDismiss;
        public readonly ButtonEx BtnPrimary, BtnSecondary;
        public readonly LinkEx BtnDismiss;
        private readonly Timer _anim;
        private float _angle;
        private bool _isCancel;      // primary = cancel (loading)

        public StatusScreen(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current.Bg;
            TabStop = false;
            BtnPrimary = new ButtonEx { Text = "Отмена", Primary = true, Visible = false };
            BtnSecondary = new ButtonEx { Text = "Подробности", Visible = false };
            BtnDismiss = new LinkEx { Text = "Закрыть", Visible = false };
            BtnPrimary.Click += (s, e) => { if (_isCancel) _main.ActCancelResolve(); else _main.ActRetry(); };
            BtnSecondary.Click += (s, e) => _main.ActShowDetails();
            BtnDismiss.Click += (s, e) => _main.ActDismissError();
            Controls.Add(BtnPrimary); Controls.Add(BtnSecondary); Controls.Add(BtnDismiss);
            // The spinner timer only runs while a loading state is actually on screen.
            _anim = new Timer { Interval = 30 };
            _anim.Tick += (s, e) =>
            {
                if (!Visible || Current != Kind.Loading || !_main.AnimationsEnabled) { _anim.Stop(); return; }
                _angle = (_angle + 9f) % 360f;
                Invalidate();
            };
        }

        private void StartAnim() { if (_main.AnimationsEnabled && !_anim.Enabled) _anim.Start(); }

        public void ApplyTheme() { BackColor = Theme.Current.Bg; Invalidate(); }

        public void ShowLoading(string title, string message, bool cancelable)
        {
            Current = Kind.Loading;
            _title = title; _message = message ?? ""; _hint = "";
            _isCancel = cancelable; _canCancel = cancelable; _canRetry = false; _canDetails = false; _canDismiss = false;
            BtnPrimary.Text = "Отмена"; BtnPrimary.Primary = false;
            Relayout();
            Invalidate();
            if (Visible) StartAnim();
            if (Visible && Focused) BtnPrimary.Focus();
        }

        public void ShowError(string title, string message, string hint, bool canRetry, bool canDetails, bool canDismiss = true)
        {
            Current = Kind.Error;
            _title = title; _message = message ?? ""; _hint = hint ?? "";
            _isCancel = false; _canCancel = false; _canRetry = canRetry; _canDetails = canDetails; _canDismiss = canDismiss;
            BtnPrimary.Text = "Повторить"; BtnPrimary.Primary = true;
            if (_anim.Enabled) _anim.Stop();
            Relayout();
            Invalidate();
            if (Visible && _canRetry) BtnPrimary.Focus();
        }

        public void Clear() { Current = Kind.None; if (_anim.Enabled) _anim.Stop(); Invalidate(); }

        public void RelayoutPublic() { Relayout(); Invalidate(); }

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (Visible) { Relayout(); if (Current == Kind.Loading) StartAnim(); } else if (_anim.Enabled) _anim.Stop(); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            base.WndProc(ref m);
        }

        private RectangleF _column;

        private void Relayout()
        {
            if (Width <= 0) return;
            int cw = Math.Min(Width - Ui.P(48), Ui.P(480));
            if (cw < Ui.P(200)) cw = Math.Max(Ui.P(120), Width - Ui.P(24));
            int cx = (Width - cw) / 2;
            // vertical layout: icon 56, title 32, message (up to 2 lines 40), hint 36, buttons 40
            int total = Ui.P(64) + Ui.P(14) + Ui.P(30) + Ui.P(44) + Ui.P(40) + (_canDismiss ? Ui.P(30) : 0);
            int y = Math.Max(Ui.P(20), (Height - total) / 2 - Ui.P(10));
            _iconRect = new RectangleF(Width / 2f - Ui.P(28), y, Ui.P(56), Ui.P(56));
            y += Ui.P(56) + Ui.P(14);
            _titleRect = new RectangleF(cx, y, cw, Ui.P(30));
            y += Ui.P(32);
            _messageRect = new RectangleF(cx, y, cw, Ui.P(66));
            y += Ui.P(74);
            _hintRect = new RectangleF(cx, y, cw, Ui.P(36));
            y += Ui.P(46);

            // Buttons row
            bool b1 = Current == Kind.Loading ? _canCancel : _canRetry;
            bool b2 = Current == Kind.Error && _canDetails;
            BtnPrimary.Visible = b1;
            BtnSecondary.Visible = b2;
            int bw = Ui.P(150), bh = Ui.P(38), gap = Ui.P(10);
            int count = (b1 ? 1 : 0) + (b2 ? 1 : 0);
            int rowW = count * bw + Math.Max(0, count - 1) * gap;
            int bx = (Width - rowW) / 2;
            if (b1) { BtnPrimary.SetBounds(bx, y, bw, bh); bx += bw + gap; }
            if (b2) { BtnSecondary.SetBounds(bx, y, bw, bh); }
            y += bh + Ui.P(8);
            BtnDismiss.Visible = Current == Kind.Error && _canDismiss;
            if (BtnDismiss.Visible) BtnDismiss.SetBounds((Width - Ui.P(90)) / 2, y, Ui.P(90), Ui.P(24));
            _column = new RectangleF(cx, 0, cw, Height);
        }

        private RectangleF _iconRect, _titleRect, _messageRect, _hintRect;
        private static readonly StringFormat SfWrapCenter = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord };

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            g.Clear(t.Bg);
            if (Current == Kind.None) return;
            if (_column.Width <= 0) Relayout();

            if (Current == Kind.Loading)
            {
                // spinner ring
                float cx = _iconRect.X + _iconRect.Width / 2f, cy = _iconRect.Y + _iconRect.Height / 2f;
                float r = _iconRect.Width * 0.36f;
                using (var pen = new Pen(Ui.WithAlpha(t.Text3, 70), Ui.Pf(3f))) g.DrawEllipse(pen, cx - r, cy - r, r * 2, r * 2);
                using (var pen = new Pen(t.Accent, Ui.Pf(3f)) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                    g.DrawArc(pen, cx - r, cy - r, r * 2, r * 2, _main.AnimationsEnabled ? _angle : 0f, 100f);
            }
            else
            {
                float cx = _iconRect.X + _iconRect.Width / 2f, cy = _iconRect.Y + _iconRect.Height / 2f;
                using (var b = new SolidBrush(Ui.WithAlpha(t.Error, 34))) g.FillEllipse(b, _iconRect.X, _iconRect.Y, _iconRect.Width, _iconRect.Height);
                Ico.Draw(g, Ico.ErrorOutline, t.Error, cx, cy, Ui.Pf(30));
            }

            var f = Ui.Font(17.5f, FontStyle.Bold);
                Ui.DrawText(g, _title, f, t.Text, _titleRect, Ui.SfCenter);

            if (!string.IsNullOrEmpty(_message))
            {
                var fMsg = Ui.Font(13.5f);
                g.DrawString(_message, fMsg, Ui.Brush(t.Text2), _messageRect, SfWrapCenter);
            }
            if (!string.IsNullOrEmpty(_hint))
            {
                var fHint = Ui.Font(12.5f);
                g.DrawString(_hint, fHint, Ui.Brush(t.Text3), _hintRect, SfWrapCenter);
            }
        }
    }
}
