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

        public IReadOnlyDictionary<string, StorePlugin> Updates { get; private set; } = new Dictionary<string, StorePlugin>();

        public async Task<IActionResult> OnGet()
        {
            if (await RequireAdminAsync() == null)
                return RedirectToPage("/Login");

            if (HttpContext.RequestServices.GetService<PluginStore>() is { } store)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(HttpContext.RequestAborted);
                timeout.CancelAfter(TimeSpan.FromSeconds(5));
                Updates = await store.UpdatesAsync(timeout.Token);
            }

            var admin = await RequireAdminAsync();
            var options = HttpContext.RequestServices.GetRequiredService<SharpPress.Pages.ScreenOptionsStore>().Get(admin?.Username, Screen);
            var result = ListTable.Apply(pluginManager.GetLoadedPlugins().Values, ListQuery.From(Request.Query), Definition(T, Updates), Request.PathBase + "/admin/plugins", options);
            Rows = result.Rows;
            List = result.View.With(new[]
            {
                new ListBulkAction("enable", T["core.admin.plugins.turnOn"]),
                new ListBulkAction("disable", T["core.admin.plugins.turnOff"], T["core.admin.plugins.confirmBulkDisable"]),
                new ListBulkAction("update", T["core.admin.plugins.update"]),
                new ListBulkAction("remove", T["core.admin.plugins.remove"], T["core.admin.plugins.confirmBulkRemove"])
            }, T["core.admin.plugins.search"], T["core.admin.plugins.notFound"]);
            return Page();
        }

        public const string Screen = "plugins";

        public IReadOnlyList<PluginInfo> Rows { get; private set; } = Array.Empty<PluginInfo>();
        public ListView List { get; private set; } = null!;

        public static ListDefinition<PluginInfo> Definition(SharpPress.Localization.ITranslator t, IReadOnlyDictionary<string, StorePlugin> updates)
            => new()
            {
                Screen = Screen,
                Columns = new[]
                {
                    new ListColumn<PluginInfo>("plugin", t["core.admin.plugins.plugin"], plugin => plugin.Name.ToLowerInvariant(), Primary: true),
                    new ListColumn<PluginInfo>("version", t["core.admin.common.version"]),
                    new ListColumn<PluginInfo>("author", t["core.admin.posts.author"], plugin => plugin.Author.ToLowerInvariant()),
                    new ListColumn<PluginInfo>("status", t["core.admin.posts.status"])
                },
                Statuses = new[]
                {
                    new ListStatus<PluginInfo>("all", t["core.admin.list.all"], _ => true),
                    new ListStatus<PluginInfo>("active", t["core.admin.plugins.active"], plugin => plugin.Enabled),
                    new ListStatus<PluginInfo>("inactive", t["core.admin.plugins.inactive"], plugin => !plugin.Enabled),
                    new ListStatus<PluginInfo>("update", t["core.admin.plugins.updates"], plugin => updates.ContainsKey(plugin.Name))
                },
                Search = (plugin, text) => ListTable.Contains(plugin.Name, text) || ListTable.Contains(plugin.Description, text) || ListTable.Contains(plugin.Author, text),
                DefaultOrderBy = "plugin"
            };

        public async Task<IActionResult> OnPostBulkAsync(string? bulkAction, string[]? ids)
        {
            var admin = await RequireAdminAsync();
            if (admin == null)
                return RedirectToPage("/Login");

            var names = (ids ?? Array.Empty<string>()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var loaded = pluginManager.GetLoadedPlugins();
            var done = 0;
            var failed = new List<string>();
            var store = HttpContext.RequestServices.GetService<PluginStore>();
            var updates = bulkAction == "update" && store != null ? await store.UpdatesAsync(HttpContext.RequestAborted) : new Dictionary<string, StorePlugin>();
            foreach (var name in names.Where(loaded.ContainsKey))
            {
                var info = loaded[name];
                bool? ok = bulkAction switch
                {
                    "enable" when !info.Enabled => await pluginManager.EnablePluginAsync(name),
                    "disable" when info.Enabled => await pluginManager.DisablePluginAsync(name),
                    "remove" => await pluginManager.RemovePluginAsync(name),
                    "update" when store != null && updates.ContainsKey(name) => (await store.UpdateAsync(name, admin.Username, HttpContext.RequestAborted)).Succeeded,
                    _ => null
                };
                if (ok == true)
                    done++;
                else if (ok == false)
                    failed.Add(name);
            }

            if (done > 0 && bulkAction is "enable" or "disable" or "update" or "remove")
                TempData.Notify(AdminNotice.Success(T.Plural("core.admin.plugins.bulk." + bulkAction, done)));
            if (failed.Count > 0)
                TempData.Notify(AdminNotice.Error(T.Get("core.admin.plugins.bulkFailed", new { names = string.Join(", ", failed) })));
            return RedirectToPage();
        }

        public async Task<IActionResult> OnPostUpdateAsync(string name)
        {
            var admin = await RequireAdminAsync();
            if (admin == null)
                return RedirectToPage("/Login");

            var store = HttpContext.RequestServices.GetRequiredService<PluginStore>();
            var result = await store.UpdateAsync(name, admin.Username, HttpContext.RequestAborted);
            var version = pluginManager.GetLoadedPlugins().TryGetValue(name, out var info) ? info.Version : string.Empty;
            StatusMessage = result.Succeeded ? T.Get("core.admin.plugins.updated", new { name, version }) : result.Error!.In(T);
            if (result.Succeeded && result.Dependencies.Count > 0)
                StatusMessage += " " + T.Get("core.admin.plugins.dependencyInstalled", new { names = string.Join(", ", result.Dependencies), name });
            StatusIsError = !result.Succeeded;
            return RedirectToPage();
        }

        public static readonly IReadOnlyDictionary<string, string> IconTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["icon.svg"] = "image/svg+xml",
            ["icon.png"] = "image/png",
            ["icon.webp"] = "image/webp"
        };

        public static string? IconFile(string? assemblyPath)
        {
            var directory = string.IsNullOrEmpty(assemblyPath) ? null : Path.GetDirectoryName(assemblyPath);
            if (directory == null || !Directory.Exists(directory))
                return null;

            var isOwnFolder = !string.Equals(Path.GetFileName(directory), "plugins", StringComparison.OrdinalIgnoreCase);
            if (!isOwnFolder)
                return null;

            return IconTypes.Keys.Select(name => Path.Combine(directory, name)).FirstOrDefault(System.IO.File.Exists);
        }

        public string? IconUrl(string name, string? assemblyPath)
            => IconFile(assemblyPath) is { } file ? $"/admin/plugins?handler=Icon&name={Uri.EscapeDataString(name)}&v={System.IO.File.GetLastWriteTimeUtc(file).Ticks}" : null;

        public async Task<IActionResult> OnGetIconAsync(string name)
        {
            if (await RequireAdminAsync() == null)
                return Forbid();

            var path = pluginManager.GetLoadedPlugins().TryGetValue(name ?? string.Empty, out var info) ? IconFile(info.FilePath) : null;
            if (path == null)
                return NotFound();

            Response.Headers.CacheControl = "private, max-age=86400";
            Response.Headers.XContentTypeOptions = "nosniff";
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
            return PhysicalFile(path, IconTypes[Path.GetFileName(path)]);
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
            => name != null && HttpContext.RequestServices.GetService<SetupQueue>()?.AddPlugin(name) == true ? Redirect(Request.PathBase + "/admin/setup") : RedirectToPage();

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
