using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Primitives;
using SharpPress.Models;
using SharpPress.Pages.Admin;
using SharpPress.Services;
using SharpPress.Services.Themes;
using static SharpPress.Tests.PageHarness;

namespace SharpPress.Tests
{
    public class MenuTests : IDisposable
    {
        private readonly string _root;
        private readonly ThemeManager _themes;

        public MenuTests()
        {
            _root = Directory.CreateTempSubdirectory().FullName;
            Directory.CreateDirectory(Path.Combine(_root, "default"));
            File.WriteAllText(Path.Combine(_root, "default", "theme.json"), """{ "id": "default", "name": "d", "version": "1.0.0", "menus": ["primary", "footer"] }""");
            _themes = new ThemeManager(_root, new System.Version(9, 0, 0));
        }

        public void Dispose() => Directory.Delete(_root, true);

        [Fact]
        public void RowsBecomeNestedItemsAndPersist()
        {
            var store = new MenuStore(_themes);
            var errors = store.Save("primary", new[]
            {
                new MenuRow("Home", "/", 0),
                new MenuRow("About", "/page/about", 0),
                new MenuRow("Team", "/page/team", 1),
                new MenuRow("", "", 0),
                new MenuRow("Mail", "mailto:hi@example.test", 0)
            });

            Assert.Empty(errors);

            var items = new MenuStore(_themes).Get("primary");
            Assert.Equal(new[] { "Home", "About", "Mail" }, items.Select(item => item.Label));
            Assert.Equal("Team", items[1].Children.Single().Label);
            Assert.Equal(4, MenusModel.Flatten(items).Count);
            Assert.Equal(new[] { "primary", "footer" }, store.Locations());
        }

        [Fact]
        public void UnsafeOrIncompleteLinksAreRejected()
        {
            var store = new MenuStore(_themes);

            Assert.NotEmpty(store.Save("primary", new[] { new MenuRow("Bad", "javascript:alert(1)", 0) }));
            Assert.NotEmpty(store.Save("primary", new[] { new MenuRow("Bad", "//evil.example", 0) }));
            Assert.NotEmpty(store.Save("primary", new[] { new MenuRow("", "/about", 0) }));
            Assert.NotEmpty(store.Save("primary", Enumerable.Range(0, MenuStore.MaxItems + 1).Select(i => new MenuRow("x", "/", 0)).ToList()));
            Assert.Empty(store.Get("primary"));
        }

        [Fact]
        public void ViewMarksTheCurrentPage()
        {
            var store = new MenuStore(_themes);
            store.Save("primary", new[] { new MenuRow("About", "/page/about/", 0), new MenuRow("Blog", "/blog", 0) });

            var menu = store.ForView(null, "/page/about")["primary"];

            Assert.True(menu[0].IsCurrent);
            Assert.False(menu[1].IsCurrent);
            Assert.Empty(store.ForView(null, "/")["footer"]);
        }

        [Fact]
        public void SaveBuildsThreeLevelsAndClampsDepth()
        {
            var store = new MenuStore(_themes);
            Assert.Empty(store.Save("primary", new[]
            {
                new MenuRow("A", "/a", 0),
                new MenuRow("B", "/b", 1),
                new MenuRow("C", "/c", 2),
                new MenuRow("D", "/d", 5),
                new MenuRow("E", "/e", 1),
                new MenuRow("F", "/f", 0)
            }));

            var items = store.Get("primary");
            Assert.Equal(new[] { "A", "F" }, items.Select(item => item.Label));
            Assert.Equal(new[] { "B", "E" }, items[0].Children.Select(item => item.Label));
            Assert.Equal(new[] { "C", "D" }, items[0].Children[0].Children.Select(item => item.Label));
            Assert.Empty(items[0].Children[1].Children);

            Assert.Empty(store.Save("primary", new[] { new MenuRow("Top", "/top", 2) }));
            Assert.Equal("Top", store.Get("primary").Single().Label);

            Assert.Empty(store.Save("primary", new[] { new MenuRow("A", "/a", 0), new MenuRow("B", "/b", 2) }));
            Assert.Equal("B", store.Get("primary")[0].Children.Single().Label);
        }

