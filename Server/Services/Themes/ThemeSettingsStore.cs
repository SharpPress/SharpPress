using System.Globalization;
using System.Text;
using System.Text.Json;
using SharpPress.Themes;

namespace SharpPress.Services.Themes
{
    public class ThemeSettingsStore
    {
        public static readonly IReadOnlyDictionary<string, string> FontStacks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["theme"] = "var(--theme-font)",
            ["system"] = "system-ui, -apple-system, \"Segoe UI\", Roboto, \"Helvetica Neue\", Arial, sans-serif",
            ["sans"] = "\"Helvetica Neue\", Arial, \"Liberation Sans\", sans-serif",
            ["serif"] = "Georgia, \"Times New Roman\", Times, serif",
            ["rounded"] = "ui-rounded, \"SF Pro Rounded\", \"Segoe UI\", system-ui, sans-serif",
            ["mono"] = "ui-monospace, \"Cascadia Code\", Consolas, \"Courier New\", monospace"
        };

        private readonly ThemeManager _themes;
        private readonly object _gate = new();
        private readonly Dictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);

        public ThemeSettingsStore(ThemeManager themes)
        {
            _themes = themes;
        }

        public event Action<string>? Saved;

        private string PathFor(string themeId) => Path.Combine(_themes.Root, ".data", $"settings-{themeId}.json");

        public IReadOnlyDictionary<string, string> StoredValues(string themeId)
        {
            lock (_gate)
            {
                if (_cache.TryGetValue(themeId, out var cached))
                    return new Dictionary<string, string>(cached);

                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var path = PathFor(themeId);
                if (File.Exists(path))
                {
                    try
                    {
                        values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) is { } read
                            ? new Dictionary<string, string>(read, StringComparer.OrdinalIgnoreCase)
                            : values;
                    }
                    catch (JsonException)
                    {
                        values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    }
                }

                _cache[themeId] = values;
                return new Dictionary<string, string>(values);
            }
        }

        public IReadOnlyDictionary<string, string> EffectiveValues(string? themeId = null, IReadOnlyDictionary<string, string>? overrides = null)
        {
            var id = themeId ?? _themes.Active.Id;
            var stored = StoredValues(id);
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in _themes.SettingsFor(id))
            {
                string? value = null;
                if (overrides != null && overrides.TryGetValue(setting.Key, out var overridden))
                    value = Normalize(setting, overridden);
                if (value == null && stored.TryGetValue(setting.Key, out var saved))
                    value = Normalize(setting, saved);
                value ??= setting.Default ?? string.Empty;
                result[setting.Key] = value;
            }

            return result;
        }

        public IReadOnlyList<string> Save(string themeId, IReadOnlyDictionary<string, string?> submitted)
        {
            var errors = new List<string>();
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var setting in _themes.SettingsFor(themeId))
            {
                submitted.TryGetValue(setting.Key, out var raw);
                if (setting.Type == ThemeSettingTypes.Toggle)
                    raw = string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase) || raw == "on" ? "true" : "false";

                if (raw == null)
                    continue;

                var normalized = Normalize(setting, raw);
                if (normalized == null)
                {
                    errors.Add(setting.Label.Length > 0 ? setting.Label : setting.Key);
                    continue;
                }

                values[setting.Key] = normalized;
            }

            if (errors.Count > 0)
                return errors;

            var path = PathFor(themeId);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
            lock (_gate)
                _cache[themeId] = values;

            Saved?.Invoke(themeId);
            return errors;
        }

        public void Reset(string themeId)
        {
            var path = PathFor(themeId);
            if (File.Exists(path))
                File.Delete(path);

            lock (_gate)
                _cache.Remove(themeId);

            Saved?.Invoke(themeId);
        }

        public static string? Normalize(ThemeSetting setting, string? raw)
        {
            var value = (raw ?? string.Empty).Trim();
            switch (setting.Type)
            {
                case ThemeSettingTypes.Color:
                    return ThemeManifestReader.IsValidColor(value) ? value.ToLowerInvariant() : null;
                case ThemeSettingTypes.Toggle:
                    return value is "true" or "false" ? value : null;
                case ThemeSettingTypes.Font:
                    return FontStacks.ContainsKey(value) ? value.ToLowerInvariant() : null;
                case ThemeSettingTypes.Select:
                    return setting.Options.Any(option => option.Value == value) ? value : null;
                case ThemeSettingTypes.Number:
                    if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                        return null;
                    if ((setting.Min.HasValue && number < setting.Min) || (setting.Max.HasValue && number > setting.Max))
                        return null;
                    return number.ToString(CultureInfo.InvariantCulture);
                case ThemeSettingTypes.Image:
                    return value.Length == 0 || IsSafeUrl(value) ? value : null;
                case ThemeSettingTypes.Textarea:
                    return value.Length <= 4000 ? value : null;
                case ThemeSettingTypes.Categories:
                    return NormalizeSlugs(value);
                default:
                    return value.Length <= 500 ? value : null;
            }
        }

        public const int MaxCategories = 12;

        private static readonly System.Text.RegularExpressions.Regex SlugPattern = new(@"^[\p{L}\p{N}_-]{1,128}$");

        public static string? NormalizeSlugs(string value)
        {
            var slugs = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(slug => slug.ToLowerInvariant())
                .Distinct()
                .ToList();
            if (slugs.Count > MaxCategories || slugs.Any(slug => !SlugPattern.IsMatch(slug)))
                return null;

            return string.Join(",", slugs);
        }

        public static bool IsSafeUrl(string value)
            => (value.StartsWith('/') && !value.StartsWith("//"))
               || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
               || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase);

        public string CssVariables(string? themeId = null, IReadOnlyDictionary<string, string>? overrides = null)
        {
            var id = themeId ?? _themes.Active.Id;
            return BuildCss(_themes.SettingsFor(id), EffectiveValues(id, overrides));
        }

        public static string BuildCss(IEnumerable<ThemeSetting> settings, IReadOnlyDictionary<string, string> values)
        {
            var builder = new StringBuilder(":root{");
            foreach (var setting in settings)
            {
                if (setting.CssVar == null || !values.TryGetValue(setting.Key, out var value) || value.Length == 0)
                    continue;

                var css = setting.Type switch
                {
                    ThemeSettingTypes.Color => value,
                    ThemeSettingTypes.Font => FontStacks.TryGetValue(value, out var stack) ? stack : null,
                    ThemeSettingTypes.Number => value + (setting.Unit ?? string.Empty),
                    ThemeSettingTypes.Toggle => value == "true" ? "1" : "0",
                    ThemeSettingTypes.Select => value,
                    ThemeSettingTypes.Image => $"url(\"{value.Replace("\"", "%22")}\")",
                    _ => null
                };

                if (css == null || css.IndexOfAny(new[] { ';', '}', '{', '<' }) >= 0)
                    continue;

                builder.Append(setting.CssVar).Append(':').Append(css).Append(';');
            }

            return builder.Append('}').ToString();
        }
    }
}
