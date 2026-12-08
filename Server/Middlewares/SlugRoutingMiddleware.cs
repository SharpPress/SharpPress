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
                        if (post != null && post.Status == PostStatus.Published)
                        {
                            var canonical = HomeRoute.LinkFor(post);
                            if (!canonical.StartsWith("/" + prefix + "/", StringComparison.Ordinal))
                            {
                                var target = LocalTarget(context.Request.PathBase.Value, canonical, context.Request.QueryString.Value);
                                if (target != null)
                                {
                                    await Results.LocalRedirect(target, permanent: true).ExecuteAsync(context);
                                    return;
                                }
                            }

                            context.Items["ResolvedPost"] = post;
                            context.Request.Path = "/PostView";
                            await _next(context);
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
            }

            await _next(context);
        }
    }
}
