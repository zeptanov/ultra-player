using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace Ultra.Core
{
    internal sealed class StreamInfo
    {
        public string Title;
        public string Uploader;
        public double Duration;
        public string Thumbnail;
        public string StreamUrl;
        public string AudioUrl;            // separate audio stream when the site splits video/audio
        public Dictionary<string, string> AudioHeaders;
        public string Language;
        public string Protocol;            // http | m3u8 | m3u8_native
        public Dictionary<string, string> Headers;
        public long Filesize;
        public long FilesizeApprox;
        public string Resolution;
        public string Ext;
        public string Vcodec, Acodec;
        public string FormatId;
        public int Height;
        public bool IsAudioOnly;
    }

    internal enum YtErrorKind { Cancelled, ToolMissing, Network, Unsupported, GeoBlocked, Private, AgeRestricted, Live, Other }

    internal sealed class YtException : Exception
    {
        public YtErrorKind Kind { get; }
        public string Raw { get; }
        public YtException(YtErrorKind kind, string message, string raw = null) : base(message) { Kind = kind; Raw = raw; }
    }

    /// <summary>Manages yt-dlp: resolution of direct streams, version checks, verified updates with rollback,
    /// and optional FFmpeg installation for merging separate video/audio streams.</summary>
    internal sealed class YtDlp
    {
        public static YtDlp Current { get; private set; }

        private readonly string _root;
        public string ToolDir { get; }
        public string ToolPath { get; }
        public string FfmpegPath { get; private set; }   // may be null
        private static readonly Regex VersionRe = new Regex(@"^\d{4}\.\d{2}\.\d{2}(\.\d+)?$", RegexOptions.Compiled);
        // VK Video: yt-dlp's VK extractor only matches /video-<id>; /live-<id> falls back to the generic
        // extractor, which lands on badbrowser.php and fails. The same video opens fine as /video-<id>.
        private static readonly Regex VkLiveRe = new Regex(
            @"^(https?://(?:(?:m|new|vksport)\.)?vk(?:video)?\.(?:ru|com))/live-(\d+_\d+)(?=$|[/?#])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string NormalizeExtractorUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return url;
            return VkLiveRe.Replace(url.Trim(), "$1/video-$2");
        }

        public YtDlp(string root)
        {
            _root = root;
            ToolDir = Path.Combine(root, "yt-dlp");
            ToolPath = Path.Combine(ToolDir, "yt-dlp.exe");
            Directory.CreateDirectory(ToolDir);
            FfmpegPath = ResolveFfmpeg();
            Current = this;
        }

        public static string ExeDir => Path.GetDirectoryName(typeof(YtDlp).Assembly.Location);

        private string ResolveFfmpeg()
        {
            string[] candidates =
            {
                Path.Combine(ExeDir, "ffmpeg.exe"),
                Path.Combine(ExeDir, "ffmpeg", "bin", "ffmpeg.exe"),
                Path.Combine(ToolDir, "ffmpeg", "bin", "ffmpeg.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ffmpeg", "bin", "ffmpeg.exe"),
            };
            foreach (var c in candidates) if (File.Exists(c)) return c;
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';'))
            {
                try { string f = Path.Combine(dir.Trim(), "ffmpeg.exe"); if (File.Exists(f)) return f; } catch { }
            }
            return null;
        }

        public bool IsAvailable => File.Exists(ToolPath);
        public bool HasBundled => File.Exists(Path.Combine(ExeDir, "yt-dlp", "yt-dlp.exe")) || File.Exists(Path.Combine(ExeDir, "yt-dlp.exe"));

        /// <summary>Copies a bundled yt-dlp.exe into the managed folder on first run.</summary>
        public bool EnsureInstalled(bool force = false)
        {
            try
            {
                string bundled = Path.Combine(ExeDir, "yt-dlp", "yt-dlp.exe");
                string bundledAlt = Path.Combine(ExeDir, "yt-dlp.exe");
                string src = File.Exists(bundledAlt) ? bundledAlt : (File.Exists(bundled) ? bundled : null);
                if (!force && File.Exists(ToolPath)) return true;
                if (src == null && !File.Exists(ToolPath)) return false;
                if (src != null && Path.GetFullPath(src) != Path.GetFullPath(ToolPath))
                {
                    string tmp = ToolPath + ".new";
                    File.Copy(src, tmp, true);
                    if (!VerifyExe(tmp)) { TryDelete(tmp); return File.Exists(ToolPath); }
                    ReplaceWithBackup(tmp);
                }
                return File.Exists(ToolPath);
            }
            catch { return File.Exists(ToolPath); }
        }

        private static bool VerifyExe(string path)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = path, Arguments = "--version", UseShellExecute = false, RedirectStandardOutput = true,
                    RedirectStandardError = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    // Consume stdout asynchronously so WaitForExit cannot deadlock on a full pipe,
                    // and never wait indefinitely for a hung/malicious executable.
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } return false; }
                    if (!outTask.Wait(2000)) return false;
                    string ver = (outTask.Result ?? "").Trim();
                    if (ver.Length > 200) ver = ver.Substring(0, 200);
                    return p.ExitCode == 0 && VersionRe.IsMatch(ver);
                }
            }
            catch { return false; }
        }

        private void ReplaceWithBackup(string newPath)
        {
            string bak = ToolPath + ".bak";
            if (File.Exists(ToolPath))
            {
                TryDelete(bak);
                File.Move(ToolPath, bak);
            }
            try { File.Move(newPath, ToolPath); }
            catch
            {
                if (File.Exists(bak)) TryMove(bak, ToolPath);
                throw;
            }
        }

        private static void TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }
        private static void TryMove(string a, string b) { try { if (!File.Exists(b)) File.Move(a, b); } catch { } }

        public bool HasBackup => File.Exists(ToolPath + ".bak");
        public string BackupVersion => File.Exists(ToolPath + ".bak") ? GetVersion(ToolPath + ".bak") : null;

        public string GetVersion(string path = null)
        {
            path = path ?? ToolPath;
            if (!File.Exists(path)) return null;
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = path, Arguments = "--version", UseShellExecute = false, RedirectStandardOutput = true,
                    RedirectStandardError = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return null; }
                    if (!outTask.Wait(2000)) return null;
                    string ver = (outTask.Result ?? "").Trim();
                    if (ver.Length > 200) ver = ver.Substring(0, 200);
                    return ver;
                }
            }
            catch { return null; }
        }

        /// <summary>Queries the latest release version from the official GitHub releases page (no API rate limits).</summary>
        public string GetLatestVersion(out string error)
        {
            error = null;
            try
            {
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
                var req = (HttpWebRequest)WebRequest.Create("https://github.com/yt-dlp/yt-dlp/releases/latest");
                req.AllowAutoRedirect = false;
                req.Timeout = 15000;
                req.UserAgent = "Ultra/1.0";
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    string loc = resp.Headers["Location"];
                    if (!string.IsNullOrEmpty(loc))
                    {
                        var m = Regex.Match(loc, @"/tag/([^\s/?#]+)");
                        if (m.Success && VersionRe.IsMatch(m.Groups[1].Value)) return m.Groups[1].Value;
                    }
                }
                error = "Не удалось определить доступную версию.";
                return null;
            }
            catch (Exception ex) { error = "Нет связи с GitHub: " + ex.Message; return null; }
        }

        /// <summary>Downloads the latest yt-dlp.exe, verifies it launches and reports a version, then swaps it in atomically.
        /// On failure the working version stays intact.</summary>
        private const long MaxToolBytes = 512L * 1024 * 1024;

        /// <summary>HTTPS download into dest with size cap and cooperative cancellation (aborts the request).</summary>
        private static void DownloadFile(string url, string dest, long maxBytes, CancellationToken ct)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Ultra/" + Settings.AppVersion;
            req.Timeout = 20000;
            req.ReadWriteTimeout = 30000;
            req.AllowAutoRedirect = true;
            try
            {
                ct.ThrowIfCancellationRequested();
                using (ct.Register(() => { try { req.Abort(); } catch { } }))
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var src = resp.GetResponseStream())
                using (var fs = new FileStream(dest, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    if (resp.ContentLength > maxBytes) throw new InvalidOperationException("Файл слишком большой.");
                    var buf = new byte[1 << 16];
                    long total = 0;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        total += n;
                        if (total > maxBytes) throw new InvalidOperationException("Файл слишком большой.");
                        fs.Write(buf, 0, n);
                    }
                }
                ct.ThrowIfCancellationRequested();
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                throw new OperationCanceledException(ct);
            }
        }

        public bool Update(Action<string> progress, out string newVersion, out string error, CancellationToken ct = default)
        {
            newVersion = null; error = null;
            string tmp = null;
            try
            {
                progress?.Invoke("Проверка версии…");
                string latest = GetLatestVersion(out error);
                if (latest == null) return false;
                string current = GetVersion();
                if (current == latest) { newVersion = latest; return true; }

                progress?.Invoke($"Загрузка {latest}…");
                tmp = ToolPath + "." + Guid.NewGuid().ToString("N") + ".download";
                string url = $"https://github.com/yt-dlp/yt-dlp/releases/download/{latest}/yt-dlp.exe";
                DownloadFile(url, tmp, MaxToolBytes, ct);
                progress?.Invoke("Проверка файла…");
                if (!VerifyExe(tmp))
                {
                    error = "Загруженный файл повреждён или не запускается. Текущая версия оставлена без изменений.";
                    return false;
                }
                ReplaceWithBackup(tmp);
                tmp = null; // moved into place
                newVersion = GetVersion();
                if (newVersion == null)
                {
                    // rollback
                    TryDelete(ToolPath);
                    TryMove(ToolPath + ".bak", ToolPath);
                    error = "Новая версия не прошла проверку. Восстановлена предыдущая.";
                    return false;
                }
                return true;
            }
            catch (OperationCanceledException) { error = "Отменено."; return false; }
            catch (Exception ex) { error = "Ошибка обновления: " + ex.Message; return false; }
            finally { if (tmp != null) TryDelete(tmp); }
        }

        private static bool IsValidZip(string path)
        {
            try
            {
                using (var z = ZipFile.OpenRead(path)) return z.Entries.Count > 0;
            }
            catch { return false; }
        }

        private static bool VerifyFfmpeg(string path)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = path, Arguments = "-version", UseShellExecute = false, RedirectStandardOutput = true,
                    RedirectStandardError = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
                };
                using (var p = Process.Start(psi))
                {
                    var outTask = p.StandardOutput.ReadToEndAsync();
                    if (!p.WaitForExit(15000)) { try { p.Kill(); } catch { } return false; }
                    if (!outTask.Wait(2000)) return false;
                    string outp = outTask.Result ?? "";
                    return p.ExitCode == 0 && outp.IndexOf("ffmpeg version", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch { return false; }
        }

        public string Rollback(out string error)
        {
            error = null;
            try
            {
                string bak = ToolPath + ".bak";
                if (!File.Exists(bak)) { error = "Предыдущая версия не найдена."; return null; }
                string tmpOld = ToolPath + "." + Guid.NewGuid().ToString("N") + ".cur";
                if (File.Exists(ToolPath)) File.Move(ToolPath, tmpOld);
                File.Move(bak, ToolPath);
                if (!VerifyExe(ToolPath))
                {
                    TryDelete(ToolPath);
                    TryMove(tmpOld, ToolPath);
                    error = "Предыдущая версия не запускается. Изменения отменены.";
                    return null;
                }
                TryDelete(tmpOld);
                return GetVersion();
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        /// <summary>Downloads FFmpeg (gyan.dev release-essentials, packaged in libmpv-bundled 7z? no: official zip) into the tool dir.
        /// Uses the official gyan.dev distribution zip and 7zr is not available, so we rely on a tiny embedded zip extractor.</summary>
        public bool InstallFfmpeg(int qualityIndex, Action<string> progress, out string error, CancellationToken ct = default)
        {
            error = null;
            string zipPath = null;
            try
            {
                progress?.Invoke("Загрузка FFmpeg…");
                string[] urls =
                {
                    "https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip",
                    "https://github.com/GyanD/codexffmpeg/releases/download/7.1/ffmpeg-7.1-essentials_build.zip"
                };
                // Unique temp file: concurrent installs / leftovers from a crashed run cannot collide.
                zipPath = Path.Combine(Path.GetTempPath(), "ultra-ffmpeg-" + Guid.NewGuid().ToString("N") + ".zip");
                Exception last = null;
                foreach (var url in urls)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        TryDelete(zipPath);
                        DownloadFile(url, zipPath, MaxToolBytes, ct);
                        if (!IsValidZip(zipPath)) throw new InvalidDataException("архив повреждён");
                        last = null; break;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { last = ex; }
                }
                if (last != null) { error = "Не удалось загрузить FFmpeg: " + last.Message; return false; }
                ct.ThrowIfCancellationRequested();
                progress?.Invoke("Распаковка…");
                string dest = Path.Combine(ToolDir, "ffmpeg");
                ZipExtract.ExtractZip(zipPath, dest, entry => entry.EndsWith("ffmpeg.exe", StringComparison.OrdinalIgnoreCase), ct);
                string found = Directory.GetFiles(dest, "ffmpeg.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (found == null) { error = "В архиве не найден ffmpeg.exe."; return false; }
                progress?.Invoke("Проверка FFmpeg…");
                if (!VerifyFfmpeg(found))
                {
                    try { Directory.Delete(dest, true); } catch { }
                    error = "Загруженный FFmpeg не запускается. Установка отменена.";
                    return false;
                }
                FfmpegPath = found;
                return true;
            }
            catch (OperationCanceledException) { error = "Отменено."; return false; }
            catch (Exception ex) { error = "Не удалось установить FFmpeg: " + ex.Message; return false; }
            finally { if (zipPath != null) TryDelete(zipPath); }
        }

        // ------------------ Extraction ------------------

        public List<string> BuildBaseArgs()
        {
            var args = new List<string> { "-J", "--no-playlist", "--no-warnings", "--no-progress", "--skip-download", "--no-color", "--geo-bypass" };
            if (!string.IsNullOrEmpty(FfmpegPath)) { args.Add("--ffmpeg-location"); args.Add(FfmpegPath); }
            return args;
        }

        /// <summary>JavaScriptSerializer deserializes JSON arrays as object[], older callers passed ArrayList —
        /// accept every list-like shape so format lists and playlist entries are never skipped.</summary>
        private static List<object> AsList(object o)
        {
            if (o is object[] arr) return new List<object>(arr);
            if (o is System.Collections.ArrayList al) { var l = new List<object>(al.Count); foreach (var x in al) l.Add(x); return l; }
            return null;
        }

        public StreamInfo Extract(string url, string quality, string cookiesBrowser, IList<string> extraArgs, CancellationToken ct, Action<string> onProgress)
        {
            if (!IsAvailable) throw new YtException(YtErrorKind.ToolMissing, "Компонент yt-dlp не найден.");
            url = NormalizeExtractorUrl(url);
            var args = BuildBaseArgs();
            args.AddRange(extraArgs ?? new List<string>());
            if (!string.IsNullOrEmpty(cookiesBrowser)) { args.Add("--cookies-from-browser"); args.Add(cookiesBrowser); }
            SelectFormat(args, quality);
            args.Add("--");
            args.Add(url);

            string stdout, stderr; int exit;
            RunProcess(ToolPath, args, null, ct, out stdout, out stderr, out exit, onProgress);

            if (ct.IsCancellationRequested) throw new YtException(YtErrorKind.Cancelled, "Отменено.");
            if (exit != 0 || string.IsNullOrWhiteSpace(stdout))
                throw Classify(stderr, stdout, exit);

            var ser = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
            Dictionary<string, object> info;
            try { info = ser.Deserialize<Dictionary<string, object>>(stdout); }
            catch (Exception ex) { throw new YtException(YtErrorKind.Other, "Не удалось разобрать ответ сервиса.", Truncate(stdout, 2000) + "\n" + Truncate(stderr, 2000) + "\n" + ex.Message); }
            if (info == null) throw new YtException(YtErrorKind.Other, "Пустой ответ сервиса.", Truncate(stderr, 2000));

            if (info.ContainsKey("_type") && info["_type"] as string == "playlist")
            {
                var entries = info.TryGetValue("entries", out var ev) ? AsList(ev) : null;
                if (entries != null && entries.Count > 0 && entries[0] is Dictionary<string, object> first)
                {
                    info = first;
                    // format data for playlist entries is usually absent → fall back to page URL and resolve again
                    if (!info.ContainsKey("url")) { info["webpage_url"] = url; }
                }
                else throw new YtException(YtErrorKind.Unsupported, "В ссылке нет доступных видео.");
            }
            return ParseInfo(info, url);
        }

        private static void SelectFormat(List<string> args, string quality)
        {
            string limit = quality;
            if (quality == "best" || string.IsNullOrEmpty(quality)) limit = null;
            string ytdlpQ = quality == "2160" ? "2160" : quality == "1440" ? "1440" : quality == "1080" ? "1080" : quality == "720" ? "720" : quality == "best" ? "best" : null;
            // Prefer H.264+AAC (plays everywhere with hardware decode) when the height is honoured.
            if (ytdlpQ == "best" || ytdlpQ == null)
            {
                args.Add("-f"); args.Add("bv*[ext=mp4]+ba[ext=m4a]/b[ext=mp4]/bv*+ba/b");
            }
            else
            {
                args.Add("-f");
                args.Add($"bv*[height<={ytdlpQ}][ext=mp4]+ba[ext=m4a]/b[height<={ytdlpQ}][ext=mp4]/bv*[height<={ytdlpQ}]+ba/b[height<={ytdlpQ}]/b");
                // also select the requested height with SABR-friendly fallback
                args.Add("-S"); args.Add($"res:{ytdlpQ},ext:mp4:m4a");
            }
            args.Add("--no-embed-subs");
        }

        private static StreamInfo ParseInfo(Dictionary<string, object> info, string originalUrl)
        {
            var r = new StreamInfo();
            r.Title = Str(info, "title") ?? "Онлайн-видео";
            r.Uploader = Str(info, "uploader") ?? Str(info, "channel") ?? "";
            if (info.TryGetValue("duration", out var dur) && dur != null) { try { r.Duration = Convert.ToDouble(dur, System.Globalization.CultureInfo.InvariantCulture); } catch { } }
            r.Thumbnail = Str(info, "thumbnail");

            // Direct stream?
            string url = Str(info, "url");
            string proto = Str(info, "protocol") ?? "";
            bool mergedSkip = false;
            var rfl = info.TryGetValue("requested_formats", out var rf) ? AsList(rf) : null;
            if (rfl != null)
            {
                // Separate video+audio streams. mpv plays them natively via --audio-files-append.
                var elems = rfl.OfType<Dictionary<string, object>>().ToList();
                var v = elems.FirstOrDefault(e => !IsNone(Str(e, "vcodec")) && Str(e, "url") != null);
                var a = elems.FirstOrDefault(e => !IsNone(Str(e, "acodec")) && Str(e, "url") != null);
                if (v != null && a != null)
                {
                    r.StreamUrl = Str(v, "url"); r.Protocol = Str(v, "protocol") ?? ""; r.Headers = ReadHeaders(v) ?? ReadHeaders(a);
                    r.AudioUrl = Str(a, "url"); r.AudioHeaders = ReadHeaders(a);
                    r.Ext = Str(v, "ext"); r.Vcodec = Str(v, "vcodec"); r.Acodec = Str(a, "acodec");
                    r.FormatId = Str(info, "format_id"); r.Height = Int(v, "height");
                    r.Filesize = Long(v, "filesize") + Long(a, "filesize"); r.FilesizeApprox = Long(v, "filesize_approx") + Long(a, "filesize_approx");
                    r.Resolution = Str(v, "resolution");
                    mergedSkip = true;
                }
            }

            if (!mergedSkip)
            {
                var formats = string.IsNullOrEmpty(url) && info.TryGetValue("formats", out var fobj) ? AsList(fobj) : null;
                if (formats != null)
                {
                    var cands = new List<(Dictionary<string, object> f, StreamInfo info, bool hasV, bool hasA)>();
                    foreach (var it in formats)
                    {
                        if (!(it is Dictionary<string, object> f)) continue;
                        string fu = Str(f, "url");
                        if (string.IsNullOrEmpty(fu)) continue;
                        string vc = Str(f, "vcodec"), ac = Str(f, "acodec");
                        bool hasV = !string.IsNullOrEmpty(vc) && vc != "none";
                        bool hasA = !string.IsNullOrEmpty(ac) && ac != "none";
                        cands.Add((f, MakeCand(f), hasV, hasA));
                    }
                    if (cands.Count == 0) throw new YtException(YtErrorKind.Unsupported, "Сервис не предоставил пригодный формат для воспроизведения.");
                    // 1) progressive (video+audio in one stream), H.264/MP4 preferred
                    var prog = cands.Where(c => c.hasV && c.hasA).ToList();
                    var bestProg = prog.OrderByDescending(c => IsAvc(c.info.Vcodec) && (c.info.Ext == "mp4")).ThenByDescending(c => c.info.Height).FirstOrDefault();
                    if (bestProg.info != null && (bestProg.info.Height >= 720 || !cands.Any(c => c.hasV && !c.hasA)))
                    {
                        CopyCand(r, bestProg.info);
                    }
                    else
                    {
                        // 2) split video + audio (mpv can mux them at playback)
                        var vOnly = cands.Where(c => c.hasV && !c.hasA).ToList();
                        var aOnly = cands.Where(c => c.hasA && !c.hasV).ToList();
                        if (vOnly.Count > 0 && aOnly.Count > 0)
                        {
                            int cap = 1080;
                            var bv = vOnly.OrderByDescending(c => Math.Min(c.info.Height, cap) == cap ? 1 : 0)
                                          .ThenByDescending(c => IsAvc(c.info.Vcodec) && c.info.Ext == "mp4")
                                          .ThenByDescending(c => c.info.Height)
                                          .ThenByDescending(c => c.info.Filesize).First();
                            var ba = aOnly.OrderByDescending(c => c.info.Language == "rus" && c.info.Height == 0 ? 0 : 0)
                                          .OrderByDescending(c => IsMp4a(c.info.Acodec) && c.info.Ext == "m4a")
                                          .ThenByDescending(c => c.info.Filesize).First();
                            CopyCand(r, bv.info);
                            r.AudioUrl = ba.info.StreamUrl;
                            r.AudioHeaders = ba.info.Headers;
                            r.Acodec = ba.info.Acodec;
                            r.Filesize = bv.info.Filesize + ba.info.Filesize; r.FilesizeApprox = bv.info.FilesizeApprox + ba.info.FilesizeApprox;
                        }
                        else if (bestProg.info != null) CopyCand(r, bestProg.info);
                        else
                        {
                            var any = cands.OrderByDescending(c => c.info.Height).First();
                            CopyCand(r, any.info);
                        }
                    }
                }
                else if (!string.IsNullOrEmpty(url))
                {
                    r.StreamUrl = url; r.Protocol = proto; r.Headers = ReadHeaders(info); r.Ext = Str(info, "ext");
                    r.Vcodec = Str(info, "vcodec"); r.Acodec = Str(info, "acodec"); r.Height = Int(info, "height");
                    r.Filesize = Long(info, "filesize"); r.FilesizeApprox = Long(info, "filesize_approx"); r.Resolution = Str(info, "resolution");
                }
                else throw new YtException(YtErrorKind.Unsupported, "Сервис не предоставил ссылку на поток.");
            }

            r.IsAudioOnly = IsNone(r.Vcodec) && !IsNone(r.Acodec);
            return r;
        }

        private static bool IsNone(string codec) => string.IsNullOrEmpty(codec) || codec == "none";
        private static bool IsAvc(string v) => !string.IsNullOrEmpty(v) && (v.StartsWith("avc1") || v.StartsWith("avc3"));
        private static bool IsMp4a(string a) => !string.IsNullOrEmpty(a) && (a.StartsWith("mp4a") || a == "aac");

        private static StreamInfo MakeCand(Dictionary<string, object> f) => new StreamInfo
        {
            StreamUrl = Str(f, "url"),
            Protocol = Str(f, "protocol") ?? "",
            Headers = ReadHeaders(f),
            Ext = Str(f, "ext"),
            Vcodec = Str(f, "vcodec"), Acodec = Str(f, "acodec"),
            FormatId = Str(f, "format_id"),
            Height = Int(f, "height"),
            Language = Str(f, "language") ?? "",
            Filesize = Long(f, "filesize"), FilesizeApprox = Long(f, "filesize_approx"),
            Resolution = Str(f, "resolution"),
        };

        private static void CopyCand(StreamInfo r, StreamInfo c)
        {
            r.StreamUrl = c.StreamUrl; r.Protocol = c.Protocol; r.Headers = c.Headers; r.Ext = c.Ext;
            r.Vcodec = c.Vcodec; r.Acodec = c.Acodec; r.FormatId = c.FormatId; r.Height = c.Height;
            r.Filesize = c.Filesize; r.FilesizeApprox = c.FilesizeApprox; r.Resolution = c.Resolution;
        }

        private static Dictionary<string, string> ReadHeaders(Dictionary<string, object> d)
        {
            if (!d.TryGetValue("http_headers", out var h) || !(h is Dictionary<string, object> hd)) return null;
            var res = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in hd) res[kv.Key] = Convert.ToString(kv.Value);
            return res;
        }

        private static string Str(Dictionary<string, object> d, string k) => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;
        private static int Int(Dictionary<string, object> d, string k) { if (d.TryGetValue(k, out var v) && v != null) { try { return Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture); } catch { } } return 0; }
        private static long Long(Dictionary<string, object> d, string k) { if (d.TryGetValue(k, out var v) && v != null) { try { return Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture); } catch { } } return 0; }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= max ? s : s.Substring(0, max) + "…";
        }

        private static string CleanLine(string s, int max = 300)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return s.Length <= max ? s : s.Substring(0, max - 1).TrimEnd() + "…";
        }

        private static YtException Classify(string stderr, string stdout, int exit)
        {
            string e = (stderr ?? "") + "\n" + (stdout ?? "");
            string oneLine = (stderr ?? "").Split('\n').Where(l => l.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase)).Select(l => l.Substring(6).Trim()).FirstOrDefault()
                             ?? (stderr ?? "").Trim().Split('\n').LastOrDefault() ?? "Неизвестная ошибка";
            oneLine = CleanLine(oneLine);
            string low = (e.Length > 200000 ? e.Substring(0, 200000) : e).ToLowerInvariant();
            YtErrorKind kind = YtErrorKind.Other;
            if (low.Contains("unsupported url")) kind = YtErrorKind.Unsupported;
            else if (low.Contains("is not a valid url") || low.Contains("no video formats found")) kind = YtErrorKind.Unsupported;
            else if (low.Contains("geo restrict") || low.Contains("not available in your country") || low.Contains("geo-restricted") || low.Contains("this video is not available in your region")) kind = YtErrorKind.GeoBlocked;
            else if (low.Contains("private video") || low.Contains("this video is private") || low.Contains("login required") || low.Contains("sign in to confirm")) kind = YtErrorKind.Private;
            else if (low.Contains("age") && (low.Contains("confirm") || low.Contains("restrict"))) kind = YtErrorKind.AgeRestricted;
            else if (low.Contains("live event") || low.Contains("starting soon") || low.Contains("premieres in")) kind = YtErrorKind.Live;
            else if (low.Contains("timed out") || low.Contains("getaddrinfo") || low.Contains("connection") || low.Contains("network") || low.Contains("unable to download webpage") || low.Contains("http error 5") || low.Contains("name or service not known")) kind = YtErrorKind.Network;
            else if (low.Contains("video unavailable") || low.Contains("has been removed") || low.Contains("is unavailable") || low.Contains("http error 404")) kind = YtErrorKind.Unsupported;
            return new YtException(kind, oneLine, Truncate(e, 8192));
        }

        /// <summary>Quotes a single argument using the Windows command-line rules (net48 has no ArgumentList).</summary>
        public static string QuoteArg(string arg)
        {
            if (arg == null) arg = "";
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"', '\n', '\v' }) < 0) return arg;
            var sb = new StringBuilder();
            sb.Append('"');
            int bs = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { bs++; continue; }
                if (c == '"')
                {
                    sb.Append('\\', bs * 2 + 1);
                    sb.Append('"');
                    bs = 0;
                    continue;
                }
                if (bs > 0) { sb.Append('\\', bs); bs = 0; }
                sb.Append(c);
            }
            if (bs > 0) sb.Append('\\', bs * 2);
            sb.Append('"');
            return sb.ToString();
        }

        public static string JoinArgs(IEnumerable<string> args)
        {
            var sb = new StringBuilder();
            foreach (var a in args)
            {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(QuoteArg(a));
            }
            return sb.ToString();
        }

        /// <summary>Kills a process together with its children. yt-dlp.exe is a PyInstaller one-file bundle:
        /// its bootloader spawns a second copy of itself that does the actual work, so Process.Kill() alone
        /// leaves the worker running (the download continues and the output file stays locked).</summary>
        private static void KillTree(Process p)
        {
            try
            {
                // Do not run taskkill on a PID that already exited (the PID may have been reused).
                if (p == null || p.HasExited) return;
                var psi = new ProcessStartInfo
                {
                    FileName = Path.Combine(Environment.SystemDirectory, "taskkill.exe"),
                    Arguments = "/PID " + p.Id + " /T /F",
                    UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true, RedirectStandardError = true
                };
                using (var k = Process.Start(psi))
                {
                    if (k != null)
                    {
                        k.BeginOutputReadLine(); k.BeginErrorReadLine();
                        k.WaitForExit(4000);
                    }
                }
            }
            catch { }
            try { if (p != null && !p.HasExited) p.Kill(); } catch { }
        }

        // Capture limits: a hostile/buggy tool must not be able to exhaust memory via unbounded output.
        private const int MaxStdoutChars = 4 * 1024 * 1024;
        private const int MaxStderrChars = 1024 * 1024;

        public static void RunProcess(string exe, IEnumerable<string> args, string workDir, CancellationToken ct, out string stdout, out string stderr, out int exit, Action<string> onProgress = null)
        {
            var psi = new ProcessStartInfo
            {
                FileName = exe, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = workDir ?? ExeDir,
                Arguments = JoinArgs(args)
            };
            var sbOut = new StringBuilder(); var sbErr = new StringBuilder();
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (sbOut) { if (sbOut.Length < MaxStdoutChars) sbOut.AppendLine(e.Data); } };
                p.ErrorDataReceived += (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (sbErr) { if (sbErr.Length < MaxStderrChars) sbErr.AppendLine(e.Data); }
                    if (onProgress != null && e.Data.StartsWith("[download]", StringComparison.OrdinalIgnoreCase) == false) onProgress(e.Data);
                };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                bool cancelled = false;
                while (!p.WaitForExit(150))
                {
                    if (ct.IsCancellationRequested)
                    {
                        cancelled = true;
                        KillTree(p);
                        break;
                    }
                }
                try { if (cancelled) p.WaitForExit(5000); else p.WaitForExit(); } catch { }
                exit = ct.IsCancellationRequested ? -1 : p.ExitCode;
            }
            lock (sbOut) stdout = sbOut.ToString();
            lock (sbErr) stderr = sbErr.ToString();
        }

        /// <summary>Downloads the resolved stream to the user's save folder (progress reported from yt-dlp stderr).</summary>
        public bool Download(string url, string quality, string cookiesBrowser, string outDir, string filenameTemplate, CancellationToken ct, Action<string> onProgress, out string error, out string outFile)
        {
            error = null; outFile = null;
            Directory.CreateDirectory(outDir);
            // Same URL normalisation as Extract: VK /live-… links redirect to badbrowser.php in yt-dlp.
            url = NormalizeExtractorUrl(url);
            var args = new List<string>
            {
                "--newline", "--no-color", "--no-playlist", "--no-call-home", "--progress", "--no-simulate", "--print", "after_move:filepath",
                "-P", outDir, "-o", filenameTemplate
            };
            if (!string.IsNullOrEmpty(FfmpegPath)) { args.Add("--ffmpeg-location"); args.Add(FfmpegPath); }
            if (!string.IsNullOrEmpty(cookiesBrowser)) { args.Add("--cookies-from-browser"); args.Add(cookiesBrowser); }
            string q = quality == "best" || quality == "auto" ? "best" : quality;
            // Prefer H.264/AAC MP4 (like the playback selector): on VK the generic "best" match is the
            // extra `url1080` https format with unknown codecs, which yt-dlp opens but never downloads
            // (0 bytes) while the HLS/DASH streams of the same video download fine.
            if (q == "best") { args.Add("-f"); args.Add("bv*[vcodec^=avc1]+ba[acodec^=mp4a]/bv*+ba/b"); }
            else
            {
                args.Add("-f");
                args.Add($"bv*[height<={q}][vcodec^=avc1]+ba[acodec^=mp4a]/b[height<={q}][vcodec^=avc1]/bv*[height<={q}]+ba/b[height<={q}]/b");
                args.Add("-S"); args.Add($"res:{q}");
            }
            args.Add("--");
            args.Add(url);
            string stdout, stderr; int exit;
            string lastLine = "";
            RunProcess(ToolPath, args, null, ct, out stdout, out stderr, out exit, line =>
            {
                // progress lines: [download]  12.3% of  ...
                if (line.StartsWith("[download]", StringComparison.OrdinalIgnoreCase))
                {
                    var m = Regex.Match(line, @"(\d+(?:\.\d+)?)%");
                    if (m.Success) onProgress?.Invoke("Загрузка " + m.Groups[1].Value + "%");
                }
                else if (line.StartsWith("[Merger]", StringComparison.OrdinalIgnoreCase) || line.StartsWith("[VideoRemuxer]", StringComparison.OrdinalIgnoreCase))
                {
                    onProgress?.Invoke("Склейка…");
                }
                else if (!line.StartsWith("[", StringComparison.OrdinalIgnoreCase)) lastLine = line;
            });
            if (ct.IsCancellationRequested) { error = "Отменено."; return false; }
            if (exit != 0) { var ex = Classify(stderr, stdout, exit); error = ex.Message; return false; }
            string path = stdout.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).LastOrDefault();
            if (path != null && File.Exists(path)) outFile = path;
            return true;
        }
    }
}
