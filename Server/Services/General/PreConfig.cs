using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;
using SharpPress.Models;
using SharpPress.Pages;
using SharpPress.Services.Database;

namespace SharpPress.Services.General
{
    public sealed class PreConfigFile
    {
        public string? Language { get; set; }
        public PreConfigDatabase? Database { get; set; }
        public PreConfigAdmin? Admin { get; set; }
        public PreConfigSite? Site { get; set; }
        public PreConfigEmail? Email { get; set; }
    }

    public sealed class PreConfigEmail
    {
        public string Host { get; set; } = "";
        public int Port { get; set; } = 587;
        public string? Username { get; set; }
        public string? Password { get; set; }
        public string Security { get; set; } = "starttls";
        public string? From { get; set; }
        public string? FromName { get; set; }
    }

    public sealed class PreConfigDatabase
    {
        public string Host { get; set; } = "localhost";
        public int Port { get; set; } = 3306;
        public string Name { get; set; } = "sharppress";
        public string User { get; set; } = "root";
        public string? Password { get; set; }
    }

    public sealed class PreConfigAdmin
    {
        public string Username { get; set; } = "";
        public string Email { get; set; } = "";
        public string Password { get; set; } = "";
    }

    public sealed class PreConfigSite
    {
        public string Name { get; set; } = "";
        public string? Description { get; set; }
        public string Url { get; set; } = "";
        public string Timezone { get; set; } = "UTC";
        public bool AllowRegistration { get; set; }
        public bool ForceHttps { get; set; }
        public string? Template { get; set; }
    }

    public sealed class PreConfigActions
    {
        public required Func<MySQL_Config, Task> ConnectDatabase { get; init; }
        public required Func<Task<bool>> AdminExists { get; init; }
        public required Func<PreConfigAdmin, Task<string?>> CreateAdmin { get; init; }
        public required Func<string, Task<bool>> ApplyTemplate { get; init; }
    }

    public class PreConfig
    {
        public const string FileName = "pre.config";

        private readonly ConfigManager _config;
        private readonly Logger _logger;
        private readonly PreConfigActions _actions;

        public PreConfig(ConfigManager config, Logger logger, PreConfigActions actions)
        {
            _config = config;
            _logger = logger;
            _actions = actions;
        }

        public static PreConfigActions ActionsFor(IServiceProvider services, ConfigManager configManager, FeatherDatabase database, Logger logger)
        {
            async Task<User?> FirstAdmin() => await database.Query<User>().Where(u => (int)u.Roles >= (int)UserRole.Admin).FirstOrDefaultAsync();

            return new PreConfigActions
            {
                ConnectDatabase = async mysql =>
                {
                    database.Configure(mysql);
                    await Program.PrepareDatabase(database, logger);
                    await configManager.AttachDatabaseAsync(database);
                },
                AdminExists = async () => await FirstAdmin() != null,
                CreateAdmin = async admin =>
                {
                    if (await database.GetByColumn<User>("Username", admin.Username) != null)
                        return "the username is taken";
                    if (await database.GetByColumn<User>("Email", admin.Email) != null)
                        return "the email is taken";

                    using var scope = services.CreateScope();
                    await database.SaveData(new User
                    {
                        Username = admin.Username,
                        Email = admin.Email,
                        Password = scope.ServiceProvider.GetRequiredService<IAuthenticationService>().HashPassword(admin.Password),
                        UUID = Guid.NewGuid().ToString(),
                        Roles = UserRole.Admin,
                        IsActive = true,
                        IsVerified = true
                    });
                    return null;
                },
                ApplyTemplate = async id =>
                {
                    var result = await services.GetRequiredService<TemplateStore>().ApplyAsync(id, (await FirstAdmin())?.Username ?? "admin");
                    return result.Succeeded;
                }
            };
        }

        public static PreConfigFile? Read(string path, Logger logger)
        {
            if (!File.Exists(path))
                return null;

            try
            {
                return JsonConvert.DeserializeObject<PreConfigFile>(File.ReadAllText(path)) ?? new PreConfigFile();
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                logger.LogError($"{FileName} could not be read: {ex.Message}");
                return null;
            }
        }

