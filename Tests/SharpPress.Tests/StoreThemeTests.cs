using System.Text.RegularExpressions;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class StoreThemeTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private static string? Source(string name)
        {
            var path = Path.Combine(Path.GetDirectoryName(LocalizationTests.RepositoryRoot())!, "SharpPress_Plugins", "Themes", name, "theme");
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

        private static async Task<ThemeRenderer?> RendererAsync(string folder, string id)
        {
            var source = Source(folder);
            if (source == null)
                return null;

            var root = Directory.CreateTempSubdirectory().FullName;
            Copy(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "Themes", "default"), Path.Combine(root, "default"));
            Copy(source, Path.Combine(root, id));
            var themes = new ThemeManager(root, new System.Version(9, 0, 0));
            Assert.Empty(themes.ProblemsFor(id));
            themes.Activate(id);
            await Task.CompletedTask;
            return new ThemeRenderer(themes, Log);
        }

        private static ThemePost Post(int id, bool image = true, string category = "news") => new()
        {
            Id = id,
            Title = "Story " + id,
            Url = "/blog/s" + id,
            Excerpt = "Excerpt " + id,
            Author = "Writer",
            Image = image ? "/media/" + id + ".jpg" : string.Empty,
            PublishedAt = new DateTime(2026, 1, id),
            Categories = new[] { new ThemeLink(category == "news" ? "News" : "Work", "/category/" + category) }
        };

        private static ThemeView View(Dictionary<string, string> settings, int posts = 12, int page = 1) => new()
        {
            Template = "home",
            Site = new ThemeSite { Name = "Site", Description = "About", Url = "https://site.test" },
            Posts = Enumerable.Range(1, posts).Select(id => Post(id, id % 3 != 0)).ToList(),
            Pager = new ThemePager(page, 12, 30, "/"),
            Settings = settings,
            PostsInCategory = (slug, count) => slug is "news" or "work" ? Enumerable.Range(1, count).Select(id => Post(id, true, slug)).ToList() : Array.Empty<ThemePost>()
        };

        [Fact]
        public async Task HeadlineHomeRendersTheLeadSectionsAndRiver()
        {
            var renderer = await RendererAsync("Headline", "headline");
            if (renderer == null)
                return;

            var full = await renderer.RenderPageAsync(View(new() { ["leadOn"] = "true", ["sectionCategories"] = "news,missing", ["briefCount"] = "4" }), "headline");
            Assert.Contains("headline-lead", full);
            Assert.Equal(3, Regex.Matches(full, "class=\"headline-story\"").Count);
            Assert.Equal(4, Regex.Matches(full, "<li>\\s*<time").Count);
            Assert.Single(Regex.Matches(full, "class=\"headline-section\""));
            Assert.Contains("headline-river", full);
            Assert.Contains("rel=\"next\"", full);
            Assert.Single(Regex.Matches(full, "<h1[ >]"));

            var plain = await renderer.RenderPageAsync(View(new() { ["leadOn"] = "false" }), "headline");
            Assert.DoesNotContain("headline-lead", plain);
            Assert.DoesNotContain("headline-section\"", plain);
            Assert.Equal(12, Regex.Matches(plain, "class=\"headline-row\"").Count);

            var empty = await renderer.RenderPageAsync(View(new(), 0), "headline");
            Assert.Contains("empty-state", empty);

            var later = await renderer.RenderPageAsync(View(new() { ["leadOn"] = "true", ["sectionCategories"] = "news" }, 12, 2), "headline");
            Assert.DoesNotContain("headline-lead", later);
            Assert.DoesNotContain("headline-section\"", later);
        }

        [Fact]
        public async Task StudioHomeRendersTheIntroWorkAndServices()
        {
            var renderer = await RendererAsync("Studio", "studio");
            if (renderer == null)
                return;

            var full = await renderer.RenderPageAsync(View(new() { ["introTitle"] = "Hi <there>", ["available"] = "true", ["workCategories"] = "work", ["services"] = "Branding\n\nWeb design\n", ["showJournal"] = "true", ["contactUrl"] = "/contact" }), "studio");
            Assert.Contains("Hi &lt;there&gt;", full);
            Assert.Contains("studio-status", full);
            Assert.Equal(12, Regex.Matches(full, "class=\"studio-project[ \"]").Count);
            Assert.Equal(2, Regex.Matches(full, "<li dir=\"auto\">").Count);
            Assert.Contains("studio-cta", full);
            Assert.Single(Regex.Matches(full, "<h1[ >]"));

            var noCategories = await renderer.RenderPageAsync(View(new() { ["available"] = "false", ["contactOn"] = "false" }), "studio");
            Assert.DoesNotContain("studio-status", noCategories);
            Assert.DoesNotContain("studio-cta", noCategories);
            Assert.Equal(8, Regex.Matches(noCategories, "class=\"studio-project[ \"]").Count);
            Assert.DoesNotContain("studio-journal", noCategories);

            var later = await renderer.RenderPageAsync(View(new() { ["workCategories"] = "work" }, 12, 2), "studio");
            Assert.DoesNotContain("studio-intro", later);
            Assert.Contains("studio-journal", later);
            Assert.Contains("rel=\"prev\"", later);
        }
    }
}
