using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SharpPress.Models;
using SharpPress.Services.Database;
using SharpPress.Services.General;
using System.Security.Cryptography;

namespace SharpPress.Services
{
    public class ConfigManager
    {
        public const string EnvDatabaseHost = "SHARPPRESS_DB_HOST";
        public const string EnvDatabasePort = "SHARPPRESS_DB_PORT";
        public const string EnvDatabaseName = "SHARPPRESS_DB_NAME";
        public const string EnvDatabaseUser = "SHARPPRESS_DB_USER";
        public const string EnvDatabasePassword = "SHARPPRESS_DB_PASSWORD";
        public const string EnvJwtSecret = "SHARPPRESS_JWT_SECRET";
        public const string EnvDebug = "SHARPPRESS_DEBUG";
        public const string EnvLanguage = "SHARPPRESS_LANGUAGE";

        private const string LegacyJwtSecret = "your-super-secret-jwt-key-change-this-in-production-32-chars-min";

        private readonly string _configFile;
        private readonly Logger _logger;
        private readonly Func<string, string?> _environment;
        private readonly SemaphoreSlim _saveLock = new(1, 1);
        private BootConfig _fileBoot = new();
        private StoredServerSettings? _legacySettings;
        private bool _databaseOverridden;
        private bool _jwtOverridden;
        private bool _debugOverridden;
        private ISiteOptionStore? _store;

        public ServerConfig Config { get; private set; } = new();

        public ConfigManager(string configFile = "config.json", Logger logger = null)
            : this(configFile, logger, Environment.GetEnvironmentVariable)
        {
        }

        public ConfigManager(string configFile, Logger? logger, Func<string, string?> environment)
        {
            _configFile = configFile;
            _logger = logger ?? new Logger();
            _environment = environment;
            LoadConfig();

            Endpoints.SetCacheEnabled(Config.EnableStaticFileCache);
        }

        public bool HasLegacySettings => _legacySettings != null;

        public bool DatabaseFromEnvironment => _databaseOverridden;

        private void LoadConfig()
        {
            Config = new ServerConfig { SetupStep = 1 };

            try
            {
                if (File.Exists(_configFile))
                {
                    var json = File.ReadAllText(_configFile);
                    var document = JObject.Parse(json);
                    _fileBoot = document.ToObject<BootConfig>() ?? new BootConfig();
                    Config.DebugMode = _fileBoot.DebugMode;
                    Config.JwtSecret = _fileBoot.JwtSecret;
                    Config.Language = _fileBoot.Language;
                    Config.MySQL_Config = _fileBoot.MySQL_Config ?? new MySQL_Config();

                    if (document.ContainsKey("SiteSettings") || document.ContainsKey("SetupStep"))
                    {
                        var legacy = document.ToObject<ServerConfig>() ?? new ServerConfig();
                        if (!document.ContainsKey("SetupStep"))
                            legacy.SetupStep = 4;
                        _legacySettings = StoredServerSettings.From(legacy);
                        _legacySettings.ApplyTo(Config);
                    }
                    else if (document.ContainsKey("MySQL_Config"))
                    {
                        Config.SetupStep = 2;
                    }
                }

                ApplyEnvironment();

                if (string.IsNullOrWhiteSpace(Config.JwtSecret) || Config.JwtSecret == LegacyJwtSecret)
                {
                    Config.JwtSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
                    _fileBoot.JwtSecret = Config.JwtSecret;
                    WriteBootFile();
                    _logger.Log("🔐 Generated a new JwtSecret, everyone will need to sign in again");
                }
                else
                {
                    _logger.Log("✅ Config loaded.");
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                _logger.LogError($"Error loading config: {ex.Message}");
                Config = new ServerConfig { SetupStep = 1, JwtSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)) };
            }
        }

