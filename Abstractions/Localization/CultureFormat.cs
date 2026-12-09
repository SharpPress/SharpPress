using System.Globalization;
using System.Text;

namespace SharpPress.Localization
{
    public static class CultureFormat
    {
        private static readonly HashSet<string> NativeDigitLanguages = new(StringComparer.OrdinalIgnoreCase) { "fa", "ps", "ckb" };

        public static bool UsesNativeDigits(CultureInfo culture) => NativeDigitLanguages.Contains(culture.TwoLetterISOLanguageName);

        public static string Digits(string text, CultureInfo culture)
        {
            if (string.IsNullOrEmpty(text) || !UsesNativeDigits(culture))
                return text;

            var native = culture.NumberFormat.NativeDigits;
            if (native.Length != 10)
                return text;

            var builder = new StringBuilder(text.Length);
            foreach (var c in text)
                builder.Append(c >= '0' && c <= '9' ? native[c - '0'] : c.ToString());
            return builder.ToString();
        }

        public static string Number(IFormattable value, CultureInfo culture, string? format = null)
            => Digits(value.ToString(format, culture), culture);

        public static string Date(DateTime value, CultureInfo culture, string format = "D")
            => Digits(SiteTime.ToSite(value).ToString(format, culture), culture);

        public static string Value(object? value, CultureInfo culture)
            => value is IFormattable formattable ? Digits(formattable.ToString(null, culture), culture) : value?.ToString() ?? string.Empty;
    }
}
