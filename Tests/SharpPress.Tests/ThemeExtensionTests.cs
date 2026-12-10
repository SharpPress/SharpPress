using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Localization;
using SharpPress.Services.Themes;
using SharpPress.Themes;

namespace SharpPress.Tests
{
    public class ThemeExtensionTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));
        private static readonly System.Version Host = new(9, 0, 0);

        private static ThemePages Pages(ThemeManager themes) => new(themes, new ThemeSettingsStore(themes), new ThemeRenderer(themes, Log), new FilterPipeline(Log),
            new ServerConfig { SetupStep = 4 }, new ThemePreviewStore(), new MenuStore(themes), new WidgetStore(themes, new WidgetRegistry()), Log,
            new TranslationRegistry(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "lang")));

        private static PostIndex Index()
        {
            var posts = Enumerable.Range(1, 5).Select(id => new Post { Id = id, Title = "Post " + id, Slug = "p" + id, Status = PostStatus.Published, PublishedAt = new DateTime(2026, 1, id) }).ToList();
            return new PostIndex(posts, new[] { new Category { Id = 1, Name = "Garden", Slug = "garden" } }, Array.Empty<Tag>(),
                posts.Take(4).Select(post => new PostCategory { PostId = post.Id, CategoryId = 1 }), Array.Empty<PostTag>());
        }

        [Theory]
        [InlineData("assets/extra.css", true)]
        [InlineData("assets/css/extra.css", true)]
        [InlineData("extra.css", false)]
        [InlineData("assets/../secret.css", false)]
        [InlineData("assets\\extra.css", false)]
        [InlineData("assets/extra.js", false)]
        [InlineData(null, false)]
        public void StylePathsStayInsideAssets(string? path, bool expected) => Assert.Equal(expected, ThemeManifestReader.IsValidStylePath(path));

        [Fact]
        public void ManifestsWithBadStylesAreRejected()
        {
            Assert.True(ThemeManifestReader.Parse("""{ "id": "x", "name": "x", "version": "1.0.0", "styles": [ "assets/x.css" ] }""", Host).IsValid);
            Assert.False(ThemeManifestReader.Parse("""{ "id": "x", "name": "x", "version": "1.0.0", "styles": [ "../x.css" ] }""", Host).IsValid);
            Assert.True(ThemeManifestReader.Parse("""{ "id": "x", "name": "x", "version": "1.0.0", "settings": [ { "key": "picks", "type": "categories" } ] }""", Host).IsValid);
        }

        [Fact]
        public async Task ChildStylesheetsFollowTheParentOnEveryLayout()
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            CopyDirectory(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "Themes", "default"), Path.Combine(root, "default"));
            Directory.CreateDirectory(Path.Combine(root, "child", "assets"));
            File.WriteAllText(Path.Combine(root, "child", "theme.json"), """{ "id": "child", "name": "Child", "version": "1.2.0", "parent": "default", "styles": [ "assets/child.css" ] }""");
            File.WriteAllText(Path.Combine(root, "child", "assets", "child.css"), "body{}");
            var themes = new ThemeManager(root, new System.Version(9, 0, 0));
            themes.Activate("child");
            var pages = Pages(themes);

            var url = $"/theme-assets/child/assets/child.css?v={AssetFingerprint.OfFile(Path.Combine(root, "child", "assets", "child.css"))}";
            Assert.Equal(new[] { url }, pages.Stylesheets("child"));
            Assert.Empty(pages.Stylesheets("default"));

            var renderer = new ThemeRenderer(themes, Log);
            foreach (var layout in new[] { "default", "full-width" })
            {
                var html = await renderer.RenderPageAsync(new ThemeView { Layout = layout, Stylesheets = pages.Stylesheets("child") }, "child");
                Assert.Contains($"href=\"{url}\"", html);
            }

            Directory.Delete(root, true);
        }

        [Fact]
        public void StylesheetUrlChangesWhenTheFileChanges()
        {
            var root = Directory.CreateTempSubdirectory().FullName;
            Directory.CreateDirectory(Path.Combine(root, "default"));
            File.WriteAllText(Path.Combine(root, "default", "theme.json"), """{ "id": "default", "name": "d", "version": "1.0.0" }""");
            Directory.CreateDirectory(Path.Combine(root, "child", "assets"));
            File.WriteAllText(Path.Combine(root, "child", "theme.json"), """{ "id": "child", "name": "Child", "version": "1.2.0", "parent": "default", "styles": [ "assets/child.css" ] }""");
            var style = Path.Combine(root, "child", "assets", "child.css");
            File.WriteAllText(style, "body{}");
            var themes = new ThemeManager(root, new System.Version(9, 0, 0));
            themes.Activate("child");
            var pages = Pages(themes);

            var before = pages.Stylesheets("child").Single();
            File.WriteAllText(style, "body{color:red}");
            var after = pages.Stylesheets("child").Single();
            Assert.NotEqual(before, after);

            File.WriteAllText(style, "body{}");
            Assert.Equal(before, pages.Stylesheets("child").Single());

            Directory.Delete(root, true);
        }

        private static void CopyDirectory(string source, string target)
        {
            foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(directory.Replace(source, target));
            Directory.CreateDirectory(target);
            foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
                File.Copy(file, file.Replace(source, target));
        }

        [Theory]
        [InlineData("garden, Travel ,garden", "garden,travel")]
        [InlineData("", "")]
        [InlineData(",,", "")]
        [InlineData("باغ", "باغ")]
        public void CategoryListsNormalize(string raw, string expected)
            => Assert.Equal(expected, ThemeSettingsStore.Normalize(new ThemeSetting { Key = "c", Type = ThemeSettingTypes.Categories }, raw));

        [Theory]
        [InlineData("bad slug")]
        [InlineData("a;b")]
        [InlineData("a,b,c,d,e,f,g,h,i,j,k,l,m")]
        public void BadCategoryListsAreRejected(string raw)
            => Assert.Null(ThemeSettingsStore.Normalize(new ThemeSetting { Key = "c", Type = ThemeSettingTypes.Categories }, raw));

        [Fact]
        public void CategoryListsAreNotCss()
        {
            var css = ThemeSettingsStore.BuildCss(new[] { new ThemeSetting { Key = "c", Type = ThemeSettingTypes.Categories, CssVar = "--c" } }, new Dictionary<string, string> { ["c"] = "a,b" });
            Assert.DoesNotContain("--c", css);
        }

        [Fact]
        public void PostsInReturnsTheLatestOfACategory()
        {
            var index = Index();
            var view = new ThemeView
            {
                PostsInCategory = ThemePages.CategoryPosts(index, post => new ThemePost { Id = post.Id, Title = post.Title }),
                Settings = new Dictionary<string, string> { ["sections"] = "garden, other" }
            };

            Assert.Equal(new[] { 4, 3 }, view.PostsIn("garden", 2).Select(post => post.Id));
            Assert.Empty(view.PostsIn("missing", 3));
            Assert.Empty(view.PostsIn("", 3));
            Assert.Empty(view.PostsIn("garden", 0));
            Assert.Empty(new ThemeView().PostsIn("garden", 3));
            Assert.Equal(new[] { "garden", "other" }, view.List("sections"));
            Assert.Empty(view.List("none"));
        }

        [Fact]
        public async Task RenderingAttachesCategoryPosts()
        {
            var themes = new ThemeManager();
            var pages = Pages(themes);
            var services = new ServiceCollection().AddSingleton(new PostQueries(() => Task.FromResult(Index()), () => DateTime.UtcNow)).BuildServiceProvider();
            var view = new ThemeView();

            await pages.AttachPostsAsync(view, services);
            Assert.Equal(3, view.PostsIn("garden", 3).Count);

            var empty = new ThemeView();
            await pages.AttachPostsAsync(empty, new ServiceCollection().BuildServiceProvider());
            await pages.AttachPostsAsync(empty, null);
            Assert.Empty(empty.PostsIn("garden", 3));
        }
    }
}
