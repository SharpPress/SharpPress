using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;

namespace SharpPress.Pages
{
    public class PluginsModel : PageModel
    {
        private readonly IUserService userService;
        private readonly PluginManager pluginManager;

        [TempData]
        public string? StatusMessage { get; set; }

        [TempData]
        public bool StatusIsError { get; set; }

        public PluginsModel(IUserService _userService, PluginManager _pluginManager)
        {
            userService = _userService;
            pluginManager = _pluginManager;
        }

        private async Task<User?> RequireAdminAsync()
        {
            var user = await userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin) ? user : null;
        }

        public async Task<IActionResult> OnGet()
        {
            if (await RequireAdminAsync() == null)
                return RedirectToPage("/Login");

            return Page();
        }

        public async Task<IActionResult> OnPostUpload(IFormFile pluginFile)
        {
            var admin = await RequireAdminAsync();
            if (admin == null)
                return RedirectToPage("/Login");

            var extension = pluginFile == null ? "" : Path.GetExtension(pluginFile.FileName).ToLowerInvariant();
            if (pluginFile == null || (extension != ".dll" && extension != ".zip"))
            {
                StatusMessage = T["core.admin.plugins.chooseDll"];
                StatusIsError = true;
                return RedirectToPage();
            }

            using var buffer = new MemoryStream();
            await pluginFile.CopyToAsync(buffer);

            var packages = HttpContext.RequestServices.GetRequiredService<PackageManager>();
            var result = await packages.InstallAsync(Path.GetFileName(pluginFile.FileName), buffer.ToArray(), admin.Username);
            StatusMessage = result.Success ? T.Get("core.admin.plugins.installed", new { name = result.PluginName }) : T.Get("core.admin.plugins.installFailed", new { reason = T[result.Message] });
            StatusIsError = !result.Success;
            return result.Success ? AfterStart(result.PluginName) : RedirectToPage();
        }

        private IActionResult AfterStart(string? name)
            => name != null && HttpContext.RequestServices.GetService<SetupQueue>()?.AddPlugin(name) == true ? Redirect("/admin/setup") : RedirectToPage();

        public async Task<IActionResult> OnPostEnableAsync(string name)
        {
            if (await RequireAdminAsync() == null)
                return RedirectToPage("/Login");

            var ok = await pluginManager.EnablePluginAsync(name);
            StatusMessage = T.Get(ok ? "core.admin.plugins.enabled" : "core.admin.plugins.enableFailed", new { name });
            StatusIsError = !ok;
            return ok ? AfterStart(name) : RedirectToPage();
        }

        public async Task<IActionResult> OnPostDisableAsync(string name)
        {
            if (await RequireAdminAsync() == null)
                return RedirectToPage("/Login");

            var ok = await pluginManager.DisablePluginAsync(name);
            StatusMessage = T.Get(ok ? "core.admin.plugins.disabled" : "core.admin.plugins.disableFailed", new { name });
            StatusIsError = !ok;
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostRemoveAsync(string name)
        {
            if (await RequireAdminAsync() == null)
                return RedirectToPage("/Login");

            var ok = await pluginManager.RemovePluginAsync(name);
            StatusMessage = T.Get(ok ? "core.admin.plugins.removed" : "core.admin.plugins.removeFailed", new { name });
            StatusIsError = !ok;
            return RedirectToPage();
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();
    }
}
