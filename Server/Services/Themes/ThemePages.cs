using Microsoft.AspNetCore.Hosting;
using SharpPress.Helpers;
using SharpPress.Middlewares;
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

        public static string SiteUrl(string? configured, HttpRequest request)
        {
            var value = (configured ?? string.Empty).Trim();
            if (value.Length > 0 && !string.Equals(value, "example.com", StringComparison.OrdinalIgnoreCase))
                return ConfigManager.NormalizeUrl(value);

            return request.Host.HasValue ? $"{request.Scheme}://{request.Host.Value}" : ConfigManager.NormalizeUrl(value);
        }

        public IReadOnlyList<string> Stylesheets(string themeId)
            => _themes.Chain(themeId).Reverse()
                .Where(theme => theme.Manifest != null)
                .SelectMany(theme => theme.Manifest!.Styles
                    .Where(ThemeManifestReader.IsValidStylePath)
                    .Select(style => ThemeAssetUrl(theme.Id, style)))
                .ToList();

        public string ThemeAssetUrl(string themeId, string path)
        {
            var url = $"/theme-assets/{themeId}/{path}";
            var file = ThemeAssetMiddleware.Resolve(_themes, url);
            var hash = file == null ? null : AssetFingerprint.OfFile(file);
            return hash == null ? url : $"{url}?v={hash}";
        }

        public static string CoreAssetUrl(IWebHostEnvironment? environment, string path, string fallback)
        {
            var file = environment == null ? null : Path.Combine(environment.WebRootPath, path.Replace('/', Path.DirectorySeparatorChar));
            var hash = file == null ? null : AssetFingerprint.OfFile(file);
            return $"/{path}?v={hash ?? fallback}";
        }

        public static Func<string, int, IReadOnlyList<ThemePost>> CategoryPosts(SharpPress.Services.General.PostIndex index, Func<Post, ThemePost> convert)
            => (slug, count) => index.Category(slug) is { } category
                ? index.InCategory(category.Id).Take(count).Select(convert).ToList()
                : Array.Empty<ThemePost>();

        public async Task AttachPostsAsync(ThemeView view, IServiceProvider? services)
        {
            if (services?.GetService(typeof(SharpPress.Services.General.PostQueries)) is not SharpPress.Services.General.PostQueries queries)
                return;

            var index = await queries.IndexAsync();
            view.PostsInCategory = CategoryPosts(index, post => ToThemePost(post, index));
        }

        public IReadOnlyList<ThemeAlternate> Alternates(string siteUrl, string path)
        {
            var options = SharpPress.Middlewares.CultureMiddleware.Options(_config);
            if (options.Enabled.Count < 2)
                return Array.Empty<ThemeAlternate>();

            var root = siteUrl.TrimEnd('/');
            string Url(string code) => string.Equals(code, options.Default, StringComparison.OrdinalIgnoreCase)
                ? root + path
                : root + "/" + code + (path == "/" ? "/" : path);

            return options.Enabled.Select(code => new ThemeAlternate(code, Url(code)))
                .Append(new ThemeAlternate("x-default", Url(options.Default)))
                .ToList();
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
            var environment = context.RequestServices?.GetService<IWebHostEnvironment>();
            var culture = System.Globalization.CultureInfo.CurrentUICulture;
            var lang = string.IsNullOrEmpty(culture.Name) ? SharpPress.Services.Localization.TranslationRegistry.DefaultCulture : culture.Name;
            var settings = _settings.EffectiveValues(themeId, overrides);
            var siteUrl = SiteUrl(_config.PanelDomain, context.Request);

            var view = new ThemeView
            {
                PathBase = context.Request.PathBase.Value ?? string.Empty,
                VersionedAssetResolver = path => ThemeAssetUrl(themeId, path),
                ThemeStylesheet = ThemeAssetUrl(themeId, "assets/theme.css"),
                ThemeScript = ThemeAssetUrl(themeId, "assets/theme.js"),
                Stylesheets = Stylesheets(themeId),
                SharedLoader = key => context.RequestServices?.GetService(typeof(SharpPress.Plugins.SharedDataRegistry)) is SharpPress.Plugins.SharedDataRegistry shared
                    ? shared.GetAsync(context, key)
                    : Task.FromResult<object?>(null),
                IsPreview = preview != null,
                Alternates = Alternates(siteUrl, path),
                StructuredDataFilter = items => _filters.Apply<IList<object>>(FilterKeys.StructuredData, items) ?? items,
                ThemeId = themeId,
                ThemeVersion = Uri.EscapeDataString(_themes.Find(themeId)?.Manifest?.Version ?? version),
                Translator = TranslatorFor(themeId),
                PluginVersion = _themes.PluginVersion,
                Lang = lang,
                Dir = culture.TextInfo.IsRightToLeft ? "rtl" : "ltr",
                Languages = LanguageLinks(path, lang),
                Site = new ThemeSite
                {
                    Name = string.IsNullOrWhiteSpace(general?.SiteName) ? "SharpPress" : general.SiteName,
                    Description = general?.SiteDescription ?? string.Empty,
                    Url = siteUrl,
                    Logo = settings.TryGetValue("logo", out var logo) ? logo : string.Empty,
                    Locale = SharpPress.Middlewares.CultureMiddleware.Options(_config).Default
                },
                User = new ThemeUser
                {
                    IsSignedIn = context.User.Identity?.IsAuthenticated ?? false,
                    Name = context.User.Identity?.Name ?? string.Empty,
                    IsAdmin = IsAdmin(context.User)
                },
                Title = title,
                Path = path,
                Settings = settings,
                Menus = _menus.ForView(themeId, path),
                CssVariables = _settings.CssVariables(themeId, overrides),
                CoreStylesheet = CoreAssetUrl(environment, "assets/app.css", version),
                CoreScript = CoreAssetUrl(environment, "assets/app.js", version),
                Head = _filters.Apply(FilterKeys.PageHead, string.Empty) ?? string.Empty,
                Footer = _filters.Apply(FilterKeys.PageFooter, string.Empty) ?? string.Empty,
                FooterBadges = _filters.Apply(FilterKeys.PageFooterBadges, string.Empty) ?? string.Empty
            };
            if (general?.DiscourageSearchEngines == true)
                view.Robots = "noindex,nofollow";
            if (view.User.IsAdmin && !view.IsPreview)
            {
                view.AdminBarActive = true;
                view.Head += $"<link rel=\"stylesheet\" href=\"{view.PathBase}{CoreAssetUrl(environment, "assets/admin-bar.css", version)}\" />";
            }
            var translator = context.RequestServices?.GetService<SharpPress.Localization.ITranslator>();
            if (translator != null)
                view.AdminBarHtml = AdminBar.Html(view, translator);
            return view;
        }

        public static IReadOnlyList<ThemeLink> PostBreadcrumbs(string home, ThemePost post)
        {
            var crumbs = new List<ThemeLink> { new(home, "/") };
            if (post.Categories.Count > 0)
                crumbs.Add(post.Categories[0]);
            crumbs.Add(new ThemeLink(post.Title, post.Url));
            return crumbs;
        }

        public static string AuthorLink(string? username) => string.IsNullOrEmpty(username) ? string.Empty : "/author/" + Uri.EscapeDataString(username);

        public static string CategoryLink(string? slug) => "/category/" + Uri.EscapeDataString(slug ?? string.Empty);

        public static string TagLink(string? slug) => "/tag/" + Uri.EscapeDataString(slug ?? string.Empty);

        public ThemePost ToThemePost(Post post, bool withContent, IEnumerable<Category>? categories = null, IEnumerable<Tag>? tags = null)
            => new()
            {
                Id = post.Id,
                UpdatedAt = post.UpdatedAt,
                AuthorUrl = AuthorLink(post.AuthorUsername),
                ReadingMinutes = ThemePost.MinutesToRead(post.Content),
                Categories = (categories ?? Enumerable.Empty<Category>()).Select(category => new ThemeLink(category.Name, CategoryLink(category.Slug))).ToList(),
                Tags = (tags ?? Enumerable.Empty<Tag>()).Select(tag => new ThemeLink(tag.Name, TagLink(tag.Slug))).ToList(),
                Title = _filters.Apply(FilterKeys.PostTitle, post.Title) ?? string.Empty,
                Url = HomeRoute.LinkFor(post),
                Excerpt = withContent || !SharpPress.Services.General.PostPasswords.IsProtected(post) ? _filters.Apply(FilterKeys.PostExcerpt, post.Excerpt ?? string.Empty) ?? string.Empty : string.Empty,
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
            await AttachPostsAsync(view, services);
            view.Regions = await _widgets.RenderAsync(view, services, _logger.Log);
            return await _renderer.RenderPageAsync(view, view.ThemeId);
        }

        public async Task WriteAsync(HttpContext context, ThemeView view)
        {
            var html = await RenderAsync(view, context.RequestServices);
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.WriteAsync(html);
        }

        public async Task<ThemeView> NotFoundViewAsync(HttpContext context)
        {
            var view = Create(context, string.Empty);
            view.Title = view.T("theme.notFound.title");
            view.Template = "404";
            view.StatusCode = 404;
            view.BodyClass = "page-404";
            if (context.RequestServices?.GetService(typeof(SharpPress.Services.General.PostQueries)) is SharpPress.Services.General.PostQueries queries)
            {
                var index = await queries.IndexAsync();
                view.Posts = index.Listed.Take(3).Select(post => ToThemePost(post, index)).ToList();
            }

            context.Response.StatusCode = 404;
            return view;
        }

        public async Task<string> RenderNotFoundAsync(HttpContext context)
            => await RenderAsync(await NotFoundViewAsync(context), context.RequestServices);

        public async Task WriteNotFoundAsync(HttpContext context)
            => await WriteAsync(context, await NotFoundViewAsync(context));

        public ThemePost ToThemePost(Post post, SharpPress.Services.General.PostIndex index, bool withContent = false)
            => ToThemePost(post, withContent, index.CategoriesOf(post.Id), index.TagsOf(post.Id));
    }
}
