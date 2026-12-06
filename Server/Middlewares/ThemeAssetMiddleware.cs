using Microsoft.AspNetCore.StaticFiles;
using SharpPress.Plugins;
using SharpPress.Services.Themes;

namespace SharpPress.Middlewares
{
    public class ThemeAssetMiddleware
    {
        public const string Prefix = "/theme-assets/";

        private static readonly FileExtensionContentTypeProvider ContentTypes = new();
        private readonly RequestDelegate _next;

        public ThemeAssetMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public static string? Resolve(ThemeManager themes, string requestPath)
        {
            if (!requestPath.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                return null;

            var rest = requestPath[Prefix.Length..];
            var slash = rest.IndexOf('/');
            if (slash <= 0)
                return null;

            var themeId = rest[..slash];
            var relative = Uri.UnescapeDataString(rest[(slash + 1)..]).Replace('\\', '/');
            if (!relative.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) || relative.Contains(".."))
                return null;

            if (themes.Find(themeId) == null)
                return null;

            foreach (var theme in themes.Chain(themeId))
            {
                var path = Path.GetFullPath(Path.Combine(theme.Directory, relative));
                if (PluginPaths.IsInside(Path.Combine(theme.Directory, "assets"), path) && File.Exists(path))
                    return path;
            }

            return null;
        }

        public async Task InvokeAsync(HttpContext context, ThemeManager themes)
        {
            var path = Resolve(themes, context.Request.Path.Value ?? string.Empty);
            if (path == null)
            {
                await _next(context);
                return;
            }

            if (!ContentTypes.TryGetContentType(path, out var contentType))
                contentType = "application/octet-stream";

            context.Response.ContentType = contentType;
            context.Response.Headers.CacheControl = "public, max-age=300";
            context.Response.Headers.XContentTypeOptions = "nosniff";
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            await context.Response.SendFileAsync(path);
        }
    }
}
