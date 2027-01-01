using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.UI;

namespace Ultra.Controls
{
    internal sealed partial class MainForm
    {
        private TranscribeJob _transcribeJob;
        private TranscribeJob _lastTranscribeJob; // most recent finished job (error/cancel/result for MCP status)
        private TranscribeDialog _transcribeDialog;

        // Live subtitle preview while recognition is still running (partial SRT written into the cache
        // and selected in mpv, so the text appears in sync with playback as words are recognized).
        private string _liveSubPath, _liveSubSource;
        private int _liveSubWords = -1;
        private DateTime _liveSubWriteAt = DateTime.MinValue;
        private const int LiveSubIntervalMs = 450;

        /// <summary>Background transcription currently running (null when idle).</summary>
        public TranscribeJob RunningTranscribeJob => _transcribeJob;

        /// <summary>Can the current item be transcribed right now (local file, not online)?</summary>
        private bool CanTranscribeCurrent => _current != null && !_current.IsOnline && !string.IsNullOrEmpty(_current.Source);

        /// <summary>Label of the transcribe menu entry: shows background progress while a job is running.</summary>
        private string TranscribeMenuText
        {
            get
            {
                var j = _transcribeJob;
                if (j == null) return "Транскрибация…";
                return j.Percent >= 0 ? "Транскрибация: идёт " + j.Percent + "%…" : "Транскрибация: идёт…";
            }
        }

        private bool CanOpenTranscribeMenu => _transcribeJob != null || CanTranscribeCurrent;

