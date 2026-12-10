using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using SharpPress.Events;
using SharpPress.Helpers;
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

        public IReadOnlyList<Post> PublishedPages { get; private set; } = Array.Empty<Post>();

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

        public string ActiveTab { get; set; } = SettingsTabs.General;

        public FormStatus? Status { get; set; }

        public async Task<IActionResult> OnGet(string? tab = null)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            ActiveTab = SettingsTabs.Normalize(tab);
            await LoadPagesAsync();
            LoadInput();
            if (TempData["SuccessMessage"] is string saved) Status = new FormStatus("success", saved);
            if (TempData["ErrorMessage"] is string failed) Status = new FormStatus("danger", failed);
            return Page();
        }

        private async Task LoadPagesAsync()
        {
            var posts = HttpContext.RequestServices.GetRequiredService<IPostService>();
            PublishedPages = (await posts.GetPublishedPostsAsync())
                .Where(post => post.Type == PostType.Page)
                .OrderBy(post => post.Title)
                .ToList();
        }

        private void LoadInput()
        {
            var s = _configManager.Config.SiteSettings;

            Input.SiteName = s?.General?.SiteName ?? "";
            Input.SiteDescription = s?.General?.SiteDescription ?? "";
            Input.AdminEmail = s?.General?.AdminEmail ?? "";
            Input.Timezone = s?.General?.Timezone ?? "UTC";
            Input.FooterText = s?.General?.FooterText ?? "";
            var (homePath, homeSlug) = HomeRoute.Choice(s?.General?.HomePage);
            Input.HomeMode = homePath != null ? "path" : homeSlug != null ? "page" : "latest";
            Input.HomePath = homePath ?? "";
            Input.HomePageSlug = homeSlug ?? "";
            Input.PostsPage = s?.General?.PostsPage ?? "";
            Input.PostsPerPage = s?.General?.PostsPerPage ?? 0;
            Input.DiscourageSearchEngines = s?.General?.DiscourageSearchEngines ?? false;
            var permalink = s?.General?.Permalink ?? "";
            Input.PermalinkChoice = Permalinks.Presets.Contains(permalink) ? permalink : "custom";
            Input.PermalinkCustom = Permalinks.Presets.Contains(permalink) ? "" : permalink;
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
        }

        private IActionResult Finish(bool saved, string message)
        {
            if (!Request.Headers.ContainsKey("HX-Request"))
            {
                TempData[saved ? "SuccessMessage" : "ErrorMessage"] = message;
                return RedirectToPage("/Admin/Settings", new { tab = ActiveTab });
            }

            Status = new FormStatus(saved ? "success" : "danger", message);
            if (saved) LoadInput();
            return new PartialViewResult
            {
                ViewName = "_SettingsForm",
                ViewData = new ViewDataDictionary<SettingsModel>(MetadataProvider, ModelState) { Model = this }
            };
        }

        public string SiteRoot => SharpPress.Services.Themes.ThemePages.SiteUrl(_configManager.Config.PanelDomain, Request).TrimEnd('/');

        public string CustomExample
        {
            get
            {
                var custom = (Input.PermalinkCustom ?? "").Trim();
                return custom.Length > 0 && Permalinks.Validate(custom) == null ? SiteRoot + Permalinks.Example(custom, DateTime.UtcNow) : "";
            }
        }

        public IReadOnlyList<PermalinkOption> PermalinkOptions => new[]
        {
            new PermalinkOption("", "core.admin.permalinks.type"),
            new PermalinkOption("/{slug}", "core.admin.permalinks.name"),
            new PermalinkOption("/{year}/{month}/{slug}", "core.admin.permalinks.month"),
            new PermalinkOption("/{year}/{month}/{day}/{slug}", "core.admin.permalinks.day"),
            new PermalinkOption("/archives/{id}", "core.admin.permalinks.numeric")
        }.Select(option => option with { Example = SiteRoot + Permalinks.Example(option.Value, DateTime.UtcNow) }).ToList();

        private (string Pattern, string? Error) PermalinkChoice(IEnumerable<string> languages)
        {
            var custom = Input.PermalinkChoice == "custom";
            var pattern = custom ? (Input.PermalinkCustom ?? "").Trim() : Input.PermalinkChoice ?? "";
            if (custom && pattern.Length == 0)
                return ("", T["core.admin.permalinks.needsSlug"]);
            var key = Permalinks.Validate(pattern, languages);
            return key == null ? (pattern, null) : ("", T[key]);
        }

        private bool IsPublishedPage(string slug)
            => PublishedPages.Any(page => string.Equals(page.Slug, slug, StringComparison.OrdinalIgnoreCase));

        private (string HomePage, string? Error) HomeChoice()
        {
            switch (Input.HomeMode)
            {
                case "page":
                    var slug = (Input.HomePageSlug ?? "").Trim();
                    return IsPublishedPage(slug) ? (slug, null) : ("", T["core.admin.reading.pageMissing"]);
                case "path":
                    var path = (Input.HomePath ?? "").Trim();
                    return HomeRoute.Choice(path).Path != null ? (path, null) : ("", T["core.admin.reading.badPath"]);
                default:
                    return ("", null);
            }
        }

        private (string PostsPage, string? Error) PostsPageChoice(string homePage)
        {
            if (Input.HomeMode != "page")
                return ("", null);

            var slug = (Input.PostsPage ?? "").Trim();
            if (slug.Length == 0)
                return ("", null);
            if (string.Equals(slug, homePage, StringComparison.OrdinalIgnoreCase))
                return ("", T["core.admin.reading.postsPageSame"]);
            return IsPublishedPage(slug) ? (slug, null) : ("", T["core.admin.reading.pageMissing"]);
        }

        public async Task<IActionResult> OnPost(string? tab = null)
        {
            var user = await _userService.GetUserAsync(User);
            if (user == null || !user.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            ActiveTab = SettingsTabs.Normalize(tab);
            ModelState.Clear();
            await LoadPagesAsync();

            var available = AvailableLanguages;
            var defaultLanguage = available.FirstOrDefault(code => string.Equals(code, Input.DefaultLanguage, StringComparison.OrdinalIgnoreCase)) ?? SharpPress.Services.Localization.TranslationRegistry.DefaultCulture;
            var enabledLanguages = (Input.EnabledLanguages ?? new List<string>())
                .Select(code => available.FirstOrDefault(item => string.Equals(item, code, StringComparison.OrdinalIgnoreCase)))
                .Where(code => code != null)
                .Select(code => code!)
                .Prepend(defaultLanguage)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var (homePage, homeError) = HomeChoice();
            if (homeError != null)
                return Finish(false, homeError);
            var (postsPage, postsError) = PostsPageChoice(homePage);
            if (postsError != null)
                return Finish(false, postsError);
            var (permalink, permalinkError) = PermalinkChoice(enabledLanguages);
            if (permalinkError != null)
                return Finish(false, permalinkError);

            var newSettings = new SiteSettings
            {
                General = new GeneralSettings
                {
                    SiteName = Input.SiteName ?? "",
                    SiteDescription = Input.SiteDescription ?? "",
                    AdminEmail = Input.AdminEmail ?? "",
                    Timezone = TimeZones.IsKnown(Input.Timezone) ? Input.Timezone : "UTC",
                    FooterText = Input.FooterText ?? "",
                    HomePage = homePage,
                    PostsPage = postsPage,
                    PostsPerPage = Math.Clamp(Input.PostsPerPage, 0, 50),
                    DiscourageSearchEngines = Input.DiscourageSearchEngines,
                    Permalink = permalink,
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
                return Finish(false, saving.CancelReason ?? T["core.admin.settings.cancelled"]);
            }

            var previousDefault = _configManager.Config.SiteSettings?.General?.DefaultLanguage;
            if (!string.Equals(previousDefault, defaultLanguage, StringComparison.OrdinalIgnoreCase))
                Response.Cookies.Append(SharpPress.Middlewares.CultureMiddleware.CookieName, defaultLanguage, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, IsEssential = true, MaxAge = TimeSpan.FromDays(365), Secure = Request.IsHttps });

            _configManager.Config.SiteSettings = newSettings;
            _configManager.Config.PanelDomain = ConfigManager.NormalizeUrl(Input.SiteUrl);

            await _configManager.SaveConfig();
            Permalinks.Use(permalink);
            await _eventBus.PublishAsync(new SettingsUpdatedEvent(newSettings, user.Username));
            return Finish(true, T["core.admin.settings.saved"]);
        }

        public class SettingsInput
        {
            public string SiteName { get; set; }
            public string SiteDescription { get; set; }
            public string SiteUrl { get; set; }
            public string AdminEmail { get; set; }
            public string Timezone { get; set; }
            public string FooterText { get; set; }
            public string HomeMode { get; set; } = "latest";
            public string HomePageSlug { get; set; } = "";
            public string HomePath { get; set; } = "";
            public string PostsPage { get; set; } = "";
            public int PostsPerPage { get; set; }
            public bool DiscourageSearchEngines { get; set; }
            public string PermalinkChoice { get; set; } = "";
            public string PermalinkCustom { get; set; } = "";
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

    public static class SettingsTabs
    {
        public const string General = "general";
        public const string Reading = "reading";
        public const string Permalinks = "permalinks";
        public const string Languages = "languages";
        public const string Security = "security";
        public const string Advanced = "advanced";

        public static string Normalize(string? tab)
        {
            var value = (tab ?? "").Trim().ToLowerInvariant();
            return value is General or Reading or Permalinks or Languages or Security or Advanced ? value : General;
        }
    }

    public sealed record PermalinkOption(string Value, string LabelKey, string Example = "");
}
