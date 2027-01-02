using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Screens;
using Ultra.UI;

namespace Ultra.Controls
{
    internal sealed partial class MainForm
    {
        // queue
        private readonly List<MediaItem> _queue = new List<MediaItem>();
        private List<MediaItem> _queueView = new List<MediaItem>();
        private int _queueIndex = -1;
        private MediaItem _current;
        private int _nextId = 1;
        private int _repeatMode;          // 0 off, 1 all, 2 one
        private bool _shuffle;
        private Random _rng = new Random();
        private bool _pendingAudioHint;
        private int _loadSeq;
        private DateTime _shownAt;

        // audio metadata
        private MediaMeta _audioMeta;
        private Bitmap _audioCover;
        private string _audioTitle = "", _audioArtist = "", _coverKey;
        private readonly Dictionary<string, Bitmap> _coverCache = new Dictionary<string, Bitmap>();
        private string _compactTitle = "", _compactArtist = "";
        private readonly object _metaLock = new object();
        private DateTime _lastPosSave = DateTime.MinValue;
        private bool _pendingStartToast;
        private double _pendingStartSec;

        public List<MediaItem> Queue => _queueView;
        public int QueueIndex => _queueIndex;
        public MediaItem CurrentItem => _current;

        // ================= Player init =================
        private void InitPlayer()
        {
            if (_ready || _fatal) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var hwnd = _video.Handle;
            Player = new Player();
            if (!Player.Start(hwnd))
            {
                _fatal = true;
                ShowErrorInternal("Не удалось запустить движок воспроизведения", Player.InitError ?? "Ядро libmpv не загрузилось.", "Проверьте, что файл libmpv-2.dll находится рядом с Ultra.exe, и перезапустите приложение.", false, false, true);
                return;
            }
            _ready = true;
            Player.SetVolume(S.Volume);
            Player.SetMute(S.Muted);
            Player.SetSpeed(S.Speed);
            Player.FileLoaded += () => PostToUi(OnFileLoaded);
            Player.VideoChanged += hasVideo => PostToUi(() => { _videoBar.RefreshButtons(); _audioBar.RefreshButtons(); if (S.AspectLock) ApplyAspectLockToWindow(); UpdateVideoAlign(); });
            Player.EndFile += (reason, err) => PostToUi(() => OnEndFile(reason, err));
            Player.EofReached += () => PostToUi(OnEof);
            Player.TracksChanged += () => PostToUi(OnTracksChanged);
            Player.SubsChanged += () => PostToUi(() => _videoBar.RefreshButtons());
            Player.ErrorOccurred += msg => PostToUi(() => ShowErrorInternal("Ошибка воспроизведения", msg, "", CurrentIsOnline, true, true));
            double sinceShown = _shownAt == default(DateTime) ? 0 : (DateTime.Now - _shownAt).TotalMilliseconds;
            Perf.Mark($"mpv ready in {sw.ElapsedMilliseconds} ms after window shown (+{sinceShown:0} ms after OnShown)");
            Perf.Mem("mpv ready");
        }

        private void ProcessStartupTarget()
        {
            if (_startupTarget == null) return;
            string t = _startupTarget;
            _startupTarget = null;
            if (IsUrl(t))
            {
                OpenUrl(t, null);
                return;
            }
            if (Directory.Exists(t)) { OpenFolder(t); return; }
            if (File.Exists(t))
            {
                if (_startupCompact) EnterCompactForAudioFile(t);
                ActOpenFiles(new[] { t });
                return;
            }
            Toast("Файл не найден: " + t);
        }

        public void PostToUi(Action a)
        {
            if (a == null || _exiting || IsDisposed) return;
            try
            {
                if (IsHandleCreated && !IsDisposed) { BeginInvoke(a); return; }
            }
            catch { return; }
            // No window handle yet (early startup) and already on the UI thread: run inline.
            if (!InvokeRequired && !IsDisposed) { try { a(); } catch { } }
        }

        // ================= Opening local files =================
        public void ActOpenFiles(string[] files = null)
        {
            if (files == null)
            {
                using (var dlg = new OpenFileDialog
                {
                    Title = "Открыть файл",
                    RestoreDirectory = true,
                    Multiselect = true,
                    Filter = "Видео и аудио|*.mp4;*.mkv;*.webm;*.avi;*.mov;*.wmv;*.flv;*.ts;*.m2ts;*.mpg;*.mpeg;*.m4v;*.mp3;*.flac;*.wav;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.mka;*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp|Плейлисты|*.m3u;*.m3u8;*.pls;*.xspf|Все файлы|*.*",
                    InitialDirectory = !string.IsNullOrEmpty(S.LastFile) && File.Exists(S.LastFile) ? Path.GetDirectoryName(S.LastFile) : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)
                })
                {
                    if (dlg.ShowDialog(this) != DialogResult.OK) return;
                    files = dlg.FileNames;
                }
            }
            if (files == null || files.Length == 0) return;
            if (_startupCompact && files.Length == 1 && !_compactMode && Metadata.KindOf(files[0]) == MediaKind.Audio)
                EnterCompactForAudioFile(files[0]);
            var items = ExpandSources(files);
            if (items.Count == 0) { Toast("Подходящие файлы не найдены"); return; }
            OpenItems(items, 0);
        }

