using System.Net;
using SharpPress.Localization;

namespace SharpPress.Helpers
{
    public static class StatusPages
    {
        public static string Banned(ITranslator t, string supportEmail)
            => Render(t, t["core.status.banned.title"], t["core.status.banned.text"], Contact(t, supportEmail));

        public static string Maintenance(ITranslator t, string supportEmail)
            => Render(t, t["core.status.maintenance.title"], t["core.status.maintenance.text"], Contact(t, supportEmail));

        public static string NotFound(ITranslator t)
            => Render(t, t["core.status.notFound.title"], t["core.status.notFound.text"], $"<a href=\"/\">{WebUtility.HtmlEncode(t["core.status.notFound.home"])}</a>");

        public static string TooLarge(ITranslator t) => Error(t, "tooLarge");

        public static string Timeout(ITranslator t) => Error(t, "timeout");

        public static string ServerError(ITranslator t) => Error(t, "serverError");

        public static string WebSocketOnly(ITranslator t)
            => Render(t, t["core.status.webSocketOnly.title"], t["core.status.webSocketOnly.text"], $"<a href=\"/\">{WebUtility.HtmlEncode(t["core.status.notFound.home"])}</a>");

        private static string Error(ITranslator t, string kind)
            => Render(t, t[$"core.status.{kind}.title"], t[$"core.status.{kind}.text"], $"<a href=\"/\">{WebUtility.HtmlEncode(t["core.status.notFound.home"])}</a>");

        private static string Contact(ITranslator t, string supportEmail)
            => $"<a href=\"mailto:{WebUtility.HtmlEncode(supportEmail)}\">{WebUtility.HtmlEncode(t["core.status.contact"])}</a>";

        private static string Render(ITranslator t, string title, string message, string link)
        {
            var lang = string.IsNullOrEmpty(t.Culture.Name) ? "en" : t.Culture.Name;
            var dir = t.IsRightToLeft ? "rtl" : "ltr";
            var safeTitle = WebUtility.HtmlEncode(title);
            return $"""
                <!DOCTYPE html>
                <html lang="{lang}" dir="{dir}">
                <head>
                    <meta charset="utf-8">
                    <meta name="viewport" content="width=device-width, initial-scale=1.0">
                    <title>{safeTitle}</title>
                    <link rel="stylesheet" href="/assets/app.css">
                </head>
                <body>
                    <main class="status-page">
                        <h1>{safeTitle}</h1>
                        <p>{WebUtility.HtmlEncode(message)}</p>
                        <p>{link}</p>
                    </main>
                </body>
                </html>
                """;
        }
    }
}
