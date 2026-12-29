using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuickConvert.Services
{
    /// <summary>Чтение и подготовка изображений средствами WPF.</summary>
    internal static class ImageLoader
    {
        private static readonly string[] OrientationQueries =
            ["/app1/ifd/{ushort=274}", "/ifd/{ushort=274}"];

        public static BitmapFrame LoadFrame(string path) => LoadFrames(path)[0];

        public static BitmapFrame LoadUpright(string path) =>
            ApplyOrientation(LoadFrame(path));

        public static bool CanLoad(string path)
        {
            try
            {
                LoadFrames(path);
                return true;
            }
            catch (ConversionException)
            {
                return false;
            }
        }

        /// <summary>Все страницы: в TIFF со сканера их бывает много.</summary>
        public static IReadOnlyList<BitmapFrame> LoadFrames(string path)
        {
            using FileStream stream = FileConverter.OpenShared(path);

            if (HasPngSignature(stream))
                EnsurePngIsComplete(stream);

            stream.Position = 0;

            try
            {
                return BitmapDecoder.Create(
                    stream,
                    BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad).Frames;
            }
            catch (Exception ex) when (
                ex is NotSupportedException or FileFormatException)
            {
                throw new ConversionException(
                    "Не удалось прочитать изображение: файл повреждён " +
                    "или его содержимое не соответствует расширению.", ex);
            }
        }

        public static bool HasAlpha(BitmapFrame frame) =>
            frame.Format == PixelFormats.Bgra32 ||
            frame.Format == PixelFormats.Pbgra32 ||
            frame.Format == PixelFormats.Rgba64 ||
            frame.Format == PixelFormats.Prgba64 ||
            frame.Palette?.Colors.Any(color => color.A < 255) == true;

        public static int GetOrientation(BitmapFrame frame)
        {
            try
            {
                if (frame.Metadata is BitmapMetadata metadata)
                {
                    // Сначала путь для JPEG, затем для TIFF.
                    foreach (string query in OrientationQueries)
                    {
                        if (metadata.ContainsQuery(query) &&
                            metadata.GetQuery(query) is ushort value &&
                            value is >= 1 and <= 8)
                        {
                            return value;
                        }
                    }
                }
            }
            catch (Exception ex) when (
                ex is NotSupportedException or
                InvalidOperationException or
                ArgumentException or
                IOException or
                System.Runtime.InteropServices.COMException)
            {
                // Метаданных нет или они повреждены — поворот не нужен.
            }

            return 1;
        }

        /// <summary>
        /// Поворачивает снимок так, как его показывает телефон. Без этого
        /// при переводе в PNG фото ложится на бок: PNG не хранит EXIF-поворот.
        /// </summary>
        public static BitmapFrame ApplyOrientation(BitmapFrame frame)
        {
            Matrix? matrix = GetOrientation(frame) switch
            {
                2 => new Matrix(-1, 0, 0, 1, 0, 0),
                3 => new Matrix(-1, 0, 0, -1, 0, 0),
                4 => new Matrix(1, 0, 0, -1, 0, 0),
                5 => new Matrix(0, 1, 1, 0, 0, 0),
                6 => new Matrix(0, 1, -1, 0, 0, 0),
                7 => new Matrix(0, -1, -1, 0, 0, 0),
                8 => new Matrix(0, -1, 1, 0, 0, 0),
                _ => null
            };

            if (matrix == null)
                return frame;

            var rotated = new TransformedBitmap(
                frame, new MatrixTransform(matrix.Value));

            // Цветовой профиль CMYK нельзя переносить в RGB-изображение.
            var profiles = frame.Format == PixelFormats.Cmyk32
                ? null
                : frame.ColorContexts;

            return BitmapFrame.Create(rotated, null, null, profiles);
        }

        /// <summary>
        /// Накладывает изображение на белый фон: JPEG не умеет прозрачность,
        /// и без этого на её месте появляется чёрный или случайный цвет.
        /// </summary>
        public static BitmapFrame FlattenOnWhite(BitmapFrame frame)
        {
            var source = new FormatConvertedBitmap(
                frame, PixelFormats.Pbgra32, null, 0);

            int width = source.PixelWidth;
            int height = source.PixelHeight;
            int sourceStride = width * 4;

            var result = new WriteableBitmap(
                width, height, frame.DpiX, frame.DpiY,
                PixelFormats.Bgr32, null);

            // Полосами, чтобы не держать в памяти вторую копию картинки.
            const int bandHeight = 64;
            byte[] band = new byte[sourceStride * bandHeight];

            for (int y = 0; y < height; y += bandHeight)
            {
                int rows = Math.Min(bandHeight, height - y);
                var area = new System.Windows.Int32Rect(0, y, width, rows);

                source.CopyPixels(area, band, sourceStride, 0);

                for (int i = 0; i < rows * sourceStride; i += 4)
                {
                    int white = 255 - band[i + 3];

                    band[i] = (byte)Math.Min(255, band[i] + white);
                    band[i + 1] = (byte)Math.Min(255, band[i + 1] + white);
                    band[i + 2] = (byte)Math.Min(255, band[i + 2] + white);
                    band[i + 3] = 255;
                }

                result.WritePixels(area, band, sourceStride, 0);
            }

            return BitmapFrame.Create(result, null, null, frame.ColorContexts);
        }

        public static void Save(BitmapEncoder encoder, BitmapFrame frame, string path)
        {
            encoder.Frames.Add(frame);

            using var stream = new FileStream(
                path, FileMode.CreateNew, FileAccess.Write);

            encoder.Save(stream);
        }

        private static bool HasPngSignature(Stream stream)
        {
            Span<byte> header = stackalloc byte[8];
            stream.Position = 0;

            return stream.ReadAtLeast(header, 8, throwOnEndOfStream: false) == 8 &&
                header.SequenceEqual<byte>(
                    [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        }

        /// <summary>
        /// WPF молча дорисовывает недокачанный PNG пустотой, поэтому
        /// проверяем, что файл доходит до завершающего блока IEND.
        /// </summary>
        private static void EnsurePngIsComplete(Stream stream)
        {
            Span<byte> chunk = stackalloc byte[8];
            stream.Position = 8;

            while (stream.ReadAtLeast(chunk, 8, throwOnEndOfStream: false) == 8)
            {
                if (chunk[4..].SequenceEqual("IEND"u8))
                    return;

                uint length = System.Buffers.Binary.BinaryPrimitives
                    .ReadUInt32BigEndian(chunk);

                // Данные блока и четыре байта контрольной суммы.
                stream.Position += length + 4L;
            }

            throw new ConversionException(
                "PNG повреждён или скачан не полностью.");
        }
    }
}
