using SharpPress.Pages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.General;
using SharpPress.Services.Themes;

namespace SharpPress.Pages.Admin
{
    public sealed record ThemeCardView(
        InstalledTheme Theme,
        string ActiveId,
        IReadOnlyList<string> Problems,
        StoreTheme? Offer,
        AutoUpdateToggle Toggle,
        bool CanDelete,
        string? ScreenshotUrl,
        string? IconUrl,
        IReadOnlyList<string> Requires,
        SharpPress.Localization.ITranslator Strings);

    [RequestSizeLimit(ThemeInstaller.MaxPackageBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ThemeInstaller.MaxPackageBytes)]
    public class ThemesModel : PageModel
    {
        public const string ScreenshotFile = "screenshot.png";

        private readonly IUserService _userService;
        private readonly ThemeManager _themes;
        private readonly ThemeInstaller _installer;
        private readonly ThemeSettingsStore _settings;
        private readonly ThemePreviewStore _previews;

        public ThemesModel(IUserService userService, ThemeManager themes, ThemeInstaller installer, ThemeSettingsStore settings, ThemePreviewStore previews)
        {
            _userService = userService;
            _themes = themes;
            _installer = installer;
            _settings = settings;
            _previews = previews;
        }

        public IReadOnlyList<InstalledTheme> Themes { get; private set; } = Array.Empty<InstalledTheme>();
        public string ActiveId { get; private set; } = string.Empty;
        public IReadOnlyDictionary<string, StoreTheme> Updates { get; private set; } = new Dictionary<string, StoreTheme>(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyCollection<string> AutoThemes { get; private set; } = Array.Empty<string>();

        public IReadOnlyList<string> ProblemsFor(InstalledTheme theme) => _themes.ProblemsFor(theme.Id);

        public SharpPress.Localization.ITranslator TranslatorFor(string themeId)
            => HttpContext.RequestServices.GetRequiredService<ThemePages>().TranslatorFor(themeId);

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public ThemeCardView CardFor(InstalledTheme theme)
        {
            var offer = Updates.TryGetValue(theme.Id, out var found) ? found : null;
            var autoOn = AutoThemes.Contains(theme.Id, StringComparer.OrdinalIgnoreCase);
            return new ThemeCardView(
                theme,
                ActiveId,
                ProblemsFor(theme),
                offer,
                AutoUpdates.ToggleFor("id", theme.Id, autoOn),
                CanDelete(theme, ActiveId, Themes),
                ScreenshotUrl(theme),
                IconUrl(theme),
                RequiresOf(theme),
                TranslatorFor(theme.Id));
        }

        public static string? IconUrl(InstalledTheme theme)
        {
            var icon = theme.Manifest?.Icon;
            if (icon == null || !ThemeManifestReader.IsValidIconPath(icon) || !System.IO.File.Exists(Path.Combine(theme.Directory, icon)))
                return null;

            return $"/theme-assets/{theme.Id}/{icon}";
        }

        public static string? ScreenshotUrl(InstalledTheme theme)
            => System.IO.File.Exists(Path.Combine(theme.Directory, ScreenshotFile))
                ? $"/admin/appearance/themes?handler=Screenshot&id={Uri.EscapeDataString(theme.Id)}"
                : null;

        public static IReadOnlyList<string> RequiresOf(InstalledTheme theme)
            => theme.Manifest == null ? Array.Empty<string>() : theme.Manifest.Requires.Keys.ToList();

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            await LoadAsync();
            return Page();
        }

        public async Task<IActionResult> OnGetScreenshotAsync(string id)
        {
            if (!await IsAdminAsync())
                return Forbid();

            var theme = _themes.Find(id);
            var path = theme == null ? null : Path.Combine(theme.Directory, ScreenshotFile);
            if (path == null || !System.IO.File.Exists(path))
                return NotFound();

            Response.Headers.CacheControl = "private, max-age=86400";
            Response.Headers.XContentTypeOptions = "nosniff";
            return PhysicalFile(path, "image/png");
        }

        public async Task<IActionResult> OnPostActivateAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var problems = await _installer.ActivateAsync(id);
            if (problems.Count > 0)
                TempData["FlashError"] = T.Get("core.admin.themes.notActivated", new { reason = string.Join(" ", problems.Select(problem => T[problem])) });
            else
            {
                TempData["Flash"] = T.Get("core.admin.themes.activated", new { name = TranslatorFor(id)[_themes.Find(id)?.Name ?? id] });
                if (HttpContext.RequestServices.GetService<SetupQueue>()?.AddTheme(id) == true)
                    return Redirect(Request.PathBase + "/admin/setup");
            }

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostPreviewAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (_themes.ProblemsFor(id).Count > 0)
            {
                TempData["FlashError"] = T["core.admin.themes.cannotPreview"];
                return RedirectToPage();
            }

