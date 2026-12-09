using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Pages.Admin
{
    [RequestSizeLimit(ThemeInstaller.MaxPackageBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = ThemeInstaller.MaxPackageBytes)]
    public class ThemesModel : PageModel
    {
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

        public IReadOnlyList<string> ProblemsFor(InstalledTheme theme) => _themes.ProblemsFor(theme.Id);

        public SharpPress.Localization.ITranslator TranslatorFor(string themeId)
            => HttpContext.RequestServices.GetRequiredService<ThemePages>().TranslatorFor(themeId);

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();


        public static string? IconUrl(InstalledTheme theme)
        {
            var icon = theme.Manifest?.Icon;
            if (icon == null || !ThemeManifestReader.IsValidIconPath(icon) || !System.IO.File.Exists(Path.Combine(theme.Directory, icon)))
                return null;

            return $"/theme-assets/{theme.Id}/{icon}";
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            Themes = _themes.Themes;
            ActiveId = _themes.Active.Id;
            return Page();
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
                    return Redirect("/admin/setup");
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

        public async Task<IActionResult> OnPostDeleteAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var problems = _installer.Delete(id);
            var message = problems.Count > 0 ? string.Join(" ", problems.Select(problem => T[problem])) : T["core.admin.themes.deleted"];

            if (Request.Headers["HX-Request"] == "true")
            {
                if (problems.Count > 0)
                    Response.Headers["HX-Reswap"] = "none";
                return Content(Notice(problems.Count == 0, message), "text/html; charset=utf-8");
            }

            TempData[problems.Count > 0 ? "FlashError" : "Flash"] = message;
            return RedirectToPage();
        }

        public static string Notice(bool success, string message)
        {
            var text = System.Net.WebUtility.HtmlEncode(message);
            var alert = success
                ? $"<div class=\"alert alert-success\" role=\"status\">{text}</div>"
                : $"<div class=\"alert alert-danger\" role=\"alert\">{text}</div>";
            return $"<div hx-swap-oob=\"afterbegin:#admin-content\">{alert}</div>";
        }

        public static bool CanDelete(InstalledTheme theme, string activeId, IEnumerable<InstalledTheme> installed)
            => !theme.IsBuiltIn
               && !string.Equals(theme.Id, activeId, StringComparison.OrdinalIgnoreCase)
               && !installed.Any(other => string.Equals(other.Manifest?.Parent, theme.Id, StringComparison.OrdinalIgnoreCase));

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
