using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;
using SharpPress.Themes;

namespace SharpPress.Pages.Admin
{
    public class CustomizeModel : PageModel
    {
        private readonly IUserService _userService;
        private readonly ThemeManager _themes;
        private readonly ThemeSettingsStore _settings;
        private readonly ThemePreviewStore _previews;

        public CustomizeModel(IUserService userService, ThemeManager themes, ThemeSettingsStore settings, ThemePreviewStore previews)
        {
            _userService = userService;
            _themes = themes;
            _settings = settings;
            _previews = previews;
        }

        public InstalledTheme Theme { get; private set; } = null!;
        public IReadOnlyList<IGrouping<string, ThemeSetting>> Groups { get; private set; } = Array.Empty<IGrouping<string, ThemeSetting>>();
        public IReadOnlyDictionary<string, string> Values { get; private set; } = new Dictionary<string, string>();
        public string PreviewToken { get; private set; } = string.Empty;
        public IEnumerable<string> Fonts => ThemeSettingsStore.FontStacks.Keys;

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public SharpPress.Localization.ITranslator ThemeT => HttpContext.RequestServices.GetRequiredService<ThemePages>().TranslatorFor(Theme?.Id ?? _themes.Active.Id);

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Load(null);
            PreviewToken = _previews.Create(Theme.Id, Values);
            return Page();
        }

        public async Task<IActionResult> OnPostPreviewAsync(string token)
        {
            if (!await IsAdminAsync())
                return Unauthorized();

            var themeId = _themes.Active.Id;
            var submitted = Submitted(themeId);
            var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in _themes.SettingsFor(themeId))
            {
                if (submitted.TryGetValue(setting.Key, out var raw) && ThemeSettingsStore.Normalize(setting, raw) is { } value)
                    overrides[setting.Key] = value;
            }

            _previews.Update(token, themeId, overrides);
            return new JsonResult(new { ok = true });
        }

        public async Task<IActionResult> OnPostSaveAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var themeId = _themes.Active.Id;
            var errors = _settings.Save(themeId, Submitted(themeId));
            if (errors.Count > 0)
                TempData["FlashError"] = T.Get("core.admin.customize.checkValues", new { fields = string.Join(", ", errors.Select(error => ThemeT[error])) });
            else
                TempData["Flash"] = T["core.admin.customize.saved"];

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostResetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            _settings.Reset(_themes.Active.Id);
            TempData["Flash"] = T["core.admin.customize.reset"];
            return RedirectToPage();
        }

        private Dictionary<string, string?> Submitted(string themeId)
        {
            var submitted = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in _themes.SettingsFor(themeId))
            {
                var values = Request.Form["setting." + setting.Key];
                submitted[setting.Key] = setting.Type == ThemeSettingTypes.Toggle
                    ? (values.Contains("true") ? "true" : "false")
                    : values.Count > 0 ? values.ToString() : null;
            }

            return submitted;
        }

        private void Load(string? themeId)
        {
            Theme = _themes.Find(themeId) ?? _themes.Active;
            Values = _settings.EffectiveValues(Theme.Id);
            Groups = _themes.SettingsFor(Theme.Id).GroupBy(setting => string.IsNullOrWhiteSpace(setting.Group) ? "General" : setting.Group!).ToList();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
