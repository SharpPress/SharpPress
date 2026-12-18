using System.Globalization;
using SharpPress.Services;

namespace SharpPress.Pages
{
    public sealed record StoreGridView(string Path, string Screen, string Search, int Page, int Pages, int Total, int AllCount)
    {
        public string PageUrl(int page)
        {
            var parts = new List<string>();
            if (Search.Length > 0)
                parts.Add("s=" + Uri.EscapeDataString(Search));
            if (page > 1)
                parts.Add("paged=" + page.ToString(CultureInfo.InvariantCulture));
            return parts.Count == 0 ? Path : Path + "?" + string.Join("&", parts);
        }
    }

    public static class StoreGrid
    {
        public const int MaxSearch = 100;

        public static (IReadOnlyList<T> Items, StoreGridView View) Apply<T>(IReadOnlyList<T> all, string? search, string? page, int perPage, Func<T, IEnumerable<string?>> text, string path, string screen)
        {
            var query = (search ?? string.Empty).Trim();
            if (query.Length > MaxSearch)
                query = query[..MaxSearch];

            var words = Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var matches = words.Length == 0
                ? all
                : all.Where(item => Matches(Normalize(string.Join(' ', text(item).Where(value => !string.IsNullOrEmpty(value)))), words)).ToList();

            var size = Math.Max(1, perPage);
            var pages = Math.Max(1, (int)Math.Ceiling(matches.Count / (double)size));
            var current = int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out var asked) ? Math.Clamp(asked, 1, pages) : 1;
            var items = matches.Skip((current - 1) * size).Take(size).ToList();
            return (items, new StoreGridView(path, screen, query, current, pages, matches.Count, all.Count));
        }

        public static IEnumerable<string?> Texts(string name, string description, string author, IReadOnlyDictionary<string, StoreTranslation>? translations)
        {
            yield return name;
            yield return description;
            yield return author;
            if (translations == null)
                yield break;
            foreach (var translation in translations.Values)
            {
                yield return translation.Name;
                yield return translation.Description;
            }
        }

        private const char ArabicYeh = (char)0x064A;
        private const char AlefMaksura = (char)0x0649;
        private const char PersianYeh = (char)0x06CC;
        private const char ArabicKaf = (char)0x0643;
        private const char PersianKaf = (char)0x06A9;
        private const char TehMarbuta = (char)0x0629;
        private const char Heh = (char)0x0647;
        private const char ZeroWidthNonJoiner = (char)0x200C;

        public static string Normalize(string value)
            => new string(value.ToLowerInvariant().Select(c => c switch
            {
                ArabicYeh or AlefMaksura => PersianYeh,
                ArabicKaf => PersianKaf,
                TehMarbuta => Heh,
                ZeroWidthNonJoiner => ' ',
                _ when char.IsWhiteSpace(c) => ' ',
                _ => c
            }).ToArray());

        private static bool Matches(string haystack, string[] words) => words.All(word => haystack.Contains(word, StringComparison.Ordinal));
    }
}
