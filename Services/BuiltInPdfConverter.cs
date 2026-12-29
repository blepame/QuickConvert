using System.IO;
using DocToolkit;
using OfficeIMO.Excel;
using OfficeIMO.Excel.Pdf;
using OfficeIMO.Pdf;
using OfficeIMO.PowerPoint;
using OfficeIMO.PowerPoint.Pdf;

namespace QuickConvert.Services
{
    /// <summary>
    /// Преобразование DOCX, XLSX и PPTX в PDF без Microsoft Office.
    /// Оформление передаётся проще, чем в самом Office.
    /// </summary>
    internal static class BuiltInPdfConverter
    {
        // Порядок важен: сначала шрифты с самым широким набором символов.
        private static readonly string[] FontFiles =
        [
            "arial.ttf", "segoeui.ttf", "seguisym.ttf", "seguiemj.ttf",
            "tahoma.ttf", "malgun.ttf", "simhei.ttf", "Deng.ttf",
            "LeelawUI.ttf", "Nirmala.ttf"
        ];

        public static byte[] Convert(
            OfficeApp app, byte[] document, CancellationToken token)
        {
            try
            {
                return app switch
                {
                    OfficeApp.Excel => XlsxToPdfConverter.Convert(document),
                    OfficeApp.PowerPoint => PptxToPdfConverter.Convert(document),
                    _ => DocxToPdfConverter.Convert(document)
                };
            }
            catch (DocumentConversionException firstError)
            {
                token.ThrowIfCancellationRequested();

                // Чаще всего причина — символы, которых нет в шрифтах по
                // умолчанию, например кириллица. Повторяем со своими шрифтами.
                try
                {
                    return ConvertWithFonts(app, document);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // Сообщаем о первой ошибке: она ближе к причине.
                    throw new ConversionException(
                        "Не удалось преобразовать документ. Возможно, он " +
                        "повреждён. Надёжнее всего работает конвертация " +
                        "с установленным Microsoft Office.",
                        firstError);
                }
            }
        }

        private static byte[] ConvertWithFonts(OfficeApp app, byte[] document)
        {
            List<(string Name, byte[] Bytes)> fonts = LoadFonts();

            if (app == OfficeApp.Word)
            {
                // Набор передаётся целиком: один шрифт заменил бы все
                // запасные и сломал бы то, что работало.
                var options = new PdfFontOptions(fonts[0].Name, fonts[0].Bytes);

                foreach ((string name, byte[] bytes) in fonts.Skip(1))
                    options = options.Add(name, bytes);

                return DocxToPdfConverter.Convert(document, options);
            }

            var pdfOptions = new PdfOptions();
            pdfOptions.UseFontFamily(PdfEmbeddedFontFamily.FromSystem("Arial"));
            pdfOptions.RegisterEmbeddedFontFallbacks(
                new PdfEmbeddedFontFallbackSet(fonts.Select(font =>
                    new PdfEmbeddedFontFallbackCandidate(font.Name, font.Bytes))));

            using var stream = new MemoryStream(document);

            if (app == OfficeApp.Excel)
            {
                using ExcelDocument workbook = ExcelDocument.Load(stream);

                return workbook.ToPdf(new ExcelPdfSaveOptions
                {
                    PdfOptions = pdfOptions,
                    FontFamily = "Arial"
                });
            }

            using PowerPointPresentation presentation =
                PowerPointPresentation.Load(stream);

            return presentation.ToPdf(new PowerPointPdfSaveOptions
            {
                PdfOptions = pdfOptions,
                FontFamily = "Arial"
            });
        }

        private static List<(string Name, byte[] Bytes)> LoadFonts()
        {
            string directory = Environment.GetFolderPath(
                Environment.SpecialFolder.Fonts);

            return FontFiles
                .Select(file => Path.Combine(directory, file))
                .Where(File.Exists)
                .Select(path => (
                    Path.GetFileNameWithoutExtension(path),
                    File.ReadAllBytes(path)))
                .ToList();
        }
    }
}
