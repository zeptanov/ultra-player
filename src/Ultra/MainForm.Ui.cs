using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Native;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    internal sealed partial class MainForm
    {
        private bool _compactVisible;
        private DateTime _lastDropAt = DateTime.MinValue;
        private SpeedPopup _speedPopup;

        // ================= Panels =================
        public void TogglePlaylist(bool? force = null)
        {
            bool want = force ?? !_playlistVisible;
            if (want == _playlistVisible) return;
            _playlistVisible = want;
            if (want) _settingsVisible = false;
            RebuildQueueView();
            _queuePanel.Invalidate();
            LayoutChildren();
            RefreshQueueUi();
        }

        public void ToggleSettings(bool? force = null, int tab = -1)
        {
            bool want = force ?? !_settingsVisible;
            if (want)
            {
                if (_settingsVisible && tab < 0) return;
                _settingsVisible = true;
                _playlistVisible = false;
                if (tab >= 0) _settingsPanel.SetTab(tab);
                // Build the whole panel while it is still hidden, then reveal it in one go.
                // Showing it first (Visible=true + SetBounds) let Windows paint the old/empty
                // shell before Rebuild() finished, so the rail appeared before the content.
                _settingsBuilding = true;
                _settingsPanel.Visible = false;
                try
                {
                    LayoutChildren();
                    _settingsPanel.Rebuild();
                }
                finally { _settingsBuilding = false; }
                LayoutChildren();
                _settingsPanel.Invalidate(true);
                RefreshQueueUi();
                return;
            }
            if (!_settingsVisible) return;
            _settingsVisible = false;
            LayoutChildren();
            RefreshQueueUi();
        }

        // ================= Fullscreen =================
        public void ActFullscreenToggle(bool fromButton = false)
        {
            if (_compactMode) { ExitCompact(); return; }
            SetFullscreen(!_fullscreen);
        }

        private void SetFullscreen(bool on)
        {
            if (on == _fullscreen || _compactMode) return;
            _fullscreen = on;
            _overlayHover = false;
            if (on)
            {
                _preFsState = WindowState;
                _preFsBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                _playlistVisible = false;
                _settingsVisible = false;
                if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
                var scr = Screen.FromControl(this).Bounds;
                Bounds = scr;
                LayoutChildren();
                _overlayVisible = true;
                _overlayDeadline = DateTime.Now.AddSeconds(2.8);
                _cursorDeadline = DateTime.Now.AddSeconds(3.2);
                if (VideoStageVisible)
                {
                    _videoBar.Visible = true;
                    _videoBar.BringToFront();
                    BringCaptureShieldToFront();
                    _videoBar.RefreshButtons();
                }
                Activate();
            }
            else
            {
                _cursorHidden = false;
                _video.HideCursor = false;
                Bounds = _preFsBounds;
                if (_preFsState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
                _overlayVisible = true;
                _overlayDeadline = DateTime.Now.AddSeconds(2.6);
                _cursorDeadline = DateTime.Now.AddSeconds(3.0);
                LayoutChildren();
                _videoBar.RefreshButtons();
            }
            _topBar.Invalidate();
            Invalidate();
        }

        // ================= Compact audio window =================
        private void EnterCompactForAudioFile(string path)
        {
            _isCompactPending = true;
        }

        public void ActCompactToggle()
        {
            if (_compactMode) ExitCompact();
            else EnterCompact();
        }

        private void EnterCompact()
        {
            if (_compactMode || !_ready) return;
            if (_current == null) { Toast("Сначала откройте аудиофайл"); return; }
            if (!_audioMode) { Toast("Компактное окно доступно при воспроизведении аудио"); return; }
            if (_fullscreen) SetFullscreen(false);
            _preCompactState = WindowState;
            _preCompactBounds = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            SaveWindowPlacement();
            _playlistVisible = false;
            _settingsVisible = false;
            _dialogOpen = false;
            _compactMode = true;
            _compactVisible = true;
            WindowState = FormWindowState.Normal;
            Hide();
            try
            {
                int w = Ui.P(408), h = Ui.P(138);
                var scr = Screen.FromPoint(new Point(_preCompactBounds.X + _preCompactBounds.Width / 2, _preCompactBounds.Y + _preCompactBounds.Height / 2)).WorkingArea;
                int x = _preCompactBounds.X + _preCompactBounds.Width - w - Ui.P(10);
                int y = _preCompactBounds.Y + _preCompactBounds.Height - h - Ui.P(10);
                x = Math.Max(scr.Left, Math.Min(scr.Right - w, x));
                y = Math.Max(scr.Top, Math.Min(scr.Bottom - h, y));
                _compact.ShowCompact(new Rectangle(x, y, w, h));
            }
            catch { _compactMode = false; _compactVisible = false; Show(); }
        }

        private void ExitCompact()
        {
            if (!_compactMode) return;
            _compactMode = false;
            _compactVisible = false;
            try { _compact.HideCompact(); } catch { }
            Show();
            WindowState = FormWindowState.Normal;
            Bounds = _preCompactBounds;
            if (_preCompactState == FormWindowState.Maximized) WindowState = FormWindowState.Maximized;
            LayoutChildren();
            Activate();
            Invalidate(true);
            RefreshQueueUi();
        }

        // ================= Toast =================
        public void Toast(string text, int ms = 2300, bool quiet = false)
        {
            if (string.IsNullOrEmpty(text) || _compactMode) return;
            try { global::Ultra.Controls.Toast.Show(this, text, ms, quiet); } catch { }
        }

        // ================= Drag & drop =================
        private void AnyDragEnter(object sender, DragEventArgs e)
        {
            if (e.Data == null) return;
            if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText))
            {
                e.Effect = DragDropEffects.Copy;
                SetDragOverlay(true);
            }
        }

        private void AnyDragOver(object sender, DragEventArgs e)
        {
            if (e.Data != null && (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.UnicodeText)))
                e.Effect = DragDropEffects.Copy;
        }

        private void AnyDragLeave(object sender, EventArgs e)
        {
            SetDragOverlay(false);
        }

        private void AnyDragDrop(object sender, DragEventArgs e)
        {
            SetDragOverlay(false);
            if (DateTime.Now - _lastDropAt < TimeSpan.FromMilliseconds(350)) return;
            _lastDropAt = DateTime.Now;
            if (e.Data == null) return;
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    if (_compactVisible) ExitCompact();
                    ActDropFiles(files, 0, false);
                }
                return;
            }
            if (e.Data.GetDataPresent(DataFormats.UnicodeText))
            {
                string text = (e.Data.GetData(DataFormats.UnicodeText) as string) ?? "";
                foreach (var line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string s = line.Trim();
                    if (IsUrl(s)) { if (_compactVisible) ExitCompact(); OpenUrl(s, null); break; }
                }
            }
        }

        private void SetDragOverlay(bool on)
        {
            if (_video.DropHighlight != on) _video.DropHighlight = on;
            if (_home.DropHighlight != on) { _home.DropHighlight = on; _home.Invalidate(); }
        }

        private void HandleDropFiles(IntPtr hDrop)
        {
            try
            {
                uint count = NativeMethods.DragQueryFile(hDrop, 0xFFFFFFFF, null, 0);
                var list = new List<string>();
                for (uint i = 0; i < count; i++)
                {
                    uint len = NativeMethods.DragQueryFile(hDrop, i, null, 0);
                    if (len == 0) continue;
                    var sb = new StringBuilder((int)len + 2);
                    NativeMethods.DragQueryFile(hDrop, i, sb, (uint)sb.Capacity);
                    list.Add(sb.ToString());
                }
                NativeMethods.DragFinish(hDrop);
                if (list.Count == 0) return;
                if (DateTime.Now - _lastDropAt < TimeSpan.FromMilliseconds(350)) return;
                _lastDropAt = DateTime.Now;
                SetDragOverlay(false);
                if (_compactVisible) ExitCompact();
                ActDropFiles(list.ToArray(), 0, false);
            }
            catch { }
        }

        // ================= Menus =================
        private static Point MenuPointAbove(Control anchor, bool rightAlign)
        {
            var r = anchor.RectangleToScreen(anchor.ClientRectangle);
            return new Point(rightAlign ? r.Right : r.Left, r.Top - Ui.P(6));
        }

        public void ShowAudioMenu(Control anchor)
        {
            var entries = new List<MenuEntry>();
            if (!_ready || Player == null || Player.Idle) entries.Add(new MenuEntry { Text = "Нет активного файла", Enabled = false });
            else
            {
                var tracks = Player.AudioTracks.ToList();
                if (tracks.Count == 0) entries.Add(new MenuEntry { Text = "В файле нет аудиодорожек", Enabled = false });
                foreach (var tr in tracks)
                {
                    int id = tr.Id;
                    string label = TrackLabel(tr);
                    entries.Add(new MenuEntry { Glyph = Ico.Audiotrack, Text = label, Checked = tr.Selected, Click = () => { Player.SelectAudio(id); Toast("Аудио: " + label, 1500, true); } });
                }
            }
            MenuPopup.Show(this, entries, MenuPointAbove(anchor, false), false);
        }

        private static string TrackLabel(TrackInfo tr)
        {
            string name = tr.Title;
            if (!string.IsNullOrEmpty(tr.Lang) && !name.Contains(tr.Lang)) name += " [" + tr.Lang + "]";
            if (!string.IsNullOrEmpty(tr.Codec)) name += " · " + tr.Codec.Split(' ')[0];
            if (tr.Channels > 1) name += " · " + tr.Channels + " кан.";
            return name;
        }

        public void ShowSubsMenu(Control anchor)
        {
            var entries = new List<MenuEntry>();
            if (!_ready || Player == null || Player.Idle)
            {
                entries.Add(new MenuEntry { Text = "Нет активного файла", Enabled = false });
            }
            else
            {
                var tracks = Player.SubTracks.ToList();
                entries.Add(new MenuEntry { Text = "Выключить субтитры", Checked = !SubtitlesOn, Click = () => { Player.SelectSub(-1); Toast("Субтитры выключены", 1500, true); _videoBar.RefreshButtons(); } });
                foreach (var tr in tracks)
                {
                    int id = tr.Id;
                    string label = tr.Format + (tr.External ? " (внешние)" : "");
                    entries.Add(new MenuEntry { Glyph = Ico.Subtitles, Text = label, Checked = tr.Selected && Player.SubsVisible, Click = () => { Player.SelectSub(id); Toast("Субтитры: " + tr.Format, 1500, true); _videoBar.RefreshButtons(); } });
                }
                entries.Add(new MenuEntry { Separator = true });
                entries.Add(new MenuEntry { Text = "Загрузить субтитры из файла…", Glyph = Ico.FolderOpen, Click = LoadSubtitleFile });
                entries.Add(new MenuEntry { Text = _transcribeJob != null ? TranscribeMenuText.Replace("Транскрибация: ", "Транскрибация — ") : "Распознать речь в субтитры…", Glyph = Ico.Subtitles, Enabled = CanOpenTranscribeMenu, Click = ActTranscribeDialog });
                if (_current != null && !_current.IsOnline)
                    entries.Add(new MenuEntry { Text = "Найти субтитры рядом с видео", Glyph = Ico.Search, Click = () => { Player.RescanSubs(); Toast("Поиск субтитров…", 1500, true); } });
            }
            MenuPopup.Show(this, entries, MenuPointAbove(anchor, false), false);
        }

        private void LoadSubtitleFile()
        {
            using (var dlg = new OpenFileDialog
            {
                Title = "Загрузить субтитры",
                Filter = "Субтитры|*.srt;*.ass;*.ssa;*.vtt;*.sub;*.sup|Все файлы|*.*",
                CheckFileExists = true,
                InitialDirectory = _current != null && !_current.IsOnline && _current.Source != null ? Path.GetDirectoryName(_current.Source) : null
            })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    Player.LoadSubtitle(dlg.FileName, true);
                    Toast("Субтитры загружены", 1500, true);
                    _videoBar.RefreshButtons();
                }
            }
        }

        public void ShowSpeedMenu(Control anchor)
        {
            if (!_ready || Player == null) return;
            if (_speedPopup != null && !_speedPopup.IsDisposed) { _speedPopup.Close(); _speedPopup = null; return; }
            TipWindow.HideTip();
            var popup = new SpeedPopup(this, Player.Speed);
            _speedPopup = popup;
            popup.FormClosed += (s, e) => { if (_speedPopup == popup) _speedPopup = null; };
            popup.ShowAbove(this, anchor.RectangleToScreen(anchor.ClientRectangle));
        }

        /// <summary>Applies a speed chosen in the speed popup (slider drag = live, commit = persist).</summary>
        public void ApplySpeedFromPopup(double v, bool commit)
        {
            if (!_ready || Player == null) return;
            double sp = Math.Round(Math.Max(0.25, Math.Min(4.0, v)), 2);
            Player.SetSpeed(sp);
            _lastSpeed = sp;
            if (commit)
            {
                S.Speed = sp;
                _saveTimer.Stop(); _saveTimer.Start();
            }
            _videoBar.RefreshButtons();
            _audioBar.RefreshButtons();
        }

        private void SetSpeedUser(double v)
        {
            if (!_ready) return;
            double sp = Math.Round(Math.Max(0.1, Math.Min(4.0, v)), 2);
            Player.SetSpeed(sp);
            S.Speed = sp;
            _lastSpeed = sp;
            _saveTimer.Stop(); _saveTimer.Start();
            Toast(sp == 1.0 ? "Обычная скорость" : "Скорость " + sp.ToString("0.##", CultureInfo.InvariantCulture) + "×", 1300, true);
            _videoBar.RefreshButtons();
            _audioBar.RefreshButtons();
            if (_speedPopup != null && !_speedPopup.IsDisposed) _speedPopup.SyncSpeed(sp);
        }

        public void ShowMoreMenu(Control anchor)
        {
            var p = Player;
            bool hasFile = _current != null && p != null && !p.Idle;
            bool hasVideo = hasFile && p.VideoTrackCount > 0;
            var e = new List<MenuEntry>();
            e.Add(new MenuEntry { Text = "Информация о файле", Shortcut = "I", Glyph = Ico.Info, Enabled = _current != null, Click = ShowInfoDialog });
            e.Add(new MenuEntry { Text = "Снимок кадра", Shortcut = "Ctrl+S", Glyph = Ico.Camera, Enabled = hasVideo, Click = ActScreenshot });
            if (hasVideo) e.Add(new MenuEntry { Text = "Соотношение сторон…", Glyph = Ico.Aspect, Click = () => ShowAspectMenu(anchor) });
            if (hasVideo) e.Add(new MenuEntry { Text = "Повернуть на 90°", Glyph = Ico.Crop, Click = () => { Player.CycleProp("video-rotate", "0", "90", "180", "270"); Toast("Поворот кадра", 1200, true); } });
            e.Add(new MenuEntry { Separator = true });
            e.Add(new MenuEntry { Text = "Открыть файл…", Shortcut = "Ctrl+O", Glyph = Ico.FolderOpen, Click = () => ActOpenFiles() });
            e.Add(new MenuEntry { Text = "Открыть ссылку…", Shortcut = "Ctrl+U", Glyph = Ico.Link, Click = ActOpenUrlDialog });
            e.Add(new MenuEntry { Text = TranscribeMenuText, Glyph = Ico.Subtitles, Enabled = CanOpenTranscribeMenu, Click = ActTranscribeDialog });
            e.Add(new MenuEntry { Separator = true });
            e.Add(new MenuEntry { Text = "Компактное окно (аудио)", Shortcut = "Ctrl+Shift+P", Glyph = Ico.PictureInPicture, Enabled = _audioMode, Click = ActCompactToggle });
            e.Add(new MenuEntry { Text = "Лёгкий режим", Checked = S.LiteMode, Click = ToggleLiteMode });
            e.Add(new MenuEntry { Text = "Горячие клавиши", Shortcut = "F1", Glyph = Ico.Keyboard, Click = ShowHelpDialog });
            MenuPopup.Show(this, e, MenuPointAbove(anchor, true), true);
        }

        private void ToggleLiteMode()
        {
            S.LiteMode = !S.LiteMode;
            OnSettingsChanged();
            Toast(S.LiteMode ? "Лёгкий режим включён" : "Лёгкий режим выключен");
        }

        private void ShowAspectMenu(Control anchor)
        {
            var p = Player;
            string curAspect = p != null ? (p.GetProp("video-aspect-override") ?? "-1") : "-1";
            bool stretch = p != null && p.GetProp("keepaspect") == "no";
            double pan = 0;
            if (p != null) double.TryParse(p.GetProp("panscan") ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture, out pan);
            var e = new List<MenuEntry>
            {
                new MenuEntry { Text = "Вписать (исходные пропорции)", Checked = !stretch && pan < 0.01 && curAspect == "-1" && curAspect != null, Click = () => SetAspect("-1", true, 0, "Вписано") },
                new MenuEntry { Text = "Заполнить окно (обрезать края)", Checked = !stretch && pan > 0.5, Click = () => SetAspect("-1", true, 1, "Заполнение окна") },
                new MenuEntry { Text = "Растянуть на всё окно", Checked = stretch, Click = () => SetAspect("-1", false, 0, "Растянуто") },
                new MenuEntry { Separator = true },
            };
            foreach (var a in new[] { "16:9", "4:3", "1:1", "21:9", "2.35:1" })
            {
                string val = a;
                e.Add(new MenuEntry { Text = val, Checked = !stretch && curAspect == val, Click = () => SetAspect(val, true, 0, "Формат " + val) });
            }
            MenuPopup.Show(this, e, MenuPointAbove(anchor, true), true);
        }

        private void SetAspect(string aspect, bool keepAspect, double panscan, string toast)
        {
            if (!_ready) return;
            Player.SetProp("video-aspect-override", aspect);
            Player.SetProp("keepaspect", keepAspect ? "yes" : "no");
            Player.SetProp("panscan", panscan.ToString("0.##", CultureInfo.InvariantCulture));
            Toast(toast, 1300, true);
        }

        public void ShowContextMenu(Control anchor, Point screenPt)
        {
            var p = Player;
            var e = new List<MenuEntry>
            {
                new MenuEntry { Text = p != null && p.Paused ? "Воспроизвести" : "Пауза", Glyph = p != null && p.Paused ? Ico.Play : Ico.Pause, Click = TogglePlayPause },
                new MenuEntry { Text = "Следующее", Shortcut = "N", Glyph = Ico.Next, Enabled = CanNext, Click = ActNext },
                new MenuEntry { Text = "Предыдущее", Shortcut = "P", Glyph = Ico.Prev, Enabled = CanPrev, Click = ActPrev },
                new MenuEntry { Separator = true },
                new MenuEntry { Text = SubtitlesOn ? "Скрыть субтитры" : "Показать субтитры", Shortcut = "V", Glyph = SubtitlesOn ? Ico.Subtitles : Ico.SubtitlesOff, Enabled = HasSubtitleTracks, Click = () => { Player.ToggleSubs(); } },
            };
            if (p != null && p.AudioTracks.Count > 1) e.Add(new MenuEntry { Text = "Аудиодорожка…", Glyph = Ico.Audiotrack, Click = () => ShowAudioMenu(_videoBar.BtnAudio) });
            e.Add(new MenuEntry { Text = "Скорость…", Glyph = Ico.Speed, Click = () => ShowSpeedMenu(_videoBar.BtnSpeed) });
            e.Add(new MenuEntry { Separator = true });
            if (p != null && p.VideoTrackCount > 0) e.Add(new MenuEntry { Text = "Снимок кадра", Shortcut = "Ctrl+S", Glyph = Ico.Camera, Click = ActScreenshot });
            if (CurrentIsOnline) e.Add(new MenuEntry { Text = _downloadCts != null ? "Отменить загрузку" : "Скачать видео", Glyph = Ico.Download, Click = ActDownloadCurrent });
            else if (CanOpenTranscribeMenu) e.Add(new MenuEntry { Text = TranscribeMenuText, Glyph = Ico.Subtitles, Click = ActTranscribeDialog });
            e.Add(new MenuEntry { Text = "Информация", Shortcut = "I", Glyph = Ico.Info, Click = ShowInfoDialog });
            e.Add(new MenuEntry { Text = "Очередь", Shortcut = "Ctrl+L", Glyph = Ico.QueueMusic, Click = () => TogglePlaylist() });
            e.Add(new MenuEntry { Separator = true });
            e.Add(new MenuEntry { Text = _audioMode ? "Компактное окно" : "Мини-режим (только аудио)", Glyph = Ico.PictureInPicture, Enabled = _audioMode, Click = ActCompactToggle });
            e.Add(new MenuEntry { Text = _fullscreen ? "Выйти из полноэкранного режима" : "Во весь экран", Shortcut = "F", Glyph = _fullscreen ? Ico.FullscreenExit : Ico.Fullscreen, Click = () => ActFullscreenToggle() });
            MenuPopup.Show(this, e, screenPt, false);
        }

        public void ShowRecentItemMenu(int index, Point screenPt)
        {
            if (index < 0 || index >= _recentCache.Length) return;
            var entry = _recentCache[index];
            var e = new List<MenuEntry>
            {
                new MenuEntry { Text = "Открыть", Glyph = Ico.Play, Click = () => ActOpenRecent(entry) },
            };
            if (entry.IsOnline)
            {
                e.Add(new MenuEntry { Text = "Копировать ссылку", Glyph = Ico.Link, Click = () => { try { Clipboard.SetText(entry.Source ?? ""); Toast("Ссылка скопирована", 1300, true); } catch { } } });
            }
            else if (entry.Source != null && File.Exists(entry.Source))
            {
                e.Add(new MenuEntry { Text = "Показать в проводнике", Glyph = Ico.FolderOpen, Click = () => RevealInExplorer(entry.Source) });
            }
            e.Add(new MenuEntry { Separator = true });
            e.Add(new MenuEntry { Text = "Убрать из недавнего", Glyph = Ico.Close, Click = () => ActRemoveRecent(entry) });
            MenuPopup.Show(this, e, screenPt, false);
        }

        // ================= Dialogs =================
        public void ShowLogDialog(string title, string text)
        {
            if (string.IsNullOrEmpty(text)) text = "Дополнительных сведений нет.";
            using (var dlg = new LogDialog(this, title, text) { Owner = this }) dlg.ShowDialog(this);
        }

        private InfoDialog _infoDialog;

        public void ShowInfoDialog(string title, List<KeyValuePair<string, string>> rows)
        {
            if (_infoDialog != null && !_infoDialog.IsDisposed)
            {
                try { _infoDialog.Activate(); } catch { }
                return;
            }
            // Modeless dialog: do NOT wrap in using (disposal happens on FormClosed).
            var dlg = new InfoDialog(this, title, rows) { Owner = this };
            _infoDialog = dlg;
            dlg.FormClosed += (s, e) => { if (_infoDialog == dlg) _infoDialog = null; dlg.Dispose(); };
            dlg.Show(this);
            dlg.Activate();
            dlg.FitToContent(Ui.P(600));
        }

        private static KeyValuePair<string, string> KV(string k, string v) => new KeyValuePair<string, string>(k, string.IsNullOrWhiteSpace(v) ? "—" : v);

        private string DecoderStatus()
        {
            var p = Player;
            if (p == null || p.Idle) return "—";
            string codec = string.IsNullOrEmpty(p.VideoCodec) ? "видео" : p.VideoCodec.Split(' ')[0];
            string cur = p.HwdecCurrent ?? "";
            if (cur.Length == 0 || cur == "no") return "программное (" + codec + ")";
            return cur + " (" + (string.IsNullOrEmpty(p.HwdecCodec) ? codec : p.HwdecCodec) + ")";
        }

        public void ShowInfoDialog()
        {
            var p = Player;
            if (_current == null) { ShowHelpDialog(); return; }
            var rows = new List<KeyValuePair<string, string>>();
            string name = _audioMode && !string.IsNullOrEmpty(_audioTitle) ? _audioTitle : WindowTitleText;
            rows.Add(KV("Название", name));
            if (_audioMode && !string.IsNullOrEmpty(_audioArtist)) rows.Add(KV("Исполнитель", _audioArtist));
            if (_current.IsOnline) rows.Add(KV("Ссылка", _current.Url ?? _current.Source));
            else rows.Add(KV("Путь", _current.Source));
            if (p != null && !p.Idle)
            {
                bool video = p.VideoTrackCount > 0 && !_audioMode;
                rows.Add(KV("Тип", _current.IsOnline ? (video ? "Онлайн-видео" : "Онлайн-аудио") : (video ? "Видео" : _current.Kind == MediaKind.Image ? "Изображение" : "Аудио")));
                rows.Add(KV("Длительность", p.Duration > 0 ? Fmt.Time(p.Duration) + $" ({p.Duration:0.0} с)" : "неизвестно"));
                if (video)
                {
                    rows.Add(KV("Разрешение", p.Width > 0 ? $"{p.Width} × {p.Height}" : "—"));
                    if (p.Fps > 0) rows.Add(KV("Частота кадров", p.Fps.ToString("0.###", CultureInfo.InvariantCulture) + " кадр/с"));
                    rows.Add(KV("Видеокодек", p.VideoCodec));
                }
                if (p.AudioTrackCount > 0)
                {
                    string a = p.AudioCodec;
                    if (!string.IsNullOrEmpty(p.AudioChannelsName)) a += " · " + p.AudioChannelsName;
                    if (p.AudioRate > 0) a += $" · {p.AudioRate} Гц";
                    rows.Add(KV("Аудиокодек", a));
                }
                rows.Add(KV("Контейнер", p.FormatName));
                if (p.FileSize > 0) rows.Add(KV("Размер файла", Fmt.Size(p.FileSize)));
                rows.Add(KV("Декодирование", DecoderStatus()));
                rows.Add(KV("Дорожки", $"аудио: {p.AudioTrackCount} · субтитры: {p.SubTrackCount}"));
                rows.Add(KV("Скорость", p.Speed.ToString("0.##", CultureInfo.InvariantCulture) + "×"));
            }
            ShowInfoDialog("Информация о файле", rows);
        }

        public void ShowHelpDialog()
        {
            var rows = new List<KeyValuePair<string, string>>
            {
                KV("Пробел / K", "Воспроизведение и пауза"),
                KV("← / →", "Перемотка на 10 секунд"),
                KV("Shift + ← / →", "Перемотка на 2 секунды"),
                KV("Ctrl + ← / →", "Перемотка на 60 секунд"),
                KV("Page Up / Page Down", "Перемотка на 10 минут"),
                KV("↑ / ↓", "Громкость ±5%"),
                KV("M", "Выключить / включить звук"),
                KV("P / N", "Предыдущий / следующий файл"),
                KV("[ / ]  и  \\", "Скорость: медленнее, быстрее, обычная"),
                KV("0 … 9", "Переход к 0% … 90% длительности"),
                KV("F / F11 / Enter", "Во весь экран (или двойной щелчок по видео)"),
                KV("Esc", "Выйти из полноэкранного режима, закрыть панель"),
                KV("V / Shift+V", "Субтитры: след. дорожка / скрыть-показать"),
                KV("B", "Следующая аудиодорожка"),
                KV("R / S", "Повтор / перемешивание"),
                KV("I", "Информация о файле"),
                KV("F1", "Эта справка"),
                KV("Ctrl + S", "Снимок кадра"),
                KV("Ctrl + O", "Открыть файл"),
                KV("Ctrl + U", "Открыть ссылку"),
                KV("Ctrl + V", "Вставить ссылку из буфера и открыть"),
                KV("Ctrl + L", "Показать / скрыть очередь"),
                KV("Ctrl + ,", "Настройки"),
                KV("Ctrl + Shift + P", "Компактное окно (для аудио)"),
                KV("Ctrl + Backspace", "Остановить и вернуться на главный экран"),
                KV("Tab, Enter", "Переход по кнопкам и нажатие"),
                KV("Громкость: колесо мыши", "Над видео — изменить громкость"),
                KV("Двойной щелчок по видео", "Во весь экран / обратно"),
                KV("Правый щелчок по видео", "Контекстное меню"),
            };
            ShowInfoDialog("Горячие клавиши", rows);
        }

        public void ShowDurationJump()
        {
            if (!_ready || Player == null || Player.Duration <= 0) return;
            Toast("Клавиши 0…9 — быстрый переход по длительности", 1800, true);
        }

        public void ShowDurationInfo()
        {
            if (!_ready || Player == null || Player.Duration <= 0) return;
            Toast("Позиция " + Fmt.Time(Player.Time) + " из " + Fmt.Time(Player.Duration), 1600, true);
        }

        // ================= Media keys =================
        private int _lastAppCmd;
        private int _lastAppCmdAt;

        /// <summary>Handles a media-key command (⏯ / Stop / ⏭ / ⏮ / Play / Pause). Such a key press reaches us
        /// in two shapes: as WM_APPCOMMAND and/or as WM_KEYDOWN with VK_MEDIA_* / VK_PAUSE (which ProcessCmdKey
        /// maps to the same app commands). One press can deliver both, so a repeat of the same command within
        /// 350 ms is treated as the same press — otherwise pause would toggle twice and appear to do nothing.</summary>
        public bool HandleAppCommand(int cmd)
        {
            bool known = cmd == NativeMethods.APPCOMMAND_MEDIA_PLAY_PAUSE || cmd == NativeMethods.APPCOMMAND_MEDIA_STOP
                         || cmd == NativeMethods.APPCOMMAND_MEDIA_NEXTTRACK || cmd == NativeMethods.APPCOMMAND_MEDIA_PREVIOUSTRACK
                         || cmd == NativeMethods.APPCOMMAND_MEDIA_PLAY || cmd == NativeMethods.APPCOMMAND_MEDIA_PAUSE;
            if (!known) return false;
            int now = Environment.TickCount;
            if (_lastAppCmd == cmd && unchecked((uint)(now - _lastAppCmdAt)) < 350u) return true;
            _lastAppCmd = cmd; _lastAppCmdAt = now;

            if (_dialogOpen || _current == null || _showHome)
            {
                // On the home screen the play key starts the queue, like Space does.
                if ((cmd == NativeMethods.APPCOMMAND_MEDIA_PLAY_PAUSE || cmd == NativeMethods.APPCOMMAND_MEDIA_PLAY)
                    && !_dialogOpen && _queue.Count > 0)
                    PlayQueueIndex(Math.Max(0, Math.Min(_queue.Count - 1, _queueIndex < 0 ? 0 : _queueIndex)), true);
                return true;
            }
            switch (cmd)
            {
                case NativeMethods.APPCOMMAND_MEDIA_PLAY_PAUSE:
                    TogglePlayPause();
                    break;
                case NativeMethods.APPCOMMAND_MEDIA_PLAY:
                    if (Player != null && Player.Paused) TogglePlayPause();
                    break;
                case NativeMethods.APPCOMMAND_MEDIA_PAUSE:
                    if (Player != null && !Player.Paused) TogglePlayPause();
                    break;
                case NativeMethods.APPCOMMAND_MEDIA_STOP:
                    GoHome();
                    break;
                case NativeMethods.APPCOMMAND_MEDIA_NEXTTRACK:
                    ActNext();
                    break;
                case NativeMethods.APPCOMMAND_MEDIA_PREVIOUSTRACK:
                    ActPrev();
                    break;
            }
            return true;
        }

        // ================= Keyboard =================
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (Perf.Enabled) Perf.Mark($"key {keyData}");
            if (_dialogOpen) return base.ProcessCmdKey(ref msg, keyData);
            var key = keyData & Keys.KeyCode;
            bool ctrl = (keyData & Keys.Control) != 0;
            bool shift = (keyData & Keys.Shift) != 0;
            bool alt = (keyData & Keys.Alt) != 0;
            var ac = ActiveControl;
            if (ac is TextBoxBase) return base.ProcessCmdKey(ref msg, keyData);
            if (_kbMode)
            {
                if ((key == Keys.Space || key == Keys.Enter) && (ac is IconButton || ac is ButtonEx || ac is LinkEx || ac is CheckBoxEx || ac is SegmentedControl))
                    return base.ProcessCmdKey(ref msg, keyData);
                if (ac is Slider && (key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || key == Keys.Home || key == Keys.End))
                    return base.ProcessCmdKey(ref msg, keyData);
            }
            if (key == Keys.Tab && !ctrl && !alt)
            {
                _kbMode = true;
                return base.ProcessCmdKey(ref msg, keyData);
            }
            if (!ctrl && !alt)
            {
                // Keyboard media keys: Play/Pause (⏯), Stop, next/previous track, and the Pause/Break key.
                int mediaCmd = key == Keys.MediaPlayPause || key == Keys.Pause ? NativeMethods.APPCOMMAND_MEDIA_PLAY_PAUSE
                    : key == Keys.MediaStop ? NativeMethods.APPCOMMAND_MEDIA_STOP
                    : key == Keys.MediaNextTrack ? NativeMethods.APPCOMMAND_MEDIA_NEXTTRACK
                    : key == Keys.MediaPreviousTrack ? NativeMethods.APPCOMMAND_MEDIA_PREVIOUSTRACK : 0;
                if (mediaCmd != 0) { HandleAppCommand(mediaCmd); return true; }
            }

            if (key == Keys.Escape)
            {
                if (_statusVisible) { ActDismissError(); return true; }
                if (_settingsVisible) { ToggleSettings(false); return true; }
                if (_fullscreen) { SetFullscreen(false); return true; }
                if (_playlistVisible) { TogglePlaylist(false); return true; }
                return true;
            }

            if (ctrl && !alt)
            {
                if (key == Keys.P && shift) { ActCompactToggle(); return true; }
                switch (key)
                {
                    case Keys.O: ActOpenFiles(); return true;
                    case Keys.U: ActOpenUrlDialog(); return true;
                    case Keys.V:
                        if (_current == null || _showHome)
                        {
                            try
                            {
                                if (Clipboard.ContainsText())
                                {
                                    string t = Clipboard.GetText().Trim();
                                    if (IsUrl(t)) { OpenUrl(t, null); return true; }
                                }
                            }
                            catch { }
                            ActOpenUrlDialog();
                        }
                        return true;
                    case Keys.S: ActScreenshot(); return true;
                    case Keys.L: TogglePlaylist(); return true;
                    case Keys.Oemcomma: ToggleSettings(); return true;
                    case Keys.Q: Close(); return true;
                    case Keys.Back: GoHome(); return true;
                    case Keys.Left: ActSeekRel(-60); return true;
                    case Keys.Right: ActSeekRel(60); return true;
                    case Keys.Up: ActVolumeStep(5, true); return true;
                    case Keys.Down: ActVolumeStep(-5, true); return true;
                }
            }

            if (key == Keys.F1) { ShowHelpDialog(); return true; }
            if (key == Keys.F11) { ActFullscreenToggle(); return true; }

            if (_current == null || _showHome)
            {
                if (key == Keys.F) { ActFullscreenToggle(); return true; }
                if (key == Keys.Space || key == Keys.Enter)
                {
                    if (_queue.Count > 0) { PlayQueueIndex(Math.Max(0, Math.Min(_queue.Count - 1, _queueIndex < 0 ? 0 : _queueIndex)), true); return true; }
                }
                if (key == Keys.Escape)
                {
                    if (_fullscreen) { SetFullscreen(false); return true; }
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            switch (key)
            {
                case Keys.Space:
                case Keys.K: TogglePlayPause(); return true;
                case Keys.F:
                case Keys.Enter: ActFullscreenToggle(); return true;
                case Keys.Left: ActSeekRel(shift ? -2 : -(S != null ? S.SeekStepBack : 10)); return true;
                case Keys.Right: ActSeekRel(shift ? 2 : (S != null ? S.SeekStepFwd : 10)); return true;
                case Keys.Up: ActVolumeStep(5, true); return true;
                case Keys.Down: ActVolumeStep(-5, true); return true;
                case Keys.M: ActToggleMute(); Toast(Player.Muted ? "Звук выключен" : "Звук включён", 1200, true); return true;
                case Keys.N: ActNext(); return true;
                case Keys.P: ActPrev(); return true;
                case Keys.V:
                    if (shift) { Player.ToggleSubs(); Toast(Player.SubsVisible ? "Субтитры показаны" : "Субтитры скрыты", 1200, true); }
                    else { Player.CycleSubtitle(); var cur = Player.SubTracks.FirstOrDefault(t => t.Selected); Toast(cur != null && Player.SubsVisible ? "Субтитры: " + cur.Format : "Субтитры выключены", 1400, true); }
                    _videoBar.RefreshButtons();
                    return true;
                case Keys.B:
                    if (Player.AudioTracks.Count > 1) { Player.CycleAudio(); var cur = Player.AudioTracks.FirstOrDefault(t => t.Selected); Toast("Аудио: " + (cur != null ? TrackLabel(cur) : ""), 1500, true); }
                    else Toast("Другая аудиодорожка не найдена", 1400, true);
                    return true;
                case Keys.OemOpenBrackets: Player.NudgeSpeed(-1); ToastSpeed(); return true;
                case Keys.OemCloseBrackets: Player.NudgeSpeed(1); ToastSpeed(); return true;
                case Keys.OemBackslash: SetSpeedUser(1.0); return true;
                case Keys.I: ShowInfoDialog(); return true;
                case Keys.R: ActCycleRepeat(); return true;
                case Keys.S when !ctrl: ActToggleShuffle(); return true;
                case Keys.PageUp: ActSeekRel(-600); return true;
                case Keys.PageDown: ActSeekRel(600); return true;
                case Keys.D0: case Keys.NumPad0: SeekPercent(0); return true;
                case Keys.D1: case Keys.NumPad1: SeekPercent(10); return true;
                case Keys.D2: case Keys.NumPad2: SeekPercent(20); return true;
                case Keys.D3: case Keys.NumPad3: SeekPercent(30); return true;
                case Keys.D4: case Keys.NumPad4: SeekPercent(40); return true;
                case Keys.D5: case Keys.NumPad5: SeekPercent(50); return true;
                case Keys.D6: case Keys.NumPad6: SeekPercent(60); return true;
                case Keys.D7: case Keys.NumPad7: SeekPercent(70); return true;
                case Keys.D8: case Keys.NumPad8: SeekPercent(80); return true;
                case Keys.D9: case Keys.NumPad9: SeekPercent(90); return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void ToastSpeed()
        {
            double s = Player.Speed;
            Toast(s == 1.0 ? "Обычная скорость" : "Скорость " + s.ToString("0.##", CultureInfo.InvariantCulture) + "×", 1300, true);
            _videoBar.RefreshButtons(); _audioBar.RefreshButtons();
        }

        private void SeekPercent(double pct)
        {
            if (!_ready || Player.Idle || Player.Duration <= 0) return;
            double t = Player.Duration * pct / 100.0;
            Player.Seek(t);
            Toast($"{pct}% · {Fmt.Time(t)}", 1200, true);
        }
    }
}