        /// <summary>«Транскрибация…» entry point: opens (or reopens) the window for the running job or the active local media.</summary>
        public void ActTranscribeDialog()
        {
            if (_fatal) return;
            // Recognition continues in the background: bring its window back, even for another file.
            if (_transcribeJob != null)
            {
                ShowTranscribeDialog(_transcribeJob.SourcePath, _transcribeJob);
                return;
            }
            string source = null;
            if (_current != null && !_current.IsOnline) source = _current.Source;
            if (string.IsNullOrEmpty(source) || !TinyAsr.IsLocalSource(source))
            {
                if (_current != null && _current.IsOnline)
                {
                    Toast("Онлайн-видео нельзя распознать напрямую — сначала скачайте его или откройте локальный файл");
                    return;
                }
                using (var dlg = new OpenFileDialog
                {
                    Title = "Транскрибация — выберите видео или аудиофайл",
                    Filter = "Видео и аудио|*.mp4;*.mkv;*.webm;*.mov;*.avi;*.m4v;*.ts;*.mp3;*.wav;*.flac;*.ogg;*.opus;*.m4a;*.aac;*.wma|Все файлы|*.*",
                    CheckFileExists = true
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    source = dlg.FileName;
                }
            }
            ShowTranscribeDialog(source, null);
        }

        private void ShowTranscribeDialog(string source, TranscribeJob job)
        {
            if (_fatal) return;
            if (_transcribeDialog != null && !_transcribeDialog.IsDisposed)
            {
                try { if (!_transcribeDialog.Visible) _transcribeDialog.Show(); _transcribeDialog.Activate(); } catch { }
                return;
            }
            if (job == null)
            {
                if (string.IsNullOrEmpty(source) || !TinyAsr.IsLocalSource(source))
                {
                    Toast("Файл не найден");
                    return;
                }
                if (!TinyAsr.IsAvailable)
                {
                    Toast("Компонент распознавания речи (tinyasr.dll) не найден рядом с Ultra.exe");
                    return;
                }
            }
            var dlg = new TranscribeDialog(this, job != null ? job.SourcePath : source, job) { Owner = this };
            _transcribeDialog = dlg;
            dlg.FormClosed += (s, e) => { if (_transcribeDialog == dlg) _transcribeDialog = null; };
            // Modeless: the player stays fully usable while recognition runs in the background.
            dlg.Show(this);
        }

        /// <summary>Starts a background recognition job for a local file (one job at a time). Returns null when busy.</summary>
        public TranscribeJob StartTranscribeJob(string source, string lang, bool paragraphs)
        {
            if (_transcribeJob != null) return null;
            var job = new TranscribeJob(source, lang, paragraphs);
            _transcribeJob = job;
            _lastTranscribeJob = null;
            var ct = job.Cts.Token;
            Task.Run(() =>
            {
                try
                {
                    var res = TinyAsr.Transcribe(source, lang, paragraphs,
                        p =>
                        {
                            job.Stage = string.IsNullOrEmpty(p.Stage) ? job.Stage : p.Stage;
                            job.Detail = p.Detail ?? "";
                            job.Percent = p.Percent;
                            if (!string.IsNullOrEmpty(p.PreviewText)) job.PreviewText = p.PreviewText;
                            job.Words = p.Words;
                            if (p.WordList != null) job.WordList = p.WordList;
                            PostToUi(() =>
                            {
                                if (_transcribeJob != job) return;
                                if (_transcribeDialog != null && !_transcribeDialog.IsDisposed)
                                    _transcribeDialog.OnJobProgress(job);
                                UpdateLiveTranscribeSubs(job);
                            });
                        }, ct);
                    job.Result = res;
                    job.Running = false;
                    PostToUi(() => FinishTranscribeJob(job));
                }
                catch (OperationCanceledException)
                {
                    job.Cancelled = true;
                    job.Running = false;
                    PostToUi(() => FinishTranscribeJob(job));
                }
                catch (Exception ex)
                {
                    job.Error = (ex.Message ?? "Неизвестная ошибка").Trim();
                    job.Running = false;
                    PostToUi(() => FinishTranscribeJob(job));
                }
            });
            return job;
        }

        /// <summary>Requests cancellation of the running background job (if any).</summary>
        public void CancelTranscribeJob()
        {
            var job = _transcribeJob;
            if (job != null) job.Cancel();
        }

        private void FinishTranscribeJob(TranscribeJob job)
        {
            if (_transcribeJob == job) _transcribeJob = null;
            _lastTranscribeJob = job;
            bool dialogOpen = _transcribeDialog != null && !_transcribeDialog.IsDisposed && _transcribeDialog.BoundJob == job;
            if (dialogOpen) _transcribeDialog.OnJobFinished(job);
            if (job.Cancelled)
            {
                ClearLiveTranscribeSubs();
                if (!dialogOpen) Toast("Распознавание отменено", 2200, true);
                return;
            }
            if (!string.IsNullOrEmpty(job.Error))
            {
                ClearLiveTranscribeSubs();
                if (!dialogOpen) Toast("Не удалось распознать речь: " + Shorten(job.Error, 160), 3800, true);
                return;
            }
            // The window shows the result itself; only a background finish (window closed) needs a quiet toast.
            OnTranscribeCompleted(job.Result, !dialogOpen);
        }

        private static bool SameLocalFile(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            try { return string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        /// <summary>
        /// Publishes the words recognized so far as a partial SRT and keeps it loaded in mpv for the
        /// currently playing file. Throttled: rebuilds at most every LiveSubIntervalMs unless forced.
        /// </summary>
        private void UpdateLiveTranscribeSubs(TranscribeJob job, bool force = false)
        {
            if (job == null || !_ready || Player == null) return;
            bool same = _current != null && !_current.IsOnline && SameLocalFile(_current.Source, job.SourcePath);
            if (!same)
            {
                if (_liveSubSource != null) ClearLiveTranscribeSubs();
                return;
            }
            var words = job.WordList;
            if (words == null || words.Count == 0) return;
            if (!string.Equals(_liveSubSource, job.SourcePath, StringComparison.OrdinalIgnoreCase))
            {
                ClearLiveTranscribeSubs();
                _liveSubSource = job.SourcePath;
            }
            if (!force && words.Count == _liveSubWords) return;
            DateTime now = DateTime.UtcNow;
            if (!force && _liveSubPath != null && (now - _liveSubWriteAt).TotalMilliseconds < LiveSubIntervalMs) return;
            try
            {
                var segs = TinyAsr.BuildCues(words);
                if (segs.Count == 0) return;
                string srt = TinyAsr.BuildSrt(segs);
                Directory.CreateDirectory(TinyAsr.CacheDir);
                string path = Path.Combine(TinyAsr.CacheDir, TinyAsr.CacheKey(job.SourcePath) + ".live.srt");
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, srt, new UTF8Encoding(true));
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null, true); }
                    catch
                    {
                        try { File.Delete(path); } catch { }
                        File.Move(tmp, path);
                    }
                }
                else File.Move(tmp, path);
                bool first = !string.Equals(_liveSubPath, path, StringComparison.OrdinalIgnoreCase);
                _liveSubPath = path;
                _liveSubWriteAt = now;
                _liveSubWords = words.Count;
                if (first) Player.LoadSubtitle(path, true);
                else Player.ReloadSubtitles();
                _videoBar.RefreshButtons();
            }
            catch { }
        }

