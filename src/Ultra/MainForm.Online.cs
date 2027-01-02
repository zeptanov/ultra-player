using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    internal sealed partial class MainForm
    {
        private bool _resolving;
        private CancellationTokenSource _resolveCts;
        private MediaItem _resolvingItem;
        private UrlDialog _resolvingDialog;
        private System.Windows.Forms.Timer _connectTimer;
        private bool _connecting;
        private bool _dialogOpen;
        private CancellationTokenSource _downloadCts;
        private string _lastError;
        private string _lastErrorLog = "";

        private static readonly Regex SchemeRe = new Regex(@"^[a-zA-Z][a-zA-Z0-9+.\-]*://", RegexOptions.Compiled);

        public static bool IsUrl(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim();
            if (!SchemeRe.IsMatch(s)) return false;
            // Only web links are accepted: file://, javascript: and custom schemes are rejected.
            if (!Uri.TryCreate(s, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return false;
            return u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps;
        }

        private static bool LooksLikeDirectMediaUrl(string url)
        {
            try
            {
                var u = new Uri(url);
                string ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
                switch (ext)
                {
                    case ".m3u8": case ".mpd": case ".mp4": case ".mkv": case ".webm": case ".mov": case ".m4v": case ".avi": case ".ts":
                    case ".mp3": case ".flac": case ".ogg": case ".opus": case ".wav": case ".m4a": case ".aac":
                        return true;
                }
            }
            catch { }
            return false;
        }

        private string QualityArg()
        {
            switch (S.Quality)
            {
                case "720": return "720";
                case "1080": return "1080";
                case "1440": return "1440";
                case "2160": return "2160";
                case "best": return "best";
                default: return "1080";
            }
        }

        // ================= URL dialog =================
        public void ActOpenUrlDialog()
        {
            if (_dialogOpen || _fatal) return;
            string prefill = "";
            try { if (Clipboard.ContainsText()) { string t = Clipboard.GetText().Trim(); if (IsUrl(t)) prefill = t; } } catch { }
            if (prefill.Length == 0 && !string.IsNullOrEmpty(S.LastUrl)) prefill = S.LastUrl;
            ShowUrlDialog(prefill, false);
        }

        private void ShowUrlDialog(string prefill, bool autoSubmit)
        {
            if (_dialogOpen || _fatal) return;
            _dialogOpen = true;
            var dlg = new UrlDialog(this, prefill) { Owner = this };
            _urlDialog = dlg;
            dlg.Submitted += text => OnUrlDialogSubmitted(dlg, text);
            dlg.CancelRequested += () => { try { _resolveCts?.Cancel(); } catch { } };
            dlg.FormClosed += (s, e) =>
            {
                _dialogOpen = false;
                if (_urlDialog == dlg) _urlDialog = null;
            };
            dlg.Shown += (s, e) =>
            {
                if (autoSubmit) BeginInvoke((Action)(() => { if (!dlg.IsDisposed && dlg.Visible && dlg.CurrentState == UrlDialog.State.Input) dlg.TriggerSubmit(); }));
            };
            dlg.Show(this);
        }

        private string NormalizeUrlInput(string raw)
        {
            string s = (raw ?? "").Trim().Trim('"');
            if (s.Length == 0) return s;
            if (File.Exists(s) || Directory.Exists(s)) return s;
            if (!SchemeRe.IsMatch(s))
            {
                if (!s.Contains(" ") && Regex.IsMatch(s, @"^[\w.-]+\.[a-zA-Z]{2,}(/.*)?$")) s = "https://" + s;
            }
            return s;
        }

        private void OnUrlDialogSubmitted(UrlDialog dlg, string raw)
        {
            string text = NormalizeUrlInput(raw);
            if (text.Length == 0) { dlg.SetError("Введите ссылку", "Вставьте адрес видео или аудио в поле выше.", ""); dlg.FocusInput(); return; }
            if (File.Exists(text)) { dlg.Close(); ActOpenFiles(new[] { text }); return; }
            if (Directory.Exists(text)) { dlg.Close(); OpenFolder(text); return; }
            if (!IsUrl(text)) { dlg.SetError("Это не похоже на ссылку", "Ссылка должна начинаться с http:// или https://. Например: https://youtu.be/…", ""); dlg.FocusInput(); return; }
            S.LastUrl = text;

            if (LooksLikeDirectMediaUrl(text))
            {
                dlg.Close();
                OpenDirectUrl(text);
                return;
            }
            if (_resolving)
            {
                dlg.SetError("Уже выполняется открытие ссылки", "Дождитесь завершения или отмените текущую операцию.", "");
                return;
            }
            var item = new MediaItem
            {
                Id = _nextId++, Source = text, Url = text, Title = text, Uploader = "", IsOnline = true, NeedsResolve = true,
                Kind = MediaKind.Video, LoadTarget = null
            };
            _queue.Clear(); _queue.Add(item); RebuildQueueView(); _queueIndex = 0;
            _current = item; _showHome = false; _lastError = null; _lastErrorLog = "";
            RefreshQueueUi();
            ResolveAndPlay(item, dlg);
        }

        /// <summary>Used for URLs from command line, drag-drop, single-instance forwarding and clipboard.</summary>
        public void OpenUrl(string url, string title)
        {
            url = NormalizeUrlInput(url);
            if (Directory.Exists(url)) { OpenFolder(url); return; }
            if (File.Exists(url)) { ActOpenFiles(new[] { url }); return; }
            if (!IsUrl(url)) { Toast("Это не похоже на ссылку"); return; }
            if (!_ready) { InitPlayer(); if (!_ready) return; }
            S.LastUrl = url;
            if (LooksLikeDirectMediaUrl(url)) { OpenDirectUrl(url); return; }
            var item = new MediaItem
            {
                Id = _nextId++, Source = url, Url = url,
                Title = string.IsNullOrWhiteSpace(title) ? url : title,
                Uploader = "", IsOnline = true, NeedsResolve = true, Kind = MediaKind.Video
            };
            CancelResolveInternal();
            _queue.Clear(); _queue.Add(item); RebuildQueueView(); _queueIndex = 0;
            _current = item; _showHome = false; _lastError = null; _lastErrorLog = "";
            RefreshQueueUi();
            ResolveAndPlay(item, null);
        }

        private void OpenDirectUrl(string url)
        {
            if (!_ready) { InitPlayer(); if (!_ready) return; }
            string ext = "";
            string title = "Онлайн-поток";
            try
            {
                var u = new Uri(url);
                ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
                string fn = Path.GetFileName(u.AbsolutePath);
                title = !string.IsNullOrEmpty(fn) ? Uri.UnescapeDataString(fn) : u.Host;
            }
            catch { }
            var item = new MediaItem
            {
                Id = _nextId++, Source = url, Url = url, LoadTarget = url,
                Title = title, IsOnline = true, NeedsResolve = false,
                Kind = Metadata.IsAudioExtension(ext) ? MediaKind.Audio : MediaKind.Video
            };
            CancelResolveInternal();
            _queue.Clear(); _queue.Add(item); RebuildQueueView(); _queueIndex = 0;
            _current = item; _showHome = false; _lastError = null; _lastErrorLog = "";
            RefreshQueueUi();
            PlayResolved(item, false);
        }

        // ================= Resolve & play =================
        private void ResolveAndPlay(MediaItem item, UrlDialog dlg)
        {
            if (!_ready) { InitPlayer(); if (!_ready) return; }
            if (_resolving) { try { _resolveCts?.Cancel(); } catch { } }
            _resolving = true;
            _resolvingItem = item;
            _resolvingDialog = dlg;
            _resolveCts = new CancellationTokenSource();
            var cts = _resolveCts;
            var ct = cts.Token;
            _lastError = null;

            if (dlg != null && !dlg.IsDisposed && dlg.Visible)
            {
                dlg.SetBusy("Получение информации…");
            }
            else
            {
                ShowLoadingInternal("Получение ссылки…", "yt-dlp извлекает ссылку на поток", true);
            }

            var yt = Yt;
            string quality = QualityArg();
            string url = item.Url;
            Perf.Mark("resolve start: " + url);
            Task.Run(() =>
            {
                try
                {
                    if (!yt.IsAvailable)
                    {
                        if (yt.HasBundled) yt.EnsureInstalled(false);
                        if (!yt.IsAvailable)
                        {
                            ReportStage(dlg, "Загрузка компонента yt-dlp…");
                            string nv, e2;
                            bool ok = yt.Update(st => ReportStage(dlg, st), out nv, out e2, ct);
                            if (ct.IsCancellationRequested) throw new YtException(YtErrorKind.Cancelled, "Отменено");
                            if (!ok) throw new YtException(YtErrorKind.Network, "Не удалось установить компонент yt-dlp.", e2 ?? "");
                        }
                    }
                    ReportStage(dlg, "Получение информации…");
                    var info = yt.Extract(url, quality, null, null, ct, line => { });
                    if (ct.IsCancellationRequested) throw new YtException(YtErrorKind.Cancelled, "Отменено");
                    Perf.Mark("resolve done: " + (info.Title ?? ""));
                    PostToUi(() => FinishResolve(item, info, dlg, cts));
                }
                catch (YtException ex)
                {
                    PostToUi(() => FailResolve(item, ex, dlg, cts));
                }
                catch (Exception ex)
                {
                    PostToUi(() => FailResolve(item, new YtException(YtErrorKind.Other, ex.Message, ex.ToString()), dlg, cts));
                }
            });
        }

        private void ReportStage(UrlDialog dlg, string text)
        {
            PostToUi(() =>
            {
                if (dlg != null && !dlg.IsDisposed && dlg.Visible && dlg.CurrentState == UrlDialog.State.Busy)
                {
                    dlg.SetBusy(text);
                }
                else if (dlg == null && _statusVisible && _status.Current == StatusScreen.Kind.Loading)
                {
                    _status.ShowLoading(text, _resolvingItem != null ? _resolvingItem.Title : "", true);
                }
            });
        }

        private void FinishResolve(MediaItem item, StreamInfo info, UrlDialog dlg, CancellationTokenSource cts)
        {
            if (cts != _resolveCts) return;
            _resolving = false;
            _resolveCts = null;
            _resolvingDialog = null;
            _resolvingItem = null;
            try { cts.Dispose(); } catch { }

            item.Title = string.IsNullOrWhiteSpace(info.Title) ? item.Title : info.Title.Trim();
            item.Uploader = info.Uploader ?? "";
            item.DurationHint = info.Duration;
            item.LoadTarget = info.StreamUrl;
            item.AudioUrl = info.AudioUrl;
            item.HttpHeaders = MergeHeaders(info.Headers, info.AudioHeaders);
            item.Kind = info.IsAudioOnly ? MediaKind.Audio : MediaKind.Video;
            item.NeedsResolve = true;
            _audioRetryResolve = 0;

            if (dlg != null && !dlg.IsDisposed)
            {
                _dialogOpen = false;
                dlg.Close();
            }
            if (_urlDialog == dlg) _urlDialog = null;
            if (_current != item) return;
            HideStatus();
            RebuildQueueView();
            RefreshQueueUi();
            _lastError = null;
            PlayResolved(item, true);
        }

        private static Dictionary<string, string> MergeHeaders(Dictionary<string, string> a, Dictionary<string, string> b)
        {
            if (a == null && b == null) return null;
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (b != null) foreach (var kv in b) res[kv.Key] = kv.Value;
            if (a != null) foreach (var kv in a) res[kv.Key] = kv.Value;
            return res.Count > 0 ? res : null;
        }

        private void FailResolve(MediaItem item, YtException ex, UrlDialog dlg, CancellationTokenSource cts)
        {
            if (cts != _resolveCts) return;
            _resolving = false;
            _resolveCts = null;
            _resolvingDialog = null;
            _resolvingItem = null;
            try { cts.Dispose(); } catch { }

            if (ex.Kind == YtErrorKind.Cancelled)
            {
                if (dlg != null && !dlg.IsDisposed && dlg.Visible) dlg.ResetToInput();
                else { HideStatus(); LayoutChildren(); }
                return;
            }
            var d = DescribeYtError(ex.Kind);
            _lastError = d.msg;
            _lastErrorLog = string.IsNullOrEmpty(ex.Raw) ? ex.Message : ex.Raw;
            if (dlg != null && !dlg.IsDisposed && dlg.Visible)
            {
                dlg.SetError(d.msg, d.hint, ex.Raw ?? ex.Message ?? "");
                return;
            }
            HideStatus();
            ShowErrorInternal(d.title, d.msg, d.hint, true, _lastErrorLog.Length > 0, true);
        }

        private static (string title, string msg, string hint) DescribeYtError(YtErrorKind kind)
        {
            switch (kind)
            {
                case YtErrorKind.Network: return ("Нет связи с сервисом", "Не удалось подключиться к сайту или получить данные о видео.", "Проверьте подключение к интернету и нажмите «Повторить».");
                case YtErrorKind.Unsupported: return ("Ссылка не поддерживается", "Сервис не поддерживается yt-dlp или ссылка ведёт не на видео.", "Проверьте ссылку или попробуйте открыть видео с другого сайта.");
                case YtErrorKind.GeoBlocked: return ("Видео недоступно в вашем регионе", "Сервис ограничил доступ к этому видео для вашего региона.", "Попробуйте открыть другую ссылку.");
                case YtErrorKind.Private: return ("Видео недоступно", "Видео приватное, удалено или требует входа в аккаунт сервиса.", "Попробуйте открыть публичную ссылку.");
                case YtErrorKind.AgeRestricted: return ("Нужно подтверждение возраста", "Сервис требует подтверждения возраста для просмотра.", "Попробуйте другое видео.");
                case YtErrorKind.Live: return ("Трансляция ещё недоступна", "Запись или прямой эфир ещё не начались.", "Попробуйте открыть ссылку позже.");
                case YtErrorKind.ToolMissing: return ("Компонент yt-dlp не установлен", "Без него нельзя открывать онлайн-видео.", "Откройте «Настройки → Онлайн-видео» и нажмите «Установить».");
                default: return ("Не удалось открыть ссылку", "Сервис вернул ошибку или изменил формат данных.", "Попробуйте обновить yt-dlp в настройках или открыть ссылку позже.");
            }
        }

        private void PlayResolved(MediaItem item, bool withHeaders)
        {
            _loadSeq++;
            _audioRetryResolve = 0;
            _current = item;
            _queueIndex = _queue.IndexOf(item);
            if (_queueIndex < 0) { _queue.Insert(0, item); _queueIndex = 0; RebuildQueueView(); }
            _showHome = false;
            _audioMode = item.Kind == MediaKind.Audio;
            _pendingAudioHint = _audioMode;
            _audioMeta = null;
            _audioTitle = item.Title ?? ""; _audioArtist = item.Uploader ?? "";
            _compactTitle = _audioTitle; _compactArtist = _audioArtist; SetCover(null);
            if (_audioMode)
            {
                _audio.SetInfo(_audioTitle, _audioArtist, "", "Онлайн-поток", null);
            }
            HideStatus();
            _statusVisible = false;
            SetDragOverlay(false);
            _loadStartedAt = DateTime.Now;
            _connecting = true;
            _videoBar.ShowDownload = true;
            Settings.AtomicWrite(Path.Combine(S.DataDir, "last.txt"), item.Url ?? "");
            LayoutChildren();
            ShowConnectingDelayed();
            Perf.Mark("stream load: " + (item.Title ?? ""));
            _pendingStartToast = false; _pendingStartSec = 0;
            double resumeAt = 0;
            if (S.RememberPosition)
            {
                double saved = Store.GetPosition(item.Source);
                double dur = Store.GetDuration(item.Source);
                // A completed stream (position kept at the duration for the history bar) opens from the start.
                bool completed = dur > 0 && saved >= dur - 3;
                if (saved > 3 && !completed) { resumeAt = saved; _pendingStartToast = true; _pendingStartSec = saved; }
            }
            Player.LoadStream(item.LoadTarget, item.AudioUrl, item.HttpHeaders, resumeAt);
            Store.AddRecent(item);
            RefreshRecents();
            RefreshQueueUi();
        }

        private void ShowConnectingDelayed()
        {
            if (_connectTimer == null)
            {
                _connectTimer = new System.Windows.Forms.Timer { Interval = 1200 };
                _connectTimer.Tick += (s, e) =>
                {
                    _connectTimer.Stop();
                    if (_connecting && !_resolving) ShowLoadingInternal("Подключение к потоку…", _current != null ? _current.Title : "", true);
                };
            }
            _connectTimer.Stop();
            _connectTimer.Start();
        }

        private void StopConnectTimer()
        {
            if (_connectTimer != null) _connectTimer.Stop();
            _connecting = false;
        }

        private void ShowLoadingInternal(string title, string message, bool cancelable)
        {
            if (!IsHandleCreated) return;
            _status.ShowLoading(title, message, cancelable);
            _statusVisible = true;
            _overlayVisible = false;
            LayoutChildren();
            _status.Visible = true;
            _status.BringToFront();
            BringCaptureShieldToFront();
            _status.RelayoutPublic();
        }

        private void ShowErrorInternal(string title, string message, string hint, bool canRetry, bool canDetails, bool canDismiss)
        {
            StopConnectTimer();
            _lastError = message;
            if (!string.IsNullOrEmpty(_lastErrorLog) == false)
            {
                try
                {
                    var log = Player != null ? Player.GetLog() : new string[0];
                    if (log.Length > 0) _lastErrorLog = string.Join("\n", log.Skip(Math.Max(0, log.Length - 80)));
                }
                catch { }
            }
            _status.ShowError(title, message, hint, canRetry, canDetails && !string.IsNullOrEmpty(_lastErrorLog), canDismiss);
            _statusVisible = true;
            _overlayVisible = false;
            if (!_compactMode) { _videoBar.Visible = false; _audioBar.Visible = false; }
            LayoutChildren();
            if (!_compactMode)
            {
                _status.Visible = true;
                _status.BringToFront();
                BringCaptureShieldToFront();
                _status.RelayoutPublic();
            }
        }

        public void ActCancelResolve()
        {
            if (_resolving)
            {
                try { _resolveCts?.Cancel(); } catch { }
                return;
            }
            if (_connecting)
            {
                StopConnectTimer();
                StopAndShowHome();
            }
        }

        private void CancelResolveInternal()
        {
            try { _resolveCts?.Cancel(); _resolveCts?.Dispose(); } catch { }
            _resolveCts = null;
            _resolving = false;
            _resolvingDialog = null;
            _resolvingItem = null;
            if (_connectTimer != null) _connectTimer.Stop();
            _connecting = false;
        }

        public void ActRetry()
        {
            if (_fatal || _current == null) return;
            HideStatus();
            if (_current.IsOnline)
            {
                _current.NeedsResolve = true;
                _current.LoadTarget = null;
                ResolveAndPlay(_current, null);
            }
            else
            {
                PlayQueueIndex(_queueIndex, true);
            }
        }

        public void ActShowDetails()
        {
            string text = !string.IsNullOrEmpty(_lastErrorLog) ? _lastErrorLog : "";
            if (string.IsNullOrEmpty(text) && Player != null)
            {
                var log = Player.GetLog();
                text = string.Join("\n", log.Skip(Math.Max(0, log.Length - 120)));
            }
            if (string.IsNullOrEmpty(text)) text = "Дополнительных сведений нет.";
            ShowLogDialog("Подробности", text);
        }

        public void ActDismissError()
        {
            bool wasError = _lastError != null;
            HideStatus();
            if (_current == null || _showHome || wasError) { GoHome(); return; }
            LayoutChildren();
        }

        // ================= Download =================
        public void ActDownloadCurrent()
        {
            if (_current == null || !_current.IsOnline || string.IsNullOrEmpty(_current.Url)) return;
            if (_downloadCts != null) { try { _downloadCts.Cancel(); } catch { } _downloadCts = null; Toast("Загрузка отменена"); return; }
            if (!Yt.IsAvailable) { Toast("Компонент yt-dlp не установлен"); ToggleSettings(true, SettingsPanel.TabOnline); return; }
            string dir = string.IsNullOrEmpty(S.SaveDir) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Ultra") : S.SaveDir;
            try { Directory.CreateDirectory(dir); } catch { }
            var cts = new CancellationTokenSource();
            _downloadCts = cts;
            string url = _current.Url;
            Toast("Загрузка началась…");
            string quality = QualityArg();
            Task.Run(() =>
            {
                string err, outFile;
                bool ok = Yt.Download(url, quality, null, dir, "%(title).120s [%(id)s].%(ext)s", cts.Token, stage => PostToUi(() => Toast(stage, 1500, true)), out err, out outFile);
                PostToUi(() =>
                {
                    if (_downloadCts == cts) _downloadCts = null;
                    if (cts.IsCancellationRequested) return;
                    if (ok && !string.IsNullOrEmpty(outFile)) Toast("Скачано: " + Path.GetFileName(outFile));
                    else { _lastErrorLog = err ?? ""; ShowInfoDialog("Загрузка не удалась", new List<KeyValuePair<string, string>> { KV("Причина", err ?? "неизвестная ошибка"), KV("Папка", dir) }); }
                });
            });
        }

        // ================= Optional background tasks =================
        private void RunOptionalTasks()
        {
            Task.Run(() =>
            {
                try { Store.PrunePositions(); Store.SavePositions(); } catch { }
            });
            try { AutoCheckUpdatesIfDue(); } catch { }
            try
            {
                string cadence = S.YtDlpAutoUpdate;
                if (cadence == "never") return;
                DateTime last;
                if (!DateTime.TryParse(S.YtDlpLastCheck, out last)) last = DateTime.MinValue;
                var interval = cadence == "weekly" ? TimeSpan.FromDays(7) : TimeSpan.FromDays(1);
                if (DateTime.UtcNow - last < interval) return;
                var yt = Yt;
                Task.Run(() =>
                {
                    string err;
                    string latest = yt.GetLatestVersion(out err);
                    if (latest == null) return;
                    string cur = yt.GetVersion();
                    PostToUi(() =>
                    {
                        S.YtDlpLastCheck = DateTime.UtcNow.ToString("O");
                        S.Save();
                        if (cur != null && latest != cur) Toast("Доступно обновление yt-dlp: " + latest);
                    });
                });
            }
            catch { }
        }

        /// <summary>Entry point for files/URLs forwarded from a second instance.</summary>
        public void HandleExternalArgs(string[] args)
        {
            // A second launch (shortcut / taskbar / file) must bring a hidden-to-tray window back.
            if (_hiddenToTray) RestoreFromTray();
            if (args != null)
            {
                foreach (var a in args)
                {
                    if (string.IsNullOrWhiteSpace(a)) continue;
                    if (a == "--compact" || a == "--minimized") continue;
                    if (_compactVisible) ExitCompact();
                    if (IsUrl(a)) OpenUrl(a, null);
                    else if (Directory.Exists(a)) OpenFolder(a);
                    else if (File.Exists(a)) ActOpenFiles(new[] { a });
                }
            }
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }
    }
}
