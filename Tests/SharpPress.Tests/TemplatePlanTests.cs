using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;
using Xunit;

namespace SharpPress.Tests
{
    public class TemplatePlanTests
    {
        private const string Json = """
        {
          "Id": "shop", "Name": "Shop", "Labels": [ "shop" ], "Languages": [ "fa", "en" ],
          "Theme": { "Id": "redstore", "SkipSetup": true, "Settings": { "logo": "media:logo" } },
          "Plugins": [ { "Name": "DigiShop", "SkipSetup": true, "Content": { "products": [] } }, { "Name": "HookIt" } ],
          "Site": { "Name": "My store", "Tagline": " ", "EnabledLanguages": [ "fa", "en" ], "PostsPerPage": 12, "HomePage": "/shop" },
          "Media": [ { "Name": "logo", "Url": "https://store.test/logo.png", "Sha256": "AB" }, { "Name": "hero", "Url": "https://store.test/hero.jpg", "Sha256": "CD" } ],
          "Categories": [ { "Name": "News" }, { "Name": "Local news", "Parent": "news" } ],
          "Tags": [ { "Name": "Tips" } ],
          "Pages": [ { "Title": "About", "Content": "<img src=\"media:hero\">" } ],
          "Posts": [ { "Title": "Hello world", "Categories": [ "News" ], "Tags": [ "tips" ], "Image": "media:hero", "Featured": true } ],
          "Menus": { "primary": [] },
          "Widgets": { "sidebar": [] }
        }
        """;

        private static SiteTemplate Template() => JsonSerializer.Deserialize<SiteTemplate>(Json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

        [Fact]
        public void NewFieldsAreRead()
        {
            var template = Template();

            Assert.Equal(new[] { "shop" }, template.Labels);
            Assert.True(template.Theme!.SkipSetup);
            Assert.True(template.Plugins[0].SkipSetup);
            Assert.Equal(JsonValueKind.Object, template.Plugins[0].Content!.Value.ValueKind);
            Assert.Null(template.Plugins[1].Content);
            Assert.Equal(12, template.Site!.PostsPerPage);
            Assert.Equal(PostType.BlogPost, template.Posts[0].Type);
            Assert.Equal(PostType.Page, template.Pages[0].Type);
            Assert.True(template.Posts[0].Featured);
        }

        [Fact]
        public void AFreshSiteGetsEverything()
        {
            var plan = TemplatePlan.Build(Template(), new TemplateSiteFacts());

            Assert.Empty(plan.Problems);
            Assert.Equal("redstore", plan.Theme);
            Assert.True(plan.InstallTheme);
            Assert.Equal(new[] { "DigiShop", "HookIt" }, plan.InstallPlugins);
            Assert.Equal(new[] { "DigiShop" }, plan.PluginContent);
            Assert.Equal(new[] { "name", "languages", "postsPerPage", "homePage" }, plan.SiteChanges.Select(change => change.Field));
            Assert.Equal("fa, en", plan.SiteChanges[1].Value);
            Assert.Equal(new[] { "logo", "hero" }, plan.AddMedia);
            Assert.Equal(new[] { "news", "local-news" }, plan.AddCategories);
            Assert.Equal(new[] { "tips" }, plan.AddTags);
            Assert.Equal(new[] { "about" }, plan.AddPages);
            Assert.Equal(new[] { "hello-world" }, plan.AddPosts);
            Assert.Equal(new[] { "primary" }, plan.ReplaceMenus);
            Assert.Equal(new[] { "sidebar" }, plan.ReplaceWidgetAreas);
            Assert.Empty(plan.KeepExisting);
            Assert.False(plan.ChangesNothing);
        }

        [Fact]
        public void ApplyingAgainKeepsWhatExists()
        {
            var facts = new TemplateSiteFacts
            {
                ThemeInstalled = id => id == "redstore",
                PluginInstalled = name => true,
                ContentSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "about", "hello-world" },
                CategorySlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "news", "local-news" },
                TagSlugs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tips" },
                MediaNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "logo", "hero" }
            };

            var plan = TemplatePlan.Build(Template(), facts);

