using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace QuickConvert.Services
{
    /// <summary>Файлы, выделенные в Проводнике или на рабочем столе.</summary>
    public static class ExplorerSelection
    {
        private const int DesktopWindow = 8;
        private const int NeedDispatch = 1;

        public static IReadOnlyList<string> GetSelectedFiles(IntPtr windowHandle)
        {
            if (windowHandle == IntPtr.Zero)
                return [];

            object? shell = null;
            object? windows = null;

            try
            {
                Type? shellType = Type.GetTypeFromProgID("Shell.Application");

                if (shellType == null)
                    return [];

                shell = Activator.CreateInstance(shellType);

                if (shell == null)
                    return [];

                windows = ((dynamic)shell).Windows();

                return IsDesktop(windowHandle)
                    ? ReadDesktop(windows)
                    : ReadExplorer(windows, windowHandle);
            }
            catch (Exception ex) when (IsShellError(ex))
            {
                return [];
            }
            finally
            {
                Release(windows);
                Release(shell);
            }
        }

        private static IReadOnlyList<string> ReadDesktop(dynamic windows)
        {
            object? desktop = null;

            try
            {
                int handle = 0;
                desktop = windows.FindWindowSW(
                    0, 0, DesktopWindow, ref handle, NeedDispatch);

                return desktop == null ? [] : ReadSelection(desktop);
            }
            finally
            {
                Release(desktop);
            }
        }

        private static IReadOnlyList<string> ReadExplorer(
            dynamic windows, IntPtr windowHandle)
        {
            int count = windows.Count;

            for (int i = 0; i < count; i++)
            {
                object? window = null;

                try
                {
                    window = windows.Item(i);

                    if (window == null)
                        continue;

                    long handle = Convert.ToInt64(((dynamic)window).HWND);

                    if (new IntPtr(handle) == windowHandle)
                        return ReadSelection(window);
                }
                catch (Exception ex) when (IsShellError(ex))
                {
                    // Окно закрылось или не отвечает — смотрим следующие.
                }
                finally
                {
                    Release(window);
                }
            }

            return [];
        }

        private static IReadOnlyList<string> ReadSelection(object window)
        {
            object? document = null;
            object? items = null;

            try
            {
                document = ((dynamic)window).Document;

                if (document == null)
                    return [];

                items = ((dynamic)document).SelectedItems();

                if (items == null)
                    return [];

                var files = new List<string>();
                int count = ((dynamic)items).Count;

                for (int i = 0; i < count; i++)
                {
                    object? item = ((dynamic)items).Item(i);

                    try
                    {
                        if (item != null &&
                            ((dynamic)item).Path is string path &&
                            File.Exists(path))
                        {
                            files.Add(path);
                        }
                    }
                    finally
                    {
                        Release(item);
                    }
                }

                return files;
            }
            finally
            {
                Release(items);
                Release(document);
            }
        }

        private static bool IsDesktop(IntPtr handle)
        {
            var name = new StringBuilder(64);

            return GetClassName(handle, name, name.Capacity) > 0 &&
                name.ToString() is "Progman" or "WorkerW";
        }

        private static bool IsShellError(Exception ex) =>
            ex is COMException or InvalidCastException or
                Microsoft.CSharp.RuntimeBinder.RuntimeBinderException;

        private static void Release(object? value)
        {
            if (value != null && Marshal.IsComObject(value))
                Marshal.ReleaseComObject(value);
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(
            IntPtr window, StringBuilder name, int maxCount);
    }
}
