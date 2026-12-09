using System.Text;
using Microsoft.AspNetCore.Http;
using SharpPress.Middlewares;
using Xunit;

namespace SharpPress.Tests
{
    public class BoostTests
    {
        private const string Page = """
            <!DOCTYPE html>
            <html lang="fa" dir="rtl">
            <head>
                <title>Shop - Site</title>
                <link rel="stylesheet" href="/theme.css" />
                <link rel="icon" href="/logo.svg" />
                <script src="/shop.js" defer></script>
                <script>inline()</script>
            </head>
            <body hx-boost="true" class="theme-default page-shop">
                <main id="content">Hello</main>
            </body>
            </html>
            """;

        private static DefaultHttpContext Request(bool boosted, string? shell = null)
        {
            var context = new DefaultHttpContext();
            context.Request.Path = "/shop";
            context.Request.QueryString = new QueryString("?page=2");
            if (boosted)
            {
                context.Request.Headers["HX-Request"] = "true";
                context.Request.Headers["HX-Boosted"] = "true";
            }
            if (shell != null)
                context.Request.Headers["X-Shell"] = shell;
            context.Response.Body = new MemoryStream();
            return context;
        }

        private static string Body(HttpContext context)
        {
            context.Response.Body.Position = 0;
            return new StreamReader(context.Response.Body).ReadToEnd();
        }

        private static RequestDelegate Respond(string html, string type = "text/html; charset=utf-8", int status = 200, Action<HttpContext>? before = null)
            => async context =>
            {
                before?.Invoke(context);
                context.Response.StatusCode = status;
                context.Response.ContentType = type;
                await context.Response.WriteAsync(html);
            };

        [Fact]
        public void OnlyBoostedRequestsThatAreNotHistoryRestoresCount()
        {
            Assert.True(Boost.IsBoosted(Request(true).Request));
            Assert.False(Boost.IsBoosted(Request(false).Request));

            var restore = Request(true);
            restore.Request.Headers["HX-History-Restore-Request"] = "true";
            Assert.False(Boost.IsBoosted(restore.Request));

            Assert.Equal("site", Boost.RequestedShell(Request(true).Request));
            Assert.Equal("admin", Boost.RequestedShell(Request(true, "admin").Request));
            Assert.True(Boost.WantsFragment(Request(true, "admin"), "admin"));
            Assert.False(Boost.WantsFragment(Request(false, "admin"), "admin"));
        }

        [Fact]
        public void PagesBecomeTheirBodyWithTitleAssetsAndShell()
        {
            var (html, shell) = Boost.Extract(Page)!.Value;

            Assert.StartsWith("<title>Shop - Site</title><div data-boost-head hidden>", html);
            Assert.Contains("<link rel=\"stylesheet\" href=\"/theme.css\" />", html);
            Assert.Contains("<script src=\"/shop.js\" defer></script>", html);
            Assert.DoesNotContain("logo.svg", html);
            Assert.DoesNotContain("inline()", html);
            Assert.Contains("<main id=\"content\">Hello</main>", html);
            Assert.DoesNotContain("<body", html);
            Assert.Contains("\"lang\":\"fa\"", shell);
            Assert.Contains("\"dir\":\"rtl\"", shell);
            Assert.Contains("\"bodyClass\":\"theme-default page-shop\"", shell);
            Assert.Null(Boost.Extract("<p>no body</p>"));
        }

        [Theory]
        [InlineData("class=\"a b\"", "a b")]
        [InlineData("class='a'", "a")]
        [InlineData("class=a", "a")]
        [InlineData("id=\"x\"", "")]
        [InlineData("class=\"&quot;q&quot;\"", "\"q\"")]
        public void AttributesAreReadInAnyQuoteStyle(string attributes, string expected)
            => Assert.Equal(expected, Boost.Attribute(attributes, "class"));

        [Fact]
        public async Task NormalRequestsPassThroughUntouched()
        {
            var context = Request(false);
            await new BoostMiddleware(Respond(Page)).InvokeAsync(context);
            Assert.Equal(Page, Body(context));
            Assert.False(context.Response.Headers.ContainsKey("HX-Trigger-After-Swap"));
        }

        [Fact]
        public async Task BoostedSitePagesAreSentAsTheirBody()
        {
            var context = Request(true);
            await new BoostMiddleware(Respond(Page, status: 422)).InvokeAsync(context);

            var body = Body(context);
            Assert.Equal(422, context.Response.StatusCode);
            Assert.StartsWith("<title>", body);
            Assert.Equal(Encoding.UTF8.GetByteCount(body), context.Response.ContentLength);
            Assert.Contains("rtl", context.Response.Headers["HX-Trigger-After-Swap"].ToString());
            Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
            Assert.Contains("HX-Request", context.Response.Headers.Vary.ToString());
        }

        [Fact]
        public async Task FragmentsAndRedirectsAreLeftAlone()
        {
            var fragment = Request(true, "admin");
            await new BoostMiddleware(Respond("<title>x</title><p>part</p>", before: c => Boost.Use(c, "admin", true))).InvokeAsync(fragment);
            Assert.Equal("<title>x</title><p>part</p>", Body(fragment));

            var moved = Request(true);
            await new BoostMiddleware(Respond(string.Empty, status: 302, before: c => c.Response.Headers.Location = "/shop/cart")).InvokeAsync(moved);
            Assert.Equal(302, moved.Response.StatusCode);
            Assert.Equal("/shop/cart", moved.Response.Headers.Location.ToString());
        }

        [Fact]
        public async Task OtherShellsAndFilesLoadAsAWholePage()
        {
            var adminToSite = Request(true, "admin");
            await new BoostMiddleware(Respond(Page)).InvokeAsync(adminToSite);
            Assert.Equal("/shop?page=2", adminToSite.Response.Headers["HX-Redirect"].ToString());
            Assert.Equal(string.Empty, Body(adminToSite));

            var siteToPlain = Request(true);
            await new BoostMiddleware(Respond(Page, before: c => Boost.Use(c, "plain"))).InvokeAsync(siteToPlain);
            Assert.Equal("/shop?page=2", siteToPlain.Response.Headers["HX-Redirect"].ToString());

            var file = Request(true);
            await new BoostMiddleware(Respond("%PDF", "application/pdf")).InvokeAsync(file);
            Assert.Equal("/shop?page=2", file.Response.Headers["HX-Redirect"].ToString());
            Assert.Equal(200, file.Response.StatusCode);

            var broken = Request(true);
            await new BoostMiddleware(Respond("<p>no body</p>")).InvokeAsync(broken);
            Assert.Equal("/shop?page=2", broken.Response.Headers["HX-Redirect"].ToString());
        }
    }
}
