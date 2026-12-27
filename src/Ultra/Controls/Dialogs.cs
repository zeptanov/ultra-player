using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Ultra.Native;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Base for custom borderless dialogs (rounded, themed, draggable by header).</summary>
    internal abstract class DialogForm : Form
    {
        protected readonly MainForm Main;
        protected readonly string TitleText;
        protected readonly IconButton BtnClose;
        private bool _layoutEnabled;

        protected DialogForm(MainForm main, string title, int width, int height)
        {
            Main = main;
            TitleText = title;
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current.Surface;
            BtnClose = new IconButton { Glyph = Ico.Close, GlyphSize = 20f, ShowThemeAccent = true, Tooltip = "Закрыть (Esc)", TabStop = false };
            BtnClose.Click += (s, e) => OnEscape();
            Controls.Add(BtnClose);
            ClientSize = new Size(width, height);
        }

        /// <summary>Subclasses call this after their fields are created: turns on relayout on resize and lays out once.</summary>
        protected void FinishLayout()
        {
            _layoutEnabled = true;
            Relayout();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80;        // WS_EX_TOOLWINDOW
                cp.ClassStyle |= 0x20000;  // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                int pref = 2;
                NativeMethods.DwmSetWindowAttribute(Handle, 33, ref pref, 4); // DWMWA_WINDOW_CORNER_PREFERENCE = ROUND
            }
            catch { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Recenter();
            ApplyRegion();
        }

        protected void Recenter()
        {
            var owner = Owner ?? Main;
            if (owner != null && owner.Visible)
            {
                var r = owner.RectangleToScreen(owner is Form f ? f.ClientRectangle : owner.ClientRectangle);
                int x = r.Left + (r.Width - Width) / 2;
                int y = r.Top + (r.Height - Height) / 2;
                var scr = Screen.FromRectangle(r).WorkingArea;
                x = Math.Max(scr.Left, Math.Min(scr.Right - Width, x));
                y = Math.Max(scr.Top, Math.Min(scr.Bottom - Height, y));
                Location = new Point(x, y);
            }
            else CenterToScreen();
        }

        protected void ApplyRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            try
            {
                float rad = Ui.Pf(Theme.Current != null && Theme.Current.Strofy ? 10 : 14);
                using (var p = Ui.Round(new RectangleF(0, 0, Width, Height), rad))
                    Region = new Region(p);
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyRegion();
            if (BtnClose != null) BtnClose.SetBounds(Width - Ui.P(46), Ui.P(12), Ui.P(32), Ui.P(32));
            // Not calling Relayout() here: during handle creation ClientSize can be transiently out of
            // sync with Width, and a Relayout that sets ClientSize from it shrinks the dialog by 16 px
            // on every resize (560 → 20). Subclasses call Relayout() explicitly on their own events.
        }

        protected virtual void Relayout() { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            float rad = Ui.Pf(t.Strofy ? 10 : 14);
            Ui.FillRound(g, t.Surface, new RectangleF(0, 0, Width, Height), rad);
            using (var pen = new Pen(t.Strofy ? t.Border : t.BorderStrong, 1f))
            using (var p = Ui.Round(new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), rad))
                g.DrawPath(pen, p);
            var f = Ui.Font(15.5f, FontStyle.Bold);
            Ui.DrawText(g, TitleText, f, t.Text, new RectangleF(Ui.P(24), Ui.P(10), Width - Ui.P(80), Ui.P(36)), Ui.SfLeft);
            OnPaintBody(g, t);
        }

        protected virtual void OnPaintBody(Graphics g, Theme t) { }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.Y < Ui.P(52) && !(e.Clicks >= 2))
            {
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.WM_NCLBUTTONDOWN, (IntPtr)NativeMethods.HTCAPTION, IntPtr.Zero);
            }
            base.OnMouseDown(e);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape) { OnEscape(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected virtual void OnEscape() { DialogResult = DialogResult.Cancel; Close(); }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
        }
    }

    /// <summary>Rounded container that hosts a borderless native TextBox (keeps text editing, paste and IME native).</summary>
    internal sealed class InputBox : Control
    {
        public readonly TextBox Box;
        public string Cue = "";
        private bool _focus;

        public InputBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Box = new TextBox { BorderStyle = BorderStyle.None, Font = Ui.Font(14f), MaxLength = 4096 };
            Controls.Add(Box);
            Box.GotFocus += (s, e) => { _focus = true; Invalidate(); };
            Box.LostFocus += (s, e) => { _focus = false; Invalidate(); };
            Box.HandleCreated += (s, e) => ApplyCue();
        }

        public void ApplyCue()
        {
            if (!Box.IsHandleCreated) return;
            try { NativeMethods.SendMessageStr(Box.Handle, 0x1501, (IntPtr)1, Cue ?? ""); } catch { }
        }

        public void ApplyTheme()
        {
            var t = Theme.Current;
            Box.BackColor = t.Strofy ? t.Bg : t.SurfaceHi;
            Box.ForeColor = t.Text;
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int px = Ui.P(14), py = Math.Max(Ui.P(8), (Height - Box.PreferredHeight) / 2);
            Box.SetBounds(px, py, Math.Max(10, Width - 2 * px), Box.PreferredHeight);
        }

        protected override void OnMouseDown(MouseEventArgs e) { Box.Focus(); base.OnMouseDown(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            if (t.Strofy)
            {
                // Minimal outlined field: transparent canvas fill, 1px line border, ink border on focus.
                Ui.FillRound(g, t.Bg, new RectangleF(0, 0, Width, Height), Ui.Pf(8));
                Ui.StrokeRound(g, _focus ? t.Text : t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(8), _focus ? Math.Max(1.2f, Ui.Pf(1.2f)) : 1f);
                return;
            }
            Ui.FillRound(g, t.SurfaceHi, new RectangleF(0, 0, Width, Height), Ui.Pf(8));
            Ui.StrokeRound(g, _focus ? t.Accent : t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(8), _focus ? 1.8f : 1f);
        }
    }

    /// <summary>"Открыть ссылку": input, busy/progress, error with details, cancel.</summary>
    internal sealed class UrlDialog : DialogForm
    {
        public enum State { Input, Busy, Error }
        public State CurrentState { get; private set; } = State.Input;

        private readonly Label _lblSub, _lblHint;
        private readonly InputBox _input;
        private readonly ButtonEx _btnOpen, _btnCancel, _btnDetails;
        private readonly LinkEx _lnkPaste;
        private readonly Label _lblError, _lblErrorHint;
        private readonly Timer _marquee;
        private float _marqueePos;
        private string _busyText = "";
        private int _progress = -1; // -1 indeterminate
        private string _log = "";
        private int _errY, _errH;

        public string LogText => _log;
        public string UrlText => _input.Box.Text;
        public event Action<string> Submitted;
        public event Action CancelRequested;

        public UrlDialog(MainForm main, string prefill) : base(main, "Открыть ссылку", 0, 0)
        {
            var t = Theme.Current;
            int w = Ui.P(560);
            ClientSize = new Size(w, Ui.P(300));

            _lblSub = new Label { AutoSize = false, BackColor = Color.Transparent, ForeColor = t.Text2, Font = Ui.Font(13f), UseMnemonic = false, Text = "Вставьте ссылку на видео или аудио. Ultra получит поток и запустит воспроизведение." };
            Controls.Add(_lblSub);

            _input = new InputBox { Cue = "https://…" };
            _input.ApplyTheme();
            _input.Box.Text = prefill ?? "";
            Controls.Add(_input);
            _input.Box.HandleCreated += (s, e) => { _input.ApplyCue(); };
            _input.Box.TextChanged += (s, e) => { if (CurrentState == State.Error) { CurrentState = State.Input; Relayout(); Invalidate(); } };
            _input.Box.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; TriggerSubmit(); }
            };

            _lnkPaste = new LinkEx { Text = "Вставить из буфера" };
            _lnkPaste.Click += (s, e) =>
            {
                try
                {
                    if (Clipboard.ContainsText()) { _input.Box.Text = Clipboard.GetText().Trim(); _input.Box.SelectionStart = _input.Box.TextLength; _input.Box.Focus(); }
                }
                catch { }
            };
            Controls.Add(_lnkPaste);

            _lblHint = new Label { AutoSize = false, BackColor = Color.Transparent, ForeColor = t.Text3, Font = Ui.Font(11.5f), UseMnemonic = false, Text = "Поддерживаются сайты, с которыми работает yt-dlp, и прямые ссылки на видеофайлы." };
            Controls.Add(_lblHint);

            _btnOpen = new ButtonEx { Text = "Открыть", Primary = true, TextSize = 14f, Glyph = Ico.Play };
            _btnOpen.Click += (s, e) => TriggerSubmit();
            Controls.Add(_btnOpen);

            _btnCancel = new ButtonEx { Text = "Отмена", TextSize = 14f };
            _btnCancel.Click += (s, e) =>
            {
                if (CurrentState == State.Busy) CancelRequested?.Invoke();
                else OnEscape();
            };
            Controls.Add(_btnCancel);

            _lblError = new Label { AutoSize = false, BackColor = Color.Transparent, ForeColor = t.Error, Font = Ui.Font(13f, FontStyle.Bold), UseMnemonic = false, Visible = false };
            Controls.Add(_lblError);
            _lblErrorHint = new Label { AutoSize = false, BackColor = Color.Transparent, ForeColor = t.Text2, Font = Ui.Font(12.5f), UseMnemonic = false, Visible = false };
            Controls.Add(_lblErrorHint);
            _btnDetails = new ButtonEx { Text = "Подробности", TextSize = 12.5f, Visible = false, Glyph = Ico.Article };
            _btnDetails.Click += (s, e) => { if (!string.IsNullOrEmpty(_log)) main.ShowLogDialog("Подробности", _log); };
            Controls.Add(_btnDetails);

            // Marquee only ticks while an indeterminate progress is actually visible.
            _marquee = new Timer { Interval = 30 };
            _marquee.Tick += (s, e) =>
            {
                if (!Visible || CurrentState != State.Busy || _progress >= 0) { _marquee.Stop(); return; }
                _marqueePos += 0.025f; if (_marqueePos > 1f) _marqueePos = 0f;
                Invalidate();
            };

            BtnClose.SendToBack();
            FinishLayout();
            _input.Box.Focus();
            _input.Box.SelectAll();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _input.Box.Focus();
        }

        public void TriggerSubmit()
        {
            if (CurrentState == State.Busy) return;
            Submitted?.Invoke(_input.Box.Text ?? "");
        }

        public void FocusInput() { _input.Box.Focus(); _input.Box.SelectAll(); }

        public void SetBusy(string text, int percent = -1)
        {
            CurrentState = State.Busy; _busyText = text ?? ""; _progress = percent; _log = "";
            Relayout(); Invalidate();
            if (_progress < 0 && Visible && !_marquee.Enabled) _marquee.Start();
        }

        public void SetProgress(string text, int percent)
        {
            _busyText = text ?? ""; _progress = percent;
            if (CurrentState != State.Busy) { SetBusy(text, percent); return; }
            if (_progress >= 0 && _marquee.Enabled) _marquee.Stop();
            Invalidate();
        }

        public void SetError(string message, string hint, string log)
        {
            CurrentState = State.Error; _log = log ?? "";
            _lblError.Text = message ?? "Не удалось открыть ссылку.";
            _lblErrorHint.Text = hint ?? "";
            _lblError.Visible = true; _lblErrorHint.Visible = !string.IsNullOrEmpty(hint); _btnDetails.Visible = _log.Length > 0;
            _btnOpen.SetText("Повторить");
            if (_marquee.Enabled) _marquee.Stop();
            Relayout(); Invalidate();
            _input.Box.Focus(); _input.Box.SelectAll();
        }

        public void ResetToInput(string prefill = null)
        {
            CurrentState = State.Input; _log = ""; _busyText = ""; _progress = -1;
            if (_marquee.Enabled) _marquee.Stop();
            _lblError.Visible = false; _lblErrorHint.Visible = false; _btnDetails.Visible = false;
            _btnOpen.SetText("Открыть");
            if (prefill != null) _input.Box.Text = prefill;
            Relayout(); Invalidate();
            _input.Box.Focus();
        }

        protected override void OnEscape()
        {
            if (CurrentState == State.Busy) { CancelRequested?.Invoke(); return; }
            base.OnEscape();
        }

        protected override void OnPaintBody(Graphics g, Theme t)
        {
            if (CurrentState != State.Busy) return;
            // Busy indicator: progress bar + text
            var bar = new RectangleF(Ui.P(24), _busyBarY, Width - Ui.P(48), Ui.P(6));
            Ui.FillRound(g, t.SurfaceHi2, bar, Ui.Pf(3));
            float w = bar.Width;
            if (_progress >= 0)
            {
                float fw = Math.Max(Ui.Pf(8), w * Math.Max(0, Math.Min(100, _progress)) / 100f);
                Ui.FillRound(g, t.Accent, new RectangleF(bar.X, bar.Y, fw, bar.Height), Ui.Pf(3));
            }
            else
            {
                float seg = Math.Max(Ui.Pf(40), w * 0.28f);
                float travel = w + seg;
                float x = bar.X - seg + travel * _marqueePos;
                var saved = g.Save();
                using (var clip = Ui.Round(bar, Ui.Pf(3))) g.SetClip(clip, CombineMode.Intersect);
                Ui.FillRound(g, t.Accent, new RectangleF(x, bar.Y, seg, bar.Height), Ui.Pf(3));
                g.Restore(saved);
            }
        }

        private int _busyBarY;

        protected override void Relayout()
        {
            int W = Width;
            if (W <= 0) return;
            int pad = Ui.P(24);
            int cw = W - 2 * pad;
            int y = Ui.P(56);
            _lblSub.SetBounds(pad, y, cw, Ui.P(40));
            y += Ui.P(42);
            int h;
            if (CurrentState == State.Busy)
            {
                _input.Visible = false; _lnkPaste.Visible = false; _lblHint.Visible = false; _btnOpen.Visible = false;
                _lblError.Visible = false; _lblErrorHint.Visible = false; _btnDetails.Visible = false;
                y += Ui.P(18);
                _busyBarY = y; y += Ui.P(6) + Ui.P(16);
                _busyTextY = y; y += Ui.P(26) + Ui.P(20);
                _btnCancel.Visible = true; _btnCancel.SetText("Отмена");
                _btnCancel.SetBounds(W - pad - Ui.P(124), y, Ui.P(124), Ui.P(40));
                y += Ui.P(40) + pad;
                h = y;
                SetClientHeight(h);
                OldBusyText = _busyText;
                Invalidate();
                return;
            }
            _input.Visible = true; _lnkPaste.Visible = true; _lblHint.Visible = true; _btnOpen.Visible = true;
            _input.SetBounds(pad, y, cw, Ui.P(46));
            y += Ui.P(46) + Ui.P(6);
            _lnkPaste.SetBounds(pad, y, Ui.P(160), Ui.P(22));
            y += Ui.P(26);
            _lblHint.SetBounds(pad, y, cw, Ui.P(34));
            y += Ui.P(38);
            if (CurrentState == State.Error)
            {
                int eh = Ui.P(24);
                _lblError.SetBounds(pad, y, cw, eh);
                y += eh + Ui.P(4);
                _lblErrorHint.SetBounds(pad, y, cw, Ui.P(36));
                y += Ui.P(38);
                if (_btnDetails.Visible) { _btnDetails.SetBounds(pad, y, Ui.P(150), Ui.P(32)); y += Ui.P(38); }
                else y += Ui.P(4);
                y += Ui.P(4);
            }
            _btnOpen.Visible = true;
            _btnCancel.Visible = true; _btnCancel.SetText("Отмена");
            _btnCancel.SetBounds(W - pad - Ui.P(116) - Ui.P(136) - Ui.P(8), y, Ui.P(116), Ui.P(40));
            _btnOpen.SetBounds(W - pad - Ui.P(136), y, Ui.P(136), Ui.P(40));
            y += Ui.P(40) + pad;
            SetClientHeight(y);
        }

        public string OldBusyText = "";
        private int _busyTextY;

        private void SetClientHeight(int h)
        {
            if (ClientSize.Height == h) return;
            ClientSize = new Size(ClientSize.Width, h);
            if (Visible) Recenter();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (CurrentState == State.Busy)
            {
                var fBusy = Ui.Font(14f, FontStyle.Bold);
                Ui.DrawText(e.Graphics, _busyText, fBusy, Theme.Current.Text, new RectangleF(Ui.P(24), _busyTextY, Width - Ui.P(48), Ui.P(26)), Ui.SfLeft);
                if (_progress >= 0)
                {
                    var fPct = Ui.Font(12f);
                    Ui.DrawText(e.Graphics, _progress + "%", fPct, Theme.Current.Text3, new RectangleF(Ui.P(24), _busyTextY, Width - Ui.P(48), Ui.P(26)), Ui.SfRight);
                }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _marquee.Stop();
            base.OnFormClosed(e);
        }
    }

    /// <summary>Scrollable key/value body used by the info dialog.</summary>
    internal sealed class InfoBody : Control
    {
        private readonly List<KeyValuePair<string, string>> _rows;
        private readonly int _rowGap = Ui.P(14);
        private readonly int _keyW = Ui.P(160);
        private readonly int _pad = Ui.P(4);
        private int _scroll;
        private int _contentH;
        private int _measuredW = -1, _measuredH = -1;
        private readonly List<int> _heights = new List<int>();
        private readonly List<string> _wrappedValues = new List<string>();
        private static readonly StringFormat Sk = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        private static readonly StringFormat Sv = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Near, Trimming = StringTrimming.EllipsisWord };

        public InfoBody(List<KeyValuePair<string, string>> rows)
        {
            _rows = rows;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current.Surface;
        }

        private void Measure()
        {
            if (_measuredW == Width && _measuredH == Height && _heights.Count == _rows.Count) return;
            _measuredW = Width; _measuredH = Height;
            _heights.Clear();
            _wrappedValues.Clear();
            var fv = Ui.Font(13.5f);
            using (var g = Graphics.FromHwnd(IntPtr.Zero))
            {
                float maxTextW = Math.Max(40, Width - _keyW - _pad * 2 - (Overflow ? Ui.P(10) : 0));
                foreach (var r in _rows)
                {
                    var sz = g.MeasureString(r.Value ?? "", fv, (int)maxTextW, Ui.SfWrap);
                    int h = (int)Math.Ceiling(sz.Height) + _rowGap;
                    _heights.Add(h);
                    _wrappedValues.Add(r.Value ?? "");
                }
            }
            int total = 0;
            foreach (var h in _heights) total += h;
            _contentH = total + _pad * 2;
            bool newOverflow = _contentH > Height;
            if (newOverflow != Overflow) { Overflow = newOverflow; _measuredW = -1; Measure(); return; }
            MaxScroll = Math.Max(0, _contentH - Height);
            if (_scroll > MaxScroll) _scroll = MaxScroll;
        }

        public bool Overflow { get; private set; }
        public int MaxScroll { get; private set; }
        public int ContentHeight => _contentH;

        protected override void OnResize(EventArgs e) { base.OnResize(e); _measuredW = -1; Measure(); }
        private double _wheelAcc;

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            _wheelAcc += e.Delta / 120.0 * Ui.P(48);
            int d = (int)Math.Truncate(_wheelAcc);
            if (d != 0)
            {
                _wheelAcc -= d;
                int ns = Math.Max(0, Math.Min(MaxScroll, _scroll - d));
                if (ns != _scroll) { _scroll = ns; Invalidate(); }
            }
            var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            g.Clear(t.Surface);
            Measure();
            int y = _pad - _scroll;
            var fk = Ui.Font(12.5f);
            var fv = Ui.Font(13.5f);
            var bk = Ui.Brush(t.Text3);
            var bv = Ui.Brush(t.Text);
            {
                for (int i = 0; i < _rows.Count; i++)
                {
                    int h = _heights[i];
                    if (y + h >= 0 && y <= Height)
                    {
                        g.DrawString(_rows[i].Key, fk, bk, new RectangleF(_pad, y, _keyW - Ui.P(12), Ui.P(24)), Sk);
                        g.DrawString(_wrappedValues[i], fv, bv, new RectangleF(_pad + _keyW, y, Width - _keyW - _pad * 2 - (Overflow ? Ui.P(10) : 0), h), Sv);
                    }
                    y += h;
                }
            }
            if (Overflow)
            {
                int trackX = Width - Ui.P(6);
                Ui.FillRound(g, t.SurfaceHi2, new RectangleF(trackX, 2, Ui.P(4), Height - 4), Ui.Pf(2));
                float ratio = (float)Height / _contentH;
                float th = Math.Max(Ui.P(24), Height * ratio);
                float ty = 2 + (Height - 4 - th) * (_scroll / (float)Math.Max(1, MaxScroll));
                Ui.FillRound(g, t.Text3, new RectangleF(trackX, ty, Ui.P(4), th), Ui.Pf(2));
            }
        }
    }

    /// <summary>Key/value information dialog used for media info and shortcuts reference.</summary>
    internal sealed class InfoDialog : DialogForm
    {
        private readonly InfoBody _body;
        private readonly ButtonEx _btnCopy, _btnClose;
        private readonly List<KeyValuePair<string, string>> _rows;
        private readonly Timer _copyTimer;

        public InfoDialog(MainForm main, string title, List<KeyValuePair<string, string>> rows) : base(main, title, Ui.P(600), Ui.P(480))
        {
            _rows = rows;
            var t = Theme.Current;
            _body = new InfoBody(rows) { BackColor = t.Surface };
            Controls.Add(_body);
            _btnCopy = new ButtonEx { Text = "Копировать", Glyph = Ico.Article, TextSize = 13f };
            _btnClose = new ButtonEx { Text = "Закрыть", Primary = true, TextSize = 13f };
            _btnCopy.Click += (s, e) =>
            {
                try
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var r in rows) sb.AppendLine(r.Key + ": " + r.Value);
                    Clipboard.SetText(sb.ToString());
                    _btnCopy.SetText("Скопировано");
                    _copyTimer.Stop(); _copyTimer.Start();
                }
                catch { }
            };
            _btnClose.Click += (s, e) => OnEscape();
            Controls.Add(_btnCopy); Controls.Add(_btnClose);
            _copyTimer = new Timer { Interval = 1600 };
            _copyTimer.Tick += (s, e) => { _copyTimer.Stop(); _btnCopy.SetText("Копировать"); };
            FinishLayout();
        }

        protected override void Relayout()
        {
            int W = Width, H = Height;
            if (W <= 0) return;
            int pad = Ui.P(24);
            int btnH = Ui.P(38);
            int bodyTop = Ui.P(56);
            int bodyH = H - bodyTop - btnH - Ui.P(16) - pad;
            _body.SetBounds(pad, bodyTop, W - 2 * pad, Math.Max(Ui.P(60), bodyH));
            _btnClose.SetBounds(W - pad - Ui.P(120), H - pad - btnH, Ui.P(120), btnH);
            _btnCopy.SetBounds(W - pad - Ui.P(120) - Ui.P(10) - Ui.P(140), H - pad - btnH, Ui.P(140), btnH);
        }

        public void FitToContent(int maxHeight)
        {
            int bodyH = _body.ContentHeight;
            if (bodyH > 0)
            {
                int h = Ui.P(56) + bodyH + Ui.P(16) + Ui.P(38) + Ui.P(24) + Ui.P(8);
                h = Math.Max(Ui.P(190), Math.Min(maxHeight, h));
                if (ClientSize.Height != h) { ClientSize = new Size(ClientSize.Width, h); if (Visible) Recenter(); }
            }
            Relayout();
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { _copyTimer?.Stop(); base.OnFormClosed(e); }
    }

    /// <summary>Scrollable monospace log dialog with copy.</summary>
    internal sealed class LogDialog : DialogForm
    {
        private readonly TextBox _tb;
        private readonly ButtonEx _btnCopy, _btnClose;
        private readonly Timer _copyTimer;

        public LogDialog(MainForm main, string title, string text) : base(main, title, Ui.P(720), Ui.P(540))
        {
            var t = Theme.Current;
            _tb = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false, BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 11f * Ui.Scale / 0.75f > 0 ? 11.5f * Ui.Scale : 11.5f * Ui.Scale, GraphicsUnit.Pixel),
                BackColor = t.SurfaceHi, ForeColor = t.Text, Text = text ?? ""
            };
            Controls.Add(_tb);
            _btnCopy = new ButtonEx { Text = "Копировать", Glyph = Ico.Article, TextSize = 13f };
            _btnClose = new ButtonEx { Text = "Закрыть", Primary = true, TextSize = 13f };
            _btnCopy.Click += (s, e) =>
            {
                try { Clipboard.SetText(_tb.Text ?? ""); _btnCopy.SetText("Скопировано"); _copyTimer.Stop(); _copyTimer.Start(); } catch { }
            };
            _btnClose.Click += (s, e) => OnEscape();
            Controls.Add(_btnCopy); Controls.Add(_btnClose);
            _copyTimer = new Timer { Interval = 1600 };
            _copyTimer.Tick += (s, e) => { _copyTimer.Stop(); _btnCopy.SetText("Копировать"); };
            FinishLayout();
        }

        protected override void Relayout()
        {
            int W = Width, H = Height;
            if (W <= 0) return;
            int pad = Ui.P(24), btnH = Ui.P(38);
            _tb.SetBounds(pad, Ui.P(56), W - 2 * pad, Math.Max(Ui.P(80), H - Ui.P(56) - btnH - Ui.P(16) - pad));
            _btnClose.SetBounds(W - pad - Ui.P(120), H - pad - btnH, Ui.P(120), btnH);
            _btnCopy.SetBounds(W - pad - Ui.P(120) - Ui.P(10) - Ui.P(140), H - pad - btnH, Ui.P(140), btnH);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.C) && _tb.Focused) return base.ProcessCmdKey(ref msg, keyData);
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosed(FormClosedEventArgs e) { _copyTimer?.Stop(); base.OnFormClosed(e); }
    }
}
