using System;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace ZhiMo
{
    // Opt-in, per user. Never replace or remove an entry pointing to another copy.
    internal static class LoginStartup
    {
        internal const string Argument = "--tray";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "ZhiMo.Touchpad";
        internal static string Command => "\"" + Forms.Application.ExecutablePath + "\" " + Argument;

        internal static bool IsEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return Read(key);
        }

        private static bool Read(RegistryKey key)
        {
            object value = key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value == null) return false;
            if (string.Equals(value as string, Command, StringComparison.OrdinalIgnoreCase)) return true;
            throw new InvalidOperationException("已有其他启动项使用同名设置，请先在原来的指墨中取消自动运行。");
        }

        internal static void SetEnabled(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (Read(key) == enabled) return;
                if (enabled)
                {
                    if (Command.Length > 260)
                        throw new InvalidOperationException("程序路径过长，请把指墨移到较短的路径再开启。");
                    key.SetValue(ValueName, Command, RegistryValueKind.String);
                }
                else key.DeleteValue(ValueName, false);
            }
            if (IsEnabled() != enabled) throw new InvalidOperationException("Windows 未保存此设置。");
        }
    }
}
