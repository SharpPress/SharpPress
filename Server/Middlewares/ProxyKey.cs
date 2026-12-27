using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.HttpOverrides;
using SharpPress.Models;

namespace SharpPress.Middlewares
{
    public static class ProxyKey
    {
        public const string HeaderName = "X-Proxy-Key";
        public const string Prefix = "sharppress-proxy-key:";

        private const string HostItem = "SharpPress.ForwardedHost";

        private sealed record CachedKey(string Secret, byte[] Value);

        private static CachedKey? _cached;

        public static string Compute(string secret)
            => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Prefix + secret))).ToLowerInvariant();

        public static bool Matches(string? provided, string? secret)
        {
            if (string.IsNullOrEmpty(provided) || string.IsNullOrWhiteSpace(secret))
                return false;

            var cached = _cached;
            if (cached == null || !string.Equals(cached.Secret, secret, StringComparison.Ordinal))
                _cached = cached = new CachedKey(secret, Encoding.ASCII.GetBytes(Compute(secret)));

            return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(provided.Trim().ToLowerInvariant()), cached.Value);
        }

        public static IApplicationBuilder UseProxyKey(this IApplicationBuilder app, Func<string?> secret)
        {
            var options = new ForwardedHeadersOptions
            {
                ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost
            };
            options.KnownNetworks.Clear();
            options.KnownProxies.Clear();

            return app.UseWhen(context => Accept(context.Request, secret()), branch =>
            {
                branch.UseForwardedHeaders(options);
                branch.Use((context, next) =>
                {
                    if (context.Request.Headers.ContainsKey(ForwardedHeadersDefaults.XOriginalHostHeaderName))
                        context.Items[HostItem] = true;
                    return next(context);
                });
            });
        }

        public static bool HasForwardedHost(HttpContext context) => context.Items.ContainsKey(HostItem);

        private static bool Accept(HttpRequest request, string? secret)
        {
            if (!request.Headers.TryGetValue(HeaderName, out var provided))
                return false;

            request.Headers.Remove(HeaderName);
            request.Headers.Remove(ForwardedHeadersDefaults.XOriginalHostHeaderName);
            return Matches(provided.ToString(), secret);
        }
    }
}
