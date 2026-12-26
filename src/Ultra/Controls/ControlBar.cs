using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Ultra.Core;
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
        public Label LblCur, LblDur;
        public bool AudioStyle;
        public bool Compact;          // narrow layout
        public bool ShowDownload, ShowShot;
        private float _hoverSeekX = -1;
        private bool _outerHover;
        private Timer _hoverPoll;
        private bool _lastSeekHoverActive;

        public ControlBar(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.FromArgb(0xCC, 0x12, 0x13, 0x16);
            TabStop = false;

            LblCur = MakeLabel(false);
            LblDur = MakeLabel(true);
            Seek = new Slider { Max = 100, Value = 0, Height = Ui.P(22), DarkSurface = true, Big = true, ThumbRadius = Ui.Pf(6), TrackHeight = Ui.Pf(4), TabStop = true };
            Seek.ValueChangedWhileDragging += v => _main.ActSeekDrag(v);
            Seek.ValueCommitted += v => _main.ActSeekCommit(v);
            Seek.HoverChanged += f => { _hoverSeekX = f >= 0 ? (float)((Seek.Width - (Seek.ThumbRadius + 2) * 2) * f + (Seek.ThumbRadius + 2)) : -1; Invalidate(); };
            VolumeSlider = new Slider { Max = 130, Value = 100, Height = Ui.P(18), DarkSurface = true, ThumbRadius = Ui.Pf(5), TrackHeight = Ui.Pf(3), ShowThumb = false, TabStop = true, TooltipText = "Громкость" };
            VolumeSlider.ValueChangedWhileDragging += v => _main.ActSetVolume(v, false);
            VolumeSlider.ValueCommitted += v => _main.ActSetVolume(v, true);

            BtnPlay = Make(Ico.Play, "Воспроизведение (Пробел)", () => _main.TogglePlayPause(), 30f); BtnPlay.Primary = true; BtnPlay.ShowBg = true;
            BtnPrev = Make(Ico.SkipPrevious, "Предыдущее (P)", () => _main.ActPrev(), 24f);
            BtnNext = Make(Ico.SkipNext, "Следующее (N)", () => _main.ActNext(), 24f);
            BtnBack10 = Make(Ico.Replay10, "Назад 10 с (←)", () => _main.ActSeekRel(-10), 24f);
            BtnFwd10 = Make(Ico.Forward10, "Вперёд 10 с (→)", () => _main.ActSeekRel(10), 24f);
            BtnMute = Make(Ico.VolumeUp, "Звук (M)", () => _main.ActToggleMute(), 23f);
            BtnSubs = Make(Ico.Subtitles, "Субтитры (V)", () => _main.ShowSubsMenu(BtnSubs), 22f);
            BtnAudio = Make(Ico.Audiotrack, "Аудиодорожка (B)", () => _main.ShowAudioMenu(BtnAudio), 22f);
            BtnSpeed = Make(Ico.Speed, "Скорость ([ ])", () => _main.ShowSpeedMenu(BtnSpeed), 22f);
            BtnMore = Make(Ico.MoreVert, "Ещё (F1)", () => _main.ShowMoreMenu(BtnMore), 22f);
            BtnFull = Make(Ico.Fullscreen, "Во весь экран (F)", () => _main.ActFullscreenToggle(), 22f);
            BtnPip = Make(Ico.PictureInPicture, "Компактное окно (Ctrl+Shift+P)", () => _main.ActCompactToggle(), 22f);
            BtnShot = Make(Ico.Camera, "Снимок кадра (Ctrl+S)", () => _main.ActScreenshot(), 22f);
            BtnList = Make(Ico.QueueMusic, "Очередь (Ctrl+L)", () => _main.TogglePlaylist(), 22f);
            BtnRepeat = Make(Ico.Repeat, "Повтор (R)", () => _main.ActCycleRepeat(), 22f);
            BtnShuffle = Make(Ico.Shuffle, "Перемешивание (S)", () => _main.ActToggleShuffle(), 22f);
            BtnDownload = Make(Ico.Download, "Скачать видео", () => _main.ActDownloadCurrent(), 22f);
            BtnQueueClose = Make(Ico.Close, "Закрыть очередь", () => _main.TogglePlaylist(false), 22f);

            foreach (var b in new[] { BtnPlay, BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose })
            {
                Controls.Add(b);
                AttachTip(b, b.Tooltip);
            }
            Controls.Add(Seek); Controls.Add(VolumeSlider); Controls.Add(LblCur); Controls.Add(LblDur);
            // Seek shows its own time bubble on hover; a second tooltip would overlap it.
            AttachTip(VolumeSlider, null, () => "Громкость: " + (int)Math.Round(VolumeSlider.Value) + "%");

            _outerHover = false;
            _hoverPoll = new Timer { Interval = 120 };
            _hoverPoll.Tick += (s, e) =>
            {
                // Overlay only: show bar on mouse movement near bottom; keep visible while cursor is over bar
                if (!Visible || AudioStyle || !IsHandleCreated) return;
                bool over = PointerOverBar(out Point client);
                if (over != _outerHover) { _outerHover = over; _main.NotifyOverlayHover(over); }
            };
            _hoverPoll.Start();
        }

        public bool PointerOverBar(out Point client)
        {
            client = Point.Empty;
            if (!IsHandleCreated) return false;
            var pt = Cursor.Position;
            var scr = RectangleToScreen(ClientRectangle);
            if (scr.Contains(pt))
            {
                client = pt;
                client.Offset(-scr.X, -scr.Y);
                return true;
            }
            // bottom hot zone: 64px above the bar bottom for the mouse movement reveal
            var f = FindForm();
            if (f != null)
            {
                var fscr = f.RectangleToScreen(f.ClientRectangle);
                var barScreen = RectangleToScreen(new Rectangle(0, 0, Width, Height));
                int hotH = Ui.P(70);
                var hot = new Rectangle(fscr.X + Ui.P(8), barScreen.Top - (hotH - barScreen.Height), fscr.Width - Ui.P(16), hotH);
                if (hot.Contains(pt))
                {
                    var rel = pt;
                    rel.Offset(-barScreen.X, -barScreen.Y);
                    client = rel;
                    return true;
                }
            }
            return false;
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
            if (AudioStyle)
            {
                BackColor = t.Surface;
                Color fg = t.Text;
                foreach (var b in new[] { BtnPlay, BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose })
                {
                    b.ForeColorOverride = b.Primary ? t.OnAccent : fg;
                    b.ShowThemeAccent = true;
                }
                Seek.DarkSurface = false;
                VolumeSlider.DarkSurface = false;
                LblCur.ForeColor = t.Text2; LblDur.ForeColor = t.Text2;
                LblCur.Font = Ui.Font(12f); LblDur.Font = Ui.Font(12f);
            }
            else
            {
                BackColor = Color.FromArgb(0xF0, 0x10, 0x12, 0x17);
                foreach (var b in new[] { BtnPlay, BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose })
                {
                    b.ForeColorOverride = Color.FromArgb(0xE6, 0xEA, 0xF0);
                    b.ShowThemeAccent = false;
                }
                Seek.DarkSurface = true;
                VolumeSlider.DarkSurface = true;
                LblCur.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xEE); LblDur.ForeColor = Color.FromArgb(0xE8, 0xEA, 0xEE);
            }
            UpdateRegion();
            RefreshButtons();
        }

        public void LayoutControls()
        {
            int W = Width, H = Height;
            if (W <= 0 || H <= 0) return; // not laid out by the form yet
            int pad = AudioStyle && !Compact ? Ui.P(36) : Ui.P(14);
            int bottomPad = AudioStyle && !Compact ? Ui.P(18) : Ui.P(10);
            var t = Theme.Current;

            if (Compact)
            {
                // Compact mini bar: row 1 = time + seek + time; row 2 = prev, play, next, restore button
                int cSeekH = Ui.P(22);
                int cTimeW = Ui.P(38);
                int cRow1Y = Ui.P(6);
                int cRow2Size = Math.Min(H - Ui.P(34), Ui.P(38));
                int cRow2Y = Math.Max(cRow1Y + cSeekH + Ui.P(2), H - bottomPad - cRow2Size - Ui.P(2));
                LblCur.Visible = true; LblDur.Visible = true;
                LblCur.Bounds = new Rectangle(Ui.P(8), cRow1Y + Ui.P(1), cTimeW, cSeekH);
                LblDur.Bounds = new Rectangle(W - Ui.P(8) - cTimeW, cRow1Y + Ui.P(1), cTimeW, cSeekH);
                Seek.Visible = true;
                Seek.Bounds = new Rectangle(Ui.P(8) + cTimeW + Ui.P(2), cRow1Y, W - 2 * Ui.P(8) - 2 * cTimeW - Ui.P(4), cSeekH);
                foreach (var c in new Control[] { BtnPrev, BtnNext, BtnBack10, BtnFwd10, BtnMute, BtnSubs, BtnAudio, BtnSpeed, BtnMore, BtnFull, BtnPip, BtnShot, BtnList, BtnRepeat, BtnShuffle, BtnDownload, BtnQueueClose, VolumeSlider }) c.Visible = false;
                int ccy = cRow2Y + cRow2Size / 2;
                BtnPlay.Visible = true; int playSize = Math.Min(cRow2Size, Ui.P(36));
                BtnPlay.Bounds = new Rectangle(W / 2 - playSize / 2, ccy - playSize / 2, playSize, playSize);
                if (_main.CanPrev || _main.PlaylistCount > 1) { BtnPrev.Visible = true; BtnPrev.Bounds = new Rectangle(BtnPlay.Left - Ui.P(6) - Ui.P(32), ccy - Ui.P(16), Ui.P(32), Ui.P(32)); }
                if (_main.CanNext || _main.PlaylistCount > 1) { BtnNext.Visible = true; BtnNext.Bounds = new Rectangle(BtnPlay.Right + Ui.P(6), ccy - Ui.P(16), Ui.P(32), Ui.P(32)); }
                BtnPip.Visible = true; BtnPip.Bounds = new Rectangle(W - Ui.P(38), ccy - Ui.P(16), Ui.P(32), Ui.P(32));
                return;
            }

            int rowH = AudioStyle ? Ui.P(44) : Ui.P(34);
            int cyB = H - bottomPad - rowH / 2;
            int size = rowH;

            // Right cluster (from right to left)
            float x = W - pad;
            var shown = new System.Collections.Generic.List<Control>();
            bool PlaylistBtn = _main.PlaylistVisible;
            void Place(Control c, bool vis, int w = -1, int h = -1)
            {
                if (!vis) { c.Visible = false; return; }
                c.Visible = true;
                int cw = w > 0 ? w : size, ch = h > 0 ? h : size;
                c.Bounds = new Rectangle((int)(x - cw), (int)(cyB - ch / 2f), cw, ch);
                x -= cw + Ui.P(2);
                shown.Add(c);
            }

            bool narrow = W < Ui.P(640);
            Place(BtnPip, false);
            Place(BtnQueueClose, false);
            Place(BtnFull, !narrow);
            Place(BtnMore, true);
            Place(BtnShot, ShowShot && !narrow);
            Place(BtnDownload, ShowDownload && _main.CurrentIsOnline && !narrow);
            Place(BtnSpeed, !narrow || AudioStyle);
            Place(BtnSubs, !AudioStyle && !narrow);
            Place(BtnAudio, !AudioStyle && !narrow);
            // Volume cluster
            if (!narrow || AudioStyle)
            {
                int volW = Ui.P(76);
                x -= volW;
                VolumeSlider.Visible = true;
                VolumeSlider.Bounds = new Rectangle((int)x, (int)(cyB - Ui.P(9)), volW, Ui.P(18));
                x -= size + Ui.P(4);
                BtnMute.Visible = true; BtnMute.Bounds = new Rectangle((int)x, (int)(cyB - size / 2f), size, size);
                x -= Ui.P(4);
            }
            else { VolumeSlider.Visible = false; BtnMute.Visible = true; BtnMute.Bounds = new Rectangle((int)(x - size), (int)(cyB - size / 2f), size, size); x -= size + Ui.P(2); }
            if (AudioStyle)
            {
                Place(BtnShuffle, !narrow);
                Place(BtnRepeat, true);
            }
            else
            {
                BtnShuffle.Visible = false; BtnRepeat.Visible = false;
            }
            Place(BtnList, true);

            // Center cluster
            var center = new System.Collections.Generic.List<(Control c, int w, int h)>();
            if (AudioStyle)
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
            int total = 0;
            foreach (var it in center) total += it.w + gap;
            total -= gap;
            float maxRight = x - Ui.P(8);
            float cx = W / 2f;
            if (cx + total / 2f > maxRight) cx = maxRight - total / 2f;
            if (cx - total / 2f < pad) cx = pad + total / 2f;
            float sx = cx - total / 2f;
            foreach (var it in center)
            {
                it.c.Visible = true;
                it.c.Bounds = new Rectangle((int)sx, (int)(cyB - it.h / 2f), it.w, it.h);
                sx += it.w + gap;
            }

            // Seek row
            int seekH = Ui.P(22);
            int seekY = AudioStyle ? Ui.P(10) : (cyB - Ui.P(22) - seekH / 2 + Ui.P(4));
            int timeW = AudioStyle ? Ui.P(48) : Ui.P(46);
            LblCur.Visible = true; LblDur.Visible = true; Seek.Visible = true;
            LblCur.Bounds = new Rectangle(pad, seekY - 1, timeW, seekH + 2);
            LblDur.Bounds = new Rectangle(W - pad - timeW, seekY - 1, timeW, seekH + 2);
            Seek.Bounds = new Rectangle(pad + timeW + Ui.P(4), seekY, W - 2 * pad - 2 * timeW - Ui.P(8), seekH);
            LblCur.BringToFront(); LblDur.BringToFront();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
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
                float rad = Ui.Pf(AudioStyle ? 18 : 20);
                using (var p = Ui.Round(new RectangleF(0, 0, Width, Height), rad))
                    Region = new Region(p);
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
            string cur = Fmt.Time(t), dur = d > 0 ? Fmt.Time(d) : "--:--";
            if (LblCur.Text != cur) LblCur.Text = cur;
            if (LblDur.Text != dur) LblDur.Text = dur;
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
            BtnSpeed.SetGlyph(speed >= 1.5 ? Ico.SlowMotion : Ico.Speed);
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
            BtnPip.SetGlyph(_main.IsCompactMode ? Ico.Restore : Ico.PictureInPicture);
            LayoutControls();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            Ui.HighQuality(g);
            var t = Theme.Current;
            var full = new RectangleF(0, 0, Width, Height);
            if (AudioStyle)
            {
                Ui.FillRound(g, t.Surface, full, Ui.Pf(18));
                Ui.StrokeRound(g, t.Border, new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(18), 1f);
            }
            else
            {
                // Floating glass pill: soft dark translucent surface + hairline light border.
                Ui.FillRound(g, Color.FromArgb(0xF0, 0x10, 0x12, 0x17), full, Ui.Pf(20));
                Ui.StrokeRound(g, Color.FromArgb(30, 255, 255, 255), new RectangleF(0.5f, 0.5f, Width - 1, Height - 1), Ui.Pf(20), 1f);
            }
            // Seek hover preview
            if (Seek.Visible && _hoverSeekX >= 0 && Seek.Max > 0 && _main.Player.Duration > 0)
            {
                double f = (_hoverSeekX - (Seek.ThumbRadius + 2)) / Math.Max(1, Seek.Width - (Seek.ThumbRadius + 2) * 2);
                f = Math.Max(0, Math.Min(1, f));
                double sec = f * _main.Player.Duration;
                string txt = Fmt.Time(sec);
                using (var fnt = Ui.Font(11.5f, FontStyle.Bold))
                {
                    float tw = g.MeasureString(txt, fnt).Width + Ui.P(14);
                    float bx = Math.Max(4, Math.Min(Width - tw - 4, Seek.Left + _hoverSeekX - tw / 2f));
                    var br = new RectangleF(bx, 1, tw, Ui.P(20));
                    Ui.FillRound(g, AudioStyle ? t.Accent : Color.FromArgb(0xF0, 0xFF, 0xFF, 0xFF), br, br.Height / 2f);
                    Ui.DrawText(g, txt, fnt, AudioStyle ? t.OnAccent : Color.FromArgb(0x16, 0x18, 0x1C), br, Ui.SfCenter);
                }
            }
            if (BtnSpeed.Visible && BtnSpeed.Active && !AudioStyle && BtnSpeed.Focused)
            {
                using (var f = Ui.Font(11f, FontStyle.Bold))
                {
                    string txt = _main.Player.Speed.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "×";
                    var r = new RectangleF(BtnSpeed.Left - Ui.P(4), 1, BtnSpeed.Width + Ui.P(8), Ui.P(18));
                    Ui.FillRound(g, Color.FromArgb(0xD8, 0xFF, 0xFF, 0xFF), r, r.Height / 2f);
                    Ui.DrawText(g, txt, f, Color.FromArgb(0x16, 0x18, 0x1C), r, Ui.SfCenter);
                }
            }
        }
    }
}
