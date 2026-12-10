using System.Text;
using System.Text.Encodings.Web;
using SharpPress.Localization;

namespace SharpPress.Services.Themes
{
    public static class AdminBar
    {
        public static string Html(ThemeView view, ITranslator t)
        {
            if (!view.User.IsAdmin || view.IsPreview)
                return string.Empty;

            var encoder = HtmlEncoder.Default;
            var root = encoder.Encode(view.PathBase ?? string.Empty);
            string Text(string key, object? args = null) => encoder.Encode(t.Get(key, args));
            string Link(string href, string text) => $"<a href=\"{root}{encoder.Encode(href)}\" hx-boost=\"false\">{text}</a>";

            var builder = new StringBuilder();
            builder.Append("<nav id=\"sp-admin-bar\" class=\"sp-admin-bar\" aria-label=\"").Append(Text("core.adminBar.label")).Append("\">");
            builder.Append("<ul class=\"sp-admin-bar-items\">");
            builder.Append("<li>").Append(Link("/admin", encoder.Encode(view.Site.Name))).Append("</li>");
            builder.Append("<li><details class=\"sp-admin-bar-menu\"><summary>").Append(Text("core.adminBar.new")).Append("</summary><ul>");
            builder.Append("<li>").Append(Link("/admin/posts/0/edit", Text("core.adminBar.post"))).Append("</li>");
            builder.Append("<li>").Append(Link("/admin/posts/0/edit?type=page", Text("core.adminBar.page"))).Append("</li>");
            builder.Append("</ul></details></li>");
            if (view.Post != null)
            {
                var isPage = string.Equals(view.Post.Type, "Page", StringComparison.OrdinalIgnoreCase);
                builder.Append("<li>").Append(Link($"/admin/posts/{view.Post.Id}/edit", Text(isPage ? "core.adminBar.editPage" : "core.adminBar.editPost"))).Append("</li>");
            }
            builder.Append("<li class=\"sp-admin-bar-customize\">").Append(Link("/admin/appearance/customize", Text("core.adminBar.customize"))).Append("</li>");
            builder.Append("</ul>");
            builder.Append("<details class=\"sp-admin-bar-menu sp-admin-bar-account\"><summary>").Append(Text("core.adminBar.hello", new { name = view.User.Name })).Append("</summary><ul>");
            builder.Append("<li>").Append(Link("/admin/users", Text("core.adminBar.users"))).Append("</li>");
            builder.Append("<li>").Append(Link("/logout", Text("core.adminBar.signOut"))).Append("</li>");
            builder.Append("</ul></details></nav>");
            return builder.ToString();
        }
    }
}
