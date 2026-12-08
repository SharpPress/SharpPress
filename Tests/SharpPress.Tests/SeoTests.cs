using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Localization;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class SeoTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private static ThemeView View(string path = "/", string title = "") => new()
        {
            Site = new ThemeSite { Name = "Site", Description = "About the site", Url = "https://site.test" },
            Path = path,
            Title = title,
            Lang = "en"
        };

        private static ThemePages Pages(ServerConfig config, FilterPipeline? filters = null)
        {
            var themes = new ThemeManager();
            return new ThemePages(themes, new ThemeSettingsStore(themes), new ThemeRenderer(themes, Log), filters ?? new FilterPipeline(Log), config,
                new ThemePreviewStore(), new MenuStore(themes), new WidgetStore(themes, new WidgetRegistry()), Log,
                new TranslationRegistry(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "lang")));
        }

        private static ServerConfig Config(string domain, params string[] languages) => new()
        {
            SetupStep = 4,
            PanelDomain = domain,
            SiteSettings = new SiteSettings { General = new GeneralSettings { SiteName = "Test site", DefaultLanguage = "en", EnabledLanguages = languages.ToList() } }
        };

        private static int Count(string html, string needle) => Regex.Matches(html, Regex.Escape(needle)).Count;

        private static JsonElement Graph(string html)
        {
            var json = Regex.Match(html, "<script type=\"application/ld\\+json\">(.*?)</script>", RegexOptions.Singleline).Groups[1].Value;
            return JsonDocument.Parse(json).RootElement.GetProperty("@graph");
        }

        [Theory]
        [InlineData("/", "", 1, "https://site.test/")]
        [InlineData("/", "", 2, "https://site.test/?page=2")]
        [InlineData("/blog/a", "", 1, "https://site.test/blog/a")]
        [InlineData("/blog/a", "/fa", 1, "https://site.test/fa/blog/a")]
        [InlineData("/category/news", "", 3, "https://site.test/category/news?page=3")]
        public void CanonicalUrlIncludesLanguageAndPage(string path, string pathBase, int page, string expected)
        {
            var view = View(path);
            view.PathBase = pathBase;
            if (page > 1)
                view.Pager = new ThemePager(page, 10, 100, path);

            Assert.Equal(expected, view.CanonicalUrl);
        }

        [Fact]
        public void RobotsFollowPreviewAndErrors()
        {
            var view = View();
            Assert.Equal("index,follow", view.Robots);
            view.StatusCode = 404;
            Assert.Equal("noindex,follow", view.Robots);
            view.IsPreview = true;
            Assert.Equal("noindex,nofollow", view.Robots);
            view.Robots = "none";
            Assert.Equal("none", view.Robots);
        }

        [Fact]
        public void AbsoluteUrlsAndImages()
        {
            var view = View();
            Assert.Equal(string.Empty, view.Absolute(""));
            Assert.Equal("https://cdn.test/a.png", view.Absolute("https://cdn.test/a.png"));
            Assert.Equal("https://cdn.test/a.png", view.Absolute("//cdn.test/a.png"));
            Assert.Equal("https://site.test/media/a.png", view.Absolute("media/a.png"));
            Assert.Equal(string.Empty, view.Image);

            view.Site = new ThemeSite { Name = "Site", Url = "https://site.test", Logo = "/logo.png" };
            Assert.Equal("https://site.test/logo.png", view.Image);
            view.Post = new ThemePost { Image = "/media/p.jpg" };
            Assert.Equal("https://site.test/media/p.jpg", view.Image);
            view.Image = "https://x.test/i.png";
            Assert.Equal("https://x.test/i.png", view.Image);
            view.CanonicalUrl = "https://x.test/c";
            Assert.Equal("https://x.test/c", view.CanonicalUrl);
        }

        [Fact]
        public void ReadingTimeAndUpdates()
        {
            Assert.Equal(1, ThemePost.MinutesToRead(null));
            Assert.Equal(1, ThemePost.MinutesToRead("<p>few words</p>"));
            Assert.Equal(3, ThemePost.MinutesToRead("<p>" + string.Join(" ", Enumerable.Repeat("word", 401)) + "</p>"));

            var post = new ThemePost { PublishedAt = new DateTime(2026, 1, 1), UpdatedAt = new DateTime(2026, 2, 3) };
            Assert.True(post.WasUpdated);
            Assert.Equal("2026-02-03", post.UpdatedIso);
            Assert.NotEmpty(post.UpdatedText);
            Assert.False(new ThemePost { PublishedAt = new DateTime(2026, 1, 1), UpdatedAt = new DateTime(2026, 1, 1, 9, 0, 0) }.WasUpdated);
            Assert.Equal(string.Empty, new ThemePost().UpdatedText);
        }

        [Fact]
        public void PagerBuildsLinksWithGaps()
        {
            var pager = new ThemePager(6, 10, 120, "/tag/x");
            Assert.Equal(12, pager.TotalPages);
            Assert.Equal(50, pager.Skip);
            Assert.Equal("/tag/x?page=5", pager.PrevUrl);
            Assert.Equal("/tag/x?page=7", pager.NextUrl);
            Assert.Equal("/tag/x", pager.UrlFor(1));
            var numbers = pager.Links.Select(link => link.IsGap ? "..." : link.Number.ToString(CultureInfo.InvariantCulture));
            Assert.Equal(new[] { "1", "...", "4", "5", "6", "7", "8", "...", "12" }, numbers);
            Assert.True(pager.Links.Single(link => link.Number == 6).IsCurrent);

            var single = new ThemePager(1, 10, 3, "/");
            Assert.False(single.HasPages);
            Assert.Null(single.PrevUrl);
            Assert.Null(single.NextUrl);
            Assert.Equal(new[] { 1 }, single.Links.Select(link => link.Number));

            var search = new ThemePager(2, 10, 30, "/search", "q=a%20b");
            Assert.Equal("/search?q=a%20b", search.PrevUrl);
            Assert.Equal("/search?q=a%20b&page=3", search.NextUrl);
            Assert.Equal(3, new ThemePager(9, 10, 30, "/").Page);
            Assert.Equal(1, new ThemePager(0, 0, 0, "").Page);
            Assert.Equal("/", new ThemePager(1, 1, 1, "").UrlFor(1));
        }

        [Theory]
        [InlineData("3", 3)]
        [InlineData("0", 1)]
        [InlineData("-2", 1)]
        [InlineData("x", 1)]
        [InlineData(null, 1)]
        public void PageNumbersParse(string? value, int expected) => Assert.Equal(expected, ThemePager.Parse(value));

        [Fact]
        public void OutOfRangePagesAreDetected()
        {
            Assert.False(ThemePager.IsOutOfRange(1, 10, 0));
            Assert.False(ThemePager.IsOutOfRange(2, 10, 11));
            Assert.True(ThemePager.IsOutOfRange(3, 10, 11));
        }

        [Fact]
        public void HeadHasEveryTagOnceForAPost()
        {
            var view = View("/blog/a", "Hello & <you>");
            view.OgType = "article";
            view.Post = new ThemePost
            {
                Title = "Hello & <you>",
                Url = "/blog/a",
                Excerpt = "An excerpt",
                Author = "ana",
                AuthorUrl = "/author/ana",
                Image = "/media/a.jpg",
                PublishedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                UpdatedAt = new DateTime(2026, 2, 2),
                Categories = new[] { new ThemeLink("News", "/category/news") },
                Tags = new[] { new ThemeLink("One", "/tag/one"), new ThemeLink("Two", "/tag/two") }
            };
            view.Breadcrumbs = ThemePages.PostBreadcrumbs("Site", view.Post);

            var html = view.SeoHead();

            foreach (var tag in new[] { "rel=\"canonical\"", "name=\"description\"", "name=\"robots\"", "og:title", "og:url", "og:image", "og:type", "twitter:card", "application/rss+xml", "application/ld+json", "article:published_time", "article:modified_time", "article:section" })
                Assert.Equal(1, Count(html, tag));
            Assert.Equal(2, Count(html, "article:tag"));
            Assert.Contains("content=\"Hello &amp; &lt;you&gt;\"", html);
            Assert.Contains("content=\"summary_large_image\"", html);
            Assert.Contains("content=\"2026-01-02T03:04:05Z\"", html);
            Assert.Contains("content=\"An excerpt\"", html);
            Assert.DoesNotContain("<you>", html);

            var graph = Graph(html);
            var types = graph.EnumerateArray().Select(item => item.GetProperty("@type").GetString()).ToList();
            Assert.Equal(new[] { "WebSite", "Organization", "BlogPosting", "BreadcrumbList" }, types);
            var article = graph[2];
            Assert.Equal("Hello & <you>", article.GetProperty("headline").GetString());
            Assert.Equal("https://site.test/author/ana", article.GetProperty("author").GetProperty("url").GetString());
            Assert.Equal("One, Two", article.GetProperty("keywords").GetString());
            Assert.False(graph[1].TryGetProperty("logo", out _));
            Assert.Equal(3, graph[3].GetProperty("itemListElement").GetArrayLength());
        }

        [Fact]
        public void ScriptCannotBreakOutOfStructuredData()
        {
            var view = View("/page/a", "</script><script>alert(1)</script>");
            view.Post = new ThemePost { Title = "</script><script>alert(1)</script>", Url = "/page/a" };

            var html = view.SeoHead();

            Assert.Equal(1, Count(html, "</script>"));
            var page = Graph(html)[2];
            Assert.Equal("WebPage", page.GetProperty("@type").GetString());
            Assert.Equal("</script><script>alert(1)</script>", page.GetProperty("name").GetString());
        }

        [Fact]
        public void PagedArchivesLinkPrevAndNextAndAlternates()
        {
            var view = View("/tag/x", "Tag");
            view.PathBase = "/fa";
            view.Archive = new ThemeArchive { Kind = "tag", Name = "x" };
            view.Pager = new ThemePager(2, 10, 30, "/tag/x");
            view.Alternates = new[] { new ThemeAlternate("en", "https://site.test/tag/x"), new ThemeAlternate("fa", "https://site.test/fa/tag/x") };
            view.Description = "<b>Tagged</b>   posts " + new string('a', 200);

            var html = view.SeoHead();

            Assert.Contains("<link rel=\"prev\" href=\"https://site.test/fa/tag/x\" />", html);
            Assert.Contains("<link rel=\"next\" href=\"https://site.test/fa/tag/x?page=3\" />", html);
            Assert.Contains("hreflang=\"fa\" href=\"https://site.test/fa/tag/x\"", html);
            Assert.Contains("content=\"summary\"", html);
            Assert.Equal(160, SeoBuilder.Description(view).Length);
            Assert.StartsWith("Tagged posts", SeoBuilder.Description(view));
            Assert.Equal("CollectionPage", Graph(html)[2].GetProperty("@type").GetString());

            view.Archive = new ThemeArchive { Kind = "search" };
            Assert.Equal("SearchResultsPage", Graph(view.SeoHead())[2].GetProperty("@type").GetString());
        }

        [Fact]
        public void ErrorPagesSkipCanonicalAndStructuredData()
        {
            var view = View("/missing");
            view.StatusCode = 404;

            var html = view.SeoHead();

            Assert.DoesNotContain("rel=\"canonical\"", html);
            Assert.DoesNotContain("ld+json", html);
            Assert.Contains("noindex,follow", html);
            Assert.Contains("content=\"About the site\"", html);
        }

        [Fact]
        public void PluginsAddStructuredData()
        {
            var view = View("/shop/p", "Product");
            view.StructuredData.Add(new Dictionary<string, object?> { ["@type"] = "Thing", ["name"] = "a", ["empty"] = null });
            view.Data = new Dictionary<string, object?>
            {
                [SeoBuilder.StructuredDataKey] = new object[] { new Dictionary<string, string> { ["@type"] = "Product" }, "raw text", new { type = "Offer" } }
            };
            view.StructuredDataFilter = items => { items.Add(new Dictionary<string, object> { ["@type"] = "Filtered" }); return items; };

            var graph = Graph(view.SeoHead());
            var types = graph.EnumerateArray().Select(item => item.TryGetProperty("@type", out var type) ? type.GetString() : item.GetProperty("type").GetString()).ToList();

            Assert.Equal(new[] { "WebSite", "Organization", "Thing", "Product", "Offer", "Filtered" }, types);
            Assert.False(graph[2].TryGetProperty("empty", out _));

            view.Data = new Dictionary<string, object?> { [SeoBuilder.StructuredDataKey] = new Dictionary<string, object?> { ["@type"] = "Single" } };
            view.StructuredDataFilter = items => items;
            Assert.Equal("Single", Graph(view.SeoHead())[3].GetProperty("@type").GetString());
        }

        [Theory]
        [InlineData("en", "en_US")]
        [InlineData("fa", "fa_IR")]
        [InlineData("de-AT", "de_AT")]
        [InlineData("zz-invalid-culture", "en_US")]
        public void OpenGraphLocales(string lang, string expected) => Assert.Equal(expected, SeoBuilder.OgLocale(lang));

        [Fact]
        public void SiteUrlComesFromConfigOrRequest()
        {
            var request = new DefaultHttpContext().Request;
            request.Scheme = "http";
            request.Host = new HostString("localhost", 12001);

            Assert.Equal("https://mysite.com", ThemePages.SiteUrl("mysite.com/", request));
            Assert.Equal("http://localhost:12001", ThemePages.SiteUrl("example.com", request));
            Assert.Equal("http://localhost:12001", ThemePages.SiteUrl("", request));
            Assert.Equal("https://example.com", ThemePages.SiteUrl("", new DefaultHttpContext().Request));
        }

        [Fact]
        public void CreateFillsSeoData()
        {
            var filters = new FilterPipeline(Log);
            filters.AddFilter<IList<object>>(FilterKeys.StructuredData, items => { items.Add(new Dictionary<string, object> { ["@type"] = "Extra" }); return items; });
            var pages = Pages(Config("mysite.com", "en", "fa"), filters);
            var context = new DefaultHttpContext();
            context.Request.PathBase = "/fa";
            context.Request.Path = "/blog/x";
            context.Items[SharpPress.Middlewares.SlugRoutingMiddleware.OriginalPathKey] = "/blog/x";

            var view = pages.Create(context, "X");

            Assert.Equal("https://mysite.com", view.Site.Url);
            Assert.Equal("https://mysite.com/fa/blog/x", view.CanonicalUrl);
            Assert.False(view.IsPreview);
            Assert.Equal(new[] { "en", "fa", "x-default" }, view.Alternates.Select(alternate => alternate.Code));
            Assert.Equal("https://mysite.com/blog/x", view.Alternates[0].Url);
            Assert.Equal("https://mysite.com/fa/blog/x", view.Alternates[1].Url);
            Assert.Equal("https://mysite.com/blog/x", view.Alternates[2].Url);
            Assert.Contains("\"Extra\"", view.SeoHead());
            Assert.Equal("https://mysite.com/fa/", pages.Alternates("https://mysite.com", "/")[1].Url);
            Assert.Empty(Pages(Config("mysite.com", "en")).Alternates("https://mysite.com", "/"));
        }

        [Fact]
        public void PostsCarryTaxonomyAndBreadcrumbs()
        {
            var pages = Pages(Config("mysite.com"));
            var post = pages.ToThemePost(
                new Post { Id = 7, Title = "T", Slug = "t", AuthorUsername = "a b", Content = "<p>x</p>", UpdatedAt = new DateTime(2026, 3, 1) },
                false,
                new[] { new Category { Name = "News", Slug = "news" } },
                new[] { new Tag { Name = "Hot", Slug = "hot" } });

            Assert.Equal(7, post.Id);
            Assert.Equal("/author/a%20b", post.AuthorUrl);
            Assert.Equal("/category/news", post.Categories[0].Url);
            Assert.Equal("/tag/hot", post.Tags[0].Url);
            Assert.Equal(new DateTime(2026, 3, 1), post.UpdatedAt);
            Assert.Equal(string.Empty, ThemePages.AuthorLink(null));
            Assert.Equal(new[] { "Site", "News", "T" }, ThemePages.PostBreadcrumbs("Site", post).Select(crumb => crumb.Label));
            Assert.Equal(2, ThemePages.PostBreadcrumbs("Site", new ThemePost { Title = "P" }).Count);
        }
    }
}
