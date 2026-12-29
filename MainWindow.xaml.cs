using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using QuickConvert.Services;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace QuickConvert
{
    public partial class MainWindow : Window
    {
        private const int HotkeyId = 9000;
        private const uint ModControl = 0x0002;
        private const uint ModShift = 0x0004;
        private const uint VkC = 0x43;

        private Forms.NotifyIcon? trayIcon;
        private ExplorerHotkey? hotkey;
        private IReadOnlyList<string> selectedFiles = [];

        private CancellationTokenSource? cancellation;
        private Task currentConversion = Task.CompletedTask;
        private bool isExiting;

        // Номер последней анимации: завершение старой не должно
        // прятать окно, которое успели открыть заново.
        private int animationVersion;
        private bool isClosingAnimation;
        private int progressVersion;

        public MainWindow()
        {
            InitializeComponent();

            Closing += MainWindow_Closing;
            Deactivated += (_, _) => HideUnlessConverting();
            PreviewKeyDown += MainWindow_PreviewKeyDown;
        }

        private bool IsConverting => cancellation != null;

        /// <summary>Создаёт окно без показа, значок в трее и сочетание клавиш.</summary>
        public void Initialize()
        {
            IntPtr handle = new WindowInteropHelper(this).EnsureHandle();
            HwndSource.FromHwnd(handle).AddHook(WindowHook);

            InitializeTray();

            hotkey = new ExplorerHotkey(
                handle, HotkeyId, ModControl | ModShift, VkC);

            if (!hotkey.IsAvailable)
            {
                trayIcon?.ShowBalloonTip(
                    5000,
                    "QuickConvert",
                    "Сочетание Ctrl + Shift + C занято другой программой. " +
                    "Файл можно выбрать через значок QuickConvert.",
                    Forms.ToolTipIcon.Warning);
            }
        }

        /// <summary>Показывает возле курсора форматы для этих файлов.</summary>
        public void ShowForFiles(IReadOnlyList<string> files)
        {
            if (!IsConverting)
            {
                selectedFiles = files;
                ShowFormats();
            }

            ShowNearCursor();
        }

        private IntPtr WindowHook(
            IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == ExplorerHotkey.Message && wParam.ToInt32() == HotkeyId)
            {
                handled = true;
                IntPtr foreground = GetForegroundWindow();

                if (foreground == hwnd)
                    HideUnlessConverting();
                else
                    ShowForFiles(ExplorerSelection.GetSelectedFiles(foreground));
            }

            return IntPtr.Zero;
        }

        private void MainWindow_PreviewKeyDown(
            object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                HideUnlessConverting();
            }
        }

        private void HideUnlessConverting()
        {
            if (!IsConverting)
                PlayCloseAnimation();
        }

        private void ShowFormats()
        {
            FormatsPanel.Children.Clear();
            FormatsPanel.Visibility = Visibility.Visible;
            Progress.Visibility = Visibility.Collapsed;
            Progress.IsIndeterminate = false;
            CancelButton.Visibility = Visibility.Collapsed;

            IReadOnlyList<string> labels =
                ConversionCatalog.GetCommonLabels(selectedFiles);

            string status = "";

            if (selectedFiles.Count == 0)
                status = "Выделите файл в Проводнике";
            else if (labels.Count == 0 && selectedFiles.Count == 1)
                status = "Этот формат пока не поддерживается";
            else if (labels.Count == 0)
                status = "У этих файлов нет общего формата";
            else if (selectedFiles.Count > 1)
                status = $"Выбрано файлов: {selectedFiles.Count}";

            SetStatus(status);

            for (int i = 0; i < labels.Count; i++)
            {
                string label = labels[i];

                var button = new System.Windows.Controls.Button
                {
                    Content = label,
                    Style = (Style)FindResource("FormatButtonStyle")
                };

                if (i == labels.Count - 1)
                    button.Margin = new Thickness(0);

                button.Click += (_, _) => StartConversion(label);
                FormatsPanel.Children.Add(button);
            }
        }

        private void ShowProgress()
        {
            FormatsPanel.Visibility = Visibility.Collapsed;
            Progress.IsIndeterminate = true;
            Progress.Visibility = Visibility.Visible;
            Progress.Value = 0;
            CancelButton.IsEnabled = true;
            CancelButton.Visibility = Visibility.Visible;
        }

        private void ShowPercent(double value, int index, int total)
        {
            Progress.IsIndeterminate = false;
            Progress.Value = value * Progress.Maximum;

            SetStatus(total == 1
                ? $"Конвертация… {value:P0}"
                : $"Файл {index + 1} из {total}… {value:P0}");
        }

        private void SetStatus(string text)
        {
            StatusText.Text = text;
            StatusText.Visibility = text.Length == 0
                ? Visibility.Collapsed
                : Visibility.Visible;
        }

        private void StartConversion(string label)
        {
            if (!IsConverting && selectedFiles.Count > 0)
                currentConversion = ConvertSelectedAsync(selectedFiles, label);
        }

        private async Task ConvertSelectedAsync(
            IReadOnlyList<string> files, string label)
        {
            using var source = new CancellationTokenSource();
            cancellation = source;

            var errors = new List<string>();
            bool cancelled = false;

            ShowProgress();

            try
            {
                for (int i = 0; i < files.Count; i++)
                {
                    SetStatus(files.Count == 1
                        ? "Конвертация…"
                        : $"Конвертация {i + 1} из {files.Count}…");

                    Progress.IsIndeterminate = true;

                    // Сообщения о старом файле не должны двигать полосу нового.
                    int index = i;
                    int currentFile = ++progressVersion;
                    var progress = new Progress<double>(value =>
                    {
                        if (currentFile == progressVersion && IsConverting &&
                            !source.IsCancellationRequested)
                        {
                            ShowPercent(value, index, files.Count);
                        }
                    });

                    try
                    {
                        ConversionTarget target =
                            ConversionCatalog.Find(files[i], label)!;

                        await target.ConvertAsync(
                            files[i], progress, source.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        cancelled = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{Path.GetFileName(files[i])}\n{ex.Message}");
                    }
                }
            }
            finally
            {
                cancellation = null;
            }

            if (isExiting)
                return;

            if (errors.Count > 0)
            {
                ShowFormats();
                ShowErrors(errors, files.Count);
            }
            else if (cancelled && IsActive)
            {
                ShowFormats();
            }
            else
            {
                PlayCloseAnimation();
            }
        }

        private void ShowErrors(List<string> errors, int total)
        {
            const int maxShown = 5;

            string text = string.Join("\n\n", errors.Take(maxShown));

            if (errors.Count > maxShown)
                text += $"\n\n…и ещё {errors.Count - maxShown}";

            if (total > 1)
                text = $"Не удалось: {errors.Count} из {total}\n\n{text}";

            System.Windows.MessageBox.Show(
                this, text, "QuickConvert",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            CancelButton.IsEnabled = false;
            SetStatus("Отмена…");
            cancellation?.Cancel();
        }

        private void InitializeTray()
        {
            var menu = new Forms.ContextMenuStrip();

            var openItem = new Forms.ToolStripMenuItem("Выбрать файлы…");
            openItem.Click += (_, _) => PickFiles();

            var startupItem = new Forms.ToolStripMenuItem(
                "Запускать вместе с Windows")
            {
                Checked = StartupManager.IsEnabled()
            };

            startupItem.Click += (_, _) =>
            {
                try
                {
                    StartupManager.SetEnabled(!startupItem.Checked);
                    startupItem.Checked = StartupManager.IsEnabled();
                }
                catch (Exception ex)
                {
                    System.Windows.MessageBox.Show(
                        $"Не удалось изменить автозапуск:\n{ex.Message}",
                        "QuickConvert",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            };

            var exitItem = new Forms.ToolStripMenuItem("Выход");
            exitItem.Click += async (_, _) => await ExitAsync();

            menu.Items.Add(openItem);
            menu.Items.Add(startupItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add(exitItem);

            trayIcon = new Forms.NotifyIcon
            {
                Text = "QuickConvert — Ctrl + Shift + C",
                Icon = LoadIcon(),
                ContextMenuStrip = menu,
                Visible = true
            };

            trayIcon.DoubleClick += (_, _) => PickFiles();
        }

        private static Drawing.Icon LoadIcon()
        {
            using Stream stream = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/QuickConvert;component/" +
                    "Assets/QuickConvert.ico")).Stream;

            return new Drawing.Icon(stream);
        }

        private void PickFiles()
        {
            if (IsConverting)
            {
                ShowNearCursor();
                return;
            }

            string masks = string.Join(";",
                ConversionCatalog.SupportedExtensions.Select(ext => "*" + ext));

            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Какие файлы конвертировать?",
                Filter = $"Поддерживаемые файлы|{masks}",
                Multiselect = true
            };

            if (dialog.ShowDialog() == true)
                ShowForFiles(dialog.FileNames);
        }

        private async Task ExitAsync()
        {
            if (isExiting)
                return;

            isExiting = true;
            Hide();

            // Останавливаем FFmpeg или Word, чтобы они не остались в фоне.
            cancellation?.Cancel();
            await Task.WhenAny(currentConversion, Task.Delay(TimeSpan.FromSeconds(15)));

            hotkey?.Dispose();
            trayIcon?.Dispose();

            System.Windows.Application.Current.Shutdown();
        }

        private void MainWindow_Closing(object? sender, CancelEventArgs e)
        {
            if (!isExiting)
            {
                e.Cancel = true;
                HideUnlessConverting();
            }
        }

        private void ShowNearCursor()
        {
            animationVersion++;
            isClosingAnimation = false;

            if (!IsVisible)
            {
                MainBorder.BeginAnimation(OpacityProperty, null);
                MainBorder.Opacity = 0;
                Show();
            }

            UpdateLayout();

            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            GetCursorPos(out POINT cursor);

            Drawing.Rectangle area = Forms.Screen.FromPoint(
                new Drawing.Point(cursor.X, cursor.Y)).WorkingArea;

            GetWindowRect(hwnd, out RECT rect);

            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;

            int left = Math.Max(area.Left,
                Math.Min(cursor.X + 12, area.Right - width));
            int top = Math.Max(area.Top,
                Math.Min(cursor.Y + 12, area.Bottom - height));

            const uint noSize = 0x0001, noZOrder = 0x0004, noActivate = 0x0010;

            SetWindowPos(hwnd, IntPtr.Zero, left, top, 0, 0,
                noSize | noZOrder | noActivate);

            AnimatePopup(0.9, 1, 0, 1, 160, EasingMode.EaseOut);
            Activate();
        }

        private void PlayCloseAnimation()
        {
            if (!IsVisible || isClosingAnimation)
                return;

            isClosingAnimation = true;
            int version = ++animationVersion;

            AnimatePopup(null, 0.9, null, 0, 120, EasingMode.EaseIn, () =>
            {
                if (version != animationVersion)
                    return;

                isClosingAnimation = false;
                Progress.IsIndeterminate = false;
                Hide();
            });
        }

        private void AnimatePopup(
            double? scaleFrom, double scaleTo,
            double? opacityFrom, double opacityTo,
            int milliseconds, EasingMode easing, Action? completed = null)
        {
            var scale = new DoubleAnimation
            {
                From = scaleFrom,
                To = scaleTo,
                Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new BackEase { Amplitude = 0.2, EasingMode = easing }
            };

            var opacity = new DoubleAnimation
            {
                From = opacityFrom,
                To = opacityTo,
                Duration = TimeSpan.FromMilliseconds(120)
            };

            if (completed != null)
                opacity.Completed += (_, _) => completed();

            PopupScale.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
            PopupScale.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
            MainBorder.BeginAnimation(OpacityProperty, opacity);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr window, out RECT rect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(
            IntPtr window, IntPtr insertAfter,
            int x, int y, int width, int height, uint flags);
    }
}
