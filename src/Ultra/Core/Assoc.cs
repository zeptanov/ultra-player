using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;
using Ultra.Native;

namespace Ultra.Core
{
    /// <summary>
    /// Registers Ultra in the Windows registry as a candidate application for media files
    /// (ProgID + per-extension "Open with" entry + Application entry + RegisteredApplications).
    /// Actually making the app the default is done by the user in Windows Settings → Default apps
    /// or by the "Open with" / "Always use" dialog — Windows 8+ deliberately forbids silent takeover.
    /// </summary>
    internal static class Assoc
    {
        public const string ProgId = "Ultra.Media";
        public const string AppName = "Ultra";
        public const string CapName = "Ultra";

        private static readonly string[] MediaExts = { ".mp4", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".m4v", ".3gp", ".ogv", ".rm", ".rmvb", ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wma", ".mka", ".aiff", ".aif", ".alac", ".mid", ".midi" };
        private static readonly string[] VideoExts = { ".mp4", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".m4v", ".3gp", ".ogv", ".rm", ".rmvb" };
        private static readonly string[] AudioExts = { ".mp3", ".flac", ".wav", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wma", ".mka", ".aiff", ".aif", ".alac", ".mid", ".midi" };

        public static string[] AllExts => MediaExts;
        public static string[] VideoExtensions => VideoExts;
        public static string[] AudioExtensions => AudioExts;

        public static string ExePath => Application.ExecutablePath;
        public static string ExeDir => Path.GetDirectoryName(ExePath);
        public static string IconRef => "\"" + ExePath + "\",0";

        public static bool IsInstalled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ProgId + @"\shell\open\command"))
                    if (k != null) return true;
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Applications\Ultra.exe"))
                    if (k != null) return true;
            }
            catch { }
            return false;
        }

        public static string CommandFor(string exePath) => "\"" + exePath + "\" \"%1\"";

        /// <summary>Registers per-user (HKCU\\Software\\Classes) so no elevation is needed.</summary>
        public static void RegisterAll()
        {
            string exe = ExePath;
            string cmd = CommandFor(exe);
            string icon = "\"" + exe + "\",0";
            string appId = Path.GetFileName(exe); // "Ultra.exe"
            using (var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes"))
            {
                // ProgID
                using (var pid = root.CreateSubKey(ProgId))
                {
                    pid.SetValue("", "Video/Audio файл Ultra");
                    pid.SetValue("FriendlyTypeName", "Ultra media");
                    using (var def = pid.CreateSubKey("DefaultIcon")) def.SetValue("", icon);
                    using (var open = pid.CreateSubKey(@"shell\open"))
                    {
                        open.SetValue("", "Воспроизвести в Ultra");
                        using (var c = open.CreateSubKey("command")) c.SetValue("", cmd);
                    }
                }
                // Application entry ("Open with" candidate list)
                using (var app = root.CreateSubKey(@"Applications\" + appId))
                {
                    app.SetValue("FriendlyAppName", AppName);
                    using (var sw = app.CreateSubKey(@"shell\open"))
                    {
                        sw.SetValue("FriendlyAppName", AppName);
                        using (var c = sw.CreateSubKey("command")) c.SetValue("", cmd);
                    }
                    using (var di = app.CreateSubKey("DefaultIcon")) di.SetValue("", icon);
                    using (var se = app.CreateSubKey(@"SupportedTypes"))
                    {
                        foreach (var ext in MediaExts) se.SetValue(ext, "");
                    }
                }
                // per-extension OpenWithProgids + OpenWithList
                foreach (var ext in MediaExts)
                {
                    using (var ek = root.CreateSubKey(ext))
                    {
                        using (var ow = ek.CreateSubKey("OpenWithProgids")) ow.SetValue(ProgId, "", RegistryValueKind.String);
                        using (var ol = ek.CreateSubKey("OpenWithList"))
                        {
                            var names = (ol.GetValue("MRUList") as string) ?? "";
                            string baseName = Path.GetFileName(exe).ToLowerInvariant();
                            if (!names.Contains("a"))
                            {
                                ol.SetValue("a", Path.GetFileName(exe));
                                ol.SetValue("MRUList", "a" + names);
                            }
                        }
                    }
                }
            }
            try
            {
                using (var ra = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                    ra.SetValue(CapName, @"Software\Ultra\Capabilities", RegistryValueKind.String);
                using (var cap = Registry.CurrentUser.CreateSubKey(@"Software\Ultra\Capabilities"))
                {
                    cap.SetValue("ApplicationName", AppName);
                    cap.SetValue("ApplicationDescription", "Ultra media player");
                    cap.SetValue("ApplicationIcon", icon);
                    foreach (var ext in VideoExts)
                        using (var fa = cap.CreateSubKey("FileAssociations")) fa.SetValue(ext, ProgId);
                    foreach (var ext in AudioExts)
                        using (var fa = cap.CreateSubKey("FileAssociations")) fa.SetValue(ext, ProgId);
                }
            }
            catch { }
            NotifyShellRefresh();
            if (Environment.OSVersion.Version.Major >= 10)
            {
                try
                {
                    using (var rk = Registry.CurrentUser.OpenSubKey(@"Software\Classes", true))
                    {
                        // touch to make Explorer re-read associations
                    }
                }
                catch { }
            }
        }

        public static void UnregisterAll()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true)) k?.DeleteValue(CapName, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Ultra\Capabilities", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + ProgId, false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\Ultra.exe", false); } catch { }
            try { Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\ultra.exe.exe", false); } catch { }
            foreach (var ext in MediaExts)
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext, true))
                    {
                        if (k == null) continue;
                        using (var ow = k.OpenSubKey("OpenWithProgids", true)) { ow?.DeleteValue(ProgId, false); }
                        using (var ol = k.OpenSubKey("OpenWithList", true))
                        {
                            if (ol != null && ol.GetValue("a") is string s && s.ToLowerInvariant() == "ultra.exe")
                            {
                                ol.DeleteValue("a", false);
                                string mru = (ol.GetValue("MRUList") as string) ?? "";
                                mru = mru.TrimStart('a');
                                if (mru.Length > 0) ol.SetValue("MRUList", mru); else ol.DeleteValue("MRUList", false);
                            }
                        }
                    }
                }
                catch { }
            }
            NotifyShellRefresh();
        }

        /// <summary>Opens Windows Settings at the default-apps page (app-specific page when supported, e.g. Windows 11).</summary>
        public static void OpenDefaultAppsSettings()
        {
            try { System.Diagnostics.Process.Start("ms-settings:defaultapps?registeredAppUser=" + CapName); return; } catch { }
            try { System.Diagnostics.Process.Start("ms-settings:defaultapps"); } catch { }
        }

        /// <summary>Registers only if registration is missing/mismatched and points to this exe path (auto on startup when setting enabled).</summary>
        public static void EnsureRegisteredIfMissing()
        {
            try
            {
                string cmd = CommandFor(ExePath);
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Ultra.Media\shell\open\command"))
                {
                    if (k == null || (k.GetValue("") as string) != cmd) { RegisterAll(); return; }
                }
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Applications\Ultra.exe\shell\open\command"))
                {
                    if (k == null || (k.GetValue("") as string) != cmd) { RegisterAll(); return; }
                }
            }
            catch { try { RegisterAll(); } catch { } }
        }

        private static void NotifyShellRefresh()
        {
            try { SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0, IntPtr.Zero, IntPtr.Zero); } catch { }
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);
    }
}
