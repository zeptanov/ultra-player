using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace Ultra.Core
{
    internal sealed class ReleaseInfo
    {
        public string Tag = "";            // e.g. v1.3.5
        public string Version = "";        // e.g. 1.3.5
        public string Title = "";
        public string Notes = "";
        public string HtmlUrl = "";
        public string AssetName = "";
        public string AssetUrl = "";
        public long AssetSize;
        public bool HasAsset => !string.IsNullOrEmpty(AssetUrl);
    }

    /// <summary>Checks GitHub Releases of the Ultra repository and downloads the installer asset.</summary>
    internal static class Updates
    {
        public const string Repo = "zeptanov/ultra-player";
        public static string ApiLatest => "https://api.github.com/repos/" + Repo + "/releases/latest";

        private const int MaxApiChars = 4 * 1024 * 1024;
        private const long MaxInstallerBytes = 512L * 1024 * 1024;

        private static bool IsHttpsUrl(string url)
        {
            Uri u;
            return !string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out u)
                   && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host);
        }

        public static Version ParseVersion(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int cut = s.IndexOfAny(new[] { '-', '+', ' ' });
            if (cut > 0) s = s.Substring(0, cut);
            Version v;
            return Version.TryParse(s, out v) ? v : null;
        }

        /// <summary>True when remote (e.g. "v1.3.5") is newer than the running version (e.g. "1.3.4").</summary>
        public static bool IsNewer(string remoteTag, string currentVersion)
        {
            var r = ParseVersion(remoteTag);
            var c = ParseVersion(currentVersion);
            if (r == null || c == null) return false;
            var cn = new Version(c.Major, c.Minor, Math.Max(0, c.Build));
            var rn = new Version(r.Major, r.Minor, Math.Max(0, r.Build));
            return rn > cn;
        }

        /// <summary>Fetches the latest published release from GitHub (null on failure, see error).</summary>
        public static ReleaseInfo FetchLatest(string currentVersion, out string error)
        {
            error = null;
            try
            {
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
                var req = (HttpWebRequest)WebRequest.Create(ApiLatest);
                req.UserAgent = "Ultra/" + currentVersion + " (Windows; release check)";
                req.Accept = "application/vnd.github+json";
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    var sb = new StringBuilder();
                    var buf = new char[8192];
                    int n;
                    while ((n = sr.Read(buf, 0, buf.Length)) > 0)
                    {
                        sb.Append(buf, 0, n);
                        if (sb.Length > MaxApiChars) { error = "Ответ GitHub слишком большой."; return null; }
                    }
                    body = sb.ToString();
                }
                var ser = new JavaScriptSerializer { MaxJsonLength = MaxApiChars };
                var dict = ser.Deserialize<Dictionary<string, object>>(body);
                if (dict == null) { error = "Пустой ответ GitHub."; return null; }
                var r = new ReleaseInfo
                {
                    Tag = Str(dict, "tag_name") ?? "",
                    Title = Str(dict, "name") ?? "",
                    Notes = Str(dict, "body") ?? "",
                    HtmlUrl = Str(dict, "html_url") ?? "",
                };
                var pv = ParseVersion(r.Tag);
                r.Version = pv != null ? pv.ToString() : r.Tag;
                // JavaScriptSerializer gives JSON arrays as ArrayList for Dictionary<string, object>
                // (object[] only in some paths) — accept both shapes.
                foreach (var it in AsList(dict.TryGetValue("assets", out var av) ? av : null))
                {
                    if (!(it is Dictionary<string, object> a)) continue;
                    string name = Str(a, "name") ?? "";
                    string url = Str(a, "browser_download_url") ?? "";
                    if (url.Length == 0) continue;
                    // Never trust a remote-supplied file name: strip any directory/stream components, then
                    // require a plain https URL and a sane installer name/size.
                    string safeName = "";
                    try { safeName = Path.GetFileName(name ?? ""); } catch { safeName = ""; }
                    if (string.IsNullOrEmpty(safeName) || safeName.Length > 200) continue;
                    if (safeName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                    if (!safeName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
                        safeName.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (!IsHttpsUrl(url)) continue;
                    long sz = 0;
                    if (a.TryGetValue("size", out var sv) && sv != null) { try { sz = Convert.ToInt64(sv, CultureInfo.InvariantCulture); } catch { } }
                    if (sz > MaxInstallerBytes) continue;
                    r.AssetName = safeName;
                    r.AssetUrl = url;
                    r.AssetSize = sz;
                    break;
                }
                if (!IsHttpsUrl(r.HtmlUrl)) r.HtmlUrl = "";
                return r;
            }
            catch (WebException wex)
            {
                var hr = wex.Response as HttpWebResponse;
                if (hr != null && hr.StatusCode == HttpStatusCode.NotFound) error = "релизы ещё не опубликованы (404)";
                else error = wex.Message;
                return null;
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        /// <summary>Downloads the release installer asset into destPath with progress (0..100).</summary>
        public static bool DownloadAsset(ReleaseInfo r, string destPath, Action<int> progress, CancellationToken ct, out string error)
        {
            error = null;
            string tmp = null;
            try
            {
                if (r == null || !r.HasAsset) { error = "В релизе нет установщика."; return false; }
                if (!IsHttpsUrl(r.AssetUrl)) { error = "Недопустимая ссылка на установщик."; return false; }
                if (r.AssetSize > MaxInstallerBytes) { error = "Установщик слишком большой."; return false; }
                try { ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12; } catch { }
                tmp = destPath + "." + Guid.NewGuid().ToString("N") + ".part";
                var req = (HttpWebRequest)WebRequest.Create(r.AssetUrl);
                req.UserAgent = "Ultra/" + Settings.AppVersion;
                req.Timeout = 20000;
                req.ReadWriteTimeout = 30000;
                req.AllowAutoRedirect = true;
                using (ct.Register(() => { try { req.Abort(); } catch { } }))
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var src = resp.GetResponseStream())
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    if (resp.ContentLength > MaxInstallerBytes) { error = "Установщик слишком большой."; return false; }
                    long total = resp.ContentLength > 0 ? resp.ContentLength : r.AssetSize;
                    var buf = new byte[65536];
                    long got = 0;
                    int last = -1;
                    int n;
                    while ((n = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        fs.Write(buf, 0, n);
                        got += n;
                        if (got > MaxInstallerBytes) { error = "Установщик слишком большой."; return false; }
                        if (total > 0)
                        {
                            int pct = (int)Math.Min(100, got * 100 / total);
                            if (pct != last) { last = pct; progress?.Invoke(pct); }
                        }
                    }
                    fs.Flush();
                    if (resp.ContentLength > 0 && got != resp.ContentLength)
                    {
                        error = "Загрузка прервана: файл получен не полностью.";
                        return false;
                    }
                    if (r.AssetSize > 0 && got != r.AssetSize)
                    {
                        error = "Размер установщика не совпадает с указанным в релизе.";
                        return false;
                    }
                    if (got <= 0) { error = "Загружен пустой файл."; return false; }
                }
                ct.ThrowIfCancellationRequested();
                if (!IsValidInstaller(tmp, out error)) return false;
                try
                {
                    if (File.Exists(destPath)) File.Replace(tmp, destPath, null);
                    else File.Move(tmp, destPath);
                    tmp = null;
                }
                catch
                {
                    try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                    File.Move(tmp, destPath);
                    tmp = null;
                }
                return true;
            }
            catch (OperationCanceledException) { error = "Отменено"; return false; }
            catch (Exception ex)
            {
                error = ct.IsCancellationRequested ? "Отменено" : ex.Message;
                return false;
            }
            finally
            {
                if (tmp != null) { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
            }
        }

        /// <summary>Checks that the downloaded file is a PE executable and that an embedded Authenticode signature
        /// (when present) is intact. Unsigned files are allowed so local/self-built installers keep working.</summary>
        public static bool IsValidInstaller(string path, out string error)
        {
            error = null;
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length < 512) { error = "Файл установщика повреждён."; return false; }
                bool signed = false;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    var hdr = new byte[64];
                    if (fs.Read(hdr, 0, hdr.Length) < 64 || hdr[0] != (byte)'M' || hdr[1] != (byte)'Z')
                    {
                        error = "Файл не является исполняемым файлом Windows.";
                        return false;
                    }
                    int peOff = BitConverter.ToInt32(hdr, 0x3C);
                    if (peOff <= 0 || peOff > fi.Length - 24) { error = "Некорректный заголовок установщика."; return false; }
                    fs.Position = peOff;
                    var pe = new byte[24];
                    if (fs.Read(pe, 0, pe.Length) < pe.Length || pe[0] != (byte)'P' || pe[1] != (byte)'E' || pe[2] != 0 || pe[3] != 0)
                    {
                        error = "Некорректный заголовок установщика.";
                        return false;
                    }
                    int optSize = BitConverter.ToUInt16(pe, 20);
                    long optOff = (long)peOff + 24;
                    if (optSize < 120 || optOff + optSize > fi.Length) { error = "Некорректный заголовок установщика."; return false; }
                    fs.Position = optOff;
                    var opt = new byte[Math.Min(optSize, 256)];
                    int got = 0;
                    while (got < opt.Length) { int n = fs.Read(opt, got, opt.Length - got); if (n <= 0) break; got += n; }
                    int magic = got >= 2 ? BitConverter.ToUInt16(opt, 0) : 0;
                    bool pe32Plus = magic == 0x20B;
                    if (magic != 0x10B && !pe32Plus) { error = "Некорректный заголовок установщика."; return false; }
                    // Security data directory (index 4): non-zero size means an Authenticode signature is present.
                    int secDirOff = pe32Plus ? 112 + 4 * 8 : 96 + 4 * 8;
                    if (got < secDirOff + 8) { error = "Некорректный заголовок установщика."; return false; }
                    if (BitConverter.ToUInt32(opt, secDirOff + 4) != 0) signed = true;
                    // Section table: every section must lie inside the file (catches truncated downloads
                    // even for unsigned installers, where Authenticode cannot help).
                    int numSections = BitConverter.ToUInt16(pe, 6);
                    long secTable = optOff + optSize;
                    if (numSections <= 0 || numSections > 96 || secTable + numSections * 40L > fi.Length)
                    {
                        error = "Некорректный заголовок установщика.";
                        return false;
                    }
                    fs.Position = secTable;
                    var secs = new byte[numSections * 40];
                    int secGot = 0;
                    while (secGot < secs.Length) { int n = fs.Read(secs, secGot, secs.Length - secGot); if (n <= 0) break; secGot += n; }
                    if (secGot < secs.Length) { error = "Файл установщика повреждён."; return false; }
                    for (int i = 0; i < numSections; i++)
                    {
                        int b = i * 40;
                        long rawSize = BitConverter.ToUInt32(secs, b + 16);
                        long rawOff = BitConverter.ToUInt32(secs, b + 20);
                        if (rawSize > 0 && rawOff + rawSize > fi.Length)
                        {
                            error = "Файл установщика повреждён (неполный).";
                            return false;
                        }
                    }
                }
                if (!signed) return true; // unsigned installers are allowed; nothing to verify
                // Verify signed files off the critical path with a hard timeout: WinVerifyTrust can take
                // a long time on offline/restricted networks (it needs ~90 s to fail for some files here).
                int hr;
                try
                {
                    var verify = System.Threading.Tasks.Task.Run(() => WinVerifyTrustFile(path));
                    if (!verify.Wait(8000))
                    {
                        error = "Не удалось проверить цифровую подпись установщика (превышено время ожидания).";
                        return false;
                    }
                    hr = verify.Result;
                }
                catch (Exception ex) { error = "Не удалось проверить установщик: " + ex.Message; return false; }
                if (hr != 0 && hr != unchecked((int)0x800B0100) && hr != unchecked((int)0x800B0001) && hr != unchecked((int)0x800B0003))
                {
                    // Signed but tampered / invalid (or trust failure): refuse to run it.
                    error = "Цифровая подпись установщика недействительна (код 0x" + hr.ToString("X8") + ").";
                    return false;
                }
                return true;
            }
            catch (Exception ex) { error = "Не удалось проверить установщик: " + ex.Message; return false; }
        }

        // ---------- Authenticode (WinVerifyTrust) ----------
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = false)]
        private static extern int WinVerifyTrust(IntPtr hwnd, [MarshalAs(UnmanagedType.LPStruct)] Guid actionId, IntPtr data);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WintrustFileInfo
        {
            public int cbStruct;
            public IntPtr FilePath;
            public IntPtr hFile;
            public int dwFileSize;
            public IntPtr pgKnownSubject;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WintrustData
        {
            public int cbStruct;
            public IntPtr pPolicyCallbackData;
            public IntPtr pSIPClientData;
            public int dwUIChoice;
            public int fdwRevocationChecks;
            public int dwUnionChoice;
            public IntPtr pFile;
            public int dwStateAction;
            public IntPtr hWVTStateData;
            public IntPtr pwszURLReference;
            public int dwProvFlags;
            public int dwUIContext;
            public IntPtr pSignatureSettings;
        }

        private static int WinVerifyTrustFile(string path)
        {
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            IntPtr filePtr = IntPtr.Zero, dataPtr = IntPtr.Zero, pathPtr = IntPtr.Zero;
            try
            {
                pathPtr = Marshal.StringToCoTaskMemUni(path);
                var fi = new WintrustFileInfo { cbStruct = Marshal.SizeOf(typeof(WintrustFileInfo)), FilePath = pathPtr };
                filePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WintrustFileInfo)));
                Marshal.StructureToPtr(fi, filePtr, false);
                var wd = new WintrustData
                {
                    cbStruct = Marshal.SizeOf(typeof(WintrustData)),
                    dwUIChoice = 2,           // WTD_UI_NONE
                    fdwRevocationChecks = 0,  // WTD_REVOKE_NONE
                    dwUnionChoice = 1,        // WTD_CHOICE_FILE
                    pFile = filePtr,
                    dwStateAction = 1,        // WTD_STATEACTION_VERIFY
                    dwProvFlags = 0x1000 | 0x10 // WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_REVOCATION_CHECK_NONE (no network calls)
                };
                dataPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(WintrustData)));
                Marshal.StructureToPtr(wd, dataPtr, false);
                int hr = WinVerifyTrust(IntPtr.Zero, action, dataPtr);
                // Close the state handle.
                try
                {
                    var closeData = (WintrustData)Marshal.PtrToStructure(dataPtr, typeof(WintrustData));
                    closeData.dwStateAction = 2; // WTD_STATEACTION_CLOSE
                    Marshal.StructureToPtr(closeData, dataPtr, false);
                    WinVerifyTrust(IntPtr.Zero, action, dataPtr);
                }
                catch { }
                return hr;
            }
            catch { return 0; }
            finally
            {
                if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr);
                if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
                if (pathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(pathPtr);
            }
        }

        private static string Str(Dictionary<string, object> d, string k)
            => d.TryGetValue(k, out var v) && v != null ? Convert.ToString(v) : null;

        private static System.Collections.IEnumerable AsList(object o)
        {
            if (o is System.Collections.ArrayList al) return al;
            if (o is object[] arr) return arr;
            return new object[0];
        }
    }
}
