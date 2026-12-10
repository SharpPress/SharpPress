using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Helpers;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Pages;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.General;

namespace SharpPress.Tests
{
    public class PermalinkTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));
        private static readonly DateTime December = new(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc);

        public PermalinkTests() => Permalinks.Use(string.Empty);

        public void Dispose() => Permalinks.Use(string.Empty);

        private static Post Published(int id, string slug, DateTime? publishedAt = null, PostType type = PostType.BlogPost)
            => new() { Id = id, Title = slug, Slug = slug, Type = type, Status = PostStatus.Published, PublishedAt = publishedAt ?? December };

        private static async Task<HttpContext> Route(string path, IReadOnlyList<Post> posts, ConfigManager? config = null, PluginEndpointDataSource? plugins = null)
        {
            var (service, _) = Fake<IPostService>.Create(new()
            {
                ["GetPostBySlugAsync"] = args => Task.FromResult(posts.FirstOrDefault(post => post.Slug == (string)args[0]!)),
                ["GetPostByIdAsync"] = args => Task.FromResult(posts.FirstOrDefault(post => post.Id == (int)args[0]!))
            });
            var services = new ServiceCollection().AddLogging();
            if (config != null)
                services.AddSingleton(config);
            var context = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
            context.Request.Path = path;
            var middleware = new SlugRoutingMiddleware(_ => Task.CompletedTask);
            await middleware.InvokeAsync(context, service, plugins ?? new PluginEndpointDataSource(new ServiceCollection().BuildServiceProvider(), Log));
            return context;
        }

        [Theory]
        [InlineData("", null)]
        [InlineData("/{slug}", null)]
        [InlineData("/{year}/{month}/{slug}", null)]
        [InlineData("/{year}/{month}/{day}/{slug}", null)]
        [InlineData("/archives/{id}", null)]
        [InlineData("/news/{year}/{slug}", null)]
        [InlineData("x/{slug}", "core.admin.permalinks.badChars")]
        [InlineData("/", "core.admin.permalinks.badChars")]
        [InlineData("/{slug}/", "core.admin.permalinks.badChars")]
        [InlineData("/Blog/{slug}", "core.admin.permalinks.badChars")]
        [InlineData("/{foo}/{slug}", "core.admin.permalinks.badChars")]
        [InlineData("/{year}-{slug}", "core.admin.permalinks.tokenSegment")]
        [InlineData("/shop/{slug}", "core.admin.permalinks.reserved")]
        [InlineData("/fa/{slug}", "core.admin.permalinks.reserved")]
        [InlineData("/{year}/{month}", "core.admin.permalinks.needsSlug")]
        public void ValidateAcceptsPresetsAndRejectsBadPatterns(string pattern, string? expected)
            => Assert.Equal(expected, Permalinks.Validate(pattern));

        [Fact]
        public void ValidateRejectsLongPatternsAndLanguageNames()
        {
            Assert.Equal("core.admin.permalinks.tooLong", Permalinks.Validate("/" + new string('a', 95) + "/{slug}"));
            Assert.Equal("core.admin.permalinks.reserved", Permalinks.Validate("/en/{slug}", new[] { "en", "fa" }));
            Assert.Null(Permalinks.Validate("/en/{slug}"));
        }

        [Fact]
        public void ForBuildsEachPreset()
        {
            var post = new Post { Id = 42, Title = "Sample", Slug = "sample post", Type = PostType.BlogPost, PublishedAt = December };
            Assert.Equal("/blog/sample%20post", Permalinks.For(post, string.Empty));
            Assert.Equal("/sample%20post", Permalinks.For(post, "/{slug}"));
            Assert.Equal("/2026/12/sample%20post", Permalinks.For(post, "/{year}/{month}/{slug}"));
            Assert.Equal("/2026/12/10/sample%20post", Permalinks.For(post, "/{year}/{month}/{day}/{slug}"));
            Assert.Equal("/archives/42", Permalinks.For(post, "/archives/{id}"));
            Assert.Equal("/article/sample%20post", Permalinks.For(new Post { Slug = "sample post", Type = PostType.Article }, string.Empty));

            var page = new Post { Slug = "about", Type = PostType.Page };
            Assert.Equal("/page/about", Permalinks.For(page, string.Empty));
            Assert.Equal("/about", Permalinks.For(page, "/{year}/{slug}"));

            var scheduled = new Post { Id = 1, Slug = "later", ScheduledAt = new DateTime(2027, 1, 2, 3, 0, 0, DateTimeKind.Utc) };
            Assert.Equal("/2027/01/later", Permalinks.For(scheduled, "/{year}/{month}/{slug}"));

            Assert.Equal("/blog/sample-post", Permalinks.Example(string.Empty, December));
            Assert.Equal("/2026/12/sample-post", Permalinks.Example("/{year}/{month}/{slug}", December));
            Assert.Equal("/archives/123", Permalinks.Example("/archives/{id}", December));
        }

        [Fact]
        public void MatchReadsTokens()
        {
            Assert.Equal(new PermalinkMatch("sample-post", null, 2026, 12, null), Permalinks.Match("/2026/12/sample-post", "/{year}/{month}/{slug}"));
            Assert.Equal(new PermalinkMatch("x", null, 2026, 12, 10), Permalinks.Match("/2026/12/10/x", "/{year}/{month}/{day}/{slug}"));
            Assert.Equal(new PermalinkMatch(null, 42, null, null, null), Permalinks.Match("/archives/42", "/archives/{id}"));
            Assert.Equal(new PermalinkMatch(null, 42, null, null, null), Permalinks.Match("/Archives/42", "/archives/{id}"));
            Assert.Equal(new PermalinkMatch("x", null, null, null, null), Permalinks.Match("/blog/x", "/{type}/{slug}"));
            Assert.Null(Permalinks.Match("/archives/4a", "/archives/{id}"));
            Assert.Null(Permalinks.Match("/26/12/x", "/{year}/{month}/{slug}"));
            Assert.Null(Permalinks.Match("/2026/1/x", "/{year}/{month}/{slug}"));
            Assert.Null(Permalinks.Match("/2026/12", "/{year}/{month}/{slug}"));
            Assert.Null(Permalinks.Match("/video/x", "/{type}/{slug}"));
            Assert.Null(Permalinks.Match("/x/y", "/{slug}"));
            Assert.Null(Permalinks.Match("/a//b", "/{slug}/{slug}"));
            Assert.Null(Permalinks.Match("/", "/{slug}"));
            Assert.Null(Permalinks.Match("/x", string.Empty));
        }

        [Fact]
        public async Task NewPatternResolvesAndOldLinksMoveToIt()
        {
            Permalinks.Use("/{year}/{month}/{slug}");
            var post = Published(1, "sample-post");

            var resolved = await Route("/2026/12/sample-post", new[] { post });
            Assert.Equal("/PostView", resolved.Request.Path.Value);
            Assert.Same(post, resolved.Items["ResolvedPost"]);

            var old = await Route("/blog/sample-post", new[] { post });
            Assert.Equal(StatusCodes.Status301MovedPermanently, old.Response.StatusCode);
            Assert.Equal("/2026/12/sample-post", old.Response.Headers["Location"].ToString());
        }

        [Fact]
        public async Task WrongDateRedirectsToTheRightLink()
        {
            Permalinks.Use("/{year}/{month}/{slug}");
            var wrong = await Route("/1999/01/sample-post", new[] { Published(1, "sample-post") });
            Assert.Equal(StatusCodes.Status301MovedPermanently, wrong.Response.StatusCode);
            Assert.Equal("/2026/12/sample-post", wrong.Response.Headers["Location"].ToString());
        }

        [Fact]
        public async Task ReservedSegmentsPassThrough()
        {
            Permalinks.Use("/{slug}");
            var shop = Published(2, "shop", type: PostType.Page);
            var context = await Route("/shop", new[] { shop });
            Assert.Equal("/shop", context.Request.Path.Value);
            Assert.False(context.Items.ContainsKey("ResolvedPost"));
        }

        [Fact]
        public async Task PluginRoutesPassThrough()
        {
            Permalinks.Use("/{slug}");
            var plugins = new PluginEndpointDataSource(new ServiceCollection().BuildServiceProvider(), Log);
            plugins.Add("acme", "GET", "/acme-tools/{id}", (HttpContext _) => Task.CompletedTask, null);
            var owned = Published(3, "acme-tools", type: PostType.Page);

            var context = await Route("/acme-tools", new[] { owned }, plugins: plugins);
            Assert.Equal("/acme-tools", context.Request.Path.Value);
            Assert.False(context.Items.ContainsKey("ResolvedPost"));
        }

        [Fact]
        public async Task OnePartPagesResolveAndPostsDoNot()
        {
            Permalinks.Use("/{year}/{month}/{slug}");
            var about = Published(4, "about", type: PostType.Page);
            var news = Published(5, "news");

            var page = await Route("/about", new[] { about, news });
            Assert.Equal("/PostView", page.Request.Path.Value);
            Assert.Same(about, page.Items["ResolvedPost"]);

            var post = await Route("/news", new[] { news });
            Assert.Equal("/news", post.Request.Path.Value);
            Assert.False(post.Items.ContainsKey("ResolvedPost"));
        }

        [Fact]
        public async Task PostsPageStillRoutesToTheListingWithPermalinks()
        {
            Permalinks.Use("/{slug}");
            var config = new ConfigManager(Path.Combine(Path.GetTempPath(), "sharppress-permalink-" + Guid.NewGuid().ToString("N") + ".json"), Log, _ => null);
            config.Config.SiteSettings = new SiteSettings { General = new GeneralSettings { HomePage = "start", PostsPage = "news-list" } };
            var news = Published(6, "news-list", type: PostType.Page);

            var listing = await Route("/news-list", new[] { news }, config);
            Assert.Equal(HomeRoute.PagePath, listing.Request.Path.Value);
            Assert.Equal("news-list", listing.Items[SlugRoutingMiddleware.PostsPageTitleKey]);
        }

        [Fact]
        public async Task PermalinkSettingsSaveAndValidate()
        {
            var configPath = Path.Combine(Path.GetTempPath(), "sharppress-permalink-settings-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(configPath, """{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var config = new ConfigManager(configPath, Log, _ => null);
            var (bus, _) = Fake<IEventBus>.Create(new() { ["PublishCancellableAsync"] = _ => Task.FromResult(true) });
            var services = PageHarness.Services(collection => { collection.AddMvcCore(); collection.AddSingleton(Fake<IPostService>.Create().Instance); });
            SettingsModel Page() => PageHarness.Prepare(new SettingsModel(config, PageHarness.Users(true), bus, services.GetRequiredService<SharpPress.Services.Localization.TranslationRegistry>()), services);

            var page = Page();
            page.Input = new SettingsModel.SettingsInput { SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30, PermalinkChoice = "/{year}/{month}/{slug}" };
            await page.OnPost();
            Assert.Equal("Settings saved.", page.TempData["SuccessMessage"]);
            Assert.Equal("/{year}/{month}/{slug}", config.Config.SiteSettings.General.Permalink);
            Assert.Equal("/{year}/{month}/{slug}", Permalinks.Pattern);

            page = Page();
            page.Input = new SettingsModel.SettingsInput { SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30, PermalinkChoice = "custom", PermalinkCustom = "/{year}-{slug}" };
            await page.OnPost();
            Assert.Equal("Each tag must fill a whole part between slashes.", page.TempData["ErrorMessage"]);
            Assert.Equal("/{year}/{month}/{slug}", config.Config.SiteSettings.General.Permalink);
            Assert.Equal("/{year}/{month}/{slug}", Permalinks.Pattern);

            page = Page();
            page.Input = new SettingsModel.SettingsInput { SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30, PermalinkChoice = "custom", PermalinkCustom = "  " };
            await page.OnPost();
            Assert.Equal("The pattern must contain {slug} or {id}.", page.TempData["ErrorMessage"]);

            page = Page();
            await page.OnGet();
            Assert.Equal("/{year}/{month}/{slug}", page.Input.PermalinkChoice);

            page = Page();
            page.Input = new SettingsModel.SettingsInput { SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30, PermalinkChoice = "custom", PermalinkCustom = "/news/{id}" };
            await page.OnPost();
            Assert.Equal("/news/{id}", Permalinks.Pattern);
            page = Page();
            await page.OnGet();
            Assert.Equal("custom", page.Input.PermalinkChoice);
            Assert.Equal("/news/{id}", page.Input.PermalinkCustom);
            Assert.Contains("/news/123", page.CustomExample);

            page = Page();
            page.Input = new SettingsModel.SettingsInput { SiteUrl = "site.test", DefaultLanguage = "en", SessionTimeout = 30, PermalinkChoice = string.Empty };
            await page.OnPost();
            Assert.Equal(string.Empty, Permalinks.Pattern);
        }
    }
}
