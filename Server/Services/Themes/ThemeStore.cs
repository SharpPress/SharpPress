using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using SharpPress.Services.Localization;

namespace SharpPress.Services.Themes
{
    public class StoreTheme
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Version { get; set; } = "1.0.0";
        public string Author { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public string Icon { get; set; } = string.Empty;
        public string Screenshot { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
        public string MinVersion { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public Dictionary<string, string> Requires { get; set; } = new();
        public Dictionary<string, StoreTranslation> Translations { get; set; } = new();
        public string LocalName => StoreText.Name(Translations, Name);
        public string LocalDescription => StoreText.Description(Translations, Description);
    }

    public enum StoreThemeState
    {
        Available,
        Installed,
        UpdateAvailable,
        Incompatible
    }

    public sealed record StoreInstallResult(bool Succeeded, LocalizedText? Error, string? ThemeId);

    public class ThemeStore
    {
        public const string DefaultUrl = "https://github.com/SharpPress/SharpPress_Plugins/raw/refs/heads/main/themes.json";
        public const string EnvUrl = "SHARPPRESS_THEME_STORE";

        private sealed class Manifest
        {
            [JsonPropertyName("themes")]
            public List<StoreTheme> Themes { get; set; } = new();
        }

        private readonly HttpClient _http;
        private readonly ThemeManager _themes;
        private readonly ThemeInstaller _installer;
        private readonly System.Version _hostVersion;

        public ThemeStore(IHttpClientFactory factory, ThemeManager themes, ThemeInstaller installer)
            : this(factory.CreateClient(nameof(ThemeStore)), themes, installer, ThemeManifestReader.AppVersionNumber(), Environment.GetEnvironmentVariable(EnvUrl))
        {
        }

        public ThemeStore(HttpClient http, ThemeManager themes, ThemeInstaller installer, System.Version hostVersion, string? url)
        {
            _http = http;
            _themes = themes;
            _installer = installer;
            _hostVersion = hostVersion;
            Url = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url;
        }

        public string Url { get; }

        public string? PluginVersion(string name) => _themes.PluginVersion(name);

        public static bool IsHttps(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;

        public SharpPress.Services.General.StoreFeedCache Feed { get; } = new();

        public async Task<IReadOnlyList<StoreTheme>> ListAsync(CancellationToken cancellationToken = default)
        {
            var json = await Feed.GetAsync(Url, token => _http.GetStringAsync(Url, token), cancellationToken);
            var manifest = JsonSerializer.Deserialize<Manifest>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            return (manifest?.Themes ?? new List<StoreTheme>())
                .Where(theme => ThemeManifestReader.IsValidId(theme.Id) && !string.IsNullOrWhiteSpace(theme.Name))
                .ToList();
        }

        public StoreThemeState StateOf(StoreTheme theme)
        {
            if (System.Version.TryParse(theme.MinVersion, out var minimum) && minimum > _hostVersion)
                return StoreThemeState.Incompatible;

            var installed = _themes.Find(theme.Id);
            if (installed?.Manifest == null)
                return StoreThemeState.Available;

            return System.Version.TryParse(theme.Version, out var offered)
                   && System.Version.TryParse(installed.Manifest.Version, out var current)
                   && offered > current
                ? StoreThemeState.UpdateAvailable
                : StoreThemeState.Installed;
        }

        public async Task<StoreInstallResult> InstallAsync(string id, CancellationToken cancellationToken = default)
        {
            IReadOnlyList<StoreTheme> themes;
            try
            {
                themes = await ListAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                return new(false, new("core.admin.themeStore.loadFailed"), null);
            }

            var theme = themes.FirstOrDefault(item => item.Id == id);
            if (theme == null)
                return new(false, new("core.admin.themeStore.notFound"), null);

            if (StateOf(theme) == StoreThemeState.Incompatible)
                return new(false, new("core.admin.store.requires", new { version = theme.MinVersion }), null);

            if (!IsHttps(theme.DownloadUrl))
                return new(false, new("core.admin.store.badUrl"), null);

            byte[] package;
            try
            {
                using var response = await _http.GetAsync(theme.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength > ThemeInstaller.MaxPackageBytes)
                    return new(false, new("core.admin.themes.tooLarge"), null);
                package = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return new(false, new("core.admin.store.downloadFailed"), null);
            }

            if (package.LongLength > ThemeInstaller.MaxPackageBytes)
                return new(false, new("core.admin.themes.tooLarge"), null);

            if (!string.IsNullOrWhiteSpace(theme.Sha256)
                && !Convert.ToHexString(SHA256.HashData(package)).Equals(theme.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
                return new(false, new("core.admin.store.checksum"), null);

            using var stream = new MemoryStream(package);
            var result = await _installer.InstallAsync(stream);
            if (!result.Succeeded)
                return new(false, new("core.admin.themes.notInstalledReason", new { reason = string.Join(" ", result.Errors.Take(5)) }), null);

            if (!string.Equals(result.ThemeId, theme.Id, StringComparison.OrdinalIgnoreCase))
                return new(false, new("core.admin.themeStore.idMismatch", new { expected = theme.Id, actual = result.ThemeId }), result.ThemeId);

            return new(true, null, result.ThemeId);
        }

        public async Task<IReadOnlyDictionary<string, StoreTheme>> UpdatesAsync(CancellationToken cancellationToken = default)
        {
            var updates = new Dictionary<string, StoreTheme>(StringComparer.OrdinalIgnoreCase);
            IReadOnlyList<StoreTheme> themes;
            try
            {
                themes = await ListAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
            {
                return updates;
            }

            foreach (var theme in themes)
            {
                if (StateOf(theme) == StoreThemeState.UpdateAvailable)
                    updates[theme.Id] = theme;
            }

            return updates;
        }

        public async Task<StoreInstallResult> UpdateAsync(string id, CancellationToken cancellationToken = default)
        {
            var updates = await UpdatesAsync(cancellationToken);
            if (!updates.ContainsKey(id))
                return new(false, new("core.admin.themes.noUpdate", new { name = id }), null);

            return await InstallAsync(id, cancellationToken);
        }
    }
}
