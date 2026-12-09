using System.Globalization;

namespace SharpPress.Services
{
    public sealed class StoreTranslation
    {
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
    }

    public static class StoreText
    {
        public static string Name(IReadOnlyDictionary<string, StoreTranslation>? translations, string name, CultureInfo? culture = null)
            => Pick(translations, culture)?.Name is { Length: > 0 } text ? text : name;

        public static string Description(IReadOnlyDictionary<string, StoreTranslation>? translations, string description, CultureInfo? culture = null)
            => Pick(translations, culture)?.Description is { Length: > 0 } text ? text : description;

        private static StoreTranslation? Pick(IReadOnlyDictionary<string, StoreTranslation>? translations, CultureInfo? culture)
        {
            if (translations == null || translations.Count == 0)
                return null;

            var current = culture ?? CultureInfo.CurrentUICulture;
            foreach (var key in new[] { current.Name, current.TwoLetterISOLanguageName })
                foreach (var pair in translations)
                    if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
                        return pair.Value;
            return null;
        }
    }
}
