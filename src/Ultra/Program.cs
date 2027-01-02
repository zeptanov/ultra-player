using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Ultra.Controls;
using Ultra.Core;
using Ultra.UI;

namespace Ultra
{
    internal static class Program
    {
        private const string MutexName = "Local\\UltraMediaPlayer.SingleInstance";
        private const string PipeName = "UltraMediaPlayer.Pipe";
        private static volatile MainForm _main;

        /// <summary>Running main window (used by the local MCP control channel).</summary>
        public static MainForm MainInstance => _main;

        // Optional profile suffix (ULTRA_PROFILE=<name>) plus ULTRA_DATA_DIR (see Settings.ResolveDataDir):
        // lets a second, isolated instance run next to the main one (tests, portable setups).
        private static string ProfileSuffix()
        {
            var p = Environment.GetEnvironmentVariable("ULTRA_PROFILE");
            return string.IsNullOrEmpty(p) ? "" : "." + p;
        }

        [STAThread]
        private static void Main(string[] args)
        {
            bool perf = false;
            if (args != null) foreach (var a in args) if (a == "--perf") perf = true;
            Perf.Init(perf);
            Perf.Mark("process start");
            try
            {
                // TLS 1.2 only: TLS 1.0/1.1 are deprecated and vulnerable to downgrade attacks.
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                ServicePointManager.DefaultConnectionLimit = 8;
            }
            catch { }

            bool createdNew;
            using (var mutex = new Mutex(true, MutexName + ProfileSuffix(), out createdNew))
            {
                if (!createdNew)
                {
                    SendArgsToExisting(args);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += (s, e) => LogCrash("UI", e.Exception);
                AppDomain.CurrentDomain.UnhandledException += (s, e) => LogCrash("Domain", e.ExceptionObject as Exception);

                try
                {
                    using (var g = Graphics.FromHwnd(IntPtr.Zero)) Ui.Scale = g.DpiX / 96f;
                }
                catch { }

                Settings.Load();
                Store.Load();
                Theme.Apply(Settings.Current);
                try { if (Settings.Current.RegisterFiles) Assoc.EnsureRegisteredIfMissing(); } catch { }
                // Auto-cleanup of the transcription cache runs off the UI thread so startup stays instant.
                try
                {
                    if (Settings.Current.TranscribeAutoClean)
                        System.Threading.ThreadPool.QueueUserWorkItem(_ => { try { TinyAsr.CleanupOldCache(); } catch { } });
                }
                catch { }
                Perf.Mark("settings loaded");

                StartPipeServer();
                _main = new MainForm(args);
                try { McpServer.Sync(_main); } catch { }
                Application.Run(_main);
                try { McpServer.StopNow(); } catch { }
                _main = null;
                GC.KeepAlive(mutex);
            }
        }

        // Limits for the single-instance argument channel: a hostile local process must not be able
        // to make the listener allocate unbounded strings or forward an excessive argument list.
        private const int MaxPipeLineChars = 8192;
        private const int MaxPipeArgs = 64;
        private const int MaxPipeTotalChars = 512 * 1024;

        private static NamedPipeServerStream CreatePipeServer()
        {
            // Restrict the pipe ACL to the current user so other sessions cannot inject arguments.
            var security = McpServer.CreateUserPipeSecurity();
            return security != null
                ? new NamedPipeServerStream(PipeName + ProfileSuffix(), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, security)
                : new NamedPipeServerStream(PipeName + ProfileSuffix(), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None);
        }

        /// <summary>Reads one line without letting the peer send an unbounded string. Returns null at EOF.</summary>
        private static string ReadLineLimited(TextReader reader, int maxChars, out bool tooLong)
        {
            tooLong = false;
            var sb = new StringBuilder(Math.Min(256, maxChars));
            bool any = false;
            int c;
            while ((c = reader.Read()) >= 0)
            {
                any = true;
                if (c == '\n') break;
                if (c == '\r') continue;
                if (sb.Length < maxChars) sb.Append((char)c);
                else tooLong = true;
            }
            return any ? sb.ToString() : null;
        }

        private static void StartPipeServer()
        {
            var t = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using (var server = CreatePipeServer())
                        {
                            server.WaitForConnection();
                            var list = new List<string>();
                            int totalChars = 0;
                            using (var sr = new StreamReader(server, Encoding.UTF8))
                            {
                                while (true)
                                {
                                    string line = ReadLineLimited(sr, MaxPipeLineChars, out bool tooLong);
                                    if (line == null) break;
                                    if (tooLong) break; // drop oversized lines and close the connection
                                    if (line.Length == 0 || line == "--activate") continue;
                                    totalChars += line.Length;
                                    if (list.Count >= MaxPipeArgs || totalChars > MaxPipeTotalChars) break;
                                    list.Add(line);
                                }
                            }
                            var arr = list.ToArray();
                            var m = _main;
                            if (m != null)
                            {
                                // Even with no file arguments ("--activate" only) the running window must come back
                                // (e.g. from the tray or minimized), so always forward.
                                try
                                {
                                    if (m.IsHandleCreated && !m.IsDisposed) m.BeginInvoke((Action)(() => { try { m.HandleExternalArgs(arr); } catch { } }));
                                }
                                catch { }
                            }
                        }
                    }
                    catch
                    {
                        Thread.Sleep(250);
                    }
                }
            }) { IsBackground = true, Name = "ultra-pipe" };
            t.Start();
        }

        private static void SendArgsToExisting(string[] args)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName + ProfileSuffix(), PipeDirection.Out))
                {
                    client.Connect(1500);
                    using (var sw = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true })
                    {
                        if (args == null || args.Length == 0) sw.WriteLine("--activate");
                        else foreach (var a in args) { if (!string.IsNullOrEmpty(a) && a != "--perf" && a != "--minimized") sw.WriteLine(a); }
                    }
                }
            }
            catch { }
        }

        private static void LogCrash(string source, Exception ex)
        {
            try
            {
                if (ex == null) return;
                string dir = Settings.Current != null && !string.IsNullOrEmpty(Settings.Current.DataDir)
                    ? Settings.Current.DataDir
                    : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ultra");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "crash.log"), $"[{DateTime.Now:O}] {source}: {ex}{Environment.NewLine}{Environment.NewLine}", Encoding.UTF8);
            }
            catch { }
        }
    }
}
