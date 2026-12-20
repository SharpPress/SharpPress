using System.Globalization;

namespace SharpPress.Services.Themes
{
    public class ThemeSite
    {
        public string Name { get; init; } = "SharpPress";
        public string Description { get; init; } = string.Empty;
        public string Url { get; init; } = string.Empty;
        public string Logo { get; init; } = string.Empty;
        public string Locale { get; init; } = "en";
    }

    public sealed record ThemeLink(string Label, string Url);

    public sealed record ThemeAlternate(string Code, string Url);

    public sealed class ThemeArchive
    {
        public string Kind { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Query { get; init; } = string.Empty;
        public int Total { get; init; }
    }

    public class ThemeUser
    {
        public bool IsSignedIn { get; init; }
        public string Name { get; init; } = string.Empty;
        public bool IsAdmin { get; init; }
    }

    public class ThemePost
    {
        public string Title { get; init; } = string.Empty;
        public string Url { get; init; } = "/";
        public string Excerpt { get; init; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string Author { get; init; } = string.Empty;
        public string Image { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public DateTime? PublishedAt { get; init; }
        public DateTime? UpdatedAt { get; init; }
        public int Id { get; init; }
        public string AuthorUrl { get; init; } = string.Empty;
        public int ReadingMinutes { get; init; } = 1;
        public IReadOnlyList<ThemeLink> Categories { get; init; } = Array.Empty<ThemeLink>();
        public IReadOnlyList<ThemeLink> Tags { get; init; } = Array.Empty<ThemeLink>();

        public string PublishedIso => PublishedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        public string PublishedText => (PublishedAt == null ? string.Empty : SharpPress.Localization.CultureFormat.Date(PublishedAt.Value, CultureInfo.CurrentUICulture));
        public string UpdatedIso => UpdatedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        public string UpdatedText => (UpdatedAt == null ? string.Empty : SharpPress.Localization.CultureFormat.Date(UpdatedAt.Value, CultureInfo.CurrentUICulture));
        public bool WasUpdated => UpdatedAt.HasValue && PublishedAt.HasValue && UpdatedAt.Value.Date > PublishedAt.Value.Date;

        public static int MinutesToRead(string? html)
        {
            if (string.IsNullOrWhiteSpace(html))
                return 1;

            var text = System.Text.RegularExpressions.Regex.Replace(html, "<[^>]*>", " ");
            var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            return Math.Max(1, (int)Math.Ceiling(words / 200.0));
        }
    }

    public sealed class KeyTranslator : SharpPress.Localization.ITranslator
    {
        public static readonly KeyTranslator Instance = new();

        public string this[string key] => key;
        public string Get(string key, object? args = null) => key;
        public string Plural(string key, long count, object? args = null) => key;
        public bool Has(string key) => false;
        public CultureInfo Culture => CultureInfo.CurrentUICulture;
        public bool IsRightToLeft => Culture.TextInfo.IsRightToLeft;
    }

    public class ThemeView
    {
        private IReadOnlyDictionary<string, string> _settings = new Dictionary<string, string>();

        public SharpPress.Localization.ITranslator Translator { get; set; } = KeyTranslator.Instance;

        public IReadOnlyList<(string Code, string Name, string Url, bool IsCurrent)> Languages { get; set; } = Array.Empty<(string, string, string, bool)>();

        public string T(string key, object? args = null) => Translator.Get(key, args);

        public Func<string, string?> PluginVersion { get; set; } = _ => null;

        public bool HasPlugin(string name, string? minVersion = null) => SharpPress.Services.PluginDependencies.Satisfies(PluginVersion(name), minVersion);

        public string Plural(string key, long count, object? args = null) => Translator.Plural(key, count, args);

        public string ThemeId { get; set; } = ThemeManager.DefaultThemeId;
        public ThemeSite Site { get; set; } = new();
        public ThemeUser User { get; set; } = new();
        public string Title { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Template { get; set; } = string.Empty;
        public string Layout { get; set; } = "default";
        public string Lang { get; set; } = "en";
        public string Dir { get; set; } = "ltr";
        public string Path { get; set; } = "/";
        public string BodyClass { get; set; } = string.Empty;
        public string Body { get; set; } = string.Empty;
        public string Head { get; set; } = string.Empty;
        public string Footer { get; set; } = string.Empty;
        public string FooterBadges { get; set; } = string.Empty;
        public string AdminBarHtml { get; set; } = string.Empty;
        public bool AdminBarActive { get; set; }
        public string CssVariables { get; set; } = string.Empty;
        public string CoreStylesheet { get; set; } = "/assets/app.css";
        public string CoreScript { get; set; } = "/assets/app.js";
        public int StatusCode { get; set; } = 200;
        public IReadOnlyList<ThemePost> Posts { get; set; } = Array.Empty<ThemePost>();
        public ThemePost? Post { get; set; }

        public string? ThemeStylesheet { get; set; }

        public string? ThemeScript { get; set; }
        public IReadOnlyList<string> Stylesheets { get; set; } = Array.Empty<string>();
        public Func<string, Task<object?>> SharedLoader { get; set; } = _ => Task.FromResult<object?>(null);
        private readonly Dictionary<string, Task<object?>> _shared = new(StringComparer.OrdinalIgnoreCase);

        public Task<object?> SharedAsync(string key)
        {
            lock (_shared)
            {
                if (!_shared.TryGetValue(key, out var value))
                {
                    value = SharedLoader(key);
                    _shared[key] = value;
                }

                return value;
            }
        }

        public async Task<IReadOnlyDictionary<string, object?>> SharedMapAsync(string key)
            => await SharedAsync(key) as IReadOnlyDictionary<string, object?> ?? new Dictionary<string, object?>();

        public static IReadOnlyList<IReadOnlyDictionary<string, object?>> ItemsOf(IReadOnlyDictionary<string, object?> map, string key)
            => map.TryGetValue(key, out var value) && value is IEnumerable<IReadOnlyDictionary<string, object?>> items ? items.ToList() : Array.Empty<IReadOnlyDictionary<string, object?>>();
        public Func<string, int, IReadOnlyList<ThemePost>> PostsInCategory { get; set; } = (_, _) => Array.Empty<ThemePost>();

        public IReadOnlyList<ThemePost> PostsIn(string? slug, int count)
            => string.IsNullOrWhiteSpace(slug) || count <= 0 ? Array.Empty<ThemePost>() : PostsInCategory(slug.Trim(), count);

        public IReadOnlyList<string> List(string key)
            => Setting(key).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        public ThemePost? Item { get; set; }
        public string ItemStyle { get; set; } = string.Empty;
        public IReadOnlyList<ThemePost> Related { get; set; } = Array.Empty<ThemePost>();
        public ThemePost? PreviousPost { get; set; }
        public ThemePost? NextPost { get; set; }

        public string PathBase { get; set; } = string.Empty;
        public bool IsPreview { get; set; }
        public string OgType { get; set; } = "website";
        public IReadOnlyList<ThemeAlternate> Alternates { get; set; } = Array.Empty<ThemeAlternate>();
        public IReadOnlyList<ThemeLink> Breadcrumbs { get; set; } = Array.Empty<ThemeLink>();
        public ThemePager? Pager { get; set; }
        public ThemeArchive? Archive { get; set; }
        public IList<object> StructuredData { get; } = new List<object>();
        public Func<IList<object>, IList<object>> StructuredDataFilter { get; set; } = items => items;

        private string? _canonicalUrl;
        private string? _robots;
        private string? _image;

        public string CanonicalUrl
        {
            get => _canonicalUrl ?? Absolute(PathBase + Path + (Pager is { Page: > 1 } pager ? "?page=" + pager.Page.ToString(CultureInfo.InvariantCulture) : string.Empty));
            set => _canonicalUrl = value;
        }

        public string Robots
        {
            get => _robots ?? (IsPreview ? "noindex,nofollow" : StatusCode >= 400 ? "noindex,follow" : "index,follow");
            set => _robots = value;
        }

        public string Image
        {
            get => _image ?? Absolute(Post?.Image is { Length: > 0 } image ? image : Site.Logo);
            set => _image = value;
        }

        public string Absolute(string url)
        {
            if (string.IsNullOrEmpty(url))
                return string.Empty;
            if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return url;
            if (url.StartsWith("//", StringComparison.Ordinal))
                return "https:" + url;

            return Site.Url.TrimEnd('/') + "/" + url.TrimStart('/');
        }

        public string SeoHead() => SeoBuilder.Head(this);

        public IReadOnlyDictionary<string, object?> Data { get; set; } = new Dictionary<string, object?>();

        public string Text(string key) => Data.TryGetValue(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;

        public bool Flag(string key) => Data.TryGetValue(key, out var value) && value is true;

        public IReadOnlyList<IReadOnlyDictionary<string, object?>> Items(string key)
            => Data.TryGetValue(key, out var value) && value is IEnumerable<IReadOnlyDictionary<string, object?>> items ? items.ToList() : Array.Empty<IReadOnlyDictionary<string, object?>>();

        public static string Text(IReadOnlyDictionary<string, object?> item, string key)
            => item.TryGetValue(key, out var value) ? Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty : string.Empty;

        public IReadOnlyDictionary<string, IReadOnlyList<ThemeMenuItem>> Menus { get; set; } = new Dictionary<string, IReadOnlyList<ThemeMenuItem>>();

        public IReadOnlyDictionary<string, string> Regions { get; set; } = new Dictionary<string, string>();

        public string Region(string name) => Regions.TryGetValue(name, out var html) ? html : string.Empty;

        public bool HasRegion(string name) => Region(name).Length > 0;

        public IReadOnlyList<ThemeMenuItem> Menu(string location)
            => Menus.TryGetValue(location, out var items) ? items : Array.Empty<ThemeMenuItem>();

        public IReadOnlyDictionary<string, string> Settings
        {
            get => _settings;
            set => _settings = value;
        }

        public string Setting(string key, string fallback = "")
            => _settings.TryGetValue(key, out var value) && value.Length > 0 ? value : fallback;

        public bool IsOn(string key) => Setting(key) == "true";

        public string Asset(string path) => $"/theme-assets/{ThemeId}/{path.TrimStart('/')}";

        public string ThemeVersion { get; set; } = string.Empty;

        public Func<string, string>? VersionedAssetResolver { get; set; }

        public string VersionedAsset(string path) => VersionedAssetResolver?.Invoke(path.TrimStart('/')) ?? Asset(path);

        public bool IsCurrent(string url) => string.Equals(Path.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }
}
