using Newtonsoft.Json.Linq;
using SharpPress.Services;

namespace SharpPress.Tests
{
    public class ConfigTests : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory().FullName;
        private readonly Logger _logger = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        public void Dispose() => Directory.Delete(_root, true);

        private string File(string json)
        {
            var path = Path.Combine(_root, "config.json");
            System.IO.File.WriteAllText(path, json);
            return path;
        }

        private static Func<string, string?> Env(Dictionary<string, string>? values = null)
            => name => values != null && values.TryGetValue(name, out var value) ? value : null;

        private sealed class MemoryStore : SharpPress.Services.General.ISiteOptionStore
        {
            public Dictionary<string, string> Values { get; } = new();
            public bool IsAvailable { get; set; } = true;
            public bool Throw { get; set; }

            public Task<string?> GetAsync(string name)
                => Throw ? throw new InvalidOperationException("down") : Task.FromResult(Values.TryGetValue(name, out var value) ? value : null);

            public Task SetAsync(string name, string value)
            {
                Values[name] = value;
                return Task.CompletedTask;
            }
        }

        [Fact]
        public async Task LegacySettingsMoveToTheStoreAndTheFileShrinks()
        {
            var path = File("""{ "JwtSecret": "secret-value-that-is-long-enough", "SetupStep": 4, "email_password": "smtp-pass", "MySQL_Config": { "host": "db" }, "SiteSettings": { "General": { "SiteName": "Old" } } }""");
            var manager = new ConfigManager(path, _logger, Env());
            var store = new MemoryStore();

            await manager.AttachStoreAsync(store);

            Assert.False(manager.HasLegacySettings);
            Assert.Contains("smtp-pass", store.Values["server"]);
            Assert.Contains("\"SiteName\":\"Old\"", store.Values["server"]);
            Assert.DoesNotContain("smtp-pass", System.IO.File.ReadAllText(path));
            Assert.DoesNotContain("SiteSettings", System.IO.File.ReadAllText(path));
        }

        [Fact]
        public async Task StoredSettingsWinAndSavesGoToTheStore()
        {
            var path = File("""{ "JwtSecret": "secret-value-that-is-long-enough", "MySQL_Config": { "host": "db" } }""");
            var store = new MemoryStore();
            store.Values["server"] = """{ "SetupStep": 4, "PanelDomain": "https://stored.test", "SiteSettings": { "General": { "SiteName": "Stored" } } }""";
            var manager = new ConfigManager(path, _logger, Env());

            await manager.AttachStoreAsync(store);

            Assert.Equal(4, manager.Config.SetupStep);
            Assert.Equal("Stored", manager.Config.SiteSettings.General.SiteName);

            manager.Config.PanelDomain = "https://changed.test";
            await manager.SaveConfig();
            Assert.Contains("https://changed.test", store.Values["server"]);
        }

        [Fact]
        public async Task FirstRunLanguageComesFromTheFileOrEnvironment()
        {
            var path = File("""{ "JwtSecret": "secret-value-that-is-long-enough", "Language": "fa" }""");
            var manager = new ConfigManager(path, _logger, Env());

            Assert.Equal("fa", manager.Config.Language);
            Assert.Equal("fa", SharpPress.Middlewares.CultureMiddleware.Options(manager.Config).Default);

            await manager.SaveConfig();
            Assert.Contains("\"Language\": \"fa\"", System.IO.File.ReadAllText(path));

            manager.Config.SetupStep = 4;
            manager.Config.SiteSettings = new SharpPress.Models.SiteSettings { General = new SharpPress.Models.GeneralSettings { DefaultLanguage = "en" } };
            Assert.Equal("en", SharpPress.Middlewares.CultureMiddleware.Options(manager.Config).Default);

            var fromEnv = new ConfigManager(File("""{ "JwtSecret": "secret-value-that-is-long-enough" }"""), _logger, Env(new() { [ConfigManager.EnvLanguage] = " de " }));
            Assert.Equal("de", fromEnv.Config.Language);
        }

        [Fact]
        public async Task EmptyOrUnavailableStoresAreHandled()
        {
            var path = File("""{ "JwtSecret": "secret-value-that-is-long-enough" }""");
            var manager = new ConfigManager(path, _logger, Env());

            await manager.AttachStoreAsync(new MemoryStore { IsAvailable = false });
            Assert.Equal(1, manager.Config.SetupStep);

            await manager.AttachStoreAsync(new MemoryStore());
            Assert.Equal(2, manager.Config.SetupStep);

            await manager.AttachStoreAsync(new MemoryStore { Throw = true });
            Assert.Equal(2, manager.Config.SetupStep);
        }

