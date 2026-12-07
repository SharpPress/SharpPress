using SharpPress.Helpers;
using SharpPress.Models;

namespace SharpPress.Services.Themes
{
    public class ThemePages
    {
        private readonly ThemeManager _themes;
        private readonly ThemeSettingsStore _settings;
        private readonly ThemeRenderer _renderer;
        private readonly IFilterPipeline _filters;
        private readonly ServerConfig _config;
        private readonly ThemePreviewStore _previews;
        private readonly MenuStore _menus;
        private readonly WidgetStore _widgets;
        private readonly Logger _logger;

        private readonly SharpPress.Services.Localization.TranslationRegistry _translations;
        private readonly Dictionary<string, IDisposable> _themeCatalogs = new(StringComparer.OrdinalIgnoreCase);

        public static string CatalogOwner(string themeId) => "theme:" + themeId;

        public void SyncThemeCatalogs()
        {
            lock (_themeCatalogs)
            {
                foreach (var registration in _themeCatalogs.Values)
                    registration.Dispose();
                _themeCatalogs.Clear();

                foreach (var theme in _themes.Themes)
                {
                    var directory = System.IO.Path.Combine(theme.Directory, "lang");
                    if (Directory.Exists(directory))
                        _themeCatalogs[theme.Id] = _translations.Register(CatalogOwner(theme.Id), directory);
                }
            }
        }

        public SharpPress.Localization.ITranslator TranslatorFor(string themeId)
            => _translations.For(_themes.Chain(themeId).Select(theme => CatalogOwner(theme.Id)).ToArray());

        public IReadOnlyList<(string Code, string Name, string Url, bool IsCurrent)> LanguageLinks(string path, string current)
        {
            var options = SharpPress.Middlewares.CultureMiddleware.Options(_config);
            if (options.Enabled.Count < 2)
                return Array.Empty<(string, string, string, bool)>();

            return options.Enabled.Select(code =>
            {
                var info = System.Globalization.CultureInfo.GetCultureInfo(code);
                var name = info.TextInfo.ToTitleCase(info.NativeName);
                var url = string.Equals(code, options.Default, StringComparison.OrdinalIgnoreCase) ? $"{path}?lang={code}" : $"/{code}{(path == "/" ? "/" : path)}";
                return (code, name, url, string.Equals(code, current, StringComparison.OrdinalIgnoreCase));
            }).ToList();
        }

        public ThemePages(ThemeManager themes, ThemeSettingsStore settings, ThemeRenderer renderer, IFilterPipeline filters, ServerConfig config, ThemePreviewStore previews, MenuStore menus, WidgetStore widgets, Logger logger, SharpPress.Services.Localization.TranslationRegistry translations)
        {
            _translations = translations;
            themes.Changed += SyncThemeCatalogs;
            _widgets = widgets;
            _logger = logger;
            _menus = menus;
            _previews = previews;
            _themes = themes;
            _settings = settings;
            _renderer = renderer;
            _filters = filters;
            _config = config;
            SyncThemeCatalogs();
        }

        public const string LayoutMetaKey = "_layout";

        public static bool IsAdmin(System.Security.Claims.ClaimsPrincipal user)
            => user.Claims.Any(claim => claim.Type == System.Security.Claims.ClaimTypes.Role
                && claim.Value.Split(',', StringSplitOptions.TrimEntries).Contains(nameof(UserRole.Admin)));

        public ThemePreview? PreviewFor(HttpContext context)
        {
            if (!IsAdmin(context.User))
                return null;

            var preview = _previews.Find(context.Request.Query[ThemePreviewStore.QueryKey].ToString());
            return preview != null && _themes.ProblemsFor(preview.ThemeId).Count == 0 ? preview : null;
        }

        public ThemeView Create(HttpContext context, string title)
        {
            var preview = PreviewFor(context);
            var themeId = preview?.ThemeId ?? _themes.Active.Id;
            var overrides = preview?.Overrides;
            var path = context.Items.TryGetValue(SharpPress.Middlewares.SlugRoutingMiddleware.OriginalPathKey, out var original) && original is string originalPath
                ? originalPath
                : context.Request.Path.Value ?? "/";
            var general = _config.SiteSettings?.General;
            var version = $"{AppVersion.Version.Major}.{AppVersion.Version.Minor}.{AppVersion.Version.Patch}";
            var culture = System.Globalization.CultureInfo.CurrentUICulture;
            var lang = string.IsNullOrEmpty(culture.Name) ? SharpPress.Services.Localization.TranslationRegistry.DefaultCulture : culture.Name;

            return new ThemeView
            {
                ThemeId = themeId,
                Translator = TranslatorFor(themeId),
                PluginVersion = _themes.PluginVersion,
                Lang = lang,
                Dir = culture.TextInfo.IsRightToLeft ? "rtl" : "ltr",
                Languages = LanguageLinks(path, lang),
                Site = new ThemeSite
                {
                    Name = string.IsNullOrWhiteSpace(general?.SiteName) ? "SharpPress" : general.SiteName,
                    Description = general?.SiteDescription ?? string.Empty
                },
                User = new ThemeUser
                {
                    IsSignedIn = context.User.Identity?.IsAuthenticated ?? false,
                    Name = context.User.Identity?.Name ?? string.Empty,
                    IsAdmin = IsAdmin(context.User)
                },
                Title = title,
                Path = path,
                Settings = _settings.EffectiveValues(themeId, overrides),
                Menus = _menus.ForView(themeId, path),
                CssVariables = _settings.CssVariables(themeId, overrides),
                CoreStylesheet = $"/assets/app.css?v={version}",
                CoreScript = $"/assets/app.js?v={version}",
                Head = _filters.Apply(FilterKeys.PageHead, string.Empty) ?? string.Empty,
                Footer = _filters.Apply(FilterKeys.PageFooter, string.Empty) ?? string.Empty
            };
        }

        public ThemePost ToThemePost(Post post, bool withContent)
            => new()
            {
                Title = _filters.Apply(FilterKeys.PostTitle, post.Title) ?? string.Empty,
                Url = HomeRoute.LinkFor(post),
                Excerpt = _filters.Apply(FilterKeys.PostExcerpt, post.Excerpt ?? string.Empty) ?? string.Empty,
                Content = withContent ? _filters.Apply(FilterKeys.PostContentRender, post.Content ?? string.Empty) ?? string.Empty : string.Empty,
                Author = post.AuthorUsername ?? string.Empty,
                Image = post.FeaturedImage ?? string.Empty,
                Type = post.Type.ToString(),
                PublishedAt = post.PublishedAt
            };

        public bool HasTemplate(string template, string themeId)
            => _renderer.HasTemplate($"templates/{template}.cshtml", themeId);

        public async Task<string> RenderAsync(ThemeView view, IServiceProvider services)
        {
            view.Regions = await _widgets.RenderAsync(view, services, _logger.Log);
            return await _renderer.RenderPageAsync(view, view.ThemeId);
        }

        public async Task WriteAsync(HttpContext context, ThemeView view)
        {
            var html = await RenderAsync(view, context.RequestServices);
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(html);
        }

        public async Task WriteNotFoundAsync(HttpContext context)
        {
            var view = Create(context, string.Empty);
            view.Title = view.T("theme.notFound.title");
            view.Template = "404";
            view.StatusCode = 404;
            await WriteAsync(context, view);
        }
    }
}
