using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using SharpPress.Helpers;
using SharpPress.Middlewares;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Localization;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class RequestPipelineTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private static ServerConfig Config(string defaultLanguage = "en", params string[] enabled) => new()
        {
            SetupStep = 4,
            SiteSettings = new SiteSettings { General = new GeneralSettings { SiteName = "Test site", DefaultLanguage = defaultLanguage, EnabledLanguages = enabled.ToList() } }
        };

        private static TranslationRegistry Registry() => new(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "lang"));

        [Fact]
        public async Task CultureMiddlewareStripsThePrefixAndSetsTheLanguage()
        {
            var context = new DefaultHttpContext();
            context.Request.Path = "/fa/blog/x";
            string? seenPath = null;
            string? seenCulture = null;
            var middleware = new CultureMiddleware(next =>
            {
                seenPath = next.Request.Path.Value;
                seenCulture = CultureInfo.CurrentUICulture.Name;
                return Task.CompletedTask;
            });

            await middleware.InvokeAsync(context, Config("en", "en", "fa"), Registry());

            Assert.Equal("/blog/x", seenPath);
            Assert.Equal("/fa", context.Request.PathBase.Value);
            Assert.Equal("fa", seenCulture);
            Assert.Equal("fa", context.Response.Headers.ContentLanguage.ToString());
        }

        [Fact]
        public async Task CultureQuerySetsACookie()
        {
            var context = new DefaultHttpContext();
            context.Request.Path = "/";
            context.Request.QueryString = new QueryString("?lang=fa");
            var middleware = new CultureMiddleware(_ => Task.CompletedTask);

            await middleware.InvokeAsync(context, Config("en", "en", "fa"), Registry());

            Assert.Contains(CultureMiddleware.CookieName + "=fa", context.Response.Headers.SetCookie.ToString());
            Assert.Equal("fa", context.Items[CultureMiddleware.ItemsKey]);
        }

        [Fact]
        public void BeforeSetupEveryInstalledLanguageIsOffered()
        {
            var config = Config("en", "en");
            config.SetupStep = 1;

            var registry = Registry();

            Assert.All(registry.AvailableCultures(), code => Assert.Contains(code, CultureMiddleware.OptionsFor(config, registry).Enabled));

            config.SetupStep = 4;
            Assert.Equal(new[] { "en" }, CultureMiddleware.OptionsFor(config, registry).Enabled);
        }

        [Fact]
        public async Task ThemeAssetMiddlewareServesFilesAndPassesOtherRequests()
        {
            var themes = new ThemeManager();
            var served = new DefaultHttpContext();
            served.Request.Path = "/theme-assets/default/assets/theme.css";
            served.Response.Body = new MemoryStream();
            var passed = false;
            var middleware = new ThemeAssetMiddleware(_ =>
            {
                passed = true;
                return Task.CompletedTask;
            });

            await middleware.InvokeAsync(served, themes);

            Assert.False(passed);
            Assert.Equal("text/css", served.Response.ContentType);
            Assert.True(served.Response.Body.Length > 0);

            var other = new DefaultHttpContext();
            other.Request.Path = "/about";
            await middleware.InvokeAsync(other, themes);
            Assert.True(passed);
        }

        [Fact]
        public void StatusPagesAreWrittenInTheRequestLanguage()
        {
            var t = new Translator(Registry(), new[] { "core" }, CultureInfo.GetCultureInfo("en"));

            var page = StatusPages.Maintenance(t, "help@site.test");

            Assert.Contains("lang=\"en\" dir=\"ltr\"", page);
            Assert.Contains("Down for maintenance", page);
            Assert.Contains("mailto:help@site.test", page);
        }

        [Fact]
        public void StringLocalizerTranslatesValidationMessages()
        {
            var localizer = new RegistryStringLocalizer(new Translator(Registry(), new[] { "core" }, CultureInfo.GetCultureInfo("en")));

            Assert.Equal("Email is required.", localizer["core.validation.required", "Email"].Value);
            Assert.False(localizer["core.validation.email"].ResourceNotFound);
            Assert.True(localizer["Some plain text"].ResourceNotFound);
            Assert.Equal("Some plain text", localizer["Some plain text"].Value);
            Assert.Equal("{0} broken {", localizer["{0} broken {", "x"].Value);
            Assert.Empty(localizer.GetAllStrings(true));
            Assert.Same(new RegistryStringLocalizerFactory(new Translator(Registry(), new[] { "core" })).Create(typeof(object)).GetType(), typeof(RegistryStringLocalizer));
        }

        [Fact]
        public void LocalizedTextUsesTheTranslator()
        {
            var t = new Translator(Registry(), new[] { "core" }, CultureInfo.GetCultureInfo("en"));

            Assert.Equal("A menu can have at most 3 links.", new LocalizedText("core.admin.menus.tooMany", new { count = 3 }).In(t));
            Assert.Equal("plain", LocalizedText.Plain("plain").In(t));
            Assert.Equal("core.x", new LocalizedText("core.x").ToString());
        }

        [Fact]
        public void ThemePagesBuildAViewForTheRequest()
        {
            var themes = new ThemeManager();
            var settings = new ThemeSettingsStore(themes);
            var registry = Registry();
            var pages = new ThemePages(themes, settings, new ThemeRenderer(themes, Log), new FilterPipeline(Log), Config("en", "en", "fa"),
                new ThemePreviewStore(), new MenuStore(themes), new WidgetStore(themes, new WidgetRegistry()), Log, registry);
            var context = new DefaultHttpContext();
            context.Request.Path = "/blog/x";
            context.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, "ana"), new Claim(ClaimTypes.Role, "User, Admin") }, "test"));
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("fa");

            var view = pages.Create(context, "Hello");

            Assert.Equal("Test site", view.Site.Name);
            Assert.Equal("fa", view.Lang);
            Assert.Equal("rtl", view.Dir);
            Assert.True(view.User.IsAdmin);
            Assert.Equal("ana", view.User.Name);
            Assert.Equal(new[] { "en", "fa" }, view.Languages.Select(language => language.Code));
            Assert.Equal("/fa/blog/x", view.Languages[1].Url);
            Assert.True(view.Languages[1].IsCurrent);
            Assert.Equal("/blog/x?lang=en", view.Languages[0].Url);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        }

        [Fact]
        public void PostsBecomeThemePosts()
        {
            var themes = new ThemeManager();
            var pages = new ThemePages(themes, new ThemeSettingsStore(themes), new ThemeRenderer(themes, Log), new FilterPipeline(Log), Config(),
                new ThemePreviewStore(), new MenuStore(themes), new WidgetStore(themes, new WidgetRegistry()), Log, Registry());

            var post = pages.ToThemePost(new Post { Title = "T", Slug = "t", Type = PostType.BlogPost, Content = "<p>c</p>", AuthorUsername = "a", PublishedAt = new DateTime(2026, 1, 2) }, true);

            Assert.Equal("/blog/t", post.Url);
            Assert.Equal("<p>c</p>", post.Content);
            Assert.Equal("2026-01-02", post.PublishedIso);
            Assert.Equal(string.Empty, pages.ToThemePost(new Post { Title = "T", Content = "x" }, false).Content);
        }
    }
}
