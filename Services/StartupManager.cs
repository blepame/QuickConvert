using System.IO;
using Microsoft.Win32;

namespace QuickConvert.Services
{
    /// <summary>Запуск вместе с Windows.</summary>
    internal static class StartupManager
    {
        private const string KeyPath =
            @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "QuickConvert";

        /// <summary>
        /// true, только если автозапуск ведёт именно на эту копию программы,
        /// а не на старую или перемещённую.
        /// </summary>
        public static bool IsEnabled()
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath);

            return string.Equals(
                key?.GetValue(ValueName) as string,
                GetCommand(),
                StringComparison.OrdinalIgnoreCase);
        }

        public static void SetEnabled(bool enabled)
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(KeyPath);

            if (enabled)
                key.SetValue(ValueName, GetCommand());
            else
                key.DeleteValue(ValueName, throwOnMissingValue: false);
        }

        private static string GetCommand()
        {
            string processPath = Environment.ProcessPath
                ?? throw new InvalidOperationException(
                    "Не удалось определить путь приложения.");

            if (!Path.GetFileNameWithoutExtension(processPath)
                .Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                return $"\"{processPath}\"";
            }

            string appPath = Path.GetFullPath(Environment.GetCommandLineArgs()[0]);
            return $"\"{processPath}\" \"{appPath}\"";
        }
    }
}
