using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SharpPress.Middlewares
{
    public static class Boost
    {
        public const string ShellKey = "SharpPress.Shell";
        public const string FragmentKey = "SharpPress.BoostFragment";
        public const string SiteShell = "site";

        public static bool IsBoosted(HttpRequest request)
            => request.Headers["HX-Request"] == "true" && request.Headers["HX-Boosted"] == "true" && request.Headers["HX-History-Restore-Request"] != "true";

        public static string RequestedShell(HttpRequest request)
            => request.Headers["X-Shell"].ToString() is { Length: > 0 } shell ? shell : SiteShell;

        public static bool WantsFragment(HttpContext context, string shell)
            => IsBoosted(context.Request) && RequestedShell(context.Request) == shell;

        public static void Use(HttpContext context, string shell, bool fragment = false)
        {
            context.Items[ShellKey] = shell;
            if (fragment)
                context.Items[FragmentKey] = true;
        }

        private static readonly Regex HtmlTag = new(@"<html\b([^>]*)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HeadPart = new(@"<head\b[^>]*>([\s\S]*?)</head>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex BodyPart = new(@"<body\b([^>]*)>([\s\S]*)</body>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Title = new(@"<title\b[^>]*>[\s\S]*?</title>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Assets = new(@"<link\b[^>]*\brel\s*=\s*[""']?stylesheet[^>]*>|<script\b[^>]*\bsrc\s*=[^>]*>\s*</script>", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string Attribute(string attributes, string name)
        {
            var match = Regex.Match(attributes, $@"\b{name}\s*=\s*(?:""([^""]*)""|'([^']*)'|([^\s>]+))", RegexOptions.IgnoreCase);
            return match.Success ? WebUtility.HtmlDecode(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value) : string.Empty;
        }

        public static (string Html, string Shell)? Extract(string page)
        {
            var body = BodyPart.Match(page);
            if (!body.Success)
                return null;

            var html = HtmlTag.Match(page);
            var head = HeadPart.Match(page);
            var headText = head.Success ? head.Groups[1].Value : string.Empty;
            var builder = new StringBuilder();
            builder.Append(Title.Match(headText).Value);
            builder.Append("<div data-boost-head hidden>");
            foreach (Match asset in Assets.Matches(headText))
                builder.Append(asset.Value);
            builder.Append("</div>");
            builder.Append(body.Groups[2].Value);

            var attributes = html.Success ? html.Groups[1].Value : string.Empty;
            var shell = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["sp:shell"] = new Dictionary<string, string>
                {
                    ["lang"] = Attribute(attributes, "lang"),
                    ["dir"] = Attribute(attributes, "dir"),
                    ["bodyClass"] = Attribute(body.Groups[1].Value, "class")
                }
            });
            return (builder.ToString(), shell);
        }
    }

    public class BoostMiddleware
    {
        private readonly RequestDelegate _next;

        public BoostMiddleware(RequestDelegate next)
        {
            _next = next;
        }

        public async Task InvokeAsync(HttpContext context)
        {
            if (!Boost.IsBoosted(context.Request))
            {
                await _next(context);
                return;
            }

            var response = context.Response;
            var original = response.Body;
            await using var buffer = new MemoryStream();
            response.Body = buffer;
            try
            {
                await _next(context);
            }
            finally
            {
                response.Body = original;
            }

            response.Headers.Append("Vary", "HX-Request");
            response.Headers.CacheControl = "no-store";

            var redirected = response.StatusCode is >= 300 and < 400;
            var html = (response.ContentType ?? string.Empty).Contains("text/html", StringComparison.OrdinalIgnoreCase);
            var shell = context.Items[Boost.ShellKey] as string ?? Boost.SiteShell;

            if (redirected || context.Items.ContainsKey(Boost.FragmentKey))
            {
                buffer.Position = 0;
                await buffer.CopyToAsync(original, context.RequestAborted);
                return;
            }

            var extracted = html && shell == Boost.RequestedShell(context.Request)
                ? Boost.Extract(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length))
                : null;

            if (extracted == null)
            {
                response.Clear();
                response.StatusCode = StatusCodes.Status200OK;
                response.Headers.Append("Vary", "HX-Request");
                response.Headers.CacheControl = "no-store";
                response.Headers["HX-Redirect"] = context.Request.PathBase + context.Request.Path + context.Request.QueryString;
                return;
            }

            var bytes = Encoding.UTF8.GetBytes(extracted.Value.Html);
            response.ContentLength = bytes.Length;
            response.Headers["HX-Trigger-After-Swap"] = extracted.Value.Shell;
            await original.WriteAsync(bytes, context.RequestAborted);
        }
    }
}