        [Fact]
        public void FreshInstallStartsAtStepOneAndGetsASecret()
        {
            var path = Path.Combine(_root, "config.json");
            var manager = new ConfigManager(path, _logger, Env());

            Assert.Equal(1, manager.Config.SetupStep);
            Assert.False(string.IsNullOrEmpty(manager.Config.JwtSecret));
            var saved = JObject.Parse(System.IO.File.ReadAllText(path));
            Assert.Equal(manager.Config.JwtSecret, saved["JwtSecret"]!.ToString());
        }

        [Fact]
        public void LegacyFileKeepsItsSettingsUntilTheyMoveToTheDatabase()
        {
            var path = File("""
                { "JwtSecret": "secret-value-that-is-long-enough", "SetupStep": 4, "PanelDomain": "https://site.test",
                  "email_password": "smtp-pass", "MySQL_Config": { "host": "db", "port": 3307, "database_name": "x", "database_username": "u", "database_password": "p" },
                  "SiteSettings": { "General": { "SiteName": "Old site" } } }
                """);

            var manager = new ConfigManager(path, _logger, Env());

            Assert.True(manager.HasLegacySettings);
            Assert.Equal(4, manager.Config.SetupStep);
            Assert.Equal("Old site", manager.Config.SiteSettings.General.SiteName);
            Assert.Equal("https://site.test", manager.Config.PanelDomain);
            Assert.Equal(3307, manager.Config.MySQL_Config.port);
            Assert.Contains("SiteSettings", System.IO.File.ReadAllText(path));
        }

        [Fact]
        public void LegacyFileWithoutSetupStepCountsAsFinished()
        {
            var path = File("""{ "JwtSecret": "secret-value-that-is-long-enough", "SiteSettings": { } }""");

            Assert.Equal(4, new ConfigManager(path, _logger, Env()).Config.SetupStep);
        }

        [Fact]
        public async Task SavingWritesOnlyStartupOptionsToTheFile()
        {
            var path = File("""{ "JwtSecret": "secret-value-that-is-long-enough", "MySQL_Config": { "host": "db" } }""");
            var manager = new ConfigManager(path, _logger, Env());
            manager.Config.SiteSettings.General = new SharpPress.Models.GeneralSettings { SiteName = "New" };
            manager.Config.email_password = "smtp-pass";

            await manager.SaveConfig();

            var saved = JObject.Parse(System.IO.File.ReadAllText(path));
            Assert.Equal(new[] { "DebugMode", "JwtSecret", "MySQL_Config" }, saved.Properties().Select(property => property.Name).OrderBy(name => name));
            Assert.DoesNotContain("smtp-pass", System.IO.File.ReadAllText(path));
            Assert.Equal(2, manager.Config.SetupStep);
        }

        [Fact]
        public async Task EnvironmentOverridesAreNeverWrittenToTheFile()
        {
            var path = File("""{ "JwtSecret": "file-secret-that-is-long-enough", "MySQL_Config": { "host": "file-db", "database_password": "file-pass" } }""");
            var manager = new ConfigManager(path, _logger, Env(new()
            {
                [ConfigManager.EnvDatabaseHost] = "env-db",
                [ConfigManager.EnvDatabasePort] = "3310",
                [ConfigManager.EnvDatabasePassword] = "env-pass",
                [ConfigManager.EnvJwtSecret] = "env-secret-that-is-long-enough",
                [ConfigManager.EnvDebug] = "true"
            }));

            Assert.Equal("env-db", manager.Config.MySQL_Config.host);
            Assert.Equal(3310, manager.Config.MySQL_Config.port);
            Assert.Equal("env-secret-that-is-long-enough", manager.Config.JwtSecret);
            Assert.True(manager.Config.DebugMode);
            Assert.True(manager.DatabaseFromEnvironment);

            await manager.SaveConfig();

            var text = System.IO.File.ReadAllText(path);
            Assert.DoesNotContain("env-pass", text);
            Assert.DoesNotContain("env-secret", text);
            Assert.Contains("file-db", text);
        }

        [Fact]
        public async Task EnvironmentDatabaseLeavesNoDatabaseSectionInANewFile()
        {
            var path = Path.Combine(_root, "config.json");
            var manager = new ConfigManager(path, _logger, Env(new() { [ConfigManager.EnvDatabaseHost] = "env-db" }));

            await manager.SaveConfig();

            var saved = JObject.Parse(System.IO.File.ReadAllText(path));
            Assert.False(saved.ContainsKey("MySQL_Config"));
            Assert.True(saved.ContainsKey("JwtSecret"));
        }

        [Fact]
        public void EnvironmentOnlyInstallNeedsNoConfigFile()
        {
            var path = Path.Combine(_root, "config.json");
            var manager = new ConfigManager(path, _logger, Env(new()
            {
                [ConfigManager.EnvDatabaseHost] = "env-db",
                [ConfigManager.EnvJwtSecret] = "env-secret-that-is-long-enough"
            }));

            Assert.Equal(2, manager.Config.SetupStep);
            Assert.False(System.IO.File.Exists(path));
        }
    }
}
