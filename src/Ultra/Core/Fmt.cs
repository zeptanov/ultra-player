using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Ultra.Core
{
    internal static class ZipExtract
    {
        private const long MaxEntryBytes = 512L * 1024 * 1024;
        private const long MaxTotalBytes = 1024L * 1024 * 1024;

        public static void ExtractZip(string zipPath, string destDir, Func<string, bool> filter, System.Threading.CancellationToken ct)
        {
            Directory.CreateDirectory(destDir);
            // Trailing separator anchors the prefix check: without it "C:\dest-evil" would pass for "C:\dest".
            string destFull = Path.GetFullPath(destDir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string destPrefix = destFull + Path.DirectorySeparatorChar;
            long total = 0;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (entry.FullName.EndsWith("/") || entry.FullName.EndsWith("\\")) continue;
                    if (filter != null && !filter(entry.FullName)) continue;
                    string target;
                    try { target = Path.GetFullPath(Path.Combine(destFull, entry.FullName)); }
                    catch { continue; } // invalid characters or malformed path → skip the entry
                    if (!target.StartsWith(destPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.Length > MaxEntryBytes) throw new InvalidDataException("Zip entry is too large: " + entry.Name);
                    total += entry.Length;
                    if (total > MaxTotalBytes) throw new InvalidDataException("Zip archive is too large to extract.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    entry.ExtractToFile(target, true);
                }
            }
        }
    }

    internal static class Fmt
    {
        public static string Time(double seconds)
        {
            if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
            long s = (long)Math.Floor(seconds);
            long h = s / 3600, m = (s % 3600) / 60, sec = s % 60;
            return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m}:{sec:00}";
        }

        public static string Size(long bytes)
        {
            if (bytes <= 0) return "";
            double v = bytes;
            string[] u = { "Б", "КБ", "МБ", "ГБ", "ТБ" };
            int i = 0;
            while (v >= 1024 && i < u.Length - 1) { v /= 1024; i++; }
            return v >= 100 ? $"{v:0} {u[i]}" : v >= 10 ? $"{v:0.0} {u[i]}" : $"{v:0.00} {u[i]}";
        }

        public static string Ago(long unixSeconds)
        {
            if (unixSeconds <= 0) return "";
            var t = DateTimeOffset.FromUnixTimeSeconds(unixSeconds).ToLocalTime();
            var span = DateTimeOffset.Now - t;
            if (span.TotalMinutes < 1) return "только что";
            if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} мин назад";
            if (span.TotalHours < 24 && t.Date == DateTime.Today) return $"сегодня, {t:HH:mm}";
            if (t.Date == DateTime.Today.AddDays(-1)) return $"вчера, {t:HH:mm}";
            if (t.Year == DateTime.Now.Year) return t.ToString("d MMM, HH:mm");
            return t.ToString("d MMM yyyy");
        }
    }
}
