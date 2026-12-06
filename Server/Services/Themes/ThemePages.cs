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

        public ThemePages(ThemeManager themes, ThemeSettingsStore settings, ThemeRenderer renderer, IFilterPipeline filters, ServerConfig config, ThemePreviewStore previews, MenuStore menus, WidgetStore widgets, Logger logger)
        {
            _widgets = widgets;
            _logger = logger;
            _menus = menus;
            _previews = previews;
            _themes = themes;
            _settings = settings;
            _renderer = renderer;
            _filters = filters;
            _config = config;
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

            return new ThemeView
            {
                ThemeId = themeId,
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
            var view = Create(context, "Page not found");
            view.Template = "404";
            view.StatusCode = 404;
            await WriteAsync(context, view);
        }
    }
}
