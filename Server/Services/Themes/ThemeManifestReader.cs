using System.Text.Json;
using System.Text.RegularExpressions;
using SharpPress.Themes;

namespace SharpPress.Services.Themes
{
    public sealed class ThemeManifestResult
    {
        public ThemeManifest? Manifest { get; init; }
        public List<string> Errors { get; } = new();
        public bool IsValid => Manifest != null && Errors.Count == 0;
    }

    public static class ThemeManifestReader
    {
        public const string FileName = "theme.json";

        private static readonly Regex IdPattern = new(@"^[a-z0-9][a-z0-9\-]{0,63}$", RegexOptions.Compiled);
        private static readonly Regex KeyPattern = new(@"^[A-Za-z][A-Za-z0-9_\-]{0,63}$", RegexOptions.Compiled);
        private static readonly Regex CssVarPattern = new(@"^--[A-Za-z][A-Za-z0-9\-]{0,63}$", RegexOptions.Compiled);
        private static readonly Regex ColorPattern = new(@"^#([0-9a-fA-F]{3}|[0-9a-fA-F]{6})$", RegexOptions.Compiled);

        public static bool IsValidId(string? id) => !string.IsNullOrEmpty(id) && IdPattern.IsMatch(id);

        public static ThemeManifestResult ReadFile(string path)
        {
            if (!File.Exists(path))
            {
                var missing = new ThemeManifestResult();
                missing.Errors.Add($"{FileName} is missing.");
                return missing;
            }

            return Parse(File.ReadAllText(path), AppVersionNumber());
        }

        public static System.Version AppVersionNumber()
            => new(AppVersion.Version.Major, AppVersion.Version.Minor, AppVersion.Version.Patch);

        public static ThemeManifestResult Parse(string json, System.Version hostVersion)
        {
            ThemeManifest? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<ThemeManifest>(json, new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            }
            catch (JsonException ex)
            {
                var broken = new ThemeManifestResult();
                broken.Errors.Add($"{FileName} is not valid JSON: {ex.Message}");
                return broken;
            }

            var result = new ThemeManifestResult { Manifest = manifest };
            if (manifest == null)
            {
                result.Errors.Add($"{FileName} is empty.");
                return result;
            }

            Validate(manifest, hostVersion, result.Errors);
            return result;
        }

        private static void Validate(ThemeManifest manifest, System.Version hostVersion, List<string> errors)
        {
            if (!IsValidId(manifest.Id))
                errors.Add("id must use lowercase letters, numbers and dashes.");

            if (string.IsNullOrWhiteSpace(manifest.Name))
                errors.Add("name is required.");

            if (!System.Version.TryParse(manifest.Version, out _))
                errors.Add("version must look like 1.0.0.");

            if (!string.IsNullOrWhiteSpace(manifest.MinHostVersion))
            {
                if (!System.Version.TryParse(manifest.MinHostVersion, out var minimum))
                    errors.Add("minHostVersion must look like 1.0.0.");
                else if (minimum > hostVersion)
                    errors.Add($"This theme needs SharpPress {manifest.MinHostVersion} or newer.");
            }

            if (manifest.Parent != null && (!IsValidId(manifest.Parent) || manifest.Parent == manifest.Id))
                errors.Add("parent must be the id of another theme.");

            if (manifest.Icon != null && !IsValidIconPath(manifest.Icon))
                errors.Add("icon must be a .png, .jpg, .webp or .svg file inside the assets folder, for example assets/icon.png.");

            foreach (var style in manifest.Styles)
            {
                if (!IsValidStylePath(style))
                    errors.Add($"style '{style}' must be a .css file inside the assets folder, for example assets/extra.css.");
            }

            if (manifest.Layouts.Count == 0)
                errors.Add("at least one layout is required.");

            foreach (var name in manifest.Layouts.Concat(manifest.Regions).Concat(manifest.Menus))
            {
                if (!KeyPattern.IsMatch(name ?? string.Empty))
                    errors.Add($"'{name}' is not a valid layout, region or menu name.");
            }

            if (manifest.Layouts.Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Layouts.Count)
                errors.Add("layout names must be unique.");

            if (manifest.Regions.Distinct(StringComparer.OrdinalIgnoreCase).Count() != manifest.Regions.Count)
                errors.Add("region names must be unique.");

            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in manifest.Settings)
                ValidateSetting(setting, keys, errors);
        }

        private static void ValidateSetting(ThemeSetting setting, HashSet<string> keys, List<string> errors)
        {
            var key = setting.Key ?? string.Empty;
            if (!KeyPattern.IsMatch(key))
            {
                errors.Add($"setting key '{key}' is not valid.");
                return;
            }

            if (!keys.Add(key))
                errors.Add($"setting key '{setting.Key}' is used twice.");

            if (!ThemeSettingTypes.All.Contains(setting.Type))
                errors.Add($"setting '{setting.Key}' has unknown type '{setting.Type}'.");

            if (setting.CssVar != null && !CssVarPattern.IsMatch(setting.CssVar))
                errors.Add($"setting '{setting.Key}' has an invalid cssVar; it must start with --.");

            if (setting.Type == ThemeSettingTypes.Select && setting.Options.Count == 0)
                errors.Add($"setting '{setting.Key}' is a select and needs options.");

            if (setting.Type == ThemeSettingTypes.Color && setting.Default != null && !ColorPattern.IsMatch(setting.Default))
                errors.Add($"setting '{setting.Key}' default must be a hex color.");

            if (setting.Type == ThemeSettingTypes.Number && setting.Default != null && !double.TryParse(setting.Default, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _))
                errors.Add($"setting '{setting.Key}' default must be a number.");
        }

        private static readonly string[] IconExtensions = { ".png", ".jpg", ".jpeg", ".webp", ".svg" };

        public static bool IsValidIconPath(string path)
            => path.StartsWith("assets/", StringComparison.Ordinal)
               && !path.Contains("..")
               && !path.Contains('\\')
               && IconExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

        public static bool IsValidStylePath(string? path)
            => path != null
               && path.StartsWith("assets/", StringComparison.Ordinal)
               && !path.Contains("..")
               && !path.Contains('\\')
               && path.EndsWith(".css", StringComparison.OrdinalIgnoreCase);

        public static bool IsValidColor(string? value) => value != null && ColorPattern.IsMatch(value);
    }
}
