using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using Ultra.Core;
using Ultra.Screens;

namespace Ultra.Controls
{
    /// <summary>Commands of the local MCP control channel (see Core/McpServer.cs).
    /// Everything runs on the UI thread; unknown commands and bad arguments throw with a readable message.</summary>
    internal sealed partial class MainForm
    {
        public Dictionary<string, object> RunMcpCommand(string cmd, Dictionary<string, object> args)
        {
            if (IsDisposed) throw new InvalidOperationException("Ultra is closing");
            if (InvokeRequired)
                return (Dictionary<string, object>)Invoke(new Func<string, Dictionary<string, object>, Dictionary<string, object>>(RunMcpCommandCore), cmd, args);
            return RunMcpCommandCore(cmd, args);
        }

        private static string ArgStr(Dictionary<string, object> a, string key)
            => a != null && a.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;

        private static double? ArgNum(Dictionary<string, object> a, string key)
        {
            if (a == null || !a.TryGetValue(key, out var v) || v == null) return null;
            if (v is double d) return d;
            if (v is int i) return i;
            if (v is long l) return l;
            if (v is decimal m) return (double)m;
            if (double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out var r)) return r;
            return null;
        }

        private static bool? ArgBool(Dictionary<string, object> a, string key)
        {
            if (a == null || !a.TryGetValue(key, out var v) || v == null) return null;
            if (v is bool b) return b;
            var s = Convert.ToString(v, CultureInfo.InvariantCulture);
            if (s == "true" || s == "1") return true;
            if (s == "false" || s == "0") return false;
            return null;
        }

