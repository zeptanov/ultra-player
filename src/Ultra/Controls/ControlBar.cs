using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Native;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Overlay / compact audio control bar. Overlay variant uses translucent dark surface on video;
    /// audio variant uses theme surface and shows album art, title/artist, playlist and repeat/shuffle.</summary>
    internal sealed class ControlBar : Control
    {
        private readonly MainForm _main;
        public Slider Seek;
        public Slider VolumeSlider;
        public IconButton BtnPlay, BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose;
        public ToggleChip AutoNext, AspectLock;
        public Label LblCur, LblDur;
        public bool AudioStyle;
        public bool Compact;          // narrow layout
        public bool ShowDownload, ShowShot;
        private string _layoutSig = "";
        private Color _surface = Color.FromArgb(0x10, 0x12, 0x17);
        private int _lastCurSec = -1, _lastDurSec = -1;

        public ControlBar(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = _surface;
            TabStop = false;

            LblCur = MakeLabel(false);
            LblDur = MakeLabel(true);
            Seek = new Slider { Max = 100, Value = 0, Height = Ui.P(38), DarkSurface = true, Big = true, ThumbRadius = Ui.Pf(6), TrackHeight = Ui.Pf(4), TabStop = true, TopPad = Ui.Pf(16), ShowTimeBubble = true };
            Seek.BubbleText = f =>
            {
                double dur = _main.Player != null ? _main.Player.Duration : 0;
                return dur > 0 ? Fmt.Time(f * dur) : "";
            };
            Seek.ValueChangedWhileDragging += v => _main.ActSeekDrag(v);
            Seek.ValueCommitted += v => _main.ActSeekCommit(v);
            VolumeSlider = new Slider { Max = 130, Value = 100, Height = Ui.P(18), DarkSurface = true, ThumbRadius = Ui.Pf(5), TrackHeight = Ui.Pf(3), ShowThumb = false, TabStop = true, TooltipText = "Громкость" };
            // Value stays the mpv volume (0..130); the curve only changes how a track position maps
            // to it, so the volume itself is never distorted — just the taper of the slider.
            VolumeSlider.ValueToPosFunc = v => _main.S.LogVolume ? VolumeCurve.VolumeToPosition(v) : (VolumeSlider.Max > 0 ? Math.Max(0, Math.Min(1, v / VolumeSlider.Max)) : 0);
            VolumeSlider.PosToValueFunc = f => _main.S.LogVolume ? VolumeCurve.PositionToVolume(f) : Math.Max(0, Math.Min(VolumeSlider.Max, f * VolumeSlider.Max));
            VolumeSlider.ValueChangedWhileDragging += v => _main.ActSetVolume(v, false);
            VolumeSlider.ValueCommitted += v => _main.ActSetVolume(v, true);

            BtnPlay = Make(Ico.Play, "Воспроизведение (Пробел)", () => _main.TogglePlayPause(), 30f); BtnPlay.Primary = true; BtnPlay.ShowBg = true;
            BtnPrev = Make(Ico.SkipPrevious, "Предыдущее (P)", () => _main.ActPrev(), 24f);
            BtnNext = Make(Ico.SkipNext, "Следующее (N)", () => _main.ActNext(), 24f);
            BtnBack10 = Make(Ico.Replay10, "Назад 10 с (←)", () => _main.ActSeekRel(-(_main.S != null ? _main.S.SeekStepBack : 10)), 24f);
            BtnFwd10 = Make(Ico.Forward10, "Вперёд 10 с (→)", () => _main.ActSeekRel(_main.S != null ? _main.S.SeekStepFwd : 10), 24f);
            BtnMute = Make(Ico.VolumeUp, "Звук (M)", () => _main.ActToggleMute(), 23f);
            BtnSubs = Make(Ico.Subtitles, "Субтитры (V)", () => _main.ShowSubsMenu(BtnSubs), 22f);
            BtnAudio = Make(Ico.Audiotrack, "Аудиодорожка (B)", () => _main.ShowAudioMenu(BtnAudio), 22f);
            BtnSpeed = Make(Ico.Speed, "Скорость: ×1 · клавиши [ и ]", () => _main.ShowSpeedMenu(BtnSpeed), 22f);
            BtnSpeed.Caption = "×1";
            BtnSpeed.CaptionSize = 11.5f;
            BtnMore = Make(Ico.MoreVert, "Ещё (F1)", () => _main.ShowMoreMenu(BtnMore), 22f);
            BtnFull = Make(Ico.Fullscreen, "Во весь экран (F)", () => _main.ActFullscreenToggle(), 22f);
            BtnPip = Make(Ico.PictureInPicture, "Компактное окно (Ctrl+Shift+P)", () => _main.ActCompactToggle(), 22f);
            BtnShot = Make(Ico.Camera, "Снимок кадра (Ctrl+S)", () => _main.ActScreenshot(), 22f);
            BtnList = Make(Ico.QueueMusic, "Очередь (Ctrl+L)", () => _main.TogglePlaylist(), 22f);
            BtnRepeat = Make(Ico.Repeat, "Повтор (R)", () => _main.ActCycleRepeat(), 22f);
            BtnShuffle = Make(Ico.Shuffle, "Перемешивание (S)", () => _main.ActToggleShuffle(), 22f);
            BtnDownload = Make(Ico.Download, "Скачать видео", () => _main.ActDownloadCurrent(), 22f);
            BtnQueueClose = Make(Ico.Close, "Закрыть очередь", () => _main.TogglePlaylist(false), 22f);

            AutoNext = new ToggleChip { Caption = "Автовоспроизведение следующего", Glyph = Ico.QueuePlayNext, Visible = false, TabStop = true };
            AutoNext.Changed += v =>
            {
                var s = Settings.Current;
                s.AutoPlayNext = v;
                _main.OnSettingsChanged();
                _main.Toast(v ? "Автовоспроизведение следующего включено" : "Автовоспроизведение следующего выключено");
            };
            Controls.Add(AutoNext);
            AttachTip(AutoNext, "Когда файл заканчивается, включать следующий из очереди");

            AspectLock = new ToggleChip { Caption = "Соотношение как у видео", Glyph = Ico.Aspect, Visible = false, TabStop = true };
            AspectLock.Changed += v =>
            {
                var s = Settings.Current;
                s.AspectLock = v;
                _main.OnSettingsChanged();
                _main.Toast(v ? "Окно подстраивается под соотношение сторон видео" : "Соотношение сторон окна свободное");
            };
            Controls.Add(AspectLock);
            AttachTip(AspectLock, "Точное соотношение сторон видео: окно подгоняется под кадр без чёрных полей и сохраняет пропорции при изменении размера");

            foreach (var b in new[] { BtnPlay, BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose })
            {
                Controls.Add(b);
                // Seek buttons show the configured step (the tooltip text is refreshed in RefreshButtons).
                if (b == BtnBack10 || b == BtnFwd10) AttachTip(b, null, () => b.Tooltip);
                else AttachTip(b, b.Tooltip);
            }
            Controls.Add(Seek); Controls.Add(VolumeSlider); Controls.Add(LblCur); Controls.Add(LblDur);
            // Seek shows its own time bubble on hover; a second tooltip would overlap it.
            AttachTip(VolumeSlider, null, () => "Громкость: " + (int)Math.Round(VolumeSlider.Value) + "%");
        }

        // Overlay reveal is driven by mouse movement over the video surface (VideoSurface.OnMouseMove).
        // While the cursor rests on the bar we simply keep the overlay pinned — no polling timer needed,
        // which removes the constant 8 Hz RectangleToScreen/PointToScreen churn on the UI thread.
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            if (!AudioStyle && _main != null) _main.NotifyOverlayHover(true);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!AudioStyle && _main != null) _main.NotifyOverlayHover(false);
        }

        private Label MakeLabel(bool right)
        {
            var l = new Label
            {
                AutoSize = false, BackColor = Color.FromArgb(0, 0, 0, 0), ForeColor = Color.FromArgb(0xE8, 0xEA, 0xEE),
                TextAlign = right ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft,
                Font = Ui.Font(12f), TabStop = false, Text = "0:00", UseMnemonic = false
            };
            l.MouseDoubleClick += (s, e) => { if (right) _main.ShowDurationInfo(); else _main.ShowDurationJump(); };
            l.MouseEnter += (s, e) => { if (right) TipWindow.ShowAt(_main.DurationTooltip, l.RectangleToScreen(l.ClientRectangle)); else TipWindow.ShowAt("Перейти к времени", l.RectangleToScreen(l.ClientRectangle)); };
            l.MouseLeave += (s, e) => TipWindow.HideTip();
            return l;
        }

        private IconButton Make(string glyph, string tip, Action click, float size)
        {
            var b = new IconButton
            {
                Glyph = glyph, Tooltip = tip, GlyphSize = size, ForeColorOverride = Color.FromArgb(0xE6, 0xEA, 0xF0), ShowBg = true, TabStop = true
            };
            b.Click += (s, e) => { click(); };
            return b;
        }

        private void AttachTip(Control c, string tip, Func<string> dyn = null)
        {
            c.MouseEnter += (s, e) =>
            {
                string t = dyn != null ? dyn() : tip;
                if (!string.IsNullOrEmpty(t)) TipWindow.ShowAt(t, c.RectangleToScreen(c.ClientRectangle));
            };
            c.MouseLeave += (s, e) => TipWindow.HideTip();
        }

        public void ApplyStyle()
        {
            var t = Theme.Current;
            bool light = !t.Dark;
            var all = new[] { BtnPlay, BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose };
            if (AudioStyle)
            {
                // Audio bar is always a themed surface card.
                _surface = t.Surface;
                BackColor = _surface;
                Color fg = t.Strofy ? t.Text2 : t.Text;
                foreach (var b in all)
                {
                    b.ForeColorOverride = b.Primary ? t.OnAccent : fg;
                    b.ShowThemeAccent = true;
                }
                Seek.DarkSurface = false;
                VolumeSlider.DarkSurface = false;
                LblCur.ForeColor = t.Text2; LblDur.ForeColor = t.Text2;
                AutoNext.ForeColor = t.Strofy ? t.Text2 : t.Text;
                AutoNext.Invalidate();
                AspectLock.ForeColor = t.Strofy ? t.Text2 : t.Text;
                AspectLock.Invalidate();
            }
            else if (light)
            {
                // Video overlay bar follows the light theme: surface card in the theme ink, not a dark slab.
                _surface = t.Surface;
                BackColor = _surface;
                foreach (var b in all)
                {
                    b.ForeColorOverride = b.Primary ? t.OnAccent : t.Text;
                    b.ShowThemeAccent = true;
                }
                Seek.DarkSurface = false;
                VolumeSlider.DarkSurface = false;
                LblCur.ForeColor = t.Text2; LblDur.ForeColor = t.Text2;
                AutoNext.ForeColor = t.Text;
                AutoNext.Invalidate();
                AspectLock.ForeColor = t.Text;
                AspectLock.Invalidate();
            }
            else
            {
                _surface = t.Strofy ? Color.FromArgb(0x0D, 0x0D, 0x0D) : Color.FromArgb(0x10, 0x12, 0x17);
                BackColor = _surface;
                Color fg = t.Strofy ? Color.FromArgb(0xE6, 0xEA, 0xF0) : Color.FromArgb(0xE6, 0xEA, 0xF0);
                foreach (var b in all)
                {
                    b.ForeColorOverride = b.Primary ? t.OnAccent : fg;
                    b.ShowThemeAccent = false;
                }
                Seek.DarkSurface = true;
                VolumeSlider.DarkSurface = true;
                LblCur.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xEE); LblDur.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xEE);
                AutoNext.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xEE);
                AutoNext.Invalidate();
                AspectLock.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xEE);
                AspectLock.Invalidate();
            }
            var tf = t.Strofy ? Ui.Mono(11.5f) : Ui.Font(12f);
            LblCur.Font = tf; LblDur.Font = tf;
            // Sliders paint their own opaque background matching the bar: their repaint no longer
            // triggers a transparent-child repaint cascade through the whole rounded bar.
            Seek.OpaqueBack = _surface;
            VolumeSlider.OpaqueBack = _surface;
            Seek.Invalidate(); VolumeSlider.Invalidate();
            ApplyOpacity();
            _layoutSig = "";
            UpdateRegion();
            RefreshButtons();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_EX_LAYERED lets SetLayeredWindowAttributes blend the video overlay bar with the
                // picture at the configured opacity; the audio bar stays an opaque themed card.
                if (!AudioStyle) cp.ExStyle |= 0x00080000;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyOpacity();
        }

        /// <summary>Applies «Прозрачность панели управления» (OverlayOpacity, 20..100 %) to the overlay bar window.</summary>
        private void ApplyOpacity()
        {
            if (!IsHandleCreated || AudioStyle) return;
            int op = _main != null && _main.S != null ? _main.S.OverlayOpacity : 100;
            op = Math.Max(20, Math.Min(100, op));
            byte alpha = (byte)Math.Round(255.0 * op / 100.0);
            try { NativeMethods.SetLayeredWindowAttributes(Handle, 0, alpha, 0x02 /*LWA_ALPHA*/); } catch { }
        }

        public void LayoutControls()
        {
            int W = Width, H = Height;
            if (W <= 0 || H <= 0) return; // not laid out by the form yet
            bool audio = AudioStyle;
            int pad = audio && !Compact ? Ui.P(36) : Ui.P(14);
            int bottomPad = audio && !Compact ? Ui.P(18) : Ui.P(8);
            var t = Theme.Current;

            if (Compact)
            {
                // Compact mini bar: row 1 = time + seek + time; row 2 = prev, play, next, restore button
                int cSeekH = Ui.P(22);
                int cTimeW = Ui.P(38);
                int cRow1Y = Ui.P(6);
                int cRow2Size = Math.Min(H - Ui.P(34), Ui.P(38));
                int cRow2Y = Math.Max(cRow1Y + cSeekH + Ui.P(2), H - bottomPad - cRow2Size - Ui.P(2));
                Seek.TopPad = 0; Seek.ShowTimeBubble = false;
                LblCur.Visible = true; LblDur.Visible = true;
                LblCur.Bounds = new Rectangle(Ui.P(8), cRow1Y + Ui.P(1), cTimeW, cSeekH);
                LblDur.Bounds = new Rectangle(W - Ui.P(8) - cTimeW, cRow1Y + Ui.P(1), cTimeW, cSeekH);
                Seek.Visible = true;
                Seek.Bounds = new Rectangle(Ui.P(8) + cTimeW + Ui.P(2), cRow1Y, W - 2 * Ui.P(8) - 2 * cTimeW - Ui.P(4), cSeekH);
                foreach (var c in new Control[] { BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose, VolumeSlider }) c.Visible = false;
                AutoNext.Visible = false;
                AspectLock.Visible = false;
                int ccy = cRow2Y + cRow2Size / 2;
                BtnPlay.Visible = true; int playSize = Math.Min(cRow2Size, Ui.P(36));
                BtnPlay.Bounds = new Rectangle(W / 2 - playSize / 2, ccy - playSize / 2, playSize, playSize);
                if (_main.CanPrev || _main.PlaylistCount > 1) { BtnPrev.Visible = true; BtnPrev.Bounds = new Rectangle(BtnPlay.Left - Ui.P(6) - Ui.P(32), ccy - Ui.P(16), Ui.P(32), Ui.P(32)); }
                if (_main.CanNext || _main.PlaylistCount > 1) { BtnNext.Visible = true; BtnNext.Bounds = new Rectangle(BtnPlay.Right + Ui.P(6), ccy - Ui.P(16), Ui.P(32), Ui.P(32)); }
                BtnPip.Visible = true; BtnPip.Bounds = new Rectangle(W - Ui.P(38), ccy - Ui.P(16), Ui.P(32), Ui.P(32));
                return;
            }

            bool narrow = W < Ui.P(640);
            int rowH = audio ? Ui.P(44) : Ui.P(34);
            int cyB = H - bottomPad - rowH / 2;
            int size = rowH;

            // Right cluster (from right to left)
            float x = W - pad;
            void Place(Control c, bool vis, int w = -1, int h = -1)
            {
                if (!vis) { c.Visible = false; return; }
                c.Visible = true;
                int cw = w > 0 ? w : size, ch = h > 0 ? h : size;
                var rc = new Rectangle((int)(x - cw), (int)(cyB - ch / 2f), cw, ch);
                if (c.Bounds != rc) c.Bounds = rc;
                x -= cw + Ui.P(2);
            }

            Place(BtnPip, false);
            Place(BtnQueueClose, false);
            Place(BtnFull, !narrow);
            Place(BtnMore, true);
            Place(BtnShot, ShowShot && !narrow);
            Place(BtnDownload, ShowDownload && _main.CurrentIsOnline && !narrow);
            Place(BtnSpeed, !narrow || audio, Ui.P(46)); // caption "×1.5" needs a little more room than a glyph
            Place(BtnSubs, !audio && !narrow);
            Place(BtnAudio, !audio && !narrow);
            // Volume cluster
            if (!narrow || audio)
            {
                int volW = Ui.P(76);
                x -= volW;
                VolumeSlider.Visible = true;
                var vr = new Rectangle((int)x, (int)(cyB - Ui.P(9)), volW, Ui.P(18));
                if (VolumeSlider.Bounds != vr) VolumeSlider.Bounds = vr;
                x -= size + Ui.P(4);
                BtnMute.Visible = true;
                var mr = new Rectangle((int)x, (int)(cyB - size / 2f), size, size);
                if (BtnMute.Bounds != mr) BtnMute.Bounds = mr;
                x -= Ui.P(4);
            }
            else
            {
                VolumeSlider.Visible = false; BtnMute.Visible = true;
                var mr = new Rectangle((int)(x - size), (int)(cyB - size / 2f), size, size);
                if (BtnMute.Bounds != mr) BtnMute.Bounds = mr;
                x -= size + Ui.P(2);
            }
            Place(BtnList, true);

            // Center transport cluster: try full set, then drop optional keys until it fits
            // between the left edge and the right cluster — buttons never overlap each other.
            var center = new System.Collections.Generic.List<(Control c, int w, int h)>();
            if (audio)
            {
                center.Add((BtnShuffle, size, size));
                center.Add((BtnPrev, size, size));
                center.Add((BtnBack10, size, size));
                center.Add((BtnPlay, rowH + Ui.P(4), rowH + Ui.P(4)));
                center.Add((BtnFwd10, size, size));
                center.Add((BtnNext, size, size));
                center.Add((BtnRepeat, size, size));
            }
            else
            {
                center.Add((BtnPrev, size, size));
                center.Add((BtnBack10, size, size));
                center.Add((BtnPlay, rowH + Ui.P(6), rowH + Ui.P(6)));
                center.Add((BtnFwd10, size, size));
                center.Add((BtnNext, size, size));
            }
            int gap = Ui.P(4);
            int Total() { int s = 0; foreach (var it in center) s += it.w + gap; return Math.Max(0, s - gap); }
            float maxRight = x - Ui.P(8);
            float avail = Math.Max(0, maxRight - pad);
            if (narrow)
            {
                int si = center.FindIndex(it => it.c == BtnShuffle); if (si >= 0) center.RemoveAt(si);
                int ri = center.FindIndex(it => it.c == BtnRepeat); if (ri >= 0) center.RemoveAt(ri);
            }
            while (center.Count > 3 && Total() > avail)
            {
                // Drop secondary controls first (±10 s), never touch prev/play/next.
                int idx = center.FindIndex(it => it.c == BtnShuffle || it.c == BtnRepeat);
                if (idx < 0) idx = center.FindIndex(it => it.c == BtnBack10 || it.c == BtnFwd10);
                if (idx < 0) break;
                center.RemoveAt(idx);
            }
            int total = Total();
            float cx = W / 2f;
            if (cx + total / 2f > maxRight) cx = maxRight - total / 2f;
            if (cx - total / 2f < pad) cx = pad + total / 2f;
            float sx = cx - total / 2f;
            foreach (var c in new Control[] { BtnShuffle, BtnPrev, BtnBack10, BtnPlay, BtnFwd10, BtnNext, BtnRepeat }) c.Visible = false;
            foreach (var it in center)
            {
                it.c.Visible = true;
                var rc = new Rectangle((int)sx, (int)(cyB - it.h / 2f), it.w, it.h);
                if (it.c.Bounds != rc) it.c.Bounds = rc;
                sx += it.w + gap;
            }

            // Left of the transport cluster (video bar only): autoplay-next switch + aspect-ratio lock,
            // under the seek row. Both carry a function icon; when the captions do not fit together the
            // chips drop the captions (icon-only) instead of vanishing — the tooltip still explains them.
            AutoNext.Visible = false;
            AspectLock.Visible = false;
            if (!audio)
            {
                float centerLeft = cx - total / 2f;
                int availLeft = (int)(centerLeft - Ui.P(10) - pad);
                int chipH = Ui.P(26), chipY = (int)(cyB - chipH / 2f), gapC = Ui.P(6);
                int wAutoFull = Math.Min(Ui.P(340), AutoNext.PreferredWidth(false));
                int wAspFull = Math.Min(Ui.P(300), AspectLock.PreferredWidth(false));
                int wAutoIco = AutoNext.PreferredWidth(true);
                int wAspIco = AspectLock.PreferredWidth(true);
                bool full = wAutoFull + gapC + wAspFull <= availLeft;
                if (AutoNext.IconOnly != !full || AspectLock.IconOnly != !full)
                {
                    AutoNext.IconOnly = !full;
                    AspectLock.IconOnly = !full;
                    AutoNext.Invalidate();
                    AspectLock.Invalidate();
                }
                int wA = full ? wAutoFull : wAutoIco;
                int wB = full ? wAspFull : wAspIco;
                int curX = pad;
                void Chip(ToggleChip c, int cw)
                {
                    var rc = new Rectangle(curX, chipY, cw, chipH);
                    if (c.Bounds != rc) c.Bounds = rc;
                    c.Visible = true;
                    c.BringToFront();
                    curX += cw + gapC;
                }
                if (wA + gapC + wB <= availLeft)
                {
                    Chip(AutoNext, wA);
                    Chip(AspectLock, wB);
                }
                else if (wA <= availLeft)
                {
                    // Extremely narrow bar: at least autoplay-next stays reachable.
                    Chip(AutoNext, wA);
                }
            }

            // Seek row: the slider owns a reserved top band for its hover time bubble,
            // so the bubble is drawn inside the seek control and cannot collide with the buttons.
            int seekH = Ui.P(38);
            int bubbleBand = seekH - Ui.P(22);
            Seek.TopPad = bubbleBand; Seek.ShowTimeBubble = true;
            int seekY = audio ? Ui.P(6) : Ui.P(4);
            int timeW = audio ? Ui.P(48) : Ui.P(46);
            LblCur.Visible = true; LblDur.Visible = true; Seek.Visible = true;
            var cr = new Rectangle(pad, seekY + bubbleBand, timeW, Ui.P(22));
            var dr = new Rectangle(W - pad - timeW, seekY + bubbleBand, timeW, Ui.P(22));
            var sr = new Rectangle(pad + timeW + Ui.P(4), seekY, Math.Max(Ui.P(40), W - 2 * pad - 2 * timeW - Ui.P(8)), seekH);
            if (LblCur.Bounds != cr) LblCur.Bounds = cr;
            if (LblDur.Bounds != dr) LblDur.Bounds = dr;
            if (Seek.Bounds != sr) Seek.Bounds = sr;
            LblCur.BringToFront(); LblDur.BringToFront();
            Seek.BringToFront();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _layoutSig = "";
            UpdateRegion();
            LayoutControls();
        }

        public void ApplyRoundedRegion()
        {
            UpdateRegion();
        }

        private void UpdateRegion()
        {
            if (Width <= 0 || Height <= 0) return;
            if (Compact && !AudioStyle) { Region = null; return; }
            try
            {
                float rad = Theme.Current != null && Theme.Current.Strofy ? Ui.Pf(10) : Ui.Pf(AudioStyle ? 18 : 20);
                using (var p = Ui.Round(new RectangleF(0, 0, Width, Height), rad))
                {
                    var oldRgn = Region;
                    Region = new Region(p);
                    oldRgn?.Dispose();
                }
            }
            catch { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            base.WndProc(ref m);
        }

        public void SetTime(double t, double d)
        {
            int cs = (int)t;
            if (cs != _lastCurSec)
            {
                _lastCurSec = cs;
                string cur = Fmt.Time(t);
                if (LblCur.Text != cur) LblCur.Text = cur;
            }
            int ds = d > 0 ? (int)d : -1;
            if (ds != _lastDurSec)
            {
                _lastDurSec = ds;
                string dur = d > 0 ? Fmt.Time(d) : "--:--";
                if (LblDur.Text != dur) LblDur.Text = dur;
            }
            double pct = d > 0 ? Math.Min(100, Math.Max(0, t / d * 100)) : 0;
            if (!Seek.Dragging) Seek.SetValue(pct);
            Seek.Secondary = _main.BufferedPercent;
        }

        public void RefreshButtons()
        {
            if (_main == null) return;
            var p = _main.Player;
            bool paused = p == null || p.Paused;
            bool ended = p != null && p.Ended;
            bool idle = p == null || p.Idle;
            double speed = p != null ? p.Speed : 1.0;
            double volume = p != null ? p.Volume : _main.S.Volume;
            bool muted = p != null ? (p.Muted || p.Volume <= 0.5) : _main.S.Muted;
            BtnPlay.SetGlyph(ended ? Ico.Replay : paused ? Ico.Play : Ico.Pause);
            BtnMute.SetGlyph(muted ? Ico.VolumeOff : volume < 40 ? Ico.VolumeDown : Ico.VolumeUp);
            BtnMute.SetActive(muted);
            VolumeSlider.SetValue(muted ? 0 : volume);
            BtnSubs.SetActive(_main.SubtitlesOn);
            BtnSubs.SetGlyph(_main.SubtitlesOn ? Ico.Subtitles : Ico.SubtitlesOff);
            BtnSubs.EnabledVisual = _main.HasSubtitleTracks || !idle;
            BtnSpeed.SetActive(Math.Abs(speed - 1.0) > 0.01);
            string spTxt = speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            BtnSpeed.SetCaption("×" + spTxt, "Скорость: ×" + spTxt + " · клавиши [ и ]");
            BtnFull.SetGlyph(_main.IsFullscreen ? Ico.FullscreenExit : Ico.Fullscreen);
            BtnPip.SetActive(_main.IsCompactMode);
            BtnList.SetActive(_main.PlaylistVisible);
            BtnList.SetGlyph(_main.PlaylistVisible ? Ico.PlaylistPlay : Ico.QueueMusic);
            BtnRepeat.SetActive(_main.RepeatMode != 0);
            BtnRepeat.SetGlyph(_main.RepeatMode == 2 ? Ico.RepeatOne : Ico.Repeat);
            BtnRepeat.TintOverride = _main.RepeatMode != 0 && AudioStyle ? Theme.Current.Accent : (Color?)null;
            BtnShuffle.SetActive(_main.Shuffle);
            BtnShuffle.TintOverride = _main.Shuffle && AudioStyle ? Theme.Current.Accent : (Color?)null;
            BtnNext.EnabledVisual = _main.CanNext || _main.PlaylistCount > 1;
            BtnPrev.EnabledVisual = _main.CanPrev || _main.PlaylistCount > 1;
            int stepBack = _main.S != null ? _main.S.SeekStepBack : 10;
            int stepFwd = _main.S != null ? _main.S.SeekStepFwd : 10;
            string tipBack = "Назад " + stepBack + " с (←)";
            string tipFwd = "Вперёд " + stepFwd + " с (→)";
            if (BtnBack10.Tooltip != tipBack) BtnBack10.Tooltip = tipBack;
            if (BtnFwd10.Tooltip != tipFwd) BtnFwd10.Tooltip = tipFwd;
            AutoNext.SetOn(Settings.Current.AutoPlayNext, false);
            AspectLock.SetOn(Settings.Current.AspectLock, false);
            BtnPip.SetGlyph(_main.IsCompactMode ? Ico.Restore : Ico.PictureInPicture);
            // Re-layout only when something that affects geometry actually changed: a full
            // LayoutControls() on every state tick made the bar visibly jitter.
            string sig = Width + "x" + Height + "|" + _main.PlaylistCount + "|" + (_main.CanPrev ? 1 : 0) + (_main.CanNext ? 1 : 0)
                         + "|" + (ShowShot ? 1 : 0) + "|" + (ShowDownload && _main.CurrentIsOnline ? 1 : 0) + "|" + (Compact ? 1 : 0) + "|" + (AudioStyle ? 1 : 0);
            if (sig != _layoutSig)
            {
                _layoutSig = sig;
                LayoutControls();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            var full = new RectangleF(0, 0, Width, Height);
            float rad = Ui.Pf(t.Strofy ? 10 : (AudioStyle ? 18 : 20));
            if (AudioStyle || !t.Dark)
            {
                // Themed surface card: audio bar always; video bar too when the light theme is active.
                Ui.FillRound(g, t.Surface, full, rad);
                Ui.StrokeRound(g, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), rad, 1f);
                return;
            }
            if (t.Strofy)
            {
                // «Строфы» dark: flat ink pill on video (1px hairline). Window-level alpha (ApplyOpacity)
                // provides the transparency, so the fill itself is opaque.
                Ui.FillRound(g, Color.FromArgb(0xFF, 0x0D, 0x0D, 0x0D), full, rad);
                Ui.StrokeRound(g, Color.FromArgb(40, 255, 255, 255), new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), rad, 1f);
                return;
            }
            // Ultra dark: floating glass pill: soft dark translucent surface + hairline light border.
            Ui.FillRound(g, Color.FromArgb(0xFF, 0x10, 0x12, 0x17), full, rad);
            Ui.StrokeRound(g, Color.FromArgb(30, 255, 255, 255), new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), rad, 1f);
        }
    }
}
