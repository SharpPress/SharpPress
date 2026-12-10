using System.Net.Http;
using SharpPress.Pages.Admin;
using SharpPress.Services.General;
using SharpPress.Services.Themes;
using SharpPress.Themes;

namespace SharpPress.Tests
{
    public class AutoUpdateTests
    {
        private static (AutoUpdates Auto, Dictionary<string, string> Saved) Setup()
        {
            var saved = new Dictionary<string, string>();
            var (store, _) = Fake<ISiteOptionStore>.Create(new()
            {
                ["get_IsAvailable"] = _ => true,
                ["GetAsync"] = args => Task.FromResult(saved.TryGetValue((string)args[0]!, out var value) ? value : null),
                ["SetAsync"] = args =>
                {
                    saved[(string)args[0]!] = (string)args[1]!;
                    return Task.CompletedTask;
                }
            });
            return (new AutoUpdates(store), saved);
        }

        [Fact]
        public async Task AutoUpdatesStoresAndRuns()
        {
            var (auto, saved) = Setup();

            await Assert.ThrowsAsync<ArgumentException>(() => auto.ListAsync("widgets"));
            await Assert.ThrowsAsync<ArgumentException>(() => auto.SetAsync("widgets", "x", true));
            await Assert.ThrowsAsync<ArgumentException>(() => auto.IsOnAsync("widgets", "x"));

            await auto.SetAsync(AutoUpdates.Plugins, "Alpha", true);
            await auto.SetAsync(AutoUpdates.Plugins, "beta", true);
            await auto.SetAsync(AutoUpdates.Themes, "blue", true);
            Assert.True(await auto.IsOnAsync(AutoUpdates.Plugins, "ALPHA"));
            Assert.Contains("\"plugins\"", saved[AutoUpdates.OptionName]);

            await auto.SetAsync(AutoUpdates.Plugins, "Alpha", false);
            Assert.False(await auto.IsOnAsync(AutoUpdates.Plugins, "Alpha"));
            Assert.Equal(new[] { "beta" }, await auto.ListAsync(AutoUpdates.Plugins));
            Assert.Equal(new[] { "blue" }, await auto.ListAsync(AutoUpdates.Themes));

            var logs = new List<string>();
            var attempted = new List<string>();
            await auto.SetAsync(AutoUpdates.Plugins, "alpha", true);
            await auto.RunAsync(
                () => Task.FromResult<IReadOnlyCollection<string>>(new[] { "alpha", "beta", "gamma" }),
                name =>
                {
                    attempted.Add(name);
                    if (name == "beta")
                        throw new HttpRequestException("offline");
                    return Task.FromResult(true);
                },
                () => Task.FromResult<IReadOnlyCollection<string>>(new[] { "blue" }),
                _ => Task.FromResult(true),
                logs.Add);

            Assert.Equal(new[] { "beta", "alpha" }, attempted);
            Assert.Contains("Auto-updated plugins alpha.", logs);
            Assert.Contains(logs, line => line.Contains("beta") && line.Contains("offline"));
            Assert.Contains("Auto-updated themes blue.", logs);

            var failedCheck = new List<string>();
            await auto.RunAsync(
                () => Task.FromException<IReadOnlyCollection<string>>(new HttpRequestException("no network")),
                _ => Task.FromResult(true),
                () => Task.FromResult<IReadOnlyCollection<string>>(new[] { "blue" }),
                _ => Task.FromResult(true),
                failedCheck.Add);
            Assert.Contains(failedCheck, line => line.Contains("Auto-update check for plugins failed"));
            Assert.Contains("Auto-updated themes blue.", failedCheck);
        }

        [Fact]
        public void ToggleAsksForTheOppositeState()
        {
            var on = AutoUpdates.ToggleFor("name", "Alpha One", true);
            Assert.True(on.On);
            Assert.Equal("?handler=AutoUpdate&name=Alpha%20One&on=false", on.Url);

            var off = AutoUpdates.ToggleFor("id", "blue", false);
            Assert.False(off.On);
            Assert.Equal("?handler=AutoUpdate&id=blue&on=true", off.Url);
        }

        [Fact]
        public void ThemeDetailsExposeManifestData()
        {
            var directory = Directory.CreateTempSubdirectory().FullName;
            try
            {
                var plain = new InstalledTheme
                {
                    Id = "blue",
                    Directory = directory,
                    Manifest = new ThemeManifest { Id = "blue", Name = "Blue", Requires = new() { ["DigiShop"] = "1.0.0", ["Sample"] = "2.0.0" } }
                };
                Assert.Null(ThemesModel.ScreenshotUrl(plain));
                Assert.Equal(new[] { "DigiShop", "Sample" }, ThemesModel.RequiresOf(plain));
                Assert.Empty(ThemesModel.RequiresOf(new InstalledTheme { Id = "bare", Directory = directory }));

                File.WriteAllBytes(Path.Combine(directory, ThemesModel.ScreenshotFile), new byte[] { 137, 80, 78, 71 });
                Assert.Equal("/admin/appearance/themes?handler=Screenshot&id=blue", ThemesModel.ScreenshotUrl(plain));
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
