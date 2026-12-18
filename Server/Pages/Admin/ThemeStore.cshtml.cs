using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using SharpPress.Services.Themes;

namespace SharpPress.Pages.Admin
{
    public class ThemeStoreModel : PageModel
    {
        private readonly IUserService _userService;
        private readonly ThemeStore _store;

        public ThemeStoreModel(IUserService userService, ThemeStore store)
        {
            _userService = userService;
            _store = store;
        }

        public IReadOnlyList<StoreTheme> Themes { get; private set; } = Array.Empty<StoreTheme>();
        public IReadOnlyList<StoreTheme> Shown { get; private set; } = Array.Empty<StoreTheme>();
        public StoreGridView Grid { get; private set; } = new("/admin/appearance/themes/store", "theme-store", string.Empty, 1, 1, 0, 0);
        public const int PerPage = 6;
        public string? ErrorMessage { get; private set; }

        public StoreThemeState StateOf(StoreTheme theme) => _store.StateOf(theme);

        public bool HasPlugin(string name, string? minimum)
            => SharpPress.Services.PluginDependencies.Satisfies(_store.PluginVersion(name), string.IsNullOrWhiteSpace(minimum) || minimum == "*" ? null : minimum);

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            try
            {
                Themes = await _store.ListAsync(HttpContext.RequestAborted);
                (Shown, Grid) = StoreGrid.Apply(Themes, Request.Query["s"], Request.Query["paged"], PerPage,
                    theme => StoreGrid.Texts(theme.Name, theme.Description, theme.Author, theme.Translations), Request.PathBase + "/admin/appearance/themes/store", "theme-store");
            }
            catch (Exception ex) when (ex is HttpRequestException or System.Text.Json.JsonException or TaskCanceledException)
            {
                ErrorMessage = T["core.admin.themeStore.loadFailed"];
            }

            return Page();
        }

        public async Task<IActionResult> OnPostInstallAsync(string id)
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            var result = await _store.InstallAsync(id, HttpContext.RequestAborted);
            if (result.Succeeded)
                TempData["Flash"] = T["core.admin.themeStore.installed"];
            else
                TempData["FlashError"] = result.Error!.In(T);

            return result.Succeeded ? RedirectToPage("/Admin/Themes") : RedirectToPage();
        }

        private async Task<bool> IsAdminAsync()
        {
            var user = await _userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }
    }
}
