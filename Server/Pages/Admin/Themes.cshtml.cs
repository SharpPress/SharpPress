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

        public bool HasScreenshot(InstalledTheme theme) => System.IO.File.Exists(Path.Combine(theme.Directory, "assets", "screenshot.png"));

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
                TempData["FlashError"] = $"The theme was not activated: {string.Join(" ", problems)}";
            else
                TempData["Flash"] = $"{_themes.Find(id)?.Name ?? id} is now the active theme.";

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostPreviewAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            if (_themes.ProblemsFor(id).Count > 0)
            {
                TempData["FlashError"] = "This theme has problems and cannot be previewed.";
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
                TempData["FlashError"] = "Choose a theme .zip file to upload.";
                return RedirectToPage();
            }

            await using var stream = package.OpenReadStream();
            var result = await _installer.InstallAsync(stream);
            if (result.Succeeded)
                TempData["Flash"] = $"{_themes.Find(result.ThemeId)?.Name ?? result.ThemeId} was installed. Activate it when you are ready.";
            else
                TempData["FlashError"] = $"The theme was not installed: {string.Join(" ", result.Errors.Take(5))}";

            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostDeleteAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var problems = _installer.Delete(id);
            if (problems.Count > 0)
                TempData["FlashError"] = string.Join(" ", problems);
            else
                TempData["Flash"] = "The theme was deleted.";

            return RedirectToPage();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