        /// <summary>Deletes the temporary partial SRT written for <paramref name="source"/> (never touches mpv).</summary>
        private static void DeleteLiveSubFile(string source)
        {
            try
            {
                if (string.IsNullOrEmpty(source)) return;
                string f = Path.Combine(TinyAsr.CacheDir, TinyAsr.CacheKey(source) + ".live.srt");
                if (File.Exists(f)) File.Delete(f);
            }
            catch { }
        }

        /// <summary>Removes the partial live subtitle from mpv (only when it is the track selected for the
        /// current file) and deletes its temporary SRT.</summary>
        private void ClearLiveTranscribeSubs()
        {
            try
            {
                if (_liveSubPath != null && _liveSubSource != null && _ready && Player != null &&
                    _current != null && !_current.IsOnline && SameLocalFile(_current.Source, _liveSubSource))
                {
                    // Only touch the selected track when it is our own partial file: the user may have
                    // switched to another subtitle track while recognition was running.
                    string sel = Player.SelectedSubtitleFile();
                    if (string.IsNullOrEmpty(sel) || SameLocalFile(sel, _liveSubPath)) Player.RemoveSubtitle();
                }
            }
            catch { }
            DeleteLiveSubFile(_liveSubSource);
            _liveSubPath = null;
            _liveSubSource = null;
            _liveSubWords = -1;
            _liveSubWriteAt = DateTime.MinValue;
        }

        private static string Shorten(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max) return s ?? "";
            return s.Substring(0, Math.Max(1, max - 1)).TrimEnd() + "…";
        }

        /// <summary>Called on the UI thread when a fresh transcript has been written to the cache.</summary>
        private void OnTranscribeCompleted(TranscribeResult res, bool notify = true)
        {
            ClearLiveTranscribeSubs();
            if (res == null) return;
            try
            {
                bool sameFile = _current != null && !_current.IsOnline && !string.IsNullOrEmpty(_current.Source) &&
                                !string.IsNullOrEmpty(res.SourcePath) &&
                                string.Equals(Path.GetFullPath(_current.Source), Path.GetFullPath(res.SourcePath), StringComparison.OrdinalIgnoreCase);
                if (sameFile && !string.IsNullOrEmpty(res.SrtPath) && File.Exists(res.SrtPath))
                {
                    Player.LoadSubtitle(res.SrtPath, true);
                    _videoBar.RefreshButtons();
                    if (notify) Toast("Расшифровка готова и загружена как субтитры", 3000, true);
                }
                else if (notify)
                {
                    string name = string.IsNullOrEmpty(res.SourceBase) ? "расшифровка" : Shorten(res.SourceBase, 40);
                    Toast("Расшифровка готова: " + name + " · сохранена в кеш Ultra", 3200, true);
                }
            }
            catch { }
        }
    }
}
