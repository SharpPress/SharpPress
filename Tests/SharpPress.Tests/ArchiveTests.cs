using System.Xml.Linq;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Helpers;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Pages;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Localization;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class ArchiveTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private static Post Post(int id, string title, PostType type = PostType.BlogPost, string author = "ana", int day = 1, PostStatus status = PostStatus.Published, string content = "")
            => new() { Id = id, Title = title, Slug = "p" + id, Type = type, AuthorUsername = author, Status = status, Content = content, PublishedAt = new DateTime(2026, 1, day), UpdatedAt = new DateTime(2026, 2, day) };

        private static PostIndex Index()
        {
            var posts = new[]
            {
                Post(1, "Alpha news", day: 1, content: "<p>garden tools</p>"),
                Post(2, "Beta", day: 2, author: "bob", content: "<p>alpha mention</p>"),
                Post(3, "Gamma", day: 3),
                Post(4, "About", PostType.Page, day: 4),
                Post(5, "Draft", status: PostStatus.Draft, day: 5),
                Post(6, "Article", PostType.Article, day: 6)
            };
            var categories = new[] { new Category { Id = 10, Name = "News", Slug = "news", Description = "Latest" }, new Category { Id = 11, Name = "Empty", Slug = "empty" } };
            var tags = new[] { new Tag { Id = 20, Name = "Hot", Slug = "hot" }, new Tag { Id = 21, Name = "Cold", Slug = "cold" } };
            var postCategories = new[]
            {
                new PostCategory { PostId = 1, CategoryId = 10 }, new PostCategory { PostId = 2, CategoryId = 10 },
                new PostCategory { PostId = 5, CategoryId = 10 }, new PostCategory { PostId = 3, CategoryId = 99 }
            };
            var postTags = new[] { new PostTag { PostId = 1, TagId = 20 }, new PostTag { PostId = 3, TagId = 20 }, new PostTag { PostId = 4, TagId = 21 } };
            return new PostIndex(posts, categories, tags, postCategories, postTags);
        }

        private static ThemePages Pages(bool discourage = false)
        {
            var themes = new ThemeManager();
            return new ThemePages(themes, new ThemeSettingsStore(themes), new ThemeRenderer(themes, Log), new FilterPipeline(Log),
                new ServerConfig { SetupStep = 4, PanelDomain = "site.test", SiteSettings = new SiteSettings { General = new GeneralSettings { SiteName = "Site", DefaultLanguage = "en", EnabledLanguages = new List<string> { "en" }, DiscourageSearchEngines = discourage } } },
                new ThemePreviewStore(), new MenuStore(themes), new WidgetStore(themes, new WidgetRegistry()), Log,
                new TranslationRegistry(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "lang")));
        }

        private static T Prepare<T>(T page, PostQueries queries, string? query, string kind = "", string slug = "") where T : Microsoft.AspNetCore.Mvc.RazorPages.PageModel
        {
            var prepared = PageHarness.Prepare(page, PageHarness.Services(services => services.AddSingleton(queries)), query: query);
            prepared.HttpContext.Request.Path = "/";
            prepared.HttpContext.Items[SlugRoutingMiddleware.ArchiveKindKey] = kind;
            prepared.HttpContext.Items[SlugRoutingMiddleware.ArchiveSlugKey] = slug;
            return prepared;
        }

        private static PostQueries Queries(PostIndex? index = null) => new(() => Task.FromResult(index ?? Index()), () => DateTime.UtcNow);

        [Fact]
        public void IndexListsPublishedPostsNewestFirst()
        {
            var index = Index();

            Assert.Equal(new[] { 6, 4, 3, 2, 1 }, index.Published.Select(post => post.Id));
            Assert.Equal(new[] { 6, 3, 2, 1 }, index.Listed.Select(post => post.Id));
            Assert.Equal(new[] { 2, 1 }, index.InCategory(10).Select(post => post.Id));
            Assert.Empty(index.InCategory(11));
            Assert.Equal(new[] { 3, 1 }, index.WithTag(20).Select(post => post.Id));
            Assert.Empty(index.WithTag(21));
            Assert.Equal("News", index.Category("NEWS")!.Name);
            Assert.Null(index.Category("none"));
            Assert.Equal("hot", index.Tag("hot")!.Slug);
            Assert.Null(index.Tag("none"));
            Assert.Equal("bob", index.Author("BOB"));
            Assert.Null(index.Author("zed"));
            Assert.Equal(new[] { 2 }, index.ByAuthor("bob").Select(post => post.Id));
            Assert.Equal("News", index.CategoriesOf(1).Single().Name);
            Assert.Empty(index.CategoriesOf(3));
            Assert.Equal("Cold", index.TagsOf(4).Single().Name);
            Assert.Empty(index.TagsOf(2));
        }

        [Fact]
        public void SearchRanksTitleAboveContent()
        {
            var index = Index();

            Assert.Equal(new[] { 1, 2 }, index.Search("alpha").Select(post => post.Id));
            Assert.Equal(new[] { 1 }, index.Search("alpha garden").Select(post => post.Id));
            Assert.Empty(index.Search("  "));
            Assert.Empty(index.Search(null));
            Assert.Equal(new[] { 4 }, index.Search("about").Select(post => post.Id));
        }

        [Fact]
        public void RelatedAndAdjacentPosts()
        {
            var index = Index();
            var first = index.Listed.Single(post => post.Id == 1);

            Assert.Equal(new[] { 3, 2 }, index.Related(first, 5).Select(post => post.Id));
            Assert.Single(index.Related(first, 1));
            Assert.Empty(index.Related(index.Published.Single(post => post.Id == 4), 3));

            var (previous, next) = index.Adjacent(index.Listed.Single(post => post.Id == 3));
            Assert.Equal(2, previous!.Id);
            Assert.Equal(6, next!.Id);
            Assert.Equal((null, null), index.Adjacent(Post(99, "x")));
            Assert.Null(index.Adjacent(first).Previous);
        }

        [Fact]
        public void ArchiveListsForTheSitemap()
        {
            var index = Index();

            Assert.Equal("news", index.CategoriesWithPosts().Single().Category.Slug);
            Assert.Equal("hot", index.TagsWithPosts().Single().Tag.Slug);
            Assert.Equal(new[] { "ana", "bob" }, index.Authors().Select(item => item.Author).OrderBy(name => name));
        }

        [Fact]
        public async Task QueriesCacheUntilExpiredOrInvalidated()
        {
            var loads = 0;
            var now = new DateTime(2026, 1, 1);
            var bus = new InMemoryEventBus(Log);
            using var queries = new PostQueries(() => { loads++; return Task.FromResult(Index()); }, () => now, bus);

            var first = await queries.IndexAsync();
            Assert.Same(first, await queries.IndexAsync());
            Assert.Equal(1, loads);

            now = now.AddSeconds(61);
            Assert.NotSame(first, await queries.IndexAsync());
            Assert.Equal(2, loads);

            await bus.PublishAsync(new SharpPress.Events.PostUpdatedEvent(new Post()));
            await queries.IndexAsync();
            Assert.Equal(3, loads);
        }

        [Theory]
        [InlineData("category", "news", 2, "News")]
        [InlineData("tag", "hot", 2, "Hot")]
        [InlineData("author", "ana", 3, "ana")]
        public void ArchivesResolve(string kind, string slug, int count, string name)
        {
            var match = ArchiveModel.Find(Index(), kind, slug, null)!;

            Assert.Equal(count, match.Posts.Count);
            Assert.Equal(name, match.Archive.Name);
            Assert.Equal(kind, match.Archive.Kind);
            Assert.Equal($"/{kind}/{slug}", match.BasePath);
        }

        [Fact]
        public void UnknownArchivesAreMissingAndSearchIsTrimmed()
        {
            Assert.Null(ArchiveModel.Find(Index(), "category", "nope", null));
            Assert.Null(ArchiveModel.Find(Index(), "tag", "nope", null));
            Assert.Null(ArchiveModel.Find(Index(), "author", "nope", null));
            Assert.Null(ArchiveModel.Find(Index(), "other", "x", null));

            var search = ArchiveModel.Find(Index(), "search", "", "  alpha  ")!;
            Assert.Equal("alpha", search.Archive.Query);
            Assert.Equal("q=alpha", search.Query);
            Assert.Equal(2, search.Archive.Total);

            var empty = ArchiveModel.Find(Index(), "search", "", null)!;
            Assert.Empty(empty.Posts);
            Assert.Equal(string.Empty, empty.Query);
            Assert.Equal(ArchiveModel.MaxQueryLength, ArchiveModel.Find(Index(), "search", "", new string('a', 300))!.Archive.Query.Length);
        }

        [Fact]
        public async Task ArchivePageRendersAndPages()
        {
            var page = Prepare(new ArchiveModel(Queries(), Pages()), Queries(), "?page=1", "category", "news");

            await page.OnGetAsync();

            Assert.Equal(200, page.HttpContext.Response.StatusCode);
            Assert.Contains("Beta", page.Html);
            Assert.Contains("Alpha news", page.Html);
        }

        [Fact]
        public async Task ArchivePageMissesWithNotFound()
        {
            var unknown = Prepare(new ArchiveModel(Queries(), Pages()), Queries(), null, "tag", "missing");
            await unknown.OnGetAsync();
            Assert.Equal(404, unknown.HttpContext.Response.StatusCode);

            var beyond = Prepare(new ArchiveModel(Queries(), Pages()), Queries(), "?page=5", "tag", "hot");
            await beyond.OnGetAsync();
            Assert.Equal(404, beyond.HttpContext.Response.StatusCode);
        }

        [Fact]
        public async Task SearchPageIsNotIndexed()
        {
            var page = Prepare(new ArchiveModel(Queries(), Pages()), Queries(), "?q=gamma", "search");

            await page.OnGetAsync();

            Assert.Equal(200, page.HttpContext.Response.StatusCode);
            Assert.Contains("Gamma", page.Html);
        }

        [Fact]
        public async Task HomePagesThroughPosts()
        {
            var posts = Enumerable.Range(1, 23).Select(id => Post(id, "Post number " + id, day: 1 + id % 28)).ToList();
            var index = new PostIndex(posts, Array.Empty<Category>(), Array.Empty<Tag>(), Array.Empty<PostCategory>(), Array.Empty<PostTag>());

            var second = Prepare(new HomeModel(Queries(index), Pages()), Queries(index), "?page=3");
            await second.OnGetAsync();
            Assert.Equal(200, second.HttpContext.Response.StatusCode);
            Assert.Contains("Post number", second.Html);

            var beyond = Prepare(new HomeModel(Queries(index), Pages()), Queries(index), "?page=4");
            await beyond.OnGetAsync();
            Assert.Equal(404, beyond.HttpContext.Response.StatusCode);
        }

        [Fact]
        public void PerPageComesFromTheTheme()
        {
            Assert.Equal(HomeModel.DefaultPerPage, HomePerPage(null));
            Assert.Equal(4, HomePerPage("4"));
            Assert.Equal(50, HomePerPage("500"));
            Assert.Equal(HomeModel.DefaultPerPage, HomePerPage("x"));
        }

        private static int HomePerPage(string? value, int sitePerPage = 0)
            => HomeModel.PerPage(new ThemeView { Settings = value == null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["postsPerPage"] = value } }, sitePerPage);

        [Fact]
        public void PerPageUsesSiteSettingFirst()
        {
            Assert.Equal(7, HomePerPage("4", 7));
            Assert.Equal(50, HomePerPage("4", 80));
            Assert.Equal(4, HomePerPage("4", 0));
            Assert.Equal(HomeModel.DefaultPerPage, HomePerPage(null, 0));
        }

        [Fact]
        public void RobotsTextDisallowsWhenDiscouraged()
        {
            Assert.Equal("User-agent: *\nDisallow: /\n", SitemapBuilder.Robots("https://site.test/", true));
            Assert.Contains("Allow: /", SitemapBuilder.Robots("https://site.test/", false));
        }

        [Fact]
        public void ThemeViewIsNoindexWhenDiscouraged()
        {
            var context = new DefaultHttpContext();
            Assert.Equal("index,follow", Pages(false).Create(context, "Home").Robots);
            Assert.Equal("noindex,nofollow", Pages(true).Create(context, "Home").Robots);
        }

        [Fact]
        public async Task PostsPageRoutesToTheListing()
        {
            var about = new Post { Id = 7, Title = "About", Slug = "about", Type = PostType.Page, Status = PostStatus.Published };
            var news = new Post { Id = 8, Title = "News list", Slug = "news-list", Type = PostType.Page, Status = PostStatus.Published };
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetPostBySlugAsync"] = args => Task.FromResult(args[0] as string == "news-list" ? news : about)
            });
            var config = new ConfigManager(Path.Combine(Path.GetTempPath(), "sharppress-posts-page-" + Guid.NewGuid().ToString("N") + ".json"), Log, _ => null);
            config.Config.SiteSettings = new SiteSettings { General = new GeneralSettings { HomePage = "about", PostsPage = "news-list" } };
            var services = new ServiceCollection().AddLogging().AddSingleton(config).BuildServiceProvider();

            var listing = new DefaultHttpContext { RequestServices = services };
            listing.Request.Path = "/page/news-list";
            await new SlugRoutingMiddleware(_ => Task.CompletedTask).InvokeAsync(listing, posts, new PluginEndpointDataSource(new ServiceCollection().BuildServiceProvider(), Log));
            Assert.Equal(HomeRoute.PagePath, listing.Request.Path.Value);
            Assert.Equal("News list", listing.Items[SlugRoutingMiddleware.PostsPageTitleKey]);

            var single = new DefaultHttpContext { RequestServices = services };
            single.Request.Path = "/page/about";
            await new SlugRoutingMiddleware(_ => Task.CompletedTask).InvokeAsync(single, posts, new PluginEndpointDataSource(new ServiceCollection().BuildServiceProvider(), Log));
            Assert.Equal("/PostView", single.Request.Path.Value);
            Assert.False(single.Items.ContainsKey(SlugRoutingMiddleware.PostsPageTitleKey));
        }

        [Fact]
        public void SitemapUsesRealLinksAndArchives()
        {
            var xml = SitemapBuilder.Build("https://site.test/", Index(), new[] { "/", "/shop", "/login", "/shop" });
            var locations = xml.Descendants(SitemapBuilder.Namespace + "loc").Select(loc => loc.Value).ToList();

            Assert.Contains("https://site.test/", locations);
            Assert.Contains("https://site.test/shop", locations);
            Assert.Contains("https://site.test/page/p4", locations);
            Assert.Contains("https://site.test/article/p6", locations);
            Assert.Contains("https://site.test/blog/p1", locations);
            Assert.Contains("https://site.test/category/news", locations);
            Assert.Contains("https://site.test/tag/hot", locations);
            Assert.Contains("https://site.test/author/bob", locations);
            Assert.DoesNotContain("https://site.test/category/empty", locations);
            Assert.DoesNotContain("https://site.test/login", locations);
            Assert.DoesNotContain(locations, loc => loc.Contains("p5"));
            Assert.Single(locations, loc => loc == "https://site.test/shop");
            Assert.Contains("2026-02-01T00:00:00Z", xml.ToString());
        }

        [Fact]
        public void RobotsBlockPrivatePaths()
        {
            var robots = SitemapBuilder.Robots("https://site.test/");

            Assert.Contains("Disallow: /admin\n", robots);
            Assert.Contains("Disallow: /search\n", robots);
            Assert.EndsWith("Sitemap: https://site.test/sitemap.xml\n", robots);
            Assert.True(SitemapBuilder.IsDisallowed("/admin/posts"));
            Assert.False(SitemapBuilder.IsDisallowed("/administrator"));
        }

        [Fact]
        public async Task TheChosenHomePageShowsAtTheRoot()
        {
            var shop = await Route("/", homePage: "/shop");
            Assert.True(shop.Next);
            Assert.Equal("/shop", shop.Context.Request.Path.Value);

            var about = Post(4, "About", PostType.Page);
            var page = await Route("/", about, "about");
            Assert.Equal("/PostView", page.Context.Request.Path.Value);
            Assert.Same(about, page.Context.Items["ResolvedPost"]);

            var draft = Post(5, "Draft", PostType.Page);
            draft.Status = PostStatus.Draft;
            Assert.NotEqual("/PostView", (await Route("/", draft, "draft")).Context.Request.Path.Value);
            Assert.NotEqual("/PostView", (await Route("/", null, "gone")).Context.Request.Path.Value);
            Assert.NotEqual("/shop", (await Route("/", null, "//evil.test")).Context.Request.Path.Value);
            Assert.Equal("/category/news", (await Route("/category/news", homePage: "/shop")).Context.Items[SlugRoutingMiddleware.OriginalPathKey]);
        }

        private static async Task<(HttpContext Context, bool Next)> Route(string path, Post? post = null, string? homePage = null)
        {
            var (posts, _) = Fake<IPostService>.Create(new() { ["GetPostBySlugAsync"] = _ => Task.FromResult(post) });
            var services = new ServiceCollection().AddLogging();
            if (homePage != null)
            {
                var config = new ConfigManager(Path.Combine(Path.GetTempPath(), "sharppress-home-" + Guid.NewGuid().ToString("N") + ".json"), Log, _ => null);
                config.Config.SiteSettings = new SiteSettings { General = new GeneralSettings { HomePage = homePage } };
                services.AddSingleton(config);
            }
            var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
            context.Request.Path = path;
            context.Request.PathBase = "/fa";
            var called = false;
            var middleware = new SlugRoutingMiddleware(_ => { called = true; return Task.CompletedTask; });
            await middleware.InvokeAsync(context, posts, new PluginEndpointDataSource(new ServiceCollection().BuildServiceProvider(), Log));
            return (context, called);
        }

        [Theory]
        [InlineData("/category/news", "category", "news")]
        [InlineData("/tag/hot", "tag", "hot")]
        [InlineData("/author/ana", "author", "ana")]
        [InlineData("/search", "search", "")]
        public async Task ArchivePathsRouteToTheArchivePage(string path, string kind, string slug)
        {
            var (context, next) = await Route(path);

            Assert.True(next);
            Assert.Equal(SlugRoutingMiddleware.ArchivePath, context.Request.Path.Value);
            Assert.Equal(kind, context.Items[SlugRoutingMiddleware.ArchiveKindKey]);
            Assert.Equal(slug, context.Items[SlugRoutingMiddleware.ArchiveSlugKey]);
        }

        [Theory]
        [InlineData("/fa", "/page/a", "?x=1", "/fa/page/a?x=1")]
        [InlineData("", "/page/a", "", "/page/a")]
        [InlineData(null, "/page/a", null, "/page/a")]
        [InlineData("/evil.com/x", "/page/a", "", null)]
        [InlineData("//evil.com", "/page/a", "", null)]
        [InlineData("", "//evil.com", "", null)]
        [InlineData("", "/\\evil.com", "", null)]
        [InlineData("/averyveryverylongprefix", "/page/a", "", null)]
        public void RedirectTargetsStayOnTheSite(string? pathBase, string path, string? query, string? expected)
            => Assert.Equal(expected, SlugRoutingMiddleware.LocalTarget(pathBase, path, query));

        [Fact]
        public async Task WrongPostPrefixRedirectsPermanently()
        {
            var (context, next) = await Route("/blog/p4", Post(4, "About", PostType.Page));

            Assert.False(next);
            Assert.Equal(301, context.Response.StatusCode);
            Assert.Equal("/fa/page/p4", context.Response.Headers.Location.ToString());

            var (right, rightNext) = await Route("/page/p4", Post(4, "About", PostType.Page));
            Assert.True(rightNext);
            Assert.Equal("/PostView", right.Request.Path.Value);

            var (deep, _) = await Route("/category/a/b");
            Assert.Equal("/category/a/b", deep.Request.Path.Value);
        }
    }
}
