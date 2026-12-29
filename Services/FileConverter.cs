using System.IO;
using System.Windows.Media.Imaging;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace QuickConvert.Services
{
    /// <summary>
    /// Сами конвертации. Каждая пишет результат во временную папку и только
    /// после успеха кладёт его рядом с исходным файлом под свободным именем.
    /// </summary>
    public static class FileConverter
    {
        private const int JpegQuality = 90;

        private static readonly string TempRoot = Path.Combine(
            Path.GetTempPath(), "QuickConvert");

        /// <summary>Убирает остатки, если прошлый запуск оборвался.</summary>
        public static void CleanUpTemp()
        {
            if (Directory.Exists(TempRoot))
                TryDeleteDirectory(TempRoot);
        }

        public static Task<string> ToMp3Async(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAudioAsync(input, ".mp3",
                ["-c:a", "libmp3lame", "-q:a", "2"], progress, token);

        public static Task<string> ToWavAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAudioAsync(input, ".wav",
                ["-c:a", "pcm_s16le"], progress, token);

        public static Task<string> ToFlacAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAudioAsync(input, ".flac",
                ["-c:a", "flac"], progress, token);

        public static Task<string> ToM4aAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAudioAsync(input, ".m4a",
                ["-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"],
                progress, token);

        public static Task<string> ToOggAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAudioAsync(input, ".ogg",
                ["-c:a", "libvorbis", "-q:a", "6"], progress, token);

        public static Task<string> ToMp4Async(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAsync(input, ".mp4", async (_, output) =>
            {
                MediaInfo info = await FfmpegRunner.ProbeAsync(input, token);

                // Если внутри уже то, что играет везде, меняется только
                // контейнер: это мгновенно и без потери качества.
                string[] video = info is
                    { VideoCodec: "h264", PixelFormat: "yuv420p" or "yuvj420p" }
                    ? ["-c:v", "copy"]
                    : ["-c:v", "libx264", "-crf", "20", "-preset", "fast",
                        "-pix_fmt", "yuv420p",
                        // H.264 требует чётных размеров кадра.
                        "-vf", "scale=trunc(iw/2)*2:trunc(ih/2)*2"];

                string[] audio = info.AudioCodec is "aac" or "mp3"
                    ? ["-c:a", "copy"]
                    : ["-c:a", "aac", "-b:a", "192k"];

                await FfmpegRunner.RunAsync(
                    ["-i", input, "-map", "0:v:0", "-map", "0:a:0?",
                        .. video, .. audio, "-movflags", "+faststart", output],
                    token, progress, info.Duration);
            });

        public static Task<string> ToWebpAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAsync(input, ".webp", async (temp, output) =>
            {
                string source;

                if (IsJpegOrPng(input))
                {
                    source = CopyToTemp(input, temp);
                }
                else
                {
                    string readable = await DecodeForWpfAsync(input, temp, token);

                    source = Path.Combine(temp, "upright.png");
                    ImageLoader.Save(new PngBitmapEncoder(),
                        ImageLoader.LoadUpright(readable), source);
                }

                await FfmpegRunner.RunAsync(
                    ["-i", source, "-frames:v", "1", output], token);
            });

        public static Task<string> ToPngAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAsync(input, ".png", async (temp, output) =>
            {
                string source = await DecodeForWpfAsync(input, temp, token);

                ImageLoader.Save(new PngBitmapEncoder(),
                    ImageLoader.LoadUpright(source), output);
            });

        public static Task<string> ToJpegAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAsync(input, ".jpg", async (temp, output) =>
            {
                string source = await DecodeForWpfAsync(input, temp, token);

                ImageLoader.Save(
                    new JpegBitmapEncoder { QualityLevel = JpegQuality },
                    ImageLoader.FlattenOnWhite(ImageLoader.LoadUpright(source)),
                    output);
            });

        public static Task<string> ImageToPdfAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            ConvertAsync(input, ".pdf", async (temp, output) =>
            {
                string source = await DecodeForWpfAsync(input, temp, token);
                bool isTiff = HasExtension(input, ".tif", ".tiff");

                // Фото из HEIC, AVIF и WebP в PNG заняло бы десятки мегабайт.
                bool preferJpeg = source != input || HasExtension(
                    input, ".jpg", ".jpeg", ".jfif");

                using var document = new PdfDocument();
                IReadOnlyList<BitmapFrame> frames = ImageLoader.LoadFrames(source);
                int pages = isTiff ? frames.Count : 1;

                for (int i = 0; i < pages; i++)
                {
                    token.ThrowIfCancellationRequested();

                    BitmapFrame upright = ImageLoader.ApplyOrientation(frames[i]);
                    string file;

                    if (IsJpegOrPng(input) && ReferenceEquals(upright, frames[i]))
                    {
                        // Файл вставляется в PDF как есть, без потери качества.
                        file = CopyToTemp(input, temp);
                    }
                    else if (preferJpeg && !ImageLoader.HasAlpha(upright))
                    {
                        file = Path.Combine(temp, $"page{i}.jpg");
                        ImageLoader.Save(
                            new JpegBitmapEncoder { QualityLevel = 95 },
                            upright, file);
                    }
                    else
                    {
                        file = Path.Combine(temp, $"page{i}.png");
                        ImageLoader.Save(new PngBitmapEncoder(), upright, file);
                    }

                    // У скана настоящий размер листа записан в DPI.
                    double dpi = isTiff && upright.DpiX >= 72 ? upright.DpiX : 96;

                    AddPage(document, file, dpi);
                }

                document.Save(output);
            });

        private static void AddPage(PdfDocument document, string file, double dpi)
        {
            using XImage image = XImage.FromFile(file);
            PdfPage page = document.AddPage();

            // Размер страницы подбирается под изображение.
            page.Width = XUnit.FromPoint(image.PixelWidth * 72.0 / dpi);
            page.Height = XUnit.FromPoint(image.PixelHeight * 72.0 / dpi);

            using XGraphics graphics = XGraphics.FromPdfPage(page);
            graphics.DrawImage(image, 0, 0, page.Width.Point, page.Height.Point);
        }

        public static Task<string> WordToPdfAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            OfficeToPdfAsync(input, OfficeApp.Word, token);

        public static Task<string> ExcelToPdfAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            OfficeToPdfAsync(input, OfficeApp.Excel, token);

        public static Task<string> PowerPointToPdfAsync(
            string input, IProgress<double>? progress, CancellationToken token) =>
            OfficeToPdfAsync(input, OfficeApp.PowerPoint, token);

        private static Task<string> OfficeToPdfAsync(
            string input, OfficeApp app, CancellationToken token) =>
            ConvertAsync(input, ".pdf", async (temp, output) =>
            {
                // Копия нужна, чтобы документ, открытый сейчас в Office,
                // тоже можно было преобразовать.
                string source = CopyToTemp(input, temp);
                bool isModern = HasExtension(input, ".docx", ".xlsx", ".pptx");

                if (isModern)
                    EnsureOfficeFileIsReadable(source);

                if (await OfficePdfExporter.TryExportAsync(
                        app, source, output, token) &&
                    File.Exists(output))
                {
                    return;
                }

                if (!isModern)
                    throw new ConversionException(
                        "Не удалось преобразовать документ. Для этого формата " +
                        "нужен установленный Microsoft Office.");

                byte[] pdf = BuiltInPdfConverter.Convert(
                    app, await File.ReadAllBytesAsync(source, token), token);

                File.Delete(output);
                await File.WriteAllBytesAsync(output, pdf, token);
            });

        private static Task<string> ConvertAudioAsync(
            string input, string extension, string[] codec,
            IProgress<double>? progress, CancellationToken token) =>
            ConvertAsync(input, extension, async (_, output) =>
            {
                MediaInfo info = await FfmpegRunner.ProbeAsync(input, token);

                await FfmpegRunner.RunAsync(
                    ["-i", input, "-vn", .. codec, output],
                    token, progress, info.Duration);
            });

        private static bool HasExtension(string path, params string[] extensions) =>
            extensions.Contains(
                Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

        private static bool IsJpegOrPng(string path) =>
            HasExtension(path, ".png", ".jpg", ".jpeg", ".jfif");

        /// <summary>Открывает файл, даже если он занят другой программой.</summary>
        internal static FileStream OpenShared(string path) =>
            new(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

        /// <summary>
        /// WebP, HEIC и AVIF Windows умеет читать не везде, поэтому сначала
        /// их раскрывает FFmpeg. Остальное возвращается без изменений.
        /// Возвращается путь, а не картинка: объекты WPF привязаны к потоку
        /// и не должны переходить через await.
        /// </summary>
        private static async Task<string> DecodeForWpfAsync(
            string input, string temp, CancellationToken token)
        {
            bool isWebp = IsWebp(input, out bool animated);

            if (animated)
                throw new ConversionException(
                    "Анимированный WebP пока не поддерживается.");

            bool needsFfmpeg = isWebp ||
                HasExtension(input, ".heic", ".heif", ".avif") ||
                // Редкие разновидности TIFF Windows тоже не открывает.
                (HasExtension(input, ".tif", ".tiff") &&
                    !ImageLoader.CanLoad(input));

            if (!needsFfmpeg)
                return input;

            string decoded = Path.Combine(temp, "decoded.png");

            await FfmpegRunner.RunAsync(
                ["-i", CopyToTemp(input, temp), "-frames:v", "1", decoded],
                token);

            return decoded;
        }

        private static bool IsWebp(string path, out bool animated)
        {
            Span<byte> header = stackalloc byte[21];

            using FileStream stream = OpenShared(path);
            int read = stream.ReadAtLeast(header, 21, throwOnEndOfStream: false);

            bool isWebp = read == 21 &&
                header[..4].SequenceEqual("RIFF"u8) &&
                header[8..12].SequenceEqual("WEBP"u8);

            animated = isWebp &&
                header[12..16].SequenceEqual("VP8X"u8) &&
                (header[20] & 0x02) != 0;

            return isWebp;
        }

        private static void EnsureOfficeFileIsReadable(string path)
        {
            Span<byte> header = stackalloc byte[4];

            using FileStream stream = OpenShared(path);
            stream.ReadAtLeast(header, 4, throwOnEndOfStream: false);

            if (header.SequenceEqual<byte>([0xD0, 0xCF, 0x11, 0xE0]))
                throw new ConversionException(
                    "Документ защищён паролем или сохранён в старом формате.");

            if (!header.SequenceEqual<byte>([0x50, 0x4B, 0x03, 0x04]))
                throw new ConversionException(
                    "Файл повреждён или не является документом Office.");
        }

        /// <summary>
        /// Копирует файл под простым именем. Для FFmpeg это обязательно:
        /// знак % в имени картинки он считает шаблоном нумерации и пишет
        /// результат в другой файл.
        /// </summary>
        private static string CopyToTemp(string input, string temp)
        {
            string copy = Path.Combine(
                temp, "input" + Path.GetExtension(input).ToLowerInvariant());

            using FileStream source = OpenShared(input);
            using var target = new FileStream(
                copy, FileMode.CreateNew, FileAccess.Write);

            source.CopyTo(target);
            return copy;
        }

        private static Task<string> ConvertAsync(
            string input, string extension, Func<string, string, Task> convert)
        {
            return Task.Run(async () =>
            {
                if (!File.Exists(input))
                    throw new ConversionException("Исходный файл не найден.");

                string temp = Path.Combine(
                    TempRoot, Guid.NewGuid().ToString("N"));

                Directory.CreateDirectory(temp);

                try
                {
                    string output = Path.Combine(temp, "output" + extension);
                    await convert(temp, output);
                    return PlaceNextToSource(output, input, extension);
                }
                finally
                {
                    TryDeleteDirectory(temp);
                }
            });
        }

        /// <summary>
        /// Копирует готовый файл к исходному. Существующие файлы никогда не
        /// перезаписываются, даже если появились во время конвертации.
        /// </summary>
        private static string PlaceNextToSource(
            string result, string input, string extension)
        {
            string directory = Path.GetDirectoryName(input)!;
            string name = Path.GetFileNameWithoutExtension(input);

            for (int number = 1; ; number++)
            {
                string suffix = number == 1 ? "" : $" ({number})";
                string path = Path.Combine(directory, name + suffix + extension);

                if (Path.Exists(path))
                    continue;

                try
                {
                    // Именно копия, а не перемещение: так файл получает
                    // права доступа папки назначения.
                    File.Copy(result, path, overwrite: false);
                    return path;
                }
                catch (IOException ex) when ((ex.HResult & 0xFFFF) is 80 or 183)
                {
                    // Имя успели занять (ERROR_FILE_EXISTS) — пробуем следующее.
                }
                catch (UnauthorizedAccessException ex)
                {
                    throw new ConversionException(
                        "Нет прав на запись в папку с исходным файлом.", ex);
                }
            }
        }

        private static void TryDeleteDirectory(string path)
        {
            try
            {
                Directory.Delete(path, recursive: true);
            }
            catch (Exception ex) when (
                ex is IOException or UnauthorizedAccessException)
            {
                // Временная папка: Windows очистит её позже.
            }
        }
    }
}
