using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class WidgetTests : IDisposable
    {
        private readonly string _root;
        private readonly ThemeManager _themes;
        private readonly WidgetRegistry _registry = new();

        public WidgetTests()
        {
            _root = Directory.CreateTempSubdirectory().FullName;
            Directory.CreateDirectory(Path.Combine(_root, "default"));
            File.WriteAllText(Path.Combine(_root, "default", "theme.json"), """{ "id": "default", "name": "d", "version": "1.0.0", "regions": ["sidebar", "footer"] }""");
            _themes = new ThemeManager(_root, new System.Version(9, 0, 0));
        }

        public void Dispose() => Directory.Delete(_root, true);

        private sealed class NoServices : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }

        [Fact]
        public async Task WidgetsAddUpdateMoveRemoveAndRender()
        {
            var store = new WidgetStore(_themes, _registry);

            Assert.Null(store.Add("sidebar", "text"));
            Assert.Null(store.Add("sidebar", "image"));
            Assert.NotNull(store.Add("sidebar", "unknown"));

            var widgets = store.Get("sidebar");
            Assert.Null(store.Update("sidebar", widgets[0].Id, "About", new Dictionary<string, string> { ["text"] = "Hello <b>world</b>\n\nSecond" }));
            Assert.NotNull(store.Update("sidebar", widgets[1].Id, "Logo", new Dictionary<string, string> { ["src"] = "javascript:alert(1)" }));
            Assert.Null(store.Update("sidebar", widgets[1].Id, "Logo", new Dictionary<string, string> { ["src"] = "/logo.png", ["alt"] = "Logo" }));
            Assert.Null(store.Move("sidebar", widgets[1].Id, -1));

            var reloaded = new WidgetStore(_themes, _registry);
            Assert.Equal(new[] { "Logo", "About" }, reloaded.Get("sidebar").Select(widget => widget.Title));

            var html = (await reloaded.RenderAsync(new ThemeView(), new NoServices()))["sidebar"];
            Assert.Contains("<p>Hello &lt;b&gt;world&lt;/b&gt;</p><p>Second</p>", html);
            Assert.True(html.IndexOf("logo.png", StringComparison.Ordinal) < html.IndexOf("Hello", StringComparison.Ordinal));

            Assert.Null(reloaded.Remove("sidebar", widgets[0].Id));
            Assert.Single(reloaded.Get("sidebar"));
            Assert.Equal(new[] { "sidebar", "footer" }, reloaded.Regions());
        }

        [Fact]
        public async Task FailingAndEmptyWidgetsAreSkipped()
        {
            using var broken = _registry.Register(new WidgetType { Id = "boom", Name = "Boom", Render = _ => throw new InvalidOperationException("nope") });
            var store = new WidgetStore(_themes, _registry);
            store.Add("footer", "boom");
            store.Add("footer", "text");
            var errors = new List<string>();

            var html = (await store.RenderAsync(new ThemeView(), new NoServices(), errors.Add))["footer"];

            Assert.Equal(string.Empty, html);
            Assert.Single(errors);
            Assert.Throws<InvalidOperationException>(() => _registry.Register(new WidgetType { Id = "text", Name = "x", Render = _ => Task.FromResult("") }));
        }

        [Fact]
        public void PluginWidgetTypesUnregisterOnDispose()
        {
            var registration = _registry.Register(new WidgetType { Id = "plugin-widget", Name = "Plugin", Owner = "sample", Render = _ => Task.FromResult("x") });
            Assert.NotNull(_registry.Find("plugin-widget"));

            registration.Dispose();

            Assert.Null(_registry.Find("plugin-widget"));
        }

        [Fact]
        public async Task MenuWidgetListsTheChosenMenu()
        {
            var view = new ThemeView
            {
                Menus = new Dictionary<string, IReadOnlyList<ThemeMenuItem>> { ["footer"] = new[] { new ThemeMenuItem { Label = "A&B", Url = "/a" } } }
            };
            var type = _registry.Find("menu")!;

            var html = await type.Render(new WidgetRenderContext { View = view, Settings = new Dictionary<string, string> { ["location"] = "footer" }, Services = new NoServices() });

            Assert.Contains("A&amp;B", html);
        }
    }
}
