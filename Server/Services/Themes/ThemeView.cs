using System.Globalization;

namespace SharpPress.Services.Themes
{
    public class ThemeSite
    {
        public string Name { get; init; } = "SharpPress";
        public string Description { get; init; } = string.Empty;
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
        public string Content { get; init; } = string.Empty;
        public string Author { get; init; } = string.Empty;
        public string Image { get; init; } = string.Empty;
        public string Type { get; init; } = string.Empty;
        public DateTime? PublishedAt { get; init; }

        public string PublishedIso => PublishedAt?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty;
        public string PublishedText => PublishedAt?.ToString("D", CultureInfo.CurrentCulture) ?? string.Empty;
    }

    public class ThemeView
    {
        private IReadOnlyDictionary<string, string> _settings = new Dictionary<string, string>();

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
        public string CssVariables { get; set; } = string.Empty;
        public string CoreStylesheet { get; set; } = "/assets/app.css";
        public string CoreScript { get; set; } = "/assets/app.js";
        public int StatusCode { get; set; } = 200;
        public IReadOnlyList<ThemePost> Posts { get; set; } = Array.Empty<ThemePost>();
        public ThemePost? Post { get; set; }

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

        public bool IsCurrent(string url) => string.Equals(Path.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }
}
