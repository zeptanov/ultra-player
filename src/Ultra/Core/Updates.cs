using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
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
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
                var req = (HttpWebRequest)WebRequest.Create(ApiLatest);
                req.UserAgent = "Ultra/" + currentVersion + " (Windows; release check)";
                req.Accept = "application/vnd.github+json";
                req.Timeout = 15000;
                req.ReadWriteTimeout = 15000;
                req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    body = sr.ReadToEnd();
                var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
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
                    if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                        name.IndexOf("Setup", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        r.AssetName = name;
                        r.AssetUrl = url;
                        long sz = 0;
                        if (a.TryGetValue("size", out var sv) && sv != null) { try { sz = Convert.ToInt64(sv, CultureInfo.InvariantCulture); } catch { } }
                        r.AssetSize = sz;
                        break;
                    }
                }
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
            try
            {
                if (r == null || !r.HasAsset) { error = "В релизе нет установщика."; return false; }
                string tmp = destPath + ".part";
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                var req = (HttpWebRequest)WebRequest.Create(r.AssetUrl);
                req.UserAgent = "Ultra/" + Settings.AppVersion;
                req.Timeout = 20000;
                req.ReadWriteTimeout = 30000;
                req.AllowAutoRedirect = true;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var src = resp.GetResponseStream())
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                {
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
                        if (total > 0)
                        {
                            int pct = (int)Math.Min(100, got * 100 / total);
                            if (pct != last) { last = pct; progress?.Invoke(pct); }
                        }
                    }
                }
                try { if (File.Exists(destPath)) File.Delete(destPath); } catch { }
                File.Move(tmp, destPath);
                return true;
            }
            catch (OperationCanceledException) { error = "Отменено"; return false; }
            catch (Exception ex) { error = ex.Message; return false; }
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