        public void ActOpenFolder()
        {
            using (var dlg = new FolderBrowserDialog { Description = "Открыть папку в очередь", ShowNewFolderButton = false })
            {
                if (dlg.ShowDialog(this) == DialogResult.OK) OpenFolder(dlg.SelectedPath);
            }
        }

        public void OpenFolder(string dir)
        {
            var files = ListMediaInFolder(dir);
            // In a mixed folder images are usually cover art, not part of the playback queue.
            if (files.Any(f => !Metadata.IsImageExtension(Path.GetExtension(f))))
                files = files.Where(f => !Metadata.IsImageExtension(Path.GetExtension(f))).ToList();
            if (files.Count == 0) { Toast("В папке нет медиафайлов"); return; }
            OpenItems(ExpandSources(files.ToArray()), 0);
        }

        public void ActOpenRecent(RecentEntry e)
        {
            if (e == null) return;
            if (e.IsOnline) { OpenUrl(e.Source, e.Title); return; }
            if (!File.Exists(e.Source)) { Toast("Файл не найден"); Store.RemoveRecent(e); RefreshRecents(); return; }
            ActOpenFiles(new[] { e.Source });
        }

        public void ActRemoveRecent(RecentEntry e)
        {
            Store.RemoveRecent(e);
            RefreshRecents();
        }

        public void ActClearRecent()
        {
            Store.ClearRecent();
            RefreshRecents();
            Toast("Недавнее очищено");
        }

        // ================= Recents =================
        private RecentEntry[] _recentCache = new RecentEntry[0];

        private void RefreshRecents()
        {
            var list = Store.Recent.Take(6).ToArray();
            _recentCache = list;
            _home.SetRecents(list);
            if (_home.Visible) _home.UpdateLayout();
        }

