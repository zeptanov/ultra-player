using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace Ultra.Core
{
    internal sealed class RecentEntry
    {
        public string Source { get; set; }
        public string Title { get; set; }
        public string Url { get; set; }
        public bool IsOnline { get; set; }
        public bool IsVideo { get; set; }
        public long Timestamp { get; set; }
    }

    /// <summary>Recently opened files/URLs and per-file playback positions. Stored locally only.</summary>
    internal static class Store
    {
        private static readonly object Sync = new object();
        public static List<RecentEntry> Recent { get; private set; } = new List<RecentEntry>();
        public static Dictionary<string, double> Positions { get; private set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public static Dictionary<string, double> Durations { get; private set; } = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

        private static string RecentPath => Path.Combine(Settings.Current.DataDir, "recent.json");
        private static string PositionsPath => Path.Combine(Settings.Current.DataDir, "positions.json");
        private static string DurationsPath => Path.Combine(Settings.Current.DataDir, "durations.json");

        private const int MaxJsonChars = 4 * 1024 * 1024;
        private const long MaxFileBytes = 8 * 1024 * 1024;

        private static string ReadJsonLimited(string path)
        {
            var fi = new FileInfo(path);
            if (!fi.Exists || fi.Length <= 0 || fi.Length > MaxFileBytes) return null;
            return File.ReadAllText(path, Encoding.UTF8);
        }

        public static void Load()
        {
            lock (Sync)
            {
                try
                {
                    var ser = new JavaScriptSerializer { MaxJsonLength = MaxJsonChars };
                    string txt = ReadJsonLimited(RecentPath);
                    if (txt != null)
                        Recent = ser.Deserialize<List<RecentEntry>>(txt) ?? new List<RecentEntry>();
                    txt = ReadJsonLimited(PositionsPath);
                    if (txt != null)
                        Positions = new Dictionary<string, double>(ser.Deserialize<Dictionary<string, double>>(txt) ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
                    txt = ReadJsonLimited(DurationsPath);
                    if (txt != null)
                        Durations = new Dictionary<string, double>(ser.Deserialize<Dictionary<string, double>>(txt) ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex) { Settings.LogError("store load failed", ex); }
            }
        }

        public static void SaveRecent()
        {
            lock (Sync)
            {
                try
                {
                    var ser = new JavaScriptSerializer { MaxJsonLength = MaxJsonChars };
                    Settings.AtomicWrite(RecentPath, ser.Serialize(Recent));
                }
                catch (Exception ex) { Settings.LogError("recent save failed", ex); }
            }
        }

        public static void SavePositions()
        {
            lock (Sync)
            {
                try
                {
                    var ser = new JavaScriptSerializer { MaxJsonLength = MaxJsonChars };
                    Settings.AtomicWrite(PositionsPath, ser.Serialize(Positions));
                    Settings.AtomicWrite(DurationsPath, ser.Serialize(Durations));
                }
                catch (Exception ex) { Settings.LogError("positions save failed", ex); }
            }
        }

        public static void AddRecent(MediaItem item)
        {
            if (item == null) return;
            if (!item.IsOnline && !File.Exists(item.Source)) return;
            lock (Sync)
            {
                Recent.RemoveAll(r => string.Equals(r.Source, item.Source, StringComparison.OrdinalIgnoreCase));
                Recent.Insert(0, new RecentEntry
                {
                    Source = item.Source,
                    Title = item.Title,
                    Url = item.Url,
                    IsOnline = item.IsOnline,
                    IsVideo = item.Kind != MediaKind.Audio,
                    Timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                });
                if (Recent.Count > 60) Recent.RemoveRange(60, Recent.Count - 60);
            }
            SaveRecent();
        }

        public static void RemoveRecent(RecentEntry e)
        {
            lock (Sync) Recent.Remove(e);
            SaveRecent();
        }

        public static void ClearRecent()
        {
            lock (Sync) Recent.Clear();
            SaveRecent();
        }

        public static void SetPosition(string key, double seconds)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (Sync)
            {
                if (seconds < 3) Positions.Remove(key);
                else { Positions[key] = Math.Round(seconds, 1); }
            }
        }

        public static double GetPosition(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            lock (Sync) return Positions.TryGetValue(key, out var v) ? v : 0;
        }

        public static void SetDuration(string key, double seconds)
        {
            if (string.IsNullOrEmpty(key) || seconds <= 0) return;
            lock (Sync) Durations[key] = Math.Round(seconds, 2);
        }

        public static double GetDuration(string key)
        {
            if (string.IsNullOrEmpty(key)) return 0;
            lock (Sync) return Durations.TryGetValue(key, out var v) ? v : 0;
        }

        /// <summary>Playback reached the end: the history bar shows 100% watched, but the file
        /// is not resumed — the next open starts from the beginning.</summary>
        public static void MarkCompleted(string key, double duration)
        {
            if (string.IsNullOrEmpty(key)) return;
            lock (Sync)
            {
                if (duration > 0)
                {
                    double d = Math.Round(duration, 2);
                    Durations[key] = d;
                    Positions[key] = d;
                }
                else Positions.Remove(key);
            }
        }

        public static void RemovePosition(string key)
        {
            lock (Sync) Positions.Remove(key);
        }

        public static void PrunePositions()
        {
            lock (Sync)
            {
                var drop = Positions.Keys.Where(k => !k.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !File.Exists(k)).ToList();
                foreach (var k in drop) Positions.Remove(k);
                var dropDur = Durations.Keys.Where(k => !k.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !File.Exists(k)).ToList();
                foreach (var k in dropDur) Durations.Remove(k);
            }
        }
    }
}
