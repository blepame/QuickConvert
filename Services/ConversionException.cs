namespace QuickConvert.Services
{
    /// <summary>Ошибка, текст которой можно сразу показать пользователю.</summary>
    public sealed class ConversionException : Exception
    {
        public ConversionException(string message, Exception? inner = null)
            : base(message, inner)
        {
        }
    }
}
