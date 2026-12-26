using System;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace Ultra.Core
{
    /// <summary>Lightweight performance marks, enabled only when ULTRA_PERF=1 (or --perf) so normal runs do zero I/O.</summary>
    internal static class Perf
    {
        public static bool Enabled;
        private static readonly Stopwatch Watch = Stopwatch.StartNew();
        private static string _file;
        private static readonly object Sync = new object();

        public static void Init(bool force)
        {
            Enabled = force || Environment.GetEnvironmentVariable("ULTRA_PERF") == "1";
            if (!Enabled) return;
            try
            {
                _file = Environment.GetEnvironmentVariable("ULTRA_PERF_LOG");
                if (string.IsNullOrEmpty(_file)) _file = Path.Combine(Path.GetTempPath(), "ultra-perf.log");
                File.WriteAllText(_file, "Ultra perf log " + DateTime.Now.ToString("O") + Environment.NewLine, Encoding.UTF8);
            }
            catch { Enabled = false; }
        }

        public static double NowMs => Watch.Elapsed.TotalMilliseconds;

        public static void Mark(string name)
        {
            if (!Enabled) return;
            try
            {
                lock (Sync) File.AppendAllText(_file, $"{NowMs:0.0} ms\t{name}{Environment.NewLine}", Encoding.UTF8);
            }
            catch { }
        }

        public static void Mem(string label)
        {
            if (!Enabled) return;
            try
            {
                using (var p = Process.GetCurrentProcess())
                {
                    p.Refresh();
                    lock (Sync) File.AppendAllText(_file, $"{NowMs:0.0} ms\t{label}\tWS={p.WorkingSet64 / 1048576.0:0.0}MB Private={p.PrivateMemorySize64 / 1048576.0:0.0}MB{Environment.NewLine}", Encoding.UTF8);
                }
            }
            catch { }
        }
    }
}
