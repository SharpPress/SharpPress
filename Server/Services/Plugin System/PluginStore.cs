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
        public Dictionary<string, StoreTranslation> Translations { get; set; } = new();
        public string LocalName => StoreText.Name(Translations, Name);
        public string LocalDescription => StoreText.Description(Translations, Description);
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

        public SharpPress.Services.General.StoreFeedCache Feed { get; } = new();

        public async Task<IReadOnlyList<StorePlugin>> ListAsync(CancellationToken cancellationToken = default)
        {
            var json = await Feed.GetAsync(Url, token => _http.GetStringAsync(Url, token), cancellationToken);
            var manifest = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            var plugins = (manifest?.Plugins ?? new()).Where(plugin => !string.IsNullOrWhiteSpace(plugin.Name)).ToList();
            _cache = (DateTime.UtcNow, plugins);
            return plugins;
        }

        public bool IsIncompatible(StorePlugin plugin)
            => System.Version.TryParse(plugin.MinVersion, out var minimum) && minimum > _hostVersion;

        public bool IsInstalled(StorePlugin plugin) => InstalledName(plugin) != null;

        public string? InstalledName(StorePlugin plugin)
        {
            if (_plugins.PluginToAssemblyPath.ContainsKey(plugin.Name))
                return plugin.Name;

            var file = Uri.TryCreate(plugin.DownloadUrl, UriKind.Absolute, out var uri) ? uri.LocalPath : plugin.DownloadUrl;
            var stem = Path.GetFileNameWithoutExtension(file);
            return string.IsNullOrEmpty(stem)
                ? null
                : _plugins.PluginToAssemblyPath.FirstOrDefault(entry => Path.GetFileNameWithoutExtension(entry.Value).Equals(stem, StringComparison.OrdinalIgnoreCase)).Key;
        }

        public string? InstalledVersion(StorePlugin plugin)
            => InstalledName(plugin) is { } name && _plugins.GetLoadedPlugins().TryGetValue(name, out var info) ? info.Version : null;

        public static bool IsNewer(string? offered, string? current)
            => System.Version.TryParse(offered, out var next) && System.Version.TryParse(current, out var now) && next > now;

        public bool HasUpdate(StorePlugin plugin) => !IsIncompatible(plugin) && IsNewer(plugin.Version, InstalledVersion(plugin));

        public static IReadOnlyDictionary<string, StorePlugin> PickUpdates(IEnumerable<(StorePlugin Offer, string? InstalledName, string? InstalledVersion, bool Incompatible)> offers)
        {
            var updates = new Dictionary<string, StorePlugin>(StringComparer.OrdinalIgnoreCase);
            foreach (var (offer, name, version, incompatible) in offers)
            {
                if (name == null || incompatible || !IsNewer(offer.Version, version))
                    continue;
                if (!updates.TryGetValue(name, out var known) || IsNewer(offer.Version, known.Version))
                    updates[name] = offer;
            }
            return updates;
        }

        public async Task<IReadOnlyDictionary<string, StorePlugin>> UpdatesAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                return await CheckUpdatesAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                return new Dictionary<string, StorePlugin>();
            }
        }

        public async Task<IReadOnlyDictionary<string, StorePlugin>> CheckUpdatesAsync(CancellationToken cancellationToken = default)
        {
            var all = await CachedListAsync(cancellationToken);
            return PickUpdates(all.Select(plugin => (plugin, InstalledName(plugin), InstalledVersion(plugin), IsIncompatible(plugin))));
        }

        public async Task<PluginStoreInstallResult> UpdateAsync(string installedName, string user, CancellationToken cancellationToken = default)
        {
            _cache = null;
            var updates = await UpdatesAsync(cancellationToken);
            if (!updates.TryGetValue(installedName, out var offer))
                return new(new("core.admin.plugins.noUpdate", new { name = installedName }), Array.Empty<string>());

            var result = await InstallAsync(offer.Id, user, cancellationToken);
            _cache = null;
            if (!result.Succeeded)
                return result;

            var loaded = _plugins.GetLoadedPlugins().TryGetValue(installedName, out var info) ? info.Version : null;
            var mismatch = CheckLoadedVersion(installedName, offer.Version, loaded);
            return mismatch == null ? result : new(mismatch, result.Dependencies);
        }

        public static LocalizedText? CheckLoadedVersion(string name, string offered, string? loaded)
            => IsNewer(offered, loaded) || string.IsNullOrEmpty(loaded)
                ? new("core.admin.plugins.updateMismatch", new { name, offered, loaded = string.IsNullOrEmpty(loaded) ? "?" : loaded })
                : null;

        private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(10);
        private (DateTime At, IReadOnlyList<StorePlugin> Plugins)? _cache;

        private async Task<IReadOnlyList<StorePlugin>> CachedListAsync(CancellationToken cancellationToken)
        {
            if (_cache is { } cached && DateTime.UtcNow - cached.At < CacheFor)
                return cached.Plugins;

            return await ListAsync(cancellationToken);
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
