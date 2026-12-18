using SharpPress.Pages;
using SharpPress.Services;
using SharpPress.Services.General;
using Xunit;

namespace SharpPress.Tests
{
    public class StoreGridTests
    {
        private sealed record Item(string Name, string Description, Dictionary<string, StoreTranslation>? Translations = null);

        private static readonly IReadOnlyList<Item> Items = Enumerable.Range(1, 25).Select(i => new Item($"Plugin {i}", i % 2 == 0 ? "Even shop helper" : "Odd blog tool")).ToList();

        private static (IReadOnlyList<Item> Items, StoreGridView View) Apply(string? search, string? page, int perPage = 12, IReadOnlyList<Item>? items = null)
            => StoreGrid.Apply(items ?? Items, search, page, perPage, item => StoreGrid.Texts(item.Name, item.Description, "SharpPress Team", item.Translations), "/admin/plugins/store", "plugin-store");

        [Fact]
        public void PagesSplitTheList()
        {
            var (first, view) = Apply(null, null);
            Assert.Equal(12, first.Count);
            Assert.Equal((1, 3, 25, 25), (view.Page, view.Pages, view.Total, view.AllCount));
            Assert.Equal("Plugin 1", first[0].Name);

            var (last, lastView) = Apply(null, "3");
            Assert.Single(last);
            Assert.Equal("Plugin 25", last[0].Name);
            Assert.Equal(3, lastView.Page);
        }

        [Theory]
        [InlineData("0", 1)]
        [InlineData("-2", 1)]
        [InlineData("abc", 1)]
        [InlineData("99", 3)]
        public void BadPagesAreClamped(string page, int expected) => Assert.Equal(expected, Apply(null, page).View.Page);

        [Fact]
        public void SearchNeedsEveryWordAndIgnoresCase()
        {
            var (items, view) = Apply("  EVEN   shop ", null);
            Assert.Equal(12, view.Total);
            Assert.All(items, item => Assert.Contains("Even", item.Description));
            Assert.Equal("EVEN   shop", view.Search);

            Assert.Equal(0, Apply("even blog", null).View.Total);
            Assert.Equal(25, Apply("sharppress", null).View.Total);
        }

        [Fact]
        public void SearchMatchesTranslationsAndPersianLetterForms()
        {
            var items = new[]
            {
                new Item("Zibal Gateway", "Card payments", new Dictionary<string, StoreTranslation> { ["fa"] = new() { Name = "درگاه زیبال", Description = "پرداخت کارتی" } }),
                new Item("Other", "Nothing")
            };

            Assert.Equal("Zibal Gateway", Assert.Single(Apply("زيبال", null, items: items).Items).Name);
            Assert.Single(Apply("درگاه", null, items: items).Items);
        }

        [Fact]
        public void LongSearchIsCut() => Assert.Equal(StoreGrid.MaxSearch, Apply(new string('x', 500), null).View.Search.Length);

        [Fact]
        public void PageUrlsKeepTheSearch()
        {
            var view = new StoreGridView("/admin/templates", "t", "shop & blog", 2, 3, 10, 20);

            Assert.Equal("/admin/templates?s=shop%20%26%20blog", view.PageUrl(1));
            Assert.Equal("/admin/templates?s=shop%20%26%20blog&paged=3", view.PageUrl(3));
            Assert.Equal("/admin/templates?paged=2", (view with { Search = "" }).PageUrl(2));
        }

        [Fact]
        public async Task FeedIsKeptForItsLifetime()
        {
            var now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            var cache = new StoreFeedCache(TimeSpan.FromSeconds(30), () => now);
            var calls = 0;
            Task<string> Fetch(CancellationToken _) => Task.FromResult($"body {++calls}");

            Assert.Equal("body 1", await cache.GetAsync("https://a/plugins.json", Fetch, CancellationToken.None));
            now = now.AddSeconds(29);
            Assert.Equal("body 1", await cache.GetAsync("https://a/plugins.json", Fetch, CancellationToken.None));
            now = now.AddSeconds(2);
            Assert.Equal("body 2", await cache.GetAsync("https://a/plugins.json", Fetch, CancellationToken.None));
            Assert.Equal("body 3", await cache.GetAsync("https://b/plugins.json", Fetch, CancellationToken.None));
            cache.Clear();
            Assert.Equal("body 4", await cache.GetAsync("https://b/plugins.json", Fetch, CancellationToken.None));
        }

        [Fact]
        public async Task FailedFetchIsNotCached()
        {
            var cache = new StoreFeedCache();
            await Assert.ThrowsAsync<HttpRequestException>(() => cache.GetAsync("u", _ => throw new HttpRequestException("down"), CancellationToken.None));

            Assert.Equal("ok", await cache.GetAsync("u", _ => Task.FromResult("ok"), CancellationToken.None));
        }

        [Fact]
        public async Task ParallelRequestsFetchOnce()
        {
            var cache = new StoreFeedCache();
            var calls = 0;
            var gate = new TaskCompletionSource<string>();
            Task<string> Fetch(CancellationToken _) { Interlocked.Increment(ref calls); return gate.Task; }

            var first = cache.GetAsync("u", Fetch, CancellationToken.None);
            var second = cache.GetAsync("u", Fetch, CancellationToken.None);
            gate.SetResult("body");

            Assert.Equal(new[] { "body", "body" }, await Task.WhenAll(first, second));
            Assert.Equal(1, calls);
        }
    }
}
