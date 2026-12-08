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
    }
}
