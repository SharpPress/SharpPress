using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class SharedDataTests
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        [Theory]
        [InlineData("digishop.cart", true)]
        [InlineData("a-b_c.d", true)]
        [InlineData("", false)]
        [InlineData(".x", false)]
        [InlineData("x.", false)]
        [InlineData("has space", false)]
        [InlineData(null, false)]
        public void KeysAreValidated(string? key, bool expected) => Assert.Equal(expected, SharedDataRegistry.IsValidKey(key));

        [Fact]
        public async Task ProvidersRunAndAreRemoved()
        {
            var registry = new SharedDataRegistry(Log);
            var http = new DefaultHttpContext();
            var registration = registry.Register("Shop", "shop.cart", context => Task.FromResult<object?>(context == http ? 3 : 0));

            Assert.Equal(3, await registry.GetAsync(http, "SHOP.CART"));
            Assert.Contains("shop.cart", registry.Keys);
            Assert.Throws<InvalidOperationException>(() => registry.Register("Other", "shop.cart", _ => Task.FromResult<object?>(null)));
            Assert.Throws<ArgumentException>(() => registry.Register("Shop", "bad key", _ => Task.FromResult<object?>(null)));

            var replaced = registry.Register("Shop", "shop.cart", _ => Task.FromResult<object?>(5));
            registration.Dispose();
            Assert.Equal(5, await registry.GetAsync(http, "shop.cart"));
            replaced.Dispose();
            replaced.Dispose();
            Assert.Null(await registry.GetAsync(http, "shop.cart"));
        }

        [Fact]
        public async Task FailingProvidersReturnNull()
        {
            var registry = new SharedDataRegistry(Log);
            registry.Register("Shop", "boom", _ => throw new InvalidOperationException("no"));

            Assert.Null(await registry.GetAsync(new DefaultHttpContext(), "boom"));
            Assert.Null(await new SharedDataRegistry().GetAsync(new DefaultHttpContext(), "missing"));
        }

        [Fact]
        public async Task PluginPagesShareAndTrackRegistrations()
        {
            var registry = new SharedDataRegistry(Log);
            var services = new ServiceCollection().AddSingleton(registry).BuildServiceProvider();
            var tracked = new List<IDisposable>();
            var pages = new PluginPages(services, "Shop", tracked.Add);

            pages.Share("shop.count", _ => Task.FromResult<object?>(7));

            Assert.Single(tracked);
            Assert.Equal(7, await registry.GetAsync(new DefaultHttpContext(), "shop.count"));
            tracked[0].Dispose();
            Assert.Null(await registry.GetAsync(new DefaultHttpContext(), "shop.count"));
            new PluginPages(services).Share("shop.other", _ => Task.FromResult<object?>(1));
        }

        [Fact]
        public async Task ViewsLoadEachKeyOncePerRequest()
        {
            var calls = 0;
            var registry = new SharedDataRegistry(Log);
            registry.Register("Shop", "shop.data", _ =>
            {
                calls++;
                return Task.FromResult<object?>(new Dictionary<string, object?>
                {
                    ["count"] = 2,
                    ["items"] = new[] { new Dictionary<string, object?> { ["name"] = "A" } }
                });
            });
            var themes = new ThemeManager();
            var pages = new ThemePages(themes, new ThemeSettingsStore(themes), new ThemeRenderer(themes, Log), new FilterPipeline(Log), new ServerConfig { SetupStep = 4 },
                new ThemePreviewStore(), new MenuStore(themes), new WidgetStore(themes, new WidgetRegistry()), Log,
                new SharpPress.Services.Localization.TranslationRegistry(Path.Combine(LocalizationTests.RepositoryRoot(), "Server", "lang")));
            var http = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(registry).BuildServiceProvider() };

            var view = pages.Create(http, "x");
            var map = await view.SharedMapAsync("shop.data");
            await view.SharedAsync("SHOP.DATA");

            Assert.Equal(1, calls);
            Assert.Equal(2, map["count"]);
            Assert.Equal("A", ThemeView.Text(ThemeView.ItemsOf(map, "items")[0], "name"));
            Assert.Empty(ThemeView.ItemsOf(map, "missing"));
            Assert.Empty(await view.SharedMapAsync("missing"));
            Assert.Null(await new ThemeView().SharedAsync("x"));

            var bare = pages.Create(new DefaultHttpContext(), "y");
            Assert.Null(await bare.SharedAsync("shop.data"));
        }
    }
}
