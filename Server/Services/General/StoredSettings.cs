using System.ComponentModel.DataAnnotations;
using SharpPress.Models;

namespace SharpPress.Services.General
{
    public class SiteOption : FeatherData
    {
        [StringLength(100)]
        public string Name { get; set; } = string.Empty;

        public string Value { get; set; } = string.Empty;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    public class BootConfig
    {
        public bool DebugMode { get; set; }
        public string JwtSecret { get; set; } = string.Empty;
        public MySQL_Config? MySQL_Config { get; set; }
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public string? Language { get; set; }

        public static BootConfig From(ServerConfig config) => new()
        {
            DebugMode = config.DebugMode,
            Language = config.Language,
            JwtSecret = config.JwtSecret,
            MySQL_Config = config.MySQL_Config
        };
    }

    public class StoredServerSettings
    {
        public const string OptionName = "server";

        public int SetupStep { get; set; } = 2;
        public SiteSettings SiteSettings { get; set; } = new();
        public string PanelDomain { get; set; } = "example.com";
        public int MaxFailedLoginAttempts { get; set; } = 5;
        public int LockoutDurationMinutes { get; set; } = 3;
        public int JwtExpiryHours { get; set; } = 24;
        public bool EnableCompression { get; set; } = true;
        public bool EnableStaticFileCache { get; set; } = true;
        public int CacheExpiryMinutes { get; set; } = 15;
        public string email_host { get; set; } = "smtp.gmail.com";
        public int email_port { get; set; } = 587;
        public string email_username { get; set; } = string.Empty;
        public string email_password { get; set; } = string.Empty;
        public bool email_useSsl { get; set; }
        public string email_security { get; set; } = string.Empty;
        public string email_from { get; set; } = string.Empty;
        public string email_fromName { get; set; } = string.Empty;

        public static StoredServerSettings From(ServerConfig config) => new()
        {
            SetupStep = config.SetupStep,
            SiteSettings = config.SiteSettings,
            PanelDomain = config.PanelDomain,
            MaxFailedLoginAttempts = config.MaxFailedLoginAttempts,
            LockoutDurationMinutes = config.LockoutDurationMinutes,
            JwtExpiryHours = config.JwtExpiryHours,
            EnableCompression = config.EnableCompression,
            EnableStaticFileCache = config.EnableStaticFileCache,
            CacheExpiryMinutes = config.CacheExpiryMinutes,
            email_host = config.email_host,
            email_port = config.email_port,
            email_username = config.email_username,
            email_password = config.email_password,
            email_useSsl = config.email_useSsl,
            email_security = config.email_security,
            email_from = config.email_from,
            email_fromName = config.email_fromName
        };

        public void ApplyTo(ServerConfig config)
        {
            config.SetupStep = SetupStep;
            config.SiteSettings = SiteSettings ?? new SiteSettings();
            config.PanelDomain = PanelDomain;
            config.MaxFailedLoginAttempts = MaxFailedLoginAttempts;
            config.LockoutDurationMinutes = LockoutDurationMinutes;
            config.JwtExpiryHours = JwtExpiryHours;
            config.EnableCompression = EnableCompression;
            config.EnableStaticFileCache = EnableStaticFileCache;
            config.CacheExpiryMinutes = CacheExpiryMinutes;
            config.email_host = email_host;
            config.email_port = email_port;
            config.email_username = email_username;
            config.email_password = email_password;
            config.email_useSsl = email_useSsl;
            config.email_security = email_security ?? string.Empty;
            config.email_from = email_from ?? string.Empty;
            config.email_fromName = email_fromName ?? string.Empty;
        }
    }
}
