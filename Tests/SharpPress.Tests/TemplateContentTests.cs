using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.Themes;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class TemplateContentTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private readonly string _root = Directory.CreateTempSubdirectory("sharppress-template-content-").FullName;
        private readonly List<Post> _posts = new();
        private readonly List<Category> _categories = new() { new Category { Id = 1, Name = "Old", Slug = "old" } };
        private readonly List<Tag> _tags = new() { new Tag { Id = 1, Name = "Kept", Slug = "kept" } };
        private readonly Dictionary<int, List<int>> _postCategories = new();
        private readonly Dictionary<int, List<int>> _postTags = new();
        private readonly Dictionary<(int, string), string?> _meta = new();

        public void Dispose() => Directory.Delete(_root, true);

        private TemplateStore Store(bool withTaxonomy = true)
        {
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetPostBySlugAsync"] = args => Task.FromResult(_posts.FirstOrDefault(post => post.Slug == (string)args[0]!)),
                ["CreatePostAsync"] = args => { var post = (Post)args[0]!; post.Id = _posts.Count + 1; _posts.Add(post); return Task.FromResult(post); },
                ["SetPostCategoriesAsync"] = args => { _postCategories[(int)args[0]!] = (List<int>)args[1]!; return Task.CompletedTask; },
                ["SetPostTagsAsync"] = args => { _postTags[(int)args[0]!] = (List<int>)args[1]!; return Task.CompletedTask; }
            });
            var (taxonomy, _) = Fake<ITaxonomyService>.Create(new()
            {
                ["GetAllCategoriesAsync"] = _ => Task.FromResult(_categories.ToList()),
                ["CreateCategoryAsync"] = args => { var category = (Category)args[0]!; category.Id = _categories.Count + 1; _categories.Add(category); return Task.FromResult(category); },
                ["GetAllTagsAsync"] = _ => Task.FromResult(_tags.ToList()),
                ["CreateTagAsync"] = args => { var tag = (Tag)args[0]!; tag.Id = _tags.Count + 1; _tags.Add(tag); return Task.FromResult(tag); },
                ["GetOrCreateTagByNameAsync"] = args =>
                {
                    var name = (string)args[0]!;
                    var tag = new Tag { Id = _tags.Count + 1, Name = name, Slug = TemplatePlan.Slug(name) };
                    _tags.Add(tag);
                    return Task.FromResult(tag);
                }
            });
            var (meta, _) = Fake<IPostMetaService>.Create(new() { ["SetAsync"] = args => { _meta[((int)args[0]!, (string)args[1]!)] = (string?)args[2]; return Task.CompletedTask; } });

            var themes = new ThemeManager(Path.Combine(_root, "themes"), new System.Version(9, 0, 0));
            var services = new ServiceCollection()
                .AddSingleton(themes)
                .AddSingleton(new SetupQueue(new PluginSettingsStore(Fake<IEventBus>.Create().Instance, Log), themes, Path.Combine(_root, "queue.json")))
                .AddSingleton(new MenuStore(themes))
                .AddSingleton(new WidgetStore(themes, new WidgetRegistry()))
                .AddSingleton(new PluginTemplateRegistry())
                .AddScoped(_ => posts)
                .AddScoped(_ => meta);
            if (withTaxonomy)
                services.AddScoped(_ => taxonomy);
            return new TemplateStore(new HttpClient(), services.BuildServiceProvider(), new System.Version(9, 0, 0), "https://store.test/templates.json");
        }

        private static SiteTemplate Template() => new()
        {
            Id = "blog",
            Name = "Blog",
            Categories =
            {
                new TemplateTerm { Name = "Local news", Parent = "News", Description = "Around town" },
                new TemplateTerm { Name = "News" },
                new TemplateTerm { Name = "Old" },
                new TemplateTerm { Name = " " }
            },
            Tags = { new TemplateTerm { Name = "Tips" }, new TemplateTerm { Name = "Kept" }, new TemplateTerm() },
            Pages = { new TemplatePage { Title = "About", Content = "<p>Us</p>" }, new TemplatePage { Title = "  " } },
            Posts =
            {
                new TemplatePost { Title = "First post", Categories = { "Local news", "Old", "Nowhere" }, Tags = { "tips", "Fresh idea", " " }, Image = "/media/a.png", Featured = true },
                new TemplatePost { Title = "Second post", Slug = "second", Tags = { "Fresh idea" } },
                new TemplatePost { Title = "About" }
            }
        };

        [Fact]
        public async Task CategoriesTagsAndPostsAreCreatedOnce()
        {
            var store = Store();
            var result = new TemplateApplyResult();
            await store.ApplyAsync(Template(), "admin", result);

            Assert.Equal("core.admin.templates.categoryMissing", Assert.Single(result.Errors).Key);

            Assert.Equal(new[] { "old", "news", "local-news" }, _categories.Select(category => category.Slug));
            var local = _categories.Single(category => category.Slug == "local-news");
            Assert.Equal(_categories.Single(category => category.Slug == "news").Id, local.ParentId);
            Assert.Equal("Around town", local.Description);
            Assert.Equal(new[] { "kept", "tips", "fresh-idea" }, _tags.Select(tag => tag.Slug));

            Assert.Equal(new[] { "about", "first-post", "second" }, _posts.Select(post => post.Slug));
            var about = _posts[0];
            Assert.Equal(PostType.Page, about.Type);
            Assert.Equal(PostStatus.Published, about.Status);
            Assert.Equal("admin", about.AuthorUsername);

            var first = _posts[1];
            Assert.Equal(PostType.BlogPost, first.Type);
            Assert.Equal("/media/a.png", first.FeaturedImage);
            Assert.True(first.PublishedAt > _posts[2].PublishedAt);
            Assert.Equal(new[] { local.Id, 1 }, _postCategories[first.Id]);
            Assert.Equal(new[] { 2, 3 }, _postTags[first.Id]);
            Assert.Equal("true", _meta[(first.Id, TemplateStore.FeaturedMetaKey)]);
            Assert.Equal(new[] { 3 }, _postTags[_posts[2].Id]);
            Assert.False(_postCategories.ContainsKey(_posts[2].Id));
            Assert.False(_meta.ContainsKey((_posts[2].Id, TemplateStore.FeaturedMetaKey)));

            var again = new TemplateApplyResult();
            await store.ApplyAsync(Template(), "admin", again);
            Assert.Equal(3, _posts.Count);
            Assert.Equal(3, _categories.Count);
            Assert.Equal(3, _tags.Count);
        }

        [Fact]
        public async Task ParentsThatNeverArriveDoNotStopTheRest()
        {
            var store = Store();
            await store.ApplyAsync(new SiteTemplate { Categories = { new TemplateTerm { Name = "A", Parent = "b" }, new TemplateTerm { Name = "B", Parent = "a" } } }, "admin", new TemplateApplyResult());
            Assert.Equal(new[] { "old", "a", "b" }, _categories.Select(category => category.Slug));
            Assert.Equal(0, _categories[1].ParentId);
            Assert.Equal(_categories[1].Id, _categories[2].ParentId);
        }

        [Fact]
        public async Task PostsStillArriveWithoutTaxonomy()
        {
            var store = Store(withTaxonomy: false);
            var result = new TemplateApplyResult();
            await store.ApplyAsync(new SiteTemplate { Posts = { new TemplatePost { Title = "Hello", Categories = { "News" }, Tags = { "Tips" } } } }, "admin", result);
            Assert.Equal("hello", Assert.Single(_posts).Slug);
            Assert.Equal("core.admin.templates.categoryMissing", Assert.Single(result.Errors).Key);
            Assert.Empty(_postTags);
            await store.ApplyAsync(new SiteTemplate(), "admin", new TemplateApplyResult());
            Assert.Single(_posts);
        }
    }
}
