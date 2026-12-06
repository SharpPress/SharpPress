using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SharpPress.Models;
using SharpPress.Services;
using System.Security.Cryptography;
using System.Text.Json;

namespace SharpPress.Pages
{
    public class PluginStoreModel : PageModel
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly PluginManager pluginManager;
        private readonly IUserService userService;
        private readonly PackageManager packageManager;

        private const string PluginsJsonUrl = "https://github.com/SharpPress/SharpPress_Plugins/raw/refs/heads/main/plugins.json";
        public string? ErrorMessage { get; set; }

        public List<PluginInfo> Plugins { get; set; } = new();
        public List<PluginInfo> InstalledPlugins { get; set; } = new();
        public List<PluginInfo> IncompatiblePlugins { get; set; } = new();

        public PluginStoreModel(IHttpClientFactory httpClientFactory, PluginManager _pluginManager, IUserService _userService, PackageManager _packageManager)
        {
            _httpClientFactory = httpClientFactory;
            pluginManager = _pluginManager;
            userService = _userService;
            packageManager = _packageManager;
        }

        public async Task<IActionResult> OnGetAsync()
        {
            if (!await IsAdminAsync())
                return RedirectToPage("/Login");

            try
            {
                var client = _httpClientFactory.CreateClient();
                var json = await client.GetStringAsync(PluginsJsonUrl);
                var manifest = JsonSerializer.Deserialize<PluginsManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                Plugins = manifest?.Plugins ?? new();

                var installedFiles = pluginManager.PluginToAssemblyPath.Values
                    .Select(v => Path.GetFileName(v))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                foreach (var plugin in Plugins)
                {
                    if (await IsIncompatibleAsync(plugin))
                        IncompatiblePlugins.Add(plugin);

                    if (!string.IsNullOrEmpty(plugin.DownloadUrl) && installedFiles.Contains(Path.GetFileName(plugin.DownloadUrl)))
                        InstalledPlugins.Add(plugin);
                }
            }
            catch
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

            var client = _httpClientFactory.CreateClient();
            try
            {
                var json = await client.GetStringAsync(PluginsJsonUrl);
                var manifest = JsonSerializer.Deserialize<PluginsManifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                Plugins = manifest?.Plugins ?? new();
            }
            catch
            {
                ErrorMessage = T["core.admin.store.loadFailed"];
                return Page();
            }

            var plugin = Plugins.FirstOrDefault(p => p.Id == id);
            if (plugin == null)
            {
                ErrorMessage = T["core.admin.store.notFound"];
                return Page();
            }

            var dependencies = new List<string>();
            var error = await InstallWithDependenciesAsync(client, plugin, admin.Username, new HashSet<string>(StringComparer.OrdinalIgnoreCase), dependencies);
            if (error != null)
            {
                ErrorMessage = error;
                return Page();
            }

            var flash = T.Get("core.admin.plugins.installed", new { name = plugin.Name });
            if (dependencies.Count > 0)
                flash += " " + T.Get("core.admin.plugins.dependencyInstalled", new { names = string.Join(", ", dependencies), name = plugin.Name });
            TempData["Flash"] = flash;
            return RedirectToPage("/Admin/Plugins");
        }

        private async Task<string?> InstallWithDependenciesAsync(HttpClient client, PluginInfo plugin, string user, HashSet<string> visiting, List<string> installed)
        {
            if (!visiting.Add(plugin.Name))
                return null;

            foreach (var dependency in plugin.Requires.Where(item => !item.Optional && !string.IsNullOrWhiteSpace(item.Name)))
            {
                if (PluginDependencies.Satisfies(pluginManager.RunningVersion(dependency.Name), dependency.MinVersion))
                    continue;

                var entry = Plugins.FirstOrDefault(item => string.Equals(item.Name, dependency.Name, StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                    return T.Get("core.admin.plugins.dependencyMissing", new { name = plugin.Name, dependency = dependency.Name });

                var error = await InstallWithDependenciesAsync(client, entry, user, visiting, installed);
                if (error != null)
                    return error;
                if (!installed.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                    installed.Add(entry.Name);
            }

            return await InstallOneAsync(client, plugin, user);
        }

        private async Task<string?> InstallOneAsync(HttpClient client, PluginInfo plugin, string user)
        {
            if (await IsIncompatibleAsync(plugin))
                return T.Get("core.admin.store.requires", new { version = plugin.MinVersion });

            if (!Uri.TryCreate(plugin.DownloadUrl, UriKind.Absolute, out var downloadUri) || downloadUri.Scheme != Uri.UriSchemeHttps)
                return T["core.admin.store.badUrl"];

            var fileName = Path.GetFileName(downloadUri.LocalPath);

            byte[] pluginBytes;
            try
            {
                pluginBytes = await client.GetByteArrayAsync(downloadUri);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return T["core.admin.store.downloadFailed"];
            }

            if (!string.IsNullOrWhiteSpace(plugin.Sha256)
                && !Convert.ToHexString(SHA256.HashData(pluginBytes)).Equals(plugin.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                return T["core.admin.store.checksum"];

            PluginLoadResult result;
            if (fileName.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase))
            {
                var package = await packageManager.GetPackageFromByteArray(pluginBytes);
                result = package == null
                    ? new PluginLoadResult(false, T["core.admin.store.invalidPackage"])
                    : await packageManager.InstallPackage(package, user);
            }
            else
            {
                result = await pluginManager.InstallPluginAsync(fileName, pluginBytes, user);
            }

            return result.Success ? null : T.Get("core.admin.plugins.installFailed", new { reason = result.Message });
        }

        private SharpPress.Localization.ITranslator T => HttpContext.RequestServices.GetRequiredService<SharpPress.Localization.ITranslator>();

        private async Task<bool> IsAdminAsync()
        {
            var user = await userService.GetUserAsync(User);
            return user != null && user.HasRole(UserRole.Admin);
        }

        private static async Task<bool> IsIncompatibleAsync(PluginInfo plugin)
        {
            var required = await AppVersion.ToVersion(plugin.MinVersion);
            return required != null && await AppVersion.IsNewer(required);
        }

        public static bool IsSafeImage(string? url)
            => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

        public class PluginsManifest
        {
            public List<PluginInfo> Plugins { get; set; } = new();
        }

        public class PluginInfo
        {
            public string Id { get; set; } = "";
            public string Name { get; set; } = "";
            public string Version { get; set; } = "";
            public string Author { get; set; } = "";
            public string Description { get; set; } = "";
            public string Icon { get; set; } = "";
            public string DownloadUrl { get; set; } = "";
            public string MinVersion { get; set; } = "";
            public string Sha256 { get; set; } = "";
            public List<StoreDependency> Requires { get; set; } = new();
        }

        public class StoreDependency
        {
            public string Name { get; set; } = "";
            public string? MinVersion { get; set; }
            public bool Optional { get; set; }
        }
    }
}
