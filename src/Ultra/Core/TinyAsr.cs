using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Ultra.Core
{
    /// <summary>One word (or a newline marker) produced by TinyASR with timestamps in seconds.</summary>
    internal sealed class TranscribeWord
    {
        public string Text = "";
        public double Start, End;
        public bool Join;
    }

    /// <summary>A subtitle cue built from the recognized words.</summary>
    internal sealed class TranscribeSegment
    {
        public double Start, End;
        public string Text = "";
    }

    internal sealed class TranscribeModelInfo
    {
        public string[] Languages;     // language codes from the model catalog (empty for helpers)
        public string Base = "";       // base language of the first code, or helper id ("vad" | "lid" | "para")
        public string FileName = "";   // local name after unpacking
        public string Url = "";
        public string Title = "";      // human readable name shown during download
        public long ApproxBytes;       // compressed download size (for hints)
        public bool IsHelper;
    }

    internal sealed class TranscribeLanguage
    {
        public string Code = "";       // the code passed to tinyasr (default variant of the language)
        public string Base = "";       // base language code (e.g. "uz")
        public string Name = "";       // Russian display name
        public TranscribeModelInfo Model;
    }

    internal sealed class TranscribeProgress
    {
        public string Stage = "";
        public string Detail = "";
        public int Percent = -1;       // -1 while indeterminate
        public string PreviewText = ""; // tail of the text recognized so far (for live display)
        public int Words;              // words recognized so far
        public List<TranscribeWord> WordList; // immutable snapshot of recognized words (null when unchanged)
    }

    internal sealed class TranscribeResult
    {
        public string SourcePath = "";
        public string SourceBase = "";  // file name without extension
        public string Language = "";
        public string LanguageName = "";
        public bool AutoDetected;
        public List<TranscribeSegment> Segments = new List<TranscribeSegment>();
        public string PlainText = "";
        public string SrtPath = "";
        public string TxtPath = "";
        public double AudioDuration;
        public int WordCount;
        public TimeSpan Elapsed;
    }

    /// <summary>
    /// TinyASR (libtinyasr v10, Apache-2.0) integration: model catalog + download/unpack, language detection,
    /// audio extraction via headless libmpv (16 kHz mono float WAV) and file transcription with SRT/TXT output
    /// cached under %APPDATA%\Ultra\Transcribe\cache.
    /// </summary>
    internal static class TinyAsr
    {
        public const uint RequiredApi = 10;
        public const string ModelHost = "https://huggingface.co/TelegramMessenger/TinyASR/resolve/main/models/";
        public const int CacheTtlDays = 90;
        private const int SampleRate = 16000;
        private const double DetectSeconds = 30;      // tinylid looks at the first 30 s of speech

        // ================= Native interop =================
        private const string Dll = "tinyasr.dll";

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern uint tinyasr_version();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinyasr_load_file([MarshalAs(UnmanagedType.LPUTF8Str)] string asrPath, [MarshalAs(UnmanagedType.LPUTF8Str)] string vadPath, IntPtr err, UIntPtr errLen);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int tinyasr_set_para_file(IntPtr m, [MarshalAs(UnmanagedType.LPUTF8Str)] string paraPath, IntPtr err, UIntPtr errLen);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_free(IntPtr m);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_set_threads(IntPtr m, uint threads);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinyasr_file_new(IntPtr m, [MarshalAs(UnmanagedType.LPUTF8Str)] string lang, uint beam, IntPtr err, UIntPtr errLen);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_file_push(IntPtr f, float[] pcm, UIntPtr n);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_file_finish(IntPtr f);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinyasr_file_next(IntPtr f);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern float tinyasr_file_progress(IntPtr f);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern float tinyasr_file_position(IntPtr f);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void tinyasr_file_free(IntPtr f);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr tinylid_load(byte[] model, UIntPtr len);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void tinylid_free(IntPtr m);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int tinylid_set_vad(IntPtr m, byte[] vad, UIntPtr len);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int tinylid_detect(IntPtr m, float[] audio, UIntPtr n, [MarshalAs(UnmanagedType.LPUTF8Str)] string candidates, IntPtr langOut, UIntPtr langLen, out float prob);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void tinylid_set_threads(IntPtr m, uint threads);

        private static readonly object Sync = new object();
        private static bool _versionChecked;
        private static int _version;
        private static int _cores;
        private static List<TranscribeLanguage> _languages;
        private static string _candidates;
        private static readonly Dictionary<string, string> DisplayNames = BuildDisplayNames();

        /// <summary>API version reported by tinyasr.dll, or 0 when the library cannot be loaded.</summary>
        public static int Version
        {
            get
            {
                lock (Sync)
                {
                    if (_versionChecked) return _version;
                    _versionChecked = true;
                    try { _version = (int)tinyasr_version(); }
                    catch { _version = 0; }
                    return _version;
                }
            }
        }

        public static bool IsAvailable => Version == (int)RequiredApi;

        /// <summary>Physical cores of the machine: the number of threads tinyasr is tuned for.</summary>
        public static int FastCores
        {
            get
            {
                if (_cores > 0) return _cores;
                int n = 0;
                try
                {
                    uint len = 0;
                    GetLogicalProcessorInformation(IntPtr.Zero, ref len);
                    if (len > 0)
                    {
                        IntPtr buf = Marshal.AllocHGlobal((int)len);
                        try
                        {
                            if (GetLogicalProcessorInformation(buf, ref len))
                            {
                                int size = Marshal.SizeOf(typeof(ProcessorRelationship));
                                for (int off = 0; off + size <= (int)len; off += size)
                                {
                                    var rel = (ProcessorRelationship)Marshal.PtrToStructure(IntPtr.Add(buf, off), typeof(ProcessorRelationship));
                                    if (rel.Relationship == 0) n++; // RelationProcessorCore
                                }
                            }
                        }
                        finally { Marshal.FreeHGlobal(buf); }
                    }
                }
                catch { n = 0; }
                if (n <= 0) n = Math.Max(1, Environment.ProcessorCount / 2);
                _cores = Math.Max(1, Math.Min(8, n));
                return _cores;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ProcessorRelationship
        {
            public UIntPtr ProcessorMask;
            public int Relationship;
            public long Flags;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint returnLength);

        private static IntPtr AllocErr()
        {
            IntPtr p = Marshal.AllocHGlobal(1024);
            for (int i = 0; i < 1024; i++) Marshal.WriteByte(p, i, 0);
            return p;
        }

        private static string ErrText(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int len = 0;
            while (len < 1024 && Marshal.ReadByte(p, len) != 0) len++;
            if (len == 0) return "";
            var b = new byte[len];
            Marshal.Copy(p, b, 0, len);
            return Encoding.UTF8.GetString(b);
        }

        private static string Utf8Z(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int len = 0;
            while (Marshal.ReadByte(p, len) != 0) len++;
            if (len == 0) return "";
            var b = new byte[len];
            Marshal.Copy(p, b, 0, len);
            return Encoding.UTF8.GetString(b);
        }

        // ================= Paths =================
        public static string RootDir => Path.Combine(Settings.Current.DataDir, "Transcribe");
        public static string ModelsDir => Path.Combine(RootDir, "models");
        public static string CacheDir => Path.Combine(RootDir, "cache");
        public static string ModelPath(string fileName) => Path.Combine(ModelsDir, fileName);

        /// <summary>Models shipped with the installer next to Ultra.exe (en-ru-uk speech model + VAD/LID/para helpers).</summary>
        public static string BundledModelsDir
        {
            get
            {
                try { return Path.Combine(Settings.PortableRoot ?? "", "models"); }
                catch { return "models"; }
            }
        }

        private const string BundledSpeechModel = "en-ru-uk.tzf";

        private static bool BundledModelExists(string fileName)
        {
            try
            {
                var fi = new FileInfo(Path.Combine(BundledModelsDir, fileName));
                return fi.Exists && fi.Length > 1024;
            }
            catch { return false; }
        }

        private static bool IsBundledPath(string path)
        {
            try
            {
                return string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(BundledModelsDir), StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        // ================= Model catalog (models.json, API v10) =================
        private static readonly TranscribeModelInfo VadModel = new TranscribeModelInfo { Base = "vad", FileName = "silero_vad.onnx", Title = "Silero VAD", IsHelper = true, ApproxBytes = 1936861 };
        private static readonly TranscribeModelInfo LidModel = new TranscribeModelInfo { Base = "lid", FileName = "tinylid.bin", Title = "Определитель языка", IsHelper = true, ApproxBytes = 3877996 };
        private static readonly TranscribeModelInfo ParaModel = new TranscribeModelInfo { Base = "para", FileName = "tinypar.tpar", Title = "Разбивка на абзацы", IsHelper = true, ApproxBytes = 714826 };

        // Compressed size of each speech model on Hugging Face (bytes), used for the download hint.
        private static readonly Dictionary<string, long> SpeechSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase)
        {
            ["en-ru-uk.tzf"] = 33400935, ["en-es-it-pt.tzf"] = 32201841, ["fr-de.tzf"] = 32274593,
            ["pl-cs-sk.tzf"] = 31813763, ["nl-sv-no-da-is-af.tzf"] = 38278216, ["ro-sq.tzf"] = 36809390,
            ["hu-fi-et.tzf"] = 37774766, ["el.tzf"] = 35845004, ["bg-sr-hr-bs-sl-mk.tzf"] = 36792910,
            ["be.tzf"] = 36771925, ["lt-lv.tzf"] = 36807639, ["hi-mr-ur.tzf"] = 31845582,
            ["bn.tzf"] = 35834382, ["gu-bn-pa-si-or-as.tzf"] = 38290793, ["ta-te-kn-ml.tzf"] = 38749394,
            ["zh.tzf"] = 37248428, ["ja.tzf"] = 38764152, ["yue.tzf"] = 39728127, ["ko.tzf"] = 37771646,
            ["ar.tzf"] = 31288180, ["fa.tzf"] = 35815690, ["am.tzf"] = 36730123, ["ku.tzf"] = 36787158,
            ["he.tzf"] = 37799563, ["id-ms.tzf"] = 31307736, ["vi.tzf"] = 36794068, ["th-lo.tzf"] = 36804870,
            ["my.tzf"] = 35838550, ["en-km.tzf"] = 30127841, ["tr-az.tzf"] = 31313496,
            ["uz.tzf"] = 34192838, ["kk-ky.tzf"] = 37766858, ["tg.tzf"] = 36742394, ["tk.tzf"] = 36778359,
            ["mn.tzf"] = 36715471, ["tt-ba.tzf"] = 37754681, ["ka-hy.tzf"] = 36813389,
        };

        private static readonly TranscribeModelInfo[] SpeechModels = BuildSpeechModels(
            "en,ru,uk=en-ru-uk.tzf",
            "es,it,pt=en-es-it-pt.tzf",
            "fr,de=fr-de.tzf",
            "pl,cs,sk=pl-cs-sk.tzf",
            "nl,sv,no-Bokmal,no-Nynorsk,da,is,af=nl-sv-no-da-is-af.tzf",
            "ro,sq=ro-sq.tzf",
            "hu,fi,et=hu-fi-et.tzf",
            "el=el.tzf",
            "bg,sr,sr-Latn,hr,bs,sl,mk=bg-sr-hr-bs-sl-mk.tzf",
            "be=be.tzf",
            "lt,lv=lt-lv.tzf",
            "hi,hi-Deva,mr,mr-Deva,ur=hi-mr-ur.tzf",
            "bn=bn.tzf",
            "gu,pa,si,or,as=gu-bn-pa-si-or-as.tzf",
            "ta,te,kn,ml=ta-te-kn-ml.tzf",
            "zh-Hans,zh-Hant=zh.tzf",
            "ja,ja-Hira,ja-Kana=ja.tzf",
            "yue=yue.tzf",
            "ko=ko.tzf",
            "ar,ar-EG,ar-Levantine,ar-Gulf,ar-IQ,ar-MA,ar-DZ,ar-TN,ar-LY,ar-SD,ar-YE,ar-MR=ar.tzf",
            "fa=fa.tzf",
            "am=am.tzf",
            "ku-Kurmanji,ku-Sorani=ku.tzf",
            "he=he.tzf",
            "id,ms=id-ms.tzf",
            "vi=vi.tzf",
            "th,lo=th-lo.tzf",
            "my=my.tzf",
            "km=en-km.tzf",
            "tr,az=tr-az.tzf",
            "uz-Latn,uz-Latin-Russian,uz-Cyrl=uz.tzf",
            "kk,ky=kk-ky.tzf",
            "tg=tg.tzf",
            "tk=tk.tzf",
            "mn=mn.tzf",
            "tt,ba=tt-ba.tzf",
            "ka,hy=ka-hy.tzf");

        private static TranscribeModelInfo[] BuildSpeechModels(params string[] defs)
        {
            var list = new TranscribeModelInfo[defs.Length];
            for (int i = 0; i < defs.Length; i++)
            {
                int eq = defs[i].IndexOf('=');
                string langs = defs[i].Substring(0, eq);
                string file = defs[i].Substring(eq + 1);
                var codes = langs.Split(',');
                string baseCode = BaseOf(codes[0]);
                list[i] = new TranscribeModelInfo
                {
                    Languages = codes,
                    Base = baseCode,
                    FileName = file,
                    Url = ModelHost + file + ".gz",
                    Title = "модель «" + NameOf(baseCode) + "»",
                    ApproxBytes = SpeechSizes.TryGetValue(file, out var sz) ? sz : 33000000
                };
            }
            return list;
        }

        static TinyAsr()
        {
            VadModel.Url = ModelHost + VadModel.FileName + ".gz";
            LidModel.Url = ModelHost + LidModel.FileName + ".gz";
            ParaModel.Url = ModelHost + ParaModel.FileName + ".gz";
        }

        private static string BaseOf(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            int i = code.IndexOfAny(new[] { '-', '_' });
            return (i > 0 ? code.Substring(0, i) : code).ToLowerInvariant();
        }

        private static string NameOf(string baseCode)
        {
            string name;
            if (DisplayNames.TryGetValue(baseCode, out name)) return name;
            try
            {
                var ci = CultureInfo.GetCultureInfo(baseCode);
                if (!string.IsNullOrEmpty(ci.DisplayName) && ci.DisplayName != baseCode) return char.ToUpperInvariant(ci.DisplayName[0]) + ci.DisplayName.Substring(1);
            }
            catch { }
            return baseCode.ToUpperInvariant();
        }

        private static Dictionary<string, string> BuildDisplayNames()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            d["af"] = "Африкаанс"; d["am"] = "Амхарский"; d["ar"] = "Арабский"; d["as"] = "Ассамский";
            d["az"] = "Азербайджанский"; d["ba"] = "Башкирский"; d["be"] = "Белорусский"; d["bg"] = "Болгарский";
            d["bn"] = "Бенгальский"; d["bs"] = "Боснийский"; d["cs"] = "Чешский"; d["da"] = "Датский";
            d["de"] = "Немецкий"; d["el"] = "Греческий"; d["en"] = "Английский"; d["es"] = "Испанский";
            d["et"] = "Эстонский"; d["fa"] = "Персидский"; d["fi"] = "Финский"; d["fr"] = "Французский";
            d["gu"] = "Гуджарати"; d["he"] = "Иврит"; d["hi"] = "Хинди"; d["hr"] = "Хорватский";
            d["hu"] = "Венгерский"; d["hy"] = "Армянский"; d["id"] = "Индонезийский"; d["is"] = "Исландский";
            d["it"] = "Итальянский"; d["ja"] = "Японский"; d["ka"] = "Грузинский"; d["kk"] = "Казахский";
            d["km"] = "Кхмерский"; d["kn"] = "Каннада"; d["ko"] = "Корейский"; d["ku"] = "Курдский";
            d["ky"] = "Киргизский"; d["lo"] = "Лаосский"; d["lt"] = "Литовский"; d["lv"] = "Латышский";
            d["mk"] = "Македонский"; d["ml"] = "Малаялам"; d["mn"] = "Монгольский"; d["mr"] = "Маратхи";
            d["ms"] = "Малайский"; d["my"] = "Бирманский"; d["nl"] = "Нидерландский"; d["no"] = "Норвежский";
            d["or"] = "Ория"; d["pa"] = "Панджаби"; d["pl"] = "Польский"; d["pt"] = "Португальский";
            d["ro"] = "Румынский"; d["ru"] = "Русский"; d["si"] = "Сингальский"; d["sk"] = "Словацкий";
            d["sl"] = "Словенский"; d["sq"] = "Албанский"; d["sr"] = "Сербский"; d["sv"] = "Шведский";
            d["ta"] = "Тамильский"; d["te"] = "Телугу"; d["tg"] = "Таджикский"; d["th"] = "Тайский";
            d["tk"] = "Туркменский"; d["tr"] = "Турецкий"; d["tt"] = "Татарский"; d["uk"] = "Украинский";
            d["ur"] = "Урду"; d["uz"] = "Узбекский"; d["vi"] = "Вьетнамский"; d["yue"] = "Кантонский";
            d["zh"] = "Китайский";
            return d;
        }

        /// <summary>All supported languages, one entry per base language (popular ones first, then alphabetically).</summary>
        public static List<TranscribeLanguage> Languages
        {
            get
            {
                lock (Sync)
                {
                    if (_languages != null) return _languages;
                    var map = new Dictionary<string, TranscribeLanguage>(StringComparer.OrdinalIgnoreCase);
                    foreach (var m in SpeechModels)
                    {
                        foreach (var code in m.Languages)
                        {
                            string b = BaseOf(code);
                            if (map.ContainsKey(b)) continue;
                            map[b] = new TranscribeLanguage { Code = code, Base = b, Name = NameOf(b), Model = m };
                        }
                    }
                    var popular = new[] { "ru", "en", "uk", "de", "fr", "es", "it", "pt", "pl", "tr", "zh", "ja", "ko", "ar" };
                    var list = new List<TranscribeLanguage>();
                    foreach (var p in popular) { TranscribeLanguage l; if (map.TryGetValue(p, out l)) { list.Add(l); map.Remove(p); } }
                    var rest = new List<TranscribeLanguage>(map.Values);
                    rest.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                    list.AddRange(rest);
                    _languages = list;
                    var bases = new List<string>();
                    foreach (var l in list) bases.Add(l.Base == "ku" ? "ku" : l.Base);
                    _candidates = string.Join(",", bases);
                    return _languages;
                }
            }
        }

        /// <summary>Comma-separated language codes for tinylid (ensures the catalog has been built first).</summary>
        private static string Candidates
        {
            get
            {
                lock (Sync)
                {
                    if (_candidates == null)
                    {
                        var unused = Languages; // builds the catalog and fills _candidates
                        if (_candidates == null) _candidates = "";
                    }
                    return _candidates;
                }
            }
        }

        /// <summary>Finds a language by exact model code or by base code; null when unknown.</summary>
        public static TranscribeLanguage FindLanguage(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            string b = BaseOf(code);
            foreach (var l in Languages) if (string.Equals(l.Base, b, StringComparison.OrdinalIgnoreCase)) return l;
            return null;
        }

        /// <summary>Looks up the language produced by tinylid_detect.</summary>
        private static TranscribeLanguage FindDetectedLanguage(string code)
        {
            if (string.IsNullOrEmpty(code)) return null;
            foreach (var l in Languages) if (string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)) return l;
            return FindLanguage(code);
        }

        public static string DisplayName(string code)
        {
            var l = FindLanguage(code);
            return l != null ? l.Name : code;
        }

        // ================= Cache & model storage helpers =================
        public static string CacheKey(string sourcePath)
        {
            string name = Path.GetFileNameWithoutExtension(sourcePath ?? "");
            if (string.IsNullOrEmpty(name)) name = "media";
            var sb = new StringBuilder();
            foreach (char c in name)
            {
                if (c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0) sb.Append('_'); else sb.Append(c);
            }
            string safe = sb.ToString().Trim().TrimEnd('.');
            if (safe.Length == 0) safe = "media";
            if (safe.Length > 80) safe = safe.Substring(0, 80).TrimEnd();
            string full;
            try { full = Path.GetFullPath(sourcePath) ?? sourcePath; } catch { full = sourcePath ?? ""; }
            uint hash = 2166136261;
            foreach (byte b in Encoding.UTF8.GetBytes(full.ToLowerInvariant())) { hash ^= b; hash *= 16777619; }
            // Include size and modification time so a replaced/edited file never reuses a stale transcript.
            long size = 0; long ticks = 0;
            try
            {
                var fi = new FileInfo(full);
                if (fi.Exists) { size = fi.Length; ticks = fi.LastWriteTimeUtc.Ticks; }
            }
            catch { }
            foreach (byte b in Encoding.UTF8.GetBytes(size.ToString(CultureInfo.InvariantCulture) + ":" + ticks.ToString(CultureInfo.InvariantCulture)))
            {
                hash ^= b; hash *= 16777619;
            }
            return safe + "_" + hash.ToString("x8");
        }

        public static string CacheSrtPath(string sourcePath) => Path.Combine(CacheDir, CacheKey(sourcePath) + ".srt");
        public static string CacheTxtPath(string sourcePath) => Path.Combine(CacheDir, CacheKey(sourcePath) + ".txt");

        /// <summary>Cached results for a media file, or null when they don't exist.</summary>
        public static TranscribeResult FindCached(string sourcePath)
        {
            try
            {
                string srt = CacheSrtPath(sourcePath), txt = CacheTxtPath(sourcePath);
                if (!File.Exists(srt)) return null;
                string plain = File.Exists(txt) ? File.ReadAllText(txt, Encoding.UTF8) : "";
                int words = 0;
                foreach (var part in plain.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)) words++;
                return new TranscribeResult
                {
                    SourcePath = sourcePath,
                    SourceBase = Path.GetFileNameWithoutExtension(sourcePath),
                    SrtPath = srt,
                    TxtPath = File.Exists(txt) ? txt : "",
                    PlainText = plain,
                    WordCount = words
                };
            }
            catch { return null; }
        }

        /// <summary>True when the path points at a local media file (online items cannot be transcribed directly).</summary>
        public static bool IsLocalSource(string sourcePath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath)) return false;
            if (sourcePath.IndexOf("://", StringComparison.Ordinal) >= 0) return false;
            try { return File.Exists(sourcePath); } catch { return false; }
        }

        public static void GetCacheStats(out int files, out long bytes)
        {
            files = 0; bytes = 0;
            try
            {
                if (!Directory.Exists(CacheDir)) return;
                foreach (var f in new DirectoryInfo(CacheDir).GetFiles())
                {
                    files++;
                    bytes += f.Length;
                }
            }
            catch { }
        }

        public static void GetModelsStats(out int models, out long bytes)
        {
            models = 0; bytes = 0;
            try
            {
                if (!Directory.Exists(ModelsDir)) return;
                foreach (var f in new DirectoryInfo(ModelsDir).GetFiles())
                {
                    bytes += f.Length;
                    if (Array.Exists(SpeechModels, m => string.Equals(m.FileName, f.Name, StringComparison.OrdinalIgnoreCase))) models++;
                }
            }
            catch { }
        }

        /// <summary>Deletes every cached transcript and returns the freed number of bytes.</summary>
        public static long ClearCache()
        {
            long freed = 0;
            try
            {
                if (!Directory.Exists(CacheDir)) return 0;
                foreach (var f in new DirectoryInfo(CacheDir).GetFiles())
                {
                    try { long len = f.Length; f.Delete(); freed += len; } catch { }
                }
            }
            catch { }
            return freed;
        }

        /// <summary>Deletes downloaded recognition models and returns the freed number of bytes.</summary>
        public static long ClearModels()
        {
            long freed = 0;
            try
            {
                if (!Directory.Exists(ModelsDir)) return 0;
                foreach (var f in new DirectoryInfo(ModelsDir).GetFiles())
                {
                    try { long len = f.Length; f.Delete(); freed += len; } catch { }
                }
            }
            catch { }
            return freed;
        }

        /// <summary>Removes cached transcripts older than the TTL and stale temporary audio files. Never throws.</summary>
        public static void CleanupOldCache()
        {
            try
            {
                if (!Directory.Exists(CacheDir)) return;
                DateTime now = DateTime.UtcNow;
                foreach (var f in new DirectoryInfo(CacheDir).GetFiles())
                {
                    string ext = f.Extension.ToLowerInvariant();
                    bool temp = ext == ".wav" || ext == ".tmp" || ext == ".part";
                    double ageDays = (now - f.LastWriteTimeUtc).TotalDays;
                    if (temp && ageDays > 1) { try { f.Delete(); } catch { } }
                    else if (!temp && ageDays > CacheTtlDays) { try { f.Delete(); } catch { } }
                }
            }
            catch { }
        }

        public static string FormatSize(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / (1024.0 * 1024 * 1024)).ToString("0.##", CultureInfo.CurrentCulture) + " ГБ";
            if (bytes >= 1024L * 1024) return (bytes / (1024.0 * 1024)).ToString("0.#", CultureInfo.CurrentCulture) + " МБ";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0", CultureInfo.CurrentCulture) + " КБ";
            return bytes + " Б";
        }

        // ================= Model download =================
        private sealed class ProgressStream : Stream
        {
            private readonly Stream _inner;
            private readonly Action<long> _onRead;
            public ProgressStream(Stream inner, Action<long> onRead) { _inner = inner; _onRead = onRead; }
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => _inner.Length;
            public override long Position { get => _inner.Position; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count)
            {
                int n = _inner.Read(buffer, offset, count);
                if (n > 0) _onRead(n);
                return n;
            }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }

        /// <summary>True when the model is available: shipped with the app or already unpacked in the model folder.&lt;/summary&gt;
        public static bool IsModelDownloaded(TranscribeModelInfo info)
        {
            try
            {
                var fi = new FileInfo(ModelPath(info.FileName));
                if (fi.Exists && fi.Length > 1024) return true;
            }
            catch { }
            return BundledModelExists(info.FileName);
        }

        private static bool ModelExists(TranscribeModelInfo info) => IsModelDownloaded(info);

        /// <summary>True when the model file comes with the installer (no download needed).&lt;/summary&gt;
        public static bool IsBundled(TranscribeModelInfo info) => info != null && BundledModelExists(info.FileName);

        /// <summary>Explains which models will be downloaded for the chosen language ("" when everything is ready).&lt;/summary&gt;
        public static string DownloadHint(string language, bool paragraphs, out bool needsDownload)
        {
            needsDownload = false;
            bool auto = string.IsNullOrEmpty(language) || string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase);
            TranscribeLanguage lang = auto ? null : FindLanguage(language);
            var parts = new List<string>();
            if (!ModelExists(VadModel)) parts.Add("Silero VAD (≈" + FormatSize(VadModel.ApproxBytes) + ")");
            if (auto)
            {
                if (!ModelExists(LidModel)) parts.Add("определитель языка (≈" + FormatSize(LidModel.ApproxBytes) + ")");
            }
            if (paragraphs && !ModelExists(ParaModel)) parts.Add("разбивка на абзацы (≈" + FormatSize(ParaModel.ApproxBytes) + ")");
            if (!auto && lang != null && !ModelExists(lang.Model))
                parts.Add("модель «" + lang.Name + "» (≈" + FormatSize(lang.Model.ApproxBytes) + ")");
            else if (auto && lang == null)
            {
                // English, Russian and Ukrainian ship with the app; models for other languages are fetched
                // automatically once the language has been detected, so only a missing bundled model is noted here.
                bool bundledPresent = false;
                foreach (var m in SpeechModels)
                    if (string.Equals(m.FileName, BundledSpeechModel, StringComparison.OrdinalIgnoreCase) && ModelExists(m)) { bundledPresent = true; break; }
                if (!bundledPresent) parts.Add("модель для распознанного языка (≈" + FormatSize(SpeechModels[0].ApproxBytes) + ")");
            }
            if (parts.Count == 0) return "";
            needsDownload = true;
            return "Потребуется загрузить: " + string.Join(", ", parts.ToArray()) + ". Загрузка выполняется один раз, с Hugging Face.";
        }

        /// <summary>Returns the local model path: an unpacked file from the model folder, a model shipped with
        /// Ultra, or a freshly downloaded one from Hugging Face (only for models not bundled with the app).</summary>
        private static string EnsureModel(TranscribeModelInfo info, Action<string, int> report, CancellationToken ct, bool ignoreBundled = false)
        {
            string path = ModelPath(info.FileName);
            bool local = false;
            try { var fi = new FileInfo(path); local = fi.Exists && fi.Length > 1024; } catch { }
            if (local) return path;
            // Models bundled with the installer are used directly — no copy, no network.
            if (!ignoreBundled && BundledModelExists(info.FileName)) return Path.Combine(BundledModelsDir, info.FileName);
            Directory.CreateDirectory(ModelsDir);
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".part";
            string gzTmp = tmp + ".gz";
            string stage = "Загрузка: " + info.Title;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long lastReport = -500;
            try
            {
                report?.Invoke(stage, 0);
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
                var req = (HttpWebRequest)WebRequest.Create(info.Url);
                req.UserAgent = "Ultra/" + Settings.AppVersion;
                req.Timeout = 30000;
                req.ReadWriteTimeout = 30000;
                req.AllowAutoRedirect = true;
                long netBytes = 0;
                using (ct.Register(() => { try { req.Abort(); } catch { } }))
                {
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var net = resp.GetResponseStream())
                    using (var counted = new ProgressStream(net, got =>
                    {
                        netBytes += got;
                        long total = resp.ContentLength;
                        int pct = total > 0 ? (int)Math.Min(99, netBytes * 100 / total) : -1;
                        if (sw.ElapsedMilliseconds - lastReport >= 120)
                        {
                            lastReport = sw.ElapsedMilliseconds;
                            report?.Invoke(stage, pct);
                        }
                    }))
                    {
                        // Save the compressed payload first so its integrity can be checked before unpacking.
                        using (var gzFile = new FileStream(gzTmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                        {
                            byte[] buf = new byte[1 << 16];
                            int n;
                            while ((n = counted.Read(buf, 0, buf.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                gzFile.Write(buf, 0, n);
                            }
                        }
                        long contentLen = resp.ContentLength;
                        if (contentLen > 0 && netBytes != contentLen)
                            throw new InvalidDataException("Загрузка прервана: получено " + netBytes + " из " + contentLen + " байт.");
                    }
                }
                ct.ThrowIfCancellationRequested();
                // Sanity-check the compressed payload: gzip magic and size close to the catalog value.
                long gzLen = 0;
                try { gzLen = new FileInfo(gzTmp).Length; } catch { }
                if (gzLen < 32) throw new InvalidDataException("Файл модели повреждён (пустой архив).");
                var magic = new byte[2];
                using (var chk = new FileStream(gzTmp, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    if (chk.Read(magic, 0, 2) < 2 || magic[0] != 0x1F || magic[1] != 0x8B)
                        throw new InvalidDataException("Файл модели повреждён (не gzip).");
                }
                if (info.ApproxBytes > 0)
                {
                    long min = info.ApproxBytes - Math.Max(4096, info.ApproxBytes / 10);
                    long max = info.ApproxBytes + Math.Max(4096, info.ApproxBytes / 10);
                    if (gzLen < min || gzLen > max)
                        throw new InvalidDataException("Размер загруженной модели не совпадает с ожидаемым.");
                }
                using (var gz = new GZipStream(new FileStream(gzTmp, FileMode.Open, FileAccess.Read, FileShare.Read), CompressionMode.Decompress))
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
                {
                    const long MaxModelBytes = 2L * 1024 * 1024 * 1024; // unpacking cap against malformed archives
                    byte[] buf = new byte[1 << 16];
                    long totalOut = 0;
                    int n;
                    while ((n = gz.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        totalOut += n;
                        if (totalOut > MaxModelBytes) throw new InvalidDataException("Распакованная модель слишком большая.");
                        fs.Write(buf, 0, n);
                    }
                    if (totalOut <= 1024) throw new InvalidDataException("Файл модели повреждён (слишком маленький).");
                }
                ct.ThrowIfCancellationRequested();
                // Swap the verified file in only after the new one is fully written; the previous model
                // stays in place until then so a failed/cancelled download never destroys a working model.
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
                catch
                {
                    // Fallback for filesystems where File.Replace is unavailable: move old aside, swap, roll back on error.
                    string old = path + ".old";
                    try { if (File.Exists(old)) File.Delete(old); } catch { }
                    bool hadOld = File.Exists(path);
                    if (hadOld) File.Move(path, old);
                    try
                    {
                        File.Move(tmp, path);
                        if (hadOld) TryDeleteFile(old);
                    }
                    catch
                    {
                        if (hadOld) { try { if (File.Exists(path)) File.Delete(path); } catch { } try { File.Move(old, path); } catch { } }
                        throw;
                    }
                }
                TryDeleteFile(gzTmp);
                report?.Invoke(stage, 100);
                return path;
            }
            catch (OperationCanceledException) { Cleanup(); throw; }
            catch (WebException we)
            {
                Cleanup();
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                string reason = we.Status == WebExceptionStatus.Timeout ? "превышено время ожидания" : (we.Message ?? "ошибка сети");
                throw new InvalidOperationException("Не удалось загрузить " + info.Title + " (" + info.FileName + "): " + reason, we);
            }
            catch (IOException)
            {
                Cleanup();
                if (ct.IsCancellationRequested) throw new OperationCanceledException(ct);
                throw;
            }
            catch
            {
                Cleanup();
                throw;
            }

            void Cleanup()
            {
                TryDeleteFile(tmp);
                TryDeleteFile(gzTmp);
            }
        }

        private static void TryDeleteFile(string f)
        {
            try { if (!string.IsNullOrEmpty(f) && File.Exists(f)) File.Delete(f); } catch { }
        }

        // ================= Headless audio extraction (libmpv -> WAV float32 mono 16 kHz) =================
        private sealed class WavReader
        {
            private FileStream _fs;
            private long _dataOffset = -1;
            private long _readPos;
            private readonly byte[] _left = new byte[4];
            private int _leftLen;
            private readonly byte[] _chunk = new byte[1 << 16];
            private readonly byte[] _joined = new byte[(1 << 16) + 4];
            public long TotalBytesRead;

            public void Open(string path)
            {
                if (_fs != null) return;
                if (!File.Exists(path)) return;
                _fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 14, FileOptions.None);
            }

            public bool HasDataOffset => _dataOffset >= 0;
            public long FileLength { get { try { return _fs != null ? _fs.Length : 0; } catch { return 0; } } }

            /// <summary>Locates the WAV data chunk; returns false while the header is not complete yet.</summary>
            public bool TryParseHeader(bool extractionEnded)
            {
                if (_dataOffset >= 0) return true;
                if (_fs == null) return false;
                long len;
                try { len = _fs.Length; } catch { return false; }
                if (len < 12) return false;
                int avail = (int)Math.Min(len, 4096);
                var head = new byte[avail];
                try { _fs.Position = 0; int got = 0; while (got < avail) { int n = _fs.Read(head, got, avail - got); if (n <= 0) break; got += n; } avail = got; } catch { return false; }
                if (avail < 12 || Encoding.ASCII.GetString(head, 0, 4) != "RIFF" || Encoding.ASCII.GetString(head, 8, 4) != "WAVE")
                {
                    // Not a RIFF file (raw float stream): read from the beginning.
                    _dataOffset = 0; _readPos = 0;
                    return true;
                }
                int p = 12;
                while (p + 8 <= avail)
                {
                    string id = Encoding.ASCII.GetString(head, p, 4);
                    long size = BitConverter.ToUInt32(head, p + 4);
                    if (id == "data")
                    {
                        _dataOffset = p + 8;
                        _readPos = _dataOffset;
                        return true;
                    }
                    long next = p + 8 + size + (size & 1);
                    if (next > int.MaxValue) return extractionEnded;
                    p = (int)next;
                }
                return false;
            }

            /// <summary>Reads newly appended complete float samples; returns 0 while nothing new is available.</summary>
            public int Read(float[] dest, int maxSamples) => Read(dest, 0, maxSamples);

            /// <summary>Reads newly appended complete float samples into dest[offset..]; returns 0 while nothing new is available.</summary>
            public int Read(float[] dest, int offset, int maxSamples)
            {
                if (_fs == null || _dataOffset < 0) return 0;
                int room = Math.Min(dest.Length - offset, maxSamples);
                int capSamples = Math.Min(room, (_chunk.Length - 4) / 4);
                if (capSamples <= 0) return 0;
                long avail;
                try { avail = _fs.Length - _readPos; } catch { return 0; }
                if (avail <= 0) return 0;
                int samples = (int)Math.Min(capSamples, (avail + _leftLen) / 4);
                int got = 0;
                if (samples > 0)
                {
                    int want = samples * 4 - _leftLen;
                    if (want > 0)
                    {
                        want = (int)Math.Min(want, avail);
                        try
                        {
                            _fs.Position = _readPos;
                            while (got < want)
                            {
                                int n = _fs.Read(_chunk, got, want - got);
                                if (n <= 0) break;
                                got += n;
                            }
                        }
                        catch { got = 0; }
                        if (got > 0) { _readPos += got; TotalBytesRead += got; }
                    }
                }
                else
                {
                    // Fewer than 4 bytes available in total: keep the partial sample for later.
                    int want = (int)Math.Min(4 - _leftLen, avail);
                    if (want <= 0) return 0;
                    try
                    {
                        _fs.Position = _readPos;
                        while (got < want)
                        {
                            int n = _fs.Read(_left, _leftLen + got, want - got);
                            if (n <= 0) break;
                            got += n;
                        }
                    }
                    catch { got = 0; }
                    if (got > 0) { _leftLen += got; _readPos += got; TotalBytesRead += got; }
                    return 0;
                }
                if (got <= 0 && _leftLen == 0) return 0;
                int total = _leftLen + got;
                int outSamples = total / 4;
                if (outSamples <= 0)
                {
                    if (_leftLen == 0 && got > 0) { Buffer.BlockCopy(_chunk, 0, _left, 0, got); _leftLen = got; }
                    return 0;
                }
                if (_leftLen > 0) Buffer.BlockCopy(_left, 0, _joined, 0, _leftLen);
                if (got > 0) Buffer.BlockCopy(_chunk, 0, _joined, _leftLen, got);
                Buffer.BlockCopy(_joined, 0, dest, offset * 4, outSamples * 4); // BlockCopy offsets are in bytes
                int rem = total - outSamples * 4;
                if (rem > 0) Buffer.BlockCopy(_joined, outSamples * 4, _left, 0, rem);
                _leftLen = rem;
                return outSamples;
            }

            public void Close()
            {
                try { _fs?.Dispose(); } catch { }
                _fs = null;
            }
        }

        // ================= Transcription =================
        private sealed class FloatQueue
        {
            private float[] _buf = new float[SampleRate * 2];
            private int _head, _tail;
            public int Count => _tail - _head;
            public void Push(float[] src, int count)
            {
                if (count <= 0) return;
                if (_tail + count > _buf.Length)
                {
                    int live = Count;
                    if (live + count > _buf.Length)
                    {
                        int cap = Math.Max(_buf.Length * 2, live + count + SampleRate);
                        var nb = new float[cap];
                        if (live > 0) Array.Copy(_buf, _head, nb, 0, live);
                        _buf = nb;
                    }
                    else if (live > 0) Array.Copy(_buf, _head, _buf, 0, live);
                    _head = 0; _tail = live;
                }
                Array.Copy(src, 0, _buf, _tail, count);
                _tail += count;
            }
            public float[] Take(int max, out int taken)
            {
                int n = Math.Min(max, Count);
                taken = n;
                if (n <= 0) return null;
                var res = new float[n];
                Array.Copy(_buf, _head, res, 0, n);
                _head += n;
                if (_head == _tail) { _head = 0; _tail = 0; }
                return res;
            }
            public void Clear() { _head = 0; _tail = 0; }
        }

        /// <summary>
        /// Transcribes a local media file: extracts audio with headless libmpv, recognizes speech with TinyASR and
        /// writes SRT + TXT into the cache folder. Blocking: call from a background thread.
        /// </summary>
        public static TranscribeResult Transcribe(string sourcePath, string language, bool paragraphs, Action<TranscribeProgress> progress, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
                throw new InvalidOperationException("Файл не найден: " + sourcePath);
            if (!IsAvailable)
                throw new InvalidOperationException("Компонент tinyasr.dll не найден или несовместим с Ultra.");

            var swTotal = System.Diagnostics.Stopwatch.StartNew();
            bool auto = string.IsNullOrEmpty(language) || string.Equals(language, "auto", StringComparison.OrdinalIgnoreCase);
            TranscribeLanguage fixedLang = null;
            if (!auto)
            {
                fixedLang = FindLanguage(language);
                if (fixedLang == null) throw new InvalidOperationException("Язык распознавания не поддерживается: " + language);
            }

            if (Settings.Current != null && Settings.Current.TranscribeAutoClean) CleanupOldCache();
            Directory.CreateDirectory(CacheDir);
            string key = CacheKey(sourcePath);
            string rawPath = Path.Combine(CacheDir, key + ".wav");
            string srtPath = Path.Combine(CacheDir, key + ".srt");
            string txtPath = Path.Combine(CacheDir, key + ".txt");
            try { if (File.Exists(rawPath)) File.Delete(rawPath); } catch { }

            string previewText = "";
            int previewWords = 0;
            var words = new List<TranscribeWord>();
            int snapshotCount = -1;
            var report = new Action<string, string, int>((stage, detail, pct) =>
            {
                if (progress == null) return;
                List<TranscribeWord> snap = null;
                if (words.Count != snapshotCount)
                {
                    snapshotCount = words.Count;
                    snap = new List<TranscribeWord>(words);
                }
                progress(new TranscribeProgress
                {
                    Stage = stage ?? "", Detail = detail ?? "", Percent = pct,
                    PreviewText = previewText, Words = previewWords, WordList = snap
                });
            });

            IntPtr asrModels = IntPtr.Zero, asrFile = IntPtr.Zero, lid = IntPtr.Zero;
            Mpv mpv = null;
            var reader = new WavReader();
            var serializer = new JavaScriptSerializer { MaxJsonLength = 4 * 1024 * 1024 };
            bool cacheWritten = false;
            try
            {
                ct.ThrowIfCancellationRequested();
                report("Подготовка…", "", -1);

                // 1. Start audio extraction immediately: libmpv writes 16 kHz mono float WAV into the cache
                //    folder while the models are being prepared, so decoding overlaps downloads and setup.
                bool ended = false; int endReason = 0, endErr = 0;
                object endLock = new object();
                mpv = new Mpv();
                mpv.EndFileEvent += (reason, err) =>
                {
                    lock (endLock) { endReason = reason; endErr = err; ended = true; }
                };
                mpv.Start(m =>
                {
                    m.Option("config", "no");
                    m.Option("load-scripts", "no");
                    m.Option("terminal", "no");
                    m.Option("msg-level", "all=error");
                    m.Option("ao", "pcm");
                    m.Option("ao-pcm-file", rawPath);
                    m.Option("audio-format", "float");
                    m.Option("audio-channels", "mono");
                    m.Option("audio-samplerate", SampleRate.ToString(CultureInfo.InvariantCulture));
                    m.Option("vid", "no");
                    m.Option("audio-display", "no");
                    m.Option("untimed", "yes");
                    m.Option("pause", "no");
                    m.Option("sub", "no");
                    m.Option("input-default-bindings", "no");
                    m.Option("input-vo-keyboard", "no");
                    m.Option("osd-level", "0");
                    m.Option("resume-playback", "no");
                    m.Option("save-position-on-quit", "no");
                });
                if (mpv.LoadFile(sourcePath, "replace", -1, null) < 0)
                    throw new InvalidOperationException("Не удалось запустить извлечение аудио.");

                // 2. Prepare models. vad is always needed; lid only for auto-detection; para is optional.
                string vadPath = EnsureModel(VadModel, (s, p) => report(s, "", p), ct);
                string paraPath = null;
                if (paragraphs)
                {
                    try { paraPath = EnsureModel(ParaModel, (s, p) => report(s, "", p), ct); }
                    catch (OperationCanceledException) { throw; }
                    catch { paraPath = null; }
                }

                double mpvDuration = 0;
                TranscribeLanguage lang = fixedLang;
                if (auto)
                {
                    // Wait for enough audio to identify the language (first 30 s or end of extraction).
                    string lidPath = EnsureModel(LidModel, (s, p) => report(s, "", p), ct);
                    report("Определение языка…", "", -1);
                    long needBytes = (long)(DetectSeconds * SampleRate * 4) + 1024;
                    while (true)
                    {
                        ct.ThrowIfCancellationRequested();
                        reader.Open(rawPath);
                        if (reader.FileLength >= needBytes) break;
                        bool done; lock (endLock) done = ended;
                        if (done)
                        {
                            // Give mpv a moment to flush the output file before the final look.
                            Thread.Sleep(20);
                            reader.Close(); reader.Open(rawPath);
                            if (reader.FileLength <= 0) break;
                            if (reader.FileLength < 4096 || !File.Exists(rawPath)) break;
                            break;
                        }
                        Thread.Sleep(15);
                    }
                    reader.Open(rawPath);
                    if (!reader.TryParseHeader(false) && reader.FileLength >= 12) reader.TryParseHeader(true);
                    int detectSamples = 0;
                    float[] detectPcm = new float[(int)(DetectSeconds * SampleRate)];
                    if (reader.HasDataOffset)
                    {
                        // Read in a loop: the WAV reader returns at most one internal chunk (~1 s) per call.
                        bool drained = false;
                        while (detectSamples < detectPcm.Length)
                        {
                            ct.ThrowIfCancellationRequested();
                            int got = reader.Read(detectPcm, detectSamples, detectPcm.Length - detectSamples);
                            if (got > 0) { detectSamples += got; continue; }
                            bool done; lock (endLock) done = ended;
                            if (done)
                            {
                                if (drained) break;
                                drained = true;
                                Thread.Sleep(25);
                                continue;
                            }
                            Thread.Sleep(12);
                        }
                    }
                    if (detectSamples < SampleRate / 2)
                        throw new InvalidOperationException("В файле нет аудиодорожки или она слишком короткая.");

                    var lidBytes = File.ReadAllBytes(lidPath);
                    var vadBytes = File.ReadAllBytes(vadPath);
                    lid = tinylid_load(lidBytes, new UIntPtr((uint)lidBytes.Length));
                    if (lid == IntPtr.Zero) throw new InvalidOperationException("Не удалось загрузить модель определения языка.");
                    if (tinylid_set_vad(lid, vadBytes, new UIntPtr((uint)vadBytes.Length)) != 0)
                        throw new InvalidOperationException("Не удалось инициализировать детектор речи для определения языка.");
                    tinylid_set_threads(lid, (uint)FastCores);
                    IntPtr langOut = Marshal.AllocHGlobal(64);
                    string detected = "";
                    float prob = 0;
                    try
                    {
                        for (int i = 0; i < 64; i++) Marshal.WriteByte(langOut, i, 0);
                        int rc = tinylid_detect(lid, detectPcm, new UIntPtr((uint)detectSamples), Candidates, langOut, new UIntPtr(64), out prob);
                        if (rc == 1) detected = Utf8Z(langOut);
                        else if (rc == 0) throw new InvalidOperationException("Речь не обнаружена. Выберите язык вручную или проверьте файл.");
                        else throw new InvalidOperationException("Не удалось определить язык речи.");
                    }
                    finally { Marshal.FreeHGlobal(langOut); tinylid_free(lid); lid = IntPtr.Zero; }
                    lang = FindDetectedLanguage(detected);
                    if (lang == null) throw new InvalidOperationException("Определён неподдерживаемый язык: " + detected);
                    report("Определение языка…", "Язык: " + lang.Name + " · определён автоматически", -1);
                    // The header has been consumed while reading the detection sample: reopen and read from the start.
                    reader.Close();
                    reader = new WavReader();
                }

                // 3. Download the speech model for the chosen/detected language and load the native models.
                string speechPath = EnsureModel(lang.Model, (s, p) => ReportLang(report, s, lang, p), ct);
                ct.ThrowIfCancellationRequested();
                report("Загрузка моделей…", "Язык: " + lang.Name + (auto ? " · определён автоматически" : ""), -1);

                string asrErr = LoadAsrModel(ref asrModels, ref speechPath, lang, vadPath, paraPath, report, ct, auto);

                // 4. Feed the extracted audio into tinyasr in a streaming fashion.
                IntPtr errBuf = AllocErr();
                try
                {
                    asrFile = tinyasr_file_new(asrModels, lang.Code, 0, errBuf, new UIntPtr(1024));
                    if (asrFile == IntPtr.Zero)
                    {
                        string e = ErrText(errBuf);
                        throw new InvalidOperationException("Не удалось запустить распознавание: " + (string.IsNullOrEmpty(e) ? "модель не подходит для языка " + lang.Code : e));
                    }
                }
                finally { Marshal.FreeHGlobal(errBuf); }

                var queue = new FloatQueue();
                float[] readBuf = new float[SampleRate * 2];
                int pushed = 0, totalExtracted = 0;
                string langDetail = "Язык: " + lang.Name + (auto ? " · определён автоматически" : "");
                var swReport = System.Diagnostics.Stopwatch.StartNew();
                long lastReportMs = -1000, lastPreviewMs = -1000;
                int lastPreviewCount = 0;
                bool headerTried = false;
                double lastPct = 0;
                bool fileClosed = false;

                while (true)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!headerTried)
                    {
                        reader.Open(rawPath);
                        if (reader.FileLength >= 12 && reader.TryParseHeader(false)) { headerTried = true; }
                    }
                    if (headerTried && !fileClosed)
                    {
                        int got = reader.Read(readBuf, readBuf.Length);
                        if (got > 0)
                        {
                            queue.Push(readBuf, got);
                            totalExtracted += got;
                        }
                    }
                    // Push complete seconds (or whatever we have) to the recognizer.
                    int taken;
                    var chunk = queue.Take(SampleRate, out taken);
                    if (chunk != null && taken > 0)
                    {
                        tinyasr_file_push(asrFile, chunk, new UIntPtr((uint)taken));
                        pushed += taken;
                        DrainPieces(asrFile, serializer, words);
                    }
                    // Progress: decoded position over the audio duration (mpv's duration once known, else the extracted length).
                    if (mpvDuration <= 0)
                    {
                        string dur = null;
                        try { dur = mpv.Get("duration"); } catch { }
                        if (!string.IsNullOrEmpty(dur)) double.TryParse(dur, NumberStyles.Float, CultureInfo.InvariantCulture, out mpvDuration);
                        if (mpvDuration <= 0) mpvDuration = 0;
                    }
                    bool done; lock (endLock) done = ended;
                    double totalDur = mpvDuration > 0 ? mpvDuration : (done ? totalExtracted / (double)SampleRate : 0);
                    double pos = tinyasr_file_position(asrFile);
                    if (totalDur > 0.5 && pos > 0) lastPct = Math.Min(99, pos / totalDur * 100);
                    else lastPct = Math.Min(99, Math.Max(0, tinyasr_file_progress(asrFile)) * 99);
                    // Live preview of the text recognized so far (throttled: building it over all words is O(n)).
                    if (words.Count != lastPreviewCount && swReport.ElapsedMilliseconds - lastPreviewMs >= 300)
                    {
                        lastPreviewMs = swReport.ElapsedMilliseconds;
                        lastPreviewCount = words.Count;
                        previewText = PreviewTail(words, 1800);
                        previewWords = CountWords(words);
                    }
                    if (swReport.ElapsedMilliseconds - lastReportMs >= 120)
                    {
                        lastReportMs = swReport.ElapsedMilliseconds;
                        report("Распознавание речи…", langDetail, (int)lastPct);
                    }
                    if (done)
                    {
                        // Let mpv close the output file, then read everything that is left.
                        if (!fileClosed)
                        {
                            Thread.Sleep(15);
                            if (reader.FileLength >= 12 && !reader.HasDataOffset) reader.TryParseHeader(true);
                            while (true)
                            {
                                int got = reader.Read(readBuf, readBuf.Length);
                                if (got <= 0) break;
                                queue.Push(readBuf, got);
                                totalExtracted += got;
                            }
                            fileClosed = true;
                            reader.Close();
                        }
                        int t2;
                        var rest = queue.Take(SampleRate, out t2);
                        if (rest == null || t2 <= 0) break;
                        tinyasr_file_push(asrFile, rest, new UIntPtr((uint)t2));
                        pushed += t2;
                        DrainPieces(asrFile, serializer, words);
                    }
                    else if (chunk == null || taken == 0)
                    {
                        Thread.Sleep(12);
                    }
                }

                // 5. Flush the remaining pieces.
                report("Завершение распознавания…", langDetail, 99);
                tinyasr_file_finish(asrFile);
                IntPtr more;
                while ((more = tinyasr_file_next(asrFile)) != IntPtr.Zero)
                {
                    ct.ThrowIfCancellationRequested();
                    ParsePiece(Utf8Z(more), serializer, words);
                }
                report("Сохранение результата…", langDetail, 100);

                int reason; lock (endLock) { reason = endReason; }
                if (totalExtracted == 0)
                {
                    if (reason == 3) throw new InvalidOperationException("Не удалось декодировать аудио" + (endErr < 0 ? ": " + Mpv.ErrorString(endErr) : "."));
                    throw new InvalidOperationException("В файле нет аудиодорожки.");
                }

                // 6. Build the subtitle cues and the plain text.
                var segments = BuildCues(words);
                if (segments.Count == 0)
                    throw new InvalidOperationException("Речь не распознана. Возможно, в файле нет речи или выбран другой язык — попробуйте определить язык автоматически.");
                string plain = BuildPlainText(words);
                if (string.IsNullOrEmpty(plain)) plain = string.Join(" ", segments.ConvertAll(s => s.Text).ToArray());

                AtomicWriteBom(srtPath, BuildSrt(segments));
                AtomicWriteBom(txtPath, plain);
                cacheWritten = true;

                var result = new TranscribeResult
                {
                    SourcePath = sourcePath,
                    SourceBase = Path.GetFileNameWithoutExtension(sourcePath),
                    Language = lang.Code,
                    LanguageName = lang.Name,
                    AutoDetected = auto,
                    Segments = segments,
                    PlainText = plain,
                    SrtPath = srtPath,
                    TxtPath = txtPath,
                    AudioDuration = totalExtracted / (double)SampleRate,
                    WordCount = CountWords(words),
                    Elapsed = swTotal.Elapsed
                };
                report("Готово", "Язык: " + lang.Name + (auto ? " · определён автоматически" : ""), 100);
                return result;
            }
            finally
            {
                if (asrFile != IntPtr.Zero) { try { tinyasr_file_free(asrFile); } catch { } }
                if (asrModels != IntPtr.Zero) { try { tinyasr_free(asrModels); } catch { } }
                if (lid != IntPtr.Zero) { try { tinylid_free(lid); } catch { } }
                try { reader.Close(); } catch { }
                try { mpv?.Dispose(); } catch { }
                try { if (File.Exists(rawPath)) File.Delete(rawPath); } catch { }
                if (!cacheWritten)
                {
                    try { if (File.Exists(srtPath + ".tmp")) File.Delete(srtPath + ".tmp"); } catch { }
                    try { if (File.Exists(txtPath + ".tmp")) File.Delete(txtPath + ".tmp"); } catch { }
                }
            }
        }

        private static void ReportLang(Action<string, string, int> report, string stage, TranscribeLanguage lang, int pct)
        {
            report(stage, "Язык: " + lang.Name, pct);
        }

        private static int CountWords(List<TranscribeWord> words)
        {
            int n = 0;
            foreach (var w in words) if (!string.IsNullOrEmpty(w.Text) && w.Text.Trim().Length > 0) n++;
            return n;
        }

        /// <summary>Loads the speech model (optionally with tinypar); retries once if a cached file turned out to be corrupt.</summary>
        private static string LoadAsrModel(ref IntPtr asrModels, ref string speechPath, TranscribeLanguage lang, string vadPath, string paraPath,
            Action<string, string, int> report, CancellationToken ct, bool auto)
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                IntPtr errBuf = AllocErr();
                try
                {
                    asrModels = tinyasr_load_file(speechPath, vadPath, errBuf, new UIntPtr(1024));
                    if (asrModels != IntPtr.Zero)
                    {
                        string loadErr;
                        if (attempt == 0)
                        {
                            string e = ErrText(errBuf);
                            loadErr = e;
                        }
                        else loadErr = "";
                        tinyasr_set_threads(asrModels, (uint)FastCores);
                        if (!string.IsNullOrEmpty(paraPath))
                        {
                            for (int i = 0; i < 1024; i++) Marshal.WriteByte(errBuf, i, 0);
                            try { tinyasr_set_para_file(asrModels, paraPath, errBuf, new UIntPtr(1024)); } catch { }
                        }
                        return loadErr;
                    }
                    string err = ErrText(errBuf);
                    if (attempt == 0)
                    {
                        // Cached model may be corrupted or from an older library: redownload once.
                        // Files bundled with the app are never deleted — a fresh copy is downloaded into the
                        // model folder as a fallback instead.
                        bool speechBundled = IsBundledPath(speechPath), vadBundled = IsBundledPath(vadPath);
                        if (!speechBundled) try { if (File.Exists(speechPath)) File.Delete(speechPath); } catch { }
                        if (!vadBundled) try { if (File.Exists(vadPath)) File.Delete(vadPath); } catch { }
                        report("Загрузка: " + lang.Model.Title, "Язык: " + lang.Name + (auto ? " · определён автоматически" : ""), 0);
                        vadPath = EnsureModel(VadModel, (s, p) => report(s, "", p), ct, vadBundled);
                        speechPath = EnsureModel(lang.Model, (s, p) => ReportLang(report, s, lang, p), ct, speechBundled);
                        continue;
                    }
                    throw new InvalidOperationException("Не удалось загрузить модель распознавания: " + (string.IsNullOrEmpty(err) ? "файл повреждён" : err));
                }
                finally { Marshal.FreeHGlobal(errBuf); }
            }
            throw new InvalidOperationException("Не удалось загрузить модель распознавания.");
        }

        private static void DrainPieces(IntPtr f, JavaScriptSerializer ser, List<TranscribeWord> words)
        {
            IntPtr p;
            while ((p = tinyasr_file_next(f)) != IntPtr.Zero)
                ParsePiece(Utf8Z(p), ser, words);
        }

        private static void ParsePiece(string json, JavaScriptSerializer ser, List<TranscribeWord> words)
        {
            if (string.IsNullOrEmpty(json)) return;
            object[] arr;
            try { arr = ser.DeserializeObject(json) as object[]; }
            catch { return; }
            if (arr == null) return;
            foreach (var o in arr)
            {
                var d = o as Dictionary<string, object>;
                if (d == null) continue;
                object v;
                string text = d.TryGetValue("text", out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
                double start = 0, end = 0;
                if (d.TryGetValue("start", out v) && v != null) double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out start);
                if (d.TryGetValue("end", out v) && v != null) double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out end);
                bool join = d.TryGetValue("join", out v) && v is bool b && b;
                words.Add(new TranscribeWord { Text = text ?? "", Start = start, End = end, Join = join });
            }
        }

        // ================= Formatting =================
        private const double MaxCueDuration = 7.5;
        private const int MaxCueChars = 90;

        private static bool IsNewlineMarker(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            bool hasNewline = false;
            foreach (char c in text)
            {
                if (c == '\n' || c == '\r') { hasNewline = true; continue; }
                if (!char.IsWhiteSpace(c)) return false;
            }
            return hasNewline;
        }

        private static bool EndsSentence(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            int i = text.Length - 1;
            while (i >= 0 && "\"'»)]}”’".IndexOf(text[i]) >= 0) i--;
            if (i < 0) return false;
            char c = text[i];
            return c == '.' || c == '!' || c == '?' || c == '…' || c == '。' || c == '！' || c == '？' || c == '؟' || c == '۔';
        }

        /// <summary>Groups the word stream into subtitle cues at sentence, paragraph and length boundaries.</summary>
        public static List<TranscribeSegment> BuildCues(List<TranscribeWord> words)
        {
            var segs = new List<TranscribeSegment>();
            var sb = new StringBuilder();
            double segStart = -1, segEnd = -1;
            Action flush = () =>
            {
                string text = sb.ToString().Trim();
                if (segStart >= 0 && text.Length > 0)
                {
                    double st = Math.Max(0, segStart);
                    double en = Math.Max(segEnd, st + 0.01);
                    segs.Add(new TranscribeSegment { Start = st, End = en, Text = text });
                }
                sb.Length = 0;
                segStart = -1; segEnd = -1;
            };
            foreach (var w in words)
            {
                string raw = w.Text ?? "";
                if (raw.Length == 0) continue;
                if (IsNewlineMarker(raw)) { flush(); continue; }
                string clean = raw.Replace("\r", "").Replace("\n", " ").Trim();
                if (clean.Length == 0) continue;
                if (segStart >= 0)
                {
                    double dur = w.Start - segStart;
                    int projected = sb.Length + (w.Join ? 0 : 1) + clean.Length;
                    if (dur > MaxCueDuration || projected > MaxCueChars) flush();
                }
                if (segStart < 0) segStart = Math.Max(0, w.Start);
                if (sb.Length > 0 && !w.Join) sb.Append(' ');
                sb.Append(clean);
                double we = w.End > w.Start ? w.End : w.Start;
                if (we > segEnd) segEnd = we;
                if (EndsSentence(clean)) flush();
            }
            flush();

            // Readability: keep each cue on screen long enough without overlapping the next one.
            for (int i = 0; i < segs.Count; i++)
            {
                var seg = segs[i];
                double minEnd = seg.Start + 0.9;
                if (seg.End < minEnd) seg.End = minEnd;
                if (i + 1 < segs.Count)
                {
                    double next = segs[i + 1].Start;
                    if (next > seg.Start + 0.25 && seg.End > next - 0.01) seg.End = next - 0.01;
                }
            }
            return segs;
        }

        /// <summary>Tail of the recognized text for the live preview (last maxChars characters at a word boundary).</summary>
        private static string PreviewTail(List<TranscribeWord> words, int maxChars)
        {
            if (words == null || words.Count == 0) return "";
            int start = words.Count, chars = 0;
            for (int i = words.Count - 1; i >= 0; i--)
            {
                string raw = words[i].Text ?? "";
                if (IsNewlineMarker(raw)) { start = i; continue; }
                chars += raw.Length + 1;
                start = i;
                if (chars >= maxChars) break;
            }
            if (start >= words.Count) return "";
            string text = BuildPlainText(words.GetRange(start, words.Count - start)).Trim();
            return start > 0 && text.Length > 0 ? "…" + text : text;
        }

        /// <summary>Plain readable text: words joined by TinyASR rules with paragraph breaks preserved.</summary>
        public static string BuildPlainText(List<TranscribeWord> words)
        {
            var sb = new StringBuilder();
            foreach (var w in words)
            {
                string raw = w.Text ?? "";
                if (raw.Length == 0) continue;
                if (IsNewlineMarker(raw))
                {
                    if (sb.Length == 0) continue;
                    while (sb.Length > 0 && sb[sb.Length - 1] == ' ') sb.Length--;
                    if (sb.Length == 0) continue;
                    int nl = 0;
                    foreach (char c in raw) if (c == '\n') nl++;
                    if (nl >= 2)
                    {
                        // at most one blank line between paragraphs
                        if (!(sb.Length >= 2 && sb[sb.Length - 1] == '\n' && sb[sb.Length - 2] == '\n')) sb.Append("\n\n");
                    }
                    else
                    {
                        if (sb[sb.Length - 1] != '\n') sb.Append('\n');
                    }
                    continue;
                }
                string text = raw.Replace("\r\n", "\n").Replace('\r', '\n');
                if (sb.Length > 0)
                {
                    char last = sb[sb.Length - 1];
                    if (last != '\n' && !w.Join) sb.Append(' ');
                }
                sb.Append(text);
            }
            string res = sb.ToString();
            // Collapse runs of spaces and trailing spaces on lines.
            var lines = res.Split('\n');
            var outp = new StringBuilder();
            foreach (var line in lines)
            {
                string l = line.Trim();
                if (l.Length == 0)
                {
                    if (outp.Length == 0) continue;
                    if (outp.Length >= 2 && outp[outp.Length - 1] == '\n' && outp[outp.Length - 2] == '\n') continue;
                    outp.Append('\n');
                }
                else
                {
                    if (outp.Length > 0 && outp[outp.Length - 1] != '\n') outp.Append(' ');
                    outp.Append(l);
                    outp.Append('\n');
                }
            }
            string final = outp.ToString().Trim();
            return final.Length > 0 ? final + "\n" : "";
        }

        private static string SrtTime(double seconds)
        {
            long ms = (long)Math.Round(Math.Max(0, seconds) * 1000.0);
            long h = ms / 3600000; ms -= h * 3600000;
            long m = ms / 60000; ms -= m * 60000;
            long s = ms / 1000; ms -= s * 1000;
            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}", h, m, s, ms);
        }

        public static string BuildSrt(List<TranscribeSegment> segments)
        {
            var sb = new StringBuilder();
            int n = 0;
            foreach (var s in segments)
            {
                if (string.IsNullOrEmpty(s.Text) || s.Text.Trim().Length == 0) continue;
                n++;
                sb.Append(n).Append("\r\n");
                sb.Append(SrtTime(s.Start)).Append(" --> ").Append(SrtTime(s.End)).Append("\r\n");
                sb.Append(s.Text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n\n", "\n").Replace("\n", "\r\n")).Append("\r\n\r\n");
            }
            return sb.ToString();
        }

        // ================= Saving results =================
        /// <summary>Copies the cached SRT and TXT next to a user-chosen target folder using the media file name.</summary>
        public static bool SaveToFolder(TranscribeResult result, string folder, out string srtPath, out string txtPath, out string error)
        {
            srtPath = null; txtPath = null; error = null;
            try
            {
                if (string.IsNullOrEmpty(folder)) { error = "Папка не выбрана."; return false; }
                Directory.CreateDirectory(folder);
                string baseName = SanitizeFileName(string.IsNullOrEmpty(result.SourceBase) ? "transcript" : result.SourceBase);
                if (!string.IsNullOrEmpty(result.SrtPath) && File.Exists(result.SrtPath))
                {
                    srtPath = Path.Combine(folder, baseName + ".srt");
                    File.Copy(result.SrtPath, srtPath, true);
                }
                if (!string.IsNullOrEmpty(result.TxtPath) && File.Exists(result.TxtPath))
                {
                    txtPath = Path.Combine(folder, baseName + ".txt");
                    File.Copy(result.TxtPath, txtPath, true);
                }
                if (srtPath == null && txtPath == null) { error = "Кеш расшифровки не найден."; return false; }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>Saves the plain-text version into an explicitly chosen file (e.g. «Сохранить как TXT»).</summary>
        public static bool SaveTxtAs(TranscribeResult result, string targetFile, out string error)
        {
            error = null;
            try
            {
                if (string.IsNullOrEmpty(targetFile)) { error = "Файл не выбран."; return false; }
                string dir = Path.GetDirectoryName(targetFile);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string text = result.PlainText ?? "";
                if (string.IsNullOrEmpty(text) && !string.IsNullOrEmpty(result.TxtPath) && File.Exists(result.TxtPath))
                    text = File.ReadAllText(result.TxtPath, Encoding.UTF8);
                // UTF-8 with BOM: Notepad on every Windows version shows Cyrillic and other scripts correctly.
                File.WriteAllText(targetFile, text ?? "", new UTF8Encoding(true));
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        /// <summary>Writes UTF-8 (with BOM) atomically so Notepad and subtitle players read it correctly.&lt;/summary>
        private static void AtomicWriteBom(string path, string content)
        {
            string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, content ?? "", new UTF8Encoding(true));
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
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }

        private static string SanitizeFileName(string name)
        {
            var sb = new StringBuilder();
            foreach (char c in name ?? "")
            {
                if (c < 32 || "<>:\"/\\|?*".IndexOf(c) >= 0) sb.Append('_'); else sb.Append(c);
            }
            string s = sb.ToString().Trim().TrimEnd('.');
            return s.Length > 0 ? s : "transcript";
        }
    }
}
