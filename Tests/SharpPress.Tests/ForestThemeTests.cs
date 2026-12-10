using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class ForestThemeTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private static string? ForestSource()
        {
            var path = Path.Combine(Path.GetDirectoryName(LocalizationTests.RepositoryRoot())!, "SharpPress_Plugins", "Themes", "Forest", "theme");
            return Directory.Exists(path) ? path : null;
        }

        private static void Copy(string source, string target)
        {
            Directory.CreateDirectory(target);
            foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(directory.Replace(source, target));
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, file.Replace(source, target));
        }

        private static ThemePost Post(int id, bool image = true) => new()
        {
            Id = id,
            Title = "Story " + id,
            Url = "/blog/s" + id,
            Excerpt = "Excerpt " + id,
            Image = image ? "/media/" + id + ".jpg" : string.Empty,
            PublishedAt = new DateTime(2026, 1, id),
            Categories = new[] { new ThemeLink("Garden", "/category/garden") }
        };

        private static ThemeView View(Dictionary<string, string> settings) => new()
        {
            Template = "home",
            Site = new ThemeSite { Name = "Site", Description = "About", Url = "https://site.test" },
            Posts = Enumerable.Range(1, 6).Select(id => Post(id, id % 2 == 1)).ToList(),
            Pager = new ThemePager(1, 6, 12, "/"),
            Settings = settings,
            PostsInCategory = (slug, count) => slug == "garden" ? Enumerable.Range(1, count).Select(id => Post(id)).ToList() : Array.Empty<ThemePost>()
        };

        [Fact]
        public async Task ForestHomeRendersEachSectionCombination()
        {
            var forest = ForestSource();
            if (forest == null)
                return;

            var root = Directory.CreateTempSubdirectory().FullName;
            Copy(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "Themes", "default"), Path.Combine(root, "default"));
            Copy(forest, Path.Combine(root, "forest"));
            var themes = new ThemeManager(root, new System.Version(9, 0, 0));
            Assert.Empty(themes.ProblemsFor("forest"));
            themes.Activate("forest");
            var renderer = new ThemeRenderer(themes, Log);

            var all = await renderer.RenderPageAsync(View(new() { ["heroOn"] = "true", ["heroTitle"] = "Hello <there>", ["heroImage"] = "/hero.jpg", ["heroButton1Label"] = "Go", ["heroButton1Url"] = "/go", ["sectionsOn"] = "true", ["sectionCategories"] = "garden,missing", ["editorialOn"] = "true" }), "forest");
            Assert.Contains("forest-hero has-image", all);
            Assert.Contains("Hello &lt;there&gt;", all);
            Assert.Contains("href=\"/go\"", all);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(all, "class=\"forest-section\""));
            Assert.Contains("forest-editorial", all);
            Assert.Contains("rel=\"next\"", all);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(all, "<h1[ >]"));

            var none = await renderer.RenderPageAsync(View(new() { ["heroOn"] = "false", ["sectionsOn"] = "false", ["editorialOn"] = "false" }), "forest");
            Assert.DoesNotContain("forest-hero", none);
            Assert.DoesNotContain("forest-editorial", none);
            Assert.Contains("card-featured", none);
            Assert.Contains("class=\"intro\"", none);

            var editorialOnly = await renderer.RenderPageAsync(View(new() { ["heroOn"] = "false", ["sectionsOn"] = "true", ["editorialOn"] = "true", ["homeIntro"] = "none" }), "forest");
            Assert.Contains("forest-editorial", editorialOnly);
            Assert.DoesNotContain("forest-section\"", editorialOnly);
            Assert.Contains("visually-hidden\">Site</h1>", editorialOnly);

            var empty = View(new() { ["editorialOn"] = "true", ["heroOn"] = "false" });
            empty.Posts = Array.Empty<ThemePost>();
            Assert.Contains("empty-state", await renderer.RenderPageAsync(empty, "forest"));

            Directory.Delete(root, true);
        }

        [Fact]
        public async Task ForestUsesTheEditorialListOnArchivesWhenAsked()
        {
            var forest = ForestSource();
            if (forest == null)
                return;

            var root = Directory.CreateTempSubdirectory().FullName;
            Copy(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "Themes", "default"), Path.Combine(root, "default"));
            Copy(forest, Path.Combine(root, "forest"));
            var themes = new ThemeManager(root, new System.Version(9, 0, 0));
            var renderer = new ThemeRenderer(themes, Log);

            var view = View(new() { ["editorialEverywhere"] = "true", ["showBanner"] = "true", ["bannerText"] = "Hello banner" });
            view.Template = "archive";
            view.Archive = new ThemeArchive { Kind = "category", Name = "Garden", Total = 6 };
            var html = await renderer.RenderPageAsync(view, "forest");
            Assert.Contains("forest-editorial", html);
            Assert.Contains("<h2 class=\"forest-story-title\"", html);
            Assert.Contains("Hello banner", html);

            view.Settings = new Dictionary<string, string>();
            Assert.Contains("card-grid", await renderer.RenderPageAsync(view, "forest"));

            Directory.Delete(root, true);
        }

        private static IReadOnlyDictionary<string, object?> ShopProduct(int id, bool sale = false, bool inStock = true) => new Dictionary<string, object?>
        {
            ["id"] = id,
            ["name"] = "Product " + id,
            ["url"] = "/shop/product/p" + id,
            ["image"] = "/media/p" + id + ".png",
            ["price"] = "90 T",
            ["regularPrice"] = "100 T",
            ["onSale"] = sale,
            ["discountText"] = sale ? "10% off" : string.Empty,
            ["inStock"] = inStock
        };

        [Fact]
        public async Task ForestShopHomeTemplateRendersSections()
        {
            var forest = ForestSource();
            if (forest == null)
                return;

            var root = Directory.CreateTempSubdirectory().FullName;
            Copy(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "Themes", "default"), Path.Combine(root, "default"));
            Copy(forest, Path.Combine(root, "forest"));
            var themes = new ThemeManager(root, new System.Version(9, 0, 0));
            Assert.Empty(themes.ProblemsFor("forest"));
            themes.Activate("forest");
            var renderer = new ThemeRenderer(themes, Log);

            var view = new ThemeView
            {
                Template = "shop/home",
                ThemeId = "forest",
                Site = new ThemeSite { Name = "Forest <Shop>", Description = "Shop", Url = "https://site.test" },
                Settings = new Dictionary<string, string>(),
                Data = new Dictionary<string, object?>
                {
                    ["deals"] = new List<IReadOnlyDictionary<string, object?>> { ShopProduct(1, sale: true), ShopProduct(2, inStock: false) },
                    ["dealsUrl"] = "/shop/all?sale=1",
                    ["newest"] = new List<IReadOnlyDictionary<string, object?>> { ShopProduct(3) },
                    ["newestUrl"] = "/shop/all?sort=newest",
                    ["bestSellers"] = new List<IReadOnlyDictionary<string, object?>> { ShopProduct(4) },
                    ["bestSellersUrl"] = "/shop/all?sort=popular",
                    ["featured"] = new List<IReadOnlyDictionary<string, object?>>(),
                    ["allUrl"] = "/shop/all",
                    ["searchUrl"] = "/shop/search"
                }
            };
            view.Body = await renderer.RenderTemplateAsync("templates/shop/home.cshtml", view, "forest");
            var html = await renderer.RenderTemplateAsync("layouts/default.cshtml", view, "forest");

            Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(html, "class=\"forest-shop-section\"").Count);
            Assert.Contains("forest-badge", html);
            Assert.Contains("is-sold-out", html);
            Assert.Contains("action=\"/shop/search\"", html);
            Assert.Contains("href=\"/shop/product/p3\"", html);
            Assert.Contains("Forest &lt;Shop&gt;", html);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<h1[ >]"));

            view.Data = new Dictionary<string, object?> { ["deals"] = new List<IReadOnlyDictionary<string, object?>>(), ["searchUrl"] = "/shop/search" };
            var empty = await renderer.RenderTemplateAsync("layouts/default.cshtml", new ThemeView
            {
                Template = "shop/home",
                ThemeId = "forest",
                Site = view.Site,
                Settings = view.Settings,
                Data = view.Data,
                Body = await renderer.RenderTemplateAsync("templates/shop/home.cshtml", view, "forest")
            }, "forest");
            Assert.DoesNotContain("forest-shop-section", empty);

            Directory.Delete(root, true);
        }

        [Fact]
        public void ForestShopCssHasNoBannedEffects()
        {
            var forest = ForestSource();
            if (forest == null)
                return;

            var css = File.ReadAllText(Path.Combine(forest, "assets", "forest-shop.css"));
            foreach (var banned in new[] { "gradient", "blur", "box-shadow", "backdrop-filter" })
                Assert.DoesNotContain(banned, css);
        }
    }
}
