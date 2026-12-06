using SharpPress.Pages.Admin;
using SharpPress.Services.Themes;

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
                new MenuRow("Home", "/", false),
                new MenuRow("About", "/page/about", false),
                new MenuRow("Team", "/page/team", true),
                new MenuRow("", "", false),
                new MenuRow("Mail", "mailto:hi@example.test", false)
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

            Assert.NotEmpty(store.Save("primary", new[] { new MenuRow("Bad", "javascript:alert(1)", false) }));
            Assert.NotEmpty(store.Save("primary", new[] { new MenuRow("Bad", "//evil.example", false) }));
            Assert.NotEmpty(store.Save("primary", new[] { new MenuRow("", "/about", false) }));
            Assert.NotEmpty(store.Save("primary", Enumerable.Range(0, MenuStore.MaxItems + 1).Select(i => new MenuRow("x", "/", false)).ToList()));
            Assert.Empty(store.Get("primary"));
        }

        [Fact]
        public void ViewMarksTheCurrentPage()
        {
            var store = new MenuStore(_themes);
            store.Save("primary", new[] { new MenuRow("About", "/page/about/", false), new MenuRow("Blog", "/blog", false) });

            var menu = store.ForView(null, "/page/about")["primary"];

            Assert.True(menu[0].IsCurrent);
            Assert.False(menu[1].IsCurrent);
            Assert.Empty(store.ForView(null, "/")["footer"]);
        }
    }
}
