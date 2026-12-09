using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Pages.Admin;
using SharpPress.Services;
using SharpPress.Services.Database;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace SharpPress.Pages
{
    public class SetupModel : PageModel
    {
        [BindProperty(SupportsGet = true)]
        public int Step { get; set; } = 1;

        [BindProperty]
        public DatabaseInput Step1 { get; set; } = new();

        [BindProperty]
        public AdminInput Step2 { get; set; } = new();

        [BindProperty]
        public SiteInput Step3 { get; set; } = new();

        public string? ErrorMessage { get; set; }

        public List<SiteTemplate> Templates { get; private set; } = new();

        public bool TemplatesUnavailable { get; private set; }

        public IReadOnlyList<string> Languages { get; private set; } = Array.Empty<string>();

        private readonly Logger _logger;
        private readonly FeatherDatabase _database;
        private readonly IAuthenticationService _authService;
        private readonly ConfigManager _configManager;
        private readonly TemplateStore _templates;
        private readonly SharpPress.Services.Localization.TranslationRegistry _translations;

        public SetupModel(FeatherDatabase database, IAuthenticationService authService, ConfigManager configManager, Logger logger, TemplateStore templates, SharpPress.Services.Localization.TranslationRegistry translations)
        {
            _database = database;
            _authService = authService;
            _configManager = configManager;
            _logger = logger;
            _templates = templates;
            _translations = translations;
        }

        public async Task<IActionResult> OnGet()
        {
            var config = _configManager.Config;

            if (config.SetupStep >= 4)
                return RedirectToPage("/Login");

            if (config.SetupStep < 3 && !SharpPress.Services.Localization.TranslationRegistry.IsValidCultureName(config.Language) && Step <= 1)
            {
                Step = 0;
                Languages = _translations.AvailableCultures();
                return Page();
            }

            if (!Request.Query.ContainsKey("step") || Step < 1 || Step > config.SetupStep)
                Step = config.SetupStep;

            if (Step < 2 && _configManager.DatabaseFromEnvironment)
                Step = 2;

            Step1.Host = config.MySQL_Config.host;
            Step1.Port = config.MySQL_Config.port;
            Step1.Database = config.MySQL_Config.database_name;
            Step1.Username = config.MySQL_Config.database_username;
            Step1.Password = config.MySQL_Config.database_password;

            Step3.SiteUrl = config.PanelDomain;
            Step3.Timezone = config.SiteSettings?.General?.Timezone ?? "UTC";
            Step3.AllowRegistration = config.SiteSettings?.Security?.AllowRegistration ?? false;
            Step3.ForceHttps = config.SiteSettings?.Security?.ForceHttps ?? false;

            if (Step == 3)
                await LoadTemplatesAsync();

            return Page();
        }

        public async Task<IActionResult> OnPostLanguageAsync(string? language)
        {
            var config = _configManager.Config;

            if (config.SetupStep >= 4)
                return RedirectToPage("/Login");

            var chosen = _translations.AvailableCultures().FirstOrDefault(code => string.Equals(code, language?.Trim(), StringComparison.OrdinalIgnoreCase));
            if (chosen == null || config.SetupStep >= 3)
                return Redirect("/setup");

            config.Language = chosen;
            await _configManager.SaveConfig();
            Response.Cookies.Append(SharpPress.Middlewares.CultureMiddleware.CookieName, chosen, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, MaxAge = TimeSpan.FromDays(365), Secure = Request.IsHttps });
            return Redirect("/setup");
        }

        public static string NativeName(string code)
        {
            try
            {
                return System.Globalization.CultureInfo.GetCultureInfo(code).NativeName;
            }
            catch (System.Globalization.CultureNotFoundException)
            {
                return code;
            }
        }

        public async Task<IActionResult> OnPostStep1Async()
        {
            var config = _configManager.Config;

            if (config.SetupStep >= 4)
                return RedirectToPage("/Login");

            if (_configManager.DatabaseFromEnvironment)
                return Redirect("/setup?step=2");

            if (!IsValidFor("Step1."))
            {
                Step = 1;
                return Page();
            }

            config.MySQL_Config.host = Step1.Host.Trim();
            config.MySQL_Config.port = Step1.Port;
            config.MySQL_Config.database_name = Step1.Database.Trim();
            config.MySQL_Config.database_username = Step1.Username.Trim();
            config.MySQL_Config.database_password = Step1.Password ?? "";

            try
            {
                _database.Configure(config.MySQL_Config);
            }
            catch (Exception ex)
            {
                ErrorMessage = T.Get("core.setup.step1.failed", new { error = ex.Message });
                Step = 1;
                return Page();
            }

            if (config.SetupStep < 2)
                config.SetupStep = 2;

            await _configManager.SaveConfig();
            await Program.PrepareDatabase(_database, _logger);

            return Redirect("/setup?step=2");
        }

        public async Task<IActionResult> OnPostStep2Async()
        {
            var config = _configManager.Config;

            if (config.SetupStep >= 4)
                return RedirectToPage("/Login");

            if (config.SetupStep < 2)
                return Redirect("/setup");

            if (await AdminExistsAsync())
                return Redirect("/setup?step=3");

            if (!IsValidFor("Step2."))
            {
                Step = 2;
                return Page();
            }

            if (Step2.Password != Step2.ConfirmPassword)
            {
                ErrorMessage = T["core.auth.passwordsDiffer"];
                Step = 2;
                return Page();
            }

            if (await _database.GetByColumn<User>("Username", Step2.Username) != null)
            {
                ErrorMessage = T["core.auth.usernameTaken"];
                Step = 2;
                return Page();
            }

            if (await _database.GetByColumn<User>("Email", Step2.Email) != null)
            {
                ErrorMessage = T["core.auth.emailTaken"];
                Step = 2;
                return Page();
            }

            var admin = new User
            {
                Username = Step2.Username,
                Email = Step2.Email,
                Password = _authService.HashPassword(Step2.Password),
                UUID = Guid.NewGuid().ToString(),
                Roles = UserRole.Admin,
                IsActive = true,
                IsVerified = true
            };
            await _database.SaveData(admin);

            config.SiteSettings = new SiteSettings
            {
                General = new GeneralSettings
                {
                    SiteName = Step2.SiteName,
                    SiteDescription = Step2.SiteDescription ?? "",
                    AdminEmail = Step2.Email,
                    Timezone = "UTC",
                    FooterText = "",
                    DefaultLanguage = SetupLanguage(),
                    EnabledLanguages = new List<string> { SetupLanguage() }
                },
                Security = config.SiteSettings?.Security ?? new SecuritySettings(),
                Advanced = config.SiteSettings?.Advanced ?? new AdvancedSettings()
            };

            if (config.SetupStep < 3)
                config.SetupStep = 3;

            await _configManager.SaveConfig();
            _logger.Log($"✅ Setup step 2 done, admin account created: {Step2.Username}");

            string token = _authService.GenerateJwtToken(admin);
            Response.Cookies.Append("X-Access-Token", token, _authService.CreateAuthCookieOptions());

            return Redirect("/setup?step=3");
        }

        public async Task<IActionResult> OnPostStep3Async()
        {
            var config = _configManager.Config;

            if (config.SetupStep >= 4)
                return RedirectToPage("/Login");

            if (config.SetupStep < 3)
                return Redirect(config.SetupStep < 2 ? "/setup" : "/setup?step=2");

            if (!IsValidFor("Step3."))
            {
                Step = 3;
                await LoadTemplatesAsync();
                return Page();
            }

            SiteTemplate? template = null;
            if (!string.IsNullOrWhiteSpace(Step3.TemplateId))
            {
                template = await FindTemplateAsync(Step3.TemplateId.Trim());
                if (template == null)
                {
                    ErrorMessage = T["core.setup.step3.template.unavailable"];
                    Step = 3;
                    await LoadTemplatesAsync();
                    return Page();
                }
            }

            config.PanelDomain = ConfigManager.NormalizeUrl(Step3.SiteUrl);

            config.SiteSettings = new SiteSettings
            {
                General = new GeneralSettings
                {
                    SiteName = config.SiteSettings?.General?.SiteName ?? "SharpPress",
                    SiteDescription = config.SiteSettings?.General?.SiteDescription ?? "",
                    AdminEmail = config.SiteSettings?.General?.AdminEmail ?? "",
                    Timezone = string.IsNullOrWhiteSpace(Step3.Timezone) ? "UTC" : Step3.Timezone,
                    FooterText = config.SiteSettings?.General?.FooterText ?? "",
                    DefaultLanguage = config.SiteSettings?.General?.DefaultLanguage ?? SetupLanguage(),
                    EnabledLanguages = config.SiteSettings?.General?.EnabledLanguages ?? new List<string> { SetupLanguage() }
                },
                Security = new SecuritySettings
                {
                    ForceHttps = Step3.ForceHttps,
                    AllowRegistration = Step3.AllowRegistration,
                    Require2FA = config.SiteSettings?.Security?.Require2FA ?? false,
                    SessionTimeout = config.SiteSettings?.Security?.SessionTimeout ?? 60
                },
                Advanced = config.SiteSettings?.Advanced ?? new AdvancedSettings()
            };

            config.SetupStep = 4;

            await _configManager.SaveConfig();
            _logger.Log("✅ Setup finished");

            if (template == null)
                return Redirect("/Admin");

            var plan = await _templates.PlanAsync(template);
            var result = new TemplateApplyResult();
            await _templates.ApplyAsync(template, await AdminNameAsync(), result, HttpContext.RequestAborted);
            TempData[TemplatePreviewModel.SummaryKey] = JsonSerializer.Serialize(TemplateSummary.Create(template, plan, result, T));
            return Redirect($"/admin/templates/{template.Id}");
        }

        private async Task LoadTemplatesAsync()
        {
            try
            {
                Templates = (await _templates.ListAsync(HttpContext.RequestAborted)).Where(template => !_templates.IsIncompatible(template)).ToList();
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                TemplatesUnavailable = true;
            }
        }

        private async Task<SiteTemplate?> FindTemplateAsync(string id)
        {
            try
            {
                var template = await _templates.FindAsync(id, HttpContext.RequestAborted);
                return template == null || _templates.IsIncompatible(template) ? null : template;
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                return null;
            }
        }

        private async Task<string> AdminNameAsync()
        {
            var admin = await _database.Query<User>().Where(u => (int)u.Roles >= (int)UserRole.Admin).FirstOrDefaultAsync();
            return admin?.Username ?? "admin";
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        private string SetupLanguage()
        {
            var name = SharpPress.Services.Localization.TranslationRegistry.IsValidCultureName(_configManager.Config.Language) ? _configManager.Config.Language! : System.Globalization.CultureInfo.CurrentUICulture.Name;
            return SharpPress.Services.Localization.TranslationRegistry.IsValidCultureName(name) ? name : SharpPress.Services.Localization.TranslationRegistry.DefaultCulture;
        }

        private async Task<bool> AdminExistsAsync()
        {
            return await _database.Query<User>().Where(u => (int)u.Roles >= (int)UserRole.Admin).FirstOrDefaultAsync() != null;
        }

        private bool IsValidFor(string prefix)
        {
            foreach (var entry in ModelState)
                if (entry.Key.StartsWith(prefix) && entry.Value.ValidationState != ModelValidationState.Valid)
                    return false;

            return true;
        }

        public class DatabaseInput
        {
            [Required(ErrorMessage = "core.setup.step1.hostRequired")]
            public string Host { get; set; } = "localhost";

            [Required(ErrorMessage = "core.setup.step1.portInvalid")]
            [Range(1, 65535, ErrorMessage = "core.setup.step1.portInvalid")]
            public int Port { get; set; } = 3306;

            [Required(ErrorMessage = "core.setup.step1.databaseRequired")]
            public string Database { get; set; } = "sharppress";

            [Required(ErrorMessage = "core.setup.step1.userRequired")]
            public string Username { get; set; } = "root";

            [DataType(DataType.Password)]
            public string? Password { get; set; }
        }

        public class AdminInput
        {
            [Required(ErrorMessage = "core.setup.step2.siteNameRequired")]
            [StringLength(100, MinimumLength = 2, ErrorMessage = "core.setup.step2.siteNameLength")]
            public string SiteName { get; set; } = "";

            [StringLength(300, ErrorMessage = "core.setup.step2.descriptionLength")]
            public string? SiteDescription { get; set; }

            [Required(ErrorMessage = "core.auth.usernameRequired")]
            [StringLength(48, MinimumLength = 3, ErrorMessage = "core.setup.step2.usernameLength")]
            public string Username { get; set; } = "";

            [Required(ErrorMessage = "core.auth.emailRequired")]
            [EmailAddress(ErrorMessage = "core.validation.email")]
            public string Email { get; set; } = "";

            [Required(ErrorMessage = "core.auth.passwordRequired")]
            [StringLength(100, MinimumLength = 8, ErrorMessage = "core.setup.step2.passwordHelp")]
            [RegularExpression(@"^(?=.*[a-z])(?=.*[A-Z])(?=.*\d)(?=.*[^\da-zA-Z]).{8,}$",
                ErrorMessage = "core.setup.step2.passwordHelp")]
            [DataType(DataType.Password)]
            public string Password { get; set; } = "";

            [Required(ErrorMessage = "core.auth.confirmRequired")]
            [DataType(DataType.Password)]
            public string ConfirmPassword { get; set; } = "";
        }

        public class SiteInput
        {
            [Required(ErrorMessage = "core.setup.step3.siteUrlRequired")]
            public string SiteUrl { get; set; } = "";

            public string Timezone { get; set; } = "UTC";

            public bool AllowRegistration { get; set; }

            public bool ForceHttps { get; set; }

            public string? TemplateId { get; set; }
        }
    }
}
