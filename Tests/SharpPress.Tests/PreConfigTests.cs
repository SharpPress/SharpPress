using Microsoft.Extensions.DependencyInjection;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;
using Xunit;

namespace SharpPress.Tests
{
    public sealed class PreConfigTests : IDisposable
    {
        private static readonly Logger Log = new(Path.Combine(Path.GetTempPath(), "sharppress-tests"));

        private readonly string _root = Directory.CreateTempSubdirectory("sharppress-preconfig-").FullName;
        private readonly List<MySQL_Config> _connected = new();
        private readonly List<PreConfigAdmin> _admins = new();
        private readonly List<string> _templates = new();
        private ConfigManager _config = null!;

        public void Dispose() => Directory.Delete(_root, true);

        private string PreConfigPath => Path.Combine(_root, PreConfig.FileName);

        private PreConfig Create(int setupStep = 1, bool failDatabase = false, bool adminExists = false, string? adminError = null, bool templateWorks = true)
        {
            var configPath = Path.Combine(_root, "config.json");
            var step = setupStep > 1 ? $", \"SetupStep\": {setupStep}" : string.Empty;
            File.WriteAllText(configPath, $$"""{ "JwtSecret": "secret-value-that-is-long-enough"{{step}} }""");
            _config = new ConfigManager(configPath, Log, _ => null);
            return new PreConfig(_config, Log, new PreConfigActions
            {
                ConnectDatabase = mysql =>
                {
                    if (failDatabase)
                        throw new InvalidOperationException("no database");
                    _connected.Add(mysql);
                    return Task.CompletedTask;
                },
                AdminExists = () => Task.FromResult(adminExists || _admins.Count > 0),
                CreateAdmin = admin =>
                {
                    if (adminError == null)
                        _admins.Add(admin);
                    return Task.FromResult(adminError);
                },
                ApplyTemplate = id =>
                {
                    _templates.Add(id);
                    return Task.FromResult(templateWorks);
                }
            });
        }

        private const string Full = """
            {
              "Language": "fa",
              "Database": { "Host": "db", "Port": 3307, "Name": "site", "User": "web", "Password": "pw" },
              "Admin": { "Username": "owner", "Email": "owner@example.com", "Password": "Str0ng!pass" },
              "Site": { "Name": "My Site", "Description": "Hello", "Url": "my.example.com", "Timezone": "Asia/Tehran", "AllowRegistration": true, "ForceHttps": true, "Template": "shop" }
            }
            """;

        [Fact]
        public async Task AFullFileSetsUpTheWholeSiteAndIsRemoved()
        {
            var preConfig = Create();
            File.WriteAllText(PreConfigPath, Full);

            Assert.True(await preConfig.RunAsync(PreConfigPath));

            var config = _config.Config;
            Assert.Equal(4, config.SetupStep);
            Assert.Equal("fa", config.Language);
            var database = Assert.Single(_connected);
            Assert.Equal(("db", 3307, "site", "web", "pw"), (database.host, database.port, database.database_name, database.database_username, database.database_password));
            Assert.Equal("db", config.MySQL_Config.host);
            var admin = Assert.Single(_admins);
            Assert.Equal(("owner", "owner@example.com", "Str0ng!pass"), (admin.Username, admin.Email, admin.Password));
            Assert.Equal("My Site", config.SiteSettings!.General!.SiteName);
            Assert.Equal("Hello", config.SiteSettings.General.SiteDescription);
            Assert.Equal("owner@example.com", config.SiteSettings.General.AdminEmail);
            Assert.Equal("fa", config.SiteSettings.General.DefaultLanguage);
            Assert.Equal("Asia/Tehran", config.SiteSettings.General.Timezone);
            Assert.Equal("https://my.example.com", config.PanelDomain);
            Assert.True(config.SiteSettings.Security!.AllowRegistration);
            Assert.True(config.SiteSettings.Security.ForceHttps);
            Assert.Equal(new[] { "shop" }, _templates);
            Assert.False(File.Exists(PreConfigPath));
        }

        [Fact]
        public async Task NoFileDoesNothing()
        {
            var preConfig = Create();

            Assert.False(await preConfig.RunAsync(PreConfigPath));
            Assert.Equal(1, _config.Config.SetupStep);
        }

        [Fact]
        public async Task AnAlreadySetUpSiteIgnoresAndRemovesTheFile()
        {
            var preConfig = Create(setupStep: 4);
            File.WriteAllText(PreConfigPath, Full);

            Assert.False(await preConfig.RunAsync(PreConfigPath));

            Assert.Empty(_connected);
            Assert.Empty(_admins);
            Assert.False(File.Exists(PreConfigPath));
        }

        [Fact]
        public async Task ABrokenFileIsKept()
        {
            var preConfig = Create();
            File.WriteAllText(PreConfigPath, "{ not json");

            Assert.False(await preConfig.RunAsync(PreConfigPath));

            Assert.Null(PreConfig.Read(PreConfigPath, Log));
            Assert.True(File.Exists(PreConfigPath));
            Assert.Equal(1, _config.Config.SetupStep);
        }

