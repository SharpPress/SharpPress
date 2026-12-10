using SharpPress.Services;
using SharpPress.Models;
using SharpPress.Services.General;
using SharpPress.Helpers;
using SharpPress.Plugins;

namespace SharpPress.Middlewares
{
    public class SlugRoutingMiddleware
    {
        private readonly RequestDelegate _next;

        public SlugRoutingMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public const string OriginalPathKey = "OriginalPath";
        public const string ArchiveKindKey = "ArchiveKind";
        public const string ArchiveSlugKey = "ArchiveSlug";
        public const string ArchivePath = "/Archive";
        public const string PreviewKey = "Preview";
        public const string PostsPageTitleKey = "PostsPageTitle";

        private static readonly HashSet<string> ArchiveKinds = new(StringComparer.Ordinal) { "category", "tag", "author" };

        public static string? LocalTarget(string? pathBase, string path, string? query)
        {
            var prefix = pathBase ?? string.Empty;
            if (prefix.Length > 0 && (prefix.Length > 20 || !prefix.StartsWith('/') || !prefix[1..].All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
                return null;

            var target = prefix + path + (query ?? string.Empty);
            var local = target.StartsWith('/') && !target.StartsWith("//") && !target.StartsWith("/\\") && Uri.IsWellFormedUriString(target, UriKind.Relative);
            return local ? target : null;
        }

        public async Task InvokeAsync(HttpContext context, IPostService postService, PluginEndpointDataSource pluginEndpoints)
        {
            var path = context.Request.Path.Value;
            context.Items[OriginalPathKey] = path ?? "/";

            if (path == "/" && context.RequestServices?.GetService<ConfigManager>()?.Config.SiteSettings?.General?.HomePage is { Length: > 0 } homePage)
            {
                var (homePath, homeSlug) = HomeRoute.Choice(homePage);
                if (homePath != null)
                {
                    context.Request.Path = homePath;
                    await _next(context);
                    return;
                }

                if (homeSlug != null && await postService.GetPostBySlugAsync(homeSlug) is { Status: PostStatus.Published } homePost)
                {
                    context.Items["ResolvedPost"] = homePost;
                    context.Request.Path = "/PostView";
                    await _next(context);
                    return;
                }
            }

            if (HomeRoute.ShouldShowHomePage(path, Path.Combine(AppContext.BaseDirectory, "public_html"))
                && !pluginEndpoints.Endpoints.OfType<RouteEndpoint>().Any(e => e.RoutePattern.RawText == "/"))
            {
                context.Request.Path = HomeRoute.PagePath;
                await _next(context);
                return;
            }

            if (!string.IsNullOrEmpty(path) && path != "/")
            {
                var segments = path.Trim('/').Split('/');
                if (segments.Length >= 2)
                {
                    var prefix = segments[0].ToLowerInvariant();
                    var slug = segments[1];

                    if (segments.Length == 2 && (prefix == "blog" || prefix == "article" || prefix == "page"))
                    {
                        var post = await postService.GetPostBySlugAsync(slug);
                        if (post != null && (post.Status == PostStatus.Published || IsPreview(context, post)))
                        {
                            var preview = post.Status != PostStatus.Published;
                            var canonical = HomeRoute.LinkFor(post);
                            if (!preview && !canonical.StartsWith("/" + prefix + "/", StringComparison.Ordinal) && await RedirectToAsync(context, canonical))
                                return;

                            await ResolvePostAsync(context, post, preview);
                            return;
                        }
                    }
                    else if (segments.Length == 2 && ArchiveKinds.Contains(prefix) && slug.Length > 0)
                    {
                        context.Items[ArchiveKindKey] = prefix;
                        context.Items[ArchiveSlugKey] = slug;
                        context.Request.Path = ArchivePath;
                        await _next(context);
                        return;
                    }
                }
                else if (segments.Length == 1 && string.Equals(segments[0], "search", StringComparison.OrdinalIgnoreCase))
                {
                    context.Items[ArchiveKindKey] = "search";
                    context.Items[ArchiveSlugKey] = string.Empty;
                    context.Request.Path = ArchivePath;
                    await _next(context);
                    return;
                }

                if (!string.IsNullOrEmpty(Permalinks.Pattern) && await TryPermalinkAsync(context, postService, pluginEndpoints, path))
                    return;
            }

            await _next(context);
        }

        private async Task<bool> TryPermalinkAsync(HttpContext context, IPostService postService, PluginEndpointDataSource pluginEndpoints, string path)
        {
            var segments = path.Trim('/').Split('/');
            var first = segments[0];
            var config = context.RequestServices?.GetService<ConfigManager>()?.Config;
            IEnumerable<string> languages = config is null ? Array.Empty<string>() : CultureMiddleware.Options(config).Enabled;
            if (Permalinks.IsReserved(first, languages) || PluginOwns(pluginEndpoints, first))
                return false;

            var match = Permalinks.Match(path);
            var post = match is null
                ? null
                : match.Id is { } id ? await postService.GetPostByIdAsync(id) : await postService.GetPostBySlugAsync(match.Slug ?? string.Empty);
            if (match is null && segments.Length == 1 && await postService.GetPostBySlugAsync(first) is { Type: PostType.Page } page)
                post = page;
            if (post is null || (post.Status != PostStatus.Published && !IsPreview(context, post)))
                return false;

            var preview = post.Status != PostStatus.Published;
            if (!preview && !string.Equals(HomeRoute.LinkFor(post), path, StringComparison.Ordinal) && await RedirectToAsync(context, HomeRoute.LinkFor(post)))
                return true;

            await ResolvePostAsync(context, post, preview);
            return true;
        }

        private async Task ResolvePostAsync(HttpContext context, Post post, bool preview)
        {
            if (await TryServePostsPageAsync(context, post, preview))
                return;

            if (preview)
                context.Items[PreviewKey] = true;
            context.Items["ResolvedPost"] = post;
            context.Request.Path = "/PostView";
            await _next(context);
        }

        private async Task<bool> TryServePostsPageAsync(HttpContext context, Post post, bool preview)
        {
            var general = context.RequestServices?.GetService<ConfigManager>()?.Config.SiteSettings?.General;
            if (preview || post.Type != PostType.Page || general is null || string.IsNullOrEmpty(general.PostsPage)
                || !string.Equals(general.PostsPage, post.Slug, StringComparison.OrdinalIgnoreCase)
                || HomeRoute.Choice(general.HomePage).Slug == null)
                return false;

            context.Items[PostsPageTitleKey] = post.Title;
            context.Request.Path = HomeRoute.PagePath;
            await _next(context);
            return true;
        }

        private static async Task<bool> RedirectToAsync(HttpContext context, string canonical)
        {
            var target = LocalTarget(context.Request.PathBase.Value, canonical, context.Request.QueryString.Value);
            if (target == null)
                return false;

            await Results.LocalRedirect(target, permanent: true).ExecuteAsync(context);
            return true;
        }

        private static bool IsPreview(HttpContext context, Post post)
            => post.Status is not (PostStatus.Published or PostStatus.Trash)
               && context.Request.Query["preview"] == "1"
               && SharpPress.Services.Themes.ThemePages.IsAdmin(context.User);

        private static bool PluginOwns(PluginEndpointDataSource pluginEndpoints, string first)
            => pluginEndpoints.Endpoints.OfType<RouteEndpoint>()
                .Any(endpoint => string.Equals(FirstSegment(endpoint.RoutePattern.RawText), first, StringComparison.OrdinalIgnoreCase));

        private static string FirstSegment(string? route) => (route ?? string.Empty).Trim('/').Split('/')[0];
    }
}
