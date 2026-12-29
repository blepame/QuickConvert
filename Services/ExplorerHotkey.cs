using System.Runtime.InteropServices;
using System.Text;

namespace QuickConvert.Services
{
    /// <summary>
    /// Горячая клавиша, которая занята только пока активен Проводник,
    /// рабочий стол или окно самой программы. В остальных программах
    /// сочетание работает как обычно (Ctrl+Shift+C — это копирование
    /// в терминале и инспектор в браузере).
    /// </summary>
    internal sealed class ExplorerHotkey : IDisposable
    {
        public const int Message = 0x0312;

        private const uint EventSystemForeground = 0x0003;
        private const uint ModNoRepeat = 0x4000;

        private static readonly string[] ExplorerClasses =
            ["CabinetWClass", "ExploreWClass", "Progman", "WorkerW"];

        private readonly IntPtr window;
        private readonly int id;
        private readonly uint modifiers;
        private readonly uint key;

        // Поле, а не локальная переменная: иначе сборщик мусора удалит
        // делегат, пока Windows ещё вызывает его.
        private readonly WinEventProc callback;
        private readonly IntPtr eventHook;
        private bool registered;

        public ExplorerHotkey(IntPtr window, int id, uint modifiers, uint key)
        {
            this.window = window;
            this.id = id;
            this.modifiers = modifiers | ModNoRepeat;
            this.key = key;

            // Пробная регистрация сразу показывает, свободно ли сочетание.
            IsAvailable = Register();

            callback = (_, _, foreground, _, _, _, _) => Update(foreground);
            eventHook = SetWinEventHook(
                EventSystemForeground, EventSystemForeground,
                IntPtr.Zero, callback, 0, 0, 0);

            // Без отслеживания окон сочетание остаётся занятым всегда.
            if (eventHook != IntPtr.Zero)
                Update(GetForegroundWindow());
        }

        public bool IsAvailable { get; }

        public bool IsRegistered => registered;

        public void Dispose()
        {
            if (eventHook != IntPtr.Zero)
                UnhookWinEvent(eventHook);

            Unregister();
        }

        private void Update(IntPtr foreground)
        {
            if (foreground == window || IsExplorer(foreground))
                Register();
            else
                Unregister();
        }

        private bool Register()
        {
            if (!registered)
                registered = RegisterHotKey(window, id, modifiers, key);

            return registered;
        }

        private void Unregister()
        {
            if (registered && UnregisterHotKey(window, id))
                registered = false;
        }

        private static bool IsExplorer(IntPtr handle)
        {
            var name = new StringBuilder(64);

            return GetClassName(handle, name, name.Capacity) > 0 &&
                ExplorerClasses.Contains(name.ToString());
        }

        private delegate void WinEventProc(
            IntPtr hook, uint eventType, IntPtr window,
            int objectId, int childId, uint thread, uint time);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(
            uint eventMin, uint eventMax, IntPtr module, WinEventProc callback,
            uint processId, uint threadId, uint flags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hook);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(
            IntPtr window, StringBuilder name, int maxCount);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(
            IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
