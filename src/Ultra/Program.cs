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
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12 | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls;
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

        private static void StartPipeServer()
        {
            var t = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(PipeName + ProfileSuffix(), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None))
                        {
                            server.WaitForConnection();
                            var list = new List<string>();
                            using (var sr = new StreamReader(server, Encoding.UTF8))
                            {
                                string line;
                                while ((line = sr.ReadLine()) != null) { if (line.Length > 0 && line != "--activate") list.Add(line); }
                            }
                            var arr = list.ToArray();
                            var m = _main;
                            if (m != null)
                            {
                                // Even with no file arguments ("--activate" only) the running window must come back
                                // (e.g. from the tray or minimized), so always forward.
                                try
                                {
                                    if (m.IsHandleCreated) m.BeginInvoke((Action)(() => m.HandleExternalArgs(arr)));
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
