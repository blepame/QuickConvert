using System.Diagnostics;
using System.Runtime.InteropServices;

namespace QuickConvert.Services
{
    internal enum OfficeApp
    {
        Word,
        Excel,
        PowerPoint
    }

    /// <summary>
    /// Экспорт документов в PDF через установленный Microsoft Office.
    /// Результат совпадает с «Сохранить как PDF» в самой программе.
    /// </summary>
    internal static class OfficePdfExporter
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);
        private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(15);

        private const int MacrosForceDisable = 3;

        // Заведомо неверный пароль превращает окно с запросом пароля,
        // которое никто не увидит, в обычную ошибку.
        private const string WrongPassword = "?";

        /// <returns>
        /// false, если программа не установлена или не справилась: тогда
        /// вызывающий код использует встроенный конвертер.
        /// </returns>
        public static async Task<bool> TryExportAsync(
            OfficeApp app, string source, string pdfPath,
            CancellationToken cancellationToken)
        {
            Type? type = Type.GetTypeFromProgID($"{app}.Application");

            if (type == null)
                return false;

            var completion = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);

            int processId = 0;
            using var abort = new CancellationTokenSource();
            CancellationToken abortToken = abort.Token;

            var thread = new Thread(() =>
            {
                try
                {
                    Export(app, type, source, pdfPath,
                        id => Volatile.Write(ref processId, id),
                        abortToken);
                    completion.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                    completion.TrySetResult(false);
                }
            })
            {
                IsBackground = true,
                Name = "Office export"
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            try
            {
                return await completion.Task
                    .WaitAsync(Timeout, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (
                ex is TimeoutException or OperationCanceledException)
            {
                // Если программа ещё только запускается, номера процесса нет:
                // поток увидит отмену и закроет её сам.
                abort.Cancel();
                Kill(app, Volatile.Read(ref processId));

                // Ждём, пока поток отпустит файлы во временной папке.
                await Task.WhenAny(completion.Task, Task.Delay(ShutdownTimeout))
                    .ConfigureAwait(false);

                if (ex is OperationCanceledException)
                    throw;

                return false;
            }
        }

        private static void Export(
            OfficeApp app, Type type, string source, string pdfPath,
            Action<int> reportProcessId, CancellationToken abort)
        {
            HashSet<int> before = GetProcessIds(app);
            object? instance = null;

            try
            {
                instance = Activator.CreateInstance(type)!;

                // Запоминаем только свой процесс, чтобы при зависании
                // никогда не закрыть окна, открытые пользователем.
                int[] started = GetProcessIds(app).Except(before).ToArray();

                if (started.Length == 1)
                    reportProcessId(started[0]);

                abort.ThrowIfCancellationRequested();

                switch (app)
                {
                    case OfficeApp.Word:
                        ExportWord(instance, source, pdfPath, abort);
                        break;
                    case OfficeApp.Excel:
                        ExportExcel(instance, source, pdfPath, abort);
                        break;
                    case OfficeApp.PowerPoint:
                        ExportPowerPoint(instance, source, pdfPath, abort);
                        break;
                }
            }
            finally
            {
                if (instance != null)
                    Ignore(() => Quit(app, instance, before.Count > 0));

                Release(instance);
            }
        }

        private static void ExportWord(
            dynamic word, string source, string pdfPath, CancellationToken abort)
        {
            const int formatPdf = 17;
            const int doNotSaveChanges = 0;

            object? documents = null;
            object? document = null;

            try
            {
                word.Visible = false;
                word.DisplayAlerts = 0;
                word.AutomationSecurity = MacrosForceDisable;

                documents = word.Documents;
                document = ((dynamic)documents).Open(
                    FileName: source,
                    ConfirmConversions: false,
                    ReadOnly: true,
                    AddToRecentFiles: false,
                    PasswordDocument: WrongPassword,
                    Visible: false);

                abort.ThrowIfCancellationRequested();
                ((dynamic)document).ExportAsFixedFormat(pdfPath, formatPdf);
            }
            finally
            {
                if (document != null)
                    Ignore(() => ((dynamic)document).Close(doNotSaveChanges));

                Release(document);
                Release(documents);
            }
        }

        private static void ExportExcel(
            dynamic excel, string source, string pdfPath, CancellationToken abort)
        {
            const int typePdf = 0;

            object? workbooks = null;
            object? workbook = null;

            try
            {
                excel.Visible = false;
                excel.DisplayAlerts = false;
                excel.AutomationSecurity = MacrosForceDisable;

                workbooks = excel.Workbooks;
                workbook = ((dynamic)workbooks).Open(
                    Filename: source,
                    UpdateLinks: 0,
                    ReadOnly: true,
                    Password: WrongPassword,
                    AddToMru: false);

                abort.ThrowIfCancellationRequested();
                ((dynamic)workbook).ExportAsFixedFormat(typePdf, pdfPath);
            }
            finally
            {
                if (workbook != null)
                    Ignore(() => ((dynamic)workbook).Close(false));

                Release(workbook);
                Release(workbooks);
            }
        }

        private static void ExportPowerPoint(
            dynamic powerPoint, string source, string pdfPath,
            CancellationToken abort)
        {
            const int saveAsPdf = 32;
            const int alertsNone = 1;
            const int yes = -1;
            const int no = 0;

            // PowerPoint всегда один на всех: если он уже открыт, мы попадаем
            // в окно пользователя, поэтому настройки нужно вернуть обратно.
            int oldAlerts = powerPoint.DisplayAlerts;
            int oldSecurity = powerPoint.AutomationSecurity;

            object? presentations = null;
            object? presentation = null;

            try
            {
                powerPoint.DisplayAlerts = alertsNone;
                powerPoint.AutomationSecurity = MacrosForceDisable;

                presentations = powerPoint.Presentations;
                presentation = ((dynamic)presentations).Open(
                    FileName: source,
                    ReadOnly: yes,
                    Untitled: no,
                    WithWindow: no);

                abort.ThrowIfCancellationRequested();
                ((dynamic)presentation).SaveAs(pdfPath, saveAsPdf);
            }
            finally
            {
                if (presentation != null)
                    Ignore(() => ((dynamic)presentation).Close());

                Ignore(() => powerPoint.DisplayAlerts = oldAlerts);
                Ignore(() => powerPoint.AutomationSecurity = oldSecurity);

                Release(presentation);
                Release(presentations);
            }
        }

        private static void Quit(OfficeApp app, dynamic instance, bool wasRunning)
        {
            const int doNotSaveChanges = 0;

            switch (app)
            {
                case OfficeApp.Word:
                    instance.Quit(doNotSaveChanges);
                    break;
                case OfficeApp.Excel:
                    instance.Quit();
                    break;
                case OfficeApp.PowerPoint:
                    // Не закрываем PowerPoint, которым пользуется человек.
                    if (!wasRunning && (int)instance.Presentations.Count == 0)
                        instance.Quit();
                    break;
            }
        }

        private static string GetProcessName(OfficeApp app) => app switch
        {
            OfficeApp.Word => "WINWORD",
            OfficeApp.Excel => "EXCEL",
            _ => "POWERPNT"
        };

        private static HashSet<int> GetProcessIds(OfficeApp app)
        {
            var ids = new HashSet<int>();

            foreach (Process process in
                Process.GetProcessesByName(GetProcessName(app)))
            {
                ids.Add(process.Id);
                process.Dispose();
            }

            return ids;
        }

        private static void Kill(OfficeApp app, int processId)
        {
            if (processId == 0)
                return;

            try
            {
                using Process process = Process.GetProcessById(processId);

                if (process.ProcessName.Equals(
                    GetProcessName(app), StringComparison.OrdinalIgnoreCase))
                {
                    process.Kill();
                }
            }
            catch (Exception ex) when (
                ex is ArgumentException or
                InvalidOperationException or
                System.ComponentModel.Win32Exception)
            {
                // Уже завершился.
            }
        }

        /// <summary>Уборка не должна скрывать исходную ошибку.</summary>
        private static void Ignore(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }

        private static void Release(object? value)
        {
            if (value != null && Marshal.IsComObject(value))
                Marshal.FinalReleaseComObject(value);
        }
    }
}
