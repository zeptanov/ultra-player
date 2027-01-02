using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Ultra.Controls;

namespace Ultra.Core
{
    /// <summary>
    /// Local control channel for automation (MCP server, scripts): a line-delimited JSON request/response
    /// over a named pipe. Disabled by default (Settings.McpServer, switchable in Settings → Окно и Проводник)
    /// or forced with ULTRA_MCP=1 / ULTRA_MCP=0 for an isolated profile. The pipe ACL is restricted to the
    /// current Windows user.
    /// Request:  {"id":1,"cmd":"status"}\n
    /// Response: {"id":1,"ok":true,"result":{...}}\n   or   {"id":1,"ok":false,"error":"..."}\n
    /// </summary>
    internal sealed class McpServer
    {
        private const string PipePrefix = "UltraMediaPlayer.Mcp";
        private const int MaxRequestChars = 64 * 1024;
        private const int MaxJsonChars = 1024 * 1024;
        private static Thread _thread;
        private static volatile bool _run;
        private static NamedPipeServerStream _listener;
        private static NamedPipeServerStream _active;
        private static readonly object _gate = new object();

        /// <summary>Pipe ACL that grants full control to the current user only. Returns null when the SID is unavailable.</summary>
        internal static PipeSecurity CreateUserPipeSecurity()
        {
            try
            {
                var sid = WindowsIdentity.GetCurrent().User;
                if (sid == null) return null;
                var ps = new PipeSecurity();
                ps.AddAccessRule(new PipeAccessRule(sid, PipeAccessRights.FullControl, AccessControlType.Allow));
                return ps;
            }
            catch { return null; }
        }

        private static NamedPipeServerStream CreatePipe()
        {
            var security = CreateUserPipeSecurity();
            return security != null
                ? new NamedPipeServerStream(PipeName(), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, security)
                : new NamedPipeServerStream(PipeName(), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.None);
        }

        /// <summary>Reads one line without letting a client send an unbounded string. Returns null at EOF.</summary>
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

        public static bool IsEnabled
        {
            get
            {
                try
                {
                    var env = Environment.GetEnvironmentVariable("ULTRA_MCP");
                    if (env == "1") return true;
                    if (env == "0") return false;
                    return Settings.Current != null && Settings.Current.McpServer;
                }
                catch { return false; }
            }
        }

        private static string PipeName()
        {
            var p = Environment.GetEnvironmentVariable("ULTRA_PROFILE");
            return PipePrefix + (string.IsNullOrEmpty(p) ? "" : "." + p);
        }

        /// <summary>Starts or stops the listener to match the current setting.</summary>
        public static void Sync(MainForm main)
        {
            if (main == null) return;
            bool want = IsEnabled;
            if (want && !_run) Start();
            else if (!want && _run) Stop();
        }

        private static void Start()
        {
            lock (_gate)
            {
                if (_run) return;
                _run = true;
                _thread = new Thread(Loop) { IsBackground = true, Name = "ultra-mcp" };
                _thread.Start();
            }
        }

        private static void Stop()
        {
            Thread t;
            NamedPipeServerStream s, active;
            lock (_gate)
            {
                if (!_run) return;
                _run = false;
                t = _thread; _thread = null;
                s = _listener;
                active = _active;
                _listener = null;
                _active = null;
            }
            // Closing the pending/active instances releases WaitForConnection/ReadLine so the loop
            // exits and the pipe disappears immediately when the toggle is switched off.
            try { if (s != null) s.Dispose(); } catch { }
            try { if (active != null) active.Dispose(); } catch { }
            try { if (t != null && t != Thread.CurrentThread) t.Join(1500); } catch { }
        }

        /// <summary>Stops the listener (called on shutdown).</summary>
        public static void StopNow() { Stop(); }

        private static void Loop()
        {
            while (_run)
            {
                NamedPipeServerStream server = null;
                try
                {
                    server = CreatePipe();
                    lock (_gate)
                    {
                        if (!_run) { server.Dispose(); break; }
                        _listener = server;
                    }
                    server.WaitForConnection();
                    lock (_gate)
                    {
                        if (!_run) break;
                        _listener = null;
                        _active = server;
                    }
                    using (var sr = new StreamReader(server, new UTF8Encoding(false), false, 65536, true))
                    using (var sw = new StreamWriter(server, new UTF8Encoding(false), 65536, true) { AutoFlush = true })
                    {
                        while (_run)
                        {
                            string line = ReadLineLimited(sr, MaxRequestChars, out bool tooLong);
                            if (line == null) break;
                            if (tooLong)
                            {
                                sw.WriteLine(Error(new JavaScriptSerializer { MaxJsonLength = MaxJsonChars }, null, "request too large"));
                                break;
                            }
                            if (line.Trim().Length == 0) continue;
                            string resp = Handle(line);
                            if (!_run) break;
                            sw.WriteLine(resp);
                        }
                    }
                }
                catch
                {
                    if (!_run) break;
                    Thread.Sleep(100);
                }
                finally
                {
                    lock (_gate)
                    {
                        if (ReferenceEquals(_listener, server)) _listener = null;
                        if (ReferenceEquals(_active, server)) _active = null;
                    }
                    try { if (server != null) server.Dispose(); } catch { }
                }
            }
        }

        /// <summary>Handles one JSON request line. Runs on the pipe thread; UI work is marshalled to the UI thread.</summary>
        private static string Handle(string line)
        {
            var ser = new JavaScriptSerializer { MaxJsonLength = MaxJsonChars };
            string id = null;
            try
            {
                var req = ser.DeserializeObject(line) as Dictionary<string, object>;
                if (req == null) return Error(ser, null, "invalid request");
                if (req.ContainsKey("id")) id = Convert.ToString(req["id"]);
                string cmd = req.ContainsKey("cmd") ? Convert.ToString(req["cmd"]) ?? "" : "";
                var args = req.ContainsKey("args") && req["args"] is Dictionary<string, object> d ? d : new Dictionary<string, object>();

                var main = Program.MainInstance;
                if (main == null || main.IsDisposed)
                {
                    // The form may still be starting: wait briefly so a quick first command is not lost.
                    var deadline = DateTime.UtcNow.AddSeconds(6);
                    while ((main == null || main.IsDisposed) && DateTime.UtcNow < deadline) { Thread.Sleep(80); main = Program.MainInstance; }
                }
                if (main == null || main.IsDisposed) return Error(ser, id, "Ultra is not ready (window not created yet)");

                var res = main.RunMcpCommand(cmd, args);
                return ser.Serialize(new Dictionary<string, object> { { "id", id }, { "ok", true }, { "result", res } });
            }
            catch (Exception ex)
            {
                return Error(ser, id, ex.Message);
            }
        }

        private static string Error(JavaScriptSerializer ser, string id, string msg)
        {
            try { return ser.Serialize(new Dictionary<string, object> { { "id", id }, { "ok", false }, { "error", msg ?? "error" } }); }
            catch { return "{\"ok\":false,\"error\":\"serialization error\"}\n"; }
        }
    }
}
