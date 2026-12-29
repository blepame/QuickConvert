using System.Windows;
using System.Windows.Threading;

namespace QuickConvert
{
    public partial class App : System.Windows.Application
    {
        private const string InstanceName = "QuickConvert.SingleInstance";

        private Mutex? instanceMutex;

        protected override void OnStartup(System.Windows.StartupEventArgs e)
        {
            base.OnStartup(e);

            instanceMutex = new Mutex(
                initiallyOwned: false, InstanceName, out bool isFirst);

            if (!isFirst)
            {
                System.Windows.MessageBox.Show(
                    "QuickConvert уже запущен. Его значок находится " +
                    "в области уведомлений, рядом с часами.",
                    "QuickConvert",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);

                Shutdown();
                return;
            }

            DispatcherUnhandledException += OnUnhandledException;

            Services.FileConverter.CleanUpTemp();

            var mainWindow = new MainWindow();
            MainWindow = mainWindow;

            // Окно создаётся, но не показывается: программа живёт в трее.
            mainWindow.Initialize();
        }

        protected override void OnExit(System.Windows.ExitEventArgs e)
        {
            instanceMutex?.Dispose();
            base.OnExit(e);
        }

        private static void OnUnhandledException(
            object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;

            System.Windows.MessageBox.Show(
                $"Непредвиденная ошибка: {e.Exception.Message}",
                "QuickConvert",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }
    }
}
