using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Plugins
{
    public sealed class PluginPages : IPluginPages
    {
        private readonly IServiceProvider _services;

        public PluginPages(IServiceProvider services)
        {
            _services = services;
        }

        public async Task<string> RenderAsync(HttpContext http, string title, string bodyHtml, string? bodyClass = null)
        {
            var pages = _services.GetRequiredService<ThemePages>();
            var view = pages.Create(http, title);
            view.Body = bodyHtml;
            view.BodyClass = bodyClass ?? string.Empty;
            return await pages.RenderAsync(view, http.RequestServices);
        }

        public static bool IsValidTemplate(string template)
            => template.Length is > 0 and <= 100
               && template.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '/')
               && !template.StartsWith('/') && !template.EndsWith('/') && !template.Contains("//");

        public bool ThemeHasTemplate(string template)
        {
            if (!IsValidTemplate(template))
                return false;

            var themes = _services.GetRequiredService<ThemeManager>();
            return _services.GetRequiredService<ThemePages>().HasTemplate(template, themes.Active.Id);
        }

        public async Task<bool> WriteTemplateAsync(HttpContext http, string template, string title, IReadOnlyDictionary<string, object?> data, int statusCode = StatusCodes.Status200OK, string? bodyClass = null)
        {
            if (!IsValidTemplate(template))
                return false;

            var pages = _services.GetRequiredService<ThemePages>();
            var view = pages.Create(http, title);
            if (!pages.HasTemplate(template, view.ThemeId))
                return false;

            view.Template = template;
            view.Data = data;
            view.BodyClass = bodyClass ?? string.Empty;
            view.StatusCode = statusCode;

            string html;
            try
            {
                html = await pages.RenderAsync(view, http.RequestServices);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _services.GetRequiredService<Logger>().LogWarning($"Theme template '{template}' failed, using the plugin page: {ex.Message}");
                return false;
            }

            http.Response.StatusCode = statusCode;
            http.Response.ContentType = "text/html; charset=utf-8";
            await http.Response.WriteAsync(html);
            return true;
        }

        public async Task WriteAsync(HttpContext http, string title, string bodyHtml, int statusCode = StatusCodes.Status200OK, string? bodyClass = null)
        {
            var html = await RenderAsync(http, title, bodyHtml, bodyClass);
            http.Response.StatusCode = statusCode;
            http.Response.ContentType = "text/html; charset=utf-8";
            await http.Response.WriteAsync(html);
        }
    }
}
