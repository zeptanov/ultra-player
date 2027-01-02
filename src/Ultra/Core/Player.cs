using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace Ultra.Core
{
    internal sealed class TrackInfo
    {
        public int Id;
        public string Type = "audio";  // audio | sub | video
        public string Title = "";
        public string Lang = "";
        public string Codec = "";
        public bool Selected;
        public bool External;
        public int Channels;
        public string Format => string.IsNullOrEmpty(Title) ? (string.IsNullOrEmpty(Lang) ? "Дорожка" : Lang) : Title + (string.IsNullOrEmpty(Lang) || Title.Contains(Lang) ? "" : " [" + Lang + "]");
    }

    /// <summary>High-level playback controller. Owns the mpv core and exposes friendly state.</summary>
    internal sealed class Player : IDisposable
    {
        public Mpv Mpv { get; private set; }
        public bool Ready { get; private set; }
        public string InitError { get; private set; }

        private readonly object _sync = new object();

        // Cached state (updated on mpv threads, polled from the UI thread)
        public double Time;
        public double Duration;
        public volatile bool Paused = true;
        public double Volume = 100;
        public volatile bool Muted;
        private double _speed = 1.0;
        public double Speed { get { return _speed; } private set { _speed = value; } }
        public volatile bool HasVideo;
        public volatile bool Idle = true;
        public volatile bool Ended;
        public volatile bool Buffering;
        public volatile bool Seeking;
        public string CurrentPath = "";
        public int Width, Height;
        public double Aspect;          // display aspect ratio (w/h) of the current video, 0 when unknown
        private bool _videoAlignTop;
        public double Fps;
        public string FormatName = "";
        public string VideoCodec = "", AudioCodec = "";
        public string HwdecCurrent = "";
        public string HwdecCodec = "";
        public string AudioChannelsName = "";
        public int AudioRate;
        public long FileSize;
        public double DemuxCacheSec;
        public long CacheBufferingState;
        public List<TrackInfo> AudioTracks = new List<TrackInfo>();
        public List<TrackInfo> SubTracks = new List<TrackInfo>();
        public List<TrackInfo> VideoTracks = new List<TrackInfo>();
        public int CurrentAudioId = -1;
        public int CurrentSubId = -1;
        public volatile bool SubsVisible = true;

        public int AudioTrackCount { get { lock (_sync) return AudioTracks.Count; } }
        public int SubTrackCount { get { lock (_sync) return SubTracks.Count; } }
        public int VideoTrackCount { get { lock (_sync) return VideoTracks.Count; } }
        public bool HasAudio { get { lock (_sync) return AudioTracks.Count > 0; } }

        private volatile bool _eofRaised;
        private volatile bool _loadFailed;
        private int _lastErrorCode;
        private readonly List<string> _logRing = new List<string>(320);
        private readonly object _logLock = new object();
        private Timer _pollTimer;
        private bool _suppressTrackEvents;

        // Events raised on mpv threads — the UI must marshal.
        public event Action FileLoaded;
        public event Action<bool> VideoChanged;
        public event Action<int, int> EndFile;       // reason, errorCode
        public event Action TracksChanged;
        public event Action SubsChanged;
        public event Action EofReached;
        public event Action<string> ErrorOccurred;

        public string[] GetLog()
        {
            lock (_logLock) return _logRing.ToArray();
        }

        public bool Start(IntPtr hwnd)
        {
            try
            {
                Mpv = new Mpv();
                bool hasWid = hwnd != IntPtr.Zero;
                Mpv.Start(m =>
                {
                    m.Option("config", "no");
                    m.Option("load-scripts", "no");
                    m.Option("load-osd-console", "no");
                    m.Option("load-stats-overlay", "no");
                    m.Option("load-auto-profiles", "no");
                    m.Option("osc", "no");
                    m.Option("input-default-bindings", "no");
                    m.Option("input-builtin-bindings", "no");
                    m.Option("input-vo-keyboard", "yes");
                    m.Option("input-cursor", "no");
                    m.Option("cursor-autohide", "no");
                    m.Option("terminal", "no");
                    m.Option("msg-level", "all=info,ffmpeg=error");
                    m.Option("idle", "yes");
                    m.Option("keep-open", "yes");
                    m.Option("force-window", "yes");
                    m.Option("image-display-duration", "inf");
                    if (hasWid) m.Option("wid", hwnd.ToInt64().ToString(CultureInfo.InvariantCulture));
                    m.Option("vo", "gpu");
                    m.Option("gpu-api", "d3d11");
                    m.Option("gpu-context", "d3d11");
                    m.Option("hwdec", Settings.Current.Hwdec);
                    m.Option("hwdec-codecs", "all");
                    m.Option("osd-level", "0");
                    m.Option("osd-on-seek", "no");
                    m.Option("osd-bar", "no");
                    m.Option("sub-font", string.IsNullOrEmpty(Settings.Current.SubFont) ? "Segoe UI" : Settings.Current.SubFont);
                    m.Option("sub-font-size", SubSizePx(Settings.Current.SubSize));
                    m.Option("sub-color", SubColorValue(Settings.Current.SubColor));
                    ApplySubStyleOptions((name, value) => m.Option(name, value), Settings.Current.SubStyle);
                    m.Option("sub-pos", SubPosValue(Settings.Current.SubPos));
                    m.Option("sub-delay", Settings.Current.SubDelay.ToString("0.0#", CultureInfo.InvariantCulture));
                    m.Option("sub-auto", Settings.Current.AutoSubs ? "fuzzy" : "no");
                    m.Option("volume", "100");
                    m.Option("volume-max", "130");
                    m.Option("audio-display", "no");
                    m.Option("audio-pitch-correction", "yes");
                    m.Option("audio-client-name", "Ultra");
                    m.Option("media-controls", "yes");
                    // Picture stays statically centred vertically (SetVideoAlignTop(false) keeps it that way).
                    m.Option("video-align-y", "0");
                    m.Option("vo-cursor-blur", "no");
                    m.Option("demuxer-max-bytes", "48MiB");
                    m.Option("demuxer-max-back-bytes", "16MiB");
                    m.Option("cache", "yes");
                    m.Option("user-agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                    m.Option("screenshot-format", "png");
                    m.Option("screenshot-template", "Ultra-%F-%P");
                    m.Option("watch-later", "no");
                    m.Option("save-position-on-quit", "no");
                    m.Option("ytdl", "no");
                    m.Option("reset-on-next-file", "speed,panscan,keepaspect,video-aspect-override,video-rotate,audio-delay,pause");
                });

                Mpv.PropertyChanged += OnProperty;
                Mpv.SimpleEvent += OnSimpleEvent;
                Mpv.EndFileEvent += OnEndFile;
                Mpv.LogLine += OnLog;

                Mpv.Observe("time-pos", Mpv.FORMAT_NONE);
                Mpv.Observe("duration", Mpv.FORMAT_NONE);
                Mpv.Observe("pause", Mpv.FORMAT_NONE);
                Mpv.Observe("volume", Mpv.FORMAT_NONE);
                Mpv.Observe("mute", Mpv.FORMAT_NONE);
                Mpv.Observe("speed", Mpv.FORMAT_NONE);
                Mpv.Observe("eof-reached", Mpv.FORMAT_NONE);
                Mpv.Observe("track-list", Mpv.FORMAT_NONE);
                Mpv.Observe("current-tracks/video/id", Mpv.FORMAT_NONE);
                Mpv.Observe("current-tracks/audio/id", Mpv.FORMAT_NONE);
                Mpv.Observe("current-tracks/sub/id", Mpv.FORMAT_NONE);
                Mpv.Observe("sub-visibility", Mpv.FORMAT_NONE);
                Mpv.Observe("hwdec-current", Mpv.FORMAT_NONE);
                Mpv.Observe("demuxer-cache-state", Mpv.FORMAT_NONE);
                Mpv.Observe("paused-for-cache", Mpv.FORMAT_NONE);
                Mpv.RequestLogLevel("info");

                // Observed properties drive state updates; this timer is only a low-rate safety net.
                _pollTimer = new Timer(_ => Poll(), null, 1000, 1000);
                Ready = true;
                return true;
            }
            catch (Exception ex)
            {
                InitError = ex.Message;
                Ready = false;
                return false;
            }
        }

        private static string SubSizePx(string size) => size == "huge" ? "78" : size == "large" ? "62" : size == "small" ? "34" : "46";

        /// <summary>
        /// Maps the four Ultra subtitle styles onto the options mpv actually supports. mpv only
        /// accepts outline-and-shadow / opaque-box / background-box for sub-border-style; the old
        /// code passed "outline"/"shadow"/"none" verbatim, which mpv rejected, so switching away
        /// from the default style looked like it only took effect after a restart (when mpv fell
        /// back to its default outline-and-shadow). Outline/shadow/none are therefore composed
        /// from outline-and-shadow with transparent border or shadow colours.
        /// </summary>
        private static void ApplySubStyleOptions(Action<string, string> set, string style)
        {
            switch (style)
            {
                case "outline":
                    set("sub-border-style", "outline-and-shadow");
                    set("sub-border-size", "2.2");
                    set("sub-border-color", "#CC000000");
                    set("sub-shadow-offset", "0");
                    set("sub-shadow-color", "#00000000");
                    break;
                case "shadow":
                    set("sub-border-style", "outline-and-shadow");
                    set("sub-border-size", "2.2");
                    set("sub-border-color", "#00000000");
                    set("sub-shadow-offset", "1");
                    set("sub-shadow-color", "#AA000000");
                    break;
                case "none":
                    set("sub-border-style", "outline-and-shadow");
                    set("sub-border-size", "2.2");
                    set("sub-border-color", "#00000000");
                    set("sub-shadow-offset", "0");
                    set("sub-shadow-color", "#00000000");
                    break;
                default: // background-box
                    set("sub-border-style", "background-box");
                    set("sub-border-size", "2.2");
                    set("sub-border-color", "#CC000000");
                    set("sub-shadow-offset", "1");
                    set("sub-shadow-color", "#88000000");
                    break;
            }
        }

        private static string SubColorValue(string color)
        {
            switch (color)
            {
                case "warm": return "#F2FFF0D8";
                case "yellow": return "#F2FFE45C";
                case "cyan": return "#F286E3FF";
                case "green": return "#F29CF27A";
                default: return "#F2FFFFFF";
            }
        }

        private static string SubPosValue(string pos, bool lifted = false)
        {
            if (pos == "top") return "10";
            if (pos == "center") return lifted ? "40" : "50";
            // While the floating control bar is over the video, bottom subtitles move up so the bar
            // never covers the text (86 % of the window height keeps them just above the bar).
            return lifted ? "86" : "100";
        }

        private const int MaxLogLines = 320;

        private void OnLog(string line)
        {
            lock (_logLock)
            {
                // Keep at most MaxLogLines entries AFTER adding the new one (trim before Add).
                if (_logRing.Count >= MaxLogLines) _logRing.RemoveRange(0, _logRing.Count - MaxLogLines + 1);
                _logRing.Add(DateTime.Now.ToString("HH:mm:ss") + " " + line);
            }
            // With ULTRA_PERF=1, surface mpv warnings/errors and decode-path lines in the perf log for diagnostics.
            if (Perf.Enabled && (line.StartsWith("[error]") || line.StartsWith("[warn]") || line.Contains("hwdec") || line.Contains("VO:") || line.Contains("vd:") || line.Contains("vo/gpu") || line.Contains("cplayer") || line.Contains("Failed")))
                Perf.Mark("mpvlog " + line.TrimEnd());
        }

        private void OnProperty(string name, int format)
        {
            Mpv ctx = Mpv;
            if (ctx == null) return;
            try
            {
                switch (name)
                {
                    case "time-pos": Time = ctx.GetDouble("time-pos", Time); break;
                    case "duration": { double d = ctx.GetDouble("duration", 0); if (d >= 0) Duration = d; break; }
                    case "pause": Paused = ctx.Get("pause") == "yes"; break;
                    case "volume": Volume = ctx.GetDouble("volume", Volume); break;
                    case "mute": Muted = ctx.Get("mute") == "yes"; break;
                    case "speed": { double s = ctx.GetDouble("speed", Speed); if (s > 0.05) Speed = s; break; }
                    case "eof-reached":
                        if (ctx.Get("eof-reached") == "yes")
                        {
                            Ended = true; Paused = true;
                            if (!_eofRaised) { _eofRaised = true; try { EofReached?.Invoke(); } catch { } }
                        }
                        break;
                    case "track-list":
                    case "current-tracks/video/id":
                    case "current-tracks/audio/id":
                    case "current-tracks/sub/id":
                        RefreshTracks();
                        break;
                    case "sub-visibility":
                        { bool v = ctx.Get("sub-visibility") == "yes"; if (v != SubsVisible) { SubsVisible = v; try { SubsChanged?.Invoke(); } catch { } } break; }
                    case "hwdec-current":
                        HwdecCurrent = ctx.Get("hwdec-current") ?? ""; break;
                    case "paused-for-cache":
                        Buffering = ctx.Get("paused-for-cache") == "yes"; break;
                    case "demuxer-cache-state":
                        UpdateCache(ctx); break;
                }
            }
            catch { }
        }

        private void UpdateCache(Mpv ctx)
        {
            try
            {
                // demuxer-cache-state is a node; reading sub-properties works via property expansion
                double ahead = ctx.GetDouble("demuxer-cache-time", 0);
                if (!double.IsNaN(ahead) && ahead >= 0) DemuxCacheSec = ahead;
                long bs = ctx.GetLong("cache-buffering-state", -1);
                if (bs >= 0) CacheBufferingState = bs;
            }
            catch { }
        }

        private void Poll()
        {
            var ctx = Mpv;
            if (!Ready || ctx == null || !ctx.IsValid || Idle) return;
            try
            {
                // Track list, pause flag and time-pos already arrive via observed properties; this
                // fallback only refreshes while playback is active (or stalled on buffering).
                if (!Paused || Buffering)
                {
                    Time = ctx.GetDouble("time-pos", Time);
                    UpdateCache(ctx);
                }
            }
            catch { }
        }

        private void OnSimpleEvent(int eventId, int error)
        {
            if (eventId == Mpv.EV_FILE_LOADED) HandleFileLoaded();
            else if (eventId == Mpv.EV_SEEK) Seeking = error == 0;
            else if (eventId == Mpv.EV_PLAYBACK_RESTART) Seeking = false;
            else if (eventId == Mpv.EV_VIDEO_RECONFIG) UpdateVideoState();
        }

        private void HandleFileLoaded()
        {
            var ctx = Mpv;
            if (ctx == null) return;
            _eofRaised = false;
            _loadFailed = false;
            Ended = false;
            Idle = false;
            Seeking = false;
            Paused = ctx.Get("pause") == "yes";
            Speed = ctx.GetDouble("speed", 1.0);
            Volume = ctx.GetDouble("volume", Volume);
            Muted = ctx.Get("mute") == "yes";
            Time = ctx.GetDouble("time-pos", 0);
            Duration = ctx.GetDouble("duration", 0);
            if (Duration < 0) Duration = 0;
            RefreshTracksInternal(ctx);
            UpdateVideoState(ctx);
            FormatName = ctx.Get("file-format") ?? "";
            HwdecCurrent = ctx.Get("current-hwdec") ?? "";
            HwdecCodec = ctx.Get("hwdec-codec") ?? "";
            AudioChannelsName = FriendlyChannels((int)ctx.GetLong("audio-params/channel-count", 0));
            AudioRate = (int)ctx.GetDouble("audio-params/samplerate", 0);
            CurrentPath = ctx.Get("path") ?? "";
            FileSize = 0;
            try { if (!string.IsNullOrEmpty(CurrentPath) && File.Exists(CurrentPath)) FileSize = new FileInfo(CurrentPath).Length; } catch { }
            try
            {
                var v = VideoTracks.FirstOrDefault(t => t.Selected) ?? VideoTracks.FirstOrDefault();
                var a = AudioTracks.FirstOrDefault(t => t.Selected) ?? AudioTracks.FirstOrDefault();
                VideoCodec = v != null ? v.Codec : "";
                AudioCodec = a != null ? a.Codec : "";
            }
            catch { }
            try { VideoChanged?.Invoke(HasVideo); } catch { }
            try { TracksChanged?.Invoke(); } catch { }
            try { FileLoaded?.Invoke(); } catch { }
        }

        private static string FriendlyChannels(int count)
        {
            if (count <= 0) return "";
            if (count == 1) return "моно";
            if (count == 2) return "стерео";
            return count + " кан.";
        }

        private void UpdateVideoState(Mpv ctx = null)
        {
            ctx = ctx ?? Mpv;
            if (ctx == null) return;
            int w = (int)ctx.GetLong("width", 0), h = (int)ctx.GetLong("height", 0);
            double fps = ctx.GetDouble("estimated-vf-fps", 0);
            if (fps <= 0) fps = ctx.GetDouble("container-fps", 0);
            bool hasVidTrack;
            lock (_sync) hasVidTrack = VideoTracks.Count > 0;
            bool hv = w > 0 && h > 0 && hasVidTrack && !Idle;
            Width = w; Height = h;
            if (w > 0 && h > 0)
            {
                double asp = ctx.GetDouble("video-params/aspect", 0);
                Aspect = asp > 0.05 ? asp : (double)w / h;
            }
            if (fps > 0) Fps = fps;
            if (hv != HasVideo)
            {
                HasVideo = hv;
                try { VideoChanged?.Invoke(hv); } catch { }
            }
            else HasVideo = hv;
        }

        private void OnEndFile(int reason, int error)
        {
            if (reason == 0)
            {
                Idle = true;
                Ended = true;
                Paused = true;
                if (!_eofRaised) { _eofRaised = true; try { EofReached?.Invoke(); } catch { } }
            }
            else if (reason == 4)
            {
                _loadFailed = true;
                _lastErrorCode = error;
                Ended = true;
                Paused = true;
            }
            else if (reason == 2 || reason == 3)
            {
                // stopped/replaced (we initiated)
            }
            try { EndFile?.Invoke(reason, error); } catch { }
        }

        public bool LastLoadFailed => _loadFailed;
        public int LastErrorCode => _lastErrorCode;

        public void RefreshTracks()
        {
            var ctx = Mpv;
            if (ctx == null) return;
            _suppressTrackEvents = true;
            try { RefreshTracksInternal(ctx); }
            finally { _suppressTrackEvents = false; }
            try { TracksChanged?.Invoke(); } catch { }
        }

        private void RefreshTracksInternal(Mpv ctx)
        {
            try
            {
                var list = new List<TrackInfo>();
                int count = (int)ctx.GetLong("track-list/count", 0);
                for (int i = 0; i < count; i++)
                {
                    string type = ctx.Get($"track-list/{i}/type") ?? "";
                    if (type == "video" && ctx.Get($"track-list/{i}/albumart") == "yes") continue;
                    var t = new TrackInfo
                    {
                        Id = (int)ctx.GetLong($"track-list/{i}/id", -1),
                        Type = type,
                        Title = ctx.Get($"track-list/{i}/title") ?? "",
                        Lang = ctx.Get($"track-list/{i}/lang") ?? "",
                        Codec = ctx.Get($"track-list/{i}/codec") ?? "",
                        Selected = ctx.Get($"track-list/{i}/selected") == "yes",
                        // Only subtitles can be external and only audio tracks have channels.
                        External = type == "sub" && ctx.Get($"track-list/{i}/external") == "yes",
                        Channels = type == "audio" ? (int)ctx.GetLong($"track-list/{i}/demux-channel-count", 0) : 0,
                    };
                    if (t.Id >= 0) list.Add(t);
                }
                var a = list.Where(t => t.Type == "audio").ToList();
                var s = list.Where(t => t.Type == "sub").ToList();
                var v = list.Where(t => t.Type == "video").ToList();
                for (int i = 0; i < a.Count; i++) if (string.IsNullOrEmpty(a[i].Title)) a[i].Title = "Аудио " + (i + 1);
                for (int i = 0; i < s.Count; i++) if (string.IsNullOrEmpty(s[i].Title)) s[i].Title = s[i].External ? "Внешние субтитры" : "Субтитры " + (i + 1);
                lock (_sync)
                {
                    AudioTracks = a; SubTracks = s; VideoTracks = v;
                    CurrentAudioId = a.FirstOrDefault(t => t.Selected)?.Id ?? -1;
                    CurrentSubId = s.FirstOrDefault(t => t.Selected)?.Id ?? -1;
                }
                SubsVisible = ctx.Get("sub-visibility") == "yes";
            }
            catch { }
        }

        // --------------------------- Commands ---------------------------

        public void Load(string target, double startAt = 0, IEnumerable<KeyValuePair<string, string>> localOptions = null)
        {
            if (!Ready || string.IsNullOrEmpty(target)) return;
            // Options go to mpv as a node map: the string form of the loadfile options argument
            // splits values on commas and breaks HTTP header lists.
            var opts = new Dictionary<string, string>(StringComparer.Ordinal);
            if (startAt > 0.5) opts["start"] = startAt.ToString("0.###", CultureInfo.InvariantCulture);
            if (localOptions != null) foreach (var kv in localOptions) opts[kv.Key] = kv.Value;

            _eofRaised = false;
            _loadFailed = false;
            Ended = false;
            Idle = false;
            Paused = false;
            // A file that ended (keep-open) leaves mpv's pause flag set; a newly loaded file must play.
            try { Mpv.SetFlag("pause", false); } catch { }
            Time = startAt > 0.5 ? startAt : 0;
            Duration = 0;
            HasVideo = false;
            Buffering = false;
            int r = Mpv.LoadFile(target, "replace", -1, opts);
            if (r < 0) ErrorOccurred?.Invoke(Mpv.ErrorString(r));
        }

        /// <summary>Loads a stream that may consist of separate video and audio URLs with HTTP headers.
        /// mpv plays the separate audio stream natively via audio-files-append (no merge needed).</summary>
        public void LoadStream(string videoUrl, string audioUrl, IDictionary<string, string> headers, double startAt = 0)
        {
            if (string.IsNullOrEmpty(videoUrl)) return;
            var opts = new List<KeyValuePair<string, string>>(2);
            string hf = BuildHeaderFields(headers);
            if (hf.Length > 0) opts.Add(new KeyValuePair<string, string>("http-header-fields", hf));
            if (!string.IsNullOrEmpty(audioUrl)) opts.Add(new KeyValuePair<string, string>("audio-files-append", audioUrl));
            Load(videoUrl, startAt, opts);
        }

        private static string BuildHeaderFields(IDictionary<string, string> headers)
        {
            if (headers == null || headers.Count == 0) return "";
            return string.Join(",", headers
                .Where(kv => !string.IsNullOrEmpty(kv.Value) && kv.Key != "Accept-Encoding" && kv.Key != "Content-Length")
                .Select(kv => kv.Key.Replace(",", " ").Replace("=", "") + ": " + kv.Value.Replace("\r", " ").Replace("\n", " ").Replace(",", " ")));
        }

        /// <summary>Anchors the picture to the top edge or centres it vertically (default).
        /// Ultra keeps the picture statically centred; the state is tracked to avoid redundant mpv calls.</summary>
        public void SetVideoAlignTop(bool top)
        {
            if (_videoAlignTop == top) return;
            var ctx = Mpv;
            if (ctx == null || !Ready) return;
            try
            {
                int r = ctx.Set("video-align-y", top ? "-1" : "0");
                if (r >= 0) _videoAlignTop = top;
            }
            catch { }
        }

        public void Stop()
        {
            if (!Ready) return;
            _eofRaised = true;
            try { Mpv.Command("stop"); } catch { }
            Idle = true;
            Ended = false;
            Paused = true;
            HasVideo = false;
            Aspect = 0;
            Time = 0; Duration = 0;
            lock (_sync) { AudioTracks = new List<TrackInfo>(); SubTracks = new List<TrackInfo>(); VideoTracks = new List<TrackInfo>(); CurrentAudioId = -1; CurrentSubId = -1; }
            try { VideoChanged?.Invoke(false); } catch { }
            try { TracksChanged?.Invoke(); } catch { }
        }

        public void TogglePause()
        {
            if (!Ready || Idle) return;
            if (Ended)
            {
                _eofRaised = false;
                Ended = false;
                Mpv.SetFlag("pause", false);
                Mpv.Command("seek", "0", "absolute+exact");
                Paused = false;
                return;
            }
            Mpv.Command("cycle", "pause");
        }

        public void SetPaused(bool paused)
        {
            if (Ready) Mpv.SetFlag("pause", paused);
        }

        public void Seek(double seconds)
        {
            if (!Ready || Idle) return;
            if (Duration > 0) seconds = Math.Max(0, Math.Min(Duration - 0.05, seconds));
            Time = seconds;
            _eofRaised = false;
            Ended = false;
            Mpv.Command("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact");
        }

        public void SeekRelative(double delta)
        {
            if (!Ready || Idle) return;
            _eofRaised = false;
            Ended = false;
            // Exact: ±step must land precisely on target instead of snapping to the nearest keyframe.
            Mpv.Command("seek", delta.ToString("0.###", CultureInfo.InvariantCulture), "relative+exact");
        }

        public void SetVolume(double v)
        {
            v = Math.Max(0, Math.Min(130, v));
            Volume = v;
            if (Ready) { Mpv.SetDouble("volume", v); if (Muted && v > 0.5) { Mpv.SetFlag("mute", false); Muted = false; } }
        }

        public void ToggleMute() { if (Ready) Mpv.Command("cycle", "mute"); }
        public void SetMute(bool m) { if (Ready) { Mpv.SetFlag("mute", m); Muted = m; } }

        public void SetSpeed(double speed)
        {
            speed = Math.Max(0.1, Math.Min(8.0, speed));
            Speed = speed;
            if (Ready) Mpv.SetDouble("speed", speed);
        }

        public void NudgeSpeed(int steps)
        {
            double[] table = { 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0, 4.0 };
            int idx = 0; double best = double.MaxValue;
            for (int i = 0; i < table.Length; i++) { double d = Math.Abs(table[i] - Speed); if (d < best) { best = d; idx = i; } }
            idx = Math.Max(0, Math.Min(table.Length - 1, idx + steps));
            SetSpeed(table[idx]);
        }

        public void SelectAudio(int id)
        {
            if (!Ready) return;
            Mpv.Command("set", "aid", id.ToString(CultureInfo.InvariantCulture));
            CurrentAudioId = id;
            RefreshTracks();
        }

        public void SelectSub(int id)
        {
            if (!Ready) return;
            if (id < 0)
            {
                Mpv.Command("set", "sid", "no");
                CurrentSubId = -1;
            }
            else
            {
                Mpv.Command("set", "sid", id.ToString(CultureInfo.InvariantCulture));
                CurrentSubId = id;
                Mpv.SetFlag("sub-visibility", true);
                SubsVisible = true;
            }
            RefreshTracks();
        }

        public void ToggleSubs()
        {
            if (Ready) Mpv.Command("cycle", "sub-visibility");
        }

        public void CycleSubtitle()
        {
            if (!Ready) return;
            List<TrackInfo> subs; lock (_sync) subs = SubTracks.ToList();
            if (subs.Count == 0) { ToggleSubs(); return; }
            int cur = subs.FindIndex(t => t.Id == CurrentSubId);
            if (cur < 0) SelectSub(subs[0].Id);
            else if (!SubsVisible) { Mpv.SetFlag("sub-visibility", true); SubsVisible = true; }
            else if (cur + 1 < subs.Count) SelectSub(subs[cur + 1].Id);
            else SelectSub(-1);
        }

        public void CycleAudio()
        {
            if (!Ready) return;
            List<TrackInfo> list; lock (_sync) list = AudioTracks.ToList();
            if (list.Count < 2) return;
            int cur = list.FindIndex(t => t.Id == CurrentAudioId);
            SelectAudio(list[(cur + 1) % list.Count].Id);
        }

        public void LoadSubtitle(string path, bool select = true)
        {
            if (!Ready) return;
            Mpv.Command("sub-add", path, select ? "select" : "auto");
        }

        /// <summary>Adds an external subtitle, selects it and returns its mpv track id (-1 on failure).</summary>
        public int LoadSubtitleSelect(string path)
        {
            if (!Ready) return -1;
            int r = Mpv.Command("sub-add", path, "select");
            if (r < 0) return -1;
            int id;
            return int.TryParse(GetProp("current-tracks/sub/id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out id) ? id : -1;
        }

        /// <summary>Removes a specific subtitle track by its mpv track id (leaves other tracks alone).</summary>
        public void RemoveSubtitleById(int id)
        {
            if (!Ready || id < 0) return;
            try { Mpv.Command("sub-remove", id.ToString(CultureInfo.InvariantCulture)); } catch { }
        }

        /// <summary>Removes every external subtitle track backed by <paramref name="path"/>.</summary>
        public void RemoveExternalSubtitleTracks(string path)
        {
            if (!Ready || string.IsNullOrEmpty(path)) return;
            var ids = new List<int>();
            int count;
            if (!int.TryParse(GetProp("track-list/count"), NumberStyles.Integer, CultureInfo.InvariantCulture, out count)) return;
            for (int i = 0; i < count; i++)
            {
                if (GetProp("track-list/" + i + "/type") != "sub") continue;
                string fn = GetProp("track-list/" + i + "/external-filename");
                if (string.IsNullOrEmpty(fn)) continue;
                try
                {
                    if (string.Equals(Path.GetFullPath(fn), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
                    {
                        int id;
                        if (int.TryParse(GetProp("track-list/" + i + "/id"), NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                            ids.Add(id);
                    }
                }
                catch { }
            }
            foreach (int id in ids) RemoveSubtitleById(id);
        }

        /// <summary>Re-reads the currently selected external subtitle file from disk.</summary>
        public void ReloadSubtitles()
        {
            if (Ready) { try { Mpv.Command("sub-reload"); } catch { } }
        }

        /// <summary>Removes the currently selected subtitle track.</summary>
        public void RemoveSubtitle()
        {
            if (Ready) { try { Mpv.Command("sub-remove"); } catch { } }
        }

        /// <summary>External file backing the currently selected subtitle track; null when the
        /// selected track is embedded or subtitles are off.</summary>
        public string SelectedSubtitleFile() => GetProp("current-tracks/sub/external-filename");

        private bool _subLift;

        /// <summary>Lifts bottom subtitles above the floating control bar while it is visible on video.</summary>
        public void SetSubOverlayLift(bool lift)
        {
            if (!Ready || _subLift == lift) return;
            _subLift = lift;
            var s = Settings.Current;
            try { Mpv.Set("sub-pos", SubPosValue(s != null ? s.SubPos : "bottom", lift)); } catch { }
        }

        public void RescanSubs()
        {
            if (Ready) Mpv.Command("rescan-external-files", "rescan");
        }

        public void SetHwdec(string mode) { if (Ready) Mpv.Set("hwdec", mode); }
        public void SetSubSize(string size) { if (Ready) Mpv.Set("sub-font-size", SubSizePx(size)); }
        public void SetSubBg(bool on) { if (Ready) ApplySubStyleOptions((name, value) => Mpv.Set(name, value), on ? "background-box" : "outline"); }
        public void SetAutoSubs(bool on) { if (Ready) Mpv.Set("sub-auto", on ? "fuzzy" : "no"); }

        /// <summary>Applies every subtitle customization option from Settings to the running player.</summary>
        public void ApplySubStyle()
        {
            if (!Ready) return;
            var s = Settings.Current;
            if (s == null) return;
            try
            {
                Mpv.Set("sub-font", string.IsNullOrEmpty(s.SubFont) ? "Segoe UI" : s.SubFont);
                Mpv.Set("sub-font-size", SubSizePx(s.SubSize));
                Mpv.Set("sub-color", SubColorValue(s.SubColor));
                ApplySubStyleOptions((name, value) => Mpv.Set(name, value), s.SubStyle);
                Mpv.Set("sub-pos", SubPosValue(s.SubPos, _subLift));
                Mpv.Set("sub-delay", s.SubDelay.ToString("0.0#", CultureInfo.InvariantCulture));
                Mpv.Set("sub-auto", s.AutoSubs ? "fuzzy" : "no");
            }
            catch { }
        }

        public string GetProp(string name) { try { return Ready ? Mpv.Get(name) : null; } catch { return null; } }
        public void SetProp(string name, string value) { if (Ready) Mpv.Set(name, value); }
        public void CycleProp(string name, params string[] values)
        {
            if (!Ready) return;
            var list = new List<string> { "cycle-values", name };
            list.AddRange(values);
            Mpv.Command(list.ToArray());
        }

        public bool Screenshot(out string error)
        {
            error = null;
            if (!Ready || Idle) { error = "Нет активного видео."; return false; }
            string dir = Settings.Current.SaveDir;
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Ultra");
            try { Directory.CreateDirectory(dir); } catch { }
            string path = Path.Combine(dir, "Ultra-" + DateTime.Now.ToString("yyyy-MM-dd-HH-mm-ss-fff") + ".png");
            int r = Mpv.Command("screenshot-to-file", path, "video");
            if (r < 0) { error = Mpv.ErrorString(r); return false; }
            return true;
        }

        public void Dispose()
        {
            try { _pollTimer?.Dispose(); } catch { }
            var m = Mpv;
            Mpv = null;
            Ready = false;
            try { m?.Dispose(); } catch { }
        }
    }
}
