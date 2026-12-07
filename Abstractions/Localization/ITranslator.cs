using System.Globalization;

namespace SharpPress.Localization
{
    public interface ITranslator
    {
        string this[string key] { get; }

        string Get(string key, object? args = null);

        string Plural(string key, long count, object? args = null);

        bool Has(string key);

        CultureInfo Culture { get; }

        bool IsRightToLeft { get; }

        string Number(IFormattable value, string? format = null) => CultureFormat.Number(value, Culture, format);

        string Date(DateTime value, string format = "D") => CultureFormat.Date(value, Culture, format);
    }
}
