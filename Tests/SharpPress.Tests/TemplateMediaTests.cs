using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.Themes;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class TemplateMediaTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));
        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 };
        private static readonly string PngHash = Convert.ToHexString(SHA256.HashData(Png));

        private readonly string _root = Directory.CreateTempSubdirectory("sharppress-template-media-").FullName;
        private readonly Dictionary<int, MediaItem> _library = new();
        private readonly List<Post> _created = new();
        private readonly Dictionary<int, string> _alt = new();
        private readonly Handler _web = new();

        public void Dispose() => Directory.Delete(_root, true);

        private sealed class Handler : HttpMessageHandler
        {
            public Dictionary<string, (byte[] Body, long? Length)> Responses { get; } = new();
            public int Calls { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Calls++;
                if (request.RequestUri!.Host == "down.test")
                    throw new HttpRequestException("offline");
                if (!Responses.TryGetValue(request.RequestUri.ToString(), out var reply))
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
                var content = new ByteArrayContent(reply.Body);
                content.Headers.ContentLength = reply.Length ?? reply.Body.Length;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
            }
        }

        private TemplateStore Store()
        {
            var (media, _) = Fake<IMediaService>.Create(new()
            {
                ["UploadAsync"] = args =>
                {
                    var item = new MediaItem { Id = _library.Count + 1, FileName = (string)args[1]!, ContentType = (string)args[2]!, FilePath = $"file{_library.Count + 1}.png" };
                    _library[item.Id] = item;
                    return Task.FromResult(item);
                },
                ["GetByIdAsync"] = args => Task.FromResult(_library.TryGetValue((int)args[0]!, out var item) ? item : null),
                ["UpdateAltTextAsync"] = args => { _alt[(int)args[0]!] = (string)args[1]!; return Task.CompletedTask; }
            });
            var (posts, _) = Fake<IPostService>.Create(new()
            {
                ["GetPostBySlugAsync"] = _ => Task.FromResult<Post?>(null),
                ["CreatePostAsync"] = args => { _created.Add((Post)args[0]!); return Task.FromResult((Post)args[0]!); }
            });

            var themes = new ThemeManager(Path.Combine(_root, "themes"), new System.Version(9, 0, 0));
            var services = new ServiceCollection()
                .AddSingleton(themes)
                .AddSingleton(new SetupQueue(new PluginSettingsStore(Fake<IEventBus>.Create().Instance, Log), themes, Path.Combine(_root, "queue.json")))
                .AddSingleton(new MenuStore(themes))
                .AddSingleton(new WidgetStore(themes, new WidgetRegistry()))
                .AddSingleton(new PluginTemplateRegistry())
                .AddSingleton(new TemplateMediaStore(Path.Combine(_root, "data", "template-media.json")))
                .AddScoped(_ => media)
                .AddScoped(_ => posts)
                .BuildServiceProvider();
            return new TemplateStore(new HttpClient(_web), services, new System.Version(9, 0, 0), "https://store.test/templates.json");
        }

        private static SiteTemplate Template(params TemplateMedia[] media) => new()
        {
            Id = "t",
            Name = "T",
            Media = media.ToList(),
            Pages = { new TemplatePage { Title = "About", Content = "<img src=\"media:logo\" alt=\"\">", Excerpt = "media:logo" } }
        };

        [Fact]
        public async Task ImagesAreImportedOnceAndUsedInContent()
        {
            _web.Responses["https://cdn.test/logo.png"] = (Png, null);
            var store = Store();

            var first = new TemplateApplyResult();
            await store.ApplyAsync(Template(new TemplateMedia { Name = "logo", Url = "https://cdn.test/logo.png", Sha256 = PngHash.ToLowerInvariant(), Alt = " Our logo " }), "admin", first);

            Assert.Empty(first.Errors);
            var item = Assert.Single(_library.Values);
            Assert.Equal("logo.png", item.FileName);
            Assert.Equal("image/png", item.ContentType);
            Assert.Equal("Our logo", _alt[item.Id]);
            Assert.Equal("<img src=\"/media/file1.png\" alt=\"\">", _created.Single().Content);
            Assert.Equal("/media/file1.png", _created.Single().Excerpt);
            Assert.Equal("/media/file1.png", (await store.KnownMediaAsync())["LOGO"]);
            Assert.Contains("logo", (await store.FactsAsync()).MediaNames);

            var again = new TemplateApplyResult();
            await store.ApplyAsync(Template(new TemplateMedia { Name = "logo", Url = "https://cdn.test/logo.png", Sha256 = PngHash }), "admin", again);
            Assert.Empty(again.Errors);
            Assert.Single(_library);
            Assert.Equal(1, _web.Calls);

            _library.Clear();
            await store.ApplyAsync(Template(new TemplateMedia { Name = "logo", Url = "https://cdn.test/logo.png", Sha256 = PngHash }), "admin", new TemplateApplyResult());
            Assert.Single(_library);
            Assert.Equal(2, _web.Calls);
        }

        [Fact]
        public async Task BadImagesAreNamedAndSkipped()
        {
            _web.Responses["https://cdn.test/logo.png"] = (Png, null);
            _web.Responses["https://cdn.test/huge.png"] = (Png, TemplateStore.MaxMediaBytes + 1);
            var store = Store();
            var result = new TemplateApplyResult();

            await store.ApplyAsync(Template(
                new TemplateMedia { Name = "logo", Url = "https://cdn.test/logo.png", Sha256 = "00" },
                new TemplateMedia { Name = "plain", Url = "http://cdn.test/logo.png", Sha256 = PngHash },
                new TemplateMedia { Name = "vector", Url = "https://cdn.test/logo.svg", Sha256 = PngHash },
                new TemplateMedia { Name = "gone", Url = "https://cdn.test/gone.png", Sha256 = PngHash },
                new TemplateMedia { Name = "huge", Url = "https://cdn.test/huge.png", Sha256 = PngHash },
                new TemplateMedia { Name = "offline", Url = "https://down.test/a.png", Sha256 = PngHash },
                new TemplateMedia { Name = " " }), "admin", result);

            Assert.Equal(new[]
            {
                "core.admin.store.checksum",
                "core.admin.templates.mediaUnsafe",
                "core.admin.templates.mediaType",
                "core.admin.templates.mediaDownload",
                "core.admin.templates.mediaDownload",
                "core.admin.templates.mediaDownload",
                "core.admin.templates.mediaMissing"
            }, result.Errors.Select(error => error.Key));
            Assert.Empty(_library);
            Assert.Equal("<img src=\"media:logo\" alt=\"\">", _created.Single().Content);
        }

        [Fact]
        public void ReferencesAreReplacedEverywhere()
        {
            var template = new SiteTemplate
            {
                Site = new TemplateSite { Name = "media:a", Tagline = null },
                Theme = new TemplateTheme { Id = "x", Settings = { ["logo"] = "media:a", ["empty"] = "" } },
                Categories = { new TemplateTerm { Name = "News", Description = "media:a" } },
                Tags = { new TemplateTerm { Name = "Tips" } },
                Posts = { new TemplatePost { Title = "Hi", Image = "media:a", Content = "media:b" } },
                Widgets = { ["sidebar"] = new() { new TemplateWidget { Type = "image", Settings = { ["src"] = "media:a" } } } },
                Plugins =
                {
                    new TemplatePlugin { Name = "Shop", Content = JsonDocument.Parse("""{ "products": [ { "image": "media:a" } ] }""").RootElement },
                    new TemplatePlugin { Name = "Plain", Content = JsonDocument.Parse("""{ "count": 1 }""").RootElement },
                    new TemplatePlugin { Name = "None" }
                }
            };
            var result = new TemplateApplyResult();

            TemplateStore.ResolveMedia(template, new Dictionary<string, string> { ["a"] = "/media/a.png" }, result);

            Assert.Equal("/media/a.png", template.Site.Name);
            Assert.Null(template.Site.Tagline);
            Assert.Equal("/media/a.png", template.Theme.Settings["logo"]);
            Assert.Equal("", template.Theme.Settings["empty"]);
            Assert.Equal("/media/a.png", template.Categories[0].Description);
            Assert.Equal("/media/a.png", template.Posts[0].Image);
            Assert.Equal("media:b", template.Posts[0].Content);
            Assert.Equal("/media/a.png", template.Widgets["sidebar"][0].Settings["src"]);
            Assert.Equal("/media/a.png", template.Plugins[0].Content!.Value.GetProperty("products")[0].GetProperty("image").GetString());
            Assert.Equal(1, template.Plugins[1].Content!.Value.GetProperty("count").GetInt32());
            Assert.Equal("core.admin.templates.mediaMissing", Assert.Single(result.Errors).Key);
        }

        [Fact]
        public void TheMediaRecordSurvivesABrokenFile()
        {
            var path = Path.Combine(_root, "broken", "media.json");
            var store = new TemplateMediaStore(path);
            Assert.Empty(store.All());

            store.Set("logo", new TemplateMediaEntry(3, "/media/x.png"));
            Assert.Equal(3, new TemplateMediaStore(path).All()["LOGO"].Id);

            File.WriteAllText(path, "{ not json");
            Assert.Empty(new TemplateMediaStore(path).All());
            File.WriteAllText(path, "null");
            Assert.Empty(new TemplateMediaStore(path).All());
            Assert.NotNull(new TemplateMediaStore());
        }
    }
}
