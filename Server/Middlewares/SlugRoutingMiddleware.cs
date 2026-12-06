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

        public async Task InvokeAsync(HttpContext context, IPostService postService, ITaxonomyService taxonomyService, PluginEndpointDataSource pluginEndpoints)
        {
            var path = context.Request.Path.Value;
            context.Items[OriginalPathKey] = path ?? "/";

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

                    if (prefix == "blog" || prefix == "article" || prefix == "page")
                    {
                        var post = await postService.GetPostBySlugAsync(slug);
                        if (post != null && post.Status == PostStatus.Published)
                        {
                            context.Items["ResolvedPost"] = post;
                            context.Request.Path = "/PostView";
                            await _next(context);
                            return;
                        }
                    }
                    else if (prefix == "category")
                    {
                        var category = await taxonomyService.GetCategoryBySlugAsync(slug);
                        if (category != null)
                        {
                            context.Items["ResolvedCategory"] = category;
                            context.Request.Path = "/CategoryView";
                            await _next(context);
                            return;
                        }
                    }
                    else if (prefix == "tag")
                    {
                        var tag = await taxonomyService.GetTagBySlugAsync(slug);
                        if (tag != null)
                        {
                            context.Items["ResolvedTag"] = tag;
                            context.Request.Path = "/TagView";
                            await _next(context);
                            return;
                        }
                    }
                }
            }

            await _next(context);
        }
    }
}