        private void ApplyEnvironment()
        {
            var host = _environment(EnvDatabaseHost);
            if (!string.IsNullOrWhiteSpace(host))
            {
                _databaseOverridden = true;
                Config.MySQL_Config = new MySQL_Config
                {
                    host = host,
                    port = int.TryParse(_environment(EnvDatabasePort), out var port) ? port : 3306,
                    database_name = _environment(EnvDatabaseName) is { Length: > 0 } name ? name : "sharppress",
                    database_username = _environment(EnvDatabaseUser) is { Length: > 0 } user ? user : "root",
                    database_password = _environment(EnvDatabasePassword) ?? string.Empty
                };
                if (Config.SetupStep < 2)
                    Config.SetupStep = 2;
            }

            var jwt = _environment(EnvJwtSecret);
            if (!string.IsNullOrWhiteSpace(jwt))
            {
                _jwtOverridden = true;
                Config.JwtSecret = jwt;
            }

            var language = _environment(EnvLanguage);
            if (!string.IsNullOrWhiteSpace(language))
                Config.Language = language.Trim();

            if (bool.TryParse(_environment(EnvDebug), out var debug))
            {
                _debugOverridden = true;
                Config.DebugMode = debug;
            }
        }

        public static string NormalizeUrl(string url)
        {
            url = (url ?? "").Trim().TrimEnd('/');

            if (url.Length == 0)
                return "https://example.com";

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                url = "https://" + url;

            return url;
        }

        public Task AttachDatabaseAsync(FeatherDatabase database) => AttachStoreAsync(new DatabaseSiteOptionStore(database));

        public async Task AttachStoreAsync(ISiteOptionStore store)
        {
            _store = store;
            if (!store.IsAvailable)
                return;

            try
            {
                var stored = await store.GetAsync(StoredServerSettings.OptionName);
                if (stored != null && JsonConvert.DeserializeObject<StoredServerSettings>(stored) is { } settings)
                {
                    settings.ApplyTo(Config);
                    _logger.Log("✅ Site settings loaded from the database.");
                }
                else if (_legacySettings != null)
                {
                    await SaveSettingsAsync();
                    _logger.Log("✅ Site settings moved from config.json to the database.");
                }
                else if (Config.SetupStep < 2)
                {
                    Config.SetupStep = 2;
                }

                if (_legacySettings != null)
                {
                    _legacySettings = null;
                    WriteBootFile();
                }

                Endpoints.SetCacheEnabled(Config.EnableStaticFileCache);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogError($"Site settings could not be read from the database: {ex.Message}");
            }
        }

        public async Task SaveConfig()
        {
            await _saveLock.WaitAsync();
            try
            {
                SharpPress.Localization.SiteTime.Use(Config.SiteSettings?.General?.Timezone);
                SharpPress.Helpers.Permalinks.Use(Config.SiteSettings?.General?.Permalink);
                if (!_databaseOverridden)
                    _fileBoot.MySQL_Config = Config.MySQL_Config;
                if (!_jwtOverridden)
                    _fileBoot.JwtSecret = Config.JwtSecret;
                if (!_debugOverridden)
                    _fileBoot.DebugMode = Config.DebugMode;

                if (_store?.IsAvailable == true)
                {
                    await SaveSettingsAsync();
                    _legacySettings = null;
                }

                WriteBootFile();
                _logger.Log("✅ Config saved.");
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _logger.LogError($"Error saving config: {ex.Message}");
            }
            finally
            {
                _saveLock.Release();
            }
        }

        private async Task SaveSettingsAsync()
        {
            if (_store == null)
                return;

            await _store.SetAsync(StoredServerSettings.OptionName, JsonConvert.SerializeObject(StoredServerSettings.From(Config)));
        }

        private void WriteBootFile()
        {
            var nothingToKeep = _databaseOverridden && _jwtOverridden && !File.Exists(_configFile);
            if (nothingToKeep)
                return;

            if (_legacySettings != null && File.Exists(_configFile))
                return;

            File.WriteAllText(_configFile, JsonConvert.SerializeObject(_fileBoot, Formatting.Indented, new JsonSerializerSettings { NullValueHandling = NullValueHandling.Ignore }));
        }
    }
}
