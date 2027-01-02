using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    /// <summary>Full-window settings overlay: a vertical tab rail on the left (appearance, playback,
    /// online video, window &amp; Explorer, MCP server, updates, data) and grouped settings cards on the right.
    /// The panel covers the client area below the top bar (the window controls stay reachable).</summary>
    internal sealed class SettingsPanel : Control
    {
        public const int TabAppearance = 0, TabPlayback = 1, TabSubtitles = 2, TabOnline = 3, TabWindow = 4, TabMcp = 5, TabUpdates = 6, TabTranscribe = 7, TabData = 8;
        private const int TabCount = 9;
        private static readonly string[] TabTitles = { "Оформление", "Воспроизведение", "Субтитры", "Онлайн-видео", "Окно и Проводник", "MCP-сервер", "Обновления Ultra", "Транскрибация", "Данные" };
        private static readonly string[] TabGlyphs = { Ico.Palette, Ico.PlayCircle, Ico.ClosedCaption, Ico.Public, Ico.PictureInPicture, Ico.Link, Ico.SystemUpdate, Ico.Subtitles, Ico.Save };

        private readonly MainForm _main;
        private readonly SettingsTabRail _tabs;
        private readonly ScrollPanel _scroll;
        private readonly IconButton _close;
        private readonly Timer _armTimer;
        private readonly Timer _resizeTimer;
        private int _tab;
        private readonly int[] _tabScroll = new int[TabCount];
        private int _nextScroll = -1;
        private int _builtWidth = -1;
        private int _blockX, _blockW, _headerH;

        // armed confirmation buttons (clear history / reset settings)
        private sealed class ArmedButton { public ButtonEx Btn; public int Until; public string Idle, Armed; }
        private readonly ArmedButton _armHistory, _armReset, _armModels, _armCache;

        // yt-dlp UI state
        private bool _ytBusy;
        private string _ytStatus = "", _ytError = "", _ytLog = "";
        private bool _ffBusy;
        private string _ffStatus = "", _ffError = "";
        private Label _lblYtVer, _lblYtStatus, _lblFfStatus;
        private ButtonEx _btnYtCheck, _btnYtUpdate, _btnYtRollback, _btnFfInstall;
        private LinkEx _lnkYtDetails;
        private string _ytVersion;
        private bool _ytProbeStarted;
        private int _ytProbeSeq;
        private bool _ytDetailsOpen;

        // default-app association UI
        private ButtonEx _btnAssoc;
        private Label _lblAssocStatus;

        // in-app update UI state
        private Label _lblUpdStatus;
        private ButtonEx _btnUpdCheck, _btnUpdInstall;
        private LinkEx _lnkUpdNotes;

        // data tab UI
        private ButtonEx _btnClearHistory, _btnReset, _btnModels, _btnCache;

        public SettingsPanel(MainForm main)
        {
            _main = main;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current != null ? Theme.Current.Bg : Color.FromArgb(0x11, 0x12, 0x15);
            TabStop = false;
            _headerH = Ui.P(74);

            _tabs = new SettingsTabRail { Titles = TabTitles, Glyphs = TabGlyphs };
            _tabs.SelectedChanged += i => OnRailSelected(i);
            Controls.Add(_tabs);

            _scroll = new ScrollPanel();
            Controls.Add(_scroll);

            _close = new IconButton { Glyph = Ico.Close, GlyphSize = 20f, Tooltip = "Закрыть настройки (Esc)", TabStop = true, ShowThemeAccent = true };
            _close.Click += (s, e) => _main.ToggleSettings(false);
            Controls.Add(_close);

            _armHistory = new ArmedButton { Idle = "Очистить историю", Armed = "Нажмите ещё раз, чтобы очистить" };
            _armReset = new ArmedButton { Idle = "Сбросить настройки", Armed = "Нажмите ещё раз, чтобы сбросить" };
            _armModels = new ArmedButton { Idle = "Удалить модели", Armed = "Нажмите ещё раз, чтобы удалить" };
            _armCache = new ArmedButton { Idle = "Очистить кеш", Armed = "Нажмите ещё раз, чтобы очистить" };

            _armTimer = new Timer { Interval = 500 };
            _armTimer.Tick += (s, e) => UpdateArmedButtons();
            _resizeTimer = new Timer { Interval = 80 };
            _resizeTimer.Tick += (s, e) => { _resizeTimer.Stop(); if (Visible && Width > 0 && Width != _builtWidth) Rebuild(); };
        }

        /// <summary>Current tab index (see Tab* constants).</summary>
        public int CurrentTab => _tab;

        /// <summary>Selects a tab without rebuilding (callers that open the panel follow with Rebuild()).</summary>
        public void SetTab(int idx)
        {
            if (idx < 0 || idx >= TabCount) return;
            _tab = idx;
            _tabs.SetSelected(idx);
            _nextScroll = 0;
        }

        private void OnRailSelected(int idx)
        {
            if (idx == _tab || idx < 0 || idx >= TabCount) return;
            _tabScroll[_tab] = _scroll.ScrollOffset;
            _tab = idx;
            Rebuild(_tabScroll[idx]);
        }

        public void HandleWheelDelta(int delta) { if (Visible) _scroll.HandleWheelDelta(delta); }

        private void LayoutChrome()
        {
            int W = Width, H = Height;
            if (W <= 0 || H <= 0) return;
            _headerH = Ui.P(74);
            int outerPad = Ui.P(24);
            int railW = Ui.P(W < Ui.P(920) ? 198 : 226);
            int gap = Ui.P(24);
            int contentMax = Ui.P(760);
            int availW = Math.Max(0, W - 2 * outerPad);
            int blockW = Math.Min(availW, railW + gap + contentMax);
            int blockX = outerPad + Math.Max(0, (availW - blockW) / 2);
            int railTop = _headerH;
            int railH = Math.Max(Ui.P(120), H - railTop - Ui.P(40));
            _tabs.SetBounds(blockX, railTop, railW, railH);
            int contentX = blockX + railW + gap;
            int contentW = Math.Max(Ui.P(200), blockX + blockW - contentX);
            _scroll.Bounds = new Rectangle(contentX, _headerH - Ui.P(2), contentW, Math.Max(Ui.P(80), H - _headerH + Ui.P(2) - Ui.P(14)));
            int cs = Ui.P(34);
            _close.Bounds = new Rectangle(blockX + Math.Max(0, blockW - cs), (_headerH - cs) / 2, cs, cs);
            _blockX = blockX; _blockW = blockW;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutChrome();
            // Content is built for a concrete width: re-flow it when the overlay changes width.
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

        // ================= Armed confirmation buttons =================
        private void UpdateArmedButtons()
        {
            int now = Environment.TickCount;
            bool any = false;
            foreach (var a in new[] { _armHistory, _armReset, _armModels, _armCache })
            {
                if (a == null) continue;
                bool armed = a.Until != 0 && unchecked(now - a.Until) < 0;
                if (a.Until != 0 && !armed) a.Until = 0;
                if (a.Btn != null && !a.Btn.IsDisposed) a.Btn.SetText(armed ? a.Armed : a.Idle);
                if (armed) any = true;
            }
            if (!any && _armTimer.Enabled) _armTimer.Stop();
        }

        private void ArmClick(ArmedButton a, Action onConfirm)
        {
            int now = Environment.TickCount;
            if (a.Until != 0 && unchecked(now - a.Until) < 0)
            {
                a.Until = 0;
                onConfirm?.Invoke();
                UpdateArmedButtons();
            }
            else
            {
                a.Until = now + 3000;
                UpdateArmedButtons();
                _armTimer.Start();
            }
        }

        // ================= yt-dlp probing =================
        private void ProbeVersionAsync()
        {
            int seq = ++_ytProbeSeq;
            _ytProbeStarted = true;
            if (!_main.Yt.IsAvailable) { _ytVersion = null; _main.PostToUi(() => { if (seq == _ytProbeSeq && _lblYtVer != null && !_lblYtVer.IsDisposed) _lblYtVer.Text = YtVersionText(); }); return; }
            var yt = _main.Yt;
            _main.PostToUi(() => { if (seq == _ytProbeSeq && _lblYtVer != null && !_lblYtVer.IsDisposed) _lblYtVer.Text = YtVersionText(); });
            System.Threading.Tasks.Task.Run(() =>
            {
                string v = null;
                try { v = yt.GetVersion(); } catch { }
                _main.PostToUi(() => { if (seq != _ytProbeSeq) return; _ytVersion = v; if (_lblYtVer != null && !_lblYtVer.IsDisposed) _lblYtVer.Text = YtVersionText(); });
            });
        }

        // ================= Rebuild current tab =================
        public void Rebuild(int scrollTo = -1)
        {
            var s = Settings.Current;
            var t = Theme.Current;
            LayoutChrome();
            Color pageBg = t.Bg, cardBg = t.Surface;
            BackColor = pageBg;
            _tabs.BackColor = pageBg;
            _close.ForeColorOverride = t.Text;
            _close.ShowThemeAccent = true;

            int keepScroll = scrollTo >= 0 ? scrollTo : (_nextScroll >= 0 ? _nextScroll : _scroll.ScrollOffset);
            _nextScroll = -1;

            var cont = _scroll.Content;
            cont.SuspendLayout();
            // Old controls must be disposed: clearing alone leaves their native windows alive and
            // visible, which made old rows ghost over the freshly built settings list.
            var old = new Control[cont.Controls.Count];
            cont.Controls.CopyTo(old, 0);
            cont.Controls.Clear();
            foreach (var c in old) { try { c.Dispose(); } catch { } }
            _scroll.BackColor = pageBg;
            _scroll.SetContentBackColor(pageBg);
            int W = Math.Max(260, _scroll.ViewportWidth > 0 ? _scroll.ViewportWidth : Width - _scroll.Gutter);
            _builtWidth = Width;

            var b = new Builder(_main, cont, t, pageBg, cardBg, W);
            switch (_tab)
            {
                case TabAppearance: BuildAppearance(s, t, b); break;
                case TabPlayback: BuildPlayback(s, t, b); break;
                case TabSubtitles: BuildSubtitles(s, t, b); break;
                case TabOnline: BuildOnline(s, t, b); break;
                case TabWindow: BuildWindow(s, t, b); break;
                case TabMcp: BuildMcp(s, t, b); break;
                case TabUpdates: BuildUpdates(s, t, b); break;
                case TabTranscribe: BuildTranscribe(s, t, b); break;
                default: BuildData(s, t, b); break;
            }
            b.Finish();

            var cards = b.Cards.ToArray();
            var dividers = b.Dividers.ToArray();
            _scroll.PaintContentBackground = g =>
            {
                Ui.HighQuality(g);
                float rad = Ui.Pf(12);
                for (int i = 0; i < cards.Length; i++)
                {
                    var r = cards[i];
                    Ui.FillRound(g, cardBg, r, rad);
                    Ui.StrokeRound(g, t.Border, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), rad, 1f);
                }
                var pen = Ui.Pen(t.Border, 1f);
                for (int i = 0; i < dividers.Length; i++)
                    g.DrawLine(pen, dividers[i].X, dividers[i].Y + 0.5f, dividers[i].Right, dividers[i].Y + 0.5f);
            };

            int contentH = b.Y + Ui.P(14);
            cont.ResumeLayout(true);
            // The viewport is composited (WS_EX_COMPOSITED): Windows paints the whole subtree into ONE
            // off-screen buffer. A child that also keeps its own DoubleBuffered bitmap allocates and
            // blits an extra BufferedGraphics per scroll frame — measurable part of the scroll lag.
            foreach (Control c in cont.Controls) DoubleBufferedProp?.SetValue(c, false, null);
            DoubleBufferedProp?.SetValue(cont, false, null);
            _scroll.SetContentHeight(contentH);
            _scroll.ScrollTo(keepScroll);
            UpdateArmedButtons();
            Invalidate();
            Perf.Mark($"settings tab={_tab} controls={cont.Controls.Count}");
            if (_tab == TabOnline) { ProbeVersionAsync(); UpdateYtUi(); }
            if (_tab == TabUpdates) RefreshUpdateUi();
        }

        private static readonly System.Reflection.PropertyInfo DoubleBufferedProp =
            typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        // ================= Tab: Оформление =================
        private void BuildAppearance(Settings s, Theme t, Builder b)
        {
            b.Section("Интерфейс");
            b.Choice("Стиль интерфейса", "Ultra — цветной; Монохром — чёрно-белый, Golos Text и JetBrains Mono",
                new[] { "Ultra", "Монохром" }, s.Style == "strofy" ? 1 : 0, i =>
                {
                    s.Style = i == 1 ? "strofy" : "ultra";
                    _main.OnSettingsChanged(false); // avoid double rebuild: Rebuild() follows below
                    Rebuild();
                });
            b.Choice("Тема", "Тёмное или светлое оформление", new[] { "Тёмная", "Светлая" }, s.Theme == "light" ? 1 : 0, i =>
            {
                _main.SwitchTheme(i != 1, false); // Rebuild() follows below
                Rebuild();
            });
            if (!t.Strofy)
            {
                b.Section("Цвет");
                b.Accent("Акцент", s.Accent, name => { s.Accent = name; _main.OnSettingsChanged(false); Rebuild(); });
            }
            b.Section("Скорость");
            b.Toggle("Лёгкий режим", "Без анимаций и фоновой обработки обложек", s.LiteMode, v =>
            {
                s.LiteMode = v;
                _main.OnSettingsChanged(false);
                Rebuild();
            });

            b.Section("Панель управления");
            int opacityRowH = Ui.P(10) + Ui.P(21) + Ui.P(2) + Ui.P(28) + Ui.P(8);
            b.CustomRow(opacityRowH, (top, ix, iw) =>
            {
                b.Label("Прозрачность панели управления", 13.5f, false, t.Text, ix, top + Ui.P(10), Math.Max(Ui.P(100), iw - Ui.P(90)), Ui.P(21));
                var valLbl = b.Label(TransparencyText(s.OverlayOpacity), 12f, true, t.Text2, ix + iw - Ui.P(90), top + Ui.P(10), Ui.P(90), Ui.P(21), ContentAlignment.MiddleRight);
                var sl = new Slider
                {
                    Max = 80,
                    Value = Math.Max(0, Math.Min(80, 100 - s.OverlayOpacity)),
                    TrackHeight = Ui.Pf(4),
                    ThumbRadius = Ui.Pf(6),
                    Height = Ui.P(28),
                    OpaqueBack = b.CardBg,
                    TooltipText = "Прозрачность панели управления",
                    TabStop = true
                };
                Func<double, int> snap = v => Math.Max(0, Math.Min(80, (int)(Math.Round(v / 5.0) * 5)));
                sl.ValueChangedWhileDragging += v => valLbl.Text = snap(v) + " %";
                sl.ValueCommitted += v =>
                {
                    int tr = snap(v);
                    sl.SetValue(tr);
                    valLbl.Text = tr + " %";
                    int op = 100 - tr;
                    if (s.OverlayOpacity == op) return;
                    s.OverlayOpacity = op;
                    _main.OnSettingsChanged();
                };
                int sliderW = Math.Max(Ui.P(140), Math.Min(iw, Ui.P(440)));
                sl.SetBounds(ix, top + Ui.P(10) + Ui.P(21) + Ui.P(2), sliderW, Ui.P(28));
                b.Cont.Controls.Add(sl);
            });
        }

        private static string TransparencyText(int opacity) => Math.Max(0, 100 - opacity) + " %";

        // ================= Tab: Воспроизведение =================
        private void BuildPlayback(Settings s, Theme t, Builder b)
        {
            b.Section("Декодирование");
            string[] hwItems = { "Авто", "D3D11VA", "Выкл" };
            int hwIdx = s.Hwdec == "no" ? 2 : s.Hwdec == "auto" ? 1 : 0;
            b.Choice("Аппаратное декодирование", "Авто включает D3D11VA, если GPU и формат видео это поддерживают", hwItems, hwIdx, i =>
            {
                s.Hwdec = i == 2 ? "no" : i == 1 ? "auto" : "auto-safe";
                _main.OnSettingsChanged();
            }, Ui.P(244));

            b.Section("Звук");
            b.Toggle("Логарифмическая громкость", "Ползунок и клавиши меняют громкость равными шагами по восприятию: тихие уровни настраиваются точнее, громкие — плавнее", s.LogVolume, v =>
            {
                s.LogVolume = v;
                _main.OnSettingsChanged();
            });

            b.Section("Просмотр");
            b.Toggle("Запоминать позицию просмотра", "Продолжать с места остановки", s.RememberPosition, v => { s.RememberPosition = v; _main.OnSettingsChanged(); });
            b.Toggle("Файлы из папки — в очередь", "Следующие серии и треки запускаются автоматически", s.AutoQueueFolder, v => { s.AutoQueueFolder = v; _main.OnSettingsChanged(); });

            b.Section("Перемотка");
            string[] stepLabels = { "5 с", "10 с", "15 с", "30 с", "60 с" };
            int[] stepVals = { 5, 10, 15, 30, 60 };
            int StepIndex(int sec)
            {
                int best = 0, bestDiff = int.MaxValue;
                for (int i = 0; i < stepVals.Length; i++)
                {
                    int d = Math.Abs(stepVals[i] - sec);
                    if (d < bestDiff) { bestDiff = d; best = i; }
                }
                return best;
            }
            b.Choice("Шаг перемотки назад", "Кнопка перемотки назад и клавиша ← (Shift — 2 с)", stepLabels, StepIndex(s.SeekStepBack), i =>
            {
                s.SeekStepBack = stepVals[i];
                _main.OnSettingsChanged();
            }, Ui.P(300));
            b.Choice("Шаг перемотки вперёд", "Кнопка перемотки вперёд и клавиша → (Shift — 2 с)", stepLabels, StepIndex(s.SeekStepFwd), i =>
            {
                s.SeekStepFwd = stepVals[i];
                _main.OnSettingsChanged();
            }, Ui.P(300));
        }

        // ================= Tab: Субтитры =================
        private static string SubDelayText(double d)
        {
            if (Math.Abs(d) < 0.05) return "0.0 с";
            return (d > 0 ? "+" : "") + d.ToString("0.0", System.Globalization.CultureInfo.CurrentCulture) + " с";
        }

        private void BuildSubtitles(Settings s, Theme t, Builder b)
        {
            b.Section("Шрифт и размер");
            int fontIdx = Math.Max(0, Array.IndexOf(Settings.SubFonts, s.SubFont));
            b.Choice("Шрифт субтитров", "Гарнитура текста субтитров на видео", Settings.SubFonts, fontIdx, i =>
            {
                s.SubFont = Settings.SubFonts[i];
                _main.OnSettingsChanged();
            }, 0);
            string[] sizeLabels = { "Мелкие", "Обычные", "Крупные", "Огромные" };
            string[] sizeVals = { "small", "normal", "large", "huge" };
            int sizeIdx = Math.Max(0, Array.IndexOf(sizeVals, s.SubSize));
            b.Choice("Размер субтитров", "Мелкие — 34 px, обычные — 46 px, крупные — 62 px, огромные — 78 px", sizeLabels, sizeIdx, i =>
            {
                s.SubSize = sizeVals[i];
                _main.OnSettingsChanged();
            }, Ui.P(384));

            b.Section("Оформление");
            string[] styleLabels = { "Плашка", "Обводка", "Тень", "Без фона" };
            string[] styleVals = { "background-box", "outline", "shadow", "none" };
            int styleIdx = Math.Max(0, Array.IndexOf(styleVals, s.SubStyle));
            b.Choice("Стиль текста", "Плашка — полупрозрачная подложка, обводка — контур букв, тень — мягкая тень", styleLabels, styleIdx, i =>
            {
                s.SubStyle = styleVals[i];
                _main.OnSettingsChanged();
            }, Ui.P(320));
            string[] colorLabels = { "Белый", "Тёплый", "Жёлтый", "Голубой", "Зелёный" };
            string[] colorVals = { "white", "warm", "yellow", "cyan", "green" };
            int colorIdx = Math.Max(0, Array.IndexOf(colorVals, s.SubColor));
            b.Choice("Цвет текста", "Цвет букв субтитров", colorLabels, colorIdx, i =>
            {
                s.SubColor = colorVals[i];
                _main.OnSettingsChanged();
            }, Ui.P(320));

            b.Section("Положение и синхронизация");
            string[] posLabels = { "Внизу", "По центру", "Вверху" };
            string[] posVals = { "bottom", "center", "top" };
            int posIdx = Math.Max(0, Array.IndexOf(posVals, s.SubPos));
            b.Choice("Положение на экране", "Где показывать субтитры в кадре", posLabels, posIdx, i =>
            {
                s.SubPos = posVals[i];
                _main.OnSettingsChanged();
            }, Ui.P(240));

            int delayRowH = Ui.P(10) + Ui.P(21) + Ui.P(2) + Ui.P(28) + Ui.P(8);
            b.CustomRow(delayRowH, (top, ix, iw) =>
            {
                b.Label("Задержка субтитров", 13.5f, false, t.Text, ix, top + Ui.P(10), Math.Max(Ui.P(100), iw - Ui.P(90)), Ui.P(21));
                var valLbl = b.Label(SubDelayText(s.SubDelay), 12f, true, t.Text2, ix + iw - Ui.P(90), top + Ui.P(10), Ui.P(90), Ui.P(21), ContentAlignment.MiddleRight);
                var sl = new Slider
                {
                    Max = 200,
                    Value = Math.Max(0, Math.Min(200, Math.Round((s.SubDelay + 10) * 10))),
                    TrackHeight = Ui.Pf(4),
                    ThumbRadius = Ui.Pf(6),
                    Height = Ui.P(28),
                    OpaqueBack = b.CardBg,
                    TooltipText = "Задержка субтитров",
                    TabStop = true
                };
                sl.ValueChangedWhileDragging += v =>
                {
                    double d = Math.Round((Math.Round(v) - 100) / 10.0, 1);
                    valLbl.Text = SubDelayText(d);
                };
                sl.ValueCommitted += v =>
                {
                    double snapped = Math.Round(v);
                    sl.SetValue(snapped);
                    double d = Math.Round((snapped - 100) / 10.0, 1);
                    valLbl.Text = SubDelayText(d);
                    s.SubDelay = d;
                    _main.OnSettingsChanged();
                };
                int sliderW = Math.Max(Ui.P(140), Math.Min(iw, Ui.P(440)));
                sl.SetBounds(ix, top + Ui.P(10) + Ui.P(21) + Ui.P(2), sliderW, Ui.P(28));
                b.Cont.Controls.Add(sl);
            });

            b.Section("Автозагрузка");
            b.Toggle("Подключать субтитры из папки", "Файлы субтитров с тем же именем, что и видео", s.AutoSubs, v => { s.AutoSubs = v; _main.OnSettingsChanged(); });
            b.Footer("Изменения сразу применяются к текущему видео · задержка помогает синхронизировать субтитры с озвучкой");
        }

        // ================= Tab: Онлайн-видео =================
        private void BuildOnline(Settings s, Theme t, Builder b)
        {
            b.Section("Качество");
            string[] qLabels = { "Авто", "720p", "1080p", "Макс." };
            string[] qVals = { "auto", "720", "1080", "best" };
            b.Choice("Качество онлайн-видео", "Поток выбирается yt-dlp при открытии ссылки", qLabels, Math.Max(0, Array.IndexOf(qVals, s.Quality)), i =>
            {
                s.Quality = qVals[i];
                _main.OnSettingsChanged();
            }, Ui.P(252));

            b.Section("Компоненты");
            // yt-dlp block
            int bh = Ui.P(34), gap = Ui.P(8);
            int statusH = Ui.P(36), detH = Ui.P(24);
            int ytH = Ui.P(12) + Ui.P(21) + Ui.P(2) + Ui.P(18) + Ui.P(10) + bh + Ui.P(10) + statusH + detH + Ui.P(4);
            b.CustomRow(ytH, (top, ix, iw) =>
            {
                int y = top + Ui.P(12);
                b.Label("Компонент yt-dlp", 13.5f, false, t.Text, ix, y, iw, Ui.P(21));
                y += Ui.P(21) + Ui.P(2);
                _lblYtVer = b.Label(YtVersionText(), 11.5f, false, t.Text3, ix, y, iw, Ui.P(18));
                y += Ui.P(18) + Ui.P(10);
                int bw = Math.Max(Ui.P(64), (iw - 2 * gap) / 3);
                _btnYtCheck = new ButtonEx { Text = "Проверить", TextSize = 12.5f };
                _btnYtUpdate = new ButtonEx { Text = "Обновить", TextSize = 12.5f };
                _btnYtRollback = new ButtonEx { Text = "Откатить", TextSize = 12.5f };
                _btnYtCheck.SetBounds(ix, y, bw, bh);
                _btnYtUpdate.SetBounds(ix + bw + gap, y, bw, bh);
                _btnYtRollback.SetBounds(ix + 2 * (bw + gap), y, bw, bh);
                _btnYtCheck.Click += (s2, e2) => StartYtCheck();
                _btnYtUpdate.Click += (s2, e2) => StartYtUpdate();
                _btnYtRollback.Click += (s2, e2) => StartYtRollback();
                b.Cont.Controls.Add(_btnYtCheck); b.Cont.Controls.Add(_btnYtUpdate); b.Cont.Controls.Add(_btnYtRollback);
                y += bh + Ui.P(10);
                _lblYtStatus = b.Label(_ytStatus, 11.5f, false, _ytError.Length > 0 ? t.Error : t.Text2, ix, y, iw, statusH, ContentAlignment.TopLeft, ellipsis: true);
                y += statusH;
                _lnkYtDetails = new LinkEx { Text = "Подробности" };
                _lnkYtDetails.SetBounds(ix + iw - Ui.P(120), y + Ui.P(2), Ui.P(120), Ui.P(20));
                _lnkYtDetails.Visible = _ytLog.Length > 0;
                _lnkYtDetails.Click += (s2, e2) =>
                {
                    _ytDetailsOpen = !_ytDetailsOpen;
                    _main.ShowLogDialog("Журнал yt-dlp", _ytLog);
                };
                b.Cont.Controls.Add(_lnkYtDetails);
            });
            // Auto-check cadence
            string[] auLabels = { "Никогда", "Раз в день", "Раз в неделю" };
            string[] auVals = { "never", "daily", "weekly" };
            b.Choice("Проверять обновления yt-dlp", "Проверка не скачивает обновление автоматически", auLabels, Math.Max(0, Array.IndexOf(auVals, s.YtDlpAutoUpdate)), i =>
            {
                s.YtDlpAutoUpdate = auVals[i];
                _main.OnSettingsChanged();
            }, 0);
            // FFmpeg block
            int ffSubH = Ui.P(34);
            int ffRowH = Ui.P(10) + Ui.P(21) + Ui.P(2) + ffSubH + Ui.P(10);
            b.CustomRow(ffRowH, (top, ix, iw) =>
            {
                int fwW = Math.Min(Ui.P(124), Math.Max(Ui.P(84), iw / 3));
                int leftW = Math.Max(Ui.P(100), iw - fwW - Ui.P(16));
                int y = top + Ui.P(10);
                b.Label("FFmpeg", 13.5f, false, t.Text, ix, y, leftW, Ui.P(21));
                _lblFfStatus = b.Label(FfmpegText(), 11.5f, false, t.Text3, ix, y + Ui.P(23), leftW, ffSubH, ContentAlignment.TopLeft);
                _btnFfInstall = new ButtonEx { Text = "Установить", TextSize = 12.5f };
                _btnFfInstall.SetBounds(ix + iw - fwW, top + (ffRowH - Ui.P(34)) / 2, fwW, Ui.P(34));
                _btnFfInstall.Visible = string.IsNullOrEmpty(_main.Yt.FfmpegPath) && !_ffBusy;
                _btnFfInstall.Click += (s2, e2) => StartFfmpegInstall();
                b.Cont.Controls.Add(_btnFfInstall);
            });
        }

        // ================= Tab: Окно и Проводник =================
        private void BuildWindow(Settings s, Theme t, Builder b)
        {
            b.Section("Поведение окна");
            b.Toggle("Закрывать в два клика", "Первый клик по × возвращает на главную, повторный — закрывает плеер", s.CloseToHome, v => { s.CloseToHome = v; _main.OnSettingsChanged(); });
            b.Toggle("Оставлять в трее", "При закрытии Ultra остаётся работать в трее — клик по значку мгновенно возвращает окно", s.MinimizeToTray, v => { s.MinimizeToTray = v; _main.OnSettingsChanged(); });

            b.Section("Запуск");
            b.Toggle("Запускать вместе с Windows", "Автозагрузка для текущего пользователя — без прав администратора", s.AutoStart, v =>
            {
                s.AutoStart = v;
                try { AutoStart.Set(v); }
                catch (Exception ex)
                {
                    s.AutoStart = AutoStart.IsEnabled();
                    _main.Toast("Не удалось изменить автозагрузку: " + ex.Message, 3200, true);
                }
                _main.OnSettingsChanged();
            });
            b.Toggle("Запускать свёрнутым в трей", "При запуске без файла окно не показывается — Ultra ждёт в трее", s.StartMinimized, v =>
            {
                s.StartMinimized = v;
                _main.OnSettingsChanged();
            });

            b.Section("Приложение по умолчанию");
            string intro = "Ultra может открывать видео и аудио прямо из Проводника. Windows разрешает смену приложения по умолчанию только с вашего подтверждения.";
            var fIntro = Ui.Font(11.5f);
            int introH = Builder.WrapHeight(intro, fIntro, b.InnerW);
            b.CustomRow(Ui.P(10) + introH + Ui.P(10), (top, ix, iw) =>
            {
                b.Label(intro, 11.5f, false, t.Text3, ix, top + Ui.P(10), iw, introH, ContentAlignment.TopLeft);
            });
            b.Toggle("Добавить Ultra в список приложений для медиафайлов", "Видео и аудио: MP4, MKV, MP3, FLAC и ещё 28 форматов", s.RegisterFiles, v =>
            {
                s.RegisterFiles = v;
                try { if (v) Assoc.RegisterAll(); else Assoc.UnregisterAll(); } catch { }
                _main.OnSettingsChanged();
                UpdateAssocUi();
            });
            int btnW = Math.Min(Math.Max(Ui.P(280), Builder.TextWidth("Приложения по умолчанию Windows", Ui.Font(12.5f)) + Ui.P(32)), b.InnerW);
            b.CustomRow(Ui.P(10) + Ui.P(34) + Ui.P(10), (top, ix, iw) =>
            {
                _btnAssoc = new ButtonEx { Text = "Приложения по умолчанию Windows", TextSize = 12.5f };
                _btnAssoc.SetBounds(ix, top + Ui.P(10), btnW, Ui.P(34));
                _btnAssoc.Click += (s2, e2) =>
                {
                    try { if (s.RegisterFiles && !Assoc.IsInstalled()) Assoc.RegisterAll(); } catch { }
                    Assoc.OpenDefaultAppsSettings();
                };
                b.Cont.Controls.Add(_btnAssoc);
            });
            var fAssoc = Ui.Font(11.5f);
            int assocH = Ui.P(18);
            foreach (var st in new[]
            {
                "Ultra зарегистрирован. Чтобы назначить его по умолчанию, откройте параметры Windows и выберите Ultra.",
                "Ultra не зарегистрирован.",
                "Ultra всё ещё зарегистрирован в системе — выключите переключатель, чтобы убрать.",
                "Регистрация отключена."
            }) assocH = Math.Max(assocH, Builder.WrapHeight(st, fAssoc, b.InnerW));
            assocH += Ui.P(2);
            b.CustomRow(Ui.P(2) + assocH + Ui.P(12), (top, ix, iw) =>
            {
                _lblAssocStatus = b.Label(AssocStatusText(), 11.5f, false, t.Text3, ix, top + Ui.P(2), iw, assocH, ContentAlignment.TopLeft);
            });
        }

        // ================= Tab: MCP-сервер =================
        private void BuildMcp(Settings s, Theme t, Builder b)
        {
            b.Section("Сервер");
            b.Toggle("MCP-сервер", "Локальный канал для ИИ-ассистентов (Multitool, OpenCode и других MCP-клиентов): состояние плеера и управление воспроизведением", s.McpServer, v =>
            {
                s.McpServer = v;
                _main.OnSettingsChanged();
            });

            b.Section("Подключение");
            string intro = "Скопируйте конфигурацию и добавьте её в раздел mcp настроек MCP-клиента (в Multitool — mcp, в OpenCode — mcp.servers). Ultra должен быть запущен, а MCP-сервер включён.";
            var fIntro = Ui.Font(11.5f);
            int introH = Builder.WrapHeight(intro, fIntro, b.InnerW);
            b.CustomRow(Ui.P(10) + introH + Ui.P(8), (top, ix, iw) =>
            {
                b.Label(intro, 11.5f, false, t.Text3, ix, top + Ui.P(10), iw, introH, ContentAlignment.TopLeft);
            });

            string snippet = McpConfigSnippet();
            var fMono = Ui.Mono(11f);
            int codeTextH = Builder.WrapHeight(snippet, fMono, b.InnerW - Ui.P(24));
            int codeH = codeTextH + Ui.P(20);
            b.CustomRow(Ui.P(10) + codeH + Ui.P(10), (top, ix, iw) =>
            {
                var code = new CodeBlock
                {
                    Text = snippet,
                    BoxBack = t.Dark ? Ui.Blend(t.Surface, t.Bg, 0.45f) : t.SurfaceHi,
                    BoxBorder = t.Border,
                    TextColor = t.Text
                };
                code.SetBounds(ix, top + Ui.P(10), iw, codeH);
                b.Cont.Controls.Add(code);
            });

            int btnW = Math.Min(Math.Max(Ui.P(200), Builder.TextWidth("Скопировать конфиг", Ui.Font(12.5f)) + Ui.P(36)), b.InnerW);
            b.CustomRow(Ui.P(10) + Ui.P(34) + Ui.P(10), (top, ix, iw) =>
            {
                var btn = new ButtonEx { Text = "Скопировать конфиг", TextSize = 12.5f, Primary = true };
                btn.SetBounds(ix, top + Ui.P(10), btnW, Ui.P(34));
                btn.Click += (s2, e2) =>
                {
                    try
                    {
                        Clipboard.SetText(snippet);
                        _main.Toast("Конфиг MCP скопирован в буфер обмена");
                    }
                    catch { _main.Toast("Не удалось скопировать конфиг"); }
                };
                b.Cont.Controls.Add(btn);
            });
        }

        private static string JsonEsc(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"");

        private static string FindNodeExe()
        {
            try
            {
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                foreach (var raw in path.Split(Path.PathSeparator))
                {
                    string dir = raw.Trim().Trim('"');
                    if (dir.Length == 0) continue;
                    try
                    {
                        string exe = Path.Combine(dir, "node.exe");
                        if (File.Exists(exe)) return exe;
                    }
                    catch { }
                }
            }
            catch { }
            return "node";
        }

        private static string FindMcpScript()
        {
            try
            {
                string root = Settings.PortableRoot ?? "";
                string installed = Path.Combine(root, "mcp", "mcp-server.mjs");
                if (File.Exists(installed)) return installed;
                // Dev/dist layout: <repo>\dist\Ultra\Ultra.exe → <repo>\tools\mcp-server.mjs
                string repo = Path.GetFullPath(Path.Combine(root, "..", "..", "tools", "mcp-server.mjs"));
                if (File.Exists(repo)) return repo;
                return installed;
            }
            catch { return "mcp-server.mjs"; }
        }

        private static string McpConfigSnippet()
        {
            string node = FindNodeExe();
            string script = FindMcpScript();
            var sb = new StringBuilder();
            sb.Append("\"ultra\": {\n");
            sb.Append("  \"type\": \"local\",\n");
            sb.Append("  \"command\": [\n");
            sb.Append("    \"").Append(JsonEsc(node)).Append("\",\n");
            sb.Append("    \"").Append(JsonEsc(script)).Append("\"\n");
            sb.Append("  ],\n");
            sb.Append("  \"enabled\": true\n");
            sb.Append("}");
            return sb.ToString();
        }

        // ================= Tab: Обновления Ultra =================
        private void BuildUpdates(Settings s, Theme t, Builder b)
        {
            b.Section("Обновление приложения");
            int gapU = Ui.P(8), bhU = Ui.P(34);
            int statusH = Ui.P(48), linkH = Ui.P(24);
            int updH = Ui.P(12) + statusH + Ui.P(10) + bhU + Ui.P(10) + linkH + Ui.P(8);
            b.CustomRow(updH, (top, ix, iw) =>
            {
                int y = top + Ui.P(12);
                _lblUpdStatus = b.Label("", 12f, false, t.Text2, ix, y, iw, statusH, ContentAlignment.TopLeft, ellipsis: true);
                y += statusH + Ui.P(10);
                int bwU = Math.Max(Ui.P(110), (iw - gapU) / 2);
                _btnUpdCheck = new ButtonEx { Text = "Проверить обновления", TextSize = 12.5f };
                _btnUpdInstall = new ButtonEx { Text = "Скачать и установить", TextSize = 12.5f, Primary = true };
                _btnUpdCheck.SetBounds(ix, y, bwU, bhU);
                _btnUpdInstall.SetBounds(ix + bwU + gapU, y, Math.Min(bwU, Math.Max(Ui.P(90), iw - bwU - gapU)), bhU);
                _btnUpdCheck.Click += (s2, e2) => _main.StartUpdateCheck(true);
                _btnUpdInstall.Click += (s2, e2) => _main.StartUpdateInstall();
                b.Cont.Controls.Add(_btnUpdCheck); b.Cont.Controls.Add(_btnUpdInstall);
                y += bhU + Ui.P(10);
                _lnkUpdNotes = new LinkEx { Text = "Что нового в этой версии" };
                int lw = Math.Min(Ui.P(260), iw);
                _lnkUpdNotes.SetBounds(ix + iw - lw, y, lw, Ui.P(22));
                _lnkUpdNotes.Click += (s2, e2) =>
                {
                    var info = _main.UpdateInfo;
                    if (info != null && !string.IsNullOrEmpty(info.Notes))
                        _main.ShowLogDialog("Ultra " + info.Version + " — что нового", info.Notes);
                };
                b.Cont.Controls.Add(_lnkUpdNotes);
            });
            b.Toggle("Проверять обновления автоматически", "Ultra раз в сутки спрашивает GitHub Releases при запуске", s.AutoCheckUpdates, v =>
            {
                s.AutoCheckUpdates = v;
                _main.OnSettingsChanged();
            });
        }

        // ================= Tab: Транскрибация =================
        private static string Plural(int n, string one, string few, string many)
        {
            int m100 = n % 100, m10 = n % 10;
            if (m100 >= 11 && m100 <= 14) return many;
            if (m10 == 1) return one;
            if (m10 >= 2 && m10 <= 4) return few;
            return many;
        }

        private static string ModelsSummaryText()
        {
            TinyAsr.GetModelsStats(out int models, out long bytes);
            const string bundled = "Английская, русская и украинская модели встроены в Ultra и работают сразу после установки.";
            if (models <= 0 && bytes <= 0)
                return bundled + " Модели для остальных языков скачаются автоматически при первом распознавании.";
            string size = bytes > 0 ? " · " + TinyAsr.FormatSize(bytes) : "";
            return "Дополнительно загружено: " + models + " " + Plural(models, "модель", "модели", "моделей") + size +
                   ". " + bundled + " После удаления дополнительные модели скачаются заново при необходимости.";
        }

        private static string CacheSummaryText()
        {
            TinyAsr.GetCacheStats(out int files, out long bytes);
            if (files <= 0) return "Кеш пуст";
            return files + " " + Plural(files, "файл", "файла", "файлов") + " · " + TinyAsr.FormatSize(bytes);
        }

        private void BuildTranscribe(Settings s, Theme t, Builder b)
        {
            b.Section("Распознавание речи");
            b.Toggle("Разбивать текст на абзацы", "Смысловые абзацы в длинных расшифровках (модель tinypar, ≈700 КБ)", s.TranscribePara, v =>
            {
                s.TranscribePara = v;
                _main.OnSettingsChanged();
            });
            DangerRow(b, t, _armModels, "Удалить дополнительные модели", ModelsSummaryText(), () =>
            {
                long freed = TinyAsr.ClearModels();
                _main.Toast("Дополнительные модели удалены: освобождено " + TinyAsr.FormatSize(freed));
                Rebuild();
            });

            b.Section("Кеш расшифровок");
            b.Toggle("Автоматически очищать кеш", "Удалять расшифровки старше 90 дней при запуске Ultra и перед новым распознаванием", s.TranscribeAutoClean, v =>
            {
                s.TranscribeAutoClean = v;
                _main.OnSettingsChanged();
            });
            string cacheSub = CacheSummaryText();
            string cachePath = TinyAsr.CacheDir;
            int rowH = Ui.P(10) + Ui.P(21) + Ui.P(2) + Ui.P(18) + Ui.P(2) + Ui.P(18) + Ui.P(10);
            b.CustomRow(rowH, (top, ix, iw) =>
            {
                int y = top + Ui.P(10);
                b.Label("Папка кеша", 13.5f, false, t.Text, ix, y, Math.Max(Ui.P(80), iw - Ui.P(130)), Ui.P(21));
                var lnkOpen = new LinkEx { Text = "Открыть папку" };
                lnkOpen.SetBounds(ix + iw - Ui.P(130), y, Ui.P(130), Ui.P(21));
                lnkOpen.Click += (s2, e2) =>
                {
                    try
                    {
                        Directory.CreateDirectory(TinyAsr.CacheDir);
                        System.Diagnostics.Process.Start("explorer.exe", "\"" + TinyAsr.CacheDir + "\"");
                    }
                    catch { }
                };
                b.Cont.Controls.Add(lnkOpen);
                y += Ui.P(21) + Ui.P(2);
                b.Label(cacheSub, 12f, false, t.Text2, ix, y, iw, Ui.P(18));
                y += Ui.P(18) + Ui.P(2);
                b.Label(cachePath, 11.5f, false, t.Text3, ix, y, iw, Ui.P(18), ContentAlignment.MiddleLeft, ellipsis: true);
            });
            DangerRow(b, t, _armCache, "Очистить кеш расшифровок", "Удалить все сохранённые расшифровки (SRT и TXT) из папки кеша. Файлы, которые вы сохранили в свои папки, останутся.", () =>
            {
                long freed = TinyAsr.ClearCache();
                _main.Toast("Кеш очищен: освобождено " + TinyAsr.FormatSize(freed));
                Rebuild();
            });
            b.Footer("TinyASR · распознавание речи выполняется локально на этом компьютере");
        }

        // ================= Tab: Данные =================
        private void BuildData(Settings s, Theme t, Builder b)
        {
            b.Section("Хранение");
            string storageDesc = "Настройки, история и позиции хранятся только на этом компьютере:";
            var fDesc = Ui.Font(11.5f);
            int sdH = Builder.WrapHeight(storageDesc, fDesc, b.InnerW);
            b.CustomRow(Ui.P(12) + sdH + Ui.P(4) + Ui.P(20) + Ui.P(10), (top, ix, iw) =>
            {
                int y = top + Ui.P(12);
                b.Label(storageDesc, 11.5f, false, t.Text3, ix, y, iw, sdH, ContentAlignment.TopLeft);
                y += sdH + Ui.P(4);
                b.Label(s.DataDir ?? "", 12f, false, t.Text2, ix, y, iw, Ui.P(20), ContentAlignment.MiddleLeft, ellipsis: true);
            });

            b.Section("Очистка и сброс");
            DangerRow(b, t, _armHistory, "Очистить историю", "Недавние файлы и сохранённые позиции просмотра", () =>
            {
                Store.ClearRecent();
                Store.Positions.Clear();
                Store.SavePositions();
                _main.OnHistoryCleared();
                _main.Toast("История очищена");
            });
            DangerRow(b, t, _armReset, "Сбросить настройки", "Вернуть все параметры к значениям по умолчанию", () =>
            {
                s.ResetDefaults();
                AutoStart.Apply(false);
                _main.OnSettingsChanged();
                Rebuild();
                _main.Toast("Настройки сброшены");
            });
            b.Footer("Ultra " + Settings.AppVersion + " · движок libmpv · онлайн-видео: yt-dlp");
        }

        private void DangerRow(Builder b, Theme t, ArmedButton a, string title, string sub, Action onConfirm)
        {
            var fBtn = Ui.Font(12.5f);
            int btnW = Math.Min(b.InnerW, Math.Max(Ui.P(170), Math.Max(Builder.TextWidth(a.Idle, fBtn), Builder.TextWidth(a.Armed, fBtn)) + Ui.P(34)));
            var fSub = Ui.Font(11.5f);
            int leftW = Math.Max(Ui.P(120), b.InnerW - btnW - Ui.P(16));
            int subH = string.IsNullOrEmpty(sub) ? 0 : Builder.WrapHeight(sub, fSub, leftW) + Ui.P(2);
            int titleH = Ui.P(21);
            int contentH = titleH + subH;
            int padV = Ui.P(12);
            int rowH = Math.Max(Ui.P(58), contentH + 2 * padV);
            b.CustomRow(rowH, (top, ix, iw) =>
            {
                int ty = top + (rowH - contentH) / 2;
                b.Label(title, 13.5f, false, t.Text, ix, ty, leftW, titleH);
                if (!string.IsNullOrEmpty(sub)) b.Label(sub, 11.5f, false, t.Text3, ix, ty + titleH, leftW, subH, ContentAlignment.TopLeft);
                var btn = new ButtonEx { Text = a.Idle, TextSize = 12.5f };
                btn.SetBounds(ix + iw - btnW, top + (rowH - Ui.P(34)) / 2, btnW, Ui.P(34));
                btn.Click += (s2, e2) => ArmClick(a, onConfirm);
                b.Cont.Controls.Add(btn);
                a.Btn = btn;
                if (a == _armHistory) _btnClearHistory = btn;
                else if (a == _armReset) _btnReset = btn;
                else if (a == _armModels) _btnModels = btn;
                else if (a == _armCache) _btnCache = btn;
            });
        }

        // ================= Update UI state =================
        /// <summary>Refreshes the «Обновления Ultra» block from MainForm's update state.</summary>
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
            if (_lnkUpdNotes != null && !_lnkUpdNotes.IsDisposed)
                _lnkUpdNotes.Visible = _main.UpdateInfo != null && !string.IsNullOrEmpty(_main.UpdateInfo.Notes) && !_main.UpdateDownloading;
        }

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

        // ================= yt-dlp actions =================
        private void StartYtCheck()
        {
            if (_ytBusy) return;
            _ytBusy = true; _ytStatus = "Проверка доступной версии…"; _ytError = ""; _ytLog = ""; UpdateYtUi();
            var yt = _main.Yt;
            System.Threading.Tasks.Task.Run(() =>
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
            System.Threading.Tasks.Task.Run(() =>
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
            System.Threading.Tasks.Task.Run(() =>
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
            System.Threading.Tasks.Task.Run(() =>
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

        // ================= Painting =================
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            if (t == null) return;
            g.Clear(t.Bg);
            var f = Ui.Font(t.Strofy ? 21f : 20f, FontStyle.Bold);
            Ui.DrawText(g, "Настройки", f, t.Text, new RectangleF(_blockX, 0, Math.Max(10, _blockW - Ui.P(48)), _headerH), Ui.SfLeft);
            var fv = t.Strofy ? Ui.Mono(10.5f) : Ui.Font(11f);
            Ui.DrawText(g, "Ultra " + Settings.AppVersion, fv, t.Text3, new RectangleF(_blockX, Height - Ui.P(28), Ui.P(226), Ui.P(18)), Ui.SfLeft);
        }

        // ================= Row / card builder =================
        private sealed class Builder
        {
            public readonly MainForm Main;
            public readonly Panel Cont;
            public readonly Theme T;
            public readonly Color PageBg, CardBg;
            public readonly int W, Pad, Cw, InnerX, InnerW;
            public int Y;
            public readonly List<RectangleF> Cards = new List<RectangleF>();
            public readonly List<RectangleF> Dividers = new List<RectangleF>();
            private bool _inCard, _hasRows, _anySection;
            private int _cardTop;

            public Builder(MainForm main, Panel cont, Theme t, Color pageBg, Color cardBg, int viewportW)
            {
                Main = main; Cont = cont; T = t; PageBg = pageBg; CardBg = cardBg; W = viewportW;
                Pad = Ui.P(4);
                Cw = Math.Max(Ui.P(200), W - 2 * Pad);
                InnerX = Pad + Ui.P(16);
                InnerW = Math.Max(Ui.P(140), Cw - Ui.P(32));
                Y = Ui.P(10);
            }

            public static int WrapHeight(string text, Font f, int width)
            {
                if (string.IsNullOrEmpty(text) || width <= 0) return 0;
                var sz = TextRenderer.MeasureText(text, f, new Size(width, int.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                return sz.Height;
            }

            public static int TextWidth(string text, Font f)
            {
                if (string.IsNullOrEmpty(text)) return 0;
                return TextRenderer.MeasureText(text, f, new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
            }

            public Label Label(string text, float size, bool bold, Color color, int x, int y, int w, int h,
                ContentAlignment align = ContentAlignment.MiddleLeft, bool mono = false, bool ellipsis = false)
            {
                var f = mono ? Ui.Mono(size, bold ? FontStyle.Bold : FontStyle.Regular) : Ui.Font(size, bold ? FontStyle.Bold : FontStyle.Regular);
                var l = new Label
                {
                    Text = text ?? "", Font = f, ForeColor = color, BackColor = _inCard ? CardBg : PageBg,
                    AutoSize = false, Location = new Point(x, y), Size = new Size(Math.Max(1, w), Math.Max(1, h)),
                    TextAlign = align, UseMnemonic = false, AutoEllipsis = ellipsis
                };
                Cont.Controls.Add(l);
                return l;
            }

            public void Section(string title)
            {
                if (_inCard) EndCard();
                Y += _anySection ? Ui.P(18) : Ui.P(2);
                _anySection = true;
                if (T.Strofy)
                    Label(title.ToUpperInvariant(), 10.5f, true, T.Text3, Pad + Ui.P(4), Y, Cw - Ui.P(8), Ui.P(22), ContentAlignment.MiddleLeft, mono: true);
                else
                    Label(title, 12f, true, T.Text3, Pad + Ui.P(4), Y, Cw - Ui.P(8), Ui.P(22));
                Y += Ui.P(26);
                _cardTop = Y;
                _inCard = true;
                _hasRows = false;
                Y += Ui.P(4);
            }

            public void EndCard()
            {
                if (!_inCard) return;
                int bottom = Y + Ui.P(4);
                Cards.Add(new RectangleF(Pad, _cardTop, Cw, bottom - _cardTop));
                _inCard = false;
                _hasRows = false;
                Y = bottom + Ui.P(4);
            }

            public void Finish()
            {
                if (_inCard) EndCard();
                Y += Ui.P(16);
            }

            public void Footer(string text)
            {
                if (_inCard) EndCard();
                Y += Ui.P(8);
                Label(text, 11f, false, T.Text3, Pad, Y, Cw, Ui.P(22), ContentAlignment.MiddleCenter);
                Y += Ui.P(22);
            }

            private void RowStart()
            {
                if (_hasRows) Dividers.Add(new RectangleF(InnerX, Y, InnerW, 1));
                _hasRows = true;
            }

            public CheckBoxEx Toggle(string title, string sub, bool value, Action<bool> onChange)
            {
                RowStart();
                var fSub = Ui.Font(11.5f);
                int cbSize = Ui.P(24);
                int leftW = Math.Max(Ui.P(120), InnerW - cbSize - Ui.P(16));
                int titleH = Ui.P(21);
                int subH = string.IsNullOrEmpty(sub) ? 0 : WrapHeight(sub, fSub, leftW) + Ui.P(2);
                int contentH = titleH + subH;
                int padV = Ui.P(10);
                int rowH = Math.Max(Ui.P(46), contentH + 2 * padV);
                int top = Y + (rowH - contentH) / 2;
                var lbl = Label(title, 13.5f, false, T.Text, InnerX, top, leftW, titleH);
                Label sl = null;
                if (!string.IsNullOrEmpty(sub))
                    sl = Label(sub, 11.5f, false, T.Text3, InnerX, top + titleH, leftW, subH, ContentAlignment.TopLeft);
                var cb = new CheckBoxEx { Location = new Point(InnerX + InnerW - cbSize, Y + (rowH - cbSize) / 2), Size = new Size(cbSize, cbSize), TabStop = true };
                cb.SetChecked(value);
                cb.CheckedChanged += v => onChange?.Invoke(v);
                if (onChange != null)
                {
                    // The whole row is clickable, not just the small check box.
                    lbl.Cursor = Cursors.Hand; lbl.Click += (s2, e2) => cb.SetChecked(!cb.Checked, true);
                    if (sl != null) { sl.Cursor = Cursors.Hand; sl.Click += (s2, e2) => cb.SetChecked(!cb.Checked, true); }
                }
                Cont.Controls.Add(cb);
                Y += rowH;
                return cb;
            }

            private SegmentedControl MakeSegmented(string[] items, int selected, Action<int> onChange, int x, int y, int w, int h)
            {
                var sc = new SegmentedControl { Location = new Point(x, y), Size = new Size(w, h), Font = Ui.Font(12.5f) };
                sc.SetItems(items, selected);
                sc.SelectionChanged += i => onChange?.Invoke(i);
                Cont.Controls.Add(sc);
                return sc;
            }

            /// <summary>Labelled option selector. segW &lt; 0 → default right-aligned segment width;
            /// 0 → segments span the full row width under the caption; &gt; 0 → explicit width.</summary>
            public SegmentedControl Choice(string title, string sub, string[] items, int selected, Action<int> onChange, int segW = -1)
            {
                RowStart();
                var fSub = Ui.Font(11.5f);
                int segH = Ui.P(34);
                int padV = Ui.P(10);
                int titleH = Ui.P(21);
                if (segW < 0) segW = Ui.P(252);
                if (segW > 0)
                {
                    int leftW = Math.Max(Ui.P(120), InnerW - segW - Ui.P(16));
                    int subH = string.IsNullOrEmpty(sub) ? 0 : WrapHeight(sub, fSub, leftW) + Ui.P(2);
                    int contentH = titleH + subH;
                    int rowH = Math.Max(Ui.P(54), Math.Max(contentH, segH) + 2 * padV);
                    int top = Y + (rowH - contentH) / 2;
                    Label(title, 13.5f, false, T.Text, InnerX, top, leftW, titleH);
                    if (!string.IsNullOrEmpty(sub)) Label(sub, 11.5f, false, T.Text3, InnerX, top + titleH, leftW, subH, ContentAlignment.TopLeft);
                    var sc = MakeSegmented(items, selected, onChange, InnerX + InnerW - segW, Y + (rowH - segH) / 2, segW, segH);
                    Y += rowH;
                    return sc;
                }
                else
                {
                    int subH = string.IsNullOrEmpty(sub) ? 0 : WrapHeight(sub, fSub, InnerW) + Ui.P(2);
                    int top = Y + padV;
                    Label(title, 13.5f, false, T.Text, InnerX, top, InnerW, titleH);
                    if (!string.IsNullOrEmpty(sub)) Label(sub, 11.5f, false, T.Text3, InnerX, top + titleH, InnerW, subH, ContentAlignment.TopLeft);
                    int segY = top + titleH + subH + Ui.P(10);
                    var sc = MakeSegmented(items, selected, onChange, InnerX, segY, InnerW, segH);
                    Y = segY + segH + padV;
                    return sc;
                }
            }

            public void Accent(string title, string selected, Action<string> onChange)
            {
                RowStart();
                int dotsW = Ui.P(152), dotsH = Ui.P(32), rowH = Ui.P(52);
                Label(title, 13.5f, false, T.Text, InnerX, Y, InnerW - dotsW - Ui.P(16), rowH);
                var dots = new AccentDots(selected) { Location = new Point(InnerX + InnerW - dotsW, Y + (rowH - dotsH) / 2), Size = new Size(dotsW, dotsH) };
                dots.Changed += name => onChange?.Invoke(name);
                Cont.Controls.Add(dots);
                Y += rowH;
            }

            public void CustomRow(int height, Action<int, int, int> build)
            {
                RowStart();
                build?.Invoke(Y, InnerX, InnerW);
                Y += height;
            }
        }
    }

    /// <summary>Vertical tab list of the settings overlay: icon + label rows, keyboard and mouse navigation.</summary>
    internal sealed class SettingsTabRail : Control
    {
        public string[] Titles = new string[0];
        public string[] Glyphs = new string[0];
        public int Selected;
        public event Action<int> SelectedChanged;
        private int _hover = -1;

        public SettingsTabRail()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Current != null ? Theme.Current.Bg : Color.FromArgb(0x11, 0x12, 0x15);
            TabStop = true;
        }

        private int ItemH => Ui.P(40);
        private int Gap => Ui.P(4);
        private int Count => Math.Min(Titles?.Length ?? 0, Glyphs?.Length ?? 0);

        public void SetSelected(int idx)
        {
            if (idx < 0 || idx >= Titles.Length) return;
            if (Selected == idx) return;
            Selected = idx;
            Invalidate();
        }

        private RectangleF ItemRect(int i) => new RectangleF(0, i * (ItemH + Gap), Width, ItemH);

        private int Hit(Point p)
        {
            int n = Count;
            for (int i = 0; i < n; i++) if (ItemRect(i).Contains(p)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = Hit(e.Location);
            if (h != _hover) { _hover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hover != -1) { _hover = -1; Cursor = Cursors.Default; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int h = Hit(e.Location);
                if (h >= 0)
                {
                    Focus();
                    if (h != Selected) { Selected = h; Invalidate(); SelectedChanged?.Invoke(h); }
                    return;
                }
            }
            base.OnMouseDown(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down || keyData == Keys.Left || keyData == Keys.Right || keyData == Keys.Home || keyData == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            int n = Count;
            if (n > 0)
            {
                int ni = Selected;
                if (e.KeyCode == Keys.Down || e.KeyCode == Keys.Right) ni = Math.Min(n - 1, Selected + 1);
                else if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Left) ni = Math.Max(0, Selected - 1);
                else if (e.KeyCode == Keys.Home) ni = 0;
                else if (e.KeyCode == Keys.End) ni = n - 1;
                if (ni != Selected)
                {
                    Selected = ni; Invalidate(); SelectedChanged?.Invoke(ni); e.Handled = true;
                    return;
                }
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; Ui.HighQuality(g);
            var t = Theme.Current;
            if (t == null) return;
            int n = Count;
            for (int i = 0; i < n; i++)
            {
                var r = ItemRect(i);
                bool sel = i == Selected;
                bool hot = i == _hover && !sel;
                float rad = Ui.Pf(t.Strofy ? 8 : 10);
                Color fgTitle, fgIcon;
                if (sel)
                {
                    if (t.Strofy) { Ui.FillRound(g, t.SurfaceHi2, r, rad); fgTitle = t.Text; fgIcon = t.Text; }
                    else { Ui.FillRound(g, Ui.WithAlpha(t.Accent, t.Dark ? 44 : 28), r, rad); fgTitle = t.Accent; fgIcon = t.Accent; }
                }
                else if (hot)
                {
                    Ui.FillRound(g, t.Strofy ? t.SurfaceHi : Ui.WithAlpha(t.Text, t.Dark ? 16 : 12), r, rad);
                    fgTitle = t.Text; fgIcon = t.Text2;
                }
                else { fgTitle = t.Text2; fgIcon = t.Text3; }
                Ico.Draw(g, Glyphs[i], fgIcon, r.X + Ui.Pf(23), r.Y + r.Height / 2f, Ui.Pf(18));
                var f = Ui.Font(13f, sel ? FontStyle.Bold : FontStyle.Regular);
                Ui.DrawText(g, Titles[i], f, fgTitle, new RectangleF(r.X + Ui.Pf(38), r.Y, Math.Max(10, r.Width - Ui.Pf(46)), r.Height), Ui.SfLeft);
                if (Focused && ShowFocusCues && sel)
                    Ui.StrokeRound(g, t.Strofy ? t.Text : t.Accent, new RectangleF(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), rad, 1.5f);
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
