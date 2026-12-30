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
        public bool SubBg = true;
        public string SubSize = "normal";       // small | normal | large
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
        public bool McpServer = true;           // local control channel (named pipe) for MCP clients (Multitool, OpenCode)
        public bool LogVolume = false;          // logarithmic volume taper (slider position & step keys)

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

        public static Settings Load()
        {
            string dir = ResolveDataDir();
            var s = new Settings { DataDir = dir };
            try
            {
                string file = Path.Combine(dir, "settings.json");
                if (File.Exists(file))
                {
                    var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    var dict = ser.Deserialize<Dictionary<string, object>>(File.ReadAllText(file, Encoding.UTF8));
                    if (dict != null) Apply(s, dict);
                }
            }
            catch { /* corrupted settings → defaults */ }
            s.DataDir = dir;
            Current = s;
            return s;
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
            if (d.TryGetValue("SubSize", out v) && (v as string) is string ss && (ss == "small" || ss == "normal" || ss == "large")) s.SubSize = ss;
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
        }

        public string SettingsPath => Path.Combine(DataDir, "settings.json");

        public void Save()
        {
            try
            {
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                var sb = new StringBuilder();
                // Serialize manually to keep PascalCase & avoid ignoring runtime fields
                var d = new Dictionary<string, object>
                {
                    ["Theme"] = Theme, ["Accent"] = Accent, ["Style"] = Style, ["Hwdec"] = Hwdec, ["Volume"] = Volume, ["Muted"] = Muted,
                    ["Speed"] = Speed, ["RememberPosition"] = RememberPosition, ["ResumePrompt"] = ResumePrompt, ["AutoSubs"] = AutoSubs,
                    ["SubBg"] = SubBg, ["SubSize"] = SubSize, ["AutoQueueFolder"] = AutoQueueFolder, ["LiteMode"] = LiteMode,
                    ["ShowClock"] = ShowClock, ["NativeFrame"] = NativeFrame, ["CompactAudio"] = CompactAudio,
                    ["WinX"] = WinX, ["WinY"] = WinY, ["WinW"] = WinW, ["WinH"] = WinH, ["WinMaximized"] = WinMaximized,
                    ["SaveDir"] = SaveDir, ["YtDlpAutoUpdate"] = YtDlpAutoUpdate, ["YtDlpLastCheck"] = YtDlpLastCheck,
                    ["LastUrl"] = LastUrl, ["LastFile"] = LastFile, ["Quality"] = Quality,
                    ["RegisterFiles"] = RegisterFiles, ["CloseToHome"] = CloseToHome, ["MinimizeToTray"] = MinimizeToTray,
                    ["AutoPlayNext"] = AutoPlayNext, ["AspectLock"] = AspectLock, ["AutoCheckUpdates"] = AutoCheckUpdates, ["UpdateLastCheck"] = UpdateLastCheck,
                    ["McpServer"] = McpServer, ["LogVolume"] = LogVolume,
                };
                AtomicWrite(SettingsPath, ser.Serialize(d));
            }
            catch { }
        }

        public void ResetDefaults()
        {
            var def = new Settings();
            Theme = def.Theme; Accent = def.Accent; Style = def.Style; Hwdec = def.Hwdec; Volume = def.Volume; Muted = def.Muted; Speed = def.Speed;
            RememberPosition = def.RememberPosition; ResumePrompt = def.ResumePrompt; AutoSubs = def.AutoSubs; SubBg = def.SubBg;
            SubSize = def.SubSize; AutoQueueFolder = def.AutoQueueFolder; LiteMode = def.LiteMode; ShowClock = def.ShowClock;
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

        /// <summary>Write to a temp file and replace atomically so a crash never corrupts data.</summary>
        public static void AtomicWrite(string path, string content)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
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
        }
    }
}
