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

        private static string RecentPath => Path.Combine(Settings.Current.DataDir, "recent.json");
        private static string PositionsPath => Path.Combine(Settings.Current.DataDir, "positions.json");

        public static void Load()
        {
            lock (Sync)
            {
                try
                {
                    var ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };
                    if (File.Exists(RecentPath))
                        Recent = ser.Deserialize<List<RecentEntry>>(File.ReadAllText(RecentPath, Encoding.UTF8)) ?? new List<RecentEntry>();
                    if (File.Exists(PositionsPath))
                        Positions = new Dictionary<string, double>(ser.Deserialize<Dictionary<string, double>>(File.ReadAllText(PositionsPath, Encoding.UTF8)) ?? new Dictionary<string, double>(), StringComparer.OrdinalIgnoreCase);
                }
                catch { }
            }
        }

        public static void SaveRecent()
        {
            lock (Sync)
            {
                try
                {
                    var ser = new JavaScriptSerializer();
                    Settings.AtomicWrite(RecentPath, ser.Serialize(Recent));
                }
                catch { }
            }
        }

        public static void SavePositions()
        {
            lock (Sync)
            {
                try
                {
                    var ser = new JavaScriptSerializer();
                    Settings.AtomicWrite(PositionsPath, ser.Serialize(Positions));
                }
                catch { }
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
            }
        }
    }
}
