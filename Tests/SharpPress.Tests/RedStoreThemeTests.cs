using RazorLight.Compilation;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public sealed class RedStoreThemeTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private readonly string _root = Directory.CreateTempSubdirectory("sharppress-redstore-").FullName;

        public void Dispose() => Directory.Delete(_root, true);

        private static string? Source()
        {
            var path = Path.Combine(Path.GetDirectoryName(LocalizationTests.RepositoryRoot())!, "SharpPress_Plugins", "Themes", "RedStore", "theme");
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

        private ThemeRenderer? Renderer()
        {
            var source = Source();
            if (source == null)
                return null;

            Copy(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "Themes", "default"), Path.Combine(_root, "default"));
            Copy(source, Path.Combine(_root, "redstore"));
            var themes = new ThemeManager(_root, new System.Version(9, 0, 0));
            Assert.NotEmpty(themes.ProblemsFor("redstore"));
            themes.PluginVersion = name => name == "DigiShop" ? "2.1.1" : null;
            Assert.Empty(themes.ProblemsFor("redstore"));
            themes.Activate("redstore");
            return new ThemeRenderer(themes, Log);
        }

        private static IReadOnlyDictionary<string, object?> Product(int id, bool sale = false, bool inStock = true) => new Dictionary<string, object?>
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

        private static List<IReadOnlyDictionary<string, object?>> Products(int count, bool sale = false)
            => Enumerable.Range(1, count).Select(id => Product(id, sale, id != 2)).ToList();

        private static Dictionary<string, object?> Sections(bool empty = false) => new()
        {
            ["deals"] = empty ? new List<IReadOnlyDictionary<string, object?>>() : Products(3, true),
            ["dealsEnd"] = "2030-01-01T00:00:00Z",
            ["dealsUrl"] = "/shop/all?sale=1",
            ["newest"] = empty ? new List<IReadOnlyDictionary<string, object?>>() : Products(4),
            ["newestUrl"] = "/shop/all?sort=newest",
            ["bestSellers"] = empty ? new List<IReadOnlyDictionary<string, object?>>() : Products(2),
            ["bestSellersUrl"] = "/shop/all?sort=popular",
            ["featured"] = new List<IReadOnlyDictionary<string, object?>>(),
            ["allUrl"] = "/shop/all"
        };

        private static List<IReadOnlyDictionary<string, object?>> Categories() => new()
        {
            new Dictionary<string, object?> { ["name"] = "Phones", ["url"] = "/shop/category/phones", ["image"] = string.Empty, ["children"] = new List<IReadOnlyDictionary<string, object?>> { new Dictionary<string, object?> { ["name"] = "Cases", ["url"] = "/shop/category/cases" } } }
        };

        private static ThemeView View(string template, Dictionary<string, string>? settings = null, bool shop = true) => new()
        {
            Template = template,
            Site = new ThemeSite { Name = "Red <Site>", Description = "Shop", Url = "https://site.test" },
            Settings = settings ?? new Dictionary<string, string>(),
            PluginVersion = name => shop && name == "DigiShop" ? "2.1.1" : null,
            SharedLoader = key => Task.FromResult<object?>(!shop ? null : key switch
            {
                "digishop.cart" => new Dictionary<string, object?> { ["count"] = 3, ["countText"] = "3" },
                "digishop.categories" => Categories(),
                "digishop.sections" => Sections(),
                _ => null
            })
        };

        private static async Task<string> Render(ThemeRenderer renderer, ThemeView view)
        {
            try
            {
                return await renderer.RenderTemplateAsync("layouts/default.cshtml", await WithBody(renderer, view), "redstore");
            }
            catch (TemplateCompilationException ex)
            {
                throw new Xunit.Sdk.XunitException(string.Join("\n", ex.CompilationErrors));
            }
        }

        private static async Task<ThemeView> WithBody(ThemeRenderer renderer, ThemeView view)
        {
            view.ThemeId = "redstore";
            view.Body = await renderer.RenderTemplateAsync($"templates/{view.Template}.cshtml", view, "redstore");
            return view;
        }

        [Fact]
        public async Task TheShopHomeShowsEachSectionThatIsOn()
        {
            if (Renderer() is not { } renderer)
                return;

            var view = View("shop/home");
            view.Data = new Dictionary<string, object?>(Sections()) { ["categories"] = Categories(), ["title"] = "Shop" };
            var html = await Render(renderer, view);

            Assert.Contains("rs-deals", html);
            Assert.Contains("data-rs-countdown=\"2030-01-01T00:00:00Z\"", html);
            Assert.Contains("rs-category-strip", html);
            Assert.Contains("rs-newest-title", html);
            Assert.Contains("rs-best-title", html);
            Assert.DoesNotContain("rs-featured-title", html);
            Assert.Contains("is-sold-out", html);
            Assert.Contains("10% off", html);
            Assert.Contains("rs-bottom-bar", html);
            Assert.Contains("data-cart-count>3<", html);
            Assert.Contains("href=\"/shop/category/cases\"", html);
            Assert.Contains("Red &lt;Site&gt;", html);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, "<h1[ >]"));

            var off = View("shop/home", new() { ["showDeals"] = "false", ["showCategories"] = "false", ["showNewest"] = "false", ["showBestSellers"] = "false" });
            off.Data = new Dictionary<string, object?>(Sections()) { ["categories"] = Categories() };
            var plain = await Render(renderer, off);
            Assert.DoesNotContain("rs-deals", plain);
            Assert.DoesNotContain("rs-category-strip", plain);
            Assert.DoesNotContain("rs-grid", plain);
        }

        [Fact]
        public async Task EmptyShopDataRendersWithoutSections()
        {
            if (Renderer() is not { } renderer)
                return;

            var view = View("shop/home");
            view.Data = Sections(empty: true);
            var html = await Render(renderer, view);

            Assert.DoesNotContain("rs-deals", html);
            Assert.DoesNotContain("rs-grid", html);
            Assert.Contains("rs-empty", html);
            Assert.Contains("rs-browse-all", html);
        }

        [Fact]
        public async Task TheSiteHomeIsTheStoreWithoutBlogParts()
        {
            if (Renderer() is not { } renderer)
                return;

            var view = View("home", new() { ["heroImage"] = "/hero.png", ["heroLink"] = "/shop", ["showSidebar"] = "true" });
            view.Posts = new[] { new ThemePost { Id = 1, Title = "Blog post", Url = "/blog/one" } };
            view.Regions = new Dictionary<string, string> { ["sidebar"] = "<p>Widget</p>" };
            var store = await Render(renderer, view);

            Assert.Contains("rs-deals", store);
            Assert.Contains("<a href=\"/shop\"><img src=\"/hero.png\"", store);
            Assert.Contains("action=\"/shop/search\"", store);
            Assert.DoesNotContain("Blog post", store);
            Assert.DoesNotContain("site-sidebar", store);
            Assert.DoesNotContain("href=\"/rss.xml\"", store);
        }
    }
}
