using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Events;
using SharpPress.Models;
using SharpPress.Services;

namespace SharpPress.Pages
{
    public class SettingsModel : PageModel
    {
        private readonly ConfigManager _configManager;
        private readonly IUserService _userService;
        private readonly IEventBus _eventBus;

        private readonly SharpPress.Services.Localization.TranslationRegistry _translations;

        public IReadOnlyList<string> AvailableLanguages => _translations.AvailableCultures();

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public static string LanguageName(string code)
        {
            var info = System.Globalization.CultureInfo.GetCultureInfo(code);
            var native = info.TextInfo.ToTitleCase(info.NativeName);
            return string.Equals(native, info.EnglishName, StringComparison.OrdinalIgnoreCase) ? native : $"{native} ({info.EnglishName})";
        }

        public SettingsModel(ConfigManager configManager, IUserService userService, IEventBus eventBus, SharpPress.Services.Localization.TranslationRegistry translations)
        {
            _translations = translations;
            _configManager = configManager;
            _userService = userService;
            _eventBus = eventBus;
        }

        [BindProperty]
        public SettingsInput Input { get; set; } = new SettingsInput();

        public string ActiveTab { get; set; } = "general";

        public async Task<IActionResult> OnGet()
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var s = _configManager.Config.SiteSettings;

            Input.SiteName = s?.General?.SiteName ?? "";
            Input.SiteDescription = s?.General?.SiteDescription ?? "";
            Input.AdminEmail = s?.General?.AdminEmail ?? "";
            Input.Timezone = s?.General?.Timezone ?? "UTC";
            Input.FooterText = s?.General?.FooterText ?? "";
            Input.HomePage = s?.General?.HomePage ?? "";
            Input.SiteUrl = _configManager.Config.PanelDomain;
            Input.ForceHttps = s?.Security?.ForceHttps ?? false;
            Input.AllowRegistration = s?.Security?.AllowRegistration ?? false;
            Input.Require2FA = s?.Security?.Require2FA ?? false;
            Input.SessionTimeout = s?.Security?.SessionTimeout ?? 60;
            Input.EnableCache = s?.Advanced?.EnableCache ?? true;
            Input.MaintenanceMode = s?.Advanced?.MaintenanceMode ?? false;
            Input.CustomCss = s?.Advanced?.CustomCss ?? "";
            var languages = SharpPress.Middlewares.CultureMiddleware.Options(_configManager.Config);
            Input.DefaultLanguage = languages.Default;
            Input.EnabledLanguages = languages.Enabled.ToList();

            return Page();
        }

        public async Task<IActionResult> OnPost(string activeTab = "general")
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            ActiveTab = activeTab;
            ModelState.Clear();

            var available = AvailableLanguages;
            var defaultLanguage = available.FirstOrDefault(code => string.Equals(code, Input.DefaultLanguage, StringComparison.OrdinalIgnoreCase)) ?? SharpPress.Services.Localization.TranslationRegistry.DefaultCulture;
            var enabledLanguages = (Input.EnabledLanguages ?? new List<string>())
                .Select(code => available.FirstOrDefault(item => string.Equals(item, code, StringComparison.OrdinalIgnoreCase)))
                .Where(code => code != null)
                .Select(code => code!)
                .Prepend(defaultLanguage)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var newSettings = new SiteSettings
            {
                General = new GeneralSettings
                {
                    SiteName = Input.SiteName ?? "",
                    SiteDescription = Input.SiteDescription ?? "",
                    AdminEmail = Input.AdminEmail ?? "",
                    Timezone = TimeZones.IsKnown(Input.Timezone) ? Input.Timezone : "UTC",
                    FooterText = Input.FooterText ?? "",
                    HomePage = (Input.HomePage ?? "").Trim(),
                    DefaultLanguage = defaultLanguage,
                    EnabledLanguages = enabledLanguages
                },
                Security = new SecuritySettings
                {
                    ForceHttps = Input.ForceHttps,
                    AllowRegistration = Input.AllowRegistration,
                    Require2FA = Input.Require2FA,
                    SessionTimeout = Input.SessionTimeout
                },
                Advanced = new AdvancedSettings
                {
                    EnableCache = Input.EnableCache,
                    MaintenanceMode = Input.MaintenanceMode,
                    CustomCss = Input.CustomCss ?? ""
                }
            };

            var saving = new SettingsSavingEvent(newSettings);
            if (!await _eventBus.PublishCancellableAsync(saving))
            {
                TempData["ErrorMessage"] = saving.CancelReason ?? T["core.admin.settings.cancelled"];
                return RedirectToPage("/Admin/Settings", new { tab = activeTab });
            }

            var previousDefault = _configManager.Config.SiteSettings?.General?.DefaultLanguage;
            if (!string.Equals(previousDefault, defaultLanguage, StringComparison.OrdinalIgnoreCase))
                Response.Cookies.Append(SharpPress.Middlewares.CultureMiddleware.CookieName, defaultLanguage, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, MaxAge = TimeSpan.FromDays(365), Secure = Request.IsHttps });

            _configManager.Config.SiteSettings = newSettings;
            _configManager.Config.PanelDomain = ConfigManager.NormalizeUrl(Input.SiteUrl);

            await _configManager.SaveConfig();
            await _eventBus.PublishAsync(new SettingsUpdatedEvent(newSettings, user.Username));
            TempData["SuccessMessage"] = T["core.admin.settings.saved"];

            return RedirectToPage("/Admin/Settings", new { tab = activeTab });
        }

        public class SettingsInput
        {
            public string SiteName { get; set; }
            public string SiteDescription { get; set; }
            public string SiteUrl { get; set; }
            public string AdminEmail { get; set; }
            public string Timezone { get; set; }
            public string FooterText { get; set; }
            public string HomePage { get; set; } = "";
            public bool ForceHttps { get; set; }
            public bool AllowRegistration { get; set; }
            public bool Require2FA { get; set; }
            public int SessionTimeout { get; set; }
            public bool EnableCache { get; set; }
            public bool MaintenanceMode { get; set; }
            public string CustomCss { get; set; }
            public string DefaultLanguage { get; set; } = "en";
            public List<string> EnabledLanguages { get; set; } = new();
        }
    }
}