            Assert.Empty(plan.Problems);
            Assert.False(plan.InstallTheme);
            Assert.Empty(plan.InstallPlugins);
            Assert.Empty(plan.AddMedia);
            Assert.Empty(plan.AddCategories);
            Assert.Empty(plan.AddTags);
            Assert.Empty(plan.AddPages);
            Assert.Empty(plan.AddPosts);
            Assert.Equal(new[] { "media:logo", "media:hero", "category:news", "category:local-news", "tag:tips", "content:about", "content:hello-world" }, plan.KeepExisting);
        }

        [Fact]
        public void ProblemsAreNamed()
        {
            var template = new SiteTemplate
            {
                Id = "bad",
                Name = "Bad",
                Site = new TemplateSite { HomePage = "welcome", PostsPerPage = 0 },
                Media =
                {
                    new TemplateMedia { Name = "a", Url = "http://store.test/a.jpg", Sha256 = "AB" },
                    new TemplateMedia { Name = "a", Url = "https://store.test/a.jpg", Sha256 = "AB" },
                    new TemplateMedia { Name = "b", Url = "https://store.test/b.jpg" },
                    new TemplateMedia { Name = "c", Url = "https://store.test/c.svg", Sha256 = "AB" }
                },
                Categories = { new TemplateTerm { Name = "News" }, new TemplateTerm { Slug = "news" }, new TemplateTerm { Name = "Child", Parent = "Ghost" } },
                Tags = { new TemplateTerm() },
                Pages = { new TemplatePage { Title = "About", Content = "media:missing" }, new TemplatePage { Title = "About" }, new TemplatePage { Title = " " } },
                Posts = { new TemplatePost { Title = "Post", Categories = { "Nowhere" } } }
            };

            var plan = TemplatePlan.Build(template, new TemplateSiteFacts());

            Assert.Equal(new[]
            {
                "core.admin.templates.mediaUnsafe",
                "core.admin.templates.mediaDuplicate",
                "core.admin.templates.mediaUnsafe",
                "core.admin.templates.mediaType",
                "core.admin.templates.mediaMissing",
                "core.admin.templates.duplicate",
                "core.admin.templates.duplicate",
                "core.admin.templates.categoryMissing",
                "core.admin.templates.categoryMissing",
                "core.admin.templates.duplicate",
                "core.admin.templates.homeMissing",
                "core.admin.templates.perPageRange"
            }, plan.Problems.Select(problem => problem.Key));
            Assert.Equal(new[] { "about" }, plan.AddPages);
            Assert.Equal(new[] { "news", "child" }, plan.AddCategories);
            Assert.Empty(plan.AddMedia);
        }

        [Fact]
        public void HomePageMayBePostsAPluginRouteOrAnExistingPage()
        {
            foreach (var home in new[] { "posts", "/shop", "welcome" })
            {
                var plan = TemplatePlan.Build(new SiteTemplate { Site = new TemplateSite { HomePage = home } }, new TemplateSiteFacts { ContentSlugs = new HashSet<string> { "welcome" } });
                Assert.Empty(plan.Problems);
            }

            Assert.True(TemplatePlan.Build(new SiteTemplate(), new TemplateSiteFacts()).ChangesNothing);
        }

        [Fact]
        public async Task FactsComeFromTheSite()
        {
            var root = Directory.CreateTempSubdirectory("sharppress-themes-");
            try
            {
                var (posts, _) = Fake<IPostService>.Create(new() { ["GetAllPostsAsync"] = _ => Task.FromResult(new List<Post> { new() { Slug = "about" }, new() { Slug = "" } }) });
                var (taxonomy, _) = Fake<ITaxonomyService>.Create(new()
                {
                    ["GetAllCategoriesAsync"] = _ => Task.FromResult(new List<Category> { new() { Slug = "news" } }),
                    ["GetAllTagsAsync"] = _ => Task.FromResult(new List<Tag> { new() { Slug = "tips" } })
                });
                var services = new ServiceCollection()
                    .AddSingleton(new ThemeManager(root.FullName, new System.Version(9, 0, 0)))
                    .AddScoped(_ => posts)
                    .AddScoped(_ => taxonomy)
                    .BuildServiceProvider();
                var store = new TemplateStore(new HttpClient(), services, new System.Version(9, 0, 0), "https://store.test/templates.json");

                var facts = await store.FactsAsync();
                Assert.Equal(new[] { "about" }, facts.ContentSlugs);
                Assert.Contains("NEWS", facts.CategorySlugs);
                Assert.Contains("tips", facts.TagSlugs);
                Assert.False(facts.ThemeInstalled("redstore"));
                Assert.False(facts.PluginInstalled("DigiShop"));

                var plan = await store.PlanAsync(new SiteTemplate { Pages = { new TemplatePage { Title = "About" } }, Categories = { new TemplateTerm { Name = "News" } } });
                Assert.Empty(plan.AddPages);
                Assert.Empty(plan.AddCategories);
            }
            finally
            {
                root.Delete(true);
            }
        }

        [Fact]
        public void SlugsAndMediaReferences()
        {
            Assert.Equal("hello-world", TemplatePlan.Slug("  Hello, World! "));
            Assert.Equal("درباره-ما", TemplatePlan.Slug("درباره ما"));
            Assert.Equal(180, TemplatePlan.Slug(new string('a', 200)).Length);
            Assert.Equal("custom", TemplatePlan.SlugOf(new TemplatePage { Title = "About", Slug = "Custom" }));
            Assert.Equal(new[] { "a.jpg", "b" }, TemplatePlan.MediaReferences("<img src=\"media:a.jpg\"> media:b media:"));
            Assert.Empty(TemplatePlan.MediaReferences((string?)null));
        }
    }
}
