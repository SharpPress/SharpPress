using Microsoft.AspNetCore.Http;

namespace SharpPress.Plugins
{
    public interface IPluginPages
    {
        Task<string> RenderAsync(HttpContext http, string title, string bodyHtml, string? bodyClass = null);

        Task WriteAsync(HttpContext http, string title, string bodyHtml, int statusCode = StatusCodes.Status200OK, string? bodyClass = null);

        bool ThemeHasTemplate(string template);

        Task WritePageAsync(HttpContext http, PluginPage page);

        IDisposable Share(string key, Func<HttpContext, Task<object?>> provider);

        string SiteUrl(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host.Value}";

        Task<bool> WriteTemplateAsync(HttpContext http, string template, string title, IReadOnlyDictionary<string, object?> data, int statusCode = StatusCodes.Status200OK, string? bodyClass = null);
    }
}