        [Fact]
        public void FlattenRoundTripsDepth()
        {
            var store = new MenuStore(_themes);
            var rows = new[]
            {
                new MenuRow("A", "/a", 0),
                new MenuRow("B", "/b", 1),
                new MenuRow("C", "/c", 2),
                new MenuRow("D", "/d", 2),
                new MenuRow("E", "/e", 1),
                new MenuRow("F", "/f", 0)
            };
            Assert.Empty(store.Save("primary", rows));

            var flat = MenusModel.Flatten(store.Get("primary"));
            Assert.Equal(rows.Select(row => row.Depth), flat.Select(row => row.Depth));
            Assert.Equal(rows.Select(row => row.Label), flat.Select(row => row.Label));

            Assert.Empty(store.Save("primary", flat));
            Assert.Equal(rows.Select(row => row.Depth), MenusModel.Flatten(store.Get("primary")).Select(row => row.Depth));
        }

        [Fact]
        public async Task MenusPageListsSourcesAndCounts()
        {
            var store = new MenuStore(_themes);
            Assert.Empty(store.Save("primary", new[] { new MenuRow("A", "/a", 0), new MenuRow("B", "/b", 1), new MenuRow("C", "/c", 1) }));

            var posts = Enumerable.Range(1, 55).Select(id => new Post { Id = id, Title = "Post " + id, Slug = "post-" + id, Type = PostType.BlogPost, Status = PostStatus.Published, PublishedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(id) }).ToList();
            posts.Add(new Post { Id = 90, Title = "About", Slug = "about", Type = PostType.Page, Status = PostStatus.Published });
            posts.Add(new Post { Id = 91, Title = "Zeta", Slug = "zeta", Type = PostType.Page, Status = PostStatus.Published });
            posts.Add(new Post { Id = 92, Title = "Draft", Slug = "draft", Type = PostType.Page, Status = PostStatus.Draft });
            var (postService, _) = Fake<IPostService>.Create(new() { ["GetPublishedPostsAsync"] = _ => Task.FromResult(posts.Where(post => post.Status == PostStatus.Published).ToList()) });
            var (taxonomy, _) = Fake<ITaxonomyService>.Create(new()
            {
                ["GetAllCategoriesAsync"] = _ => Task.FromResult(new List<Category> { new() { Id = 2, Name = "Zebra", Slug = "zebra" }, new() { Id = 1, Name = "Apples", Slug = "apples" } })
            });

            var page = Prepare(new MenusModel(Users(true), store, postService, taxonomy), PageHarness.Services());
            Assert.IsType<PageResult>(await page.OnGetAsync("primary"));

            Assert.Equal(3, page.ItemCounts["primary"]);
            Assert.Equal(0, page.ItemCounts["footer"]);
            Assert.Equal(new[] { "primary", "footer" }, page.Locations);
            Assert.Equal(new[] { 0, 1, 1 }, page.Rows.Select(row => row.Depth));
            Assert.Equal(new[] { "About", "Zeta" }, page.PageSources.Select(source => source.Label));
            Assert.Equal("/page/about", page.PageSources[0].Url);
            Assert.Equal(50, page.PostSources.Count);
            Assert.Equal("Post 55", page.PostSources[0].Label);
            Assert.Equal(new[] { "Apples", "Zebra" }, page.CategorySources.Select(source => source.Label));
            Assert.Equal("/category/zebra", page.CategorySources[1].Url);

            var denied = Prepare(new MenusModel(Users(false), store, postService, taxonomy), PageHarness.Services());
            Assert.IsType<RedirectToPageResult>(await denied.OnGetAsync("primary"));
        }

        [Fact]
        public async Task PostWithDepthArraysSaves()
        {
            var store = new MenuStore(_themes);
            var (postService, _) = Fake<IPostService>.Create();
            var (taxonomy, _) = Fake<ITaxonomyService>.Create();
            var form = new Dictionary<string, StringValues>
            {
                ["label"] = new[] { "A", "B", "C" },
                ["url"] = new[] { "/a", "/b", "/c" },
                ["depth"] = new[] { "0", "1", "x" }
            };

            var page = Prepare(new MenusModel(Users(true), store, postService, taxonomy), PageHarness.Services(), form);
            Assert.IsType<RedirectToPageResult>(await page.OnPostAsync("primary"));

            var items = store.Get("primary");
            Assert.Equal(new[] { "A", "C" }, items.Select(item => item.Label));
            Assert.Equal("B", items[0].Children.Single().Label);

            var denied = Prepare(new MenusModel(Users(false), store, postService, taxonomy), PageHarness.Services(), form);
            Assert.IsType<RedirectToPageResult>(await denied.OnPostAsync("primary"));
        }
    }
}
