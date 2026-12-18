using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using System.Text.Json;

namespace SharpPress.Pages
{
    public class PluginStoreModel : PageModel
    {
        private readonly PluginStore _store;
        private readonly IUserService userService;

        public string? ErrorMessage { get; set; }

        public List<StorePlugin> Plugins { get; set; } = new();
        public List<StorePlugin> InstalledPlugins { get; set; } = new();
        public List<StorePlugin> IncompatiblePlugins { get; set; } = new();
        public List<StorePlugin> UpdatablePlugins { get; set; } = new();
        public IReadOnlyList<StorePlugin> Shown { get; private set; } = Array.Empty<StorePlugin>();
        public StoreGridView Grid { get; private set; } = new("/admin/plugins/store", "plugin-store", string.Empty, 1, 1, 0, 0);
        public const int PerPage = 12;

        public PluginStoreModel(PluginStore store, IUserService _userService)
        {
            _store = store;
            userService = _userService;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            try
            {
                Plugins = (await _store.ListAsync()).ToList();
                IncompatiblePlugins = Plugins.Where(_store.IsIncompatible).ToList();
                InstalledPlugins = Plugins.Where(_store.IsInstalled).ToList();
                UpdatablePlugins = Plugins.Where(_store.HasUpdate).ToList();
                (Shown, Grid) = StoreGrid.Apply(Plugins, Request.Query["s"], Request.Query["paged"], PerPage,
                    plugin => StoreGrid.Texts(plugin.Name, plugin.Description, plugin.Author, plugin.Translations), Request.PathBase + "/admin/plugins/store", "plugin-store");
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                ErrorMessage = T["core.admin.store.loadFailed"];
            }

            return Page();
        }

        public async Task<IActionResult> OnPostInstallAsync(string id)
        {
            var admin = await userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var result = await _store.InstallAsync(id, admin.Username);
            if (!result.Succeeded)
            {
                ErrorMessage = result.Error!.In(T);
                return Page();
            }

            var name = (await _store.ListAsync()).FirstOrDefault(plugin => plugin.Id == id)?.Name ?? id;
            var flash = T.Get("core.admin.plugins.installed", new { name });
            if (result.Dependencies.Count > 0)
                flash += " " + T.Get("core.admin.plugins.dependencyInstalled", new { names = string.Join(", ", result.Dependencies), name });
            TempData["Flash"] = flash;
            var queue = HttpContext.RequestServices.GetRequiredService<SetupQueue>();
            var needsSetup = result.Dependencies.Append(name).Select(queue.AddPlugin).ToList().Any(added => added);
            return needsSetup ? Redirect(Request.PathBase + "/admin/setup") : RedirectToPage("/Admin/Plugins");
        }

        public async Task<IActionResult> OnPostUpdateAsync(string id)
        {
            var admin = await userService.GetUserAsync(User);
            if (admin == null || !admin.HasRole(UserRole.Admin))
                return RedirectToPage("/Login");

            var offer = (await _store.ListAsync()).FirstOrDefault(plugin => plugin.Id == id);
            var name = offer == null ? null : _store.InstalledName(offer);
            if (name == null)
            {
                ErrorMessage = T["core.admin.store.notFound"];
                return await OnGetAsync();
            }

            var result = await _store.UpdateAsync(name, admin.Username);
            if (!result.Succeeded)
            {
                ErrorMessage = result.Error!.In(T);
                return await OnGetAsync();
            }

            TempData["Flash"] = T.Get("core.admin.plugins.updated", new { name, version = offer!.Version });
            return RedirectToPage("/Admin/Plugins");
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        private async Task<bool> IsAdminAsync()
        {
            var user = await userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        public static bool IsSafeImage(string? url)
            => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
    }
}