        private static readonly HashSet<string> McpMediaExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".mp4", ".mkv", ".webm", ".mov", ".avi", ".m4v", ".ts", ".mpg", ".mpeg", ".wmv", ".flv", ".3gp",
            ".mp3", ".wav", ".flac", ".ogg", ".opus", ".m4a", ".aac", ".wma",
        };

        /// <summary>Validates a local media path passed through the control channel: must be an existing,
        /// non-empty file with a known audio/video extension. Returns the canonical full path or null.</summary>
        private static string NormalizeLocalMediaPath(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                path = path.Trim().Trim('"');
                if (path.Length == 0 || path.Length > 4096) return null;
                if (path.IndexOf("://", StringComparison.Ordinal) >= 0) return null;
                string full = Path.GetFullPath(path);
                if (!File.Exists(full)) return null;
                if (!McpMediaExtensions.Contains(Path.GetExtension(full))) return null;
                return new FileInfo(full).Length > 0 ? full : null;
            }
            catch { return null; }
        }

        private static bool ValidLanguageCode(string lang)
        {
            if (string.IsNullOrEmpty(lang) || lang.Length > 16) return false;
            foreach (char c in lang)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_'))
                    return false;
            return true;
        }

        private Dictionary<string, object> RunMcpCommandCore(string cmd, Dictionary<string, object> args)
        {
            cmd = (cmd ?? "").Trim().ToLowerInvariant();
            switch (cmd)
            {
                case "status":
                    return McpStatus();

                case "open":
                case "open_file":
                case "open_url":
                {
                    string target = ArgStr(args, "path") ?? ArgStr(args, "url") ?? ArgStr(args, "target");
                    if (string.IsNullOrWhiteSpace(target)) throw new ArgumentException("path (file, folder or URL) is required");
                    target = target.Trim().Trim('"');
                    if (target.Length == 0 || target.Length > 4096) throw new ArgumentException("path is too long");
                    return OpenFromMcp(target, cmd == "open_url" || IsUrl(target));
                }

                case "play_pause":
                {
                    bool wasPaused = Player != null && Player.Paused;
                    TogglePlayPause();
                    // mpv reports the new pause flag asynchronously; reflect the expected state right away.
                    if (Player != null && _current != null && !_showHome) Player.Paused = !wasPaused;
                    return McpStatus();
                }

                case "play":
                    if (_current != null && Player != null && !_showHome && (Player.Paused || Player.Ended))
                    {
                        TogglePlayPause();
                        if (Player != null) Player.Paused = false;
                    }
                    return McpStatus();

                case "pause":
                    if (_current != null && Player != null && !_showHome && !Player.Paused)
                    {
                        TogglePlayPause();
                        if (Player != null) Player.Paused = true;
                    }
                    return McpStatus();

                case "next":
                    ActNext();
                    return McpStatus();

                case "prev":
                    ActPrev();
                    return McpStatus();

                case "seek":
                {
                    double? sec = ArgNum(args, "seconds");
                    if (sec == null) throw new ArgumentException("seconds is required");
                    if (!_ready || Player == null || Player.Idle) throw new InvalidOperationException("Nothing is playing");
                    double t = sec.Value;
                    if (Player.Duration > 0) t = Math.Max(0, Math.Min(Player.Duration, t));
                    else t = Math.Max(0, t);
                    Player.Seek(t);
                    ShowOverlay();
                    return McpStatus();
                }

                case "seek_relative":
                {
                    double? d = ArgNum(args, "seconds");
                    if (d == null) throw new ArgumentException("seconds is required");
                    if (!_ready || Player == null || Player.Idle) throw new InvalidOperationException("Nothing is playing");
                    ActSeekRel(d.Value);
                    return McpStatus();
                }

                case "volume":
                {
                    double? v = ArgNum(args, "value");
                    if (v == null) throw new ArgumentException("value (0-130) is required");
                    if (!_ready || Player == null) throw new InvalidOperationException("Player is not ready");
                    ActSetVolume(v.Value);
                    return McpStatus();
                }

                case "mute":
                {
                    if (!_ready || Player == null) throw new InvalidOperationException("Player is not ready");
                    bool? want = ArgBool(args, "mute");
                    bool targetMute = want ?? !Player.Muted;
                    if (targetMute != Player.Muted) ActToggleMute();
                    return McpStatus();
                }

                case "speed":
                {
                    double? v = ArgNum(args, "value");
                    if (v == null) throw new ArgumentException("value (0.25-4) is required");
                    if (!_ready || Player == null) throw new InvalidOperationException("Player is not ready");
                    SetSpeedUser(Math.Max(0.25, Math.Min(4.0, v.Value)));
                    return McpStatus();
                }

                case "repeat":
                {
                    string mode = (ArgStr(args, "mode") ?? "").Trim().ToLowerInvariant();
                    int want = mode == "off" || mode == "0" ? 0 : mode == "all" || mode == "1" ? 1 : mode == "one" || mode == "2" ? 2 : -1;
                    if (want < 0) throw new ArgumentException("mode must be off, all or one");
                    if (_repeatMode != want) { _repeatMode = want; RefreshQueueUi(); }
                    return McpStatus();
                }

                case "shuffle":
                {
                    bool? want = ArgBool(args, "enabled");
                    if (want == null) throw new ArgumentException("enabled (true/false) is required");
                    if (_shuffle != want.Value) ActToggleShuffle();
                    return McpStatus();
                }

                case "home":
                    GoHome();
                    return McpStatus();

                case "queue":
                    return McpQueue();

                case "queue_play":
                {
                    double? idx = ArgNum(args, "index");
                    if (idx == null) throw new ArgumentException("index is required");
                    int i = (int)Math.Round(idx.Value);
                    if (i < 0 || i >= _queueView.Count) throw new ArgumentException("index out of range (0.." + Math.Max(0, _queueView.Count - 1) + ")");
                    ActPlayQueueIndex(i);
                    return McpStatus();
                }

                case "recent":
                    return McpRecent();

                case "show":
                    if (_hiddenToTray) RestoreFromTray();
                    else
                    {
                        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                        if (!Visible) Show();
                        Activate();
                    }
                    return McpStatus();

                case "screenshot":
                {
                    if (!_ready || Player == null || Player.Idle) throw new InvalidOperationException("Nothing is playing");
                    ActScreenshot();
                    string dir = string.IsNullOrEmpty(S.SaveDir) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Ultra") : S.SaveDir;
                    return new Dictionary<string, object> { { "saved", true }, { "dir", dir } };
                }

                case "transcribe":
                {
                    string path = ArgStr(args, "path");
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        // Only existing local media files with a known audio/video extension are accepted.
                        path = NormalizeLocalMediaPath(path);
                        if (path == null) throw new ArgumentException("Local media file not found or unsupported format");
                    }
                    else
                    {
                        if (_current == null || _current.IsOnline || string.IsNullOrEmpty(_current.Source))
                            throw new InvalidOperationException("No local media is open; pass path (a local video or audio file)");
                        path = NormalizeLocalMediaPath(_current.Source);
                        if (path == null) throw new InvalidOperationException("The current item is not a supported local media file");
                    }
                    if (_transcribeJob != null) throw new InvalidOperationException("A transcription job is already running: " + Path.GetFileName(_transcribeJob.SourceName ?? ""));
                    if (!TinyAsr.IsAvailable) throw new InvalidOperationException("Speech recognition component (tinyasr.dll) is not available");
                    string lang = (ArgStr(args, "lang") ?? ArgStr(args, "language") ?? "").Trim();
                    if (lang.Length == 0) lang = "auto";
                    if (!ValidLanguageCode(lang)) throw new ArgumentException("Invalid language code");
                    bool paragraphs = ArgBool(args, "paragraphs") ?? (S != null ? S.TranscribePara : true);
                    var job = StartTranscribeJob(path, lang, paragraphs);
                    if (job == null) throw new InvalidOperationException("A transcription job is already running");
                    return McpTranscribeStatus();
                }

                case "transcribe_status":
                    return McpTranscribeStatus();

                case "transcribe_cancel":
                {
                    var job = _transcribeJob;
                    bool was = job != null;
                    if (job != null) job.Cancel();
                    var st = McpTranscribeStatus();
                    st["cancel_requested"] = was;
                    if (job != null && job.Cancelled) st["cancelled"] = true;
                    return st;
                }

                default:
                    throw new ArgumentException("Unknown command: " + cmd);
            }
        }

        private Dictionary<string, object> OpenFromMcp(string target, bool asUrl)
        {
            if (_compactVisible) { try { ExitCompact(); } catch { } }
            string kind;
            if (asUrl)
            {
                // IsUrl accepts only absolute http/https links with a host.
                if (!IsUrl(target)) throw new ArgumentException("Not a valid http(s) URL");
                OpenUrl(target, null);
                kind = "url";
            }
            else
            {
                string full;
                try { full = Path.GetFullPath(target); } catch { throw new ArgumentException("Invalid file or folder path"); }
                if (Directory.Exists(full))
                {
                    OpenFolder(full);
                    kind = "folder";
                }
                else if (File.Exists(full))
                {
                    ActOpenFiles(new[] { full });
                    kind = "file";
                }
                else throw new ArgumentException("File or folder not found");
                target = full;
            }
            return new Dictionary<string, object> { { "accepted", true }, { "target", target }, { "kind", kind } };
        }

        private Dictionary<string, object> McpStatus()
        {
            var res = new Dictionary<string, object>
            {
                { "app", "Ultra" },
                { "version", Settings.AppVersion },
                { "state", McpStateText() },
                { "fullscreen", _fullscreen },
                { "compact", _compactMode },
                { "always_on_top", TopMost },
                { "settings_open", _settingsVisible },
                { "playlist_open", _playlistVisible },
                { "repeat", _repeatMode == 1 ? "all" : _repeatMode == 2 ? "one" : "off" },
                { "shuffle", _shuffle },
                { "queue_count", _queueView.Count },
                { "queue_index", _queueIndex },
            };
            var cur = _current;
            if (cur != null)
            {
                res["title"] = cur.Title ?? "";
                res["source"] = cur.Source ?? "";
                res["is_online"] = cur.IsOnline;
                res["is_audio"] = _audioMode;
            }
            var tj = _transcribeJob;
            res["transcribing"] = tj != null;
            if (tj != null)
            {
                res["transcribe_source"] = tj.SourcePath ?? "";
                res["transcribe_percent"] = tj.Percent;
                res["transcribe_stage"] = tj.Stage ?? "";
                res["transcribe_words"] = tj.Words;
            }
            var p = Player;
            if (_ready && p != null)
            {
                res["paused"] = p.Paused;
                res["ended"] = p.Ended;
                res["idle"] = p.Idle;
                res["buffering"] = p.Buffering;
                res["position"] = Math.Round(double.IsNaN(p.Time) ? 0 : p.Time, 2);
                res["duration"] = Math.Round(double.IsNaN(p.Duration) ? 0 : p.Duration, 2);
                res["volume"] = Math.Round(p.Volume, 1);
                res["muted"] = p.Muted;
                res["speed"] = Math.Round(p.Speed, 2);
                res["has_video"] = p.HasVideo;
            }
            return res;
        }

        private Dictionary<string, object> McpTranscribeStatus()
        {
            var j = _transcribeJob ?? _lastTranscribeJob;
            if (j == null)
                return new Dictionary<string, object> { { "running", false }, { "state", "idle" } };
            bool running = _transcribeJob == j && j.Running && !j.Cancelled && string.IsNullOrEmpty(j.Error) && j.Result == null;
            bool cancelling = running && (j.CancelRequested || j.Cts.IsCancellationRequested);
            string state = running ? (cancelling ? "cancelling" : "running")
                         : j.Cancelled ? "cancelled" : !string.IsNullOrEmpty(j.Error) ? "error" : j.Result != null ? "done" : "cancelled";
            var res = new Dictionary<string, object>
            {
                { "running", running },
                { "state", state },
                { "source", j.SourcePath ?? "" },
                { "language", j.Language ?? "auto" },
                { "paragraphs", j.Paragraphs },
                { "stage", j.Stage ?? "" },
                { "detail", j.Detail ?? "" },
                { "percent", j.Percent },
                { "words", j.Words },
                { "preview", j.PreviewText ?? "" },
                { "elapsed", Math.Round(j.Elapsed.TotalSeconds, 1) },
            };
            if (!string.IsNullOrEmpty(j.Error)) res["error"] = j.Error;
            if (j.Cancelled) res["cancelled"] = true;
            if (j.Result != null)
            {
                res["srt_path"] = j.Result.SrtPath ?? "";
                res["txt_path"] = j.Result.TxtPath ?? "";
                res["word_count"] = j.Result.WordCount;
                res["detected_language"] = j.Result.Language ?? "";
                res["auto_detected"] = j.Result.AutoDetected;
                res["text"] = j.Result.PlainText ?? "";
            }
            return res;
        }

        private string McpStateText()
        {
            if (_current == null || _showHome) return "home";
            if (_statusVisible && _status.Current == StatusScreen.Kind.Error) return "error";
            if (_statusVisible && _status.Current == StatusScreen.Kind.Loading) return "loading";
            var p = Player;
            if (p == null) return "loading";
            if (p.Ended) return "ended";
            if (p.Paused) return "paused";
            return p.Idle ? "loading" : "playing";
        }

        private Dictionary<string, object> McpQueue()
        {
            var items = new List<Dictionary<string, object>>();
            for (int i = 0; i < _queueView.Count; i++)
            {
                var it = _queueView[i];
                items.Add(new Dictionary<string, object>
                {
                    { "index", i },
                    { "title", it.Title ?? "" },
                    { "source", it.Source ?? "" },
                    { "is_online", it.IsOnline },
                    { "kind", it.Kind.ToString().ToLowerInvariant() },
                });
            }
            return new Dictionary<string, object>
            {
                { "count", _queueView.Count },
                { "current", _queueIndex },
                { "items", items }
            };
        }

        private Dictionary<string, object> McpRecent()
        {
            var items = new List<Dictionary<string, object>>();
            try
            {
                for (int i = 0; i < Store.Recent.Count && i < 20; i++)
                {
                    var r = Store.Recent[i];
                    items.Add(new Dictionary<string, object>
                    {
                        { "title", r.Title ?? "" },
                        { "source", r.Source ?? "" },
                        { "is_online", r.IsOnline },
                        { "is_video", r.IsVideo },
                    });
                }
            }
            catch { }
            return new Dictionary<string, object> { { "items", items } };
        }
    }
}