        [Fact]
        public async Task AnUnreachableDatabaseStopsAndKeepsTheFile()
        {
            var preConfig = Create(failDatabase: true);
            File.WriteAllText(PreConfigPath, Full);

            Assert.False(await preConfig.RunAsync(PreConfigPath));

            Assert.Equal(1, _config.Config.SetupStep);
            Assert.Empty(_admins);
            Assert.True(File.Exists(PreConfigPath));
        }

        [Fact]
        public async Task TheRealActionsFailWhenTheDatabaseIsUnreachable()
        {
            Create();
            var database = (SharpPress.Services.Database.FeatherDatabase)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(SharpPress.Services.Database.FeatherDatabase));
            var actions = PreConfig.ActionsFor(new ServiceCollection().BuildServiceProvider(), _config, database, Log);

            await Assert.ThrowsAnyAsync<Exception>(() => actions.ConnectDatabase(new MySQL_Config { host = "127.0.0.1", port = 1, database_name = "none", database_username = "none" }));
            await Assert.ThrowsAnyAsync<Exception>(() => actions.AdminExists());
            await Assert.ThrowsAnyAsync<Exception>(() => actions.CreateAdmin(new PreConfigAdmin { Username = "owner" }));
            await Assert.ThrowsAnyAsync<Exception>(() => actions.ApplyTemplate("shop"));
        }

        [Fact]
        public async Task AnEmptyFileStopsAtTheDatabase()
        {
            var preConfig = Create();
            File.WriteAllText(PreConfigPath, "null");

            Assert.NotNull(PreConfig.Read(PreConfigPath, Log));
            Assert.False(await preConfig.RunAsync(PreConfigPath));
            Assert.True(File.Exists(PreConfigPath));
        }

