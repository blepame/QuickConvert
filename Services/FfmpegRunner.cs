using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace QuickConvert.Services
{
    /// <summary>Единственное место, где запускается FFmpeg.</summary>
    internal static class FfmpegRunner
    {
        private static readonly string FfmpegPath = Path.Combine(
            AppContext.BaseDirectory, "Converters", "ffmpeg.exe");

        /// <summary>Читает длительность и кодеки файла.</summary>
        public static async Task<MediaInfo> ProbeAsync(
            string path, CancellationToken cancellationToken)
        {
            // Без выходного файла FFmpeg печатает описание и завершается
            // с ошибкой — это ожидаемо.
            (_, string text) = await ExecuteAsync(
                ["-hide_banner", "-nostdin", "-i", path],
                null, cancellationToken).ConfigureAwait(false);

            return MediaInfo.Parse(text);
        }

        /// <param name="duration">
        /// Длительность исходного файла: по ней считается доля готового.
        /// </param>
        public static async Task RunAsync(
            IEnumerable<string> arguments,
            CancellationToken cancellationToken,
            IProgress<double>? progress = null,
            TimeSpan? duration = null)
        {
            Action<string>? onOutput = null;

            if (progress != null && duration is { TotalSeconds: > 0 } total)
                onOutput = line => ReportProgress(line, total, progress);

            // -nostdin: FFmpeg не должен ждать ввода от пользователя.
            // -n: никогда не перезаписывать существующие файлы.
            string[] common =
            [
                "-hide_banner", "-loglevel", "error", "-nostdin", "-n",
                "-nostats", "-progress", "pipe:1"
            ];

            (int exitCode, string error) = await ExecuteAsync(
                common.Concat(arguments), onOutput, cancellationToken)
                .ConfigureAwait(false);

            if (exitCode != 0)
                throw new ConversionException(DescribeError(error));
        }

        private static async Task<(int ExitCode, string Error)> ExecuteAsync(
            IEnumerable<string> arguments,
            Action<string>? onOutput,
            CancellationToken cancellationToken)
        {
            if (!File.Exists(FfmpegPath))
                throw new ConversionException(
                    "Не найден ffmpeg.exe в папке Converters.");

            var startInfo = new ProcessStartInfo
            {
                FileName = FfmpegPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                StandardErrorEncoding = System.Text.Encoding.UTF8
            };

            foreach (string argument in arguments)
                startInfo.ArgumentList.Add(argument);

            cancellationToken.ThrowIfCancellationRequested();

            using var process = Process.Start(startInfo)
                ?? throw new ConversionException("Не удалось запустить FFmpeg.");

            // Оба потока читаются одновременно, иначе FFmpeg может зависнуть
            // на переполненном буфере.
            Task<string> errorTask = process.StandardError.ReadToEndAsync();
            Task outputTask = ReadLinesAsync(process.StandardOutput, onOutput);

            using (cancellationToken.Register(() => Kill(process)))
            {
                await process.WaitForExitAsync().ConfigureAwait(false);
            }

            string error = await errorTask.ConfigureAwait(false);
            await outputTask.ConfigureAwait(false);

            cancellationToken.ThrowIfCancellationRequested();

            return (process.ExitCode, error);
        }

        private static async Task ReadLinesAsync(
            StreamReader reader, Action<string>? onLine)
        {
            while (await reader.ReadLineAsync().ConfigureAwait(false) is { } line)
                onLine?.Invoke(line);
        }

        private static void ReportProgress(
            string line, TimeSpan total, IProgress<double> progress)
        {
            const string prefix = "out_time_us=";

            if (line.StartsWith(prefix, StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(prefix.Length),
                    CultureInfo.InvariantCulture, out long microseconds))
            {
                progress.Report(Math.Clamp(
                    microseconds / 1_000_000.0 / total.TotalSeconds, 0, 1));
            }
        }

        private static void Kill(Process process)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception ex) when (
                ex is InvalidOperationException or
                System.ComponentModel.Win32Exception)
            {
                // Процесс уже завершился сам.
            }
        }

        private static string DescribeError(string error)
        {
            if (error.Contains("does not contain any stream",
                StringComparison.OrdinalIgnoreCase))
            {
                return "В этом файле нет звуковой дорожки.";
            }

            if (error.Contains("Invalid data found",
                    StringComparison.OrdinalIgnoreCase) ||
                error.Contains("moov atom not found",
                    StringComparison.OrdinalIgnoreCase))
            {
                return "Файл повреждён или его содержимое " +
                    "не соответствует расширению.";
            }

            if (error.Contains("No space left", StringComparison.OrdinalIgnoreCase))
                return "На диске закончилось место.";

            const int maxLength = 400;
            error = error.Trim();

            if (error.Length > maxLength)
                error = "…" + error[^maxLength..];

            return error.Length == 0
                ? "FFmpeg завершился с ошибкой."
                : "FFmpeg сообщил об ошибке:\n" + error;
        }
    }
}
