using System.IO.Compression;
using System.Text;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Tests
{
    public class ThemeInstallerTests : IDisposable
    {
        private const string GoodLayout = "<html><body>@Raw(Model.Body)</body></html>";
        private const string GoodTemplate = "<p>@Model.Title</p>";
        private readonly string _root;
        private readonly ThemeManager _themes;
        private readonly ThemeInstaller _installer;

        public ThemeInstallerTests()
        {
            _root = Directory.CreateTempSubdirectory().FullName;
            Copy(Path.Combine(AppContext.BaseDirectory, "themes", "default"), Path.Combine(_root, "default"));
            _themes = new ThemeManager(_root, new System.Version(9, 0, 0));
            _installer = new ThemeInstaller(_themes, new ThemeRenderer(_themes, new Logger(Path.Combine(Path.GetTempPath(), "sharppress-tests"))));
        }

        public void Dispose() => Directory.Delete(_root, true);

        private static void Copy(string from, string to)
        {
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var target = Path.Combine(to, Path.GetRelativePath(from, file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file, target);
            }
        }

        private static MemoryStream Zip(params (string Path, string Content)[] files)
        {
            var stream = new MemoryStream();
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, true))
            {
                foreach (var (path, content) in files)
                {
                    using var writer = new StreamWriter(archive.CreateEntry(path).Open(), Encoding.UTF8);
                    writer.Write(content);
                }
            }

            stream.Position = 0;
            return stream;
        }

        private static (string, string)[] Theme(string id, string layout = GoodLayout, string folder = "")
            => new[]
            {
                ($"{folder}theme.json", $$"""{ "id": "{{id}}", "name": "{{id}}", "version": "1.0.0", "parent": "default" }"""),
                ($"{folder}layouts/default.cshtml", layout),
                ($"{folder}templates/home.cshtml", GoodTemplate)
            };

        [Fact]
        public async Task GoodThemeInstallsActivatesAndDeletes()
        {
            var result = await _installer.InstallAsync(Zip(Theme("blue", folder: "blue-theme/")));

            Assert.True(result.Succeeded, string.Join(" ", result.Errors));
            Assert.Equal("blue", result.ThemeId);
            Assert.Empty(await _installer.ActivateAsync("blue"));
            Assert.Equal("blue", _themes.ActiveId);
            Assert.NotEmpty(_installer.Delete("blue"));
            Assert.NotEmpty(_installer.Delete("default"));

            _themes.Activate("default");

            Assert.Empty(_installer.Delete("blue"));
            Assert.Null(_themes.Find("blue"));
        }

        [Fact]
        public async Task BrokenReplacementRollsBackToThePreviousVersion()
        {
            Assert.True((await _installer.InstallAsync(Zip(Theme("blue")))).Succeeded);

            var broken = await _installer.InstallAsync(Zip(Theme("blue", "@Model.DoesNotExist")));

            Assert.False(broken.Succeeded);
            Assert.Contains(broken.Errors, error => error.Contains("layouts/default.cshtml"));
            Assert.Equal(GoodLayout, File.ReadAllText(Path.Combine(_root, "blue", "layouts", "default.cshtml")));
            Assert.DoesNotContain(Directory.EnumerateDirectories(_root), path => Path.GetFileName(path).StartsWith('.') && !path.EndsWith(".data"));
        }

        [Fact]
        public async Task UnsafePackagesAreRejected()
        {
            Assert.False((await _installer.InstallAsync(Zip(Theme("default")))).Succeeded);
            Assert.False((await _installer.InstallAsync(Zip(Theme("evil").Append(("../escape.css", "x")).ToArray()))).Succeeded);
            Assert.False((await _installer.InstallAsync(Zip(Theme("code").Append(("bin/payload.dll", "x")).ToArray()))).Succeeded);
            Assert.False((await _installer.InstallAsync(Zip(("readme.txt", "no manifest")))).Succeeded);
            Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "escape.css")));
            Assert.Null(_themes.Find("evil"));
            Assert.Null(_themes.Find("code"));
        }

        [Fact]
        public async Task ActivationRefusesThemesThatDoNotRender()
        {
            Directory.CreateDirectory(Path.Combine(_root, "bad", "layouts"));
            File.WriteAllText(Path.Combine(_root, "bad", "theme.json"), """{ "id": "bad", "name": "bad", "version": "1.0.0" }""");
            File.WriteAllText(Path.Combine(_root, "bad", "layouts", "default.cshtml"), "@{ throw new System.Exception(\"boom\"); }");
            _themes.Reload();

            Assert.NotEmpty(await _installer.ActivateAsync("bad"));
            Assert.Equal("default", _themes.ActiveId);
        }

        [Theory]
        [InlineData("blue/theme.json", true)]
        [InlineData(".data/theme-state.json", false)]
        [InlineData(".staging-1/theme.json", false)]
        [InlineData("blue/.hidden/x.css", false)]
        public void WatcherIgnoresInternalFolders(string relative, bool expected)
        {
            Assert.Equal(expected, ThemeManager.IsWatchedPath(_root, Path.Combine(_root, relative)));
        }
    }
}
