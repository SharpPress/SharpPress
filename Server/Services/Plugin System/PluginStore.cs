using System.Security.Cryptography;
using System.Text.Json;
using SharpPress.Plugins;
using SharpPress.Services.Localization;

namespace SharpPress.Services
{
    public class StorePlugin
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

    public sealed record PluginStoreInstallResult(LocalizedText? Error, IReadOnlyList<string> Dependencies)
    {
        public bool Succeeded => Error == null;
    }

    public class PluginStore
    {
        public const string DefaultUrl = "https://github.com/SharpPress/SharpPress_Plugins/raw/refs/heads/main/plugins.json";
        public const string EnvUrl = "SHARPPRESS_PLUGIN_STORE";

        private sealed class Manifest
        {
            public List<StorePlugin> Plugins { get; set; } = new();
        }

        private readonly HttpClient _http;
        private readonly PluginManager _plugins;
        private readonly PackageManager _packages;
        private readonly System.Version _hostVersion;

        public PluginStore(IHttpClientFactory factory, PluginManager plugins, PackageManager packages)
            : this(factory.CreateClient(nameof(PluginStore)), plugins, packages, Themes.ThemeManifestReader.AppVersionNumber(), Environment.GetEnvironmentVariable(EnvUrl))
        {
        }

        public PluginStore(HttpClient http, PluginManager plugins, PackageManager packages, System.Version hostVersion, string? url)
        {
            _http = http;
            _plugins = plugins;
            _packages = packages;
            _hostVersion = hostVersion;
            Url = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url;
        }

        public string Url { get; }

        public async Task<IReadOnlyList<StorePlugin>> ListAsync(CancellationToken cancellationToken = default)
        {
            var json = await _http.GetStringAsync(Url, cancellationToken);
            var manifest = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (manifest?.Plugins ?? new()).Where(plugin => !string.IsNullOrWhiteSpace(plugin.Name)).ToList();
        }

        public bool IsIncompatible(StorePlugin plugin)
            => System.Version.TryParse(plugin.MinVersion, out var minimum) && minimum > _hostVersion;

        public bool IsInstalled(StorePlugin plugin)
        {
            if (_plugins.PluginToAssemblyPath.ContainsKey(plugin.Name))
                return true;

            var file = Uri.TryCreate(plugin.DownloadUrl, UriKind.Absolute, out var uri) ? uri.LocalPath : plugin.DownloadUrl;
            var stem = Path.GetFileNameWithoutExtension(file);
            return !string.IsNullOrEmpty(stem) && _plugins.PluginToAssemblyPath.Values.Any(path => Path.GetFileNameWithoutExtension(path).Equals(stem, StringComparison.OrdinalIgnoreCase));
        }

        public async Task<PluginStoreInstallResult> InstallAsync(string idOrName, string user, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<StorePlugin> all;
            try
            {
                all = await ListAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                return new(new("core.admin.store.loadFailed"), Array.Empty<string>());
            }

            var plugin = all.FirstOrDefault(item => item.Id == idOrName) ?? all.FirstOrDefault(item => string.Equals(item.Name, idOrName, StringComparison.OrdinalIgnoreCase));
            if (plugin == null)
                return new(new("core.admin.store.notFound"), Array.Empty<string>());

            var installed = new List<string>();
            var error = await InstallWithDependenciesAsync(all, plugin, user, new HashSet<string>(StringComparer.OrdinalIgnoreCase), installed, cancellationToken);
            return new(error, installed);
        }

        private async Task<LocalizedText?> InstallWithDependenciesAsync(IReadOnlyList<StorePlugin> all, StorePlugin plugin, string user, HashSet<string> visiting, List<string> installed, CancellationToken cancellationToken)
        {
            if (!visiting.Add(plugin.Name))
                return null;

            foreach (var dependency in plugin.Requires.Where(item => !item.Optional && !string.IsNullOrWhiteSpace(item.Name)))
            {
                if (PluginDependencies.Satisfies(_plugins.RunningVersion(dependency.Name), dependency.MinVersion))
                    continue;

                var entry = all.FirstOrDefault(item => string.Equals(item.Name, dependency.Name, StringComparison.OrdinalIgnoreCase));
                if (entry == null)
                    return new("core.admin.plugins.dependencyMissing", new { name = plugin.Name, dependency = dependency.Name });

                var error = await InstallWithDependenciesAsync(all, entry, user, visiting, installed, cancellationToken);
                if (error != null)
                    return error;
                if (!installed.Contains(entry.Name, StringComparer.OrdinalIgnoreCase))
                    installed.Add(entry.Name);
            }

            return await InstallOneAsync(plugin, user, cancellationToken);
        }

        private async Task<LocalizedText?> InstallOneAsync(StorePlugin plugin, string user, CancellationToken cancellationToken)
        {
            if (IsIncompatible(plugin))
                return new("core.admin.store.requires", new { version = plugin.MinVersion });

            if (!Uri.TryCreate(plugin.DownloadUrl, UriKind.Absolute, out var downloadUri) || downloadUri.Scheme != Uri.UriSchemeHttps)
                return new("core.admin.store.badUrl");

            byte[] data;
            try
            {
                data = await _http.GetByteArrayAsync(downloadUri, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return new("core.admin.store.downloadFailed");
            }

            if (!string.IsNullOrWhiteSpace(plugin.Sha256)
                && !Convert.ToHexString(SHA256.HashData(data)).Equals(plugin.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                return new("core.admin.store.checksum");

            var result = await _packages.InstallAsync(Path.GetFileName(downloadUri.LocalPath), data, user);
            return result.Success ? null : new("core.admin.plugins.installFailed", new { reason = result.Message });
        }
    }
}
