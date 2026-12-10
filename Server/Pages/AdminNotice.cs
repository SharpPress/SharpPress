using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace SharpPress.Pages
{
    public enum NoticeType
    {
        Success,
        Error,
        Warning,
        Info
    }

    public sealed record NoticeAction(string Text, string Url, bool Post = false);

    public sealed record AdminNotice(NoticeType Type, string Message, bool Dismissible = true, bool Inline = false, IReadOnlyList<NoticeAction>? Actions = null)
    {
        public const string Key = "SharpPress.Notices";
        public const int Limit = 5;

        public static AdminNotice Success(string message) => new(NoticeType.Success, message);
        public static AdminNotice Error(string message) => new(NoticeType.Error, message);
        public static AdminNotice Warning(string message) => new(NoticeType.Warning, message);
        public static AdminNotice Info(string message) => new(NoticeType.Info, message);

        public AdminNotice With(NoticeAction action) => this with { Actions = (Actions ?? Array.Empty<NoticeAction>()).Append(action).ToList() };
        public AdminNotice Fixed() => this with { Dismissible = false };
        public AdminNotice InPlace() => this with { Inline = true };

        public string Html(string? token = null)
        {
            var type = Type.ToString().ToLowerInvariant();
            var html = new StringBuilder();
            html.Append("<div class=\"sp-notice sp-notice-").Append(type);
            if (Dismissible)
                html.Append(" is-dismissible");
            if (Inline)
                html.Append(" inline");
            html.Append("\" role=\"").Append(Type == NoticeType.Error ? "alert" : "status").Append("\" dir=\"auto\"><p>");
            html.Append(WebUtility.HtmlEncode(Message));
            foreach (var action in Actions ?? Array.Empty<NoticeAction>())
            {
                html.Append(' ');
                var url = WebUtility.HtmlEncode(action.Url);
                var text = WebUtility.HtmlEncode(action.Text);
                if (action.Post)
                {
                    html.Append("<form method=\"post\" action=\"").Append(url).Append("\" class=\"sp-notice-action\">");
                    if (token != null)
                        html.Append("<input type=\"hidden\" name=\"__RequestVerificationToken\" value=\"").Append(WebUtility.HtmlEncode(token)).Append("\">");
                    html.Append("<button type=\"submit\" class=\"link-button\">").Append(text).Append("</button></form>");
                }
                else
                {
                    html.Append("<a href=\"").Append(url).Append("\">").Append(text).Append("</a>");
                }
            }
            html.Append("</p></div>");
            return html.ToString();
        }

        public static string Html(IEnumerable<AdminNotice> notices, string? token = null)
            => string.Concat(notices.Select(notice => notice.Html(token)));

        public static string OutOfBand(IEnumerable<AdminNotice> notices, string? token = null)
            => $"<div hx-swap-oob=\"afterbegin:#admin-notices\">{Html(notices, token)}</div>";

        public static string? TokenFor(HttpContext context)
            => context.RequestServices.GetService<IAntiforgery>()?.GetAndStoreTokens(context).RequestToken;

        public static IReadOnlyList<AdminNotice> Merge(IEnumerable<AdminNotice> existing, AdminNotice added)
        {
            var list = existing.Where(notice => notice.Message != added.Message).ToList();
            list.Add(added);
            return list.Skip(Math.Max(0, list.Count - Limit)).ToList();
        }
    }

    public static class AdminNotices
    {
        private static readonly JsonSerializerOptions Json = new();

        public static void Notify(this ITempDataDictionary tempData, AdminNotice notice)
            => tempData[AdminNotice.Key] = JsonSerializer.Serialize(AdminNotice.Merge(Peek(tempData), notice), Json);

        private static List<AdminNotice> Peek(ITempDataDictionary tempData)
            => tempData.Peek(AdminNotice.Key) is string json ? JsonSerializer.Deserialize<List<AdminNotice>>(json, Json) ?? new() : new();

        public static bool IsHtmx(this Microsoft.AspNetCore.Mvc.RazorPages.PageModel page)
            => page.Request.Headers["HX-Request"] == "true";

        public static void SendNotice(this Microsoft.AspNetCore.Mvc.RazorPages.PageModel page, AdminNotice notice)
            => page.Response.Headers["HX-Notice"] = Uri.EscapeDataString(notice.Html());

        public static Microsoft.AspNetCore.Mvc.IActionResult NoticeResult(this Microsoft.AspNetCore.Mvc.RazorPages.PageModel page, AdminNotice notice, bool swap = true)
        {
            if (!swap)
                page.Response.Headers["HX-Reswap"] = "none";
            return page.Content(AdminNotice.OutOfBand(new[] { notice }, AdminNotice.TokenFor(page.HttpContext)), "text/html; charset=utf-8");
        }

        public static IReadOnlyList<AdminNotice> Take(this ITempDataDictionary tempData)
        {
            IReadOnlyList<AdminNotice> notices = tempData[AdminNotice.Key] is string json ? JsonSerializer.Deserialize<List<AdminNotice>>(json, Json) ?? new() : new List<AdminNotice>();
            if (tempData["Flash"] is string flash)
                notices = AdminNotice.Merge(notices, AdminNotice.Success(flash));
            if (tempData["FlashError"] is string error)
                notices = AdminNotice.Merge(notices, AdminNotice.Error(error));
            return notices;
        }
    }
}
