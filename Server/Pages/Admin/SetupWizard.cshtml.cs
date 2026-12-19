using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Plugins;
using SharpPress.Services;
using SharpPress.Services.Localization;
using SharpPress.Services.Themes;

namespace SharpPress.Pages.Admin
{
    public class SetupWizardModel : PageModel
    {
        private readonly IUserService _users;
        private readonly SetupQueue _queue;
        private readonly PluginSettingsStore _pluginSettings;
        private readonly ThemeManager _themes;
        private readonly ThemeSettingsStore _themeSettings;
        private readonly TranslationRegistry _translations;

        public SetupWizardModel(IUserService users, SetupQueue queue, PluginSettingsStore pluginSettings, ThemeManager themes, ThemeSettingsStore themeSettings, TranslationRegistry translations)
        {
            _users = users;
            _queue = queue;
            _pluginSettings = pluginSettings;
            _themes = themes;
            _themeSettings = themeSettings;
            _translations = translations;
        }

        public SetupStep? Step { get; private set; }
        public int Total { get; private set; }
        public string Title { get; private set; } = string.Empty;
        public SharpPress.Localization.ITranslator StepT { get; private set; } = null!;
        public IReadOnlyList<PluginFieldView> PluginFields { get; private set; } = Array.Empty<PluginFieldView>();
        public IReadOnlyList<ThemeFieldView> ThemeFields { get; private set; } = Array.Empty<ThemeFieldView>();
        public string PageHtml { get; private set; } = string.Empty;
        public IReadOnlyList<string> PageErrors { get; private set; } = Array.Empty<string>();

        [BindProperty(SupportsGet = true)]
        public string? Open { get; set; }

        public const string StayField = SharpPress.Plugins.ISetupPage.StayField;

        public bool IsOpened => OpenedStep() != null;

        private SetupStep? OpenedStep()
        {
            if (string.IsNullOrWhiteSpace(Open) || !Open.Contains('/'))
                return null;
            var step = new SetupStep(SetupStep.Page, Open);
            return _queue.FindPage(step) != null ? step : null;
        }

        private SetupStep? CurrentStep() => OpenedStep() ?? _queue.Current;

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (!await LoadAsync(null, Array.Empty<string>()))
                return Redirect(Request.PathBase + "/admin");

            return Page();
        }

        public async Task<IActionResult> OnPostSaveAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var step = CurrentStep();
            if (step == null)
                return Redirect(Request.PathBase + "/admin");

            if (step.Kind == SetupStep.Page && _queue.FindPage(step) is { } page)
            {
                var errors = await page.SaveAsync(new SharpPress.Plugins.SetupPageRequest(HttpContext, Request.Form, Array.Empty<string>()));
                if (errors.Count > 0)
                {
                    await LoadAsync(Request.Form, errors);
                    return Page();
                }

                if (Request.Form.ContainsKey(StayField))
                {
                    await LoadAsync(null, Array.Empty<string>());
                    return Page();
                }

                if (IsOpened)
                {
                    TempData["Flash"] = T["core.admin.setupWizard.saved"];
                    return Redirect(Request.PathBase + "/admin");
                }
            }
            else if (step.Kind == SetupStep.Plugin && _pluginSettings.FindSection(step.Id) is { } section)
            {
                var values = _pluginSettings.Get(step.Id, section.SettingsType);
                var invalid = SharpPress.Pages.PluginSettingsModel.Apply(section.SetupProperties, values, Request.Form);
                if (invalid != null)
                {
                    TempData["FlashError"] = T.Get("core.admin.plugins.invalidValue", new { name = invalid });
                    return RedirectToPage();
                }

                _pluginSettings.Save(step.Id, values);
            }
            else if (step.Kind == SetupStep.Theme)
            {
                var merged = _themeSettings.EffectiveValues(step.Id).ToDictionary(pair => pair.Key, pair => (string?)pair.Value, StringComparer.OrdinalIgnoreCase);
                foreach (var setting in _queue.ThemeFields(step.Id))
                {
                    var submitted = Request.Form["setting." + setting.Key];
                    merged[setting.Key] = setting.Type == SharpPress.Themes.ThemeSettingTypes.Toggle
                        ? (submitted.Contains("true") ? "true" : "false")
                        : submitted.Count > 0 ? submitted.ToString() : merged.GetValueOrDefault(setting.Key);
                }

                var errors = _themeSettings.Save(step.Id, merged);
                if (errors.Count > 0)
                {
                    TempData["FlashError"] = T.Get("core.admin.customize.checkValues", new { fields = string.Join(", ", errors) });
                    return RedirectToPage();
                }
            }

            _queue.Complete(step);
            return Next();
        }

        public async Task<IActionResult> OnPostSkipAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (IsOpened)
                return Redirect(Request.PathBase + "/admin");

            if (_queue.Current is { } step)
                _queue.Complete(step);
            return Next();
        }

        public async Task<IActionResult> OnPostSkipAllAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            _queue.Clear();
            return Redirect(Request.PathBase + "/admin");
        }

        private IActionResult Next()
        {
            if (_queue.Current != null)
                return RedirectToPage();

            TempData["Flash"] = T["core.admin.setupWizard.done"];
            return Redirect(Request.PathBase + "/admin");
        }

        private async Task<bool> LoadAsync(IFormCollection? form, IReadOnlyList<string> errors)
        {
            Step = CurrentStep();
            Total = IsOpened ? 1 : _queue.Steps.Count;
            if (Step == null)
                return false;

            if (Step.Kind == SetupStep.Page)
            {
                var page = _queue.FindPage(Step)!;
                StepT = _translations.ForPlugin(Step.PageParts.Plugin);
                Title = StepT[page.Title];
                PageErrors = errors;
                PageHtml = await page.HtmlAsync(new SharpPress.Plugins.SetupPageRequest(HttpContext, form, errors));
            }
            else if (Step.Kind == SetupStep.Plugin)
            {
                var section = _pluginSettings.FindSection(Step.Id)!;
                StepT = _translations.ForPlugin(Step.Id);
                Title = StepT[section.Title];
                var values = _pluginSettings.Get(Step.Id, section.SettingsType);
                PluginFields = section.SetupProperties.Select(property => new PluginFieldView(property, values, StepT)).ToList();
            }
            else
            {
                var theme = _themes.Find(Step.Id)!;
                StepT = HttpContext.RequestServices.GetRequiredService<ThemePages>().TranslatorFor(theme.Id);
                Title = StepT[theme.Name];
                var values = _themeSettings.EffectiveValues(theme.Id);
                ThemeFields = _queue.ThemeFields(theme.Id).Select(setting => new ThemeFieldView(setting, values.GetValueOrDefault(setting.Key) ?? string.Empty, StepT)).ToList();
            }

            return true;
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        private async Task<bool> IsAdminAsync()
        {
            var user = await _users.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