        public async Task<bool> RunAsync(string path)
        {
            if (!File.Exists(path))
                return false;

            if (_config.Config.SetupStep >= 4)
            {
                _logger.Log($"ℹ️ The site is already set up, {FileName} was ignored and removed.");
                Remove(path);
                return false;
            }

            var file = Read(path, _logger);
            if (file == null)
                return false;

            _logger.Log($"⚙️ Setting up the site from {FileName}");
            var done = await ApplyAsync(file);
            if (done)
            {
                Remove(path);
                _logger.Log($"✅ Site set up from {FileName}, the file was removed.");
            }
            else
            {
                _logger.LogError($"{FileName} did not finish the setup, the rest can be done at /setup. Fix the file and restart to try again.");
            }

            return done;
        }

        public async Task<bool> ApplyAsync(PreConfigFile file)
        {
            var config = _config.Config;

            if (!string.IsNullOrWhiteSpace(file.Language) && SharpPress.Services.Localization.TranslationRegistry.IsValidCultureName(file.Language.Trim()))
                config.Language = file.Language.Trim();

            if (config.SetupStep < 2 && !await DatabaseAsync(file.Database))
                return false;

            if (config.SetupStep < 3 && !await AdminAsync(file))
                return false;

            if (config.SetupStep < 4 && !await SiteAsync(file.Site))
                return false;

            if (!string.IsNullOrWhiteSpace(file.Site?.Template) && !await _actions.ApplyTemplate(file.Site.Template.Trim()))
                _logger.LogError($"Template '{file.Site.Template.Trim()}' could not be applied, the site was set up without it.");

            if (file.Email != null)
                await EmailAsync(file.Email);

            return true;
        }

        private async Task EmailAsync(PreConfigEmail email)
        {
            var security = (email.Security ?? "").Trim().ToLowerInvariant();
            var from = string.IsNullOrWhiteSpace(email.From) ? (email.Username ?? "").Trim() : email.From.Trim();
            if (string.IsNullOrWhiteSpace(email.Host) || email.Port is < 1 or > 65535 || !EmailService.SecurityModes.Contains(security)
                || from.Length == 0 || !new EmailAddressAttribute().IsValid(from))
            {
                _logger.LogError($"The Email section in {FileName} is not valid, it needs a Host, a Port from 1 to 65535, Security of none, ssl or starttls, and a From address or a Username that is an email. The site was set up without email.");
                return;
            }

            var config = _config.Config;
            config.email_host = email.Host.Trim();
            config.email_port = email.Port;
            config.email_username = (email.Username ?? "").Trim();
            config.email_password = email.Password ?? "";
            config.email_security = security;
            config.email_useSsl = security != "none";
            config.email_from = (email.From ?? "").Trim();
            config.email_fromName = (email.FromName ?? "").Trim();
            await _config.SaveConfig();
            _logger.Log($"✅ Email set up from {FileName}: {config.email_host}:{config.email_port}");
        }

        private async Task<bool> DatabaseAsync(PreConfigDatabase? database)
        {
            if (database == null || string.IsNullOrWhiteSpace(database.Host) || string.IsNullOrWhiteSpace(database.Name) || string.IsNullOrWhiteSpace(database.User) || database.Port is < 1 or > 65535)
            {
                _logger.LogError($"{FileName} needs a Database section with Host, Port, Name and User.");
                return false;
            }

            var mysql = new MySQL_Config
            {
                host = database.Host.Trim(),
                port = database.Port,
                database_name = database.Name.Trim(),
                database_username = database.User.Trim(),
                database_password = database.Password ?? ""
            };

            try
            {
                await _actions.ConnectDatabase(mysql);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogError($"The database in {FileName} could not be reached: {ex.Message}");
                return false;
            }

            _config.Config.MySQL_Config = mysql;
            if (_config.Config.SetupStep < 2)
                _config.Config.SetupStep = 2;
            await _config.SaveConfig();
            return true;
        }

