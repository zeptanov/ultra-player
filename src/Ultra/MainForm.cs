using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Native;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    internal sealed partial class MainForm : Form
    {
        public int RepeatMode => _repeatMode;
        public bool Shuffle => _shuffle;
        private const int WM_DROPFILES = 0x0233;

        // controls
        private TopBar _topBar;
        private HomeScreen _home;
        private AudioScreen _audio;
        private StatusScreen _status;
        private VideoSurface _video;
        private ControlBar _videoBar;
        private ControlBar _audioBar;
        private QueuePanel _queuePanel;
        private SettingsPanel _settingsPanel;
        private CaptureShield _captureShield;
        private CompactForm _compact;
        private UrlDialog _urlDialog;

        // timers
        private readonly System.Windows.Forms.Timer _uiTimer = new System.Windows.Forms.Timer { Interval = 80 };
        private readonly System.Windows.Forms.Timer _overlayTimer = new System.Windows.Forms.Timer { Interval = 100 };
        private System.Windows.Forms.Timer _saveTimer;

        // window state
        private bool _fullscreen;
        private bool _compactMode;
        private Rectangle _preFsBounds;
        private FormWindowState _preFsState;
        private Rectangle _preCompactBounds;
        private FormWindowState _preCompactState;
        private bool _kbMode;
        private bool _ready;
        private bool _fatal;
        private bool _exiting;
        private bool _addedFilter;

        // tray («Оставлять в трее»)
        private bool _trayAdded;
        private bool _hiddenToTray;
        private FormWindowState _trayPrevState;
        private bool _trayBalloonShown;
        private readonly int _taskbarCreatedMsg = (int)NativeMethods.RegisterWindowMessage("TaskbarCreated");

        // stage
        private bool _showHome = true;
        private bool _audioMode;
        private bool _statusVisible;
        private bool _playlistVisible;
        private bool _settingsVisible;
        private bool _settingsBuilding;

        // overlay
        private bool _overlayVisible = true;
        private bool _overlayHover;
        private bool _cursorHidden;
        private DateTime _overlayDeadline = DateTime.Now.AddSeconds(2.5);
        private DateTime _cursorDeadline = DateTime.Now.AddSeconds(3);

        // transport cache for UI refresh
        private bool _lastPaused = true, _lastEnded, _lastMuted;
        private double _lastSpeed = -1, _lastVol = -1;
        private int _lastSubsState = -1;

        // startup
        private string _startupTarget;
        private bool _startupCompact;
        private bool _startupMinimized;
        private bool _startHidden;      // no target + StartMinimized: never show the window on launch
        private bool _startHiddenHandled;
        private bool _startupInitDone;

        // public state
        public Player Player { get; private set; }
        public YtDlp Yt { get; private set; }
        public Settings S => Settings.Current;
        public bool IsFullscreen => _fullscreen;
        public bool IsCompactMode => _compactMode;
        /// <summary>The title-bar home button is always shown (active on the home screen, inactive when settings are open).</summary>
        public bool ShowHomeButton => true;
        /// <summary>True while the home stage is behind the overlays (ignores the settings overlay).</summary>
        public bool IsHomeStage => _showHome || _current == null;
        /// <summary>Home and settings behave like two tabs: only one of them is highlighted at a time.</summary>
        public bool IsHomeActive => IsHomeStage && !_settingsVisible;
        /// <summary>Окно закреплено поверх всех окон (кнопка-булавка в верхней панели).</summary>
        public bool AlwaysOnTop => TopMost;
        public bool PlaylistVisible => _playlistVisible;
        public bool SettingsVisible => _settingsVisible;
        public bool AnimationsEnabled => !S.LiteMode;
        public bool PlayerPaused => Player == null || Player.Paused;
        public int PlaylistCount => _queue.Count;
        public bool CanNext => _queue.Count > 1 && _queueIndex >= 0 && (_queueIndex < _queue.Count - 1 || _repeatMode == 1);
        public bool CanPrev => _queue.Count > 1 && _queueIndex >= 0 && (_queueIndex > 0 || _repeatMode == 1);
        public bool CurrentIsOnline => _current != null && _current.IsOnline;
        public bool HasSubtitleTracks => Player != null && Player.SubTrackCount > 0;
        public bool SubtitlesOn => Player != null && Player.SubTrackCount > 0 && Player.SubsVisible && Player.CurrentSubId >= 0;
        public string LastError => _lastError;
        public RecentEntry[] RecentEntries => _recentCache;
        public string CompactTitle => _compactTitle;
        public string CompactArtist => _compactArtist;
        public Bitmap AudioCoverBitmap => _audioCover;

        public double BufferedPercent
        {
            get
            {
                var p = Player;
                if (p == null || p.Duration <= 0) return 0;
                return Math.Min(100, Math.Max(0, (p.Time + Math.Max(0, p.DemuxCacheSec)) / p.Duration * 100));
            }
        }
        public string WindowTitleText => _current == null ? "" : (_current.Title ?? Path.GetFileNameWithoutExtension(_current.Source));
        public string DurationTooltip
        {
            get
            {
                var p = Player;
                if (p == null || p.Duration <= 0) return "Длительность неизвестна";
                return "Длительность: " + Fmt.Time(p.Duration);
            }
        }

        public MainForm(string[] args)
        {
            Perf.Mark("MainForm ctor start");
            var sm = S;
            Text = "Ultra";
            Icon = LoadIcon();
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Theme.Current.Bg;
            AllowDrop = true;
            KeyPreview = true;
            MinimumSize = new Size(Ui.P(780), Ui.P(500));
            StartPosition = FormStartPosition.Manual;
            FormBorderStyle = FormBorderStyle.Sizable;

            // startup target
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (string.IsNullOrEmpty(a)) continue;
                    if (a == "--compact") { _startupCompact = true; continue; }
                    if (a == "--minimized") { _startupMinimized = true; continue; }
                    if (a == "--perf") { Perf.Enabled = true; continue; }
                    if (_startupTarget == null) _startupTarget = a;
                }
            }

            Yt = new YtDlp(sm.DataDir);

            _topBar = new TopBar(this) { Height = Ui.TitleH };
            _home = new HomeScreen(this);
            _audio = new AudioScreen(this);
            _status = new StatusScreen(this);
            _video = new VideoSurface(this);
            _videoBar = new ControlBar(this) { AudioStyle = false, ShowShot = true, ShowDownload = true };
            _audioBar = new ControlBar(this) { AudioStyle = true, ShowShot = false, ShowDownload = false };
            _queuePanel = new QueuePanel(this) { Visible = false };
            _settingsPanel = new SettingsPanel(this) { Visible = false };
            _compact = new CompactForm(this);
            _captureShield = new CaptureShield();

            Controls.Add(_video);
            Controls.Add(_home);
            Controls.Add(_audio);
            Controls.Add(_status);
            Controls.Add(_videoBar);
            Controls.Add(_audioBar);
            Controls.Add(_queuePanel);
            Controls.Add(_settingsPanel);
            Controls.Add(_topBar);
            Controls.Add(_captureShield);

            WireEvents();
            RestoreWindowPlacement();
            _showHome = true;
            RefreshRecents();
            ApplyAppearance();
            LayoutChildren();

            _uiTimer.Tick += (s, e) => UiTimerTick();
            _overlayTimer.Tick += (s, e) => OverlayTimerTick();
            _saveTimer = new System.Windows.Forms.Timer { Interval = 600 };
            _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); if (!_exiting) S.Save(); };
            // «Запускать свёрнутым в трей»: with no file/URL passed the window is never shown at all
            // (see SetVisibleCore), so there is no flash on Windows startup.
            _startHidden = _startupTarget == null && !_startupCompact &&
                           (_startupMinimized || (sm != null && sm.StartMinimized));
            // Both timers are started on demand (playback / visible video overlay), never idling on the home screen.
            Perf.Mark("MainForm ctor done");
        }

        private static Icon LoadIcon()
        {
            try
            {
                using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("Ultra.ultra.ico"))
                    if (s != null) return new Icon(s);
            }
            catch { }
            return null;
        }

        private void WireEvents()
        {
            _home.RecentClicked += e => ActOpenRecent(e);
            _home.DragEnter += AnyDragEnter; _home.DragLeave += AnyDragLeave; _home.DragDrop += AnyDragDrop;
            _audio.DragEnter += AnyDragEnter; _audio.DragOver += AnyDragOver; _audio.DragLeave += AnyDragLeave; _audio.DragDrop += AnyDragDrop;
            _topBar.DragEnter += AnyDragEnter; _topBar.DragOver += AnyDragOver; _topBar.DragLeave += AnyDragLeave; _topBar.DragDrop += AnyDragDrop;
            _queuePanel.DragEnter += AnyDragEnter; _videoBar.DragEnter += AnyDragEnter; _videoBar.DragDrop += AnyDragDrop;
            _video.AllowDrop = true;
            _video.DragEnter += AnyDragEnter; _video.DragOver += AnyDragOver; _video.DragLeave += AnyDragLeave; _video.DragDrop += AnyDragDrop;
            this.AllowDrop = true;
            this.DragEnter += AnyDragEnter; this.DragOver += AnyDragOver; this.DragLeave += AnyDragLeave; this.DragDrop += AnyDragDrop;
            _audioBar.DragEnter += AnyDragEnter; _audioBar.DragDrop += AnyDragDrop;
        }

        // ================= Appearance =================
        /// <summary>Instant light/dark switch from the「Строфы」title bar capsule.</summary>
        public void SwitchTheme(bool dark, bool rebuildSettings = true)
        {
            string want = dark ? "dark" : "light";
            if (S.Theme == want) return;
            _topBar?.AnimateTheme(dark);
            S.Theme = want;
            OnSettingsChanged(rebuildSettings);
        }

        /// <summary>Two-state theme switch: any click on the sun/moon capsule flips the theme.</summary>
        public void ToggleTheme() => SwitchTheme(!(Theme.Current != null && Theme.Current.Dark));

        public void ApplyAppearance(bool rebuildSettings = true)
        {
            var t = Theme.Current;
            BackColor = t.Bg;
            _topBar.Height = Ui.TitleH;
            _home.ApplyTheme(); _audio.ApplyTheme(); _status.ApplyTheme();
            _video.BackColor = t.VideoBg;
            _videoBar.ApplyStyle(); _audioBar.ApplyStyle();
            _queuePanel.ApplyStyle();
            _settingsPanel.BackColor = t.Bg;
            if (rebuildSettings && _settingsPanel.Visible) _settingsPanel.Rebuild();
            _topBar.Invalidate();
            _compact?.Invalidate();
            UpdateTrayIcon();
            Invalidate(true);
        }

        // Snapshot of the settings that were last applied, so OnSettingsChanged can skip expensive work
        // (theme cache reset, mpv calls, full layout, settings-panel rebuild) for unrelated toggles.
        private bool _settingsApplied;
        private string _appliedTheme, _appliedAccent, _appliedStyle, _appliedHwdec, _appliedSubKey, _appliedSeekKey;
        private int _appliedOverlayOpacity;
        private bool _appliedLite, _appliedAspectLock, _appliedMcp, _appliedMinimizeToTray;

        public void OnSettingsChanged() => OnSettingsChanged(true);

        public void OnSettingsChanged(bool rebuildSettingsPanel)
        {
            var s = S;
            if (s == null) return;
            bool first = !_settingsApplied;
            bool appearance = first || _appliedTheme != s.Theme || _appliedAccent != s.Accent
                              || _appliedStyle != s.Style || _appliedLite != s.LiteMode;
            bool hwChanged = first || _appliedHwdec != s.Hwdec;
            string subKey = string.Concat(s.SubFont, "\n", s.SubSize, "\n", s.SubStyle, "\n", s.SubColor, "\n",
                s.SubPos, "\n", s.SubDelay.ToString("R", System.Globalization.CultureInfo.InvariantCulture), "\n", s.AutoSubs ? "1" : "0");
            bool subChanged = first || _appliedSubKey != subKey;
            bool opacityChanged = !first && _appliedOverlayOpacity != s.OverlayOpacity;
            string seekKey = s.SeekStepBack + "/" + s.SeekStepFwd;
            bool seekChanged = !first && _appliedSeekKey != seekKey;
            bool aspectChanged = !first && _appliedAspectLock != s.AspectLock;
            bool mcpChanged = first || _appliedMcp != s.McpServer;
            bool trayChanged = !first && _appliedMinimizeToTray != s.MinimizeToTray;

            _settingsApplied = true;
            _appliedTheme = s.Theme; _appliedAccent = s.Accent; _appliedStyle = s.Style; _appliedLite = s.LiteMode;
            _appliedHwdec = s.Hwdec; _appliedSubKey = subKey; _appliedOverlayOpacity = s.OverlayOpacity;
            _appliedSeekKey = seekKey; _appliedAspectLock = s.AspectLock;
            _appliedMcp = s.McpServer; _appliedMinimizeToTray = s.MinimizeToTray;

            if (appearance) Theme.Apply(s);
            if (_ready)
            {
                if (hwChanged) Player.SetHwdec(s.Hwdec);
                if (subChanged) Player.ApplySubStyle();
            }
            if (appearance)
            {
                ApplyAppearance(rebuildSettingsPanel);
                if (_current != null && _audioMode && !_current.IsOnline)
                {
                    if (s.LiteMode) { _audioMeta = null; SetCover(null); ApplyAudioInfo(_current); }
                    else if (_audioMeta == null) StartMetadataLoad(_current);
                }
                LayoutChildren();
                if (s.AspectLock) ApplyAspectLockToWindow();
                UpdateVideoAlign();
                Invalidate(true);
            }
            else
            {
                if (opacityChanged) { _videoBar.ApplyStyle(); _audioBar.ApplyStyle(); }
                if (seekChanged) { _videoBar.RefreshButtons(); _audioBar.RefreshButtons(); }
                if (aspectChanged)
                {
                    UpdateVideoAlign();
                    if (s.AspectLock) ApplyAspectLockToWindow();
                }
            }
            if (mcpChanged) { try { McpServer.Sync(this); } catch { } }
            if (trayChanged) { try { UpdateTrayIcon(); } catch { } }
            // Debounced save: dragging sliders / toggling several options no longer rewrites settings.json each time.
            if (_saveTimer != null) { _saveTimer.Stop(); _saveTimer.Start(); }
            else { try { s.Save(); } catch { } }
        }

        public void OnHistoryCleared()
        {
            RefreshRecents();
        }

        public void OnYtDlpChanged() { }

        private void RestoreWindowPlacement()
        {
            // Force handle creation first: with FormBorderStyle.Sizable WinForms otherwise expands
            // Bounds by the (invisible) frame when set before the handle exists.
            if (!IsHandleCreated) { var force = Handle; }
            var s = S;
            int w = Math.Max(MinimumSize.Width, s.WinW > 0 ? s.WinW : Ui.P(1280));
            int h = Math.Max(MinimumSize.Height, s.WinH > 0 ? s.WinH : Ui.P(760));
            var scr = Screen.PrimaryScreen.WorkingArea;
            int x = s.WinX, y = s.WinY;
            if (x == int.MinValue || y < scr.Top - 40 || x > scr.Right - Ui.P(200) || y > scr.Bottom - Ui.P(120))
            {
                x = scr.Left + (scr.Width - w) / 2; y = scr.Top + (scr.Height - h) / 2;
            }
            Bounds = new Rectangle(x, y, w, h);
            if (s.WinMaximized) WindowState = FormWindowState.Maximized;
        }

        private void SaveWindowPlacement()
        {
            if (_fullscreen) return;
            var s = S;
            s.WinMaximized = WindowState == FormWindowState.Maximized;
            var rb = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            if (WindowState == FormWindowState.Normal || WindowState == FormWindowState.Maximized)
            {
                s.WinX = rb.X; s.WinY = rb.Y; s.WinW = rb.Width; s.WinH = rb.Height;
            }
        }

        public void ToggleMaximize()
        {
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }

        /// <summary>Закрепить/открепить главное окно поверх всех окон. Простое переключение кнопкой
        /// с меняющейся иконкой (не переключатель): TopMost окна + перерисовка верхней панели.</summary>
        public void ToggleAlwaysOnTop()
        {
            TopMost = !TopMost;
            try { _topBar?.Invalidate(); } catch { }
            if (TopMost) Toast("Окно закреплено поверх всех окон", 1300, true);
            else Toast("Закрепление снято", 1200, true);
        }

        // ================= Layout =================
        private bool VideoStageVisible => !_compactMode && !_statusVisible && _current != null && !_showHome && !_audioMode;
        private bool AudioStageVisible => !_compactMode && !_statusVisible && _current != null && !_showHome && _audioMode;
        private bool HomeStageVisible => !_compactMode && !_statusVisible && (_current == null || _showHome);

        private void LayoutChildren()
        {
            if (!IsHandleCreated) return;
            // While minimized Windows reports a 0×0 client area: keep the last real layout instead of
            // collapsing every panel (a zero-width repaint made GDI+ DrawString throw ArgumentException).
            if (WindowState == FormWindowState.Minimized) return;
            int W = ClientSize.Width, H = ClientSize.Height;
            if (W <= 0 || H <= 0) return;
            // NB: Control.Visible returns false until the form itself is shown, so track intended visibility locally.
            bool topVisible = !_fullscreen && !_compactMode;
            _topBar.Visible = topVisible;
            int topH = topVisible ? _topBar.Height : 0;
            if (topVisible) { _topBar.SetBounds(0, 0, W, _topBar.Height); _topBar.Invalidate(); }

            if (_compactMode)
            {
                _home.Visible = _audio.Visible = _video.Visible = _status.Visible = _videoBar.Visible = _audioBar.Visible = _queuePanel.Visible = _settingsPanel.Visible = false;
                _captureShield.Visible = false;
                UpdateVideoAlign();
                EnsureUiTimer();
                return;
            }

            int queueW = 0;
            if (_playlistVisible) queueW = Math.Min(Ui.P(340), Math.Max(Ui.P(270), W * 30 / 100));
            int contentW = Math.Max(Ui.P(120), W - queueW);
            var content = new Rectangle(0, topH, contentW, Math.Max(Ui.P(100), H - topH));

            // Settings open as a full-window overlay above the content, not as a side drawer.
            // The top bar stays above it so the window controls (traffic lights) remain reachable.
            bool settingsVis = _settingsVisible;
            bool queueVis = _playlistVisible && queueW > 0 && !settingsVis;
            _settingsPanel.Visible = settingsVis && !_settingsBuilding;
            if (settingsVis) _settingsPanel.SetBounds(0, topH, W, Math.Max(Ui.P(100), H - topH));
            _queuePanel.Visible = queueVis;
            if (queueVis) _queuePanel.SetBounds(contentW, topH, queueW, H - topH);

            bool showStatus = _statusVisible && _status.Current != StatusScreen.Kind.None;
            bool audioStage = !showStatus && AudioStageVisible;
            bool videoStage = !showStatus && VideoStageVisible;
            bool homeStage = !showStatus && HomeStageVisible;
            Perf.Mark($"layout W={W} H={H} content={content.Width}x{content.Height} settings={settingsVis} q={queueW} topH={topH} topBar={_topBar.Height} scale={Ui.Scale:0.###} videoStage={videoStage} visible={_video.Visible} vBounds={_video.Bounds}");

            _status.Visible = showStatus;
            if (showStatus) { _status.Bounds = content; _status.BringToFront(); }

            _home.Visible = homeStage;
            if (homeStage) { _home.Bounds = content; _home.LayoutAll(); _home.UpdateLayout(); _home.BringToFront(); }
            _audio.Visible = audioStage;
            _audioBar.Visible = audioStage;
            _video.Visible = videoStage;
            if (audioStage)
            {
                int barH = Ui.P(112);
                _audio.SetBounds(content.X, content.Y, content.Width, Math.Max(Ui.P(60), content.Height - barH));
                _audioBar.SetBounds(content.X, content.Bottom - barH, content.Width, barH);
                _audioBar.BringToFront();
                _audio.BringToFront();
            }
            if (videoStage)
            {
                _video.Bounds = content;
                _video.SendToBack();
                int bw = Math.Min(Math.Max(Ui.P(200), content.Width - Ui.P(20)), Ui.P(1500));
                _videoBar.SetBounds(content.X + (content.Width - bw) / 2, content.Bottom - Ui.P(98), bw, Ui.P(90));
                _videoBar.Visible = _overlayVisible;
                if (_overlayVisible) _videoBar.BringToFront();
                if (_ready && _overlayVisible && !_overlayTimer.Enabled) _overlayTimer.Start();
            }
            else _videoBar.Visible = false;
            if (queueVis) _queuePanel.BringToFront();
            if (settingsVis) _settingsPanel.BringToFront();
            if (topVisible) _topBar.BringToFront();
            // The invisible capture shield sits above every sibling so ShareX-style window
            // pickers see the whole window as one rect instead of separate bars/controls.
            _captureShield.Visible = true;
            _captureShield.SetBounds(0, 0, W, H);
            _captureShield.BringToFront();
            if (audioStage) _audioBar.LayoutControls();
            if (videoStage) _videoBar.LayoutControls();
            UpdateVideoAlign();
            EnsureUiTimer();
        }

        /// <summary>Keeps the invisible ShareX capture shield topmost after another overlay calls BringToFront().</summary>
        private void BringCaptureShieldToFront()
        {
            if (_captureShield != null && !_captureShield.IsDisposed && _captureShield.Visible) _captureShield.BringToFront();
        }

        /// <summary>The transport-refresh timer runs only while something is actually playing (or in compact mode).</summary>
        private void EnsureUiTimer()
        {
            bool need = !_exiting && ((_ready && _current != null && !_showHome) || _compactMode);
            if (need && !_uiTimer.Enabled) _uiTimer.Start();
            else if (!need && _uiTimer.Enabled) _uiTimer.Stop();
        }

        // ================= Overlay & cursor =================
        private Point _lastPointer;
        private bool _hasPointer;

        public void NotifyActivity()
        {
            Perf.Mark("activity");
            if (VideoStageVisible) ShowOverlay();
        }

        /// <summary>Mouse movement over the video surface. Windows also sends a synthetic WM_MOUSEMOVE
        /// with unchanged coordinates whenever the window under the cursor changes (e.g. the bar hides) —
        /// that is not user activity. Only a real position change re-shows the overlay, otherwise it
        /// «tried to hide and immediately reappeared» and never went away while the mouse rested inside.</summary>
        public void NotifyPointerMove(Point screenPos)
        {
            Perf.Mark($"pointer {screenPos.X},{screenPos.Y}");
            if (_hasPointer && _lastPointer == screenPos) return;
            _lastPointer = screenPos; _hasPointer = true;
            if (VideoStageVisible) ShowOverlay();
        }

        public void NotifyOverlayHover(bool over)
        {
            _overlayHover = over;
            if (over) ShowOverlay();
        }

        public void ShowOverlay()
        {
            if (!VideoStageVisible) return;
            _overlayVisible = true;
            UpdateVideoAlign();
            _overlayDeadline = DateTime.Now.AddSeconds(2.6);
            _cursorDeadline = DateTime.Now.AddSeconds(3.0);
            if (_cursorHidden) { _cursorHidden = false; _video.HideCursor = false; }
            if (!_videoBar.Visible)
            {
                _videoBar.Visible = true;
                _videoBar.BringToFront();
                BringCaptureShieldToFront();
                _videoBar.RefreshButtons();
            }
            if (!_overlayTimer.Enabled) _overlayTimer.Start();
        }

        private void HideOverlay()
        {
            _overlayVisible = false;
            UpdateVideoAlign();
            _overlayHover = false;
            if (!_compactMode) _videoBar.Visible = false;
            _cursorHidden = false;
            _video.HideCursor = false;
        }

        private void OverlayTimerTick()
        {
            if (!_ready || _compactMode || !VideoStageVisible)
            {
                _overlayHover = false;
                _overlayTimer.Stop();
                return;
            }
            var p = Player;
            if (p == null) { _overlayTimer.Stop(); return; }
            // Keep the overlay pinned while the cursor rests on the bar or something is being dragged.
            bool stay = p.Paused || p.Ended || p.Buffering || p.Seeking
                        || _videoBar.Seek.Dragging || _videoBar.VolumeSlider.Dragging
                        || Control.MouseButtons != MouseButtons.None;
            if (!stay && _overlayVisible && _videoBar.Visible && _videoBar.Width > 0)
            {
                var cp = PointToClient(Cursor.Position);
                stay = _videoBar.Bounds.Contains(cp);
            }
            _overlayHover = stay;
            if (_overlayVisible)
            {
                if (stay) { _overlayDeadline = DateTime.Now.AddSeconds(1.6); return; }
                if (DateTime.Now < _overlayDeadline) return;
                Perf.Mark($"overlay hidden by timer (deadline passed) hover={_overlayHover}");
                _overlayVisible = false;
                UpdateVideoAlign();
                _videoBar.Visible = false;
                _cursorDeadline = DateTime.Now.AddSeconds(0.6);
                return;
            }
            if (DateTime.Now >= _cursorDeadline && !_cursorHidden)
            {
                Perf.Mark("cursor hidden");
                _cursorHidden = true;
                _video.HideCursor = true;
            }
            if (_cursorHidden) _overlayTimer.Stop(); // nothing left to do until the next mouse move
        }

        private void UiTimerTick()
        {
            if (_exiting) return;
            var p = Player;
            if (_ready && p != null && _current != null && !_showHome)
            {
                var bar = _audioMode ? _audioBar : _videoBar;
                if (bar.Visible) bar.SetTime(p.Time, p.Duration);
                PositionTick();
                int subsState = (SubtitlesOn ? 1 : 0) + (Player.SubTrackCount > 0 ? 2 : 0);
                bool changed = _lastPaused != p.Paused || _lastEnded != p.Ended || _lastMuted != p.Muted
                               || Math.Abs(_lastSpeed - p.Speed) > 0.001 || Math.Abs(_lastVol - p.Volume) > 0.05 || _lastSubsState != subsState;
                if (changed)
                {
                    _lastPaused = p.Paused; _lastEnded = p.Ended; _lastMuted = p.Muted; _lastSpeed = p.Speed; _lastVol = p.Volume; _lastSubsState = subsState;
                    _videoBar.RefreshButtons();
                    _audioBar.RefreshButtons();
                }
            }
            else if (!_compactMode)
            {
                _uiTimer.Stop(); // idle: no periodic wake-ups on the home/error screens
                return;
            }
            if (_compactMode && _compact != null && _compact.Visible) _compact.Invalidate();
        }

        // ================= Window chrome =================
        public void BeginWindowDrag()
        {
            ReleaseCapture();
            SendMessage(Handle, 0x00A1 /*WM_NCLBUTTONDOWN*/, (IntPtr)2 /*HTCAPTION*/, IntPtr.Zero);
        }

        /// <summary>Returns resize hit-test code when the cursor is on the window frame (called by child controls).</summary>
        public bool ChromeHitTest(IntPtr childHwnd, IntPtr lParam, ref Message m)
        {
            if (_fullscreen || _compactMode || WindowState != FormWindowState.Normal) return false;
            int sx = unchecked((short)(long)lParam);
            int sy = unchecked((short)((long)lParam >> 16));
            var pt = PointToClient(new Point(sx, sy));
            if (pt.X < -Ui.P(24) || pt.Y < -Ui.P(24) || pt.X > ClientSize.Width + Ui.P(24) || pt.Y > ClientSize.Height + Ui.P(24)) return false;
            int b = Ui.P(6);
            bool l = pt.X < b, r = pt.X > ClientSize.Width - b, t = pt.Y < b, bo = pt.Y > ClientSize.Height - b;
            int code = 0;
            if (l && t) code = 13; else if (r && t) code = 14; else if (l && bo) code = 16; else if (r && bo) code = 17;
            else if (l) code = 10; else if (r) code = 11; else if (t) code = 12; else if (bo) code = 15;
            if (code != 0)
            {
                // A child window must not answer a hit-test with HTLEFT/HTTOP/… itself: Windows would
                // run the sizing loop on that child (VideoSurface shrank inside the window looking like
                // a picture in a container; TopBar collapsed to 2 px). HTTRANSPARENT hands the hit-test
                // down to the form underneath, whose own WM_NCHITTEST returns the real code.
                m.Result = (IntPtr)(childHwnd == Handle ? code : -1 /*HTTRANSPARENT*/);
                return true;
            }
            return false;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0083 /*WM_NCCALCSIZE*/ && m.WParam != IntPtr.Zero && !_compactMode)
            {
                // Custom chrome: the whole window is client area. When maximized, shrink to the monitor work area.
                if (WindowState == FormWindowState.Maximized)
                {
                    var rc = Marshal.PtrToStructure<RECT>(m.LParam);
                    var mon = MonitorFromWindow(Handle, 2);
                    var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                    if (GetMonitorInfo(mon, ref mi))
                    {
                        rc.Left = mi.rcWork.Left; rc.Top = mi.rcWork.Top; rc.Right = mi.rcWork.Right; rc.Bottom = mi.rcWork.Bottom;
                        Marshal.StructureToPtr(rc, m.LParam, false);
                    }
                }
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == 0x0084 /*WM_NCHITTEST*/ && !_compactMode && !_fullscreen)
            {
                if (ChromeHitTest(Handle, m.LParam, ref m)) return;
                m.Result = (IntPtr)1;
                return;
            }
            if (m.Msg == 0x0214 /*WM_SIZING*/)
            {
                // Aspect-ratio lock: adjusts the proposed RECT in place before DefWindowProc finishes sizing.
                if (HandleAspectSizing(m)) m.Result = (IntPtr)1;
            }
            if (m.Msg == NativeMethods.WM_APPCOMMAND)
            {
                // Media keys (⏯, Stop, ⏭, ⏮): handled here and marked as handled, so the shell does not
                // forward the press to mpv's SMTC session as well (that double-toggled pause).
                int appCmd = (int)(((long)m.LParam >> 16) & 0x0FFF);
                if (HandleAppCommand(appCmd)) { m.Result = (IntPtr)1; return; }
            }
            if (m.Msg == 0x0083 && _compactMode) { m.Result = IntPtr.Zero; return; }
            if (m.Msg == 0x0086 /*WM_NCACTIVATE*/ && !_compactMode) { m.Result = (IntPtr)1; return; }
            if (m.Msg == WM_DROPFILES && m.WParam != IntPtr.Zero)
            {
                HandleDropFiles(m.WParam);
                m.Result = IntPtr.Zero;
                return;
            }
            if (m.Msg == NativeMethods.WM_TRAYICON)
            {
                int ev = (int)((long)m.LParam & 0xFFFF);
                if (ev == NativeMethods.WM_LBUTTONUP || ev == NativeMethods.WM_LBUTTONDBLCLK) RestoreFromTray();
                else if (ev == NativeMethods.WM_RBUTTONUP) ShowTrayMenu();
                return;
            }
            if (_taskbarCreatedMsg != 0 && m.Msg == _taskbarCreatedMsg && _trayAdded)
            {
                // Explorer restarted: the notification icon is gone — add it again.
                _trayAdded = false;
                AddTrayIcon();
            }
            base.WndProc(ref m);
        }

        // ================= Tray («Оставлять в трее») =================
        private const int TrayIconId = 1;

        private void UpdateTrayIcon()
        {
            bool want = S != null && (S.MinimizeToTray || _hiddenToTray) && !_exiting && IsHandleCreated;
            if (want && !_trayAdded) AddTrayIcon();
            else if (!want && _trayAdded) RemoveTrayIcon();
        }

        private NativeMethods.NOTIFYICONDATA NewTrayData()
        {
            return new NativeMethods.NOTIFYICONDATA
            {
                cbSize = Marshal.SizeOf(typeof(NativeMethods.NOTIFYICONDATA)),
                hWnd = Handle,
                uID = TrayIconId,
                uCallbackMessage = NativeMethods.WM_TRAYICON,
                hIcon = Icon != null ? Icon.Handle : IntPtr.Zero,
                szTip = "Ultra — медиаплеер",
            };
        }

        private void AddTrayIcon()
        {
            try
            {
                var nid = NewTrayData();
                nid.uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP;
                if (NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_ADD, ref nid) != 0) _trayAdded = true;
            }
            catch { }
        }

        private void RemoveTrayIcon()
        {
            try
            {
                var nid = NewTrayData();
                NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_DELETE, ref nid);
            }
            catch { }
            _trayAdded = false;
        }

        private void ShowTrayBalloon(string title, string text)
        {
            try
            {
                var nid = NewTrayData();
                nid.uFlags = NativeMethods.NIF_INFO;
                nid.szInfoTitle = title;
                nid.szInfo = text;
                nid.dwInfoFlags = 1; // NIIF_INFO
                NativeMethods.Shell_NotifyIcon(NativeMethods.NIM_MODIFY, ref nid);
            }
            catch { }
        }

        /// <summary>Hides the window into the notification area, keeping the player alive so that
        /// restoring it is instantaneous (no relaunch, no re-init of mpv). The current playback is
        /// stopped and cleared first, so the window comes back to the home screen.</summary>
        private void HideToTray(bool silent = false)
        {
            if (_hiddenToTray) return;
            try { ReturnToHomeForClose(); } catch { }
            _hiddenToTray = true;
            _trayPrevState = WindowState;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            if (!_trayAdded) AddTrayIcon();
            Hide();
            if (!silent && !_trayBalloonShown)
            {
                _trayBalloonShown = true;
                ShowTrayBalloon("Ultra остаётся в трее", "Клик по значку вернёт окно. Выход — правая кнопка мыши.");
            }
        }

        public void RestoreFromTray()
        {
            if (!_hiddenToTray) return;
            _hiddenToTray = false;
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Show();
            if (_trayPrevState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
            Activate();
            try { NativeMethods.SetForegroundWindow(Handle); } catch { }
            LayoutChildren();
            Invalidate(true);
        }

        private void ShowTrayMenu()
        {
            var entries = new List<MenuEntry>
            {
                new MenuEntry { Text = _hiddenToTray ? "Открыть Ultra" : "Показать окно", Click = RestoreFromTray },
                new MenuEntry { Separator = true },
                new MenuEntry { Text = "Выход", Click = ExitApplication },
            };
            try { MenuPopup.Show(this, entries, Cursor.Position); }
            catch { }
        }

        // struct copies to avoid ambiguity
        [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public int dwFlags; }
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
        [DllImport("user32.dll")] private static extern bool ReleaseCapture();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try
            {
                float dpi = GetDpiForWindow(Handle);
                Ui.SetDpi(dpi > 0 ? dpi / 96f : 1f);
                int pref = 2;
                DwmSetWindowAttribute(Handle, 33, ref pref, 4);
            }
            catch { }
            _video.CreateControl();
            if (!_addedFilter) { Application.AddMessageFilter(new MouseKbFilter(this)); _addedFilter = true; }
            UpdateTrayIcon();
            Perf.Mark("handle created");
        }

        [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private sealed class MouseKbFilter : IMessageFilter
        {
            private readonly MainForm _f;
            public MouseKbFilter(MainForm f) { _f = f; }
            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg == 0x0200 || m.Msg == 0x0201 || m.Msg == 0x0203 || m.Msg == 0x0204 || m.Msg == 0x020A)
                {
                    if (_f._kbMode) _f._kbMode = false;
                }
                if (m.Msg == 0x020A /*WM_MOUSEWHEEL*/ && _f.TryRouteWheel(ref m)) return true;
                return false;
            }
        }

        /// <summary>
        /// Routes wheel messages to the scrollable panel under the cursor. Windows sends WM_MOUSEWHEEL
        /// to the focused control, so without this the settings/queue panels only scroll when they happen
        /// to own the focus — hovering a label or button silently swallowed the wheel.
        /// </summary>
        private bool TryRouteWheel(ref Message m)
        {
            if (_compactMode || !IsHandleCreated) return false;
            int delta = unchecked((short)((long)m.WParam >> 16));
            if (delta == 0) return false;
            int sx = unchecked((short)(long)m.LParam);
            int sy = unchecked((short)((long)m.LParam >> 16));
            var pt = PointToClient(new Point(sx, sy));
            if (!ClientRectangle.Contains(pt)) return false;
            if (_settingsVisible && _settingsPanel.Visible && _settingsPanel.Bounds.Contains(pt))
            {
                _settingsPanel.HandleWheelDelta(delta);
                return true;
            }
            if (_playlistVisible && _queuePanel.Visible && _queuePanel.Bounds.Contains(pt))
            {
                _queuePanel.HandleWheelDelta(delta);
                return true;
            }
            return false;
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            base.OnDpiChanged(e);
            Perf.Mark($"DPI changed old={e.DeviceDpiOld} new={e.DeviceDpiNew} scaleBefore={Ui.Scale:0.###}");
            Ui.SetDpi(e.DeviceDpiNew / 96f);
            ApplyAppearance();
            LayoutChildren();
        }

        protected override void SetVisibleCore(bool value)
        {
            // Start minimized to tray: intercept the very first Show so the window is created and the
            // player initializes while staying hidden (the tray icon is added in OnHandleCreated).
            if (value && _startHidden && !_startHiddenHandled)
            {
                _startHiddenHandled = true;
                _hiddenToTray = true;
                _trayPrevState = FormWindowState.Normal;
                if (!IsHandleCreated) { var h = Handle; }
                base.SetVisibleCore(false);
                BeginInvoke((Action)RunStartupInit);
                return;
            }
            base.SetVisibleCore(value);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            BeginInvoke((Action)RunStartupInit);
        }

        /// <summary>Runs once on the first message-loop pass: creates the player and handles the startup
        /// target (also used when the window starts hidden in the tray).&lt;/summary&gt;
        private void RunStartupInit()
        {
            if (_startupInitDone) return;
            _startupInitDone = true;
            _shownAt = DateTime.Now;
            Perf.Mark("window shown");
            LayoutChildren();
            Perf.Mark("message loop idle after show");
            InitPlayer();
            bool hadTarget = _startupTarget != null || _startupCompact;
            ProcessStartupTarget();
            // Fallback for the «Запускать свёрнутым в трей» path when the window was shown first.
            if (!hadTarget && !_startHidden && (_startupMinimized || (S != null && S.StartMinimized)) && !_exiting && !_hiddenToTray && !_fatal)
                HideToTray(true);
            // Keep the HKCU Run entry pointing at this executable (an update or a moved portable copy).
            if (S != null && S.AutoStart) { try { AutoStart.Apply(true); } catch { } }
            // Optional background work: store pruning, yt-dlp update cadence, GitHub release check.
            try { RunOptionalTasks(); } catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Perf.Enabled) Perf.Mark($"form resize client={ClientSize.Width}x{ClientSize.Height} bounds={Bounds.Width}x{Bounds.Height} state={WindowState}");
            if (IsHandleCreated) LayoutChildren();
        }

        /// <summary>Closes the player screen, drawers and fullscreen state, showing the home screen
        /// (used when the window is closed from anywhere but the home screen).</summary>
        private void ReturnToHomeForClose()
        {
            try { SaveCurrentPosition(true); } catch { }
            try { CancelResolveInternal(); } catch { }
            if (_compactMode) { try { ExitCompact(); } catch { } }
            if (_fullscreen) { try { SetFullscreen(false); } catch { } }
            _settingsVisible = false;
            _playlistVisible = false;
            StopAndShowHome();
            LayoutChildren();
            Invalidate(true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            Perf.Mark($"formclosing reason={e.CloseReason} exiting={_exiting} home={_showHome} cur={_current != null} cth={S.CloseToHome}");
            if (!_exiting && (e.CloseReason == CloseReason.TaskManagerClosing || e.CloseReason == CloseReason.WindowsShutDown))
            {
                // External close (Task Manager «End task», Windows shutdown): still save state and shut down cleanly
                // instead of letting the default FormClosing path drop positions/settings.
                e.Cancel = true;
                ExitApplication();
                return;
            }
            if (!_exiting && e.CloseReason == CloseReason.UserClosing)
            {
                // With CloseToHome on, the first × only returns to the home screen; the app closes
                // when × is pressed there again. Off → × always closes immediately.
                bool onHome = _showHome && _current == null && !_fullscreen && !_compactMode && !_settingsVisible && !_playlistVisible && !_statusVisible;
                if (S.CloseToHome && !onHome)
                {
                    e.Cancel = true;
                    ReturnToHomeForClose();
                    return;
                }
                e.Cancel = true;
                if (S.MinimizeToTray) { HideToTray(); return; }
                ExitApplication();
                return;
            }
            base.OnFormClosing(e);
        }

        /// <summary>Full, final shutdown (used by the × on the home screen, the tray menu «Выход» and Ctrl+Q with tray off).</summary>
        private void ExitApplication()
        {
            if (_exiting) return;
            _exiting = true;
            try { if (_compactVisible) _compact.HideCompact(); } catch { }
            try { SaveCurrentPosition(true); } catch { }
            try { SaveWindowPlacement(); } catch { }
            try { S.Save(); Store.SavePositions(); } catch { }
            try { CancelResolveInternal(); } catch { }
            try { _downloadCts?.Cancel(); } catch { }
            try { _uiTimer.Stop(); _overlayTimer.Stop(); _saveTimer.Stop(); } catch { }
            try { RemoveTrayIcon(); } catch { }
            try { Player?.Dispose(); } catch { }
            try { _compact?.Dispose(); } catch { }
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => Application.Exit()));
                else Application.Exit();
            }
            catch { try { Application.Exit(); } catch { } }
        }
    }
}
