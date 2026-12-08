using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class PluginPageTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private static (PluginPages Pages, HttpContext Http, string Root) Setup(string? template = null, string templateBody = "<p>T:@Model.Text(\"name\")</p>")
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            var source = Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "Themes", "default");
            foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(directory.Replace(source, Path.Combine(root, "default")));
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, file.Replace(source, Path.Combine(root, "default")));
            if (template != null)
            {
                var path = Path.Combine(root, "default", "templates", template + ".cshtml");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, templateBody);
            }

            var themes = new ThemeManager(root, new System.Version(9, 0, 0));
            var services = new ServiceCollection()
                .AddSingleton(Log)
                .AddSingleton(themes)
                .AddSingleton(new ThemePages(themes, new ThemeSettingsStore(themes), new ThemeRenderer(themes, Log), new FilterPipeline(Log),
                    new ServerConfig { SetupStep = 4, PanelDomain = "shop.test", SiteSettings = new SiteSettings { General = new GeneralSettings { SiteName = "Site" } } },
                    new ThemePreviewStore(), new MenuStore(themes), new WidgetStore(themes, new WidgetRegistry()), Log,
                    new SharpPress.Services.Localization.TranslationRegistry(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "lang"))))
                .BuildServiceProvider();
            var http = new DefaultHttpContext { RequestServices = services };
            http.Request.Path = "/shop/category/phones";
            http.Response.Body = new MemoryStream();
            return (new PluginPages(services, "Shop"), http, root);
        }

        private static string Body(HttpContext http)
        {
            http.Response.Body.Position = 0;
            return new StreamReader(http.Response.Body).ReadToEnd();
        }

        [Fact]
        public void SiteUrlUsesTheConfiguredDomainBehindAProxy()
        {
            var http = new DefaultHttpContext();
            http.Request.Scheme = "http";
            http.Request.Host = new HostString("81.12.50.10", 1063);

            var configured = new PluginPages(new ServiceCollection().AddSingleton(new ServerConfig { PanelDomain = "sptest.pfmc.ir" }).BuildServiceProvider());
            Assert.Equal("https://sptest.pfmc.ir", configured.SiteUrl(http));

            var unset = new PluginPages(new ServiceCollection().AddSingleton(new ServerConfig()).BuildServiceProvider());
            Assert.Equal("http://81.12.50.10:1063", unset.SiteUrl(http));
            Assert.Equal("http://81.12.50.10:1063", new PluginPages(new ServiceCollection().BuildServiceProvider()).SiteUrl(http));
        }

        [Fact]
        public async Task PagesCarrySearchEngineDetails()
        {
            var (pages, http, root) = Setup();

            await pages.WritePageAsync(http, new PluginPage
            {
                Title = "Phones",
                Body = "<p>plugin body</p>",
                Templates = new[] { "shop/category", "shop/list" },
                StatusCode = 200,
                Head = "<link rel=\"stylesheet\" href=\"/shop.css\" />",
                Description = "All phones",
                Robots = "noindex,follow",
                CanonicalPath = "/shop/category/phones",
                Image = "/media/p.jpg",
                OgType = "product.group",
                Breadcrumbs = new[] { new PageLink("Shop", "/shop"), new PageLink("Phones", "/shop/category/phones") },
                StructuredData = new object[] { new Dictionary<string, object?> { ["@type"] = "ItemList" } }
            });

            var html = Body(http);
            Assert.Contains("<p>plugin body</p>", html);
            Assert.Contains("href=\"/shop.css\"", html);
            Assert.Contains("content=\"noindex,follow\"", html);
            Assert.Contains("<link rel=\"canonical\" href=\"https://shop.test/shop/category/phones\" />", html);
            Assert.Contains("content=\"https://shop.test/media/p.jpg\"", html);
            Assert.Contains("content=\"product.group\"", html);
            Assert.Contains("content=\"All phones\"", html);
            Assert.Contains("\"ItemList\"", html);
            Assert.Contains("\"BreadcrumbList\"", html);
            Assert.Equal("text/html; charset=utf-8", http.Response.ContentType);
            Directory.Delete(root, true);
        }

        [Fact]
        public async Task ThemeTemplatesWinInOrder()
        {
            var (pages, http, root) = Setup("shop/list");

            await pages.WritePageAsync(http, new PluginPage
            {
                Title = "Phones",
                Body = "<p>plugin body</p>",
                Templates = new[] { "../bad", "shop/category", "shop/list" },
                Data = new Dictionary<string, object?> { ["name"] = "From data" },
                StatusCode = 404,
                CanonicalPath = "//evil.test/x"
            });

            var html = Body(http);
            Assert.Contains("T:From data", html);
            Assert.DoesNotContain("plugin body", html);
            Assert.DoesNotContain("evil.test", html);
            Assert.Equal(404, http.Response.StatusCode);
            Directory.Delete(root, true);
        }

        [Fact]
        public async Task BrokenTemplatesFallBackToTheBody()
        {
            var (pages, http, root) = Setup("shop/list", "@{ throw new System.InvalidOperationException(\"broken\"); }");

            await pages.WritePageAsync(http, new PluginPage { Title = "Shop", Body = "<p>fallback body</p>", Templates = new[] { "shop/list" } });

            Assert.Contains("fallback body", Body(http));
            Directory.Delete(root, true);
        }
    }
}
