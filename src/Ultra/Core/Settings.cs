using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Ultra.Core
{
    /// <summary>User preferences persisted atomically as JSON in %APPDATA%\Ultra\settings.json.</summary>
    internal sealed class Settings
    {
        public string Theme = "dark";          // dark | light
        public string Accent = "indigo";        // indigo | teal | amber | rose
        public string Style = "strofy";         // strofy = «Монохром» (default), ultra — accent colours
        public string Hwdec = "auto-safe";      // auto-safe | auto | no
        public double Volume = 100;
        public bool Muted;
        public double Speed = 1.0;
        public bool RememberPosition = true;
        public bool ResumePrompt = true;
        public bool AutoSubs = true;
        public bool SubBg = true;               // legacy (migrated into SubStyle)
        public string SubSize = "normal";       // small | normal | large | huge
        public string SubFont = "Segoe UI";     // one of SubFonts: Segoe UI | Arial | Verdana | Tahoma | Georgia | Consolas
        public string SubStyle = "background-box"; // background-box | outline | shadow | none
        public string SubColor = "white";       // white | warm | yellow | cyan | green
        public string SubPos = "bottom";        // bottom | center | top
        public double SubDelay = 0;             // subtitle delay in seconds (-10..10)
        public bool AutoQueueFolder = true;
        public bool LiteMode;
        public bool ShowClock = false;
        public bool NativeFrame = false;        // use system title bar
        public bool CompactAudio = false;
        public int WinX = int.MinValue, WinY = int.MinValue, WinW = 1280, WinH = 760;
        public bool WinMaximized;
        public string SaveDir = "";             // screenshots / downloads
        public string YtDlpAutoUpdate = "never"; // never | daily | weekly
        public string YtDlpLastCheck = "";
        public string LastUrl = "";
        public string LastFile = "";
        public string Quality = "auto";         // auto | 720 | 1080 | 1440 | 2160 | best
        public bool RegisterFiles = true;      // register Ultra as a candidate handler for media extensions
        public bool CloseToHome = true;        // first × returns to the home screen, the next one closes the app
        public bool MinimizeToTray = false;    // closing the window keeps Ultra running in the system tray
        public bool AutoPlayNext = true;       // when a file ends, continue with the next queued item
        public bool AspectLock = false;        // keep the window at the video's exact aspect ratio
        public bool AutoCheckUpdates = true;   // check GitHub Releases for a new Ultra version on launch
        public string UpdateLastCheck = "";     // UTC timestamp of the last update check
        public bool McpServer = false;          // local control channel (named pipe) for MCP clients (Multitool, OpenCode)
        public bool LogVolume = false;          // logarithmic volume taper (slider position & step keys)
        public bool TranscribeAutoClean = true; // purge transcription cache files older than 7 days
        public string TranscribeLang = "auto";  // "auto" or a TinyASR base language code (ru, en, …)
        public bool TranscribePara = true;      // split long transcripts into paragraphs (tinypar)
        public int OverlayOpacity = 90;         // video control bar opacity in % (20..100)
        public int SeekStepBack = 10;           // seek-back button / ← step in seconds (1..120)
        public int SeekStepFwd = 10;            // seek-forward button / → step in seconds (1..120)
        public bool AutoStart = false;          // launch Ultra with Windows (HKCU Run)
        public bool StartMinimized = false;     // start hidden in the tray (when no file/URL is passed)

        // Runtime-only
        [ScriptIgnore] public bool Portable;
        [ScriptIgnore] public string DataDir;

        public static Settings Current { get; private set; }

        public static string PortableRoot => Path.GetDirectoryName(typeof(Settings).Assembly.Location);

        public static bool IsPortable()
        {
            try
            {
                string marker = Path.Combine(PortableRoot, "portable.txt");
                string dataCandidate = Path.Combine(PortableRoot, "data");
                return File.Exists(marker) || (Directory.Exists(dataCandidate) && !Directory.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ultra")));
            }
            catch { return false; }
        }

        public static string ResolveDataDir()
        {
            // Explicit data directory override (isolated test profile / portable setups).
            string envDir = Environment.GetEnvironmentVariable("ULTRA_DATA_DIR");
            if (!string.IsNullOrEmpty(envDir)) { try { Directory.CreateDirectory(envDir); return envDir; } catch { } }
            if (IsPortable())
            {
                string d = Path.Combine(PortableRoot, "data");
                Directory.CreateDirectory(d);
                return d;
            }
            string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ultra");
            try { Directory.CreateDirectory(appData); return appData; }
            catch
            {
                string local = Path.Combine(PortableRoot, "data");
                Directory.CreateDirectory(local);
                return local;
            }
        }

        private const int MaxSettingsBytes = 1024 * 1024;
        private const int MaxJsonChars = 1024 * 1024;

        public static Settings Load()
        {
            string dir = ResolveDataDir();
            var s = new Settings { DataDir = dir };
            try
            {
                string file = Path.Combine(dir, "settings.json");
                if (File.Exists(file))
                {
                    var fi = new FileInfo(file);
                    if (fi.Length > 0 && fi.Length <= MaxSettingsBytes)
                    {
                        var ser = new JavaScriptSerializer { MaxJsonLength = MaxJsonChars };
                        var dict = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                        if (dict != null) Apply(s, dict);
                    }
                }
            }
            catch (Exception ex) { LogError("settings load failed", ex, dir); /* corrupted settings → defaults */ }
            s.DataDir = dir;
            Current = s;
            return s;
        }

        internal static void LogError(string what, Exception ex, string dir = null)
        {
            try
            {
                if (string.IsNullOrEmpty(dir))
                    dir = Current != null && !string.IsNullOrEmpty(Current.DataDir) ? Current.DataDir : ResolveDataDir();
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "settings-error.log"),
                    $"[{DateTime.Now:O}] {what}: {ex?.Message}{Environment.NewLine}", Encoding.UTF8);
            }
            catch { }
        }

        private static bool? BoolVal(object v)
        {
            if (v == null) return null;
            if (v is bool b) return b;
            if (v is string s) return s == "true" || s == "1";
            try { return Convert.ToBoolean(v); } catch { return null; }
        }

        private static double? DblVal(object v)
        {
            if (v == null) return null;
            try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
        }

        public static readonly string[] SubFonts = { "Segoe UI", "Arial", "Verdana", "Tahoma", "Georgia", "Consolas" };

        private static bool ValidSubFont(string font)
        {
            if (string.IsNullOrEmpty(font)) return false;
            foreach (var f in SubFonts) if (f == font) return true;
            return false;
        }

        private static int? IntVal(object v)
        {
            if (v == null) return null;
            try { return Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture); } catch { return null; }
        }

        private static void Apply(Settings s, Dictionary<string, object> d)
        {
            object v;
            if (d.TryGetValue("Theme", out v) && (string)v == "light") s.Theme = "light";
            if (d.TryGetValue("Accent", out v) && v != null && (v as string) is string a && (a == "indigo" || a == "teal" || a == "amber" || a == "rose")) s.Accent = a;
            if (d.TryGetValue("Style", out v) && (v as string) is string st && (st == "ultra" || st == "strofy")) s.Style = st;
            if (d.TryGetValue("Hwdec", out v) && (v as string) is string hw && (hw == "auto-safe" || hw == "auto" || hw == "no")) s.Hwdec = hw;
            if (d.TryGetValue("Volume", out v) && DblVal(v) is double vol) s.Volume = Math.Max(0, Math.Min(130, vol));
            if (d.TryGetValue("Muted", out v) && BoolVal(v) is bool m) s.Muted = m;
            if (d.TryGetValue("Speed", out v) && DblVal(v) is double sp && sp >= 0.25 && sp <= 4) s.Speed = sp;
            if (d.TryGetValue("RememberPosition", out v) && BoolVal(v) is bool rp) s.RememberPosition = rp;
            if (d.TryGetValue("ResumePrompt", out v) && BoolVal(v) is bool rs) s.ResumePrompt = rs;
            if (d.TryGetValue("AutoSubs", out v) && BoolVal(v) is bool asb) s.AutoSubs = asb;
            if (d.TryGetValue("SubBg", out v) && BoolVal(v) is bool sb) s.SubBg = sb;
            if (d.TryGetValue("SubSize", out v) && (v as string) is string ss && (ss == "small" || ss == "normal" || ss == "large" || ss == "huge")) s.SubSize = ss;
            if (d.TryGetValue("SubFont", out v) && v is string sf && ValidSubFont(sf)) s.SubFont = sf;
            if (d.TryGetValue("SubStyle", out v) && v is string sst && (sst == "background-box" || sst == "outline" || sst == "shadow" || sst == "none")) s.SubStyle = sst;
            else if (d.TryGetValue("SubBg", out v) && BoolVal(v) is bool sbLegacy) s.SubStyle = sbLegacy ? "background-box" : "outline";
            if (d.TryGetValue("SubColor", out v) && v is string scl && (scl == "white" || scl == "warm" || scl == "yellow" || scl == "cyan" || scl == "green")) s.SubColor = scl;
            if (d.TryGetValue("SubPos", out v) && v is string sps && (sps == "bottom" || sps == "center" || sps == "top")) s.SubPos = sps;
            if (d.TryGetValue("SubDelay", out v) && DblVal(v) is double sdl) s.SubDelay = Math.Max(-10, Math.Min(10, Math.Round(sdl, 1)));
            if (d.TryGetValue("AutoQueueFolder", out v) && BoolVal(v) is bool aq) s.AutoQueueFolder = aq;
            if (d.TryGetValue("LiteMode", out v) && BoolVal(v) is bool lm) s.LiteMode = lm;
            if (d.TryGetValue("ShowClock", out v) && BoolVal(v) is bool sc) s.ShowClock = sc;
            if (d.TryGetValue("NativeFrame", out v) && BoolVal(v) is bool nf) s.NativeFrame = nf;
            if (d.TryGetValue("CompactAudio", out v) && BoolVal(v) is bool ca) s.CompactAudio = ca;
            if (d.TryGetValue("WinX", out v) && IntVal(v) is int wx) s.WinX = wx;
            if (d.TryGetValue("WinY", out v) && IntVal(v) is int wy) s.WinY = wy;
            if (d.TryGetValue("WinW", out v) && IntVal(v) is int ww && ww >= 320) s.WinW = ww;
            if (d.TryGetValue("WinH", out v) && IntVal(v) is int wh && wh >= 220) s.WinH = wh;
            if (d.TryGetValue("WinMaximized", out v) && BoolVal(v) is bool wm) s.WinMaximized = wm;
            if (d.TryGetValue("SaveDir", out v) && v is string sd) s.SaveDir = sd;
            if (d.TryGetValue("YtDlpAutoUpdate", out v) && (v as string) is string yu && (yu == "never" || yu == "daily" || yu == "weekly")) s.YtDlpAutoUpdate = yu;
            if (d.TryGetValue("YtDlpLastCheck", out v) && v is string yl) s.YtDlpLastCheck = yl;
            if (d.TryGetValue("LastUrl", out v) && v is string lu) s.LastUrl = lu;
            if (d.TryGetValue("LastFile", out v) && v is string lf) s.LastFile = lf;
            if (d.TryGetValue("Quality", out v) && (v as string) is string q && (q == "auto" || q == "720" || q == "1080" || q == "1440" || q == "2160" || q == "best")) s.Quality = q;
            if (d.TryGetValue("RegisterFiles", out v) && BoolVal(v) is bool rf) s.RegisterFiles = rf;
            if (d.TryGetValue("CloseToHome", out v) && BoolVal(v) is bool cth) s.CloseToHome = cth;
            if (d.TryGetValue("MinimizeToTray", out v) && BoolVal(v) is bool mtt) s.MinimizeToTray = mtt;
            if (d.TryGetValue("AutoPlayNext", out v) && BoolVal(v) is bool apn) s.AutoPlayNext = apn;
            if (d.TryGetValue("AspectLock", out v) && BoolVal(v) is bool asp) s.AspectLock = asp;
            if (d.TryGetValue("AutoCheckUpdates", out v) && BoolVal(v) is bool acu) s.AutoCheckUpdates = acu;
            if (d.TryGetValue("UpdateLastCheck", out v) && v is string ulc) s.UpdateLastCheck = ulc;
            if (d.TryGetValue("McpServer", out v) && BoolVal(v) is bool mcp) s.McpServer = mcp;
            if (d.TryGetValue("LogVolume", out v) && BoolVal(v) is bool lv) s.LogVolume = lv;
            if (d.TryGetValue("TranscribeAutoClean", out v) && BoolVal(v) is bool tac) s.TranscribeAutoClean = tac;
            if (d.TryGetValue("TranscribeLang", out v) && (v as string) is string tl && tl.Length > 0 && tl.Length <= 16) s.TranscribeLang = tl;
            if (d.TryGetValue("TranscribePara", out v) && BoolVal(v) is bool tp) s.TranscribePara = tp;
            if (d.TryGetValue("OverlayOpacity", out v) && IntVal(v) is int oo) s.OverlayOpacity = Math.Max(20, Math.Min(100, oo));
            if (d.TryGetValue("SeekStepBack", out v) && IntVal(v) is int sbk) s.SeekStepBack = Math.Max(1, Math.Min(120, sbk));
            if (d.TryGetValue("SeekStepFwd", out v) && IntVal(v) is int sfw) s.SeekStepFwd = Math.Max(1, Math.Min(120, sfw));
            if (d.TryGetValue("AutoStart", out v) && BoolVal(v) is bool ast) s.AutoStart = ast;
            if (d.TryGetValue("StartMinimized", out v) && BoolVal(v) is bool stm) s.StartMinimized = stm;
        }

        public string SettingsPath => Path.Combine(DataDir, "settings.json");

        public void Save()
        {
            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = MaxJsonChars };
                // Serialize manually to keep PascalCase & avoid ignoring runtime fields
                var d = new Dictionary<string, object>
                {
                    ["Theme"] = Theme, ["Accent"] = Accent, ["Style"] = Style, ["Hwdec"] = Hwdec, ["Volume"] = Volume, ["Muted"] = Muted,
                    ["Speed"] = Speed, ["RememberPosition"] = RememberPosition, ["ResumePrompt"] = ResumePrompt, ["AutoSubs"] = AutoSubs,
                    ["SubBg"] = SubStyle == "background-box", ["SubSize"] = SubSize, ["SubFont"] = SubFont, ["SubStyle"] = SubStyle, ["SubColor"] = SubColor,
                    ["SubPos"] = SubPos, ["SubDelay"] = SubDelay, ["AutoQueueFolder"] = AutoQueueFolder, ["LiteMode"] = LiteMode,
                    ["ShowClock"] = ShowClock, ["NativeFrame"] = NativeFrame, ["CompactAudio"] = CompactAudio,
                    ["WinX"] = WinX, ["WinY"] = WinY, ["WinW"] = WinW, ["WinH"] = WinH, ["WinMaximized"] = WinMaximized,
                    ["SaveDir"] = SaveDir, ["YtDlpAutoUpdate"] = YtDlpAutoUpdate, ["YtDlpLastCheck"] = YtDlpLastCheck,
                    ["LastUrl"] = LastUrl, ["LastFile"] = LastFile, ["Quality"] = Quality,
                    ["RegisterFiles"] = RegisterFiles, ["CloseToHome"] = CloseToHome, ["MinimizeToTray"] = MinimizeToTray,
                    ["AutoPlayNext"] = AutoPlayNext, ["AspectLock"] = AspectLock, ["AutoCheckUpdates"] = AutoCheckUpdates, ["UpdateLastCheck"] = UpdateLastCheck,
                    ["McpServer"] = McpServer, ["LogVolume"] = LogVolume,
                    ["TranscribeAutoClean"] = TranscribeAutoClean, ["TranscribeLang"] = TranscribeLang, ["TranscribePara"] = TranscribePara,
                    ["OverlayOpacity"] = OverlayOpacity, ["SeekStepBack"] = SeekStepBack, ["SeekStepFwd"] = SeekStepFwd,
                    ["AutoStart"] = AutoStart, ["StartMinimized"] = StartMinimized,
                };
                AtomicWrite(SettingsPath, ser.Serialize(d));
            }
            catch (Exception ex) { LogError("settings save failed", ex); }
        }

        public void ResetDefaults()
        {
            var def = new Settings();
            Theme = def.Theme; Accent = def.Accent; Style = def.Style; Hwdec = def.Hwdec; Volume = def.Volume; Muted = def.Muted; Speed = def.Speed;
            RememberPosition = def.RememberPosition; ResumePrompt = def.ResumePrompt; AutoSubs = def.AutoSubs; SubBg = def.SubBg;
            SubSize = def.SubSize; SubFont = def.SubFont; SubStyle = def.SubStyle; SubColor = def.SubColor; SubPos = def.SubPos; SubDelay = def.SubDelay;
            AutoQueueFolder = def.AutoQueueFolder; LiteMode = def.LiteMode; ShowClock = def.ShowClock;
            NativeFrame = def.NativeFrame; CompactAudio = def.CompactAudio; SaveDir = def.SaveDir; YtDlpAutoUpdate = def.YtDlpAutoUpdate;
            Quality = def.Quality;
            RegisterFiles = def.RegisterFiles;
            CloseToHome = def.CloseToHome;
            MinimizeToTray = def.MinimizeToTray;
            AutoPlayNext = def.AutoPlayNext;
            AspectLock = def.AspectLock;
            AutoCheckUpdates = def.AutoCheckUpdates;
            McpServer = def.McpServer;
            LogVolume = def.LogVolume;
            TranscribeAutoClean = def.TranscribeAutoClean;
            TranscribeLang = def.TranscribeLang;
            TranscribePara = def.TranscribePara;
            OverlayOpacity = def.OverlayOpacity;
            SeekStepBack = def.SeekStepBack;
            SeekStepFwd = def.SeekStepFwd;
            AutoStart = def.AutoStart;
            StartMinimized = def.StartMinimized;
        }

        /// <summary>Application version as shown in UI (single source of truth).</summary>
        public static string AppVersion
        {
            get
            {
                try
                {
                    var v = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                    return v != null ? $"{v.Major}.{v.Minor}.{v.Build}" : "1.0.0";
                }
                catch { return "1.0.0"; }
            }
        }

        /// <summary>Write to a unique temp file and replace atomically so a crash never corrupts data
        /// and concurrent writers cannot clobber each other's temp file.</summary>
        public static void AtomicWrite(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, content, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null, true); return; }
                    catch
                    {
                        // Replace can fail on some file systems / filters; overwrite in place instead
                        // (do not delete the old file first, so a failure keeps the previous settings).
                        File.Copy(tmp, path, true);
                    }
                }
                else File.Move(tmp, path);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
    }
}
