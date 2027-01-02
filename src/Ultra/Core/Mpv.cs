using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace Ultra.Core
{
    /// <summary>
    /// Thin wrapper around libmpv-2.dll (client API, C ABI). All calls are thread-safe as
    /// guaranteed by libmpv. Events are pumped on a dedicated thread.
    /// </summary>
    internal sealed unsafe class Mpv : IDisposable
    {
        private const string Dll = "libmpv-2.dll";

        public const int FORMAT_NONE = 0;
        public const int FORMAT_STRING = 1;
        public const int FORMAT_NODE_ARRAY = 7;
        public const int FORMAT_NODE_MAP = 8;
        public const int FORMAT_FLAG = 3;
        public const int FORMAT_INT64 = 4;
        public const int FORMAT_DOUBLE = 5;

        public const int EV_NONE = 0;
        public const int EV_SHUTDOWN = 1;
        public const int EV_LOG_MESSAGE = 2;
        public const int EV_START_FILE = 6;
        public const int EV_END_FILE = 7;
        public const int EV_FILE_LOADED = 8;
        public const int EV_VIDEO_RECONFIG = 17;
        public const int EV_AUDIO_RECONFIG = 18;
        public const int EV_SEEK = 20;
        public const int EV_PLAYBACK_RESTART = 21;
        public const int EV_PROPERTY_CHANGE = 22;

        public const int ERR_LOADING_FAILED = -13;
        public const int ERR_AO_INIT_FAILED = -14;
        public const int ERR_VO_INIT_FAILED = -15;
        public const int ERR_NOTHING_TO_PLAY = -16;
        public const int ERR_UNKNOWN_FORMAT = -17;

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_create();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_initialize(IntPtr ctx);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void mpv_terminate_destroy(IntPtr ctx);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void mpv_wakeup(IntPtr ctx);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_set_option_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_set_property_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string data);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_get_property_string(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void mpv_free(IntPtr data);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_command_node(IntPtr ctx, MpvNode* args, MpvNode* result);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void mpv_free_node_contents(MpvNode* node);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_observe_property(IntPtr ctx, ulong replyUserdata, [MarshalAs(UnmanagedType.LPUTF8Str)] string name, int format);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern void mpv_set_wakeup_callback(IntPtr ctx, WakeupCallback cb, IntPtr data);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_wait_event(IntPtr ctx, double timeout);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern int mpv_request_log_messages(IntPtr ctx, [MarshalAs(UnmanagedType.LPUTF8Str)] string minLevel);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern ulong mpv_client_api_version();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)] private static extern IntPtr mpv_error_string(int error);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void WakeupCallback(IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        public struct MpvNode { public MpvNodeUnion U; public int Format; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MpvNodeList { public int Num; public IntPtr Values; public IntPtr Keys; }

        [StructLayout(LayoutKind.Explicit)]
        public struct MpvNodeUnion
        {
            [FieldOffset(0)] public IntPtr Str;
            [FieldOffset(0)] public int Flag;
            [FieldOffset(0)] public long Int64;
            [FieldOffset(0)] public double Double;
            [FieldOffset(0)] public IntPtr List;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MpvEvent { public int EventId; public int Error; public ulong ReplyUserdata; public IntPtr Data; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MpvEventProperty { public IntPtr Name; public int Format; public IntPtr Data; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MpvEventEndFile { public int Reason; public int Error; public long PlaylistEntryId; public long PlaylistInsertId; public int PlaylistInsertNumEntries; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MpvEventLogMessage { public IntPtr Prefix; public IntPtr Level; public IntPtr Text; public int LogLevel; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MpvEventStartFile { public long PlaylistEntryId; }

        private IntPtr _ctx;
        private GCHandle _wakeHandle;
        private WakeupCallback _wakeCallback;
        private Thread _thread;
        private volatile bool _stopping;
        private readonly ManualResetEventSlim _wake = new ManualResetEventSlim(false);

        public event Action<int, int> SimpleEvent;         // eventId, error
        public event Action<int, int> EndFileEvent;        // reason, error
        public event Action<string, int> PropertyChanged;  // name, format
        public event Action<string> LogLine;               // formatted

        public bool IsValid => _ctx != IntPtr.Zero;

        public static ulong ApiVersion() => mpv_client_api_version();
        public static string ErrorString(int error)
        {
            try { IntPtr p = mpv_error_string(error); return p == IntPtr.Zero ? error.ToString() : Utf8(p); }
            catch { return error.ToString(); }
        }

        private static string Utf8(IntPtr p)
        {
            if (p == IntPtr.Zero) return "";
            int len = 0;
            while (Marshal.ReadByte(p, len) != 0) len++;
            if (len == 0) return "";
            var buf = new byte[len];
            Marshal.Copy(p, buf, 0, len);
            return System.Text.Encoding.UTF8.GetString(buf);
        }

        /// <summary>Creates the mpv instance, applies options via callback, initializes the core and starts the event loop.</summary>
        public void Start(Action<Mpv> configure)
        {
            _ctx = mpv_create();
            if (_ctx == IntPtr.Zero) throw new InvalidOperationException("Не удалось создать экземпляр libmpv.");
            try
            {
                configure?.Invoke(this);
                int r = mpv_initialize(_ctx);
                if (r < 0) throw new InvalidOperationException("Ядро libmpv не инициализировано: " + ErrorString(r));
            }
            catch
            {
                try { mpv_terminate_destroy(_ctx); } catch { }
                _ctx = IntPtr.Zero;
                throw;
            }
            _wakeCallback = OnWakeup;
            _wakeHandle = GCHandle.Alloc(this, GCHandleType.Weak);
            mpv_set_wakeup_callback(_ctx, _wakeCallback, GCHandle.ToIntPtr(_wakeHandle));
            _thread = new Thread(EventLoop) { IsBackground = true, Name = "mpv-events" };
            _thread.Start();
        }

        private static void OnWakeup(IntPtr data)
        {
            try
            {
                var h = GCHandle.FromIntPtr(data);
                if (h.IsAllocated && h.Target is Mpv m) m._wake.Set();
            }
            catch { }
        }

        private void EventLoop()
        {
            while (!_stopping)
            {
                IntPtr ctx = _ctx;
                if (ctx == IntPtr.Zero) break;
                IntPtr evPtr = mpv_wait_event(ctx, 0.25);
                if (evPtr == IntPtr.Zero) continue;
                var ev = (MpvEvent*)evPtr;
                if (ev->EventId == EV_NONE) continue;

                if (ev->EventId == EV_LOG_MESSAGE && ev->Data != IntPtr.Zero)
                {
                    var lm = (MpvEventLogMessage*)ev->Data;
                    try
                    {
                        string line = $"[{Utf8(lm->Level)}] {Utf8(lm->Prefix)}: {Utf8(lm->Text)}";
                        LogLine?.Invoke(line);
                    }
                    catch { }
                    continue;
                }
                if (ev->EventId == EV_PROPERTY_CHANGE && ev->Data != IntPtr.Zero)
                {
                    var p = (MpvEventProperty*)ev->Data;
                    string name = Utf8(p->Name);
                    try { PropertyChanged?.Invoke(name, p->Format); } catch { }
                    continue;
                }
                if (ev->EventId == EV_END_FILE && ev->Data != IntPtr.Zero)
                {
                    var ef = (MpvEventEndFile*)ev->Data;
                    try { EndFileEvent?.Invoke(ef->Reason, ef->Error); } catch { }
                    continue;
                }
                if (ev->EventId == EV_SHUTDOWN)
                {
                    try { SimpleEvent?.Invoke(EV_SHUTDOWN, 0); } catch { }
                    break;
                }
                try { SimpleEvent?.Invoke(ev->EventId, ev->Error); } catch { }
            }
        }

        public int Option(string name, string value) => mpv_set_option_string(_ctx, name, value);
        public int Set(string name, string value) => mpv_set_property_string(_ctx, name, value);
        public int SetFlag(string name, bool v) => mpv_set_property_string(_ctx, name, v ? "yes" : "no");
        public int SetInt(string name, long v) => mpv_set_property_string(_ctx, name, v.ToString(CultureInfo.InvariantCulture));
        public int SetDouble(string name, double v) => mpv_set_property_string(_ctx, name, v.ToString("0.######", CultureInfo.InvariantCulture));

        public string Get(string name)
        {
            IntPtr ctx = _ctx;
            if (ctx == IntPtr.Zero) return null;
            IntPtr p = mpv_get_property_string(ctx, name);
            if (p == IntPtr.Zero) return null;
            try { return Utf8(p); }
            finally { mpv_free(p); }
        }

        public double GetDouble(string name, double fallback = 0)
        {
            string s = Get(name);
            return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        }

        public long GetLong(string name, long fallback = 0)
        {
            string s = Get(name);
            return long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        }

        public void Observe(string name, int format, ulong userdata = 0) => mpv_observe_property(_ctx, userdata, name, format);
        public void RequestLogLevel(string level) => mpv_request_log_messages(_ctx, level);

        public int Command(params string[] args)
        {
            IntPtr ctx = _ctx;
            if (ctx == IntPtr.Zero) return -3;
            int n = args.Length;
            var allocs = new IntPtr[n];
            MpvNode* values = stackalloc MpvNode[n];
            try
            {
                for (int i = 0; i < n; i++)
                {
                    // mpv expects NUL-terminated UTF-8 strings in MPV_FORMAT_STRING nodes.
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(args[i] ?? "");
                    IntPtr p = Marshal.AllocHGlobal(bytes.Length + 1);
                    if (bytes.Length > 0) Marshal.Copy(bytes, 0, p, bytes.Length);
                    Marshal.WriteByte(p, bytes.Length, 0);
                    allocs[i] = p;
                    values[i].Format = FORMAT_STRING;
                    values[i].U.Str = p;
                }
                // mpv_command_node takes ONE mpv_node of format MPV_FORMAT_NODE_ARRAY pointing to a node list.
                MpvNodeList list;
                list.Num = n;
                list.Values = (IntPtr)values;
                list.Keys = IntPtr.Zero;
                MpvNode root;
                root.Format = 7; // MPV_FORMAT_NODE_ARRAY
                root.U.List = (IntPtr)(&list);
                MpvNode result;
                result.Format = FORMAT_NONE;
                result.U.Str = IntPtr.Zero;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                int r = mpv_command_node(ctx, &root, &result);
                if (sw.ElapsedMilliseconds > 40) Ultra.Core.Perf.Mark($"mpv slow command '{args[0]}' {sw.ElapsedMilliseconds} ms");
                if (result.Format != FORMAT_NONE) mpv_free_node_contents(&result);
                return r;
            }
            finally
            {
                for (int i = 0; i < n; i++) if (allocs[i] != IntPtr.Zero) Marshal.FreeHGlobal(allocs[i]);
            }
        }

        /// <summary>Calls loadfile with per-file options passed as a MPV_FORMAT_NODE_MAP.
        /// The plain string form of the options argument splits values on commas, which breaks
        /// HTTP header lists, so options must go through a node map instead.</summary>
        public int LoadFile(string url, string flags, int index, IDictionary<string, string> options)
        {
            IntPtr ctx = _ctx;
            if (ctx == IntPtr.Zero) return -3;
            var allocs = new List<IntPtr>();
            int nodeSize = Marshal.SizeOf(typeof(MpvNode));
            try
            {
                Func<string, IntPtr> allocStr = s =>
                {
                    byte[] bytes = System.Text.Encoding.UTF8.GetBytes(s ?? "");
                    IntPtr p = Marshal.AllocHGlobal(bytes.Length + 1);
                    if (bytes.Length > 0) Marshal.Copy(bytes, 0, p, bytes.Length);
                    Marshal.WriteByte(p, bytes.Length, 0);
                    allocs.Add(p);
                    return p;
                };
                int count = 4 + (options != null && options.Count > 0 ? 1 : 0);
                IntPtr keys = Marshal.AllocHGlobal(IntPtr.Size * count); allocs.Add(keys);
                IntPtr vals = Marshal.AllocHGlobal(nodeSize * count); allocs.Add(vals);
                int k = 0;
                Action<string, MpvNode> put = (key, node) =>
                {
                    Marshal.WriteIntPtr(keys, k * IntPtr.Size, allocStr(key));
                    Marshal.StructureToPtr(node, IntPtr.Add(vals, k * nodeSize), false);
                    k++;
                };
                var nName = new MpvNode { Format = FORMAT_STRING }; nName.U.Str = allocStr("loadfile"); put("name", nName);
                var nUrl = new MpvNode { Format = FORMAT_STRING }; nUrl.U.Str = allocStr(url ?? ""); put("url", nUrl);
                var nFlags = new MpvNode { Format = FORMAT_STRING }; nFlags.U.Str = allocStr(string.IsNullOrEmpty(flags) ? "replace" : flags); put("flags", nFlags);
                var nIndex = new MpvNode { Format = FORMAT_INT64 }; nIndex.U.Int64 = index; put("index", nIndex);
                if (options != null && options.Count > 0)
                {
                    int on = options.Count;
                    IntPtr oKeys = Marshal.AllocHGlobal(IntPtr.Size * on); allocs.Add(oKeys);
                    IntPtr oVals = Marshal.AllocHGlobal(nodeSize * on); allocs.Add(oVals);
                    int j = 0;
                    foreach (var kv in options)
                    {
                        Marshal.WriteIntPtr(oKeys, j * IntPtr.Size, allocStr(kv.Key));
                        var vn = new MpvNode { Format = FORMAT_STRING };
                        vn.U.Str = allocStr(kv.Value);
                        Marshal.StructureToPtr(vn, IntPtr.Add(oVals, j * nodeSize), false);
                        j++;
                    }
                    IntPtr oList = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(MpvNodeList))); allocs.Add(oList);
                    var onl = new MpvNodeList { Num = on, Values = oVals, Keys = oKeys };
                    Marshal.StructureToPtr(onl, oList, false);
                    var nOpts = new MpvNode { Format = FORMAT_NODE_MAP };
                    nOpts.U.List = oList;
                    put("options", nOpts);
                }
                IntPtr list = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(MpvNodeList))); allocs.Add(list);
                var nl = new MpvNodeList { Num = count, Values = vals, Keys = keys };
                Marshal.StructureToPtr(nl, list, false);
                MpvNode root;
                root.Format = FORMAT_NODE_MAP;
                root.U.List = list;
                MpvNode result;
                result.Format = FORMAT_NONE;
                result.U.Str = IntPtr.Zero;
                int r = mpv_command_node(ctx, &root, &result);
                if (result.Format != FORMAT_NONE) mpv_free_node_contents(&result);
                return r;
            }
            finally
            {
                foreach (var p in allocs) Marshal.FreeHGlobal(p);
            }
        }

        public void Dispose()
        {
            if (_stopping) return;
            _stopping = true;
            IntPtr ctx = _ctx;
            _ctx = IntPtr.Zero; // new calls see an invalid instance immediately
            try { _wake.Set(); } catch { }
            try { if (ctx != IntPtr.Zero) mpv_wakeup(ctx); } catch { }
            var thread = _thread;
            _thread = null;
            // The event loop must stop before native callbacks/handle state are released. It wakes up
            // immediately via mpv_wakeup (or within the 250 ms wait_event timeout).
            bool eventLoopStopped = true;
            try { if (thread != null && thread != Thread.CurrentThread && thread.IsAlive) eventLoopStopped = thread.Join(1500); } catch { eventLoopStopped = false; }
            // Terminate on a helper thread so a stuck network/demuxer can never hang the UI thread on exit.
            bool destroyed = true;
            if (ctx != IntPtr.Zero)
            {
                var t = new Thread(() => { try { mpv_terminate_destroy(ctx); } catch { } }) { IsBackground = true, Name = "mpv-destroy" };
                t.Start();
                try { destroyed = t.Join(2500); } catch { destroyed = false; }
            }
            // Keep the GC handle / wait primitive alive if anything is still running so a late native
            // wakeup callback or the event loop can never touch freed state (leak is preferable to a crash).
            if (eventLoopStopped && destroyed)
            {
                try { if (_wakeHandle.IsAllocated) _wakeHandle.Free(); } catch { }
                try { _wake.Dispose(); } catch { }
            }
        }
    }
}
