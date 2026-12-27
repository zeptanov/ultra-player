using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Settings drawer: appearance, playback, subtitles, online components and local data.</summary>
    internal sealed class SettingsPanel : Control
    {
        private readonly MainForm _main;
        private readonly ScrollPanel _scroll;
        private readonly IconButton _close;
        private readonly Timer _armTimer;
        private int _armHistoryUntil, _armResetUntil;

        // yt-dlp UI state
        private bool _ytBusy;
        private string _ytStatus = "", _ytError = "", _ytLog = "";
        private bool _ffBusy;
        private string _ffStatus = "", _ffError = "";
        private Label _lblYtVer, _lblYtStatus, _lblFfStatus;
        private ButtonEx _btnYtCheck, _btnYtUpdate, _btnYtRollback, _btnFfInstall;
        private LinkEx _lnkYtDetails;
        private ButtonEx _btnClearHistory, _btnReset;
        private ButtonEx _btnAssoc;
        private Label _lblAssocStatus;
        private Label _lblYtDetails;
        private bool _ytDetailsOpen;

        // in-app update UI state
        private Label _lblUpdStatus;
        private ButtonEx _btnUpdCheck, _btnUpdInstall;
        private LinkEx _lnkUpdNotes;

        public SettingsPanel(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current.Surface;
            TabStop = false;
            _scroll = new ScrollPanel { Location = new Point(0, Ui.P(52)) };
            Controls.Add(_scroll);
            _close = new IconButton { Glyph = Ico.Close, GlyphSize = 20f, Tooltip = "Закрыть настройки", TabStop = true };
            _close.Click += (s, e) => _main.ToggleSettings(false);
            Controls.Add(_close);
            _armTimer = new Timer { Interval = 500 };
            _armTimer.Tick += (s, e) => { UpdateArmedButtons(); };
            _resizeTimer = new Timer { Interval = 80 };
            _resizeTimer.Tick += (s, e) => { _resizeTimer.Stop(); if (Visible && Width > 0 && Width != _builtWidth) Rebuild(); };
        }

        private readonly Timer _resizeTimer;
        private int _builtWidth = -1;

        public void HandleWheelDelta(int delta) { if (Visible) _scroll.HandleWheelDelta(delta); }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            _scroll.Bounds = new Rectangle(0, Ui.P(52), Width, Math.Max(0, Height - Ui.P(52)));
            _close.Bounds = new Rectangle(Width - Ui.P(46), Ui.P(10), Ui.P(32), Ui.P(32));
            // Content is built for a concrete width: re-flow it when the drawer changes width.
            if (Visible && Width > 0 && _builtWidth > 0 && Width != _builtWidth)
            {
                _resizeTimer.Stop(); _resizeTimer.Start();
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x84 && _main != null && _main.ChromeHitTest(m.HWnd, m.LParam, ref m)) return;
            base.WndProc(ref m);
        }

        private string _ytVersion;
        private bool _ytProbeStarted;
        private int _ytProbeSeq;

        private void ProbeVersionAsync()
        {
            int seq = ++_ytProbeSeq;
            _ytProbeStarted = true;
            if (!_main.Yt.IsAvailable) { _ytVersion = null; _main.PostToUi(() => { if (seq == _ytProbeSeq && _lblYtVer != null && !_lblYtVer.IsDisposed) _lblYtVer.Text = YtVersionText(); }); return; }
            var yt = _main.Yt;
            _main.PostToUi(() => { if (seq == _ytProbeSeq && _lblYtVer != null && !_lblYtVer.IsDisposed) _lblYtVer.Text = YtVersionText(); });
            Task.Run(() =>
            {
                string v = null;
                try { v = yt.GetVersion(); } catch { }
                _main.PostToUi(() => { if (seq != _ytProbeSeq) return; _ytVersion = v; if (_lblYtVer != null && !_lblYtVer.IsDisposed) _lblYtVer.Text = YtVersionText(); });
            });
        }

        private void UpdateArmedButtons()
        {
            int now = Environment.TickCount;
            bool ch = _armHistoryUntil != 0 && unchecked(now - _armHistoryUntil) < 0;
            bool rs = _armResetUntil != 0 && unchecked(now - _armResetUntil) < 0;
            if (_armHistoryUntil != 0 && !ch) _armHistoryUntil = 0;
            if (_armResetUntil != 0 && !rs) _armResetUntil = 0;
            if (_btnClearHistory != null && !_btnClearHistory.IsDisposed) _btnClearHistory.SetText(ch ? "Нажмите ещё раз, чтобы очистить" : "Очистить историю");
            if (_btnReset != null && !_btnReset.IsDisposed) _btnReset.SetText(rs ? "Нажмите ещё раз, чтобы сбросить" : "Сбросить настройки");
            // Only tick while an armed confirmation is pending — no idle 2 Hz timer.
            if (!ch && !rs)
            {
                if (_armTimer.Enabled) _armTimer.Stop();
            }
        }

        public void Rebuild()
        {
            var s = Settings.Current;
            var t = Theme.Current;
            Color pageBg = t.Strofy ? t.Bg : t.Surface;
            BackColor = pageBg;
            _close.ForeColorOverride = t.Text; _close.ShowThemeAccent = true;
            int keepScroll = _scroll.ScrollOffset;
            var cont = _scroll.Content;
            cont.SuspendLayout();
            // Old controls must be disposed: clearing alone leaves their native windows alive and
            // visible, which made old rows ghost over the freshly built settings list.
            var old = new Control[cont.Controls.Count];
            cont.Controls.CopyTo(old, 0);
            cont.Controls.Clear();
            foreach (var c in old) { try { c.Dispose(); } catch { } }
            _scroll.BackColor = pageBg;
            int W = Math.Max(240, _scroll.ViewportWidth > 0 ? _scroll.ViewportWidth : Width - _scroll.Gutter);
            _builtWidth = Width;
            int pad = Ui.P(20);
            int cw = W - 2 * pad;
            int y = Ui.P(10);

            Label Lbl(string text, float size, bool bold, Color color, int x, int yy, int w, int h, ContentAlignment align = ContentAlignment.MiddleLeft)
            {
                var l = new Label
                {
                    Text = text, Font = Ui.Font(size, bold ? FontStyle.Bold : FontStyle.Regular), ForeColor = color,
                    BackColor = pageBg, AutoSize = false, Location = new Point(x, yy), Size = new Size(w, h),
                    TextAlign = align, UseMnemonic = false
                };
                cont.Controls.Add(l);
                return l;
            }

            void Section(string title)
            {
                y += Ui.P(t.Strofy ? 16 : 14);
                if (t.Strofy)
                {
                    // «Строфы»: small uppercase monospace caption with tracking, like "НАСТРОЙКИ" in HolychordsParser.
                    var l = new Label
                    {
                        Text = title.ToUpperInvariant(), Font = Ui.Mono(10.5f, FontStyle.Bold), ForeColor = t.Text3,
                        BackColor = pageBg, AutoSize = false, Location = new Point(pad, y), Size = new Size(cw, Ui.P(22)),
                        TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false
                    };
                    cont.Controls.Add(l);
                    y += Ui.P(24);
                }
                else
                {
                    Lbl(title, 11.5f, true, t.Text3, pad, y, cw, Ui.P(24));
                    y += Ui.P(26);
                }
            }

            SegmentedControl Seg(string[] items, int selected, Action<int> onChange, int yy, int x, int w)
            {
                var sc = new SegmentedControl { Location = new Point(x, yy), Size = new Size(w, Ui.P(34)), Font = Ui.Font(12.5f) };
                sc.SetItems(items, selected);
                sc.SelectionChanged += i => { onChange(i); };
                cont.Controls.Add(sc);
                return sc;
            }

            void LabeledSegmented(string title, string sub, string[] items, int selected, Action<int> onChange)
            {
                Lbl(title, 13.5f, false, t.Text, pad, y, cw, Ui.P(22));
                y += Ui.P(22);
                if (!string.IsNullOrEmpty(sub))
                {
                    Lbl(sub, 11.5f, false, t.Text3, pad, y, cw, Ui.P(32));
                    y += Ui.P(34);
                }
                Seg(items, selected, onChange, y, pad, cw);
                y += Ui.P(44);
            }

            CheckBoxEx Toggle(string title, string sub, bool value, Action<bool> onChange)
            {
                var cb = new CheckBoxEx { Location = new Point(pad, y + (string.IsNullOrEmpty(sub) ? Ui.P(5) : Ui.P(8))), Size = new Size(Ui.P(24), Ui.P(24)), TabStop = true };
                cb.SetChecked(value);
                cb.CheckedChanged += v => onChange(v);
                cont.Controls.Add(cb);
                int tx = pad + Ui.P(34);
                Lbl(title, 13.5f, false, t.Text, tx, y, cw - Ui.P(34), string.IsNullOrEmpty(sub) ? Ui.P(34) : Ui.P(24));
                if (!string.IsNullOrEmpty(sub))
                {
                    Lbl(sub, 11.5f, false, t.Text3, tx, y + Ui.P(22), cw - Ui.P(34), Ui.P(34));
                    y += Ui.P(62);
                }
                else y += Ui.P(40);
                return cb;
            }

            // ---------------- Оформление ----------------
            Section("Оформление");
            LabeledSegmented("Стиль интерфейса", "Ultra — цветной; Монохром — чёрно-белый, Golos Text и JetBrains Mono", new[] { "Ultra", "Монохром" }, s.Style == "strofy" ? 1 : 0, i =>
            {
                s.Style = i == 1 ? "strofy" : "ultra";
                _main.OnSettingsChanged();
                Rebuild();
            });
            LabeledSegmented("Тема", null, new[] { "Тёмная", "Светлая" }, s.Theme == "light" ? 1 : 0, i =>
            {
                s.Theme = i == 1 ? "light" : "dark";
                _main.OnSettingsChanged();
                Rebuild();
            });

            // Accent dots (colour style only — «Строфы» is strictly monochrome)
            if (!t.Strofy)
            {
                Lbl("Акцент", 13.5f, false, t.Text, pad, y, Ui.P(100), Ui.P(34));
                var dots = new AccentDots(s.Accent) { Location = new Point(W - pad - Ui.P(152), y + Ui.P(1)), Size = new Size(Ui.P(152), Ui.P(32)) };
                dots.Changed += name => { s.Accent = name; _main.OnSettingsChanged(); Rebuild(); };
                cont.Controls.Add(dots);
                y += Ui.P(42);
            }

            Toggle("Лёгкий режим", "Без анимаций и фоновой обработки обложек", s.LiteMode, v =>
            {
                s.LiteMode = v;
                _main.OnSettingsChanged();
                Rebuild();
            });

            // ---------------- Воспроизведение ----------------
            Section("Воспроизведение");
            string[] hwItems = { "Авто", "D3D11VA", "Выкл" };
            int hwIdx = s.Hwdec == "no" ? 2 : s.Hwdec == "auto" ? 1 : 0;
            LabeledSegmented("Аппаратное декодирование", "Авто включает D3D11VA, если GPU и формат видео это поддерживают", hwItems, hwIdx, i =>
            {
                s.Hwdec = i == 2 ? "no" : i == 1 ? "auto" : "auto-safe";
                _main.OnSettingsChanged();
            });
            Toggle("Запоминать позицию просмотра", "Продолжать с места остановки", s.RememberPosition, v => { s.RememberPosition = v; _main.OnSettingsChanged(); });
            Toggle("Подключать субтитры из папки", "Файлы субтитров с тем же именем, что и видео", s.AutoSubs, v => { s.AutoSubs = v; _main.OnSettingsChanged(); });
            LabeledSegmented("Размер субтитров", null, new[] { "Мелкие", "Обычные", "Крупные" }, s.SubSize == "small" ? 0 : s.SubSize == "large" ? 2 : 1, i =>
            {
                s.SubSize = i == 0 ? "small" : i == 2 ? "large" : "normal";
                _main.OnSettingsChanged();
            });
            Toggle("Файлы из папки — в очередь", "Следующие серии и треки запускаются автоматически", s.AutoQueueFolder, v => { s.AutoQueueFolder = v; _main.OnSettingsChanged(); });

            // ---------------- Онлайн-видео ----------------
            Section("Онлайн-видео");
            string[] qLabels = { "Авто", "720p", "1080p", "Макс." };
            string[] qVals = { "auto", "720", "1080", "best" };
            LabeledSegmented("Качество онлайн-видео", "Поток выбирается yt-dlp при открытии ссылки", qLabels, Math.Max(0, Array.IndexOf(qVals, s.Quality)), i =>
            {
                s.Quality = qVals[i];
                _main.OnSettingsChanged();
            });

            // yt-dlp block
            {
                Lbl("Компонент yt-dlp", 13.5f, false, t.Text, pad, y, cw, Ui.P(22));
                _lblYtVer = Lbl(YtVersionText(), 11.5f, false, t.Text3, pad, y + Ui.P(21), cw, Ui.P(20));
                y += Ui.P(46);
                int bh = Ui.P(34), gap = Ui.P(8);
                int bw = Math.Max(Ui.P(64), (cw - 2 * gap) / 3);
                _btnYtCheck = new ButtonEx { Text = "Проверить", TextSize = 12.5f };
                _btnYtUpdate = new ButtonEx { Text = "Обновить", TextSize = 12.5f };
                _btnYtRollback = new ButtonEx { Text = "Откатить", TextSize = 12.5f };
                _btnYtCheck.SetBounds(pad, y, bw, bh);
                _btnYtUpdate.SetBounds(pad + bw + gap, y, bw, bh);
                _btnYtRollback.SetBounds(pad + 2 * (bw + gap), y, bw, bh);
                _btnYtCheck.Click += (s2, e2) => StartYtCheck();
                _btnYtUpdate.Click += (s2, e2) => StartYtUpdate();
                _btnYtRollback.Click += (s2, e2) => StartYtRollback();
                cont.Controls.Add(_btnYtCheck); cont.Controls.Add(_btnYtUpdate); cont.Controls.Add(_btnYtRollback);
                y += bh + Ui.P(8);
                _lblYtStatus = Lbl(_ytStatus, 11.5f, false, _ytError.Length > 0 ? t.Error : t.Text2, pad, y, cw, Ui.P(40));
                _lblYtStatus.AutoEllipsis = true;
                y += Ui.P(42);
                _lnkYtDetails = new LinkEx { Text = "Подробности" };
                _lnkYtDetails.SetBounds(pad, y, Ui.P(90), Ui.P(22));
                _lnkYtDetails.Visible = _ytLog.Length > 0;
                _lnkYtDetails.Click += (s2, e2) =>
                {
                    _ytDetailsOpen = !_ytDetailsOpen;
                    _main.ShowLogDialog("Журнал yt-dlp", _ytLog);
                };
                cont.Controls.Add(_lnkYtDetails);
                if (_ytLog.Length > 0) y += Ui.P(26);
                // Auto-check cadence
                string[] auLabels = { "Никогда", "Раз в день", "Раз в неделю" };
                string[] auVals = { "never", "daily", "weekly" };
                LabeledSegmented("Проверять обновления yt-dlp", "Проверка не скачивает обновление автоматически", auLabels, Math.Max(0, Array.IndexOf(auVals, s.YtDlpAutoUpdate)), i =>
                {
                    s.YtDlpAutoUpdate = auVals[i];
                    _main.OnSettingsChanged();
                });
                UpdateYtUi();
            }

            // FFmpeg block
            {
                int fw = Math.Min(Ui.P(104), Math.Max(Ui.P(72), cw / 3));
                _lblFfStatus = Lbl(FfmpegText(), 11.5f, false, t.Text3, pad, y, Math.Max(Ui.P(80), cw - fw - Ui.P(12)), Ui.P(42));
                _btnFfInstall = new ButtonEx { Text = "Установить", TextSize = 12.5f };
                _btnFfInstall.SetBounds(W - pad - fw, y, fw, Ui.P(32));
                _btnFfInstall.Visible = string.IsNullOrEmpty(_main.Yt.FfmpegPath) && !_ffBusy;
                _btnFfInstall.Click += (s2, e2) => StartFfmpegInstall();
                cont.Controls.Add(_btnFfInstall);
                y += Ui.P(46);
            }

            // ---------------- Приложение по умолчанию ----------------
            Section("Приложение по умолчанию");
            Lbl("Ultra может открывать видео и аудио прямо из Проводника. Windows разрешает смену приложения по умолчанию только с вашего подтверждения.", 11.5f, false, t.Text3, pad, y, cw, Ui.P(48));
            y += Ui.P(50);
            Toggle("Добавить Ultra в список приложений для медиафайлов", "Видео и аудио: MP4, MKV, MP3, FLAC и ещё 28 форматов", s.RegisterFiles, v =>
            {
                s.RegisterFiles = v;
                try { if (v) Assoc.RegisterAll(); else Assoc.UnregisterAll(); } catch { }
                _main.OnSettingsChanged();
                UpdateAssocUi();
            });
            _btnAssoc = new ButtonEx { Text = "Приложения по умолчанию Windows", TextSize = 12.5f };
            _btnAssoc.SetBounds(pad, y, Math.Min(Ui.P(290), cw), Ui.P(34));
            _btnAssoc.Click += (s2, e2) =>
            {
                try { if (s.RegisterFiles && !Assoc.IsInstalled()) Assoc.RegisterAll(); } catch { }
                Assoc.OpenDefaultAppsSettings();
            };
            cont.Controls.Add(_btnAssoc);
            y += Ui.P(42);
            _lblAssocStatus = Lbl(AssocStatusText(), 11.5f, false, t.Text3, pad, y, cw, Ui.P(56));
            y += Ui.P(62);

            // ---------------- Окно ----------------
            Section("Окно");
            Toggle("Закрывать в два клика", "Первый клик по × возвращает на главную, повторный — закрывает плеер", s.CloseToHome, v =>
            {
                s.CloseToHome = v;
                _main.OnSettingsChanged();
            });
            Toggle("Оставлять в трее", "При закрытии Ultra остаётся работать в трее — клик по значку мгновенно возвращает окно", s.MinimizeToTray, v =>
            {
                s.MinimizeToTray = v;
                _main.OnSettingsChanged();
            });

            // ---------------- Обновления ----------------
            Section("Обновления");
            _lblUpdStatus = Lbl("", 12f, false, t.Text2, pad, y, cw, Ui.P(46));
            _lblUpdStatus.AutoEllipsis = true;
            y += Ui.P(50);
            {
                int gapU = Ui.P(8), bhU = Ui.P(34), bwU = Math.Max(Ui.P(110), (cw - gapU) / 2);
                _btnUpdCheck = new ButtonEx { Text = "Проверить обновления", TextSize = 12.5f };
                _btnUpdInstall = new ButtonEx { Text = "Скачать и установить", TextSize = 12.5f, Primary = true };
                _btnUpdCheck.SetBounds(pad, y, bwU, bhU);
                _btnUpdInstall.SetBounds(pad + bwU + gapU, y, Math.Min(bwU, Math.Max(Ui.P(90), cw - bwU - gapU)), bhU);
                _btnUpdCheck.Click += (s2, e2) => _main.StartUpdateCheck(true);
                _btnUpdInstall.Click += (s2, e2) => _main.StartUpdateInstall();
                cont.Controls.Add(_btnUpdCheck); cont.Controls.Add(_btnUpdInstall);
                y += bhU + Ui.P(8);
            }
            _lnkUpdNotes = new LinkEx { Text = "Что нового в этой версии" };
            _lnkUpdNotes.SetBounds(pad, y, Math.Min(Ui.P(260), cw), Ui.P(22));
            _lnkUpdNotes.Click += (s2, e2) =>
            {
                var info = _main.UpdateInfo;
                if (info != null && !string.IsNullOrEmpty(info.Notes))
                    _main.ShowLogDialog("Ultra " + info.Version + " — что нового", info.Notes);
            };
            cont.Controls.Add(_lnkUpdNotes);
            y += Ui.P(28);
            Toggle("Проверять обновления автоматически", "Ultra раз в сутки спрашивает GitHub Releases при запуске", s.AutoCheckUpdates, v =>
            {
                s.AutoCheckUpdates = v;
                _main.OnSettingsChanged();
            });

            // ---------------- Данные ----------------
            Section("Данные");
            Lbl("Настройки, история и позиции хранятся только на этом компьютере:", 11.5f, false, t.Text3, pad, y, cw, Ui.P(38));
            y += Ui.P(40);
            Lbl(s.DataDir, 11.5f, false, t.Text2, pad, y, cw, Ui.P(44));
            y += Ui.P(48);
            _btnClearHistory = new ButtonEx { Text = "Очистить историю", TextSize = 12.5f };
            _btnClearHistory.SetBounds(pad, y, Math.Min(Ui.P(180), cw), Ui.P(34));
            _btnClearHistory.Click += (s2, e2) =>
            {
                int now = Environment.TickCount;
                if (IsArmed(_armHistoryUntil, now))
                {
                    _armHistoryUntil = 0; _btnClearHistory.SetText("Очистить историю");
                    Store.ClearRecent();
                    Store.Positions.Clear();
                    Store.SavePositions();
                    _main.OnHistoryCleared();
                    _main.Toast("История очищена");
                }
                else { _armHistoryUntil = now + 3000; UpdateArmedButtons(); _armTimer.Start(); }
            };
            cont.Controls.Add(_btnClearHistory);
            _btnReset = new ButtonEx { Text = "Сбросить настройки", TextSize = 12.5f };
            _btnReset.SetBounds(pad, y + Ui.P(42), Math.Min(Ui.P(180), cw), Ui.P(34));
            _btnReset.Click += (s2, e2) =>
            {
                int now = Environment.TickCount;
                if (IsArmed(_armResetUntil, now))
                {
                    _armResetUntil = 0; _btnReset.SetText("Сбросить настройки");
                    s.ResetDefaults();
                    _main.OnSettingsChanged();
                    Rebuild();
                    _main.Toast("Настройки сброшены");
                }
                else { _armResetUntil = now + 3000; UpdateArmedButtons(); _armTimer.Start(); }
            };
            cont.Controls.Add(_btnReset);
            y += Ui.P(86);

            Lbl("Ultra " + Settings.AppVersion + " · движок libmpv · онлайн-видео: yt-dlp", 11f, false, t.Text3, pad, y, cw, Ui.P(24), ContentAlignment.MiddleCenter);
            y += Ui.P(30);

            cont.ResumeLayout(true);
            // The viewport is composited (WS_EX_COMPOSITED): Windows paints the whole subtree into ONE
            // off-screen buffer. A child that also keeps its own DoubleBuffered bitmap allocates and
            // blits an extra BufferedGraphics per scroll frame — measurable part of the scroll lag.
            foreach (Control c in cont.Controls) DoubleBufferedProp?.SetValue(c, false, null);
            DoubleBufferedProp?.SetValue(cont, false, null);
            _scroll.SetContentHeight(y + Ui.P(8));
            _scroll.ScrollTo(keepScroll);
            UpdateArmedButtons();
            Invalidate();
            Perf.Mark($"settings controls={cont.Controls.Count}");
            ProbeVersionAsync();
            RefreshUpdateUi();
        }

        /// <summary>Refreshes the «Обновления» block from MainForm's update state.</summary>
        public void RefreshUpdateUi()
        {
            if (_lblUpdStatus == null || _lblUpdStatus.IsDisposed) return;
            var t = Theme.Current;
            _lblUpdStatus.Text = _main.UpdateStatusText;
            _lblUpdStatus.ForeColor = !string.IsNullOrEmpty(_main.UpdateError) ? t.Error : t.Text2;
            bool busy = _main.UpdateBusy;
            _btnUpdCheck.Enabled = !busy;
            _btnUpdCheck.SetText(_main.UpdateChecking ? "Проверка…" : "Проверить обновления");
            bool canInstall = !busy && _main.UpdateInfo != null && _main.UpdateInfo.HasAsset;
            _btnUpdInstall.Enabled = canInstall;
            _btnUpdInstall.SetText(_main.UpdateDownloading
                ? ("Загрузка… " + (_main.UpdatePercent >= 0 ? _main.UpdatePercent + "%" : ""))
                : "Скачать и установить");
            if (_lnkUpdNotes != null)
                _lnkUpdNotes.Visible = _main.UpdateInfo != null && !string.IsNullOrEmpty(_main.UpdateInfo.Notes) && !_main.UpdateDownloading;
        }

        private static readonly System.Reflection.PropertyInfo DoubleBufferedProp =
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private static bool IsArmed(int until, int now) => until != 0 && unchecked(now - until) < 0;

        private string AssocStatusText()
        {
            try
            {
                bool reg = Assoc.IsInstalled();
                if (!Settings.Current.RegisterFiles) return reg ? "Ultra всё ещё зарегистрирован в системе — выключите переключатель, чтобы убрать." : "Регистрация отключена.";
                return reg ? "Ultra зарегистрирован. Чтобы назначить его по умолчанию, откройте параметры Windows и выберите Ultra." : "Ultra не зарегистрирован.";
            }
            catch { return ""; }
        }

        private void UpdateAssocUi()
        {
            if (_lblAssocStatus != null && !_lblAssocStatus.IsDisposed)
                _lblAssocStatus.Text = AssocStatusText();
        }

        private string YtVersionText()
        {
            try
            {
                if (_ytBusy) return "Выполняется…";
                if (_ytVersion != null) return "Версия " + _ytVersion;
                if (!_main.Yt.IsAvailable)
                    return _main.Yt.HasBundled ? "Не установлен — установится при первом открытии ссылки" : "Не установлен";
                return "Проверка версии…";
            }
            catch { return "Не установлен"; }
        }

        private string FfmpegText()
        {
            if (_ffBusy) return _ffStatus;
            if (!string.IsNullOrEmpty(_ffError)) return _ffError;
            if (!string.IsNullOrEmpty(_ffStatus)) return _ffStatus;
            string p = _main.Yt.FfmpegPath;
            return p != null ? "FFmpeg найден — нужен для скачивания видео с раздельными потоками" : "FFmpeg не найден — потребуется только для скачивания видео";
        }

        private void UpdateYtUi()
        {
            var t = Theme.Current;
            if (_lblYtVer == null || _lblYtVer.IsDisposed) return;
            _lblYtVer.Text = YtVersionText();
            _lblYtStatus.Text = _ytStatus;
            _lblYtStatus.ForeColor = _ytError.Length > 0 ? t.Error : t.Text2;
            _btnYtCheck.Enabled = !_ytBusy;
            _btnYtUpdate.Enabled = !_ytBusy;
            _btnYtRollback.Enabled = !_ytBusy && _main.Yt.HasBackup;
            _btnYtUpdate.SetText(_main.Yt.IsAvailable ? "Обновить" : "Установить");
            if (_lnkYtDetails != null) _lnkYtDetails.Visible = _ytLog.Length > 0;
            if (_lblFfStatus != null && !_lblFfStatus.IsDisposed)
            {
                _lblFfStatus.Text = FfmpegText();
                _lblFfStatus.ForeColor = _ffError.Length > 0 ? t.Error : t.Text3;
                if (_btnFfInstall != null) { _btnFfInstall.Visible = string.IsNullOrEmpty(_main.Yt.FfmpegPath) && !_ffBusy; _btnFfInstall.Enabled = !_ffBusy; }
            }
        }

        private void StartYtCheck()
        {
            if (_ytBusy) return;
            _ytBusy = true; _ytStatus = "Проверка доступной версии…"; _ytError = ""; _ytLog = ""; UpdateYtUi();
            var yt = _main.Yt;
            Task.Run(() =>
            {
                string err;
                string latest = yt.GetLatestVersion(out err);
                string cur = yt.GetVersion();
                _main.PostToUi(() =>
                {
                    _ytBusy = false;
                    if (latest == null) { _ytError = err ?? "Нет связи с сервером обновлений."; _ytStatus = "Не удалось проверить обновления: " + _ytError; _ytLog = "GET https://github.com/yt-dlp/yt-dlp/releases/latest\n" + _ytError; }
                    else if (cur == null) { _ytStatus = $"Доступна версия {latest}. Нажмите «Установить»."; _ytError = ""; }
                    else if (CompareVersions(latest, cur) > 0) { _ytStatus = $"Доступно обновление: {cur} → {latest}."; _ytError = ""; }
                    else { _ytStatus = $"Установлена последняя версия ({cur})."; _ytError = ""; }
                    UpdateYtUi();
                });
            });
        }

        private static int CompareVersions(string a, string b)
        {
            // yt-dlp versions look like 2026.12.12 or 2026.12.12.1
            string[] pa = (a ?? "").Split('.'), pb = (b ?? "").Split('.');
            int n = Math.Max(pa.Length, pb.Length);
            for (int i = 0; i < n; i++)
            {
                int va = i < pa.Length && int.TryParse(pa[i], out var x) ? x : 0;
                int vb = i < pb.Length && int.TryParse(pb[i], out var y) ? y : 0;
                if (va != vb) return va.CompareTo(vb);
            }
            return 0;
        }

        private void StartYtUpdate()
        {
            if (_ytBusy) return;
            _ytBusy = true; _ytStatus = "Подготовка обновления…"; _ytError = ""; _ytLog = ""; UpdateYtUi();
            var yt = _main.Yt;
            Task.Run(() =>
            {
                string newVer, err;
                bool ok = yt.Update(stage => _main.PostToUi(() => { _ytStatus = stage; UpdateYtUi(); }), out newVer, out err);
                _main.PostToUi(() =>
                {
                    _ytBusy = false;
                    if (ok) { _ytStatus = $"Готово: установлена версия {newVer}."; _ytError = ""; _ytLog = ""; _ytVersion = newVer; }
                    else { _ytError = err ?? "Не удалось обновить компонент."; _ytStatus = _ytError; _ytLog = "yt-dlp update failed\n" + (err ?? "") + "\n" + (newVer ?? ""); }
                    _main.OnYtDlpChanged();
                    UpdateYtUi();
                });
            });
        }

        private void StartYtRollback()
        {
            if (_ytBusy) return;
            _ytBusy = true; _ytStatus = "Возврат к предыдущей версии…"; _ytError = ""; _ytLog = ""; UpdateYtUi();
            var yt = _main.Yt;
            Task.Run(() =>
            {
                string err;
                string ver = yt.Rollback(out err);
                _main.PostToUi(() =>
                {
                    _ytBusy = false;
                    if (ver != null) { _ytStatus = $"Восстановлена версия {ver}."; _ytError = ""; _ytVersion = ver; }
                    else { _ytError = err ?? "Не удалось выполнить откат."; _ytStatus = _ytError; _ytLog = _ytError; }
                    _main.OnYtDlpChanged();
                    UpdateYtUi();
                });
            });
        }

        private void StartFfmpegInstall()
        {
            if (_ffBusy) return;
            _ffBusy = true; _ffStatus = "Загрузка FFmpeg…"; _ffError = ""; UpdateYtUi();
            var yt = _main.Yt;
            Task.Run(() =>
            {
                string err;
                bool ok = yt.InstallFfmpeg(0, stage => _main.PostToUi(() => { _ffStatus = stage; UpdateYtUi(); }), out err);
                _main.PostToUi(() =>
                {
                    _ffBusy = false;
                    if (ok) { _ffStatus = "FFmpeg установлен."; _ffError = ""; }
                    else { _ffError = err ?? "Не удалось установить FFmpeg."; _ffStatus = _ffError; }
                    UpdateYtUi();
                });
            });
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            using (var b = new SolidBrush(t.Strofy ? t.Bg : t.Surface)) g.FillRectangle(b, ClientRectangle);
            using (var pen = new Pen(t.Border, 1f)) g.DrawLine(pen, 0.5f, 0, 0.5f, Height);
            if (t.Strofy)
            {
                // Minimal caption: small uppercase monospace, inkFaint — like「НАСТРОЙКИ」in HolychordsParser.
                Ui.DrawText(g, "НАСТРОЙКИ", Ui.Mono(10.5f, FontStyle.Bold), t.Text3, new RectangleF(Ui.P(20), 0, Width - Ui.P(70), Ui.P(52)), Ui.SfLeft);
            }
            else
            {
                var f = Ui.Font(15f, FontStyle.Bold);
                Ui.DrawText(g, "Настройки", f, t.Text, new RectangleF(Ui.P(20), 0, Width - Ui.P(70), Ui.P(52)), Ui.SfLeft);
                using (var pen = new Pen(t.Border, 1f)) g.DrawLine(pen, 0, Ui.P(52) - 0.5f, Width, Ui.P(52) - 0.5f);
            }
        }
    }

    /// <summary>Four accent colour swatches.</summary>
    internal sealed class AccentDots : Control
    {
        private static readonly string[] Names = { "indigo", "teal", "amber", "rose" };
        private static readonly Color[] DarkColors = { Color.FromArgb(0x7F, 0x8C, 0xFF), Color.FromArgb(0x2F, 0xC4, 0xB8), Color.FromArgb(0xE8, 0xA3, 0x3A), Color.FromArgb(0xE8, 0x6A, 0x7C) };
        private static readonly Color[] LightColors = { Color.FromArgb(0x4B, 0x59, 0xE6), Color.FromArgb(0x0E, 0x9A, 0x86), Color.FromArgb(0xB0, 0x7A, 0x1A), Color.FromArgb(0xC2, 0x4A, 0x5A) };
        private string _selected;
        public event Action<string> Changed;
        public AccentDots(string selected)
        {
            _selected = selected;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; Cursor = Cursors.Hand; TabStop = false;
        }
        private RectangleF DotRect(int i) { float d = Ui.Pf(22); float step = Width / 4f; return new RectangleF(step * i + (step - d) / 2f, (Height - d) / 2f, d, d); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            for (int i = 0; i < 4; i++) if (DotRect(i).Contains(e.Location)) { _selected = Names[i]; Invalidate(); Changed?.Invoke(_selected); return; }
            base.OnMouseDown(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            var colors = t.Dark ? DarkColors : LightColors;
            for (int i = 0; i < 4; i++)
            {
                var r = DotRect(i);
                bool sel = Names[i] == _selected;
                if (sel) Ui.StrokeRound(g, t.Text, new RectangleF(r.X - Ui.Pf(4), r.Y - Ui.Pf(4), r.Width + Ui.Pf(8), r.Height + Ui.Pf(8)), r.Width / 2 + Ui.Pf(4), Math.Max(1.5f, Ui.Pf(1.6f)));
                using (var b = new SolidBrush(colors[i])) g.FillEllipse(b, r);
                if (sel) Ico.Draw(g, Ico.Check, Color.White, r.X + r.Width / 2, r.Y + r.Height / 2 + 1, Ui.Pf(15));
            }
        }
    }
}