            var token = _previews.Create(id, _settings.EffectiveValues(id));
            return Redirect($"/?{ThemePreviewStore.QueryKey}={token}");
        }

        public async Task<IActionResult> OnPostUploadAsync(IFormFile? package)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (package == null || package.Length == 0 || !package.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                TempData["FlashError"] = T["core.admin.themes.chooseZip"];
                return RedirectToPage();
            }

            await using var stream = package.OpenReadStream();
            var result = await _installer.InstallAsync(stream);
            if (result.Succeeded)
                TempData["Flash"] = T.Get("core.admin.themes.installed", new { name = TranslatorFor(result.ThemeId!)[_themes.Find(result.ThemeId)?.Name ?? result.ThemeId!] });
            else
                TempData["FlashError"] = T.Get("core.admin.themes.notInstalledReason", new { reason = string.Join(" ", result.Errors.Take(5).Select(error => T[error])) });

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostUpdateAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var result = await HttpContext.RequestServices.GetRequiredService<ThemeStore>().UpdateAsync(id, HttpContext.RequestAborted);
            var installed = _themes.Find(id);
            var translator = TranslatorFor(id);
            var name = translator[installed?.Name ?? id];
            var message = result.Succeeded
                ? T.Get("core.admin.themes.updated", new { name, version = installed?.Manifest?.Version ?? string.Empty })
                : T.Get("core.admin.themes.updateFailed", new { name, reason = result.Error?.In(T) ?? string.Empty });

            if (!this.IsHtmx())
            {
                TempData[result.Succeeded ? "Flash" : "FlashError"] = message;
                return RedirectToPage();
            }

            await LoadAsync();
            this.SendNotice(Notice(result.Succeeded, message));
            var refreshed = _themes.Find(id);
            return refreshed == null
                ? Content(string.Empty, "text/html; charset=utf-8")
                : Fragment("_ThemeCard", CardFor(refreshed));
        }

        public async Task<IActionResult> OnPostAutoUpdateAsync(string id, bool on)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (_themes.Find(id) == null)
                return NotFound();

            await HttpContext.RequestServices.GetRequiredService<AutoUpdates>().SetAsync(AutoUpdates.Themes, id, on);
            if (!this.IsHtmx())
                return RedirectToPage();

            return Fragment("_AutoUpdateToggle", AutoUpdates.ToggleFor("id", id, on));
        }

        public async Task<IActionResult> OnPostDeleteAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var problems = _installer.Delete(id);
            var message = problems.Count > 0 ? string.Join(" ", problems.Select(problem => T[problem])) : T["core.admin.themes.deleted"];

            if (this.IsHtmx())
                return this.NoticeResult(Notice(problems.Count == 0, message), problems.Count == 0);

            TempData[problems.Count > 0 ? "FlashError" : "Flash"] = message;
            return RedirectToPage();
        }

        public static AdminNotice Notice(bool success, string message)
            => success ? AdminNotice.Success(message) : AdminNotice.Error(message);

        public static bool CanDelete(InstalledTheme theme, string activeId, IEnumerable<InstalledTheme> installed)
            => !theme.IsBuiltIn
               && !string.Equals(theme.Id, activeId, StringComparison.OrdinalIgnoreCase)
               && !installed.Any(other => string.Equals(other.Manifest?.Parent, theme.Id, StringComparison.OrdinalIgnoreCase));

        private async Task LoadAsync()
        {
            Themes = _themes.Themes;
            ActiveId = _themes.Active.Id;
            Updates = await HttpContext.RequestServices.GetRequiredService<ThemeStore>().UpdatesAsync(HttpContext.RequestAborted);
            AutoThemes = await HttpContext.RequestServices.GetRequiredService<AutoUpdates>().ListAsync(AutoUpdates.Themes);
        }

        private PartialViewResult Fragment<TView>(string view, TView model)
            => new()
            {
                ViewName = view,
                ViewData = new ViewDataDictionary<TView>(new EmptyModelMetadataProvider(), ModelState) { Model = model }
            };

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
