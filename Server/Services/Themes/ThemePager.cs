using System.Globalization;

namespace SharpPress.Services.Themes
{
    public sealed record ThemePageLink(int Number, string Url, bool IsCurrent, bool IsGap);

    public sealed class ThemePager
    {
        public int Page { get; }
        public int TotalPages { get; }
        public int PerPage { get; }
        public int TotalItems { get; }
        private readonly string _basePath;
        private readonly string _query;

        public ThemePager(int page, int perPage, int totalItems, string basePath, string query = "")
        {
            PerPage = Math.Max(1, perPage);
            TotalItems = Math.Max(0, totalItems);
            TotalPages = Math.Max(1, (int)Math.Ceiling(TotalItems / (double)PerPage));
            Page = Math.Clamp(page, 1, TotalPages);
            _basePath = string.IsNullOrEmpty(basePath) ? "/" : basePath;
            _query = query;
        }

        public static int Parse(string? value) => int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var page) && page > 0 ? page : 1;

        public static bool IsOutOfRange(int requested, int perPage, int totalItems)
            => requested > 1 && requested > Math.Max(1, (int)Math.Ceiling(Math.Max(0, totalItems) / (double)Math.Max(1, perPage)));

        public bool HasPages => TotalPages > 1;
        public int Skip => (Page - 1) * PerPage;
        public string? PrevUrl => Page > 1 ? UrlFor(Page - 1) : null;
        public string? NextUrl => Page < TotalPages ? UrlFor(Page + 1) : null;

        public string UrlFor(int page)
        {
            var parts = new List<string>();
            if (_query.Length > 0)
                parts.Add(_query);
            if (page > 1)
                parts.Add("page=" + page.ToString(CultureInfo.InvariantCulture));

            return parts.Count == 0 ? _basePath : _basePath + "?" + string.Join("&", parts);
        }

        public IReadOnlyList<ThemePageLink> Links
        {
            get
            {
                var numbers = new SortedSet<int> { 1, TotalPages };
                for (var number = Page - 2; number <= Page + 2; number++)
                    if (number >= 1 && number <= TotalPages)
                        numbers.Add(number);

                var links = new List<ThemePageLink>();
                var previous = 0;
                foreach (var number in numbers)
                {
                    if (number - previous > 1)
                        links.Add(new ThemePageLink(0, string.Empty, false, true));
                    links.Add(new ThemePageLink(number, UrlFor(number), number == Page, false));
                    previous = number;
                }

                return links;
            }
        }
    }
}
