using System.Globalization;
using Microsoft.Net.Http.Headers;
using SharpPress.Models;
using SharpPress.Services.Localization;

namespace SharpPress.Middlewares
{
    public sealed record LanguageOptions(string Default, IReadOnlyList<string> Enabled);

    public class CultureMiddleware
    {
        public const string CookieName = "sp_lang";
        public const string ItemsKey = "Culture";
        public const string QueryKey = "lang";

        private readonly RequestDelegate _next;

        public CultureMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public static LanguageOptions Options(ServerConfig config)
        {
            var general = config.SiteSettings?.General;
            var hasConfigured = TranslationRegistry.IsValidCultureName(config.Language);
            var configured = hasConfigured ? config.Language! : TranslationRegistry.DefaultCulture;
            var fallback = hasConfigured && config.SetupStep < 3 ? configured : TranslationRegistry.IsValidCultureName(general?.DefaultLanguage) ? general!.DefaultLanguage : configured;
            var enabled = (general?.EnabledLanguages ?? new List<string>())
                .Where(TranslationRegistry.IsValidCultureName)
                .Prepend(fallback)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new LanguageOptions(fallback, enabled);
        }

        public static string? Match(IEnumerable<string> enabled, string? requested)
            => string.IsNullOrWhiteSpace(requested) ? null : enabled.FirstOrDefault(name => string.Equals(name, requested.Trim(), StringComparison.OrdinalIgnoreCase));

        public static (string? Culture, string Path) SplitPrefix(LanguageOptions options, string path)
        {
            var trimmed = path.TrimStart('/');
            var slash = trimmed.IndexOf('/');
            var first = slash < 0 ? trimmed : trimmed[..slash];
            var culture = Match(options.Enabled, first);
            if (culture == null || string.Equals(culture, options.Default, StringComparison.OrdinalIgnoreCase))
                return (null, path);

            return (culture, slash < 0 ? "/" : trimmed[slash..]);
        }

        public static string? FromAcceptLanguage(IEnumerable<string> enabled, string? header)
        {
            if (string.IsNullOrWhiteSpace(header) || !StringWithQualityHeaderValue.TryParseList(header.Split(','), out var values))
                return null;

            var list = enabled.ToList();
            foreach (var value in values.OrderByDescending(item => item.Quality ?? 1))
            {
                var name = value.Value.Value;
                if (name == null || name == "*")
                    continue;

                var exact = Match(list, name);
                if (exact != null)
                    return exact;

                var language = name.Split('-')[0];
                var partial = list.FirstOrDefault(item => string.Equals(item.Split('-')[0], language, StringComparison.OrdinalIgnoreCase));
                if (partial != null)
                    return partial;
            }

            return null;
        }

        public static string Resolve(LanguageOptions options, string? prefix, string? query, string? cookie, string? acceptLanguage)
            => prefix
               ?? Match(options.Enabled, query)
               ?? Match(options.Enabled, cookie)
               ?? FromAcceptLanguage(options.Enabled, acceptLanguage)
               ?? options.Default;

        public static LanguageOptions OptionsFor(ServerConfig config, TranslationRegistry registry)
        {
            var options = Options(config);
            return config.SetupStep < 4
                ? options with { Enabled = options.Enabled.Concat(registry.AvailableCultures()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() }
                : options;
        }

        public async Task InvokeAsync(HttpContext context, ServerConfig config, TranslationRegistry registry)
        {
            var options = OptionsFor(config, registry);
            var (prefix, rest) = SplitPrefix(options, context.Request.Path.Value ?? "/");
            if (prefix != null)
            {
                context.Request.PathBase = context.Request.PathBase.Add("/" + prefix);
                context.Request.Path = rest;
            }

            var query = Match(options.Enabled, context.Request.Query[QueryKey].ToString());
            if (query != null)
                context.Response.Cookies.Append(CookieName, query, new CookieOptions { HttpOnly = true, SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax, IsEssential = true, MaxAge = TimeSpan.FromDays(365), Secure = context.Request.IsHttps });

            context.Request.Cookies.TryGetValue(CookieName, out var cookie);
            var culture = Resolve(options, prefix, query, cookie, context.Request.Headers.AcceptLanguage.ToString());

            var info = CultureInfo.GetCultureInfo(culture);
            CultureInfo.CurrentUICulture = info;
            context.Items[ItemsKey] = info.Name;
            context.Response.Headers.ContentLanguage = info.Name;

            await _next(context);
        }
    }
}
