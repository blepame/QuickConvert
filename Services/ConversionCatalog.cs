using System.IO;

namespace QuickConvert.Services
{
    /// <summary>Один вариант конвертации: надпись на кнопке и действие.</summary>
    public sealed record ConversionTarget(
        string Label,
        Func<string, IProgress<double>?, CancellationToken, Task<string>> ConvertAsync);

    /// <summary>
    /// Какие форматы во что превращаются. Чтобы добавить формат, достаточно
    /// дописать строку сюда: кнопки в окне создаются по этой таблице.
    /// </summary>
    public static class ConversionCatalog
    {
        private static readonly ConversionTarget ImagePdf =
            new("PDF", FileConverter.ImageToPdfAsync);
        private static readonly ConversionTarget WordPdf =
            new("PDF", FileConverter.WordToPdfAsync);
        private static readonly ConversionTarget ExcelPdf =
            new("PDF", FileConverter.ExcelToPdfAsync);
        private static readonly ConversionTarget PowerPointPdf =
            new("PDF", FileConverter.PowerPointToPdfAsync);
        private static readonly ConversionTarget Jpeg =
            new("JPEG", FileConverter.ToJpegAsync);
        private static readonly ConversionTarget Png =
            new("PNG", FileConverter.ToPngAsync);
        private static readonly ConversionTarget Webp =
            new("WEBP", FileConverter.ToWebpAsync);
        private static readonly ConversionTarget Mp4 =
            new("MP4", FileConverter.ToMp4Async);
        private static readonly ConversionTarget Mp3 =
            new("MP3", FileConverter.ToMp3Async);
        private static readonly ConversionTarget Wav =
            new("WAV", FileConverter.ToWavAsync);
        private static readonly ConversionTarget Flac =
            new("FLAC", FileConverter.ToFlacAsync);
        private static readonly ConversionTarget M4a =
            new("M4A", FileConverter.ToM4aAsync);
        private static readonly ConversionTarget Ogg =
            new("OGG", FileConverter.ToOggAsync);

        private static readonly Dictionary<string, ConversionTarget[]> Targets =
            CreateTargets();

        private static Dictionary<string, ConversionTarget[]> CreateTargets()
        {
            var targets = new Dictionary<string, ConversionTarget[]>(
                StringComparer.OrdinalIgnoreCase);

            void Add(string extensions, params ConversionTarget[] options)
            {
                foreach (string extension in extensions.Split(' '))
                    targets.Add(extension, options);
            }

            // Документы
            Add(".docx .doc .rtf .odt", WordPdf);
            Add(".xlsx .xls", ExcelPdf);
            Add(".pptx .ppt", PowerPointPdf);

            // Изображения
            Add(".png", ImagePdf, Jpeg, Webp);
            Add(".jpg .jpeg .jfif", ImagePdf, Png, Webp);
            Add(".webp", ImagePdf, Png, Jpeg);
            Add(".heic .heif .avif .bmp .gif .tif .tiff",
                ImagePdf, Jpeg, Png, Webp);

            // Видео
            Add(".mp4", Mp3, Wav);
            Add(".mkv .mov .avi .webm .m4v .wmv .flv .ts .mts .mpg .mpeg .3gp",
                Mp4, Mp3, Wav);

            // Звук. FLAC предлагается только там, где есть что сохранять
            // без потерь: из MP3 он сделал бы файл больше, но не лучше.
            Add(".mp3", Wav, M4a, Ogg);
            Add(".wav .aif .aiff", Mp3, Flac, M4a, Ogg);
            Add(".flac", Mp3, Wav, M4a, Ogg);
            Add(".m4a", Mp3, Wav, Ogg);
            Add(".ogg .oga", Mp3, Wav, M4a);
            Add(".aac .opus .wma", Mp3, Wav, M4a, Ogg);

            return targets;
        }

        public static IEnumerable<string> SupportedExtensions => Targets.Keys;

        public static ConversionTarget? Find(string path, string label) =>
            GetTargets(path).FirstOrDefault(target => target.Label == label);

        /// <summary>Форматы, доступные сразу для всех переданных файлов.</summary>
        public static IReadOnlyList<string> GetCommonLabels(
            IReadOnlyList<string> paths)
        {
            if (paths.Count == 0)
                return [];

            return GetTargets(paths[0])
                .Select(target => target.Label)
                .Where(label => paths.All(path => Find(path, label) != null))
                .ToArray();
        }

        private static ConversionTarget[] GetTargets(string path) =>
            Targets.TryGetValue(Path.GetExtension(path), out var targets)
                ? targets
                : [];
    }
}
