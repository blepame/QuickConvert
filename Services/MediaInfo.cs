using System.Globalization;
using System.Text.RegularExpressions;

namespace QuickConvert.Services
{
    /// <summary>Сведения о видео или звуке из описания, которое печатает FFmpeg.</summary>
    internal sealed partial record MediaInfo(
        TimeSpan? Duration, string? VideoCodec, string? PixelFormat, string? AudioCodec)
    {
        public static MediaInfo Parse(string text)
        {
            Match duration = DurationPattern().Match(text);
            Match video = VideoPattern().Match(text);
            Match audio = AudioPattern().Match(text);

            return new MediaInfo(
                duration.Success && TimeSpan.TryParse(
                    duration.Groups[1].Value,
                    CultureInfo.InvariantCulture, out TimeSpan value)
                        ? value
                        : null,
                video.Success ? video.Groups[1].Value : null,
                video.Success ? video.Groups[2].Value : null,
                audio.Success ? audio.Groups[1].Value : null);
        }

        [GeneratedRegex(@"Duration: (\d+:\d\d:\d\d(?:\.\d+)?)")]
        private static partial Regex DurationPattern();

        // Обложка альбома тоже видеопоток, но помечена «attached pic».
        [GeneratedRegex(@"Stream #[^\r\n]*?: Video: (\w+)(?![^\r\n]*attached pic)" +
            @"(?:[^\r\n]*?, (\w+)(?:\([^\r\n]*?\))?, \d+x\d+)?")]
        private static partial Regex VideoPattern();

        [GeneratedRegex(@"Stream #[^\r\n]*?: Audio: (\w+)")]
        private static partial Regex AudioPattern();
    }
}
