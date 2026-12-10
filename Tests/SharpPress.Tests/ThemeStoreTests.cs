using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class ThemeStoreTests : IDisposable
    {
        private readonly string _root;
        private readonly ThemeManager _themes;
        private readonly ThemeInstaller _installer;
        private readonly Dictionary<string, byte[]> _responses = new();

        public ThemeStoreTests()
        {
            _root = Directory.CreateTempSubdirectory().FullName;
            foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "themes", "default"), "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(_root, "default", Path.GetRelativePath(Path.Combine(AppContext.BaseDirectory, "themes", "default"), file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }

            _themes = new ThemeManager(_root, new System.Version(2, 0, 0));
            _installer = new ThemeInstaller(_themes, new ThemeRenderer(_themes, new Logger(Path.Combine(Path.GetTempPath(), "sharppress-tests"))));
        }

        public void Dispose() => Directory.Delete(_root, true);

        private sealed class FakeHandler : HttpMessageHandler
        {
            private readonly Dictionary<string, byte[]> _responses;

            public FakeHandler(Dictionary<string, byte[]> responses) => _responses = responses;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
                => Task.FromResult(_responses.TryGetValue(request.RequestUri!.ToString(), out var body)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                    : new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private ThemeStore Store() => new(new HttpClient(new FakeHandler(_responses)), _themes, _installer, new System.Version(2, 0, 0), "https://store.test/themes.json");

        private static byte[] Package(string id, string version = "1.0.0")
        {
            using var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                void Add(string path, string content)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(path).Open(), Encoding.UTF8);
                    writer.Write(content);
                }

                Add("theme.json", $$"""{ "id": "{{id}}", "name": "{{id}}", "version": "{{version}}", "parent": "default", "icon": "assets/icon.svg" }""");
                Add("assets/icon.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
            }

            return stream.ToArray();
        }

        private void Publish(string json) => _responses["https://store.test/themes.json"] = Encoding.UTF8.GetBytes(json);

        [Fact]
        public async Task ThemeUpdatesCompareVersions()
        {
            Assert.True((await _installer.InstallAsync(new MemoryStream(Package("blue", "1.0.0")))).Succeeded);
            Assert.True((await _installer.InstallAsync(new MemoryStream(Package("red", "2.0.0")))).Succeeded);
            Publish("""{ "themes": [ { "Id": "blue", "Name": "Blue", "Version": "1.1.0" }, { "Id": "red", "Name": "Red", "Version": "2.0.0" }, { "Id": "green", "Name": "Green", "Version": "1.0.0" } ] }""");

            var updates = await Store().UpdatesAsync();

            Assert.Equal(new[] { "blue" }, updates.Keys);
            Assert.False((await Store().UpdateAsync("red")).Succeeded);
        }

        [Fact]
        public async Task ThemeUpdateOverwritesAndKeepsSettings()
        {
            Assert.True((await _installer.InstallAsync(new MemoryStream(Package("blue", "1.0.0")))).Succeeded);
            Directory.CreateDirectory(Path.Combine(_root, ".data"));
            File.WriteAllText(Path.Combine(_root, ".data", "settings-blue.json"), """{ "accent": "#123456" }""");
            _responses["https://store.test/blue.zip"] = Package("blue", "1.1.0");
            Publish("""{ "themes": [ { "Id": "blue", "Name": "Blue", "Version": "1.1.0", "DownloadUrl": "https://store.test/blue.zip" } ] }""");

            var result = await Store().UpdateAsync("blue");

            Assert.True(result.Succeeded);
            Assert.Equal("1.1.0", _themes.Find("blue")?.Manifest?.Version);
            Assert.Equal("#123456", new ThemeSettingsStore(_themes).StoredValues("blue")["accent"]);
        }

        [Fact]
        public async Task ListsValidThemesOnly()
        {
            Publish("""{ "themes": [ { "Id": "blue", "Name": "Blue" }, { "Id": "Bad Id", "Name": "x" }, { "Id": "noname", "Name": "" } ] }""");

            var themes = await Store().ListAsync();

            Assert.Equal(new[] { "blue" }, themes.Select(theme => theme.Id));
        }

        [Fact]
        public async Task InstallsAVerifiedPackageAndReportsState()
        {
            var package = Package("blue");
            _responses["https://store.test/blue.zip"] = package;
            Publish($$"""{ "themes": [ { "Id": "blue", "Name": "Blue", "Version": "1.0.0", "DownloadUrl": "https://store.test/blue.zip", "Sha256": "{{Convert.ToHexString(SHA256.HashData(package))}}" } ] }""");
            var store = Store();
            var listed = (await store.ListAsync())[0];

            Assert.Equal(StoreThemeState.Available, store.StateOf(listed));

            var result = await store.InstallAsync("blue");

            Assert.True(result.Succeeded, result.Error?.Key);
            Assert.Equal(StoreThemeState.Installed, store.StateOf(listed));
            Assert.Equal(StoreThemeState.UpdateAvailable, store.StateOf(new StoreTheme { Id = "blue", Version = "1.1.0" }));
            Assert.Equal(StoreThemeState.Incompatible, store.StateOf(new StoreTheme { Id = "blue", MinVersion = "9.0.0" }));
        }

        [Theory]
        [InlineData("http://store.test/blue.zip", "", "core.admin.store.badUrl")]
        [InlineData("https://store.test/missing.zip", "", "core.admin.store.downloadFailed")]
        [InlineData("https://store.test/blue.zip", "00", "core.admin.store.checksum")]
        public async Task RejectsUnsafeOrBrokenDownloads(string url, string sha, string expected)
        {
            _responses["https://store.test/blue.zip"] = Package("blue");
            Publish($$"""{ "themes": [ { "Id": "blue", "Name": "Blue", "DownloadUrl": "{{url}}", "Sha256": "{{sha}}" } ] }""");

            var result = await Store().InstallAsync("blue");

            Assert.False(result.Succeeded);
            Assert.Equal(expected, result.Error!.Key);
            Assert.Null(_themes.Find("blue"));
        }

        [Fact]
        public async Task ReportsMissingStoreThemesAndIncompatibleOnes()
        {
            Publish("""{ "themes": [ { "Id": "future", "Name": "Future", "MinVersion": "9.0.0", "DownloadUrl": "https://store.test/f.zip" } ] }""");

            Assert.Equal("core.admin.themeStore.notFound", (await Store().InstallAsync("nope")).Error!.Key);
            Assert.Equal("core.admin.store.requires", (await Store().InstallAsync("future")).Error!.Key);

            _responses.Clear();
            Assert.Equal("core.admin.themeStore.loadFailed", (await Store().InstallAsync("future")).Error!.Key);
        }

        [Fact]
        public async Task WarnsWhenThePackageHoldsAnotherTheme()
        {
            _responses["https://store.test/blue.zip"] = Package("green");
            Publish("""{ "themes": [ { "Id": "blue", "Name": "Blue", "DownloadUrl": "https://store.test/blue.zip" } ] }""");

            var result = await Store().InstallAsync("blue");

            Assert.False(result.Succeeded);
            Assert.Equal("core.admin.themeStore.idMismatch", result.Error!.Key);
        }

        [Fact]
        public void ThemeIconsMustBeImagesInsideAssets()
        {
            Assert.True(ThemeManifestReader.IsValidIconPath("assets/icon.png"));
            Assert.False(ThemeManifestReader.IsValidIconPath("icon.png"));
            Assert.False(ThemeManifestReader.IsValidIconPath("assets/../theme.json"));
            Assert.False(ThemeManifestReader.IsValidIconPath("assets/run.js"));
            Assert.False(ThemeManifestReader.Parse("""{ "id": "x", "name": "x", "version": "1.0.0", "icon": "../x.png" }""", new System.Version(2, 0, 0)).IsValid);
            Assert.True(ThemeStore.IsHttps("https://a.test/i.png"));
            Assert.False(ThemeStore.IsHttps("http://a.test/i.png"));
            Assert.False(SharpPress.Pages.PluginStoreModel.IsSafeImage("javascript:alert(1)"));
            Assert.True(SharpPress.Pages.PluginStoreModel.IsSafeImage("https://a.test/i.png"));
        }

        [Fact]
        public void PublishedForestThemeIsValid()
        {
            var source = Path.Combine(Path.GetDirectoryName(LocalizationTests.RepositoryRoot())!, "SharpPress_Plugins", "Themes", "Forest", "theme", "theme.json");
            if (!File.Exists(source))
                return;

            Assert.True(ThemeManifestReader.ReadFile(source).IsValid);
        }
    }
}