        // ================= Source expansion =================
        private static readonly HashSet<string> MediaExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".m4v", ".3gp", ".ogv", ".vob", ".rm", ".rmvb", ".divx", ".asf",
            ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wma", ".mka", ".ape", ".aiff", ".aif", ".alac", ".dsf", ".mid", ".midi",
            ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"
        };
        private static readonly HashSet<string> PlaylistExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".m3u", ".m3u8", ".pls", ".xspf", ".lsn" };

        private static bool IsPlaylistFile(string path)
        {
            string ext = Path.GetExtension(path);
            if (!PlaylistExts.Contains(ext)) return false;
            if (ext == ".m3u8")
            {
                // HLS manifests vs M3U8 playlist: read the head
                try
                {
                    // Read only the beginning: a playlist/manifest can be large and reading it whole
                    // just to look for two markers wastes memory and time.
                    using (var sr = new StreamReader(path))
                    {
                        var buf = new char[64 * 1024];
                        int n = sr.Read(buf, 0, buf.Length);
                        string head = n > 0 ? new string(buf, 0, n) : "";
                        return !head.Contains("#EXT-X-TARGETDURATION") && !head.Contains("#EXTINF:");
                    }
                }
                catch { return true; }
            }
            return true;
        }

        private static List<string> ListMediaInFolder(string dir)
        {
            try
            {
                return Directory.GetFiles(dir)
                    .Where(f => MediaExts.Contains(Path.GetExtension(f)))
                    .OrderBy(f => NaturalKey(Path.GetFileName(f)), StringComparer.OrdinalIgnoreCase).ThenBy(f => f, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            }
            catch { return new List<string>(); }
        }

        /// <summary>Natural sort key so "2.mp4" comes before "10.mp4".</summary>
        private static string NaturalKey(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new System.Text.StringBuilder(s.Length + 8);
            int i = 0;
            while (i < s.Length)
            {
                if (char.IsDigit(s[i]))
                {
                    int j = i; while (j < s.Length && char.IsDigit(s[j])) j++;
                    sb.Append(s.Substring(i, j - i).PadLeft(10, '0'));
                    i = j;
                }
                else { sb.Append(char.ToLowerInvariant(s[i])); i++; }
            }
            return sb.ToString();
        }

        private MediaItem MakeLocalItem(string path)
        {
            return new MediaItem
            {
                Id = _nextId++,
                Source = path,
                LoadTarget = path,
                Title = Path.GetFileName(path),
                Kind = Metadata.KindOf(path)
            };
        }

        public List<MediaItem> ExpandSources(string[] files)
        {
            var result = new List<MediaItem>();
            foreach (var f in files)
            {
                if (string.IsNullOrWhiteSpace(f)) continue;
                string s = f.Trim().Trim('"');
                if (IsUrl(s))
                {
                    result.Add(new MediaItem { Id = _nextId++, Source = s, Url = s, Title = s, IsOnline = true, NeedsResolve = true, Kind = MediaKind.Video });
                    continue;
                }
                if (Directory.Exists(s))
                {
                    foreach (var sub in ListMediaInFolder(s))
                        if (!IsPlaylistFile(sub)) result.Add(MakeLocalItem(sub));
                    continue;
                }
                if (!File.Exists(s)) continue;
                if (IsPlaylistFile(s)) { result.AddRange(ReadPlaylist(s)); continue; }
                result.Add(MakeLocalItem(s));
            }
            return result;
        }

        private List<MediaItem> ReadPlaylist(string path)
        {
            var res = new List<MediaItem>();
            try
            {
                string dir = Path.GetDirectoryName(path) ?? "";
                string ext = Path.GetExtension(path).ToLowerInvariant();
                string text = File.ReadAllText(path);
                if (ext == ".xspf")
                {
                    foreach (System.Text.RegularExpressions.Match mm in System.Text.RegularExpressions.Regex.Matches(text, @"<location>\s*([^<]+?)\s*</location>"))
                    {
                        string loc = mm.Groups[1].Value;
                        bool added = AddPlaylistEntry(res, dir, loc);
                        if (!added) { }
                    }
                    return res;
                }
                if (ext == ".pls")
                {
                    foreach (System.Text.RegularExpressions.Match mm in System.Text.RegularExpressions.Regex.Matches(text, @"^\s*File\d+=(.+)$", System.Text.RegularExpressions.RegexOptions.Multiline))
                        AddPlaylistEntry(res, dir, mm.Groups[1].Value.Trim());
                    return res;
                }
                foreach (var raw in text.Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    AddPlaylistEntry(res, dir, line);
                }
            }
            catch { }
            return res;
        }

        private bool AddPlaylistEntry(List<MediaItem> res, string dir, string entry)
        {
            if (string.IsNullOrWhiteSpace(entry)) return false;
            if (entry.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
            {
                try { entry = new Uri(entry).LocalPath; } catch { }
            }
            if (IsUrl(entry))
            {
                res.Add(new MediaItem { Id = _nextId++, Source = entry, Url = entry, Title = entry, IsOnline = true, NeedsResolve = true, Kind = MediaKind.Video });
                return true;
            }
            string full = Path.IsPathRooted(entry) ? entry : Path.GetFullPath(Path.Combine(dir, entry.Replace('/', Path.DirectorySeparatorChar)));
            if (File.Exists(full)) { res.Add(MakeLocalItem(full)); return true; }
            return false;
        }

        public void ActDropFiles(string[] files, int insertAt, bool intoQueue)
        {
            SetDragOverlay(false);
            if (files == null || files.Length == 0) return;
            var items = ExpandSources(files);
            if (items.Count == 0) { Toast("Подходящие файлы не найдены"); return; }
            if (intoQueue && _queue.Count > 0)
            {
                insertAt = Math.Max(0, Math.Min(_queueView.Count, insertAt));
                // map position from displayed queue back to internal queue
                if (_queueView.Count > 0)
                {
                    int internalAt = insertAt >= _queueView.Count ? _queue.Count : _queue.IndexOf(_queueView[insertAt]);
                    if (internalAt < 0) internalAt = _queue.Count;
                    _queue.InsertRange(internalAt, items);
                    if (internalAt <= _queueIndex) _queueIndex += items.Count;
                }
                else
                {
                    _queue.InsertRange(0, items);
                    _queueIndex += _queue.Count > 0 ? 0 : 0;
                }
                RebuildQueueView();
                RefreshQueueUi();
                SaveQueue();
                Toast(items.Count == 1 ? "Добавлено в очередь" : $"Добавлено в очередь: {items.Count}");
                return;
            }
            OpenItems(items, 0, insertAt > 0 ? insertAt : 0);
        }

        private void OpenItems(List<MediaItem> items, int startIndex, int insertAt = 0)
        {
            if (items == null || items.Count == 0) return;
            if (items.Count == 1 && !items[0].IsOnline && S.AutoQueueFolder && insertAt == 0)
            {
                var withSiblings = TryExpandFolderSiblings(items[0], out int sibIndex);
                if (withSiblings != null) { items = withSiblings; startIndex = sibIndex; }
            }
            _queue.Clear();
            _queue.AddRange(items);
            RebuildQueueView();
            _queueIndex = Math.Max(0, Math.Min(items.Count - 1, startIndex));
            _pendingStartToast = false;
            PlayQueueIndex(_queueIndex, true);
        }

        private List<MediaItem> TryExpandFolderSiblings(MediaItem item, out int index)
        {
            index = 0;
            try
            {
                string dir = Path.GetDirectoryName(item.Source);
                if (string.IsNullOrEmpty(dir)) return null;
                // Opening an audio/video picks up only audio/video siblings (skip cover.png etc.);
                // opening an image picks up only images.
                bool selfIsImage = Metadata.IsImageExtension(Path.GetExtension(item.Source));
                var sibs = ListMediaInFolder(dir)
                    .Where(f => !IsPlaylistFile(f) && Metadata.IsImageExtension(Path.GetExtension(f)) == selfIsImage)
                    .ToList();
                if (sibs.Count <= 1) return null;
                int idx = sibs.FindIndex(f => string.Equals(f, item.Source, StringComparison.OrdinalIgnoreCase));
                if (idx < 0) return null;
                index = idx;
                return sibs.Select(MakeLocalItem).ToList();
            }
            catch { return null; }
        }

        public void ActPlayQueueIndex(int displayIndex)
        {
            if (displayIndex < 0 || displayIndex >= _queueView.Count) return;
            var item = _queueView[displayIndex];
            int internalIdx = _queue.IndexOf(item);
            if (internalIdx < 0) return;
            _queueIndex = internalIdx;
            PlayQueueIndex(internalIdx, true);
        }

        public void ActRemoveFromQueue(int displayIndex)
        {
            if (displayIndex < 0 || displayIndex >= _queueView.Count) return;
            var item = _queueView[displayIndex];
            int internalIdx = _queue.IndexOf(item);
            if (internalIdx < 0) return;
            bool wasCurrent = internalIdx == _queueIndex;
            _queue.RemoveAt(internalIdx);
            if (internalIdx < _queueIndex) _queueIndex--;
            else if (wasCurrent)
            {
                _queueIndex = Math.Min(_queueIndex, _queue.Count - 1);
                if (_queue.Count > 0 && !Player.Idle) { PlayQueueIndex(Math.Max(0, _queueIndex), true); }
                else if (_queue.Count == 0) { StopAndShowHome(); }
            }
            RebuildQueueView();
            RefreshQueueUi();
            SaveQueue();
        }

        public void ActMoveQueueItem(int fromDisplay, int toDisplay)
        {
            if (fromDisplay < 0 || fromDisplay >= _queueView.Count) return;
            var item = _queueView[fromDisplay];
            int from = _queue.IndexOf(item);
            if (from < 0) return;
            var current = _queueIndex >= 0 && _queueIndex < _queue.Count ? _queue[_queueIndex] : null;
            // toDisplay is an insertion slot in the pre-move list (0..Count)
            toDisplay = Math.Max(0, Math.Min(_queueView.Count, toDisplay));
            int to = toDisplay > fromDisplay ? toDisplay - 1 : toDisplay;
            to = Math.Max(0, Math.Min(_queue.Count - 1, to));
            if (to == from) return;
            _queue.RemoveAt(from);
            _queue.Insert(to, item);
            if (current != null) _queueIndex = _queue.IndexOf(current);
            RebuildQueueView();
            RefreshQueueUi();
            SaveQueue();
        }

        public void ActClearQueue()
        {
            if (_queue.Count == 0) return;
            _queue.Clear();
            _queueIndex = -1;
            RebuildQueueView();
            RefreshQueueUi();
            SaveQueue();
            StopAndShowHome();
            Toast("Очередь очищена");
        }

        public void ShowQueueItemMenu(int displayIndex, Point screenPt)
        {
            if (displayIndex < 0 || displayIndex >= _queueView.Count) return;
            var item = _queueView[displayIndex];
            var entries = new List<MenuEntry>
            {
                new MenuEntry { Text = "Воспроизвести", Glyph = Ico.Play, Click = () => ActPlayQueueIndex(displayIndex) },
                new MenuEntry { Text = "Убрать из очереди", Glyph = Ico.Close, Click = () => ActRemoveFromQueue(displayIndex) },
            };
            if (!item.IsOnline && item.Source != null && File.Exists(item.Source))
            {
                entries.Add(new MenuEntry { Separator = true });
                entries.Add(new MenuEntry { Text = "Показать в проводнике", Glyph = Ico.FolderOpen, Click = () => RevealInExplorer(item.Source) });
            }
            MenuPopup.Show(this, entries, screenPt);
        }

        private static void RevealInExplorer(string path)
        {
            try { System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { }
        }

        private void RebuildQueueView()
        {
            _queueView = _queue.ToList();
        }

        private void RefreshQueueUi()
        {
            _queuePanel.Invalidate();
            _videoBar.RefreshButtons();
            _audioBar.RefreshButtons();
        }

        private void SaveQueue()
        {
            try
            {
                if (_queue.Count > 0 && _current != null)
                {
                    // remember queue for next launch (local files only)
                    var lines = _queue.Where(q => !q.IsOnline).Select(q => q.Source).ToArray();
                    string path = Path.Combine(S.DataDir, "queue.txt");
                    if (lines.Length > 0) File.WriteAllLines(path, lines);
                }
            }
            catch { }
        }

        // ================= Playback control =================
        private void PlayQueueIndex(int index, bool userInitiated)
        {
            if (index < 0 || index >= _queue.Count) return;
            if (!_ready) { InitPlayer(); if (!_ready) return; }
            SaveCurrentPosition(true);
            CancelResolveInternal();
            _loadSeq++;
            var item = _queue[index];
            _queueIndex = index;
            _current = item;
            _showHome = false;
            _lastError = null;
            _lastErrorLog = "";
            HideStatus();

            if (item.IsOnline)
            {
                if (!item.NeedsResolve && !string.IsNullOrEmpty(item.LoadTarget))
                {
                    PlayResolved(item, !string.IsNullOrEmpty(item.AudioUrl) || item.HttpHeaders != null);
                    return;
                }
                ResolveAndPlay(item, null);
                return;
            }
            // local
            if (!File.Exists(item.Source))
            {
                ShowErrorInternal("Файл не найден", item.Source, "Возможно, файл перемещён или удалён. Уберите его из очереди.", false, false, true);
                return;
            }
            _audioMeta = null;
            _pendingStartToast = false; _pendingStartSec = 0;
            double resumeAt = 0;
            if (S.RememberPosition)
            {
                double saved = Store.GetPosition(item.Source);
                double dur = Store.GetDuration(item.Source);
                // A completed file (position kept at the duration for the history bar) opens from the start.
                bool completed = dur > 0 && saved >= dur - 3;
                if (saved > 3 && !completed) { resumeAt = saved; _pendingStartToast = true; _pendingStartSec = saved; }
            }
            _pendingAudioHint = item.Kind == MediaKind.Audio;
            _pendingIsStream = false;
            _pendingVideoHint = item.Kind != MediaKind.Audio;
            _videoBar.ShowDownload = false; _videoBar.ShowShot = true;
            Settings.AtomicWrite(Path.Combine(S.DataDir, "last.txt"), item.Source);
            item.AddedTicks = DateTime.Now.Ticks;
            Perf.Mark("load local: " + item.Source);
            _loadStartedAt = DateTime.Now;
            Player.Load(item.LoadTarget ?? item.Source, resumeAt);
            Store.AddRecent(item);
            RefreshRecents();
            _lastPosSave = DateTime.Now;
            RefreshQueueUi();
        }

        private DateTime _loadStartedAt;
        private bool _pendingIsStream;
        private bool _pendingVideoHint;

        private void StopAndShowHome()
        {
            if (_ready) Player.Stop();
            _current = null;
            _showHome = true;
            _settingsVisible = false;
            _playlistVisible = false;
            _audioMode = false;
            _audioMeta = null;
            _audioTitle = ""; _audioArtist = "";
            SetCover(null);
            HideStatus();
            HideOverlay();
            LayoutChildren();
            RefreshRecents();
        }

        public void GoHome()
        {
            SaveCurrentPosition(true);
            StopAndShowHome();
        }

        public void TogglePlayPause()
        {
            if (!_ready || _current == null || _statusVisible && _status.Current == StatusScreen.Kind.Loading) return;
            if (_showHome) return;
            // mpv may go idle at EOF (e.g. streams without keep-open) — reload the current item to replay it
            if (Player.Ended && Player.Idle && _queueIndex >= 0 && _queueIndex < _queue.Count)
            {
                PlayQueueIndex(_queueIndex, true);
                ShowOverlay();
                return;
            }
            Player.TogglePause();
            ShowOverlay();
        }

        public void ActPrev()
        {
            if (_queue.Count == 0) return;
            if (Player != null && Player.Time > 3 && !S.LiteMode && _queueIndex <= 0)
            {
                // standard: restart current
                Player.Seek(0);
                return;
            }
            var next = PrevIndex();
            if (next >= 0) PlayQueueIndex(next, true);
            else if (_ready && !Player.Idle) Player.Seek(0);
        }

        public void ActNext()
        {
            if (_queue.Count == 0) return;
            var next = NextIndex();
            if (next >= 0) PlayQueueIndex(next, true);
        }

        private int NextIndex()
        {
            if (_queue.Count == 0) return -1;
            if (_shuffle && _queue.Count > 1)
            {
                int n; do { n = _rng.Next(_queue.Count); } while (n == _queueIndex);
                return n;
            }
            if (_queueIndex < _queue.Count - 1) return _queueIndex + 1;
            if (_repeatMode == 1 && _queue.Count > 0) return 0;
            return -1;
        }

        private int PrevIndex()
        {
            if (_queue.Count == 0) return -1;
            if (_queueIndex > 0) return _queueIndex - 1;
            if (_repeatMode == 1) return _queue.Count - 1;
            return -1;
        }

        public void ActSeekDrag(double percent)
        {
            if (!_ready || Player.Duration <= 0) return;
            double t = Player.Duration * percent / 100.0;
            var bar = _audioMode ? _audioBar : _videoBar;
            bar.LblCur.Text = Fmt.Time(t);
            bar.LblDur.Text = Fmt.Time(Player.Duration);
        }

        public void ActSeekCommit(double percent)
        {
            if (!_ready || Player.Idle) return;
            if (Player.Duration <= 0) return;
            double t = Player.Duration * percent / 100.0;
            Player.Seek(t);
            ShowOverlay();
        }

        public void ActSeekRel(double delta)
        {
            if (!_ready || Player.Idle) return;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Player.SeekRelative(delta);
            long seekMs = sw.ElapsedMilliseconds;
            Toast((delta > 0 ? "+" : "") + (int)delta + " с");
            Perf.Mark($"seekRel {delta} seek={seekMs} ms total={sw.ElapsedMilliseconds} ms");
            ShowOverlay();
        }

        public void ActSetVolume(double v, bool commit = true)
        {
            if (!_ready) return;
            v = Math.Max(0, Math.Min(130, v));
            if (v > 0.5 && Player.Muted) Player.SetMute(false);
            Player.SetVolume(v);
            if (commit)
            {
                S.Volume = v;
                S.Muted = Player.Muted;
                _saveTimer.Stop(); _saveTimer.Start();
                Toast("Громкость " + (int)Math.Round(v) + "%", 1200, true);
            }
            ShowOverlay();
        }

        public void ActVolumeStep(double delta, bool showToast)
        {
            if (!_ready) return;
            if (S.LogVolume)
            {
                // delta is a ±5 percent-of-range step: in logarithmic mode it moves the track
                // position by delta/130, so the perceived change is even across the range.
                ActSetVolume(VolumeCurve.Step(Player.Volume, delta / VolumeCurve.Max), true);
            }
            else ActSetVolume(Player.Volume + delta, true);
        }

        public void ActToggleMute()
        {
            if (!_ready) return;
            Player.ToggleMute();
            S.Muted = Player.Muted;
            _saveTimer.Stop(); _saveTimer.Start();
            ShowOverlay();
            _lastMuted = !Player.Muted; // force refresh tick
        }

        public void ActCycleRepeat()
        {
            _repeatMode = (_repeatMode + 1) % 3;
            Toast(_repeatMode == 0 ? "Повтор выключен" : _repeatMode == 1 ? "Повтор очереди" : "Повтор одного файла");
            RefreshQueueUi();
        }

        public void ActToggleShuffle()
        {
            _shuffle = !_shuffle;
            Toast(_shuffle ? "Перемешивание включено" : "Перемешивание выключено");
            RefreshQueueUi();
        }

        public void ActScreenshot()
        {
            if (!_ready || Player.Idle) { Toast("Нет активного видео"); return; }
            string err;
            if (Player.Screenshot(out err))
            {
                string dir = string.IsNullOrEmpty(S.SaveDir) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Ultra") : S.SaveDir;
                Toast("Снимок сохранён: " + dir);
            }
            else Toast("Не удалось сохранить снимок");
        }

        // ================= Player events =================
        private void OnFileLoaded()
        {
            var p = Player;
            if (_current == null) return;
            // The stream is running: a pending "connecting" timer must not bring the loading screen back.
            StopConnectTimer();
            // Hide a "connecting" overlay BEFORE laying out: the overlay pass hides the video surface
            // (videoStage=false) and a layout done while it is still visible leaves the picture hidden.
            HideStatusIfNotError();
            double firstFrameMs = (DateTime.Now - _loadStartedAt).TotalMilliseconds;
            Perf.Mark($"file-loaded in {firstFrameMs:0} ms ({Path.GetFileName(_current.Source ?? _current.Title)})");
            if (_pendingStartToast && _pendingStartSec > 0)
            {
                _pendingStartToast = false;
                Toast("Продолжено с " + Fmt.Time(_pendingStartSec));
            }
            bool audioOnly = p.VideoTrackCount == 0 && p.AudioTrackCount > 0;
            bool isImage = Metadata.IsImageExtension(Path.GetExtension(_current.Source ?? ""));
            bool audio = _current.IsOnline ? (_current.Kind == MediaKind.Audio || audioOnly) : (_pendingAudioHint && (audioOnly || isImage || p.VideoTrackCount == 0));
            if (!_current.IsOnline && !audioOnly && p.VideoTrackCount > 0 && !isImage && Metadata.KindOf(_current.Source) == MediaKind.Audio)
            {
                // audio file that carries embedded cover art → mpv may expose video track; check albumart handled in Player (skipped), so treat as audio
                audio = true;
            }
            _current.Kind = audio ? MediaKind.Audio : (isImage ? MediaKind.Image : MediaKind.Video);
            _audioMode = audio;
            if (audio)
            {
                _audioMeta = null;
                if (_current.IsOnline)
                {
                    _audioTitle = _current.Title; _audioArtist = _current.Uploader ?? "";
                    _audio.SetInfo(_audioTitle, _audioArtist, "", "Онлайн-поток", null);
                    _compactTitle = _audioTitle; _compactArtist = _audioArtist; SetCover(null);
                }
                else
                {
                    ApplyAudioInfo(_current);
                    if (!S.LiteMode) StartMetadataLoad(_current);
                }
            }
            else
            {
                _audioMode = false;
                _overlayVisible = true;
                _overlayDeadline = DateTime.Now.AddSeconds(2.6);
                _cursorDeadline = DateTime.Now.AddSeconds(3.0);
            }
            LayoutChildren();
            _videoBar.RefreshButtons(); _audioBar.RefreshButtons();
            var bar = _audioMode ? _audioBar : _videoBar;
            bar.SetTime(p.Time, p.Duration);
            if (!_audioMode && _overlayVisible) { _videoBar.Visible = true; _videoBar.BringToFront(); BringCaptureShieldToFront(); }
            if (_isCompactPending)
            {
                _isCompactPending = false;
                if (_audioMode) EnterCompact();
            }
            if (S.AspectLock) ApplyAspectLockToWindow();
            UpdateVideoAlign();
            // A freshly loaded file has no external subtitle tracks: drop the stale partial SRT of a
            // previous file (without touching mpv) and re-attach the live preview if the job matches.
            if (_liveSubSource != null && (_current == null || _current.IsOnline || !SameLocalFile(_current.Source, _liveSubSource)))
            {
                DeleteLiveSubFile(_liveSubSource);
                _liveSubSource = null;
            }
            _liveSubPath = null; _liveSubSrt = null; _liveSubId = -1; _liveSubWords = -1; _liveSubWriteAt = DateTime.MinValue;
            // Re-attach the saved Ultra transcript for this file right away (it used to vanish after
            // an app restart because the cache was only consulted when the Transcribe window opened).
            if (_current != null && !_current.IsOnline && !string.IsNullOrEmpty(_current.Source))
            {
                try
                {
                    var cached = TinyAsr.FindCached(_current.Source);
                    if (cached != null && !string.IsNullOrEmpty(cached.SrtPath) && File.Exists(cached.SrtPath))
                    {
                        int id = Player.LoadSubtitleSelect(cached.SrtPath);
                        if (id >= 0) _videoBar.RefreshButtons();
                    }
                }
                catch { }
            }
            if (_transcribeJob != null) UpdateLiveTranscribeSubs(_transcribeJob, true);
        }
        private bool _isCompactPending;

        private void OnEndFile(int reason, int error)
        {
            // reason: 0 EOF, 2 STOP, 3 QUIT, 4 ERROR, 5 REDIRECT
            if (reason == 4)
            {
                HandleLoadError(error);
            }
        }

        private void OnEof()
        {
            if (_current != null)
            {
                double d = Player != null ? Player.Duration : 0;
                if (d > 10) Store.MarkCompleted(_current.Source, d);
                else Store.RemovePosition(_current.Source);
                try { Store.SavePositions(); } catch { }
            }
            if (_repeatMode == 2) { PlayQueueIndex(_queueIndex, false); return; }
            if (S.AutoPlayNext)
            {
                var next = NextIndex();
                if (_queue.Count > 1 && next >= 0 && next != _queueIndex) { PlayQueueIndex(next, false); return; }
            }
            // keep last frame (keep-open) — show controls
            _overlayVisible = true; _overlayDeadline = DateTime.Now.AddSeconds(3.5);
            LayoutChildren();
        }

        private void OnTracksChanged()
        {
            var p = Player;
            if (_current != null && _audioMode)
            {
                if (_current.IsOnline)
                {
                    string fmt = "";
                    if (!string.IsNullOrEmpty(p.AudioCodec)) fmt += p.AudioCodec.Split(' ')[0].ToUpperInvariant();
                    if (!string.IsNullOrEmpty(p.AudioChannelsName)) fmt += (fmt.Length > 0 ? " · " : "") + p.AudioChannelsName;
                    if (p.AudioRate > 0) fmt += " · " + (p.AudioRate / 1000.0).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + " кГц";
                    if (string.IsNullOrEmpty(fmt)) fmt = "Онлайн-поток";
                    _audio.SetInfo(_audioTitle, _audioArtist, "", fmt, null);
                }
                else if (_audioMeta != null) ApplyAudioInfoText(_current, _audioMeta);
            }
            _videoBar.RefreshButtons(); _audioBar.RefreshButtons();
        }

        private void HandleLoadError(int mpvErr)
        {
            // A resolved online stream may have an expired URL → resolve again once
            if (_current != null && _current.IsOnline && _audioRetryResolve < 1 && !_current.NeedsResolve)
            {
                _audioRetryResolve++;
                _current.NeedsResolve = true;
                _current.LoadTarget = null;
                ResolveAndPlay(_current, null);
                return;
            }
            _audioRetryResolve = 0;
            string title, msg, hint;
            if (_current != null && _current.IsOnline)
            {
                title = "Не удалось воспроизвести поток";
                msg = "Ссылка могла устареть или сервис отклонил подключение.";
                hint = "Нажмите «Повторить», чтобы получить новую ссылку на поток.";
                ShowErrorInternal(title, msg, hint, true, true, true);
            }
            else
            {
                title = "Не удалось открыть файл";
                if (mpvErr == -16 || mpvErr == -13 || mpvErr == -17)
                    msg = "Формат файла не поддерживается или файл повреждён.";
                else if (mpvErr == -14) msg = "Не удалось воспроизвести звук. Проверьте, что аудиоустройство подключено.";
                else msg = "Файл не удалось открыть. Возможно, он повреждён или недоступен.";
                hint = "Проверьте файл или попробуйте открыть другой.";
                ShowErrorInternal(title, msg, hint, true, true, true);
            }
        }
        private int _audioRetryResolve;

        private void HideStatusIfNotError()
        {
            if (_statusVisible && _status.Current == StatusScreen.Kind.Loading) HideStatus();
        }

        private void HideStatus()
        {
            if (_statusVisible) { _status.Visible = false; _status.Clear(); _statusVisible = false; }
        }

        // ================= Position memory =================
        private void SaveCurrentPosition(bool force)
        {
            try
            {
                if (!S.RememberPosition || _current == null || Player == null || Player.Idle) return;
                double t = Player.Time, d = Player.Duration;
                if (d <= 10) return;
                if (t > 3 && t < d - 3)
                {
                    Store.SetDuration(_current.Source, d);
                    Store.SetPosition(_current.Source, t);
                }
                else if (t >= d - 3) Store.MarkCompleted(_current.Source, d);
                Store.SavePositions();
            }
            catch { }
        }

        private void PositionTick()
        {
            if (S.RememberPosition && (DateTime.Now - _lastPosSave).TotalSeconds > 8 && _current != null && Player != null && !Player.Paused && !Player.Idle)
            {
                _lastPosSave = DateTime.Now;
                SaveCurrentPosition(false);
            }
        }

        // ================= Audio metadata =================
        private void StartMetadataLoad(MediaItem item)
        {
            string path = item.Source;
            _audioMeta = null;
            Task.Run(() =>
            {
                MediaMeta meta;
                try { meta = Metadata.Read(path); } catch { meta = new MediaMeta(); }
                PostToUi(() =>
                {
                    if (_current != item || _current == null || !_audioMode) return;
                    ApplyAudioInfoText(item, meta);
                    _audioMeta = meta;
                    int maxSize = S.LiteMode ? Ui.P(260) : Ui.P(440);
                    Bitmap bmp = null;
                    if (meta.Cover != null)
                    {
                        string key = path + "|" + meta.Cover.Length;
                        lock (_metaLock)
                        {
                            if (!_coverCache.TryGetValue(key, out bmp))
                            {
                                bmp = Metadata.DecodeCover(meta.Cover, Math.Max(maxSize * 2, 880));
                                _coverCache[key] = bmp;
                                if (_coverCache.Count > 16) { var k = _coverCache.Keys.First(); try { _coverCache[k]?.Dispose(); } catch { } _coverCache.Remove(k); }
                            }
                        }
                    }
                    SetCover(bmp, path + "|" + (meta.Cover != null ? meta.Cover.Length.ToString() : "none"));
                    _audio.SetInfo(_audioTitle, _audioArtist, _audioAlbumLine, _audioFormatLine, _audioCover);
                });
            });
        }

        private string _audioAlbumLine = "", _audioFormatLine = "";

        private void SetCover(Bitmap bmp, string key = null)
        {
            _audioCover = bmp;
            _coverKey = key;
        }

        private void ApplyAudioInfo(MediaItem item)
        {
            string fileName = Path.GetFileNameWithoutExtension(item.Source);
            string ext = Path.GetExtension(item.Source).TrimStart('.').ToUpperInvariant();
            var p = Player;
            string fmt = ext;
            if (p != null && !string.IsNullOrEmpty(p.AudioCodec))
            {
                string codec = p.AudioCodec.Split(' ')[0].ToUpperInvariant();
                if (!string.Equals(codec, ext, StringComparison.OrdinalIgnoreCase) && !(ext == "M4A" && codec == "AAC") && !(ext == "OGA" && codec == "VORBIS")) fmt += " · " + codec;
            }
            if (p != null && p.FileSize > 0) fmt += " · " + Fmt.Size(p.FileSize);
            _audioTitle = fileName; _audioArtist = ""; _audioAlbumLine = ""; _audioFormatLine = fmt;
            _compactTitle = _audioTitle; _compactArtist = _audioArtist;
            _audio.SetInfo(_audioTitle, _audioArtist, _audioAlbumLine, _audioFormatLine, _audioCover);
            _videoBar.RefreshButtons(); _audioBar.RefreshButtons();
        }

        private void ApplyAudioInfoText(MediaItem item, MediaMeta meta)
        {
            string fileName = Path.GetFileNameWithoutExtension(item.Source);
            _audioTitle = meta != null && !string.IsNullOrWhiteSpace(meta.Title) ? meta.Title.Trim() : fileName;
            _audioArtist = meta != null && !string.IsNullOrWhiteSpace(meta.Artist) ? meta.Artist.Trim() : "";
            string album = meta != null ? (meta.Album ?? "").Trim() : "";
            _audioAlbumLine = album.Length > 0 && meta.Year > 0 ? album + " · " + meta.Year : album.Length > 0 ? album : "";
            _compactTitle = _audioTitle;
            _compactArtist = _audioArtist.Length > 0 ? _audioArtist : (album.Length > 0 ? album : item.SourceLabel);
            _audio.SetInfo(_audioTitle, _audioArtist, _audioAlbumLine, _audioFormatLine, _audioCover);
        }
    }
}
