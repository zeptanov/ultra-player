using System;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Ultra.Core
{
    /// <summary>Per-user Windows autostart: HKCU\Software\Microsoft\Windows\CurrentVersion\Run
    /// (no administrator rights required).</summary>
    internal static class AutoStart
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Ultra";

        public static string Command()
        {
            try { return "\"" + Application.ExecutablePath + "\""; }
            catch { return ""; }
        }

        public static bool IsEnabled()
        {
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    if (k == null) return false;
                    var v = k.GetValue(ValueName) as string;
                    return !string.IsNullOrEmpty(v);
                }
            }
            catch { return false; }
        }

        public static void Set(bool enabled)
        {
            if (enabled)
            {
                string cmd = Command();
                if (cmd.Length == 0) throw new InvalidOperationException("Не удалось определить путь к Ultra.exe");
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (k == null) throw new InvalidOperationException("Нет доступа к разделу автозагрузки");
                    k.SetValue(ValueName, cmd, RegistryValueKind.String);
                }
            }
            else
            {
                using (var k = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (k != null) k.DeleteValue(ValueName, false);
                }
            }
        }

        /// <summary>Applies the persisted preference (best-effort; never throws).</summary>
        public static void Apply(bool enabled)
        {
            try { Set(enabled); } catch { }
        }
    }
}
