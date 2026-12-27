using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Plugins
{
    public sealed class PluginPages : IPluginPages
    {
        private readonly IServiceProvider _services;
        private readonly string _owner;
        private readonly Action<IDisposable> _track;

        public PluginPages(IServiceProvider services, string owner = "", Action<IDisposable>? track = null)
        {
            _services = services;
            _owner = owner;
            _track = track ?? (_ => { });
        }

        public string SiteUrl(HttpContext http)
            => ThemePages.SiteUrl(SharpPress.Middlewares.ProxyKey.HasForwardedHost(http) ? null : _services.GetService<ServerConfig>()?.PanelDomain, http.Request);

        public IDisposable Share(string key, Func<HttpContext, Task<object?>> provider)
        {
            var registration = _services.GetRequiredService<SharedDataRegistry>().Register(_owner, key, provider);
            _track(registration);
            return registration;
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

        public async Task WritePageAsync(HttpContext http, PluginPage page)
        {
            var pages = _services.GetRequiredService<ThemePages>();
            var view = pages.Create(http, page.Title);
            view.BodyClass = page.BodyClass ?? string.Empty;
            view.StatusCode = page.StatusCode;
            view.Data = page.Data;
            view.Head = page.Head + view.Head;
            if (!string.IsNullOrWhiteSpace(page.Description))
                view.Description = page.Description;
            if (!string.IsNullOrWhiteSpace(page.Robots))
                view.Robots = page.Robots;
            if (!string.IsNullOrWhiteSpace(page.CanonicalPath) && page.CanonicalPath.StartsWith('/') && !page.CanonicalPath.StartsWith("//"))
                view.CanonicalUrl = view.Absolute(view.PathBase + page.CanonicalPath);
            if (!string.IsNullOrWhiteSpace(page.Image))
                view.Image = view.Absolute(page.Image);
            if (!string.IsNullOrWhiteSpace(page.OgType))
                view.OgType = page.OgType;
            if (page.Breadcrumbs.Count > 0)
                view.Breadcrumbs = new[] { new ThemeLink(view.Site.Name, "/") }.Concat(page.Breadcrumbs.Select(link => new ThemeLink(link.Label, link.Url))).ToList();
            foreach (var item in page.StructuredData)
                view.StructuredData.Add(item);

            var template = page.Templates.FirstOrDefault(name => IsValidTemplate(name) && pages.HasTemplate(name, view.ThemeId));
            string? html = null;
            if (template != null)
            {
                view.Template = template;
                try
                {
                    html = await pages.RenderAsync(view, http.RequestServices);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _services.GetRequiredService<Logger>().LogWarning($"Theme template '{template}' failed, using the plugin page: {ex.Message}");
                }
            }

            if (html == null)
            {
                view.Template = string.Empty;
                view.Body = page.Body;
                html = await pages.RenderAsync(view, http.RequestServices);
            }

            http.Response.StatusCode = page.StatusCode;
            http.Response.ContentType = "text/html; charset=utf-8";
            await http.Response.WriteAsync(html);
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
