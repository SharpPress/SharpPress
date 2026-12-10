using Microsoft.Extensions.DependencyInjection;
using SharpPress.Localization;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class AdminBarTests
    {
        private static ITranslator Translator() => PageHarness.Services().GetRequiredService<ITranslator>();

        private static ThemeView View(bool admin, bool preview = false, string pathBase = "", ThemePost? post = null)
            => new()
            {
                User = new ThemeUser { IsAdmin = admin, IsSignedIn = admin, Name = "ana" },
                IsPreview = preview,
                PathBase = pathBase,
                Site = new ThemeSite { Name = "Site <script>x</script>" },
                Post = post
            };

        [Fact]
        public void AdminBarIsEmptyForVisitorsAndPreviews()
        {
            Assert.Equal(string.Empty, AdminBar.Html(View(admin: false), Translator()));
            Assert.Equal(string.Empty, AdminBar.Html(View(admin: true, preview: true), Translator()));
            Assert.Contains("id=\"sp-admin-bar\"", AdminBar.Html(View(admin: true), Translator()));
        }

        [Fact]
        public void AdminBarLinksUsePathBaseAndEditLink()
        {
            var page = AdminBar.Html(View(true, pathBase: "/fa", post: new ThemePost { Id = 7, Type = "Page" }), Translator());
            Assert.Contains("href=\"/fa/admin/posts/7/edit\"", page);
            Assert.Contains("Edit page", page);
            Assert.Contains("href=\"/fa/admin/posts/0/edit?type=page\"", page);
            Assert.Contains("href=\"/fa/logout\"", page);
            Assert.Contains("href=\"/fa/admin/users\"", page);
            Assert.Contains("hx-boost=\"false\"", page);
            Assert.Contains("Hi, ana", page);
            Assert.Contains("Site &lt;script&gt;x&lt;/script&gt;", page);
            Assert.DoesNotContain("<script>x", page);

            var post = AdminBar.Html(View(true, post: new ThemePost { Id = 8, Type = "BlogPost" }), Translator());
            Assert.Contains("href=\"/admin/posts/8/edit\"", post);
            Assert.Contains("Edit post", post);
            Assert.DoesNotContain("Edit page", post);
            Assert.Contains("sp-admin-bar-customize", post);
        }
    }
}