        [Theory]
        [InlineData("", 3306, "site", "web")]
        [InlineData("db", 0, "site", "web")]
        [InlineData("db", 70000, "site", "web")]
        [InlineData("db", 3306, " ", "web")]
        [InlineData("db", 3306, "site", "")]
        public async Task AnIncompleteDatabaseIsNotTried(string host, int port, string name, string user)
        {
            var preConfig = Create();

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile { Database = new PreConfigDatabase { Host = host, Port = port, Name = name, User = user } }));
            Assert.Empty(_connected);
        }

        [Fact]
        public async Task ADatabaseWithoutPasswordUsesAnEmptyOne()
        {
            var preConfig = Create();

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile { Database = new PreConfigDatabase() }));

            Assert.Equal("", Assert.Single(_connected).database_password);
            Assert.Equal(2, _config.Config.SetupStep);
        }

        [Fact]
        public async Task ALongDescriptionStops()
        {
            var preConfig = Create(setupStep: 2, adminExists: true);

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile { Site = new PreConfigSite { Name = "Site", Url = "x.com", Description = new string('a', 301) } }));
            Assert.Equal(2, _config.Config.SetupStep);
        }

        [Fact]
        public async Task AMissingDatabaseSectionStops()
        {
            var preConfig = Create();

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile { Site = new PreConfigSite { Name = "Site", Url = "x.com" } }));
            Assert.Equal(1, _config.Config.SetupStep);
        }

        [Fact]
        public async Task ADatabaseThatIsAlreadySetSkipsTheDatabaseSection()
        {
            var preConfig = Create(setupStep: 2);

            Assert.True(await preConfig.ApplyAsync(new PreConfigFile
            {
                Admin = new PreConfigAdmin { Username = "owner", Email = "owner@example.com", Password = "Str0ng!pass" },
                Site = new PreConfigSite { Name = "Site", Url = "x.com", Timezone = "Nowhere/Fake" }
            }));

            Assert.Empty(_connected);
            Assert.Equal(4, _config.Config.SetupStep);
            Assert.Equal("UTC", _config.Config.SiteSettings!.General!.Timezone);
        }

        [Theory]
        [InlineData("owner", "owner@example.com", "weak")]
        [InlineData("ab", "owner@example.com", "Str0ng!pass")]
        [InlineData("owner", "not-an-email", "Str0ng!pass")]
        public async Task AnInvalidAdminStopsBeforeCreatingIt(string username, string email, string password)
        {
            var preConfig = Create(setupStep: 2);

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile
            {
                Admin = new PreConfigAdmin { Username = username, Email = email, Password = password },
                Site = new PreConfigSite { Name = "Site", Url = "x.com" }
            }));

            Assert.Empty(_admins);
            Assert.Equal(2, _config.Config.SetupStep);
        }

        [Fact]
        public async Task ATakenUsernameStops()
        {
            var preConfig = Create(setupStep: 2, adminError: "the username is taken");

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile
            {
                Admin = new PreConfigAdmin { Username = "owner", Email = "owner@example.com", Password = "Str0ng!pass" },
                Site = new PreConfigSite { Name = "Site", Url = "x.com" }
            }));

            Assert.Equal(2, _config.Config.SetupStep);
        }

        [Fact]
        public async Task AnExistingAdminIsKept()
        {
            var preConfig = Create(setupStep: 2, adminExists: true);

            Assert.True(await preConfig.ApplyAsync(new PreConfigFile { Site = new PreConfigSite { Name = "Site", Url = "x.com" } }));

            Assert.Empty(_admins);
            Assert.Equal(4, _config.Config.SetupStep);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(150)]
        public async Task ASiteNameOfAnyLengthIsAccepted(int length)
        {
            var name = new string('X', length);
            var preConfig = Create();
            File.WriteAllText(PreConfigPath, Full.Replace("My Site", name));

            Assert.True(await preConfig.RunAsync(PreConfigPath));
            Assert.Equal(name, _config.Config.SiteSettings!.General!.SiteName);

            var input = new SharpPress.Pages.SetupModel.AdminInput { SiteName = name };
            var problems = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
            System.ComponentModel.DataAnnotations.Validator.TryValidateObject(input, new System.ComponentModel.DataAnnotations.ValidationContext(input), problems, true);
            Assert.DoesNotContain(problems, problem => problem.MemberNames.Contains(nameof(input.SiteName)));
        }

        [Fact]
        public async Task AMissingSiteNameStops()
        {
            var preConfig = Create(setupStep: 2, adminExists: true);

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile { Site = new PreConfigSite { Url = "x.com" } }));
            Assert.Equal(2, _config.Config.SetupStep);
        }

        [Fact]
        public async Task AMissingUrlStopsAtTheLastStep()
        {
            var preConfig = Create(setupStep: 2, adminExists: true);

            Assert.False(await preConfig.ApplyAsync(new PreConfigFile { Site = new PreConfigSite { Name = "Site" } }));
            Assert.Equal(3, _config.Config.SetupStep);
        }

        [Fact]
        public async Task AFailedTemplateStillFinishesTheSetup()
        {
            var preConfig = Create(setupStep: 3, templateWorks: false);

            Assert.True(await preConfig.ApplyAsync(new PreConfigFile { Language = "xx-invalid-!", Site = new PreConfigSite { Name = "Site", Url = "x.com", Template = " shop " } }));

            Assert.Equal(new[] { "shop" }, _templates);
            Assert.Equal(4, _config.Config.SetupStep);
            Assert.Null(_config.Config.Language);
        }

        [Fact]
        public async Task AnEmailSectionSetsUpSmtp()
        {
            var preConfig = Create(setupStep: 4);

            Assert.True(await preConfig.ApplyAsync(new PreConfigFile
            {
                Email = new PreConfigEmail { Host = " smtp.example.com ", Port = 465, Username = "mail@example.com", Password = "pw", Security = "SSL", FromName = " Shop " }
            }));

            var config = _config.Config;
            Assert.Equal(("smtp.example.com", 465, "mail@example.com", "pw"), (config.email_host, config.email_port, config.email_username, config.email_password));
            Assert.Equal("ssl", config.email_security);
            Assert.True(config.email_useSsl);
            Assert.Equal("", config.email_from);
            Assert.Equal("Shop", config.email_fromName);
            Assert.True(EmailService.IsConfigured(config));
        }

        [Fact]
        public async Task AnEmailSectionWithoutLoginUsesTheFromAddress()
        {
            var preConfig = Create(setupStep: 4);

            Assert.True(await preConfig.ApplyAsync(new PreConfigFile { Email = new PreConfigEmail { Host = "relay", Port = 25, Security = "none", From = "site@example.com" } }));

            var config = _config.Config;
            Assert.Equal("", config.email_username);
            Assert.Equal("site@example.com", config.email_from);
            Assert.False(config.email_useSsl);
            Assert.Equal("none", config.email_security);
        }

        [Theory]
        [InlineData("", 587, "starttls", "a@b.com")]
        [InlineData("smtp", 0, "starttls", "a@b.com")]
        [InlineData("smtp", 70000, "starttls", "a@b.com")]
        [InlineData("smtp", 587, "tls", "a@b.com")]
        [InlineData("smtp", 587, "starttls", "not-an-email")]
        [InlineData("smtp", 587, "starttls", null)]
        public async Task ABadEmailSectionIsSkippedButTheSetupFinishes(string host, int port, string security, string? from)
        {
            var preConfig = Create(setupStep: 4);
            var before = _config.Config.email_host;

            Assert.True(await preConfig.ApplyAsync(new PreConfigFile { Email = new PreConfigEmail { Host = host, Port = port, Security = security, From = from } }));

            Assert.Equal(before, _config.Config.email_host);
        }
    }
}