        private async Task<bool> AdminAsync(PreConfigFile file)
        {
            var config = _config.Config;
            var site = file.Site;
            if (site == null || string.IsNullOrWhiteSpace(site.Name))
            {
                _logger.LogError($"{FileName} needs a Site section with a Name.");
                return false;
            }

            if ((site.Description?.Length ?? 0) > 300)
            {
                _logger.LogError($"{FileName} has a site Description that is longer than 300 characters.");
                return false;
            }

            if (!await _actions.AdminExists())
            {
                var admin = file.Admin;
                var input = new SetupModel.AdminInput
                {
                    SiteName = site.Name.Trim(),
                    SiteDescription = site.Description,
                    Username = admin?.Username?.Trim() ?? "",
                    Email = admin?.Email?.Trim() ?? "",
                    Password = admin?.Password ?? "",
                    ConfirmPassword = admin?.Password ?? ""
                };
                var problems = new List<ValidationResult>();
                if (!Validator.TryValidateObject(input, new ValidationContext(input), problems, true))
                {
                    var fields = string.Join(", ", problems.SelectMany(problem => problem.MemberNames).Distinct());
                    _logger.LogError($"The Admin section in {FileName} is not valid ({fields}). The password needs 8 or more characters with a lower case letter, an upper case letter, a digit and a symbol.");
                    return false;
                }

                var error = await _actions.CreateAdmin(new PreConfigAdmin { Username = input.Username, Email = input.Email, Password = input.Password });
                if (error != null)
                {
                    _logger.LogError($"The admin account from {FileName} was not created: {error}");
                    return false;
                }

                _logger.Log($"✅ Admin account created from {FileName}: {input.Username}");
            }

            var language = Language();
            config.SiteSettings = new SiteSettings
            {
                General = new GeneralSettings
                {
                    SiteName = site.Name.Trim(),
                    SiteDescription = site.Description ?? "",
                    AdminEmail = file.Admin?.Email?.Trim() ?? config.SiteSettings?.General?.AdminEmail ?? "",
                    Timezone = "UTC",
                    FooterText = "",
                    DefaultLanguage = language,
                    EnabledLanguages = new List<string> { language }
                },
                Security = config.SiteSettings?.Security ?? new SecuritySettings(),
                Advanced = config.SiteSettings?.Advanced ?? new AdvancedSettings()
            };
            config.SetupStep = 3;
            await _config.SaveConfig();
            return true;
        }

        private async Task<bool> SiteAsync(PreConfigSite? site)
        {
            if (site == null || string.IsNullOrWhiteSpace(site.Url))
            {
                _logger.LogError($"{FileName} needs a Site section with the Url of the site.");
                return false;
            }

            var config = _config.Config;
            var general = config.SiteSettings?.General ?? new GeneralSettings();
            general.Timezone = TimeZones.IsKnown(site.Timezone) ? site.Timezone : "UTC";
            config.PanelDomain = ConfigManager.NormalizeUrl(site.Url);
            config.SiteSettings = new SiteSettings
            {
                General = general,
                Security = new SecuritySettings
                {
                    ForceHttps = site.ForceHttps,
                    AllowRegistration = site.AllowRegistration,
                    Require2FA = config.SiteSettings?.Security?.Require2FA ?? false,
                    SessionTimeout = config.SiteSettings?.Security?.SessionTimeout ?? 60
                },
                Advanced = config.SiteSettings?.Advanced ?? new AdvancedSettings()
            };
            config.SetupStep = 4;
            await _config.SaveConfig();
            return true;
        }

        private string Language()
        {
            var name = _config.Config.Language;
            return !string.IsNullOrWhiteSpace(name) && SharpPress.Services.Localization.TranslationRegistry.IsValidCultureName(name) ? name : SharpPress.Services.Localization.TranslationRegistry.DefaultCulture;
        }

        private void Remove(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogError($"{FileName} could not be removed, delete it by hand because it holds passwords: {ex.Message}");
            }
        }
    }
}
